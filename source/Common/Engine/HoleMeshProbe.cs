// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// kirby-stuck round 4: what the hole rescue asks of a collision mesh, as pure functions (Terraria-free), so the game (EngineDriver.Hole.cs), the
	/// bench (native-patch/harness/KirbyStuckTest) and the tests (tools/damage/HoleRescueTests.cs) run the same code on a CollisionMesh.
	///  - <see cref="SlotAt"/>: the 1-tile hole whose slot the feet are squeezed in, with the target of the lift read from it;
	///  - <see cref="Bridge"/>: whether THE hole the lift was decided on is still in the mesh. Astra's round-2 finding: the identity used to compare only the
	///    lower rim (max of the two rim heights) while the target is the surface under the fighter, so a rim edited by half a block (rims 100 / 108 -> 108 /
	///    108) kept the old target. The identity is now the whole geometry: the column (X0, X1), BOTH rim heights (Y0, Y1) and the surface under the
	///    fighter's x, each within <see cref="SamePx"/>; a hole in the same column that differs is <see cref="HoleBridge.Changed"/>, no hole in the column
	///    is <see cref="HoleBridge.Gone"/>, and the lift stops on either (it never recomputes the target in mid-lift);
	///  - <see cref="OverSlot"/>: the fighter is still over the hole's slot sideways.
	/// </summary>
	public static class HoleMeshProbe
	{
		/// <summary>Two geometries (world px) are the same hole within this much; the converter's rims are on the half-tile lattice (8 px), so any real edit is far above it.</summary>
		public const float SamePx = 0.5f;

		/// <summary>The play the slot test and the over-slot test give the hole's column (world px), the same 2 px as the mesh's HoleAt margin.</summary>
		public const float MarginPx = 2f;

		/// <summary>
		/// The hole whose slot the feet at (<paramref name="x"/>, <paramref name="y"/>) Melee units are squeezed in (CollisionMesh.HoleAt + the squeeze of
		/// the tiles around the feet), if any. <paramref name="spawnClearanceUnits"/>: the spawn's clearance (EngineSession.SpawnClearanceUnits), added to the
		/// rim surface under the fighter to make the lift's target.
		/// </summary>
		public static bool SlotAt(CollisionMesh mesh, float x, float y, float spawnClearanceUnits, out HoleSpot spot)
		{
			spot = default;
			if (mesh?.Grid == null)
				return false;
			float fx = TileCollision.UnitsToPxX(x, mesh.OriginPxX), fy = TileCollision.UnitsToPxY(y, mesh.OriginPxY);
			if (!float.IsFinite(fx) || !float.IsFinite(fy) || !mesh.HoleAt(fx, fy, MarginPx, out CollisionMesh.HoleSlot hole))
				return false;
			int gap = StuckSurroundings.Probe(fx, fy, mesh.SolidAtPx).GapPx;
			if (!HoleRescuePolicy.Squeezed(gap))
				return false;
			int tileX = (int)MathF.Floor(hole.X0 / TileCollision.TilePx), tileY = (int)MathF.Floor(hole.Y0 / TileCollision.TilePx);
			float target = TileCollision.PxToUnitsY(hole.SurfaceAt(fx), mesh.OriginPxY) + spawnClearanceUnits;
			spot = new HoleSpot(tileX * 100003 + tileY, tileX, tileY, hole.X0, hole.X1, MathF.Max(hole.Y0, hole.Y1), target, hole.Installed, gap, hole.Y0, hole.Y1, fx);
			return true;
		}

		/// <summary>The hole <paramref name="spot"/> in the mesh: laid, waiting for the fighters to leave, changed (same column, other geometry) or gone.</summary>
		public static HoleBridge Bridge(CollisionMesh mesh, in HoleSpot spot)
		{
			if (mesh?.Grid == null)
				return HoleBridge.Gone;
			bool found = false;
			float bestD = float.MaxValue;
			CollisionMesh.HoleSlot best = default;
			// the hole of this column whose lower rim is nearest to the one decided on (a cave can stack holes in one column)
			Nearest(mesh.GapRegions, true, in spot, ref found, ref bestD, ref best);
			Nearest(mesh.DeferredGapRegions, false, in spot, ref found, ref bestD, ref best);
			if (!found)
				return HoleBridge.Gone;
			return Same(in spot, in best) ? (best.Installed ? HoleBridge.Laid : HoleBridge.Waiting) : HoleBridge.Changed;
		}

		/// <summary>True when <paramref name="now"/> is the hole <paramref name="spot"/> was read from: the column, both rim heights and the surface under the fighter.</summary>
		public static bool Same(in HoleSpot spot, in CollisionMesh.HoleSlot now)
		{
			if (MathF.Abs(now.X0 - spot.X0) > SamePx || MathF.Abs(now.X1 - spot.X1) > SamePx) return false;   // hr-rim-column
			// both rims AND the surface under the fighter, the whole of what the target depends on. Each term covers a case the others miss: the lower rim alone
			// (the old check) cannot tell 640/648 from 648/648; the surface at the middle alone cannot tell 640/648 from 648/640; and the surface under the
			// fighter is what the target is actually read from
			if (MathF.Abs(now.Y0 - spot.Y0) > SamePx || MathF.Abs(now.Y1 - spot.Y1) > SamePx || MathF.Abs(now.SurfaceAt(spot.FighterPx) - spot.SurfacePx) > SamePx) return false;   // hr-rim-geometry
			return true;
		}

		/// <summary>The fighter at <paramref name="x"/> (Melee units) is still over the hole's slot, sideways.</summary>
		public static bool OverSlot(CollisionMesh mesh, in HoleSpot spot, float x)
		{
			if (mesh == null)
				return false;
			float fx = TileCollision.UnitsToPxX(x, mesh.OriginPxX);
			return fx >= spot.X0 - MarginPx && fx <= spot.X1 + MarginPx;
		}

		private static void Nearest(float[] regions, bool installed, in HoleSpot spot, ref bool found, ref float bestD, ref CollisionMesh.HoleSlot best)
		{
			for (int r = 0; regions != null && r + 4 < regions.Length; r += 5)
			{
				if (MathF.Abs(regions[r] - spot.X0) > SamePx || MathF.Abs(regions[r + 2] - spot.X1) > SamePx)
					continue;   // another column
				float d = MathF.Abs(MathF.Max(regions[r + 1], regions[r + 3]) - spot.RimPx);
				if (d < bestD)
				{
					bestD = d;
					found = true;
					best = new CollisionMesh.HoleSlot(regions[r], regions[r + 1], regions[r + 2], regions[r + 3], regions[r + 4], installed);
				}
			}
		}
	}
}
