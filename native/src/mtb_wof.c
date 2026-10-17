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
int32_t mtbi_queue_wof(const MtbWofCommand* c)
{
    HSD_GObj* gobj;
    WofPending* w;
    if (c->size != sizeof *c || c->reserved || (c->flags & ~1u) ||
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
    return MTB_OK;
}
static int mtbw_pending(int slot)
{
    WofPending* w = &s_wof[slot];
    return w->queued && w->life == s_life[slot] && w->command.frame == s_frame &&
        w->command.flags == 1 && Player_GetEntity(slot) == w->entity && mtbw_human(slot);
}
static void mtbw_before_step(void)
{
    int slot;
    for (slot = 0; slot < MTB_MAX_SLOTS; slot++) {
        WofPending* w = &s_wof[slot];
        Fighter* fp;
        w->active = 0;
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
    /* One physical output: replaces this step's displacement, before blast checks and
     * collision publication. It is reapplied in procMap for physics skipped by hitlag.
     * Terraria's Tongue also bypasses terrain collision and overwrites velocity.
     * Nana's GObj shares the slot index but is not w->entity, so she is not moved. */
    fp->cur_pos.x = w->start.x + w->command.dx;
    fp->cur_pos.y = w->start.y + w->command.dy;
    fp->self_vel.x = w->command.dx; fp->self_vel.y = w->command.dy;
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
