// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_core.c -- the game side of melee_core.dll (MTB v2).
 *
 * It runs the decomp exactly like the verified step-2b probe (~/melee-pc/probe/probe.c;
 * docs/PROBE_LOG.md "Paso 2b"; docs/VERIFY_engine_fighter.md), split into the MTB calls.
 * Nothing in the ORDER is ours: it is melee_main's HSD part, then gm_Scene_Vs_OnEnter ->
 * fn_8016E730 (gmvs.c) minus stage, audio, HUD, debug and netplay. Each omission and each
 * substitution is the probe's and is documented in PROBE_LOG.md:
 *
 *   mtbi_boot            HSD_SetInitParameter x4, HSD_InitComponent, gm_801A4BD4,
 *                        Camera_Init(70), Camera_Create                       (mtb_init)
 *   mtbi_load_collision  the caller's arrays -> MapCollData in the arena       (mtb_load_collision)
 *   mtbi_set_slot        what the selection screens would write for one slot  (mtb_set_slot)
 *   mtbi_create_all      fn_8016DCC0 .. Item_80266FCC, Ground_801BFFB0 + grkind (Final
 *                        Destination), mpLibLoad + mpLib_80058820, Player_80036DA4, then
 *                        fn_8016E2BC's loop per slot: facing, spawn, Player_80031AD0 ->
 *                        Fighter_Create; fn_8016E124, ftLib_EnableAllInput (mtb_create_fighters)
 *   mtbi_step_pads       HSD_PadGameStatus[port of slot i] <- pad i; HSD_GObj_RunProcs()
 *   mtbi_read_slot       Fighter fields -> MtbFighterState                     (mtb_read_state_slot)
 *   mtbi_read_items      Item fields of HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]  (mtb_read_items)
 *
 * v1 calls are slot 0: mtbi_create = set_slot(0) + create_all, mtbi_step = step_pads(pad, 1).
 * With slot 0 alone, create_all runs exactly the v1 sequence (same calls, same order).
 *
 * The build renames this object's .data/.bss into the port's rollback sections
 * (.mld$M/.mlb$M, src/pc/melee_state_pe.c), so mtb_reset restores them together with the
 * game's own statics: the lifecycle below starts from zero after every reset.
 */
#include <Runtime/platform.h>

#include <melee/ef/forward.h>
#include <melee/ft/forward.h>
#include <melee/gr/forward.h>
#include <melee/it/forward.h>

#include <melee/cm/camera.h>
#include <melee/ef/efasync.h>
#include <melee/ef/eflib.h>
#include <melee/ef/efsync.h>      /* v2.49 (agent:ans-camera): mtbi_spawn_ko_effect */
#include <melee/ft/ft_0877.h>     /* v2.49: ft_PlaySFX */
#include <melee/gm/gm_16A2.h>     /* v2.49: gm_801693BC */
#include <melee/ft/fighter.h>
#include <melee/ft/ftdevice.h>
#include <melee/ft/ftlib.h>
#include <melee/ft/ft_0D4D.h>
#include <melee/ft/types.h>
#include <melee/ft/kinds/ftCommon/forward.h>
#include <melee/ft/kinds/ftCommon/ftCo_Fall.h> /* kirby-stuck: ftCo_Fall_Enter (mtb_wof.c, the tongue that lifts a grounded fighter) */
#include <melee/ft/ftcommon.h>                 /* kirby-stuck: ftCommon_UnlockECB (mtb_wof.c) */
#include <melee/gm/gm_1601.h>
#include <melee/gm/gmvs.h>
#include <melee/gm/forward.h>
#include <melee/gm/gm_1A3F.h>
#include <melee/gr/ground.h>
#include <melee/gr/stage.h>
#include <melee/gr/types.h>
#include <melee/it/item.h>
#include <melee/it/types.h>
#include <melee/lb/lb_00F9.h>
#include <melee/mn/types.h>
#include <melee/mp/mpcoll.h>
#include <melee/mp/mplib.h>
#include <melee/pl/player.h>
#include <melee/sfx/crowdsfx.h>
#include <sysdolphin/baselib/gobjproc.h>
#include <sysdolphin/baselib/controller.h>
#include <sysdolphin/baselib/gobj.h>
#include <sysdolphin/baselib/gobjplink.h>
#include <sysdolphin/baselib/initialize.h>
#include <sysdolphin/baselib/memory.h>
#include <sysdolphin/baselib/random.h>
#include <sysdolphin/baselib/jobj.h>
#include <sysdolphin/baselib/dobj.h>
#include <melee/ft/ftparts.h>
#include <dolphin/gx.h>
#include <dolphin/os.h>

#include <math.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#define MTB_BUILD 1
#include <melee/if/types.h>
#include <melee/if/ifmagnify.h>
#include <melee/if/ifall.h>
#include <melee/gm/types.h>
#include <melee/cm/types.h>
#include <sysdolphin/baselib/cobj.h>
#include "mtb_internal.h"
#include "mtb_audio_internal.h" /* v2.9 (agent:w1-sounds): the sound channel */

void gm_801A4BD4(void); /* the game's start-up, gmscene.c (no header) */
void pc_slp_pre_frame(HSD_GObj* gobj); /* the port's Slippi pre-frame hook (pc/slp.h) */

enum { ST_NONE = 0, ST_BOOTED = 1, ST_FIGHTER = 2 };

typedef struct SlotCfg {
    int32_t used;
    int32_t ckind;
    float x, y, facing;
    int32_t cpu_level; /* 0 = human; 1..9 = Versus CPU, creation/rollback config. */
} SlotCfg;

static int s_state;
static uint32_t s_air_jump_mask; /* rollback BSS, reset to zero */
static StartMeleeData s_smd;
static SlotCfg s_cfg[MTB_MAX_SLOTS];
static StaticPlayer s_initial_player[MTB_MAX_SLOTS];
/* v2.49 (agent:native-v249, row 63): the engine-only slots 4..5 as the creation left them (fn_8016D8AC with the defaults:
 * nobody), the start of a phantom made there (mtbi_phantom_create) */
static StaticPlayer s_initial_engine[MTB_ENGINE_SLOTS - MTB_MAX_SLOTS];
static int s_profile_ready; /* v2.50: MTB_PHANTOM_ID_SLOT carries the pool's profile (mtbi_phantom_profile; a creation forgets it) */
static uint32_t s_pre_seed[MTB_MAX_SLOTS]; /* seed at each slot's pre-frame hook, last step */

/* The collision buffers: allocated once, sized for the game's maximums, reused by every load. */
static MapCollData* s_cd;
static DiscVec2* s_v;
static MapLine* s_l;
static MapJoint* s_j;
static int32_t* s_g2c;              /* game line index -> caller line index */
static int32_t* s_c2g;
static int s_have_pending;          /* a collision was copied */
static int32_t s_coll_n;            /* lines of the last copy */
static int32_t s_installed_n;       /* lines of what mpLibLoad has (0 = nothing yet) */
static int s_liblib_recorded;       /* the first mpLibLoad's blocks are recorded */
static uint32_t s_coll_loads;
static uint32_t s_replay_misses;
/* v2.7 (agent:w1-collision): what install_collision installs: s_cd (mtb_load_collision) or mtb_coll.c's buffers
 * (mtb_load_collision_ex, whose caller line index IS the game's: no s_g2c mapping). */
static MapCollData* s_inst;
static int s_inst_ex;

static uint32_t s_frame;
static uint32_t s_flags;
/* (integration F4: v2.16's mtbi_lifecycle() accessor is the sounds piece's one, below; same body) */

/* v2.2: the stage's general points (mtb_set_stage_points), applied by the creation. */
static MtbStagePoint s_pts[MTB_MAX_STAGE_POINTS];
static int32_t s_npts;
/* v2.3 (agent:engine-residuals-2): the match camera, see mtb.h. */
static MtbStageCamera s_cam;
static int s_have_cam;
static uint32_t s_onscreen_mask;
static uint32_t s_offscreen_mask;
void mtbi_ce_host_view(const MtbHostView*);
static MtbHostView s_host_view; /* v2.25: host input, inside the reset/rollback ranges */
static int s_cam_bad; /* v2.4: the last step left the match camera non-finite (MTB_E_CAMERA) */
extern CameraUnkGlobals cm_803BCCA0; /* camera.c: the camera's constants (v2.4: pitch and yaw clamps for the checks) */
#define MTBI_FD_NEAR_Z 1.0F /* grlast.c grLast_OnInit: Camera_800311DC(1), the near plane of FD's camera */
#define MTBI_FD_FAR_Z 30000.0F /* grlast.c grLast_OnInit: Camera_800311CC(30000), its far plane */
#ifdef MTB_CAMACC
Camera* mtbx_game_camera(void); /* core/game_fma.py tag camacc: appended to a copy of cm/camera.c (DLL only) */
#endif
_Static_assert(sizeof(stage_info.x280) / sizeof(stage_info.x280[0]) == MTB_MAX_STAGE_POINTS,
               "StageInfo.x280 size");

/* ==== damage modes (v2.11, agent:w1-modes): mtb_modes.c, included at the end ==== */
static void mtbm_before_players(void); /* the rules of mtb_set_match into s_smd, before fn_8016DCC0 */
static void mtbheal_reset_lives(void);
static void mtbheal_forget_slot(int slot);
static void mtbheal_before_procs(void);
static void mtbheal_after_procs(void);
static void mtbm_match_start(void);    /* rules.on_match_start, where fn_8016E730 calls it */

int32_t mtbi_boot(void)
{
    s_host_view = (MtbHostView) { 0 };
    s_have_cam = 0;
    if (s_state != ST_NONE) {
        return MTB_E_STATE;
    }
    /* melee_main (gmmain.c:138): only the part that creates HSD's object libraries
     * (PROBE_LOG.md row 11). Omitted as in the probe: OS/VI/DVD/PAD/CARD init, debug,
     * HSD_AllocateXFB and the GX FIFO, lbMemory/lbHeap/lbDvd, audio, card, movie, text. */
    mtbg_log("[mtb] boot: HSD_SetInitParameter x4, HSD_InitComponent\n");
    HSD_SetInitParameter(HSD_INIT_XFB_MAX_NUM, 2);
    HSD_SetInitParameter(HSD_INIT_RENDER_MODE_OBJ, &GXNtsc480IntDf);
    HSD_SetInitParameter(HSD_INIT_FIFO_SIZE, 0x40000);
    HSD_SetInitParameter(HSD_INIT_HEAP_MAX_NUM, 4);
    HSD_InitComponent();
    mtbg_log("[mtb] boot: gm_801A4BD4 (scene start)\n");
    gm_801A4BD4();
    /* fn_8016E730 (gmvs.c) starts with the camera; without it Camera_80029044 spins. */
    mtbg_log("[mtb] boot: Camera_Init(70), Camera_Create()\n");
    Camera_Init(70);
    Camera_Create();
    s_state = ST_BOOTED;
    return MTB_OK;
}

/* v2.9 (agent:w1-sounds): the lifecycle for mtb_audio.c (0 none, 1 booted, 2 fighters). A query only. */
int mtbi_lifecycle(void)
{
    return s_state;
}

static int finite2(float a, float b)
{
    return isfinite(a) && isfinite(b);
}

/* Group of a line from its kind bit: the order of enum MapLineGroup (mp/types.h). */
static int line_group(int32_t flags)
{
    switch (flags & 0xF) {
    case MTB_LINE_FLOOR: return MapLineGroup_Floor;
    case MTB_LINE_CEILING: return MapLineGroup_Ceiling;
    case MTB_LINE_RIGHTWALL: return MapLineGroup_RightWall;
    case MTB_LINE_LEFTWALL: return MapLineGroup_LeftWall;
    default: return -1;
    }
}

/* mpLibLoad of the current copy. The first call records the blocks it allocates (three
 * tables of fixed size, mplib.c); every later call gets the same blocks back. */
static void install_collision(void)
{
    if (!s_liblib_recorded) {
        mtbo_record_begin();
        mpLibLoad(s_inst);
        mtbo_record_end();
        s_liblib_recorded = 1;
    } else {
        mtbo_replay_begin();
        mpLibLoad(s_inst);
        s_replay_misses += mtbo_replay_end();
    }
    s_installed_n = s_coll_n;
}

/* The MapCollData is built like the default collision of the game (mpLib_803BF718/28/38/60)
 * and like the probe's: one joint whose box is the vertices +-8; the lines sorted by group
 * (floor, ceiling, right wall, left wall: the ranges mpLibLoad walks), stable, with prev/next
 * re-indexed. The disc structs are big-endian in memory (DISC_STRUCT), so every field is
 * assigned one by one: a memcpy of the caller's floats would leave the bytes reversed.
 * v2: the buffers are allocated once (for MTB_MAX_VERTS / MTB_MAX_LINES) and overwritten in
 * place by every later load. */
int32_t mtbi_load_collision(const float* verts, int32_t nverts, const int32_t* lines, int32_t nlines)
{
    int count[MapLineGroup_Count];
    int start[MapLineGroup_Count];
    int fill[MapLineGroup_Count];
    float minx, miny, maxx, maxy;
    int i;
    int g;

    if (s_state == ST_NONE) {
        return MTB_E_STATE;
    }
    if (verts == NULL || lines == NULL || nverts < 2 || nverts > MTB_MAX_VERTS || nlines < 1 ||
        nlines > MTB_MAX_LINES)
    {
        return MTB_E_ARG;
    }
    for (i = 0; i < nverts; i++) {
        if (!finite2(verts[2 * i], verts[2 * i + 1])) {
            return MTB_E_ARG;
        }
    }
    memset(count, 0, sizeof count);
    for (i = 0; i < nlines; i++) {
        const int32_t* ln = lines + (size_t) i * MTB_LINE_INTS;
        int k;
        if (ln[MTB_LINE_V0] < 0 || ln[MTB_LINE_V0] >= nverts || ln[MTB_LINE_V1] < 0 ||
            ln[MTB_LINE_V1] >= nverts || ln[MTB_LINE_V0] == ln[MTB_LINE_V1])
        {
            return MTB_E_ARG;
        }
        for (k = MTB_LINE_PREV0; k <= MTB_LINE_NEXT1; k++) {
            if (ln[k] < -1 || ln[k] >= nlines) {
                return MTB_E_ARG;
            }
        }
        if ((ln[MTB_LINE_FLAGS] & ~(0xF | MTB_LINE_PLATFORM | MTB_LINE_LEDGE)) != 0) {
            return MTB_E_ARG;
        }
        g = line_group(ln[MTB_LINE_FLAGS]);
        if (g < 0 || ln[MTB_LINE_MATERIAL] < 0 || ln[MTB_LINE_MATERIAL] > 0xFFFF) {
            return MTB_E_ARG;
        }
        count[g]++;
    }

    if (s_cd == NULL) {
        size_t need = sizeof(MapCollData) + sizeof(DiscVec2) * MTB_MAX_VERTS +
                      sizeof(MapLine) * MTB_MAX_LINES + sizeof(MapJoint) +
                      2 * sizeof(int32_t) * MTB_MAX_LINES + 6 * 32;
        if (mtbo_arena_free() < need) {
            return MTB_E_ARENA; /* checked before HSD_MemAlloc can panic: engine not faulted */
        }
        s_cd = HSD_MemAlloc(sizeof(MapCollData));
        s_v = HSD_MemAlloc(sizeof(DiscVec2) * MTB_MAX_VERTS);
        s_l = HSD_MemAlloc(sizeof(MapLine) * MTB_MAX_LINES);
        s_j = HSD_MemAlloc(sizeof(MapJoint));
        s_g2c = HSD_MemAlloc(sizeof(int32_t) * MTB_MAX_LINES);
        s_c2g = HSD_MemAlloc(sizeof(int32_t) * MTB_MAX_LINES);
    }

    if (s_state == ST_FIGHTER) {
        mtbi_coll_remap_save(); /* v2.7: before the copy overwrites the installed lines */
    }
    g = 0;
    for (i = 0; i < MapLineGroup_Count; i++) {
        start[i] = g;
        fill[i] = g;
        g += count[i];
    }
    for (i = 0; i < nlines; i++) {
        g = line_group(lines[(size_t) i * MTB_LINE_INTS + MTB_LINE_FLAGS]);
        s_c2g[i] = fill[g];
        s_g2c[fill[g]] = i;
        fill[g]++;
    }

    minx = maxx = verts[0];
    miny = maxy = verts[1];
    for (i = 0; i < nverts; i++) {
        float x = verts[2 * i];
        float y = verts[2 * i + 1];
        s_v[i].x = x;
        s_v[i].y = y;
        if (x < minx) minx = x;
        if (x > maxx) maxx = x;
        if (y < miny) miny = y;
        if (y > maxy) maxy = y;
    }
    for (i = 0; i < nlines; i++) {
        const int32_t* ln = lines + (size_t) i * MTB_LINE_INTS;
        MapLine* d = &s_l[s_c2g[i]];
#define MTB_REMAP(x) ((x) < 0 ? -1 : s_c2g[(x)])
        d->v0_idx = (u16) ln[MTB_LINE_V0];
        d->v1_idx = (u16) ln[MTB_LINE_V1];
        d->prev_id0 = (s16) MTB_REMAP(ln[MTB_LINE_PREV0]);
        d->next_id0 = (s16) MTB_REMAP(ln[MTB_LINE_NEXT0]);
        d->prev_id1 = (s16) MTB_REMAP(ln[MTB_LINE_PREV1]);
        d->next_id1 = (s16) MTB_REMAP(ln[MTB_LINE_NEXT1]);
        d->hi_flags = (u16) ln[MTB_LINE_FLAGS];
        d->lo_flags = (u16) ln[MTB_LINE_MATERIAL];
#undef MTB_REMAP
    }
    for (g = 0; g < MapLineGroup_Count; g++) {
        s16 st = (s16) (count[g] != 0 ? start[g] : 0);
        s_j->ranges[g].start = st;
        s_j->ranges[g].count = (s16) count[g];
        s_cd->ranges[g].start = st;
        s_cd->ranges[g].count = (s16) count[g];
    }
    s_j->left_bound = minx - 8.0F;
    s_j->bottom_bound = miny - 8.0F;
    s_j->right_bound = maxx + 8.0F;
    s_j->top_bound = maxy + 8.0F;
    s_j->vtx_start = 0;
    s_j->vtx_count = (s16) nverts;

    DP_SET(s_cd->verts, s_v);
    s_cd->vert_count = nverts;
    DP_SET(s_cd->lines, s_l);
    s_cd->line_count = nlines;
    DP_SET(s_cd->joints, s_j);
    s_cd->joint_count = 1;
    s_cd->x2C = 0;
    if (s_state == ST_FIGHTER) {
        mtbi_coll_add_ghosts(s_cd, s_v, s_l); /* v2.7 attempt 2: disabled copies after the caller's lines */
    }

    s_have_pending = 1;
    s_coll_n = nlines;
    s_coll_loads++;
    s_inst = s_cd;
    s_inst_ex = 0;
    if (s_state == ST_FIGHTER) {
        /* After the creation the game has its per-frame collision GObj already
         * (mpLib_80058820); a new MapCollData is installed the way the stage load does it. */
        install_collision();
        mtbi_coll_remap_apply(); /* v2.7 */
    }
    mtbg_log("[mtb] collision #%u: %d verts, %d lines (floor %d, ceiling %d, right wall %d, left wall %d)%s; arena %u B\n",
             (unsigned) s_coll_loads, (int) nverts, (int) nlines, count[0], count[1], count[2], count[3],
             s_state == ST_FIGHTER ? ", installed now" : ", installed by the creation",
             (unsigned) mtbo_arena_used());
    return MTB_OK;
}

