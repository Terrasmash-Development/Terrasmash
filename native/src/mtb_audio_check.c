// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_audio_check.c -- v2.9 attempt 2 (agent:snd-harden): the sound channel's defence against damaged sound files.
 * MeleeTerraria docs/SOUNDS.md, "Intento 2" (R1, R2 of docs/VERIFY_sounds_impl.md section 8).
 *
 * Melee's loaders trust their files: AXDriver_8038DA70 (axdriver.c) walks smash2.sem's five tables with the counts it
 * finds in them and rewrites the offsets in place; the interpreter (AXDriverInterp) runs a script until it reaches a
 * command with a wait, and its loop command jumps back by whatever the word says; HSD_SynthSFXLoad's callbacks
 * (synth.c) allocate and read the sizes a .ssm header names, copy its entry stream entry by entry, and play an entry
 * with as many AX voices as it says into an array of two (HSD_Synth_80389334, `AXVPB* voices[2]`). A damaged file can
 * therefore read or write outside its buffers (a crash: the engine is faulted until mtb_reset), ask the arena for
 * gigabytes (a panic: the same), make the loaders read past the end of the file for seconds (R1) or load without an
 * error and leave the channel silent (R2), or make a script spin without a wait inside one 5 ms callback (a hang).
 *
 * So every sound file is read WHOLE and checked here before the game sees one byte of it, against what the game's
 * own code does with it (the limits are the disc's values with a wide margin, docs/SOUNDS.md "Intento 2"). A file
 * that passes is kept in memory for the rest of that load and the game's reads are served from that copy, so what was
 * checked is what is loaded (and a load no longer touches the disc for every chunk). A file that fails is never
 * opened for the game: the load stops at once with MTB_E_FILES and the reason, in a few milliseconds.
 *
 * Compiled like mtb_guard.c / mtb_audio_api.c (host C, no game flags, NOT renamed into the rollback sections): the
 * checks are pure functions of the bytes; the cache is host heap that lives only inside one load (cleared by
 * mtb_audio.c at the start and the end of every load); the session counter must survive mtb_reset and a rollback. */
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define MTB_BUILD 1
#include "mtb_internal.h"
#include "mtb_audio_internal.h"

#include <windows.h>

/* ---- big-endian reads ------------------------------------------------------------------------------------------- */
static uint32_t be32(const uint8_t* b, uint32_t o)
{
    return ((uint32_t) b[o] << 24) | ((uint32_t) b[o + 1] << 16) | ((uint32_t) b[o + 2] << 8) | b[o + 3];
}

static uint32_t be16(const uint8_t* b, uint32_t o)
{
    return ((uint32_t) b[o] << 8) | b[o + 1];
}

#define WHY(...) (snprintf(why, cap, __VA_ARGS__), MTB_E_FILES)

/* ---- smash2.sem ----------------------------------------------------------------------------------------------------
 * AXDriver_8038DA70 (axdriver.c:1011-1104): five tables, each an s32 count then count words: A (raw), B (offsets,
 * relocated in place), C = AXDriver_804D77B0 banks (each the index of its first script), D = AXDriver_804D77B8 scripts
 * (offsets of the command streams, relocated in place), E (offsets, relocated in place). A negative count walks the
 * reader backwards, a large one off the end; both are refused. HSD_AudioSFXStartParam (axdriver.c:690-711) indexes D
 * with `sound_id % 10000 + C[bank]` after checking only the upper bounds, so every C entry must lie in [0, D]. */

/* parseWait (axdriver.c:314-346): the 5 ms ticks a command waits after it runs; 0 = the interpreter goes on. */
static uint32_t sem_wait(uint32_t type, uint32_t w)
{
    switch (type) {
    case 0:
        return w & 0xFFFFFF;
    case 6: case 7: case 8: case 9: case 10: case 11: case 16: case 17: case 18: case 19:
        return (w >> 8) & 0xFFFF;
    case 12: case 13:
        return (w >> 16) & 0xFF;
    default:
        return 0;
    }
}

/* One script run like AXDriverInterp (axdriver.c:352-493), without the sound: only what moves the command pointer.
 * The interpreter runs commands until one waits (the next tick resumes after it) or a 14/15 ends the machine; 2 sets
 * the loop count x2A (a u16; 0 = loop forever, flag 0x100000, never cleared); 3 jumps back by its low 24 bits (in
 * words) while that flag is set or x2A != 0, decrementing x2A. Every other type only changes the sound (or nothing),
 * then the pointer moves one word on. The run is deterministic, so it is followed until the script ends, or comes back
 * to a waiting command in a state it already had (it then repeats forever, waiting each time: allowed, a looping
 * sound), or breaks a rule:
 *   - a command outside the file, or a jump before its start (the console would read whatever follows the buffer);
 *   - more than MTBA_SEM_RUN commands in a row with no wait (they all run inside one 5 ms callback: a loop like that
 *     is a hang of the game thread; the disc's longest run is 164);
 *   - a loop command before any count was set in this script (x2A would be whatever the previous sound left in that
 *     machine; the disc never does it);
 *   - more than MTBA_SEM_STEPS commands before ending or repeating (the disc's longest script needs 1478). */
typedef struct SeenSet {
    uint64_t* key;
    uint32_t* gen;
    uint32_t mask;
} SeenSet;

static int seen_add(SeenSet* s, uint32_t gen, uint64_t key) /* 1 = it was already there */
{
    uint32_t h = (uint32_t) ((key * 0x9E3779B97F4A7C15ull) >> 40) & s->mask;
    for (;;) {
        if (s->gen[h] != gen) {
            s->gen[h] = gen;
            s->key[h] = key;
            return 0;
        }
        if (s->key[h] == key) {
            return 1;
        }
        h = (h + 1) & s->mask;
    }
}

int32_t mtbac_check_sem(const uint8_t* b, uint32_t n, uint32_t* banks_out, char* why, size_t cap)
{
    static const char* const tname[5] = { "A", "B", "C (banks)", "D (scripts)", "E" };
    uint32_t tbl[5], cnt[5];
    uint32_t off = 0;
    uint32_t i, t;
    uint32_t total = 0;
    SeenSet seen;
    int32_t rc = MTB_OK;

    if (n < 20) {
        return WHY("smash2.sem: %u B, shorter than its five table counts (20 B)", (unsigned) n);
    }
    if (n > MTBA_SEM_MAX) {
        return WHY("smash2.sem: %u B, more than %u B (the disc's is 132184 B)", (unsigned) n, (unsigned) MTBA_SEM_MAX);
    }
    for (t = 0; t < 5; t++) {
        uint32_t c;
        if (n - off < 4) {
            return WHY("smash2.sem: table %s's count at %u is past the end (%u B)", tname[t], (unsigned) off, (unsigned) n);
        }
        c = be32(b, off);
        if (c > 0x7FFFFFFFu) {
            return WHY("smash2.sem: table %s has a negative count (%d)", tname[t], (int) c);
        }
        if (c > (n - off - 4) / 4) {
            return WHY("smash2.sem: table %s (%u entries at %u) runs past the end of the file (%u B)", tname[t],
                       (unsigned) c, (unsigned) off, (unsigned) n);
        }
        tbl[t] = off + 4;
        cnt[t] = c;
        off += 4 + 4 * c;
    }
    if (cnt[2] == 0 || cnt[2] > MTBA_SEM_BANKS) {
        return WHY("smash2.sem: %u banks (the disc's has 55; 1..%u accepted)", (unsigned) cnt[2], (unsigned) MTBA_SEM_BANKS);
    }
    if (cnt[3] == 0 || cnt[3] > MTBA_SEM_SCRIPTS) {
        return WHY("smash2.sem: %u scripts (the disc's has 4035; 1..%u accepted)", (unsigned) cnt[3],
                   (unsigned) MTBA_SEM_SCRIPTS);
    }
    for (i = 0; i < cnt[2]; i++) {
        uint32_t v = be32(b, tbl[2] + 4 * i);
        if (v > cnt[3] || (i > 0 && v < be32(b, tbl[2] + 4 * (i - 1)))) {
            return WHY("smash2.sem: bank %u starts at script %u (outside 0..%u or before the previous bank)", (unsigned) i,
                       (unsigned) v, (unsigned) cnt[3]);
        }
    }
    for (t = 1; t < 5; t += 3) { /* B and E: relocated in place; nothing reads through them, but they must point inside */
        for (i = 0; i < cnt[t]; i++) {
            if (be32(b, tbl[t] + 4 * i) >= n) {
                return WHY("smash2.sem: table %s entry %u points past the end of the file", tname[t], (unsigned) i);
            }
        }
    }
    for (i = 0; i < cnt[3]; i++) {
        uint32_t s = be32(b, tbl[3] + 4 * i);
        if ((s & 3) != 0 || s > n - 4) {
            return WHY("smash2.sem: script %u starts at %u (not a word inside the file)", (unsigned) i, (unsigned) s);
        }
    }

    seen.mask = 2u * MTBA_SEM_STEPS - 1u; /* a power of two above twice the most states one script may record */
    seen.key = (uint64_t*) malloc(sizeof(uint64_t) * (seen.mask + 1u));
    seen.gen = (uint32_t*) calloc(seen.mask + 1u, sizeof(uint32_t));
    if (seen.key == NULL || seen.gen == NULL) {
        free(seen.key);
        free(seen.gen);
        return WHY("smash2.sem: no host memory to check the scripts");
    }
    for (i = 0; i < cnt[3] && rc == MTB_OK; i++) {
        uint32_t pc = be32(b, tbl[3] + 4 * i) / 4; /* in words */
        uint32_t x2a = 0;
        int counted = 0, forever = 0;
        uint32_t steps = 0, run = 0;
        for (;;) {
            uint32_t w, type;
            if (++steps > MTBA_SEM_STEPS || ++total > MTBA_SEM_TOTAL) {
                rc = WHY("smash2.sem: script %u does not end nor repeat within %u commands (%u in all the scripts)",
                         (unsigned) i, (unsigned) MTBA_SEM_STEPS, (unsigned) total);
                break;
            }
            if ((uint64_t) pc * 4u + 4u > n) {
                rc = WHY("smash2.sem: script %u runs past the end of the file (word %u)", (unsigned) i, (unsigned) pc);
                break;
            }
            w = be32(b, pc * 4);
            type = w >> 24;
            if (sem_wait(type, w) != 0) {
                /* the state the next tick starts from: x2A only matters while the loop is not "forever" */
                uint64_t key = ((uint64_t) pc << 18) | (forever ? 0x20000u : x2a);
                if (seen_add(&seen, i + 1, key)) {
                    break; /* it repeats, waiting each time: fine */
                }
                run = 0;
            } else if (++run > MTBA_SEM_RUN) {
                rc = WHY("smash2.sem: script %u runs more than %u commands without a wait (a hang of the 5 ms callback)",
                         (unsigned) i, (unsigned) MTBA_SEM_RUN);
                break;
            }
            if (type == 14 || type == 15) {
                break;
            }
            if (type == 2) {
                x2a = w & 0xFFFF;
                counted = 1;
                forever |= x2a == 0;
            } else if (type == 3) {
                if (!counted) {
                    rc = WHY("smash2.sem: script %u loops (word %u) before it sets a loop count", (unsigned) i, (unsigned) pc);
                    break;
                }
                if (forever || x2a != 0) {
                    uint32_t back = w & 0xFFFFFF;
                    if (back > pc) {
                        rc = WHY("smash2.sem: script %u jumps before the start of the file (word %u, back %u)", (unsigned) i,
                                 (unsigned) pc, (unsigned) back);
                        break;
                    }
                    pc -= back;
                    x2a = (x2a - 1) & 0xFFFF;
                }
            }
            pc++;
        }
    }
    free(seen.key);
    free(seen.gen);
    if (rc == MTB_OK && banks_out != NULL) {
        *banks_out = cnt[2];
    }
    return rc;
}

/* ---- <bank>.ssm ------------------------------------------------------------------------------------------------------
 * HSD_SynthSFXLoad and its callbacks (synth.c:55-266): a 0x20-byte head { entry-stream bytes hs, sample bytes db,
 * entries cnt, first id base, the stream's first 16 bytes }; the stream is the file's [0x10, 0x10 + hs); the samples
 * start at OSRoundUp32B(hs + 0x10) and go to ARAM. The header callback allocates OSRoundUp32B(cnt * 8 + 24 + hs) from
 * the audio heap (the DLL's arena) and asks devcom for OSRoundUp32B(hs - 0x10) and db bytes (devcom.c:482 asserts a
 * size != 0: a panic); the sample callback copies cnt entries of { voices n, rate, n x 0x40 AX blocks } one after the
 * other into that allocation (it only fits when the entries use exactly hs bytes) and HSD_Synth_80389334 later
 * acquires n voices into `AXVPB* voices[2]` (n must be 1 or 2: 0 dereferences voices[0], 3 writes past the array).
 * The disc's 55 English banks: hs == the entries' bytes, OSRoundUp32B(hs + 0x10) + db == the file size, n 1 or 2,
 * format 0 (DSP-ADPCM), rate 8000..48000, every voice's current/loop address <= end address < 2 * db (nibbles). */
int32_t mtbac_check_ssm(const char* name, const uint8_t* b, uint32_t n, uint32_t* sample_bytes, char* why, size_t cap)
{
    uint32_t hs, db, cnt, base, data_off, o, i, end;

    if (n < 0x20 + 8 + 0x40) {
        return WHY("%s: %u B, shorter than a head and one entry", name, (unsigned) n);
    }
    if (n > MTBA_SSM_MAX) {
        return WHY("%s: %u B, more than %u B (the disc's largest, main.ssm, is 2065152 B)", name, (unsigned) n,
                   (unsigned) MTBA_SSM_MAX);
    }
    hs = be32(b, 0);
    db = be32(b, 4);
    cnt = be32(b, 8);
    base = be32(b, 12);
    if (hs <= 0x10 || hs > MTBA_SSM_HEAD) {
        return WHY("%s: entry stream of %u B (17..%u accepted; the disc's largest is 19312)", name, (unsigned) hs,
                   (unsigned) MTBA_SSM_HEAD);
    }
    if (cnt == 0 || cnt > MTBA_SSM_ENTRIES) {
        return WHY("%s: %u entries (1..%u accepted; the disc's most is 246)", name, (unsigned) cnt,
                   (unsigned) MTBA_SSM_ENTRIES);
    }
    if (base > MTBA_SSM_BASE) {
        return WHY("%s: first sound id %u (0..%u accepted; the disc's highest is 1533)", name, (unsigned) base,
                   (unsigned) MTBA_SSM_BASE);
    }
    data_off = (hs + 0x10 + 31u) & ~31u;
    if (db == 0 || data_off > n || db > n - data_off) {
        return WHY("%s: %u sample bytes at %u do not fit in the file (%u B)", name, (unsigned) db, (unsigned) data_off,
                   (unsigned) n);
    }
    end = 0x10 + hs;
    o = 0x10;
    for (i = 0; i < cnt; i++) {
        uint32_t nv, rate, k;
        if (end - o < 8) {
            return WHY("%s: entry %u starts past the entry stream (%u B)", name, (unsigned) i, (unsigned) hs);
        }
        nv = be32(b, o);
        rate = be32(b, o + 4);
        if (nv != 1 && nv != 2) {
            return WHY("%s: entry %u has %u voices (1 or 2: the synth plays them into an array of two)", name, (unsigned) i,
                       (unsigned) nv);
        }
        if (rate < MTBA_RATE_MIN || rate > MTBA_RATE_MAX) {
            return WHY("%s: entry %u plays at %u Hz (%u..%u accepted; the disc uses 8000..48000)", name, (unsigned) i,
                       (unsigned) rate, (unsigned) MTBA_RATE_MIN, (unsigned) MTBA_RATE_MAX);
        }
        if ((end - o - 8) / 0x40 < nv) {
            return WHY("%s: entry %u's voices run past the entry stream", name, (unsigned) i);
        }
        for (k = 0; k < nv; k++) {
            uint32_t p = o + 8 + 0x40 * k;
            uint32_t fmt = be16(b, p + 2), la = be32(b, p + 4), ea = be32(b, p + 8), ca = be32(b, p + 12);
            if (fmt != 0) {
                return WHY("%s: entry %u voice %u has format %u (the disc's banks are all DSP-ADPCM, 0)", name, (unsigned) i,
                           (unsigned) k, (unsigned) fmt);
            }
            if (ea >= 2u * db || ca > ea || la > ea) {
                return WHY("%s: entry %u voice %u: addresses current %u loop %u end %u outside its %u sample bytes", name,
                           (unsigned) i, (unsigned) k, (unsigned) ca, (unsigned) la, (unsigned) ea, (unsigned) db);
            }
        }
        o += 8 + 0x40 * nv;
    }
    if (o != end) {
        return WHY("%s: the %u entries use %u B of a %u B entry stream", name, (unsigned) cnt, (unsigned) (o - 0x10),
                   (unsigned) hs);
    }
    if (sample_bytes != NULL) {
        *sample_bytes = db;
    }
    return MTB_OK;
}

/* ---- the files of one load ------------------------------------------------------------------------------------------ */
typedef struct CachedFile {
    char path[64];
    uint8_t* data;
    uint32_t size;
    uint32_t aux; /* .sem: banks; .ssm: sample bytes */
    int kind;
} CachedFile;

static struct {
    CachedFile f[MTBA_CACHE_FILES];
    int n;
    uint32_t bytes;
    uint32_t checked; /* files read and checked since the process started (a statistic) */
    uint32_t session; /* the last session id handed out; survives mtb_reset and any rollback (not renamed) */
    LARGE_INTEGER freq;
} C;

static CachedFile* find(const char* path)
{
    int i;
    for (i = 0; i < C.n; i++) {
        if (strcmp(C.f[i].path, path) == 0) {
            return &C.f[i];
        }
    }
    return NULL;
}

static int ends_with(const char* s, const char* tail)
{
    size_t a = strlen(s), b = strlen(tail);
    return a >= b && _stricmp(s + a - b, tail) == 0;
}

int32_t mtbac_open(const char* root, const char* path, uint32_t* size, uint32_t* aux, int* kind, char* why, size_t cap)
{
    char hp[MTBA_ROOT_MAX + 80];
    const char* stem;
    CachedFile* e = find(path);
    FILE* f;
    long long len;
    uint32_t limit;
    int k;
    uint8_t* data;
    int32_t rc;

    if (e == NULL) {
        char* d;
        stem = strrchr(path, '/');
        stem = stem != NULL ? stem + 1 : path;
        if (ends_with(path, ".sem")) {
            k = MTBA_KIND_SEM;
            limit = MTBA_SEM_MAX;
        } else if (ends_with(path, ".ssm")) {
            k = MTBA_KIND_SSM;
            limit = MTBA_SSM_MAX;
        } else {
            return WHY("%s: not a .sem nor a .ssm", path);
        }
        if (C.n == MTBA_CACHE_FILES) {
            return WHY("%s: more than %d sound files in one load", path, MTBA_CACHE_FILES);
        }
        snprintf(hp, sizeof hp, "%s\\%s", root, path[0] == '/' ? path + 1 : path);
        for (d = hp; *d != '\0'; d++) {
            if (*d == '/') {
                *d = '\\';
            }
        }
        f = fopen(hp, "rb");
        if (f == NULL) {
            return WHY("%s: missing (%s in the audio folder)", stem, path[0] == '/' ? path + 1 : path); /* v2.23: no host path in why */
        }
        len = (_fseeki64(f, 0, SEEK_END) == 0) ? _ftelli64(f) : -1;
        if (len < 0 || len > (long long) limit) {
            fclose(f);
            if (len < 0) {
                return WHY("%s: cannot read its size", stem);
            }
            return WHY("%s: %lld B, more than %u B", stem, len, (unsigned) limit);
        }
        data = (uint8_t*) malloc(len > 0 ? (size_t) len : 1u);
        if (data == NULL || _fseeki64(f, 0, SEEK_SET) != 0 || (len > 0 && fread(data, 1, (size_t) len, f) != (size_t) len)) {
            free(data);
            fclose(f);
            return WHY("%s: read error", stem);
        }
        fclose(f);
        C.checked++;
        e = &C.f[C.n];
        memset(e, 0, sizeof *e);
        if (k == MTBA_KIND_SEM) {
            rc = mtbac_check_sem(data, (uint32_t) len, &e->aux, why, cap);
        } else {
            rc = mtbac_check_ssm(stem, data, (uint32_t) len, &e->aux, why, cap);
        }
        if (rc != MTB_OK) {
            free(data);
            return rc;
        }
        snprintf(e->path, sizeof e->path, "%s", path);
        e->data = data;
        e->size = (uint32_t) len;
        e->kind = k;
        C.n++;
        C.bytes += (uint32_t) len;
    }
    *size = e->size;
    *aux = e->aux;
    *kind = e->kind;
    return MTB_OK;
}

/* A read of a checked file. 1: copied; 0: not a file of this load or a read that does not start inside it; -1: a read
 * past the end beyond the 32-byte padding a DVD read of the last sector gets (AXDriver_8038DA70 reads the .sem
 * rounded up to 32 B; the bytes past the file read as zeros, as the padding of the console's read buffer would). */
int mtbac_read(const char* path, uint32_t offset, void* dst, uint32_t length)
{
    CachedFile* e = find(path);
    uint32_t padded, have;
    if (e == NULL || offset >= e->size) {
        return 0;
    }
    padded = (e->size + 31u) & ~31u;
    if (length > padded - offset) {
        return -1;
    }
    have = e->size - offset < length ? e->size - offset : length;
    memcpy(dst, e->data + offset, have);
    if (have < length) {
        memset((uint8_t*) dst + have, 0, length - have);
    }
    return 1;
}

void mtbac_cache_clear(void)
{
    int i;
    for (i = 0; i < C.n; i++) {
        free(C.f[i].data);
    }
    memset(C.f, 0, sizeof C.f);
    C.n = 0;
    C.bytes = 0;
}

uint32_t mtbac_checked(void)
{
    return C.checked;
}

/* ---- v2.23 (agent:engine-details): the channel's host-side state, outside the rollback image -------------------------
 * The audio root (a user's path, different on every machine), the wall-clock timings of the guarded loads and the id of
 * the current session used to be fields of s_mtba (mtb_audio.c, rollback sections): two processes running the same
 * calls held different bytes there (docs/ENGINE_STATE_HASH.md 3.4). They live here; MtbAudioInfo reports them as before. */
static struct {
    char root[MTBA_ROOT_MAX];
    double t0, io_ms;
    uint32_t ms_max;
} HS;

void mtbac_set_root(const char* root)
{
    size_t i;
    snprintf(HS.root, sizeof HS.root, "%s", root != NULL ? root : "");
    for (i = strlen(HS.root); i > 0 && (HS.root[i - 1] == '\\' || HS.root[i - 1] == '/'); i--) {
        HS.root[i - 1] = '\0';
    }
}

const char* mtbac_root(void)
{
    return HS.root;
}

void mtbac_load_t0(void)
{
    HS.io_ms = 0;
    HS.t0 = mtbac_now_ms();
}

void mtbac_load_io(double ms)
{
    HS.io_ms += ms;
}

double mtbac_load_elapsed_ms(void)
{
    return mtbac_now_ms() - HS.t0 - HS.io_ms;
}

double mtbac_load_total_ms(void)
{
    return mtbac_now_ms() - HS.t0;
}

void mtbac_load_done(void)
{
    double ms = mtbac_now_ms() - HS.t0;
    uint32_t ums = ms <= 0.0 ? 0u : (uint32_t) ms + 1u;
    if (ums > HS.ms_max) {
        HS.ms_max = ums;
    }
}

uint32_t mtbac_load_ms_max(void)
{
    return HS.ms_max;
}

void mtbac_load_session_reset(void)
{
    HS.ms_max = 0;
}

uint32_t mtbac_current_session(void)
{
    return C.session;
}

uint32_t mtbac_next_session(void)
{
    if (++C.session == 0) {
        C.session = 1;
    }
    return C.session;
}

double mtbac_now_ms(void)
{
    LARGE_INTEGER t;
    if (C.freq.QuadPart == 0) {
        QueryPerformanceFrequency(&C.freq);
    }
    QueryPerformanceCounter(&t);
    return 1000.0 * (double) t.QuadPart / (double) C.freq.QuadPart;
}
