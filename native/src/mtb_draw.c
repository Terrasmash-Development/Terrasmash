// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_draw.c -- MTB v2.21, the draw state channel (agent:renderer-2; MeleeTerraria docs/ARTICLES_MODELS.md "Ronda 2 del
 * renderer (agent:renderer-2)").
 *
 * #included at the END of mtb_core.c (after mtb_fx.c and mtb_grapple.c), so it is one translation unit with them: it uses
 * pose_collect (the pose snapshot's joint order), fx_tobj / fx_rgba (mtb_fx.c's TObj record), mtbfx_effect_gobj,
 * mtbgl_resolve / s_gl (mtb_grapple.c) and the statics of mtb_core.c (s_state, s_cfg, s_frame).
 *
 * WHAT IT IS. A pose snapshot gives the matrices HSD_JObjSetupMatrix makes. HSD's DISPLAY also reads, per joint, the joint's
 * own rotate (displayfunc.c mkRBillBoardMtx: MTXRotRad(rot, 'z', jobj->rotate.z) -- the Euler angle, which the world matrix
 * does not determine when the joint also turns in X/Y), and per DObj the material as the MatAnim left it this frame
 * (HSD_JObjAnimAll -> HSD_MObjAnim -> HSD_TObjAnim: mat->diffuse / alpha, the TObj's translate / scale / rotate / blending /
 * image). The DLL runs the game's own animation code, so that state is in memory; the host only has to read it.
 * mtb_read_draw_state returns it for any pose source, in the joint and DObj order of the same source's pose snapshot.
 * PURE like the pose read: nothing of the game is written, nothing is allocated (bracketed by the arena counter).
 */

typedef struct DrawPrivate {
    HSD_JObj* root;
} DrawPrivate;
static DrawPrivate s_dr __attribute__((section(".mtbpz"))); /* outside the rollback sections, like s_pp / s_gl */

/* The root joint of a pose source, resolved exactly as pp_read_pose does. 0 or an MTB_E_* code. */
static int32_t dr_root(int32_t src, int32_t id, int32_t link, HSD_JObj** root)
{
    HSD_GObj* gobj = NULL;
    *root = NULL;
    if (src == MTB_POSE_SRC_FIGHTER || src == MTB_POSE_SRC_SUB) {
        if (id < 0 || id >= MTB_MAX_SLOTS) {
            return MTB_E_SLOT;
        }
        gobj = !s_cfg[id].used ? NULL : src == MTB_POSE_SRC_SUB ? (HSD_GObj*) mtbn_partner(id) : Player_GetEntity(id);
        if (gobj == NULL) {
            return MTB_E_NO_FIGHTER;
        }
    } else if (src == MTB_POSE_SRC_ACCESSORY || src == MTB_POSE_SRC_LINK) {
        MtbPoseHeader h;
        MtbPoseHeaderExt x;
        int32_t r;
        memset(&h, 0, sizeof h);
        memset(&x, 0, sizeof x);
        if (src == MTB_POSE_SRC_LINK && link < 0) {
            return MTB_E_ARG;
        }
        s_gl.link = src == MTB_POSE_SRC_LINK ? link : -1;
        r = mtbgl_resolve(src, id, root, &h, &x);
        s_gl.link = -1;
        return r;
    } else if (src == MTB_POSE_SRC_EFFECT) {
        gobj = mtbfx_effect_gobj((uint32_t) id);
        if (gobj == NULL) {
            return MTB_E_ARG;
        }
    } else if (src == MTB_POSE_SRC_ITEM) {
        HSD_GObj* g;
        for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
            const Item* ip = g->user_data;
            if (ip != NULL && (uint32_t) ip->x1C == (uint32_t) id) {
                gobj = g;
                break;
            }
        }
        if (gobj == NULL) {
            return MTB_E_ARG;
        }
    } else {
        return MTB_E_ARG;
    }
    *root = (HSD_JObj*) gobj->hsd_obj;
    return *root == NULL ? MTB_E_NO_FIGHTER : 0;
}

