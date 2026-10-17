// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// Melee's costumes (colour variants) on the character select screen, as the game does them (agent:melee-ui,
	/// docs/CSS_MATCH_START.md "Interfaces como Melee"):
	///  - each CharacterKind has a fixed number of costumes (gm_1601.c lbl_803D51A0[ckind].ncolors, read by
	///    gm_GetNumCostumesForCKind) and a fixed order of costume files (ft??.c ft??_Init_CostumeStrings: Pl??Nr.dat first,
	///    then the colours); the costume index is what the CSS, the HUD icons and the fighter's model file share;
	///  - X moves to the next costume and Y to the previous one, wrapping, skipping any costume another open door already
	///    has on the same fighter (mncharsel.c mnCharSel_CostumeChange / isDuplicateCostume); the change plays the move
	///    sound and redraws the panel;
	///  - a token landing on a DIFFERENT fighter takes the first costume no other door has on it, from 0 (mnCharSel_8025DB34
	///    and mnCharSel_8025FDEC: sel_icon != sel_icon_prev -> costume 0, 1, 2... until not duplicate); landing on the same
	///    fighter again keeps the costume;
	///  - teams pick the costume by team colour (the three bytes after ncolors: red, blue, green); no teams here yet.
	/// Only the costume FILES change: the engine's physics never read the costume (mtb_set_slot takes no costume; the
	/// skeleton and animations are shared by every costume of a fighter), so the costume is a property of the plan, the
	/// renderer (Pl??Xx.mtbm) and the HUD, never of the engine. Terraria-free.
	/// </summary>
	public static class CssCostume
	{
		/// <summary>The most costumes any fighter has (Captain Falcon, Kirby, Yoshi).</summary>
		public const int MaxCostumes = 6;
        private static byte[] _gameWatchPalette = new byte[16];
        private static string _palettePath;
        private static readonly object PaletteGate = new();

        /// <summary>ftGw_Init_OnLoad uses the four GXColors at special attributes +4 of the user's PlGw.dat.</summary>
        public static bool LoadGameWatchPalette(string filesDir)
        {
            lock (PaletteGate)
            {
                string path = System.IO.Path.Combine(filesDir ?? "", "PlGw.dat");
                if (_palettePath == path) return _gameWatchPalette[3] != 0;
                _palettePath = path;
                try
                {
                    var dat = new CssDiscArchive(path);
                    int attrs = dat.Word(dat.Root("ftDataGamewatch") + 4);
                    _gameWatchPalette = dat.Bytes(attrs + 4, 16);
                    return true;
                }
                catch (Exception) { _gameWatchPalette = new byte[16]; return false; }
            }
        }
        public static (byte R, byte G, byte B) GameWatchColor(int costume)
        {
            byte[] p = _gameWatchPalette; int i = Math.Clamp(costume, 0, 3) * 4;
            return (p[i], p[i + 1], p[i + 2]);
        }
        /// <summary>Recolours only the black fill of the flat portrait, retaining its white outline and alpha.</summary>
        public static byte[] GameWatchPortrait(byte[] straightRgba, int costume)
        {
            byte[] px = (byte[])straightRgba.Clone(); var c = GameWatchColor(costume);
            for (int i = 0; i < px.Length; i += 4)
                if (px[i + 3] != 0 && px[i] < 40 && px[i + 1] < 40 && px[i + 2] < 40)
                { px[i] = c.R; px[i + 1] = c.G; px[i + 2] = c.B; }
            return px;
        }

		private readonly struct Entry
		{
			public readonly string Code;
			public readonly string[] Suffixes;
			public readonly int TeamRed, TeamBlue, TeamGreen;

			public Entry(string code, string suffixes, int red, int blue, int green)
			{
				Code = code;
				Suffixes = suffixes.Split(' ');
				TeamRed = red;
				TeamBlue = blue;
				TeamGreen = green;
			}
		}

		// Indexed by Melee's CharacterKind (MeleeRoster.Entry.Css, 0..25). Suffix order = ft??_Init_CostumeStrings; team
		// costume indices = lbl_803D51A0 bytes 1..3 (red, blue, green).
		private static readonly Entry[] ByKind =
		{
			new("Ca", "Nr Gy Re Wh Gr Bu", 2, 5, 4),   // 0  Captain Falcon
			new("Dk", "Nr Bk Re Bu Gr", 2, 3, 4),      // 1  Donkey Kong
			new("Fx", "Nr Or La Gr", 1, 2, 3),         // 2  Fox
			new("Gw", "Nr Nr Nr Nr", 1, 2, 3),         // 3  Mr. Game & Watch (one file; the colour is GAMEWATCH_COLOR[costume])
			new("Kb", "Nr Ye Bu Re Gr Wh", 3, 2, 4),   // 4  Kirby
			new("Kp", "Nr Re Bu Bk", 1, 2, 0),         // 5  Bowser
			new("Lk", "Nr Re Bu Bk Wh", 1, 2, 0),      // 6  Link
			new("Lg", "Nr Wh Aq Pi", 3, 2, 0),         // 7  Luigi
			new("Mr", "Nr Ye Bk Bu Gr", 0, 3, 4),      // 8  Mario
			new("Ms", "Nr Re Gr Bk Wh", 1, 0, 2),      // 9  Marth
			new("Mt", "Nr Re Bu Gr", 1, 2, 3),         // 10 Mewtwo
			new("Ns", "Nr Ye Bu Gr", 0, 2, 3),         // 11 Ness
			new("Pe", "Nr Ye Wh Bu Gr", 0, 3, 4),      // 12 Peach
			new("Pk", "Nr Re Bu Gr", 1, 2, 3),         // 13 Pikachu
			new("Pp", "Nr Gr Or Re", 3, 0, 1),         // 14 Ice Climbers (Nana follows: Nr Ye Aq Wh)
			new("Pr", "Nr Re Bu Gr Ye", 1, 2, 3),      // 15 Jigglypuff
			new("Ss", "Nr Pi Bk Gr La", 0, 4, 3),      // 16 Samus
			new("Ys", "Nr Re Bu Ye Pi Aq", 1, 2, 0),   // 17 Yoshi
			new("Zd", "Nr Re Bu Gr Wh", 1, 2, 3),      // 18 Zelda
			new("Sk", "Nr Re Bu Gr Wh", 1, 2, 3),      // 19 Sheik
			new("Fc", "Nr Re Bu Gr", 1, 2, 3),         // 20 Falco
			new("Cl", "Nr Re Bu Wh Bk", 1, 2, 0),      // 21 Young Link
			new("Dr", "Nr Re Bu Gr Bk", 1, 2, 3),      // 22 Dr. Mario
			new("Fe", "Nr Re Bu Gr Ye", 1, 2, 3),      // 23 Roy
			new("Pc", "Nr Re Bu Gr", 1, 2, 3),         // 24 Pichu
			new("Gn", "Nr Re Bu Gr La", 1, 2, 3),      // 25 Ganondorf
		};

		/// <summary>Nana's costume files, by Popo's costume index (ftnana.c).</summary>
		private static readonly string[] NanaSuffixes = { "Nr", "Ye", "Aq", "Wh" };

		/// <summary>Costumes of a CharacterKind (gm_GetNumCostumesForCKind): 0 for an unknown kind.</summary>
		public static int Count(int charKind) => charKind >= 0 && charKind < ByKind.Length ? ByKind[charKind].Suffixes.Length : 0;

		/// <summary>The two letters after "Pl??" of the costume's file (Nr, Re, Bu...), "Nr" when out of range.</summary>
		public static string FileSuffix(int charKind, int costume)
		{
			if (charKind < 0 || charKind >= ByKind.Length)
				return "Nr";
			string[] s = ByKind[charKind].Suffixes;
			return costume >= 0 && costume < s.Length ? s[costume] : "Nr";
		}

		/// <summary>The same by the fighter's two-letter code ("Mr", "Nn" for Nana), for the renderer.</summary>
		public static string FileSuffixByCode(string code, int costume)
		{
			if (code == "Nn")
				return costume >= 0 && costume < NanaSuffixes.Length ? NanaSuffixes[costume] : "Nr";
			for (int k = 0; k < ByKind.Length; k++)
				if (ByKind[k].Code == code)
					return FileSuffix(k, costume);
			return "Nr";
		}

		/// <summary>The costume a team plays (0 red, 1 blue, 2 green); 0 otherwise.</summary>
		public static int TeamCostume(int charKind, int team)
		{
			if (charKind < 0 || charKind >= ByKind.Length)
				return 0;
			Entry e = ByKind[charKind];
			return team switch { 0 => e.TeamRed, 1 => e.TeamBlue, 2 => e.TeamGreen, _ => 0 };
		}

		/// <summary>Clamps a costume into the fighter's range (an old plan, a smaller table).</summary>
		public static int Clamp(int charKind, int costume)
		{
			int n = Count(charKind);
			return n <= 0 ? 0 : Math.Clamp(costume, 0, n - 1);
		}

		/// <summary>
		/// isDuplicateCostume: another open door (not closed, with a fighter) has the same fighter and costume. The screen
		/// passes each door's (cell, costume, open); <paramref name="self"/> is the door being checked.
		/// </summary>
		public static bool IsDuplicate(int self, int cell, int costume, ReadOnlySpan<int> cells, ReadOnlySpan<int> costumes, ReadOnlySpan<bool> open)
		{
			// Reject incomplete snapshots: no costume can be confirmed free.
			if (cells.Length != costumes.Length || cells.Length != open.Length) return true;
			for (int j = 0; j < cells.Length; j++)
				if (j != self && open[j] && cells[j] >= 0 && cells[j] == cell && costumes[j] == costume)
					return true;
			return false;
		}

		/// <summary>
		/// mnCharSel_CostumeChange for one press: X (+1) or Y (-1), wrapping over the fighter's costumes and skipping the
		/// duplicates. Returns the new costume (the old one when nothing changes: no fighter, one costume, every other
		/// costume taken).
		/// </summary>
		public static int Change(int self, int cell, int charKind, int costume, int direction, ReadOnlySpan<int> cells, ReadOnlySpan<int> costumes, ReadOnlySpan<bool> open)
		{
			int n = Count(charKind);
			if (cell < 0 || n <= 1 || direction == 0)
				return costume;
			int c = costume;
			for (int tries = 0; tries < n; tries++)
			{
				c = direction > 0 ? (c + 1) % n : (c == 0 ? n - 1 : c - 1);
				if (!IsDuplicate(self, cell, c, cells, costumes, open))
					return c;
			}
			return costume;
		}

		/// <summary>pickUniqueCostume: the first costume from 0 that no other open door has on this fighter.</summary>
		public static int FirstFree(int self, int cell, int charKind, ReadOnlySpan<int> cells, ReadOnlySpan<int> costumes, ReadOnlySpan<bool> open)
		{
			int n = Math.Max(1, Count(charKind));
			for (int c = 0; c < n; c++)
				if (!IsDuplicate(self, cell, c, cells, costumes, open))
					return c;
			return 0;
		}
	}
}
