// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_nana.c -- MTB v2.8 (agent:w1-nana; mtb.h block "nana (v2.8)"; MeleeTerraria docs/FIGHTERS_3D.md 5.4 and
 * "Nana: implementación"): a player slot's sub-fighter, the Ice Climbers' Nana.
 *
 * A slot holds up to two fighter entities (pl/player.c): Player_GetEntityAtIndex(slot, i) =
 * player_entity[transformed[i]]. Entity 0 is Player_GetEntity(slot), the fighter every slot call reads. Entity 1 is
 * Nana in an Ice Climbers slot, but in a Zelda or Sheik slot it is the inactive form (asleep, kind 7 / 19), and that
 * fighter has is_sub_fighter == 1 too (measured, docs/FIGHTERS_3D.md 5.4). The rule is therefore the fighter KIND,
 * never is_sub_fighter alone.
 *
 * The pose itself is the pure read of mtb_core.c (pp_read_pose with src MTB_POSE_SRC_SUB): the same replay, the same
 * private block, built from Nana's own JObj tree, fp->parts and FtPartsVis. Every read starts its private visibility
 * copies from scratch (s_pp.nvd = s_pp.nvc = 0), so a Popo read and a Nana read in the same frame share nothing.
 *
 * This file holds no state: nothing here is in the rollback sections, and nothing writes game memory. */
#include <Runtime/platform.h>

#include <melee/ft/forward.h>
#include <melee/ft/inlines.h>
#include <melee/ft/types.h>
#include <melee/pl/player.h>
#include <sysdolphin/baselib/gobj.h>

#define MTB_BUILD 1
#include "mtb_internal.h"

_Static_assert(MTB_FTKIND_NANA == Ft_Kind_Nana, "MTB_FTKIND_NANA is the decomp's Ft_Kind_Nana");

/* The slot's partner: entity 1 when it is Nana (fp->kind == Ft_Kind_Nana), else NULL. The caller has checked the slot
 * range and that the slot is in use (Player_CheckSlot asserts on a bad slot). Reads only. */
void* mtbn_partner(int32_t slot)
{
    HSD_GObj* g = Player_GetEntityAtIndex(slot, 1);
    Fighter* fp;
    if (g == NULL || g == Player_GetEntityAtIndex(slot, 0)) {
        return NULL;
    }
    fp = GET_FIGHTER(g);
    if (fp == NULL || fp->kind != Ft_Kind_Nana) {
        return NULL; /* the inactive Zelda / Sheik, or anything that is not Nana */
    }
    return g;
}

/* The game side of mtb_read_state_sub (the guard has checked sub and out). */
int32_t mtbi_read_state_sub(int32_t slot, int32_t sub, MtbFighterState* out)
{
    if (sub == MTB_SUB_MAIN) {
        return mtbi_read_slot(slot, out);
    }
    if (sub != MTB_SUB_PARTNER) {
        return MTB_E_ARG;
    }
    return mtbi_read_slot_entity(slot, MTB_SUB_PARTNER, out);
}
