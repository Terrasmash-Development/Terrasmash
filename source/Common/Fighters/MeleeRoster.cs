// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Fighters
{
	/// <summary>
	/// The 26 fighters the native engine (melee_core.dll) can create, for the character select panel (default key Y) and the
	/// engine session. Name = the roster name the lab uses (MELEE_FIGHTER, tools/run_compare.sh --character, the truth
	/// files); Css = Melee's CharacterKind (what mtb_set_slot takes); Internal = the FighterKind the engine reports
	/// (MtbFighterState.FighterKind); Code = the two letters of Pl??Nr.dat, i.e. the 3D model folder in ModelsDir.
	/// Source: the decomp's CKind_* / Ft_Kind_* tables (fighter_ids.json on the player's machine). Terraria-free.
	/// The C# engine (UseMeleeEngine off) plays only Mario, whatever is chosen here.
	/// </summary>
	public static class MeleeRoster
	{
		public readonly struct Entry
		{
			public readonly string Name, Display, Code;
			public readonly int Css, Internal;

			public Entry(string name, string display, int css, int intern, string code)
			{
				Name = name; Display = display; Css = css; Internal = intern; Code = code;
			}
		}

		/// <summary>In Melee's character select order (by CharacterKind).</summary>
		public static readonly Entry[] All =
		{
			new("CPTFALCON", "Captain Falcon", 0, 2, "Ca"),
			new("DK", "Donkey Kong", 1, 3, "Dk"),
			new("FOX", "Fox", 2, 1, "Fx"),
			new("GAMEANDWATCH", "Mr. Game & Watch", 3, 24, "Gw"),
			new("KIRBY", "Kirby", 4, 4, "Kb"),
			new("BOWSER", "Bowser", 5, 5, "Kp"),
			new("LINK", "Link", 6, 6, "Lk"),
			new("LUIGI", "Luigi", 7, 17, "Lg"),
			new("MARIO", "Mario", 8, 0, "Mr"),
			new("MARTH", "Marth", 9, 18, "Ms"),
			new("MEWTWO", "Mewtwo", 10, 16, "Mt"),
			new("NESS", "Ness", 11, 8, "Ns"),
			new("PEACH", "Peach", 12, 9, "Pe"),
			new("PIKACHU", "Pikachu", 13, 12, "Pk"),
			new("POPO", "Ice Climbers", 14, 10, "Pp"),
			new("JIGGLYPUFF", "Jigglypuff", 15, 15, "Pr"),
			new("SAMUS", "Samus", 16, 13, "Ss"),
			new("YOSHI", "Yoshi", 17, 14, "Ys"),
			new("ZELDA", "Zelda", 18, 19, "Zd"),
			new("SHEIK", "Sheik", 19, 7, "Sk"),
			new("FALCO", "Falco", 20, 22, "Fc"),
			new("YLINK", "Young Link", 21, 20, "Cl"),
			new("DOC", "Dr. Mario", 22, 21, "Dr"),
			new("ROY", "Roy", 23, 26, "Fe"),
			new("PICHU", "Pichu", 24, 23, "Pc"),
			new("GANONDORF", "Ganondorf", 25, 25, "Gn"),
		};

		public const string DefaultName = "MARIO";

		public static int IndexOfName(string name)
		{
			for (int i = 0; i < All.Length; i++)
				if (string.Equals(All[i].Name, name, StringComparison.OrdinalIgnoreCase))
					return i;
			return -1;
		}

		public static int IndexOfCss(int css)
		{
			for (int i = 0; i < All.Length; i++)
				if (All[i].Css == css)
					return i;
			return -1;
		}

		/// <summary>The entry for a roster name; Mario for anything unknown (an old save, a typo).</summary>
		public static Entry ByName(string name)
		{
			int i = IndexOfName(name);
			return All[i >= 0 ? i : IndexOfName(DefaultName)];
		}

		/// <summary>The model code (Pl??Nr.dat) of a CharacterKind, or null.</summary>
		public static string CodeOfCss(int css)
		{
			int i = IndexOfCss(css);
			return i >= 0 ? All[i].Code : null;
		}
	}
}
