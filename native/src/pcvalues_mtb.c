// SPDX-License-Identifier: GPL-3.0-or-later
/* pcvalues_mtb.c -- explicit values for two more port functions that return a value, beyond
 * probe/pcvalues.c. Written by hand, compiled with the game's flags and headers (a signature
 * that does not match the port's does not compile). See core/stub_values.txt for the rest.
 *
 * pc_widescreen_hud_player_x / pc_widescreen_hud_timer_x   src/pc/widescreen.c:95-114
 *     float offset = pc_widescreen_hud_offset(); if (offset <= 0.0f ...) return original_x;
 *   In the stock 4:3 mode the offset is 0, so both return original_x. A typed-zero stub would
 *   return 0.0 (a HUD x of zero). The DLL does not create the HUD (ifall.c), so they are not
 *   expected to run; when they do, they answer like the port.
 */
#include "pc/widescreen.h"

float pc_widescreen_hud_player_x(int player_idx, int total_players, float original_x)
{
    (void) player_idx;
    (void) total_players;
    return original_x;
}

float pc_widescreen_hud_timer_x(float original_x)
{
    return original_x;
}
