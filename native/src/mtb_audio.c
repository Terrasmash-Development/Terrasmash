/* mtb_audio.c -- v2.9 (agent:w1-sounds): the game side of the sound channel (MeleeTerraria docs/SOUNDS.md, option A).
 *
 * Melee's sound engine runs here as the game wrote it: lbaudio_ax.c decides what to load and what to play,
 * axdriver.c interprets smash2.sem, synth.c drives the AX voices, and the port's software AX (src/pc/audio.c,
 * compiled in by mtb_audio_ax.c) mixes them. This file only supplies what the console would: a disc, ARAM, and the
 * interrupts that finish their transfers; plus the 60 Hz -> 5 ms clock inside mtb_step.
 *
 * Compiled with the game's flags and renamed into the rollback sections (core/build.sh), like mtb_core.c: every
 * static below is restored by mtb_reset, so after a reset the channel is off again.
 *
 * THE DISC. DVDConvertPathToEntrynum (core/src/hwanswers.c) answers -1 for every path: the DLL serves the game's
 * .dat files from the port's file cache, not through the DVD API. The sound loaders do use the DVD API
 * (AXDriver_8038DA70 for smash2.sem; HSD_SynthSFXLoad -> devcom.c for the banks), so while the channel is on, a
 * path under "/audio/" gets an entry number here (linker --wrap) and DVDFastOpen/DVDReadAsyncPrio/DVDClose read
 * <root>/<path> from the host. Every other path still answers -1, and the three DVD calls answer exactly what the
 * generated stubs answered (0, no callback) for anything that is not one of these files.
 *
 * THE INTERRUPTS. On the console a DVD read or an ARAM DMA completes later, in an interrupt, and the game waits for
 * it in a loop that polls lb_800195D0 (HSD_SynthSFXWaitForLoadCompletion, axdriver.c:1040-1042). Completing a
 * transfer inside the call that started it breaks devcom.c: HSD_DevComDVDWakeUp sets its busy flag AFTER
 * DVDReadAsyncPrio returns (devcom.c, "HSD_DevCom_804D77F5 = 1"), so a callback that already ran and cleared it is
 * overwritten and the queue never moves again (aurora's AR.cpp says the same of ARQ: "a synchronous callback would
 * re-enter that code"). So DVDReadAsyncPrio and ARQPostRequest only queue the transfer; it is done, and its callback
 * run, when the game polls: lb_800195D0 is wrapped and, while this file is loading, pumps the queue instead of
 * running the game's own poll (lb_800195D0 = lb_800192A8(lb_8001955C) + lb_8001CC84, pad and card polling that the
 * DLL must not run). Outside a load the wrapper calls the real lb_800195D0, unchanged.
 *
 * THE GAME-THREAD LOOPS (the blocking finding of docs/VERIFY_sounds_grok.md, "N7"). Who loads mario.ssm:
 * lbAudioAx_8002785C (lbaudio_ax.c, called by fn_8016E730 in gmvs.c between it_8026D018 and Stage_8022524C) ORs the
 * bank mask of every player's character (lbAudioAx_80026E84 -> lbl_803BB3C0[CharacterKind]: Mario, ckind 8, bank
 * 0x12 = ssm_files[18] "mario.ssm") and of the stage, then lbAudioAx_80027168 starts the first load
 * (HSD_SynthSFXLoad(path, 2, fn_80026C04, 0)); each completion runs fn_80026C04, which marks its slot loaded and
 * starts the next; lbAudioAx_80027648 then loops "while (fn_80027488() == 1) HSD_SynthSFXWaitForLoadCompletion(
 * lb_800195D0);". lbAudioAx_80027AB0 (lbaudio_ax.c:2302-2350, the range the verifier named) is the LANGUAGE switch
 * of the menus: it reloads smash2.sem and the announcer banks nr_name/pokemon/end and never mario.ssm; the DLL does
 * not call it. Three loops can spin: the SEM wait (callback()), the inner wait (callback()) and the outer while,
 * which calls no callback at all when a wanted slot has no load in flight. All three are bounded here: the inner
 * two through the lb_800195D0 wrapper (a poll that finds nothing in flight while the game still waits can never
 * end), the outer one through a wrapper of HSD_SynthSFXWaitForLoadCompletion that counts its calls. Past the bound
 * the load is abandoned with __builtin_longjmp to the start of the load (game code is plain C, nothing to unwind),
 * the channel is marked failed and the call returns MTB_E_AUDIO; the engine is not faulted.
 *
 * ATTEMPT 2 (agent:snd-harden, docs/SOUNDS.md "Intento 2"; the reservations R1-R4 and the rollback note of
 * docs/VERIFY_sounds_impl.md sections 8 and 9.3):
 * - R1/R2, damaged files. Every sound file is read whole and checked (mtb_audio_check.c) when the game first opens it
 *   in a load, and the boot files before any game code runs; the game's reads are then served from that checked copy.
 *   A file that fails stops the load at once with MTB_E_FILES and the reason (MtbAudioInfo.why). A read past a file's
 *   end (beyond the 32-byte padding of the last sector) or a failed read stops it too, instead of handing the game a
 *   -1 it retries 100000 times (R1: 5.2 s). Each load is bounded in polls (2048, was 200000), file reads, bytes and
 *   milliseconds; a bank the game opened but left out of ARAM (its "Can't load SFX file" path) is an error; after the
 *   boot the game must hold the .sem's banks (AXDriver_804D77B0, R2). While the channel is FAILED the game's sound
 *   requests are answered -1, what a DLL whose channel never started answers.
 * - R3, the two loops of synth.c no wrapper reached: HSD_SynthSFXLoad spins while six loads are queued (synth.c:251)
 *   and HSD_SynthSFXBankDeflagSync while a compaction transfer is in flight (synth.c:471). Both are wrapped: inside a
 *   load the transfers are completed (bounded, as every poll) until the condition is false, then the real function
 *   runs and does not spin; outside a load nothing can complete them, so they are refused instead of entered.
 *   The three counters they test are statics; build.sh makes their symbols global (objcopy --globalize-symbol on the
 *   archive copy; the code is untouched).
 * - R4. abort_load longjmps only while a load's jump buffer is live (s_mtba.loading); anywhere else it refuses the one
 *   operation (counted in loads_refused) and returns. ARQPostRequest and DVDFastOpen outside a load refuse.
 *   An abort can leave from inside an OSDisableInterrupts region of devcom/synth; run_load re-enables them.
 * - Rollback: mtb_read_pcm_range (mtb.h) never re-reads a rewound step and stops at the confirmed one.
 */
#include <Runtime/platform.h>

#include <dolphin/ar.h>
#include <dolphin/dvd.h>
#include <dolphin/os.h>
#include <melee/gm/gmmain_lib.h>
#include <melee/gm/types.h>
#include <melee/gr/forward.h>
#include <melee/gr/stage.h>
#include <melee/lb/lbaudio_ax.h>
#include <melee/lb/lblanguage.h>
#include <sysdolphin/baselib/axdriver.h>
#include <sysdolphin/baselib/synth.h>

