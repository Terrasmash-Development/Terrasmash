// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_grab.c -- NPC grabs through a phantom victim and the body block, MTB v2.44 (agent:d2b-grabs, task d2b-grabs).
 * v2.49 (agent:native-v249, MeleeTerraria rows 63 and 91; mtb.h "native-v249 (v2.49)" 1-2): a POOL of phantoms (one per free
 * engine-only slot 4..5, each grabbed / swallowed / buried / parked on its own) and Nana's grab (MTB_GRAB_FLAG_SUB: the drain in her
 * own Fighter_procGrabColl).
 * v2.50 (agent:phantoms-unlimited, task phantoms-unlimited phase 1; mtb.h "phantoms-unlimited (v2.50)"): the phantoms leave
 * player_slots: a pool of MTB_PHANTOM_POOL_MAX Sandbags made by Fighter_Create directly (only the first, the anchor, is the profile slot 4's entity), named by handles
 * MTB_PHANTOM_HANDLE_BASE + i; a park clears the phantom from every live hit capsule's victim lists; the logical bury (no fighter);
 * the grab queue in a canonical order.
 * The contract is mtb.h, block "NPC grabs, phantom victim and body block (v2.44)"; the reasoning and the evidence are in
 * MeleeTerraria docs/D2_CONTACT_SEAM_DESIGN.md (sections 5-6) and the task report.
 *
 * Built like mtb_hit.c (the game's flags; its .data/.bss renamed into the rollback sections), so every static here is
 * restored by mtb_reset and belongs to the rollback state. Nothing here changes the simulation unless the host created a
 * phantom, queued a grab or sent bodies: without those the two hooks only test a counter and return.
 *
 * The two hooks in game code are added to COPIES of the game files by core/game_fma.py, tag grabacc:
 *   ft/fighter.c   Fighter_procGrabColl: mtbx_grab_drain(gobj) right after ftColl_80078A2C(gobj), the game's own scan for
 *                  a grabbable fighter. The proc then tests fp->victim_gobj and runs grab_cb / grabbed_cb unchanged.
 *   ft/ftcommon.c  ftCommon_8007E0E4: mtbx_body_push(gobj, &sp10) right after ftCommon_8007DD7C(gobj, &sp10), the push
 *                  between two grounded fighters, with the same inputs (the fighter's body position of this frame).
 */
#include <Runtime/platform.h>

#include <melee/ft/forward.h>
#include <melee/it/forward.h>

#include <melee/ft/fighter.h>
#include <melee/ft/ftcommon.h>  /* ftCommon_8007E2FC (every velocity to 0), ftCommon_UnlockECB */
#include <melee/ft/ftlib.h>
#include <melee/ft/ftparts.h>   /* ftParts_GetBoneIndex: the XRotN joint a held fighter hangs from */
#include <melee/ft/inlines.h>
#include <melee/ft/kinds/ftCommon/forward.h>
#include <melee/ft/kinds/ftCommon/ftCo_Attack100.h> /* ftCo_800DA698: the grabber lets go (CatchCut / CaptureCut) */
#include <melee/ft/kinds/ftCommon/ftCo_Bury.h> /* v2.46: ftCo_800C0D0C, Melee's own bury (U12) */
#include <melee/ft/kinds/ftCommon/ftCo_Fall.h> /* v2.46: ftCo_Fall_Enter, the bury phantom falls onto its floor line */
#include <melee/ft/kinds/ftKirby/ftKb_Init.static.h> /* v2.46: ftKb_Init_803C9FC8, ftKb_SpecialN_800EED50, ft_80459B88 */
#include <melee/ft/ft_081B.h>   /* v2.46: ft_80084A18 (a floor line under the fighter) */
#include <melee/lb/forward.h>   /* v2.46: HitElement_Ground */
#include <melee/ft/types.h>
#include <melee/lb/lb_00B0.h>   /* lb_8000C390: detach a constrained joint */
#include <melee/mp/mpcoll.h>
#include <melee/pl/player.h>
#include <sysdolphin/baselib/gobj.h>
#include <sysdolphin/baselib/jobj.h>
#include <melee/cm/camera.h>        /* v2.50: Camera_80030A50 (the logical mound's parent), CmSubject */
#include <melee/cm/types.h>
#include <melee/ef/efsync.h>        /* v2.50: efSync_Spawn (the logical mound, 1095) */
#include <melee/ef/types.h>         /* v2.50: EF_Effect */
#include <melee/gr/ground.h>        /* v2.50: Ground_801C5700 (ftCo_Bury_Coll's moving-floor test) */
#include <melee/it/types.h>         /* v2.50: Item hit capsules (the park's victim-list clear) */
#include <melee/mp/mplib.h>         /* v2.50: mpCheckFloor, mpLineGetNormal, mpGetSpeed, mpLib_80054ED8 */
#include <sysdolphin/baselib/generator.h> /* v2.50: hsd_8039D688 (efLib_DestroyAll's per-effect walk) */
#include <sysdolphin/baselib/gobjplink.h> /* v2.50: HSD_GObjFree */

#include <math.h>
#include <stdbool.h>
#include <stdint.h>
#include <string.h>

#define MTB_BUILD 1
#include "mtb_internal.h"

/* mtb_hit.c: the human mask of mtb_set_contact_slots (R29) and the current activation of a hit group. */
uint32_t mtbx_contact_mask(void);
uint32_t mtbx_hit_activation(int32_t slot, uint32_t group);

void mtbx_grab_drain(HSD_GObj* gobj);
void mtbx_body_push(HSD_GObj* gobj, Vec3* v);

/* Where a parked phantom waits: far outside any stage and any host collision window. It is asleep there (no proc of it
 * runs), intangible and x2219_b1, so nothing of the game looks at the position; it only has to be finite. */
#define PARK_X (-9000.0F)
#define PARK_Y (9000.0F)
#define INTANGIBLE 2 /* fp->x1988 as ftColl_8007B0C0(gobj, HurtCapsule_Intangible) leaves it */
#define SAME_GROUND 2.5F /* u: a body's feet within this of the fighter's feet stand on its ground (the host's half tile, 8 px) */

/* Grab kinds (fp->x1A68, the mask ftCommon_8007E2D0 arms) this seam serves: the standard grab (ftCo_Catch.c, 1), Falcon's
 * and Ganondorf's up-B (ftcaptainspecialhi.c, 2), Bowser's Koopa Klaw (ftkoopaspecials.c, 8), Mewtwo's side-B
 * (ftmewtwospecials.c, 0x40). Not served: Kirby's inhale (16, R15), Yoshi's egg (4, U05), the hands (0x80, 0x100). */
#define GRAB_KINDS (1u | 2u | 8u | 0x40u)
/* v2.46 (agent:d2c-swallow): with MTB_GRAB_FLAG_SWALLOW also Kirby's inhale (16, ftkirbyspecialn.c:355) and Yoshi's egg lay
 * (4, ftyoshispecialn.c:142); still never the hands (0x80, 0x100). */
#define SWALLOW_KINDS (0x10u | 0x4u)

/* v2.49 (agent:native-v249, row 63; mtb.h "native-v249 (v2.49)" 1): a POOL of phantoms, one per engine slot at most (v2.44 had
 * one, s_phantom = slot + 1). Bit s of s_phantom_mask: a phantom lives in slot s; of s_parked_mask: it is parked.
 * v2.50 (agent:phantoms-unlimited; mtb.h "phantoms-unlimited (v2.50)" 1): the pool is outside player_slots. Bit i of
 * s_phantom_mask: pool entry i (handle MTB_PHANTOM_HANDLE_BASE + i) exists, its fighter is s_pool[i] (never a player slot's entity);
 * of s_parked_mask: it is parked. Every per-phantom table below is indexed by the pool index. */
static uint32_t s_phantom_mask;
static uint32_t s_parked_mask;
static HSD_GObj* s_pool[MTB_PHANTOM_POOL_MAX];
static uint32_t s_pool_gen[MTB_PHANTOM_POOL_MAX];      /* +1 at every wake */
static uint32_t s_pool_parked_at[MTB_PHANTOM_POOL_MAX]; /* the step of its last park */
static uint32_t s_pool_refused, s_pool_parks;
static MtbGrab s_gq[MTB_GRAB_QUEUE_MAX];
static int32_t s_ngq;
static MtbBody s_bodies[MTB_BODIES_MAX];
static int32_t s_nbodies;
static uint32_t s_body_mask;
static uint32_t s_bodies_for;  /* the step the bodies were sent for */
static MtbGrabStats s_st;
static uint32_t s_stale_released; /* kirby-stuck: holders freed from a parked phantom by a forced park (rollback BSS, read by nobody: debugger only) */
static uint32_t s_cur_frame;   /* the step running (valid inside HSD_GObj_RunProcs) */
static uint32_t s_next_frame;  /* the next step */
static int s_stepped;
/* v2.46 (agent:d2c-swallow), rollback statics like the rest: the copy each grabber slot takes from the phantom (kind + 1,
 * 0 = Melee's rule), the bury queued and in progress (0 none, 1 falling to its floor, 2 buried) and the counters.
 * v2.49 (row 63): the bury is per phantom (one queued or running on each). v2.50: per pool entry. */
static int8_t s_copy1[MTB_MAX_SLOTS];
static MtbBury s_bq[MTB_PHANTOM_POOL_MAX];
static uint32_t s_bq_mask;
static int s_bury[MTB_PHANTOM_POOL_MAX];
static uint32_t s_bury_deadline[MTB_PHANTOM_POOL_MAX];
static MtbSwallowStats s_sw;
static void bury_step(int32_t pi, uint32_t frame);

/* v2.50 (mtb.h "phantoms-unlimited (v2.50)" 2): the logical buries, in their canonical order (apply_frame, attacker_slot, seq).
 * Rollback statics like the rest. mound: the effect GObj of the record's mound (efSync 1095), NULL without one. */
typedef struct LBury {
    MtbBury req;
    int32_t state;        /* MTB_LBURY_* */
    int32_t bury_x0;      /* ftCo_Bury's mv.co.bury.x0: steps to BuryWait */
    float timer;          /* grab_timer */
    float percent;        /* the percent the phantom would have (stamina rules: damage only) */
    Vec3 pos;             /* the floor point */
    Vec3 translate;       /* mv.co.bury.translate (the mound follows a moving floor) */
    int32_t line;         /* the floor line, -1 */
    uint32_t enter_frame, end_frame;
    HSD_GObj* mound;
} LBury;
static LBury s_lb[MTB_LBURY_MAX];
static int32_t s_nlb;
void mtbi_phantom_profile(int force); /* mtb_core.c: MTB_PHANTOM_ID_SLOT's StaticPlayer as the pool's profile */
static void lbury_step(uint32_t frame);
static void lbury_drop(int32_t k);

void* mtbn_partner(int32_t slot); /* mtb_nana.c: the slot's Nana, or NULL */
uint32_t mtbx_hit_activation_sub(int32_t slot, int sub, uint32_t group); /* mtb_hit.c (v2.49) */

static int finite2f(float a, float b)
{
    return isfinite(a) && isfinite(b);
}

/* v2.49: is slot an engine slot where a phantom lives? v2.50: every pool fighter has player_idx MTB_PHANTOM_ID_SLOT (its
 * profile) and the first one is that slot's only entity (the anchor of the per-slot statistics, mtb_core.c
 * create_pool_phantom), so that engine-only slot answers true while the pool has a fighter and every v2.48 / v2.49 rule of a
 * phantom's slot applies to it. Every slot of a player answers false. */
int mtbgr_is_phantom(int32_t slot)
{
    return slot == MTB_PHANTOM_ID_SLOT && s_phantom_mask != 0;
}

uint32_t mtbgr_phantom_mask(void)
{
    return s_phantom_mask;
}

/* v2.50: the pool index of a handle (MTB_PHANTOM_HANDLE_BASE + i), -1 for anything else. */
int mtbgr_pool_index(int32_t id)
{
    int32_t i = id - MTB_PHANTOM_HANDLE_BASE;
    return id >= MTB_PHANTOM_HANDLE_BASE && i < MTB_PHANTOM_POOL_MAX ? (int) i : -1;
}

int mtbgr_pool_made(int32_t id)
{
    int i = mtbgr_pool_index(id);
    return i >= 0 && ((s_phantom_mask >> i) & 1u) != 0;
}

void* mtbgr_pool_gobj(int i)
{
    HSD_GObj* g;
    if (i < 0 || i >= MTB_PHANTOM_POOL_MAX || ((s_phantom_mask >> i) & 1u) == 0) {
        return NULL;
    }
    g = s_pool[i];
    return g != NULL && g->user_data != NULL ? g : NULL;
}

/* v2.50: the pool index of a fighter (its GObj is s_pool[i]), -1. Fast reject: every pool fighter has the profile's player_idx. */
int mtbgr_pool_index_of_fighter(const void* p)
{
    const Fighter* fp = p;
    int i;
    if (fp == NULL || s_phantom_mask == 0 || fp->player_idx != MTB_PHANTOM_ID_SLOT || fp->is_sub_fighter) {
        return -1;
    }
    for (i = 0; i < MTB_PHANTOM_POOL_MAX; i++) {
        if (((s_phantom_mask >> i) & 1u) && s_pool[i] != NULL && s_pool[i]->user_data == fp) {
            return i;
        }
    }
    return -1;
}

/* v2.50 (mtb.h "phantoms-unlimited (v2.50)" 1): THE predicate for "this Fighter is a phantom victim" (the CPU target search's
 * filter, core/resid3_src.py tag phantomcpu, and any later exclusion). */
int mtbgr_is_phantom_fighter(const void* fp)
{
    return mtbgr_pool_index_of_fighter(fp) >= 0;
}

static int pool_index_of_gobj(const HSD_GObj* g)
{
    return g != NULL && g->user_data != NULL ? mtbgr_pool_index_of_fighter(g->user_data) : -1;
}

/* The lowest phantom handle, -1 without one (v2.44's single phantom; MtbGrabStats.phantom_slot). */
int32_t mtbgr_phantom_slot(void)
{
    int32_t i;
    for (i = 0; i < MTB_PHANTOM_POOL_MAX; i++) {
        if ((s_phantom_mask >> i) & 1u) {
            return MTB_PHANTOM_HANDLE_BASE + i;
        }
    }
    return -1;
}

/* v2.50: the fighter of a handle, NULL (v2.49: of a slot). */
static HSD_GObj* phantom_gobj(int32_t id)
{
    return (HSD_GObj*) mtbgr_pool_gobj(mtbgr_pool_index(id));
}

static int pool_parked(int i)
{
    return i >= 0 && ((s_parked_mask >> i) & 1u) != 0;
}

/* v2.50: free camera subjects (Camera_80029044 takes the head of this list and spins forever when it is empty). */
extern CmSubject* cm_804D6458;
uint32_t mtbgr_camera_free(void)
{
    const CmSubject* c;
    uint32_t n = 0;
    for (c = cm_804D6458; c != NULL && n < 100000u; c = c->prev) {
        n++;
    }
    return n;
}

void mtbgr_pool_refused(void)
{
    s_pool_refused++;
}

/* A grabber entity: sub 0 the slot's main fighter, sub 1 its partner (Nana, v2.49 row 91), or NULL. */
static HSD_GObj* grabber_entity(int32_t slot, int sub)
{
    HSD_GObj* g;
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return NULL;
    }
    g = sub ? (HSD_GObj*) mtbn_partner(slot) : Player_GetEntityAtIndex(slot, 0);
    return g != NULL && g->user_data != NULL ? g : NULL;
}

/* The fighter holding the phantom right now (victim_gobj == the phantom, x221B_b5), or NULL: a main fighter of slots 0..3 or,
 * v2.49 (row 91), its Nana. except_slot: a slot whose entity is being torn down (mtbi_replace_slot runs the hooks after
 * HSD_GObjFree) is never read. */
static HSD_GObj* holder_of(HSD_GObj* pg, int32_t except_slot)
{
    int i, sub;
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        if (i == except_slot) {
            continue;
        }
        for (sub = 0; sub < 2; sub++) {
            HSD_GObj* g = grabber_entity(i, sub);
            Fighter* fp;
            if (g == NULL || g == pg) {
                continue;
            }
            fp = GET_FIGHTER(g);
            if (fp->victim_gobj == pg && fp->x221B_b5) {
                return g;
            }
        }
    }
    return NULL;
}

/* kirby-stuck round 4: the two grab facts the hole rescue's exemptions use ("it holds someone", "it is held") exactly as mtb_read_grab answers them:
 * grabbing = x221B_b5 with a victim; held = another fighter's victim_gobj is this one with x221B_b5. mtb_wof.c's lift guard reads it (non-static: another
 * translation unit; not an export). */
int mtbgr_holds_or_held(HSD_GObj* g)
{
    Fighter* fp;
    if (g == NULL || g->user_data == NULL) {
        return 0;
    }
    fp = GET_FIGHTER(g);
    return (fp->x221B_b5 && fp->victim_gobj != NULL) || holder_of(g, -1) != NULL;
}

/* v2.50 r4: only the second fact. mtb_hit.c's drain reads it for a hit on Nana (non-static, not an export). */
int mtbgr_is_held(HSD_GObj* g)
{
    return g != NULL && holder_of(g, -1) != NULL;
}

static void place(HSD_GObj* pg, Fighter* pf, float x, float y)
{
    Vec3 p = { x, y, 0.0F };
    /* what ftCo_800DDDE4 does to put a released victim somewhere: last_pos, the collision reset, cur_pos, the joint */
    pf->coll_data.last_pos = p;
    mpColl_80043670(&pf->coll_data);
    pf->coll_data.cur_pos = p;
    HSD_JObjSetTranslate((HSD_JObj*) pg->hsd_obj, &p);
    ftCommon_UnlockECB(pf);
    pf->cur_pos = p;
}

/* v2.49 (row 63): the copies of the Kirbys that are not busy with a phantom (holding one, or with a swallow queued) are
 * forgotten. With one phantom this is v2.46's "a parked phantom carries no copy"; with several, a Kirby that holds another
 * phantom (or whose swallow is queued) keeps the copy the host just set for it. */
static void forget_idle_copies(void)
{
    int k, i;
    for (k = 0; k < MTB_MAX_SLOTS; k++) {
        HSD_GObj* g;
        int busy = 0;
        if (s_copy1[k] == 0) {
            continue;
        }
        g = grabber_entity(k, 0);
        if (g != NULL) {
            Fighter* fp = GET_FIGHTER(g);
            HSD_GObj* v = fp->victim_gobj;
            int vi = pool_index_of_gobj(v); /* v2.50: a fighter of the pool */
            busy = fp->x221B_b5 && vi >= 0 && !pool_parked(vi);
        }
        for (i = 0; i < s_ngq && !busy; i++) {
            busy = s_gq[i].grabber_slot == k && (s_gq[i].flags & MTB_GRAB_FLAG_SWALLOW) != 0 && (s_gq[i].flags & MTB_GRAB_FLAG_SUB) == 0;
        }
        if (!busy) {
            s_copy1[k] = 0;
        }
    }
}

/* v2.50 (mtb.h "phantoms-unlimited (v2.50)" 1): a parked phantom is forgotten by every live hit capsule (fighters' x914 and
 * thrown capsule, items' x5D4), as lbColl_80008428 forgets every victim when a capsule starts again: reused for another enemy it
 * is a new victim, never one a capsule already hit (lbColl_80008688 tests these lists). Nothing else of the capsules changes. */
static int scrub_capsule(HitCapsule* h, const void* a, const void* b)
{
    int i, n = 0;
    if (h->state == HitCapsule_Disabled) {
        return 0;
    }
    for (i = 0; i < (int) (sizeof h->victims_1 / sizeof h->victims_1[0]); i++) {
        if (h->victims_1[i].victim != NULL && (h->victims_1[i].victim == a || h->victims_1[i].victim == b)) {
            h->victims_1[i].victim = NULL;
            n++;
        }
    }
    for (i = 0; i < (int) (sizeof h->victims_2 / sizeof h->victims_2[0]); i++) {
        if (h->victims_2[i].victim != NULL && (h->victims_2[i].victim == a || h->victims_2[i].victim == b)) {
            h->victims_2[i].victim = NULL;
            n++;
        }
    }
    return n;
}

static void scrub_victim_lists(HSD_GObj* pg, Fighter* pf)
{
    HSD_GObj* g;
    int k;
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_FIGHTER]; g != NULL; g = g->next) {
        Fighter* fp = g->user_data;
        if (fp == NULL || g == pg) {
            continue;
        }
        for (k = 0; k < 4; k++) {
            scrub_capsule(&fp->x914[k], pf, pg);
        }
        scrub_capsule(&fp->x1064_thrownHitbox, pf, pg);
    }
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
        Item* ip = g->user_data;
        if (ip == NULL) {
            continue;
        }
        for (k = 0; k < 4; k++) {
            scrub_capsule(&ip->x5D4_hitboxes[k].hit, pf, pg);
        }
    }
}

