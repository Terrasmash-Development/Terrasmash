// SPDX-License-Identifier: GPL-3.0-or-later
/* osalloc.c -- the console allocator of melee_core.dll. Written by hand.
 *
 * The bump allocator of the probes (probe/osalloc.c, probe-win/osalloc.c): 32-byte
 * alignment, memory handed out zeroed, the signatures of dolphin/os/OSAlloc.h, and
 * OSCheckHeap returning the free bytes (PROBE_LOG.md row 18).
 *
 * WHERE THE ARENA IS. The persistent guard (mtb_guard.c) reserves it once per process, at
 * 0x80000000 or above and below 4 GB (PROBE_LOG.md row 12: ftData_80085E50 treats any address
 * below 0x80000000 as ARAM), 96 MB like the port's MEM1. This file only hands it out, so its
 * statics (the bump pointer, OSBaseAddress) live in the rollback sections and mtb_reset puts
 * them back to zero: the next allocation starts again at the base, as in a fresh process.
 *
 * OSBaseAddress is a DATUM (extern uintptr_t, src/pc/disc.h) = the arena base, as in aurora
 * (OSMemory.cpp: OSBaseAddress = MEM1Start).
 *
 * v2:
 * - EXHAUSTION is remembered (s_exhausted). HSD_MemAlloc panics on NULL (memory.c:23); the
 *   guard sees the flag and returns MTB_E_ARENA instead of MTB_E_PANIC.
 * - RECORD / REPLAY. mpLibLoad allocates three tables of FIXED size on every call
 *   (groundCollVtx/Line/Joint, mplib.c:79-81 counts), which v1 leaked on each collision
 *   reload (~92 KB). mtb_core.c records the blocks of the first mpLibLoad and replays them on
 *   later ones: the same block comes back (zeroed, as a fresh allocation would be) when the
 *   size matches. A size that does not match gets fresh memory, replaces the record and is
 *   counted (mtbo_replay_end).
 */
#include <stdint.h>
#include <stdio.h>
#include <string.h>

#include "mtb_internal.h"

#define ALIGN 32u
/* v2.7 (agent:w1-collision): mpLibLoad allocates its 3 tables, then one island block per floor chain and per
 * ceiling chain (mpisland.c 85 and 150; mpIsland_8005A6F8 frees none). With room for 3 + MTB_MAX_LINES blocks the
 * replay hands back the islands too, and only a collision with more chains than any before takes new memory. */
#define REC_MAX (8 + MTB_MAX_LINES)

static unsigned char* s_arena;
static unsigned char* s_arena_end;
static unsigned char* s_bump;
static unsigned char* s_arena_lo;
static int s_exhausted;

static int s_mode; /* 0 normal, 1 record, 2 replay */
static unsigned char* s_rec_ptr[REC_MAX];
static size_t s_rec_size[REC_MAX];
static int s_rec_n;
static int s_replay_i;
static uint32_t s_replay_miss;

/* Allocation ownership stays in the rollback image. Reuse is opt-in for hand-over/recovery;
 * ordinary matches retain their original allocation order. Collision replay owns its blocks. */
#define BLOCK_MAX 65536
static struct { unsigned char* ptr; size_t size; int free; } s_blocks[BLOCK_MAX];
static int s_blocks_n, s_recycle;
void mtbo_recycle_enable(void) { s_recycle = 1; s_exhausted = 0; }

uintptr_t OSBaseAddress;

static int arena_init(void)
{
    if (s_arena != NULL) {
        return 1;
    }
    s_arena = mtbg_arena_base();
    if (s_arena == NULL) {
        return 0;
    }
    s_arena_end = s_arena + mtbg_arena_size();
    s_bump = s_arena;
    s_arena_lo = s_arena;
    OSBaseAddress = (uintptr_t) s_arena;
    mtbg_log("[mtb] arena: %p .. %p (%u MB), OSBaseAddress = %#llx\n", (void*) s_arena,
             (void*) s_arena_end, (unsigned) (mtbg_arena_size() >> 20),
             (unsigned long long) OSBaseAddress);
    return 1;
}

void* OSGetArenaLo(void) { arena_init(); return s_arena_lo; }
void* OSGetArenaHi(void) { arena_init(); return s_arena_end; }
void OSSetArenaLo(void* p) { s_arena_lo = (unsigned char*) p; }
void OSSetArenaHi(void* p) { s_arena_end = (unsigned char*) p; }

void* OSInitAlloc(void* start, void* end, int maxHeaps)
{
    (void) end;
    (void) maxHeaps;
    arena_init();
    return start;
}

