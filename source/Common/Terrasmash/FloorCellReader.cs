// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ID;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// The real reading and resetting of a Terraria tile for the boss rush floor (R2 of review R1 finding 6; R3 of review R2
	/// finding 5): EVERY state member Terraria.Tile exposes (tModLoader.xml, Terraria.Tile and TileWallWireStateData decompiled
	/// 2026-10-15: HasTile, TileType, WallType, TileFrameX/Y, WallFrameX/Y, TileFrameNumber, WallFrameNumber, LiquidAmount,
	/// LiquidType, SkipLiquid, CheckingLiquid, IsActuated, HasActuator, TileColor, WallColor, IsHalfBlock, Slope, the four wires,
	/// IsTileInvisible, IsWallInvisible, IsTileFullbright, IsWallFullbright; BlockType, TopSlope.. and HasUnactuatedTile are derived
	/// from those) into ArenaFloor.CellState, the one question the floor asks (is the whole cell default?), and the explicit full
	/// reset the removal writes (Tile.ClearTile, decompiled, only resets slope, halfBrick, active and inActive: it would leave the
	/// floor's type and frames behind). This file has no other dependency, so the synthetic tests compile it as it is, against a
	/// stub Tile with the same members, and prove that each non-default member is seen and that the reset writes every member.
	/// </summary>
	public static class FloorCellReader
	{
		public static BossRush.ArenaFloor.CellState Read(Tile t) => new()
		{
			HasTile = t.HasTile,
			TileType = t.TileType,
			WallType = t.WallType,
			TileFrameX = t.TileFrameX,
			TileFrameY = t.TileFrameY,
			WallFrameX = t.WallFrameX,
			WallFrameY = t.WallFrameY,
			TileFrameNumber = t.TileFrameNumber,
			WallFrameNumber = t.WallFrameNumber,
			LiquidAmount = t.LiquidAmount,
			LiquidType = t.LiquidType,
			SkipLiquid = t.SkipLiquid,
			CheckingLiquid = t.CheckingLiquid,
			IsActuated = t.IsActuated,
			HasActuator = t.HasActuator,
			TileColor = t.TileColor,
			WallColor = t.WallColor,
			IsHalfBlock = t.IsHalfBlock,
			Slope = (int)t.Slope,
			RedWire = t.RedWire,
			BlueWire = t.BlueWire,
			GreenWire = t.GreenWire,
			YellowWire = t.YellowWire,
			IsTileInvisible = t.IsTileInvisible,
			IsWallInvisible = t.IsWallInvisible,
			IsTileFullbright = t.IsTileFullbright,
			IsWallFullbright = t.IsWallFullbright,
		};

		/// <summary>
		/// hotfix-bossrush (item 5): writes a whole state back, every member (Final Destination's removal puts each cell of its
		/// footprint back exactly as it was before the build: FinalDestinationBuild, FdRecord.SavedCells). Read then Write is the identity.
		/// </summary>
		public static void Write(Tile t, in BossRush.ArenaFloor.CellState c)
		{
			t.HasTile = c.HasTile;
			t.TileType = (ushort)c.TileType;
			t.WallType = (ushort)c.WallType;
			t.TileFrameX = (short)c.TileFrameX;
			t.TileFrameY = (short)c.TileFrameY;
			t.WallFrameX = c.WallFrameX;
			t.WallFrameY = c.WallFrameY;
			t.TileFrameNumber = c.TileFrameNumber;
			t.WallFrameNumber = c.WallFrameNumber;
			t.LiquidAmount = (byte)c.LiquidAmount;
			t.LiquidType = c.LiquidType;
			t.SkipLiquid = c.SkipLiquid;
			t.CheckingLiquid = c.CheckingLiquid;
			t.IsActuated = c.IsActuated;
			t.HasActuator = c.HasActuator;
			t.TileColor = (byte)c.TileColor;
			t.WallColor = (byte)c.WallColor;
			t.IsHalfBlock = c.IsHalfBlock;
			t.Slope = (SlopeType)c.Slope;
			t.RedWire = c.RedWire;
			t.BlueWire = c.BlueWire;
			t.GreenWire = c.GreenWire;
			t.YellowWire = c.YellowWire;
			t.IsTileInvisible = c.IsTileInvisible;
			t.IsWallInvisible = c.IsWallInvisible;
			t.IsTileFullbright = c.IsTileFullbright;
			t.IsWallFullbright = c.IsWallFullbright;
		}

		/// <summary>The whole cell is default: the only cell a floor tile may go into.</summary>
		public static bool IsDefault(Tile t)
		{
			var c = Read(t);
			return BossRush.ArenaFloor.IsDefaultCell(in c);
		}

		/// <summary>
		/// The removal of a floor tile: every member written back to its default explicitly (the cell WAS default when the floor
		/// went in: CanHold), never trusting ClearTile. Afterwards <see cref="IsDefault"/> is true by construction.
		/// </summary>
		public static void ResetToDefault(Tile t)
		{
			t.HasTile = false;
			t.TileType = 0;
			t.WallType = 0;
			t.TileFrameX = 0;
			t.TileFrameY = 0;
			t.WallFrameX = 0;
			t.WallFrameY = 0;
			t.TileFrameNumber = 0;
			t.WallFrameNumber = 0;
			t.LiquidAmount = 0;
			t.LiquidType = 0;
			t.SkipLiquid = false;
			t.CheckingLiquid = false;
			t.IsActuated = false;
			t.HasActuator = false;
			t.TileColor = 0;
			t.WallColor = 0;
			t.IsHalfBlock = false;
			t.Slope = SlopeType.Solid;
			t.RedWire = false;
			t.BlueWire = false;
			t.GreenWire = false;
			t.YellowWire = false;
			t.IsTileInvisible = false;
			t.IsWallInvisible = false;
			t.IsTileFullbright = false;
			t.IsWallFullbright = false;
		}
	}
}