/* The parked state: asleep, intangible, invisible, out of every scan, far away. Idempotent. */
static void park_now(HSD_GObj* pg, Fighter* pf)
{
    int pi = pool_index_of_gobj(pg); /* v2.50: the phantom's pool entry (v2.49: its own slot) */
    if (pf->x2226_b2) { /* still hanging from a bone (never after the game's own release; a safety) */
        HSD_JObj* j = pf->parts[ftParts_GetBoneIndex(pf, FtPart_XRotN)].joint;
        lb_8000C390(j);
        pf->x2226_b2 = false;
        HSD_JObjSetTranslate(j, &pf->x2174);
    }
    pf->x1A5C = NULL;
    pf->victim_gobj = NULL;
    pf->x221B_b5 = false;
    pf->x221B_b7 = false;
    Fighter_ChangeMotionState(pg, ftCo_MS_Sleep, Ft_MF_None, 0.0F, 1.0F, 0.0F, NULL); /* as ftCo_800BFD04 (a KO) does */
    pf->x1064_thrownHitbox.owner = NULL; /* not a thrown projectile for anyone any more */
    pf->throw_thrower = NULL;
    ftCommon_8007E2FC(pg);
    place(pg, pf, PARK_X, PARK_Y);
    pf->is_sleeping = true;
    pf->invisible = true;
    pf->x2219_b1 = true;  /* Fighter_procAttackColl skips it; ftColl_80078A2C never grabs it */
    pf->x1988 = INTANGIBLE;
#ifndef MTB_TEST_NO_PHANTOM_CAMERA_RULE /* v2.50: TEST builds only (the harness's camera control) leave the phantom in the camera */
    if (pf->x890_cameraBox != NULL) {
        pf->x890_cameraBox->state = CmSubjectState_Inactive;
        pf->x890_cameraBox->force_inactive = true; /* v2.48 (agent:ans-camera): never framed, whatever sets its state */
    }
#endif
    if (pi >= 0) {
        s_parked_mask |= 1u << pi;
        s_bury[pi] = 0; /* v2.46: a parked phantom carries no bury (v2.49: per phantom; v2.50: per pool entry) */
        s_pool_parked_at[pi] = s_next_frame;
        s_pool_parks++;
    }
    scrub_victim_lists(pg, pf); /* v2.50 */
    s_st.parks++;
    forget_idle_copies(); /* v2.46: a parked phantom carries no copy (v2.49: only the Kirbys busy with another phantom keep theirs) */
}

