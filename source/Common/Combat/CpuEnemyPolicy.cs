// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// cpu-enemies phase 1. The Terrasmash option is captured for a session (<see cref="Capture"/>); while that capture is
	/// open, a declared CPU may trade combat hits with Terraria enemies. Targeting, healing, loot and the other permissions
	/// stay off. A closed session (missing option, explicit false, or any mode that is not Terrasmash) grants nothing.
	/// Terraria-free: the synthetic suite compiles this file as it ships.
	/// </summary>
	public static class CpuEnemySession
	{
		public static bool Captured { get; private set; }

		/// <summary>True while the captured session is a Terrasmash session.</summary>
		public static bool Terrasmash { get; private set; }

		/// <summary>Combat hits are open only for a captured On inside Terrasmash.</summary>
		public static bool Open => Captured && Terrasmash;

		public static void Capture(bool optionOn, bool terrasmashMode)
		{
			Captured = optionOn;
			Terrasmash = terrasmashMode;
		}

		public static void Clear()
		{
			Captured = false;
			Terrasmash = false;
		}

		/// <summary>Permissions for one fighter. Humans and unknown roles get none from this option; their own rules are unchanged.</summary>
		public static InteractionPolicy.CpuEnemyPermissions ForRole(InteractionPolicy.Role role)
			=> Open && role == InteractionPolicy.Role.Cpu
				? new InteractionPolicy.CpuEnemyPermissions(combat: true, target: false, balance: true, heal: false, loot: false)
				: default;
	}

	/// <summary>
	/// Decisions the hit bridge and the pause tooltip share. Not a second copy of <see cref="InteractionPolicy"/>.
	/// Strike confirms, incoming body hits and the PvE curve ask here. Grabs, detection capsules and defense do not follow combat.
	/// </summary>
	public static class CpuEnemyPolicy
	{
		/// <summary>Shown when the live option and the captured session disagree (design: it waits for the next Terrasmash start).</summary>
		public const string PendingRestart = "It will apply when Terrasmash is restarted.";

		public static string RestartNotice(bool liveOption, bool captured, bool sessionOpen)
			=> sessionOpen && liveOption != captured ? PendingRestart : null;

		/// <summary>Outgoing strike, item, contact, projectile or status. The old human rule, or an authorized CPU. Not a grab and not detection.</summary>
		public static bool MayDeal(bool legacyHuman, bool combatStrike) => legacyHuman || combatStrike; // cpu-enemies-deal

		/// <summary>Catch capsules stay on the human rule. Combat does not open a grab.</summary>
		public static bool MayGrab(bool legacyHuman) => legacyHuman; // cpu-enemies-grab

		/// <summary>Inert detection capsules stay on the human rule. Combat does not report them.</summary>
		public static bool MayDetectCapsule(bool legacyHuman) => legacyHuman; // cpu-enemies-detect

		/// <summary>Enemy contact, a charge and a continuous projectile. A human as before, or an authorized CPU.</summary>
		public static bool BodyMeets(bool human, bool combatContact) => human || combatContact; // cpu-enemies-body

		/// <summary>
		/// Permission of the last explicit owner of an article that is now ownerless. Empty when the session is closed, the slot
		/// is gone, or that slot no longer has the role that owned the article (a recycled port is not that CPU).
		/// </summary>
		public static InteractionPolicy.CpuEnemyPermissions PermissionForLastOwner(bool sessionOpen, int slot, InteractionPolicy.Role observed, InteractionPolicy.Role live)
		{
			if (!sessionOpen || slot < 0 || slot >= InteractionPolicy.MaxSlots || observed != live)
				return default;
			return CpuEnemySession.ForRole(observed);
		}

		/// <summary>
		/// The bridge's citizen / untouchable exclusion (friendly, immortal, town, town pet, town slime, town child, and the same
		/// for anything that does not take damage). Selection and strikes share it so a CPU is never offered a target the bridge
		/// would refuse. Every flag false is a normal enemy.
		/// </summary>
		public static bool NotACombatTarget(bool friendly, bool dontTakeDamage, bool immortal, bool townNpc, bool actsLikeTown, bool townPet, bool townSlime, bool townChild)
			=> friendly || dontTakeDamage || immortal || townNpc || actsLikeTown || townPet || townSlime || townChild;
	}
}
