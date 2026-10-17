// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb.h -- MTB v2 (Melee-in-Terraria Bridge): the C API of melee_core.dll.
 *
 * Contract: MeleeTerraria docs/CONTRACT.md (Protocol, and its "v2" section) and docs/ENGINE_API.md.
 *   - Everything that crosses is fixed size and pointer free, with 4-byte fields only.
 *   - Byte order: little-endian x64. The big-endian disc data never crosses; the C side
 *     converts field by field when it copies the collision into the arena.
 *   - Units (units_id 1): Melee units, +Y up, one step = one 60 Hz Melee frame.
 *   - One thread: every call from the same thread, never concurrently.
 *
 * v2 over v1 (docs/ENGINE_API.md, "v2"):
 *   - version 2 and a handshake: mtb_init refuses with MTB_E_VERSION until the host has called
 *     mtb_handshake(MTB_VERSION). A v1 host (which never calls it, and which checks
 *     MtbAbi.version == 1) is therefore rejected cleanly on both sides; MtbAbi keeps its v1
 *     size (32 B) so that the first call of ANY host is still safe.
 *   - up to MTB_MAX_SLOTS fighters (mtb_set_slot + mtb_create_fighters, mtb_step_pads,
 *     mtb_read_state_slot). The v1 calls are slot 0 with the other slots neutral.
 *   - items (mtb_read_items), the RNG seed (mtb_set_rng_seed / mtb_get_rng_seed).
 *   - mtb_load_collision reuses its arena buffers and the game's mpLib tables: reloading no
 *     longer grows the arena. Exhausting the arena returns MTB_E_ARENA, not MTB_E_PANIC.
 *
 * Lifecycle: mtb_abi (any time) -> mtb_handshake(2) -> mtb_init -> mtb_load_collision ->
 * mtb_set_slot... -> mtb_create_fighters -> mtb_step_pads / mtb_read_state_slot /
 * mtb_read_items ... -> mtb_reset -> mtb_init ...   (the handshake survives mtb_reset)
 * mtb_reset is idempotent: on an engine with nothing to undo it changes nothing, not even the
 * generation. A call that panics or crashes inside the game returns MTB_E_PANIC/MTB_E_CRASH
 * (MTB_E_ARENA if the panic was the arena running out); from then on only mtb_reset (and
 * mtb_abi, mtb_last_error, mtb_read_state) are accepted.
 */
#ifndef MTB_H
#define MTB_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#if defined(_WIN32)
#if defined(MTB_BUILD)
#define MTB_API __declspec(dllexport)
#else
#define MTB_API __declspec(dllimport)
#endif
#else
#define MTB_API __attribute__((visibility("default")))
#endif

#define MTB_MAGIC 0x5242544Du /* the bytes 'M' 'T' 'B' 'R' read as a little-endian uint32 */
#define MTB_VERSION 2u        /* bumped on ANY change of meaning, even with the same layout */
/* v2.4 (agent:kirby-camera): changes of meaning that no shipped host depends on (calls no host uses yet, or behaviour a
 * host only gets by opting in) bump the MINOR version instead, so that a v2 host keeps its handshake; a host that needs
 * them checks MtbAbiV2.reserved0 >= the minor it was built for (a DLL before v2.4 leaves 0 there). Minors: 1 the pose
 * channel, 2 stage points, 3 the match camera, 4 = this one: mtb_set_stage_camera refuses blocks the camera cannot run
 * with, mtb_read_camera takes out->size as the caller's buffer size, MTB_E_CAMERA, and with stage points the off-screen
 * damage follows Slippi's BrawlOffscreenDamage (core/game_fma.py tag slpoff, in the default set). Kept on mtb_handshake:
 * MTB_VERSION. MeleeTerraria docs/CONTRACT.md, "MTB v2.4". */
/* v2.5 (agent:draw-effects-step): minor 5 = mtb_set_draw_effects, the draw-effects step at the end of mtb_step and the
 * build tag slpdyn (core/game_fma.py). MeleeTerraria docs/POSE_DYNAMICS.md section 4. */
/* v2.11 (agent:w1-modes): minor 11 = mtb_set_match and mtb_read_slot_match, the damage modes (block at the end). */
/* v2.12 (agent:engine-fire-bugs): minor 12 = the engine fire fixes (core/fire_src.py) and mtb_fire_fixes (block at the end). */
#define MTB_VERSION_MINOR 12u
#define MTB_UNITS_ID 1u       /* Melee units, +Y up, 60 Hz frames */
#define MTB_MAX_VERTS 2048    /* src/melee/mp/mplib.c:79-81 */
#define MTB_MAX_LINES 1536
#define MTB_LINE_INTS 8       /* int32 per line in mtb_load_collision */
#define MTB_CHAR_COUNT 26     /* CharacterKind 0..25 (CKind_Playable_Count) */
#define MTB_MAX_SLOTS 4       /* player slots 0..3; slot i reads pad port i */

/* Return codes. >= 0 is success. */
#define MTB_OK 0
#define MTB_E_STATE (-1)      /* call out of lifecycle order (e.g. mtb_init twice without mtb_reset) */
#define MTB_E_ARG (-2)        /* bad argument: NULL, out of range or not finite */
#define MTB_E_ARENA (-3)      /* no 96 MB arena in [0x80000000, 4 GB), or (v2) the arena ran out */
#define MTB_E_HEAP_LOW (-4)   /* the process heap is below 16 MB (WINDOWS_BUILD.md, failure 5) */
#define MTB_E_FILES (-5)      /* files_dir lacks LbRb.dat or PlCo.dat */
#define MTB_E_PANIC (-6)      /* the game called OSPanic/abort during this call: engine faulted */
#define MTB_E_CRASH (-7)      /* hardware exception during this call: engine faulted */
#define MTB_E_FAULTED (-8)    /* an earlier call faulted: call mtb_reset */
#define MTB_E_NO_FIGHTER (-9) /* the game did not create (or no longer has) the fighter */
#define MTB_E_NONFINITE (-10) /* the step left a non-finite position or velocity (engine NOT faulted) */
#define MTB_E_INTERNAL (-11)  /* a self-check of the DLL failed (snapshot layout) */
#define MTB_E_SLOT (-12)      /* v2: slot outside 0..MTB_MAX_SLOTS-1 */
#define MTB_E_AUDIO (-13)     /* v2: reserved for the audio of RECON_new_features.md (not used yet) */
#define MTB_E_MUTATED (-15)     /* pose v1.1: the arena counter moved during a pose read (a defence; the pure read never does it) */
#define MTB_E_UNSUPPORTED (-16) /* pose v1.1: the tree uses what the pure replay does not reproduce (IK, robj...); nothing written */
#define MTB_E_CAMERA (-17)      /* v2.4: the match camera is unusable after this step (a non-finite or degenerate view): nobody was marked off screen (engine NOT faulted) */
#define MTB_E_VERSION (-14)   /* v2: no mtb_handshake(MTB_VERSION) before mtb_init, or wrong version */

/* Buttons: the bits of HSD_PadStatus.button (src/sysdolphin/baselib/controller.h). */
#define MTB_BTN_DLEFT 0x0001u
#define MTB_BTN_DRIGHT 0x0002u
#define MTB_BTN_DDOWN 0x0004u
#define MTB_BTN_DUP 0x0008u
#define MTB_BTN_Z 0x0010u
#define MTB_BTN_R 0x0020u
#define MTB_BTN_L 0x0040u
#define MTB_BTN_A 0x0100u
#define MTB_BTN_B 0x0200u
#define MTB_BTN_X 0x0400u
#define MTB_BTN_Y 0x0800u
#define MTB_BTN_START 0x1000u

/* One collision line = MTB_LINE_INTS int32: the fields of the game's MapLine
 * (src/melee/mp/types.h) in this order. Indices refer to the CALLER's arrays. */