/* ==== collision (v2.7): hooks for mtb_coll.c (agent:w1-collision) ==== */
int mtbi_coll_state(void)
{
    return s_state;
}

/* mtb_coll.c built a complete MapCollData (several joints, lines already in the game's order): it is installed
 * like mtb_load_collision's, now (fighters exist) or by the creation. */
int32_t mtbi_coll_commit(void* map_coll_data, int32_t nlines, int32_t njoints)
{
    s_inst = (MapCollData*) map_coll_data;
    s_inst_ex = 1;
    s_have_pending = 1;
    s_coll_n = nlines;
    s_coll_loads++;
    if (s_state == ST_FIGHTER) {
        install_collision();
    }
    mtbg_log("[mtb] collision #%u (ex): %d lines, %d joints%s; arena %u B, replay misses %u\n", (unsigned) s_coll_loads,
             (int) nlines, (int) njoints, s_state == ST_FIGHTER ? ", installed now" : ", installed by the creation",
             (unsigned) mtbo_arena_used(), (unsigned) s_replay_misses);
    return MTB_OK;
}

int32_t mtbi_set_slot(int32_t slot, int32_t ckind, float x, float y, float facing)
{
    if (s_state != ST_BOOTED) {
        return MTB_E_STATE;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if (ckind == -1) {
        memset(&s_cfg[slot], 0, sizeof s_cfg[slot]);
        return MTB_OK;
    }
    if (ckind < 0 || ckind >= CKind_Playable_Count || !finite2(x, y) ||
        !(facing == 0.0F || facing == 1.0F || facing == -1.0F))
    {
        return MTB_E_ARG;
    }
    s_cfg[slot].used = 1;
    s_cfg[slot].ckind = ckind;
    s_cfg[slot].x = x;
    s_cfg[slot].y = y;
    s_cfg[slot].facing = facing;
    s_cfg[slot].cpu_level = 0; /* the host calls mtbi_set_slot_cpu after this; a new character starts human */
    return MTB_OK;
}

int32_t mtbi_set_slot_cpu(int32_t slot, int32_t level)
{
    if (s_state != ST_BOOTED) return MTB_E_STATE;
    if (slot < 0 || slot >= MTB_MAX_SLOTS) return MTB_E_SLOT;
    if (level < 0 || level > 9 || !s_cfg[slot].used) return MTB_E_ARG;
    s_cfg[slot].cpu_level = level;
    return MTB_OK;
}

/* v2.2. What a stage's ground GObj does every frame for the collision (Ground_801C1CD0, ground.c,
 * s_link 1): mpColl_804D64AC += 1. Fighters' collision compare it with coll->x38 (mpcoll.c): a new
 * tick makes their first sub-step use mpCheckFloorRemap, as in every real match. The JObj animation
 * and materials of that proc are drawing only (Final Destination's collision joint is static). */
static void mtbi_ground_proc(HSD_GObj* gobj)
{
    (void) gobj;
    mpColl_804D64AC += 1;
}

int32_t mtbi_set_stage_points(const MtbStagePoint* pts, int32_t n)
{
    int32_t i;
    if (s_state != ST_BOOTED) {
        return MTB_E_STATE;
    }
    for (i = 0; i < n; i++) {
        if (pts[i].id < 0 || pts[i].id >= MTB_MAX_STAGE_POINTS || !finite2(pts[i].x, pts[i].y) ||
            !isfinite(pts[i].z))
        {
            return MTB_E_ARG;
        }
    }
    for (i = 0; i < n; i++) {
        s_pts[i] = pts[i];
    }
    s_npts = n;
    return MTB_OK;
}

/* Stage_80225298 -> Ground_OnLoad: the part of a stage's load that the fighters see. The ground GObj
 * (GObj_Create(HSD_GOBJ_CLASS_STAGE, 5, 0), as ground.c creates them) with its collision tick; then, with
 * points, the general points in StageInfo.x280 (Ground_801C34AC puts the stage's JObjs there) and the
 * two calls of every stage OnInit (grLast_OnInit): camera bounds and blast zones. */
static void mtbi_stage_onload(void)
{
    HSD_GObj* g = GObj_Create(HSD_GOBJ_CLASS_STAGE, 5, 0);
    int32_t i;
    HSD_GObj_SetupProc(g, mtbi_ground_proc, 1);
    if (s_npts == 0) {
        return;
    }
    for (i = 0; i < s_npts; i++) {
        HSD_JObj* j = HSD_JObjAlloc();
        Vec3 t;
        t.x = s_pts[i].x;
        t.y = s_pts[i].y;
        t.z = s_pts[i].z;
        HSD_JObjSetTranslate(j, &t);
        stage_info.x280[s_pts[i].id] = j;
    }
    /* grLast_OnInit (grlast.c) in its order, the lines the fighters see (the DLL's stage is always
     * Final Destination: St_Kind_Last). b4: respawn at the slot's own point (gm_1601.c fn_80167638);
     * b5: no extra respawn offset (gm_1601.c). OMITTED: Ground_GetYakumonoParam, grLast_8021A7F4 x4
     * (the stage's models), Camera_800311DC/800311CC (camera). */
    stage_info.unk8C.b4 = 1;
    stage_info.unk8C.b5 = 1;
    Ground_801C39C0();
    Ground_801C3BB4();
    mtbg_log("[mtb] create: %d stage points; blast zones L %.4f R %.4f T %.4f B %.4f\n", (int) s_npts,
             Stage_GetBlastZoneLeftOffset(), Stage_GetBlastZoneRightOffset(),
             Stage_GetBlastZoneTopOffset(), Stage_GetBlastZoneBottomOffset());
}

/* v2.3. GXProject was a stub of the DLL (gen_stubs.sh: GX is console hardware), so lbVector_WorldToScreen returned
 * (0,0) for every point and every fighter was "on screen". It is pure arithmetic: transcribed from the user's main.dol
 * (0x80341148, Dolphin SDK GXTransform), operation by operation and in the same order; MWCC fused nothing in it
 * (only fmuls/fadds/fdivs). Single precision throughout, as the Gekko's *s instructions. */
void GXProject(f32 x, f32 y, f32 z, const f32 mtx[3][4], const f32* pm, const f32* vp, f32* sx, f32* sy, f32* sz)
{
    f32 ex, ey, ez, xc, yc, zc, wc, t;
    ex = mtx[0][3] + ((mtx[0][2] * z) + ((mtx[0][0] * x) + (mtx[0][1] * y)));
    ey = mtx[1][3] + ((mtx[1][2] * z) + ((mtx[1][0] * x) + (mtx[1][1] * y)));
    ez = mtx[2][3] + ((mtx[2][2] * z) + ((mtx[2][0] * x) + (mtx[2][1] * y)));
    if (pm[0] == 0.0F) {
        wc = 1.0F / -ez;
        xc = (ex * pm[1]) + (ez * pm[2]);
        yc = (ey * pm[3]) + (ez * pm[4]);
        zc = pm[6] + (ez * pm[5]);
    } else {
        wc = 1.0F;
        xc = pm[2] + (ex * pm[1]);
        yc = pm[4] + (ey * pm[3]);
        zc = pm[6] + (ez * pm[5]);
    }
    t = (xc * vp[2]) * 0.5F;
    *sx = (vp[2] * 0.5F) + (vp[0] + (wc * t));
    t = (-yc * vp[3]) * 0.5F;
    *sy = (vp[3] * 0.5F) + (vp[1] + (wc * t));
    *sz = vp[5] + (wc * (zc * (vp[5] - vp[4])));
}

/* v2.3. Stage_8022524C -> Ground_801C0800: the camera half, with the caller's copy of the stage file's
 * grGroundParam instead of stage_info.param (which the DLL leaves NULL), in the game's order and with the game's
 * conversions (the s16/s32 fields become f32 arguments of the same setters). */
static void mtbi_stage_camera_params(void)
{
    const MtbStageCamera* c = &s_cam;
    Ground_801C38D0(c->vertical_tilt, c->pan_degrees, c->x20, c->x24);
    Ground_801C38EC(c->max_depth, c->zoom_rate);
    Ground_801C3970(c->track_smooth);
    Ground_801C3900(c->x3C, c->pausecam_zpos_min, c->pausecam_zpos_init, c->pausecam_zpos_max, c->angle_up,
                    c->angle_down, c->angle_left, c->angle_right);
    Ground_801C392C(c->fixed_pos[0], c->fixed_pos[1], c->fixed_pos[2], c->fixed_fov, c->fixed_vert_angle,
                    c->fixed_horz_angle);
    Ground_801C3960(c->track_ratio);
    Ground_801C3950(c->fixed_zoom);
}

/* v2.3. fn_8016E730 after Stage_80225298: grLast_OnInit's camera lines, Ground_EnableMatchCamera (it reads
 * stage_info.param->x4C_fixed_cam: here the caller's copy), Camera_8002F3AC, and the VS "GO" (fn_8016B784). */
static void mtbi_match_camera_on(void)
{
    Camera_800311DC(MTBI_FD_NEAR_Z);
    Camera_800311CC(MTBI_FD_FAR_Z);
    if (s_cam.fixed_cam) {
        Camera_SetModeToFixed();
    } else {
        Camera_SetModeToStandard();
    }
    Camera_8002F3AC();
    gmVs_GetSceneController()->state.hud_enabled = 1;
}

/* v2.4 (agent:kirby-camera). The off-screen damage test of Fighter_procAnim (fighter.c; main.dol 0x8006A880,
 * `bl ifMagnify_802FC998`) as the oracle runs it: the truth recordings come from Slippi Dolphin, whose
 * "$Required: Slippi Online" codes include Online/Core/BrawlOffscreenDamage.asm (Gecko C206A880 at 0x8006A880). It
 * replaces the magnifier bit (written by a GX callback, so it lags the simulation and desyncs rollback) with this test,
 * done in the simulation on the position procAnim sees (the previous frame's). Transcribed from the code's PowerPC;
 * its result goes on to Player_GetMoreFlagsBit3 and the x1910 counter unchanged. core/game_fma.py tag slpoff routes
 * the call here. Without stage points the DLL has no camera bounds (v2.1 behaviour): the magnifier bit decides. */
_Static_assert(ftCo_MS_DeadUpStar == 4 && ftCo_MS_DeadUpFall == 6, "the code compares motion ids 4 and 6");
/* v2.25: one predicate for the host bubble and the original damage consumer. */
static int mtbi_host_offscreen(Fighter* fp)
{
    int slot = fp->player_idx;
    MtbHostBox* b;
    float dx, dy;
    HSD_GObj* g;
    if (s_host_view.mode != 1 || slot < 0 || slot >= 4 ||
        !(s_host_view.valid_mask & (1u << slot)) || fp->is_sleeping || fp->is_sub_fighter) {
        return 0;
    }
    g = Player_GetEntity(slot);
    if (g == NULL || GET_FIGHTER(g) != fp || !ftLib_CanBeMagnified(g) ||
        ifMagnify_804A1DE0.player[slot].state.ignore_offscreen) {
        return 0;
    }
    b = &s_host_view.boxes[slot];
    dx = fp->cur_pos.x - b->pos_x;
    dy = fp->cur_pos.y - b->pos_y;
    if (!isfinite(dx) || !isfinite(dy)) return 0;
    return b->right + dx < s_host_view.left || b->left + dx > s_host_view.right ||
           b->top + dy < s_host_view.bottom || b->bottom + dy > s_host_view.top;
}

int32_t mtbi_read_host_offscreen(void)
{
    int i;
    uint32_t bits = 0;
    if (s_state != ST_FIGHTER) return MTB_E_STATE;
    if (s_host_view.mode == 0) return MTB_E_UNSUPPORTED;
    for (i = 0; i < 4; i++) {
        HSD_GObj* g = Player_GetEntity(i);
        if (g != NULL && mtbi_host_offscreen(GET_FIGHTER(g))) bits |= 1u << i;
    }
    return (int32_t) bits;
}

int32_t mtbi_set_host_view(const MtbHostView* v)
{
    int i;
    if (s_state != ST_FIGHTER) return MTB_E_STATE;
    if (v->mode == 1) {
        if (!isfinite(v->left) || !isfinite(v->right) || !isfinite(v->bottom) || !isfinite(v->top) ||
            v->left >= v->right || v->bottom >= v->top) return MTB_E_ARG;
        for (i = 0; i < 4; i++) {
            const MtbHostBox* b = &v->boxes[i];
            if (!(v->valid_mask & (1u << i))) continue;
            if (!isfinite(b->left) || !isfinite(b->right) || !isfinite(b->bottom) || !isfinite(b->top) ||
                !isfinite(b->pos_x) || !isfinite(b->pos_y) || b->left > b->right || b->bottom > b->top) return MTB_E_ARG;
        }
    }
    s_host_view = *v;
    mtbi_ce_host_view(v);
    return v->mode == 0 ? MTB_OK : mtbi_read_host_offscreen();
}

int mtbx_offscreen_for_damage(Fighter* fp);
int mtbx_offscreen_for_damage(Fighter* fp)
{
    if (s_host_view.mode != 0) return mtbi_host_offscreen(fp);
    if (s_npts == 0) {
        return ifMagnify_802FC998(fp->player_idx);
    }
    /* lis r3,0x8048; lwz r3,-0x62D0(r3) (gm_1A3F.c state_machine.routing); rlwinm r3,r3,8,16,31; cmpwi r3,0x120:
     * curr_state_id 1 of GM_HOME_RUN_CONTEST (0x20) -> never off screen */
    if (gm_GetCurrentGameMode() == GM_HOME_RUN_CONTEST && gm_GetCurrentSceneIndex() == 1) {
        return 0;
    }
    if (fp->x221F_b1) { /* lbz r3,0x221F(r31); rlwinm. r3,r3,0,25,25 (0x40) */
        return 0;
    }
    if (fp->motion_id == ftCo_MS_DeadUpStar || fp->motion_id == ftCo_MS_DeadUpFall) { /* lwz 0x10; cmpwi 4 / 6 */
        return 0;
    }
    /* bl 0x80224A54 / 0x80224A68 / 0x80224A80 / 0x80224A98 (cam_bounds + cam offset, fadds), lfs 0xB0 / 0xB4, fcmpo */
    if (fp->cur_pos.x < Stage_GetCamBoundsLeftOffset()) {
        return 1;
    }
    if (fp->cur_pos.x > Stage_GetCamBoundsRightOffset()) {
        return 1;
    }
    if (fp->cur_pos.y > Stage_GetCamBoundsTopOffset()) {
        return 1;
    }
    if (fp->cur_pos.y < Stage_GetCamBoundsBottomOffset()) {
        return 1;
    }
    return 0;
}

/* v2.4: the CObj the render projects with is usable. lbVector_WorldToScreen builds two matrices from it, C_MTXLookAt
 * (eye, up, interest) and MTXPerspective (fov, aspect, near, far): both must come out finite. That covers non-finite
 * fields (a zeroed block made every field NaN and every fighter "off screen", VERIFY_engine_resid2.md) and degenerate
 * finite ones: an eye on the interest or an up along the view (look-at normalises a zero vector), a zero-width field
 * of view (1 / tanf(0)). No CObj counts as unusable. */
static int mtbi_camera_finite(HSD_GObj* cam)
{
    HSD_CObj* cobj = (HSD_CObj*) cam->hsd_obj;
    Vec3 e, t, u;
    Mtx v;
    Mtx44 p;
    int i, j;
    if (cobj == NULL) {
        return 0;
    }
    HSD_CObjGetEyePosition(cobj, &e);
    HSD_CObjGetInterest(cobj, &t);
    HSD_CObjGetUpVector(cobj, &u);
    C_MTXLookAt(v, &e, &u, &t);
    for (i = 0; i < 3; i++) {
        for (j = 0; j < 4; j++) {
            if (!isfinite(v[i][j])) {
                return 0;
            }
        }
    }
    if (HSD_CObjGetProjectionType(cobj) == PROJ_PERSPECTIVE) {
        MTXPerspective(p, cobj->projection_param.perspective.fov, cobj->projection_param.perspective.aspect,
                       cobj->near, cobj->far);
        for (i = 0; i < 4; i++) {
            for (j = 0; j < 4; j++) {
                if (!isfinite(p[i][j])) {
                    return 0;
                }
            }
        }
    }
    return 1;
}

/* v2.4: Camera_80029CF8 with field of view fov (degrees) and the stage pan (degrees) neither divides by zero nor hits
 * an assert. Camera_80029BC4 divides the subject bounds by tanf(fov), and Camera_80029CF8 by
 * tan(fov/2 + a) + tan(fov/2 - a) = sin(fov) / (cos(fov/2 + a) cos(fov/2 - a)): both are 0 at fov = 0, and the camera
 * turns NaN. Half the fov plus the clamped pitch (cm_803BCCA0.x10..xC, plus the pan) and plus the clamped yaw
 * (x18..x14) must stay inside (-90, 90) degrees (HSD_ASSERT camera.c 1274, 1275, 1288 and 1289). Single precision, as
 * camera.c computes it (MTXDegToRad, Stage_GetCamPanAngleRadians). */
static int mtbi_fov_ok(f32 fov, int32_t pan_degrees)
{
    const f32 d2r = 0.01745329252F;
    const f32 half = 0.5F * (d2r * fov);
    const f32 pan = 0.0174532923847F * (f32) pan_degrees;
    const f32 lim = d2r * 90.0F;
    const f32 p_hi = (d2r * cm_803BCCA0.xC) + pan;
    const f32 p_lo = (d2r * cm_803BCCA0.x10) + pan;
    return fov > 0.0F && half + p_hi < lim && half - p_lo < lim && half + p_lo > -lim && half - p_hi > -lim &&
           half + (d2r * cm_803BCCA0.x14) < lim && half - (d2r * cm_803BCCA0.x18) < lim;
}

/* v2.3. What one rendered frame does for the fighters, without GX:
 *  - the camera's render: Camera_8002A4AC (CObj fov/interest/eye/near/far from the simulated transform);
 *  - ftDrawCommon_80080E18 -> ftLib_UpdateScreenVisibility (ftlib.c) for each fighter drawn (not sleeping), with the
 *    main CObj current: x221F_b0 = !Camera_80030CD8(cameraBox, &x2188);
 *  - the HUD magnifier's GX callback (ifmagnify.c): every is_offscreen = 0, then 1 for each slot whose fighter is off
 *    screen and can be magnified, if the HUD is visible (ifMagnify_IsHUDVisible) and the slot is not ignored.
 * fighter.c reads is_offscreen through ifMagnify_802FC998 on the next step, as in the game. No HSD_Rand call. */
static int mtbcam_projectable(Fighter* fp); /* v2.13 (agent:melee-camera): mtb_cam.c */
static void mtbcam_on_create(void);  /* v2.50 (agent:camera-dead-focus): mtb_cam.c, the camera-subject mask starts empty */
/* v2.49 (agent:native-v249, row 115): mtb_korng.c, included at the end (the KO explosion's private seed and particle lists) */
struct KoSave;
static void mtbko_on_create(void);
static void mtbko_spawn_enter(void);
static void mtbko_spawn_leave(void* ret);

static void mtbi_render_visibility(void)
{
    HSD_GObj* cam = Camera_80030A50();
    VsSceneController* vs = gmVs_GetSceneController();
    int i, j;
    s_onscreen_mask = 0;
    s_offscreen_mask = 0;
    if (cam == NULL) {
        return;
    }
    Camera_8002A4AC(cam);
    s_cam_bad = !mtbi_camera_finite(cam);
    if (s_cam_bad) { /* v2.4: nothing to project; nobody is marked off screen (no phantom damage), MTB_E_CAMERA */
        for (i = 0; i < 6; i++) {
            ifMagnify_804A1DE0.player[i].state.is_offscreen = 0;
        }
        return;
    }
    for (i = 0; i < 6; i++) {
        for (j = 0; j < 2; j++) {
            HSD_GObj* g = Player_GetEntityAtIndex(i, j);
            Fighter* fp;
            if (g == NULL) {
                continue;
            }
            fp = GET_FIGHTER(g);
            if (fp->is_sleeping) {
                continue;
            }
            if (mtbgr_is_phantom(i)) {
                /* v2.48 (agent:ans-camera): the phantom victim (mtb_grab.c) is never on or off screen: no onscreen bit (the
                 * host's camera fit and mtb_read_camera's onscreen_mask), no off-screen flag, no magnifier.
                 * v2.49 (agent:native-v249, row 63): every phantom of the pool, slots 1..5 */
                fp->x221F_b0 = false;
                continue;
            }
            if (!fp->x2229_b3 && !fp->x2220_b7) {
                /* v2.13: a camera point lbVector_WorldToScreen would assert on (not finite, |x| >= 50000) is off screen;
                 * the step then reports the fighter as MTB_E_NONFINITE, as it does without the camera */
                bool on = mtbcam_projectable(fp) && Camera_80030CD8(fp->x890_cameraBox, &fp->x2188);
                fp->x221F_b0 = !on;
                if (on && j == 0) {
                    s_onscreen_mask |= 1u << i;
                }
            } else {
                fp->x221F_b0 = false;
            }
        }
    }
    for (i = 0; i < MTB_PHANTOM_POOL_MAX; i++) {
        /* v2.50 (agent:phantoms-unlimited): the pool's fighters other than the anchor are no slot's entity, so the loop above never sees them; v2.48's
         * rule for each one: never on or off screen (no onscreen bit, no off-screen flag, no magnifier) */
        HSD_GObj* g = mtbgr_pool_gobj(i);
        if (g != NULL) {
            GET_FIGHTER(g)->x221F_b0 = false;
        }
    }
    for (i = 0; i < 6; i++) {
        ifMagnify_804A1DE0.player[i].state.is_offscreen = 0;
    }
    if (vs->state.hud_enabled != 0 && !ifAll_IsHUDHidden() && !Camera_80030130()) {
        for (i = 0; i < 6; i++) {
            HSD_GObj* g = Player_GetEntity(i);
            if (ifMagnify_804A1DE0.player[i].state.ignore_offscreen || g == NULL || mtbgr_is_phantom(i) || /* v2.48, v2.49 */
                !ftLib_IsOffscreen(g) ||
                !mtbcam_projectable(GET_FIGHTER(g)) || /* v2.13: ftLib_CanBeMagnified projects the camera point too */
                !ftLib_CanBeMagnified(g))
            {
                continue;
            }
            ifMagnify_804A1DE0.player[i].state.is_offscreen = 1;
            s_offscreen_mask |= 1u << i;
        }
    }
}

int32_t mtbi_set_stage_camera(const MtbStageCamera* c)
{
    const float* f;
    int k;
    if (s_state != ST_BOOTED) {
        return MTB_E_STATE;
    }
    if (c == NULL) {
        s_have_cam = 0;
        return MTB_OK;
    }
    if (c->size != sizeof(MtbStageCamera)) {
        return MTB_E_ARG;
    }
    {
        const float* fl[] = { &c->x20, &c->x24, &c->track_smooth, &c->angle_up, &c->angle_down, &c->angle_left,
                              &c->angle_right, &c->fixed_pos[0], &c->fixed_pos[1], &c->fixed_pos[2], &c->fixed_fov,
                              &c->fixed_vert_angle, &c->fixed_horz_angle, &c->track_ratio, &c->fixed_zoom };
        for (k = 0; k < (int) (sizeof fl / sizeof fl[0]); k++) {
            f = fl[k];
            if (!isfinite(*f)) {
                return MTB_E_ARG;
            }
        }
    }
    /* v2.4 (agent:kirby-camera): a block the match camera cannot run with is refused here, not at the creation
     * (an assert, MTB_E_PANIC) or after it (NaN everywhere). The rules are in mtb.h. MTB_TEST_ACCEPT_ANY_CAMERA: test
     * builds only, to reach the MTB_E_CAMERA report with a degenerate block. */
#ifndef MTB_TEST_ACCEPT_ANY_CAMERA
    if (c->reserved[0] != 0 || c->reserved[1] != 0 || c->reserved[2] != 0 || (c->fixed_cam != 0 && c->fixed_cam != 1)) {
        return MTB_E_ARG;
    }
    if (!(c->zoom_rate > 0 && c->zoom_rate < c->max_depth) || !(c->track_smooth > 0.0F) || !(c->track_ratio > 0.0F) ||
        !(c->fixed_zoom > 0.0F))
    {
        return MTB_E_ARG;
    }
    if (!(c->pausecam_zpos_min > 0 && c->pausecam_zpos_min <= c->pausecam_zpos_init &&
          c->pausecam_zpos_init <= c->pausecam_zpos_max))
    {
        return MTB_E_ARG;
    }
    if (!(c->fixed_vert_angle > -90.0F && c->fixed_vert_angle < 90.0F) ||
        !(c->fixed_horz_angle > -90.0F && c->fixed_horz_angle < 90.0F) || !(c->fixed_fov >= 1.0F && c->fixed_fov < 180.0F))
    {
        return MTB_E_ARG;
    }
    {
        /* vertical_tilt is the standard camera's field of view in degrees: Camera_80030730 -> cm_803BCCA0.x40 ->
         * target_fov (camera.c update_transform). The camera starts from the field of view of its CObj description
         * (cm_803BCB64, the CObj Camera_Create made) and eases toward vertical_tilt, so both ends must pass
         * mtbi_fov_ok. */
        HSD_GObj* cg = Camera_80030A50();
        const f32 fov0 = (cg != NULL && cg->hsd_obj != NULL) ? ((HSD_CObj*) cg->hsd_obj)->projection_param.perspective.fov
                                                             : (f32) c->vertical_tilt;
        if (!(c->vertical_tilt > 0) || !mtbi_fov_ok((f32) c->vertical_tilt, c->pan_degrees) ||
            !mtbi_fov_ok(fov0, c->pan_degrees))
        {
            return MTB_E_ARG;
        }
    }
    /* The fixed camera's eye. Stage_80224CAC casts it onto the stage plane z = 0 along its view direction and divides
     * by that direction's z: the interest lies on z = 0, so the eye's z is its distance to the stage. It must stand
     * between the near and far planes of FD's camera (MTBI_FD_NEAR_Z, MTBI_FD_FAR_Z): nearer, the stage is clipped and
     * as z -> 0 the look-at normalises an eye-to-interest vector whose square underflows (NaN view); z < 0 looks away
     * from the stage; farther, the stage is clipped and FLT_MAX-sized coordinates overflow the products. */
    if (!(c->fixed_pos[2] > MTBI_FD_NEAR_Z && c->fixed_pos[2] < MTBI_FD_FAR_Z) || !(fabsf(c->fixed_pos[0]) < MTBI_FD_FAR_Z) ||
        !(fabsf(c->fixed_pos[1]) < MTBI_FD_FAR_Z))
    {
        return MTB_E_ARG;
    }
    {
        const float a[] = { c->angle_up, c->angle_down, c->angle_left, c->angle_right };
        for (k = 0; k < 4; k++) {
            if (!(a[k] >= 0.0F && a[k] < 90.0F)) {
                return MTB_E_ARG;
            }
        }
    }
#endif
    s_cam = *c;
    s_have_cam = 1;
    return MTB_OK;
}

static void v3(float* d, const Vec3* s)
{
    d[0] = s->x;
    d[1] = s->y;
    d[2] = s->z;
}

int32_t mtbi_read_camera(MtbCameraState* o)
{
    HSD_GObj* cam;
    memset(o, 0, sizeof *o);
    o->size = sizeof *o;
    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    o->frame = s_frame;
    o->active = s_have_cam;
    o->damage_gate = Camera_80031144();
    o->onscreen_mask = s_onscreen_mask;
#ifdef MTB_CAMACC
    {
        Camera* c = mtbx_game_camera();
        int k;
        o->flags |= MTB_CAM_TRANSFORM;
        o->mode = (int32_t) c->mode;
        v3(o->interest, &c->transform.interest);
        v3(o->position, &c->transform.position);
        o->fov = c->transform.fov;
        v3(o->target_interest, &c->transform.target_interest);
        v3(o->target_position, &c->transform.target_position);
        o->target_fov = c->transform.target_fov;
        o->translation[0] = c->translation.x;
        o->translation[1] = c->translation.y;
        o->quake_offset[0] = c->quake_offset.x;
        o->quake_offset[1] = c->quake_offset.y;
        o->quake_scale = c->quake_scale;
        for (k = 0; k < (int) (sizeof c->quake_frames_left / sizeof c->quake_frames_left[0]); k++) {
            if (c->quake_frames_left[k] > o->quake_frames_left) {
                o->quake_frames_left = c->quake_frames_left[k];
            }
        }
        o->zoom_distance = c->x2C0;
        o->near_z = c->nearz;
        o->far_z = c->farz;
    }
#endif
    cam = Camera_80030A50();
    if (s_have_cam && cam != NULL && cam->hsd_obj != NULL) {
        Vec3 v;
        HSD_CObjGetEyePosition((HSD_CObj*) cam->hsd_obj, &v);
        v3(o->cobj_eye, &v);
        HSD_CObjGetInterest((HSD_CObj*) cam->hsd_obj, &v);
        v3(o->cobj_interest, &v);
        o->flags |= MTB_CAM_COBJ;
        {
            HSD_CObj* cobj = (HSD_CObj*) cam->hsd_obj;
            Scissor sc;
            int k;
            HSD_CObjGetScissor(cobj, &sc);
            o->scissor[0] = sc.left;
            o->scissor[1] = sc.right;
            o->scissor[2] = sc.top;
            o->scissor[3] = sc.bottom;
            o->cobj_fov = cobj->projection_param.perspective.fov;
            o->cobj_aspect = cobj->projection_param.perspective.aspect;
            for (k = 0; k < 4; k++) {
                HSD_GObj* g = Player_GetEntity(k);
                if (g != NULL) {
                    Fighter* fp = GET_FIGHTER(g);
                    if (fp->x890_cameraBox != NULL) {
                        v3(o->subject_pos[k], &fp->x890_cameraBox->bone_pos);
                    }
                    o->screen_pos[k][0] = fp->x2188.x;
                    o->screen_pos[k][1] = fp->x2188.y;
                }
            }
        }
    }
    { /* v2.4: report a non-finite camera (the struct stays filled) */
        const float* fl[] = { o->interest, o->position, &o->fov, o->target_interest, o->target_position,
                              &o->target_fov, o->translation, o->quake_offset, &o->quake_scale, &o->zoom_distance,
                              &o->damage_gate, &o->near_z, &o->far_z, o->cobj_eye, o->cobj_interest, &o->cobj_fov,
                              &o->cobj_aspect, o->subject_pos[0], o->subject_pos[1], o->subject_pos[2],
                              o->subject_pos[3] };
        const int nf[] = { 3, 3, 1, 3, 3, 1, 2, 2, 1, 1, 1, 1, 1, 3, 3, 1, 1, 3, 3, 3, 3 };
        int k, j;
        _Static_assert(sizeof fl / sizeof fl[0] == sizeof nf / sizeof nf[0], "camera field table");
        for (k = 0; k < (int) (sizeof nf / sizeof nf[0]); k++) {
            for (j = 0; j < nf[k]; j++) {
                if (!isfinite(fl[k][j])) {
                    return MTB_E_CAMERA;
                }
            }
        }
    }
    return MTB_OK;
}

int32_t mtbi_read_camera_offscreen(void)
{
    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    return (int32_t) s_offscreen_mask;
}

/* Defined in mtb_wof.c, included after mtb_draw.c. create_all and respawn need them earlier. */
static void mtbw_forget_slot(int slot);
static int mtbw_block_same_step_respawn(int slot);
static void mtbw_on_match_create(void);

int32_t mtbi_create_all(void)
{
    (void)mtbi_ce_clear(); /* a new camera creation must not inherit a previous external batch */
    Vec3 spawn;
    int nused = 0;
    int i;

    if (s_state != ST_BOOTED || !s_have_pending) {
        return MTB_E_STATE;
    }
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        nused += s_cfg[i].used;
    }
    if (nused == 0) {
        return MTB_E_ARG;
    }

    /* The match data with the game's defaults (gm_InitVsMode -> gm_SetupRulesDefaults +
     * gm_SetupAllPlayerDefaults); only what the selection screens would change: each used
     * port = its ckind, human; stage Final Destination. */
    gm_SetupRulesDefaults(&s_smd.rules);
    gm_SetupAllPlayerDefaults(s_smd.players);
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        if (s_cfg[i].used) {
            s_smd.players[i].ckind = (s8) s_cfg[i].ckind;
            s_smd.players[i].slot_type = s_cfg[i].cpu_level ? Gm_PKind_Cpu : Gm_PKind_Human;
            if (s_cfg[i].cpu_level) {
                s_smd.players[i].cpu_kind = 4;
                s_smd.players[i].cpu_level = s_cfg[i].cpu_level;
            }
        }
    }
    s_smd.rules.stkind = St_Kind_Last;
    mtbm_before_players(); /* v2.11: nothing without mtb_set_match */
    mtbg_log("[mtb] create: fn_8016DCC0 (players), %d slot(s)\n", nused);
    fn_8016DCC0(&s_smd);
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        s_initial_player[i] = *Player_GetPtrForSlot(i);
    }
    for (i = MTB_MAX_SLOTS; i < MTB_ENGINE_SLOTS; i++) { /* v2.49 (row 63) */
        s_initial_engine[i - MTB_MAX_SLOTS] = *Player_GetPtrForSlot(i);
    }

    /* OMITTED as in the probe: lbRefract_800222A4 (refraction, drawing only). */
    lb_8000FCDC();
    efLib_Init();
    efAsync_LoadSync(0);
    efAsync_LoadSync(0x1F);
    Player_80036DD8();
    ftCo_800C06C0();
    mpColl_80041C78();
    Ground_801C0378(0x40);

    /* Stage_802251E8 -> Ground_801C0754: ONLY its first two lines (PROBE_LOG rows 14-15):
     * stage_info defaults (camera, blast zones +-99999) and the stage identity. */
    Ground_801BFFB0();
    stage_info.grkind = Stage_8022519C(s_smd.rules.stkind);

    /* OMITTED: it_8026D018 (random item spawner). lbAudioAx_8002785C (the fighters' and the stage's sound banks)
     * runs at its place only when the sound channel is on (v2.9, agent:w1-sounds, mtb_audio.c). */
    Item_80266F70();
    Item_80266FCC();
    mtba_match_banks();

    /* Stage_8022524C -> Ground_801C0800 ends with "mpLibLoad(coll_data); mpLib_80058820();".
     * SUBSTITUTION: the caller's collision instead of the stage's. */
    mtbg_log("[mtb] create: mpLibLoad(caller collision) + mpLib_80058820\n");
    if (s_have_cam) { /* v2.3: Stage_8022524C's camera params */
        mtbi_stage_camera_params();
    }
    install_collision();
    mpLib_80058820();
    if (s_have_cam) { /* v2.3: fn_8016E730, before fn_8016E2BC */
        Camera_80030730(Ground_801C20D0());
    }

    /* fn_8016E2BC (gmvs.c). One slot: its single-fighter branch as v1 did it (facing +1 when
     * not given, fn_8016DEEC without rivals). Several: the multiplayer loop, in slot order;
     * the facing rule is the loop's own (spawn x >= 0 faces left). OMITTED: fn_8016DEEC (it
     * needs the stage's spawn points) and the entry sound. */
    Player_80036DA4();
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        if (!s_cfg[i].used) {
            continue;
        }
        if (s_cfg[i].facing != 0.0F) {
            Player_SetFacingDirection(i, s_cfg[i].facing);
        } else if (Player_GetFacingDirection(i) == 0.0F) {
            Player_SetFacingDirection(i, nused == 1 ? +1.0F : (s_cfg[i].x >= 0.0F ? -1.0F : +1.0F));
        }
        /* SUBSTITUTION of Stage_80224E64 (the stage's spawn points): the caller's point. */
        spawn.x = s_cfg[i].x;
        spawn.y = s_cfg[i].y;
        spawn.z = 0.0F;
        Player_80032768(i, &spawn);
        { /* v2.14 (agent:slippi-rules): Slippi's NeutralSpawn hooks here (main.dol 0x8016E510); mtb_slippi.c decides */
            int mtbx_slp_neutral_spawn(int slot, int stkind);
            mtbx_slp_neutral_spawn(i, s_smd.rules.stkind);
        }
        Player_SetUnk45(i, fn_80160840(gm_80160854(Player_GetPadPort(i), Player_GetTeam(i),
                                                   s_smd.rules.is_teams == true,
                                                   Player_GetPlayerSlotType(i))));
        mtbg_log("[mtb] create: Player_80031AD0(%d) -> Fighter_Create ckind %d at (%.4f, %.4f), facing %+.0f\n",
                 i, (int) s_cfg[i].ckind, s_cfg[i].x, s_cfg[i].y, Player_GetFacingDirection(i));
        Player_80031AD0(i);
    }
    fn_8016E124();
    /* v2.2, in fn_8016E730's order (gmvs.c): Stage_80225298 (the stage's ground GObjs and OnInit), then,
     * after the camera and HUD steps (omitted), sfx_setupCrowdSFX: crowdsfx_ptr = &crowdsfx and its GObj
     * (fn_803219AC). Without it every crowd reaction (Fox's aerial Illusion end, ftCommon_8007EFC8,
     * knockback gasps) read a NULL crowdsfx_ptr. It only touches crowdsfx, audio stubs and player
     * stats (pl_8003FDA0/FDC8); no return value of it reaches the physics. */
    mtbi_stage_onload();
    if (s_have_cam) { /* v2.3 */
        mtbi_match_camera_on();
    }
    sfx_setupCrowdSFX();
    mtbm_match_start(); /* v2.11: fn_8016E730's lbBgFlash_Init(0xFF) (every creation) and rules.on_match_start (mtb_set_match only) */
    /* gm_Scene_Training_OnEnter does it right after fn_8016E730; VS on "GO" (v2.16: mtb_set_start_lock). */
    if (!mtbr3_start_locked()) {
        ftLib_EnableAllInput();
    }
    mtbr3_after_create(); /* v2.16: the lava device (mtb_set_lava) */

    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        if (s_cfg[i].used && Player_GetEntity(i) == NULL) {
            return MTB_E_NO_FIGHTER;
        }
    }
    s_host_view = (MtbHostView) { 0 };
    s_air_jump_mask = 0;
    mtbcam_on_create(); /* v2.50 (agent:camera-dead-focus): new fighters, new camera boxes, everybody a subject */
    s_state = ST_FIGHTER;
    s_frame = 0;
    s_flags = 0;
    mtbheal_reset_lives();
    mtbw_on_match_create();
    mtbgr_on_create(); /* v2.44: new fighters, no phantom */
    s_profile_ready = 0; /* v2.50: the pool's profile slot is the creation's default again */
    mtbko_on_create(); /* v2.49 (agent:native-v249, row 115; mtb_korng.c): efLib_Init emptied the particle lists; the KO world too */
    mtbaim_on_create(); /* v2.45 (agent:d2e-native, mtb_items.c): the turn-on-fire flags are cleared with the aim's owner fighters */
    return MTB_OK;
}

