// SPDX-License-Identifier: GPL-3.0-or-later
/* Console-layer data. Not a disc dump: GXNtsc480IntDf and GXNtsc480Int are
 * the Aurora SDK modes (extern/aurora/lib/dolphin/gx/GXFrameBuffer.cpp:133-162,
 * MIT). aurora_draw_tag is writable storage for gobj.c. Compiled with the
 * game's flags and headers.
 */
#include <dolphin/gx.h>
#include <dolphin/vi.h>

/* gmmain.c:161/165 e initialize.c:42 */
GXRenderModeObj GXNtsc480IntDf = {
    VI_TVMODE_NTSC_INT, 640, 480, 480, 40, 0, 640, 480, VI_XFBMODE_DF, 0, 0,
    { 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6 },
    { 8, 8, 10, 12, 10, 8, 8 },
};

/* gmmain_lib.c:1203/1215 */
GXRenderModeObj GXNtsc480Int = {
    VI_TVMODE_NTSC_INT, 640, 480, 480, 40, 0, 640, 480, VI_XFBMODE_DF, 0, 0,
    { 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6 },
    { 0, 0, 21, 22, 21, 0, 0 },
};

/* gobj.c:1 'extern unsigned int aurora_draw_tag': memoria escribible. */
unsigned int aurora_draw_tag;
