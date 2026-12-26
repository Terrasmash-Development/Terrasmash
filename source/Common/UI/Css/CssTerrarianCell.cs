// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// The Terrarian's cell in Melee's own look, composed at load time from the player's converted background ("bg", 1920 x 1080, already
	/// decoded): Marth's frame and name band, the gray plate beside Luigi, and TERRARIAN spelled with letters of the other names, squeezed
	/// as Melee squeezes GANONDORF. The head is a small pixel map of Terraria's classic character. No picture of the disc is shipped; when the
	/// background is not the one these positions were measured on, <see cref="TryCompose"/> says no and the painter keeps its stand-in.
	/// Terraria-free.
	/// </summary>
	public static class CssTerrarianCell
	{
		/// <summary>The picture's key among the converted ones ("screen/" never holds a file of this name).</summary>
		public const string Key = "terrarian/cell";

		/// <summary>The composed picture: one cell, its frame touching all four sides.</summary>
		public const int Width = 128, Height = 131;

		private const int BgWidth = 1920, BgHeight = 1080;

		// Marth's cell (its frame's outside), over the plain dark part of the background.
		private const int FrameX = 1161, FrameY = 431;

		// Inside that cell: the plate, a row whose side frame has no picture beside it, and the band's letter rows.
		private const int PlateLeft = 4, PlateRight = 124, PlateTop = 5, BandTop = 97, CleanSideRow = 49;
		private const int LettersTop = 101, LettersHeight = 19, LettersLeft = 9, LettersWidth = 110;
		private const int BandClearLeft = 11, BandClearRight = 118, BandClearTop = 99, BandClearBottom = 123, BandCleanX = 1196;

		// The plate's gray: a clean column beside Luigi (closer to the middle for the first rows, where the frame's highlight is).
		private const int PlateX = 640, PlateHighX = 646, PlateHighRows = 12, PlateDy = 270;

		// The letters: left, right, top in the background, one of each in Melee's narrow label.
		private static readonly (char C, int X0, int X1, int Y)[] Letters =
		{
			('T', 1241, 1257, 532), ('E', 933, 945, 262), ('R', 1221, 1235, 532), ('A', 1199, 1213, 532), ('I', 697, 701, 262), ('N', 1355, 1369, 397),
		};
		private const string Name = TerrarianPick.Label;
		private const int LetterGap = 4;
		private const float LetterWhite = 205f;

		// The head: one character per Terraria pixel.
		private static readonly string[] Head =
		{
			"....K.KK.K.....",
			".KKKHKHhKhK....",
			"KHHHHHHHhHhK...",
			".KHhhHHHHHHHKK.",
			".KHHHhHHhhHhHhK",
			"KHHhKhhHHHhHhK.",
			"KHKKSKKHKhHHK..",
			".K.KSKWKSKHhhK.",
			"...KSKWSSKhhK..",
			"..KSSSSSsKKK...",
			"...KSSSsKGK....",
			"....KKKKgggK...",
			"....KggggggK...",
		};
		private const int HeadScale = 7, HeadLeft = 11;

		/// <summary>The big picture of P1's panel, found by the painter like any fighter's ("portrait/{cell}"), in the converted pictures' own box.</summary>
		public const string PanelKey = "portrait/25";
		public const int PanelWidth = 342, PanelHeight = 496;

		// The whole character with its pickaxe, the same way.
		private static readonly string[] Body =
		{
			"............K.KK.K.....",
			".........KKKHKHhKhK....",
			"........KHHHHHHHhHhK...",
			"......KKKKHhhHHHHHHHKK.",
			"..K.KKMMmKHHHhHHhhHhHhK",
			".KBKMMmKKHHhKhhHHHhHhK.",
			"..KMMmK.KHKKSKKHKhHHK..",
			".KMMmK...K.KSKWKSKHhhK.",
			".KMmKBK....KSKWSSKhhK..",
			"KMmK.KBK..KSSSSSsKKK...",
			"KmK...KBK..KSSSsKGK....",
			"KmK....KBK..KKKKgggK...",
			".K......KBKKKggggggK...",
			".........KSSsgggGgGK...",
			".........KSSsgGGKKK....",
			".........KsssKKKKGK....",
			"..........KKKKKggGK....",
			"...........KbKbbHHK....",
			"...........KbKbbHK.....",
			"...........KbKbbHK.....",
			"...........KHKbbHHK....",
			"...........KPKPbbHK....",
			"..........KPKPPPHHK....",
			"..........KKKKKKKKK....",
		};
		private const int BodyScale = 11, BodyLeft = 53, BodyTop = 130, ShadowDx = -14, ShadowDy = 9;

		private static (byte R, byte G, byte B) HeadColor(char c) => c switch
		{
			'H' => (142, 53, 23),
			'h' => (83, 34, 17),
			'S' => (247, 120, 67),
			's' => (190, 63, 31),
			'W' => (255, 255, 255),
			'G' => (86, 129, 50),
			'g' => (154, 206, 82),
			'M' => (166, 163, 182),
			'm' => (100, 99, 107),
			'B' => (106, 61, 20),
			'b' => (238, 128, 41),
			'P' => (103, 99, 72),
			_ => (6, 7, 9),
		};

		/// <summary>The cell as straight-alpha RGBA, or false when <paramref name="bg"/> is not the background it was measured on.</summary>
		public static bool TryCompose(byte[] bg, int w, int h, out byte[] rgba)
		{
			rgba = null;
			if (bg == null || w != BgWidth || h != BgHeight || bg.Length < w * h * 4 || !Looks(bg))
				return false;
			var px = new byte[Width * Height * 4];
			for (int y = 0; y < Height; y++)
				for (int x = 0; x < Width; x++)
				{
					bool plate = y >= PlateTop && y < BandTop && x >= PlateLeft && x < PlateRight;
					bool side = y > CleanSideRow && y < BandTop && !plate;
					bool band = x >= BandClearLeft && x < BandClearRight && y >= BandClearTop && y < BandClearBottom;
					int sx = band ? BandCleanX : FrameX + x, sy = side ? FrameY + CleanSideRow : FrameY + y;
					if (plate && !Corner(x, y))
						(sx, sy) = (y < PlateTop + PlateHighRows ? PlateHighX : PlateX, FrameY + y - PlateDy);
					int s = (sy * w + sx) * 4, d = (y * Width + x) * 4;
					px[d] = bg[s];
					px[d + 1] = bg[s + 1];
					px[d + 2] = bg[s + 2];
					px[d + 3] = 255;
				}
			CutCorners(px);
			DrawHead(px);
			DrawName(px, bg);
			rgba = px;
			return true;
		}

		/// <summary>The panel's picture: the character over a flat, faint shadow of itself. Straight-alpha RGBA.</summary>
		public static byte[] ComposePanel()
		{
			char At(int x, int y)
			{
				x -= BodyLeft;
				y -= BodyTop;
				return x >= 0 && y >= 0 && x < Body[0].Length * BodyScale && y < Body.Length * BodyScale ? Body[y / BodyScale][x / BodyScale] : '.';
			}
			var px = new byte[PanelWidth * PanelHeight * 4];
			for (int y = 0; y < PanelHeight; y++)
				for (int x = 0; x < PanelWidth; x++)
				{
					int d = (y * PanelWidth + x) * 4;
					char c = At(x, y);
					if (c != '.')
					{
						(px[d], px[d + 1], px[d + 2]) = HeadColor(c);
						px[d + 3] = 255;
					}
					else if (At(x - ShadowDx, y - ShadowDy) != '.')
						px[d + 3] = 90;
				}
			return px;
		}

		// The frame's cut corners reach inside the plate's box: those pixels stay the frame's.
		private static bool Corner(int x, int y) => y < PlateTop + 6 && Math.Min(x - PlateLeft, PlateRight - 1 - x) + (y - PlateTop) < 6;

		/// <summary>The frame, the band and a letter are where they were measured.</summary>
		private static bool Looks(byte[] bg)
		{
			int G(int x, int y) => bg[(y * BgWidth + x) * 4 + 1];
			return G(FrameX, FrameY + CleanSideRow) > 170 && G(FrameX - 2, FrameY + CleanSideRow) < 40 && G(FrameX + Width / 2, FrameY) > 170
				&& G(BandCleanX, FrameY + 108) < 30 && G(1249, 541) > 150 && G(935, 271) > 150 && G(699, 271) > 150 && G(1357, 406) > 150
				&& Math.Abs(G(PlateX, 210) - 148) < 20;
		}

		// Outside the frame's cut corners there is only the background: it goes transparent, the frame's soft edge keeps its share.
		private static void CutCorners(byte[] px)
		{
			const int size = 9;
			for (int corner = 0; corner < 4; corner++)
				for (int j = 0; j < size; j++)
					for (int i = 0; i < size - j; i++)
					{
						int x = (corner & 1) == 0 ? i : Width - 1 - i, y = (corner & 2) == 0 ? j : Height - 1 - j, d = (y * Width + x) * 4;
						int a = Math.Clamp((px[d] - 1) * 255 / 196, 0, 255);
						if (a >= 250)
							break;   // the frame: the rest of this row is inside
						px[d] = px[d + 1] = px[d + 2] = 197;
						px[d + 3] = (byte)a;
					}
		}

		private static bool HeadAt(int x, int y)
		{
			x -= HeadLeft;
			y -= BandTop - Head.Length * HeadScale;
			return x >= 0 && y >= 0 && x < Head[0].Length * HeadScale && y < Head.Length * HeadScale && Head[y / HeadScale][x / HeadScale] != '.';
		}

		private static void DrawHead(byte[] px)
		{
			const int blur = 4, dx = -5, dy = 3;   // the soft shadow behind Melee's portraits falls to the left
			for (int y = PlateTop; y < BandTop; y++)
				for (int x = PlateLeft; x < PlateRight; x++)
				{
					int d = (y * Width + x) * 4;
					if (HeadAt(x, y))
					{
						char c = Head[(y - (BandTop - Head.Length * HeadScale)) / HeadScale][(x - HeadLeft) / HeadScale];
						(px[d], px[d + 1], px[d + 2]) = HeadColor(c);
						continue;
					}
					int n = 0;
					for (int j = -blur; j <= blur; j++)
						for (int i = -blur; i <= blur; i++)
							if (HeadAt(x - dx + i, y - dy + j))
								n++;
					float k = 1f - 0.55f * n / ((2 * blur + 1) * (2 * blur + 1));
					px[d] = (byte)(px[d] * k);
					px[d + 1] = (byte)(px[d + 1] * k);
					px[d + 2] = (byte)(px[d + 2] * k);
				}
		}

		private static void DrawName(byte[] px, byte[] bg)
		{
			int total = -LetterGap;
			foreach (char c in Name)
				total += Letter(c).X1 - Letter(c).X0 + LetterGap;
			var ink = new float[total * LettersHeight];
			int at = 0;
			foreach (char c in Name)
			{
				var (_, x0, x1, top) = Letter(c);
				for (int y = 0; y < LettersHeight; y++)
				{
					// The band's own green next to the letter: nearly nothing, a little more on the lower rows.
					float under = bg[((top + y) * BgWidth + x0 - 3) * 4 + 1];
					for (int x = x0; x < x1; x++)
						ink[y * total + at + x - x0] = Math.Clamp((bg[((top + y) * BgWidth + x) * 4 + 1] - under) / (LetterWhite - under), 0f, 1f);
				}
				at += x1 - x0 + LetterGap;
			}
			float step = total / (float)LettersWidth;
			for (int y = 0; y < LettersHeight; y++)
				for (int x = 0; x < LettersWidth; x++)
				{
					float from = x * step, to = from + step, sum = 0f;
					for (int i = (int)from; i < Math.Min(total, (int)Math.Ceiling(to)); i++)
						sum += ink[y * total + i] * (Math.Min(to, i + 1) - Math.Max(from, i));
					float a = Math.Clamp(sum / step, 0f, 1f);
					int d = ((LettersTop + y) * Width + LettersLeft + x) * 4;
					for (int k = 0; k < 3; k++)
						px[d + k] = (byte)(px[d + k] + (LetterWhite - px[d + k]) * a);
				}
		}

		private static (char C, int X0, int X1, int Y) Letter(char c) => Array.Find(Letters, l => l.C == c);
	}
}
