// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using MeleeTerraria.Common.Engine;

// Task kirby-stuck, rounds 2 to 4 (the terrain squeeze: a fighter wedged in a 1-tile hole, user's workaround = change character): the hole rescue,
// outside the mod (no game, no DLL). run_private.py runs it as "holerescue-new"; the mutation controls (hr-*-control) put each rule's wrong
// behaviour back and must FAIL. Exit code 0 = every TEST passed. Evidence level: synthetic test; the real engine runs are in
// native-patch/harness/KirbyStuckTest (mode holes, and mode terrain --rescue 1 for seed 90302), which drives the SAME controller.
//  1. HoleRescuePolicy: the wait (20 demanding steps in place, the 3 u box), what resets it (no demand, an action that is not an effort, an exemption), the
//     lift in steps of at most 6 u, the finish, the cool-down, the attempts, the give-up per hole and its expiry.
//  2. CollisionMesh.HoleAt / SolidAtPx on the REAL TileCollision.Build output (the slot of a bridged hole, of a hole whose bridge waits for the
//     fighter, the rim, beside it, a 2-tile hole, the cavity under a thin band) and the squeeze test (StuckSurroundings).
//  3. The temporal contract (round 3, Astra's review of 3001d1b): HoleRescueController on a scripted engine (class Sim). The tests run the host's
//     tick in the order PreUpdate runs it (host events, BeforeStep, the engine step, AfterStep) and check what the controller SENDS: no command is
//     ever queued for another fighter than the one the lift was decided for (a recreation / generation / spawn / session change, a respawn or a
//     resync in place), every exemption is re-checked before each command and after each step, the slot and the hole are re-validated, an engine
//     that declines or refuses stops the lift, success is only claimed with the bridge laid, a bridge that cannot be laid (another occupant) is said.
//  4. The wiring (the host sources, embedded in this exe as text): what only the live session can show (the hook order in PreUpdate, the identity
//     fields, the flags, the Wall of Flesh read, the streamer call).
//  5. Round 4 (Astra's review of round 2's fixes): the hole's identity is its whole rim geometry (HoleMeshProbe on real TileCollision.Build meshes, a rim
//     edited by half a block mid-lift stops the lift), the native guard and the controller share ONE rule (HoleRescuePolicy.LiftMayGoOn; the patch's
//     MTBW_* numbers are read from the patch text and compared; the engine-side behaviour per class of state is the bench's N-matrix), a lift that ends
//     with the hole gone from the mesh is never reported as done, and the give-up remembers several holes with an expiry each.
static partial class HoleRescueTests
{
	static int _failed, _count;
	static void Test(string what, bool ok, string detail = null)
	{
		_count++;
		if (!ok) _failed++;
		Console.WriteLine($"TEST {(ok ? "PASS" : "FAIL")} {what}{(!string.IsNullOrEmpty(detail) ? " [" + detail + "]" : "")}");
	}

	/// <summary>One section; an exception inside it (a broken rule, a mutant) is a failure of the suite, not a crash (a control must END with exit code 1).</summary>
	static void Guard(string section, Action run)
	{
		try { run(); }
		catch (Exception e) { Test($"section '{section}' ran to the end", false, e.GetType().Name + ": " + e.Message); }
	}

	static int Main()
	{
		Guard("policy", Policy);
		Guard("demand", Demand);
		Guard("meshes", Meshes);
		Guard("lifecycle", Lifecycle);
		Guard("geometry", Geometry);
		Guard("shared rule", SharedRule);
		Guard("wiring", Wiring);
		Console.WriteLine($"HOLERESCUE TESTS {_count - _failed}/{_count}, failures {_failed}");
		return _failed == 0 ? 0 : 1;
	}

	// ---------------------------------------------------------------- 1. the policy

	static HoleRescuePolicy.Sample In(float x = 0f, float y = 0f) => new(true, false, true, x, y);
	static HoleRescuePolicy.Sample Idle(float x = 0f, float y = 0f) => new(true, false, false, x, y);
	static HoleRescuePolicy.Sample Out(float x = 0f, float y = 0f) => new(false, false, true, x, y);
	static HoleRescuePolicy.Sample Exempt(float x = 0f, float y = 0f) => new(true, true, true, x, y);

	/// <summary>Feeds n identical samples; the 1-based step of the first decision that is not None (0 = none), and what it was.</summary>
	static int Feed(HoleRescuePolicy p, int n, HoleRescuePolicy.Sample s, out HoleRescuePolicy.Decision first, int key = 7, float target = 5.57f)
	{
		first = HoleRescuePolicy.Decision.None;
		for (int i = 0; i < n; i++)
		{
			var d = p.Observe(in s, key, target);
			if (d != HoleRescuePolicy.Decision.None && first == HoleRescuePolicy.Decision.None)
			{
				first = d;
				return i + 1;
			}
		}
		return 0;
	}

	static HoleRescuePolicy Lifted(float target = 27f, int key = 7)
	{
		var p = new HoleRescuePolicy();
		Feed(p, 20, In(), out _, key, target);
		return p;
	}

	/// <summary>Lifts the fighter in `key` until the policy gives up on that hole (attempts 1, 2, 3 and then the give-up), feeding an endless wedge.</summary>
	static void GiveUpOn(HoleRescuePolicy p, int key)
	{
		for (int round = 0; round < 8 && !p.GaveUpOn(key); round++)
		{
			Feed(p, 400, In(), out var d, key, 5.57f);
			if (d == HoleRescuePolicy.Decision.Lift)
			{
				p.Queued();
				p.Finish(5.57f);
			}
		}
	}

