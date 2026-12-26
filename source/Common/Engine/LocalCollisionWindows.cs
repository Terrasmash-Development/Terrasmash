// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.CompilerServices;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>One tile window per fighter, deduplicated; distant terrain is trimmed before any fighter's feet.</summary>
	public static class LocalCollisionWindows
	{
		public const int MaxSampledTiles = 4 * 120 * 68;
		public const int MaxBoundingTiles = 4 * 1024 * 1024;
		/// <summary>
		/// Grok review of the Nana fix: the union WITH partners is built only inside a box of this many cells. The cells between the rings are
		/// walked too (TileCollision.Build covers the whole rectangle), so a Nana thousands of tiles away under the 4 M cap would cost
		/// tens of milliseconds on the game thread at every re-centre. 250 000 is a little over the largest box measured in the tests
		/// (620 x 268 = 166 160 cells, 8 ms); beyond it the partner is left out and the mains' own window is built, as for a Nana that does not fit.
		/// </summary>
		public const int MaxPartnerBoundingTiles = 250_000;
		/// <summary>Half width of the smallest ring: the 8 x 8 tiles around a fighter's feet (its supporting floor), never trimmed.</summary>
		public const int MinRadius = 4;
		/// <summary>Tiles of one <see cref="MinRadius"/> ring: a partner's support, allowed on top of <see cref="MaxSampledTiles"/>.</summary>
		public const int SupportTiles = 2 * MinRadius * 2 * MinRadius;
		private sealed class Coverage { public bool[,] Mask; }
		private static readonly ConditionalWeakTable<CollisionMesh, Coverage> Masks = new();
		public static bool IsUnion(CollisionMesh mesh) => Masks.TryGetValue(mesh, out _);

		public static bool Contains(CollisionMesh m, int x, int y, int margin)
		{
			if (!Masks.TryGetValue(m, out var c))
				return margin == 0 ? x >= m.TileX && x < m.TileX + m.Width && y >= m.TileY && y < m.TileY + m.Height
					: TileCollision.InsideWithMargin(x, y, m.TileX, m.TileY, m.Width, m.Height);
			for (int i = x - margin; i <= x + margin; i++)
			for (int j = y - margin; j <= y + margin; j++)
				if (i < m.TileX || j < m.TileY || i >= m.TileX + m.Width || j >= m.TileY + m.Height || !c.Mask[i - m.TileX, j - m.TileY])
					return false;
			return true;
		}

		public static bool SameAsWorld(CollisionMesh m, Func<int, int, TileCell> sample)
		{
			Masks.TryGetValue(m, out var c);
			for (int i = 0; i < m.Width; i++)
			for (int j = 0; j < m.Height; j++)
				if ((c == null || c.Mask[i, j]) && m.Grid[i, j] != sample(m.TileX + i, m.TileY + j)) return false;
			return true;
		}

		/// <summary>
		/// Nana fix (2026-10-22): whether a slot's partner fighter (NativeNana.ReadStateSub sub 1, the Ice Climbers' Nana) gets
		/// collision: she exists, her position is finite, and she is not dead or asleep (ActionState 0..11, Dead* / Sleep: the
		/// rule TileCollisionStreaming applies to the CPU dummies).
		/// </summary>
		public static bool CoversPartner(int exists, int actionState, float x, float y)
			=> exists != 0 && float.IsFinite(x) && float.IsFinite(y) && !(actionState >= 0 && actionState <= 11);

		public static CollisionMesh Build((int X, int Y)[] fighters, Func<int, int, TileCell> sample,
			int originX, int originY, out string why)
			=> Build(fighters, Array.Empty<(int X, int Y)>(), sample, originX, originY, out why);

		/// <summary>
		/// Nana fix (2026-10-22): the slots' fighters (<paramref name="mains"/>) and their partners (<paramref name="partners"/>,
		/// the Ice Climbers' Nana) in one union, the mains first. At each ring size the partners get the same ring, then only
		/// their 8 x 8 support (allowed on top of the tile cap, <see cref="SupportTiles"/> each), before the mains' rings shrink.
		/// Null when not even that fits (a partner too far for the bounding cap, terrain past the mesh caps): the caller then
		/// builds the mains alone, so a partner never costs a main its floor. Without partners: exactly the mains' union.
		/// <paramref name="leadX"/> / <paramref name="leadY"/> (tiles, the streamer's LeadFrames ahead of slot 0's motion): with partners, the
		/// first main's ring (the local fighter) is centred that far ahead, clamped at each ring size so the fighter keeps the margin the
		/// rectangular window keeps (Grok review: with a Nana alive Popo's ring lost the lead a lone Popo's window has).
		/// </summary>
		public static CollisionMesh Build((int X, int Y)[] mains, (int X, int Y)[] partners, Func<int, int, TileCell> sample,
			int originX, int originY, out string why, int leadX = 0, int leadY = 0)
		{
			why = null;
			// Nearest-first rectangular rings, shared equally by all ports. The final 8x8 neighbourhood is never trimmed.
			for (int radius = 60; radius >= MinRadius; radius = radius == MinRadius ? 0 : Math.Max(MinRadius, radius / 2))
			{
				CollisionMesh m = TryRings(mains, partners, radius, radius, sample, originX, originY, ref why, leadX, leadY);
				if (m == null && partners.Length > 0 && radius > MinRadius)
					m = TryRings(mains, partners, radius, MinRadius, sample, originX, originY, ref why, leadX, leadY);
				if (m != null)
					return m;
			}
			return null; // Keep the installed mesh rather than sacrificing a port's supporting terrain.
		}

		/// <summary>Half height of a ring of half width <paramref name="radius"/>: the 120 x 68 window's proportions, at least 4.</summary>
		private static int HalfHeight(int radius) => Math.Max(MinRadius, radius * 34 / 60);

		/// <summary>
		/// How far ahead (tiles) a ring may be centred on a fighter: the lead is clamped so the fighter keeps, on that axis, the margin of
		/// the rectangular window of the same size (<paramref name="margin"/>, TileCollision.WindowMarginX / Y) and at least the streamer's
		/// 3 tiles, so the lead never trims the fighter's 8 x 8 support. <paramref name="half"/> is the ring's half size on the axis.
		/// </summary>
		public static int ClampLead(int lead, int half, int margin)
		{
			int m = Math.Max(3, margin);
			return Math.Clamp(lead, Math.Min(0, m - half + 1), Math.Max(0, half - m));
		}

		/// <summary>One attempt: the mains' rings of half width <paramref name="radius"/> and the partners' of <paramref name="partnerRadius"/>.</summary>
		private static CollisionMesh TryRings((int X, int Y)[] mains, (int X, int Y)[] partners, int radius, int partnerRadius,
			Func<int, int, TileCell> sample, int originX, int originY, ref string why, int leadX = 0, int leadY = 0)
		{
			// The local fighter's ring (the first main) leads, with partners only: without them the union is exactly the old one.
			int dx = 0, dy = 0;
			if (partners.Length > 0 && mains.Length > 0)
			{
				int ry0 = HalfHeight(radius);
				dx = ClampLead(leadX, radius, TileCollision.WindowMarginX(2 * radius));
				dy = ClampLead(leadY, ry0, TileCollision.WindowMarginY(2 * ry0));
			}
			int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
			void Bounds((int X, int Y)[] fs, int rx, bool lead)
			{
				int ry = HalfHeight(rx);
				for (int i = 0; i < fs.Length; i++)
				{
					int cx = fs[i].X + (lead && i == 0 ? dx : 0), cy = fs[i].Y + (lead && i == 0 ? dy : 0);
					x0 = Math.Min(x0, cx - rx); y0 = Math.Min(y0, cy - ry); x1 = Math.Max(x1, cx + rx - 1); y1 = Math.Max(y1, cy + ry - 1);
				}
			}
			Bounds(mains, radius, true);
			Bounds(partners, partnerRadius, false);
			int w = x1 - x0 + 1, h = y1 - y0 + 1;
			if ((long)w * h > MaxBoundingTiles) { why = "local fighter union exceeds bounding tile cap"; return null; }
			if (partners.Length > 0 && (long)w * h > MaxPartnerBoundingTiles) { why = $"local fighter union with partners exceeds the {MaxPartnerBoundingTiles} cell box cap ({w} x {h})"; return null; }
			var grid = new TileCell[w, h]; var mask = new bool[w, h]; int count = 0;
			void Mark((int X, int Y)[] fs, int rx, bool lead)
			{
				int ry = HalfHeight(rx);
				for (int i = 0; i < fs.Length; i++)
				{
					int cx = fs[i].X + (lead && i == 0 ? dx : 0), cy = fs[i].Y + (lead && i == 0 ? dy : 0);
					for (int x = cx - rx; x < cx + rx; x++)
					for (int y = cy - ry; y < cy + ry; y++)
						if (!mask[x - x0, y - y0]) { mask[x - x0, y - y0] = true; count++; }
				}
			}
			Mark(mains, radius, true);
			Mark(partners, partnerRadius, false);
			if (count > MaxSampledTiles + partners.Length * SupportTiles) { why = "local fighter union exceeds the sampled tile cap"; return null; }
			for (int i = 0; i < w; i++)
			for (int j = 0; j < h; j++)
				if (mask[i, j]) grid[i, j] = sample(x0 + i, y0 + j);
			CollisionMesh m = TileCollision.Build(grid, x0, y0, originX, originY, out why);
			if (m == null) return null;
			Masks.Add(m, new Coverage { Mask = mask });
			return m;
		}
	}
}
