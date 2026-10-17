// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_fire.c -- agent:engine-fire-bugs (MTB v2.12), MeleeTerraria docs/ENGINE_FIRE_BUGS.md.
 *
 * The fixes themselves are patched copies of game files (core/fire_src.py, build.sh step 3e): this object only
 * exports which of them the DLL was built with, so a host can tell (a pure read; no state, nothing in the rollback). */
#define MTB_BUILD 1
#include "mtb.h"

_Static_assert(MTB_FIRE_FIXES_ALL == (MTB_FIRE_FIX_THUNDER_ENTER | MTB_FIRE_FIX_STAR_KO | MTB_FIRE_FIX_VTX_CACHE |
                                      MTB_FIRE_FIX_KIRBY_HAT),
               "fire fix bits");

MTB_API int32_t mtb_fire_fixes(uint32_t* out)
{
    if (out == NULL) {
        return MTB_E_ARG;
    }
    *out = MTB_FIRE_FIXES_ALL; /* this object is only linked when build.sh applied every fix (MTB_FIRE_FIX=1) */
    return MTB_OK;
}
