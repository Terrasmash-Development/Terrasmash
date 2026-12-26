// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_hit.c -- the game side of the hit bridge, MTB v2.6 (agent:w1-hit-bridge). The contract is mtb.h, block
 * "hit bridge (v2.6)"; the reasoning and the evidence are in MeleeTerraria docs/HIT_BRIDGE.md (last section).
 *
 * Built like mtb_core.c (the game's flags; its .data/.bss renamed into the rollback sections), so every static here is
 * restored by mtb_reset and belongs to the rollback state. Nothing here changes the simulation unless the host queued a
 * hit: without one the hooks only read the game and write these statics.
 *
 * The three hooks in game code are added to COPIES of the game files by core/game_fma.py, tag hitacc:
 *   ft/fighter.c  Fighter_procAttackColl: mtbx_hit_drain(gobj) right before ftColl_8007AB48(gobj). That proc starts
 *                 with ftColl_800765E0 (dmg_log0_idx = dmg_log1_idx = 0), lets the game's sweeps fill dmg_log0 for THIS
 *                 victim, and ftColl_8007AB48 resolves it (ftColl_8007A06C -> fp->dmg.facing_dir_1 ...). The resolve
 *                 into percent, knockback, hitstun and hitlag is Fighter_procCollResolve (s_link 14), same frame.
 *   ft/ftcoll.c   ftColl_800768A0 (the clear branch: no live sibling of the group) and ftColl_8007B064: a new
 *                 activation of a hit group -> mtbx_hit_group_new.
 *   ft/ftcoll.c   appended: mtbx_dmg_log0_count() (dmg_log0_idx is static).
 */
#include <Runtime/platform.h>

#include <melee/ft/forward.h>
#include <melee/it/forward.h>

#include <melee/ft/fighter.h>
#include <melee/ft/ft_0877.h>
#include <melee/ft/ftcoll.h>
#include <melee/ft/ftcommon.h> /* v2.22: ftCommon_8007F804 (the shield bubble's matrix) */
#include <melee/ft/inlines.h>
#include <melee/ft/kinds/ftCommon/forward.h>
#include <melee/ft/types.h>
#include <melee/ft/kinds/ftCommon/ftCo_ShieldBreakFly.h>
#include <melee/ft/kinds/ftCommon/ftCo_DamageIce.h>
#include <melee/gm/gmvs.h>
#include <melee/it/it_26B1.h>
#include <melee/it/it_3F14.h>
#include <melee/it/types.h>
#include <melee/lb/lbcollision.h>
#include <melee/lb/types.h>
#include <melee/pl/player.h>
#include <sysdolphin/baselib/gobj.h>
#include <sysdolphin/baselib/jobj.h> /* v2.22: the hurt capsules' bones */

#include <math.h>
#include <stdint.h>
#include <string.h>

#define MTB_BUILD 1
#include "mtb_internal.h"

#ifdef MTB_HITACC
int mtbx_dmg_log0_count(void); /* core/game_fma.py tag hitacc, appended to a copy of ft/ftcoll.c */
#endif
extern int ftColl_803C0C40[]; /* ft/ftcoll.c: the "no damage" SFX per severity (ftColl_8007925C) */

void mtbx_hit_drain(HSD_GObj* gobj);
extern int mtbgr_is_held(HSD_GObj* g); /* mtb_grab.c: a fighter holds this one */
void mtbx_hit_group_new(Fighter* fp, HitCapsule* hit);

/* ItemKind of the synthetic item: a common item outside every special case of the item-vs-fighter path --
 * not BombHei (ftColl_8007A06C case 2), not one pl_8003D60C accepts (0xA0, 0xE1, 0xEA..0xED), and the attribute
 * block below has x0_78 = 0, so the Star / Kinoko / DKinoko branch of ftColl_80077C60 (x0_78 == 4) never runs. */
#define MTB_HIT_ITEM_KIND It_Kind_Capsule
#define HB_GROUPS 9   /* x4 is the 3-bit hit_group of the scripts (lb_types spawn_hitbox_0); 8 = the thrown hitbox */
#define HB_THROWN 8
#define HB_ITEMS 64   /* items tracked for activations (more than this: their activation stays 0) */

typedef struct HitSlot {
    HSD_GObj gobj;
    Item item;
    HitCapsule hit;
} HitSlot;

typedef struct ItemTrack {
    uint32_t uid;
    uint8_t used, live, seen, new_live;
    uint32_t gen[8];
    int32_t msid;
} ItemTrack;

/* The pool: one synthetic ownerless item per hit drained in one Fighter_procAttackColl. dmg_log0 keeps pointers to
 * it (entry->gobj, entry->hit0) until ftColl_8007AB48 has read them, and fp->dmg.x1868_source keeps the gobj after
 * that (ftwobble.c reads its classifier and the item's owner, which stay ITEM and NULL), so the pool is static and
 * a slot is never freed, only refilled. */
static HitSlot s_pool[MTB_HIT_POOL];
static struct ItemAttr s_attr; /* zero: x0_78 = 0, not heavy */
static MtbIncomingHit s_q[MTB_HIT_QUEUE_MAX];
static int32_t s_nq;
static uint32_t s_q_effect[MTB_HIT_QUEUE_MAX];
/* v2.50 r4: [slot][sub]: the main fighter and its partner (Nana) can both be hit in one step */
static uint32_t s_pool_effect[MTB_MAX_SLOTS][2][MTB_HIT_POOL];
static uint32_t s_pool_frame[MTB_MAX_SLOTS][2][MTB_HIT_POOL];
static int32_t s_pool_victim[MTB_MAX_SLOTS][2][MTB_HIT_POOL];
static uint32_t s_cur_frame;  /* the step running (valid inside HSD_GObj_RunProcs) */
static uint32_t s_next_frame; /* the next step (= MtbFighterState.frame after the last step) */
static int s_stepped;         /* at least one step since the creation */
static MtbHitStats s_st;
/* v2.22 (agent:bridge-dummies): the same counters per victim slot (mtb_read_hit_stats_slot); rollback statics too */
/* v2.50 r4: [slot][sub]; mtb_read_hit_stats_slot stays the main fighter's row, mtb_read_hit_stats_sub reads either */
static MtbHitStats s_sst[MTB_MAX_SLOTS][2];
#define HIT_COUNT(slot, sub, field)                                                                                    \
    do {                                                                                                               \
        s_st.field++;                                                                                                  \
        if ((uint32_t) (slot) < (uint32_t) MTB_MAX_SLOTS) {                                                            \
            s_sst[(slot)][(sub) == 1].field++;                                                                         \
        }                                                                                                              \
    } while (0)
/* v2.49 (agent:native-v249, row 63): one row per ENGINE slot, so the phantom victims of slots 4..5 have activations too
 * (mtb_read_hitboxes of a phantom: Kirby's spat star); slots 0..3 count exactly as before. */
static uint32_t s_fgen[MTB_ENGINE_SLOTS][2][HB_GROUPS];
static uint16_t s_flive[MTB_ENGINE_SLOTS][2];
static uint16_t s_fbump[MTB_ENGINE_SLOTS][2];
/* v2.50 (agent:phantoms-unlimited): the pool's fighters outside player_slots share the profile's player_idx, so their
 * activations are kept per pool entry (mtb_read_hitboxes of a handle) and never in the profile slot's row. */
static uint32_t s_pgen[MTB_PHANTOM_POOL_MAX][HB_GROUPS];
static uint16_t s_plive[MTB_PHANTOM_POOL_MAX];
static uint16_t s_pbump[MTB_PHANTOM_POOL_MAX];
static ItemTrack s_it[HB_ITEMS];

/* v2.42 (agent:d2-contact-u06): the contact feedback seam (mtb.h, block "contact feedback (v2.42)"). Rollback statics
 * like the hit queue. A receipt identifies one applied contact: (slot, group, activation, victim kind, index, gen). */
typedef struct ContactReceipt {
    int32_t slot;
    uint32_t group, activation, victim_kind, victim_gen;
    int32_t victim_index;
    uint32_t flags; /* v2.45: a detection and a hit of the same capsule on the same victim are two contacts */
    uint8_t used;
} ContactReceipt;
static MtbContact s_cq[MTB_CONTACT_QUEUE_MAX];
static int32_t s_ncq;
static ContactReceipt s_cr[MTB_CONTACT_RECEIPTS];
static uint32_t s_cr_next;
static MtbContactStats s_cst;
static uint32_t s_cmask;   /* mtb_set_contact_slots; meaningful only with s_cmask_set (BSS zero = the default 0x1) */
static int s_cmask_set;
/* v2.45 (agent:d2e-native; mtb.h "d2e-native (v2.45)" 1): what a detection contact (MTB_CONTACT_DETECT) hands the attacker as
 * "the fighter it touched": a GObj of class fighter with no user data. The game's three detection callbacks
 * (ftCa_SpecialS_OnDetect for Falcon and Ganondorf, ftpeachspecials.c doAirEnd0) only test unk_gobj->classifier (Peach reads
 * the fighter only behind x221C_b5, the shield branch, never set here), and Fighter_procCollResolve clears unk_gobj the same
 * frame. Rollback BSS like everything here; the classifier is written at every use. */
static HSD_GObj s_detect_gobj;

/* v2.47 (agent:d2d-reflect; mtb.h "d2d-reflect (v2.47)"): the host's reflect / absorb notices, their receipts (one per projectile:
 * slot, kind, index, gen), the counters (every slot and per victim slot) and mtb_set_victim_feedback. Rollback statics. */
typedef struct DeflectReceipt {
    int32_t slot, victim_index;
    uint32_t kind, victim_gen;
    uint8_t used;
} DeflectReceipt;
static MtbDeflect s_dq[MTB_DEFLECT_QUEUE_MAX];
static int32_t s_ndq;
static DeflectReceipt s_dr[MTB_DEFLECT_RECEIPTS];
static uint32_t s_dr_next;
static MtbDeflectStats s_dst;
static MtbDeflectStats s_dsst[MTB_MAX_SLOTS];
static uint32_t s_vfb;
#define DEFLECT_COUNT(slot, field)                                                                                     \
    do {                                                                                                               \
        s_dst.field++;                                                                                                 \
        if ((uint32_t) (slot) < (uint32_t) MTB_MAX_SLOTS) {                                                            \
            s_dsst[(slot)].field++;                                                                                    \
        }                                                                                                              \
    } while (0)

/* ---- activations ---------------------------------------------------------------------------------------------- */

void mtbx_hit_group_new(Fighter* fp, HitCapsule* hit)
{
    uint32_t g;
    int sub;
    int pi;
    if (fp == NULL || hit == NULL || fp->player_idx >= MTB_ENGINE_SLOTS) {
        return;
    }
    sub = fp->is_sub_fighter ? 1 : 0;
    g = hit->x4 & 7;
    pi = mtbgr_pool_index_of_fighter(fp); /* v2.50: a fighter of the pool has its own row */
    if (pi >= 0) {
        s_pgen[pi][g]++;
        s_pbump[pi] |= (uint16_t) (1u << g);
        return;
    }
    s_fgen[fp->player_idx][sub][g]++;
    s_fbump[fp->player_idx][sub] |= (uint16_t) (1u << g);
}

static uint16_t fighter_live(const Fighter* fp)
{
    uint16_t live = 0;
    int i;
    for (i = 0; i < 4; i++) {
        if (fp->x914[i].state != HitCapsule_Disabled) {
            live |= (uint16_t) (1u << (fp->x914[i].x4 & 7));
        }
    }
    if (fp->x1064_thrownHitbox.state != HitCapsule_Disabled) {
        live |= (uint16_t) (1u << HB_THROWN);
    }
    return live;
}

static ItemTrack* item_track(uint32_t uid, int create)
{
    int i, free_i = -1;
    for (i = 0; i < HB_ITEMS; i++) {
        if (s_it[i].used && s_it[i].uid == uid) {
            return &s_it[i];
        }
        if (!s_it[i].used && free_i < 0) {
            free_i = i;
        }
    }
    if (!create || free_i < 0) {
        return NULL;
    }
    memset(&s_it[free_i], 0, sizeof s_it[free_i]);
    s_it[free_i].used = 1;
    s_it[free_i].uid = uid;
    return &s_it[free_i];
}

static void track_activations(void)
{
    HSD_GObj* g;
    int slot, sub, i, k;
    for (slot = 0; slot < MTB_ENGINE_SLOTS; slot++) { /* v2.49: the engine-only slots 4..5 too (only phantoms live there) */
        for (sub = 0; sub < 2; sub++) {
            HSD_GObj* fg = Player_GetEntityAtIndex(slot, sub);
            uint16_t live, fresh;
            if (fg == NULL || fg->user_data == NULL) {
                s_flive[slot][sub] = 0;
                s_fbump[slot][sub] = 0;
                continue;
            }
            live = fighter_live(GET_FIGHTER(fg));
            /* a group that came alive since the last step without the game clearing its list in a hooked place */
            fresh = (uint16_t) (live & ~s_flive[slot][sub] & ~s_fbump[slot][sub]);
            for (k = 0; k < HB_GROUPS; k++) {
                if (fresh & (1u << k)) {
                    s_fgen[slot][sub][k]++;
                }
            }
            s_flive[slot][sub] = live;
            s_fbump[slot][sub] = 0;
        }
    }
    for (i = 0; i < MTB_PHANTOM_POOL_MAX; i++) { /* v2.50: the same for every fighter of the pool */
        HSD_GObj* pg = mtbgr_pool_gobj(i);
        uint16_t live, fresh;
        if (pg == NULL) {
            s_plive[i] = 0;
            s_pbump[i] = 0;
            continue;
        }
        live = fighter_live(GET_FIGHTER(pg));
        fresh = (uint16_t) (live & ~s_plive[i] & ~s_pbump[i]);
        for (k = 0; k < HB_GROUPS; k++) {
            if (fresh & (1u << k)) {
                s_pgen[i][k]++;
            }
        }
        s_plive[i] = live;
        s_pbump[i] = 0;
    }
    for (i = 0; i < HB_ITEMS; i++) {
        s_it[i].seen = 0;
    }
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
        const Item* ip = g->user_data;
        ItemTrack* t;
        uint8_t live = 0, new_live = 0;
        if (ip == NULL) {
            continue;
        }
        for (k = 0; k < 4; k++) {
            if (ip->x5D4_hitboxes[k].hit.state != HitCapsule_Disabled) {
                live |= (uint8_t) (1u << (ip->x5D4_hitboxes[k].hit.x4 & 7));
                if (ip->x5D4_hitboxes[k].hit.state == HitCapsule_Unk2) {
                    new_live |= (uint8_t) (1u << (ip->x5D4_hitboxes[k].hit.x4 & 7));
                }
            }
        }
        t = item_track((uint32_t) ip->x1C, live != 0);
        if (t == NULL) {
            continue;
        }
        for (k = 0; k < 8; k++) {
            /* A script can clear and recreate a group in one step (bomb impact -> explosion).
             * The end-step live mask alone misses that activation. Count NEW once, also across hitlag. */
            if (((live & ~t->live) | (new_live & (ip->msid != t->msid ? 0xFFu : ~t->new_live))) & (1u << k)) {
                t->gen[k]++;
            }
        }
        t->live = live;
        t->new_live = new_live;
        t->msid = ip->msid;
        t->seen = 1;
    }
    for (i = 0; i < HB_ITEMS; i++) {
        if (s_it[i].used && !s_it[i].seen) {
            s_it[i].used = 0;
        }
    }
}

