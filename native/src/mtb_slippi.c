/* mtb_slippi.c -- agent:slippi-rules (MTB v2.14), MeleeTerraria docs/ENGINE_SLIPPI.md "Implementacion".
 *
 * The spawn-word table below (s_slp_spawn_words) is data from Slippi's
 * External/NeutralSpawn Gecko code (project-slippi/slp-gecko-codes), a Slippi
 * transcription kept under GPL-3.0 per source/docs/LICENSES_INVENTORY.md; the
 * rest of this file is ours.
 *
 * The Slippi $Required rules are build tags (core/slippi_src.py, build.sh step 3f). Most of them are patched copies of
 * game files; this object holds the rest:
 *   - mtb_slippi_rules: a pure read of the MTB_SLP_* bits this DLL was built with (mtb_slippi_mask.h, generated);
 *   - tag slpspawn: External/NeutralSpawn (Gecko C216E510, main.dol 0x8016E510 in fn_8016E2BC's multiplayer loop,
 *     right after Player_80032768 stored the slot's spawn point), transcribed below, and mtb_set_neutral_spawn, the
 *     host's switch. In the DLL the HOST supplies the spawn points (mtb_core.c substitutes Stage_80224E64 by the
 *     slot's x/y), so the code only runs when the host lets the engine place the fighters: mode 1. Without the tag,
 *     mtbx_slp_neutral_spawn is a no-op and the export mtb_set_neutral_spawn is absent.
 * Statics live in the rollback sections like every game-side object (build.sh snap_rename), so mtb_reset restores
 * the mode to 0. Compiled with the game's flags (it calls Player_* / Stage_* / gm_*). */
#define MTB_BUILD 1
#include <string.h>

#include "mtb.h"
#include "mtb_internal.h"
#include "mtb_slippi_mask.h"

#include <melee/gm/gm_1A3F.h>
#include <melee/gm/gmvs.h>
#include <melee/gr/stage.h>
#include <melee/pl/player.h>

_Static_assert(MTB_SLP_ALL == 0x3FFu, "slippi rule bits");
_Static_assert((MTB_SLIPPI_BUILD_MASK & ~MTB_SLP_ALL) == 0, "the generated mask only uses MTB_SLP_* bits");

MTB_API int32_t mtb_slippi_rules(uint32_t* out)
{
    if (out == NULL) {
        return MTB_E_ARG;
    }
    *out = MTB_SLIPPI_BUILD_MASK;
    return MTB_OK;
}

#if MTB_SLIPPI_BUILD_MASK & MTB_SLP_NEUTRAL_SPAWN

static int32_t s_slp_spawn_mode; /* 0 = the slots' own x/y/facing (v2.5); 1 = NeutralSpawn decides */

int mtbi_slp_booted(void); /* mtb_core.c: between mtb_init and mtb_create_fighters */
int mtbx_slp_neutral_spawn(int slot, int stkind);

MTB_API int32_t mtb_set_neutral_spawn(int32_t mode)
{
    int32_t prev = s_slp_spawn_mode;
    if (mode < -1 || mode > 1) {
        return MTB_E_ARG;
    }
    if (mode == -1) {
        return prev;
    }
    if (!mtbi_slp_booted()) {
        return MTB_E_STATE;
    }
    s_slp_spawn_mode = mode;
    return prev;
}

/* The ASM's data block (Gecko C216E510, words +0x300..+0x49B), verbatim: per stage a StKind word, then 4 singles
 * (x, y) and 4 teams (x, y) as big-endian floats; 0xFFFFFFFF ends it. Kept as words so no float is retyped. */
static const uint32_t s_slp_spawn_words[] = {
    0x00000020, /* St_Kind_Last, Final Destination */
    0xC2700000, 0x41200000, 0x42700000, 0x41200000, 0xC1A00000, 0x41200000, 0x41A00000, 0x41200000,
    0xC2700000, 0x41200000, 0xC1A00000, 0x41200000, 0x42700000, 0x41200000, 0x41A00000, 0x41200000,
    0x0000001F, /* St_Kind_Battle, Battlefield */
    0xC21B3333, 0x420CCCCD, 0x421B3333, 0x420CCCCD, 0x00000000, 0x41000000, 0x00000000, 0x4279999A,
    0xC21B3333, 0x420CCCCD, 0xC21B3333, 0x40A00000, 0x421B3333, 0x420CCCCD, 0x421B3333, 0x40A00000,
    0x00000008, /* St_Kind_Story, Yoshi's Story */
    0xC2280000, 0x41D4CCCD, 0x42280000, 0x41E00000, 0x00000000, 0x423B999A, 0x00000000, 0x409CCCCD,
    0xC2280000, 0x41D4CCCD, 0xC2280000, 0x40A00000, 0x42280000, 0x41E00000, 0x42280000, 0x40A00000,
    0x0000001C, /* St_Kind_OldPupupu, Dream Land */
    0xC23A6666, 0x4214CCCD, 0x423D999A, 0x42153333, 0x00000000, 0x40E00000, 0x00000000, 0x426A0000,
    0xC23A6666, 0x4214CCCD, 0xC23A6666, 0x40A00000, 0x423D999A, 0x42153333, 0x423D999A, 0x40A00000,
    0x00000002, /* St_Kind_Izumi, Fountain of Dreams */
    0xC2250000, 0x41A80000, 0x42250000, 0x41D80000, 0x00000000, 0x40A80000, 0x00000000, 0x42400000,
    0xC2250000, 0x41A80000, 0xC2250000, 0x40A00000, 0x42250000, 0x41D80000, 0x42250000, 0x40A00000,
    0x00000003, /* St_Kind_PStadium, Pokemon Stadium */
    0xC2200000, 0x42000000, 0x42200000, 0x42000000, 0x428C0000, 0x40E00000, 0xC28C0000, 0x40E00000,
    0xC2200000, 0x42000000, 0xC2200000, 0x40A00000, 0x42200000, 0x42000000, 0x42200000, 0x40A00000,
    0xFFFFFFFF,
};
static const uint8_t s_slp_doubles_fallback[4] = { 0, 3, 1, 2 }; /* the word 0x00030102 */

