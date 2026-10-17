// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_items.c -- MTB v2.20 (agent:peach-items, MeleeTerraria docs/ITEMS_TERRARIA.md "Ronda 3"): what a host needs to
 * draw and to bridge the items, game side (compiled with the game flags; its statics are renamed into the rollback
 * sections, so a snapshot/restore and mtb_reset cover the queue below).
 *
 *   mtbi_read_item_ext   a pure read of one item by uid (MtbItemExt): the Slippi "misc" bytes with the rule of the
 *                        port's own Slippi writer (src/pc/slp.c capture_items), the turnip face, the holder slot.
 *   mtbi_note_item_hit   queues "item uid's hitbox struck a host-side target (a Terraria NPC)"; mtbit_before_procs
 *                        applies the queue at the start of the next step, before HSD_GObj_RunProcs, exactly as the game
 *                        records an item that struck another item (itcoll.c it_802706D0_sub3): damage dealt, the
 *                        out-direction from the velocity or the position, no fighter victim, the target position. The
 *                        item's own proc 14 (Item_8026A294 -> OnGiveDamageThink -> its DmgDealt callback, then its
 *                        hitlag) does the rest in that step. Only for the kinds whose DmgDealt callback was read
 *                        (mtbit_note_kind_ok) and only for items nobody holds.
 * Nothing here runs unless the host calls these exports: the 29 recordings and every step without a note are
 * unchanged (the queue is empty and mtbit_before_procs returns at once). */
#include <Runtime/platform.h>

#include <melee/ft/forward.h>
#include <melee/it/forward.h>

#include <melee/ft/fighter.h>
#include <melee/ft/ftparts.h>                /* v2.45 (agent:d2e-native): ftPartSetRotY, the model's root facing */
#include <melee/ft/kinds/ftCommon/forward.h> /* v2.45: ftCo_MS_Count, the first character-specific action */
#include <melee/ft/types.h>
#include <melee/it/item.h>
#include <melee/it/types.h>
#include <melee/it/itCharItems.h>
#include <melee/it/it_3F14.h>
#include <melee/it/kinds/types.h>
#include <melee/mp/mpcoll.h>         /* v2.45 round 2: mpColl_80043680, the article's collision data restarted at its mirrored position */
#include <melee/pl/player.h>
#include <sysdolphin/baselib/gobj.h>
#include <sysdolphin/baselib/jobj.h> /* v2.45: HSD_JObjSetTranslate, the mirrored spawn position */

#include <math.h>
#include <stdint.h>
#include <string.h>

#define MTB_BUILD 1
#include "mtb_internal.h"

#define NOTE_CAP 32
struct mtbit_note {
    uint32_t uid;
    int32_t damage;
    float x, y;
};
static struct mtbit_note s_notes[NOTE_CAP];
static int32_t s_nnotes;
static uint32_t s_applied, s_dropped; /* rollback state, for mtb_read_item_note_stats */

static Item* find_item(uint32_t uid)
{
    HSD_GObj* g;
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
        Item* ip = g->user_data;
        if (ip != NULL && (uint32_t) ip->x1C == uid) {
            return ip;
        }
    }
    return NULL;
}

/* The slot whose fighter (main entity or Nana) holds item_gobj in fp->item_gobj, else -1. */
static int32_t holder_of(HSD_GObj* item_gobj)
{
    int32_t slot;
    for (slot = 0; slot < MTB_MAX_SLOTS; slot++) {
        int32_t sub;
        for (sub = 0; sub < 2; sub++) {
            HSD_GObj* e = Player_GetEntityAtIndex(slot, sub);
            if (e != NULL && e->user_data != NULL && GET_FIGHTER(e)->item_gobj == item_gobj) {
                return slot;
            }
        }
    }
    return -1;
}

/* The kinds whose DmgDealt callback this note was checked against (each reads only its own item, never the xCF4
 * victim, which the note leaves NULL as it_802706D0_sub3 does):
 *   It_Kind_Peach_Turnip  itPeachTurnip_Logic56_DmgDealt: itColl_BounceOffVictim + motion 1, false
 *   It_Kind_BombHei       it_3F14_Logic6_DmgDealt: explodes (it_80280B60) unless msid 7 or xDDC, false
 *   It_Kind_Dosei         itDosei_Logic7_DmgDealt: a voice (Item_8026AF0C with HSD_Randi(3)), bounces in msid 5, false
 *   It_Kind_Sword         itSword_Logic12_DmgDealt: bounces in msid 3 (thrown), false
 *   It_Kind_Link_Bomb / CLink_Bomb: it_8029F960 reads only its own velocity and attributes,
 *     explodes above the throw-speed thresholds, otherwise bounces; msid 5 is a no-op. */
