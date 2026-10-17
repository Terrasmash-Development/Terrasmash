// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// A fighter's camera box (ftData +0x3C, the six floats ftCamera_80076064 scales by the model scale into CmSubject
	/// target_ext), read at run time from the USER'S OWN Pl??.dat (public symbol ftData*). The off-screen magnifier sizes its
	/// picture with the last one, target_ext.v.z (ftLib_80086B80, docs/RENDER_BUGS.md "Encuadre y lupa"). The model scale is
	/// 1 in a normal match (Player_GetModelScale: gm sets 1.0), so v.z is the file's value. Nothing of the file is shipped.
	/// THIS FILE IS TERRARIA-FREE.
	/// </summary>
	public static class FighterCameraBox
	{
		private static readonly Dictionary<string, (float[] Box, string Why)> Cache = new();

		/// <summary>The six floats of Pl{code}.dat's camera box (null + why if not readable); cached per path.</summary>
		public static float[] TryRead(string filesDir, string code, out string why)
		{
			string path = Path.Combine(filesDir ?? "", $"Pl{code}.dat");
			lock (Cache)
			{
				if (Cache.TryGetValue(path, out var hit))
				{
					why = hit.Why;
					return hit.Box;
				}
			}
			float[] box = null;
			why = null;
			try
			{
				if (File.Exists(path))
					box = TryParse(File.ReadAllBytes(path), out why);
				else
					why = $"no {Path.GetFileName(path)} in {filesDir}";
			}
			catch (Exception e)
			{
				why = $"{Path.GetFileName(path)}: {e.GetType().Name}: {e.Message}";
			}
			lock (Cache)
				Cache[path] = (box, why);
			return box;
		}

		/// <summary>target_ext.v.z (the sixth float), or NaN.</summary>
		public static float ForwardExtent(string filesDir, string code, out string why)
		{
			float[] b = TryRead(filesDir, code, out why);
			return b != null ? b[5] : float.NaN;
		}

		public static float[] TryParse(byte[] d, out string why)
		{
			why = null;
			if (d == null || d.Length < 0x20) { why = "file too short"; return null; }
			uint dsize = U(d, 4), nrel = U(d, 8), npub = U(d, 12), next = U(d, 16);
			long pub = 0x20 + (long)dsize + 4L * nrel;
			long strs = pub + 8L * (npub + (long)next);
			if (strs > d.Length) { why = "bad archive header"; return null; }
			long ft = -1;
			for (long k = 0; k < npub; k++)
			{
				uint off = U(d, (int)(pub + 8 * k)), so = U(d, (int)(pub + 8 * k + 4));
				if (strs + so < d.Length && CString(d, (int)(strs + so)).StartsWith("ftData", StringComparison.Ordinal))
				{
					ft = off;
					break;
				}
			}
			if (ft < 0) { why = "no ftData symbol"; return null; }
			if (0x20 + ft + 0x40 > d.Length) { why = "ftData past the end of the file"; return null; }
			uint p = U(d, (int)(0x20 + ft + 0x3C));
			if (p == 0 || 0x20L + p + 24 > d.Length) { why = "no camera box pointer"; return null; }
			var box = new float[6];
			for (int i = 0; i < 6; i++)
				box[i] = BitConverter.Int32BitsToSingle((int)U(d, (int)(0x20 + p + 4 * i)));
			if (!float.IsFinite(box[5]) || box[5] <= 0f || box[5] > 1000f) { why = $"camera box forward extent {box[5]}"; return null; }
			return box;
		}

		private static uint U(byte[] d, int o) => o < 0 || o + 4 > d.Length ? 0u : (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);

		private static string CString(byte[] d, int o)
		{
			int e = o;
			while (e < d.Length && d[e] != 0) e++;
			return Encoding.ASCII.GetString(d, o, e - o);
		}
	}
}