/* One DObj's material: the record of mtb_read_effect_material (mtb_fx.c fx_read_material), field for field. */
static void dr_material(const HSD_JObj* j, int joint, const HSD_DObj* d, int index, MtbFxMaterial* o)
{
    const HSD_MObj* mo;
    const HSD_TObj* t;
    int k;
    memset(o, 0, sizeof *o);
    o->dobj = index;
    o->joint = joint;
    o->jobj_flags = j->flags;
    o->dobj_flags = d->flags;
    mo = d->mobj;
    if (mo == NULL || !mtbg_readable(mo, sizeof *mo)) {
        return;
    }
    o->rendermode = mo->rendermode;
    if (mo->mat != NULL && mtbg_readable(mo->mat, sizeof *mo->mat)) {
        const HSD_Material* mt = mo->mat;
        uint8_t c[4];
        c[0] = mt->diffuse.r; c[1] = mt->diffuse.g; c[2] = mt->diffuse.b; c[3] = mt->diffuse.a;
        o->diffuse = fx_rgba(c);
        c[0] = mt->ambient.r; c[1] = mt->ambient.g; c[2] = mt->ambient.b; c[3] = mt->ambient.a;
        o->ambient = fx_rgba(c);
        c[0] = mt->specular.r; c[1] = mt->specular.g; c[2] = mt->specular.b; c[3] = mt->specular.a;
        o->specular = fx_rgba(c);
        o->alpha = mt->alpha;
        o->flags |= MTB_FXM_MATERIAL;
    }
    if (mo->pe != NULL && mtbg_readable(mo->pe, sizeof *mo->pe)) {
        const HSD_PEDesc* pe = mo->pe;
        uint8_t b[12];
        b[0] = pe->flags; b[1] = pe->ref0; b[2] = pe->ref1; b[3] = pe->dst_alpha;
        b[4] = pe->type; b[5] = pe->src_factor; b[6] = pe->dst_factor; b[7] = pe->logic_op;
        b[8] = pe->z_comp; b[9] = pe->alpha_comp0; b[10] = pe->alpha_op; b[11] = pe->alpha_comp1;
        o->pe[0] = fx_rgba(b); o->pe[1] = fx_rgba(b + 4); o->pe[2] = fx_rgba(b + 8);
        o->flags |= MTB_FXM_PE;
    }
    for (t = mo->tobj, k = 0; t != NULL && mtbg_readable(t, sizeof *t); t = t->next, k++) {
        if (k < MTB_FX_MAXTEX) {
            fx_tobj(t, &o->tex[k]);
        }
    }
    o->n_tex = (uint32_t) (k < MTB_FX_MAXTEX ? k : MTB_FX_MAXTEX);
    if (k > MTB_FX_MAXTEX) {
        o->flags |= MTB_FXM_MORE_TEX;
    }
}

static int32_t dr_read(int32_t src, int32_t id, int32_t link, void* buf, int32_t cap)
{
    unsigned char* out = (unsigned char*) buf;
    MtbDrawHeader h;
    MtbDrawJoint* dj;
    MtbFxMaterial* dm;
    int n, i, nd = 0, di = 0;
    int32_t total, r;
    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    r = dr_root(src, id, link, &s_dr.root);
    if (r < 0) {
        return r;
    }
    n = pose_collect(s_dr.root); /* s_pp.j: private; the same pre-order as the pose snapshot of this source */
    if (n < 0) {
        return MTB_E_INTERNAL;
    }
    for (i = 0; i < n; i++) {
        HSD_DObj* d;
        for (d = HSD_JObjGetDObj(s_pp.j[i]); d != NULL; d = d->next) {
            nd++;
        }
    }
    total = (int32_t) (sizeof h + (size_t) n * sizeof(MtbDrawJoint) + (size_t) nd * sizeof(MtbFxMaterial));
    if (out == NULL || cap < total) {
        return total;
    }
    dj = (MtbDrawJoint*) (out + sizeof h);
    dm = (MtbFxMaterial*) (out + sizeof h + (size_t) n * sizeof *dj);
    for (i = 0; i < n; i++) {
        const HSD_JObj* j = s_pp.j[i];
        const HSD_DObj* d;
        memset(&dj[i], 0, sizeof dj[i]);
        dj[i].rotate[0] = j->rotate.x;
        dj[i].rotate[1] = j->rotate.y;
        dj[i].rotate[2] = j->rotate.z;
        dj[i].rotate[3] = j->rotate.w;
        dj[i].scale[0] = j->scale.x;
        dj[i].scale[1] = j->scale.y;
        dj[i].scale[2] = j->scale.z;
        dj[i].translate[0] = j->translate.x;
        dj[i].translate[1] = j->translate.y;
        dj[i].translate[2] = j->translate.z;
        dj[i].flags = j->flags;
        for (d = HSD_JObjGetDObj((HSD_JObj*) j); d != NULL; d = d->next, di++) {
            dr_material(j, i, d, di, &dm[di]);
        }
    }
    memset(&h, 0, sizeof h);
    h.magic = MTB_DRAW_MAGIC;
    h.version = MTB_DRAW_VERSION;
    h.header_size = (uint32_t) sizeof h;
    h.joint_size = (uint32_t) sizeof(MtbDrawJoint);
    h.dobj_size = (uint32_t) sizeof(MtbFxMaterial);
    h.source = src;
    h.id = id;
    h.link = src == MTB_POSE_SRC_LINK ? link : -1;
    h.frame = s_frame;
    h.n_joints = (uint32_t) n;
    h.n_dobjs = (uint32_t) nd;
    h.total_size = (uint32_t) total;
    memcpy(out, &h, sizeof h);
    return total;
}

int32_t mtbi_read_draw_state(int32_t src, int32_t id, int32_t link, void* buf, int32_t cap)
{
    /* A defence, not the mechanism: nothing above allocates, so the arena counter must not move. */
    uint32_t before = mtbo_arena_used();
    int32_t r = dr_read(src, id, link, buf, cap);
    s_dr.root = NULL;
    return mtbo_arena_used() != before ? MTB_E_MUTATED : r;
}
