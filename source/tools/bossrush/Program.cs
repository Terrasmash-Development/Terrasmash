// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

// Task ans-bossrush (Boss Rush v2): synthetic tests of the pure pieces, run outside the mod (no game, no Terraria, no DLL).
// Exit code 0 = every check passed. Evidence level: synthetic test.
static partial class Program
{
	static int _failed, _passed;

	static void Check(string what, bool ok, string detail = "")
	{
		if (NeedsData.Skip(what)) return;
		if (ok) _passed++; else _failed++;
		Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
	}

	// ---------------------------------------------------------------- a world grid for the floor and the placement rule

	const int Dirt = 1, Stone = 2, Chest = 21, Table = 14, Platform = 19, Fd = 900, Floor = 901;

	/// <summary>A world of stub Terraria.Tile cells (every state member a real Tile has) plus the chest ids: the REAL FloorCellReader reads, resets and judges them.</summary>
	sealed class Grid : IArenaWorld, ArenaFloor.IFloorWorld, IFdCells
	{
		public readonly Terraria.Tile[,] Cells;
		public readonly int[,] ChestIds;
		public int Width { get; }
		public int Height { get; }
		public double Surface => 300;
		public int BeachDistance => 380;
		public Grid(int w, int h) { Width = w; Height = h; Cells = new Terraria.Tile[w, h]; ChestIds = new int[w, h]; for (int x = 0; x < w; x++) for (int y = 0; y < h; y++) Cells[x, y] = new Terraria.Tile(); }
		public Grid Clone() { var g = new Grid(Width, Height); for (int x = 0; x < Width; x++) for (int y = 0; y < Height; y++) { g.Cells[x, y] = Cells[x, y].Clone(); g.ChestIds[x, y] = ChestIds[x, y]; } return g; }
		public bool SameAs(Grid o) { for (int x = 0; x < Width; x++) for (int y = 0; y < Height; y++) if (!Cells[x, y].Equals(o.Cells[x, y]) || ChestIds[x, y] != o.ChestIds[x, y]) return false; return true; }
		public bool Revealed(int x, int y) => true;
		public CellStuff At(int x, int y)
		{
			if (x < 0 || y < 0 || x >= Width || y >= Height) return CellStuff.Solid | CellStuff.Tile;
			Terraria.Tile c = Cells[x, y]; CellStuff st = CellStuff.Empty;
			if (c.HasTile) { st |= CellStuff.Tile; if (c.TileType == Platform || c.TileType == Table) st |= CellStuff.Platform; else st |= CellStuff.Solid; }
			if (c.WallType != 0) st |= CellStuff.Wall;
			if (c.LiquidAmount > 0) st |= c.LiquidType == 1 ? CellStuff.Lava : CellStuff.Water;
			return st;
		}
		public bool InWorld(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
		public bool IsEmpty(int x, int y) => FloorCellReader.IsDefault(Cells[x, y]);                    // the REAL reader
		public bool IsFloor(int x, int y) => Cells[x, y].HasTile && Cells[x, y].TileType == Floor;
		public bool IsArena(int x, int y) => Cells[x, y].HasTile && (Cells[x, y].TileType == Floor || Cells[x, y].TileType == Fd);
		/// <summary>The real PlaceFloor: the type, HasTile, and TileFrame writes this cell's own frames.</summary>
		public void PlaceFloor(int x, int y) { Cells[x, y].HasTile = true; Cells[x, y].TileType = Floor; Cells[x, y].TileFrameX = 18; Cells[x, y].TileFrameY = 36; Cells[x, y].TileFrameNumber = 1; }
		public void ClearFloor(int x, int y) => FloorCellReader.ResetToDefault(Cells[x, y]);              // the REAL reset
		public void Solid(int x, int y, int type) { Cells[x, y].HasTile = true; Cells[x, y].TileType = (ushort)type; }
		// hotfix-bossrush (item 5): Final Destination's cells through the REAL reader and writer (FloorCellReader.Read / Write)
		public ArenaFloor.CellState Read(int x, int y) => FloorCellReader.Read(Cells[x, y]);
		public bool IsOurs(int x, int y) => Cells[x, y].HasTile && Cells[x, y].TileType == Fd;
		public void PlaceFd(int x, int y) { var t = Cells[x, y]; t.HasTile = true; t.TileType = Fd; t.IsActuated = false; t.IsHalfBlock = false; t.Slope = Terraria.ID.SlopeType.Solid; }
		public void Write(int x, int y, in ArenaFloor.CellState st) => FloorCellReader.Write(Cells[x, y], in st);
		/// <summary>A model of WorldGen.TileFrame (decompiled 2026-10-15): an EMPTY cell loses its half block, its block paint and coatings and its slope; a tile gets a frame from its neighbours (and a new variant with reset).</summary>
		public void Frame(int x, int y, bool reset)
		{
			var t = Cells[x, y];
			if (!t.HasTile) { t.IsHalfBlock = false; t.TileColor = 0; t.IsTileInvisible = false; t.IsTileFullbright = false; t.Slope = Terraria.ID.SlopeType.Solid; return; }
			int n = 0;
			for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if ((dx != 0 || dy != 0) && InWorld(x + dx, y + dy) && Cells[x + dx, y + dy].HasTile) n++;
			t.TileFrameX = (short)(18 * n); t.TileFrameY = 18;
			if (reset) t.TileFrameNumber = 1 + (x + y) % 3;
		}
		/// <summary>The v2 code's build and removal (FinalDestinationWorld before this hotfix): tiles written, then WorldGen.SquareTileFrame of every cell; removal by Tile.ClearTile, then SquareTileFrame again. For the negative control only.</summary>
		public void OldPlaceFd(IEnumerable<(int X, int Y)> cells) { var list = cells.ToList(); foreach (var (x, y) in list) if (!Cells[x, y].HasTile) PlaceFd(x, y); foreach (var (x, y) in list) SquareFrame(x, y); }
		public void OldRemoveFd(IEnumerable<(int X, int Y)> cells) { var list = cells.ToList(); foreach (var (x, y) in list) if (IsOurs(x, y)) Cells[x, y].ClearTileModel(); foreach (var (x, y) in list) SquareFrame(x, y); }
		void SquareFrame(int x, int y) { for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if (InWorld(x + dx, y + dy)) Frame(x + dx, y + dy, dx == 0 && dy == 0); }
		public void PlaceChest(int x, int y, int id) { for (int dx = 0; dx < 2; dx++) for (int dy = 0; dy < 2; dy++) { Cells[x + dx, y + dy].HasTile = true; Cells[x + dx, y + dy].TileType = Chest; ChestIds[x + dx, y + dy] = id; Cells[x + dx, y + dy].TileFrameX = (short)(dx * 18); Cells[x + dx, y + dy].TileFrameY = (short)(dy * 18); } }
	}

	/// <summary>A big empty sky above a dirt ground: Final Destination fits at (ax, ay).</summary>
	static Grid SkyWorld(int w = 1200, int h = 700, int ground = 350)
	{
		var g = new Grid(w, h);
		for (int x = 0; x < w; x++) for (int y = ground; y < h; y++) g.Solid(x, y, y == ground ? Dirt : Stone);
		return g;
	}

	static List<BossStage> Stages(params string[] ids) => ids.Select(BossRushRoster.Find).ToList();

	static BossStage Mod(string mod, string name, int life, bool boss = true, string modDisplay = null)
		=> new() { Id = ModdedBossCatalog.IdOf(mod, name), Name = name, ModName = mod, ModDisplayName = modDisplay ?? mod, LifeMax = life, Cores = new[] { 10000 + life }, Summon = new[] { 10000 + life }, Icons = new[] { 10000 + life } };