/* Host hand-over: only this slot is destroyed/recreated; no match reset or global input change.
 * Player_80031EBC is Melee's entity teardown, including its second fighter and held items. */
static int32_t replace_slot_any(int32_t slot, int32_t kind, float x, float y, float facing);
int32_t mtbi_replace_slot(int32_t slot, int32_t kind, float x, float y, float facing)
{
    if (s_state != ST_FIGHTER) return MTB_E_STATE;
    if (slot < 0 || slot >= MTB_MAX_SLOTS) return MTB_E_SLOT;
    if (kind < -1 || kind >= CKind_Playable_Count || !finite2(x, y) ||
        (facing != 1.0F && facing != -1.0F)) return MTB_E_ARG;
    return replace_slot_any(slot, kind, x, y, facing);
}

/* v2.46 (agent:d2c-swallow): the fighters exist (mtb_create_fighters ran): for mtb_grab.c's entries. A query only. */
int mtbi_fighters_ready(void)
{
    return s_state == ST_FIGHTER;
}

/* v2.44 (agent:d2b-grabs): the phantom victim, a Sandbag (ChKind_Sandbag, the Home-Run Contest's fighter) in a FREE slot,
 * made by the hand-over path below and parked at once (mtb_grab.c). mtb.h, block v2.44.
 * v2.49 (agent:native-v249, row 63; mtb.h "native-v249 (v2.49)" 1): R2: only engine-only slots 4..5 (create_engine_phantom).
 * Player slots 0..3 are rejected even when vacant, so a later CPU or human can always join.
 * v2.50 (agent:phantoms-unlimited; mtb.h "phantoms-unlimited (v2.50)" 1): no phantom in any slot: the pool outside player_slots
 * (create_pool_phantom). An engine slot is never free for a phantom. */
