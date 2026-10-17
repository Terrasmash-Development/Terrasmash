// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_korng.c -- MTB v2.49 batch (agent:native-v249, MeleeTerraria row 115: "Hagamos un arreglo que sirva tanto offline como
 * online"): the blast-zone explosion that mtb_spawn_ko_effect spawns never touches Melee's random sequence or Melee's own
 * particles. mtb.h, block "native-v249 (v2.49)" 4, has the contract. #included by mtb_core.c (before mtb_fx.c), so its statics
 * live in the rollback sections (mtb_reset and a savestate restore them with the arena).
 *
 * WHY. ef/efasync.c:602-622 (case 0x42B) makes EfCoData model 25 (efLib_Create_Attach_Pos 0x19); its joint animation fires the
 * DPtcl / SPtcl callbacks (sysdolphin/baselib/jobj.c:474-485 -> ef/eflib.c efLib_Cb_DPtcl / efLib_Cb_SPtcl), which create particle
 * generators (sysdolphin/baselib/generator.c hsd_8039EFAC / hsd_8039F6CC). Every frame the two particle procs of efLib_Init
 * (ef/eflib.c efLib_particles_proc_main / _aux) run hsd_8039CEAC (every particle: the bytecode draws HSD_Randf,
 * particle.c:1220-2717) and hsd_8039EE24 (every generator: gen->count += random * HSD_Randf, generator.c:985, and the emission
 * hsd_8039DAD4, generator.c:543-748). So the explosion drew Melee's RNG while it lived, and every later random choice of the match
 * (an idle variant, a CPU's decision) changed (measured: the seed differs from the first step after the call; ans-camera r2 saw
 * Mario's idle animation change at frame 120).
 *
 * HOW (the swap the task asked for: "swap HSD_RandSeedPtr around THEIR per-frame update"). The explosion owns a private world:
 * its own seed and its own particle / generator lists. Around everything the explosion runs -- the spawn itself, the effect's
 * proc (efLib_Update: its animation, which creates its generators) and one extra pass of the two particle updates over its lists
 * only -- the game's globals are swapped for the private ones and back:
 *   *HSD_RandSeedPtr                the random seed (random.c)
 *   hsd_804D0908[16]                the particle link lists (particle.c; psGenerateParticle0 links a new particle there)
 *   hsd_804D78FC                    the generator list (generator.c; hsd_8039D9C8 links a new generator there)
 *   hsd_804D78F8                    the generator loop's cursor (generator.c, static: globalized in the build's copy of
 *                                   generator.c.obj by core/build.sh); a new generator is linked after it, so it is NULL inside
 *                                   the private window and Melee's value comes back exactly
 *   hsd_804D78F4                    the generators waiting for their first setup (hsd_8039F6CC)
 *   lbl_804D6368                    the generators' family id counter (generator.c, static: globalized the same way), so Melee's
 *                                   own generators get the same ids as in a match without the explosion
 * Melee's own particle pass (the unchanged procs) therefore never sees the explosion's particles, and the explosion's pass never
 * sees Melee's: Melee's seed, particles and generators are byte for byte what they would be without the explosion. What the two
 * still share is the allocator pools (HSD_ObjAlloc: addresses only) and the peak counters (statistics). The hook in the particle
 * procs (core/game_fma.py tag korng) tests one flag and returns while no explosion is alive. Melee's own blast-zone explosions
 * (real deaths) are untouched: only effects this file spawned are wrapped.
 *
 * The private seed starts at MTB_KO_SEED on every creation of the fighters, so two peers that spawn the same explosions get the
 * same particles; a peer that spawns one and a peer that does not still share every byte of the match. */

#include <melee/ef/types.h>
#include <sysdolphin/baselib/generator.h>
#include <sysdolphin/baselib/particle.h>
#include <sysdolphin/baselib/psstructs.h>

extern HSD_Particle* hsd_804D0908[16]; /* particle.c: the 16 particle link lists */
extern HSD_Generator* hsd_804D78F8;    /* generator.c (globalized in the build's copy): the generator loop's cursor */
extern u16 lbl_804D6368;               /* generator.c (globalized in the build's copy): the generators' id counter */

#define MTB_KO_SEED 0x4B4F5258u        /* 'K' 'O' 'R' 'X': the explosions' private seed after every creation */
#define MTB_KO_IDNUM 0xC000u           /* the explosions' first generator id (Melee's start at 0x100) */

typedef struct KoWorld {
    u32 seed;
    HSD_Particle* ptcl[16];
    HSD_Generator* gen;
    HSD_SList* pend;
    u16 idnum;
    int depth;        /* inside a private window (never nested; a safety) */
    uint32_t spawned; /* explosions spawned since the creation (diagnostics) */
    uint32_t passes;  /* private particle passes run (diagnostics) */
} KoWorld;
static KoWorld s_ko;

typedef struct KoSave {
    u32 seed;
    HSD_Particle* ptcl[16];
    HSD_Generator* gen;
    HSD_Generator* cursor;
    HSD_SList* pend;
    u16 idnum;
} KoSave;

static void mtbko_on_create(void)
{
    memset(&s_ko, 0, sizeof s_ko);
    s_ko.seed = MTB_KO_SEED;
    s_ko.idnum = MTB_KO_IDNUM;
}

