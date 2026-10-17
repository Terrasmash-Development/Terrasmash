// SPDX-License-Identifier: GPL-3.0-or-later
// Gx -- agent:melee-hud, 2026-10-10. GameCube texture decoding (block-tiled GX formats) for tools/hud_convert.
// Written here instead of using HSDRaw's GXImageConverter because that one returns an all-zero picture for an I4 texture
// smaller than one 8x8 block (the countdown's 16x4 band in IfAll's "tdsce"). GX stores textures in whole blocks: a
// 16x4 I4 texture is two 8x8 blocks of which only the top 4 rows are shown.
// Expansions follow the GX texture unit: 4 -> 8 bits n * 17, 5 -> 8 (v << 3) | (v >> 2), 6 -> 8 (v << 2) | (v >> 4),
// 3-bit alpha (a << 5) | (a << 2) | (a >> 1). Intensity formats give R = G = B = A = I (I4, I8) or I with its own alpha.
using System;
using HSDRaw.GX;

namespace HudConvert
{
	static class Gx
	{
		static int B4(int n) => n * 17;
		static int B5(int v) => (v << 3) | (v >> 2);
		static int B6(int v) => (v << 2) | (v >> 4);
		static int B3(int a) => (a << 5) | (a << 2) | (a >> 1);

		/// <summary>One palette entry (big-endian u16) -> straight RGBA.</summary>
		static (int R, int G, int B, int A) Pal(GXTlutFmt fmt, int e)
		{
			switch (fmt)
			{
				case GXTlutFmt.IA8:
					return (e & 0xFF, e & 0xFF, e & 0xFF, e >> 8);
				case GXTlutFmt.RGB565:
					return (B5(e >> 11), B6((e >> 5) & 0x3F), B5(e & 0x1F), 255);
				default: // RGB5A3
					if ((e & 0x8000) != 0)
						return (B5((e >> 10) & 0x1F), B5((e >> 5) & 0x1F), B5(e & 0x1F), 255);
					return (B4((e >> 8) & 0xF), B4((e >> 4) & 0xF), B4(e & 0xF), B3((e >> 12) & 0x7));
			}
		}

		static int U16(byte[] d, int o) => o + 1 < d.Length ? (d[o] << 8) | d[o + 1] : 0;

		/// <summary>Decodes a GX texture to straight RGBA8 (row-major, top row first). Null for an unknown format.</summary>
		public static byte[] Decode(GXTexFmt fmt, int w, int h, byte[] data, GXTlutFmt palFmt = GXTlutFmt.RGB5A3, byte[] pal = null)
		{
			var o = new byte[w * h * 4];
			void Put(int x, int y, int r, int g, int b, int a)
			{
				if (x >= w || y >= h)
					return;
				int i = (y * w + x) * 4;
				o[i] = (byte)r; o[i + 1] = (byte)g; o[i + 2] = (byte)b; o[i + 3] = (byte)a;
			}
			int bw, bh;
			switch (fmt)
			{
				case GXTexFmt.I4: case GXTexFmt.CI4: bw = 8; bh = 8; break;
				case GXTexFmt.I8: case GXTexFmt.IA4: case GXTexFmt.CI8: bw = 8; bh = 4; break;
				case GXTexFmt.IA8: case GXTexFmt.RGB565: case GXTexFmt.RGB5A3: case GXTexFmt.RGBA8: bw = 4; bh = 4; break;
				default: return null;
			}
			int bx = (w + bw - 1) / bw, by = (h + bh - 1) / bh;
			int p = 0;
			for (int yb = 0; yb < by; yb++)
				for (int xb = 0; xb < bx; xb++)
				{
					int x0 = xb * bw, y0 = yb * bh;
					switch (fmt)
					{
						case GXTexFmt.I4:
						case GXTexFmt.CI4:
							for (int y = 0; y < 8; y++)
								for (int x = 0; x < 8; x += 2, p++)
								{
									int v = p < data.Length ? data[p] : 0;
									for (int k = 0; k < 2; k++)
									{
										int n = k == 0 ? v >> 4 : v & 0xF;
										if (fmt == GXTexFmt.I4)
											Put(x0 + x + k, y0 + y, B4(n), B4(n), B4(n), B4(n));
										else
										{
											var c = Pal(palFmt, U16(pal ?? Array.Empty<byte>(), n * 2));
											Put(x0 + x + k, y0 + y, c.R, c.G, c.B, c.A);
										}
									}
								}
							break;
						case GXTexFmt.I8:
						case GXTexFmt.IA4:
						case GXTexFmt.CI8:
							for (int y = 0; y < 4; y++)
								for (int x = 0; x < 8; x++, p++)
								{
									int v = p < data.Length ? data[p] : 0;
									if (fmt == GXTexFmt.I8)
										Put(x0 + x, y0 + y, v, v, v, v);
									else if (fmt == GXTexFmt.IA4)
									{
										int i = B4(v & 0xF), a = B4(v >> 4);
										Put(x0 + x, y0 + y, i, i, i, a);
									}
									else
									{
										var c = Pal(palFmt, U16(pal ?? Array.Empty<byte>(), v * 2));
										Put(x0 + x, y0 + y, c.R, c.G, c.B, c.A);
									}
								}
							break;
						case GXTexFmt.IA8:
							for (int y = 0; y < 4; y++)
								for (int x = 0; x < 4; x++, p += 2)
								{
									int a = p < data.Length ? data[p] : 0, i = p + 1 < data.Length ? data[p + 1] : 0;
									Put(x0 + x, y0 + y, i, i, i, a);
								}
							break;
						case GXTexFmt.RGB565:
						case GXTexFmt.RGB5A3:
							for (int y = 0; y < 4; y++)
								for (int x = 0; x < 4; x++, p += 2)
								{
									int e = U16(data, p);
									var c = fmt == GXTexFmt.RGB565 ? Pal(GXTlutFmt.RGB565, e) : Pal(GXTlutFmt.RGB5A3, e);
									Put(x0 + x, y0 + y, c.R, c.G, c.B, c.A);
								}
							break;
						case GXTexFmt.RGBA8:
							for (int k = 0; k < 16; k++)
							{
								int a = p + k * 2 < data.Length ? data[p + k * 2] : 0, r = p + k * 2 + 1 < data.Length ? data[p + k * 2 + 1] : 0;
								int g = p + 32 + k * 2 < data.Length ? data[p + 32 + k * 2] : 0, b = p + 33 + k * 2 < data.Length ? data[p + 33 + k * 2] : 0;
								Put(x0 + (k & 3), y0 + (k >> 2), r, g, b, a);
							}
							p += 64;
							break;
					}
				}
			return o;
		}
	}
}