	static int Main()
	{
		var roster = BossRushRoster.Default;

		Console.WriteLine("== 1. bosses never flee: layers A (timer), B (target), C (leash), D (re-summon with the same life) (BossFleeRules) ==");
		Check("A: an NPC the run owns gets the full timer back after its AI (EncourageDespawn(10) undone)", BossFleeRules.TimeLeftAfterAi(10, true, true) == BossFleeRules.ActiveTime);
		Check("A: a timer above the full value is kept (never shortened)", BossFleeRules.TimeLeftAfterAi(9999, true, true) == 9999);
		Check("A: despawnEncouraged is cleared for an owned NPC", !BossFleeRules.DespawnEncouragedAfterAi(true, true, true));
		Check("A: a stranger's timer is untouched", BossFleeRules.TimeLeftAfterAi(10, false, true) == 10 && BossFleeRules.DespawnEncouragedAfterAi(true, false, true));
		Check("A: outside a run nothing changes", BossFleeRules.TimeLeftAfterAi(10, true, false) == 10);
		Check("B: a target is valid only inside the player array, active and not dead (255 = Terraria's 'no target')", BossFleeRules.TargetIsValid(0, true, false) && !BossFleeRules.TargetIsValid(255, true, false) && !BossFleeRules.TargetIsValid(-1, true, false) && !BossFleeRules.TargetIsValid(0, false, false) && !BossFleeRules.TargetIsValid(0, true, true));
		{
		var golem = BossFleeRules.ExitRuleFor(BossRushRoster.Golem); var deer = BossFleeRules.ExitRuleFor(BossRushRoster.Deerclops); var cult = BossFleeRules.ExitRuleFor(BossRushRoster.CultistBoss);
			Check("C: each AI's exit, metric and source (decompiled): Cultist Euclidean 5600, Golem MANHATTAN 3000, Deerclops 2400, Fishron 5600, Brain 6000; a mod boss gets the 4000 net", cult.Metric == BossFleeRules.DistanceMetric.Euclidean && cult.ExitPx == 5600 && cult.Source.Contains("decompiled")
				&& golem.Metric == BossFleeRules.DistanceMetric.Manhattan && golem.ExitPx == 3000 && deer.ExitPx == 2400 && BossFleeRules.ExitRuleFor(BossRushRoster.DukeFishron).ExitPx == 5600 && BossFleeRules.ExitRuleFor(BossRushRoster.BrainofCthulhu).ExitPx == 6000
				&& BossFleeRules.ExitRuleFor(BossRushRoster.GolemHead).Metric == BossFleeRules.DistanceMetric.Manhattan && BossFleeRules.ExitRuleFor(99999).ExitPx == 4000 && BossFleeRules.ExitRuleFor(99999).Source == "synthetic net");
			Check("C: the leash acts 200 px under every exit and lands the boss 600 px under it (the AI never sees its threshold)", golem.TriggerPx == 2800 && golem.LandPx == 2400 && deer.TriggerPx == 2200 && deer.LandPx == 1800 && cult.TriggerPx == 5400 && cult.LandPx == 5000);
			float px = -850, py = -640;   // the reviewer's player: inside the blast box (861 px wide, 658 px up)
			float gx = 1190 / MathF.Sqrt(2), gy = gx;
			float manhattan = BossFleeRules.Distance(BossFleeRules.DistanceMetric.Manhattan, px, py, gx, gy);
			Check("C: the reviewer's diagonal case: Golem at (1190/sqrt2, 1190/sqrt2), inside the old anchor leash, is 3173 px MANHATTAN from that player (> 3000): measured to the TARGET on both axes, the leash acts", manhattan > 3000 && BossFleeRules.NeedsPullBack(gx, gy, px, py, in golem), $"manhattan {manhattan:F0}");
			float pr = MathF.Sqrt(px * px + py * py);
			float dx = -px / pr * 1390, dy = -py / pr * 1390;   // Deerclops 1390 px from the anchor on the side opposite the player
			Check("C: the reviewer's opposite case: Deerclops 1390 px from the anchor opposite that player is 2454 px from it (> 2400): the leash acts", BossFleeRules.Distance(BossFleeRules.DistanceMetric.Euclidean, px, py, dx, dy) > 2400 && BossFleeRules.NeedsPullBack(dx, dy, px, py, in deer));
			var g2 = BossFleeRules.PullBack(gx, gy, px, py, in golem); var d2 = BossFleeRules.PullBack(dx, dy, px, py, in deer);
			Check("C: after the pull-back the boss sits at the landing distance in the AI's own metric, on its own side: Golem 2400 Manhattan from the player, Deerclops 1800 Euclidean, both under their exits", Math.Abs(BossFleeRules.Distance(BossFleeRules.DistanceMetric.Manhattan, px, py, g2.X, g2.Y) - 2400) < 0.5f && Math.Abs(BossFleeRules.Distance(BossFleeRules.DistanceMetric.Euclidean, px, py, d2.X, d2.Y) - 1800) < 0.5f
				&& Math.Sign(g2.X - px) == Math.Sign(gx - px) && Math.Sign(d2.Y - py) == Math.Sign(dy - py) && !BossFleeRules.NeedsPullBack(g2.X, g2.Y, px, py, in golem) && !BossFleeRules.NeedsPullBack(d2.X, d2.Y, px, py, in deer));
			Check("C: inside the trigger nothing moves; a boss on its target comes back above it; NaN never moves", !BossFleeRules.NeedsPullBack(px + 2799, py, px, py, in golem) && BossFleeRules.NeedsPullBack(px + 2801, py, px, py, in golem) && BossFleeRules.PullBack(5, 5, 5, 5, in deer) == (5, 5 - 1800) && !BossFleeRules.NeedsPullBack(float.NaN, 0, 0, 0, in deer));
			bool Free(float x, float y) { const float half = 48; return !(x + half > 700 && x - half < 900 && y + half > -200 && y - half < 200); }   // a 96 px hitbox against a solid block x 700..900, y -200..200
			Check("C: relocation safety (the reviewer's case): Golem wanted at (800, 0), inside the solid block, with its target at (0, 0): the spot walks back toward the target until the hitbox is free (640, 0), never into the block, never onto the target",
				BossFleeRules.TryFindFreeSpot(800, 0, 0, 0, Free, out var spot) && Free(spot.X, spot.Y) && spot.X < 700 - 48 && spot.X > 64 && spot.Y == 0 && BossFleeRules.TryFindFreeSpot(640, 0, 0, 0, Free, out var same) && same == (640, 0), $"spot {spot}");
			Check("C: no free spot on the way (everything solid): no relocation at all (layers A, B and D remain)", !BossFleeRules.TryFindFreeSpot(800, 0, 0, 0, (x, y) => false, out _));
			Check("C: the old anchor leash numbers are gone: the exit, the margin and the player's reach (861 wide, 658 up, 490 down) are the only constants", BossFleeRules.PlayerReachPx == 861 && BossFleeRules.PlayerUpPx == 658 && BossFleeRules.PlayerDownPx == 490 && BossFleeRules.ExitMarginPx == 200 && BossFleeRules.PullInsidePx == 400);
		}
		Check("D: a re-summoned core keeps the life it had, never above its max, never 0", BossFleeRules.ResummonLife(1234, 5000) == 1234 && BossFleeRules.ResummonLife(9000, 5000) == 5000 && BossFleeRules.ResummonLife(0, 5000) == 5000 && BossFleeRules.ResummonLife(-3, 5000) == 5000 && BossFleeRules.ResummonLife(1, 5000) == 1);
		Check("D: the family's progress: one of a type keeps its exact life; several of a type (10 worm segments at 150 max with 600 of 1500 left) each come back with that type's fraction (60: 40 %); a killed core type comes back with 1 HP; nothing remembered = full", BossFleeRules.ResummonLifeFor(1, 1234, 5000, 1234, 5000) == 1234 && BossFleeRules.ResummonLifeFor(10, 600, 1500, 90, 150) == 60 && BossFleeRules.ResummonLifeFor(2, 25000, 50000, 5000, 25000) == 12500 && BossFleeRules.ResummonLifeFor(0, 0, 0, 0, 5000) == 5000 && BossFleeRules.ResummonLifeFor(3, 0, 300, 0, 100) == 1 && BossFleeRules.KilledLife == 1);
		Check("the per-boss table names every vanilla boss of the roster (17 rows: 16 bosses, Twins and Prime sharing one, plus the mod row)", BossFleeRules.Table.Length == 17
			&& roster.All(s => BossFleeRules.Table.Any(r => r.Boss.Contains(s.Name.Replace("The ", "")) || (s.Id == "the-twins" && r.Boss.Contains("Twins")))));
		Check("every row names its layers and its evidence; the direct exits (Cultist, Golem, Deerclops, Brain) carry layers B, C and D and a decompile line; only the mod row is synthetic", BossFleeRules.Table.All(r => !string.IsNullOrEmpty(r.Guard) && !string.IsNullOrEmpty(r.Evidence))
			&& BossFleeRules.Table.Where(r => r.Boss.Contains("Cultist") || r.Boss.Contains("Golem") || r.Boss.Contains("Deerclops") || r.Boss.Contains("Brain")).All(r => r.Guard.Contains("B") && r.Guard.Contains("C") && r.Guard.Contains("D") && r.Evidence.StartsWith(BossFleeRules.Decompiled)) && BossFleeRules.Table.First(r => r.Boss.Contains("Golem")).Guard.Contains("Manhattan")
			&& BossFleeRules.Table.Count(r => r.Evidence == BossFleeRules.Synthetic) == 1);

		Console.WriteLine("== 2. always night, the real clock comes back (NightRules + PausedWorld) ==");
		Check("day while paused in a run: write night", NightRules.MustWriteNight(true, true, true, 27000));
		Check("night at midnight: nothing to write", !NightRules.MustWriteNight(true, true, false, NightRules.Midnight));
		Check("night at another hour: pinned to midnight (no dawn ever comes)", NightRules.MustWriteNight(true, true, false, 100));
		Check("no run, or the world not paused yet (clock not saved): never written", !NightRules.MustWriteNight(false, true, true, 27000) && !NightRules.MustWriteNight(true, false, true, 27000));
		{
			var world = new PausedWorld();
			var day = new WorldClock { Time = 27000, DayTime = true, MoonPhase = 3, SundialCooldown = 2 };
			world.Begin(day);
			var live = day;
			if (NightRules.MustWriteNight(true, world.Active, live.DayTime, live.Time)) { live.DayTime = false; live.Time = NightRules.Midnight; }
			Check("the override writes night on the live clock only", !live.DayTime && live.Time == NightRules.Midnight);
			world.End(out WorldClock restore, out _);
			Check("the match end gives back exactly the saved day clock (time, day, moon, dials)", restore.Equals(day));
		}

		Console.WriteLine("== 3. the extended floor (ArenaFloor, R2): sized from the visible world, only default cells away from terrain, exact restore, journal ==");
		{
			var old = ArenaFloor.BlastBoxFootprint();
			Check("the v2 footprint was the blast box: 54 tiles each side, 30 rows down", old.HalfWidth == 54 && old.RowsDown == 30);
			Check("Terraria's forced minimum zoom (decompiled: max(1, w/1920, h/1200)): 1 at 1280x720 and 1920x1080, 1.333 at 2560x1440, 2 at 3840x2160, 1 at 1920x1200",
				ArenaFloor.TerrariaForcedMinimumZoom(1280, 720) == 1f && ArenaFloor.TerrariaForcedMinimumZoom(1920, 1080) == 1f && Math.Abs(ArenaFloor.TerrariaForcedMinimumZoom(2560, 1440) - 4f / 3f) < 1e-6 && ArenaFloor.TerrariaForcedMinimumZoom(3840, 2160) == 2f && ArenaFloor.TerrariaForcedMinimumZoom(1920, 1200) == 1f);
			Console.WriteLine("   screen      zoom   visible world px   floor must reach px     footprint (tiles)                               covers   v2 box covered?");
			var sizes = new[] { (1280, 720), (1920, 1080), (2560, 1440), (3840, 2160), (1920, 1200) };
			bool allCover = true, allWider = true;
			foreach (var (w, h) in sizes)
			{
				var v = ArenaFloor.VisibleWorldRect(w, h, ArenaFloor.TerrariaForcedMinimumZoom(w, h));
				var f = ArenaFloor.FootprintFor(in v);
				bool covers = ArenaFloor.Covers(in f, in v), oldCovers = ArenaFloor.Covers(old, in v);
				allCover &= covers; allWider &= f.HalfWidth >= old.HalfWidth && f.RowsDown >= old.RowsDown;
				Console.WriteLine($"   {w}x{h,-5} {v.Zoom,5:F3}   {v.ViewWidthPx,5:F0}x{v.ViewHeightPx,-5:F0}      +-{v.HalfWidthPx,5:F0} / {v.BottomPx,4:F0} down   {f,-48} {covers,-6}   {oldCovers}");
			}
			Check("every footprint covers its visible rectangle on both axes, and is at least the v2 box", allCover && allWider);
			var hd = ArenaFloor.VisibleWorldRect(1920, 1080, 1f);
			Check("1920x1080 at zoom 1: the view is 1920x1080 px; with FD's camera bounds (+-595 px, 280 px down) the floor must reach +-1555 px and 820 px down: 102 tiles each side and 56 rows (4 of margin)",
				hd.ViewWidthPx == 1920 && hd.ViewHeightPx == 1080 && Math.Abs(hd.HalfWidthPx - 1555) < 0.5 && Math.Abs(hd.BottomPx - 820) < 0.5 && ArenaFloor.FootprintFor(in hd).HalfWidth == 102 && ArenaFloor.FootprintFor(in hd).RowsDown == 56);
			Check("2560x1440 and 3840x2160 show the same 1920x1080 world pixels as 1080p (the forced minimum zoom): the same footprint", ArenaFloor.FootprintFor(ArenaFloor.VisibleWorldRect(2560, 1440, ArenaFloor.TerrariaForcedMinimumZoom(2560, 1440))).Width == ArenaFloor.FootprintFor(in hd).Width && ArenaFloor.FootprintFor(ArenaFloor.VisibleWorldRect(3840, 2160, 2f)).Rows == ArenaFloor.FootprintFor(in hd).Rows);
			Check("the v2 blast box did NOT cover a 1080p view (54 x 16 = 864 px < 1555; 30 x 16 = 480 < 820): the review's finding 4", !ArenaFloor.Covers(old, in hd));
			Check("a zoom below 1 or not a number is treated as 1 (never a bigger view than Terraria allows)", ArenaFloor.VisibleWorldRect(1920, 1080, 0.5f).Zoom == 1f && ArenaFloor.VisibleWorldRect(1920, 1080, float.NaN).Zoom == 1f);
			Check("ground bosses: King Slime, Eater, Deerclops, Queen Slime, Destroyer, Plantera, Golem; the fliers keep the normal FD",
				roster.Where(s => s.NeedsGround).Select(s => s.Id).SequenceEqual(new[] { "king-slime", "eater-of-worlds", "deerclops", "queen-slime", "the-destroyer", "plantera", "golem" }));
		}
		{
			// every non-default bit of a cell refuses the floor (ArenaFloor.IsDefaultCell), and the REAL reader sees each of them (FloorCellReader.cs compiled as it is, on the stub Tile)
			var def = new ArenaFloor.CellState();
			Check("a default cell is the only cell a floor tile may go into", ArenaFloor.IsDefaultCell(in def));
			var bits = new (string Name, Action<Terraria.Tile> Set)[]
			{
				("HasTile", t => t.HasTile = true), ("TileType", t => t.TileType = 7), ("WallType", t => t.WallType = 4),
				("TileFrameX", t => t.TileFrameX = 18), ("TileFrameY", t => t.TileFrameY = 18), ("WallFrameX", t => t.WallFrameX = 36), ("WallFrameY", t => t.WallFrameY = 36), ("TileFrameNumber", t => t.TileFrameNumber = 1), ("WallFrameNumber", t => t.WallFrameNumber = 1),
				("LiquidAmount", t => t.LiquidAmount = 1), ("LiquidType", t => t.LiquidType = 1), ("SkipLiquid", t => t.SkipLiquid = true), ("CheckingLiquid", t => t.CheckingLiquid = true),
				("IsActuated", t => t.IsActuated = true), ("HasActuator", t => t.HasActuator = true), ("TileColor", t => t.TileColor = 3), ("WallColor", t => t.WallColor = 3),
				("IsHalfBlock", t => t.IsHalfBlock = true), ("Slope", t => t.Slope = Terraria.ID.SlopeType.SlopeDownLeft), ("RedWire", t => t.RedWire = true), ("BlueWire", t => t.BlueWire = true),
				("GreenWire", t => t.GreenWire = true), ("YellowWire", t => t.YellowWire = true), ("IsTileInvisible", t => t.IsTileInvisible = true), ("IsWallInvisible", t => t.IsWallInvisible = true),
				("IsTileFullbright", t => t.IsTileFullbright = true), ("IsWallFullbright", t => t.IsWallFullbright = true),
			};
			var seen = new List<string>();
			foreach (var (name, set) in bits) { var t = new Terraria.Tile(); set(t); if (!FloorCellReader.IsDefault(t)) seen.Add(name); }
			Check($"the real reader refuses a tile with any of the {bits.Length} state members set (every non-derived member of Terraria.Tile in the installed XML: tile, type, wall, tile/wall frames and frame numbers, liquid amount/type/skip/checking, actuated, actuator, two paints, half block, slope, four wires, two invisibilities, two coatings) and accepts a pristine one", seen.Count == bits.Length && bits.Length == ArenaFloor.CellStateMembers && FloorCellReader.IsDefault(new Terraria.Tile()), "missed: " + string.Join(",", bits.Select(b => b.Name).Except(seen)));
			Check("INDEPENDENT (R2): a non-default TileType without HasTile is rejected", !FloorCellReader.IsDefault(new Terraria.Tile { TileType = 7 }));
			var placedTile = new Terraria.Tile { HasTile = true, TileType = 901, TileFrameX = 18, TileFrameY = 36, TileFrameNumber = 1 };
			var cleared = placedTile.Clone(); cleared.ClearTileModel();
			Check("the REAL Tile.ClearTile (decompiled: slope, halfBrick, active, inActive) leaves the floor's type and frames behind: not a restore", !cleared.HasTile && cleared.TileType == 901 && cleared.TileFrameX == 18 && !FloorCellReader.IsDefault(cleared));
			var reset = placedTile.Clone(); FloorCellReader.ResetToDefault(reset);
			Check("the explicit reset writes every member back: the tile is default again and equal to a pristine one", FloorCellReader.IsDefault(reset) && reset.Equals(new Terraria.Tile()));
			var dirty = new Terraria.Tile(); foreach (var (_, set) in bits) set(dirty); FloorCellReader.ResetToDefault(dirty);
			Check("the explicit reset clears all 27 members at once", FloorCellReader.IsDefault(dirty) && dirty.Equals(new Terraria.Tile()));
			var read = FloorCellReader.Read(new Terraria.Tile { TileType = 7, Slope = Terraria.ID.SlopeType.SlopeUpRight, GreenWire = true });
			Check("the reader maps every field (the type, the slope as its number, the wire)", read.TileType == 7 && read.Slope == 4 && read.GreenWire && !read.RedWire);
		}
		{
			// a box with the world's things inside: FD (and so the floor) is refused and nothing is written
			var g = SkyWorld(); int ax = 600, ay = 200;
			g.PlaceChest(ax + 10, ay + 5, 7);
			g.Cells[ax - 20, ay - 10].WallType = 4;
			g.Cells[ax + 30, ay + 20].LiquidAmount = 255;
			g.Cells[ax - 40, ay + 2].RedWire = true;
			var before = g.Clone();
			var check = FinalDestinationPlacement.Check(g, ax, ay, createFd: true, TestShapes.FinalDestination());
			Check("a chest, a wall, a liquid inside the box: Final Destination refuses (Blocked), so no floor can be asked for there", check.Verdict == AnchorVerdict.Blocked && check.BlockerCount >= 6, $"{check.Verdict} {check.BlockerCount}");
			Check("the refusal wrote nothing", g.SameAs(before));
		}
		{
			// an empty sky around FD: FD's own tiles, then the floor into the cells that may hold it; wired / actuated / painted / sloped cells and their neighbours are skipped; removal restores the grid exactly
			var g = SkyWorld(); int ax = 600, ay = 200;
			g.Cells[ax - 50, ay + 25].RedWire = true;
			g.Cells[ax + 50, ay + 28].HasActuator = true;
			g.Cells[ax - 54, ay + 3].BlueWire = true;
			g.Cells[ax + 70, ay + 10].IsActuated = true;   // an empty cell with the actuated flag (the review's example)
			g.Cells[ax - 80, ay + 40].TileColor = 5;       // a painted empty cell
			g.Cells[ax + 90, ay + 50].Slope = Terraria.ID.SlopeType.SlopeDownRight;   // a sloped empty cell
			g.Cells[ax - 95, ay + 45].TileType = 7;        // R3: a residual type without a tile (the reviewer's case)
			g.Cells[ax + 100, ay + 5].TileFrameX = 18;      // R3: a residual frame without a tile
			var shape = TestShapes.FinalDestination();
			Check("Final Destination fits here", FinalDestinationPlacement.Check(g, ax, ay, true, shape).Ok);
			foreach (var (x, y) in FinalDestinationPlacement.FootprintTiles(shape, ax, ay)) { g.Cells[x, y].HasTile = true; g.Cells[x, y].TileType = Fd; }
			var withFd = g.Clone();
			var footprint = ArenaFloor.FootprintFor(ArenaFloor.VisibleWorldRect(1920, 1080, 1f));
			var record = ArenaFloor.FloorRecord.At(ax, ay, in footprint);
			int expected = record.Tiles().Count(t => ArenaFloor.CanHold(withFd, t.X, t.Y));
			int placed = ArenaFloor.Place(g, record, out int skipped);
			Check("the floor fills every cell that may hold it (default and away from the world's terrain), skips FD's own tiles, the eight marked cells and their neighbours", placed == expected && placed + skipped == record.Count && skipped >= shape.FootprintCount + 8 * 9 - 14 && placed > record.Count / 2, $"{placed} placed, {skipped} skipped of {record.Count}; expected {expected}");
			Check("the marked cells and their neighbours got no floor (the residual type and frame too)", !g.IsFloor(ax - 50, ay + 25) && !g.IsFloor(ax - 49, ay + 25) && !g.IsFloor(ax + 70, ay + 10) && !g.IsFloor(ax + 71, ay + 11) && !g.IsFloor(ax - 80, ay + 40) && !g.IsFloor(ax + 90, ay + 50) && !g.IsFloor(ax + 89, ay + 49) && !g.IsFloor(ax - 95, ay + 45) && !g.IsFloor(ax - 94, ay + 46) && !g.IsFloor(ax + 100, ay + 5));
			Check("the wires, the actuator, the flag, the paint, the slope, the residual type and frame survived untouched", g.Cells[ax - 50, ay + 25].RedWire && g.Cells[ax + 50, ay + 28].HasActuator && g.Cells[ax - 54, ay + 3].BlueWire && g.Cells[ax + 70, ay + 10].IsActuated && g.Cells[ax - 80, ay + 40].TileColor == 5 && g.Cells[ax + 90, ay + 50].Slope == Terraria.ID.SlopeType.SlopeDownRight && g.Cells[ax - 95, ay + 45].TileType == 7 && g.Cells[ax + 100, ay + 5].TileFrameX == 18);
			Check("nothing outside the box changed", Enumerable.Range(0, g.Width).All(x => Enumerable.Range(0, g.Height).All(y => (x >= record.Left && x <= record.Right && y >= record.Top && y <= record.Bottom) || g.Cells[x, y].Equals(withFd.Cells[x, y]))));
			// mid-fight the player drops a block and a chest inside the box, and a floor cell is hammered away by the world (not ours any more)
			g.Solid(ax + 20, ay + 10, Dirt);
			g.PlaceChest(ax - 30, ay + 12, 9);
			var midFight = g.Clone();
			int removed = ArenaFloor.Remove(g, record);
			Check("removal clears the floor's own tiles only", removed == placed - 5, $"{removed} of {placed}");
			Check("the dirt block and the chest the player placed are untouched", g.Cells[ax + 20, ay + 10].TileType == Dirt && g.ChestIds[ax - 30, ay + 12] == 9 && g.Cells[ax - 29, ay + 13].TileFrameX == 18);
			Check("FD's tiles are untouched", FinalDestinationPlacement.FootprintTiles(shape, ax, ay).All(t => g.Cells[t.X, t.Y].TileType == Fd));
			var expectedGrid = midFight.Clone();
			foreach (var (x, y) in record.Tiles()) if (expectedGrid.IsFloor(x, y)) expectedGrid.ClearFloor(x, y);
			Check("the world after the removal is exactly the world without the floor (every bit of every cell equal)", g.SameAs(expectedGrid));
			int again = ArenaFloor.Remove(g, record);
			Check("a second removal does nothing (idempotent)", again == 0 && g.SameAs(expectedGrid));
		}
		{
			// terrain inside the footprint: a hill on the right reaches into the box; the floor never touches it, not even its neighbours
			var g = SkyWorld(); int ax = 600, ay = 200;
			for (int x = ax + 60; x < ax + 120; x++) for (int y = ay + 20; y < 350; y++) { g.Solid(x, y, Dirt); g.Cells[x, y].TileFrameX = 36; }
			g.Cells[ax - 70, ay + 15].WallType = 2;   // a lone wall in the sky
			var pristine = g.Clone();
			var record = ArenaFloor.FloorRecord.At(ax, ay, ArenaFloor.FootprintFor(ArenaFloor.VisibleWorldRect(1920, 1080, 1f)));
			int placed = ArenaFloor.Place(g, record, out int skipped);
			bool touchedTerrain = false;
			for (int x = 0; x < g.Width; x++) for (int y = 0; y < g.Height; y++)
				if (pristine.Cells[x, y].HasTile && pristine.Cells[x, y].TileType == Dirt && !g.Cells[x, y].Equals(pristine.Cells[x, y])) touchedTerrain = true;
			bool gap = true;
			foreach (var (x, y) in record.Tiles())
				if (g.IsFloor(x, y))
					for (int dy = -1; dy <= 1 && gap; dy++) for (int dx = -1; dx <= 1; dx++)
						if (g.InWorld(x + dx, y + dy) && pristine.Cells[x + dx, y + dy].HasTile && pristine.Cells[x + dx, y + dy].TileType == Dirt) { gap = false; break; }
			Check("the hill and the wall keep every bit (frames included); no floor cell touches a terrain cell (a one-cell gap); the sky part is floored", !touchedTerrain && gap && placed > 0 && skipped > 1500 && !g.IsFloor(ax - 70, ay + 15) && !g.IsFloor(ax - 69, ay + 16), $"{placed} placed, {skipped} skipped");
			ArenaFloor.Remove(g, record);
			Check("after the removal the world is pristine", g.SameAs(pristine));
		}
		{
			// the journal: a record written to fields and read back removes the same floor after a "crash"
			var g = SkyWorld(); int ax = 300, ay = 150;
			var record = ArenaFloor.FloorRecord.At(ax, ay, ArenaFloor.FootprintFor(ArenaFloor.VisibleWorldRect(1280, 720, 1f)));
			var pristine = g.Clone();
			ArenaFloor.Place(g, record, out _);
			var loaded = ArenaFloor.FloorRecord.FromFields(record.ToFields());
			Check("the journal round-trips (version, anchor, box)", loaded != null && loaded.Left == record.Left && loaded.Right == record.Right && loaded.Top == record.Top && loaded.Bottom == record.Bottom && loaded.AnchorX == ax);
			ArenaFloor.Remove(g, loaded);
			Check("the next load removes the floor from the journal: the world is pristine again", g.SameAs(pristine));
			Check("a damaged journal is refused, never applied", ArenaFloor.FloorRecord.FromFields(new Dictionary<string, object> { ["version"] = 99 }) == null);
		}
		{
			var record = ArenaFloor.FloorRecord.At(600, 200, ArenaFloor.BlastBoxFootprint());
			bool fdTile(int x, int y) => Math.Abs(x - 600) <= 18 && y == 200;
			Check("a fighter standing on the extension delays the removal", !ArenaFloor.CanRemove(record, new[] { (640, 200) }, fdTile));
			Check("a fighter on FD's own deck does not", ArenaFloor.CanRemove(record, new[] { (610, 200) }, fdTile));
			Check("a fighter in the air above the box, or nobody, does not", ArenaFloor.CanRemove(record, new[] { (640, 150) }, fdTile) && ArenaFloor.CanRemove(record, Array.Empty<(int, int)>(), fdTile));
		}
		{
			// Sol review of round 2, finding 3: the pause menu's restart on the same arena must not pull the extension from under a fighter standing on it.
			// The model of the host: a match that ends for good removes the floor now; a restart on the arena only asks, and the floor goes on the first
			// tick with nobody on the extension (BossRushFloorWorld.RequestNormal / Tick, ArenaFloor.CanRemove).
			Check("the policy: a match that ends for good removes the floor now, a restart on the arena waits for the players",
				BossFightHere.FloorAtMatchEnd(false) == FloorEnd.Now && BossFightHere.FloorAtMatchEnd(true) == FloorEnd.WhenFree);
			foreach (bool keepArena in new[] { false, true })
			{
				var g = SkyWorld(); int ax = 600, ay = 200;
				var record = ArenaFloor.FloorRecord.At(ax, ay, ArenaFloor.BlastBoxFootprint());
				ArenaFloor.Place(g, record, out _);
				bool fdTile(int x, int y) => Math.Abs(x - ax) <= 18 && y == ay;
				var feet = new List<(int, int)> { (ax + 40, ay) };      // a fighter on the extension, beyond FD's own deck
				bool wanted = false;
				int removedAtOnce = 0;
				if (BossFightHere.FloorAtMatchEnd(keepArena) == FloorEnd.Now) removedAtOnce = ArenaFloor.Remove(g, record);
				else wanted = true;
				bool underFeet = g.IsFloor(ax + 40, ay);
				int removedWhileStanding = 0;
				for (int tick = 0; tick < 120 && wanted; tick++)
					if (ArenaFloor.CanRemove(record, feet, fdTile)) { removedWhileStanding = ArenaFloor.Remove(g, record); wanted = false; }
				bool stillUnder = g.IsFloor(ax + 40, ay);
				feet[0] = (ax + 6, ay);                                    // the fighter walks onto Final Destination's own deck
				int removedAfter = 0;
				if (wanted && ArenaFloor.CanRemove(record, feet, fdTile)) { removedAfter = ArenaFloor.Remove(g, record); wanted = false; }
				if (!keepArena)
					Check("a match that ends for good: the extension is gone in the same call (the anchor goes with it)", removedAtOnce > 0 && !underFeet);
				else
					Check("a restart on the arena: the extension stays under a fighter standing on it for 120 ticks, and goes on the first tick he is on the deck",
						removedAtOnce == 0 && underFeet && removedWhileStanding == 0 && stillUnder && removedAfter > 0 && !g.IsFloor(ax + 40, ay) && !wanted);
			}
		}

		Console.WriteLine("== 4. the lock-on gate in the paused world (AutoAimWorldGate) ==");
		Check("the world not frozen: the aim works as before", AutoAimWorldGate.Allows(false, false) && AutoAimWorldGate.Allows(false, true));
		Check("frozen by an original mode's match (no enemies): off, as before", !AutoAimWorldGate.Allows(true, false));
		Check("frozen by a boss rush: ON (the bug: it was off)", AutoAimWorldGate.Allows(true, true));

		Console.WriteLine("== 5. lives and Boss Rush's own rules ==");
		Check("defaults: 3 lives, All back per boss (v2.1), Stock mode, Terraria bosses on, Terraria's music", BossRushRules.Defaults() is { Stock: 3, Regain: BossRushRules.RegainAll, Mode: BossRushMode.Stock, IncludeVanilla: true, SmashMusicWins: false });
		var r = new BossRushRules { Stock = 50 };
		Check("lives clamp to 1..9", r.Stock == 9 && new BossRushRules { Stock = -3 }.Stock == 1);
		r.Regain = 20; Check("regain never above the lives", r.Regain == 9);
		r.Stock = 2; Check("lowering the lives lowers a higher regain", r.Regain == 2);
		Check("saved out-of-range values are clamped, never refused", BossRushRules.FromSaved(0, 7, true, false) is { Stock: 1, Regain: 1, SmashMusicWins: true, IncludeVanilla: false });
		Check("a boss defeated: +regain, capped at the stock", BossRushLives.AfterBossDefeated(2, 3, 1) == 3 && BossRushLives.AfterBossDefeated(3, 3, 1) == 3 && BossRushLives.AfterBossDefeated(0, 3, 2) == 2 && BossRushLives.AfterBossDefeated(1, 3, 0) == 1);
		Check("a KO: -1, never below 0", BossRushLives.AfterKo(1) == 0 && BossRushLives.AfterKo(0) == 0);
		Check("a player out of lives who regains one comes back", BossRushLives.RegainRevives(0, 1) && !BossRushLives.RegainRevives(1, 2));

		Console.WriteLine("== 6. the run's order (v2.2): Terraria's progression; mod bosses by detected progression, or by life with a coin; nobody dropped (BossRushRunBuilder, ModdedProgression) ==");
		{
			var vanilla = Stages("king-slime", "eye-of-cthulhu", "skeletron", "the-destroyer", "skeletron-prime", "moon-lord");   // progression 1, 2, 5, 10, 11, 18; lives 2000, 2800, 4400, 80000, 28000, 50000
			Check("the vanilla roster carries every core's Classic life (NPC.SetDefaults, decompile): King Slime 2000, Eye 2800, Brain 1250, the Twins 43000 (both eyes), the Destroyer 80000, Moon Lord's core 50000",
				roster.All(s => s.LifeMax > 0) && BossRushRoster.Find("king-slime").LifeMax == 2000 && BossRushRoster.Find("eye-of-cthulhu").LifeMax == 2800 && BossRushRoster.Find("brain-of-cthulhu").LifeMax == 1250
				&& BossRushRoster.Find("the-twins").LifeMax == 43000 && BossRushRoster.Find("the-destroyer").LifeMax == 80000 && BossRushRoster.Find("moon-lord").LifeMax == 50000);
			Check("the roster carries Boss Checklist's progression of every Terraria boss (BossTracker 2.2.4: King Slime 1, Eye 2, Eater and Brain 3, Queen Slime 8, Cultist 17, Moon Lord 18), never decreasing along the roster",
				roster.All(s => s.HasProgression) && BossRushRoster.Find("king-slime").Progression == 1f && BossRushRoster.Find("eye-of-cthulhu").Progression == 2f && BossRushRoster.Find("eater-of-worlds").Progression == 3f
				&& BossRushRoster.Find("brain-of-cthulhu").Progression == 3f && BossRushRoster.Find("queen-slime").Progression == 8f && BossRushRoster.Find("lunatic-cultist").Progression == 17f && BossRushRoster.Find("moon-lord").Progression == 18f
				&& roster.Zip(roster.Skip(1), (a, b) => a.Progression <= b.Progression).All(ok => ok));
			Check("comparable lives: the higher at most the lower x 1.25 (2000 vs 2500 yes, 2000 vs 2501 no, either way round); 0 % = equal lives only; the tolerance stops at 200 %; no life is never comparable",
				BossRushRunBuilder.Comparable(2000, 2500, 25) && !BossRushRunBuilder.Comparable(2000, 2501, 25) && BossRushRunBuilder.Comparable(2500, 2000, 25)
				&& BossRushRunBuilder.Comparable(2000, 2000, 0) && !BossRushRunBuilder.Comparable(2000, 2001, 0) && BossRushRunBuilder.Comparable(100, 300, 999) && !BossRushRunBuilder.Comparable(100, 301, 999) && !BossRushRunBuilder.Comparable(0, 5, 25));
			var all = BossRushRunBuilder.Order(vanilla, null, true, 25, () => false);
			Check("Terraria bosses only: every chosen one in the progression order, never re-sorted by life (the Destroyer 80000 stays before Prime 28000)", all.Select(s => s.Id).SequenceEqual(vanilla.Select(s => s.Id))
				&& BossRushRunBuilder.Order(Stages("the-destroyer", "golem"), new List<BossStage>(), true, 25, () => false).Select(s => s.Id).SequenceEqual(new[] { "the-destroyer", "golem" }));
			// mod bosses: five with a detected progression, three without (the life fallback)
			var scourge = ModP("Desert Scourge", 4000, 1.6f); var hive = ModP("Hive Mind", 5000, 3.98f); var cryogen = ModP("Cryogen", 25000, 8.5f); var twin = ModP("Twin", 9000, 5f); var yharon = ModP("Yharon", 1000000, 22f);
			var crab = Mod("Y", "Crab", 2500); var junior = Mod("Y", "Golem Jr", 10000); var titan = Mod("Y", "Titan", 5000000);
			var mods = new List<BossStage> { yharon, crab, scourge, titan, hive, twin, junior, cryogen };
			var coins = new Queue<bool>(new[] { true });
			var log = new List<string>(); var places = new List<BossRushRunBuilder.Placement>();
			var mixed = BossRushRunBuilder.Order(vanilla, mods, true, 25, () => coins.Count > 0 && coins.Dequeue(), log, places);
			Check("mixed, coin (Terraria): King Slime, Crab (life 2500 ~ 2000: coin -> after), Desert Scourge (1.6), Eye (2), Hive Mind (3.98), Skeletron, Twin (5 = Skeletron's: Terraria first, no coin, v2.3), Cryogen (8.5), Golem Jr (life 10000 < Destroyer's: right before), Destroyer, Prime, Moon Lord, Titan (life above all: after Moon Lord), Yharon (22); nobody dropped",
				mixed.Select(s => s.Name).SequenceEqual(new[] { "King Slime", "Crab", "Desert Scourge", "Eye of Cthulhu", "Hive Mind", "Skeletron", "Twin", "Cryogen", "Golem Jr", "The Destroyer", "Skeletron Prime", "Moon Lord", "Titan", "Yharon" }) && mixed.Count == 14, string.Join(" > ", mixed.Select(s => s.Name)));
			Check("one log line per boss naming its source; the placements say detected / coin / fallback", log.Count == 14 && log.Count(l => l.Contains("the coin says")) == 1 && places.First(p => p.Stage == scourge) is { Detected: true, Coin: false } && places.First(p => p.Stage == twin) is { Detected: true, Coin: false } && places.First(p => p.Stage == twin).How.Contains("Terraria first")
				&& places.First(p => p.Stage == crab) is { Detected: false, Coin: true } && places.First(p => p.Stage == junior) is { Detected: false, Coin: false } && places.First(p => p.Stage == scourge).How.Contains("Boss Checklist") && places.All(p => !p.Vanilla || p.How.Contains("progression order")), string.Join(" | ", log));
			coins = new Queue<bool>(new[] { false });
			var other = BossRushRunBuilder.Order(vanilla, mods, true, 25, () => coins.Count > 0 && coins.Dequeue());
			Check("the coin the other way: Crab before King Slime; Twin still right after Skeletron (no coin on an equal progression); everything else the same", other.Select(s => s.Name).SequenceEqual(new[] { "Crab", "King Slime", "Desert Scourge", "Eye of Cthulhu", "Hive Mind", "Skeletron", "Twin", "Cryogen", "Golem Jr", "The Destroyer", "Skeletron Prime", "Moon Lord", "Titan", "Yharon" }), string.Join(" > ", other.Select(s => s.Name)));
			var modsOnly = BossRushRunBuilder.Order(vanilla, mods, false, 25, () => true);
			Check("Terraria off: the mod bosses alone on the roster's ladder (Crab ~ King Slime, Golem Jr before Queen Slime's 18000, Titan after Moon Lord, Yharon 22 last); Twin's 5 meets no chosen Terraria boss: no coin", modsOnly.Select(s => s.Name).SequenceEqual(new[] { "Crab", "Desert Scourge", "Hive Mind", "Twin", "Golem Jr", "Cryogen", "Titan", "Yharon" }), string.Join(" > ", modsOnly.Select(s => s.Name)));
			var strict = BossRushRunBuilder.Order(vanilla, new[] { crab }, true, 0, () => true);
			Check("tolerance 0: Crab 2500 is not comparable to King Slime 2000, so it goes right before the first Terraria boss with at least its life (Eye 2800), no coin", strict.Select(s => s.Name).SequenceEqual(new[] { "King Slime", "Crab", "Eye of Cthulhu", "Skeletron", "The Destroyer", "Skeletron Prime", "Moon Lord" }));
			var seeded1 = BossRushRunBuilder.Order(vanilla, mods, true, 25, Coin(42));
			var seeded2 = BossRushRunBuilder.Order(vanilla, mods, true, 25, Coin(42));
			Check("the same seed gives the same run (the coins are the only randomness)", seeded1.Select(s => s.Id).SequenceEqual(seeded2.Select(s => s.Id)));
			int terraria = 0, trials = 20000; var rng = new Random(7);
			for (int t = 0; t < trials; t++) if (BossRushRunBuilder.Order(Stages("king-slime"), new[] { crab }, true, 25, () => rng.Next(2) == 0)[0].Id == "king-slime") terraria++;
			Check($"over {trials} comparable pairs the coin is fair (about 50 % Terraria first)", Math.Abs(terraria / (double)trials - 0.5) < 0.02, $"{terraria / (double)trials:P1}");
			bool asked = false;
			Check("no coin is asked for a detected progression, equal (Twin 5 = Skeletron) or not (Yharon 22, Cryogen 8.5): the coin is the life fallback's only", BossRushRunBuilder.Order(Stages("king-slime", "skeletron"), new[] { yharon, cryogen, twin }, true, 25, () => { asked = true; return true; }) is { Count: 5 } eq && !asked && eq[1].Name == "Skeletron" && eq[2].Name == "Twin");
			Check("an unavailable mod boss never enters the run", BossRushRunBuilder.Order(null, new[] { new BossStage { Id = "mod:x/y", Name = "y", ModName = "x", LifeMax = 5, UnavailableReason = "no life" } }, true, 25, () => true).Count == 0);
			Check("equal lives keep their given order (a stable sort)", BossRushRunBuilder.ByLife(new[] { Mod("m", "B", 100), Mod("m", "A", 100), Mod("m", "C", 50) }).Select(s => s.Name).SequenceEqual(new[] { "C", "B", "A" }));
			// the sources (ModdedProgression): Boss Checklist's GetBossInfoDictionary and the bestiary order
			var dict = new Dictionary<string, Dictionary<string, object>>
			{
				["CalamityMod DesertScourge"] = new() { ["key"] = "CalamityMod DesertScourge", ["modSource"] = "CalamityMod", ["progression"] = 1.6f, ["isBoss"] = true, ["npcIDs"] = new List<int> { 5001, 5002, 5003 } },
				["CalamityMod GiantClam"] = new() { ["modSource"] = "CalamityMod", ["progression"] = 1.61f, ["isBoss"] = false, ["isMiniboss"] = true, ["npcIDs"] = new List<int> { 5004 } },
				["Terraria KingSlime"] = new() { ["modSource"] = "Terraria", ["progression"] = 1f, ["isBoss"] = true, ["npcIDs"] = new List<int> { 50 } },
				["Broken"] = new() { ["modSource"] = "X", ["progression"] = "not a number", ["npcIDs"] = new List<int> { 5005 } },
				["NoIds"] = new() { ["modSource"] = "X", ["progression"] = 2f },
			};
			var map = ModdedProgression.FromBossChecklist(dict);
			Check("Boss Checklist's dictionary: every npcID of a boss entry gets its progression and source; mini-bosses, broken and id-less entries are skipped", map.Count == 4 && map[5001].Progression == 1.6f && map[5003].Progression == 1.6f && map[50].Progression == 1f && !map.ContainsKey(5004) && !map.ContainsKey(5005) && map[5001].Source.Contains("Boss Checklist") && map[5001].Source.Contains("CalamityMod"), string.Join(",", map.Keys));
			Check("a wrong shape (null, a string, another dictionary) gives an empty map, never a throw", ModdedProgression.FromBossChecklist(null).Count == 0 && ModdedProgression.FromBossChecklist("Failure").Count == 0 && ModdedProgression.FromBossChecklist(new Dictionary<string, object>()).Count == 0);
			var priority = new List<int> { 664, 4, 5, 50, 535, 13, 14, 15, 266, 267, 668, 35, 36, 222, 7001, 113, 114, 657, 125, 126, 7002, 134, 262, 245, 370, 636, 439, 396, 397, 398, 7003 };   // vanilla's list (NPCID.Sets cctor) with three mod types inserted
			(float, string) VanillaOf(int type) { foreach (BossStage s in roster) if (s.IsCore(type)) return (s.Progression, s.Name); return (float.NaN, null); }
			Check("bestiary order: a mod type listed after Queen Bee is 4.5 'after Queen Bee'; after the Twins 9.5; added at the end 18.5 'after Moon Lord'; before everything 0.5; not listed: none",
				ModdedProgression.FromBestiaryOrder(priority, 7001, VanillaOf, out var p1) && p1.Progression == 4.5f && p1.Source.Contains("Queen Bee")
				&& ModdedProgression.FromBestiaryOrder(priority, 7002, VanillaOf, out var p2) && p2.Progression == 9.5f && p2.Source.Contains("The Twins")
				&& ModdedProgression.FromBestiaryOrder(priority, 7003, VanillaOf, out var p3) && p3.Progression == 18.5f && p3.Source.Contains("Moon Lord")
				&& ModdedProgression.FromBestiaryOrder(new List<int> { 7004, 50 }, 7004, VanillaOf, out var p4) && p4.Progression == 0.5f
				&& !ModdedProgression.FromBestiaryOrder(priority, 7005, VanillaOf, out _) && !ModdedProgression.FromBestiaryOrder(null, 7001, VanillaOf, out _));
			Check("the catalog keeps a fact's progression (and NaN when none)", ModdedBossCatalog.Build(new List<ModdedNpcFacts> { F("Z", "Z", "A", "A", 100, true, head: true, progression: 7.5f, source: "test"), F("Z", "Z", "B", "B", 200, true, head: true) }, "MeleeTerraria") is { Count: 2 } built && built[0].HasProgression && built[0].Progression == 7.5f && built[0].ProgressionSource == "test" && !built[1].HasProgression);
			WorkedExample();
		}

		Console.WriteLine("== 7. the catalog of other mods' bosses: detection, exclusions, order, sections ==");
		{
			var facts = new List<ModdedNpcFacts>
			{
				F("CalamityMod", "Calamity Mod", "DesertScourgeHead", "Desert Scourge", 2600, boss: true, ai: 6, head: true),
				F("CalamityMod", "Calamity Mod", "DesertScourgeBody", "Desert Scourge", 2600, boss: true, ai: 6, head: false),
				F("CalamityMod", "Calamity Mod", "DesertScourgeTail", "Desert Scourge", 2600, boss: true, ai: 6, head: false),
				F("CalamityMod", "Calamity Mod", "Crabulon", "Crabulon", 3000, boss: true, noGravity: false, head: true),
				F("CalamityMod", "Calamity Mod", "AresBody", "XF-09 Ares", 1300000, boss: true, head: true),
				F("CalamityMod", "Calamity Mod", "AresLaserCannon", "Ares Laser Cannon", 500000, boss: true, head: false),
				F("CalamityMod", "Calamity Mod", "SlimeGodCore", "The Slime God", 2000, boss: true, head: true, dontTakeDamage: true),
				F("CalamityMod", "Calamity Mod", "BrainIllusion", "Illusion", 1, boss: true, head: true, dontTakeDamage: true),
				F("CalamityMod", "Calamity Mod", "ThanatosBody1", "XM-05 Thanatos", 1000000, boss: true, ai: -1, head: false),
				F("CalamityMod", "Calamity Mod", "ThanatosHead", "XM-05 Thanatos", 1000000, boss: true, ai: -1, head: true),
				F("ThoriumMod", "Thorium", "TheGrandThunderBird", "The Grand Thunder Bird", 1700, boss: true, head: true),
				F("ThoriumMod", "Thorium", "GrandThunderBirdMinion", "Thunder Bird", 50, boss: false, head: false),
				F("ThoriumMod", "Thorium", "Viscount", "Viscount", 2600, boss: true, head: true),
				F("Alpha", "Alpha", "Twin", "Twin", 2600, boss: true, head: true),
				F("MeleeTerraria", "Melee Terraria", "OwnBoss", "Own", 100, boss: true, head: true),
				F("Beta", "Beta", "NoIcon", "No Icon", 5000, boss: true, head: false, counted: true),
			};
			var cat = ModdedBossCatalog.Build(facts, "MeleeTerraria");
			Check("main bosses only: worm head (not body/tail), Crabulon, Ares (not its cannon), Thanatos head, Thunder Bird (not its minion), Viscount, Twin, the counted-as-boss one; never this mod's",
				cat.Select(s => s.Name).OrderBy(n => n).SequenceEqual(new[] { "Crabulon", "Desert Scourge", "Illusion", "No Icon", "The Grand Thunder Bird", "The Slime God", "Twin", "Viscount", "XF-09 Ares", "XM-05 Thanatos" }.OrderBy(n => n)), string.Join(", ", cat.Select(s => s.Name)));
			Check("lowest life first; equal life by name (Desert Scourge 2600 < Twin 2600 < Viscount 2600)", cat.Select(s => s.LifeMax).SequenceEqual(cat.Select(s => s.LifeMax).OrderBy(l => l))
				&& cat.Where(s => s.LifeMax == 2600).Select(s => s.Name).SequenceEqual(new[] { "Desert Scourge", "Twin", "Viscount" }));
			Check("an invulnerable core is listed as unavailable with its reason", cat.First(s => s.Name == "The Slime God").UnavailableReason == "cannot be hurt directly" && !cat.First(s => s.Name == "Illusion").Available);
			Check("the worm's segments are the head's parts (clean-stage protection, cleanup), not stages", cat.First(s => s.Name == "Desert Scourge").Parts.Length == 2 && cat.First(s => s.Name == "XM-05 Thanatos").Parts.Length == 1);
			Check("Ares' cannon is Ares' part", cat.First(s => s.Name == "XF-09 Ares").Parts.Length == 1);
			Check("a boss with gravity or a worm needs the ground; a flier does not", cat.First(s => s.Name == "Crabulon").NeedsGround && cat.First(s => s.Name == "Desert Scourge").NeedsGround && !cat.First(s => s.Name == "XF-09 Ares").NeedsGround);
			Check("stage ids are stable names, never type numbers", cat.All(s => s.Id.StartsWith("mod:") && s.Id.Contains('/')));
			var sections = ModdedBossCatalog.Sections(cat);
			Check("one section per mod, by display name: Alpha, Beta, Calamity Mod, Thorium", sections.Select(s => s.Title).SequenceEqual(new[] { "Alpha", "Beta", "Calamity Mod", "Thorium" }));
			Check("inside a section the order is by life", sections.All(sec => sec.Stages.Select(s => s.LifeMax).SequenceEqual(sec.Stages.Select(s => s.LifeMax).OrderBy(l => l))));
			Check("no mod with bosses: no section (the screen then shows no mod section and no warning)", ModdedBossCatalog.Sections(ModdedBossCatalog.Build(new List<ModdedNpcFacts>(), "MeleeTerraria")).Count == 0);
			Check("worm segment names: Body/Tail/Body1 with a Head sibling are segments; AresBody and RavagerBody (no sibling) are the boss", ModdedBossCatalog.IsWormSegmentName("DevourerofGodsBody", n => n == "DevourerofGodsHead") && ModdedBossCatalog.IsWormSegmentName("ThanatosBody2", n => n == "ThanatosHead") && ModdedBossCatalog.IsWormSegmentName("StormWeaverTail", n => n == "StormWeaverHead") && !ModdedBossCatalog.IsWormSegmentName("AresBody", n => n == "AresLaserCannon") && !ModdedBossCatalog.IsWormSegmentName("RavagerBody", n => false));
			Check("a plan with mod ids round-trips through the fields with the catalog", BossRushPlan.FromFields("king-slime," + cat[0].Id + ",mod:Nope/X", true, 5, 2, cat, false) is { Stock: 5, Regain: 2, IncludeVanilla: false } p2 && p2.ModdedStages.Count == 1 && p2.StageIds.Count == 1);
		}

		Console.WriteLine("== 8. the screen: sections, bars, rules, the warning, Melee's letters ==");
		{
			var facts = new List<ModdedNpcFacts> { F("CalamityMod", "Calamity Mod", "Crabulon", "Crabulon", 3000, true, head: true), F("CalamityMod", "Calamity Mod", "SlimeGodCore", "The Slime God", 2000, true, head: true, dontTakeDamage: true) };
			var sections = ModdedBossCatalog.Sections(ModdedBossCatalog.Build(facts, "MeleeTerraria"));
			var m = new BossRushMenu(roster, null, BossRushRules.Defaults(), sections, null, "ATTENTION: some mods might not work properly with boss rush");
			Check("two sections (Terraria, Calamity Mod), the warning shown, Terraria first with every boss on", m.HasModSections && m.Sections.Count == 2 && m.Current.IsVanilla && m.Vanilla.SelectedCount == roster.Count);
			m.Step(new BossMenuInput { Up = true });
			Check("up from the first row reaches the section header", m.OnHeader);
			m.Step(new BossMenuInput { Right = true });
			Check("right on the header: the mod section, lowest life first (The Slime God 2000, Crabulon 3000)", m.SectionIndex == 1 && m.Current.Stages[0].Name == "The Slime God");
			m.Step(new BossMenuInput { Down = true }); m.Step(new BossMenuInput { Confirm = true });
			Check("an unavailable mod boss cannot be chosen (error sound)", !m.Current.Selected[0] && m.Sounds.Contains(3));
			m.Step(new BossMenuInput { Right = true }); m.Step(new BossMenuInput { Confirm = true });
			Check("Crabulon chosen", m.Current.Selected[1]);
			m.Step(new BossMenuInput { Left = true }); m.Step(new BossMenuInput { Left = true });
			Check("left from the first column reaches the bars", m.OnBars);
			// hotfix-bossrush (item 4): Lives / Regain / Terraria are rows of the Boss Rush Rules page now
			while (m.Cursor != (int)BossRushMenu.Bar.Rules) m.Step(new BossMenuInput { Down = true });
			m.Step(new BossMenuInput { Confirm = true });
			Check("item 4: A on Boss Rush Rules opens its page (the forward sound), on its first row", m.CurrentPage == BossRushMenu.Page.Rules && m.Cursor == 0 && m.Title == "Boss Rush Rules" && m.Sounds.Contains(1));
			while (m.Cursor != (int)BossRushMenu.Rule.Lives) m.Step(new BossMenuInput { Down = true });
			m.Step(new BossMenuInput { Right = true }); m.Step(new BossMenuInput { Right = true });
			Check("Lives: right adds (3 -> 5)", m.Rules.Stock == 5);
			m.Step(new BossMenuInput { Down = true }); m.Step(new BossMenuInput { Left = true });
			Check("Regain: left below All wraps to the lives (5)", m.Rules.Regain == 5);
			m.Step(new BossMenuInput { Right = true }); m.Step(new BossMenuInput { Right = true });
			Check("Regain: above the lives wraps to All, then 0 (Off)", m.Rules.Regain == 0 && m.RuleLabel((int)BossRushMenu.Rule.Regain) == "Regain: Off");
			m.Step(new BossMenuInput { Down = true }); m.Step(new BossMenuInput { Confirm = true });
			Check("Terraria toggles its bosses out", !m.Rules.IncludeVanilla && m.RuleLabel((int)BossRushMenu.Rule.Terraria) == "Terraria: Off");
			var plan = m.Plan();
			Check("the plan carries the rules and the mod choice; Terraria's stages are out when off", plan is { Stock: 5, Regain: 0, IncludeVanilla: false } && plan.ModdedStages.Count == 1 && plan.VanillaStages().Count == 0 && plan.StageIds.Count == roster.Count);
			m.Step(new BossMenuInput { Cancel = true });
			Check("item 4: B goes back to the main page, on the Boss Rush Rules bar, without leaving the screen", m.CurrentPage == BossRushMenu.Page.Main && m.OnBars && m.Cursor == (int)BossRushMenu.Bar.Rules && !m.WentBack && m.Sounds.Contains(0));
			m.Step(new BossMenuInput { Down = true });
			Check("the last bar is Start", m.Cursor == (int)BossRushMenu.Bar.Start);
			m.Step(new BossMenuInput { Confirm = true });
			Check("Start with a mod boss chosen starts", m.Started);
			var m2 = new BossRushMenu(roster, null, BossRushRules.FromSaved(3, 1, false, false), null, null, null);
			while (m2.Cursor != (int)BossRushMenu.Bar.Start || !m2.OnBars) m2.Step(new BossMenuInput { Left = true, Down = m2.OnBars });
			m2.Step(new BossMenuInput { Confirm = true });
			Check("Terraria off and no mod section: Start refuses (nothing to fight)", !m2.Started && m2.Sounds.Contains(3) && !m2.HasModSections);
			Check("without mod sections: no header switch, no warning", m2.Sections.Count == 1);
			var m3 = new BossRushMenu(roster, null, BossRushRules.Defaults(), sections, new HashSet<string> { ModdedBossCatalog.IdOf("CalamityMod", "Crabulon") }, "w");
			Check("the remembered mod choice comes back", m3.Sections[1].Selected[1] && !m3.Sections[1].Selected[0]);
			Check("every composed word of the screen uses only letters Melee's natural labels have (no K, Q, W, N, I, F, H, k, f, w, x, z, digits but 1)",
				BossRushMenu.ComposedWords.All(cw => cw.Word.All(ch => ch == ' ' || CssMenuLabel.SourceLabels.Any(l => l.Text.Contains(ch)))), string.Join(", ", BossRushMenu.ComposedWords.Where(cw => !cw.Word.All(ch => ch == ' ' || CssMenuLabel.SourceLabels.Any(l => l.Text.Contains(ch)))).Select(cw => cw.Word)));
			Check("the ATTENTION sentence cannot be composed (no 'w', no 'k' in Melee's label bank): the painter draws it as text", !"ATTENTION: some mods might not work properly with boss rush".All(ch => ch == ' ' || CssMenuLabel.SourceLabels.Any(l => l.Text.Contains(ch))));
			Check("eight rows fit above the description line (the last row's bottom is above y -15.7): a page's rows, the songs page's window", BossRushMenu.BarBox(BossRushMenu.MaxRows - 1).Bottom > -15.7f && BossRushMenu.RuleCount <= BossRushMenu.MaxRows && m.CellBox(16).Bottom > -15.7f && BossRushMenu.HeaderBox.Top < BossRushMenu.WarningY);
		}
		{
			var s = new ModeMenuSession(new MeleeRules(), 0, null, new BossRushMenu(roster));
			Press(s, down: true); Press(s, down: true); Press(s, confirm: true); Press(s, down: true); Press(s, confirm: true);
			Check("Special Melee > Boss Rush still opens the screen", s.Screen == MenuScreen.BossRush);
			Press(s, left: true);
			for (int i = 0; i < 3; i++) Press(s, down: true);   // hotfix-bossrush (item 4): All, Clear, Boss Rush Rules, Start
			Press(s, confirm: true);
			Check("START from the mode menu finishes with the BossRush mode and its plan (defaults: 3 lives, All back, Stock mode)", s.Finished && s.Picked == TerrasmashMode.BossRush && s.BossRush.Plan() is { Stock: 3, Regain: BossRushRules.RegainAll, Mode: BossRushMode.Stock });
		}

		Console.WriteLine("== 9. v2.1: the Mode bar, Stock (default) or Stamina (BossRushRules.Mode, BossRushLives.Read, MatchLife.WithStocksAdded) ==");
		{
			Check("the default mode is Stock (percent, knockback, the engine's stocks)", BossRushRules.Defaults().Mode == BossRushMode.Stock && !BossRushRules.Defaults().Stamina && BossRushRules.DefaultMode == BossRushMode.Stock && new BossRushPlan().Mode == BossRushMode.Stock && !BossRushPlan.FromSelection(null, false).StaminaMode);
			Check("a saved 1 is Stamina, 0 is Stock, an unknown number is the default", BossRushRules.FromSaved(3, 1, false, true, 1).Mode == BossRushMode.Stamina && BossRushRules.FromSaved(3, 1, false, true, 0).Mode == BossRushMode.Stock && BossRushRules.FromSaved(3, 1, false, true, 7).Mode == BossRushMode.Stock && BossRushRules.ModeOf(1) == BossRushMode.Stamina);
			var st = BossRushRules.FromSaved(3, 1, false, true, 1);
			Check("Clone, the plan of a selection and the plan's flat fields carry the mode", st.Clone().Stamina && BossRushPlan.FromSelection(new[] { true }, false, st).StaminaMode && BossRushPlan.FromFields("king-slime", false, 3, 1, null, true, 1).StaminaMode && !BossRushPlan.FromFields("king-slime", false, 3, 1, null, true, 0).StaminaMode && BossRushPlan.FromFields("king-slime", false, 3, 1, null, true, 1).ToString().Contains("Stamina"));
			Check("the mode's name: Stock / Stamina (the bar's value as text: the label bank has no k)", BossRushRules.ModeName(BossRushMode.Stock) == "Stock" && BossRushRules.ModeName(BossRushMode.Stamina) == "Stamina");
			var m = new BossRushMenu(roster);
			Check("item 4: the main page has four bars (All, Clear, Boss Rush Rules, Start), the rules page six rows (Mode, Music, Songs, Lives, Regain, Terraria); Mode reads Stock; the word Mode is composed in Melee's letters",
				BossRushMenu.BarCount == 4 && (int)BossRushMenu.Bar.Rules == 2 && (int)BossRushMenu.Bar.Start == 3 && m.BarLabel((int)BossRushMenu.Bar.Rules) == "Boss Rush Rules"
				&& BossRushMenu.RuleCount == 6 && (int)BossRushMenu.Rule.Mode == 0 && (int)BossRushMenu.Rule.Terraria == 5 && m.RuleLabel((int)BossRushMenu.Rule.Mode) == "Mode: Stock" && BossRushMenu.ComposedWords.Any(w => w.Word == "Mode" && w.Key == "bossrush/word/mode"));
			m.Step(new BossMenuInput { Left = true });   // from cell 0 to the bars
			while (m.Cursor != (int)BossRushMenu.Bar.Rules) m.Step(new BossMenuInput { Down = true });
			m.Step(new BossMenuInput { Confirm = true });   // the rules page, on Mode
			m.Step(new BossMenuInput { Confirm = true });
			Check("A on Mode: Stamina", m.Rules.Stamina && m.RuleLabel((int)BossRushMenu.Rule.Mode) == "Mode: Stamina" && m.Sounds.Contains(2));
			m.Step(new BossMenuInput { Right = true });
			bool backToStock = !m.Rules.Stamina;
			m.Step(new BossMenuInput { Left = true });
			Check("right on Mode: back to Stock; left: Stamina again", backToStock && m.Rules.Stamina);
			Check("the plan of the screen carries Stamina; the description names the HP rule", m.Plan().StaminaMode && m.Description.Contains("Stamina") && m.Description.Contains("0 HP"));
			// Stamina (gmstamina.c): a KO is the stamina KO at 0 HP or the blast zones; the host keeps the lives, nothing comes back by itself
			var ko = BossRushLives.Read(BossRushMode.Stamina, BossRushLives.StateAlive, true, 0);
			Check("Stamina: 0 HP (StaminaDead) is a KO: down and out, never 'coming back' (the host's 3 s respawn)", ko.Down && ko.Out && !ko.ComingBack);
			Check("Stamina: alive with HP left stands", !BossRushLives.Read(BossRushMode.Stamina, BossRushLives.StateAlive, false, 0).Down);
			Check("Stamina: the blast zones' KO (dead / eliminated) is down too; the respawn platform stands", BossRushLives.Read(BossRushMode.Stamina, BossRushLives.StateEliminated, false, 0).Down && BossRushLives.Read(BossRushMode.Stamina, BossRushLives.StateDead, false, 0).Down && !BossRushLives.Read(BossRushMode.Stamina, BossRushLives.StateRebirth, false, 0).Down);
			// Stock: the engine's own stock loss and respawn platform
			var lost = BossRushLives.Read(BossRushMode.Stock, BossRushLives.StateDead, false, 2);
			Check("Stock: a stock lost with stocks left is down but coming back by the engine's own platform, not out", lost.Down && lost.ComingBack && !lost.Out);
			Check("Stock: alive and the respawn platform stand", !BossRushLives.Read(BossRushMode.Stock, BossRushLives.StateAlive, false, 3).Down && !BossRushLives.Read(BossRushMode.Stock, BossRushLives.StateRebirth, false, 2).Down);
			var outS = BossRushLives.Read(BossRushMode.Stock, BossRushLives.StateEliminated, false, 0);
			Check("Stock: eliminated (the last stock gone) is out; dead with no stock left is out", outS.Down && outS.Out && !outS.ComingBack && BossRushLives.Read(BossRushMode.Stock, BossRushLives.StateDead, false, 0).Out);
			Check("Stock: the stamina flag means nothing under Smash rules", !BossRushLives.Read(BossRushMode.Stock, BossRushLives.StateAlive, true, 3).Down);
			Check("Stock: the lives are the engine's stocks, never negative", BossRushLives.LivesFromStocks(3) == 3 && BossRushLives.LivesFromStocks(-1) == 0);
			// lives and regain in both modes: the host's arithmetic is one; in Stock the engine's stocks get the regain through the carried re-creation
			int lives = 3; lives = BossRushLives.AfterKo(lives); lives = BossRushLives.AfterKo(lives);
			Check("Stamina: 3 lives, two KOs at 0 HP leave 1; a boss defeated with Regain 1 gives 2, with Regain All gives 3; never above Lives", lives == 1 && BossRushLives.AfterBossDefeated(lives, 3, 1) == 2 && BossRushLives.AfterBossDefeated(lives, 3, -1) == 3 && BossRushLives.AfterBossDefeated(3, 3, -1) == 3);
			var sm = new MeleeModesNative.MtbSlotMatch { StocksLeft = 1, PlayerState = MeleeModesNative.StateAlive };
			Check("Stock: the carried re-creation adds the regain to the engine's stocks (1 + 1 = 2, max 3), the state untouched", MatchLife.WithStocksAdded(in sm, 1, 3) is { StocksLeft: 2, PlayerState: MeleeModesNative.StateAlive });
			Check("Stock: Regain All refills (1 + 3 -> 3), a full slot stays full (3 + 1 -> 3), regain 0 changes nothing", MatchLife.WithStocksAdded(in sm, 3, 3).StocksLeft == 3 && MatchLife.WithStocksAdded(new MeleeModesNative.MtbSlotMatch { StocksLeft = 3 }, 1, 3).StocksLeft == 3 && MatchLife.WithStocksAdded(in sm, 0, 3).StocksLeft == 1);
			var elim = new MeleeModesNative.MtbSlotMatch { StocksLeft = 0, PlayerState = MeleeModesNative.StateEliminated };
			Check("Stock: an eliminated slot gets its stocks back but stays eliminated until the host's 3 s respawn (RespawnSlot), as in Stamina", MatchLife.WithStocksAdded(in elim, 1, 3) is { StocksLeft: 1, PlayerState: MeleeModesNative.StateEliminated });
			Check("the host's carry of a slot keeps the stocks and the state (CarryFor)", MatchLife.CarryFor(MatchLife.WithStocksAdded(in elim, 2, 3), 0f) is { Stocks: 2, State: MeleeModesNative.StateEliminated, StaminaDead: 0 });
		}

		Console.WriteLine("== 10. v2.1: Regain All by default (a refill after every boss), still 0..Lives; the save's migration ==");
		{
			var ra = BossRushRules.Defaults();
			Check("Regain All: -1, named All, worth the stock (3)", ra.RegainIsAll && ra.Regain == BossRushRules.RegainAll && ra.EffectiveRegain == 3 && BossRushRules.RegainName(ra.Regain) == "All" && BossRushRules.RegainName(0) == "Off" && BossRushRules.RegainName(2) == "2");
			Check("the user's example (Lives 3): at 1 stock +2 -> 3, at 2 stocks +1 -> 3, at 3 stays 3, never above Lives; a player at 0 comes back full", BossRushLives.AfterBossDefeated(1, 3, -1) == 3 && BossRushLives.AfterBossDefeated(2, 3, -1) == 3 && BossRushLives.AfterBossDefeated(3, 3, -1) == 3 && BossRushLives.AfterBossDefeated(0, 3, -1) == 3 && BossRushLives.RegainRevives(0, BossRushLives.AfterBossDefeated(0, 3, -1)));
			Check("a number still works (Lives 3, Regain 1: 1 -> 2; Regain 2: 1 -> 3)", BossRushLives.AfterBossDefeated(1, 3, 1) == 2 && BossRushLives.AfterBossDefeated(1, 3, 2) == 3);
			ra.Regain = 2; ra.Stock = 1;
			var a = new BossRushRules { Stock = 5 }; a.Regain = -7; bool allStays = a.RegainIsAll; a.Stock = 2;
			Check("a number is clamped by the lives (2 -> 1 when Lives drops to 1); All stays All whatever the lives (and is worth them)", ra.Regain == 1 && allStays && a.RegainIsAll && a.EffectiveRegain == 2);
			Check("saved: a negative number is All, a saved number stays", BossRushRules.FromSaved(3, -1, false).RegainIsAll && BossRushRules.FromSaved(3, 1, false).Regain == 1 && BossRushRules.FromSaved(3, 0, false).Regain == 0);
			Check("the plan: Regain All through the flat fields (-1) and from the screen's rules; the run uses the stock", BossRushPlan.FromFields("king-slime", false, 3, -1) is { Regain: BossRushRules.RegainAll, EffectiveRegain: 3 } && BossRushPlan.FromSelection(new[] { true }, false, BossRushRules.Defaults()).Regain == BossRushRules.RegainAll && BossRushPlan.FromFields("king-slime", false, 4, 2).EffectiveRegain == 2 && BossRushPlan.FromFields("king-slime", false, 3, -1).ToString().Contains("regain All"));
			var m = new BossRushMenu(roster);
			m.Step(new BossMenuInput { Left = true });
			while (m.Cursor != (int)BossRushMenu.Bar.Rules) m.Step(new BossMenuInput { Down = true });
			m.Step(new BossMenuInput { Confirm = true });   // hotfix-bossrush (item 4): the rules page
			while (m.Cursor != (int)BossRushMenu.Rule.Regain) m.Step(new BossMenuInput { Down = true });
			Check("the Regain row reads All by default", m.RuleLabel((int)BossRushMenu.Rule.Regain) == "Regain: All");
			m.Step(new BossMenuInput { Right = true });
			Check("right from All: 0 (Off)", m.Rules.Regain == 0 && m.RuleLabel((int)BossRushMenu.Rule.Regain) == "Regain: Off");
			m.Step(new BossMenuInput { Right = true }); m.Step(new BossMenuInput { Right = true }); m.Step(new BossMenuInput { Right = true });
			Check("right three times: 3 (= Lives)", m.Rules.Regain == 3 && m.RuleLabel((int)BossRushMenu.Rule.Regain) == "Regain: 3");
			m.Step(new BossMenuInput { Right = true });
			Check("right above Lives: around to All", m.Rules.RegainIsAll);
			m.Step(new BossMenuInput { Left = true });
			bool aroundToLives = m.Rules.Regain == 3;
			m.Step(new BossMenuInput { Confirm = true });
			Check("left below All: around to Lives (3); A on the bar steps too (3 -> All)", aroundToLives && m.Rules.RegainIsAll);
			Check("the save's migration: a v2 save (no version) gets All and keeps its other choices; a v2.1 save keeps its Regain (All, Off or a number)", BossRushRules.SavedRegain(1, true, 1) == BossRushRules.RegainAll && BossRushRules.SavedRegain(2, true, 1) == 1 && BossRushRules.SavedRegain(2, true, -1) == BossRushRules.RegainAll && BossRushRules.SavedRegain(2, true, 0) == 0 && BossRushRules.SavedRegain(2, false, 0) == BossRushRules.RegainAll && BossRushRules.SaveVersion == 2);
		}

		Console.WriteLine("== 11. v2.3: the Boss Checklist tip (only with mod bosses and without Boss Checklist) and the weak reference in build.txt ==");
		{
			const string text = "Tip: enable Boss Checklist so mod bosses follow their progression";
			Check("the tip exists while Boss Checklist is not loaded and is nothing when it is (or without a text)", BossRushMenu.TipFor(false, text) == text && BossRushMenu.TipFor(true, text) == null && BossRushMenu.TipFor(false, "") == null);
			var facts = new List<ModdedNpcFacts> { F("CalamityMod", "Calamity Mod", "Crabulon", "Crabulon", 3000, true, head: true) };
			var sections = ModdedBossCatalog.Sections(ModdedBossCatalog.Build(facts, "MeleeTerraria"));
			var withMods = new BossRushMenu(roster, null, BossRushRules.Defaults(), sections, null, "ATTENTION", BossRushMenu.TipFor(false, text));
			var loaded = new BossRushMenu(roster, null, BossRushRules.Defaults(), sections, null, "ATTENTION", BossRushMenu.TipFor(true, text));
			var noMods = new BossRushMenu(roster, null, BossRushRules.Defaults(), null, null, "ATTENTION", BossRushMenu.TipFor(false, text));
			Check("the tip shows only with a mod section AND Boss Checklist not loaded; never without mod bosses, never when it is loaded", withMods.ShowTip && withMods.Tip == text && !loaded.ShowTip && !noMods.ShowTip && noMods.HasModSections == false);
			Check("the tip sits under the warning, inside the screen", BossRushMenu.WarningY - BossRushMenu.TipDrop > BossRushMenu.HeaderTop && BossRushMenu.TipDrop > 0);
			string buildTxt = Environment.GetEnvironmentVariable("BOSSRUSH_BUILDTXT") ?? BuildTxtPath;
			var lines = File.ReadAllLines(buildTxt).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
			string weak = lines.FirstOrDefault(l => l.StartsWith("weakReferences", StringComparison.Ordinal));
			string strong = lines.FirstOrDefault(l => l.StartsWith("modReferences", StringComparison.Ordinal));
			var weakRefs = weak == null ? new List<string>() : weak.Split('=', 2)[1].Split(',').Select(r => r.Trim()).Where(r => r.Length > 0).ToList();
			Check("build.txt lists Boss Checklist as a weak (optional) reference, without a version (tModLoader's ModReference.Parse: 'name' or 'name@version'; a version on a reference can refuse the load: ModOrganizer DependencyVersionTooLow / MajorVersionMismatch), and never as a hard modReference",
				weakRefs.Contains("BossChecklist") && weakRefs.All(r => !r.Contains('@')) && (strong == null || !strong.Contains("BossChecklist")), buildTxt);
		}

		Console.WriteLine("== 12. R2 (review R1, finding 1): the world journals follow tModLoader's real hook order (OnWorldLoad -> LoadWorldData -> PostWorldLoad) ==");
		{
			// mid-run save, abrupt quit, reload: the floor comes back from the journal at PostWorldLoad, never before (the clock has no journal: tools/damage/WorldSaveTests.cs)
			var g = SkyWorld(); int ax = 300, ay = 150;
			var pristine = g.Clone();
			var record = ArenaFloor.FloorRecord.At(ax, ay, ArenaFloor.FootprintFor(ArenaFloor.VisibleWorldRect(1280, 720, 1f)));
			ArenaFloor.Place(g, record, out _);
			var savedFloor = record.ToFields();                        // SaveWorldData mid-run
			// ... abrupt quit; a new process loads the world
			var floorJournal = new WorldJournal<ArenaFloor.FloorRecord>();
			floorJournal.OnWorldLoad();
			Check("OnWorldLoad runs before LoadWorldData: nothing is pending yet (the v2 code restored here and found nothing: the review's finding)", floorJournal.Pending == null && floorJournal.PostWorldLoad() == null);
			floorJournal.Load(ArenaFloor.FloorRecord.FromFields(savedFloor));
			Check("LoadWorldData: the record is pending, nothing applied yet", floorJournal.Pending != null && floorJournal.Applied == 0 && g.IsFloor(ax, ay + 5));
			var fr = floorJournal.PostWorldLoad();
			if (fr != null) ArenaFloor.Remove(g, fr);
			Check("PostWorldLoad: the floor is removed (the world is pristine), once", fr != null && g.SameAs(pristine) && floorJournal.Applied == 1 && floorJournal.Pending == null);
			Check("a second PostWorldLoad applies nothing", floorJournal.PostWorldLoad() == null && floorJournal.Applied == 1);
			var j = new WorldJournal<ArenaFloor.FloorRecord>();
			j.OnWorldLoad(); j.Load(record);
			j.OnWorldLoad();
			Check("another world's load drops a pending record of the earlier one", j.Pending == null && j.Dropped == 1 && j.PostWorldLoad() == null);
			j.Load(record); j.OnWorldUnload();
			Check("an unload drops a pending record", j.Pending == null && j.Dropped == 2);
			j.OnWorldLoad(); j.Load(null);
			Check("a world without a journal (LoadWorldData with nothing): PostWorldLoad applies nothing", j.PostWorldLoad() == null && j.Applied == 0);
		}

		Console.WriteLine("== 13. R2 (finding 2): a Boss Rush always plays Melee's 150 HP; the other modes keep ModesConfig.StaminaHp ==");
		Check("the value MeleeModes sends to the creation: Boss Rush 150 whatever the setting (20, 999, 1); Stamina / Terrasmash keep theirs, clamped 1..999", TerrasmashModes.StaminaHpFor(TerrasmashMode.BossRush, 20) == 150 && TerrasmashModes.StaminaHpFor(TerrasmashMode.BossRush, 999) == 150 && TerrasmashModes.StaminaHpFor(TerrasmashMode.BossRush, 1) == 150
			&& TerrasmashModes.StaminaHpFor(TerrasmashMode.Stamina, 20) == 20 && TerrasmashModes.StaminaHpFor(TerrasmashMode.Terrasmash, 5000) == 999 && TerrasmashModes.StaminaHpFor(TerrasmashMode.Stock, 0) == 1 && TerrasmashModes.StaminaHpDefault == 150);

		Console.WriteLine("== 14. R2/R3 (findings R1-5, R2-4): one coin pair per Terraria anchor; the pair adjacent; the other competitors by life, no coin ==");
		{
			var ks = Stages("king-slime", "eye-of-cthulhu");   // 2000 (p1), 2800 (p2)
			var a = Mod("Y", "A", 1900); var b = Mod("Y", "B", 2100); var c = Mod("Y", "C", 1700);   // all comparable to King Slime's 2000 at 25 %
			var ds = ModP("Desert Scourge", 4000, 1.6f);                                               // detected: between King Slime and the Eye, outside the pair
			var coinsAsked = 0;
			List<string> Run(bool first, params BossStage[] mods) { coinsAsked = 0; return BossRushRunBuilder.Order(ks, mods, true, 25, () => { coinsAsked++; return first; }).Select(s => s.Name).ToList(); }
			var r1 = Run(false, b, a, ds); var r2 = Run(true, b, a, ds);
			Check("the reviewer's case, coin to the mod: A (the closest life, |1900-2000| = |2100-2000|: the tie goes to the lower life) is the one pair: A, King Slime; B (2100 > 2000) after the pair with no coin; then Desert Scourge, the Eye", r1.SequenceEqual(new[] { "A", "King Slime", "B", "Desert Scourge", "Eye of Cthulhu" }), string.Join(" > ", r1));
			Check("the reviewer's case, coin to Terraria: King Slime, A, B, Desert Scourge, the Eye", r2.SequenceEqual(new[] { "King Slime", "A", "B", "Desert Scourge", "Eye of Cthulhu" }) && coinsAsked == 1, string.Join(" > ", r2));
			foreach (bool first in new[] { false, true })
			{
				var names = Run(first, a, b);
				Check("INDEPENDENT (R2, adapted to the one-pair rule): the coin pair (A, King Slime) is adjacent, coin=" + first + "; B, unpaired, is outside the pair on its life's side and asked no coin", Math.Abs(names.IndexOf("A") - names.IndexOf("King Slime")) == 1 && names.IndexOf("B") > Math.Max(names.IndexOf("A"), names.IndexOf("King Slime")) && coinsAsked == 1, string.Join(" > ", names));
			}
			var places = new List<BossRushRunBuilder.Placement>();
			BossRushRunBuilder.Order(ks, new[] { b, a }, true, 25, () => true, null, places);
			Check("the placements say it: A carries the coin, B does not", places.First(p => p.Stage == a).Coin && !places.First(p => p.Stage == b).Coin && places.First(p => p.Stage == b).How.Contains("no coin"));
			var r3 = Run(true, a, b, c); var r4 = Run(false, a, b, c);
			Check("three competitors (C 1700, A 1900, B 2100): A pairs; C before the pair, B after; coin to Terraria: C, King Slime, A, B", r3.SequenceEqual(new[] { "C", "King Slime", "A", "B", "Eye of Cthulhu" }) && coinsAsked == 1, string.Join(" > ", r3));
			Check("three competitors, coin to the mod: C, A, King Slime, B", r4.SequenceEqual(new[] { "C", "A", "King Slime", "B", "Eye of Cthulhu" }) && coinsAsked == 1, string.Join(" > ", r4));
			var twin = ModP("Twin", 9000, 1f);   // progression 1 = King Slime's: Terraria first; it follows the pair
			var withEqual = BossRushRunBuilder.Order(ks, new[] { a, twin, ds }, true, 25, () => true).Select(s => s.Name).ToList();
			Check("a coin loser stays right after King Slime even when an equal-progression mod also follows it (King Slime, A, Twin, Desert Scourge, Eye)", withEqual.SequenceEqual(new[] { "King Slime", "A", "Twin", "Desert Scourge", "Eye of Cthulhu" }), string.Join(" > ", withEqual));
			var lowerFirst = BossRushRunBuilder.Order(ks, new[] { a, Mod("Y", "Tiny", 1000) }, true, 25, () => false).Select(s => s.Name).ToList();
			Check("a lower-life mod (not comparable: right before the step) goes before the pair, never inside it (Tiny, A, King Slime, Eye)", lowerFirst.SequenceEqual(new[] { "Tiny", "A", "King Slime", "Eye of Cthulhu" }), string.Join(" > ", lowerFirst));
			var off = BossRushRunBuilder.Order(ks, new[] { b, a, c }, false, 25, () => false).Select(s => s.Name).ToList();
			Check("Terraria off: the competitors keep their places around the (unplayed) step: C, A, B", off.SequenceEqual(new[] { "C", "A", "B" }), string.Join(" > ", off));
		}

		Console.WriteLine("== 15. R3: the reviewer's independent checks of R2, ported ==");
		{
			Check("INDEPENDENT (R2): a non-default TileType without HasTile is rejected by the real reader", !FloorCellReader.IsDefault(new Terraria.Tile { TileType = 7 }));
			bool Free(float x, float y) { const float half = 48; return !(x + half > 700 && x - half < 900 && y + half > -200 && y - half < 200); }
			var golem = BossFleeRules.ExitRuleFor(BossRushRoster.Golem);
			var want = BossFleeRules.PullBack(1300, 0, 0, 0, in golem);
			Check("INDEPENDENT (R2): the leash destination avoids the solid rectangle x=700..900, y=-200..200 (the wanted point is checked and walked back toward the target until the hitbox is free)", BossFleeRules.TryFindFreeSpot(want.X, want.Y, 0, 0, Free, out var spot) && !(spot.X + 48 > 700 && spot.X - 48 < 900 && spot.Y + 48 > -200 && spot.Y - 48 < 200), $"wanted {want}, spot {spot}");
			float px = -850, py = -640, gx = 1190 / MathF.Sqrt(2), gy = gx;
			Check("INDEPENDENT (R2): Golem at (1190/sqrt2, 1190/sqrt2) with the fighter at (-850, -640): 3173 px Manhattan > 3000: now caught by the leash (measured to the target, Golem's own metric)", BossFleeRules.NeedsPullBack(gx, gy, px, py, in golem));
			float pr = MathF.Sqrt(px * px + py * py);
			Check("INDEPENDENT (R2): Deerclops 1390 px opposite the fighter: 2454 px > 2400: now caught by the leash", BossFleeRules.NeedsPullBack(-px / pr * 1390, -py / pr * 1390, px, py, BossFleeRules.ExitRuleFor(BossRushRoster.Deerclops)));
		}

		Console.WriteLine("== 16. R4: the reviewer's adversarial checks of R3 (family boxes, the memory of destroyed parts), ported and driven through the real memory ==");
		{
			// ---- finding 1: the family moves only where EVERY member's box is free (BossFleeRules.TryRelocateFamily, the call the host makes)
			var reviewRule = BossFleeRules.ExitRuleFor(BossRushRoster.Golem);
			bool BoxFree(BossFleeRules.Box b) => !(b.X + b.W > 2470 && b.X < 2530 && b.Y + b.H > -60 && b.Y < 60);   // a solid block x 2470..2530, y -60..60
			var family = new[] { new BossFleeRules.Box(3200 - 40, -40, 80, 80), new BossFleeRules.Box(3300 - 40, -40, 80, 80) };   // the core (centre 3200) and a part 100 px to its right
			bool relocated = BossFleeRules.TryRelocateFamily(family, 3200, 0, 0, 0, in reviewRule, BoxFree, out float offX, out float offY);
			Check("REVIEW3 (adversarial): the family lands with EVERY hitbox free (core x=3200, part x=3300, solid x=2470..2530, Golem wants 2400): the core alone would be free at 2400 but the part would sit in the solid; the family check walks back until the part is clear too",
				relocated && family.All(b => BoxFree(b.Moved(offX, offY))) && 3200 + offX < 2400 - 32 && offY == 0, $"core lands {3200 + offX}, part lands {3300 + offX}");
			bool coreAlone = BossFleeRules.TryRelocateFamily(new[] { family[0] }, 3200, 0, 0, 0, in reviewRule, BoxFree, out float aloneX, out _);
			Check("the same case judged on the core alone (the round-3 behaviour): it lands at 2400, which puts the part into the solid", coreAlone && Math.Abs(3200 + aloneX - 2400) < 0.5f && !BoxFree(family[1].Moved(aloneX, 0)));
			Check("one member in a solid vetoes the candidate; an empty family never moves; a free family passes", !BossFleeRules.FamilyFree(family, -800, 0, BoxFree) && !BossFleeRules.FamilyFree(Array.Empty<BossFleeRules.Box>(), 0, 0, BoxFree) && BossFleeRules.FamilyFree(family, -896, 0, BoxFree));
			var stuck = new[] { family[0], new BossFleeRules.Box(3300 - 40, -60, 80, 120) };   // a 120-px-tall segment that is in solids at every candidate
			Check("a member whose box is in solids at every candidate vetoes them all: nobody moves (the core alone would have found a spot)",
				!BossFleeRules.TryRelocateFamily(stuck, 3200, 0, 0, 0, in reviewRule, b => b.H < 100, out float sx, out float sy) && sx == 0 && sy == 0 && BossFleeRules.TryRelocateFamily(new[] { stuck[0] }, 3200, 0, 0, 0, in reviewRule, b => b.H < 100, out _, out _));
			Check("a free field moves the whole family by the same offset the core needs (landing 2400 Manhattan from the target): no member is left behind",
				BossFleeRules.TryRelocateFamily(family, 3200, 0, 0, 0, in reviewRule, _ => true, out float freeX, out float freeY) && Math.Abs(freeX + 800) < 0.5f && freeY == 0);

			// ---- finding 2: the memory of the family, tick by tick (FamilyLifeMemory is what BossRushSystem feeds each tick and asks on each spawn)
			{   // the reviewer's first reproduction: Skeletron's two hands of 1000, one killed, then the flight
				BossStage st = BossRushRoster.Find("skeletron");
				var head = new FightNpc(BossRushRoster.SkeletronHead, 4400, 4400); var handA = new FightNpc(BossRushRoster.SkeletronHand, 1000, 1000); var handB = new FightNpc(BossRushRoster.SkeletronHand, 1000, 1000);
				var all = new[] { head, handA, handB }; var mem = new FamilyLifeMemory(); long t = 100;
				mem.StageBegin(0);
				Observe(mem, st, t++, 0, true, all);
				Check("healthy: the memory sees two hands alive", mem.AliveCount(BossRushRoster.SkeletronHand) == 2);
				handA.Destroy();
				bool seen = Observe(mem, st, t++, 0, true, all);
				Check("a destroyed hand stops counting at once (the memory says one hand), and a death is not a flight", seen && mem.AliveCount(BossRushRoster.SkeletronHand) == 1);
				handB.Life = 600;
				Observe(mem, st, t++, 0, true, all);
				head.Vanish(); handB.Vanish();   // the flight: the head leaves without a death and the surviving hand deactivates with it IN THE SAME TICK
				bool recorded = Observe(mem, st, t++, 0, true, all);
				Check("the flight tick is not recorded: the hand that deactivated with the head is not 'destroyed' (the memory still says one hand with 600)", !recorded && mem.AliveCount(BossRushRoster.SkeletronHand) == 1);
				mem.StageBegin(1);
				List<int?> headBack = Respawn(mem, st, t, 1, BossRushRoster.SkeletronHead, 1, 4400), handsBack = Respawn(mem, st, t, 1, BossRushRoster.SkeletronHand, 2, 1000);
				Check("REVIEW3 (adversarial): Skeletron hands 2000 -> 1000 stay 1000: only the surviving hand comes back (with its 600), the second stands for the destroyed one and stays dead; the head keeps its exact life",
					headBack[0] == 4400 && handsBack[0] == 600 && handsBack[1] == null, $"head {headBack[0]}, hands {handsBack[0]}/{handsBack[1]}");
			}
			{   // the reviewer's second reproduction: a destroyed unique Prime limb must not come back
				BossStage st = BossRushRoster.Find("skeletron-prime");
				var head = new FightNpc(BossRushRoster.SkeletronPrime, 28000, 28000); var cannon = new FightNpc(BossRushRoster.PrimeCannon, 850, 1000); var saw = new FightNpc(BossRushRoster.PrimeSaw, 700, 1000);
				var vice = new FightNpc(BossRushRoster.PrimeVice, 1000, 1000); var laser = new FightNpc(BossRushRoster.PrimeLaser, 1000, 1000);
				var all = new[] { head, cannon, saw, vice, laser }; var mem = new FamilyLifeMemory(); long t = 100;
				mem.StageBegin(0);
				Observe(mem, st, t++, 0, true, all);
				cannon.Destroy();   // its last living HP was 850
				Observe(mem, st, t++, 0, true, all);
				Check("a unique limb that is destroyed drops its type to zero alive (the partial edit kept the last live count and 850 HP)", mem.AliveCount(BossRushRoster.PrimeCannon) == 0 && mem.Knows(BossRushRoster.PrimeCannon));
				head.Vanish(); saw.Vanish(); vice.Vanish(); laser.Vanish();
				Observe(mem, st, t++, 0, true, all);
				mem.StageBegin(1);
				List<int?> cannonBack = Respawn(mem, st, t, 1, BossRushRoster.PrimeCannon, 1, 1000), sawBack = Respawn(mem, st, t, 1, BossRushRoster.PrimeSaw, 1, 1000), viceBack = Respawn(mem, st, t, 1, BossRushRoster.PrimeVice, 1, 1000), headBack = Respawn(mem, st, t, 1, BossRushRoster.SkeletronPrime, 1, 28000);
				Check("REVIEW3 (adversarial): the destroyed Prime cannon does not come back; the saw keeps its 700, the vice its 1000, the head its exact life",
					cannonBack[0] == null && sawBack[0] == 700 && viceBack[0] == 1000 && headBack[0] == 28000, $"cannon {cannonBack[0]?.ToString() ?? "stays dead"}, saw {sawBack[0]}");
			}
			{   // the Eater of Worlds (every segment is a core): killed segments never zero the healthy ones; no per-type killed flag
				BossStage st = BossRushRoster.Find("eater-of-worlds");
				var head = new FightNpc(BossRushRoster.EaterofWorldsHead, 200, 200); var tail = new FightNpc(BossRushRoster.EaterofWorldsTail, 150, 150);
				var bodies = Enumerable.Range(0, 50).Select(_ => new FightNpc(BossRushRoster.EaterofWorldsBody, 90, 150)).ToList();
				var all = new List<FightNpc>(bodies) { head, tail }; var mem = new FamilyLifeMemory(); long t = 100;
				mem.StageBegin(0);
				for (int i = 0; i < 10; i++) bodies[i].Destroy();
				Observe(mem, st, t++, 0, true, all);
				Check("10 of 50 segments killed: 40 bodies alive in the memory", mem.AliveCount(BossRushRoster.EaterofWorldsBody) == 40);
				foreach (FightNpc n in all) if (n.Active) n.Vanish();   // every living segment leaves without a death
				Check("the whole worm vanishing is a flight (the 10 killed ones are deaths, not departures): the tick is not recorded", !Observe(mem, st, t++, 0, true, all) && mem.AliveCount(BossRushRoster.EaterofWorldsBody) == 40);
				mem.StageBegin(1);
				List<int?> bodiesBack = Respawn(mem, st, t, 1, BossRushRoster.EaterofWorldsBody, 50, 150);
				Check("REVIEW3: the Eater's 50 segments come back as the memory says: the first 40 with their 90 of 150, the last 10 with 1 HP; the healthy segments are never zeroed",
					bodiesBack.Take(40).All(l => l == 90) && bodiesBack.Skip(40).All(l => l == 1), $"{bodiesBack.Count(l => l == 90)} x 90, {bodiesBack.Count(l => l == 1)} x 1");
				Check("the head and the tail (one each) come back with their exact life", Respawn(mem, st, t, 1, BossRushRoster.EaterofWorldsHead, 1, 200)[0] == 200 && Respawn(mem, st, t, 1, BossRushRoster.EaterofWorldsTail, 1, 150)[0] == 150);
				var mem1 = new FamilyLifeMemory(); var one = Enumerable.Range(0, 50).Select(_ => new FightNpc(BossRushRoster.EaterofWorldsBody, 150, 150)).ToList();
				mem1.StageBegin(0); one[7].Destroy(); Observe(mem1, st, 1, 0, true, one);
				foreach (FightNpc n in one) if (n.Active) n.Vanish();
				Observe(mem1, st, 2, 0, true, one); mem1.StageBegin(1);
				List<int?> oneBack = Respawn(mem1, st, 3, 1, BossRushRoster.EaterofWorldsBody, 50, 150);
				Check("one segment killed of 50: 49 come back healthy and exactly one with 1 HP (a per-type 'killed' flag would have put every future body at 1 HP)", oneBack.Count(l => l == 150) == 49 && oneBack.Count(l => l == 1) == 1);
			}
			{   // the Twins: a killed eye comes back as good as dead; a death is not a flight; both killed (the win) is not a flight
				BossStage st = BossRushRoster.Find("the-twins");
				var ret = new FightNpc(BossRushRoster.Retinazer, 20000, 20000); var spaz = new FightNpc(BossRushRoster.Spazmatism, 12000, 23000);
				var all = new[] { ret, spaz }; var mem = new FamilyLifeMemory(); long t = 100;
				mem.StageBegin(0);
				ret.Destroy();
				bool seen = Observe(mem, st, t++, 0, true, all);
				Check("one eye killed, the other alive: not a flight; the memory says Retinazer 0, Spazmatism 1", seen && mem.AliveCount(BossRushRoster.Retinazer) == 0 && mem.AliveCount(BossRushRoster.Spazmatism) == 1);
				spaz.Vanish();
				Check("the other eye leaves without a death while the first is dead: a flight (nothing active, one gone)", !Observe(mem, st, t++, 0, true, all));
				mem.StageBegin(1);
				Check("REVIEW3: the killed eye comes back with 1 HP (still to be killed for the win), the living one with its exact 12000", Respawn(mem, st, t, 1, BossRushRoster.Retinazer, 1, 20000)[0] == 1 && Respawn(mem, st, t, 1, BossRushRoster.Spazmatism, 1, 23000)[0] == 12000);
				var win = new FamilyLifeMemory(); var ret2 = new FightNpc(BossRushRoster.Retinazer, 10, 20000); var spaz2 = new FightNpc(BossRushRoster.Spazmatism, 10, 23000);
				win.StageBegin(0); ret2.Destroy(); spaz2.Destroy();
				Check("both eyes killed (the win) is not a flight: the observation is recorded", Observe(win, st, 1, 0, true, new[] { ret2, spaz2 }) && win.AliveCount(BossRushRoster.Retinazer) == 0);
			}
			{   // a stray core that vanishes while others are active is not a flight
				BossStage st = BossRushRoster.Find("eater-of-worlds"); var mem = new FamilyLifeMemory(); mem.StageBegin(0);
				var segs = Enumerable.Range(0, 5).Select(_ => new FightNpc(BossRushRoster.EaterofWorldsBody, 150, 150)).ToList(); segs[2].Vanish();
				Check("one segment disappears before any live observation: no life to recover", Observe(mem, st, 1, 0, true, segs) && mem.AliveCount(BossRushRoster.EaterofWorldsBody) == 4);
			}
			{   // the restart: frozen until the stage is Active again, arrivals judged inside the window only, a second flight re-learns
				BossStage st = BossRushRoster.Find("skeletron");
				var head = new FightNpc(BossRushRoster.SkeletronHead, 4400, 4400); var handA = new FightNpc(BossRushRoster.SkeletronHand, 1000, 1000); var handB = new FightNpc(BossRushRoster.SkeletronHand, 1000, 1000);
				var mem = new FamilyLifeMemory(); mem.StageBegin(0);
				Observe(mem, st, 1, 0, true, new[] { head, handA, handB }); handA.Destroy(); Observe(mem, st, 2, 0, true, new[] { head, handA, handB });
				head.Vanish(); handB.Vanish(); Observe(mem, st, 3, 0, true, new[] { head, handA, handB });
				mem.StageBegin(1);
				Check("after the restart, while the stage is not Active (Prepare, Summoning) the empty world is not observed: the memory keeps the fight as it was", !Observe(mem, st, 500, 1, false, Array.Empty<FightNpc>()) && mem.AliveCount(BossRushRoster.SkeletronHand) == 1);
				const long tA = 1000;
				var newHead = new FightNpc(BossRushRoster.SkeletronHead, 4400, 4400); var newHandA = new FightNpc(BossRushRoster.SkeletronHand, 1000, 1000);
				var handsBack = Respawn(mem, st, tA - 30, 1, BossRushRoster.SkeletronHand, 2, 1000);
				Check("arrivals during the summon are judged against the frozen memory (one survives, one stays dead)", handsBack[0] == 1000 && handsBack[1] == null);
				Check("the first Active tick starts the grace; for 120 more ticks arrived members are observed and spawns are judged", Observe(mem, st, tA, 1, true, new[] { newHead, newHandA }) && mem.Judging(tA + 119, 1) && Observe(mem, st, tA + 119, 1, true, new[] { newHead, newHandA }) && mem.AliveCount(BossRushRoster.SkeletronHand) == 1);
				Check("after the grace, spawns are no longer arrivals of the restart: a clone or hook that appears later in the fight keeps its fresh stats", !mem.Judging(tA + 120, 1) && Respawn(mem, st, tA + 500, 1, BossRushRoster.SkeletronHand, 2, 1000).All(l => l == 1000));
				newHandA.Life = 400;
				Check("after the grace the memory observes again (the survivor with 400)", Observe(mem, st, tA + 120, 1, true, new[] { newHead, newHandA }) && mem.AliveCount(BossRushRoster.SkeletronHand) == 1);
				newHead.Vanish(); newHandA.Vanish();
				Check("a second flight is not recorded either", !Observe(mem, st, tA + 200, 1, true, new[] { newHead, newHandA }));
				mem.StageBegin(2);
				List<int?> again = Respawn(mem, st, tA + 300, 2, BossRushRoster.SkeletronHand, 2, 1000);
				Check("REVIEW3: across two flights the progress never grows back: the one surviving hand returns with 400 (not 1000, not two hands), the other stays dead", again[0] == 400 && again[1] == null, $"{again[0]}/{again[1]}");
				Check("a first attempt is never an arrival (retries 0): no judging", !mem.Judging(5, 0) && new FamilyLifeMemory().Observing(5, 0, false));
				var unknown = new FamilyLifeMemory(); unknown.StageBegin(1);
				Check("a type never seen alive is not judged: its fresh stats (Moon Lord's hands before the core made them); minions are never judged", Respawn(unknown, BossRushRoster.Find("moon-lord"), 5, 1, BossRushRoster.MoonLordHand, 2, 18000).All(l => l == 18000) && Respawn(mem, st, 5, 2, 99999, 1, 10)[0] == 10);
			}

			// ---- the pure rules the memory is made of
			int hand0 = BossFleeRules.ResummonArrival(0, 1, 1000, 1000, 1000, 1000, core: false, out var fate0);
			int hand1 = BossFleeRules.ResummonArrival(1, 1, 1000, 1000, 1000, 1000, core: false, out var fate1);
			Check("ResummonArrival: with one hand alive of two, arrival 0 keeps 1000 and arrival 1 stays dead", hand0 == 1000 && fate0 == BossFleeRules.ArrivalFate.Restored && hand1 == 0 && fate1 == BossFleeRules.ArrivalFate.Despawn);
			int limb = BossFleeRules.ResummonArrival(0, 0, 0, 0, 850, 1000, core: false, out var limbFate);
			Check("ResummonArrival: nobody of the type alive -> a part stays dead, a core comes back with 1 HP", limb == 0 && limbFate == BossFleeRules.ArrivalFate.Despawn && BossFleeRules.ResummonArrival(0, 0, 0, 0, 7000, 20000, core: true, out var eyeFate) == 1 && eyeFate == BossFleeRules.ArrivalFate.AsGoodAsDead);
			Check("ResummonArrival: nothing restores more than the living count (arrival index 3 of 3 alive stays dead; index 2 keeps its fraction)", BossFleeRules.ResummonArrival(3, 3, 300, 600, 100, 200, false, out var f3) == 0 && f3 == BossFleeRules.ArrivalFate.Despawn && BossFleeRules.ResummonArrival(2, 3, 300, 600, 100, 200, false, out var f2) == 100 && f2 == BossFleeRules.ArrivalFate.Restored);
			Check("FlightUnderway: a core gone and none active; never while one is active; never with nobody gone", BossFleeRules.FlightUnderway(1, 0) && BossFleeRules.FlightUnderway(5, 0) && !BossFleeRules.FlightUnderway(1, 1) && !BossFleeRules.FlightUnderway(0, 0));

			// the reviewer's 80 geometries: every landing point sits below the trigger in that AI's own metric
			int checks = 0;
			foreach (int type in new[] { BossRushRoster.Golem, BossRushRoster.Deerclops, BossRushRoster.CultistBoss, BossRushRoster.BrainofCthulhu, BossRushRoster.DukeFishron })
				foreach (float tx in new[] { -850f, 850f }) foreach (float ty in new[] { -640f, 480f })
					foreach (float angle in new[] { 0f, 0.7f, 2.4f, 4.2f })
					{
						var rule = BossFleeRules.ExitRuleFor(type);
						var point = BossFleeRules.PullBack(tx + 8000 * MathF.Cos(angle), ty + 8000 * MathF.Sin(angle), tx, ty, in rule);
						if (BossFleeRules.Distance(rule.Metric, tx, ty, point.X, point.Y) < rule.TriggerPx) checks++;
					}
			Check("REVIEW3: 80 target corners / directions across all five decompiled metrics land below their triggers", checks == 80, $"{checks}/80");
		}

		        {
            var st = BossRushRoster.Find("skeletron");
            var mem = new FamilyLifeMemory(); mem.StageBegin(0);
            var head = new FightNpc(BossRushRoster.SkeletronHead, 4400, 4400);
            var hand = new FightNpc(BossRushRoster.SkeletronHand, 600, 1000);
            Observe(mem, st, 1, 0, true, new[] { head, hand });
            head.Vanish(); hand.Vanish(); Observe(mem, st, 2, 0, true, new[] {head, hand});
            mem.StageBegin(1);
            Respawn(mem, st, 500, 1, head.Type, 1, 4400);
            Respawn(mem, st, 500, 1, hand.Type, 1, 1000);
            var h2 = new FightNpc(head.Type, 4400, 4400);
            var a2 = new FightNpc(hand.Type, 400, 1000);
            Observe(mem, st, 501, 1, true, new[] {h2, a2});
            Observe(mem, st, 502, 1, true, new[] {h2, a2});
            a2.Destroy(); Observe(mem, st, 503, 1, true, new[] {h2, a2});
            h2.Vanish(); Observe(mem, st, 504, 1, true, new[] {h2, a2});
            mem.StageBegin(2);
            var back = Respawn(mem, st, 900, 2, hand.Type, 1, 1000);
            Check("INDEPENDENT: second flight within grace preserves destroyed hand", back[0] == null, "actual=" + back[0]);
        }
        {
            var st = BossRushRoster.Find("skeletron");
            var mem = new FamilyLifeMemory(); mem.StageBegin(0);
            var head = new FightNpc(BossRushRoster.SkeletronHead, 4400, 4400);
            var hand = new FightNpc(BossRushRoster.SkeletronHand, 600, 1000);
            Observe(mem, st, 1, 0, true, new[] { head, hand });
            head.Vanish(); hand.Vanish(); Observe(mem, st, 2, 0, true, new[] {head, hand});
            mem.StageBegin(1);
            Respawn(mem, st, 500, 1, head.Type, 1, 4400);
            Respawn(mem, st, 500, 1, hand.Type, 1, 1000);
            var h2 = new FightNpc(head.Type, 4400, 4400);
            var a2 = new FightNpc(hand.Type, 400, 1000);
            Observe(mem, st, 501, 1, true, new[] {h2, a2});
            Observe(mem, st, 502, 1, true, new[] {h2, a2});
            a2.Destroy(); h2.Vanish(); Observe(mem, st, 503, 1, true, new[] {h2, a2});
            h2.Vanish(); Observe(mem, st, 504, 1, true, new[] {h2, a2});
            mem.StageBegin(2);
            var back = Respawn(mem, st, 900, 2, hand.Type, 1, 1000);
            Check("R5: death in the very same tick as full flight is preserved", back[0] == null, "actual=" + back[0]);
        }
        {
            var st = BossRushRoster.Find("the-twins"); var mem = new FamilyLifeMemory(); mem.StageBegin(0);
            var a = new FightNpc(st.Cores[0], 600, 1000); var b = new FightNpc(st.Cores[1], 700, 1000);
            Observe(mem, st, 1, 0, true, new[] {a,b});
            a.Vanish(); Observe(mem, st, 2, 0, true, new[] {a,b});
            b.Vanish(); Observe(mem, st, 3, 0, true, new[] {a,b});
            mem.StageBegin(1);
            var back = Respawn(mem, st, 500, 1, a.Type, 1, 1000);
            Check("INDEPENDENT: staggered core flights preserve first vanished survivor", back[0] == 600, "actual=" + back[0]);
        }
        {
            int cases=0;
            foreach (int n in new[]{2,3,50})
            foreach (float angle in new[]{0f,0.7f,2.4f,4.2f})
            foreach (int blocked in Enumerable.Range(0,n))
            {
                float cx=8000*MathF.Cos(angle), cy=8000*MathF.Sin(angle);
                var boxes=new List<BossFleeRules.Box>();
                for(int i=0;i<n;i++) boxes.Add(new BossFleeRules.Box(cx-40+(i-n/2)*140,cy-40+(i%3)*90,80+i%4*20,80));
                var rule=BossFleeRules.ExitRuleFor(BossRushRoster.Golem);
                var want=BossFleeRules.PullBack(cx,cy,0,0,in rule);
                var obstacle=boxes[blocked].Moved(want.X-cx,want.Y-cy);
                bool Free(BossFleeRules.Box v) => !(v.X < obstacle.X+obstacle.W && v.X+v.W > obstacle.X && v.Y < obstacle.Y+obstacle.H && v.Y+v.H > obstacle.Y);
                bool moved=BossFleeRules.TryRelocateFamily(boxes,cx,cy,0,0,in rule,Free,out float dx,out float dy);
                Check("INDEPENDENT geometry "+cases++,!moved || boxes.All(v=>Free(v.Moved(dx,dy))));
            }
            Check("INDEPENDENT: fully solid world refuses whole family", !BossFleeRules.TryRelocateFamily(new[]{new BossFleeRules.Box(8000,0,80,80),new BossFleeRules.Box(7800,0,160,160)},8040,40,0,0,BossFleeRules.ExitRuleFor(BossRushRoster.Golem),v=>false,out _,out _));
        }
        {
            var st = BossRushRoster.Find("skeletron"); var m = new FamilyLifeMemory(); m.StageBegin(0);
            var h = new FightNpc(BossRushRoster.SkeletronHead,4400,4400); var a = new FightNpc(BossRushRoster.SkeletronHand,600,1000);
            Observe(m,st,1,0,true,new[]{h,a}); m.StageBegin(1);
            Respawn(m,st,400,1,a.Type,1,1000);
            a.Life=400; Observe(m,st,501,1,true,new[]{h,a}); Observe(m,st,502,1,true,new[]{h,a});
            h.Vanish(); a.Vanish(); Observe(m,st,503,1,true,new[]{h,a}); m.StageBegin(2);
            var back=Respawn(m,st,900,2,a.Type,1,1000);
            Check("INDEPENDENT: second flight within grace preserves survivor damage",back[0]==400,"actual="+back[0]);
        }
        {
            var st = BossRushRoster.Find("skeletron"); var m = new FamilyLifeMemory(); m.StageBegin(0);
            var h = new FightNpc(BossRushRoster.SkeletronHead,4400,4400);
            var a = new FightNpc(BossRushRoster.SkeletronHand,600,1000);
            var b = new FightNpc(a.Type,600,1000);
            Observe(m,st,1,0,true,new[]{h,a,b}); m.StageBegin(1);
            Respawn(m,st,400,1,h.Type,1,4400); Respawn(m,st,400,1,a.Type,1,1000);
            a.Life=400; Observe(m,st,501,1,true,new[]{h,a});
            Check("R5: the not-yet-arrived second hand remains pending during grace",m.AliveCount(a.Type)==2);
            a.Destroy(); Observe(m,st,502,1,true,new[]{h,a});
            Check("R5: death of an arrived hand removes only that hand, not the pending arrival",m.AliveCount(a.Type)==1);
            var next=Respawn(m,st,503,1,a.Type,1,1000);
            Check("R5: pending arrival uses the immutable flight snapshot despite damage and death of its sibling",next[0]==600);
        }
        {
            var st=BossRushRoster.Find("eater-of-worlds");
            // Use the actual worm stage selected by the earlier suite if its key differs.
            var m=new FamilyLifeMemory(); m.StageBegin(0);
            var a=new FightNpc(BossRushRoster.EaterofWorldsBody,600,1000);
            var b=new FightNpc(a.Type,700,1000);
            m.Observing(1,0,true); m.BeginObservation();
            m.Add(a.Type,true,false,true,false,600,1000,new NpcKey(0,1));
            m.Add(b.Type,true,false,true,false,700,1000,new NpcKey(1,1)); m.EndObservation();
            m.BeginObservation();
            m.Add(a.Type,true,false,false,false,0,1000,new NpcKey(0,1));
            m.Add(b.Type,true,false,true,false,400,1000,new NpcKey(1,1)); m.EndObservation(); m.StageBegin(1);
            var v=m.Arrive(a.Type,1000,true);
            Check("R5: same-type partial core flight preserves vanished life and observes active sibling damage",v.Life==500 && v.Alive==2);
        }
		Console.WriteLine("== 17. hotfix-bossrush item 1: a boss stays in the fight through the player's KO (KoTargetRule, King Slime's corner teleport, the exits, Skeletron's and Prime's sticky leave) ==");

		{

			Check("KoTargetRule: the registry hides a KO'd P1 from AIs (on, P1 not eligible) but never from the AI of a boss the run owns; off or P1 alive: never hidden",

				KoTargetRule.HidesLocal(true, false, false) && !KoTargetRule.HidesLocal(true, false, true) && !KoTargetRule.HidesLocal(false, false, false) && !KoTargetRule.HidesLocal(true, true, false));

			Check("KoTargetRule: an owned boss keeps P1 as its target through the KO; nobody keeps an eliminated P1 (out of the run's cohort); a P1 alive is a target for all",

				KoTargetRule.LocalIsTarget(true, false, true) && !KoTargetRule.LocalIsTarget(true, false, false) && !KoTargetRule.LocalIsTarget(false, false, true) && KoTargetRule.LocalIsTarget(true, true, false));

			var ks = BossFleeRules.ExitRuleFor(BossRushRoster.KingSlime); var sk = BossFleeRules.ExitRuleFor(BossRushRoster.SkeletronHead); var pr = BossFleeRules.ExitRuleFor(BossRushRoster.SkeletronPrime);

			Check("exits read from the decompile: King Slime Euclidean 3000 (:22112), Skeletron 2000 per axis (:20545), Prime 6000 per axis (:26554); the old 4000 net landed King Slime at 3400, past its own 3000",

				ks.Metric == BossFleeRules.DistanceMetric.Euclidean && ks.ExitPx == 3000 && ks.LandPx == 2400 && ks.LandPx < 3000 && ks.Source.Contains("22112")

				&& sk.Metric == BossFleeRules.DistanceMetric.Chebyshev && sk.ExitPx == 2000 && sk.LandPx == 1400 && pr.Metric == BossFleeRules.DistanceMetric.Chebyshev && pr.ExitPx == 6000

				&& new BossFleeRules.ExitRule(BossFleeRules.DistanceMetric.Euclidean, BossFleeRules.DefaultExitPx, "net").LandPx == 3400);

			Check("Chebyshev is the larger axis (|dx| 300, |dy| 1900 -> 1900)", BossFleeRules.Distance(BossFleeRules.DistanceMetric.Chebyshev, 0, 0, 300, -1900) == 1900);

			int under = 0;

			foreach (var rule in new[] { ks, sk, pr })

				foreach (float angle in new[] { 0f, 0.7f, 1.57f, 2.4f, 3.14f, 4.2f, 5.5f })

				{

					var point = BossFleeRules.PullBack(52160 + 9000 * MathF.Cos(angle), 4672 + 9000 * MathF.Sin(angle), 52160, 4672, in rule);

					if (BossFleeRules.Distance(rule.Metric, 52160, 4672, point.X, point.Y) < rule.TriggerPx) under++;

				}

			Check("the three new exits: 21 directions land below their triggers in their own metric", under == 21, $"{under}/21");

			Check("King Slime's leave teleport is the one aimed at the world's bottom-right corner (ai[1] = 5, localAI = maxTiles x 16); its normal teleport near the player and every other state are left alone",

				BossFleeRules.IsLeaveTeleport(5f, 102400f, 28800f, 102400f, 28800f) && !BossFleeRules.IsLeaveTeleport(5f, 52300f, 4672f, 102400f, 28800f) && !BossFleeRules.IsLeaveTeleport(6f, 102400f, 28800f, 102400f, 28800f) && !BossFleeRules.IsLeaveTeleport(0f, 102400f, 28800f, 102400f, 28800f));

			Check("Skeletron's / Prime's ai[1] = 3 is cleared only with a valid target inside the limit minus the margin (Skeletron 1800, Prime 5800 per axis); other AIs, other states, a dead target: never",

				BossFleeRules.ClearsStickyLeave(11, 3f, true, 1500f) && !BossFleeRules.ClearsStickyLeave(11, 3f, true, 1900f) && !BossFleeRules.ClearsStickyLeave(11, 3f, false, 100f)

				&& !BossFleeRules.ClearsStickyLeave(11, 0f, true, 100f) && !BossFleeRules.ClearsStickyLeave(11, 2f, true, 100f) && BossFleeRules.ClearsStickyLeave(32, 3f, true, 5000f)

				&& !BossFleeRules.ClearsStickyLeave(32, 3f, true, 5900f) && !BossFleeRules.ClearsStickyLeave(4, 3f, true, 10f) && !BossFleeRules.ClearsStickyLeave(11, 3f, true, float.NaN));

			Check("the table's King Slime row names its corner teleport and the guards, with the decompile's lines", BossFleeRules.Table.First(r => r.Boss.Contains("King Slime")) is var kr && kr.VanillaFlight.Contains("corner") && kr.Guard.Contains("3000") && kr.Evidence.Contains("22112"));



			// The trace: King Slime's AI branch (aiStyle 15, decompiled :22112-22137 and :22231-22258) with the run's guards, tick by tick for 10 s

			// after a KO of P1 that the registry hides for 60 ticks (the KO until the engine's respawn, the user's client.log 20:23:53 -> 20:23:54).

			const float WorldRight = 6400 * 16f, WorldBottom = 1800 * 16f, Px = 52160f, Py = 4672f;   // the user's medium world; P1 at the anchor (3260, 292)

			List<float> KingSlime(bool ownedAiSeesP1, BossFleeRules.ExitRule rule, bool redirect, out int corner)

			{

				float kx = Px + 400f, ky = Py, ai0 = 0f, ai1 = 0f, destX = 0f, destY = 0f;

				var dist = new List<float>(); corner = 0;

				for (int t = 0; t < 600; t++)

				{

					bool dead = KoTargetRule.HidesLocal(true, t >= 60, ownedAiSeesP1);

					if (BossFleeRules.NeedsPullBack(kx, ky, Px, Py, in rule)) { var (nx, ny) = BossFleeRules.PullBack(kx, ky, Px, Py, in rule); kx = nx; ky = ny; }   // PreAI: the leash (free space)

					float d = BossFleeRules.Distance(BossFleeRules.DistanceMetric.Euclidean, Px, Py, kx, ky);

					if ((dead || d > BossFleeRules.KingSlimeExitPx) && ai1 != 5f) { ai1 = 5f; ai0 = 0f; destX = WorldRight; destY = WorldBottom; }   // :22114-22136

					if (ai1 == 5f) { if (++ai0 >= 60f) { kx = destX; ky = destY; ai1 = 6f; ai0 = 0f; if (destX >= WorldRight - 1f) corner++; } }   // :22231-22258

					else if (ai1 == 6f && ++ai0 >= 30f) { ai1 = 0f; ai0 = 0f; }

					if (redirect && BossFleeRules.IsLeaveTeleport(ai1, destX, destY, WorldRight, WorldBottom)) { destX = Px; destY = Py; }   // PostAI: to the arena

					dist.Add(BossFleeRules.Distance(BossFleeRules.DistanceMetric.Euclidean, Px, Py, kx, ky));

				}

				return dist;

			}

			var v2Net = new BossFleeRules.ExitRule(BossFleeRules.DistanceMetric.Euclidean, BossFleeRules.DefaultExitPx, "the v2 net");

			var before = KingSlime(false, v2Net, false, out int cornerBefore);

			Check("CONTROL (the installed build): the KO arms the corner teleport, the 4000 net lands King Slime at 3400 px (past its 3000), it arms again: it lives at the corner (55,7xx px, as the user's log) and never comes back",

				cornerBefore >= 8 && before.Skip(61).All(d => d > 3000f) && before.Max() > 55000f && before.Max() < 56500f, $"corner visits {cornerBefore}, max {before.Max():F0} px, closest after the KO {before.Skip(61).Min():F0} px");

			var fixedRun = KingSlime(true, ks, true, out int cornerFixed);

			Check("the fix: the owned AI still sees P1 through the KO: King Slime never arms its leave teleport, never leaves its 400 px", cornerFixed == 0 && fixedRun.All(d => d <= 400.5f), $"max {fixedRun.Max():F0} px");

			var exitOnly = KingSlime(false, ks, false, out int cornerExitOnly);

			Check("each guard alone also breaks the loop: with only the 3000 px exit, one trip to the corner, pulled back to 2400 px, never armed again", cornerExitOnly == 1 && exitOnly.Skip(62).All(d => d <= 2400.5f), $"corner visits {cornerExitOnly}, last {exitOnly[^1]:F0} px");

			var redirectOnly = KingSlime(false, v2Net, true, out int cornerRedirect);

			Check("... and with only the redirect, the leave teleport lands on the arena (never the corner)", cornerRedirect == 0 && redirectOnly.All(d => d <= 400.5f), $"max {redirectOnly.Max():F0} px");



			// Skeletron (aiStyle 11): ai[1] = 3 when its target is dead or past 2000 px on an axis, never reset by vanilla; in ai[1] = 3 it sinks.

			bool Skeletron(bool ownedAiSeesP1, BossFleeRules.ExitRule rule, bool clears)

			{

				float sx = Px + 300f, sy = Py - 300f, vy = 0f, ai1 = 0f;

				for (int t = 0; t < 900; t++)

				{

					bool dead = KoTargetRule.HidesLocal(true, t >= 60, ownedAiSeesP1);

					if (BossFleeRules.NeedsPullBack(sx, sy, Px, Py, in rule)) { var (nx, ny) = BossFleeRules.PullBack(sx, sy, Px, Py, in rule); sx = nx; sy = ny; vy = 0f; }

					float axis = BossFleeRules.Distance(BossFleeRules.DistanceMetric.Chebyshev, Px, Py, sx, sy);

					if (clears && BossFleeRules.ClearsStickyLeave(11, ai1, !dead, axis)) ai1 = 0f;   // PreAI

					if (dead || axis > BossFleeRules.SkeletronExitAxisPx) ai1 = 3f;                  // :20545-20550

					if (ai1 == 3f) { vy += 0.1f; sy += vy; } else { vy = 0f; sy += Math.Sign(Py - 300f - sy) * Math.Min(4f, Math.Abs(Py - 300f - sy)); }   // :20822-20830, else it hovers over P1

				}

				return ai1 != 3f && BossFleeRules.Distance(BossFleeRules.DistanceMetric.Chebyshev, Px, Py, sx, sy) < BossFleeRules.SkeletronExitAxisPx;

			}

			Check("CONTROL: Skeletron after a hidden KO (the installed build) ends in ai[1] = 3 for good, sinking, the 4000 net or not", !Skeletron(false, v2Net, false));

			Check("the fix: Skeletron fights on (the owned AI sees P1; and alone, clearing ai[1] = 3 with its own 2000 px exit brings it back)", Skeletron(true, sk, true) && Skeletron(false, sk, true));

		}



		Console.WriteLine("== 18. hotfix-bossrush items 3 and 4: Boss Rush's songs (SongPicks, FightMusicRules.PickBossRushSong) ==");

		{

			var sp = new SongPicks();

			Check("default: Final Destination only, Random off (BossRushRules too), the catalog's sp_end.hps", !sp.Random && sp.Files.Count == 1 && sp.Files[0] == SmashFightSongs.FinalDestination && SmashFightSongs.FinalDestination == "sp_end.hps"

				&& SmashFightSongs.TitleOf("sp_end.hps") == "Final Destination" && sp.ToString() == "Final Destination" && BossRushRules.Defaults().Songs.FilesField == "sp_end.hps" && !BossRushRules.Defaults().Songs.Random);

			var disc = SmashFightSongs.All.Select(x => x.File).ToList();

			var pool = disc.Take(SmashFightSongs.RandomPool).ToList();

			List<string> Run(SongPicks picks, List<string> p, List<string> d, int n, int seed)

			{

				var rng = new Random(seed); string last = null; var got = new List<string>();

				for (int i = 0; i < n; i++) { string f = FightMusicRules.PickBossRushSong(picks, p, d, last, rng.Next); got.Add(f); last = f ?? last; }

				return got;

			}

			Check("the default plays Final Destination for every boss (one song: it may repeat)", Run(sp, pool, disc, 200, 1).All(f => f == "sp_end.hps"));

			var three = new SongPicks(); three.Toggle("sp_zako.hps"); three.Toggle("izumi.hps");

			var tr = Run(three, pool, disc, 3000, 2);

			Check("three chosen (Final Destination, Battlefield, Fountain of Dreams): only those, each one plays, never twice in a row", tr.All(f => three.Contains(f)) && tr.Distinct().Count() == 3 && tr.Zip(tr.Skip(1), (a, b) => a != b).All(ok => ok),

				string.Join(",", tr.GroupBy(f => f).Select(g => g.Key + " " + g.Count())));

			var rnd = new SongPicks { Random = true };

			var rr = Run(rnd, pool, disc, 3000, 3);

			Check("Random: the Random pool's songs of the disc only (never a 1P song like Metal Battle), a new one each boss, never twice in a row, nearly all of them",

				rr.All(f => pool.Contains(f)) && !rr.Contains("sp_metal.hps") && rr.Zip(rr.Skip(1), (a, b) => a != b).All(ok => ok) && rr.Distinct().Count() >= 35, $"{rr.Distinct().Count()} distinct of {pool.Count}");

			var withMissing = new SongPicks(); withMissing.SetFiles("sp_end.hps,nothere.hps");

			var lackFd = disc.Where(f => f != "sp_end.hps").ToList();

			Check("a chosen song the disc lacks never plays; nothing chosen on the disc: null (Terraria's music, as for a missing song); Random with no song on the disc: null",

				Run(withMissing, pool, disc, 50, 4).All(f => f == "sp_end.hps") && FightMusicRules.PickBossRushSong(new SongPicks(), pool, lackFd, null, _ => 0) == null

				&& FightMusicRules.PickBossRushSong(rnd, new List<string>(), new List<string>(), null, _ => 0) == null && FightMusicRules.PickBossRushSong(null, pool, disc, null, _ => 0) == null);

			var one = new SongPicks();

			bool refused = !one.Toggle("sp_end.hps") && one.Files.Count == 1;

			Check("at least one song stays chosen: the last one cannot be turned off; another can be added, then the first removed", refused && one.Toggle("izumi.hps") && one.Toggle("SP_END.hps") && one.Files.SequenceEqual(new[] { "izumi.hps" }));

			var parsed = new SongPicks(); parsed.SetFiles(" izumi.hps, IZUMI.hps,,sp_zako.hps ");

			var empty = new SongPicks(); empty.SetFiles(""); var nul = new SongPicks(); nul.SetFiles(null);

			Check("the saved string: trimmed, repeats dropped (any case), empty or missing = Final Destination; FilesField round-trips", parsed.Files.SequenceEqual(new[] { "izumi.hps", "sp_zako.hps" }) && parsed.FilesField == "izumi.hps,sp_zako.hps"

				&& empty.FilesField == "sp_end.hps" && nul.FilesField == "sp_end.hps");

			var rs = BossRushRules.FromSaved(3, -1, true, true, 0).WithSavedSongs(true, true, "izumi.hps,sp_zako.hps");

			var old = BossRushRules.FromSaved(3, -1, true, true, 0).WithSavedSongs(false, true, "izumi.hps");

			Check("a save with songs gives them back (Random on, two songs); a save without them (every save before this hotfix) gets the default", rs.Songs.Random && rs.Songs.FilesField == "izumi.hps,sp_zako.hps" && !old.Songs.Random && old.Songs.FilesField == "sp_end.hps");

			var c2 = rs.Clone(); c2.Songs.Toggle("sp_end.hps"); c2.Songs.Random = false;

			var plan = BossRushPlan.FromSelection(new[] { true }, true, rs);

			rs.Songs.Toggle("target.hps");

			Check("Clone and the plan carry their own copy of the songs (the menu's later edits do not leak into a started run)", rs.Songs.Random && !rs.Songs.Contains("sp_end.hps") && c2.Songs.Contains("sp_end.hps") && plan.Songs.Random && plan.Songs.FilesField == "izumi.hps,sp_zako.hps" && plan.ToString().Contains("Random"));

		}



		Console.WriteLine("== 19. hotfix-bossrush item 4: the Boss Rush Rules page and its songs page (Custom Rules' picker, several songs) ==");

		{

			var disc = new List<FightSong> { FightSong.SmashRandom }; disc.AddRange(SmashFightSongs.All);

			var m = new BossRushMenu(roster, null, BossRushRules.Defaults(), null, null, null, null, disc);

			Check("the main page: All, Clear, Boss Rush Rules, Start; the new words in Melee's letters where the bank has them", m.RowCount == 4 && m.BarLabel(2) == "Boss Rush Rules" && m.Title == "Boss Rush"

				&& BossRushMenu.ComposedWords.Any(w => w.Key == "bossrush/word/rules" && w.Word == "Boss Rush Rules") && BossRushMenu.ComposedWords.Any(w => w.Key == "bossrush/word/songs" && w.Word == "Songs"));

			m.Step(new BossMenuInput { Left = true });

			while (m.Cursor != (int)BossRushMenu.Bar.Rules) m.Step(new BossMenuInput { Down = true });

			Check("its description says what is inside", m.Description.Contains("lives") && m.Description.Contains("songs"));

			m.Step(new BossMenuInput { Confirm = true });

			Check("the rules page keeps every setting with its value: Mode Stock, Music Terraria, Songs Final Destination, Lives 3, Regain All, Terraria On",

				m.CurrentPage == BossRushMenu.Page.Rules && m.RowCount == 6 && Enumerable.Range(0, 6).Select(m.RuleLabel).SequenceEqual(new[] { "Mode: Stock", "Music: Terraria", "Songs: Final Destination", "Lives: 3", "Regain: All", "Terraria: On" }),

				string.Join(" | ", Enumerable.Range(0, 6).Select(m.RuleLabel)));

			m.Step(new BossMenuInput { Down = true });

			m.Step(new BossMenuInput { Right = true });

			Check("Music: left / right flips who wins (Smash now): the toggle the user wants to keep", m.Rules.SmashMusicWins && m.RuleLabel((int)BossRushMenu.Rule.Music) == "Music: Smash");

			m.Step(new BossMenuInput { Down = true });

			Check("on Songs the description says how it plays: a song plays until it ends, then another follows (br-music-font), not a new one per boss", m.Description.Contains("ends") && !m.Description.Contains("each boss"));

			m.Step(new BossMenuInput { Confirm = true });

			int groups = SmashFightSongs.All.Select(x => x.Group).Distinct().Count();

			Check("A on Songs opens the songs page: Random first, then the series / sources of the disc's songs (Custom Rules' own picker), Final Destination's series marked (1)",

				m.CurrentPage == BossRushMenu.Page.Songs && m.Cursor == 0 && m.RowCount == 1 + groups && m.RowParts(0).Word == "Random: Off" && m.Title.StartsWith("Boss Rush Songs  1/")

				&& Enumerable.Range(0, m.RowCount).Any(i => m.RowParts(i).Word == "Super Smash Bros. Melee (1)") && m.Sounds.Contains(1), string.Join(" | ", Enumerable.Range(0, m.RowCount).Select(i => m.RowParts(i).Word)));

			m.Step(new BossMenuInput { Confirm = true });

			Check("A on Random: on (marked), the rules say Random", m.RowParts(0).Word == "* Random: On" && m.Rules.Songs.Random && m.SongsValue == "Random");

			m.Step(new BossMenuInput { Confirm = true });

			Check("A again: off, back to Final Destination", !m.Rules.Songs.Random && m.SongsValue == "Final Destination");

			int melee = Enumerable.Range(0, m.RowCount).First(i => m.RowParts(i).Word.StartsWith("Super Smash Bros. Melee"));

			for (int i = 0; i < melee; i++) m.Step(new BossMenuInput { Down = true });

			Check("the list scrolls in a window of eight rows: the Melee series is on screen and under the pointer where it is drawn",

				m.Cursor == melee && m.FirstRow <= melee && melee < m.FirstRow + BossRushMenu.MaxRows && m.RowAt(BossRushMenu.BarBox(melee - m.FirstRow).Left + 1f, BossRushMenu.BarBox(melee - m.FirstRow).Top - 1f) == melee

				&& (melee < BossRushMenu.MaxRows || m.FirstRow > 0), $"row {melee}, first {m.FirstRow}");

			m.Step(new BossMenuInput { Confirm = true });

			Check("A on a series opens its songs, by name, the chosen one marked: Battlefield, * Final Destination, ...", m.SongMenu.InGroup && m.Cursor == 0 && m.RowParts(0).Word == "Battlefield" && m.RowParts(1).Word == "* Final Destination" && m.Title.StartsWith("Super Smash Bros. Melee"),

				string.Join(" | ", Enumerable.Range(0, m.RowCount).Select(i => m.RowParts(i).Word)));

			m.Step(new BossMenuInput { Confirm = true });

			Check("A on Battlefield: on too (several songs), the list stays open", m.Rules.Songs.Files.SequenceEqual(new[] { "sp_end.hps", "sp_zako.hps" }) && m.SongMenu.InGroup && m.RowParts(0).Word == "* Battlefield" && m.SongsValue == "2 songs");

			m.Step(new BossMenuInput { Down = true }); m.Step(new BossMenuInput { Confirm = true });

			Check("A on Final Destination: off; Battlefield alone", m.Rules.Songs.Files.SequenceEqual(new[] { "sp_zako.hps" }) && m.SongsValue == "Battlefield");

			m.Step(new BossMenuInput { Up = true }); m.Step(new BossMenuInput { Confirm = true });

			Check("the last song cannot be turned off: the error sound, Battlefield stays", m.Rules.Songs.Files.SequenceEqual(new[] { "sp_zako.hps" }) && m.Sounds.Contains(3));

			m.Step(new BossMenuInput { Cancel = true });

			Check("B: back to the series, on the Melee one (its count follows)", !m.SongMenu.InGroup && m.CurrentPage == BossRushMenu.Page.Songs && m.Cursor == melee && m.RowParts(melee).Word == "Super Smash Bros. Melee (1)" && !m.WentBack);

			m.Step(new BossMenuInput { Cancel = true });

			Check("B: back to the rules, on Songs, which now reads Battlefield", m.CurrentPage == BossRushMenu.Page.Rules && m.Cursor == (int)BossRushMenu.Rule.Songs && m.RuleLabel((int)BossRushMenu.Rule.Songs) == "Songs: Battlefield" && !m.WentBack);

			var lives = BossRushMenu.BarBox((int)BossRushMenu.Rule.Lives);

			m.Step(new BossMenuInput { PointerMoved = true, Click = true, PointerX = (lives.Left + lives.Right) * 0.5f, PointerY = (lives.Top + lives.Bottom) * 0.5f });

			Check("the mouse: a click on the Lives row picks it (+1)", m.Cursor == (int)BossRushMenu.Rule.Lives && m.Rules.Stock == 4);

			m.Step(new BossMenuInput { Cancel = true });

			Check("B: back to the main page on Boss Rush Rules; B again leaves the screen", m.CurrentPage == BossRushMenu.Page.Main && m.Cursor == (int)BossRushMenu.Bar.Rules && !m.WentBack && m.Back() && m.WentBack);

			var p = m.Plan();

			Check("the plan carries the songs chosen (Battlefield), Music Smash and the lives", p.Songs.FilesField == "sp_zako.hps" && !p.Songs.Random && p.SmashMusicWins && p.Stock == 4);

			var noFd = new List<FightSong> { FightSong.SmashRandom }; noFd.AddRange(SmashFightSongs.All.Where(x => x.File != "sp_end.hps"));

			var mm = new BossRushMenu(roster, null, BossRushRules.Defaults(), null, null, null, null, noFd);

			var two = BossRushRules.Defaults(); two.Songs.Toggle("izumi.hps");

			var mm2 = new BossRushMenu(roster, null, two, null, null, null, null, noFd);

			Check("a chosen song the disc lacks is shown missing (as Custom Rules does) and is not listed to pick", mm.SongsValue == "Final Destination (missing)" && mm2.SongsValue == "2 songs (1 missing)"

				&& mm.SongMenu.Smash.All(x => x.File != "sp_end.hps") && new BossRushMenu(roster).SongsValue == "Final Destination");

			// through the mode menu, as the game drives it (pad B = Cancel, Escape = BackOut)

			var s = new ModeMenuSession(new MeleeRules(), 0, null, new BossRushMenu(roster, null, BossRushRules.Defaults(), null, null, null, null, disc));

			Press(s, down: true); Press(s, down: true); Press(s, confirm: true); Press(s, down: true); Press(s, confirm: true);

			Press(s, left: true); Press(s, down: true); Press(s, down: true); Press(s, confirm: true);

			Check("the mode menu shows the page's title (Boss Rush Rules)", s.Screen == MenuScreen.BossRush && s.Title == "Boss Rush Rules" && s.Description.Length > 0);

			Press(s, cancel: true);

			Check("pad B on the rules page: back to Boss Rush's main page, still on the Boss Rush screen", s.Screen == MenuScreen.BossRush && s.BossRush.CurrentPage == BossRushMenu.Page.Main && s.Title == "Boss Rush");

			Press(s, confirm: true); s.BackOut();

			Check("Escape (BackOut) on the rules page: one page back, not out of Boss Rush", s.Screen == MenuScreen.BossRush && s.BossRush.CurrentPage == BossRushMenu.Page.Main);

			s.BackOut();

			Check("Escape on the main page: Special Melee, as before", s.Screen == MenuScreen.Special);

		}



		Console.WriteLine("== 20. hotfix-bossrush item 5: Final Destination leaves the world exactly as it was, on every exit (FinalDestinationBuild, FdLife, ArenaSweep) ==");

		{

			// A sky with the residue a real world has in "empty" cells (none of them blocks Final Destination: no tile, wall or liquid)

			Grid Messy()

			{

				var g = SkyWorld(); int ax = 600, ay = 200;

				g.Cells[ax - 3, ay].TileType = 7; g.Cells[ax - 3, ay].TileFrameX = 54; g.Cells[ax - 3, ay].TileFrameY = 18;   // a mined block's residue

				g.Cells[ax + 5, ay + 1].RedWire = true; g.Cells[ax + 6, ay + 1].RedWire = true;                              // a wire through the deck

				g.Cells[ax, ay + 2].HasActuator = true; g.Cells[ax + 1, ay + 2].IsActuated = true;                         // an actuator, an actuated flag

				g.Cells[ax - 8, ay + 3].TileColor = 5; g.Cells[ax - 9, ay + 3].IsTileInvisible = true;                      // paint and a coating on empty cells

				g.Cells[ax + 2, ay].Slope = Terraria.ID.SlopeType.SlopeDownLeft; g.Cells[ax - 2, ay].IsHalfBlock = true;     // a slope and a half block left behind

				g.Cells[ax, ay - 1].TileColor = 3; g.Cells[ax + 20, ay + 1].IsTileFullbright = true;                        // the ring: painted / coated empty cells

				g.Cells[ax - 1, ay - 1].IsHalfBlock = true;

				return g;

			}

			var shape = TestShapes.FinalDestination();

			int Ax = 600, Ay = 200;

			bool Fits(Grid g) => FinalDestinationPlacement.Check(g, Ax, Ay, true, shape).Ok;

			var probe = Messy();

			var footprint = FinalDestinationPlacement.FdRecord.For(shape, Ax, Ay, 0).Tiles().ToHashSet();

			Check("the messy sky is a legal place for Final Destination (residue, wires, paint are not tiles, walls or liquids) and its marks sit in the footprint and in its ring",

				Fits(probe) && footprint.Contains((Ax - 3, Ay)) && footprint.Contains((Ax + 5, Ay + 1)) && !footprint.Contains((Ax, Ay - 1)) && FinalDestinationBuild.Ring(footprint).Contains((Ax, Ay - 1)));

			// negative control: the v2 code (SquareTileFrame on placement, ClearTile + SquareTileFrame on removal)

			var v2 = Messy(); var v2Before = v2.Clone();

			v2.OldPlaceFd(footprint); v2.OldRemoveFd(footprint);

			int v2Diff = 0; for (int x = 0; x < v2.Width; x++) for (int y = 0; y < v2.Height; y++) if (!v2.Cells[x, y].Equals(v2Before.Cells[x, y])) v2Diff++;

			Check("CONTROL (the installed build's removal): the world is NOT the same (the residue changed, the paint, coatings, slope and half block of footprint and ring cells cleared)", v2Diff > 0 && !v2.SameAs(v2Before), $"{v2Diff} cells differ");



			// 1. the match ends (anchor removed, results, the pause menu's leave, a Terraria death that ends it, a Boss Rush end): FdLife.Remove

			var g1 = Messy(); var before1 = g1.Clone(); var life = new FdLife();

			Check("FD builds over the footprint and keeps the non-default cells", life.Place(g1, shape, Ax, Ay, 1, out int placed) && placed == shape.FootprintCount && FinalDestinationBuild.SavedCount(life.Current) >= 8 && footprint.All(t => g1.IsOurs(t.X, t.Y)),

				$"{placed} placed, {FinalDestinationBuild.SavedCount(life.Current)} kept");

			Check("a second FD while one stands is refused", !life.Place(g1, shape, Ax, Ay, 2, out _));

			g1.Solid(Ax + 30, Ay - 1, Dirt);   // mid-match the player builds a block in the blast box, next to nothing of FD

			var expected1 = before1.Clone(); expected1.Solid(Ax + 30, Ay - 1, Dirt);

			int back1 = life.Remove(g1);

			Check("1. the match's end: every cell written back exactly (byte-identical to before; the player's own block kept)", back1 == shape.FootprintCount && g1.SameAs(expected1) && life.Current == null && life.Remove(g1) == 0);



			// 1b. the player builds against FD: the removal frames that block again (never an empty cell)

			var g1b = Messy(); var life1b = new FdLife(); life1b.Place(g1b, shape, Ax, Ay, 1, out _);

			var edge = footprint.Where(t => !footprint.Contains((t.X, t.Y - 1))).OrderBy(t => t.X).First();   // a deck cell with nothing of FD above it

			g1b.Solid(edge.X, edge.Y - 1, Dirt); g1b.Cells[edge.X, edge.Y - 1].TileFrameX = 999;

			life1b.Remove(g1b);

			Check("1b. a block the player put against FD is framed again (its frame follows its new neighbours), the empty ring cells are not touched", g1b.Cells[edge.X, edge.Y - 1].TileFrameX != 999 && g1b.Cells[Ax, Ay - 1].TileColor == 3 && g1b.Cells[Ax - 1, Ay - 1].IsHalfBlock);



			// 2. Save and Exit: tModLoader calls PreSaveAndQuit, then saves the world (and the map), then OnWorldUnload

			var g2 = Messy(); var before2 = g2.Clone(); var life2 = new FdLife(); life2.Place(g2, shape, Ax, Ay, 1, out _);

			life2.PreSaveAndQuit(g2);

			var saved2 = g2.Clone(); var fields2 = life2.SaveFields();

			life2.OnWorldUnload(g2);

			Check("2. Save and Exit: FD is gone BEFORE the save: the saved world is byte-identical to before and carries no journal; the unload changes nothing", saved2.SameAs(before2) && fields2 == null && g2.SameAs(before2));

			var v2Save = Messy(); var v2SaveBefore = v2Save.Clone(); v2Save.OldPlaceFd(footprint); var v2File = v2Save.Clone(); v2Save.OldRemoveFd(footprint);

			Check("CONTROL: the installed build saved first and removed in OnWorldUnload: its saved world still held Final Destination", footprint.All(t => v2File.IsOurs(t.X, t.Y)) && !v2File.SameAs(v2SaveBefore));



			// 3. a crash / a closed window after an autosave mid-match: the next load applies the journal (WorldJournal order: OnWorldLoad, LoadWorldData, PostWorldLoad)

			var g3 = Messy(); var before3 = g3.Clone(); var life3 = new FdLife(); life3.Place(g3, shape, Ax, Ay, 1, out _);

			var autosaveFields = life3.SaveFields(); var autosaveWorld = g3.Clone();   // the autosave: FD in the tiles, the record in the mod data

			var tag = autosaveFields.ToDictionary(kv => kv.Key, kv => kv.Value is int[] a ? (object)(int[])a.Clone() : kv.Value);   // TagCompound keeps the values

			var next = new FdLife(); next.OnWorldLoad(); next.LoadFields(tag);

			Check("3. the journal round-trips with the kept cells (version 2)", (int)tag["version"] == 2 && ((int[])tag["saved"]).Length == FinalDestinationBuild.SavedCount(life3.Current) * FinalDestinationPlacement.FdRecord.PackedInts && next.Current == null);

			int back3 = next.PostWorldLoad(autosaveWorld);

			Check("3. a crash after an autosave: the next load writes every cell back: byte-identical to before", back3 == shape.FootprintCount && autosaveWorld.SameAs(before3) && next.Current == null);



			// 4. a version 1 record (the builds before this hotfix: no kept cells) on a clean sky: the default comes back, which is what was there

			var g4 = SkyWorld(); var before4 = g4.Clone(); var life4 = new FdLife(); life4.Place(g4, shape, Ax, Ay, 1, out _);

			var f4 = life4.SaveFields(); f4["version"] = 1; f4.Remove("saved");

			var load4 = new FdLife(); load4.OnWorldLoad(); load4.LoadFields(f4);

			Check("4. an older (version 1) journal on a clean sky still removes FD exactly", load4.PostWorldLoad(g4) == shape.FootprintCount && g4.SameAs(before4));



			// 5. FD tiles an older build left WITHOUT a record (the user's "Witty Dream", anchor (3351, 314)): the sweep at load

			var g5 = SkyWorld(); var before5 = g5.Clone(); g5.OldPlaceFd(footprint); g5.Cells[Ax + 1, Ay].RedWire = true;   // a wire the player ran through it later

			var load5 = new FdLife(); load5.OnWorldLoad(); load5.LoadFields(null);

			int fromJournal = load5.PostWorldLoad(g5);

			var swept = ArenaSweep.Sweep(g5.Width, g5.Height, g5.IsOurs, g5.Read, (x, y, st) => g5.Write(x, y, in st));

			var expected5 = before5.Clone(); expected5.Cells[Ax + 1, Ay].RedWire = true;

			Check("5. no journal, FD tiles in the world: the sweep clears every one of them (their tile part only: the player's wire stays); a clean sky comes back byte-identical", fromJournal == 0 && swept.Count == shape.FootprintCount && g5.SameAs(expected5),

				$"{swept.Count} swept");

			var orphanState = new ArenaFloor.CellState { HasTile = true, TileType = Fd, TileFrameX = 18, TileFrameNumber = 2, IsActuated = true, IsHalfBlock = true, Slope = 3, TileColor = 4, IsTileInvisible = true, IsTileFullbright = true, WallType = 9, LiquidAmount = 40, RedWire = true, HasActuator = true, WallColor = 2 };

			var cleared = ArenaSweep.Cleared(in orphanState);

			Check("the sweep's rule: tile, type, frames, actuation, half block, slope, the block's paint and coatings back to default; wall, liquid, wire, actuator and wall paint kept",

				!cleared.HasTile && cleared.TileType == 0 && cleared.TileFrameX == 0 && cleared.TileFrameNumber == 0 && !cleared.IsActuated && !cleared.IsHalfBlock && cleared.Slope == 0 && cleared.TileColor == 0 && !cleared.IsTileInvisible && !cleared.IsTileFullbright

				&& cleared.WallType == 9 && cleared.LiquidAmount == 40 && cleared.RedWire && cleared.HasActuator && cleared.WallColor == 2);

			var g5b = Messy(); var before5b = g5b.Clone();

			Check("the sweep touches nothing but the arena's own tiles (a world without them: unchanged)", ArenaSweep.Sweep(g5b.Width, g5b.Height, g5b.IsOurs, g5b.Read, (x, y, st) => g5b.Write(x, y, in st)).Count == 0 && g5b.SameAs(before5b));



			// 6. Boss Rush: FD and the extended floor together, Save and Exit in either order of the two systems

			foreach (bool fdFirst in new[] { true, false })

			{

				var g6 = Messy(); var before6 = g6.Clone(); var life6 = new FdLife(); life6.Place(g6, shape, Ax, Ay, 1, out _);

				var record = ArenaFloor.FloorRecord.At(Ax, Ay, ArenaFloor.FootprintFor(ArenaFloor.VisibleWorldRect(1920, 1080, 1f)));

				int floor = ArenaFloor.Place(g6, record, out _);

				if (fdFirst) { life6.PreSaveAndQuit(g6); ArenaFloor.Remove(g6, record); } else { ArenaFloor.Remove(g6, record); life6.PreSaveAndQuit(g6); }

				Check($"6. Boss Rush's FD + extended floor ({floor} floor tiles), Save and Exit with {(fdFirst ? "FD" : "the floor")} first: the saved world is byte-identical to before", floor > 1000 && g6.SameAs(before6));

			}



			// 7. the record's fields: a damaged list of kept cells is refused, never guessed

			var good = life3.Current ?? FinalDestinationPlacement.FdRecord.FromFields(tag);

			var bad = new Dictionary<string, object>(tag) { ["saved"] = new int[17] };

			var packed = FinalDestinationBuild.Unpack((int[])tag["saved"]);

			Check("7. a kept-cells list of the wrong length is refused (no record), a good one unpacks to the very states read before the build", FinalDestinationPlacement.FdRecord.FromFields(bad) == null && FinalDestinationPlacement.FdRecord.FromFields(tag) != null

				&& packed.Count == FinalDestinationBuild.SavedCount(FinalDestinationPlacement.FdRecord.FromFields(tag)) && packed.All(kv => FloorCellReader.Read(before3.Cells[kv.Key.Item1, kv.Key.Item2]).Equals(kv.Value)));

			var rt = new Terraria.Tile { HasTile = true, TileType = 7, WallType = 3, TileFrameX = 18, TileFrameY = 36, WallFrameX = 2, WallFrameY = 4, TileFrameNumber = 1, WallFrameNumber = 2, LiquidAmount = 9, LiquidType = 1, SkipLiquid = true, CheckingLiquid = true,

				IsActuated = true, HasActuator = true, TileColor = 5, WallColor = 6, IsHalfBlock = true, Slope = Terraria.ID.SlopeType.SlopeUpLeft, RedWire = true, BlueWire = true, GreenWire = true, YellowWire = true,

				IsTileInvisible = true, IsWallInvisible = true, IsTileFullbright = true, IsWallFullbright = true };

			var blank = new Terraria.Tile(); FloorCellReader.Write(blank, FloorCellReader.Read(rt));

			Check("the REAL writer writes every one of the 27 members (Read then Write on a fresh tile gives the same tile)", blank.Equals(rt));

		}



		Console.WriteLine("== 21. hotfix-bossrush R2 (review R1): the KO exemption is scoped to the boss's own AI and reads; King Slime's rescue jump never lands on a player ==");
		{
			// ---- finding 1: AiReaderContext, the reader context the On_NPC.AI detour wraps around every NPC's whole AI (try/finally)
			object bossA = new(), bossB = new(), minion = new(), otherNpc = new();
			var ctx = new AiReaderContext();
			bool insideA = false;
			try { ctx.Run(bossA, true, () => { insideA = ctx.Exempts(bossA); throw new InvalidOperationException("a mod's AI throws between PreAI and PostAI"); }); }
			catch (InvalidOperationException) { }
			Check("an exception inside the owned boss's AI: the exemption held inside, and after the throw nobody is exempt (P1 hidden again for every reader)",
				insideA && ctx.Current == null && !ctx.Exempts(bossA) && KoTargetRule.HidesLocal(true, false, ctx.Exempts(bossA)));
			bool oldFlag = false;   // CONTROL: the first version, a bare boolean set by PreAI and cleared by PostAI (NPCLoader.NPCAI has no try/finally)
			try { oldFlag = true; throw new InvalidOperationException(); /* PostAI never runs */ }
			catch (InvalidOperationException) { }
			Check("CONTROL (the first version): after the same throw the bare flag stays set, and any reader of the next NPC would get the exemption", oldFlag && !KoTargetRule.HidesLocal(true, false, oldFlag));
			bool seqA = false, seqB = false;
			ctx.Run(bossA, true, () => seqA = ctx.Exempts(bossA) && !ctx.Exempts(bossB));
			ctx.Run(bossB, true, () => seqB = ctx.Exempts(bossB) && !ctx.Exempts(bossA));
			Check("two bosses in sequence: each AI is exempt only for itself, and nothing is left after them", seqA && seqB && ctx.Current == null);
			bool nestedPlain = false, outerAfter = false, nestedOwned = false, outerAfterOwned = false;
			ctx.Run(bossA, true, () =>
			{
				ctx.Run(minion, false, () => nestedPlain = ctx.Current == null && !ctx.Exempts(minion) && !ctx.Exempts(bossA));
				outerAfter = ctx.Exempts(bossA);
				ctx.Run(bossB, true, () => nestedOwned = ctx.Exempts(bossB) && !ctx.Exempts(bossA));
				outerAfterOwned = ctx.Exempts(bossA);
			});
			Check("a nested AI inside the boss's AI: an NPC the run does not own runs with nobody exempt, an owned one with only itself; the boss's own context comes back after each",
				nestedPlain && outerAfter && nestedOwned && outerAfterOwned && ctx.Current == null);
			bool afterNestedThrow = false;
			ctx.Run(bossA, true, () =>
			{
				try { ctx.Run(minion, false, () => throw new InvalidOperationException()); } catch (InvalidOperationException) { }
				afterNestedThrow = ctx.Exempts(bossA);
			});
			Check("a nested AI that throws gives the boss's context back (the boss's remaining reads stay exempt)", afterNestedThrow && ctx.Current == null);
			bool readers = false;
			ctx.Run(bossA, true, () => readers = !ctx.Exempts(otherNpc) && !ctx.Exempts(null)
				&& KoTargetRule.HidesLocal(true, false, ctx.Exempts(otherNpc)) && KoTargetRule.HidesLocal(true, false, ctx.Exempts(null))
				&& !KoTargetRule.LocalIsTarget(true, false, ctx.Exempts(otherNpc)) && KoTargetRule.LocalIsTarget(true, false, ctx.Exempts(bossA)));
			Check("inside the boss's AI, another NPC's selector called synchronously and a projectile or static reader (no NPC) keep the KO view; only the boss's own reads are exempt", readers);
			object prev = ctx.Enter(bossA, true); ctx.Clear();
			Check("the end-of-update reset (an extra defense) leaves nobody exempt even if a call never returned", prev == null && ctx.Current == null && !ctx.Exempts(bossA));

			// ---- finding 2: the rescue jump's landing (TryFindLanding), King Slime at full size, the live players' boxes
			const float AnchorX = 5000f, Deck = 1000f;
			var (ksW, ksH) = BossFleeRules.KingSlimeFullSize(2000, 2000, false);
			Check("King Slime's size on reappearing: 98 x 92 times its scale (full life 1.25: 122.5 x 115; half life 1.0; full life 'for the worthy' 2.5: 245 x 230)",
				Math.Abs(ksW - 122.5f) < 0.01f && Math.Abs(ksH - 115f) < 0.01f && BossFleeRules.KingSlimeFullSize(1000, 2000, false) == (98f, 92f) && BossFleeRules.KingSlimeFullSize(2000, 2000, true) == (245f, 230f));
			BossFleeRules.Box PlayerAt(float x) => new(x - 10f, Deck - 42f, 20f, 42f);   // a 20 x 42 Terraria player standing on the deck
			float deckHalf = 18.5f * 16f, floorHalf = 83.5f * 16f, blastHalf = FinalDestinationShape.BlastRightUnits * MeleeTerraria.Common.Physics.MeleeUnits.ToPixels;
			Func<float, float> Ground(float half) => x => Math.Abs(x - AnchorX) <= half ? Deck : float.NaN;
			bool NoSolids(BossFleeRules.Box b) => true;
			bool Landed(float half, BossFleeRules.Box[] players, out float lx, out float ly, Func<BossFleeRules.Box, bool> free = null, float w = 0f, float h = 0f)
				=> BossFleeRules.TryFindLanding(AnchorX, Math.Min(half, blastHalf) - (w > 0 ? w : ksW) * 0.5f, BossFleeRules.LandingStepPx, w > 0 ? w : ksW, h > 0 ? h : ksH, players,
					BossFleeRules.LandingPlayerMarginPx, Ground(half), free ?? NoSolids, out lx, out ly);
			bool Clear(float lx, float ly, BossFleeRules.Box[] players, float w = 0f, float h = 0f)
				=> BossFleeRules.LandingClear(BossFleeRules.LandingBox(lx, ly, w > 0 ? w : ksW, h > 0 ? h : ksH), players, BossFleeRules.LandingPlayerMarginPx);
			var center = new[] { PlayerAt(AnchorX) };
			Check("CONTROL (round 1): Bottom on the anchor puts King Slime's box on a player standing at the centre (the review's counterexample)",
				!BossFleeRules.LandingClear(BossFleeRules.LandingBox(AnchorX, Deck, ksW, ksH), center, 0f));
			bool c1 = Landed(deckHalf, center, out float x1, out float y1);
			Check("player at the centre, Final Destination's deck only: a landing on the deck, clear of the player (with a 2-tile margin), its whole box over the deck",
				c1 && y1 == Deck && Clear(x1, y1, center) && Math.Abs(x1 - AnchorX) + ksW * 0.5f <= deckHalf + 0.01f, $"x {x1 - AnchorX:F0} from the anchor");
			var edges = new[] { PlayerAt(AnchorX - deckHalf + 12f), PlayerAt(AnchorX + deckHalf - 12f) };
			bool c2 = Landed(deckHalf, edges, out float x2, out float y2);
			Check("players at both ends of the deck: King Slime lands between them, clear of both", c2 && Clear(x2, y2, edges) && Math.Abs(x2 - AnchorX) < deckHalf - ksW * 0.5f, $"x {x2 - AnchorX:F0}");
			bool c3 = Landed(floorHalf, center, out float x3, out float y3);
			Check("the extended floor: the landing may be past Final Destination's deck, never past the blast zones, the farthest from the player",
				c3 && Clear(x3, y3, center) && Math.Abs(x3 - AnchorX) > deckHalf && Math.Abs(x3 - AnchorX) + ksW * 0.5f <= blastHalf + 0.01f, $"x {x3 - AnchorX:F0}");
			bool c4 = Landed(floorHalf, center, out _, out _, b => false);
			var crowd = Enumerable.Range(-6, 13).Select(i => PlayerAt(AnchorX + i * 50f)).ToArray();
			bool c5 = Landed(deckHalf, crowd, out _, out _);
			Check("an obstructed arena (solid tiles everywhere, or players over the whole deck): no landing (the host gives the jump up)", !c4 && !c5);
			var wall = new BossFleeRules.Box(AnchorX + 100f, Deck - 400f, 32f, 400f);
			bool Free(BossFleeRules.Box b) => !(b.X < wall.X + wall.W && b.X + b.W > wall.X && b.Y < wall.Y + wall.H && b.Y + b.H > wall.Y);
			bool c6 = Landed(floorHalf, new[] { PlayerAt(AnchorX - 600f) }, out float x6, out float y6, Free);
			Check("a pillar on the floor: the landing box never overlaps it (and it still keeps away from the player)", c6 && Free(BossFleeRules.LandingBox(x6, y6, ksW, ksH)) && Clear(x6, y6, new[] { PlayerAt(AnchorX - 600f) }));
			bool c7 = Landed(floorHalf, center, out float x7, out float y7, null, 245f, 230f);
			Check("at its biggest (245 x 230) it also lands clear of the player", c7 && Clear(x7, y7, center, 245f, 230f));
			Check("a hole in the floor is no landing (no ground in that column)", BossFleeRules.TryFindLanding(AnchorX, 64f, 16f, ksW, ksH, null, 0f, x => float.NaN, NoSolids, out _, out _) == false);

			// ---- the jump waits for a free spot: re-checked before every AI tick while the shrink runs (RescueBeforeAi)
			Check("before each AI tick: still free -> keep; taken -> another free landing; none -> hold the jump (ai[0] kept under 60) for 2 s, then give it up",
				BossFleeRules.RescueBeforeAi(true, false, 500) == BossFleeRules.RescueAction.Keep && BossFleeRules.RescueBeforeAi(false, true, 0) == BossFleeRules.RescueAction.Retarget
				&& BossFleeRules.RescueBeforeAi(false, false, 119) == BossFleeRules.RescueAction.Hold && BossFleeRules.RescueBeforeAi(false, false, 120) == BossFleeRules.RescueAction.Cancel
				&& BossFleeRules.HeldAi0(59f) == 58f && BossFleeRules.HeldAi0(10f) == 10f);
			(bool Jumped, bool ClearAtJump, bool Cancelled) Rescue(Func<int, BossFleeRules.Box[]> playersAt, float half)
			{
				float ai0 = 1f; int held = 0;
				if (!Landed(half, playersAt(0), out float lx, out float ly)) return (false, true, true);
				for (int t = 1; t < 400; t++)
				{
					var players = playersAt(t);
					bool free = Clear(lx, ly, players);
					bool other = !free && Landed(half, players, out float ox, out float oy);
					switch (BossFleeRules.RescueBeforeAi(free, other, held))
					{
						case BossFleeRules.RescueAction.Retarget: Landed(half, players, out lx, out ly); break;
						case BossFleeRules.RescueAction.Hold: ai0 = BossFleeRules.HeldAi0(ai0); held++; break;
						case BossFleeRules.RescueAction.Cancel: return (false, true, true);
					}
					if (++ai0 >= 60f) return (true, Clear(lx, ly, players), false);   // the AI's own count and jump (:22231-22258)
				}
				return (false, true, false);
			}
			var walk = Rescue(t => new[] { PlayerAt(AnchorX - deckHalf + 10f + t * 8f) }, deckHalf);   // the player walks right across the deck during the shrink
			Check("a player walking across the deck during the shrink: the landing is re-chosen as needed, and at the jump King Slime's box is clear of the player", walk.Jumped && walk.ClearAtJump);
			var dodge = Rescue(t => t < 30 ? new[] { PlayerAt(AnchorX + 600f) } : crowd, deckHalf);   // first free, then players everywhere: it waits, then gives up
			Check("players filling the deck before the jump: the jump waits and is given up after 2 s, it never lands on anyone", !dodge.Jumped && dodge.Cancelled);
		}
		Console.WriteLine("== 22. br-music-font: a song ends before it changes (never per boss); 'Boss Rush Rules' in Melee's letters; the boss list scrolls; LB / RB switch the mod tabs ==");
		{
			// ---------------- (1) music: one song for the whole run; it changes only when it ENDS
			var disc = SmashFightSongs.All.Select(x => x.File).ToList();
			var pool = disc.Take(SmashFightSongs.RandomPool).ToList();
			var rnd = new Random(11);
			var fdOnly = new SongPicks();
			var run = new BossRushSongRun();
			string first = run.Pick(fdOnly, pool, disc, rnd.Next);
			var chosen = new FightMusicChoice();
			int stale = 0;
			for (int boss = 0; boss < 12; boss++)
			{
				BossRushSongRun.Choose(chosen, true);
				if (FightMusicRules.ResolutionStale(true, BossRushSongRun.ChoiceKey, chosen.SmashSong)) stale++;
			}
			Check("12 bosses, rounds and respawns in a row: the Boss Rush's choice is the run's key every frame, so the resolved song is never stale and never restarts (Final Destination from the first frame)",
				first == "sp_end.hps" && stale == 0 && chosen.Smash && chosen.SmashSong == BossRushSongRun.ChoiceKey && run.Playing == "sp_end.hps");
			Check("the old rule (a choice key per boss) was stale at every new boss: the check can fail", FightMusicRules.ResolutionStale(true, "|boss rush stage 0", "|boss rush stage 1") && !FightMusicRules.ResolutionStale(false, null, "x"));
			Check("a single chosen song loops: the stream is not told to stop at its loop point, and when asked again it is the same song",
				!run.EndsAtLoop && Enumerable.Range(0, 5).All(_ => run.Pick(fdOnly, pool, disc, rnd.Next) == "sp_end.hps" && !run.EndsAtLoop));
			var two = new SongPicks(); two.Toggle("sp_zako.hps");
			run.Forget();
			var ends = new List<string> { run.Pick(two, pool, disc, rnd.Next) };
			bool stops = run.EndsAtLoop;
			for (int i = 0; i < 200; i++) ends.Add(run.Pick(two, pool, disc, rnd.Next));
			Check("two chosen songs: the stream stops at its loop point; at each end the OTHER one follows (never the same twice in a row, 201 ends)",
				stops && Enumerable.Range(1, ends.Count - 1).All(i => ends[i] != ends[i - 1]) && ends.Distinct().Count() == 2);
			var many = new SongPicks { Random = true };
			run.Forget();
			var rends = new List<string> { run.Pick(many, pool, disc, rnd.Next) };
			bool rstops = run.EndsAtLoop;
			for (int i = 0; i < 400; i++) rends.Add(run.Pick(many, pool, disc, rnd.Next));
			Check("Random: any song of the disc's Random pool, a different one at each end (401 ends, never the same twice in a row)",
				rstops && Enumerable.Range(1, rends.Count - 1).All(i => rends[i] != rends[i - 1]) && rends.All(pool.Contains) && rends.Distinct().Count() > 10);
			var discFd = new List<string> { "sp_end.hps" };
			run.Forget();
			run.Pick(two, pool, discFd, rnd.Next);
			Check("two chosen but only one on the disc: it is the only candidate, so it loops (no stop at the loop point)", !run.EndsAtLoop && run.Playing == "sp_end.hps");
			run.Forget();
			run.Pick(two, pool, disc, _ => 0);
			string afterFirst = run.Pick(two, pool, disc, _ => 0);
			run.Forget();
			string newRun = run.Pick(two, pool, disc, _ => 0);
			Check("a new run's first song is free (the previous run's last song is forgotten): after Forget the pick is the first chosen again", afterFirst == "sp_zako.hps" && newRun == "sp_end.hps");

			// ---- the .hps stream: "one full pass to the loop point"
			var passing = new HpsStream(FakeHps(4, 1));
			var buf = new short[2 * 50];
			long total = 0; int got;
			for (int i = 0; i < 100 && (got = passing.Read(buf, 0, 50, loop: false)) > 0; i++) total += got;   // bounded: a stream that loops anyway must fail, not hang
			Check("an .hps read without looping ends after exactly one pass (every block once: intro and loop part), then Ended, never having jumped back to the loop block",
				passing.LoopBlock == 1 && passing.TotalSamples == 4 * 28 && total == passing.TotalSamples && passing.Ended && passing.Loops == 0, $"read {total} of {passing.TotalSamples}");
			var looping = new HpsStream(FakeHps(4, 1));
			long exact = 0;
			while (exact < looping.TotalSamples) exact += looping.Read(buf, 0, (int)Math.Min(50, looping.TotalSamples - exact), loop: true);
			bool noJumpYet = looping.Loops == 0 && !looping.Ended;
			long more = 0;
			for (int i = 0; i < 20; i++) more += looping.Read(buf, 0, 50, loop: true);
			Check("read with looping it never ends: the jump back to the loop block comes right after the first pass (Loops 1, then more), so one pass = the frames before that jump",
				noJumpYet && looping.Loops >= 8 && !looping.Ended && more == 1000);
			var noLoop = new HpsStream(FakeHps(3, -1));
			long nl = 0;
			for (int i = 0; i < 100 && (got = noLoop.Read(buf, 0, 50, loop: true)) > 0; i++) nl += got;
			Check("a file without a loop pointer ends by itself even when asked to loop (its end is its pass: the next song starts, the song is never left silent)", noLoop.LoopBlock == -1 && noLoop.Ended && nl == 3 * 28);

			// ---------------- (2) the font: "Boss Rush Rules" is squeezed to the label, as Melee squeezes its long labels
			Check("a word that fits is untouched (Boss Rush 135 texels and Terrasmash 161 of the label's 176, as measured on the user's disc), a longer one is squeezed (Boss Rush Rules ~210 -> ~0.8), a hopeless one refused",
				CssMenuLabel.SqueezeFactor(135, 176) == 1f && CssMenuLabel.SqueezeFactor(161, 176) == 1f && CssMenuLabel.SqueezeFactor(176, 176) == 1f
				&& CssMenuLabel.SqueezeFactor(210, 176) is > 0.75f and < 0.85f && CssMenuLabel.SqueezeFactor(177, 176) is > 0.9f and < 1f && CssMenuLabel.SqueezeFactor(400, 176) == 0f);
			Check("'Boss Rush' alone fills 135 of 176 texels (measured in the render of the user's disc), so 'Boss Rush Rules' (a space and five more letters, at least ~200) did not fit unsqueezed and now needs a factor above the 0.6 limit",
				135 + 6 + 5 * 12 > 176 && CssMenuLabel.SqueezeFactor(135 + 6 + 5 * 12, 176) > CssMenuLabel.MinSqueeze && CssMenuLabel.SqueezeFactor(135 + 6 + 5 * 16, 176) > CssMenuLabel.MinSqueeze);
			{
				const int srcW = 216, h = 4, dstW = 176;
				var src = new byte[srcW * h * 4];
				for (int y = 0; y < h; y++)
					for (int x = 0; x < srcW; x++)
					{
						int o = (y * srcW + x) * 4;
						bool ink = x % 12 < 6;
						src[o] = src[o + 1] = src[o + 2] = (byte)(ink ? 0 : 255);   // the letters are black; the empty texels hold white, which must not bleed in
						src[o + 3] = (byte)(ink ? 255 : 0);
					}
				float k = CssMenuLabel.SqueezeFactor(srcW, dstW);
				byte[] dst = CssMenuLabel.SqueezeColumns(src, srcW, h, dstW, k);
				double massIn = 0, massOut = 0; int firstOpaque = -1, lastOpaque = -1; bool bleed = false;
				for (int x = 0; x < srcW; x++) massIn += src[x * 4 + 3];
				for (int x = 0; x < dstW; x++)
				{
					massOut += dst[x * 4 + 3];
					if (dst[x * 4 + 3] > 200) { if (firstOpaque < 0) firstOpaque = x; lastOpaque = x; }
					if (dst[x * 4 + 3] > 0 && dst[x * 4] > 40) bleed = true;
				}
				Check("squeezing a 216-wide word into the 176 texels: the picture is the same, k times as wide (ink mass x k within 2 %), centred inside the margins, black stays black (no white bleeding from the empty texels)",
					Math.Abs(massOut - massIn * k) / (massIn * k) < 0.02 && firstOpaque >= CssMenuLabel.SqueezeMargin - 1 && lastOpaque <= dstW - CssMenuLabel.SqueezeMargin && !bleed && dst.Length == dstW * h * 4,
					$"k {k:0.000} mass {massOut:0}/{massIn * k:0} opaque {firstOpaque}..{lastOpaque}");
			}
			var rec = new RecCanvas { Pictures = { "bossrush/word/rules" } };
			var viewRules = new MenuView(CssView.ForBackbuffer(1920, 1080));
			var mRules = new BossRushMenu(roster);
			BossRushMenuPainter.Draw(rec, null, mRules, viewRules);
			var recText = new RecCanvas();
			BossRushMenuPainter.Draw(recText, null, mRules, viewRules);
			Check("the Boss Rush Rules bar asks for its Melee-letter picture and draws no plain text of its own when the picture exists; without the picture (the old failure) it falls back to the text",
				rec.Images.Contains("bossrush/word/rules") && !rec.Texts.Contains("Boss Rush Rules") && recText.Texts.Contains("Boss Rush Rules"));

			// ---------------- (3) the boss list scrolls: a mod section of 43 bosses
			var facts = new List<ModdedNpcFacts>();
			for (int i = 0; i < 43; i++) facts.Add(F("CalamityMod", "Calamity Mod", "Boss" + i, "Boss " + i, 1000 + i * 100, true, head: true));
			facts.Add(F("AlphaMod", "Alpha Mod", "Ant", "Ant", 500, true, head: true));
			facts.Add(F("AlphaMod", "Alpha Mod", "Bee", "Bee", 600, true, head: true));
			var secs = ModdedBossCatalog.Sections(ModdedBossCatalog.Build(facts, "MeleeTerraria"));
			BossRushMenu NewMenu() => new(roster, null, BossRushRules.Defaults(), secs, null, "warning");
			var big = NewMenu();
			Check("the synthetic catalog: tabs Terraria, Alpha Mod (2), Calamity Mod (43); 43 bosses are 9 rows and the grid shows 4",
				big.Sections.Select(s => s.Title).SequenceEqual(new[] { "Terraria", "Alpha Mod", "Calamity Mod" }) && big.Sections[1].Stages.Count == 2 && big.Sections[2].Stages.Count == 43,
				string.Join(", ", big.Sections.Select(s => s.Title + " " + s.Stages.Count)));
			bool Vis(BossRushMenu mm) => mm.CellVisible(mm.Cursor) && mm.CellBox(mm.Cursor).Bottom >= -15.0f && mm.CellBox(mm.Cursor).Top <= 13.3f;
			Check("four grid rows fit above the description line and a fifth would not (the bug: rows 5+ were drawn over the text and off the screen)",
				BossRushMenu.VisibleGridRows == 4 && big.CellBox(0).Top <= 13.2f && NewMenu().CellBox(16).Bottom > -15.7f && 13.2f - 5 * BossRushMenu.CellSize - BossRushMenu.CellSize < -ModeMenuSession.HalfHeight);
			// keyboard
			var kb = NewMenu();
			kb.Step(new BossMenuInput { TabNext = true }); kb.Step(new BossMenuInput { TabNext = true });
			bool vis = true; int steps = 0;
			while (kb.Cursor / BossRushMenu.Columns < 8 && steps++ < 40) { kb.Step(new BossMenuInput { Down = true }); vis &= Vis(kb); }
			Check("keyboard: on Calamity (43), Down walks all 9 rows with the cursor on screen at every step; the view ends at the bottom (first row 5)",
				kb.SectionIndex == 2 && kb.Cursor == 40 && kb.RowTop == 5 && vis && steps == 8, $"cursor {kb.Cursor} top {kb.RowTop} steps {steps}");
			kb.Step(new BossMenuInput { Right = true }); kb.Step(new BossMenuInput { Right = true }); kb.Step(new BossMenuInput { Confirm = true });
			Check("keyboard: the last boss (43rd) is reached and chosen", kb.Cursor == 42 && kb.Current.Selected[42] && Vis(kb));
			for (int i = 0; i < 8; i++) { kb.Step(new BossMenuInput { Up = true }); vis &= Vis(kb); }
			Check("keyboard: Up walks back to the first row with the view following (first row 0)", kb.Cursor == 2 && kb.RowTop == 0 && vis);
			var short38 = NewMenu();
			short38.Step(new BossMenuInput { TabNext = true }); short38.Step(new BossMenuInput { TabNext = true });
			for (int i = 0; i < 7; i++) short38.Step(new BossMenuInput { Down = true });
			for (int i = 0; i < 3; i++) short38.Step(new BossMenuInput { Right = true });
			short38.Step(new BossMenuInput { Down = true });
			Check("keyboard: Down from column 3 of the row above a short last row (3 cells) lands on the last boss, not nowhere", short38.Cursor == 42 && Vis(short38));
			// mouse: wheel, scroll bar, click
			var ms = NewMenu();
			ms.Step(new BossMenuInput { TabNext = true }); ms.Step(new BossMenuInput { TabNext = true });
			ms.Step(new BossMenuInput { Wheel = -1 });
			Check("mouse wheel down: one row (first row 1); the cursor (the first boss, now above the view) moves into view, same column", ms.RowTop == 1 && Vis(ms) && ms.Cursor == 5);
			ms.Step(new BossMenuInput { Wheel = -30 });
			var lastBox = ms.CellBox(42);
			ms.Step(new BossMenuInput { PointerMoved = true, Click = true, ClickHeld = true, PointerX = lastBox.CenterX, PointerY = lastBox.CenterY });
			Check("mouse wheel far down: the view stops at the bottom (first row 5); a click on the last boss, where it is drawn, chooses it", ms.RowTop == 5 && ms.Cursor == 42 && ms.Current.Selected[42] && lastBox.Bottom > -15.7f);
			ms.Step(new BossMenuInput { Wheel = 30 });
			Check("mouse wheel far up: back to the first row; the cursor stays on screen", ms.RowTop == 0 && Vis(ms));
			var track = BossRushMenu.ScrollTrack; var thumb = ms.ScrollThumb;
			Check("the scroll bar: a track the grid's height at its right edge, the thumb at the top and shorter than the track (4 of 9 rows)", ms.NeedsScroll && track.Height > 27f && Math.Abs(thumb.Top - track.Top) < 0.01f && thumb.Height < track.Height * 0.6f && thumb.Height > track.Height * 0.3f && track.Left > BossRushMenu.CellSize * 5 - 6f);
			ms.Step(new BossMenuInput { PointerMoved = true, Click = true, ClickHeld = true, PointerX = thumb.CenterX, PointerY = thumb.CenterY });
			Check("scroll bar: pressing the thumb grabs it without choosing anything", ms.Dragging && ms.RowTop == 0 && ms.Current.SelectedCount == 1);
			ms.Step(new BossMenuInput { PointerMoved = true, ClickHeld = true, PointerX = thumb.CenterX, PointerY = track.Bottom + 0.1f });
			Check("scroll bar: dragging to the bottom scrolls to the last rows (first row 5), the cursor stays on screen, nothing is chosen by the drag", ms.RowTop == 5 && Vis(ms) && ms.Current.SelectedCount == 1);
			ms.Step(new BossMenuInput { PointerMoved = true, ClickHeld = true, PointerX = thumb.CenterX, PointerY = (track.Top + track.Bottom) * 0.5f });
			bool midDrag = ms.RowTop is >= 2 and <= 3;
			ms.Step(new BossMenuInput { });
			Check("scroll bar: dragging back to the middle follows it (first row 2 or 3); letting go ends the drag", midDrag && !ms.Dragging);
			ms.Step(new BossMenuInput { PointerMoved = true, Click = true, ClickHeld = true, PointerX = track.CenterX, PointerY = track.Top - 0.2f });
			Check("scroll bar: a click on the track's top jumps there (first row 0)", ms.RowTop == 0);
			// controller: the stick or d-pad make the session's Up / Down / Right (hold to repeat)
			var sess = new ModeMenuSession(new MeleeRules(), 0, null, NewMenu());
			Press(sess, down: true); Press(sess, down: true); Press(sess, confirm: true); Press(sess, down: true); Press(sess, confirm: true);
			Check("Special Melee > Boss Rush opens the screen with the three tabs", sess.Screen == MenuScreen.BossRush && sess.BossRush.Sections.Count == 3);
			sess.Step(new MenuInput { Focus = true, TabPrev = true, PadActive = true });
			sess.Step(new MenuInput { Focus = true, PadActive = true });
			bool padVis = true;
			for (int f = 0; f < 120; f++) { sess.Step(new MenuInput { Focus = true, Down = true, PadActive = true }); padVis &= Vis(sess.BossRush); }
			Check("controller: LB lands on Calamity's first boss; holding the stick / d-pad down walks to the last row with the cursor on screen all the way", sess.BossRush.SectionIndex == 2 && sess.BossRush.Cursor == 40 && sess.BossRush.RowTop == 5 && padVis, $"cursor {sess.BossRush.Cursor} top {sess.BossRush.RowTop}");
			sess.Step(new MenuInput { Focus = true }); sess.Step(new MenuInput { Focus = true, Right = true, PadActive = true }); sess.Step(new MenuInput { Focus = true }); sess.Step(new MenuInput { Focus = true, Right = true, PadActive = true });
			sess.Step(new MenuInput { Focus = true }); sess.Step(new MenuInput { Focus = true, Confirm = true, PadActive = true });
			Check("controller: right, right, A reaches and chooses the last boss", sess.BossRush.Cursor == 42 && sess.BossRush.Current.Selected[42]);
			// a section that fits is unchanged
			var van = new BossRushMenu(roster);
			bool sameBoxes = true;
			for (int i = 0; i < roster.Count; i++)
			{
				float s7 = BossRushMenu.CellSize, left = BossRushMenu.GridLeft + i % 5 * s7 + 0.25f, top = BossRushMenu.GridTop - i / 5 * s7 - 0.25f;
				var b = van.CellBox(i);
				sameBoxes &= Math.Abs(b.Left - left) < 1e-4f && Math.Abs(b.Top - top) < 1e-4f && Math.Abs(b.Right - (left + s7 - 0.5f)) < 1e-4f && van.CellVisible(i);
			}
			van.Step(new BossMenuInput { Wheel = -5 });
			Check($"a section that fits (Terraria's {roster.Count} bosses, 4 rows): no scroll bar, the wheel does nothing, every cell where it always was", !van.NeedsScroll && van.RowTop == 0 && sameBoxes && van.VisibleCells == (0, roster.Count));
			// the painter draws only the rows on screen and the bar
			var recScroll = new RecCanvas();
			var drawn = NewMenu();
			drawn.Step(new BossMenuInput { TabNext = true }); drawn.Step(new BossMenuInput { TabNext = true }); drawn.Step(new BossMenuInput { Wheel = -9 });
			BossRushMenuPainter.Draw(recScroll, null, drawn, viewRules);
			var names = drawn.Current.Stages.Select(s => s.Name).ToList();
			Check("painter: only the cells of the rows on screen are drawn (bosses 26..43), none above", names.Skip(25).All(n => recScroll.Texts.Contains(n)) && names.Take(25).All(n => !recScroll.Texts.Contains(n)) && drawn.RowTop == 5);
			var (trackX, trackY, trackW, trackH) = viewRules.ToScreen(BossRushMenu.ScrollTrack);
			var (thumbX, thumbY, thumbW, thumbH) = viewRules.ToScreen(drawn.ScrollThumb);
			bool Near(float a, float b) => Math.Abs(a - b) < 0.5f;
			var recFit = new RecCanvas();
			BossRushMenuPainter.Draw(recFit, null, new BossRushMenu(roster), viewRules);
			Check("painter: a long section draws the scroll bar's track and its thumb (at the bottom: first row 5 of 5); a section that fits draws neither",
				recScroll.RectList.Any(r => Near(r.X, trackX) && Near(r.Y, trackY) && Near(r.W, trackW) && Near(r.H, trackH)) && recScroll.RectList.Any(r => Near(r.X, thumbX) && Near(r.Y, thumbY) && Near(r.H, thumbH))
				&& drawn.ScrollThumb.Bottom <= BossRushMenu.ScrollTrack.Bottom + 0.01f && !recFit.RectList.Any(r => Near(r.X, trackX) && Near(r.W, trackW)));

			// ---------------- (4) LB / RB (Q / E) switch the mod tabs, with an explicit hint
			var tab = NewMenu();
			Check("tabs: Terraria, Alpha Mod, Calamity Mod; the cursor starts on the first boss of Terraria", tab.SectionIndex == 0 && tab.Sections.Count == 3);
			tab.Step(new BossMenuInput { TabNext = true });
			Check("RB: the next tab (Alpha Mod), on its first boss, the list at the top", tab.SectionIndex == 1 && tab.Cursor == 0 && !tab.OnBars && !tab.OnHeader && tab.RowTop == 0 && tab.Sounds.Contains(2));
			tab.Step(new BossMenuInput { TabNext = true });
			tab.Step(new BossMenuInput { TabNext = true });
			Check("RB past the last tab wraps to the first (Terraria)", tab.SectionIndex == 0 && tab.Cursor == 0);
			tab.Step(new BossMenuInput { TabPrev = true });
			Check("LB before the first tab wraps to the last (Calamity Mod)", tab.SectionIndex == 2 && tab.Current.Title == "Calamity Mod" && tab.Cursor == 0);
			tab.Step(new BossMenuInput { TabPrev = true });
			Check("LB: the previous tab (Alpha Mod)", tab.SectionIndex == 1);
			tab.Step(new BossMenuInput { TabNext = true });
			for (int i = 0; i < 12; i++) tab.Step(new BossMenuInput { Down = true });
			tab.Step(new BossMenuInput { TabPrev = true });
			bool leftScrolled = tab.SectionIndex == 1 && tab.RowTop == 0 && tab.Cursor == 0;
			tab.Step(new BossMenuInput { TabNext = true });
			Check("from a scrolled long list, LB / RB land on the first boss of the other tab with its list at the top, and coming back starts at the top too", leftScrolled && tab.SectionIndex == 2 && tab.RowTop == 0 && tab.Cursor == 0 && Vis(tab));
			var onHeader = NewMenu();
			onHeader.Step(new BossMenuInput { Up = true });
			onHeader.Step(new BossMenuInput { TabNext = true });
			var onBars = NewMenu();
			onBars.Step(new BossMenuInput { Left = true });
			onBars.Step(new BossMenuInput { TabNext = true });
			Check("from the header or from the bars LB / RB also land on the first boss of the new tab", onHeader.SectionIndex == 1 && !onHeader.OnHeader && onHeader.Cursor == 0 && onBars.SectionIndex == 1 && !onBars.OnBars && onBars.Cursor == 0);
			var both = NewMenu();
			both.Step(new BossMenuInput { TabNext = true, TabPrev = true });
			Check("LB and RB together do nothing", both.SectionIndex == 0 && both.Sounds.Count == 0);
			var one = new BossRushMenu(roster);
			one.Step(new BossMenuInput { TabNext = true });
			one.Step(new BossMenuInput { TabPrev = true });
			Check("one section only (no mod bosses): LB / RB do nothing, no sound, no tab hint is drawn",
				one.SectionIndex == 0 && one.Cursor == 0 && one.Sounds.Count == 0 && !one.HasModSections);
			var recOne = new RecCanvas();
			BossRushMenuPainter.Draw(recOne, null, one, viewRules);
			Check("painter, one section: no LB / RB / Q / E hint text", !recOne.Texts.Any(t => t.Contains("LB") || t.Contains("RB") || t.StartsWith("Q <") || t.EndsWith("> E")));
			// hint: names the keys of the device in use and the neighbouring tabs
			var hint = NewMenu();
			hint.Step(new BossMenuInput { Controller = true });
			var recPad = new RecCanvas();
			BossRushMenuPainter.Draw(recPad, null, hint, viewRules);
			var hintKb = NewMenu();
			hintKb.Step(new BossMenuInput { Controller = false });
			var recKb = new RecCanvas();
			BossRushMenuPainter.Draw(recKb, null, hintKb, viewRules);
			Check("controller hint: 'LB < Calamity Mod' and 'Alpha Mod > RB' (the tabs the shoulders go to, wrapping), no Q / E",
				recPad.Texts.Contains("LB < Calamity Mod") && recPad.Texts.Contains("Alpha Mod > RB") && !recPad.Texts.Any(t => t.StartsWith("Q <")), string.Join(" | ", recPad.Texts.Where(t => t.Contains("<") || t.Contains(">"))));
			Check("keyboard / mouse hint: 'Q < Calamity Mod' and 'Alpha Mod > E' (the same tabs), no LB / RB",
				recKb.Texts.Contains("Q < Calamity Mod") && recKb.Texts.Contains("Alpha Mod > E") && !recKb.Texts.Any(t => t.StartsWith("LB <")), string.Join(" | ", recKb.Texts.Where(t => t.Contains("<") || t.Contains(">"))));
			// through the session: the edges of LB / RB (a held button switches once), and the device the player used last
			var tabSess = new ModeMenuSession(new MeleeRules(), 0, null, NewMenu());
			Press(tabSess, down: true); Press(tabSess, down: true); Press(tabSess, confirm: true); Press(tabSess, down: true); Press(tabSess, confirm: true);
			for (int f = 0; f < 30; f++) tabSess.Step(new MenuInput { Focus = true, TabNext = true, PadActive = true });
			Check("a held RB switches one tab only (the session passes the edge), and the controller is the device in use: the hint says LB / RB",
				tabSess.BossRush.SectionIndex == 1 && tabSess.BossRush.ControllerHint && tabSess.BossRush.TabKey(1) == "RB" && tabSess.BossRush.TabKey(-1) == "LB");
			tabSess.Step(new MenuInput { Focus = true });
			tabSess.Step(new MenuInput { Focus = true, TabPrev = true, KeyActive = true });
			Check("then Q (the keyboard's LB) goes back a tab and the keyboard is the device in use: the hint says Q / E", tabSess.BossRush.SectionIndex == 0 && !tabSess.BossRush.ControllerHint && tabSess.BossRush.TabKey(-1) == "Q" && tabSess.BossRush.TabKey(1) == "E");
			tabSess.Step(new MenuInput { Focus = true });
			tabSess.Step(new MenuInput { Focus = true, Up = true, PadActive = true });
			bool padAgain = tabSess.BossRush.ControllerHint;
			tabSess.Step(new MenuInput { Focus = true });
			tabSess.Step(new MenuInput { Focus = true, PointerMoved = true, PointerX = 5f, PointerY = 5f });
			Check("the stick again brings LB / RB back; moving the mouse counts as the keyboard side (Q / E)", padAgain && !tabSess.BossRush.ControllerHint);
		}

		RoundsResultsTests();   // br-rounds-results: sections 22-24 (RoundsResultsTests.cs)
		BossSpawnTests.Run((what, ok, detail) => Check(what, ok, detail));   // br-worms-loot: sections 22-26
		PauseBossTests.Run((what, ok, detail) => Check(what, ok, detail));   // integration 1022: section 28
Console.WriteLine($"TEST RESULT: {_passed} passed, {_failed} failed");
		return _failed == 0 ? 0 : 1;
	}