/* Anything of the explosions' world still alive (a particle or a generator, waiting or running)? */
static int mtbko_alive(void)
{
    int i;
    if (s_ko.gen != NULL || s_ko.pend != NULL) {
        return 1;
    }
    for (i = 0; i < 16; i++) {
        if (s_ko.ptcl[i] != NULL) {
            return 1;
        }
    }
    return 0;
}

static void mtbko_enter(KoSave* sv)
{
    int i;
    s_ko.depth++;
    sv->seed = *HSD_RandSeedPtr;
    *HSD_RandSeedPtr = s_ko.seed;
    for (i = 0; i < 16; i++) {
        sv->ptcl[i] = hsd_804D0908[i];
        hsd_804D0908[i] = s_ko.ptcl[i];
    }
    sv->gen = hsd_804D78FC;
    hsd_804D78FC = s_ko.gen;
    sv->cursor = hsd_804D78F8;
    hsd_804D78F8 = NULL; /* a generator made now goes into the private list (hsd_8039D9C8 links after the cursor) */
    sv->pend = hsd_804D78F4;
    hsd_804D78F4 = s_ko.pend;
    sv->idnum = lbl_804D6368;
    lbl_804D6368 = s_ko.idnum;
}

static void mtbko_leave(const KoSave* sv)
{
    int i;
    s_ko.seed = *HSD_RandSeedPtr;
    *HSD_RandSeedPtr = sv->seed;
    for (i = 0; i < 16; i++) {
        s_ko.ptcl[i] = hsd_804D0908[i];
        hsd_804D0908[i] = sv->ptcl[i];
    }
    s_ko.gen = hsd_804D78FC;
    hsd_804D78FC = sv->gen;
    hsd_804D78F8 = sv->cursor; /* the private cursor is never kept: it would point at a generator that may die */
    s_ko.pend = hsd_804D78F4;
    hsd_804D78F4 = sv->pend;
    s_ko.idnum = lbl_804D6368;
    lbl_804D6368 = sv->idnum;
    s_ko.depth--;
}

/* The proc of an explosion's effect GObj (it replaces efLib_Update there): Melee's efLib_Update inside the private window. The
 * GObj may free itself in it (its lifetime ends): nothing is read from it afterwards. */
static void mtbko_effect_proc(HSD_GObj* gobj)
{
    KoSave sv;
    if (s_ko.depth != 0) {
        efLib_Update(gobj);
        return;
    }
    mtbko_enter(&sv);
    efLib_Update(gobj);
    mtbko_leave(&sv);
}

/* After the spawn (still inside its window): every effect GObj of the chain efSync_Spawn returned runs mtbko_effect_proc. */
static void mtbko_adopt(void* ret)
{
    EF_Effect* e;
    int guard = 0;
    for (e = ret; e != NULL && guard < 64; e = e->next, guard++) {
        HSD_GObjProc* p;
        if (e->gobj == NULL) {
            continue;
        }
        for (p = e->gobj->proc; p != NULL; p = p->child) {
            if (p->gobj == e->gobj && p->on_invoke == efLib_Update) {
                p->on_invoke = mtbko_effect_proc;
            }
        }
    }
    s_ko.spawned++;
}

/* mtbi_spawn_ko_effect (mtb_core.c): the spawn, its sound and its quake inside the private window; then the effect is adopted. */
static KoSave s_ko_spawn; /* only between mtbko_spawn_enter and mtbko_spawn_leave, inside one call */

static void mtbko_spawn_enter(void)
{
    mtbko_enter(&s_ko_spawn);
}

static void mtbko_spawn_leave(void* ret)
{
    if (ret != NULL) {
        mtbko_adopt(ret);
    }
    mtbko_leave(&s_ko_spawn);
}

/* core/game_fma.py tag korng: the last statement of efLib_particles_proc_main / _aux (ef/eflib.c), with the same mask: the same
 * two updates over the explosions' lists only, inside the private window. Nothing while none is alive. */
void mtbx_ko_particles(u32 mask);
void mtbx_ko_particles(u32 mask)
{
    KoSave sv;
    if (s_ko.depth != 0 || !mtbko_alive()) {
        return;
    }
    mtbko_enter(&sv);
    hsd_8039CEAC(mask);
    hsd_8039EE24(mask);
    mtbko_leave(&sv);
    s_ko.passes++;
}

/* mtb_fx.c: the explosions' particles are drawn like any (they are in the private lists between steps). */
static HSD_Particle* mtbko_particles(int link)
{
    return link >= 0 && link < 16 ? s_ko.ptcl[link] : NULL;
}

int32_t mtbi_read_ko_world(MtbKoWorld* out)
{
    int i;
    HSD_Particle* q;
    HSD_Generator* g;
    memset(out, 0, sizeof *out);
    out->size = sizeof(MtbKoWorld);
    out->seed = s_ko.seed;
    out->spawned = s_ko.spawned;
    out->passes = s_ko.passes;
    for (i = 0; i < 16; i++) {
        for (q = s_ko.ptcl[i]; q != NULL && out->particles < 100000u; q = q->next) {
            out->particles++;
        }
    }
    for (g = s_ko.gen; g != NULL && out->generators < 100000u; g = g->next) {
        out->generators++;
    }
    out->pending = s_ko.pend != NULL;
    out->melee_seed = HSD_RandSeedPtr != NULL ? *HSD_RandSeedPtr : 0;
    return MTB_OK;
}
