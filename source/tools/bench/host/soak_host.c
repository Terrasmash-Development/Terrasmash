// SPDX-License-Identifier: GPL-3.0-or-later
/* soak_host.c -- the random-match ("fire test") host for melee_core.dll (MTB v2 API; written from mtb.h only).
 *
 * Built for Windows with mingw (run_soak.sh does it). One match per process:
 *
 *   soak_host dll=D files=F coll=C pts=P out=PREFIX steps=N seed=S chars=a,b[,c[,d]]
 *             [perturb=0|1] [rb=N] [stocks=0|N|-1] [scan=N] [ds=A de=A bs=A be=A]
 *
 *   chars     Slippi external character ids (0 Falcon 1 DK 2 Fox 3 G&W 4 Kirby 5 Bowser 6 Link 7 Luigi 8 Mario 9 Marth
 *             10 Mewtwo 11 Ness 12 Peach 13 Pikachu 14 ICs 15 Jigglypuff 16 Samus 17 Yoshi 18 Zelda 19 Sheik 20 Falco
 *             21 YLink 22 Doc 23 Roy 24 Pichu 25 Ganon), one per slot, 2 to 4 slots.
 *   perturb   0 = plain calls. 1 = before EVERY step: 64 KB of the stack below the call filled with junk, xmm0-xmm15, rax,
 *             r10, r11 loaded with junk (incl. NaN/Inf/denormals/0) through an asm trampoline, and ~1-3 MB of random
 *             process-heap allocations made before mtb_init (another heap layout). A DLL that reads uninitialised stack,
 *             a caller-saved register or heap garbage then stops being deterministic.
 *   rb        0 = none; N = a rollback check every ~N steps: snapshot S0 (the DLL's rollback statics [ds,de) + [bs,be) and the
 *             arena [base, arena_used)); pass A = K real steps (pads recorded); image IA; restore S0; pass B = K MISPREDICTED
 *             steps (other pads); restore S0 (arena tail past the snapshot NOT cleaned, as a minimal memcpy rollback would
 *             leave it); pass C = the K recorded pads again with other junk; image IC; IA == IC and the K per-step hashes
 *             must be equal. The match goes on from C.
 *   stocks    0 = time match (no mtb_set_match); N > 0 = stock match with N stocks; -1 = stamina, 150 HP.
 *   scan      0 = none; N = every N steps (and after creation) scan the rollback statics and the arena for 8-byte values
 *             that point into committed process memory that is neither this DLL's image nor the arena (informational).
 *   ds de bs be   absolute addresses (hex, image-base relative to the DLL's preferred base) of __melee_data_start/_end and
 *             __melee_bss_start/_end, from `bench_tool.py pe-info`; without them the rollback check is skipped.
 *
 * Outputs PREFIX.sh (u64 FNV-1a per step over every slot's MtbFighterState, every MtbItemState, the seed and, when the DLL
 * has it, every slot's MtbSlotMatch) and PREFIX.log (crashes, non-finite values, rollback results, scans, coverage, DONE).
 * Exit code: 0 ok, 2 the engine faulted, 3 setup problem.
 */
#include <windows.h>
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "mtb.h"

/* ---------- DLL ---------- */
static HMODULE dll;
static uintptr_t dll_lo, dll_hi, dll_pref_base;
static int32_t (*Hs)(uint32_t), (*Init)(const char*), (*Coll)(const float*, int32_t, const int32_t*, int32_t);
static int32_t (*Pts)(const MtbStagePoint*, int32_t), (*Slot)(int32_t, int32_t, float, float, float), (*Create)(void);
static int32_t (*Step)(const MtbPad*, int32_t), (*Read)(int32_t, MtbFighterState*), (*SetSeed)(uint32_t);
static int32_t (*GetSeed)(int32_t, uint32_t*), (*Verbose)(int32_t), (*Err)(char*, int32_t), (*Items)(MtbItemState*, int32_t);
static int32_t (*SetMatch)(const MtbMatch*), (*ReadMatch)(int32_t, MtbSlotMatch*), (*FireFixes)(uint32_t*), (*Abi)(MtbAbiV2*);
static FILE* LOG;
#define L(...) do { fprintf(LOG, __VA_ARGS__); fflush(LOG); } while (0)
/* setup failures go to the log too: soak_job.sh deletes the .out of matches whose passes look equal */
#define SETUP_FAIL(...) do { printf("SETUP " __VA_ARGS__); if (LOG) { fprintf(LOG, "SETUP " __VA_ARGS__); fflush(LOG); } exit(3); } while (0)
static void* need(const char* n) { void* p = (void*) GetProcAddress(dll, n); if (!p) SETUP_FAIL("no export %s\n", n); return p; }

static long cur_step; /* for the crash filter */
static LONG WINAPI on_unhandled(EXCEPTION_POINTERS* e)
{
    uintptr_t a = (uintptr_t) e->ExceptionRecord->ExceptionAddress;
    if (LOG) {
        fprintf(LOG, "UNHANDLED exception %#lx at %p (%s, dll rva %#llx) near step %ld\n", (unsigned long) e->ExceptionRecord->ExceptionCode, (void*) a,
                a >= dll_lo && a < dll_hi ? "inside the DLL" : "outside the DLL", (unsigned long long) (a - dll_lo), cur_step);
        fflush(LOG);
    }
    return EXCEPTION_EXECUTE_HANDLER;
}

