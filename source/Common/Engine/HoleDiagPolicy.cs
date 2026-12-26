// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// Hole diagnostics (2026-10-23, user: a fighter fell into a 1-tile hole over a lava cavity and stayed; the code alone could not say why the
	/// gap pass did not bridge it). Everything here is Terraria-free and runs headless; TileCollisionStreaming wires it to the log.
	/// Two sources, one format:
	///  - BUILD: a gap pass that rejected a plausible 1-tile hole near a fighter (TileCollision.HoleDiagHook) writes one "[holediag]" line per hole;
	///  - WATCH: a fighter whose feet stay below the floor line inside a 1-tile-wide column (<see cref="HoleDiagWatch"/>) gets a "[holediag] fall-in"
	///    line, then the same build is replayed on the mesh the engine holds with every hole near him reported, bridged ones included.
	/// A line per hole and per verdict, throttled (<see cref="HoleDiagThrottle"/>). Nothing here changes a mesh, a fighter or a tile.
	/// </summary>
	public static class HoleDiagLog
	{
		/// <summary>The log sink (TileCollisionStreaming.Load sets it to the mod's logger); null = diagnostics off.</summary>
		public static Action<string> Sink;
		/// <summary>The game's update counter, the clock of every other engine line ("f=").</summary>
		public static Func<uint> Frame;
		/// <summary>Terraria's liquid in a world tile: '.' none, 'w' water, 'l' lava, 'h' honey, 's' shimmer, '?' unknown. null = not available.</summary>
		public static Func<int, int, char> LiquidAt;
		/// <summary>Terraria's own view of a tile (type, flags) for the cells that decide a hole; null = not available.</summary>
		public static Func<int, int, string> RawAt;

		public static readonly HoleDiagThrottle Throttle = new();
		public static readonly HoleDiagWatch Watch = new();
		private static bool _legend;

		public const string Legend = "[holediag] legend: cells .=empty #=solid ==platform h=half block a=slope down-left b=slope down-right c=slope up-left d=slope up-right " +
			"e,f=platform slope n=no-ledge platform ?=outside the window; liquid .=none w=water l=lava h=honey s=shimmer; rows run top to bottom, '/' between rows; " +
			"a hole's bridge decision never reads the liquid (the gap pass sees the cells only)";

		public static void Install(Action<string> sink, Func<uint> frame, Func<int, int, char> liquid, Func<int, int, string> raw)
		{
			Sink = sink;
			Frame = frame;
			LiquidAt = liquid;
			RawAt = raw;
			_legend = false;
			Throttle.Reset();
			Watch.Reset();
			TileCollision.HoleDiagHook = OnBatch;
		}

		/// <summary>A world was unloaded: forget the dwell counts and the holes already written (a new world may reuse the same tile coordinates).</summary>
		public static void WorldChanged() { Throttle.Reset(); Watch.Reset(); }   // hd-world

		public static void Uninstall()
		{
			if (TileCollision.HoleDiagHook == (Action<HoleDiagBatch>)OnBatch)
				TileCollision.HoleDiagHook = null;
			Sink = null;
			Frame = null;
			LiquidAt = null;
			RawAt = null;
			Watch.Reset();
		}

		private static uint Now() => Frame?.Invoke() ?? 0;

		private static void Write(string line)
		{
			if (Sink == null)
				return;
			if (!_legend)
			{
				_legend = true;
				Sink(Legend);
			}
			Sink(line);
		}

		/// <summary>TileCollision.HoleDiagHook: a build that rejected a plausible 1-tile hole near a fighter. One line per hole, throttled.</summary>
		public static void OnBatch(HoleDiagBatch batch)
		{
			if (Sink == null || batch == null)
				return;
			uint frame = Now();
			foreach (HoleGroup g in HoleDiagFormat.Groups(batch))
			{
				if (g.Taken && !batch.All)
					continue;   // a bridge the build laid (or held, or waits with) is not news; the install event names it
				if (!Throttle.Allow(g.Key, (int)g.Primary, frame, out int suppressed))
					continue;
				Write(HoleDiagFormat.HoleLine(batch, g, frame, suppressed, LiquidAt, RawAt));
			}
		}

		/// <summary>
		/// The hole watch found a fighter inside a 1-tile column long enough: write the fall-in line, then replay the gap pass over the mesh the engine
		/// holds with every fighter's feet in the keep-out and report every hole near them. The replay builds into the void (its mesh is dropped).
		/// </summary>
		public static void FallIn(CollisionMesh mesh, List<(float X, float Y)> feet, int fighter, in HoleFallProbe.Slot slot, int dwell, uint frame, int suppressed)
		{
			if (Sink == null || mesh?.Grid == null)
				return;
			try
			{
				FallInReport(mesh, feet, fighter, in slot, dwell, frame, suppressed);
			}
			catch (Exception ex)
			{
				TileCollision.HoleDiagErrors++;   // a diagnostic never costs the tick
				Write("[holediag] f=" + frame.ToString(CultureInfo.InvariantCulture) + " the fall-in report failed: " + ex.GetType().Name + ": " + ex.Message);
			}
		}

		private static void FallInReport(CollisionMesh mesh, List<(float X, float Y)> feet, int fighter, in HoleFallProbe.Slot slot, int dwell, uint frame, int suppressed)
		{
			Write(HoleDiagFormat.FallInLine(mesh, feet, fighter, in slot, dwell, frame, suppressed, LiquidAt, RawAt));
			HoleDiagBatch got = null;
			string why = null;
			if (mesh.GapBridgeTiles > 0)
			{
				var opt = new TileCollision.Options
				{
					StepRamps = mesh.StepRamps,
					GapBridgeTiles = mesh.GapBridgeTiles,
					KeepOut = new List<(float X, float Y)>(feet),
					Installed = mesh,
					HoleDiag = b => got = b,
					HoleDiagAll = true,
				};
				TileCollision.Build(mesh.Grid, mesh.TileX, mesh.TileY, mesh.OriginPxX, mesh.OriginPxY, opt, out why);
			}
			int lines = 0;
			if (got != null)
				foreach (HoleGroup g in HoleDiagFormat.Groups(got))
				{
					// the holes that touch the fighter's column, or sit within two tiles of it
					if (g.HoleTileX + g.WidthTiles + 2 < slot.TileX || g.HoleTileX - 2 > slot.TileX)
						continue;
					if (lines++ >= 4)
						break;
					Write(HoleDiagFormat.HoleLine(got, g, frame, 0, LiquidAt, RawAt));
				}
			if (lines == 0)
				Write(HoleDiagFormat.NoCandidateLine(mesh, slot, frame, why));
		}
	}

	/// <summary>
	/// Which holes may write a line, and when. A hole is a (tile x, rim tile y) key; a verdict is the gap pass's outcome for it. The same verdict for the
	/// same hole is written again only after <see cref="RepeatFrames"/>; a changed verdict after <see cref="ChangeGapFrames"/>; and no more than
	/// <see cref="BurstLines"/> lines in <see cref="BurstFrames"/> for all holes together (the lines lost are counted on the next line written).
	/// The table keeps at most <see cref="MaxHoles"/> holes (the oldest goes first).
	/// </summary>
	public sealed class HoleDiagThrottle
	{
		public const uint RepeatFrames = 1800;
		public const uint ChangeGapFrames = 30;
		public const int BurstLines = 6;
		public const uint BurstFrames = 300;
		public const int MaxHoles = 128;

		private struct Entry
		{
			public int Outcome;
			public uint Last;
		}

		private readonly Dictionary<long, Entry> _holes = new();
		private readonly uint[] _recent = new uint[BurstLines];
		private int _recentCount, _recentNext;
		private int _lost;

		public int Holes => _holes.Count;

		public void Reset()
		{
			_holes.Clear();
			_recentCount = _recentNext = _lost = 0;
		}

		/// <param name="suppressed">How many lines the burst limit dropped since the last line written.</param>
		public bool Allow(long hole, int outcome, uint frame, out int suppressed)
		{
			suppressed = 0;
			if (_holes.TryGetValue(hole, out Entry known) && frame >= known.Last)
			{
				uint age = frame - known.Last;
				if (known.Outcome == outcome ? age < RepeatFrames : age < ChangeGapFrames)   // hd-repeat, hd-change
					return false;
			}
			if (!BurstOk(frame))
			{
				_lost++;
				return false;
			}
			if (!_holes.ContainsKey(hole) && _holes.Count >= MaxHoles)
				EvictOldest();
			_holes[hole] = new Entry { Outcome = outcome, Last = frame };
			suppressed = _lost;
			_lost = 0;
			return true;
		}

		private bool BurstOk(uint frame)
		{
			if (_recentCount == BurstLines)
			{
				uint oldest = _recent[_recentNext];
				if (frame >= oldest && frame - oldest < BurstFrames)   // hd-burst
					return false;
			}
			_recent[_recentNext] = frame;
			_recentNext = (_recentNext + 1) % BurstLines;
			if (_recentCount < BurstLines)
				_recentCount++;
			return true;
		}

		private void EvictOldest()
		{
			long oldestKey = 0;
			uint oldest = uint.MaxValue;
			bool any = false;
			foreach (var kv in _holes)
				if (!any || kv.Value.Last < oldest)
				{
					any = true;
					oldest = kv.Value.Last;
					oldestKey = kv.Key;
				}
			if (any)
				_holes.Remove(oldestKey);   // hd-evict
		}
	}

	/// <summary>One hole the gap pass looked at: every verdict it recorded for the same two rims (either pass), and the main one.</summary>
	public sealed class HoleGroup
	{
		/// <summary>The pass of the main verdict (1 = from the left rim, 2 = the mirror).</summary>
		public int Phase;
		public int Lx, Ly, Rx;
		/// <summary>The right rim row of the main verdict (lattice).</summary>
		public int Ry;
		public readonly List<HoleRec> Recs = new();
		/// <summary>Installed, Held or Deferred when the pass took the hole; else the filter of the first pass that got furthest (see <see cref="HoleDiagFormat.Slot"/>).</summary>
		public HoleWhy Primary;
		public bool Taken;
		/// <summary>World tile of the first hole cell and of the rim row (the floor line).</summary>
		public int HoleTileX, RimTileY, WidthTiles;
		public long Key;
	}

	/// <summary>The text of the hole diagnostics.</summary>
	public static class HoleDiagFormat
	{
		private static CultureInfo C => CultureInfo.InvariantCulture;

		public static char CellChar(TileCell c) => c switch
		{
			TileCell.Empty => '.',
			TileCell.Solid => '#',
			TileCell.Platform => '=',
			TileCell.HalfBlock => 'h',
			TileCell.SlopeDownLeft => 'a',
			TileCell.SlopeDownRight => 'b',
			TileCell.SlopeUpLeft => 'c',
			TileCell.SlopeUpRight => 'd',
			TileCell.PlatformSlopeDownLeft => 'e',
			TileCell.PlatformSlopeDownRight => 'f',
			TileCell.PlatformNoLedge => 'n',
			_ => '?',
		};

		/// <summary>The filter a verdict stops at: 0 start rim, 1 window, 2 hole free, 3 depth, 4 far rim, 5 nothing taken (the summary).</summary>
		public static int Slot(HoleWhy why, int phase) => why switch
		{
			HoleWhy.LeftCovered or HoleWhy.LeftNoDrop => 0,
			HoleWhy.RightUsed or HoleWhy.RightCovered => phase == 2 ? 0 : 4,
			HoleWhy.WindowEdge => 1,
			HoleWhy.HoleBlocked => 2,
			HoleWhy.NotDeeper => 3,
			HoleWhy.NoRightFloor or HoleWhy.RightChain or HoleWhy.RightNoDrop or HoleWhy.LeftChain or HoleWhy.NoLeftFace => 4,
			_ => 5,
		};

		private static readonly string[] SlotNames = { "startRim", "window", "hole", "depth", "farRim" };

		private static int FloorDiv2(int v) => v >= 0 ? v / 2 : -((-v + 1) / 2);

		/// <summary>
		/// Groups the batch's verdicts by hole (left lattice x and y, right lattice x: both passes land on the same group) and picks each one's main
		/// verdict: the bridge when the pass took the hole; else, among the first pass's verdicts (the mirror pass only adds), the filter that got furthest.
		/// </summary>
		public static List<HoleGroup> Groups(HoleDiagBatch b)
		{
			var list = new List<HoleGroup>();
			foreach (HoleRec r in b.Recs)
			{
				HoleGroup g = null;
				foreach (HoleGroup have in list)
					if (have.Lx == r.Lx && have.Ly == r.Ly && have.Rx == r.Rx)
					{
						g = have;
						break;
					}
				if (g == null)
				{
					g = new HoleGroup { Lx = r.Lx, Ly = r.Ly, Rx = r.Rx };
					list.Add(g);
				}
				g.Recs.Add(r);
			}
			foreach (HoleGroup g in list)
			{
				g.Primary = HoleWhy.None;
				int firstPass = 2;
				foreach (HoleRec r in g.Recs)
					if (r.Phase < firstPass)
						firstPass = r.Phase;
				int best = -1;
				foreach (HoleRec r in g.Recs)
				{
					if (r.Why == HoleWhy.Installed || r.Why == HoleWhy.Held || r.Why == HoleWhy.Deferred)
					{
						g.Taken = true;
						g.Primary = r.Why;
						g.Phase = r.Phase;
						g.Ry = r.Ry;
						break;
					}
					if (r.Phase != firstPass)
						continue;
					int rank = r.Why == HoleWhy.NoBridge ? 0 : 1 + Slot(r.Why, r.Phase);
					if (rank > best)
					{
						best = rank;
						g.Primary = r.Why;
						g.Phase = r.Phase;
						g.Ry = r.Ry;
					}
				}
				g.HoleTileX = b.TileX + FloorDiv2(g.Lx);
				g.RimTileY = b.TileY + FloorDiv2(g.Ly);
				g.WidthTiles = Math.Max(1, (g.Rx - g.Lx) / 2);
				g.Key = ((long)g.HoleTileX << 32) ^ (uint)g.RimTileY;
			}
			return list;
		}

		public static string Rows(TileCell[,] grid, int tileX, int tileY, int x0, int x1, int y0, int y1, Func<int, int, char> liquid)
		{
			var sb = new StringBuilder();
			int w = grid.GetLength(0), h = grid.GetLength(1);
			for (int y = y0; y <= y1; y++)
			{
				if (y != y0)
					sb.Append('/');
				for (int x = x0; x <= x1; x++)
				{
					int i = x - tileX, j = y - tileY;
					if (liquid != null)
						sb.Append(i < 0 || j < 0 || i >= w || j >= h ? '?' : liquid(x, y));
					else
						sb.Append(i < 0 || j < 0 || i >= w || j >= h ? '?' : CellChar(grid[i, j]));
				}
			}
			return sb.ToString();
		}

		private static string Tile(float px) => ((int)MathF.Floor(px / TileCollision.TilePx)).ToString(C);

		private static string F1(float v) => v.ToString("0.0", C);

		/// <summary>One hole, one line: where it is, the verdict, each filter's result, the cells and the liquid around it, and the fighters near it.</summary>
		public static string HoleLine(HoleDiagBatch b, HoleGroup g, uint frame, int suppressed, Func<int, int, char> liquid, Func<int, int, string> raw)
		{
			var sb = new StringBuilder(480);
			sb.Append("[holediag] f=").Append(frame.ToString(C));
			sb.Append(" hole tile x=").Append(g.HoleTileX.ToString(C)).Append(" w=").Append(g.WidthTiles.ToString(C));
			sb.Append(" rim y=").Append(g.RimTileY.ToString(C));
			int rightTileX = b.TileX + FloorDiv2(g.Rx), rightTileY = b.TileY + FloorDiv2(g.Ry);
			sb.Append(" rims L(").Append((g.HoleTileX - 1).ToString(C)).Append(',').Append(g.RimTileY.ToString(C)).Append(")|R(")
				.Append(rightTileX.ToString(C)).Append(',').Append(rightTileY.ToString(C)).Append(')');
			sb.Append(" verdict=").Append(Verdict(g.Primary));
			sb.Append("; filters");
			Filters(sb, b, g);
			// the bottom the depth search found
			foreach (HoleRec r in g.Recs)
			{
				int row = r.Why == HoleWhy.Installed || r.Why == HoleWhy.Held || r.Why == HoleWhy.Deferred ? r.BottomRow : r.FloorRow;
				if (row > 0)
				{
					sb.Append("; bottom ").Append(row >= 2 * b.Height ? "open to the window's end y=" + (b.TileY + b.Height).ToString(C) : "first blocked row y=" + (b.TileY + FloorDiv2(row)).ToString(C));
					break;
				}
			}
			sb.Append("; attempts");
			foreach (HoleRec r in g.Recs)
				sb.Append(' ').Append(r.Phase == 1 ? "p1(dy" + (r.Dy > 0 ? "+" : "") + (r.Dy * 8).ToString(C) + "px)" : "p2").Append('=').Append(r.Why.ToString());
			if (b.Dropped > 0)
				sb.Append(" (+").Append(b.Dropped.ToString(C)).Append(" verdicts dropped)");
			Fighters(sb, b, g);
			int x0 = g.HoleTileX - 3, x1 = g.HoleTileX + g.WidthTiles + 2, y0 = g.RimTileY - 3, y1 = g.RimTileY + 6;
			sb.Append("; cells x").Append(x0.ToString(C)).Append("..").Append(x1.ToString(C)).Append(" y").Append(y0.ToString(C)).Append("..").Append(y1.ToString(C))
				.Append(" [").Append(Rows(b.Grid, b.TileX, b.TileY, x0, x1, y0, y1, null)).Append(']');
			if (liquid != null)
				sb.Append(" liquid [").Append(Rows(b.Grid, b.TileX, b.TileY, x0, x1, y0, y1, liquid)).Append(']');
			if (raw != null)
			{
				sb.Append(" raw");
				AppendRaw(sb, raw, "L", g.HoleTileX - 1, g.RimTileY);
				AppendRaw(sb, raw, "R", rightTileX, rightTileY);
				AppendRaw(sb, raw, "in", g.HoleTileX, g.RimTileY);
				AppendRaw(sb, raw, "under", g.HoleTileX, g.RimTileY + 1);
			}
			if (suppressed > 0)
				sb.Append("; ").Append(suppressed.ToString(C)).Append(" line(s) lost to the burst limit");
			return sb.ToString();
		}

		private static void AppendRaw(StringBuilder sb, Func<int, int, string> raw, string name, int x, int y)
			=> sb.Append(' ').Append(name).Append('(').Append(x.ToString(C)).Append(',').Append(y.ToString(C)).Append(")=").Append(raw(x, y));

		public static string Verdict(HoleWhy w) => w switch
		{
			HoleWhy.Installed => "bridge installed",
			HoleWhy.Held => "bridge held (the engine already has it)",
			HoleWhy.Deferred => "bridge deferred (a fighter is inside the slot)",
			_ => "no bridge: " + w,
		};

		private static void Filters(StringBuilder sb, HoleDiagBatch b, HoleGroup g)
		{
			int fail = g.Taken ? 5 : Slot(g.Primary, g.Phase);
			HoleRec main = g.Recs[0];
			foreach (HoleRec r in g.Recs)
				if (r.Why == g.Primary)
				{
					main = r;
					break;
				}
			for (int i = 0; i < 5; i++)
			{
				sb.Append(' ').Append(SlotNames[i]).Append(':');
				if (i < fail)
					sb.Append("ok");
				else if (i == fail)
				{
					sb.Append("FAIL(").Append(g.Primary);
					if (g.Primary == HoleWhy.NotDeeper)
						sb.Append(" first blocked y=").Append((b.TileY + FloorDiv2(main.FloorRow)).ToString(C)).Append(" rim y=").Append(g.RimTileY.ToString(C));
					sb.Append(')');
				}
				else
					sb.Append('-');
			}
			sb.Append(" occupied:").Append(g.Taken ? (g.Primary == HoleWhy.Deferred ? "yes (waits)" : "no") : "-");
		}

		private static bool Near(HoleGroup g, float fx, float fy, int tileX, int tileY)
		{
			float x0 = (tileX + FloorDiv2(Math.Min(g.Lx, g.Rx))) * TileCollision.TilePx - HoleDiagCollector.NearSidePx;
			float x1 = (tileX + FloorDiv2(Math.Max(g.Lx, g.Rx)) + 1) * TileCollision.TilePx + HoleDiagCollector.NearSidePx;
			float yRim = g.RimTileY * TileCollision.TilePx;
			return fx >= x0 && fx <= x1 && fy >= yRim - HoleDiagCollector.NearAbovePx && fy <= yRim + HoleDiagCollector.NearBelowPx;
		}

		private static void Fighters(StringBuilder sb, HoleDiagBatch b, HoleGroup g)
		{
			sb.Append("; feet");
			bool any = false;
			for (int i = 0; b.Feet != null && i < b.Feet.Count; i++)
			{
				var (fx, fy) = b.Feet[i];
				if (!Near(g, fx, fy, b.TileX, b.TileY))
					continue;
				any = true;
				int tx = (int)MathF.Floor(fx / TileCollision.TilePx), ty = (int)MathF.Floor((fy - 1f) / TileCollision.TilePx);
				sb.Append(" #").Append(i.ToString(C)).Append(" px(").Append(F1(fx)).Append(',').Append(F1(fy)).Append(") tile(").Append(tx.ToString(C)).Append(',').Append(ty.ToString(C))
					.Append(") dx=").Append((tx - g.HoleTileX).ToString(C)).Append(" dy=").Append((ty - g.RimTileY).ToString(C))
					.Append(fy > g.RimTileY * TileCollision.TilePx + 0.5f ? " below the rim line" : " above the rim line");
			}
			if (!any)
				sb.Append(" none near");
		}

		/// <summary>The fall-in header: the fighter, his feet, the slot, what the mesh holds over it, the cells and the liquid around the column.</summary>
		public static string FallInLine(CollisionMesh m, List<(float X, float Y)> feet, int fighter, in HoleFallProbe.Slot slot, int dwell, uint frame, int suppressed,
			Func<int, int, char> liquid, Func<int, int, string> raw)
		{
			var sb = new StringBuilder(480);
			var (fx, fy) = fighter >= 0 && fighter < feet.Count ? feet[fighter] : (0f, 0f);
			sb.Append("[holediag] f=").Append(frame.ToString(C)).Append(" fall-in fighter #").Append(fighter.ToString(C));
			sb.Append(" feet px(").Append(F1(fx)).Append(',').Append(F1(fy)).Append(") tile(").Append(slot.TileX.ToString(C)).Append(',').Append(slot.FeetRow.ToString(C)).Append(')');
			sb.Append(" in a 1-tile column: rim y=").Append(slot.RimRow.ToString(C)).Append(", ").Append((slot.FeetRow - slot.RimRow + 1).ToString(C)).Append(" row(s) down, ")
				.Append(dwell.ToString(C)).Append(" frames inside");
			sb.Append("; mesh: gap bridges ").Append(m.GapBridges.ToString(C)).Append(", ").Append(m.DeferredGaps.ToString(C)).Append(" waiting, gap width gate ").Append(m.GapBridgeTiles.ToString(C));
			sb.Append("; over this column: ").Append(SpanOver(m.GapSpans, fx, "installed")).Append(' ').Append(SpanOver(m.DeferredGapSpans, fx, "waiting"));
			int x0 = slot.TileX - 3, x1 = slot.TileX + 3, y0 = slot.RimRow - 3, y1 = slot.FeetRow + 4;
			sb.Append("; cells x").Append(x0.ToString(C)).Append("..").Append(x1.ToString(C)).Append(" y").Append(y0.ToString(C)).Append("..").Append(y1.ToString(C))
				.Append(" [").Append(Rows(m.Grid, m.TileX, m.TileY, x0, x1, y0, y1, null)).Append(']');
			if (liquid != null)
				sb.Append(" liquid [").Append(Rows(m.Grid, m.TileX, m.TileY, x0, x1, y0, y1, liquid)).Append(']');
			if (raw != null)
			{
				sb.Append(" raw");
				AppendRaw(sb, raw, "L", slot.TileX - 1, slot.RimRow);
				AppendRaw(sb, raw, "R", slot.TileX + 1, slot.RimRow);
				AppendRaw(sb, raw, "in", slot.TileX, slot.RimRow);
				AppendRaw(sb, raw, "feet", slot.TileX, slot.FeetRow);
			}
			if (suppressed > 0)
				sb.Append("; ").Append(suppressed.ToString(C)).Append(" line(s) lost to the burst limit");
			return sb.ToString();
		}

		/// <summary>"installed [x0,y0,x1,y1]" for the first span whose x range holds <paramref name="px"/>, else "no installed span".</summary>
		private static string SpanOver(float[] spans, float px, string what)
		{
			for (int i = 0; spans != null && i + 3 < spans.Length; i += 4)
			{
				float a = Math.Min(spans[i], spans[i + 2]), z = Math.Max(spans[i], spans[i + 2]);
				if (px >= a - 1f && px <= z + 1f)
					return what + " [" + spans[i].ToString("0.##", C) + "," + spans[i + 1].ToString("0.##", C) + "," + spans[i + 2].ToString("0.##", C) + "," + spans[i + 3].ToString("0.##", C) + "]";
			}
			return "no " + what + " span";
		}

		public static string NoCandidateLine(CollisionMesh m, in HoleFallProbe.Slot slot, uint frame, string buildWhy)
			=> "[holediag] f=" + frame.ToString(C) + " fall-in replay: " +
			   (m.GapBridgeTiles <= 0 ? "the mesh was built with the gap pass off (width gate 0)"
			    : buildWhy != null ? "the replay could not build (" + buildWhy + ")"
			    : "the gap pass looked at no hole within two tiles of column x=" + slot.TileX.ToString(C) + " (no floor end that drops and no slot shape there: the column is not a hole the pass can see)");
	}

	/// <summary>Finds a fighter inside a 1-tile-wide column, below its rim, in the cells of the mesh the engine holds.</summary>
	public static class HoleFallProbe
	{
		/// <summary>The column a fighter is in: world tile x, the rim row (the first row with a wall on both sides, whose top is the floor line) and the feet's row.</summary>
		public readonly struct Slot
		{
			public readonly int TileX, RimRow, FeetRow;
			public Slot(int tileX, int rimRow, int feetRow) { TileX = tileX; RimRow = rimRow; FeetRow = feetRow; }
			public long Key => ((long)TileX << 32) ^ (uint)RimRow;
		}

		private static bool Blocked(TileCell c) => !TileCollision.IsOpen(c);

		/// <summary>
		/// True when the point one pixel over the feet (fx, fy in world px, +Y down) is in an open cell with a solid on both sides, and so are all the rows
		/// above it up to the rim: the fighter is below the floor line of a column one tile wide. A mesh without cells answers false.
		/// </summary>
		public static bool InSlot(CollisionMesh m, float fx, float fy, out Slot slot)
		{
			slot = default;
			TileCell[,] g = m?.Grid;
			if (g == null)
				return false;
			int tx = (int)MathF.Floor(fx / TileCollision.TilePx), ty = (int)MathF.Floor((fy - 1f) / TileCollision.TilePx);
			int i = tx - m.TileX, j = ty - m.TileY;
			if (i < 1 || j < 1 || i >= m.Width - 1 || j >= m.Height)
				return false;
			if (Blocked(g[i, j]) || !Blocked(g[i - 1, j]) || !Blocked(g[i + 1, j]))
				return false;
			int r = j;
			while (r - 1 >= 0 && !Blocked(g[i, r - 1]) && Blocked(g[i - 1, r - 1]) && Blocked(g[i + 1, r - 1]))   // hd-climb
				r--;
			slot = new Slot(tx, m.TileY + r, ty);
			return true;
		}
	}

	/// <summary>
	/// The hole watch: counts, per fighter, the frames in a row spent inside the same 1-tile column and, at <see cref="DwellFrames"/>, asks for the
	/// fall-in report once (a fighter falling through a slot is inside it for a few frames only; one wedged there stays). The throttle keeps
	/// the same column from being reported again for <see cref="HoleDiagThrottle.RepeatFrames"/>.
	/// </summary>
	public sealed class HoleDiagWatch
	{
		public const int DwellFrames = 15;
		public const int MaxFighters = 8;
		private readonly long[] _key = new long[MaxFighters];
		private readonly int[] _frames = new int[MaxFighters];
		private readonly List<(float X, float Y)> _scratch = new();

		/// <summary>Reports written by <see cref="Step"/> (the counter the tests and the log summary read).</summary>
		public int Reports { get; private set; }

		public void Reset()
		{
			Array.Clear(_key, 0, _key.Length);
			Array.Clear(_frames, 0, _frames.Length);
			Reports = 0;
		}

		/// <summary>
		/// One game tick. <paramref name="feet"/> are the fighters' feet, world px (TileCollision.KeepOut as the streamer fills it). Allocation free until a
		/// report is due.
		/// </summary>
		public void Step(uint frame, CollisionMesh mesh, List<(float X, float Y)> feet)
		{
			if (HoleDiagLog.Sink == null || mesh?.Grid == null || feet == null)
				return;
			int n = Math.Min(feet.Count, MaxFighters);
			for (int f = 0; f < n; f++)
			{
				if (!HoleFallProbe.InSlot(mesh, feet[f].X, feet[f].Y, out HoleFallProbe.Slot slot))
				{
					_frames[f] = 0;
					_key[f] = 0;
					continue;
				}
				long key = slot.Key | 1L << 62;   // never 0
				_frames[f] = key == _key[f] ? _frames[f] + 1 : 1;
				_key[f] = key;
				if (_frames[f] != DwellFrames)   // hd-dwell
					continue;
				if (!HoleDiagLog.Throttle.Allow(key, 100, frame, out int suppressed))
					continue;
				Reports++;
				_scratch.Clear();
				_scratch.AddRange(feet);
				HoleDiagLog.FallIn(mesh, _scratch, f, in slot, _frames[f], frame, suppressed);
			}
			for (int f = n; f < MaxFighters; f++)
			{
				_frames[f] = 0;
				_key[f] = 0;
			}
		}
	}
}
