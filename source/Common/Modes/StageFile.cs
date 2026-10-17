// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// The general points of a stage archive, read from the USER'S OWN GrNLa.dat (Final Destination) the way the game's
	/// Ground_801C34AC registers them in StageInfo.x280: the file's public symbol map_head holds remap entries
	/// {HSD_Joint* root; s16 pairs[n][2] = (joint pre-order index, x280 slot); n}; each point is the world translation of
	/// that joint through its chain of HSD_Joint SRTs (+0x14 rotation, +0x20 scale, +0x2C translation; +0x8 child, +0xC next).
	/// A port of scratchpad engine_crowd/grpoints.py (agent:engine-crowdsfx), whose output the 29-recording bench uses:
	/// pure-translation chains sum the float32 translations from the root down, exactly as that script does.
	/// Nothing is shipped: the numbers come from the user's file at run time (docs/DAMAGE_MODES.md section 6).
	/// THIS FILE IS TERRARIA-FREE (a bench can compile it).
	/// </summary>
	public static class StageFile
	{
		public const string FinalDestinationFile = "GrNLa.dat";

		/// <summary>The points of map_head, sorted by slot. Null plus <paramref name="why"/> when the file cannot be read.</summary>
		public static MeleeModesNative.MtbStagePoint[] ReadPoints(string path, out string why)
		{
			why = null;
			try
			{
				byte[] d = File.ReadAllBytes(path);
				return Parse(d, out why);
			}
			catch (Exception e)
			{
				why = $"{Path.GetFileName(path)}: {e.GetType().Name}: {e.Message}";
				return null;
			}
		}

		public static MeleeModesNative.MtbStagePoint[] Parse(byte[] d, out string why)
		{
			why = null;
			if (d.Length < 0x20) { why = "file too short"; return null; }
			uint dsize = U(d, 4), nrel = U(d, 8), npub = U(d, 12), next = U(d, 16);
			long tab = 0x20 + (long)dsize + nrel * 4L;
			long strs = tab + (npub + (long)next) * 8;
			if (strs > d.Length) { why = "bad archive header"; return null; }
			int mapHead = -1;
			for (int k = 0; k < npub; k++)
			{
				uint off = U(d, (int)(tab + 8 * k)), so = U(d, (int)(tab + 8 * k + 4));
				if (CString(d, (int)(strs + so)) == "map_head")
					mapHead = (int)off;
			}
			if (mapHead < 0) { why = "no map_head symbol"; return null; }
			const int Data = 0x20;
			uint ep = U(d, Data + mapHead);
			int en = I(d, Data + mapHead + 4);
			var slots = new SortedDictionary<int, MeleeModesNative.MtbStagePoint>();
			for (int e = 0; e < en; e++)
			{
				int eo = (int)ep + 0xC * e;
				uint root = U(d, Data + eo), pairs = U(d, Data + eo + 4);
				int npairs = I(d, Data + eo + 8);
				var nodes = new List<(uint J, uint Parent)>();
				Walk(d, root, 0, nodes);
				var parent = new Dictionary<uint, uint>();
				foreach (var (j, p) in nodes) parent[j] = p;
				for (int k = 0; k < npairs; k++)
				{
					int at = Data + (int)pairs + 4 * k;
					short idx = (short)((d[at] << 8) | d[at + 1]);
					short slot = (short)((d[at + 2] << 8) | d[at + 3]);
					if (idx < 0 || idx >= nodes.Count) { why = $"map_head pair {k} of entry {e}: joint #{idx} out of range"; return null; }
					var chain = new List<uint>();
					for (uint x = nodes[idx].J; x != 0; x = parent.TryGetValue(x, out uint px) ? px : 0)
						chain.Add(x);
					chain.Reverse();   // root first
					double[,] m = Identity();
					bool allPure = true;
					float tx = 0, ty = 0, tz = 0;
					foreach (uint x in chain)
					{
						double[,] mx = Srt(d, Data + (int)x, out bool pure);
						allPure &= pure;
						m = Mul(m, mx);
						tx = tx + F(d, Data + (int)x + 0x2C);   // float32 sums, as grpoints.py's f32(tsum + t)
						ty = ty + F(d, Data + (int)x + 0x30);
						tz = tz + F(d, Data + (int)x + 0x34);
					}
					var pt = new MeleeModesNative.MtbStagePoint { Id = slot };
					if (allPure) { pt.X = tx; pt.Y = ty; pt.Z = tz; }
					else { pt.X = (float)m[0, 3]; pt.Y = (float)m[1, 3]; pt.Z = (float)m[2, 3]; }
					slots[slot] = pt;
				}
			}
			if (slots.Count == 0) { why = "map_head registers no point"; return null; }
			var outp = new MeleeModesNative.MtbStagePoint[slots.Count];
			slots.Values.CopyTo(outp, 0);
			return outp;
		}

		/// <summary>
		/// The points of FD with FD's (0, 0) on the ANCHOR: the stage's centre (attempt 2), so the blast zones, the camera bounds and
		/// the respawn points are the same distance to the left and to the right of it. The engine's collision has its own origin
		/// (<paramref name="meshOriginPxX"/>, <paramref name="meshOriginPxY"/>, world pixels): every point moves by the difference,
		/// the y axis flipped (the contract's host_to_guest, 3.5 pixels per unit). Pure.
		/// </summary>
		public static MeleeModesNative.MtbStagePoint[] MoveToAnchor(MeleeModesNative.MtbStagePoint[] pts, float anchorPxX, float anchorPxY,
			float meshOriginPxX, float meshOriginPxY)
		{
			float dx = (anchorPxX - meshOriginPxX) / MeleeUnits.ToPixels;
			float dy = (meshOriginPxY - anchorPxY) / MeleeUnits.ToPixels;
			var moved = new MeleeModesNative.MtbStagePoint[pts.Length];
			for (int i = 0; i < pts.Length; i++)
				moved[i] = new MeleeModesNative.MtbStagePoint { Id = pts[i].Id, X = pts[i].X + dx, Y = pts[i].Y + dy, Z = pts[i].Z };
			return moved;
		}

		/// <summary>
		/// big-battlefield: the file's table with the given points replaced (x, y; the file's z kept) and the ones it lacks added (z 0),
		/// sorted by id as <see cref="Parse"/> sorts them; every other point (the camera centre 0x94, the item points) as read. Pure: the
		/// input is not changed. An empty <paramref name="with"/> returns the table itself.
		/// </summary>
		public static MeleeModesNative.MtbStagePoint[] Override(MeleeModesNative.MtbStagePoint[] pts, IReadOnlyList<(int Id, float X, float Y)> with)
		{
			if (pts == null || with == null || with.Count == 0)
				return pts;
			var slots = new SortedDictionary<int, MeleeModesNative.MtbStagePoint>();
			foreach (var q in pts)
				slots[q.Id] = q;
			foreach (var (id, x, y) in with)
				slots[id] = new MeleeModesNative.MtbStagePoint { Id = id, X = x, Y = y, Z = slots.TryGetValue(id, out var old) ? old.Z : 0f };
			var outp = new MeleeModesNative.MtbStagePoint[slots.Count];
			slots.Values.CopyTo(outp, 0);
			return outp;
		}

		/// <summary>The point of slot id, if present.</summary>
		public static bool TryGet(MeleeModesNative.MtbStagePoint[] pts, int id, out MeleeModesNative.MtbStagePoint p)
		{
			foreach (var q in pts)
				if (q.Id == id) { p = q; return true; }
			p = default;
			return false;
		}

		private static void Walk(byte[] d, uint j, uint parent, List<(uint, uint)> outList)
		{
			const int Data = 0x20;
			int guard = 0;
			while (j != 0 && guard++ < 4096)
			{
				outList.Add((j, parent));
				uint c = U(d, Data + (int)j + 8);
				if (c != 0) Walk(d, c, j, outList);
				j = U(d, Data + (int)j + 0xC);
			}
		}

		private static double[,] Identity() => new double[,] { { 1, 0, 0, 0 }, { 0, 1, 0, 0 }, { 0, 0, 1, 0 } };

		private static double[,] Srt(byte[] d, int j, out bool pure)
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
			double[] t = { tx, ty, tz };
			var m = new double[3, 4];
			for (int row = 0; row < 3; row++)
			{
				m[row, 0] = r[row, 0] * sx; m[row, 1] = r[row, 1] * sy; m[row, 2] = r[row, 2] * sz; m[row, 3] = t[row];
			}
			pure = rx == 0 && ry == 0 && rz == 0 && sx == 1 && sy == 1 && sz == 1;
			return m;
		}

		private static double[,] Mul(double[,] a, double[,] b)
		{
			var o = new double[3, 4];
			for (int r = 0; r < 3; r++)
			for (int c = 0; c < 4; c++)
				o[r, c] = a[r, 0] * b[0, c] + a[r, 1] * b[1, c] + a[r, 2] * b[2, c] + (c == 3 ? a[r, 3] : 0.0);
			return o;
		}

		private static uint U(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
		private static int I(byte[] d, int o) => (int)U(d, o);
		private static float F(byte[] d, int o) => BitConverter.Int32BitsToSingle((int)U(d, o));

		private static string CString(byte[] d, int o)
		{
			int e = o;
			while (e < d.Length && d[e] != 0) e++;
			return Encoding.ASCII.GetString(d, o, e - o);
		}
	}
}
