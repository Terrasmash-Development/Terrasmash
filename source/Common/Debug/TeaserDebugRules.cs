// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Debug
{
	/// <summary>
	/// Terraria-free rules for the teaser debug keys. The ModSystem applies them; this type is what the
	/// private suite compiles. Blast zones stay in force until the key turns suppression on.
	/// </summary>
	public static class TeaserDebugRules
	{
		/// <summary>Suppression starts off: a blast zone still KOs.</summary>
		public const bool BlastZonesOffDefault = false;

		/// <summary>map_head blast points. Camera points 0x95 / 0x96 are not these.</summary>
		public const int PointBlastTopLeft = 0x97;
		public const int PointBlastBottomRight = 0x98;

		/// <summary>Ground_801BFFB0's dummy blast magnitude, in engine units.</summary>
		public const float OpenBlast = 99999f;

		public const int TilePixels = 16;
		/// <summary>Depth Meter: 1 tile = 2 feet. One international foot is 0.3048 m, so one tile is 0.6096 m.</summary>
		public const double FeetPerTile = 2.0;
		public const double MetersPerFoot = 0.3048;
		public const double MetersPerTile = FeetPerTile * MetersPerFoot;
		public const double SpawnMeters = 20.0;

		public const int GroundDownTiles = 40;
		public const int GroundUpTiles = 20;
		/// <summary>StandTileY found nothing. Not a tile coordinate.</summary>
		public const int NoGround = int.MinValue;

		public const int FaceLeft = -1;
		public const int FaceRight = 1;

		/// <summary>True when a blast-zone side must not KO. Percent and command still do.</summary>
		public static bool SuppressesBlastKo(bool blastZonesOff, string side)
		{
			if (!blastZonesOff || side == null)
				return false;
			if (side == "percent" || side == "command") return false;
			return side == "bottom" || side == "top" || side == "left" || side == "right" || side == "blast zone";
		}

		/// <summary>The Terrasmash camera-limit KO is "as if by a blast zone". Same switch.</summary>
		public static bool SuppressesCameraLimitKo(bool blastZonesOff) => blastZonesOff;

		/// <summary>NPC blast-zone KOs are the same switch. On suppresses every NPC; off leaves the Hit Bridge rule alone.</summary>
		public static bool SuppressesNpcBlastKo(bool blastZonesOff) => blastZonesOff;

		/// <summary>
		/// While suppression is on, rewrite only the two blast points to the open range. Off leaves every
		/// coordinate alone, including those two. Other ids (camera, spawns) are never written.
		/// </summary>
		public static void ApplyBlast(bool blastZonesOff, int id, ref float x, ref float y)
		{
			if (!blastZonesOff) return;
			if (id == PointBlastTopLeft)
			{
				x = -OpenBlast;
				y = OpenBlast;
			}
			else if (id == PointBlastBottomRight)
			{
				x = OpenBlast;
				y = -OpenBlast;
			}
		}

		/// <summary>Carried re-creation only when the engine already has an anchor and a life to keep.</summary>
		public static bool ShouldRecreateForBlast(bool anchorActive, bool hasSlot0, bool engineEnabled)
			=> anchorActive && hasSlot0 && engineEnabled;

		public static double TilesForMeters(double meters) => meters / MetersPerTile;

		public static double PixelsForMeters(double meters) => TilesForMeters(meters) * TilePixels;

		/// <summary>Horizontal centre of the spawn, pixels, to the right of the player's centre.</summary>
		public static int SpawnPixelX(float playerCenterX, double meters)
			=> (int)Math.Round(playerCenterX + PixelsForMeters(meters));

		/// <summary>
		/// Top of a flying NPC whose centre is the player's centre. The Enchanted Sword is not stood on a tile.
		/// </summary>
		public static float FlyerTopY(float playerCenterY, int npcHeight)
			=> playerCenterY - npcHeight * 0.5f;

		/// <summary>
		/// Tile Y of a solid whose tile above is empty. Down from <paramref name="feetTileY"/> first, then up.
		/// An embedded solid (solid above it too) is skipped. <see cref="NoGround"/> when the range has none.
		/// </summary>
		public static int StandTileY(Func<int, bool> solidAtY, int feetTileY, int downTiles, int upTiles)
		{
			if (solidAtY == null)
				return NoGround;
			for (int y = feetTileY; y <= feetTileY + downTiles; y++)
			{
				if (Surface(solidAtY, y))
					return y;
			}
			for (int y = feetTileY - 1; y >= feetTileY - upTiles; y--)
			{
				if (Surface(solidAtY, y))
					return y;
			}
			return NoGround;
		}

		/// <summary>NPC top so its feet sit on the top pixel of the solid tile.</summary>
		public static int FeetOnSurfaceY(int solidTileY, int npcHeight)
			=> solidTileY * TilePixels - npcHeight;

		/// <summary>-1 faces the player when the NPC was spawned on his right.</summary>
		public static int FacePlayer(bool spawnedToTheRight)
			=> spawnedToTheRight ? FaceLeft : FaceRight;

		private static bool Surface(Func<int, bool> solidAtY, int y)
			=> solidAtY(y) && !solidAtY(y - 1);
	}
}
