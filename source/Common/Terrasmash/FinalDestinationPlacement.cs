// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>What one world cell holds, as far as the arena rules care (Terraria-free; Main.tile maps to it).</summary>
	[Flags]
	public enum CellStuff : byte
	{
		Empty = 0,
		/// <summary>Any tile at all (solid, platform, furniture, plant...): HasTile.</summary>
		Tile = 1,
		/// <summary>A background wall: WallType != 0.</summary>
		Wall = 2,
		/// <summary>Water, honey or shimmer: LiquidAmount &gt; 0 and not lava.</summary>
		Water = 4,
		/// <summary>Lava: LiquidAmount &gt; 0 and LiquidType lava.</summary>
		Lava = 8,
		/// <summary>A SOLID tile (Main.tileSolid and not a platform): what blocks a fighter.</summary>
		Solid = 16,
		/// <summary>A one-way platform (TileID.Sets.Platforms or tileSolidTop).</summary>
		Platform = 32,
	}

	/// <summary>The world as the arena rules read it (Terraria: TerrasmashWorld; tests: synthetic grids).</summary>
	public interface IArenaWorld
	{
		int Width { get; }
		int Height { get; }
		/// <summary>Main.worldSurface: rows below it are underground.</summary>
		double Surface { get; }
		/// <summary>The ocean / beach biome of both edges: WorldGen.beachDistance (380) tiles from each side (WorldGen.oceanDepths).</summary>
		int BeachDistance { get; }
		CellStuff At(int x, int y);
		/// <summary>Main.Map.IsRevealed(x, y): the player's own map has seen this tile.</summary>
		bool Revealed(int x, int y);
	}

	/// <summary>Why an anchor (or Final Destination at it) cannot go somewhere, with what the screen says (English).</summary>
	public enum AnchorVerdict
	{
		Ok,
		OutOfWorld,
		/// <summary>Underground and not on the player's map yet: the map does not show it, so it cannot be chosen.</summary>
		NotExplored,
		/// <summary>A built stage (Final Destination or Big Battlefield): the blast-zone box touches the ocean / beach band of a world edge. A terrain anchor may sit there.</summary>
		Ocean,
		/// <summary>g66: not returned. A terrain anchor may sit in liquid. Final Destination and Big Battlefield refuse any liquid cell as <see cref="Blocked"/>. The sentence stays for this verdict.</summary>
		TooMuchWater,
		/// <summary>A built stage (Final Destination or Big Battlefield): something occupies its box (a tile, a wall or a liquid).</summary>
		Blocked,
		/// <summary>Final Destination: its deck row would lie below the surface line (FD is built in the sky).</summary>
		BelowSurface,
		/// <summary>U18, an anchor on the terrain: the ring is inside solid blocks (no open cell above the anchor's row).</summary>
		InsideBlocks,
		/// <summary>U18: a start spot of the four fighters is inside blocks, or in a pocket apart from the anchor's space.</summary>
		NoRoomForFour,
		/// <summary>U18: the anchor's space has (almost) nothing to stand on inside the blast zones.</summary>
		NoGround,
		/// <summary>U18: no fighter-sized way from the anchor's space to any blast zone (up, down, left or right).</summary>
		NoBlastZone,
		/// <summary>U18 (review R1): the ring is in open cells, but a fighter's 2 x 2 body does not fit there (a crack, a ledge).</summary>
		NoRoomAtRing,
		/// <summary>A built stage: its upper blast zone would be in or too near the ceiling the engine has at the top of the world (<see cref="WorldBorder"/>).</summary>
		TooHigh,
	}

	/// <summary>The result of checking a spot: the verdict, the blockers found (a sample) and the liquid count.</summary>
	public sealed class AnchorCheck
	{
		public AnchorVerdict Verdict;
		public int AnchorX, AnchorY;
		public int LiquidCells, BoxCells;
		/// <summary>Up to <see cref="FinalDestinationPlacement.MaxBlockersListed"/> blocking cells (x, y, what), for the screen to mark.</summary>
		public readonly List<(int X, int Y, CellStuff What)> Blockers = new();
		public int BlockerCount;

		/// <summary>U18: the space rule's measure of an anchor on the terrain (null with Final Destination, or when an earlier rule failed).</summary>
		public ArenaSpace.Report Space;

		public bool Ok => Verdict == AnchorVerdict.Ok;

		/// <summary>What the screen tells the player (English, visible). big-battlefield: <paramref name="stage"/> is the built stage's name.</summary>
		public string Message(bool createFd, string stage = "FINAL DESTINATION") => Verdict switch
		{
			AnchorVerdict.Ok => createFd ? $"{stage} FITS HERE" : "ARENA HERE",
			AnchorVerdict.OutOfWorld => "OUT OF THE WORLD",
			AnchorVerdict.NotExplored => "NOT ON YOUR MAP YET: EXPLORE IT FIRST",
			AnchorVerdict.Ocean => "NOT IN THE OCEAN",
			AnchorVerdict.TooMuchWater => $"TOO MUCH WATER HERE ({LiquidCells} LIQUID TILES IN THE ARENA)",
			AnchorVerdict.Blocked => $"NO ROOM FOR {stage}: {BlockerCount} TILE{(BlockerCount == 1 ? "" : "S")}, WALL{(BlockerCount == 1 ? "" : "S")} OR LIQUID IN THE WAY",
			AnchorVerdict.BelowSurface => $"{stage} GOES IN THE SKY: PICK A SPOT ABOVE THE SURFACE",
			AnchorVerdict.InsideBlocks => "NO ROOM HERE: THE RING IS INSIDE SOLID BLOCKS",
			AnchorVerdict.NoRoomForFour => $"NOT ENOUGH ROOM FOR 4 FIGHTERS: {BlockerCount} START SPOT{(BlockerCount == 1 ? "" : "S")} BLOCKED",
			AnchorVerdict.NoGround => "NO GROUND TO STAND ON INSIDE THE BLAST ZONES",
			AnchorVerdict.NoBlastZone => "NO OPEN WAY TO A BLAST ZONE: OPEN ONE UP, DOWN, LEFT OR RIGHT",
			AnchorVerdict.NoRoomAtRing => "NO ROOM HERE: A FIGHTER DOES NOT FIT AT THE RING",
			AnchorVerdict.TooHigh => "TOO CLOSE TO THE TOP OF THE WORLD: PICK A LOWER SPOT",
			_ => "",
		};
	}

	/// <summary>
	/// The space rule of "Create Final Destination here" and the validity of an arena anchor (docs/TERRASMASH_MODES.md):
	///  - FD NEVER replaces anything. It goes only where the WHOLE blast-zone box (109 x 73 tiles around the anchor,
	///    FinalDestinationShape.BlastBoxOffsets) is empty: no tile of any kind, no wall, no liquid. One cell short on any
	///    side is a refusal, with the cells in the way listed for the screen.
	///  - FD is built in the sky: the deck row must be above Main.worldSurface.
	///  - A built stage (Final Destination, Big Battlefield) may not touch the ocean: the box must stay out of the beach
	///    biome of each edge (WorldGen.beachDistance = 380 tiles, the rule WorldGen.oceanDepths uses). g66: a terrain anchor
	///    may. The beach band and the ocean are that same test. Only the world bounds remain for it: the blast box has to fit.
	///  - g66: an anchor on existing terrain is not refused for liquid (water, honey, shimmer or lava). A built stage still
	///    refuses every liquid cell as <see cref="AnchorVerdict.Blocked"/>. <see cref="MaxLiquidFraction"/> is the old terrain
	///    threshold (more than 8 % of the box, lava included); <see cref="AnchorVerdict.TooMuchWater"/> is no longer returned.
	///  - U18: an anchor on existing terrain also needs room for four fighters and one blast zone they can reach
	///    (<see cref="ArenaSpace"/>): a fighter's 2 x 2 body fits at the ring, the four start spots are in the same 2 x 2
	///    space as the ring, that space has ground and reaches one side of the box.
	///  - What the map lets you pick: the surface and the sky (every tile above worldSurface), plus the underground the
	///    player's own map has revealed (Main.Map.IsRevealed): the anchor tile must be revealed when it is below the surface.
	/// THIS FILE IS TERRARIA-FREE (the tests run it on synthetic worlds).
	/// </summary>
	public static class FinalDestinationPlacement
	{
		public const float MaxLiquidFraction = 0.08f;
		public const int MaxBlockersListed = 64;

		/// <summary>g66: false. Liquid does not refuse an anchor on the terrain (the old rule was more than <see cref="MaxLiquidFraction"/> of the box).</summary>
		private static bool TerrainLiquidRefused() => false;

		/// <summary>The blast-zone box of an anchor tile, inclusive tile coordinates. big-battlefield: <paramref name="stage"/>'s box (null: Final Destination's).</summary>
		public static (int Left, int Right, int Top, int Bottom) BlastBox(int ax, int ay, FinalDestinationShape stage = null)
		{
			var o = FinalDestinationShape.BlastBoxOffsets(stage);
			return (ax + o.Left, ax + o.Right, ay + o.Top, ay + o.Bottom);
		}

		public static bool InWorld(IArenaWorld w, int x, int y) => x >= 0 && y >= 0 && x < w.Width && y < w.Height;

		/// <summary>True when column x lies in the ocean / beach biome of an edge.</summary>
		public static bool IsOceanColumn(IArenaWorld w, int x) => x < w.BeachDistance || x > w.Width - w.BeachDistance;

		/// <summary>
		/// Checks an arena anchor at tile (ax, ay). With <paramref name="createFd"/> the full emptiness, ocean and sky rules
		/// of the built stage apply (Final Destination, or <paramref name="shape"/> for Big Battlefield). Without it the anchor
		/// sits on the terrain: the blast box must fit in the world, the anchor must be on the map, and the space rules apply.
		/// The ocean band and liquid do not refuse it. Never throws; a box partly outside the world is OutOfWorld.
		/// big-battlefield: a built stage needs ITS blast-zone box empty (<paramref name="shape"/>: Big Battlefield's is 129 x 79); an anchor
		/// on the terrain keeps Final Destination's box (the engine gets Final Destination's points there).
		/// </summary>
		public static AnchorCheck Check(IArenaWorld w, int ax, int ay, bool createFd, FinalDestinationShape shape = null)
		{
			var r = new AnchorCheck { AnchorX = ax, AnchorY = ay };
			var box = createFd ? BlastBox(ax, ay, shape) : BlastBox(ax, ay);
			r.BoxCells = (box.Right - box.Left + 1) * (box.Bottom - box.Top + 1);
			if (!InWorld(w, box.Left, box.Top) || !InWorld(w, box.Right, box.Bottom))
			{
				r.Verdict = AnchorVerdict.OutOfWorld;
				return r;
			}
			if (createFd && box.Top < WorldBorder.ArenaTopTiles)
			{
				r.Verdict = AnchorVerdict.TooHigh;
				return r;
			}
			if (ay >= w.Surface && !w.Revealed(ax, ay))
			{
				r.Verdict = AnchorVerdict.NotExplored;
				return r;
			}
			// g66: the ocean / beach band refuses a built stage only. A terrain anchor may sit in it.
			if (createFd && (IsOceanColumn(w, box.Left) || IsOceanColumn(w, box.Right)))
			{
				r.Verdict = AnchorVerdict.Ocean;
				return r;
			}
			if (createFd && ay >= w.Surface)
			{
				r.Verdict = AnchorVerdict.BelowSurface;
				return r;
			}
			int liquid = 0, blockers = 0;
			for (int y = box.Top; y <= box.Bottom; y++)
			for (int x = box.Left; x <= box.Right; x++)
			{
				CellStuff c = w.At(x, y);
				if ((c & (CellStuff.Water | CellStuff.Lava)) != 0)
					liquid++;
				if (createFd && c != CellStuff.Empty)
				{
					blockers++;
					if (r.Blockers.Count < MaxBlockersListed)
						r.Blockers.Add((x, y, c));
				}
			}
			r.LiquidCells = liquid;
			r.BlockerCount = blockers;
			if (createFd && blockers > 0)
			{
				r.Verdict = AnchorVerdict.Blocked;
				return r;
			}
			// g66: TooMuchWater is off for a terrain anchor. A built stage already returned Blocked for any liquid cell.
			if (!createFd && TerrainLiquidRefused() && liquid > MaxLiquidFraction * r.BoxCells)
			{
				r.Verdict = AnchorVerdict.TooMuchWater;
				return r;
			}
			if (!createFd)
			{
				// U18: room for four fighters and at least one blast zone they can be sent through (ArenaSpace).
				ArenaSpace.Report s = ArenaSpace.Measure(w, ax, ay);
				r.Space = s;
				if (!s.StartOpen || !s.AnchorFits)
				{
					r.Verdict = s.StartOpen ? AnchorVerdict.NoRoomAtRing : AnchorVerdict.InsideBlocks;
					r.BlockerCount = 1;
					r.Blockers.Add((ax, ay - 1, w.At(ax, ay - 1)));
					return r;
				}
				if (s.BlockedSpawns.Count > 0)
				{
					r.Verdict = AnchorVerdict.NoRoomForFour;
					r.BlockerCount = s.BlockedSpawns.Count;
					foreach (var (bx, by) in s.BlockedSpawns)
						r.Blockers.Add((bx, by, InWorld(w, bx, by) ? w.At(bx, by) : CellStuff.Solid));
					return r;
				}
				if (s.FloorCells < ArenaSpace.MinFloorTiles)
				{
					r.Verdict = AnchorVerdict.NoGround;
					return r;
				}
				if (s.Reachable == ArenaSpace.Side.None)
				{
					r.Verdict = AnchorVerdict.NoBlastZone;
					return r;
				}
			}
			r.Verdict = AnchorVerdict.Ok;
			return r;
		}

		/// <summary>
		/// Where Final Destination fits, for the map's highlight: a prefix sum of "occupied" cells over the rows above
		/// the surface (plus the box's depth below it), so any box is answered in O(1). Built once when the stage select
		/// opens (a large world: 8400 x ~700 cells, under 100 ms).
		/// </summary>
		public sealed class FitMap
		{
			private readonly int _w, _h, _y0;
			private readonly int[] _sum;   // (w + 1) x (h + 1)
			private readonly IArenaWorld _world;
			private readonly FinalDestinationShape _stage;

			public int RowsFrom => _y0;
			public int RowsTo => _y0 + _h;

			/// <summary>big-battlefield: <paramref name="stage"/> is the stage whose box must fit (null: Final Destination).</summary>
			public FitMap(IArenaWorld world, FinalDestinationShape stage = null)
			{
				_world = world;
				_stage = stage;
				var o = FinalDestinationShape.BlastBoxOffsets(stage);
				_y0 = 0;
				int yEnd = Math.Min(world.Height, (int)Math.Ceiling(world.Surface) + o.Bottom + 1);
				_w = world.Width;
				_h = Math.Max(0, yEnd - _y0);
				_sum = new int[(_w + 1) * (_h + 1)];
				for (int y = 0; y < _h; y++)
				{
					int rowAcc = 0;
					for (int x = 0; x < _w; x++)
					{
						rowAcc += world.At(x, _y0 + y) != CellStuff.Empty ? 1 : 0;
						_sum[(y + 1) * (_w + 1) + x + 1] = _sum[y * (_w + 1) + x + 1] + rowAcc;
					}
				}
			}

			/// <summary>Occupied cells in the inclusive rectangle; int.MaxValue if it leaves the covered rows.</summary>
			public int Occupied(int left, int top, int right, int bottom)
			{
				int t = top - _y0, b = bottom - _y0;
				if (left < 0 || top < 0 || right >= _w || b >= _h || t < 0 || left > right || t > b)
					return int.MaxValue;
				int S(int x, int y) => _sum[y * (_w + 1) + x];
				return S(right + 1, b + 1) - S(left, b + 1) - S(right + 1, t) + S(left, t);
			}

			/// <summary>True when the built stage fits with its anchor at (ax, ay): empty box, deck above the surface, not in the ocean. The terrain choice does not call this.</summary>
			public bool Fits(int ax, int ay)
			{
				if (ay >= _world.Surface)
					return false;
				var box = BlastBox(ax, ay, _stage);
				if (box.Top < WorldBorder.ArenaTopTiles)
					return false;
				if (IsOceanColumn(_world, box.Left) || IsOceanColumn(_world, box.Right))
					return false;
				return Occupied(box.Left, box.Top, box.Right, box.Bottom) == 0;
			}
		}

		/// <summary>
		/// The record of a Final Destination this mod built, kept with the world so that a game closed mid-match removes
		/// it at the next load (docs/TERRASMASH_MODES.md): FD is only ever our own tiles, so removing is deleting them.
		/// hotfix-bossrush (item 5): version 2 also keeps the cells of the footprint that were not default before FD went in
		/// (<see cref="SavedCells"/>: a residual tile type or frame, a wire, an actuator, a paint, a coating...), so the removal writes each
		/// cell back exactly (<see cref="FinalDestinationBuild"/>); a version 1 record (older builds) restores the default.
		/// big-battlefield: version 3 is a record WITH platforms (Big Battlefield): <see cref="Stage"/> and <see cref="PlatformTiles"/>, whose
		/// tiles are part of <see cref="Tiles"/> (built, kept, removed and written back like the deck's). A Final Destination record stays
		/// version 2, so the builds before this one still read it.
		/// g28: the same versions also keep the spawn from before the arena (<see cref="SpawnKind"/>, <see cref="ReturnX"/>, <see cref="ReturnY"/>).
		/// The keys are optional, so a journal from before this still removes the tiles and simply has no spawn to give back. The version does
		/// not change: an older build that only knows 2 and 3 still accepts the record and still removes the arena.
		/// </summary>
		public sealed class FdRecord
		{
			public const int CurrentVersion = 2;
			/// <summary>big-battlefield: the version of a record with platforms.</summary>
			public const int PlatformsVersion = 3;
			public int Version = CurrentVersion;
			public int AnchorX, AnchorY;
			/// <summary>FinalDestinationShape.RasterHash of the shape that was built (its rows), so the removal uses the same footprint.</summary>
			public string RasterHash = "";
			public int[] RowHalfTiles = Array.Empty<int>();
			public long PlacedUnixSeconds;
			/// <summary>big-battlefield: the stage built ((int)ArenaStage; 0 = Final Destination, also for records of older builds).</summary>
			public int Stage;
			/// <summary>big-battlefield (version 3): the platforms, (left dx, right dx, dy) triplets relative to the anchor; empty without platforms.</summary>
			public int[] PlatformTiles = Array.Empty<int>();
			/// <summary>
			/// Version 2: every footprint cell that was not default before the build, with its whole state, packed by
			/// FinalDestinationBuild (<see cref="PackedInts"/> ints per cell: x, y, the 14 flags as bits, the 13 numbers). Empty: every
			/// cell was default (and a version 1 record has none).
			/// </summary>
			public int[] SavedCells = Array.Empty<int>();

			/// <summary>g28: no spawn was recorded (a journal from before this, or a place that did not know one).</summary>
			public const int SpawnNone = 0;
			/// <summary>g28: the spawn to give back is the player's bed (<see cref="ReturnX"/>, <see cref="ReturnY"/> are SpawnX, SpawnY).</summary>
			public const int SpawnBed = 1;
			/// <summary>g28: no valid bed; the spawn to give back is the world start (Main.spawnTileX / spawnTileY).</summary>
			public const int SpawnWorld = 2;
			/// <summary>g28: <see cref="SpawnNone"/>, <see cref="SpawnBed"/> or <see cref="SpawnWorld"/>.</summary>
			public int SpawnKind;
			/// <summary>g28: the bed tile, or the world-start tile, recorded when the arena was built.</summary>
			public int ReturnX, ReturnY;

			/// <summary>Ints per saved cell.</summary>
			public const int PackedInts = 16;

			public bool IsValid => (Version == 1 || Version == CurrentVersion || Version == PlatformsVersion) && RowHalfTiles != null && RowHalfTiles.Length > 0 && AnchorX >= 0 && AnchorY >= 0
			                       && SavedCells != null && SavedCells.Length % PackedInts == 0
			                       && PlatformTiles != null && PlatformTiles.Length % 3 == 0 && (PlatformTiles.Length > 0) == (Version == PlatformsVersion) && PlatformsValid();

			/// <summary>big-battlefield: each platform is a run of columns above the deck row (never over the deck or the hull).</summary>
			private bool PlatformsValid()
			{
				for (int p = 0; p + 2 < PlatformTiles.Length; p += 3)
					if (PlatformTiles[p] > PlatformTiles[p + 1] || PlatformTiles[p + 2] >= 0)
						return false;
				return true;
			}

			/// <summary>Every tile the record covers (world tiles): the deck and hull rows, then (big-battlefield) the platforms.</summary>
			public IEnumerable<(int X, int Y)> Tiles()
			{
				for (int r = 0; r < RowHalfTiles.Length; r++)
					for (int dx = -RowHalfTiles[r]; dx <= RowHalfTiles[r]; dx++)
						yield return (AnchorX + dx, AnchorY + r);
				for (int p = 0; p + 2 < PlatformTiles.Length; p += 3)
					for (int dx = PlatformTiles[p]; dx <= PlatformTiles[p + 1]; dx++)
						yield return (AnchorX + dx, AnchorY + PlatformTiles[p + 2]);
			}

			/// <summary>big-battlefield: the world tile is one of the record's platform tiles (the builder puts the platform tile there, not the deck's block).</summary>
			public bool IsPlatformTile(int x, int y)
			{
				for (int p = 0; p + 2 < PlatformTiles.Length; p += 3)
					if (y == AnchorY + PlatformTiles[p + 2] && x >= AnchorX + PlatformTiles[p] && x <= AnchorX + PlatformTiles[p + 1])
						return true;
				return false;
			}

			public static FdRecord For(FinalDestinationShape shape, int ax, int ay, long nowUnix)
			{
				int[] platforms = shape.PlatformTriplets();
				return new()
				{
					Version = platforms.Length > 0 ? PlatformsVersion : CurrentVersion, AnchorX = ax, AnchorY = ay, RasterHash = shape.RasterHash,
					RowHalfTiles = (int[])shape.RowHalfTiles.Clone(), PlacedUnixSeconds = nowUnix, Stage = (int)shape.Stage, PlatformTiles = platforms,
				};
			}

			/// <summary>g28: keep the spawn from before the arena. Unknown (<see cref="ArenaReturnSpawn.Known"/> false) records none.</summary>
			public void RememberReturn(ArenaReturnSpawn prior)
			{
				if (!prior.Known)
				{
					SpawnKind = SpawnNone;
					ReturnX = ReturnY = 0;
					return;
				}
				SpawnKind = prior.Bed ? SpawnBed : SpawnWorld;
				ReturnX = prior.X;
				ReturnY = prior.Y;
			}

			/// <summary>g28: the spawn once this arena is gone. Unknown when <see cref="SpawnKind"/> is <see cref="SpawnNone"/>.</summary>
			public ArenaReturnSpawn SpawnAfterRemoval()
			{
				ArenaReturnSpawn recorded = SpawnKind == SpawnBed ? new ArenaReturnSpawn(true, true, ReturnX, ReturnY)
					: SpawnKind == SpawnWorld ? new ArenaReturnSpawn(true, false, ReturnX, ReturnY)
					: default;
				return ArenaSpawnRestore.AfterRemoval(recorded);
			}

			/// <summary>A flat dictionary (the world tag's fields), so the Terraria side and the tests serialise it the same way.</summary>
			public Dictionary<string, object> ToFields() => new()
			{
				["version"] = Version,
				["anchorX"] = AnchorX,
				["anchorY"] = AnchorY,
				["raster"] = RasterHash,
				["rows"] = (int[])RowHalfTiles.Clone(),
				["placed"] = PlacedUnixSeconds,
				["saved"] = (int[])SavedCells.Clone(),
				["stage"] = Stage,                                 // big-battlefield: older builds ignore both keys
				["platforms"] = (int[])PlatformTiles.Clone(),
				["spawnKind"] = SpawnKind,                         // g28: older builds ignore the spawn; a missing key is SpawnNone
				["spawnX"] = ReturnX,
				["spawnY"] = ReturnY,
			};

			public static FdRecord FromFields(IReadOnlyDictionary<string, object> f)
			{
				if (f == null)
					return null;
				try
				{
					var r = new FdRecord
					{
						Version = Convert.ToInt32(f["version"]),
						AnchorX = Convert.ToInt32(f["anchorX"]),
						AnchorY = Convert.ToInt32(f["anchorY"]),
						RasterHash = f.TryGetValue("raster", out object h) ? (h as string ?? "") : "",
						RowHalfTiles = f["rows"] is int[] rows ? (int[])rows.Clone() : Array.Empty<int>(),
						PlacedUnixSeconds = f.TryGetValue("placed", out object p) ? Convert.ToInt64(p) : 0,
					};
					// version 2: the cells that were not default (a damaged list fails IsValid: never a guess)
					if (f.TryGetValue("saved", out object sv) && sv is int[] saved)
						r.SavedCells = (int[])saved.Clone();
					// big-battlefield (version 3): the stage and its platforms (a version 3 record without them fails IsValid)
					if (f.TryGetValue("stage", out object st))
						r.Stage = Convert.ToInt32(st);
					if (f.TryGetValue("platforms", out object pl) && pl is int[] platforms)
						r.PlatformTiles = (int[])platforms.Clone();
					// g28: the spawn from before the arena. A missing or foreign value leaves SpawnNone (the tiles are still removed).
					if (f.TryGetValue("spawnKind", out object sk) && sk is int ski)
						r.SpawnKind = ski;
					if (f.TryGetValue("spawnX", out object sx) && sx is int sxi)
						r.ReturnX = sxi;
					if (f.TryGetValue("spawnY", out object sy) && sy is int syi)
						r.ReturnY = syi;
					return r.IsValid ? r : null;
				}
				catch (Exception)
				{
					return null;
				}
			}
		}

		/// <summary>
		/// The world as the NEXT original-mode match will find it while a Final Destination of the match in progress still
		/// stands (play-test round M4): a new confirmed arena ends that match, and its FD goes first, so the stage select
		/// must not count FD's own tiles. A cell of the standing footprint that still holds our tile reads as empty of tiles;
		/// its wall or liquid, and anything else in the world, stay as they are. <paramref name="isOurTile"/> says whether
		/// the cell holds this mod's Final Destination tile (the Terraria side asks Main.tile; tests use a set).
		/// </summary>
		public sealed class WithoutStandingFd : IArenaWorld
		{
			private readonly IArenaWorld _world;
			private readonly HashSet<(int, int)> _ours = new();

			public WithoutStandingFd(IArenaWorld world, FdRecord standing, Func<int, int, bool> isOurTile)
			{
				_world = world;
				if (standing != null && isOurTile != null)
					foreach (var (x, y) in standing.Tiles())
						if (InWorld(world, x, y) && isOurTile(x, y))
							_ours.Add((x, y));
			}

			/// <summary>How many of the standing FD's tiles are hidden.</summary>
			public int Hidden => _ours.Count;

			public int Width => _world.Width;
			public int Height => _world.Height;
			public double Surface => _world.Surface;
			public int BeachDistance => _world.BeachDistance;
			public bool Revealed(int x, int y) => _world.Revealed(x, y);

			public CellStuff At(int x, int y)
			{
				CellStuff c = _world.At(x, y);
				return _ours.Contains((x, y)) ? c & ~(CellStuff.Tile | CellStuff.Solid | CellStuff.Platform) : c;
			}
		}

		/// <summary>
		/// The cells a build must touch: the footprint of <paramref name="shape"/> at the anchor. Pure; the Terraria side
		/// writes the tile type into them and the test world records them.
		/// </summary>
		public static List<(int X, int Y)> FootprintTiles(FinalDestinationShape shape, int ax, int ay)
		{
			var list = new List<(int, int)>(shape.FootprintCount);
			foreach (var (dx, dy) in shape.FootprintOffsets())
				list.Add((ax + dx, ay + dy));
			return list;
		}
	}
}