int mtbit_note_kind_ok(int32_t kind)
{
    return kind == It_Kind_Peach_Turnip || kind == It_Kind_BombHei || kind == It_Kind_Dosei || kind == It_Kind_Sword || kind == It_Kind_Link_Bomb || kind == It_Kind_CLink_Bomb;
}

int32_t mtbi_read_item_ext(uint32_t uid, MtbItemExt* out)
{
    MtbItemExt o;
    Item* ip;
    uint32_t n;
    if (mtbi_lifecycle() == 0) {
        return MTB_E_STATE;
    }
    if (out == NULL || out->size < 16u) {
        return MTB_E_ARG;
    }
    ip = find_item(uid);
    if (ip == NULL) {
        return MTB_E_ARG;
    }
    memset(&o, 0, sizeof o);
    o.size = (uint32_t) sizeof o;
    o.uid = uid;
    o.kind = (int32_t) ip->kind;
    o.variant = -1;
    o.base_damage = -1;
    /* src/pc/slp.c capture_items: the low bytes of item-variable words, for the kinds Slippi documents them for */
    switch (ip->kind) {
    case It_Kind_Samus_Missile:
        o.misc[0] = (uint8_t) ip->xDD4_itemVar.samusmissile.is_smash_missile;
        break;
    case It_Kind_Peach_Turnip:
        o.misc[1] = (uint8_t) ip->xDD4_itemVar.peachturnip.xDD8;
        o.variant = ip->xDD4_itemVar.peachturnip.xDD8;
        o.base_damage = ip->xDD4_itemVar.peachturnip.xDDC_damage;
        break;
    case It_Kind_Samus_Charge:
        o.misc[2] = (uint8_t) ip->xDD4_itemVar.samuschargeshot.xDE8;
        o.misc[3] = (uint8_t) ip->xDD4_itemVar.samuschargeshot.xDEC;
        break;
    case It_Kind_Mewtwo_ShadowBall:
        o.misc[2] = (uint8_t) ip->xDD4_itemVar.mewtwoshadowball.x14;
        o.misc[3] = (uint8_t) ip->xDD4_itemVar.mewtwoshadowball.x18;
        break;
    default:
        break;
    }
    o.holder_slot = holder_of(ip->entity);
    o.hold_kind = (int32_t) ip->hold_kind;
    o.damage_taken = (float) ip->xC9C;
    if (ip->xDC8_word.flags.x13) {
        o.flags |= MTB_IX_HELD;
    }
    if (ip->xDC8_word.flags.x15 && ip->xB8_itemLogicTable != NULL && ip->xB8_itemLogicTable->picked_up != NULL) {
        o.flags |= MTB_IX_GRABBABLE; /* item.c's pick-up test: x15 and a picked_up callback */
    }
    if (ip->xDC8_word.flags.x9) {
        o.flags |= MTB_IX_HITLAG;
    }
    if (mtbit_note_kind_ok((int32_t) ip->kind)) {
        o.flags |= MTB_IX_NOTE_OK;
    }
    n = out->size < (uint32_t) sizeof o ? out->size : (uint32_t) sizeof o;
    memcpy(out, &o, n);
    out->size = n;
    return MTB_OK;
}

