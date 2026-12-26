// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Players;
using CpuBridge;
using TMain = Terraria.Main;

// cpu-enemies phase 1, the OFF equivalence on the REAL hit bridge (suite cpubridge).
//
// HitBridge.cs and HitBridgeDummies.cs, with every file they call that does not need Terraria's internals, are compiled as they ship. What
// they call outside that (Terraria's NPC / Player / Projectile and its hooks, the mod classes that need them, the engine DLL's exports) is
// substituted by recorders (CpuBridgeTerraria.cs, CpuBridgeMod.cs, and the delegates injected below): every call lands in ONE journal with its
// parameters, in order. The scenarios drive the same entry points the game calls (AfterEngineStep, OnHurtAttempt, PostUpdateNpcs, FlushTick)
// for strikes of every owner (local, human, CPU, lab rival; fighter and item capsules; grabs, detection, sleep, sub-fighter) and for every
// incoming source (an enemy, a projectile of each origin, tiles, lava) against the local fighter and the dummies.
//
// The golden file is the journal of the BASE sources (before the option existed), made by the same driver (cpubridge_golden.py). With the
// option OFF -- no capture, an explicit false, or a mode that is not Terrasmash -- the journal of the new sources must be that file, byte
// for byte: same calls, same parameters, same order, same draws. ON is checked by what the real code did (OnChecks).
static class CpuBridgeTests
{
	static int _checks, _failed;
	static uint _actSeq = 1000;

	static void Check(bool ok, string name, string detail = null)
	{
		_checks++;
		if (!ok)
		{
			_failed++;
			Console.WriteLine("FAIL " + name + (detail == null ? "" : ": " + detail));
		}
	}

	static int Main(string[] args)
	{
		if (args.Length >= 2 && args[0] == "--journal")
		{
			Console.Out.Write(RunVariant(args[1]));
			return 0;
		}
		return Orchestrate(args);
	}

	// ------------------------------------------------------------------------------------------------ orchestration
	// Every variant runs in a fresh process: the bridge keeps static state (sequence numbers, logged-once sets) that a second run in the same
	// process would not start from.

