// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// Where P2-P4 stand when the fast anchor is placed. P1 is not in the result: the in-place creation already keeps
	/// those feet. Removing the anchor does not gather (<see cref="Gathers"/>). Terraria-free: the host samples the world.
	/// A spot is accepted only when the whole body fits: <see cref="BodyWidth"/> by <see cref="BodyHeight"/> tiles of air
	/// (a platform overhead is air you can pass), the floor under that width is a real floor, nothing in the box is a
	/// solid or a lava/liquid hazard, and the body plus that floor sit inside the blast-zone box. The floor may be a
	/// full solid, a platform top, a half block or a down slope. A ceiling slope is not a floor. The stand point is the
	/// top of that floor tile, so the body never enters the solid part of a slope or a half block.
	/// The search stays within <see cref="SearchRadius"/> tiles of P1. No spot is <see cref="Spot.Found"/> false;
	/// <see cref="TryStand"/> then keeps the slot's current position and never an unvalidated spawn.
	/// Remote players are not gathered, and Terrasmash CPU ports stay closed (AnchorGatherHost, CpuDummies).
	/// </summary>
	public static class AnchorGather
	{
		/// <summary>Tiles between P1 and the first other, and between two others. P2 to the right, P3 to the left, P4 further right.</summary>
		public const int SpreadTiles = 2; // ag-spread

		/// <summary>How far from P1 a gathered fighter may be asked to stand.</summary>
		public const int SearchRadius = 16;

		/// <summary>
		/// Conservative body, the same 3 x 5 box SafeSpawnFinder uses for every fighter (no per-fighter tile box exists;
		/// 2 x 3 would clip that one). Odd width, centred on the feet tile. The feet tile is the bottom row.
		/// </summary>
		public const int BodyWidth = 3; // ag-width

		/// <summary>Tiles of air above the floor, including the feet tile. A lower ceiling does not fit.</summary>
		public const int BodyHeight = 5; // ag-body

		public enum Cell : byte
		{
			Air = 0,
			Solid = 1,
			Lava = 2,
			Hole = 3,
			Platform = 4,
			/// <summary>Bottom half solid. Its top surface is a floor; the body stays above the tile.</summary>
			Half = 5,
			/// <summary>Walkable diagonal, solid below it (TileCell.SlopeDownLeft).</summary>
			SlopeDownLeft = 6,
			/// <summary>Walkable diagonal, solid below it (TileCell.SlopeDownRight).</summary>
			SlopeDownRight = 7,
			/// <summary>Ceiling diagonal, solid above it. Not a floor.</summary>
			SlopeUpLeft = 8,
			/// <summary>Ceiling diagonal, solid above it. Not a floor.</summary>
			SlopeUpRight = 9,
			/// <summary>Water, honey or shimmer. A hazard in the body, and not a floor.</summary>
			Liquid = 10,
		}

		/// <summary>Inclusive tile box. Y grows down, as Terraria's tiles do.</summary>
		public readonly struct Box
		{
			public readonly int Left, Top, Right, Bottom;

			public Box(int left, int top, int right, int bottom)
			{
				Left = left;
				Top = top;
				Right = right;
				Bottom = bottom;
			}

			public bool Contains(int x, int y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
		}

		public readonly struct Spot
		{
			public readonly int X, Y;
			public readonly bool Found;

			public Spot(int x, int y, bool found)
			{
				X = x;
				Y = y;
				Found = found;
			}
		}

		/// <summary>Only placing the fast anchor gathers. Removing it, a match start, a KO and Boss Rush do not.</summary>
		public static bool Gathers(SpawnPlacement.Reason reason) => reason == SpawnPlacement.Reason.AnchorPlaced; // ag-place

		/// <summary>Horizontal preference for other 0, 1 and 2: right, left, further right, by <see cref="SpreadTiles"/>.</summary>
		public static int PreferDx(int index) => index switch
		{
			0 => SpreadTiles,
			1 => -SpreadTiles,
			_ => SpreadTiles * 2,
		};

		/// <summary>
		/// Up to three spots next to P1's feet tile. <paramref name="others"/> outside 0..3 is clamped.
		/// <paramref name="cell"/> is the world at a tile. A missing callback gathers nobody.
		/// A result with <see cref="Spot.Found"/> false has no validated place: the caller keeps the slot's current position.
		/// </summary>
		public static Spot[] Place(int p1x, int p1y, int others, Func<int, int, Cell> cell, Box blast)
		{
			if (others < 0)
				others = 0;
			if (others > 3)
				others = 3;
			var taken = new List<(int X, int Y)> { (p1x, p1y) };
			var result = new Spot[others];
			if (cell == null)
				return result;
			for (int i = 0; i < others; i++)
			{
				int preferX = p1x + PreferDx(i);
				if (Safe(preferX, p1y, cell, blast, taken))
				{
					result[i] = new Spot(preferX, p1y, true);
					taken.Add((preferX, p1y));
				}
				else if (Search(p1x, p1y, preferX, cell, blast, taken, out int x, out int y))
				{
					result[i] = new Spot(x, y, true);
					taken.Add((x, y));
				}
			}
			return result;
		}

		/// <summary>
		/// Where one extra slot stands once <see cref="Place"/> has answered.
		/// A found spot is that spot. No found spot, and the slot already has a position: stay there (it was already
		/// valid). No found spot and no current position: false, and the outputs are not a place to create. The caller
		/// must not fall back to a stage point or a fresh spawn that this search did not accept.
		/// </summary>
		public static bool TryStand(bool found, float spotX, float spotY, float spotFacing,
			bool hasCurrent, float currentX, float currentY, float currentFacing,
			out float x, out float y, out float facing, out bool stayed)
		{
			if (found)
			{
				x = spotX;
				y = spotY;
				facing = spotFacing;
				stayed = false;
				return true;
			}
			if (hasCurrent) // ag-stay
			{
				x = currentX;
				y = currentY;
				facing = currentFacing;
				stayed = true;
				return true;
			}
			x = 0f;
			y = 0f;
			facing = 1f;
			stayed = false;
			return false;
		}

		static bool Search(int p1x, int p1y, int preferX, Func<int, int, Cell> cell, Box blast, List<(int X, int Y)> taken, out int x, out int y)
		{
			x = 0;
			y = 0;
			int best = int.MaxValue;
			bool any = false;
			for (int dy = -SearchRadius; dy <= SearchRadius; dy++)
			for (int dx = -SearchRadius; dx <= SearchRadius; dx++)
			{
				int cx = p1x + dx, cy = p1y + dy;
				if (!Safe(cx, cy, cell, blast, taken))
					continue;
				int score = (dx * dx + dy * dy) * 100000 + Math.Abs(cx - preferX) * 1000 + Math.Abs(dy) * 10 + (cx < p1x ? 1 : 0);
				if (score >= best)
					continue;
				best = score;
				x = cx;
				y = cy;
				any = true;
			}
			return any;
		}

		/// <summary>The body and the floor under it are inside the blast, clear, and standing on a real floor.</summary>
		static bool Safe(int x, int y, Func<int, int, Cell> cell, Box blast, List<(int X, int Y)> taken)
		{
			if (!Fits(x, y, blast))
				return false;
			if (!Apart(x, y, taken))
				return false;
			int half = BodyWidth / 2;
			for (int dx = -half; dx <= half; dx++)
			{
				for (int dy = -(BodyHeight - 1); dy <= 0; dy++)
					if (!BodyClear(cell(x + dx, y + dy)))
						return false;
				if (!GoodFloor(cell(x + dx, y + 1)))
					return false;
			}
			return true;
		}

		/// <summary>Every tile of the body, and the floor row under it, is inside the blast box.</summary>
		static bool Fits(int x, int y, Box blast)
		{
			int half = BodyWidth / 2;
			for (int dx = -half; dx <= half; dx++)
			for (int dy = -(BodyHeight - 1); dy <= 1; dy++)
				if (!blast.Contains(x + dx, y + dy))
					return false;
			return true;
		}

		/// <summary>Air, or a platform the body can pass. A solid, a slope, a half block, a hole, lava or another liquid does not fit.</summary>
		static bool BodyClear(Cell c)
		{
			if (c == Cell.Lava || c == Cell.Liquid)
				return false; // ag-hazard
			if (c == Cell.Solid || c == Cell.Half || c == Cell.Hole
				|| c == Cell.SlopeDownLeft || c == Cell.SlopeDownRight
				|| c == Cell.SlopeUpLeft || c == Cell.SlopeUpRight)
				return false;
			return c == Cell.Air || c == Cell.Platform;
		}

		/// <summary>Lava, another liquid, a hole and a ceiling slope are never a floor. Air is not a floor either: that column is a pit.</summary>
		static bool GoodFloor(Cell c)
		{
			if (c == Cell.Lava) return false; // ag-lava
			if (c == Cell.Liquid) return false;
			if (c == Cell.Hole) return false; // ag-hole
			return c == Cell.Solid || c == Cell.Platform || c == Cell.Half
				|| c == Cell.SlopeDownLeft || c == Cell.SlopeDownRight;
		}

		static bool Apart(int x, int y, List<(int X, int Y)> taken)
		{
			foreach (var t in taken)
			{
				if (x == t.X && y == t.Y)
					return false;
				if (Math.Max(Math.Abs(x - t.X), Math.Abs(y - t.Y)) < SpreadTiles) // ag-spread
					return false;
			}
			return true;
		}
	}
}
