// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Results
{
    /// <summary>Team scores and placings from gm_1601's fn_80165E7C / 65FA4 / 661E0. Call after individual scores.
    /// Time sums KOs minus falls. Stock and Stamina sum surviving scores, or take the latest elimination when all are out.</summary>
    public static class TeamStandings
    {
        public static void Compute(ResultPlayer[] players, Standings.Rules rules)
        {
            var score = new int[5]; var sub = new uint[5]; var active = new bool[5];
            foreach (var p in players)
            {
                if (!p.Present) continue;
                int t = Math.Clamp(p.Team, 0, 4), s = p.Score;
                active[t] = true; sub[t] += unchecked((uint)p.TieBreak);
                if (rules == Standings.Rules.Time) score[t] += s;
                else if (s < 0) { if (score[t] == 0 || (score[t] < 0 && score[t] < s)) score[t] = s; }
                else score[t] = score[t] < 0 ? s : score[t] + s;
            }
            var rank = new int[5]; var place = new int[5];
            for (int t = 0; t < 5; t++) if (active[t])
                for (int j = 0; j < 5; j++) if (active[j] && t != j && score[t] < score[j]) rank[t]++;
            for (int t = 0; t < 5; t++) if (active[t])
            {
                place[t] = rank[t];
                for (int j = 0; j < 5; j++) if (active[j] && t != j && rank[t] == rank[j] && sub[t] < sub[j]) place[t]++;
            }
            foreach (var p in players) if (p.Present)
            { int t = Math.Clamp(p.Team, 0, 4); p.Rank = rank[t]; p.Place = place[t]; }
        }
    }
}