static void wake_at(HSD_GObj* pg, Fighter* pf, float x, float y, float facing, float percent)
{
    pf->is_sleeping = false;
    pf->x2219_b1 = false;
    /* a phantom that went through the game's KO cleanup while held (its grabber KO'd: ftCo_800D4F24 on the grabber releases
     * it, never KO's it: ftCo_800D3158 skips is_sandbag) keeps nothing of that: the death flags and a stamina death */
    pf->x221E_b1 = false;
    pf->x221E_b2 = false;
    pf->x221F_b1 = false;
    pf->stamina_dead = false;
    pf->x1988 = 0;
    pf->invisible = true; /* the host draws its NPC, never the phantom */
    pf->facing_dir = facing;
    if (mtbm_stamina_rules()) {
        percent = 0.0F; /* stamina: HP = start HP - the integer damage; a percent at or past it would be a stamina death */
    }
    pf->dmg.x1830_percent = percent; /* Melee's grab timer grows with the victim's percent (ftCo_800DA824) */
    Player_SetHUDDamage(pf->player_idx, (int) percent);
    ftCommon_8007E2FC(pg);
    place(pg, pf, x, y);
    {
        int pi = pool_index_of_gobj(pg);
        if (pi >= 0) {
            s_parked_mask &= ~(1u << pi); /* v2.49: this phantom of the pool is awake (v2.50: its pool bit) */
            s_pool_gen[pi]++;
        }
    }
}

/* ---- lifecycle (mtb_core.c calls these) --------------------------------------------------------------------------- */

void mtbgr_on_create(void)
{
    s_phantom_mask = 0; /* v2.49: the pool is empty (the new creation made new fighters) */
    s_parked_mask = 0;
    s_ngq = 0;
    s_nbodies = 0;
    s_body_mask = 0;
    s_bodies_for = 0;
    s_stepped = 0;
    s_st.phantom_slot = -1;
    s_st.phantom_parked = 0;
    memset(s_copy1, 0, sizeof s_copy1); /* v2.46 */
    s_bq_mask = 0;
    memset(s_bury, 0, sizeof s_bury);
    memset(s_bury_deadline, 0, sizeof s_bury_deadline);
    memset(&s_sw, 0, sizeof s_sw);
    /* v2.50: the pool's fighters and the logical buries' mounds went with the old fighters and effects (mtb_reset) */
    memset(s_pool, 0, sizeof s_pool);
    memset(s_pool_gen, 0, sizeof s_pool_gen);
    memset(s_pool_parked_at, 0, sizeof s_pool_parked_at);
    s_pool_refused = 0;
    s_pool_parks = 0;
    memset(s_lb, 0, sizeof s_lb);
    s_nlb = 0;
}

/* Melee's reference weight. The Sandbag's own attribute is far lighter, and the throws scale their animation by the
 * VICTIM's weight (ftCo_800DD4B0: anim_speed = 1 / (weight * p_ftCommonData->x37C) unless the throw is weight
 * independent), so a light phantom made every throw play ~2.5x too fast and starved Mewtwo's forward-throw spheres of
 * their frames. With 100 a throw on the phantom lasts exactly what it lasts on a weight-100 fighter (the harness checks
 * Mario's forward throw against a real Mario). The phantom's own knockback is never used by the host (it launches the
 * NPC with the throw's ThrowData), so nothing else depends on this number. */
#define PHANTOM_WEIGHT 100.0F

/* v2.50: id is the handle mtb_core.c made, gobj its fighter (in no player slot; the first one is the profile slot's anchor). */
void mtbgr_phantom_created(int32_t id, void* gobj)
{
    HSD_GObj* pg;
    int i = mtbgr_pool_index(id);
    if (i < 0 || gobj == NULL) {
        return;
    }
    s_pool[i] = (HSD_GObj*) gobj;
    s_pool_gen[i] = 0;
    s_phantom_mask |= 1u << i; /* v2.49: one more phantom in the pool */
    s_st.creates++;
    pg = phantom_gobj(id);
    if (pg != NULL) {
        Fighter* pf = GET_FIGHTER(pg);
        if (pf->ft_data != NULL && pf->ft_data->x0 != 0) {
            DP(ftCo_DatAttrs, pf->ft_data->x0)->weight = PHANTOM_WEIGHT; /* what ftCo_800DD4B0 reads for the throw's speed */
        }
        pf->co_attrs.weight = PHANTOM_WEIGHT;                              /* the fighter's own copy (knockback on it) */
        park_now(pg, pf);
    }
}

void mtbgr_forget_slot(int32_t slot)
{
    int32_t i, n = 0, ps;
    if (slot >= 0 && slot < MTB_MAX_SLOTS) {
        s_copy1[slot] = 0; /* v2.46 */
    }
    for (ps = 0; ps < MTB_PHANTOM_POOL_MAX; ps++) { /* v2.49: every phantom's queued bury of that attacker (v2.50: per pool entry) */
        if (((s_bq_mask >> ps) & 1u) && s_bq[ps].attacker_slot == slot) {
            s_bq_mask &= ~(1u << ps);
        }
    }
    for (i = s_nlb - 1; i >= 0; i--) { /* v2.50: a logical bury of that attacker still waiting for its step (never one running) */
        if (s_lb[i].state == MTB_LBURY_QUEUED && s_lb[i].req.attacker_slot == slot) {
            lbury_drop(i);
        }
    }
    /* the slot that held a phantom is gone (its teardown released it, ftCo_800D331C -> ftCo_800DD100): park every awake
     * phantom nobody holds now (v2.49: each one of the pool). That slot's Fighter is freed already (mtbi_replace_slot):
     * never read it. v2.50: no phantom lives in a slot, so a slot's teardown never takes one with it. */
    for (ps = 0; ps < MTB_PHANTOM_POOL_MAX; ps++) {
        HSD_GObj* pg;
        if (pool_parked(ps)) {
            continue;
        }
        pg = (HSD_GObj*) mtbgr_pool_gobj(ps);
        if (pg != NULL && holder_of(pg, slot) == NULL) {
            park_now(pg, GET_FIGHTER(pg));
        }
    }
    for (i = 0; i < s_ngq; i++) {
        if (s_gq[i].grabber_slot == slot) continue;
        s_gq[n++] = s_gq[i];
    }
    s_ngq = n;
}

