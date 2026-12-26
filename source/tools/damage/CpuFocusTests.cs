// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Fighters;

// cpu-focus phase A (suite cpufocus, run_private.py). The pure rules of a CPU's automatic focus on a Terraria enemy: the gate (the captured
// option x the mode x single player x the role x a fighter that plays), the director (choose, keep, drop; deterministic; cheap), and the
// projectile aim decision (enemy or fighter, option off, multiplayer, a projectile that is not a laser). Terraria-free: the real
// CpuEnemyFocus.cs and CpuEnemyPolicy.cs are linked. The cpufocus-* controls (cpufocus_jobs.py) each put one rule back and must fail here.
static class CpuFocusTests
{
	static int checks, failed;

	static void Check(bool ok, string name)
	{
		checks++;
		if (!ok)
		{
			failed++;
			Console.WriteLine("FAIL " + name);
		}
	}

	/// <summary>A scripted Terraria: 200 enemies (default = not eligible), a set of enemies whose tile line of sight is blocked, a probe counter.</summary>
	sealed class World : ICpuFocusWorld
	{
		public readonly FocusNpc[] Npcs = new FocusNpc[200];
		public readonly HashSet<int> Blocked = new();
		public int Probes;
		public int NpcCount => Npcs.Length;
		public FocusNpc Npc(int id) => Npcs[id];
		public bool LineClear(int id, float fromX, float fromY) { Probes++; return !Blocked.Contains(id); }
		public void Put(int id, float x, float y, int category = 0, ulong generation = 1, bool eligible = true, int group = -1) => Npcs[id] = new FocusNpc(id, generation, x, y, category, eligible, group);
		public void Remove(int id) => Npcs[id] = default;
	}

	const float X = 1000f, Y = 1000f;

	/// <summary>The director over a scripted world for one slot; <see cref="Step"/> advances the engine step by one.</summary>
	sealed class Rig
	{
		public readonly CpuFocusDirector Dir = new();
		public readonly World W = new();
		public long Now;
		public long Life = 1;
		public bool Active = true;
		public float FromX = X, FromY = Y;
		public bool Run(int slot = 0, int steps = 1)
		{
			bool has = false;
			for (int i = 0; i < steps; i++)
				has = Dir.Step(slot, Now++, Life, Active, FromX, FromY, W);
			return has;
		}
		/// <summary>Steps until the first review of this slot (the director picks only on a review step).</summary>
		public bool RunToReview(int slot = 0) => Run(slot, CpuFocusRules.ReviewEvery);
	}

