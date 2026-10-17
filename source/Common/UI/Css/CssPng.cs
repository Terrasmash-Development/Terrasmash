// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// A strict, fully managed PNG reader for the screen's converted pictures (verification N-1 of attempt 2: FNA's native
	/// decoder, Texture2D.TextureDataFromStreamEXT, can take the whole process down with an AccessViolationException on a
	/// damaged file once a good one was decoded, and no catch stops that). Nothing here calls native code: a file is
	/// checked end to end and decoded in C#, and anything that is not a well-formed picture is refused with a reason, so
	/// the screen draws its stand-in.
	///
	/// Checked: the 8-byte signature; every chunk's length (inside the file) and CRC-32; IHDR first, 13 bytes, a
	/// reasonable size (each side 1..<see cref="MaxSide"/>, at most <see cref="MaxPixels"/> pixels), bit depth 8, a known
	/// colour type, compression 0, filter 0, no interlace; PLTE where a palette needs it; at least one IDAT and an IEND;
	/// no unknown critical chunk; the zlib stream (header and data) inflating to EXACTLY the bytes the rows need; every
	/// row's filter type 0..4; palette indices inside the palette. Supported: 8-bit grey, grey+alpha, RGB, RGBA and
	/// palette (with tRNS) - tools/css_convert writes 8-bit RGBA. Output: straight (not premultiplied) RGBA, the same bytes
	/// a PNG decoder gives. Terraria-free and FNA-free (the tests run it as-is). Thread-safe (no shared state but the CRC
	/// table).
	/// </summary>
	public static class CssPng
	{
		public const int MaxSide = 8192;
		public const long MaxPixels = 4096L * 4096L;
		public const long MaxFileBytes = 64L * 1024 * 1024;

		private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
		private static readonly uint[] CrcTable = MakeCrcTable();

		private static uint[] MakeCrcTable()
		{
			var t = new uint[256];
			for (uint n = 0; n < 256; n++)
			{
				uint c = n;
				for (int k = 0; k < 8; k++)
					c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
				t[n] = c;
			}
			return t;
		}

		/// <summary>CRC-32 (ISO 3309, the PNG one) of <paramref name="count"/> bytes.</summary>
		public static uint Crc(byte[] data, int offset, int count)
		{
			uint c = 0xFFFFFFFFu;
			for (int i = 0; i < count; i++)
				c = CrcTable[(c ^ data[offset + i]) & 0xFF] ^ (c >> 8);
			return c ^ 0xFFFFFFFFu;
		}

		private static uint U32(byte[] d, int o) => (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);

		/// <summary>Reads a file (size-capped first) and decodes it. Never throws.</summary>
		public static bool TryDecodeFile(string path, out int width, out int height, out byte[] rgba, out string why)
		{
			width = height = 0;
			rgba = null;
			try
			{
				var info = new FileInfo(path);
				if (!info.Exists)
				{
					why = "missing";
					return false;
				}
				if (info.Length > MaxFileBytes)
				{
					why = $"file too large ({info.Length} bytes)";
					return false;
				}
				return TryDecode(File.ReadAllBytes(path), out width, out height, out rgba, out why);
			}
			catch (Exception e)
			{
				why = $"{e.GetType().Name}: {e.Message}";
				return false;
			}
		}

		/// <summary>Checks and decodes a whole PNG file in memory. Never throws; false with a reason when refused.</summary>
		public static bool TryDecode(byte[] file, out int width, out int height, out byte[] rgba, out string why)
		{
			width = height = 0;
			rgba = null;
			try
			{
				return Decode(file, out width, out height, out rgba, out why);
			}
			catch (Exception e)
			{
				// Decode checks everything itself; this is only the last net.
				width = height = 0;
				rgba = null;
				why = $"{e.GetType().Name}: {e.Message}";
				return false;
			}
		}

		private static bool Decode(byte[] f, out int width, out int height, out byte[] rgba, out string why)
		{
			width = height = 0;
			rgba = null;
			if (f == null || f.Length < Signature.Length + 12 + 13 + 12)
			{
				why = "too short to be a PNG";
				return false;
			}
			if (f.LongLength > MaxFileBytes)
			{
				why = "file too large";
				return false;
			}
			for (int i = 0; i < Signature.Length; i++)
				if (f[i] != Signature[i])
				{
					why = "no PNG signature";
					return false;
				}

			int w = 0, h = 0, colorType = -1;
			bool haveHeader = false, haveEnd = false;
			byte[] palette = null;
			byte[] trns = null;
			var idat = new List<(int Offset, int Length)>();
			long idatTotal = 0;
			bool idatClosed = false;
			int pos = Signature.Length;
			while (pos < f.Length)
			{
				if ((long)pos + 12 > f.Length)
				{
					why = $"truncated chunk header at {pos}";
					return false;
				}
				uint len32 = U32(f, pos);
				if (len32 > int.MaxValue)
				{
					why = $"chunk length {len32} at {pos}";
					return false;
				}
				int len = (int)len32;
				if ((long)pos + 12 + len > f.Length)
				{
					why = $"truncated chunk at {pos} (length {len}, file {f.Length})";
					return false;
				}
				for (int i = 0; i < 4; i++)
				{
					byte b = f[pos + 4 + i];
					if (!(b >= 'A' && b <= 'Z' || b >= 'a' && b <= 'z'))
					{
						why = $"bad chunk type at {pos}";
						return false;
					}
				}
				string type = new string(new[] { (char)f[pos + 4], (char)f[pos + 5], (char)f[pos + 6], (char)f[pos + 7] });
				uint crc = U32(f, pos + 8 + len);
				if (Crc(f, pos + 4, len + 4) != crc)
				{
					why = $"CRC mismatch in {type} at {pos}";
					return false;
				}
				int data = pos + 8;
				if (!haveHeader && type != "IHDR")
				{
					why = "the first chunk is not IHDR";
					return false;
				}
				if (type != "IDAT" && idat.Count > 0)
					idatClosed = true;
				switch (type)
				{
					case "IHDR":
						if (haveHeader || len != 13)
						{
							why = "bad IHDR";
							return false;
						}
						haveHeader = true;
						uint uw = U32(f, data), uh = U32(f, data + 4);
						int depth = f[data + 8];
						colorType = f[data + 9];
						if (uw < 1 || uh < 1 || uw > MaxSide || uh > MaxSide || (long)uw * uh > MaxPixels)
						{
							why = $"unreasonable size {uw}x{uh}";
							return false;
						}
						w = (int)uw;
						h = (int)uh;
						if (depth != 8)
						{
							why = $"bit depth {depth} (only 8 is read)";
							return false;
						}
						if (colorType != 0 && colorType != 2 && colorType != 3 && colorType != 4 && colorType != 6)
						{
							why = $"colour type {colorType}";
							return false;
						}
						if (f[data + 10] != 0 || f[data + 11] != 0)
						{
							why = "unknown compression or filter method";
							return false;
						}
						if (f[data + 12] != 0)
						{
							why = f[data + 12] == 1 ? "interlaced (not read)" : "unknown interlace method";
							return false;
						}
						break;
					case "PLTE":
						if (palette != null || idat.Count > 0 || len == 0 || len % 3 != 0 || len > 256 * 3)
						{
							why = "bad PLTE";
							return false;
						}
						palette = new byte[len];
						Array.Copy(f, data, palette, 0, len);
						break;
					case "tRNS":
						if (trns != null || idat.Count > 0 || len > 256)
						{
							why = "bad tRNS";
							return false;
						}
						trns = new byte[len];
						Array.Copy(f, data, trns, 0, len);
						break;
					case "IDAT":
						if (idatClosed)
						{
							why = "IDAT chunks are not consecutive";
							return false;
						}
						idat.Add((data, len));
						idatTotal += len;
						break;
					case "IEND":
						if (len != 0)
						{
							why = "bad IEND";
							return false;
						}
						haveEnd = true;
						break;
					default:
						if ((type[0] & 0x20) == 0)
						{
							why = $"unknown critical chunk {type}";
							return false;
						}
						break;                                   // ancillary: ignored
				}
				pos += 12 + len;
				if (haveEnd)
					break;                                       // anything after IEND is ignored
			}
			if (!haveHeader || !haveEnd)
			{
				why = haveHeader ? "no IEND (truncated)" : "no IHDR";
				return false;
			}
			if (idat.Count == 0 || idatTotal < 2)
			{
				why = "no image data";
				return false;
			}
			if (colorType == 3 && palette == null)
			{
				why = "palette image without PLTE";
				return false;
			}
			if (trns != null && (colorType == 4 || colorType == 6 || colorType == 0 && trns.Length != 2 || colorType == 2 && trns.Length != 6
			                     || colorType == 3 && trns.Length > palette.Length / 3))
			{
				why = "bad tRNS for this colour type";
				return false;
			}

			int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
			long stride = (long)w * channels;
			long expected = (1 + stride) * h;
			if (expected > int.MaxValue)
			{
				why = "image too large";
				return false;
			}
			var raw = new byte[expected];
			var zdata = new byte[idatTotal];
			int zo = 0;
			foreach (var (o, l) in idat)
			{
				Array.Copy(f, o, zdata, zo, l);
				zo += l;
			}
			// zlib header: CM 8, a window <= 32K, FCHECK, no preset dictionary.
			int cmf = zdata[0], flg = zdata[1];
			if ((cmf & 0x0F) != 8 || (cmf >> 4) > 7 || ((cmf << 8) | flg) % 31 != 0 || (flg & 0x20) != 0)
			{
				why = "bad zlib header";
				return false;
			}
			try
			{
				using var ms = new MemoryStream(zdata, writable: false);
				using var z = new ZLibStream(ms, CompressionMode.Decompress);
				int got = 0;
				while (got < raw.Length)
				{
					int n = z.Read(raw, got, raw.Length - got);
					if (n <= 0)
						break;
					got += n;
				}
				if (got != raw.Length)
				{
					why = $"image data ends early ({got} of {raw.Length} bytes)";
					return false;
				}
				if (z.Read(new byte[1], 0, 1) != 0)
				{
					why = "more image data than the rows need";
					return false;
				}
			}
			catch (InvalidDataException e)
			{
				why = "damaged image data: " + e.Message;
				return false;
			}

			// Undo the row filters in place (bytes per pixel = channels at depth 8).
			int bpp = channels;
			int s = (int)stride;
			for (int y = 0; y < h; y++)
			{
				int row = y * (s + 1);
				int ft = raw[row];
				int cur = row + 1, prev = row - s;          // prev row's first data byte (row 0 has none)
				switch (ft)
				{
					case 0:
						break;
					case 1:
						for (int i = bpp; i < s; i++)
							raw[cur + i] = (byte)(raw[cur + i] + raw[cur + i - bpp]);
						break;
					case 2:
						if (y > 0)
							for (int i = 0; i < s; i++)
								raw[cur + i] = (byte)(raw[cur + i] + raw[prev + i]);
						break;
					case 3:
						for (int i = 0; i < s; i++)
						{
							int a = i >= bpp ? raw[cur + i - bpp] : 0;
							int b = y > 0 ? raw[prev + i] : 0;
							raw[cur + i] = (byte)(raw[cur + i] + ((a + b) >> 1));
						}
						break;
					case 4:
						for (int i = 0; i < s; i++)
						{
							int a = i >= bpp ? raw[cur + i - bpp] : 0;
							int b = y > 0 ? raw[prev + i] : 0;
							int c = i >= bpp && y > 0 ? raw[prev + i - bpp] : 0;
							int p = a + b - c;
							int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
							int pred = pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
							raw[cur + i] = (byte)(raw[cur + i] + pred);
						}
						break;
					default:
						why = $"row {y} has filter type {ft}";
						return false;
				}
			}

			var px = new byte[(long)w * h * 4];
			int paletteCount = palette == null ? 0 : palette.Length / 3;
			for (int y = 0; y < h; y++)
			{
				int src = y * (s + 1) + 1;
				int dst = y * w * 4;
				for (int x = 0; x < w; x++, dst += 4)
				{
					byte r, g, b, a = 255;
					switch (colorType)
					{
						case 6:
							r = raw[src++]; g = raw[src++]; b = raw[src++]; a = raw[src++];
							break;
						case 2:
							r = raw[src++]; g = raw[src++]; b = raw[src++];
							if (trns != null && trns[1] == r && trns[3] == g && trns[5] == b && trns[0] == 0 && trns[2] == 0 && trns[4] == 0)
								a = 0;
							break;
						case 0:
							r = g = b = raw[src++];
							if (trns != null && trns[0] == 0 && trns[1] == r)
								a = 0;
							break;
						case 4:
							r = g = b = raw[src++];
							a = raw[src++];
							break;
						default:
							int idx = raw[src++];
							if (idx >= paletteCount)
							{
								why = $"palette index {idx} outside the palette ({paletteCount})";
								return false;
							}
							r = palette[idx * 3];
							g = palette[idx * 3 + 1];
							b = palette[idx * 3 + 2];
							if (trns != null && idx < trns.Length)
								a = trns[idx];
							break;
					}
					px[dst] = r;
					px[dst + 1] = g;
					px[dst + 2] = b;
					px[dst + 3] = a;
				}
			}
			width = w;
			height = h;
			rgba = px;
			why = null;
			return true;
		}
	}
}