/* ---------- my RNG (xorshift64*) ---------- */
static uint64_t xs(uint64_t* s) { uint64_t x = *s; x ^= x >> 12; x ^= x << 25; x ^= x >> 27; *s = x; return x * 0x2545F4914F6CDD1DULL; }
static float frand(uint64_t* s) { return (float) ((xs(s) >> 40) & 0xFFFFFF) / 16777216.0f; }      /* [0,1) */
static int irand(uint64_t* s, int n) { return (int) ((xs(s) >> 33) % (uint64_t) n); }

/* ---------- perturbation ---------- */
extern int32_t soak_call_dirty(void* fn, const MtbPad* pads, int32_t n, const uint64_t* junk);
__asm__(
    ".text\n.globl soak_call_dirty\nsoak_call_dirty:\n"
    "  push %rbp\n  mov %rsp, %rbp\n  sub $0xC0, %rsp\n"
    "  movdqu %xmm6, 0x20(%rsp)\n  movdqu %xmm7, 0x30(%rsp)\n  movdqu %xmm8, 0x40(%rsp)\n  movdqu %xmm9, 0x50(%rsp)\n"
    "  movdqu %xmm10, 0x60(%rsp)\n  movdqu %xmm11, 0x70(%rsp)\n  movdqu %xmm12, 0x80(%rsp)\n  movdqu %xmm13, 0x90(%rsp)\n"
    "  movdqu %xmm14, 0xA0(%rsp)\n  movdqu %xmm15, 0xB0(%rsp)\n"
    "  mov %rcx, %rax\n"
    "  movdqu 0x00(%r9), %xmm0\n  movdqu 0x10(%r9), %xmm1\n  movdqu 0x20(%r9), %xmm2\n  movdqu 0x30(%r9), %xmm3\n"
    "  movdqu 0x40(%r9), %xmm4\n  movdqu 0x50(%r9), %xmm5\n  movdqu 0x60(%r9), %xmm6\n  movdqu 0x70(%r9), %xmm7\n"
    "  movdqu 0x80(%r9), %xmm8\n  movdqu 0x90(%r9), %xmm9\n  movdqu 0xA0(%r9), %xmm10\n  movdqu 0xB0(%r9), %xmm11\n"
    "  movdqu 0xC0(%r9), %xmm12\n  movdqu 0xD0(%r9), %xmm13\n  movdqu 0xE0(%r9), %xmm14\n  movdqu 0xF0(%r9), %xmm15\n"
    "  mov 0x100(%r9), %r10\n  mov 0x108(%r9), %r11\n"
    "  mov %rdx, %rcx\n  mov %r8d, %edx\n  mov 0x110(%r9), %r8\n  mov 0x118(%r9), %r9\n"
    "  call *%rax\n"
    "  movdqu 0x20(%rsp), %xmm6\n  movdqu 0x30(%rsp), %xmm7\n  movdqu 0x40(%rsp), %xmm8\n  movdqu 0x50(%rsp), %xmm9\n"
    "  movdqu 0x60(%rsp), %xmm10\n  movdqu 0x70(%rsp), %xmm11\n  movdqu 0x80(%rsp), %xmm12\n  movdqu 0x90(%rsp), %xmm13\n"
    "  movdqu 0xA0(%rsp), %xmm14\n  movdqu 0xB0(%rsp), %xmm15\n"
    "  mov %rbp, %rsp\n  pop %rbp\n  ret\n");

static uint64_t prng = 0x9E3779B97F4A7C15ULL; /* perturbation stream: independent of the pads */
static uint64_t junk[36];
static uint64_t junkword(void)
{
    static const uint64_t special[] = {0, 0x7FC000007FC00000ULL, 0x7F8000007F800000ULL, 0xFF800000FF800000ULL, 0x0000000100000001ULL,
                                       0x8000000080000000ULL, 0x3F8000003F800000ULL, 0xFFFFFFFFFFFFFFFFULL, 0x7FF8000000000000ULL,
                                       0x0000000000000001ULL, 0x4234000042340000ULL};
    if (irand(&prng, 3) == 0) return special[irand(&prng, (int) (sizeof special / sizeof special[0]))];
    return xs(&prng);
}
__attribute__((noinline)) static void dirty_stack(void)
{
    volatile uint64_t buf[8192]; /* 64 KB */
    uint64_t a = junkword(), b = xs(&prng);
    for (int i = 0; i < 8192; i++) { buf[i] = a; a = a * 6364136223846793005ULL + b; if ((i & 255) == 0) a = junkword(); }
    __asm__ volatile("" ::"r"(buf) : "memory");
}
static int PERTURB;
static int32_t do_step(const MtbPad* pads, int n)
{
    if (!PERTURB) return Step(pads, n);
    for (int i = 0; i < 36; i++) junk[i] = junkword();
    dirty_stack();
    return soak_call_dirty((void*) Step, pads, n, junk);
}