	static void Policy()
	{
		Test("constants: 20 steps in place, the box 3 u, walls no more than 24 px apart, at most 6 u a step (the engine's cap is sqrt(39.511) = 6.286), 24 steps, cool-down 90, same hole within 600, 3 attempts, 10 idle steps of grace",
			HoleRescuePolicy.WaitFrames == 20 && HoleRescuePolicy.BoxUnits == 3f && HoleRescuePolicy.MaxGapPx == 24 && HoleRescuePolicy.MaxLiftUnits == 6f && HoleRescuePolicy.MaxLiftUnits < MathF.Sqrt(39.511f)
			&& HoleRescuePolicy.MaxLiftSteps == 24 && HoleRescuePolicy.CooldownFrames == 90 && HoleRescuePolicy.RepeatFrames == 600 && HoleRescuePolicy.MaxAttempts == 3 && HoleRescuePolicy.DoneUnits == 0.05f
			&& HoleRescuePolicy.IdleGraceFrames == 10);
		Test("squeezed: walls 14, 16, 18 and 24 px apart are a slot; 25, 32 (2 tiles) and 48 are not; open on a side (-1) is not; inside the rock (0) is",
			HoleRescuePolicy.Squeezed(14) && HoleRescuePolicy.Squeezed(16) && HoleRescuePolicy.Squeezed(18) && HoleRescuePolicy.Squeezed(24) && !HoleRescuePolicy.Squeezed(25)
			&& !HoleRescuePolicy.Squeezed(32) && !HoleRescuePolicy.Squeezed(48) && !HoleRescuePolicy.Squeezed(-1) && HoleRescuePolicy.Squeezed(0));

		var p = new HoleRescuePolicy();
		int at = Feed(p, 19, In(), out var d19);
		Test("wait: 19 steps in place in the slot do not lift (a third of a second)", at == 0 && d19 == HoleRescuePolicy.Decision.None && p.Waited == 19 && !p.Lifting && p.Lifts == 0);
		var d20 = p.Observe(In(), 7, 5.57f);
		Test("wait: the 20th lifts, once: Lifting, one lift, attempt 1, the target kept", d20 == HoleRescuePolicy.Decision.Lift && p.Lifting && p.Lifts == 1 && p.Attempts == 1 && p.Target == 5.57f && p.Waited == 0);
		Test("lifting: nothing else is judged meanwhile", p.Observe(In(), 7, 9f) == HoleRescuePolicy.Decision.None && p.Target == 5.57f && p.Waited == 0 && p.Lifts == 1);

		var b = new HoleRescuePolicy();
		Feed(b, 10, In(), out _);
		b.Observe(Out(), 7, 0f);
		Test("reset: a step outside the slot restarts the wait (10 + out + 19 does not lift, the 20th does)", Feed(b, 19, In(), out _) == 0 && b.Observe(In(), 7, 5f) == HoleRescuePolicy.Decision.Lift);
		var c = new HoleRescuePolicy();
		Feed(c, 10, In(), out _);
		c.Observe(Exempt(), 7, 5f);
		Test("reset: an exempt step (hitlag, input lock, a hold, a ledge hang, down, a wait, a crouch, an attack) restarts it too", c.Waited == 0 && Feed(c, 19, In(), out _) == 0 && c.Observe(In(), 7, 5f) == HoleRescuePolicy.Decision.Lift);

		var v = new HoleRescuePolicy();
		int vib = 0;
		for (int i = 0; i < 60 && vib == 0; i++)
			if (v.Observe(In(i % 2 == 0 ? -184.2095f : -182.8571f, 41.14f), 7, 45.7f) == HoleRescuePolicy.Decision.Lift) vib = i + 1;
		Test("wedge: a fighter vibrating +-1.35 u in place (the bench's seed 90302) with the pad asking to move is lifted at the 20th step", vib == 20);
		var walk = new HoleRescuePolicy();
		int walkLifts = 0;
		for (int i = 0; i < 400; i++)
			if (walk.Observe(In(i * 0.25f, 0f), 7, 5f) == HoleRescuePolicy.Decision.Lift) walkLifts++;
		Test("progress: 0.25 u a step inside the slot leaves the box every 13 steps: never lifted", walkLifts == 0);
		var jump = new HoleRescuePolicy();
		int jumpLifts = 0;
		for (int i = 0; i < 400; i++)
			if (jump.Observe(In(0f, (i % 30) * 0.5f), 7, 5f) == HoleRescuePolicy.Decision.Lift) jumpLifts++;
		Test("progress: a fighter jumping up and down in it (0.5 u a step, 14.5 u up) is never lifted", jumpLifts == 0);

		var past = new HoleRescuePolicy();
		int pastLifts = 0;
		for (int i = 0; i < 10000; i++)
			if (past.Observe(Out(), 7, 5f) != HoleRescuePolicy.Decision.None) pastLifts++;
		Test("walking past: a fighter never in the slot is never lifted, however long", pastLifts == 0 && past.Lifts == 0 && past.Waited == 0);
		var bounce = new HoleRescuePolicy();
		int bounceLifts = 0;
		for (int i = 0; i < 1000; i++)
			if (bounce.Observe(i % 20 == 19 ? Out() : In(), 7, 5f) != HoleRescuePolicy.Decision.None) bounceLifts++;
		Test("bouncing: 19 steps in, 1 out, again and again: never lifted", bounceLifts == 0);

		// the lift: steps of at most 6 u to the target
		var l = Lifted(27f);
		Test("lift: Peek is 0 before the wait ends", new HoleRescuePolicy().Peek(0f) == 0f);
		float y = 0f; var steps = new List<float>();
		for (int i = 0; i < 12; i++)
		{
			float dy = l.Peek(y);
			if (dy <= 0f) break;
			steps.Add(dy); l.Queued(); y += dy;
			if (l.Finish(y)) break;
		}
		Test("lift: 27 u to go = five steps (6, 6, 6, 6, 3), none above the engine's cap, and the fighter is done at the target", steps.SequenceEqual(new[] { 6f, 6f, 6f, 6f, 3f }) && !l.Lifting && l.Completed == 1, string.Join(",", steps));
		var one = Lifted(5.57f);
		Test("lift: the 5.57 u of a notch (one tile plus the spawn's clearance) is one step", one.Peek(0f) == 5.57f);
		var near = Lifted(5.57f);
		near.Queued();
		Test("finish: 0.06 u short is not done; within 0.05 u is", !near.Finish(5.57f - 0.06f) && near.Lifting && near.Finish(5.57f - 0.04f) && near.Completed == 1 && !near.Lifting);
		Test("finish: asked again it says nothing", !near.Finish(9f));
		var cap = Lifted(500f);
		for (int i = 0; i < HoleRescuePolicy.MaxLiftSteps; i++) { cap.Peek(0f); cap.Queued(); }
		Test("lift: after 24 steps no more are asked, however far the target (Peek 0), and the next Finish ends it unfinished", cap.Peek(0f) == 0f && cap.Finish(100f) && cap.Completed == 0 && !cap.Lifting);
		var abort = Lifted(27f);
		abort.Abort();
		Test("abort: a lift the host stops (a fighter change, an exemption, the engine refusing) ends unfinished and is never counted as completed", !abort.Lifting && abort.Completed == 0);
		var abortFar = Lifted(27f);
		abortFar.Abort();
		Test("abort: even a fighter that happens to be above the target (the new fighter's y) does not complete it; Finish after it says nothing", !abortFar.Finish(500f) && abortFar.Completed == 0);
		Test("abort: without a lift it does nothing", new Func<bool>(() => { var q = new HoleRescuePolicy(); q.Abort(); return !q.Lifting && q.Completed == 0; })());

		// cool-down and attempts
		var cd = Lifted(5.57f);
		cd.Queued(); cd.Finish(5.57f);
		int again = Feed(cd, 200, In(), out var dAgain, 7, 5.57f);
		Test("cool-down: 90 steps after a lift nothing is judged, then the 20 of the wait: the next lift is the 109th step, attempt 2", again == 109 && dAgain == HoleRescuePolicy.Decision.Lift && cd.Attempts == 2, $"at {again}, attempts {cd.Attempts}");
		var ab = Lifted(5.57f);
		ab.Abort();
		int abAgain = Feed(ab, 200, In(), out var dAb, 7, 5.57f);
		Test("cool-down: an aborted lift has the same cool-down and counts as an attempt (the next is attempt 2, step 109)", abAgain == 109 && dAb == HoleRescuePolicy.Decision.Lift && ab.Attempts == 2, $"at {abAgain}, attempts {ab.Attempts}");

		var many = new HoleRescuePolicy();
		var seen = new List<string>();
		for (int round = 0; round < 5; round++)
		{
			int got = Feed(many, 400, In(), out var dd, 7, 5.57f);
			seen.Add(got == 0 ? "none" : dd + ":" + many.Attempts);
			if (dd == HoleRescuePolicy.Decision.Lift) { many.Queued(); many.Finish(5.57f); }
		}
		Test("attempts: the same hole lifts the same fighter three times (attempts 1, 2, 3), the fourth is the give-up for that hole, and then nothing more from it for now",
			seen.SequenceEqual(new[] { "Lift:1", "Lift:2", "Lift:3", "GiveUp:0", "none" }) && many.GaveUp && many.GaveUpKey == 7 && many.Lifts == 3, string.Join(" ", seen));
		var other = new HoleRescuePolicy();
		for (int round = 0; round < 3; round++) { Feed(other, 400, In(), out _, 7, 5.57f); other.Queued(); other.Finish(5.57f); }
		Feed(other, 400, In(), out var dOther, 8, 5.57f);
		Test("attempts: another hole is attempt 1 again", dOther == HoleRescuePolicy.Decision.Lift && other.Attempts == 1);
		var late = new HoleRescuePolicy();
		for (int round = 0; round < 3; round++) { Feed(late, 400, In(), out _, 7, 5.57f); late.Queued(); late.Finish(5.57f); }
		for (int i = 0; i < 700; i++) late.Observe(Out(), 7, 0f);
		Feed(late, 400, In(), out var dLate, 7, 5.57f);
		Test("attempts: the same hole 600 steps later is attempt 1 again (a different episode)", dLate == HoleRescuePolicy.Decision.Lift && late.Attempts == 1);

		// the give-up is per hole and expires (Astra: it used to switch every hole off for good)
		var gu = new HoleRescuePolicy();
		for (int round = 0; round < 4; round++) { Feed(gu, 400, In(), out var dg0, 7, 5.57f); if (dg0 == HoleRescuePolicy.Decision.Lift) { gu.Queued(); gu.Finish(5.57f); } }
		bool gaveUpOn7 = gu.GaveUp && gu.GaveUpKey == 7;
		int onOther = Feed(gu, 40, In(), out var dgOther, 8, 5.57f);
		Test("give-up: after giving up on hole 7 a different hole (8) is lifted at once, 20 steps, attempt 1 (the give-up is not global)", gaveUpOn7 && onOther == 20 && dgOther == HoleRescuePolicy.Decision.Lift && gu.Attempts == 1, $"gave up {gaveUpOn7}, at {onOther}");
		var gu2 = new HoleRescuePolicy();
		for (int round = 0; round < 4; round++) { Feed(gu2, 400, In(), out var dg1, 7, 5.57f); if (dg1 == HoleRescuePolicy.Decision.Lift) { gu2.Queued(); gu2.Finish(5.57f); } }
		int still = Feed(gu2, 300, In(), out _, 7, 5.57f);
		Test("give-up: the hole it gave up on stays alone while the give-up lasts (300 more steps: nothing)", still == 0 && gu2.GaveUp);
		int expired = Feed(gu2, 600, In(), out var dExp, 7, 5.57f);
		Test("give-up: and it expires: 600 steps after it, the same hole is lifted again, attempt 1 (Astra: it used to stay off until Reset)", expired > 0 && dExp == HoleRescuePolicy.Decision.Lift && gu2.Attempts == 1 && !gu2.GaveUp, $"at {expired}");
		var gu3 = new HoleRescuePolicy();
		for (int round = 0; round < 4; round++) { Feed(gu3, 400, In(), out var dg2, 7, 5.57f); if (dg2 == HoleRescuePolicy.Decision.Lift) { gu3.Queued(); gu3.Finish(5.57f); } }
		for (int i = 0; i < 650; i++) gu3.Observe(Out(), 7, 0f);
		Test("give-up: it also expires while the fighter is elsewhere", !gu3.GaveUp);

		// round 4 (Astra): the give-up remembers every hole it gave up on, each with its own expiry (a second give-up used to replace the first's key)
		var multi = new HoleRescuePolicy();
		GiveUpOn(multi, 7);
		GiveUpOn(multi, 8);
		bool both = multi.GaveUpOn(7) && multi.GaveUpOn(8) && multi.GaveUpKey == 8 && multi.GaveUp;
		int backToA = Feed(multi, 150, In(), out var dBackA, 7, 5.57f);
		Test("give-up per hole, several holes: gave up on A (7), then on B (8): both are remembered; going back to A is still left alone (150 steps: nothing)", both && backToA == 0 && dBackA == HoleRescuePolicy.Decision.None, $"both {both}, back to A at {backToA}");
		int aAgain = 0;
		for (int i = 1; i <= 800 && aAgain == 0; i++)
			if (multi.Observe(In(), 7, 5.57f) == HoleRescuePolicy.Decision.Lift) aAgain = i;
		Test("give-up per hole, several holes: A is lifted again once ITS own give-up expires (not B's: B, which gave up later, is still being left alone then), attempt 1", aAgain > 0 && multi.Attempts == 1 && !multi.GaveUpOn(7) && multi.GaveUpOn(8), $"A again at {aAgain}, B {(multi.GaveUpOn(8) ? "still alone" : "expired")}");
		var three = new HoleRescuePolicy();
		GiveUpOn(three, 7);
		GiveUpOn(three, 8);
		GiveUpOn(three, 9);
		Test("give-up per hole, several holes: three give-ups in a row: the first expired on its own clock by the time of the third, the other two are alone (a give-up takes ~350 steps and lasts 600: at most 2 or 3 are live, so the 8 entries never evict a live one)",
			!three.GaveUpOn(7) && three.GaveUpOn(8) && three.GaveUpOn(9) && three.GaveUpActive == 2, $"active {three.GaveUpActive}");
		var same = new HoleRescuePolicy();
		GiveUpOn(same, 7);
		for (int i = 0; i < 300; i++) same.Observe(Out(), 7, 0f);
		same.Reset();
		Test("give-up per hole: a reset (a new fighter) forgets every hole", !same.GaveUp && same.GaveUpActive == 0);

		var r = Lifted(27f);
		r.Reset();
		Test("reset: a new fighter (a spawn) clears the lift, the wait and the give-up", !r.Lifting && r.Waited == 0 && !r.GaveUp);
		var g = new HoleRescuePolicy();
		for (int round = 0; round < 4; round++) { Feed(g, 400, In(), out var dg, 7, 5.57f); if (dg == HoleRescuePolicy.Decision.Lift) { g.Queued(); g.Finish(5.57f); } }
		g.Reset();
		Test("reset: after the give-up it lifts again once reset", Feed(g, 30, In(), out var dr, 7, 5.57f) == 20 && dr == HoleRescuePolicy.Decision.Lift);
	}

	// ---------------------------------------------------------------- 1b. standing still is not being stuck (Astra, medium)

	static void Demand()
	{
		// the policy's own rule
		var still = new HoleRescuePolicy();
		int stillLifts = 0;
		for (int i = 0; i < 2000; i++)
			if (still.Observe(Idle(), 7, 5f) == HoleRescuePolicy.Decision.Lift) stillLifts++;
		Test("demand: a fighter in the slot with nothing asked of it is never lifted, however long (2000 steps standing)", stillLifts == 0 && still.Waited == 0);

		var tap = new HoleRescuePolicy();
		int tapAt = 0;
		for (int i = 0; i < 600 && tapAt == 0; i++)
			if (tap.Observe(i % 6 == 0 ? In() : Idle(), 7, 5f) == HoleRescuePolicy.Decision.Lift) tapAt = i + 1;
		Test("demand: the pad asking every 6th step (a gap of 5, inside the grace) counts those steps: lifted at the 20th asking step", tapAt == 115, $"at {tapAt}");
		var gap = new HoleRescuePolicy();
		int gapLifts = 0;
		for (int i = 0; i < 2000; i++)
			if (gap.Observe(i % 13 == 0 ? In() : Idle(), 7, 5f) == HoleRescuePolicy.Decision.Lift) gapLifts++;
		Test("demand: the pad asking once every 13 steps (a gap of 12, past the grace of 10) never adds up", gapLifts == 0);
		var regrip = new HoleRescuePolicy();
		Feed(regrip, 10, In(), out _);
		for (int i = 0; i < 10; i++) regrip.Observe(Idle(), 7, 5f);
		Test("demand: 10 idle steps (a re-grip of the stick) keep the 10 asking steps before them; the 10 that follow lift", Feed(regrip, 10, In(), out var dRegrip) == 10 && dRegrip == HoleRescuePolicy.Decision.Lift);
		var longGap = new HoleRescuePolicy();
		Feed(longGap, 10, In(), out _);
		for (int i = 0; i < 11; i++) longGap.Observe(Idle(), 7, 5f);
		Test("demand: 11 idle steps restart the wait (the 10 before them are forgotten)", longGap.Waited == 0 && Feed(longGap, 19, In(), out _) == 0);

		Test("effort actions: only walk (15..17), turn (18), turn-run (19), dash (20), run (21..23), the jump squat (24), the jumps (25..28), the falls (29..34) and the special falls (35..37) count",
			Enumerable.Range(0, 500).Where(HoleRescuePolicy.IsEffort).SequenceEqual(Enumerable.Range(15, 23)));
		Test("effort actions: waiting (14), the damage fall (38), the crouch (39..41), landing (42, 43), a guard (178), a grab (212), an attack (Attack11 44, 60), a special (351) and 14 / 0 are not",
			new[] { 14, 0, 38, 39, 40, 41, 42, 43, 44, 60, 178, 212, 351 }.All(a => !HoleRescuePolicy.IsEffort(a)));

		// the same through the controller: the sample the host builds (exempt = an exemption or an action that is not an effort)
		foreach (var (name, action) in new[]
		{
			("waiting (Wait 14)", 14), ("crouching (Squat 39)", 39), ("crouching (SquatWait 40)", 40), ("getting up from a crouch (SquatRv 41)", 41),
			("landing (Landing 42)", 42), ("the damage fall (38)", 38), ("a ground attack (Attack11 44)", 44), ("a smash attack or its charge (AttackS4Hold 58)", 58), ("a special move (351)", 351),
		})
		{
			var s = new Sim { Action = action };
			s.Run(400);
			Test($"demand: {name} in a slot with the stick pushed for 400 steps is not stuck: no lift, no line, no command", s.C.State == HoleRescueController.Phase.Idle && s.Lines.Count == 0 && s.Commands.Count == 0 && s.C.Policy.Lifts == 0);
		}
		foreach (var (name, action) in new[] { ("walking (Walk 16)", 16), ("turning (Turn 18)", 18), ("dashing (Dash 20)", 20), ("running (Run 21)", 21), ("the jump squat (KneeBend 24)", 24), ("falling (Fall 29)", 29) })
		{
			var s = new Sim { Action = action };
			s.Run(19);
			bool pre = s.C.State == HoleRescueController.Phase.Idle;
			s.Tick();
			Test($"demand: {name} at the wall of the slot with the stick pushed: the 20th step decides", pre && s.C.State == HoleRescueController.Phase.Lifting && s.C.Policy.Lifts == 1);
		}
		var idle = new Sim();
		idle.Run(1000, demand: false);
		Test("demand: standing in a slot for 1000 steps with no stick and no button: no lift, no line, no command", idle.Lines.Count == 0 && idle.Commands.Count == 0 && idle.C.Policy.Lifts == 0);
		var walk = new Sim { Action = 16 };
		walk.Run(19);
		bool before = walk.C.State == HoleRescueController.Phase.Idle;
		walk.Tick();
		Test("demand: walking at the wall of the slot (Walk 16, stick pushed, the plain case): the 20th step decides", before && walk.C.State == HoleRescueController.Phase.Lifting && walk.C.Policy.Lifts == 1);
		var mixed = new Sim { Action = 16 };
		mixed.Run(15, demand: false);
		mixed.Run(19);
		bool mixedBefore = mixed.C.State == HoleRescueController.Phase.Idle;
		mixed.Tick();
		Test("demand: 15 steps standing, then the stick: 19 asking steps do not lift, the 20th does (the standing steps do not count)", mixedBefore && mixed.C.State == HoleRescueController.Phase.Lifting);
	}

