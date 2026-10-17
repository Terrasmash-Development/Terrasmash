// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// U18: the space rule of an arena anchor on the terrain (the stage select with "Create Final Destination here" off). The
	/// user's rule: like Final Destination's placement there must be room, but not as strict (a cave the player dug, or a
	/// vanilla cave as it is, is a valid arena). Everything is measured on ONE graph, the places a fighter's body fits: a
	/// <see cref="PassTiles"/> x <see cref="PassTiles"/> block of open cells, moving one tile at a time (review R1 finding 4: a
	/// one-tile crack never joins two spaces, a one-column pocket never holds a fighter):
	///  - the ring is not inside solid blocks: the cell right above the anchor's row (where the fighters stand) is open, and a
	///    body fits there (<see cref="Report.AnchorFits"/>);
	///  - room for 4 fighters: each of Final Destination's four start spots (FinalDestinationShape.SpawnUnits, the points the
	///    engine creates P1..P4 at, CpuDummyRules.StageSpawn), lifted out of a rise of the floor of at most
	///    <see cref="MaxLiftTiles"/> tiles like the engine does (CollisionMesh.LiftOutOfSolid, straight up), holds a body whose
	///    place belongs to the SAME body component as the anchor's: the four and the ring share one space they can fight in;
	///  - ground: at least <see cref="MinFloorTiles"/> cells of that space stand on a solid tile or a platform;
	///  - at least ONE blast zone that space reaches: one of its body places touches a side of the blast-zone box (up, down,
	///    left or right), so the fighters can be sent through it again and again.
	/// Everything is measured inside the blast-zone box only (109 x 73 tiles): at most ~8000 cells, about a millisecond.
	/// Liquids, walls and platforms are open space (platforms are one-way floors). THIS FILE IS TERRARIA-FREE.
	/// </summary>
	public static class ArenaSpace
	{
		/// <summary>The most a start spot may be lifted out of a solid (a rise of the floor) before it counts as inside a wall.</summary>
		public const int MaxLiftTiles = 4;

		/// <summary>The height of a fighter's body at a start spot, in tiles (the start spot markers' height; = <see cref="PassTiles"/>).</summary>
		public const int BodyTiles = PassTiles;

		/// <summary>Cells of the open space that stand on ground: room for four fighters two tiles wide.</summary>
		public const int MinFloorTiles = 8;

		/// <summary>A fighter's body, and so the width and height of every passage (tiles; the user approved 2 x 2).</summary>
		public const int PassTiles = 2;

		[Flags]
		public enum Side
		{
			None = 0,
			Top = 1,
			Bottom = 2,
			Left = 4,
			Right = 8,
		}

		/// <summary>What <see cref="Measure"/> found around one anchor.</summary>
		public sealed class Report
		{
			/// <summary>The cell above the anchor's row is open (false: the ring is inside solid blocks).</summary>
			public bool StartOpen;

			/// <summary>A fighter's body fits on the anchor (a 2 x 2 open block covering the cell above its row).</summary>
			public bool AnchorFits;

			/// <summary>Cells covered by the body places connected to the anchor's (the space the fighters share).</summary>
			public int RegionCells;

			/// <summary>Cells of that space with ground (solid or platform) right under them.</summary>
			public int FloorCells;

			/// <summary>The start spots (feet tile, before any lift) with no body place in the anchor's space, in P1..P4 order.</summary>
			public readonly List<(int X, int Y)> BlockedSpawns = new();

			/// <summary>The blast-zone sides the anchor's space reaches.</summary>
			public Side Reachable;

			public bool Ok => StartOpen && AnchorFits && BlockedSpawns.Count == 0 && FloorCells >= MinFloorTiles && Reachable != Side.None;
		}

		/// <summary>The tile holding the feet of Final Destination's start spot (ux, uy) units for the anchor tile (ax, ay).</summary>
		public static (int X, int Y) SpawnFeetTile(int ax, int ay, float ux, float uy)
		{
			var (apx, apy) = FinalDestinationShape.AnchorPixel(ax, ay);
			float px = apx + ux * MeleeUnits.ToPixels, py = apy - uy * MeleeUnits.ToPixels;
			// The feet stand on the bottom edge of their tile: a point just above it.
			return ((int)Math.Floor(px / 16f), (int)Math.Floor((py - 0.5f) / 16f));
		}

		/// <summary>The sides' names for the log ("UP, LEFT").</summary>
		public static string Names(Side s)
		{
			if (s == Side.None)
				return "none";
			var l = new List<string>(4);
			if ((s & Side.Top) != 0) l.Add("UP");
			if ((s & Side.Bottom) != 0) l.Add("DOWN");
			if ((s & Side.Left) != 0) l.Add("LEFT");
			if ((s & Side.Right) != 0) l.Add("RIGHT");
			return string.Join(", ", l);
		}

		/// <summary>
		/// Measures the open space around the anchor tile (ax, ay) inside its blast-zone box. The box must lie inside the
		/// world (FinalDestinationPlacement.Check tests that first). Never throws.
		/// </summary>
		public static Report Measure(IArenaWorld w, int ax, int ay)
		{
			var r = new Report();
			var box = FinalDestinationPlacement.BlastBox(ax, ay);
			int bw = box.Right - box.Left + 1, bh = box.Bottom - box.Top + 1;
			if (bw <= 0 || bh <= 0)
				return r;
			// One read of the world per cell: open (not solid) inside the box, ground (solid or platform) one row further down.
			var open = new bool[bw * bh];
			var ground = new bool[bw * (bh + 1)];
			for (int y = 0; y <= bh; y++)
			for (int x = 0; x < bw; x++)
			{
				int wx = box.Left + x, wy = box.Top + y;
				CellStuff c = FinalDestinationPlacement.InWorld(w, wx, wy) ? w.At(wx, wy) : CellStuff.Solid | CellStuff.Tile;
				ground[y * bw + x] = (c & (CellStuff.Solid | CellStuff.Platform)) != 0;
				if (y < bh)
					open[y * bw + x] = (c & CellStuff.Solid) == 0;
			}
			bool In(int x, int y) => x >= box.Left && x <= box.Right && y >= box.Top && y <= box.Bottom;
			bool Open(int x, int y) => In(x, y) && open[(y - box.Top) * bw + (x - box.Left)];
			int n = PassTiles;
			// A body place is named by its top-left tile: the n x n block from there is open.
			bool Fits(int x, int y)
			{
				for (int dy = 0; dy < n; dy++)
				for (int dx = 0; dx < n; dx++)
					if (!Open(x + dx, y + dy))
						return false;
				return true;
			}

			// 1. The ring: the cell above the anchor's row, and the body places that cover it.
			int sx = ax, sy = ay - 1;
			r.StartOpen = Open(sx, sy);
			if (!r.StartOpen)
				return r;
			var seeds = new List<(int X, int Y)>();
			for (int dy = 0; dy < n; dy++)
			for (int dx = 0; dx < n; dx++)
				if (In(sx - dx, sy - dy) && Fits(sx - dx, sy - dy))
					seeds.Add((sx - dx, sy - dy));
			r.AnchorFits = seeds.Count > 0;
			if (!r.AnchorFits)
				return r;

			// Bodies covering the ring may only overlap diagonally: that does not connect their components.
			// Evaluate each distinct component independently; never pool spawns, ground or exits between them.
			var visited = new bool[bw * bh];
			Report best = null;
			foreach (var seed in seeds)
			{
				if (visited[(seed.Y - box.Top) * bw + (seed.X - box.Left)])
					continue;
				r = new Report { StartOpen = true, AnchorFits = true };
				// 2. One component: body places reachable from this ring position, the cells they cover and the sides.
				var place = new bool[bw * bh];
				var covered = new bool[bw * bh];
				var queue = new Queue<(int X, int Y)>();
				Enter(seed.X, seed.Y);
				while (queue.Count > 0)
				{
					var (x, y) = queue.Dequeue();
					if (x == box.Left) r.Reachable |= Side.Left;
					if (x + n - 1 == box.Right) r.Reachable |= Side.Right;
					if (y == box.Top) r.Reachable |= Side.Top;
					if (y + n - 1 == box.Bottom) r.Reachable |= Side.Bottom;
					for (int dy = 0; dy < n; dy++)
					for (int dx = 0; dx < n; dx++)
						covered[(y + dy - box.Top) * bw + (x + dx - box.Left)] = true;
					Enter(x + 1, y); Enter(x - 1, y); Enter(x, y + 1); Enter(x, y - 1);
				}
				void Enter(int x, int y)
				{
					if (!In(x, y) || !Fits(x, y))
						return;
					int i = (y - box.Top) * bw + (x - box.Left);
					if (place[i])
						return;
					place[i] = true;
					visited[i] = true;
					queue.Enqueue((x, y));
				}
				bool PlaceInSpace(int x, int y) => In(x, y) && place[(y - box.Top) * bw + (x - box.Left)];
				for (int i = 0; i < covered.Length; i++)
				{
					if (!covered[i])
						continue;
					r.RegionCells++;
					if (ground[i + bw])
						r.FloorCells++;
				}

				// 3. Room for four: every start spot, lifted out of a rise of the floor like the engine does, holds a body (the feet
				// cell and the one above it, with the column to its left or to its right) in the anchor's space.
				foreach (var (ux, uy) in FinalDestinationShape.SpawnUnits)
				{
					var (fx, fy) = SpawnFeetTile(ax, ay, ux, uy);
					int y = fy, lifted = 0;
					while (In(fx, y) && !Open(fx, y) && lifted < MaxLiftTiles)
					{
						y--;
						lifted++;
					}
					bool ok = false;
					for (int dx = 0; dx < n && !ok; dx++)
						ok = PlaceInSpace(fx - dx, y - (n - 1));
					if (!ok)
						r.BlockedSpawns.Add((fx, fy));
				}
				if (r.Ok)
					return r;
				// On failure show one component's diagnostics, preferring the one with more start spots.
				if (best == null || r.BlockedSpawns.Count < best.BlockedSpawns.Count
					|| (r.BlockedSpawns.Count == best.BlockedSpawns.Count && r.FloorCells > best.FloorCells))
					best = r;
			}
			return best;
		}
	}
}
