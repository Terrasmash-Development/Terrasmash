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

		public static CollisionMesh Build((int X, int Y)[] fighters, Func<int, int, TileCell> sample,
			int originX, int originY, out string why)
		{
			why = null;
			// Nearest-first rectangular rings, shared equally by all ports. The final 8x8 neighbourhood is never trimmed.
			for (int radius = 60; radius >= 4; radius = radius == 4 ? 0 : Math.Max(4, radius / 2))
			{
				int rx = radius, ry = Math.Max(4, radius * 34 / 60);
				int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
				foreach (var f in fighters) { x0 = Math.Min(x0, f.X - rx); y0 = Math.Min(y0, f.Y - ry); x1 = Math.Max(x1, f.X + rx - 1); y1 = Math.Max(y1, f.Y + ry - 1); }
				int w = x1 - x0 + 1, h = y1 - y0 + 1;
				if ((long)w * h > MaxBoundingTiles) { why = "local fighter union exceeds bounding tile cap"; continue; }
				var grid = new TileCell[w, h]; var mask = new bool[w, h]; int count = 0;
				foreach (var f in fighters)
				for (int x = f.X - rx; x < f.X + rx; x++)
				for (int y = f.Y - ry; y < f.Y + ry; y++)
					if (!mask[x - x0, y - y0]) { mask[x - x0, y - y0] = true; count++; }
				if (count > MaxSampledTiles) continue;
				for (int i = 0; i < w; i++)
				for (int j = 0; j < h; j++)
					if (mask[i, j]) grid[i, j] = sample(x0 + i, y0 + j);
				CollisionMesh m = TileCollision.Build(grid, x0, y0, originX, originY, out why);
				if (m == null) continue;
				Masks.Add(m, new Coverage { Mask = mask });
				return m;
			}
			return null; // Keep the installed mesh rather than sacrificing a port's supporting terrain.
		}
	}
}
