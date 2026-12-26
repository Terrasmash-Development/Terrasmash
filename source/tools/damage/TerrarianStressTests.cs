// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using Fate = MeleeTerraria.Common.Combat.HitTickBrain.Fate;

// terrarian-stress (2026-12-26): many seeded matches against the Terrarian-against-fighters rules. Every expectation below is written
// here on its own (the windows' lengths as literals, the spent memory as a second model), never read back from the class under test.
static class TerrarianStressTests
{
	const int ShieldFrames = 60, StreamFrames = 10, Victims = 8, Npcs = 8;
	static long checks, frames;
	static string where = "";

	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception(name + " | " + where);
		checks++;
	}

	static int Main()
	{
		try
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			Brains();
			long afterBrains = frames;
			Holds();
			Immunity();
			Shields();
			Console.WriteLine($"frames {frames} (arbiter {afterBrains} x {Victims} victims), {watch.ElapsedMilliseconds} ms");
			Console.WriteLine($"TERRARIAN STRESS TESTS {checks} checks, failures 0");
			return 0;
		}
		catch (Exception e) { Console.WriteLine("TEST FAIL " + e.Message); return 1; }
	}

	// ================================================================ HitTickBrain / HitVictimSet

	enum Src { Swing, Shot, Piercer, Summon, Npc, EnemyShot, Stream, Tiles, Lava }

	// What one victim is expected to remember.
	sealed class Model
	{
		public bool Human, Shield;
		public uint? Body, OnShield, Stream;
		public int BodyLength;
		public bool[] Npc = new bool[Npcs];
		public HashSet<(int, uint, int)> Shots = new();
		public Dictionary<int, (uint Serial, uint Frame)> Pvp = new();
		public uint? Tile, LavaAt;
		public List<(HitSourceId Id, int Window, bool ShieldOnly, float Kb, int Damage)> Offers = new();
		public HitSourceId Winner;
		public List<HitSourceId> Losers = new();
		public bool InFlight, ShieldOnlyInFlight;
		public uint InFrame;
		public int Age;
		public uint? LastBodyHit;   // invariant only: the frame the last body hit was confirmed, in this life
		public uint? LastShieldHit;

		public static bool Within(uint? from, uint frame, int length) => from is uint f && unchecked(frame - f) < (uint)length;

		// Lava never joins the shared window (row 19); tiles join it for a human only.
		public bool Shares(in HitSourceId id) => !id.Continuous && (id.Kind is HitBridgeLogic.KindNpc or HitBridgeLogic.KindProjectile
			or HitBridgeLogic.KindTerrarian || (Human && id.Kind == HitBridgeLogic.KindEnvironment && id.Index != 1));

		public bool Spent(in HitSourceId id, uint frame, int window)
		{
			switch (id.Kind)
			{
				case HitBridgeLogic.KindNpc: return Npc[id.Index];
				case HitBridgeLogic.KindProjectile: return !id.Continuous && Shots.Contains((id.Index, id.Serial, id.Penetrate));
				case HitBridgeLogic.KindTerrarian:
					return Pvp.TryGetValue(id.Index, out var l) && l.Serial == id.Serial && unchecked(frame - l.Frame) < (uint)Math.Max(1, window);
				default:
					uint? at = id.Index == 1 ? LavaAt : Tile;
					return at is uint a && a != uint.MaxValue && unchecked(frame - a) < (uint)Math.Max(1, window);
			}
		}

		public void Spend(in HitSourceId id, uint frame, bool back = false)
		{
			switch (id.Kind)
			{
				case HitBridgeLogic.KindNpc: Npc[id.Index] = !back; break;
				case HitBridgeLogic.KindProjectile:
					if (back) Shots.Remove((id.Index, id.Serial, id.Penetrate));
					else if (!id.Continuous) Shots.Add((id.Index, id.Serial, id.Penetrate));
					break;
				case HitBridgeLogic.KindTerrarian:
					if (back) Pvp.Remove(id.Index); else Pvp[id.Index] = (id.Serial, frame);
					break;
				default:
					if (id.Index == 1) LavaAt = back ? null : frame; else Tile = back ? null : frame;
					break;
			}
		}
	}

	// The engine's counters. One set per victim (v2.22) or one for all of them.
	sealed class Engine
	{
		public MtbHitStats[] Stats = new MtbHitStats[Victims];
		public uint[] Countered = new uint[Victims];
		public (Fate Verdict, int Delay, bool Live)[] Pending = new (Fate, int, bool)[Victims];
	}

	static readonly long[] fateSeen = new long[Enum.GetValues(typeof(Fate)).Length];
	static long bodyHits, shieldHits, streamHits, refusedOffers, acceptedOffers;

	static void Brains()
	{
		int[] options = { 120, 120, 120, 0, 1, 30, 600 };
		for (int seed = 0; seed < 42; seed++)
		{
			int option = options[seed % options.Length];
			bool perSlot = seed / options.Length % 3 != 2;
			// every third match starts just below the wrap of the frame counter
			uint start = seed % 3 == 0 ? uint.MaxValue - 2000 : seed % 3 == 1 ? 1u : 100000u;
			Match(1226 + seed, option, perSlot, start, 4000);
		}
		foreach (Fate f in new[] { Fate.Applied, Fate.Shielded, Fate.Intangible, Fate.Invincible, Fate.LogFull, Fate.Expired, Fate.Lost,
			Fate.TimedOut, Fate.Countered, Fate.ShieldHit })
			Check(fateSeen[(int)f] > 100, "the stress reached the verdict " + f + " (" + fateSeen[(int)f] + ")");
		Check(bodyHits > 5000 && shieldHits > 1000 && streamHits > 1000 && refusedOffers > 100000, "the stress exercised the windows");
		Console.WriteLine($"arbiter: body {bodyHits}, on shield {shieldHits}, streams {streamHits}, offers taken {acceptedOffers} refused {refusedOffers}");
	}

	static void Match(int seed, int option, bool perSlot, uint start, int length)
	{
		var r = new Random(seed);
		var set = new HitVictimSet(Npcs);
		var engine = new Engine();
		var models = new Model[Victims];
		for (int v = 0; v < Victims; v++)
		{
			models[v] = new Model { Human = r.Next(2) == 0 };
			set.Brains[v].ProtectsAllSources = models[v].Human;
			set.Brains[v].NpcHitInvulnerabilityFrames = option;
		}
		int Scope(int v) => perSlot ? v : 0;
		set.CounteredOf = v => engine.Countered[v < 0 ? 0 : v];
		HitVictimSet.StatsFn stats = (int v, out MtbHitStats s) => { s = engine.Stats[v < 0 ? 0 : v]; return 0; };
		bool refuse = false;
		int applying = -1;
		HitTickBrain.ApplyHitFn apply = (ref MtbIncomingHit hit) =>
		{
			applying = hit.VictimSlot + hit.VictimSub * 4;
			if (refuse) return HitBridgeNative.E_HIT_QUEUE;
			int scope = Scope(applying);
			engine.Stats[scope].Queued++;
			bool shieldOnly = (hit.Flags & HitBridgeNative.HiShieldOnly) != 0;
			// The engine's verdict at random; a shield-only hit never damages.
			int pick = r.Next(100);
			Fate verdict = shieldOnly
				? pick < 70 ? Fate.ShieldHit : pick < 80 ? Fate.Shielded : pick < 85 ? Fate.Countered : pick < 90 ? Fate.Expired : pick < 95 ? Fate.Lost : Fate.LogFull
				: pick < 55 ? Fate.Applied : pick < 63 ? Fate.Shielded : pick < 71 ? Fate.Intangible : pick < 79 ? Fate.Invincible : pick < 83 ? Fate.LogFull
					: pick < 87 ? Fate.Expired : pick < 91 ? Fate.Lost : pick < 95 ? Fate.Countered : Fate.TimedOut;
			int delay = verdict == Fate.TimedOut ? 1000 : r.Next(10) == 0 ? r.Next(2, 6) : 1;
			engine.Pending[applying] = (verdict, delay, true);
			return 0;
		};
		var results = new HitTickBrain.FlushResult[Victims];
		var fates = new Fate[Victims];
		uint frame = start;
		uint swing = 1, serial = 1000;
		var shotSerial = new uint[6];
		for (int i = 0; i < shotSerial.Length; i++) shotSerial[i] = ++serial;
		var seenProtected = new bool[Victims];
		var seenShield = new bool[Victims];
		for (int step = 0; step < length; step++, frame = unchecked(frame + 1))
		{
			// uint.MaxValue is the class's "no frame" mark (Resolve's default, the tiles' and lava's memory): the one value it cannot count.
			if (frame == uint.MaxValue) frame = 0;
			frames++;
			where = $"seed {seed} option {option} perSlot {perSlot} step {step} frame {frame}";
			// ---- the engine steps
			for (int v = 0; v < Victims; v++)
			{
				var p = engine.Pending[v];
				seenProtected[v] = set.Brains[v].IsNpcProtected(frame);
				seenShield[v] = set.Brains[v].IsShieldWindow(frame);
				if (!p.Live || --p.Delay > 0) { engine.Pending[v] = p; continue; }
				int scope = Scope(v);
				ref MtbHitStats s = ref engine.Stats[scope];
				switch (p.Verdict)
				{
					case Fate.Applied: s.Applied++; break;
					case Fate.Shielded: s.Shielded++; break;
					case Fate.ShieldHit: s.Shielded++; s.ShieldRecorded++; break;
					case Fate.Countered: s.Shielded++; engine.Countered[scope]++; break;
					case Fate.Intangible: s.Intangible++; break;
					case Fate.Invincible: s.Invincible++; break;
					case Fate.LogFull: s.LogFull++; break;
					case Fate.Expired: s.Expired++; break;
					case Fate.Lost: s = default; break;   // the engine was recreated
				}
				engine.Pending[v] = default;
			}
			set.Resolve(stats, perSlot, fates, frame);
			for (int v = 0; v < Victims; v++)
			{
				Model m = models[v];
				Fate f = fates[v];
				Check(f == Fate.None || m.InFlight, "a verdict without a hit in flight");
				if (!m.InFlight) continue;
				m.Age++;
				if (f == Fate.Pending) { Check(m.Age < 6, "pending for ever"); continue; }
				Check(f != Fate.None, "a hit in flight without a verdict");
				fateSeen[(int)f]++;
				m.InFlight = false;
				engine.Pending[v] = default;   // given up: a later verdict is nobody's
				if (f == Fate.Applied)
				{
					bodyHits++;
					if (m.Shares(m.Winner) && option > 0) { m.Body = frame; m.BodyLength = option; m.LastBodyHit = frame; }
					Check(!m.ShieldOnlyInFlight, "a shield-only hit did damage");
				}
				else if (f == Fate.ShieldHit) { shieldHits++; m.OnShield = frame; m.LastShieldHit = frame; }
				if ((f == Fate.Applied || f == Fate.Countered) && m.Winner.Continuous) { streamHits++; m.Stream = frame; }
				if (f is not (Fate.Applied or Fate.Countered or Fate.ShieldHit))
				{
					m.Spend(m.Winner, 0, back: true);
					foreach (var l in m.Losers) m.Spend(l, 0, back: true);
					Check(!set.Brains[v].IsSpent(m.Winner, frame, int.MaxValue), "a rejected hit spent its source (" + f + " " + m.Winner + ")");
					foreach (var l in m.Losers)
						Check(!set.Brains[v].IsSpent(l, frame, int.MaxValue), "a rejected hit spent a loser (" + f + " " + l + ")");
					Check(set.Brains[v].IsNpcProtected(frame) == seenProtected[v] && set.Brains[v].IsShieldWindow(frame) == seenShield[v],
						"a rejected hit changed a window (" + f + ")");
				}
				m.Losers.Clear();
			}
			// ---- a new life, an enemy's new swing, dead projectiles
			for (int v = 0; v < Victims; v++)
			{
				Model m = models[v];
				HitTickBrain b = set.Brains[v];
				if (r.Next(700) == 0)
				{
					b.ClearNpcProtection();
					m.Body = m.OnShield = m.Stream = m.LastBodyHit = m.LastShieldHit = null;
					Check(!b.IsNpcProtected(frame) && !b.IsShieldWindow(frame) && !b.IsContinuousWindow(frame), "a new life starts without windows");
				}
				if (r.Next(20) == 0) { int n = r.Next(Npcs); b.ClearNpcSpent(n); m.Npc[n] = false; }
				if (r.Next(300) == 0) { b.ForgetProjectiles(_ => true); m.Shots.Clear(); }
				if (r.Next(25) == 0) m.Shield = !m.Shield;
				Check(b.IsNpcProtected(frame) == Model.Within(m.Body, frame, m.BodyLength), "body window " + v);
				Check(b.IsShieldWindow(frame) == Model.Within(m.OnShield, frame, ShieldFrames), "shield window " + v);
				Check(b.IsContinuousWindow(frame) == Model.Within(m.Stream, frame, StreamFrames), "stream window " + v);
				m.Offers.Clear();
			}
			// ---- this tick's attacks
			if (r.Next(14) == 0) swing = ++serial;
			if (r.Next(10) == 0) shotSerial[r.Next(shotSerial.Length)] = ++serial;   // a projectile slot recycled
			int attacks = r.Next(6);
			for (int a = 0; a < attacks; a++)
			{
				var kind = (Src)r.Next(9);
				int i = r.Next(shotSerial.Length);
				int window = kind switch { Src.Swing or Src.Shot => int.MaxValue, Src.Piercer => 12, Src.Summon => 30, _ => 1 + r.Next(30) };
				HitSourceId id = kind switch
				{
					Src.Swing => new(HitBridgeLogic.KindTerrarian, -1, swing, 0),
					Src.Shot or Src.Piercer or Src.Summon => new(HitBridgeLogic.KindTerrarian, i, shotSerial[i], 0),
					Src.Npc => HitSourceId.Npc(r.Next(Npcs)),
					Src.EnemyShot => HitSourceId.Projectile(i, shotSerial[i], 1),
					Src.Stream => HitSourceId.Projectile(10 + i, shotSerial[i], -1, true),
					Src.Tiles => HitSourceId.Tiles(),
					_ => HitSourceId.Lava(),
				};
				float kb = r.Next(5);
				int damage = r.Next(1, 40);
				int target = r.Next(3) == 0 ? r.Next(Victims) : -1;
				for (int v = 0; v < Victims; v++)
				{
					if (target >= 0 && v != target) continue;
					Model m = models[v];
					bool shieldOnly = m.Shield;
					// HitBridge.OfferTo: a raised shield never lets tiles or lava through.
					if (shieldOnly && !HitBridgeLogic.ShieldTakesHit(id.Kind)) continue;
					var hit = new MtbIncomingHit { Damage = damage, VictimSlot = v % 4, VictimSub = v / 4, Flags = shieldOnly ? HitBridgeNative.HiShieldOnly : 0 };
					bool protectedNow = m.Shares(id) && Model.Within(m.Body, frame, m.BodyLength);
					bool stream = id.Continuous && Model.Within(m.Stream, frame, StreamFrames);
					bool shield = (m.Shares(id) || id.Continuous || shieldOnly) && Model.Within(m.OnShield, frame, ShieldFrames);
					bool twice = (id.Kind == HitBridgeLogic.KindProjectile || id.Kind == HitBridgeLogic.KindTerrarian) && m.Offers.Exists(o => o.Id.Equals(id));
					bool expected = !(protectedNow || stream || shield || twice || m.Spent(id, frame, window));
					bool got = set.Brains[v].Offer(id, in hit, kb, damage, frame, window);
					Check(got == expected, $"offer of {id} to {v}: {got}, expected {expected} (body {protectedNow} stream {stream} shield {shield} twice {twice})");
					if (got) { m.Offers.Add((id, window, shieldOnly, kb, damage)); acceptedOffers++; }
					else refusedOffers++;
				}
			}
			// ---- the tick is over
			if (r.Next(200) == 0) { set.DiscardCandidates(); foreach (var m in models) m.Offers.Clear(); }
			refuse = r.Next(50) == 0;
			bool anyBefore = Array.Exists(models, m => m.InFlight);
			set.Flush(frame, apply, stats, perSlot, results);
			int inFlight = 0;
			for (int v = 0; v < Victims; v++)
			{
				Model m = models[v];
				var res = results[v];
				Check(res.Candidates == m.Offers.Count, "candidates " + v);
				if (res.Queued)
				{
					Check(!m.InFlight && !refuse, "queued over a hit in flight");
					var best = m.Offers[0];
					foreach (var o in m.Offers)
						if (o.Kb > best.Kb || (o.Kb == best.Kb && o.Damage > best.Damage)) best = o;
					Check(res.Winner.Equals(best.Id), "the strongest hit of the tick wins");
					// The invariants, stated apart from the model.
					if (!best.Id.Continuous && m.Shares(best.Id) && m.LastBodyHit is uint hitAt)
						Check(unchecked(frame - hitAt) >= (uint)option, $"two body hits {unchecked(frame - hitAt)} frames apart, option {option}");
					if ((m.Shares(best.Id) || best.Id.Continuous || best.ShieldOnly) && m.LastShieldHit is uint onShield)
						Check(unchecked(frame - onShield) >= ShieldFrames, $"a hit {unchecked(frame - onShield)} frames after one on the shield");
					m.Winner = best.Id;
					m.ShieldOnlyInFlight = best.ShieldOnly;
					m.InFlight = true;
					m.InFrame = frame;
					m.Age = 0;
					m.Spend(best.Id, frame);
					foreach (var o in m.Offers)
					{
						if (o.Id.Equals(best.Id) || best.Id.Continuous || o.Id.Continuous) continue;
						m.Spend(o.Id, frame);
						m.Losers.Add(o.Id);
					}
				}
				else if (m.Offers.Count > 0)
					Check(res.Busy || (refuse && res.Rc == HitBridgeNative.E_HIT_QUEUE), "offers dropped without a reason");
				if (m.InFlight) inFlight++;
				Check(set.Brains[v].InFlight == m.InFlight, "in flight " + v);
				Check(set.Brains[v].CandidateCount == 0, "offers left over");
			}
			Check(perSlot || inFlight <= 1, "two hits in flight with one set of engine counters");
			if (r.Next(900) == 0)
			{
				set.AbortInflight();
				for (int v = 0; v < Victims; v++)
				{
					Model m = models[v];
					if (!m.InFlight) continue;
					m.InFlight = false;
					engine.Pending[v] = default;
					m.Spend(m.Winner, 0, back: true);
					foreach (var l in m.Losers) m.Spend(l, 0, back: true);
					m.Losers.Clear();
				}
			}
		}
	}

	// ================================================================ TerrarianHold

	static void Holds()
	{
		var r = new Random(77);
		var hold = new TerrarianHold();
		int slot = 0, age = 0, lastPummel = 0, pummels = 0, struggles = 0;
		bool cpu = false, jumpWas = false;
		float pDirection = 0, pAttack = 0, pJump = 0;
		var seen = new long[4];
		long held = 0, early = 0;
		for (int step = 0; step < 200000; step++)
		{
			frames++;
			where = $"hold step {step} slot {slot} age {age} cpu {cpu}";
			if (slot == 0)
			{
				Check(hold.Slot == 0 && hold.Step(r.Next(2) == 0, true, true) == TerrarianHold.Action.Release, "nothing happens without a hold");
				if (r.Next(3) != 0) continue;
				int who = r.Next(1, 4);
				if (r.Next(5) == 0) hold.Struggle();   // a jump before the catch
				Check(!hold.Begin(0) && !hold.Begin(4), "only fighters 1..3");
				Check(hold.Begin(who) && hold.Slot == who, "he can be grabbed again");
				(slot, age, lastPummel, pummels, struggles) = (who, 0, 0, 0, 0);
				cpu = r.Next(2) == 0;
				int style = r.Next(4);   // passive, mashing everything, random, only jumping
				(pDirection, pAttack, pJump) = style switch { 0 => (0f, 0f, 0f), 1 => (.9f, .9f, .9f), 2 => (.03f, .4f, .2f), _ => (0f, .5f, .8f) };
				continue;
			}
			held++;
			Check(!hold.Begin(r.Next(1, 4)) && hold.Slot == slot, "one owner");
			bool jump = r.NextDouble() < pJump;
			if (jump && !jumpWas) { hold.Struggle(); struggles++; }
			jumpWas = jump;
			bool direction = r.NextDouble() < pDirection, attack = r.NextDouble() < pAttack;
			if (r.Next(500) == 0) { hold.Clear(); slot = 0; continue; }   // a death, a hit on the grabber
			var action = hold.Step(cpu, direction, attack);
			age++;
			seen[(int)action]++;
			Check(age <= 64 && (age < 64 || action == TerrarianHold.Action.Release), "over in 64 steps");
			Check((age + 12 * struggles >= 64) == (action == TerrarianHold.Action.Release), "release by age and struggling");
			if (action != TerrarianHold.Action.Release)
			{
				if (age < 8) Check(action == TerrarianHold.Action.Wait, "no hit while catching");
				if (cpu && age >= 8) Check((age >= 28) == (action == TerrarianHold.Action.Throw), "a CPU throws at 28");
				if (!cpu && age >= 8) Check(direction == (action == TerrarianHold.Action.Throw), "a human throws with a direction");
			}
			if (action == TerrarianHold.Action.Pummel)
			{
				Check(age < 54 && (cpu || attack) && (lastPummel == 0 || age - lastPummel >= 16) && ++pummels <= 3, "pummels are spaced");
				lastPummel = age;
			}
			// HALLAZGO (glue, not asserted): TerrarianGrab.Step leaves immuneTime 4 after a pummel and Duel.Hurt refuses an immune player,
			// so a throw this soon does no damage and starts no recovery.
			if (action == TerrarianHold.Action.Throw && lastPummel > 0 && age - lastPummel < 4) early++;
			if (action is TerrarianHold.Action.Release or TerrarianHold.Action.Throw)
			{
				hold.Clear();   // TerrarianGrab.Step: Cancel before the throw's hit
				slot = 0;
				Check(hold.Slot == 0 && hold.Step(cpu, true, true) == TerrarianHold.Action.Release, "no hit after letting go");
			}
		}
		for (int a = 0; a < 4; a++) Check(seen[a] > 500, "hold action " + (TerrarianHold.Action)a);
		Console.WriteLine($"hold: held frames {held}, pummels {seen[1]}, throws {seen[2]}, releases {seen[3]}");
		Console.WriteLine($"HALLAZGO hold: {early} throws came under 4 ticks after a pummel (they would do nothing: TerrarianGrab.cs, immuneTime = 4)");
	}

	// ================================================================ TerrarianPvpPolicy.Immunity

	// The order inside Player.Update: PreUpdate (the engine step, so the fighters' hits: refused while immune), SetControls (the duel's
	// stun counts down and blocks), UpdateImmunity (immuneTime counts down, immune ends at 0).
	static void Immunity()
	{
		int min = int.MaxValue;
		long hits = 0;
		for (int seed = 0; seed < 90; seed++)
		{
			var r = new Random(5000 + seed);
			int attackers = 1 + seed % 3, mode = seed / 3 % 3;   // every tick at maximum stun, every tick at random stun, random
			int stun = 0, immuneTime = 0, free = 0;
			bool immune = false, first = true;
			for (int t = 0; t < 2000; t++)
			{
				frames++;
				where = $"immunity seed {seed} tick {t}";
				for (int a = 0; a < attackers; a++)
				{
					if (mode == 2 && r.Next(12) != 0) continue;
					if (immune) continue;
					if (!first) { Check(free >= 15, $"only {free} ticks to act between two hits"); min = Math.Min(min, free); }
					first = false;
					free = 0;
					hits++;
					immune = true;
					immuneTime = TerrarianPvpPolicy.Immunity(0);
					if (mode == 0 || r.Next(5) != 0)   // a hit with knockback
					{
						stun = Math.Clamp(mode == 0 ? 500 : r.Next(-5, 200), 0, 60);
						immuneTime = TerrarianPvpPolicy.Immunity(stun);
					}
				}
				if (stun > 0) stun--; else free++;
				if (immune && --immuneTime <= 0) immune = false;
			}
		}
		Check(hits > 2000, "hits");
		Console.WriteLine($"immunity: {hits} hits, fewest ticks to act between two = {min}");
	}

	// ================================================================ TerrarianCpuRules

	static int Accept(ref MtbIncomingHit hit) => 0;

	static void Shields()
	{
		var r = new Random(9);
		// Random inputs: the shield only with a threat, on the ground and with shield to spare; Decide never presses it.
		for (int i = 0; i < 200000; i++)
		{
			int level = r.Next(-2, 14);
			uint frame = (uint)r.NextInt64(0, 1L << 32);
			bool threat = r.Next(2) == 0, air = r.Next(2) == 0;
			float shield = r.Next(10) == 0 ? float.NaN : r.Next(5) == 0 ? TerrarianCpuRules.ShieldReserve : (float)r.NextDouble() * 60;
			where = $"shields level {level} frame {frame} threat {threat} air {air} shield {shield}";
			if (TerrarianCpuRules.Shields(level, frame, threat, air, shield))
				Check(threat && !air && shield > 18, "shield in the air, without a threat or almost spent");
			float dx = r.Next(20) == 0 ? float.NaN : r.Next(-900, 900), dy = r.Next(-900, 900);
			var pad = TerrarianCpuRules.Decide(level, frame, dx, dy, air, r.Next(2) == 0, r.Next(2) == 0, r.Next(2) == 0, r.Next(2) == 0 ? 1 : -1,
				r.Next(2) == 0, r.Next(-1, 2), r.Next(2) == 0, r.Next(2) == 0);
			Check((pad.Buttons & PadButton.R) == 0 && pad.TriggerR == 0 && Math.Abs(pad.StickX) <= 80 && Math.Abs(pad.StickY) <= 80, "the chase pad");
		}
		// The choice holds through each block of 24 frames; no level covers every block.
		for (int level = 1; level <= 9; level++)
		{
			int run = 0, longest = 0;
			bool was = false;
			for (uint f = 0; f < 24 * 20000; f++)
			{
				bool up = TerrarianCpuRules.Shields(level, f, true, false, 60);
				if (f % 24 != 0 && up != was) Check(false, "the shield flickers at level " + level + " frame " + f);
				was = up;
				run = up ? run + 1 : 0;
				longest = Math.Max(longest, run);
			}
			where = "level " + level;
			Check(longest <= 24 * 24, "covered for ever: " + longest + " frames in a row");
		}
		// The closed loop of TerrarianCpu.Pads: the real arbiter gives the recovery (HitBridge.Recovering), a model gives the shield's
		// health (60, -0.28 a frame up, +0.07 down, -10 a hit on it). The Terrarian threatens every frame.
		foreach (bool lands in new[] { true, false })
		{
			int worst = 0, shortest = 0;
			long blinks = 0, atReserve = 0, ups = 0, onShield = 0, onBody = 0;
			for (int level = 1; level <= 9; level++)
				for (int i = 1; i <= 3; i++)
				{
					var brain = new HitTickBrain(8) { NpcHitInvulnerabilityFrames = 120 };
					var stats = new MtbHitStats();
					float health = 60, before = 60;
					int run = 0;
					uint use = 1;
					bool shieldOnly = false, flight = false;
					for (uint f = 0; f < 6000; f++)
					{
						frames++;
						if (flight)
						{
							if (shieldOnly) { stats.Shielded++; stats.ShieldRecorded++; health = Math.Max(0, health - 10); onShield++; }
							else { stats.Applied++; onBody++; }
							brain.Resolve(in stats, f);
							flight = false;
						}
						uint ahead = f + TerrarianCpuRules.ShieldLead;
						bool recovering = brain.IsNpcProtected(ahead) || brain.IsShieldWindow(ahead);
						bool up = TerrarianCpuRules.Shields(level, f + (uint)(11 * i), !recovering, false, health, run > 0);
						if (up && run == 0) before = health;
						health = up ? Math.Max(0, health - .28f) : Math.Min(60, health + .07f);
						if (up) { run++; ups++; worst = Math.Max(worst, run); }
						else
						{
							if (run > 0 && run < 6) { blinks++; if (before < TerrarianCpuRules.ShieldReserve + .5f) atReserve++; }
							if (run > 0 && (shortest == 0 || run < shortest)) shortest = run;
							run = 0;
						}
						if (!lands) continue;
						if (f % 20 == 0) use++;
						var hit = new MtbIncomingHit { Damage = 10, Flags = up ? HitBridgeNative.HiShieldOnly : 0 };
						if (brain.Offer(new HitSourceId(HitBridgeLogic.KindTerrarian, -1, use, 0), in hit, 1, 30, f, int.MaxValue))
						{
							flight = brain.Flush(f, Accept, stats).Queued;
							shieldOnly = up;
						}
					}
				}
			where = "closed loop, attacks land " + lands;
			// With hits landing on it, the shield comes down inside the 60-frame window. Without, it lasts at most until the reserve.
			Check(worst <= (lands ? 24 * 3 : 151), "covered for too long: " + worst);
			Check(ups > 0 && (!lands || (onShield > 100 && onBody > 100)), "the loop blocks and gets hit");
			Console.WriteLine($"cpu shield, attacks {(lands ? "land" : "whiff")}: longest {worst}, shortest {shortest}, raises under 6 frames {blinks} ({atReserve} at the reserve), " +
				$"frames up {ups}, hits on shield {onShield}, on body {onBody}");
			// A choice block ending or starting beside a recovery window still gives a few short raises; at the reserve there are none.
			Check(atReserve == 0, "a worn shield flickers: " + atReserve);
		}
	}
}