int32_t mtbi_note_item_hit(uint32_t uid, float damage, float x, float y)
{
    Item* ip;
    int32_t dmg;
    int32_t i;
    if (mtbi_lifecycle() != 2) {
        return MTB_E_STATE;
    }
    if (!isfinite(damage) || !isfinite(x) || !isfinite(y) || damage < 0.0F || damage > 999.0F) {
        return MTB_E_ARG;
    }
    ip = find_item(uid);
    if (ip == NULL) {
        return MTB_E_ARG;
    }
    if (!mtbit_note_kind_ok((int32_t) ip->kind) || ip->xDC8_word.flags.x13) {
        return 0; /* not applied: a kind not reviewed, or a held item (its holder's attack: as a fighter's hit) */
    }
    /* ftcoll.c's rule for a hit's damage: 0 stays 0, a fraction below 1 counts as 1 */
    dmg = damage != 0.0F ? ((int32_t) damage != 0 ? (int32_t) damage : 1) : 0;
    if (dmg == 0) {
        return 0;
    }
    for (i = 0; i < s_nnotes; i++) {
        if (s_notes[i].uid == uid) { /* one note per item and step: the strongest */
            if (dmg > s_notes[i].damage) {
                s_notes[i].damage = dmg;
                s_notes[i].x = x;
                s_notes[i].y = y;
            }
            return 1;
        }
    }
    if (s_nnotes >= NOTE_CAP) {
        s_dropped++;
        return MTB_E_ARG;
    }
    s_notes[s_nnotes].uid = uid;
    s_notes[s_nnotes].damage = dmg;
    s_notes[s_nnotes].x = x;
    s_notes[s_nnotes].y = y;
    s_nnotes++;
    return 1;
}

/* mtbi_step_pads, before HSD_GObj_RunProcs: it_802706D0_sub3 (itcoll.c) for a target that is not a fighter. */
void mtbaim_prune(void);
void mtbit_before_procs(void)
{
    mtbaim_prune();
    int32_t i;
    if (s_nnotes == 0) {
        return;
    }
    for (i = 0; i < s_nnotes; i++) {
        Item* ip = find_item(s_notes[i].uid);
        float dir;
        if (ip == NULL || ip->xDC8_word.flags.x13 || !mtbit_note_kind_ok((int32_t) ip->kind)) {
            s_dropped++;
            continue;
        }
        if (fabsf(ip->x40_vel.x) < it_804D6D28->xD4) {
            dir = ip->pos.x > s_notes[i].x ? -1.0F : 1.0F;
        } else {
            dir = ip->x40_vel.x < 0.0F ? -1.0F : 1.0F;
        }
        ip->xCB8_outDamageDirection = dir;
        if (s_notes[i].damage > ip->xC34_damageDealt) {
            ip->xC34_damageDealt = s_notes[i].damage;
        }
        ip->xCF4_fighterGObjUnk = NULL;
        ip->xCD4.x = s_notes[i].x;
        ip->xCD4.y = s_notes[i].y;
        ip->xCD4.z = 0.0F;
        s_applied++;
    }
    s_nnotes = 0;
}

int32_t mtbi_read_item_note_stats(uint32_t* out3)
{
    if (out3 == NULL) {
        return MTB_E_ARG;
    }
    out3[0] = (uint32_t) s_nnotes;
    out3[1] = s_applied;
    out3[2] = s_dropped;
    return MTB_OK;
}

/* Auto aim is a host extension, never a change to Melee's default pad or combat rules.
 * Records live in rollback sections and reset with the engine. A uid is consumed on its
 * first free moving frame even if aim is off, so toggling never steers in-flight articles. */
#define AIM_CAP 256
struct aim_target { int enabled; float x, y; };
struct aim_launch { uint32_t uid; int aimed, launched, holder_slot; float nx, ny; };
static struct aim_target s_aim[MTB_MAX_SLOTS];
static struct aim_launch s_launch[AIM_CAP];
static int s_launch_count;
static int s_turn[MTB_MAX_SLOTS]; /* v2.45 (agent:d2e-native; mtb.h "d2e-native (v2.45)" 5): mtb_set_article_turn; rollback state */

int32_t mtbi_set_article_aim(int32_t slot, int32_t enabled, float x, float y)
{
    if (slot < 0 || slot >= MTB_MAX_SLOTS) return MTB_E_SLOT;
    if (enabled != 0 && enabled != 1) return MTB_E_ARG;
    if (!isfinite(x) || !isfinite(y) || fabsf(x) > 1000000.0F || fabsf(y) > 1000000.0F) return MTB_E_ARG;
    if (mtbi_lifecycle() != 2) return MTB_E_STATE;
    s_aim[slot].enabled = enabled;
    s_aim[slot].x = x; s_aim[slot].y = y;
    return MTB_OK;
}

