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
/* v2.6 (agent:w1-hit-bridge): minor 6 = the hit bridge (block "hit bridge (v2.6)" at the end of this file) and the build
 * tag hitacc (core/game_fma.py). MeleeTerraria docs/HIT_BRIDGE.md, its last section (the implementation). */
/* v2.7 (agent:w1-collision): minor 7 = mtb_load_collision_ex, the live remap of line indices on every collision
 * reload, and the island blocks replayed by osalloc.c. See "collision (v2.7)" at the end of this file. */
/* v2.8 (agent:w1-nana): minor 8 = mtb_read_pose_sub / mtb_read_state_sub, the Ice Climbers' Nana (block "nana (v2.8)" at
 * the end of this file). MeleeTerraria docs/FIGHTERS_3D.md, "Nana: implementación". */
/* v2.9 (agent:w1-sounds): minor 9 = the sound channel (block "sounds (v2.9)" at the end). The minor numbers 6..10 were
 * handed out to five pieces built in parallel (hit-bridge 6, collision 7, nana 8, sounds 9, effects 10); a host finds
 * each feature by its exports, not by this number. */
/* v2.11 (agent:w1-modes): minor 11 = mtb_set_match and mtb_read_slot_match, the damage modes (block at the end). */
/* v2.12 (agent:engine-fire-bugs): minor 12 = the engine fire fixes (core/fire_src.py) and mtb_fire_fixes (block at the end). */
/* v2.16 (agent:engine-resid3): minor 16 = mtb_set_start_lock, mtb_resid3_fixes and the game fixes of
 * core/resid3_src.py (block at the end). MeleeTerraria docs/ENGINE_RESIDUALS_3.md. */
/* wave-1 integration (agent:integrator, docs/INTEGRATION_WAVE1.md): pieces 6 (hit bridge), 7 (collision), 8 (nana),
 * 9 (sounds), 10 (effects), 11 (damage modes) and 12 (engine fire fixes) in one DLL: minor 16. */
/* v2.19 (agent:grapple-links): minor 19 = mtb_read_accessory_pose, mtb_count_item_links, mtb_read_link_pose (block
 * "accessory and chain links (v2.19)" at the end). 17 is left alone (unexplained gap), 18 is agent:rng-fidelity's. */
/* v2.24 (agent:match-end): minor 24 = mtb_read_slot_stats (block "match statistics (v2.24)" at the end). 17 is left
 * alone, 18 rng, 19 grapple, 20 items, 21 draw state, 22 bridge dummies, 23 left for agent:engine-details. */
/* integration 2 (agent:integ2, MeleeTerraria docs/INTEGRATION_2.md): ONE DLL with the pieces 14 (Slippi rules), 7 (collision
 * attempt 4), 19 (grapple), 20 (Peach items), 21 (draw state), 22 (hit bridge for the CPU dummies), 23 (engine details),
 * 24 (match statistics), 25 (host view / off-screen) and 26 (teams: agent:codex-teams' private 22, renumbered here, block
 * "teams (v2.26)" at the end). 15 (state hash) and 18 (RNG fidelity) are NOT in this DLL. Every export is additive and found
 * by name; this number is the highest minor carried. */
/* v2.40 (grok-unify-native-healing-wof-camera): one bridge carries healing v1,
 * the corrected WOF queue, and external camera ABI 1. Minor 40 is this union.
 * It does not reuse 34, 35, 36, 37, or a personal 38. MTB_VERSION stays 2.
 * Hosts that accept reserved0 >= their own minor keep working. Layouts of the
 * legacy structs are unchanged. */
/* v2.42 (agent:d2-contact-u06): minor 42 = the contact feedback seam (block "contact feedback (v2.42)" at the end):
 * mtb_notify_contact, mtb_read_contact_stats, mtb_set_contact_slots. Additive; every layout above is unchanged. */
/* v2.43 (agent:u07-air-jumps): minor 43 = mtb_set_air_jump_refill (tail of this file). Additive.
 * v2.44 (agent:d2b-grabs): minor 44 = NPC grabs through a phantom victim and the body block (block "NPC grabs, phantom
 * victim and body block (v2.44)" at the end): mtb_phantom_create / mtb_phantom_park / mtb_grab_phantom / mtb_read_grab /
 * mtb_set_bodies / mtb_read_bodies / mtb_read_grab_stats. Additive; every layout above is unchanged. */
/* v2.45 (agent:d2e-native): minor 45 = block "d2e-native (v2.45)" at the end. Additive.
 * v2.46 (agent:d2c-swallow): minor 46 = swallows, Kirby's copy, the hats' preload, the bury and the heal with amounts
 * (block "d2c-swallow (v2.46)" at the end): mtb_set_swallow_copy / mtb_kirby_preload_copies / mtb_bury_phantom /
 * mtb_queue_heal / mtb_read_swallow_stats, and MTB_GRAB_FLAG_SWALLOW in MtbGrab.flags. Additive; every layout above is
 * unchanged.
 * v2.47 (agent:d2d-reflect): minor 47 = reflectors, absorbers and counters against the host's projectiles and hits (block
 * "d2d-reflect (v2.47)" at the end): mtb_read_deflect / mtb_test_deflect / mtb_notify_deflect / mtb_read_deflect_stats /
 * mtb_set_victim_feedback. Additive; every layout above is unchanged.
 * v2.48 (agent:ans-camera): minor 48 = the phantom victim of v2.44 (mtb_grab.c) never touches the camera: the follow point
 * of mtb_set_camera_follow (slot -1, the mean of every main fighter) skips it, mtbi_render_visibility gives it no onscreen
 * or offscreen bit (no camera fit, no magnifier, no off-screen damage) and its camera box is kept inactive and
 * force_inactive (never framed by the match camera, Camera_8002928C) from its park on. No export and no layout change; a
 * step without a phantom is identical to v2.47.
 * v2.49 (agent:ans-camera): minor 49 = mtb_spawn_ko_effect, Melee's blast-zone explosion without a death (block "ko effect
 * (v2.49)" at the end). Additive; nothing runs until a host calls it.
 * v2.49 batch (agent:native-v249, MeleeTerraria rows 115, 63, 91, 18; block "native-v249 (v2.49)" at the end): the KO
 * explosion runs on its own random seed and particle lists (Melee's RNG never moves), several phantom victims in any free
 * engine-only slot 4..5 (MTB_ENGINE_SLOTS), Nana's grab takes a phantom (MTB_GRAB_FLAG_SUB, mtb_read_grab_sub), a host hit on a
 * raised Guard shield records Melee's shield damage and shieldstun (MTB_HIF_SHIELD_ONLY, MtbHitStats.shield_recorded).
 * Additive: every layout above is unchanged (MtbHitStats.reserved is named shield_recorded; a v2.48 host read 0 there).
 * v2.50 (agent:phantoms-unlimited, task phantoms-unlimited phase 1; block "phantoms-unlimited (v2.50)" at the end): the phantom
 * victims leave player_slots: an engine pool of Sandbags outside every slot (handles MTB_PHANTOM_HANDLE_BASE + i), the CPU target
 * search never picks one, a logical bury that holds no fighter (MTB_BURY_FLAG_LOGICAL, mtb_read_buries, mtb_bury_release), and
 * the queues apply in a canonical order (apply_frame, owner slot, sub, seq).
 * This combined v2.50 also adds mtb_set_camera_subjects (camera-dead-focus): host-controlled exclusion of real fighters
 * from framing and follow, with rebase. Every layout above is unchanged.
 * v2.50 r4 (block "hits on Nana (v2.50 r4)" at the end): MtbIncomingHit.victim_sub 1 = the slot's Nana, mtb_read_hurtboxes_sub,
 * mtb_read_hit_stats_sub. Additive: the minor stays 50, a host finds it by the two exports; without a sub 1 hit nothing changes. */
#define MTB_VERSION_MINOR 50u
#define MTB_UNITS_ID 1u       /* Melee units, +Y up, 60 Hz frames */
#define MTB_MAX_VERTS 2048    /* src/melee/mp/mplib.c:79-81 */
#define MTB_MAX_LINES 1536
#define MTB_LINE_INTS 8       /* int32 per line in mtb_load_collision */
#define MTB_CHAR_COUNT 26     /* CharacterKind 0..25 (CKind_Playable_Count) */
#define MTB_MAX_SLOTS 4       /* player slots 0..3; slot i reads pad port i */
#define MTB_ENGINE_SLOTS 6    /* v2.49: Melee's player slots (pl/player.c player_slots[Gm_Player_NumMax]); 4..5 are engine-only
                               * (no pad port, no host slot): only the phantom victims of the block "native-v249 (v2.49)" live there */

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

/* v2.25: the host owns its visible rectangle and the rendered fighter bounds.
 * Fixed 128 B, little endian, engine units, Y up. Mode 0 keeps the original rules;
 * mode 1 uses the host rectangle; mode 2 suppresses off-screen bubbles/damage.
 * A box is the visible body mesh AABB (items excluded), sampled at pos_x/pos_y.
 * Between renders it follows cur_pos; contact with the view edge is visible.
 * Missing boxes are visible (never charge damage for missing renderer data).
 * Reset/create clears this input; resend after each creation and viewport change.
 * Both exports return the CURRENT eligible off-screen mask, or a negative error.
 * No counters, RNG, damage amount, damage cap or timing are changed. */
typedef struct MtbHostBox {
    float left, right, bottom, top, pos_x, pos_y;
} MtbHostBox;
typedef struct MtbHostView {
    uint32_t size, mode, valid_mask, reserved;
    float left, right, bottom, top;
    MtbHostBox boxes[4];
} MtbHostView;
MTB_API int32_t mtb_set_host_view(const MtbHostView* view);
MTB_API int32_t mtb_read_host_offscreen(void);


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

/* ==== hit bridge (v2.6) ==== agent:w1-hit-bridge, MeleeTerraria docs/HIT_BRIDGE.md (last section: the implementation), designs
 * docs/HIT_BRIDGE_v2.md section 3 (direction A) and docs/HIT_BRIDGE.md section 4 (direction B, one fighter).
 * Additive: nothing above changes meaning, MTB_VERSION stays 2, MTB_VERSION_MINOR 6. A host finds the bridge by the
 * exports mtb_read_hitboxes / mtb_read_item_hitboxes / mtb_apply_hit / mtb_read_hit_stats; every struct carries its
 * size (and MtbIncomingHit its magic, version and units), checked on both sides.
 *
 * Direction A (Melee -> host), PURE reads: the live hit capsules of a fighter (x914[0..3], index 4 = the thrown
 * hitbox x1064) or of items (x5D4_hitboxes[0..3]), after the last step. They write nothing of the game, and since
 * attempt 2 not one byte of rollback state either (the scratch victim of npc_kb is on the stack). `activation`
 * numbers the activations of one (owner, hit group): it changes when the game clears the group's victim list on
 * activation (ftColl_800768A0 / ftColl_8007B064, build tag hitacc) or when the group goes from no live capsule to a
 * live one between two steps. One hit per (owner, group, activation, target) is the game's own rule (lbColl_80008688
 * type 0 keeps a victim until the list is cleared). npc_kb is Melee's knockback (ftColl_80079AB0, the DLL's compiled
 * formula) against a victim of weight 100 at 0 % before the hit (so the count term is this hit's damage, as in
 * ftColl_8007A06C where percentTemp already holds it), attack ratio of the owner, defense 1.
 *
 * Direction B (host -> Melee): mtb_apply_hit only QUEUES. Inside the step, right before the game's own
 * ftColl_8007AB48(gobj) in Fighter_procAttackColl (ft/fighter.c; that proc first calls ftColl_800765E0, which empties
 * the damage log, so the log is per victim and per frame), the drain hands each queued hit of THAT victim to
 * ftColl_80077C60 -- the game's item-vs-fighter hit -- with a synthetic ownerless item from a pool of
 * MTB_HIT_POOL. The game then does the rest exactly as for an item: percentTemp, the damage log entry, knockback, the
 * damage state, hitstun, hitlag (Fighter_procCollResolve). Shield up (x221B_b0): the hit is absorbed and dropped
 * (no shield damage yet). Intangible (x1988/x198C == 2, or no non-intangible hurtbox): dropped. Invincible: the
 * game's own no-damage handling. The log is full (20): dropped. Everything dropped is counted in MtbHitStats.
 * Without the build tag hitacc (MTB_GAME_FMA=0) there is no drain: mtb_apply_hit returns MTB_E_UNSUPPORTED.
 * Rollback (N7) and several victims per frame from one queue are documented in HIT_BRIDGE.md: the queue lives in the
 * rollback statics, is drained per victim, and a re-simulation from an older snapshot does NOT replay host hits. */
#define MTB_HITBRIDGE_VERSION 1u
#define MTB_HIT_MAGIC 0x4842544Du /* the bytes 'M' 'T' 'B' 'H' */
#define MTB_E_HIT (-61)        /* v2.6: bad MtbIncomingHit (magic, version, size, units, a field out of range / not finite) */
#define MTB_E_HIT_LATE (-62)   /* v2.6: apply_frame is a step that already ran */
#define MTB_E_HIT_QUEUE (-63)  /* v2.6: the queue (MTB_HIT_QUEUE_MAX) is full */
#define MTB_HIT_QUEUE_MAX 32
#define MTB_HIT_POOL 20        /* = ARRAY_SIZE(dmg_log0) (ft/ftcoll.c) */
#define MTB_HIT_MAX_AHEAD 4    /* apply_frame may be at most this many steps after the next one */
#define MTB_HIT_ALL_ITEMS 0xFFFFFFFFu /* mtb_read_item_hitboxes: every item */
#define MTB_HB_FIGHTER 0
#define MTB_HB_ITEM 1
/* MtbHitbox.flags */
#define MTB_HBF_AERIAL 0x1u    /* x40_b2: hits a victim in the air */
#define MTB_HBF_GROUNDED 0x2u  /* x40_b3: hits a victim on the ground */
#define MTB_HBF_FIGHTERS 0x4u  /* x42_b5: may hit fighters at all */
#define MTB_HBF_GRAB_ONLY 0x8u /* fighter: hit_grabbed_victim_only (+0x134 bit); item: x42_b6 */
#define MTB_HBF_CATCH 0x10u    /* element == HitElement_Catch (a grab box) */
#define MTB_HBF_INERT 0x20u    /* element == HitElement_Inert */
#define MTB_HBF_NEW 0x40u      /* state == HitCapsule_Unk2: first frame, x58 == x4C */
#define MTB_HBF_THROWN 0x80u   /* the thrown hitbox x1064 */
/* MtbIncomingHit.flags (informational, for the stats and the host's log) */
#define MTB_HIF_PROJECTILE 0x1u
#define MTB_HIF_CONTACT 0x2u
#define MTB_HIF_ENVIRONMENT 0x4u
#define MTB_HIF_SHIELD_ONLY 0x8u /* v2.49 (native-v249, row 18): offered only because the victim's shield is up: see that block */

typedef struct MtbHitbox {
    uint32_t size;            /*   0 sizeof(MtbHitbox) = 128 */
    int32_t owner_kind;       /*   4 MTB_HB_FIGHTER / MTB_HB_ITEM */
    int32_t owner_slot;       /*   8 fighter: its slot; item: slot of ip->owner when a fighter (MtbItemState rule), else -1 */
    uint32_t item_uid;        /*  12 item: MtbItemState.uid; fighter: 0 */
    int32_t index;            /*  16 0..3 = x914[i] / x5D4_hitboxes[i]; 4 = x1064_thrownHitbox */
    int32_t state;            /*  20 HitCapsuleState (1 Enabled, 2 first frame, 3 live) */
    uint32_t group;           /*  24 x4 (hit group) */
    uint32_t activation;      /*  28 activation number of (owner, group) -- see above */
    float damage;             /*  32 damage (staled, as the game hands it to percentTemp) */
    float radius;             /*  36 effective radius, Melee units (lbColl_8000805C: scale, or scale * owner scale) */
    int32_t kb_angle;         /*  40 */
    uint32_t kb_growth;       /*  44 x24 */
    uint32_t set_kb;          /*  48 x28 (weight-set knockback) */
    uint32_t base_kb;         /*  52 x2C */
    uint32_t element;         /*  56 HitElement */
    int32_t shield_damage;    /*  60 x34 */
    uint32_t flags;           /*  64 MTB_HBF_* */
    uint32_t unk_count;       /*  68 unk_count (the integer the knockback count term uses) */
    float pos[3];             /*  72 x4C: position this frame */
    float prev[3];            /*  84 x58: position the frame before (the swept capsule is prev -> pos) */
    float npc_kb;             /*  96 knockback, Melee units (see above) */
    float npc_launch_speed;   /* 100 npc_kb * p_ftCommonData->x100: launch speed, Melee units per frame */
    uint32_t attack_id;       /* 104 fp->x2068_attackID / ip->xD88_attackID */
    uint32_t attack_instance; /* 108 fp->x206C_attack_instance / ip->xD8C_attack_instance */
    uint32_t victims;         /* 112 non-NULL entries of victims_1 (the engine's own victims) */
    uint32_t frame;           /* 116 steps since the fighters were created (MtbFighterState.frame) */
    uint32_t reserved[2];     /* 120 0 */
} MtbHitbox;

typedef struct MtbIncomingHit {
    uint32_t magic;           /*  0 MTB_HIT_MAGIC */
    uint32_t version;         /*  4 MTB_HITBRIDGE_VERSION */
    uint32_t size;            /*  8 sizeof(MtbIncomingHit) = 96 */
    uint32_t units_id;        /* 12 MTB_UNITS_ID */
    uint32_t apply_frame;     /* 16 the step that applies it: MtbFighterState.frame of the last read (= the next step) */
    int32_t victim_slot;      /* 20 0..3 */
    int32_t victim_sub;       /* 24 0 = the main fighter; 1 = its Nana (v2.50 r4; MTB_E_HIT in a DLL without mtb_read_hurtboxes_sub) */
    float damage;             /* 28 percent the hit adds (the host's normalized curve), (0, 500] */
    int32_t kb_angle;         /* 32 0..360, or 361 (Sakurai angle) */
    uint32_t kb_growth;       /* 36 0..500 */
    uint32_t set_kb;          /* 40 0..500 */
    uint32_t base_kb;         /* 44 0..500 */
    uint32_t element;         /* 48 HitElement: Normal, Fire or Electric only */
    int32_t hurt_height;      /* 52 -1: the hurtbox nearest to src; 0 low, 1 mid, 2 high: one of that height if any */
    float src_x, src_y;       /* 56 the attacker's position, Melee units (direction and contact point) */
    float src_vel_x, src_vel_y; /* 64 the attacker's velocity, Melee units per frame (ftColl_8007A06C case 2) */
    uint32_t flags;           /* 72 MTB_HIF_* */
    uint32_t source_kind;     /* 76 host-defined (MeleeTerraria: 1 NPC, 2 projectile, 3 other) */
    int32_t source_index;     /* 80 host-defined (whoAmI) */
    uint32_t source_gen;      /* 84 host-defined (projectile identity...) */
    uint32_t seq;             /* 88 host sequence number; same frame and victim: drained in queue order */
    uint32_t reserved;        /* 92 0 */
} MtbIncomingHit;

typedef struct MtbHitStats {
    uint32_t size;            /*  0 sizeof(MtbHitStats) = 64. IN: the caller's buffer size (must be 64) */
    uint32_t frame;           /*  4 steps since the fighters were created */
    uint32_t queued;          /*  8 hits accepted by mtb_apply_hit */
    uint32_t applied;         /* 12 hits that entered the damage log (percentTemp, knockback...) */
    uint32_t shielded;        /* 16 absorbed by a raised shield, dropped */
    uint32_t intangible;      /* 20 the victim was intangible, dropped */
    uint32_t invincible;      /* 24 handed to the game, which logged no damage (invincible victim / hurtbox) */
    uint32_t log_full;        /* 28 the damage log (20) or the pool was full, dropped */
    uint32_t expired;         /* 32 its step ran without draining it (no attack-collision proc for the victim), dropped */
    uint32_t refused;         /* 36 mtb_apply_hit errors (bad, late, queue full) */
    uint32_t pending;         /* 40 hits in the queue now */
    float item_dir_threshold; /* 44 it_804D6D28->x78_float (case 2 direction: |vel.x| below it -> by position) */
    float tip_threshold;      /* 48 p_ftCommonData->x7A8 (coll_distance below it -> phantom hit) */
    float kb_to_speed;        /* 52 p_ftCommonData->x100 */
    uint32_t last_applied_frame; /* 56 */
    uint32_t shield_recorded; /* 60 v2.49: MTB_HIF_SHIELD_ONLY hits recorded on a raised Guard shield (also counted in
                               *    "shielded"); 0 before v2.49 (this was "reserved") */
} MtbHitStats;

MTB_ASSERT_SIZE(MtbHitbox, 128);
MTB_ASSERT_OFF(MtbHitbox, owner_kind, 4);
MTB_ASSERT_OFF(MtbHitbox, item_uid, 12);
MTB_ASSERT_OFF(MtbHitbox, activation, 28);
MTB_ASSERT_OFF(MtbHitbox, damage, 32);
MTB_ASSERT_OFF(MtbHitbox, kb_angle, 40);
MTB_ASSERT_OFF(MtbHitbox, flags, 64);
MTB_ASSERT_OFF(MtbHitbox, pos, 72);
MTB_ASSERT_OFF(MtbHitbox, prev, 84);
MTB_ASSERT_OFF(MtbHitbox, npc_kb, 96);
MTB_ASSERT_OFF(MtbHitbox, victims, 112);
MTB_ASSERT_OFF(MtbHitbox, reserved, 120);
MTB_ASSERT_SIZE(MtbIncomingHit, 96);
MTB_ASSERT_OFF(MtbIncomingHit, apply_frame, 16);
MTB_ASSERT_OFF(MtbIncomingHit, damage, 28);
MTB_ASSERT_OFF(MtbIncomingHit, hurt_height, 52);
MTB_ASSERT_OFF(MtbIncomingHit, src_x, 56);
MTB_ASSERT_OFF(MtbIncomingHit, src_vel_x, 64);
MTB_ASSERT_OFF(MtbIncomingHit, flags, 72);
MTB_ASSERT_OFF(MtbIncomingHit, seq, 88);
MTB_ASSERT_SIZE(MtbHitStats, 64);
MTB_ASSERT_OFF(MtbHitStats, refused, 36);
MTB_ASSERT_OFF(MtbHitStats, item_dir_threshold, 44);
MTB_ASSERT_OFF(MtbHitStats, last_applied_frame, 56);

/* Live hit capsules of slot's main fighter: returns how many (>= 0); copies up to cap. out NULL or cap 0 only counts.
 * MTB_E_SLOT, MTB_E_STATE (no fighters yet; also 0 if the slot is empty). PURE. */
MTB_API int32_t mtb_read_hitboxes(int32_t slot, MtbHitbox* out, int32_t cap);
/* Live hit capsules of the item with MtbItemState.uid == uid, or of every item (MTB_HIT_ALL_ITEMS), in item-list
 * order. Same return rule. PURE. */
MTB_API int32_t mtb_read_item_hitboxes(uint32_t uid, MtbHitbox* out, int32_t cap);
/* Queues one hit for the step apply_frame. MTB_OK, or MTB_E_ARG (NULL), MTB_E_HIT, MTB_E_HIT_LATE, MTB_E_HIT_QUEUE,
 * MTB_E_NO_FIGHTER (no such fighter), MTB_E_UNSUPPORTED (a build without the tag hitacc), MTB_E_FAULTED. */
MTB_API int32_t mtb_apply_hit(const MtbIncomingHit* hit);
/* Counters since the fighters were created. out->size must be sizeof(MtbHitStats), else MTB_E_ARG. */
MTB_API int32_t mtb_read_hit_stats(MtbHitStats* out);

/* ==== collision (v2.7) ==== (agent:w1-collision, MeleeTerraria docs/COLLISION_MELEE.md "Implementacion")
 * mtb_load_collision_ex: the verts and lines of mtb_load_collision (MTB_LINE_INTS int32 per line, indices into the
 * caller's arrays) plus the joints of the game's MapCollData: up to MTB_MAX_JOINTS CollJoints, each with a vertex
 * range, a line sub-range per group and a box. The lines are NOT re-sorted: the caller sends them in the order its
 * ranges describe (grouped by kind: floor, ceiling, right wall, left wall; inside a group, joint by joint), so a caller
 * line index IS the game's line index (MtbFighterState.floor_line is that index).
 * group_ranges: NULL, or 10 int32 = {start, count} of Floor, Ceiling, RightWall, LeftWall, Dynamic (MapCollData.ranges).
 * NULL derives each as the union of the joints' sub-ranges. Every check runs before anything is written; a failure is
 * MTB_E_ARG and installs nothing:
 *   - nverts 2..MTB_MAX_VERTS, nlines 1..MTB_MAX_LINES, njoints 1..MTB_MAX_JOINTS, every vertex finite;
 *   - each line as in mtb_load_collision (vertex indices, exactly one kind bit plus only PLATFORM/LEDGE, material
 *     0..65535), and prev_id1/next_id1 = -1 (reserved in this version);
 *   - next_id0 and prev_id0 are injective (no line is the next, or the prev, of two lines) and following either
 *     through lines of one kind never comes back (mpIsland_8005A728 and the floor/ceiling walkers would loop);
 *   - each joint: reserved[] = 0; a vertex range inside [0, nverts), disjoint from the other joints' ranges; a finite
 *     box with left <= right and bottom <= top; per group a sub-range inside [0, nlines);
 *   - every line belongs to exactly one joint sub-range, of the group of its kind bit (Dynamic must be empty in this
 *     version); both its vertices are inside that joint's vertex range (mpJointFromLine reads v0 only, mplib.c
 *     5229-5236) and inside that joint's box (the queries skip a joint whose box misses theirs);
 *   - per group the joints' sub-ranges are one contiguous block, equal to group_ranges when given. A line outside its
 *     group's global range gets no CollLine.flags from mpLibLoad (mplib.c 955-1000) and would not exist for the joint
 *     queries (mplib.c 2348-2356): the union is checked, never trusted.
 * Errors: MTB_E_STATE before mtb_init, MTB_E_ARG as above, MTB_E_ARENA if the one-time buffers do not fit.
 * Live reload (after mtb_create_fighters): since v2.7, for this call AND for mtb_load_collision, the line indices that
 * the fighters and items hold are carried over to the new collision: CollData floor / walls / ceiling / floor_skip /
 * ledge ids, Fighter.x213C, the ledge of a cliff action and the floor of a bury action. Each goes to the line of the same
 * kind with the same end points (bit for bit); else a floor goes to the collinear floor of the same kind under the
 * fighter's ECB bottom (within the walkers' 0.1 u); else (attempt 2) to a DISABLED copy of the old line, appended after
 * the caller's lines and outside every group range: the state Melee is in when a stage disables a line under a
 * fighter. mpLib_80054ED8 says no, so the fighter's own collision drops it to the air on its next step, while code that
 * reads the index without checking (ftCommon_8007DD7C -> mpLineGetNext, ftcommon.c 757-777) still finds a real line;
 * -1 there crashed with two fighters. Also the links of hookshots, grapples, chains, yo-yos and the Ice Climbers'
 * string (ItemLink, p_link 10: CollData and x1CC), and the other line indices items keep (Item.xC30, the line an arrow
 * or a needle is stuck in, Ho-Oh's). Up to 96 copies per reload, if the caller leaves room under
 * MTB_MAX_LINES / MTB_MAX_VERTS (two vertices each); without room an index becomes -1. MtbFighterState.floor_line
 * reads -1 on a copy. joint_id_skip / joint_id_only past the new joint count become -1. A reload that shrinks the
 * line count can no longer leave an index past it, which mpLib_80054ED8 answers with an endless loop (mplib.c
 * 4554-4557): besides, during live play the installed line count never shrinks (a smaller collision is padded with
 * disabled filler lines up to the previous count), so even an index this remap does not know stays a real line.
 * Arena: the buffers are allocated once, for the maximums, by the first call; mpLibLoad's per-chain island blocks are
 * replayed (osalloc.c REC_MAX), so reloads stop growing the arena at the largest collision seen.
 * Attempt 3: a fighter on the ground whose floor became a disabled copy (or -1) runs its own collision callback
 * (Fighter.coll_cb, what Fighter_procMap runs) right after the reload, so the game's per-action "floor lost" code
 * (ft_80084104 -> ftCo_Fall_Enter, or the action's own ground-to-air switch) happens before the next step's input:
 * an input that would enter a ground action on a floor that is no longer enabled hit HSD_ASSERT in
 * ftCommon_8007D6A4 (ftcommon.c 576-579, MTB_E_PANIC). The air/ground fixed-point loops of mpcoll.c are capped in
 * the DLL's copy (core/coll_src.py): a body jammed in a tiny tile cavity no longer spins forever.
 * Version: MTB_VERSION stays 2 (additive); MTB_VERSION_MINOR 7. A host finds it by the export. */
