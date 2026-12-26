// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_guard.c -- the exported MTB v2 API of melee_core.dll and everything that must survive
 * mtb_reset. Compiled WITHOUT the game's flags and NOT renamed into the rollback sections.
 *
 * 1. The arena: 96 MB reserved once per process at 0x80000000 or above and below 4 GB
 *    (PROBE_LOG.md row 12; WINDOWS_BUILD.md "La arena"), by VirtualAlloc at fixed addresses
 *    and then VirtualAlloc2 with LowestStartingAddress = 0x80000000.
 * 2. The reset: the port groups the decomp's statics for its netplay rollback between
 *    __melee_data_start/__melee_data_end and __melee_bss_start/__melee_bss_end
 *    (src/pc/melee_state_pe.c, tools/pe_snapshot_compile.py). The build also renames there the
 *    game objects the port leaves out (audio, video, devcom...), the port's C objects and the
 *    game side of this DLL. The first mtb_init copies both ranges BEFORE any game code runs;
 *    mtb_reset copies them back, zeroes the used arena and empties the file cache. That is the
 *    state of a freshly loaded DLL, which is what a reload of the mod needs (the native DLL is
 *    not unloaded with the mod's AssemblyLoadContext).
 * 3. The fault guard (CONTRACT.md, Lifecycle, "Fallo del invitado"): every call that runs game
 *    code is bracketed by __builtin_setjmp. OSPanic and abort are wrapped at link time
 *    (--wrap) and a vectored exception handler catches hardware exceptions on the calling
 *    thread; all three jump back and the call returns MTB_E_PANIC / MTB_E_CRASH instead of
 *    terminating the host. The engine is then faulted until mtb_reset.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <math.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define MTB_BUILD 1
#include "mtb_internal.h"

#define ARENA_BYTES (96u * 1024u * 1024u) /* the port's default mem1Size */
#define ARENA_FLOOR 0x80000000ull         /* below this the game treats an address as ARAM */
#define LIMIT_4G 0x100000000ull
#define HEAP_FLOOR 0x01000000ull          /* PC_IS_ARAM_ADDR in file_cache.cpp */
#define ARAM_BYTES (16u * 1024u * 1024u)

/* The port's rollback markers (src/pc/melee_state_pe.c). */
extern char __melee_data_start[], __melee_data_end[];
extern char __melee_bss_start[], __melee_bss_end[];
/* Two statics that MUST be inside the restored ranges (only their addresses are used):
 * the allocator's OSBaseAddress (osalloc.c) and the game's pad status (controller.c). */
extern uintptr_t OSBaseAddress;
extern unsigned char HSD_PadGameStatus[];

/* Everything here survives mtb_reset. Global (not static) so that the build can check with nm
 * that it lies OUTSIDE the restored ranges. */
struct MtbKeep {
    uint32_t generation;
    int verbose;
    int dirty;   /* game code ran since the last restore */
    int faulted; /* a guarded call faulted; only mtb_reset helps */
    int32_t fault_code;
    char last_error[1024];
    char files_env[1100];
    unsigned char* arena;
    const char* arena_via;
    int snap_taken;
    unsigned char* snap_data;
    size_t snap_data_len;
    unsigned char* snap_bss;
    size_t snap_bss_len;
    unsigned char* aram;
    unsigned long aram_calls;
    void* veh;
    uintptr_t image_lo;
    uintptr_t image_hi;
    volatile LONG in_call;
    DWORD call_thread;
    void* jmp[5];
};
struct MtbKeep mtbg_keep = { .generation = 1, .verbose = 1 };
#define K mtbg_keep

/* v2: the protocol version the host declared with mtb_handshake. Persistent (outside the
 * restored ranges, like mtbg_keep): a reset does not undo the handshake. */
uint32_t mtbg_host_version;

unsigned char* mtbg_arena_base(void) { return K.arena; }
size_t mtbg_arena_size(void) { return K.arena != NULL ? ARENA_BYTES : 0; }
/* agent:pose-pure: lets the pose read bound a scan (ft_data->x48_items) without risking a fault.
 * A query only: writes nothing but its own stack. */
int mtbg_readable(const void* p, size_t n)
{
    const unsigned char* a = (const unsigned char*) p;
    MEMORY_BASIC_INFORMATION mbi;
    if (a == NULL) {
        return 0;
    }
    if (K.arena != NULL && a >= K.arena && a + n <= K.arena + ARENA_BYTES) {
        return 1;
    }
    if (VirtualQuery(a, &mbi, sizeof mbi) != sizeof mbi || mbi.State != MEM_COMMIT ||
        (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) != 0) {
        return 0;
    }
    return a + n <= (const unsigned char*) mbi.BaseAddress + mbi.RegionSize;
}
int mtbg_verbose(void) { return K.verbose; }

void mtbg_log(const char* fmt, ...)
{
    va_list ap;
    if (!K.verbose) {
        return;
    }
    va_start(ap, fmt);
    vfprintf(stderr, fmt, ap);
    va_end(ap);
    fflush(stderr);
}

/* ---- the contract's aurora_aram_base: a real buffer, never NULL nor a no-op ------------ */
/* v2.23 (agent:engine-details): a static buffer, not calloc. audio.c keeps this pointer in the rollback image (s_aram):
 * at the DLL's fixed image base it is the same address in every process (docs/ENGINE_STATE_HASH.md 3.4). It is defined in
 * mtb_details.c, in its own uninitialized section .mtbaram, which the linker places after .mlb (no static of the game
 * moves); outside the restored ranges like mtbg_keep (build.sh step 6 checks); mtb_reset zeroes it as before. */
extern unsigned char mtbg_aram[];
unsigned char* aurora_aram_base(void)
{
    K.aram_calls++;
    if (K.aram == NULL) {
        K.aram = mtbg_aram;
    }
    return K.aram;
}

/* ---- arena ----------------------------------------------------------------------------- */
static int fits(const void* p)
{
    uintptr_t a = (uintptr_t) p;
    return a >= ARENA_FLOOR && (unsigned long long) a + ARENA_BYTES <= LIMIT_4G;
}

typedef PVOID(WINAPI* VirtualAlloc2_fn)(HANDLE, PVOID, SIZE_T, ULONG, ULONG,
                                        MEM_EXTENDED_PARAMETER*, ULONG);

static int arena_reserve(void)
{
    static const uintptr_t candidates[] = {
        0x80000000u, 0x90000000u, 0xA0000000u, 0xB0000000u,
        0xC0000000u, 0xD0000000u, 0xE0000000u, 0xF0000000u,
    };
    size_t i;
    void* p = NULL;

    if (K.arena != NULL) {
        return 1;
    }
    for (i = 0; i < sizeof candidates / sizeof candidates[0] && p == NULL; i++) {
        p = VirtualAlloc((void*) candidates[i], ARENA_BYTES, MEM_RESERVE | MEM_COMMIT,
                         PAGE_READWRITE);
        if (p != NULL && !fits(p)) {
            VirtualFree(p, 0, MEM_RELEASE);
            p = NULL;
        }
        if (p != NULL) {
            K.arena_via = "VirtualAlloc (fixed address)";
        }
    }
    if (p == NULL) {
        HMODULE kb = GetModuleHandleA("kernelbase.dll");
        VirtualAlloc2_fn fn =
            kb ? (VirtualAlloc2_fn) (void*) GetProcAddress(kb, "VirtualAlloc2") : NULL;
        if (fn != NULL) {
            MEM_ADDRESS_REQUIREMENTS req;
            MEM_EXTENDED_PARAMETER param;
            memset(&req, 0, sizeof req);
            memset(&param, 0, sizeof param);
            req.LowestStartingAddress = (PVOID) (uintptr_t) ARENA_FLOOR;
            req.HighestEndingAddress = (PVOID) (uintptr_t) 0xFFFFFFFFu;
            param.Type = MemExtendedParameterAddressRequirements;
            param.Pointer = &req;
            p = fn(GetCurrentProcess(), NULL, ARENA_BYTES, MEM_RESERVE | MEM_COMMIT,
                   PAGE_READWRITE, &param, 1);
            if (p != NULL && !fits(p)) {
                VirtualFree(p, 0, MEM_RELEASE);
                p = NULL;
            }
            if (p != NULL) {
                K.arena_via = "VirtualAlloc2 (LowestStartingAddress 0x80000000)";
            }
        }
    }
    if (p == NULL) {
        return 0;
    }
    K.arena = (unsigned char*) p;
    mtbg_log("[mtb] arena reserved: %p .. %p (%u MB) via %s\n", p,
             (void*) ((unsigned char*) p + ARENA_BYTES), ARENA_BYTES >> 20, K.arena_via);
    return 1;
}

/* ---- snapshot of the game's statics ---------------------------------------------------- */
static int in_ranges(const void* p)
{
    const char* c = (const char*) p;
    return (c >= __melee_data_start && c < __melee_data_end) ||
           (c >= __melee_bss_start && c < __melee_bss_end);
}

static int32_t snapshot_take(void)
{
    if (K.snap_taken) {
        return MTB_OK;
    }
    /* Self-check: the persistent state and the file cache must NOT be inside, the game's
     * statics must be. */
    if (in_ranges(&mtbg_keep) || !in_ranges(&OSBaseAddress) || !in_ranges(&HSD_PadGameStatus) ||
        (uintptr_t) __melee_data_end <= (uintptr_t) __melee_data_start ||
        (uintptr_t) __melee_bss_end <= (uintptr_t) __melee_bss_start)
    {
        snprintf(K.last_error, sizeof K.last_error,
                 "snapshot self-check failed: keep %p, data %p..%p, bss %p..%p",
                 (void*) &mtbg_keep, (void*) __melee_data_start, (void*) __melee_data_end,
                 (void*) __melee_bss_start, (void*) __melee_bss_end);
        return MTB_E_INTERNAL;
    }
    K.snap_data_len = (size_t) (__melee_data_end - __melee_data_start);
    K.snap_bss_len = (size_t) (__melee_bss_end - __melee_bss_start);
    K.snap_data = (unsigned char*) malloc(K.snap_data_len);
    K.snap_bss = (unsigned char*) malloc(K.snap_bss_len);
    if (K.snap_data == NULL || K.snap_bss == NULL) {
        return MTB_E_INTERNAL;
    }
    memcpy(K.snap_data, __melee_data_start, K.snap_data_len);
    memcpy(K.snap_bss, __melee_bss_start, K.snap_bss_len);
    K.snap_taken = 1;
    mtbg_log("[mtb] snapshot of the game's statics: data %llu B, bss %llu B\n",
             (unsigned long long) K.snap_data_len, (unsigned long long) K.snap_bss_len);
    return MTB_OK;
}

/* ---- fault guard ----------------------------------------------------------------------- */
static int in_guarded_call(void)
{
    return K.in_call && GetCurrentThreadId() == K.call_thread;
}

static void __attribute__((noreturn, noinline)) fault_jump(int32_t code)
{
    K.fault_code = code;
    __builtin_longjmp(K.jmp, 1);
}

static void __attribute__((noreturn, noinline, used)) veh_trampoline(void)
{
    __builtin_longjmp(K.jmp, 1);
}

void __real_abort(void) __attribute__((noreturn));
void __wrap_abort(void)
{
    if (in_guarded_call()) {
        if (K.last_error[0] == '\0') {
            snprintf(K.last_error, sizeof K.last_error, "abort() called inside the game");
        }
        fprintf(stderr, "[mtb] %s\n", K.last_error);
        fflush(stderr);
        fault_jump(MTB_E_PANIC);
    }
    __real_abort();
}

/* Same output as the port's OSPanic (src/pc/os.c), then back to the guarded call. */
void __wrap_OSPanic(const char* file, int line, const char* msg, ...)
{
    va_list ap;
    int n = snprintf(K.last_error, sizeof K.last_error, "PANIC %s:%d: ", file ? file : "?", line);
    if (n < 0 || n >= (int) sizeof K.last_error) {
        n = 0;
    }
    va_start(ap, msg);
    vsnprintf(K.last_error + n, sizeof K.last_error - (size_t) n, msg ? msg : "", ap);
    va_end(ap);
    fprintf(stderr, "%s\n", K.last_error);
    fflush(stderr);
    if (in_guarded_call()) {
        fault_jump(MTB_E_PANIC);
    }
    __real_abort();
}

static LONG CALLBACK mtb_veh(EXCEPTION_POINTERS* ep)
{
    DWORD code = ep->ExceptionRecord->ExceptionCode;
    uintptr_t at = (uintptr_t) ep->ExceptionRecord->ExceptionAddress;
    CONTEXT* c = ep->ContextRecord;
    char extra[96] = "";

    if (!in_guarded_call()) {
        return EXCEPTION_CONTINUE_SEARCH;
    }
    switch (code) {
    case EXCEPTION_ACCESS_VIOLATION:
    case EXCEPTION_IN_PAGE_ERROR:
    case EXCEPTION_ILLEGAL_INSTRUCTION:
    case EXCEPTION_PRIV_INSTRUCTION:
    case EXCEPTION_INT_DIVIDE_BY_ZERO:
    case EXCEPTION_INT_OVERFLOW:
    case EXCEPTION_ARRAY_BOUNDS_EXCEEDED:
    case EXCEPTION_DATATYPE_MISALIGNMENT:
        break;
    default:
        return EXCEPTION_CONTINUE_SEARCH; /* guard pages, C++/CLR exceptions, breakpoints */
    }
    if (code == EXCEPTION_ACCESS_VIOLATION && ep->ExceptionRecord->NumberParameters >= 2) {
        snprintf(extra, sizeof extra, ", %s address %p",
                 ep->ExceptionRecord->ExceptionInformation[0] == 1 ? "writing" :
                 ep->ExceptionRecord->ExceptionInformation[0] == 8 ? "executing" : "reading",
                 (void*) ep->ExceptionRecord->ExceptionInformation[1]);
    }
    if (at >= K.image_lo && at < K.image_hi) {
        snprintf(K.last_error, sizeof K.last_error,
                 "EXCEPTION 0x%08lX at melee_core.dll+0x%llx%s", (unsigned long) code,
                 (unsigned long long) (at - K.image_lo), extra);
    } else {
        snprintf(K.last_error, sizeof K.last_error, "EXCEPTION 0x%08lX at %p (outside melee_core.dll)%s",
                 (unsigned long) code, (void*) at, extra);
    }
    fprintf(stderr, "[mtb] %s\n", K.last_error);
    fflush(stderr);
    K.fault_code = MTB_E_CRASH;
    /* Resume in the trampoline on the same stack, below the faulting frame, aligned as at a
     * function entry; it longjmps to the guarded call, whose frame is above. */
    c->Rsp = ((c->Rsp - 512) & ~(DWORD64) 15) - 8;
    c->Rip = (DWORD64) (uintptr_t) &veh_trampoline;
    return EXCEPTION_CONTINUE_EXECUTION;
}

typedef int32_t (*guarded_fn)(void* ctx);

static int32_t __attribute__((noinline)) guarded(guarded_fn fn, void* ctx)
{
    int32_t r;
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    if (K.in_call) {
        return MTB_E_STATE; /* re-entrant call */
    }
    K.call_thread = GetCurrentThreadId();
    if (__builtin_setjmp(K.jmp)) {
        K.in_call = 0;
        K.faulted = 1;
        K.dirty = 1;
        if (K.fault_code == MTB_E_PANIC && mtbo_arena_exhausted()) {
            /* v2: the panic was HSD_MemAlloc finding the arena empty (memory.c:23). */
            char was[sizeof K.last_error];
            memcpy(was, K.last_error, sizeof was);
            snprintf(K.last_error, sizeof K.last_error, "ARENA exhausted (%u B used): %s",
                     (unsigned) mtbo_arena_used(), was);
            K.fault_code = MTB_E_ARENA;
        }
        return K.fault_code;
    }
    K.in_call = 1;
    r = fn(ctx);
    K.in_call = 0;
    return r;
}

/* v2.9 (agent:w1-sounds): the same guard for exports that live in another file (mtb_audio_api.c). */
int32_t mtbg_guarded(int32_t (*fn)(void*), void* ctx);
int32_t mtbg_guarded(int32_t (*fn)(void*), void* ctx)
{
    return guarded(fn, ctx);
}

BOOL WINAPI DllMain(HINSTANCE h, DWORD reason, LPVOID reserved)
{
    (void) reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        const IMAGE_DOS_HEADER* dos = (const IMAGE_DOS_HEADER*) h;
        const IMAGE_NT_HEADERS* nt = (const IMAGE_NT_HEADERS*) ((const char*) h + dos->e_lfanew);
        K.image_lo = (uintptr_t) h;
        K.image_hi = (uintptr_t) h + nt->OptionalHeader.SizeOfImage;
    } else if (reason == DLL_PROCESS_DETACH && K.veh != NULL) {
        RemoveVectoredExceptionHandler(K.veh);
        K.veh = NULL;
    }
    return TRUE;
}