	// ---------------------------------------------------------------- 2. the meshes

	const int W = 120, H = 70, Col = 60, Rim = 40;
	const int OriginX = Col * 16, OriginY = Rim * 16;
	const float HoleL = Col * 16, HoleR = (Col + 1) * 16, RimY = Rim * 16, MidX = Col * 16 + 8;

	/// <summary>Ground from row 40; the hole of `wide` tiles at column 60, `depth` tiles deep; with `cavity` a wide open cavity under a one-tile band.</summary>
	static TileCell[,] Scene(int wide = 1, int depth = 2, bool cavity = false)
	{
		var g = new TileCell[W, H];
		for (int x = 0; x < W; x++)
			for (int y = Rim; y < H; y++)
				g[x, y] = TileCell.Solid;
		for (int x = Col; x < Col + wide; x++)
			for (int y = Rim; y < Math.Min(H, Rim + depth); y++)
				g[x, y] = TileCell.Empty;
		if (cavity)
			for (int x = 0; x < W; x++)
				for (int y = Rim + 1; y < Rim + 13; y++)
					g[x, y] = TileCell.Empty;
		return g;
	}

	static CollisionMesh Mesh(TileCell[,] g, bool feetInHole = false, CollisionMesh installed = null, bool gate = true)
	{
		var opt = new TileCollision.Options
		{
			StepRamps = false, GapBridgeTiles = gate ? 1 : 0, Installed = installed,
			KeepOut = feetInHole ? new List<(float X, float Y)> { (MidX, RimY + 20f) } : new List<(float X, float Y)>(),
		};
		var m = TileCollision.Build(g, 0, 0, OriginX, OriginY, opt, out string why);
		if (m == null) throw new Exception("Build: " + why);
		return m;
	}

	/// <summary>The rescue's test of "in the slot": inside a hole's region and squeezed between its walls (EngineDriver.Hole.cs).</summary>
	static bool InSlot(CollisionMesh m, float x, float y, out CollisionMesh.HoleSlot hole, out int gap)
	{
		gap = -1;
		if (!m.HoleAt(x, y, 2f, out hole))
			return false;
		gap = StuckSurroundings.Probe(x, y, m.SolidAtPx).GapPx;
		return HoleRescuePolicy.Squeezed(gap);
	}

	static void Meshes()
	{
		var m = Mesh(Scene(1, 2));
		Test("hole: a bridged 1-tile hole 2 deep has one region [x0, y0, x1, y1, bottom] = the rim to rim surface and the first blocked row",
			m.GapBridges == 1 && m.GapRegions != null && m.GapRegions.SequenceEqual(new[] { HoleL, RimY, HoleR, RimY, RimY + 32f }) && m.DeferredGapRegions == null, string.Join(",", m.GapRegions ?? Array.Empty<float>()));
		Test("hole: the regions and the spans agree (5 floats a bridge)", m.GapRegions.Length == 5 * m.GapBridges);
		Test("hole: a point at the hole's floor, 10 px under the rim, 1 px off the wall is in the slot (installed)",
			m.HoleAt(MidX, RimY + 31f, 2f, out var h1) && h1.Installed && h1.X0 == HoleL && h1.X1 == HoleR && h1.Bottom == RimY + 32f);
		Test("hole: on the rim surface (y = rim, or half a pixel under it) it is not in the hole; 2 px under it is", !m.HoleAt(MidX, RimY, 2f, out _) && !m.HoleAt(MidX, RimY + 0.4f, 2f, out _) && m.HoleAt(MidX, RimY + 2f, 2f, out _));
		Test("hole: beside it (a tile to either side, 3 px outside with a 2 px margin) is not in the hole; 2 px outside is",
			!m.HoleAt(HoleL - 16f, RimY + 20f, 2f, out _) && !m.HoleAt(HoleR + 16f, RimY + 20f, 2f, out _) && !m.HoleAt(HoleL - 3f, RimY + 20f, 2f, out _) && m.HoleAt(HoleL - 2f, RimY + 20f, 2f, out _) && m.HoleAt(HoleR + 2f, RimY + 20f, 2f, out _));
		Test("hole: below the bottom row plus a tile (the volume the gap pass calls occupied) it is not in the hole", m.HoleAt(MidX, RimY + 32f + 15f, 2f, out _) && !m.HoleAt(MidX, RimY + 32f + 17f, 2f, out _));
		Test("slot: at the floor of the notch the walls are 16 px apart (14 to 18 read): squeezed; on the rim or 40 px above it there are none",
			InSlot(m, MidX, RimY + 31f, out _, out int gapIn) && gapIn >= 14 && gapIn <= 18 && !InSlot(m, MidX, RimY - 40f, out _, out _) && !InSlot(m, HoleR + 40f, RimY - 1f, out _, out _), $"gap {gapIn}");

		var waits = Mesh(Scene(1, 2), feetInHole: true);
		Test("deferred: with a fighter's feet in the hole the bridge waits: no span, one waiting hole, the same region in DeferredGapRegions",
			waits.GapBridges == 0 && waits.DeferredGaps == 1 && waits.GapRegions == null && waits.DeferredGapRegions != null && waits.DeferredGapRegions.SequenceEqual(new[] { HoleL, RimY, HoleR, RimY, RimY + 32f }));
		Test("deferred: HoleAt finds it, flagged not installed; the slot test is the same", waits.HoleAt(MidX, RimY + 31f, 2f, out var hw) && !hw.Installed && InSlot(waits, MidX, RimY + 31f, out _, out _));
		var kept = Mesh(Scene(1, 2), feetInHole: true, installed: m);
		Test("installed: a bridge the engine already holds stays whoever stands under it (the seed's case: laid first, the fighter under it)",
			kept.GapBridges == 1 && kept.DeferredGaps == 0 && kept.HoleAt(MidX, RimY + 31f, 2f, out var hk) && hk.Installed);
		var gateOff = Mesh(Scene(1, 2), gate: false);
		Test("gate off: no regions, nowhere is a hole (today's meshes)", gateOff.GapRegions == null && gateOff.DeferredGapRegions == null && !gateOff.HoleAt(MidX, RimY + 20f, 2f, out _));

		var two = Mesh(Scene(2, 2));
		Test("2 tiles: a 2-tile hole is not bridged and is nowhere a slot", two.GapRegions == null && two.DeferredGapRegions == null && !two.HoleAt(MidX, RimY + 20f, 2f, out _) && !two.HoleAt(MidX + 16f, RimY + 20f, 2f, out _));
		var two2 = Mesh(Scene(2, 2), feetInHole: true);
		Test("2 tiles: with a fighter in it nothing waits either", two2.DeferredGaps == 0 && two2.DeferredGapRegions == null);

		var open = Mesh(Scene(1, 99));
		Test("open hole: a hole to the window's bottom is bridged and its region reaches the bottom of the window (no floor needed)", open.GapBridges == 1 && open.GapRegions[4] == H * 16f && open.HoleAt(MidX, RimY + 400f, 2f, out _), string.Join(",", open.GapRegions ?? Array.Empty<float>()));

		// the report of the 23rd: a thin band over a wide cavity, a one-tile opening
		var lava = Mesh(Scene(1, 1, cavity: true));
		Test("cavity: a one-tile opening in a band one tile thick over a wide cavity is bridged (any depth)", lava.GapBridges == 1 && lava.GapRegions[1] == RimY);
		float cavFloor = (Rim + 13) * 16f - 1f;
		bool cavColumn = lava.HoleAt(MidX, cavFloor, 2f, out _), cavSlot = InSlot(lava, MidX, cavFloor, out _, out int gapCav);
		Test("cavity: a fighter standing in the cavity under the opening is in the hole's column but has no walls: not in the slot", cavColumn && !cavSlot && gapCav == -1, $"gap {gapCav}");
		Test("cavity: ... and a fighter in the cavity to the side of the opening is not in the hole at all", !lava.HoleAt(MidX + 80f, cavFloor, 2f, out _) && !InSlot(lava, MidX + 80f, cavFloor, out _, out _));
		var shaft = Mesh(Scene(1, 3, cavity: false));
		Test("shaft: in a one-tile shaft three deep, near its floor, the walls close in: in the slot", InSlot(shaft, MidX, RimY + 47f, out _, out int gapShaft) && gapShaft >= 14 && gapShaft <= 18, $"gap {gapShaft}");

		var slotA = new CollisionMesh.HoleSlot(0f, 100f, 16f, 108f, 140f, true);
		Test("surface: a half-tile rim step slopes the surface between the rims, clamped outside them", slotA.SurfaceAt(0f) == 100f && slotA.SurfaceAt(8f) == 104f && slotA.SurfaceAt(16f) == 108f && slotA.SurfaceAt(-5f) == 100f && slotA.SurfaceAt(99f) == 108f);

		Test("solid: a pixel inside a solid tile is solid, the empty hole and the sky are not, outside the grid is not (unknown is not a wall)",
			m.SolidAtPx(MidX - 40f, RimY + 20f) && !m.SolidAtPx(MidX, RimY + 20f) && !m.SolidAtPx(MidX, RimY - 20f) && !m.SolidAtPx(-5f, 5f) && !m.SolidAtPx(W * 16f + 5f, RimY + 20f) && !m.SolidAtPx(MidX, H * 16f + 5f));
		var bare = new CollisionMesh();
		Test("solid: a mesh without a grid has no walls and no holes", !bare.SolidAtPx(10f, 10f) && !bare.HoleAt(10f, 10f, 2f, out _));
	}


	// ---------------------------------------------------------------- 3. the temporal contract (HoleRescueController on a scripted engine)

	/// <summary>One command the controller queued: what it asked for and WHO the fighter was in the engine at that moment.</summary>
	readonly record struct Cmd(uint Frame, uint FrameNow, float Dy, int Session, int Spawn, uint Generation, float FromY, int Start = -1);

	/// <summary>
	/// A scripted engine and world for the controller, stepped in the order EngineDriver.PreUpdate runs the hole rescue: the host's events of the tick
	/// (a fighter change, a re-creation, a resync...), BeforeStep, the engine's step (a queued displacement carries the fighter and makes it fall-state;
	/// otherwise a wedged fighter vibrates in place), what the step gives the fighter (hitlag, a grab...), AfterStep, and the streamer (a rebuild lays a
	/// waiting bridge unless another fighter occupies the hole).
	/// </summary>
	sealed class Sim : IHoleRescueEngine
	{
		public int Session = 1, Spawn = 1, Action = 16, Kind = 4;
		public uint Generation = 7, Frame = 100;
		public bool Exists = true, Detached, HasMesh = true, Locked, Holding, Held, Wof;
		public float X = -184.2f, Y = 41.14f, Percent = 32.97f, Hitlag;
		/// <summary>A notch at tile (100, 40): its rim 4.57 u + 1 u of clearance above the fighter's y.</summary>
		public HoleSpot Spot = new(7, 100, 40, 1600f, 1616f, 640f, 45.7f, false, 16);
		/// <summary>When set, Bridge() answers from this mesh through HoleMeshProbe (the real identity check), not from the script.</summary>
		public CollisionMesh Mesh;
		public bool SlotEnabled = true, Over = true, Occupied, Decline, FallBackOnLaid;
		/// <summary>
		/// The engine's own guard at the moment a displacement would apply (mtbw_lift_call_ok): declined when the fighter is in hitlag, holds someone, is held, or is in
		/// an action that is neither Wait nor in the lift family (the neutral pad's continuations of the host's own states). The other half of the guard, the host's rule
		/// on the state at the START of the step, is the controller's own BeforeStep check here (a command is never sent for such a state).
		/// </summary>
		public bool NativeGuard = true;
		public HoleBridge Br = HoleBridge.Waiting;
		public int Rc, Rebuilds, Ticks;
		public string Dll = "dll-a";
		public readonly List<Cmd> Commands = new();
		public readonly List<string> Lines = new();
		public readonly HoleRescueController C;
		float _pending;
		int _pendingStart;
		bool _rebuilt;