#define MTB_MAX_JOINTS 256 /* src/melee/mp/mplib.c:81 */
/* attempt 3: room mtb_load_collision_ex keeps for the disabled copies of a live reload (one line and two vertices
 * each). A caller with more than MTB_MAX_LINES - MTB_COLL_RESERVE_LINES lines or MTB_MAX_VERTS - 2 * that vertices
 * is refused with MTB_E_ARG. mtb_load_collision (v1) keeps accepting up to MTB_MAX_LINES: on a live reload without
 * room an index it cannot carry becomes -1 (and a grounded fighter on it goes through its collision at once). */
#define MTB_COLL_RESERVE_LINES 96
#define MTB_GROUP_FLOOR 0
#define MTB_GROUP_CEILING 1
#define MTB_GROUP_RIGHTWALL 2
#define MTB_GROUP_LEFTWALL 3
#define MTB_GROUP_DYNAMIC 4
#define MTB_GROUP_COUNT 5
typedef struct MtbCollJoint {
    int32_t vtx_start;                    /*  0 MapJoint.vtx_start (caller vertex index) */
    int32_t vtx_count;                    /*  4 MapJoint.vtx_count */
    int32_t line_start[MTB_GROUP_COUNT];  /*  8 MapJoint.ranges[g].start, per MTB_GROUP_* (caller line index) */
    int32_t line_count[MTB_GROUP_COUNT];  /* 28 MapJoint.ranges[g].count */
    float left, bottom, right, top;       /* 48 MapJoint.*_bound, Melee units */
    int32_t reserved[2];                  /* 64 must be 0 */
} MtbCollJoint;
MTB_ASSERT_SIZE(MtbCollJoint, 72);
MTB_ASSERT_OFF(MtbCollJoint, line_start, 8);
MTB_ASSERT_OFF(MtbCollJoint, line_count, 28);
MTB_ASSERT_OFF(MtbCollJoint, left, 48);
MTB_ASSERT_OFF(MtbCollJoint, top, 60);
MTB_ASSERT_OFF(MtbCollJoint, reserved, 64);
MTB_API int32_t mtb_load_collision_ex(const float* verts, int32_t nverts, const int32_t* lines, int32_t nlines,
                                      const MtbCollJoint* joints, int32_t njoints, const int32_t* group_ranges);
/* attempt 3 (diagnostics, pure read): counters of the collision piece since mtb_init, written to out[0..n) in this
 * order (MTB_CSTAT_*); returns how many exist (>= 0). Never changes anything. */
#define MTB_CSTAT_SQUEEZE_MAX_AIR 0      /* deepest mpColl_80046904 loop (passes beyond the first) */
#define MTB_CSTAT_SQUEEZE_MAX_GROUND 1   /* deepest mpColl_8004ACE4 loop */
#define MTB_CSTAT_SQUEEZE_CAPPED_AIR 2   /* loops stopped by the cap (core/coll_src.py) */
#define MTB_CSTAT_SQUEEZE_CAPPED_GROUND 3
#define MTB_CSTAT_REMAP_KEPT 4
#define MTB_CSTAT_REMAP_MOVED 5
#define MTB_CSTAT_REMAP_DISABLED 6       /* indices carried to a disabled copy */
#define MTB_CSTAT_REMAP_LOST 7           /* indices that became -1 (no room) */
#define MTB_CSTAT_GROUND_COLLIDED 8      /* grounded fighters on a lost floor run through their collision at a reload */
#define MTB_CSTAT_GROUND_LEFT 9          /* ... and still on the ground on it afterwards */
#define MTB_CSTAT_LINES 10               /* line_count installed */
#define MTB_CSTAT_COPIES 11              /* disabled copies of the last reload */
#define MTB_CSTAT_AIR_COLLIDED 12        /* attempt 4: fighters in the air that rest on a lost floor line run through their collision */
#define MTB_CSTAT_AIR_CHANGED 13         /* ... and whose action changed because of it (a ground action sent to Fall...) */
#define MTB_CSTAT_COUNT 14
MTB_API int32_t mtb_debug_collision_stats(uint32_t* out, int32_t n);

/* ==== nana (v2.8) ==== */
/* ---- v2.8 (additive, agent:w1-nana, MeleeTerraria docs/FIGHTERS_3D.md 5.4 and "Nana: implementación"): a slot's
 * sub-fighter, the Ice Climbers' Nana ----
 * A player slot can hold two fighter entities (pl/player.c player_entity[], ordered by transformed[]):
 *   entity 0 = Player_GetEntity(slot) = Player_GetEntityAtIndex(slot, 0), the one every slot call reads;
 *   entity 1 = Player_GetEntityAtIndex(slot, 1): Nana for Ice Climbers, but ALSO the inactive form of a Zelda/Sheik slot
 *   (asleep, kind 7 or 19, is_sub_fighter == 1 as well). So the partner is entity 1 ONLY when its fp->kind is
 *   Ft_Kind_Nana (11); never is_sub_fighter alone. Anything else (Zelda/Sheik, any other fighter, Nana dead and her
 *   entity gone) has no partner: MTB_E_NO_FIGHTER.
 * Nothing above changes meaning: MTB_VERSION stays 2, MTB_VERSION_MINOR 8; a host finds this by the exports.
 * Rollback: both calls are reads (no state of their own). The draw-effects step of v2.5 already covers Nana: it walks
 * the fighters' plink and gxlink 5, where she is a fighter GObj like any other (the HUD magnifier draws entity 0 only,
 * as ifmagnify.c does). */
#define MTB_SUB_MAIN 0     /* entity 0: what mtb_read_pose(slot) / mtb_read_state_slot(slot) read */
#define MTB_SUB_PARTNER 1  /* entity 1 when it is Nana (kind 11) */
#define MTB_POSE_SRC_SUB 2 /* MtbPoseHeader.source of a partner snapshot (0 fighter, 1 item) */
#define MTB_FTKIND_NANA 11 /* Ft_Kind_Nana (ft/forward.h); Popo is 10 */
MTB_STATIC_ASSERT(MTB_POSE_SRC_SUB != MTB_POSE_SRC_FIGHTER && MTB_POSE_SRC_SUB != MTB_POSE_SRC_ITEM, "pose source ids");
MTB_ASSERT_OFF(MtbPoseHeader, source, 20); /* what a host reads to tell a partner snapshot apart */
MTB_ASSERT_OFF(MtbPoseHeader, kind, 28);
/* Same contract as mtb_read_pose: PURE (the replay goes to the DLL's private block, nothing of the game written),
 * all-or-nothing, size query with buf == NULL or cap < size (side-effect free), MTB_E_MUTATED around the whole call,
 * MTB_E_UNSUPPORTED for what the replay does not cover.
 *   sub == MTB_SUB_MAIN    : exactly mtb_read_pose(slot, what, buf, cap): the same code path, the same bytes and codes.
 *   sub == MTB_SUB_PARTNER : the snapshot of Nana, built from HER fighter: her JObj tree, her fp->parts / FtPartsVis
 *                            (each read replays the visibility on fresh private copies, so a Popo read and a Nana read in
 *                            the same frame share nothing), her own draw_flags (MTB_PH_*). Header: source =
 *                            MTB_POSE_SRC_SUB, id = slot, kind = 11, header_size 80 (MtbPoseHeaderExt: MTB_PX_PURE,
 *                            art_* = -1); model_index / n_model_joints / n_model_dobjs refer to PlNnNr.dat.
 * Errors: MTB_E_ARG (sub not 0/1, cap < 0, a bad what), MTB_E_FAULTED, MTB_E_STATE (before mtb_create_fighters),
 * MTB_E_SLOT, MTB_E_NO_FIGHTER (no partner, see above; nothing written), MTB_E_UNSUPPORTED, MTB_E_MUTATED. */
MTB_API int32_t mtb_read_pose_sub(int32_t slot, int32_t sub, uint32_t what, void* buf, int32_t cap);
/* Nana's MtbFighterState (the same 112 B, filled from her fp; char_kind = the slot's, fighter_kind = 11).
 *   sub == MTB_SUB_MAIN    : exactly mtb_read_state_slot(slot, out).
 *   sub == MTB_SUB_PARTNER : MTB_OK with exists = 1; MTB_E_NO_FIGHTER (out filled with exists = 0) without a partner;
 *                            MTB_E_STATE before mtb_create_fighters; MTB_E_SLOT; MTB_E_ARG (out NULL or sub not 0/1). */
MTB_API int32_t mtb_read_state_sub(int32_t slot, int32_t sub, MtbFighterState* out);

/* ==== sounds (v2.9) ==== agent:w1-sounds, MeleeTerraria docs/SOUNDS.md ("Implementacion").
 * Melee's own sound engine runs inside the DLL with no audio device: the game's lbaudio_ax/axdriver/synth code, the
 * port's software AX mixer (src/pc/audio.c) and its DSP-ADPCM voices, on the caller's thread, inside mtb_step.
 * - mtb_audio_init_headless(audio_root) does what Melee's boot does for sound (lbAudioAx_8002838C: ARAM, synth, the
 *   5 ms callback, aux effects, banks; lbAudioAx_80028690: main.ssm, smash2.sem, the announcer banks), reading the
 *   ENGLISH files: <audio_root>/audio/us/smash2.sem and <audio_root>/audio/us/<bank>.ssm (tools/sound_extract writes
 *   that tree from the user's own disc). The saved and the console language are set to LANG_US only while the game
 *   loads sound, and put back after (they also pick .usd/.dat files). The fighters' banks are loaded by the game's
 *   lbAudioAx_8002785C, at its place in the match start (mtb_create_fighters; or right away when the fighters
 *   already exist), with the stage the DLL plays (Final Destination). The mix is dry: no stage reverb or delay
 *   sends (pc_audio_set_reverb(false) after the game installed its aux effects).
 *   Returns MTB_OK; MTB_E_STATE before mtb_init or when the sound channel is already on (or failed: mtb_reset);
 *   MTB_E_ARG for a NULL/empty/too long root; MTB_E_FILES when a boot file is missing under <root>/audio/us/;
 *   MTB_E_AUDIO when a load stalls (a file vanished or is not a sound bank): the channel is then off for good until
 *   mtb_reset, the engine itself is NOT faulted. MTB_E_PANIC/MTB_E_CRASH as any guarded call.
 * - Each mtb_step / mtb_step_pads, when the channel is on: lbAudioAx_80027DF8 before HSD_GObj_RunProcs (gm_RunSimTick's
 *   order), then after the procs 3, 3 or 4 AX frames of 5 ms (a Bresenham count of 10 per 3 steps from 0 at init:
 *   1600 samples every 3 steps = 32000 Hz at 60 steps/s); each runs the synth's 5 ms callback (HSD_SynthCallback ->
 *   AXDriverCallback, the .sem interpreter) and mixes. A sound the game asks for in step N starts in the first AX
 *   frame of step N (plus the waits of its .sem script). Order: pads, procs, callbacks.
 * - mtb_read_pcm: the stereo float PCM of the LAST step (interleaved L R, 32000 Hz, -1..1, the game's own volumes;
 *   the host applies its own volume on top). Returns the pairs (480, 480 or 640; 0 when the channel is off);
 *   out NULL or cap_pairs 0: only the count. Pure read, repeatable until the next step.
 * - mtb_read_pcm_since(after, out, cap, &newest): every step mixed after step `after` (MtbAudioStatus.step_serial)
 *   that the DLL still holds (the last MTB_AUDIO_RING steps), oldest first, concatenated; *newest = the serial of
 *   the last step copied (= after when nothing new). Lets a host that polls once per frame neither miss nor repeat
 *   a step when the engine stepped 0 or 2 times. A gap (newest - after > steps copied) means steps were lost.
 * - mtb_audio_events: what the last step asked of the sound engine (debug, for the oracle): every sound request
 *   (HSD_AudioSFXStartParam: id, volume, pan, track, channel, and the id the game keeps or -1) and every voice the
 *   5 ms callbacks started (HSD_SynthSFXPlayWithGroup: sample id, the callback index in the step, pitches), and every
 *   key-off the game asked for (HSD_AudioSFXKeyOffTrack: id = track; HSD_AudioSFXKeyOff: id = the kept id, result 1/0).
 *   Returns the count (out NULL: only the count; at most MTB_AUDIO_MAX_EVENTS per step, `dropped` counts the rest).
 * - State: everything the sound engine keeps is in the rollback image (the game's axdriver/synth/lbaudio_ax statics,
 *   audio.c's voices, this channel's counters and PCM ring), except ARAM (the 16 MiB buffer of aurora_aram_base,
 *   zeroed by mtb_reset) and the reverb lines audio.c takes from the host heap. mtb_reset therefore turns the channel
 *   off; call mtb_audio_init_headless again after the next mtb_init. There is no frame checkpoint yet (the DLL has
 *   none for the game either): a rollback that re-simulates from an intermediate frame needs one (docs/SOUNDS.md).
 * - Pure reads (status, pcm, events) write no game state. MTB_VERSION stays 2. */
#define MTB_AUDIO_VERSION 1u
#define MTB_AUDIO_RATE 32000
#define MTB_AUDIO_MAX_PAIRS_PER_STEP 640 /* 4 AX frames of 160 */
#define MTB_AUDIO_RING 16                /* steps of PCM the DLL keeps for mtb_read_pcm_since */
#define MTB_AUDIO_MAX_EVENTS 64          /* events kept per step */
enum { MTB_AUDIO_OFF = 0, MTB_AUDIO_ON = 1, MTB_AUDIO_FAILED = 2 };
enum { MTB_AUDIO_EV_REQUEST = 1, MTB_AUDIO_EV_VOICE = 2, MTB_AUDIO_EV_KEYOFF_TRACK = 3, MTB_AUDIO_EV_KEYOFF = 4 };

typedef struct MtbAudioStatus {
    uint32_t magic;          /*  0 MTB_MAGIC */
    uint32_t size;           /*  4 the CALLER sets sizeof(MtbAudioStatus) (64); anything else -> MTB_E_ARG, nothing written */
    int32_t state;           /*  8 MTB_AUDIO_OFF / ON / FAILED */
    int32_t error;           /* 12 the MTB_E_* of the failure (0 when none) */
    uint32_t step_serial;    /* 16 steps mixed since the init (the newest step in the PCM ring) */
    uint32_t sample_rate;    /* 20 32000 */
    uint32_t callbacks;      /* 24 5 ms AX frames run since the init */
    int32_t clock_ready;     /* 28 1: the synth's 5 ms callback is installed (HSD_SynthInit -> AXRegisterCallback) */
    uint32_t aram_alloc;     /* 32 ARAlloc's high-water mark, bytes (allocations start at 0x4000, as in aurora) */
    uint32_t aram_written;   /* 36 one past the highest ARAM byte a transfer wrote (0: no bank reached ARAM) */
    uint32_t voices_used;    /* 40 AX voices held after the last step */
    uint32_t voices_running; /* 44 of them playing */
    uint32_t requests;       /* 48 HSD_AudioSFXStartParam calls since the init */
    uint32_t rejected;       /* 52 of them answered -1 */
    uint32_t files_read;     /* 56 file reads completed (.sem, .ssm headers and sample chunks) */
    uint32_t pcm_pairs;      /* 60 pairs of the last step */
} MtbAudioStatus;
MTB_ASSERT_SIZE(MtbAudioStatus, 64);
MTB_ASSERT_OFF(MtbAudioStatus, step_serial, 16);
MTB_ASSERT_OFF(MtbAudioStatus, pcm_pairs, 60);

typedef struct MtbAudioEvent {
    uint32_t serial;   /*  0 the step (MtbAudioStatus.step_serial after it) */
    int32_t kind;      /*  4 MTB_AUDIO_EV_REQUEST (procs), _VOICE (a 5 ms callback), _KEYOFF_TRACK, _KEYOFF */
    int32_t id;        /*  8 REQUEST: the sound id (.sem script); VOICE: the sample id (.ssm entry) */
    int32_t result;    /* 12 REQUEST: what the game keeps ((vidhigh << 7) | machine, or -1); VOICE: synth node or -1 */
    int32_t callback;  /* 16 VOICE: the AX frame of the step it started in (0..3); REQUEST: -1 */
    int32_t track;     /* 20 REQUEST: track; VOICE: group */
    int32_t channel;   /* 24 REQUEST: channel; VOICE: the machine's channel (itd flag) */
    uint32_t vol;      /* 28 REQUEST: volume (0..255); VOICE: the machine's x1A */
    uint32_t vol2_pan; /* 32 REQUEST: pan; VOICE: (volume << 8) | pan */
    float pitch1;      /* 36 VOICE: 2^(x20/1200) */
    float pitch2;      /* 40 VOICE: 2^(fadetime/1200) */
    uint32_t dropped;  /* 44 events of this step not kept (same in every record) */
} MtbAudioEvent;
MTB_ASSERT_SIZE(MtbAudioEvent, 48);

MTB_API int32_t mtb_audio_init_headless(const char* audio_root);
MTB_API int32_t mtb_audio_status(MtbAudioStatus* out);
MTB_API int32_t mtb_read_pcm(float* out, int32_t cap_pairs);
MTB_API int32_t mtb_read_pcm_since(uint32_t after_serial, float* out, int32_t cap_pairs, uint32_t* newest_serial);
MTB_API int32_t mtb_audio_events(MtbAudioEvent* out, int32_t cap);
/* Additive v2.27: menu IDs use the same native banks/mixer; tick advances audio only. */
MTB_API int32_t mtb_audio_play_sound(int32_t id, int32_t track);
MTB_API int32_t mtb_audio_menu_tick(void);

/* ==== sounds, attempt 2 (v2.9) ==== agent:snd-harden, MeleeTerraria docs/SOUNDS.md ("Intento 2"). Additive: the block
 * above keeps its layout and its exports; MTB_VERSION stays 2, MTB_VERSION_MINOR 9; a host finds these two by name.
 * - Damaged files (docs/VERIFY_sounds_impl.md, R1 and R2). Every sound file is read whole and checked against what the
 *   game's loaders do with it before the game sees one byte of it (core/src/mtb_audio_check.c). A damaged, truncated,
 *   empty or oversized smash2.sem or boot bank makes mtb_audio_init_headless return MTB_E_FILES with no game code run:
 *   the channel stays OFF, MtbAudioStatus.error is MTB_E_FILES and MtbAudioInfo.why names the file and the fault (the
 *   init may be called again). A damaged fighter or stage bank stops the match-start load the same way (channel
 *   FAILED, MTB_E_FILES). Each guarded load is also bounded in polls, file reads, bytes and milliseconds, and a bank the
 *   game left out of ARAM is an error (MTB_E_AUDIO). While the channel is FAILED the game's sound requests are answered
 *   -1, which is what a DLL whose channel never started answers: the simulation is the one of a channel that is OFF.
 * - The game's sound loops nothing bounded (R3): synth.c:251 (six bank loads queued) and synth.c:471 (a bank compaction
 *   in flight) are entered only once the transfers they wait for are done, within the same bounds; a bank load (or an
 *   ARAM transfer) the game asks for outside the channel's own loads, e.g. inside a step, is refused and counted.
 * - Rollback. Everything of the channel is in the rollback image, so restoring an earlier image rewinds step_serial with
 *   it, and the steps after it are simulated again, maybe with other inputs. A host that reads with mtb_read_pcm_since
 *   would play rewound steps twice and play steps that are not confirmed yet. mtb_read_pcm_range is for that host:
 *   every step s with after < s <= min(upto, step_serial) still in the ring, oldest first, concatenated; *newest = the
 *   last serial copied (= after when nothing). An `after` at or above step_serial (a restore went back to a step the
 *   host already played) returns 0 pairs and leaves *newest = after: those steps are re-simulated, never read twice.
 *   Pass upto = the newest CONFIRMED step (step_serial minus the steps not confirmed yet) and play exactly what comes
 *   back: the audio of a confirmed step is final, a rollback can no longer change it. A new session
 *   (MtbAudioInfo.session changed: mtb_reset and a new init) starts again from after = 0. Steps older than ring_oldest
 *   are gone (MTB_AUDIO_RING steps are kept): a host that falls behind sees *newest jump. Returns the pairs; MTB_E_ARG
 *   for newest NULL, cap_pairs < 0, or out != NULL with cap_pairs < MTB_AUDIO_MAX_PAIRS_PER_STEP; 0 when the channel
 *   is not on. Pure read.
 * - mtb_audio_info: what MtbAudioStatus has no room for (the status block is 64 B and checked by size). Pure read. */
#define MTB_AUDIO_INFO_VERSION 1u
#define MTB_AUDIO_WHY_MAX 192
typedef struct MtbAudioInfo {
    uint32_t magic;          /*   0 MTB_MAGIC */
    uint32_t size;           /*   4 the CALLER sets sizeof(MtbAudioInfo) (256); anything else -> MTB_E_ARG, nothing written */
    uint32_t version;        /*   8 MTB_AUDIO_INFO_VERSION */
    int32_t state;           /*  12 MTB_AUDIO_OFF / ON / FAILED */
    int32_t error;           /*  16 the MTB_E_* of the last failure (with state OFF: an init refused its files), else 0 */
    uint32_t session;        /*  20 0 until an init succeeds (after mtb_init or mtb_reset); then an id that changes with
                                    every successful init of this process and that a rollback restore keeps */
    uint32_t step_serial;    /*  24 the newest step mixed (= MtbAudioStatus.step_serial) */
    uint32_t ring_oldest;    /*  28 the oldest serial mtb_read_pcm_range / _since can still return (0: none) */
    uint32_t files_checked;  /*  32 sound files read whole and checked by this process (a statistic) */
    uint32_t loads;          /*  36 guarded loads run in this session (boot 2, match start 1) */
    uint32_t loads_refused;  /*  40 bank loads or ARAM transfers asked for outside a guarded load, refused */
    uint32_t load_ms_max;    /*  44 the longest guarded load of this session, in ms (rounded up) */
    uint32_t load_polls_max; /*  48 the most lb_800195D0 polls one load needed */
    uint32_t load_reads_max; /*  52 the most file reads one load served */
    uint32_t reserved[2];    /*  56 0 */
    char why[MTB_AUDIO_WHY_MAX]; /* 64 the reason of `error` in English ("" when none), NUL-terminated */
} MtbAudioInfo;
MTB_ASSERT_SIZE(MtbAudioInfo, 256);
MTB_ASSERT_OFF(MtbAudioInfo, session, 20);
MTB_ASSERT_OFF(MtbAudioInfo, ring_oldest, 28);
MTB_ASSERT_OFF(MtbAudioInfo, why, 64);

MTB_API int32_t mtb_audio_info(MtbAudioInfo* out);
MTB_API int32_t mtb_read_pcm_range(uint32_t after_serial, uint32_t upto_serial, float* out, int32_t cap_pairs,
                                   uint32_t* newest_serial);


/* ==== effects (v2.10, agent:w1-effects; MeleeTerraria docs/MELEE_EFFECTS.md "Implementación") ==== */
/* Melee's particles and effect models, READ: the DLL already simulates them (efLib procs inside mtb_step) and they
 * consume the game's RNG, so a host must never re-simulate them; it draws what these calls return. Every call is a
 * PURE read (nothing of the game is written or allocated, the RNG is never called; a moved arena counter gives
 * MTB_E_MUTATED). Additive: MTB_VERSION stays 2, the minor becomes 10 (MtbAbiV2.reserved0 >= 10 has these exports);
 * a host finds them by name. Records are fixed size, pointer free, 4-byte fields; check MtbFxInfo first.
 * Implementation: core/src/mtb_fx.c (included by mtb_core.c). */
/* (integration, agent:integrator: the effects piece set the minor to 10 here; the integrated header sets it
 * once, at the top, so these two lines are gone) */