/* ---------- world ---------- */
static float hexf(const char* s) { uint32_t u = (uint32_t) strtoul(s, NULL, 16); float f; memcpy(&f, &u, 4); return f; }
static float vtx[2 * MTB_MAX_VERTS]; static int32_t lines_[MTB_LINE_INTS * MTB_MAX_LINES]; static int nv, nl;
static MtbStagePoint pts[300]; static int npts;
static void load_world(const char* coll, const char* ptsf)
{
    char a[40], b[40], c[40]; int id;
    FILE* f = fopen(coll, "r");
    if (!f || fscanf(f, "%d %d", &nv, &nl) != 2) { printf("SETUP coll\n"); exit(3); }
    for (int i = 0; i < nv; i++) { if (fscanf(f, "%39s %39s", a, b) != 2) exit(3); vtx[2 * i] = hexf(a); vtx[2 * i + 1] = hexf(b); }
    for (int i = 0; i < nl * MTB_LINE_INTS; i++) if (fscanf(f, "%d", &lines_[i]) != 1) exit(3);
    fclose(f);
    f = fopen(ptsf, "r");
    if (!f) { printf("SETUP pts\n"); exit(3); }
    while (npts < 300 && fscanf(f, "%d %39s %39s %39s", &id, a, b, c) == 4) { pts[npts].id = id; pts[npts].x = hexf(a); pts[npts].y = hexf(b); pts[npts].z = hexf(c); npts++; }
    fclose(f);
}

/* ---------- rollback ranges ---------- */
static unsigned char *DS, *BS, *AR; static size_t DL, BL;
#define ARENA_MAX (96u * 1024u * 1024u)
static void find_arena(void)
{
    MEMORY_BASIC_INFORMATION mi;
    for (uintptr_t p = 0x80000000u; p < 0x100000000ull;) {
        if (VirtualQuery((void*) p, &mi, sizeof mi) != sizeof mi) break;
        if (mi.State != MEM_FREE) { AR = (unsigned char*) mi.AllocationBase; return; }
        p = (uintptr_t) mi.BaseAddress + mi.RegionSize;
    }
}

/* ---------- state hash ---------- */
static int NS; static int CK[4];
static MtbFighterState st[4]; static MtbItemState items[512]; static int nitems; static uint32_t seed_now;
static MtbSlotMatch sm[4]; static int have_sm;
static long nanfields, nanfield_steps;
static uint64_t fnv(uint64_t h, const void* p, size_t n) { const unsigned char* b = p; for (size_t i = 0; i < n; i++) { h ^= b[i]; h *= 0x100000001B3ULL; } return h; }
static int bad_float(float f) { return !isfinite(f); }
static int state_nonfinite(const MtbFighterState* s)
{
    return bad_float(s->action_frame) + bad_float(s->facing) + bad_float(s->pos_x) + bad_float(s->pos_y) + bad_float(s->self_vel_x) +
           bad_float(s->self_vel_y) + bad_float(s->kb_vel_x) + bad_float(s->kb_vel_y) + bad_float(s->ground_vel) + bad_float(s->percent) +
           bad_float(s->hitlag_frames) + bad_float(s->shield_health);
}
static int item_nonfinite(const MtbItemState* s)
{
    return bad_float(s->anim_frame) + bad_float(s->pos_x) + bad_float(s->pos_y) + bad_float(s->vel_x) + bad_float(s->vel_y) + bad_float(s->facing) +
           bad_float(s->scale) + bad_float(s->life_timer);
}
static uint64_t read_all(void)
{
    uint64_t h = 0xCBF29CE484222325ULL;
    int nf = 0;
    for (int i = 0; i < NS; i++) { memset(&st[i], 0, sizeof st[i]); Read(i, &st[i]); h = fnv(h, &st[i], sizeof st[i]); if (st[i].exists) nf += state_nonfinite(&st[i]); }
    nitems = Items ? Items(items, 512) : 0;
    if (nitems > 512) nitems = 512;
    h = fnv(h, &nitems, 4);
    if (nitems > 0) { h = fnv(h, items, (size_t) nitems * sizeof items[0]); for (int k = 0; k < nitems; k++) nf += item_nonfinite(&items[k]); }
    GetSeed(MTB_SEED_NOW, &seed_now); h = fnv(h, &seed_now, 4);
    if (have_sm) for (int i = 0; i < NS; i++) { memset(&sm[i], 0, sizeof sm[i]); sm[i].size = sizeof sm[i]; ReadMatch(i, &sm[i]); h = fnv(h, &sm[i], sizeof sm[i]); }
    if (nf) { nanfields += nf; nanfield_steps++; if (nanfield_steps <= 20) L("NANFIELD step %ld: %d non-finite floats in the fighter/item state\n", cur_step, nf); }
    return h;
}

