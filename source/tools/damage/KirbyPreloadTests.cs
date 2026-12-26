// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Rendering;

// kirby-preload round 3: the same warm, driven through the production hooks (creation, the effects frame, a new models
// folder, the native hats between steps). Creating a Kirby (human, CPU-only, or with the NPC options off) must load every
// copy bank, Kb/ model and resolver entry before the first inhale/draw. Mario loads nothing. A second frame on the same
// assets loads nothing. A new assets instance loads the banks, the Kb/ models and the shapes again. Leaving Kirby forgets
// a miss, so a file installed afterwards resolves on the return. The hit bridge does not gate the native hats. Donkey Kong
// is in the set. The mutation controls delete one of those calls; each must FAIL here (exit 1). The resolver half writes
// tiny MTBM files under the temp directory and reads them back.
static class KirbyPreloadTests
{
	static readonly string[] Banks =
	{
		"EfKbMr", "EfKbFx", "EfKbCa", "EfKbDk", "EfKbKp", "EfKbZd", "EfKbIc",
		"EfKbPk", "EfKbSs", "EfKbLg", "EfKbMs", "EfKbGn", "EfKbFe",
	};

	static readonly string[] HatCodes =
	{
		"Mr", "Fx", "Ca", "Dk", "Kp", "Lk", "Sk", "Ns", "Pe", "Pp", "Pk", "Ss", "Ys",
		"Pr", "Mt", "Lg", "Ms", "Zd", "Cl", "Dr", "Fc", "Pc", "Gw", "Gn", "Fe",
	};

	static readonly string[] Costumes = { "Nr", "Ye", "Bu", "Re", "Gr", "Wh" };
	static readonly string[] PartsCodes = { "Dk", "Pr", "Mt", "Fc", "Gw" };

	static int checks, failed;

	static void Check(bool ok, string name, string detail = null)
	{
		checks++;
		if (ok) return;
		failed++;
		Console.WriteLine("FAIL " + name + (detail == null ? "" : " (" + detail + ")"));
	}