#define MTB_FX_MAGIC 0x5846544Du /* the bytes 'M' 'T' 'F' 'X' */
#define MTB_FX_VERSION 1u
#define MTB_POSE_SRC_EFFECT 3    /* mtb_read_effect_pose snapshots (MtbPoseHeader.source); integration: 3, not
                                  * the piece's 2, which Nana's MTB_POSE_SRC_SUB (v2.8) already uses */
MTB_STATIC_ASSERT(MTB_POSE_SRC_EFFECT != MTB_POSE_SRC_FIGHTER && MTB_POSE_SRC_EFFECT != MTB_POSE_SRC_ITEM &&
                  MTB_POSE_SRC_EFFECT != MTB_POSE_SRC_SUB, "pose source ids (integration)");
#define MTB_ART_EFFECT 4         /* pose v1.1 ext of an effect: art_owner_kind = bank, art_index = model */

typedef struct MtbFxInfo {
    uint32_t magic;         /*  0 MTB_FX_MAGIC */
    uint32_t version;       /*  4 MTB_FX_VERSION */
    uint32_t size;          /*  8 sizeof(MtbFxInfo) */
    uint32_t particle_size; /* 12 sizeof(MtbParticle) */
    uint32_t effect_size;   /* 16 sizeof(MtbEffect) */
    uint32_t material_size; /* 20 sizeof(MtbFxMaterial) */
    uint32_t bank_size;     /* 24 sizeof(MtbFxBank) */
    uint32_t max_ordered;   /* 28 particles one read puts in draw order (more are counted, not written) */
} MtbFxInfo;
MTB_ASSERT_SIZE(MtbFxInfo, 32);

/* MtbParticle.flags */
#define MTB_FXP_DRAWN 0x01u             /* psDispParticles draws it this frame: link 0..2, size >= FLT_EPSILON, image found */
#define MTB_FXP_EDGE_PASS 0x02u         /* drawn in the TEXEDGE pass (z test and z WRITE); else the XLU pass (no z write) */
#define MTB_FXP_APPSRT 0x04u            /* positioned by an HSD_psAppSRT: pp->rotate turns COUNTER-clockwise (else clockwise) */
#define MTB_FXP_APPSRT_TRANSLATE 0x08u  /* that AppSRT has xA2: pos = translate + local (no AppSRT rotation/scale) */
#define MTB_FXP_NO_IMAGE 0x10u          /* DispTexture, but the display finds no image (or palette): it draws nothing */
#define MTB_FXP_POINT 0x20u             /* DispPoint: a GX point (or line with Trail) of size pixels on the GameCube */
#define MTB_FXP_TORNADO_NOGEN 0x40u     /* Tornado without a generator: prev = pos - vel (the display would read NULL) */

/* One particle, in the order psDispParticles reaches it (TEXEDGE pass, then XLU pass; gx link 7 = links 0 and 2, then
 * gx link 8 = link 1; particleSort's buckets, computed on the side; links 3..15 last, never drawn).
 * Geometry (psDispSub / psDispSubAppSRT): the quad has corners c - P, c - Q, c + P, c + Q (Trail: the first and last at
 * prev instead of c), P = (s_x, s_y) and Q = (s_x, -s_y) in the view plane (s_x = size * scale[0], s_y = size * scale[1];
 * without AppSRT the scales are 1), rotated by the angle: rotate, or with Trail/DirVec the direction of pos - prev in
 * screen space (+ rotate with DirVec); see MTB_FXP_APPSRT for its sign. Texture coordinates: HSD_PSDisp_8040C340 from
 * index ((kind >> 16) & 0xC) for the four corners; MirrorS/T double them with mirror wrap (and MirrorT adds 1 to t).
 * Colour (psdisptev.c): prim/env/mat/amb as the display computes them (interpolations done). */
typedef struct MtbParticle {
    float pos[3];      /*   0 world position of the centre, Melee units (AppSRT applied) */
    float prev[3];     /*  12 the same point one step back: pos - vel, or the tornado's last position, same transform */
    float size;        /*  24 pp->size: half extent of the quad */
    float scale[2];    /*  28 AppSRT x94 / x98 (column lengths of its matrix); 1, 1 without AppSRT */
    float rotate;      /*  36 pp->rotate, radians */
    float trail;       /*  40 pp->trail (the alpha factor of a Trail's tail) */
    uint32_t kind;     /*  44 pp->kind as the display sees it (PrimEnv cleared where psSetupTev clears it) */
    uint32_t prim;     /*  48 RGBA8 (byte 0 = R): getColorPrimEnv's primitive colour */
    uint32_t env;      /*  52 RGBA8: its environment colour */
    uint32_t mat;      /*  56 RGBA8: getColorMatAmb's material colour (DispLighting) */
    uint32_t amb;      /*  60 RGBA8: its ambient colour */
    uint32_t tex;      /*  64 bank | tex_group << 8 | pose << 16 | palette << 24 (palette 0xFF: none). bank = the efAsync
                        *     bank index (MtbFxBank.index: 0 EfCoData, 1 EfMrData...); 0x40 = the stage's bank */
    uint32_t acmp;     /*  68 aCmpMode | ref0 << 8 | ref1 << 16 | linkNo << 24 (GXSetAlphaCompare(mode >> 3 & 7, ref0,
                        *     mode >> 6 & 3, mode & 7, ref1), refs interpolated) */
    uint32_t flags;    /*  72 MTB_FXP_* */
    uint32_t life;     /*  76 frames left */
    uint32_t order;    /*  80 index in the draw order (= the record's index) */
    uint32_t idnum;    /*  84 the family id (its generator's idnum) */
    uint32_t tex_fmt;  /*  88 GXTexFmt of its texture group (0xFFFFFFFF: none) */
    uint32_t tex_wh;   /*  92 width | height << 16 of that group */
    uint32_t uid;      /*  96 the particle's address: stable while it lives (reused after it dies) */
    uint32_t reserved; /* 100 0 */
} MtbParticle;
MTB_ASSERT_SIZE(MtbParticle, 104);
MTB_ASSERT_OFF(MtbParticle, kind, 44);
MTB_ASSERT_OFF(MtbParticle, tex, 64);
MTB_ASSERT_OFF(MtbParticle, uid, 96);

/* MtbEffect.flags */
#define MTB_FXE_ROOT_HIDDEN 0x1u /* the root joint has JOBJ_HIDDEN */
#define MTB_FXE_ATTACHED 0x2u    /* EF_Effect.attach_jobj (follows a joint) */
#define MTB_FXE_ASYNC 0x4u       /* EF_Effect.is_async */

/* One effect model (efLib_Create: GObj class 8 in p_link 11/12 with an EF_Effect). bank/model identify the
 * EF_EffectDesc it was loaded from (the converter's Ef<bank file>/m<model>.mtbm); -1 when it has no geometry. */
typedef struct MtbEffect {
    uint32_t uid;        /*  0 the effect GObj's address: the handle of mtb_read_effect_pose / _material */
    int32_t bank;        /*  4 efAsync bank index, -1 unknown */
    int32_t model;       /*  8 index in that bank's eff*DataTable, -1 unknown */
    int32_t owner_slot;  /* 12 the fighter slot of EF_Effect.parent_gobj, -1 none */
    uint32_t lifetime;   /* 16 EF_Effect.lifetime (frames left + 1; 0 = no limit) */
    uint32_t state;      /* 20 EF_Effect.state_flags */
    uint32_t links;      /* 24 p_link | gx_link << 8 | render_priority << 16 */
    uint32_t order;      /* 28 gx_link << 16 | position in that gx link's draw list */
    uint32_t flags;      /* 32 MTB_FXE_* */
    uint32_t reserved;   /* 36 0 */
} MtbEffect;
MTB_ASSERT_SIZE(MtbEffect, 40);
MTB_ASSERT_OFF(MtbEffect, order, 28);

#define MTB_FX_MAXTEX 2
#define MTB_FXT_IMAGE 0x1u /* image_hash is valid */
/* One TObj of a material, as MatAnim left it this frame. */
typedef struct MtbFxTex {
    uint32_t image_hash; /*  0 FNV-1a 32 over the GX image bytes (block layout size), then the TLUT entries (C4/C8/C14X2):
                          *    the converter names the PNG by it */
    uint32_t tobj_flags; /*  4 tobj->flags (TEX_COORD, TEX_LIGHTMAP, TEX_COLORMAP << 16, TEX_ALPHAMAP << 20) */
    uint32_t flags;      /*  8 MTB_FXT_* */
    uint32_t format;     /* 12 GXTexFmt (0xFFFFFFFF: no image) */
    uint32_t size;       /* 16 width | height << 16 */
    uint32_t sampling;   /* 20 wrap_s | wrap_t << 8 | mag_filter << 16 | tlut format << 24 (0xFF none) */
    uint32_t repeat_src; /* 24 repeat_s | repeat_t << 8 | texgen source << 16 (GX_TG_TEX0 = 4) */
    float blending;      /* 28 tobj->blending (BLEND colour/alpha maps) */
    float translate[3];  /* 32 tobj->translate (UV scroll) */
    float scale[3];      /* 44 tobj->scale */
    float rotate[3];     /* 56 tobj->rotate (Euler) */
    /* tobj->tev (HSD_TObjTev, tobj.c MakeColorGenTExp): a TEV stage that makes the texture's colour / alpha from the
     * texture and the konst / tev0 / tev1 registers (the shield's player colour and lightshield alpha live here). */
    uint32_t tev_active; /* 68 HSD_TObjTev.active (TOBJ_TEVREG_ACTIVE_COLOR_TEV 1 << 30, _ALPHA_TEV 1 << 31); 0 = none */
    uint32_t tev_ops;    /* 72 color_op | alpha_op << 8 | color_bias << 16 | alpha_bias << 24 */
    uint32_t tev_scale;  /* 76 color_scale | alpha_scale << 8 | color_clamp << 16 | alpha_clamp << 24 */
    uint32_t tev_cin;    /* 80 color_a | color_b << 8 | color_c << 16 | color_d << 24 */
    uint32_t tev_ain;    /* 84 alpha_a | alpha_b << 8 | alpha_c << 16 | alpha_d << 24 */
    uint32_t konst;      /* 88 RGBA8 (byte 0 = R) */
    uint32_t tev0;       /* 92 RGBA8 */
    uint32_t tev1;       /* 96 RGBA8 */
} MtbFxTex;
MTB_ASSERT_SIZE(MtbFxTex, 100);
MTB_ASSERT_OFF(MtbFxTex, tev_active, 68);

#define MTB_FXM_MATERIAL 0x1u /* diffuse/ambient/specular/alpha are valid */
#define MTB_FXM_PE 0x2u       /* pe holds the material's HSD_PEDesc */
#define MTB_FXM_MORE_TEX 0x4u /* more than MTB_FX_MAXTEX TObjs (the rest are not reported) */
/* The material of one DObj of an effect model this frame, in the DObj order of its pose snapshot. */
typedef struct MtbFxMaterial {
    int32_t dobj;        /*   0 index in the snapshot's DObj list */
    int32_t joint;       /*   4 entry of its joint */
    uint32_t jobj_flags; /*   8 the joint's flags (JOBJ_OPA / XLU / TEXEDGE, HIDDEN...) */
    uint32_t dobj_flags; /*  12 the DObj's flags (DOBJ_HIDDEN = 1) */
    uint32_t rendermode; /*  16 mobj->rendermode (RENDER_*) */
    uint32_t flags;      /*  20 MTB_FXM_* */
    uint32_t diffuse;    /*  24 RGBA8 (byte 0 = R): mat->diffuse */
    uint32_t ambient;    /*  28 RGBA8 */
    uint32_t specular;   /*  32 RGBA8 */
    float alpha;         /*  36 mat->alpha */
    uint32_t pe[3];      /*  40 the 12 bytes of HSD_PEDesc in order: flags ref0 ref1 dst_alpha | type src dst logic_op |
                          *     z_comp alpha_comp0 alpha_op alpha_comp1 */
    uint32_t n_tex;      /*  52 TObjs reported */
    MtbFxTex tex[MTB_FX_MAXTEX]; /* 56 */
} MtbFxMaterial;
MTB_ASSERT_SIZE(MtbFxMaterial, 256);
MTB_ASSERT_OFF(MtbFxMaterial, tex, 56);

#define MTB_FXB_LOADED 0x1u /* efAsync_DatEntries[index].data != NULL (its models can spawn) */
#define MTB_FXB_PTCL 0x2u   /* its particle and texture bank is registered (psTexGroupArray[index]) */
typedef struct MtbFxBank {
    int32_t index;        /*  0 efAsync bank index = MtbParticle bank = MtbEffect.bank */
    uint32_t flags;       /*  4 MTB_FXB_* */
    int32_t n_tex_groups; /*  8 texture groups of its particle bank (0 when not registered) */
    uint32_t reserved;    /* 12 0 */
    uint32_t file[4];     /* 16 its file name, 16 ASCII bytes NUL-padded ("EfCoData.dat") */
} MtbFxBank;
MTB_ASSERT_SIZE(MtbFxBank, 32);

/* Version and record sizes. Any time, even before mtb_init. */
MTB_API int32_t mtb_fx_info(MtbFxInfo* out);
/* Every live particle (returns how many); writes min(count, cap, MtbFxInfo.max_ordered) records in draw order.
 * out NULL or cap 0: the count only. MTB_E_STATE before mtb_init. */
MTB_API int32_t mtb_read_particles(MtbParticle* out, int32_t cap);
/* Every effect model (returns how many); writes min(count, cap). */
MTB_API int32_t mtb_read_effects(MtbEffect* out, int32_t cap);
/* The pose of effect uid: the pose v1.1 snapshot (header_size 80), source MTB_POSE_SRC_EFFECT, kind -1, and
 * art_source MTB_ART_EFFECT with art_owner_kind = bank, art_index = model when identified. Same rules as
 * mtb_read_item_pose (size query, all or nothing, MTB_E_ARG if uid is not a live effect). */
MTB_API int32_t mtb_read_effect_pose(uint32_t uid, uint32_t what, void* buf, int32_t cap);
/* The material of every DObj of effect uid (returns how many DObjs); writes min(count, cap). */
MTB_API int32_t mtb_read_effect_material(uint32_t uid, MtbFxMaterial* out, int32_t cap);
/* The effect banks of the game (efAsync_DatEntries with a file), whether loaded or not; writes min(count, cap). */
MTB_API int32_t mtb_read_fx_banks(MtbFxBank* out, int32_t cap);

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
 * IN: out->size = the caller's buffer, 16 (stocks and state), 40..63 (+ HP and match numbers) or >= 64 (+ the second
 * fighter); the DLL writes 16, 40 or 64 bytes (never past size) and puts that number in out->size. Errors: MTB_E_ARG (NULL, size < 16), MTB_E_SLOT, MTB_E_STATE (no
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
    /* attempt 2 (the 40 bytes above are unchanged; size 40..63 still returns 40): the slot's second fighter (Ice Climbers'
     * Nana: slot with ckind CKind_PopoNana and a second entity), 0 for everyone else. */
    int32_t sub_exists;     /* 40 1 if the slot has a second fighter */
    int32_t sub_asleep;     /* 44 1 if it is asleep (KO'd, not yet back: Sleep) */
    int32_t sub_stamina_dead; /* 48 its Fighter.stamina_dead (0 or 1) */
    float sub_percent;      /* 52 its float percent (Fighter.dmg.x1830_percent) */
    float sub_hitlag;       /* 56 its hitlag frames (0 = out of hitlag) */
    int32_t reserved2;      /* 60 0 */
} MtbSlotMatch;
MTB_ASSERT_SIZE(MtbSlotMatch, 64);
MTB_ASSERT_OFF(MtbSlotMatch, stocks_left, 4);
MTB_ASSERT_OFF(MtbSlotMatch, player_state, 8);
MTB_ASSERT_OFF(MtbSlotMatch, hp_left, 16);
MTB_ASSERT_OFF(MtbSlotMatch, damage_int, 24);
MTB_ASSERT_OFF(MtbSlotMatch, match_over, 36);
MTB_ASSERT_OFF(MtbSlotMatch, sub_exists, 40);
MTB_ASSERT_OFF(MtbSlotMatch, sub_asleep, 44);
MTB_ASSERT_OFF(MtbSlotMatch, sub_stamina_dead, 48);
MTB_ASSERT_OFF(MtbSlotMatch, sub_percent, 52);
MTB_ASSERT_OFF(MtbSlotMatch, sub_hitlag, 56);
MTB_ASSERT_OFF(MtbSlotMatch, reserved2, 60);
MTB_API int32_t mtb_read_slot_match(int32_t slot, MtbSlotMatch* out);

/* mtb_respawn_percent: the next life of the PercentKO mode (the host's KO at its threshold; not in Melee). Puts slot's
 * fighter through the KO's cleanup and Sleep, then respawns it on the Rebirth platform at (x, y), facing +1 or -1, with the
 * integer damage and the float at 0, as fn_8016719C does at a respawn point (mtb_modes.c has the call list). No stock is
 * spent, no points or blast zones are needed. Between steps only. Errors: MTB_E_STATE (no fighters, or the slot has none),
 * MTB_E_ARG (x or y not finite, facing not +-1), MTB_E_SLOT, MTB_E_FAULTED. */
MTB_API int32_t mtb_respawn_percent(int32_t slot, float x, float y, float facing);

/* ==== damage modes, attempt 2 (v2.11, agent:modes-fix; MeleeTerraria docs/DAMAGE_MODES.md "Intento 2") ==== */

/* mtb_set_slot_carry: a re-creation that is NOT a new match (a resync, an arena recovery) must give the slot back the
 * life it had: the stocks, the percent / HP, the KO, the respawn platform. The host reads those numbers after every step
 * (mtb_read_slot_match + mtb_read_state_slot), calls mtb_reset / mtb_init / mtb_set_slot / mtb_set_match as for any
 * creation, then this once per slot, before mtb_create_fighters (MTB_E_STATE outside that window; mtb_reset forgets it).
 * The creation writes the numbers where the game keeps them and puts the fighter in the state, with the game's own
 * functions (no rule, no knockback and no stock is invented):
 *   stocks         a stock match (rules_mode MTB_RULES_SMASH): Player stocks. Other matches ignore it.
 *   percent        StartMeleePlayer.damage = (int) percent before the fighters exist (stamina HP = stamina - that
 *                  integer, ftCo_800C8C84), then Fighter.dmg.x1830_percent = percent after them (the fraction too).
 *   sub_percent    the same for the second fighter (>= 0 only when the slot has one).
 *   state ALIVE    nothing more (the action and the momentum are not kept: a new fighter stands where it was created).
 *   state DEAD or REBIRTH   the fighter goes through the death cleanup and Sleep and is back on the respawn platform:
 *                  the game's fn_8016719C (the stage points) when mtb_set_stage_points gave some, else at the slot's own
 *                  mtb_set_slot position (as mtb_respawn_percent). Percent 0, as after any KO.
 *   state ELIMINATED, stamina_dead 1   the stamina KO again: ftCo_800C8C84 / ftCo_800C8D00 (collapse, stamina_dead, no refill).
 *   state ELIMINATED, stamina_dead 0   a stock match with 0 stocks: the cleanup and Sleep, no respawn.
 *   sub_state 1    the second fighter is asleep (KO'd, waiting for the respawn).
 * Errors: MTB_E_ARG (NULL, size < 32, stocks outside 0..99, state outside 0..3, stamina_dead not 0/1, percent not finite
 * or outside 0..999, sub_percent not finite or outside -1..999, sub_state outside -1..1, reserved != 0, a slot mtb_set_slot
 * did not configure), MTB_E_SLOT, MTB_E_STATE (window), MTB_E_FAULTED. A second call for a slot replaces the first. */
typedef struct MtbSlotCarry {
    uint32_t size;        /*  0 bytes the caller guarantees: 32 */
    int32_t stocks;       /*  4 0..99 */
    int32_t state;        /*  8 MTB_PS_ALIVE / MTB_PS_DEAD / MTB_PS_REBIRTH / MTB_PS_ELIMINATED */
    int32_t stamina_dead; /* 12 0 or 1 */
    float percent;        /* 16 the main fighter's float percent, 0..999 */
    float sub_percent;    /* 20 the second fighter's, or -1 for none */
    int32_t sub_state;    /* 24 -1 none, 0 alive, 1 asleep */
    int32_t reserved;     /* 28 0 */
} MtbSlotCarry;
MTB_ASSERT_SIZE(MtbSlotCarry, 32);
MTB_ASSERT_OFF(MtbSlotCarry, stocks, 4);
MTB_ASSERT_OFF(MtbSlotCarry, state, 8);
MTB_ASSERT_OFF(MtbSlotCarry, stamina_dead, 12);
MTB_ASSERT_OFF(MtbSlotCarry, percent, 16);
MTB_ASSERT_OFF(MtbSlotCarry, sub_percent, 20);
MTB_ASSERT_OFF(MtbSlotCarry, sub_state, 24);
MTB_ASSERT_OFF(MtbSlotCarry, reserved, 28);
MTB_API int32_t mtb_set_slot_carry(int32_t slot, const MtbSlotCarry* c);

/* mtb_respawn_percent_ex: mtb_respawn_percent for one fighter of the slot: which 0 is mtb_respawn_percent itself (the
 * main fighter; it also zeroes the second fighter's percent, as Player_SetHUDDamage does), which 1 is the SECOND fighter
 * only (Ice Climbers' Nana, the PercentKO mode's KO for her own percent): she goes through the KO cleanup and Sleep and
 * is back on the respawn platform at (x, y) with her percent at 0; the main fighter is not touched. Same errors as
 * mtb_respawn_percent, plus MTB_E_ARG for a `which` outside 0..1 and MTB_E_STATE for a slot without a second fighter. */
