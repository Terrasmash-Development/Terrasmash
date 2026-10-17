// SPDX-License-Identifier: GPL-3.0-or-later
/* bench_host.c -- the recording bench host for melee_core.dll (MTB v2 API; written from mtb.h only).
 *
 * Built for Windows with mingw (run_bench.sh does it). One process = one recording on one DLL.
 *
 *   bench_host probe dll=D files=F coll=C pts=P x0=H f0=H x1=H f1=H ck0=N ck1=N maxn=N [cam=FILE|-]
 *       per neutral step: "n action0 action_frame0 action1 action_frame1" (hex floats), used to calibrate P2's phase.
 *   bench_host run dll=D files=F coll=C pts=P cam=FILE|- inputs=IN neutral=N first=A last=B x0=H f0=H x1=H f1=H
 *                  ck0=N ck1=N out=PREFIX
 *       writes PREFIX.csv    both slots after every recorded frame (22 columns: the 14 compared fields + rc, exists,
 *                            action_frame, jump counters, floor line, seed of the slot's pre-frame)
 *              PREFIX.items  "frame seed-now n_items [16 words per item]" for every recorded frame
 *              PREFIX.side   "frame seed-now" for EVERY step, neutral ones included (frame = n - neutral)
 *              PREFIX.camrd  the camera readout after every step (only when a camera block was given and the DLL has it)
 *       and prints one "DONE ..." line.
 *
 * x0/x1 are hex floats (the recording's start position), f0/f1 hex facing, ck* the Slippi external character ids.
 * cam=- means "never call the camera API" (the DLL then behaves as before v2.3).
 * Exit codes: 0 ok, 2 usage, 3 inputs, 20 export missing, 21 LoadLibrary, 22-23 ABI, 24 an API call failed, 25-27 files.
 */
#include <windows.h>
#include <math.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "mtb.h"

static HMODULE dll;
static uintptr_t lo_, hi_;
static volatile LONG nexc;
static volatile uintptr_t exc_rva;
static LONG CALLBACK on_exc(EXCEPTION_POINTERS* e)
{
    uintptr_t a = (uintptr_t) e->ExceptionRecord->ExceptionAddress;
    DWORD c = e->ExceptionRecord->ExceptionCode;
    if (a >= lo_ && a < hi_ &&
        (c == EXCEPTION_ACCESS_VIOLATION || c == EXCEPTION_ILLEGAL_INSTRUCTION || c == EXCEPTION_STACK_OVERFLOW ||
         c == EXCEPTION_INT_DIVIDE_BY_ZERO || c == EXCEPTION_PRIV_INSTRUCTION || c == EXCEPTION_FLT_INVALID_OPERATION))
        if (InterlockedIncrement(&nexc) == 1) exc_rva = a - lo_;
    return EXCEPTION_CONTINUE_SEARCH;
}

static float hf(const char* s) { uint32_t u = (uint32_t) strtoul(s, NULL, 16); float f; memcpy(&f, &u, 4); return f; }
static uint32_t fh(float f) { uint32_t u; memcpy(&u, &f, 4); return u; }
static void* sym(const char* n)
{
    void* p = (void*) GetProcAddress(dll, n);
    if (!p) { fprintf(stderr, "no export %s\n", n); printf("FAIL no export %s\n", n); exit(20); }
    return p;
}

static int32_t (*Hs)(uint32_t), (*Init)(const char*), (*Coll)(const float*, int32_t, const int32_t*, int32_t);
static int32_t (*Pts)(const MtbStagePoint*, int32_t), (*Slot)(int32_t, int32_t, float, float, float), (*Create)(void);
static int32_t (*Step)(const MtbPad*, int32_t), (*Read)(int32_t, MtbFighterState*), (*Seed)(uint32_t);
static int32_t (*GetSeed)(int32_t, uint32_t*), (*Verbose)(int32_t), (*Err)(char*, int32_t), (*Abi)(MtbAbiV2*);
static int32_t (*Items)(MtbItemState*, int32_t);                                   /* optional */
static int32_t (*SetCam)(const MtbStageCamera*), (*ReadCam)(MtbCameraState*), (*ReadOff)(void); /* optional */

static void die(const char* what, int32_t r)
{
    char e[1024] = {0};
    if (Err) Err(e, 1000);
    printf("FAIL %s rc %d %s\n", what, r, e);
    exit(24);
}