/* ---- the API --------------------------------------------------------------------------- */
MTB_API int32_t mtb_abi(MtbAbi* out)
{
    if (out == NULL) {
        return MTB_E_ARG;
    }
    out->magic = MTB_MAGIC;
    out->version = MTB_VERSION;
    out->units_id = MTB_UNITS_ID;
    out->abi_size = (uint32_t) sizeof(MtbAbi);
    out->pad_size = (uint32_t) sizeof(MtbPad);
    out->state_size = (uint32_t) sizeof(MtbFighterState);
    out->max_verts = MTB_MAX_VERTS;
    out->max_lines = MTB_MAX_LINES;
    return MTB_OK;
}

static int file_exists(const char* dir, const char* name)
{
    char path[1200];
    DWORD a;
    snprintf(path, sizeof path, "%s\\%s", dir, name);
    a = GetFileAttributesA(path);
    return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

static int32_t call_boot(void* ctx)
{
    (void) ctx;
    return mtbi_boot();
}

MTB_API int32_t mtb_init(const char* files_dir)
{
    void* probe;
    uintptr_t heap_at;
    int32_t r;
    if (mtbg_host_version != MTB_VERSION) {
        return MTB_E_VERSION; /* v2: a host that did not declare version 2 is refused */
    }

    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    if (K.dirty || K.in_call) {
        return MTB_E_STATE;
    }
    if (files_dir == NULL || files_dir[0] == '\0' || strlen(files_dir) >= 1024) {
        return MTB_E_ARG;
    }
    if (!file_exists(files_dir, "LbRb.dat") || !file_exists(files_dir, "PlCo.dat")) {
        return MTB_E_FILES; /* PROBE_LOG.md row 8: without LbRb.dat the game dies later */
    }
    /* WINDOWS_BUILD.md failure 5: a heap below 16 MB makes the file cache keep zeros. */
    probe = malloc(149 * 1024);
    heap_at = (uintptr_t) probe;
    free(probe);
    if (heap_at < HEAP_FLOOR) {
        return MTB_E_HEAP_LOW;
    }
    if (!arena_reserve()) {
        return MTB_E_ARENA;
    }
    if (K.veh == NULL) {
        K.veh = AddVectoredExceptionHandler(1, mtb_veh);
    }
    r = snapshot_take();
    if (r != MTB_OK) {
        return r;
    }
    /* The port reads MELEE_FILES_DIR with getenv at every load (file_cache.cpp,
     * resolve_loose_path). msvcrt copied the environment when it loaded, so the host cannot
     * set it (WINDOWS_BUILD.md failure 7): _putenv writes msvcrt's copy. The buffer is
     * persistent in case the CRT keeps the pointer. No prewarm thread, ever. */
    snprintf(K.files_env, sizeof K.files_env, "MELEE_FILES_DIR=%s", files_dir);
    _putenv(K.files_env);
    _putenv("MELEE_PREWARM=0");
    K.dirty = 1;
    K.last_error[0] = '\0';
    mtbg_log("[mtb] init: files %s; heap probe at %#llx; generation %u\n", files_dir,
             (unsigned long long) heap_at, (unsigned) K.generation);
    return guarded(call_boot, NULL);
}

MTB_API int32_t mtb_reset(void)
{
    uint32_t used;
    if (K.in_call) {
        return MTB_E_STATE;
    }
    if (!K.dirty && !K.faulted) {
        return MTB_OK; /* nothing ran since the last restore: idempotent, same generation */
    }
    used = mtbo_arena_used(); /* read before the restore puts the bump pointer back */
    mtb_fc_clear();
    if (K.arena != NULL) {
        memset(K.arena, 0, used <= ARENA_BYTES ? used : ARENA_BYTES);
    }
    if (K.aram != NULL) {
        memset(K.aram, 0, ARAM_BYTES);
    }
    if (K.snap_taken) {
        memcpy(__melee_data_start, K.snap_data, K.snap_data_len);
        memcpy(__melee_bss_start, K.snap_bss, K.snap_bss_len);
    }
    K.dirty = 0;
    K.faulted = 0;
    K.fault_code = 0;
    K.last_error[0] = '\0';
    K.generation++;
    mtbg_log("[mtb] reset: %u B of arena zeroed, statics restored, generation %u\n",
             (unsigned) used, (unsigned) K.generation);
    return MTB_OK;
}

struct coll_args {
    const float* verts;
    int32_t nverts;
    const int32_t* lines;
    int32_t nlines;
};

static int32_t call_coll(void* ctx)
{
    struct coll_args* a = (struct coll_args*) ctx;
    return mtbi_load_collision(a->verts, a->nverts, a->lines, a->nlines);
}

MTB_API int32_t mtb_load_collision(const float* verts, int32_t nverts, const int32_t* lines,
                                   int32_t nlines)
{
    struct coll_args a = { verts, nverts, lines, nlines };
    return guarded(call_coll, &a);
}

/* v2.7 (agent:w1-collision): the multi-joint collision (mtb.h "collision (v2.7)"). */
struct coll_ex_args {
    const float* verts;
    int32_t nverts;
    const int32_t* lines;
    int32_t nlines;
    const MtbCollJoint* joints;
    int32_t njoints;
    const int32_t* ranges;
};

static int32_t call_coll_ex(void* ctx)
{
    struct coll_ex_args* a = (struct coll_ex_args*) ctx;
    return mtbi_load_collision_ex(a->verts, a->nverts, a->lines, a->nlines, a->joints, a->njoints, a->ranges);
}

MTB_API int32_t mtb_load_collision_ex(const float* verts, int32_t nverts, const int32_t* lines, int32_t nlines,
                                      const MtbCollJoint* joints, int32_t njoints, const int32_t* group_ranges)
{
    struct coll_ex_args a = { verts, nverts, lines, nlines, joints, njoints, group_ranges };
    return guarded(call_coll_ex, &a);
}

struct cstat_args {
    uint32_t* out;
    int32_t n;
};

static int32_t call_cstats(void* ctx)
{
    struct cstat_args* a = (struct cstat_args*) ctx;
    return mtbi_coll_stats(a->out, a->n);
}

/* attempt 3 (agent:w1-collision): counters of the collision piece (mtb.h MTB_CSTAT_*). */
MTB_API int32_t mtb_debug_collision_stats(uint32_t* out, int32_t n)
{
    struct cstat_args a = { out, n };
    if (n < 0 || (n > 0 && out == NULL)) {
        return MTB_E_ARG;
    }
    return guarded(call_cstats, &a);
}

struct create_args {
    int32_t ckind;
    float x, y, facing;
};

static int32_t call_create(void* ctx)
{
    struct create_args* a = (struct create_args*) ctx;
    return mtbi_create(a->ckind, a->x, a->y, a->facing);
}

MTB_API int32_t mtb_create_fighter_ex(int32_t ckind, float x, float y, float facing)
{
    struct create_args a = { ckind, x, y, facing };
    return guarded(call_create, &a);
}

MTB_API int32_t mtb_create_fighter(int32_t ckind, float x, float y)
{
    return mtb_create_fighter_ex(ckind, x, y, 0.0F);
}

static int32_t call_step(void* ctx)
{
    return mtbi_step((const MtbPad*) ctx);
}

MTB_API int32_t mtb_step(const MtbPad* pad)
{
    if (pad == NULL) {
        return MTB_E_ARG;
    }
    return guarded(call_step, (void*) pad);
}

static int32_t call_read(void* ctx)
{
    return mtbi_read((MtbFighterState*) ctx);
}

MTB_API int32_t mtb_read_state(MtbFighterState* out)
{
    int32_t r;
    if (out == NULL) {
        return MTB_E_ARG;
    }
    memset(out, 0, sizeof *out);
    out->char_kind = -1;
    out->floor_line = -1;
    r = K.faulted ? MTB_E_FAULTED : guarded(call_read, out);
    out->magic = MTB_MAGIC;
    out->version = MTB_VERSION;
    out->size = (uint32_t) sizeof *out;
    out->units_id = MTB_UNITS_ID;
    out->generation = K.generation;
    if (K.faulted) {
        out->flags |= MTB_FLAG_FAULTED;
    }
    return r;
}

MTB_API int32_t mtb_last_error(char* buf, int32_t cap)
{
    int32_t n = (int32_t) strlen(K.last_error);
    if (buf != NULL && cap > 0) {
        int32_t m = n < cap - 1 ? n : cap - 1;
        memcpy(buf, K.last_error, (size_t) m);
        buf[m] = '\0';
    }
    return n;
}

MTB_API int32_t mtb_set_verbose(int32_t level)
{
    K.verbose = level != 0;
    return MTB_OK;
}

static int32_t call_fault(void* ctx)
{
    return mtbi_debug_fault(*(int32_t*) ctx);
}

MTB_API int32_t mtb_debug_fault(int32_t kind)
{
    if (!K.dirty) {
        return MTB_E_STATE;
    }
    return guarded(call_fault, &kind);
}

MTB_API int32_t mtb_debug_stub_report(void)
{
    mtb_stub_report();
    fprintf(stderr, "[mtb] aurora_aram_base calls: %lu; file cache: %llu B\n", K.aram_calls,
            (unsigned long long) mtb_fc_bytes());
    return MTB_OK;
}

/* ---- MTB v2 -------------------------------------------------------------------------- */

/* --wrap=OSReport: the game's and the port's OSReport (the "[FileCache]" lines among them)
 * obey mtb_set_verbose. The output itself is the port's (OSVReport, src/pc/os.c). */
void OSVReport(const char* msg, va_list list);
void __wrap_OSReport(const char* msg, ...)
{
    va_list ap;
    if (!K.verbose) {
        return;
    }
    va_start(ap, msg);
    OSVReport(msg, ap);
    va_end(ap);
}

MTB_API int32_t mtb_abi_v2(MtbAbiV2* out)
{
    if (out == NULL) {
        return MTB_E_ARG;
    }
    memset(out, 0, sizeof *out);
    out->magic = MTB_MAGIC;
    out->version = MTB_VERSION;
    out->size = (uint32_t) sizeof(MtbAbiV2);
    out->item_size = (uint32_t) sizeof(MtbItemState);
    out->max_slots = MTB_MAX_SLOTS;
    out->state_size = (uint32_t) sizeof(MtbFighterState);
    out->reserved0 = MTB_VERSION_MINOR; /* v2.4: the minor version (mtb.h) */
    return MTB_OK;
}

MTB_API int32_t mtb_handshake(uint32_t host_version)
{
    if (host_version != MTB_VERSION) {
        mtbg_host_version = 0;
        mtbg_log("[mtb] handshake refused: host speaks MTB v%u, this DLL is v%u\n",
                 (unsigned) host_version, (unsigned) MTB_VERSION);
        return MTB_E_VERSION;
    }
    mtbg_host_version = host_version;
    return MTB_OK;
}

struct slot_args {
    int32_t slot, ckind;
    float x, y, facing;
};

static int32_t call_set_slot(void* ctx)
{
    struct slot_args* a = (struct slot_args*) ctx;
    return mtbi_set_slot(a->slot, a->ckind, a->x, a->y, a->facing);
}

MTB_API int32_t mtb_set_slot(int32_t slot, int32_t ckind, float x, float y, float facing)
{
    struct slot_args a = { slot, ckind, x, y, facing };
    return guarded(call_set_slot, &a);
}

static int32_t call_create_all(void* ctx)
{
    (void) ctx;
    return mtbi_create_all();
}

MTB_API int32_t mtb_create_fighters(void)
{
    return guarded(call_create_all, NULL);
}

struct pads_args {
    const MtbPad* pads;
    int32_t n;
};

static int32_t call_step_pads(void* ctx)
{
    struct pads_args* a = (struct pads_args*) ctx;
    return mtbi_step_pads(a->pads, a->n);
}

MTB_API int32_t mtb_step_pads(const MtbPad* pads, int32_t npads)
{
    struct pads_args a = { pads, npads };
    if (pads == NULL || npads < 1 || npads > MTB_MAX_SLOTS) {
        return MTB_E_ARG;
    }
    return guarded(call_step_pads, &a);
}

struct read_args {
    int32_t slot;
    MtbFighterState* out;
};

static int32_t call_read_slot(void* ctx)
{
    struct read_args* a = (struct read_args*) ctx;
    return mtbi_read_slot(a->slot, a->out);
}

MTB_API int32_t mtb_read_state_slot(int32_t slot, MtbFighterState* out)
{
    struct read_args a = { slot, out };
    int32_t r;
    if (out == NULL) {
        return MTB_E_ARG;
    }
    memset(out, 0, sizeof *out);
    out->char_kind = -1;
    out->floor_line = -1;
    r = K.faulted ? MTB_E_FAULTED : guarded(call_read_slot, &a);
    out->magic = MTB_MAGIC;
    out->version = MTB_VERSION;
    out->size = (uint32_t) sizeof *out;
    out->units_id = MTB_UNITS_ID;
    out->generation = K.generation;
    if (K.faulted) {
        out->flags |= MTB_FLAG_FAULTED;
    }
    return r;
}

struct items_args {
    MtbItemState* out;
    int32_t cap;
};

static int32_t call_items(void* ctx)
{
    struct items_args* a = (struct items_args*) ctx;
    return mtbi_read_items(a->out, a->cap);
}

MTB_API int32_t mtb_read_items(MtbItemState* out, int32_t cap)
{
    struct items_args a = { out, cap };
    if (cap < 0) {
        return MTB_E_ARG;
    }
    if (out == NULL) {
        a.cap = 0;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_items, &a);
}

static int32_t call_set_seed(void* ctx)
{
    return mtbi_set_seed(*(uint32_t*) ctx);
}

MTB_API int32_t mtb_set_rng_seed(uint32_t seed)
{
    return guarded(call_set_seed, &seed);
}

struct seed_args {
    int32_t which;
    uint32_t* out;
};

static int32_t call_get_seed(void* ctx)
{
    struct seed_args* a = (struct seed_args*) ctx;
    return mtbi_get_seed(a->which, a->out);
}

MTB_API int32_t mtb_get_rng_seed(int32_t which, uint32_t* out)
{
    struct seed_args a = { which, out };
    if (out == NULL) {
        return MTB_E_ARG;
    }
    return guarded(call_get_seed, &a);
}

/* ---- MTB v2.1 pose channel (agent:renderer-3d; mtb.h "v2.1") ---- */
struct pose_args {
    int32_t src;
    int32_t id;
    uint32_t what;
    void* buf;
    int32_t cap;
};

static int32_t call_pose(void* ctx)
{
    struct pose_args* a = (struct pose_args*) ctx;
    return mtbi_read_pose(a->src, a->id, a->what, a->buf, a->cap);
}

static int32_t pose_entry(int32_t src, int32_t id, uint32_t what, void* buf, int32_t cap)
{
    struct pose_args a = { src, id, what, buf, cap };
    if (cap < 0) {
        return MTB_E_ARG;
    }
    if (buf == NULL) {
        a.cap = 0;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_pose, &a);
}

MTB_API int32_t mtb_read_pose(int32_t slot, uint32_t what, void* buf, int32_t cap)
{
    return pose_entry(MTB_POSE_SRC_FIGHTER, slot, what, buf, cap);
}

MTB_API int32_t mtb_read_item_pose(uint32_t uid, uint32_t what, void* buf, int32_t cap)
{
    return pose_entry(MTB_POSE_SRC_ITEM, (int32_t) uid, what, buf, cap);
}

/* ---- MTB v2.2 stage points (agent:engine-crowdsfx; mtb.h "v2.2") ---- */
struct stage_args {
    const MtbStagePoint* pts;
    int32_t n;
};

static int32_t call_stage(void* ctx)
{
    struct stage_args* a = (struct stage_args*) ctx;
    return mtbi_set_stage_points(a->pts, a->n);
}

MTB_API int32_t mtb_set_stage_points(const MtbStagePoint* pts, int32_t n)
{
    struct stage_args a = { pts, n };
    if (n < 0 || n > MTB_MAX_STAGE_POINTS || (n > 0 && pts == NULL)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_stage, &a);
}

/* v2.3 (agent:engine-residuals-2): the match camera. */
static int32_t call_set_cam(void* ctx)
{
    return mtbi_set_stage_camera((const MtbStageCamera*) ctx);
}

MTB_API int32_t mtb_set_stage_camera(const MtbStageCamera* cam)
{
    if (cam != NULL && cam->size != sizeof(MtbStageCamera)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_set_cam, (void*) cam);
}

static int32_t call_read_cam(void* ctx)
{
    return mtbi_read_camera((MtbCameraState*) ctx);
}

MTB_API int32_t mtb_read_camera(MtbCameraState* out)
{
    if (out == NULL) {
        return MTB_E_ARG;
    }
    if (out->size != sizeof(MtbCameraState)) { /* v2.4: the caller's buffer size, nothing written otherwise */
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_cam, out);
}

static int32_t call_read_off(void* ctx)
{
    (void) ctx;
    return mtbi_read_camera_offscreen();
}

MTB_API int32_t mtb_read_camera_offscreen(void)
{
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_off, NULL);
}