MTB_API int32_t mtb_respawn_percent_ex(int32_t slot, int32_t which, float x, float y, float facing);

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
 *   MTB_FIRE_FIX_KIRBY_HAT      Kirby's copy hats that replace body parts (Donkey Kong, Jigglypuff, Mewtwo, Falco,
 *                               Mr. Game & Watch) set up their visibility tables and texture-animation list (main.dol 0x800F106C,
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

/* ==== camera follow (v2.13) ==== (agent:melee-camera, MeleeTerraria docs/RENDER_BUGS.md "Implementacion")
 * Melee's match camera (v2.3) keeps the fighters inside the stage's camera bounds and turns by how far they are from the
 * stage's camera centre. A host that plays on its own world far from the stage asks the stage to come along: in follow
 * mode, after every frame's procs, the stage's camera centre (Ground_801C38BC, what Stage_Get*Offset add to the camera
 * bounds and blast zones) moves by the followed point's displacement since follow began; the camera itself (tracking,
 * zoom, smoothing, CObj) is the game's. MTB_CAMF_NO_OFFSCREEN also turns the HUD magnifier off for every slot
 * (ifMagnify_802FC8E8: ignore_offscreen = 1), so no off-screen damage is counted (without stage points v2.4 slpoff
 * reads the magnifier bit). After mtb_create_fighters, with the match camera on (mtb_set_stage_camera) and no stage
 * points (with points the blast zones would travel along): else MTB_E_STATE. MTB_CAMF_OFF puts the created centre back
 * and the magnifier on again. The state is in the rollback sections; mtb_reset and every new creation start with follow
 * off. Nothing changes until a host calls it: a host that never does steps exactly as v2.5. A host finds it by the
 * export; MTB_VERSION stays 2, MTB_VERSION_MINOR 13.
 * Also v2.13, with the match camera on: the visibility test no longer projects a fighter whose camera point
 * lbVector_WorldToScreen would assert on (not finite, or beyond +-50000): it counts as off screen and the step reports
 * MTB_E_NONFINITE, as it does without the camera (before, MTB_E_PANIC inside the test). No real frame changes. */
#define MTB_CAMF_OFF 0
#define MTB_CAMF_FOLLOW 1
#define MTB_CAMF_NO_OFFSCREEN 0x1u
typedef struct MtbCameraFollow {
    uint32_t size;  /*  0 sizeof(MtbCameraFollow) = 16 */
    int32_t mode;   /*  4 MTB_CAMF_OFF / MTB_CAMF_FOLLOW */
    int32_t slot;   /*  8 -1 = the mean position of every main fighter; 0..3 = that slot's main fighter */
    uint32_t flags; /* 12 MTB_CAMF_NO_OFFSCREEN, nothing else */
} MtbCameraFollow;
MTB_ASSERT_SIZE(MtbCameraFollow, 16);
MTB_ASSERT_OFF(MtbCameraFollow, flags, 12);
/* Errors: MTB_E_ARG (NULL, size, mode, slot outside -1..3, unknown flags), MTB_E_STATE (no fighters yet; follow without
 * the match camera or with stage points), MTB_E_NO_FIGHTER (follow of a point no fighter gives), MTB_E_FAULTED. */
MTB_API int32_t mtb_set_camera_follow(const MtbCameraFollow* f);

/* ==== engine residuals 3 (v2.16) ==== agent:engine-resid3, MeleeTerraria docs/ENGINE_RESIDUALS_3.md.
 * Game-code fixes (patched copies, core/resid3_src.py, build.sh step 3f; MTB_RESID3_FIX=0 builds without them), each
 * what the user's main.dol (Melee NTSC 1.02) does:
 *   MTB_RESID3_FIX_ID_KEY       the HSD ID-table key of the joints loaded from a scratch copy (Link's and Young Link's hat
 *                               parts at creation, Kirby's body-part hats, a stage's map GObjs) is a fixed address, as
 *                               the GameCube's stack is, instead of the host's stack: no host stack address is left in
 *                               the arena and default_table's buckets are the same in every process (rollback state
 *                               that compares equal across processes and machines). No gameplay value changes.
 *   MTB_RESID3_FIX_NANA_FOLLOW  Nana's pull towards Popo (0.95 * pos + 0.05 * Popo's pos) with the Gekko's double
 *                               fmadd (one rounding, main.dol 0x800B0C50 / 0x800B0C6C): Nana's position no longer
 *                               differs from Melee's by 1 ulp in some frames.
 * mtb_resid3_fixes: a pure read; *out = the MTB_RESID3_FIX_* bits this DLL was built with. MTB_E_ARG on NULL.
 *
 * mtb_set_start_lock(go_frame): Melee VS keeps every fighter's input disabled from the creation until "GO" (fn_8016B7F8
 * -> ftLib_EnableAllInput), 84 frames after the first frame of the match (Slippi frames -123 .. -40). The DLL enables
 * it at the creation (gm_Scene_Training_OnEnter's order), so a CPU's input -- Nana's AI -- acts during the entrance and
 * Nana drifts to Popo in the air instead of landing behind him. go_frame 0 = that (v2.5's behaviour, the default);
 * go_frame N in 1..MTB_START_LOCK_MAX = the input stays disabled and the N-th step after the creation (steps 0..N-1
 * read no input; step N does) enables it, before that frame's procs. MTB_START_LOCK_VS (84) is Melee VS. Call it after
 * mtb_init and before mtb_create_fighters (else MTB_E_STATE); -1 queries the current value (any state after mtb_init).
 * MTB_E_ARG out of range, MTB_E_FAULTED. The value is rollback state; mtb_reset puts it back to 0.
 * Version: MTB_VERSION stays 2; MTB_VERSION_MINOR 16. A host finds both by their exports. */
#define MTB_RESID3_FIX_ID_KEY 0x1u
#define MTB_RESID3_FIX_NANA_FOLLOW 0x2u
#define MTB_RESID3_FIXES_ALL (MTB_RESID3_FIX_ID_KEY | MTB_RESID3_FIX_NANA_FOLLOW)
#define MTB_START_LOCK_VS 84
#define MTB_START_LOCK_MAX 600
MTB_API int32_t mtb_resid3_fixes(uint32_t* out);
MTB_API int32_t mtb_set_start_lock(int32_t go_frame);

/* The lava device, Melee's Brinstar acid (MeleeTerraria docs/LAVA_BRINSTAR.md). It runs through the game's own stage-hazard
 * path: the device is registered like grZebes_801D9758 does (ftCo_800C07F8, type 3) and every frame
 * Fighter_procAttackColl -> ftColl_8007BAC0 asks it, for each fighter that is not intangible or invincible and whose
 * re-hit timer (bury_timer_2) is 0, whether the fighter is in the lava; when it is, ftCo_800C08A0 logs the hit as a
 * ground hit (no shield, angle and knockback from the descriptor, the damage log's own arbitration with the frame's
 * other hits) and sets the timer to PlCo.dat's bury_timer_unk3, which the game counts down as on Brinstar.
 * mtb_set_lava(lava): the hit descriptor (GrZe.dat yakumono_param+0x2C: damage 14, angle 90, growth 35, set 0, base 110,
 * element 1 = fire, sfx 1/8 in the user's file). After mtb_init; registers at once when the fighters exist, else at the
 * creation. NULL switches it off. MTB_E_STATE before mtb_init, MTB_E_ARG (size, reserved, ranges: damage 1..500, angle
 * 0..361, growth/set/base 0..500, element 0..5, sfx_severity 0..5, sfx_kind 0..255), MTB_E_FAULTED.
 * mtb_set_lava_rects(rects, n): where the lava is, Melee units, for the next steps: a fighter is "in the lava" when its
 * position (cur_pos, the point Melee compares with the acid's height) has x0 <= x <= x1 and y_bottom <= y < y_top for
 * one rectangle. 0..MTB_LAVA_MAX_RECTS, finite, x0 <= x1, y_bottom <= y_top, else MTB_E_ARG. Rollback state, like
 * everything here: a host re-sends it before the steps it wants (it is part of the frame's input).
 * mtb_read_lava(out): pure; out->size = sizeof(MtbLavaState) on input. */
#define MTB_LAVA_MAX_RECTS 64
typedef struct MtbLava {
    uint32_t size;         /*  0 sizeof(MtbLava) = 48 */
    uint32_t damage;       /*  4 percent (the descriptor's +0x04) */
    int32_t kb_angle;      /*  8 0..360, 361 = Sakurai angle */
    uint32_t kb_growth;    /* 12 */
    uint32_t set_kb;       /* 16 weight-dependent set knockback */
    uint32_t base_kb;      /* 20 */
    uint32_t element;      /* 24 HitElement (1 = fire) */
    int32_t sfx_severity;  /* 28 */
    int32_t sfx_kind;      /* 32 */
    uint32_t reserved[3];  /* 36 0 */
} MtbLava;
typedef struct MtbLavaRect {
    float x0, x1;          /* Melee units, x0 <= x1 */
    float y_bottom, y_top; /* Melee units, +Y up; inside when y_bottom <= y < y_top */
} MtbLavaRect;
typedef struct MtbLavaState {
    uint32_t size;         /*  0 IN: sizeof(MtbLavaState) = 32 */
    int32_t on;            /*  4 a descriptor is set */
    int32_t registered;    /*  8 the device is in the game's table */
    int32_t rects;         /* 12 rectangles held */
    uint32_t hits;         /* 16 frames the device answered "in the lava" (rollback state) */
    uint32_t reserved[3];  /* 20 0 */
} MtbLavaState;
MTB_ASSERT_SIZE(MtbLava, 48);
MTB_ASSERT_OFF(MtbLava, element, 24);
MTB_ASSERT_SIZE(MtbLavaRect, 16);
MTB_ASSERT_SIZE(MtbLavaState, 32);
MTB_API int32_t mtb_set_lava(const MtbLava* lava);
MTB_API int32_t mtb_set_lava_rects(const MtbLavaRect* rects, int32_t n);
MTB_API int32_t mtb_read_lava(MtbLavaState* out);

/* ==== hit bridge for the CPU dummies (v2.22) ==== agent:bridge-dummies, MeleeTerraria docs/HIT_BRIDGE.md, section
 * "Puente para los munecos de CPU". Additive: MTB_VERSION stays 2, MTB_VERSION_MINOR 22; a host finds the two reads by
 * their exports. One behaviour change of mtb_apply_hit's drain, keyed on MtbIncomingHit.flags (until v2.21 the flags
 * were informational and ANY raised shield, x221B_b0, absorbed ANY queued hit):
 *  - MTB_HIF_PROJECTILE: a projectile item hitbox (x42_b1 = 1, x42_b4 = 1). ftColl_8007925C's shield rule: absorbed only
 *    if the shield bubble (fp->shield_hit, lbColl_80007BCC) touches the hit's capsule (from src to the hurtbox contact,
 *    radius 1), only from the front when the shield says so (x221B_b3: Link's and Young Link's passive shield,
 *    ftlinkattackair.c / ftclink.c), and x221B_b4 (the same two) needs x42_b4: a projectile. Not reflectable and not
 *    absorbable (x41_b7 = x42_b0 = 0).
 *  - MTB_HIF_CONTACT: a fighter's body attack (ftaction.c gives every fighter hitbox x42_b1 = 1, x42_b4 = 0): a raised
 *    shield (Guard) absorbs it under the same geometry; Link's passive shield never does (x221B_b4 without x42_b4).
 *  - MTB_HIF_ENVIRONMENT alone: a stage hazard (ftColl_8007BAC0, the device path of Brinstar's acid): no shield check.
 *  - no known flag (0): the v2.6 rule (a raised shield absorbs it), for an old host.
 * Absorbed hits are still dropped and counted in `shielded` (no shield damage or shieldstun: HIT_BRIDGE.md N5). The
 * applied path (ftColl_80077C60 with the synthetic item) is unchanged byte for byte.
 *
 * mtb_read_hit_stats_slot(slot, out): MtbHitStats for the hits whose victim_slot == slot only (queued, applied,
 * shielded, intangible, invincible, log_full, expired, refused after the slot was valid, pending = queued for that
 * slot now, last_applied_frame); frame and the three game constants as mtb_read_hit_stats. With it a host can have one
 * hit in flight per victim in the same step and still read each verdict. PURE. MTB_E_SLOT, MTB_E_ARG (size).
 *
 * mtb_read_hurtboxes(slot, out, cap): the hurt capsules of slot's main fighter (fp->hurt_capsules[0..len)), Melee units.
 * Returns how many (>= 0; 0 without a fighter or before the first step); copies up to cap; out NULL or cap 0 counts.
 * PURE: each end is the bone's world matrix times the capsule offset (lb_8000B1CC's MTXMultVec) when the game left the
 * bone's matrix clean (it is after every step: the draw replay of v2.5 sets up the drawn joints); otherwise the
 * capsule's own a_pos/b_pos from the last time the game placed it, and `stale` = 1. Nothing is written. */
#define MTB_HURT_STALE 0x1u    /* MtbHurtbox.flags: the ends are the capsule's cached ones (the bone matrix was dirty) */
#define MTB_HURT_ROOT 0x2u     /* the bone has no parent (lb_8000B1CC's other branch): cached ends */
typedef struct MtbHurtbox {
    uint32_t size;          /*  0 sizeof(MtbHurtbox) = 64 */
    int32_t slot;           /*  4 */
    int32_t index;          /*  8 0..hurt_capsules_len-1 */
    int32_t state;          /* 12 HurtCapsuleState: 0 enabled, 1 invincible, 2 intangible */
    int32_t height;         /* 16 HurtHeight: 0 low, 1 mid, 2 high */
    int32_t bone;           /* 20 bone_idx */
    int32_t grabbable;      /* 24 is_grabbable */
    int32_t body_status;    /* 28 the whole fighter: x1988 | x198C << 8 (2 = intangible, 1 = invincible; 0 normal) */
    float a_x, a_y, a_z;    /* 32 one end, Melee units */
    float b_x, b_y, b_z;    /* 44 the other end */
    float radius;           /* 56 capsule.scale (the radius lbColl_8000805C uses) */
    uint32_t flags;         /* 60 MTB_HURT_* */
} MtbHurtbox;
MTB_ASSERT_SIZE(MtbHurtbox, 64);
MTB_ASSERT_OFF(MtbHurtbox, body_status, 28);
MTB_ASSERT_OFF(MtbHurtbox, a_x, 32);
MTB_ASSERT_OFF(MtbHurtbox, b_x, 44);
MTB_ASSERT_OFF(MtbHurtbox, radius, 56);
MTB_API int32_t mtb_read_hit_stats_slot(int32_t slot, MtbHitStats* out);
MTB_API int32_t mtb_read_hurtboxes(int32_t slot, MtbHurtbox* out, int32_t cap);

/* ==== slippi rules (v2.14) ==== agent:slippi-rules, MeleeTerraria docs/ENGINE_SLIPPI.md "Implementacion".
 * The user's rule (D-user-slippi-rules): the engine follows Melee NTSC 1.02 PLUS Slippi's $Required Gecko codes, the
 * ones the oracle Dolphin ran when it recorded the truths. Each code that changes the simulation is a BUILD TAG
 * (core/slippi_src.py, build.sh step 3f; MTB_SLIPPI_RULES picks them, all by default), transcribed from its PowerPC:
 *   MTB_SLP_OFFSCREEN      BrawlOffscreenDamage (core/game_fma.py tag slpoff, since v2.4)
 *   MTB_SLP_DYNAMICS       DynamicsFix (core/game_fma.py tag slpdyn, since v2.5)
 *   MTB_SLP_WOBBLE         PreventWobbling: Popo's grab breaks at the 4th distinct pummel/item hit while the victim
 *                          never left hitstun (singles only); Nana is knocked out of her action
 *   MTB_SLP_FREEZE         FreezeGlitchFix: Nana keeps her leader link (x1A5C) in her special states
 *   MTB_SLP_DEADUP         FreezeDeadUpFallPhysics: a KO into the screen freezes the fighter's position (self_vel 0)
 *                          and moves only the model's camera-space position (render callback: no cur_pos write)
 *   MTB_SLP_NEUTRAL_SPAWN  NeutralSpawn, through mtb_set_neutral_spawn below
 *   MTB_SLP_WHISPY         WhispyBlowDirFix: ftLib_GetOpponentsDir skips fighters in motion states 0..11
 *   MTB_SLP_FD_BG          DesyncProofBGTransformations (Final Destination's background keeps the seed); the DLL does
 *                          not create that background, so it never runs here
 *   MTB_SLP_PS_CAMERA      PSCameraIndependentMonitor (Pokemon Stadium, not a stage of the DLL: never runs here)
 *   MTB_SLP_NANA_DI        NanaDeterminism: the port's own neutral DI for a CPU (Nana) with ~0 knockback (always)
 * Not here (no simulation, or a stage the DLL does not have): see ENGINE_SLIPPI.md's table.
 * mtb_slippi_rules: pure read; *out = the MTB_SLP_* bits this DLL was built with; MTB_E_ARG on NULL. A DLL without the
 * export has only what v2.5 had (slpoff, slpdyn, Nana's DI) and runs the wobbling, freeze-glitch and screen-KO code as
 * 1.02 (their port code waited for netplay).
 * mtb_set_neutral_spawn (only in builds with MTB_SLP_NEUTRAL_SPAWN): after mtb_init, before mtb_create_fighters.
 *   mode 1: the creation places each slot as Slippi's NeutralSpawn does on Final Destination (the DLL's stage):
 *           singles in slot order at (-60,10) (60,10) (-20,10) (20,10), facing x > 0 ? -1 : +1, replacing the slot's
 *           x/y/facing; 2v2 teams by team then slot (2v1, 1v1v1 and 3v1 keep the slots' own); nothing in a
 *           single-player mode, training or target test.
 *   mode 0: the slots' own x/y/facing (the default, and v2.5's behaviour: the host is the stage's spawn points).
 *   mode -1: query. Returns the previous mode (0/1), or MTB_E_ARG, MTB_E_STATE (not between mtb_init and
 *   mtb_create_fighters). The mode is in the rollback state: mtb_reset sets it back to 0. It runs no game code.
 * MTB_VERSION stays 2 (opt-in or a rule a v2 host never relied on); MTB_VERSION_MINOR 14. */
#define MTB_SLP_OFFSCREEN 0x1u
#define MTB_SLP_DYNAMICS 0x2u
#define MTB_SLP_WOBBLE 0x4u
#define MTB_SLP_FREEZE 0x8u
#define MTB_SLP_DEADUP 0x10u
#define MTB_SLP_NEUTRAL_SPAWN 0x20u
#define MTB_SLP_WHISPY 0x40u
#define MTB_SLP_FD_BG 0x80u
#define MTB_SLP_PS_CAMERA 0x100u
#define MTB_SLP_NANA_DI 0x200u
#define MTB_SLP_ALL 0x3FFu
MTB_API int32_t mtb_slippi_rules(uint32_t* out);
MTB_API int32_t mtb_set_neutral_spawn(int32_t mode);

/* ==== accessory and chain links (v2.19) ==== agent:grapple-links, MeleeTerraria docs/ARTICLES_MODELS.md "Rayo de agarre
 * completo". Additive: nothing above changes meaning, MTB_VERSION stays 2, MTB_VERSION_MINOR 19; a host finds these by
 * their exports. Two joint trees Melee draws that mtb_read_pose / mtb_read_item_pose never return:
 *  - a fighter's ACCESSORY (fp->x20A0_accessory: Samus's grapple beam during her throws, a Yoshi egg around a victim...),
 *    drawn by ftDrawCommon whenever the fighter is drawn at all (x21FC_flag.b7), even while invisible;
 *  - the LINKS of a chain item (Samus's grapple beam, Link's / Young Link's hookshot, Sheik's chain, Ness's yo-yo, the
 *    Ice Climbers' belay string): one GObj per link, not in the item list.
 * Both are pose v1.1 snapshots made by the same pure replay (nothing of the game written, all or nothing, size query
 * with buf NULL or cap too small, MTB_E_UNSUPPORTED / MTB_E_MUTATED as for items) with header_size 96: MtbPoseHeader,
 * MtbPoseHeaderExt, then MtbPoseHeaderExt2 (below); the joints start at header_size as always. Joints and DObjs map to
 * the model file in pre-order (part = model_index = entry index), as for items, except that an entry with
 * MTB_PJ_INSTANCE (JOBJ_INSTANCE: HSD_JObjDispAll draws its jobj->child's subtree again with W_entry * inverse(W_child)
 * in front, and the pose never descends into it) has part = the entry index of that child (-1 if outside the tree).
 * The model converter expands an instance joint's children (copies of the referenced joint and its next siblings, of
 * which HSD draws only the first's subtree), so a host maps entries to file joints by skipping those copies.
 *  mtb_read_accessory_pose(slot, what, buf, cap): source MTB_POSE_SRC_ACCESSORY, id = slot, kind = fp->kind,
 *    draw_flags = MTB_PH_ACCESSORY | (MTB_PH_DRAWN or MTB_PH_NO_DRAW). The model: art_source MTB_ART_FIGHTER, art_index 4
 *    and art_owner_kind = Samus for her throw beam (PlSs.dat x48_items[4]->x0_joint: the converter's PlSs_art4.mtbm),
 *    matched by the first PObj display list of the tree; otherwise MTB_ART_NONE. No accessory: MTB_E_NO_FIGHTER.
 *  mtb_count_item_links(uid): the number of links of item uid (0 for a kind without links or none made), MTB_E_ARG when
 *    no item has that uid, MTB_E_STATE before the fighters exist.
 *  mtb_read_link_pose(uid, link, what, buf, cap): link 0..n-1 in creation order (0 = the link with next == NULL, then
 *    ->prev up to the tail). Source MTB_POSE_SRC_LINK, id = uid, kind = the item's kind. art_source
 *    MTB_ART_FIGHTER_SPEC with art_index / art_owner_kind = the item's article and ext2.art_offset = the byte offset, in
 *    that article's special attributes, of the joint pointer the link was loaded from (the converter's
 *    Pl??_art<art_index>_spec<offset, 2 hex digits>.mtbm). A link loaded from the item's own model joint (Ness's
 *    string, Sheik's chain) is art_source MTB_ART_FIGHTER, art_offset -1 (Pl??_art<art_index>.mtbm); MTB_ART_NONE when
 *    nothing matches. ext2.link_flags says whether the game draws it this frame. Bad link index: MTB_E_ARG; no links:
 *    MTB_E_NO_FIGHTER. */
#define MTB_POSE_SRC_ACCESSORY 4 /* MtbPoseHeader.source of mtb_read_accessory_pose */
#define MTB_POSE_SRC_LINK 5      /* MtbPoseHeader.source of mtb_read_link_pose */
MTB_STATIC_ASSERT(MTB_POSE_SRC_ACCESSORY != MTB_POSE_SRC_EFFECT && MTB_POSE_SRC_LINK != MTB_POSE_SRC_EFFECT &&
                  MTB_POSE_SRC_ACCESSORY != MTB_POSE_SRC_SUB && MTB_POSE_SRC_LINK != MTB_POSE_SRC_SUB, "pose source ids (v2.19)");
#define MTB_ART_FIGHTER_SPEC 4   /* a joint pointer at ext2.art_offset of the special attributes of x48_items[art_index] */
#define MTB_POSE_HEADER_V12 96u  /* header_size of the v2.19 sources */
#define MTB_LK_DRAWN 0x1u        /* the game draws this link this frame (in a GX link, and its render callback draws) */
#define MTB_LK_SHOWN 0x2u        /* link->x2C_b0 (it_802A24A0 draws only while it is set) */
#define MTB_LK_ALWAYS 0x4u       /* render callback HSD_GObj_JObjCallback: drawn whatever x2C_b0 says */
typedef struct MtbPoseHeaderExt2 {
    int32_t art_offset;  /* 80 MTB_ART_FIGHTER_SPEC: byte offset of the joint pointer; else -1 */
    int32_t link_index;  /* 84 source LINK: the index read; else -1 */
    int32_t n_links;     /* 88 source LINK: links of the item now; else 0 */
    uint32_t link_flags; /* 92 source LINK: MTB_LK_*; else 0 */
} MtbPoseHeaderExt2;
MTB_ASSERT_SIZE(MtbPoseHeaderExt2, 16);
MTB_API int32_t mtb_read_accessory_pose(int32_t slot, uint32_t what, void* buf, int32_t cap);
MTB_API int32_t mtb_count_item_links(uint32_t uid);
MTB_API int32_t mtb_read_link_pose(uint32_t uid, int32_t link, uint32_t what, void* buf, int32_t cap);

/* ==== items (v2.20, agent:peach-items, MeleeTerraria docs/ITEMS_TERRARIA.md "Ronda 3: objetos de Peach") ====
 * Additive: nothing above changes meaning; MTB_VERSION stays 2, MTB_VERSION_MINOR 20 (17 unused, 18 = rng, 19 =
 * grapple links, both built in parallel; a host finds these by their exports, not by the number).
 *
 * mtb_read_item_ext(uid, out): a pure read of the item with MtbItemState.uid == uid. out->size = the caller's
 * sizeof(MtbItemExt) on input (>= 16); the DLL writes min(that, its own size) bytes and puts that count in out->size.
 * misc[] are Slippi's item-update "misc" bytes with the rule of the port's own Slippi writer (src/pc/slp.c
 * capture_items): misc[1] = the turnip's face (itPeachTurnip xDD8), misc[0] Samus' missile type, misc[2..3] the charge
 * of Samus' shot and Mewtwo's ball. variant = the turnip's face (0..7, the index into its attribute table, which also
 * picks the face's damage base_damage), -1 for other kinds. holder_slot = the slot whose fighter (or Nana) holds it
 * in fp->item_gobj, -1. MTB_E_STATE before mtb_init, MTB_E_ARG (NULL, size < 16, uid not alive), MTB_E_FAULTED.
 *
 * mtb_note_item_hit_npc(uid, damage, x, y): the host's hit bridge struck a host-side target (a Terraria NPC at
 * Melee-unit position x, y) with a hitbox of item uid, with this Melee damage (the hitbox's, unscaled). The note is
 * rollback state; it is applied at the start of the NEXT mtb_step_pads, before the frame's procs, as the game records
 * an item that struck another item (itcoll.c it_802706D0_sub3: damage dealt, out-direction from the item's velocity or
 * from the target's position, no fighter victim, target position); the item's own proc then runs its DmgDealt callback
 * and its hitlag in that step (a thrown turnip and a thrown Beam Sword bounce, a Bob-omb explodes, Mr. Saturn speaks
 * and bounces). One note per item and step (the strongest). Returns 1 queued, 0 not applied by rule (a held item: its
 * holder's attack, like a fighter's own hit on an NPC; or a kind outside MTB_IX_NOTE_OK: only the turnip, the
 * Bob-omb, Mr. Saturn and the Beam Sword, whose DmgDealt callbacks were read), MTB_E_STATE without fighters, MTB_E_ARG
 * (uid not alive, damage outside 0..999 or not finite, queue of 32 full), MTB_E_FAULTED. Nothing changes in a step
 * without a note.
 *
 * mtb_read_item_note_stats(out3): pure; out3[0] notes queued for the next step, [1] applied, [2] dropped (the item
 * was gone, held or the queue full). Rollback state. */
#define MTB_IX_HELD 0x1u       /* ip->xDC8_word.flags.x13 */
#define MTB_IX_GRABBABLE 0x2u  /* flags.x15 and a picked_up callback: a fighter can pick it up */
#define MTB_IX_HITLAG 0x4u     /* flags.x9: in hitlag */
#define MTB_IX_NOTE_OK 0x8u    /* mtb_note_item_hit_npc applies to this kind (when nobody holds it) */
typedef struct MtbItemExt {
    uint32_t size;        /*  0 IN: sizeof(MtbItemExt); OUT: bytes written */
    uint32_t uid;         /*  4 ip->x1C */
    int32_t kind;         /*  8 ip->kind */
    uint8_t misc[4];      /* 12 Slippi item-update misc bytes (pc/slp.c capture_items) */
    int32_t variant;      /* 16 turnip face 0..7, else -1 */
    int32_t base_damage;  /* 20 turnip: the face's damage (xDDC_damage), else -1 */
    int32_t holder_slot;  /* 24 slot whose fighter holds it, else -1 */
    uint32_t flags;       /* 28 MTB_IX_* */
    float damage_taken;   /* 32 ip->xC9C (Slippi "damage taken") */
    int32_t hold_kind;    /* 36 ip->hold_kind */
    uint32_t reserved[2]; /* 40 0 */
} MtbItemExt;
MTB_ASSERT_SIZE(MtbItemExt, 48);
MTB_ASSERT_OFF(MtbItemExt, misc, 12);
MTB_ASSERT_OFF(MtbItemExt, variant, 16);
MTB_ASSERT_OFF(MtbItemExt, flags, 28);
MTB_ASSERT_OFF(MtbItemExt, hold_kind, 36);
MTB_API int32_t mtb_read_item_ext(uint32_t uid, MtbItemExt* out);
MTB_API int32_t mtb_note_item_hit_npc(uint32_t uid, float damage, float x, float y);
MTB_API int32_t mtb_read_item_note_stats(uint32_t* out3);
/* (integration 2: this piece's MTB_VERSION_MINOR 20u is folded into the single definition at the top of this file) */
/* ==== draw state (v2.21) ==== agent:renderer-2, MeleeTerraria docs/ARTICLES_MODELS.md "Ronda 2 del renderer". Additive:
 * nothing above changes meaning, MTB_VERSION stays 2, MTB_VERSION_MINOR 21 (17 unused, 18 rng, 19 grapple, 20 items); a
 * host finds it by the export. What HSD's DISPLAY reads besides the matrices of a pose snapshot, for any pose source:
 *  - per joint (MtbDrawJoint), the joint's own SRT: displayfunc.c mkRBillBoardMtx turns a JOBJ_RBILLBOARD joint by
 *    jobj->rotate.z, which its world matrix does not determine when the joint also turns in X/Y;
 *  - per DObj, the material as the MatAnim left it this frame (HSD_JObjAnimAll -> HSD_MObjAnim -> HSD_TObjAnim): the record
 *    of mtb_read_effect_material (MtbFxMaterial: diffuse, alpha, PE, and for up to two TObjs the image hash, translate /
 *    scale / rotate, blending, wrap, TObj TEV).
 * mtb_read_draw_state(source, id, link, buf, cap): source = MTB_POSE_SRC_FIGHTER (id = slot), _ITEM (id = uid), _SUB (id =
 * slot: the partner), _EFFECT (id = uid), _ACCESSORY (id = slot), _LINK (id = the item's uid, link = the link index; -1 for
 * the others). Layout: MtbDrawHeader, n_joints MtbDrawJoint, n_dobjs MtbFxMaterial, in the joint and DObj order of the
 * pose snapshot of the same source (pose_collect: pre-order, child first, no descent into JOBJ_INSTANCE). Same rules as
 * the pose reads: returns the bytes it needs and writes only when cap >= that (all or nothing); MTB_E_STATE before the
 * fighters exist, MTB_E_SLOT / MTB_E_NO_FIGHTER / MTB_E_ARG as the matching pose read, MTB_E_MUTATED if the arena ever
 * moved. PURE: nothing of the game is written, nothing allocated. Implementation: core/src/mtb_draw.c. */
#define MTB_DRAW_MAGIC 0x4442544Du /* the bytes 'M' 'T' 'B' 'D' */
#define MTB_DRAW_VERSION 1u
typedef struct MtbDrawHeader {
    uint32_t magic;       /*  0 MTB_DRAW_MAGIC */
    uint32_t version;     /*  4 MTB_DRAW_VERSION */
    uint32_t header_size; /*  8 sizeof(MtbDrawHeader) */
    uint32_t joint_size;  /* 12 sizeof(MtbDrawJoint) */
    uint32_t dobj_size;   /* 16 sizeof(MtbFxMaterial) */
    int32_t source;       /* 20 MTB_POSE_SRC_* */
    int32_t id;           /* 24 */
    int32_t link;         /* 28 source LINK: the link index; else -1 */
    uint32_t frame;       /* 32 steps since creation, like MtbPoseHeader.frame */
    uint32_t n_joints;    /* 36 = the pose snapshot's n_joints */
    uint32_t n_dobjs;     /* 40 = the pose snapshot's n_dobjs */
    uint32_t total_size;  /* 44 */
} MtbDrawHeader;
MTB_ASSERT_SIZE(MtbDrawHeader, 48);
MTB_ASSERT_OFF(MtbDrawHeader, n_joints, 36);
typedef struct MtbDrawJoint {
    float rotate[4];    /*  0 jobj->rotate: Euler x, y, z (radians) and w; a quaternion with JOBJ_USE_QUATERNION */
    float scale[3];     /* 16 jobj->scale */
    float translate[3]; /* 28 jobj->translate */
    uint32_t flags;     /* 40 jobj->flags (live: JOBJ_HIDDEN, the billboard field...) */
    uint32_t reserved;  /* 44 0 */
} MtbDrawJoint;
MTB_ASSERT_SIZE(MtbDrawJoint, 48);
MTB_ASSERT_OFF(MtbDrawJoint, flags, 40);
MTB_API int32_t mtb_read_draw_state(int32_t source, uint32_t id, int32_t link, void* buf, int32_t cap);
/* (integration 2: this piece's MTB_VERSION_MINOR 21u is folded into the single definition at the top of this file) */

/* v2.22 (agent:bridge-dummies): minor 22 = the hit bridge for slots 1..3 (block "hit bridge for the CPU dummies"):
 * per-victim hit counters, the fighters' hurt capsules, Melee's shield rule per hit kind in the drain. Redefined here, at the
 * end, so it wins over the earlier minors whatever order the pieces were merged in. MeleeTerraria docs/HIT_BRIDGE.md. */
/* (integration 2: this piece's MTB_VERSION_MINOR 22u is folded into the single definition at the top of this file) */

/* ==== engine details (v2.23) ==== agent:engine-details, MeleeTerraria docs/ENGINE_RESIDUALS_3.md ("Detalles del motor
 * antes de la integracion 2"). Additive: nothing above changes meaning; MTB_VERSION stays 2, MTB_VERSION_MINOR 23; a host
 * finds mtb_details_fixes by its export.
 *   MTB_DETAILS_FIX_ARROW_SHAKE  game fix (core/details_src.py, tag arrowshake; MTB_DETAILS_FIX=0 builds without it):
 *       itLinkarrow_UnkMotion4_Anim (it/kinds/itlinkarrow.c), the shake of an arrow stuck in the ground (Link's, Young
 *       Link's, and Kirby's copies). The decomp reads `(f32*) &it_803F6A28 + x9C` at [31] and [23]: on the GameCube
 *       (16-byte ItemStateTable entries) that is the float table after it, it_803F6A84[x9C + 8] and [x9C] (main.dol
 *       0x802A9754 / 0x802A9758; 2..16 and 2..9 degrees); on the 64-bit port (32-byte entries) it read the table's own
 *       state ids and pointer halves: at x9C == 1 the -1 state ids, NaN as floats. For that frame the arrow's joint got a
 *       NaN rotation and every effect spawned from it (the vanishing sparks, Young Link's fire) a NaN position for its
 *       whole life: the NaN particles of docs/INTEGRATION_WAVE1.md section 6. Now it reads it_803F6A84 with Melee's
 *       fmadds (one rounding). Only joint rotations and effect positions change; no MtbFighterState/MtbItemState field.
 *   MTB_DETAILS_FIX_AUDIO_POOL   the AXFX delay lines of src/pc/audio.c (Melee's boot: a REVERB_STD and a 260/310 ms
 *       DELAY, 127,880 B) come from a static block inside the rollback image (src/mtb_details.c, section .mlb$N) instead
 *       of the host heap: mtb_reset no longer leaks them (~125 KB per re-creation with the channel on), and a restore
 *       rewinds them with the rest of the sound state. This replaces "and the reverb lines audio.c takes from the host
 *       heap" in the sounds (v2.9) block above: they are rollback state now.
 *   MTB_DETAILS_FIX_AUDIO_IMAGE  the rollback image holds no process address and nothing machine dependent of the sound
 *       channel: the audio root, the loads' wall-clock timings and the session id are kept host side (MtbAudioInfo reports
 *       them as before: session 0 until an init succeeds, load_ms_max of this session), finished transfer jobs and the
 *       load's jump buffer are cleared when a load ends, audio.c's mutex is not used (the DLL has no audio thread;
 *       s_audio_mutex stays 0) and ARAM (aurora_aram_base) is a static buffer at the DLL's fixed address.
 * mtb_details_fixes: a pure read; *out = the MTB_DETAILS_FIX_* bits this DLL was built with. MTB_E_ARG on NULL. */
#define MTB_DETAILS_FIX_ARROW_SHAKE 0x1u
#define MTB_DETAILS_FIX_AUDIO_POOL 0x2u
#define MTB_DETAILS_FIX_AUDIO_IMAGE 0x4u
#define MTB_DETAILS_FIXES_ALL (MTB_DETAILS_FIX_ARROW_SHAKE | MTB_DETAILS_FIX_AUDIO_POOL | MTB_DETAILS_FIX_AUDIO_IMAGE)
MTB_API int32_t mtb_details_fixes(uint32_t* out);

/* ==== match statistics (v2.24) ==== agent:match-end, MeleeTerraria docs/TERRASMASH_MODES.md, "Final de partida como Melee".
 * Additive: nothing above changes meaning, MTB_VERSION stays 2, MTB_VERSION_MINOR 24; a host finds it by the export.
 * mtb_read_slot_stats: a PURE read (writes nothing of the game) of what Melee's results scene reads for one slot after the
 * last step (gm_1601.c gm_80166378): the game's own counters, kept by the code the DLL runs (ft_0D31.c ftCo_800D34E0, the
 * hit code's pl_ stale-move extension). IN: out->size = the caller's buffer (>= 64); OUT: 64 bytes, out->size = 64.
 * Errors: MTB_E_ARG (NULL, size < 64), MTB_E_SLOT, MTB_E_STATE (no fighters yet), MTB_E_NO_FIGHTER (an NA slot),
 * MTB_E_FAULTED. */
typedef struct MtbSlotStats {
    uint32_t size;            /*  0 IN the buffer size (>= 64); OUT the bytes written (64) */
    int32_t falls;            /*  4 Player_GetFalls (every blast-zone death, self-destructs included) */
    int32_t self_destructs;   /*  8 Player_GetSelfDestructs */
    int32_t match_frames;     /* 12 Player_GetMatchFrameCount: gm_GetFrameCount at the elimination, -1 = still in */
    int32_t kos[6];           /* 16 Player_GetKOsByPlayerIndex(slot, 0..5): this slot's KOs on each slot */
    int32_t damage_given;     /* 40 pl_80040B3C (stale-move ext xC6C) */
    int32_t damage_taken;     /* 44 pl_80040B64 (xC60) */
    int32_t peak_damage;      /* 48 pl_80040BFC (xC64) */
    int32_t damage_recovered; /* 52 pl_80040BD8 (xC68) */
    int32_t frame_count;      /* 56 gm_GetFrameCount (the VS scene's frame_count; fn_8016CD98 does not run in the DLL) */
    int32_t reserved;         /* 60 0 */
} MtbSlotStats;
MTB_ASSERT_SIZE(MtbSlotStats, 64);
MTB_ASSERT_OFF(MtbSlotStats, falls, 4);
MTB_ASSERT_OFF(MtbSlotStats, match_frames, 12);
MTB_ASSERT_OFF(MtbSlotStats, kos, 16);
MTB_ASSERT_OFF(MtbSlotStats, damage_given, 40);
MTB_ASSERT_OFF(MtbSlotStats, frame_count, 56);
MTB_API int32_t mtb_read_slot_stats(int32_t slot, MtbSlotStats* out);

/* ==== teams (v2.26) ==== agent:codex-teams (its private DLL said 2.22; renumbered at integration 2 because 22 is the hit bridge
 * for the CPU dummies). CSS team setup, after init and slots, before creation. Omitted = FFA.
 * Team IDs: 0 red, 1 blue, 2 green. Costume is the CSS index (0..5).
 * match_kind 0 is now accepted by mtb_set_match for TIME (unlimited lives).
 * All prior struct layouts and exports are unchanged. */
typedef struct MtbTeams {
    uint32_t size;
    int32_t enabled, friendly_fire;
    int32_t team[MTB_MAX_SLOTS], costume[MTB_MAX_SLOTS];
} MtbTeams;
MTB_API int32_t mtb_set_teams(const MtbTeams* teams);
/* v2.29: host hand-over, after creation. kind -1 removes one slot; 0..25 creates a fresh life.
 * Other slots, match clock, input lock and collision remain live. Names/layouts above unchanged. */
MTB_API int32_t mtb_replace_slot(int32_t slot, int32_t kind, float x, float y, float facing);


/* v2.29 correction: atomic collision reload, complete pre-call state retained on error.
 * NULL joints selects the single-joint loader. No reset or slot recreation. */
MTB_API int32_t mtb_reload_collision(const float*, int32_t, const int32_t*, int32_t,
                                    const MtbCollJoint*, int32_t, const int32_t*);

/* v2.30: optional per-slot host NPC target, Melee units, Y up. Off by default.
 * Rotate eligible projectile launch once; unchanged speed, damage and body attacks. */
MTB_API int32_t mtb_set_article_aim(int32_t slot, int32_t enabled, float x, float y);


/* Additive healing capability v1; minor 35 is private until integration. All fields LE32.
 * Reads are pure. Host requests use the current generation/frame/life and a nonzero
 * item lifetime ID. Acceptance commits to the next simulation step, not an immediate
 * percent delta. Legacy mtb_collect_heart keeps its v2.28 semantics unchanged. */
typedef struct MtbHealState {
    uint32_t size, version, generation, frame;
    int32_t slot, sub;
    uint32_t life;
    int32_t alive, uses_hp, hp_left, hp_max, pending;
    int32_t colanim_id, colanim_priority, colanim_timer;
    uint32_t color_flags, rgba, light_rgba;
} MtbHealState;
typedef struct MtbHeartRequest {
    uint32_t size, version, generation, frame;
    int32_t slot;
    uint32_t life, item_id_lo, item_id_hi;
    int32_t source_type;
    uint32_t reserved;
} MtbHeartRequest;
#define MTB_HEAL_VERSION 1
#define MTB_HEAL_QUEUED 1
#define MTB_HEAL_FULL 2
#define MTB_HEAL_DUPLICATE 3
MTB_API int32_t mtb_read_heal_state(int32_t slot, int32_t sub, MtbHealState* out);
MTB_API int32_t mtb_queue_heart(const MtbHeartRequest* request);
#ifdef __cplusplus
}
#endif
#endif


