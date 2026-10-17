// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>big-battlefield (user 2026-10-15 23:30): the stages the arena can be built as. The stage select's choice, kept in the arena's record.</summary>
	public enum ArenaStage
	{
		/// <summary>Melee's Final Destination (the user's GrNLa.dat): one deck with a ledge at each end, no platform.</summary>
		FinalDestination = 0,
		/// <summary>
		/// Smash Ultimate's 8-player Big Battlefield (lvd battlefield_l_00, patch 13.0.1): a deck 1.63 times FD's with a ledge at each
		/// end, and six pass-through platforms without ledges (3 low, 2 middle, 1 top). <see cref="FinalDestinationShape.BigBattlefield"/>.
		/// </summary>
		BigBattlefield = 1,
	}

	/// <summary>
	/// big-battlefield: one pass-through platform of a stage, in whole tiles relative to the anchor tile (columns Left..Right, row Dy:
	/// negative = above the deck row; its surface is the TOP EDGE of that row, as the deck's is of row 0), with the Ultimate segment it
	/// stands for (units, the deck surface at y = 0).
	/// </summary>
	public readonly struct ArenaPlatform
	{
		public readonly int Left, Right, Dy;
		public readonly float TargetLeftUnits, TargetRightUnits, TargetYUnits;

		public ArenaPlatform(int left, int right, int dy, float targetLeft, float targetRight, float targetY)
		{
			Left = left; Right = right; Dy = dy; TargetLeftUnits = targetLeft; TargetRightUnits = targetRight; TargetYUnits = targetY;
		}

		public int Width => Right - Left + 1;

		/// <summary>The realized left / right edge and surface height in units (the anchor pixel is the middle of the anchor tile).</summary>
		public float LeftUnits => (Left * 16f - 8f) / MeleeUnits.ToPixels;
		public float RightUnits => (Right * 16f + 8f) / MeleeUnits.ToPixels;
		public float SurfaceUnits => -Dy * 16f / MeleeUnits.ToPixels;

		/// <summary>
		/// The tiles of an Ultimate platform segment: the column whose centre is nearest the segment's centre, the ODD width nearest its
		/// length (centred on that column, so a centred platform stays symmetric and the six keep one width, as in Ultimate), the row
		/// whose top edge is nearest its height.
		/// </summary>
		public static ArenaPlatform FromUnits(float left, float right, float y)
		{
			float upt = 16f / MeleeUnits.ToPixels;
			int centre = (int)MathF.Round((left + right) * 0.5f / upt, MidpointRounding.AwayFromZero);
			int half = (int)MathF.Round(((right - left) / upt - 1f) * 0.5f, MidpointRounding.AwayFromZero);
			int dy = -(int)MathF.Round(y / upt, MidpointRounding.AwayFromZero);
			return new ArenaPlatform(centre - half, centre + half, dy, left, right, y);
		}

		public override string ToString() => $"columns {Left}..{Right} row {Dy} ({LeftUnits:0.###}..{RightUnits:0.###} u at y {SurfaceUnits:0.###}; Ultimate {TargetLeftUnits:0.###}..{TargetRightUnits:0.###} at {TargetYUnits:0.###})";
	}

	/// <summary>
	/// Final Destination as a tile structure: its deck and hull in Terraria tiles, and the box of its blast zones, all
	/// relative to the ANCHOR tile. The anchor is the stage's (0, 0) (docs/DAMAGE_MODES.md attempt 2, D-coord-anchor-center):
	/// the deck's surface is the TOP EDGE of the anchor's tile row, and the anchor pixel is the middle of that tile.
	///
	/// The outline is read at run time from the user's own GrNLa.dat (coll_data and map_head; never shipped). A file
	/// that cannot be read uses a one-tile stand-in so the raster still has a row. The blast zone, the camera and the
	/// spawn getters are the file's points, or zero when a point is missing. 16 px per tile (CONTRACT.md).
	///
	/// RASTER RULE: the deck is the widest row of whole tiles inside the deck. Each hull row below takes the hull's
	/// half-width at that row's BOTTOM edge (the narrowest point inside the row), floored to whole tiles, so no tile
	/// pokes out of the real hull; a row the hull covers by less than half a tile is left out. The engine's collision of
	/// these tiles (TileCollision.Build) is then one deck floor with a grabbable ledge at each end (0x200 stubs: the two
	/// cells beside each end are open) and the hull's walls and ceiling, which is what the fighters feel on Final Destination.
	///
	/// big-battlefield: the same class is also Smash Ultimate's Big Battlefield (<see cref="BigBattlefield"/>), with its own deck and
	/// hull (rasterised by the same rule), its six platforms (<see cref="Platforms"/>), blast zones, camera bounds, spawn and respawn
	/// points. Every stage's numbers are on the instance (<see cref="Stage"/>, <see cref="BlastUnits"/>, <see cref="CameraUnits"/>,
	/// <see cref="Spawns"/>, <see cref="Respawns"/>, <see cref="Platforms"/>, <see cref="DeckRect"/>, <see cref="LedgeTiles"/>,
	/// <see cref="BlastBoxOffsets(FinalDestinationShape)"/>); the constants below stay Final Destination's.
	/// THIS FILE IS TERRARIA-FREE.
	/// </summary>
	public sealed class FinalDestinationShape
	{
		public const string FinalDestinationFile = "GrNLa.dat";

		/// <summary>Melee units per tile.</summary>
		public const float UnitsPerTile = 16f / MeleeUnits.ToPixels;

		/// <summary>FD's deck half-width in units (the first vertex of the hull read from GrNLa.dat). Zero when that file is missing.</summary>
		public static float DeckHalfWidthUnits => LoadedShape()?.RightHull is { Length: > 0 } h ? h[0].X : 0f;

		/// <summary>The blast zones (map_head points 0x97 / 0x98). Zero when the file or the point is missing.</summary>
		public static float BlastLeftUnits => LoadedShape()?.BlastUnits.Left ?? 0f;
		public static float BlastRightUnits => LoadedShape()?.BlastUnits.Right ?? 0f;
		public static float BlastTopUnits => LoadedShape()?.BlastUnits.Top ?? 0f;
		public static float BlastBottomUnits => LoadedShape()?.BlastUnits.Bottom ?? 0f;

		/// <summary>The camera bounds (points 0x95 / 0x96). Zero when the file or the point is missing.</summary>
		public static float CamLeftUnits => LoadedShape()?.CameraUnits.Left ?? 0f;
		public static float CamRightUnits => LoadedShape()?.CameraUnits.Right ?? 0f;
		public static float CamTopUnits => LoadedShape()?.CameraUnits.Top ?? 0f;
		public static float CamBottomUnits => LoadedShape()?.CameraUnits.Bottom ?? 0f;

		/// <summary>FD's spawn points (map_head 0..3), or four zeros when the file is missing.</summary>
		public static (float X, float Y)[] SpawnUnits => LoadedShape()?.Spawns ?? NoSpawns;

		static readonly (float X, float Y)[] NoSpawns = { (0f, 0f), (0f, 0f), (0f, 0f), (0f, 0f) };
		static bool _loadTried;
		static FinalDestinationShape _loaded;

		/// <summary>The user's GrNLa.dat, read once. Null (and one notice) when it cannot be read. Does not use the stand-in.</summary>
		static FinalDestinationShape LoadedShape()
		{
			if (_loadTried)
				return _loaded;
			_loadTried = true;
            if (!DiscData.TryJson("sss", "final_destination.json", out var root)) return null;
            try
            {
                float[] flatHull = DiscData.Nums(root, "right_hull"), spawn = DiscData.Nums(root, "spawns"),
                    blast = DiscData.Nums(root, "blast"), cam = DiscData.Nums(root, "camera");
                if (flatHull == null || flatHull.Length < 6 || flatHull.Length % 2 != 0 || spawn?.Length != 8 || blast?.Length != 4 || cam?.Length != 4)
                    throw new System.IO.InvalidDataException("Incomplete Final Destination layout");
                var hull = new (float X, float Y)[flatHull.Length / 2];
                var spawns = new (float X, float Y)[4];
                for (int i = 0; i < hull.Length; i++) hull[i] = (flatHull[2*i], flatHull[2*i+1]);
                for (int i = 0; i < spawns.Length; i++) spawns[i] = (spawn[2*i], spawn[2*i+1]);
                if (!(hull[0].X > 0f) || hull[0].Y != 0f || !(blast[1] > blast[0]) || !(blast[2] > blast[3]) || !(cam[1] > cam[0]) || !(cam[2] > cam[3]))
                    throw new System.IO.InvalidDataException("Invalid stage bounds");
                _loaded = new FinalDestinationShape(hull, FinalDestinationFile, (blast[0], blast[1], blast[2], blast[3]), (cam[0], cam[1], cam[2], cam[3]), spawns);
            }
            catch (Exception) { DiscData.NoteMissing("final_destination.json"); }

			return _loaded;
		}

		// ---------------------------------------------------------------- big-battlefield: Smash Ultimate's Big Battlefield

		/// <summary>
		/// Big Battlefield's deck and hull, right side (Ultimate 13.0.1 dump, data.json of "Big Battlefield", lvd battlefield_l_00, as
		/// research g17 quotes it): the grabbable ledge's outer vertex (130.333862, 0.000423; the left one is -130.32785, 0.006 u further
		/// in), then the hull's walls and ceiling down to (67.48312, -65.3680344). The deck surface (y 0.000423) is taken as y 0. Ultimate's
		/// unit is Melee's (research g17: both Final Destinations walk ~150 u), so the vertices are used as they are.
		/// </summary>
		public static readonly (float X, float Y)[] BigBattlefieldRightHull =
		{
			(130.333862f, 0f), (130.333862f, -13.55444f), (104.912086f, -40.90278f), (67.48312f, -65.3680344f),
		};

		/// <summary>Big Battlefield's blast zones (the dump's blast_zones: left, right, top, bottom).</summary>
		public const float BigBlastLeftUnits = -290.330383f, BigBlastRightUnits = 290.334229f, BigBlastTopUnits = 215.6693f, BigBlastBottomUnits = -140.000015f;

		/// <summary>Big Battlefield's camera bounds (the dump's camera: left, right, top, bottom).</summary>
		public const float BigCamLeftUnits = -220.400009f, BigCamRightUnits = 220.400009f, BigCamTopUnits = 153.169037f, BigCamBottomUnits = -80.0000153f;

		/// <summary>
		/// Big Battlefield's six platforms as the dump's segments (all "_through", leftLedge and rightLedge false): left x, right x, y.
		/// Top, middle left, middle right, low left, low centre, low right.
		/// </summary>
		public static readonly (float Left, float Right, float Y)[] BigBattlefieldPlatformUnits =
		{
			(-17.3164959f, 17.3164959f, 70.259f),
			(-60.316494f, -25.6835041f, 47.189f), (25.6835041f, 60.316494f, 47.189f),
			(-103.3165f, -68.6835f, 24.119f), (-17.3164959f, 17.3164959f, 24.119f), (68.6835f, 103.3165f, 24.119f),
		};

		/// <summary>
		/// The dump's eight spawn points in its array order (the file numbers no player): middle left, middle right, low centre, top, low
		/// left, low right, deck left, deck right. The engine has four slots (MeleeCore.MaxSlots): P1..P4 get the first four
		/// (<see cref="BigBattlefieldPortSpawn"/>); the other four are kept for an 8-fighter engine.
		/// </summary>
		public static readonly (float X, float Y)[] BigBattlefieldSpawnUnits =
		{
			(-40f, 47.375f), (40f, 47.375f), (0f, 24f), (0f, 70.125f), (-80f, 24f), (80f, 24f), (-40f, 1f), (40f, 1f),
		};

		/// <summary>Which of the dump's spawns P1..P4 start on (indices into <see cref="BigBattlefieldSpawnUnits"/>): the array order. The one place to change it.</summary>
		public static readonly int[] BigBattlefieldPortSpawn = { 0, 1, 2, 3 };

		/// <summary>The dump's eight respawn points (array order). The engine's respawn points 4..7 get the first four.</summary>
		public static readonly (float X, float Y)[] BigBattlefieldRespawnUnits =
		{
			(0f, 87.5f), (36f, 87.5f), (-36f, 87.5f), (72f, 87.5f), (-18f, 123.5f), (18f, 123.5f), (-54f, 123.5f), (54f, 123.5f),
		};

		/// <summary>The engine's stage points this file knows (MeleeModes' ids): spawns 0..3, respawns 4..7, camera bounds, blast zones.</summary>
		public const int PointCamTopLeft = 0x95, PointCamBottomRight = 0x96, PointBlastTopLeft = 0x97, PointBlastBottomRight = 0x98;

		// ---------------------------------------------------------------- the instance

		/// <summary>big-battlefield: which stage this is.</summary>
		public readonly ArenaStage Stage;

		/// <summary>big-battlefield: the stage's blast zones and camera bounds in units (Final Destination's: the constants above).</summary>
		public readonly (float Left, float Right, float Top, float Bottom) BlastUnits, CameraUnits;

		/// <summary>big-battlefield: where P1..P4 start, in units (the engine's points 0..3; Final Destination's: <see cref="SpawnUnits"/>).</summary>
		public readonly (float X, float Y)[] Spawns;

		/// <summary>big-battlefield: every spawn point the stage has (Big Battlefield: the dump's 8; Final Destination: its 4).</summary>
		public readonly (float X, float Y)[] AllSpawns;

		/// <summary>
		/// big-battlefield: the respawn points the engine gets as its points 4..7 (Big Battlefield: the dump's first four), or null: Final
		/// Destination's come from the user's GrNLa.dat as they are.
		/// </summary>
		public readonly (float X, float Y)[] Respawns;

		/// <summary>big-battlefield: the pass-through platforms (none on Final Destination).</summary>
		public readonly ArenaPlatform[] Platforms;

		/// <summary>Half-width in whole tiles of each row, row 0 = the deck (the anchor's row), the rest the hull below.</summary>
		public readonly int[] RowHalfTiles;

		/// <summary>The hull's vertices (x, y) in units, right side from the deck down, as read (or the one-tile stand-in).</summary>
		public readonly (float X, float Y)[] RightHull;

		/// <summary>Where the shape came from: "GrNLa.dat" or "missing".</summary>
		public readonly string Source;

		public int Rows => RowHalfTiles.Length;

		/// <summary>The deck's width in tiles.</summary>
		public int DeckWidthTiles => 2 * RowHalfTiles[0] + 1;

		/// <summary>The stage's name as the stage select writes it.</summary>
		public string DisplayName => DisplayNameOf(Stage);

		public static string DisplayNameOf(ArenaStage s) => s == ArenaStage.BigBattlefield ? "BIG BATTLEFIELD" : "FINAL DESTINATION";

		/// <summary>The stage's name for logs and chat.</summary>
		public static string TitleOf(ArenaStage s) => s == ArenaStage.BigBattlefield ? "Big Battlefield" : "Final Destination";

		private FinalDestinationShape((float X, float Y)[] rightHull, string source, (float, float, float, float) blast, (float, float, float, float) camera, (float X, float Y)[] spawns)
		{
			RightHull = rightHull;
			Source = source;
			RowHalfTiles = Rasterise(rightHull);
			Stage = ArenaStage.FinalDestination;
			BlastUnits = blast;
			CameraUnits = camera;
			Spawns = spawns;
			AllSpawns = spawns;
			Respawns = null;
			Platforms = Array.Empty<ArenaPlatform>();
		}

		private FinalDestinationShape(ArenaStage stage, (float X, float Y)[] rightHull, string source, (float, float, float, float) blast, (float, float, float, float) camera,
		                              (float X, float Y)[] spawns, (float X, float Y)[] allSpawns, (float X, float Y)[] respawns, ArenaPlatform[] platforms)
		{
			Stage = stage;
			RightHull = rightHull;
			Source = source;
			RowHalfTiles = Rasterise(rightHull);
			BlastUnits = blast;
			CameraUnits = camera;
			Spawns = spawns;
			AllSpawns = allSpawns;
			Respawns = respawns;
			Platforms = platforms;
		}

		/// <summary>A one-tile stand-in. No notice: callers that only want a shape (tests included) must not announce a missing file.</summary>
		public static FinalDestinationShape BuiltIn()
		{
			float u = UnitsPerTile;
			var hull = new[] { (u, 0f), (u, -0.5f * u), (0.5f * u, -u) };
			var spawns = new (float X, float Y)[] { (0f, 0f), (0f, 0f), (0f, 0f), (0f, 0f) };
			return new FinalDestinationShape(hull, "missing", (0f, 0f, 0f, 0f), (0f, 0f, 0f, 0f), spawns);
		}

		/// <summary>
		/// big-battlefield: Smash Ultimate's Big Battlefield, from the dump's numbers above (nothing of the game is read: Ultimate is not
		/// on the user's disc). Deck and hull by <see cref="Rasterise"/> (57 tiles, 14 rows), the platforms by <see cref="ArenaPlatform.FromUnits"/>
		/// (7 tiles each, rows -5 / -10 / -15), P1..P4 on the dump's first four spawns, points 4..7 its first four respawns.
		/// </summary>
		public static FinalDestinationShape BigBattlefield()
		{
			var platforms = new ArenaPlatform[BigBattlefieldPlatformUnits.Length];
			for (int i = 0; i < platforms.Length; i++)
				platforms[i] = ArenaPlatform.FromUnits(BigBattlefieldPlatformUnits[i].Left, BigBattlefieldPlatformUnits[i].Right, BigBattlefieldPlatformUnits[i].Y);
			var spawns = new (float X, float Y)[BigBattlefieldPortSpawn.Length];
			for (int p = 0; p < spawns.Length; p++)
				spawns[p] = BigBattlefieldSpawnUnits[BigBattlefieldPortSpawn[p]];
			var respawns = new (float X, float Y)[4];
			Array.Copy(BigBattlefieldRespawnUnits, respawns, respawns.Length);
			return new FinalDestinationShape(ArenaStage.BigBattlefield, BigBattlefieldRightHull, "built-in (Smash Ultimate 13.0.1, battlefield_l_00)",
				(BigBlastLeftUnits, BigBlastRightUnits, BigBlastTopUnits, BigBlastBottomUnits), (BigCamLeftUnits, BigCamRightUnits, BigCamTopUnits, BigCamBottomUnits),
				spawns, (ValueTuple<float, float>[])BigBattlefieldSpawnUnits.Clone(), respawns, platforms);
		}

		// ---------------------------------------------------------------- big-battlefield: the API a planner reads (all relative to the anchor tile)

		/// <summary>The deck: columns -half..half of row 0 (its surface is the anchor row's top edge), in tiles relative to the anchor.</summary>
		public (int Left, int Right, int Row) DeckRect() => (-RowHalfTiles[0], RowHalfTiles[0], 0);

		/// <summary>The two grabbable ledges: the deck's end tiles (the engine puts its 0.05 u ledge stub on their outer top corner) and that corner in units.</summary>
		public ((int Dx, int Dy) LeftTile, (int Dx, int Dy) RightTile, float LeftUnits, float RightUnits) LedgeTiles()
			=> ((-RowHalfTiles[0], 0), (RowHalfTiles[0], 0), (-RowHalfTiles[0] * 16f - 8f) / MeleeUnits.ToPixels, (RowHalfTiles[0] * 16f + 8f) / MeleeUnits.ToPixels);

		/// <summary>
		/// The points the engine must get for this stage instead of the file's (MeleeModes.Points: same ids): spawns 0..3, respawns 4..7,
		/// the camera bounds 0x95 / 0x96 and the blast zones 0x97 / 0x98. Empty for Final Destination (the user's GrNLa.dat as it is). The
		/// camera centre 0x94 stays the file's (0, 12): Ground_801C3BB4 subtracts it and the getters add it back (docs/DAMAGE_MODES.md
		/// section 6), so the blast zones sent here are the ones the fighters meet.
		/// </summary>
		public (int Id, float X, float Y)[] EnginePoints()
		{
			if (Respawns == null)
				return Array.Empty<(int, float, float)>();
			var list = new List<(int, float, float)>();
			for (int i = 0; i < Spawns.Length; i++)
				list.Add((i, Spawns[i].X, Spawns[i].Y));
			for (int i = 0; i < Respawns.Length; i++)
				list.Add((4 + i, Respawns[i].X, Respawns[i].Y));
			list.Add((PointCamTopLeft, CameraUnits.Left, CameraUnits.Top));
			list.Add((PointCamBottomRight, CameraUnits.Right, CameraUnits.Bottom));
			list.Add((PointBlastTopLeft, BlastUnits.Left, BlastUnits.Top));
			list.Add((PointBlastBottomRight, BlastUnits.Right, BlastUnits.Bottom));
			return list.ToArray();
		}

		/// <summary>The shape read from GrNLa.dat's coll_data and map_head. The one-tile stand-in (and one notice) when the hull cannot be read.</summary>
		public static FinalDestinationShape FromFile(string path, out string why)
		{
			why = null;
			try
			{
				byte[] d = File.ReadAllBytes(path);
				var hull = ReadRightHull(d, out why);
				if (hull != null)
				{
					var pts = StageDiscArchive.ReadMapPoints(d);
					var spawns = new (float X, float Y)[4];
					for (int i = 0; i < 4; i++)
						if (pts != null && pts.TryGetValue(i, out var p))
							spawns[i] = (p.X, p.Y);
					float bl = 0f, br = 0f, bt = 0f, bb = 0f, cl = 0f, cr = 0f, ct = 0f, cb = 0f;
					if (pts != null && pts.TryGetValue(PointBlastTopLeft, out var blastTl)) { bl = blastTl.X; bt = blastTl.Y; }
					if (pts != null && pts.TryGetValue(PointBlastBottomRight, out var blastBr)) { br = blastBr.X; bb = blastBr.Y; }
					if (pts != null && pts.TryGetValue(PointCamTopLeft, out var camTl)) { cl = camTl.X; ct = camTl.Y; }
					if (pts != null && pts.TryGetValue(PointCamBottomRight, out var camBr)) { cr = camBr.X; cb = camBr.Y; }
					return new FinalDestinationShape(hull, FinalDestinationFile, (bl, br, bt, bb), (cl, cr, ct, cb), spawns);
				}
			}
			catch (Exception e)
			{
				why = $"{Path.GetFileName(path)}: {e.GetType().Name}: {e.Message}";
			}
			DiscData.NoteMissing(path ?? FinalDestinationFile);
			return BuiltIn();
		}

		/// <summary>
		/// coll_data of an HSD stage archive: {vertices*, n, lines*, n, ranges[5]{start, count}}; vertices are big-endian
		/// float pairs, lines 16 bytes {v0, v1, prev, next, prev1, next1, hi, lo}. The right hull is the chain of right
		/// walls from the deck's right end down, in order, plus the ceiling's first vertex: exactly what mp's walker sees.
		/// </summary>
        public static (float X, float Y)[] ReadRightHull(byte[] d, out string why) => StageDiscArchive.ReadRightHull(d, out why);

		/// <summary>The hull's half-width at depth <paramref name="y"/> (y &lt;= 0, units), by the right-hull polyline; 0 below it.</summary>
		public static float HalfWidthAt((float X, float Y)[] rightHull, float y)
		{
			if (y > 0f)
				return 0f;
			for (int k = 0; k + 1 < rightHull.Length; k++)
			{
				var (x0, y0) = rightHull[k];
				var (x1, y1) = rightHull[k + 1];
				if (y <= y0 && y >= y1)
				{
					if (y0 == y1)
						return Math.Min(x0, x1);
					float t = (y0 - y) / (y0 - y1);
					return x0 + (x1 - x0) * t;
				}
			}
			return 0f;
		}

		/// <summary>Row r (0 = deck) covers one tile of depth; its half-width in whole tiles is the hull's at the row's bottom edge, floored.</summary>
		public static int[] Rasterise((float X, float Y)[] rightHull)
		{
			var rows = new List<int>();
			float depth = -rightHull[^1].Y;
			int n = (int)Math.Round(depth / UnitsPerTile);
			for (int r = 0; r < n; r++)
			{
				float bottom = -(r + 1) * UnitsPerTile;
				float hw = r == 0 ? rightHull[0].X : HalfWidthAt(rightHull, Math.Max(bottom, rightHull[^1].Y));
				int tiles = (int)Math.Floor(hw / UnitsPerTile);
				if (tiles < 1)
					break;
				rows.Add(tiles);
			}
			return rows.ToArray();
		}

		// ---------------------------------------------------------------- tiles around an anchor

		/// <summary>Every tile the structure occupies, relative to the anchor tile: (dx, dy), the deck and hull with dy &gt;= 0 (down), then the platforms (dy &lt; 0).</summary>
		public IEnumerable<(int Dx, int Dy)> FootprintOffsets()
		{
			for (int r = 0; r < Rows; r++)
				for (int dx = -RowHalfTiles[r]; dx <= RowHalfTiles[r]; dx++)
					yield return (dx, r);
			foreach (ArenaPlatform p in Platforms)
				for (int dx = p.Left; dx <= p.Right; dx++)
					yield return (dx, p.Dy);
		}

		public int FootprintCount
		{
			get
			{
				int n = 0;
				foreach (int h in RowHalfTiles)
					n += 2 * h + 1;
				foreach (ArenaPlatform p in Platforms)
					n += p.Width;
				return n;
			}
		}

		/// <summary>big-battlefield: the platforms as the record keeps them: (left, right, dy) triplets.</summary>
		public int[] PlatformTriplets()
		{
			var a = new int[Platforms.Length * 3];
			for (int i = 0; i < Platforms.Length; i++)
			{
				a[3 * i] = Platforms[i].Left;
				a[3 * i + 1] = Platforms[i].Right;
				a[3 * i + 2] = Platforms[i].Dy;
			}
			return a;
		}

		/// <summary>The anchor pixel of an anchor tile: the middle of the tile horizontally, its top edge vertically (the deck surface).</summary>
		public static (float X, float Y) AnchorPixel(int anchorTileX, int anchorTileY) => (anchorTileX * 16f + 8f, anchorTileY * 16f);

		/// <summary>
		/// The blast-zone box in tiles, inclusive, relative to the anchor tile: every tile a blast-zone point falls in.
		/// big-battlefield: <paramref name="stage"/>'s box (null: the loaded Final Destination, or zeros when that file is missing).
		/// </summary>
		public static (int Left, int Right, int Top, int Bottom) BlastBoxOffsets(FinalDestinationShape stage = null)
			=> BoxOffsets(stage?.BlastUnits ?? (BlastLeftUnits, BlastRightUnits, BlastTopUnits, BlastBottomUnits));

		/// <summary>The camera-bounds box in tiles, inclusive, relative to the anchor tile (the inner rectangle of the preview). big-battlefield: <paramref name="stage"/>'s (null: FD's).</summary>
		public static (int Left, int Right, int Top, int Bottom) CameraBoxOffsets(FinalDestinationShape stage = null)
			=> BoxOffsets(stage?.CameraUnits ?? (CamLeftUnits, CamRightUnits, CamTopUnits, CamBottomUnits));

		/// <summary>Every tile a box's corner points (units around the anchor pixel) fall in.</summary>
		private static (int Left, int Right, int Top, int Bottom) BoxOffsets((float Left, float Right, float Top, float Bottom) u)
		{
			float px = 8f;
			int l = (int)Math.Floor((px + u.Left * MeleeUnits.ToPixels) / 16f);
			int r = (int)Math.Floor((px + u.Right * MeleeUnits.ToPixels) / 16f);
			int t = (int)Math.Floor(-u.Top * MeleeUnits.ToPixels / 16f);
			int b = (int)Math.Floor(-u.Bottom * MeleeUnits.ToPixels / 16f);
			return (l, r, t, b);
		}

		public static int BlastBoxWidth { get { var b = BlastBoxOffsets(); return b.Right - b.Left + 1; } }

		public static int BlastBoxHeight { get { var b = BlastBoxOffsets(); return b.Bottom - b.Top + 1; } }

		public static int BlastBoxArea => BlastBoxWidth * BlastBoxHeight;

		/// <summary>A fingerprint of the raster (for the persisted record: a differently rasterised FD is not "ours").</summary>
		public string RasterHash
		{
			get
			{
				ulong h = 14695981039346656037UL;
				foreach (int r in RowHalfTiles) { h ^= (uint)r; h *= 1099511628211UL; }
				foreach (int p in PlatformTriplets()) { h ^= (uint)p; h *= 1099511628211UL; }   // big-battlefield: none on Final Destination (its hash is unchanged)
				return h.ToString("x16");
			}
		}

		/// <summary>
		/// map_head points, the same walk as StageFile.Parse, kept here so this file does not depend on MeleeModes.
		/// Null when the symbol is missing or the walk fails. A missing slot stays zero at the caller.
		/// </summary>

	}
}