static void open_dll(const char* p)
{
    dll = LoadLibraryA(p);
    if (!dll) { printf("FAIL LoadLibrary %lu\n", GetLastError()); exit(21); }
    IMAGE_NT_HEADERS* nt = (IMAGE_NT_HEADERS*) ((char*) dll + ((IMAGE_DOS_HEADER*) dll)->e_lfanew);
    lo_ = (uintptr_t) dll;
    hi_ = lo_ + nt->OptionalHeader.SizeOfImage;
    *(void**) &Hs = sym("mtb_handshake"); *(void**) &Init = sym("mtb_init"); *(void**) &Coll = sym("mtb_load_collision");
    *(void**) &Pts = sym("mtb_set_stage_points"); *(void**) &Slot = sym("mtb_set_slot"); *(void**) &Create = sym("mtb_create_fighters");
    *(void**) &Step = sym("mtb_step_pads"); *(void**) &Read = sym("mtb_read_state_slot"); *(void**) &Seed = sym("mtb_set_rng_seed");
    *(void**) &GetSeed = sym("mtb_get_rng_seed"); *(void**) &Verbose = sym("mtb_set_verbose"); *(void**) &Err = sym("mtb_last_error");
    *(void**) &Abi = sym("mtb_abi_v2");
    *(void**) &Items = (void*) GetProcAddress(dll, "mtb_read_items");
    *(void**) &SetCam = (void*) GetProcAddress(dll, "mtb_set_stage_camera");
    *(void**) &ReadCam = (void*) GetProcAddress(dll, "mtb_read_camera");
    *(void**) &ReadOff = (void*) GetProcAddress(dll, "mtb_read_camera_offscreen");
    MtbAbiV2 a;
    memset(&a, 0, sizeof a);
    if (Abi(&a) != 0 && a.version == 0) { printf("FAIL abi call\n"); exit(22); }
    if (a.version != MTB_VERSION || a.state_size != sizeof(MtbFighterState) || (Items && a.item_size != sizeof(MtbItemState))) {
        printf("FAIL ABI mismatch: dll v%u state %u item %u, host v%u state %u item %u (refresh host/mtb.h)\n", a.version, a.state_size,
               a.item_size, MTB_VERSION, (unsigned) sizeof(MtbFighterState), (unsigned) sizeof(MtbItemState));
        exit(23);
    }
}

/* ---------------------------------------------------------------- world */
static float vtx[2 * MTB_MAX_VERTS];
static int32_t lines_[MTB_LINE_INTS * MTB_MAX_LINES];
static int nv, nl;
static MtbStagePoint pt[300];
static int npt;
static void load_world(const char* coll, const char* pts)
{
    FILE* f = fopen(coll, "r");
    char a[32], b[32];
    if (!f || fscanf(f, "%d %d", &nv, &nl) != 2 || nv > MTB_MAX_VERTS || nl > MTB_MAX_LINES) { printf("FAIL collision file %s\n", coll); exit(25); }
    for (int i = 0; i < nv; i++) { if (fscanf(f, "%31s %31s", a, b) != 2) exit(25); vtx[2 * i] = hf(a); vtx[2 * i + 1] = hf(b); }
    for (int i = 0; i < nl * MTB_LINE_INTS; i++) if (fscanf(f, "%d", &lines_[i]) != 1) exit(25);
    fclose(f);
    f = fopen(pts, "r");
    if (!f) { printf("FAIL points file %s\n", pts); exit(26); }
    char x[32], y[32], z[32];
    int id;
    while (npt < 300 && fscanf(f, "%d %31s %31s %31s", &id, x, y, z) == 4) {
        pt[npt].id = id; pt[npt].x = hf(x); pt[npt].y = hf(y); pt[npt].z = hf(z); npt++;
    }
    fclose(f);
}
static int load_cam(const char* p, MtbStageCamera* c) /* 0 = no camera requested */
{
    if (!strcmp(p, "-")) return 0;
    uint32_t w[28];
    char s[32];
    FILE* f = fopen(p, "r");
    if (!f) { printf("FAIL camera file %s\n", p); exit(27); }
    for (int i = 0; i < 28; i++) { if (fscanf(f, "%31s", s) != 1) exit(27); w[i] = (uint32_t) strtoul(s, NULL, 16); }
    fclose(f);
    if (sizeof *c != sizeof w) { printf("FAIL MtbStageCamera is %u bytes, the block has 112\n", (unsigned) sizeof *c); exit(27); }
    memcpy(c, w, sizeof *c);
    return 1;
}

/* ---------------------------------------------------------------- options */
static const char* opt(int argc, char** argv, const char* key, const char* def)
{
    size_t n = strlen(key);
    for (int i = 2; i < argc; i++) if (!strncmp(argv[i], key, n) && argv[i][n] == '=') return argv[i] + n + 1;
    if (!def) { printf("FAIL missing option %s=\n", key); exit(2); }
    return def;
}