	static int Main(string[] args)
	{
		if (args.Length >= 3)
			Wiring(args[0], args[1], args[2]);
		Gate();
		Choose();
		Rotation();
		Worms();
		KeepAndSwitch();
		Drop();
		Lives();
		Independence();
		Cost();
		Determinism();
		Aim();
		Guard();
		Console.WriteLine($"CPU FOCUS TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	// ------------------------------------------------------------------ the glue no suite compiles, read as text (the paths come from run_private.py)

	static void Wiring(string match, string cssHost, string dummies)
	{
		string m = File.ReadAllText(match), h = File.ReadAllText(cssHost), d = File.ReadAllText(dummies);
		// the session captures the option the screen reads: one property, used by the capture and by the screen
		Check(m.Contains("public static bool CpuEnemiesOption => ModContent.GetInstance<ExperimentalConfig>()?.TerrasmashCpuEnemies == true;"),
			"wiring: the option is read from the Experimental page's TerrasmashCpuEnemies, false when the config is missing");
		Check(m.Contains("CpuEnemySession.Capture(CpuEnemiesOption, Mode == TerrasmashMode.Terrasmash);"), "wiring: the session captures that same property");
		// the start keeps the CPU ports only while the option is still on, and before the closer runs
		int clear = m.IndexOf("plan.TerrasmashCpus &= CpuEnemiesOption;", StringComparison.Ordinal);
		int close = m.IndexOf("plan.ExcludeTerrasmashCpus();", clear < 0 ? 0 : clear, StringComparison.Ordinal);
		Check(clear > 0 && close > clear, "wiring: Begin ANDs the plan's option with the live one before it closes the CPU ports");
		Check(h.Contains("TerrasmashCpus = TerrasmashSystem.CpuEnemiesOption"), "wiring: the character screen opens with the option as it stands");
		Check(d.Contains("CpuAiGate.LevelFor(plan.Mode, human, plan.CpuLevels[p], CpuNative.Available, plan.TerrasmashCpus)"), "wiring: the creation gives Terrasmash's CPU its level through the option");
		Check(d.Contains("TerrasmashSystem.Mode, CpuNative.Available, TerrasmashSystem.Plan?.TerrasmashCpus == true)"), "wiring: the hand-over line follows the plan's option");
	}

	// ------------------------------------------------------------------ the gate: option x mode x single player x role x a fighter that plays

	static void Gate()
	{
		// the session is the option captured at a Terrasmash start: open only for On inside Terrasmash
		foreach (bool optionOn in new[] { false, true })
			foreach (bool terrasmash in new[] { false, true })
			{
				CpuEnemySession.Capture(optionOn, terrasmash);
				bool open = CpuEnemySession.Open;
				Check(open == (optionOn && terrasmash), $"the session is open only for option on + Terrasmash (option {optionOn}, Terrasmash {terrasmash})");
				foreach (bool single in new[] { false, true })
					foreach (bool cpu in new[] { false, true })
						foreach (bool acts in new[] { false, true })
							Check(CpuFocusRules.Active(open, single, cpu, acts) == (optionOn && terrasmash && single && cpu && acts),
								$"focus gate: option {optionOn}, Terrasmash {terrasmash}, single {single}, CPU {cpu}, plays {acts}");
			}
		CpuEnemySession.Clear();
		Check(!CpuEnemySession.Open && !CpuFocusRules.Active(CpuEnemySession.Open, true, true, true), "a cleared session holds no focus");
		Check(CpuFocusRules.Acts(1, 14) && CpuFocusRules.Acts(1, 400), "a fighter in an ordinary action plays");
		Check(!CpuFocusRules.Acts(0, 14), "a fighter that does not exist does not play");
		bool anyBodyless = false;
		for (int action = 0; action <= 13; action++)
			anyBodyless |= CpuFocusRules.Acts(1, action);
		Check(!anyBodyless && !CpuFocusRules.Acts(1, -1), "Dead*, Sleep and Rebirth (0..13) are not playing, nor is a negative action");
		// the roster ids the first slice names are Fox and Falco's
		Check(MeleeRoster.ByName("FOX").Css == CpuFocusRules.FoxCss && MeleeRoster.ByName("FALCO").Css == CpuFocusRules.FalcoCss, "the first slice names Fox's and Falco's CharacterKind");
		int supported = 0;
		foreach (var e in MeleeRoster.All)
			if (CpuFocusRules.AimsProjectile(e.Css))
			{
				supported++;
				Check(e.Name == "FOX" || e.Name == "FALCO", "only Fox and Falco are in the first slice: " + e.Name);
			}
		Check(supported == 2, "exactly two of the 26 fighters aim in the first slice: " + supported);
	}

	// ------------------------------------------------------------------ choose

	static void Choose()
	{
		var r = new Rig();
		r.W.Put(10, X + 300, Y);
		// slot 0 reviews on steps 0, 12, 24 ...: the first step is a review and picks at once
		Check(r.Run(0, 1) && r.Dir.NpcOf(0) == 10, "slot 0 picks an enemy in range and in sight on its first review step");
		Check(r.Dir.GenerationOf(0) == 1 && r.Dir.LineClearOf(0) && r.Dir.Has(0), "the focus exposes the enemy, its spawn serial and the sight");
		Check(r.Dir.TryGet(0, out int id, out ulong gen, out bool clear) && id == 10 && gen == 1 && clear, "TryGet exposes the same");
		Check(!r.Dir.TryGet(1, out id, out _, out _) && id == -1, "another slot holds nothing");

		// the review is staggered by slot: slot 1 reviews when (step + 1) % 12 == 0
		var s1 = new Rig();
		s1.W.Put(10, X + 300, Y);
		bool early = s1.Run(1, 11);   // steps 0..10
		Check(!early, "slot 1 does not pick before its own review step");
		Check(s1.Run(1, 1) && s1.Dir.NpcOf(1) == 10, "slot 1 picks on step 11 (the stagger)");
		var s2 = new Rig();
		s2.W.Put(10, X + 300, Y);
		Check(!s2.Run(2, 10) && s2.Run(2, 1), "slot 2 picks on step 10");

		// a selection that finds nothing leaves no focus; the next review looks again
		var late = new Rig();
		Check(!late.Run(0, 5), "nothing in range: no focus");
		late.W.Put(20, X + 100, Y);
		Check(!late.Run(0, 7), "an enemy that appears between reviews waits for the next one (steps 5..11)");
		Check(late.Run(0, 1) && late.Dir.NpcOf(0) == 20, "and is taken on the next review step (step 12)");

		// range: 50 tiles = 800 px, inclusive; 801 px is out
		foreach (var (dist, expect) in new[] { (800f, true), (801f, false), (799f, true), (1500f, false) })
		{
			var q = new Rig();
			q.W.Put(5, X + dist, Y);
			Check(q.Run(0, 1) == expect, $"an enemy at {dist} px: focus {expect}");
		}
		var diag = new Rig();
		diag.W.Put(5, X + 600, Y + 600);   // 848 px
		Check(!diag.Run(0, 1), "the range is a circle (600, 600) is 848 px away");

		// line of sight: the nearest enemy behind a wall is skipped, a farther one in the open is taken; all walled: none
		var los = new Rig();
		los.W.Put(1, X + 100, Y); los.W.Put(2, X + 400, Y);
		los.W.Blocked.Add(1);
		Check(los.Run(0, 1) && los.Dir.NpcOf(0) == 2, "the nearest enemy out of sight is skipped for one in sight");
		los.W.Blocked.Add(2);
		var all = new Rig();
		all.W.Put(1, X + 100, Y); all.W.Blocked.Add(1);
		Check(!all.Run(0, 1), "an enemy in range but out of sight is not taken");

		// eligibility: a citizen / dead / friendly (not eligible) is never taken
		var cit = new Rig();
		cit.W.Put(1, X + 50, Y, eligible: false);
		cit.W.Put(2, X + 500, Y);
		Check(cit.Run(0, 1) && cit.Dir.NpcOf(0) == 2, "an ineligible enemy (a citizen) is skipped even when it is the nearest");

		// priority: boss, then elite or boss-head, then the rest; the nearest within a category; the lowest index at equal distance
		var pr = new Rig();
		pr.W.Put(1, X + 100, Y, 0); pr.W.Put(2, X + 600, Y, 3); pr.W.Put(3, X + 300, Y, 2);
		Check(pr.Run(0, 1) && pr.Dir.NpcOf(0) == 2, "a boss farther away beats a normal enemy and an elite");
		pr.W.Remove(2);
		var pr2 = new Rig();
		pr2.W.Put(1, X + 100, Y, 0); pr2.W.Put(3, X + 300, Y, 2);
		Check(pr2.Run(0, 1) && pr2.Dir.NpcOf(0) == 3, "an elite beats a nearer normal enemy");
		var pr3 = new Rig();
		pr3.W.Put(1, X + 400, Y, 1); pr3.W.Put(2, X + 200, Y, 1); pr3.W.Put(3, X + 100, Y, 0);
		Check(pr3.Run(0, 1) && pr3.Dir.NpcOf(0) == 2, "a boss-family enemy beats a nearer normal one; between two, the nearer");
		var near = new Rig();
		near.W.Put(7, X + 500, Y); near.W.Put(3, X - 200, Y + 100); near.W.Put(9, X + 150, Y);
		Check(near.Run(0, 1) && near.Dir.NpcOf(0) == 9, "within a category the nearest by distance wins");
		var tie = new Rig();
		tie.W.Put(8, X + 300, Y); tie.W.Put(4, X - 300, Y); tie.W.Put(6, X, Y + 300);
		Check(tie.Run(0, 1) && tie.Dir.NpcOf(0) == 4, "at equal distance the lowest index wins");

		// a boss out of sight does not hide a normal enemy in the open
		var boss = new Rig();
		boss.W.Put(1, X + 100, Y, 3); boss.W.Blocked.Add(1);
		boss.W.Put(2, X + 500, Y, 0);
		Check(boss.Run(0, 1) && boss.Dir.NpcOf(0) == 2, "priority never skips sight: a walled boss yields to a normal enemy in the open");

		// a fighter that does not move into a non-finite place never takes anything
		var nan = new Rig { FromX = float.NaN };
		nan.W.Put(1, X, Y);
		Check(!nan.Run(0, 1), "a non-finite position of the CPU takes no focus");
		// the source of the cost: a crowd where every enemy is walled picks at most MaxProbes lines of sight
		var crowd = new Rig();
		for (int i = 0; i < 150; i++) { crowd.W.Put(i, X + 20 + i, Y + (i % 7) * 3); crowd.W.Blocked.Add(i); }
		crowd.Run(0, 1);
		Check(crowd.W.Probes <= 8 && crowd.W.Probes == CpuFocusRules.MaxProbes && !crowd.Dir.Has(0),
			"150 walled enemies cost no more than a handful of sight tests: " + crowd.W.Probes);
	}

	// ------------------------------------------------------------------ keep and switch

	static void KeepAndSwitch()
	{
		// a focus is kept 60 steps whatever appears; after that a nearby better one can take over
		var r = new Rig();
		r.W.Put(1, X + 600, Y);
		r.Run(0, 1);
		Check(r.Dir.NpcOf(0) == 1, "starts on enemy 1");
		r.W.Put(2, X + 100, Y);   // much closer
		r.Run(0, 36);             // steps 1..36; reviews at 12, 24, 36
		Check(r.Dir.NpcOf(0) == 1 && r.Dir.HeldSteps(0) == 36, "a closer enemy does not take a focus held less than 60 steps (held " + r.Dir.HeldSteps(0) + ")");
		r.Run(0, 24);             // steps 37..60; review at 48 (held 48 < 60) and 60 (held 60)
		Check(r.Dir.NpcOf(0) == 2, "after 60 held steps a much closer enemy takes the focus (held was " + (r.Dir.HeldSteps(0)) + ")");
		Check(r.Dir.LastEnd(0) == FocusEnd.Switched && r.Dir.HeldSteps(0) <= 1, "the switch is a new focus (the held count restarts)");

		// within the same category it must be 25 % closer: 800 vs 650 (19 % closer) stays; 800 vs 590 (26 % closer) switches
		foreach (var (other, expect) in new[] { (650f, 1), (610f, 1), (590f, 2), (300f, 2) })
		{
			var q = new Rig();
			q.W.Put(1, X + 800, Y);
			q.Run(0, 1);
			q.W.Put(2, X + other, Y);
			q.Run(0, 60);   // reviews at 12..60; held reaches 60 at the step-60 review
			Check(q.Dir.NpcOf(0) == expect, $"focus at 800 px, another at {other} px, after 60 steps: enemy {expect} (got {q.Dir.NpcOf(0)})");
		}
		// a higher category takes over once the time is up, even when it is farther; a lower one never does
		var hi = new Rig();
		hi.W.Put(1, X + 200, Y, 0);
		hi.Run(0, 1);
		hi.W.Put(2, X + 700, Y, 3);
		hi.Run(0, 36);
		Check(hi.Dir.NpcOf(0) == 1, "a boss appearing early does not break the 60 step keep");
		hi.Run(0, 24);
		Check(hi.Dir.NpcOf(0) == 2, "after 60 steps a boss takes the focus from a normal enemy");
		var lo = new Rig();
		lo.W.Put(1, X + 700, Y, 3);
		lo.Run(0, 1);
		lo.W.Put(2, X + 50, Y, 0);
		lo.Run(0, 120);
		Check(lo.Dir.NpcOf(0) == 1, "a lower category never takes the focus, however close");
		// ... not even when the focus is out of sight: it keeps its grace (the aim is suspended), and is let go only after 60 steps
		var grace = new Rig();
		grace.W.Put(1, X + 700, Y, 3);
		grace.W.Put(2, X + 50, Y, 0);
		grace.Run(0, 1);
		grace.Run(0, 70);   // held past the keep time; the boss is in sight
		Check(grace.Dir.NpcOf(0) == 1, "control: the boss is the focus");
		grace.W.Blocked.Add(1);
		grace.Run(0, 12);   // a review with the boss walled off and a normal enemy in the open
		Check(grace.Dir.NpcOf(0) == 1 && !grace.Dir.LineClearOf(0), "a focus out of sight is not swapped for a lower category: it keeps its grace");
		grace.Run(0, 60);
		Check(grace.Dir.NpcOf(0) == 2 && grace.Dir.LastEnd(0) == FocusEnd.NoLineOfSight, "after the grace it is let go and the enemy in the open is taken at the next review: " + grace.Dir.NpcOf(0) + " " + grace.Dir.LastEnd(0));
		// the same enemy again is not a switch
		var same = new Rig();
		same.W.Put(1, X + 300, Y);
		same.Run(0, 200);
		Check(same.Dir.NpcOf(0) == 1 && same.Dir.Switched == 0 && same.Dir.Acquired == 1, "a stable enemy is picked once and kept: acquired " + same.Dir.Acquired + ", switched " + same.Dir.Switched);
	}

	// ------------------------------------------------------------------ drop

	static void Drop()
	{
		// death or despawn: dropped at once (not at the next review)
		var r = new Rig();
		r.W.Put(1, X + 300, Y);
		r.Run(0, 1);
		r.Run(0, 3);   // step 1..3, between reviews
		r.W.Remove(1);
		Check(!r.Run(0, 1) && !r.Dir.Has(0) && r.Dir.LastEnd(0) == FocusEnd.Invalid, "an enemy that dies leaves the focus on the same step: " + r.Dir.LastEnd(0));

		// the same index reborn with another spawn serial is another enemy
		var re = new Rig();
		re.W.Put(1, X + 300, Y, 0, 5);
		re.Run(0, 1);
		re.W.Put(1, X + 310, Y, 0, 6);
		Check(!re.Run(0, 1) && re.Dir.LastEnd(0) == FocusEnd.Recycled, "the same index and a new spawn serial is dropped (recycled): " + re.Dir.LastEnd(0));
		Check(re.Run(0, 12) && re.Dir.NpcOf(0) == 1 && re.Dir.GenerationOf(0) == 6, "and the reborn enemy can be taken afresh at a review");

		// an enemy that stops being eligible (becomes a citizen, friendly, invulnerable, swallowed)
		var inel = new Rig();
		inel.W.Put(1, X + 300, Y);
		inel.Run(0, 1);
		inel.W.Put(1, X + 300, Y, 0, 1, eligible: false);
		Check(!inel.Run(0, 1) && inel.Dir.LastEnd(0) == FocusEnd.Invalid, "an enemy that stops being eligible is dropped");

		// the release radius is wider than the acquisition radius: a held focus at 900 px stays, at 1041 px it goes
		var rad = new Rig();
		rad.W.Put(1, X + 700, Y);
		rad.Run(0, 1);
		rad.W.Put(1, X + 900, Y);
		Check(rad.Run(0, 5) && rad.Dir.NpcOf(0) == 1, "a held focus between 800 and 1040 px stays (hysteresis)");
		rad.W.Put(1, X + 1041, Y);
		Check(!rad.Run(0, 1) && rad.Dir.LastEnd(0) == FocusEnd.OutOfRange, "beyond 65 tiles the focus is let go: " + rad.Dir.LastEnd(0));
		rad.W.Put(1, X + 1040, Y);
		Check(!rad.Run(0, 11), "and 1040 px is still too far to take again (800 px)");

		// sight lost: the focus stays, the aim is suspended (LineClearOf false) for 60 steps, then it is let go
		var los = new Rig();
		los.W.Put(1, X + 300, Y);
		los.Run(0, 1);
		los.W.Blocked.Add(1);
		los.Run(0, 1);
		Check(los.Dir.Has(0) && !los.Dir.LineClearOf(0), "out of sight: the focus is kept and says the line is blocked");
		los.Run(0, 59);
		Check(los.Dir.Has(0) && !los.Dir.LineClearOf(0), "still kept after 60 steps out of sight");
		los.Run(0, 1);
		Check(!los.Dir.Has(0) && los.Dir.LastEnd(0) == FocusEnd.NoLineOfSight, "dropped on the 61st step out of sight: " + los.Dir.LastEnd(0));
		var back = new Rig();
		back.W.Put(1, X + 300, Y);
		back.Run(0, 1);
		back.W.Blocked.Add(1);
		back.Run(0, 50);
		back.W.Blocked.Clear();
		back.Run(0, 1);
		Check(back.Dir.Has(0) && back.Dir.LineClearOf(0), "sight back before the grace ends: the focus is intact and the aim returns");
		back.W.Blocked.Add(1);
		back.Run(0, 50);
		Check(back.Dir.Has(0), "the grace counts from the new loss, not from the first one");

		// the gate closes: the focus is released and nothing is taken again
		var off = new Rig();
		off.W.Put(1, X + 300, Y);
		off.Run(0, 1);
		off.Active = false;
		Check(!off.Run(0, 1) && off.Dir.LastEnd(0) == FocusEnd.Inactive, "an inactive slot (KO, option off, multiplayer) is released: " + off.Dir.LastEnd(0));
		Check(!off.Run(0, 48), "and takes nothing while inactive");
		off.Active = true;
		Check(off.Run(0, 12) && off.Dir.NpcOf(0) == 1, "back in play it takes an enemy at its next review");
		off.Dir.Clear();
		Check(!off.Dir.Has(0) && off.Dir.Acquired == 0, "Clear forgets every focus and the counters");
		// a new place that is not finite
		var bad = new Rig();
		bad.W.Put(1, X + 300, Y);
		bad.Run(0, 1);
		bad.FromX = float.PositiveInfinity;
		Check(!bad.Run(0, 1) && bad.Dir.LastEnd(0) == FocusEnd.Invalid, "a position that is not finite releases the focus");
	}

	// ------------------------------------------------------------------ the fighter's life

	static void Lives()
	{
		var r = new Rig();
		r.W.Put(1, X + 300, Y);
		r.Run(0, 1);
		r.Life = 2;   // re-created (a respawn, a resync): another fighter
		r.Run(0, 1);
		Check(!r.Dir.Has(0) && r.Dir.LastEnd(0) == FocusEnd.NewLife, "a new life of the fighter drops the focus: " + r.Dir.LastEnd(0));
		Check(r.Run(0, 12) && r.Dir.NpcOf(0) == 1, "and the new life takes its own at its next review");
		// a slot out of range is a no-op
		Check(!r.Dir.Step(-1, 0, 1, true, X, Y, r.W) && !r.Dir.Step(4, 0, 1, true, X, Y, r.W) && !r.Dir.Step(0, 0, 1, true, X, Y, null), "a bad slot or no world takes no focus");
		Check(!r.Dir.Has(-1) && !r.Dir.Has(9) && r.Dir.NpcOf(7) == -1 && r.Dir.GenerationOf(7) == 0 && !r.Dir.LineClearOf(7), "a bad slot exposes nothing");
	}

	// ------------------------------------------------------------------ three CPUs

	static void Independence()
	{
		var w = new World();
		var d = new CpuFocusDirector();
		// three CPUs in different places, three enemies near each one; each takes the nearest to itself
		float[] cx = { 1000, 4000, 7000 };
		for (int i = 0; i < 3; i++) w.Put(10 + i, cx[i] + 200, Y);
		bool[] has = new bool[4];
		for (int step = 0; step < 24; step++)
			for (int slot = 1; slot <= 3; slot++)
				has[slot] = d.Step(slot, step, 1, true, cx[slot - 1], Y, w);
		Check(has[1] && has[2] && has[3] && d.NpcOf(1) == 10 && d.NpcOf(2) == 11 && d.NpcOf(3) == 12, "three CPUs keep three independent focuses");
		// one dies, the others are untouched
		w.Remove(11);
		d.Step(2, 24, 1, true, cx[1], Y, w);
		Check(!d.Has(2) && d.Has(1) && d.Has(3) && d.NpcOf(1) == 10 && d.NpcOf(3) == 12, "one CPU losing its enemy does not touch the others");
		// two CPUs may focus the same enemy (nothing reserves it)
		var w2 = new World();
		var d2 = new CpuFocusDirector();
		w2.Put(5, X, Y);
		for (int step = 0; step < 12; step++) { d2.Step(1, step, 1, true, X - 100, Y, w2); d2.Step(2, step, 1, true, X + 100, Y, w2); }
		Check(d2.NpcOf(1) == 5 && d2.NpcOf(2) == 5, "two CPUs can share an enemy");
		// releasing one slot does not affect another
		d2.Release(1, FocusEnd.Reset);
		Check(!d2.Has(1) && d2.Has(2) && d2.LastEnd(1) == FocusEnd.Reset, "Release is per slot");
	}

	// ------------------------------------------------------------------ cheap

	static void Cost()
	{
		var r = new Rig();
		for (int i = 0; i < 60; i++) r.W.Put(i, X + 100 + i * 7, Y + (i % 5) * 20, i % 4 == 0 ? 1 : 0);
		for (int i = 0; i < 30; i++) { r.W.Put(100 + i, X + 60 + i * 9, Y - 40, 3, 1, true, 99); if (i % 3 != 0) r.W.Blocked.Add(100 + i); }   // a worm, mostly in a wall
		for (int i = 0; i < 20; i++) { r.W.Put(150 + i, X + 70 + i * 9, Y + 60, 2); r.W.Blocked.Add(150 + i); }                                   // a walled crowd
		r.Run(0, 5000);   // warm up: the JIT and the tiering allocate
		long before = GC.GetAllocatedBytesForCurrentThread();
		r.Run(0, 20000);
		r.Run(1, 20000);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
		Check(allocated == 0, "the director allocates nothing in steady state: " + allocated + " bytes over 40000 steps");
		// the work per step: one validation (one sight test) and a selection every 12 steps with at most MaxProbes tests
		var p = new Rig();
		for (int i = 0; i < 100; i++) p.W.Put(i, X + 50 + i, Y);
		p.Run(0, 1);
		int baseline = p.W.Probes;
		p.Run(0, 11);
		Check(p.W.Probes - baseline == 11, "between reviews a held focus costs one sight test per step: " + (p.W.Probes - baseline) + " in 11 steps");
	}

	// ------------------------------------------------------------------ the same inputs, the same focus

	static void Determinism()
	{
		string Script(int seed)
		{
			var rng = new Random(seed);
			var r = new Rig();
			var log = new System.Text.StringBuilder();
			for (int step = 0; step < 600; step++)
			{
				if (step % 7 == 0) { int id = rng.Next(0, 30); r.W.Put(id, X + rng.Next(-1200, 1200), Y + rng.Next(-600, 600), rng.Next(0, 4), (ulong)rng.Next(1, 3)); }
				if (step % 11 == 0) r.W.Remove(rng.Next(0, 30));
				if (step % 13 == 0) { int id = rng.Next(0, 30); if (r.W.Blocked.Contains(id)) r.W.Blocked.Remove(id); else r.W.Blocked.Add(id); }
				r.Run(0, 1);
				r.Run(2, 1);
				log.Append(r.Dir.NpcOf(0)).Append(',').Append(r.Dir.NpcOf(2)).Append(';');
			}
			return log.ToString();
		}
		for (int seed = 1; seed <= 5; seed++)
			Check(Script(seed) == Script(seed), "the same script gives the same focus sequence (seed " + seed + ")");
		Check(Script(1) != Script(2), "different scripts differ (the test sees the focus move)");
	}

	// ------------------------------------------------------------------ a walled-off enemy never hides one in the open (review finding 1)

	static void Rotation()
	{
		// six priority enemies behind a wall rank above a normal enemy in the open: the seventh is found at the next review, not never
		var r = new Rig();
		for (int i = 1; i <= 6; i++) { r.W.Put(i, X + 100 + i * 10, Y, 2); r.W.Blocked.Add(i); }
		r.W.Put(7, X + 700, Y, 0);
		Check(!r.Run(0, 1) && r.W.Probes == CpuFocusRules.MaxProbes, "six walled elites use the whole review (" + r.W.Probes + " tests) and leave no focus");
		Check(!r.Run(0, 11), "and nothing is taken between reviews");
		Check(r.Run(0, 1) && r.Dir.NpcOf(0) == 7, "the next review goes on after them and takes the enemy in the open: " + r.Dir.NpcOf(0));
		Check(r.W.Probes == CpuFocusRules.MaxProbes + 1, "and costs one more test: " + r.W.Probes);

		// the same with a focus already held: a better enemy that is walled off, then comes out of the wall, is found by the rotating start
		var held = new Rig();
		held.W.Put(1, X + 700, Y, 0);
		held.Run(0, 1);
		Check(held.Dir.NpcOf(0) == 1, "control: the enemy in the open is the focus");
		for (int i = 10; i <= 16; i++) { held.W.Put(i, X + 100 + i, Y, 2); held.W.Blocked.Add(i); }
		held.Run(0, 120);
		Check(held.Dir.NpcOf(0) == 1, "seven walled elites never replace a focus in the open");
		held.W.Blocked.Remove(16);   // the seventh, past the first review's six tests
		held.Run(0, 36);
		Check(held.Dir.NpcOf(0) == 16, "the one that comes out of the wall takes over (a higher category) once the walk reaches it: " + held.Dir.NpcOf(0));

		// thirty walled enemies and the only one in the open ranks last: found in at most ceil(31 / 6) reviews
		var many = new Rig();
		for (int i = 0; i < 30; i++) { many.W.Put(i, X + 50 + i * 5, Y, 1); many.W.Blocked.Add(i); }
		many.W.Put(100, X + 790, Y, 0);
		int reviews = 0;
		while (!many.Dir.Has(0) && reviews < 20) { many.Run(0, CpuFocusRules.ReviewEvery); reviews++; }
		Check(many.Dir.NpcOf(0) == 100 && reviews <= 6, $"the last-ranked enemy in the open is found within 6 reviews ({reviews}) among 30 walled ones");

		// every enemy walled: at most six tests per review for as long as it lasts, never a focus; then one comes out of the wall and the walk finds it
		var wall = new Rig();
		for (int i = 0; i < 20; i++) { wall.W.Put(i, X + 50 + i * 5, Y); wall.W.Blocked.Add(i); }
		int worst = 0;
		for (int review = 0; review < 12; review++)
		{
			int before = wall.W.Probes;
			wall.Run(0, CpuFocusRules.ReviewEvery);
			worst = Math.Max(worst, wall.W.Probes - before);
		}
		Check(!wall.Dir.Has(0) && worst == CpuFocusRules.MaxProbes, "twenty walled enemies: no focus, six tests per review (" + worst + ")");
		wall.W.Blocked.Remove(0);   // the nearest comes out of the wall: the walk wraps and reaches it
		int back = 0;
		while (!wall.Dir.Has(0) && back < 8) { wall.Run(0, CpuFocusRules.ReviewEvery); back++; }
		Check(wall.Dir.NpcOf(0) == 0 && back <= 4, "an enemy that leaves the wall is found within four reviews even after a long walk: " + back);

		// the walk wraps inside one review: after the last enemy it goes on from the top, up to where it began
		var wrap = new Rig();
		for (int i = 0; i < 8; i++) { wrap.W.Put(i, X + 50 + i * 10, Y); wrap.W.Blocked.Add(i); }
		wrap.Run(0, 1);               // the first review tried ranks 0..5
		wrap.W.Blocked.Remove(0);     // the nearest comes out of the wall
		Check(wrap.Run(0, 12) && wrap.Dir.NpcOf(0) == 0, "the second review tries ranks 6 and 7, wraps to the top and finds the nearest in the same review: " + wrap.Dir.NpcOf(0));

		// the cursor belongs to its slot: another CPU's first review starts at the top whatever the first CPU did
		var sep = new Rig();
		for (int i = 1; i <= 6; i++) { sep.W.Put(i, X + 100 + i * 10, Y, 2); sep.W.Blocked.Add(i); }
		sep.W.Put(7, X + 700, Y, 0);
		sep.Run(0, 1);               // slot 0: its first review tried the six
		sep.Run(1, 12);              // slot 1's first review (step 11) also starts at the top and tries the six
		Check(!sep.Dir.Has(1), "a CPU's first review starts at the top whatever another CPU did");
		sep.Run(1, 12);
		Check(sep.Dir.NpcOf(1) == 7, "and its second review finds the seventh: " + sep.Dir.NpcOf(1));

		// a new life sends the walk back to the top
		var top = new Rig();
		for (int i = 1; i <= 6; i++) { top.W.Put(i, X + 100 + i * 10, Y, 2); top.W.Blocked.Add(i); }
		top.W.Put(7, X + 700, Y, 0);
		top.Run(0, 1);               // tried the six; the cursor is after them
		top.W.Blocked.Remove(1);     // the nearest elite is in the open now
		top.Life = 2;
		top.Run(0, 11);
		Check(top.Run(0, 1) && top.Dir.NpcOf(0) == 1, "a new life starts again from the top: " + top.Dir.NpcOf(0));
		// so does a step in which the slot is not in play
		var gap = new Rig();
		for (int i = 1; i <= 6; i++) { gap.W.Put(i, X + 100 + i * 10, Y, 2); gap.W.Blocked.Add(i); }
		gap.W.Put(7, X + 700, Y, 0);
		gap.Run(0, 1);
		gap.W.Blocked.Remove(1);
		gap.Active = false; gap.Run(0, 1); gap.Active = true;   // a KO
		gap.Run(0, 11);
		Check(gap.Run(0, 1) && gap.Dir.NpcOf(0) == 1, "a KO sends it back to the top too: " + gap.Dir.NpcOf(0));
	}

	// ------------------------------------------------------------------ a segmented enemy counts once, and its root need not be a target

	static void Worms()
	{
		// a worm of 20 segments (group 50, its root invulnerable and so not eligible) is a boss behind a wall; a normal enemy stands in the open
		var r = new Rig();
		r.W.Put(50, X + 900, Y, 3, 1, eligible: false, group: 50);
		for (int i = 0; i < 20; i++) { r.W.Put(51 + i, X + 100 + i * 10, Y, 3, 1, true, 50); r.W.Blocked.Add(51 + i); }
		r.W.Put(10, X + 600, Y, 0);
		Check(r.Run(0, 1) && r.Dir.NpcOf(0) == 10, "a walled worm of twenty segments does not hide the enemy in the open: the first review takes it");
		Check(r.W.Probes == 2, "the worm cost one sight test, the enemy one: " + r.W.Probes);

		// the same worm in the open, alone: the focus is a segment (the root cannot be one), the nearest
		var open = new Rig();
		open.W.Put(50, X + 60, Y, 3, 1, eligible: false, group: 50);   // the invulnerable root is the nearest of all
		for (int i = 0; i < 20; i++) open.W.Put(51 + i, X + 100 + i * 10, Y, 3, 1, true, 50);
		Check(open.Run(0, 1) && open.Dir.NpcOf(0) == 51, "an invulnerable root leaves its hittable segments in the pool: the nearest is the focus, never the root: " + open.Dir.NpcOf(0));
		open.Run(0, 300);
		Check(open.Dir.NpcOf(0) == 51 && open.Dir.Acquired == 1, "and it stays on it");

		// a worm whose nearest six segments are in a wall and the others in the open: one segment is tried per review, a different one each time
		var part = new Rig();
		for (int i = 0; i < 8; i++) part.W.Put(51 + i, X + 100 + i * 10, Y, 3, 1, true, 50);
		for (int i = 0; i < 6; i++) part.W.Blocked.Add(51 + i);
		int steps = 0;
		while (!part.Dir.Has(0) && steps < 200) { part.Run(0, 1); steps++; }
		int reviews = (steps - 1) / CpuFocusRules.ReviewEvery + 1;
		Check(part.Dir.Has(0) && part.Dir.NpcOf(0) >= 57 && reviews <= 8, $"a segment in the open is found within eight reviews ({reviews}): {part.Dir.NpcOf(0)}");
		Check(part.W.Probes == reviews, "one sight test per review for the one worm: " + part.W.Probes + " in " + reviews);

		// a worm that shares the review with other enemies: it still costs one test, its turn at a segment comes round again
		var mix = new Rig();
		for (int i = 0; i < 8; i++) mix.W.Put(51 + i, X + 100 + i * 10, Y, 3, 1, true, 50);
		for (int i = 0; i < 6; i++) mix.W.Blocked.Add(51 + i);
		for (int i = 0; i < 3; i++) { mix.W.Put(10 + i, X + 300 + i * 10, Y, 1); mix.W.Blocked.Add(10 + i); }
		reviews = 0;
		while (!mix.Dir.Has(0) && reviews < 20) { mix.Run(0, CpuFocusRules.ReviewEvery); reviews++; }
		Check(mix.Dir.Has(0) && mix.Dir.NpcOf(0) >= 57, $"with walled enemies around it the worm's open segment is still found ({reviews} reviews): {mix.Dir.NpcOf(0)}");

		// a whole worm walled off: no focus, one test per review, no hang
		var shut = new Rig();
		for (int i = 0; i < 10; i++) { shut.W.Put(51 + i, X + 100 + i * 10, Y, 3, 1, true, 50); shut.W.Blocked.Add(51 + i); }
		shut.Run(0, 120);
		Check(!shut.Dir.Has(0) && shut.W.Probes == 10, "a worm wholly in a wall: no focus, one test per review (" + shut.W.Probes + " in 10 reviews)");

		// a worm and a lone enemy of the same category: each is one candidate, ranked by its nearest segment
		var two = new Rig();
		for (int i = 0; i < 5; i++) two.W.Put(51 + i, X + 300 + i * 10, Y, 1, 1, true, 50);
		two.W.Put(9, X + 200, Y, 1);
		Check(two.Run(0, 1) && two.Dir.NpcOf(0) == 9, "the lone enemy at 200 px beats a worm whose nearest segment is at 300 px");

		// the group is a hint: an index outside the table counts as the enemy itself
		var odd = new Rig();
		odd.W.Put(5, X + 100, Y, 0, 1, true, 5000);
		Check(odd.Run(0, 1) && odd.Dir.NpcOf(0) == 5, "a group index outside the table counts as the enemy itself");

		// no hopping among the segments of the worm that is followed while its own segment is in sight
		var hop = new Rig();
		for (int i = 0; i < 10; i++) hop.W.Put(51 + i, X + 500 + i * 20, Y, 3, 1, true, 50);
		hop.Run(0, 1);
		Check(hop.Dir.NpcOf(0) == 51, "control: the focus starts on the nearest segment");
		hop.W.Put(60, X + 100, Y, 3, 1, true, 50);   // another segment of the same worm is now much closer than the one followed
		hop.Run(0, 240);
		Check(hop.Dir.NpcOf(0) == 51 && hop.Dir.Switched == 0, "the focus stays on its segment of the worm: " + hop.Dir.NpcOf(0) + ", switches " + hop.Dir.Switched);
		// ... but a different enemy of the same category that is much closer still takes over after the keep time
		hop.W.Put(9, X + 50, Y, 3);
		hop.Run(0, 24);
		Check(hop.Dir.NpcOf(0) == 9, "another enemy of the category, 25 % closer, still takes the focus: " + hop.Dir.NpcOf(0));
	}

	// ------------------------------------------------------------------ the article guard: nothing but a laser can leave a CPU's hands (review finding 2)

	sealed class Items : ICpuItemView
	{
		public readonly List<(uint Uid, int Owner, int Kind, bool Held)> List = new();
		public bool Whole = true;
		public int Count => List.Count;
		public bool Complete => Whole;
		public uint Uid(int i) => List[i].Uid;
		public int HolderSlot(int i) => List[i].Owner;
		public int Kind(int i) => List[i].Kind;
		public bool Held(int i) => List[i].Held;
		public void Add(uint uid, int owner, int kind, bool held) => List.Add((uid, owner, kind, held));
		public void Remove(uint uid) => List.RemoveAll(x => x.Uid == uid);
		public void Hold(uint uid, bool held) { int i = List.FindIndex(x => x.Uid == uid); List[i] = (uid, List[i].Owner, List[i].Kind, held); }
	}

	// Melee's ItemKind numbers (it/forward.h): Ray Gun 16, Fox's laser 54, Falco's laser 55, Fox's Illusion 56, Peach's turnip 99.
	const int Turnip = 99, RayGun = 16, FoxLaserKind = 54, FalcoLaserKind = 55, FoxIllusion = 56;

	static void Guard()
	{
		Check(CpuFocusRules.ItemKindFoxLaser == 54 && CpuFocusRules.ItemKindFalcoLaser == 55, "the laser kinds are Melee's ItemKind 54 and 55");
		Check(CpuFocusRules.IsLaserKind(FoxLaserKind) && CpuFocusRules.IsLaserKind(FalcoLaserKind), "Fox's and Falco's lasers are lasers");
		bool other = false;
		foreach (int kind in new[] { -1, 0, RayGun, 48, 53, FoxIllusion, 57, Turnip, 136, 137, 207, 1000 }) other |= CpuFocusRules.IsLaserKind(kind);
		Check(!other, "no other kind is a laser (a turnip, a Ray Gun, Fox's Illusion, Kirby's copies...)");

		var g = new CpuArticleGuard();
		var it = new Items();
		for (int slot = 0; slot < 4; slot++) { g.Observe(slot, it); Check(g.IsClear(slot), "an empty list holds nothing back: slot " + slot); }
		Check(!g.IsClear(-1) && !g.IsClear(4) && g.Tracked(9) == 0, "a bad slot is never clear");

		// the CPU picks up a turnip
		it.Add(7, 1, Turnip, true);
		g.Observe(1, it);
		Check(!g.IsClear(1) && g.Tracked(1) == 1, "a turnip in the CPU's hands shuts its aim");
		g.Observe(0, it); g.Observe(2, it);
		Check(g.IsClear(0) && g.IsClear(2) && g.IsClear(3), "and only its own: another slot's aim stays open");
		// ... and throws it: the turnip flies, then lies there; the engine still remembers its last carrier
		it.Hold(7, false);
		g.Observe(1, it);
		Check(!g.IsClear(1), "the released turnip still shuts the aim while it exists");
		for (int i = 0; i < 300; i++) g.Observe(1, it);
		Check(!g.IsClear(1), "for as long as it lies there");
		it.Remove(7);
		g.Observe(1, it);
		Check(g.IsClear(1) && g.Tracked(1) == 0, "the aim opens when the turnip is gone");

		// a held article whose holder the host could not learn may be anyone's: it shuts every slot that looks (only while it is held or listed)
		var unk = new CpuArticleGuard(); var ui = new Items();
		ui.Add(30, CpuArticleGuard.UnknownHolder, Turnip, true);
		unk.Observe(0, ui); unk.Observe(3, ui);
		Check(!unk.IsClear(0) && !unk.IsClear(3), "a held article of unknown holder shuts every slot's aim");
		ui.Remove(30);
		unk.Observe(0, ui);
		Check(unk.IsClear(0) && !unk.IsClear(3), "and opens it when it is gone (slot 3 has not looked again yet)");
		ui.Add(31, CpuArticleGuard.UnknownHolder, FoxLaserKind, true);
		unk.Observe(3, ui);
		Check(unk.IsClear(3), "a laser of unknown holder shuts nothing");

		// a laser, held or flying, never shuts anything; an article the CPU never held does not either
		it.Add(10, 1, FoxLaserKind, false); it.Add(11, 1, FalcoLaserKind, true); it.Add(12, 1, Turnip, false); it.Add(13, 2, Turnip, true); it.Add(14, -1, Turnip, true);
		g.Observe(1, it);
		Check(g.IsClear(1), "its own lasers and articles it never held leave the aim open");
		g.Observe(2, it);
		Check(!g.IsClear(2), "but slot 2 holds a turnip");
		g.Observe(3, it);
		Check(g.IsClear(3), "and an article with no owner shuts nobody's aim");

		// any held article that is not a laser counts: a Ray Gun, Fox's Illusion
		var q = new CpuArticleGuard(); var qi = new Items();
		qi.Add(1, 0, RayGun, true);
		q.Observe(0, qi);
		Check(!q.IsClear(0), "a Ray Gun in hand shuts the aim");
		var q2 = new CpuArticleGuard(); var q2i = new Items();
		q2i.Add(1, 0, FoxIllusion, true);
		q2.Observe(0, q2i);
		Check(!q2.IsClear(0), "any held kind that is not a laser shuts the aim");

		// a list that may be missing articles rules nothing out, and forgets nothing
		var w = new CpuArticleGuard(); var wi = new Items();
		wi.Add(5, 1, Turnip, true);
		w.Observe(1, wi);
		wi.List.Clear(); wi.Whole = false;
		w.Observe(1, wi);
		Check(!w.IsClear(1) && w.Tracked(1) == 1, "a full list does not forget the turnip and the aim stays shut");
		var w2 = new CpuArticleGuard(); var w2i = new Items { Whole = false };
		w2.Observe(1, w2i);
		Check(!w2.IsClear(1), "a full list shuts the aim even when nothing is known");
		w2i.Whole = true;
		w2.Observe(1, w2i);
		Check(w2.IsClear(1), "and it opens when the list is whole again");
		wi.Whole = true;
		w.Observe(1, wi);
		Check(w.IsClear(1), "the turnip that is gone is forgotten once the list is whole");

		// more held articles than the guard can follow shut the aim until the next session
		var o = new CpuArticleGuard(); var oi = new Items();
		for (uint k = 1; k <= 17; k++) oi.Add(k, 1, Turnip, true);
		o.Observe(1, oi);
		oi.List.Clear();
		o.Observe(1, oi);
		Check(!o.IsClear(1), "seventeen articles held at once: the aim stays shut");
		o.Reset();
		Check(o.IsClear(1) && o.Tracked(1) == 0, "Reset (a new session) forgets them");

		// a new session
		it.Add(20, 3, Turnip, true);
		g.Observe(3, it);
		Check(!g.IsClear(3), "slot 3 holds one");
		g.Reset();
		Check(g.IsClear(3), "Reset opens every slot");
		g.Observe(-1, it); g.Observe(9, it); g.Observe(0, null);
		Check(g.IsClear(0) && g.Tracked(0) == 0, "a bad slot or no list is a no-op");

		// two articles at once, one gone
		var two = new CpuArticleGuard(); var ti = new Items();
		ti.Add(1, 1, Turnip, true); ti.Add(2, 1, RayGun, true);
		two.Observe(1, ti);
		Check(two.Tracked(1) == 2, "two articles are followed");
		ti.Remove(1);
		two.Observe(1, ti);
		Check(!two.IsClear(1) && two.Tracked(1) == 1, "one gone, the other still shuts the aim");

		// an article seen twice is followed once
		var dup = new CpuArticleGuard(); var di = new Items();
		di.Add(1, 1, Turnip, true);
		for (int i = 0; i < 40; i++) dup.Observe(1, di);
		Check(dup.Tracked(1) == 1, "the same article seen every step is followed once: " + dup.Tracked(1));

		// no allocation after construction
		var cost = new CpuArticleGuard(); var ci = new Items();
		for (uint k = 1; k <= 10; k++) ci.Add(k, (int)(k % 4), k % 2 == 0 ? Turnip : FoxLaserKind, k % 3 == 0);
		for (int i = 0; i < 2000; i++) cost.Observe(i & 3, ci);
		long before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 20000; i++) cost.Observe(i & 3, ci);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
		Check(allocated == 0, "the guard allocates nothing in steady state: " + allocated + " bytes over 20000 steps");
	}

	// ------------------------------------------------------------------ the projectile aim decision

	static CpuAimRequest Good() => new CpuAimRequest
	{
		SessionOpen = true, SinglePlayer = true, CpuRole = true, FighterActs = true, CharKind = CpuFocusRules.FoxCss,
		Target = FocusTargetKind.Npc, OnlyLaser = true, LineClear = true, DeltaX = 200f, Facing = 1f, AimX = 12.5f, AimY = -3f,
	};

	static void Aim()
	{
		Check(CpuProjectileAim.Decide(Good()) == AimVerdict.Aim, "a Fox CPU of Terrasmash with a seen enemy in front aims");
		var falco = Good(); falco.CharKind = CpuFocusRules.FalcoCss;
		Check(CpuProjectileAim.Decide(falco) == AimVerdict.Aim, "a Falco CPU aims too");

		var r = Good(); r.SessionOpen = false;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Closed, "option off (or another mode): no aim");
		r = Good(); r.SinglePlayer = false;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Closed, "multiplayer: no aim");
		r = Good(); r.CpuRole = false;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Closed, "a human or unknown fighter is not a CPU: no aim from this path");
		r = Good(); r.FighterActs = false;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Closed, "a KO'd fighter: no aim");

		r = Good(); r.Target = FocusTargetKind.Fighter;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.FighterTarget, "a Melee fighter is never aimed at");
		r.LineClear = false;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.FighterTarget, "a fighter target is refused whatever the sight");
		r = Good(); r.Target = FocusTargetKind.None;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.NoFocus, "no focus: no aim");

		foreach (var e in MeleeRoster.All)
		{
			r = Good(); r.CharKind = e.Css;
			var v = CpuProjectileAim.Decide(r);
			bool laser = e.Name == "FOX" || e.Name == "FALCO";
			Check(v == (laser ? AimVerdict.Aim : AimVerdict.Unsupported), $"{e.Name}: {(laser ? "laser aims" : "a projectile that is not a laser is not aimed")} (got {v})");
		}
		r = Good(); r.CharKind = -1;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Unsupported, "no fighter kind: no aim");

		// review finding 2: the engine's aim also turns a turnip a CPU throws, so a fighter that has held any article but a laser is not aimed at all
		r = Good(); r.OnlyLaser = false;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.OtherArticle, "a Fox that has held another article: no aim (the export would turn that article too)");
		r = Good(); r.OnlyLaser = false; r.CharKind = CpuFocusRules.FalcoCss;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.OtherArticle, "and so is Falco");
		var unset = new CpuAimRequest
		{
			SessionOpen = true, SinglePlayer = true, CpuRole = true, FighterActs = true, CharKind = CpuFocusRules.FoxCss,
			Target = FocusTargetKind.Npc, LineClear = true, DeltaX = 200f, Facing = 1f, AimX = 12.5f, AimY = -3f,
		};
		Check(CpuProjectileAim.Decide(unset) == AimVerdict.OtherArticle, "a caller that never asks the article guard gets no aim (the default is shut)");
		r = Good(); r.OnlyLaser = false; r.SessionOpen = false;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Closed, "a closed gate answers Closed before the article rule");
		r = Good(); r.OnlyLaser = false; r.Target = FocusTargetKind.Fighter;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.FighterTarget, "a Melee fighter stays refused before the article rule");
		r = Good(); r.OnlyLaser = false; r.CharKind = 8;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Unsupported, "a fighter that is not in the first slice is Unsupported before the article rule");

		r = Good(); r.LineClear = false;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.LineBlocked, "a wall between: the aim is suspended");
		r = Good(); r.DeltaX = -200f;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Behind, "behind a right-facing fighter: no aim");
		r = Good(); r.DeltaX = -200f; r.Facing = -1f;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Aim, "in front of a left-facing fighter: aim");
		r = Good(); r.DeltaX = 200f; r.Facing = -1f;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Behind, "behind a left-facing fighter: no aim");
		r = Good(); r.DeltaX = 0f;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Aim, "straight above or below counts as in front (the half plane includes the vertical)");
		foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
		{
			r = Good(); r.AimX = bad;
			Check(CpuProjectileAim.Decide(r) == AimVerdict.NotFinite, "aim x " + bad + ": no aim");
			r = Good(); r.AimY = bad;
			Check(CpuProjectileAim.Decide(r) == AimVerdict.NotFinite, "aim y " + bad + ": no aim");
			r = Good(); r.DeltaX = bad;
			Check(CpuProjectileAim.Decide(r) == AimVerdict.NotFinite, "delta x " + bad + ": no aim");
		}
		// the gate is checked first: a closed gate is Closed whatever else is wrong
		r = Good(); r.SessionOpen = false; r.Target = FocusTargetKind.Fighter; r.CharKind = 8; r.LineClear = false; r.AimX = float.NaN;
		Check(CpuProjectileAim.Decide(r) == AimVerdict.Closed, "a closed gate answers Closed before anything else");
	}
}
