// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// D2a, the contact feedback seam (docs/D2_CONTACT_SEAM_DESIGN.md): after direction A of the hit bridge strikes a Terraria
	/// enemy with a fighter's capsule, the engine is told so (MTB v2.42 mtb_notify_contact) and runs the attacker's ORIGINAL
	/// on-hit logic itself -- attacker hitlag, the action's hit callback (Link's down-air bounce, R11), the rumble. No impulse
	/// is faked here. The pure parts (who may report, what is reported) are testable outside the mod.
	///
	/// R29: only HUMAN fighters report (slot 0, the local player, and the planned human slots 1..3); CPU dummies and the lab
	/// rival never do, and the engine refuses their slot anyway (mtb_set_contact_slots, re-sent after every creation).
	/// Items and the thrown hitbox are not reported in this version (the engine answers MTB_E_UNSUPPORTED to them).
	/// </summary>
	public static class ContactFeedback
	{
		public const int MaxSlots = 4;

		private static uint _seq;
		private static object _maskSession;
		private static int _maskSpawns = -1;
		private static uint _lastMask = uint.MaxValue;
		private static bool _warned;

		// ---------------------------------------------------------------- pure policy

		/// <summary>Bit i set when slot i is a human fighter: slot 0 always, 1..3 only when the plan says so.</summary>
		public static uint HumanMask(Func<int, bool> isHuman)
		{
			uint mask = 1u;
			for (int slot = 1; slot < MaxSlots; slot++)
				if (isHuman(slot))
					mask |= 1u << slot;
			return mask;
		}

		/// <summary>The same mask straight from the session, without a delegate (it is asked every engine step; d2d-reflect review R1).</summary>
		public static uint HumanMask(EngineSession s)
		{
			uint mask = 1u;
			for (int slot = 1; slot < MaxSlots; slot++)
				if (s.IsHuman(slot))
					mask |= 1u << slot;
			return mask;
		}

		/// <summary>
		/// True when this capsule may be reported: a FIGHTER's own capsule (not an item, not the thrown hitbox), of a slot in the
		/// human mask. A CPU's capsule (slot outside the mask) is never reported (R29).
		/// </summary>
		public static bool MayReport(int ownerKind, int ownerSlot, uint flags, uint humanMask)
			=> ownerKind == HitBridgeNative.OwnerFighter
			   && ownerSlot >= 0 && ownerSlot < MaxSlots
			   && (flags & HitBridgeNative.HbThrown) == 0
			   && (flags & HitBridgeNative.HbSub) == 0   // v2.45: the seam serves the MAIN fighter only; Nana's capsules are never reported
			   && ((humanMask >> ownerSlot) & 1u) != 0;

		/// <summary>
		/// v2.45 (task d2e-native): true when this capsule is a DETECTION capsule the engine may be told about: a fighter's own Inert
		/// capsule (Captain Falcon's and Ganondorf's side-B start, Peach's bomber), reportable by the rule above, with a DLL that takes
		/// MTB_CONTACT_DETECT.
		/// </summary>
		public static bool MayDetect(int ownerKind, int ownerSlot, uint flags, uint humanMask, bool detectAvailable)
			=> detectAvailable && (flags & HitBridgeNative.HbInert) != 0 && MayReport(ownerKind, ownerSlot, flags, humanMask);

		/// <summary>
		/// The contact the engine gets: the capsule's own identity (slot, index, group, activation, attack), the attacker's action
		/// state when the capsule was read (the engine drops the contact if the action changed) and the victim's identity.
		/// </summary>
		public static MtbContact Build(in MtbHitbox h, uint applyFrame, int actionState, uint victimKind, int victimIndex, uint victimGen, uint seq) => new MtbContact
		{
			ActionState = actionState,
			ApplyFrame = applyFrame,
			AttackerSlot = h.OwnerSlot,
			OwnerKind = h.OwnerKind,
			ItemUid = h.ItemUid,
			HitboxIndex = h.Index,
			Group = h.Group,
			Activation = h.Activation,
			AttackId = h.AttackId,
			AttackInstance = h.AttackInstance,
			Damage = h.Damage,
			VictimKind = victimKind,
			VictimIndex = victimIndex,
			VictimGen = victimGen,
			Seq = seq,
		};

		// ---------------------------------------------------------------- the engine

		/// <summary>True when the DLL has the seam and the option is on (binds once; one log line when the DLL lacks it).</summary>
		public static bool Active(bool optionEnabled, Action<string> log)
		{
			if (!optionEnabled)
				return false;
			if (ContactSeamNative.Available)
				return true;
			if (!MeleeCore.IsLoaded)
				return false;
			if (ContactSeamNative.TryBind())
			{
				log?.Invoke($"[contact seam] on: {MeleeCore.LoadedPath} has the MTB v2.42 contact exports");
				return true;
			}
			if (!_warned)
			{
				_warned = true;
				log?.Invoke($"[contact seam] off: {ContactSeamNative.Why}. Attacker-side on-hit logic (hitlag, Link's down-air bounce) " +
				            "does not run on Terraria enemies until a v2.42 melee_core.dll is installed.");
			}
			return false;
		}

		/// <summary>Re-declares the human slots to the engine after every session or creation (mtb_reset restores its default).</summary>
		public static void SyncSlots(EngineSession s, Action<string> log)
		{
			if (s == null || !ContactSeamNative.Available)
				return;
			uint mask = HumanMask(s);
			if (ReferenceEquals(_maskSession, s) && _maskSpawns == s.Spawns && _lastMask == mask)
				return;
			int rc = ContactSeamNative.SetSlots(mask);
			if (rc < 0)
				log?.Invoke($"[contact seam] mtb_set_contact_slots({mask:X}): {ContactSeamNative.Describe(rc)}");
			_maskSession = s;
			_maskSpawns = s.Spawns;
			_lastMask = mask;
		}

		/// <summary>
		/// Reports one resolved strike. Returns the engine's code (0 queued, 1 duplicate, negative refused) or null when nothing
		/// was reported (policy, or the attacker's action state is not readable). applyFrame = the next step
		/// (EngineSession.State.Frame after the step the capsule was read); actionState = that state's ActionState.
		/// </summary>
		public static int? Report(EngineSession s, in MtbHitbox h, uint applyFrame, int? actionState, uint victimKind, int victimIndex, uint victimGen)
		{
			if (s == null || actionState == null || !ContactSeamNative.Available || !MayReport(h.OwnerKind, h.OwnerSlot, h.Flags, HumanMask(s)))
				return null;
			MtbContact c = Build(in h, applyFrame, actionState.Value, victimKind, victimIndex, victimGen, ++_seq);
			return ContactSeamNative.Notify(ref c);
		}

		/// <summary>
		/// v2.45 (task d2e-native): reports that a DETECTION capsule (Inert, damage 0) touched a host victim. The engine then takes the
		/// branch it takes for a fighter victim (Falcon's / Ganondorf's uppercut, Peach's explosion; mtb.h "d2e-native (v2.45)" 1) and
		/// the follow-up damage reaches the victim through direction A as usual. Same return as <see cref="Report"/>.
		/// </summary>
		public static int? ReportDetect(EngineSession s, in MtbHitbox h, uint applyFrame, int? actionState, uint victimKind, int victimIndex, uint victimGen)
		{
			if (s == null || actionState == null || !ContactSeamNative.Available
			    || !MayDetect(h.OwnerKind, h.OwnerSlot, h.Flags, HumanMask(s), ContactSeamNative.DetectAvailable))
				return null;
			MtbContact c = Build(in h, applyFrame, actionState.Value, victimKind, victimIndex, victimGen, ++_seq);
			c.Damage = 0f;
			c.Flags = ContactSeamNative.ContactDetect;
			return ContactSeamNative.Notify(ref c);
		}

		/// <summary>A new world or a mod reload: the engine's mask will be re-sent.</summary>
		public static void Reset()
		{
			_maskSession = null;
			_maskSpawns = -1;
			_lastMask = uint.MaxValue;
		}
	}
}
