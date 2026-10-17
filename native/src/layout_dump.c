// SPDX-License-Identifier: GPL-3.0-or-later
/* layout_dump.c -- prints the offset and size of every field of the MTB structs, in the same
 * format the C# host prints them, so the two can be diffed. Built with the DLL's compiler. */
#include <stddef.h>
#include <stdio.h>

#include "mtb.h"

#define F(T, f) printf("%s.%s %u %u\n", #T, #f, (unsigned) offsetof(T, f), (unsigned) sizeof(((T*) 0)->f))
#define S(T) printf("%s size %u\n", #T, (unsigned) sizeof(T))

int main(void)
{
    S(MtbAbi);
    F(MtbAbi, magic); F(MtbAbi, version); F(MtbAbi, units_id); F(MtbAbi, abi_size);
    F(MtbAbi, pad_size); F(MtbAbi, state_size); F(MtbAbi, max_verts); F(MtbAbi, max_lines);
    S(MtbAbiV2);
    F(MtbAbiV2, magic); F(MtbAbiV2, version); F(MtbAbiV2, size); F(MtbAbiV2, item_size);
    F(MtbAbiV2, max_slots); F(MtbAbiV2, state_size); F(MtbAbiV2, reserved0); F(MtbAbiV2, reserved1);
    S(MtbPad);
    F(MtbPad, buttons); F(MtbPad, stick_x); F(MtbPad, stick_y); F(MtbPad, cstick_x);
    F(MtbPad, cstick_y); F(MtbPad, trigger_l); F(MtbPad, trigger_r); F(MtbPad, reserved);
    S(MtbFighterState);
    F(MtbFighterState, magic); F(MtbFighterState, version); F(MtbFighterState, size);
    F(MtbFighterState, units_id); F(MtbFighterState, generation); F(MtbFighterState, frame);
    F(MtbFighterState, exists); F(MtbFighterState, char_kind); F(MtbFighterState, fighter_kind);
    F(MtbFighterState, action_state); F(MtbFighterState, action_frame); F(MtbFighterState, facing);
    F(MtbFighterState, pos_x); F(MtbFighterState, pos_y); F(MtbFighterState, self_vel_x);
    F(MtbFighterState, self_vel_y); F(MtbFighterState, kb_vel_x); F(MtbFighterState, kb_vel_y);
    F(MtbFighterState, ground_vel); F(MtbFighterState, airborne); F(MtbFighterState, jumps_used);
    F(MtbFighterState, max_jumps); F(MtbFighterState, floor_line); F(MtbFighterState, percent);
    F(MtbFighterState, hitlag_frames); F(MtbFighterState, shield_health);
    F(MtbFighterState, arena_used); F(MtbFighterState, flags);
    S(MtbItemState);
    F(MtbItemState, uid); F(MtbItemState, kind); F(MtbItemState, msid); F(MtbItemState, anim_frame);
    F(MtbItemState, pos_x); F(MtbItemState, pos_y); F(MtbItemState, vel_x); F(MtbItemState, vel_y);
    F(MtbItemState, facing); F(MtbItemState, scale); F(MtbItemState, life_timer);
    F(MtbItemState, owner_slot); F(MtbItemState, owner_sub); F(MtbItemState, held);
    F(MtbItemState, airborne); F(MtbItemState, reserved);
    /* ==== hit bridge for the CPU dummies (v2.22) ==== */
    S(MtbHurtbox);
    F(MtbHurtbox, size); F(MtbHurtbox, slot); F(MtbHurtbox, index); F(MtbHurtbox, state); F(MtbHurtbox, height);
    F(MtbHurtbox, bone); F(MtbHurtbox, grabbable); F(MtbHurtbox, body_status); F(MtbHurtbox, a_x); F(MtbHurtbox, b_x);
    F(MtbHurtbox, radius); F(MtbHurtbox, flags);
    /* ==== hit bridge (v2.6) ==== */
    S(MtbHitbox);
    F(MtbHitbox, size); F(MtbHitbox, owner_kind); F(MtbHitbox, owner_slot); F(MtbHitbox, item_uid);
    F(MtbHitbox, index); F(MtbHitbox, state); F(MtbHitbox, group); F(MtbHitbox, activation);
    F(MtbHitbox, damage); F(MtbHitbox, radius); F(MtbHitbox, kb_angle); F(MtbHitbox, kb_growth);
    F(MtbHitbox, set_kb); F(MtbHitbox, base_kb); F(MtbHitbox, element); F(MtbHitbox, shield_damage);
    F(MtbHitbox, flags); F(MtbHitbox, unk_count); F(MtbHitbox, pos); F(MtbHitbox, prev); F(MtbHitbox, npc_kb);
    F(MtbHitbox, npc_launch_speed); F(MtbHitbox, attack_id); F(MtbHitbox, attack_instance); F(MtbHitbox, victims);
    F(MtbHitbox, frame); F(MtbHitbox, reserved);
    S(MtbIncomingHit);
    F(MtbIncomingHit, magic); F(MtbIncomingHit, version); F(MtbIncomingHit, size); F(MtbIncomingHit, units_id);
    F(MtbIncomingHit, apply_frame); F(MtbIncomingHit, victim_slot); F(MtbIncomingHit, victim_sub);
    F(MtbIncomingHit, damage); F(MtbIncomingHit, kb_angle); F(MtbIncomingHit, kb_growth); F(MtbIncomingHit, set_kb);
    F(MtbIncomingHit, base_kb); F(MtbIncomingHit, element); F(MtbIncomingHit, hurt_height); F(MtbIncomingHit, src_x);
    F(MtbIncomingHit, src_y); F(MtbIncomingHit, src_vel_x); F(MtbIncomingHit, src_vel_y); F(MtbIncomingHit, flags);
    F(MtbIncomingHit, source_kind); F(MtbIncomingHit, source_index); F(MtbIncomingHit, source_gen);
    F(MtbIncomingHit, seq); F(MtbIncomingHit, reserved);
    S(MtbHitStats);
    F(MtbHitStats, size); F(MtbHitStats, frame); F(MtbHitStats, queued); F(MtbHitStats, applied);
    F(MtbHitStats, shielded); F(MtbHitStats, intangible); F(MtbHitStats, invincible); F(MtbHitStats, log_full);
    F(MtbHitStats, expired); F(MtbHitStats, refused); F(MtbHitStats, pending); F(MtbHitStats, item_dir_threshold);
    F(MtbHitStats, tip_threshold); F(MtbHitStats, kb_to_speed); F(MtbHitStats, last_applied_frame);
    F(MtbHitStats, shield_recorded);
    /* ==== contact feedback (v2.42) ==== */
    S(MtbContact);
    F(MtbContact, magic); F(MtbContact, version); F(MtbContact, size); F(MtbContact, units_id);
    F(MtbContact, apply_frame); F(MtbContact, attacker_slot); F(MtbContact, owner_kind); F(MtbContact, item_uid);
    F(MtbContact, hitbox_index); F(MtbContact, group); F(MtbContact, activation); F(MtbContact, attack_id);
    F(MtbContact, attack_instance); F(MtbContact, damage); F(MtbContact, victim_kind); F(MtbContact, victim_index);
    F(MtbContact, victim_gen); F(MtbContact, flags); F(MtbContact, seq); F(MtbContact, action_state);
    S(MtbContactStats);
    F(MtbContactStats, size); F(MtbContactStats, frame); F(MtbContactStats, queued); F(MtbContactStats, applied);
    F(MtbContactStats, stale_action); F(MtbContactStats, stale_activation); F(MtbContactStats, duplicate);
    F(MtbContactStats, refused); F(MtbContactStats, refused_slot); F(MtbContactStats, expired);
    F(MtbContactStats, pending); F(MtbContactStats, last_applied_frame); F(MtbContactStats, human_mask);
    F(MtbContactStats, last_applied_damage); F(MtbContactStats, reserved0); F(MtbContactStats, reserved1);
    printf("air_jump_refill error=%d mask_bits=4\n", MTB_E_AIR_JUMP_MASK);
    /* ==== NPC grabs, phantom victim and body block (v2.44, agent:d2b-grabs) ==== */
    S(MtbGrab);
    F(MtbGrab, magic); F(MtbGrab, version); F(MtbGrab, size); F(MtbGrab, units_id); F(MtbGrab, apply_frame);
    F(MtbGrab, grabber_slot); F(MtbGrab, phantom_slot); F(MtbGrab, action_state); F(MtbGrab, group);
    F(MtbGrab, activation); F(MtbGrab, x); F(MtbGrab, y); F(MtbGrab, percent); F(MtbGrab, victim_kind);
    F(MtbGrab, victim_index); F(MtbGrab, victim_gen); F(MtbGrab, flags); F(MtbGrab, seq);
    S(MtbGrabState);
    F(MtbGrabState, size); F(MtbGrabState, slot); F(MtbGrabState, exists); F(MtbGrabState, motion_id);
    F(MtbGrabState, grabbing); F(MtbGrabState, partner_slot); F(MtbGrabState, held); F(MtbGrabState, grab_timer);
    F(MtbGrabState, percent); F(MtbGrabState, facing); F(MtbGrabState, kb_vel_x); F(MtbGrabState, kb_vel_y);
    F(MtbGrabState, kb_applied); F(MtbGrabState, kb_angle); F(MtbGrabState, kb_facing); F(MtbGrabState, throw_damage);
    F(MtbGrabState, throw_angle); F(MtbGrabState, throw_kbg); F(MtbGrabState, throw_setkb); F(MtbGrabState, throw_bkb);
    F(MtbGrabState, throw_element); F(MtbGrabState, catch_armed); F(MtbGrabState, catch_kind); F(MtbGrabState, is_phantom);
    F(MtbGrabState, parked); F(MtbGrabState, sleeping); F(MtbGrabState, airborne); F(MtbGrabState, pos_x);
    F(MtbGrabState, pos_y); F(MtbGrabState, body_x); F(MtbGrabState, body_half); F(MtbGrabState, nudge);
    S(MtbBody);
    F(MtbBody, index); F(MtbBody, gen); F(MtbBody, x); F(MtbBody, half_width); F(MtbBody, y); F(MtbBody, height);
    F(MtbBody, flags); F(MtbBody, push);
    S(MtbGrabStats);
    F(MtbGrabStats, size); F(MtbGrabStats, frame); F(MtbGrabStats, queued); F(MtbGrabStats, applied);
    F(MtbGrabStats, refused); F(MtbGrabStats, refused_slot); F(MtbGrabStats, stale); F(MtbGrabStats, expired);
    F(MtbGrabStats, parks); F(MtbGrabStats, creates); F(MtbGrabStats, pushes); F(MtbGrabStats, bodies);
    F(MtbGrabStats, pending); F(MtbGrabStats, human_mask); F(MtbGrabStats, phantom_slot); F(MtbGrabStats, phantom_parked);
    printf("grab errors %d %d %d %d %d\n", MTB_E_GRAB, MTB_E_GRAB_LATE, MTB_E_GRAB_BUSY, MTB_E_GRAB_SLOT, MTB_E_PHANTOM);
    /* ==== d2e-native (v2.45, agent:d2e-native) ==== */
    S(MtbKirbyCopy);
    F(MtbKirbyCopy, size); F(MtbKirbyCopy, fighter_kind); F(MtbKirbyCopy, copy_kind); F(MtbKirbyCopy, flags);
    F(MtbKirbyCopy, attach_part); F(MtbKirbyCopy, reserved);
    printf("d2e flags contact_detect %u hb_sub %u kc %u %u %u turn_dead_zone %g\n", MTB_CONTACT_DETECT, MTB_HBF_SUB,
           MTB_KC_HAT_TREE, MTB_KC_HAT_SHOWN, MTB_KC_PARTS, (double) MTB_TURN_DEAD_ZONE);
    /* ==== d2c-swallow (v2.46, agent:d2c-swallow) ==== */
    S(MtbBury);
    F(MtbBury, magic); F(MtbBury, version); F(MtbBury, size); F(MtbBury, units_id); F(MtbBury, apply_frame);
    F(MtbBury, attacker_slot); F(MtbBury, phantom_slot); F(MtbBury, action_state); F(MtbBury, group); F(MtbBury, activation);
    F(MtbBury, x); F(MtbBury, y); F(MtbBury, percent); F(MtbBury, damage); F(MtbBury, victim_kind); F(MtbBury, victim_index);
    F(MtbBury, victim_gen); F(MtbBury, flags); F(MtbBury, seq); F(MtbBury, reserved);
    S(MtbHealRequest);
    F(MtbHealRequest, size); F(MtbHealRequest, version); F(MtbHealRequest, generation); F(MtbHealRequest, frame);
    F(MtbHealRequest, slot); F(MtbHealRequest, life); F(MtbHealRequest, source_lo); F(MtbHealRequest, source_hi);
    F(MtbHealRequest, source_type); F(MtbHealRequest, amount_stamina); F(MtbHealRequest, amount_percent); F(MtbHealRequest, reserved);
    S(MtbSwallowStats);
    F(MtbSwallowStats, size); F(MtbSwallowStats, frame); F(MtbSwallowStats, swallows_queued); F(MtbSwallowStats, swallows_applied);
    F(MtbSwallowStats, swallows_refused); F(MtbSwallowStats, copy_set); F(MtbSwallowStats, copy_applied); F(MtbSwallowStats, copy_refused);
    F(MtbSwallowStats, preloaded_mask); F(MtbSwallowStats, buries_queued); F(MtbSwallowStats, buries_woken);
    F(MtbSwallowStats, buries_applied); F(MtbSwallowStats, buries_stale); F(MtbSwallowStats, buries_no_floor);
    F(MtbSwallowStats, heals_queued); F(MtbSwallowStats, bury_state);
    printf("d2c errors %d %d %d %d flag_swallow %u copy_kinds 0x%X bury_magic 0x%X land %u\n", MTB_E_SWALLOW, MTB_E_BURY,
           MTB_E_BURY_FLOOR, MTB_E_HEAL, MTB_GRAB_FLAG_SWALLOW, MTB_SWALLOW_COPY_KINDS, MTB_BURY_MAGIC, MTB_BURY_LAND_FRAMES);
    /* ==== d2d-reflect (v2.47, agent:d2d-reflect) ==== */
    S(MtbDeflectState);
    F(MtbDeflectState, size); F(MtbDeflectState, version); F(MtbDeflectState, frame); F(MtbDeflectState, slot);
    F(MtbDeflectState, flags); F(MtbDeflectState, fighter_kind); F(MtbDeflectState, motion_id); F(MtbDeflectState, facing);
    F(MtbDeflectState, reflect_x); F(MtbDeflectState, reflect_y); F(MtbDeflectState, reflect_z); F(MtbDeflectState, reflect_size);
    F(MtbDeflectState, reflect_max_damage); F(MtbDeflectState, reflect_damage_mul); F(MtbDeflectState, reflect_speed_mul);
    F(MtbDeflectState, absorb_x); F(MtbDeflectState, absorb_y); F(MtbDeflectState, absorb_z); F(MtbDeflectState, absorb_size);
    F(MtbDeflectState, scale_y); F(MtbDeflectState, shield_x); F(MtbDeflectState, shield_y); F(MtbDeflectState, shield_size);
    F(MtbDeflectState, reserved);
    S(MtbDeflectProbe);
    F(MtbDeflectProbe, size); F(MtbDeflectProbe, version); F(MtbDeflectProbe, slot); F(MtbDeflectProbe, x0); F(MtbDeflectProbe, y0);
    F(MtbDeflectProbe, x1); F(MtbDeflectProbe, y1); F(MtbDeflectProbe, radius);
    S(MtbDeflect);
    F(MtbDeflect, magic); F(MtbDeflect, version); F(MtbDeflect, size); F(MtbDeflect, units_id); F(MtbDeflect, apply_frame);
    F(MtbDeflect, slot); F(MtbDeflect, kind); F(MtbDeflect, damage); F(MtbDeflect, src_x); F(MtbDeflect, src_y); F(MtbDeflect, vel_x);
    F(MtbDeflect, vel_y); F(MtbDeflect, counts); F(MtbDeflect, victim_index); F(MtbDeflect, victim_gen); F(MtbDeflect, seq);
    S(MtbDeflectStats);
    F(MtbDeflectStats, size); F(MtbDeflectStats, frame); F(MtbDeflectStats, queued); F(MtbDeflectStats, reflected);
    F(MtbDeflectStats, over); F(MtbDeflectStats, absorbed); F(MtbDeflectStats, absorbed_counted); F(MtbDeflectStats, stale_bubble);
    F(MtbDeflectStats, duplicate); F(MtbDeflectStats, refused); F(MtbDeflectStats, refused_slot); F(MtbDeflectStats, expired);
    F(MtbDeflectStats, countered); F(MtbDeflectStats, last_frame); F(MtbDeflectStats, feedback_flags); F(MtbDeflectStats, pending);
    printf("d2d errors %d %d %d %d magic 0x%X dfs 0x%X 0x%X 0x%X 0x%X 0x%X 0x%X 0x%X 0x%X vfb %u\n", MTB_E_DEFLECT,
           MTB_E_DEFLECT_LATE, MTB_E_DEFLECT_QUEUE, MTB_E_DEFLECT_SLOT, MTB_DEFLECT_MAGIC, MTB_DFS_REFLECT, MTB_DFS_ABSORB,
           MTB_DFS_ABSORB_REFL, MTB_DFS_KEEP_OWNER, MTB_DFS_BEHAVIOR, MTB_DFS_COUNTER, MTB_DFS_FRONT_ONLY, MTB_DFS_STALE,
           MTB_VFB_COUNTER);
    /* v2.49 batch (agent:native-v249) */
    S(MtbPhantomPool);
    F(MtbPhantomPool, size); F(MtbPhantomPool, engine_slots); F(MtbPhantomPool, phantom_mask); F(MtbPhantomPool, parked_mask);
    F(MtbPhantomPool, held_mask); F(MtbPhantomPool, bury_mask); F(MtbPhantomPool, free_mask); F(MtbPhantomPool, reserved);
    S(MtbKoWorld);
    F(MtbKoWorld, size); F(MtbKoWorld, seed); F(MtbKoWorld, melee_seed); F(MtbKoWorld, particles); F(MtbKoWorld, generators);
    F(MtbKoWorld, pending); F(MtbKoWorld, spawned); F(MtbKoWorld, passes);
    printf("v249 engine_slots %d phantom_max %d grab_flag_sub 0x%X hif_shield_only 0x%X\n", MTB_ENGINE_SLOTS, MTB_PHANTOM_MAX,
           MTB_GRAB_FLAG_SUB, MTB_HIF_SHIELD_ONLY);
    /* v2.50 (agent:phantoms-unlimited) */
    S(MtbPhantomEntry);
    F(MtbPhantomEntry, handle); F(MtbPhantomEntry, flags); F(MtbPhantomEntry, generation); F(MtbPhantomEntry, holder_slot);
    F(MtbPhantomEntry, holder_sub); F(MtbPhantomEntry, motion_id); F(MtbPhantomEntry, parked_frame); F(MtbPhantomEntry, reserved);
    S(MtbPhantomPool2);
    F(MtbPhantomPool2, size); F(MtbPhantomPool2, capacity); F(MtbPhantomPool2, handle_base); F(MtbPhantomPool2, identity_slot);
    F(MtbPhantomPool2, made_mask); F(MtbPhantomPool2, parked_mask); F(MtbPhantomPool2, held_mask); F(MtbPhantomPool2, bury_mask);
    F(MtbPhantomPool2, camera_free); F(MtbPhantomPool2, logical_buries); F(MtbPhantomPool2, refused); F(MtbPhantomPool2, parks);
    S(MtbBuryState);
    F(MtbBuryState, size); F(MtbBuryState, victim_index); F(MtbBuryState, victim_gen); F(MtbBuryState, attacker_slot);
    F(MtbBuryState, seq); F(MtbBuryState, state); F(MtbBuryState, motion_id); F(MtbBuryState, timer); F(MtbBuryState, x);
    F(MtbBuryState, y); F(MtbBuryState, floor_line); F(MtbBuryState, enter_frame); F(MtbBuryState, end_frame);
    F(MtbBuryState, apply_frame); F(MtbBuryState, flags); F(MtbBuryState, reserved);
    printf("v250 handle_base %d pool_max %d id_slot %d cam_reserve %d bury_flag_logical 0x%X lbury_max %d e_bury_full %d\n",
           MTB_PHANTOM_HANDLE_BASE, MTB_PHANTOM_POOL_MAX, MTB_PHANTOM_ID_SLOT, MTB_PHANTOM_CAM_RESERVE, MTB_BURY_FLAG_LOGICAL,
           MTB_LBURY_MAX, MTB_E_BURY_FULL);

    return 0;
}
