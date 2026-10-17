// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_cam.c -- agent:melee-camera (MeleeTerraria docs/RENDER_BUGS.md, "Implementacion"): the match camera following the
 * fighters anywhere (v2.13; mtb.h block "camera follow (v2.13)"). Included at the end of mtb_core.c, so its statics live
 * in the rollback sections and mtb_reset restores them; one hook in mtbi_step_pads (mtbcam_after_procs).
 *
 * Melee's standard camera keeps the fighters inside the stage's camera bounds (Camera_80029124 / Camera_8002958C clamp
 * every subject to Stage_GetCamBounds*Offset) and turns by how far they are from the stage's camera centre
 * (Camera_80029BC4: pitch from (y - cam_y_offset) * x24, yaw from (x - cam_x_offset) * x20, clamped). A host that plays
 * on its own world, far from the stage (Terraria's exploration), needs that stage to come along: in follow mode, after
 * every frame's procs, the stage's camera centre is moved by the followed fighters' displacement since follow began, with
 * the game's own setter Ground_801C38BC (the bounds and blast zones are relative to it, Stage_Get*Offset). Nothing
 * else of the camera changes: tracking, zoom, smoothing and the CObj are the game's. MTB_CAMF_NO_OFFSCREEN also turns
 * the HUD magnifier off for every slot with the game's ifMagnify_802FC8E8 (ignore_offscreen = 1), so without stage
 * points (v2.4 slpoff falls back to the magnifier bit) no off-screen damage is ever counted.
 *
 * Also (three hooks: in mtbi_render_visibility the visibility test and the magnifier's ftLib_CanBeMagnified, and in the
 * draw-effects replay dfx_drawn's Camera_80030CFC; all three end in lbVector_WorldToScreen): a fighter whose camera point lbVector_WorldToScreen would assert on (not finite, or |x|, |y|, |z| >=
 * 50000, lbvector.c HSD_ASSERT 677-679) counts as off screen and is not projected. With the camera on, a
 * fighter that an engine bug made non-finite used to stop the engine with MTB_E_PANIC inside the visibility test; now the
 * step reports MTB_E_NONFINITE, exactly as without the camera (a host tolerates one). Melee itself never projects such a
 * point, so no real frame changes (the 29 recordings stay bit for bit). */

/* True when lbVector_WorldToScreen can project this fighter's camera point (Camera_80030CD8 -> Camera_80030BBC). */
static int mtbcam_projectable(Fighter* fp)
{
    CmSubject* b = fp->x890_cameraBox;
    if (b == NULL) {
        return 1; /* the game's own path decides, as before */
    }
    return isfinite(b->bone_pos.x) && isfinite(b->bone_pos.y) && isfinite(b->bone_pos.z) && b->bone_pos.x > -50000.0F &&
           b->bone_pos.x < 50000.0F && b->bone_pos.y > -50000.0F && b->bone_pos.y < 50000.0F &&
           b->bone_pos.z > -50000.0F && b->bone_pos.z < 50000.0F;
}

static int32_t s_camf_mode;   /* MTB_CAMF_OFF / MTB_CAMF_FOLLOW */
static int32_t s_camf_slot;   /* -1 = mean of every main fighter */
static uint32_t s_camf_flags;
static int s_camf_magnifier_off; /* we called ifMagnify_802FC8E8 */
static float s_camf_o0x, s_camf_o0y; /* the stage camera centre when follow began */
static float s_camf_p0x, s_camf_p0y; /* the followed point then */

/* v2.50 (agent:camera-dead-focus): the host's decision of which fighters are NOT subjects of the match camera (mtb.h "camera
 * subjects (v2.50)"): bit s = slot s's main fighter, bit 4 + s = the slot's second fighter. */
static uint32_t s_camsub_off;
static int s_camsub_on; /* the export was called in this creation: the boxes are written after every step */

/* The followed point: one slot's main fighter, or the mean of every main fighter. 0 if none is finite. With slot -1 the main
 * fighters of off (bits 0..3) are left out of the mean (v2.50). */
static int mtbcam_point_off(int32_t slot, uint32_t off, float* x, float* y)
{
    float sx = 0.0F, sy = 0.0F;
    int i, n = 0;
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        HSD_GObj* g;
        Fighter* fp;
        if (slot < 0 && ((off >> i) & 1u) != 0) {
            continue;
        }
        /* v2.48 (agent:ans-camera): never the phantom victim of v2.44 (mtb_grab.c), parked far away or held by a grab, a
         * swallow or a bury: it is not a fighter of the match, and in the mean it dragged the stage centre (and its camera
         * bounds) thousands of units away when it was created, woken, thrown and parked again */
        if ((slot >= 0 && i != slot) || mtbgr_is_phantom(i) || (g = Player_GetEntity(i)) == NULL) { /* v2.49: any phantom */
            continue;
        }
        fp = GET_FIGHTER(g);
        if (!finite2(fp->cur_pos.x, fp->cur_pos.y)) {
            continue;
        }
        sx += fp->cur_pos.x;
        sy += fp->cur_pos.y;
        n++;
    }
    if (n == 0) {
        return 0;
    }
    *x = sx / (float) n;
    *y = sy / (float) n;
    return 1;
}

