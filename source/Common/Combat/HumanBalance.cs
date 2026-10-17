// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
	public static class HumanBalance
	{
		// Slot zero is the host human; planned slots also include CPU fighters.
		public static bool Applies(EngineSession session, int slot) => slot == 0 || session?.IsHuman(slot) == true;
	}
}
