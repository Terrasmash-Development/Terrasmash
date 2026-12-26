// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// What the bridge knows about one tile cell (Terraria's names, +Y down). Outside the grid is UNKNOWN: never an edge.
	/// 0..2 keep their meaning of v1; the shapes follow the tModLoader docs of SlopeType / Tile (v2026.08):
	/// "SlopeDownLeft: only the bottom and left sides are solid", and so on. A half block is the BOTTOM half.
	/// </summary>
	public enum TileCell : byte
	{
		Empty = 0,
		/// <summary>Blocks the fighter from every side.</summary>
		Solid = 1,
		/// <summary>One-way from above (Terraria platforms, and solid-top tiles such as tables): a Melee platform line.</summary>
		Platform = 2,
		/// <summary>A hammered half block: the bottom 8 px are solid, its top surface is 8 px below the tile's top.</summary>
		HalfBlock = 3,
		/// <summary>Bottom and left sides solid: a floor from the top-left corner down to the bottom-right one.</summary>
		SlopeDownLeft = 4,
		/// <summary>Bottom and right sides solid: a floor from the bottom-left corner up to the top-right one.</summary>
		SlopeDownRight = 5,
		/// <summary>Top and left sides solid: a ceiling from the top-right corner to the bottom-left one.</summary>
		SlopeUpLeft = 6,
		/// <summary>Top and right sides solid: a ceiling from the bottom-right corner to the top-left one.</summary>
		SlopeUpRight = 7,
		/// <summary>A hammered platform (stairs): a one-way floor along the same diagonal as SlopeDownLeft.</summary>
		PlatformSlopeDownLeft = 8,
		/// <summary>A hammered platform (stairs): a one-way floor along the same diagonal as SlopeDownRight.</summary>
		PlatformSlopeDownRight = 9,
		/// <summary>
		/// big-battlefield: a one-way platform whose ends are NOT grabbable (TileCollisionWorld.NoLedgePlatformType: the arena's Big
		/// Battlefield platforms, whose six segments have leftLedge / rightLedge false in Ultimate's battlefield_l_00). Everything else as
		/// <see cref="Platform"/>.
		/// </summary>
		PlatformNoLedge = 10,
	}

	/// <summary>
	/// Collision in the exact form mtb_load_collision_ex takes (and mtb_load_collision, which ignores the joints):
	/// verts {x, y}, 8 int32 per line, 18 int32 per joint (MtbCollJoint) and the 10 int32 of the group ranges.
	/// The lines are already in the game's order (floor, ceiling, right wall, left wall; joint by joint inside a group),
	/// so the C side re-sorts nothing and a line index here IS the game's.
	/// </summary>
	public sealed class CollisionMesh
	{
		public float[] Verts;
		public int VertCount;
		public int[] Lines;
		public int LineCount;
		/// <summary>MtbCollJoint x JointCount (TileCollision.JointInts int32 each; the box floats are bit casts).</summary>
		public int[] Joints;
		public int JointCount;
		/// <summary>MapCollData.ranges: {start, count} for floor, ceiling, right wall, left wall, dynamic.</summary>
		public int[] GroupRanges = new int[10];
		/// <summary>The joint of each line.</summary>
		public int[] LineJoint;

		public int Floors, Platforms, Ceilings, RightWalls, LeftWalls, Slopes;

		/// <summary>Floor lines carrying LINE_FLAG_LEDGE (0x200), and links left at -1.</summary>
		public int Ledges, OpenLinks;

		/// <summary>Pixel origin of Melee (0, 0). Fixed for a whole fighter session (A9: local origin).</summary>
		public int OriginPxX, OriginPxY;

		/// <summary>The window, in world tiles: top-left tile and size.</summary>
		public int TileX, TileY, Width, Height;

		/// <summary>The cells this mesh was built from (Grid[i, j] = world tile (TileX + i, TileY + j)).</summary>
		public TileCell[,] Grid;

		/// <summary>FNV-1a 64 of verts, lines, joints and ranges in this order: equal hash, same arrays (not the converse of geometry).</summary>
		public ulong Hash;

		/// <summary>True for the mesh of an EMPTY window (open sky): one sentinel floor far away (TileCollision.Sentinel).</summary>
		public bool Sentinel;

		/// <summary>
		/// D-user-terrasmash-stepup: built with step ramps (TileCollision.StepRampsActive, Terrasmash only). <see cref="Ramps"/>
		/// 1-block / half-block steps became a 45 degree floor, <see cref="Bridges"/> one-tile pits a floor from rim to rim.
		/// <see cref="RampRegions"/>: 5 floats per ramp or bridge, world px (+Y down): surface start x, y, surface end x, y, and
		/// the y of the old floor under it (the virtual solid between the two is what <see cref="LiftOutOfSolid"/> also lifts out of).
		/// </summary>
		public bool StepRamps;
		public int Ramps, Bridges, DeferredRamps;
		/// <summary>
		/// 1-tile hole floors (Build's gap pass, before step ramps): <see cref="GapBridges"/> laid,
		/// <see cref="DeferredGaps"/> waiting for a fighter to leave the hole. <see cref="GapBridgeTiles"/> is the width the
		/// gate asked for on this build (0 = the pass was off), so a flipped gate rebuilds. The tiles stay holes.
		/// Keys live in <see cref="RampKeys"/> with tag 8 (mirror pass 9); spans live in <see cref="RampRegions"/>.
		/// <see cref="GapSpans"/> is one installed bridge surface (x0, y0, x1, y1, world px, +Y down) per bridge.
		/// <see cref="DeferredGapSpans"/> is the same for holes waiting on a fighter: not floors.
		/// </summary>
		public int GapBridges, DeferredGaps, GapBridgeTiles;
		public float[] GapSpans, DeferredGapSpans;
		/// <summary>
		/// kirby-stuck: the same bridges with their depth, 5 floats each, world px (+Y down): surface start x, y, surface end x, y, and the y
		/// of the first blocked row under the hole (the window's bottom when it is open that far). <see cref="GapRegions"/> are the installed
		/// bridges, <see cref="DeferredGapRegions"/> the holes waiting for a fighter to leave them. <see cref="HoleAt"/> reads both.
		/// </summary>
		public float[] GapRegions, DeferredGapRegions;
		public float[] RampRegions;
		/// <summary>Sorted keys of the steps made ramps (or bridge halves) here, world lattice: what TileCollision.Installed compares.</summary>
		public long[] RampKeys;

		public int V0(int line) => Lines[line * TileCollision.LineStride + 0];
		public int V1(int line) => Lines[line * TileCollision.LineStride + 1];
		public int Prev0(int line) => Lines[line * TileCollision.LineStride + 2];
		public int Next0(int line) => Lines[line * TileCollision.LineStride + 3];
		public int Flags(int line) => Lines[line * TileCollision.LineStride + 6];
		public int LoFlags(int line) => Lines[line * TileCollision.LineStride + 7];
		public int Kind(int line) => Flags(line) & TileCollision.KindMask;
		public float X(int vert) => Verts[vert * 2];
		public float Y(int vert) => Verts[vert * 2 + 1];
		public int JointVtxStart(int j) => Joints[j * TileCollision.JointInts + 0];
		public int JointVtxCount(int j) => Joints[j * TileCollision.JointInts + 1];
		public int JointLineStart(int j, int group) => Joints[j * TileCollision.JointInts + 2 + group];
		public int JointLineCount(int j, int group) => Joints[j * TileCollision.JointInts + 7 + group];
		public float JointBox(int j, int k) => BitConverter.Int32BitsToSingle(Joints[j * TileCollision.JointInts + 12 + k]);

		public string Summary() =>
			$"{LineCount} lines ({Floors} floors, {Platforms} platforms, {Ceilings} ceilings, " +
			$"{RightWalls} right walls, {LeftWalls} left walls, {Slopes} slopes, {Ledges} with ledge 0x200, {OpenLinks} links -1), " +
			$"{VertCount} vertices, {JointCount} joints; window {Width}x{Height} tiles at ({TileX},{TileY}); origin px ({OriginPxX},{OriginPxY})" +
			(Sentinel ? $"; empty window (open sky): one sentinel floor {TileCollision.SentinelOffsetUnits} u away" : "") +
			(StepRamps ? $"; step ramps on: {Ramps} ramps, {Bridges} bridges" + (DeferredRamps > 0 ? $", {DeferredRamps} waiting for a fighter to leave" : "") : "") +
			// Width > 0 always names the count, including 0, so a later mesh can clear an earlier bridge. Spans are the
			// installed floors; the waiting list is the holes that were not bridged. The lab oracle reads both.
			(GapBridgeTiles > 0 || GapBridges + DeferredGaps > 0 ? "; " + GapBody() : "");

		/// <summary>"gap bridges N [x0,y0,x1,y1]..." and, when some hole waits, ", M waiting for a fighter to leave the hole [..]": the installed floors first, the deferred ones after.</summary>
		private string GapBody()
			=> $"gap bridges {GapBridges}{FormatSpans(GapSpans)}" + (DeferredGaps > 0 ? $", {DeferredGaps} waiting for a fighter to leave the hole{FormatSpans(DeferredGapSpans)}" : "");

		/// <summary>
		/// The line the engine writes when this mesh becomes the collision it holds (<see cref="MeshSlot"/>, every replacement, whatever the
		/// log cadence): always names the count, even 0, so a later mesh clears an earlier bridge in the lab analyser (labscen.py reads it
		/// like a collision summary: "gap bridges", the brackets before "waiting for a fighter to leave the hole", and f=).
		/// </summary>
		public string InstallEvent(uint frame) => $"[engine] mesh installed: {GapBody()}; f={frame}";

		/// <summary>Bracketed x0,y0,x1,y1 groups, invariant culture, or empty. One installed or deferred bridge surface each.</summary>
		private static string FormatSpans(float[] spans)
		{
			if (spans == null || spans.Length < 4)
				return "";
			var c = CultureInfo.InvariantCulture;
			var parts = new string[spans.Length / 4];
			for (int i = 0, k = 0; i + 3 < spans.Length; i += 4, k++)
				parts[k] = string.Format(c, " [{0},{1},{2},{3}]",
					spans[i].ToString("0.##", c), spans[i + 1].ToString("0.##", c),
					spans[i + 2].ToString("0.##", c), spans[i + 3].ToString("0.##", c));
			return string.Concat(parts);
		}

		/// <summary>
		/// If (ux, uy) (Melee units) lies strictly inside a solid of <see cref="Grid"/>, moves it straight up onto the solid's
		/// top surface plus <paramref name="clearance"/> and returns true. A safety for spawns: the fighter starts on the
		/// surface instead of inside the solid (the game pushed it out on top in the verifier's runs anyway).
		/// </summary>
		public bool LiftOutOfSolid(ref float ux, ref float uy, float clearance)
		{
			if (Grid == null)
				return false;
			float px = TileCollision.UnitsToPxX(ux, OriginPxX), py = TileCollision.UnitsToPxY(uy, OriginPxY);
			bool moved = false;
			for (int guard = 0; guard <= Height; guard++)
			{
				int i = (int)MathF.Floor(px / TileCollision.TilePx) - TileX;
				int j = (int)MathF.Floor(py / TileCollision.TilePx) - TileY;
				if (i < 0 || j < 0 || i >= Width || j >= Height)
					break;
				float fx = px - (TileX + i) * TileCollision.TilePx, fy = py - (TileY + j) * TileCollision.TilePx;
				if (!TileCollision.InsideShape(Grid[i, j], fx, fy))
					break;
				py = (TileY + j) * TileCollision.TilePx + TileCollision.SurfaceY(Grid[i, j], fx) - 0.01f;
				moved = true;
			}
			// A step ramp's virtual solid (between its 45 degree floor and the old floor under it): onto the ramp. Terraria's feet in
			// front of a step stand on the old floor, which the ramp replaced.
			for (int r = 0; RampRegions != null && r + 4 < RampRegions.Length; r += 5)
			{
				float x0 = RampRegions[r], y0 = RampRegions[r + 1], x1 = RampRegions[r + 2], y1 = RampRegions[r + 3], yb = RampRegions[r + 4];
				if (px <= x0 + 0.01f || px >= x1 - 0.01f)
					continue;
				float sy = y0 + (y1 - y0) * (px - x0) / (x1 - x0);
				if (py > sy + 0.01f && py <= yb + 0.01f)
				{
					py = sy - 0.01f;
					moved = true;
				}
			}
			if (!moved)
				return false;
			ux = TileCollision.PxToUnitsX(px, OriginPxX);
			uy = TileCollision.PxToUnitsY(py + 0.01f, OriginPxY) + clearance;
			return true;
		}

		/// <summary>
		/// kirby-stuck: a 1-tile hole the gap pass bridges (or would, were no fighter in it): its rim surface (world px, +Y down), the y of the
		/// first blocked row under it, and whether the bridge is installed in this mesh or waits for the fighter to leave.
		/// </summary>
		public readonly struct HoleSlot
		{
			public readonly float X0, Y0, X1, Y1, Bottom;
			public readonly bool Installed;
			public HoleSlot(float x0, float y0, float x1, float y1, float bottom, bool installed) { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; Bottom = bottom; Installed = installed; }

			/// <summary>The y of the rim surface at world px x (the bridge's line; a half-tile rim step slopes it).</summary>
			public float SurfaceAt(float px) => X1 > X0 ? Y0 + (Y1 - Y0) * (Math.Clamp(px, X0, X1) - X0) / (X1 - X0) : Y0;
		}

		/// <summary>
		/// kirby-stuck: the bridgeable hole whose slot holds the point (world px): between its two rims (<paramref name="marginPx"/> of play), under the rim's
		/// surface by more than half a pixel, above the first blocked row under the hole plus one tile (the same volume the gap pass calls "occupied"
		/// when it defers a bridge). A point on the surface, or beside the hole, is not in it. Installed bridges first, then the waiting holes.
		/// </summary>
		public bool HoleAt(float px, float py, float marginPx, out HoleSlot hole)
		{
			hole = default;
			return FindHole(GapRegions, true, px, py, marginPx, ref hole) || FindHole(DeferredGapRegions, false, px, py, marginPx, ref hole);
		}

		/// <summary>kirby-stuck: is this world pixel inside a solid shape of the mesh's tile grid (false outside the grid or without one: unknown is not a wall).</summary>
		public bool SolidAtPx(float px, float py)
		{
			if (Grid == null)
				return false;
			int tx = (int)MathF.Floor(px / TileCollision.TilePx), ty = (int)MathF.Floor(py / TileCollision.TilePx);
			int i = tx - TileX, j = ty - TileY;
			if (i < 0 || j < 0 || i >= Width || j >= Height)
				return false;
			return TileCollision.InsideShape(Grid[i, j], px - tx * TileCollision.TilePx, py - ty * TileCollision.TilePx);
		}

		private static bool FindHole(float[] regions, bool installed, float px, float py, float marginPx, ref HoleSlot hole)
		{
			for (int r = 0; regions != null && r + 4 < regions.Length; r += 5)
			{
				var h = new HoleSlot(regions[r], regions[r + 1], regions[r + 2], regions[r + 3], regions[r + 4], installed);
				if (px < h.X0 - marginPx || px > h.X1 + marginPx)
					continue;
				if (py > h.SurfaceAt(px) + 0.5f && py < h.Bottom + TileCollision.TilePx)
				{
					hole = h;
					return true;
				}
			}
			return false;
		}
	}

	/// <summary>
	/// Tile grid -> Melee collision (docs/COLLISION_MELEE.md part 1, "Implementacion"). Uses no Terraria type, so the bench
	/// and the synthetic tests run it headless.
	///
	/// What the decomp asks (~/melee-pc/src/melee/mp), and how it is met:
	///  - every line has the solid on its RIGHT (mplib.c: normal = (-(y1 - y0), x1 - x0)): floors left -> right,
	///    ceilings right -> left, right walls (a solid's right face) top -> bottom, left walls bottom -> top. 45 degree
	///    hypotenuses keep that winding: dx > 0 is a floor (v0.x &lt;= v1.x always), dx &lt; 0 a ceiling;
	///  - the solid is the union of the cells' shapes: full, bottom half, the four triangles. Each cell side is two
	///    half-tile intervals; an edge piece is emitted where one side is solid and the neighbour's facing side is not
	///    (so a half block next to a block, or two slopes in one row, leave exactly the uncovered piece). Hypotenuses and
	///    the top of a half block are always emitted. Edges facing a cell outside the grid are not: unknown is no wall;
	///  - pieces are paired at every point into contours (best pair first: floor -> floor, same joint, then the right
	///    turn), collinear pieces of one kind, joint and flags are merged into one line, and the contour gives
	///    prev_id0 / next_id0. A floor -> floor pair is linked across joints too (a slope that only touches a block's
	///    corner, a platform level with the ground): the floor walker (mplib.c 1128-1159) passes from one to the other;
	///  - JOINTS: one CollJoint per component. Solid cells are joined when they share an edge piece both cover; slopes are
	///    also joined when their hypotenuse ends meet (a diagonal staircase is one joint); platforms make their own
	///    components (flat platforms side by side, platform stairs by their ends). A ledge grab is refused only by a
	///    probe that touches ANOTHER joint (mpcoll.c 1266-1280), so a wall of another solid occludes and the solid's own
	///    side wall does not. Vertices are numbered per joint (contiguous ranges, never shared between joints);
	///  - LEDGES: the end of a floor chain where a wall of the same solid goes down (right end) or comes up (left end),
	///    or a platform end in the air, is grabbable when the two cells beside it (level with the floor and the one
	///    below) are open. The wall is looked up among the edge pieces at that point, not through the contour links. The grab returns the extreme vertex of ONE flagged line (mplib.c 3397-3413) and asks the
	///    chain's end to be within 5 u (mpcoll.c 1267), so 0x200 goes on a stub of <see cref="LedgeStubUnits"/> at the
	///    very end (its outer link -1) and the deck stays a plain floor: the flagged box is 0.05 u, not the whole deck;
	///  - flags are written twice (design, "escritura doble"): field 6 (hi_flags) = kind | PLATFORM | LEDGE, field 7
	///    (lo_flags) = PLATFORM | LEDGE, because the game reads both bits in lo_flags (mplib.c 3359, mpcoll.c 1396);
	///  - Terraria +Y is down, Melee +Y is up: the only flip is in PxToUnitsY.
	/// </summary>
	public static class TileCollision
	{
		public const int TilePx = 16;
		public const int LineStride = 8;
		/// <summary>int32 per MtbCollJoint (72 B): vtx_start, vtx_count, line_start[5], line_count[5], box[4], reserved[2].</summary>
		public const int JointInts = 18;

		// hi_flags (mp/forward.h: CollLine_* and LINE_FLAG_*)
		public const int KindFloor = 1, KindCeiling = 2, KindRightWall = 4, KindLeftWall = 8, KindMask = 0xF;
		public const int FlagPlatform = 0x100, FlagLedge = 0x200;
		// Host platforms are one-way even when a grounded fighter's ECB centre overlaps them.
		// core-codex-platforms/coll_src.py gates its ground-centre probe on this lo_flags marker.
		public const int FlagHostPlatform = 0x8000;

		// mplib.c:79-81; the DLL reports the same in mtb_abi.
		public const int MaxVerts = 2048, MaxLines = 1536, MaxJoints = 256;

		/// <summary>
		/// Room Build leaves free under the engine's limits: on a live reload the DLL (v2.7) appends a DISABLED copy of every
		/// vanished line a fighter, item or link still names (one line and two vertices each, at most 96), so no index of a
		/// grounded fighter ever becomes -1 (VERIFY_collision_impl 4.1: -1 crashed in ftCommon_8007DD7C with two fighters).
		/// Since attempt 3 the DLL refuses (MTB_E_ARG) an mtb_load_collision_ex call over BuildMaxLines / BuildMaxVerts
		/// (core mtb.h MTB_COLL_RESERVE_LINES); Build never makes one.
		/// </summary>
		public const int GhostReserveLines = 96, GhostReserveVerts = 2 * GhostReserveLines;

		/// <summary>What a mesh of Build may use: the engine's limits minus the ghost reserve.</summary>
		public const int BuildMaxLines = MaxLines - GhostReserveLines, BuildMaxVerts = MaxVerts - GhostReserveVerts;

		/// <summary>Length of the ledge stub: 0 &lt; L &lt; 0.1 u (the walkers' tolerance, mplib.c 1134); L = 0 would be pruned as EMPTY (mplib.c 855).</summary>
		public const float LedgeStubUnits = 0.05f;

		/// <summary>
		/// A joint's box is its vertices' AABB grown by 1 u: the length mpLib_8004ED5C adds to a linked floor end for the
		/// landing check (mplib.c 1600-1616). mpBoundingCheck (mplib.c 5989-6007) culls a joint whose box misses the query's,
		/// so an exact AABB would cull a landing on that extension. A bigger box only costs tests, never a missed line.
		/// </summary>
		public const float JointBoxMarginUnits = 1f;

		// ---------------------------------------------------------------- units (contract "Units and axes")
		// host_to_guest(px, py) = ((px - o.x) / ToPixels, -(py - o.y) / ToPixels). Y is written (o.y - py)
		// so a point on the origin row is +0.0f, not -0.0f; every other value is bit-identical.

		public static float PxToUnitsX(int px, int originPxX) => (px - originPxX) / MeleeUnits.ToPixels;
		public static float PxToUnitsY(int py, int originPxY) => (originPxY - py) / MeleeUnits.ToPixels;
		public static float PxToUnitsX(float px, int originPxX) => (px - originPxX) / MeleeUnits.ToPixels;
		public static float PxToUnitsY(float py, int originPxY) => (originPxY - py) / MeleeUnits.ToPixels;
		public static float UnitsToPxX(float ux, int originPxX) => ux * MeleeUnits.ToPixels + originPxX;
		public static float UnitsToPxY(float uy, int originPxY) => originPxY - uy * MeleeUnits.ToPixels;

		/// <summary>Test-only switches (the control meshes of docs/COLLISION_MELEE.md part 1). The game uses the defaults.</summary>
		public sealed class Options
		{
			/// <summary>CONTROL: flag the whole end line (deck) with 0x200 instead of a 0.05 u stub.</summary>
			public bool WholeLineLedges;
			/// <summary>Step ramps on / off for this build; null = <see cref="StepRampsActive"/> (what the game uses).</summary>
			public bool? StepRamps;
			/// <summary>The fighters' feet for this build; null = <see cref="KeepOut"/>.</summary>
			public List<(float X, float Y)> KeepOut;
			/// <summary>The collision the engine holds; null = <see cref="Installed"/>.</summary>
			public CollisionMesh Installed;
			/// <summary>
			/// Bridge floor gaps up to this many tiles wide for this build; null = <see cref="GapBridgeTilesActive"/>.
			/// 0 (and a null gate) leaves today's meshes: the bench and the old tests do not set the gate. Holes wider than
			/// the value stay open (the game asks for 1).
			/// </summary>
			public int? GapBridgeTiles;
			/// <summary>
			/// Hole diagnostics for this build (HoleDiagPolicy.cs): called once at the end of the gap pass with what the pass decided about the holes near
			/// the fighters (<see cref="KeepOut"/>). null = <see cref="HoleDiagHook"/>. The pass decides the same with or without it.
			/// </summary>
			public Action<HoleDiagBatch> HoleDiag;
			/// <summary>With <see cref="HoleDiag"/>: report every hole near a fighter, the bridged ones too (the hole watch's replay). false = only the rejected ones.</summary>
			public bool HoleDiagAll;
		}

		/// <summary>
		/// D-user-terrasmash-stepup (docs/COLLISION_MELEE.md "Escalones como rampa en Terrasmash"): when true, Build turns every
		/// 1-block or half-block step whose top goes on as a floor into a 45 degree floor (the angle of Terraria's hammered slopes),
		/// so Melee's own floor walker carries a walking, running or dashing fighter up and down it. Set by TileCollisionStreaming
		/// (Terrasmash without an arena anchor); null (the bench, the tests, the original modes) = off: the plain tile collision.
		/// </summary>
		public static Func<bool> StepRampsGate;
		public static bool StepRampsActive => StepRampsGate != null && StepRampsGate();

		/// <summary>
		/// How many tiles wide a floor gap is bridged (docs/COLLISION_MELEE.md "Huecos de 1 tile").
		/// TileCollisionStreaming.Load sets it to 1 for every mode that builds collision from Terraria tiles.
		/// Null (the bench, the old tests) is 0: off, so today's hashes stay. Narrow it to Terrasmash without an
		/// anchor by changing that one line to "() => StepRampsWanted() ? 1 : 0".
		/// </summary>
		public static Func<int> GapBridgeGate;
		public static int GapBridgeTilesActive => GapBridgeGate?.Invoke() ?? 0;

		/// <summary>
		/// World px (+Y down) of every fighter's feet, refreshed each tick by TileCollisionStreaming. A step ramp whose virtual solid
		/// holds one of them (the step formed under a fighter: the top block of a 2-block wall broken, the gate switched on) is not
		/// made yet: the fighter would be inside the new solid and Melee loses it there (synthetic runs, docs/COLLISION_MELEE.md
		/// "Escalones como rampa en Terrasmash": 18 of 234 fell through the terrain). The step stays a plain step until a build finds
		/// the corner empty (<see cref="CollisionMesh.DeferredRamps"/> makes the streamer look again every poll). Only NEW ramps wait:
		/// one the engine already holds (<see cref="Installed"/>) is kept whoever stands near it (a fighter landing on it dips under
		/// its line for a frame or two; removing it then would only make it flicker).
		/// </summary>
		public static readonly List<(float X, float Y)> KeepOut = new();

		/// <summary>The collision the engine holds now (TileCollisionStreaming, every tick): its ramps are never deferred.</summary>
		public static CollisionMesh Installed;

		/// <summary>
		/// Hole diagnostics (HoleDiagLog installs it; null = off: the bench and the old tests). Called at the end of a gap pass that found a hole near a
		/// fighter (<see cref="KeepOut"/>) which it did not bridge, with the verdict of every filter. Nothing about the mesh depends on it.
		/// </summary>
		public static Action<HoleDiagBatch> HoleDiagHook;
		/// <summary>How many times a hole-diagnostics sink threw (swallowed: the build goes on).</summary>
		public static int HoleDiagErrors;

		// ---------------------------------------------------------------- the shapes

		private const byte H0 = 1, H1 = 2, HAll = 3;   // halves of a cell side: first (left / upper) and second

		/// <summary>Solid halves of the top side of a cell.</summary>
		private static byte TopMask(TileCell c) => c switch
		{
			TileCell.Solid or TileCell.SlopeUpLeft or TileCell.SlopeUpRight => HAll,
			_ => 0,
		};

		private static byte BottomMask(TileCell c) => c switch
		{
			TileCell.Solid or TileCell.HalfBlock or TileCell.SlopeDownLeft or TileCell.SlopeDownRight => HAll,
			_ => 0,
		};

		private static byte LeftMask(TileCell c) => c switch
		{
			TileCell.Solid or TileCell.SlopeDownLeft or TileCell.SlopeUpLeft => HAll,
			TileCell.HalfBlock => H1,
			_ => 0,
		};

		private static byte RightMask(TileCell c) => c switch
		{
			TileCell.Solid or TileCell.SlopeDownRight or TileCell.SlopeUpRight => HAll,
			TileCell.HalfBlock => H1,
			_ => 0,
		};

		private static bool IsSolidShape(TileCell c) => c is TileCell.Solid or TileCell.HalfBlock or TileCell.SlopeDownLeft
			or TileCell.SlopeDownRight or TileCell.SlopeUpLeft or TileCell.SlopeUpRight;

		private static bool IsPlatformShape(TileCell c) => c is TileCell.Platform or TileCell.PlatformSlopeDownLeft or TileCell.PlatformSlopeDownRight or TileCell.PlatformNoLedge;

		/// <summary>True if the cell has no solid part at all (empty or a platform): room for a hanging fighter.</summary>
		public static bool IsOpen(TileCell c) => !IsSolidShape(c);

		/// <summary>Is the point (fx, fy) px from the cell's top-left corner (+Y down) strictly inside its solid?</summary>
		public static bool InsideShape(TileCell c, float fx, float fy)
		{
			const float e = 0.001f;
			if (fy <= e)
				return false;   // on the cell's top edge: on the surface, not inside
			return c switch
			{
				TileCell.Solid => true,
				TileCell.HalfBlock => fy > TilePx / 2 + e,
				TileCell.SlopeDownLeft => fy > fx + e,
				TileCell.SlopeDownRight => fy > TilePx - fx + e,
				TileCell.SlopeUpLeft => fy < TilePx - fx - e,
				TileCell.SlopeUpRight => fy < fx - e,
				_ => false,
			};
		}

		/// <summary>The y (px from the cell's top, +Y down) of the top of the cell's solid at fx.</summary>
		public static float SurfaceY(TileCell c, float fx) => c switch
		{
			TileCell.HalfBlock => TilePx / 2,
			TileCell.SlopeDownLeft => fx,
			TileCell.SlopeDownRight => TilePx - fx,
			_ => 0f,
		};

		// ---------------------------------------------------------------- the builder

		private struct Seg
		{
			public int P0, P1;      // lattice points (half tiles): p = y * W2 + x
			public sbyte Dx, Dy;    // direction in the lattice, +Y down
			public byte Kind;
			public bool Plat;
			public bool NoLedge;    // big-battlefield: a piece of a PlatformNoLedge cell
			public int Comp;        // union-find root of the owning cell
			public int Cell;        // the owning cell (step ramps join components after the pieces exist)
		}

		private sealed class LineRec
		{
			public long K0, K1;     // vertex keys: a lattice point, or StubKey | stub index
			public int Kind;
			public bool Plat, Ledge, Diagonal;
			public bool NoLedge;    // big-battlefield: a PlatformNoLedge line: its ends never get the 0x200 stub
			public int Comp;
			public int Prev = -1, Next = -1;
			public int Index;       // final index
		}

		/// <summary>One step of the step-ramp pass: its riser at lattice x = X from Yb up L half tiles, rising Dir (+1 right, -1 left).</summary>
		private sealed class StepSite
		{
			public int Dir, X, Yb, L, StepCell, FloorCell, Partner = -1;
			public int[] Riser, Floor, Cont;
			public long Key;
			public bool Dead;
		}

		private const long StubKey = 1L << 40;

		/// <summary>
		/// Process-lifetime lab autotest switch, fixed at the first use of this type (after mod load, when
		/// <c>Main.SavePath</c> is already set). True only when both lab variables are the ordinal string "1" and the
		/// save folder is a lab save (<c>LabPaths.LabArmedFor</c>). An empty or invalid SavePath is false, so a
		/// normal game never takes a branch that starts here. MELEE_MOD is the mod build; Terraria-free suites compile
		/// this file without a game assembly and take the false branch.
		/// </summary>
		public static readonly bool LabArmed = // at-p3-inert-labarmed
#if MELEE_MOD
			global::MeleeTerraria.Common.Debug.LabPaths.LabArmedFor(Environment.GetEnvironmentVariable, LabSaveFull());
#else
			false;
#endif

#if MELEE_MOD
		/// <summary>Full path of <c>Main.SavePath</c>. Null when it is empty or not a path.</summary>
		static string LabSaveFull()
		{
			try
			{
				string path = Terraria.Main.SavePath;
				if (string.IsNullOrEmpty(path))
					return null;
				return System.IO.Path.GetFullPath(path);
			}
			catch
			{
				return null;
			}
		}
#endif

		/// <summary>Lab autotest (D15). Timestamps <see cref="Build"/> only while a run is armed, and only when <see cref="LabArmed"/>.</summary>
		public static bool PhaseArmed;
		static long _phaseConvertTicks;

		/// <summary>Milliseconds spent in <see cref="Build"/> since the last take, then cleared.</summary>
		public static double TakePhaseConvert()
		{
			long t = _phaseConvertTicks;
			_phaseConvertTicks = 0;
			return t * 1000.0 / Stopwatch.Frequency;
		}

		/// <summary>
		/// Builds the collision of a grid[w, h] (x right, y DOWN, as Terraria) whose cell [0, 0] is world tile
		/// (tileX, tileY). Returns null with the reason if the result does not fit the engine's limits minus the ghost
		/// reserve (<see cref="BuildMaxVerts"/> vertices, <see cref="BuildMaxLines"/> lines, 256 joints): the caller shrinks
		/// the window, nothing is ever truncated in silence.
		/// </summary>
		public static CollisionMesh Build(TileCell[,] grid, int tileX, int tileY, int originPxX, int originPxY, out string why)
			=> Build(grid, tileX, tileY, originPxX, originPxY, null, out why);

		public static CollisionMesh Build(TileCell[,] grid, int tileX, int tileY, int originPxX, int originPxY, Options opt, out string why)
		{
			if (LabArmed) // at-p3-inert-convert
			{
				if (!PhaseArmed)
					return BuildCore(grid, tileX, tileY, originPxX, originPxY, opt, out why);
				long t0 = Stopwatch.GetTimestamp();
				try
				{
					return BuildCore(grid, tileX, tileY, originPxX, originPxY, opt, out why);
				}
				finally
				{
					_phaseConvertTicks += Stopwatch.GetTimestamp() - t0;
				}
			}
			return BuildCore(grid, tileX, tileY, originPxX, originPxY, opt, out why); // at-p3-inert-convert-plain
		}

		static CollisionMesh BuildCore(TileCell[,] grid, int tileX, int tileY, int originPxX, int originPxY, Options opt, out string why)
		{
			why = null;
			int w = grid.GetLength(0), h = grid.GetLength(1);
			int W2 = 2 * w + 1, H2 = 2 * h + 1;
			int Pt(int x, int y) => y * W2 + x;

			// ---- components (union-find over cells)
			var parent = new int[w * h];
			var minCell = new int[w * h];
			for (int k = 0; k < parent.Length; k++) { parent[k] = k; minCell[k] = k; }
			int Find(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
			void Union(int a, int b)
			{
				a = Find(a); b = Find(b);
				if (a == b) return;
				if (minCell[a] > minCell[b]) (a, b) = (b, a);
				parent[b] = a;
			}
			int Cell(int i, int j) => j * w + i;

			var slopeEnds = new Dictionary<int, int>();
			var platEnds = new Dictionary<int, int>();
			void Weld(Dictionary<int, int> ends, int p, int cell)
			{
				if (ends.TryGetValue(p, out int other)) Union(other, cell);
				else ends[p] = cell;
			}
			for (int j = 0; j < h; j++)
			for (int i = 0; i < w; i++)
			{
				TileCell c = grid[i, j];
				int me = Cell(i, j);
				if (IsSolidShape(c))
				{
					if (i + 1 < w && (RightMask(c) & LeftMask(grid[i + 1, j])) != 0) Union(me, Cell(i + 1, j));
					if (j + 1 < h && (BottomMask(c) & TopMask(grid[i, j + 1])) != 0) Union(me, Cell(i, j + 1));
					switch (c)
					{
						case TileCell.SlopeDownLeft: case TileCell.SlopeUpRight:
							Weld(slopeEnds, Pt(2 * i, 2 * j), me); Weld(slopeEnds, Pt(2 * i + 2, 2 * j + 2), me); break;
						case TileCell.SlopeDownRight: case TileCell.SlopeUpLeft:
							Weld(slopeEnds, Pt(2 * i, 2 * j + 2), me); Weld(slopeEnds, Pt(2 * i + 2, 2 * j), me); break;
					}
				}
				else if (IsPlatformShape(c))
				{
					switch (c)
					{
						case TileCell.Platform: case TileCell.PlatformNoLedge: Weld(platEnds, Pt(2 * i, 2 * j), me); Weld(platEnds, Pt(2 * i + 2, 2 * j), me); break;
						case TileCell.PlatformSlopeDownLeft: Weld(platEnds, Pt(2 * i, 2 * j), me); Weld(platEnds, Pt(2 * i + 2, 2 * j + 2), me); break;
						case TileCell.PlatformSlopeDownRight: Weld(platEnds, Pt(2 * i, 2 * j + 2), me); Weld(platEnds, Pt(2 * i + 2, 2 * j), me); break;
					}
				}
			}

			// ---- edge pieces, half a tile each, solid on the right
			var segs = new List<Seg>(1024);
			void Add(int x0, int y0, int x1, int y1, int kind, bool plat, int cell)
			{
				segs.Add(new Seg
				{
					P0 = Pt(x0, y0), P1 = Pt(x1, y1), Dx = (sbyte)(x1 - x0), Dy = (sbyte)(y1 - y0),
					Kind = (byte)kind, Plat = plat, Comp = Find(cell), Cell = cell,
					NoLedge = plat && grid[cell % w, cell / w] == TileCell.PlatformNoLedge,
				});
			}
			// Floors and ceilings on horizontal cell borders (row border y = j between cells j-1 and j).
			for (int j = 1; j < h; j++)
			for (int i = 0; i < w; i++)
			{
				byte top = BottomMask(grid[i, j - 1]), bottom = TopMask(grid[i, j]);
				for (int k = 0; k < 2; k++)
				{
					byte bit = (byte)(1 << k);
					if ((bottom & bit) != 0 && (top & bit) == 0)
						Add(2 * i + k, 2 * j, 2 * i + k + 1, 2 * j, KindFloor, false, Cell(i, j));
					else if ((top & bit) != 0 && (bottom & bit) == 0)
						Add(2 * i + k + 1, 2 * j, 2 * i + k, 2 * j, KindCeiling, false, Cell(i, j - 1));
				}
			}
			// Walls on vertical cell borders (x = i between cells i-1 and i).
			for (int i = 1; i < w; i++)
			for (int j = 0; j < h; j++)
			{
				byte left = RightMask(grid[i - 1, j]), right = LeftMask(grid[i, j]);
				for (int k = 0; k < 2; k++)
				{
					byte bit = (byte)(1 << k);
					if ((left & bit) != 0 && (right & bit) == 0)
						Add(2 * i, 2 * j + k, 2 * i, 2 * j + k + 1, KindRightWall, false, Cell(i - 1, j));
					else if ((right & bit) != 0 && (left & bit) == 0)
						Add(2 * i, 2 * j + k + 1, 2 * i, 2 * j + k, KindLeftWall, false, Cell(i, j));
				}
			}
			// Inside the cells: hypotenuses, the top of a half block, and the platforms.
			for (int j = 0; j < h; j++)
			for (int i = 0; i < w; i++)
			{
				int x = 2 * i, y = 2 * j, me = Cell(i, j);
				bool coveredL = j > 0 && (BottomMask(grid[i, j - 1]) & H0) != 0;
				bool coveredR = j > 0 && (BottomMask(grid[i, j - 1]) & H1) != 0;
				switch (grid[i, j])
				{
					case TileCell.HalfBlock:
						Add(x, y + 1, x + 1, y + 1, KindFloor, false, me); Add(x + 1, y + 1, x + 2, y + 1, KindFloor, false, me); break;
					case TileCell.SlopeDownLeft:
						Add(x, y, x + 1, y + 1, KindFloor, false, me); Add(x + 1, y + 1, x + 2, y + 2, KindFloor, false, me); break;
					case TileCell.SlopeDownRight:
						Add(x, y + 2, x + 1, y + 1, KindFloor, false, me); Add(x + 1, y + 1, x + 2, y, KindFloor, false, me); break;
					case TileCell.SlopeUpLeft:
						Add(x + 2, y, x + 1, y + 1, KindCeiling, false, me); Add(x + 1, y + 1, x, y + 2, KindCeiling, false, me); break;
					case TileCell.SlopeUpRight:
						Add(x + 2, y + 2, x + 1, y + 1, KindCeiling, false, me); Add(x + 1, y + 1, x, y, KindCeiling, false, me); break;
					case TileCell.Platform:
					case TileCell.PlatformNoLedge:
						// The top of a platform facing unknown (top row) is unknown too; a solid sitting on it covers it.
						if (j == 0) break;
						if (!coveredL) Add(x, y, x + 1, y, KindFloor, true, me);
						if (!coveredR) Add(x + 1, y, x + 2, y, KindFloor, true, me);
						break;
					case TileCell.PlatformSlopeDownLeft:
						Add(x, y, x + 1, y + 1, KindFloor, true, me); Add(x + 1, y + 1, x + 2, y + 2, KindFloor, true, me); break;
					case TileCell.PlatformSlopeDownRight:
						Add(x, y + 2, x + 1, y + 1, KindFloor, true, me); Add(x + 1, y + 1, x + 2, y, KindFloor, true, me); break;
				}
			}

			// ---- 1-tile hole bridges, then step ramps. Bridges first: a rim that would become a ramp down into the hole
			// is a floor instead, and a 1-tile step beside the hole becomes a ramp that leaves the bridge (hb-order).
			bool stepRamps = opt?.StepRamps ?? StepRampsActive;
			int nRamps = 0, nBridges = 0, nDeferred = 0;
			long[] madeKeys = null;
			int nGaps = 0, nGapDeferred = 0;
			List<float> gapRegions = null;
			long[] gapKeys = null;
			var underBridge = new List<(int X0, int X1, int Y)>();
			var deferredSpanPx = new List<float>();
			var deferredRegionPx = new List<float>();   // kirby-stuck: the same holes with their depth (CollisionMesh.DeferredGapRegions)
			int gapTiles = opt?.GapBridgeTiles ?? GapBridgeTilesActive;
			bool gapBeforeRamps = true; // hb-order
			void RunGaps()
			{
				if (gapTiles <= 0)
					return;
				gapRegions = new List<float>();
				GapBridgePass(gapTiles, gapRegions, out nGaps, out nGapDeferred);
			}
			if (gapBeforeRamps)
				RunGaps();
			List<float> rampRegions = stepRamps ? StepRampPass(out nRamps, out nBridges, out nDeferred) : null;
			if (!gapBeforeRamps)
				RunGaps();
			if (gapRegions != null && gapRegions.Count > 0)
			{
				rampRegions ??= new List<float>();
				rampRegions.AddRange(gapRegions);
				var allKeys = new List<long>(madeKeys ?? Array.Empty<long>());
				allKeys.AddRange(gapKeys ?? Array.Empty<long>());
				allKeys.Sort();
				madeKeys = allKeys.ToArray();
			}
			// Installed bridge surfaces (the first four of each ramp-region quintuple). Deferred spans stay on deferredSpanPx.
			float[] SurfaceSpans(List<float> regions)
			{
				if (regions == null || regions.Count < 5)
					return null;
				var spans = new float[regions.Count / 5 * 4];
				for (int i = 0, o = 0; i + 4 < regions.Count; i += 5, o += 4)
				{
					spans[o] = regions[i];
					spans[o + 1] = regions[i + 1];
					spans[o + 2] = regions[i + 2];
					spans[o + 3] = regions[i + 3];
				}
				return spans;
			}

			// A floor across a 1-tile gap of any depth, between floor ends at the same height or half a tile apart, or from
			// a floor end to a solid face that rises past it (and the mirror: a face coming down, then the gap, then a floor).
			// Terraria's player (20 px) never drops into a 16 px hole; Melee holds a fighter by the ECB bottom alone. The hole
			// stays in the tiles. Wider holes are not bridged. Trim of the hole walls under the bridge ends is always on.
			void GapBridgePass(int requested, List<float> regions, out int made, out int deferred)
			{
				made = deferred = 0;
				if (requested <= 0)
					return;
				int maxTiles = requested; // hb-width
				int nDef = 0;
				bool trimHoleWalls = true; // hb-trim
				bool deferGap = true; // hb-defer
				bool halfTileRims = true; // hb-half
				bool deeperThanRims = true; // hb-deeper
				List<(float X, float Y)> keepOut = opt?.KeepOut ?? KeepOut;
				long[] held = (opt?.Installed ?? Installed)?.RampKeys;
				// Hole diagnostics: only a build with a sink and a fighter in the keep-out collects anything; the decisions below do not read it.
				Action<HoleDiagBatch> hdSink = opt?.HoleDiag ?? HoleDiagHook;
				HoleDiagCollector hd = hdSink != null && keepOut.Count > 0 ? new HoleDiagCollector(keepOut, tileX, tileY, opt?.HoleDiagAll ?? false) : null;
				var outAt = new Dictionary<int, List<int>>();
				var inAt = new Dictionary<int, List<int>>();
				for (int s = 0; s < segs.Count; s++)
				{
					if (!outAt.TryGetValue(segs[s].P0, out var o)) outAt[segs[s].P0] = o = new List<int>(2);
					o.Add(s);
					if (!inAt.TryGetValue(segs[s].P1, out var e)) inAt[segs[s].P1] = e = new List<int>(2);
					e.Add(s);
				}
				bool OnLattice(int x, int y) => x >= 0 && y >= 0 && x < W2 && y < H2;
				int FloorAt(Dictionary<int, List<int>> at, int x, int y)
				{
					if (!OnLattice(x, y) || !at.TryGetValue(Pt(x, y), out var l)) return -1;
					foreach (int s in l) if (segs[s].Kind == KindFloor) return s;
					return -1;
				}
				bool WallAt2(Dictionary<int, List<int>> at, int x, int y, int kind)
				{
					if (!OnLattice(x, y) || !at.TryGetValue(Pt(x, y), out var l)) return false;
					foreach (int s in l) if (segs[s].Kind == kind && !segs[s].Plat && segs[s].Dx == 0) return true;
					return false;
				}
				// A half-tile square (top-left lattice corner qx, qy) with nothing collidable in it. Outside the grid is not free.
				bool FreeSq(int qx, int qy)
				{
					if (qx < 0 || qy < 0 || qx >= 2 * w || qy >= 2 * h) return false;
					TileCell c = grid[qx >> 1, qy >> 1];
					return c == TileCell.Empty || (c == TileCell.HalfBlock && (qy & 1) == 0);
				}
				// A floor end (segEnd) or start at lattice point (lx, ly) with a platform in the tile right above it: 16 px of headroom, so no
				// fighter stands there. Not a rim to bridge from or to (the solid cell under a platform is such a floor; first build-check run,
				// mixed rims). A half-block top (odd ly) has its own cell's upper half empty above it.
				bool CoveredByPlatform(int lx, int ly, bool segEnd)
				{
					if ((ly & 1) != 0)
						return false;
					int col = (segEnd ? lx - 1 : lx) >> 1, row = (ly >> 1) - 1;
					return col >= 0 && row >= 0 && col < w && row < h && IsPlatformShape(grid[col, row]);
				}
				// First blocked half-square row at or under row y in half-column qx (2 * h: open to the bottom of the window).
				int ColFloor(int qx, int y)
				{
					for (int r = y; r < 2 * h; r++)
						if (!FreeSq(qx, r)) return r;
					return 2 * h;
				}
				float WX(int lx) => tileX * TilePx + lx * (TilePx / 2);
				float WY(int ly) => tileY * TilePx + ly * (TilePx / 2);
				// Tag 8 or 9: the low bits of a ramp key are (L << 1) | dir with L <= 2, so 2..5. These do not collide.
				long KeyOf(int x, int y, int tag) => ((long)(tileX * 2 + x) << 32) | ((long)(uint)(tileY * 2 + y) << 4) | (long)tag;
				var usedRight = new HashSet<int>();
				var made2 = new List<(int X0, int Y0, int X1, int Y1, bool Plat, int CellL, int CellR, long Key, int Bottom)>();
				var keys = new List<long>();
				int BottomOf(int x0, int x1, int y)
				{
					for (int r = y; r < 2 * h; r++)
						for (int c = x0; c < x1; c++)
							if (!FreeSq(c, r)) return r;
					return 2 * h;
				}
				bool Occupied(int x0, int y0, int x1, int y1, int bottom)
				{
					float fx0 = WX(x0), fx1 = WX(x1), fy0 = WY(y0), fy1 = WY(y1), fb = WY(bottom) + TilePx;
					foreach (var (px, py) in keepOut)
					{
						if (px <= fx0 - TilePx || px >= fx1 + TilePx) continue;
						float cx = Math.Clamp(px, fx0, fx1), sy = fy0 + (fy1 - fy0) * (cx - fx0) / (fx1 - fx0);
						if (py > sy + 0.5f && py < fb) return true;
					}
					return false;
				}
				void Take(int x0, int y0, int x1, int y1, bool plat, int cellL, int cellR, int tag)
				{
					long key = KeyOf(x0, y0, tag);
					int bottom = BottomOf(x0, x1, Math.Max(y0, y1));
					bool fresh = held == null || Array.BinarySearch(held, key) < 0; // hb-installed
					if (hd != null)
						hd.Taken(tag == 8 ? 1 : 2, x0, y0, x1, y1, bottom, fresh, deferGap && keepOut.Count > 0 && fresh && Occupied(x0, y0, x1, y1, bottom));
					if (deferGap && keepOut.Count > 0 && fresh && Occupied(x0, y0, x1, y1, bottom))
					{
						nDef++;
						deferredSpanPx.Add(WX(x0));
						deferredSpanPx.Add(WY(y0));
						deferredSpanPx.Add(WX(x1));
						deferredSpanPx.Add(WY(y1));
						deferredRegionPx.AddRange(new[] { WX(x0), WY(y0), WX(x1), WY(y1), WY(bottom) });
						return;
					}
					made2.Add((x0, y0, x1, y1, plat, cellL, cellR, key, bottom));
				}

				// 1. From every floor end that drops (a solid floor whose own wall goes down, or a platform end) to the right.
				int n0 = segs.Count;
				for (int s = 0; s < n0; s++)
				{
					Seg a = segs[s];
					if (a.Kind != KindFloor) continue;
					int x = a.P1 % W2, y = a.P1 / W2;
					if (FloorAt(outAt, x, y) >= 0) continue;                         // the chain goes on
					if (CoveredByPlatform(x, y, true))                               // a platform right above this floor: not a rim
					{
						if (hd != null && FreeSq(x, y) && FreeSq(x + 1, y)) hd.Note(HoleWhy.LeftCovered, 1, x, y, x + 2, y, 0, 0);
						continue;
					}
					bool solidL = !a.Plat;
					if (solidL && !WallAt2(outAt, x, y, KindRightWall))              // not a drop (it meets a rising wall)
					{
						if (hd != null && FreeSq(x, y) && FreeSq(x + 1, y)) hd.Note(HoleWhy.LeftNoDrop, 1, x, y, x + 2, y, 0, 0);
						continue;
					}
					int holeFloor = int.MaxValue;
					for (int g = 1; g <= maxTiles; g++)
					{
						int qx = x + 2 * g;
						if (qx >= W2 || !FreeSq(qx - 2, y) || !FreeSq(qx - 1, y))
						{
							if (hd != null && (qx >= W2 || g > 1)) hd.Note(qx >= W2 ? HoleWhy.WindowEdge : HoleWhy.HoleBlocked, 1, x, y, qx, y, 0, 0);
							break;
						}
						holeFloor = Math.Min(holeFloor, Math.Min(ColFloor(qx - 2, y), ColFloor(qx - 1, y)));
						bool slot1 = hd != null && (!FreeSq(qx, y) || !FreeSq(qx + 1, y));   // hole diagnostics: a wall on the far side, so a 1-tile slot and not a wider pit
						bool done = false;
						foreach (int dy in halfTileRims ? new[] { 0, -1, 1 } : new[] { 0 })
						{
							int yq = y + dy;
							if (dy < 0 && (!FreeSq(qx - 2, yq) || !FreeSq(qx - 1, yq))) continue;
							if (deeperThanRims && holeFloor <= Math.Max(y, yq))             // deeper than both rims (a half block is not a hole)
							{
								if (slot1) hd.Note(HoleWhy.NotDeeper, 1, x, y, qx, yq, dy, holeFloor);
								continue;
							}
							int b = FloorAt(outAt, qx, yq);
							if (b < 0 || FloorAt(inAt, qx, yq) >= 0 || usedRight.Contains(Pt(qx, yq)) || CoveredByPlatform(qx, yq, false))
							{
								if (slot1)
									hd.Note(b < 0 ? (qx >= 2 * w ? HoleWhy.WindowEdge : HoleWhy.NoRightFloor) : FloorAt(inAt, qx, yq) >= 0 ? HoleWhy.RightChain : usedRight.Contains(Pt(qx, yq)) ? HoleWhy.RightUsed : HoleWhy.RightCovered, 1, x, y, qx, yq, dy, holeFloor);
								continue;
							}
							bool solidR = !segs[b].Plat;
							if (solidR && !WallAt2(inAt, qx, yq, KindLeftWall))
							{
								if (slot1) hd.Note(HoleWhy.RightNoDrop, 1, x, y, qx, yq, dy, holeFloor);
								continue;
							}
							usedRight.Add(Pt(qx, yq));
							// Platform only when BOTH rims are platforms. A solid rim and a platform rim is a solid floor.
							bool bothPlatforms = !solidL && !solidR; // hb-both-plat
							Take(x, y, qx, yq, bothPlatforms, a.Cell, segs[b].Cell, 8);
							done = true;
							break;
						}
						if (done) break;
						// A solid face rising past the rim at qx (the hole is a slot beside a taller wall).
						if (solidL && holeFloor > y && WallAt2(inAt, qx, y, KindLeftWall) && WallAt2(outAt, qx, y, KindLeftWall))
						{
							Take(x, y, qx, y, false, a.Cell, a.Cell, 8);
							break;
						}
						if (slot1) hd.Note(HoleWhy.NoBridge, 1, x, y, qx, y, 0, holeFloor);   // nothing was taken for this hole: the lines above say which filter stopped each rim
					}
				}
				// 2. Mirror: a solid face coming down past the rim, then a gap, then a rising floor start not used yet.
				for (int s = 0; s < n0; s++)
				{
					Seg b = segs[s];
					if (b.Kind != KindFloor || b.Plat) continue;
					int qx = b.P0 % W2, y = b.P0 / W2;
					if (FloorAt(inAt, qx, y) >= 0 || !WallAt2(inAt, qx, y, KindLeftWall) || usedRight.Contains(Pt(qx, y)) || CoveredByPlatform(qx, y, false))
					{
						// a platform right above the right rim (a rim the first pass already used is the same hole, not a rejection)
						if (hd != null && FreeSq(qx - 2, y) && FreeSq(qx - 1, y) && FloorAt(inAt, qx, y) < 0 && WallAt2(inAt, qx, y, KindLeftWall) && !usedRight.Contains(Pt(qx, y)))
							hd.Note(HoleWhy.RightCovered, 2, qx - 2, y, qx, y, 0, 0);
						continue;
					}
					for (int g = 1; g <= maxTiles; g++)
					{
						int x = qx - 2 * g;
						if (x < 0 || !FreeSq(x, y) || !FreeSq(x + 1, y))
						{
							if (hd != null && (x < 0 || g > 1)) hd.Note(x < 0 ? HoleWhy.WindowEdge : HoleWhy.HoleBlocked, 2, x, y, qx, y, 0, 0);
							break;
						}
						bool slot2 = hd != null && (!FreeSq(x - 1, y) || !FreeSq(x - 2, y));   // hole diagnostics: a wall on the far side (the left one)
						if (Math.Min(ColFloor(x, y), ColFloor(x + 1, y)) <= y)
						{
							if (slot2) hd.Note(HoleWhy.NotDeeper, 2, x, y, qx, y, 0, Math.Min(ColFloor(x, y), ColFloor(x + 1, y)));
							break;
						}
						if (FloorAt(inAt, x, y) >= 0)
						{
							if (slot2) hd.Note(HoleWhy.LeftChain, 2, x, y, qx, y, 0, 0);
							break;
						}
						if (WallAt2(inAt, x, y, KindRightWall) && WallAt2(outAt, x, y, KindRightWall))
						{
							usedRight.Add(Pt(qx, y));
							Take(x, y, qx, y, false, b.Cell, b.Cell, 9);
							break;
						}
						if (slot2) hd.Note(x <= 0 ? HoleWhy.WindowEdge : HoleWhy.NoLeftFace, 2, x, y, qx, y, 0, 0);   // x <= 0: the left rim is outside the window
					}
				}

				hd?.Flush(grid, w, h, hdSink);
				deferred = nDef;
				if (made2.Count == 0)
					return;
				int nBefore = segs.Count;
				var gone = new bool[nBefore];
				void MarkWall(Dictionary<int, List<int>> at, int x, int y, int kind, bool atStart)
				{
					if (!OnLattice(x, y) || !at.TryGetValue(Pt(x, y), out var list)) return;
					foreach (int s in list)
					{
						if ((uint)s >= (uint)nBefore) continue;
						Seg g = segs[s];
						if (g.Dx != 0 || g.Plat || g.Kind != kind) continue;
						if ((atStart ? g.P0 : g.P1) == Pt(x, y)) gone[s] = true;
					}
				}
				foreach (var t in made2)
				{
					// Both rim cells share a component, solid or platform, so the bridge and the two floors are one chain
					// (one line when the material matches). A mixed rim is a solid bridge: it merges with the solid side.
					bool joinRims = true; // hb-join
					if (joinRims)
						Union(t.CellL, t.CellR);
					int len = t.X1 - t.X0;
					if (t.Y0 == t.Y1)
						for (int k = 0; k < len; k++) Add(t.X0 + k, t.Y0, t.X0 + k + 1, t.Y0, KindFloor, t.Plat, t.CellL);
					else
						Add(t.X0, t.Y0, t.X1, t.Y1, KindFloor, t.Plat, t.CellL);
					if (trimHoleWalls)
					{
						// Top half-tile of each hole wall under a bridge end: no wall vertex on the deck (the half-block rim needs this).
						MarkWall(outAt, t.X0, t.Y0, KindRightWall, true);
						MarkWall(inAt, t.X1, t.Y1, KindLeftWall, false);
					}
					regions.AddRange(new[] { WX(t.X0), WY(t.Y0), WX(t.X1), WY(t.Y1), WY(t.Bottom) });
					underBridge.Add((t.X0, t.X1, Math.Min(t.Y0, t.Y1)));
					keys.Add(t.Key);
					made++;
				}
				var kept = new List<Seg>(segs.Count);
				for (int s = 0; s < segs.Count; s++)
				{
					if (s < gone.Length && gone[s]) continue;
					Seg g = segs[s];
					g.Comp = Find(g.Cell);
					kept.Add(g);
				}
				segs.Clear();
				segs.AddRange(kept);
				keys.Sort();
				gapKeys = keys.ToArray();
			}

			// Every riser of 1 or 2 half tiles (a half-block or 1-block step) whose top goes on as a solid floor, with a flat solid
			// floor of the same length in front of it and nothing in the corner between them, is replaced by a 45 degree floor from
			// that floor up to the step's top corner: the riser and the floor under the ramp go, the two pieces of the hypotenuse come.
			// The virtual solid is open space in Terraria (the fighter's feet float up to one tile over the old floor there). Taller
			// risers stay walls with their ledges; a ramp whose foot would be a ledge corner is not made; two ramps that would cross
			// (a one-tile pit between two such steps) become one floor from rim to rim. Platforms are never part of a ramp.
			List<float> StepRampPass(out int ramps, out int bridges, out int deferred)
			{
				ramps = bridges = deferred = 0;
				List<(float X, float Y)> keepOut = opt?.KeepOut ?? KeepOut;
				long[] held = (opt?.Installed ?? Installed)?.RampKeys;
				long KeyOf(int dir, int x, int yb, int L) => ((long)(tileX * 2 + x) << 32) | ((long)(uint)(tileY * 2 + yb) << 4) | ((long)L << 1) | (dir > 0 ? 1L : 0L);
				float WX(int lx) => tileX * TilePx + lx * (TilePx / 2);
				float WY(int ly) => tileY * TilePx + ly * (TilePx / 2);
				// A fighter's feet in the virtual solid: under the ramp's line (by more than 0.5 px), down to 6 tiles under the old floor
				// (Melee's airborne dip; a fighter hanging from the ledge of the 2-block wall whose top just broke: Roy's feet are 36 px
				// under the floor there), and up to a tile beside it (the body around the feet).
				bool Occupied(float x0, float y0, float x1, float y1, float yb)
				{
					foreach (var (px, py) in keepOut)
					{
						if (px <= x0 - TilePx || px >= x1 + TilePx) continue;
						float cx = Math.Clamp(px, x0, x1), sy = y0 + (y1 - y0) * (cx - x0) / (x1 - x0);
						if (py > sy + 0.5f && py < yb + 6f * TilePx) return true;
					}
					return false;
				}
				long Ends(int p0, int p1) => (long)p0 * (W2 * H2) + p1;
				var byEnds = new Dictionary<long, int>(segs.Count);
				var outAt = new Dictionary<int, List<int>>();
				var inAt = new Dictionary<int, List<int>>();
				for (int s = 0; s < segs.Count; s++)
				{
					byEnds.TryAdd(Ends(segs[s].P0, segs[s].P1), s);
					if (!outAt.TryGetValue(segs[s].P0, out var o)) outAt[segs[s].P0] = o = new List<int>(2);
					o.Add(s);
					if (!inAt.TryGetValue(segs[s].P1, out var e)) inAt[segs[s].P1] = e = new List<int>(2);
					e.Add(s);
				}
				int Piece(int x0, int y0, int x1, int y1, int kind)
				{
					if (x0 < 0 || y0 < 0 || x1 < 0 || y1 < 0 || x0 >= W2 || x1 >= W2 || y0 >= H2 || y1 >= H2) return -1;
					return byEnds.TryGetValue(Ends(Pt(x0, y0), Pt(x1, y1)), out int s) && segs[s].Kind == kind && !segs[s].Plat ? s : -1;
				}
				bool Has(Dictionary<int, List<int>> at, int x, int y, int kind, bool solidOnly, int comp)
				{
					if (x < 0 || y < 0 || x >= W2 || y >= H2 || !at.TryGetValue(Pt(x, y), out var list)) return false;
					foreach (int s in list)
						if (segs[s].Kind == kind && (!solidOnly || !segs[s].Plat) && (comp < 0 || segs[s].Comp == comp)) return true;
					return false;
				}
				int[] SolidFloors(Dictionary<int, List<int>> at, int x, int y)
				{
					if (x < 0 || y < 0 || x >= W2 || y >= H2 || !at.TryGetValue(Pt(x, y), out var list)) return Array.Empty<int>();
					var r = new List<int>(2);
					foreach (int s in list)
						if (segs[s].Kind == KindFloor && !segs[s].Plat) r.Add(s);
					return r.ToArray();
				}
				// A half-tile square (top-left lattice corner qx, qy) with nothing in it: an empty cell, or a half block's empty upper half.
				bool Free(int qx, int qy)
				{
					if (qx < 0 || qy < 0 || qx >= 2 * w || qy >= 2 * h) return false;
					TileCell c = grid[qx >> 1, qy >> 1];
					return c == TileCell.Empty || (c == TileCell.HalfBlock && (qy & 1) == 0);
				}

				var sites = new List<StepSite>();
				for (int s = 0; s < segs.Count; s++)
				{
					Seg g = segs[s];
					if (g.Plat || g.Dx != 0 || (g.Kind != KindLeftWall && g.Kind != KindRightWall)) continue;
					int dir = g.Kind == KindLeftWall ? +1 : -1;   // +1: the step rises to the right (a solid's left face, bottom -> top)
					int x = g.P0 % W2, yb = Math.Max(g.P0, g.P1) / W2;
					if ((dir > 0 ? Piece(x, yb + 1, x, yb, KindLeftWall) : Piece(x, yb, x, yb + 1, KindRightWall)) >= 0) continue;   // not the run's lowest piece
					var riser = new List<int>(3);
					for (int k = 0; k < 3; k++)
					{
						int r = dir > 0 ? Piece(x, yb - k, x, yb - k - 1, KindLeftWall) : Piece(x, yb - k - 1, x, yb - k, KindRightWall);
						if (r < 0) break;
						riser.Add(r);
					}
					int L = riser.Count, yt = yb - L;
					if (L < 1 || L > 2) continue;   // 2+ blocks: a wall
					// A riser under a gap bridge (its top at or below the bridge, between the ends) is not a ramp.
					// A step beside the hole, whose top is above the bridge, still becomes a ramp that leaves the bridge.
					bool under = false;
					foreach (var ub in underBridge)
						if (x >= ub.X0 && x <= ub.X1 && yt >= ub.Y) { under = true; break; }
					if (under) continue;
					var floor = new List<int>(2);
					for (int k = 0; k < L; k++)
					{
						int f = dir > 0 ? Piece(x - k - 1, yb, x - k, yb, KindFloor) : Piece(x + k, yb, x + k + 1, yb, KindFloor);
						if (f < 0) break;
						int cell = segs[f].Cell;
						if (grid[cell % w, cell / w] is not (TileCell.Solid or TileCell.HalfBlock)) break;
						floor.Add(f);
					}
					if (floor.Count != L) continue;
					int[] cont = dir > 0 ? SolidFloors(outAt, x, yt) : SolidFloors(inAt, x, yt);
					if (cont.Length == 0) continue;   // the top goes on as a floor
					bool free = dir > 0
						? Free(x - 1, yb - 1) && (L == 1 || (Free(x - 2, yb - 1) && Free(x - 1, yb - 2)))
						: Free(x, yb - 1) && (L == 1 || (Free(x + 1, yb - 1) && Free(x, yb - 2)));
					if (!free) continue;
					int fx = x - dir * L, fc = segs[floor[L - 1]].Comp;   // the ramp's foot: never a ledge corner (no ledge on a 45 degree line)
					if (dir > 0 ? !Has(inAt, fx, yb, KindFloor, false, -1) && Has(inAt, fx, yb, KindLeftWall, true, fc) && HangOpen(Pt(fx, yb), -1)
					            : !Has(outAt, fx, yb, KindFloor, false, -1) && Has(outAt, fx, yb, KindRightWall, true, fc) && HangOpen(Pt(fx, yb), +1))
						continue;
					long key = KeyOf(dir, x, yb, L);
					if (keepOut.Count > 0 && (held == null || Array.BinarySearch(held, key) < 0)
					    && (dir > 0 ? Occupied(WX(x - L), WY(yb), WX(x), WY(yt), WY(yb)) : Occupied(WX(x), WY(yt), WX(x + L), WY(yb), WY(yb))))
					{
						deferred++;   // a new ramp around a fighter's feet: later
						continue;
					}
					sites.Add(new StepSite
					{
						Dir = dir, X = x, Yb = yb, L = L, Riser = riser.ToArray(), Floor = floor.ToArray(), Cont = cont, Key = key,
						StepCell = segs[riser[0]].Cell, FloorCell = segs[floor[0]].Cell,
					});
				}

				// Two sites claiming one square: the one-tile pit (a bridge) or anything else (both stay steps).
				var claim = new Dictionary<int, int>();
				for (int a = 0; a < sites.Count; a++)
				{
					StepSite t = sites[a];
					int sx = t.Dir > 0 ? t.X - 1 : t.X;
					int n2 = t.L == 1 ? 1 : 3;
					for (int q = 0; q < n2; q++)
					{
						int qx = q == 1 ? sx - t.Dir : sx, qy = q == 2 ? t.Yb - 2 : t.Yb - 1;
						int key = qy * (2 * w) + qx;
						if (!claim.TryGetValue(key, out int b)) { claim[key] = a; continue; }
						if (b == a) continue;
						StepSite u = sites[b];
						StepSite left = t.Dir < 0 ? t : u, right = t.Dir < 0 ? u : t;
						bool pit = t.Dir != u.Dir && right.X - left.X == 2 && left.Yb == right.Yb && !t.Dead && !u.Dead
						           && (t.Partner < 0 || t.Partner == b) && (u.Partner < 0 || u.Partner == a)
						           && Free(left.X, left.Yb - 1) && Free(left.X + 1, left.Yb - 1) && Free(left.X, left.Yb - 2) && Free(left.X + 1, left.Yb - 2);
						if (pit)
						{
							t.Partner = b;
							u.Partner = a;
							continue;
						}
						foreach (StepSite d in new[] { t, u })
						{
							d.Dead = true;
							if (d.Partner >= 0) sites[d.Partner].Dead = true;
						}
					}
				}
				// A step's top must still be a floor afterwards: not eaten by a ramp of the other direction (the ramp of a block that
				// overhangs it; a ramp of the same direction is the next stair and joins this one).
				for (bool changed = true; changed;)
				{
					changed = false;
					var owner = new Dictionary<int, int>();
					for (int a = 0; a < sites.Count; a++)
						if (!sites[a].Dead) foreach (int f in sites[a].Floor) owner[f] = a;
					foreach (StepSite t in sites)
					{
						bool top = false;
						foreach (int c in t.Cont)
							top |= !owner.TryGetValue(c, out int o) || sites[o].Dir == t.Dir;
						if (t.Dead || top) continue;
						t.Dead = changed = true;
						if (t.Partner >= 0) sites[t.Partner].Dead = true;
					}
				}

				var gone = new bool[segs.Count];
				var regions = new List<float>();
				foreach (StepSite t in sites)
				{
					if (t.Dead) continue;
					foreach (int r in t.Riser) gone[r] = true;
					foreach (int f in t.Floor) gone[f] = true;
					Union(t.FloorCell, t.StepCell);
					int yt = t.Yb - t.L;
					if (t.Partner >= 0)
					{
						if (t.Dir > 0) continue;   // the pit's left rim (a step rising to the left) lays the bridge
						StepSite u = sites[t.Partner];
						Union(t.StepCell, u.StepCell);
						int yr = u.Yb - u.L;
						if (yt == yr)
						{
							Add(t.X, yt, t.X + 1, yt, KindFloor, false, t.StepCell);
							Add(t.X + 1, yt, t.X + 2, yt, KindFloor, false, t.StepCell);
						}
						else
							Add(t.X, yt, u.X, yr, KindFloor, false, t.StepCell);
						regions.AddRange(new[] { WX(t.X), WY(yt), WX(u.X), WY(yr), WY(t.Yb) });
						bridges++;
						continue;
					}
					for (int k = 0; k < t.L; k++)
					{
						if (t.Dir > 0) Add(t.X - t.L + k, t.Yb - k, t.X - t.L + k + 1, t.Yb - k - 1, KindFloor, false, t.StepCell);
						else Add(t.X + k, yt + k, t.X + k + 1, yt + k + 1, KindFloor, false, t.StepCell);
					}
					if (t.Dir > 0) regions.AddRange(new[] { WX(t.X - t.L), WY(t.Yb), WX(t.X), WY(yt), WY(t.Yb) });
					else regions.AddRange(new[] { WX(t.X), WY(yt), WX(t.X + t.L), WY(t.Yb), WY(t.Yb) });
					ramps++;
				}
				var keys = new List<long>();
				foreach (StepSite t in sites)
					if (!t.Dead) keys.Add(t.Key);
				keys.Sort();
				madeKeys = keys.ToArray();
				if (ramps + bridges == 0)
					return regions;
				var kept = new List<Seg>(segs.Count);
				for (int s = 0; s < segs.Count; s++)
				{
					if (s < gone.Length && gone[s]) continue;
					Seg g = segs[s];
					g.Comp = Find(g.Cell);   // the ramps joined the step to the floor in front of it
					kept.Add(g);
				}
				segs.Clear();
				segs.AddRange(kept);
				return regions;
			}

			// ---- contours: pair the pieces that end at a point with the ones that start there
			int n = segs.Count;
			var segNext = new int[n];
			var segPrev = new int[n];
			Array.Fill(segNext, -1);
			Array.Fill(segPrev, -1);
			var outHead = new Dictionary<int, List<int>>();
			var inHead = new Dictionary<int, List<int>>();
			for (int s = 0; s < n; s++)
			{
				if (!outHead.TryGetValue(segs[s].P0, out var o)) outHead[segs[s].P0] = o = new List<int>(2);
				o.Add(s);
				if (!inHead.TryGetValue(segs[s].P1, out var e)) inHead[segs[s].P1] = e = new List<int>(2);
				e.Add(s);
			}
			var pairs = new List<(int Score, int In, int Out)>();
			foreach (var kv in inHead)
			{
				if (!outHead.TryGetValue(kv.Key, out var outs)) continue;
				var ins = kv.Value;
				if (ins.Count == 1 && outs.Count == 1)
				{
					if (ins[0] != outs[0] && MayPair(segs[ins[0]], segs[outs[0]])) { segNext[ins[0]] = outs[0]; segPrev[outs[0]] = ins[0]; }
					continue;
				}
				pairs.Clear();
				foreach (int a in ins)
					foreach (int b in outs)
						if (a != b && MayPair(segs[a], segs[b])) pairs.Add((PairScore(segs[a], segs[b]), a, b));
				pairs.Sort((p, q) => p.Score != q.Score ? q.Score.CompareTo(p.Score) : p.In != q.In ? p.In.CompareTo(q.In) : p.Out.CompareTo(q.Out));
				foreach (var (_, a, b) in pairs)
				{
					if (segNext[a] >= 0 || segPrev[b] >= 0) continue;
					segNext[a] = b;
					segPrev[b] = a;
				}
			}

			// ---- lines: runs of collinear pieces of one kind, joint and flags
			bool Mergeable(int a, int b)
			{
				Seg x = segs[a], y = segs[b];
				return x.Kind == y.Kind && x.Plat == y.Plat && x.NoLedge == y.NoLedge && x.Comp == y.Comp && x.Dx == y.Dx && x.Dy == y.Dy;
			}
			var lineOf = new int[n];
			Array.Fill(lineOf, -1);
			var lines = new List<LineRec>(n / 2 + 4);
			var firstSegOf = new List<int>(n / 2 + 4);
			var lastSegOf = new List<int>(n / 2 + 4);
			void MakeLine(int s)
			{
				int t = s;
				int li = lines.Count;
				lineOf[s] = li;
				while (segNext[t] >= 0 && segNext[t] != s && lineOf[segNext[t]] < 0 && Mergeable(t, segNext[t]))
				{
					t = segNext[t];
					lineOf[t] = li;
				}
				Seg first = segs[s];
				lines.Add(new LineRec
				{
					K0 = first.P0, K1 = segs[t].P1, Kind = first.Kind, Plat = first.Plat, Comp = first.Comp,
					Diagonal = first.Dx != 0 && first.Dy != 0, NoLedge = first.NoLedge,
				});
				firstSegOf.Add(s);
				lastSegOf.Add(t);
			}
			for (int s = 0; s < n; s++)
				if (lineOf[s] < 0 && (segPrev[s] < 0 || !Mergeable(segPrev[s], s)))
					MakeLine(s);
			for (int s = 0; s < n; s++)
				if (lineOf[s] < 0)
					MakeLine(s);   // a closed run (cannot happen with turns; kept so nothing is lost)
			for (int l = 0; l < lines.Count; l++)
			{
				int a = segPrev[firstSegOf[l]], b = segNext[lastSegOf[l]];
				lines[l].Prev = a >= 0 ? lineOf[a] : -1;
				lines[l].Next = b >= 0 ? lineOf[b] : -1;
			}

			// ---- units of the lattice
			var ux = new float[W2];
			var uy = new float[H2];
			for (int x = 0; x < W2; x++) ux[x] = PxToUnitsX(tileX * TilePx + x * (TilePx / 2), originPxX);
			for (int y = 0; y < H2; y++) uy[y] = PxToUnitsY(tileY * TilePx + y * (TilePx / 2), originPxY);
			var stubX = new List<float>();
			var stubY = new List<float>();
			float KX(long k) => k >= StubKey ? stubX[(int)(k - StubKey)] : ux[(int)(k % W2)];
			float KY(long k) => k >= StubKey ? stubY[(int)(k - StubKey)] : uy[(int)(k / W2)];

			// ---- ledges
			bool HangOpen(long k, int side)
			{
				int px = (int)(k % W2), py = (int)(k / W2);
				if ((px & 1) != 0) return false;
				int cx = side > 0 ? px / 2 : px / 2 - 1, cy = py / 2;
				return cx >= 0 && cx < w && cy >= 0 && cy + 1 < h && IsOpen(grid[cx, cy]) && IsOpen(grid[cx, cy + 1]);
			}
			bool WallAt(Dictionary<int, List<int>> at, long k, int kind, int comp)
			{
				if (k >= StubKey || !at.TryGetValue((int)k, out var list)) return false;
				foreach (int s in list)
					if (segs[s].Kind == kind && segs[s].Comp == comp && !segs[s].Plat) return true;
				return false;
			}
			int baseCount = lines.Count;
			for (int l = 0; l < baseCount; l++)
			{
				LineRec f = lines[l];
				if (f.Kind != KindFloor) continue;
				// A solid floor's chain end (no floor continues it) where a wall of the same solid goes down (right end) or
				// comes up (left end). Read from the pieces, not from the contour links: at a pinch point where several
				// slopes touch, the pairing may join the floor to a ceiling and the wall is still there (attempt 2).
				// big-battlefield: a PlatformNoLedge line (the arena's Big Battlefield platforms) is never grabbable.
				bool right = f.Plat ? f.Next < 0 && !f.NoLedge : (f.Next < 0 || lines[f.Next].Kind != KindFloor) && WallAt(outHead, f.K1, KindRightWall, f.Comp);
				bool left = f.Plat ? f.Prev < 0 && !f.NoLedge : (f.Prev < 0 || lines[f.Prev].Kind != KindFloor) && WallAt(inHead, f.K0, KindLeftWall, f.Comp);
				right = right && HangOpen(f.K1, +1);
				left = left && HangOpen(f.K0, -1);
				if (!right && !left) continue;
				if (opt != null && opt.WholeLineLedges)
				{
					f.Ledge = true;
					continue;
				}
				float x0 = KX(f.K0), y0 = KY(f.K0), x1 = KX(f.K1), y1 = KY(f.K1);
				float len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
				if (len < 2 * LedgeStubUnits + 0.01f) { f.Ledge = true; continue; }
				float dx = (x1 - x0) / len * LedgeStubUnits, dy = (y1 - y0) / len * LedgeStubUnits;
				if (right)
				{
					long q = StubKey + stubX.Count;
					stubX.Add(x1 - dx); stubY.Add(y1 - dy);
					int si = lines.Count;
					var stub = new LineRec { K0 = q, K1 = f.K1, Kind = f.Kind, Plat = f.Plat, Comp = f.Comp, Ledge = true, Diagonal = f.Diagonal, Prev = l, Next = -1 };
					if (f.Next >= 0 && lines[f.Next].Prev == l) lines[f.Next].Prev = -1;   // the outer link is cut (design: -1)
					f.K1 = q;
					f.Next = si;
					lines.Add(stub);
				}
				if (left)
				{
					long q = StubKey + stubX.Count;
					stubX.Add(x0 + dx); stubY.Add(y0 + dy);
					int si = lines.Count;
					var stub = new LineRec { K0 = f.K0, K1 = q, Kind = f.Kind, Plat = f.Plat, Comp = f.Comp, Ledge = true, Diagonal = f.Diagonal, Prev = -1, Next = l };
					if (f.Prev >= 0 && lines[f.Prev].Next == l) lines[f.Prev].Next = -1;
					f.K0 = q;
					f.Prev = si;
					lines.Add(stub);
				}
			}

			// ---- joints: the components that own a line, in scan order of their first cell
			var compJoint = new Dictionary<int, int>();
			var jointComps = new List<int>();
			foreach (var lr in lines)
				if (!compJoint.ContainsKey(lr.Comp)) { compJoint[lr.Comp] = -1; jointComps.Add(lr.Comp); }
			jointComps.Sort((a, b) => minCell[a].CompareTo(minCell[b]));
			for (int jj = 0; jj < jointComps.Count; jj++) compJoint[jointComps[jj]] = jj;
			int nj = jointComps.Count, nl = lines.Count;
			if (nl == 0)
			{
				CollisionMesh sky = Sentinel(grid, tileX, tileY, originPxX, originPxY);   // open sky: not "too complex" (fire run, finding 5)
				sky.StepRamps = stepRamps;
				sky.GapBridges = nGaps;
				sky.DeferredGaps = nGapDeferred;
				sky.GapBridgeTiles = gapTiles;
				sky.GapSpans = SurfaceSpans(gapRegions);
				sky.DeferredGapSpans = deferredSpanPx.Count > 0 ? deferredSpanPx.ToArray() : null;
				sky.GapRegions = gapRegions != null && gapRegions.Count > 0 ? gapRegions.ToArray() : null;
				sky.DeferredGapRegions = deferredRegionPx.Count > 0 ? deferredRegionPx.ToArray() : null;
				return sky;
			}
			if (nl > BuildMaxLines || nj > MaxJoints)
			{
				why = $"{nl} lines / {nj} joints exceed the limit {BuildMaxLines} / {MaxJoints}";
				return null;
			}

			// ---- final order: group, then joint, then creation order
			var order = new List<int>(nl);
			for (int l = 0; l < nl; l++) order.Add(l);
			order.Sort((a, b) =>
			{
				int ga = Group(lines[a].Kind), gb = Group(lines[b].Kind);
				if (ga != gb) return ga.CompareTo(gb);
				int ja = compJoint[lines[a].Comp], jb = compJoint[lines[b].Comp];
				return ja != jb ? ja.CompareTo(jb) : a.CompareTo(b);
			});
			for (int r = 0; r < nl; r++) lines[order[r]].Index = r;

			// ---- vertices per joint, contiguous; a joint's lines in final order name them
			var jointVerts = new List<long>[nj];
			var vIndex = new Dictionary<long, int>[nj];
			for (int jj = 0; jj < nj; jj++) { jointVerts[jj] = new List<long>(); vIndex[jj] = new Dictionary<long, int>(); }
			void Name(int jj, long k)
			{
				if (!vIndex[jj].ContainsKey(k)) { vIndex[jj][k] = jointVerts[jj].Count; jointVerts[jj].Add(k); }
			}
			foreach (int l in order)
			{
				int jj = compJoint[lines[l].Comp];
				Name(jj, lines[l].K0);
				Name(jj, lines[l].K1);
			}
			var vStart = new int[nj];
			int nv = 0;
			for (int jj = 0; jj < nj; jj++) { vStart[jj] = nv; nv += jointVerts[jj].Count; }
			if (nv > BuildMaxVerts)
			{
				why = $"{nv} vertices exceed the limit {BuildMaxVerts}";
				return null;
			}

			var mesh = new CollisionMesh
			{
				Verts = new float[nv * 2],
				VertCount = nv,
				Lines = new int[nl * LineStride],
				LineCount = nl,
				Joints = new int[nj * JointInts],
				JointCount = nj,
				LineJoint = new int[nl],
				OriginPxX = originPxX,
				OriginPxY = originPxY,
				TileX = tileX,
				TileY = tileY,
				Width = w,
				Height = h,
				Grid = grid,
				StepRamps = stepRamps,
				Ramps = nRamps,
				Bridges = nBridges,
				DeferredRamps = nDeferred,
				GapBridges = nGaps,
				DeferredGaps = nGapDeferred,
				GapBridgeTiles = gapTiles,
				GapSpans = SurfaceSpans(gapRegions),
				DeferredGapSpans = deferredSpanPx.Count > 0 ? deferredSpanPx.ToArray() : null,
				GapRegions = gapRegions != null && gapRegions.Count > 0 ? gapRegions.ToArray() : null,
				DeferredGapRegions = deferredRegionPx.Count > 0 ? deferredRegionPx.ToArray() : null,
				RampKeys = madeKeys,
				RampRegions = rampRegions?.ToArray(),
			};
			for (int jj = 0; jj < nj; jj++)
			{
				float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
				for (int q = 0; q < jointVerts[jj].Count; q++)
				{
					float x = KX(jointVerts[jj][q]), y = KY(jointVerts[jj][q]);
					mesh.Verts[(vStart[jj] + q) * 2] = x;
					mesh.Verts[(vStart[jj] + q) * 2 + 1] = y;
					minX = MathF.Min(minX, x); maxX = MathF.Max(maxX, x);
					minY = MathF.Min(minY, y); maxY = MathF.Max(maxY, y);
				}
				int b = jj * JointInts;
				mesh.Joints[b + 0] = vStart[jj];
				mesh.Joints[b + 1] = jointVerts[jj].Count;
				mesh.Joints[b + 12] = BitConverter.SingleToInt32Bits(minX - JointBoxMarginUnits);
				mesh.Joints[b + 13] = BitConverter.SingleToInt32Bits(minY - JointBoxMarginUnits);
				mesh.Joints[b + 14] = BitConverter.SingleToInt32Bits(maxX + JointBoxMarginUnits);
				mesh.Joints[b + 15] = BitConverter.SingleToInt32Bits(maxY + JointBoxMarginUnits);
			}
			for (int r = 0; r < nl; r++)
			{
				LineRec lr = lines[order[r]];
				int jj = compJoint[lr.Comp];
				int g = Group(lr.Kind);
				int jb = jj * JointInts;
				if (mesh.Joints[jb + 7 + g] == 0) mesh.Joints[jb + 2 + g] = r;
				mesh.Joints[jb + 7 + g]++;
				if (mesh.GroupRanges[2 * g + 1] == 0) mesh.GroupRanges[2 * g] = r;
				mesh.GroupRanges[2 * g + 1]++;
				mesh.LineJoint[r] = jj;

				int flags = lr.Kind | (lr.Plat ? FlagPlatform : 0) | (lr.Ledge ? FlagLedge : 0);
				int bl = r * LineStride;
				mesh.Lines[bl + 0] = vStart[jj] + vIndex[jj][lr.K0];
				mesh.Lines[bl + 1] = vStart[jj] + vIndex[jj][lr.K1];
				mesh.Lines[bl + 2] = lr.Prev >= 0 ? lines[lr.Prev].Index : -1;
				mesh.Lines[bl + 3] = lr.Next >= 0 ? lines[lr.Next].Index : -1;
				mesh.Lines[bl + 4] = -1;   // prev_id1 / next_id1: the distance links stay unused (mplib.c 1037-1076)
				mesh.Lines[bl + 5] = -1;
				mesh.Lines[bl + 6] = flags;                                                     // hi_flags: kind | PLATFORM | LEDGE
				mesh.Lines[bl + 7] = (lr.Plat ? FlagPlatform | FlagHostPlatform : 0) | (lr.Ledge ? FlagLedge : 0); // lo_flags: what the game reads (material 0)
				if (lr.Ledge) mesh.Ledges++;
				if (lr.Diagonal) mesh.Slopes++;
				if (lr.Prev < 0) mesh.OpenLinks++;
				if (lr.Next < 0) mesh.OpenLinks++;
				switch (lr.Kind)
				{
					case KindFloor: if (lr.Plat) mesh.Platforms++; else mesh.Floors++; break;
					case KindCeiling: mesh.Ceilings++; break;
					case KindRightWall: mesh.RightWalls++; break;
					case KindLeftWall: mesh.LeftWalls++; break;
				}
			}
			mesh.Hash = HashOf(mesh);
			return mesh;
		}

		/// <summary>Units between an empty window's bottom-left corner and its sentinel line, on each axis.</summary>
		public const float SentinelOffsetUnits = 4096f;

		/// <summary>
		/// The collision of a window without one collidable tile: a fighter launched into open sky (s06 and s12 of the first real
		/// lab fire run, docs/HIT_BRIDGE.md "Hallazgos de la corrida real", finding 5). mtb_load_collision_ex needs one line, one
		/// joint and two vertices at least (core mtb_coll.c), so this is ONE floor of 1 unit in its own joint,
		/// <see cref="SentinelOffsetUnits"/> left of and below the window's bottom-left corner: nothing inside the window reaches
		/// it (fighters, items, the game's downward rays), the window follows slot 0 so it never comes nearer, and with the arena
		/// anchor it lies beyond every blast zone. Before, Build returned null ("no collision line in the window"), EngineDriver
		/// read that as "too complex even at 30x20 tiles" and the engine gave up for the rest of the world.
		/// </summary>
		private static CollisionMesh Sentinel(TileCell[,] grid, int tileX, int tileY, int originPxX, int originPxY)
		{
			int w = grid.GetLength(0), h = grid.GetLength(1);
			float x0 = PxToUnitsX(tileX * TilePx, originPxX) - SentinelOffsetUnits;
			float y0 = PxToUnitsY((tileY + h) * TilePx, originPxY) - SentinelOffsetUnits;
			var mesh = new CollisionMesh
			{
				Verts = new[] { x0, y0, x0 + 1f, y0 },
				VertCount = 2,
				Lines = new[] { 0, 1, -1, -1, -1, -1, KindFloor, 0 },   // v0, v1, prev, next, unused links, hi_flags floor, lo_flags 0
				LineCount = 1,
				Joints = new int[JointInts],
				JointCount = 1,
				LineJoint = new int[1],
				OriginPxX = originPxX,
				OriginPxY = originPxY,
				TileX = tileX,
				TileY = tileY,
				Width = w,
				Height = h,
				Grid = grid,
				Floors = 1,
				OpenLinks = 2,
				Sentinel = true,
			};
			mesh.Joints[1] = 2;   // vertices 0..1
			mesh.Joints[7] = 1;   // floors: start 0, count 1
			mesh.Joints[12] = BitConverter.SingleToInt32Bits(x0 - JointBoxMarginUnits);
			mesh.Joints[13] = BitConverter.SingleToInt32Bits(y0 - JointBoxMarginUnits);
			mesh.Joints[14] = BitConverter.SingleToInt32Bits(x0 + 1f + JointBoxMarginUnits);
			mesh.Joints[15] = BitConverter.SingleToInt32Bits(y0 + JointBoxMarginUnits);
			mesh.GroupRanges[1] = 1;   // the floor group: start 0, count 1
			mesh.Hash = HashOf(mesh);
			return mesh;
		}

		/// <summary>A platform piece continues only into a platform piece, or floor into floor (a platform level with the ground).</summary>
		private static bool MayPair(in Seg a, in Seg b)
			=> a.Plat == b.Plat || (a.Kind == KindFloor && b.Kind == KindFloor);

		// ---------------------------------------------------------------- the window (Terraria-free, so it is tested headless)

		/// <summary>Margin (tiles) a fighter keeps from the edge of a window of w x h: a quarter of the side, at most 24.</summary>
		public static int WindowMarginX(int w) => Math.Min(24, w / 4);
		public static int WindowMarginY(int h) => Math.Min(24, h / 4);

		/// <summary>True if the tile (tx, ty) is inside the window with the margins of its own size.</summary>
		public static bool InsideWithMargin(int tx, int ty, int x0, int y0, int w, int h)
			=> tx >= x0 + WindowMarginX(w) && tx < x0 + w - WindowMarginX(w) && ty >= y0 + WindowMarginY(h) && ty < y0 + h - WindowMarginY(h);

		/// <summary>
		/// Origin of a w x h window that keeps every fighter (tiles; fighters[0] is the local one) inside with the margins
		/// of THAT size, centred on their middle plus the lead (tiles), the lead clamped so nobody leaves (attempt 2: the
		/// lead used to be clamped with the 120 x 68 size even for the fallback windows, and 30 x 20 could lose the
		/// fighter). Returns true if all of them fit; if they are too far apart, the window covers fighters[0] only (the
		/// others keep the last collision they had; see docs/COLLISION_MELEE.md "Intento 2").
		/// </summary>
		public static bool ChooseWindow(ReadOnlySpan<(int X, int Y)> fighters, int leadX, int leadY, int w, int h, out int x0, out int y0)
		{
			if (fighters.IsEmpty)
			{
				x0 = y0 = 0;
				return false;
			}
			int mx = WindowMarginX(w), my = WindowMarginY(h);
			int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
			foreach (var (fx, fy) in fighters)
			{
				minX = Math.Min(minX, fx); maxX = Math.Max(maxX, fx);
				minY = Math.Min(minY, fy); maxY = Math.Max(maxY, fy);
			}
			bool all = fighters.Length > 0 && maxX - minX <= w - 2 * mx - 1 && maxY - minY <= h - 2 * my - 1;
			if (!all)
			{
				minX = maxX = fighters[0].X;
				minY = maxY = fighters[0].Y;
			}
			// x0 + mx <= minX and maxX < x0 + w - mx  =>  x0 in [maxX - w + mx + 1, minX - mx]
			x0 = Math.Clamp((minX + maxX) / 2 + leadX - w / 2, maxX - w + mx + 1, minX - mx);
			y0 = Math.Clamp((minY + maxY) / 2 + leadY - h / 2, maxY - h + my + 1, minY - my);
			return all;
		}

		/// <summary>MapLineGroup of a kind bit: floor 0, ceiling 1, right wall 2, left wall 3.</summary>
		public static int Group(int kind) => kind switch
		{
			KindFloor => 0,
			KindCeiling => 1,
			KindRightWall => 2,
			_ => 3,
		};

		/// <summary>How good "piece a continues into piece b" is at their shared point.</summary>
		private static int PairScore(in Seg a, in Seg b)
		{
			int ax = a.Dx, ay = -a.Dy, bx = b.Dx, by = -b.Dy;   // Melee frame, Y up
			long cross = (long)ax * by - (long)ay * bx;
			long dot = (long)ax * bx + (long)ay * by;
			int score = cross < 0 ? 2 : cross == 0 && dot > 0 ? 1 : 0;   // right turn > straight > left turn / U-turn
			if (a.Kind == KindFloor && b.Kind == KindFloor) score += 10;
			if (a.Comp == b.Comp) score += 5;
			return score;
		}

		/// <summary>FNV-1a 64 over the arrays the DLL receives (same order -> same hash; not geometric equality).</summary>
		public static ulong HashOf(CollisionMesh m)
		{
			ulong hsh = 14695981039346656037UL;
			void Mix(int v)
			{
				for (int k = 0; k < 4; k++) { hsh ^= (byte)(v >> (8 * k)); hsh *= 1099511628211UL; }
			}
			for (int k = 0; k < m.VertCount * 2; k++) Mix(BitConverter.SingleToInt32Bits(m.Verts[k]));
			for (int k = 0; k < m.LineCount * LineStride; k++) Mix(m.Lines[k]);
			for (int k = 0; k < m.JointCount * JointInts; k++) Mix(m.Joints[k]);
			for (int k = 0; k < 10; k++) Mix(m.GroupRanges[k]);
			Mix(m.OriginPxX);
			Mix(m.OriginPxY);
			return hsh;
		}
	}

	/// <summary>
	/// What the gap pass decided about one hole near a fighter (hole diagnostics, HoleDiagPolicy.cs formats it). Taken: the bridge is installed in this
	/// mesh, was already held by the engine, or waits for a fighter to leave the slot. The rest name the filter that stopped a rim or the hole.
	/// </summary>
	public enum HoleWhy : byte
	{
		None = 0,
		Installed = 1, Held = 2, Deferred = 3,
		/// <summary>A platform sits right above the left floor end: not a rim (CoveredByPlatform).</summary>
		LeftCovered = 10,
		/// <summary>The left floor meets a rising wall: not a drop.</summary>
		LeftNoDrop = 11,
		/// <summary>The mirror pass: a floor already reaches the left side of the hole.</summary>
		LeftChain = 12,
		/// <summary>The hole or one of its rims is outside the window (outside the grid is unknown: never an edge).</summary>
		WindowEdge = 20,
		/// <summary>A cell of the hole is not free past the first tile (a wider hole).</summary>
		HoleBlocked = 21,
		/// <summary>Not deeper than both rims: the depth / bottom search found a blocked row at or above the rim.</summary>
		NotDeeper = 22,
		NoRightFloor = 30, RightChain = 31, RightUsed = 32, RightCovered = 33, RightNoDrop = 34,
		/// <summary>Nothing was taken for this hole (the per-rim lines before it say which filter stopped each).</summary>
		NoBridge = 40,
		/// <summary>The mirror pass: no matching wall pair on the left of the hole.</summary>
		NoLeftFace = 41,
	}

	/// <summary>One verdict of the gap pass: window lattice coordinates (half tiles; tile = TileX + lattice / 2).</summary>
	public struct HoleRec
	{
		public HoleWhy Why;
		/// <summary>1 = the pass from the left rim, 2 = the mirror pass from the right one.</summary>
		public byte Phase;
		/// <summary>The rim row tried on the right rim, relative to the left one, in half tiles (-1, 0, +1).</summary>
		public sbyte Dy;
		/// <summary>Left floor end / hole start and the right rim: lattice x and y.</summary>
		public int Lx, Ly, Rx, Ry;
		/// <summary>The first blocked half row under the hole (the bottom search), or the window's height when it is open.</summary>
		public int FloorRow;
		/// <summary>Taken: the bottom the pass found under the bridge (half rows).</summary>
		public int BottomRow;
	}

	/// <summary>The verdicts of one gap pass for the holes near the fighters, with what a formatter needs (Terraria-free).</summary>
	public sealed class HoleDiagBatch
	{
		public readonly List<HoleRec> Recs = new();
		/// <summary>The cells of the build and the world tile of cell [0, 0].</summary>
		public TileCell[,] Grid;
		public int TileX, TileY, Width, Height;
		/// <summary>The fighters' feet (world px, +Y down) the pass was told about.</summary>
		public List<(float X, float Y)> Feet;
		/// <summary>How many verdicts past <see cref="HoleDiagCollector.MaxRecs"/> were dropped.</summary>
		public int Dropped;
		/// <summary>The replay of the hole watch (<see cref="TileCollision.Options.HoleDiagAll"/>): the bridged holes are in the batch to be reported.</summary>
		public bool All;
	}

	/// <summary>Collects the gap pass's verdicts near the fighters; keeps nothing when no fighter is near. Never read by the pass.</summary>
	internal sealed class HoleDiagCollector
	{
		public const int MaxRecs = 64;
		/// <summary>A hole is near a fighter within this many px sideways, above its rim and below it (a deep shaft).</summary>
		public const float NearSidePx = 3 * 16, NearAbovePx = 6 * 16, NearBelowPx = 40 * 16;
		private readonly List<(float X, float Y)> _feet;
		private readonly int _tileX, _tileY;
		private readonly bool _all;
		private readonly HoleDiagBatch _batch = new();
		private bool _rejected;

		public HoleDiagCollector(List<(float X, float Y)> feet, int tileX, int tileY, bool all)
		{
			_feet = feet;
			_tileX = tileX;
			_tileY = tileY;
			_all = all;
		}

		private bool Near(int lx, int ly, int rx)
		{
			float x0 = _tileX * TileCollision.TilePx + Math.Min(lx, rx) * (TileCollision.TilePx / 2) - NearSidePx;
			float x1 = _tileX * TileCollision.TilePx + Math.Max(lx, rx) * (TileCollision.TilePx / 2) + NearSidePx;
			float yRim = _tileY * TileCollision.TilePx + ly * (TileCollision.TilePx / 2);
			foreach (var (fx, fy) in _feet)
				if (fx >= x0 && fx <= x1 && fy >= yRim - NearAbovePx && fy <= yRim + NearBelowPx)
					return true;
			return false;
		}

		private void Add(in HoleRec r)
		{
			if (_batch.Recs.Count >= MaxRecs)
				_batch.Dropped++;
			else
				_batch.Recs.Add(r);
		}

		/// <summary>A rejection (a filter stopped this rim or hole), kept when a fighter is near.</summary>
		public void Note(HoleWhy why, int phase, int lx, int ly, int rx, int ry, int dy, int floorRow)
		{
			if (!Near(lx, ly, rx))
				return;
			_rejected = true;
			Add(new HoleRec { Why = why, Phase = (byte)phase, Dy = (sbyte)dy, Lx = lx, Ly = ly, Rx = rx, Ry = ry, FloorRow = floorRow });
		}

		/// <summary>The pass took this hole: installed, already held by the engine, or waiting for a fighter to leave. Kept when a fighter is near.</summary>
		public void Taken(int phase, int x0, int y0, int x1, int y1, int bottom, bool fresh, bool occupied)
		{
			if (!Near(x0, Math.Min(y0, y1), x1))
				return;
			Add(new HoleRec { Why = occupied ? HoleWhy.Deferred : fresh ? HoleWhy.Installed : HoleWhy.Held, Phase = (byte)phase, Dy = (sbyte)(y1 - y0), Lx = x0, Ly = y0, Rx = x1, Ry = y1, BottomRow = bottom });
		}

		/// <summary>Hands the batch to the sink: when something near a fighter was rejected, or always with the replay's "all".</summary>
		public void Flush(TileCell[,] grid, int w, int h, Action<HoleDiagBatch> sink)
		{
			if (_batch.Recs.Count == 0 || (!_all && !_rejected))
				return;
			_batch.Grid = grid;
			_batch.TileX = _tileX;
			_batch.TileY = _tileY;
			_batch.Width = w;
			_batch.Height = h;
			_batch.Feet = new List<(float X, float Y)>(_feet);
			_batch.All = _all;
			try
			{
				sink(_batch);
			}
			catch (Exception)
			{
				TileCollision.HoleDiagErrors++;   // a diagnostic never costs the mesh
			}
		}
	}
}