/* The mean of the main fighters the mask leaves in; when it leaves none the mean keeps them all (the shot stays where it is). */
static int mtbcam_point_with(int32_t slot, uint32_t off, float* x, float* y)
{
    if (mtbcam_point_off(slot, off, x, y)) {
        return 1;
    }
    return slot < 0 && (off & 0xFu) != 0 ? mtbcam_point_off(slot, 0, x, y) : 0;
}

static int mtbcam_point(int32_t slot, float* x, float* y)
{
    return mtbcam_point_with(slot, s_camsub_off, x, y);
}

/* v2.50: the boxes of the real fighters (slots 0..3, both fighters) get force_inactive from the mask. The state is never
 * touched (Sleep and the rebirth keep working); a phantom victim keeps what mtbcam_after_procs gave it. */
static void mtbcam_apply_subjects(void)
{
    int s, sub;
    for (s = 0; s < MTB_MAX_SLOTS; s++) {
        if (mtbgr_is_phantom(s)) {
            continue;
        }
        for (sub = 0; sub < 2; sub++) {
            HSD_GObj* g = Player_GetEntityAtIndex(s, sub);
            Fighter* fp;
            if (g == NULL || g->user_data == NULL) {
                continue;
            }
            fp = GET_FIGHTER(g);
            if (fp->x890_cameraBox != NULL) {
                fp->x890_cameraBox->force_inactive = ((s_camsub_off >> (sub * 4 + s)) & 1u) != 0;
            }
        }
    }
}

static void mtbcam_on_create(void)
{
    s_camsub_off = 0;
    s_camsub_on = 0;
}

int32_t mtbi_set_camera_subjects(uint32_t off_mask)
{
    float ox, oy, nx, ny;
    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    if ((off_mask & ~0xFFu) != 0) {
        return MTB_E_ARG;
    }
    /* Preserve ordinary handoffs. If every remaining subject is outside the host picture, repair the follow origin:
     * following deltas alone can never recover a stationary survivor. No host view / unchanged mask keeps byte parity. */
    if (off_mask != s_camsub_off && s_camf_mode == MTB_CAMF_FOLLOW && s_camf_slot < 0 &&
        mtbcam_point_with(-1, off_mask, &nx, &ny))
    {
        int i, seen = 0, inside = 0;
        if (s_host_view.mode == 1) {
            for (i = 0; i < MTB_MAX_SLOTS; i++) {
                HSD_GObj* g;
                if ((off_mask & (1u << i)) || mtbgr_is_phantom(i) ||
                    !(s_host_view.valid_mask & (1u << i)) || (g = Player_GetEntity(i)) == NULL) continue;
                {
                    Fighter* fp = GET_FIGHTER(g);
                    const MtbHostBox* b = &s_host_view.boxes[i];
                    float dx = fp->cur_pos.x - b->pos_x, dy = fp->cur_pos.y - b->pos_y;
                    seen = 1;
                    if (!finite2(dx, dy) || !(b->right + dx < s_host_view.left || b->left + dx > s_host_view.right ||
                        b->top + dy < s_host_view.bottom || b->bottom + dy > s_host_view.top)) inside = 1;
                }
            }
        }
        if (seen && !inside) {
            s_camf_p0x = s_camf_o0x;
            s_camf_p0y = s_camf_o0y;
            Ground_801C38BC(nx, ny);
        } else if (mtbcam_point_with(-1, s_camsub_off, &ox, &oy)) {
            s_camf_p0x += nx - ox;
            s_camf_p0y += ny - oy;
        }
    }
    s_camsub_off = off_mask;
    s_camsub_on = 1;
    mtbcam_apply_subjects();
    return MTB_OK;
}

