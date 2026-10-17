// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_resid3.c -- agent:engine-resid3 (MTB v2.16), MeleeTerraria docs/ENGINE_RESIDUALS_3.md.
 *
 * Game side (compiled with the game's flags, its statics renamed into the rollback sections like mtb_core.c):
 *  - mtbr3_fmad: a correctly rounded double fused multiply-add, the Gekko's `fmadd` (double precision, one rounding), for
 *    the statements core/resid3_src.py routes here (tag nanafollow: Nana's pull towards Popo, main.dol 0x800B0C50 and
 *    0x800B0C6C). mingw's fma() is not used: its CRT computes in x87 extended precision (64-bit significand), which
 *    cannot hold the 106-bit product.
 *  - the start lock (mtb_set_start_lock): Melee VS creates the fighters with their input disabled (Fighter_Create ends
 *    with ftLib_DisableInput, fighter.c) and enables it on "GO" (fn_8016B7F8 -> ftLib_EnableAllInput, gmvs.c), 84 frames
 *    after the first frame of the match (Slippi frame -123 -> -39). The DLL enables it at the creation (as
 *    gm_Scene_Training_OnEnter does), so a CPU's input -- Nana's -- acts during the entrance. With a lock of N > 0 the
 *    creation leaves the input disabled and the step whose frame index (steps since the creation) is N enables it
 *    before the frame's procs. 0 (the default) = the v2.5 behaviour. The value is rollback state (.mlb).
 *  - mtb_resid3_fixes: which game-code fixes of core/resid3_src.py this DLL was built with (a pure read).
 *  - the lava device (mtb_set_lava / mtb_set_lava_rects, MeleeTerraria docs/LAVA_BRINSTAR.md): Brinstar's acid, by the
 *    game's own stage-hazard path. grZebes_801D9758 registers ftCo_800C07F8(gobj, 3, grZebes_801DCBFC); every frame
 *    Fighter_procAttackColl -> ftColl_8007BAC0 asks that callback for each fighter not intangible/invincible whose
 *    bury_timer_2 is 0 (ftCo_800C0A28, type 3), and on true ftCo_800C08A0 logs the hit descriptor the callback returned
 *    (yakumono_param+0x2C of GrZe.dat) as a ground hit -- no shield check -- and sets bury_timer_2 =
 *    p_ftCommonData->bury_timer_unk3; ftCo_800C0A98 counts it down on a Brinstar-kind stage. Here the same registration
 *    is made with mtbr3_lava_cb, which answers from the host's lava rectangles instead of the acid's height, and every
 *    fighter's bury_grkind is Gr_Kind_Zebes while the device is on, so the game's own countdown runs.
 */
#define MTB_BUILD 1
#include <stdint.h>
#include <string.h>
#include <math.h>
#include "mtb.h"
#include "mtb_internal.h"
#include <melee/ft/forward.h>
#include <melee/ft/types.h>
#include <melee/ft/ftdevice.h>
#include <melee/ft/inlines.h>
#include <melee/gr/forward.h>
#include <melee/lb/forward.h>
#include <sysdolphin/baselib/gobj.h>

void ftLib_EnableAllInput(void); /* ft/ftlib.c */
extern struct ftDeviceUnk3 ft_80459A8C[1]; /* ft/ftdevice.c: the fighters' "device coll" table (one entry) */
extern int ft_804D6570;                    /* its count */

#ifndef MTB_RESID3_FIXES_BUILT
#define MTB_RESID3_FIXES_BUILT 0u
#endif

/* ---- mtbr3_fmad ----
 * a*b is exact in binary128 (53 + 53 <= 113 significant bits; no overflow or underflow for the game's values). The sum
 * with c is rounded to 113 bits; TwoSum (Knuth, exact in any binary format with round-to-nearest) gives its error e. If e
 * is not 0 and the 113-bit result is even, it steps one unit towards the exact value: round-to-odd at 113 bits. One
 * round-to-nearest of a round-to-odd value at a precision >= p + 2 equals a single round-to-nearest of the exact value
 * (Boldo & Melquiond, IEEE TC 2008), and 113 >= 53 + 2, so the conversion to double is the fmadd's single rounding.
 * Inf/NaN pass through as the IEEE result. The game's flags (-ffp-contract=off -fno-fast-math) keep TwoSum as written;
 * binary128 is GCC's software __float128 (libgcc), round-to-nearest-even. */
double mtbr3_fmad(double a, double b, double c)
{
    __float128 p = (__float128) a * (__float128) b; /* exact */
    __float128 qc = (__float128) c;
    __float128 s = p + qc;
    uint64_t w[2];
    __builtin_memcpy(w, &s, sizeof w); /* little-endian: w[0] = low 64 bits of the significand */
    if ((w[1] & 0x7FFF000000000000ULL) == 0x7FFF000000000000ULL) {
        return (double) s; /* inf or NaN */
    }
    if ((w[0] & 1u) == 0) {
        __float128 bv = s - p;
        __float128 e = (p - (s - bv)) + (qc - bv); /* p + c == s + e exactly */
        if (e != 0) {
            /* inexact and even: one ulp towards the exact value. s != 0 (a sum that rounds to 0 is exact). */
            int up = (e > 0) == (s > 0);
            if (up) {
                if (++w[0] == 0) {
                    w[1]++;
                }
            } else {
                if (w[0]-- == 0) {
                    w[1]--;
                }
            }
            __builtin_memcpy(&s, w, sizeof w);
        }
    }
    return (double) s;
}

/* ---- start lock ---- */
static int32_t s_r3_go; /* 0 = input enabled at the creation (v2.5); N > 0 = enabled at the start of step N */

int mtbr3_start_locked(void)
{
    return s_r3_go > 0;
}

static void lava_before_frame(void);

void mtbr3_before_frame(uint32_t frame)
{
    if (s_r3_go > 0 && frame == (uint32_t) s_r3_go) {
        ftLib_EnableAllInput(); /* fn_8016B7F8's "GO" */
    }
    lava_before_frame();
}

int32_t mtbi_set_start_lock(int32_t go_frame)
{
    int32_t st = mtbi_lifecycle();
    if (go_frame == -1) {
        return st == 0 ? MTB_E_STATE : s_r3_go;
    }
    if (st != 1) { /* after mtb_init, before mtb_create_fighters */
        return MTB_E_STATE;
    }
    if (go_frame < 0 || go_frame > MTB_START_LOCK_MAX) {
        return MTB_E_ARG;
    }
    s_r3_go = go_frame;
    return MTB_OK;
}

MTB_API int32_t mtb_resid3_fixes(uint32_t* out)
{
    if (out == NULL) {
        return MTB_E_ARG;
    }
    *out = MTB_RESID3_FIXES_BUILT;
    return MTB_OK;
}

/* ---- the lava device (Brinstar's acid) ---- all of it rollback state (.mlb) */
static int s_lava_on;                      /* a descriptor was given */
static int s_lava_registered;              /* the device sits in ft_80459A8C */
static lbColl_80008D30_arg1 s_lava_desc;   /* the 0x24-byte hit descriptor, big-endian like GrZe.dat's (DISC_STRUCT) */
static MtbLavaRect s_lava_rects[MTB_LAVA_MAX_RECTS];
static int32_t s_lava_n;
static HSD_GObj s_lava_gobj;               /* the device's "ground": stored by ftCo_800C07F8 and in the damage log entry
                                            * (ftColl_80076764); never dereferenced for a type-3 hit (ftColl_8007A06C
                                            * case 3 reads only the descriptor; ftColl_8007861C gets attacker NULL) */
uint32_t mtbr3_lava_hits;                  /* times the callback said "in the lava" (for the host's tests) */

/* grZebes_801DCBFC's place: true when the fighter's position (ftLib_GetPos = cur_pos, the point Melee compares with
 * the acid's height) is inside one of the host's lava rectangles; *out = the descriptor, as Melee hands yakumono_param's.
 * Melee's entry splash (Ground_801C43A4) and sounds (0x61A82, 0x66) are the stage's, not here. */
static bool mtbr3_lava_cb(Ground_GObj* ground, Fighter_GObj* gobj, Vec3* out)
{
    Fighter* fp = GET_FIGHTER(gobj);
    float x = fp->cur_pos.x, y = fp->cur_pos.y;
    int32_t i;
    (void) ground;
    for (i = 0; i < s_lava_n; i++) {
        const MtbLavaRect* r = &s_lava_rects[i];
        if (x >= r->x0 && x <= r->x1 && y >= r->y_bottom && y < r->y_top) {
            *(DynamicsDesc**) out = (DynamicsDesc*) &s_lava_desc;
            mtbr3_lava_hits++;
            return true;
        }
    }
    return false;
}

static void lava_register(void)
{
    if (s_lava_registered || ft_80459A8C[0].ground != NULL) {
        return; /* the table has one entry; a stage device would own it (the DLL loads none) */
    }
    ftCo_800C07F8((Ground_GObj*) &s_lava_gobj, BuryType_Unk3, (void*) mtbr3_lava_cb); /* grZebes_801D9758 */
    s_lava_registered = 1;
}

static void lava_unregister(void)
{
    if (s_lava_registered && ft_80459A8C[0].ground == (Ground_GObj*) &s_lava_gobj) {
        ft_80459A8C[0].ground = NULL;
        ft_80459A8C[0].type = 0;
        ft_80459A8C[0].active_cb = NULL;
        ft_804D6570--;
    }
    s_lava_registered = 0;
}

void mtbr3_after_create(void)
{
    if (s_lava_on) {
        lava_register();
    }
}

static void lava_before_frame(void)
{
    HSD_GObj* cur;
    if (!s_lava_registered) {
        return;
    }
    /* Brinstar's countdown of bury_timer_2 (ftCo_800C0A98 runs it only for these stage kinds); ftCo_800C09B4 resets the
     * kind at every spawn, so it is set again before every frame. */
    for (cur = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_FIGHTER]; cur != NULL; cur = cur->next) {
        GET_FIGHTER(cur)->bury_grkind = Gr_Kind_Zebes;
    }
}

