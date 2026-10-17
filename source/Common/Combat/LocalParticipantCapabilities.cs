// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Stable read-only capability surface for cooperating systems (the healing work reads participant bodies and
	/// HP through this; mods with an explicit profile may resolve targets). Nothing here mutates: the engine keeps
	/// sole authority over physics, HP and life, and this facade never exposes a mutable Player as authority.
	/// </summary>
	public static class LocalParticipantCapabilities
	{
		/// <summary>Wall of Flesh commands and target consumers are composed with the native capability.</summary>
		public static bool WallOfFleshSupported => NpcTargetWofNative.Available && LocalParticipantConsumers.Ready;
		/// <summary>Real-world Wall of Flesh playtesting remains outstanding.</summary>
		public const bool WofNotTested = true;
		/// <summary>What this build actually adapts. Direct mod readers and world systems outside this list are unsupported.</summary>
		public const string SupportProfile =
			"local-sp-human-p2-p4; vanilla npc selectors, helpers, hostile projectile player loads; GetActivePlayerCount; victim-slot hurt routing";

		public static bool Available => LocalParticipantRegistry.Enabled;
		/// <summary>Connected human participants (P1 included); the difficulty/participation count.</summary>
		public static int ParticipantCount => LocalParticipantRegistry.ParticipantCount;
		/// <summary>Participants with a live body right now; the AI/despawn count.</summary>
		public static int LiveCount => LocalParticipantRegistry.LiveCount;
		public static bool LocalPlayerEligible => LocalParticipantRegistry.LocalEligible;
		public static string ConsumerFailure => LocalParticipantConsumers.Failure;
		public static int RewrittenReads => LocalParticipantConsumers.Reads;

		/// <summary>Immutable per-slot snapshot of the current frame (4 entries: slot 0 = P1, 1..3 = local humans).</summary>
		public static LocalParticipantRegistry.SlotView[] Snapshot() => LocalParticipantRegistry.Snapshot();

		/// <summary>True for the owned ephemeral identities (never for the real P1 or foreign players).</summary>
		public static bool IsEphemeral(Player player) => LocalParticipantRegistry.IsEphemeral(player);

		/// <summary>Resolves a vanilla target index to the identity table entry, or null when out of range.</summary>
		public static Player ResolveTarget(int hostIndex) => LocalParticipantRegistry.Resolve(hostIndex);

		/// <summary>The opaque identity handle of a slot (epoch-qualified; stale handles never validate).</summary>
		public static LocalParticipantRegistry.Handle IdentityOfSlot(int slot) => LocalParticipantRegistry.HandleOfSlot(slot);

		/// <summary>The victim-slot routing key for a published identity (-1 unless owned and live: fail closed).</summary>
		public static int VictimSlotOf(Player player) => LocalParticipantRegistry.SlotOf(player);
	}
}
