// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.UI.Css;
using BR = MeleeTerraria.Common.BossRush;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// Everything a match start needs, as plain data (Terraria-free): the mode, each port's kind and fighter, and the
	/// arena (the anchor tile picked on the map, with or without Final Destination built there). The select screen
	/// fills it at Start, the stage select adds the anchor, the match starter consumes it.
	///
	/// ONLINE HOOK (docs/ONLINE_ROLLBACK.md, "Requisitos del usuario para el online", parked): this is the state a host
	/// would share with the players who join, so that all of them see the select screen as the host sees it; when the
	/// host picks an original mode, Terrasmash is locked for the joiners (<see cref="LockedForJoiners"/>). It serialises
	/// to flat fields (<see cref="ToFields"/>) for a future ModPacket. Nothing is sent today.
	/// </summary>
	public sealed class TerrasmashMatchPlan
	{
		public const int PortCount = 4;

		public TerrasmashMode Mode = TerrasmashModes.Default;
		public readonly PortKind[] Kinds = new PortKind[PortCount];
		/// <summary>Melee fighter, the Terrarian (P1 only, no CharacterKind), or nobody. Missing on an old plan: inferred from <see cref="CharKinds"/>.</summary>
		public readonly MatchParticipant[] Role = new MatchParticipant[PortCount];
		/// <summary>The select screen's cell of each port (-1 = none).</summary>
		public readonly int[] Cells = { -1, -1, -1, -1 };
		/// <summary>Melee's CharacterKind to create for each port (-1 = none; 0x13 = Sheik).</summary>
		public readonly int[] CharKinds = { -1, -1, -1, -1 };
		public readonly int[] CpuLevels = new int[PortCount];
		/// <summary>
		/// agent:fable-p2 (local multiplayer): the controller index (0..3) of each Human port at Start, -1 for none (CPU, closed,
		/// or port 0 on the keyboard alone). The fallback LocalPads uses when no published match setup names the port's controller.
		/// </summary>
		public readonly int[] PadOf = { -1, -1, -1, -1 };
		/// <summary>Each port's costume (CssCostume's index, 0 = default): the renderer's model file and the HUD's icon.</summary>
		public readonly int[] Costumes = new int[PortCount];
		/// <summary>Each port's own costume (Melee's doors[].costume): equal to <see cref="Costumes"/> outside team battle; in team
		/// battle the one under the team colour, given back when the screen reopens and teams go off.</summary>
		public readonly int[] OwnCostumes = new int[PortCount];
		/// <summary>The rules' numbers the match plays (the screen's Custom Rules): stocks, and the time limit in seconds
		/// (0 = no clock, Melee's "None"). -1 = not given: ModesConfig's own values (the lab's plans).</summary>
		public int Stocks = -1, TimeLimitSeconds = -1;
		/// <summary>Team battle (the select screen's A on the mode box) and each port's team (0 red, 1 blue, 2 green). No engine team rules yet.</summary>
		public bool Teams, FriendlyFire;
		public readonly int[] TeamOf = new int[PortCount];
		/// <summary>The port that pressed Start (whose pad holds A for the Sheik rule).</summary>
		public int StartedBy;

		/// <summary>
		/// "Direct Controller Input" as it stood when the plan began (null until <see cref="LatchDirectInput"/>). Integration 1022, low item
		/// of the bug review (finding 6): a plan with local humans on P2-P4 was made with the option ON (the select screen lets none of them
		/// join with it off), and LocalPads feeds their controllers only while the option is on, so switching it off in the middle of the
		/// match would freeze them. A plan with such humans keeps the value it began with (<see cref="DirectInputNow"/>); a plan
		/// without them follows the live option as before, so a single player still sees the change at once.
		/// </summary>
		public bool? DirectInput;

		/// <summary>True when a human other than P1 plays this plan (the ports that read their controller through LocalPads).</summary>
		public bool HasLocalGuests
		{
			get
			{
				for (int i = 1; i < PortCount; i++)
					if (Kinds[i] == PortKind.Human && CharKinds[i] >= 0)
						return true;
				return false;
			}
		}

		/// <summary>Records the option once, when the plan begins. A plan derived from a running match (its own copy of the latch) keeps the first value.</summary>
		public void LatchDirectInput(bool option) => DirectInput ??= option;

		/// <summary>The option as this plan reads it: the latched value while local guests play, else <paramref name="liveOption"/>.</summary>
		public bool DirectInputNow(bool liveOption) => HasLocalGuests && DirectInput.HasValue ? DirectInput.Value : liveOption;

		/// <summary>The arena anchor tile (the original modes), or -1 (Terrasmash: the whole world).</summary>
		public int AnchorTileX = -1, AnchorTileY = -1;
		/// <summary>Final Destination is built at the anchor (only when the anchor's box is empty).</summary>
		public bool CreateFd;
		/// <summary>big-battlefield: the stage built at the anchor when <see cref="CreateFd"/> (the stage select's choice: Big Battlefield by default).</summary>
		public ArenaStage Stage = ArenaStage.FinalDestination;
		/// <summary>g63: true = day (noon), false = night (midnight). Applied only when <see cref="StageTimeSet"/>.</summary>
		public bool StageDay = true;
		/// <summary>g63: the stage select confirmed a time of day. False for Boss Rush and for a plan that never opened the screen.</summary>
		public bool StageTimeSet;

		/// <summary>g16: the boss rush of a BossRush match (the chosen stages and the music choice); null for every other mode.</summary>
		public BR.BossRushPlan BossRush;

		public void ExcludeBossRushCpus()
		{
			if (Mode != TerrasmashMode.BossRush) return;
			for (int i = 0; i < PortCount; i++)
				if (Kinds[i] == PortKind.Cpu)
				{
					Kinds[i] = PortKind.Closed;
					Role[i] = MatchParticipant.None;
					Cells[i] = CharKinds[i] = PadOf[i] = -1;
					CpuLevels[i] = 0;
				}
		}

		/// <summary>
		/// cpu-focus phase A: the character screen opened with the Experimental option "CPUs vs enemies" captured on and the engine's CPU
		/// AI present, so Terrasmash keeps the CPU ports (P2-P4) of this plan and creates them with Melee's Versus AI. False (every older
		/// plan, a plan from fields without it, the option off): Terrasmash has no CPU, as before. Read live at Start too
		/// (TerrasmashSystem.Begin clears it when the option was turned off in between).
		/// </summary>
		public bool TerrasmashCpus;
		public bool TerrarianPvp;

		/// <summary>
		/// Terrasmash has no CPU. A CPU port carried from Stock, Time or Stamina is closed; a human port is left as it is.
		/// Stock, Time, Stamina and Boss Rush are unchanged (Boss Rush has <see cref="ExcludeBossRushCpus"/>).
		/// cpu-focus phase A: with <see cref="TerrasmashCpus"/> and a fighter on P1 the CPU ports stay. P1 as Terrarian needs the separate PvP permission.
		/// </summary>
		public void ExcludeTerrasmashCpus()
		{
			if (Mode != TerrasmashMode.Terrasmash) return;
			if (Port0IsTerrarian ? TerrarianPvp && Kinds[0] == PortKind.Human : TerrasmashCpus) return; // cpu-focus-plan
			for (int i = 0; i < PortCount; i++)
				if (Kinds[i] == PortKind.Cpu)
				{
					Kinds[i] = PortKind.Closed;
					Role[i] = MatchParticipant.None;
					Cells[i] = CharKinds[i] = PadOf[i] = -1;
					CpuLevels[i] = 0;
				}
		}

		/// <summary>Drops a Terrarian that is not a P1 human in a mode that allows one. A melee portrait is unchanged.</summary>
		public void SanitizeTerrarian()
		{
			for (int i = 0; i < PortCount; i++)
				TerrarianPick.Clean(i, Kinds, Cells, CharKinds, Role, Mode, TerrarianPvp);
		}

		public bool HasAnchor => AnchorTileX >= 0 && AnchorTileY >= 0;

		/// <summary>
		/// The Terrasmash pause menu's "Start boss fight here": a Boss Rush plan with the players of <paramref name="from"/> (the match
		/// in progress, or the last Start; their ports, fighters, controllers and costumes), the boss choice and rules of the picker,
		/// and the arena anchor on the feet tile with no stage built (the current world as it is; no stage select, no time of day).
		/// CPU ports are closed (R29, <see cref="ExcludeBossRushCpus"/>). Team battle as on the Boss Rush character screen (user rule of
		/// 2026-10-15, on by default): every door on team 0 (red, CssSession.BossRushTeam), all the fighters against the bosses; when
		/// <paramref name="from"/> is already a Boss Rush, its players' own choice (on or off, and the teams) is kept. Without a
		/// plan, or when P1 has no fighter in it, P1 is the local human with <paramref name="localCharKind"/> (the saved fighter).
		/// </summary>
		public static TerrasmashMatchPlan BossRushHere(TerrasmashMatchPlan from, BR.BossRushPlan run, int tileX, int tileY, int localCharKind, int localCell,
			bool keepArena = false)
		{
			var p = new TerrasmashMatchPlan
			{
				Mode = TerrasmashMode.BossRush,
				BossRush = run,
				Stocks = run?.Stock ?? BR.BossRushRules.DefaultStock,   // v2: the run's own lives (CssSystem.OnStarted does the same)
				AnchorTileX = tileX,
				AnchorTileY = tileY,
				CreateFd = false,
				StageTimeSet = false,
				Teams = from?.Mode != TerrasmashMode.BossRush || from.Teams,   // TeamOf stays 0 (red) unless a Boss Rush's is kept below
				FriendlyFire = from?.FriendlyFire ?? false,
				StartedBy = 0,
			};
			// Grok review: from a match with an arena the Boss Rush runs on THAT arena (its anchor tile and stage; its Final Destination, if any,
			// is already standing and is neither built nor removed), instead of a new anchor at the feet.
			if (keepArena && from != null && from.HasAnchor)
			{
				p.AnchorTileX = from.AnchorTileX;
				p.AnchorTileY = from.AnchorTileY;
				p.Stage = from.Stage;
			}
			if (from != null)
			{
				Array.Copy(from.Kinds, p.Kinds, PortCount);
				Array.Copy(from.Role, p.Role, PortCount);
				Array.Copy(from.Cells, p.Cells, PortCount);
				Array.Copy(from.CharKinds, p.CharKinds, PortCount);
				Array.Copy(from.CpuLevels, p.CpuLevels, PortCount);
				Array.Copy(from.PadOf, p.PadOf, PortCount);
				Array.Copy(from.Costumes, p.Costumes, PortCount);
				Array.Copy(from.OwnCostumes, p.OwnCostumes, PortCount);
				p.StartedBy = Math.Clamp(from.StartedBy, 0, PortCount - 1);
				p.DirectInput = from.DirectInput;   // the same players go on: the option they began with holds
				if (from.Mode == TerrasmashMode.BossRush)
					Array.Copy(from.TeamOf, p.TeamOf, PortCount);
			}
			// terrarian-p1: the Terrarian does not play a Boss Rush in this phase (CssSystem.StartBossRushHere refuses before a plan of its
			// own is used); a source plan's Terrarian P1 counts here as P1 without a fighter.
			if (p.Role[0] == MatchParticipant.Terrarian)
			{
				p.Role[0] = MatchParticipant.None;
				p.Cells[0] = p.CharKinds[0] = -1;
			}
			if ((p.Kinds[0] != PortKind.Human || p.CharKinds[0] < 0) && localCharKind >= 0)
			{
				p.Kinds[0] = PortKind.Human;
				p.Role[0] = MatchParticipant.MeleeFighter;
				p.CharKinds[0] = localCharKind;
				p.Cells[0] = localCell;
				p.PadOf[0] = -1;
			}
			p.ExcludeBossRushCpus();
			p.SanitizeTerrarian();
			return p;
		}

		/// <summary>P1 is the Terrarian, so engine slot 0 stays port 0 even though <see cref="CharKinds"/> is -1 there.</summary>
		public bool Port0IsTerrarian => Role[0] == MatchParticipant.Terrarian;

		/// <summary>Ports that play (a kind other than Closed with a fighter, or the Terrarian).</summary>
		public int Participants
		{
			get
			{
				int n = 0;
				for (int i = 0; i < PortCount; i++)
					if (Kinds[i] != PortKind.Closed && (CharKinds[i] >= 0 || Role[i] == MatchParticipant.Terrarian))
						n++;
				return n;
			}
		}

		/// <summary>ONLINE HOOK: a host in an original mode locks Terrasmash for the joiners (they play the host's mode).</summary>
		public bool LockedForJoiners => TerrasmashModes.Arena(Mode) == ArenaKind.MapAnchor;

		/// <summary>Flat fields, for the world log, the lab and a future sync packet.</summary>
		public Dictionary<string, object> ToFields() => new()
		{
			["mode"] = (int)Mode,
			["kinds"] = Array.ConvertAll(Kinds, k => (int)k),
			["role"] = Array.ConvertAll(Role, r => (int)r),
			["cells"] = (int[])Cells.Clone(),
			["charKinds"] = (int[])CharKinds.Clone(),
			["cpuLevels"] = (int[])CpuLevels.Clone(),
			["costumes"] = (int[])Costumes.Clone(),
			["ownCostumes"] = (int[])OwnCostumes.Clone(),
			["stocks"] = Stocks,
			["timeLimitSeconds"] = TimeLimitSeconds,
			["teams"] = Teams,
			["friendlyFire"] = FriendlyFire,
			["teamOf"] = (int[])TeamOf.Clone(),
			["startedBy"] = StartedBy,
			["terrasmashCpus"] = TerrasmashCpus,
			["terrarianPvp"] = TerrarianPvp,
			["anchorX"] = AnchorTileX,
			["anchorY"] = AnchorTileY,
			["createFd"] = CreateFd,
			["stage"] = (int)Stage,
			["stageDay"] = StageDay,
			["stageTimeSet"] = StageTimeSet,
			["bossRush"] = BossRush?.IdsField ?? "",
			["bossRushSmashMusic"] = BossRush?.SmashMusicWins ?? false,
			["bossRushStock"] = BossRush?.Stock ?? BR.BossRushRules.DefaultStock,
			["bossRushRegain"] = BossRush?.Regain ?? BR.BossRushRules.DefaultRegain,
			["bossRushVanilla"] = BossRush?.IncludeVanilla ?? true,
			["bossRushMode"] = (int)(BossRush?.Mode ?? BR.BossRushRules.DefaultMode),
			["bossRushSongRandom"] = BossRush?.Songs?.Random ?? false,
			["bossRushSongs"] = BossRush?.Songs?.FilesField ?? UI.Css.SmashFightSongs.FinalDestination,
		};

		public static TerrasmashMatchPlan FromFields(IReadOnlyDictionary<string, object> f)
		{
			var p = new TerrasmashMatchPlan();
			try
			{
				p.Mode = TerrasmashModes.FromInt(Convert.ToInt32(f["mode"]));
				var kinds = (int[])f["kinds"];
				var cells = (int[])f["cells"];
				var ck = (int[])f["charKinds"];
				var cl = (int[])f["cpuLevels"];
				for (int i = 0; i < PortCount; i++)
				{
					p.Kinds[i] = (PortKind)Math.Clamp(kinds[i], 0, 2);
					p.Cells[i] = cells[i];
					p.CharKinds[i] = ck[i];
					if (f.TryGetValue("role", out object roleObj) && roleObj is int[] roles && i < roles.Length)
						p.Role[i] = (MatchParticipant)Math.Clamp(roles[i], 0, 2);
					else
						p.Role[i] = p.CharKinds[i] >= 0 ? MatchParticipant.MeleeFighter : MatchParticipant.None;
					p.CpuLevels[i] = cl[i];
					if (f.TryGetValue("costumes", out object co) && co is int[] cs && i < cs.Length)
						p.Costumes[i] = Math.Max(0, cs[i]);
					p.OwnCostumes[i] = f.TryGetValue("ownCostumes", out object oc) && oc is int[] ocs && i < ocs.Length ? Math.Max(0, ocs[i]) : p.Costumes[i];
					if (f.TryGetValue("teamOf", out object to) && to is int[] ts && i < ts.Length)
						p.TeamOf[i] = Math.Clamp(ts[i], 0, 2);
				}
				if (f.TryGetValue("teams", out object tm))
					p.Teams = Convert.ToBoolean(tm);
				if (f.TryGetValue("friendlyFire", out object ff))
					p.FriendlyFire = Convert.ToBoolean(ff);
				if (f.TryGetValue("stocks", out object st))
					p.Stocks = Convert.ToInt32(st);
				if (f.TryGetValue("timeLimitSeconds", out object tl))
					p.TimeLimitSeconds = Convert.ToInt32(tl);
				p.StartedBy = Convert.ToInt32(f["startedBy"]);
				if (f.TryGetValue("terrasmashCpus", out object tcp))
					p.TerrasmashCpus = Convert.ToBoolean(tcp);
				if (f.TryGetValue("terrarianPvp", out object duel)) p.TerrarianPvp = Convert.ToBoolean(duel);
				p.AnchorTileX = Convert.ToInt32(f["anchorX"]);
				p.AnchorTileY = Convert.ToInt32(f["anchorY"]);
				p.CreateFd = Convert.ToBoolean(f["createFd"]);
				if (f.TryGetValue("stage", out object sg))
					p.Stage = Convert.ToInt32(sg) == (int)ArenaStage.BigBattlefield ? ArenaStage.BigBattlefield : ArenaStage.FinalDestination;
				if (f.TryGetValue("stageDay", out object sd))
					p.StageDay = Convert.ToBoolean(sd);
				if (f.TryGetValue("stageTimeSet", out object sts))
					p.StageTimeSet = Convert.ToBoolean(sts);
				if (p.Mode == TerrasmashMode.BossRush)
					p.BossRush = BR.BossRushPlan.FromFields(f.TryGetValue("bossRush", out object br) ? br as string : null,
						f.TryGetValue("bossRushSmashMusic", out object bm) && Convert.ToBoolean(bm),
						f.TryGetValue("bossRushStock", out object bs) ? Convert.ToInt32(bs) : BR.BossRushRules.DefaultStock,
						f.TryGetValue("bossRushRegain", out object bg) ? Convert.ToInt32(bg) : BR.BossRushRules.DefaultRegain,
						null, !f.TryGetValue("bossRushVanilla", out object bv) || Convert.ToBoolean(bv),
						f.TryGetValue("bossRushMode", out object bmd) ? Convert.ToInt32(bmd) : (int)BR.BossRushRules.DefaultMode);
				if (p.BossRush != null && f.TryGetValue("bossRushSongs", out object bss))
				{
					p.BossRush.Songs.Random = f.TryGetValue("bossRushSongRandom", out object bsr) && Convert.ToBoolean(bsr);
					p.BossRush.Songs.SetFiles(bss as string);
				}
				// One player per PC: Terrasmash never carries P2-P4, whatever the fields say.
				if (!TerrasmashModes.AllowsMultiplayer(p.Mode))
					for (int i = 1; i < PortCount; i++)
					{
						p.Kinds[i] = PortKind.Closed;
						p.Role[i] = MatchParticipant.None;
						p.Cells[i] = -1;
						p.CharKinds[i] = -1;
					}
				p.SanitizeTerrarian();
				return p;
			}
			catch (Exception)
			{
				return null;
			}
		}

		public override string ToString()
		{
			var sb = new System.Text.StringBuilder(TerrasmashModes.Name(Mode));
			for (int i = 0; i < PortCount; i++)
				if (Kinds[i] != PortKind.Closed)
					sb.Append(Role[i] == MatchParticipant.Terrarian
						? $"; P{i + 1} {Kinds[i]} Terrarian"
						: $"; P{i + 1} {Kinds[i]} kind {CharKinds[i]}");
			if (HasAnchor)
				sb.Append($"; anchor tile ({AnchorTileX}, {AnchorTileY}){(CreateFd ? " + " + FinalDestinationShape.TitleOf(Stage) : "")}");
			if (StageTimeSet)
				sb.Append(StageDay ? "; day" : "; night");
			if (BossRush != null)
				sb.Append("; boss rush " + BossRush);
			return sb.ToString();
		}
	}
}