/* One heap: the game asks for several, all come from the same arena. */
int OSCreateHeap(void* start, void* end) { (void) start; (void) end; return 0; }
void OSDestroyHeap(int heap) { (void) heap; }
void OSAddToHeap(int heap, void* start, void* end) { (void) heap; (void) start; (void) end; }
int OSSetCurrentHeap(int heap) { (void) heap; return 0; }

long OSCheckHeap(int heap)
{
    (void) heap;
    if (!arena_init()) {
        return 0;
    }
    return (long) (s_arena_end - s_bump);
}

static unsigned char* bump(size_t need)
{
    unsigned char* out;
    if ((size_t) (s_arena_end - s_bump) < need) {
        s_exhausted = 1;
        fprintf(stderr, "[mtb] arena exhausted: asked %llu B, %lld left\n",
                (unsigned long long) need, (long long) (s_arena_end - s_bump));
        return NULL;
    }
    out = s_bump;
    s_bump += need;
    return out;
}

/* unsigned long is 32 bits on Windows x64 (LLP64); a GameCube request never exceeds that. */
void* OSAllocFromHeap(int heap, unsigned long size)
{
    unsigned char* out;
    size_t need;
    (void) heap;

    if (size == 0 || !arena_init()) {
        return NULL;
    }
    need = ((size_t) size + (ALIGN - 1)) & ~(size_t) (ALIGN - 1);
    if (s_mode == 0 && s_recycle) {
        int i;
        for (i = 0; i < s_blocks_n; i++) {
            if (s_blocks[i].free && s_blocks[i].size == need) {
                s_blocks[i].free = 0;
                memset(s_blocks[i].ptr, 0, need);
                return s_blocks[i].ptr;
            }
        }
    }
    if (s_mode == 2) {
        if (s_replay_i < s_rec_n && s_rec_size[s_replay_i] == need) {
            out = s_rec_ptr[s_replay_i++];
            memset(out, 0, need);
            return out;
        }
        s_replay_miss++;
        out = bump(need);
        if (out != NULL && s_replay_i < REC_MAX) {
            s_rec_ptr[s_replay_i] = out;
            s_rec_size[s_replay_i] = need;
            s_replay_i++;
            if (s_rec_n < s_replay_i) {
                s_rec_n = s_replay_i;
            }
        }
    } else {
        out = bump(need);
        if (out != NULL && s_mode == 1 && s_rec_n < REC_MAX) {
            s_rec_ptr[s_rec_n] = out;
            s_rec_size[s_rec_n] = need;
            s_rec_n++;
        }
    }
    if (out == NULL) {
        return NULL;
    }
    if (s_mode == 0 && s_blocks_n < BLOCK_MAX) {
        s_blocks[s_blocks_n].ptr = out;
        s_blocks[s_blocks_n].size = need;
        s_blocks_n++;
    }
    memset(out, 0, need);
    return out;
}

void OSFreeToHeap(int heap, void* ptr)
{
    int lo = 0, hi = s_blocks_n;
    (void) heap;
    /* Fresh blocks are recorded in increasing arena address order. */
    while (lo < hi) {
        int mid = lo + (hi - lo) / 2;
        if (s_blocks[mid].ptr < (unsigned char*) ptr) lo = mid + 1;
        else hi = mid;
    }
    if (lo < s_blocks_n && s_blocks[lo].ptr == ptr) s_blocks[lo].free = 1;
}

void* OSAllocFixed(void* rstart, void* rend) { (void) rend; return rstart; }

uint32_t mtbo_arena_used(void)
{
    return s_arena != NULL ? (uint32_t) (s_bump - s_arena) : 0;
}

uint32_t mtbo_arena_free(void)
{
    if (!arena_init()) {
        return 0;
    }
    return (uint32_t) (s_arena_end - s_bump);
}

int mtbo_arena_exhausted(void) { return s_exhausted; }

void mtbo_record_begin(void)
{
    s_mode = 1;
    s_rec_n = 0;
}

void mtbo_record_end(void) { s_mode = 0; }

void mtbo_replay_begin(void)
{
    s_mode = 2;
    s_replay_i = 0;
    s_replay_miss = 0;
}

uint32_t mtbo_replay_end(void)
{
    s_mode = 0;
    return s_replay_miss;
}

/* __OSCurrHeap is a DATUM (extern volatile OSHeapHandle, dolphin/os/OSAlloc.h). One heap: 0. */
volatile int __OSCurrHeap = 0;
