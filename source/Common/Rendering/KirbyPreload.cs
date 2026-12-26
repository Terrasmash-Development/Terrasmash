// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Combat;

namespace MeleeTerraria.Common.Rendering
{
	/// <summary>
	/// kirby-preload: what to warm when a Kirby exists, so the first inhale does not parse it on the draw thread.
	/// Effect banks are the EfKb* files <c>ftKb_Init_803CB46C</c> points at (<c>efasync.c</c> <c>efAsync_DatEntries</c>) for
	/// every fighter Kirby can copy, including Donkey Kong's EfKbDk. Kinds with no file (Link, Ness, Peach, ...) add nothing.
	/// EfKbData is Kirby's own bank: the loaded-bank pass already warms it, so the copy list omits it, and
	/// <see cref="Gate.Ensure"/> asks for it only when that pass has not run. Managed models are the Kb/ hats, parts, metal
	/// files and copy articles <c>CopyModel</c> / <see cref="ItemsArticles"/> load on the first draw
	/// (<see cref="KirbyCopyModels"/>, <see cref="KirbyCopyArticles"/>).
	/// HitBridgeConfig.EnableKirbySwallow and EnableKirbyCopies govern Terraria enemies only. Kirby copies other fighters in
	/// every mode, so a Kirby in any slot (human or CPU) warms the whole set. <see cref="Gate"/> does that once per
	/// effects-assets instance and forgets the instance when it is replaced. Terraria-free (the offline suite links this file).
	/// </summary>
	public static class KirbyPreload
	{
		/// <summary>Ft_Kind_Kirby, the same number as <see cref="SwallowTables.FtKirby"/>.</summary>
		public const int KirbyKind = 4;

		/// <summary>Kirby's own effect bank. Warmed by the loaded-bank pass, or by <see cref="Gate.Ensure"/> if that pass has not run.</summary>
		public const string BaseBank = "EfKbData";

		/// <summary>The mask NpcSwallow asks the DLL to preload: every SwallowTables.IsCopyKind bit (Donkey Kong in, Kirby and Nana out). Not SwallowTables.CopyMask.</summary>
		public static readonly uint FighterCopyMask = BuildFighterMask();

		/// <summary>Set by the live loader. <see cref="KirbyPreloadHost"/> applies it on the next engine step (the DLL loads hats for the Kirbys that exist then), whether or not the hit bridge is on.</summary>
		public static uint NativeHatsDue { get; private set; }

		/// <summary>The one gate the renderer uses. Tests build their own.</summary>
		public static readonly Gate Active = new();

		static readonly string[] None = Array.Empty<string>();
		static readonly ManagedModel[] NoModels = Array.Empty<ManagedModel>();

		/// <summary>FighterKind -> EfKb* stem, or null when that kind has no copy effect file (ftkirbydata.c 803CB46C).</summary>
		static readonly string[] BankByKind =
		{
			"EfKbMr", // 0 Mario (bank 32); Dr. Mario 21 shares it
			"EfKbFx", // 1 Fox (33); Falco 22 shares it
			"EfKbCa", // 2 Captain (38)
			"EfKbDk", // kirby-preload-dk
			null,     // 4 Kirby
			"EfKbKp", // 5 Bowser (bank 31); Giga Bowser uses it
			null,     // 6 Link (bank 35 has no file)
			"EfKbZd", // 7 Sheik (21); Zelda 19 shares it
			null,     // 8 Ness (42, no file)
			null,     // 9 Peach (45, no file)
			"EfKbIc", // 10 Popo (46); Nana 11 shares it
			"EfKbIc", // 11 Nana
			"EfKbPk", // 12 Pikachu (36); Pichu 23 shares it
			"EfKbSs", // 13 Samus (34)
			null,     // 14 Yoshi (40, no file)
			null,     // 15 Jigglypuff (43, no file)
			null,     // 16 Mewtwo (44, no file)
			"EfKbLg", // 17 Luigi (37)
			"EfKbMs", // 18 Marth (20)
			"EfKbZd", // 19 Zelda
			null,     // 20 Young Link (35, no file)
			"EfKbMr", // 21 Dr. Mario
			"EfKbFx", // 22 Falco
			"EfKbPk", // 23 Pichu
			null,     // 24 Mr. Game & Watch (no bank)
			"EfKbGn", // 25 Ganondorf (47)
			"EfKbFe", // 26 Roy (48)
			null, null, null, null, null, null, // 27..32
		};

