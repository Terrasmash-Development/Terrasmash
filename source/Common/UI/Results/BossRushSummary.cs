// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;

namespace MeleeTerraria.Common.UI.Results
{
	/// <summary>How a boss of the run ended, as the results list it.</summary>
	public enum BossRushRowEnd
	{
		/// <summary>The boss died.</summary>
		Beaten,
		/// <summary>The run was lost to it (or ended on it for another reason): the boss that won.</summary>
		Lost,
		/// <summary>The player skipped the round (the "next round" key).</summary>
		Skipped,
		/// <summary>The boss vanished and could not be brought back: the round ended without a win.</summary>
		Vanished,
	}

	/// <summary>One boss of the run as the final results list it.</summary>
	public readonly struct BossRushStageRow
	{
		public readonly string Name;
		public readonly BossRushRowEnd End;
		/// <summary>The boss died.</summary>
		public bool Beaten => End == BossRushRowEnd.Beaten;
		/// <summary>The boss appeared (a run lost during the countdown never met it; a round skipped before its summon neither).</summary>
		public readonly bool Started;
		/// <summary>The fight time in game ticks (60 per second) from the summon to the death / skip, or to the end of the run.</summary>
		public readonly long Ticks;

		public BossRushStageRow(string name, BossRushRowEnd end, bool started, long ticks)
		{
			Name = name ?? "?";
			End = end;
			Started = started;
			Ticks = Math.Max(0, ticks);
		}

		/// <summary>A boss that died (<paramref name="beaten"/>) or that won (the run ended on it).</summary>
		public BossRushStageRow(string name, bool beaten, bool started, long ticks)
			: this(name, beaten ? BossRushRowEnd.Beaten : BossRushRowEnd.Lost, started, ticks)
		{
		}
	}

	/// <summary>
	/// br-rounds-results: the numbers of a finished Boss Rush for the results screen (Common/UI/Results: the same "GAME!" sign,
	/// victory scene and START-to-leave panels as Melee's end of match, with these pages instead of the KO table). Terraria-free and
	/// pure: BossRushSystem fills it from the encounter director's records and its own counters; <see cref="PageRows"/> says what
	/// every page shows, so the painter only draws rows and the tests can read them.
	/// Page 0 is the run: how it ended, the bosses beaten, the rounds skipped or lost to a vanished boss, the time, the times KO'd,
	/// the damage dealt to the bosses and taken by the player, and the boss that won when the run was lost. Pages 1.. list every boss
	/// with its time, <see cref="RowsPerPage"/> a page.
	/// </summary>
	public sealed class BossRushSummary
	{
		/// <summary>Bosses listed on one page of the list.</summary>
		public const int RowsPerPage = 9;

		/// <summary>The run reached its end without losing (every boss beaten, or skipped / vanished: see <see cref="Skipped"/>, <see cref="Gone"/>).</summary>
		public bool Won;
		/// <summary>Why the run ended (the director's reason), for the log.</summary>
		public string Why;
		public int BossesBeaten, BossesTotal;
		/// <summary>Rounds the player skipped, and rounds whose boss vanished for good (neither counts as beaten).</summary>
		public int Skipped, Gone;
		/// <summary>The boss that won, when the run was lost and that boss had appeared; null otherwise.</summary>
		public string DefeatedBy;
		/// <summary>The engine rules of the run ("Stock" / "Stamina").</summary>
		public string ModeName;
		/// <summary>How many times a human fighter was knocked out (lives lost).</summary>
		public int KnockOuts;
		/// <summary>The life the bosses lost to the players, counted by the mod from each boss's life tick by tick.</summary>
		public long DamageDealt;
		public readonly List<BossRushStageRow> Stages = new();

		/// <summary>Every boss was beaten (nothing skipped, nothing vanished) and the run was not lost.</summary>
		public bool Cleared => Won && Skipped == 0 && Gone == 0;

		/// <summary>The sum of the boss times, in ticks.</summary>
		public long TotalTicks
		{
			get
			{
				long sum = 0;
				foreach (BossRushStageRow s in Stages)
					sum += s.Ticks;
				return sum;
			}
		}

		/// <summary>The summary page plus the pages of the boss list.</summary>
		public int PageCount => 1 + (Stages.Count + RowsPerPage - 1) / RowsPerPage;

		/// <summary>Ticks as m:ss.cc (Melee's results clock).</summary>
		public static string Clock(long ticks)
		{
			long t = Math.Max(0, ticks);
			long cs = t % 60 * 100 / 60, sec = t / 60;
			return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}.{2:00}", sec / 60, sec % 60, cs);
		}

		/// <summary>A count with thousands separators (damage numbers run into the millions with modded bosses).</summary>
		public static string Number(long v) => v.ToString("N0", CultureInfo.InvariantCulture);

		/// <summary>
		/// What page <paramref name="page"/> shows, as (left text, right text) rows. <paramref name="damageTaken"/> and
		/// <paramref name="peakDamage"/> are the player's own percent numbers (-1 = unknown); a page out of range is clamped.
		/// </summary>
		public List<(string Label, string Value)> PageRows(int page, int damageTaken, int peakDamage)
		{
			page = Math.Clamp(page, 0, PageCount - 1);
			var rows = new List<(string, string)>();
			if (page == 0)
			{
				rows.Add((Cleared ? "BOSS RUSH CLEARED!" : Won ? "BOSS RUSH FINISHED" : "RUN OVER", ""));
				rows.Add(("Bosses beaten", $"{BossesBeaten} / {BossesTotal}"));
				if (Skipped > 0 || Gone > 0)
					rows.Add(("Skipped / gone", $"{Skipped} / {Gone}"));
				rows.Add(("Time", Clock(TotalTicks)));
				rows.Add(("Times KO'd", KnockOuts.ToString(CultureInfo.InvariantCulture)));
				rows.Add(("Damage dealt", Number(DamageDealt)));
				rows.Add(("Damage taken", damageTaken < 0 ? "-" : damageTaken + "%"));
				rows.Add(("Peak damage", peakDamage < 0 ? "-" : peakDamage + "%"));
				if (!Won && !string.IsNullOrEmpty(DefeatedBy))
				{
					rows.Add(("Defeated by", ""));
					rows.Add((DefeatedBy, ""));
				}
				return rows;
			}
			int first = (page - 1) * RowsPerPage;
			for (int i = first; i < Stages.Count && i < first + RowsPerPage; i++)
			{
				BossRushStageRow s = Stages[i];
				string time = s.Started ? Clock(s.Ticks) : "";
				string value = s.End switch
				{
					BossRushRowEnd.Beaten => time,
					BossRushRowEnd.Lost => s.Started ? "LOST " + time : "-",
					BossRushRowEnd.Skipped => s.Started ? "SKIPPED " + time : "SKIPPED",
					_ => s.Started ? "GONE " + time : "GONE",
				};
				rows.Add(((i + 1) + ". " + s.Name, value));
			}
			return rows;
		}
	}
}