/* ---- the step ------------------------------------------------------------------------------------------------- */

void mtbi_hit_begin_step(uint32_t frame)
{
    s_cur_frame = frame;
}

void mtbi_hit_end_step(uint32_t frame)
{
    int32_t i, n = 0;
    track_activations();
    /* every hit for a step that has run is gone: drained (removed by the drain) or expired */
    for (i = 0; i < s_nq; i++) {
        if (s_q[i].apply_frame < frame) {
            HIT_COUNT(s_q[i].victim_slot, s_q[i].victim_sub, expired);
            continue;
        }
        if (n != i) {
            s_q[n] = s_q[i];
            s_q_effect[n] = s_q_effect[i];
        }
        n++;
    }
    s_nq = n;
    /* v2.42: the same for the contacts (a step that ran without the attacker's drain: asleep, gone, no hitacc) */
    for (i = 0, n = 0; i < s_ncq; i++) {
        if (s_cq[i].apply_frame < frame) {
            s_cst.expired++;
            continue;
        }
        if (n != i) {
            s_cq[n] = s_cq[i];
        }
        n++;
    }
    s_ncq = n;
    s_cst.pending = (uint32_t) s_ncq;
    /* v2.47: the same for the deflect notices (a step that ran without the fighter's drain) */
    for (i = 0, n = 0; i < s_ndq; i++) {
        if (s_dq[i].apply_frame < frame) {
            DEFLECT_COUNT(s_dq[i].slot, expired);
            continue;
        }
        if (n != i) {
            s_dq[n] = s_dq[i];
        }
        n++;
    }
    s_ndq = n;
    s_next_frame = frame;
    s_stepped = 1;
    s_st.frame = frame;
    s_st.pending = (uint32_t) s_nq;
}

/* ---- contact feedback (v2.42): the queue, the receipts and the drain ---------------------------------------------
 * mtb.h, block "contact feedback (v2.42)", has the contract. The drain runs from mtbx_hit_drain (the hitacc hook in the
 * attacker's Fighter_procAttackColl, before ftColl_8007AB48) and writes ONE field of the attacker, fp->dmg.x1914, the way
 * ftColl_80076ED8 writes it when the capsule lands on a fighter (ft/ftcoll.c: int_dmg = (int) dmg, or 1 when dmg rounds to
 * 0; x1914 = max). Fighter_procCollResolve consumes it the same frame: deal_dmg_cb, ftCommon_CalcHitlag, ftCommon_8007EE0C,
 * and zeroes it (ft/fighter.c). Nothing else of the game is written. */

static uint32_t contact_mask(void)
{
    return s_cmask_set ? s_cmask : 1u;
}

/* v2.44 (agent:d2b-grabs, mtb_grab.c): the same human mask for the grabs, and a group's current activation. PURE. */
uint32_t mtbx_contact_mask(void);
uint32_t mtbx_contact_mask(void)
{
    return contact_mask();
}

uint32_t mtbx_hit_activation(int32_t slot, uint32_t group);
uint32_t mtbx_hit_activation(int32_t slot, uint32_t group)
{
    if (slot < 0 || slot >= MTB_MAX_SLOTS || group >= HB_GROUPS) {
        return 0;
    }
    return s_fgen[slot][0][group];
}

/* v2.49 (agent:native-v249, row 91): the same for the slot's partner (sub 1, Nana): her catch capsule's activation. PURE. */
uint32_t mtbx_hit_activation_sub(int32_t slot, int sub, uint32_t group);
uint32_t mtbx_hit_activation_sub(int32_t slot, int sub, uint32_t group)
{
    if (slot < 0 || slot >= MTB_MAX_SLOTS || sub < 0 || sub > 1 || group >= HB_GROUPS) {
        return 0;
    }
    return s_fgen[slot][sub][group];
}

static int contact_same(const ContactReceipt* r, const MtbContact* c)
{
    return r->used && r->slot == c->attacker_slot && r->group == c->group && r->activation == c->activation &&
           r->victim_kind == c->victim_kind && r->victim_index == c->victim_index && r->victim_gen == c->victim_gen &&
           r->flags == c->flags;
}

static int contact_known(const MtbContact* c)
{
    int i;
    for (i = 0; i < MTB_CONTACT_RECEIPTS; i++) {
        if (contact_same(&s_cr[i], c)) {
            return 1;
        }
    }
    for (i = 0; i < s_ncq; i++) {
        const MtbContact* q = &s_cq[i];
        if (q->attacker_slot == c->attacker_slot && q->group == c->group && q->activation == c->activation &&
            q->victim_kind == c->victim_kind && q->victim_index == c->victim_index && q->victim_gen == c->victim_gen &&
            q->flags == c->flags)
        {
            return 1;
        }
    }
    return 0;
}

static void contact_remember(const MtbContact* c)
{
    ContactReceipt* r = &s_cr[s_cr_next % MTB_CONTACT_RECEIPTS];
    s_cr_next++;
    r->used = 1;
    r->slot = c->attacker_slot;
    r->group = c->group;
    r->activation = c->activation;
    r->victim_kind = c->victim_kind;
    r->victim_index = c->victim_index;
    r->victim_gen = c->victim_gen;
    r->flags = c->flags;
}

int32_t mtbi_set_contact_slots(uint32_t human_mask)
{
    if (human_mask & ~((1u << MTB_MAX_SLOTS) - 1u)) {
        return MTB_E_ARG;
    }
    s_cmask = human_mask;
    s_cmask_set = 1;
    return MTB_OK;
}

