// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Terrasmash;

// g72: the watchdog decision and the native-call gate, Terraria-free. Suite watchdog-new (run_private.py).
// The mutation controls put the old 4 ms stop, a stop with no sustained window, a stop that ignores a stuck
// step, a re-entry that never runs, or a gate that does not count, back into StepWatch.cs / MeleeCore.cs.
// Those must FAIL here (exit 1). Nothing here runs the game or loads melee_core.dll.
static class WatchdogTests
{
	static int checks, failed;

	static void Check(bool ok, string name, string detail = null)
	{
		checks++;
		if (!ok)
		{
			failed++;
			Console.WriteLine("FAIL " + name + (detail == null ? "" : " (" + detail + ")"));
		}
	}

	static int Main()
	{
		Budget();
		Reenter();
		Paths();
		SecondGiveUp();
		BossRushGiveUp();
		GiveUpAfterReentry();
		SuddenDeathBeforeCreate();
		LiveStepClearsSpent();
		Gate();
		Console.WriteLine($"WATCHDOG TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	static void Budget()
	{
		Check(StepWatch.LateMs == 8.0, "a step is late only above 8 ms");
		Check(StepWatch.StuckFrames == 4, "stuck means more than 4 frames");
		Check(Math.Abs(StepWatch.StuckMs - StepWatch.FrameMs * 4) < 1e-9, "StuckMs is 4 frames");
		Check(StepWatch.WindowFrames == 180 && StepWatch.SustainedOverFrame == 90, "sustained window is 90 of 180");

		var spike = new StepWatch();
		bool stop = false, late = false;
		for (int i = 0; i < 3; i++)
		{
			stop |= spike.Observe(4.15, 11 + i, 10, out bool oneLate);
			late |= oneLate;
		}
		Check(!stop && !late, "three 4.15 ms steps do not stop and are not late");

		var row = new StepWatch();
		int lates = 0;
		stop = false;
		for (int i = 0; i < 3; i++)
		{
			stop |= row.Observe(8.5, 11 + i, 10, out bool oneLate);
			if (oneLate)
				lates++;
		}
		Check(!stop && lates == 3 && row.LateInARow == 3, "three 8.5 ms steps are late and the engine keeps running");

		Check(!new StepWatch().Observe(4.0, 11, 10, out bool fourLate) && !fourLate, "4.0 ms is not late");
		Check(!new StepWatch().Observe(20, 11, 10, out bool twentyLate) && twentyLate, "20 ms is over one frame and does not stop");
		Check(!new StepWatch().Observe(33, 11, 10, out _), "33 ms is under four frames and does not stop");
		Check(new StepWatch().Observe(StepWatch.StuckMs + 0.01, 11, 10, out bool stuckLate) && stuckLate, "one stuck step stops");

		var ninety = new StepWatch();
		stop = false;
		for (int i = 0; i < 90; i++)
			stop |= ninety.Observe(17, 11 + i, 10, out _);
		Check(!stop && ninety.Samples == 90 && ninety.OverFrameInWindow == 90, "90 steps over a frame do not stop");

		var full = new StepWatch();
		stop = false;
		for (int i = 0; i < 180; i++)
			stop |= full.Observe(17, 11 + i, 10, out _);
		Check(stop && full.Samples == 180 && full.OverFrameInWindow == 180, "180 steps over a frame stop");

		var mix = new StepWatch();
		stop = false;
		for (int i = 0; i < 180; i++)
			stop |= mix.Observe(i % 2 == 0 ? 17 : 1, 11 + i, 10, out _);
		Check(stop && mix.Samples == 180 && mix.OverFrameInWindow == 90, "90 of 180 steps over a frame stop");

		var under = new StepWatch();
		stop = false;
		for (int i = 0; i < 180; i++)
			stop |= under.Observe(i < 89 ? 17 : 1, 11 + i, 10, out _);
		Check(!stop && under.Samples == 180 && under.OverFrameInWindow == 89, "89 of 180 steps over a frame do not stop");

		var warm = new StepWatch();
		stop = false;
		for (int i = 1; i <= 10; i++)
			stop |= warm.Observe(1000, i, 10, out _);
		Check(!stop && warm.Samples == 0, "warmup steps never stop");

		var run = new StepWatch();
		run.Observe(9, 11, 10, out _);
		run.Observe(9, 12, 10, out _);
		run.Observe(1, 13, 10, out _);
		Check(run.LateInARow == 0, "a good step resets the late run");
	}

	static void Reenter()
	{
		Check(EngineReenter.Should(true, true), "a fresh match after a give-up re-enters");
		Check(!EngineReenter.Should(true, false), "a give-up with no re-creation signal does not re-enter");
		Check(!EngineReenter.Should(false, true), "a healthy engine does not re-enter");
	}

	static void Paths()
	{
		var paths = new (EngineReenter.RecreatePath Path, string Name)[]
		{
			(EngineReenter.RecreatePath.FreshMatch, "fresh match (Start, Sudden Death)"),
			(EngineReenter.RecreatePath.PlaceAnchor, "place anchor"),
			(EngineReenter.RecreatePath.RemoveAnchor, "remove anchor"),
			(EngineReenter.RecreatePath.ToggleAnchor, "toggle anchor"),
			(EngineReenter.RecreatePath.BossRushKnockOut, "boss rush KO"),
			(EngineReenter.RecreatePath.BossRushRegain, "boss rush regain"),
			(EngineReenter.RecreatePath.BossRushNewRound, "boss rush new round"),
			(EngineReenter.RecreatePath.BossRushReferee, "boss rush referee"),
		};
		foreach (var (path, name) in paths)
		{
			Check(EngineReenter.Opens(true, path), name + " re-enters a dead engine");
			Check(!EngineReenter.Opens(false, path), name + " does not re-enter a live engine");
		}
		Check(!EngineReenter.Opens(true, EngineReenter.RecreatePath.None), "no re-creation does not re-enter");
	}

	static void SecondGiveUp()
	{
		bool gaveUp = true, pending = true, reentering = false;
		Check(EngineReenter.Should(gaveUp, pending), "a request after a give-up re-enters");
		pending = false;
		EngineReenter.BeginReentry(ref gaveUp, ref reentering);
		Check(!gaveUp && reentering && !EngineReenter.Should(gaveUp, pending), "the re-entry consumes the signal once");
		bool spent = false;
		EngineReenter.NoteSpawn(ref reentering, ref spent);
		Check(!reentering && spent, "a successful spawn clears the re-entry and spends the try");
		EngineReenter.NoteGiveUp(ref gaveUp, ref reentering);
		Check(gaveUp && !reentering && !EngineReenter.Should(gaveUp, pending), "a second give-up does not re-enter alone");
		pending = true;
		Check(EngineReenter.Should(gaveUp, pending), "the next request re-enters after a second give-up");
		pending = false;
		EngineReenter.BeginReentry(ref gaveUp, ref reentering);
		EngineReenter.NoteGiveUp(ref gaveUp, ref reentering);
		Check(gaveUp && !reentering && !EngineReenter.Should(gaveUp, pending), "a failed re-entry waits for another request");
		Check(EngineReenter.AttemptFailed(true, false), "a re-entry that dies before the fighter exists is the failed try");
		Check(!EngineReenter.AttemptFailed(false, false), "a plain give-up is not a failed re-entry");
	}

	static void BossRushGiveUp()
	{
		Check(TerrasmashModes.HasMatchEnd(TerrasmashMode.BossRush), "Boss Rush has an end screen");
		Check(TerrasmashModes.HasMatchEnd(TerrasmashMode.Stock) && TerrasmashModes.HasMatchEnd(TerrasmashMode.Time)
			&& TerrasmashModes.HasMatchEnd(TerrasmashMode.Stamina), "stock, time and stamina have an end screen");
		Check(!TerrasmashModes.HasMatchEnd(TerrasmashMode.Terrasmash), "TERRASMASH! has no end screen");
		bool bossRush = TerrasmashModes.HasMatchEnd(TerrasmashMode.BossRush);
		Check(EngineReenter.EndScreenCancelsReentry(bossRush), "a Boss Rush give-up cancels the pending re-entry");
		Check(!EngineReenter.EndScreenCancelsReentry(TerrasmashModes.HasMatchEnd(TerrasmashMode.Terrasmash)),
			"TERRASMASH! does not cancel a re-entry");

		bool gaveUp = true, pending = true, fresh = true;
		Check(EngineReenter.CancelPending(bossRush, ref pending, ref fresh) && !pending && !fresh,
			"the safe end drops the request that was already armed");
		Check(!EngineReenter.Should(gaveUp, fresh), "the cancelled give-up does not re-enter");
		Check(!EngineReenter.RefereeMayRequest(gaveUp, noticeEmpty: true, attemptSpent: false, endScreenCancelled: true),
			"the referee does not ask while the end screen owns the give-up");

		pending = true;
		fresh = true;
		Check(EngineReenter.Should(gaveUp, fresh) && EngineReenter.Opens(gaveUp, EngineReenter.RecreatePath.FreshMatch),
			"the next explicit request (Start, anchor, rematch) re-enters once");
		bool kept = true, keptFresh = true;
		Check(!EngineReenter.CancelPending(false, ref kept, ref keptFresh) && kept && keptFresh,
			"a mode without an end screen keeps the pending re-entry");
	}

	static void GiveUpAfterReentry()
	{
		bool gaveUp = true, pending = true, reentering = false, spent = false;
		Check(EngineReenter.Should(gaveUp, pending), "an explicit request re-enters once");
		pending = false;
		EngineReenter.BeginReentry(ref gaveUp, ref reentering);
		EngineReenter.NoteSpawn(ref reentering, ref spent);
		Check(spent && !reentering, "the new fighter spends the one automatic try");
		bool wasReentering = reentering;
		Check(EngineReenter.AttemptFailed(wasReentering, spent), "a give-up right after that spawn is the failed try");
		EngineReenter.NoteGiveUp(ref gaveUp, ref reentering);
		string notice = EngineReenter.FailedReentryNotice("the engine stopped");
		Check(notice.Contains("Leave the world and come back, or wait for the next explicit request."),
			"the notice says to leave or wait for the next explicit request", notice);
		Check(!EngineReenter.RefereeMayRequest(gaveUp, noticeEmpty: true, spent, endScreenCancelled: false),
			"a spent try does not re-enter again");
		Check(!EngineReenter.RefereeMayRequest(gaveUp, noticeEmpty: false, attemptSpent: false, endScreenCancelled: false),
			"the notice blocks another automatic request");
		Check(!EngineReenter.Should(gaveUp, pending), "no fresh request is left");
		pending = true;
		spent = false;
		Check(EngineReenter.Should(gaveUp, pending), "the next explicit request re-enters once after the loop guard");
		Check(EngineReenter.RefereeMayRequest(gaveUp, noticeEmpty: true, spent, endScreenCancelled: false),
			"that request may arm one automatic try");
	}

	static void SuddenDeathBeforeCreate()
	{
		bool creationPending = true, noticeEmpty = true, fresh = true, cancelled = false;
		Check(EngineReenter.SuddenDeathReentryInFlight(creationPending, noticeEmpty, fresh, cancelled),
			"Sudden Death waits while the re-creation is still armed");
		bool recreate = true;
		Check(!EngineReenter.AttemptFailed(false, false), "a failure before the fighter hook is not a spent re-entry");
		Check(EngineReenter.CancelPending(true, ref recreate, ref fresh) && !fresh && !recreate,
			"stock, time and stamina cancel that fresh match");
		cancelled = true;
		Check(!EngineReenter.SuddenDeathReentryInFlight(creationPending, noticeEmpty, fresh, cancelled),
			"the cancelled failure is not in flight, so the safe end screen opens");
		creationPending = false;
		Check(!EngineReenter.SuddenDeathReentryInFlight(creationPending, noticeEmpty, fresh, cancelled),
			"the safe end clears the pending creation");
		Check(!EngineReenter.Should(true, fresh), "the cancelled re-creation is not retried");
		Check(!EngineReenter.SuddenDeathReentryInFlight(false, true, false, false),
			"a failure after BeforeCreateFighters is not in flight either");
	}

	static void LiveStepClearsSpent()
	{
		const int warmup = 10;
		bool gaveUp = true, pending = true, reentering = false, spent = false;
		pending = false;
		EngineReenter.BeginReentry(ref gaveUp, ref reentering);
		EngineReenter.NoteSpawn(ref reentering, ref spent);
		for (int step = 1; step <= warmup; step++)
			EngineReenter.NoteLiveStep(ref spent, step, warmup);
		Check(spent && EngineReenter.AttemptFailed(false, spent),
			"a give-up on step 11, the first judged step, still sees the spent try");

		gaveUp = true;
		pending = true;
		reentering = false;
		spent = false;
		pending = false;
		EngineReenter.BeginReentry(ref gaveUp, ref reentering);
		EngineReenter.NoteSpawn(ref reentering, ref spent);
		EngineReenter.NoteLiveStep(ref spent, warmup + 1, warmup);
		Check(!spent, "a judged step with the engine alive clears the spent try");
		gaveUp = true;
		Check(!EngineReenter.AttemptFailed(false, spent), "a later give-up is not the failed re-entry notice");
		pending = true;
		Check(EngineReenter.Should(gaveUp, pending), "a new explicit request re-enters once");
		pending = false;
		EngineReenter.BeginReentry(ref gaveUp, ref reentering);
		EngineReenter.NoteSpawn(ref reentering, ref spent);
		Check(spent && EngineReenter.AttemptFailed(false, spent), "that new request still has one try");
	}

	static void Gate()
	{
		MeleeCore.LiveEntriesRefused = 0;
		MeleeCore.CloseCalls();
		int n = 0;
		n += Refuse("StepPads", MeleeCore.StepPads(null, 0));
		var pad = default(MtbPad);
		n += Refuse("Step", MeleeCore.Step(ref pad));
		n += Refuse("ReadState", MeleeCore.ReadState(out _));
		n += Refuse("ReadStateSlot", MeleeCore.ReadStateSlot(0, out _));
		n += Refuse("ReadPose", MeleeCore.ReadPose(0, 0, null, 0));
		n += Refuse("SetSlot", MeleeCore.SetSlot(0, -1, 0f, 0f, 0f));
		n += Refuse("ReadItems", MeleeCore.ReadItems(null, 0));
		n += Refuse("CreateFighters", MeleeCore.CreateFighters());
		n += Refuse("LoadCollision", MeleeCore.LoadCollision(null, 0, null, 0));
		n += Refuse("SetStartLock", MeleeCore.SetStartLock(0));
		n += Refuse("ReadItemPose", MeleeCore.ReadItemPose(0, 0, null, 0));
		n += Refuse("CpuNative.Set", CpuNative.Set(1, 9));
		n += Refuse("SetVerbose", MeleeCore.SetVerbose(0));
		Check(n == 13 && MeleeCore.LiveEntriesRefused == 13, "thirteen closed calls were refused", MeleeCore.LiveEntriesRefused.ToString());

		int beforeReset = MeleeCore.LiveEntriesRefused;
		int reset = MeleeCore.Reset();
		Check(reset == MeleeCore.E_STATE && MeleeCore.LiveEntriesRefused == beforeReset, "Reset while closed is not a refused live call");

		MeleeCore.OpenCalls();
		int beforeOpen = MeleeCore.LiveEntriesRefused;
		int open = MeleeCore.StepPads(null, 0);
		Check(open == MeleeCore.E_STATE && MeleeCore.LiveEntriesRefused == beforeOpen, "an open call with no DLL is E_STATE and is not refused");
	}

	static int Refuse(string name, int rc)
	{
		Check(rc == MeleeCore.E_STATE, name + " returns E_STATE while closed", rc.ToString());
		return 1;
	}
}
