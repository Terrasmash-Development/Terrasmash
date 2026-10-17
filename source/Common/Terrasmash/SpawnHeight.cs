// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// Melee's spawn and respawn heights, and those same heights above the floor a terrain column actually has.
	/// Final Destination's map_head joints 0..3 sit at y = 10 and joints 4..7 at y = 45 (the deck is y = 0). A built
	/// stage keeps its own published points (Big Battlefield's are the Ultimate dump, not a Melee map_head). Terrain,
	/// which builds nothing, adds that clearance above the ground under the column. The result is never inside a solid
	/// tile and never below that floor.
	/// mtb_respawn_percent writes the fighter and the rebirth platform to the same point, so the height given to it is
	/// the platform (45 on Final Destination), not the camera-top appear height Stage_GetCamBoundsTopOffset returns
	/// (114 on Final Destination: the fighter falls from there onto the platform in the stock KO).
	/// THIS FILE IS TERRARIA-FREE.
	/// </summary>
	public static class SpawnHeight
	{
		/// <summary>How far a row search may walk, up or down, before it gives up (a column through a mountain).</summary>
		const int Limit = 80;

		/// <summary>FD map_head points 0..3: the feet this many units above the stage surface (y = 0).</summary>
		public const float DropUnits = 10f;

		/// <summary>FD map_head points 4..7: the respawn platform this many units above the stage surface.</summary>
		public const float PlatformUnits = 45f;

		/// <summary>
		/// Tiles of the fighter box above the feet. The same 5 as <see cref="SafeSpawnFinder.BodyHeight"/>; named here so the
		/// blast clamp does not take a dependency on the finder.
		/// </summary>
		public const int BodyTiles = 5;

		/// <summary>
		/// That box in Melee units. A lifted spawn or respawn stays this far under the top blast, so the platform and the
		/// body on it remain inside the blast and inside the camera.
		/// </summary>
		public const float BodyClearanceUnits = BodyTiles * 16f / MeleeUnits.ToPixels;

		/// <summary>One tile, in Melee units (16 px / <see cref="MeleeUnits.ToPixels"/>).</summary>
		public static float UnitsPerTile => 16f / MeleeUnits.ToPixels;

		/// <summary>FD respawn joints 4..7, in point order: (16, 45), (-50, 45), (50, 45), (-15, 45).</summary>
		public static readonly (float X, float Y)[] FinalDestinationRespawns =
		{
			(16f, PlatformUnits), (-50f, PlatformUnits), (50f, PlatformUnits), (-15f, PlatformUnits),
		};

		/// <summary>Feet <paramref name="clearanceUnits"/> above <paramref name="groundUnits"/>. Never below the floor. A negative clearance is no lift.</summary>
		public static float AboveGround(float groundUnits, float clearanceUnits)
		{
			if (!float.IsFinite(groundUnits))
				groundUnits = 0f;
			if (!float.IsFinite(clearanceUnits) || clearanceUnits < 0f)
				clearanceUnits = 0f;
			return groundUnits + clearanceUnits;
		}

		/// <summary>
		/// Where a fresh creation puts one port. A built stage keeps <paramref name="published"/> (Final Destination's
		/// map_head point, or Big Battlefield's dump point). Terrain adds that point's own Y above the ground under its X.
		/// </summary>
		public static (float X, float Y) StageSpawn(bool built, (float X, float Y) published, float anchorPxX, float anchorPxY, IArenaWorld world)
		{
			if (built || world == null)
				return published;
			return (published.X, TerrainY(world, anchorPxX, anchorPxY, published.X, published.Y));
		}

		/// <summary>
		/// Terrain points for an anchor that did not build a stage. Joints 0..7 keep their X and sit that point's own Y
		/// above the ground under the column. Melee's stock KO (fn_8016719C) writes the platform from joints 4..7 and then
		/// the body from the higher camera bound (Stage_GetCamBoundsTopOffset: that bound's Y, the centre cancels). The
		/// tallest of those respawn columns adds its rise to that bound, so the body climbs with the platform. A flat
		/// column adds nothing (Final Destination stays at 114). The lower camera bound and the blast points stay.
		/// A spawn or respawn that would stand in the top blast is held <see cref="BodyClearanceUnits"/> under the higher
		/// blast point and inside the camera box (the body on that platform stays in both). A grounded position above the
		/// top blast is a KO (ft_0D31.c: cur_pos.y above Stage_GetBlastZoneTopOffset while grounded).
		/// </summary>
		public static void LiftAnchorPoints(IArenaWorld world, float anchorPxX, float anchorPxY, int[] id, float[] x, float[] y)
		{
			if (id == null || x == null || y == null)
				return;
			int n = Math.Min(id.Length, Math.Min(x.Length, y.Length));
			float rise = 0f;
			for (int i = 0; i < n; i++)
			{
				if ((uint)id[i] > 7)
					continue;
				float published = y[i];
				float lifted = world == null ? AboveGround(0f, published) : TerrainY(world, anchorPxX, anchorPxY, x[i], published);
				if (id[i] >= 4 && lifted - published > rise)
					rise = lifted - published;
				y[i] = lifted;
			}
			ClampUnderBlast(id, y, n, rise);
			if (rise <= 0f)
				return;
			int top = -1;
			float topY = float.NegativeInfinity;
			for (int i = 0; i < n; i++)
			{
				// 0x95 / 0x96: the camera bounds. The stock KO's appear height is the higher of the two.
				if (id[i] != 0x95 && id[i] != 0x96)
					continue;
				if (top < 0 || y[i] > topY)
				{
					top = i;
					topY = y[i];
				}
			}
			if (top >= 0)
				y[top] = topY + rise;
		}

		/// <summary>
		/// Joints 0..7 stay a body under the higher blast point (0x97 / 0x98, which this method does not move) and inside
		/// the camera box. <paramref name="rise"/> is the appear-height lift the caller is about to add to the higher camera
		/// bound, so the cap uses that bound as the fighter will meet it. A column whose floor is already through the blast
		/// is still held under it: standing on that floor would be a KO.
		/// </summary>
		static void ClampUnderBlast(int[] id, float[] y, int n, float rise)
		{
			float blastTop = float.NegativeInfinity;
			float camTop = float.NegativeInfinity;
			float camBottom = float.PositiveInfinity;
			int blastCount = 0, camCount = 0;
			for (int i = 0; i < n; i++)
			{
				if (id[i] == 0x97 || id[i] == 0x98)
				{
					blastCount++;
					if (y[i] > blastTop)
						blastTop = y[i];
				}
				else if (id[i] == 0x95 || id[i] == 0x96)
				{
					camCount++;
					if (y[i] > camTop)
						camTop = y[i];
					if (y[i] < camBottom)
						camBottom = y[i];
				}
			}
			if (camCount > 0 && rise > 0f)
				camTop += rise;
			float cap = float.PositiveInfinity;
			if (blastCount > 0)
				cap = MathF.Min(cap, blastTop - BodyClearanceUnits);
			if (camCount > 0)
				cap = MathF.Min(cap, camTop - BodyClearanceUnits);
			if (float.IsPositiveInfinity(cap))
				return;
			float low = camCount >= 2 ? camBottom : float.NegativeInfinity;
			if (low > cap)
				low = cap;
			for (int i = 0; i < n; i++)
			{
				if ((uint)id[i] > 7)
					continue;
				if (y[i] > cap) y[i] = cap;
				if (y[i] < low) y[i] = low;
			}
		}

		/// <summary>
		/// Where a respawn puts one port. Big Battlefield's published respawn wins on a built stage. Final Destination's
		/// built stage uses joints 4..7. Terrain uses that joint's X and <see cref="PlatformUnits"/> above the ground there.
		/// </summary>
		public static (float X, float Y) StageRespawn(bool built, (float X, float Y)[] stageRespawns, int port, float anchorPxX, float anchorPxY, IArenaWorld world)
		{
			port = Math.Clamp(port, 0, FinalDestinationRespawns.Length - 1);
			if (built && stageRespawns != null && (uint)port < (uint)stageRespawns.Length)
				return stageRespawns[port];
			var fd = FinalDestinationRespawns[port];
			if (!built && world != null)
				return (fd.X, TerrainY(world, anchorPxX, anchorPxY, fd.X, PlatformUnits));
			return fd;
		}

		/// <summary>
		/// <paramref name="clearanceUnits"/> above the floor under the column of <paramref name="stageX"/> (stage units,
		/// anchor at <paramref name="anchorPxX"/> / <paramref name="anchorPxY"/>). Y is in the anchor's units (up). A missing
		/// floor uses the anchor surface (y = 0). A ceiling that swallows that point is left by its top edge.
		/// </summary>
		public static float TerrainY(IArenaWorld world, float anchorPxX, float anchorPxY, float stageX, float clearanceUnits)
		{
			if (world == null)
				return AboveGround(0f, clearanceUnits);
			int anchorRow = (int)MathF.Floor(anchorPxY / 16f);
			int col = (int)MathF.Floor((anchorPxX + stageX * MeleeUnits.ToPixels) / 16f);
			bool Marked(int rel, CellStuff mask)
			{
				int y = anchorRow + rel;
				if ((uint)col >= (uint)Math.Max(world.Width, 0) || y < 0 || y >= world.Height)
					return rel > 0 && (mask & CellStuff.Solid) != 0;
				return (world.At(col, y) & mask) != 0;
			}
			float aboveTile = AboveColumn(rel => Marked(rel, CellStuff.Solid | CellStuff.Platform), rel => Marked(rel, CellStuff.Solid), clearanceUnits);
			// The anchor pixel is the stage's y = 0. On the stage select it is the tile top; key G puts the feet there,
			// which can sit a fraction of a tile below that top. The column math is in tile rows, so shift into the anchor.
			float bias = (anchorPxY - anchorRow * 16f) / MeleeUnits.ToPixels;
			return aboveTile + (float.IsFinite(bias) ? bias : 0f);
		}

		/// <summary>True when <paramref name="y"/> (units above the anchor row's top edge, up) is strictly inside a blocking tile.</summary>
		public static bool Inside(Func<int, bool> blocks, float y)
		{
			if (blocks == null || !float.IsFinite(y) || UnitsPerTile <= 0f)
				return false;
			float q = -y / UnitsPerTile;
			if (MathF.Abs(q - MathF.Round(q)) <= 1e-3f)
				return false;
			return blocks((int)MathF.Floor(q));
		}

		/// <summary>
		/// <paramref name="clearanceUnits"/> above the floor <paramref name="floor"/> reports (row 0 = the anchor row, positive
		/// down). <paramref name="blocks"/> is what buries a body. The result is never below that floor and never inside a block.
		/// </summary>
		public static float AboveColumn(Func<int, bool> floor, Func<int, bool> blocks, float clearanceUnits)
		{
			float surface = 0f;
			if (floor != null && TrySurface(floor, out float found))
				surface = found;
			float y = AboveGround(surface, clearanceUnits);
			float floorY = surface;
			for (int guard = 0; guard < Limit; guard++)
			{
				if (!Inside(blocks, y))
					return y < floorY ? floorY : y;
				int row = (int)MathF.Floor(-y / UnitsPerTile);
				int top = row;
				while (top > -Limit && blocks != null && blocks(top - 1))
					top--;
				float topY = -top * UnitsPerTile;
				if (topY <= y + 1e-4f)
					topY = y + UnitsPerTile;
				y = topY < floorY ? floorY : topY;
			}
			return y < floorY ? floorY : y;
		}

		static bool TrySurface(Func<int, bool> floor, out float surface)
		{
			surface = 0f;
			if (floor(0))
			{
				int top = 0;
				while (top > -Limit && floor(top - 1))
					top--;
				surface = -top * UnitsPerTile;
				return true;
			}
			for (int row = 1; row <= Limit; row++)
			{
				if (!floor(row))
					continue;
				surface = -row * UnitsPerTile;
				return true;
			}
			return false;
		}
	}
}
