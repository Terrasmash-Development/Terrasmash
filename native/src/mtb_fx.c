// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_fx.c -- MTB v2.10, the effects channel (agent:w1-effects; MeleeTerraria docs/MELEE_EFFECTS.md "Implementación").
 *
 * #included at the END of mtb_core.c, so it is one translation unit with the game side: it uses the statics there
 * (s_state, s_cfg, s_frame) and the pure pose replay of v2.1/pose v1.1 (s_pp, pose_collect, pp_setup) for the poses of
 * the effect models. Its own scratch lives in the section .mtbfx, outside the rollback sections (.mld/.mlb) and outside
 * the arena, exactly like s_pp (.mtbpz): a test can write-protect every byte of the game during a read.
 *
 * WHAT IT IS. melee_core.dll already SIMULATES Melee's effects: efLib_Init registers the particle and generator procs and
 * every effect model runs efLib_Update inside mtb_step (docs/MELEE_EFFECTS.md section 2). Melee DRAWS them in
 * psDispParticles (psdisp.c) and HSD_JObjDispAll, which the DLL never runs. The effects consume the game's RNG
 * (HSD_Randf in the particle bytecode, the generators, the spawns), so a host must never re-simulate them: these calls
 * READ what the simulation left, and resolve the values the display would compute from it, on private copies:
 *   - mtb_read_particles: every live particle of the 16 link lists (hsd_804D0908), in the order psDispParticles draws
 *     them (TEXEDGE pass then XLU pass; gx link 7 = links 0 and 2, then gx link 8 = link 1; particleSort's buckets),
 *     with getColorPrimEnv / getColorMatAmb / the alpha-compare interpolation, the texture psDispParticles would bind,
 *     and the AppSRT transform (HSD_MtxSRT of the AppSRT, or its stored matrix once STILL) applied to the position;
 *   - mtb_read_effects: the effect models (efLib_Create: GObj class 8, p_link 11/12, an EF_Effect as user data), each
 *     identified as (bank, model) = the EF_EffectDesc whose model it was loaded from;
 *   - mtb_read_effect_pose: the pose v1.1 snapshot of an effect model (source MTB_POSE_SRC_EFFECT), by the same pure
 *     replay as fighters and items;
 *   - mtb_read_effect_material: the material state of each DObj this frame (MatAnim: diffuse, alpha, the TObj image,
 *     its UV transform and blending), which is how Melee fades and animates its sparks;
 *   - mtb_read_fx_banks: the effect banks (efAsync_DatEntries) and which are loaded.
 * PURE: nothing of the game is written, nothing is allocated, the RNG is never called, particleSort is not run (its
 * order is computed on the side), HSD_JObjSetupMatrix is replayed privately (s_pp), TEX_MTX_DIRTY is not touched.
 * Every read is bracketed by the arena counter like the pose read (MTB_E_MUTATED if it ever moves). */

#include <sysdolphin/baselib/particle.h>
#include <sysdolphin/baselib/psstructs.h>
#include <sysdolphin/baselib/mobj.h>
#include <sysdolphin/baselib/tobj.h>
#include <sysdolphin/baselib/pobj.h>
#include <melee/ef/types.h>

extern HSD_Particle* hsd_804D0908[16];     /* particle.c: the 16 particle link lists */
extern int psFormGroupArray[65];           /* particle.c: number of texture groups of each bank (misnamed) */
extern EF_DAT_Entry efAsync_DatEntries[51]; /* efasync.c: the effect banks */
void efLib_remove_user_data(void* user_data);

#define FX_EPS 1.19209290e-07F /* psdisp.c redefines FLT_EPSILON as this (not MSL's) */
#define FX_MAXP 4096           /* particles one read can order; more are reported but get no order */
#define FX_MAXDESC 512         /* EF_EffectDesc entries scanned per bank (EfCoData has 47) */
#define FX_MAXNODE 512         /* HSD_Joint descriptors walked per model */

typedef struct FxPrivate {
    HSD_Particle* p[FX_MAXP];
    uint8_t pass[FX_MAXP]; /* 1 TEXEDGE, 2 XLU, 0 never displayed (links 3..15) */
    int32_t n;
} FxPrivate;
static FxPrivate s_fx __attribute__((section(".mtbfx")));

/* ---- particles ---------------------------------------------------------------------------------------------------- */

/* getColorPrimEnv (psdisp.c), on copies. */
static void fx_prim_env(const HSD_Particle* pp, uint8_t* prim, uint8_t* env)
{
    if (pp->primColCount) {
        int scale = 65536 * pp->primColRemain / pp->primColCount;
        prim[0] = (u8) (((pp->primColTarget.r << 16) + (pp->primCol.r - pp->primColTarget.r) * scale) >> 16);
        prim[1] = (u8) (((pp->primColTarget.g << 16) + (pp->primCol.g - pp->primColTarget.g) * scale) >> 16);
        prim[2] = (u8) (((pp->primColTarget.b << 16) + (pp->primCol.b - pp->primColTarget.b) * scale) >> 16);
        prim[3] = (u8) (((pp->primColTarget.a << 16) + (pp->primCol.a - pp->primColTarget.a) * scale) >> 16);
    } else {
        prim[0] = pp->primCol.r; prim[1] = pp->primCol.g; prim[2] = pp->primCol.b; prim[3] = pp->primCol.a;
    }
    if (pp->envColCount) {
        int scale = 65536 * pp->envColRemain / pp->envColCount;
        env[0] = (u8) (((pp->envColTarget.r << 16) + (pp->envCol.r - pp->envColTarget.r) * scale) >> 16);
        env[1] = (u8) (((pp->envColTarget.g << 16) + (pp->envCol.g - pp->envColTarget.g) * scale) >> 16);
        env[2] = (u8) (((pp->envColTarget.b << 16) + (pp->envCol.b - pp->envColTarget.b) * scale) >> 16);
        env[3] = (u8) (((pp->envColTarget.a << 16) + (pp->envCol.a - pp->envColTarget.a) * scale) >> 16);
    } else {
        env[0] = pp->envCol.r; env[1] = pp->envCol.g; env[2] = pp->envCol.b; env[3] = pp->envCol.a;
    }
}

/* getColorMatAmb (psdisp.c), on copies. */
static void fx_mat_amb(const HSD_Particle* pp, uint8_t* mat, uint8_t* amb)
{
    if (pp->matColCount) {
        int scale = 65536 * pp->matColRemain / pp->matColCount;
        u8 rgb = (u8) (((pp->matRGBTarget << 16) + (pp->matRGB - pp->matRGBTarget) * scale) >> 16);
        mat[0] = mat[1] = mat[2] = rgb;
        mat[3] = (u8) (((pp->matATarget << 16) + (pp->matA - pp->matATarget) * scale) >> 16);
    } else {
        mat[0] = mat[1] = mat[2] = pp->matRGB;
        mat[3] = pp->matA;
    }
    if (pp->ambColCount) {
        int scale = 65536 * pp->ambColRemain / pp->ambColCount;
        u8 rgb = (u8) (((pp->ambRGBTarget << 16) + (pp->ambRGB - pp->ambRGBTarget) * scale) >> 16);
        amb[0] = amb[1] = amb[2] = rgb;
        amb[3] = (u8) (((pp->ambATarget << 16) + (pp->ambA - pp->ambATarget) * scale) >> 16);
    } else {
        amb[0] = amb[1] = amb[2] = pp->ambRGB;
        amb[3] = pp->ambA;
    }
}

/* calcTornadoLastPos (psdisp.c), on copies. The display dereferences a NULL generator there (its own @bug); here a
 * particle without one falls back to pos - vel and says so. */
static int fx_tornado_last(const HSD_Particle* pp, f32* x, f32* y, f32* z)
{
    f32 radius, px, py, pz, sina, sinb, cosa, cosb, vx0, vz0;
    const HSD_Generator* gp = pp->gen;
    if (gp == NULL || !mtbg_readable(gp, sizeof *gp)) {
        return -1;
    }
    sina = sinf(pp->grav);
    sinb = sinf(pp->fric);
    cosa = cosf(pp->grav);
    cosb = cosf(pp->fric);
    vz0 = pp->vel.z - gp->aux.tornado.vel;
    vx0 = pp->vel.x - gp->grav;
    radius = ABS(gp->radius);
    radius += vz0 * tanf(ABS(gp->angle));
    radius *= pp->vel.y;
    px = radius * cosf(vx0);
    py = radius * sinf(vx0);
    pz = vz0;
    *x = px * cosb + pz * sinb + gp->pos.x;
    *y = -px * sina * sinb + py * cosa + pz * sina * cosb + gp->pos.y;
    *z = -px * cosa * sinb - py * sina + pz * cosa * cosb + gp->pos.z;
    return 0;
}

static void fx_mul(const Mtx m, const f32* v, f32* o)
{
    o[0] = m[0][3] + (m[0][2] * v[2] + (m[0][0] * v[0] + m[0][1] * v[1]));
    o[1] = m[1][3] + (m[1][2] * v[2] + (m[1][0] * v[0] + m[1][1] * v[1]));
    o[2] = m[2][3] + (m[2][2] * v[2] + (m[2][0] * v[0] + m[2][1] * v[1]));
}

/* particleSort's bucket (psdisp.c): the 3-bit group of kind, TexEdge ones first. */
static int fx_bucket(u32 kind)
{
    return (int) ((kind >> 25) & 7) + ((kind & TexEdge) ? 0 : 8);
}

/* The order psDispParticles reaches them: for each pass (1 = TEXEDGE, 2 = XLU), gx link 7 (efLib_render_callback:
 * links 0 and 2) then gx link 8 (link 1), each link's list stably regrouped into particleSort's buckets (0..7 in the
 * TEXEDGE pass, 8..15 in the XLU pass). Links 3..15 are never displayed by the effect GObjs: appended, pass 0. */
/* v2.49 (agent:native-v249, row 115): each link is Melee's list (w 0), then the KO explosions' private list of the same link
 * (w 1, mtb_korng.c): they are drawn like any particle, after Melee's of their link and bucket. */
static HSD_Particle* fx_head(int link, int w)
{
    return w == 0 ? hsd_804D0908[link] : mtbko_particles(link);
}

static void fx_order(void)
{
    static const int links[3] = { 0, 2, 1 };
    int pass, li, b, l, w;
    HSD_Particle* q;
    s_fx.n = 0;
    for (pass = 1; pass <= 2; pass++) {
        for (li = 0; li < 3; li++) {
            for (b = (pass == 1 ? 0 : 8); b < (pass == 1 ? 8 : 16); b++) {
                for (w = 0; w < 2; w++) {
                    for (q = fx_head(links[li], w); q != NULL; q = q->next) {
                        if (fx_bucket(q->kind) == b && s_fx.n < FX_MAXP) {
                            s_fx.p[s_fx.n] = q;
                            s_fx.pass[s_fx.n] = (uint8_t) pass;
                            s_fx.n++;
                        }
                    }
                }
            }
        }
    }
    for (l = 3; l < 16; l++) {
        for (w = 0; w < 2; w++) {
            for (q = fx_head(l, w); q != NULL; q = q->next) {
                if (s_fx.n < FX_MAXP) {
                    s_fx.p[s_fx.n] = q;
                    s_fx.pass[s_fx.n] = 0;
                    s_fx.n++;
                }
            }
        }
    }
}

static int32_t fx_count_particles(void)
{
    int32_t n = 0;
    int l, w;
    HSD_Particle* q;
    for (l = 0; l < 16; l++) {
        for (w = 0; w < 2; w++) {
            for (q = fx_head(l, w); q != NULL; q = q->next) {
                n++;
            }
        }
    }
    return n;
}

/* The texture psDispParticles binds for pp (NULL when it binds none: then a DispTexture particle is not drawn). */
static uint32_t fx_rgba(const uint8_t* c)
{
    return (uint32_t) c[0] | ((uint32_t) c[1] << 8) | ((uint32_t) c[2] << 16) | ((uint32_t) c[3] << 24);
}

/* The texture psDispParticles binds for pp (NULL when it binds none: then a DispTexture particle is not drawn).
 * *pal = the palette index it loads for C4/C8 (0xFF none); fmt/w/h of the group in *fmt and *wh. */
static const void* fx_ptcl_image(const HSD_Particle* pp, uint32_t* pal, uint32_t* fmt_out, uint32_t* wh)
{
    const HSD_PSTexGroup* tg;
    const DiscU32* table;
    const void* image;
    u32 fmt;
    *pal = 0xFF;
    *fmt_out = 0xFFFFFFFFu;
    *wh = 0;
    if (pp->bank >= 65 || psTexGroupArray[pp->bank] == NULL) {
        return NULL;
    }
    /* The display reads groups[texGroup] unchecked; here a group past the bank's count is "none". */
    if ((int) pp->texGroup >= psFormGroupArray[pp->bank] || !mtbg_readable(&psTexGroupArray[pp->bank][pp->texGroup], 4)) {
        return NULL;
    }
    tg = PS_TEXGROUP(pp->bank, pp->texGroup);
    if (tg == NULL || !mtbg_readable(tg, sizeof *tg)) {
        return NULL;
    }
    fmt = tg->fmt;
    *fmt_out = fmt;
    *wh = (tg->width & 0xFFFFu) | ((tg->height & 0xFFFFu) << 16);
    table = (const DiscU32*) tg->texTable;
    if (pp->poseNum >= tg->num || !mtbg_readable(&table[pp->poseNum], 4)) {
        return NULL;
    }
    image = DP(void, table[pp->poseNum].v);
    if (fmt == GX_TF_C4 || fmt == GX_TF_C8) {
        u32 pal_num = (tg->palflag & 1) ? 1 : (tg->palnum != 0 ? tg->palnum : tg->num);
        u32 pal_idx;
        if (pp->palNum != 0xFF) {
            pal_idx = pp->palNum;
        } else if (!(pp->kind & ComTLUT)) {
            pal_idx = pp->poseNum;
        } else {
            pal_idx = 0;
        }
        if (pal_idx >= pal_num) {
            return NULL;
        }
        *pal = pal_idx & 0xFFu;
    }
    return image;
}

static void fx_particle(const HSD_Particle* pp, int pass, uint32_t order, MtbParticle* o)
{
    f32 pos[3], prev[3];
    u32 te;
    uint8_t c0[4], c1[4];
    uint32_t pal = 0xFF, fmt = 0xFFFFFFFFu, wh = 0, ref0, ref1;
    memset(o, 0, sizeof *o);
    o->size = pp->size;
    o->rotate = pp->rotate;
    o->trail = pp->trail;
    o->scale[0] = o->scale[1] = 1.0F;
    /* psSetupTev clears PrimEnv (in pp->kind itself) when there is no texture to blend: the display sees it cleared. */
    te = pp->kind & 0x80100480u;
    o->kind = (te == 0x80000080u || te == 0x80u || te == 0x100080u || te == 0x80100080u) ? (pp->kind & ~0x80u) : pp->kind;
    fx_prim_env(pp, c0, c1);
    o->prim = fx_rgba(c0);
    o->env = fx_rgba(c1);
    fx_mat_amb(pp, c0, c1);
    o->mat = fx_rgba(c0);
    o->amb = fx_rgba(c1);
    if (pp->aCmpCount != 0) {
        s32 scale = (65536 * pp->aCmpRemain) / pp->aCmpCount;
        ref0 = (u8) (((pp->aCmpParam1Target << 16) + scale * (pp->aCmpParam1 - pp->aCmpParam1Target)) >> 16);
        ref1 = (u8) (((pp->aCmpParam2Target << 16) + scale * (pp->aCmpParam2 - pp->aCmpParam2Target)) >> 16);
    } else {
        ref0 = pp->aCmpParam1;
        ref1 = pp->aCmpParam2;
    }
    o->acmp = (uint32_t) pp->aCmpMode | (ref0 << 8) | (ref1 << 16) | ((uint32_t) pp->linkNo << 24);
    o->life = pp->life;
    o->idnum = pp->idnum;
    o->order = order;
    o->uid = (uint32_t) (uintptr_t) pp;
    if (pass == 1) {
        o->flags |= MTB_FXP_EDGE_PASS;
    }
    if (pp->kind & DispPoint) {
        o->flags |= MTB_FXP_POINT;
    }

    /* The point one step back (Trail's tail and the Trail/DirVec angle): psDispSub and psDispSubAppSRT. */
    pos[0] = pp->pos.x; pos[1] = pp->pos.y; pos[2] = pp->pos.z;
    if (!(pp->kind & Tornado) || fx_tornado_last(pp, &prev[0], &prev[1], &prev[2]) < 0) {
        if (pp->kind & Tornado) {
            o->flags |= MTB_FXP_TORNADO_NOGEN;
        }
        prev[0] = pp->pos.x - pp->vel.x;
        prev[1] = pp->pos.y - pp->vel.y;
        prev[2] = pp->pos.z - pp->vel.z;
    }
    if (pp->appsrt != NULL && mtbg_readable(pp->appsrt, sizeof *pp->appsrt)) {
        const HSD_psAppSRT* s = pp->appsrt;
        Mtx m;
        o->flags |= MTB_FXP_APPSRT;
        if (s->status != PS_APPSTATUS_STILL) {
            /* psDispSubAppSRT recomputes mmtx this way at display; STILL keeps the stored one. */
            Vec3 sc = s->scale, tr = s->translate, rt;
            rt.x = s->rot.x; rt.y = s->rot.y; rt.z = s->rot.z;
            HSD_MtxSRT(m, &sc, &rt, &tr, NULL);
        } else {
            memcpy(m, s->mmtx, sizeof m);
        }
        /* x94 / x98: the lengths of the first two columns (the view matrix is rigid, so view * mmtx has the same). */
        o->scale[0] = sqrtf(m[0][0] * m[0][0] + m[1][0] * m[1][0] + m[2][0] * m[2][0]);
        o->scale[1] = sqrtf(m[0][1] * m[0][1] + m[1][1] * m[1][1] + m[2][1] * m[2][1]);
        if (s->xA2 != 0) {
            /* smtx becomes view * translate with the view's scale only: no AppSRT rotation or scale on the offset. */
            o->flags |= MTB_FXP_APPSRT_TRANSLATE;
            o->pos[0] = s->translate.x + pos[0]; o->pos[1] = s->translate.y + pos[1]; o->pos[2] = s->translate.z + pos[2];
            o->prev[0] = s->translate.x + prev[0]; o->prev[1] = s->translate.y + prev[1]; o->prev[2] = s->translate.z + prev[2];
        } else {
            fx_mul(m, pos, o->pos);
            fx_mul(m, prev, o->prev);
        }
    } else {
        memcpy(o->pos, pos, sizeof pos);
        memcpy(o->prev, prev, sizeof prev);
    }

    if (pp->kind & DispTexture) {
        if (fx_ptcl_image(pp, &pal, &fmt, &wh) == NULL) {
            o->flags |= MTB_FXP_NO_IMAGE;
        }
    }
    o->tex = (uint32_t) pp->bank | ((uint32_t) pp->texGroup << 8) | ((uint32_t) pp->poseNum << 16) | (pal << 24);
    o->tex_fmt = fmt;
    o->tex_wh = wh;
    if (pass != 0 && !(pp->size < FX_EPS) && !(o->flags & MTB_FXP_NO_IMAGE)) {
        o->flags |= MTB_FXP_DRAWN;
    }
}

static int32_t fx_read_particles(MtbParticle* out, int32_t cap)
{
    int32_t total, i, n;
    if (s_state == ST_NONE) {
        return MTB_E_STATE;
    }
    total = fx_count_particles();
    if (out == NULL || cap <= 0) {
        return total;
    }
    fx_order();
    n = s_fx.n < cap ? s_fx.n : cap;
    for (i = 0; i < n; i++) {
        fx_particle(s_fx.p[i], s_fx.pass[i], (uint32_t) i, &out[i]);
    }
    return total;
}

/* ---- effect models ----------------------------------------------------------------------------------------------- */

static int fx_is_effect(const HSD_GObj* g)
{
    return g != NULL && g->classifier == HSD_GOBJ_CLASS_EFFECT && g->obj_kind == HSD_GObj_JObjKind && g->hsd_obj != NULL &&
           g->user_data != NULL && g->user_data_remove_func == efLib_remove_user_data;
}

static HSD_GObj* mtbfx_effect_gobj(uint32_t uid)
{
    int pl;
    HSD_GObj* g;
    if (uid == 0) {
        return NULL;
    }
    for (pl = HSD_GOBJ_PLINK_EFFECT_UNK0; pl <= HSD_GOBJ_PLINK_EFFECT_UNK1; pl++) {
        for (g = HSD_GObjPLinkHead[pl]; g != NULL; g = g->next) {
            if ((uint32_t) (uintptr_t) g == uid && fx_is_effect(g)) {
                return g;
            }
        }
    }
    return NULL;
}

/* The first PObj display list of a live tree (pre-order like pose_collect, DObjs of non-instance joints). */
static const void* fx_first_display_live(HSD_JObj* root)
{
    HSD_JObj* j = root;
    int n = 0;
    while (j != NULL && n++ < POSE_MAXJ) {
        HSD_DObj* d;
        for (d = HSD_JObjGetDObj(j); d != NULL; d = d->next) {
            HSD_PObj* p;
            for (p = d->pobj; p != NULL; p = p->next) {
                if (p->display != NULL) {
                    return p->display;
                }
            }
        }
        if (!(j->flags & JOBJ_INSTANCE) && j->child != NULL) {
            j = j->child;
            continue;
        }
        while (j != NULL && j != root && j->next == NULL) {
            j = j->parent;
        }
        j = (j == NULL || j == root) ? NULL : j->next;
    }
    return NULL;
}

/* The same over a disc HSD_Joint tree (the EF_EffectDesc's model), every pointer checked before it is followed. */
static const void* fx_first_display_desc(const HSD_Joint* root)
{
    const HSD_Joint* stack[64];
    int sp = 0, n = 0;
    if (root == NULL) {
        return NULL;
    }
    stack[sp++] = root;
    while (sp > 0 && n++ < FX_MAXNODE) {
        const HSD_Joint* j = stack[--sp];
        const HSD_Joint* c;
        const HSD_Joint* x;
        if (!mtbg_readable(j, sizeof *j)) {
            return NULL;
        }
        if (!(j->flags & (JOBJ_PTCL | JOBJ_SPLINE))) {
            const HSD_DObjDesc* d = DP(HSD_DObjDesc, j->u.dobjdesc);
            int nd = 0;
            while (d != NULL && nd++ < 64 && mtbg_readable(d, sizeof *d)) {
                const HSD_PObjDesc* p = DP(HSD_PObjDesc, d->pobjdesc);
                int np = 0;
                while (p != NULL && np++ < 64 && mtbg_readable(p, sizeof *p)) {
                    if (p->display != 0) {
                        return DP(void, p->display);
                    }
                    p = DP(HSD_PObjDesc, p->next);
                }
                d = DP(HSD_DObjDesc, d->next);
            }
        }
        /* pre-order: the child first, then the next sibling */
        x = DP(HSD_Joint, j->next);
        c = (j->flags & JOBJ_INSTANCE) ? NULL : DP(HSD_Joint, j->child);
        if (x != NULL && sp < 64) {
            stack[sp++] = x;
        }
        if (c != NULL && sp < 64) {
            stack[sp++] = c;
        }
    }
    return NULL;
}

/* (bank, model) of an effect GObj: the EF_EffectDesc of a loaded bank whose model has the same first display list
 * (HSD_JObjLoadJoint keeps the PObj's display pointer into the file). -1/-1 when nothing matches (a model without
 * geometry: nothing to draw). */
static void fx_identify(HSD_GObj* g, int32_t* bank, int32_t* model)
{
    const void* disp = fx_first_display_live((HSD_JObj*) g->hsd_obj);
    int b, i;
    *bank = -1;
    *model = -1;
    if (disp == NULL) {
        return;
    }
    for (b = 0; b < 51; b++) {
        const EF_EffectDesc* descs = (const EF_EffectDesc*) efAsync_DatEntries[b].data;
        if (descs == NULL || efAsync_DatEntries[b].ef_DAT_file == NULL) {
            continue;
        }
        for (i = 0; i < FX_MAXDESC; i++) {
            const HSD_Joint* jd;
            f32 life;
            if (!mtbg_readable(&descs[i], sizeof descs[i])) {
                break;
            }
            life = descs[i].lifetime;
            if (!(life >= 0.0F && life < 1.0e6F)) { /* past the table (or NaN): stop */
                break;
            }
            jd = DP(HSD_Joint, descs[i].model_desc.joint);
            if (jd == NULL || !mtbg_readable(jd, sizeof *jd)) {
                continue;
            }
            if (fx_first_display_desc(jd) == disp) {
                *bank = b;
                *model = i;
                return;
            }
        }
    }
}

static void mtbfx_effect_article(HSD_GObj* g, MtbPoseHeaderExt* x)
{
    int32_t bank, model;
    fx_identify(g, &bank, &model);
    x->art_source = MTB_ART_NONE;
    x->art_index = -1;
    x->art_owner_kind = -1;
    if (bank >= 0) {
        x->art_source = MTB_ART_EFFECT;
        x->art_index = model;
        x->art_owner_kind = bank;
        x->pose_flags |= MTB_PX_ARTICLE;
    }
}

static int32_t fx_owner_slot(const HSD_GObj* parent)
{
    int s, e;
    if (parent == NULL) {
        return -1;
    }
    if (parent->user_data != NULL && parent->classifier == HSD_GOBJ_CLASS_FIGHTER) {
        /* v2.50 (agent:phantoms-unlimited): an effect of a pool phantom is owned by its handle (v2.49: its slot 4..5), whether or
         * not it is the profile slot's anchor */
        int pi = mtbgr_pool_index_of_fighter(parent->user_data);
        if (pi >= 0) {
            return MTB_PHANTOM_HANDLE_BASE + pi;
        }
    }
    for (s = 0; s < MTB_ENGINE_SLOTS; s++) {
        for (e = 0; e < 2; e++) {
            if (((s < MTB_MAX_SLOTS && s_cfg[s].used) || mtbgr_is_phantom(s)) && Player_GetEntityAtIndex(s, e) == parent) {
                return s;
            }
        }
    }
    return -1;
}

/* Position of g in its gx link's draw list (HSD_GObjGXLinkHead, next_gx): the render order within the link. */
static uint32_t fx_gx_position(const HSD_GObj* g)
{
    const HSD_GObj* q;
    uint32_t k = 0;
    if (g->gx_link >= HSD_GObjLibInitData.gx_link_max) {
        return 0xFFFFu;
    }
    for (q = HSD_GObjGXLinkHead[g->gx_link]; q != NULL && k < 0xFFFFu; q = q->next_gx, k++) {
        if (q == g) {
            return k;
        }
    }
    return 0xFFFFu;
}

static int32_t fx_read_effects(MtbEffect* out, int32_t cap)
{
    int pl;
    int32_t n = 0;
    HSD_GObj* g;
    if (s_state == ST_NONE) {
        return MTB_E_STATE;
    }
    for (pl = HSD_GOBJ_PLINK_EFFECT_UNK0; pl <= HSD_GOBJ_PLINK_EFFECT_UNK1; pl++) {
        for (g = HSD_GObjPLinkHead[pl]; g != NULL; g = g->next) {
            const EF_Effect* ef;
            MtbEffect* o;
            if (!fx_is_effect(g)) {
                continue;
            }
            if (out != NULL && n < cap) {
                ef = (const EF_Effect*) g->user_data;
                o = &out[n];
                memset(o, 0, sizeof *o);
                o->uid = (uint32_t) (uintptr_t) g;
                fx_identify(g, &o->bank, &o->model);
                o->owner_slot = fx_owner_slot(ef->parent_gobj);
                o->lifetime = ef->lifetime;
                o->state = ef->state_flags;
                o->links = (uint32_t) g->p_link | ((uint32_t) g->gx_link << 8) | ((uint32_t) g->render_priority << 16);
                o->order = ((uint32_t) g->gx_link << 16) | fx_gx_position(g);
                if (((HSD_JObj*) g->hsd_obj)->flags & JOBJ_HIDDEN) {
                    o->flags |= MTB_FXE_ROOT_HIDDEN;
                }
                if (ef->attach_jobj != NULL) {
                    o->flags |= MTB_FXE_ATTACHED;
                }
                if (ef->is_async) {
                    o->flags |= MTB_FXE_ASYNC;
                }
            }
            n++;
        }
    }
    return n;
}

/* ---- effect materials -------------------------------------------------------------------------------------------- */

static uint32_t fx_fnv(uint32_t h, const void* p, uint32_t n)
{
    const unsigned char* c = (const unsigned char*) p;
    while (n--) {
        h ^= *c++;
        h *= 16777619u;
    }
    return h;
}

/* Bytes of a GX texture (block layout): the size the converter hashes too (tools/model_convert Effects.cs). */
uint32_t mtbfx_gx_size(uint32_t fmt, uint32_t w, uint32_t h)
{
    uint32_t bw, bh, bb;
    switch (fmt) {
    case GX_TF_I4: case GX_TF_C4: case GX_TF_CMPR: bw = 8; bh = 8; bb = 32; break;
    case GX_TF_I8: case GX_TF_IA4: case GX_TF_C8: bw = 8; bh = 4; bb = 32; break;
    case GX_TF_IA8: case GX_TF_RGB565: case GX_TF_RGB5A3: case GX_TF_C14X2: bw = 4; bh = 4; bb = 32; break;
    case GX_TF_RGBA8: bw = 4; bh = 4; bb = 64; break;
    default: return 0;
    }
    return ((w + bw - 1) / bw) * ((h + bh - 1) / bh) * bb;
}

static void fx_tobj(const HSD_TObj* t, MtbFxTex* o)
{
    const struct HSD_ImageDesc* id = t->imagedesc;
    uint32_t tlut_fmt = 0xFF;
    memset(o, 0, sizeof *o);
    o->tobj_flags = t->flags;
    o->repeat_src = (uint32_t) t->repeat_s | ((uint32_t) t->repeat_t << 8) | (((uint32_t) t->src & 0xFFu) << 16);
    o->blending = t->blending;
    o->translate[0] = t->translate.x; o->translate[1] = t->translate.y; o->translate[2] = t->translate.z;
    o->scale[0] = t->scale.x; o->scale[1] = t->scale.y; o->scale[2] = t->scale.z;
    o->rotate[0] = t->rotate.x; o->rotate[1] = t->rotate.y; o->rotate[2] = t->rotate.z;
    o->format = 0xFFFFFFFFu;
    if (id != NULL && mtbg_readable(id, sizeof *id)) {
        const void* img = DP(void, id->image_ptr);
        uint32_t fmt = id->format, w = id->width, h = id->height, sz = mtbfx_gx_size(fmt, w, h);
        o->format = fmt;
        o->size = (w & 0xFFFFu) | ((h & 0xFFFFu) << 16);
        if (img != NULL && sz != 0 && mtbg_readable(img, sz)) {
            uint32_t hh = fx_fnv(2166136261u, img, sz);
            if ((fmt == GX_TF_C4 || fmt == GX_TF_C8 || fmt == GX_TF_C14X2) && t->tlut != NULL &&
                mtbg_readable(t->tlut, sizeof *t->tlut) && t->tlut->lut != NULL &&
                mtbg_readable(t->tlut->lut, (size_t) t->tlut->n_entries * 2u)) {
                hh = fx_fnv(hh, t->tlut->lut, (uint32_t) t->tlut->n_entries * 2u);
                tlut_fmt = (uint32_t) t->tlut->fmt & 0xFFu;
            }
            o->image_hash = hh;
            o->flags |= MTB_FXT_IMAGE;
        }
    }
    o->sampling = ((uint32_t) t->wrap_s & 0xFFu) | (((uint32_t) t->wrap_t & 0xFFu) << 8) |
                  (((uint32_t) t->magFilt & 0xFFu) << 16) | (tlut_fmt << 24);
    if (t->tev != NULL && mtbg_readable(t->tev, sizeof *t->tev)) {
        const HSD_TObjTev* v = t->tev;
        uint8_t c[4];
        o->tev_active = v->active;
        o->tev_ops = (uint32_t) v->color_op | ((uint32_t) v->alpha_op << 8) | ((uint32_t) v->color_bias << 16) | ((uint32_t) v->alpha_bias << 24);
        o->tev_scale = (uint32_t) v->color_scale | ((uint32_t) v->alpha_scale << 8) | ((uint32_t) v->color_clamp << 16) |
                       ((uint32_t) v->alpha_clamp << 24);
        o->tev_cin = (uint32_t) v->color_a | ((uint32_t) v->color_b << 8) | ((uint32_t) v->color_c << 16) | ((uint32_t) v->color_d << 24);
        o->tev_ain = (uint32_t) v->alpha_a | ((uint32_t) v->alpha_b << 8) | ((uint32_t) v->alpha_c << 16) | ((uint32_t) v->alpha_d << 24);
        c[0] = v->konst.r; c[1] = v->konst.g; c[2] = v->konst.b; c[3] = v->konst.a;
        o->konst = fx_rgba(c);
        c[0] = v->tev0.r; c[1] = v->tev0.g; c[2] = v->tev0.b; c[3] = v->tev0.a;
        o->tev0 = fx_rgba(c);
        c[0] = v->tev1.r; c[1] = v->tev1.g; c[2] = v->tev1.b; c[3] = v->tev1.a;
        o->tev1 = fx_rgba(c);
    }
}

static int32_t fx_read_material(uint32_t uid, MtbFxMaterial* out, int32_t cap)
{
    HSD_GObj* g;
    HSD_JObj* root;
    int n, i;
    int32_t nd = 0;
    if (s_state == ST_NONE) {
        return MTB_E_STATE;
    }
    g = mtbfx_effect_gobj(uid);
    if (g == NULL) {
        return MTB_E_ARG;
    }
    root = (HSD_JObj*) g->hsd_obj;
    n = pose_collect(root); /* s_pp.j: private, the same pre-order as the pose snapshot */
    if (n < 0) {
        return MTB_E_INTERNAL;
    }
    for (i = 0; i < n; i++) {
        HSD_JObj* j = s_pp.j[i];
        HSD_DObj* d;
        for (d = HSD_JObjGetDObj(j); d != NULL; d = d->next, nd++) {
            MtbFxMaterial* o;
            const HSD_MObj* mo;
            const HSD_TObj* t;
            int k;
            if (out == NULL || nd >= cap) {
                continue;
            }
            o = &out[nd];
            memset(o, 0, sizeof *o);
            o->dobj = nd;
            o->joint = i;
            o->jobj_flags = j->flags;
            o->dobj_flags = d->flags;
            mo = d->mobj;
            if (mo == NULL || !mtbg_readable(mo, sizeof *mo)) {
                continue;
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
                o->alpha = mo->mat->alpha;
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
    }
    return nd;
}

/* ---- banks -------------------------------------------------------------------------------------------------------- */

static int32_t fx_read_banks(MtbFxBank* out, int32_t cap)
{
    int b;
    int32_t n = 0;
    if (s_state == ST_NONE) {
        return MTB_E_STATE;
    }
    for (b = 0; b < 51; b++) {
        const char* f = efAsync_DatEntries[b].ef_DAT_file;
        MtbFxBank* o;
        if (f == NULL) {
            continue;
        }
        if (out != NULL && n < cap) {
            size_t len = strlen(f);
            o = &out[n];
            memset(o, 0, sizeof *o);
            o->index = b;
            memcpy(o->file, f, len < sizeof o->file - 1 ? len : sizeof o->file - 1); /* NUL-padded ASCII */
            if (efAsync_DatEntries[b].data != NULL) {
                o->flags |= MTB_FXB_LOADED;
            }
            if (psTexGroupArray[b] != NULL) {
                o->flags |= MTB_FXB_PTCL;
                o->n_tex_groups = psFormGroupArray[b];
            }
        }
        n++;
    }
    return n;
}

/* ---- the entry points (mtb_guard.c brackets each in the fault guard) --------------------------------------------- */

static int32_t fx_guarded(int32_t r, uint32_t before)
{
    /* A defence, not the mechanism: nothing above allocates, so the arena counter must not move. */
    return mtbo_arena_used() != before ? MTB_E_MUTATED : r;
}

int32_t mtbi_read_particles(MtbParticle* out, int32_t cap)
{
    uint32_t before = mtbo_arena_used();
    return fx_guarded(fx_read_particles(out, cap), before);
}

int32_t mtbi_read_effects(MtbEffect* out, int32_t cap)
{
    uint32_t before = mtbo_arena_used();
    return fx_guarded(fx_read_effects(out, cap), before);
}

int32_t mtbi_read_effect_material(uint32_t uid, MtbFxMaterial* out, int32_t cap)
{
    uint32_t before = mtbo_arena_used();
    return fx_guarded(fx_read_material(uid, out, cap), before);
}

int32_t mtbi_read_fx_banks(MtbFxBank* out, int32_t cap)
{
    uint32_t before = mtbo_arena_used();
    return fx_guarded(fx_read_banks(out, cap), before);
}

int32_t mtbi_fx_info(MtbFxInfo* out)
{
    memset(out, 0, sizeof *out);
    out->magic = MTB_FX_MAGIC;
    out->version = MTB_FX_VERSION;
    out->size = (uint32_t) sizeof *out;
    out->particle_size = (uint32_t) sizeof(MtbParticle);
    out->effect_size = (uint32_t) sizeof(MtbEffect);
    out->material_size = (uint32_t) sizeof(MtbFxMaterial);
    out->bank_size = (uint32_t) sizeof(MtbFxBank);
    out->max_ordered = FX_MAXP;
    return MTB_OK;
}