#define MTB_LINE_V0 0       /* vertex index */
#define MTB_LINE_V1 1       /* vertex index */
#define MTB_LINE_PREV0 2    /* MapLine.prev_id0, -1 = none */
#define MTB_LINE_NEXT0 3    /* MapLine.next_id0, -1 = none */
#define MTB_LINE_PREV1 4    /* MapLine.prev_id1, -1 = none */
#define MTB_LINE_NEXT1 5    /* MapLine.next_id1, -1 = none */
#define MTB_LINE_FLAGS 6    /* MapLine.hi_flags: exactly one kind bit, plus PLATFORM/LEDGE */
#define MTB_LINE_MATERIAL 7 /* MapLine.lo_flags, 0..65535 */
#define MTB_LINE_FLOOR 0x0001     /* CollLine_Floor */
#define MTB_LINE_CEILING 0x0002   /* CollLine_Ceiling */
#define MTB_LINE_RIGHTWALL 0x0004 /* CollLine_RightWall */
#define MTB_LINE_LEFTWALL 0x0008  /* CollLine_LeftWall */
#define MTB_LINE_PLATFORM 0x0100  /* LINE_FLAG_PLATFORM */
#define MTB_LINE_LEDGE 0x0200     /* LINE_FLAG_LEDGE */

/* MtbFighterState.flags */
#define MTB_FLAG_NONFINITE 0x1u /* the last step left non-finite values */
#define MTB_FLAG_FAULTED 0x2u   /* the engine is faulted (see mtb_last_error) */

/* mtb_get_rng_seed(which, ...) */
#define MTB_SEED_NOW (-1) /* *HSD_RandSeedPtr right now (between steps: the next frame's start seed) */
/* which = slot 0..3: the seed when that slot's fighter read its input in the last step, the point
 * where Slippi writes the pre-frame "random seed" (fighter.c, pc_slp_pre_frame hook). */

/* Unchanged from v1 (32 B): the first call of any host, so its size can never change. */
typedef struct MtbAbi {
    uint32_t magic;      /*  0 MTB_MAGIC */
    uint32_t version;    /*  4 MTB_VERSION (2) */
    uint32_t units_id;   /*  8 MTB_UNITS_ID */
    uint32_t abi_size;   /* 12 sizeof(MtbAbi) */
    uint32_t pad_size;   /* 16 sizeof(MtbPad) */
    uint32_t state_size; /* 20 sizeof(MtbFighterState) */
    uint32_t max_verts;  /* 24 MTB_MAX_VERTS */
    uint32_t max_lines;  /* 28 MTB_MAX_LINES */
} MtbAbi;

/* v2: the sizes v1 did not have. */
typedef struct MtbAbiV2 {
    uint32_t magic;      /*  0 MTB_MAGIC */
    uint32_t version;    /*  4 MTB_VERSION */
    uint32_t size;       /*  8 sizeof(MtbAbiV2) */
    uint32_t item_size;  /* 12 sizeof(MtbItemState) */
    uint32_t max_slots;  /* 16 MTB_MAX_SLOTS */
    uint32_t state_size; /* 20 sizeof(MtbFighterState) */
    uint32_t reserved0;  /* 24 v2.4: MTB_VERSION_MINOR (a DLL before v2.4 leaves 0 here) */
    uint32_t reserved1;  /* 28 0 */
} MtbAbiV2;

/* The pad of one frame, as Fighter_procInput reads it from HSD_PadGameStatus[port]
 * (src/melee/ft/fighter.c): already processed by the controller library. */
typedef struct MtbPad {
    uint32_t buttons; /*  0 MTB_BTN_* (HSD_PadStatus.button) */
    float stick_x;    /*  4 nml_stickX, -1..1 */
    float stick_y;    /*  8 nml_stickY, -1..1, +Y up */
    float cstick_x;   /* 12 nml_subStickX, -1..1 */
    float cstick_y;   /* 16 nml_subStickY, -1..1 */
    float trigger_l;  /* 20 nml_analogL, 0..1 */
    float trigger_r;  /* 24 nml_analogR, 0..1 */
    uint32_t reserved; /* 28 must be 0 */
} MtbPad;

/* Snapshot of one fighter after the last step. Every field is read from the game's Fighter.
 * Same layout and meaning as v1; magic/version/size say which DLL filled it. */
typedef struct MtbFighterState {
    uint32_t magic;        /*   0 MTB_MAGIC */
    uint32_t version;      /*   4 MTB_VERSION */
    uint32_t size;         /*   8 sizeof(MtbFighterState) */
    uint32_t units_id;     /*  12 MTB_UNITS_ID */
    uint32_t generation;   /*  16 bumped by every mtb_reset that undid something */
    uint32_t frame;        /*  20 steps since the fighters were created */
    int32_t exists;        /*  24 1 if the fighter exists */
    int32_t char_kind;     /*  28 CharacterKind given for the slot, -1 if none */
    int32_t fighter_kind;  /*  32 fp->kind (internal FighterKind) */
    int32_t action_state;  /*  36 fp->motion_id: the action state id Slippi records */
    float action_frame;    /*  40 fp->cur_anim_frame (== Slippi post-frame 0x22, a float) */
    float facing;          /*  44 fp->facing_dir: +1 right, -1 left */
    float pos_x;           /*  48 fp->cur_pos.x */
    float pos_y;           /*  52 fp->cur_pos.y */
    float self_vel_x;      /*  56 fp->self_vel.x */
    float self_vel_y;      /*  60 fp->self_vel.y */
    float kb_vel_x;        /*  64 fp->x8c_kb_vel.x */
    float kb_vel_y;        /*  68 fp->x8c_kb_vel.y */
    float ground_vel;      /*  72 fp->gr_vel */
    int32_t airborne;      /*  76 1 if fp->ground_or_air == GA_Air */
    int32_t jumps_used;    /*  80 fp->x1968_jumpsUsed */
    int32_t max_jumps;     /*  84 fp->co_attrs.max_jumps */
    int32_t floor_line;    /*  88 fp->coll_data.floor.index mapped back to the caller's line index, -1 none */
    float percent;         /*  92 fp->dmg.x1830_percent */
    float hitlag_frames;   /*  96 fp->dmg.x195c_hitlag_frames */
    float shield_health;   /* 100 fp->shield_health */
    uint32_t arena_used;   /* 104 bytes of the arena in use */
    uint32_t flags;        /* 108 MTB_FLAG_* */
} MtbFighterState;

/* v2: one item (projectile, article or common item) of the game's item list,
 * HSD_GObjPLinkHead[HSD_GOBJ_PLINK_ITEM], in list order. Every field is read from the Item
 * (src/melee/it/types.h); the comments give the Slippi item-update field it equals. */
typedef struct MtbItemState {
    uint32_t uid;         /*  0 ip->x1C: the game's spawn counter (item.c: x1C = it_804D6D10++); Slippi "spawn id" */
    int32_t kind;         /*  4 ip->kind (ItemKind); Slippi "type id" */
    int32_t msid;         /*  8 ip->msid; Slippi "state" */
    float anim_frame;     /* 12 ip->x5CC_currentAnimFrame */
    float pos_x;          /* 16 ip->pos.x; Slippi "x" */
    float pos_y;          /* 20 ip->pos.y; Slippi "y" */
    float vel_x;          /* 24 ip->x40_vel.x; Slippi "vel x" */
    float vel_y;          /* 28 ip->x40_vel.y; Slippi "vel y" */
    float facing;         /* 32 ip->facing_dir; Slippi "facing" */
    float scale;          /* 36 ip->scl */
    float life_timer;     /* 40 ip->xD44_lifeTimer; Slippi "expiration timer" */
    int32_t owner_slot;   /* 44 slot of ip->owner when it is a fighter (fp->player_idx), else -1; Slippi "owner" */
    int32_t owner_sub;    /* 48 0 main fighter, 1 second entity (Nana), -1 none */
    int32_t held;         /* 52 1 if a fighter holds it (ip->xDC8_word.flags.x13 with an owner) */
    int32_t airborne;     /* 56 1 if ip->ground_or_air == GA_Air */
    uint32_t reserved;    /* 60 0 */
} MtbItemState;

