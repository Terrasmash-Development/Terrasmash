// SPDX-License-Identifier: GPL-3.0-or-later
/* Private WOF authority. Included by mtb_core.c.
 * One command lasts one step and is cleared by mtbw_after_step.
 * The life id and the WOF death stamp live outside that struct, in this file's
 * statics, so a rollback image of mtb_core.o keeps them and a one-step clear does not. */
#include <stddef.h>
_Static_assert(sizeof(MtbWofCommand) == 32, "WOF command size");
_Static_assert(offsetof(MtbWofCommand, dx) == 16, "WOF command displacement");
_Static_assert(offsetof(MtbWofCommand, death_reason) == 24, "WOF command reason");
typedef struct WofPending {
    MtbWofCommand command;
    HSD_GObj* entity;
    Vec3 start, previous_self_vel;
    int queued, active;
    int applied; /* kirby-stuck: the first mtbx_wof_motion call of the step displaced the fighter (zero before every step and at every queue) */
    uint32_t life;
} WofPending;
static WofPending s_wof[MTB_MAX_SLOTS];
/* Identity of the entity currently in the slot. Starts at 1 on match create.
 * mtbw_forget_slot bumps it (replace, or a respawn that actually ran). A death does not. */
static uint32_t s_life[MTB_MAX_SLOTS];
/* Set only when a reason 11 or 12 command is applied, at the engine frame of that step
 * (before s_frame++). The host callback sees s_frame == death_frame + 1. */
static uint8_t s_death_valid[MTB_MAX_SLOTS];
static uint32_t s_death_frame[MTB_MAX_SLOTS];

static int mtbw_live(Fighter* fp)
{
    return fp && !fp->is_sub_fighter && !fp->stamina_dead &&
        !(fp->motion_id >= 0 && fp->motion_id <= 13) && !fp->is_sleeping;
}
/* This port's create path writes Gm_PKind_Human. CPU dummies are excluded by the host's
 * IsHuman flag, which native cannot see. A removed slot is Gm_PKind_NA and fails here.
 * Nana is the sub GObj: mtbw_live already rejects is_sub_fighter, and motion ignores a GObj
 * that is not the queued main entity. */
static int mtbw_human(int slot)
{
    return Player_GetPlayerSlotType(slot) == Gm_PKind_Human;
}
extern int mtbgr_holds_or_held(HSD_GObj* g); /* kirby-stuck: mtb_grab.c, the two grab facts of mtb_read_grab */
/* kirby-stuck round 4 (Astra review of round 3): the native guard is the host's rule, not a list of its own.
 *
 * The host (source/Common/Engine/HoleRescueController.cs, Exemption) decides a lift while the fighter is in an action of the LIFT FAMILY (HoleRescuePolicy.IsEffort,
 * 15..37: walk, turn, dash, run, the jump squat, the jumps, the falls: the actions of a fighter pressing at a wedge) and passes that action in the command's
 * `reserved` field. The lift may go on only while the fighter is in THAT action or in the FALL FAMILY (29..34: the first command of a grounded fighter makes it
 * airborne with ftCo_Fall_Enter, so the action becomes Fall on purpose), is not in hitlag, holds nobody and is not held (HoleRescuePolicy.LiftMayGoOn + the
 * controller's hitlag / holds / held tests). The numbers below are the host's; HoleRescueTests.cs reads them from this patch and fails if they differ.
 *
 * Two instants, because of how the engine runs a step (found in the bench): mtbi_step_pads feeds a NEUTRAL pad to a fighter with a pending WOF command, so nothing
 * the player presses can start an attack, a special, a guard, a grab or a jump inside the step of a command, and what changes the fighter's action before the
 * displacement is the neutral pad's own continuation (Walk -> Wait, Run -> RunBrake, KneeBend -> Jump...). Hence:
 *  - at the START of the step (mtbw_pending, before the pad is chosen and before any proc runs): the host's rule, word for word, on the state the host checked: the
 *    action must be the action of the decision or in the fall family, no hitlag, nobody held either way. A command that fails it is not pending at all: nothing is
 *    displaced, the player's pad passes, the step is the one it would have been without the command (the host sees the fighter not carried and aborts). This is
 *    the class of states the controller calls incompatible: an attack or its charge, a special, a guard, a jump taken out of a walk (the jump squat is in the
 *    family but is not the action of the decision), a grab, damage with or without hitlag, a knockdown, a ledge, a captured or held state, a landing...
 *  - at the DISPLACEMENT (both calls, mtbw_lift_call_ok): what can have happened since the step began is the neutral pad's continuation or a host event queued for
 *    the step, so the engine lets Wait and the lift family through (14..37) and declines everything else, and again hitlag / holds / held. A grounded fighter's
 *    action is replaced by Fall_Enter, which is why this second look exists: it must not hide an attack, a special or a hit that the host's after-step check
 *    would otherwise only see as 'Fall'.
 * Order of the procs (HSD_GObj_RunProcs runs priority by priority over all the GObjs; Fighter_Create sets them up as Hitlag 0, Anim 1, Cpu 2, Input 3, Update 4, Map 6,
 * IK 7, Accessory 8, CollPos 9, GrabColl 12, AttackColl 13, CollResolve 14, ft/fighter.c): the first call is in the Update proc, right before ftCo_800D3158; the
 * second is the first line of the Map proc. Between them only the priority 5 procs of other GObjs run (items, the stage's own), which do not change a fighter's
 * action; what the step's hits and grabs do (GrabColl, AttackColl, CollResolve) comes after the Map proc, so a hit in the very step of the command is the host's to
 * see after the step (bench H11, N37). What only the host knows (the input lock, the Wall of Flesh fight, a detached fighter, no mesh) it checks before it queues;
 * mtbw_live covers a fighter that is gone or dead. */