		public Sim() { C = new HoleRescueController(this); }

		public HoleFighter Fighter() => new(Session, Spawn, Generation, Frame, Exists, Detached, HasMesh, Action, Kind, X, Y, Percent, Hitlag, Locked, Holding, Held, Wof);
		public bool SlotAt(float x, float y, out HoleSpot spot) { spot = Spot; return SlotEnabled && y < Spot.TargetY - 0.5f; }
		public HoleBridge Bridge(in HoleSpot s) => Mesh != null ? HoleMeshProbe.Bridge(Mesh, in s) : Br;
		public bool OverSlot(in HoleSpot s, float x) => Over;
		public int QueueLift(uint frame, float dy, int startAction)
		{
			Commands.Add(new Cmd(frame, Frame, dy, Session, Spawn, Generation, Y, startAction));
			if (Rc >= 0)
			{
				_pending = dy;
				_pendingStart = startAction;
			}
			return Rc;
		}
		public void Rebuild(in HoleSpot s) { Rebuilds++; _rebuilt = true; }
		public string DllKey => Dll;
		public void Log(string line) => Lines.Add(line);

		public int Count(string text) => Lines.Count(l => l.Contains(text));
		public string Last => Lines.Count == 0 ? "" : Lines[^1];
		public HoleRescueController.Phase State => C.State;

		/// <summary>
		/// One host tick. <paramref name="host"/>: the host's events before the step; <paramref name="acquired"/>: what the step's input and animation give the
		/// fighter BEFORE the engine applies a queued displacement (an attack, a jump, hitlag...: the engine's guard sees it); <paramref name="inStep"/>: what the
		/// step gave the fighter after it (a hit: the engine applies the displacement first and the hit after it).
		/// </summary>
		public void Tick(bool demand = true, Action host = null, Action inStep = null, Action acquired = null)
		{
			host?.Invoke();
			C.BeforeStep();
			acquired?.Invoke();
			if (_pending > 0f)
			{
				bool declined = Decline || (NativeGuard && !(Hitlag <= 0f && !Holding && !Held && (Action == 14 || HoleRescuePolicy.IsEffort(Action))));
				if (!declined)
				{
					Y += _pending;
					if (!HoleRescueController.IsFall(Action))
						Action = 30;
				}
				_pending = 0f;
			}
			else if (SlotEnabled && Y < Spot.TargetY - 0.5f)
				X += Ticks % 2 == 0 ? 1.35f : -1.35f;   // the wedge: the walls give back every move, +-1.35 u
			Frame++;
			Ticks++;
			inStep?.Invoke();
			C.AfterStep(demand);
			if (_rebuilt && !Occupied)
			{
				_rebuilt = false;
				Br = HoleBridge.Laid;
				if (FallBackOnLaid)
					Y = 41.14f;   // the bridge is laid with the fighter under it again
			}
		}

		public void Run(int n, bool demand = true) { for (int i = 0; i < n; i++) Tick(demand); }

		/// <summary>Ticks until the controller is Lifting (the decision); the ticks it took.</summary>
		public int RunToDecision(int max = 200)
		{
			for (int i = 1; i <= max; i++)
			{
				Tick();
				if (C.State == HoleRescueController.Phase.Lifting)
					return i;
			}
			return 0;
		}

		/// <summary>The fighter is replaced in place: the same place and frame, another identity (a re-creation where it stands, a resync, a fighter change).</summary>
		public void Recreate(bool session = false, bool spawn = false, bool generation = false)
		{
			if (session) Session++;
			if (spawn) Spawn++;
			if (generation) Generation++;
		}
	}

	/// <summary>A hole whose rim is 27 u above the fighter: a lift of five commands (6, 6, 6, 6, 3).</summary>
	static Sim Deep()
	{
		var s = new Sim();
		s.Spot = new HoleSpot(7, 100, 40, 1600f, 1616f, 640f, s.Y + 27f, false, 16);
		return s;
	}

	/// <summary>A lift decided at the end of the 20th step, the controller Lifting with no command sent yet.</summary>
	static Sim Decided(Sim s = null)
	{
		s ??= new Sim();
		s.RunToDecision();
		return s;
	}

