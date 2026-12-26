// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// Pre-gap converter, reconstructed 2026-10-22 from <see cref="TileCollision"/> with the 1-tile hole pass removed:
	/// no GapBridgePass, no deferred-gap lists, no under-bridge ramp skip. Not a git blob (this tree cannot read one).
	/// A build with the gap gate off must hash-match <see cref="Build"/>. Do not update this file when TileCollision changes.
	/// Public constants, <see cref="TileCollision.Options"/>, KeepOut, Installed and the unit conversion are TileCollision's.
	/// Private masks are copied because TileCollision's are private. MeleeUnits is reached through those public conversions.
	/// </summary>
	public static class TileCollisionFrozen
	{
		private const int TilePx = TileCollision.TilePx;
		private const int LineStride = TileCollision.LineStride;
		private const int JointInts = TileCollision.JointInts;
		private const int KindFloor = TileCollision.KindFloor;
		private const int KindCeiling = TileCollision.KindCeiling;
		private const int KindRightWall = TileCollision.KindRightWall;
		private const int KindLeftWall = TileCollision.KindLeftWall;
		private const int FlagPlatform = TileCollision.FlagPlatform;
		private const int FlagLedge = TileCollision.FlagLedge;
		private const int FlagHostPlatform = TileCollision.FlagHostPlatform;
		private const int MaxJoints = TileCollision.MaxJoints;
		private const int BuildMaxLines = TileCollision.BuildMaxLines;
		private const int BuildMaxVerts = TileCollision.BuildMaxVerts;
		private const float LedgeStubUnits = TileCollision.LedgeStubUnits;
		private const float JointBoxMarginUnits = TileCollision.JointBoxMarginUnits;
		private const float SentinelOffsetUnits = TileCollision.SentinelOffsetUnits;

		private static bool StepRampsActive => TileCollision.StepRampsActive;
		private static List<(float X, float Y)> KeepOut => TileCollision.KeepOut;
		private static CollisionMesh Installed => TileCollision.Installed;

		private static float PxToUnitsX(int px, int originPxX) => TileCollision.PxToUnitsX(px, originPxX);
		private static float PxToUnitsY(int py, int originPxY) => TileCollision.PxToUnitsY(py, originPxY);
		private static float PxToUnitsX(float px, int originPxX) => TileCollision.PxToUnitsX(px, originPxX);
		private static float PxToUnitsY(float py, int originPxY) => TileCollision.PxToUnitsY(py, originPxY);

		// Private masks, copied. A later edit of TileCollision's masks will not update these, so gate-off parity fails.
		private const byte H0 = 1, H1 = 2, HAll = 3;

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

		private static bool IsOpen(TileCell c) => !IsSolidShape(c);

		private struct Seg
		{
			public int P0, P1;
			public sbyte Dx, Dy;
			public byte Kind;
			public bool Plat;
			public bool NoLedge;
			public int Comp;
			public int Cell;
		}

		private sealed class LineRec
		{
			public long K0, K1;
			public int Kind;
			public bool Plat, Ledge, Diagonal;
			public bool NoLedge;
			public int Comp;
			public int Prev = -1, Next = -1;
			public int Index;
		}

		private sealed class StepSite
		{
			public int Dir, X, Yb, L, StepCell, FloorCell, Partner = -1;
			public int[] Riser, Floor, Cont;
			public long Key;
			public bool Dead;
		}

		private const long StubKey = 1L << 40;

		public static CollisionMesh Build(TileCell[,] grid, int tileX, int tileY, int originPxX, int originPxY, out string why)
			=> Build(grid, tileX, tileY, originPxX, originPxY, null, out why);

		public static CollisionMesh Build(TileCell[,] grid, int tileX, int tileY, int originPxX, int originPxY, TileCollision.Options opt, out string why)
		{
			why = null;
			int w = grid.GetLength(0), h = grid.GetLength(1);
			int W2 = 2 * w + 1, H2 = 2 * h + 1;
			int Pt(int x, int y) => y * W2 + x;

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

			// No gap pass. Step ramps are the pre-gap pass: a riser is never skipped for standing under a bridge.
			bool stepRamps = opt?.StepRamps ?? StepRampsActive;
			int nRamps = 0, nBridges = 0, nDeferred = 0;
			long[] madeKeys = null;
			List<float> rampRegions = stepRamps ? StepRampPass(out nRamps, out nBridges, out nDeferred) : null;

			List<float> StepRampPass(out int ramps, out int bridges, out int deferred)
			{
				ramps = bridges = deferred = 0;
				List<(float X, float Y)> keepOut = opt?.KeepOut ?? KeepOut;
				long[] held = (opt?.Installed ?? Installed)?.RampKeys;
				long KeyOf(int dir, int x, int yb, int L) => ((long)(tileX * 2 + x) << 32) | ((long)(uint)(tileY * 2 + yb) << 4) | ((long)L << 1) | (dir > 0 ? 1L : 0L);
				float WX(int lx) => tileX * TilePx + lx * (TilePx / 2);
				float WY(int ly) => tileY * TilePx + ly * (TilePx / 2);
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
					int dir = g.Kind == KindLeftWall ? +1 : -1;
					int x = g.P0 % W2, yb = Math.Max(g.P0, g.P1) / W2;
					if ((dir > 0 ? Piece(x, yb + 1, x, yb, KindLeftWall) : Piece(x, yb, x, yb + 1, KindRightWall)) >= 0) continue;
					var riser = new List<int>(3);
					for (int k = 0; k < 3; k++)
					{
						int r = dir > 0 ? Piece(x, yb - k, x, yb - k - 1, KindLeftWall) : Piece(x, yb - k - 1, x, yb - k, KindRightWall);
						if (r < 0) break;
						riser.Add(r);
					}
					int L = riser.Count, yt = yb - L;
					if (L < 1 || L > 2) continue;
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
					if (cont.Length == 0) continue;
					bool free = dir > 0
						? Free(x - 1, yb - 1) && (L == 1 || (Free(x - 2, yb - 1) && Free(x - 1, yb - 2)))
						: Free(x, yb - 1) && (L == 1 || (Free(x + 1, yb - 1) && Free(x, yb - 2)));
					if (!free) continue;
					int fx = x - dir * L, fc = segs[floor[L - 1]].Comp;
					if (dir > 0 ? !Has(inAt, fx, yb, KindFloor, false, -1) && Has(inAt, fx, yb, KindLeftWall, true, fc) && HangOpen(Pt(fx, yb), -1)
					            : !Has(outAt, fx, yb, KindFloor, false, -1) && Has(outAt, fx, yb, KindRightWall, true, fc) && HangOpen(Pt(fx, yb), +1))
						continue;
					long key = KeyOf(dir, x, yb, L);
					if (keepOut.Count > 0 && (held == null || Array.BinarySearch(held, key) < 0)
					    && (dir > 0 ? Occupied(WX(x - L), WY(yb), WX(x), WY(yt), WY(yb)) : Occupied(WX(x), WY(yt), WX(x + L), WY(yb), WY(yb))))
					{
						deferred++;
						continue;
					}
					sites.Add(new StepSite
					{
						Dir = dir, X = x, Yb = yb, L = L, Riser = riser.ToArray(), Floor = floor.ToArray(), Cont = cont, Key = key,
						StepCell = segs[riser[0]].Cell, FloorCell = segs[floor[0]].Cell,
					});
				}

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
						if (t.Dir > 0) continue;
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
					g.Comp = Find(g.Cell);
					kept.Add(g);
				}
				segs.Clear();
				segs.AddRange(kept);
				return regions;
			}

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
					MakeLine(s);
			for (int l = 0; l < lines.Count; l++)
			{
				int a = segPrev[firstSegOf[l]], b = segNext[lastSegOf[l]];
				lines[l].Prev = a >= 0 ? lineOf[a] : -1;
				lines[l].Next = b >= 0 ? lineOf[b] : -1;
			}

			var ux = new float[W2];
			var uy = new float[H2];
			for (int x = 0; x < W2; x++) ux[x] = PxToUnitsX(tileX * TilePx + x * (TilePx / 2), originPxX);
			for (int y = 0; y < H2; y++) uy[y] = PxToUnitsY(tileY * TilePx + y * (TilePx / 2), originPxY);
			var stubX = new List<float>();
			var stubY = new List<float>();
			float KX(long k) => k >= StubKey ? stubX[(int)(k - StubKey)] : ux[(int)(k % W2)];
			float KY(long k) => k >= StubKey ? stubY[(int)(k - StubKey)] : uy[(int)(k / W2)];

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
					if (f.Next >= 0 && lines[f.Next].Prev == l) lines[f.Next].Prev = -1;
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

			var compJoint = new Dictionary<int, int>();
			var jointComps = new List<int>();
			foreach (var lr in lines)
				if (!compJoint.ContainsKey(lr.Comp)) { compJoint[lr.Comp] = -1; jointComps.Add(lr.Comp); }
			jointComps.Sort((a, b) => minCell[a].CompareTo(minCell[b]));
			for (int jj = 0; jj < jointComps.Count; jj++) compJoint[jointComps[jj]] = jj;
			int nj = jointComps.Count, nl = lines.Count;
			if (nl == 0)
			{
				CollisionMesh sky = Sentinel(grid, tileX, tileY, originPxX, originPxY);
				sky.StepRamps = stepRamps;
				return sky;
			}
			if (nl > BuildMaxLines || nj > MaxJoints)
			{
				why = $"{nl} lines / {nj} joints exceed the limit {BuildMaxLines} / {MaxJoints}";
				return null;
			}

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
				mesh.Lines[bl + 4] = -1;
				mesh.Lines[bl + 5] = -1;
				mesh.Lines[bl + 6] = flags;
				mesh.Lines[bl + 7] = (lr.Plat ? FlagPlatform | FlagHostPlatform : 0) | (lr.Ledge ? FlagLedge : 0);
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

		private static CollisionMesh Sentinel(TileCell[,] grid, int tileX, int tileY, int originPxX, int originPxY)
		{
			int w = grid.GetLength(0), h = grid.GetLength(1);
			float x0 = PxToUnitsX(tileX * TilePx, originPxX) - SentinelOffsetUnits;
			float y0 = PxToUnitsY((tileY + h) * TilePx, originPxY) - SentinelOffsetUnits;
			var mesh = new CollisionMesh
			{
				Verts = new[] { x0, y0, x0 + 1f, y0 },
				VertCount = 2,
				Lines = new[] { 0, 1, -1, -1, -1, -1, KindFloor, 0 },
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
			mesh.Joints[1] = 2;
			mesh.Joints[7] = 1;
			mesh.Joints[12] = BitConverter.SingleToInt32Bits(x0 - JointBoxMarginUnits);
			mesh.Joints[13] = BitConverter.SingleToInt32Bits(y0 - JointBoxMarginUnits);
			mesh.Joints[14] = BitConverter.SingleToInt32Bits(x0 + 1f + JointBoxMarginUnits);
			mesh.Joints[15] = BitConverter.SingleToInt32Bits(y0 + JointBoxMarginUnits);
			mesh.GroupRanges[1] = 1;
			mesh.Hash = HashOf(mesh);
			return mesh;
		}

		private static bool MayPair(in Seg a, in Seg b)
			=> a.Plat == b.Plat || (a.Kind == KindFloor && b.Kind == KindFloor);

		private static int PairScore(in Seg a, in Seg b)
		{
			int ax = a.Dx, ay = -a.Dy, bx = b.Dx, by = -b.Dy;
			long cross = (long)ax * by - (long)ay * bx;
			long dot = (long)ax * bx + (long)ay * by;
			int score = cross < 0 ? 2 : cross == 0 && dot > 0 ? 1 : 0;
			if (a.Kind == KindFloor && b.Kind == KindFloor) score += 10;
			if (a.Comp == b.Comp) score += 5;
			return score;
		}

		private static int Group(int kind) => kind switch
		{
			KindFloor => 0,
			KindCeiling => 1,
			KindRightWall => 2,
			_ => 3,
		};

		private static ulong HashOf(CollisionMesh m)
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
