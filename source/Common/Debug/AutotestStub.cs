// SPDX-License-Identifier: GPL-3.0-or-later
// The published mod does not carry the CPU autotest, a lab harness that only runs when MELEE_AUTOTEST is set on the developer's
// lab. These are the members the mod's own files read, with the values they have in a normal game, where the autotest is off.
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Debug.Autotest
{
	public static class AutotestDirector
	{
		/// <summary>The autotest never drives the pad.</summary>
		public static bool Driving => false;
		public static MeleePad Pad => default;

		/// <summary>No CPU brain for slot 0 or for a lab rival.</summary>
		public static int Slot0Level => 0;
		public static int RivalLevel => 0;

		/// <summary>Every port keeps the brain level the match plan gave it.</summary>
		public static int HumanBrain(int port, bool human, int level) => level;

		/// <summary>There is no lab world.</summary>
		public static bool WorldRun(string lab, string autotest, string saveDir) => false;
	}
}