/* Compile-time layout test. The C# side checks the same table (docs/ENGINE_API.md). */
#ifdef __cplusplus
#define MTB_STATIC_ASSERT static_assert
#else
#define MTB_STATIC_ASSERT _Static_assert
#endif
#define MTB_ASSERT_OFF(T, f, o) MTB_STATIC_ASSERT(offsetof(T, f) == (o), #T "." #f " offset")
#define MTB_ASSERT_SIZE(T, s) MTB_STATIC_ASSERT(sizeof(T) == (s), #T " size")
MTB_ASSERT_SIZE(MtbAbi, 32);
MTB_ASSERT_OFF(MtbAbi, magic, 0);
MTB_ASSERT_OFF(MtbAbi, version, 4);
MTB_ASSERT_OFF(MtbAbi, units_id, 8);
MTB_ASSERT_OFF(MtbAbi, abi_size, 12);
MTB_ASSERT_OFF(MtbAbi, pad_size, 16);
MTB_ASSERT_OFF(MtbAbi, state_size, 20);
MTB_ASSERT_OFF(MtbAbi, max_verts, 24);
MTB_ASSERT_OFF(MtbAbi, max_lines, 28);
MTB_ASSERT_SIZE(MtbAbiV2, 32);
MTB_ASSERT_OFF(MtbAbiV2, magic, 0);
MTB_ASSERT_OFF(MtbAbiV2, version, 4);
MTB_ASSERT_OFF(MtbAbiV2, size, 8);
MTB_ASSERT_OFF(MtbAbiV2, item_size, 12);
MTB_ASSERT_OFF(MtbAbiV2, max_slots, 16);
MTB_ASSERT_OFF(MtbAbiV2, state_size, 20);
MTB_ASSERT_OFF(MtbAbiV2, reserved0, 24);
MTB_ASSERT_OFF(MtbAbiV2, reserved1, 28);
MTB_ASSERT_SIZE(MtbPad, 32);
MTB_ASSERT_OFF(MtbPad, buttons, 0);
MTB_ASSERT_OFF(MtbPad, stick_x, 4);
MTB_ASSERT_OFF(MtbPad, stick_y, 8);
MTB_ASSERT_OFF(MtbPad, cstick_x, 12);
MTB_ASSERT_OFF(MtbPad, cstick_y, 16);
MTB_ASSERT_OFF(MtbPad, trigger_l, 20);
MTB_ASSERT_OFF(MtbPad, trigger_r, 24);
MTB_ASSERT_OFF(MtbPad, reserved, 28);
MTB_ASSERT_SIZE(MtbFighterState, 112);
MTB_ASSERT_OFF(MtbFighterState, magic, 0);
MTB_ASSERT_OFF(MtbFighterState, version, 4);
MTB_ASSERT_OFF(MtbFighterState, size, 8);
MTB_ASSERT_OFF(MtbFighterState, units_id, 12);
MTB_ASSERT_OFF(MtbFighterState, generation, 16);
MTB_ASSERT_OFF(MtbFighterState, frame, 20);
MTB_ASSERT_OFF(MtbFighterState, exists, 24);
MTB_ASSERT_OFF(MtbFighterState, char_kind, 28);
MTB_ASSERT_OFF(MtbFighterState, fighter_kind, 32);
MTB_ASSERT_OFF(MtbFighterState, action_state, 36);
MTB_ASSERT_OFF(MtbFighterState, action_frame, 40);
MTB_ASSERT_OFF(MtbFighterState, facing, 44);
MTB_ASSERT_OFF(MtbFighterState, pos_x, 48);
MTB_ASSERT_OFF(MtbFighterState, pos_y, 52);
MTB_ASSERT_OFF(MtbFighterState, self_vel_x, 56);
MTB_ASSERT_OFF(MtbFighterState, self_vel_y, 60);
MTB_ASSERT_OFF(MtbFighterState, kb_vel_x, 64);
MTB_ASSERT_OFF(MtbFighterState, kb_vel_y, 68);
MTB_ASSERT_OFF(MtbFighterState, ground_vel, 72);
MTB_ASSERT_OFF(MtbFighterState, airborne, 76);
MTB_ASSERT_OFF(MtbFighterState, jumps_used, 80);
MTB_ASSERT_OFF(MtbFighterState, max_jumps, 84);
MTB_ASSERT_OFF(MtbFighterState, floor_line, 88);
MTB_ASSERT_OFF(MtbFighterState, percent, 92);
MTB_ASSERT_OFF(MtbFighterState, hitlag_frames, 96);
MTB_ASSERT_OFF(MtbFighterState, shield_health, 100);
MTB_ASSERT_OFF(MtbFighterState, arena_used, 104);
MTB_ASSERT_OFF(MtbFighterState, flags, 108);
MTB_ASSERT_SIZE(MtbItemState, 64);
MTB_ASSERT_OFF(MtbItemState, uid, 0);
MTB_ASSERT_OFF(MtbItemState, kind, 4);
MTB_ASSERT_OFF(MtbItemState, msid, 8);
MTB_ASSERT_OFF(MtbItemState, anim_frame, 12);
MTB_ASSERT_OFF(MtbItemState, pos_x, 16);
MTB_ASSERT_OFF(MtbItemState, pos_y, 20);
MTB_ASSERT_OFF(MtbItemState, vel_x, 24);
MTB_ASSERT_OFF(MtbItemState, vel_y, 28);
MTB_ASSERT_OFF(MtbItemState, facing, 32);
MTB_ASSERT_OFF(MtbItemState, scale, 36);
MTB_ASSERT_OFF(MtbItemState, life_timer, 40);
MTB_ASSERT_OFF(MtbItemState, owner_slot, 44);
MTB_ASSERT_OFF(MtbItemState, owner_sub, 48);
MTB_ASSERT_OFF(MtbItemState, held, 52);
MTB_ASSERT_OFF(MtbItemState, airborne, 56);
MTB_ASSERT_OFF(MtbItemState, reserved, 60);

/* ---- v1 calls (same signatures; see ENGINE_API.md for what changed in their meaning) ---- */

/* Fills *out. Callable any time, before mtb_init and mtb_handshake too. */
MTB_API int32_t mtb_abi(MtbAbi* out);
/* Boots the game. v2: MTB_E_VERSION unless mtb_handshake(MTB_VERSION) succeeded before. */
MTB_API int32_t mtb_init(const char* files_dir);
/* Undoes everything since the first mtb_init. Keeps the handshake. */
MTB_API int32_t mtb_reset(void);
/* Copies verts (nverts x {x, y}) and lines (nlines x MTB_LINE_INTS) into the arena as a
 * MapCollData. Before the fighters exist it is installed by their creation, in the game's own
 * order; afterwards it is installed at once with mpLibLoad. v2: the copy buffers (sized for
 * MTB_MAX_VERTS/MTB_MAX_LINES) and the three mpLib tables are allocated once and then reused,
 * so a reload costs no arena. MTB_E_ARENA if the first allocation does not fit. */
MTB_API int32_t mtb_load_collision(const float* verts, int32_t nverts, const int32_t* lines,
                                   int32_t nlines);
/* v1: slot 0 only = mtb_set_slot(0, ckind, x, y, 0) + mtb_create_fighters(). */
MTB_API int32_t mtb_create_fighter(int32_t ckind, float x, float y);
/* v1: slot 0 with facing +1/-1 (0 = the game's rule) = mtb_set_slot(0, ...) + mtb_create_fighters(). */
MTB_API int32_t mtb_create_fighter_ex(int32_t ckind, float x, float y, float facing);
/* v1: one frame with pad on slot 0 and every other slot neutral = mtb_step_pads(pad, 1). */
MTB_API int32_t mtb_step(const MtbPad* pad);
/* v1: slot 0 = mtb_read_state_slot(0, out). */
MTB_API int32_t mtb_read_state(MtbFighterState* out);
/* Copies the last panic/crash message. Returns its length; with buf NULL or cap 0 it only
 * returns the length. Never consumes anything: the message stays until mtb_reset. */
