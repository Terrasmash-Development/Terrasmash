// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// R09: when a Terrasmash fight on the arena anchor (key G: Smash rules, stocks) is over. Decided once per step from ONE snapshot
	/// of every participant (engine slots 0..3: P1, the plan's local humans and CPU dummies); no port is privileged. Before, nothing
	/// judged this fight but P1's own elimination (ModesPlayer), so P2-P4 could be out and the fight went on until P1 fell.
	///  - Nobody human standing (every human out, CPU dummies or not): over, boss or no boss.
	///  - A Terraria boss active: nothing else ends it (the fight goes on until the last player standing falls).
	///  - No boss: Melee's own end (gm_GetFFAOutcome, as the original modes' referee CpuDummyRules.Judge): over when at most one
	///    fighter is left standing (with teams: at most one team), any port. With two players that is the first one out.
	///  - Everybody on one team (a cooperative party): nobody to beat, so only the first rule ends it.
	/// THIS FILE IS TERRARIA-FREE (the synthetic tests compile it with CpuDummyRules.cs).
	/// </summary>
	public static class AnchorFightRules
	{
		public enum Verdict
		{
			/// <summary>The fight goes on.</summary>
			Playing,
			/// <summary>No human participant is standing.</summary>
			AllOut,
			/// <summary>At most one fighter (or team) is standing: over unless a boss is active.</summary>
			LastStanding,
		}

		/// <summary>
		/// The verdict of one snapshot, BEFORE the boss rule (the caller asks for the boss only on <see cref="Verdict.LastStanding"/>).
		/// <paramref name="slots"/>: by engine slot; Human is true for P1 and the plan's local humans. <paramref name="teamOfSlot"/>:
		/// null without teams. <paramref name="winnerSlot"/>: the one standing (-1 = nobody, or a team end).
		/// </summary>
		public static Verdict Judge(CpuDummyRules.SlotRead[] slots, int[] teamOfSlot, out string why, out int winnerSlot)
		{
			why = null;
			winnerSlot = -1;
			int present = 0, standing = 0, humans = 0, humansStanding = 0, last = -1;
			for (int i = 0; slots != null && i < slots.Length && i < CpuDummyRules.Ports; i++)
			{
				if (!slots[i].Present)
					continue;
				present++;
				humans += slots[i].Human ? 1 : 0;
				if (slots[i].Out)
					continue;
				standing++;
				last = i;
				humansStanding += slots[i].Human ? 1 : 0;
			}
			if (humans == 0)
				return Verdict.Playing;   // nobody to judge
			if (humansStanding == 0)
			{
				why = humans == 1 ? "the player has no stocks left" : "every player is out";
				return Verdict.AllOut;
			}
			if (teamOfSlot != null)
			{
				// One team alone has nobody to beat: a cooperative party, which TERRASMASH lets start (CssSession.Ready). It plays until AllOut.
				if (TeamsPresent(slots, teamOfSlot) < 2 || CpuDummyRules.AliveTeams(slots, teamOfSlot, out int team) > 1)
					return Verdict.Playing;
				why = CpuDummyRules.TeamName(team) + " team is the last one standing";
				return Verdict.LastStanding;
			}
			if (present < 2 || standing > 1)
				return Verdict.Playing;
			winnerSlot = last;
			why = $"one fighter left standing (engine slot {last})";
			return Verdict.LastStanding;
		}

		/// <summary>How many teams took part, the ones that are out included.</summary>
		private static int TeamsPresent(CpuDummyRules.SlotRead[] slots, int[] teamOfSlot)
		{
			int mask = 0;
			for (int i = 0; i < slots.Length && i < CpuDummyRules.Ports; i++)
				if (slots[i].Present) // af-present
					mask |= 1 << System.Math.Clamp(teamOfSlot[i], 0, 2);
			return System.Numerics.BitOperations.PopCount((uint)mask);
		}

		/// <summary>The decision: <see cref="Verdict.AllOut"/> always ends; <see cref="Verdict.LastStanding"/> ends without an active boss.</summary>
		public static bool Ends(Verdict v, bool bossActive) => v == Verdict.AllOut || (v == Verdict.LastStanding && !bossActive);
	}
}
