// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Text;

namespace MeleeTerraria.Common.Terrasmash
{
    /// <summary>Pure reader shared by setup and the optional raw-stage loader. No disc measurements are embedded.</summary>
    public static class StageDiscArchive
    {
		public static (float X, float Y)[] ReadRightHull(byte[] d, out string why)
		{
			why = null;
			if (d.Length < 0x20) { why = "file too short"; return null; }
			uint dsize = U(d, 4), nrel = U(d, 8), npub = U(d, 12), next = U(d, 16);
			long tab = 0x20 + (long)dsize + nrel * 4L;
			long strs = tab + (npub + (long)next) * 8;
			if (strs > d.Length) { why = "bad archive header"; return null; }
			int coll = -1;
			for (int k = 0; k < npub; k++)
			{
				uint off = U(d, (int)(tab + 8 * k)), so = U(d, (int)(tab + 8 * k + 4));
				if (CString(d, (int)(strs + so)) == "coll_data")
					coll = (int)off;
			}
			if (coll < 0) { why = "no coll_data symbol"; return null; }
			const int Data = 0x20;
			int vp = (int)U(d, Data + coll), vn = (int)U(d, Data + coll + 4), lp = (int)U(d, Data + coll + 8), ln = (int)U(d, Data + coll + 12);
			if (vn <= 0 || vn > 4096 || ln <= 0 || ln > 4096) { why = "coll_data counts out of range"; return null; }
			var v = new (float X, float Y)[vn];
			for (int k = 0; k < vn; k++)
				v[k] = (F(d, Data + vp + 8 * k), F(d, Data + vp + 8 * k + 4));
			var lines = new (int V0, int V1, int Next)[ln];
			for (int k = 0; k < ln; k++)
			{
				int at = Data + lp + 16 * k;
				lines[k] = (S16(d, at), S16(d, at + 2), S16(d, at + 6));
			}
			int rwStart = S16(d, Data + coll + 0x10 + 4 * 2), rwCount = S16(d, Data + coll + 0x12 + 4 * 2);
			int flStart = S16(d, Data + coll + 0x10), flCount = S16(d, Data + coll + 0x12);
			if (flCount <= 0 || rwCount <= 0) { why = "no floor or no right wall"; return null; }
			// The deck's right end: the floor vertex with the largest x at y = 0.
			int deckEnd = -1;
			for (int k = flStart; k < flStart + flCount; k++)
				if (deckEnd < 0 || v[lines[k].V1].X > v[deckEnd].X)
					deckEnd = lines[k].V1;
			// Follow the right walls from that vertex, each starting where the previous ended, then the ceiling line that
			// starts at the last wall's end (the hull's bottom vertex: the ceiling runs right to left).
			var hull = new List<(float, float)> { v[deckEnd] };
			int cur = deckEnd;
			var used = new HashSet<int>();
			for (int guard = 0; guard < rwCount + 1; guard++)
			{
				int found = -1;
				for (int k = rwStart; k < rwStart + rwCount; k++)
					if (!used.Contains(k) && lines[k].V0 == cur) { found = k; break; }
				if (found < 0)
					break;
				used.Add(found);
				cur = lines[found].V1;
				hull.Add(v[cur]);
			}
			int ceStart = S16(d, Data + coll + 0x10 + 4 * 1), ceCount = S16(d, Data + coll + 0x12 + 4 * 1);
			for (int k = ceStart; k < ceStart + ceCount; k++)
				if (lines[k].V0 == cur && v[lines[k].V1].Y <= v[cur].Y)
				{
					hull.Add(v[lines[k].V1]);
					break;
				}
			if (hull.Count < 3 || hull[0].Item1 <= 0f || hull[0].Item2 != 0f) { why = "the right hull does not start at the deck's right end"; return null; }
			return hull.ToArray();
		}

