// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_details.c -- agent:engine-details (MTB v2.23), MeleeTerraria docs/ENGINE_RESIDUALS_3.md, "Detalles del motor antes de
 * la integracion 2".
 *
 * 1. THE DELAY LINES OF THE SOUND CHANNEL'S AUX EFFECTS. src/pc/audio.c (compiled unchanged by mtb_audio_ax.c) takes the
 *    delay lines of AXFX reverb/delay from the host heap (calloc), "not AXFXAllocFunction: the game's AXFX heap is a
 *    fixed ~GameCube-sized scratch block and these lines are far larger than it". Their pointers live in the rollback
 *    image (audio.c s_revstd_work[], axdriver.c AXDriver_804C61E0[].left/right), so
 *      - every mtb_reset (which restores the image to the first mtb_init's) forgot the lines without freeing them: Melee's
 *        boot sets REVERB_STD on aux A and DELAY (260/310 ms) on aux B (lbaudio_ax.c:2523-2534), 54,920 + 72,960 =
 *        127,880 B leaked per re-creation with the sound channel on (docs/INTEGRATION_WAVE1.md 2.4: +114..129 KB);
 *      - the image held process heap addresses (docs/ENGINE_STATE_HASH.md 3.4), and a rollback restore rewound the
 *        effect's parameters and positions but not the samples in the lines.
 *    mtb_audio_ax.c renames audio.c's calloc/free to the two functions below: a first-fit allocator over one static
 *    block. The block and its headers are rollback state, in the section .mlb$N (build.sh), which sorts after every
 *    .mlb$M input section and before the end marker .mlb$Z: inside the restored range, and no static of the game moves.
 *    So the lines are restored with the rest of the sound state, mtb_reset gives the block back (it is part of the
 *    image), their addresses are the DLL's (fixed image base) in every process, and nothing is ever taken from the heap.
 *    Deterministic: the same calls hand out the same offsets. A request the block cannot hold is refused (NULL), which
 *    audio.c already handles (the effect stays off: "all lines or none"); Melee's own effects take 125 KB of the 192.
 * 2. mtb_details_fixes: which of these fixes the DLL was built with (a pure read).
 * Compiled like osalloc.c (host flags, -fno-common), .bss renamed to .mlb$N by build.sh. */
#include <stddef.h>
#include <stdint.h>
#include <string.h>

#define MTB_BUILD 1
#include "mtb_internal.h"
#include "mtb_audio_internal.h"

#ifndef MTB_DETAILS_FIXES_BUILT
#define MTB_DETAILS_FIXES_BUILT 0u
#endif

#define POOL_BYTES MTBX_POOL_BYTES
#define HDR 16u /* block header; payloads are 16-byte aligned */

typedef struct PoolHdr {
    uint32_t size; /* payload bytes (a multiple of 16) */
    uint32_t used; /* 1 handed out, 0 free */
    uint32_t magic;
    uint32_t pad;
} PoolHdr;
_Static_assert(sizeof(PoolHdr) == HDR, "pool header");
#define POOL_MAGIC 0x4C4F4F50u /* "POOL" */

/* Global (not static) so build.sh can check with nm that it lies inside the restored range. */
struct MtbxAudioPool {
    uint32_t inited;
    uint32_t used;    /* payload bytes handed out now */
    uint32_t high;    /* the most ever handed out at once */
    uint32_t refused; /* requests that did not fit (the effect stays off) */
    uint32_t allocs, frees, bad_frees, pad;
    unsigned char mem[POOL_BYTES] __attribute__((aligned(16)));
} mtbx_audio_pool;
#define P mtbx_audio_pool

static PoolHdr* at(uint32_t off)
{
    return (PoolHdr*) (void*) (P.mem + off);
}

static void pool_init(void)
{
    PoolHdr* h = at(0);
    memset(P.mem, 0, HDR);
    h->size = POOL_BYTES - HDR;
    h->used = 0;
    h->magic = POOL_MAGIC;
    P.inited = 1;
}

void* mtbx_pool_calloc(size_t n, size_t size)
{
    uint64_t want = (uint64_t) n * (uint64_t) size;
    uint32_t need, off;
    if (!P.inited) {
        pool_init();
    }
    if (n != 0 && want / n != size) {
        P.refused++;
        return NULL;
    }
    if (want == 0) {
        want = 1;
    }
    if (want > POOL_BYTES - HDR) {
        P.refused++;
        return NULL;
    }
    need = (uint32_t) ((want + 15u) & ~(uint64_t) 15u);
    for (off = 0; off < POOL_BYTES; off += HDR + at(off)->size) {
        PoolHdr* h = at(off);
        if (h->used || h->size < need) {
            continue;
        }
        if (h->size - need >= HDR + 16u) { /* split: the rest becomes a free block */
            PoolHdr* r = at(off + HDR + need);
            r->size = h->size - need - HDR;
            r->used = 0;
            r->magic = POOL_MAGIC;
            r->pad = 0;
            h->size = need;
        }
        h->used = 1;
        memset(P.mem + off + HDR, 0, h->size);
        P.used += h->size;
        if (P.used > P.high) {
            P.high = P.used;
        }
        P.allocs++;
        return P.mem + off + HDR;
    }
    P.refused++;
    return NULL;
}

void mtbx_pool_free(void* p)
{
    uint32_t off, prev = UINT32_MAX;
    unsigned char* b = (unsigned char*) p;
    if (p == NULL) {
        return;
    }
    if (!P.inited || b < P.mem + HDR || b >= P.mem + POOL_BYTES) {
        P.bad_frees++; /* not from this pool: never touched (audio.c only frees what it took through calloc) */
        return;
    }
    for (off = 0; off < POOL_BYTES; off += HDR + at(off)->size) {
        PoolHdr* h = at(off);
        if (P.mem + off + HDR == b) {
            if (!h->used) {
                P.bad_frees++; /* a double free: ignored */
                return;
            }
            h->used = 0;
            P.used -= h->size;
            P.frees++;
            /* merge with the next block, then with the previous one */
            if (off + HDR + h->size < POOL_BYTES && !at(off + HDR + h->size)->used) {
                PoolHdr* n = at(off + HDR + h->size);
                h->size += HDR + n->size;
                memset(n, 0, HDR);
            }
            if (prev != UINT32_MAX && !at(prev)->used) {
                at(prev)->size += HDR + h->size;
                memset(h, 0, HDR);
            }
            return;
        }
        prev = off;
    }
    P.bad_frees++;
}

uint32_t mtbx_pool_stats(uint32_t* used, uint32_t* high, uint32_t* refused)
{
    if (used != NULL) {
        *used = P.used;
    }
    if (high != NULL) {
        *high = P.high;
    }
    if (refused != NULL) {
        *refused = P.refused;
    }
    return P.allocs - P.frees;
}

/* 3. ARAM (aurora_aram_base, mtb_guard.c): 16 MiB at a fixed address of the DLL instead of the heap (audio.c keeps the
 * pointer in the rollback image). Uninitialized ("b") section of its own, emitted here because this object is linked after
 * every .mlb input section: the linker places .mtbaram after .mlb, so no static of the game moves (build.sh checks it is
 * outside the restored ranges). Demand-zero pages: nothing is committed until the sound channel writes to it. */
__asm__(".section .mtbaram,\"bw\"\n"
        ".balign 64\n"
        ".globl mtbg_aram\n"
        "mtbg_aram:\n"
        ".space 16777216\n"
        ".text\n");

MTB_API int32_t mtb_details_fixes(uint32_t* out)
{
    if (out == NULL) {
        return MTB_E_ARG;
    }
    *out = MTB_DETAILS_FIXES_BUILT;
    return MTB_OK;
}