/* ---------- my pad generator ---------- */
typedef struct { int kind, left, len, dir; float sx, sy; } Intent;
typedef struct { uint64_t rng; Intent in[4]; } Gen;
static Gen G;
static int nearest(int i)
{
    int best = -1; float bd = 1e30f;
    for (int j = 0; j < NS; j++) if (j != i && st[j].exists) { float dx = st[j].pos_x - st[i].pos_x, dy = st[j].pos_y - st[i].pos_y, d = dx * dx + dy * dy; if (d < bd) { bd = d; best = j; } }
    return best;
}
static void new_intent(Gen* g, int i)
{
    Intent* t = &g->in[i]; uint64_t* r = &g->rng;
    int kirby = CK[i] == 4, o = nearest(i);
    float dx = o >= 0 ? st[o].pos_x - st[i].pos_x : 0, dy = o >= 0 ? st[o].pos_y - st[i].pos_y : 0;
    int close = o >= 0 && dx * dx + dy * dy < 40.0f * 40.0f;
    int p = irand(r, 100);
    memset(t, 0, sizeof *t);
    t->len = 1 + irand(r, 30); t->dir = irand(r, 5);
    if (kirby && close && irand(r, 100) < 35) { t->kind = 13; t->len = 30 + irand(r, 50); }
    else if (!close && o >= 0 && irand(r, 100) < 40) t->kind = 1; /* far: walk/run towards the nearest opponent */
    else if (p < 5) t->kind = 0;
    else if (p < 20) t->kind = 1;
    else if (p < 25) t->kind = 2;
    else if (p < 33) t->kind = 3;
    else if (p < 48) t->kind = 4;
    else if (p < 56) t->kind = 5;
    else if (p < 70) { t->kind = 6; t->len = 2 + irand(r, 60); }
    else if (p < 76) t->kind = 7;
    else if (p < 82) { t->kind = 8; t->len = 25; }
    else if (p < 85) t->kind = 9;
    else if (p < 86) t->kind = 10;
    else t->kind = 11;
    t->sx = (dx >= 0 ? 1.0f : -1.0f); t->sy = 0;
    t->left = t->len;
}
static void gen_pads(Gen* g, MtbPad* pads)
{
    for (int i = 0; i < NS; i++) {
        MtbPad* d = &pads[i]; uint64_t* r = &g->rng; Intent* t = &g->in[i];
        memset(d, 0, sizeof *d);
        if (!st[i].exists) continue;
        int offstage = st[i].pos_x > 88.0f || st[i].pos_x < -88.0f || st[i].pos_y < -8.0f;
        if (offstage && t->kind != 12 && irand(r, 100) < 85) { memset(t, 0, sizeof *t); t->kind = 12; t->len = t->left = 40; }
        if (t->left <= 0) new_intent(g, i);
        int k = t->len - t->left; /* frame inside the intent */
        static const float DY[5] = {0, 0, 0, 1, -1};
        float fx = t->dir == 1 ? t->sx : t->dir == 2 ? -t->sx : 0.0f; /* 1 = towards the nearest opponent, 2 = away */
        switch (t->kind) {
        case 0: break;
        case 1: d->stick_x = t->sx * (0.5f + 0.5f * frand(r)); break;
        case 2: d->stick_x = frand(r) < 0.5f ? -1.0f : 1.0f; d->stick_y = (frand(r) - 0.5f) * 0.4f; break;
        case 3: if (k < 1 + (t->len & 3)) d->buttons |= MTB_BTN_X; d->stick_x = t->sx * frand(r); break;
        case 4: { float m = (t->len & 1) ? 1.0f : 0.5f; d->stick_x = fx * m; d->stick_y = DY[t->dir] * m; if (k < 2) d->buttons |= MTB_BTN_A; } break;
        case 5: if (k < 3) { d->cstick_x = fx; d->cstick_y = DY[t->dir]; if (!t->dir) d->cstick_y = -1.0f; } break;
        case 6: d->stick_x = fx; d->stick_y = DY[t->dir]; if (k < 2 || (t->len > 30 && k < t->len - 5)) d->buttons |= MTB_BTN_B;
                if (k > 10 && (t->len & 4)) d->stick_x = -d->stick_x; break; /* some specials steer / turn */
        case 7: d->trigger_r = 1.0f; d->buttons |= MTB_BTN_R; if (k == 6) { d->stick_x = fx; d->stick_y = DY[t->dir]; } break;
        case 8: if (k < 2) d->buttons |= MTB_BTN_Z; if (k >= 14 && k < 18) { d->stick_x = fx; d->stick_y = DY[t->dir]; if (!t->dir) d->stick_y = 1.0f; } if (k > 18 && (k & 1)) d->buttons |= MTB_BTN_A; break;
        case 9: if (k < 2) { d->trigger_l = 1.0f; d->buttons |= MTB_BTN_L; } d->stick_x = fx; d->stick_y = DY[t->dir]; break;
        case 10: if (k < 2) d->buttons |= MTB_BTN_DUP; break;
        case 11: d->stick_x = frand(r) * 2 - 1; d->stick_y = frand(r) * 2 - 1; d->buttons = (uint32_t) (xs(r) & (MTB_BTN_A | MTB_BTN_B | MTB_BTN_X | MTB_BTN_Y | MTB_BTN_Z));
                 if (irand(r, 4) == 0) { d->cstick_x = frand(r) * 2 - 1; d->cstick_y = frand(r) * 2 - 1; } if (irand(r, 8) == 0) { d->trigger_r = frand(r); } break;
        case 12: d->stick_x = st[i].pos_x > 0 ? -1.0f : 1.0f; /* recovery: back to the stage */
                 if (st[i].jumps_used < st[i].max_jumps && (k % 12) == 0) d->buttons |= MTB_BTN_X;
                 else if (st[i].jumps_used >= st[i].max_jumps && (k % 20) < 2) { d->stick_y = 1.0f; d->stick_x *= 0.3f; d->buttons |= MTB_BTN_B; }
                 if (!(st[i].pos_x > 88.0f || st[i].pos_x < -88.0f || st[i].pos_y < -8.0f)) t->left = 1; break;
        case 13: /* Kirby: inhale, hold, then swallow (down) or spit (A) */
                 if (k < 2) d->buttons |= MTB_BTN_B;
                 else if (k < 22) d->buttons |= (t->len & 1) ? MTB_BTN_B : 0;
                 else if (k < 30) { if (t->len % 5) d->stick_y = -1.0f; else if (k < 24) d->buttons |= MTB_BTN_A; }
                 else if (k < 34 && (t->len & 2)) d->buttons |= MTB_BTN_B; /* the copied neutral-B */
                 break;
        }
        if (d->stick_x > 1) d->stick_x = 1;
        if (d->stick_x < -1) d->stick_x = -1;
        t->left--;
    }
}