	/// <summary>An NPC of a synthetic fight (R4): what the host reads from Terraria each tick (its type, life, whether it is active and whether its real death was reported).</summary>
	sealed class FightNpc
	{
		public int Type, Life, Max;
		public bool Active = true, Killed;
		public FightNpc(int type, int life, int max) { Type = type; Life = life; Max = max; }
		/// <summary>The player destroys it: OnKill reported, life 0, inactive.</summary>
		public void Destroy() { Life = 0; Active = false; Killed = true; }
		/// <summary>It disappears without a death (the boss leaves, or a part deactivates with it).</summary>
		public void Vanish() { Active = false; }
	}

	/// <summary>What BossRushSystem.RememberFamilyLives does each tick, on synthetic NPCs; false when the tick is not recorded (frozen after a restart, or a flight under way).</summary>
	static bool Observe(FamilyLifeMemory mem, BossStage stage, long tick, int retries, bool stageActive, IEnumerable<FightNpc> npcs)
	{
		if (!mem.Observing(tick, retries, stageActive))
			return false;
		mem.BeginObservation();
		foreach (FightNpc n in npcs)
		{
			NpcRole role = stage.RoleOf(n.Type);
			mem.Add(n.Type, role == NpcRole.Core, role == NpcRole.Minion, n.Active, n.Killed, n.Life, n.Max, new NpcKey(0, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(n)));
		}
		return mem.EndObservation();
	}