		// KirbyCopyModels.CodeByKind (ftKb_Init_803CA9D0). Index 4 is Kirby (no hat); 10 and 11 are both Popo.
		static readonly string[] CodeByKind =
		{
			"Mr", "Fx", "Ca", "Dk", "Kb", "Kp", "Lk", "Sk", "Ns", "Pe", "Pp", "Pp", "Pk", "Ss",
			"Ys", "Pr", "Mt", "Lg", "Ms", "Zd", "Cl", "Dr", "Fc", "Pc", "Gw", "Gn", "Fe",
		};

		// KirbyCopyModels.Resolver.Costumes and PartsCodes.
		static readonly string[] Costumes = { "Nr", "Ye", "Bu", "Re", "Gr", "Wh" };
		static readonly string[] PartsCodes = { "Dk", "Pr", "Mt", "Fc", "Gw" };

		static readonly string[] CopyBanks = BuildCopyBanks();
		static readonly ManagedModel[] CopyModels = BuildModels();

		/// <summary>One Kb/ file CopyModel (Article false) or ItemsArticles (Article true) would load. Name has no extension.</summary>
		public readonly struct ManagedModel
		{
			public readonly string Name;
			public readonly bool Article;

			public ManagedModel(string name, bool article)
			{
				Name = name;
				Article = article;
			}
		}

		/// <summary>What <see cref="Gate.Ensure"/> calls. The live host talks to the real caches; the suite records the calls.</summary>
		public interface ILoader
		{
			void LoadBank(string stem);
			void LoadModel(ManagedModel model);
			void WarmResolvers();
			void LoadNativeHats(uint mask);
		}

		/// <summary>True when this fighter kind is Kirby. Human and CPU use the same kind.</summary>
		public static bool Wanted(int fighterKind) => fighterKind == KirbyKind;

		/// <summary>Copy-ability banks for a Kirby, or empty. No duplicates. Never EfKbData (see <see cref="BaseBank"/>) . Always EfKbDk.</summary>
		public static string[] EffectBanks(int fighterKind) => Wanted(fighterKind) ? CopyBanks : None;

		/// <summary>Hats, parts, metal and copy articles for a Kirby, or empty. The whole roster, including Donkey Kong.</summary>
		public static ManagedModel[] Models(int fighterKind) => Wanted(fighterKind) ? CopyModels : NoModels;

		/// <summary>Bit i is set when slot i's fighter kind is Kirby. <paramref name="kindAt"/> returns -1 for an empty slot.</summary>
		public static int KirbySlotMask(int slots, Func<int, int> kindAt)
		{
			int m = 0;
			if (kindAt == null || slots <= 0) return 0;
			for (int s = 0; s < slots && s < 31; s++)
				if (kindAt(s) == KirbyKind) m |= 1 << s; // kirby-preload-slot
			return m;
		}

		public static void RequestNativeHats(uint mask)
		{
			if (mask != 0) NativeHatsDue = mask;
		}

		/// <summary>The pending native-hat request, cleared. 0 when the renderer has not asked since the last take.</summary>
		public static uint TakeNativeHats()
		{
			uint m = NativeHatsDue;
			NativeHatsDue = 0;
			return m;
		}

		/// <summary>
		/// One Kirby-present transition for one effects-assets instance. Models and resolver shapes follow Kirby joining the
		/// resident set (<see cref="OnCreated"/>). Banks and the native-hat request follow that, or EfKbData showing up, and
		/// they run again only when the assets instance changes (<see cref="Invalidate"/>). Replacing a cache also drops the
		/// model bit, so the Kb/ files of the new folder are warmed with the banks. The first cache does not: creation already
		/// loaded those models.
		/// </summary>
		public sealed class Gate
		{
			object _assets;
			bool _banks, _models, _noted;

			public bool Noted => _noted;

			/// <summary>The effects cache was disposed or replaced. Banks load again on the next ensure; the object is not kept.
			/// A real cache (not the first, null one) also drops the model bit: the Kb/ files belonged to that folder.</summary>
			public void Invalidate(object assets)
			{
				if (assets == null || ReferenceEquals(_assets, assets))
				{
					bool dropModels = assets != null; // kirby-preload-gen-real
					_assets = null;
					_banks = false;
					if (dropModels)
						_models = false; // kirby-preload-gen
				}
			}

			/// <summary>Kirby left the resident set (models were evicted). The next creation warms models again. Banks stay with the assets.</summary>
			public void OnKirbyLeft()
			{
				_noted = false;
				_models = false;
			}

			/// <summary>Mod unload or the renderer releasing its models and the resolver.</summary>
			public void Reset()
			{
				_assets = null;
				_banks = _models = _noted = false;
				NativeHatsDue = 0;
			}