static const char *O_files, *O_x0, *O_f0, *O_x1, *O_f1;
static int O_ck0, O_ck1;
/* Boots the game exactly as the verified benches did: handshake, init, collision, points, two slots, [camera], create. */
static int setup(const char* dllp, const char* coll, const char* pts, const MtbStageCamera* cam)
{
    int32_t r;
    load_world(coll, pts);
    open_dll(dllp);
    if ((r = Hs(MTB_VERSION)) < 0) die("handshake", r);
    Verbose(0);
    if ((r = Init(O_files))) die("init", r);
    AddVectoredExceptionHandler(1, on_exc);
    if ((r = Coll(vtx, nv, lines_, nl))) die("collision", r);
    if ((r = Pts(pt, npt))) die("points", r);
    if ((r = Slot(0, O_ck0, hf(O_x0), 20.0f, hf(O_f0)))) die("slot0", r);
    if ((r = Slot(1, O_ck1, hf(O_x1), 20.0f, hf(O_f1)))) die("slot1", r);
    if (cam) {
        if (!SetCam || !ReadCam) { printf("FAIL this DLL has no camera API\n"); exit(28); }
        if ((r = SetCam(cam))) die("stage camera", r);
    }
    if ((r = Create())) die("create", r);
    return 0;
}

#define NF 16384
static MtbPad pads[NF][2];
static uint32_t fseed[NF];
static unsigned char have[NF];

static void camera_line(FILE* fc, int f)
{
    MtbCameraState c;
    memset(&c, 0, sizeof c);
    c.size = sizeof c;
    int32_t rc = ReadCam(&c);
    int32_t off = ReadOff ? ReadOff() : -99;
    fprintf(fc, "%d %d %u %u %d %d %u %d %.9g %.9g %.9g %.9g %.9g %.9g %.9g %.9g", f, rc, c.size, c.flags, c.active, c.mode, c.onscreen_mask, off,
            c.cobj_eye[0], c.cobj_eye[1], c.cobj_eye[2], c.cobj_interest[0], c.cobj_interest[1], c.cobj_interest[2], c.cobj_fov, c.cobj_aspect);
    for (int k = 0; k < 2; k++)
        fprintf(fc, " %.9g %.9g %.9g %d %d", c.subject_pos[k][0], c.subject_pos[k][1], c.subject_pos[k][2], c.screen_pos[k][0], c.screen_pos[k][1]);
    fprintf(fc, " %d %d %d %d %.9g %.9g %.9g %.9g\n", c.scissor[0], c.scissor[1], c.scissor[2], c.scissor[3], c.damage_gate, c.zoom_distance, c.near_z, c.far_z);
}

