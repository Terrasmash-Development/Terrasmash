// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Combat
{
	public static class TerrarianPvpPolicy
	{
		public static bool Allows(bool enabled, bool local, bool selected, bool alive, bool participant,
			bool sameTeam, bool friendlyFire, bool targeting)
			=> enabled && local && selected && alive && participant && (!sameTeam || (friendlyFire && !targeting));

		/// <summary>
		/// Ticks without another hit after one that stuns him: always longer than the stun, so he can act before the next one. With a
		/// fixed 20 a CPU held him in the corner of a hole for as long as it kept attacking.
		/// </summary>
		public static int Immunity(int stun) => Math.Max(20, stun + 15);

		/// <summary>
		/// The holder keeps him unless he is hurt (75-91), his shield breaks (205-211), he is frozen (325, 326), or another fighter
		/// holds or throws him, or he dodges or hangs from a ledge (223-304 but teetering and taunts).
		/// </summary>
		public static bool CanHold(int action) => action is 245 or 246 or 264 or 265 ||   // teetering and taunts
			action is not (>= 75 and <= 91 or >= 205 and <= 211 or >= 223 and <= 304 or 325 or 326);   // 325, 326: frozen

		public static int Hp(float damage) => !float.IsFinite(damage) || damage <= 0 ? 0
			: Math.Max(1, (int)MathF.Round(Math.Min(500, damage) * 3));
	}
}