#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "mtb_internal.h"
#include "mtb_audio_internal.h"

void pc_audio_set_reverb(bool on); /* src/pc/audio.c */

/* Attempt 2: statics of the game's sound code that build.sh makes global symbols (their code is not changed):
 * synth.static.h:121 and :125, axdriver.static.h:34. */
extern volatile int HSD_Synth_804D772C;           /* bank loads queued; HSD_SynthSFXLoad spins while >= 6 */
extern volatile int sfxGroupDataReaddressCounter; /* bank compaction transfers in flight; DeflagSync spins while != 0 */
extern s32 AXDriver_804D77B0;                     /* banks of the loaded smash2.sem (0: none) */

#define MTBA_ENTRY_BASE 0x00A00000 /* entry numbers of the sound files: positive, never a disc's (Melee has 1212) */
#define MTBA_MAX_FILES 64
#define MTBA_MAX_JOBS 64
#define MTBA_MAX_POLLS 2048    /* lb_800195D0 polls in one load (a load takes 1 to 6; was 200000, R1) */
#define MTBA_IDLE_POLLS 64     /* polls in a row that find nothing in flight while the game still waits */
#define MTBA_MAX_WAITS 1024    /* HSD_SynthSFXWaitForLoadCompletion calls in one load (the outer while; the boot needs 5) */
#define MTBA_MAX_READS 8192    /* file reads served in one load */
#define MTBA_MAX_BYTES (64u * 1024u * 1024u) /* bytes moved (reads + ARAM transfers) in one load: the boot moves ~6 MB */
#define MTBA_LOAD_MS 250.0     /* one load's time, without its file reads (the work of a load takes 1 to 3 ms) */
#define MTBA_ARENA_MARGIN (4u * 1024u * 1024u) /* arena a load needs free (it allocates < 1 MB from checked sizes) */
#define ARAM_STACK_START 0x4000u /* aurora AR.cpp: the first ARAlloc answers 0x4000 */
#define PC_ARAM_BYTES (16u * 1024u * 1024u) /* aurora_aram_base (mtb_guard.c ARAM_BYTES; pc/pc.h PC_ARAM_SIZE) */

typedef struct Job {
    int kind; /* 1 DVD read, 2 ARQ transfer */
    /* DVD */
    DVDFileInfo* fi;
    void* addr;
    s32 length;
    s32 offset;
    DVDCallback dcb;
    int file;
    /* ARQ */
    ARQRequest* req;
    u32 type;
    uintptr_t src;
    uintptr_t dst;
    u32 len;
    ARQCallback acb;
} Job;

static struct {
    int state;    /* MTB_AUDIO_OFF / ON / FAILED */
    int32_t error;
    int booting;  /* inside mtba_init: the AR/ARQ/DVD shims answer */
    int loading;  /* inside a guarded load: lb_800195D0 pumps, and s_mtba.jmp is live (v2.23: zeroed when the load ends) */
    /* v2.23 (agent:engine-details): the audio root is host side (mtbac_root): a user's path is not rollback state */
    char files[MTBA_MAX_FILES][64];
    int nfiles;
    Job jobs[MTBA_MAX_JOBS]; /* v2.23: a job is zeroed when it runs or its load ends (fi may be a loader's stack) */
    int jhead, jcount;
    uint32_t polls, idle_polls, waits;
    void* jmp[5];
    char why[256];
    /* ARAM */
    u32 ar_sp;
    u32* ar_blocks;
    u32 ar_free;
    u32 ar_high;
    u32 aram_written;
    /* the clock and the PCM */
    int acc;
    int cb_index; /* the AX frame being rendered in this step, -1 outside the callbacks */
    uint32_t serial;
    uint32_t callbacks;
    uint32_t requests, rejected, files_read;
    float ring[MTB_AUDIO_RING][MTB_AUDIO_MAX_PAIRS_PER_STEP * 2];
    int32_t ring_pairs[MTB_AUDIO_RING];
    uint32_t ring_serial[MTB_AUDIO_RING];
    MtbAudioEvent ev[MTB_AUDIO_MAX_EVENTS];
    int nev;
    uint32_t ev_dropped;
    int stkind_override; /* >= 0 while the match banks load: what Stage_80225194 answers */
    /* attempt 2 (agent:snd-harden) */
    int32_t abort_code;     /* the MTB_E_* run_load returns after a longjmp */
    int enabled_at_load;    /* interrupts were enabled when the load started (run_load re-enables them after an abort) */
    uint32_t has_session;   /* v2.23: 1 once an init turned the channel on; the id is host side (mtbac_current_session) */
    uint32_t loads, loads_refused;
    uint32_t load_reads, load_bytes, load_aram, load_expect;
    uint64_t load_opened;   /* the files (by index) this load opened */
    /* v2.23: the wall-clock timings (load start, file time, the longest load) are host side (mtb_audio_check.c) */
    uint32_t load_polls_max, load_reads_max;
    uint32_t sem_banks;     /* the banks the checked smash2.sem has */
    int refusals_logged;
    uint32_t polls_251, polls_471; /* polls spent completing what synth.c:251 / :471 wait for (R3) */
} s_mtba = { .stkind_override = -1, .cb_index = -1 };

static int on_or_booting(void)
{
    return s_mtba.state == MTB_AUDIO_ON || s_mtba.booting;
}

/* ---- the abort of a load (R4: only while its jump buffer is live) ---------------------------------------------- */
static void refuse(const char* why)
{
    s_mtba.loads_refused++;
    if (s_mtba.refusals_logged < 8) {
        s_mtba.refusals_logged++;
        mtbg_log("[mtb] audio: refused outside the channel's loads: %s\n", why);
    }
}

/* Inside a load: abandon it (longjmp to run_load, which returns `code`). Outside: refuse the one operation and return
 * (the caller then answers what a refused call answers). */
static void abort_load(int32_t code, const char* why)
{
    if (!s_mtba.loading) {
        refuse(why);
        return;
    }
    snprintf(s_mtba.why, sizeof s_mtba.why, "%s", why);
    s_mtba.abort_code = code;
    __builtin_longjmp(s_mtba.jmp, 1);
}

/* ---- the disc: /audio/... from <root> ------------------------------------------------------------------------- */
static int audio_path(const char* p)
{
    while (*p == '/') {
        p++;
    }
    return strncmp(p, "audio/", 6) == 0 && strstr(p, "..") == NULL && strlen(p) < 64;
}

s32 __real_DVDConvertPathToEntrynum(const char* path);
s32 __wrap_DVDConvertPathToEntrynum(const char* path)
{
    int i;
    if (!on_or_booting() || path == NULL || !audio_path(path)) {
        return __real_DVDConvertPathToEntrynum(path);
    }
    while (*path == '/') {
        path++;
    }
    for (i = 0; i < s_mtba.nfiles; i++) {
        if (strcmp(s_mtba.files[i], path) == 0) {
            return MTBA_ENTRY_BASE + i;
        }
    }
    if (s_mtba.nfiles == MTBA_MAX_FILES) {
        return -1;
    }
    snprintf(s_mtba.files[s_mtba.nfiles], sizeof s_mtba.files[0], "%s", path);
    return MTBA_ENTRY_BASE + s_mtba.nfiles++;
}