/* ---------- coverage ---------- */
static unsigned char seen_act[4][1024]; static int dead_count[4][16];
static int item_kinds[1024], item_owner_ck[1024]; static int prev_act[4] = {-1, -1, -1, -1};
static int prev_fk[4] = {-1, -1, -1, -1}, fk_changes[4], fk_seen[4][40];
static int star_in[4] = {-1, -1, -1, -1}, star_n, star_stock_dt[64], star_rebirth_dt[64], star_slot[64]; static int prev_stocks[4];
static int ko_side_rebirth_dt[16]; static int ko_side_n[16];
static int dead_in[4] = {-1, -1, -1, -1}, dead_kind[4];
static long nonfinite, rc_other;
static void coverage(int f)
{
    for (int i = 0; i < NS; i++) {
        if (!st[i].exists) continue;
        int a = st[i].action_state;
        if (a >= 0 && a < 1024) seen_act[i][a] = 1;
        if (st[i].fighter_kind >= 0 && st[i].fighter_kind < 40) fk_seen[i][st[i].fighter_kind] = 1;
        if (prev_fk[i] >= 0 && st[i].fighter_kind != prev_fk[i]) fk_changes[i]++;
        prev_fk[i] = st[i].fighter_kind;
        if (a != prev_act[i]) {
            if (a >= 0 && a <= 10) { dead_count[i][a]++; dead_in[i] = f; dead_kind[i] = a; }
            if (a == 4) star_in[i] = f;
            if (a == 12 && dead_in[i] >= 0) { int dk = dead_kind[i]; ko_side_n[dk]++; ko_side_rebirth_dt[dk] = f - dead_in[i]; dead_in[i] = -1; }
            if (a == 12 && star_in[i] >= 0 && star_n < 64) { star_slot[star_n] = i; star_rebirth_dt[star_n] = f - star_in[i]; star_stock_dt[star_n] = -1; star_n++; star_in[i] = -2; }
        }
        if (have_sm && sm[i].stocks_left < prev_stocks[i] && star_in[i] >= 0 && star_n < 64) { /* stock spent during a star KO */
            star_slot[star_n] = i; star_stock_dt[star_n] = f - star_in[i]; star_rebirth_dt[star_n] = -1; star_n++;
        }
        if (have_sm) prev_stocks[i] = sm[i].stocks_left;
        prev_act[i] = a;
    }
    for (int k = 0; k < nitems; k++) {
        int kd = items[k].kind;
        if (kd >= 0 && kd < 1024) { if (!item_kinds[kd]) item_owner_ck[kd] = items[k].owner_slot >= 0 && items[k].owner_slot < NS ? CK[items[k].owner_slot] : -1; item_kinds[kd]++; }
    }
}

/* ---------- heap-pointer scan ---------- */
typedef struct { unsigned char *d, *b, *a; size_t alen; } Img;
static Img S0, IA, IC;
static int own_buffer(uint64_t v)
{
    const Img* m[3] = {&S0, &IA, &IC};
    for (int i = 0; i < 3; i++) {
        if (m[i]->a && v >= (uintptr_t) m[i]->a && v < (uintptr_t) m[i]->a + ARENA_MAX) return 1;
        if (m[i]->d && v >= (uintptr_t) m[i]->d && v < (uintptr_t) m[i]->d + DL) return 1;
        if (m[i]->b && v >= (uintptr_t) m[i]->b && v < (uintptr_t) m[i]->b + BL) return 1;
    }
    return 0;
}
static long scan_hits_total;
static const char* mtype(DWORD t) { return t == MEM_PRIVATE ? "PRIVATE" : t == MEM_MAPPED ? "MAPPED" : t == MEM_IMAGE ? "IMAGE" : "?"; }
static void scan(const char* label, int f)
{
    MtbFighterState s0; memset(&s0, 0, sizeof s0); Read(0, &s0);
    size_t alen = s0.arena_used;
    struct { const char* nm; unsigned char* b; size_t n; } R[3] = {{"data", DS, DL}, {"bss", BS, BL}, {"arena", AR, alen}};
    for (int r = 0; r < 3; r++) {
        long nhit = 0, nimg = 0;
        for (size_t o = 0; o + 8 <= R[r].n; o += 8) {
            uint64_t v; memcpy(&v, R[r].b + o, 8);
            if (v < 0x10000 || v > 0x7FFFFFFFFFFFULL) continue;
            if (v >= dll_lo && v < dll_hi) continue;
            if (AR && v >= (uintptr_t) AR && v < (uintptr_t) AR + ARENA_MAX) continue;
            if (own_buffer(v)) continue; /* this harness's own rollback image buffers: not the DLL's */
            MEMORY_BASIC_INFORMATION mi;
            if (VirtualQuery((void*) (uintptr_t) v, &mi, sizeof mi) != sizeof mi || mi.State != MEM_COMMIT) continue;
            if (mi.Type == MEM_IMAGE) { nimg++; if (r < 2 && nimg <= 40) L("SCAN %s f=%d %s +%#zx -> %#llx IMAGE(base %p)\n", label, f, R[r].nm, o, (unsigned long long) v, mi.AllocationBase); continue; }
            nhit++;
            if (r < 2 && nhit <= 400) L("SCAN %s f=%d %s +%#zx -> %#llx %s base %p\n", label, f, R[r].nm, o, (unsigned long long) v, mtype(mi.Type), mi.AllocationBase);
        }
        L("SCANSUM %s f=%d %s: %ld words -> process memory outside image/arena, %ld -> other images\n", label, f, R[r].nm, nhit, nimg);
        scan_hits_total += nhit;
    }
}