static int32_t create_pool_phantom(HSD_GObj** out);

int mtbi_phantom_slot_free(int32_t slot)
{
    (void) slot;
    return 0; /* v2.50: no phantom lives in an engine slot; every slot stays free for a human or a CPU */
}

int32_t mtbi_phantom_create(int32_t slot)
{
    int32_t r;
    u32 seed;
    HSD_GObj* g = NULL;
    if (s_state != ST_FIGHTER) return MTB_E_STATE;
    if (mtbgr_pool_index(slot) < 0) return slot >= 0 && slot < MTB_ENGINE_SLOTS ? MTB_E_PHANTOM : MTB_E_SLOT; /* v2.50: a handle */
    if (mtbgr_pool_made(slot)) return MTB_E_PHANTOM;
    /* v2.50: Camera_80029044 spins forever without a free subject; a phantom never takes the last ones */
    if (mtbgr_camera_free() < MTB_PHANTOM_CAM_RESERVE + 1u) {
        mtbgr_pool_refused();
        return MTB_E_PHANTOM;
    }
    /* v2.47 (agent:d2d-reflect, found by the d2c review): making and parking the phantom draws twice from Melee's RNG
     * (HSD_Randi in the fighter's creation), which shifted every later random number of the session: the phantom is the host's
     * device, not a fighter of the match, so the match's random sequence is put back exactly as it was. */
    seed = *HSD_RandSeedPtr;
    r = create_pool_phantom(&g);
    if (r != MTB_OK) {
        *HSD_RandSeedPtr = seed;
        return r;
    }
    /* No stock: the stamina end (gm_801B9600, gmstamina.c) marks a slot with 0 stocks eliminated and never counts it, and
     * the host decides the stock end from its own planned slots. The phantom is never KO'd (parked = asleep). v2.50: the
     * profile's slot (its only entity is the pool's anchor). */
    Player_SetStocks(MTB_PHANTOM_ID_SLOT, 0);
    mtbgr_phantom_created(slot, g);
    *HSD_RandSeedPtr = seed;
    return MTB_OK;
}

/* v2.50: MTB_PHANTOM_ID_SLOT's StaticPlayer as v2.49's create_engine_phantom set up a phantom's slot (replace_slot_any's player
 * setup without the host tables, from the creation's own defaults of that slot; pad port 0 is only a valid index for the
 * rumble table, the rumble flag stays off; core/game_fma.py tag phantomslot gives player_idx >= 4 a neutral pad). Every pool
 * fighter reads it (Fighter_UnkInitLoad_80068914 and the Player_* accessors of the grab / throw / bury code take fp->player_idx).
 * Its entity is the pool's ANCHOR (create_pool_phantom), kept across a reset of the profile: the per-slot statistics of
 * pl/plbonuslib.c (fn_8003F53C from Fighter_procAnim's pl_800411C4, pl_8003FAA8 from Fighter_procPlayer, ...) read
 * Player_GetEntityAtIndex(fp->player_idx, ...) without a NULL test, as every live fighter's slot has its entity in Melee.
 * force 0: only if this creation did not set it yet. */
void mtbi_phantom_profile(int force)
{
    StaticPlayer* player;
    Vec3 spawn = { 0.0F, 0.0F, 0.0F };
    HSD_GObj* anchor;
    s32 state;
    if (!force && s_profile_ready) {
        return;
    }
    player = Player_GetPtrForSlot(MTB_PHANTOM_ID_SLOT);
    anchor = player->player_entity[0];
    state = player->player_state;
    *player = s_initial_engine[MTB_PHANTOM_ID_SLOT - MTB_MAX_SLOTS];
    player->player_state = 0;
    player->player_entity[0] = player->player_entity[1] = NULL;
    if (anchor != NULL && mtbgr_is_phantom_fighter(anchor->user_data)) {
        player->player_entity[0] = anchor; /* the pool's anchor stays (never a fighter of the match) */
        player->player_state = state;
    }
    player->ckind = ChKind_Sandbag;
    player->pkind = Gm_PKind_NA; /* profile + anchor for accessors, no match participation */
    player->cpu_level = 0; /* never a Versus brain: ftCo_IsCpuControlled requires Gm_PKind_Cpu */
    player->costume_id = 0;
    player->flags.b0 = 0; /* no rumble */
    player->flags.b2 = 0;
    player->transformed[0] = 0;
    player->transformed[1] = 1;
    player->pad_port = 0;
    Player_SetFacingDirection(MTB_PHANTOM_ID_SLOT, 1.0F);
    Player_80032768(MTB_PHANTOM_ID_SLOT, &spawn);
    Player_SetStocks(MTB_PHANTOM_ID_SLOT, 0);
    s_profile_ready = 1;
}

/* v2.50: one pool fighter. Player_80031AD0's own call of Fighter_Create (pl/player.c:224-230) with the profile's slot. Only the
 * FIRST one of a creation is written to the profile slot's player_entity[0] (player_state 2, as Player_80031AD0 leaves a slot):
 * the anchor that the per-slot statistics read (mtbi_phantom_profile); every other one is in no slot at all. The anchor is in the
 * engine-only slot MTB_PHANTOM_ID_SLOT, never in a player's 0..3, and every v2.48 / v2.49 rule of a phantom's slot holds for it
 * (mtbgr_is_phantom(MTB_PHANTOM_ID_SLOT): no on / off-screen bit, no magnifier, never the camera's follow point). */
static int32_t create_pool_phantom(HSD_GObj** out)
{
    struct plAllocInfo info;
    HSD_GObj* g;
    StaticPlayer* player = Player_GetPtrForSlot(MTB_PHANTOM_ID_SLOT);
    if (player->player_entity[1] != NULL || (player->player_entity[0] != NULL && !mtbgr_is_phantom_fighter(player->player_entity[0]->user_data))) {
        return MTB_E_PHANTOM; /* never: only the pool's anchor ever registers in the profile's slot */
    }
    mtbo_recycle_enable();
    mtbi_phantom_profile(1); /* as v2.49 did for each phantom's slot: every creation starts from the same profile */
    memset(&info, 0, sizeof info);
    info.internal_id = Ft_Kind_Sandbag; /* ftMapping_list[ChKind_Sandbag] (pl/player.c:69), no second entity */
    info.slot = MTB_PHANTOM_ID_SLOT;
    info.b0 = false;
    info.has_transformation = false;
    info.x5 = -1;
    g = Fighter_Create(&info);
    if (g == NULL || g->user_data == NULL) {
        return MTB_E_NO_FIGHTER;
    }
    if (player->player_entity[0] == NULL) {
        player->player_entity[0] = g; /* the anchor (Player_80031AD0: player_entity[0] = Fighter_Create(...); player_state = 2) */
        player->player_state = 2;
    }
    if (!mtbr3_start_locked()) ftLib_EnableInput(g);
    *out = g;
    return MTB_OK;
}

static int32_t replace_slot_any(int32_t slot, int32_t kind, float x, float y, float facing)
{
    StaticPlayer* player;
    Vec3 spawn = { x, y, 0.0F };
    int j;
    mtbo_recycle_enable();
    /* Player_80031EBC's same cleanup, with the non-visual variant of D4F24.
     * A hand-over is not a death: index 1 emits unattached 0x43F generators that
     * accumulate forever when relays occur without simulation ticks. */
    for (j = 0; j < 2; j++) {
        StaticPlayer* old = Player_GetPtrForSlot(slot);
        HSD_GObj* g = old->player_entity[old->transformed[j]];
        if (g != NULL) {
            if (!ftLib_IsSleeping(g)) ftCo_800D4F24(g, 0);
            HSD_GObjFree(g);
        }
    }
    mtbi_hit_forget_slot(slot);
    mtbheal_forget_slot(slot);
    mtbw_forget_slot(slot);
    mtbgr_forget_slot(slot); /* v2.44: the phantom, or the slot that held it */
    player = Player_GetPtrForSlot(slot);
    *player = s_initial_player[slot];
    player->player_state = 0;
    player->pkind = Gm_PKind_NA;
    player->player_entity[0] = player->player_entity[1] = NULL;
    s_cfg[slot].used = 0;
    if (kind == -1) {
        s_cfg[slot].cpu_level = 0; /* closing the slot clears the brain; the next replace starts human */
        return MTB_OK;
    }
    player->ckind = kind;
    player->pkind = s_cfg[slot].cpu_level ? Gm_PKind_Cpu : Gm_PKind_Human;
    if (s_cfg[slot].cpu_level) {
        player->cpu_type = 4;
        player->cpu_level = s_cfg[slot].cpu_level;
    }
    player->costume_id = 0;
    player->flags.b2 = 0;
    player->transformed[0] = 0;
    player->transformed[1] = 1;
    Player_SetFacingDirection(slot, facing);
    Player_80032768(slot, &spawn);
    s_cfg[slot] = (SlotCfg) { 1, kind, x, y, facing, s_cfg[slot].cpu_level };
    Player_80031AD0(slot);
    for (j = 0; j < 2; j++) {
        HSD_GObj* g = Player_GetEntityAtIndex(slot, j);
        if (g != NULL && !mtbr3_start_locked()) ftLib_EnableInput(g);
    }
    return Player_GetEntity(slot) != NULL ? MTB_OK : MTB_E_NO_FIGHTER;
}

int mtbi_slp_booted(void); /* v2.14 (agent:slippi-rules): mtb_set_neutral_spawn's lifecycle check (mtb_slippi.c) */
int mtbi_slp_booted(void)
{
    return s_state == ST_BOOTED;
}

int32_t mtbi_create(int32_t ckind, float x, float y, float facing)
{
    int32_t r;
    if (s_state != ST_BOOTED || !s_have_pending) {
        return MTB_E_STATE;
    }
    r = mtbi_set_slot(0, ckind, x, y, facing);
    if (r != MTB_OK) {
        return r;
    }
    return mtbi_create_all();
}

static int pad_axis_ok(float v, float lo, float hi)
{
    return isfinite(v) && v >= lo && v <= hi;
}

static int pad_ok(const MtbPad* pad)
{
    return pad->reserved == 0 && pad_axis_ok(pad->stick_x, -1.0F, 1.0F) &&
           pad_axis_ok(pad->stick_y, -1.0F, 1.0F) && pad_axis_ok(pad->cstick_x, -1.0F, 1.0F) &&
           pad_axis_ok(pad->cstick_y, -1.0F, 1.0F) && pad_axis_ok(pad->trigger_l, 0.0F, 1.0F) &&
           pad_axis_ok(pad->trigger_r, 0.0F, 1.0F);
}

/* The port's Slippi hook, called by Fighter_procInput right after the fighter read its pad
 * (fighter.c:1920). The DLL records no replay; it only keeps the seed Slippi would write. */
#ifdef MTB_DIAG_RAND
#include <stdio.h>
#include <stdlib.h>
s32 __real_HSD_Randi(s32 m);
f32 __real_HSD_Randf(void);
s32 __real_HSD_Rand(void);
static FILE* s_dgf;
static int s_dg_frame, s_dg_pre, s_dg_init;
static void mtbd_begin(int f)
{
    if (!s_dg_init) {
        const char* lp = getenv("MTB_DIAG_RAND_LOG");
        s_dg_init = 1;
        if (lp != NULL) s_dgf = fopen(lp, "w");
    }
    s_dg_frame = f;
    s_dg_pre = 0;
}
static void mtbd_log(const char* k, void* ra)
{
    if (s_dgf != NULL) fprintf(s_dgf, "%d %s %d %p %08x\n", s_dg_frame, k, s_dg_pre, ra, *HSD_RandSeedPtr);
}
s32 __wrap_HSD_Randi(s32 m) { mtbd_log("Randi", __builtin_return_address(0)); return __real_HSD_Randi(m); }
f32 __wrap_HSD_Randf(void) { mtbd_log("Randf", __builtin_return_address(0)); return __real_HSD_Randf(); }
s32 __wrap_HSD_Rand(void) { mtbd_log("Rand", __builtin_return_address(0)); return __real_HSD_Rand(); }
#endif

void pc_slp_pre_frame(HSD_GObj* gobj)
{
    Fighter* fp;
    if (gobj == NULL || gobj->user_data == NULL) {
        return;
    }
    fp = GET_FIGHTER(gobj);
    if (fp->player_idx < MTB_MAX_SLOTS && Player_GetEntityAtIndex(fp->player_idx, 0) == gobj) {
        s_pre_seed[fp->player_idx] = *HSD_RandSeedPtr;
#ifdef MTB_DIAG_RAND
        if (fp->player_idx == 0) { s_dg_pre = 1; if (s_dgf) fprintf(s_dgf, "%d P1PRE %08x%c", s_dg_frame, *HSD_RandSeedPtr, 10); }
#endif
    }
}

int32_t mtbi_set_air_jump_refill(uint32_t slot_mask)
{
    if (s_state != ST_FIGHTER) return MTB_E_STATE;
    if (slot_mask & ~0xFu) return MTB_E_AIR_JUMP_MASK;
    s_air_jump_mask = slot_mask;
    return MTB_OK;
}

static void air_jump_before_step(void)
{
    int slot, sub;
    if (!s_air_jump_mask) return;
    for (slot = 0; slot < MTB_MAX_SLOTS; slot++) {
        if (!(s_air_jump_mask & (1u << slot)) || !s_cfg[slot].used) continue;
        for (sub = 0; sub < 2; sub++) {
            HSD_GObj* g = Player_GetEntityAtIndex(slot, sub);
            Fighter* fp;
            int cap;
            if (g == NULL || g->user_data == NULL) continue;
            fp = GET_FIGHTER(g);
            if (fp->stamina_dead || fp->is_sleeping ||
                (fp->motion_id >= 0 && fp->motion_id <= 13) || fp->ground_or_air != GA_Air) continue;
            cap = fp->co_attrs.max_jumps - 1;
            if (cap >= 0 && fp->x1968_jumpsUsed > cap) fp->x1968_jumpsUsed = cap;
        }
    }
}

static int mtbw_pending(int slot);
static void mtbw_before_step(void);
static void mtbw_after_step(void);
static void mtbcam_after_procs(void); /* v2.13 (agent:melee-camera): mtb_cam.c, included at the end */

int32_t mtbi_step_pads(const MtbPad* pads, int32_t npads)
{
    static const MtbPad neutral;
    HSD_GObj* gobj;
    Fighter* fp;
    HSD_PadStatus* ps;
    int i;
    int bad = 0;

    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    if (pads == NULL || npads < 1 || npads > MTB_MAX_SLOTS) {
        return MTB_E_ARG;
    }
    for (i = 0; i < npads; i++) {
        if (!pad_ok(&pads[i])) {
            return MTB_E_ARG;
        }
    }
    if (Player_GetEntity(0) == NULL && s_cfg[0].used) {
        return MTB_E_NO_FIGHTER;
    }
    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        const MtbPad* pad = mtbw_pending(i) ? &neutral : i < npads ? &pads[i] : &neutral;
        int port;
        if (!s_cfg[i].used || (gobj = Player_GetEntity(i)) == NULL) {
            continue;
        }
        fp = GET_FIGHTER(gobj);
        port = fp->pad_port < 4 ? fp->pad_port : 0;
        /* Exactly what Fighter_procInput reads (fighter.c): button and the nml_* floats. */
        ps = &HSD_PadGameStatus[port];
        ps->button = pad->buttons;
        ps->nml_stickX = pad->stick_x;
        ps->nml_stickY = pad->stick_y;
        ps->nml_subStickX = pad->cstick_x;
        ps->nml_subStickY = pad->cstick_y;
        ps->nml_analogL = pad->trigger_l;
        ps->nml_analogR = pad->trigger_r;
    }

    /* One frame as the game gives it in gm_RunSimTick: HSD_GObj_RunProcs is the only part
     * of that tick that moves GObjs (PROBE_LOG.md, "Como avanza un frame"). */