static int file_of(s32 entrynum)
{
    int i = (int) (entrynum - MTBA_ENTRY_BASE);
    return entrynum >= MTBA_ENTRY_BASE && i < s_mtba.nfiles ? i : -1;
}

/* Attempt 2: the file is read whole and checked the first time a load opens it (mtb_audio_check.c); a damaged one
 * stops the load here, before the game reads a byte of it. */
BOOL DVDFastOpen(s32 entrynum, DVDFileInfo* fi)
{
    int file = file_of(entrynum);
    uint32_t size = 0, aux = 0;
    int kind = 0;
    char why[MTB_AUDIO_WHY_MAX];
    int32_t r;
    if (!on_or_booting() || file < 0 || fi == NULL) {
        return 0; /* what the generated stub answered */
    }
    memset(fi, 0, sizeof *fi);
    if (!s_mtba.loading) {
        snprintf(why, sizeof why, "open %s", s_mtba.files[file]);
        refuse(why);
        return 0;
    }
    {
        double t = mtbac_now_ms();
        r = mtbac_open(mtbac_root(), s_mtba.files[file], &size, &aux, &kind, why, sizeof why);
        mtbac_load_io(mtbac_now_ms() - t);
    }
    if (r != MTB_OK) {
        abort_load(r, why);
        return 0;
    }
    if (kind == MTBA_KIND_SSM && !(s_mtba.load_opened & (1ull << file))) {
        s_mtba.load_expect += aux; /* its sample bytes must reach ARAM in this load */
    }
    s_mtba.load_opened |= 1ull << file;
    fi->startAddr = (u32) entrynum; /* the tag DVDReadAsyncPrio recognises */
    fi->length = size;
    return 1;
}

BOOL DVDClose(DVDFileInfo* fi)
{
    return on_or_booting() && fi != NULL && file_of((s32) fi->startAddr) >= 0;
}

static Job* job_push(void)
{
    Job* j;
    if (s_mtba.jcount == MTBA_MAX_JOBS) {
        abort_load(MTB_E_AUDIO, "more than 64 transfers in flight");
        return NULL;
    }
    j = &s_mtba.jobs[(s_mtba.jhead + s_mtba.jcount) % MTBA_MAX_JOBS];
    s_mtba.jcount++;
    memset(j, 0, sizeof *j);
    return j;
}

BOOL DVDReadAsyncPrio(DVDFileInfo* fi, void* addr, s32 length, s32 offset, DVDCallback cb, s32 prio)
{
    Job* j;
    (void) prio;
    if (!on_or_booting() || fi == NULL || file_of((s32) fi->startAddr) < 0) {
        return 0;
    }
    if (!s_mtba.loading) {
        mtbg_log("[mtb] audio: a read of %s outside a load is refused\n", s_mtba.files[file_of((s32) fi->startAddr)]);
        return 0;
    }
    j = job_push();
    if (j == NULL) {
        return 0;
    }
    j->kind = 1;
    j->fi = fi;
    j->addr = addr;
    j->length = length;
    j->offset = offset;
    j->dcb = cb;
    j->file = file_of((s32) fi->startAddr);
    return 1;
}

/* Attempt 2: served from the checked copy. A read that fails or runs past the file's end stops the load (R1: the
 * game's answer to a -1 is to ask again, 100000 times). */
static void run_dvd(const Job* j)
{
    char why[MTB_AUDIO_WHY_MAX];
    s32 result = -1;
    int r = 0;
    if (j->length > 0 && j->offset >= 0) {
        if (++s_mtba.load_reads > MTBA_MAX_READS || (s_mtba.load_bytes += (uint32_t) j->length) > MTBA_MAX_BYTES) {
            snprintf(why, sizeof why, "a sound load read more than %u times or %u bytes", (unsigned) MTBA_MAX_READS,
                     (unsigned) MTBA_MAX_BYTES);
            abort_load(MTB_E_AUDIO, why);
        }
        r = mtbac_read(s_mtba.files[j->file], (uint32_t) j->offset, j->addr, (uint32_t) j->length);
        if (r == 1) {
            result = j->length;
            s_mtba.files_read++;
        }
    }
    if (result < 0) {
        snprintf(why, sizeof why, "%s: a read of %d B at %d %s", s_mtba.files[j->file], (int) j->length, (int) j->offset,
                 r < 0 ? "runs past the end of the file" : "is outside the file");
        mtbg_log("[mtb] audio: %s\n", why);
        abort_load(MTB_E_FILES, why);
    }
    if (j->dcb != NULL) {
        j->dcb(result, j->fi);
    }
}

/* ---- ARAM: aurora's bump allocator (AR.cpp) over aurora_aram_base's 16 MiB (mtb_guard.c) ----------------------- */
u32 ARInit(u32* stack_index_addr, u32 num_entries)
{
    if (!on_or_booting()) {
        return 0;
    }
    if (s_mtba.ar_sp == 0) {
        s_mtba.ar_sp = ARAM_STACK_START;
        s_mtba.ar_blocks = stack_index_addr;
        s_mtba.ar_free = num_entries;
        s_mtba.ar_high = s_mtba.ar_sp;
    }
    return ARAM_STACK_START;
}

u32 ARAlloc(u32 length)
{
    u32 at;
    if (!on_or_booting() || s_mtba.ar_sp == 0) {
        return 0;
    }
    if (length > PC_ARAM_BYTES - s_mtba.ar_sp || s_mtba.ar_free == 0) {
        abort_load(MTB_E_AUDIO, "ARAM exhausted");
        return 0;
    }
    at = s_mtba.ar_sp;
    s_mtba.ar_sp += length;
    *s_mtba.ar_blocks++ = length;
    s_mtba.ar_free--;
    if (s_mtba.ar_sp > s_mtba.ar_high) {
        s_mtba.ar_high = s_mtba.ar_sp;
    }
    return at;
}

u32 ARFree(u32* length)
{
    if (!on_or_booting() || s_mtba.ar_sp == 0) {
        return 0;
    }
    s_mtba.ar_blocks--;
    if (length != NULL) {
        *length = *s_mtba.ar_blocks;
    }
    s_mtba.ar_sp -= *s_mtba.ar_blocks;
    s_mtba.ar_free++;
    return s_mtba.ar_sp;
}

u32 ARGetSize(void)
{
    return on_or_booting() ? PC_ARAM_BYTES : 0;
}

void ARQInit(void) {}

void ARQPostRequest(ARQRequest* req, uintptr_t owner, u32 type, u32 priority, uintptr_t source, uintptr_t dest,
                    u32 length, ARQCallback callback)
{
    Job* j;
    if (!on_or_booting() || req == NULL) {
        return;
    }
    if (!s_mtba.loading) {
        refuse("an ARAM transfer"); /* R4: nothing would ever complete it, and 64 of them used to longjmp nowhere */
        return;
    }
    /* The SDK records the request in the request itself (aurora AR.cpp does the same). */
    req->next = NULL;
    req->owner = owner;
    req->type = type;
    req->priority = priority;
    req->source = source;
    req->dest = dest;
    req->length = length;
    req->callback = callback;
    j = job_push();
    if (j == NULL) {
        return;
    }
    j->kind = 2;
    j->req = req;
    j->type = type;
    j->src = source;
    j->dst = dest;
    j->len = length;
    j->acb = callback;
}