void mtbgr_begin_step(uint32_t frame)
{
    int i;
    int32_t ps;
    s_cur_frame = frame;
    /* Reserve this step's shared handles in canonical queue order BEFORE any
     * Fighter proc runs. A reservation lasts the step even if its owner goes
     * stale; proc creation order must never hand it to a lower-priority request. */
    {
        uint32_t reserved = 0;
        int32_t n = 0;
        for (i = 0; i < s_ngq; i++) {
            if (s_gq[i].apply_frame == frame) {
                uint32_t bit = 1u << mtbgr_pool_index(s_gq[i].phantom_slot);
                if (reserved & bit) {
                    s_st.refused++;
                    continue;
                }
                reserved |= bit;
            }
            s_gq[n++] = s_gq[i];
        }
        s_ngq = n;
    }
    if (s_bodies_for != frame) {
        s_nbodies = 0; /* bodies are per step: the host sends them again before every step */
    }
    for (i = 0; i < s_nbodies; i++) {
        s_bodies[i].push = 0.0F;
    }
    for (ps = 0; ps < MTB_PHANTOM_POOL_MAX; ps++) {
        bury_step(ps, frame); /* v2.46: a queued bury wakes the phantom; a fallen one enters Melee's bury (v2.49: each phantom) */
    }
    if (s_nlb != 0) {
        lbury_step(frame); /* v2.50: the logical buries, in their canonical order */
    }
}

void mtbgr_end_step(uint32_t frame)
{
    int32_t i, n = 0;
    s_next_frame = frame;
    s_stepped = 1;
    for (i = 0; i < s_ngq; i++) {
        if (s_gq[i].apply_frame < frame) { /* its step ran without the grabber's drain (asleep, gone) */
            s_st.expired++;
            continue;
        }
        if (n != i) s_gq[n] = s_gq[i];
        n++;
    }
    s_ngq = n;
    for (i = 0; i < MTB_PHANTOM_POOL_MAX; i++) {
        if (((s_bq_mask >> i) & 1u) && s_bq[i].apply_frame < frame) { /* v2.46: its step ran without it (never: bury_step consumes it) */
            s_bq_mask &= ~(1u << i);
            s_sw.buries_stale++;
        }
    }
}

/* ---- the API (mtb_guard.c wraps these) ---------------------------------------------------------------------------- */

int32_t mtbi_phantom_park(int32_t slot, int32_t force)
{
    HSD_GObj* pg;
    HSD_GObj* holder;
    int pi = mtbgr_pool_index(slot); /* v2.50: slot is a pool handle */
    if (pi < 0) {
        return slot >= 0 && slot < MTB_ENGINE_SLOTS ? MTB_E_GRAB_SLOT : MTB_E_SLOT;
    }
    if (!mtbgr_pool_made(slot)) {
        return MTB_E_GRAB_SLOT;
    }
    pg = phantom_gobj(slot);
    if (pg == NULL) {
        return MTB_E_NO_FIGHTER;
    }
    if (pool_parked(pi)) {
        /* kirby-stuck: a parked phantom that a fighter still links (the holder's victim_gobj and x221B_b5 survive, the phantom's own back
         * link does not: park_now cleared it). The normal release below cannot run (ftCo_CaptureCut_Enter would read the phantom's back
         * link, NULL); only a forced park frees such a holder, the way ftCo_800DC920 and ftCo_800DA698 do for it: the link cleared, the
         * grabber to CatchCut. No engine path was found that makes this state (native-patch/harness/KirbyStuckTest, every frame of every
         * throw, pummel, inhale and spit); the host's watchdog asks for the release when the pool entry reads parked AND held. */
        if (force) {
            holder = holder_of(pg, -1);
            if (holder != NULL) {
                Fighter* hf = GET_FIGHTER(holder);
                hf->x1A5C = NULL;
                hf->victim_gobj = NULL;
                hf->x221B_b5 = false;
                hf->x221B_b7 = false;
                ftCo_800DA698(holder, false); /* CatchCut with the same velocity as a normal release, without its CaptureCut half */
                s_stale_released++;
            }
        }
        return MTB_OK;
    }
    holder = holder_of(pg, -1);
    if (holder != NULL) {
        if (!force) {
            return MTB_E_GRAB_BUSY;
        }
        ftCo_800DA698(holder, true); /* the game's own release: the grabber to CatchCut, the phantom to CaptureCut */
    }
    park_now(pg, GET_FIGHTER(pg));
    return MTB_OK;
}

/* v2.50: the canonical order of the grab queue (apply_frame, grabber_slot, sub, seq) */
static int grab_key_less(const MtbGrab* a, const MtbGrab* b)
{
    uint32_t sa = (a->flags & MTB_GRAB_FLAG_SUB) ? 1u : 0u, sb = (b->flags & MTB_GRAB_FLAG_SUB) ? 1u : 0u;
    if (a->apply_frame != b->apply_frame) return a->apply_frame < b->apply_frame;
    if (a->grabber_slot != b->grabber_slot) return a->grabber_slot < b->grabber_slot;
    if (sa != sb) return sa < sb;
    return a->seq < b->seq;
}

int32_t mtbi_grab_phantom(const MtbGrab* g)
{
#ifndef MTB_GRABACC
    (void) g;
    s_st.refused++;
    return MTB_E_UNSUPPORTED;
#else
    HSD_GObj* gg;
    if (!s_stepped) {
        s_st.refused++;
        return MTB_E_STATE;
    }
    if (g->magic != MTB_GRAB_MAGIC || g->version != MTB_GRAB_VERSION || g->size != sizeof(MtbGrab) ||
        g->units_id != MTB_UNITS_ID || (g->flags & ~(MTB_GRAB_FLAG_SWALLOW | MTB_GRAB_FLAG_SUB)) != 0 || g->action_state < 0 ||
        g->grabber_slot < 0 || g->grabber_slot >= MTB_MAX_SLOTS || g->phantom_slot < 0 ||
        g->group >= 8u || !finite2f(g->x, g->y) || !isfinite(g->percent) ||
        g->percent < 0.0F || g->percent > 999.0F || fabsf(g->x) > 1.0e6F || fabsf(g->y) > 1.0e6F ||
        g->victim_kind != MTB_CONTACT_VICTIM_NPC)
    {
        s_st.refused++;
        return MTB_E_GRAB;
    }
    if (((mtbx_contact_mask() >> g->grabber_slot) & 1u) == 0) {
        s_st.refused_slot++;
        return MTB_E_GRAB_SLOT; /* R29: only the host's human slots grab host victims */
    }
    if (!mtbgr_pool_made(g->phantom_slot) || phantom_gobj(g->phantom_slot) == NULL) { /* v2.50: a pool handle */
        s_st.refused_slot++;
        return MTB_E_GRAB_SLOT;
    }
    if (!pool_parked(mtbgr_pool_index(g->phantom_slot))) {
        s_st.refused++;
        return MTB_E_GRAB_BUSY;
    }
    if (g->apply_frame < s_next_frame) {
        s_st.refused++;
        return MTB_E_GRAB_LATE;
    }
    if (g->apply_frame > s_next_frame + MTB_HIT_MAX_AHEAD) {
        s_st.refused++;
        return MTB_E_GRAB;
    }
    gg = grabber_entity(g->grabber_slot, (g->flags & MTB_GRAB_FLAG_SUB) ? 1 : 0); /* v2.49: Nana with MTB_GRAB_FLAG_SUB */
    if (gg == NULL || gg->user_data == NULL) {
        s_st.refused++;
        return MTB_E_NO_FIGHTER;
    }
    if (s_ngq >= MTB_GRAB_QUEUE_MAX) {
        s_st.refused++;
        return MTB_E_GRAB;
    }
    { /* v2.50 (mtb.h "phantoms-unlimited (v2.50)" 3): the canonical order (apply_frame, grabber_slot, sub, seq), whatever the
       * order of the calls: the drain applies the first of a grabber's requests of its step, the rest find it busy */
        int32_t k = s_ngq;
        while (k > 0 && grab_key_less(g, &s_gq[k - 1])) {
            s_gq[k] = s_gq[k - 1];
            k--;
        }
        s_gq[k] = *g;
        s_ngq++;
    }
    s_st.queued++;
    if (g->flags & MTB_GRAB_FLAG_SWALLOW) {
        s_sw.swallows_queued++; /* v2.46 */
    }
    return MTB_OK;
#endif
}