static f32 slp_word_f32(uint32_t w)
{
    f32 f;
    memcpy(&f, &w, sizeof f);
    return f;
}

/* The ASM's sub-routine (+0x1C0): place slot at entry `order` of the stage's row, or at spawn point `order`
 * (singles) / s_slp_doubles_fallback[order] (teams) of the stage when the stage has no row; then the facing. */
static void slp_place(int slot, int order, int is_teams, int stkind)
{
    const uint32_t* row = s_slp_spawn_words;
    Vec3 pos;
    while (*row != 0xFFFFFFFFu && (int32_t) *row != stkind) {
        row += 17; /* addi r28, r28, 68 */
    }
    if (*row != 0xFFFFFFFFu) {
        const uint32_t* xy = row + 1 + is_teams * 8 + order * 2; /* +4, +32*teams, +8*order */
        pos.x = slp_word_f32(xy[0]);
        pos.y = slp_word_f32(xy[1]);
        pos.z = 0.0F;
        Player_80032768(slot, &pos);
    } else {
        Stage_80224E64(is_teams == 1 ? s_slp_doubles_fallback[order] : order, &pos);
        Player_80032768(slot, &pos);
    }
    Player_LoadPlayerCoords(slot, &pos);
    /* fcmpo x, rtoc-0x5718 (0.0); bgt -> rtoc-0x5708 (-1.0), else rtoc-0x5734 (+1.0): read in main.dol */
    Player_SetFacingDirection(slot, pos.x > 0.0F ? -1.0F : +1.0F);
}

/* Called by mtbi_create_all for each used slot, right after Player_80032768(slot, the host's point). Returns 1 when
 * NeutralSpawn moved the slot, 0 when it left it (mode 0, a single-player mode, training or targets, a slot >= 5, a
 * teams split it skips, or an order the 4-entry rows cannot hold). */
int mtbx_slp_neutral_spawn(int slot, int stkind)
{
    int order = 0;
    int is_teams;
    int i;
    if (s_slp_spawn_mode != 1) {
        return 0;
    }
    if (gm_IsCurrently1PMode_inline() || slot >= 5) { /* bl 0x8016B41C; cmpwi r28, 5; bge */
        return 0;
    }
    i = (gm_GetCurrentSceneIndex() << 8) | gm_GetCurrentGameMode(); /* lwz 0x80479D30; rlwinm 8,16,31 */
    if (i == 0x21C || i == 0x10F) { /* training in game, target test in game */
        return 0;
    }
    is_teams = gm_8016B168() ? 1 : 0; /* lbz 0x24D0(r31); cmpwi 1 */
    if (!is_teams) {
        for (i = 0; i <= 4; i++) { /* cmpwi LoopCount, 4; ble: slots 0..4 */
            if (Player_GetPlayerSlotType(i) == Gm_PKind_NA) {
                continue;
            }
            if (i == slot) {
                break;
            }
            order++;
        }
    } else {
        uint8_t list[4];
        int team, n = 0, members;
        for (team = 0; team < 3; team++) {
            members = 0;
            for (i = 0; i < 4; i++) {
                if (Player_GetPlayerSlotType(i) != Gm_PKind_NA && Player_GetTeam(i) == team) {
                    members++;
                }
            }
            if (members == 1 || members > 2) {
                return 0; /* 2v1, 1v1v1, 3v1: retail */
            }
        }
        memset(list, 0xFF, sizeof list); /* the ASM's stack list past n is whatever was there: never a slot here */
        for (team = 0; team < 3; team++) {
            for (i = 0; i < 4; i++) {
                if (Player_GetPlayerSlotType(i) != Gm_PKind_NA && Player_GetTeam(i) == team) {
                    list[n++] = (uint8_t) i;
                }
            }
        }
        for (order = 0; order < 4; order++) {
            if (list[order] == slot) {
                break;
            }
        }
    }
    if (order >= 4) {
        /* The ASM would read past the stage's row (the next row's words). Bounded here: the host's point stays.
         * Unreachable with MTB_MAX_SLOTS 4 in singles; in teams only for a slot outside teams 0..2. */
        mtbg_log("[mtb] slpspawn: slot %d order %d out of the table: left where the host put it\n", slot, order);
        return 0;
    }
    slp_place(slot, order, is_teams, stkind);
    return 1;
}

#else

int mtbx_slp_neutral_spawn(int slot, int stkind); /* built without slpspawn: the slots keep their own points */
int mtbx_slp_neutral_spawn(int slot, int stkind)
{
    (void) slot;
    (void) stkind;
    return 0;
}

#endif