	static void Lifecycle()
	{
		// ---- the happy path, tick by tick
		var h = new Sim();
		h.Run(19);
		Test("lifecycle: 19 steps wedged with the pad asking decide nothing: Idle, no line, no command", h.State == HoleRescueController.Phase.Idle && h.Lines.Count == 0 && h.Commands.Count == 0);
		h.Tick();
		Test("lifecycle: the 20th decides: Lifting, ONE line, 'lift requested' (it does not claim the fighter was carried), no command yet",
			h.State == HoleRescueController.Phase.Lifting && h.Lines.Count == 1 && h.Lines[0].Contains("lift requested") && h.Lines[0].Contains("will be carried up") && !h.Lines[0].Contains("was carried") && !h.Lines[0].Contains("has been carried") && h.Commands.Count == 0, h.Last);
		Test("lifecycle: the line says the action becomes Fall (ftCo_Fall_Enter changes it), that nothing is re-created, and which fighter and hole",
			h.Lines[0].Contains("Fall") && h.Lines[0].Contains("no re-creation") && h.Lines[0].Contains("generation 7") && h.Lines[0].Contains("tile (100, 40)") && h.Lines[0].Contains("spawn 1"));
		float y0 = h.Y;
		h.Tick();
		Test("lifecycle: the next tick sends the command for the engine's NEXT frame, for the whole 4.56 u, to the fighter it was decided for",
			h.Commands.Count == 1 && h.Commands[0].Frame == h.Commands[0].FrameNow && MathF.Abs(h.Commands[0].Dy - (h.Spot.TargetY - y0)) < 0.001f && h.Commands[0].Spawn == 1 && h.Commands[0].Generation == 7 && h.Commands[0].Session == 1);
		Test("lifecycle: the engine carried it (y up to the rim), the action is Fall now and the lift went on without an abort", MathF.Abs(h.Y - h.Spot.TargetY) < 0.001f && h.Action == 30 && h.C.Aborts == 0 && h.C.Policy.Completed == 1 && h.Rebuilds == 1);
		Test("lifecycle: the end asks the streamer for ONE rebuild and the success is not claimed yet (the bridge is checked first): 1 line so far",
			h.Rebuilds == 1 && h.Count("lift done") == 0 && h.C.BridgesLaid == 0 && h.State == HoleRescueController.Phase.WatchingBridge);
		h.Tick();
		Test("lifecycle: the next step sees the bridge laid in the mesh and only then says 'lift done': exactly two lines in all (requested, done)",
			h.State == HoleRescueController.Phase.Idle && h.C.BridgesLaid == 1 && h.C.BridgesWaiting == 0 && h.Lines.Count == 2 && h.Count("lift done") == 1 && h.Last.Contains("bridge is laid"), h.Last);
		h.Run(300);
		Test("lifecycle: and nothing more for 300 steps (it stands on the rim, out of the slot)", h.Lines.Count == 2 && h.Commands.Count == 1 && h.C.Aborts == 0);

		var laid = Decided(new Sim { Br = HoleBridge.Laid });
		laid.Run(5);
		Test("lifecycle: a hole whose bridge was already laid over the fighter (the seed's case): lifted, the bridge is there, 'lift done' at once", laid.C.BridgesLaid == 1 && laid.Count("lift done") == 1 && laid.Rebuilds == 1 && laid.Commands.Count == 1);

		// ---- a lift of five commands
		var deep = Decided(Deep());
		deep.Run(8);
		Test("lifecycle: 27 u to go = five commands of 6, 6, 6, 6 and 3 u, each for the frame it was queued in, all for the same fighter",
			deep.Commands.Count == 5 && deep.Commands.Select(c => c.Dy).Zip(new[] { 6f, 6f, 6f, 6f, 3f }, (a, b) => MathF.Abs(a - b) < 0.001f).All(x => x) && deep.Commands.All(c => c.Frame == c.FrameNow && c.Spawn == 1 && c.Generation == 7 && c.Session == 1) && deep.C.Policy.Completed == 1);

		// ---- Astra, high: a pending lift must never be applied to the NEW fighter
		foreach (var (name, session, spawn, generation) in new[] { ("a new session", true, false, false), ("a new spawn (re-creation / resync / fighter change)", false, true, false), ("a new generation", false, false, true) })
		{
			var s = Decided();
			int before = s.Commands.Count;
			s.Tick(host: () => s.Recreate(session, spawn, generation));
			Test($"identity: {name} between the decision and the first command: NOTHING is sent (the new fighter, in the same place, gets no command), the lift is aborted and says so",
				s.Commands.Count == before && s.C.Aborts == 1 && s.State == HoleRescueController.Phase.Idle && s.C.LastAbort.Contains("nothing was sent to the new one") && s.Rebuilds == 0, s.C.LastAbort);
			s.SlotEnabled = false;
			s.Run(300);
			Test($"identity: {name}: and it stays that way for 300 steps (the new fighter is not in a slot): no command ever", s.Commands.Count == before && s.Count("lift") == 2);

			var d = Deep();
			Decided(d);
			d.Run(2);
			int sent = d.Commands.Count;
			d.Tick(host: () => d.Recreate(session, spawn, generation));
			Test($"identity: {name} in the middle of a lift (after {sent} commands): not one more is sent, all the commands that left were for the fighter it was decided for",
				d.Commands.Count == sent && sent == 2 && d.Commands.All(c => c.Spawn == 1 && c.Generation == 7 && c.Session == 1) && d.C.Aborts == 1 && d.Rebuilds == 0 && d.C.Policy.Completed == 0, d.C.LastAbort);
		}

		// a fighter replaced during the step itself is noticed after it
		var inStepNew = Decided(Deep());
		inStepNew.Run(1);
		inStepNew.Tick(inStep: () => inStepNew.Recreate(generation: true));
		Test("identity: a fighter replaced inside the step is noticed right after it: the lift ends, aborted (not completed), nothing more is sent",
			inStepNew.State == HoleRescueController.Phase.Idle && inStepNew.C.Aborts == 1 && inStepNew.C.Policy.Completed == 0 && inStepNew.C.LastAbort.Contains("changed during the step"));
		int sentAfter = inStepNew.Commands.Count;
		inStepNew.SlotEnabled = false;
		inStepNew.Run(100);
		Test("identity: ... and the new fighter is not touched afterwards", inStepNew.Commands.Count == sentAfter);

		// the new fighter that is itself wedged in the same hole earns its own lift after its own wait
		var again = Decided();
		again.Tick(host: () => again.Recreate(spawn: true));   // this tick is the new fighter's first step in the slot
		int sentThen = again.Commands.Count;
		int newDecision = again.RunToDecision();
		again.Tick();
		Test("identity: a re-created fighter that is wedged in the same hole is judged from zero: its own 20 steps (the re-creation tick and 19 more), then its own lift, attempt 1, for ITS identity",
			newDecision == 19 && again.Commands.Count == sentThen + 1 && again.Commands[^1].Spawn == 2 && again.C.Policy.Attempts == 1, $"decision after {newDecision} more, spawn of the command {again.Commands[^1].Spawn}");

		// the same identity but moved by the host between two steps (an in-place respawn, a resync that kept the generation)
		foreach (var (name, move) in new (string, Action<Sim>)[] { ("moved far (a respawn in place)", q => { q.X += 300f; q.Y -= 50f; }), ("moved up a little (a nudge)", q => q.Y += 0.5f), ("the frame counter jumped back", q => q.Frame = 3) })
		{
			var s = Decided();
			s.Tick(host: () => move(s));
			Test($"continuity: the same fighter {name} between two steps: nothing is sent, aborted", s.Commands.Count == 0 && s.C.Aborts == 1 && s.C.LastAbort.Contains("moved between two steps"), s.C.LastAbort);
		}

		// ---- Astra, high: the exemptions are checked again before every command and after every step
		var exemptions = new (string Name, Action<Sim> Set, string Expect)[]
		{
			("hitlag", q => q.Hitlag = 4f, "hitlag"),
			("the input lock", q => q.Locked = true, "locked"),
			("it grabbed someone", q => q.Holding = true, "holds someone"),
			("it was grabbed", q => q.Held = true, "is held"),
			("the Wall of Flesh fight", q => q.Wof = true, "Wall of Flesh"),
			("a guard (Guard 178)", q => q.Action = 178, "stands still by design"),
			("hanging on a ledge (CliffWait 253)", q => q.Action = 253, "stands still by design"),
			("a thrown fighter's action (ThrownF 239)", q => q.Action = 239, "stands still by design"),
			("down (DownBoundU 183)", q => q.Action = 183, "stands still by design"),
			("a jump (JumpAerialF 27)", q => q.Action = 27, "action changed"),
			("an attack (Attack11 44)", q => q.Action = 44, "action changed"),
			("the fighter detached", q => q.Detached = true, "detached"),
			("no collision mesh", q => q.HasMesh = false, "no collision mesh"),
		};
		foreach (var (name, set, expect) in exemptions)
		{
			// before the command: the exemption is there when the tick begins
			var b = Decided(Deep());
			b.Run(2);
			int sent = b.Commands.Count;
			b.Tick(host: () => set(b));
			Test($"exemption before a command: {name} arrives in the middle of a lift (after {sent} commands): no command is sent, the lift is aborted with the reason",
				b.Commands.Count == sent && b.C.Aborts == 1 && b.State == HoleRescueController.Phase.Idle && b.C.LastAbort.Contains(expect) && b.C.Policy.Completed == 0 && b.Rebuilds == 0, b.C.LastAbort);
			b.Run(60);
			Test($"exemption before a command: {name}: and not one command after it, 60 steps later", b.Commands.Count == sent);

			// inside the step: the step gave it to the fighter
			var a = Decided(Deep());
			a.Run(2);
			int sentA = a.Commands.Count;
			a.Tick(inStep: () => set(a));
			Test($"exemption after a step: {name} acquired inside the step: the lift ends there, aborted with the reason (the command that left was the last)",
				a.Commands.Count == sentA + 1 && a.C.Aborts == 1 && a.State == HoleRescueController.Phase.Idle && a.C.LastAbort.Contains(expect) && a.C.Policy.Completed == 0 && a.Rebuilds == 0, a.C.LastAbort);
			a.Run(60);
			Test($"exemption after a step: {name}: and nothing after it", a.Commands.Count == sentA + 1);
		}
		var gone = Decided(Deep());
		gone.Run(2);
		gone.Tick(host: () => gone.Exists = false);
		Test("exemption: the fighter gone (no longer exists) mid-lift: nothing is sent, aborted", gone.C.Aborts == 1 && gone.Commands.Count == 2 && gone.C.LastAbort.Contains("gone"));
		var decision = new Sim { Hitlag = 2f };
		decision.Run(100);
		Test("exemption: under hitlag at the decision nothing is decided either (the same function)", decision.Lines.Count == 0 && decision.Commands.Count == 0);

		// the fall family is the lift's own doing
		var fall = Decided(Deep());
		fall.Run(1);
		bool startedAsFall = HoleRescueController.IsFall(fall.Action);
		var seenActions = new List<int>();
		for (int i = 0; i < 4; i++)
		{
			int act = 29 + (i % 6);
			fall.Tick(host: () => fall.Action = act);
			seenActions.Add(act);
		}
		Test("fall family: the lift's own ftCo_Fall_Enter changes the action to Fall (29..34); that is allowed and the lift goes on to the rim",
			startedAsFall && fall.C.Aborts == 0 && fall.Commands.Count == 5 && fall.C.Policy.Completed == 1, string.Join(",", seenActions));
		Test("fall family: the fall actions are 29..34 and nothing else (not the landing, not a special fall)", Enumerable.Range(0, 400).Where(HoleRescueController.IsFall).SequenceEqual(Enumerable.Range(29, 6)));
		var jumped = Decided(Deep());
		jumped.Run(2);
		jumped.Tick(host: () => jumped.Action = 27);
		Test("fall family: a jump in the air (27) is the player taking over: the lift stops", jumped.C.Aborts == 1 && jumped.Commands.Count == 2);

		// ---- the slot and the hole are validated again before each command
		var left = Decided(Deep());
		left.Run(2);
		left.Tick(host: () => left.Over = false);
		Test("slot: the fighter out of the slot sideways mid-lift: nothing is sent, aborted", left.C.Aborts == 1 && left.Commands.Count == 2 && left.C.LastAbort.Contains("left the slot"), left.C.LastAbort);
		var edited = Decided(Deep());
		edited.Run(2);
		edited.Tick(host: () => edited.Br = HoleBridge.Gone);
		Test("hole: the hole gone from the mesh mid-lift (a tile edit, the window moved): nothing is sent, aborted", edited.C.Aborts == 1 && edited.Commands.Count == 2 && edited.C.LastAbort.Contains("no longer in the mesh"), edited.C.LastAbort);

		// the claim of round 3, true now: the slot and the hole are checked after the step too (while the lift is to go on), not only before the next command
		var driftHole = Decided(Deep());
		driftHole.Run(2);
		int sentDrift = driftHole.Commands.Count;
		driftHole.Tick(inStep: () => driftHole.Br = HoleBridge.Changed);
		Test("hole after the step: a rim edit that lands in the step of a command stops the lift right after that step (the command of that step was the last), says the rim geometry changed, and completes nothing",
			driftHole.C.Aborts == 1 && driftHole.Commands.Count == sentDrift + 1 && driftHole.C.LastAbort.Contains("rim geometry changed") && driftHole.C.Policy.Completed == 0 && driftHole.Rebuilds == 0, driftHole.C.LastAbort);
		var driftSlot = Decided(Deep());
		driftSlot.Run(2);
		driftSlot.Tick(inStep: () => driftSlot.Over = false);
		Test("slot after the step: the fighter out of the slot sideways in the step of a command: the lift stops right after that step",
			driftSlot.C.Aborts == 1 && driftSlot.Commands.Count == 3 && driftSlot.C.LastAbort.Contains("left the slot"), driftSlot.C.LastAbort);
		var driftLast = Decided(new Sim { Occupied = true });
		driftLast.Tick(inStep: () => driftLast.Br = HoleBridge.Changed);
		Test("hole after the step: the same edit in the step that ENDS the lift (the fighter is on the rim): not an abort; the watch reports it as not verified", driftLast.C.Aborts == 0 && driftLast.C.Policy.Completed == 1 && driftLast.State == HoleRescueController.Phase.WatchingBridge);

		// ---- the engine declines or refuses
		var declined = Decided(Deep());
		declined.Run(2);
		declined.Decline = true;
		declined.Tick();
		Test("native guard: a command the engine declined inside the step (the fighter did not rise) stops the lift: aborted, not completed, no more commands",
			declined.C.Aborts == 1 && declined.C.Policy.Completed == 0 && declined.Commands.Count == 3 && declined.C.LastAbort.Contains("did not carry"), declined.C.LastAbort);
		declined.Run(50);
		Test("native guard: ... and it does not insist (50 steps later still 3 commands, no rebuild)", declined.Commands.Count == 3 && declined.Rebuilds == 0);

		// the engine's guard at the displacement (round 4): hitlag, a hold either way, or an action that is neither Wait nor in the lift family is declined, nothing moves;
		// the controller sees the fighter not carried and stops. (The states that exist when the step BEGINS are the controller's own BeforeStep check; the bench's
		// N-matrix proves the engine applies the same rule at the start of the step on the real engine.)
		foreach (var (name, set) in new (string, Action<Sim>)[]
		{
			("hitlag", q => q.Hitlag = 3f), ("it grabbed someone", q => q.Holding = true), ("it was grabbed", q => q.Held = true),
			("an attack (Attack11 44)", q => q.Action = 44), ("a smash charge (AttackS4Hold 58)", q => q.Action = 58), ("a special (351)", q => q.Action = 351),
			("a guard (178)", q => q.Action = 178), ("damage with no hitlag (DamageN1 75)", q => q.Action = 75),
			("the damage fall (38)", q => q.Action = 38), ("down (183)", q => q.Action = 183), ("a ledge (253)", q => q.Action = 253), ("a grab (Catch 212)", q => q.Action = 212),
			("a landing (42)", q => q.Action = 42), ("a crouch (39)", q => q.Action = 39),
		})
		{
			var gd = Decided(Deep());
			gd.Run(2);
			float yBefore = gd.Y;
			int sentGd = gd.Commands.Count;
			gd.Tick(acquired: () => set(gd));
			Test($"engine guard (scripted): {name} at the moment of the displacement: the engine declines (the fighter does not rise), the controller sees it and aborts; one command was sent, no more",
				MathF.Abs(gd.Y - yBefore) < 0.001f && gd.Commands.Count == sentGd + 1 && gd.C.Aborts == 1 && gd.C.Policy.Completed == 0 && gd.Rebuilds == 0, gd.C.LastAbort);
		}
		foreach (var (name, set) in new (string, Action<Sim>)[]
		{
			("a fall action (Fall 30)", q => q.Action = 30), ("the action of the decision (Walk 16) unchanged", q => { }), ("Wait (the neutral pad's continuation of a walk)", q => q.Action = 14),
			("a run brake (23, the neutral pad's continuation of a run)", q => q.Action = 23), ("the jump after the squat (JumpF 25)", q => q.Action = 25),
		})
		{
			var ok = Decided(Deep());
			ok.Run(2);
			float yBefore = ok.Y;
			ok.Tick(acquired: () => set(ok));
			Test($"engine guard (scripted): {name} at the moment of the displacement: the displacement is applied (the host's after-step check sees the fall action the first command gives a grounded fighter)", ok.Y > yBefore + 5f);
		}
		Test("engine guard (scripted): every command carries the action the lift was decided in (Walk 16), including those sent while the fighter is already in Fall",
			new Func<bool>(() => { var q = Decided(Deep()); q.Run(8); return q.Commands.Count == 5 && q.Commands.All(c => c.Start == 16); })());

		var refused = Decided(Deep());
		refused.Rc = MeleeCore.E_STATE;
		refused.Run(2);
		refused.Rc = 0;
		refused.Run(10);
		Test("refusals: two refusals in a row and then success: the lift goes on and finishes (nothing aborted)", refused.C.Aborts == 0 && refused.C.Policy.Completed == 1);
		var refused3 = Decided(Deep());
		refused3.Rc = MeleeCore.E_STATE;
		refused3.Run(10);
		Test("refusals: three in a row abort it ('the engine refused the command 3 times'), once, and nothing is asked after", refused3.C.Aborts == 1 && refused3.Commands.Count == 3 && refused3.C.LastAbort.Contains("refused the command 3 times") && refused3.Count("lift aborted") == 1, refused3.C.LastAbort);

		foreach (int rc in new[] { MeleeCore.E_ARG, MeleeCore.E_UNSUPPORTED })
		{
			var u = Decided();
			u.Rc = rc;
			u.Run(2);
			Test($"unsupported DLL (answer {rc}): one line says it cannot lift, the rescue is off for that DLL, nothing moved; the lines are 'requested' and 'cannot lift' and never 'done'",
				u.C.Unsupported && u.State == HoleRescueController.Phase.Idle && u.Lines.Count == 2 && u.Count("lift requested") == 1 && u.Count("cannot lift") == 1 && u.Count("lift done") == 0 && u.Count("will be carried") == 1 && u.C.Policy.Completed == 0 && u.Rebuilds == 0 && Math.Abs(u.Y - 41.14f) < 0.001f);
			u.Run(500);
			Test($"unsupported DLL (answer {rc}): it is not asked again for that DLL (500 steps, still 2 lines and 1 command)", u.Lines.Count == 2 && u.Commands.Count == 1);
			u.Dll = "dll-b";
			u.Rc = 0;
			int again2 = u.RunToDecision();
			Test($"unsupported DLL (answer {rc}): another DLL is tried again", !u.C.Unsupported && again2 > 0);
		}

		// ---- the end of a lift is verified against the mesh (Astra, medium: MarkDirty does not guarantee the bridge)
		var nana = Decided(new Sim { Occupied = true });
		nana.Run(2 + HoleRescueController.BridgeWatchFrames + 2);
		Test("bridge: another fighter occupies the hole (Nana, a CPU, a second player): the rebuild is asked once, the bridge never comes, and after 30 steps the line says it STILL WAITS; no 'lift done'",
			nana.Rebuilds == 1 && nana.C.BridgesWaiting == 1 && nana.C.BridgesLaid == 0 && nana.Count("lift done") == 0 && nana.Count("still waits") == 1 && nana.Last.Contains("another fighter") && nana.State == HoleRescueController.Phase.Idle, nana.Last);
		var late2 = Decided(new Sim());
		late2.Br = HoleBridge.Waiting;
		late2.Occupied = true;
		late2.Run(10);
		late2.Occupied = false;
		late2.Run(30);
		Test("bridge: a bridge that comes a few steps late (the occupant left within the watch) is reported as done, once", late2.C.BridgesLaid == 1 && late2.C.BridgesWaiting == 0 && late2.Count("lift done") == 1 && late2.Count("still waits") == 0);
		var vanished = Decided(new Sim { Occupied = true });
		vanished.Run(3);
		vanished.Br = HoleBridge.Gone;
		vanished.Run(3);
		Test("bridge: the hole leaving the mesh after the lift is said as such, not as a laid bridge", vanished.C.BridgesLaid == 0 && vanished.Count("no longer in the mesh") == 1 && vanished.State == HoleRescueController.Phase.Idle);

		// round 4 (Astra, low): Gone is NOT a success. The hole can leave the window or be edited; nothing is concluded about the fighter from a hole that is not there
		foreach (var (name, lostState, expect) in new[] { ("gone from the mesh (the window moved, a tile edit)", HoleBridge.Gone, "no longer in the mesh"), ("changed (a rim edit)", HoleBridge.Changed, "no longer the hole it was") })
		{
			foreach (var (where, setY) in new (string, Action<Sim>)[] { ("the fighter on the rim", q => { }), ("the fighter back in the column under the rim", q => q.Y = 41.14f), ("the fighter far away along the rim", q => { q.Over = false; q.X += 400f; }) })
			{
				var g = Decided(new Sim { Occupied = true });
				g.Run(3);
				setY(g);
				g.Br = lostState;
				g.Run(3);
				Test($"bridge: the hole {name} 3 steps after the lift, {where}: ONE line, 'outcome NOT verified', never 'lift done' (done {g.Count("lift done")}, lost {g.C.HolesLost}, laid {g.C.BridgesLaid})",
					g.Count("lift done") == 0 && g.Count("outcome NOT verified") == 1 && g.Last.Contains(expect) && g.C.HolesLost == 1 && g.C.BridgesLaid == 0 && g.C.BridgesWaiting == 0 && g.State == HoleRescueController.Phase.Idle && g.Lines.Count == 2, g.Last);
			}
		}
		var lostAtOnce = Decided(new Sim { Occupied = true });
		lostAtOnce.Tick(inStep: () => lostAtOnce.Br = HoleBridge.Gone);   // the window moves in the very step that ends the lift
		lostAtOnce.Run(3);
		Test("bridge: the hole gone from the mesh in the step that ends the lift (the first watched step): not 'done' either, the real outcome is said", lostAtOnce.Count("lift done") == 0 && lostAtOnce.Count("outcome NOT verified") == 1 && lostAtOnce.C.BridgesLaid == 0 && lostAtOnce.C.HolesLost == 1);
		var fellBack = Decided(new Sim { FallBackOnLaid = true });
		fellBack.Run(6);
		Test("bridge: the bridge laid with the fighter under it again (it fell back in): said as such ('back in the hole'), not 'lift done'; counted apart",
			fellBack.Count("lift done") == 0 && fellBack.Count("back in the hole") == 1 && fellBack.C.BridgesBack == 1 && fellBack.C.BridgesLaid == 0 && fellBack.C.BridgesWaiting == 0, fellBack.Last);
		fellBack.FallBackOnLaid = false;
		int secondDecision = fellBack.RunToDecision(400);
		Test("bridge: ... and after the cool-down the fighter that is still wedged is judged again (a second lift)", secondDecision > 0 && fellBack.C.Policy.Lifts == 2, $"decision after {secondDecision}");
		var awayLate = Decided(new Sim { Occupied = true });
		awayLate.Run(5);
		awayLate.Over = false;
		awayLate.Y = 20f;   // walked off the rim onto lower ground, away from the hole's column
		awayLate.Occupied = false;
		awayLate.Run(5);
		Test("bridge: a bridge that is laid late while the fighter has walked away along a lower floor (not under the rim in the hole's column) is 'lift done'", awayLate.Count("lift done") == 1 && awayLate.C.BridgesLaid == 1 && awayLate.C.BridgesBack == 0);

		// ---- the hole's identity during the lift (Astra, medium): the whole rim geometry, on the controller with real meshes
		{
			var meshA = Mesh(RimScene(false, true));   // rims 640 / 648 px
			Sim Mk(CollisionMesh start)
			{
				var q = new Sim { Mesh = start };
				float ux = TileCollision.PxToUnitsX(MidX, OriginX), uy = TileCollision.PxToUnitsY(RimY + 31f, OriginY);
				bool found = HoleMeshProbe.SlotAt(start, ux, uy, 1f, out var sp);
				Test("sim setup: the fighter at the floor of the scene's hole is in its slot", found);
				q.X = ux; q.Y = sp.TargetY - 27f; q.Spot = sp;
				return q;
			}
			var edit = Decided(Mk(meshA));
			edit.Run(2);
			int sentEdit = edit.Commands.Count;
			var meshB = Mesh(RimScene(true, true));    // the left rim lowered by half a block: 648 / 648 (the max, the old identity, is the same)
			bool oldWouldPass = MathF.Max(edit.Spot.Y0, edit.Spot.Y1) == 648f && meshB.HoleAt(MidX, RimY + 40f, 2f, out var hB) && MathF.Max(hB.Y0, hB.Y1) == edit.Spot.RimPx;
			edit.Mesh = meshB;
			edit.Tick();
			Test("identity (Astra): a rim edited by half a block in the middle of a lift (rims 640/648 -> 648/648: the lower rim is the same, the surface under the fighter is not): no command is sent, the lift is aborted and says the rim geometry changed",
				oldWouldPass && edit.Commands.Count == sentEdit && edit.C.Aborts == 1 && edit.C.LastAbort.Contains("rim geometry changed") && edit.State == HoleRescueController.Phase.Idle && edit.Rebuilds == 0 && edit.C.Policy.Completed == 0, edit.C.LastAbort);
			edit.Run(80);
			Test("identity (Astra): ... and the lift is not retried at the old target (80 steps: no command)", edit.Commands.Count == sentEdit);

			var far = Decided(Mk(meshA));
			far.Run(2);
			var gSame = RimScene(false, true);
			gSame[Col + 30, Rim - 1] = TileCell.Solid;   // an edit far from the hole: the same hole, the same rims
			far.Mesh = Mesh(gSame);
			far.Run(10);
			Test("identity: an edit far from the hole (the same hole, the same rims) does not stop the lift: it completes", far.C.Aborts == 0 && far.C.Policy.Completed == 1 && far.Commands.Count == 5, far.C.LastAbort);

			foreach (var (name, scene) in new (string, TileCell[,])[]
			{
				("the half block on the right rim built up to a full block (640/648 -> 640/640)", RimScene(false, false)),
				("the half block moved from the right rim to the left (640/648 -> 648/640)", RimScene(true, false)),
			})
			{
				var q = Decided(Mk(meshA));
				q.Run(2);
				int sent = q.Commands.Count;
				q.Mesh = Mesh(scene);
				q.Tick();
				Test($"identity: {name} in the middle of a lift: stopped, nothing sent", q.Commands.Count == sent && q.C.Aborts == 1 && q.C.LastAbort.Contains("rim geometry changed"), q.C.LastAbort);
			}
			var dug = Decided(Mk(meshA));
			dug.Run(2);
			dug.Mesh = Mesh(Scene(2, 2));   // the hole dug wider: not a 1-tile hole any more
			dug.Tick();
			Test("identity: the hole dug wider mid-lift (no 1-tile hole in the column any more): stopped as 'no longer in the mesh'", dug.C.Aborts == 1 && dug.C.LastAbort.Contains("no longer in the mesh"), dug.C.LastAbort);

			// after the lift: the watch compares the same identity
			var meshWait = Mesh(RimScene(false, true), feetInHole: true);   // the bridge waits (a fighter's feet in the hole)
			var late = Decided(Mk(meshWait));
			late.Run(7);
			bool waiting = late.State == HoleRescueController.Phase.WatchingBridge && HoleMeshProbe.Bridge(meshWait, in late.Spot) == HoleBridge.Waiting;
			late.Mesh = Mesh(RimScene(true, true));
			late.Run(3);
			Test("identity: the rim edited after the lift, during the watch of a bridge that waits: 'outcome NOT verified' (changed), no 'lift done'", waiting && late.Count("lift done") == 0 && late.Count("no longer the hole it was") == 1 && late.C.HolesLost == 1, late.Last);
		}

		// the occupant stays and the fighter keeps falling back into the hole: three lifts, each says the bridge still waits, then the give-up for that hole
		var loop = new Sim { Occupied = true };
		for (int i = 0; i < 700; i++)
		{
			loop.Tick();
			if (loop.State == HoleRescueController.Phase.Idle && loop.Y >= loop.Spot.TargetY - 0.1f)
				loop.Y = 41.14f;   // it falls back into the hole once the lift is over
		}
		int lifts = loop.C.Policy.Lifts;
		Test("occupied hole, the fighter falling back in: three lifts, each ends with 'the bridge still waits', then ONE line gives up on the hole; it never says 'lift done'",
			lifts == 3 && loop.C.BridgesWaiting == 3 && loop.C.BridgesLaid == 0 && loop.Count("still waits") == 3 && loop.Count("gives up") == 1 && loop.Count("lift done") == 0, $"lifts {lifts}, waiting {loop.C.BridgesWaiting}, lines {loop.Lines.Count}");

		// ---- the give-up is per hole (the controller passes the hole's name)
		var perHole = new Sim { Occupied = true };
		while (perHole.Count("gives up") == 0 && perHole.Ticks < 2000)
		{
			perHole.Tick();
			if (perHole.State == HoleRescueController.Phase.Idle && perHole.Y >= perHole.Spot.TargetY - 0.1f)
				perHole.Y = 41.14f;
		}
		bool gaveUp = perHole.Count("gives up") == 1 && perHole.C.Policy.GaveUp;
		int liftsBefore = perHole.C.Policy.Lifts;
		perHole.Spot = new HoleSpot(8, 140, 40, 2240f, 2256f, 640f, 45.7f, false, 16);   // the fighter drops into ANOTHER hole
		perHole.Y = 41.14f;
		perHole.Occupied = false;
		int toNext = perHole.RunToDecision(60);
		Test("give-up per hole: after giving up on one hole a fighter wedged in ANOTHER one is lifted (20 steps), the old give-up does not block it", gaveUp && toNext == 20 && perHole.C.Policy.Lifts == liftsBefore + 1 && perHole.C.Policy.Attempts == 1, $"gaveUp {gaveUp}, decision after {toNext}");
		perHole.Run(5);
		perHole.Spot = new HoleSpot(7, 100, 40, 1600f, 1616f, 640f, 45.7f, false, 16);
		perHole.Y = 41.14f;
		perHole.Run(100);
		bool stillAlone = perHole.C.Policy.Lifts == liftsBefore + 1;
		perHole.Y = 41.14f;
		perHole.Run(700);
		Test("give-up per hole: the first hole stays alone for a while after the give-up, and is lifted again once it expires (600 steps)", stillAlone && perHole.C.Policy.Lifts >= liftsBefore + 2);

		// ---- the give-up through the controller with SEVERAL holes: A gives up, B gives up, back to A (Astra, low: a second give-up used to replace the first's key)
		var two = new Sim { Occupied = true };
		void LoopUntilGaveUp(Sim q, int count)
		{
			for (int i = 0; i < 3000 && q.Count("gives up") < count; i++)
			{
				q.Tick();
				if (q.State == HoleRescueController.Phase.Idle && q.Y >= q.Spot.TargetY - 0.1f)
					q.Y = 41.14f;
			}
		}
		var spotA = two.Spot;
		var spotB = new HoleSpot(8, 140, 40, 2240f, 2256f, 640f, 45.7f, false, 16);
		LoopUntilGaveUp(two, 1);
		two.Spot = spotB; two.Y = 41.14f;
		LoopUntilGaveUp(two, 2);
		bool bothGaveUp = two.Count("gives up") == 2 && two.C.Policy.GaveUpOn(7) && two.C.Policy.GaveUpOn(8);
		int liftsNow = two.C.Policy.Lifts;
		two.Spot = spotA; two.Y = 41.14f;
		two.Run(100);
		bool aStillAlone = two.C.Policy.Lifts == liftsNow;
		two.Spot = spotB; two.Y = 41.14f;
		two.Run(100);
		bool bStillAlone = two.C.Policy.Lifts == liftsNow;
		two.Spot = spotA; two.Y = 41.14f;
		two.Run(400);
		Test("give-up per hole, several holes, through the controller: A gives up (one line), B gives up (one line); back to A and then to B: neither is lifted while its own give-up lasts; A, which gave up first, is lifted again when ITS give-up expires",
			bothGaveUp && aStillAlone && bStillAlone && two.C.Policy.Lifts > liftsNow, $"both {bothGaveUp}, A alone {aStillAlone}, B alone {bStillAlone}, lifts {liftsNow} -> {two.C.Policy.Lifts}");

		// ---- the lines: one request, one result
		var one = Decided();
		one.Run(5);
		Test("log: a lift has exactly one 'requested' and one result line (done), never 'carried up' as a fact", one.Count("lift requested") == 1 && one.Count("lift done") == 1 && one.Lines.Count == 2 && one.Lines.All(l => !l.Contains(" carried up ") || l.Contains("will be carried up")));
		var ab2 = Decided(Deep());
		ab2.Run(1);
		ab2.Tick(host: () => ab2.Hitlag = 3f);
		Test("log: an aborted lift has one 'requested' and one 'aborted' line with the reason, and no 'done'", ab2.Count("lift requested") == 1 && ab2.Count("lift aborted") == 1 && ab2.Count("lift done") == 0 && ab2.Lines.Count == 2 && ab2.Last.Contains("hitlag"));

		// ---- the identity record
		var f1 = new HoleFighter(1, 2, 3, 4, true, false, true, 14, 4, 0, 0, 0, 0, false, false, false, false);
		var f2 = new HoleFighter(1, 2, 3, 99, true, false, true, 20, 4, 5, 5, 0, 0, false, false, false, false);
		Test("identity record: the same session, spawn and generation are the same fighter whatever its place, frame or action", f1.SameAs(in f2));
		Test("identity record: a different session, spawn or generation is another fighter",
			!f1.SameAs(new HoleFighter(9, 2, 3, 4, true, false, true, 14, 4, 0, 0, 0, 0, false, false, false, false)) && !f1.SameAs(new HoleFighter(1, 9, 3, 4, true, false, true, 14, 4, 0, 0, 0, 0, false, false, false, false))
			&& !f1.SameAs(new HoleFighter(1, 2, 9, 4, true, false, true, 14, 4, 0, 0, 0, 0, false, false, false, false)));
		Test("exemptions: a fighter with nothing in the way has none; the reasons are the ones the lifecycle tests lean on",
			HoleRescueController.Exemption(in f1) == null && HoleRescueController.Exemption(new HoleFighter(1, 2, 3, 4, true, false, true, 14, 4, 0, 0, 0, 1f, false, false, false, false)) == "hitlag"
			&& HoleRescueController.Exemption(new HoleFighter(1, 2, 3, 4, true, false, true, 178, 4, 0, 0, 0, 0, false, false, false, false), 14) != null);
	}