static void run_arq(const Job* j)
{
    unsigned char* aram = aurora_aram_base();
    uintptr_t a = j->type == ARAM_DIR_MRAM_TO_ARAM ? j->dst : j->src;
    if (aram == NULL || a >= PC_ARAM_BYTES || j->len > PC_ARAM_BYTES - a) {
        abort_load(MTB_E_AUDIO, "an ARAM transfer outside the 16 MiB");
        return;
    }
    if ((s_mtba.load_bytes += j->len) > MTBA_MAX_BYTES) {
        abort_load(MTB_E_AUDIO, "a sound load moved more than 64 MiB");
        return;
    }
    if (j->type == ARAM_DIR_MRAM_TO_ARAM) {
        memcpy(aram + a, (const void*) j->src, j->len);
        if (a + j->len > s_mtba.aram_written) {
            s_mtba.aram_written = (u32) (a + j->len);
        }
        s_mtba.load_aram += j->len;
    } else {
        memcpy((void*) j->dst, aram + a, j->len);
    }
    if (j->acb != NULL) {
        j->acb(j->req);
    }
}

/* The interrupts: every transfer queued so far completes, in order; a callback may queue more. */
static int pump(void)
{
    int n = 0;
    while (s_mtba.jcount > 0) {
        Job j = s_mtba.jobs[s_mtba.jhead];
        memset(&s_mtba.jobs[s_mtba.jhead], 0, sizeof(Job)); /* v2.23: no loader stack address left behind */
        s_mtba.jhead = (s_mtba.jhead + 1) % MTBA_MAX_JOBS;
        s_mtba.jcount--;
        if (j.kind == 1) {
            run_dvd(&j);
        } else {
            run_arq(&j);
        }
        if (++n > 100000) {
            abort_load(MTB_E_AUDIO, "transfers keep queueing more transfers");
            break;
        }
    }
    return n;
}

/* One poll of a load (only while loading): what lb_800195D0 does during a load, and the bounds of every wait. */
static void poll_load(const char* waiting_for)
{
    char why[MTB_AUDIO_WHY_MAX];
    if (++s_mtba.polls > MTBA_MAX_POLLS) {
        snprintf(why, sizeof why, "%s did not finish within %d polls", waiting_for, MTBA_MAX_POLLS);
        abort_load(MTB_E_AUDIO, why);
    }
    if (mtbac_load_elapsed_ms() > MTBA_LOAD_MS) {
        snprintf(why, sizeof why, "%s took more than %d ms (besides reading its files)", waiting_for, (int) MTBA_LOAD_MS);
        abort_load(MTB_E_AUDIO, why);
    }
    if (pump() == 0) {
        if (++s_mtba.idle_polls > MTBA_IDLE_POLLS) {
            snprintf(why, sizeof why, "%s waits and nothing is in flight (missing file or failed read)", waiting_for);
            abort_load(MTB_E_AUDIO, why);
        }
    } else {
        s_mtba.idle_polls = 0;
    }
}

void __real_lb_800195D0(void);
void __wrap_lb_800195D0(void)
{
    if (!s_mtba.loading) {
        __real_lb_800195D0();
        return;
    }
    poll_load("a sound load");
}

void __real_HSD_SynthSFXWaitForLoadCompletion(void (*callback)(void));
void __wrap_HSD_SynthSFXWaitForLoadCompletion(void (*callback)(void))
{
    if (!s_mtba.loading) {
        if (HSD_Synth_804D772C != 0) {
            /* Attempt 2: outside a load nothing completes a transfer, so the real loop (synth.c:269) would never end. */
            refuse("HSD_SynthSFXWaitForLoadCompletion with bank loads queued");
            return;
        }
        __real_HSD_SynthSFXWaitForLoadCompletion(callback);
        return;
    }
    if (++s_mtba.waits > MTBA_MAX_WAITS) {
        abort_load(MTB_E_AUDIO, "lbAudioAx_80027648 keeps waiting for a bank that no load will bring");
    }
    __real_HSD_SynthSFXWaitForLoadCompletion(callback);
}

/* Attempt 2, R3: synth.c:251 "while (HSD_Synth_804D772C >= 6) {}" waits for an interrupt to finish a load. */
int __real_HSD_SynthSFXLoad(const char* filename, int bankID, void (*cb)(int, int), int mode);
int __wrap_HSD_SynthSFXLoad(const char* filename, int bankID, void (*cb)(int, int), int mode)
{
    char why[MTB_AUDIO_WHY_MAX];
    if (!s_mtba.loading) {
        if (s_mtba.state == MTB_AUDIO_OFF && HSD_Synth_804D772C < 6) {
            return __real_HSD_SynthSFXLoad(filename, bankID, cb, mode); /* the channel never ran: as the v2.5 DLL */
        }
        snprintf(why, sizeof why, "a bank load (%s)", filename != NULL ? filename : "?");
        refuse(why);
        return -1;
    }
    while (HSD_Synth_804D772C >= 6) {
        s_mtba.polls_251++;
        poll_load("a seventh bank load (synth.c:251)");
    }
    return __real_HSD_SynthSFXLoad(filename, bankID, cb, mode);
}

/* Attempt 2, R3: synth.c:471 "while (sfxGroupDataReaddressCounter) continue;" waits for the compaction transfers. */
void __real_HSD_SynthSFXBankDeflagSync(void);
void __wrap_HSD_SynthSFXBankDeflagSync(void)
{
    if (!s_mtba.loading) {
        if (sfxGroupDataReaddressCounter != 0) {
            refuse("a bank compaction (synth.c:471)");
            return;
        }
        __real_HSD_SynthSFXBankDeflagSync();
        return;
    }
    while (sfxGroupDataReaddressCounter != 0) {
        s_mtba.polls_471++;
        poll_load("a bank compaction (synth.c:471)");
    }
    __real_HSD_SynthSFXBankDeflagSync();
}

StKind __real_Stage_80225194(void);
StKind __wrap_Stage_80225194(void)
{
    return s_mtba.stkind_override >= 0 ? (StKind) s_mtba.stkind_override : __real_Stage_80225194();
}

/* ---- the debug log of the last step ---------------------------------------------------------------------------- */
static MtbAudioEvent* ev_add(void)
{
    if (s_mtba.nev == MTB_AUDIO_MAX_EVENTS) {
        s_mtba.ev_dropped++;
        return NULL;
    }
    memset(&s_mtba.ev[s_mtba.nev], 0, sizeof s_mtba.ev[0]);
    return &s_mtba.ev[s_mtba.nev++];
}