	/// <summary>What BossRushSystem.NoteSpawn does for the spawns of a restart: the life each one gets, null for one that stays dead (despawned next tick); a minion, a type never seen alive or a spawn outside the window keeps its fresh life.</summary>
	static List<int?> Respawn(FamilyLifeMemory mem, BossStage stage, long tick, int retries, int type, int count, int lifeMax)
	{
		var result = new List<int?>();
		for (int i = 0; i < count; i++)
		{
			NpcRole role = stage.RoleOf(type);
			if (role == NpcRole.Minion || !mem.Judging(tick, retries)) { result.Add(lifeMax); continue; }
			FamilyLifeMemory.Verdict v = mem.Arrive(type, lifeMax, role == NpcRole.Core);
			if (!v.Known) { result.Add(lifeMax); continue; }
			result.Add(v.Fate == BossFleeRules.ArrivalFate.Despawn ? null : v.Life);
		}
		return result;
	}

	const string BuildTxtPath = "__BOSSRUSH_SOURCE__/build.txt";

	static Func<bool> Coin(int seed) { var rng = new Random(seed); return () => rng.Next(2) == 0; }

	/// <summary>A mod boss with a detected progression (as Boss Checklist would give it).</summary>
	static BossStage ModP(string name, int life, float progression, string source = "Boss Checklist (test)")
	{
		BossStage s = Mod("CalamityMod", name, life, modDisplay: "Calamity Mod");
		s.Progression = progression;
		s.ProgressionSource = source;
		return s;
	}