int32_t mtbi_set_lava(const MtbLava* lv)
{
    int32_t st = mtbi_lifecycle();
    if (st == 0) {
        return MTB_E_STATE;
    }
    if (lv == NULL) {
        lava_unregister();
        s_lava_on = 0;
        return MTB_OK;
    }
    if (lv->size != sizeof(MtbLava) || lv->reserved[0] || lv->reserved[1] || lv->reserved[2] || lv->damage == 0 ||
        lv->damage > 500 || lv->kb_angle < 0 || lv->kb_angle > 361 || lv->kb_growth > 500 || lv->set_kb > 500 ||
        lv->base_kb > 500 || lv->element > HitElement_Ice || lv->sfx_severity < 0 || lv->sfx_severity > 5 ||
        lv->sfx_kind < 0 || lv->sfx_kind > 255)
    {
        return MTB_E_ARG;
    }
    memset(&s_lava_desc, 0, sizeof s_lava_desc);
    s_lava_desc.state = HitCapsule_Enabled;
    s_lava_desc.damage = lv->damage;
    s_lava_desc.kb_angle = lv->kb_angle;
    s_lava_desc.unkC = lv->kb_growth;
    s_lava_desc.unk10 = lv->set_kb;
    s_lava_desc.unk14 = lv->base_kb;
    s_lava_desc.element = lv->element;
    s_lava_desc.sfx_severity = lv->sfx_severity;
    s_lava_desc.sfx_kind = lv->sfx_kind;
    s_lava_on = 1;
    if (st == 2) {
        lava_register();
    }
    return MTB_OK;
}