		public static Dictionary<int, (float X, float Y)> ReadMapPoints(byte[] d)
		{
			try
			{
				if (d == null || d.Length < 0x20)
					return null;
				uint dsize = U(d, 4), nrel = U(d, 8), npub = U(d, 12), next = U(d, 16);
				long tab = 0x20 + (long)dsize + nrel * 4L;
				long strs = tab + (npub + (long)next) * 8;
				if (strs > d.Length)
					return null;
				int mapHead = -1;
				for (int k = 0; k < npub; k++)
				{
					uint off = U(d, (int)(tab + 8 * k)), so = U(d, (int)(tab + 8 * k + 4));
					if (CString(d, (int)(strs + so)) == "map_head")
						mapHead = (int)off;
				}
				if (mapHead < 0)
					return null;
				const int Data = 0x20;
				uint ep = U(d, Data + mapHead);
				int en = (int)U(d, Data + mapHead + 4);
				if (en <= 0 || en > 64)
					return null;
				var slots = new Dictionary<int, (float X, float Y)>();
				for (int e = 0; e < en; e++)
				{
					int eo = (int)ep + 0xC * e;
					uint root = U(d, Data + eo), pairs = U(d, Data + eo + 4);
					int npairs = (int)U(d, Data + eo + 8);
					if (npairs <= 0 || npairs > 256)
						continue;
					var nodes = new List<(uint J, uint Parent)>();
					MapWalk(d, root, 0, nodes);
					var parent = new Dictionary<uint, uint>();
					foreach (var (j, p) in nodes)
						parent[j] = p;
					for (int n = 0; n < npairs; n++)
					{
						int at = Data + (int)pairs + 4 * n;
						short idx = (short)((d[at] << 8) | d[at + 1]);
						short slot = (short)((d[at + 2] << 8) | d[at + 3]);
						if (idx < 0 || idx >= nodes.Count)
							continue;
						var chain = new List<uint>();
						for (uint x = nodes[idx].J; x != 0; x = parent.TryGetValue(x, out uint px) ? px : 0)
							chain.Add(x);
						chain.Reverse();
						double[,] m = MapIdentity();
						bool allPure = true;
						float tx = 0f, ty = 0f;
						foreach (uint x in chain)
						{
							double[,] mx = MapSrt(d, Data + (int)x, out bool pure);
							allPure &= pure;
							m = MapMul(m, mx);
							tx += F(d, Data + (int)x + 0x2C);
							ty += F(d, Data + (int)x + 0x30);
						}
						float px2 = allPure ? tx : (float)m[0, 3];
						float py2 = allPure ? ty : (float)m[1, 3];
						if (float.IsFinite(px2) && float.IsFinite(py2))
							slots[slot] = (px2, py2);
					}
				}
				return slots.Count == 0 ? null : slots;
			}
			catch (Exception)
			{
				return null;
			}
		}

		static void MapWalk(byte[] d, uint j, uint parent, List<(uint, uint)> outList)
		{
			const int Data = 0x20;
			int guard = 0;
			while (j != 0 && guard++ < 4096)
			{
				outList.Add((j, parent));
				uint c = U(d, Data + (int)j + 8);
				if (c != 0)
					MapWalk(d, c, j, outList);
				j = U(d, Data + (int)j + 0xC);
			}
		}

		static double[,] MapIdentity() => new double[,] { { 1, 0, 0, 0 }, { 0, 1, 0, 0 }, { 0, 0, 1, 0 } };

		static double[,] MapSrt(byte[] d, int j, out bool pure)
		{
			double rx = F(d, j + 0x14), ry = F(d, j + 0x18), rz = F(d, j + 0x1C);
			double sx = F(d, j + 0x20), sy = F(d, j + 0x24), sz = F(d, j + 0x28);
			double tx = F(d, j + 0x2C), ty = F(d, j + 0x30), tz = F(d, j + 0x34);
			double cx = Math.Cos(rx), snx = Math.Sin(rx), cy = Math.Cos(ry), sny = Math.Sin(ry), cz = Math.Cos(rz), snz = Math.Sin(rz);
			double[,] r =
			{
				{ cy * cz, snx * sny * cz - cx * snz, cx * sny * cz + snx * snz },
				{ cy * snz, snx * sny * snz + cx * cz, cx * sny * snz - snx * cz },
				{ -sny, snx * cy, cx * cy },
			};
			var m = new double[3, 4];
			m[0, 0] = r[0, 0] * sx; m[0, 1] = r[0, 1] * sy; m[0, 2] = r[0, 2] * sz; m[0, 3] = tx;
			m[1, 0] = r[1, 0] * sx; m[1, 1] = r[1, 1] * sy; m[1, 2] = r[1, 2] * sz; m[1, 3] = ty;
			m[2, 0] = r[2, 0] * sx; m[2, 1] = r[2, 1] * sy; m[2, 2] = r[2, 2] * sz; m[2, 3] = tz;
			pure = rx == 0 && ry == 0 && rz == 0 && sx == 1 && sy == 1 && sz == 1;
			return m;
		}

		static double[,] MapMul(double[,] a, double[,] b)
		{
			var o = new double[3, 4];
			for (int r = 0; r < 3; r++)
			for (int c = 0; c < 4; c++)
				o[r, c] = a[r, 0] * b[0, c] + a[r, 1] * b[1, c] + a[r, 2] * b[2, c] + (c == 3 ? a[r, 3] : 0.0);
			return o;
		}

		private static uint U(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
		private static int S16(byte[] d, int o) => (short)((d[o] << 8) | d[o + 1]);
		private static float F(byte[] d, int o) => BitConverter.Int32BitsToSingle((int)U(d, o));

		private static string CString(byte[] d, int o)
		{
			int e = o;
			while (e < d.Length && d[e] != 0) e++;
			return Encoding.ASCII.GetString(d, o, e - o);
		}
    }
}