	/// <summary>
	/// Calamity 2.2.2's Boss Checklist registrations (WeakReferenceSupport.BossChecklistProgressionValues, decompiled read-only
	/// 2026-10-15; sent to Boss Checklist only while it is loaded): entry -> (progression, the NPC class names of the entry).
	/// </summary>
	static readonly (string Key, float Progression, string[] Classes)[] CalamityChecklist =
	{
		("DesertScourge", 1.6f, new[] { "DesertScourgeHead", "DesertScourgeBody", "DesertScourgeTail" }), ("Crabulon", 2.7f, new[] { "Crabulon" }), ("HiveMind", 3.98f, new[] { "HiveMind" }),
		("Perforators", 3.99f, new[] { "PerforatorHive" }), ("SlimeGod", 6.7f, new[] { "SlimeGodCore" }), ("Cryogen", 8.5f, new[] { "Cryogen" }), ("AquaticScourge", 9.5f, new[] { "AquaticScourgeHead" }),
		("BrimstoneElemental", 10.5f, new[] { "BrimstoneElemental" }), ("CalamitasClone", 11.7f, new[] { "CalamitasClone" }), ("Leviathan", 12.8f, new[] { "Leviathan", "Anahita" }), ("AstrumAureus", 12.81f, new[] { "AstrumAureus" }),
		("PlaguebringerGoliath", 14.5f, new[] { "PlaguebringerGoliath" }), ("Ravager", 16.5f, new[] { "RavagerBody" }), ("AstrumDeus", 17.5f, new[] { "AstrumDeusHead", "AstrumDeusBody", "AstrumDeusTail" }),
		("ProfanedGuardians", 18.5f, new[] { "ProfanedGuardianCommander" }), ("Dragonfolly", 18.6f, new[] { "Dragonfolly" }), ("Providence", 19f, new[] { "Providence" }), ("CeaselessVoid", 19.6f, new[] { "CeaselessVoid" }),
		("StormWeaver", 19.61f, new[] { "StormWeaverHead", "StormWeaverBody", "StormWeaverTail" }), ("Signus", 19.62f, new[] { "Signus" }), ("Polterghast", 20f, new[] { "Polterghast" }), ("OldDuke", 20.5f, new[] { "OldDuke" }),
		("DevourerofGods", 21f, new[] { "DevourerofGodsHead", "DevourerofGodsBody", "DevourerofGodsTail" }), ("Yharon", 22f, new[] { "Yharon" }), ("ExoMechs", 22.99f, new[] { "Apollo", "AresBody", "Artemis", "ThanatosHead" }),
		("Calamitas", 23f, new[] { "SupremeCalamitas" }),
	};

