// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	public static partial class HitBridge
	{
		/// <summary>What <see cref="TryStrike"/> obeys for one capsule, before geometry. Grabs and detection stay on the human rule.</summary>
		public readonly struct CapsuleGate
		{
			public readonly bool Deal, Grab, Detect, Pve;

			public CapsuleGate(bool deal, bool grab, bool detect, bool pve)
			{
				Deal = deal;
				Grab = grab;
				Detect = detect;
				Pve = pve;
			}
		}

		/// <summary>The contact-slot hook <see cref="HitBridge"/>'s static constructor installs. A closed session adds no slot.</summary>
		public static void InstallStrikeConfirm()
		{
			ContactFeedback.DuelSlot = (session, slot) => TerrarianDuel.Active && session.IsDummy(slot);
			ContactFeedback.StrikeConfirm = (session, slot) =>
				InteractionPolicyHost.Permissions(session, slot).AllowsFighterNpc(InteractionPolicy.Operation.Strike);
		}

		/// <summary>
		/// Direction A, one capsule, the decisions before any NPC is touched. <see cref="TryStrike"/> calls this and follows it.
		/// <see cref="CapsuleGate.Pve"/> is the curve damage and burn use, including a released article's last owner.
		/// </summary>
		public static CapsuleGate DecideStrike(EngineSession s, in MtbHitbox h)
		{
			bool human = s != null && s.IsHuman(h.OwnerSlot);
			bool legacy = NpcStunHits.MayAffectNpc(h.OwnerSlot, human);
			bool cpuDeal = InteractionPolicyHost.Permissions(s, h.OwnerSlot).AllowsFighterNpc(InteractionPolicy.Operation.Strike);
			bool deal = CpuEnemyPolicy.MayDeal(legacy, cpuDeal); // cpu-enemies-bridge-deal
			bool catchCap = h.OwnerKind == HitBridgeNative.OwnerFighter && (h.Flags & HitBridgeNative.HbCatch) != 0;
			bool inert = h.OwnerKind == HitBridgeNative.OwnerFighter && (h.Flags & HitBridgeNative.HbInert) != 0
				&& (h.Flags & (HitBridgeNative.HbSub | HitBridgeNative.HbThrown)) == 0;
			bool grab = deal && catchCap && CpuEnemyPolicy.MayGrab(legacy);
			bool detect = deal && !catchCap && inert && CpuEnemyPolicy.MayDetectCapsule(legacy);
			bool curve = HumanBalance.Pve(s, h.OwnerSlot, InteractionPolicyHost.CpuBalance(s, in h));
			return new CapsuleGate(deal, grab, detect, curve);
		}

		/// <summary>The citizen exclusion <see cref="Hittable"/> uses. Every flag false is a normal enemy.</summary>
		public static bool Excluded(bool friendly, bool dontTakeDamage, bool immortal, bool townNpc, bool actsLikeTown, bool townPet, bool townSlime, bool townChild)
			=> CpuEnemyPolicy.NotACombatTarget(friendly, dontTakeDamage, immortal, townNpc, actsLikeTown, townPet, townSlime, townChild);
	}
}
