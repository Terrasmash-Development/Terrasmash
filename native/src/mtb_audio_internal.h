// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_audio_internal.h -- v2.9 (agent:w1-sounds): between the sound channel's files. mtb_audio.c (game side,
 * game flags, rollback sections), mtb_audio_ax.c (src/pc/audio.c compiled into the DLL), mtb_audio_api.c (the
 * exports, compiled like mtb_guard.c) and the two hooks in mtb_core.c. */
#ifndef MTB_AUDIO_INTERNAL_H
#define MTB_AUDIO_INTERNAL_H

#include <stddef.h>
#include <stdint.h>

#include "mtb.h"

#ifdef __cplusplus
extern "C" {
#endif

#define MTBA_AX_FRAME 160 /* samples per 5 ms AX frame (src/pc/audio.c AX_FRAME) */
#define MTBA_RATE 32000   /* AX output rate (AX_RATE) */
#define MTBA_MAX_CB 4     /* 5 ms callbacks in one 60 Hz step: 3, 3, 4 */
#define MTBA_STEP_PAIRS (MTBA_MAX_CB * MTBA_AX_FRAME) /* most stereo pairs one step produces: 640 */

/* mtb_audio_ax.c */
void mtbx_audio_render(float* out); /* one AX frame: the synth callback + the mix, MTBA_AX_FRAME pairs */
int mtbx_audio_clock_ready(void);
int mtbx_audio_aram_ready(void);
void mtbx_audio_census(uint32_t* used, uint32_t* running);

/* mtb_audio.c: game side; everything that runs game code is called inside the guard */
int32_t mtba_init(const char* root);            /* mtb_audio_init_headless */
void mtba_match_banks(void);                     /* hook: mtbi_create_all, where fn_8016E730 calls lbAudioAx_8002785C */
void mtba_before_procs(void);                    /* hook: mtbi_step_pads, before HSD_GObj_RunProcs (gm_RunSimTick) */
void mtba_after_procs(void);                     /* hook: mtbi_step_pads, after HSD_GObj_RunProcs */
int32_t mtba_status(MtbAudioStatus* out);
int32_t mtba_read_pcm(float* out, int32_t cap_pairs);
int32_t mtba_read_pcm_since(uint32_t after, float* out, int32_t cap_pairs, uint32_t* newest);
int32_t mtba_events(MtbAudioEvent* out, int32_t cap);
int32_t mtba_info(MtbAudioInfo* out);           /* v2.9 attempt 2 (agent:snd-harden) */
int32_t mtba_read_pcm_range(uint32_t after, uint32_t upto, float* out, int32_t cap_pairs, uint32_t* newest);

/* ---- v2.9 attempt 2 (agent:snd-harden): mtb_audio_check.c, the checks of the sound files (host side, not renamed) ----
 * The limits are the English disc's values (docs/SOUNDS.md "Intento 2", measured with fmtscan.py) with a wide margin:
 * a file outside them is not one Melee shipped, and the loaders would misread it. */
#define MTBA_ROOT_MAX 900
#define MTBA_SEM_MAX (256u * 1024u)        /* smash2.sem: 132184 B */
#define MTBA_SEM_BANKS 256u                /* banks in the .sem: 55 */
#define MTBA_SEM_SCRIPTS 16384u            /* scripts: 4035 */
#define MTBA_SEM_RUN 1024u                 /* commands in a row without a wait: 164 (bounds the interpreter's work per tick) */
#define MTBA_SEM_STEPS 4096u               /* commands of one script before it ends or repeats: 1478 */
#define MTBA_SEM_TOTAL (1u << 18)          /* commands of all the scripts: 129368 (bounds the check's time) */
#define MTBA_SSM_MAX (4u * 1024u * 1024u)  /* a .ssm: 2065152 B (main.ssm) */
#define MTBA_SSM_HEAD 65536u               /* entry stream: 19312 B (main.ssm) */
#define MTBA_SSM_ENTRIES 1024u             /* entries: 246 (main.ssm) */
#define MTBA_SSM_BASE 65535u               /* first sound id: 0..1533 */
#define MTBA_RATE_MIN 1000u                /* sample rates: 8000..48000 Hz */
#define MTBA_RATE_MAX 96000u
#define MTBA_CACHE_FILES 32                /* files one load may open: 6 at boot */
#define MTBA_KIND_SEM 1
#define MTBA_KIND_SSM 2
int32_t mtbac_check_sem(const uint8_t* b, uint32_t n, uint32_t* banks, char* why, size_t cap);
int32_t mtbac_check_ssm(const char* name, const uint8_t* b, uint32_t n, uint32_t* sample_bytes, char* why, size_t cap);
/* Reads <root>\<path> whole (once per load), checks it, keeps it: MTB_OK, or MTB_E_FILES with the reason in why. */
int32_t mtbac_open(const char* root, const char* path, uint32_t* size, uint32_t* aux, int* kind, char* why, size_t cap);
int mtbac_read(const char* path, uint32_t offset, void* dst, uint32_t length); /* 1 copied, 0 not found, -1 past the end */
void mtbac_cache_clear(void);
uint32_t mtbac_checked(void);
uint32_t mtbac_next_session(void);
double mtbac_now_ms(void);

/* ---- v2.23 (agent:engine-details): what of the sound channel stays out of the heap and out of the rollback image ----
 * src/mtb_details.c (rollback state, section .mlb$N): the pool audio.c's calloc/free become (mtb_audio_ax.c). Melee's
 * two aux effects take 127,880 B of it. */
#define MTBX_POOL_BYTES (160u * 1024u)
void* mtbx_pool_calloc(size_t n, size_t size);
void mtbx_pool_free(void* p);
uint32_t mtbx_pool_stats(uint32_t* used, uint32_t* high, uint32_t* refused); /* returns the blocks handed out now */
/* mtb_audio_check.c (host side, not renamed): the audio root, the guarded loads' wall-clock timings and the session id,
 * which differ between machines or processes and so must not be in the rollback image. */
void mtbac_set_root(const char* root); /* copied (it fits: mtba_init checked), trailing separators dropped; "" clears */
const char* mtbac_root(void);
void mtbac_load_t0(void);              /* a guarded load starts */
void mtbac_load_io(double ms);         /* time it spent reading and checking files (not bounded) */
double mtbac_load_elapsed_ms(void);    /* since the start, without that file time (what MTBA_LOAD_MS bounds) */
double mtbac_load_total_ms(void);      /* since the start */
void mtbac_load_done(void);            /* the load ended: the session's maximum, in ms rounded up */
uint32_t mtbac_load_ms_max(void);
void mtbac_load_session_reset(void);   /* the first init after mtb_init / mtb_reset: the maximum back to 0 */
uint32_t mtbac_current_session(void);  /* the id mtbac_next_session handed out last (0: none yet) */

int32_t mtba_play_sound(int32_t id, int32_t track);
int32_t mtba_menu_tick(void);

/* mtb_core.c: the lifecycle state (0 none, 1 booted, 2 fighters) */
int mtbi_lifecycle(void);

/* mtb_guard.c: run fn(ctx) inside the fault guard (MTB_E_PANIC / MTB_E_CRASH / MTB_E_FAULTED) */
int32_t mtbg_guarded(int32_t (*fn)(void*), void* ctx);

#ifdef __cplusplus
}
#endif
#endif