/* v2.25: guarded additive host visibility input. */
_Static_assert(sizeof(MtbHostView) == 128, "MtbHostView layout");
_Static_assert(offsetof(MtbHostView, boxes) == 32, "MtbHostView boxes");
static int32_t call_host_view(void* ctx) { return mtbi_set_host_view((const MtbHostView*) ctx); }
MTB_API int32_t mtb_set_host_view(const MtbHostView* view)
{
    MtbHostView copy;
    if (K.faulted) return MTB_E_FAULTED;
    if (view == NULL || view->size != sizeof(MtbHostView)) return MTB_E_ARG;
    copy = *view;
    if (copy.mode > 2 || copy.valid_mask & ~15u || copy.reserved) return MTB_E_ARG;
    return guarded(call_host_view, &copy);
}
static int32_t call_host_offscreen(void* ctx) { (void) ctx; return mtbi_read_host_offscreen(); }
MTB_API int32_t mtb_read_host_offscreen(void)
{
    if (K.faulted) return MTB_E_FAULTED;
    return guarded(call_host_offscreen, NULL);
}

/* v2.5 (agent:draw-effects-step): the draw-effects step of mtb_step (mtb.h). */
static int32_t call_set_dfx(void* ctx)
{
    return mtbi_set_draw_effects(*(const int32_t*) ctx);
}