/* Inside the step, in the grabber's Fighter_procGrabColl, right after the game's own scan (which found no fighter). */
void mtbx_grab_drain(HSD_GObj* gobj)
{
#ifdef MTB_GRABACC
    Fighter* fp;
    int32_t i, n = 0, slot;
    int sub;
    if (s_ngq == 0 || gobj == NULL || gobj->user_data == NULL) {
        return;
    }
    fp = GET_FIGHTER(gobj);
    if (fp->player_idx >= MTB_MAX_SLOTS) {
        return;
    }
    slot = (int32_t) fp->player_idx;
    /* v2.49 (row 91): the main fighter, or the slot's Nana (her own procGrabColl) for a MTB_GRAB_FLAG_SUB request */
    sub = fp->is_sub_fighter ? 1 : 0;
    if (grabber_entity(slot, sub) != gobj) {
        return;
    }
    for (i = 0; i < s_ngq; i++) {
        const MtbGrab* g = &s_gq[i];
        HSD_GObj* pg;
        Fighter* pf;
        uint32_t cur;
        if (g->grabber_slot != slot || ((g->flags & MTB_GRAB_FLAG_SUB) ? 1 : 0) != sub || g->apply_frame != s_cur_frame) {
            if (n != i) s_gq[n] = s_gq[i];
            n++;
            continue;
        }
        /* this grabber's request of this step: consumed whatever happens below */
        if (fp->victim_gobj != NULL || !fp->x221E_b6 || (int32_t) fp->motion_id != g->action_state) {
            s_st.stale++; /* a fighter was caught, the grab is over, or another action by now */
            continue;
        }
        cur = sub ? mtbx_hit_activation_sub(slot, 1, g->group) : mtbx_hit_activation(slot, g->group);
        if (cur != g->activation && cur != g->activation + 1u) {
            s_st.stale++;
            continue;
        }
        if ((fp->x1A68 & (GRAB_KINDS | ((g->flags & MTB_GRAB_FLAG_SWALLOW) ? SWALLOW_KINDS : 0u))) == 0) {
            s_st.refused++; /* an inhale or an egg (unless a swallow was asked: v2.46), a hand: not this seam's */
            if (g->flags & MTB_GRAB_FLAG_SWALLOW) {
                s_sw.swallows_refused++;
            }
            continue;
        }
        pg = phantom_gobj(g->phantom_slot);
        if (pg == NULL || !pool_parked(mtbgr_pool_index(g->phantom_slot))) { /* v2.50: a pool handle */
            s_st.refused++;
            continue;
        }
        pf = GET_FIGHTER(pg);
        wake_at(pg, pf, g->x, g->y, -fp->facing_dir, g->percent);
        /* exactly what updateFighterGrabTarget (ft/ftcoll.c) writes for a caught fighter; the proc does the rest */
        fp->x1A5C = pg;
        fp->victim_gobj = pg;
        fp->x221B_b5 = true;
        s_st.applied++;
        if ((fp->x1A68 & SWALLOW_KINDS) != 0) {
            s_sw.swallows_applied++; /* v2.46: Kirby's inhale or Yoshi's egg took the phantom */
        }
    }
    s_ngq = n;
#else
    (void) gobj;
#endif
}

/* ---- the body block (R28) ---------------------------------------------------------------------------------------- */

int32_t mtbi_set_bodies(const MtbBody* bodies, int32_t n, uint32_t slot_mask)
{
    int32_t i;
    if (n < 0 || n > MTB_BODIES_MAX || (n > 0 && bodies == NULL) || (slot_mask & ~((1u << MTB_MAX_SLOTS) - 1u))) {
        return MTB_E_ARG;
    }
    for (i = 0; i < n; i++) {
        const MtbBody* b = &bodies[i];
        if (!finite2f(b->x, b->y) || !finite2f(b->half_width, b->height) || b->half_width < 0.0F || b->height < 0.0F ||
            fabsf(b->x) > 1.0e6F || fabsf(b->y) > 1.0e6F || b->half_width > 1.0e4F || b->height > 1.0e4F)
        {
            return MTB_E_ARG;
        }
    }
    for (i = 0; i < n; i++) {
        s_bodies[i] = bodies[i];
        s_bodies[i].push = 0.0F;
    }
    s_nbodies = n;
    s_body_mask = slot_mask;
    s_bodies_for = s_next_frame;
    s_st.bodies = (uint32_t) n;
    return MTB_OK;
}

int32_t mtbi_read_bodies(MtbBody* out, int32_t cap)
{
    int32_t i;
    if (out != NULL && cap > 0) {
        for (i = 0; i < s_nbodies && i < cap; i++) {
            out[i] = s_bodies[i];
        }
    }
    return s_nbodies;
}

/* Inside the step, in ftCommon_8007E0E4 (Fighter_procAnim) right after ftCommon_8007DD7C: the fighter is a main fighter,
 * grounded, not x2219_b1 / x2219_b5 / x221D_b5; v = its body position of this frame (ftCommon_8007F8B4). */
void mtbx_body_push(HSD_GObj* gobj, Vec3* v)
{
#ifdef MTB_GRABACC
    Fighter* fp;
    int32_t i, slot;
    float half, bx, nudge;
    if (s_nbodies == 0 || gobj == NULL || gobj->user_data == NULL || v == NULL) {
        return;
    }
    fp = GET_FIGHTER(gobj);
    if (fp->player_idx >= MTB_MAX_SLOTS || fp->is_sub_fighter) {
        return;
    }
    slot = (int32_t) fp->player_idx;
    if (((s_body_mask >> slot) & 1u) == 0 || mtbgr_is_phantom(slot)) {
        return;
    }
    nudge = p_ftCommonData->x450;
    half = fp->x2C4.y;
    bx = fp->x2C4.x * fp->facing_dir + v->x;
    for (i = 0; i < s_nbodies; i++) {
        MtbBody* b = &s_bodies[i];
        float d, k;
        if ((b->flags & MTB_BODY_GROUNDED) == 0) {
            continue;
        }
        /* the same ground: ftCommon_8007DD7C wants the same floor line (or a neighbour); a body is on this fighter's ground
         * when its feet are within SAME_GROUND of the fighter's (a half tile), never one a platform above or below */
        if (fabsf(v->y - b->y) > SAME_GROUND) {
            continue;
        }
        d = bx - b->x;
        if (!(fabsf(d) < half + b->half_width)) {
            continue;
        }
        /* ftCommon_8007DD7C: +-x450 by the sign of the difference (the tie uses the list order there; + here) */
        k = d < 0.0F ? -nudge : nudge;
        fp->xF8_playerNudgeVel.x += k;
        /* a fighter holding a victim is pushed by the others but pushes nobody (the loop there skips a cur_ft with a
         * victim_gobj): the body takes nothing from it */
        if (fp->victim_gobj == NULL) {
            b->push += k;
        }
        s_st.pushes++;
    }
#else
    (void) gobj;
    (void) v;
#endif
}

/* ---- pure reads ---------------------------------------------------------------------------------------------------- */

static int32_t read_grab_entity(int32_t slot, int sub, MtbGrabState* out);

int32_t mtbi_read_grab(int32_t slot, MtbGrabState* out)
{
    /* v2.49: the engine-only slots answer for their phantoms; v2.50: a pool handle answers for its phantom (slots 0..5 for
     * their fighters only) */
    if ((slot < 0 || slot >= MTB_ENGINE_SLOTS) && mtbgr_pool_index(slot) < 0) {
        return MTB_E_SLOT;
    }
    return read_grab_entity(slot, 0, out);
}

/* v2.49 (row 91): sub 1 = the slot's Nana (exists 0 without her). */
int32_t mtbi_read_grab_sub(int32_t slot, int32_t sub, MtbGrabState* out)
{
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (sub != 0 && sub != 1) {
        return MTB_E_ARG;
    }
    return read_grab_entity(slot, sub, out);
}

static int32_t read_grab_entity(int32_t slot, int sub, MtbGrabState* out)
{
    HSD_GObj* g;
    Fighter* fp;
    int pi = mtbgr_pool_index(slot); /* v2.50: a pool handle (never with sub 1) */
    memset(out, 0, sizeof *out);
    out->size = sizeof(MtbGrabState);
    out->slot = slot;
    out->partner_slot = -1;
    out->is_phantom = pi >= 0 && mtbgr_pool_made(slot); /* v2.50: no phantom lives in a slot */
    out->parked = out->is_phantom && pool_parked(pi);
    out->nudge = p_ftCommonData != NULL ? p_ftCommonData->x450 : 0.0F;
    g = pi >= 0 ? phantom_gobj(slot) : sub ? grabber_entity(slot, 1) : Player_GetEntityAtIndex(slot, 0);
    if (g == NULL || g->user_data == NULL) {
        return MTB_OK;
    }
    fp = GET_FIGHTER(g);
    out->exists = 1;
    out->motion_id = (int32_t) fp->motion_id;
    out->grabbing = fp->x221B_b5 && fp->victim_gobj != NULL;
    if (fp->victim_gobj != NULL && fp->victim_gobj->user_data != NULL) {
        int vi = pool_index_of_gobj(fp->victim_gobj); /* v2.50: a grabber's victim is named by its pool handle */
        out->partner_slot = vi >= 0 ? MTB_PHANTOM_HANDLE_BASE + vi : (int32_t) GET_FIGHTER(fp->victim_gobj)->player_idx;
    }
    /* held: a fighter's victim_gobj is this one with x221B_b5 (the holder's link, cleared by every release path:
     * ftCo_800DC920 and ftCo_800DDDE4). x2226_b2 is only the bone attachment of some captures (Yoshi, Mewtwo, Falcon). */
    out->held = holder_of(g, -1) != NULL;
    out->grab_timer = fp->grab_timer;
    out->percent = fp->dmg.x1830_percent;
    out->facing = fp->facing_dir;
    out->kb_vel_x = fp->x8c_kb_vel.x;
    out->kb_vel_y = fp->x8c_kb_vel.y;
    out->kb_applied = fp->dmg.kb_applied;
    out->kb_angle = fp->dmg.x1848_kb_angle;
    out->kb_facing = fp->dmg.facing_dir_1;
    out->throw_damage = fp->xDF4[0].damage;
    out->throw_angle = fp->xDF4[0].kb_angle;
    out->throw_kbg = fp->xDF4[0].x24;
    out->throw_setkb = fp->xDF4[0].x28;
    out->throw_bkb = fp->xDF4[0].x2C;
    out->throw_element = fp->xDF4[0].element;
    out->catch_armed = fp->x221E_b6;
    out->catch_kind = fp->x1A68;
    out->sleeping = fp->is_sleeping;
    out->airborne = fp->ground_or_air == GA_Air;
    out->pos_x = fp->cur_pos.x;
    out->pos_y = fp->cur_pos.y;
    out->body_x = fp->x2C4.x;
    out->body_half = fp->x2C4.y;
    return MTB_OK;
}

