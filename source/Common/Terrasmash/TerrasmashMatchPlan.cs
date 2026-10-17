// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Multiplayer;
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
	/// host picks an original mode, TERRASMASH! is locked for the joiners (<see cref="LockedForJoiners"/>). It serialises
	/// to flat fields (<see cref="ToFields"/>) for a future ModPacket. Nothing is sent today.
	/// </summary>
	public sealed class TerrasmashMatchPlan
	{
		public const int PortCount = 4;

		public TerrasmashMode Mode = TerrasmashModes.Default;
		public readonly PortKind[] Kinds = new PortKind[PortCount];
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

		/// <summary>The arena anchor tile (the original modes), or -1 (TERRASMASH!: the whole world).</summary>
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
					Cells[i] = CharKinds[i] = PadOf[i] = -1;
					CpuLevels[i] = 0;
				}
		}

		/// <summary>
		/// Terrasmash has no CPU. A CPU port carried from Stock, Time or Stamina is closed; a human port is left as it is.
		/// Stock, Time, Stamina and Boss Rush are unchanged (Boss Rush has <see cref="ExcludeBossRushCpus"/>).
		/// </summary>
		public void ExcludeTerrasmashCpus()
		{
			if (Mode != TerrasmashMode.Terrasmash) return;
			for (int i = 0; i < PortCount; i++)
				if (Kinds[i] == PortKind.Cpu)
				{
					Kinds[i] = PortKind.Closed;
					Cells[i] = CharKinds[i] = PadOf[i] = -1;
					CpuLevels[i] = 0;
				}
		}

		public bool HasAnchor => AnchorTileX >= 0 && AnchorTileY >= 0;

		/// <summary>Ports that play (a kind other than Closed with a fighter).</summary>
		public int Participants
		{
			get
			{
				int n = 0;
				for (int i = 0; i < PortCount; i++)
					if (Kinds[i] != PortKind.Closed && CharKinds[i] >= 0)
						n++;
				return n;
			}
		}

		/// <summary>ONLINE HOOK: a host in an original mode locks TERRASMASH! for the joiners (they play the host's mode).</summary>
		public bool LockedForJoiners => TerrasmashModes.Arena(Mode) == ArenaKind.MapAnchor;

		/// <summary>Flat fields, for the world log, the lab and a future sync packet.</summary>
		public Dictionary<string, object> ToFields() => new()
		{
			["mode"] = (int)Mode,
			["kinds"] = Array.ConvertAll(Kinds, k => (int)k),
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
				// One player per PC: TERRASMASH! never carries P2-P4, whatever the fields say.
				if (!TerrasmashModes.AllowsMultiplayer(p.Mode))
					for (int i = 1; i < PortCount; i++)
					{
						p.Kinds[i] = PortKind.Closed;
						p.Cells[i] = -1;
						p.CharKinds[i] = -1;
					}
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
					sb.Append($"; P{i + 1} {Kinds[i]} kind {CharKinds[i]}");
			if (HasAnchor)
				sb.Append($"; anchor tile ({AnchorTileX}, {AnchorTileY}){(CreateFd ? " + " + FinalDestinationShape.TitleOf(Stage) : "")}");
			if (StageTimeSet)
				sb.Append(StageDay ? "; day" : "; night");
			if (BossRush != null)
				sb.Append("; boss rush " + BossRush);
			return sb.ToString();
		}
	}

	/// <summary>
	/// The TERRARIA GUY cell (task T-css-terraria-guy adds it to the grid) and what the modes do with it:
	///  - in TERRASMASH! it means playing as your own Terraria character, with nothing of this mod (online you would
	///    still see your friends' Smash fighters: ONLINE HOOK, parked);
	///  - in an original Smash mode it is NOT playable yet (no fighter version of the Terrarian exists; it would break the
	///    match): the screen refuses the pick there and says so.
	/// The cell index is registered by that task (<see cref="TerrariaGuyCell"/> stays -1 until then), so nothing here
	/// depends on the grid's layout.
	/// </summary>
	public static class TerrariaGuyRule
	{
		/// <summary>The grid index of the TERRARIA GUY cell, or -1 while it does not exist.</summary>
		public static int TerrariaGuyCell = -1;

		public static bool IsTerrariaGuy(int cell) => cell >= 0 && cell == TerrariaGuyCell;

		/// <summary>True when the cell can be picked in the mode.</summary>
		public static bool CellAllowed(int cell, TerrasmashMode mode) => !IsTerrariaGuy(cell) || mode == TerrasmashMode.Terrasmash;

		public const string RefusedNotice = "TERRARIA GUY plays Terrasmash only";
	}
}