/* v2.45 (agent:d2e-native): the turn toward the aim target on fire, per slot. Off until the host sets it. */
int32_t mtbi_set_article_turn(int32_t slot, int32_t enabled)
{
    if (slot < 0 || slot >= MTB_MAX_SLOTS) return MTB_E_SLOT;
    if (enabled != 0 && enabled != 1) return MTB_E_ARG;
    if (mtbi_lifecycle() != 2) return MTB_E_STATE;
    s_turn[slot] = enabled;
    return MTB_OK;
}

/* mtbi_create_all: new fighters start with the turn off (the host sends it again, as it sends the aim). */
void mtbaim_on_create(void)
{
    memset(s_turn, 0, sizeof s_turn);
}

static int aim_kind(int kind)
{
    switch (kind) {
    case It_Kind_Mario_Fire: case It_Kind_DrMario_Vitamin:
    case It_Kind_Fox_Laser: case It_Kind_Falco_Laser:
    case It_Kind_Link_Arrow: case It_Kind_CLink_Arrow:
    case It_Kind_Link_Boomerang: case It_Kind_CLink_Boomerang:
    case It_Kind_Ness_PKFire: case It_Kind_Ness_PKFlush:
    case It_Kind_Seak_NeedleThrow:
    case It_Kind_Pikachu_TJolt_Ground: case It_Kind_Pikachu_TJolt_Air:
    case It_Kind_Pichu_TJolt_Ground: case It_Kind_Pichu_TJolt_Air:
    case It_Kind_Samus_Charge: case It_Kind_Samus_Missile:
    case It_Kind_Peach_Turnip: case It_Kind_Mewtwo_ShadowBall:
    case It_Kind_Luigi_Fire: case It_Kind_Yoshi_EggThrow:
    case It_Kind_IceClimber_Ice: case It_Kind_GameWatch_Chef:
    case It_Kind_Koopa_Flame: case It_Kind_Peach_ToadSpore:
    case It_Kind_Kirby_MarioFire: case It_Kind_Kirby_DrMarioVitamin:
    case It_Kind_Kirby_LuigiFire: case It_Kind_Kirby_IceClimberIce:
    case It_Kind_Kirby_PeachToadSpore: case It_Kind_Kirby_FoxLaser:
    case It_Kind_Kirby_FalcoLaser: case It_Kind_Kirby_LinkArrow:
    case It_Kind_Kirby_CLinkArrow: case It_Kind_Kirby_MewtwoShadowBall:
    case It_Kind_Kirby_NessPKFlush: case It_Kind_Kirby_PikachuTJolt_Ground:
    case It_Kind_Kirby_PikachuTJolt_Air: case It_Kind_Kirby_PichuTJolt_Ground:
    case It_Kind_Kirby_PichuTJolt_Air: case It_Kind_Kirby_SamusCharge:
    case It_Kind_Kirby_SeakNeedleThrow: case It_Kind_Kirby_KoopaFlame:
    case It_Kind_Kirby_GameWatchChef: case It_Kind_Kirby_CBeam:
        return 1;
    default: return 0; /* held props, hit effects, melee-body articles, common items */
    }
}

static struct aim_launch* launch_of(uint32_t uid)
{
    int i;
    for (i = 0; i < s_launch_count; i++) if (s_launch[i].uid == uid) return &s_launch[i];
    return NULL;
}
void mtbaim_prune(void)
{
    int i = 0;
    while (i < s_launch_count) {
        if (find_item(s_launch[i].uid) == NULL) s_launch[i] = s_launch[--s_launch_count];
        else i++;
    }
}