MTB_API int32_t mtb_last_error(char* buf, int32_t cap);
/* 0 = silent: no boot lines, no stub notices and (v2) no OSReport output of the game, which
 * includes the port's "[FileCache]" lines. 1 = all of it (default). Fault messages always go
 * to stderr. */
MTB_API int32_t mtb_set_verbose(int32_t level);
/* TEST ONLY: provokes a fault inside a guarded call. 1 = OSPanic, 2 = write through NULL,
 * 3 = abort(), 4 (v2) = HSD_MemAlloc until the arena runs out (expects MTB_E_ARENA). */
MTB_API int32_t mtb_debug_fault(int32_t kind);
/* TEST ONLY: lists on stderr the hardware stubs the game called in this session. */
MTB_API int32_t mtb_debug_stub_report(void);

/* ---- v2 calls ---- */

/* Fills *out with the v2 sizes. Any time. */
MTB_API int32_t mtb_abi_v2(MtbAbiV2* out);
/* The host declares the protocol version it was built for. MTB_OK only for MTB_VERSION;
 * anything else returns MTB_E_VERSION and leaves mtb_init refused. Any time; survives reset. */
MTB_API int32_t mtb_handshake(uint32_t host_version);
/* After mtb_init, before mtb_create_fighters: slot 0..3 gets CharacterKind ckind (0..25,
 * or -1 to clear the slot), spawn (x, y) and facing +1/-1 (0 = the game's rule: +1 alone,
 * otherwise away from x = 0 as fn_8016E2BC does). Slot i is a human on pad port i. */
MTB_API int32_t mtb_set_slot(int32_t slot, int32_t ckind, float x, float y, float facing);
/* Creates every configured slot through the game's VS path, in slot order (fn_8016E2BC's
 * multiplayer loop). Needs a collision. Once per session. */
MTB_API int32_t mtb_create_fighters(void);
/* One Melee frame: pads[i] goes to slot i's port for i < npads, the other slots get a
 * neutral pad; then HSD_GObj_RunProcs(). npads 1..MTB_MAX_SLOTS. */
MTB_API int32_t mtb_step_pads(const MtbPad* pads, int32_t npads);
/* Fills *out for slot (0..3). A slot without a fighter gives exists = 0. */
MTB_API int32_t mtb_read_state_slot(int32_t slot, MtbFighterState* out);
/* Copies up to cap items and returns how many exist (>= 0). With out NULL or cap 0 it only
 * counts. Reading never consumes or changes anything. */
MTB_API int32_t mtb_read_items(MtbItemState* out, int32_t cap);
/* Writes the game's RNG seed (*HSD_RandSeedPtr, sysdolphin/baselib/random.c). After mtb_init.
 * Slippi records the seed at each frame start and in every pre-frame. */
MTB_API int32_t mtb_set_rng_seed(uint32_t seed);
/* which = MTB_SEED_NOW, or a slot (see MTB_SEED_NOW above). */
MTB_API int32_t mtb_get_rng_seed(int32_t which, uint32_t* out);


/* ---- v2.1 (additive, agent:renderer-3d, MeleeTerraria docs/RENDERER_3D.md): the pose channel ----
 * Nothing above changes meaning, so MTB_VERSION stays 2 and a v2 host keeps working. A host finds
 * the channel by the presence of the export mtb_read_pose, and checks MtbPoseHeader.magic/version.
 * Layout of the buffer: MtbPoseHeader, then n_joints MtbPoseJoint, then n_dobjs MtbPoseDObj.
 * Joints are the live JObj tree in the order of ftParts_SetupParts (pre-order, child first, no
 * descent into JOBJ_INSTANCE). model_index maps a joint to the skin joint of the model file
 * (Pl??Nr.dat = the GLB of GlbCli: same pre-order) skipping the parts the game inserts into the gaps
 * of fp->parts (Link 68, Young Link 72, Kirby's hats...); those come with MTB_PJ_INSERTED and
 * model_index -1. DObjs are listed per joint in that order; model_index counts only the DObjs of
 * model joints, which is the mesh order of the GLB. Reading gives the matrices HSD_JObjSetupMatrix
 * would give (pre-order), as the game's draw would. Since pose v1.1 (agent:pose-pure) the read is
 * PURE: it replays HSD_JObjSetupMatrix and the draw-time visibility into a private block of the DLL,
 * bit-identical, and writes nothing of the game (no dirty flag, no jobj->mtx, no allocation).
 * Returns the bytes the full snapshot needs; it writes only when cap >= that (all or nothing). */
#define MTB_POSE_MAGIC 0x5042544Du /* the bytes 'M' 'T' 'B' 'P' */
#define MTB_POSE_VERSION 1u
#define MTB_POSE_WORLD 0u   /* m = jobj->mtx after HSD_JObjSetupMatrix: model -> world, Melee units */
#define MTB_POSE_INVBIND 1u /* m = jobj->envelopemtx (inverse bind; zeros when NULL): mapping checks */
#define MTB_POSE_SRC_FIGHTER 0
#define MTB_POSE_SRC_ITEM 1
#define MTB_PJ_HIDDEN 0x1u     /* JOBJ_HIDDEN: HSD_JObjDisp draws none of its DObjs */
#define MTB_PJ_INSERTED 0x2u   /* fills a gap of fp->parts (ftParts_8007506C != 0): not in Pl??Nr.dat */
#define MTB_PJ_UNKNOWN 0x4u    /* in the tree but in no fp->parts entry (should not happen) */
#define MTB_PJ_NO_INVBIND 0x8u /* jobj->envelopemtx is NULL */
#define MTB_PJ_INSTANCE 0x10u  /* JOBJ_INSTANCE */
#define MTB_PD_HIDDEN 0x1u       /* DOBJ_HIDDEN */
#define MTB_PD_JOINT_HIDDEN 0x2u /* its joint has JOBJ_HIDDEN */
#define MTB_PD_VISIBLE 0x4u      /* neither of the two */
#define MTB_PD_INSERTED 0x8u     /* belongs to an inserted (or unknown) joint */
#define MTB_PD_METAL 0x10u       /* a metal-model DObj added by ftmetal.c (fp->x203C): not in Pl??Nr.dat */
#define MTB_PH_INVISIBLE 0x1u    /* fighter: fp->invisible (ftDrawCommon draws nothing) */
#define MTB_PH_HIDDEN_B 0x2u     /* fighter: fp->x221E_b5 (ftDrawCommon draws nothing) */
#define MTB_PH_HIDDEN_C 0x4u     /* fighter: fp->x2226_b5 (some draw passes skip it) */
#define MTB_PH_ACCESSORY 0x8u    /* fighter: fp->x20A0_accessory exists (drawn too; not in this snapshot) */
#define MTB_PH_DRAWN 0x10u       /* fighter: drawn (x21FC_flag.b7 and none of the first three) */
#define MTB_PH_NO_DRAW 0x20u     /* fighter: x21FC_flag.b7 clear, ftDrawCommon returns at once */
#define MTB_PH_METAL 0x40u       /* fighter: drawn with the metal model (is_metal / x2226_b5 / x2227_b3) */

