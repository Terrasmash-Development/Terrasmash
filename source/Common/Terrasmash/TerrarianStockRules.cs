// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Terrasmash
{
	// All observations for one life share a single latch (PreKill can run repeatedly
	// before PostUpdate sees the blast zone). Only a completed respawn opens it.
	public sealed class TerrarianStockRules
	{
		public int Stocks { get; private set; }
		public int Delay { get; private set; }
		public bool Waiting => Delay > 0 || Stocks == 0;

		public TerrarianStockRules(int stocks) => Stocks = Math.Clamp(stocks, 1, 99);

		/// <summary>Why a Terrarian Stock start cannot go on (for the log), or null.</summary>
		public static string Refusal(bool stockPvpHost, bool singleplayer, bool option, bool bridge, bool arena, bool rival)
			=> !stockPvpHost ? "the plan is not a PvP Stock with P1 as the Terrarian"
				: !singleplayer ? "not single player"
				: !option ? "PvP with the Terrarian is off"
				: !bridge ? "the hit bridge is off"
				: !arena ? "no arena blast zones"
				: !rival ? "no rival on P2-P4"
				: null;

		public bool Lose()
		{
			if (Waiting) return false;
			if (--Stocks > 0) Delay = 60;
			return true;
		}

		public bool RespawnDue() => Delay > 0 && --Delay == 0;

		public static bool Over(int aliveMask, int[] teams)
		{
			int first = -1;
			for (int i = 0; i < 4; i++)
			{
				if ((aliveMask & (1 << i)) == 0) continue;
				if (first >= 0 && (teams == null || teams[i] != teams[first])) return false;
				first = i;
			}
			return true;
		}
	}
}