/* ---------- rollback check ---------- */
static void img_alloc(Img* m) { m->d = malloc(DL); m->b = malloc(BL); m->a = malloc(ARENA_MAX); if (!m->d || !m->b || !m->a) { printf("SETUP no memory\n"); exit(3); } }
static size_t arena_used(void) { MtbFighterState s; memset(&s, 0, sizeof s); Read(0, &s); return s.arena_used; }
static void img_take(Img* m) { m->alen = arena_used(); memcpy(m->d, DS, DL); memcpy(m->b, BS, BL); memcpy(m->a, AR, m->alen); }
static void img_load(const Img* m) { memcpy(DS, m->d, DL); memcpy(BS, m->b, BL); memcpy(AR, m->a, m->alen); }
static int img_diff(const Img* x, const Img* y, const char* what, int f)
{
    int bad = 0, shown = 0;
    const unsigned char* P[3][2] = {{x->d, y->d}, {x->b, y->b}, {x->a, y->a}};
    size_t N[3] = {DL, BL, x->alen < y->alen ? x->alen : y->alen};
    static const char* nm[3] = {"data", "bss", "arena"};
    if (x->alen != y->alen) { bad = 1; L("RBDIFF %s f=%d arena_used %zu vs %zu\n", what, f, x->alen, y->alen); }
    for (int r = 0; r < 3; r++)
        if (memcmp(P[r][0], P[r][1], N[r])) {
            bad = 1;
            for (size_t o = 0; o < N[r] && shown < 16; o++)
                if (P[r][0][o] != P[r][1][o]) { L("RBDIFF %s f=%d %s +%#zx %02x vs %02x\n", what, f, nm[r], o, P[r][0][o], P[r][1][o]); shown++; o |= 7; }
        }
    return bad;
}
static MtbPad padsA[64][4]; static uint64_t hashA[64], hashC[64];
static long rb_checks, rb_bad_img, rb_bad_hash;
static FILE* SH;

static const char* opt(int argc, char** argv, const char* key, const char* def)
{
    size_t n = strlen(key);
    for (int i = 1; i < argc; i++) if (!strncmp(argv[i], key, n) && argv[i][n] == '=') return argv[i] + n + 1;
    if (!def) { printf("SETUP missing option %s=\n", key); exit(3); }
    return def;
}
static unsigned char* rebase(const char* hex) /* address from pe-info (preferred base) -> where this DLL actually is */
{
    uint64_t a = strtoull(hex, NULL, 16);
    return a ? (unsigned char*) (uintptr_t) (a - dll_pref_base + dll_lo) : NULL;
}