typedef struct MtbPoseHeader {
    uint32_t magic;          /*  0 MTB_POSE_MAGIC */
    uint32_t version;        /*  4 MTB_POSE_VERSION */
    uint32_t header_size;    /*  8 sizeof(MtbPoseHeader) */
    uint32_t joint_size;     /* 12 sizeof(MtbPoseJoint) */
    uint32_t dobj_size;      /* 16 sizeof(MtbPoseDObj) */
    int32_t source;          /* 20 MTB_POSE_SRC_* */
    int32_t id;              /* 24 slot, or the item's uid */
    int32_t kind;            /* 28 fp->kind (FighterKind) or ip->kind (ItemKind) */
    uint32_t frame;          /* 32 steps since creation (MtbFighterState.frame) */
    uint32_t n_joints;       /* 36 */
    uint32_t n_dobjs;        /* 40 */
    uint32_t n_model_joints; /* 44 joints with model_index >= 0 */
    uint32_t n_model_dobjs;  /* 48 DObjs with model_index >= 0 */
    uint32_t draw_flags;     /* 52 MTB_PH_* (0 for items) */
    uint32_t what;           /* 56 MTB_POSE_WORLD or MTB_POSE_INVBIND */
    uint32_t total_size;     /* 60 bytes of the whole snapshot */
} MtbPoseHeader;

typedef struct MtbPoseJoint {
    float m[12];         /*  0 3x4 row-major (HSD Mtx): world = m * [x y z 1] */
    int32_t part;        /* 48 fp->parts index (items: pre-order index) */
    int32_t model_index; /* 52 skin joint of the model file, -1 if inserted/unknown */
    int32_t parent;      /* 56 index of the parent entry, -1 for the root */
    uint32_t flags;      /* 60 MTB_PJ_* */
} MtbPoseJoint;

typedef struct MtbPoseDObj {
    int32_t joint;       /*  0 entry index of the joint that owns it */
    int32_t model_index; /*  4 mesh index of the model file (GLB), -1 for inserted joints */
    int32_t local_index; /*  8 index in its joint's DObj list */
    uint32_t flags;      /* 12 MTB_PD_* */
} MtbPoseDObj;

MTB_ASSERT_SIZE(MtbPoseHeader, 64);
MTB_ASSERT_OFF(MtbPoseHeader, source, 20);
MTB_ASSERT_OFF(MtbPoseHeader, frame, 32);
MTB_ASSERT_OFF(MtbPoseHeader, draw_flags, 52);
MTB_ASSERT_OFF(MtbPoseHeader, total_size, 60);
MTB_ASSERT_SIZE(MtbPoseJoint, 64);
MTB_ASSERT_OFF(MtbPoseJoint, part, 48);
MTB_ASSERT_OFF(MtbPoseJoint, model_index, 52);
MTB_ASSERT_OFF(MtbPoseJoint, parent, 56);
MTB_ASSERT_OFF(MtbPoseJoint, flags, 60);
MTB_ASSERT_SIZE(MtbPoseDObj, 16);
MTB_ASSERT_OFF(MtbPoseDObj, flags, 12);

/* ---- pose v1.1 (additive, agent:pose-pure, docs/RENDERER_3D.md "Pose pura") ----
 * header_size is now 80: MtbPoseHeader (64 B, unchanged) is followed by MtbPoseHeaderExt; the
 * joints start at header_size as before, so a host that locates them by header_size keeps
 * working and MTB_POSE_VERSION stays 1. A reader of v1.1 fields checks header_size >= 80. */
#define MTB_POSE_HEADER_V11 80u
#define MTB_PX_PURE 0x1u    /* computed without writing anything of the game (always set by this build) */
#define MTB_PX_ARTICLE 0x2u /* items: art_source / art_index identify the article */
#define MTB_ART_NONE (-1)   /* unknown (or a fighter snapshot) */
#define MTB_ART_FIGHTER 0   /* ft_data->x48_items[art_index] of the Pl??.dat of FighterKind art_owner_kind:
                             * the model converter writes it as Pl??_art<art_index>.mtbm */
#define MTB_ART_ITCO 1      /* a common item: article it_804D6D24[art_index] of ItCo.dat (art_index = kind) */
#define MTB_ART_POKEMON 2   /* a Poke Ball Pokemon: art_index = kind - It_PKind_Start */
#define MTB_ART_STAGE 3     /* a stage item: art_index = kind - It_Kind_Old_Kuri (the ground file) */
typedef struct MtbPoseHeaderExt {
    uint32_t pose_flags;    /* 64 MTB_PX_* */
    int32_t art_source;     /* 68 MTB_ART_* */
    int32_t art_index;      /* 72 index in that table, -1 unknown */
    int32_t art_owner_kind; /* 76 FighterKind whose Pl??.dat holds the article, else -1 */
} MtbPoseHeaderExt;
MTB_ASSERT_SIZE(MtbPoseHeaderExt, 16);
MTB_ASSERT_OFF(MtbPoseHeaderExt, art_index, 8);

/* Fighter of slot 0..3. what = MTB_POSE_WORLD / MTB_POSE_INVBIND. buf NULL or cap too small:
 * returns the size only. Errors: MTB_E_SLOT, MTB_E_NO_FIGHTER, MTB_E_STATE, MTB_E_ARG,
 * MTB_E_UNSUPPORTED and MTB_E_MUTATED (v1.1). */
MTB_API int32_t mtb_read_pose(int32_t slot, uint32_t what, void* buf, int32_t cap);
/* Item (article, projectile...) with MtbItemState.uid == uid; MTB_E_ARG if it does not exist. */
MTB_API int32_t mtb_read_item_pose(uint32_t uid, uint32_t what, void* buf, int32_t cap);

/* ---- v2.2 (additive, agent:engine-crowdsfx, MeleeTerraria docs/ENGINE_CROWD_STAGE.md): the stage ----
 * Nothing above changes meaning, so MTB_VERSION stays 2; a host finds this by the export
 * mtb_set_stage_points. The stage's general points are the joints that the stage file's map_head
 * registers in StageInfo.x280 (Ground_801C34AC): id = the x280 slot (0..260), x/y/z = the joint's world
 * position in the stage file. Final Destination (GrNLa.dat): 0x94 camera centre, 0x95/0x96 camera bounds,
 * 0x97/0x98 blast zones, 0..3 spawns, 4..7 respawns, 0x7F..0x86 item points.
 * After mtb_init, before mtb_create_fighters; n = 0 clears; a new call replaces the table. The creation
 * then does what Final Destination's OnInit does (grLast_OnInit): the points go to StageInfo.x280 as
 * JObjs, StageInfo.unk8C.b4/b5 = 1 (respawn rules), then Ground_801C39C0 (camera bounds, camera offset)
 * and Ground_801C3BB4 (blast zones). The points must be Final Destination's: it is the DLL's stage. Without points
 * the blast zones stay at Ground_801BFFB0's +-99999 (the v2 behaviour).
 * Two creation steps are now unconditional, because every match has them (gmvs.c fn_8016E730):
 *   - the stage's per-frame collision tick (Ground_801C1CD0: mpColl_804D64AC += 1 at s_link 1), which
 *     makes the fighters' first collision sub-step use mpCheckFloorRemap as in the game;
 *   - sfx_setupCrowdSFX (the crowd reactions; crowdsfx_ptr was NULL and crashed). */
#define MTB_MAX_STAGE_POINTS 261
typedef struct MtbStagePoint {
    int32_t id; /*  0 StageInfo.x280 slot, 0..MTB_MAX_STAGE_POINTS-1 */
    float x;    /*  4 world position, Melee units */
    float y;    /*  8 */
    float z;    /* 12 */
} MtbStagePoint;
MTB_ASSERT_SIZE(MtbStagePoint, 16);
MTB_ASSERT_OFF(MtbStagePoint, z, 12);
/* Errors: MTB_E_STATE (not between mtb_init and mtb_create_fighters), MTB_E_ARG (n, id or a non-finite
 * coordinate). */
MTB_API int32_t mtb_set_stage_points(const MtbStagePoint* pts, int32_t n);