/* v2.28: one host life-heart pickup, between steps. Alive main fighter only.
 * Stamina: remove up to 25 accumulated damage (HP +25 capped); Smash: -10 percent, floored.
 * Returns 1 only for effective healing, 0 at full health; negative errors retain the pickup.
 * No action, stocks, sub fighter, hitlag or match rule is changed. */
MTB_API int32_t mtb_collect_heart(int32_t slot);



/* v2.31: opt-in hit status. effect 0=none, 1=native shield-break/dizzy, 2=native Ice hit.
 * Same validated hit/queue/frame/slot rules. No Terraria duration or stats. Ice retains native KB threshold.
 * Existing mtb_apply_hit remains unchanged; reserved bytes remain zero. */
MTB_API int32_t mtb_apply_hit_effect(const MtbIncomingHit* hit, uint32_t effect);

#ifndef MTB_WOF_COMMAND_H
#define MTB_WOF_COMMAND_H
/* Private v2.36: one next-step WOF command, primary human slots 0..3.
 * CPU and Nana are not eligible. dx/dy are displacement in guest units (Y up), bounded to
 * Terraria's 22 px/frame. flags 1 = Tongue motion; death_reason 0, 11 (distance), 12 (world edge).
 * No position setter, damage substitute or host HP write. Respawn stays mtb_respawn_percent:
 * stocks <= 0 are not reactivated, and a WOF death is not undone on the same-step callback. */
typedef struct MtbWofCommand {
    uint32_t size;
    int32_t slot;
    uint32_t frame, flags;
    float dx, dy;
    uint32_t death_reason, reserved;
} MtbWofCommand;
MTB_API int32_t mtb_queue_wof(const MtbWofCommand* command);

#endif

#ifndef MTB_EXTERNAL_CAMERA_H
#define MTB_EXTERNAL_CAMERA_H
#ifdef __cplusplus
extern "C" {
#endif
/* v2.37: optional native camera subjects. Units are Melee units, +Y up; fixed 4-byte fields.
 * Same layout as v2.34. Diagnostic 7 = piece cannot fit the original max view (not linked).
 * Diagnostic 8 = family linked from the pieces that fit, with at least one piece dropped.
 * Diagnostic 5 remains "predicted footprint left the envelope". Generation is the discontinuity
 * input: a new generation cold-starts that family's extent. Epoch/origin clear every extent. */
#define MTB_CAMERA_EXTERNAL_ABI 1u
#define MTB_CAMERA_EXTERNAL_MAX 64
#define MTB_CAMERA_EXTERNAL_PIECES 256
#define MTB_CAMERA_EXTERNAL_COMBAT 1u
typedef struct MtbCameraExternalFrame {
    uint32_t size, abi, frame, origin_revision, flags, host_tick, epoch, reserved;
    float max_view_width, max_view_height; /* host pixels / (units-to-pixels * minimum zoom), no position feedback */
} MtbCameraExternalFrame;
typedef struct MtbCameraExternalPiece {
    uint32_t id, generation;
    float left, bottom, right, top;
} MtbCameraExternalPiece;
typedef struct MtbCameraExternalState {
    uint32_t size, abi, frame, origin_revision, host_tick, epoch;
    uint32_t validity, submitted_families, included_families, excluded_families;
    uint32_t original_subjects, diagnostic;
    float reference[4]; /* left, bottom, right, top, bounded native admission envelope */
    float native_view[4]; /* z=0 footprint of original CObj transform after solve */
    float limits[6]; /* stage left/bottom/right/top, zoom-rate/max-depth */
} MtbCameraExternalState;
MTB_ASSERT_SIZE(MtbCameraExternalFrame,40);
MTB_ASSERT_SIZE(MtbCameraExternalPiece,24);
MTB_ASSERT_SIZE(MtbCameraExternalState,104);
MTB_ASSERT_OFF(MtbCameraExternalState,reference,48);
MTB_API int32_t mtb_camera_external_abi(uint32_t* abi);
MTB_API int32_t mtb_set_camera_external_frame(const MtbCameraExternalFrame* frame,
    const MtbCameraExternalPiece* pieces, int32_t count);
MTB_API int32_t mtb_clear_camera_external(void);
MTB_API int32_t mtb_read_camera_external(MtbCameraExternalState* out);
MTB_API int32_t mtb_read_camera_limits(MtbCameraExternalState* out);
MTB_API int32_t mtb_read_camera_reentry_reference(MtbCameraExternalState* out);

#ifdef __cplusplus
}
#endif
#endif

MTB_API int32_t mtb_set_heal_audio(uint32_t enabled);
MTB_API int32_t mtb_read_heart_receipt(const MtbHeartRequest* q);

MTB_API int32_t mtb_apply_elemental_hit(const MtbIncomingHit* h,uint32_t family);

#ifndef MTB_CONTACT_SEAM_H /* this tail of mtb.h sits outside the main guard, like the WOF and camera blocks above */
#define MTB_CONTACT_SEAM_H
/* ==== contact feedback (v2.42) ==== agent:d2-contact-u06, MeleeTerraria docs/D2_CONTACT_SEAM_DESIGN.md (task
 * d2-contact-u06, R11 first consumer). Additive: nothing above changes meaning, MTB_VERSION stays 2,
 * MTB_VERSION_MINOR 42; a host finds the seam by the exports mtb_notify_contact / mtb_read_contact_stats /
 * mtb_set_contact_slots. MtbContact carries magic, version, size and units, checked on both sides.
 *
 * The problem: direction A of the hit bridge (v2.6) resolves a fighter's capsule against a host victim (a Terraria
 * NPC) entirely on the host, so the engine never learns that the capsule connected and nothing attacker-side happens:
 * no attacker hitlag, no per-action hit callback (deal_dmg_cb: Link's down-air bounce, ftlinkattackair.c lwOnHit),
 * no rumble. mtb_notify_contact tells the engine "capsule (slot, index, group, activation) of attack (attack_id,
 * attack_instance) hit a non-fighter victim with this damage"; the engine then runs its ORIGINAL attacker-side
 * logic, nothing simulated:
 *   - the queue is drained inside the step apply_frame, in the attacker's own Fighter_procAttackColl (s_link 13,
 *     through the hitacc hook mtbx_hit_drain, before ftColl_8007AB48), and does for the attacker exactly what
 *     ftColl_80076ED8 does when its capsule lands on a fighter (ft/ftcoll.c, the int_dmg branch):
 *     fp->dmg.x1914 = max(x1914, int damage), int damage = (int) damage, or 1 when damage > 0 rounds to 0;
 *   - Fighter_procCollResolve (s_link 14, ft/fighter.c "else if (fp->dmg.x1914)") then calls deal_dmg_cb, computes the
 *     attacker hitlag (ftCommon_CalcHitlag, capped by x194) and the rumble (ftCommon_8007EE0C), as in the game.
 *   Not done (they need a fighter victim, or belong to the host): the capsule's victim list (the host keeps one per
 *   activation), stale moves / combo / score (ftColl_8007891C), the victim's hit effect and sound. No velocity,
 *   position or action is written by this seam.
 * Validity (checked at the drain, so a changed action never gets another action's feedback): the attacker's motion id
 * must still be the contact's action_state (the game keeps x2068_attackID after an attack ends, so that alone would
 * admit a contact of a finished attack), its x2068_attackID / x206C_attack_instance must still be the contact's, and
 * the group's activation must be the contact's or the next one (a contact of the last frame of an activation arrives
 * one step late: the host reads the capsules after the step). Otherwise the contact is dropped and counted
 * (stale_action / stale_activation). A capsule that connects on the attacker's last airborne frame and lands on the
 * next is therefore dropped (Melee would have resolved it the same frame); an intra-step resolution is future work.
 * Idempotence: one application per (slot, group, activation, victim kind, index, generation): a repeat is answered
 * with MTB_CONTACT_DUPLICATE (1) and never queued (MTB_CONTACT_RECEIPTS receipts are kept, rollback statics).
 * Slots (R29, CPU fighters and host NPCs never interact): only slots in the mask of mtb_set_contact_slots may receive
 * contacts; the mask is a rollback static (mtb_reset restores the default 0x1: slot 0 only). The host declares its
 * human slots after every creation. A contact for another slot is refused with MTB_E_CONTACT_SLOT and counted.
 * Items and the thrown hitbox (index 4): MTB_E_UNSUPPORTED in v2.42 (no attacker-side item logic is wired yet).
 * Without the build tag hitacc there is no drain: MTB_E_UNSUPPORTED. Rollback: like the hit queue (HIT_BRIDGE.md N7),
 * a re-simulation from an older snapshot does not replay host contacts. */
#define MTB_CONTACT_VERSION 1u
#define MTB_CONTACT_MAGIC 0x4342544Du /* the bytes 'M' 'T' 'B' 'C' */
#define MTB_CONTACT_QUEUE_MAX 32
#define MTB_CONTACT_RECEIPTS 64
#define MTB_CONTACT_DUPLICATE 1       /* mtb_notify_contact: already applied or already queued (not an error) */
#define MTB_E_CONTACT (-64)           /* v2.42: bad MtbContact (magic, version, size, units, a field out of range) */
#define MTB_E_CONTACT_LATE (-65)      /* v2.42: apply_frame is a step that already ran */
#define MTB_E_CONTACT_QUEUE (-66)     /* v2.42: the queue (MTB_CONTACT_QUEUE_MAX) is full */
#define MTB_E_CONTACT_SLOT (-67)      /* v2.42: attacker_slot is not in the mask of mtb_set_contact_slots */
#define MTB_CONTACT_VICTIM_NPC 1u
#define MTB_CONTACT_VICTIM_PROJECTILE 2u
typedef struct MtbContact {
    uint32_t magic;           /*  0 MTB_CONTACT_MAGIC */
    uint32_t version;         /*  4 MTB_CONTACT_VERSION */
    uint32_t size;            /*  8 sizeof(MtbContact) = 80 */
    uint32_t units_id;        /* 12 MTB_UNITS_ID */
    uint32_t apply_frame;     /* 16 the step that runs it: MtbFighterState.frame after the step the capsule was read */
    int32_t attacker_slot;    /* 20 0..3, the main fighter */
    int32_t owner_kind;       /* 24 MTB_HB_FIGHTER (MTB_HB_ITEM: MTB_E_UNSUPPORTED in v2.42) */
    uint32_t item_uid;        /* 28 (items only) */
    int32_t hitbox_index;     /* 32 MtbHitbox.index 0..3 (4, the thrown hitbox: MTB_E_UNSUPPORTED) */
    uint32_t group;           /* 36 MtbHitbox.group */
    uint32_t activation;      /* 40 MtbHitbox.activation the host struck with */
    uint32_t attack_id;       /* 44 MtbHitbox.attack_id */
    uint32_t attack_instance; /* 48 MtbHitbox.attack_instance */
    float damage;             /* 52 MtbHitbox.damage (Melee damage of the capsule), > 0, <= 500 */
    uint32_t victim_kind;     /* 56 MTB_CONTACT_VICTIM_NPC / _PROJECTILE (identity only: the engine never touches it) */
    int32_t victim_index;     /* 60 host index of the victim */
    uint32_t victim_gen;      /* 64 host generation of that index (a recycled index is another victim) */
    uint32_t flags;           /* 68 0 */
    uint32_t seq;             /* 72 host sequence number (for its own log) */
    int32_t action_state;     /* 76 MtbFighterState.action_state of the attacker when the capsule was read (its motion id) */
} MtbContact;
typedef struct MtbContactStats {
    uint32_t size;             /*  0 sizeof(MtbContactStats) = 64 */
    uint32_t frame;            /*  4 the next step */
    uint32_t queued;           /*  8 accepted by mtb_notify_contact */
    uint32_t applied;          /* 12 x1914 written in the attacker's procAttackColl */
    uint32_t stale_action;     /* 16 dropped: the attacker's attack id / instance changed before the drain */
    uint32_t stale_activation; /* 20 dropped: the group's activation moved on */
    uint32_t duplicate;        /* 24 answered MTB_CONTACT_DUPLICATE */
    uint32_t refused;          /* 28 MTB_E_CONTACT / _LATE / _QUEUE / MTB_E_NO_FIGHTER / MTB_E_UNSUPPORTED */
    uint32_t refused_slot;     /* 32 MTB_E_CONTACT_SLOT */
    uint32_t expired;          /* 36 queued for a step that ran without the attacker's drain (asleep, gone) */
    uint32_t pending;          /* 40 */
    uint32_t last_applied_frame; /* 44 */
    uint32_t human_mask;       /* 48 the effective mask of mtb_set_contact_slots */
    float last_applied_damage; /* 52 */
    uint32_t reserved0;        /* 56 */
    uint32_t reserved1;        /* 60 */
} MtbContactStats;
MTB_ASSERT_SIZE(MtbContact, 80);
MTB_ASSERT_OFF(MtbContact, apply_frame, 16);
MTB_ASSERT_OFF(MtbContact, hitbox_index, 32);
MTB_ASSERT_OFF(MtbContact, damage, 52);
MTB_ASSERT_OFF(MtbContact, victim_gen, 64);
MTB_ASSERT_OFF(MtbContact, action_state, 76);
MTB_ASSERT_SIZE(MtbContactStats, 64);
MTB_ASSERT_OFF(MtbContactStats, refused_slot, 32);
MTB_ASSERT_OFF(MtbContactStats, human_mask, 48);
/* Queues one contact for the step apply_frame. MTB_OK, MTB_CONTACT_DUPLICATE (1), or MTB_E_ARG (NULL), MTB_E_CONTACT,
 * MTB_E_CONTACT_LATE, MTB_E_CONTACT_QUEUE, MTB_E_CONTACT_SLOT, MTB_E_NO_FIGHTER, MTB_E_STATE (no step yet),
 * MTB_E_UNSUPPORTED (item / thrown hitbox, or a build without hitacc), MTB_E_FAULTED. */
MTB_API int32_t mtb_notify_contact(const MtbContact* c);
/* Counters since the fighters were created. out->size must be sizeof(MtbContactStats), else MTB_E_ARG. */
MTB_API int32_t mtb_read_contact_stats(MtbContactStats* out);
/* Bit i = slot i may receive contacts (the host's HUMAN fighters; R29). Bits above 3: MTB_E_ARG. Default 0x1. */
MTB_API int32_t mtb_set_contact_slots(uint32_t human_mask);

/* Air jump refill (v2.43). Bits 0..3 select slots, including their sub-fighter.
 * Before each simulation step, living airborne fighters retain at least one air
 * jump (jumpsUsed capped at max_jumps - 1). No action or velocity is changed.
 * Rollback state; reset and creation clear it. Zero preserves normal simulation.
 * Call after creation. Returns MTB_E_STATE before creation, MTB_E_AIR_JUMP_MASK
 * for bits outside 0..3, or the usual guarded-call errors. */
#define MTB_E_AIR_JUMP_MASK (-68)
MTB_API int32_t mtb_set_air_jump_refill(uint32_t slot_mask);