#ifdef MTB_DIAG_RAND
    mtbd_begin(s_frame);
#endif
    mtbheal_before_procs();
    mtbi_hit_begin_step(s_frame); /* v2.6 hit bridge (mtb_hit.c): the frame its drain applies */
    mtba_before_procs(); /* v2.9 (agent:w1-sounds): lbAudioAx_80027DF8 when the sound channel is on (gm_RunSimTick) */
    mtbr3_before_frame(s_frame); /* v2.16: "GO" of mtb_set_start_lock */
    mtbit_before_procs(); /* v2.20 (agent:peach-items, mtb_items.c): the item notes of mtb_note_item_hit_npc, if any */
    mtbw_before_step();
    air_jump_before_step();
    mtbgr_begin_step(s_frame); /* v2.44 (mtb_grab.c): the frame its drain applies; the bodies' push results start at 0 */
    HSD_GObj_RunProcs();
    mtbw_after_step();
    mtbaim_after_procs(); /* v2.30: newly spawned/released projectile initial directions */
    s_frame++;
    mtbheal_after_procs();
    mtbi_hit_end_step(s_frame); /* v2.6 hit bridge: activations, expired hits (reads the game, writes only mtb_hit.c) */
    mtbgr_end_step(s_frame); /* v2.44: expired grabs */
    mtba_after_procs(); /* v2.9: the 5 ms AX frames of this step (3, 3, 4) when the sound channel is on */
    mtbcam_after_procs(); /* v2.13: the camera follow (mtb_cam.c); nothing unless mtb_set_camera_follow turned it on */
    if (s_have_cam) { /* v2.3: the render's visibility and the HUD magnifier, without GX */
        mtbi_render_visibility();
    }
    mtbi_draw_effects(); /* v2.5 (agent:draw-effects-step): what the render writes; after the camera, as in Melee */

    for (i = 0; i < MTB_MAX_SLOTS; i++) {
        if (!s_cfg[i].used || (gobj = Player_GetEntity(i)) == NULL) {
            continue;
        }
        fp = GET_FIGHTER(gobj);
        if (!finite2(fp->cur_pos.x, fp->cur_pos.y) || !finite2(fp->self_vel.x, fp->self_vel.y) ||
            !finite2(fp->x8c_kb_vel.x, fp->x8c_kb_vel.y) || !isfinite(fp->gr_vel))
        {
            bad = 1;
        }
    }
    if (Player_GetEntity(0) == NULL && s_cfg[0].used) {
        return MTB_E_NO_FIGHTER;
    }
    if (bad) {
        s_flags |= MTB_FLAG_NONFINITE;
        return MTB_E_NONFINITE;
    }
    s_flags &= ~MTB_FLAG_NONFINITE;
    if (s_have_cam && s_cam_bad) { /* v2.4 */
        return MTB_E_CAMERA;
    }
    return MTB_OK;
}

int32_t mtbi_step(const MtbPad* pad)
{
    if (pad == NULL) {
        return MTB_E_ARG;
    }
    return mtbi_step_pads(pad, 1);
}

int32_t mtbi_read_slot(int32_t slot, MtbFighterState* o)
{
    return mtbi_read_slot_entity(slot, MTB_SUB_MAIN, o);
}

/* v2.45 (agent:d2e-native; mtb.h "d2e-native (v2.45)" 3; u09b TASK_REPORT 8): Kirby's copy ability. PURE: reads three fields
 * of the slot's main fighter (fp->u is a union: u.kb only for Ft_Kind_Kirby). The lifecycle and the fighter lookup are
 * pp_read_pose's (ST_FIGHTER; s_cfg[slot].used ? Player_GetEntity(slot) : NULL). */
int32_t mtbi_read_kirby_copy(int32_t slot, MtbKirbyCopy* out);

/* v2.49 (agent:ans-camera, MeleeTerraria row 42: the camera-limit KO plays the blast-zone explosion): ft_0D31.c spawnDeadEffect's
 * explosion for slot's main fighter at (x, y) turned by angle, WITHOUT a death: efSync_Spawn(0x42C if gm_801693BC else 0x42B,
 * gobj, &pos, &angle, &p_ftCommonData->x4F4, the port's two colours of Fighter_804D650C / 804D6508 by Player_GetUnk45), the
 * side's KO sound (MTB_KO_EFFECT_SOUND: 0x88 left, 0x89 right, 0x61 top / bottom, as DeadLeft / DeadRight / DeadUp / DeadDown) and
 * Camera_RequestQuake(QuakeKind_Large) (MTB_KO_EFFECT_QUAKE). No state of the fighter changes. Never the phantom victim. */
int32_t mtbi_spawn_ko_effect(int32_t slot, float x, float y, float angle, uint32_t flags)
{
    HSD_GObj* g;
    Fighter* fp;
    Vec3 pos;
    int offset, rgb1, rgb2, kind;
    u8* c1;
    u8* c2;
    f32 scale;
    u32 seed = 0;
    void* ret;
    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    if ((flags & ~(MTB_KO_EFFECT_SOUND | MTB_KO_EFFECT_QUAKE)) != 0 || !finite2(x, y) || !isfinite(angle)) {
        return MTB_E_ARG;
    }
    g = s_cfg[slot].used && !mtbgr_is_phantom(slot) ? Player_GetEntity(slot) : NULL; /* v2.49: no phantom of the pool */
    if (g == NULL || g->user_data == NULL) {
        return MTB_E_NO_FIGHTER;
    }
    fp = GET_FIGHTER(g);
    pos.x = x;
    pos.y = y;
    pos.z = fp->cur_pos.z;
    offset = Player_GetUnk45(fp->player_idx) << 2;
    c1 = Fighter_804D650C + offset;
    c2 = Fighter_804D6508 + offset;
    rgb1 = (c1[0] << 16) | (c1[1] << 8) | c1[2];
    rgb2 = (c2[0] << 16) | (c2[1] << 8) | c2[2];
    kind = gm_801693BC(fp->player_idx) ? 0x42C : 0x42B;
    scale = p_ftCommonData->x4F4;
    /* the host's explosion is not an event of the match. v2.49 (agent:native-v249, row 115; mtb_korng.c): everything it does runs
     * in its own world -- its spawn here (with the sound and the quake), its effect proc and its particles every step -- with
     * its own seed and particle lists, so Melee's random sequence and particles never see it (the ko-effect candidate only put
     * the seed back after the spawn; the explosion's animation and particles still drew Melee's RNG while it lived) */
    mtbko_spawn_enter();
    ret = efSync_Spawn(kind, g, &pos, &angle, &scale, rgb1, rgb2);
    if (flags & MTB_KO_EFFECT_SOUND) {
        int sfx = angle < -0.7854F ? 0x88 : (angle > 0.7854F && angle < 2.3562F) ? 0x89 : 0x61;
        ft_PlaySFX(fp, sfx, 0x7F, 0x40);
    }
    if (flags & MTB_KO_EFFECT_QUAKE) {
        Camera_RequestQuake(QuakeKind_Large, &pos);
    }
    mtbko_spawn_leave(ret);
    (void) seed;
    return MTB_OK;
}

int32_t mtbi_read_kirby_copy(int32_t slot, MtbKirbyCopy* out)
{
    MtbKirbyCopy k;
    HSD_GObj* g;
    Fighter* fp;
    if (out == NULL) {
        return MTB_E_ARG;
    }
    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    g = s_cfg[slot].used ? Player_GetEntity(slot) : NULL;
    if (g == NULL || g->user_data == NULL) {
        return MTB_E_NO_FIGHTER;
    }
    fp = GET_FIGHTER(g);
    memset(&k, 0, sizeof k);
    k.size = sizeof k;
    k.fighter_kind = (int32_t) fp->kind;
    k.attach_part = -1;
    if (fp->kind == Ft_Kind_Kirby) {
        k.copy_kind = (int32_t) fp->u.kb.hat.kind;
        k.attach_part = 6; /* ftKb_UnkMtxFunc0: fp->parts[6].joint */
        if (fp->u.kb.hat.jobj != NULL) {
            k.flags |= MTB_KC_HAT_TREE;
            if (fp->x2225_b2) {
                k.flags |= MTB_KC_HAT_SHOWN;
            }
        } else if (fp->u.kb.hat.x14.data != NULL) {
            k.flags |= MTB_KC_PARTS;
        }
    }
    *out = k;
    return MTB_OK;
}

/* v2.8 (agent:w1-nana): sub MTB_SUB_PARTNER reads the slot's partner (mtb_nana.c mtbn_partner: Nana) and, unlike the
 * main entity, reports its absence: MTB_E_STATE before the fighters exist, MTB_E_NO_FIGHTER without a partner. */
int32_t mtbi_read_slot_entity(int32_t slot, int32_t sub, MtbFighterState* o)
{
    HSD_GObj* gobj;
    Fighter* fp;
    int gi;

    if (slot < 0 || slot >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    o->frame = s_frame;
    o->char_kind = s_state == ST_FIGHTER && s_cfg[slot].used ? s_cfg[slot].ckind : -1;
    o->floor_line = -1;
    o->arena_used = mtbo_arena_used();
    o->flags = s_flags;
    gobj = s_state == ST_FIGHTER && s_cfg[slot].used
               ? (sub == MTB_SUB_MAIN ? Player_GetEntity(slot) : (HSD_GObj*) mtbn_partner(slot))
               : NULL;
    if (gobj == NULL) {
        o->exists = 0;
        return sub == MTB_SUB_MAIN ? MTB_OK : s_state != ST_FIGHTER ? MTB_E_STATE : MTB_E_NO_FIGHTER;
    }
    fp = GET_FIGHTER(gobj);
    o->exists = 1;
    o->fighter_kind = (int32_t) fp->kind;
    o->action_state = (int32_t) fp->motion_id;
    o->action_frame = fp->cur_anim_frame;
    o->facing = fp->facing_dir;
    o->pos_x = fp->cur_pos.x;
    o->pos_y = fp->cur_pos.y;
    o->self_vel_x = fp->self_vel.x;
    o->self_vel_y = fp->self_vel.y;
    o->kb_vel_x = fp->x8c_kb_vel.x;
    o->kb_vel_y = fp->x8c_kb_vel.y;
    o->ground_vel = fp->gr_vel;
    o->airborne = fp->ground_or_air == GA_Air ? 1 : 0;
    o->jumps_used = (int32_t) fp->x1968_jumpsUsed;
    o->max_jumps = (int32_t) fp->co_attrs.max_jumps;
    gi = fp->coll_data.floor.index;
    if (gi >= 0 && gi < s_installed_n && s_inst_ex) {
        o->floor_line = gi; /* v2.7: _ex lines are not re-sorted */
    } else if (gi >= 0 && gi < s_installed_n && s_g2c != NULL) {
        o->floor_line = s_g2c[gi];
    }
    o->percent = fp->dmg.x1830_percent;
    o->hitlag_frames = fp->dmg.x195c_hitlag_frames;
    o->shield_health = fp->shield_health;
    return MTB_OK;
}

int32_t mtbi_read(MtbFighterState* o)
{
    return mtbi_read_slot(0, o);
}

int32_t mtbi_read_items(MtbItemState* out, int32_t cap)
{
    HSD_GObj* g;
    int32_t n = 0;

    if (s_state == ST_NONE) {
        return 0;
    }
    for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
        const Item* ip = g->user_data;
        MtbItemState* o;
        HSD_GObj* owner;
        if (ip == NULL) {
            continue;
        }
        n++;
        if (out == NULL || n > cap) {
            continue;
        }
        o = &out[n - 1];
        memset(o, 0, sizeof *o);
        o->uid = (uint32_t) ip->x1C;
        o->kind = (int32_t) ip->kind;
        o->msid = (int32_t) ip->msid;
        o->anim_frame = ip->x5CC_currentAnimFrame;
        o->pos_x = ip->pos.x;
        o->pos_y = ip->pos.y;
        o->vel_x = ip->x40_vel.x;
        o->vel_y = ip->x40_vel.y;
        o->facing = ip->facing_dir;
        o->scale = ip->scl;
        o->life_timer = ip->xD44_lifeTimer;
        o->owner_slot = -1;
        o->owner_sub = -1;
        owner = ip->owner;
        /* Same rule as the port's Slippi writer (pc/slp.c capture_items): owner -> fighter ->
         * player slot. */
        if (owner != NULL && owner->classifier == HSD_GOBJ_CLASS_FIGHTER && owner->user_data != NULL) {
            int slot = GET_FIGHTER(owner)->player_idx;
            o->owner_slot = slot;
            o->owner_sub = Player_GetEntityAtIndex(slot, 1) == owner ? 1 : 0;
        }
        o->held = (ip->xDC8_word.flags.x13 && owner != NULL) ? 1 : 0;
        o->airborne = ip->ground_or_air == GA_Air ? 1 : 0;
    }
    return n;
}

int32_t mtbi_set_seed(uint32_t seed)
{
    if (s_state == ST_NONE) {
        return MTB_E_STATE; /* before the first boot the seed would end up in the snapshot */
    }
    *HSD_RandSeedPtr = seed;
    return MTB_OK;
}

int32_t mtbi_get_seed(int32_t which, uint32_t* out)
{
    if (s_state == ST_NONE) {
        return MTB_E_STATE;
    }
    if (which == MTB_SEED_NOW) {
        *out = *HSD_RandSeedPtr;
        return MTB_OK;
    }
    if (which < 0 || which >= MTB_MAX_SLOTS) {
        return MTB_E_SLOT;
    }
    *out = s_pre_seed[which];
    return MTB_OK;
}

/* TEST ONLY (mtb_debug_fault). Each case is a fault the guard must turn into an error code. */
int32_t mtbi_debug_fault(int32_t kind)
{
    switch (kind) {
    case 1:
        OSPanic(__FILE__, __LINE__, "mtb_debug_fault(1): deliberate OSPanic");
        return MTB_OK;
    case 2: {
        volatile int* volatile p = NULL;
        *p = 0x4D5442;
        return MTB_OK;
    }
    case 3:
        abort();
    case 4:
        for (;;) {
            (void) HSD_MemAlloc(1 << 20); /* panics (memory.c) when the arena runs out */
        }
    default:
        return MTB_E_ARG;
    }
}

/* ---- MTB v2.1: the pose channel (agent:renderer-3d; mtb.h "v2.1") ----
 * PURE since pose v1.1 (agent:pose-pure, MeleeTerraria docs/RENDERER_3D.md "Pose pura"): a read
 * writes NOTHING of the game and allocates nothing.
 * - Matrices: HSD_JObjSetupMatrix (jobj.c: HSD_JObjSetupMatrixSub + HSD_JObjMakeMatrix) is replayed
 *   into the private block s_pp: the same functions (HSD_MtxSRT / HSD_MtxSRTQuat, PSMTXConcat,
 *   MTXMultVec) on the same inputs in the same order, so the result is bit-identical. The game's
 *   JOBJ_MTX_DIRTY flags, jobj->mtx and jobj->scl stay as the simulation left them; the lazy
 *   HSD_VecAlloc of jobj->scl (jobj.c:146/157, the +64 B of Link's boomerang, kind 60) never runs.
 *   A joint the game left clean is copied (HSD_JObjSetupMatrix would return at once).
 * - Visibility: ftParts_800750C8 (and the model events of Kirby and Jigglypuff) is replayed on
 *   private copies of the DObj HIDDEN bits and of the FtPartsVis cleared[] flags.
 * - What the replay does not reproduce (IK joints, robj constraints, a foreign make_mtx, a dirty
 *   joint outside the tree) is refused with MTB_E_UNSUPPORTED instead of guessed.
 * s_pp lives in its own section (.mtbpz): outside the rollback sections (.mld/.mlb) and outside
 * the arena, so a test can write-protect every byte of the game during a read. */
#include <sysdolphin/baselib/aobj.h>
#include <sysdolphin/baselib/mtx.h>
#include <melee/ft/ftdata.h>
#include <melee/ft/kinds/ftKirby/ftkirby.h>
#include <melee/ft/kinds/ftPurin/ftpurin.h>
#include <melee/it/it_3F14.h>

void HSD_JObjMakeMatrix(HSD_JObj* jobj);
#include <sysdolphin/baselib/robj.h>

#define POSE_MAXJ 256 /* joints of one tree (the snapshot) */
#define POSE_MAXE 512 /* + joints outside it that the replay needs (robj targets and their parents) */
#define POSE_MAXVD 1024
#define POSE_MAXVC 32
#define POSE_MAXART 32

enum {
    PU_NONE = 0,
    PU_CAPACITY = 1,  /* more joints (tree + outside) than the private block holds */
    PU_MAKE_MTX = 2,  /* a JObj class whose make_mtx is not HSD_JObjMakeMatrix */
    PU_IK = 3,        /* JOBJ_JOINT1 / JOINT2 / EFFECTOR (resolveIKJoint*) */
    PU_ROBJ = 4,      /* an robj the replay does not reproduce: enabled expression, limit */
    PU_CYCLE = 5,     /* the parent chain loops */
    PU_VIS = 6,       /* an unknown model event, or more DObjs / vis flags than the private block */
};

typedef struct PosePrivate {
    HSD_JObj* j[POSE_MAXE];
    int32_t parent[POSE_MAXE];
    uint8_t gap[POSE_MAXJ];
    uint8_t st[POSE_MAXE]; /* 0 not set up, 1 in progress, 2 done */
    uint8_t has_scl[POSE_MAXE];
    Mtx mtx[POSE_MAXE];
    Vec3 scl[POSE_MAXE];
    int n;  /* joints of the tree: entries [0, n) */
    int ne; /* entries in use: [n, ne) are joints outside the tree */
    HSD_DObj* vd[POSE_MAXVD];
    uint8_t vd_hidden[POSE_MAXVD];
    int nvd;
    FtPartsVis* vc_vis[POSE_MAXVC];
    int32_t vc_idx[POSE_MAXVC];
    uint8_t vc_cleared[POSE_MAXVC];
    int nvc;
    int unsupported;
    int unsupported_joint;
} PosePrivate;
static PosePrivate s_pp __attribute__((section(".mtbpz")));

/* Pre-order of ftParts_SetupParts (ftparts.c): child first, no descent into JOBJ_INSTANCE. */
static int pose_collect(HSD_JObj* root)
{
    HSD_JObj* j = root;
    int n = 0;
    while (j != NULL) {
        if (n >= POSE_MAXJ) {
            return -1;
        }
        s_pp.j[n++] = j;
        if (!(j->flags & JOBJ_INSTANCE) && j->child != NULL) {
            j = j->child;
            continue;
        }
        while (j != NULL && j != root && j->next == NULL) {
            j = j->parent;
        }
        j = (j == NULL || j == root) ? NULL : j->next;
    }
    return n;
}

static int pose_index(HSD_JObj* j, int n)
{
    int i;
    for (i = 0; i < n; i++) {
        if (s_pp.j[i] == j) {
            return i;
        }
    }
    return -1;
}

static int pp_setup(int i);

/* The matrix and scale vector of j as HSD_JObjSetupMatrix(j) would leave them, from the private
 * block. A joint outside the tree (an robj target in the owner fighter, its parents...) gets an
 * entry of its own and is replayed the same way. */