			/// <summary>FighterCreating: Kirby in this creation (any slot, human or CPU) warms now. Anyone else drops the Kirby set.</summary>
			public bool OnCreated(object assets, bool kirbyInCreation, bool baseBankAlreadyLoaded, bool swallowOn, bool copiesOn, ILoader loader)
			{
				if (!kirbyInCreation)
				{
					OnKirbyLeft();
					return false;
				}
				_noted = true;
				return Ensure(assets, true, baseBankAlreadyLoaded, swallowOn, copiesOn, loader); // kirby-preload-create
			}

			/// <summary>Effects frame: EfKbData loaded, or a Kirby creation that has not seen this assets instance yet.</summary>
			public bool OnFrame(object assets, bool kirbyBaseLoaded, bool baseBankAlreadyLoaded, bool swallowOn, bool copiesOn, ILoader loader)
			{
				bool present = kirbyBaseLoaded || _noted;
				return Ensure(assets, present, baseBankAlreadyLoaded, swallowOn, copiesOn, loader); // kirby-preload-frame
			}

			/// <summary>
			/// Warms whatever this assets instance still owes. <paramref name="swallowOn"/> and <paramref name="copiesOn"/> are the
			/// NPC options; they do not gate the warm. <paramref name="baseBankAlreadyLoaded"/>: the loaded-bank pass already
			/// called Preload on <see cref="BaseBank"/>.
			/// </summary>
			public bool Ensure(object assets, bool kirbyPresent, bool baseBankAlreadyLoaded, bool swallowOn, bool copiesOn, ILoader loader)
			{
				bool kirby = kirbyPresent; // kirby-preload-who
				bool copies = true; // kirby-preload-copies
				bool swallow = true; // kirby-preload-swallow
				if ((!kirby && !_noted) || !copies || !swallow || loader == null) return false;
				if (assets != null && !ReferenceEquals(_assets, assets))
				{
					bool replaced = _assets != null; // a folder change, not the cache appearing for the first time
					_assets = assets;
					_banks = false; // kirby-preload-assets
					if (replaced)
						_models = false; // kirby-preload-gen
				}
				bool wantModels = _noted && !_models;
				bool wantBanks = assets != null && !_banks && (kirby || _noted);
				if (!wantModels && !wantBanks) return false;
				bool did = false;
				if (wantBanks)
				{
					if (!baseBankAlreadyLoaded)
						loader.LoadBank(BaseBank);
					foreach (string stem in CopyBanks)
						loader.LoadBank(stem); // kirby-preload-banks
					loader.LoadNativeHats(FighterCopyMask); // kirby-preload-native
					_banks = true; // kirby-preload-once
					did = true;
				}
				if (wantModels)
				{
					foreach (ManagedModel model in CopyModels)
						loader.LoadModel(model); // kirby-preload-models
					loader.WarmResolvers(); // kirby-preload-resolver
					_models = true;
					did = true;
				}
				return did;
			}
		}

		static uint BuildFighterMask()
		{
			uint m = 0;
			for (int k = SwallowTables.FtMario; k <= SwallowTables.FtEmblem; k++)
				if (SwallowTables.IsCopyKind(k)) m |= 1u << k;
			return m;
		}

		static string[] BuildCopyBanks()
		{
			var list = new List<string>();
			var seen = new HashSet<string>(StringComparer.Ordinal);
			bool enemyMask = false; // kirby-preload-mask
			for (int k = 0; k < BankByKind.Length && k < 32; k++)
			{
				if (enemyMask && (SwallowTables.CopyMask & (1u << k)) == 0) continue;
				string stem = BankByKind[k];
				if (stem != null && seen.Add(stem)) list.Add(stem);
			}
			return list.ToArray();
		}

		static ManagedModel[] BuildModels()
		{
			var list = new List<ManagedModel>();
			var seen = new HashSet<string>(StringComparer.Ordinal);
			void Add(string name, bool article)
			{
				if (name != null && seen.Add(name)) list.Add(new ManagedModel(name, article));
			}
			bool hats = true; // kirby-preload-hats
			if (hats)
				for (int k = 0; k <= 31; k++)
					Add(HatName(k), false);
			foreach (string costume in Costumes)
				foreach (string code in PartsCodes)
					Add("PlKb" + costume + "Cp" + code, false);
			foreach (string code in PartsCodes)
				Add("PlKbCp" + code + "_metal", false);
			for (int kind = 130; kind <= 157; kind++)
				Add(KirbyCopyArticles.ModelName(kind), true);
			return list.ToArray();
		}

		/// <summary>KirbyCopyModels.HatFile(HatCode(k)); null when that kind has no hat.</summary>
		static string HatName(int copyKind)
		{
			string code = copyKind == 31 ? "Kp" : copyKind >= 0 && copyKind < CodeByKind.Length && copyKind != 4 ? CodeByKind[copyKind] : null;
			return code == null ? null : "PlKbCp" + code + "_hat";
		}
	}
}