/* ==== NPC grabs, phantom victim and body block (v2.44) ==== agent:d2b-grabs, MeleeTerraria docs/D2_CONTACT_SEAM_DESIGN.md
 * sections 5-6 (R16 grabs, R28 body block) and the task report of d2b-grabs. Additive: nothing above changes meaning,
 * MTB_VERSION stays 2, MTB_VERSION_MINOR 44; a host finds the seam by the exports below. Everything is off and the
 * simulation byte-identical to v2.43 until the host creates a phantom, queues a grab or sends bodies: the two hooks
 * (core/game_fma.py tag grabacc) test a counter and return otherwise.
 *
 * The phantom victim (R16; the user's decision: "la victima fantasma con la API original"). Melee's grab chain needs a
 * Fighter_GObj victim: ftColl_80078A2C (ft/ftcoll.c, Fighter_procGrabColl) scans the fighters for a grabbable hurtbox
 * under a catch capsule and writes fp->x1A5C / victim_gobj / x221B_b5; the proc then runs the action's grab_cb and
 * grabbed_cb (ftCommon_8007E2D0): CatchPull -> CatchWait -> CatchAttack (pummel) / Throw* for the grabber,
 * CapturePulled -> CaptureWait -> Thrown* / CaptureCut for the victim (ft/kinds/ftCommon). mtb_phantom_create(slot)
 * creates a Sandbag (ChKind_Sandbag: PlSb.dat / PlSbNr.dat / PlSbAJ.dat, the Home-Run Contest's fighter, which has no
 * actions of its own and a neutral pad here, so it never mashes out: D06) in a FREE slot through the same path as
 * mtb_replace_slot, gives it Melee's reference weight 100 (the throws scale their animation by the victim's weight,
 * ftCo_800DD4B0; the Sandbag's own is much lighter), and parks it: asleep (is_sleeping: no proc of it runs), intangible
 * (x1988), x2219_b1 (no sweep and no grab scan sees it), invisible, its camera subject inactive, far away. The host never draws it (it is not one of its
 * planned slots) and feeds it the neutral pad like any slot it does not drive.
 * mtb_grab_phantom queues "the catch capsule (group, activation) of grabber_slot, in action action_state, caught a host
 * victim (kind, index, gen) at (x, y)". The drain runs inside the step apply_frame, in the grabber's own
 * Fighter_procGrabColl right after ftColl_80078A2C (the grabacc hook), and only if the game found no fighter victim
 * itself, the grabber still arms a grab (x221E_b6), is still in that action, the activation is the contact's or the next
 * one (the host reads the capsules after the step), and the grab kind (x1A68) is the standard grab (1) or a command grab
 * (2 Falcon's / Ganondorf's up-B, 8 Bowser's Koopa Klaw, 0x40 Mewtwo's side-B); Kirby's inhale (16) and Yoshi's egg (4)
 * are refused and counted (R15 / U05 are not this seam's). Then the phantom wakes at (x, y) facing the grabber with the
 * host's percent (the victim's percent is what Melee's grab timer grows with: ftCo_800DA824 -> ftCommon_InitGrab; under
 * stamina rules 0 instead: there HP = start HP - the integer damage, and a percent at or past it would be a stamina death), and
 * the three fields updateFighterGrabTarget writes for a caught fighter are written. From there everything is Melee's:
 * the pull, the hold, the pummel (CatchAttack's hit_grabbed_victim_only capsules land on the phantom), the escape timer
 * (grab_timer, no mash), the four throws (ThrowData xDF4[0] in ftCo_800DDDE4), Mewtwo's forward-throw spheres (items
 * that hit the held phantom), the command grabs' throws. The host mirrors the phantom to its NPC through mtb_read_grab
 * (pure) after every step and parks the phantom again with mtb_phantom_park when the engine let it go (a throw, the
 * timer, a hit on the grabber) or the NPC is gone (force = 1: ftCo_800DA698 sends the grabber to CatchCut first).
 * Rollback: the queue, the bodies and the phantom's bookkeeping are rollback statics; the phantom fighter lives in
 * the arena like every fighter. A re-simulation from an older snapshot does not replay host grabs (like host hits).
 *
 * The body block (R28). Melee pushes two grounded fighters apart in ftCommon_8007DD7C (ft/ftcommon.c, called from
 * ftCommon_8007E0E4 in Fighter_procAnim): when their bodies overlap in x, |dx| < x2C4.y + x2C4.y of the other, each
 * one adds +-p_ftCommonData->x450 to its xF8_playerNudgeVel.x, which Fighter_procUpdate adds to cur_pos.x the same
 * frame. mtb_set_bodies gives the engine the host's NPC bodies (centre x, half width, Melee units; the host decides
 * MTB_BODY_GROUNDED: standing on the ground the fighter stands on) for the NEXT step, with the slots they push
 * (slot_mask: the host's HUMAN slots, R29). The grabacc hook mtbx_body_push, right after ftCommon_8007DD7C, applies the
 * same rule and the same magnitude for those fighters against each grounded body whose feet are within 2.5 u of the
 * fighter's (its ground, never a platform above or below), and records in MtbBody.push the nudge the fighters took from
 * that body (summed), so the host moves the NPC by the opposite amount after the step (mtb_read_bodies). A fighter
 * holding a victim is pushed but pushes nobody (ftCommon_8007DD7C skips a holder as a pusher): the body takes nothing
 * from it. Bodies are for one step: not sent again, they are dropped at the next step.
 * The phantom can never be KO'd: ftCo_800D3158 (ft/ft_0D31.c), the blast-zone check, returns at once for is_sandbag; a
 * grabber KO'd while holding it (ftCo_800D4F24 -> ftCo_800D331C -> ftCo_800DD100) just drops it where it was, and the
 * host's watchdog parks it on the next step. */
#define MTB_GRAB_MAGIC 0x4742544Du /* the bytes 'M' 'T' 'B' 'G' */
#define MTB_GRAB_VERSION 1u
#define MTB_GRAB_QUEUE_MAX 8
#define MTB_BODIES_MAX 32
#define MTB_E_GRAB (-69)        /* v2.44: bad MtbGrab (magic, version, size, units, a field out of range) or queue full */
#define MTB_E_GRAB_LATE (-70)   /* v2.44: apply_frame is a step that already ran */
#define MTB_E_GRAB_BUSY (-71)   /* v2.44: the phantom is not parked (held or still being released) */
#define MTB_E_GRAB_SLOT (-72)   /* v2.44: grabber_slot is not in the human mask, or the slot is not the phantom */
#define MTB_E_PHANTOM (-73)     /* v2.44: mtb_phantom_create: the slot is in use, or a phantom already exists */
#define MTB_BODY_GROUNDED 0x1u  /* MtbBody.flags: it stands on the ground the fighter stands on (the host decides) */
typedef struct MtbGrab {
    uint32_t magic;        /*  0 MTB_GRAB_MAGIC */
    uint32_t version;      /*  4 MTB_GRAB_VERSION */
    uint32_t size;         /*  8 sizeof(MtbGrab) = 72 */
    uint32_t units_id;     /* 12 MTB_UNITS_ID */
    uint32_t apply_frame;  /* 16 the step that runs it: MtbFighterState.frame after the step the capsule was read */
    int32_t grabber_slot;  /* 20 0..3, in the mask of mtb_set_contact_slots (the host's humans) */
    int32_t phantom_slot;  /* 24 the slot mtb_phantom_create made */
    int32_t action_state;  /* 28 the grabber's motion id when the capsule was read */
    uint32_t group;        /* 32 MtbHitbox.group of the catch capsule (0..7) */
    uint32_t activation;   /* 36 MtbHitbox.activation */
    float x, y;            /* 40 where the phantom wakes (the victim's feet), Melee units */
    float percent;         /* 48 the phantom's percent for this hold, 0..999 (the timer grows with it) */
    uint32_t victim_kind;  /* 52 MTB_CONTACT_VICTIM_NPC (identity only: the engine never touches the victim) */
    int32_t victim_index;  /* 56 host index */
    uint32_t victim_gen;   /* 60 host generation */
    uint32_t flags;        /* 64 0 */
    uint32_t seq;          /* 68 host sequence number */
} MtbGrab;
typedef struct MtbGrabState {
    uint32_t size;          /*   0 sizeof(MtbGrabState) = 128 */
    int32_t slot;           /*   4 */
    int32_t exists;         /*   8 0: no fighter in the slot (every field below is 0 except is_phantom / nudge) */
    int32_t motion_id;      /*  12 fp->motion_id (ftCo_MS_*: Catch 212, CatchWait 216, CatchAttack 217, CatchCut 218,
                             *     ThrowF..Lw 219..222, CapturePulledHi 223, CaptureWaitHi 224, CapturePulledLw 226,
                             *     CaptureWaitLw 227, CaptureCut 229, ThrownF..Lw 239..242, DamageFly* 87..91) */
    int32_t grabbing;       /*  16 x221B_b5 with a victim: this fighter holds partner_slot */
    int32_t partner_slot;   /*  20 the slot of victim_gobj: the victim while grabbing, the holder while held; -1 */
    int32_t held;           /*  24 a fighter holds this one: its victim_gobj is this fighter with x221B_b5 (every release path
                             *     clears it: ftCo_800DC920, ftCo_800DDDE4). Not x2226_b2, the bone attachment of some captures */
    float grab_timer;       /*  28 fp->grab_timer (the victim's escape timer, frames x grab_timer_decrement) */
    float percent;          /*  32 */
    float facing;           /*  36 */
    float kb_vel_x;         /*  40 x8c_kb_vel */
    float kb_vel_y;         /*  44 */
    float kb_applied;       /*  48 dmg.kb_applied: the knockback of the last hit on this fighter */
    int32_t kb_angle;       /*  52 dmg.x1848_kb_angle */
    float kb_facing;        /*  56 dmg.facing_dir_1 */
    float throw_damage;     /*  60 xDF4[0]: the throw's own hit data (ftCo_800DDDE4 launches the victim with it) */
    int32_t throw_angle;    /*  64 */
    uint32_t throw_kbg;     /*  68 x24 */
    uint32_t throw_setkb;   /*  72 x28 */
    uint32_t throw_bkb;     /*  76 x2C */
    uint32_t throw_element; /*  80 */
    int32_t catch_armed;    /*  84 x221E_b6: the action arms a grab (grab_cb / grabbed_cb set) */
    uint32_t catch_kind;    /*  88 x1A68: 1 standard, 2 Falcon/Ganon up-B, 4 Yoshi, 8 Koopa Klaw, 16 Kirby, 0x40 Mewtwo */
    int32_t is_phantom;     /*  92 this slot is the phantom */
    int32_t parked;         /*  96 the phantom is parked */
    int32_t sleeping;       /* 100 is_sleeping */
    int32_t airborne;       /* 104 ground_or_air == GA_Air */
    float pos_x;            /* 108 cur_pos */
    float pos_y;            /* 112 */
    float body_x;           /* 116 x2C4.x: the body's x offset (times facing) for the push */
    float body_half;        /* 120 x2C4.y: the body's half width for the push */
    float nudge;            /* 124 p_ftCommonData->x450: the push per frame per overlapping body, Melee units */
} MtbGrabState;
typedef struct MtbBody {
    int32_t index;      /*  0 host index (whoAmI) */
    uint32_t gen;       /*  4 host generation */
    float x;            /*  8 centre x, Melee units */
    float half_width;   /* 12 half width, Melee units (>= 0) */
    float y;            /* 16 the feet, Melee units */
    float height;       /* 20 (>= 0; informational) */
    uint32_t flags;     /* 24 MTB_BODY_* */
    float push;         /* 28 OUT (mtb_read_bodies): the nudge the fighters took from this body in the last step, summed */
} MtbBody;
typedef struct MtbGrabStats {
    uint32_t size;          /*  0 sizeof(MtbGrabStats) = 64 */
    uint32_t frame;         /*  4 the next step */
    uint32_t queued;        /*  8 accepted by mtb_grab_phantom */
    uint32_t applied;       /* 12 phantoms caught in a grabber's procGrabColl */
    uint32_t refused;       /* 16 MTB_E_GRAB / _LATE / _BUSY / MTB_E_STATE / _NO_FIGHTER, and drops at the drain */
    uint32_t refused_slot;  /* 20 MTB_E_GRAB_SLOT */
    uint32_t stale;         /* 24 dropped at the drain: a fighter was caught, the action or the activation moved on */
    uint32_t expired;       /* 28 queued for a step that ran without the grabber's drain */
    uint32_t parks;         /* 32 */
    uint32_t creates;       /* 36 */
    uint32_t pushes;        /* 40 body pushes applied to fighters */
    uint32_t bodies;        /* 44 bodies of the last mtb_set_bodies */
    uint32_t pending;       /* 48 */
    uint32_t human_mask;    /* 52 the mask of mtb_set_contact_slots (shared with the contact seam) */
    int32_t phantom_slot;   /* 56 -1 none */
    uint32_t phantom_parked; /* 60 */
} MtbGrabStats;
MTB_ASSERT_SIZE(MtbGrab, 72);
MTB_ASSERT_OFF(MtbGrab, action_state, 28);
MTB_ASSERT_OFF(MtbGrab, x, 40);
MTB_ASSERT_OFF(MtbGrab, percent, 48);
MTB_ASSERT_OFF(MtbGrab, seq, 68);
MTB_ASSERT_SIZE(MtbGrabState, 128);
MTB_ASSERT_OFF(MtbGrabState, grab_timer, 28);
MTB_ASSERT_OFF(MtbGrabState, kb_applied, 48);
MTB_ASSERT_OFF(MtbGrabState, throw_damage, 60);
MTB_ASSERT_OFF(MtbGrabState, catch_armed, 84);
MTB_ASSERT_OFF(MtbGrabState, pos_x, 108);
MTB_ASSERT_OFF(MtbGrabState, nudge, 124);
MTB_ASSERT_SIZE(MtbBody, 32);
MTB_ASSERT_OFF(MtbBody, flags, 24);
MTB_ASSERT_OFF(MtbBody, push, 28);
MTB_ASSERT_SIZE(MtbGrabStats, 64);
MTB_ASSERT_OFF(MtbGrabStats, pending, 48);
MTB_ASSERT_OFF(MtbGrabStats, phantom_slot, 56);
/* Creates the phantom (a Sandbag) in a FREE slot 1..3 and parks it (v2.49 R2: only slots 4..5, several phantoms; block
 * "native-v249 (v2.49)" 1). After mtb_create_fighters, between steps. MTB_OK,
 * MTB_E_STATE (no fighters), MTB_E_SLOT, MTB_E_PHANTOM (the slot is in use, or a phantom exists), MTB_E_NO_FIGHTER (the
 * creation failed: PlSb*.dat missing), MTB_E_FAULTED. A new mtb_create_fighters forgets it (it makes new fighters). */
MTB_API int32_t mtb_phantom_create(int32_t slot);
/* Parks the phantom of that slot again. Between steps. force 0: MTB_E_GRAB_BUSY while a fighter holds it; force 1: that
 * grabber lets go first (ftCo_800DA698: CatchCut; the phantom's CaptureCut is cut short by the park). MTB_OK when
 * already parked. MTB_E_SLOT, MTB_E_GRAB_SLOT (not the phantom's slot), MTB_E_NO_FIGHTER, MTB_E_FAULTED. */
MTB_API int32_t mtb_phantom_park(int32_t slot, int32_t force);
/* Queues one catch for the step apply_frame (see above). MTB_OK, or MTB_E_ARG (NULL), MTB_E_GRAB, MTB_E_GRAB_LATE,
 * MTB_E_GRAB_BUSY (the phantom is not parked), MTB_E_GRAB_SLOT, MTB_E_NO_FIGHTER, MTB_E_STATE (no step yet),
 * MTB_E_UNSUPPORTED (a build without the grabacc tag), MTB_E_FAULTED. */
MTB_API int32_t mtb_grab_phantom(const MtbGrab* g);
/* The grab-side state of slot's main fighter. PURE. out->size must be sizeof(MtbGrabState), else MTB_E_ARG; MTB_E_SLOT. */
MTB_API int32_t mtb_read_grab(int32_t slot, MtbGrabState* out);
/* The host's bodies for the NEXT step (n 0..MTB_BODIES_MAX; n 0 clears) and the slots they push. MTB_E_ARG (a value
 * not finite or out of range, a mask bit above slot 3), MTB_E_FAULTED. */
MTB_API int32_t mtb_set_bodies(const MtbBody* bodies, int32_t n, uint32_t slot_mask);
/* The bodies of the last mtb_set_bodies with their push results after the step. Returns how many (copies up to cap;
 * out NULL or cap 0 counts). PURE. */
MTB_API int32_t mtb_read_bodies(MtbBody* out, int32_t cap);
/* Counters since the fighters were created. out->size must be sizeof(MtbGrabStats), else MTB_E_ARG. */
MTB_API int32_t mtb_read_grab_stats(MtbGrabStats* out);
/* ==== d2e-native (v2.45) ==== agent:d2e-native, task d2e-native (bench REPORT_BENCH.md items 3 and 4, u09b TASK_REPORT 8,
 * small-render-fixes TASK_REPORT Fix 1, r21 TASK_REPORT 5 with the coordinator's additions a-c). Additive: nothing above
 * changes meaning, MTB_VERSION stays 2, MTB_VERSION_MINOR 45; a host finds the two new exports below by name. Everything is
 * off and the simulation byte-identical to v2.44 until the host uses it, except item 4 (core/fire_src.py tag gwcolor), which
 * only changes the 4 bytes two colours of Kirby's Mr. Game & Watch copy are built from.
 *
 * 1. Detection contact (MTB_CONTACT_DETECT). Captain Falcon's and Ganondorf's side-B (SpecialSStart, 349) and Peach's
 *    side-B (SpecialAirSJump, 360) wait for a DETECTION capsule (element HitElement_Inert, damage 0) to touch a fighter: the
 *    sweep in the touched fighter's Fighter_procAttackColl (ft/ftcoll.c ftColl_8007925C, "victim_fp->unk_gobj = this_gobj"
 *    for an Inert capsule on a hurtbox) writes the touched fighter's GObj into the ATTACKER's fp->unk_gobj, and the
 *    attacker's Fighter_procCollResolve (ft/fighter.c) runs its hurtbox_detect_cb when nothing else happened to it that
 *    frame (ftCa_SpecialS_OnDetect: the uppercut, 349 -> 350; ftpeachspecials.c doAirEnd0: the explosion, 360 -> 359).
 *    A contact with flags = MTB_CONTACT_DETECT (damage 0, the capsule's identity as in v2.42) makes the drain of the
 *    attacker's own procAttackColl write fp->unk_gobj = a static GObj of class fighter with no user data (the three
 *    callbacks only test unk_gobj->classifier; Peach's reads the fighter only behind x221C_b5, the shield branch, which is
 *    never set here), and only while the capsule is still a live Inert one of that action (else stale_action). The resolve
 *    clears unk_gobj the same frame, as always. Humans only (the mask of mtb_set_contact_slots, R29); the same queue,
 *    receipts and counters as v2.42 (a detection applied counts in "applied"; a contact's identity now includes its flags).
 * 2. The sub-fighter's capsules (MTB_HBF_SUB). mtb_read_hitboxes(slot) also returns the live capsules of the slot's partner
 *    when it is Nana (mtb_nana.c mtbn_partner: entity 1 of kind Ft_Kind_Nana), after the main fighter's: owner_slot = the
 *    slot, index = her capsule's index, flags |= MTB_HBF_SUB, activation = the (slot, sub 1, group) counter the bridge kept
 *    since v2.6, attack_id / attack_instance = hers. Every other slot returns exactly what v2.44 returned. The contact seam
 *    and the grab seam serve the MAIN fighter only: a host must not report a sub capsule to mtb_notify_contact or
 *    mtb_grab_phantom (they would be matched against Popo's action and activation).
 * 3. mtb_read_kirby_copy: MtbKirbyCopy below (u09b TASK_REPORT 8).
 * 4. Kirby's Mr. Game & Watch colours (core/fire_src.py gwcolor; ft/kinds/ftKirby/ftkirby.c ftKb_Init_800EEB00 / _800EEB1C):
 *    the port returned a resolved disc POINTER where the GameCube stored the 4 raw bytes of a GXColor,
 *    so it_8027CE64 painted the copied Chef's pan and sausages
 *    (It_Kind_Kirby_GameWatchChef 155, It_Kind_Kirby_GameWatchChefPan 156) red. Both now copy the 4 raw bytes,
 *    as the GameCube did: black, and a white outline.
 * 5. mtb_set_article_turn below. */
#define MTB_CONTACT_DETECT 0x1u /* MtbContact.flags: a detection capsule touched the victim (damage 0); the only bit allowed */
#define MTB_HBF_SUB 0x100u      /* MtbHitbox.flags: a capsule of the slot's sub-fighter (Nana); owner_slot is the slot */
/* u09b: Kirby's copy ability, a PURE read (writes nothing of the game). Kirby's 20 "hat" copies are a separate joint tree
 * (fp->u.kb.hat.jobj, ftKb_LoadHat) that mtb_read_pose never returns; the host draws it from its own converted file at
 * fp->parts[attach_part]'s matrix (ftKb_UnkMtxFunc0) and needs to know which copy it is and whether Melee draws it. */
#define MTB_KC_HAT_TREE 0x1u  /* fp->u.kb.hat.jobj != NULL */
#define MTB_KC_HAT_SHOWN 0x2u /* HAT_TREE && fp->x2225_b2 (ftKb_UnkMtxFunc0 draws it with the fighter; Stone clears it) */
#define MTB_KC_PARTS 0x4u     /* fp->u.kb.hat.x14.data != NULL && fp->u.kb.hat.jobj == NULL (ftKb_LoadHatParts) */
typedef struct MtbKirbyCopy {
    uint32_t size;        /*  0 sizeof(MtbKirbyCopy) = 32 */
    int32_t fighter_kind; /*  4 fp->kind of the slot's main fighter (Ft_Kind_Kirby = 4, ft/forward.h); the rest is 0 / -1 otherwise */
    int32_t copy_kind;    /*  8 fp->u.kb.hat.kind: FighterKind of the copied fighter (4 = no copy) */
    uint32_t flags;       /* 12 MTB_KC_* */
    int32_t attach_part;  /* 16 6 (ftKb_UnkMtxFunc0: fp->parts[6].joint); -1 when fighter_kind != 4 */
    uint32_t reserved[3]; /* 20 0 */
} MtbKirbyCopy;
MTB_ASSERT_SIZE(MtbKirbyCopy, 32);
MTB_ASSERT_OFF(MtbKirbyCopy, attach_part, 16);
/* 0 on success; MTB_E_ARG (out NULL), MTB_E_STATE (before mtb_create_fighters), MTB_E_SLOT (slot outside 0..3),
 * MTB_E_NO_FIGHTER (no fighter in the slot), MTB_E_FAULTED. Writes *out only on success. */
MTB_API int32_t mtb_read_kirby_copy(int32_t slot, MtbKirbyCopy* out);
/* Facing toward the aim target when a projectile is fired (R21). OFF by default; the host turns it on per slot with
 * mtb_set_article_turn(slot, 1) after the creation and keeps mtb_set_article_aim's target current (the turn needs that
 * target; with the aim off for the slot nothing turns). Rollback state like the aim table; mtb_reset and
 * mtb_create_fighters clear it.
 * Inside the aim's launch hook (mtb_items.c mtbaim_launch: the first free moving frame of an article of an aim_kind class,
 * i.e. when the projectile appears; a held or charging article -- Samus' and Mewtwo's charge, a held turnip -- launches on
 * its release, as the aim does today), once per article uid, when the article has a fighter owner that is a main fighter
 * (Nana follows Popo) in a character-specific action (motion id >= ftCo_MS_Count = 341, the specials: never while walking,
 * attacking with a normal, in hitstun, held, grabbed or dead, which are common actions), and the target is BEHIND the owner
 * beyond the dead zone (dx = target x - owner x; dx * facing_dir < -MTB_TURN_DEAD_ZONE, so a target almost straight above or
 * below never flips the owner back and forth): facing_dir is inverted (what ftCo_Turn_Anim_Inner does) and the model's root
 * rotation is set to it at once (ftPartSetRotY, what Fighter_ChangeMotionState does), the article's facing_dir and x
 * velocity are mirrored and its spawn position is mirrored about the owner's x (pos.x = 2 * owner x - pos.x: born on the new
 * front), its collision data restarts there (mpColl_80043680), each live hit capsule is re-seeded there (x4C mirrored, x58 =
 * x4C: the next sweep never runs from the old front through the fighter) and a laser's own previous point is the new position
 * (round 2, review R1); then the usual aim rotation runs. Nothing else of the game is written. */
#define MTB_TURN_DEAD_ZONE 4.0F /* Melee units (|dx| at or below this: no turn; a fighter's body is about 6-8 u wide) */
/* enabled 0/1. MTB_E_SLOT, MTB_E_ARG (enabled not 0/1), MTB_E_STATE (before mtb_create_fighters), MTB_E_FAULTED. */
MTB_API int32_t mtb_set_article_turn(int32_t slot, int32_t enabled);