int __real_HSD_AudioSFXStartParam(int sound_id, u8 volume, u8 pan, int track, int channel);
int __wrap_HSD_AudioSFXStartParam(int sound_id, u8 volume, u8 pan, int track, int channel)
{
    int r;
    if (s_mtba.state == MTB_AUDIO_FAILED) {
        /* Attempt 2: what a DLL whose channel never started answers (no .sem: AXDriver_804D77B0 == 0, axdriver.c:693),
         * so a channel that failed half-way leaves the simulation of a channel that is OFF. */
        return -1;
    }
    r = __real_HSD_AudioSFXStartParam(sound_id, volume, pan, track, channel);
    if (s_mtba.state == MTB_AUDIO_ON) {
        MtbAudioEvent* e = ev_add();
        s_mtba.requests++;
        s_mtba.rejected += r == -1;
        if (e != NULL) {
            e->serial = s_mtba.serial + 1; /* the step being simulated */
            e->kind = MTB_AUDIO_EV_REQUEST;
            e->id = sound_id;
            e->result = r;
            e->callback = s_mtba.cb_index;
            e->track = track;
            e->channel = channel;
            e->vol = volume;
            e->vol2_pan = pan;
        }
    }
    return r;
}

int __real_HSD_SynthSFXPlayWithGroup(int sfx_id, u8 vol, u8 vol2, u8 pan, int priority, int itd_flag, int group,
                                     f32 pitch1, f32 pitch2, f32 mix_main, f32 mix_auxA, f32 mix_auxB);
int __wrap_HSD_SynthSFXPlayWithGroup(int sfx_id, u8 vol, u8 vol2, u8 pan, int priority, int itd_flag, int group,
                                     f32 pitch1, f32 pitch2, f32 mix_main, f32 mix_auxA, f32 mix_auxB)
{
    int r = __real_HSD_SynthSFXPlayWithGroup(sfx_id, vol, vol2, pan, priority, itd_flag, group, pitch1, pitch2,
                                             mix_main, mix_auxA, mix_auxB);
    if (s_mtba.state == MTB_AUDIO_ON) {
        MtbAudioEvent* e = ev_add();
        if (e != NULL) {
            e->serial = s_mtba.serial + 1;
            e->kind = MTB_AUDIO_EV_VOICE;
            e->id = sfx_id;
            e->result = r;
            e->callback = s_mtba.cb_index;
            e->track = group;
            e->channel = itd_flag;
            e->vol = vol;
            e->vol2_pan = ((uint32_t) vol2 << 8) | pan;
            e->pitch1 = pitch1;
            e->pitch2 = pitch2;
        }
    }
    return r;
}

/* Key-offs the game asks for (a fighter cutting its voice track, lbAudioAx_80023870 with 0x83D61; lbaudio_ax.c's sound
 * objects): logged like the requests, so the oracle can follow what the game silenced. */
void __real_HSD_AudioSFXKeyOffTrack(int track);
void __wrap_HSD_AudioSFXKeyOffTrack(int track)
{
    __real_HSD_AudioSFXKeyOffTrack(track);
    if (s_mtba.state == MTB_AUDIO_ON) {
        MtbAudioEvent* e = ev_add();
        if (e != NULL) {
            e->serial = s_mtba.serial + 1;
            e->kind = MTB_AUDIO_EV_KEYOFF_TRACK;
            e->id = track;
            e->callback = s_mtba.cb_index;
            e->track = track;
        }
    }
}

bool __real_HSD_AudioSFXKeyOff(int vid);
bool __wrap_HSD_AudioSFXKeyOff(int vid)
{
    bool r = __real_HSD_AudioSFXKeyOff(vid);
    if (s_mtba.state == MTB_AUDIO_ON) {
        MtbAudioEvent* e = ev_add();
        if (e != NULL) {
            e->serial = s_mtba.serial + 1;
            e->kind = MTB_AUDIO_EV_KEYOFF;
            e->id = vid;
            e->result = r ? 1 : 0;
            e->callback = s_mtba.cb_index;
        }
    }
    return r;
}

/* ---- loads ----------------------------------------------------------------------------------------------------- */
typedef struct LangSave {
    enum_t setting;
    u8 saved;
} LangSave;

static LangSave lang_us(void)
{
    LangSave l;
    l.setting = lbLang_GetLanguageSetting();
    l.saved = gmMainLib_GetGamePrefs()->saved_language;
    lbLang_SetLanguageSetting(LANG_US);
    gmMainLib_GetGamePrefs()->saved_language = LANG_US;
    return l;
}

static void lang_restore(LangSave l)
{
    gmMainLib_804D3EE0->language = (u8) l.setting;
    gmMainLib_GetGamePrefs()->saved_language = l.saved;
}

static void load_stats(void)
{
    mtbac_load_done(); /* v2.23: the longest load in ms is host side */
    if (s_mtba.polls > s_mtba.load_polls_max) {
        s_mtba.load_polls_max = s_mtba.polls;
    }
    if (s_mtba.load_reads > s_mtba.load_reads_max) {
        s_mtba.load_reads_max = s_mtba.load_reads;
    }
}

/* Runs one of the game's loaders with the transfers pumped and every wait bounded; then completes what is still in
 * flight (HSD_SynthInit's zero fill of the silence buffer is posted and never waited for). */
static int32_t __attribute__((noinline)) run_load(void (*loader)(void), const char* name)
{
    BOOL e;
    if (mtbo_arena_free() < MTBA_ARENA_MARGIN) {
        snprintf(s_mtba.why, sizeof s_mtba.why, "%s: only %u B of the engine's arena are free (a load needs %u)", name,
                 (unsigned) mtbo_arena_free(), (unsigned) MTBA_ARENA_MARGIN);
        mtbg_log("[mtb] audio: %s\n", s_mtba.why);
        return MTB_E_AUDIO;
    }
    e = OSDisableInterrupts(); /* TRUE when they were enabled; restored at once */
    OSRestoreInterrupts(e);
    s_mtba.enabled_at_load = e ? 1 : 0;
    s_mtba.loading = 1;
    s_mtba.polls = 0;
    s_mtba.idle_polls = 0;
    s_mtba.waits = 0;
    s_mtba.load_reads = 0;
    s_mtba.load_bytes = 0;
    s_mtba.load_aram = 0;
    s_mtba.load_expect = 0;
    s_mtba.load_opened = 0;
    s_mtba.loads++;
    mtbac_load_t0();
    if (__builtin_setjmp(s_mtba.jmp)) {
        s_mtba.loading = 0;
        s_mtba.jcount = 0;
        memset(s_mtba.jobs, 0, sizeof s_mtba.jobs); /* v2.23: the jobs and the jump buffer hold stack and code */
        memset(s_mtba.jmp, 0, sizeof s_mtba.jmp);   /* addresses; nothing reads them after the load */
        if (s_mtba.enabled_at_load) {
            OSEnableInterrupts(); /* the abort may have left devcom/synth inside OSDisableInterrupts */
        }
        load_stats();
        mtbg_log("[mtb] audio: %s abandoned: %s\n", name, s_mtba.why);
        return s_mtba.abort_code;
    }
    loader();
    pump();
    s_mtba.loading = 0;
    memset(s_mtba.jmp, 0, sizeof s_mtba.jmp); /* v2.23 */
    load_stats();
    if (s_mtba.load_aram < s_mtba.load_expect) {
        snprintf(s_mtba.why, sizeof s_mtba.why,
                 "%s: the game left a bank out of ARAM (%u of %u sample bytes; a bank larger than its slot?)", name,
                 (unsigned) s_mtba.load_aram, (unsigned) s_mtba.load_expect);
        mtbg_log("[mtb] audio: %s\n", s_mtba.why);
        return MTB_E_AUDIO;
    }
    mtbg_log("[mtb] audio: %s done (%u polls, %u waits, %u reads; ARAM %u B allocated, %u B written; %.1f ms)\n", name,
             (unsigned) s_mtba.polls, (unsigned) s_mtba.waits, (unsigned) s_mtba.load_reads, (unsigned) s_mtba.ar_high,
             (unsigned) s_mtba.aram_written, mtbac_load_total_ms());
    return MTB_OK;
}

