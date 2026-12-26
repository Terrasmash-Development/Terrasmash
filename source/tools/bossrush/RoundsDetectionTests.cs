// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.UI.Results;

// Task br-rounds-results, round 2 (2026-10-15 23:00 user request + review): "a boss that dies or disappears sometimes does NOT end the round" and
// the "next round" key. Synthetic tests of the real EncounterDirector driven by the same host model as RoundsResultsTests.cs (RoundSim), of the
// key's pure rules (NextRoundKey) and of the results rows for skipped / vanished rounds. Evidence level: synthetic test.
static partial class Program
{
	static BossStage StageOf(string id, string name, int[] cores, int[] parts = null, int[] minions = null, bool allMustDie = false)
		=> new BossStage { Id = id, Name = name, Summon = cores, Cores = cores, Parts = parts ?? Array.Empty<int>(), Minions = minions ?? Array.Empty<int>(), Icons = cores, LifeMax = 1000, AllCoreTypesMustDie = allMustDie };

	/// <summary>A run of these stages with the first one's core spawned by the test itself (AutoSpawn off); returns the sim waiting for the summon.</summary>
	static RoundSim ManualSim(params BossStage[] stages)
	{
		var sim = new RoundSim { AutoSpawn = false };
		sim.Begin(stages);
		return sim;
	}