MTB_API int32_t mtb_set_draw_effects(int32_t mode)
{
    if (mode < -1 || mode > 1) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_set_dfx, &mode);
}

/* ==== hit bridge (v2.6) ==== agent:w1-hit-bridge (mtb.h "hit bridge (v2.6)"; the game side is mtb_hit.c) */
struct hitbox_args {
    int32_t item; /* 0 fighter slot, 1 item uid */
    int32_t slot;
    uint32_t uid;
    MtbHitbox* out;
    int32_t cap;
};

static int32_t call_hitboxes(void* ctx)
{
    struct hitbox_args* a = (struct hitbox_args*) ctx;
    return a->item ? mtbi_read_item_hitboxes(a->uid, a->out, a->cap) : mtbi_read_hitboxes(a->slot, a->out, a->cap);
}

static int32_t hitbox_entry(int32_t item, int32_t slot, uint32_t uid, MtbHitbox* out, int32_t cap)
{
    struct hitbox_args a = { item, slot, uid, out, cap };
    if (cap < 0) {
        return MTB_E_ARG;
    }
    if (out == NULL) {
        a.cap = 0;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_hitboxes, &a);
}

/* v2.50 (agent:phantoms-unlimited): a pool handle (mtb.h "phantoms-unlimited (v2.50)" 1) */
#define MTB_GUARD_HANDLE(s) ((s) >= MTB_PHANTOM_HANDLE_BASE && (s) < MTB_PHANTOM_HANDLE_BASE + MTB_PHANTOM_POOL_MAX)

MTB_API int32_t mtb_read_hitboxes(int32_t slot, MtbHitbox* out, int32_t cap)
{
    if ((slot < 0 || slot >= MTB_ENGINE_SLOTS) && !MTB_GUARD_HANDLE(slot)) { /* v2.49 (row 63): a phantom (Kirby's spat star); v2.50: its handle */
        return MTB_E_SLOT;
    }
    return hitbox_entry(0, slot, 0, out, cap);
}

MTB_API int32_t mtb_read_item_hitboxes(uint32_t uid, MtbHitbox* out, int32_t cap)
{
    return hitbox_entry(1, 0, uid, out, cap);
}

static int32_t call_apply_hit(void* ctx)
{
    return mtbi_apply_hit((const MtbIncomingHit*) ctx);
}

MTB_API int32_t mtb_apply_hit(const MtbIncomingHit* hit)
{
    if (hit == NULL) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_apply_hit, (void*) hit);
}

static int32_t call_hit_stats(void* ctx)
{
    return mtbi_read_hit_stats((MtbHitStats*) ctx);
}

MTB_API int32_t mtb_read_hit_stats(MtbHitStats* out)
{
    if (out == NULL || out->size != sizeof(MtbHitStats)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_hit_stats, out);
}

/* ==== contact feedback (v2.42, agent:d2-contact-u06) ==== the same guard as the hit queue above. */
static int32_t call_notify_contact(void* ctx)
{
    return mtbi_notify_contact((const MtbContact*) ctx);
}

MTB_API int32_t mtb_notify_contact(const MtbContact* c)
{
    if (c == NULL) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_notify_contact, (void*) c);
}

static int32_t call_contact_stats(void* ctx)
{
    return mtbi_read_contact_stats((MtbContactStats*) ctx);
}

MTB_API int32_t mtb_read_contact_stats(MtbContactStats* out)
{
    if (out == NULL || out->size != sizeof(MtbContactStats)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_contact_stats, out);
}

static int32_t call_air_jump_refill(void* ctx)
{
    return mtbi_set_air_jump_refill(*(const uint32_t*) ctx);
}