	// ---------------------------------------------------------------- 5. the hole's identity and the shared lift rule (round 4)

	/// <summary>Ground from row 40, the 1-tile hole at column 60 `depth` deep; the rims at columns 59 / 61 a half block when asked (that rim's surface 8 px lower: 648 instead of 640).</summary>
	static TileCell[,] RimScene(bool leftHalf, bool rightHalf, int depth = 2)
	{
		var g = Scene(1, depth);
		if (leftHalf) g[Col - 1, Rim] = TileCell.HalfBlock;
		if (rightHalf) g[Col + 1, Rim] = TileCell.HalfBlock;
		return g;
	}

	/// <summary>The spot of a fighter at the floor of the hole (the middle, 31 px under the rim line) in `m`, as the game reads it.</summary>
	static bool SpotIn(CollisionMesh m, out HoleSpot spot)
		=> HoleMeshProbe.SlotAt(m, TileCollision.PxToUnitsX(MidX, OriginX), TileCollision.PxToUnitsY(RimY + 31f, OriginY), 1f, out spot);

	static void Geometry()
	{
		var a = Mesh(RimScene(false, true));
		bool inA = SpotIn(a, out var sa);
		Test("probe: the slot of a hole with rims 640 / 648 px (a half block on the right rim): found; both rims, the column, the fighter's x and the surface under it are read; the target is that surface + 1 u",
			inA && sa.X0 == HoleL && sa.X1 == HoleR && sa.Y0 == 640f && sa.Y1 == 648f && sa.RimPx == 648f && sa.FighterPx == MidX && MathF.Abs(sa.SurfacePx - 644f) < 0.01f
			&& MathF.Abs(sa.TargetY - (TileCollision.PxToUnitsY(644f, OriginY) + 1f)) < 0.01f && sa.Installed && sa.GapPx >= 14 && sa.GapPx <= 18,
			inA ? $"rims {sa.Y0}/{sa.Y1}, surface {sa.SurfacePx}, target {sa.TargetY}, regions {string.Join(",", a.GapRegions ?? Array.Empty<float>())}" : "no slot; regions " + string.Join(",", a.GapRegions ?? Array.Empty<float>()));
		Test("probe: the same mesh built again, with an edit far away: the same hole (laid)", HoleMeshProbe.Bridge(a, in sa) == HoleBridge.Laid && HoleMeshProbe.Bridge(Mesh(RimScene(false, true)), in sa) == HoleBridge.Laid
			&& HoleMeshProbe.Bridge(Mesh(WithBlock(RimScene(false, true), Col + 30, Rim - 1)), in sa) == HoleBridge.Laid);
		a.HoleAt(MidX, RimY + 40f, 2f, out var holeA);
		var shifted = new CollisionMesh.HoleSlot(holeA.X0 + 16f, holeA.Y0, holeA.X1 + 16f, holeA.Y1, holeA.Bottom, true);
		var widerCol = new CollisionMesh.HoleSlot(holeA.X0, holeA.Y0, holeA.X1 + 1f, holeA.Y1, holeA.Bottom, true);   // one pixel wider: same rims, and the surface under the fighter within 0.5 px, so only the column tells it
		Test("identity: Same compares the column (a hole one tile over, or one pixel wider, is another hole) as well as the rims; the identical slot is the same",
			HoleMeshProbe.Same(in sa, in holeA) && !HoleMeshProbe.Same(in sa, in shifted) && !HoleMeshProbe.Same(in sa, in widerCol)
			&& !HoleMeshProbe.Same(in sa, new CollisionMesh.HoleSlot(holeA.X0, holeA.Y0 + 8f, holeA.X1, holeA.Y1, holeA.Bottom, true)) && !HoleMeshProbe.Same(in sa, new CollisionMesh.HoleSlot(holeA.X0, holeA.Y0, holeA.X1, holeA.Y1 + 8f, holeA.Bottom, true))
			&& HoleMeshProbe.Same(in sa, new CollisionMesh.HoleSlot(holeA.X0, holeA.Y0 + 0.3f, holeA.X1, holeA.Y1 - 0.3f, holeA.Bottom + 50f, false)));
		var aWait = Mesh(RimScene(false, true), feetInHole: true);
		Test("probe: the same hole whose bridge waits for a fighter to leave it: the same hole, waiting", SpotIn(aWait, out var sw) && !sw.Installed && HoleMeshProbe.Bridge(aWait, in sa) == HoleBridge.Waiting && HoleMeshProbe.Bridge(aWait, in sw) == HoleBridge.Waiting);

		// Astra's example: the lower rim is the same (648), the other rim is not: the old identity (max of the two) could not tell
		var b = Mesh(RimScene(true, true));
		bool oldBlind = b.HoleAt(MidX, RimY + 40f, 2f, out var hb) && MathF.Max(hb.Y0, hb.Y1) == sa.RimPx;
		Test("identity: rims 640/648 -> 648/648 (a half block put on the left rim): the lower rim is the same, which is all the old check compared; the new one tells it apart (Changed)",
			oldBlind && hb.Y0 == 648f && hb.Y1 == 648f && HoleMeshProbe.Bridge(b, in sa) == HoleBridge.Changed, $"rims now {hb.Y0}/{hb.Y1}");
		var c = Mesh(RimScene(false, false));
		Test("identity: rims 640/648 -> 640/640 (the right rim built up to a full block): Changed", c.HoleAt(MidX, RimY + 40f, 2f, out var hc) && hc.Y0 == 640f && hc.Y1 == 640f && HoleMeshProbe.Bridge(c, in sa) == HoleBridge.Changed);
		var d = Mesh(RimScene(true, false));
		Test("identity: rims 640/648 -> 648/640 (mirrored): Changed, though the lower rim is the same", d.HoleAt(MidX, RimY + 40f, 2f, out var hd) && hd.Y0 == 648f && hd.Y1 == 640f && MathF.Max(hd.Y0, hd.Y1) == sa.RimPx && HoleMeshProbe.Bridge(d, in sa) == HoleBridge.Changed);
		Test("identity: every other pair of edits is also told apart from the original: only the original is the same hole",
			new[] { (false, true, HoleBridge.Laid), (true, true, HoleBridge.Changed), (false, false, HoleBridge.Changed), (true, false, HoleBridge.Changed) }.All(x => HoleMeshProbe.Bridge(Mesh(RimScene(x.Item1, x.Item2)), in sa) == x.Item3));
		Test("identity: the hole dug wider (2 tiles), filled, or moved to another column: Gone (no 1-tile hole in the hole's column)",
			HoleMeshProbe.Bridge(Mesh(Scene(2, 2)), in sa) == HoleBridge.Gone && HoleMeshProbe.Bridge(Mesh(FilledHole()), in sa) == HoleBridge.Gone && HoleMeshProbe.Bridge(Mesh(HoleAtColumn(Col + 3)), in sa) == HoleBridge.Gone
			&& HoleMeshProbe.Bridge(null, in sa) == HoleBridge.Gone && HoleMeshProbe.Bridge(new CollisionMesh(), in sa) == HoleBridge.Gone);
		var tall = RimScene(false, true, depth: 6);
		Test("identity: the same rims with the hole deeper (the bottom row moved): still the same hole (the target depends on the rims, not on the depth)", HoleMeshProbe.Bridge(Mesh(tall), in sa) == HoleBridge.Laid);

		// the slot test (it moved here from the host, which now calls it)
		var cav = Mesh(Scene(1, 1, cavity: true));
		bool cavSlot = HoleMeshProbe.SlotAt(cav, TileCollision.PxToUnitsX(MidX, OriginX), TileCollision.PxToUnitsY((Rim + 13) * 16f - 1f, OriginY), 1f, out _);
		Test("probe: a fighter in the cavity under a thin band's opening is not in the slot; on the rim and beside the hole neither; in a 2-tile hole neither",
			!cavSlot && !HoleMeshProbe.SlotAt(a, TileCollision.PxToUnitsX(MidX, OriginX), TileCollision.PxToUnitsY(RimY - 1f, OriginY), 1f, out _)
			&& !HoleMeshProbe.SlotAt(a, TileCollision.PxToUnitsX(HoleR + 40f, OriginX), TileCollision.PxToUnitsY(RimY + 20f, OriginY), 1f, out _)
			&& !HoleMeshProbe.SlotAt(Mesh(Scene(2, 2)), TileCollision.PxToUnitsX(MidX, OriginX), TileCollision.PxToUnitsY(RimY + 20f, OriginY), 1f, out _)
			&& !HoleMeshProbe.SlotAt(null, 0f, 0f, 1f, out _) && !HoleMeshProbe.SlotAt(a, float.NaN, 0f, 1f, out _));
		Test("probe: over the slot sideways: inside the column and 2 px either side yes, 3 px outside and a tile away no; without a mesh no",
			HoleMeshProbe.OverSlot(a, in sa, TileCollision.PxToUnitsX(MidX, OriginX)) && HoleMeshProbe.OverSlot(a, in sa, TileCollision.PxToUnitsX(HoleL - 2f, OriginX)) && HoleMeshProbe.OverSlot(a, in sa, TileCollision.PxToUnitsX(HoleR + 2f, OriginX))
			&& !HoleMeshProbe.OverSlot(a, in sa, TileCollision.PxToUnitsX(HoleL - 3f, OriginX)) && !HoleMeshProbe.OverSlot(a, in sa, TileCollision.PxToUnitsX(HoleR + 16f, OriginX)) && !HoleMeshProbe.OverSlot(null, in sa, 0f));
		// a HoleSpot built the old way (the 9-argument constructor the earlier tests use) reads as rims = the lower rim, the fighter at the middle
		var old = new HoleSpot(7, 100, 40, 1600f, 1616f, 640f, 45.7f, false, 16);
		Test("spot: the 9-argument constructor means both rims at the lower rim and the fighter at the middle of the hole", old.Y0 == 640f && old.Y1 == 640f && old.FighterPx == 1608f && old.SurfacePx == 640f);
	}

