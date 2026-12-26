// SPDX-License-Identifier: GPL-3.0-or-later
/* mtb_internal.h -- between the persistent guard (mtb_guard.c, fc_clear.cpp) and the game
 * side (mtb_core.c, osalloc.c, stubs.c), whose statics live in the rollback sections and
 * are restored by mtb_reset. */
#ifndef MTB_INTERNAL_H
#define MTB_INTERNAL_H

#include <stddef.h>
#include <stdint.h>

#include "mtb.h"

#ifdef __cplusplus
extern "C" {
#endif

/* game side: mtb_core.c */
int32_t mtbi_queue_wof(const MtbWofCommand* command);
int32_t mtbi_boot(void);
int32_t mtbi_load_collision(const float* verts, int32_t nverts, const int32_t* lines, int32_t nlines);
int32_t mtbi_create(int32_t ckind, float x, float y, float facing);
int32_t mtbi_step(const MtbPad* pad);
int32_t mtbi_read(MtbFighterState* out);
int32_t mtbi_debug_fault(int32_t kind);
/* v2 */
int32_t mtbi_set_slot(int32_t slot, int32_t ckind, float x, float y, float facing);
int32_t mtbi_create_all(void);
void mtbi_hit_forget_slot(int32_t slot);
int32_t mtbi_replace_slot(int32_t slot, int32_t kind, float x, float y, float facing);
int32_t mtbi_step_pads(const MtbPad* pads, int32_t npads);
int32_t mtbi_read_slot(int32_t slot, MtbFighterState* out);
int32_t mtbi_read_items(MtbItemState* out, int32_t cap);
int32_t mtbi_set_seed(uint32_t seed);
int32_t mtbi_get_seed(int32_t which, uint32_t* out);
int32_t mtbi_read_pose(int32_t src, int32_t id, uint32_t what, void* buf, int32_t cap); /* v2.1 */
int32_t mtbi_set_stage_points(const MtbStagePoint* pts, int32_t n); /* v2.2 */
int32_t mtbi_set_stage_camera(const MtbStageCamera* cam); /* v2.3 */
int32_t mtbi_read_camera(MtbCameraState* out);           /* v2.3 */
int32_t mtbi_set_host_view(const MtbHostView* view);
int32_t mtbi_read_host_offscreen(void);
int32_t mtbi_read_camera_offscreen(void);                /* v2.3 */
void mtbi_draw_effects(void);                            /* v2.5: inside mtbi_step_pads */
int32_t mtbi_set_draw_effects(int32_t mode);             /* v2.5 */
/* ==== collision (v2.7) ==== mtb_coll.c, and its hooks in mtb_core.c */
int32_t mtbi_load_collision_ex(const float* verts, int32_t nverts, const int32_t* lines, int32_t nlines,
                               const MtbCollJoint* joints, int32_t njoints, const int32_t* group_ranges);
void mtbi_coll_remap_save(void);  /* before a live install: the line indices fighters and items hold */
void mtbi_coll_add_ghosts(void* map_coll_data, void* verts, void* lines); /* attempt 2: after the copy, before mpLibLoad */
void mtbi_coll_remap_apply(void); /* after it: carried to the new collision, or to the line's disabled copy */
int mtbi_coll_state(void);        /* mtb_core.c: 0 not booted, 1 booted, 2 fighters exist */
int32_t mtbi_coll_stats(uint32_t* out, int32_t n); /* attempt 3: mtb_debug_collision_stats */
int32_t mtbi_coll_commit(void* map_coll_data, int32_t nlines, int32_t njoints); /* mtb_core.c: install it */
/* ==== effects (v2.10, agent:w1-effects): mtb_fx.c, included by mtb_core.c ==== */
int32_t mtbi_fx_info(MtbFxInfo* out);
int32_t mtbi_read_particles(MtbParticle* out, int32_t cap);
int32_t mtbi_read_effects(MtbEffect* out, int32_t cap);
int32_t mtbi_read_effect_material(uint32_t uid, MtbFxMaterial* out, int32_t cap);
int32_t mtbi_read_fx_banks(MtbFxBank* out, int32_t cap);
/* ==== damage modes (v2.11, agent:w1-modes): mtb_modes.c, included by mtb_core.c ==== */
int32_t mtbi_set_match(const MtbMatch* m);
int32_t mtbi_set_teams(const MtbTeams* teams);
int32_t mtbi_read_slot_match(int32_t slot, MtbSlotMatch* out);
int32_t mtbi_respawn_percent(int32_t slot, float x, float y, float facing);
/* attempt 2 (agent:modes-fix) */
int32_t mtbi_set_slot_carry(int32_t slot, const MtbSlotCarry* c);
int32_t mtbi_respawn_percent_ex(int32_t slot, int32_t which, float x, float y, float facing);
int32_t mtbi_set_camera_follow(const MtbCameraFollow* f); /* v2.13: mtb_cam.c (included by mtb_core.c) */

/* allocator: osalloc.c */
uint32_t mtbo_arena_used(void);
uint32_t mtbo_arena_free(void);
int mtbo_arena_exhausted(void);
void mtbo_record_begin(void);   /* remember the allocations made until mtbo_record_end */
void mtbo_record_end(void);
void mtbo_replay_begin(void);   /* hand the remembered blocks out again, in order, if sizes match */
uint32_t mtbo_replay_end(void); /* returns how many allocations did NOT match (fresh memory) */

/* hardware stubs: stubs.c (generated) */
void mtb_stub_report(void);

/* guard: mtb_guard.c (persistent across mtb_reset) */
unsigned char* mtbg_arena_base(void);
size_t mtbg_arena_size(void);
int mtbg_readable(const void* p, size_t n); /* agent:pose-pure: [p, p+n) in the arena or committed readable memory */
int mtbg_verbose(void);
void mtbg_log(const char* fmt, ...) __attribute__((format(printf, 1, 2)));

/* file cache: fc_clear.cpp (persistent; emptied explicitly by mtb_reset) */
void mtb_fc_clear(void);
size_t mtb_fc_bytes(void);

/* ==== hit bridge (v2.6) ==== mtb_hit.c (game side, rollback statics) */
int32_t mtbi_read_hitboxes(int32_t slot, MtbHitbox* out, int32_t cap);
int32_t mtbi_read_item_hitboxes(uint32_t uid, MtbHitbox* out, int32_t cap);
int32_t mtbi_apply_hit(const MtbIncomingHit* hit);
int32_t mtbi_read_hit_stats(MtbHitStats* out);
void mtbi_hit_begin_step(uint32_t frame); /* mtbi_step_pads, before HSD_GObj_RunProcs (frame = s_frame) */
void mtbi_hit_end_step(uint32_t frame);   /* mtbi_step_pads, after s_frame++ (frame = the new s_frame) */

/* ==== nana (v2.8, agent:w1-nana) ==== */
/* mtb_core.c: mtbi_read_slot for one of the slot's entities (sub 0 = mtbi_read_slot; sub 1 = mtbn_partner's) */
int32_t mtbi_read_slot_entity(int32_t slot, int32_t sub, MtbFighterState* out);
/* mtb_nana.c: the partner rule (an HSD_GObj*, or NULL; void* because the guard sees no game header) and the game side
 * of mtb_read_state_sub. The pose goes through mtbi_read_pose with src MTB_POSE_SRC_SUB. */
void* mtbn_partner(int32_t slot);
int32_t mtbi_read_state_sub(int32_t slot, int32_t sub, MtbFighterState* out);

/* ==== engine residuals 3 (v2.16): mtb_resid3.c ==== */
int32_t mtbi_lifecycle(void);              /* mtb_core.c: 0 none, 1 booted, 2 fighters created */
int32_t mtbi_set_start_lock(int32_t go_frame);
int mtbr3_start_locked(void);              /* the creation leaves the input disabled */
void mtbr3_before_frame(uint32_t frame);   /* at the start of each step, before the procs */
void mtbr3_after_create(void);             /* the end of mtbi_create_all: the lava device */
int32_t mtbi_set_lava(const MtbLava* lava);
int32_t mtbi_set_lava_rects(const MtbLavaRect* rects, int32_t n);
int32_t mtbi_read_lava(MtbLavaState* out);

/* ==== hit bridge for the CPU dummies (v2.22, agent:bridge-dummies): mtb_hit.c ==== */
int32_t mtbi_read_hit_stats_slot(int32_t slot, MtbHitStats* out);
int32_t mtbi_read_hurtboxes(int32_t slot, MtbHurtbox* out, int32_t cap);
int32_t mtbi_read_hit_stats_sub(int32_t slot, int32_t sub, MtbHitStats* out);               /* v2.50 r4 */
int32_t mtbi_read_hurtboxes_sub(int32_t slot, int32_t sub, MtbHurtbox* out, int32_t cap); /* v2.50 r4 */

/* ==== accessory and chain links (v2.19, agent:grapple-links): mtb_grapple.c (included by mtb_core.c) ==== */
int32_t mtbi_count_item_links(uint32_t uid);
int32_t mtbi_read_link_pose(uint32_t uid, int32_t link, uint32_t what, void* buf, int32_t cap);


/* ==== items (v2.20, agent:peach-items): mtb_items.c (game side, rollback statics) ==== */
int32_t mtbi_read_item_ext(uint32_t uid, MtbItemExt* out);
int32_t mtbi_note_item_hit(uint32_t uid, float damage, float x, float y);
int32_t mtbi_read_item_note_stats(uint32_t* out3);
int mtbit_note_kind_ok(int32_t kind);
void mtbit_before_procs(void); /* mtbi_step_pads, before HSD_GObj_RunProcs: applies the queued notes */
/* ==== draw state (v2.21, agent:renderer-2): mtb_draw.c (included by mtb_core.c) ==== */
int32_t mtbi_read_draw_state(int32_t src, int32_t id, int32_t link, void* buf, int32_t cap);

int32_t mtbi_read_slot_stats(int32_t slot, MtbSlotStats* out); /* v2.24 (agent:match-end): mtb_stats.c */
int32_t mtbi_set_article_aim(int32_t slot, int32_t enabled, float x, float y);

void mtbaim_after_procs(void);

int32_t mtbi_read_heal_state(int32_t slot, int32_t sub, MtbHealState* out);
int32_t mtbi_queue_heart(const MtbHeartRequest* request);
#ifdef __cplusplus
}
#endif
#endif

