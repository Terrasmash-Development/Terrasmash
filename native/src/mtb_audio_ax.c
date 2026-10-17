// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_audio_ax.c -- v2.9 (agent:w1-sounds): the port's software AX mixer, src/pc/audio.c, compiled UNCHANGED into
 * melee_core.dll (the same way fc_clear.cpp includes file_cache.cpp), plus the few things the headless DLL needs
 * from its statics. Compiled with audio.c's own flags (build-win/compile_commands.json) and renamed into the
 * rollback sections like every other port object, so s_voices, the aux busses and the callback pointer are part
 * of the image mtb_reset restores.
 *
 * Headless, without editing audio.c: the game's own HSD_SynthInit calls AXInit (synth.c), which does the four
 * device-free steps (s_voices zeroed, vpb.index = i, s_aram = aurora_aram_base(), the mutex) and then asks SDL
 * for a device. The SDL calls below answer "no device", so AXInit returns right there: no SDL subsystem, no audio
 * thread, no audio_pull callback. The mixing is done by mtbx_audio_render, from mtb_step, on the caller's thread
 * (mtb.h: one thread). audio.c is GPL-3.0-or-later like the rest of the port compiled into this DLL; nothing of it
 * goes into the mod's .tmod. */
/* v2.23 (agent:engine-details, docs/ENGINE_RESIDUALS_3.md "Detalles del motor antes de la integracion 2"): two things of
 * audio.c must not reach the heap or the rollback image (docs/INTEGRATION_WAVE1.md 2.4, docs/ENGINE_STATE_HASH.md 3.4).
 * They are changed here, around the #include, and audio.c itself stays unchanged:
 * - its AXFX delay lines (its only calloc/free) come from mtb_details.c's pool, inside the image, not from the host heap:
 *   no leak at mtb_reset, no heap address in s_revstd_work / AXDriver_804C61E0, and a restore rewinds the lines too;
 * - its recursive mutex is not used: s_audio_mutex was a winpthreads object on the heap (its address in the image, a new
 *   one after every mtb_reset). This DLL has no audio thread (AXInit gets no SDL device, see above; mtb.h: one thread),
 *   so audio_lock / audio_unlock are no-ops and s_audio_mutex / s_audio_mutex_once stay 0.
 * audio.c's own headers come first, as audio.c includes them (with its _GNU_SOURCE), so the macros rename only audio.c's
 * calls, never a header's declaration. */
#define _GNU_SOURCE
#include <dolphin/ai.h>
#include "pc/pc.h"
#include "pc/music_stream.h"
#include <dolphin/ar.h>
#include <dolphin/ax.h>
#include <dolphin/axfx.h>
#include <dolphin/os.h>
#include <SDL3/SDL.h>
#include <math.h>
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#if defined(__SSE2__) || defined(_M_X64) || (defined(_M_IX86_FP) && _M_IX86_FP >= 2)
#include <emmintrin.h>
#elif defined(__ARM_NEON) || defined(__aarch64__)
#include <arm_neon.h>
#endif

#include "mtb_audio_internal.h"

#define calloc(n, size) mtbx_pool_calloc((n), (size))
#define free(p) mtbx_pool_free(p)
#define pthread_once(o, f) ((void) (o), (void) (f), 0)
#define pthread_mutex_lock(m) ((void) (m), 0)
#define pthread_mutex_unlock(m) ((void) (m), 0)
#include <pc/audio.c>
#undef calloc
#undef free
#undef pthread_once
#undef pthread_mutex_lock
#undef pthread_mutex_unlock

/* One AX frame (5 ms, AX_FRAME = 160 stereo float pairs): the synth's 5 ms callback (s_frame_callback, which
 * HSD_SynthInit registered as HSD_SynthCallback) and then the mix of every running voice. */
void mtbx_audio_render(float* out)
{
    render_frame(out);
}

int mtbx_audio_clock_ready(void)
{
    return s_frame_callback != NULL;
}

int mtbx_audio_aram_ready(void)
{
    return s_aram != NULL;
}

void mtbx_audio_census(uint32_t* used, uint32_t* running)
{
    uint32_t u = 0, r = 0;
    int i;
    for (i = 0; i < AX_VOICES; i++) {
        if (s_voices[i].used) {
            u++;
            r += s_voices[i].vpb.pb.state == 1;
        }
    }
    *used = u;
    *running = r;
}

_Static_assert(AX_FRAME == MTBA_AX_FRAME, "AX frame size");
_Static_assert(AX_RATE == MTBA_RATE, "AX rate");

/* ---- SDL3, answered by a DLL that has no audio device (audio.c is the only user) ---------------------------- */
bool SDLCALL SDL_InitSubSystem(SDL_InitFlags flags)
{
    (void) flags;
    return false;
}

const char* SDLCALL SDL_GetError(void)
{
    return "melee_core.dll is headless (no audio device): mtb_step mixes, the host reads mtb_read_pcm";
}

SDL_AudioStream* SDLCALL SDL_OpenAudioDeviceStream(SDL_AudioDeviceID devid, const SDL_AudioSpec* spec,
                                                    SDL_AudioStreamCallback callback, void* userdata)
{
    (void) devid;
    (void) spec;
    (void) callback;
    (void) userdata;
    return NULL;
}

bool SDLCALL SDL_SetAudioStreamGain(SDL_AudioStream* stream, float gain)
{
    (void) stream;
    (void) gain;
    return false;
}

bool SDLCALL SDL_ResumeAudioStreamDevice(SDL_AudioStream* stream)
{
    (void) stream;
    return false;
}

void SDLCALL SDL_DestroyAudioStream(SDL_AudioStream* stream)
{
    (void) stream;
}

bool SDLCALL SDL_PutAudioStreamData(SDL_AudioStream* stream, const void* buf, int len)
{
    (void) stream;
    (void) buf;
    (void) len;
    return false;
}