int main(int argc, char** argv)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    if (argc < 2) { printf("usage: see the header of bench_host.c\n"); return 2; }
    static const MtbPad z[2];
    const char* mode = argv[1];
    const char* dllp = opt(argc, argv, "dll", NULL);
    O_files = opt(argc, argv, "files", NULL);
    O_x0 = opt(argc, argv, "x0", NULL); O_f0 = opt(argc, argv, "f0", NULL); O_x1 = opt(argc, argv, "x1", NULL); O_f1 = opt(argc, argv, "f1", NULL);
    O_ck0 = atoi(opt(argc, argv, "ck0", NULL)); O_ck1 = atoi(opt(argc, argv, "ck1", NULL));
    const char *coll = opt(argc, argv, "coll", NULL), *pts = opt(argc, argv, "pts", NULL);
    MtbStageCamera cam;
    int hc = load_cam(opt(argc, argv, "cam", "-"), &cam);

    if (!strcmp(mode, "probe")) {
        int maxn = atoi(opt(argc, argv, "maxn", "400"));
        setup(dllp, coll, pts, hc ? &cam : NULL);
        for (int n = 1; n <= maxn; n++) {
            int32_t r = Step(z, 2);
            if (r) die("neutral", r);
            MtbFighterState s0, s1;
            memset(&s0, 0, sizeof s0); memset(&s1, 0, sizeof s1);
            Read(0, &s0); Read(1, &s1);
            printf("%d %d %08X %d %08X\n", n, s0.action_state, fh(s0.action_frame), s1.action_state, fh(s1.action_frame));
        }
        return 0;
    }
    if (strcmp(mode, "run")) { printf("usage: probe|run\n"); return 2; }

    const char* inputs = opt(argc, argv, "inputs", NULL);
    int neutral = atoi(opt(argc, argv, "neutral", NULL)), first = atoi(opt(argc, argv, "first", NULL)), last = atoi(opt(argc, argv, "last", NULL));
    const char* out = opt(argc, argv, "out", NULL);
    FILE* fi = fopen(inputs, "r");
    if (!fi) { printf("FAIL inputs %s\n", inputs); return 3; }
    char line[400];
    while (fgets(line, sizeof line, fi)) {
        char w[13][24];
        int fr;
        if (sscanf(line, "%d %23s %23s %23s %23s %23s %23s %23s %23s %23s %23s %23s %23s %23s", &fr, w[0], w[1], w[2], w[3], w[4], w[5], w[6], w[7], w[8],
                   w[9], w[10], w[11], w[12]) != 14 || fr < 0 || fr >= NF)
            continue;
        have[fr] = 1;
        fseed[fr] = (uint32_t) strtoul(w[0], NULL, 16);
        for (int p = 0; p < 2; p++) {
            MtbPad* q = &pads[fr][p];
            char(*x)[24] = w + 1 + 6 * p;
            q->buttons = (uint32_t) strtoul(x[0], NULL, 16);
            q->stick_x = hf(x[1]); q->stick_y = hf(x[2]); q->cstick_x = hf(x[3]); q->cstick_y = hf(x[4]);
            q->trigger_l = hf(x[5]); q->trigger_r = 0.0f; q->reserved = 0;
        }
    }
    fclose(fi);
    setup(dllp, coll, pts, hc ? &cam : NULL);

    char p[700];
    snprintf(p, sizeof p, "%s.csv", out); FILE* fo = fopen(p, "w");
    snprintf(p, sizeof p, "%s.items", out); FILE* fit = fopen(p, "w");
    snprintf(p, sizeof p, "%s.side", out); FILE* fs = fopen(p, "w");
    snprintf(p, sizeof p, "%s.camrd", out); FILE* fc = fopen(p, "w");
    if (!fo || !fit || !fs || !fc) { printf("FAIL cannot write %s.*\n", out); return 3; }
    int camera_on = hc && ReadCam;

    for (int n = 0; n < neutral; n++) {
        int32_t r = Step(z, 2);
        if (r) die("neutral", r);
        uint32_t sn = 0;
        GetSeed(MTB_SEED_NOW, &sn);
        fprintf(fs, "%d %08X\n", n - neutral, sn);
        if (camera_on) camera_line(fc, n - neutral);
    }
    fprintf(fo, "frame,slot,rc,exists,act,af,facing,px,py,svx,svy,kbx,kby,gv,air,jused,jmax,floor,pct,hitlag,shield,seed\n");
    static MtbItemState it[256];
    int nbad = 0, missing = 0, maxit = 0;
    long nitems = 0;
    for (int f = first; f <= last; f++) {
        if (!have[f]) { missing++; continue; }
        Seed(fseed[f]);
        int32_t r = Step(pads[f], 2);
        if (r) nbad++;
        for (int s = 0; s < 2; s++) {
            MtbFighterState t;
            memset(&t, 0, sizeof t);
            Read(s, &t);
            uint32_t ps = 0;
            GetSeed(s, &ps);
            fprintf(fo, "%d,%d,%d,%d,%d,%08X,%08X,%08X,%08X,%08X,%08X,%08X,%08X,%08X,%d,%d,%d,%d,%08X,%08X,%08X,%08X\n", f, s, r, t.exists,
                    t.action_state, fh(t.action_frame), fh(t.facing), fh(t.pos_x), fh(t.pos_y), fh(t.self_vel_x), fh(t.self_vel_y), fh(t.kb_vel_x),
                    fh(t.kb_vel_y), fh(t.ground_vel), t.airborne, t.jumps_used, t.max_jumps, t.floor_line, fh(t.percent), fh(t.hitlag_frames),
                    fh(t.shield_health), ps);
        }
        uint32_t sn = 0;
        GetSeed(MTB_SEED_NOW, &sn);
        fprintf(fs, "%d %08X\n", f, sn);
        int n = Items ? Items(it, 256) : 0;
        if (n > 256) n = 256;
        if (n > maxit) maxit = n;
        fprintf(fit, "%d %08X %d", f, sn, n);
        for (int i = 0; i < n; i++) {
            const uint32_t* w = (const uint32_t*) &it[i];
            for (int k = 0; k < (int) (sizeof it[i] / 4); k++) fprintf(fit, " %08X", w[k]);
            nitems++;
        }
        fprintf(fit, "\n");
        if (camera_on) camera_line(fc, f);
    }
    fclose(fo); fclose(fit); fclose(fs); fclose(fc);
    printf("DONE neutral=%d frames=%d..%d step_rc_nonzero=%d missing_inputs=%d dll_exceptions=%ld first_rva=0x%llx item_records=%ld max_items=%d cam=%d\n",
           neutral, first, last, nbad, missing, (long) nexc, (unsigned long long) exc_rva, nitems, maxit, camera_on);
    return 0;
}