	static string Child(string variant)
	{
		string self = Environment.ProcessPath;
		string arguments = "--journal " + variant;
		if (Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
			arguments = "\"" + Environment.GetCommandLineArgs()[0] + "\" " + arguments;
		var info = new ProcessStartInfo(self, arguments) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
		using Process proc = Process.Start(info);
		string text = proc.StandardOutput.ReadToEnd();
		proc.WaitForExit();
		return proc.ExitCode == 0 ? text : "CHILD EXIT " + proc.ExitCode + "\n" + text;
	}

	static string Golden()
	{
		using Stream stream = typeof(CpuBridgeTests).Assembly.GetManifestResourceStream("cpubridge_base_journal.txt");
		if (stream == null)
			return null;
		using var reader = new StreamReader(stream);
		return reader.ReadToEnd().Replace("\r\n", "\n");
	}

	static void Diff(string name, string want, string got)
	{
		string[] a = want.Split('\n'), b = got.Split('\n');
		int i = 0;
		while (i < a.Length && i < b.Length && a[i] == b[i])
			i++;
		var sb = new StringBuilder();
		sb.Append("first difference at line " + (i + 1) + " of " + a.Length + "/" + b.Length + "\n");
		for (int k = Math.Max(0, i - 3); k < Math.Min(Math.Max(a.Length, b.Length), i + 4); k++)
		{
			if (k < a.Length)
				sb.Append("  want " + (k + 1) + ": " + a[k] + "\n");
			if (k < b.Length)
				sb.Append("  got  " + (k + 1) + ": " + b[k] + "\n");
		}
		Console.WriteLine("FAIL " + name + "\n" + sb);
	}

	static int Orchestrate(string[] args)
	{
#if BASE
		string journal = Child("base");
		if (args.Length >= 2 && args[0] == "--write")
		{
			File.WriteAllText(args[1], journal.Replace("\r\n", "\n"), new UTF8Encoding(false));
			Console.WriteLine("CPUBRIDGE BASE JOURNAL " + journal.Split('\n').Length + " lines written to " + args[1]);
			return 0;
		}
		Console.WriteLine(journal);
		return 0;
#else
		string golden = Golden();
		Check(golden != null && golden.Length > 1000, "the base journal is embedded (tools/damage/fixtures/cpubridge_base_journal.txt)");
		string again = Child("none");
		foreach (string variant in new[] { "none", "false", "mode" })
		{
			string got = variant == "none" ? again : Child(variant);
			bool same = golden != null && got == golden;
			Check(same, "OFF (" + variant + ") reproduces the base journal call for call");
			if (!same && golden != null)
				Diff("OFF (" + variant + ")", golden, got);
		}
		Check(Child("none") == again, "the harness is deterministic: two OFF runs give one journal");
		string on = Child("on");
		Check(on != golden, "ON changes the journal (the option does something)");
		OnChecks(on, golden);
		DyingProjectile();
		Console.WriteLine($"CPUBRIDGE TESTS {_checks - _failed}/{_checks}, failures {_failed}");
		return _failed == 0 ? 0 : 1;
#endif
	}

	// ------------------------------------------------------------------------------------------------ the native seams (injected)
	// The bridge reaches the engine DLL through private delegates that TryBind fills. The suite fills them with these.

	static class Fake
	{
		const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
		public static readonly List<MtbHitbox>[] Boxes = { new(), new(), new(), new() };
		public static readonly List<MtbHitbox> ItemBoxes = new();
		public static readonly List<MtbItemState> Items = new();
		/// <summary>When 0 or more, a list read returns only that many items: an incomplete read.</summary>
		public static int ItemReadCut = -1;

		public static void Clear()
		{
			foreach (List<MtbHitbox> l in Boxes)
				l.Clear();
			ItemBoxes.Clear();
			Items.Clear();
			ItemReadCut = -1;
		}

		static void SetField(Type t, string name, object value) => t.GetField(name, S).SetValue(null, value);

		static void SetAuto(Type t, string name, object value) => t.GetField("<" + name + ">k__BackingField", S).SetValue(null, value);

		static Delegate Bind(Type owner, string field, string method)
			=> Delegate.CreateDelegate(owner.GetField(field, S).FieldType, typeof(Fake).GetMethod(method, S));

		public static void Install()
		{
			const string path = "fake-melee_core.dll";
			SetField(typeof(MeleeCore), "_handle", (IntPtr)1);
			SetAuto(typeof(MeleeCore), "LoadedPath", path);
			SetField(typeof(MeleeCore), "_readItems", Bind(typeof(MeleeCore), "_readItems", nameof(ReadItems)));
			SetField(typeof(HitBridgeNative), "_readHb", Bind(typeof(HitBridgeNative), "_readHb", nameof(ReadHb)));
			SetField(typeof(HitBridgeNative), "_readItemHb", Bind(typeof(HitBridgeNative), "_readItemHb", nameof(ReadItemHb)));
			SetField(typeof(HitBridgeNative), "_apply", Bind(typeof(HitBridgeNative), "_apply", nameof(Apply)));
			SetField(typeof(HitBridgeNative), "_stats", Bind(typeof(HitBridgeNative), "_stats", nameof(Stats)));
			SetField(typeof(HitBridgeNative), "_boundPath", path);
			SetAuto(typeof(HitBridgeNative), "Available", true);
			SetAuto(typeof(HitBridgeNative), "ShieldOnlyAvailable", true);
			SetField(typeof(HitBridgeVictimNative), "_stats", Bind(typeof(HitBridgeVictimNative), "_stats", nameof(StatsSlot)));
			SetField(typeof(HitBridgeVictimNative), "_boundPath", path);
			SetField(typeof(ContactSeamNative), "_notify", Bind(typeof(ContactSeamNative), "_notify", nameof(Notify)));
			SetField(typeof(ContactSeamNative), "_stats", Bind(typeof(ContactSeamNative), "_stats", nameof(ContactStats)));
			SetField(typeof(ContactSeamNative), "_slots", Bind(typeof(ContactSeamNative), "_slots", nameof(Slots)));
			SetField(typeof(ContactSeamNative), "_boundPath", path);
			SetAuto(typeof(ContactSeamNative), "Available", true);
			SetAuto(typeof(ContactSeamNative), "DetectAvailable", true);
		}

		static int ReadHb(int slot, MtbHitbox[] buf, int cap)
		{
			List<MtbHitbox> list = (uint)slot < (uint)Boxes.Length ? Boxes[slot] : null;
			if (list == null)
				return 0;
			for (int i = 0; i < list.Count && i < cap && i < buf.Length; i++)
				buf[i] = list[i];
			return list.Count;
		}

		static int ReadItemHb(uint uid, MtbHitbox[] buf, int cap)
		{
			int n = 0;
			foreach (MtbHitbox h in ItemBoxes)
			{
				if (uid != HitBridgeNative.AllItems && h.ItemUid != uid)
					continue;
				if (n < cap && n < buf.Length)
					buf[n] = h;
				n++;
			}
			return n;
		}

		static int ReadItems(MtbItemState[] items, int cap)
		{
			if (items == null || cap <= 0)
				return Items.Count;
			int n = Math.Min(Math.Min(Items.Count, cap), items.Length);
			if (ItemReadCut >= 0)
				n = Math.Min(n, ItemReadCut);
			for (int i = 0; i < n; i++)
				items[i] = Items[i];
			return n;
		}

		static int Apply(ref MtbIncomingHit hit) => 0;

		static int Stats(ref MtbHitStats st) => 0;

		static int StatsSlot(int slot, ref MtbHitStats st)
		{
			uint q = (uint)slot < (uint)HitEffectSources.Queued.Length ? HitEffectSources.Queued[slot] : 0;
			st.Queued = q;
			st.Applied = q;
			return 0;
		}

		static int Notify(ref MtbContact c)
		{
			Journal.Add("notify attacker=" + c.AttackerSlot + " owner=" + c.OwnerKind + " uid=" + c.ItemUid + " hitbox=" + c.HitboxIndex + " group=" + c.Group
				+ " act=" + c.Activation + " dmg=" + Journal.F(c.Damage) + " action=" + c.ActionState + " victim=" + c.VictimKind + "/" + c.VictimIndex + "/" + c.VictimGen
				+ " frame=" + c.ApplyFrame + " seq=" + c.Seq + " flags=" + c.Flags);
			return 0;
		}

		static int ContactStats(ref MtbContactStats st) => 0;

		static int Slots(uint mask)
		{
			Journal.Add("set_contact_slots mask=" + mask);
			return 0;
		}
	}

	// ------------------------------------------------------------------------------------------------ the world

	const uint Body = HitBridgeNative.HbFighters | HitBridgeNative.HbAerial | HitBridgeNative.HbGrounded;

	static MtbFighterState Alive(float x, float y, uint frame = 100)
		=> new MtbFighterState { Magic = 1, Exists = 1, FighterKind = 1, ActionState = 20, PosX = x, PosY = y, Frame = frame, ShieldHealth = 50f };

	static EngineSession NewSession(bool human2, bool cpu2, bool rival3)
	{
		var s = new EngineSession { Spawns = 1, State = Alive(-25, 0) };
		if (human2)
		{
			s.Live[1] = true;
			s.Human[1] = true;
			s.OtherStates[1] = Alive(100, 0);
		}
		if (cpu2)
		{
			s.Live[2] = true;
			s.Dummy[2] = true;
			s.OtherStates[2] = Alive(200, 0);
		}
		if (rival3)
		{
			s.Live[3] = true;   // the lab rival: in the match, neither a human nor a planned dummy
			s.OtherStates[3] = Alive(300, 0);
		}
		return s;
	}

	/// <summary>A fresh world for one scenario: the bridge's tables, the Terraria arrays, the substitutes and the native seams all start empty.</summary>
	static EngineSession Begin(string name, bool human2 = true, bool cpu2 = true, bool rival3 = true)
	{
		Journal.Add("## " + name);
		HitBridge.Reset();
		TMain.ClearWorld();
		NpcGrab.Held.Clear();
		DeflectFacts.ProjectileNpcTypes.Clear();
		Array.Clear(NPCID.Sets.IsTownPet);
		Array.Clear(NPCID.Sets.IsTownChild);
		Array.Clear(NPCID.Sets.IsTownSlime);
		Array.Clear(NPCID.Sets.ActsLikeTownNPC);
		Array.Clear(HitEffectSources.Queued);
		Fake.Clear();
		CheatsConfig.Immune = false;
		MeleeCore.HiddenMask = 0;
		EngineSession s = NewSession(human2, cpu2, rival3);
		EngineDriver.Session = s;
		Player p = TMain.LocalPlayer;
		p.active = true;
		p.dead = false;
		p.position = new Vector2(-80, 958);
		p.width = 20;
		p.height = 42;
		p.GetModPlayer<MeleePlayer>().MeleeModeActive = true;
		return s;
	}

	static string Rej()
	{
		int[] r = InteractionPolicyHost.Rejections;
		return r[0] + "," + r[1] + "," + r[2] + "," + r[3] + "," + r[4] + "," + r[5];
	}

	static void Dump()
		=> Journal.Add("state strikes=" + HitBridge.Strikes + " queued=" + HitBridge.Queued + " refused=" + HitBridge.Refused + " shield=" + HitBridge.ShieldBlocked
			+ " offers=" + HitBridgeDummies.ContactOffers + "/" + HitBridgeDummies.ProjectileOffers + "/" + HitBridgeDummies.TileOffers + "/" + HitBridgeDummies.LavaOffers
			+ " candidates=" + HitBridge.Victims.CandidateCount + " rej=" + Rej());

	/// <summary>One engine step as the game runs it: the capsules of this step strike, then the state.</summary>
	static void Step(EngineSession s, uint frame)
	{
		s.State.Frame = frame;
		HitBridge.AfterEngineStep(TMain.LocalPlayer, s);
		Dump();
	}

	/// <summary>One Terraria tick: the enemies' swings advance, the tick's hits are flushed to the engine, then the engine step.</summary>
	static void Tick(EngineSession s, uint frame)
	{
		HitBridge.PostUpdateNpcs();
		HitBridge.FlushTick();
		Step(s, frame);
	}

	static MtbHitbox Box(int slot, float damage = 12f, uint flags = Body, uint group = 1, uint act = 1, uint element = 0, float x = 50f, float y = 20f,
		int ownerKind = HitBridgeNative.OwnerFighter, uint uid = 0, int index = 0)
		=> new MtbHitbox
		{
			Size = 128, OwnerKind = ownerKind, OwnerSlot = slot, ItemUid = uid, Index = index, Group = group, Activation = act, Damage = damage, Radius = 6f,
			KbAngle = 45, KbGrowth = 100, SetKb = 0, BaseKb = 30, Element = element, Flags = flags, PosX = x, PosY = y, PrevX = x - 2f, PrevY = y,
			NpcKb = 3f, AttackId = 7, AttackInstance = 1, Frame = 100,
		};

	/// <summary>The enemies a capsule at (50, 20) overlaps: one of each kind the bridge tells apart.</summary>
	static void SpawnCitizens()
	{
		Vector2 at = EngineDriver.UnitsToWorld(50f, 20f);
		void Put(int i, int type, Action<NPC> set = null)
		{
			NPC n = TMain.npc[i];
			n.active = true;
			n.type = type;
			n.life = n.lifeMax = 100000;
			n.damage = 20;
			n.width = 20;
			n.height = 40;
			n.position = new Vector2(at.X - 10f, at.Y - 20f);
			set?.Invoke(n);
		}
		Put(10, 1);                                          // an ordinary enemy
		Put(11, 4, n => { n.boss = true; n.life = n.lifeMax = 200000; });      // a boss
		Put(12, 17, n => n.townNPC = true);                  // a town NPC
		Put(13, 18, n => n.friendly = true);                 // a friendly
		Put(14, 19, n => n.dontTakeDamage = true);           // takes no damage
		Put(15, 20, n => n.immortal = true);                 // immortal
		NPCID.Sets.IsTownPet[637] = true;
		Put(16, 637);                                        // a town pet
		NPCID.Sets.IsTownSlime[138] = true;
		Put(17, 138);                                        // a town slime
		NPCID.Sets.IsTownChild[38] = true;
		Put(18, 38);                                         // a town child
		NPCID.Sets.ActsLikeTownNPC[441] = true;
		Put(19, 441);                                        // acts like a town NPC
		Put(20, 21);                                         // held by a grab
		NpcGrab.Held.Add(20);
	}

	static void AllOwners(Func<int, MtbHitbox> make, uint frameOffset = 0)
	{
		for (int slot = 0; slot < 4; slot++)
			Fake.Boxes[slot].Add(make(slot));
	}

	// ------------------------------------------------------------------------------------------------ the variants

	static string RunVariant(string variant)
	{
		Journal.Clear();
		Fake.Install();
		HitBridgeConfig cfg = HitBridgeConfig.Instance;
		cfg.LogHits = true;
		TMain.expertMode = true;   // the incoming difficulty scale then separates the human curve from the plain one in every Percent
#if !BASE
		switch (variant)
		{
			case "none": CpuEnemySession.Clear(); break;
			case "false": CpuEnemySession.Capture(false, true); break;
			case "mode": CpuEnemySession.Capture(true, false); break;
			case "on": CpuEnemySession.Capture(true, true); break;
			default: throw new ArgumentException(variant);
		}
#endif
		StrikeFighters();
		StrikeSpecial();
		StrikeItems();
		IncomingLocal();
		IncomingDummies();
		Hazards();
		ShieldAndCheats();
		var sb = new StringBuilder();
		foreach (string line in Journal.Lines)
			sb.Append(line).Append('\n');
		return sb.ToString();
	}

	// ------------------------------------------------------------------------------------------------ direction A: the strike

	static void StrikeFighters()
	{
		// the ordinary capsule of every owner against every kind of enemy; the second step is a new activation of the same groups
		EngineSession s = Begin("strike: body capsule of each owner");
		SpawnCitizens();
		AllOwners(slot => Box(slot));
		Step(s, 101);
		for (int slot = 0; slot < 4; slot++)
			Fake.Boxes[slot][0] = Box(slot, act: 2, damage: 18f);
		Step(s, 102);
		// the same capsules again with no new activation: nobody is struck twice
		Step(s, 103);
		// a group the hit set does not know yet, with a different element (fire) and then a hit of 0.4 % that rounds to nothing
		for (int slot = 0; slot < 4; slot++)
			Fake.Boxes[slot][0] = Box(slot, group: 2, act: 3, element: NpcHitEffects.ElementFire);
		Step(s, 104);
		for (int slot = 0; slot < 4; slot++)
			Fake.Boxes[slot][0] = Box(slot, group: 3, act: 4, damage: 0.4f);
		Step(s, 105);

		// a capsule the bridge did not read from a planned slot (the star Kirby spits, d2c-swallow): StrikeWith runs TryStrike's own gate
		s = Begin("strike: a capsule handed to StrikeWith");
		SpawnCitizens();
		for (int slot = 0; slot < 4; slot++)
		{
			MtbHitbox star = Box(slot, group: 9, act: 40);
			HitBridge.StrikeWith(TMain.LocalPlayer, s, in star, HitBridgeConfig.Instance);
		}
		Dump();

		// only humans in the match (no CPU, no rival)
		s = Begin("strike: humans only", human2: true, cpu2: false, rival3: false);
		SpawnCitizens();
		AllOwners(slot => Box(slot));
		Step(s, 101);

		// two CPUs
		s = Begin("strike: two CPUs", human2: false, cpu2: true, rival3: false);
		s.Live[1] = true;
		s.Dummy[1] = true;
		s.OtherStates[1] = Alive(100, 0);
		SpawnCitizens();
		AllOwners(slot => Box(slot));
		Step(s, 101);
	}

	static void StrikeSpecial()
	{
		// catches, detection capsules, status-only elements, a thrown capsule, a sub-fighter's capsule and a grab-only capsule, per owner
		EngineSession s = Begin("strike: catch, detection, sleep, thrown, sub, grab-only");
		SpawnCitizens();
		uint[] kinds =
		{
			Body | HitBridgeNative.HbCatch,
			Body | HitBridgeNative.HbInert,
			Body | HitBridgeNative.HbThrown,
			Body | HitBridgeNative.HbSub,
			Body | HitBridgeNative.HbGrabOnly,
			Body | HitBridgeNative.HbCatch | HitBridgeNative.HbSub,
		};
		uint frame = 100;
		for (int k = 0; k < kinds.Length; k++)
		{
			for (int slot = 0; slot < 4; slot++)
				Fake.Boxes[slot].Clear();
			for (int slot = 0; slot < 4; slot++)
			{
				float damage = (kinds[k] & HitBridgeNative.HbInert) != 0 ? 0f : 12f;
				Fake.Boxes[slot].Add(Box(slot, damage: damage, flags: kinds[k], group: (uint)(k + 1), act: (uint)(10 + k)));
			}
			Step(s, ++frame);
		}
		for (int slot = 0; slot < 4; slot++)
			Fake.Boxes[slot].Clear();
		// sleep (status only), and a detection capsule next to a strike capsule of the same owner
		for (int slot = 0; slot < 4; slot++)
			Fake.Boxes[slot].Add(Box(slot, damage: 0f, element: 7, group: 5, act: 20));
		Step(s, ++frame);
		for (int slot = 0; slot < 4; slot++)
		{
			Fake.Boxes[slot].Clear();
			Fake.Boxes[slot].Add(Box(slot, group: 6, act: 21, index: 0));
			Fake.Boxes[slot].Add(Box(slot, damage: 0f, flags: Body | HitBridgeNative.HbInert, group: 7, act: 21, index: 1));
		}
		Step(s, ++frame);
		// a ground-element capsule (Donkey Kong's side-B) buries a grounded enemy: only a human's
		for (int slot = 0; slot < 4; slot++)
		{
			Fake.Boxes[slot].Clear();
			Fake.Boxes[slot].Add(Box(slot, group: 8, act: 22, element: SwallowPolicy.ElementGround));
		}
		Step(s, ++frame);
	}

	static void StrikeItems()
	{
		EngineSession s = Begin("strike: item capsules and their provenance");
		SpawnCitizens();
		const uint human = 910, cpu = 920, rival = 930, mixed = 940, cut = 950, fresh = 960;
		void Items(int ownerHuman, int ownerCpu, int ownerRival, int ownerMixed)
		{
			Fake.Items.Clear();
			Fake.ItemBoxes.Clear();
			void Add(uint uid, int owner)
			{
				Fake.Items.Add(new MtbItemState { Uid = uid, Kind = 3, OwnerSlot = owner });
				Fake.ItemBoxes.Add(Box(owner, ownerKind: HitBridgeNative.OwnerItem, uid: uid, group: 1, act: ++_actSeq));
			}
			Add(human, ownerHuman);
			Add(cpu, ownerCpu);
			Add(rival, ownerRival);
			Add(mixed, ownerMixed);
		}
		// the owners as the engine reads them: a human (slot 1), a CPU (2), the rival (3); then the items are released (-1)
		Items(1, 2, 3, 2); Step(s, 101);
		Items(-1, -1, -1, 3); Step(s, 102);
		Items(-1, -1, -1, -1); Step(s, 103);
		// an item that was a human's, caught by the CPU, then released
		Items(0, 2, 3, -1); Step(s, 104);
		Items(-1, -1, -1, -1); Step(s, 105);

		// a read that cannot see everything: the items first seen right after it are unproven
		s = Begin("strike: items after a cut read");
		SpawnCitizens();
		Items(1, 2, 3, 2); Step(s, 101);
		Fake.ItemReadCut = 1;
		Items(-1, -1, -1, -1); Step(s, 102);
		Fake.ItemReadCut = -1;
		Items(-1, -1, -1, -1); Step(s, 103);
		Fake.Items.Add(new MtbItemState { Uid = fresh, Kind = 3, OwnerSlot = -1 });
		Fake.ItemBoxes.Add(Box(-1, ownerKind: HitBridgeNative.OwnerItem, uid: fresh, group: 1, act: ++_actSeq));
		Step(s, 104);
		Fake.ItemReadCut = 0;
		Items(-1, -1, -1, -1); Step(s, 105);
		Fake.ItemReadCut = -1;
		Items(-1, -1, -1, -1); Step(s, 106);

		// only humans in the match: every item strikes as before (N7), ownerless ones too
		s = Begin("strike: items, humans only", human2: true, cpu2: false, rival3: false);
		SpawnCitizens();
		Items(1, 0, -1, -1); Step(s, 101);
		Items(-1, -1, -1, -1); Step(s, 102);
		_ = cut;

		// a port that changes hands: the CPU's article, released after slot 2 became a human, is not that CPU's any more
		s = Begin("strike: an article of a recycled port");
		SpawnCitizens();
		const uint port = 970;
		void Port(int owner)
		{
			Fake.Items.Clear();
			Fake.ItemBoxes.Clear();
			Fake.Items.Add(new MtbItemState { Uid = port, Kind = 3, OwnerSlot = owner });
			Fake.ItemBoxes.Add(Box(owner, ownerKind: HitBridgeNative.OwnerItem, uid: port, group: 1, act: ++_actSeq));
		}
		Port(2); Step(s, 101);
		Port(-1); Step(s, 102);
		s.Dummy[2] = false;
		s.Human[2] = true;
		Port(-1); Step(s, 103);
		Port(-1); Step(s, 104);
	}

	// ------------------------------------------------------------------------------------------------ direction B: what Terraria does to the fighters

	static NPC Hostile(int i, int type, float x, float y, int w = 30, int h = 30, int damage = 40, Action<NPC> set = null)
	{
		NPC n = TMain.npc[i];
		n.active = true;
		n.type = type;
		n.life = n.lifeMax = 100;
		n.damage = damage;
		n.width = w;
		n.height = h;
		n.position = new Vector2(x, y);
		set?.Invoke(n);
		return n;
	}

	static Projectile Shot(int i, InteractionPolicy.Origin origin, float x, float y, int damage = 25, bool trap = false, int type = 100)
	{
		Projectile pr = TMain.projectile[i];
		pr.active = true;
		pr.hostile = true;
		pr.type = type;
		pr.damage = damage;
		pr.width = 16;
		pr.height = 16;
		pr.position = new Vector2(x, y);
		pr.trap = trap;
		pr.penetrate = 1;
		HitBridgeProjectile g = pr.GetGlobalProjectile<HitBridgeProjectile>();
		g.Serial = (uint)(700 + i);
		g.Origin = origin;
		return pr;
	}

	/// <summary>
	/// Parent process only. A child journal must stay the golden file, so this is not inside RunVariant. A hostile trap projectile that
	/// dies on a body is offered once; the same identity is spent; a friendly one and a dedicated server are not.
	/// </summary>
	static void DyingProjectile()
	{
		Fake.Install();
		CpuEnemySession.Capture(true, true);
		EngineSession s = Begin("dying projectile");
		s.State.Frame = 100;
		Vector2 b1 = EngineDriver.UnitsToWorld(100f, 0f);
		Projectile pr = Shot(60, InteractionPolicy.Origin.Environment, b1.X - 8f, b1.Y - 30f, 25, trap: true);
		int offers = HitBridgeDummies.ProjectileOffers;
		new HitBridgeDyingProjectile().OnKill(pr, 0);
		Check(HitBridgeDummies.ProjectileOffers == offers + 1, "a dying hostile projectile is offered once", "offers " + HitBridgeDummies.ProjectileOffers);
		new HitBridgeDyingProjectile().OnKill(pr, 0);
		Check(HitBridgeDummies.ProjectileOffers == offers + 1, "the same dying projectile is not offered twice", "offers " + HitBridgeDummies.ProjectileOffers);
		pr.hostile = false;
		new HitBridgeDyingProjectile().OnKill(pr, 0);
		Check(HitBridgeDummies.ProjectileOffers == offers + 1, "a friendly dying projectile is not offered", "offers " + HitBridgeDummies.ProjectileOffers);
		Projectile other = Shot(61, InteractionPolicy.Origin.Environment, b1.X - 8f, b1.Y - 30f, 25, trap: true);
		TMain.dedServ = true;
		new HitBridgeDyingProjectile().OnKill(other, 0);
		Check(HitBridgeDummies.ProjectileOffers == offers + 1, "a dedicated server does not offer a dying projectile", "offers " + HitBridgeDummies.ProjectileOffers);
		TMain.dedServ = false;
		new HitBridgeDyingProjectile().OnKill(other, 0);
		Check(HitBridgeDummies.ProjectileOffers == offers + 2, "a different dying projectile is offered once", "offers " + HitBridgeDummies.ProjectileOffers);
		new HitBridgeDyingProjectile().OnKill(other, 0);
		Check(HitBridgeDummies.ProjectileOffers == offers + 2, "that second projectile is not offered again", "offers " + HitBridgeDummies.ProjectileOffers);
	}

	static void IncomingLocal()
	{
		// the local fighter (slot 0) takes an enemy, each kind of projectile, the tiles and the lava: OnHurtAttempt -> OfferTo -> the arbiter -> FlushTick
		EngineSession s = Begin("incoming: the local fighter");
		Player p = TMain.LocalPlayer;
		NPC enemy = Hostile(10, 1, -90f, 958f);
		NPC boss = Hostile(11, 4, -90f, 958f, 60, 60, 90, n => n.boss = true);
		HitBridge.OnHurtAttempt(p, new PlayerDeathReason(enemy), 0, 40, 1, 4.5f);
		HitBridge.OnHurtAttempt(p, new PlayerDeathReason(boss), 0, 90, -1, 6f);
		Tick(s, 101);
		for (uint f = 102; f < 112; f++)
			Tick(s, f);
		var origins = new[] { InteractionPolicy.Origin.Npc, InteractionPolicy.Origin.Terrarian, InteractionPolicy.Origin.Environment, InteractionPolicy.Origin.Unknown };
		for (int k = 0; k < origins.Length; k++)
		{
			Projectile pr = Shot(20 + k, origins[k], -85f, 960f, 25 + k, trap: origins[k] == InteractionPolicy.Origin.Environment);
			HitBridge.OnHurtAttempt(p, new PlayerDeathReason(pr), 0, 25 + k, 1, 3f);
			Tick(s, 120 + (uint)k * 40);
			for (uint f = 1; f < 40; f += 8)
				Tick(s, 120 + (uint)k * 40 + f);
		}
		HitBridge.OnHurtAttempt(p, new PlayerDeathReason(null), ImmunityCooldownID.TileContactDamage, 12, 0, 0f);
		Tick(s, 300);
		HitBridge.OnHurtAttempt(p, new PlayerDeathReason(null), ImmunityCooldownID.Lava, 12, 0, 0f);
		Tick(s, 340);
		HitBridge.OnHurtAttempt(p, new PlayerDeathReason(null), 99, 12, 0, 0f);   // a source the bridge does not map
		Tick(s, 380);
	}

	static void IncomingDummies()
	{
		// the enemies' swings against the three bodies: PostUpdateNpcs advances them, FlushTick offers the contacts of the Active window
		EngineSession s = Begin("incoming dummies: enemy contact");
		Vector2 b1 = EngineDriver.UnitsToWorld(100f, 0f), b2 = EngineDriver.UnitsToWorld(200f, 0f), b3 = EngineDriver.UnitsToWorld(300f, 0f);
		Hostile(10, 1, b1.X - 15f, b1.Y - 40f);
		Hostile(11, 2, b2.X - 15f, b2.Y - 40f);
		Hostile(12, 3, b3.X - 15f, b3.Y - 40f);
		Hostile(13, 4, b2.X - 15f, b2.Y - 40f, 40, 40, 80, n => n.boss = true);     // a boss on the CPU too
		Hostile(14, 5, b2.X - 15f, b2.Y - 40f, 30, 30, 15, n => n.friendly = true);  // a friendly one: never
		for (uint f = 101; f <= 150; f++)
			Tick(s, f);

		// projectiles of each origin on each body
		s = Begin("incoming dummies: projectiles");
		var origins = new[] { InteractionPolicy.Origin.Npc, InteractionPolicy.Origin.Terrarian, InteractionPolicy.Origin.Environment, InteractionPolicy.Origin.Unknown };
		Vector2[] bodies = { b1, b2, b3 };
		int id = 30;
		for (int body = 0; body < 3; body++)
			for (int k = 0; k < origins.Length; k++)
				Shot(id++, origins[k], bodies[body].X - 8f, bodies[body].Y - 30f, 20 + k, trap: origins[k] == InteractionPolicy.Origin.Environment, type: 200 + k);
		for (uint f = 101; f <= 112; f++)
			Tick(s, f);
		// a stream: a projectile that keeps penetrating hits the same body again
		s = Begin("incoming dummies: a stream");
		Projectile stream = Shot(40, InteractionPolicy.Origin.Npc, b2.X - 8f, b2.Y - 30f, 18, type: ProjectileID.Flames);
		stream.penetrate = -1;
		stream.aiStyle = 23;
		Projectile beam = Shot(41, InteractionPolicy.Origin.Npc, b1.X - 8f, b1.Y - 30f, 18, type: ProjectileID.EyeFire);
		beam.penetrate = -1;
		// a trap's stream reaches both bodies; it re-hits a human but not a CPU (the continuous flag is the body's rule)
		Projectile trapA = Shot(42, InteractionPolicy.Origin.Environment, b1.X - 8f, b1.Y - 30f, 18, trap: true, type: ProjectileID.Flames);
		trapA.penetrate = -1;
		trapA.aiStyle = 23;
		Projectile trapB = Shot(43, InteractionPolicy.Origin.Environment, b2.X - 8f, b2.Y - 30f, 18, trap: true, type: ProjectileID.Flames);
		trapB.penetrate = -1;
		trapB.aiStyle = 23;
		for (uint f = 101; f <= 200; f += 3)
			Tick(s, f);

		// a hook that refuses the hit: the bridge honours it for every body
		s = Begin("incoming dummies: a hook that vetoes");
		Hostile(10, 1, b1.X - 15f, b1.Y - 40f);
		Hostile(11, 2, b2.X - 15f, b2.Y - 40f);
		Shot(30, InteractionPolicy.Origin.Npc, b1.X - 8f, b1.Y - 30f);
		Shot(31, InteractionPolicy.Origin.Npc, b2.X - 8f, b2.Y - 30f);
		Terraria.ModLoader.Hooks.VetoNpc = true;
		Terraria.ModLoader.Hooks.VetoProjectile = true;
		for (uint f = 101; f <= 130; f++)
			Tick(s, f);
		Terraria.ModLoader.Hooks.Reset();
	}

	static void Hazards()
	{
		// tiles and lava on the three bodies, twice, a window apart: the environment reaches every fighter, with or without the option
		HitBridgeConfig cfg = HitBridgeConfig.Instance;
		bool lava = cfg.LavaAsHit;
		cfg.LavaAsHit = true;
		EngineSession s = Begin("hazards: tiles");
		TileID.Sets.TouchDamageImmediate[48] = 20;
		Collision.Tile = new Collision.HurtTile { type = 48 };
		for (uint f = 101; f <= 160; f += 6)
			Tick(s, f);
		s = Begin("hazards: lava");
		Collision.Lava = true;
		for (uint f = 101; f <= 200; f += 7)
			Tick(s, f);
		s = Begin("hazards: tiles and lava together (a second source inside the first one's window)");
		TileID.Sets.TouchDamageImmediate[48] = 20;
		Collision.Tile = new Collision.HurtTile { type = 48 };
		Collision.Lava = true;
		for (uint f = 101; f <= 140; f += 2)
			Tick(s, f);
		cfg.LavaAsHit = lava;
	}

	static void ShieldAndCheats()
	{
		// a raised shield on the CPU and on the human: Terraria's hits do (not) reach them
		EngineSession s = Begin("shield: raised on slots 1 and 2");
		Vector2 b1 = EngineDriver.UnitsToWorld(100f, 0f), b2 = EngineDriver.UnitsToWorld(200f, 0f);
		s.OtherStates[1].ActionState = ShieldRule.Guard;
		s.OtherStates[2].ActionState = ShieldRule.Guard;
		TileID.Sets.TouchDamageImmediate[48] = 20;
		Collision.Tile = new Collision.HurtTile { type = 48 };
		Shot(30, InteractionPolicy.Origin.Environment, b1.X - 8f, b1.Y - 30f, 22, trap: true);
		Shot(31, InteractionPolicy.Origin.Environment, b2.X - 8f, b2.Y - 30f, 22, trap: true);
		for (uint f = 101; f <= 150; f += 5)
			Tick(s, f);

		// Immune To Everything (Terrasmash only): humans take nothing; a CPU never had it
		s = Begin("cheats: immune to everything");
		CheatsConfig.Immune = true;
		TileID.Sets.TouchDamageImmediate[48] = 20;
		Collision.Tile = new Collision.HurtTile { type = 48 };
		Hostile(10, 1, b1.X - 15f, b1.Y - 40f);
		Hostile(11, 2, b2.X - 15f, b2.Y - 40f);
		NPC enemy = Hostile(12, 3, -90f, 958f);
		HitBridge.OnHurtAttempt(TMain.LocalPlayer, new PlayerDeathReason(enemy), 0, 30, 1, 4.5f);
		for (uint f = 101; f <= 150; f += 3)
			Tick(s, f);
		CheatsConfig.Immune = false;

		// the bridge off for a player it does not own: nothing is offered, nothing is read
		s = Begin("not owned: the player is dead");
		TMain.LocalPlayer.dead = true;
		Hostile(10, 1, b1.X - 15f, b1.Y - 40f);
		Fake.Boxes[1].Add(Box(1));
		HitBridge.OnHurtAttempt(TMain.LocalPlayer, new PlayerDeathReason(TMain.npc[10]), 0, 30, 1, 4.5f);
		for (uint f = 101; f <= 110; f++)
			Tick(s, f);
		TMain.LocalPlayer.dead = false;
	}

	// ------------------------------------------------------------------------------------------------ ON: what the real code did

	static Dictionary<string, string> Sections(string journal)
	{
		var map = new Dictionary<string, string>();
		string name = null;
		var sb = new StringBuilder();
		foreach (string line in journal.Split('\n'))
		{
			if (line.StartsWith("## ", StringComparison.Ordinal))
			{
				if (name != null)
					map[name] = sb.ToString();
				name = line.Substring(3);
				sb.Clear();
			}
			else
				sb.Append(line).Append('\n');
		}
		if (name != null)
			map[name] = sb.ToString();
		return map;
	}

	/// <summary>The journal without what legitimately differs between two runs of one scenario: the global sequence numbers, the NPCs' running life,
	/// the numbering of the draws and the contact-slot mask (the CPU's bit).</summary>
	static string Norm(string text)
	{
		text = Regex.Replace(text, @" seq=\d+", "");
		text = Regex.Replace(text, @" life \d+->\d+", "");
		text = Regex.Replace(text, @"roll #\d+", "roll");
		text = Regex.Replace(text, @"set_contact_slots mask=\d+\n", "");
		return text;
	}

	static int Count(string text, string needle)
	{
		int n = 0;
		for (int at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
			n++;
		return n;
	}

	static void OnChecks(string on, string golden)
	{
		Dictionary<string, string> off = Sections(golden), s = Sections(on);
		const string Twice = "hazards: tiles and lava together (a second source inside the first one's window)";
		// the option does nothing for a match without a CPU, for the local fighter, and for a bridge that does not own the player
		foreach (string name in new[] { "strike: humans only", "strike: items, humans only", "incoming: the local fighter", "not owned: the player is dead" })
			Check(Norm(s[name]) == Norm(off[name]), "ON leaves '" + name + "' as it was");

		// a CPU's body capsule strikes ordinary enemies and bosses on the human curve; nobody else's behaviour moves
		string strike = s["strike: body capsule of each owner"];
		Check(strike.Contains("set_contact_slots mask=7\n") && !strike.Contains("set_contact_slots mask=15"), "ON: the contact mask adds the CPU (slot 2) and never the lab rival");
		Check(strike.Contains("ItemsNpcNote.AfterStrike npc#10 owner=0:2 ") && strike.Contains("ItemsNpcNote.AfterStrike npc#11 owner=0:2 "),
			"ON: a CPU's capsule strikes an enemy and a boss");
		Check(strike.Contains("notify attacker=2 ") && !strike.Contains("notify attacker=3 "), "ON: the engine is told of the CPU's strike, never of the rival's");
		Check(!strike.Contains("owner=0:3"), "ON: the lab rival's capsules never strike");
		Check(!strike.Contains("human=0"), "ON: the CPU's damage and effects use the human curve");
		Check(Count(strike, "strike npc#10 ") == 12 && Count(off["strike: body capsule of each owner"], "strike npc#10 ") == 8, "ON: three owners strike where two did");
		for (int npc = 12; npc <= 20; npc++)
			Check(!strike.Contains("strike npc#" + npc + " "), "ON: citizen / held enemy #" + npc + " is never struck");

		string star = s["strike: a capsule handed to StrikeWith"];
		Check(star.Contains("ItemsNpcNote.AfterStrike npc#10 owner=0:2 ") && !star.Contains("owner=0:3"), "ON: a capsule handed to StrikeWith strikes for a CPU, never for the rival");

		// a CPU's grab and detection stay shut; its sleep (a status) works
		string special = s["strike: catch, detection, sleep, thrown, sub, grab-only"];
		Check(!special.Contains("NpcGrab.TryCatch slot=2") && special.Contains("NpcGrab.TryCatch slot=0") && special.Contains("NpcGrab.TryCatch slot=1"),
			"ON: a CPU's catch capsule opens no grab; a human's still does");
		bool cpuDetection = false, humanDetection = false;
		foreach (Match m in Regex.Matches(special, @"notify attacker=(\d) [^\n]* flags=1\n"))
		{
			cpuDetection |= m.Groups[1].Value == "2" || m.Groups[1].Value == "3";
			humanDetection |= m.Groups[1].Value == "0" || m.Groups[1].Value == "1";
		}
		Check(humanDetection && !cpuDetection, "ON: a CPU's detection capsule is not reported; a human's still is");
		Check(Count(special, "element=7") == Count(off["strike: catch, detection, sleep, thrown, sub, grab-only"], "element=7") + 2, "ON: a CPU's sleep reaches the two enemies it overlaps");

		Check(Count(special, "NpcBury.TryBegin npc#10 slot=0") >= 1 && Count(special, "NpcBury.TryBegin npc#10 slot=1") >= 1 && !special.Contains("NpcBury.TryBegin npc#10 slot=2"),
			"ON: a CPU's ground-element capsule does not bury an enemy; a human's does");

		// articles: the CPU's released article strikes, the rival's and a gapped one do not
		string items = s["strike: item capsules and their provenance"];
		Check(items.Contains("ItemsNpcNote.AfterStrike npc#10 owner=1:-1 uid=920") && !off["strike: item capsules and their provenance"].Contains("owner=1:-1 uid=920"),
			"ON: a released CPU article strikes (it did not)");
		Check(!items.Contains("uid=930"), "ON: the lab rival's article never strikes");
		Check(Regex.IsMatch(items, @"strike npc#10 type=1 damage=24 [^\n]*\n(?:[^\n]*\n){0,3}ItemsNpcNote.AfterStrike npc#10 owner=1:-1 uid=920"),
			"ON: the released CPU article's damage is the human curve's (24; a human's released article stays at 12)");
		string port = s["strike: an article of a recycled port"];
		Check(Count(port, "owner=1:2 uid=970") == 2 && Count(port, "owner=1:-1 uid=970") == 2,
			"ON: the CPU's article strikes while slot 2 is that CPU, once more released, and not after the port became a human's");
		Check(Count(s["strike: items after a cut read"], "owner=1:-1 uid=920") == 0, "ON: after a cut read the CPU's released article does not strike (a gap hides its owner)");

		// Terraria hits the CPU: contact, an enemy's projectile and the environment's; not a Terrarian's, not an unknown one's, not the rival's
		string contact = s["incoming dummies: enemy contact"];
		Check(contact.Contains("offered npc #11 to slot 2") && contact.Contains("applyhit victim=2 ") && contact.Contains("offered npc #13 to slot 2"), "ON: an enemy's contact reaches the CPU");
		Check(!contact.Contains("to slot 3") && !contact.Contains("npc #14") && !contact.Contains("human=0"), "ON: not the rival, not a friendly, and always on the human curve");
		string shots = s["incoming dummies: projectiles"];
		Check(shots.Contains("offered projectile #34 ") && shots.Contains("offered projectile #36 ") && !shots.Contains("offered projectile #35 ") && !shots.Contains("offered projectile #37 "),
			"ON: an enemy's and a trap's projectile reach the CPU; a Terrarian's and an unknown one's do not");
		Check(!shots.Contains("to slot 3"), "ON: nothing reaches the lab rival");
		Check(Count(s["incoming dummies: a stream"], "offered projectile #40 ") >= 2, "ON: an enemy's stream re-hits the CPU (a stream is continuous for a body enemies may touch)");
		Check(!s["incoming dummies: a hook that vetoes"].Contains("applyhit"), "ON: a hook that refuses the hit is honoured for the CPU too");

		// the CPU shares the human recovery window and shield; the cheat stays the humans'
		Check(Count(s["hazards: tiles"], "applyhit victim=2 ") == 1 && Count(off["hazards: tiles"], "applyhit victim=2 ") > 1,
			"ON: tiles give a CPU the human recovery window (one hit, as for a human); OFF it had none");
		Check(Count(s[Twice], "applyhit victim=2 ") < Count(off[Twice], "applyhit victim=2 "), "ON: a second source inside the window is blocked for a CPU");
		Check(Count(s["shield: raised on slots 1 and 2"], "shield up") > Count(off["shield: raised on slots 1 and 2"], "shield up"),
			"ON: a CPU's raised shield blocks Terraria's hits like a human's");
		string cheats = s["cheats: immune to everything"];
		Check(!cheats.Contains("applyhit victim=0 ") && !cheats.Contains("applyhit victim=1 ") && cheats.Contains("applyhit victim=2 "),
			"ON: Immune To Everything is still the humans' (a CPU is still hit)");
	}
}
