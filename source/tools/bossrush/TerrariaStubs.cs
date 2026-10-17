// SPDX-License-Identifier: GPL-3.0-or-later
// R2/R3 (reviews R1 finding 6, R2 finding 5): a stub of Terraria.Tile with EVERY state member the REAL FloorCellReader.cs reads
// and writes (tModLoader.xml's Terraria.Tile members, Terraria.Tile and TileWallWireStateData decompiled 2026-10-15), so that
// file compiles here as it is and the tests prove that every non-default member is seen and that the reset writes every member.
// Fields instead of ref-returning properties: the reader reads and the reset writes. ClearTileModel is the REAL Tile.ClearTile
// (decompiled: slope(0); halfBrick(false); active(false); inActive(false)) so a test can show it is not a full reset.
using System;
using Terraria.ID;

namespace Terraria.ID
{
	public enum SlopeType { Solid = 0, SlopeDownLeft = 1, SlopeDownRight = 2, SlopeUpLeft = 3, SlopeUpRight = 4 }
}

namespace Terraria
{
	public sealed class Tile : IEquatable<Tile>
	{
		public bool HasTile;
		public ushort TileType, WallType;
		public short TileFrameX, TileFrameY;
		public int WallFrameX, WallFrameY, TileFrameNumber, WallFrameNumber;
		public byte LiquidAmount;
		public int LiquidType;
		public bool SkipLiquid, CheckingLiquid;
		public bool IsActuated, HasActuator;
		public byte TileColor, WallColor;
		public bool IsHalfBlock;
		public SlopeType Slope;
		public bool RedWire, BlueWire, GreenWire, YellowWire;
		public bool IsTileInvisible, IsWallInvisible, IsTileFullbright, IsWallFullbright;

		/// <summary>The real Tile.ClearTile (decompiled): only these four.</summary>
		public void ClearTileModel() { Slope = SlopeType.Solid; IsHalfBlock = false; HasTile = false; IsActuated = false; }

		public Tile Clone() => (Tile)MemberwiseClone();

		public bool Equals(Tile o) => o != null && HasTile == o.HasTile && TileType == o.TileType && WallType == o.WallType
			&& TileFrameX == o.TileFrameX && TileFrameY == o.TileFrameY && WallFrameX == o.WallFrameX && WallFrameY == o.WallFrameY && TileFrameNumber == o.TileFrameNumber && WallFrameNumber == o.WallFrameNumber
			&& LiquidAmount == o.LiquidAmount && LiquidType == o.LiquidType && SkipLiquid == o.SkipLiquid && CheckingLiquid == o.CheckingLiquid
			&& IsActuated == o.IsActuated && HasActuator == o.HasActuator && TileColor == o.TileColor && WallColor == o.WallColor && IsHalfBlock == o.IsHalfBlock && Slope == o.Slope
			&& RedWire == o.RedWire && BlueWire == o.BlueWire && GreenWire == o.GreenWire && YellowWire == o.YellowWire
			&& IsTileInvisible == o.IsTileInvisible && IsWallInvisible == o.IsWallInvisible && IsTileFullbright == o.IsTileFullbright && IsWallFullbright == o.IsWallFullbright;
		public override bool Equals(object obj) => obj is Tile t && Equals(t);
		public override int GetHashCode() => HashCode.Combine(HasTile, TileType, WallType, LiquidAmount, TileFrameX, TileFrameY, RedWire, IsActuated);
	}
}