/* ---- v2.46 (agent:d2c-swallow): Kirby's copy from the phantom, the hats' preload, the bury, the counters -------------------
 * mtb.h, block "d2c-swallow (v2.46)". */

/* The copies Kirby can take (MTB_SWALLOW_COPY_KINDS: FighterKinds 0..26 except Kirby 4 and Nana 11). The five that replace
 * parts of Kirby (ftKb_LoadHatParts: Donkey Kong 3, Jigglypuff 15, Mewtwo 16, Falco 22, Mr. Game & Watch 24) also need the
 * costume's joint of ftKb_Init_803C9FC8. */
#define PARTS_COPIES ((1u << 3) | (1u << 15) | (1u << 16) | (1u << 22) | (1u << 24))
#define KIRBY_COSTUMES 6 /* ftKb_Init_803C9ED8[6] .. : Kirby's six costumes */
#define BURY_WAKE_VY 2.0F /* u/frame down: the woken phantom lands within the step it wakes in */

uint32_t mtbx_contact_mask(void);

/* Is copy k's hat data loaded for this Kirby costume? Slot k of ft_80459B88 (x0 for Mario, hats[k - 1] for the others: the
 * root ftKb_SpecialN_800EED50 loads, ftkirby.c:2776-2808) and, for a parts copy, the costume's joint. */
static int copy_loaded(int32_t kind, int costume)
{
    void** slots = (void**) &ft_80459B88;
    if (kind < 0 || kind > 26 || ((MTB_SWALLOW_COPY_KINDS >> kind) & 1u) == 0 || slots[kind] == NULL) {
        return 0;
    }
    if ((PARTS_COPIES >> kind) & 1u) {
        ftKirby_CostumeArchive* c = ftKb_Init_803C9FC8[kind];
        if (c == NULL || costume < 0 || costume >= KIRBY_COSTUMES || c[costume].joint == NULL) {
            return 0;
        }
    }
    return 1;
}

/* Inside Drink (ftKb_SpecialNDrink_Anim / ftKb_SpecialAirNDrink_Anim, ftkirbyspecialn.c:968 / 1023), the first statement of
 * ftCo_800BD9E0 (core/game_fma.py tag swallow): the copy the host set for this Kirby when the victim is the phantom, or -1
 * (Melee's own rule runs). Used once. */
int mtbx_swallow_copy(HSD_GObj* gobj, HSD_GObj* victim_gobj)
{
    Fighter* fp;
    int32_t slot, k;
    if (victim_gobj == NULL || victim_gobj->user_data == NULL || gobj == NULL || gobj->user_data == NULL) {
        return -1;
    }
    if (pool_index_of_gobj(victim_gobj) < 0) { /* v2.49: the victim is one of the pool's phantoms (v2.50: outside the slots) */
        return -1;
    }
    fp = GET_FIGHTER(gobj);
    if (fp->player_idx >= MTB_MAX_SLOTS || fp->is_sub_fighter) {
        return -1;
    }
    slot = (int32_t) fp->player_idx;
    k = (int32_t) s_copy1[slot] - 1;
    if (k < 0) {
        return -1;
    }
    s_copy1[slot] = 0;
    if (!copy_loaded(k, (int) fp->costume_id)) {
        s_sw.copy_refused++; /* never a NULL read in ftKb_SpecialN_800F16D0 or the hat loaders: Melee's rule instead */
        return -1;
    }
    s_sw.copy_applied++;
    return k;
}

int32_t mtbi_set_swallow_copy(int32_t grabber_slot, int32_t copy_kind)
{
    if (grabber_slot < 0 || grabber_slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (!mtbi_fighters_ready()) {
        return MTB_E_STATE;
    }
    if (((mtbx_contact_mask() >> grabber_slot) & 1u) == 0) {
        return MTB_E_GRAB_SLOT; /* R29 */
    }
    if (copy_kind < -1 || copy_kind > 26 || (copy_kind >= 0 && ((MTB_SWALLOW_COPY_KINDS >> copy_kind) & 1u) == 0)) {
        return MTB_E_SWALLOW;
    }
    s_copy1[grabber_slot] = (int8_t) (copy_kind + 1);
    s_sw.copy_set++;
    return MTB_OK;
}

/* gm/gmvs.c fn_8016E124's own load (Player_80031DA8 -> ftKb_SpecialN_800EED50) for the kinds of kind_mask and every Kirby
 * costume in the slots. Between steps (the guard calls it outside mtb_step_pads). */
int32_t mtbi_kirby_preload_copies(uint32_t kind_mask)
{
    int costumes[MTB_MAX_SLOTS];
    int nc = 0, i, j;
    int32_t k;
    uint32_t loaded = 0;
    if (!mtbi_fighters_ready()) {
        return MTB_E_STATE;
    }
    if ((kind_mask & ~MTB_SWALLOW_COPY_KINDS) != 0) {
        return MTB_E_SWALLOW;
    }
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        HSD_GObj* g = Player_GetEntityAtIndex(i, 0);
        Fighter* fp;
        int c, dup = 0;
        if (g == NULL || g->user_data == NULL) {
            continue;
        }
        fp = GET_FIGHTER(g);
        c = (int) fp->costume_id;
        if (fp->kind != Ft_Kind_Kirby || c < 0 || c >= KIRBY_COSTUMES) {
            continue;
        }
        for (j = 0; j < nc; j++) {
            dup |= costumes[j] == c;
        }
        if (!dup) {
            costumes[nc++] = c;
        }
    }
    for (k = 0; k <= 26; k++) {
        int all = nc > 0;
        if (((kind_mask >> k) & 1u) == 0) {
            continue;
        }
        for (i = 0; i < nc; i++) {
            ftKb_SpecialN_800EED50(k, costumes[i]); /* idempotent: it loads only what is still NULL */
            if (!copy_loaded(k, costumes[i])) {
                all = 0;
            }
        }
        if (all) {
            loaded |= 1u << k;
        }
    }
    s_sw.preloaded_mask |= loaded;
    return (int32_t) loaded;
}

static int32_t lbury_queue(const MtbBury* b);

int32_t mtbi_bury_phantom(const MtbBury* b)
{
    HSD_GObj* ag;
    int32_t ps;
    int logical = b->flags == MTB_BURY_FLAG_LOGICAL; /* v2.50: no phantom at all */
    if (!s_stepped) {
        return MTB_E_STATE;
    }
    if (b->magic != MTB_BURY_MAGIC || b->version != MTB_BURY_VERSION || b->size != sizeof(MtbBury) ||
        b->units_id != MTB_UNITS_ID || (b->flags != 0 && !logical) || b->reserved != 0 || b->action_state < 0 || b->attacker_slot < 0 ||
        b->attacker_slot >= MTB_MAX_SLOTS || (logical ? b->phantom_slot != -1 : (b->phantom_slot < 0 ||
        (b->phantom_slot >= MTB_ENGINE_SLOTS && mtbgr_pool_index(b->phantom_slot) < 0))) ||
        b->group >= 8u || !finite2f(b->x, b->y) || !finite2f(b->percent, b->damage) ||
        b->percent < 0.0F || b->percent > 999.0F || b->damage < 0.0F || b->damage > 999.0F || fabsf(b->x) > 1.0e6F ||
        fabsf(b->y) > 1.0e6F || b->victim_kind != MTB_CONTACT_VICTIM_NPC)
    {
        return MTB_E_BURY;
    }
    if (((mtbx_contact_mask() >> b->attacker_slot) & 1u) == 0) {
        return MTB_E_GRAB_SLOT; /* R29 */
    }
    ps = mtbgr_pool_index(b->phantom_slot); /* v2.50: a pool handle (an engine slot is never a phantom: MTB_E_GRAB_SLOT) */
    if (!logical) {
        if (!mtbgr_pool_made(b->phantom_slot) || phantom_gobj(b->phantom_slot) == NULL) {
            return MTB_E_GRAB_SLOT;
        }
        /* v2.49 (row 63): one bury queued or running per PHANTOM (each phantom of the pool can bury its own victim) */
        if (!pool_parked(ps) || s_bury[ps] != 0 || ((s_bq_mask >> ps) & 1u)) {
            return MTB_E_GRAB_BUSY;
        }
    }
    if (b->apply_frame < s_next_frame) {
        return MTB_E_GRAB_LATE;
    }
    if (b->apply_frame > s_next_frame + MTB_HIT_MAX_AHEAD) {
        return MTB_E_BURY;
    }
    ag = Player_GetEntityAtIndex(b->attacker_slot, 0);
    if (ag == NULL || ag->user_data == NULL) {
        return MTB_E_NO_FIGHTER;
    }
    if (logical) {
        return lbury_queue(b);
    }
    s_bq[ps] = *b;
    s_bq_mask |= 1u << ps;
    s_sw.buries_queued++;
    return MTB_OK;
}

/* At the start of every step (mtbgr_begin_step, before HSD_GObj_RunProcs), for each phantom ps of the pool (v2.49; v2.50: ps is
 * the pool index). */
