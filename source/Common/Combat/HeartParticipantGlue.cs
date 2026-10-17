// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Joins local P2-P4 identities to heart drop and pickup. An ephemeral Player is a targeting lease,
	/// not a second Terrarian: it has no inventory, no host HP authority and no heart of its own.
	/// Registry life epochs and native heal Life values are different clocks. This type never compares them.
	/// </summary>
	internal static class HeartParticipantGlue
	{
		internal readonly record struct LifeClocks(int Slot, uint NativeLife, uint NativeGeneration, uint NativeFrame, int RegistryLifeEpoch);

		/// <summary>The registry life epoch and <c>mtb_read_heal_state.Life</c> are not the same counter.</summary>
		internal const bool ClocksAreSameSemantic = false;

		internal static bool IsRegistryBody(Player player) => LocalParticipantRegistry.IsEphemeral(player);

		/// <summary>
		/// A heart reserved for the real host, or for an ephemeral lease of a native human, belongs to the native cohort.
		/// A reservation for any other index stays foreign.
		/// </summary>
		internal static bool ReservationMatchesHost(Player host, int reservedIndex)
		{
			if (host != null && reservedIndex == host.whoAmI) return true;
			if ((uint)reservedIndex >= (uint)Main.maxPlayers) return false;
			return IsRegistryBody(Main.player[reservedIndex]);
		}

		internal static LifeClocks ReadClocks(int slot, in MeleeHealingNative.State native)
		{
			int epoch = -1;
			if (slot >= 0 && LocalParticipantRegistry.Enabled)
				epoch = LocalParticipantRegistry.HandleOfSlot(slot).LifeEpoch;
			return new LifeClocks(slot, native.Life, native.Generation, native.Frame, epoch);
		}
	}
}