/* ==== d2c-swallow (v2.46) ==== agent:d2c-swallow, task d2c-swallow (MeleeTerraria R15 Kirby swallows and heals, U05 Yoshi
 * swallows and heals, U08 Kirby's copies from enemies, U12 Donkey Kong's side-B buries; the task report's sections 4 and 6).
 * Additive: nothing above changes meaning, MTB_VERSION stays 2, MTB_VERSION_MINOR 46; a host finds the five exports below by
 * name. Everything is off and the simulation byte-identical to v2.45 until the host uses it: the grab drain widens its grab
 * kinds only for a MtbGrab queued with MTB_GRAB_FLAG_SWALLOW, the one new hook (core/game_fma.py tag swallow, the first
 * statement of ftCo_800BD9E0 in a copy of ft/kinds/ftCommon/ftCo_ThrownKirby.c) returns at once while no copy is set, and
 * the bury queue and the heal lane are empty. R29: every entry takes only the slots of mtb_set_contact_slots' human mask.
 *
 * 1. Swallows through the phantom (R15, U05). A MtbGrab with flags = MTB_GRAB_FLAG_SWALLOW also lets the drain hand the
 *    parked phantom to Kirby's inhale (fp->x1A68 16: ftCommon_8007E2D0(fp, 16, ...), ftkirbyspecialn.c:355/380/740/759) and
 *    to Yoshi's egg lay (4: ftyoshispecialn.c:142); everything else of v2.44 holds. Then Melee runs unchanged: Kirby's
 *    grab_cb fn_800F6210 / fn_800F6318 and grabbed_cb ftCo_800BD1DC (the phantom CaptureKirby 288, pulled in, then
 *    CaptureWaitKirby 289, invisible, inside), EatWait; B or down: Drink (the phantom ThrownCopyStar 291, ThrownKirby 292),
 *    A: Spit (ThrownKirbyStar 290: the phantom flies as Kirby's star with a thrown capsule); untouched, the phantom escapes
 *    after specialn_base_duration (250 frames: it never mashes). Yoshi's grab_cb fn_8012CF7C / fn_8012D0A0 and grabbed_cb
 *    ftCo_800BBB8C (CaptureYoshi 276), then ftCo_800BBED4 (YoshiEgg 277: ~200 frames in Yoshi's egg, the accessory).
 *    mtb_read_grab follows all of it (motion ids, held / grabbing, grab_timer, position).
 * 2. mtb_set_swallow_copy: the copy that Kirby (grabber_slot) takes when he swallows the PHANTOM. Melee's ftCo_800BD9E0
 *    (ftCo_ThrownKirby.c:43) returns, for a Sandbag victim, the copy Kirby already has (no new ability); with a copy set it
 *    returns that FighterKind instead, but only when that copy's hat data is loaded (the root ftKb_SpecialN_800EED50 loads
 *    into ft_80459B88 for the kind and, for the five copies that replace parts -- 3, 15, 16, 22, 24 -- the Kirby costume's
 *    joint of ftKb_Init_803C9FC8); otherwise the copy is refused and counted and Melee's rule stands (ftKb_SpecialN_800F16D0
 *    and the hat loaders never read a NULL). copy_kind -1 = Melee's rule. A set copy is used once, and forgotten when the
 *    phantom is parked, on a new creation and on the slot's teardown.
 * 3. mtb_kirby_preload_copies: Melee loads the hats only for the kinds in the match (gm/gmvs.c fn_8016E124, which
 *    mtb_create_fighters runs). This loads the kinds of kind_mask for every Kirby costume in the slots with the same call
 *    (ftKb_SpecialN_800EED50(kind, costume)); idempotent. Between steps only (synchronous file reads). Returns the mask of
 *    those kinds whose data is loaded for every Kirby present (0 when no Kirby is). Call it after every creation and every
 *    hand-over to a Kirby; after restoring a savestate from before it, call it again (the guard of 2 keeps a copy safe).
 * 4. mtb_bury_phantom (U12): the host saw a HitElement_Ground capsule of a human hit a grounded host victim whose feet are at
 *    (x, y). At the start of the step apply_frame, if the attacker is still in that action with that capsule's activation
 *    (the contact's or the next), the parked phantom wakes MTB_BURY_WAKE_DY above (x, y), airborne and falling
 *    (ftCo_Fall_Enter), intangible, with the host's percent + damage; Melee's own landing puts it on the floor line it falls
 *    on, and at the start of the first step it starts grounded the drain enters Melee's bury unchanged:
 *    dmg.x1860_element = HitElement_Ground, then ftCo_800C0D0C (ft/kinds/ftCommon/ftCo_Bury.c:232-270: Bury 294, the grab
 *    timer percent x 0.7 + 6 x (9 - handicap) + 50 + 15 x (4 - (rank + 1)), the mound effect 1095), BuryWait 295, BuryJump
 *    296 when the timer ends (the phantom never mashes). No floor within MTB_BURY_LAND_FRAMES: the phantom is parked again
 *    and counted (buries_no_floor). The phantom stays intangible the whole time: only the host's victim is ever hit, through
 *    the host. The host follows it with mtb_read_grab (motion 294..296, pos_y) and parks it when it lets its victim go.
 * 5. mtb_queue_heal: a heal like a heart (mtb_queue_heart: the same lane, receipts, audio credits, Melee's gradual heal
 *    Fighter_8006CF5C, and its caps: never below 0 %, never above the start HP) with the host's amounts: amount_stamina under
 *    stamina rules, amount_percent otherwise (R15 Kirby 15 / 10 per enemy, U05 Yoshi 25 / 10). Its receipt is
 *    mtb_read_heart_receipt with item_id = source.
 * 6. mtb_read_swallow_stats: counters since the fighters were created. */
#define MTB_GRAB_FLAG_SWALLOW 0x1u /* MtbGrab.flags (v2.46): the drain also serves Kirby's inhale (16) and Yoshi's egg (4) */
#define MTB_E_SWALLOW (-74)        /* v2.46: a copy_kind that is no copy, or kind_mask bits outside the copies */
#define MTB_E_BURY (-75)           /* v2.46: bad MtbBury (magic, version, size, units, a field out of range) */
#define MTB_E_BURY_FLOOR (-76)     /* v2.46: (stats only) the woken phantom found no floor in MTB_BURY_LAND_FRAMES */
#define MTB_E_HEAL (-77)           /* v2.46: bad MtbHealRequest (size, version, an amount outside 1..999, the source type) */
#define MTB_SWALLOW_COPY_KINDS 0x07FFF7EFu /* FighterKinds 0..26 except Kirby (4) and Nana (11, copied as Popo) */
#define MTB_BURY_MAGIC 0x5942544Du /* the bytes 'M' 'T' 'B' 'Y' */
#define MTB_BURY_VERSION 1u
#define MTB_BURY_LAND_FRAMES 12u   /* frames the woken phantom has to land before the bury is dropped */
#define MTB_BURY_WAKE_DY 0.5F      /* u above the victim's feet where the phantom wakes */
#define MTB_HEAL_REQ_VERSION 1u
#define MTB_HEAL_SOURCE_KIRBY 1u
#define MTB_HEAL_SOURCE_YOSHI 2u
typedef struct MtbBury {
    uint32_t magic;        /*  0 MTB_BURY_MAGIC */
    uint32_t version;      /*  4 MTB_BURY_VERSION */
    uint32_t size;         /*  8 sizeof(MtbBury) = 80 */
    uint32_t units_id;     /* 12 MTB_UNITS_ID */
    uint32_t apply_frame;  /* 16 the step that wakes the phantom: MtbFighterState.frame after the step the capsule was read */
    int32_t attacker_slot; /* 20 0..3, in the human mask */
    int32_t phantom_slot;  /* 24 the slot mtb_phantom_create made */
    int32_t action_state;  /* 28 the attacker's motion id when the capsule was read (Donkey Kong's side-B 379) */
    uint32_t group;        /* 32 MtbHitbox.group of the capsule (0..7) */
    uint32_t activation;   /* 36 MtbHitbox.activation */
    float x, y;            /* 40 the victim's feet, Melee units */
    float percent;         /* 48 the phantom's percent before the hit, 0..999 (stamina rules: 0, as mtb_grab_phantom) */
    float damage;          /* 52 the capsule's damage, 0..999, added to it (Melee's timer grows with the percent after the hit) */
    uint32_t victim_kind;  /* 56 MTB_CONTACT_VICTIM_NPC (identity only) */
    int32_t victim_index;  /* 60 host index */
    uint32_t victim_gen;   /* 64 host generation */
    uint32_t flags;        /* 68 0 */
    uint32_t seq;          /* 72 host sequence number */
    uint32_t reserved;     /* 76 0 */
} MtbBury;
typedef struct MtbHealRequest {
    uint32_t size;           /*  0 sizeof(MtbHealRequest) = 48 */
    uint32_t version;        /*  4 MTB_HEAL_REQ_VERSION */
    uint32_t generation;     /*  8 MtbHealState.generation (as MtbHeartRequest) */
    uint32_t frame;          /* 12 MtbHealState.frame: the next step */
    int32_t slot;            /* 16 0..3, in the human mask */
    uint32_t life;           /* 20 MtbHealState.life */
    uint32_t source_lo;      /* 24 the receipt key, low (the host's victim serial and kind) */
    uint32_t source_hi;      /* 28 the receipt key, high */
    uint32_t source_type;    /* 32 MTB_HEAL_SOURCE_KIRBY / _YOSHI */
    int32_t amount_stamina;  /* 36 1..999: HP under stamina rules */
    int32_t amount_percent;  /* 40 1..999: percent under percent rules */
    uint32_t reserved;       /* 44 0 */
} MtbHealRequest;
typedef struct MtbSwallowStats {
    uint32_t size;             /*  0 sizeof(MtbSwallowStats) = 64 */
    uint32_t frame;            /*  4 the next step */
    uint32_t swallows_queued;  /*  8 mtb_grab_phantom with MTB_GRAB_FLAG_SWALLOW accepted */
    uint32_t swallows_applied; /* 12 the phantom given to an inhale or an egg lay */
    uint32_t swallows_refused; /* 16 a swallow grab whose action armed another kind */
    uint32_t copy_set;         /* 20 mtb_set_swallow_copy accepted */
    uint32_t copy_applied;     /* 24 ftCo_800BD9E0 returned the host's copy */
    uint32_t copy_refused;     /* 28 the copy's hat data was not loaded: Melee's rule */
    uint32_t preloaded_mask;   /* 32 the kinds mtb_kirby_preload_copies loaded */
    uint32_t buries_queued;    /* 36 */
    uint32_t buries_woken;     /* 40 the phantom woke falling */
    uint32_t buries_applied;   /* 44 ftCo_800C0D0C ran */
    uint32_t buries_stale;     /* 48 the attacker's action or activation moved on */
    uint32_t buries_no_floor;  /* 52 MTB_E_BURY_FLOOR: no landing in MTB_BURY_LAND_FRAMES */
    uint32_t heals_queued;     /* 56 mtb_queue_heal accepted */
    int32_t bury_state;        /* 60 0 none, 1 falling to its floor, 2 buried, 3 queued */
} MtbSwallowStats;
MTB_ASSERT_SIZE(MtbBury, 80);
MTB_ASSERT_OFF(MtbBury, action_state, 28);
MTB_ASSERT_OFF(MtbBury, x, 40);
MTB_ASSERT_OFF(MtbBury, damage, 52);
MTB_ASSERT_OFF(MtbBury, reserved, 76);
MTB_ASSERT_SIZE(MtbHealRequest, 48);
MTB_ASSERT_OFF(MtbHealRequest, source_type, 32);
MTB_ASSERT_OFF(MtbHealRequest, amount_percent, 40);
MTB_ASSERT_SIZE(MtbSwallowStats, 64);
MTB_ASSERT_OFF(MtbSwallowStats, preloaded_mask, 32);
MTB_ASSERT_OFF(MtbSwallowStats, bury_state, 60);
/* After mtb_create_fighters. MTB_OK, MTB_E_SLOT, MTB_E_STATE, MTB_E_GRAB_SLOT (not a human slot), MTB_E_SWALLOW, MTB_E_FAULTED. */
MTB_API int32_t mtb_set_swallow_copy(int32_t grabber_slot, int32_t copy_kind);
/* Between steps, after mtb_create_fighters. The loaded mask (>= 0), or MTB_E_STATE, MTB_E_SWALLOW, MTB_E_FAULTED. */
MTB_API int32_t mtb_kirby_preload_copies(uint32_t kind_mask);
/* Queues one bury (one at a time). MTB_OK, MTB_E_ARG (NULL), MTB_E_STATE (no step yet), MTB_E_BURY, MTB_E_GRAB_SLOT,
 * MTB_E_GRAB_BUSY (the phantom is not parked, or a bury is queued or running), MTB_E_GRAB_LATE, MTB_E_NO_FIGHTER, MTB_E_FAULTED. */
MTB_API int32_t mtb_bury_phantom(const MtbBury* b);
/* MTB_HEAL_QUEUED / MTB_HEAL_FULL / MTB_HEAL_DUPLICATE as mtb_queue_heart, or MTB_E_ARG (NULL), MTB_E_HEAL, MTB_E_STATE,
 * MTB_E_SLOT, MTB_E_GRAB_SLOT (not a human slot), -25 (the lane is full), MTB_E_FAULTED. */
MTB_API int32_t mtb_queue_heal(const MtbHealRequest* q);
/* out->size must be sizeof(MtbSwallowStats), else MTB_E_ARG. PURE. */
MTB_API int32_t mtb_read_swallow_stats(MtbSwallowStats* out);

/* ==== d2d-reflect (v2.47) ==== agent:d2d-reflect, task d2d-reflect (MeleeTerraria R18 the reflectors, the PSI Magnet, U13 Game &
 * Watch's bucket, U15 the counters; the task report's sections 2-5 and 9). Additive: nothing above changes meaning, MTB_VERSION
 * stays 2, MTB_VERSION_MINOR 47; a host finds the five exports below by name. Everything is off and the simulation byte-identical
 * to v2.46 until the host uses it: the two reads are PURE, the deflect queue is empty, and mtb_set_victim_feedback starts at 0.
 * R29: the notice and the counter take only the slots of mtb_set_contact_slots' human mask.
 *
 * Melee tests every item hitbox flagged as a projectile against a fighter's reflect bubble (fp->reflecting, fp->reflect_hit), then
 * its absorb bubble (x2218_b6, absorb_hit), before clanks, shields and hurtboxes (ft/ftcoll.c:1833-1879, ftColl_8007925C). A host
 * projectile is no Melee item, so the HOST judges: it reads the bubbles (1), asks the engine's own sphere test (2), turns its
 * projectile around or removes it, and tells the engine (3), which writes on the fighter what ftColl_8007925C writes and nothing
 * else; Fighter_procCollResolve then runs Melee's own logic the same frame (ft/fighter.c:2958-2975): x1A3C_damageOver ->
 * ftCo_80098C9C (the reflector breaks), x1A2C_reflectHitDirection -> reflect_hit_cb (Fox's and Falco's SpecialLwHit),
 * x1A40_absorbHitDirection -> ftData_OnAbsorb[kind] (Ness heals x1A44 x x94; Game & Watch's bucket adds x1A48 hits and x1A44
 * damage). Those callbacks run only when the fighter took no damage that frame (the same priority as Melee).
 *
 * 1. mtb_read_deflect: the bubbles of slot's main fighter after the last step. Positions as hurt_end() places a hurt capsule: the
 *    bone's world matrix times the bubble's offset when the game left it clean, else the bubble's cached position (MTB_DFS_STALE);
 *    z is the fighter's (lbColl_80007BCC forces it). Sizes are HitResult.size (the engine's test also scales by the bone matrix).
 * 2. mtb_test_deflect: the engine's sphere test (lbColl_80007BCC, with ftColl_8007925C's arguments) of a host capsule from (x0,
 *    y0) to (x1, y1), radius `radius` (Melee units, unscaled: x43_b1), against STACK copies of reflect_hit / absorb_hit: nothing of
 *    the game is written (a dirty bone matrix answers MTB_DFS_STALE, never a matrix setup). *out_flags = MTB_DFS_REFLECT and/or
 *    MTB_DFS_ABSORB for the ACTIVE bubbles the capsule touches.
 * 3. mtb_notify_deflect: one reflect or absorb of a host projectile, drained in the fighter's Fighter_procAttackColl of the step
 *    apply_frame (core/game_fma.py tag hitacc, mtbx_hit_drain, after the game's own item sweep, before ftColl_8007AB48):
 *    REFLECT (the bubble must still be up, else stale_bubble): (int) damage (1 when a positive damage truncates to 0) above
 *    ReflectAttr.x1A30_maxDamage -> x1A3C_damageOver = that damage (counted "over"); always x1A2C_reflectHitDirection = against
 *    vel_x, or away from src_x when vel_x is 0 (ftcoll.c:578-657). ABSORB (x2218_b6 must still be up): x1A40 = toward the
 *    projectile's side (ftcoll.c:1861-1870); with counts, x1A44 += (int) damage (getEnvDmg) and x1A48++ (Melee's x42_b0 items).
 *    A receipt per (slot, kind, victim_index, victim_gen): the same projectile answers MTB_DEFLECT_DUPLICATE (1).
 * 4. mtb_read_deflect_stats: the counters, global (slot -1) or of one victim slot (0..3), since the DLL was loaded or reset.
 * 5. mtb_set_victim_feedback(MTB_VFB_COUNTER): a host hit (mtb_apply_hit) that a COUNTER bubble absorbs -- x221B_b0 set by
 *    ftColl_8007B1B8 for Marth's and Roy's counter, Peach's Toad and Link's passive shields, never the Guard shield (x221A_b7, the
 *    only bubble with shield health; a raised shield stays the host's business, R19) -- is recorded on the fighter as
 *    ftColl_8007925C records an item on a shield (ftcoll.c:1955-1963): the contact point (lbColl_80007DD8 when !x221B_b2 &&
 *    x221B_b1), then ftColl_80077688 (x19A4, specialn_facing_dir, x19A0, x1964); Fighter_procCollResolve calls shield_hit_cb the
 *    same frame (fighter.c:2930-2939): Marth / Roy SpecialLwHit (Roy's counter hit = (s32)(x19A4 x x5C)), Peach's SpecialNHit and
 *    spores. Counted "countered" (the hit is still counted "shielded" in MtbHitStats). 0 = v2.46's rule: the bubble swallows it.
 *    The host's flags stay until changed or the DLL is reset (send them again after every creation). */
#define MTB_DEFLECT_VERSION 1u
#define MTB_DEFLECT_MAGIC 0x4442544Du /* the bytes 'M' 'T' 'B' 'D' */
#define MTB_DEFLECT_REFLECT 1u
#define MTB_DEFLECT_ABSORB 2u
#define MTB_DEFLECT_QUEUE_MAX 32
#define MTB_DEFLECT_RECEIPTS 64
#define MTB_DEFLECT_DUPLICATE 1
#define MTB_DFS_REFLECT 0x01u     /* fp->reflecting */
#define MTB_DFS_ABSORB 0x02u      /* fp->x2218_b6 */
#define MTB_DFS_ABSORB_REFL 0x04u /* fp->x2218_b7 (never set by the game; exported for completeness) */
#define MTB_DFS_KEEP_OWNER 0x08u  /* fp->x2218_b4: Mewtwo's Confusion, the reflected item keeps its owner (item.c:1625-1635) */
#define MTB_DFS_BEHAVIOR 0x10u    /* fp->x2218_b5: ReflectDesc x20_behavior (the powershield's 1) */
#define MTB_DFS_COUNTER 0x20u     /* x221B_b0 && !x221A_b7: a counter-style bubble (Marth / Roy, the Toad, Link's shields) */
#define MTB_DFS_FRONT_ONLY 0x40u  /* x221B_b3 */
#define MTB_DFS_STALE 0x80u       /* a bubble's bone matrix was dirty: its position is the cached one (read) / no test (test) */
#define MTB_VFB_COUNTER 0x1u      /* mtb_set_victim_feedback: counters answer host hits */
#define MTB_E_DEFLECT (-78)       /* v2.47: bad MtbDeflect / MtbDeflectProbe (magic, version, size, units, a field out of range) */
#define MTB_E_DEFLECT_LATE (-79)  /* v2.47: apply_frame is a step that already ran */
#define MTB_E_DEFLECT_QUEUE (-80) /* v2.47: the queue (MTB_DEFLECT_QUEUE_MAX) is full */
#define MTB_E_DEFLECT_SLOT (-81)  /* v2.47: the slot is not in the human mask of mtb_set_contact_slots */
typedef struct MtbDeflectState {
    uint32_t size;               /*  0 sizeof(MtbDeflectState) = 96 */
    uint32_t version;            /*  4 MTB_DEFLECT_VERSION */
    uint32_t frame;              /*  8 the next step */
    int32_t slot;                /* 12 */
    uint32_t flags;              /* 16 MTB_DFS_* */
    int32_t fighter_kind;        /* 20 FighterKind */
    int32_t motion_id;           /* 24 */
    float facing;                /* 28 */
    float reflect_x, reflect_y;  /* 32 reflect_hit centre, Melee units */
    float reflect_z;             /* 40 the fighter's z */
    float reflect_size;          /* 44 reflect_hit.size */
    int32_t reflect_max_damage;  /* 48 ReflectAttr.x1A30_maxDamage */
    float reflect_damage_mul;    /* 52 ReflectAttr.x1A34_damageMul */
    float reflect_speed_mul;     /* 56 ReflectAttr.x1A38_speedMul */
    float absorb_x, absorb_y;    /* 60 absorb_hit centre */
    float absorb_z;              /* 68 */
    float absorb_size;           /* 72 absorb_hit.size */
    float scale_y;               /* 76 fp->x34_scale.y */
    float shield_x, shield_y;    /* 80 shield_hit centre (log / bench only) */
    float shield_size;           /* 88 shield_hit.size */
    uint32_t reserved;           /* 92 0 */
} MtbDeflectState;
typedef struct MtbDeflectProbe {
    uint32_t size;               /*  0 sizeof(MtbDeflectProbe) = 32 */
    uint32_t version;            /*  4 MTB_DEFLECT_VERSION */
    int32_t slot;                /*  8 the fighter whose bubbles are tested */
    float x0, y0;                /* 12 the projectile's centre at the start of the host's update, Melee units */
    float x1, y1;                /* 20 ... and at its end */
    float radius;                /* 28 Melee units, (0, 100] */
} MtbDeflectProbe;
typedef struct MtbDeflect {
    uint32_t magic;              /*  0 MTB_DEFLECT_MAGIC */
    uint32_t version;            /*  4 MTB_DEFLECT_VERSION */
    uint32_t size;               /*  8 sizeof(MtbDeflect) = 64 */
    uint32_t units_id;           /* 12 MTB_UNITS_ID */
    uint32_t apply_frame;        /* 16 the step that applies it (MtbFighterState.frame after the last step) */
    int32_t slot;                /* 20 the fighter that reflects / absorbs, in the human mask */
    uint32_t kind;               /* 24 MTB_DEFLECT_REFLECT / MTB_DEFLECT_ABSORB */
    float damage;                /* 28 the projectile's Melee damage, (0, 500] */
    float src_x, src_y;          /* 32 the projectile's centre, Melee units */
    float vel_x, vel_y;          /* 40 its velocity, units per frame */
    uint32_t counts;             /* 48 ABSORB: 1 = an absorbable item (x42_b0: adds damage and a hit), 0 = absorbed uncounted; REFLECT: 0 */
    int32_t victim_index;        /* 52 the host's projectile index (identity only: the engine never touches it) */
    uint32_t victim_gen;         /* 56 the host's projectile generation */
    uint32_t seq;                /* 60 host sequence number */
} MtbDeflect;
typedef struct MtbDeflectStats {
    uint32_t size;               /*  0 sizeof(MtbDeflectStats) = 64 */
    uint32_t frame;              /*  4 the next step */
    uint32_t queued;             /*  8 accepted by mtb_notify_deflect */
    uint32_t reflected;          /* 12 x1A2C written (not over) */
    uint32_t over;               /* 16 x1A3C_damageOver written: the reflector breaks */
    uint32_t absorbed;           /* 20 x1A40 written */
    uint32_t absorbed_counted;   /* 24 ... with x1A44 / x1A48 */
    uint32_t stale_bubble;       /* 28 drained after the bubble went down: nothing written */
    uint32_t duplicate;          /* 32 answered MTB_DEFLECT_DUPLICATE */
    uint32_t refused;            /* 36 MTB_E_DEFLECT / _LATE / _QUEUE / MTB_E_NO_FIGHTER / MTB_E_STATE / MTB_E_UNSUPPORTED */
    uint32_t refused_slot;       /* 40 MTB_E_DEFLECT_SLOT */
    uint32_t expired;            /* 44 queued for a step that ran without the fighter's drain */
    uint32_t countered;          /* 48 host hits recorded on a counter bubble (5) */
    uint32_t last_frame;         /* 52 the step of the last write */
    uint32_t feedback_flags;     /* 56 mtb_set_victim_feedback */
    uint32_t pending;            /* 60 queued, not drained yet */
} MtbDeflectStats;
MTB_ASSERT_SIZE(MtbDeflectState, 96);
MTB_ASSERT_OFF(MtbDeflectState, flags, 16);
MTB_ASSERT_OFF(MtbDeflectState, reflect_x, 32);
MTB_ASSERT_OFF(MtbDeflectState, reflect_max_damage, 48);
MTB_ASSERT_OFF(MtbDeflectState, absorb_x, 60);
MTB_ASSERT_OFF(MtbDeflectState, scale_y, 76);
MTB_ASSERT_OFF(MtbDeflectState, reserved, 92);
MTB_ASSERT_SIZE(MtbDeflectProbe, 32);
MTB_ASSERT_OFF(MtbDeflectProbe, x0, 12);
MTB_ASSERT_OFF(MtbDeflectProbe, radius, 28);
MTB_ASSERT_SIZE(MtbDeflect, 64);
MTB_ASSERT_OFF(MtbDeflect, damage, 28);
MTB_ASSERT_OFF(MtbDeflect, counts, 48);
MTB_ASSERT_OFF(MtbDeflect, seq, 60);
MTB_ASSERT_SIZE(MtbDeflectStats, 64);
MTB_ASSERT_OFF(MtbDeflectStats, countered, 48);
MTB_ASSERT_OFF(MtbDeflectStats, pending, 60);
/* PURE. out->size must be sizeof(MtbDeflectState). MTB_OK, MTB_E_ARG, MTB_E_SLOT, MTB_E_STATE (no step since the creation),
 * MTB_E_NO_FIGHTER, MTB_E_FAULTED. */
MTB_API int32_t mtb_read_deflect(int32_t slot, MtbDeflectState* out);
/* PURE. MTB_OK (*out_flags may be 0), MTB_E_ARG (NULL), MTB_E_DEFLECT (size, version, a non-finite or out-of-range field),
 * MTB_E_SLOT, MTB_E_STATE, MTB_E_NO_FIGHTER, MTB_E_FAULTED. */
MTB_API int32_t mtb_test_deflect(const MtbDeflectProbe* probe, uint32_t* out_flags);
/* MTB_OK, MTB_DEFLECT_DUPLICATE (1), or MTB_E_ARG (NULL), MTB_E_DEFLECT, MTB_E_DEFLECT_LATE, MTB_E_DEFLECT_QUEUE,
 * MTB_E_DEFLECT_SLOT, MTB_E_NO_FIGHTER, MTB_E_STATE (no step yet), MTB_E_UNSUPPORTED (a DLL built without the tag hitacc),
 * MTB_E_FAULTED. Between steps. */