int32_t mtbi_notify_contact(const MtbContact* c)
{
#ifndef MTB_HITACC
    (void) c;
    s_cst.refused++;
    return MTB_E_UNSUPPORTED;
#else
    HSD_GObj* g;
    int detect;
    if (!s_stepped) {
        s_cst.refused++;
        return MTB_E_STATE;
    }
    detect = (c->flags & MTB_CONTACT_DETECT) != 0; /* v2.45: a detection capsule touched the victim: damage 0 allowed */
    if (c->magic != MTB_CONTACT_MAGIC || c->version != MTB_CONTACT_VERSION || c->size != sizeof(MtbContact) ||
        c->units_id != MTB_UNITS_ID || (c->flags & ~MTB_CONTACT_DETECT) != 0 || c->action_state < 0 || c->attacker_slot < 0 ||
        c->attacker_slot >= MTB_MAX_SLOTS || c->group >= HB_GROUPS || !isfinite(c->damage) ||
        (detect ? !(c->damage >= 0.0F) : !(c->damage > 0.0F)) ||
        c->damage > 500.0F || c->victim_kind < MTB_CONTACT_VICTIM_NPC || c->victim_kind > MTB_CONTACT_VICTIM_PROJECTILE)
    {
        s_cst.refused++;
        return MTB_E_CONTACT;
    }
    if (c->owner_kind != MTB_HB_FIGHTER || c->hitbox_index < 0 || c->hitbox_index > 3 || c->group == HB_THROWN) {
        s_cst.refused++;
        return MTB_E_UNSUPPORTED; /* items and the thrown hitbox: not in v2.42 */
    }
    if (((contact_mask() >> c->attacker_slot) & 1u) == 0) {
        s_cst.refused_slot++;
        return MTB_E_CONTACT_SLOT; /* R29: a slot the host did not declare human (a CPU) never gets feedback */
    }
    if (c->apply_frame < s_next_frame) {
        s_cst.refused++;
        return MTB_E_CONTACT_LATE;
    }
    if (c->apply_frame > s_next_frame + MTB_HIT_MAX_AHEAD) {
        s_cst.refused++;
        return MTB_E_CONTACT;
    }
    g = Player_GetEntityAtIndex(c->attacker_slot, 0);
    if (g == NULL || g->user_data == NULL) {
        s_cst.refused++;
        return MTB_E_NO_FIGHTER;
    }
    if (contact_known(c)) {
        s_cst.duplicate++;
        return MTB_CONTACT_DUPLICATE;
    }
    if (s_ncq >= MTB_CONTACT_QUEUE_MAX) {
        s_cst.refused++;
        return MTB_E_CONTACT_QUEUE;
    }
    s_cq[s_ncq++] = *c;
    s_cst.queued++;
    s_cst.pending = (uint32_t) s_ncq;
    return MTB_OK;
#endif
}

#ifdef MTB_HITACC
/* The attacker's contacts of this step. fp is the main fighter of its slot (checked by the caller). */
static void contact_drain(Fighter* fp)
{
    int32_t i, n = 0;
    int32_t slot = (int32_t) fp->player_idx;
    for (i = 0; i < s_ncq; i++) {
        const MtbContact* c = &s_cq[i];
        if (c->attacker_slot != slot || c->apply_frame != s_cur_frame) {
            if (n != i) {
                s_cq[n] = s_cq[i];
            }
            n++;
            continue;
        }
        if ((int32_t) fp->motion_id != c->action_state || (uint32_t) fp->x2068_attackID != c->attack_id ||
            (uint32_t) fp->x206C_attack_instance != c->attack_instance)
        {
            s_cst.stale_action++; /* another action by now: its callback and hitlag are not this contact's */
            continue;
        }
        {
            uint32_t cur = s_fgen[slot][0][c->group];
            if (cur != c->activation && cur != c->activation + 1u) {
                s_cst.stale_activation++;
                continue;
            }
        }
        if (c->flags & MTB_CONTACT_DETECT) {
            /* v2.45 (agent:d2e-native): a detection. Only while the capsule is still a live detection box (ftColl_8007925C
             * only writes unk_gobj for an Inert capsule); the ONE write is fp->unk_gobj, what that sweep writes for a
             * fighter's hurtbox under it, and Fighter_procCollResolve runs the action's hurtbox_detect_cb this frame. */
            const HitCapsule* h = &fp->x914[c->hitbox_index];
            if (h->state == HitCapsule_Disabled || h->element != HitElement_Inert) {
                s_cst.stale_action++;
                continue;
            }
            if (fp->unk_gobj == NULL) {
                s_detect_gobj.classifier = HSD_GOBJ_CLASS_FIGHTER;
                fp->unk_gobj = &s_detect_gobj;
            }
        } else {
            int int_dmg = (int) c->damage; /* ft/ftcoll.c ftColl_80076ED8: (int) dmg, or 1 when a positive dmg rounds to 0 */
            if (int_dmg == 0 && c->damage > 0.0F) {
                int_dmg = 1;
            }
            if (int_dmg > fp->dmg.x1914) {
                fp->dmg.x1914 = int_dmg; /* the ONE write: Fighter_procCollResolve does the rest this frame */
            }
        }
        contact_remember(c);
        s_cst.applied++;
        s_cst.last_applied_frame = s_cur_frame;
        s_cst.last_applied_damage = c->damage;
    }
    s_ncq = n;
    s_cst.pending = (uint32_t) s_ncq;
}
#endif

int32_t mtbi_read_contact_stats(MtbContactStats* out)
{
    *out = s_cst;
    out->size = sizeof(MtbContactStats);
    out->frame = s_next_frame;
    out->pending = (uint32_t) s_ncq;
    out->human_mask = contact_mask();
    out->reserved0 = out->reserved1 = 0;
    return MTB_OK;
}

/* ---- d2d-reflect (v2.47): reflectors, absorbers and counters against the host -------------------------------------
 * mtb.h, block "d2d-reflect (v2.47)", has the contract. The reads write nothing; the drain (deflect_drain, from mtbx_hit_drain in
 * the deflecting fighter's own Fighter_procAttackColl) writes on that fighter only what ftColl_8007925C writes when an item meets
 * its reflect bubble (ftColl_80077464, ft/ftcoll.c:561-659) or its absorb bubble (ft/ftcoll.c:1846-1879), and
 * Fighter_procCollResolve runs Melee's callbacks the same frame (ft/fighter.c:2958-2975). */

/* A bubble's centre as hurt_end() places a hurt capsule's end: the bone's clean world matrix times the offset, else the cached
 * position (MTB_DFS_STALE: a root bone or a dirty matrix). Only for an ACTIVE bubble (an old bone of an unused bubble is never
 * dereferenced). Writes nothing. */
static uint32_t bubble_centre(const HitResult* r, float* x, float* y, float* z)
{
    HSD_JObj* j = r->bone;
    Vec3 p;
    uint32_t stale = 0;
    if (j == NULL || HSD_JObjGetParent(j) == NULL || HSD_JObjMtxIsDirty(j)) {
        p = r->pos;
        stale = MTB_DFS_STALE;
    } else {
        MTXMultVec(j->mtx, (Vec3*) &r->offset, &p);
    }
    *x = p.x;
    *y = p.y;
    *z = p.z;
    return stale;
}

int32_t mtbi_read_deflect(int32_t slot, MtbDeflectState* out)
{
    HSD_GObj* g;
    Fighter* fp;
    uint32_t fl = 0;
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    memset(out, 0, sizeof *out);
    out->size = sizeof(MtbDeflectState);
    out->version = MTB_DEFLECT_VERSION;
    out->frame = s_next_frame;
    out->slot = slot;
    if (!s_stepped) {
        return MTB_E_STATE;
    }
    g = Player_GetEntityAtIndex(slot, 0);
    if (g == NULL || g->user_data == NULL) {
        return MTB_E_NO_FIGHTER;
    }
    fp = GET_FIGHTER(g);
    out->fighter_kind = (int32_t) fp->kind;
    out->motion_id = (int32_t) fp->motion_id;
    out->facing = fp->facing_dir;
    out->scale_y = fp->x34_scale.y;
    if (fp->reflecting) {
        fl |= MTB_DFS_REFLECT;
        fl |= bubble_centre(&fp->reflect_hit, &out->reflect_x, &out->reflect_y, &out->reflect_z);
        out->reflect_size = fp->reflect_hit.size;
        out->reflect_max_damage = fp->ReflectAttr.x1A30_maxDamage;
        out->reflect_damage_mul = fp->ReflectAttr.x1A34_damageMul;
        out->reflect_speed_mul = fp->ReflectAttr.x1A38_speedMul;
        if (fp->x2218_b4) {
            fl |= MTB_DFS_KEEP_OWNER;
        }
        if (fp->x2218_b5) {
            fl |= MTB_DFS_BEHAVIOR;
        }
    }
    if (fp->x2218_b6) {
        fl |= MTB_DFS_ABSORB;
        fl |= bubble_centre(&fp->absorb_hit, &out->absorb_x, &out->absorb_y, &out->absorb_z);
        out->absorb_size = fp->absorb_hit.size;
        if (fp->x2218_b7) {
            fl |= MTB_DFS_ABSORB_REFL;
        }
    }
    if (fp->x221B_b0 && !fp->x221A_b7) {
        float z;
        fl |= MTB_DFS_COUNTER;
        fl |= bubble_centre(&fp->shield_hit, &out->shield_x, &out->shield_y, &z);
        out->shield_size = fp->shield_hit.size;
        if (fp->x221B_b3) {
            fl |= MTB_DFS_FRONT_ONLY;
        }
    }
    out->flags = fl;
    return MTB_OK;
}

/* The engine's own sphere test of the probe against one active bubble, on a COPY of its HitResult (lbColl_80007BCC writes the
 * pos / skip_update_pos cache of what it is given; the copy keeps the fighter's untouched). A dirty or root bone would make it set
 * a matrix up: MTB_DFS_STALE instead. Arguments as ftColl_8007925C passes them (ft/ftcoll.c:1838-1840, 1849-1852), item scale 1. */
static uint32_t test_bubble(HitCapsule* cap, const HitResult* hr, Fighter* fp, uint32_t hit_flag)
{
    HitResult r = *hr;
    if (r.bone == NULL || HSD_JObjGetParent(r.bone) == NULL || HSD_JObjMtxIsDirty(r.bone)) {
        return MTB_DFS_STALE;
    }
    r.skip_update_pos = 0;
    return lbColl_80007BCC(cap, &r, ftCommon_8007F804(fp), 0, 1.0F, fp->x34_scale.y, fp->cur_pos.z) ? hit_flag : 0u;
}