/* After HSD_GObj_RunProcs, before the render's visibility and magnifier: the next frame's camera proc sees the stage centre
 * where the fighters are now (one frame behind them, which only shifts the clamped pitch/yaw by a frame of motion). */
static void mtbcam_after_procs(void)
{
    float x, y;
    int32_t ps;
    for (ps = 0; ps < MTB_PHANTOM_POOL_MAX; ps++) {
        /* v2.48 (agent:ans-camera): the phantom is never a subject of the match camera. park_now sets its camera box
         * inactive; a scale change or a transform copy (ftCamera_80076064) would set it active again: keep it inactive
         * after every step, follow mode or not, and force_inactive, which only Camera_80028F5C (a new subject) clears and
         * which every framing path tests (Camera_8002928C), so no state change in the middle of a step frames it either.
         * Nothing happens without a phantom. v2.49 (agent:native-v249, row 63): every phantom of the pool, slots 1..5.
         * v2.50 (agent:phantoms-unlimited): every fighter of the pool outside player_slots (no phantom lives in a slot). */
        HSD_GObj* pg = mtbgr_pool_gobj(ps);
        Fighter* pf = pg != NULL ? GET_FIGHTER(pg) : NULL;
#ifdef MTB_TEST_NO_PHANTOM_CAMERA_RULE /* v2.50: TEST builds only (the harness's camera control): the phantoms stay in the camera */
        pf = NULL;
#endif
        if (pf != NULL && pf->x890_cameraBox != NULL) {
            pf->x890_cameraBox->state = CmSubjectState_Inactive;
            pf->x890_cameraBox->force_inactive = true;
        }
    }
    if (s_camsub_on) {
        mtbcam_apply_subjects(); /* v2.50: a box replaced in the step (mtb_replace_slot) gets the mask too */
    }
    if (s_camf_mode != MTB_CAMF_FOLLOW) {
        return;
    }
    if (mtbcam_point(s_camf_slot, &x, &y)) {
        Ground_801C38BC(s_camf_o0x + (x - s_camf_p0x), s_camf_o0y + (y - s_camf_p0y));
    }
    if (s_camf_flags & MTB_CAMF_NO_OFFSCREEN) {
        ifMagnify_802FC8E8(); /* a respawn re-creates a slot's magnifier with ignore_offscreen = 0 */
    }
}

int32_t mtbi_set_camera_follow(const MtbCameraFollow* f)
{
    float x, y;
    int i;
    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    if (f->mode == MTB_CAMF_OFF) {
        if (s_camf_mode == MTB_CAMF_FOLLOW) {
            Ground_801C38BC(s_camf_o0x, s_camf_o0y);
            if (s_camf_magnifier_off) {
                ifMagnify_802FC940();
            }
        }
        s_camf_mode = MTB_CAMF_OFF;
        s_camf_magnifier_off = 0;
        return MTB_OK;
    }
    /* follow needs the match camera, and a stage without points: with points the blast zones (Stage_GetBlastZone*Offset
     * add the camera centre) would travel with the fighters */
    if (!s_have_cam || s_npts != 0) {
        return MTB_E_STATE;
    }
    if (!mtbcam_point(f->slot, &x, &y)) {
        return MTB_E_NO_FIGHTER;
    }
    if (s_camf_mode != MTB_CAMF_FOLLOW) {
        Vec3 c;
        Stage_UnkSetVec3TCam_Offset(&c);
        s_camf_o0x = c.x;
        s_camf_o0y = c.y;
    } else {
        Ground_801C38BC(s_camf_o0x, s_camf_o0y); /* a new followed point: start again from the created centre */
    }
    s_camf_p0x = x;
    s_camf_p0y = y;
    s_camf_slot = f->slot;
    s_camf_flags = f->flags;
    s_camf_mode = MTB_CAMF_FOLLOW;
    if (f->flags & MTB_CAMF_NO_OFFSCREEN) {
        ifMagnify_802FC8E8();
        for (i = 0; i < 6; i++) {
            ifMagnify_804A1DE0.player[i].state.is_offscreen = 0; /* nothing left from the frame before */
        }
        s_camf_magnifier_off = 1;
    } else if (s_camf_magnifier_off) {
        ifMagnify_802FC940();
        s_camf_magnifier_off = 0;
    }
    return MTB_OK;
}
