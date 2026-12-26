// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// hotfix-bossrush (item 5): the cells Final Destination is built in and removed from, as the builder sees them (Terraria:
	/// Main.tile through FloorCellReader, FinalDestinationWorld; tests: a grid of stub tiles through the same reader).
	/// </summary>
	public interface IFdCells
	{
		bool InWorld(int x, int y);
		/// <summary>The cell's whole state (every member of Terraria.Tile).</summary>
		BossRush.ArenaFloor.CellState Read(int x, int y);
		/// <summary>The cell holds Final Destination's tile.</summary>
		bool IsOurs(int x, int y);
		/// <summary>Final Destination's tile into the cell (HasTile, the type, not actuated, no half block, no slope; the rest as it is).</summary>
		void PlaceFd(int x, int y);
		/// <summary>
		/// big-battlefield: a pass-through platform tile of the stage into the cell (Terraria: BigBattlefieldPlatformTile, the same
		/// writes as <see cref="PlaceFd"/>); <see cref="IsOurs"/> must answer true for it too. Default: the block (a grid that does not tell them apart).
		/// </summary>
		void PlacePlatform(int x, int y) => PlaceFd(x, y);
		/// <summary>Writes the cell's whole state back (every member).</summary>
		void Write(int x, int y, in BossRush.ArenaFloor.CellState state);
		/// <summary>Frames this cell only (Terraria: WorldGen.TileFrame of the cell, never a neighbour); <paramref name="reset"/>: a new frame variant (FD's own tiles), else the cell keeps its variant (a neighbour).</summary>
		void Frame(int x, int y, bool reset);
	}

	/// <summary>
	/// hotfix-bossrush (item 5, user 2026-10-15: "los final destination no se borran del mundo cuando te sales"): building and
	/// removing Final Destination so the world comes back EXACTLY. The v2 code placed FD with WorldGen.SquareTileFrame and removed it
	/// with Tile.ClearTile + SquareTileFrame: ClearTile leaves the tile type and the frames behind (decompiled: slope, halfBrick,
	/// active, inActive only), and WorldGen.TileFrame of an EMPTY cell clears its paint and coatings (WorldGen.TileFrame decompiled
	/// 2026-10-15: tile.halfBrick(false); tile.ClearBlockPaintAndCoating(); tile.slope(0)), so every cell of the footprint and its
	/// eight-neighbour ring could come back different. Now: a footprint cell's whole state is read before FD goes in (the non-default
	/// ones are kept in the record, the journal), FD frames its own cells only, and the removal writes every cell back as it was;
	/// only a neighbour that holds a tile (one the player built against FD) is framed again, never an empty one. Terraria-free.
	/// </summary>
	public static class FinalDestinationBuild
	{
		/// <summary>Builds FD over the record's footprint (never over a tile: such a cell is skipped). Returns the tiles placed; the record keeps the non-default cells.</summary>
		public static int Place(IFdCells cells, FinalDestinationPlacement.FdRecord record)
		{
			var saved = new List<(int X, int Y, BossRush.ArenaFloor.CellState State)>();
			var placed = new List<(int X, int Y)>();
			foreach (var (x, y) in record.Tiles())
			{
				if (!cells.InWorld(x, y))
					continue;
				BossRush.ArenaFloor.CellState before = cells.Read(x, y);
				if (before.HasTile)
					continue;   // never over anything (the check said empty; a race is skipped, not overwritten)
				if (!BossRush.ArenaFloor.IsDefaultCell(in before))
					saved.Add((x, y, before));
				if (record.IsPlatformTile(x, y))
					cells.PlacePlatform(x, y);   // big-battlefield: a platform tile (one-way), never the deck's block
				else
					cells.PlaceFd(x, y);
				placed.Add((x, y));
			}
			record.SavedCells = Pack(saved);
			foreach (var (x, y) in placed)
				cells.Frame(x, y, true);
			return placed.Count;
		}

		/// <summary>The non-default cells kept by a record.</summary>
		public static int SavedCount(FinalDestinationPlacement.FdRecord record)
			=> (record?.SavedCells?.Length ?? 0) / FinalDestinationPlacement.FdRecord.PackedInts;

		/// <summary>Cells as the record's ints: x, y, a bit mask of the 14 flags, then the 13 numbers of the state.</summary>
		public static int[] Pack(IReadOnlyList<(int X, int Y, BossRush.ArenaFloor.CellState State)> cells)
		{
			const int k = FinalDestinationPlacement.FdRecord.PackedInts;
			var a = new int[cells.Count * k];
			for (int i = 0; i < cells.Count; i++)
			{
				var (x, y, c) = cells[i];
				int o = i * k, f = 0, bit = 0;
				foreach (bool b in new[] { c.HasTile, c.SkipLiquid, c.CheckingLiquid, c.IsActuated, c.HasActuator, c.IsHalfBlock, c.RedWire, c.BlueWire,
				                           c.GreenWire, c.YellowWire, c.IsTileInvisible, c.IsWallInvisible, c.IsTileFullbright, c.IsWallFullbright })
					f |= (b ? 1 : 0) << bit++;
				a[o] = x; a[o + 1] = y; a[o + 2] = f;
				a[o + 3] = c.TileType; a[o + 4] = c.WallType; a[o + 5] = c.TileFrameX; a[o + 6] = c.TileFrameY; a[o + 7] = c.WallFrameX;
				a[o + 8] = c.WallFrameY; a[o + 9] = c.TileFrameNumber; a[o + 10] = c.WallFrameNumber; a[o + 11] = c.LiquidAmount;
				a[o + 12] = c.LiquidType; a[o + 13] = c.TileColor; a[o + 14] = c.WallColor; a[o + 15] = c.Slope;
			}
			return a;
		}

		/// <summary>The record's ints back to cells (an array of the wrong length gives none: FdRecord.IsValid refuses such a record).</summary>
		public static Dictionary<(int, int), BossRush.ArenaFloor.CellState> Unpack(int[] a)
		{
			const int k = FinalDestinationPlacement.FdRecord.PackedInts;
			var cells = new Dictionary<(int, int), BossRush.ArenaFloor.CellState>();
			if (a == null || a.Length % k != 0)
				return cells;
			for (int o = 0; o < a.Length; o += k)
			{
				int f = a[o + 2];
				bool B(int bit) => (f & (1 << bit)) != 0;
				cells[(a[o], a[o + 1])] = new BossRush.ArenaFloor.CellState
				{
					HasTile = B(0), SkipLiquid = B(1), CheckingLiquid = B(2), IsActuated = B(3), HasActuator = B(4), IsHalfBlock = B(5),
					RedWire = B(6), BlueWire = B(7), GreenWire = B(8), YellowWire = B(9), IsTileInvisible = B(10), IsWallInvisible = B(11),
					IsTileFullbright = B(12), IsWallFullbright = B(13),
					TileType = a[o + 3], WallType = a[o + 4], TileFrameX = a[o + 5], TileFrameY = a[o + 6], WallFrameX = a[o + 7],
					WallFrameY = a[o + 8], TileFrameNumber = a[o + 9], WallFrameNumber = a[o + 10], LiquidAmount = a[o + 11],
					LiquidType = a[o + 12], TileColor = a[o + 13], WallColor = a[o + 14], Slope = a[o + 15],
				};
			}
			return cells;
		}

		/// <summary>
		/// Removes every footprint cell that still holds FD's tile, writing back its state from before the build (the record's
		/// saved cell, else the default), then frames again the ring's cells that hold a tile. Returns the cells written back
		/// (<paramref name="restored"/> lists them, for the map).
		/// </summary>
		public static int Remove(IFdCells cells, FinalDestinationPlacement.FdRecord record, List<(int X, int Y)> restored = null)
		{
			Dictionary<(int, int), BossRush.ArenaFloor.CellState> saved = Unpack(record.SavedCells);
			var footprint = new HashSet<(int, int)>();
			int n = 0;
			foreach (var (x, y) in record.Tiles())
			{
				footprint.Add((x, y));
				if (!cells.InWorld(x, y) || !cells.IsOurs(x, y))
					continue;
				BossRush.ArenaFloor.CellState back = saved.TryGetValue((x, y), out var st) ? st : default;
				cells.Write(x, y, in back);
				restored?.Add((x, y));
				n++;
			}
			foreach (var (x, y) in Ring(footprint))
				if (cells.InWorld(x, y) && cells.Read(x, y).HasTile)
					cells.Frame(x, y, false);
			return n;
		}

		/// <summary>The cells next to the footprint (8-neighbourhood), outside it.</summary>
		public static IEnumerable<(int X, int Y)> Ring(HashSet<(int, int)> footprint)
		{
			var ring = new HashSet<(int, int)>();
			foreach (var (x, y) in footprint)
				for (int dy = -1; dy <= 1; dy++)
					for (int dx = -1; dx <= 1; dx++)
						if (!footprint.Contains((x + dx, y + dy)))
							ring.Add((x + dx, y + dy));
			return ring;
		}
	}

	/// <summary>
	/// hotfix-bossrush (item 5): Final Destination's life in one world, Terraria-free: FinalDestinationWorld forwards tModLoader's
	/// hooks here and the tests drive the same calls. The exits: the match's end (the anchor removed: <see cref="Remove"/>), Save and
	/// Exit (<see cref="PreSaveAndQuit"/>: tModLoader calls it BEFORE the world is saved, so the file never holds FD; the v2 code
	/// removed FD in OnWorldUnload, which WorldGen.SaveAndQuitCallBack runs AFTER WorldFile.SaveWorld, decompiled 2026-10-15), a
	/// crash or a closed window after an autosave (the record is the journal: <see cref="PostWorldLoad"/> writes the cells back at
	/// the next load), and FD tiles an older build left without a record (<see cref="ArenaSweep"/> at the next load).
	/// </summary>
	public sealed class FdLife
	{
		public FinalDestinationPlacement.FdRecord Current { get; private set; }
		private readonly BossRush.WorldJournal<FinalDestinationPlacement.FdRecord> _journal = new();

		/// <summary>The spawn <see cref="Remove"/> last gave back (the one recorded at <see cref="Place"/>), or none.</summary>
		public ArenaReturnSpawn RestoredSpawn { get; private set; }
		/// <summary>The anchor of the record <see cref="Remove"/> last took down (the blast box of a crash load).</summary>
		public int LastAnchorX { get; private set; }
		public int LastAnchorY { get; private set; }
		public int LastStage { get; private set; }

		/// <summary>True while an arena stands: the match may use that stage's own spawn. The definitive spawn stays <see cref="FinalDestinationPlacement.FdRecord.SpawnAfterRemoval"/>.</summary>
		public bool MatchMayUseStageSpawn => ArenaSpawnRestore.MatchMayUseStageSpawn(Current != null);

		/// <summary>
		/// Builds the arena at the anchor (one at a time). <paramref name="prior"/> is the spawn to give back when it is removed
		/// (a valid bed, else the world start); the default records none (a caller that does not know, and every journal from before this).
		/// False when one already stands.
		/// </summary>
		public bool Place(IFdCells cells, FinalDestinationShape shape, int ax, int ay, long nowUnix, out int placed, ArenaReturnSpawn prior = default)
		{
			placed = 0;
			if (Current != null)
				return false;
			var record = FinalDestinationPlacement.FdRecord.For(shape, ax, ay, nowUnix);
			placed = FinalDestinationBuild.Place(cells, record);
			record.RememberReturn(prior);
			Current = record;
			return true;
		}

		/// <summary>The match is over (the anchor removed, another match, the world left): the cells come back, and <see cref="RestoredSpawn"/> is the spawn from before the arena. Idempotent.</summary>
		public int Remove(IFdCells cells, List<(int X, int Y)> restored = null)
		{
			if (Current == null)
				return 0;
			var record = Current;
			RestoredSpawn = record.SpawnAfterRemoval();
			LastAnchorX = record.AnchorX;
			LastAnchorY = record.AnchorY;
			LastStage = record.Stage;
			Current = null;
			return FinalDestinationBuild.Remove(cells, record, restored);
		}

		/// <summary>ModSystem.SaveWorldData: the journal while FD stands (null: nothing to save).</summary>
		public Dictionary<string, object> SaveFields() => Current?.ToFields();

		/// <summary>ModSystem.PreSaveAndQuit: before the world is saved, FD goes (so the saved world never holds it).</summary>
		public int PreSaveAndQuit(IFdCells cells, List<(int X, int Y)> restored = null) => Remove(cells, restored);

		/// <summary>ModSystem.OnWorldLoad (before LoadWorldData).</summary>
		public void OnWorldLoad()
		{
			_journal.OnWorldLoad();
			Current = null;
			RestoredSpawn = default;
			LastAnchorX = LastAnchorY = LastStage = 0;
		}

		/// <summary>ModSystem.LoadWorldData: the journal of this world (null fields: none).</summary>
		public void LoadFields(IReadOnlyDictionary<string, object> fields) => _journal.Load(FinalDestinationPlacement.FdRecord.FromFields(fields));

		/// <summary>ModSystem.PostWorldLoad: a FD left by a game that did not end its match is removed now (its cells written back).</summary>
		public int PostWorldLoad(IFdCells cells, List<(int X, int Y)> restored = null)
		{
			var loaded = _journal.PostWorldLoad();
			if (loaded == null)
				return 0;
			Current = loaded;
			return Remove(cells, restored);
		}

		/// <summary>ModSystem.OnWorldUnload: whatever still stands goes (the save already ran) and nothing pending leaks.</summary>
		public int OnWorldUnload(IFdCells cells)
		{
			int n = Remove(cells);
			_journal.OnWorldUnload();
			return n;
		}

		/// <summary>The mod unloads: forget everything (no world to write to).</summary>
		public void Forget()
		{
			Current = null;
			_journal.OnWorldUnload();
		}
	}

	/// <summary>
	/// hotfix-bossrush (item 5): the arena's own tiles left in a world without a record (older builds removed Final Destination in
	/// OnWorldUnload, after the save, and applied the journal before the tiles were loaded: the user's client.log of 2026-10-15
	/// 11:31-11:46 shows FD built at anchor (3351, 314) of "Witty Dream", saved, reloaded with no removal and saved again). Only this
	/// mod's arena tile types are ever touched (Final Destination's and the boss rush floor's: no item places them, nothing else
	/// does), and only their tile part is cleared, as a pickaxe leaves a cell (without the residue): the wall, the liquid, the wires
	/// and the actuator stay. Terraria-free.
	/// </summary>
	public static class ArenaSweep
	{
		/// <summary>The state an orphan arena tile's cell gets: tile, type, frames, actuation, half block, slope, the block's paint and coatings back to default; the rest kept.</summary>
		public static BossRush.ArenaFloor.CellState Cleared(in BossRush.ArenaFloor.CellState c)
		{
			BossRush.ArenaFloor.CellState r = c;
			r.HasTile = false; r.TileType = 0; r.TileFrameX = 0; r.TileFrameY = 0; r.TileFrameNumber = 0;
			r.IsActuated = false; r.IsHalfBlock = false; r.Slope = 0; r.TileColor = 0; r.IsTileInvisible = false; r.IsTileFullbright = false;
			return r;
		}

		/// <summary>Every cell of the world whose tile is an arena tile (<paramref name="isArenaTile"/>) is cleared; returns the cells.</summary>
		public static List<(int X, int Y)> Sweep(int width, int height, Func<int, int, bool> isArenaTile,
		                                         Func<int, int, BossRush.ArenaFloor.CellState> read, Action<int, int, BossRush.ArenaFloor.CellState> write)
		{
			var found = new List<(int X, int Y)>();
			for (int x = 0; x < width; x++)
				for (int y = 0; y < height; y++)
				{
					if (!isArenaTile(x, y))
						continue;
					write(x, y, Cleared(read(x, y)));
					found.Add((x, y));
				}
			return found;
		}
	}

	/// <summary>
	/// The spawn to give back when an arena is removed: a valid bed (<see cref="Bed"/>), else the world start. <see cref="Known"/> false is an
	/// older journal, which did not record one. Terraria-free. The player's saved position is a different thing (Player.SavePlayer writes
	/// <c>position</c>, and Save and Exit runs PreSaveAndQuit before that save): standing on the arena when it goes is what used to come back
	/// as the definitive spawn.
	/// </summary>
	public readonly struct ArenaReturnSpawn
	{
		public readonly bool Known, Bed;
		public readonly int X, Y;

		public ArenaReturnSpawn(bool known, bool bed, int x, int y)
		{
			Known = known;
			Bed = bed;
			X = x;
			Y = y;
		}

		/// <summary>A valid bed, else the world start. Both are known: the removal always has somewhere to send the player.</summary>
		public static ArenaReturnSpawn Remember(bool bedValid, int bedX, int bedY, int worldX, int worldY)
			=> bedValid && bedX >= 0 && bedY >= 0
				? new ArenaReturnSpawn(true, true, bedX, bedY)
				: new ArenaReturnSpawn(true, false, worldX, worldY);
	}

	/// <summary>What a removal does with the spawn recorded when the arena was built. Terraria-free; the world side applies <see cref="SpawnDecision"/>.</summary>
	public readonly struct SpawnDecision
	{
		public readonly ArenaReturnSpawn Spawn;
		public readonly bool Move;

		public SpawnDecision(ArenaReturnSpawn spawn, bool move)
		{
			Spawn = spawn;
			Move = move;
		}
	}

	/// <summary>
	/// g28: the arena's own spawn may be used for the match while it stands. Once it is removed (match end, leaving, Save and Exit, a crash's
	/// next load) the spawn is exactly the one recorded before it stood, and a player still standing in its blast box is moved there. A player
	/// who already left it is not. Terraria-free.
	/// </summary>
	public static class ArenaSpawnRestore
	{
		/// <summary>While an arena stands the match may use that stage's spawn points. False when none stands.</summary>
		public static bool MatchMayUseStageSpawn(bool arenaStands) => arenaStands;

		/// <summary>The spawn after the arena is gone: the recorded one, unchanged. An unknown record (an older journal) stays unknown.</summary>
		public static ArenaReturnSpawn AfterRemoval(ArenaReturnSpawn recorded) => recorded;

		/// <summary>
		/// The spawn for whoever enters a world after a crash: their own bed, else the world start (the recorded one when the journal has it).
		/// The journal's bed is not used: it belongs to the character that was playing, and it does not say which one that was.
		/// </summary>
		public static ArenaReturnSpawn ForEntering(ArenaReturnSpawn own, ArenaReturnSpawn journal)
			=> own.Bed || !journal.Known || journal.Bed ? own : journal;

		/// <summary>True when the tile lies in the stage's blast box (the player, or a spawn point, still points at the removed arena).</summary>
		public static bool InsideBlast(int tileX, int tileY, int anchorX, int anchorY, FinalDestinationShape stage)
		{
			var box = FinalDestinationPlacement.BlastBox(anchorX, anchorY, stage);
			return tileX >= box.Left && tileX <= box.Right && tileY >= box.Top && tileY <= box.Bottom;
		}

		/// <summary>
		/// <paramref name="feetInsideArena"/>: the player's feet tile is still in the blast box. The spawn point is always the recorded one.
		/// The player is moved only then, so a match end that already sent them home, or a crash that saved them somewhere else, stays put.
		/// </summary>
		public static SpawnDecision Decide(ArenaReturnSpawn recorded, bool feetInsideArena)
		{
			ArenaReturnSpawn spawn = AfterRemoval(recorded);
			bool move = spawn.Known && feetInsideArena;
			return new SpawnDecision(spawn, move);
		}
	}
}
