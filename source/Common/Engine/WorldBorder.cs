// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// The edge of the world as the Terraria player meets it. Player.BordersMovement (IL of the installed tModLoader.dll), which runs
	/// after EngineDriver has put the player on the fighter's feet, holds the player's 20 x 42 rectangle at
	/// position.X >= leftWorld + 656, position.X + width &lt;= rightWorld - 672, position.Y >= topWorld + 656 and
	/// position.Y + height &lt;= bottomWorld - 672. The engine's collision has to be solid there too: with its wall only at the first tile
	/// of the world it walked the fighter on while Terraria held the player back, and once they were EngineDriver.ResyncMarginPx apart
	/// the fighter was created again (with every other slot), over and over.
	/// </summary>
	public static class WorldBorder
	{
		/// <summary>Tiles of solid edge: west 656 px, east and bottom 672 px (the lines above).</summary>
		public const int WestTiles = 41, EastTiles = 42, BottomTiles = 42;

		/// <summary>
		/// Top: four rows lower than the player's own line (656 px = 41 tiles). The limit is on the HEAD of the 42 px rectangle, so
		/// the feet cannot go above 698 px, while a fighter under this ceiling has its feet its ECB height below it. A rising move
		/// can also pass the ceiling for two frames before the engine puts it back (measured with melee_core.dll: Mr. Game &amp; Watch's
		/// up special, 59 px), and with 43 rows that one still passed the line by more than the resync margin.
		/// </summary>
		public const int TopTiles = 45;

		private const float TilePx = 16f;
		/// <summary>Room a fighter needs under the top ceiling: more than a tall fighter's ECB.</summary>
		private const int HeadroomTiles = 4;
		private const float HeadroomPx = HeadroomTiles * TilePx;

		/// <summary>
		/// The first row an arena's blast-zone box may start on. The upper blast zone has to clear the ceiling by a fighter's height:
		/// with less, a launched fighter's head meets the ceiling before its feet cross the line and nobody can be sent out through
		/// the top (measured with melee_core.dll: with 45 to 48 here, Final Destination's and Big Battlefield's KOs still stopped).
		/// </summary>
		public const int ArenaTopTiles = TopTiles + HeadroomTiles;

		/// <summary>
		/// The feet y (world px) a fighter may be created at. Terraria lets the player's feet go up to 698 px, inside the engine's
		/// ceiling: a fighter created there would be lifted out through the top of its window and re-created for ever.
		/// </summary>
		public static float BelowCeiling(float feetY) => Math.Max(feetY, TopTiles * TilePx + HeadroomPx);

		/// <summary>True for a tile the engine treats as solid because Terraria holds the player there (or it is outside the world).</summary>
		public static bool Solid(int x, int y, int maxTilesX, int maxTilesY)
			=> x < WestTiles || x >= maxTilesX - EastTiles || y < TopTiles || y >= maxTilesY - BottomTiles;

		/// <summary>
		/// Where an extra fighter (P2-P4, a CPU dummy) may be created, in Melee units around <paramref name="originPxX"/>: a tile inside
		/// the side walls. It is placed a few units beside P1, which at the edge of the world is inside the wall. Anywhere else the
		/// value comes back untouched.
		/// </summary>
		public static float InsideSides(float ux, int originPxX, int maxTilesX)
		{
			float px = originPxX + ux * MeleeUnits.ToPixels;
			float min = (WestTiles + 1) * TilePx, max = (maxTilesX - EastTiles - 1) * TilePx;
			if (max < min || (px >= min && px <= max) || !float.IsFinite(px))
				return ux;
			return (Math.Clamp(px, min, max) - originPxX) / MeleeUnits.ToPixels;
		}
	}
}