/* ---- v2.3 (additive, agent:engine-residuals-2, MeleeTerraria docs/ENGINE_RESIDUALS.md section 2): the match camera ----
 * Nothing above changes meaning, so MTB_VERSION stays 2; a host finds this by the exports mtb_set_stage_camera and
 * mtb_read_camera. MtbStageCamera is the camera block of the stage file's grGroundParam public symbol (GrNLa.dat for
 * Final Destination), field by field as Ground_801C0800 (ground.c) hands it to the StageInfo.cam_info setters; the
 * host reads it from the user's own file. After mtb_init, before mtb_create_fighters; NULL clears.
 * With it, the creation runs the match camera as fn_8016E730 (gmvs.c) does: the cam_info setters (Stage_8022524C),
 * Camera_80030730(tilt) before the fighters, Camera_800311DC(1) / Camera_800311CC(30000) (grLast_OnInit),
 * Ground_EnableMatchCamera, Camera_8002F3AC, and the HUD switch of "GO" (fn_8016B784: hud_enabled = 1). Every step then
 * ends with what the render does for the fighters, without GX: Camera_8002A4AC (the CObj from the camera transform),
 * ftLib_UpdateScreenVisibility's test (Camera_80030CD8 -> lbVector_WorldToScreen against the CObj's scissor) for every
 * fighter drawn, and the HUD magnifier's rule (ifmagnify.c) that sets is_offscreen, which the off-screen damage of
 * fighter.c (1 % after x7AC frames) reads on the next step. Without it everything stays as in v2.2.
 * v2.4 (agent:kirby-camera, MeleeTerraria docs/ENGINE_RESIDUALS.md section 3): with core/game_fma.py tag slpoff (in
 * the default set) the off-screen DAMAGE no longer reads the magnifier: it follows the oracle, Slippi's
 * Online/Core/BrawlOffscreenDamage (the fighter's position against the stage camera bounds of mtb_set_stage_points),
 * with or without this camera. The magnifier bit is still computed for the host's HUD (mtb_read_camera_offscreen). */
typedef struct MtbStageCamera {
    uint32_t size;              /*   0 sizeof(MtbStageCamera) = 112 */
    int32_t fixed_cam;          /*   4 grGroundParam.x4C: != 0 -> Camera_SetModeToFixed, else Standard */
    int32_t vertical_tilt;      /*   8 x8 (s16)  -> cam_info.cam_vertical_tilt, degrees */
    int32_t pan_degrees;        /*  12 x14       -> cam_info.cam_pan_degrees */
    float x20;                  /*  16 x1C       -> cam_info.x20 */
    float x24;                  /*  20 x18       -> cam_info.x24 */
    int32_t max_depth;          /*  24 x10       -> cam_info.cam_max_depth */
    int32_t zoom_rate;          /*  28 xC        -> cam_info.cam_zoom_rate */
    float track_smooth;         /*  32 x28       -> cam_info.cam_track_smooth */
    int32_t x3C;                /*  36 x2E (s16) -> cam_info.x3C */
    int32_t pausecam_zpos_min;  /*  40 x30 */
    int32_t pausecam_zpos_init; /*  44 x34 */
    int32_t pausecam_zpos_max;  /*  48 x38 */
    float angle_up;             /*  52 x3C */
    float angle_down;           /*  56 x40 */
    float angle_left;           /*  60 x44 */
    float angle_right;          /*  64 x48 */
    float fixed_pos[3];         /*  68 x50 x54 x58 */
    float fixed_fov;            /*  80 x5C */
    float fixed_vert_angle;     /*  84 x60 */
    float fixed_horz_angle;     /*  88 x64 */
    float track_ratio;          /*  92 x20 */
    float fixed_zoom;           /*  96 x24 */
    int32_t reserved[3];        /* 100 0 */
} MtbStageCamera;
MTB_ASSERT_SIZE(MtbStageCamera, 112);
MTB_ASSERT_OFF(MtbStageCamera, fixed_pos, 68);
MTB_ASSERT_OFF(MtbStageCamera, fixed_zoom, 96);
/* Errors: MTB_E_STATE (not between mtb_init and mtb_create_fighters), MTB_E_ARG (size or a non-finite field).
 * v2.4: MTB_E_ARG also for a block the match camera cannot run with (a zeroed block or a wrong offset in the host):
 *   reserved[] != 0; fixed_cam not 0/1; not 0 < zoom_rate < max_depth (camera.c clamps the distance to
 *   [zoom_rate, max_depth] and divides by max_depth - zoom_rate); track_smooth, track_ratio or fixed_zoom <= 0;
 *   not 0 < pausecam_zpos_min <= pausecam_zpos_init <= pausecam_zpos_max; fixed_vert_angle or fixed_horz_angle
 *   outside (-90, 90) degrees; angle_up/down/left/right outside [0, 90); fixed_fov outside [1, 180) degrees (the
 *   71 real blocks have 7..32; 1 is the smallest standard field of view, whose file field is an integer);
 *   vertical_tilt (the standard camera's field of view, cm_803BCCA0.x40) <= 0, or a field of view (that one, or the
 *   CObj's initial one the camera eases from) for which half of it plus the camera's clamped pitch
 *   (cm_803BCCA0.x10..xC, plus pan_degrees) or yaw (x18..x14) reaches +-90 degrees: at 0 Camera_80029BC4 and
 *   Camera_80029CF8 divide by zero, past +-90 they hit HSD_ASSERT (camera.c 1274-1289); fixed_pos[2] (the fixed
 *   camera's eye z, its distance to the stage plane where Stage_80224CAC puts the interest) not in (1, 30000), FD's
 *   near and far planes (grLast_OnInit; near z = 0 the look-at degenerates), or |fixed_pos[0]|, |fixed_pos[1]| >= 30000.
 *   The 71 grGroundParam blocks of the game (tilt 10..35, pan -20..0, fixed eye z 282..1601) pass. */
MTB_API int32_t mtb_set_stage_camera(const MtbStageCamera* cam);

/* The camera after the last step, in Melee units (no pointers). flags: MTB_CAM_TRANSFORM = the game_camera fields
 * are filled (builds with core/game_fma.py tag camacc, the default of MTB_GAME_FMA=1); MTB_CAM_COBJ = cobj_* hold the
 * CObj as the render sets it (the match camera is active). A host draws from cobj_eye/cobj_interest/fov. */
#define MTB_CAM_TRANSFORM 0x1u
#define MTB_CAM_COBJ 0x2u
typedef struct MtbCameraState {
    uint32_t size;              /*   0 sizeof(MtbCameraState) = 256. IN: the caller's buffer size (must be 256) */
    uint32_t frame;             /*   4 steps since mtb_create_fighters */
    uint32_t flags;             /*   8 MTB_CAM_* */
    int32_t active;             /*  12 1 = the match camera runs (mtb_set_stage_camera was given) */
    int32_t mode;               /*  16 game_camera.mode (0 standard, see cm/forward.h CameraType) */
    float interest[3];          /*  20 game_camera.transform.interest: the point looked at */
    float position[3];          /*  32 transform.position: the eye */
    float fov;                  /*  44 transform.fov, degrees */
    float target_interest[3];   /*  48 */
    float target_position[3];   /*  60 */
    float target_fov;           /*  72 */
    float translation[2];       /*  76 game_camera.translation (Camera_8002AF68 adds it to eye and interest) */
    float quake_offset[2];      /*  84 game_camera.quake_offset, before quake_scale */
    float quake_scale;          /*  92 */
    int32_t quake_frames_left;  /*  96 the largest of game_camera.quake_frames_left[] */
    float zoom_distance;        /* 100 game_camera.x2C0 */
    float damage_gate;          /* 104 Camera_80031144() = game_camera.x2BC; the off-screen damage needs 1.0 */
    float near_z, far_z;        /* 108, 112 */
    float cobj_eye[3];          /* 116 HSD_CObjGetEyePosition after Camera_8002A4AC */
    float cobj_interest[3];     /* 128 HSD_CObjGetInterest */
    uint32_t onscreen_mask;     /* 140 bit slot: the slot's fighter passed Camera_80030CD8 (on screen) this step */
    float subject_pos[4][3];    /* 144 slot 0..3 main fighter: CmSubject.bone_pos, the point Camera_80030CD8 projects */
    int32_t screen_pos[4][2];   /* 192 fp->x2188: that point in CObj pixels (written by the visibility test) */
    int32_t scissor[4];         /* 224 the CObj scissor: left, right, top, bottom (pixels); off screen = outside it */
    float cobj_fov;             /* 240 the CObj's perspective fov (degrees) */
    float cobj_aspect;          /* 244 and aspect */
    int32_t reserved2[2];       /* 248 0 */
} MtbCameraState;
MTB_ASSERT_SIZE(MtbCameraState, 256);
MTB_ASSERT_OFF(MtbCameraState, cobj_eye, 116);
MTB_ASSERT_OFF(MtbCameraState, onscreen_mask, 140);
/* The magnifier bit (is_offscreen) per slot, after the last step: mtb_read_camera_offscreen.
 * v2.4: the caller sets out->size = sizeof(MtbCameraState) (256) before the call; any other value returns MTB_E_ARG
 * and writes nothing (a host that allocated less never gets an overrun). MTB_E_CAMERA: the struct IS filled first, but
 * one of its floats is not finite. That includes subject_pos (the fighters' camera points), so a non-finite fighter
 * gives -17 here even with a valid camera block (the step itself reports that case as MTB_E_NONFINITE). */