static void fail(int32_t code)
{
    s_mtba.state = MTB_AUDIO_FAILED;
    s_mtba.error = code;
    s_mtba.booting = 0;
    s_mtba.loading = 0;
    s_mtba.jcount = 0;
    memset(s_mtba.jobs, 0, sizeof s_mtba.jobs); /* v2.23 */
    memset(s_mtba.jmp, 0, sizeof s_mtba.jmp);
    s_mtba.stkind_override = -1;
    mtbac_cache_clear();
    mtbg_log("[mtb] audio: the sound channel failed (%d): %s\n", (int) code, s_mtba.why);
}

int32_t mtba_init(const char* root)
{
    /* What lbAudioAx_8002838C and lbAudioAx_80028690 read: the .sem, main.ssm (bank 0), nr_name, pokemon and end
     * (bank 1) and nr_title (bank 2); lbaudio_ax.c ssm_files[0], [0x33], [1], [0x36], [2]. */
    static const char* const boot_files[] = { "smash2.sem", "main.ssm",  "nr_name.ssm",
                                               "pokemon.ssm", "end.ssm", "nr_title.ssm" };
    LangSave l;
    int32_t r;
    size_t i;

    if (mtbi_lifecycle() == 0 || s_mtba.state != MTB_AUDIO_OFF) {
        return MTB_E_STATE;
    }
    if (root == NULL || root[0] == '\0' || strlen(root) >= MTBA_ROOT_MAX) {
        return MTB_E_ARG;
    }
    mtbac_set_root(root); /* v2.23: host side (trailing separators dropped there) */
    if (s_mtba.loads == 0) {
        mtbac_load_session_reset(); /* the first init of this generation: a new session's maximum */
    }
    s_mtba.error = 0;
    s_mtba.why[0] = '\0';
    /* Attempt 2 (R2): every boot file read whole and checked before any game code runs; a missing, empty, truncated or
     * damaged one leaves the channel OFF, untouched, with the reason (and the init may be tried again). */
    mtbac_cache_clear();
    for (i = 0; i < sizeof boot_files / sizeof boot_files[0]; i++) {
        char path[64];
        uint32_t size = 0, aux = 0;
        int kind = 0;
        snprintf(path, sizeof path, "audio/us/%s", boot_files[i]);
        r = mtbac_open(mtbac_root(), path, &size, &aux, &kind, s_mtba.why, sizeof s_mtba.why);
        if (r != MTB_OK) {
            mtbg_log("[mtb] audio: %s\n", s_mtba.why);
            mtbac_cache_clear();
            mtbac_set_root("");
            s_mtba.error = r;
            return r;
        }
        if (kind == MTBA_KIND_SEM) {
            s_mtba.sem_banks = aux;
        }
    }
    s_mtba.booting = 1;
    l = lang_us();
    /* melee_main (gmmain.c:176) */
    r = run_load(lbAudioAx_8002838C, "lbAudioAx_8002838C (ARAM, synth, aux, banks)");
    if (r == MTB_OK && (!mtbx_audio_clock_ready() || !mtbx_audio_aram_ready())) {
        snprintf(s_mtba.why, sizeof s_mtba.why, "after the synth init the 5 ms callback is %s and ARAM %s",
                 mtbx_audio_clock_ready() ? "set" : "NOT set", mtbx_audio_aram_ready() ? "set" : "NOT set");
        r = MTB_E_AUDIO;
    }
    /* gmMainLib's setupAudioVideo (gmmain_lib.c:1335) */
    if (r == MTB_OK) {
        r = run_load(lbAudioAx_80028690, "lbAudioAx_80028690 (main.ssm, smash2.sem, announcer)");
    }
    if (r == MTB_OK && AXDriver_804D77B0 != (s32) s_mtba.sem_banks) {
        /* R2: the game must hold the checked .sem (axdriver.c:1029 returns quietly on an empty file) */
        snprintf(s_mtba.why, sizeof s_mtba.why, "the game holds %d banks of smash2.sem, the file has %u",
                 (int) AXDriver_804D77B0, (unsigned) s_mtba.sem_banks);
        r = MTB_E_AUDIO;
    }
    lang_restore(l);
    mtbac_cache_clear();
    if (r != MTB_OK) {
        fail(r);
        return r;
    }
    pc_audio_set_reverb(false); /* the dry mix of the first cut (docs/SOUNDS.md section 4) */
    s_mtba.booting = 0;
    s_mtba.state = MTB_AUDIO_ON;
    s_mtba.acc = 0;
    s_mtba.serial = 0;
    (void) mtbac_next_session(); /* v2.23: the id stays host side; the image only says there is one */
    s_mtba.has_session = 1;
    if (mtbi_lifecycle() == 2) {
        mtba_match_banks(); /* the fighters exist already */
        if (s_mtba.state != MTB_AUDIO_ON) {
            return s_mtba.error;
        }
    }
    return MTB_OK;
}

static uint64_t s_menu_banks;

void mtba_match_banks(void)
{
    LangSave l;
    int32_t r;
    if (s_mtba.state != MTB_AUDIO_ON) {
        return;
    }
    mtbac_cache_clear();
    s_mtba.booting = 1; /* the shims answer during the load */
    l = lang_us();
    s_mtba.stkind_override = St_Kind_Last; /* mtb_core.c mtbi_create_all: s_smd.rules.stkind (selected_stage stays unset) */
    s_menu_banks = 0;
    r = run_load(lbAudioAx_8002785C, "lbAudioAx_8002785C (fighter and stage banks)");
    s_mtba.stkind_override = -1;
    lang_restore(l);
    s_mtba.booting = 0;
    mtbac_cache_clear();
    if (r != MTB_OK) {
        fail(r);
    }
}

/* ---- the step -------------------------------------------------------------------------------------------------- */
void mtba_before_procs(void)
{
    if (s_mtba.state != MTB_AUDIO_ON) {
        return;
    }
    s_mtba.nev = 0;
    s_mtba.ev_dropped = 0;
    lbAudioAx_80027DF8(); /* gm_RunSimTick (gmscene.c), right before HSD_GObj_RunProcs */
}