void mtbaim_launch(void* obj)
{
    HSD_GObj* g = obj;
    Item* ip = g->user_data;
    HSD_GObj* owner;
    struct aim_launch* launch;
    struct aim_target* aim;
    float speed, dx, dy, length, angle;
    int slot, k;
    if (!aim_kind(ip->kind) || ip->xDC8_word.flags.x9) return;
    launch = launch_of((uint32_t) ip->x1C);
    if (launch == NULL) {
        if (s_launch_count == AIM_CAP) return;
        launch = &s_launch[s_launch_count++];
        memset(launch, 0, sizeof *launch); launch->uid = (uint32_t) ip->x1C;
        launch->holder_slot = -1;
    }
    if (launch->launched) return;
    owner = ip->owner;
    if (ip->xDC8_word.flags.x13) {
        launch->holder_slot = holder_of(ip->entity);
        if (owner != NULL && owner->classifier == HSD_GOBJ_CLASS_FIGHTER && owner->user_data != NULL)
            launch->holder_slot = GET_FIGHTER(owner)->player_idx;
        return;
    }
    /* Charging balls exist before their release; their release flags are set by the original spawn code. */
    if ((ip->kind == It_Kind_Samus_Charge || ip->kind == It_Kind_Kirby_SamusCharge) && !ip->xDD4_itemVar.samuschargeshot.xDE8) return;
    if ((ip->kind == It_Kind_Mewtwo_ShadowBall || ip->kind == It_Kind_Kirby_MewtwoShadowBall) && !ip->xDD4_itemVar.mewtwoshadowball.x14) return;
    speed = sqrtf(ip->x40_vel.x * ip->x40_vel.x + ip->x40_vel.y * ip->x40_vel.y);
    if (!isfinite(speed) || speed < 0.00001F) return;
    launch->launched = 1;
    slot = launch->holder_slot;
    if (owner != NULL && owner->classifier == HSD_GOBJ_CLASS_FIGHTER && owner->user_data != NULL)
        slot = GET_FIGHTER(owner)->player_idx;
    if (slot < 0 || slot >= MTB_MAX_SLOTS) return;
    aim = &s_aim[slot];
    if (!aim->enabled) return;
    /* v2.45 (agent:d2e-native; mtb.h "d2e-native (v2.45)" 5): face the target when it is behind the owner, once, as the
     * projectile appears. Only the owner fighter itself (never a released article's former holder, never Nana), only in a
     * character-specific action (a special, ftCo_MS_Count and above), only beyond the dead zone; then the aim rotation. */
    if (s_turn[slot] && owner != NULL && owner->classifier == HSD_GOBJ_CLASS_FIGHTER && owner->user_data != NULL) {
        Fighter* fp = GET_FIGHTER(owner);
        float ddx = aim->x - fp->cur_pos.x;
        if (!fp->is_sub_fighter && (int32_t) fp->motion_id >= (int32_t) ftCo_MS_Count && isfinite(ddx) &&
            ddx * fp->facing_dir < -MTB_TURN_DEAD_ZONE)
        {
            fp->facing_dir = -fp->facing_dir;                           /* ftCo_Turn_Anim_Inner */
            ftPartSetRotY(fp, 0, (float) (M_PI_2 * fp->facing_dir));   /* Fighter_ChangeMotionState's root rotation, now */
            ip->facing_dir = -ip->facing_dir;
            ip->x40_vel.x = -ip->x40_vel.x;
            ip->pos.x = 2.0F * fp->cur_pos.x - ip->pos.x;               /* born on the new front (coordinator's a) */
            if (g->hsd_obj != NULL) HSD_JObjSetTranslate((HSD_JObj*) g->hsd_obj, &ip->pos);
            /* round 2 (review R1): none of the article's trails may cross the owner. Its collision data starts again at the new
             * position (what the spawn does, mpColl_80043680: cur = prev = last = pos); each live capsule is re-seeded there
             * (x4C mirrored about the owner, x58 = x4C), so it_8027129C's next sweep runs from the mirrored point onward and
             * never from the old front through the fighter; a laser's own previous point (itFoxlaser_UnkMotion1_Phys ->
             * it_8029C4D4, the ray's stage check) is the new position too. */
            mpColl_80043680(&ip->x378_itemColl, &ip->pos);
            for (k = 0; k < 4; k++) {
                HitCapsule* h = &ip->x5D4_hitboxes[k].hit;
                if (h->state == HitCapsule_Unk2 || h->state == HitCapsule_Unk3) {
                    h->x4C.x = 2.0F * fp->cur_pos.x - h->x4C.x;
                    h->x58 = h->x4C;
                }
            }
            if (ip->kind == It_Kind_Fox_Laser || ip->kind == It_Kind_Falco_Laser || ip->kind == It_Kind_Kirby_FoxLaser ||
                ip->kind == It_Kind_Kirby_FalcoLaser)
            {
                ip->xDD4_itemVar.ray.pos = ip->pos;
            }
        }
    }
    dx = aim->x - ip->pos.x; dy = aim->y - ip->pos.y;
    length = sqrtf(dx * dx + dy * dy);
    if (!isfinite(length) || length < 0.00001F) return;
    launch->aimed = 1; launch->nx = dx / length; launch->ny = dy / length;
    ip->x40_vel.x = speed * launch->nx; ip->x40_vel.y = speed * launch->ny;
    angle = atan2f(ip->x40_vel.y, ip->x40_vel.x);
    /* These original physics callbacks reconstruct velocity from their launch angle. */
    if (ip->kind == It_Kind_Pikachu_TJolt_Ground || ip->kind == It_Kind_Pichu_TJolt_Ground || ip->kind == It_Kind_Kirby_PikachuTJolt_Ground || ip->kind == It_Kind_Kirby_PichuTJolt_Ground) ip->xDD4_itemVar.pikachujoltground.xDD4 = angle;
    if (ip->kind == It_Kind_Koopa_Flame || ip->kind == It_Kind_Kirby_KoopaFlame) ip->xDD4_itemVar.koopaflame.x24_angle = atan2f(ip->x40_vel.x, ip->x40_vel.y);
    if (ip->kind == It_Kind_Kirby_CBeam) {
        ip->xDD4_itemVar.kirbycutterbeam.angle = atan2f(-ip->x40_vel.y, ip->x40_vel.x * ip->facing_dir);
        /* Its ground integrator projects movement onto the floor. Use its existing air path for an upward launch. */
        if (ip->x40_vel.y > 0.0F && ip->ground_or_air == GA_Ground) ip->ground_or_air = GA_Air;
    }
    if (ip->kind == It_Kind_Samus_Missile) ip->xDD4_itemVar.samusmissile.x8 = -ip->facing_dir * atan2f(ip->x40_vel.y, ip->x40_vel.x * ip->facing_dir);
    if (ip->kind == It_Kind_Link_Boomerang || ip->kind == It_Kind_CLink_Boomerang) ip->xDD4_itemVar.linkboomerang.xF74 = angle;
    if (ip->kind == It_Kind_Samus_Charge || ip->kind == It_Kind_Kirby_SamusCharge) ip->xDD4_itemVar.samuschargeshot.xDD8 = angle;
    if (ip->kind == It_Kind_Mewtwo_ShadowBall || ip->kind == It_Kind_Kirby_MewtwoShadowBall) ip->xDD4_itemVar.mewtwoshadowball.x4.x = angle;
    if (ip->kind == It_Kind_Fox_Laser || ip->kind == It_Kind_Falco_Laser || ip->kind == It_Kind_Kirby_FoxLaser || ip->kind == It_Kind_Kirby_FalcoLaser) ip->xDD4_itemVar.foxlaser.angle = angle;
}