MTB_API int32_t mtb_set_air_jump_refill(uint32_t slot_mask)
{
    uint32_t m = slot_mask;
    if (K.faulted) return MTB_E_FAULTED;
    return guarded(call_air_jump_refill, &m);
}

/* ==== NPC grabs, phantom victim and body block (v2.44, agent:d2b-grabs) ==== the same guard as the hit queue above. */
static int32_t call_phantom_create(void* ctx)
{
    return mtbi_phantom_create(*(const int32_t*) ctx);
}

MTB_API int32_t mtb_phantom_create(int32_t slot)
{
    int32_t s = slot;
    if ((slot < 0 || slot >= MTB_ENGINE_SLOTS) && !MTB_GUARD_HANDLE(slot)) { /* v2.49 (row 63): the engine-only slots 4..5 too; v2.50: a pool handle */
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_phantom_create, &s);
}

struct phantom_park_args { int32_t slot, force; };
static int32_t call_phantom_park(void* ctx)
{
    const struct phantom_park_args* a = ctx;
    return mtbi_phantom_park(a->slot, a->force);
}

MTB_API int32_t mtb_phantom_park(int32_t slot, int32_t force)
{
    struct phantom_park_args a = { slot, force != 0 };
    if ((slot < 0 || slot >= MTB_ENGINE_SLOTS) && !MTB_GUARD_HANDLE(slot)) { /* v2.49 (row 63); v2.50: a pool handle */
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_phantom_park, &a);
}

static int32_t call_grab_phantom(void* ctx)
{
    return mtbi_grab_phantom((const MtbGrab*) ctx);
}

MTB_API int32_t mtb_grab_phantom(const MtbGrab* g)
{
    if (g == NULL) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_grab_phantom, (void*) g);
}

struct read_grab_args { int32_t slot; MtbGrabState* out; };
static int32_t call_read_grab(void* ctx)
{
    const struct read_grab_args* a = ctx;
    return mtbi_read_grab(a->slot, a->out);
}

MTB_API int32_t mtb_read_grab(int32_t slot, MtbGrabState* out)
{
    struct read_grab_args a = { slot, out };
    if (out == NULL || out->size != sizeof(MtbGrabState)) {
        return MTB_E_ARG;
    }
    if ((slot < 0 || slot >= MTB_ENGINE_SLOTS) && !MTB_GUARD_HANDLE(slot)) { /* v2.49 (row 63): a phantom of slots 4..5; v2.50: a handle */
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_grab, &a);
}

struct set_bodies_args { const MtbBody* b; int32_t n; uint32_t mask; };
static int32_t call_set_bodies(void* ctx)
{
    const struct set_bodies_args* a = ctx;
    return mtbi_set_bodies(a->b, a->n, a->mask);
}

MTB_API int32_t mtb_set_bodies(const MtbBody* bodies, int32_t n, uint32_t slot_mask)
{
    struct set_bodies_args a = { bodies, n, slot_mask };
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_set_bodies, &a);
}

struct read_bodies_args { MtbBody* out; int32_t cap; };
static int32_t call_read_bodies(void* ctx)
{
    const struct read_bodies_args* a = ctx;
    return mtbi_read_bodies(a->out, a->cap);
}

MTB_API int32_t mtb_read_bodies(MtbBody* out, int32_t cap)
{
    struct read_bodies_args a = { out, cap };
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_bodies, &a);
}

static int32_t call_grab_stats(void* ctx)
{
    return mtbi_read_grab_stats((MtbGrabStats*) ctx);
}

MTB_API int32_t mtb_read_grab_stats(MtbGrabStats* out)
{
    if (out == NULL || out->size != sizeof(MtbGrabStats)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_grab_stats, out);
}

static int32_t call_contact_slots(void* ctx)
{
    return mtbi_set_contact_slots(*(const uint32_t*) ctx);
}

MTB_API int32_t mtb_set_contact_slots(uint32_t human_mask)
{
    uint32_t m = human_mask;
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_contact_slots, &m);
}

/* ==== nana (v2.8, agent:w1-nana; mtb.h "nana (v2.8)") ==== */
/* sub 0 IS mtb_read_pose / mtb_read_state_slot (the same entry, so the same bytes and codes); sub 1 goes through the
 * same guarded pose entry with src MTB_POSE_SRC_SUB (mtb_core.c pp_read_pose -> mtb_nana.c mtbn_partner). */
MTB_API int32_t mtb_read_pose_sub(int32_t slot, int32_t sub, uint32_t what, void* buf, int32_t cap)
{
    if (sub == MTB_SUB_MAIN) {
        return mtb_read_pose(slot, what, buf, cap);
    }
    if (sub != MTB_SUB_PARTNER) {
        return MTB_E_ARG;
    }
    return pose_entry(MTB_POSE_SRC_SUB, slot, what, buf, cap);
}

struct read_sub_args {
    int32_t slot;
    int32_t sub;
    MtbFighterState* out;
};

static int32_t call_read_state_sub(void* ctx)
{
    struct read_sub_args* a = (struct read_sub_args*) ctx;
    return mtbi_read_state_sub(a->slot, a->sub, a->out);
}

MTB_API int32_t mtb_read_state_sub(int32_t slot, int32_t sub, MtbFighterState* out)
{
    struct read_sub_args a = { slot, sub, out };
    int32_t r;
    if (sub == MTB_SUB_MAIN) {
        return mtb_read_state_slot(slot, out);
    }
    if (out == NULL || sub != MTB_SUB_PARTNER) {
        return MTB_E_ARG;
    }
    /* as mtb_read_state_slot: the header fields are filled whatever the outcome */
    memset(out, 0, sizeof *out);
    out->char_kind = -1;
    out->floor_line = -1;
    r = K.faulted ? MTB_E_FAULTED : guarded(call_read_state_sub, &a);
    out->magic = MTB_MAGIC;
    out->version = MTB_VERSION;
    out->size = (uint32_t) sizeof *out;
    out->units_id = MTB_UNITS_ID;
    out->generation = K.generation;
    if (K.faulted) {
        out->flags |= MTB_FLAG_FAULTED;
    }
    return r;
}

/* ==== effects (v2.10, agent:w1-effects; mtb.h): pure reads, each inside the fault guard ==== */
MTB_API int32_t mtb_fx_info(MtbFxInfo* out)
{
    if (out == NULL) {
        return MTB_E_ARG;
    }
    return mtbi_fx_info(out); /* writes *out only: no game code */
}

struct fx_args {
    void* out;
    int32_t cap;
    uint32_t uid;
    int32_t which;
};

static int32_t call_fx(void* ctx)
{
    struct fx_args* a = (struct fx_args*) ctx;
    switch (a->which) {
    case 0: return mtbi_read_particles((MtbParticle*) a->out, a->cap);
    case 1: return mtbi_read_effects((MtbEffect*) a->out, a->cap);
    case 2: return mtbi_read_effect_material(a->uid, (MtbFxMaterial*) a->out, a->cap);
    default: return mtbi_read_fx_banks((MtbFxBank*) a->out, a->cap);
    }
}

static int32_t fx_entry(int32_t which, uint32_t uid, void* out, int32_t cap)
{
    struct fx_args a = { out, cap, uid, which };
    if (cap < 0) {
        return MTB_E_ARG;
    }
    if (out == NULL) {
        a.cap = 0;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_fx, &a);
}

MTB_API int32_t mtb_read_particles(MtbParticle* out, int32_t cap) { return fx_entry(0, 0, out, cap); }
MTB_API int32_t mtb_read_effects(MtbEffect* out, int32_t cap) { return fx_entry(1, 0, out, cap); }
MTB_API int32_t mtb_read_effect_material(uint32_t uid, MtbFxMaterial* out, int32_t cap) { return fx_entry(2, uid, out, cap); }
MTB_API int32_t mtb_read_fx_banks(MtbFxBank* out, int32_t cap) { return fx_entry(3, 0, out, cap); }

MTB_API int32_t mtb_read_effect_pose(uint32_t uid, uint32_t what, void* buf, int32_t cap)
{
    return pose_entry(MTB_POSE_SRC_EFFECT, (int32_t) uid, what, buf, cap);
}

/* ==== accessory and chain links (v2.19, agent:grapple-links; mtb.h "accessory and chain links (v2.19)") ==== */
MTB_API int32_t mtb_read_accessory_pose(int32_t slot, uint32_t what, void* buf, int32_t cap)
{
    return pose_entry(MTB_POSE_SRC_ACCESSORY, slot, what, buf, cap);
}

struct link_pose_args {
    uint32_t uid;
    int32_t link;
    uint32_t what;
    void* buf;
    int32_t cap;
};

static int32_t call_link_pose(void* ctx)
{
    struct link_pose_args* a = (struct link_pose_args*) ctx;
    return mtbi_read_link_pose(a->uid, a->link, a->what, a->buf, a->cap);
}

MTB_API int32_t mtb_read_link_pose(uint32_t uid, int32_t link, uint32_t what, void* buf, int32_t cap)
{
    struct link_pose_args a = { uid, link, what, buf, cap };
    if (cap < 0) {
        return MTB_E_ARG;
    }
    if (buf == NULL) {
        a.cap = 0;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_link_pose, &a);
}

static int32_t call_count_links(void* ctx)
{
    return mtbi_count_item_links(*(const uint32_t*) ctx);
}

MTB_API int32_t mtb_count_item_links(uint32_t uid)
{
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_count_links, &uid);
}

/* ==== draw state (v2.21, agent:renderer-2; mtb.h "draw state (v2.21)") ==== */
struct draw_state_args {
    int32_t src;
    int32_t id;
    int32_t link;
    void* buf;
    int32_t cap;
};

static int32_t call_draw_state(void* ctx)
{
    struct draw_state_args* a = (struct draw_state_args*) ctx;
    return mtbi_read_draw_state(a->src, a->id, a->link, a->buf, a->cap);
}