static void bury_step(int32_t ps, uint32_t frame)
{
    HSD_GObj* pg;
    Fighter* pf;
    uint32_t bit = 1u << ps;
    if (!(s_bq_mask & bit) && s_bury[ps] == 0) {
        return;
    }
    pg = (HSD_GObj*) mtbgr_pool_gobj(ps);
    if (pg == NULL) {
        s_bq_mask &= ~bit;
        s_bury[ps] = 0;
        return;
    }
    pf = GET_FIGHTER(pg);
    if ((s_bq_mask & bit) && s_bq[ps].apply_frame <= frame) {
        const MtbBury* b = &s_bq[ps];
        HSD_GObj* ag = Player_GetEntityAtIndex(b->attacker_slot, 0);
        uint32_t cur = 0;
        int ok;
        s_bq_mask &= ~bit;
        ok = b->apply_frame == frame && (s_parked_mask & bit) && s_bury[ps] == 0 && ag != NULL && ag->user_data != NULL &&
             (int32_t) GET_FIGHTER(ag)->motion_id == b->action_state;
        if (ok) {
            cur = mtbx_hit_activation(b->attacker_slot, b->group);
            ok = cur == b->activation || cur == b->activation + 1u;
        }
        if (!ok) {
            s_sw.buries_stale++;
        } else {
            float facing = GET_FIGHTER(ag)->cur_pos.x < b->x ? -1.0F : 1.0F; /* the buried one faces its attacker */
            wake_at(pg, pf, b->x, b->y + MTB_BURY_WAKE_DY, facing, b->percent);
            pf->dmg.x1830_percent += b->damage; /* Melee's bury timer grows with the percent after the hit */
            Player_SetHUDDamage(pf->player_idx, (int) pf->dmg.x1830_percent);
            ftCommon_8007D5D4(pf); /* airborne: Melee's own landing finds its floor line */
            ftCo_Fall_Enter(pg);
            pf->self_vel.x = 0.0F;
            pf->self_vel.y = -BURY_WAKE_VY;
            pf->x1988 = INTANGIBLE;
            s_bury[ps] = 1;
            s_bury_deadline[ps] = frame + MTB_BURY_LAND_FRAMES;
            s_sw.buries_woken++;
            return;
        }
    }
    if (s_bury[ps] == 1) {
        if (pf->ground_or_air == GA_Ground && ft_80084A18(pg)) {
            pf->dmg.x1860_element = HitElement_Ground;
            ftCo_800C0D0C(pg); /* Melee's bury, unchanged: ft/kinds/ftCommon/ftCo_Bury.c:232-270 */
            s_bury[ps] = 2;
            s_sw.buries_applied++;
        } else if (frame > s_bury_deadline[ps]) {
            park_now(pg, pf); /* no floor under the victim in the engine's collision */
            s_sw.buries_no_floor++;
            return;
        }
    }
    if (s_bury[ps] != 0) {
        pf->x1988 = INTANGIBLE; /* only the host's victim is ever hit, through the host (R29: no CPU touches it) */
    }
}

int32_t mtbi_read_swallow_stats(MtbSwallowStats* out)
{
    int32_t ps;
    *out = s_sw;
    out->size = sizeof(MtbSwallowStats);
    out->frame = s_next_frame;
    out->heals_queued = mtbx_heal_custom_count();
    out->bury_state = 0;
    for (ps = 0; ps < MTB_PHANTOM_POOL_MAX; ps++) { /* v2.49: the lowest phantom with a bury (v2.46's single phantom) */
        if (s_bury[ps] != 0 || ((s_bq_mask >> ps) & 1u)) {
            out->bury_state = s_bury[ps] != 0 ? s_bury[ps] : 3;
            break;
        }
    }
    for (ps = 0; ps < s_nlb && out->bury_state == 0; ps++) { /* v2.50: else the first live logical bury, in v2.46's terms */
        int st = s_lb[ps].state;
        out->bury_state = st == MTB_LBURY_QUEUED ? 3 : st == MTB_LBURY_LANDING ? 1 : (st == MTB_LBURY_BURY || st == MTB_LBURY_WAIT) ? 2 : 0;
    }
    return MTB_OK;
}

int32_t mtbi_read_grab_stats(MtbGrabStats* out)
{
    *out = s_st;
    out->size = sizeof(MtbGrabStats);
    out->frame = s_next_frame;
    out->pending = (uint32_t) s_ngq;
    out->phantom_slot = mtbgr_phantom_slot(); /* v2.49: the lowest phantom of the pool; parked = every phantom parked */
    out->phantom_parked = s_phantom_mask != 0 && (s_parked_mask & s_phantom_mask) == s_phantom_mask;
    out->human_mask = mtbx_contact_mask();
    return MTB_OK;
}

/* v2.49 (row 63; mtb.h "native-v249 (v2.49)" 1): the pool. PURE. The free slots are mtb_core.c's rule (mtbi_phantom_slot_free).
 * v2.50: no phantom lives in an engine slot and none can be made there: every mask of slots is 0 (the pool is
 * mtbi_read_phantom_pool2's). */
int32_t mtbi_read_phantom_pool(MtbPhantomPool* out)
{
    if (!mtbi_fighters_ready()) {
        return MTB_E_STATE;
    }
    memset(out, 0, sizeof *out);
    out->size = sizeof(MtbPhantomPool);
    out->engine_slots = MTB_ENGINE_SLOTS;
    return MTB_OK;
}

/* ---- v2.50 (agent:phantoms-unlimited; mtb.h "phantoms-unlimited (v2.50)"): the pool's read, the logical bury -------------- */

/* PURE. The pool and its made entries in index order. */
int32_t mtbi_read_phantom_pool2(MtbPhantomPool2* out, MtbPhantomEntry* entries, int32_t cap)
{
    int i;
    int32_t n = 0;
    if (!mtbi_fighters_ready()) {
        return MTB_E_STATE;
    }
    memset(out, 0, sizeof *out);
    out->size = sizeof(MtbPhantomPool2);
    out->capacity = MTB_PHANTOM_POOL_MAX;
    out->handle_base = MTB_PHANTOM_HANDLE_BASE;
    out->identity_slot = MTB_PHANTOM_ID_SLOT;
    out->made_mask = s_phantom_mask;
    out->parked_mask = s_parked_mask & s_phantom_mask;
    out->camera_free = mtbgr_camera_free();
    out->logical_buries = (uint32_t) s_nlb;
    out->refused = s_pool_refused;
    out->parks = s_pool_parks;
    for (i = 0; i < MTB_PHANTOM_POOL_MAX; i++) {
        HSD_GObj* pg = (HSD_GObj*) mtbgr_pool_gobj(i);
        HSD_GObj* h;
        MtbPhantomEntry e;
        if (pg == NULL) {
            continue;
        }
        h = holder_of(pg, -1);
        if (h != NULL) {
            out->held_mask |= 1u << i;
        }
        if (s_bury[i] != 0 || ((s_bq_mask >> i) & 1u)) {
            out->bury_mask |= 1u << i;
        }
        memset(&e, 0, sizeof e);
        e.handle = MTB_PHANTOM_HANDLE_BASE + i;
        e.flags = MTB_PHE_MADE | (pool_parked(i) ? MTB_PHE_PARKED : 0u) | (h != NULL ? MTB_PHE_HELD : 0u) |
                  ((out->bury_mask >> i) & 1u ? MTB_PHE_BURY : 0u);
        e.generation = s_pool_gen[i];
        e.holder_slot = h != NULL ? (int32_t) GET_FIGHTER(h)->player_idx : -1;
        e.holder_sub = h != NULL ? (GET_FIGHTER(h)->is_sub_fighter ? 1 : 0) : -1;
        e.motion_id = (int32_t) GET_FIGHTER(pg)->motion_id;
        e.parked_frame = s_pool_parked_at[i];
        if (entries != NULL && n < cap) {
            entries[n] = e;
        }
        n++;
    }
    return n;
}

/* The canonical order of the logical buries (apply_frame, attacker_slot, seq). */
static int lbury_key_less(const MtbBury* a, const MtbBury* b)
{
    if (a->apply_frame != b->apply_frame) return a->apply_frame < b->apply_frame;
    if (a->attacker_slot != b->attacker_slot) return a->attacker_slot < b->attacker_slot;
    return a->seq < b->seq;
}

static int lbury_ended(int32_t st)
{
    return st >= MTB_LBURY_OUT;
}

/* The mound effect of a record, freed as efLib_DestroyAll frees an effect (only if it is still a live effect GObj). */
static void mound_free(HSD_GObj* m)
{
    int pl;
    HSD_GObj* g;
    if (m == NULL) {
        return;
    }
    for (pl = HSD_GOBJ_PLINK_EFFECT_UNK0; pl <= HSD_GOBJ_PLINK_EFFECT_UNK1; pl++) {
        for (g = HSD_GObjPLinkHead[pl]; g != NULL; g = g->next) {
            if (g == m) {
                if (g->obj_kind == HSD_GObj_JObjKind) {
                    HSD_JObjWalkTree(g->hsd_obj, hsd_8039D688, NULL);
                }
                HSD_GObjFree(g);
                return;
            }
        }
    }
}

static void lbury_end(LBury* r, int32_t state, uint32_t frame)
{
    r->state = state;
    r->end_frame = frame;
    mound_free(r->mound); /* BuryJump (Ft_MF_None with x2219_b0): ftCommon_8007DB24 -> efLib_DestroyAll */
    r->mound = NULL;
}

static void lbury_drop(int32_t k)
{
    int32_t i;
    if (k < 0 || k >= s_nlb) {
        return;
    }
    mound_free(s_lb[k].mound);
    for (i = k; i + 1 < s_nlb; i++) {
        s_lb[i] = s_lb[i + 1];
    }
    s_nlb--;
    memset(&s_lb[s_nlb], 0, sizeof s_lb[s_nlb]);
}

/* Queues one logical bury (mtbi_bury_phantom checked the request). A victim (index, gen) has one live record at most; an ended
 * one of it is replaced. A full table drops its oldest ended record first. */