static int pp_view(HSD_JObj* j, MtxPtr* m, const Vec3** scl)
{
    int k;
    *m = NULL;
    *scl = NULL;
    if (j == NULL) {
        return 0;
    }
    k = pose_index(j, s_pp.ne);
    if (k < 0) {
        if (s_pp.ne >= POSE_MAXE) {
            if (s_pp.unsupported == PU_NONE) {
                s_pp.unsupported = PU_CAPACITY;
            }
            return -1;
        }
        k = s_pp.ne++;
        s_pp.j[k] = j;
        s_pp.st[k] = 0;
    }
    if (pp_setup(k) < 0) {
        return -1;
    }
    *m = s_pp.mtx[k];
    *scl = s_pp.has_scl[k] ? &s_pp.scl[k] : NULL;
    return 0;
}

static int pp_fail(int i, int why)
{
    if (s_pp.unsupported == PU_NONE) {
        s_pp.unsupported = why;
        s_pp.unsupported_joint = i;
    }
    return -1;
}

/* ---- HSD_RObjUpdateAll(jobj->robj, jobj, JObjUpdateFunc) (robj.c), on the private matrix ----
 * JObjUpdateFunc's 0x32..0x35 write the columns of jobj->mtx: here, of s_pp.mtx[i]. Its 0x36..0x39
 * write jobj->translate/rotate/scale back from the matrix: nothing of this read uses them afterwards
 * (the dirty flag was cleared before and those cases do not set it), so they are skipped. */
static void pp_col(MtxPtr m, int c, const Vec3* v)
{
    m[0][c] = v->x;
    m[1][c] = v->y;
    m[2][c] = v->z;
}

/* HSD_RObjGetGlobalPosition: *p untouched when no target matches. */
static int pp_robj_pos(HSD_RObj* robj, int type, Vec3* p, int* count)
{
    Vec3 v = { 0, 0, 0 };
    HSD_RObj* rp;
    int n = 0;
    for (rp = robj; rp != NULL; rp = rp->next) {
        if ((rp->flags & ROBJ_TYPE_MASK) == REFTYPE_JOBJ && (rp->flags & 0x80000000) &&
            (unsigned) type == (rp->flags & 0x0FFFFFFF)) {
            MtxPtr tm;
            const Vec3* ts;
            if (rp->u.jobj == NULL || pp_view(rp->u.jobj, &tm, &ts) < 0) {
                return -1;
            }
            n += 1;
            v.x += tm[0][3];
            v.y += tm[1][3];
            v.z += tm[2][3];
        }
    }
    if (n != 0) {
        f32 f = (f32) 1.0 / (f32) n;
        p->x = f * v.x;
        p->y = f * v.y;
        p->z = f * v.z;
    }
    *count = n;
    return 0;
}

/* resolveCnsDirUp + set_dirup_matrix */
static int pp_robj_dirup(int i, HSD_RObj* robj)
{
    Vec3 this_scale = { 1.0f, 1.0f, 1.0f };
    Vec3 up = { 0.0f, 1.0f, 0.0f };
    Vec3 this_pos, dir, z_vec, v;
    MtxPtr m = s_pp.mtx[i];
    f32 k, kz, kdir;
    int n;
    if (pp_robj_pos(robj, 2, &this_pos, &n) < 0) {
        return -1;
    }
    if (n == 0) {
        return 0;
    }
    dir.x = m[0][3];
    dir.y = m[1][3];
    dir.z = m[2][3];
    PSVECSubtract(&this_pos, &dir, &this_pos);
    if (pp_robj_pos(robj, 3, &up, &n) < 0) {
        return -1;
    }
    if (n != 0) {
        PSVECSubtract(&up, &dir, &up);
    } else {
        k = 1.0f - PSVECDotProduct(&this_pos, &up);
        if (fabsf_bitwise(k) < 1.00000001335e-10f) {
            up.x = 0.0f;
            up.y = 0.0f;
            up.z = 1.0;
        }
    }
    if (s_pp.has_scl[i]) {
        this_scale = s_pp.scl[i];
    }
    PSVECCrossProduct(&this_pos, &up, &z_vec);
    kdir = sqrtf(1.0F / (1.00000001335e-10f + PSVECDotProduct(&this_pos, &this_pos)));
    PSVECScale(&this_pos, &this_pos, kdir);
    kz = sqrtf(1.0F / (1.00000001335e-10f + PSVECDotProduct(&z_vec, &z_vec)));
    PSVECScale(&z_vec, &z_vec, kz);
    PSVECCrossProduct(&z_vec, &this_pos, &up);
    v.x = this_pos.x * this_scale.x;
    v.y = this_pos.y * this_scale.x;
    v.z = this_pos.z * this_scale.x;
    pp_col(m, 0, &v);
    v.x = up.x * this_scale.y;
    v.y = up.y * this_scale.y;
    v.z = up.z * this_scale.y;
    pp_col(m, 1, &v);
    v.x = z_vec.x * this_scale.z;
    v.y = z_vec.y * this_scale.z;
    v.z = z_vec.z * this_scale.z;
    pp_col(m, 2, &v);
    return 0;
}

/* resolveCnsOrientation (robj.c): the target's orientation with this joint's column lengths. */
static int pp_robj_orient(int i, HSD_RObj* robj)
{
    Mtx mtx0, mtx1;
    MtxPtr m = s_pp.mtx[i], tm, tpm, am, apm;
    const Vec3* ts;
    float sval;
    Vec3 v;
    HSD_JObj* t;
    HSD_JObj* a;
    int c;
    robj = HSD_RObjGetByType(robj, REFTYPE_JOBJ, 4);
    if (robj == NULL) {
        return 0;
    }
    t = robj->u.jobj;
    if (!(HSD_JObjGetFlags(t) & 8) || t->parent == NULL) {
        if (pp_view(t, &tm, &ts) < 0) {
            return -1;
        }
        PSMTXCopy(tm, mtx0);
        for (c = 0; c < 3; c++) {
            HSD_MtxColVec(mtx0, c, &v);
            sval = VECMag(&v);
            if (sval > 1e-10F) {
                sval = 1.0F / sval;
            }
            sval *= HSD_MtxColMag(m, c);
            v.x *= sval;
            v.y *= sval;
            v.z *= sval;
            pp_col(m, c, &v);
        }
    } else {
        if (pp_view(t->parent, &tpm, &ts) < 0 || pp_view(t, &tm, &ts) < 0) {
            return -1;
        }
        HSD_MtxInverseConcat(tpm, tm, mtx1);
        for (c = 0; c < 3; c++) {
            v.x = mtx1[0][c];
            v.y = mtx1[1][c];
            v.z = mtx1[2][c];
            sval = VECMag(&v);
            if (sval > 1e-10F) {
                sval = 1.0F / sval;
            }
            sval *= HSD_MtxColMag(m, c);
            v.x *= sval;
            v.y *= sval;
            v.z *= sval;
            mtx1[0][c] = v.x;
            mtx1[1][c] = v.y;
            mtx1[2][c] = v.z;
        }
        for (a = t->parent; a != NULL; a = a->parent) {
            if (a->parent != NULL) {
                if (pp_view(a->parent, &apm, &ts) < 0 || pp_view(a, &am, &ts) < 0) {
                    return -1;
                }
                HSD_MtxInverseConcat(apm, am, mtx0);
            } else {
                if (pp_view(a, &am, &ts) < 0) {
                    return -1;
                }
                PSMTXCopy(am, mtx0);
            }
            for (c = 0; c < 3; c++) {
                v.x = mtx0[0][c];
                v.y = mtx0[1][c];
                v.z = mtx0[2][c];
                sval = VECMag(&v);
                if (sval > 1e-10F) {
                    sval = 1.0F / sval;
                }
                v.x *= sval;
                v.y *= sval;
                v.z *= sval;
                mtx0[0][c] = v.x;
                mtx0[1][c] = v.y;
                mtx0[2][c] = v.z;
            }
            PSMTXConcat(mtx0, mtx1, mtx1);
        }
        for (c = 0; c < 3; c++) {
            v.x = mtx1[0][c];
            v.y = mtx1[1][c];
            v.z = mtx1[2][c];
            pp_col(m, c, &v);
        }
    }
    return 0;
}

static int pp_robj(int i)
{
    HSD_RObj* robj = s_pp.j[i]->robj;
    HSD_RObj* rp;
    Vec3 vec;
    int n;
    for (rp = robj; rp != NULL; rp = rp->next) {
        /* resolveLimits acts on any REFTYPE_LIMIT; expEvaluate on enabled expressions (and it
         * allocates its argument buffer and caches nb_args): neither is replayed. */
        if ((rp->flags & ROBJ_TYPE_MASK) == REFTYPE_LIMIT || (RObjHasFlags(rp) && RObjHasFlags2(rp))) {
            return -1;
        }
    }
    if (pp_robj_pos(robj, 1, &vec, &n) < 0) {
        return -1;
    }
    if (n != 0) {
        pp_col(s_pp.mtx[i], 3, &vec); /* 0x35; then 0x38 (translate) skipped */
    }
    if (pp_robj_dirup(i, robj) < 0 || pp_robj_orient(i, robj) < 0) {
        return -1;
    }
    return 0;
}

/* HSD_JObjSetupMatrix(s_pp.j[i]) into s_pp.mtx[i] / s_pp.scl[i]. Line by line jobj.c. */
static int pp_setup(int i)
{
    HSD_JObj* j = s_pp.j[i];
    HSD_JObj* parent = j->parent;
    MtxPtr m = s_pp.mtx[i];
    MtxPtr pm;
    const Vec3* ps;

    if (s_pp.st[i] == 2) {
        return 0;
    }
    if (s_pp.st[i] == 1) {
        return pp_fail(i, PU_CYCLE);
    }
    if (!HSD_JObjMtxIsDirty(j)) {
        /* HSD_JObjSetupMatrix returns at once: the game's matrix (and scl) are current. */
        memcpy(m, j->mtx, sizeof(Mtx));
        s_pp.has_scl[i] = j->scl != NULL;
        if (j->scl != NULL) {
            s_pp.scl[i] = *j->scl;
        }
        s_pp.st[i] = 2;
        return 0;
    }
    s_pp.st[i] = 1;
    /* HSD_JObjSetupMatrixSub: make_mtx ... */
    if (HSD_JOBJ_METHOD(j)->make_mtx != HSD_JObjMakeMatrix) {
        return pp_fail(i, PU_MAKE_MTX);
    }
    /* HSD_JObjMakeMatrix: HSD_JObjSetupMatrix(jobj->parent) first. */
    if (pp_view(parent, &pm, &ps) < 0) {
        return pp_fail(i, s_pp.unsupported);
    }
    if (j->flags & 8) {
        if (parent != NULL && ps != NULL) {
            s_pp.has_scl[i] = 1;
            s_pp.scl[i] = *ps; /* *jobj->scl = *jobj->parent->scl (HSD_VecAlloc skipped) */
        } else {
            s_pp.has_scl[i] = 0; /* HSD_VecFree(jobj->scl) skipped */
        }
    } else {
        s_pp.has_scl[i] = 1;
        if (parent != NULL && ps != NULL) {
            s_pp.scl[i].x = j->scale.x * ps->x;
            s_pp.scl[i].y = j->scale.y * ps->y;
            s_pp.scl[i].z = j->scale.z * ps->z;
        } else {
            s_pp.scl[i] = j->scale;
        }
    }
    /* has_scl(jobj->parent) is "parent != NULL && parent->scl != NULL": ps is exactly that. */
    if (j->flags & 0x20000) {
        HSD_MtxSRTQuat(m, &j->scale, &j->rotate, &j->translate, (Vec3*) ps);
    } else {
        HSD_MtxSRT(m, &j->scale, (Vec3*) &j->rotate, &j->translate, (Vec3*) ps);
    }
    if (parent != NULL) {
        PSMTXConcat(pm, m, m);
    }
    if (j->aobj != NULL && j->aobj->hsd_obj != NULL) {
        Vec3 vec;
        MtxPtr am;
        const Vec3* as;
        if (pp_view((HSD_JObj*) j->aobj->hsd_obj, &am, &as) < 0) {
            return pp_fail(i, s_pp.unsupported);
        }
        MTXMultVec(am, &j->translate, &vec);
        m[0][3] = vec.x;
        m[1][3] = vec.y;
        m[2][3] = vec.z;
    }
    /* ... then, since a dirty joint never has JOBJ_USER_DEF_MTX (HSD_JObjMtxIsDirty), the switch. */
    if (j->flags & JOBJ_JOINT) {
        return pp_fail(i, PU_IK);
    }
    if (j->robj != NULL && pp_robj(i) < 0) {
        return pp_fail(i, PU_ROBJ);
    }
    s_pp.st[i] = 2;
    return 0;
}

/* ---- draw-time visibility on private copies ---- */
static int pp_vd_find(HSD_DObj* d)
{
    int k;
    for (k = 0; k < s_pp.nvd; k++) {
        if (s_pp.vd[k] == d) {
            return k;
        }
    }
    return -1;
}

static void pp_dobj_hide(HSD_DObj* d, int hide) /* HSD_DObjSetFlags / ClearFlags(d, 1) */
{
    int k;
    if (d == NULL) {
        return;
    }
    k = pp_vd_find(d);
    if (k < 0) {
        if (s_pp.nvd >= POSE_MAXVD) {
            pp_fail(-1, PU_VIS);
            return;
        }
        k = s_pp.nvd++;
        s_pp.vd[k] = d;
    }
    s_pp.vd_hidden[k] = (uint8_t) (hide != 0);
}

static int pp_dobj_hidden(HSD_DObj* d)
{
    int k = pp_vd_find(d);
    return k >= 0 ? s_pp.vd_hidden[k] : (d->flags & DOBJ_HIDDEN) != 0;
}

static uint8_t* pp_cleared(FtPartsVis* vis, int idx)
{
    int k;
    for (k = 0; k < s_pp.nvc; k++) {
        if (s_pp.vc_vis[k] == vis && s_pp.vc_idx[k] == idx) {
            return &s_pp.vc_cleared[k];
        }
    }
    if (s_pp.nvc >= POSE_MAXVC) {
        pp_fail(-1, PU_VIS);
        return NULL;
    }
    k = s_pp.nvc++;
    s_pp.vc_vis[k] = vis;
    s_pp.vc_idx[k] = idx;
    s_pp.vc_cleared[k] = vis->cleared[idx];
    return &s_pp.vc_cleared[k];
}

/* ftParts_80074B6C */
static void pp_vis_b6c(Fighter* fp, FtPartsVis* vis, int idx, DObjList* dobj_list)
{
    FtPartsVisLookup* lookup = vis->xC[idx];
    uint8_t* cl = pp_cleared(vis, idx);
    if (cl != NULL && lookup != NULL && !*cl) {
        int i;
        for (i = 0; i < vis->model_num; i++) {
            int r25 = (int) fp->x5F4_arr[i].idx;
            int j;
            for (j = 0; j < lookup[i].x0; j++) {
                TempS* r27 = &DP(TempS, lookup[i].x4)[j];
                u8* r0 = DP(u8, r27->x4);
                int k;
                for (k = 0; k < r27->x0; k++) {
                    pp_dobj_hide(dobj_list->data[r0[k]], j != r25);
                }
            }
            *cl = 1;
        }
    }
}

/* ftParts_80074CA0 (show all) and ftParts_80074D7C (hide all) */
static void pp_vis_all(FtPartsVis* vis, int idx, DObjList* dobj_list, int hide)
{
    FtPartsVisLookup* lookup = vis->xC[idx];
    uint8_t* cl = pp_cleared(vis, idx);
    if (cl != NULL && lookup != NULL && (hide ? *cl != 0 : *cl == 0)) {
        int i;
        for (i = 0; i < vis->model_num; i++) {
            int j;
            for (j = 0; j < lookup[i].x0; j++) {
                TempS* r26 = &DP(TempS, lookup[i].x4)[j];
                u8* r29 = DP(u8, r26->x4);
                int k;
                for (k = 0; k < r26->x0; k++) {
                    pp_dobj_hide(dobj_list->data[r29[k]], hide);
                }
            }
        }
        *cl = (uint8_t) !hide;
    }
}
#define pp_vis_ca0(v, i, l) pp_vis_all((v), (i), (l), 0)
#define pp_vis_d7c(v, i, l) pp_vis_all((v), (i), (l), 1)

/* ftKb_UnkIntBoolFunc0 (ftkirby.c) */
static void pp_event_kirby(Fighter* fp, int arg1, bool arg2)
{
    if (fp->u.kb.hat.x14.data != NULL) {
        if (arg2) {
            if (fp->u.kb.hat.jobj != NULL) {
                pp_vis_ca0(&fp->u.kb.hat.x24, arg1, &fp->u.kb.hat.x14);
                return;
            }
            {
                s8 idx = fp->x5F4_arr[0].idx;
                if (idx >= 2 && idx <= 6) {
                    pp_vis_d7c(&fp->u.kb.hat.x24, arg1, &fp->u.kb.hat.x14);
                    return;
                }
            }
            if (arg1 == 2) {
                if (*fp->u.kb.hat.x1C.data != NULL) {
                    pp_vis_d7c(&fp->x5AC, arg1, &fp->x203C);
                    pp_vis_ca0(&fp->u.kb.hat.x24, arg1, &fp->u.kb.hat.x1C);
                }
            } else {
                pp_vis_d7c(&fp->x5AC, arg1, &fp->dobj_list);
                pp_vis_ca0(&fp->u.kb.hat.x24, arg1, &fp->u.kb.hat.x14);
            }
        } else {
            if (fp->u.kb.hat.jobj == NULL && arg1 == 2) {
                pp_vis_d7c(&fp->u.kb.hat.x24, arg1, &fp->u.kb.hat.x1C);
                return;
            }
            pp_vis_d7c(&fp->u.kb.hat.x24, arg1, &fp->u.kb.hat.x14);
        }
    }
}

/* ftPr_Init_UnkIntBoolFunc0 (ftpurin.c) */
static void pp_event_purin(Fighter* fp, int arg1, bool arg2)
{
    if (fp->u.pr.x223C) {
        if (arg2) {
            pp_vis_ca0(&fp->u.pr.x2248, arg1, &fp->u.pr.x2240);
        } else {
            pp_vis_d7c(&fp->u.pr.x2248, arg1, &fp->u.pr.x2240);
        }
    }
}

static void pp_event(Fighter* fp, int arg1, bool arg2)
{
    Fighter_ModelEvent ev = ftData_UnkIntBoolFunc0.model_events[fp->kind];
    if (ev == NULL) {
        return;
    }
    if (ev == ftKb_UnkIntBoolFunc0) {
        pp_event_kirby(fp, arg1, arg2);
    } else if (ev == ftPr_Init_UnkIntBoolFunc0) {
        pp_event_purin(fp, arg1, arg2);
    } else {
        pp_fail(-1, PU_VIS);
    }
}

