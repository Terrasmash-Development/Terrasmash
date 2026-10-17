// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_stats.c -- match statistics (v2.24), agent:match-end, MeleeTerraria docs/TERRASMASH_MODES.md, "Final de partida como
 * Melee". A PURE read of the counters Melee's own results scene reads (gm_1601.c gm_80166378 -> gmresult.c), kept by the
 * game code the DLL already runs: the falls and the self-destructs (ft_0D31.c ftCo_800D34E0: Player_SetFallsByIndex,
 * Player_IncSelfDestructs), the KO table kos_by_player (Player_UpdateKOsBySlot with dmg.x18c4_source_ply, the last
 * attacker), the frame of the elimination (Player_UpdateMatchFrameCount), and the pl_ stale-move extension's damage numbers
 * the results print (plbonuslib.c: xC6C given, xC60 taken, xC64 peak, xC68 recovered, through the same getters
 * pl_80040B3C / pl_80040B64 / pl_80040BFC / pl_80040BD8). Nothing is written; no new rule. Compiled with the game's flags
 * (build.sh loop), exported by mtb_guard.c through guarded(). */
#include <stdint.h>
#include <string.h>
#include "mtb.h"
#include "mtb_internal.h"
#include <melee/pl/player.h>
#include <melee/pl/plbonuslib.h>
#include <melee/gm/gmvs.h>

int32_t mtbi_read_slot_stats(int32_t slot, MtbSlotStats* o)
{
    MtbSlotStats t;
    int i;
    if (mtbi_lifecycle() != 2) { /* 2 = the fighters exist (mtb_core.c s_state ST_FIGHTER) */
        return MTB_E_STATE;
    }
    if (Player_GetPlayerSlotType(slot) == Gm_PKind_NA) {
        return MTB_E_NO_FIGHTER;
    }
    memset(&t, 0, sizeof t);
    t.size = (uint32_t) sizeof t;
    t.falls = (int32_t) Player_GetFalls(slot);
    t.self_destructs = (int32_t) Player_GetSelfDestructs(slot);
    t.match_frames = (int32_t) Player_GetMatchFrameCount(slot);
    for (i = 0; i < 6; i++) {
        t.kos[i] = (int32_t) Player_GetKOsByPlayerIndex(slot, i);
    }
    t.damage_given = (int32_t) pl_80040B3C(slot);
    t.damage_taken = (int32_t) pl_80040B64(slot);
    t.peak_damage = (int32_t) pl_80040BFC(slot);
    t.damage_recovered = (int32_t) pl_80040BD8(slot);
    t.frame_count = (int32_t) gm_GetFrameCount();
    memcpy(o, &t, sizeof t);
    return MTB_OK;
}
