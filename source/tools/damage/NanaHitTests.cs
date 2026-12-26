// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using CpuBridge;
using TMain = Terraria.Main;

// nana-hits (P2, inv-sol-hud H5): Terraria's enemies and projectiles did nothing to the Ice Climbers' second fighter. The real hit bridge
// (HitBridge.cs, HitBridgeDummies.cs, HitBridgeVictims.cs...) compiled as it ships over cpubridge's Terraria substitutes.
//   (no arguments)              the rules, over a scripted engine
//   engine <dll> <files>        the same bridge driving a real melee_core.dll. A DLL that takes the hits must hurt her; an older one must
//                               behave as before: nothing offered, nothing refused, no error
//   trace <dll> <files>         hashes of a scripted match of each of the 26 fighters with hits on the main fighters: equal for two DLLs
//                               when nothing but Nana's hits changed
static class NanaHitTests
{
	static int _checks, _failed;

	static void Check(bool ok, string name, string detail = "")
	{
		_checks++;
		if (!ok) _failed++;
		Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? " [" + detail + "]" : "")}");
	}

	static int Main(string[] args)
	{
		System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
		if (args.Length >= 3 && args[0] == "trace")
			return Trace(args[1], args[2]);
		TMain.expertMode = false;
		HitBridgeConfig.Instance.LogHits = true;
		if (args.Length >= 3 && args[0] == "engine")
			EngineRun(args[1], args[2], args.Length > 3);
		else
			Rules();
		Console.WriteLine($"NANAHITS TESTS {_checks - _failed}/{_checks}, failures {_failed}");
		return _failed == 0 ? 0 : 1;
	}

	// ================================================================ the world both modes share

	static EngineSession _s;
	static uint _frame;
	/// <summary>Every hit the bridge handed to the engine.</summary>
	static readonly List<MtbIncomingHit> _hits = new();
	static Action _engineStep;

	static int To(int slot, int sub) => _hits.Count(h => h.VictimSlot == slot && h.VictimSub == sub);

	static void FreshWorld(EngineSession s)
	{
		HitBridge.Reset();
		TMain.ClearWorld();
		NpcGrab.Held.Clear();
		NpcBury.Buried.Clear();
		Terraria.ModLoader.Hooks.Reset();
		CheatsConfig.Immune = false;
		LocalParticipantRegistry.Published = null;
		CpuEnemySession.Clear();
		_hits.Clear();
		Journal.Clear();
		_s = s;
		EngineDriver.Session = s;
		Player p = TMain.LocalPlayer;
		p.active = true;
		p.dead = false;
		p.position = new Vector2(-4000, 0);
		p.width = 20;
		p.height = 42;
	}

	/// <summary>One Terraria tick and the engine step behind it, in the game's order.</summary>
	static void Tick(int n = 1)
	{
		for (int i = 0; i < n; i++)
		{
			HitBridge.PostUpdateNpcs();
			HitBridge.FlushTick();
			_engineStep();
			HitBridge.AfterEngineStep(TMain.LocalPlayer, _s);
		}
	}

	static uint _serial = 5000;

	static Projectile Shot(int i, float x, float y, int w = 4, int h = 4, int damage = 40, InteractionPolicy.Origin origin = InteractionPolicy.Origin.Npc)
	{
		Projectile pr = TMain.projectile[i];
		pr.active = pr.hostile = true;
		pr.type = 100;
		pr.damage = damage;
		pr.width = w;
		pr.height = h;
		pr.position = new Vector2(x, y);
		pr.velocity = Vector2.Zero;
		pr.penetrate = 1;
		HitBridgeProjectile g = pr.GetGlobalProjectile<HitBridgeProjectile>();
		g.Serial = ++_serial;
		g.Origin = origin;
		return pr;
	}

	static NPC Enemy(int i, float x, float y, int size = 6)
	{
		NPC n = TMain.npc[i];
		n.active = true;
		n.type = 1;
		n.life = n.lifeMax = 100;
		n.damage = 40;
		n.width = n.height = size;
		n.position = new Vector2(x, y);
		return n;
	}

	static HitBridgeLogic.HitRequest Request(float percent, float srcPxX, float centerPxX, int baseKb, int growth) => new()
	{
		ApplyFrame = _s.State.Frame, Percent = percent, Angle = 45, Growth = growth, BaseKb = baseKb, Kind = HitBridgeLogic.KindNpc, Flags = HitBridgeNative.HiContact,
		Index = 9, Gen = 1, OriginPxX = _s.Mesh.OriginPxX, OriginPxY = _s.Mesh.OriginPxY, SrcPxX = srcPxX, SrcPxY = _s.Mesh.OriginPxY - 10, FighterCenterPxX = centerPxX,
	};

	static int Nana(int slot) => HitVictimSet.PartnerOf(slot);

	// ================================================================ the rules, over a scripted engine

	static class Fake
	{
		const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
		const string Path = "fake-melee_core.dll";
		public static readonly MtbFighterState[] Partner = new MtbFighterState[4];
		public static readonly bool[] Held = new bool[4];
		static readonly MtbHitStats[,] _stats = new MtbHitStats[4, 2];
		static readonly List<MtbIncomingHit> _queue = new();
		public static int PartnerReads;

		static void Set(Type t, string name, object value) => t.GetField(name, S).SetValue(null, value);
		static void Auto(Type t, string name, object value) => Set(t, "<" + name + ">k__BackingField", value);
		static void Bind(Type t, string field, string method)
			=> Set(t, field, Delegate.CreateDelegate(t.GetField(field, S).FieldType, typeof(Fake).GetMethod(method, S)));

		/// <summary><paramref name="partner"/> false: a DLL from before nana-hits (neither of the two reads).</summary>
		public static void Install(bool partner)
		{
			Set(typeof(MeleeCore), "_handle", (IntPtr)1);
			Auto(typeof(MeleeCore), "LoadedPath", Path);
			Bind(typeof(MeleeCore), "_readItems", nameof(None));
			foreach (Type t in new[] { typeof(HitBridgeNative), typeof(HitBridgeVictimNative), typeof(NativeNana), typeof(GrabSeamNative), typeof(ContactSeamNative) })
				Set(t, "_boundPath", Path);
			Bind(typeof(HitBridgeNative), "_readHb", nameof(NoBoxes));
			Bind(typeof(HitBridgeNative), "_readItemHb", nameof(NoItemBoxes));
			Bind(typeof(HitBridgeNative), "_apply", nameof(NoApply));
			Bind(typeof(HitBridgeNative), "_stats", nameof(Global));
			Auto(typeof(HitBridgeNative), "Available", true);
			Auto(typeof(HitBridgeNative), "ShieldOnlyAvailable", true);
			Auto(typeof(HitBridgeNative), "PartnerAvailable", partner);
			Bind(typeof(HitBridgeVictimNative), "_stats", nameof(OfSlot));
			Set(typeof(HitBridgeVictimNative), "_statsSub", null);
			Set(typeof(HitBridgeVictimNative), "_hurtSub", null);
			if (partner)
			{
				Bind(typeof(HitBridgeVictimNative), "_statsSub", nameof(OfSub));
				Bind(typeof(HitBridgeVictimNative), "_hurtSub", nameof(Capsules));
			}
			Set(typeof(NativeNana), "_bound", true);
			Bind(typeof(NativeNana), "_readStateSub", nameof(State));
			Bind(typeof(GrabSeamNative), "_readSub", nameof(Grab));
			Auto(typeof(GrabSeamNative), "Available", true);
			Auto(typeof(GrabSeamNative), "PoolAvailable", true);
			Auto(typeof(ContactSeamNative), "Available", false);
			Array.Clear(Partner);
			Array.Clear(Held);
			Array.Clear(_stats);
			_queue.Clear();
			PartnerReads = 0;
			HitEffectSources.Forward = hit =>
			{
				_hits.Add(hit);
				_queue.Add(hit);
				_stats[hit.VictimSlot, hit.VictimSub].Queued++;
				return 0;
			};
			_engineStep = () =>
			{
				foreach (MtbIncomingHit h in _queue)
				{
					ref MtbHitStats st = ref _stats[h.VictimSlot, h.VictimSub];
					if ((h.Flags & HitBridgeNative.HiShieldOnly) != 0) { st.Shielded++; st.ShieldRecorded++; }
					else st.Applied++;
				}
				_queue.Clear();
				_s.State.Frame = ++_frame;
			};
		}

		static int None(MtbItemState[] items, int cap) => 0;
		static int NoBoxes(int slot, MtbHitbox[] buf, int cap) => 0;
		static int NoItemBoxes(uint uid, MtbHitbox[] buf, int cap) => 0;
		static int NoApply(ref MtbIncomingHit hit) => 0;
		static int Global(ref MtbHitStats st) => 0;
		static int OfSlot(int slot, ref MtbHitStats st) { st = _stats[slot, 0]; return 0; }
		static int OfSub(int slot, int sub, ref MtbHitStats st) { st = _stats[slot, sub]; return 0; }

		static int State(int slot, int sub, out MtbFighterState st)
		{
			PartnerReads++;
			st = Partner[slot];
			return st.Exists != 0 ? 0 : MeleeCore.E_NO_FIGHTER;
		}

		static int Capsules(int slot, int sub, MtbHurtbox[] buf, int cap)
		{
			buf[0] = new MtbHurtbox { Size = 64, Slot = slot, AX = Partner[slot].PosX, AY = 3f, BX = Partner[slot].PosX, BY = 9f, Radius = 2f };
			return 1;
		}

		static int Grab(int slot, int sub, ref MtbGrabState g)
		{
			g.Exists = 1;
			g.Held = Held[slot] ? 1 : 0;
			return 0;
		}
	}

	static MtbFighterState Alive(int kind, float x) => new() { Magic = 1, Exists = 1, FighterKind = kind, ActionState = 14, PosX = x, ShieldHealth = 50f };

	/// <summary>P1 and a human P2, a CPU P3: all Ice Climbers, each Nana 40 units to the right of her Popo.</summary>
	static void Scripted(bool partner = true, int kind = NativeNana.FighterKindPopo)
	{
		Fake.Install(partner);
		var s = new EngineSession { Spawns = 1, State = Alive(kind, 0f) };
		s.Live[1] = s.Human[1] = s.Live[2] = s.Dummy[2] = true;
		s.OtherStates[1] = Alive(kind, 200f);
		s.OtherStates[2] = Alive(kind, 400f);
		s.State.Frame = _frame = 100;
		FreshWorld(s);
		for (int slot = 0; slot < 3; slot++)
			Fake.Partner[slot] = Alive(NativeNana.FighterKindNana, slot * 200f + 40f);
	}

	static Vector2 At(float ux) => EngineDriver.UnitsToWorld(ux, 6f);
	static Vector2 NanaAt(int slot) => At(slot * 200f + 40f);

	static void Rules()
	{
		// ---- one victim, once
		foreach (int slot in new[] { 0, 1 })
		{
			Scripted();
			Shot(20, NanaAt(slot).X, NanaAt(slot).Y);
			Tick(200);
			Check(To(slot, 1) == 1 && _hits.Count == 1, $"P{slot + 1}: a projectile on Nana alone hits her once and nobody else", $"hits {_hits.Count}");
			Check(_hits.Count > 0 && _hits[0].Damage > 0f && _hits[0].SourceKind == HitBridgeLogic.KindProjectile, $"P{slot + 1}: with a projectile's damage");

			Scripted();
			Enemy(10, NanaAt(slot).X, NanaAt(slot).Y);
			Tick(60);
			Check(To(slot, 1) == 1 && _hits.Count == 1, $"P{slot + 1}: an enemy on Nana alone hits her once per swing and recovery window", $"hits {_hits.Count}");
			Tick(140);
			Check(To(slot, 1) == 2 && _hits.Count == 2, $"P{slot + 1}: and again after her 120 frames", $"hits {_hits.Count}");
		}

		// ---- both, each once; the windows are each fighter's own
		Scripted();
		Shot(20, At(195f).X, At(200f).Y, (int)(At(245f).X - At(195f).X), 8);
		Tick(200);
		Check(To(1, 0) == 1 && To(1, 1) == 1 && _hits.Count == 2, "a projectile on Popo and Nana hits each once", $"popo {To(1, 0)} nana {To(1, 1)}");
		Scripted();
		Shot(20, NanaAt(1).X, NanaAt(1).Y);
		Tick(3);
		Shot(21, NanaAt(1).X, NanaAt(1).Y);
		Shot(22, At(200f).X, At(200f).Y);
		Tick(30);
		Check(To(1, 1) == 1 && To(1, 0) == 1, "her recovery window stops a second shot on her and not one on Popo", $"popo {To(1, 0)} nana {To(1, 1)}");
		Check(HitBridge.Victims.Brains[Nana(1)].IsNpcProtected(_s.State.Frame), "her own window runs");

		// ---- the shield is hers
		Scripted();
		Fake.Partner[0].ActionState = ShieldRule.Guard;
		Shot(20, NanaAt(0).X, NanaAt(0).Y);
		Tick(20);
		Check(To(0, 1) == 1 && (_hits[0].Flags & HitBridgeNative.HiShieldOnly) != 0, "her raised shield takes the hit as a shield hit");
		Scripted();
		_s.State.ActionState = ShieldRule.Guard;
		Shot(20, NanaAt(0).X, NanaAt(0).Y);
		Tick(20);
		Check(To(0, 1) == 1 && (_hits[0].Flags & HitBridgeNative.HiShieldOnly) == 0, "Popo's raised shield does not cover her");

		// ---- no body: dead, asleep, rebirth, held
		foreach (int action in new[] { 0, 4, 11, 12, 13 })
		{
			Scripted();
			Fake.Partner[0].ActionState = action;
			Shot(20, NanaAt(0).X, NanaAt(0).Y);
			Enemy(10, NanaAt(0).X, NanaAt(0).Y);
			Tick(60);
			Check(_hits.Count == 0, $"Nana in action {action} (dead, asleep, rebirth) receives nothing", $"hits {_hits.Count}");
		}
		Scripted();
		Fake.Partner[0].Exists = 0;
		Shot(20, NanaAt(0).X, NanaAt(0).Y);
		Tick(60);
		Check(_hits.Count == 0, "no Nana, no hit");
		Scripted();
		Fake.Held[0] = true;
		Shot(20, NanaAt(0).X, NanaAt(0).Y);
		Enemy(10, NanaAt(0).X, NanaAt(0).Y);
		Tick(60);
		int whileHeld = _hits.Count;
		Fake.Held[0] = false;
		Tick(5);
		Check(whileHeld == 0 && To(0, 1) == 1, "held by a fighter she receives nothing; let go, the shot still there hits her", $"held {whileHeld} after {To(0, 1)}");

		// ---- an enemy in somebody's hold, or buried, touches her and hurts nobody
		foreach ((HashSet<int> state, string how) in new[] { (NpcGrab.Held, "held"), (NpcBury.Buried, "buried") })
			foreach ((int slot, int sub, string who) in new[] { (0, 1, "P1's Nana"), (1, 1, "P2's Nana"), (1, 0, "P2's Popo") })
			{
				Scripted();
				Vector2 at = sub == 1 ? NanaAt(slot) : At(slot * 200f);
				Enemy(10, at.X, at.Y);
				Tick(2);   // the enemy is already winding up when it is caught
				bool winding = _hits.Count == 0;
				state.Add(10);
				Tick(200);
				int during = _hits.Count;
				state.Clear();
				Tick(60);
				Check(winding && during == 0 && To(slot, sub) == 1 && _hits.Count == 1, $"an enemy {how} on {who} does nothing; free again, it hits once",
					$"{how} {during} after {To(slot, sub)}");
			}

		// ---- the slot's role, cheat and permissions
		Scripted();
		Shot(20, NanaAt(2).X, NanaAt(2).Y);
		Enemy(10, NanaAt(2).X, NanaAt(2).Y);
		Tick(60);
		Check(_hits.Count == 0, "a CPU's Nana passes through enemies and their shots, as its Popo does");
		Shot(21, NanaAt(2).X, NanaAt(2).Y, origin: InteractionPolicy.Origin.Environment).trap = true;
		Tick(5);
		Check(To(2, 1) == 1 && _hits.Count == 1, "and a trap's dart hits her, as it hits its Popo");
		Scripted();
		CpuEnemySession.Capture(true, true);
		Shot(20, NanaAt(2).X, NanaAt(2).Y);
		Tick(5);
		Check(To(2, 1) == 1, "with TerrasmashCpuEnemies an enemy's shot reaches a CPU's Nana");
		Scripted();
		CheatsConfig.Immune = true;
		Shot(20, NanaAt(0).X, NanaAt(0).Y);
		Shot(21, NanaAt(1).X, NanaAt(1).Y);
		Tick(20);
		Check(_hits.Count == 0, "Immune To Everything covers the humans' Nanas");

		// ---- the hooks never see a real player in her place
		Scripted();
		var identity = new Player { whoAmI = 7 };
		TMain.player[7] = identity;
		identity.position = new Vector2(-9000, -9000);
		LocalParticipantRegistry.Published = slot => slot == 1 ? identity : null;
		Vector2 local = TMain.LocalPlayer.position;
		Shot(20, NanaAt(0).X, NanaAt(0).Y);
		Shot(21, NanaAt(1).X, NanaAt(1).Y);
		Tick(3);
		Check(To(0, 1) == 1 && To(1, 1) == 1 && identity.position.X == -9000 && TMain.LocalPlayer.position == local, "neither P1's Player nor a published identity is moved to her body");

		// ---- a dying shot, a discarded slot, a reset slot
		Scripted();
		Tick();
		new HitBridgeDyingProjectile().OnKill(Shot(20, NanaAt(0).X, NanaAt(0).Y), 0);
		TMain.projectile[20].active = false;
		Tick(3);
		Check(To(0, 1) == 1, "a projectile that dies on her this tick still hits her");
		Scripted();
		Tick();
		new HitBridgeDyingProjectile().OnKill(Shot(20, NanaAt(1).X, NanaAt(1).Y), 0);
		TMain.projectile[20].active = false;
		HitBridge.DiscardPendingVictim(1);
		Tick(3);
		Check(_hits.Count == 0, "DiscardPendingVictim drops the hits waiting for the slot's Nana too");
		Scripted();
		Shot(20, NanaAt(0).X, NanaAt(0).Y);
		Tick(3);
		HitBridge.Victims.ResetSlot(0);
		Check(!HitBridge.Victims.Brains[Nana(0)].IsNpcProtected(_s.State.Frame), "ResetSlot forgets her window");

		// ---- nobody else changes; an old DLL
		Scripted(kind: 1);
		for (int slot = 0; slot < 3; slot++)
			Shot(20 + slot, NanaAt(slot).X, NanaAt(slot).Y);
		Tick(20);
		Check(_hits.Count == 0 && Fake.PartnerReads == 0, "another fighter's slot is never asked for a partner", $"hits {_hits.Count} reads {Fake.PartnerReads}");
		Scripted(partner: false);
		HitRefusalLog.Reset();
		Shot(20, NanaAt(0).X, NanaAt(0).Y);
		Shot(21, NanaAt(1).X, NanaAt(1).Y);
		Shot(22, At(200f).X, At(200f).Y);
		Tick(20);
		Check(To(1, 0) == 1 && _hits.Count == 1 && HitBridge.Refused == 0 && Fake.PartnerReads == 0, "an older DLL: Popo as always, Nana offered nothing, nothing refused", $"hits {_hits.Count}");
		var old = new MtbIncomingHit { VictimSub = 1, Damage = 5f, HurtHeight = -1 };
		HitBridgeNative.Stamp(ref old);
		Check(HitRefusalLog.First(in old, 0) == "victim_sub", "the refusal log names VictimSub with an older DLL");
	}

	// ================================================================ the real engine

	const int CssIceClimbers = 14, CssFalcon = 0, CssMario = 8;
	const uint ButtonR = 0x20, ButtonZ = 0x10, ButtonA = 0x100;
	static readonly MtbPad[] _pads = new MtbPad[4];
	static readonly float[] Verts = { -120f, 0f, 120f, 0f };
	static readonly int[] Lines = { 0, 1, -1, -1, -1, -1, 1, 0 };
	static string _files;

	[StructLayout(LayoutKind.Sequential)] struct Point { public int Id; public float X, Y, Z; public Point(int id, float x, float y) { Id = id; X = x; Y = y; Z = 0f; } }
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int PointsFn([In] Point[] pts, int n);
	/// <summary>A made-up flat stage (spawns, respawns, camera bounds, blast zones), so a launched fighter can be KO'd and come back.</summary>
	static readonly Point[] Points =
	{
		new(0, -50f, 5f), new(1, 50f, 5f), new(2, -25f, 5f), new(3, 25f, 5f), new(4, 0f, 60f), new(5, 0f, 60f), new(6, 0f, 60f), new(7, 0f, 60f),
		new(0x94, 0f, 25f), new(0x95, -150f, 100f), new(0x96, 150f, -50f), new(0x97, -250f, 200f), new(0x98, 250f, -150f),
	};

	static void Rc(int rc, string what) { if (rc < 0) throw new Exception($"{what}: {rc} {MeleeCore.LastError()}"); }

	static void Load(string dll, string files)
	{
		_files = files;
		if (!MeleeCore.TryLoad(Path.GetFullPath(dll), out string why)) throw new Exception("load: " + why);
		Rc(MeleeCore.Handshake(2), "handshake");
		MeleeCore.SetVerbose(0);
		if (!HitBridgeNative.TryBind()) throw new Exception(HitBridgeNative.Why);
		GrabSeamNative.TryBind();
		Console.WriteLine($"dll {Path.GetFullPath(dll)} sha256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll))).ToLowerInvariant()} partner hits {HitBridgeNative.PartnerAvailable}");
	}

	static MtbFighterState Main_(int slot) { MeleeCore.ReadStateSlot(slot, out MtbFighterState st); return st; }
	static MtbFighterState Sub(int slot) { NativeNana.ReadStateSub(slot, 1, out MtbFighterState st); return st; }

	static void StepEngine()
	{
		Rc(MeleeCore.StepPads(_pads, 4), "step");
		_s.State = Main_(0);
		for (int slot = 1; slot < 4; slot++)
			_s.OtherStates[slot] = Main_(slot);
	}

	/// <summary>A cold match on a flat floor: css per slot (-1 none). True when everybody stands in Wait.</summary>
	static void Match(int[] css, float[] x, float[] facing)
	{
		Array.Clear(_pads);
		Rc(MeleeCore.Reset(), "reset");
		Rc(MeleeCore.Handshake(2), "handshake");
		Rc(MeleeCore.Init(_files), "init");
		Rc(MeleeCore.LoadCollision(Verts, 2, Lines, 1), "collision");
		if (MeleeCore.TryGetLoadedExport("mtb_set_stage_points", out IntPtr points))
			Rc(Marshal.GetDelegateForFunctionPointer<PointsFn>(points)(Points, Points.Length), "stage points");
		for (int slot = 0; slot < 4; slot++)
			if (css[slot] >= 0)
				Rc(MeleeCore.SetSlot(slot, css[slot], x[slot], 4f, facing[slot]), "slot " + slot);
		Rc(MeleeCore.CreateFighters(), "create");
		var s = new EngineSession { Spawns = _s == null ? 1 : _s.Spawns + 1, HasFighter = css[0] >= 0 };
		for (int slot = 1; slot < 4; slot++)
			s.Live[slot] = s.Human[slot] = css[slot] >= 0;
		FreshWorld(s);
		HitRefusalLog.Reset();
		HitEffectSources.Forward = hit =>
		{
			int rc = HitBridgeNative.ApplyHit(ref hit);
			if (rc == 0) _hits.Add(hit);
			return rc;
		};
		_engineStep = StepEngine;
		int still = 0;
		for (int i = 0; i < 400 && still < 30; i++)
		{
			StepEngine();
			bool ok = true;
			for (int slot = 0; slot < 4; slot++)
				if (css[slot] >= 0)
					ok &= Main_(slot).ActionState == 14 && (css[slot] != CssIceClimbers || Sub(slot).ActionState == 14);
			still = ok ? still + 1 : 0;
		}
		if (still < 30) throw new Exception("the match did not settle in Wait");
		Tick();
	}

	static readonly MtbHurtbox[] _hb = new MtbHurtbox[DummyBody.MaxCapsules];

	static DummyBody PopoBody(int slot)
	{
		var b = new DummyBody();
		MtbFighterState st = Main_(slot);
		b.Set(slot, in st, _s.Mesh.OriginPxX, _s.Mesh.OriginPxY, _hb, Math.Max(0, HitBridgeVictimNative.ReadHurtboxes(slot, _hb)));
		return b;
	}

	/// <summary>Her body for the test itself, also with a DLL that does not read it: the player-sized box on her feet.</summary>
	static DummyBody NanaBody(int slot)
	{
		var b = new DummyBody();
		MtbFighterState st = Sub(slot);
		b.Set(slot, in st, _s.Mesh.OriginPxX, _s.Mesh.OriginPxY, _hb, Math.Max(0, HitBridgeVictimNative.ReadPartnerHurtboxes(slot, _hb)));
		return b;
	}

	/// <summary>A w x w spot inside Nana's box and clear of Popo's.</summary>
	static bool NanaOnly(int slot, int w, out Vector2 at)
	{
		DummyBody n = NanaBody(slot), p = PopoBody(slot);
		at = new Vector2(n.BoxX + 1f, n.BoxY + n.BoxH * 0.5f);
		if (at.X + w < p.BoxX - 1f) return true;
		at.X = n.BoxX + n.BoxW - w - 1f;
		return at.X > p.BoxX + p.BoxW + 1f;
	}

	static string Show(int slot)
	{
		MtbFighterState p = Main_(slot), n = Sub(slot);
		return $"popo {p.Percent:0.##} % action {p.ActionState} x {p.PosX:0.#}; nana exists {n.Exists} {n.Percent:0.##} % action {n.ActionState} x {n.PosX:0.#}; hits {_hits.Count}";
	}

	static bool Near(float a, float b) => MathF.Abs(a - b) < 0.02f;

	static void Solo(int slot, out int[] css, out float[] x, out float[] f)
	{
		css = new[] { CssMario, -1, -1, -1 };
		x = new[] { -80f, -30f, 20f, 70f };
		f = new[] { 1f, 1f, 1f, 1f };
		css[slot] = CssIceClimbers;
		x[slot] = 20f;
	}

	static void NewSolo(int slot)
	{
		Solo(slot, out int[] css, out float[] x, out float[] f);
		Match(css, x, f);
	}

	/// <summary>Standing still the two overlap. Popo dashes: Nana, who follows a moment later, trails him, and a small rectangle can touch
	/// her alone. False when they never got <paramref name="gap"/> units apart.</summary>
	static bool Apart(int slot, float gap = 4f)
	{
		for (int i = 0; i < 90; i++)
		{
			float ahead = Main_(slot).PosX - Sub(slot).PosX;
			if (MathF.Abs(ahead) >= gap && NanaOnly(slot, 4, out _)) return true;
			_pads[slot] = new MtbPad { StickX = -1f };
			Tick();
		}
		return false;
	}

	/// <summary>The rectangle of projectile / enemy <paramref name="size"/> stays on Nana alone for up to <paramref name="ticks"/>; out of the world
	/// while it would touch Popo.</summary>
	static void Follow(int slot, Entity e, int size, int ticks, Func<bool> done = null)
	{
		for (int i = 0; i < ticks && !(done?.Invoke() ?? false); i++)
		{
			e.position = NanaOnly(slot, size, out Vector2 at) ? at : new Vector2(-9000, -9000);
			Tick();
		}
	}

	static int Raw(int slot, int sub, float damage = 5f)
	{
		var h = new MtbIncomingHit { ApplyFrame = Main_(slot).Frame, VictimSlot = slot, VictimSub = sub, Damage = damage, KbAngle = 45, KbGrowth = 50, BaseKb = 20, HurtHeight = -1,
			SrcX = Main_(slot).PosX - 10f, SrcY = 5f, Flags = HitBridgeNative.HiContact, SourceKind = 1, SourceIndex = 9, SourceGen = 1, Seq = 77 };
		return HitBridgeNative.ApplyHit(ref h);
	}

	/// <param name="asNew">The control: hold an older DLL to the new one's expectations.</param>
	static void EngineRun(string dll, string files, bool asNew)
	{
		Load(dll, files);
		if (!HitBridgeNative.PartnerAvailable && !asNew) { OldEngine(); return; }

		foreach (int slot in new[] { 0, 1, 2, 3 })
		{
			string who = $"P{slot + 1}: ";
			NewSolo(slot);
			Check(Apart(slot), who + "running, Nana trails and a spot touches her alone", Show(slot));
			Follow(slot, Shot(20, -9000f, -9000f), 4, 10, () => _hits.Count > 0);
			Tick(2);
			MtbFighterState n = Sub(slot), p = Main_(slot);
			Check(To(slot, 1) == 1 && _hits.Count == 1 && Near(n.Percent, _hits[0].Damage) && p.Percent == 0f, who + "a projectile on Nana alone gives her its damage and Popo none", Show(slot));
			_pads[slot] = default;
			Follow(slot, TMain.projectile[20], 4, 100);
			Check(_hits.Count == 1 && Near(Sub(slot).Percent, n.Percent) && Main_(slot).Percent == 0f, who + "the same projectile on her for 100 frames more: once", Show(slot));

			NewSolo(slot);
			Apart(slot);
			int wait = 0;
			Follow(slot, Enemy(10, -9000f, -9000f), 4, 150, () => { wait++; if (Main_(slot).PosX < -90f) _pads[slot] = default; return _hits.Count > 0; });
			Tick();
			Check(To(slot, 1) == 1 && _hits.Count == 1 && Near(Sub(slot).Percent, _hits[0].Damage) && Main_(slot).Percent == 0f, who + "an enemy on Nana alone hurts her after its wind-up, Popo intact", $"tick {wait}; {Show(slot)}");

			// both: P2-P4's Popo is sampled by the bridge, P1's arrives through Player.Hurt
			NewSolo(slot);
			DummyBody nb = NanaBody(slot), pb = PopoBody(slot);
			float l = Math.Min(nb.BoxX, pb.BoxX), r = Math.Max(nb.BoxX + nb.BoxW, pb.BoxX + pb.BoxW);
			Projectile both = Shot(20, l, nb.BoxY + 5f, (int)(r - l), 10);
			if (slot == 0) HitBridge.OnHurtAttempt(TMain.LocalPlayer, new PlayerDeathReason(both), 0, 80, 1, 4.5f);
			Tick(60);
			Check(To(slot, 0) == 1 && To(slot, 1) == 1 && Near(Main_(slot).Percent, _hits.First(h => h.VictimSub == 0).Damage) && Near(Sub(slot).Percent, _hits.First(h => h.VictimSub == 1).Damage),
				who + "a projectile on both hurts each once", Show(slot));
		}

		// ---- a second fighter is hit in the same step
		Match(new[] { CssIceClimbers, CssIceClimbers, -1, -1 }, new[] { -40f, 40f, 0f, 0f }, new[] { 1f, 1f, 1f, 1f });
		_pads[0] = _pads[1] = new MtbPad { StickX = -1f };
		Vector2 a0 = default, a1 = default;
		for (int i = 0; i < 60 && !(NanaOnly(0, 4, out a0) & NanaOnly(1, 4, out a1)); i++) Tick();
		Shot(20, a0.X, a0.Y); Shot(21, a1.X, a1.Y);
		Tick(3);
		Check(To(0, 1) == 1 && To(1, 1) == 1 && Sub(0).Percent > 0f && Sub(1).Percent > 0f && Main_(0).Percent == 0f && Main_(1).Percent == 0f, "two Nanas in one step: each her own", Show(0) + " | " + Show(1));

		// ---- her recovery window, and Popo's apart
		NewSolo(0);
		NanaOnly(0, 4, out Vector2 spot);
		Shot(20, spot.X, spot.Y);
		Tick(3);
		float first = Sub(0).Percent;
		TMain.projectile[20].active = false;
		bool again = false;
		int until = 0;
		for (int i = 0; i < 160 && !again; i++)
		{
			DummyBody b = NanaBody(0);
			Shot(21, b.BoxX + b.BoxW * 0.5f, b.BoxY + b.BoxH * 0.5f);
			Tick();
			again = Sub(0).Percent > first;
			until = i;
		}
		Check(again && until >= 110 && until <= 125, "after a hit nothing of Terraria's hurts her for 120 frames, then it does", $"next hit after {until + 3} frames");

		// ---- knockback, away from the source
		foreach (int side in new[] { -1, 1 })
		{
			NewSolo(0);
			float x0 = Sub(0).PosX, px = Main_(0).PosX, c = At(x0).X;
			HitBridge.OfferTo(Nana(0), HitSourceId.Npc(9), Request(12f, c + side * 30f, c, 60, 100), 4.5f, 12, 30, HitBridgeConfig.Instance);
			Tick(2);
			MtbFighterState n = Sub(0);
			Check(n.ActionState >= 75 && n.ActionState <= 91 && MathF.Sign(n.KbVelX) == -side && Main_(0).ActionState == 14, $"a strong hit from the {(side < 0 ? "left" : "right")} launches her away; Popo stays in Wait", $"kb {n.KbVelX:0.##},{n.KbVelY:0.##} {Show(0)}");
			Tick(15);
			Check(MathF.Sign(Sub(0).PosX - x0) == -side && Near(Main_(0).PosX, px), "and she travels that way", $"{x0:0.#} -> {Sub(0).PosX:0.#}");
		}

		// ---- the shield (P1: the bridge does not sample its Popo, whose shield then only decays)
		NewSolo(0);
		_pads[0] = new MtbPad { Buttons = ButtonR, TriggerR = 1f };
		Tick(40);
		MtbFighterState g = Sub(0);
		float health = g.ShieldHealth, popoHealth = Main_(0).ShieldHealth;
		Check(ShieldRule.IsRaised(true, g.FighterKind, g.ActionState, g.ShieldHealth), "holding R raises Nana's shield too", Show(0));
		NanaOnly(0, 4, out spot);
		Shot(20, spot.X, spot.Y);
		Tick(2);
		int setOff = Sub(0).ActionState;
		float drop = health - Sub(0).ShieldHealth, popoDrop = popoHealth - Main_(0).ShieldHealth;
		Check(Sub(0).Percent == 0f && setOff == ShieldRule.GuardSetOff && drop > popoDrop + 0.5f && Main_(0).ActionState == ShieldRule.Guard, "a shot on her shield costs HER shield and shieldstun, no percent, Popo's shield untouched",
			$"nana -{drop:0.##} popo -{popoDrop:0.##} action {setOff}");
		Tick(40);
		Check(Sub(0).Percent == 0f && _hits.Count == 1, "that shot registers once", Show(0));

		// ---- grabbed: a Falcon on Nana's side
		bool held = false;
		foreach (float gap in new[] { 12f, 10f, 14f, 8f })
		{
			Match(new[] { CssIceClimbers, CssFalcon, -1, -1 }, new[] { 20f, -60f, 0f, 0f }, new[] { 1f, 1f, 1f, 1f });
			for (int i = 0; i < 200 && Main_(1).PosX < Sub(0).PosX - gap - 1f; i++)
			{
				_pads[1] = new MtbPad { StickX = 0.45f };
				Tick();
			}
			_pads[1] = default;
			Tick(12);
			_pads[1] = new MtbPad { Buttons = ButtonZ };
			Tick();
			_pads[1] = default;
			for (int i = 0; i < 30 && !held; i++)
			{
				Tick();
				held = GrabSeamNative.ReadGrabSub(0, 1, out MtbGrabState gs) >= 0 && gs.Held != 0;
			}
			if (held) break;
		}
		Check(held, "a Falcon holds Nana", Show(0) + $"; falcon action {Main_(1).ActionState} x {Main_(1).PosX:0.#}");
		if (held)
		{
			float before = Sub(0).Percent;
			DummyBody b = NanaBody(0);
			_s.Human[1] = false;   // Terraria's hits are for Nana alone here: a shot on the Falcon would make him let go
			_hits.Clear();
			for (int i = 0; i < 10; i++)
			{
				Shot(20, b.BoxX + 2f, b.BoxY + 10f);
				Tick();
			}
			Check(To(0, 1) == 0 && Sub(0).Percent == before, "held, the bridge offers her nothing", Show(0));
			TMain.projectile[20].active = false;
			HitBridgeVictimNative.ReadPartnerStats(0, out MtbHitStats was);
			int rc = Raw(0, 1);
			Tick();
			HitBridgeVictimNative.ReadPartnerStats(0, out MtbHitStats now);
			Check(rc == 0 && now.Intangible == was.Intangible + 1 && now.Applied == was.Applied && Sub(0).Percent == before, "and the engine itself drops a hit queued for a held Nana", $"rc {rc}");
		}

		// ---- the enemy Popo holds: its body stands where the engine holds a victim, against both of them
		NewSolo(0);
		DummyBody beside = NanaBody(0);
		NPC caught = Enemy(10, beside.BoxX + beside.BoxW * 0.5f - 9f, beside.BoxY + beside.BoxH - 40f);
		caught.width = 18;
		caught.height = 40;
		NpcGrab.Held.Add(10);
		Tick(200);
		Check(_hits.Count == 0 && Sub(0).Percent == 0f, "an enemy held against Nana does not hurt her", Show(0));
		NpcGrab.Held.Clear();
		Tick(60);
		Check(To(0, 1) == 1 && Near(Sub(0).Percent, _hits[0].Damage), "let go on top of her, it does", Show(0));

		// ---- her KO: Popo plays on, and she takes nothing while she is out
		NewSolo(1);
		int ticks = 0;
		for (int k = 0; k < 6 && !DummyBody.Bodyless(Sub(1)); k++)
		{
			float c = At(Sub(1).PosX).X;
			HitBridge.OfferTo(Nana(1), HitSourceId.Npc(9), Request(120f, c - 30f, c, 100, 150), 4.5f, 12, 30, HitBridgeConfig.Instance);
			for (int i = 0; i < 125 && !DummyBody.Bodyless(Sub(1)); i++, ticks++) Tick();
		}
		Check(DummyBody.Bodyless(Sub(1)) && Main_(1).Percent == 0f && Main_(1).ActionState >= 14, "launched past the blast zone she is KO'd and Popo stays, intact", $"{ticks} frames; {Show(1)}");
		Tick(200);
		int sleeping = Sub(1).ActionState;
		_hits.Clear();
		int refused = HitBridge.Refused;
		DummyBody pop = PopoBody(1);
		Enemy(10, pop.BoxX + pop.BoxW + 200f, pop.BoxY);
		MtbFighterState gone = Sub(1);
		Shot(20, At(gone.PosX).X, At(0f).Y);
		Tick(60);
		Check(_hits.Count == 0 && HitBridge.Refused == refused && HitBridge.Victims.Brains[Nana(1)].InFlight == false, "out of the match she receives nothing and nothing is refused", $"action {sleeping}; {Show(1)}");
		HitBridgeVictimNative.ReadPartnerStats(1, out MtbHitStats s0);
		int raw = Raw(1, 1);
		Tick(2);
		HitBridgeVictimNative.ReadPartnerStats(1, out MtbHitStats s1);
		Check((raw == MeleeCore.E_NO_FIGHTER || (raw == 0 && s1.Expired == s0.Expired + 1)) && s1.Applied == s0.Applied && Sub(1).Percent == gone.Percent, "a raw hit on her then expires in the engine", $"rc {raw}");

		// ---- Popo's KO brings both back, and she can be hit again
		HitBridge.OfferTo(1, HitSourceId.Npc(9), Request(400f, At(Main_(1).PosX).X - 30f, At(Main_(1).PosX).X, 400, 400), 4.5f, 12, 30, HitBridgeConfig.Instance);
		int back = 0;
		TMain.projectile[20].active = TMain.npc[10].active = false;
		for (; back < 900; back++)
		{
			Tick();
			if (back > 60 && !DummyBody.Bodyless(Sub(1)) && !DummyBody.Bodyless(Main_(1)) && Main_(1).Percent == 0f) break;
		}
		float anew = Sub(1).Percent;
		HitBridge.OfferTo(Nana(1), HitSourceId.Npc(9), Request(8f, At(Sub(1).PosX).X - 30f, At(Sub(1).PosX).X, 10, 10), 4.5f, 12, 30, HitBridgeConfig.Instance);
		for (int i = 0; i < 200 && Sub(1).Percent == anew; i++)
		{
			Tick();
			HitBridge.OfferTo(Nana(1), HitSourceId.Npc(9), Request(8f, At(Sub(1).PosX).X - 30f, At(Sub(1).PosX).X, 10, 10), 4.5f, 12, 30, HitBridgeConfig.Instance);
		}
		Check(anew == 0f && Near(Sub(1).Percent, 8f), "after Popo's next life she is back at 0 % and takes hits again (after the rebirth's invincibility)", $"back in {back} frames; {Show(1)}");

		// ---- the contract: who has a partner
		foreach ((int css, string name) in new[] { (CssMario, "Mario"), (18, "Zelda"), (19, "Sheik"), (4, "Kirby"), (CssIceClimbers, "Ice Climbers") })
		{
			Match(new[] { css, -1, -1, -1 }, new[] { 0f, 0f, 0f, 0f }, new[] { 1f, 1f, 1f, 1f });
			int one = Raw(0, 1), two = Raw(0, 2), minus = Raw(0, -1), caps = HitBridgeVictimNative.ReadPartnerHurtboxes(0, _hb);
			bool climbers = css == CssIceClimbers;
			Check(one == (climbers ? 0 : MeleeCore.E_NO_FIGHTER) && two == HitBridgeNative.E_HIT && minus == HitBridgeNative.E_HIT && climbers == (caps > 0), name + ": sub 1 " + (climbers ? "taken" : "has no fighter") + ", any other sub refused", $"rc {one} {two} {minus} capsules {caps}");
		}

		// ---- a status source and an elemental one reach her
		NewSolo(0);
		float fire = Sub(0).Percent;
		HitBridgeLogic.HitRequest burn = Request(6f, At(Sub(0).PosX).X - 30f, At(Sub(0).PosX).X, 20, 50);
		burn.Element = BrinstarAcid.Element;
		HitBridge.OfferTo(Nana(0), HitSourceId.Npc(9), burn, 4.5f, 6, 30, HitBridgeConfig.Instance);
		Tick(2);
		Check(Sub(0).Percent > fire && Main_(0).Percent == 0f, "a fire hit burns her alone", Show(0));
		foreach (uint family in new[] { 1u, 2u })
			ElementalBoth(family);
	}

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ElementalFn(ref MtbIncomingHit hit, uint family);

	/// <summary>mtb_apply_elemental_hit for Popo and Nana from one source: 200 generations, both draw their status, nobody's receipt is the other's.</summary>
	static void ElementalBoth(uint family)
	{
		if (!MeleeCore.TryGetLoadedExport("mtb_apply_elemental_hit", out IntPtr fn)) { Check(false, "mtb_apply_elemental_hit exported"); return; }
		var apply = Marshal.GetDelegateForFunctionPointer<ElementalFn>(fn);
		NewSolo(3);
		int refused = 0, popo = 0, nana = 0;
		for (int gen = 1; gen <= 60; gen++)
		{
			float p = Main_(3).Percent, n = Sub(3).Percent;
			for (int sub = 0; sub < 2; sub++)
			{
				var h = new MtbIncomingHit { ApplyFrame = Main_(3).Frame, VictimSlot = 3, VictimSub = sub, Damage = 0.5f, HurtHeight = -1, SrcX = -200f, SrcY = 5f,
					Flags = HitBridgeNative.HiProjectile, SourceKind = 2, SourceIndex = 999, SourceGen = (uint)gen, Seq = (uint)gen };
				HitBridgeNative.Stamp(ref h);
				if (apply(ref h, family) != 0) refused++;
			}
			StepEngine();
			if (Main_(3).Percent > p) popo++;
			if (Sub(3).Percent > n) nana++;
		}
		Check(refused == 0 && popo > 0 && nana > 0, $"elemental family {family}: the last projectile index of slot 4 hits both, refused by nothing", $"popo {popo} nana {nana} refused {refused}");
	}

	/// <summary>The new mod with a DLL from before: exactly today's behaviour.</summary>
	static void OldEngine()
	{
		foreach (int slot in new[] { 0, 1 })
		{
			string who = $"old DLL, P{slot + 1}: ";
			NewSolo(slot);
			Check(Apart(slot), who + "a spot touches Nana alone", Show(slot));
			Projectile shot = Shot(20, -9000f, -9000f);
			NPC enemy = Enemy(10, -9000f, -9000f);
			for (int i = 0; i < 40; i++)
			{
				shot.position = enemy.position = NanaOnly(slot, 4, out Vector2 at) ? at : new Vector2(-9000, -9000);
				if (Main_(slot).PosX < -90f) _pads[slot] = default;
				Tick();
			}
			Check(Sub(slot).Percent == 0f && _hits.Count == 0 && HitBridge.Refused == 0 && HitRefusalLog.Count("victim_sub") == 0 && !Journal.Lines.Any(l => l.Contains("MTB_E_")),
				who + "a shot and an enemy on Nana alone do nothing, without a refusal or an error line", Show(slot));
		}
		NewSolo(1);
		DummyBody b = PopoBody(1);
		Shot(20, b.BoxX + b.BoxW * 0.5f, b.BoxY + b.BoxH * 0.5f);
		Tick(20);
		Check(To(1, 0) == 1 && Main_(1).Percent > 0f, "old DLL: Popo is hurt as always", Show(1));
		Check(Raw(1, 1) == HitBridgeNative.E_HIT, "old DLL: the engine's refusal the report found: victim_sub 1 is -61");
		Check(HitBridgeVictimNative.ReadPartnerHurtboxes(1, _hb) < 0, "old DLL: no read of her capsules");
	}

	// ================================================================ two DLLs, one behaviour (without Nana's hits)

	static int Trace(string dll, string files)
	{
		Load(dll, files);
		for (int css = 0; css < 26; css++)
		{
			Match(new[] { css, css, -1, CssIceClimbers }, new[] { -30f, 30f, 0f, 80f }, new[] { 1f, -1f, 1f, -1f });
			using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			void Add<T>(T v) where T : struct => sha.AppendData(MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref v, 1)));
			for (int f = 0; f < 420; f++)
			{
				_pads[0] = new MtbPad { Buttons = f % 45 == 3 ? ButtonA : f % 97 == 50 ? 0x200u : 0u, StickX = f % 120 < 60 ? 0.6f : -0.6f };
				_pads[1] = new MtbPad { Buttons = f % 50 == 7 ? ButtonA : f % 160 > 130 ? ButtonR : 0u, StickX = f % 90 < 45 ? -0.5f : 0.5f };
				_pads[3] = new MtbPad { Buttons = f % 60 == 20 ? ButtonA : 0u, StickX = f % 80 < 40 ? -0.7f : 0.4f };
				if (f % 40 == 10)
					foreach (int slot in new[] { 0, 1, 3 })
						Add(Raw(slot, 0, 3f + slot));
				StepEngine();
				for (int slot = 0; slot < 4; slot++)
				{
					MtbFighterState st = Main_(slot), sub = Sub(slot);
					st.Generation = sub.Generation = 0;
					st.ArenaUsed = sub.ArenaUsed = 0;
					Add(st);
					Add(sub);
					HitBridgeVictimNative.ReadStatsSlot(slot, out MtbHitStats hs);
					Add(hs);
				}
				HitBridgeNative.ReadStats(out MtbHitStats all);
				Add(all);
			}
			Console.WriteLine($"TRACE css {css} {Convert.ToHexString(sha.GetHashAndReset())} percent {Main_(0).Percent:0.##}/{Main_(1).Percent:0.##}/{Main_(3).Percent:0.##}");
		}
		Console.WriteLine("TEST TRACE 26 fighters");
		return 0;
	}
}
