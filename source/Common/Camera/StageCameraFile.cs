// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// The camera block of a stage file's public symbol grGroundParam, read from the USER'S OWN GrNLa.dat (Final Destination)
	/// and laid out as MtbStageCamera, field by field as Ground_801C0800 hands it to the StageInfo.cam_info setters. A port of
	/// scratchpad engine_resid2/tools.py "grparam" (agent:engine-residuals-2), whose words the 29-recording bench passes to
	/// mtb_set_stage_camera. Nothing is shipped: the numbers come from the user's file at run time.
	/// THIS FILE IS TERRARIA-FREE (a synthetic host compiles it).
	/// </summary>
	public static class StageCameraFile
	{
		public const string FinalDestinationFile = "GrNLa.dat";

		public static bool TryRead(string path, out MeleeCameraNative.MtbStageCamera cam, out string why)
		{
			cam = default;
			try
			{
				return TryParse(File.ReadAllBytes(path), out cam, out why);
			}
			catch (Exception e)
			{
				why = $"{Path.GetFileName(path)}: {e.GetType().Name}: {e.Message}";
				return false;
			}
		}

		public static bool TryParse(byte[] d, out MeleeCameraNative.MtbStageCamera cam, out string why)
		{
			cam = default;
			why = null;
			if (d == null || d.Length < 0x20) { why = "file too short"; return false; }
			uint dsize = U(d, 4), nrel = U(d, 8), npub = U(d, 12), next = U(d, 16);
			long pub = 0x20 + (long)dsize + 4L * nrel;
			long strs = pub + 8L * (npub + (long)next);
			if (pub < 0x20 || strs > d.Length) { why = "bad archive header"; return false; }
			long gp = -1;
			for (long k = 0; k < npub; k++)
			{
				uint off = U(d, (int)(pub + 8 * k)), so = U(d, (int)(pub + 8 * k + 4));
				if (strs + so < d.Length && CString(d, (int)(strs + so)) == "grGroundParam")
					gp = 0x20 + (long)off;
			}
			if (gp < 0) { why = "no grGroundParam symbol"; return false; }
			if (gp + 0x68 > d.Length) { why = "grGroundParam past the end of the file"; return false; }
			int g = (int)gp;
			cam = new MeleeCameraNative.MtbStageCamera
			{
				Size = MeleeCameraNative.StageCameraSize,
				FixedCam = I(d, g + 0x4C),
				VerticalTilt = S16(d, g + 0x8),
				PanDegrees = I(d, g + 0x14),
				X20 = F(d, g + 0x1C),
				X24 = F(d, g + 0x18),
				MaxDepth = I(d, g + 0x10),
				ZoomRate = I(d, g + 0xC),
				TrackSmooth = F(d, g + 0x28),
				X3C = S16(d, g + 0x2E),
				PausecamZposMin = I(d, g + 0x30),
				PausecamZposInit = I(d, g + 0x34),
				PausecamZposMax = I(d, g + 0x38),
				AngleUp = F(d, g + 0x3C),
				AngleDown = F(d, g + 0x40),
				AngleLeft = F(d, g + 0x44),
				AngleRight = F(d, g + 0x48),
				FixedPosX = F(d, g + 0x50),
				FixedPosY = F(d, g + 0x54),
				FixedPosZ = F(d, g + 0x58),
				FixedFov = F(d, g + 0x5C),
				FixedVertAngle = F(d, g + 0x60),
				FixedHorzAngle = F(d, g + 0x64),
				TrackRatio = F(d, g + 0x20),
				FixedZoom = F(d, g + 0x24),
			};
			return true;
		}

		public static string Describe(in MeleeCameraNative.MtbStageCamera c)
			=> $"tilt {c.VerticalTilt}, pan {c.PanDegrees}, zoom {c.ZoomRate}, depth {c.MaxDepth}, track ratio {c.TrackRatio}, " +
			   $"fixed zoom {c.FixedZoom}, smooth {c.TrackSmooth}, fixed {c.FixedCam}";

		/// <summary>
		/// docs/RENDER_BUGS.md "Encuadre y lupa": the stage's nine off-screen magnifier colours, grGroundParam 0xB8..0xD8 (RGBA
		/// each, the order of the Ground_801C0604... getters that ifMagnify_803F9828 lists): 36 bytes, or null + why.
		/// </summary>
		public static byte[] TryReadMagnifierColors(string path, out string why)
		{
			try
			{
				byte[] d = File.ReadAllBytes(path);
				if (d.Length < 0x20) { why = "file too short"; return null; }
				uint dsize = U(d, 4), nrel = U(d, 8), npub = U(d, 12), next = U(d, 16);
				long pub = 0x20 + (long)dsize + 4L * nrel;
				long strs = pub + 8L * (npub + (long)next);
				if (pub < 0x20 || strs > d.Length) { why = "bad archive header"; return null; }
				for (long k = 0; k < npub; k++)
				{
					uint off = U(d, (int)(pub + 8 * k)), so = U(d, (int)(pub + 8 * k + 4));
					if (strs + so >= d.Length || CString(d, (int)(strs + so)) != "grGroundParam")
						continue;
					long at = 0x20 + (long)off + 0xB8;
					if (at + 36 > d.Length) { why = "grGroundParam past the end of the file"; return null; }
					var rgba = new byte[36];
					Array.Copy(d, at, rgba, 0, 36);
					why = null;
					return rgba;
				}
				why = "no grGroundParam symbol";
				return null;
			}
			catch (Exception e)
			{
				why = $"{Path.GetFileName(path)}: {e.GetType().Name}: {e.Message}";
				return null;
			}
		}

		private static uint U(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
		private static int I(byte[] d, int o) => (int)U(d, o);
		private static int S16(byte[] d, int o) => (short)(d[o] << 8 | d[o + 1]);
		private static float F(byte[] d, int o) => BitConverter.Int32BitsToSingle((int)U(d, o));

		private static string CString(byte[] d, int o)
		{
			int e = o;
			while (e < d.Length && d[e] != 0) e++;
			return Encoding.ASCII.GetString(d, o, e - o);
		}
	}
}
