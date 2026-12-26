// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// The live world for <see cref="AnchorGather"/>. The blast box is the anchor's own stage points
	/// (<see cref="MeleeModes.TryAnchorBox"/>); when those points are not loaded it is Final Destination's box around the
	/// floor tile under P1. A cell is lava, else any other liquid, else the collision shape (solid, platform, half block,
	/// slope) from <see cref="TileCollisionWorld.Classify"/>. The map has no hole flag: a pit is an air floor, and the
	/// gather refuses it.
	/// Known limit: players on other clients are not slots of this creation and this sends no packet. A server does not
	/// compute or sync their spots. Terrasmash CPU ports stay closed (CpuDummies.ExcludeTerrasmashCpus); gather does not
	/// put them back. No-enemy-loot is separate and single-player only (NoEnemyLoot). Only the local plan's P2-P4 move.
	/// In single player their Terraria proxies follow the engine each step.
	/// </summary>
	internal static class AnchorGatherHost
	{
		internal readonly struct GatherPlan
		{
			public readonly int P1TileX;
			public readonly AnchorGather.Spot[] Spots;

			public GatherPlan(int p1TileX, AnchorGather.Spot[] spots)
			{
				P1TileX = p1TileX;
				Spots = spots ?? Array.Empty<AnchorGather.Spot>();
			}
		}

		/// <summary>Up to three spots next to these feet (world pixels). P1's own tile is not a result.</summary>
		internal static GatherPlan Plan(float feetPxX, float feetPxY, int others)
		{
			float tile = TileCollision.TilePx;
			int p1x = (int)MathF.Floor(feetPxX / tile);
			int p1y = (int)MathF.Floor((feetPxY - 0.5f) / tile);
			var world = new TerrasmashWorld();
			AnchorGather.Spot[] spots = AnchorGather.Place(p1x, p1y, others, (x, y) => Map(world.At(x, y), TileCollisionWorld.Classify(x, y)), Blast(p1x, p1y));
			return new GatherPlan(p1x, spots);
		}

		/// <summary>
		/// Creation units for a found spot: the middle of the feet tile, the top of the floor under it (no lift).
		/// Facing looks toward P1.
		/// </summary>
		internal static (float X, float Y, float Facing) ToUnits(AnchorGather.Spot spot, int p1TileX, int originPxX, int originPxY)
		{
			float tile = TileCollision.TilePx;
			float px = spot.X * tile + tile * 0.5f;
			float py = (spot.Y + 1) * tile;
			float ux = (px - originPxX) / MeleeUnits.ToPixels;
			float uy = (originPxY - py) / MeleeUnits.ToPixels;
			float facing = spot.X >= p1TileX ? -1f : 1f;
			return (ux, uy, facing);
		}

		static AnchorGather.Box Blast(int feetX, int feetY)
		{
			if (MeleeModes.TryAnchorBox(MeleeModes.PointBlastTopLeft, MeleeModes.PointBlastBottomRight, out Rectangle px)
				&& px.Width > 0 && px.Height > 0)
			{
				float tile = TileCollision.TilePx;
				int left = (int)MathF.Floor(px.X / tile);
				int right = (int)MathF.Floor((px.Right - 1) / tile);
				int top = (int)MathF.Floor(px.Y / tile);
				int bottom = (int)MathF.Floor((px.Bottom - 1) / tile);
				return new AnchorGather.Box(left, top, right, bottom);
			}
			var b = FinalDestinationPlacement.BlastBox(feetX, feetY + 1);
			return new AnchorGather.Box(b.Left, b.Top, b.Right, b.Bottom);
		}

		/// <summary>
		/// Lava wins, then any other liquid. Otherwise the collision shape: a half block and a down slope are floors,
		/// a ceiling slope is not. A hole is not a <see cref="CellStuff"/> flag; an air floor is the pit.
		/// </summary>
		static AnchorGather.Cell Map(CellStuff c, TileCell shape)
		{
			if ((c & CellStuff.Lava) != 0)
				return AnchorGather.Cell.Lava;
			if ((c & CellStuff.Water) != 0)
				return AnchorGather.Cell.Liquid;
			return shape switch
			{
				TileCell.Solid => AnchorGather.Cell.Solid,
				TileCell.Platform or TileCell.PlatformNoLedge or TileCell.PlatformSlopeDownLeft or TileCell.PlatformSlopeDownRight => AnchorGather.Cell.Platform,
				TileCell.HalfBlock => AnchorGather.Cell.Half,
				TileCell.SlopeDownLeft => AnchorGather.Cell.SlopeDownLeft,
				TileCell.SlopeDownRight => AnchorGather.Cell.SlopeDownRight,
				TileCell.SlopeUpLeft => AnchorGather.Cell.SlopeUpLeft,
				TileCell.SlopeUpRight => AnchorGather.Cell.SlopeUpRight,
				_ => AnchorGather.Cell.Air,
			};
		}
	}
}
