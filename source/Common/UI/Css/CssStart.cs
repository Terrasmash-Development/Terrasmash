// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>One door that plays, as the screen hands it to the match.</summary>
	public readonly struct CssParticipant
	{
		public readonly int Port;
		public readonly PortKind Kind;
		public readonly int Cell;

		/// <summary>The MeleeRoster name to create (SHEIK when the Sheik rule applies).</summary>
		public readonly string Roster;

		/// <summary>Melee's CharacterKind (MeleeRoster.Entry.Css: what mtb_set_slot takes; 0x13 = Sheik).</summary>
		public readonly int CharKind;

		public readonly int CpuLevel;

		/// <summary>The costume (colour) index of CssCostume, 0 = the default.</summary>
		public readonly int Costume;

		/// <summary>Melee fighter unless the caller says Terrarian. A Terrarian has a null roster and CharacterKind -1.</summary>
		public readonly MatchParticipant Role;

		public CssParticipant(int port, PortKind kind, int cell, string roster, int charKind, int cpuLevel, int costume = 0,
			MatchParticipant role = MatchParticipant.MeleeFighter)
		{
			Port = port;
			Kind = kind;
			Cell = cell;
			Roster = roster;
			CharKind = charKind;
			CpuLevel = cpuLevel;
			Costume = costume;
			Role = role;
		}

		public override string ToString() => $"P{Port + 1} {Kind} {Roster} (kind {CharKind}){(Costume != 0 ? $" costume {Costume}" : "")}{(Kind == PortKind.Cpu ? $" level {CpuLevel}" : "")}";
	}

	/// <summary>
	/// What Start hands to the match: the participants and their CharacterKind, with Melee's two rules the DLL's create
	/// path does not apply by itself (docs/CSS_MATCH_START.md 1.2, 2.2, 4):
	///  - Sheik: Zelda's cell is Zelda (CharacterKind 0x12). A HUMAN on it holding A when the fighter is created becomes
	///    Sheik (0x13); the screen reads A from the controller at the frame Start is accepted. A CPU stays Zelda.
	///  - Facing: Melee's multi-fighter VS turns each fighter toward the farthest other one (5-unit dead zone); the DLL
	///    skips that step, so a starter that creates several fighters passes these explicit facings.
	/// Terraria-free.
	/// </summary>
	public static class CssStart
	{
		public const int ZeldaKind = 0x12, SheikKind = 0x13;

		/// <summary>The Sheik rule: a human on Zelda's cell with A held.</summary>
		public static bool BecomesSheik(PortKind kind, int cell, PadButton heldAtStart)
			=> kind == PortKind.Human && cell == CssGrid.ZeldaIndex && (heldAtStart & PadButton.A) != 0;

		/// <summary>The roster name a door plays as.</summary>
		public static string RosterFor(PortKind kind, int cell, PadButton heldAtStart)
		{
			if (cell < 0 || cell >= CssGrid.Count)
				return null;
			return BecomesSheik(kind, cell, heldAtStart) ? "SHEIK" : CssGrid.Cells[cell].Roster;
		}

		/// <summary>
		/// The whole plan of a finished (started) session as plain data (Common/Terrasmash/TerrasmashMatchPlan.cs): the
		/// mode, every port's kind, cell and CharacterKind (the Sheik rule applied). The anchor is added by the stage select.
		/// </summary>
		public static Terrasmash.TerrasmashMatchPlan PlanOf(CssSession s)
		{
			var plan = new Terrasmash.TerrasmashMatchPlan { Mode = s.Rules, StartedBy = s.StartedBy, Teams = s.Teams, FriendlyFire = s.FriendlyFireOption };
			// The rules' numbers this mode plays (Melee's gm_80167BC8): STOCK its stocks and no clock (Melee's stock_time_limit,
			// default None; Custom Rules here has no stock time limit), TIME its time limit (0 = None: no clock, no time-out).
			// The engine plays TIME on stock rules, with the same stocks.
			if (Terrasmash.TerrasmashModes.UsesStocks(s.Rules))
			{
				plan.Stocks = Math.Clamp(s.StocksOption, 1, 99);
				plan.TimeLimitSeconds = Terrasmash.TerrasmashModes.UsesTimer(s.Rules) ? Terrasmash.TerrasmashModes.TimeLimitFor(s.TimeLimitOption) : 0;
			}
			else if (Terrasmash.TerrasmashModes.IsBossRush(s.Rules))
				plan.Stocks = Math.Clamp(s.StocksOption, 1, 99);   // g16/v2.1: the Boss Rush rules' lives are the run's stocks (Stock mode: the engine's stocks; Stamina: the host's lives)
			for (int i = 0; i < CssSession.PortCount; i++)
			{
				CssPort p = s.Ports[i];
				plan.Kinds[i] = p.Kind;
				plan.CpuLevels[i] = p.Kind == PortKind.Cpu ? p.CpuLevel : 0;
				plan.PadOf[i] = p.Kind == PortKind.Human ? p.PadIndex : -1;   // agent:fable-p2: the controller that drives P2-P4
				plan.Costumes[i] = p.HasFighter ? p.Costume : 0;
				plan.OwnCostumes[i] = p.HasFighter ? p.OwnCostume : 0;
				plan.TeamOf[i] = p.Team;
				if (!p.HasFighter)
					continue;
				plan.Cells[i] = p.Cell;
				// The Terrarian is not a roster name. ByName(null) would become Mario.
				if (TerrarianPick.IsCell(p.Cell))
				{
					plan.Role[i] = MatchParticipant.Terrarian;
					plan.CharKinds[i] = -1;
					continue;
				}
				plan.Role[i] = MatchParticipant.MeleeFighter;
				string roster = RosterFor(p.Kind, p.Cell, s.HeldAtStart[i]);
				plan.CharKinds[i] = roster == null ? -1 : MeleeRoster.ByName(roster).Css;
			}
			plan.TerrarianPvp = s.DuelCpu;
			plan.TerrasmashCpus = s.TerrasmashCpus && s.CpuSupported && s.Rules == Terrasmash.TerrasmashMode.Terrasmash;   // cpu-focus: the option as the screen opened with it
			plan.ExcludeBossRushCpus();   // R29: no CPU may enter the NPC encounter.
			plan.ExcludeTerrasmashCpus();   // Terrasmash has no CPU slot (unless the Experimental option opened them).
			plan.SanitizeTerrarian();
			return plan;
		}

		/// <summary>
		/// The cells to reopen the screen with after the stage select's Back (docs/TERRASMASH_MODES.md, play-test round B3):
		/// every open door's cell from the plan made at Start, -1 for a closed door. The mode is the plan's too. Until the
		/// stage select confirms, nothing has reached the setup (SetFighter) or the saved fighter, so the plan is the only
		/// place the picks live.
		/// </summary>
		public static int[] ResumeCells(Terrasmash.TerrasmashMatchPlan plan)
		{
			var cells = new[] { -1, -1, -1, -1 };   // a closed door, or no plan: no fighter (never cell 0)
			plan?.SanitizeTerrarian();
			for (int i = 0; i < cells.Length; i++)
			{
				if (plan == null || plan.Kinds[i] == PortKind.Closed)
					continue;
				int cell = plan.Cells[i];
				bool terrarian = plan.Role[i] == MatchParticipant.Terrarian && cell == TerrarianPick.CellIndex;
				cells[i] = cell >= 0 && (cell < CssGrid.Count || terrarian) ? cell : -1;
			}
			return cells;
		}

		/// <summary>The participants of a finished (started) session, port order.</summary>
		public static List<CssParticipant> Plan(CssSession s)
		{
			var list = new List<CssParticipant>();
			foreach (CssPort p in s.Ports)
			{
				if (p.Kind == PortKind.Cpu && !Terrasmash.TerrasmashModes.AllowsCpuSelect(s.Rules, s.TerrasmashCpusOpen))
					continue;
				if (Terrasmash.TerrasmashModes.IsBossRush(s.Rules) && p.Kind == PortKind.Cpu)
					continue;
				if (!p.HasFighter)
					continue;
				if (TerrarianPick.IsCell(p.Cell))
				{
					if (TerrarianPick.MayLand(p.Index, p.Kind, p.Cell, s.Rules, s.TerrarianPvp))
						list.Add(new CssParticipant(p.Index, p.Kind, TerrarianPick.CellIndex, null, -1, 0, p.Costume, MatchParticipant.Terrarian));
					continue;
				}
				string roster = RosterFor(p.Kind, p.Cell, s.HeldAtStart[p.Index]);
				if (roster == null)
					continue;
				int kind = MeleeRoster.ByName(roster).Css;
				list.Add(new CssParticipant(p.Index, p.Kind, p.Cell, roster, kind, p.Kind == PortKind.Cpu ? p.CpuLevel : 0, p.Costume, MatchParticipant.MeleeFighter));
			}
			return list;
		}

		/// <summary>
		/// Melee's VS facing for several fighters (the rule of fn_8016DEEC): for each fighter in port order, the farthest
		/// other fighter (by |dx|; in teams, only the other team) decides: dx &lt; -5 faces left, dx &gt; 5 faces right, inside
		/// the dead zone the opposite of that fighter's facing if it already has one, else right. Alone: right.
		/// <paramref name="xs"/> are the spawn X in Melee units, the ones that will be written to the slots.
		/// </summary>
		public static float[] Facings(IReadOnlyList<float> xs, IReadOnlyList<int> teams = null)
		{
			int n = xs.Count;
			var facing = new float[n];
			for (int i = 0; i < n; i++)
			{
				int far = -1;
				float farDist = 0f;
				for (int j = 0; j < n; j++)
				{
					if (j == i || (teams != null && teams[i] == teams[j]))
						continue;
					float d = Math.Abs(xs[i] - xs[j]);
					if (far == -1 || farDist < d)
					{
						far = j;
						farDist = d;
					}
				}
				if (far == -1)
					facing[i] = 1f;
				else
				{
					float dx = xs[far] - xs[i];
					facing[i] = dx < -5f ? -1f
						: dx > 5f ? 1f
						: facing[far] == 1f ? -1f
						: facing[far] == -1f ? 1f
						: 1f;
				}
			}
			return facing;
		}

		/// <summary>The single-fighter VS rule (no fn_8016DEEC there): x &gt;= 0 faces left, else right.</summary>
		public static float FacingAlone(float x) => x >= 0f ? -1f : 1f;
	}
}
