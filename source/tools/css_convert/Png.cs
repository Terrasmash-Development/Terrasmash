// SPDX-License-Identifier: GPL-3.0-or-later
// Png -- agent:w1-css. A minimal PNG writer (8-bit RGBA, filter 0, zlib from System.IO.Compression).
using System;
using System.IO;
using System.IO.Compression;

namespace CssConvert
{
	static class Png
	{
		static readonly uint[] CrcTable = MakeCrc();

		static uint[] MakeCrc()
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

		static uint Crc(byte[] type, byte[] data)
		{
			uint c = 0xFFFFFFFFu;
			foreach (byte b in type) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
			foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
			return c ^ 0xFFFFFFFFu;
		}

		static void Chunk(Stream s, string type, byte[] data)
		{
			byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
			WriteBE(s, (uint)data.Length);
			s.Write(t);
			s.Write(data);
			WriteBE(s, Crc(t, data));
		}

		static void WriteBE(Stream s, uint v)
		{
			s.WriteByte((byte)(v >> 24));
			s.WriteByte((byte)(v >> 16));
			s.WriteByte((byte)(v >> 8));
			s.WriteByte((byte)v);
		}

		public static void Write(string path, int w, int h, byte[] rgba)
		{
			using var fs = File.Create(path);
			fs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
			var ihdr = new byte[13];
			ihdr[0] = (byte)(w >> 24); ihdr[1] = (byte)(w >> 16); ihdr[2] = (byte)(w >> 8); ihdr[3] = (byte)w;
			ihdr[4] = (byte)(h >> 24); ihdr[5] = (byte)(h >> 16); ihdr[6] = (byte)(h >> 8); ihdr[7] = (byte)h;
			ihdr[8] = 8;   // bit depth
			ihdr[9] = 6;   // RGBA
			Chunk(fs, "IHDR", ihdr);
			using var raw = new MemoryStream();
			using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
			{
				var row = new byte[w * 4 + 1];
				for (int y = 0; y < h; y++)
				{
					row[0] = 0;
					Buffer.BlockCopy(rgba, y * w * 4, row, 1, w * 4);
					z.Write(row);
				}
			}
			Chunk(fs, "IDAT", raw.ToArray());
			Chunk(fs, "IEND", Array.Empty<byte>());
		}
	}
}