#define MTBW_LIFT_FIRST 15
#define MTBW_LIFT_LAST 37
#define MTBW_FALL_FIRST 29
#define MTBW_FALL_LAST 34
static int mtbw_lift_busy(HSD_GObj* gobj, Fighter* fp)
{
    if (fp->dmg.x195c_hitlag_frames > 0.0F) return 1;   /* Exemption: hitlag */
    return mtbgr_holds_or_held(gobj);                   /* Exemption: it holds someone / it is held */
}
/* the start of the step: the host's rule on the state it checked */
static int mtbw_lift_pre_ok(HSD_GObj* gobj, Fighter* fp, int start)
{
    int m = (int) fp->motion_id;
    if (mtbw_lift_busy(gobj, fp)) return 0;
    return m == start || (m >= MTBW_FALL_FIRST && m <= MTBW_FALL_LAST);   /* Exemption: the action changed, the fall family allowed */
}
/* the displacement: Wait and the lift family (the neutral pad's continuations), nothing else */
static int mtbw_lift_call_ok(HSD_GObj* gobj, Fighter* fp)
{
    int m = (int) fp->motion_id;
    if (mtbw_lift_busy(gobj, fp)) return 0;
    return m == 14 || (m >= MTBW_LIFT_FIRST && m <= MTBW_LIFT_LAST);
}
int32_t mtbi_queue_wof(const MtbWofCommand* c)
{
    HSD_GObj* gobj;
    WofPending* w;
    if (c->size != sizeof *c || (c->flags & ~3u) || /* kirby-stuck: bit 1 = leave the floor first */
        /* kirby-stuck round 4: a lift (bit 1) rides on the tongue (bit 0) and names the action the host decided it in: the lift family */
        ((c->flags & 2u) ? (!(c->flags & 1u) || c->reserved < (uint32_t) MTBW_LIFT_FIRST || c->reserved > (uint32_t) MTBW_LIFT_LAST) : c->reserved != 0) ||
        (c->death_reason != 0 && c->death_reason != 11 && c->death_reason != 12) ||
        (c->death_reason && !(c->flags & 1u)) || !finite2(c->dx, c->dy) ||
        c->dx*c->dx+c->dy*c->dy > 39.511f ||
        (!(c->flags & 1u) && (c->dx != 0 || c->dy != 0))) return MTB_E_ARG;
    if (c->slot < 0 || c->slot >= MTB_MAX_SLOTS) return MTB_E_SLOT;
    if (s_state != ST_FIGHTER || c->frame != s_frame) return MTB_E_STATE;
    gobj = Player_GetEntity(c->slot);
    if (!gobj || !mtbw_live(GET_FIGHTER(gobj)) || !mtbw_human(c->slot)) return MTB_E_NO_FIGHTER;
    w = &s_wof[c->slot];
    if (w->queued) return MTB_E_STATE;
    w->command = *c; w->entity = gobj; w->queued = 1; w->life = s_life[c->slot];
    w->applied = 0;
    return MTB_OK;
}
static int mtbw_pending(int slot)
{
    WofPending* w = &s_wof[slot];
    return w->queued && w->life == s_life[slot] && w->command.frame == s_frame &&
        (w->command.flags & 1u) != 0 && Player_GetEntity(slot) == w->entity && mtbw_human(slot) &&
        /* kirby-stuck round 4: a lift is pending only for a fighter in a state the lift may go on in (mtbw_lift_pre_ok, the host's rule); otherwise the command does
         * nothing at all this step: no displacement, no neutral pad (the player's input passes), no Fall_Enter */
        ((w->command.flags & 2u) == 0 || mtbw_lift_pre_ok(w->entity, GET_FIGHTER(w->entity), (int) w->command.reserved));
}
static void mtbw_before_step(void)
{
    int slot;
    for (slot = 0; slot < MTB_MAX_SLOTS; slot++) {
        WofPending* w = &s_wof[slot];
        Fighter* fp;
        w->active = 0;
        w->applied = 0;
        if (!mtbw_pending(slot) || !mtbw_live(fp = GET_FIGHTER(w->entity))) continue;
        if (w->command.death_reason) {
            /* Original stamina collapse, not an arbitrary incoming hit. Stock modes use
             * original DeadDown (cleanup, falls, stock loss and HP zero exactly once). */
            if (s_mm_set && s_mm.rules_mode == MTB_RULES_STAMINA) {
                /* The original stores accumulated damage, not remaining HP. */
                Player_SetHPByIndex(slot, 0, Player_GetOtherStamina(slot));
                fn_800C8E74(w->entity);
                ftCo_800C8D00(w->entity);
            } else {
                ftCo_800D3BC8(w->entity);
            }
            if (w->command.death_reason == 11 || w->command.death_reason == 12) {
                s_death_valid[slot] = 1;
                s_death_frame[slot] = s_frame;
            }
            continue;
        }
        w->start = fp->cur_pos; w->previous_self_vel = fp->self_vel;
        w->active = 1;
    }
}
int mtbx_wof_motion(HSD_GObj* gobj)
{
    Fighter* fp = GET_FIGHTER(gobj);
    WofPending* w;
    if (fp->player_idx < 0 || fp->player_idx >= MTB_MAX_SLOTS) return 0;
    w = &s_wof[fp->player_idx];
    if (!w->active || w->entity != gobj || !mtbw_live(fp)) return 0;
    if ((w->command.flags & 2u) != 0 && !mtbw_lift_call_ok(gobj, fp)) {
        /* declined: active goes to 0 so mtbw_after_step does not restore a velocity this step never replaced; a second call that declines after the
         * first one displaced the fighter puts the replaced velocity back by hand */
        if (w->applied) fp->self_vel = w->previous_self_vel;
        w->active = 0;
        return 0;
    }
    /* kirby-stuck: flags bit 1, "leave the floor first". A grounded fighter keeps its floor line whatever the displacement says: the
     * ground collision of the steps after puts it back on the floor under it (the bench lifted a fighter 40 u this way and it fell
     * back to the notch it was wedged in). Only an upward displacement asks for it, and only a fighter standing on a floor: the
     * game's own Fall_Enter makes it airborne exactly as when it walks off a ledge (state Fall, no jump spent beyond the ground
     * one). Flag 1 alone (the Wall of Flesh's tongue) behaves as before. */
    if (!w->applied && (w->command.flags & 2u) != 0 && w->command.dy > 0.0F && fp->ground_or_air == GA_Ground) {
        ftCo_Fall_Enter(gobj);
    }
    /* One physical output: replaces this step's displacement, before blast checks and
     * collision publication. It is reapplied in procMap for physics skipped by hitlag.
     * Terraria's Tongue also bypasses terrain collision and overwrites velocity.
     * Nana's GObj shares the slot index but is not w->entity, so she is not moved. */
    fp->cur_pos.x = w->start.x + w->command.dx;
    fp->cur_pos.y = w->start.y + w->command.dy;
    fp->self_vel.x = w->command.dx; fp->self_vel.y = w->command.dy;
    /* kirby-stuck: flags bit 1 also re-seats the collision data at the new place, as mtb_grab.c's place() does for the phantom: Fighter_procMap
     * is skipped, so coll_data kept the old place and the NEXT step's collision swept from there (from inside the notch the fighter was lifted
     * out of) and put the fighter back where it was. */
    if ((w->command.flags & 2u) != 0) {
        Vec3 p = fp->cur_pos;
        fp->coll_data.last_pos = p;
        mpColl_80043670(&fp->coll_data);
        fp->coll_data.cur_pos = p;
        ftCommon_UnlockECB(fp);
    }
    w->applied = 1;
    return 1;
}
static void mtbw_after_step(void)
{
    /* Tongue owns one displacement, not the next frame's momentum. Preserve the
     * pre-command jump/air drift; never reset an unrelated or replaced fighter. */
    for (int slot=0; slot<MTB_MAX_SLOTS; slot++) {
        WofPending* w=&s_wof[slot];
        if(w->active && Player_GetEntity(slot)==w->entity && mtbw_live(GET_FIGHTER(w->entity)))
            GET_FIGHTER(w->entity)->self_vel=w->previous_self_vel;
    }
    memset(s_wof,0,sizeof s_wof);
}

static void mtbw_forget_slot(int slot)
{
    if (slot < 0 || slot >= MTB_MAX_SLOTS) return;
    memset(&s_wof[slot], 0, sizeof s_wof[slot]);
    s_death_valid[slot] = 0;
    s_death_frame[slot] = 0;
    s_life[slot]++;
}

/* 1 while a WOF execution from frame F is still the callback window (engine frame F+1).
 * A rejected respawn must not clear the stamp or bump the life id. */
static int mtbw_block_same_step_respawn(int slot)
{
    if (slot < 0 || slot >= MTB_MAX_SLOTS || !s_death_valid[slot]) return 0;
    return s_frame == s_death_frame[slot] + 1u;
}

static void mtbw_on_match_create(void)
{
    int i;
    memset(s_wof, 0, sizeof s_wof);
    memset(s_death_valid, 0, sizeof s_death_valid);
    memset(s_death_frame, 0, sizeof s_death_frame);
    for (i = 0; i < MTB_MAX_SLOTS; i++) s_life[i] = 1;
}
