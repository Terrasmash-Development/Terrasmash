// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>Which way a closed door swings for a fighter walking into it (Terraria-free, tools/damage/DoorRuleTests.cs).</summary>
	public static class DoorOpenRule
	{
		/// <summary>
		/// Away from the walker first, then the other way, as Terraria's own right click and auto door do: a table, a torch or a
		/// block behind the door stops the leaf from swinging that way, not from opening. <paramref name="open"/> opens toward
		/// the direction it is given (WorldGen.OpenDoor) and says whether it did.
		/// </summary>
		public static bool Open(int direction, Func<int, bool> open)
			=> open(direction) || open(-direction); // door-both
	}
}
