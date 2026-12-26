// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;

// Task kirby-stuck (user, 2026-10-23: "despues de usar mucho a kirby ya no me deja mover del punto en el que estoy ... use muchos grabs"):
// the pure rules of the safety nets, outside the mod (no game, no DLL). run_private.py runs it as "kirbystuck-new"; the mutation controls
// (kirbystuck-*-control) put each rule's old behaviour back and must FAIL. Exit code 0 = every TEST passed. Evidence level: synthetic test.
//  1. PhantomLinkPolicy: a park's answer is kept (Refused is not Released), the parked-and-held invariant, the release line that reads the
//     identity BEFORE the lease is cleared, the log gate (once, again after a pause).
//  2. StuckWatchPolicy: 90 steps of "the pad asks, the action runs, the position does not change" report once, again at 300 / 900 / 1800 /
//     3600, and every other reading (moving, no demand, hitlag, locked, holding, a ledge hang or a guard) is not stuck.
//  3. StuckSurroundings: a wall, a wedge between two walls, the rock around the feet, a ceiling.
static class KirbyStuckTests
{
	static int _failed, _count;
	static void Test(string what, bool ok, string detail = "")
	{
		_count++;
		if (!ok) _failed++;
		Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " [" + detail + "]" : "")}");
	}

	static MtbPad Pad(float sx = 0f, float sy = 0f, uint buttons = 0u) => new() { StickX = sx, StickY = sy, Buttons = buttons };
	static MtbFighterState St(int action = 14, float frame = 0f, float x = 0f, float y = 0f, uint gen = 1, float hitlag = 0f)
		=> new() { Exists = 1, Generation = gen, ActionState = action, ActionFrame = frame, PosX = x, PosY = y, HitlagFrames = hitlag };

	static int Main(string[] args)
	{
		Link();
		Gate();
		Watch();
		Surroundings();
		if (args.Length >= 4)
			Wiring(args);
		Console.WriteLine($"KIRBYSTUCK TESTS {_count - _failed}/{_count}, failures {_failed}");
		return _failed == 0 ? 0 : 1;
	}

	// ---------------------------------------------------------------- 1. the phantom pool's bookkeeping

	static void Link()
	{
		const uint made = PhantomLinkPolicy.EntryMade, parked = PhantomLinkPolicy.EntryParked, held = PhantomLinkPolicy.EntryHeld;
		Test("invariant: a made phantom that is parked and still held is the fault", PhantomLinkPolicy.Classify(made | parked | held) == PhantomLinkPolicy.Fault.ParkedButHeld);
		Test("invariant: parked and held by nobody is fine; awake and held is fine; awake and free is fine; a missing entry is nothing",
			PhantomLinkPolicy.Classify(made | parked) == PhantomLinkPolicy.Fault.None && PhantomLinkPolicy.Classify(made | held) == PhantomLinkPolicy.Fault.None
			&& PhantomLinkPolicy.Classify(made) == PhantomLinkPolicy.Fault.None && PhantomLinkPolicy.Classify(parked | held) == PhantomLinkPolicy.Fault.None && PhantomLinkPolicy.Classify(0u) == PhantomLinkPolicy.Fault.None);
		Test("invariant: the bury bit (8) does not matter", PhantomLinkPolicy.Classify(made | parked | held | 8u) == PhantomLinkPolicy.Fault.ParkedButHeld && PhantomLinkPolicy.Classify(made | parked | 8u) == PhantomLinkPolicy.Fault.None);

		Test("park: an engine code below zero is Refused, zero is Parked",
			PhantomLinkPolicy.OutcomeOf(true, true, -71) == PhantomLinkPolicy.ParkOutcome.Refused && PhantomLinkPolicy.OutcomeOf(true, true, -16) == PhantomLinkPolicy.ParkOutcome.Refused
			&& PhantomLinkPolicy.OutcomeOf(true, true, 0) == PhantomLinkPolicy.ParkOutcome.Parked);
		Test("park: a handle that is no phantom, or no engine, asks nothing and says so",
			PhantomLinkPolicy.OutcomeOf(false, true, -71) == PhantomLinkPolicy.ParkOutcome.NotAPhantom && PhantomLinkPolicy.OutcomeOf(true, false, 0) == PhantomLinkPolicy.ParkOutcome.NoEngine
			&& PhantomLinkPolicy.OutcomeOf(false, false, 0) == PhantomLinkPolicy.ParkOutcome.NotAPhantom);
		Test("park: a refused release is not a release; everything else may end the lease",
			!PhantomLinkPolicy.Released(PhantomLinkPolicy.ParkOutcome.Refused) && PhantomLinkPolicy.Released(PhantomLinkPolicy.ParkOutcome.Parked)
			&& PhantomLinkPolicy.Released(PhantomLinkPolicy.ParkOutcome.NotAPhantom) && PhantomLinkPolicy.Released(PhantomLinkPolicy.ParkOutcome.NoEngine));

		string gone = PhantomLinkPolicy.ReleaseLine(0, 0, "Zombie", 37, 4242u, "the enemy is gone", PhantomLinkPolicy.ParkOutcome.Parked, 0, null);
		Test("release line: names the enemy, its index and serial, the reason, and that the phantom was parked (read before the lease is cleared)",
			gone.Contains("Zombie #37") && gone.Contains("serial 4242") && gone.Contains("the enemy is gone") && gone.Contains("phantom parked") && gone.Contains("slot 0") && !gone.Contains("#-1"), gone);
		string bad = PhantomLinkPolicy.ReleaseLine(2, 1, "Slime", 5, 9u, "the grabber or the phantom is gone", PhantomLinkPolicy.ParkOutcome.Refused, -71, "MTB_E_GRAB_BUSY");
		Test("release line: a refused park says NOT parked and why; Nana's grab says so", bad.Contains("phantom NOT parked") && bad.Contains("MTB_E_GRAB_BUSY") && bad.Contains("(Nana)") && bad.Contains("slot 2"), bad);
		Test("release line: a lease with no enemy still prints a line", PhantomLinkPolicy.ReleaseLine(1, 0, null, -1, 0u, "reset", PhantomLinkPolicy.ParkOutcome.NotAPhantom, 0, null).Contains("no enemy"));
		string link = PhantomLinkPolicy.LinkLine(66, 7u, 1, 1, 218, 11, "released through the engine's exit");
		Test("link line: handle, holder, its action, the entry flags and what was done", link.Contains("handle 66") && link.Contains("Nana of slot 1") && link.Contains("action 218") && link.Contains("0x7") && link.Contains("released through the engine's exit"), link);
		Test("link key: handle, holder slot and sub tell faults apart",
			PhantomLinkPolicy.LinkKey(64, 0, 0) != PhantomLinkPolicy.LinkKey(65, 0, 0) && PhantomLinkPolicy.LinkKey(64, 0, 0) != PhantomLinkPolicy.LinkKey(64, 1, 0) && PhantomLinkPolicy.LinkKey(64, 0, 0) != PhantomLinkPolicy.LinkKey(64, 0, 1));
	}

	static void Gate()
	{
		var g = new PhantomLinkPolicy.Gate();
		Test("gate: the first time a key is told; the same key again within the pause is not", g.Allow(5, 100u, 600u) && !g.Allow(5, 101u, 600u) && !g.Allow(5, 699u, 600u));
		Test("gate: after the pause the same key is told again, and the pause restarts", g.Allow(5, 700u, 600u) && !g.Allow(5, 701u, 600u));
		Test("gate: another key is independent", g.Allow(6, 701u, 600u) && !g.Allow(6, 702u, 600u));
		g.Clear();
		Test("gate: Clear forgets (a new session tells its faults again)", g.Allow(5, 702u, 600u));
		var w = new PhantomLinkPolicy.Gate();
		Test("gate: the game tick wraps without telling twice early", w.Allow(1, uint.MaxValue - 5, 600u) && !w.Allow(1, 10u, 600u) && w.Allow(1, 700u, 600u));
	}

	// ---------------------------------------------------------------- 2. the stuck fighter

	/// <summary>Feeds n identical steps; returns the 1-based step that reported, or 0.</summary>
	static int Run(StuckWatchPolicy p, int n, StuckWatchPolicy.Sample s, int from = 1)
	{
		int reported = 0;
		for (int i = 0; i < n; i++)
			if (p.Observe(in s) && reported == 0)
				reported = from + i;
		return reported;
	}

	static StuckWatchPolicy.Sample Stuck(int action = 16, float x = 0f, float y = 0f)
		=> new(demands: true, alive: true, hitlag: false, locked: false, holding: false, action: action, x: x, y: y);

	static void Watch()
	{
		Test("demand: the stick pushed sideways (0.55 and more, both ways), up (0.7), or a jump button asks for a move",
			StuckWatchPolicy.Demands(Pad(0.6f)) && StuckWatchPolicy.Demands(Pad(-1f)) && StuckWatchPolicy.Demands(Pad(0f, 0.8f)) && StuckWatchPolicy.Demands(Pad(0f, 0f, 1u << 10)) && StuckWatchPolicy.Demands(Pad(0f, 0f, 1u << 11)));
		Test("demand: a light stick, the stick down, A, B or Z alone ask for none",
			!StuckWatchPolicy.Demands(Pad(0.3f)) && !StuckWatchPolicy.Demands(Pad(0f, -1f)) && !StuckWatchPolicy.Demands(Pad(0f, 0.6f)) && !StuckWatchPolicy.Demands(Pad(0f, 0f, 1u << 8)) && !StuckWatchPolicy.Demands(Pad(0f, 0f, (1u << 9) | (1u << 4))));

		var before = St(action: 16, frame: 3f, x: 10f, y: 5f);
		var animates = StuckWatchPolicy.Measure(Pad(1f), before, St(action: 16, frame: 4f, x: 10f, y: 5f), false, false);
		Test("sample: the pad asks, the frame advanced, nobody holds, no lock: the facts and the place after the step", animates.Demands && animates.Alive && !animates.Hitlag && !animates.Locked && !animates.Holding && animates.X == 10f && animates.Y == 5f && animates.Action == 16);
		Test("sample: a frozen action (same state, same frame) is not alive; neither is a new creation (another generation) nor a missing fighter",
			!StuckWatchPolicy.Measure(Pad(1f), before, St(action: 16, frame: 3f, x: 10f, y: 5f), false, false).Alive
			&& !StuckWatchPolicy.Measure(Pad(1f), before, St(action: 16, frame: 4f, x: 10f, y: 5f, gen: 2), false, false).Alive
			&& !StuckWatchPolicy.Measure(Pad(1f), before, new MtbFighterState { Exists = 0, Generation = 1, ActionState = 16, ActionFrame = 4f }, false, false).Alive);
		Test("sample: a new action at the same frame counts as alive (the animation changed)", StuckWatchPolicy.Measure(Pad(1f), before, St(action: 17, frame: 3f, x: 10f, y: 5f), false, false).Alive);
		var carried = StuckWatchPolicy.Measure(Pad(1f), before, St(action: 16, frame: 4f, hitlag: 3f), true, true);
		Test("sample: hitlag, the lock and the hold are carried", carried.Hitlag && carried.Locked && carried.Holding);

		var p = new StuckWatchPolicy();
		Test("report: 89 suspicious steps do not report", Run(p, 89, Stuck()) == 0 && p.Frames == 89 && p.Reports == 0 && p.Episodes == 0);
		Test("report: the 90th (1.5 s) reports, once, and opens the episode", p.Observe(Stuck()) && p.Frames == 90 && p.Reports == 1 && p.Episodes == 1);
		Test("report: the next 209 steps are silent, the 300th reports again", Run(p, 209, Stuck()) == 0 && p.Observe(Stuck()) && p.Frames == 300 && p.Reports == 2);
		Test("report: then at 900, 1800 and 3600, never in between",
			Run(p, 599, Stuck()) == 0 && p.Observe(Stuck()) && p.Frames == 900 && Run(p, 899, Stuck()) == 0 && p.Observe(Stuck()) && p.Frames == 1800
			&& Run(p, 1799, Stuck()) == 0 && p.Observe(Stuck()) && p.Frames == 3600 && p.Reports == 5);
		Test("report: after 3600 an hour of it stays silent (a handful of lines per episode, never a stream)", Run(p, 5000, Stuck()) == 0 && p.Reports == 5 && p.Episodes == 1);

		// the wedge the bench found (no grab involved): the fighter is pushed +-1.35 u by its own run and given back by the collision
		var wedge = new StuckWatchPolicy();
		int wedgeReport = 0;
		for (int i = 0; i < 120; i++)
			if (wedge.Observe(Stuck(21, i % 2 == 0 ? -184.2095f : -182.8571f)) && wedgeReport == 0) wedgeReport = i + 1;
		Test("wedge: a fighter vibrating +-1.35 u in place (the engine's squeeze) is reported at the 90th step like one that does not move at all", wedgeReport == 90 && wedge.Episodes == 1);

		// a fighter that goes somewhere is not stuck
		var walks = new StuckWatchPolicy();
		int walkReports = 0;
		for (int i = 0; i < 2000; i++)
			if (walks.Observe(Stuck(16, i * 0.9f))) walkReports++;
		Test("walking: 0.9 u a step for 2000 steps never reports", walkReports == 0);
		var drifts = new StuckWatchPolicy();
		int driftReports = 0;
		for (int i = 0; i < 1000; i++)
			if (drifts.Observe(Stuck(16, i * 0.05f))) driftReports++;
		Test("crawling: 0.05 u a step (3 u per 60 steps) leaves the box before the 90th step every time: never reports", driftReports == 0);

		var q = new StuckWatchPolicy();
		Run(q, 60, Stuck());
		q.Observe(Stuck(16, 40f));   // 40 u away: a new run begins there
		Test("episode: going somewhere restarts the run at the new place (60 steps there did not count); 89 more in place do not report, the 90th opens the first episode",
			q.Frames == 1 && Run(q, 88, Stuck(16, 40f)) == 0 && q.Observe(Stuck(16, 40f)) && q.Frames == 90 && q.Episodes == 1 && q.Reports == 1);
		var r = new StuckWatchPolicy();
		Run(r, 100, Stuck());
		r.Observe(new StuckWatchPolicy.Sample(false, true, false, false, false, 14, 0f, 0f));
		Test("episode: the pad letting go ends it; a new one counts as episode 2", Run(r, 90, Stuck()) == 90 && r.Episodes == 2 && r.Reports == 1);
		var s2 = new StuckWatchPolicy();
		Run(s2, 100, Stuck());
		Run(s2, 30, Stuck(16, 20f));
		Test("episode: going somewhere after a report starts a new run; its 90th step is a report of episode 2", Run(s2, 60, Stuck(16, 20f)) == 60 && s2.Episodes == 2);

		Test("not stuck: hitlag (a freeze by design) never builds up", Run(new StuckWatchPolicy(), 500, new StuckWatchPolicy.Sample(true, true, true, false, false, 16, 0f, 0f)) == 0);
		Test("not stuck: the input held back (start countdown, a menu) never builds up", Run(new StuckWatchPolicy(), 500, new StuckWatchPolicy.Sample(true, true, false, true, false, 16, 0f, 0f)) == 0);
		Test("not stuck: holding a victim (a grab hold, the pummels, the throws) never builds up", Run(new StuckWatchPolicy(), 500, new StuckWatchPolicy.Sample(true, true, false, false, true, 216, 0f, 0f)) == 0);
		Test("not stuck: the pad does not ask, or the action does not run",
			Run(new StuckWatchPolicy(), 500, new StuckWatchPolicy.Sample(false, true, false, false, false, 14, 0f, 0f)) == 0 && Run(new StuckWatchPolicy(), 500, new StuckWatchPolicy.Sample(true, false, false, false, false, 14, 0f, 0f)) == 0);
		Test("not stuck: standing still is the point of a ledge hang (252, 253), the guard (178..182), a get-up (183..211), a hold (212..243), the entry (322..324)",
			StuckWatchPolicy.StandsStillByDesign(253) && StuckWatchPolicy.StandsStillByDesign(252) && StuckWatchPolicy.StandsStillByDesign(179) && StuckWatchPolicy.StandsStillByDesign(184)
			&& StuckWatchPolicy.StandsStillByDesign(216) && StuckWatchPolicy.StandsStillByDesign(221) && StuckWatchPolicy.StandsStillByDesign(228) && StuckWatchPolicy.StandsStillByDesign(323) && StuckWatchPolicy.StandsStillByDesign(11));
		Test("not stuck: Wait, the walks and runs, the jumps, the falls, the attacks and Kirby's own moves (341 and up) are NOT exempt",
			!StuckWatchPolicy.StandsStillByDesign(14) && !StuckWatchPolicy.StandsStillByDesign(16) && !StuckWatchPolicy.StandsStillByDesign(21) && !StuckWatchPolicy.StandsStillByDesign(24) && !StuckWatchPolicy.StandsStillByDesign(25)
			&& !StuckWatchPolicy.StandsStillByDesign(29) && !StuckWatchPolicy.StandsStillByDesign(44) && !StuckWatchPolicy.StandsStillByDesign(65) && !StuckWatchPolicy.StandsStillByDesign(341) && !StuckWatchPolicy.StandsStillByDesign(388));
		Test("stuck: the user's case, a fighter walking (16), jumping (24), falling (29) or doing up-B (388) in place, reports at 90",
			Run(new StuckWatchPolicy(), 90, Stuck(16)) == 90 && Run(new StuckWatchPolicy(), 90, Stuck(24)) == 90 && Run(new StuckWatchPolicy(), 90, Stuck(29)) == 90 && Run(new StuckWatchPolicy(), 90, Stuck(388)) == 90);
		Test("constants: 90 steps = 1.5 s, repeats at 300 / 900 / 1800 / 3600, the box 3 u", StuckWatchPolicy.ReportFrames == 90 && StuckWatchPolicy.RepeatFrames.SequenceEqual(new[] { 300, 900, 1800, 3600 }) && StuckWatchPolicy.BoxUnits == 3f);
	}

	// ---------------------------------------------------------------- 3. the tiles around the feet

	static void Surroundings()
	{
		// a world in pixels: solid where the lambda says
		var open = StuckSurroundings.Probe(100f, 100f, (x, y) => false);
		Test("surroundings: open air has no wall, no ceiling, is not inside anything", !open.InsideSolid && open.LeftPx > StuckSurroundings.ReachPx && open.RightPx > StuckSurroundings.ReachPx && open.CeilingPx > StuckSurroundings.ReachPx * 2 && open.GapPx == -1);

		// a notch: solid for x <= 94 and x >= 106 between 8 and 30 px above the feet (floor at y = 100)
		bool Notch(float x, float y) => (x <= 94f || x >= 106f) && y <= 100f && y >= 70f || y > 100f;
		var notch = StuckSurroundings.Probe(100f, 100f, Notch);
		Test("surroundings: between two walls 12 px apart the left and right distances add up to the gap (a wedge for a fighter wider than 12 px)",
			!notch.InsideSolid && notch.LeftPx == 6 && notch.RightPx == 6 && notch.GapPx == 12, notch.ToString());

		var wallOnly = StuckSurroundings.Probe(100f, 100f, (x, y) => x >= 110f && y <= 100f && y >= 60f);
		Test("surroundings: a wall on one side only has no gap (a wall, not a wedge)", wallOnly.RightPx == 10 && wallOnly.LeftPx > StuckSurroundings.ReachPx && wallOnly.GapPx == -1, wallOnly.ToString());

		var rock = StuckSurroundings.Probe(100f, 100f, (x, y) => true);
		Test("surroundings: inside the rock is told as such", rock.InsideSolid && rock.LeftPx == 0 && rock.RightPx == 0 && rock.GapPx == 0, rock.ToString());

		var ceiling = StuckSurroundings.Probe(100f, 100f, (x, y) => y <= 40f);
		Test("surroundings: a ceiling above the head is measured from the top of the body (42 px)", ceiling.CeilingPx == 18 && !ceiling.InsideSolid, ceiling.ToString());

		var floorOnly = StuckSurroundings.Probe(100f, 100f, (x, y) => y > 100f);
		Test("surroundings: standing on a floor is not inside it and has no walls", !floorOnly.InsideSolid && floorOnly.GapPx == -1 && floorOnly.LeftPx > StuckSurroundings.ReachPx, floorOnly.ToString());

		var high = StuckSurroundings.Probe(100f, 100f, (x, y) => (x <= 94f || x >= 106f) && y <= 70f && y >= 40f);
		Test("surroundings: walls above the body heights do not count (the probes look at 3, 12 and 24 px)", high.GapPx == -1, high.ToString());
	}

	// ---------------------------------------------------------------- 4. the wiring (the sources, read as text: the runner passes their paths)

	static void Wiring(string[] a)
	{
		string driver = File.ReadAllText(a[0]), stuck = File.ReadAllText(a[1]), grab = File.ReadAllText(a[2]), pool = File.ReadAllText(a[3]);
		int before = driver.IndexOf("MtbFighterState stateBefore = _session.State;", StringComparison.Ordinal);
		int step = driver.IndexOf("_session.Step(pad);", StringComparison.Ordinal);
		int hook = driver.IndexOf("ObserveStuck(in pad, in stateBefore, in s);", StringComparison.Ordinal);
		int dispatch = driver.IndexOf("_afterStepDispatch.Invoke(AfterStep", StringComparison.Ordinal);
		Test("wiring: EngineDriver reads the state the step starts from, steps, and feeds the stuck watch before the hit bridge hears of the step", before > 0 && step > before && hook > step && dispatch > hook);
		Test("wiring: the [stuck] line is always on (no LogHits gate) and is built from the policy and the tile probe", stuck.Contains("[stuck]") && !stuck.Contains("LogHits") && stuck.Contains("StuckWatchPolicy.Measure(") && stuck.Contains("StuckSurroundings.Probe("));
		string[] dump = { "ActionState", "ActionFrame", "pos before the step", "after physics and collision", "self vel", "knockback vel", "ground vel", "hitlag", "floor line",
			"grab link", "lease:", "last release", "phantom pool", "squeeze loops", "tiles around the feet", "input stick" };
		Test("wiring: the dump carries action, frame, positions before and after, velocities, hitlag, ground, grab link, lease, phantom and collision", dump.All(stuck.Contains), string.Join(", ", dump.Where(x => !stuck.Contains(x))));

		int end = grab.IndexOf("private static void EndLease(Lease l, string why)", StringComparison.Ordinal);
		int record = grab.IndexOf("new ReleaseRecord(", end, StringComparison.Ordinal);
		int clear = grab.IndexOf("Clear(l);", end, StringComparison.Ordinal);
		Test("wiring: EndLease reads the lease's identity into the release record BEFORE it clears the lease", end > 0 && record > end && clear > record);
		Test("wiring: the old line that named the lease after clearing it is gone; the release line is built from the record", !grab.Contains("is gone, grabber released, phantom parked") && grab.Contains("PhantomLinkPolicy.ReleaseLine(record.Slot"));
		Test("wiring: a lease keeps the answer of its park", grab.Contains("l.LastPark = PhantomPool.Park(l.Phantom, force);"));
		Test("wiring: the pool's Park returns the engine's answer and counts the refusals", pool.Contains("public static PhantomLinkPolicy.ParkOutcome Park(int slot, bool force)") && pool.Contains("ParkRefusals++;"));
		int wd = pool.IndexOf("public static void Watchdog(", StringComparison.Ordinal);
		Test("wiring: the watchdog checks the parked-and-held invariant and releases through the engine's forced park",
			wd > 0 && pool.IndexOf("CheckLinks(log);", wd, StringComparison.Ordinal) > wd && pool.Contains("PhantomLinkPolicy.Classify(e.Flags)") && pool.Contains("GrabSeamNative.PhantomPark(e.Handle, true)"));
	}
}