MTB_API int32_t mtb_read_draw_state(int32_t source, uint32_t id, int32_t link, void* buf, int32_t cap)
{
    struct draw_state_args a = { source, (int32_t) id, link, buf, cap };
    if (cap < 0) {
        return MTB_E_ARG;
    }
    if (buf == NULL) {
        a.cap = 0;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_draw_state, &a);
}

static int32_t call_set_teams(void* ctx) { return mtbi_set_teams((const MtbTeams*) ctx); }
MTB_API int32_t mtb_set_teams(const MtbTeams* t)
{
    if (t == NULL) return MTB_E_ARG;
    if (K.faulted) return MTB_E_FAULTED;
    return guarded(call_set_teams, (void*) t);
}

/* ==== damage modes (v2.11, agent:w1-modes; mtb.h "damage modes (v2.11)") ==== */
static int32_t call_set_match(void* ctx)
{
    return mtbi_set_match((const MtbMatch*) ctx);
}

MTB_API int32_t mtb_set_match(const MtbMatch* m)
{
    if (m == NULL) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_set_match, (void*) m);
}

struct slot_match_args {
    int32_t slot;
    MtbSlotMatch* out;
};

static int32_t call_read_slot_match(void* ctx)
{
    struct slot_match_args* a = (struct slot_match_args*) ctx;
    return mtbi_read_slot_match(a->slot, a->out);
}

MTB_API int32_t mtb_read_slot_match(int32_t slot, MtbSlotMatch* out)
{
    struct slot_match_args a = { slot, out };
    if (out == NULL || out->size < MTB_MATCH_SIZE_V1) {
        return MTB_E_ARG;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_slot_match, &a);
}

struct respawn_args {
    int32_t slot;
    float x, y, facing;
};

static int32_t call_respawn_percent(void* ctx)
{
    struct respawn_args* a = (struct respawn_args*) ctx;
    return mtbi_respawn_percent(a->slot, a->x, a->y, a->facing);
}

MTB_API int32_t mtb_respawn_percent(int32_t slot, float x, float y, float facing)
{
    struct respawn_args a = { slot, x, y, facing };
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_respawn_percent, &a);
}

/* ==== damage modes, attempt 2 (v2.11, agent:modes-fix; mtb.h "damage modes, attempt 2") ==== */
struct carry_args {
    int32_t slot;
    const MtbSlotCarry* c;
};

static int32_t call_set_slot_carry(void* ctx)
{
    struct carry_args* a = (struct carry_args*) ctx;
    return mtbi_set_slot_carry(a->slot, a->c);
}

MTB_API int32_t mtb_set_slot_carry(int32_t slot, const MtbSlotCarry* c)
{
    struct carry_args a = { slot, c };
    if (c == NULL || c->size < sizeof *c) {
        return MTB_E_ARG;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_set_slot_carry, &a);
}

struct respawn_ex_args {
    int32_t slot, which;
    float x, y, facing;
};

static int32_t call_respawn_percent_ex(void* ctx)
{
    struct respawn_ex_args* a = (struct respawn_ex_args*) ctx;
    return mtbi_respawn_percent_ex(a->slot, a->which, a->x, a->y, a->facing);
}

MTB_API int32_t mtb_respawn_percent_ex(int32_t slot, int32_t which, float x, float y, float facing)
{
    struct respawn_ex_args a = { slot, which, x, y, facing };
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (which < 0 || which > 1) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_respawn_percent_ex, &a);
}

/* v2.13 (agent:melee-camera): the camera follow (mtb.h "camera follow (v2.13)"). */
static int32_t call_set_camf(void* ctx)
{
    return mtbi_set_camera_follow((const MtbCameraFollow*) ctx);
}

MTB_API int32_t mtb_set_camera_follow(const MtbCameraFollow* f)
{
    if (f == NULL || f->size != sizeof(MtbCameraFollow) || (f->mode != MTB_CAMF_OFF && f->mode != MTB_CAMF_FOLLOW) ||
        f->slot < -1 || f->slot >= MTB_MAX_SLOTS || (f->flags & ~MTB_CAMF_NO_OFFSCREEN) != 0)
    {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_set_camf, (void*) f);
}

/* ==== engine residuals 3 (v2.16, agent:engine-resid3): the start lock (mtb.h) ==== */
static int32_t call_start_lock(void* ctx)
{
    return mtbi_set_start_lock(*(const int32_t*) ctx);
}

MTB_API int32_t mtb_set_start_lock(int32_t go_frame)
{
    if (go_frame < -1 || go_frame > MTB_START_LOCK_MAX) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_start_lock, &go_frame);
}

/* the lava device (mtb.h) */
struct lava_rects_args { const MtbLavaRect* r; int32_t n; };
static int32_t call_set_lava(void* ctx) { return mtbi_set_lava((const MtbLava*) ctx); }
static int32_t call_set_lava_rects(void* ctx) { const struct lava_rects_args* a = ctx; return mtbi_set_lava_rects(a->r, a->n); }
static int32_t call_read_lava(void* ctx) { return mtbi_read_lava((MtbLavaState*) ctx); }

MTB_API int32_t mtb_set_lava(const MtbLava* lava)
{
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_set_lava, (void*) lava);
}

MTB_API int32_t mtb_set_lava_rects(const MtbLavaRect* rects, int32_t n)
{
    struct lava_rects_args a = { rects, n };
    if (n < 0 || n > MTB_LAVA_MAX_RECTS || (n > 0 && rects == NULL)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_set_lava_rects, &a);
}

MTB_API int32_t mtb_read_lava(MtbLavaState* out)
{
    if (out == NULL) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_lava, out);
}


/* the hit bridge for the CPU dummies (v2.22, agent:bridge-dummies; mtb.h) */
struct hit_stats_slot_args { int32_t slot; MtbHitStats* out; };
struct hurtbox_args { int32_t slot; MtbHurtbox* out; int32_t cap; };
static int32_t call_hit_stats_slot(void* ctx) { struct hit_stats_slot_args* a = ctx; return mtbi_read_hit_stats_slot(a->slot, a->out); }
static int32_t call_hurtboxes(void* ctx) { struct hurtbox_args* a = ctx; return mtbi_read_hurtboxes(a->slot, a->out, a->cap); }

MTB_API int32_t mtb_read_hit_stats_slot(int32_t slot, MtbHitStats* out)
{
    struct hit_stats_slot_args a = { slot, out };
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (out == NULL || out->size != sizeof(MtbHitStats)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_hit_stats_slot, &a);
}

MTB_API int32_t mtb_read_hurtboxes(int32_t slot, MtbHurtbox* out, int32_t cap)
{
    struct hurtbox_args a = { slot, out, cap };
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (cap < 0) {
        return MTB_E_ARG;
    }
    if (out == NULL) {
        a.cap = 0;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_hurtboxes, &a);
}

/* v2.50 r4 ("hits on Nana"): the same two reads for one entity of the slot */
struct hit_stats_sub_args { int32_t slot, sub; MtbHitStats* out; };
struct hurtbox_sub_args { int32_t slot, sub; MtbHurtbox* out; int32_t cap; };
static int32_t call_hit_stats_sub(void* ctx) { struct hit_stats_sub_args* a = ctx; return mtbi_read_hit_stats_sub(a->slot, a->sub, a->out); }
static int32_t call_hurtboxes_sub(void* ctx) { struct hurtbox_sub_args* a = ctx; return mtbi_read_hurtboxes_sub(a->slot, a->sub, a->out, a->cap); }

MTB_API int32_t mtb_read_hit_stats_sub(int32_t slot, int32_t sub, MtbHitStats* out)
{
    struct hit_stats_sub_args a = { slot, sub, out };
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if ((sub != MTB_SUB_MAIN && sub != MTB_SUB_PARTNER) || out == NULL || out->size != sizeof(MtbHitStats)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_hit_stats_sub, &a);
}

MTB_API int32_t mtb_read_hurtboxes_sub(int32_t slot, int32_t sub, MtbHurtbox* out, int32_t cap)
{
    struct hurtbox_sub_args a = { slot, sub, out, cap };
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if ((sub != MTB_SUB_MAIN && sub != MTB_SUB_PARTNER) || cap < 0) {
        return MTB_E_ARG;
    }
    if (out == NULL) {
        a.cap = 0;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_hurtboxes_sub, &a);
}

/* ==== items (v2.20, agent:peach-items): mtb.h "items (v2.20)", game side in mtb_items.c ==== */
struct item_ext_args {
    uint32_t uid;
    MtbItemExt* out;
};
static int32_t call_item_ext(void* ctx)
{
    struct item_ext_args* a = (struct item_ext_args*) ctx;
    return mtbi_read_item_ext(a->uid, a->out);
}

MTB_API int32_t mtb_read_item_ext(uint32_t uid, MtbItemExt* out)
{
    struct item_ext_args a = { uid, out };
    if (out == NULL || out->size < 16u) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_item_ext, &a);
}

struct item_note_args {
    uint32_t uid;
    float damage, x, y;
};
static int32_t call_item_note(void* ctx)
{
    struct item_note_args* a = (struct item_note_args*) ctx;
    return mtbi_note_item_hit(a->uid, a->damage, a->x, a->y);
}

MTB_API int32_t mtb_note_item_hit_npc(uint32_t uid, float damage, float x, float y)
{
    struct item_note_args a = { uid, damage, x, y };
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_item_note, &a);
}

static int32_t call_item_note_stats(void* ctx)
{
    return mtbi_read_item_note_stats((uint32_t*) ctx);
}

MTB_API int32_t mtb_read_item_note_stats(uint32_t* out3)
{
    if (out3 == NULL) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_item_note_stats, out3);
}

/* ==== match statistics (v2.24, agent:match-end; mtb.h "match statistics (v2.24)") ==== */
struct slot_stats_args {
    int32_t slot;
    MtbSlotStats* out;
};