void mtba_after_procs(void)
{
    int slot;
    int n = 0;
    float* out;
    int i;
    if (s_mtba.state != MTB_AUDIO_ON) {
        return;
    }
    slot = (int) ((s_mtba.serial + 1) % MTB_AUDIO_RING);
    out = s_mtba.ring[slot];
    s_mtba.acc += 10;
    while (s_mtba.acc >= 3) {
        s_mtba.acc -= 3;
        s_mtba.cb_index = n;
        mtbx_audio_render(out + n * MTBA_AX_FRAME * 2);
        n++;
        s_mtba.callbacks++;
    }
    s_mtba.cb_index = -1;
    s_mtba.serial++;
    s_mtba.ring_pairs[slot] = n * MTBA_AX_FRAME;
    s_mtba.ring_serial[slot] = s_mtba.serial;
    for (i = 0; i < s_mtba.nev; i++) {
        s_mtba.ev[i].dropped = s_mtba.ev_dropped;
    }
}

/* ---- pure reads ------------------------------------------------------------------------------------------------ */
int32_t mtba_status(MtbAudioStatus* o)
{
    uint32_t used = 0, running = 0;
    memset(o, 0, sizeof *o);
    o->magic = MTB_MAGIC;
    o->size = sizeof *o;
    o->state = s_mtba.state;
    o->error = s_mtba.error;
    o->step_serial = s_mtba.serial;
    o->sample_rate = MTBA_RATE;
    o->callbacks = s_mtba.callbacks;
    o->clock_ready = mtbx_audio_clock_ready();
    o->aram_alloc = s_mtba.ar_high;
    o->aram_written = s_mtba.aram_written;
    mtbx_audio_census(&used, &running);
    o->voices_used = used;
    o->voices_running = running;
    o->requests = s_mtba.requests;
    o->rejected = s_mtba.rejected;
    o->files_read = s_mtba.files_read;
    o->pcm_pairs = s_mtba.serial > 0 ? (uint32_t) s_mtba.ring_pairs[s_mtba.serial % MTB_AUDIO_RING] : 0;
    return MTB_OK;
}

int32_t mtba_read_pcm(float* out, int32_t cap_pairs)
{
    int slot;
    int32_t n;
    if (s_mtba.serial == 0) {
        return 0;
    }
    slot = (int) (s_mtba.serial % MTB_AUDIO_RING);
    n = s_mtba.ring_pairs[slot];
    if (out != NULL && cap_pairs > 0) {
        memcpy(out, s_mtba.ring[slot], (size_t) (n < cap_pairs ? n : cap_pairs) * 2 * sizeof(float));
    }
    return n;
}

int32_t mtba_read_pcm_since(uint32_t after, float* out, int32_t cap_pairs, uint32_t* newest)
{
    uint32_t s;
    int32_t total = 0;
    if (after > s_mtba.serial) {
        after = 0; /* a serial of an earlier session (mtb_reset): from the start of this one */
    }
    s = after;
    if (s_mtba.serial - s > MTB_AUDIO_RING) {
        s = s_mtba.serial - MTB_AUDIO_RING; /* older steps are gone */
    }
    while (s != s_mtba.serial) {
        int slot = (int) ((s + 1) % MTB_AUDIO_RING);
        int32_t n = s_mtba.ring_pairs[slot];
        if (s_mtba.ring_serial[slot] != s + 1) {
            break;
        }
        if (out != NULL) {
            if (total + n > cap_pairs) {
                break;
            }
            memcpy(out + (size_t) total * 2, s_mtba.ring[slot], (size_t) n * 2 * sizeof(float));
        }
        total += n;
        s++;
    }
    *newest = s;
    return total;
}

/* Attempt 2 (rollback): (after, min(upto, serial)], never back to 0 when `after` is above the serial (mtb.h). */
int32_t mtba_read_pcm_range(uint32_t after, uint32_t upto, float* out, int32_t cap_pairs, uint32_t* newest)
{
    uint32_t s, top;
    int32_t total = 0;
    *newest = after;
    if (s_mtba.state != MTB_AUDIO_ON || s_mtba.serial == 0) {
        return 0;
    }
    top = upto < s_mtba.serial ? upto : s_mtba.serial;
    if (after >= top) {
        return 0; /* nothing confirmed beyond what was played, or a restore went back below it */
    }
    s = after;
    if (s_mtba.serial - s > MTB_AUDIO_RING) {
        s = s_mtba.serial - MTB_AUDIO_RING; /* older steps are gone: *newest jumps over them */
        if (s >= top) {
            *newest = s;
            return 0;
        }
    }
    while (s != top) {
        int slot = (int) ((s + 1) % MTB_AUDIO_RING);
        int32_t n = s_mtba.ring_pairs[slot];
        if (s_mtba.ring_serial[slot] != s + 1) {
            break;
        }
        if (out != NULL) {
            if (total + n > cap_pairs) {
                break;
            }
            memcpy(out + (size_t) total * 2, s_mtba.ring[slot], (size_t) n * 2 * sizeof(float));
        }
        total += n;
        s++;
    }
    *newest = s;
    return total;
}

int32_t mtba_info(MtbAudioInfo* o)
{
    memset(o, 0, sizeof *o);
    o->magic = MTB_MAGIC;
    o->size = sizeof *o;
    o->version = MTB_AUDIO_INFO_VERSION;
    o->state = s_mtba.state;
    o->error = s_mtba.error;
    o->session = s_mtba.has_session ? mtbac_current_session() : 0;
    o->step_serial = s_mtba.serial;
    o->ring_oldest = s_mtba.serial == 0 ? 0 : (s_mtba.serial > MTB_AUDIO_RING ? s_mtba.serial - MTB_AUDIO_RING + 1 : 1);
    o->files_checked = mtbac_checked();
    o->loads = s_mtba.loads;
    o->loads_refused = s_mtba.loads_refused;
    o->load_ms_max = s_mtba.loads != 0 ? mtbac_load_ms_max() : 0;
    o->load_polls_max = s_mtba.load_polls_max;
    o->load_reads_max = s_mtba.load_reads_max;
    if (s_mtba.error != 0) {
        snprintf(o->why, sizeof o->why, "%s", s_mtba.why);
    }
    return MTB_OK;
}

int32_t mtba_events(MtbAudioEvent* out, int32_t cap)
{
    if (out != NULL && cap > 0) {
        memcpy(out, s_mtba.ev, (size_t) (s_mtba.nev < cap ? s_mtba.nev : cap) * sizeof(MtbAudioEvent));
    }
    return s_mtba.nev;
}