MTB_API int32_t mtb_read_camera(MtbCameraState* out);
/* Bit slot = ifMagnify is_offscreen after the last step (what fighter.c reads on the next one); >= 0, or an error. */
MTB_API int32_t mtb_read_camera_offscreen(void);

/* ---- v2.5 (additive, agent:draw-effects-step, MeleeTerraria docs/POSE_DYNAMICS.md section 4): what the render writes ----
 * Melee renders every frame, and its render writes game state that the following logic reads: HSD_JObjSetupMatrix of
 * every joint it draws (jobj->mtx, JOBJ_MTX_DIRTY, the lazy jobj->scl, robj constraints). The fighters' dynamics seed
 * their links from those matrices. mtb_step therefore ends (after the v2.3 camera, when the camera API is used) with a
 * replay without GX of the matrix work of one frame's fighter draws: the HUD magnifier, the shadow pass, then the main
 * camera's passes, with the game's conditions (drawn = ftLib_UpdateScreenVisibility; without the camera API every
 * fighter counts as on screen). It writes matrices only: the visibility (DOBJ_HIDDEN, FtPartsVis.cleared[]) is never
 * persisted, the pose read keeps replaying it privately. Deterministic, simulated state only, inside the step:
 * rollback-safe (a re-simulation repeats it).
 * mode 1 = on, 0 = off, -1 = query. Returns the previous mode (0/1), or MTB_E_STATE (before mtb_init), MTB_E_ARG,
 * MTB_E_FAULTED. The mode is in the rollback state; mtb_reset restores the build's default (MTB_DRAW_EFFECTS_DEFAULT,
 * 1 unless the build sets -DMTB_DRAW_EFFECTS_DEFAULT=0). A host finds it by this export.
 * Related build tag: core/game_fma.py slpdyn (on by default, MTB_GAME_FMA_SLPDYN=0 = off), Slippi's $Required
 * Common/FastForward/DynamicsFix.asm: HSD_JObjSetupMatrix of each fighter's whole tree at the end of its dynamics
 * (Fighter_procDynamics), inside the simulation, which is what the oracle (Slippi Dolphin) runs.
 * Version: MTB_VERSION stays 2 (a v2 host keeps working: the step only adds matrix setups the render would do);
 * MTB_VERSION_MINOR 5 (MtbAbiV2.reserved0 >= 5 has this export and the step). */
#define MTB_DRAW_EFFECTS_VERSION 1u
MTB_API int32_t mtb_set_draw_effects(int32_t mode);

/* ==== damage modes (v2.11) ==== agent:w1-modes, MeleeTerraria docs/DAMAGE_MODES.md (sections 2-5, 13, "Implementacion").
 * Additive: MTB_VERSION stays 2, MTB_VERSION_MINOR 11; a host finds these by the exports mtb_set_match and
 * mtb_read_slot_match. Without mtb_set_match nothing changes (the v2.5 creation: a time match, no stamina).
 *
 * Every creation (with or without mtb_set_match) now also runs fn_8016E730's lbBgFlash_Init(0xFF) (the background flash,
 * LbBf.dat; drawing state only): without it a launch with kb_applied > 160 (ftCo_Damage.c ftCo_8008DB10) or a stamina KO
 * crashed the v2.5 step (MTB_E_CRASH in lbBgFlash_80021C48). The 29 recordings stay bit-identical. -DMTB_BGFLASH_ALWAYS=0
 * limits it to matches made through mtb_set_match.
 *
 * mtb_set_match: after mtb_init, after mtb_set_slot, before mtb_create_fighters (MTB_E_STATE outside that window); a
 * second call replaces the rules, never the slots. The creation then writes the rules into the match data before
 * fn_8016DCC0 copies it (gmvs.c), and only into the slots mtb_set_slot configured; character, port, spawn and facing
 * stay as the slot left them. size is the bytes the caller guarantees (>= 16); the DLL reads nothing past it.
 *   - 16-byte prefix (or rules_mode MTB_RULES_SMASH): a stock match (match_kind 1, is_stock) with `stocks` (1..99) per
 *     configured slot; time_limit_s != 0 turns the timer on (stored; nothing here checks that it ends the match). The
 *     blast-zone KO, the stock and the respawn are the game's own (ft_0D31.c ftCo_800D34E0 -> Player_LoseStock when
 *     match_kind is 1; ftcolanim.c ftCo_800BFD9C -> gm_80167320 -> fn_8016719C, none with 0 stocks).
 *   - rules_mode MTB_RULES_STAMINA (size >= 32): what gm_801B931C (gmstamina.c) forces, without its copy of the four
 *     ports: match_kind 1, timer off, x2_5 = x3_0 = false, no teams; in every configured slot xC_b7 (the stamina
 *     flag: fn_8016D8AC -> Player_SetMoreFlagsBit2 -> Fighter x2225_b7), 1 stock and hp = start_hp (0 = 150). The
 *     current game mode is GM_STAMINA_VS during the match (gm_80167470 tests it at the KO at 0; mtb_reset restores
 *     it). The creation calls rules.on_match_start where fn_8016E730 does (after the stage and the crowd):
 *       end_policy MTB_END_AUTO: one configured slot -> MTB_END_HOLD, two or more -> MTB_END_RETAIL;
 *       MTB_END_HOLD: fn_801B9850 with fn_801B96E8's slow-motion half only (the proc never counts the players left,
 *         so one fighter alone never ends the match: gm_801B9600() <= 1 is true from the first proc);
 *       MTB_END_RETAIL: fn_801B9850 itself (two fighters: the match ends 101 procs after the second-to-last falls;
 *         one fighter: it ends ~101 frames after the creation, with 150 HP -- kept for the bench).
 *     The KO at 0 is the game's (fighter.c Fighter_TakeDamage -> ft_0C8C.c ftCo_800C8C84): no stock is spent.
 *   Errors: MTB_E_ARG (NULL, size < 16, match_kind != 1, rules_mode / end_policy out of range, reserved2 != 0,
 *   start_hp outside 0..999, Smash stocks outside 1..99, time_limit_s outside 0..359999), MTB_E_STATE (window),
 *   MTB_E_UNSUPPORTED (stamina in a build without the core/game_fma.py tag modesacc). */
