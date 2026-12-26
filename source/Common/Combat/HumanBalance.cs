// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	public static class HumanBalance
	{
		// Slot zero is the host human; planned slots also include CPU fighters.
		public static bool Applies(EngineSession session, int slot) => slot == 0 || session?.IsHuman(slot) == true;

		/// <summary>
		/// PvE numbers for a hit. Humans stay on <see cref="Applies"/>. An authorized CPU passes <paramref name="cpuCombat"/>
		/// and uses the same curve; false leaves the legacy result, including every CPU while the option is off.
		/// An ownerless article passes slot -1: the curve applies only when the caller already resolved balance from provenance.
		/// </summary>
		public static bool Pve(EngineSession session, int slot, bool cpuCombat)
		{
			if (Applies(session, slot))
				return true;
			// cpu-enemies-balance: authorized CPU, including a released article whose provenance already resolved balance.
			// A false flag leaves Applies, which is every result from before this option.
			if (!cpuCombat || session == null)
				return false;
			if (slot < 0)
				return true; // cpu-enemies-balance
			return slot > 0 && slot < 4 && !session.IsHuman(slot);
		}
	}
}
