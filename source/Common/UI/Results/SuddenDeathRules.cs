// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Results
{
	/// <summary>VS Sudden Death: only tied first places return, one stock at 300 percent. Original counters survive.</summary>
	public sealed class SuddenDeathRules
	{
		public const int Stocks = 1, Percent = 300;
		public bool Active { get; private set; }
		public bool Teams { get; private set; }
		public ResultPlayer[] Original { get; private set; } = Array.Empty<ResultPlayer>();
		public readonly bool[] Participants = new bool[ResultPlayer.Slots];

		public bool Begin(ResultPlayer[] players, Standings.Rules rules, bool teams, int endFrame = int.MaxValue)
		{
			Reset();
			if (players == null || rules == Standings.Rules.Stamina) return false;
			int groups = 0, firstTeam = -1;
			foreach (var p in players)
				if (p.Present && p.Rank == 0 && (rules != Standings.Rules.Stock || p.Stocks > 0 || p.ElimFrame >= endFrame))
				{
					Participants[p.Port] = true;
					if (!teams) groups++;
					else if (firstTeam < 0) { firstTeam = p.Team; groups = 1; }
					else if (p.Team != firstTeam) groups = 2;
				}
			if (groups < 2) { Reset(); return false; }
			Original = players;
			Teams = teams;
			return Active = true;
		}

		/// <summary>-2: several sides remain; -1: simultaneous KO (repeat); otherwise the surviving port.</summary>
		public int Survivor(bool[] alive)
		{
			int winner = -1;
			foreach (var p in Original)
				if (Participants[p.Port] && alive[p.Port])
				{
					if (winner >= 0 && (!Teams || p.Team != Original[winner].Team)) return -2;
					winner = p.Port;
				}
			return winner;
		}

		public ResultPlayer[] Resolve(int winner, ResultPlayer[] round = null)
		{
			if (!Active || winner < 0 || winner >= Original.Length || !Participants[winner]) return null;
			int team = Original[winner].Team;
			foreach (var p in Original)
				if (p.Present && p.Rank == 0)
				{
					bool wins = Teams ? p.Team == team : p.Port == winner;
					// Original ranks already count all tied leaders. Keep every other rank and tiebreak place.
					// gm_80166CCC merges only original leaders; teams share their round's placing.
					int rank = wins ? 0 : 1;
					if (round != null)
					{
						int count = 0;
						var seenTeams = new bool[5];
						bool found = false;
						foreach (var r in round)
							if (r.Present)
							{
								if (!Teams) count++;
								else if (!seenTeams[r.Team]) { seenTeams[r.Team] = true; count++; }
								if (Teams ? r.Team == p.Team : r.Port == p.Port) { rank = r.Rank; found = true; }
							}
						if (!found) rank = count;
					}
					p.Rank = rank;
					p.Place = p.Rank; // internal places are zero-based, as gm_80165D60
				}
			Active = false;
			return Original;
		}

		public void Reset()
		{
			Active = Teams = false;
			Original = Array.Empty<ResultPlayer>();
			Array.Clear(Participants, 0, Participants.Length);
		}
	}
}