	static int Main()
	{
		string dir = Path.Combine(Path.GetTempPath(), "kirbypreload-" + Guid.NewGuid().ToString("N"));
		try
		{
			Directory.CreateDirectory(Path.Combine(dir, "Kb"));
			var names = ResolverNames();
			foreach (string name in names)
				WriteMtbm(Path.Combine(dir, "Kb", name + ".mtbm"));

			Check(KirbyPreload.KirbyKind == SwallowTables.FtKirby, "Kirby kind is FtKirby");
			Check(KirbyPreload.BaseBank == "EfKbData", "the base bank is EfKbData");
			Mask();
			Slots();

			var human = new Rec(dir);
			Create(human, true, false, false);
			ExpectFull(human, withBase: true, "human Kirby, options off");
			int probes = human.Resolver.Probes;
			Check(probes == names.Count, "creation probed every resolver file", probes + " vs " + names.Count);
			Draw(human, probes, "human");

			var cpu = new Rec(dir);
			Create(cpu, true, true, true);
			ExpectFull(cpu, withBase: true, "CPU-only Kirby");
			Draw(cpu, cpu.Resolver.Probes, "CPU");

			BeforeAssets(dir, names.Count);
			LeaveAndReturn(dir);
			ReplaceAssets(dir);
			Mario(dir);
			Seeded(dir, names.Count);
			Native();
			InstalledLater(dir);
		}
		finally
		{
			try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
		}

		Console.WriteLine($"KIRBY PRELOAD TEST {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static void Create(Rec loader, bool kirby, bool swallow, bool copies)
	{
		var gate = new KirbyPreload.Gate();
		var assets = new object();
		KirbyPreloadHooks.Creation(gate, assets, kirby, false, swallow, copies, loader, () => loader.Resolver.Clear());
		loader.Gate = gate;
		loader.Assets = assets;
		Hold(loader, gate, assets, "after creation");
	}

	/// <summary>The inhale / first copy draw: same assets, EfKbData already preloaded. Nothing new.</summary>
	static void Hold(Rec loader, KirbyPreload.Gate gate, object assets, string what)
	{
		int banks = loader.Banks.Count, models = loader.Models.Count, resolvers = loader.Resolvers, natives = loader.Natives;
		int probes = loader.Resolver.Probes;
		KirbyPreloadHooks.Draw(gate, assets, true, true, false, false, loader);
		Check(loader.Banks.Count == banks && loader.Models.Count == models && loader.Resolvers == resolvers && loader.Natives == natives,
			what + " loads nothing more", loader.Banks.Count + " banks, " + loader.Models.Count + " models");
		Check(loader.Resolver.Probes == probes, what + " opens no resolver file");
	}

	static void Draw(Rec loader, int probes, string who)
	{
		loader.Resolver.Hat(loader.Dir, SwallowTables.FtDonkey, out bool dk);
		loader.Resolver.Hat(loader.Dir, SwallowTables.FtMario, out bool mr);
		loader.Resolver.Hat(loader.Dir, SwallowTables.FtKoopa, out bool kp);
		loader.Resolver.Hat(loader.Dir, 31, out bool giga);
		loader.Resolver.Hat(loader.Dir, SwallowTables.FtPopo, out bool pp);
		loader.Resolver.Hat(loader.Dir, SwallowTables.FtNana, out bool nana);
		Check(dk && mr && kp && giga && pp && nana, who + " hats are already resolved (DK, Mario, Bowser, Giga, Popo, Nana)");
		Check(loader.Resolver.Probes == probes, who + " first hat draw opens no file", loader.Resolver.Probes + " vs " + probes);
	}

	static void ExpectFull(Rec loader, bool withBase, string what)
	{
		var got = new HashSet<string>(loader.Banks, StringComparer.Ordinal);
		Check(got.Count == loader.Banks.Count, what + " banks are unique");
		foreach (string stem in Banks)
			Check(got.Contains(stem), what + " bank " + stem);
		Check(got.Contains(KirbyPreload.BaseBank) == withBase, what + (withBase ? " warms EfKbData because the loaded-bank pass has not" : " leaves EfKbData to the loaded-bank pass"));
		Check(got.Count == Banks.Length + (withBase ? 1 : 0), what + " bank count", got.Count.ToString());
		ExpectModels(loader, what);
		Check(loader.Resolvers == 1, what + " warms the resolver once", loader.Resolvers.ToString());
		Check(loader.Natives == 1 && loader.Mask == KirbyPreload.FighterCopyMask, what + " asks for the fighter hat mask", "0x" + loader.Mask.ToString("X"));
	}

	static void ExpectModels(Rec loader, string what)
	{
		var names = new HashSet<string>(StringComparer.Ordinal);
		int hats = 0, parts = 0, metal = 0, articles = 0;
		foreach (KirbyPreload.ManagedModel m in loader.Models)
		{
			Check(m.Name != null && names.Add(m.Name), what + " model name once", m.Name);
			if (m.Name == null) continue;
			bool art = m.Name.Contains("_art", StringComparison.Ordinal);
			Check(m.Article == art, what + " articles are the _art files", m.Name);
			if (m.Name.EndsWith("_hat", StringComparison.Ordinal)) hats++;
			else if (m.Name.EndsWith("_metal", StringComparison.Ordinal)) metal++;
			else if (m.Article) articles++;
			else parts++;
		}
		Check(hats == HatCodes.Length && parts == Costumes.Length * PartsCodes.Length && metal == PartsCodes.Length && articles == 24,
			what + " 25 hats, 30 parts, 5 metal, 24 articles", hats + " " + parts + " " + metal + " " + articles);
		foreach (string code in HatCodes)
			Check(names.Contains("PlKbCp" + code + "_hat"), what + " hat " + code);
		Check(names.Contains("PlKbNrCpDk") && names.Contains("PlKbCpDk_metal"), what + " DK parts and metal");
		Check(!names.Contains("PlKbCpKb_hat"), what + " Kirby has no copy hat");
	}

	static void BeforeAssets(string dir, int files)
	{
		var loader = new Rec(dir);
		var gate = new KirbyPreload.Gate();
		int evicts = 0, clears = 0;
		KirbyPreloadHooks.Creation(gate, null, true, false, false, false, loader, () => loader.Resolver.Clear());
		Check(loader.Banks.Count == 0 && loader.Natives == 0, "Kirby created before the assets cache warms no bank yet", loader.Banks.Count.ToString());
		ExpectModels(loader, "created before assets");
		Check(loader.Resolvers == 1 && loader.Resolver.Probes == files, "created before assets still probes every shape", loader.Resolver.Probes.ToString());
		var assets = new object();
		int models = loader.Models.Count, probes = loader.Resolver.Probes;
		KirbyPreloadHooks.ReplaceAssets(gate, null, () => evicts++, () => clears++);
		Check(evicts == 0 && clears == 0, "the first assets cache does not drop the models or the shapes");
		KirbyPreloadHooks.Draw(gate, assets, true, true, false, false, loader);
		var got = new HashSet<string>(loader.Banks, StringComparer.Ordinal);
		Check(got.Count == Banks.Length && !got.Contains(KirbyPreload.BaseBank), "the first effects frame warms the copy banks, not EfKbData again", got.Count.ToString());
		foreach (string stem in Banks)
			Check(got.Contains(stem), "effects frame bank " + stem);
		Check(loader.Models.Count == models && loader.Resolvers == 1 && loader.Resolver.Probes == probes, "the effects frame does not reload models or shapes");
		Check(loader.Natives == 1 && loader.Mask == KirbyPreload.FighterCopyMask, "the effects frame asks for the fighter hats");
		Hold(loader, gate, assets, "inhale after a late assets cache");
	}

	static void LeaveAndReturn(string dir)
	{
		var loader = new Rec(dir);
		var gate = new KirbyPreload.Gate();
		var assets = new object();
		int left = 0;
		Action leave = () => { left++; loader.Resolver.Clear(); };
		KirbyPreloadHooks.Creation(gate, assets, true, false, false, false, loader, leave);
		int banks = loader.Banks.Count, natives = loader.Natives;
		KirbyPreloadHooks.Creation(gate, assets, false, false, false, false, loader, leave);
		Check(left == 1, "leaving Kirby clears the resolver entries");
		int models = loader.Models.Count, resolvers = loader.Resolvers;
		KirbyPreloadHooks.Creation(gate, assets, true, true, false, false, loader, leave);
		Check(left == 1, "coming back does not clear the resolver again");
		Check(loader.Banks.Count == banks && loader.Natives == natives, "coming back to Kirby keeps the banks of this assets instance");
		Check(loader.Models.Count == models * 2 && loader.Resolvers == resolvers + 1, "coming back reloads models and shapes at creation, not on the inhale");
		Hold(loader, gate, assets, "inhale after Kirby returns");
	}

	/// <summary>
	/// The draw sees the new instance on its own, so the banks bit has to fall inside the gate. ReplaceAssets is the folder
	/// hook: it evicts the Kb/ models and the shapes, then the next draw warms the new folder.
	/// </summary>
	static void ReplaceAssets(string dir)
	{
		var loader = new Rec(dir);
		var gate = new KirbyPreload.Gate();
		var first = new object();
		int evicts = 0, clears = 0;
		KirbyPreloadHooks.Creation(gate, first, true, false, false, false, loader, () => loader.Resolver.Clear());
		int models = loader.Models.Count, resolvers = loader.Resolvers, natives = loader.Natives;
		var second = new object();
		KirbyPreloadHooks.Draw(gate, second, true, true, false, false, loader);
		Check(loader.Banks.Count == Banks.Length + 1 + Banks.Length, "a replaced assets instance reloads the copy banks", loader.Banks.Count.ToString());
		Check(Count(loader.Banks, KirbyPreload.BaseBank) == 1, "the replaced instance does not preload EfKbData again when the pass already did");
		Check(loader.Models.Count == models * 2 && loader.Resolvers == resolvers + 1, "a replaced assets instance reloads the Kb models and the shapes");
		Check(loader.Natives == natives + 1, "replacing the assets asks for the native hats again");
		KirbyPreloadHooks.ReplaceAssets(gate, second, () => evicts++, () => { clears++; loader.Resolver.Clear(); });
		Check(evicts == 1 && clears == 1, "replacing the folder evicts the Kb models and clears the resolver", evicts + " " + clears);
		int banks = loader.Banks.Count, models2 = loader.Models.Count, resolvers2 = loader.Resolvers, natives2 = loader.Natives;
		KirbyPreloadHooks.Draw(gate, second, true, true, false, false, loader);
		Check(loader.Banks.Count == banks + Banks.Length, "Invalidate makes the same instance load the banks again", loader.Banks.Count.ToString());
		Check(loader.Models.Count == models2 + models && loader.Resolvers == resolvers2 + 1, "Invalidate makes the same instance load the models and shapes again");
		Check(loader.Natives == natives2 + 1, "Invalidate asks for the native hats again");
		Hold(loader, gate, second, "inhale after the assets were replaced");
	}

	static void Mario(string dir)
	{
		var loader = new Rec(dir);
		var gate = new KirbyPreload.Gate();
		var assets = new object();
		KirbyPreloadHooks.Creation(gate, assets, false, false, true, true, loader, () => loader.Resolver.Clear());
		KirbyPreloadHooks.Draw(gate, assets, false, false, true, true, loader);
		Check(loader.Banks.Count == 0 && loader.Models.Count == 0 && loader.Resolvers == 0 && loader.Natives == 0, "Mario warms nothing");
		Check(loader.Resolver.Probes == 0, "Mario opens no resolver file");
	}

	/// <summary>Between steps, after a Kirby exists. The hit bridge is off and the call still runs. The due is taken before the result.</summary>
	static void Native()
	{
		int pre = -1, calls = 0, takes = 0;
		uint seen = 0;
		uint due = KirbyPreload.FighterCopyMask;
		bool ran = KirbyHatApply.Apply(1, ref pre, false, () => { takes++; return due; }, mask => { calls++; seen = mask; return (int)mask; }, out int rc);
		Check(ran && calls == 1 && takes == 1 && seen == KirbyPreload.FighterCopyMask && rc == (int)seen && pre == 1,
			"native hats run between steps with the hit bridge off", "calls " + calls + " rc " + rc);
		due = 0;
		ran = KirbyHatApply.Apply(1, ref pre, false, () => { takes++; return due; }, mask => { calls++; seen = mask; return (int)mask; }, out rc);
		Check(!ran && calls == 1 && takes == 2 && pre == 1, "the same slots with nothing due take the request and do not call the DLL");
		ran = KirbyHatApply.Apply(1 | (1 << 2), ref pre, false, () => { takes++; return 0u; }, mask => { calls++; return 7; }, out rc);
		Check(ran && calls == 2 && rc == 7 && pre == (1 | (1 << 2)), "a slot change asks again when nothing is newly due");
		int held = pre, takesHeld = takes, callsHeld = calls;
		ran = KirbyHatApply.Apply(0, ref pre, false, () => { takes++; return 9u; }, mask => { calls++; return 1; }, out rc);
		Check(!ran && takes == takesHeld && calls == callsHeld && pre == held, "no Kirby leaves the pending request");
		ran = KirbyHatApply.Apply(held, ref pre, true, () => { takes++; return 5u; }, mask => { calls++; return 7; }, out rc);
		Check(ran && calls == callsHeld + 1 && takes == takesHeld + 1 && rc == 7, "a new due with the same slots asks again");
		int failedPre = -1, failedCalls = 0;
		ran = KirbyHatApply.Apply(1, ref failedPre, false, () => 1u, _ => { failedCalls++; return -3; }, out rc);
		bool retry = KirbyHatApply.Apply(1, ref failedPre, false, () => 0u, _ => { failedCalls++; return 0; }, out int ignored);
		Check(ran && !retry && failedCalls == 1 && rc == -3 && failedPre == 1 && ignored == 0, "a failed native result is consumed and the next step does not retry it");
	}

	/// <summary>A hat probed missing is forgotten when Kirby leaves, so a file copied in afterwards resolves on the return.</summary>
	static void InstalledLater(string dir)
	{
		string hat = Path.Combine(dir, "Kb", KirbyCopyModels.HatFile("Dk") + ".mtbm");
		File.Delete(hat);
		try
		{
			var loader = new Rec(dir);
			var gate = new KirbyPreload.Gate();
			var assets = new object();
			KirbyPreloadHooks.Creation(gate, assets, true, false, false, false, loader, () => loader.Resolver.Clear());
			loader.Resolver.Hat(loader.Dir, SwallowTables.FtDonkey, out bool missing);
			Check(!missing, "a hat file that is absent stays unresolved");
			int probes = loader.Resolver.Probes;
			loader.Resolver.Hat(loader.Dir, SwallowTables.FtDonkey, out bool still);
			Check(!still && loader.Resolver.Probes == probes, "that miss is remembered while Kirby stays");
			KirbyPreloadHooks.Creation(gate, assets, false, false, false, false, loader, () => loader.Resolver.Clear());
			WriteMtbm(hat);
			KirbyPreloadHooks.Creation(gate, assets, true, true, false, false, loader, () => loader.Resolver.Clear());
			loader.Resolver.Hat(loader.Dir, SwallowTables.FtDonkey, out bool back);
			Check(back, "a hat installed after leaving Kirby resolves when Kirby returns");
		}
		finally
		{
			if (!File.Exists(hat))
				WriteMtbm(hat);
		}
	}

	static void Seeded(string dir, int files)
	{
		var resolver = new KirbyCopyModels.Resolver((_, _) => null);
		var model = new MtbmModel { Parent = new[] { -1 }, Meshes = Array.Empty<MtbmMesh>() };
		int n = resolver.Warm(dir, key => key == "Kb/PlKbCpDk_hat" ? model : null);
		Check(resolver.Probes == files - 1, "the DK hat shape is taken from the loaded model, not read again", resolver.Probes.ToString());
		// Warm counts entries that gained a shape, including a shared file's second slot (Popo/Nana, Bowser/Giga).
		Check(n == ResolverEntries(), "every entry still receives a shape", n + " vs " + ResolverEntries());
		int probes = resolver.Probes;
		resolver.Hat(dir, SwallowTables.FtDonkey, out bool dk);
		Check(dk && resolver.Probes == probes, "drawing the DK hat after that opens no file");
	}

	static void Mask()
	{
		uint mask = KirbyPreload.FighterCopyMask;
		Check((mask & (1u << SwallowTables.FtDonkey)) != 0, "the fighter hat mask includes Donkey Kong");
		Check((mask & (1u << SwallowTables.FtKirby)) == 0 && (mask & (1u << SwallowTables.FtNana)) == 0, "the fighter hat mask excludes Kirby and Nana");
		Check(mask != SwallowTables.CopyMask && (SwallowTables.CopyMask & (1u << SwallowTables.FtDonkey)) == 0, "the enemy CopyMask is unchanged and still excludes DK");
		uint built = 0;
		for (int k = SwallowTables.FtMario; k <= SwallowTables.FtEmblem; k++)
			if (SwallowTables.IsCopyKind(k)) built |= 1u << k;
		Check(mask == built, "the fighter hat mask is every copy kind", "0x" + mask.ToString("X"));
	}

	static void Slots()
	{
		int cpu = KirbyPreload.KirbySlotMask(4, slot => slot == 2 ? KirbyPreload.KirbyKind : SwallowTables.FtMario);
		int p2 = KirbyPreload.KirbySlotMask(4, slot => slot == 1 ? KirbyPreload.KirbyKind : -1);
		int p4 = KirbyPreload.KirbySlotMask(4, slot => slot == 3 ? KirbyPreload.KirbyKind : -1);
		int human = KirbyPreload.KirbySlotMask(4, slot => slot == 0 ? KirbyPreload.KirbyKind : SwallowTables.FtFox);
		int both = KirbyPreload.KirbySlotMask(4, slot => slot == 0 || slot == 3 ? KirbyPreload.KirbyKind : SwallowTables.FtMario);
		int none = KirbyPreload.KirbySlotMask(4, _ => SwallowTables.FtMario);
		Check(cpu == (1 << 2), "a CPU Kirby in slot 2 is a Kirby", "0x" + cpu.ToString("X"));
		Check(p2 == (1 << 1) && p4 == (1 << 3), "P2 and P4 Kirby slots count");
		Check(human == 1 && both == (1 | (1 << 3)) && none == 0, "slot 0, slot 0 with P4, and no Kirby");
	}

	/// <summary>Hat, parts and metal slots Warm walks, counting a shared file twice (Popo/Nana, Bowser/Giga Bowser).</summary>
	static int ResolverEntries()
	{
		int n = KirbyCopyModels.Resolver.Costumes.Length * KirbyCopyModels.PartsCodes.Length + KirbyCopyModels.PartsCodes.Length;
		for (int k = 0; k < 33; k++)
			if (KirbyCopyModels.HatCode(k) != null) n++;
		return n;
	}

	static HashSet<string> ResolverNames()
	{
		var names = new HashSet<string>(StringComparer.Ordinal);
		for (int k = 0; k < 33; k++)
		{
			string code = KirbyCopyModels.HatCode(k);
			if (code != null) names.Add(KirbyCopyModels.HatFile(code));
		}
		foreach (string costume in KirbyCopyModels.Resolver.Costumes)
			foreach (string code in KirbyCopyModels.PartsCodes)
				names.Add(KirbyCopyModels.PartsFile(costume, code));
		foreach (string code in KirbyCopyModels.PartsCodes)
			names.Add(KirbyCopyModels.MetalFile(code));
		return names;
	}

	static void WriteMtbm(string path)
	{
		using var f = File.Create(path);
		using var w = new BinaryWriter(f);
		w.Write(MtbmModel.Magic);
		w.Write(1u);
		w.Write(84u);
		w.Write(1);
		w.Write(0);
		w.Write(0);
		w.Write(0);
		w.Write(0);
		w.Write(-1);
		w.Write(new byte[108]);
	}

	static int Count(List<string> list, string stem)
	{
		int n = 0;
		foreach (string s in list)
			if (s == stem) n++;
		return n;
	}

	sealed class Rec : KirbyPreload.ILoader
	{
		public readonly List<string> Banks = new();
		public readonly List<KirbyPreload.ManagedModel> Models = new();
		public int Resolvers, Natives;
		public uint Mask;
		public readonly string Dir;
		public readonly KirbyCopyModels.Resolver Resolver;
		public KirbyPreload.Gate Gate;
		public object Assets;

		public Rec(string dir)
		{
			Dir = dir;
			Resolver = new KirbyCopyModels.Resolver((_, _) => null);
		}

		public void LoadBank(string stem) => Banks.Add(stem);
		public void LoadModel(KirbyPreload.ManagedModel model) => Models.Add(model);
		public void WarmResolvers()
		{
			Resolvers++;
			Resolver.Warm(Dir, null);
		}
		public void LoadNativeHats(uint mask) { Natives++; Mask = mask; }
	}
}