int main(int argc, char** argv)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    const char* dllp = opt(argc, argv, "dll", NULL); const char* files = opt(argc, argv, "files", NULL); const char* out = opt(argc, argv, "out", NULL);
    long steps = atol(opt(argc, argv, "steps", NULL)); uint64_t seed = strtoull(opt(argc, argv, "seed", NULL), NULL, 0);
    PERTURB = atoi(opt(argc, argv, "perturb", "0"));
    int rbevery = atoi(opt(argc, argv, "rb", "0")), stocks = atoi(opt(argc, argv, "stocks", "0")), scanevery = atoi(opt(argc, argv, "scan", "0"));
    const char* chars = opt(argc, argv, "chars", NULL);
    for (const char* c = chars; *c && NS < 4;) { CK[NS++] = atoi(c); while (*c && *c != ',') c++; if (*c == ',') c++; }
    if (NS < 1) { printf("SETUP no characters\n"); return 3; }
    char p[600];
    snprintf(p, sizeof p, "%s.log", out); LOG = fopen(p, "w");
    snprintf(p, sizeof p, "%s.sh", out); SH = fopen(p, "wb");
    if (!LOG || !SH) { printf("SETUP cannot write %s.*\n", out); return 3; }
    setvbuf(SH, NULL, _IONBF, 0); /* the stream length says how far a pass got, even when the process dies */
    SetUnhandledExceptionFilter(on_unhandled);
    prng ^= seed * 0x9E3779B97F4A7C15ULL + 12345;
    if (PERTURB) { int n = 50 + irand(&prng, 400); for (int i = 0; i < n; i++) { size_t sz = 16 + (size_t) irand(&prng, 8000); unsigned char* q = malloc(sz); if (q) memset(q, 0xA5, sz); } }
    load_world(opt(argc, argv, "coll", NULL), opt(argc, argv, "pts", NULL));
    dll = LoadLibraryA(dllp);
    if (!dll) SETUP_FAIL("LoadLibrary %lu\n", GetLastError());
    { IMAGE_NT_HEADERS* nt = (IMAGE_NT_HEADERS*) ((unsigned char*) dll + ((IMAGE_DOS_HEADER*) dll)->e_lfanew); dll_lo = (uintptr_t) dll; dll_hi = dll_lo + nt->OptionalHeader.SizeOfImage; dll_pref_base = (uintptr_t) nt->OptionalHeader.ImageBase; }
    DS = rebase(opt(argc, argv, "ds", "0")); BS = rebase(opt(argc, argv, "bs", "0"));
    if (DS && BS) { DL = (size_t) (rebase(opt(argc, argv, "de", "0")) - DS); BL = (size_t) (rebase(opt(argc, argv, "be", "0")) - BS); }
    else rbevery = 0, scanevery = 0; /* no symbol ranges: the rollback check cannot run */
    *(void**) &Hs = need("mtb_handshake"); *(void**) &Init = need("mtb_init"); *(void**) &Coll = need("mtb_load_collision");
    *(void**) &Pts = need("mtb_set_stage_points"); *(void**) &Slot = need("mtb_set_slot"); *(void**) &Create = need("mtb_create_fighters");
    *(void**) &Step = need("mtb_step_pads"); *(void**) &Read = need("mtb_read_state_slot"); *(void**) &SetSeed = need("mtb_set_rng_seed");
    *(void**) &GetSeed = need("mtb_get_rng_seed"); *(void**) &Verbose = need("mtb_set_verbose"); *(void**) &Err = need("mtb_last_error");
    *(void**) &Abi = need("mtb_abi_v2");
    *(void**) &Items = (void*) GetProcAddress(dll, "mtb_read_items");
    *(void**) &SetMatch = (void*) GetProcAddress(dll, "mtb_set_match"); *(void**) &ReadMatch = (void*) GetProcAddress(dll, "mtb_read_slot_match");
    *(void**) &FireFixes = (void*) GetProcAddress(dll, "mtb_fire_fixes");
    uint32_t ff = 0; int ffr = FireFixes ? FireFixes(&ff) : -99;
    L("soak dll=%s steps=%ld seed=%llu perturb=%d rb=%d stocks=%d scan=%d chars=", dllp, steps, (unsigned long long) seed, PERTURB, rbevery, stocks, scanevery);
    for (int i = 0; i < NS; i++) L("%d ", CK[i]);
    L("fire_fixes=%d/%#x set_match=%d items=%d\n", ffr, ff, SetMatch != NULL, Items != NULL);
    int32_t r;
    { /* the same ABI check as bench_host.c: a DLL built from another mtb.h must not be read with this layout */
        MtbAbiV2 a;
        memset(&a, 0, sizeof a);
        if (Abi(&a) != 0 && a.version == 0) { L("SETUP abi call\n"); return 3; }
        if (a.version != MTB_VERSION || a.state_size != sizeof(MtbFighterState) || (Items && a.item_size != sizeof(MtbItemState))) {
            L("SETUP ABI mismatch: dll v%u state %u item %u, host v%u state %u item %u (refresh host/mtb.h)\n", a.version, a.state_size,
              a.item_size, MTB_VERSION, (unsigned) sizeof(MtbFighterState), (unsigned) sizeof(MtbItemState));
            return 3;
        }
    }
    if ((r = Hs(MTB_VERSION))) { L("SETUP handshake %d\n", r); return 3; }
    Verbose(0);
    if ((r = Init(files))) { L("SETUP init %d\n", r); return 3; }
    if ((r = Coll(vtx, nv, lines_, nl))) { L("SETUP coll %d\n", r); return 3; }
    if ((r = Pts(pts, npts))) { L("SETUP pts %d\n", r); return 3; }
    static const float SX[4] = {-60, 60, -20, 20};
    for (int i = 0; i < NS; i++) if ((r = Slot(i, CK[i], SX[i], 10.0f, 0.0f))) { L("SETUP slot %d: %d\n", i, r); return 3; }
    if (stocks) {
        if (!SetMatch) { L("SETUP this DLL has no mtb_set_match\n"); return 3; }
        MtbMatch m; memset(&m, 0, sizeof m); m.size = sizeof m; m.match_kind = 1;
        if (stocks > 0) { m.stocks = stocks; m.rules_mode = MTB_RULES_SMASH; } else { m.stocks = 1; m.rules_mode = MTB_RULES_STAMINA; m.end_policy = MTB_END_HOLD; }
        if ((r = SetMatch(&m))) { L("SETUP set_match %d\n", r); return 3; }
        have_sm = ReadMatch != NULL;
    }
    if ((r = Create())) { char e[1024] = {0}; Err(e, 1000); L("SETUP create %d %s\n", r, e); return 3; }
    SetSeed((uint32_t) (seed * 2654435761u + 1));
    find_arena();
    if (!AR) { L("SETUP no arena\n"); return 3; }
    G.rng = seed * 0xD1B54A32D192ED03ULL + 7;
    read_all();
    for (int i = 0; i < NS; i++) prev_stocks[i] = have_sm ? sm[i].stocks_left : 0;
    if (scanevery) scan("create", 0);
    if (rbevery) { img_alloc(&S0); img_alloc(&IA); img_alloc(&IC); }
    MtbPad pads[4];
    int nextrb = rbevery ? rbevery / 2 + irand(&prng, rbevery) : -1;
    long f = 0; int crashed = 0; uint64_t maxarena = 0;
    while (f < steps) {
        cur_step = f;
        if (rbevery && f == nextrb && f + 64 < steps) {
            int K = 1 + irand(&prng, 60);
            Gen g0 = G; MtbFighterState st0[4]; memcpy(st0, st, sizeof st); MtbSlotMatch sm0[4]; memcpy(sm0, sm, sizeof sm);
            img_take(&S0);
            int ok = 1;
            for (int k = 0; k < K; k++) { gen_pads(&G, pads); memcpy(padsA[k], pads, sizeof pads); r = do_step(pads, NS); if (r < 0 && r != MTB_E_NONFINITE) { ok = 0; break; } hashA[k] = read_all(); }
            if (!ok) { char e[1024] = {0}; Err(e, 1000); L("CRASH f=%ld (rollback pass A) rc=%d %s\n", f, r, e); crashed = 1; break; }
            Gen gA = G; MtbFighterState stA[4]; memcpy(stA, st, sizeof st); MtbSlotMatch smA[4]; memcpy(smA, sm, sizeof sm);
            img_take(&IA);
            img_load(&S0);
            Gen gB = G; gB.rng ^= 0xABCDEF; for (int i = 0; i < 4; i++) gB.in[i].left = 0;
            memcpy(st, st0, sizeof st);
            for (int k = 0; k < K; k++) { gen_pads(&gB, pads); r = do_step(pads, NS); if (r < 0 && r != MTB_E_NONFINITE) { ok = 0; break; } read_all(); }
            if (!ok) { char e[1024] = {0}; Err(e, 1000); L("CRASH f=%ld (rollback pass B, mispredicted pads) rc=%d %s\n", f, r, e); crashed = 1; break; }
            img_load(&S0);
            for (int k = 0; k < K; k++) { r = do_step(padsA[k], NS); if (r < 0 && r != MTB_E_NONFINITE) { ok = 0; break; } hashC[k] = read_all(); }
            if (!ok) { char e[1024] = {0}; Err(e, 1000); L("CRASH f=%ld (rollback pass C) rc=%d %s\n", f, r, e); crashed = 1; break; }
            img_take(&IC);
            rb_checks++;
            int hb = memcmp(hashA, hashC, (size_t) K * 8) != 0;
            int ib = img_diff(&IA, &IC, "A/C", (int) f);
            if (hb) { rb_bad_hash++; L("RBHASH f=%ld K=%d per-step hashes differ\n", f, K); }
            if (ib) { rb_bad_img++; L("RBIMG f=%ld K=%d images differ\n", f, K); }
            G = gA; memcpy(st, stA, sizeof st); memcpy(sm, smA, sizeof sm); (void) g0; (void) sm0;
            for (int k = 0; k < K; k++) { fwrite(&hashC[k], 8, 1, SH); }
            f += K;
            nextrb = (int) f + rbevery / 2 + irand(&prng, rbevery);
            coverage((int) f); /* coverage of the K steps inside the window is not counted (state seen only at the end) */
            continue;
        }
        gen_pads(&G, pads);
        r = do_step(pads, NS);
        if (r == MTB_E_NONFINITE) { if (nonfinite++ < 20) L("NONFINITE f=%ld\n", f); }
        else if (r < 0) { char e[1024] = {0}; Err(e, 1000); L("CRASH f=%ld rc=%d %s\n", f, r, e); crashed = 1; break; }
        else if (r > 0) rc_other++;
        uint64_t h = read_all();
        fwrite(&h, 8, 1, SH);
        coverage((int) f);
        if (st[0].arena_used > maxarena) maxarena = st[0].arena_used;
        f++;
        if (scanevery && f % scanevery == 0) scan("run", (int) f);
        if (f % 36000 == 0) L("PROGRESS f=%ld arena_used=%u nitems=%d\n", f, st[0].arena_used, nitems);
    }
    fclose(SH);
    for (int i = 0; i < NS; i++) {
        int n = 0; for (int a = 0; a < 1024; a++) n += seen_act[i][a];
        L("COV slot %d ck %d actions %d kind_changes %d kinds", i, CK[i], n, fk_changes[i]);
        for (int k = 0; k < 40; k++) if (fk_seen[i][k]) L(" %d", k);
        L(" acts");
        for (int a = 0; a < 1024; a++) if (seen_act[i][a]) L(" %d", a);
        L(" dead");
        for (int a = 0; a <= 10; a++) if (dead_count[i][a]) L(" %d:%d", a, dead_count[i][a]);
        if (CK[i] == 4) { L(" kirby_states"); for (int a = 341; a < 1024; a++) if (seen_act[i][a]) L(" %d", a); }
        if (have_sm) L(" stocks_left %d state %d", sm[i].stocks_left, sm[i].player_state);
        L("\n");
    }
    L("ITEMS"); for (int k = 0; k < 1024; k++) if (item_kinds[k]) L(" %d(ck%d):%d", k, item_owner_ck[k], item_kinds[k]); L("\n");
    for (int k = 0; k < star_n; k++) L("STAR slot %d ck %d stock_dt %d rebirth_dt %d\n", star_slot[k], CK[star_slot[k]], star_stock_dt[k], star_rebirth_dt[k]);
    for (int a = 0; a <= 10; a++) if (ko_side_n[a]) L("KOSIDE dead %d: %d to Rebirth, last dt %d\n", a, ko_side_n[a], ko_side_rebirth_dt[a]);
    L("DONE steps=%ld crashed=%d nonfinite=%ld nanfield_steps=%ld rc_pos=%ld rb_checks=%ld rb_bad_hash=%ld rb_bad_img=%ld maxarena=%llu scanhits=%ld\n",
      f, crashed, nonfinite, nanfield_steps, rc_other, rb_checks, rb_bad_hash, rb_bad_img, (unsigned long long) maxarena, scan_hits_total);
    return crashed ? 2 : 0;
}