	static TileCell[,] WithBlock(TileCell[,] g, int x, int y) { g[x, y] = TileCell.Solid; return g; }

	static TileCell[,] FilledHole()
	{
		var g = Scene(1, 2);
		for (int y = Rim; y < Rim + 2; y++) g[Col, y] = TileCell.Solid;
		return g;
	}

	static TileCell[,] HoleAtColumn(int col)
	{
		var g = Scene(1, 2);
		for (int y = Rim; y < Rim + 2; y++) { g[Col, y] = TileCell.Solid; g[col, y] = TileCell.Empty; }
		return g;
	}

	static void SharedRule()
	{
		Test("shared rule: the lift family is 15..37 (IsEffort) and the fall family 29..34 (IsFall) inside it; one source for both the controller and the engine's patch",
			HoleRescuePolicy.LiftFirst == 15 && HoleRescuePolicy.LiftLast == 37 && HoleRescuePolicy.FallFirst == 29 && HoleRescuePolicy.FallLast == 34
			&& Enumerable.Range(0, 500).Where(HoleRescuePolicy.IsFall).SequenceEqual(Enumerable.Range(29, 6)) && Enumerable.Range(HoleRescuePolicy.FallFirst, 6).All(HoleRescuePolicy.IsEffort)
			&& Enumerable.Range(0, 500).All(a => HoleRescueController.IsFall(a) == HoleRescuePolicy.IsFall(a)));
		Test("shared rule: nothing the host calls 'stands still by design' (dead, lifted, guard, down, grabs, ledge, captured...) is in the lift family",
			Enumerable.Range(HoleRescuePolicy.LiftFirst, HoleRescuePolicy.LiftLast - HoleRescuePolicy.LiftFirst + 1).All(a => !StuckWatchPolicy.StandsStillByDesign(a)));

		// for EVERY action of the decision in the family and EVERY action the fighter may be in: the controller's exemption says "go on" exactly when the shared rule does
		int disagree = 0, goOn = 0;
		string first = null;
		for (int start = HoleRescuePolicy.LiftFirst; start <= HoleRescuePolicy.LiftLast; start++)
			for (int a = 0; a < 500; a++)
			{
				var f = new HoleFighter(1, 1, 1, 1, true, false, true, a, 4, 0, 0, 0, 0f, false, false, false, false);
				bool controller = HoleRescueController.Exemption(in f, start) == null;
				bool rule = HoleRescuePolicy.LiftMayGoOn(start, a);
				if (rule) goOn++;
				if (controller != rule) { disagree++; first ??= $"start {start}, action {a}"; }
			}
		Test($"shared rule: the controller's Exemption and HoleRescuePolicy.LiftMayGoOn agree on all {23 * 500} (start, action) pairs; the lift may go on in {goOn} of them (the start and the six falls: 17 starts x 7 + 6 fall starts x 6)", disagree == 0 && goOn == 17 * 7 + 6 * 6, $"disagreements {disagree} ({first}), may go on in {goOn}");
		Test("shared rule: ... and the other exemptions are the same facts the engine's guard reads: hitlag, holds someone, is held (the rest, the input lock, the Wall of Flesh fight, a detached fighter, no mesh, are the host's alone)",
			new[] { (1f, false, false), (0f, true, false), (0f, false, true) }.All(x => HoleRescueController.Exemption(new HoleFighter(1, 1, 1, 1, true, false, true, 16, 4, 0, 0, 0, x.Item1, false, x.Item2, x.Item3, false), 16) != null)
			&& HoleRescueController.Exemption(new HoleFighter(1, 1, 1, 1, true, false, true, 16, 4, 0, 0, 0, 0f, false, false, false, false), 16) == null);

		// the engine's side, read from the patch: the same numbers and the same rule
		string patch = Source("Patch.patch");
		int Def(string name)
		{
			var m = System.Text.RegularExpressions.Regex.Match(patch, @"#define " + name + @" (\d+)");
			return m.Success ? int.Parse(m.Groups[1].Value) : -1;
		}
		Test("shared rule (patch): MTBW_LIFT_FIRST / LAST and MTBW_FALL_FIRST / LAST are the host's 15 / 37 / 29 / 34",
			Def("MTBW_LIFT_FIRST") == HoleRescuePolicy.LiftFirst && Def("MTBW_LIFT_LAST") == HoleRescuePolicy.LiftLast && Def("MTBW_FALL_FIRST") == HoleRescuePolicy.FallFirst && Def("MTBW_FALL_LAST") == HoleRescuePolicy.FallLast,
			$"{Def("MTBW_LIFT_FIRST")} {Def("MTBW_LIFT_LAST")} {Def("MTBW_FALL_FIRST")} {Def("MTBW_FALL_LAST")}");
		Test("shared rule (patch): the engine's state test is the controller's: the action of the decision or the fall family, no hitlag, nobody held either way",
			patch.Contains("return m == start || (m >= MTBW_FALL_FIRST && m <= MTBW_FALL_LAST);") && patch.Contains("fp->dmg.x195c_hitlag_frames > 0.0F") && patch.Contains("return mtbgr_holds_or_held(gobj);"));
		Test("shared rule (patch): the host's rule is enforced where the step begins: a lift is pending only for a fighter in a state it may go on in (so a declined command leaves the player's pad alone); the displacement itself lets Wait and the lift family through",
			patch.Contains("mtbw_lift_pre_ok(w->entity, GET_FIGHTER(w->entity), (int) w->command.reserved)") && patch.Contains("return m == 14 || (m >= MTBW_LIFT_FIRST && m <= MTBW_LIFT_LAST);")
			&& patch.Contains("!mtbw_lift_call_ok(gobj, fp)"));
		Test("shared rule (patch): the lift's action travels in the command (reserved), must be in the lift family, and a lift needs the tongue bit; flag 1 alone keeps reserved at 0",
			patch.Contains("c->reserved < (uint32_t) MTBW_LIFT_FIRST || c->reserved > (uint32_t) MTBW_LIFT_LAST") && patch.Contains("(c->flags & 2u) ? (!(c->flags & 1u) ||") && patch.Contains(": c->reserved != 0)"));
		int guardAt = patch.IndexOf("!mtbw_lift_call_ok(gobj, fp)", StringComparison.Ordinal), fallAt = patch.IndexOf("ftCo_Fall_Enter(gobj);", StringComparison.Ordinal), appliedAt = patch.IndexOf("w->applied = 1;", StringComparison.Ordinal);
		Test("shared rule (patch): the guard is decided at every call, before anything is moved (before Fall_Enter and before the applied flag is set); a call that declines after the first one put the replaced velocity back",
			guardAt > 0 && fallAt > guardAt && appliedAt > fallAt && patch.Contains("if (w->applied) fp->self_vel = w->previous_self_vel;") && patch.Contains("w->active = 0;"));
		Test("shared rule (patch): 'applied' starts at 0 on every queue and before every step",
			patch.Contains("w->applied = 0;") && patch.Split("w->applied = 0;").Length - 1 == 2);
		Test("shared rule (patch): the order of the procs the guard relies on is written where the guard is (Update 4 before Map 6; hits and grabs after), and the grab facts are mtb_read_grab's",
			patch.Contains("Hitlag 0, Anim 1, Cpu 2, Input 3, Update 4, Map 6") && patch.Contains("GrabColl 12, AttackColl 13, CollResolve 14") && patch.Contains("(fp->x221B_b5 && fp->victim_gobj != NULL) || holder_of(g, -1) != NULL"));
	}