static int32_t call_read_slot_stats(void* ctx)
{
    struct slot_stats_args* a = (struct slot_stats_args*) ctx;
    return mtbi_read_slot_stats(a->slot, a->out);
}

MTB_API int32_t mtb_read_slot_stats(int32_t slot, MtbSlotStats* out)
{
    struct slot_stats_args a = { slot, out };
    if (out == NULL || out->size < sizeof(MtbSlotStats)) {
        return MTB_E_ARG;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_slot_stats, &a);
}

static int32_t call_collect_heart(void* ctx)
{
    return mtbi_collect_heart(*(int32_t*)ctx);
}
MTB_API int32_t mtb_collect_heart(int32_t slot)
{
    if (slot < 0 || slot >= MTB_MAX_SLOTS) return MTB_E_SLOT;
    if (K.faulted) return MTB_E_FAULTED;
    return guarded(call_collect_heart, &slot);
}

struct replace_slot_args { int32_t slot, kind; float x, y, facing; };
static int32_t call_replace_slot(void* ctx)
{
    struct replace_slot_args* a = (struct replace_slot_args*) ctx;
    return mtbi_replace_slot(a->slot, a->kind, a->x, a->y, a->facing);
}
MTB_API int32_t mtb_replace_slot(int32_t slot, int32_t kind, float x, float y, float facing)
{
    struct replace_slot_args a = { slot, kind, x, y, facing };
    if (slot < 0 || slot >= MTB_MAX_SLOTS) return MTB_E_SLOT;
    if (K.faulted) return MTB_E_FAULTED;
    return guarded(call_replace_slot, &a);
}

/* Transactional collision replacement. This scratch image is host memory, never simulation
 * state. On failure restore the complete pre-call arena/statics, including detached slots,
 * items, pads, clocks and allocator ownership; no global fighter recreation. */
static unsigned char* reload_image;
static size_t reload_capacity;
MTB_API int32_t mtb_reload_collision(const float* verts, int32_t nverts, const int32_t* lines, int32_t nlines,
                                      const MtbCollJoint* joints, int32_t njoints, const int32_t* ranges)
{
    size_t d, b, a, need;
    int32_t r;
    struct coll_ex_args ex = { verts, nverts, lines, nlines, joints, njoints, ranges };
    struct coll_args plain = { verts, nverts, lines, nlines };
    unsigned char* image;
    if (K.in_call) return MTB_E_STATE;
    if (K.faulted) return MTB_E_FAULTED;
    if (!K.snap_taken || !K.arena) return MTB_E_STATE;
    d = K.snap_data_len; b = K.snap_bss_len; a = mtbo_arena_used();
    need = d + b + a;
    if (need > reload_capacity) {
        image = realloc(reload_image, need);
        if (image == NULL) return MTB_E_INTERNAL;
        reload_image = image; reload_capacity = need;
    }
    memcpy(reload_image, __melee_data_start, d);
    memcpy(reload_image + d, __melee_bss_start, b);
    memcpy(reload_image + d + b, K.arena, a);
    mtbo_recycle_enable();
    r = joints != NULL ? guarded(call_coll_ex, &ex) : guarded(call_coll, &plain);
    if (r < 0) {
        uint32_t used = mtbo_arena_used();
        if (used > a && used <= ARENA_BYTES) memset(K.arena + a, 0, used - a);
        memcpy(K.arena, reload_image + d + b, a);
        memcpy(__melee_data_start, reload_image, d);
        memcpy(__melee_bss_start, reload_image + d, b);
        K.faulted = 0; K.fault_code = 0;
    }
    return r;
}

struct aim_args { int32_t slot, enabled; float x, y; };
static int32_t call_article_aim(void* ctx)
{
    struct aim_args* a = (struct aim_args*) ctx;
    return mtbi_set_article_aim(a->slot, a->enabled, a->x, a->y);
}
MTB_API int32_t mtb_set_article_aim(int32_t slot, int32_t enabled, float x, float y)
{
    struct aim_args a = { slot, enabled, x, y };
    if (K.faulted) return MTB_E_FAULTED;
    return guarded(call_article_aim, &a);
}

/* v2.31: atomic additive status + hit submission, within the existing fault guard. */
typedef struct EffectCall { const MtbIncomingHit* hit; uint32_t effect; } EffectCall;
static int32_t call_hit_effect(void* ctx)
{
    EffectCall* e = (EffectCall*) ctx;
    return mtbi_apply_hit_effect(e->hit, e->effect);
}
MTB_API int32_t mtb_apply_hit_effect(const MtbIncomingHit* hit, uint32_t effect)
{
    EffectCall e;
    if (hit == NULL) return MTB_E_ARG;
    if (K.faulted) return MTB_E_FAULTED;
    e.hit = hit; e.effect = effect;
    return guarded(call_hit_effect, &e);
}

struct heal_read_args { int32_t slot, sub; MtbHealState* out; };
static int32_t call_read_heal(void* ctx) { struct heal_read_args* a=ctx;return mtbi_read_heal_state(a->slot,a->sub,a->out); }
MTB_API int32_t mtb_read_heal_state(int32_t slot,int32_t sub,MtbHealState* out)
{
    if(slot<0 || slot>=MTB_MAX_SLOTS) return MTB_E_SLOT;
    if(sub<0 || sub>1 || !out || out->size!=sizeof *out) return MTB_E_ARG;
    if(K.faulted) return MTB_E_FAULTED;
    struct heal_read_args a={slot,sub,out};int r=guarded(call_read_heal,&a);
    out->generation=K.generation;return r;
}
static int32_t call_queue_heart(void* ctx) { return mtbi_queue_heart(ctx); }
MTB_API int32_t mtb_queue_heart(const MtbHeartRequest* q)
{
    if(!q || q->size!=sizeof *q || q->version!=MTB_HEAL_VERSION || q->reserved ||
        !(q->item_id_lo || q->item_id_hi) || (q->source_type!=58 && q->source_type!=1734 && q->source_type!=1867)) return MTB_E_ARG;
    if(q->slot<0 || q->slot>=MTB_MAX_SLOTS) return MTB_E_SLOT;
    if(K.faulted) return MTB_E_FAULTED;
    if(q->generation!=K.generation) return MTB_E_STATE;
    return guarded(call_queue_heart,(void*)q);
}

/* Private v2.34: same fault boundary as the existing combat exports. */
static int32_t call_wof(void* ctx) { return mtbi_queue_wof((const MtbWofCommand*)ctx); }
MTB_API int32_t mtb_queue_wof(const MtbWofCommand* command)
{
    if (command == NULL) return MTB_E_ARG;
    if (K.faulted) return MTB_E_FAULTED;
    return guarded(call_wof, (void*)command);
}

/* Additive optional subjects: queries only copy already-computed rollback caches. */
MTB_API int32_t mtb_camera_external_abi(uint32_t* out) { if(!out)return MTB_E_ARG;*out=MTB_CAMERA_EXTERNAL_ABI;return MTB_OK; }
struct CeArgs { const MtbCameraExternalFrame* f; const MtbCameraExternalPiece* p; int32_t n; };
static int32_t call_ce_set(void* a) { struct CeArgs* x=a;return mtbi_ce_set(x->f,x->p,x->n); }
MTB_API int32_t mtb_set_camera_external_frame(const MtbCameraExternalFrame* f,const MtbCameraExternalPiece* p,int32_t n)
{ struct CeArgs a={f,p,n};if(K.faulted)return MTB_E_FAULTED;return guarded(call_ce_set,&a); }
static int32_t call_ce_clear(void* a) { (void)a;return mtbi_ce_clear(); }
MTB_API int32_t mtb_clear_camera_external(void) { if(K.faulted)return MTB_E_FAULTED;return guarded(call_ce_clear,NULL); }
MTB_API int32_t mtb_read_camera_external(MtbCameraExternalState* o) { return mtbi_ce_read(o); }
MTB_API int32_t mtb_read_camera_limits(MtbCameraExternalState* o) { return mtbi_ce_read(o); }
MTB_API int32_t mtb_read_camera_reentry_reference(MtbCameraExternalState* o) { return mtbi_ce_read(o); }

static int32_t call_heal_audio(void* ctx) { return mtbi_set_heal_audio(*(uint32_t*)ctx); }
MTB_API int32_t mtb_set_heal_audio(uint32_t enabled)
{ if(K.faulted)return MTB_E_FAULTED;return guarded(call_heal_audio,&enabled); }
static int32_t call_heart_receipt(void* ctx) { return mtbi_read_heart_receipt(ctx); }
MTB_API int32_t mtb_read_heart_receipt(const MtbHeartRequest* q)
{
    if(!q || q->size!=sizeof *q || q->version!=MTB_HEAL_VERSION || q->reserved || !(q->item_id_lo||q->item_id_hi))return MTB_E_ARG;
    if(q->slot<0 || q->slot>=MTB_MAX_SLOTS)return MTB_E_SLOT;
    if(K.faulted)return MTB_E_FAULTED;
    if(q->generation!=K.generation)return MTB_E_STATE;
    return guarded(call_heart_receipt,(void*)q);
}

static int32_t call_elemental(void* ctx) { EffectCall* e=ctx;return mtbi_apply_elemental_hit(e->hit,e->effect); }
MTB_API int32_t mtb_apply_elemental_hit(const MtbIncomingHit* hit,uint32_t family)
{ if(!hit)return MTB_E_ARG;if(K.faulted)return MTB_E_FAULTED;EffectCall e={hit,family};return guarded(call_elemental,&e); }

/* ==== d2e-native (v2.45, agent:d2e-native; mtb.h "d2e-native (v2.45)") ==== the same guard as the hit queue above. */
struct kirby_copy_args { int32_t slot; MtbKirbyCopy* out; };
static int32_t call_read_kirby_copy(void* ctx)
{
    const struct kirby_copy_args* a = ctx;
    return mtbi_read_kirby_copy(a->slot, a->out);
}