#ifdef MTBA_TEST
/* ---- test build only (MTB_CORE_CFLAGS=-DMTBA_TEST; never in the delivered DLL) --------------------------------------
 * mtb_audio_debug(kind) drives the paths R3 and R4 name, which no recording reaches, inside the fault guard, with the
 * channel ON (after mtb_create_fighters):
 *   1 seven HSD_SynthSFXLoad outside a load (synth.c:251 would spin at the 7th): all refused
 *   2 a guarded load that queues seven bank loads at once: the 7th waits at synth.c:251 until one completes
 *   3 a guarded load that removes the first bank-2 group and compacts bank 2: synth.c:471 waits for the readdress
 *   4 the same compaction outside a load: its transfers are refused, synth.c:471 is not entered
 *   5 seventy ARQPostRequest and an oversized ARAlloc outside a load (R4: 64 used to longjmp to a dead buffer)
 * Returns the result of the scenario (MTB_OK, an MTB_E_* or a count); the log says what happened. */
void lb_800195D0(void); /* lb_0195.h; the link redirects it to __wrap_lb_800195D0, as for the game's own callers */
static int s_dbg_kind;
static int32_t s_dbg_rc;

static void dbg_loader_seven(void)
{
    int i;
    for (i = 0; i < 7; i++) {
        HSD_SynthSFXLoad("/audio/us/mario.ssm", 2, NULL, 0);
    }
    HSD_SynthSFXWaitForLoadCompletion(lb_800195D0);
}

static void dbg_compact(void)
{
    int i;
    for (i = 0; i < s_mtba.nfiles; i++) {
        if (strstr(s_mtba.files[i], ".ssm") != NULL && strcmp(s_mtba.files[i], "audio/us/main.ssm") != 0 &&
            strcmp(s_mtba.files[i], "audio/us/nr_name.ssm") != 0 && strcmp(s_mtba.files[i], "audio/us/pokemon.ssm") != 0 &&
            strcmp(s_mtba.files[i], "audio/us/end.ssm") != 0 && strcmp(s_mtba.files[i], "audio/us/nr_title.ssm") != 0) {
            mtbg_log("[mtb] audio debug: removing the bank-2 group of %s (entry %d)\n", s_mtba.files[i], MTBA_ENTRY_BASE + i);
            HSD_SynthSFXGroupDataRemove(MTBA_ENTRY_BASE + i);
            break;
        }
    }
    HSD_SynthSFXBankDeflag(2);
    mtbg_log("[mtb] audio debug: after HSD_SynthSFXBankDeflag(2), %d readdress transfers in flight\n",
             (int) sfxGroupDataReaddressCounter);
    HSD_SynthSFXBankDeflagSync();
    mtbg_log("[mtb] audio debug: HSD_SynthSFXBankDeflagSync returned with %d in flight\n", (int) sfxGroupDataReaddressCounter);
}

static int32_t dbg_run(void* ctx)
{
    int32_t r = 0;
    int i;
    uint32_t refused0 = s_mtba.loads_refused;
    (void) ctx;
    switch (s_dbg_kind) {
    case 1:
        for (i = 0; i < 7; i++) {
            r += HSD_SynthSFXLoad("/audio/us/mario.ssm", 2, NULL, 0) == -1;
        }
        mtbg_log("[mtb] audio debug 1: %d of 7 loads refused outside a load, %d queued\n", (int) r, (int) HSD_Synth_804D772C);
        return r == 7 && HSD_Synth_804D772C == 0 ? (int32_t) (s_mtba.loads_refused - refused0) : MTB_E_INTERNAL;
    case 2:
    case 3: {
        LangSave l = lang_us();
        s_mtba.booting = 1;
        r = run_load(s_dbg_kind == 2 ? dbg_loader_seven : dbg_compact,
                     s_dbg_kind == 2 ? "debug: seven bank loads at once" : "debug: bank-2 compaction");
        s_mtba.booting = 0;
        lang_restore(l);
        mtbac_cache_clear();
        mtbg_log("[mtb] audio debug %d: run_load -> %d (%u polls, %u of them for synth.c:251, %u for :471; %d loads queued, "
                 "%d readdress in flight; why '%s')\n", s_dbg_kind, (int) r, (unsigned) s_mtba.polls,
                 (unsigned) s_mtba.polls_251, (unsigned) s_mtba.polls_471, (int) HSD_Synth_804D772C,
                 (int) sfxGroupDataReaddressCounter, r ? s_mtba.why : "");
        return r;
    }
    case 4:
        dbg_compact();
        mtbg_log("[mtb] audio debug 4: %u refused, %d readdress in flight\n", (unsigned) (s_mtba.loads_refused - refused0),
                 (int) sfxGroupDataReaddressCounter);
        return (int32_t) (s_mtba.loads_refused - refused0);
    case 5: {
        static ARQRequest req[70];
        static u8 src[64];
        for (i = 0; i < 70; i++) {
            ARQPostRequest(&req[i], 0, ARAM_DIR_MRAM_TO_ARAM, 1, (uintptr_t) src, 0x4000, 32, NULL);
        }
        r = (int32_t) ARAlloc(0xFFFFFFF0u);
        mtbg_log("[mtb] audio debug 5: %u refused, ARAlloc(huge) = %d, %d jobs queued\n",
                 (unsigned) (s_mtba.loads_refused - refused0), (int) r, s_mtba.jcount);
        return r == 0 && s_mtba.jcount == 0 ? (int32_t) (s_mtba.loads_refused - refused0) : MTB_E_INTERNAL;
    }
    default:
        return MTB_E_ARG;
    }
}

__declspec(dllexport) int32_t mtb_audio_debug(int32_t kind)
{
    s_dbg_kind = kind;
    s_dbg_rc = mtbg_guarded(dbg_run, NULL);
    return s_dbg_rc;
}
#endif

/* Menu/results audio advances AX without running fighter or world procs. */
static void load_menu_banks(void)
{
    lbAudioAx_8002702C(2, s_menu_banks);
    lbAudioAx_80027168();
    lbAudioAx_80027648();
}

int32_t mtba_play_sound(int32_t id, int32_t track)
{
    if (s_mtba.state != MTB_AUDIO_ON) return MTB_E_STATE;
    /* Scene-specific announcer banks share bank 2 with fighter/stage samples.
     * Keep the match banks; add only the requested narrator bank (2..5). */
    if ((id >= 20000 && id < 60000) || (id >= 0xB7 && id <= 0xDA)) {
        /* mnCharSel_Init: bank 3 (nr_menu) also supplies the CSS portrait cues. */
        uint64_t bank = (uint64_t) 1 << ((id >= 0xB7 && id <= 0xDA) ? 3 : id / 10000);
        if (!(s_menu_banks & bank)) {
            int32_t r;
            LangSave l = lang_us();
            s_menu_banks |= bank;
            s_mtba.booting = 1;
            r = run_load(load_menu_banks, "menu narrator bank");
            s_mtba.booting = 0;
            lang_restore(l);
            mtbac_cache_clear();
            if (r != MTB_OK) { fail(r); return r; }
        }
    }
    if (id >= 0x7C830 && id <= 0x7C851 && track == 0)
        (void) lbAudioAx_800243F4(id);
    else
        (void) lbAudioAx_80023870(id, 0x7F, 0x40, track);
    return MTB_OK;
}

int32_t mtba_menu_tick(void)
{
    if (s_mtba.state != MTB_AUDIO_ON) return MTB_E_STATE;
    mtba_before_procs();
    mtba_after_procs();
    return MTB_OK;
}
