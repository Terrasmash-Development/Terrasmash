// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// The stocks, time limit and stamina HP of the match in progress, taken when it starts. They are never written into ModesConfig
	/// (Mod Configuration shows and saves the player's own numbers) and a change made mid-match waits for the next start.
	/// Without a match every reader gets the player's own value. Terraria-free.
	/// </summary>
	public static class MatchNumbers
	{
		public readonly struct Values
		{
			public readonly int Stocks, TimeLimitSeconds, StaminaHp;
			public Values(int stocks, int time, int hp) { Stocks = stocks; TimeLimitSeconds = time; StaminaHp = hp; }
		}

		private static Values? _held;

		/// <summary>A match starts. The plan's numbers win (stocks under 1 or a negative time are "not chosen": the player's own; time 0 is no limit).</summary>
		public static void Latch(int planStocks, int planTime, int ownStocks, int ownTime, int ownHp)
			=> _held = new Values(planStocks >= 1 ? Math.Clamp(planStocks, 1, 99) : ownStocks,
				planTime >= 0 ? Math.Clamp(planTime, 0, 5999) : ownTime, ownHp);

		public static void Release() => _held = null;

		/// <summary>For a creation staged before its match is published (and undone if it fails).</summary>
		public static Values? Save() => _held;
		public static void Restore(Values? values) => _held = values;

		public static int Stocks(int own) => _held?.Stocks ?? own;
		public static int TimeLimit(int own) => _held?.TimeLimitSeconds ?? own;
		public static int StaminaHp(int own) => _held?.StaminaHp ?? own;
	}
}