static int32_t lbury_queue(const MtbBury* b)
{
    int32_t i, k;
    for (i = 0; i < s_nlb; i++) {
        if (s_lb[i].req.victim_index == b->victim_index && s_lb[i].req.victim_gen == b->victim_gen) {
            if (!lbury_ended(s_lb[i].state)) {
                /* Pending contenders reserve the victim by canonical key, not
                 * API call order. An already running bury cannot be displaced. */
                if (s_lb[i].state != MTB_LBURY_QUEUED || !lbury_key_less(b, &s_lb[i].req)) {
                    return MTB_E_BURY_FULL;
                }
                s_sw.buries_queued--; /* replace the pending reservation, do not count it twice */
            }
            lbury_drop(i);
            break;
        }
    }
    if (s_nlb >= MTB_LBURY_MAX) {
        for (i = 0; i < s_nlb && !lbury_ended(s_lb[i].state); i++) {
        }
        if (i >= s_nlb) {
            return MTB_E_BURY_FULL;
        }
        lbury_drop(i);
    }
    k = s_nlb;
    while (k > 0 && lbury_key_less(b, &s_lb[k - 1].req)) {
        s_lb[k] = s_lb[k - 1];
        k--;
    }
    memset(&s_lb[k], 0, sizeof s_lb[k]);
    s_lb[k].req = *b;
    s_lb[k].state = MTB_LBURY_QUEUED;
    s_lb[k].line = -1;
    s_nlb++;
    s_sw.buries_queued++;
    return MTB_OK;
}

/* The floor line under (x, y) (the segment y .. y - depth), its point and normal: mpCheckFloor, which restores the collision's
 * bounding state itself (mplib.c). */
static int floor_under(float x, float y, float depth, Vec3* at, int32_t* line, Vec3* normal)
{
    int l = -1;
    u32 flags = 0;
    if (!mpCheckFloor(x, y, x, y - depth, 0.0F, at, &l, &flags, normal, -1, -1, -1, NULL, NULL)) {
        return 0;
    }
    *line = l;
    return 1;
}

/* At the start of every step (mtbgr_begin_step, before HSD_GObj_RunProcs): every logical bury, in the canonical order. What
 * each state does is ftCo_Bury.c's for the v2.46 phantom (mtb.h "phantoms-unlimited (v2.50)" 2):
 *   QUEUED (its step): the attacker's action and activation as bury_step; the floor under the wake point (v2.46: the woken
 *     phantom falls onto it and lands within the step) -> LANDING, or NO_FLOOR / STALE.
 *   LANDING (the next step; v2.46: bury_step sees the phantom grounded and calls ftCo_800C0D0C): the timer, the mound -> BURY,
 *     then the same step's Bury_Anim and Bury_Coll below (the phantom's procs of that step).
 *   BURY / WAIT: ftCo_Bury_Anim / ftCo_BuryWait_Anim (timer -= x610; no mash; <= 0: BuryJump), Bury's x0 count to BuryWait,
 *     then ftCo_Bury_Coll (the floor line under it must stay the same, never a moving one). */
static void lbury_step(uint32_t frame)
{
    int32_t k;
    for (k = 0; k < s_nlb; k++) {
        LBury* r = &s_lb[k];
        if (r->state == MTB_LBURY_QUEUED) {
            const MtbBury* b = &r->req;
            HSD_GObj* ag;
            int ok;
            Vec3 at, normal;
            int32_t line = -1;
            if (b->apply_frame > frame) {
                continue;
            }
            ag = Player_GetEntityAtIndex(b->attacker_slot, 0);
            ok = b->apply_frame == frame && ag != NULL && ag->user_data != NULL && (int32_t) GET_FIGHTER(ag)->motion_id == b->action_state;
            if (ok) {
                uint32_t cur = mtbx_hit_activation(b->attacker_slot, b->group);
                ok = cur == b->activation || cur == b->activation + 1u;
            }
            if (!ok) {
                s_sw.buries_stale++;
                lbury_end(r, MTB_LBURY_STALE, frame);
                continue;
            }
            if (!floor_under(b->x, b->y + MTB_BURY_WAKE_DY, MTB_LBURY_PROBE_DOWN, &at, &line, &normal)) {
                s_sw.buries_no_floor++;
                lbury_end(r, MTB_LBURY_NO_FLOOR, frame);
                continue;
            }
            r->pos = at;
            r->pos.z = 0.0F;
            r->line = line;
            r->percent = mtbm_stamina_rules() ? 0.0F : b->percent; /* wake_at's percent */
            r->percent += b->damage;                               /* bury_step: Melee's timer grows with the percent after the hit */
            r->state = MTB_LBURY_LANDING;
            s_sw.buries_woken++;
            continue;
        }
        if (r->state == MTB_LBURY_LANDING) {
            /* ftCo_800C0D0C with the pool profile's handicap and rank (the v2.46 phantom's player_idx) */
            mtbi_phantom_profile(0);
            r->timer = (r->percent * p_ftCommonData->x60C) +
                       ((p_ftCommonData->x5FC * (p_ftCommonData->x600 - Player_GetHandicap(MTB_PHANTOM_ID_SLOT))) +
                        p_ftCommonData->x5F8 +
                        (p_ftCommonData->x604 * (p_ftCommonData->x608 - (Player_80033BB8(MTB_PHANTOM_ID_SLOT) + 1))));
            r->bury_x0 = p_ftCommonData->x5F4;
            r->translate = r->pos;
            r->enter_frame = frame;
            r->state = MTB_LBURY_BURY;
            s_sw.buries_applied++;
#ifdef MTB_LBURYACC
            {
                HSD_GObj* cam = Camera_80030A50();
                f32 scale = Player_GetModelScale(MTB_PHANTOM_ID_SLOT); /* a pool fighter's x34_scale.y */
                if (cam != NULL) {
                    EF_Effect* e = efSync_Spawn(1095, cam, &r->pos, &scale);
                    r->mound = e != NULL ? e->gobj : NULL;
                }
            }
#endif
        }
        if (r->state == MTB_LBURY_BURY || r->state == MTB_LBURY_WAIT) {
            Vec3 at, normal;
            int32_t line = -1;
            r->timer -= p_ftCommonData->x610; /* ftCo_Bury_Anim / ftCo_BuryWait_Anim (ftCommon_GrabMash: no input, no mash) */
            if (r->timer <= 0) {
                lbury_end(r, MTB_LBURY_OUT, frame); /* ftCo_800C13BC: BuryJump */
                continue;
            }
            if (r->state == MTB_LBURY_BURY) {
                --r->bury_x0;
                if (r->bury_x0 == 0) {
                    r->state = MTB_LBURY_WAIT; /* ftCo_800C124C */
                }
            }
            /* ftCo_Bury_Coll / ftCo_BuryWait_Coll: the same floor line under it, not a moving one */
            if (!floor_under(r->pos.x, r->pos.y + MTB_BURY_WAKE_DY, MTB_BURY_WAKE_DY + 1.0F, &at, &line, &normal) ||
                line != r->line || Ground_801C5700(r->line) != NULL)
            {
                lbury_end(r, MTB_LBURY_OUT, frame);
            }
            continue;
        }
    }
    for (k = s_nlb - 1; k >= 0; k--) { /* an ended record nobody released goes MTB_LBURY_LINGER steps after its end */
        if (lbury_ended(s_lb[k].state) && frame - s_lb[k].end_frame > MTB_LBURY_LINGER) {
            lbury_drop(k);
        }
    }
}

/* core/game_fma.py tag lbury: the first statement of efLib_Cb_ftCo_Bury (the mound's update). A logical mound's parent is not a
 * fighter: ftCo_800C0FCC's work for it (the line's slope, a moving floor) with the record's line; returns 1 (never a fighter
 * read). Any other mound: 0 (Melee's own update runs). */
int mtbx_lbury_mound(EF_Effect* effect)
{
    int32_t k;
    if (effect == NULL || effect->parent_gobj == NULL || effect->parent_gobj->classifier == HSD_GOBJ_CLASS_FIGHTER) {
        return 0;
    }
    for (k = 0; k < s_nlb; k++) {
        LBury* r = &s_lb[k];
        if (r->mound != NULL && r->mound == effect->gobj) {
            if (mpLib_80054ED8(r->line)) {
                Vec3 normal, offset;
                HSD_JObj* jobj = GET_JOBJ(effect->gobj);
                mpLineGetNormal(r->line, &normal);
                HSD_JObjSetRotationZ(jobj, atan2f(-normal.x, normal.y));
                if (mpGetSpeed(r->line, &r->translate, &offset)) {
                    PSVECAdd(&r->translate, &offset, &r->translate);
                    HSD_JObjSetTranslate(jobj, &r->translate);
                }
            }
            break;
        }
    }
    return 1;
}

/* PURE. */
int32_t mtbi_read_buries(MtbBuryState* out, int32_t cap)
{
    int32_t k;
    if (!mtbi_fighters_ready()) {
        return MTB_E_STATE;
    }
    for (k = 0; k < s_nlb && out != NULL && k < cap; k++) {
        const LBury* r = &s_lb[k];
        MtbBuryState* o = &out[k];
        memset(o, 0, sizeof *o);
        o->size = sizeof(MtbBuryState);
        o->victim_index = r->req.victim_index;
        o->victim_gen = r->req.victim_gen;
        o->attacker_slot = r->req.attacker_slot;
        o->seq = r->req.seq;
        o->state = r->state;
        o->motion_id = r->state == MTB_LBURY_BURY ? ftCo_MS_Bury : r->state == MTB_LBURY_WAIT ? ftCo_MS_BuryWait :
                       r->state == MTB_LBURY_OUT ? ftCo_MS_BuryJump : 0;
        o->timer = r->timer;
        o->x = r->pos.x;
        o->y = r->pos.y;
        o->floor_line = r->line;
        o->enter_frame = r->enter_frame;
        o->end_frame = r->end_frame;
        o->apply_frame = r->req.apply_frame;
        o->flags = r->mound != NULL ? MTB_LBF_MOUND : 0u;
    }
    return s_nlb;
}

/* Between steps: the host let the enemy go. */
int32_t mtbi_bury_release(int32_t victim_index, uint32_t victim_gen)
{
    int32_t k;
    if (!mtbi_fighters_ready()) {
        return MTB_E_STATE;
    }
    for (k = 0; k < s_nlb; k++) {
        if (s_lb[k].req.victim_index == victim_index && s_lb[k].req.victim_gen == victim_gen) {
            lbury_drop(k);
            return MTB_OK;
        }
    }
    return MTB_E_ARG;
}
