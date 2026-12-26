// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text.Json;
using MeleeTerraria.Common.Configs;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>One portrait of the 25 on Melee's character select screen.</summary>
	public readonly struct CssCell
	{
		/// <summary>0..24, in the screen's own order (top row left to right, then the middle row, then the bottom one).</summary>
		public readonly int Index;

		/// <summary>The fighter, as a MeleeRoster name (MARIO, POPO, GAMEANDWATCH...). The Zelda cell is ZELDA.</summary>
		public readonly string Roster;

		/// <summary>The name shown by this mod: plain ASCII written for this screen (not the game's own strings).</summary>
		public readonly string Label;

		/// <summary>0 top, 1 middle, 2 bottom (before the Luigi swap).</summary>
		public readonly int Row;

		/// <summary>0..8.</summary>
		public readonly int Column;

		/// <summary>The hit box the held token's point is tested against.</summary>
		public readonly CssBox Hit;

		/// <summary>Where the portrait quad is drawn: its top left corner and its depth (6.8 x 7.0 units).</summary>
		public readonly float DrawLeft, DrawTop, DrawZ;

		/// <summary>One of the six fighters a fresh save keeps locked (Dr. Mario, Ganondorf, Falco, Young Link, Pichu, Roy).</summary>
		public readonly bool Unlockable;

		/// <summary>The announcer call the screen plays when a token lands here (a sound id, played with arg sel + 0x8A).</summary>
		public readonly int NameSfx;

		public CssCell(int index, string roster, string label, int row, int column, CssBox hit, float drawLeft, float drawTop,
		               float drawZ, bool unlockable, int nameSfx)
		{
			Index = index;
			Roster = roster;
			Label = label;
			Row = row;
			Column = column;
			Hit = hit;
			DrawLeft = drawLeft;
			DrawTop = drawTop;
			DrawZ = drawZ;
			Unlockable = unlockable;
			NameSfx = nameSfx;
		}

		public float DrawWidth => CssGrid.DrawWidth;
		public float DrawHeight => CssGrid.DrawHeight;

		public CssBox DrawBox => new(DrawLeft, DrawLeft + DrawWidth, DrawTop, DrawTop - DrawHeight);

		/// <summary>Where a token rests once placed here.</summary>
		public (float X, float Y) TokenRest => (Hit.Left + CssGeometry.PlacedTokenDx, Hit.Top + CssGeometry.PlacedTokenDy);

		public override string ToString() => $"{Index} {Roster}";
	}

	/// <summary>
	/// The 25 portraits: 9 + 9 + 7, Sheik has no cell (she is Zelda's cell with A held when the fighter is created).
	/// Hit boxes, draw positions, announcer ids and the fresh-save lock flags are read from css_geometry.json
	/// (tools/css_convert, from the player's MnSlChr and main.dol). The roster names and the ASCII labels are this
	/// mod's own words. A missing file leaves every box empty, so <see cref="HitTest"/> returns -1 and one notice is shown.
	///
	/// The Luigi rule of the screen: if Luigi is locked, Luigi's cell and Pikachu's (same column) swap rows, so Pikachu
	/// sits in the top row. This mod treats every fighter as unlocked (its roster has all 26), so the swap stays off
	/// unless <see cref="Build"/> is told otherwise.
	///
	/// Terraria-free.
	/// </summary>
	public static class CssGrid
	{
		public const int Count = 25;

		public static float DrawWidth => _drawW;
		public static float DrawHeight => _drawH;

		private static readonly (string Roster, string Label)[] Order =
		{
			// top row
			("DOC", "DR. MARIO"), ("MARIO", "MARIO"), ("LUIGI", "LUIGI"), ("BOWSER", "BOWSER"),
			("PEACH", "PEACH"), ("YOSHI", "YOSHI"), ("DK", "DONKEY KONG"), ("CPTFALCON", "CAPTAIN FALCON"),
			("GANONDORF", "GANONDORF"),
			("FALCO", "FALCO"), ("FOX", "FOX"), ("NESS", "NESS"), ("POPO", "ICE CLIMBERS"),
			("KIRBY", "KIRBY"), ("SAMUS", "SAMUS"), ("ZELDA", "ZELDA"), ("LINK", "LINK"),
			("YLINK", "YOUNG LINK"),
			("PICHU", "PICHU"), ("PIKACHU", "PIKACHU"), ("JIGGLYPUFF", "JIGGLYPUFF"), ("MEWTWO", "MEWTWO"),
			("GAMEANDWATCH", "MR. GAME & WATCH"), ("MARTH", "MARTH"), ("ROY", "ROY"),
		};

		/// <summary>The Sheik label (she has no cell; the panel shows it when Zelda's cell will become Sheik).</summary>
		public const string SheikLabel = "SHEIK";

		public const int LuigiIndex = 2, PikachuIndex = 19, ZeldaIndex = 15;

		static CssCell[] _cells;
		static CssBox[] _corners = { new(0f, 0f, 0f, 0f), new(0f, 0f, 0f, 0f) };
		static float _drawW, _drawH;
		static bool _ready;

		/// <summary>
		/// terrarian-p1: the Terrarian, just left of the top row. Not one of <see cref="Cells"/> (those stay 25, indices 0..24) and not a
		/// random corner (those are in the bottom row). The quad is one portrait wide and ends where Dr. Mario's slid-out quad begins (so
		/// neither covers the other), inside the narrowest view, 4:3. Its hit box spans the same top row band from the quad's left edge to
		/// Dr. Mario's own hit box (the portraits' hit boxes never match their quads either), so the hand's normal left limit reaches it
		/// and the hand never has to leave the screen. All of it is placed from the loaded cells (the player's converted layout).
		/// </summary>
		public static CssCell Terrarian => _hasTerrarian ? _terrarian : PlaceTerrarian(Cells[0], Cells[1]);

		static CssCell _terrarian;
		static bool _hasTerrarian;

		/// <summary>Beside <paramref name="doc"/> (the slid-out end of the top row), its top at the row's own height (<paramref name="row"/>).</summary>
		static CssCell PlaceTerrarian(in CssCell doc, in CssCell row)
		{
			float left = doc.DrawLeft - DrawWidth;
			_terrarian = new CssCell(TerrarianPick.CellIndex, null, TerrarianPick.Label, 0, -1,
				new CssBox(left, doc.Hit.Left, doc.Hit.Top, doc.Hit.Bottom), // tp1-cell
				left, row.DrawTop, 0f, false, 0);
			_hasTerrarian = true;
			return _terrarian;
		}

		/// <summary>The cells with every fighter unlocked (this mod's case). Loaded once.</summary>
		public static CssCell[] Cells
		{
			get
			{
				if (_ready)
					return _cells;
				_ready = true;
				_cells = Build(luigiUnlocked: true);
				return _cells;
			}
		}

		/// <summary>The bottom row's two empty corners, from css_geometry.json. Empty boxes miss.</summary>
		public static CssBox[] RandomCorners => _ready ? _corners : LoadCorners();

		static CssBox[] LoadCorners()
		{
			CssCell[] _ = Cells;
			return _corners;
		}

		public static CssCell[] Build(bool luigiUnlocked)
		{
			float[] l = null, r = null, t = null, b = null, dx = null, dy = null, dz = null, sfx = null, unlock = null;
			if (DiscData.TryJson("css", "css_geometry.json", out JsonElement root))
			{
				l = DiscData.Nums(root, "icon", "l");
				r = DiscData.Nums(root, "icon", "r");
				t = DiscData.Nums(root, "icon", "t");
				b = DiscData.Nums(root, "icon", "b");
				dx = DiscData.Nums(root, "icon", "draw_x");
				dy = DiscData.Nums(root, "icon", "draw_y");
				dz = DiscData.Nums(root, "icon", "draw_z");
				sfx = DiscData.Nums(root, "icon", "sfx");
				unlock = DiscData.Nums(root, "icon", "unlock");
				_drawW = DiscData.Num(root, 0f, "icon", "draw_w");
				_drawH = DiscData.Num(root, 0f, "icon", "draw_h");
				float[] corners = DiscData.Nums(root, "icon", "random");
				if (corners != null && corners.Length >= 8)
				{
					_corners = new[]
					{
						new CssBox(corners[0], corners[1], corners[2], corners[3]),
						new CssBox(corners[4], corners[5], corners[6], corners[7]),
					};
				}
			}
			var cells = new CssCell[Count];
			for (int i = 0; i < Count; i++)
			{
				int row, col;
				if (i < 9) { row = 0; col = i; }
				else if (i < 18) { row = 1; col = i - 9; }
				else { row = 2; col = i - 18 + 1; }
				float hitL = At(l, i), hitR = At(r, i), hitT = At(t, i), hitB = At(b, i);
				bool locked = At(unlock, i) > 0.5f;
				var (roster, label) = Order[i];
				cells[i] = new CssCell(i, roster, label, row, col, new CssBox(hitL, hitR, hitT, hitB),
				                       At(dx, i), At(dy, i), At(dz, i), locked, (int)At(sfx, i));
			}
			if (!luigiUnlocked)
			{
				cells[LuigiIndex] = WithRow(cells, cells[LuigiIndex], 2);
				cells[PikachuIndex] = WithRow(cells, cells[PikachuIndex], 0);
			}
			return cells;
		}

		static float At(float[] a, int i) => a != null && i < a.Length && float.IsFinite(a[i]) ? a[i] : 0f;

		static CssCell WithRow(CssCell[] cells, in CssCell c, int row)
		{
			float top = c.Hit.Top, bot = c.Hit.Bottom, draw = c.DrawTop;
			for (int i = 0; i < cells.Length; i++)
			{
				if (cells[i].Row != row)
					continue;
				top = cells[i].Hit.Top;
				bot = cells[i].Hit.Bottom;
				draw = cells[i].DrawTop;
				break;
			}
			return new CssCell(c.Index, c.Roster, c.Label, row, c.Column, new CssBox(c.Hit.Left, c.Hit.Right, top, bot),
			                   c.DrawLeft, draw, c.DrawZ, c.Unlockable, c.NameSfx);
		}

		/// <summary>The cell whose hit box contains the point, or -1. Portraits win; the Terrarian is tested after them.</summary>
		public static int HitTest(CssCell[] cells, float x, float y)
		{
			if (cells != null)
				for (int i = 0; i < cells.Length; i++)
					if (cells[i].Hit.Contains(x, y))
						return i;
			if (Terrarian.Hit.Contains(x, y))
				return TerrarianPick.CellIndex;
			return -1;
		}

		/// <summary>The portrait or the Terrarian cell. Never indexes <see cref="Cells"/> with <see cref="TerrarianPick.CellIndex"/>.</summary>
		public static bool TryGet(CssCell[] cells, int index, out CssCell cell)
		{
			if (index == TerrarianPick.CellIndex)
			{
				cell = Terrarian;
				return true;
			}
			if (cells != null && (uint)index < (uint)cells.Length)
			{
				cell = cells[index];
				return true;
			}
			cell = default;
			return false;
		}

		public static int HitTest(float x, float y) => HitTest(Cells, x, y);

		public static bool OnRandomCorner(float x, float y)
		{
			CssBox[] corners = RandomCorners;
			return corners.Length >= 2 && (corners[0].Contains(x, y) || corners[1].Contains(x, y));
		}

		/// <summary>The cell of a roster name (ZELDA and SHEIK both give Zelda's cell), or -1.</summary>
		public static int IndexOfRoster(string roster)
		{
			if (string.Equals(roster, "SHEIK", StringComparison.OrdinalIgnoreCase))
				return ZeldaIndex;
			for (int i = 0; i < Count; i++)
				if (string.Equals(Cells[i].Roster, roster, StringComparison.OrdinalIgnoreCase))
					return i;
			return -1;
		}
	}
}