/* ftParts_800750C8 */
static void pp_vis_750c8(Fighter* fp, int arg1, bool arg2)
{
    if (arg1 == 2) {
        if (arg2) {
            pp_vis_b6c(fp, &fp->x5AC, 2, &fp->x203C);
        } else {
            pp_vis_d7c(&fp->x5AC, 2, &fp->x203C);
        }
        pp_event(fp, 2, arg2);
        if (arg2) {
            pp_vis_b6c(fp, &fp->x5AC, 3, &fp->dobj_list);
        } else {
            pp_vis_d7c(&fp->x5AC, 3, &fp->dobj_list);
        }
        pp_event(fp, 3, arg2);
    } else {
        if (arg2) {
            pp_vis_b6c(fp, &fp->x5AC, arg1, &fp->dobj_list);
        } else {
            pp_vis_d7c(&fp->x5AC, arg1, &fp->dobj_list);
        }
        pp_event(fp, arg1, arg2);
    }
}

/* ---- which article an item is (pure reads; the scan never leaves readable memory) ---- */
static int pp_article_in(Fighter* fp, Article* art, MtbPoseHeaderExt* x)
{
    DiscU32* list;
    int k;
    if (fp == NULL || fp->ft_data == NULL) {
        return 0;
    }
    list = DP(DiscU32, fp->ft_data->x48_items);
    for (k = 0; list != NULL && k < POSE_MAXART; k++) {
        if (!mtbg_readable(&list[k], sizeof list[k])) {
            break;
        }
        if (DP(Article, list[k].v) == art) {
            x->art_source = MTB_ART_FIGHTER;
            x->art_index = k;
            x->art_owner_kind = (int32_t) fp->kind;
            return 1;
        }
    }
    return 0;
}

static void pp_article(const Item* ip, MtbPoseHeaderExt* x)
{
    Article* art = ip->xC4_article_data;
    int s, e;
    x->art_source = MTB_ART_NONE;
    x->art_index = -1;
    x->art_owner_kind = -1;
    if (art == NULL) {
        return;
    }
    if (ip->kind < It_Kind_Kuriboh) {
        x->art_source = MTB_ART_ITCO; /* it_804D6D24[kind]: the common items of ItCo.dat */
        x->art_index = (int32_t) ip->kind;
        x->pose_flags |= MTB_PX_ARTICLE;
        return;
    }
    if (ip->kind >= It_PKind_Start) {
        if (ip->kind < It_Kind_Old_Kuri) {
            x->art_source = MTB_ART_POKEMON;
            x->art_index = (int32_t) (ip->kind - It_PKind_Start);
        } else {
            x->art_source = MTB_ART_STAGE;
            x->art_index = (int32_t) (ip->kind - It_Kind_Old_Kuri);
        }
        x->pose_flags |= MTB_PX_ARTICLE;
        return;
    }
    /* A character item: its article is ft_data->x48_items[k] of the fighter whose OnLoad
     * registered it (it_8026B3F8). The owner first, then every fighter in the match. */
    if (ip->owner != NULL) {
        for (s = 0; s < MTB_MAX_SLOTS; s++) {
            for (e = 0; e < 2; e++) {
                HSD_GObj* g = s_cfg[s].used ? Player_GetEntityAtIndex(s, e) : NULL;
                if (g != NULL && g == ip->owner && pp_article_in(GET_FIGHTER(g), art, x)) {
                    x->pose_flags |= MTB_PX_ARTICLE;
                    return;
                }
            }
        }
    }
    for (s = 0; s < MTB_MAX_SLOTS; s++) {
        for (e = 0; e < 2; e++) {
            HSD_GObj* g = s_cfg[s].used ? Player_GetEntityAtIndex(s, e) : NULL;
            if (g != NULL && pp_article_in(GET_FIGHTER(g), art, x)) {
                x->pose_flags |= MTB_PX_ARTICLE;
                return;
            }
        }
    }
}

/* v2.10 (agent:w1-effects): effect models are a third pose source (mtb_fx.c, included at the end). */
static HSD_GObj* mtbfx_effect_gobj(uint32_t uid);
static void mtbfx_effect_article(HSD_GObj* g, MtbPoseHeaderExt* x);

static int32_t mtbgl_resolve(int32_t src, int32_t id, HSD_JObj** root, MtbPoseHeader* h, MtbPoseHeaderExt* x); /* v2.19 */
static void mtbgl_ext2(MtbPoseHeaderExt2* x2);

static int32_t pp_read_pose(int32_t src, int32_t id, uint32_t what, void* buf, int32_t cap)
{
    HSD_GObj* gobj = NULL;
    Fighter* fp = NULL;
    const Item* item = NULL;
    HSD_JObj* root;
    MtbPoseHeader h;
    MtbPoseHeaderExt x;
    MtbPoseJoint* pj;
    MtbPoseDObj* pd;
    unsigned char* out = (unsigned char*) buf;
    uint32_t parts_num = 0, p;
    int n, i, nd = 0, di = 0, nmj = 0, nmd = 0;
    int32_t total;
    int32_t hsz = (int32_t) (sizeof h + sizeof x);
    HSD_JObj* gl_root = NULL; /* v2.19: the accessory / link tree (mtb_grapple.c) */

    if (what > MTB_POSE_INVBIND ||
        (src != MTB_POSE_SRC_FIGHTER && src != MTB_POSE_SRC_ITEM && src != MTB_POSE_SRC_SUB && src != MTB_POSE_SRC_EFFECT &&
         src != MTB_POSE_SRC_ACCESSORY && src != MTB_POSE_SRC_LINK)) { /* integration: every pose source of the pieces */
        return MTB_E_ARG;
    }
    if (src == MTB_POSE_SRC_ACCESSORY || src == MTB_POSE_SRC_LINK) {
        hsz += (int32_t) sizeof(MtbPoseHeaderExt2); /* v2.19: header v1.2 (96 B) */
    }
    if (s_state != ST_FIGHTER) {
        return MTB_E_STATE;
    }
    memset(&h, 0, sizeof h);
    memset(&x, 0, sizeof x);
    s_pp.nvd = 0;
    s_pp.nvc = 0;
    s_pp.unsupported = PU_NONE;
    s_pp.unsupported_joint = -1;
    x.pose_flags = MTB_PX_PURE;
    x.art_source = MTB_ART_NONE;
    x.art_index = -1;
    x.art_owner_kind = -1;
    if (src == MTB_POSE_SRC_FIGHTER || src == MTB_POSE_SRC_SUB) { /* v2.8: SUB = the slot's partner (mtb_nana.c) */
        if (id < 0 || id >= MTB_MAX_SLOTS) {
            return MTB_E_SLOT;
        }
        gobj = !s_cfg[id].used ? NULL : src == MTB_POSE_SRC_SUB ? (HSD_GObj*) mtbn_partner(id) : Player_GetEntity(id);
        if (gobj == NULL) {
            return MTB_E_NO_FIGHTER;
        }
        fp = GET_FIGHTER(gobj);
        h.kind = (int32_t) fp->kind;
        parts_num = DP(FighterPartsTable, ftPartsTable[fp->kind].v)->parts_num;
        if (parts_num > POSE_MAXJ) {
            return MTB_E_INTERNAL;
        }
        if (fp->invisible) {
            h.draw_flags |= MTB_PH_INVISIBLE;
        }
        if (fp->x221E_b5) {
            h.draw_flags |= MTB_PH_HIDDEN_B;
        }
        if (fp->x2226_b5) {
            h.draw_flags |= MTB_PH_HIDDEN_C;
        }
        if (fp->x20A0_accessory != NULL) {
            h.draw_flags |= MTB_PH_ACCESSORY;
        }
        if (!fp->x21FC_flag.b7) {
            h.draw_flags |= MTB_PH_NO_DRAW;
        }
        if (!(h.draw_flags & 7u) && fp->x21FC_flag.b7) {
            h.draw_flags |= MTB_PH_DRAWN;
        }
        if (fp->x21FC_flag.b7 && !fp->invisible && !fp->x221E_b5 &&
            (fp->is_metal || fp->x2226_b5 || fp->x2227_b3)) {
            h.draw_flags |= MTB_PH_METAL;
        }
    } else if (src == MTB_POSE_SRC_ACCESSORY || src == MTB_POSE_SRC_LINK) { /* v2.19 (mtb_grapple.c) */
        int32_t gr = mtbgl_resolve(src, id, &gl_root, &h, &x);
        if (gr < 0) {
            return gr;
        }
    } else if (src == MTB_POSE_SRC_EFFECT) { /* v2.10 */
        gobj = mtbfx_effect_gobj((uint32_t) id);
        if (gobj == NULL) {
            return MTB_E_ARG;
        }
        h.kind = -1;
    } else {
        HSD_GObj* g;
        for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM]; g != NULL; g = g->next) {
            const Item* ip = g->user_data;
            if (ip != NULL && (uint32_t) ip->x1C == (uint32_t) id) {
                gobj = g;
                item = ip;
                h.kind = (int32_t) ip->kind;
                break;
            }
        }
        if (gobj == NULL) {
            return MTB_E_ARG;
        }
    }
    root = gl_root != NULL ? gl_root : (HSD_JObj*) gobj->hsd_obj;
    if (root == NULL) {
        return MTB_E_NO_FIGHTER;
    }
    n = pose_collect(root);
    if (n < 0) {
        return MTB_E_INTERNAL;
    }
    s_pp.n = n;
    s_pp.ne = n;
    for (i = 0; i < n; i++) {
        HSD_DObj* d;
        for (d = HSD_JObjGetDObj(s_pp.j[i]); d != NULL; d = d->next) {
            nd++;
        }
    }
    total = (int32_t) ((size_t) hsz + (size_t) n * sizeof(MtbPoseJoint) + (size_t) nd * sizeof(MtbPoseDObj));
    if (out == NULL || cap < total) {
        return total;
    }
    /* Everything is computed in s_pp first: on MTB_E_UNSUPPORTED nothing is written to buf. */
    for (i = 0; i < n; i++) {
        s_pp.st[i] = 0;
        s_pp.parent[i] = s_pp.j[i] == root ? -1 : pose_index(s_pp.j[i]->parent, i);
    }
    if (what == MTB_POSE_WORLD) {
        for (i = 0; i < n; i++) {
            if (pp_setup(i) < 0) {
                return MTB_E_UNSUPPORTED;
            }
        }
    }
    if (fp != NULL) {
        for (p = 0; p < parts_num; p++) {
            s_pp.gap[p] = ftParts_8007506C(fp->kind, (int) p) != 0 ? 1 : 0;
        }
        /* Draw-time visibility, replayed privately: ftDrawCommon_800805C8 calls exactly this
         * before HSD_JObjDispAll, every frame it draws the fighter (same condition). */
        if (fp->x21FC_flag.b7 && !fp->invisible && !fp->x221E_b5) {
            pp_vis_750c8(fp, 1, 0);
            pp_vis_750c8(fp, 4, 0);
            if (fp->is_metal || fp->x2226_b5 || fp->x2227_b3) {
                pp_vis_750c8(fp, 0, 0);
                pp_vis_750c8(fp, 2, 1);
            } else {
                pp_vis_750c8(fp, 2, 0);
                pp_vis_750c8(fp, 0, 1);
            }
        }
        if (s_pp.unsupported != PU_NONE) {
            return MTB_E_UNSUPPORTED;
        }
    } else if (gl_root != NULL) {
        /* v2.19: the article was set by mtbgl_resolve */
    } else if (item != NULL) {
        pp_article(item, &x);
    } else {
        mtbfx_effect_article(gobj, &x); /* v2.10 */
    }
    pj = (MtbPoseJoint*) (out + hsz);
    pd = (MtbPoseDObj*) (out + hsz + (size_t) n * sizeof *pj);
    for (i = 0; i < n; i++) {
        HSD_JObj* j = s_pp.j[i];
        HSD_DObj* d;
        int part = -1, model = -1, li = 0, gaps = 0;
        uint32_t fl = 0;
        if (fp != NULL) {
            for (p = 0; p < parts_num; p++) {
                if (fp->parts[p].joint == j) {
                    part = (int) p;
                    if (s_pp.gap[p]) {
                        fl |= MTB_PJ_INSERTED;
                    } else {
                        model = (int) p - gaps;
                    }
                    break;
                }
                gaps += s_pp.gap[p];
            }
            if (part < 0) {
                fl |= MTB_PJ_UNKNOWN;
            }
        } else {
            part = i;
            model = i;
            if (gl_root != NULL && (j->flags & JOBJ_INSTANCE)) {
                part = pose_index(j->child, n); /* v2.19: the entry this instance draws again (-1 outside) */
            }
        }
        if (j->flags & JOBJ_HIDDEN) {
            fl |= MTB_PJ_HIDDEN;
        }
        if (j->flags & JOBJ_INSTANCE) {
            fl |= MTB_PJ_INSTANCE;
        }
        if (j->envelopemtx == NULL) {
            fl |= MTB_PJ_NO_INVBIND;
        }
        if (what == MTB_POSE_WORLD) {
            memcpy(pj[i].m, s_pp.mtx[i], sizeof pj[i].m);
        } else if (j->envelopemtx != NULL) {
            memcpy(pj[i].m, j->envelopemtx, sizeof pj[i].m);
        } else {
            memset(pj[i].m, 0, sizeof pj[i].m);
        }
        pj[i].part = part;
        pj[i].model_index = model;
        pj[i].parent = s_pp.parent[i];
        pj[i].flags = fl;
        if (model >= 0) {
            nmj++;
        }
        for (d = HSD_JObjGetDObj(j); d != NULL; d = d->next, li++, di++) {
            uint32_t df = 0;
            if (pp_dobj_hidden(d)) {
                df |= MTB_PD_HIDDEN;
            }
            if (j->flags & JOBJ_HIDDEN) {
                df |= MTB_PD_JOINT_HIDDEN;
            }
            if (!(df & 3u)) {
                df |= MTB_PD_VISIBLE;
            }
            if (model < 0) {
                df |= MTB_PD_INSERTED;
            }
            if (fp != NULL) {
                uint32_t q;
                for (q = 0; q < fp->x203C.count; q++) {
                    if (fp->x203C.data[q] == d) {
                        df |= MTB_PD_METAL;
                        break;
                    }
                }
            }
            pd[di].joint = i;
            pd[di].model_index = (model >= 0 && !(df & MTB_PD_METAL)) ? nmd++ : -1;
            pd[di].local_index = li;
            pd[di].flags = df;
        }
    }
    h.magic = MTB_POSE_MAGIC;
    h.version = MTB_POSE_VERSION;
    h.header_size = (uint32_t) hsz;
    h.joint_size = (uint32_t) sizeof(MtbPoseJoint);
    h.dobj_size = (uint32_t) sizeof(MtbPoseDObj);
    h.source = src;
    h.id = id;
    h.frame = s_frame;
    h.n_joints = (uint32_t) n;
    h.n_dobjs = (uint32_t) nd;
    h.n_model_joints = (uint32_t) nmj;
    h.n_model_dobjs = (uint32_t) nmd;
    h.what = what;
    h.total_size = (uint32_t) total;
    memcpy(out, &h, sizeof h);
    memcpy(out + sizeof h, &x, sizeof x);
    if (gl_root != NULL) {
        MtbPoseHeaderExt2 x2;
        mtbgl_ext2(&x2);
        memcpy(out + sizeof h + sizeof x, &x2, sizeof x2);
    }
    return total;
}

int32_t mtbi_read_pose(int32_t src, int32_t id, uint32_t what, void* buf, int32_t cap)
{
    /* A defence, not the mechanism: the read above allocates nothing, so the arena counter must
     * not move. If it ever does, say so (the host's own guard is the second net). */
    uint32_t before = mtbo_arena_used();
    int32_t r = pp_read_pose(src, id, what, buf, cap);
    if (mtbo_arena_used() != before) {
        return MTB_E_MUTATED;
    }
    if (r == MTB_E_UNSUPPORTED) {
        mtbg_log("[mtb] pose: the pure replay does not cover feature %d at joint %d (src %d id %d)\n",
                       s_pp.unsupported, s_pp.unsupported_joint, (int) src, (int) id);
    }
    return r;
}

/* ---- v2.5 (agent:draw-effects-step, MeleeTerraria docs/POSE_DYNAMICS.md section 4): what the render writes ----
 * Melee renders every frame between the logic of frame N and that of N+1, and the render WRITES game state that the
 * logic of the next frames reads: HSD_JObjSetupMatrix of each joint it draws (jobj->mtx, JOBJ_MTX_DIRTY, the lazy
 * jobj->scl, the robj constraints) and the placement of Kirby's hat and Jigglypuff's accessory (ftData_UnkMtxFunc0).
 * The dynamics seed their links from jobj->mtx without a setup (ftdynamics.c ftCo_8009CB40_inline): a simulation
 * that never draws seeds them from stale matrices (POSE_DYNAMICS.md section 2.4).
 * mtbi_draw_effects replays, without GX, the matrix work of the fighter draws of one rendered frame, in the order
 * Melee renders them (cameras by render priority, then gxlink, pass and GObj order):
 *   1. the HUD magnifier camera (ifMagnify_802FBBDC, priority 0): ftDrawCommon_80080C28, passes 0..2, for every slot
 *      of s_offscreen_mask (mtbi_render_visibility's magnifier rule; nobody without the camera API);
 *   2. the main camera (fn_800301D0, priority 2), its shadow pass first (lbShadow_8000F38C): ftDrawCommon_80081200,
 *      each fighter's shadow objects (shadow.c HSD_ShadowStartRender: HSD_JObjDispAll with OPA | TEXEDGE), then
 *      ftDrawCommon_80081168;
 *   3. the fighters' gxlink 5 under that camera: Camera_800311EC (camera mode 1, then mode 0; passes 0 and 1) and
 *      Camera_80031328 (mode 0, pass 2) call ftDrawCommon_80080E18 -> ftDrawCommon_800805C8.
 * The walk is HSD_JObjDispAll -> HSD_JObjDisp -> HSD_JObjDispDObj -> HSD_JObjDispSub -> HSD_DObjDisp -> HSD_PObjDisp
 * (displayfunc.c, jobj.c, dobj.c, pobj.c) with only their matrix work kept: HSD_JObjSetupMatrix of each joint drawn,
 * of the joint of a skin PObj (SetupSharedVtxModelMtx) and of the envelopes of the first 10 entries of an envelope
 * PObj (SetupEnvelopeModelMtx). What those setups write persists, as after the render.
 * NOT persisted: the visibility. ftParts_800750C8 (DOBJ_HIDDEN, FtPartsVis.cleared[], Kirby's and Jigglypuff's model
 * events) runs on the private copies of the pose read (s_pp, pp_vis_750c8), replayed from the simulated state for each
 * fighter and each walk; a walk skips the DObjs hidden in that replay, as the draw does.
 * Not replayed (no matrix of the game depends on them): GX, lights and materials (ftCo_8009F5AC / 8009F7F8, the flags
 * x2223 / x2227 / x2228 that only ftmaterial.c reads), the particles of JOBJ_PTCL joints, the debug overlays at the top
 * of ftDrawCommon_800805C8 (x21FC_flag.b0..b6), the shadow CObjs, and ftDrawCommon_80080E18_inline2 (camera mode 1
 * with x2220_b7: the model placement of DeadUpFall, which in retail also writes cur_pos, and which Slippi's
 * FreezeDeadUpFallPhysics changes; see docs/POSE_DYNAMICS.md section 4).
 * Rollback: it reads simulated state only (the camera of v2.3 is simulated too) and writes the arena only (the lazy
 * jobj->scl is an HSD_VecAlloc, as in the render); a re-simulation repeats it because it is part of the step.
 * mtb_set_draw_effects switches it; the switch (s_dfx_on) lives in the rollback sections like every static here. */