MTB_API int32_t mtb_read_kirby_copy(int32_t slot, MtbKirbyCopy* out)
{
    struct kirby_copy_args a = { slot, out };
    if (out == NULL) {
        return MTB_E_ARG;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_kirby_copy, &a);
}

struct article_turn_args { int32_t slot, enabled; };
static int32_t call_article_turn(void* ctx)
{
    const struct article_turn_args* a = ctx;
    return mtbi_set_article_turn(a->slot, a->enabled);
}

MTB_API int32_t mtb_set_article_turn(int32_t slot, int32_t enabled)
{
    struct article_turn_args a = { slot, enabled };
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_article_turn, &a);
}

/* ==== d2c-swallow (v2.46, agent:d2c-swallow; mtb.h block "d2c-swallow (v2.46)") ==== the same guard as the grab seam. */
struct swallow_copy_args { int32_t slot, kind; };
static int32_t call_swallow_copy(void* ctx)
{
    const struct swallow_copy_args* a = ctx;
    return mtbi_set_swallow_copy(a->slot, a->kind);
}

MTB_API int32_t mtb_set_swallow_copy(int32_t grabber_slot, int32_t copy_kind)
{
    struct swallow_copy_args a = { grabber_slot, copy_kind };
    if (grabber_slot < 0 || grabber_slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_swallow_copy, &a);
}

static int32_t call_preload_copies(void* ctx)
{
    return mtbi_kirby_preload_copies(*(const uint32_t*) ctx);
}

MTB_API int32_t mtb_kirby_preload_copies(uint32_t kind_mask)
{
    uint32_t m = kind_mask;
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_preload_copies, &m);
}

static int32_t call_bury_phantom(void* ctx)
{
    return mtbi_bury_phantom((const MtbBury*) ctx);
}

MTB_API int32_t mtb_bury_phantom(const MtbBury* b)
{
    if (b == NULL) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_bury_phantom, (void*) b);
}

static int32_t call_queue_heal(void* ctx)
{
    return mtbi_queue_heal((const MtbHealRequest*) ctx);
}

MTB_API int32_t mtb_queue_heal(const MtbHealRequest* q)
{
    if (q == NULL) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_queue_heal, (void*) q);
}

static int32_t call_swallow_stats(void* ctx)
{
    return mtbi_read_swallow_stats((MtbSwallowStats*) ctx);
}

MTB_API int32_t mtb_read_swallow_stats(MtbSwallowStats* out)
{
    if (out == NULL || out->size != sizeof(MtbSwallowStats)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_swallow_stats, out);
}

/* ==== d2d-reflect (v2.47, agent:d2d-reflect; mtb.h block "d2d-reflect (v2.47)") ==== the same guard as the hit queue. */
struct deflect_read_args { int32_t slot; MtbDeflectState* out; };
static int32_t call_read_deflect(void* ctx)
{
    struct deflect_read_args* a = ctx;
    return mtbi_read_deflect(a->slot, a->out);
}

MTB_API int32_t mtb_read_deflect(int32_t slot, MtbDeflectState* out)
{
    struct deflect_read_args a = { slot, out };
    if (out == NULL || out->size != sizeof(MtbDeflectState)) {
        return MTB_E_ARG;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_deflect, &a);
}

struct deflect_test_args { const MtbDeflectProbe* probe; uint32_t* out_flags; };
static int32_t call_test_deflect(void* ctx)
{
    struct deflect_test_args* a = ctx;
    return mtbi_test_deflect(a->probe, a->out_flags);
}

MTB_API int32_t mtb_test_deflect(const MtbDeflectProbe* probe, uint32_t* out_flags)
{
    struct deflect_test_args a = { probe, out_flags };
    if (probe == NULL || out_flags == NULL) {
        return MTB_E_ARG;
    }
    *out_flags = 0;
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_test_deflect, &a);
}

static int32_t call_notify_deflect(void* ctx)
{
    return mtbi_notify_deflect((const MtbDeflect*) ctx);
}

MTB_API int32_t mtb_notify_deflect(const MtbDeflect* d)
{
    if (d == NULL) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_notify_deflect, (void*) d);
}

struct deflect_stats_args { int32_t slot; MtbDeflectStats* out; };
static int32_t call_deflect_stats(void* ctx)
{
    struct deflect_stats_args* a = ctx;
    return mtbi_read_deflect_stats(a->slot, a->out);
}

MTB_API int32_t mtb_read_deflect_stats(int32_t slot, MtbDeflectStats* out)
{
    struct deflect_stats_args a = { slot, out };
    if (out == NULL || out->size != sizeof(MtbDeflectStats)) {
        return MTB_E_ARG;
    }
    if (slot < -1 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_deflect_stats, &a);
}

static int32_t call_victim_feedback(void* ctx)
{
    return mtbi_set_victim_feedback(*(const uint32_t*) ctx);
}

MTB_API int32_t mtb_set_victim_feedback(uint32_t flags)
{
    uint32_t f = flags;
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_victim_feedback, &f);
}

/* ==== the blast-zone explosion without a death (v2.49, agent:ans-camera) ==== the same guard as above. */
struct ko_effect_args { int32_t slot; float x, y, angle; uint32_t flags; };

static int32_t call_ko_effect(void* ctx)
{
    const struct ko_effect_args* a = ctx;
    return mtbi_spawn_ko_effect(a->slot, a->x, a->y, a->angle, a->flags);
}

MTB_API int32_t mtb_spawn_ko_effect(int32_t slot, float x, float y, float angle, uint32_t flags)
{
    struct ko_effect_args a = { slot, x, y, angle, flags };
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_ko_effect, &a);
}

/* ==== native-v249 (v2.49 batch, agent:native-v249): the phantom pool, Nana's grab state, the KO explosion's world ==== the same
 * guard as above; all three are PURE reads. */
static int32_t call_phantom_pool(void* ctx)
{
    return mtbi_read_phantom_pool((MtbPhantomPool*) ctx);
}

MTB_API int32_t mtb_read_phantom_pool(MtbPhantomPool* out)
{
    if (out == NULL || out->size != sizeof(MtbPhantomPool)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_phantom_pool, out);
}

struct read_grab_sub_args { int32_t slot, sub; MtbGrabState* out; };
static int32_t call_read_grab_sub(void* ctx)
{
    const struct read_grab_sub_args* a = ctx;
    return mtbi_read_grab_sub(a->slot, a->sub, a->out);
}

MTB_API int32_t mtb_read_grab_sub(int32_t slot, int32_t sub, MtbGrabState* out)
{
    struct read_grab_sub_args a = { slot, sub, out };
    if (out == NULL || out->size != sizeof(MtbGrabState) || (sub != 0 && sub != 1)) {
        return MTB_E_ARG;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_grab_sub, &a);
}

static int32_t call_ko_world(void* ctx)
{
    return mtbi_read_ko_world((MtbKoWorld*) ctx);
}

MTB_API int32_t mtb_read_ko_world(MtbKoWorld* out)
{
    if (out == NULL || out->size != sizeof(MtbKoWorld)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_ko_world, out);
}

/* ==== phantoms-unlimited (v2.50, agent:phantoms-unlimited; mtb.h block "phantoms-unlimited (v2.50)") ==== the same guard as
 * above; the two reads are PURE. */
struct pool2_args { MtbPhantomPool2* out; MtbPhantomEntry* entries; int32_t cap; };
static int32_t call_phantom_pool2(void* ctx)
{
    const struct pool2_args* a = ctx;
    return mtbi_read_phantom_pool2(a->out, a->entries, a->cap);
}

MTB_API int32_t mtb_read_phantom_pool2(MtbPhantomPool2* out, MtbPhantomEntry* entries, int32_t cap)
{
    struct pool2_args a = { out, entries, entries != NULL && cap > 0 ? cap : 0 };
    if (out == NULL || out->size != sizeof(MtbPhantomPool2)) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_phantom_pool2, &a);
}

struct buries_args { MtbBuryState* out; int32_t cap; };
static int32_t call_read_buries(void* ctx)
{
    const struct buries_args* a = ctx;
    return mtbi_read_buries(a->out, a->cap);
}

MTB_API int32_t mtb_read_buries(MtbBuryState* out, int32_t cap)
{
    struct buries_args a = { out, out != NULL && cap > 0 ? cap : 0 };
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_read_buries, &a);
}

struct bury_release_args { int32_t index; uint32_t gen; };
static int32_t call_bury_release(void* ctx)
{
    const struct bury_release_args* a = ctx;
    return mtbi_bury_release(a->index, a->gen);
}

MTB_API int32_t mtb_bury_release(int32_t victim_index, uint32_t victim_gen)
{
    struct bury_release_args a = { victim_index, victim_gen };
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_bury_release, &a);
}

/* ==== camera subjects (v2.50, agent:camera-dead-focus) ==== the same guard as above. */
static int32_t call_camera_subjects(void* ctx)
{
    return mtbi_set_camera_subjects(*(const uint32_t*) ctx);
}

MTB_API int32_t mtb_set_camera_subjects(uint32_t off_mask)
{
    if ((off_mask & ~0xFFu) != 0) {
        return MTB_E_ARG;
    }
    if (K.faulted) {
        return MTB_E_FAULTED;
    }
    return guarded(call_camera_subjects, &off_mask);
}

static int32_t call_set_slot_cpu(void* ctx)
{
    int32_t* a = (int32_t*) ctx;
    return mtbi_set_slot_cpu(a[0], a[1]);
}
MTB_API int32_t mtb_set_slot_cpu(int32_t slot, int32_t level)
{
    int32_t a[2] = { slot, level };
    return guarded(call_set_slot_cpu, a);
}