#define MTB_RULES_SMASH 0
#define MTB_RULES_STAMINA 1
#define MTB_END_AUTO 0
#define MTB_END_HOLD 1
#define MTB_END_RETAIL 2
#define MTB_STAMINA_HP_DEFAULT 150
#define MTB_MATCH_SIZE_V1 16u /* the prefix of MeleeTerraria docs/MULTIPLAYER_CAMERA_BLASTZONES.md */
typedef struct MtbMatch {
    uint32_t size;        /*  0 bytes the caller guarantees: 16 (Smash prefix) or 32 */
    int32_t match_kind;   /*  4 1 = MatchKind_Stock (the only kind accepted) */
    int32_t stocks;       /*  8 Smash: initial stocks 1..99. Stamina ignores it and writes 1 */
    int32_t time_limit_s; /* 12 Smash: 0 = no timer. Stamina forces the timer off */
    int32_t rules_mode;   /* 16 only if size >= 32: MTB_RULES_SMASH or MTB_RULES_STAMINA */
    int32_t start_hp;     /* 20 stamina: 0 = 150 (Melee); 1..999 is the StaminaHp extension */
    int32_t end_policy;   /* 24 stamina: MTB_END_*; Smash ignores it */
    uint32_t reserved2;   /* 28 0 */
} MtbMatch;
MTB_ASSERT_SIZE(MtbMatch, 32);
MTB_ASSERT_OFF(MtbMatch, match_kind, 4);
MTB_ASSERT_OFF(MtbMatch, stocks, 8);
MTB_ASSERT_OFF(MtbMatch, time_limit_s, 12);
MTB_ASSERT_OFF(MtbMatch, rules_mode, 16);
MTB_ASSERT_OFF(MtbMatch, start_hp, 20);
MTB_ASSERT_OFF(MtbMatch, end_policy, 24);
MTB_ASSERT_OFF(MtbMatch, reserved2, 28);
MTB_API int32_t mtb_set_match(const MtbMatch* m);

/* mtb_read_slot_match: a PURE read (writes nothing of the game) of one slot's match numbers after the last step.
 * IN: out->size = the caller's buffer, 16 (stocks and state) or >= 40 (everything); the DLL writes min(size, 40)
 * bytes and puts that number in out->size. Errors: MTB_E_ARG (NULL, size < 16), MTB_E_SLOT, MTB_E_STATE (no
 * fighters yet), MTB_E_NO_FIGHTER (a slot mtb_set_slot did not configure), MTB_E_FAULTED. */
#define MTB_PS_ALIVE 0      /* none of the below */
#define MTB_PS_DEAD 1       /* a Dead* action state or Sleep, and the fighter will come back (time match or stocks > 0) */
#define MTB_PS_REBIRTH 2    /* Rebirth / RebirthWait: the respawn platform */
#define MTB_PS_ELIMINATED 3 /* stamina: stamina_dead; stock match: Dead* / Sleep with 0 stocks left */
typedef struct MtbSlotMatch {
    uint32_t size;        /*  0 IN the buffer size (16 or >= 40); OUT the bytes written */
    int32_t stocks_left;  /*  4 Player_GetStocks */
    int32_t player_state; /*  8 MTB_PS_* */
    int32_t reserved;     /* 12 0. The 16-byte prefix ends here */
    int32_t hp_left;      /* 16 Player_GetRemainingHP when the slot has the stamina flag, else -1 */
    int32_t hp_max;       /* 20 Player_GetOtherStamina when the slot has the stamina flag, else 0 */
    int32_t damage_int;   /* 24 Player_GetDamage: the integer damage the HUD shows (the percent's integer part) */
    int32_t stamina_dead; /* 28 Fighter.stamina_dead of the slot's main fighter: 0 or 1 */
    int32_t flags_b2;     /* 32 Player_GetMoreFlagsBit2: 1 = this slot plays stamina */
    int32_t match_over;   /* 36 1 once VsSceneState.terminate_match is set (gm_8016B328) */
} MtbSlotMatch;
MTB_ASSERT_SIZE(MtbSlotMatch, 40);
MTB_ASSERT_OFF(MtbSlotMatch, stocks_left, 4);
MTB_ASSERT_OFF(MtbSlotMatch, player_state, 8);
MTB_ASSERT_OFF(MtbSlotMatch, hp_left, 16);
MTB_ASSERT_OFF(MtbSlotMatch, damage_int, 24);
MTB_ASSERT_OFF(MtbSlotMatch, match_over, 36);
MTB_API int32_t mtb_read_slot_match(int32_t slot, MtbSlotMatch* out);

/* mtb_respawn_percent: the next life of the PercentKO mode (the host's KO at its threshold; not in Melee). Puts slot's
 * fighter through the KO's cleanup and Sleep, then respawns it on the Rebirth platform at (x, y), facing +1 or -1, with the
 * integer damage and the float at 0, as fn_8016719C does at a respawn point (mtb_modes.c has the call list). No stock is
 * spent, no points or blast zones are needed. Between steps only. Errors: MTB_E_STATE (no fighters, or the slot has none),
 * MTB_E_ARG (x or y not finite, facing not +-1), MTB_E_SLOT, MTB_E_FAULTED. */
MTB_API int32_t mtb_respawn_percent(int32_t slot, float x, float y, float facing);

/* ==== engine fire bugs (v2.12) ==== agent:engine-fire-bugs, MeleeTerraria docs/ENGINE_FIRE_BUGS.md.
 * Crashes and non-determinism found by long random 4-fighter matches (VERIFY_sounds_impl.md section 9). The fixes are in
 * the GAME code the DLL links (patched copies, core/fire_src.py, build.sh step 3e; MTB_FIRE_FIX=0 builds without them).
 * Each one does what the user's main.dol (Melee NTSC 1.02) does; nothing here is a new rule:
 *   MTB_FIRE_FIX_THUNDER_ENTER  Pikachu/Pichu down-B (Thunder) clears its thunder GObj on entry (main.dol 0x801278F4 /
 *                               0x8012795C). The port's relocated pointer kept the previous action's bytes: Thunder did
 *                               not spawn and the engine faulted in it_802B1FE8 (MTB_E_CRASH).
 *   MTB_FIRE_FIX_STAR_KO        the star KO (DeadUpStar, actions 4/5) reads ftCommonData+0x504.. (main.dol 0x800D4318)
 *                               instead of the port's stack: self_vel, the timer and the KO's end no longer depend on the
 *                               host's registers (it broke determinism, rollback and replays; MTB_E_NONFINITE).
 *   MTB_FIRE_FIX_KIRBY_HAT      Kirby's copy hats that replace body parts (Captain Falcon, Yoshi, Jigglypuff, Dr. Mario,
 *                               Pichu) set up their visibility tables and texture-animation list (main.dol 0x800F106C,
 *                               0x800F1080 and the same pair in the four others). Without them the first texture
 *                               animation with that hat on faulted in ftAnim_80070458 (MTB_E_CRASH).
 *   MTB_FIRE_FIX_VTX_CACHE      the port's render-only cache of GX array sizes (src/pc/vtxarray.c) stays out of the
 *                               rollback sections, as in the port: its table is on the process heap, so restoring only
 *                               its pointer and count could leave the pointer on freed memory. No game state changes.
 * Not here: the strong-hit background flash (lbBgFlash_80021C48 on a NULL flash GObj) is fixed by v2.11
 * (agent:w1-modes, lbBgFlash_Init(0xFF) in every creation).
 * mtb_fire_fixes: a pure read; *out = the MTB_FIRE_FIX_* bits this DLL was built with. MTB_E_ARG on NULL. A host finds
 * it by the export; a DLL without it has none of these fixes. MTB_VERSION stays 2 (behaviour only becomes Melee's). */
#define MTB_FIRE_FIX_THUNDER_ENTER 0x2u
#define MTB_FIRE_FIX_STAR_KO 0x4u
#define MTB_FIRE_FIX_VTX_CACHE 0x8u
#define MTB_FIRE_FIX_KIRBY_HAT 0x10u
#define MTB_FIRE_FIXES_ALL     (MTB_FIRE_FIX_THUNDER_ENTER | MTB_FIRE_FIX_STAR_KO | MTB_FIRE_FIX_VTX_CACHE | MTB_FIRE_FIX_KIRBY_HAT)
MTB_API int32_t mtb_fire_fixes(uint32_t* out);

#ifdef __cplusplus
}
#endif
#endif