	/// <summary>The worked example of the report: the Calamity table of the user's .tmod (calamity_bosses.txt) + the vanilla roster, seed 1, tolerance 25 %, with and without Boss Checklist.</summary>
	static void WorkedExample()
	{
		string table = Path.Combine("..", "..", "calamity", "calamity_bosses.txt");
		if (!File.Exists(table)) { Check("worked example: the Calamity table is present", false, Path.GetFullPath(table)); return; }
		var facts = new List<ModdedNpcFacts>();
		foreach (string line in File.ReadAllLines(table).Skip(1))
		{
			var c = line.Split('|');
			if (c.Length < 7) continue;
			facts.Add(F("CalamityMod", "Calamity Mod", c[0], c[0], int.Parse(c[2]), c[1] == "True", c[3] == "?" ? -1 : int.Parse(c[3]), c[4] == "True", c[6] == "True", c[5] == "True"));
		}
		// (A) Boss Checklist loaded: Calamity's registrations, read through GetBossInfoDictionary's shape
		var dict = new Dictionary<string, Dictionary<string, object>>();
		foreach (var (key, prog, classes) in CalamityChecklist)
			dict["CalamityMod " + key] = new() { ["key"] = "CalamityMod " + key, ["modSource"] = "CalamityMod", ["progression"] = prog, ["isBoss"] = true, ["npcIDs"] = facts.Where(f => classes.Contains(f.InternalName)).Select(f => f.Type).ToList() };
		var map = ModdedProgression.FromBossChecklist(dict);
		var placedFacts = facts.Select(f => { if (map.TryGetValue(f.Type, out var p)) { f.Progression = p.Progression; f.ProgressionSource = p.Source; } return f; }).ToList();
		var catA = ModdedBossCatalog.Build(placedFacts, "MeleeTerraria");
		var logA = new List<string>();
		var runA = BossRushRunBuilder.Order(BossRushRoster.Default, catA, true, 25, Coin(1), logA);
		// (B) Boss Checklist absent (the user's enabled.json today): nothing registers, the life fallback for every Calamity boss
		var catB = ModdedBossCatalog.Build(facts, "MeleeTerraria");
		var logB = new List<string>();
		var runB = BossRushRunBuilder.Order(BossRushRoster.Default, catB, true, 25, Coin(1), logB);
		var sb = new StringBuilder();
		sb.AppendLine("Boss Rush v2.2 - worked example of the run's order (seed 1, tolerance 25 %): Calamity 2.2.2 (calamity_bosses.txt, the user's .tmod read only) + the whole vanilla roster");
		sb.AppendLine("Terraria keeps its progression order; a mod boss joins by its detected progression, or by life (a coin when comparable, the loser right after). Nobody dropped.");
		sb.AppendLine();
		sb.AppendLine("Terraria (progression, Classic core life): " + string.Join(", ", BossRushRoster.Default.Select(s => $"{s.Name} p{s.Progression} {s.LifeMax}")));
		sb.AppendLine("Calamity main bosses by life (available): " + string.Join(", ", catB.Where(s => s.Available).Select(s => $"{s.Name} {s.LifeMax}")));
		sb.AppendLine("Calamity unavailable: " + string.Join(", ", catB.Where(s => !s.Available).Select(s => $"{s.Name} ({s.UnavailableReason})")));
		sb.AppendLine();
		sb.AppendLine("=== (A) with Boss Checklist loaded: Calamity's own progression values (WeakReferenceSupport, decompiled) placed " + catA.Count(s => s.Available && s.HasProgression) + " of " + catA.Count(s => s.Available) + " bosses; the rest by life");
		foreach (string l in logA) sb.AppendLine(l);
		sb.AppendLine("RUN A: " + string.Join(" > ", runA.Select(s => s.Name)));
		sb.AppendLine();
		sb.AppendLine("=== (B) without Boss Checklist (the user's enabled.json today): every Calamity boss by the life fallback");
		foreach (string l in logB) sb.AppendLine(l);
		sb.AppendLine("RUN B: " + string.Join(" > ", runB.Select(s => s.Name)));
		File.WriteAllText("worked_example.txt", sb.ToString());
		int expected = BossRushRoster.Default.Count + catB.Count(s => s.Available);
		Check($"worked example written (worked_example.txt): A {runA.Count} and B {runB.Count} stages = 17 Terraria + {catB.Count(s => s.Available)} Calamity, nobody dropped, every stage once, Terraria's order kept in both", runA.Count == expected && runB.Count == expected
			&& runA.Distinct().Count() == runA.Count && runB.Distinct().Count() == runB.Count
			&& runA.Where(s => !s.IsModded).Select(s => s.Id).SequenceEqual(BossRushRoster.Default.Select(s => s.Id)) && runB.Where(s => !s.IsModded).Select(s => s.Id).SequenceEqual(BossRushRoster.Default.Select(s => s.Id)));
		Check("with Boss Checklist, Calamity's values decide (Desert Scourge 1.6 between King Slime and the Eye; Yharon 22 and Supreme Calamitas 23 after Moon Lord); the Primordial Wyrm (not registered) goes by life", runA.IndexOf(catA.First(s => s.Name == "DesertScourgeHead")) == 1
			&& runA.IndexOf(catA.First(s => s.Name == "Yharon")) > runA.IndexOf(BossRushRoster.Find("moon-lord")) && runA.IndexOf(catA.First(s => s.Name == "SupremeCalamitas")) > runA.IndexOf(catA.First(s => s.Name == "Yharon"))
			&& !catA.First(s => s.Name == "PrimordialWyrmHead").HasProgression && catA.Count(s => s.Available && s.HasProgression) == 28, string.Join(" > ", runA.Select(s => s.Name)));
	}