int32_t mtbi_collect_heart(int32_t slot);

void mtbo_recycle_enable(void);



int32_t mtbi_apply_hit_effect(const MtbIncomingHit* hit, uint32_t effect);

int32_t mtbi_ce_set(const MtbCameraExternalFrame*,const MtbCameraExternalPiece*,int32_t);
int32_t mtbi_ce_clear(void);
int32_t mtbi_ce_read(MtbCameraExternalState*);

int32_t mtbi_set_heal_audio(uint32_t enabled);
int32_t mtbi_read_heart_receipt(const MtbHeartRequest* q);

int32_t mtbi_apply_elemental_hit(const MtbIncomingHit* h,uint32_t family);

/* ==== contact feedback (v2.42, agent:d2-contact-u06): mtb_hit.c (game side, rollback statics) ==== */
int32_t mtbi_notify_contact(const MtbContact* c);
int32_t mtbi_read_contact_stats(MtbContactStats* out);
int32_t mtbi_set_contact_slots(uint32_t human_mask);
int32_t mtbi_set_air_jump_refill(uint32_t slot_mask);

/* ==== NPC grabs, phantom victim and body block (v2.44, agent:d2b-grabs): mtb_grab.c (game side, rollback statics) ==== */
int32_t mtbi_phantom_create(int32_t slot); /* mtb_core.c: the creation (as mtb_replace_slot) + mtbgr_phantom_created */
int32_t mtbi_phantom_park(int32_t slot, int32_t force);
int32_t mtbi_grab_phantom(const MtbGrab* g);
int32_t mtbi_read_grab(int32_t slot, MtbGrabState* out);
int32_t mtbi_set_bodies(const MtbBody* bodies, int32_t n, uint32_t slot_mask);
int32_t mtbi_read_bodies(MtbBody* out, int32_t cap);
int32_t mtbi_read_grab_stats(MtbGrabStats* out);
int32_t mtbgr_phantom_slot(void);       /* -1 none (v2.50: the lowest pool handle) */
void mtbgr_on_create(void);            /* mtbi_create_all: forget the phantom (new fighters) */
void mtbgr_forget_slot(int32_t slot);   /* mtbi_replace_slot: the slot's fighter is gone */
void mtbgr_begin_step(uint32_t frame);  /* mtbi_step_pads, before HSD_GObj_RunProcs */
void mtbgr_end_step(uint32_t frame);    /* mtbi_step_pads, after s_frame++ */
int mtbm_stamina_rules(void);           /* mtb_modes.c: the last mtb_set_match asked for stamina rules */
/* ==== d2e-native (v2.45, agent:d2e-native) ==== */
int32_t mtbi_read_kirby_copy(int32_t slot, MtbKirbyCopy* out); /* mtb_core.c: PURE (mtb.h "d2e-native (v2.45)" 3) */
int32_t mtbi_set_article_turn(int32_t slot, int32_t enabled);  /* mtb_items.c: the turn on fire (R21; 5) */
void mtbaim_on_create(void);                                   /* mtbi_create_all: the turn flags are cleared */
/* ==== d2c-swallow (v2.46, agent:d2c-swallow) ==== */
int32_t mtbi_set_swallow_copy(int32_t grabber_slot, int32_t copy_kind); /* mtb_grab.c */
int32_t mtbi_kirby_preload_copies(uint32_t kind_mask);                  /* mtb_grab.c: between steps */
int32_t mtbi_bury_phantom(const MtbBury* b);                            /* mtb_grab.c: queues; applied in mtbgr_begin_step */
int32_t mtbi_read_swallow_stats(MtbSwallowStats* out);                  /* mtb_grab.c */
int32_t mtbi_queue_heal(const MtbHealRequest* q);                       /* mtb_heal.c (included by mtb_core.c) */
uint32_t mtbx_heal_custom_count(void);                                  /* mtb_heal.c: mtb_queue_heal requests accepted */
int mtbi_fighters_ready(void);                                          /* mtb_core.c: after mtb_create_fighters */
/* ==== d2d-reflect (v2.47, agent:d2d-reflect) ==== all in mtb_hit.c (mtb.h "d2d-reflect (v2.47)") */
int32_t mtbi_read_deflect(int32_t slot, MtbDeflectState* out);                   /* PURE */
int32_t mtbi_test_deflect(const MtbDeflectProbe* probe, uint32_t* out_flags);    /* PURE */
int32_t mtbi_notify_deflect(const MtbDeflect* d);                                /* queues; drained by mtbx_hit_drain */
int32_t mtbi_read_deflect_stats(int32_t slot, MtbDeflectStats* out);             /* PURE */
int32_t mtbi_set_victim_feedback(uint32_t flags);
int32_t mtbi_spawn_ko_effect(int32_t slot, float x, float y, float angle, uint32_t flags); /* v2.49 mtb_core.c (ans-camera) */
/* v2.49 batch (agent:native-v249): the phantom pool (row 63), Nana's grab (row 91), the KO explosion's own world (row 115) */
int mtbgr_is_phantom(int32_t slot);                                       /* mtb_grab.c: a phantom lives in that engine slot */
uint32_t mtbgr_phantom_mask(void);                                        /* mtb_grab.c: bit s = a phantom in slot s */
int mtbi_phantom_slot_free(int32_t slot);                                 /* mtb_core.c: mtb_phantom_create would make one there */
int32_t mtbi_read_phantom_pool(MtbPhantomPool* out);                      /* mtb_grab.c, PURE */
int32_t mtbi_read_grab_sub(int32_t slot, int32_t sub, MtbGrabState* out); /* mtb_grab.c, PURE */
int32_t mtbi_read_ko_world(MtbKoWorld* out);                              /* mtb_korng.c, PURE */
/* v2.50 (agent:phantoms-unlimited): the pool outside player_slots, the logical bury (mtb.h "phantoms-unlimited (v2.50)") */
int mtbgr_pool_index(int32_t id);                         /* mtb_grab.c: pool index of a handle, -1 */
int mtbgr_pool_made(int32_t id);                          /* mtb_grab.c: that handle's entry exists */
void* mtbgr_pool_gobj(int index);                         /* mtb_grab.c: the HSD_GObj* of pool entry index, NULL */
int mtbgr_is_phantom_fighter(const void* fp);             /* mtb_grab.c: the Fighter* is a pool phantom (the CPU filter's predicate) */
int mtbgr_pool_index_of_fighter(const void* fp);          /* mtb_grab.c: its pool index, -1 */
uint32_t mtbgr_camera_free(void);                         /* mtb_grab.c: free camera subjects (Camera_80029044's list) */
void mtbgr_phantom_created(int32_t id, void* gobj);       /* mtb_grab.c, after mtb_core.c's creation: stores and parks it */
void mtbgr_pool_refused(void);                            /* mtb_grab.c: counts a refused creation */
int32_t mtbi_read_phantom_pool2(MtbPhantomPool2* out, MtbPhantomEntry* entries, int32_t cap); /* mtb_grab.c, PURE */
int32_t mtbi_read_buries(MtbBuryState* out, int32_t cap);  /* mtb_grab.c, PURE */
int32_t mtbi_bury_release(int32_t victim_index, uint32_t victim_gen); /* mtb_grab.c, between steps */

int32_t mtbi_set_camera_subjects(uint32_t off_mask); /* v2.50 combined camera subjects */
int32_t mtbi_set_slot_cpu(int32_t slot, int32_t level); /* mtb_core.c: level 0 human, 1..9 Versus brain 4; ST_BOOTED only */