/* A missile launched at a host NPC must never run Melee's fighter-seeking callback.
 * Preserve its original speed/acceleration caps along the fixed launch ray; no host homing. */
int mtbaim_missile(void* obj)
{
    HSD_GObj* g = obj;
    Item* ip = g->user_data;
    struct aim_launch* launch = launch_of((uint32_t) ip->x1C);
    itSamusMissileAttributes* attr;
    float speed;
    if (launch == NULL || !launch->aimed) return 0;
    attr = DP(itSamusMissileAttributes, ip->xC4_article_data->x4_specialAttributes);
    speed = sqrtf(ip->x40_vel.x * ip->x40_vel.x + ip->x40_vel.y * ip->x40_vel.y);
    if (ip->msid == 0) {
        if (ip->xDAC_itcmd_var0 != 0) speed = attr->xC;
        else if (speed > attr->x14) speed *= attr->x10;
    } else if (ip->msid == 1 && ip->xDB0_itcmd_var1 != 0) {
        speed += attr->x30;
        if (speed > attr->x34) speed = attr->x34;
    }
    ip->x40_vel.x = speed * launch->nx; ip->x40_vel.y = speed * launch->ny;
    ip->xDD4_itemVar.samusmissile.x8 = -ip->facing_dir * atan2f(ip->x40_vel.y, ip->x40_vel.x * ip->facing_dir);
    return 1;
}

/* Some fighter callbacks spawn/release items after the item proc's turn this frame.
 * Finish their launch in the same frame, before the host's first read and next movement. */
void mtbaim_after_procs(void)
{
    HSD_GObj* g;
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
        if (g->user_data != NULL) mtbaim_launch(g);
    }
}