int32_t mtbi_test_deflect(const MtbDeflectProbe* p, uint32_t* out_flags)
{
    HSD_GObj* g;
    Fighter* fp;
    HitCapsule cap;
    uint32_t fl = 0;
    *out_flags = 0;
    if (p->size != sizeof(MtbDeflectProbe) || p->version != MTB_DEFLECT_VERSION || !isfinite(p->x0) || !isfinite(p->y0) ||
        !isfinite(p->x1) || !isfinite(p->y1) || !isfinite(p->radius) || !(p->radius > 0.0F) || p->radius > 100.0F ||
        fabsf(p->x0) > 1.0e6F || fabsf(p->y0) > 1.0e6F || fabsf(p->x1) > 1.0e6F || fabsf(p->y1) > 1.0e6F)
    {
        return MTB_E_DEFLECT;
    }
    if (p->slot < 0 || p->slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (!s_stepped) {
        return MTB_E_STATE;
    }
    g = Player_GetEntityAtIndex(p->slot, 0);
    if (g == NULL || g->user_data == NULL) {
        return MTB_E_NO_FIGHTER;
    }
    fp = GET_FIGHTER(g);
    memset(&cap, 0, sizeof cap);
    cap.state = HitCapsule_Unk3;
    cap.scale = p->radius;
    cap.x43_b1 = 1; /* the radius is the probe's, not scaled by an item's */
    cap.x42_b1 = 1;
    cap.x42_b4 = 1;
    cap.x42_b5 = 1;
    cap.x58.x = p->x0;
    cap.x58.y = p->y0;
    cap.x58.z = fp->cur_pos.z;
    cap.x4C.x = p->x1;
    cap.x4C.y = p->y1;
    cap.x4C.z = fp->cur_pos.z;
    if (fp->reflecting) {
        fl |= test_bubble(&cap, &fp->reflect_hit, fp, MTB_DFS_REFLECT);
    }
    if (fp->x2218_b6) {
        fl |= test_bubble(&cap, &fp->absorb_hit, fp, MTB_DFS_ABSORB);
    }
    *out_flags = fl;
    return MTB_OK;
}

static int deflect_same(const DeflectReceipt* r, const MtbDeflect* d)
{
    return r->used && r->slot == d->slot && r->kind == d->kind && r->victim_index == d->victim_index &&
           r->victim_gen == d->victim_gen;
}

static int deflect_known(const MtbDeflect* d)
{
    int i;
    for (i = 0; i < MTB_DEFLECT_RECEIPTS; i++) {
        if (deflect_same(&s_dr[i], d)) {
            return 1;
        }
    }
    for (i = 0; i < s_ndq; i++) {
        const MtbDeflect* q = &s_dq[i];
        if (q->slot == d->slot && q->kind == d->kind && q->victim_index == d->victim_index && q->victim_gen == d->victim_gen) {
            return 1;
        }
    }
    return 0;
}

static void deflect_remember(const MtbDeflect* d)
{
    DeflectReceipt* r = &s_dr[s_dr_next % MTB_DEFLECT_RECEIPTS];
    s_dr_next++;
    r->used = 1;
    r->slot = d->slot;
    r->kind = d->kind;
    r->victim_index = d->victim_index;
    r->victim_gen = d->victim_gen;
}

int32_t mtbi_notify_deflect(const MtbDeflect* d)
{
#ifndef MTB_HITACC
    (void) d;
    s_dst.refused++;
    return MTB_E_UNSUPPORTED;
#else
    HSD_GObj* g;
    if (!s_stepped) {
        s_dst.refused++;
        return MTB_E_STATE;
    }
    if (d->magic != MTB_DEFLECT_MAGIC || d->version != MTB_DEFLECT_VERSION || d->size != sizeof(MtbDeflect) ||
        d->units_id != MTB_UNITS_ID || (d->kind != MTB_DEFLECT_REFLECT && d->kind != MTB_DEFLECT_ABSORB) || d->slot < 0 ||
        d->slot >= MTB_MAX_SLOTS || !isfinite(d->damage) || !(d->damage > 0.0F) || d->damage > 500.0F || !isfinite(d->src_x) ||
        !isfinite(d->src_y) || !isfinite(d->vel_x) || !isfinite(d->vel_y) || fabsf(d->src_x) > 1.0e6F ||
        fabsf(d->src_y) > 1.0e6F || fabsf(d->vel_x) > 1.0e4F || fabsf(d->vel_y) > 1.0e4F || d->counts > 1u ||
        (d->kind == MTB_DEFLECT_REFLECT && d->counts != 0u) || d->victim_index < 0)
    {
        s_dst.refused++;
        return MTB_E_DEFLECT;
    }
    if (((contact_mask() >> d->slot) & 1u) == 0) {
        DEFLECT_COUNT(d->slot, refused_slot);
        return MTB_E_DEFLECT_SLOT; /* R29: only the slots the host declared human */
    }
    if (d->apply_frame < s_next_frame) {
        DEFLECT_COUNT(d->slot, refused);
        return MTB_E_DEFLECT_LATE;
    }
    if (d->apply_frame > s_next_frame + MTB_HIT_MAX_AHEAD) {
        DEFLECT_COUNT(d->slot, refused);
        return MTB_E_DEFLECT;
    }
    g = Player_GetEntityAtIndex(d->slot, 0);
    if (g == NULL || g->user_data == NULL) {
        DEFLECT_COUNT(d->slot, refused);
        return MTB_E_NO_FIGHTER;
    }
    if (deflect_known(d)) {
        DEFLECT_COUNT(d->slot, duplicate);
        return MTB_DEFLECT_DUPLICATE;
    }
    if (s_ndq >= MTB_DEFLECT_QUEUE_MAX) {
        DEFLECT_COUNT(d->slot, refused);
        return MTB_E_DEFLECT_QUEUE;
    }
    s_dq[s_ndq++] = *d;
    DEFLECT_COUNT(d->slot, queued);
    return MTB_OK;
#endif
}

int32_t mtbi_read_deflect_stats(int32_t slot, MtbDeflectStats* out)
{
    int32_t i;
    uint32_t pending = 0;
    if (slot < -1 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    *out = slot < 0 ? s_dst : s_dsst[slot];
    for (i = 0; i < s_ndq; i++) {
        if (slot < 0 || s_dq[i].slot == slot) {
            pending++;
        }
    }
    out->size = sizeof(MtbDeflectStats);
    out->frame = s_next_frame;
    out->feedback_flags = s_vfb;
    out->pending = pending;
    return MTB_OK;
}

int32_t mtbi_set_victim_feedback(uint32_t flags)
{
    if (flags & ~MTB_VFB_COUNTER) {
        return MTB_E_ARG;
    }
    s_vfb = flags;
    return MTB_OK;
}

#ifdef MTB_HITACC
/* ft/ftcoll.c getEnvDmg / ftColl_80077464: (int) damage, or 1 when a non-zero damage truncates to 0. */
static int deflect_int_damage(float damage)
{
    int i = (int) damage;
    return (i == 0 && damage != 0.0F) ? 1 : i;
}

/* This fighter's notices of this step. fp is the main fighter of its slot (checked by the caller). */
static void deflect_drain(Fighter* fp)
{
    int32_t i, n = 0;
    int32_t slot = (int32_t) fp->player_idx;
    for (i = 0; i < s_ndq; i++) {
        const MtbDeflect* d = &s_dq[i];
        if (d->slot != slot || d->apply_frame != s_cur_frame) {
            if (n != i) {
                s_dq[n] = s_dq[i];
            }
            n++;
            continue;
        }
        if (d->kind == MTB_DEFLECT_REFLECT) {
            int dmg;
            float dir;
            if (!fp->reflecting) {
                DEFLECT_COUNT(slot, stale_bubble); /* the bubble went down since the host saw it: nothing written */
                continue;
            }
            dmg = deflect_int_damage(d->damage);
            if (d->vel_x != 0.0F) {
                dir = d->vel_x > 0.0F ? -1.0F : 1.0F;
            } else {
                dir = d->src_x > fp->cur_pos.x ? -1.0F : 1.0F;
            }
            if (dmg > fp->ReflectAttr.x1A30_maxDamage) {
                fp->ReflectAttr.x1A3C_damageOver = dmg; /* ftcoll.c:578-598: too strong, the reflector breaks */
                DEFLECT_COUNT(slot, over);
            } else {
                DEFLECT_COUNT(slot, reflected);
            }
            fp->ReflectAttr.x1A2C_reflectHitDirection = dir; /* ftcoll.c:600-613 and 643-657 */
        } else {
            if (!fp->x2218_b6) {
                DEFLECT_COUNT(slot, stale_bubble);
                continue;
            }
            fp->AbsorbAttr.x1A40_absorbHitDirection = fp->cur_pos.x > d->src_x ? -1.0F : 1.0F; /* ftcoll.c:1861-1870 */
            if (d->counts) {
                fp->AbsorbAttr.x1A44_damageTaken += deflect_int_damage(d->damage); /* ftcoll.c:1872-1877 */
                fp->AbsorbAttr.x1A48_hitsTaken++;
                DEFLECT_COUNT(slot, absorbed_counted);
            }
            DEFLECT_COUNT(slot, absorbed);
        }
        deflect_remember(d);
        s_dst.last_frame = s_cur_frame;
        s_dsst[slot].last_frame = s_cur_frame;
    }
    s_ndq = n;
}
#endif

/* ---- direction B: the queue and the drain ----------------------------------------------------------------------- */

static int finite_f(float v)
{
    return isfinite(v);
}

static int32_t queue_hit(const MtbIncomingHit* h, uint32_t effect)
{
#ifndef MTB_HITACC
    (void) h;
    s_st.refused++;
    return MTB_E_UNSUPPORTED;
#else
    HSD_GObj* g;
    if (!s_stepped) {
        s_st.refused++;
        return MTB_E_STATE;
    }
    if (h->magic != MTB_HIT_MAGIC || h->version != MTB_HITBRIDGE_VERSION || h->size != sizeof(MtbIncomingHit) ||
        h->units_id != MTB_UNITS_ID || h->reserved != 0 || h->victim_slot < 0 || h->victim_slot >= MTB_MAX_SLOTS ||
        h->victim_sub < 0 || h->victim_sub > 1 || !finite_f(h->damage) || !(h->damage > 0.0F) || h->damage > 500.0F ||
        h->kb_angle < 0 || h->kb_angle > 361 || h->kb_growth > 500 || h->set_kb > 500 || h->base_kb > 500 ||
        (h->element != HitElement_Normal && h->element != HitElement_Fire && h->element != HitElement_Electric && !((effect == 2 || effect == 3) && h->element == HitElement_Ice)) ||
        h->hurt_height < -1 || h->hurt_height > 2 || !finite_f(h->src_x) || !finite_f(h->src_y) ||
        !finite_f(h->src_vel_x) || !finite_f(h->src_vel_y) || fabsf(h->src_x) > 1.0e6F || fabsf(h->src_y) > 1.0e6F ||
        fabsf(h->src_vel_x) > 1.0e4F || fabsf(h->src_vel_y) > 1.0e4F)
    {
        s_st.refused++;
        return MTB_E_HIT;
    }
    if (h->apply_frame < s_next_frame) {
        HIT_COUNT(h->victim_slot, h->victim_sub, refused);
        return MTB_E_HIT_LATE;
    }
    if (h->apply_frame > s_next_frame + MTB_HIT_MAX_AHEAD) {
        HIT_COUNT(h->victim_slot, h->victim_sub, refused);
        return MTB_E_HIT;
    }
    /* v2.50 r4: sub 1 is the slot's Nana (mtb_nana.c's rule); a slot without her has no such victim */
    g = h->victim_sub == 1 ? (HSD_GObj*) mtbn_partner(h->victim_slot) : Player_GetEntityAtIndex(h->victim_slot, 0);
    if (g == NULL || g->user_data == NULL) {
        HIT_COUNT(h->victim_slot, h->victim_sub, refused);
        return MTB_E_NO_FIGHTER;
    }
    if (s_nq >= MTB_HIT_QUEUE_MAX) {
        HIT_COUNT(h->victim_slot, h->victim_sub, refused);
        return MTB_E_HIT_QUEUE;
    }
    s_q_effect[s_nq] = effect;
    s_q[s_nq++] = *h;
    HIT_COUNT(h->victim_slot, h->victim_sub, queued);
    s_st.pending = (uint32_t) s_nq;
    return MTB_OK;
#endif
}

int32_t mtbi_apply_hit(const MtbIncomingHit* h) { return queue_hit(h, 0); }
int32_t mtbi_apply_hit_effect(const MtbIncomingHit* h, uint32_t effect)
{
    MtbIncomingHit copy;
    if (effect > 4) return MTB_E_HIT;
    /* Validate the host image before translating the native element. */
    if (effect == 4) {
        if(h->element != HitElement_Normal && h->element != HitElement_Fire) return MTB_E_HIT;
        copy=*h; copy.element=HitElement_Fire; return queue_hit(&copy,effect);
    }
    if (effect != 2 && effect != 3) return queue_hit(h, effect);
    if (h->element != HitElement_Normal && h->element != HitElement_Fire && h->element != HitElement_Electric)
        return MTB_E_HIT;
    copy = *h; copy.element = HitElement_Ice;
    return queue_hit(&copy, effect);
}

extern uint32_t mtbx_heal_life(int slot);
typedef struct ElementReceipt { int active,slot,index; uint32_t kind,gen,life,effect; } ElementReceipt;
/* Host NPC[200] and projectile[1000], independently for each human slot; v2.50 r4: then the same rows for the slots' partners.
 * A reused host index replaces its old generation; unresolved contacts cannot exhaust a shared pool. */
#define ELEMENT_SOURCES 1200
#define ELEMENT_ENTRY_MASK 16383u /* the entry's bits in s_q_effect / s_pool_effect, above bit 16 */
static ElementReceipt element_receipts[MTB_MAX_SLOTS * 2 * ELEMENT_SOURCES];
_Static_assert(MTB_MAX_SLOTS * 2 * ELEMENT_SOURCES <= ELEMENT_ENTRY_MASK + 1u, "an element receipt's index fits its tag");

/* Called only on a resolved native damage path; source pointer correlates the winning event,
 * so a losing host hit never overrides a simultaneous fighter hit. All metadata is rollback data. */
void mtbx_hit_effect_resolved(HSD_GObj* gobj)
{
    Fighter* fp = GET_FIGHTER(gobj);
    int i, sub;
    if (fp->player_idx >= MTB_MAX_SLOTS) {
        return; /* v2.49 (agent:native-v249, row 63): a phantom of an engine-only slot (4..5) is never a host hit's victim */
    }
    sub = gobj == (HSD_GObj*) mtbn_partner(fp->player_idx) ? 1 : 0;
    for (i = 0; i < MTB_HIT_POOL; i++) {
        if ((s_pool_effect[fp->player_idx][sub][i] != 0) && s_pool_frame[fp->player_idx][sub][i] == s_cur_frame &&
            s_pool_victim[fp->player_idx][sub][i] == fp->player_idx && fp->dmg.x1868_source == &s_pool[i].gobj) {
            uint32_t tagged=s_pool_effect[fp->player_idx][sub][i];
            if(tagged & 0x100u) element_receipts[(tagged>>16)&ELEMENT_ENTRY_MASK].active=0;
            uint32_t effect=tagged&255u;
            s_pool_effect[fp->player_idx][sub][i] = 0;
            if(effect==3) {
                if(fp->motion_id != ftCo_MS_DamageIce) {
                    if(fp->dmg.kb_applied==0) { fp->x8c_kb_vel=(Vec3){0}; fp->xF0_ground_kb_vel=0; }
                    ftCo_DamageIce_Init(gobj);
                }
                return;
            }
            if(effect!=1)return;
            /* Original shield-break entry handles air/ground, landing, stand-up, Furafura,
             * native shield restoration, native percent timer and GrabMash. */
            ftCo_80098B20(gobj);
            return;
        }
    }
}

/* Squared 2D distance from p to the segment a-b, and the closest point. */
static float seg_dist2(const Vec3* a, const Vec3* b, float px, float py, Vec3* closest)
{
    float dx = b->x - a->x, dy = b->y - a->y;
    float len2 = dx * dx + dy * dy;
    float t = 0.0F;
    float cx, cy;
    if (len2 > 0.0F) {
        t = ((px - a->x) * dx + (py - a->y) * dy) / len2;
        if (t < 0.0F) {
            t = 0.0F;
        } else if (t > 1.0F) {
            t = 1.0F;
        }
    }
    cx = a->x + t * dx;
    cy = a->y + t * dy;
    if (closest != NULL) {
        closest->x = cx;
        closest->y = cy;
        closest->z = a->z + t * (b->z - a->z);
    }
    return (px - cx) * (px - cx) + (py - cy) * (py - cy);
}

/* The hurtbox the hit lands on: not intangible (lbColl_8000805C refuses only that state); one of the asked height
 * first, then the nearest to the attacker. -1 if every hurtbox is intangible. */
static int pick_hurtbox(Fighter* fp, const MtbIncomingHit* h, Vec3* contact)
{
    int n, best = -1, best_miss = 2;
    float best_d = 0.0F;
    Vec3 c;
    for (n = 0; n < fp->hurt_capsules_len && n < (int) ARRAY_SIZE(fp->hurt_capsules); n++) {
        FighterHurtCapsule* hc = &fp->hurt_capsules[n];
        int miss;
        float d;
        if (hc->capsule.state == HurtCapsule_Intangible) {
            continue;
        }
        miss = (h->hurt_height >= 0 && (int) hc->height != h->hurt_height) ? 1 : 0;
        d = seg_dist2(&hc->capsule.a_pos, &hc->capsule.b_pos, h->src_x, h->src_y, &c);
        if (best < 0 || miss < best_miss || (miss == best_miss && d < best_d)) {
            best = n;
            best_miss = miss;
            best_d = d;
            *contact = c;
        }
    }
    return best;
}

#ifdef MTB_HITACC
/* ftColl_80077C60's own multipliers of the damage (ftcoll.c: x128 when grabbed, x714 in DamageIce, x182c_behavior):
 * the hit carries the pre-image, so that percentTemp grows by the host's number (docs/HIT_BRIDGE.md 4.2, N5). */
static float damage_preimage(const Fighter* fp, float want)
{
    float m = 1.0F;
    if (fp->victim_gobj != NULL && !fp->x221B_b5) {
        m *= p_ftCommonData->x128;
    }
    if (fp->motion_id == ftCo_MS_DamageIce) {
        m *= p_ftCommonData->x714;
    }
    m *= fp->dmg.x182c_behavior;
    if (!(m > 0.0F) || !isfinite(m) || m == 1.0F) {
        return want;
    }
    return want / m;
}

/* v2.22 (agent:bridge-dummies): does a raised shield absorb this hit? ftColl_8007925C's rule for an item hitbox
 * (ft/ftcoll.c, the branch "hurt->element != HitElement_Inert && fp->x221B_b0 && hurt->x42_b1"), with the hitbox kind
 * the host's flags name (mtb.h, block v2.22): a projectile is x42_b1 = x42_b4 = 1, a contact is a fighter's body attack
 * (x42_b1 = 1, x42_b4 = 0), the environment alone is a stage hazard (ftColl_8007BAC0: never shielded). The capsule of the
 * shield test runs from the source to the hurtbox contact (radius 1, the synthetic hit's scale), on the stack: the pool
 * and the applied path stay as they were. */
static int shield_absorbs(Fighter* fp, const MtbIncomingHit* h, const Vec3* contact)
{
    HitCapsule sh;
    int projectile = (h->flags & MTB_HIF_PROJECTILE) != 0;
    int contact_hit = (h->flags & MTB_HIF_CONTACT) != 0;
    if (!fp->x221B_b0) {
        return 0;
    }
    if (!projectile && !contact_hit) {
        if (h->flags & MTB_HIF_ENVIRONMENT) {
            return 0; /* a stage hazard: ftColl_8007BAC0 has no shield check */
        }
        return 1; /* no kind named: the v2.6 rule */
    }
    if (fp->x221B_b3) { /* only from the front (Link's and Young Link's passive shield, Peach's toad) */
        if (-1.0F == fp->facing_dir) {
            if (fp->cur_pos.x < h->src_x) {
                return 0;
            }
        } else if (fp->cur_pos.x > h->src_x) {
            return 0;
        }
    }
    if (fp->x221B_b4 && !projectile) {
        return 0; /* x221B_b4 && !x42_b4: Link's passive shield never stops a body attack */
    }
    memset(&sh, 0, sizeof sh);
    sh.state = HitCapsule_Unk3;
    sh.damage = h->damage;
    sh.scale = 1.0F;
    sh.element = h->element;
    sh.x42_b1 = 1;
    sh.x42_b4 = projectile ? 1 : 0;
    sh.x42_b5 = 1;
    sh.x58.x = h->src_x;
    sh.x58.y = h->src_y;
    sh.x58.z = fp->cur_pos.z;
    sh.x4C = *contact;
    return lbColl_80007BCC(&sh, &fp->shield_hit, ftCommon_8007F804(fp), 0, 1.0F, fp->x34_scale.y, fp->cur_pos.z) ? 1 : 0;
}

/* v2.47 (agent:d2d-reflect; mtb.h "d2d-reflect (v2.47)" 5): with MTB_VFB_COUNTER, a hit the bubble just absorbed is recorded on
 * the fighter the way ftColl_8007925C records an item on a shield (ft/ftcoll.c:1955-1963): the contact point, then
 * ftColl_80077688 (x19A4, specialn_facing_dir, x19A0, x1964), and Fighter_procCollResolve calls shield_hit_cb this frame
 * (ft/fighter.c:2930-2939): Marth's / Roy's counter (ftmarsspeciallw.c:308-346), Peach's Toad (ftpeachspecialn.c:378-394),
 * Link's passive shields' push. Never the Guard shield (x221A_b7: the only bubble with shield health, fighter.c:2847-2861; the
 * host keeps every Terraria hit off a raised shield, R19) and never a CPU (R29). The synthetic item is a pool slot built like
 * drain_one's, with the hit's own damage: the shield path never applies the victim's multipliers (no damage_preimage). It is in no
 * item list, so none of its own shield callbacks ever runs; ftLib_IsFighter(NULL) is false (x19BC = 6, no player). */
static void record_on_shield(Fighter* fp, const MtbIncomingHit* h, int k, const Vec3* contact);

static void counter_feedback(Fighter* fp, const MtbIncomingHit* h, int32_t vs, int k, const Vec3* contact)
{
    if ((s_vfb & MTB_VFB_COUNTER) == 0 || fp->x221A_b7 || !fp->x221B_b0 || (uint32_t) vs >= (uint32_t) MTB_MAX_SLOTS ||
        ((contact_mask() >> vs) & 1u) == 0 || k < 0 || k >= MTB_HIT_POOL)
    {
        return;
    }
    record_on_shield(fp, h, k, contact);
    DEFLECT_COUNT(vs, countered);
}

/* v2.49 (agent:native-v249, row 18; mtb.h "native-v249 (v2.49)" 3): a MTB_HIF_SHIELD_ONLY hit on a raised GUARD shield (x221A_b7
 * with the bubble up, ftCo_Guard.c) of a human slot is recorded the same way, so Fighter_procCollResolve applies Melee's own shield
 * damage, shieldstun (shield_hit_cb ftCo_80092E50: GuardSetOff) and hitlag. Returns 1 when recorded. */
static int shield_guard_record(Fighter* fp, const MtbIncomingHit* h, int32_t vs, int k, const Vec3* contact)
{
    if (!fp->x221A_b7 || !fp->x221B_b0 || (uint32_t) vs >= (uint32_t) MTB_MAX_SLOTS || ((contact_mask() >> vs) & 1u) == 0 ||
        k < 0 || k >= MTB_HIT_POOL)
    {
        return 0;
    }
    record_on_shield(fp, h, k, contact);
    return 1;
}

/* The item hitbox on a shield of ftColl_8007925C (ft/ftcoll.c:1955-1963) with the host hit as a pool item: the contact point,
 * then ftColl_80077688. Used by counter_feedback (v2.47) and shield_guard_record (v2.49). */
static void record_on_shield(Fighter* fp, const MtbIncomingHit* h, int k, const Vec3* contact)
{
    HitSlot* s;
    Vec3 coll_pos;
    float coll_angle = 0.0F;
    s = &s_pool[k];
    memset(s, 0, sizeof *s);
    s->gobj.classifier = HSD_GOBJ_CLASS_ITEM;
    s->gobj.user_data = &s->item;
    s->item.entity = &s->gobj;
    s->item.owner = NULL;
    s->item.kind = MTB_HIT_ITEM_KIND;
    s->item.xCC_item_attr = &s_attr;
    s->item.scl = 1.0F;
    s->item.facing_dir = h->src_x < fp->cur_pos.x ? 1.0F : -1.0F;
    s->item.pos.x = h->src_x;
    s->item.pos.y = h->src_y;
    s->item.pos.z = fp->cur_pos.z;
    s->item.x40_vel.x = h->src_vel_x;
    s->item.x40_vel.y = h->src_vel_y;
    s->item.x40_vel.z = 0.0F;
    s->hit.state = HitCapsule_Unk3;
    s->hit.damage = h->damage;
    s->hit.unk_count = (u32) (s32) h->damage;
    s->hit.scale = 1.0F;
    s->hit.kb_angle = h->kb_angle;
    s->hit.x24 = h->kb_growth;
    s->hit.x28 = h->set_kb;
    s->hit.x2C = h->base_kb;
    s->hit.element = h->element;
    s->hit.x40_b2 = 1;
    s->hit.x40_b3 = 1;
    s->hit.x42_b1 = 1;
    s->hit.x42_b4 = (h->flags & MTB_HIF_PROJECTILE) ? 1 : 0;
    s->hit.x42_b5 = 1;
    s->hit.x58.x = h->src_x;
    s->hit.x58.y = h->src_y;
    s->hit.x58.z = fp->cur_pos.z;
    s->hit.x4C = *contact;
    s->hit.hurt_coll_pos = *contact;
    coll_pos = *contact;
    if (!fp->x221B_b2 && fp->x221B_b1) {
        lbColl_80007DD8(&s->hit, &fp->shield_hit, ftCommon_8007F804(fp), &coll_pos, &coll_angle, s->item.scl);
    }
    ftColl_80077688(&s->item, &s->hit, fp, &coll_pos, coll_angle);
}

static void drain_one(Fighter* fp, const MtbIncomingHit* h, int k, uint32_t effect)
{
    HitSlot* s;
    FighterHurtCapsule* hurt;
    Vec3 contact;
    int n, before, after;
    int32_t vs = h->victim_slot;

    /* ftColl_8007925C's order: the shield first (it continues to the next item), then intangibility. v2.22: the shield
     * by Melee's rule for the kind of hitbox (shield_absorbs); the hurtbox contact is picked first for its geometry
     * (pick_hurtbox is a pure read; with every hurtbox intangible the fighter's position stands in). */
    n = pick_hurtbox(fp, h, &contact);
    if (n < 0) {
        contact = fp->cur_pos;
    }
    if (h->flags & MTB_HIF_SHIELD_ONLY) {
        /* v2.49 (row 18): offered only because the shield is up: recorded on the Guard shield, or dropped; never damage */
        if (shield_guard_record(fp, h, vs, k, &contact)) {
            s_st.shield_recorded++;
            if ((uint32_t) vs < (uint32_t) MTB_MAX_SLOTS) {
                s_sst[vs][h->victim_sub == 1].shield_recorded++;
            }
        }
        HIT_COUNT(vs, h->victim_sub, shielded);
        return;
    }
    if (shield_absorbs(fp, h, &contact)) {
        counter_feedback(fp, h, vs, k, &contact); /* v2.47: nothing unless MTB_VFB_COUNTER and a counter bubble */
        HIT_COUNT(vs, h->victim_sub, shielded);
        return;
    }
    if ((int) fp->x1988 == 2 || (int) fp->x198C == 2) {
        HIT_COUNT(vs, h->victim_sub, intangible);
        return;
    }
    if (n < 0) {
        HIT_COUNT(vs, h->victim_sub, intangible);
        return;
    }
    before = mtbx_dmg_log0_count();
    if (before >= MTB_HIT_POOL || k >= MTB_HIT_POOL) {
        HIT_COUNT(vs, h->victim_sub, log_full);
        return;
    }
    hurt = &fp->hurt_capsules[n];
    s = &s_pool[k];
    memset(s, 0, sizeof *s);
    s->gobj.classifier = HSD_GOBJ_CLASS_ITEM;
    s->gobj.user_data = &s->item;
    s->item.entity = &s->gobj;
    s->item.owner = NULL; /* no fighter: no staling (plStale), no combo count (ftColl_8007646C), no pl_8003EB30 */
    s->item.kind = MTB_HIT_ITEM_KIND;
    s->item.xCC_item_attr = &s_attr;
    s->item.scl = 1.0F;
    s->item.facing_dir = h->src_x < fp->cur_pos.x ? 1.0F : -1.0F;
    s->item.pos.x = h->src_x;
    s->item.pos.y = h->src_y;
    s->item.pos.z = fp->cur_pos.z;
    s->item.x40_vel.x = h->src_vel_x;
    s->item.x40_vel.y = h->src_vel_y;
    s->item.x40_vel.z = 0.0F;
    s->hit.state = HitCapsule_Unk3;
    s->hit.x4 = 0;
    s->hit.damage = damage_preimage(fp, h->damage);
    s->hit.unk_count = (u32) (s32) s->hit.damage;
    s->hit.scale = 1.0F;
    s->hit.kb_angle = h->kb_angle;
    s->hit.x24 = h->kb_growth;
    s->hit.x28 = h->set_kb;
    s->hit.x2C = h->base_kb;
    s->hit.element = h->element;
    s->hit.x40_b2 = 1;
    s->hit.x40_b3 = 1;
    s->hit.x42_b5 = 1;
    s->hit.x4C = contact;
    s->hit.x58 = contact;
    s->hit.hurt_coll_pos = contact;
    s->hit.coll_distance = 1.0e9F; /* far above p_ftCommonData->x7A8: the solid branch, never the tip log */

    ftColl_80077C60(&s->item, &s->hit, fp, (HitCapsule*) hurt);
    after = mtbx_dmg_log0_count();

    /* What ftColl_8007925C does right after the call: the "no damage" sound, or the hit sound handle. */
    if ((int) fp->x1988 != 0 || (int) fp->x198C != 0 || fp->x221D_b6 || hurt->capsule.state != HurtCapsule_Enabled) {
        ft_PlaySFX(fp, ftColl_803C0C40[s->hit.sfx_severity], 0x7FU, 0x40U);
    } else if ((u32) s->hit.sfx_kind == 0xDU && (u32) s->hit.sfx_severity == 2) {
        fp->x215C = lbColl_80005BB0(&s->hit, 0x72 + fp->player_idx * 2 + (u8) fp->is_sub_fighter);
    } else {
        fp->x2160 = lbColl_80005BB0(&s->hit, 0x7E + fp->player_idx * 2 + (u8) fp->is_sub_fighter);
    }
    if (after > before) {
        s_pool_effect[vs][h->victim_sub == 1][k] = effect;
        s_pool_frame[vs][h->victim_sub == 1][k] = s_cur_frame;
        s_pool_victim[vs][h->victim_sub == 1][k] = vs;
        HIT_COUNT(vs, h->victim_sub, applied);
        s_st.last_applied_frame = s_cur_frame;
        if ((uint32_t) vs < (uint32_t) MTB_MAX_SLOTS) {
            s_sst[vs][h->victim_sub == 1].last_applied_frame = s_cur_frame;
        }
    } else {
        HIT_COUNT(vs, h->victim_sub, invincible);
    }
}
#endif

void mtbx_hit_drain(HSD_GObj* gobj)
{
#ifdef MTB_HITACC
    Fighter* fp;
    int32_t i, n = 0, k = 0, sub = 0;
    if ((s_nq == 0 && s_ncq == 0 && s_ndq == 0) || gobj == NULL || gobj->user_data == NULL) {
        return;
    }
    fp = GET_FIGHTER(gobj);
    if (fp->player_idx >= MTB_MAX_SLOTS) {
        return;
    }
    if (fp->is_sub_fighter || Player_GetEntityAtIndex(fp->player_idx, 0) != gobj) {
        /* v2.50 r4: the slot's Nana drains the hits aimed at her (victim_sub 1) and nothing else: the contacts and the deflects
         * stay the main fighter's. The inactive Zelda / Sheik (is_sub_fighter too) is no partner. */
        if (s_nq == 0 || gobj != (HSD_GObj*) mtbn_partner(fp->player_idx)) {
            return;
        }
        sub = 1;
    }
    if (sub == 0 && s_ncq != 0) {
        contact_drain(fp); /* v2.42: this ATTACKER's contacts of this step (its own procAttackColl) */
    }
    if (sub == 0 && s_ndq != 0) {
        deflect_drain(fp); /* v2.47: this fighter's reflects / absorbs of this step (after the game's own item sweep) */
    }
    if (s_nq == 0) {
        return;
    }
    /* this victim's hits of this step, in queue order; the others stay */
    for (i = 0; i < s_nq; i++) {
        if (s_q[i].apply_frame == s_cur_frame && s_q[i].victim_slot == (int32_t) fp->player_idx && s_q[i].victim_sub == sub) {
            if (sub == 1 && mtbgr_is_held(gobj)) {
                HIT_COUNT(s_q[i].victim_slot, sub, intangible); /* a held Nana takes no host hit: dropped, the host may offer it again */
                continue;
            }
            drain_one(fp, &s_q[i], k++, s_q_effect[i]);
            continue;
        }
        if (n != i) {
            s_q[n] = s_q[i];
            s_q_effect[n] = s_q_effect[i];
        }
        n++;
    }
    s_nq = n;
    s_st.pending = (uint32_t) s_nq;
#else
    (void) gobj;
#endif
}

int32_t mtbi_read_hit_stats(MtbHitStats* out)
{
    *out = s_st;
    out->size = sizeof(MtbHitStats);
    out->frame = s_next_frame;
    out->pending = (uint32_t) s_nq;
    out->item_dir_threshold = it_804D6D28 != NULL ? it_804D6D28->x78_float : 0.0F;
    out->tip_threshold = p_ftCommonData != NULL ? p_ftCommonData->x7A8 : 0.0F;
    out->kb_to_speed = p_ftCommonData != NULL ? p_ftCommonData->x100 : 0.0F;
    /* v2.49: out->shield_recorded is the counter itself (it was reserved, 0) */
    return MTB_OK;
}

/* v2.22 (agent:bridge-dummies): the counters of one victim slot (mtb.h, block v2.22). PURE. */
int32_t mtbi_read_hit_stats_slot(int32_t slot, MtbHitStats* out)
{
    return mtbi_read_hit_stats_sub(slot, 0, out);
}

/* v2.50 r4: the same for one entity of the slot (sub 1: Nana). A slot without her reads zeroes. PURE. */
int32_t mtbi_read_hit_stats_sub(int32_t slot, int32_t sub, MtbHitStats* out)
{
    int32_t i;
    uint32_t pending = 0;
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (sub != 0 && sub != 1) {
        return MTB_E_ARG;
    }
    for (i = 0; i < s_nq; i++) {
        if (s_q[i].victim_slot == slot && s_q[i].victim_sub == sub) {
            pending++;
        }
    }
    *out = s_sst[slot][sub];
    out->size = sizeof(MtbHitStats);
    out->frame = s_next_frame;
    out->pending = pending;
    out->item_dir_threshold = it_804D6D28 != NULL ? it_804D6D28->x78_float : 0.0F;
    out->tip_threshold = p_ftCommonData != NULL ? p_ftCommonData->x7A8 : 0.0F;
    out->kb_to_speed = p_ftCommonData != NULL ? p_ftCommonData->x100 : 0.0F;
    /* v2.49: out->shield_recorded is the counter itself (it was reserved, 0) */
    return MTB_OK;
}

/* One end of a hurt capsule as lb_8000B1CC would place it, without writing anything: the bone's world matrix when the
 * game left it clean, else the capsule's cached end (flag). */
static void hurt_end(HurtCapsule* c, const Vec3* offset, const Vec3* cached, float* x, float* y, float* z, uint32_t* flags)
{
    HSD_JObj* j = c->bone;
    Vec3 p;
    if (j == NULL || HSD_JObjGetParent(j) == NULL) {
        p = *cached;
        *flags |= MTB_HURT_ROOT;
    } else if (HSD_JObjMtxIsDirty(j)) {
        p = *cached;
        *flags |= MTB_HURT_STALE;
    } else {
        MTXMultVec(j->mtx, (Vec3*) offset, &p);
    }
    *x = p.x;
    *y = p.y;
    *z = p.z;
}

/* v2.22 (agent:bridge-dummies): the hurt capsules of slot's main fighter (mtb.h, block v2.22). PURE. */
int32_t mtbi_read_hurtboxes(int32_t slot, MtbHurtbox* out, int32_t cap)
{
    return mtbi_read_hurtboxes_sub(slot, 0, out, cap);
}

/* v2.50 r4: the same for one entity of the slot (sub 1: Nana, 0 capsules without her). PURE. */
int32_t mtbi_read_hurtboxes_sub(int32_t slot, int32_t sub, MtbHurtbox* out, int32_t cap)
{
    HSD_GObj* g;
    Fighter* fp;
    int32_t n, i;
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (sub != 0 && sub != 1) {
        return MTB_E_ARG;
    }
    if (!s_stepped) {
        return 0;
    }
    g = sub == 1 ? (HSD_GObj*) mtbn_partner(slot) : Player_GetEntityAtIndex(slot, 0);
    if (g == NULL || g->user_data == NULL) {
        return 0;
    }
    fp = GET_FIGHTER(g);
    n = fp->hurt_capsules_len;
    if (n > (int32_t) ARRAY_SIZE(fp->hurt_capsules)) {
        n = (int32_t) ARRAY_SIZE(fp->hurt_capsules);
    }
    for (i = 0; i < n && out != NULL && i < cap; i++) {
        FighterHurtCapsule* hc = &fp->hurt_capsules[i];
        MtbHurtbox* o = &out[i];
        memset(o, 0, sizeof *o);
        o->size = sizeof(MtbHurtbox);
        o->slot = slot;
        o->index = i;
        o->state = (int32_t) hc->capsule.state;
        o->height = (int32_t) hc->height;
        o->bone = hc->capsule.bone_idx;
        o->grabbable = hc->is_grabbable ? 1 : 0;
        o->body_status = (int32_t) (((uint32_t) fp->x1988 & 0xFFu) | (((uint32_t) fp->x198C & 0xFFu) << 8));
        hurt_end(&hc->capsule, &hc->capsule.a_offset, &hc->capsule.a_pos, &o->a_x, &o->a_y, &o->a_z, &o->flags);
        hurt_end(&hc->capsule, &hc->capsule.b_offset, &hc->capsule.b_pos, &o->b_x, &o->b_y, &o->b_z, &o->flags);
        o->radius = hc->capsule.scale;
    }
    return n;
}

/* ---- direction A: pure reads ---------------------------------------------------------------------------------- */

/* Melee's knockback (the DLL's ftColl_80079AB0, with the patched fused multiply-adds) against a weight-100 victim at
 * 0 % before the hit: ftColl_GetDamageCount reads x1830_percent (0) and the formula adds percentTemp, which in
 * ftColl_8007A06C already holds this hit's damage.
 * Attempt 2 (N1 of the second review, H1 of the first): the scratch victim lives on the STACK, zeroed on every call. In
 * attempt 1 it was a file static, and this file's statics are renamed into the rollback sections, so every "pure" read
 * wrote 3 fields into rollback state (5904 writes per recording, measured). The result is identical: the static was
 * never written anywhere but these three fields, and the rest of it stayed at its BSS zeroes. */
static float npc_knockback(HitCapsule* h, u32 unk_count, float damage, float attack)
{
    Fighter kbfp;
    if (p_ftCommonData == NULL) {
        return 0.0F;
    }
    memset(&kbfp, 0, sizeof kbfp);
    kbfp.x2225_b7 = 0;
    kbfp.dmg.x1830_percent = 0.0F;
    kbfp.dmg.x1838_percentTemp = damage;
    return ftColl_80079AB0(&kbfp, h, unk_count, gm_8016B248(), attack, 1.0F, 100.0F);
}

static void fill(MtbHitbox* o, HitCapsule* h, float owner_scale, float damage, u32 unk_count, float attack)
{
    int i;
    uint32_t nv = 0;
    memset(o, 0, sizeof *o);
    o->size = sizeof *o;
    o->state = (int32_t) h->state;
    o->group = h->x4;
    o->damage = damage;
    o->radius = h->x43_b1 ? h->scale : h->scale * owner_scale;
    o->kb_angle = h->kb_angle;
    o->kb_growth = h->x24;
    o->set_kb = h->x28;
    o->base_kb = h->x2C;
    o->element = h->element;
    o->shield_damage = h->x34;
    o->flags = (h->x40_b2 ? MTB_HBF_AERIAL : 0) | (h->x40_b3 ? MTB_HBF_GROUNDED : 0) |
               (h->x42_b5 ? MTB_HBF_FIGHTERS : 0) | (h->element == HitElement_Catch ? MTB_HBF_CATCH : 0) |
               (h->element == HitElement_Inert ? MTB_HBF_INERT : 0) | (h->state == HitCapsule_Unk2 ? MTB_HBF_NEW : 0);
    o->unk_count = h->unk_count;
    o->pos[0] = h->x4C.x;
    o->pos[1] = h->x4C.y;
    o->pos[2] = h->x4C.z;
    o->prev[0] = h->x58.x;
    o->prev[1] = h->x58.y;
    o->prev[2] = h->x58.z;
    for (i = 0; i < (int) ARRAY_SIZE(h->victims_1); i++) {
        if (h->victims_1[i].victim != NULL) {
            nv++;
        }
    }
    o->victims = nv;
    o->npc_kb = npc_knockback(h, unk_count, damage, attack);
    o->npc_launch_speed = p_ftCommonData != NULL ? o->npc_kb * p_ftCommonData->x100 : 0.0F;
    o->frame = s_next_frame;
}

/* The live capsules of one fighter entity of the slot, appended at out[n..] (counted past cap); returns the new count.
 * v2.45 (agent:d2e-native): shared by the main fighter and the partner (extra = MTB_HBF_SUB for her). */
static int32_t fighter_capsules_gen(Fighter* fp, int32_t slot, const uint32_t* gen, uint32_t extra, MtbHitbox* out, int32_t cap, int32_t n);
static int32_t fighter_capsules(Fighter* fp, int32_t slot, int sub, uint32_t extra, MtbHitbox* out, int32_t cap, int32_t n)
{
    return fighter_capsules_gen(fp, slot, s_fgen[slot][sub], extra, out, cap, n);
}

/* v2.50: the same with the activations of a row (a slot's entity, or a pool entry's) */
static int32_t fighter_capsules_gen(Fighter* fp, int32_t slot, const uint32_t* gen, uint32_t extra, MtbHitbox* out, int32_t cap, int32_t n)
{
    int i;
    for (i = 0; i < 5; i++) {
        HitCapsule* h = i < 4 ? &fp->x914[i] : &fp->x1064_thrownHitbox;
        MtbHitbox* o;
        if (h->state == HitCapsule_Disabled) {
            continue;
        }
        n++;
        if (out == NULL || n > cap) {
            continue;
        }
        o = &out[n - 1];
        fill(o, h, fp->x34_scale.y, h->damage, h->unk_count, Player_GetAttackRatio(fp->player_idx));
        o->owner_kind = MTB_HB_FIGHTER;
        o->owner_slot = slot;
        o->index = i;
        o->activation = gen[i < 4 ? (h->x4 & 7) : HB_THROWN];
        if (i == 4) {
            o->flags |= MTB_HBF_THROWN;
        } else if (h->hit_grabbed_victim_only) {
            o->flags |= MTB_HBF_GRAB_ONLY;
        }
        o->flags |= extra;
        o->attack_id = (uint32_t) fp->x2068_attackID;
        o->attack_instance = (uint32_t) fp->x206C_attack_instance;
    }
    return n;
}

int32_t mtbi_read_hitboxes(int32_t slot, MtbHitbox* out, int32_t cap)
{
    HSD_GObj* g;
    Fighter* fp;
    int32_t n;
    if (!s_stepped) {
        return 0;
    }
    {
        int pi = mtbgr_pool_index(slot); /* v2.50: a pool handle (Kirby's spat star): its fighter, its own activations */
        if (pi >= 0) {
            g = mtbgr_pool_gobj(pi);
            return g != NULL ? fighter_capsules_gen(GET_FIGHTER(g), slot, s_pgen[pi], 0, out, cap, 0) : 0;
        }
    }
    g = Player_GetEntityAtIndex(slot, 0);
    if (g == NULL || g->user_data == NULL) {
        return 0;
    }
    fp = GET_FIGHTER(g);
    n = fighter_capsules(fp, slot, fp->is_sub_fighter ? 1 : 0, 0, out, cap, 0);
    /* v2.45 (agent:d2e-native; mtb.h "d2e-native (v2.45)" 2): the partner's (Nana's) capsules after the main fighter's,
     * flagged MTB_HBF_SUB, with the activations the bridge has kept for (slot, sub 1) since v2.6. mtb_nana.c's rule: entity
     * 1 of kind Ft_Kind_Nana only (never Zelda's / Sheik's inactive form). Every other slot: exactly what v2.44 returned. */
    g = (HSD_GObj*) mtbn_partner(slot);
    if (g != NULL && g->user_data != NULL) {
        n = fighter_capsules(GET_FIGHTER(g), slot, 1, MTB_HBF_SUB, out, cap, n);
    }
    return n;
}

int32_t mtbi_read_item_hitboxes(uint32_t uid, MtbHitbox* out, int32_t cap)
{
    HSD_GObj* g;
    int32_t n = 0;
    int found = 0, k;
    if (!s_stepped) {
        return uid == MTB_HIT_ALL_ITEMS ? 0 : MTB_E_ARG;
    }
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
        Item* ip = g->user_data;
        HSD_GObj* owner;
        int32_t owner_slot = -1;
        float attack = 1.0F;
        ItemTrack* t;
        if (ip == NULL || (uid != MTB_HIT_ALL_ITEMS && (uint32_t) ip->x1C != uid)) {
            continue;
        }
        found = 1;
        owner = ip->owner;
        /* the owner rule of mtb_read_items (pc/slp.c capture_items) */
        if (owner != NULL && owner->classifier == HSD_GOBJ_CLASS_FIGHTER && owner->user_data != NULL) {
            owner_slot = GET_FIGHTER(owner)->player_idx;
            attack = Player_GetAttackRatio(owner_slot);
        }
        t = item_track((uint32_t) ip->x1C, 0);
        for (k = 0; k < 4; k++) {
            HitCapsule* h = &ip->x5D4_hitboxes[k].hit;
            MtbHitbox* o;
            float raw;
            if (h->state == HitCapsule_Disabled) {
                continue;
            }
            n++;
            if (out == NULL || n > cap) {
                continue;
            }
            o = &out[n - 1];
            /* ftColl_80077C60: raw_dmg = it_8026B1D4 (the damage, plus a speed term for flagged items), and the
             * log's size_of_xC (the knockback count) is its truncation */
            raw = it_8026B1D4(g, h);
            fill(o, h, ip->scl, raw, (u32) (s32) raw, attack);
            o->owner_kind = MTB_HB_ITEM;
            o->owner_slot = owner_slot;
            o->item_uid = (uint32_t) ip->x1C;
            o->index = k;
            o->activation = t != NULL ? t->gen[h->x4 & 7] : 0;
            if (h->x42_b6) {
                o->flags |= MTB_HBF_GRAB_ONLY;
            }
            o->attack_id = (uint32_t) ip->xD88_attackID;
            o->attack_instance = (uint32_t) ip->xD8C_attack_instance;
        }
        if (uid != MTB_HIT_ALL_ITEMS) {
            break;
        }
    }
    if (uid != MTB_HIT_ALL_ITEMS && !found) {
        return MTB_E_ARG;
    }
    return n;
}

/* A host handed over this life. Its queued hazards cannot land on the next fighter in this slot.
 * Advance activation generations so a fresh attack never inherits an old NPC victim list. */
void mtbi_hit_forget_slot(int32_t slot)
{
    int i, n = 0, sub, group;
    for (i = 0; i < s_nq; i++) {
        if (s_q[i].victim_slot == slot) continue;
        s_q[n] = s_q[i];
        s_q_effect[n] = s_q_effect[i];
        n++;
    }
    s_nq = n;
    memset(&s_sst[slot], 0, sizeof s_sst[slot]);
    for (sub = 0; sub < 2; sub++) {
        s_flive[slot][sub] = s_fbump[slot][sub] = 0;
        for (group = 0; group < HB_GROUPS; group++) s_fgen[slot][sub][group]++;
    }
    /* v2.42: the slot's queued contacts and receipts go with the life */
    for (i = 0, n = 0; i < s_ncq; i++) {
        if (s_cq[i].attacker_slot == slot) continue;
        s_cq[n++] = s_cq[i];
    }
    s_ncq = n;
    s_cst.pending = (uint32_t) s_ncq;
    for (i = 0; i < MTB_CONTACT_RECEIPTS; i++) {
        if (s_cr[i].used && s_cr[i].slot == slot) s_cr[i].used = 0;
    }
    /* v2.47: the slot's deflect notices, receipts and counters go with the life */
    for (i = 0, n = 0; i < s_ndq; i++) {
        if (s_dq[i].slot == slot) continue;
        s_dq[n++] = s_dq[i];
    }
    s_ndq = n;
    for (i = 0; i < MTB_DEFLECT_RECEIPTS; i++) {
        if (s_dr[i].used && s_dr[i].slot == slot) s_dr[i].used = 0;
    }
    memset(&s_dsst[slot], 0, sizeof s_dsst[slot]);
}

/* A failed/unresolved admission retains its roll; only actual damage settles it.
 * Fresh hits mix their first admitted frame, giving one 10% bucket per attack. */
int32_t mtbi_apply_elemental_hit(const MtbIncomingHit* h, uint32_t family)
{
    if(!h || family<1 || family>2 || h->victim_slot<0 || h->victim_slot>=MTB_MAX_SLOTS ||
       h->victim_sub<0 || h->victim_sub>1 || (h->source_kind!=1 && h->source_kind!=2) || h->element!=HitElement_Normal)
        return MTB_E_HIT;
    int count=h->source_kind==1?200:1000;
    if(h->source_index<0 || h->source_index>=count)return MTB_E_HIT;
    uint32_t life=mtbx_heal_life(h->victim_slot);
    int entry=(h->victim_slot+h->victim_sub*MTB_MAX_SLOTS)*ELEMENT_SOURCES+(h->source_kind==1?0:200)+h->source_index;
    ElementReceipt* r=&element_receipts[entry];
    int reuse=r->active && r->gen==h->source_gen && r->life==life;
    uint32_t hash=2166136261u;
    uint32_t keys[]={h->source_kind,h->source_index,h->source_gen,(uint32_t)(h->victim_slot+h->victim_sub*MTB_MAX_SLOTS),life,h->apply_frame};
    for(int i=0;i<6;i++)hash=(hash^keys[i])*16777619u;
    uint32_t effect=reuse ? r->effect : hash%10u==0u?(family==1?3u:4u):0u;
    int32_t rc=mtbi_apply_hit_effect(h,effect);
    if(rc==MTB_OK) {
        *r=(ElementReceipt){1,h->victim_slot,h->source_index,h->source_kind,h->source_gen,life,effect};
        s_q_effect[s_nq-1]=effect | 0x100u | ((uint32_t)entry<<16);
    }
    return rc;
}