#include <melee/ft/ftdrawcommon.h>
#include <melee/ft/ftparts.h>
#include <sysdolphin/baselib/displayfunc.h>
#include <sysdolphin/baselib/pobj.h>

#ifndef MTB_DRAW_EFFECTS_DEFAULT
#define MTB_DRAW_EFFECTS_DEFAULT 1
#endif
static int32_t s_dfx_on = MTB_DRAW_EFFECTS_DEFAULT;
static uint32_t s_dfx_odd; /* draws the replay met and does not follow (a foreign class method, a model event...) */
static f32 s_dfx_env_full; /* the weight from which an envelope counts as a single joint (see dfx_pobjs) */

enum {
    DFX_MAGNIFY = 0, /* phase 1 */
    DFX_SHADOW = 1,  /* phase 2 */
    DFX_MAIN = 2,    /* phase 3: DFX_MAIN + k, k = index in s_dfx_main_pass */
    DFX_PHASES = 7,
};
/* Camera_800311EC: mode 1 then mode 0, HSD_GObj_80390ED0(gobj, 3) = passes 0 and 1; Camera_80031328: mode 0, pass 2 */
static const uint8_t s_dfx_main_pass[5][2] = { { 1, 0 }, { 1, 1 }, { 0, 0 }, { 0, 1 }, { 0, 2 } };

static void dfx_odd(const char* what)
{
    if (s_dfx_odd++ == 0) {
        mtbg_log("[mtb] draw effects: %s is not replayed (first case)\n", what);
    }
}

static void dfx_vis(Fighter* fp, int arg1, int arg2)
{
    pp_vis_750c8(fp, arg1, arg2 != 0);
}

/* HSD_DObjDisp -> HSD_PObjDisp -> setup_mtx: the joints whose matrices a PObj loads. The fighters' PObjs are ftPObj
 * (ftparts.c): ftParts_PObjSetupMtx is pobj.c's PObjSetupMtx unless the fighter has a z scale (x34_scale.z != 1,
 * ft_jobj_scale.has_z_scale), and then its own copies, which load the same joints except that an envelope counts as a
 * single joint from weight 1.0 instead of 1.0 - FLT_EPSILON (s_dfx_env_full). FLT_EPSILON is the game's own
 * (Runtime/platform.h, as pobj.c sees it), not <float.h>'s. */
static void dfx_pobjs(HSD_DObj* d)
{
    HSD_PObj* p;
    for (p = d->pobj; p != NULL; p = p->next) {
        if (HSD_POBJ_METHOD(p)->disp != HSD_PObjDisp ||
            (HSD_POBJ_METHOD(p)->setup_mtx != hsdPObj.setup_mtx && HSD_POBJ_METHOD(p)->setup_mtx != ftParts_PObjSetupMtx)) {
            dfx_odd("a PObj class with its own disp or setup_mtx");
            continue;
        }
        if ((p->flags & (POBJ_CULLFRONT | POBJ_CULLBACK)) == (POBJ_CULLFRONT | POBJ_CULLBACK)) {
            continue; /* HSD_PObjDisp returns before setup_mtx */
        }
        switch (pobj_type(p)) {
        case POBJ_SKIN:
            if (p->u.jobj != NULL) { /* SetupSharedVtxModelMtx: the marks never skip it (nothing sets mark 1) */
                HSD_JObjSetupMatrix(p->u.jobj);
            }
            break;
        case POBJ_ENVELOPE: {
            HSD_SList* list;
            int idx;
            for (idx = 0, list = p->u.envelope_list; idx < 10 && list != NULL; idx++, list = list->next) {
                HSD_Envelope* e = list->data;
                if (e == NULL) {
                    break; /* HSD_ASSERT(1872) in the game */
                }
                if (e->weight >= s_dfx_env_full) {
                    HSD_JObjSetupMatrix(e->jobj);
                } else {
                    for (; e != NULL; e = e->next) {
                        HSD_JObjSetupMatrix(e->jobj);
                    }
                }
            }
            break;
        }
        default: /* POBJ_SHAPEANIM and a skin without joint: SetupRigidModelMtx, the current joint's matrix */
            break;
        }
    }
}

/* HSD_JObjDispSub (displayfunc.c), one transparency pass: the DObjs not hidden (in the private replay) of that pass. */
static void dfx_disp_sub(HSD_JObj* j, uint32_t trsp)
{
    HSD_DObj* d;
    uint32_t dt = trsp << DOBJ_TRSP_SHIFT;
    for (d = j->u.dobj; d != NULL; d = d->next) {
        if (pp_dobj_hidden(d) || !(d->flags & dt)) {
            continue;
        }
        if (HSD_DOBJ_METHOD(d)->disp != HSD_DObjDisp) {
            dfx_odd("a DObj class with its own disp");
            continue;
        }
        dfx_pobjs(d);
    }
}

/* HSD_JObjDisp -> HSD_JObjDispDObj (displayfunc.c). zsort_listing is never set, so TEXEDGE / XLU draw at once. */
static void dfx_disp(HSD_JObj* j, uint32_t mask)
{
    uint32_t xlu;
    if (!union_type_dobj(j)) {
        return; /* JOBJ_PTCL / JOBJ_SPLINE: the particle callback, no matrix work */
    }
    if (j->flags & JOBJ_HIDDEN) {
        return;
    }
    xlu = j->flags & (mask << JOBJ_TRSP_SHIFT);
    if (xlu == 0) {
        return;
    }
    HSD_JObjSetupMatrix(j);
    /* make_pmtx: hsdJObj's, or ftJObj's (ftParts_JObjMakePositionMtx: hsdJObj's plus the z-scale matrix, no setup) */
    if ((HSD_JOBJ_METHOD(j)->make_pmtx != HSD_JObjMakePositionMtx &&
         HSD_JOBJ_METHOD(j)->make_pmtx != ftParts_JObjMakePositionMtx) || HSD_JOBJ_METHOD(j)->disp != HSD_JObjDispSub) {
        dfx_odd("a JObj class with its own make_pmtx or disp");
        return;
    }
    if (xlu & JOBJ_OPA) {
        dfx_disp_sub(j, HSD_TRSP_OPA);
    }
    if (xlu & JOBJ_TEXEDGE) {
        dfx_disp_sub(j, HSD_TRSP_TEXEDGE);
    }
    if (xlu & JOBJ_XLU) {
        dfx_disp_sub(j, HSD_TRSP_XLU);
    }
}

/* HSD_JObjDispAll (jobj.c): flags << 0x12 = the joint's own OPA / XLU / TEXEDGE, flags << 0x1C = its subtree's. */
static void dfx_disp_all(HSD_JObj* j, uint32_t mask)
{
    HSD_JObj* c;
    if (j == NULL) {
        return;
    }
    if (j->flags & JOBJ_INSTANCE) {
        if (!(j->flags & JOBJ_HIDDEN)) {
            HSD_JObjSetupMatrix(j);
            HSD_JObjSetupMatrix(j->child);
            dfx_disp_all(j->child, mask);
        }
        return;
    }
    if (j->flags & (mask << 0x12)) {
        dfx_disp(j, mask);
    }
    if (j->flags & (mask << 0x1C)) {
        for (c = j->child; c != NULL; c = c->next) {
            dfx_disp_all(c, mask);
        }
    }
}

/* ftData_UnkMtxFunc0[kind] (ftKb_UnkMtxFunc0, ftPr_Init_UnkMtxFunc0): the accessory takes a bone's matrix as its own
 * (JOBJ_USER_DEF_MTX), its subtree is marked dirty, then drawn. All of that persists in the game. */
static void dfx_mtx_func(Fighter* fp, uint32_t mask, int walk)
{
    Fighter_UnkMtxEvent ev = ftData_UnkMtxFunc0[fp->kind];
    HSD_JObj* acc;
    HSD_JObj* bone;
    if (ev == NULL || !walk) {
        return;
    }
    if (ev == (Fighter_UnkMtxEvent) ftKb_UnkMtxFunc0) {
        acc = fp->u.kb.hat.jobj;
        bone = acc != NULL ? fp->parts[6].joint : NULL;
    } else if (ev == (Fighter_UnkMtxEvent) ftPr_Init_UnkMtxFunc0) {
        acc = fp->u.pr.x223C;
        bone = acc != NULL ? fp->parts[FtPart_LLegJA].joint : NULL;
    } else {
        dfx_odd("an unknown ftData_UnkMtxFunc0");
        return;
    }
    if (acc == NULL || !fp->x2225_b2) {
        return;
    }
    HSD_JObjCopyMtx(acc, HSD_JObjGetMtxPtr(bone));
    acc->flags |= JOBJ_USER_DEF_MTX | JOBJ_MTX_INDEP_PARENT | JOBJ_MTX_INDEP_SRT;
    HSD_JObjSetMtxDirty(acc);
    dfx_disp_all(acc, mask);
}

/* ftDrawCommon_800805C8 without the debug overlays at its top */
static void dfx_draw_main(HSD_GObj* g, Fighter* fp, uint32_t mask, int arg2, int walk)
{
    if (!fp->x21FC_flag.b7) {
        return;
    }
    if (!fp->invisible && !fp->x221E_b5 && arg2) {
        dfx_vis(fp, 1, 0);
        dfx_vis(fp, 4, 0);
        if (fp->is_metal || fp->x2226_b5 || fp->x2227_b3) {
            dfx_vis(fp, 0, 0);
            dfx_vis(fp, 2, 1);
        } else {
            dfx_vis(fp, 2, 0);
            dfx_vis(fp, 0, 1);
        }
        if (walk) {
            dfx_disp_all((HSD_JObj*) g->hsd_obj, mask);
        }
        dfx_mtx_func(fp, mask, walk);
    }
    if (walk && fp->x20A0_accessory != NULL) {
        dfx_disp_all(fp->x20A0_accessory, mask);
    }
}

/* ftDrawCommon_80080E18_inline0 / inline1 (camera mode 1, Mr. Game & Watch's xC[4]) */
static void dfx_draw_gw(HSD_GObj* g, Fighter* fp, uint32_t mask, int walk)
{
    if (fp->x21FC_flag.b7 && !fp->invisible && !fp->x221E_b5 && !fp->x2226_b5) {
        dfx_vis(fp, 0, 0);
        dfx_vis(fp, 1, 0);
        dfx_vis(fp, 2, 0);
        dfx_vis(fp, 4, 1);
        if (walk) {
            dfx_disp_all((HSD_JObj*) g->hsd_obj, mask);
        }
    }
}

/* ftDrawCommon_80080C28 (the magnifier's draw) */
static void dfx_draw_magnify(HSD_GObj* g, Fighter* fp, uint32_t mask, int walk)
{
    if (!fp->x21FC_flag.b7) {
        return;
    }
    if (!fp->invisible && !fp->x221E_b5 && !fp->x2226_b5) {
        if (fp->x5AC.xC[1] != NULL) {
            dfx_vis(fp, 0, 0);
            dfx_vis(fp, 2, 0);
            dfx_vis(fp, 4, 0);
            dfx_vis(fp, 1, 1);
        }
        if (walk) {
            dfx_disp_all((HSD_JObj*) g->hsd_obj, mask);
        }
        dfx_mtx_func(fp, mask, walk);
    }
    if (walk && fp->x20A0_accessory != NULL) {
        dfx_disp_all(fp->x20A0_accessory, mask);
    }
}

/* lbShadow_8000F38C's loop for one fighter: the objects it gives the shadow, drawn by HSD_ShadowStartRender in list
 * order (HSD_SListAllocAndPrepend: the accessory, added last, comes first). */
static void dfx_draw_shadow(HSD_GObj* g, Fighter* fp)
{
    HSD_JObj* body = NULL;
    HSD_JObj* acc = NULL;
    if (fp->x20A4.shadow == NULL) {
        return;
    }
    if (fp->x21FC_flag.b7) {
        if (!fp->invisible && !fp->x221E_b5 && fp->x5AC.xC[1] != NULL) {
            body = (HSD_JObj*) g->hsd_obj;
        }
        acc = fp->x20A0_accessory;
    }
    if ((body == NULL && acc == NULL) || fp->x890_cameraBox == NULL) {
        return; /* x20A4.x0_b3: nothing to render, or no camera subject */
    }
    dfx_disp_all(acc, HSD_TRSP_OPA | HSD_TRSP_TEXEDGE);
    dfx_disp_all(body, HSD_TRSP_OPA | HSD_TRSP_TEXEDGE);
}

/* ftLib_UpdateScreenVisibility's answer (ftlib.c) with the main CObj current. Without the camera API the DLL renders
 * no camera (v2.2), and with an unusable camera (v2.4 s_cam_bad) the step projected nothing: every fighter counts
 * as drawn, like the function's own "no camera" branch. */
static int dfx_drawn(Fighter* fp)
{
    if (fp->is_sleeping) {
        return 0;
    }
    if (fp->x2229_b3 || fp->x2220_b7 || !s_have_cam || s_cam_bad || Camera_80030A50() == NULL) {
        return 1;
    }
    if (!fp->x221F_b0) { /* on screen: mtbi_render_visibility ran the same test (Camera_80030CD8) this step */
        return 1;
    }
    return fp->x890_cameraBox != NULL && mtbcam_projectable(fp) && /* v2.13: Camera_80030BBC projects it */
           Camera_80030CFC(fp->x890_cameraBox, 15.0F);
}

static int dfx_magnified(HSD_GObj* g)
{
    int i;
    for (i = 0; i < 6; i++) {
        if ((s_offscreen_mask >> i) & 1u && Player_GetEntity(i) == g) {
            return 1;
        }
    }
    return 0;
}

/* Everything the frame's draws do to one fighter, in order, from the simulated state; the walks run only in phase
 * `want` (the visibility calls before it are replayed so that the walk sees what the draw saw). */
static void dfx_fighter(HSD_GObj* g, int want)
{
    Fighter* fp = GET_FIGHTER(g);
    int k;
    if (fp == NULL || g->hsd_obj == NULL) {
        return;
    }
    s_pp.nvd = 0;
    s_pp.nvc = 0;
    s_pp.unsupported = PU_NONE;
    s_dfx_env_full = fp->x34_scale.z != 1.0F ? 1.0F : 1.0F - FLT_EPSILON;
    if (dfx_magnified(g)) {
        for (k = 0; k < 3; k++) {
            dfx_draw_magnify(g, fp, HSD_GObj_80390EB8(k), want == DFX_MAGNIFY);
        }
    }
    if (want == DFX_MAGNIFY) {
        goto done;
    }
    if (fp->x5AC.xC[1] != NULL) { /* ftDrawCommon_80081200 */
        dfx_vis(fp, 0, 0);
        dfx_vis(fp, 2, 0);
        dfx_vis(fp, 4, 0);
        dfx_vis(fp, 1, 1);
    }
    if (want == DFX_SHADOW) {
        dfx_draw_shadow(g, fp);
        goto done;
    }
    if (fp->x5AC.xC[1] != NULL) { /* ftDrawCommon_80081168 */
        dfx_vis(fp, 1, 0);
        dfx_vis(fp, 2, 0);
        dfx_vis(fp, 4, 0);
        dfx_vis(fp, 0, 1);
    }
    if (g->render_cb != ftDrawCommon_80080E18 || !dfx_drawn(fp)) {
        goto done;
    }
    for (k = 0; k <= want - DFX_MAIN; k++) {
        uint32_t mask = HSD_GObj_80390EB8(s_dfx_main_pass[k][1]);
        int walk = k == want - DFX_MAIN;
        if (s_dfx_main_pass[k][0] == 1) { /* ftDrawCommon_80080E18 case 1 (inline2 not replayed, see above) */
            if (fp->x5AC.xC[4] != NULL) {
                dfx_draw_gw(g, fp, mask, walk);
                dfx_draw_main(g, fp, mask, 1, walk);
                dfx_draw_gw(g, fp, mask, walk);
            }
        } else { /* case 0 */
            dfx_draw_main(g, fp, mask, fp->x5AC.xC[4] == NULL, walk);
        }
    }
done:
    if (s_pp.unsupported != PU_NONE) {
        dfx_odd("a visibility the private replay cannot follow");
    }
}

void mtbi_draw_effects(void)
{
    HSD_GObj* g;
    int want, i;
    if (!s_dfx_on || s_state != ST_FIGHTER) {
        return;
    }
    for (want = 0; want < DFX_PHASES; want++) {
        if (want == DFX_MAGNIFY) { /* ifMagnify_802FBBDC: slot by slot */
            for (i = 0; i < 6; i++) {
                g = Player_GetEntity(i);
                if (g != NULL && ((s_offscreen_mask >> i) & 1u)) {
                    dfx_fighter(g, want);
                }
            }
        } else if (want == DFX_SHADOW) { /* lbShadow_8000F38C: the fighters' plink */
            for (g = HSD_GObjPLinkHead[HSD_GOBJ_PLINK_FIGHTER]; g != NULL; g = g->next) {
                dfx_fighter(g, want);
            }
        } else { /* HSD_GObj_80390ED0: gxlink 5 (the fighters, fighter.c GObj_SetupGXLink(gobj, ..., 5, 0)) */
            for (g = HSD_GObjGXLinkHead[5]; g != NULL; g = g->next_gx) {
                if (g->render_cb == ftDrawCommon_80080E18) {
                    dfx_fighter(g, want);
                }
            }
        }
    }
}

int32_t mtbi_set_draw_effects(int32_t mode)
{
    int32_t prev = s_dfx_on;
    if (s_state == ST_NONE) {
        return MTB_E_STATE;
    }
    if (mode == 0 || mode == 1) {
        s_dfx_on = mode;
    } else if (mode != -1) {
        return MTB_E_ARG;
    }
    return prev;
}

/* ==== the KO explosion's own world (v2.49 batch, agent:native-v249, row 115) ==== before mtb_fx.c, which reads its particles */
#include "mtb_korng.c"

/* ==== effects (v2.10, agent:w1-effects) ==== */
#include "mtb_fx.c"

/* ==== damage modes (v2.11, agent:w1-modes) ==== */
#include "mtb_modes.c"
#include "mtb_heal.c"

/* v2.13 (agent:melee-camera): the match camera following the fighters (mtb.h "camera follow (v2.13)"). */
#include "mtb_cam.c"

/* ==== accessory and chain links (v2.19, agent:grapple-links) ==== */
#include "mtb_grapple.c"

/* ==== draw state (v2.21, agent:renderer-2) ==== */
#include "mtb_draw.c"

#include "mtb_wof.c"
#include "mtb_camera_external.c"