int32_t mtbi_set_lava_rects(const MtbLavaRect* r, int32_t n)
{
    int32_t i;
    if (mtbi_lifecycle() == 0) {
        return MTB_E_STATE;
    }
    if (n < 0 || n > MTB_LAVA_MAX_RECTS || (n > 0 && r == NULL)) {
        return MTB_E_ARG;
    }
    for (i = 0; i < n; i++) {
        if (!isfinite(r[i].x0) || !isfinite(r[i].x1) || !isfinite(r[i].y_bottom) || !isfinite(r[i].y_top) ||
            r[i].x0 > r[i].x1 || r[i].y_bottom > r[i].y_top)
        {
            return MTB_E_ARG;
        }
    }
    if (n > 0) {
        memcpy(s_lava_rects, r, (size_t) n * sizeof *r);
    }
    s_lava_n = n;
    return MTB_OK;
}

int32_t mtbi_read_lava(MtbLavaState* out)
{
    if (out == NULL || out->size != sizeof(MtbLavaState)) {
        return MTB_E_ARG;
    }
    memset(out, 0, sizeof *out);
    out->size = sizeof *out;
    out->on = s_lava_on;
    out->registered = s_lava_registered;
    out->rects = s_lava_n;
    out->hits = mtbr3_lava_hits;
    return MTB_OK;
}