	static int _nextType = 1000;
	static ModdedNpcFacts F(string mod, string modDisplay, string name, string display, int life, bool boss, int ai = -1, bool noGravity = true, bool head = false, bool dontTakeDamage = false, bool counted = false, float progression = float.NaN, string source = null)
		=> new() { Type = _nextType++, ModName = mod, ModDisplayName = modDisplay, InternalName = name, DisplayName = display, LifeMax = life, Boss = boss, AiStyle = ai, NoGravity = noGravity, HasBossHead = head, DontTakeDamage = dontTakeDamage, CountedAsBoss = counted, Progression = progression, ProgressionSource = source };

	static void Press(ModeMenuSession s, bool up = false, bool down = false, bool left = false, bool right = false, bool confirm = false, bool cancel = false)
	{
		s.Step(new MenuInput { Focus = true, Up = up, Down = down, Left = left, Right = right, Confirm = confirm, Cancel = cancel });
		s.Step(new MenuInput { Focus = true });
	}

	/// <summary>br-music-font: a canvas that records what the painter asks for (texts, pictures, rectangles); a picture is "there" when its key is in <see cref="Pictures"/>.</summary>
	sealed class RecCanvas : ICssCanvas
	{
		public readonly List<string> Texts = new();
		public readonly List<string> Images = new();
		public readonly List<(float X, float Y, float W, float H)> RectList = new();
		public readonly HashSet<string> Pictures = new();
		public void Rect(float x, float y, float w, float h, CssColor c) => RectList.Add((x, y, w, h));
		public void Gradient(float x, float y, float w, float h, CssColor top, CssColor bottom) { }
		public void Circle(float cx, float cy, float r, CssColor c) { }
		public void Ring(float cx, float cy, float r, float thickness, CssColor c) { }
		public void Line(float x0, float y0, float x1, float y1, float thickness, CssColor c) { }
		public void Text(string s, float x, float y, float sizePx, CssColor c, float align, bool outline) => Texts.Add(s);
		public float TextWidth(string s, float sizePx) => s.Length * sizePx * 0.5f;
		public bool Image(string key, float x, float y, float w, float h, CssColor tint) { Images.Add(key); return Pictures.Contains(key); }
		public void Clip(float x, float y, float w, float h) { }
		public void Unclip() { }
	}

	/// <summary>
	/// br-music-font: a synthetic HAL .hps (big-endian, the layout of HpsStream's own header): <paramref name="blocks"/> blocks of 28 samples
	/// per channel, the last one's "next" pointing back to block <paramref name="loopBlock"/> (-1: no loop). Silent data; the pointers are what is tested.
	/// </summary>
	static byte[] FakeHps(int blocks, int loopBlock, int channels = 2)
	{
		int per = 16 * channels, size = 0x20 + per;
		var d = new byte[0x80 + blocks * size];
		Encoding.ASCII.GetBytes(" HALPST\0").CopyTo(d, 0);
		void Be(int o, int v) { d[o] = (byte)(v >> 24); d[o + 1] = (byte)(v >> 16); d[o + 2] = (byte)(v >> 8); d[o + 3] = (byte)v; }
		Be(0x08, 32000);
		Be(0x0C, channels);
		for (int b = 0; b < blocks; b++)
		{
			int off = 0x80 + b * size;
			Be(off, per);
			Be(off + 4, 31);   // 32 nibbles = two 16-nibble frames = 28 samples per channel
			Be(off + 8, b + 1 < blocks ? off + size : loopBlock >= 0 ? 0x80 + loopBlock * size : -1);
		}
		return d;
	}
}
