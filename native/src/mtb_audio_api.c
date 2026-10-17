// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_audio_api.c -- v2.9 (agent:w1-sounds): the exports of the sound channel (mtb.h, "sounds (v2.9)").
 * Compiled like mtb_guard.c (no game flags, not renamed): it only checks arguments and runs mtb_audio.c inside the
 * fault guard (mtbg_guarded), so a fault in the game's sound code returns MTB_E_PANIC / MTB_E_CRASH like any call. */
#include <stdint.h>
#include <string.h>

#define MTB_BUILD 1
#include "mtb_internal.h"
#include "mtb_audio_internal.h"

static int32_t call_init(void* ctx)
{
    return mtba_init((const char*) ctx);
}

MTB_API int32_t mtb_audio_init_headless(const char* audio_root)
{
    if (audio_root == NULL || audio_root[0] == '\0') {
        return MTB_E_ARG;
    }
    return mtbg_guarded(call_init, (void*) audio_root);
}

static int32_t call_status(void* ctx)
{
    return mtba_status((MtbAudioStatus*) ctx);
}

MTB_API int32_t mtb_audio_status(MtbAudioStatus* out)
{
    if (out == NULL || out->size != sizeof(MtbAudioStatus)) {
        return MTB_E_ARG;
    }
    return mtbg_guarded(call_status, out);
}

struct pcm_args {
    float* out;
    int32_t cap;
    uint32_t after;
    uint32_t* newest;
};

static int32_t call_pcm(void* ctx)
{
    struct pcm_args* a = (struct pcm_args*) ctx;
    return mtba_read_pcm(a->out, a->cap);
}

MTB_API int32_t mtb_read_pcm(float* out, int32_t cap_pairs)
{
    struct pcm_args a = { out, cap_pairs, 0, NULL };
    if (cap_pairs < 0) {
        return MTB_E_ARG;
    }
    if (out == NULL) {
        a.cap = 0;
    }
    return mtbg_guarded(call_pcm, &a);
}

static int32_t call_pcm_since(void* ctx)
{
    struct pcm_args* a = (struct pcm_args*) ctx;
    return mtba_read_pcm_since(a->after, a->out, a->cap, a->newest);
}

MTB_API int32_t mtb_read_pcm_since(uint32_t after_serial, float* out, int32_t cap_pairs, uint32_t* newest_serial)
{
    struct pcm_args a = { out, cap_pairs, after_serial, newest_serial };
    if (newest_serial == NULL || cap_pairs < 0 || (out != NULL && cap_pairs < MTB_AUDIO_MAX_PAIRS_PER_STEP)) {
        return MTB_E_ARG;
    }
    return mtbg_guarded(call_pcm_since, &a);
}

struct ev_args {
    MtbAudioEvent* out;
    int32_t cap;
};

static int32_t call_events(void* ctx)
{
    struct ev_args* a = (struct ev_args*) ctx;
    return mtba_events(a->out, a->cap);
}

MTB_API int32_t mtb_audio_events(MtbAudioEvent* out, int32_t cap)
{
    struct ev_args a = { out, cap };
    if (cap < 0) {
        return MTB_E_ARG;
    }
    if (out == NULL) {
        a.cap = 0;
    }
    return mtbg_guarded(call_events, &a);
}

/* ---- v2.9 attempt 2 (agent:snd-harden): mtb.h, block "sounds, attempt 2 (v2.9)" ------------------------------------ */
static int32_t call_info(void* ctx)
{
    return mtba_info((MtbAudioInfo*) ctx);
}

MTB_API int32_t mtb_audio_info(MtbAudioInfo* out)
{
    if (out == NULL || out->size != sizeof(MtbAudioInfo)) {
        return MTB_E_ARG;
    }
    return mtbg_guarded(call_info, out);
}

struct range_args {
    uint32_t after;
    uint32_t upto;
    float* out;
    int32_t cap;
    uint32_t* newest;
};

static int32_t call_pcm_range(void* ctx)
{
    struct range_args* a = (struct range_args*) ctx;
    return mtba_read_pcm_range(a->after, a->upto, a->out, a->cap, a->newest);
}

MTB_API int32_t mtb_read_pcm_range(uint32_t after_serial, uint32_t upto_serial, float* out, int32_t cap_pairs,
                                   uint32_t* newest_serial)
{
    struct range_args a = { after_serial, upto_serial, out, cap_pairs, newest_serial };
    if (newest_serial == NULL || cap_pairs < 0 || (out != NULL && cap_pairs < MTB_AUDIO_MAX_PAIRS_PER_STEP)) {
        return MTB_E_ARG;
    }
    return mtbg_guarded(call_pcm_range, &a);
}

struct menu_sound_args { int32_t id, track; };
static int32_t call_menu_sound(void* ctx)
{
    struct menu_sound_args* a = (struct menu_sound_args*) ctx;
    return mtba_play_sound(a->id, a->track);
}
MTB_API int32_t mtb_audio_play_sound(int32_t id, int32_t track)
{
    struct menu_sound_args a = { id, track };
    if (id < 0 || id > 0x83D61 || track < 0 || track > 255) return MTB_E_ARG;
    return mtbg_guarded(call_menu_sound, &a);
}
static int32_t call_menu_tick(void* ctx)
{
    (void) ctx;
    return mtba_menu_tick();
}
MTB_API int32_t mtb_audio_menu_tick(void)
{
    return mtbg_guarded(call_menu_tick, NULL);
}