	// ---------------------------------------------------------------- 4. the wiring

	static string Source(string name)
	{
		using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new Exception("no resource " + name);
		using var r = new StreamReader(s);
		return r.ReadToEnd();
	}

	static void Wiring()
	{
		string driver = Source("Driver.cs"), stuck = Source("Stuck.cs"), hole = Source("Hole.cs");
		int before = driver.IndexOf("MtbFighterState stateBefore = _session.State;", StringComparison.Ordinal);
		int hook = driver.IndexOf("HoleBeforeStep();", StringComparison.Ordinal);
		int step = driver.IndexOf("_session.Step(pad);", StringComparison.Ordinal);
		int observe = driver.IndexOf("ObserveStuck(in pad, in stateBefore, in s);", StringComparison.Ordinal);
		int created = driver.IndexOf("bool createdThisTick = _session.Spawns != spawnsSeen;", StringComparison.Ordinal);
		int resync = driver.IndexOf("if (!Resync(p))", StringComparison.Ordinal);   // EngineDriver.Held.cs picks the re-creation
		Test("wiring: the next command of a lift is asked AFTER every creation / fighter change / resync / reload of the tick and right BEFORE the engine step (the controller re-reads the fighter there)",
			before > 0 && created > 0 && resync > created && hook > resync && step > hook && observe > step);
		int locked = stuck.IndexOf("bool locked =", StringComparison.Ordinal), holding = stuck.IndexOf("bool holding =", StringComparison.Ordinal);
		int measure = stuck.IndexOf("StuckWatchPolicy.Measure(", StringComparison.Ordinal);
		int obs = stuck.IndexOf("ObserveHole(sample.Demands && sample.Alive, locked, holding);", StringComparison.Ordinal);
		Test("wiring: the stuck watch feeds the hole rescue the same facts after it measured the step, and only a step where the pad asks to move and the action advances counts (standing is not stuck)",
			locked > 0 && holding > locked && measure > holding && obs > measure);

		Test("wiring: the lift is mtb_queue_wof with flags 3 (the tongue's displacement + leave the floor first), Slot 0, the frame the controller gives, no death",
			hole.Contains("HoleLiftFlags = 3u;") && hole.Contains("Flags = HoleLiftFlags") && hole.Contains("Slot = 0") && hole.Contains("Frame = frame") && hole.Contains("NpcTargetWofNative.Queue(in command)") && !hole.Contains("DeathReason ="));
		Test("wiring: the command carries the action the lift was decided in (Reserved), the engine's guard reads it", hole.Contains("Reserved = (uint)startAction"));
		Test("wiring: the hook before the step does nothing unless a lift is under way, then lets the controller check the fighter and send the next part",
			hole.Contains("if (_hole.State != HoleRescueController.Phase.Lifting)") && hole.Contains("_hole.BeforeStep();") && hole.IndexOf("_hole.BeforeStep();", StringComparison.Ordinal) > hole.IndexOf("ReadHoleGrab();", StringComparison.Ordinal));
		Test("wiring: the observer after the step hands the controller the demand and reads the grab link again", hole.Contains("_hole.AfterStep(demand);") && hole.Contains("g.Grabbing != 0") && hole.Contains("g.Held != 0"));
		Test("wiring: the fighter the controller sees carries the session (a token for every new EngineSession), the spawn count, the generation and the frame",
			hole.Contains("_holeSessionToken++") && hole.Contains("ReferenceEquals(s, _holeSessionRef)") && hole.Contains("s.Spawns, st.Generation, st.Frame"));
		Test("wiring: ... and what exempts it: detached, no mesh, hitlag, the input lock, a grab either way, and the Wall of Flesh fight",
			hole.Contains("s.LocalDetached") && hole.Contains("s.Mesh?.Grid != null") && hole.Contains("st.HitlagFrames") && hole.Contains("_holeLocked, _holeHolding, _holeHeld, LocalParticipantSystem.WallOfFleshFight())"));
		Test("wiring: the end of a lift asks the streamer to rebuild at the hole", hole.Contains("public void Rebuild(in HoleSpot spot) => TileCollisionStreaming.MarkDirty(spot.TileX, spot.TileY);"));
		Test("wiring: the success check reads the INSTALLED mesh and the hole's whole identity through HoleMeshProbe (the same code the tests and the bench run), not what was asked",
			hole.Contains("HoleMeshProbe.Bridge(_session?.Mesh, in spot)"));
		Test("wiring: the slot test and the sideways test are HoleMeshProbe's, and the target is the rim's surface plus the spawn's clearance (what the in-place re-creation puts it at)",
			hole.Contains("HoleMeshProbe.SlotAt(_session?.Mesh, x, y, EngineSession.SpawnClearanceUnits, out spot)") && hole.Contains("HoleMeshProbe.OverSlot(_session?.Mesh, in spot, x)"));
		string[] recreation = { "SpawnAt(", "Respawn", "StartMatch", "Begin(", "Recreate", "CreateFighter", "mtb_slot", "EnterMatch", "_respawnRequested" };
		Test("wiring: nothing in the rescue creates the fighter again (percent, stocks, HP, action history and Kirby's copy are kept)", recreation.All(x => !hole.Contains(x)), string.Join(", ", recreation.Where(hole.Contains)));
		Test("wiring: the scope is declared where the code is: slot 0, the main fighter, and Nana / CPUs / other local slots are never lifted", hole.Contains("Scope (declared") && hole.Contains("slot 0") && hole.Contains("Nana"));
		Test("wiring: the lines are the controller's and never go to the chat", hole.Contains("chat: false") && !hole.Contains("chat: true") && !hole.Contains("Main.NewText"));
	}
}