MTB_API int32_t mtb_notify_deflect(const MtbDeflect* d);
/* PURE. slot -1 = every slot, 0..3 = one victim. out->size must be sizeof(MtbDeflectStats). MTB_OK, MTB_E_ARG, MTB_E_SLOT. */
MTB_API int32_t mtb_read_deflect_stats(int32_t slot, MtbDeflectStats* out);
/* flags: 0 or MTB_VFB_COUNTER. MTB_OK, MTB_E_ARG (unknown bits), MTB_E_FAULTED. */
MTB_API int32_t mtb_set_victim_feedback(uint32_t flags);

/* ==== ko effect (v2.49) ==== agent:ans-camera, MeleeTerraria row 42 (the camera-limit KO plays the blast-zone explosion).
 * mtb_spawn_ko_effect: ft_0D31.c spawnDeadEffect's explosion of slot's main fighter (efSync 0x42B, or 0x42C when gm_801693BC; the
 * port's two colours; scale p_ftCommonData->x4F4) at (x, y) Melee units, turned by angle radians as the dead states turn it
 * (-pi/2 left, pi/2 right, 0 bottom, pi top), WITHOUT a death: no state, stock, percent or position of the fighter changes, and
 * Melee's random sequence is put back after the spawn (*HSD_RandSeedPtr, as mtb_phantom_create does since v2.47).
 * MTB_KO_EFFECT_SOUND adds the side's KO sound (0x88 left, 0x89 right, 0x61 top / bottom), MTB_KO_EFFECT_QUAKE the large quake
 * (Camera_RequestQuake). The effect is the engine's own (it lives, animates and is read like any effect). Between steps.
 * MTB_OK, MTB_E_STATE (no fighters), MTB_E_SLOT, MTB_E_ARG (unknown flags, a non-finite x / y / angle), MTB_E_NO_FIGHTER (no main
 * fighter in the slot, or the phantom victim's slot), MTB_E_FAULTED. */
#define MTB_KO_EFFECT_SOUND 0x1u
#define MTB_KO_EFFECT_QUAKE 0x2u
MTB_API int32_t mtb_spawn_ko_effect(int32_t slot, float x, float y, float angle, uint32_t flags);

/* ==== native-v249 (v2.49) ==== agent:native-v249, task TASK_NATIVE_V249 (MeleeTerraria rows 115, 63, 91, 18). Additive: nothing
 * above changes meaning for a host that does not use what is new; MTB_VERSION stays 2, MTB_VERSION_MINOR 49 (the batch takes over
 * the ko effect's minor); a host finds the new exports by name. With none of it used the simulation is byte-identical to v2.48
 * (the hooks test a counter, a mask or a flag and return).
 *
 * 1. Several phantom victims (row 63: "slots desocupados dependiendo la cantidad de enemigos de Terraria para todos los
 *    luchadores fantasma"). Melee has MTB_ENGINE_SLOTS player slots (pl/player.c player_slots[Gm_Player_NumMax = 6]); the host
 *    plans 0..3 (pads, reads). mtb_phantom_create(slot) now makes a phantom (v2.44's Sandbag, parked) only in engine-only slots 4..5:
 *    0..3 are always rejected, even when vacant (room for future humans/CPUs). 4..5 have no pad port or host
 *    slot; nothing else ever lives there). Several phantoms may exist at once (at most MTB_PHANTOM_MAX); each one is grabbed,
 *    swallowed, buried, parked and read on its own: MtbGrab.phantom_slot and MtbBury.phantom_slot name it (one bury queued or
 *    running per phantom), mtb_phantom_park / mtb_read_grab / mtb_read_hitboxes take slots 0..5 (4..5 answer only for a phantom),
 *    and every v2.48 rule holds for each of them: never on or off screen, never in the follow point, its camera box inactive and
 *    force_inactive (the hard rule "los luchadores fantasma no deben mover la cámara"), no stock, never KO'd, its creation does
 *    not move Melee's RNG. A fighter in an engine-only slot reads a NEUTRAL pad and never touches the per-port tables
 *    (core/game_fma.py tag phantomslot: Fighter_procInput reads HSD_PadGameStatus[pad_port] and the UCF histories
 *    ftCo_ucf_raw_x / pc_pad_game_raw_x, all of 4 entries; ftCo_UcfDashback reads the history too). MtbGrabStats.phantom_slot is
 *    the lowest phantom (-1: none) and phantom_parked 1 when every phantom is parked; MtbSwallowStats.bury_state is the lowest
 *    phantom's with a bury. mtb_read_phantom_pool tells the pool. mtb_create_fighters forgets every phantom (as before).
 * 2. Nana's grab (row 91: "que nana agarre enemigos"). MTB_GRAB_FLAG_SUB in MtbGrab.flags: the grabber is grabber_slot's partner,
 *    Nana (mtb_nana.c mtbn_partner): her catch capsule (MTB_HBF_SUB in mtb_read_hitboxes) caught the host victim. The drain runs in
 *    HER Fighter_procGrabColl (the same grabacc hook), tests her action, her x221E_b6 / x1A68 and the activation of (slot, sub 1),
 *    and writes her victim fields: from there Melee's chain runs for her as for Popo (pull, hold, the pummels and the throws she
 *    does when her partner logic does them, the escape timer). Popo's grab is unchanged; each of them holds its own phantom.
 *    mtb_read_grab_sub(slot, 1, out) reads her grab state (grabbing, partner_slot = the phantom's slot, motion...); a phantom
 *    she holds reports held = 1 and partner_slot = her slot, as for Popo.
 * 3. Shield vs Terraria (row 18). MTB_HIF_SHIELD_ONLY in MtbIncomingHit.flags: the host offers the hit only because the victim's
 *    shield is up (its rule R19: a raised shield takes every Terraria hit). In the drain: if the victim's Guard shield is up
 *    (x221A_b7 with the bubble x221B_b0; ft/kinds/ftCommon/ftCo_Guard.c sets both) and the slot is in the human mask, the hit is
 *    recorded on the shield exactly as ftColl_8007925C records an item hitbox on a shield (ft/ftcoll.c:1932-1966 ->
 *    ftColl_80077688, ft/ftcoll.c:661-788: x19A0 += damage + shield damage, x19A4 = max, specialn_facing_dir, x19B0, x19A8,
 *    x1964, the shield spark 0x41C); Fighter_procCollResolve applies Melee's own shield damage (fighter.c:2847-2861: shield_health
 *    -= x284 * x19A0 * (1 - light shield) + x288, a break below 0), then shield_hit_cb (ftCo_80092E50: GuardSetOff, the
 *    shieldstun) and the hitlag from x19A4 (fighter.c:2929-2939). Otherwise (no Guard shield by the time the step runs, a counter
 *    bubble, a CPU slot) the hit is DROPPED: such a hit never damages the fighter. Both count "shielded"; the recorded one also
 *    counts MtbHitStats.shield_recorded (global and per slot). Melee's own fighter-vs-fighter shields are untouched; a hit
 *    without the flag keeps the v2.22 / v2.47 rules. A DLL before v2.49 ignores the flag (it applies the hit): a host must not
 *    set it below minor 49.
 * 4. The KO explosion's own seed (row 115: "un arreglo que sirva tanto offline como online"). mtb_spawn_ko_effect runs the
 *    explosion in a private world (src/mtb_korng.c): its spawn, its effect proc and an extra pass of the particle procs over its
 *    own particle / generator lists happen with Melee's seed and lists swapped for private ones (core/game_fma.py tag korng hooks
 *    the end of efLib_particles_proc_main / _aux). Melee's seed, particles and generators stay byte for byte what they are without
 *    the explosion, so it is purely cosmetic: a peer that spawns it and one that does not never diverge. The private seed restarts
 *    at every mtb_create_fighters. mtb_read_particles includes the private particles (after Melee's, in their links).
 *    mtb_read_ko_world reports the private world (PURE). */
#define MTB_PHANTOM_MAX (MTB_ENGINE_SLOTS - MTB_MAX_SLOTS)
#define MTB_GRAB_FLAG_SUB 0x2u /* MtbGrab.flags (v2.49): the grabber is grabber_slot's partner (Nana) */
typedef struct MtbPhantomPool {
    uint32_t size;          /*  0 sizeof(MtbPhantomPool) = 32 */
    uint32_t engine_slots;  /*  4 MTB_ENGINE_SLOTS */
    uint32_t phantom_mask;  /*  8 bit s: a phantom lives in slot s */
    uint32_t parked_mask;   /* 12 ... and is parked */
    uint32_t held_mask;     /* 16 ... and a fighter (a main fighter or Nana) holds it */
    uint32_t bury_mask;     /* 20 ... and a bury is queued or running on it */
    uint32_t free_mask;     /* 24 slots 4..5 where mtb_phantom_create would make one now */
    uint32_t reserved;      /* 28 0 */
} MtbPhantomPool;
typedef struct MtbKoWorld {
    uint32_t size;          /*  0 sizeof(MtbKoWorld) = 32 */
    uint32_t seed;          /*  4 the explosions' private seed now */
    uint32_t melee_seed;    /*  8 *HSD_RandSeedPtr now (Melee's) */
    uint32_t particles;     /* 12 particles alive in the private lists */
    uint32_t generators;    /* 16 generators alive in the private list */
    uint32_t pending;       /* 20 1: generators of the private world wait for their first setup */
    uint32_t spawned;       /* 24 explosions spawned since the fighters were created */
    uint32_t passes;        /* 28 private particle passes run since then */
} MtbKoWorld;
MTB_ASSERT_SIZE(MtbPhantomPool, 32);
MTB_ASSERT_OFF(MtbPhantomPool, free_mask, 24);
MTB_ASSERT_SIZE(MtbKoWorld, 32);
MTB_ASSERT_OFF(MtbKoWorld, passes, 28);
/* PURE. out->size must be sizeof(MtbPhantomPool), else MTB_E_ARG. MTB_E_STATE before mtb_create_fighters. */
MTB_API int32_t mtb_read_phantom_pool(MtbPhantomPool* out);
/* PURE. sub 0: mtb_read_grab; sub 1: the slot's partner (Nana; exists 0 without her). out->size must be sizeof(MtbGrabState).
 * MTB_E_ARG (size, sub), MTB_E_SLOT (slot outside 0..3). */
MTB_API int32_t mtb_read_grab_sub(int32_t slot, int32_t sub, MtbGrabState* out);
/* PURE. out->size must be sizeof(MtbKoWorld), else MTB_E_ARG. */
MTB_API int32_t mtb_read_ko_world(MtbKoWorld* out);

/* ==== phantoms-unlimited (v2.50) ==== agent:phantoms-unlimited, task TASK_PHANTOMS_UNLIMITED_P1 (the user: "que sean fantasmas aparte
 * y no interrumpan los espacios"; "los luchadores fantasma no deberían de mover la cámara bajo ninguna circunstancia"; "no tener ese
 * máximo de 2"). MTB_VERSION_MINOR 50. Nothing runs until a host makes a phantom or queues a logical bury: a step without them is the
 * v2.49 step (the hooks test a mask or a counter and return).
 *
 * 1. The pool OUTSIDE player_slots. mtb_phantom_create(id) takes a HANDLE id = MTB_PHANTOM_HANDLE_BASE + i (i 0..
 *    MTB_PHANTOM_POOL_MAX-1) and makes pool entry i: v2.44's Sandbag (weight 100, parked: asleep, intangible, x2219_b1, invisible,
 *    its camera box Inactive + force_inactive) created by Fighter_Create directly. No player slot 0..3 ever holds one, and slot 5
 *    stays empty: engine slots 0..5 are refused (MTB_E_PHANTOM), so every player slot stays free for a human or a CPU. Every pool
 *    fighter reads one profile, the engine-only slot MTB_PHANTOM_ID_SLOT's StaticPlayer (set up as v2.49 set up slots 4..5 for a
 *    phantom: Sandbag, costume 0, no rumble, no stock), and the FIRST one made after a creation is that slot's only entity (the
 *    ANCHOR, player_state 2 as Player_80031AD0 leaves a slot): the per-slot statistics of pl/plbonuslib.c, which every awake
 *    fighter's procs call with its player_idx, read Player_GetEntityAtIndex(player_idx, ...) without a NULL test. Every other pool
 *    fighter is in no slot at all. Handicap, rank, attack / defense ratios, model scale and the neutral pad (core/game_fma.py tag
 *    phantomslot: player_idx >= 4) are those of v2.49's phantoms, and every v2.48 / v2.49 rule of a phantom's slot holds for the
 *    profile slot (mtbgr_is_phantom). A creation keeps MTB_PHANTOM_CAM_RESERVE camera subjects free (Camera_80029044 spins when none is
 *    left): otherwise MTB_E_PHANTOM; it puts Melee's random seed back (v2.47's rule). Every API that named a phantom slot takes
 *    the handle: MtbGrab.phantom_slot, MtbBury.phantom_slot, mtb_phantom_park, mtb_read_grab (a grabber's partner_slot is the
 *    handle of the pool phantom it holds), mtb_read_hitboxes (Kirby's spat star; its activations are the pool entry's own).
 *    Every v2.48 / v2.49 camera rule holds for each pool fighter (never in the follow point, no on / off-screen bit, no
 *    magnifier, its camera box forced inactive after every step). A park also clears the phantom from every live hit capsule's
 *    victim lists (fighters' and items'), so a reused phantom is a new victim. The CPU target search (ftCo_800A4A40 /
 *    inlineD1, core/resid3_src.py tag phantomcpu) never picks a pool fighter. mtb_read_phantom_pool (v2.49) reports no slot
 *    phantom; mtb_read_phantom_pool2 reports the pool. Pool size: 4 players hold at most 8 phantoms at once (Popo + Nana each,
 *    Kirby x3 = one); 16 leave a second set for parks of the same step.
 * 2. The logical bury (MTB_BURY_FLAG_LOGICAL in MtbBury.flags, phantom_slot -1): no fighter at all. At the start of the step
 *    apply_frame (the attacker's action and activation checked as v2.46) the floor line under (x, y + MTB_BURY_WAKE_DY) is found
 *    (mpCheckFloor down to MTB_LBURY_PROBE_DOWN u; none: MTB_LBURY_NO_FLOOR), the record enters Bury at the next step exactly as
 *    ftCo_800C0D0C does for the v2.46 phantom (the timer percent x x60C + x5FC x (x600 - handicap) + x5F8 + x604 x (x608 - (rank
 *    + 1)) with the pool profile's handicap / rank and the percent + damage of the request, stamina rules: damage only; the mound
 *    effect 1095 at the floor point, turned by the line's normal, scale = the profile's model scale), then every step: timer -=
 *    x610 (no mash), BuryWait after x5F4 steps, BuryJump (MTB_LBURY_OUT) when timer <= 0 or the floor line under it changes. The
 *    mound goes with the record's end. Records live in the rollback statics (MTB_LBURY_MAX, ordered (apply_frame, attacker_slot,
 *    seq)); mtb_read_buries lists them, mtb_bury_release drops one (the host let its enemy go), an ended record is dropped by
 *    itself MTB_LBURY_LINGER steps after its end. The mound's update (core/game_fma.py tag lbury in efLib_Cb_ftCo_Bury) never
 *    reads a fighter for a logical mound.
 * 3. Canonical order: the grab queue and the bury queues apply in the order (apply_frame, grabber / attacker slot, sub, seq),
 *    whatever the order of the calls, so every peer that queues the same requests runs the same step. */
#define MTB_PHANTOM_HANDLE_BASE 64   /* pool handle = base + index; never an engine slot (0..5) nor a future one (< 16) */
#define MTB_PHANTOM_POOL_MAX 16
#define MTB_PHANTOM_ID_SLOT 4        /* the engine-only slot whose StaticPlayer is every pool fighter's profile (entity: the anchor) */
#define MTB_PHANTOM_CAM_RESERVE 16   /* camera subjects a creation leaves free (Camera_Init(70)) */
#define MTB_BURY_FLAG_LOGICAL 0x1u   /* MtbBury.flags (v2.50): a logical bury, phantom_slot -1 */
#define MTB_LBURY_MAX 200            /* Terraria's Main.maxNPCs */
#define MTB_LBURY_PROBE_DOWN 24.0F   /* u below the wake point a floor is looked for (v2.46: 12 frames x 2 u) */
#define MTB_LBURY_LINGER 60u         /* steps an ended record stays readable without mtb_bury_release */
#define MTB_E_BURY_FULL (-82)        /* v2.50: MTB_LBURY_MAX records live, or this victim (index, gen) has one */
enum {
    MTB_LBURY_QUEUED = 1,   /* waits for its step */
    MTB_LBURY_LANDING = 2,  /* the phantom's fall of v2.46: the floor is found, Bury at the next step */
    MTB_LBURY_BURY = 3,     /* Melee's Bury (motion 294) */
    MTB_LBURY_WAIT = 4,     /* BuryWait (295) */
    MTB_LBURY_OUT = 5,      /* BuryJump (296): out of the ground (ended) */
    MTB_LBURY_NO_FLOOR = 6, /* no floor under it (ended; v2.46's buries_no_floor) */
    MTB_LBURY_STALE = 7     /* the attacker's action or activation moved on (ended) */
};
#define MTB_PHE_MADE 0x1u
#define MTB_PHE_PARKED 0x2u
#define MTB_PHE_HELD 0x4u
#define MTB_PHE_BURY 0x8u   /* a v2.46 (phantom) bury is queued or running on it */
#define MTB_LBF_MOUND 0x1u  /* MtbBuryState.flags: the mound effect lives */
typedef struct MtbPhantomEntry {
    int32_t handle;         /*  0 MTB_PHANTOM_HANDLE_BASE + index */
    uint32_t flags;         /*  4 MTB_PHE_* */
    uint32_t generation;    /*  8 +1 at every wake (grab, swallow, bury) */
    int32_t holder_slot;    /* 12 the slot of the fighter holding it, -1 */
    int32_t holder_sub;     /* 16 0 main, 1 Nana, -1 */
    int32_t motion_id;      /* 20 */
    uint32_t parked_frame;  /* 24 the step it was parked last */
    uint32_t reserved;      /* 28 0 */
} MtbPhantomEntry;
typedef struct MtbPhantomPool2 {
    uint32_t size;          /*  0 sizeof(MtbPhantomPool2) = 48 */
    uint32_t capacity;      /*  4 MTB_PHANTOM_POOL_MAX */
    int32_t handle_base;    /*  8 MTB_PHANTOM_HANDLE_BASE */
    int32_t identity_slot;  /* 12 MTB_PHANTOM_ID_SLOT */
    uint32_t made_mask;     /* 16 bit i: pool entry i exists */
    uint32_t parked_mask;   /* 20 ... and is parked */
    uint32_t held_mask;     /* 24 ... and a fighter holds it */
    uint32_t bury_mask;     /* 28 ... and a v2.46 bury is on it */
    uint32_t camera_free;   /* 32 free camera subjects now */
    uint32_t logical_buries; /* 36 live logical bury records */
    uint32_t refused;       /* 40 creations refused (pool or camera budget) */
    uint32_t parks;         /* 44 parks of pool fighters */
} MtbPhantomPool2;
typedef struct MtbBuryState {
    uint32_t size;          /*  0 sizeof(MtbBuryState) = 64 */
    int32_t victim_index;   /*  4 MtbBury.victim_index */
    uint32_t victim_gen;    /*  8 MtbBury.victim_gen */
    int32_t attacker_slot;  /* 12 */
    uint32_t seq;           /* 16 MtbBury.seq */
    int32_t state;          /* 20 MTB_LBURY_* */
    int32_t motion_id;      /* 24 what the v2.46 phantom would show: 294 Bury, 295 BuryWait, 296 BuryJump, 0 otherwise */
    float timer;            /* 28 Melee's grab_timer */
    float x, y;             /* 32 the floor point (the mound's place) */
    int32_t floor_line;     /* 40 -1 none */
    uint32_t enter_frame;   /* 44 the step it entered Bury */
    uint32_t end_frame;     /* 48 the step it ended (out, no floor, stale) */
    uint32_t apply_frame;   /* 52 */
    uint32_t flags;         /* 56 MTB_LBF_* */
    uint32_t reserved;      /* 60 0 */
} MtbBuryState;
MTB_ASSERT_SIZE(MtbPhantomEntry, 32);
MTB_ASSERT_OFF(MtbPhantomEntry, parked_frame, 24);
MTB_ASSERT_SIZE(MtbPhantomPool2, 48);
MTB_ASSERT_OFF(MtbPhantomPool2, camera_free, 32);
MTB_ASSERT_OFF(MtbPhantomPool2, parks, 44);
MTB_ASSERT_SIZE(MtbBuryState, 64);
MTB_ASSERT_OFF(MtbBuryState, timer, 28);
MTB_ASSERT_OFF(MtbBuryState, floor_line, 40);
MTB_ASSERT_OFF(MtbBuryState, reserved, 60);
/* PURE. out->size must be sizeof(MtbPhantomPool2), else MTB_E_ARG; entries (may be NULL) gets the made entries in index order,
 * up to cap. Returns the number of made entries, or MTB_E_STATE before mtb_create_fighters. */
MTB_API int32_t mtb_read_phantom_pool2(MtbPhantomPool2* out, MtbPhantomEntry* entries, int32_t cap);
/* PURE. Every live logical bury record in its canonical order (copies up to cap; out NULL or cap 0 counts). out[i].size is
 * written. Returns the count, or MTB_E_STATE before mtb_create_fighters. */
MTB_API int32_t mtb_read_buries(MtbBuryState* out, int32_t cap);
/* The host let the buried enemy go (dug out by a hit, gone, the bury switched off): its record and mound are dropped at once.
 * Between steps. MTB_OK, MTB_E_ARG (no record of that victim), MTB_E_STATE, MTB_E_FAULTED. */
MTB_API int32_t mtb_bury_release(int32_t victim_index, uint32_t victim_gen);
/* ==== camera subjects (v2.50) ==== agent:camera-dead-focus, MeleeTerraria task camera-dead-focus ("when a player dies the camera
 * keeps focusing him"). Melee frames a fighter through its camera box (CmSubject, fp->x890_cameraBox): Camera_8002928C frames a
 * box only when state != Inactive and !force_inactive. Melee itself lets go of a dead fighter in exactly one place: the Sleep
 * state, after the Dead* animation (ft_0D31.c, ftCo_DeadLeft_Anim -> ftCo_800BFD9C -> ftcolanim.c ftCo_800BFD04: state =
 * Inactive; p_ftCommonData->x500 = 60 frames for a side KO), and takes it back at the rebirth (ftCamera_80076064: state =
 * Active). A stamina KO (ftCo_800C8D00, Stamina rules: Terrasmash, Stamina, the Boss Rush with stamina) never goes through
 * Sleep: the collapsed fighter keeps its box Active, so the camera frames the body for as long as it lies there (until the
 * host respawns it, or for the rest of the match when it is out).
 * mtb_set_camera_subjects(off_mask): the host's decision, between steps. Bit s (0..3) = slot s's MAIN fighter is NOT a subject
 * of the match camera; bit 4 + s = the slot's second fighter (Nana). The DLL sets force_inactive on those boxes (the flag only
 * Camera_80028F5C, a new box, clears; every framing path tests it) and clears it on the others, after every step and at this call;
 * the box's state is never touched, so Melee's own Sleep / rebirth keep working. With mtb_set_camera_follow slot -1 the followed
 * mean skips the main fighters of the mask (when every fighter is in the mask the mean keeps all of them); the stage centre
 * stays where it is at the change (the point it follows is re-based), then follows the others. The phantom victims are never
 * touched (v2.48: they are always out of the camera). The mask is in the rollback sections; mtb_reset and every new creation
 * clear it (new boxes). Nothing changes until a host calls it: a host that never does steps exactly as v2.49.
 * MTB_OK, MTB_E_STATE (no fighters yet), MTB_E_ARG (a bit above 7), MTB_E_FAULTED. A bit of a slot without that fighter is kept
 * and ignored. */
#define MTB_CAMSUB_MAIN(slot) (1u << (slot))
#define MTB_CAMSUB_SECOND(slot) (1u << (4 + (slot)))
MTB_API int32_t mtb_set_camera_subjects(uint32_t off_mask);
/* CPU creation config: after set_slot, before create_fighters. level 0 = human,
 * 1..9 = Melee Versus brain 4. Live changes rejected; reset clears config.
 * set_slot of a character clears the level, and closing a slot clears it too. */
MTB_API int32_t mtb_set_slot_cpu(int32_t slot, int32_t level);
/* ==== hits on Nana (v2.50 r4) ==== the host's hits on the second Ice Climber. Until now the bridge knew the main fighter only:
 * victim_sub 1 was refused (MTB_E_HIT), so an enemy that touched just Nana did nothing.
 *  - mtb_apply_hit / mtb_apply_hit_effect / mtb_apply_elemental_hit take victim_sub MTB_SUB_PARTNER: the slot's partner by
 *    mtb_nana.c's rule (entity 1 of kind MTB_FTKIND_NANA). MTB_E_NO_FIGHTER when the slot has none (any other fighter, and the
 *    inactive Zelda / Sheik); any other sub stays MTB_E_HIT.
 *  - The hit is drained in HER Fighter_procAttackColl by the same rules as the main fighter's: her shield, her intangibility,
 *    her percent, knockback and hitlag, her KO. The main fighter is never touched by it; a hit on both is two requests. Asleep
 *    (the Sleep state, after her KO) the game runs no attack collision for her: the hit expires. Held by a fighter: dropped,
 *    counted in `intangible`.
 *  - mtb_read_hurtboxes_sub(slot, sub, out, cap) / mtb_read_hit_stats_sub(slot, sub, out): mtb_read_hurtboxes and
 *    mtb_read_hit_stats_slot for one entity; sub MTB_SUB_MAIN = those two exactly. Without a partner: 0 capsules, zero counters.
 *    mtb_read_hit_stats_slot keeps counting the main fighter's hits only; mtb_read_hit_stats counts both. PURE.
 * MTB_E_SLOT, MTB_E_ARG (sub, cap, size), MTB_E_FAULTED. A host that finds both exports may send victim_sub 1. */
MTB_API int32_t mtb_read_hurtboxes_sub(int32_t slot, int32_t sub, MtbHurtbox* out, int32_t cap);
MTB_API int32_t mtb_read_hit_stats_sub(int32_t slot, int32_t sub, MtbHitStats* out);
#endif /* MTB_CONTACT_SEAM_H */
