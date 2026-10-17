// SPDX-License-Identifier: GPL-3.0-or-later
/* Explicit console answers that return a value. Other hardware stays in
 * stubs.c (typed zero, first-call notice).
 * DVDConvertPathToEntrynum returns -1: this build has no disc index. The
 * port's file cache serves the data. -1 makes a missing file fail in
 * lbFileGetSize instead of looking like a full heap.
 */
#include <dolphin/dvd.h>

s32 DVDConvertPathToEntrynum(const char* pathPtr)
{
    (void) pathPtr;
    return -1;
}
