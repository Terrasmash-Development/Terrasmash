// SPDX-License-Identifier: GPL-3.0-or-later
/* Explicit return values for port functions the fighter calls. Hand-written.
 * Stock Melee, no netplay, no recording, no UCF, 4:3. Same flags and headers
 * as the game, so a wrong signature does not compile.
 * pc_net_deterministic: net.c active || record || synctest, all false here.
 * pc_is_ucf_enabled: false unless that function is true.
 * pc_widescreen_cobj_scale: 1.0F (4:3). Returns a float.
 */
#include "pc/net.h"
#include "pc/pc.h"
#include "pc/widescreen.h"
#include <dolphin/ar.h>

#include <stddef.h>

bool pc_net_deterministic(void)
{
    return false;
}

bool pc_is_ucf_enabled(void)
{
    if (pc_net_deterministic()) {
        return true;
    }
    return false;
}

float pc_widescreen_cobj_scale(struct HSD_CObj* cobj)
{
    (void) cobj;
    return 1.0F;
}

/* aurora_aram_base is defined in mtb_guard.c. */

/* pc_net_audio_record (net.c): returns its argument. A zero stub would drop it. */
int32_t pc_net_audio_record(int32_t v)
{
    return v;
}