	/// <summary>Round 3 (the Grok review of round 2): when a new round is coming, who a Stamina creation leaves out, the roles of changed cores, and the kill hooks' order.</summary>
	static void ReviewRound2Tests()
	{
		Console.WriteLine("== 28. round 3 (review of round 2): a new round is coming, who a Stamina creation leaves out, changed cores, the kill hooks' order ==");
		{
			var sim = new RoundSim();
			var seen = new List<(DirectorPhase Phase, int Stage, bool Coming, int Retries)>();
			sim.EveryTick = s => seen.Add((s.D.Phase, s.D.StageIndex, s.D.NewRoundComing, s.D.Retries));
			sim.Begin(RoundStages(3));
			Check("before the first Step the run's first stage (Prepare under the start countdown) has no round coming", !sim.D.NewRoundComing);
			for (int i = 0; i < 3; i++)
			{
				sim.Run(5000, s => s.BossOut && s.SummonTicks.Count == i + 1);
				sim.Run(10);
				sim.KillBoss();
				sim.Run(5000, s => s.D.Phase == DirectorPhase.Ended || (s.D.StageIndex == i + 1 && s.D.Phase == DirectorPhase.Prepare));
			}
			sim.Run(5000, s => s.D.Phase == DirectorPhase.Ended);
			bool resolved = seen.Where(e => e.Phase == DirectorPhase.Resolved || e.Phase == DirectorPhase.Cleanup || e.Phase == DirectorPhase.Next).All(e => e.Coming == (e.Stage < 2));
			bool prepare = seen.Where(e => e.Phase == DirectorPhase.Prepare).All(e => e.Coming == (e.Stage > 0));
			bool quiet = seen.Where(e => e.Phase == DirectorPhase.Countdown || e.Phase == DirectorPhase.Summoning || e.Phase == DirectorPhase.Active).All(e => !e.Coming);
			Check("a new round is coming after a boss is beaten (Resolved, Cleanup, Next) unless it was the last, and during the pause of every stage after the first", resolved && prepare && seen.Any(e => e.Phase == DirectorPhase.Resolved && e.Coming) && seen.Any(e => e.Phase == DirectorPhase.Prepare && e.Coming));
			Check("... and never during READY, the summon or the fight", quiet);
		}
		{
			var sim = new RoundSim();
			var seen = new List<(DirectorPhase Phase, int Stage, bool Coming, int Retries)>();
			sim.EveryTick = s => seen.Add((s.D.Phase, s.D.StageIndex, s.D.NewRoundComing, s.D.Retries));
			sim.Begin(RoundStages(2));
			sim.Run(5000, s => s.BossOut);
			sim.Life(sim.Boss, 900, 1000);
			sim.Run(3);
			sim.Vanish(sim.Boss);   // a flight: the same stage restarts, which is NOT a new round
			sim.Run(5000, s => s.SummonTicks.Count == 2);
			Check("a boss that fled and comes back (Next, Prepare of the retry) has NO round coming: nothing resets, so a respawn timer must run", sim.D.Retries == 1 && seen.Where(e => e.Retries == 1 && (e.Phase == DirectorPhase.Next || e.Phase == DirectorPhase.Prepare)).All(e => !e.Coming) && seen.Any(e => e.Retries == 1 && e.Phase == DirectorPhase.Prepare));
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(2));
			sim.Run(5000, s => s.BossOut);
			sim.D.RequestSkip("skip first");
			sim.Run(1);
			bool afterSkip = sim.D.Phase == DirectorPhase.Next && sim.D.NewRoundComing;
			sim.Run(5000, s => s.BossOut && s.SummonTicks.Count == 2);
			sim.D.RequestSkip("skip last");
			sim.Run(1);
			Check("a skipped round that is not the last has a round coming (its respawn timer is cancelled by the skip); the last one has none (the run ends)", afterSkip && sim.D.Phase == DirectorPhase.Next && !sim.D.NewRoundComing);
		}
		{
			bool out1 = CpuDummyRules.LeavesOutOfStaminaCreation(false, false, true, true, false, false);
			bool out2 = CpuDummyRules.LeavesOutOfStaminaCreation(false, false, true, true, false, true);
			Check("Stamina: a slot seen out with NO lives is left out of the creation whether or not it is a new round's creation (review finding 1)", out1 && out2);
			Check("... a Boss Rush human with lives left is created (the run brings it back); a fresh match, the world mode, Stock rules or a slot not seen out are not affected",
				!CpuDummyRules.LeavesOutOfStaminaCreation(false, false, true, true, true, true) && !CpuDummyRules.LeavesOutOfStaminaCreation(false, true, true, true, false, false)
				&& !CpuDummyRules.LeavesOutOfStaminaCreation(true, false, true, true, false, false) && !CpuDummyRules.LeavesOutOfStaminaCreation(false, false, true, false, false, true)
				&& !CpuDummyRules.LeavesOutOfStaminaCreation(false, false, false, true, false, true));
		}
		{
			var sim = ManualSim(StageOf("strider", "Borean Strider", new[] { 1043 }), RoundStage("b2", "Boss 2", 200));
			NpcKey core = default, add = default;
			sim.OnSummon = s => { if (s.D.StageIndex == 0) { core = s.Spawn(1043, SpawnProvenance.OurSummon); add = s.Spawn(1041, SpawnProvenance.ChildOfTracked); } else s.Spawn(s.D.CurrentStage.Cores[0], SpawnProvenance.OurSummon); };
			sim.Run(5000, s => s.BossOut);
			sim.Transform(core, 1044);
			var stranger = new NpcKey(9999, 9999);
			Check("a core that changed shape is a core for everything that asks the director (the leash, the life memory); a minion stays one; a stranger gets its type's role",
				sim.D.RoleOf(core, 1044) == NpcRole.Core && sim.D.RoleOf(add, 1041) == NpcRole.Minion && sim.D.RoleOf(stranger, 1043) == NpcRole.Core && sim.D.RoleOf(stranger, 5555) == NpcRole.Minion);
		}
		{
			// the kill hooks: tModLoader's NPCLoader.PreKill runs EVERY GlobalNPC.PreKill (flag &= hook(), decompiled from tModLoader.dll) and calls OnKill
			// only when the AND stays true; the loot task's hook reports and returns false. Both orders: one kill, counted once.
			foreach (bool lootFirst in new[] { true, false })
			{
				var sim = ManualSim(StageOf("one", "One", new[] { 50 }), RoundStage("b2", "Boss 2", 200));
				NpcKey k = default;
				sim.OnSummon = s => { if (s.D.StageIndex == 0) k = s.Spawn(50, SpawnProvenance.OurSummon); else s.Spawn(s.D.CurrentStage.Cores[0], SpawnProvenance.OurSummon); };
				sim.Run(5000, s => s.BossOut);
				bool ours() { sim.Kill(k); return true; }                  // BossRushNpc.PreKill: reports a real death, returns true
				bool loot() { sim.D.NoteKill(k); return false; }            // the loot task's PreKill: reports too, returns false
				var hooks = lootFirst ? new Func<bool>[] { loot, ours } : new Func<bool>[] { ours, loot };
				bool flag = true;
				foreach (Func<bool> h in hooks)
					flag &= h();                                          // NPCLoader.PreKill: no short circuit
				Check($"hooks run loot-then-ours = {lootFirst}: the loader's AND ends false (OnKill never runs) and the death is still counted once", !flag && sim.D.Records.Count == 1 && RunToWin(sim) && sim.StageWonCommands == 1);
			}
		}
	}

	static bool RunToWin(RoundSim sim)
	{
		sim.Run(10);
		return sim.D.StagesWon == 1;
	}

	static void DetectionAndSkipTests()
	{
		const int Ready = 85;

		Console.WriteLine("== 25. a boss that dies or disappears ends the round (EncounterDirector: the detection cases) ==");
		{
			// the user's log 23:09:41: Borean Strider (core 1043) turns into the Popped one (1044, not in the stage), is killed, and the round never ended
			var sim = ManualSim(StageOf("strider", "Borean Strider", new[] { 1043 }), RoundStage("b2", "Boss 2", 200));
			NpcKey core = default, add = default;
			sim.OnSummon = s => { if (s.D.StageIndex == 0) { core = s.Spawn(1043, SpawnProvenance.OurSummon); add = s.Spawn(1041, SpawnProvenance.ChildOfTracked); } else s.Spawn(s.D.CurrentStage.Cores[0], SpawnProvenance.OurSummon); };
			sim.Run(5000, s => s.BossOut);
			sim.Transform(core, 1044);
			sim.Run(40);
			sim.Kill(core);
			sim.Run(60);
			Check("a core that changes shape (Borean Strider 1043 -> Popped 1044, not in the stage's family) and is killed WINS the round (the user's log: it never did)", sim.D.StagesWon == 1 && sim.D.Records[0].Won, $"won {sim.D.StagesWon}");
			sim.Run(400);
			Check("a minion still alive when the core dies does not hold the round: it is despawned after the settle time and the next stage begins", sim.DespawnCommands >= 1 && sim.D.StageIndex == 1 && !sim.D.AliveKeys().Contains(add), $"despawns {sim.DespawnCommands}, stage {sim.D.StageIndex}");
			Check("the win gave the stage's lives back once (one StageWon command), not for the next round", sim.StageWonCommands == 1);
		}
		{
			// two cores that must both die (the Twins, the Exo Mechs): one of them changes shape before it dies; it still counts for ITS core type
			var sim = ManualSim(StageOf("twins", "Twins", new[] { 10, 11 }, allMustDie: true));
			NpcKey a = default, b = default;
			sim.OnSummon = s => { a = s.Spawn(10, SpawnProvenance.OurSummon); b = s.Spawn(11, SpawnProvenance.OurSummon); };
			sim.Run(5000, s => s.BossOut);
			sim.Kill(a);
			sim.Run(5);
			Check("both cores must die: one dead is not a win yet", sim.D.StagesWon == 0 && sim.D.Phase == DirectorPhase.Active);
			sim.Transform(b, 12);   // its second form is no core of the stage
			sim.Kill(b);
			sim.Run(5);
			Check("the second core died in its second form: it counts for the core type it stood for (11): the round is won", sim.D.StagesWon == 1, $"won {sim.D.StagesWon}");
		}
		{
			var sim = ManualSim(StageOf("worm", "Worm", new[] { 13 }, parts: new[] { 14 }), RoundStage("b2", "Boss 2", 200));
			NpcKey head = default, seg = default;
			sim.OnSummon = s => { head = s.Spawn(13, SpawnProvenance.OurSummon); seg = s.Spawn(14, SpawnProvenance.ChildOfTracked); };
			sim.Run(5000, s => s.BossOut);
			sim.Transform(seg, 13);   // a body segment becomes a head when the segment before it dies: it is a core now
			sim.Kill(head);
			sim.Run(5);
			Check("a worm segment that became a head must die too: the round is not won while it lives", sim.D.StagesWon == 0 && sim.D.Phase == DirectorPhase.Active);
			sim.Kill(seg);
			sim.Run(5);
			Check("... and is won when it dies", sim.D.StagesWon == 1);
		}
		{
			// a kill reported twice (PreKill then OnKill) is one kill
			var sim = ManualSim(StageOf("one", "One", new[] { 50 }), RoundStage("b2", "Boss 2", 200));
			NpcKey k = default;
			sim.OnSummon = s => k = s.Spawn(50, SpawnProvenance.OurSummon);
			sim.Run(5000, s => s.BossOut);
			sim.Kill(k);
			sim.D.NoteKill(k);
			sim.Run(10);
			Check("a death reported twice (the PreKill hook and OnKill) is one win", sim.D.StagesWon == 1 && sim.StageWonCommands == 1);
		}
		{
			// vanished with almost no life: dead (a death scene, a PreKill that cancels the kill hooks); with life left: it fled
			foreach (int pct in new[] { 0, 9, 10, 11 })
			{
				var sim = ManualSim(StageOf("scene", "Scene", new[] { 60 }), RoundStage("b2", "Boss 2", 200));
				NpcKey k = default;
				sim.OnSummon = s => k = s.Spawn(60, SpawnProvenance.OurSummon);
				sim.Run(5000, s => s.BossOut);
				sim.Life(k, 1000, 1000);
				sim.Run(3);
				sim.Life(k, pct * 10, 1000);
				sim.Run(2);
				sim.Vanish(k);
				sim.Run(5);
				bool dead = pct <= EncounterDirector.GoneCountsAsKilledPercent;
				Check($"a core that vanishes with no kill reported at {pct} % of its life: {(dead ? "counted as dead, the round is won" : "a flight, the stage restarts (retry 1)")}",
					dead ? sim.D.StagesWon == 1 && sim.D.Retries == 0 : sim.D.StagesWon == 0 && sim.D.Retries == 1, $"won {sim.D.StagesWon}, retries {sim.D.Retries}");
			}
		}
		{
			// the boss that cannot be held: it vanishes with life left MaxRetries + 1 times: the ROUND ends as vanished, the run goes on
			var sim = ManualSim(StageOf("ghost", "Ghost", new[] { 70 }), RoundStage("b2", "Boss 2", 200), RoundStage("b3", "Boss 3", 201));
			NpcKey k = default;
			sim.OnSummon = s => { if (s.D.StageIndex == 0) k = s.Spawn(70, SpawnProvenance.OurSummon); else s.Spawn(s.D.CurrentStage.Cores[0], SpawnProvenance.OurSummon); };
			for (int i = 1; i <= EncounterDirector.MaxRetries + 1; i++)
			{
				sim.Run(5000, s => s.BossOut && s.SummonTicks.Count == i);
				sim.Life(k, 900, 1000);
				sim.Run(3);
				sim.Vanish(k);
				sim.Run(2);
			}
			Check("a boss that vanishes with life left 3 times (the flee rules cannot hold it) ends its ROUND as vanished: not a win, no lives back, the run is NOT failed",
				sim.D.Records[0].Result == StageEnd.Vanished && sim.D.StagesVanished == 1 && sim.D.StagesWon == 0 && sim.StageWonCommands == 0 && sim.D.Outcome != RunOutcome.Failed && sim.D.Running,
				$"result {sim.D.Records[0].Result}, outcome {sim.D.Outcome}");
			Check("... the director tells the host (StageSkipped 'vanished') and goes to the next stage, which is summoned with its own Ready / GO!", sim.StageSkippedCommands == 1 && sim.SkippedTexts[0] == "vanished");
			sim.Run(5000, s => s.SummonTicks.Count == EncounterDirector.MaxRetries + 2);
			Check("the next boss is summoned after the new round's Ready, never during it", sim.D.StageIndex == 1 && !sim.SummonedDuringReady && sim.BeginRoundTicks.Count == 1);
			sim.Run(10);
			sim.KillBoss();
			sim.Run(5000, s => s.D.StageIndex == 2 && s.BossOut);
			sim.KillBoss();
			sim.Run(5000, s => s.D.Phase == DirectorPhase.Ended);
			Check("the run ends Won with 2 beaten and 1 vanished, saying so (the last round is over)", sim.D.Outcome == RunOutcome.Won && sim.D.StagesWon == 2 && sim.D.StagesVanished == 1 && sim.D.EndReason.Contains("vanished"), sim.D.EndReason);
		}
		{
			// a worm: 11 segments are the cores; the last one leaves with a sliver of life and no kill reported
			var sim = ManualSim(StageOf("eow", "Worm", new[] { 13, 14, 15 }), RoundStage("b2", "Boss 2", 200));
			var segs = new List<NpcKey>();
			sim.OnSummon = s => { segs.Add(s.Spawn(13, SpawnProvenance.OurSummon)); for (int i = 0; i < 9; i++) segs.Add(s.Spawn(14, SpawnProvenance.ChildOfTracked)); segs.Add(s.Spawn(15, SpawnProvenance.ChildOfTracked)); };
			sim.Run(5000, s => s.BossOut);
			foreach (NpcKey k in segs) sim.Life(k, 150, 150);
			sim.Run(2);
			for (int i = 0; i < segs.Count - 1; i++) sim.Kill(segs[i]);
			sim.Life(segs[^1], 4, 150);
			sim.Run(2);
			sim.Vanish(segs[^1]);
			sim.Run(10);
			Check("a worm of 11 core segments, ten killed and the last one gone at 2 % of its life with no kill reported: the round is won (not 'fled')", sim.D.StagesWon == 1 && sim.D.Retries == 0, $"won {sim.D.StagesWon}, retries {sim.D.Retries}");
			var sim2 = ManualSim(StageOf("eow", "Worm", new[] { 13, 14, 15 }), RoundStage("b2", "Boss 2", 200));
			var segs2 = new List<NpcKey>();
			sim2.OnSummon = s => { segs2.Add(s.Spawn(13, SpawnProvenance.OurSummon)); for (int i = 0; i < 9; i++) segs2.Add(s.Spawn(14, SpawnProvenance.ChildOfTracked)); segs2.Add(s.Spawn(15, SpawnProvenance.ChildOfTracked)); };
			sim2.Run(5000, s => s.BossOut);
			foreach (NpcKey k in segs2) sim2.Life(k, 140, 150);
			sim2.Run(2);
			foreach (NpcKey k in segs2) sim2.Vanish(k);   // the whole worm leaves at once with its life (the user's log 22:08:31, 67 cores)
			sim2.Run(5);
			Check("(control) the whole worm leaving at once with its life is a flight: the stage restarts, not a win (the flee rules stay)", sim2.D.StagesWon == 0 && sim2.D.Retries == 1);
		}

		Console.WriteLine("== 26. the 'next round' key: skip the current round (EncounterDirector.RequestSkip + NextRoundKey) ==");
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(3));
			sim.Run(5000, s => s.BossOut);
			var minion = sim.Spawn(900, SpawnProvenance.ChildOfTracked);
			sim.Run(30);
			bool can = sim.D.CanSkip;
			bool first = sim.D.RequestSkip("the player pressed the next-round key");
			bool second = sim.D.RequestSkip("again");
			Check("during the fight the round can be skipped; one request is taken, a second in the same tick is not", can && first && !second && !sim.D.CanSkip);
			sim.Run(1);
			Check("the next tick: the boss AND its minion are despawned, the host is told (StageSkipped 'skipped'), nobody is credited with a win", sim.DespawnCommands == 2 && sim.StageSkippedCommands == 1 && sim.SkippedTexts[0] == "skipped" && sim.StageWonCommands == 0 && sim.D.StagesWon == 0);
			Check("the record says Skipped (started, not a win) and the director counts it", sim.D.Records[0].Result == StageEnd.Skipped && !sim.D.Records[0].Won && sim.D.Records[0].Started && sim.D.StagesSkipped == 1);
			sim.Run(5000, s => s.SummonTicks.Count == 2);
			Check("the next round is the normal one: its pause, the reset (BeginRound) and Ready / GO!, the boss at GO!", sim.BeginRoundTicks.Count == 1 && sim.SummonTicks[1] == sim.BeginRoundTicks[0] + Ready && !sim.SummonedDuringReady, $"begin {string.Join(",", sim.BeginRoundTicks)} summons {string.Join(",", sim.SummonTicks)}");
			sim.Run(20);
			sim.KillBoss();
			sim.Run(5000, s => s.BossOut && s.SummonTicks.Count == 3);
			sim.KillBoss();
			sim.Run(5000, s => s.D.Phase == DirectorPhase.Ended);
			Check("a run with a skipped round ends Won (finished), 2 beaten of 3 and 1 skipped, and says so", sim.D.Outcome == RunOutcome.Won && sim.D.StagesWon == 2 && sim.D.StagesSkipped == 1 && sim.D.EndReason.Contains("1 skipped"), sim.D.EndReason);
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(2));
			sim.Run(5000, s => s.BossOut);
			sim.Run(10);
			sim.KillBoss();
			sim.Run(5000, s => s.BossOut && s.SummonTicks.Count == 2);
			sim.Run(10);
			sim.D.RequestSkip("last");
			sim.Run(5000, s => s.D.Phase == DirectorPhase.Ended);
			Check("skipping the LAST boss ends the run with results: Won (finished), 1 beaten, 1 skipped", sim.D.Phase == DirectorPhase.Ended && sim.D.Outcome == RunOutcome.Won && sim.D.StagesWon == 1 && sim.D.StagesSkipped == 1 && sim.D.Records[1].Result == StageEnd.Skipped);
			Check("... and the host is told about the stage and the end (RunEnded)", sim.StageSkippedCommands == 1 && sim.Cmds.Any(c => c.Kind == CommandKind.RunEnded));
		}
		// astra-b1: skipping with every fighter down never saves the run
		foreach (int stages in new[] { 1, 3 })
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(stages));
			sim.Run(5000, s => s.BossOut);
			sim.Run(10);
			sim.Standing = 0;
			sim.Run(3);
			long down = sim.Tick;
			bool taken = sim.D.RequestSkip("with every fighter down");
			sim.Run(5000, s => s.D.Phase == DirectorPhase.Ended);
			Check($"skipping boss 1 of {stages} with every fighter down: the run is lost after its {EncounterDirector.DefeatConfirmTicks} ticks, no round is skipped",
				taken && sim.D.Outcome == RunOutcome.Lost && sim.D.StagesSkipped == 0 && sim.StageSkippedCommands == 0 && sim.Tick - down < EncounterDirector.DefeatConfirmTicks,
				$"{sim.D.Outcome}, skipped {sim.D.StagesSkipped}, {sim.Tick - down} ticks after the key");
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(2));
			sim.Run(5000, s => s.BossOut);
			sim.Run(10);
			sim.Standing = 0;
			sim.Run(3);
			sim.D.RequestSkip("down for a moment");
			sim.Run(3);
			bool waits = sim.D.StagesSkipped == 0 && sim.D.Phase == DirectorPhase.Active;
			sim.Standing = 1;
			sim.Run(2);
			Check("... down for less than that and up again: the skip asked meanwhile is done", waits && sim.D.StagesSkipped == 1 && sim.D.Phase != DirectorPhase.Ended);
		}
		{   // astra-r2: the boss dies while the skip waits, and the next ticks say nothing of the players
			var sim = new RoundSim();
			sim.Begin(RoundStages(3));
			sim.Run(5000, s => s.BossOut);
			sim.Run(10);
			sim.D.RequestSkip("the last fighter falls with the boss");
			sim.Standing = 0;
			sim.KillBoss();
			sim.Run(1);
			sim.Known = false;
			sim.Run(5000, s => s.D.StageIndex == 1 && s.D.Phase == DirectorPhase.Prepare);
			sim.Known = true;
			sim.Standing = 1;
			sim.Run(5000, s => s.BossOut && s.SummonTicks.Count == 2);
			Check("a skip that waited while its boss died does not skip the next boss", sim.D.StageIndex == 1 && sim.D.StagesWon == 1 && sim.D.StagesSkipped == 0 && sim.BossOut,
				$"stage {sim.D.StageIndex}, won {sim.D.StagesWon}, skipped {sim.D.StagesSkipped}");
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(2));
			sim.Run(5000, s => s.BossOut);
			sim.Run(10);
			sim.Standing = 0;
			sim.Run(3);
			sim.Known = false;
			sim.D.RequestSkip("down, and then nothing is known");
			sim.Run(5);
			bool waits = sim.D.StagesSkipped == 0;
			sim.Known = true;
			sim.Standing = 1;
			sim.Run(1);
			Check("every fighter down and then ticks without a reading: the skip waits for one", waits && sim.D.StagesSkipped == 1, $"skipped {sim.D.StagesSkipped}, waited {waits}");
			sim.Known = false;   // READY!: never known, and nobody was down
			sim.Run(5000, s => s.D.Phase == DirectorPhase.Prepare);
			sim.D.RequestSkip("not known, nobody down");
			sim.Run(1);
			Check("... and with nobody down before it, a tick without a reading skips at once, as during READY!", sim.D.StagesSkipped == 2, $"skipped {sim.D.StagesSkipped}");
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(3));
			sim.Run(5000, s => s.BossOut);
			sim.Run(10);
			sim.KillBoss();
			sim.Run(5000, s => s.D.Phase == DirectorPhase.Countdown && s.ReadyRunning);   // stage 1 is in its READY: the boss is not out
			int summonsBefore = sim.SummonTicks.Count;
			bool during = sim.D.RequestSkip("during READY");
			sim.Run(1);
			Check("skipping during READY: taken; the stage never meets its boss (no summon), the running countdown is stopped by the host command, the record never started", during && sim.SummonTicks.Count == summonsBefore && sim.StageSkippedCommands == 1 && sim.ReadyStart == -1 && !sim.D.Records[1].Started && sim.D.Records[1].Result == StageEnd.Skipped);
			sim.Run(5000, s => s.SummonTicks.Count == summonsBefore + 1);
			Check("... the NEXT round then gets its own pause, reset and READY, and its boss comes at GO! (never during READY)", sim.D.StageIndex == 2 && sim.BeginRoundTicks.Count == 2 && sim.SummonTicks[^1] == sim.BeginRoundTicks[1] + Ready && !sim.SummonedDuringReady);
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(2));
			sim.Run(20);   // the run's own start READY is still on
			bool ok = sim.D.RequestSkip("first stage, during its READY");
			sim.Run(1);
			sim.Run(5000, s => s.SummonTicks.Count == 1);
			Check("skipping the first stage during the run's start READY: the second stage does not wait for that countdown; it has its own round (pause, BeginRound, READY, GO!)", ok && sim.BeginRoundTicks.Count == 1 && sim.SummonTicks[0] == sim.BeginRoundTicks[0] + Ready && !sim.SummonedDuringReady, $"begin {string.Join(",", sim.BeginRoundTicks)} summons {string.Join(",", sim.SummonTicks)}");
		}
		{
			// no start countdown (turned off): the first stage is still in its old pause when it is skipped; the second one is a normal round, not "the first stage" again
			var sim = new RoundSim { CountdownOn = false };
			sim.Begin(RoundStages(2));
			sim.Run(10);
			bool ok = sim.D.Phase == DirectorPhase.Prepare && sim.D.RequestSkip("first stage, in its pause");
			sim.Run(1);
			sim.Run(5000, s => s.SummonTicks.Count == 1);
			Check("skipping the first stage during its pause (no start countdown): the second stage is a normal round (it gets its BeginRound), not the run's first stage again", ok && sim.BeginRoundTicks.Count == 1 && sim.D.StageIndex == 1, $"rounds {sim.BeginRoundTicks.Count}, stage {sim.D.StageIndex}");
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(2));
			sim.Run(5000, s => s.BossOut);
			sim.Run(10);
			sim.KillBoss();
			sim.Run(1);
			bool resolved = sim.D.Phase == DirectorPhase.Resolved;
			bool a = sim.D.RequestSkip("late");
			sim.Run(5000, s => s.D.StageIndex == 1);
			bool b = sim.D.Phase == DirectorPhase.Prepare && sim.D.CanSkip;   // the next stage's pause can be skipped
			var idle = new EncounterDirector();
			Check("a round whose boss was just beaten (Resolved / Cleanup / Next) cannot be skipped: no double credit", resolved && !a && sim.D.StagesWon == 1 && sim.D.StagesSkipped == 0);
			Check("the next stage's pause (Prepare) can; an idle or finished director cannot", b && !idle.RequestSkip("x") && !idle.CanSkip);
			sim.Run(5000, s => s.D.Phase == DirectorPhase.Ended || s.BossOut);
			sim.D.Cancel("test");
			Check("a finished run (Ended) cannot be skipped: the key does nothing in the results", sim.D.Phase == DirectorPhase.Ended && !sim.D.CanSkip && !sim.D.RequestSkip("results"));
		}
		{
			// the key's rules: only a live, skippable run; never the results, a Melee screen, the main menu, multiplayer or a run already ending
			bool all = NextRoundKey.CanSkipNow(true, true, false, false, false, true, false);
			Check("the key works while a run is on and its round can be skipped", all);
			Check("... not without a run", !NextRoundKey.CanSkipNow(false, true, false, false, false, true, false));
			Check("... not when the director says the round cannot be skipped", !NextRoundKey.CanSkipNow(true, false, false, false, false, true, false));
			Check("... not in the results", !NextRoundKey.CanSkipNow(true, true, true, false, false, true, false));
			Check("... not with a Melee screen up (menu, character select, stage select)", !NextRoundKey.CanSkipNow(true, true, false, true, false, true, false));
			Check("... not in the main menu, outside single player, or while the run is ending", !NextRoundKey.CanSkipNow(true, true, false, false, true, true, false) && !NextRoundKey.CanSkipNow(true, true, false, false, false, false, false) && !NextRoundKey.CanSkipNow(true, true, false, false, false, true, true));
			bool was = false;
			bool p1 = NextRoundKey.Pressed(true, KeyAssignment.Assigned, false, ref was);
			bool p2 = NextRoundKey.Pressed(false, KeyAssignment.Assigned, true, ref was);
			Check("a key in the profile: its own press counts; the default key read from the keyboard does NOT also fire", p1 && !p2);
			was = false;
			bool d1 = NextRoundKey.Pressed(false, KeyAssignment.NeverAssigned, true, ref was);
			bool d2 = NextRoundKey.Pressed(false, KeyAssignment.NeverAssigned, true, ref was);
			bool d3 = NextRoundKey.Pressed(false, KeyAssignment.NeverAssigned, false, ref was);
			bool d4 = NextRoundKey.Pressed(false, KeyAssignment.NeverAssigned, true, ref was);
			Check("no key in the profile (tModLoader gives a new keybind none in an existing one): the default N, as an edge: a held key presses once, a new press again", d1 && !d2 && !d3 && d4);
			was = false;
			Check("a key the player removed on purpose does nothing, even with N held", !NextRoundKey.Pressed(false, KeyAssignment.Removed, true, ref was) && !NextRoundKey.Pressed(false, KeyAssignment.Removed, true, ref was));
		}

		Console.WriteLine("== 27. final results: rounds skipped or vanished are listed as such ==");
		{
			var sum = new BossRushSummary { Won = true, Why = "the last round is over", BossesBeaten = 2, BossesTotal = 4, Skipped = 1, Gone = 1 };
			sum.Stages.Add(new BossRushStageRow("Boss 1", BossRushRowEnd.Beaten, true, 300));
			sum.Stages.Add(new BossRushStageRow("Boss 2", BossRushRowEnd.Skipped, true, 125));
			sum.Stages.Add(new BossRushStageRow("Boss 3", BossRushRowEnd.Vanished, true, 600));
			sum.Stages.Add(new BossRushStageRow("Boss 4", BossRushRowEnd.Skipped, false, 0));
			var rows = sum.PageRows(0, 10, 20);
			Check("page 0 of a finished run with skips: 'BOSS RUSH FINISHED' (not CLEARED), 2 / 4 beaten, 'Skipped / gone 1 / 1'", rows[0].Label == "BOSS RUSH FINISHED" && rows.Contains(("Bosses beaten", "2 / 4")) && rows.Contains(("Skipped / gone", "1 / 1")) && !sum.Cleared);
			var list = sum.PageRows(1, 0, 0);
			Check("the list says SKIPPED / GONE with the time they lasted, '-less' when the boss never appeared", list[0] == ("1. Boss 1", "0:05.00") && list[1] == ("2. Boss 2", "SKIPPED 0:02.08") && list[2] == ("3. Boss 3", "GONE 0:10.00") && list[3] == ("4. Boss 4", "SKIPPED"), string.Join(" | ", list.Select(r => r.Label + "=" + r.Value)));
			var clean = Summary(3, true);
			Check("a run with nothing skipped keeps 'BOSS RUSH CLEARED!' and no skipped row", clean.Cleared && clean.PageRows(0, 0, 0)[0].Label == "BOSS RUSH CLEARED!" && !clean.PageRows(0, 0, 0).Any(r => r.Label.StartsWith("Skipped")));
			var lostRows = new BossRushSummary { Won = false, BossesBeaten = 1, BossesTotal = 3, Skipped = 1, DefeatedBy = "Skeletron" }.PageRows(0, 5, 5);
			Check("page 0 of a lost run with a skip still fits the panel (at most 10 rows) and names who won", lostRows.Count <= 10 && lostRows.Contains(("Skeletron", "")) && lostRows[0].Label == "RUN OVER", $"{lostRows.Count} rows");
		}
		{
			// review finding F: a CPU panel pages with the flow's page count (a Boss Rush of 0 listed bosses has ONE page)
			var summary = new BossRushSummary { Won = true };
			var players = Players(new[] { 0 }, true);
			players[1].Present = true; players[1].Human = false; players[1].CharKind = 0; players[1].Team = 0; players[1].Rank = players[1].Place = 0;
			var flow = new ResultsFlow();
			flow.BeginSign(MatchEndSign.Game, players, Standings.Rules.Stock, 0, "x", () => 0, teams: true, settled: true, bossRush: summary);
			int maxCpuPage = 0;
			for (int t = 0; t < 6000 && flow.Phase != ResultsPhase.Done; t++)
			{
				var pads = new ResultsPad[ResultPlayer.Slots];
				pads[0].Connected = true;
				if (flow.State == 2) pads[0].AnyTrigger = true;
				ResultsCue cue = flow.Step(pads);
				maxCpuPage = Math.Max(maxCpuPage, flow.Page[1]);
			}
			Check("a CPU's panel never pages past the flow's page count (one page: stays on page 0)", maxCpuPage == 0 && flow.PageCount == 1, $"max cpu page {maxCpuPage}");
		}
	}
}
