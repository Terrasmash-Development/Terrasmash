// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>Why a spot cannot take the respawn platform (for the log).</summary>
	public enum SpawnSpotVerdict
	{
		Ok,
		OutOfWorld,
		NoFloor,
		NarrowLedge,
		BodyBlocked,
		PlatformBlocked,
		DeepWater,
		LavaNearby,
		Enclosed,
	}

	/// <summary>Where a respawn spot came from (for the log; see <see cref="SafeSpawnFinder.PickRespawn"/>).</summary>
	public enum RespawnSource
	{
		/// <summary>The bed's own feet tile passed the rules.</summary>
		Bed,
		/// <summary>The nearest safe spot to the bed.</summary>
		NearBed,
		/// <summary>The world spawn's own feet tile passed the rules.</summary>
		WorldSpawn,
		/// <summary>The nearest safe spot to the world spawn.</summary>
		NearWorldSpawn,
		/// <summary>Nothing safe within MaxRadius of either: vanilla's own placement at the world spawn (no tile is ever cleared).</summary>
		WorldSpawnUnsafe,
	}

	/// <summary>
	/// A safe spot for TERRASMASH!'s instant respawn, near the player's own spawn point (docs/TERRASMASH_MODES.md).
	/// The preferred spot is what Terraria's own respawn uses (<see cref="PickRespawn"/>; tModLoader IL of Player.Spawn):
	/// the bed if the player set one in this world and Player.CheckSpawn still accepts it, else the world spawn
	/// (Main.spawnTileX / spawnTileY). Player.FindSpawn alone gives -1 / -1 without a bed: the fallback is Spawn's, not
	/// FindSpawn's. The player chose it and expects to come back there; a bed inside a sealed
	/// house is still fine as long as the room passes the rules below. From there the finder walks outward in rings
	/// (Chebyshev distance, nearest Euclidean first inside a ring) up to <see cref="MaxRadius"/> tiles and returns the
	/// first FEET tile that passes:
	///  1. floor: the three tiles under the feet (x-1..x+1, y+1) are solid or platforms (a 2-wide ledge is refused);
	///  2. body room: the fighter's box, 3 wide x 5 tall above the floor, has no solid tile;
	///  3. platform/body/descent room: five columns, from the floor to BodyHeight tiles above Melee's platform
	///     (45 u, <see cref="PlatformClearTiles"/> tiles, not the old 8), contain no tiles or liquids. A low ceiling
	///     moves the search to a nearby opening instead of clipping the body;
	///  4. no lava in the surrounding seven columns, from the elevated body's top through the floor;
	///  5. not enclosed: the open cells reachable from the feet inside a 25 x 25 window number at least
	///     <see cref="MinOpenCells"/> (a sealed 3 x 5 pocket has 15: refused; a small house of 8 x 5 has 40: fine).
	/// THIS FILE IS TERRARIA-FREE (the tests run it on synthetic worlds: spawn inside blocks, a sealed cave, under water,
	/// next to lava, a narrow ledge).
	/// </summary>
	public static class SafeSpawnFinder
	{
		public const int MaxRadius = 80;
		public const int BodyWidth = 3, BodyHeight = 5;
		/// <summary>The old respawn platform, 8 tiles. <see cref="PlatformPixel"/> still names it. The air check does not.</summary>
		public const int PlatformLiftTiles = 8;
		/// <summary>Tiles of Melee's 45 u platform: ceil(45 * 3.5 / 16) = 10. The body stands above that, not above the old 8.</summary>
		public static int PlatformClearTiles => (int)Math.Ceiling(SpawnHeight.PlatformUnits * MeleeUnits.ToPixels / 16f);
		/// <summary>Air from the floor through the body on that platform: the 45 u tiles plus <see cref="BodyHeight"/>.</summary>
		public static int ClearanceHeight => PlatformClearTiles + BodyHeight;
		public const int MinOpenCells = 40;
		public const int FloodWindow = 12;

		/// <summary>The feet tile Terraria's Player.Spawn gives for a spawn point (SpawnX, SpawnY): the player stands ON row SpawnY.</summary>
		public static (int X, int Y) FeetTileOfSpawn(int spawnX, int spawnY) => (spawnX, spawnY - 1);

		/// <summary>
		/// The respawn feet tile with vanilla's choice of spawn point (tModLoader IL, Player.Spawn IL_00A6..IL_0227): FindSpawn,
		/// then CheckSpawn (a bed that is gone, obstructed or no longer in a valid room is dropped: SpawnX = SpawnY = -1),
		/// then the bed if it is left, else the world spawn (Main.spawnTileX / spawnTileY, set by world generation on the
		/// first solid tile from the top near the middle, and saved with the world). <paramref name="bedValid"/> is
		/// "SpawnX/Y &gt;= 0 and CheckSpawn passed" (the caller asks Terraria). Then the nearest safe spot within
		/// <see cref="MaxRadius"/>: of the bed first, else of the world spawn. If neither has one, vanilla's own placement at
		/// the world spawn (<see cref="VanillaWorldSpawnFeet"/>: never Spawn_ForceClearArea, which deletes tiles), kept
		/// inside the world. Never off-world (the installed code teleported to pixel (-8, -16) without a bed).
		/// </summary>
		public static (int X, int Y) PickRespawn(IArenaWorld w, bool bedValid, int bedX, int bedY, int worldSpawnX, int worldSpawnY,
		                                         out RespawnSource source, out int tested, out SpawnSpotVerdict preferredVerdict)
		{
			tested = 0;
			preferredVerdict = SpawnSpotVerdict.OutOfWorld;
			if (bedValid && bedX >= 0 && bedY >= 0)
			{
				var (bx, by) = FeetTileOfSpawn(bedX, bedY);
				var spot = Find(w, bx, by, out int t, out preferredVerdict);
				tested += t;
				if (spot != null)
				{
					source = spot.Value.X == bx && spot.Value.Y == by ? RespawnSource.Bed : RespawnSource.NearBed;
					return spot.Value;
				}
			}
			var (wx, wy) = FeetTileOfSpawn(worldSpawnX, worldSpawnY);
			var ws = Find(w, wx, wy, out int t2, out SpawnSpotVerdict worldVerdict);
			tested += t2;
			if (!bedValid)
				preferredVerdict = worldVerdict;
			if (ws != null)
			{
				source = ws.Value.X == wx && ws.Value.Y == wy ? RespawnSource.WorldSpawn : RespawnSource.NearWorldSpawn;
				return ws.Value;
			}
			source = RespawnSource.WorldSpawnUnsafe;
			return VanillaWorldSpawnFeet(w, worldSpawnX, worldSpawnY);
		}

		/// <summary>
		/// The feet tile vanilla's respawn uses at the world spawn, without its tile clearing (tModLoader IL,
		/// Player.Spawn_GetPositionAtWorldSpawn / Spawn_IsAreaAValidWorldSpawn / Spawn_DescendFromDefaultSpace): if the 3 x 3
		/// cells above the floor tile (x-1..x+1, y-3..y-1) hold no solid tile and no liquid, descend up to 50 rows to the
		/// first floor (solid or platform) under x-1..x+1; else look up to 30 rows higher for such an area. Clamped inside
		/// the world (the finder's margins), so a broken spawnTileY can never send the player off the map.
		/// </summary>
		public static (int X, int Y) VanillaWorldSpawnFeet(IArenaWorld w, int floorX, int floorY)
		{
			floorX = Math.Clamp(floorX, 3, Math.Max(3, w.Width - 4));
			floorY = Math.Clamp(floorY, ClearanceHeight, Math.Max(ClearanceHeight, w.Height - 2));
			bool AreaOk(int x, int y)
			{
				for (int i = x - 1; i <= x + 1; i++)
				for (int j = y - 3; j < y; j++)
					if ((w.At(i, j) & (CellStuff.Solid | CellStuff.Water | CellStuff.Lava)) != 0)
						return false;
				return true;
			}
			if (AreaOk(floorX, floorY))
			{
				for (int i = 0; i < 50; i++)
				{
					bool floor = false;
					for (int dx = -1; dx <= 1 && !floor; dx++)
						floor = Floor(w, floorX + dx, floorY + i);
					if (floor)
					{
						floorY += i;
						break;
					}
				}
			}
			else
			{
				for (int i = 0; i < 30; i++)
					if (AreaOk(floorX, floorY - i))
					{
						floorY -= i;
						break;
					}
			}
			floorY = Math.Clamp(floorY, ClearanceHeight, Math.Max(ClearanceHeight, w.Height - 2));
			return FeetTileOfSpawn(floorX, floorY);
		}

		/// <summary>The world pixel of a feet tile: the tile's middle, its bottom edge.</summary>
		public static (float X, float Y) FeetPixel(int feetX, int feetY) => (feetX * 16f + 8f, (feetY + 1) * 16f);

		/// <summary>The respawn platform's pixel: PlatformLiftTiles above the feet.</summary>
		public static (float X, float Y) PlatformPixel(int feetX, int feetY) => (feetX * 16f + 8f, (feetY + 1 - PlatformLiftTiles) * 16f);

		private static bool Solid(IArenaWorld w, int x, int y) => (w.At(x, y) & CellStuff.Solid) != 0;

		private static bool Floor(IArenaWorld w, int x, int y) => (w.At(x, y) & (CellStuff.Solid | CellStuff.Platform)) != 0;

		/// <summary>Checks one feet tile against the five rules.</summary>
		public static SpawnSpotVerdict Check(IArenaWorld w, int x, int y)
		{
			if (x - 3 < 0 || x + 3 >= w.Width || y - ClearanceHeight + 1 < 0 || y + 1 >= w.Height)
				return SpawnSpotVerdict.OutOfWorld;
			if (!Floor(w, x, y + 1))
				return SpawnSpotVerdict.NoFloor;
			if (!Floor(w, x - 1, y + 1) || !Floor(w, x + 1, y + 1))
				return SpawnSpotVerdict.NarrowLedge;
			for (int dy = -(BodyHeight - 1); dy <= 0; dy++)
			for (int dx = -1; dx <= 1; dx++)
				if (Solid(w, x + dx, y + dy))
					return SpawnSpotVerdict.BodyBlocked;
			// Clear both the elevated fighter and its full descent corridor to the floor.
			for (int dy = -ClearanceHeight + 1; dy <= 0; dy++)
			for (int dx = -2; dx <= 2; dx++)
				if ((w.At(x + dx, y + dy) & (CellStuff.Tile | CellStuff.Solid | CellStuff.Platform | CellStuff.Water | CellStuff.Lava)) != 0)
					return SpawnSpotVerdict.PlatformBlocked;
			if ((w.At(x, y) & CellStuff.Water) != 0 && (w.At(x, y - 1) & CellStuff.Water) != 0)
				return SpawnSpotVerdict.DeepWater;
			for (int dy = -ClearanceHeight + 1; dy <= 1; dy++)
			for (int dx = -3; dx <= 3; dx++)
				if ((w.At(x + dx, y + dy) & CellStuff.Lava) != 0)
					return SpawnSpotVerdict.LavaNearby;
			if (OpenCellsReachable(w, x, y, FloodWindow, MinOpenCells) < MinOpenCells)
				return SpawnSpotVerdict.Enclosed;
			return SpawnSpotVerdict.Ok;
		}

		/// <summary>Open (non-solid) cells reachable from (x, y) by 4-neighbour steps inside the window, stopping once <paramref name="enough"/> are counted.</summary>
		public static int OpenCellsReachable(IArenaWorld w, int x, int y, int window, int enough)
		{
			if (Solid(w, x, y))
				return 0;
			int side = 2 * window + 1;
			var seen = new bool[side * side];
			var stack = new Stack<(int, int)>();
			stack.Push((x, y));
			seen[window * side + window] = true;
			int count = 0;
			while (stack.Count > 0)
			{
				var (cx, cy) = stack.Pop();
				count++;
				if (count >= enough)
					return count;
				foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
				{
					int nx = cx + dx, ny = cy + dy;
					int lx = nx - x + window, ly = ny - y + window;
					if (lx < 0 || ly < 0 || lx >= side || ly >= side || seen[ly * side + lx])
						continue;
					seen[ly * side + lx] = true;
					if (nx < 0 || ny < 0 || nx >= w.Width || ny >= w.Height || Solid(w, nx, ny))
						continue;
					stack.Push((nx, ny));
				}
			}
			return count;
		}

		/// <summary>Resumable nearest-first search. Each advance checks at most its caller's candidate budget.</summary>
		public sealed class Search
		{
			private readonly IEnumerator<(int X, int Y)> _candidates;
			public readonly int X, Y;
			public bool Done { get; private set; }
			public (int X, int Y)? Spot { get; private set; }
			public Search(int x, int y) { X = x; Y = y; _candidates = Candidates(x, y).GetEnumerator(); }
			public void Advance(IArenaWorld world, ref int budget, Func<int, int, bool> accepts = null)
			{
				while (!Done && budget > 0)
				{
					if (!_candidates.MoveNext()) { Done = true; break; }
					budget--;
					var p = _candidates.Current;
					if ((accepts == null || accepts(p.X, p.Y)) && Check(world, p.X, p.Y) == SpawnSpotVerdict.Ok)
					{ Spot = p; Done = true; }
				}
			}
		}

		private static IEnumerable<(int X, int Y)> Candidates(int preferredX, int preferredY)
		{
			yield return (preferredX, preferredY);
			var ring = new List<(int X, int Y, int D2)>();
			for (int r = 1; r <= MaxRadius; r++)
			{
				ring.Clear();
				for (int dx = -r; dx <= r; dx++)
				{
					ring.Add((preferredX + dx, preferredY - r, dx * dx + r * r));
					ring.Add((preferredX + dx, preferredY + r, dx * dx + r * r));
				}
				for (int dy = -r + 1; dy <= r - 1; dy++)
				{
					ring.Add((preferredX - r, preferredY + dy, r * r + dy * dy));
					ring.Add((preferredX + r, preferredY + dy, r * r + dy * dy));
				}
				ring.Sort((a, b) => a.D2 != b.D2 ? a.D2.CompareTo(b.D2) : a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
				foreach (var p in ring) yield return (p.X, p.Y);
			}
		}

		/// <summary>
		/// The nearest safe feet tile to the preferred feet tile (the spawn's), or null within <see cref="MaxRadius"/>.
		/// <paramref name="tested"/> receives how many spots were checked (diagnostics).
		/// </summary>
		public static (int X, int Y)? Find(IArenaWorld w, int preferredX, int preferredY, out int tested, out SpawnSpotVerdict preferredVerdict)
		{
			tested = 0;
			preferredVerdict = Check(w, preferredX, preferredY);
			tested++;
			if (preferredVerdict == SpawnSpotVerdict.Ok)
				return (preferredX, preferredY);
			bool first = true;
			foreach (var (x, y) in Candidates(preferredX, preferredY))
			{
				if (first) { first = false; continue; } // The preferred tile was checked above.
				tested++;
				if (Check(w, x, y) == SpawnSpotVerdict.Ok) return (x, y);
			}
			return null;
		}
	}
}
