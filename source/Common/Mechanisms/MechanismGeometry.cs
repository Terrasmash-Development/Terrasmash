// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Mechanisms
{
	/// <summary>The mechanisms a fighter can toggle with the left face button (design section 2). Plates are stepped on, never pressed.</summary>
	public enum MechanismKind : byte
	{
		None,
		/// <summary>Lever, TileID 132: 2 x 2, on/off.</summary>
		Lever,
		/// <summary>Switch, TileID 136: 1 x 1, on/off.</summary>
		Switch,
		/// <summary>Timer, TileID 144 (every interval): 1 x 1, on/off.</summary>
		Timer,
		/// <summary>Detonator, TileID 411: 2 x 2, only while its plunger is up (frameX &lt; 36, Player.TileInteractionsUse).</summary>
		Detonator,
	}

	/// <summary>One tile as the reach test reads it. Out of the world is default (inactive, not in world).</summary>
	public struct MechanismTile
	{
		public bool InWorld, Active;
		public int Type, FrameX, FrameY;

		/// <summary>The tile stops the line to the mechanism (active, solid, not a platform, not actuated).</summary>
		public bool Blocks;
	}

	public interface IMechanismGrid
	{
		MechanismTile Read(int x, int y);
	}

	/// <summary>The one mechanism a fighter would toggle: the whole object, its origin tile (where HitSwitch is called) and size in tiles.</summary>
	public struct MechanismTarget
	{
		public bool Valid;
		public MechanismKind Kind;
		public int X, Y, W, H;
		public float DistSq;

		public bool SameObject(in MechanismTarget o) => Valid && o.Valid && X == o.X && Y == o.Y && Kind == o.Kind;

		public override string ToString() => Valid ? $"{Kind} at ({X},{Y}) {W}x{H}, {MathF.Sqrt(DistSq):0.#} px" : "none";
	}

	/// <summary>
	/// traps-switches, design section 1: reach, multitile normalisation and selection. Reach is 48 px (three tiles) from the centre of a
	/// stable 20 x 42 body standing on the fighter's feet to the nearest point of the mechanism's WHOLE rectangle, never the character's size,
	/// weapons, animation or the cursor, with a clear line to that point (the target's own tiles may end it). Several in reach: the smallest
	/// squared distance, then the origin's X, then its Y. The four pieces of a lever or a detonator are one object. The prompt and the press
	/// use the same <see cref="Find"/>. A fixed window around the body, no allocation. Terraria-free; the tests drive it.
	/// </summary>
	public static class MechanismGeometry
	{
		public const int TilePx = 16;
		public const float ReachPx = 48f;   // mg-reach
		public const int BodyWidth = 20, BodyHeight = 42;

		public const int TileLever = 132, TileSwitch = 136, TileTimer = 144, TileDetonator = 411;

		public static MechanismKind KindOf(int type) => type switch
		{
			TileLever => MechanismKind.Lever,
			TileSwitch => MechanismKind.Switch,
			TileTimer => MechanismKind.Timer,
			TileDetonator => MechanismKind.Detonator,
			_ => MechanismKind.None,
		};

		public static int TypeOf(MechanismKind k) => k switch
		{
			MechanismKind.Lever => TileLever,
			MechanismKind.Switch => TileSwitch,
			MechanismKind.Timer => TileTimer,
			MechanismKind.Detonator => TileDetonator,
			_ => -1,
		};

		/// <summary>
		/// The object a piece belongs to. Lever and detonator: Wiring.HitSwitch's own arithmetic (-(frameX / 18) % 4, +2 below -1; -frameY / 18),
		/// so the pieces at frame columns 0 / 2 are a left half and 1 / 3 a right half, whether the object is on or off. Switch and timer: the tile.
		/// </summary>
		public static void Normalise(MechanismKind k, int x, int y, int frameX, int frameY, out int ox, out int oy, out int w, out int h)
		{
			if (k == MechanismKind.Lever || k == MechanismKind.Detonator)
			{
				int col = frameX / 18 % 4 % 2;   // mg-col
				ox = x - col;
				oy = y - frameY / 18;   // mg-row
				w = h = 2;
				return;
			}
			ox = x;
			oy = y;
			w = h = 1;
		}

		/// <summary>The detonator only while its plunger is up (TileInteractionsUse: frameX &lt; 36); the others always.</summary>
		public static bool Available(MechanismKind k, int frameX) => k != MechanismKind.Detonator || frameX < 36;   // mg-detonator

		/// <summary>The centre of the stable 20 x 42 body standing on the feet.</summary>
		public static void BodyCenter(float feetX, float feetY, out float cx, out float cy)
		{
			cx = feetX;
			cy = feetY - BodyHeight * 0.5f;
		}

		/// <summary>The squared distance from (cx, cy) to the nearest point of the rectangle of tiles, and that point.</summary>
		public static float DistSq(float cx, float cy, int tx, int ty, int tw, int th, out float px, out float py)
		{
			float l = tx * TilePx, t = ty * TilePx, r = (tx + tw) * TilePx, b = (ty + th) * TilePx;
			px = Math.Clamp(cx, l, r);
			py = Math.Clamp(cy, t, b);
			float dx = px - cx, dy = py - cy;
			return dx * dx + dy * dy;
		}

		/// <summary>
		/// A clear line from the body centre to the nearest point of the target: every tile the segment crosses, after the one the centre is
		/// in, is either one of the target's tiles (the line arrived) or a tile that does not block. Out of the world blocks.
		/// </summary>
		public static bool ClearLine(IMechanismGrid g, float cx, float cy, int tx, int ty, int tw, int th)
		{
			DistSq(cx, cy, tx, ty, tw, th, out float ex, out float ey);
			// The end point inside the target's tiles (the far edges of a rectangle belong to the next tile).
			ex = Math.Min(ex, (tx + tw) * TilePx - 0.01f);
			ey = Math.Min(ey, (ty + th) * TilePx - 0.01f);
			int x = (int)MathF.Floor(cx / TilePx), y = (int)MathF.Floor(cy / TilePx);
			int endX = (int)MathF.Floor(ex / TilePx), endY = (int)MathF.Floor(ey / TilePx);
			float dx = ex - cx, dy = ey - cy;
			int sx = dx > 0 ? 1 : dx < 0 ? -1 : 0, sy = dy > 0 ? 1 : dy < 0 ? -1 : 0;
			float tDeltaX = sx != 0 ? TilePx / MathF.Abs(dx) : float.PositiveInfinity;
			float tDeltaY = sy != 0 ? TilePx / MathF.Abs(dy) : float.PositiveInfinity;
			float tMaxX = sx > 0 ? ((x + 1) * TilePx - cx) / dx : sx < 0 ? (x * TilePx - cx) / dx : float.PositiveInfinity;
			float tMaxY = sy > 0 ? ((y + 1) * TilePx - cy) / dy : sy < 0 ? (y * TilePx - cy) / dy : float.PositiveInfinity;
			bool first = true;
			for (int guard = 0; guard < 64; guard++)
			{
				if (x >= tx && x < tx + tw && y >= ty && y < ty + th)
					return true;   // mg-arrived: the target's own tile ends the line
				if (!first)
				{
					MechanismTile t = g.Read(x, y);
					if (!t.InWorld || t.Blocks)
						return false;   // mg-blocked
				}
				first = false;
				if (x == endX && y == endY)
					return true;
				if (tMaxX < tMaxY)
				{
					tMaxX += tDeltaX;
					x += sx;
				}
				else
				{
					tMaxY += tDeltaY;
					y += sy;
				}
			}
			return false;
		}

		/// <summary>True when (d, x, y) sorts before the best so far: distance, then the origin's X, then its Y.</summary>
		public static bool Better(float d, int x, int y, in MechanismTarget best)
		{
			if (!best.Valid)
				return true;
			if (d != best.DistSq)
				return d < best.DistSq;   // mg-nearest
			if (x != best.X)
				return x < best.X;   // mg-tie
			return y < best.Y;
		}

		/// <summary>The one mechanism the fighter standing on these feet would toggle, or an invalid target.</summary>
		public static MechanismTarget Find(IMechanismGrid g, float feetX, float feetY)
		{
			var best = default(MechanismTarget);
			if (g == null || float.IsNaN(feetX) || float.IsNaN(feetY))
				return best;
			BodyCenter(feetX, feetY, out float cx, out float cy);
			float r2 = ReachPx * ReachPx;
			// The tiles the reach circle's box touches; one more on the low sides, whose right / bottom edge may lie exactly at the reach.
			int x0 = (int)MathF.Floor((cx - ReachPx) / TilePx) - 1, x1 = (int)MathF.Floor((cx + ReachPx) / TilePx);
			int y0 = (int)MathF.Floor((cy - ReachPx) / TilePx) - 1, y1 = (int)MathF.Floor((cy + ReachPx) / TilePx);
			for (int x = x0; x <= x1; x++)
				for (int y = y0; y <= y1; y++)
				{
					MechanismTile t = g.Read(x, y);
					if (!t.InWorld || !t.Active)
						continue;
					MechanismKind k = KindOf(t.Type);
					if (k == MechanismKind.None || !Available(k, t.FrameX))
						continue;
					Normalise(k, x, y, t.FrameX, t.FrameY, out int ox, out int oy, out int w, out int h);
					if (ox != x || oy != y)
					{
						// A piece: its origin must be the same object, or the frames are not a whole lever / detonator.
						MechanismTile o = g.Read(ox, oy);
						if (!o.InWorld || !o.Active || o.Type != t.Type)
							continue;
					}
					float d = DistSq(cx, cy, ox, oy, w, h, out _, out _);
					if (d > r2)
						continue;   // mg-inreach
					if (!Better(d, ox, oy, best))
						continue;   // the other pieces of the object already chosen land here too
					if (!ClearLine(g, cx, cy, ox, oy, w, h))
						continue;
					best = new MechanismTarget { Valid = true, Kind = k, X = ox, Y = oy, W = w, H = h, DistSq = d };
				}
			return best;
		}
	}
}
