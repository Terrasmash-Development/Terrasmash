// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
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
		/// D-user-terrasmash-stepup: built with step ramps (TileCollision.StepRampsActive, TERRASMASH! only). <see cref="Ramps"/>
		/// 1-block / half-block steps became a 45 degree floor, <see cref="Bridges"/> one-tile pits a floor from rim to rim.
		/// <see cref="RampRegions"/>: 5 floats per ramp or bridge, world px (+Y down): surface start x, y, surface end x, y, and
		/// the y of the old floor under it (the virtual solid between the two is what <see cref="LiftOutOfSolid"/> also lifts out of).
		/// </summary>
		public bool StepRamps;
		public int Ramps, Bridges, DeferredRamps;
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
			(StepRamps ? $"; step ramps on: {Ramps} ramps, {Bridges} bridges" + (DeferredRamps > 0 ? $", {DeferredRamps} waiting for a fighter to leave" : "") : "");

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
		}

		/// <summary>
		/// D-user-terrasmash-stepup (docs/COLLISION_MELEE.md "Escalones como rampa en Terrasmash"): when true, Build turns every
		/// 1-block or half-block step whose top goes on as a floor into a 45 degree floor (the angle of Terraria's hammered slopes),
		/// so Melee's own floor walker carries a walking, running or dashing fighter up and down it. Set by TileCollisionStreaming
		/// (TERRASMASH! without an arena anchor); null (the bench, the tests, the original modes) = off: the plain tile collision.
		/// </summary>
		public static Func<bool> StepRampsGate;
		public static bool StepRampsActive => StepRampsGate != null && StepRampsGate();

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
		/// Builds the collision of a grid[w, h] (x right, y DOWN, as Terraria) whose cell [0, 0] is world tile
		/// (tileX, tileY). Returns null with the reason if the result does not fit the engine's limits minus the ghost
		/// reserve (<see cref="BuildMaxVerts"/> vertices, <see cref="BuildMaxLines"/> lines, 256 joints): the caller shrinks
		/// the window, nothing is ever truncated in silence.
		/// </summary>
		public static CollisionMesh Build(TileCell[,] grid, int tileX, int tileY, int originPxX, int originPxY, out string why)
			=> Build(grid, tileX, tileY, originPxX, originPxY, null, out why);

		public static CollisionMesh Build(TileCell[,] grid, int tileX, int tileY, int originPxX, int originPxY, Options opt, out string why)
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

			// ---- step ramps (D-user-terrasmash-stepup): before the contours, so the ramp is an ordinary floor piece from here on
			bool stepRamps = opt?.StepRamps ?? StepRampsActive;
			int nRamps = 0, nBridges = 0, nDeferred = 0;
			long[] madeKeys = null;
			List<float> rampRegions = stepRamps ? StepRampPass(out nRamps, out nBridges, out nDeferred) : null;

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
}
