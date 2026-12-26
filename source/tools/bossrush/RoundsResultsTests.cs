// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.UI.Results;

// Task br-rounds-results (2026-10-15): synthetic tests of the round flow (EncounterDirector driven by a model of the host: the countdown
// and the bosses), the fighters' reset between rounds (MatchLife) and the final results (BossRushSummary + ResultsFlow). Run outside the mod
// (no game, no Terraria, no DLL). Evidence level: synthetic test. Part of the Boss Rush suite (Program.cs calls RoundsResultsTests()).
static partial class Program
{
	/// <summary>
	/// A model of what BossRushSystem does with the director each tick: the Ready countdown (CssSystem.ReadyRunning: true for
	/// ReadyFrames ticks after the countdown starts), BeginRound starting it, the summon spawning the boss (NoteSpawn) and a boss that
	/// dies (NoteKill) or flees. The order of a real tick is kept: the countdown moves first, then the director steps, then its commands run.
	/// </summary>
	sealed class RoundSim
	{
		public readonly EncounterDirector D = new();
		public long Tick;
		public int ReadyFrames = 85;
		public bool CountdownOn = true;        // Css > Match Start Countdown
		public bool ReadyNeverEnds;            // a countdown that cannot finish
		public long ReadyStart = -1;           // the tick the countdown was started (Countdown.Start())
		public readonly List<(long Tick, CommandKind Kind, int Stage)> Cmds = new();
		public readonly List<long> SummonTicks = new(), BeginRoundTicks = new();
		public bool SummonedDuringReady;
		public readonly List<string> Logs = new();
		readonly HashSet<NpcKey> _alive = new();
		NpcKey _boss;
		int _nextId = 1;
		/// <summary>true: a summon spawns one core of the stage's first core type; false: the test spawns what it wants from <see cref="OnSummon"/>.</summary>
		public bool AutoSpawn = true;
		public Action<RoundSim> OnSummon, EveryTick;
		/// <summary>Participants standing (of one, who never comes back).</summary>
		public int Standing = 1;
		/// <summary>The referee could count the players this tick (not during READY!, nor while the engine comes back).</summary>
		public bool Known = true;
		public int StageSkippedCommands, StageWonCommands, DespawnCommands;
		public readonly List<string> SkippedTexts = new();

		public bool ReadyRunning => ReadyStart >= 0 && (ReadyNeverEnds || Tick - ReadyStart < ReadyFrames);

		public void Begin(IReadOnlyList<BossStage> stages, bool startCountdown = true)
		{
			D.Log = s => Logs.Add(s);
			Tick = 0;
			D.Begin(stages, Tick);
			if (CountdownOn && startCountdown)
				ReadyStart = Tick;   // TerrasmashSystem.Begin, then CssSystem.BeginCountdown in the same call
			Drain();
		}

		public void Run(int ticks, Func<RoundSim, bool> until = null)
		{
			for (int i = 0; i < ticks; i++)
			{
				Tick++;
				var input = new DirectorInput { Tick = Tick, PlayersKnown = Known, Participants = Known ? 1 : 0, Standing = Known ? Standing : 0, ReadyRunning = ReadyRunning };
				D.Step(in input, key => _alive.Contains(key));
				Drain();
				EveryTick?.Invoke(this);
				if (until != null && until(this))
					return;
			}
		}

		void Drain()
		{
			foreach (DirectorCommand c in D.Commands.ToList())
			{
				Cmds.Add((Tick, c.Kind, c.StageIndex));
				switch (c.Kind)
				{
					case CommandKind.BeginRound:
						BeginRoundTicks.Add(Tick);
						if (CountdownOn)
							ReadyStart = Tick;   // CssSystem.BeginRoundCountdown
						break;
					case CommandKind.Summon:
						SummonTicks.Add(Tick);
						if (ReadyRunning)
							SummonedDuringReady = true;
						if (AutoSpawn)
							_boss = Spawn(D.CurrentStage.Cores[0], SpawnProvenance.OurSummon);
						OnSummon?.Invoke(this);
						break;
					case CommandKind.StageWon:
						StageWonCommands++;
						break;
					case CommandKind.Despawn:
						DespawnCommands++;
						_alive.Remove(c.Key);
						break;
					case CommandKind.StageSkipped:
						StageSkippedCommands++;
						SkippedTexts.Add(c.Text);
						ReadyStart = -1;   // BossRushSystem.StageLeftWithoutWin: CssSystem.StopRoundCountdown
						break;
				}
			}
		}

		public NpcKey Spawn(int type, SpawnProvenance prov)
		{
			var k = new NpcKey(_nextId, _nextId);
			_nextId++;
			D.NoteSpawn(k, type, prov);
			_alive.Add(k);
			_boss = k;
			return k;
		}

		public NpcKey Boss => _boss;
		public void Kill(NpcKey k) { D.NoteKill(k); _alive.Remove(k); }
		public void Vanish(NpcKey k) { _alive.Remove(k); }
		public void Life(NpcKey k, int life, int max) => D.NoteLife(k, life, max);
		public void Transform(NpcKey k, int newType) => D.NoteTransform(k, newType);
		public void KillBoss() { D.NoteKill(_boss); _alive.Remove(_boss); }
		public void BossFlees() { _alive.Remove(_boss); }
		public bool BossOut => D.Phase == DirectorPhase.Active;
		public long TickOf(CommandKind kind, int stage) => Cmds.First(c => c.Kind == kind && c.Stage == stage).Tick;
	}

	static BossStage RoundStage(string id, string name, int core) => new BossStage { Id = id, Name = name, Summon = new[] { core }, Cores = new[] { core }, Icons = new[] { core }, LifeMax = 1000 };

	static List<BossStage> RoundStages(int n) => Enumerable.Range(0, n).Select(i => RoundStage("b" + i, "Boss " + (i + 1), 100 + i)).ToList();

	/// <summary>Plays the whole run: each boss is killed <paramref name="fightTicks"/> ticks after it appears.</summary>
	static RoundSim PlayRun(int bosses, int fightTicks, bool countdown = true, int ready = 85)
	{
		var sim = new RoundSim { CountdownOn = countdown, ReadyFrames = ready };
		sim.Begin(RoundStages(bosses));
		for (int i = 0; i < bosses; i++)
		{
			sim.Run(5000, s => s.BossOut);
			sim.Run(fightTicks);
			sim.KillBoss();
			sim.Run(5000, s => s.D.Phase == DirectorPhase.Ended || s.D.StagesWon > i && s.D.Phase == DirectorPhase.Prepare);
		}
		sim.Run(5000, s => s.D.Phase == DirectorPhase.Ended);
		return sim;
	}

	static void RoundsResultsTests()
	{
		const int Ready = 85;

		Console.WriteLine("== 22. rounds: the next boss comes with GO!, never during Ready (EncounterDirector driven by a model of the host) ==");
		{
			RoundSim sim = PlayRun(3, 300);
			Check("a three-boss run is won (Ended / Won), every stage once", sim.D.Phase == DirectorPhase.Ended && sim.D.Outcome == RunOutcome.Won && sim.D.StagesWon == 3 && sim.SummonTicks.Count == 3);
			Check("the first boss comes when the run's own start countdown ends (tick 85 = Ready's length), not at the old fixed 150", sim.SummonTicks[0] == Ready + EncounterDirector.SummonAfterGoTicks, $"summon at {sim.SummonTicks[0]}");
			Check("no BeginRound for the first stage (the match start's countdown covers it); one for each later stage", sim.BeginRoundTicks.Count == 2 && !sim.Cmds.Any(c => c.Kind == CommandKind.BeginRound && c.Stage == 0));
			Check("a boss is NEVER summoned while Ready is on, in any stage", !sim.SummonedDuringReady);
			bool exact = true, later = true;
			for (int i = 1; i < 3; i++)
			{
				exact &= sim.SummonTicks[i] == sim.BeginRoundTicks[i - 1] + Ready + EncounterDirector.SummonAfterGoTicks;   // BeginRound at T: Ready covers T+1..T+84, GO! at T+85
				long noticeToSummon = sim.SummonTicks[i] - sim.TickOf(CommandKind.StageBegin, i);
				later &= noticeToSummon == EncounterDirector.StagePauseTicks + Ready + EncounterDirector.SummonAfterGoTicks;
			}
			Check("later stages: BeginRound after the stage's 2.5 s pause, the boss exactly Ready + SummonAfterGoTicks later (GO!)", exact);
			Check($"between rounds the boss comes {Ready} ticks (1.4 s) later than the old design (notice -> boss was the 150-tick pause alone), aligned with GO!", later);
			Check("the director's Countdown phase is real: after the pause and before the summon", sim.Cmds.Any(c => c.Kind == CommandKind.BeginRound));
			Check("per-boss records: started at the summon, ended at the kill (300 ticks of fight, +-3 for the ticks the model needs to see the core and its death), all won, in order", sim.D.Records.Count == 3 && sim.D.Records.All(r => r.Won && r.Started && Math.Abs(r.Ticks - 300) <= 3) && sim.D.Records.Select(r => r.Name).SequenceEqual(new[] { "Boss 1", "Boss 2", "Boss 3" }));
			Check("a record starts at its summon tick", sim.D.Records.Select((r, i) => r.StartTick == sim.SummonTicks[i]).All(b => b));
		}
		{
			var sim = new RoundSim { CountdownOn = false };
			sim.Begin(RoundStages(2));
			sim.Run(5000, s => s.BossOut);
			Check("countdown turned off: the first boss keeps the old 2.5 s pause (150 ticks, the director adds at most one)", sim.SummonTicks[0] >= EncounterDirector.StagePauseTicks && sim.SummonTicks[0] <= EncounterDirector.StagePauseTicks + 1, $"summon at {sim.SummonTicks[0]}");
			sim.Run(10);
			sim.KillBoss();
			sim.Run(5000, s => s.SummonTicks.Count == 2);
			Check("countdown turned off: a later round resets (BeginRound) but nothing waits for a GO that never shows: the boss comes one tick after the pause", sim.BeginRoundTicks.Count == 1 && sim.SummonTicks[1] - sim.BeginRoundTicks[0] <= 1 && !sim.SummonedDuringReady, $"begin {sim.BeginRoundTicks[0]} summon {sim.SummonTicks[1]}");
		}
		{
			var sim = new RoundSim { ReadyNeverEnds = true };
			sim.Begin(RoundStages(1));
			sim.Run(5000, s => s.BossOut);
			Check("a countdown that never ends cannot stop the run: the boss is summoned anyway after CountdownMaxTicks", sim.SummonTicks.Count == 1 && sim.SummonTicks[0] >= EncounterDirector.CountdownMaxTicks && sim.SummonTicks[0] <= EncounterDirector.CountdownMaxTicks + 2, $"summon at {sim.SummonTicks[0]}");
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(2));
			sim.Run(5000, s => s.BossOut);
			sim.Run(200);
			sim.KillBoss();
			sim.Run(5000, s => s.BossOut && s.SummonTicks.Count == 2);
			sim.Run(120);
			long begins = sim.BeginRoundTicks.Count;
			sim.BossFlees();   // the second boss goes without dying: the stage restarts (not a new round)
			sim.Run(5000, s => s.SummonTicks.Count == 3);
			Check("a boss that flees and comes back is the SAME round: no second BeginRound (no damage reset, no countdown)", sim.BeginRoundTicks.Count == begins && sim.SummonTicks.Count == 3 && sim.D.Records[1].Retries == 1, $"rounds {sim.BeginRoundTicks.Count}");
			Check("... and its restart is not held by Ready either", !sim.SummonedDuringReady);
			Check("... its record keeps the FIRST summon (the time on that boss includes the flight)", sim.D.Records[1].StartTick == sim.SummonTicks[1]);
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(3));
			sim.Run(5000, s => s.BossOut);
			sim.Run(100);
			sim.KillBoss();
			sim.Run(5000, s => s.D.StagesWon == 1 && s.D.Phase == DirectorPhase.Countdown);   // stage 1 is in its Ready: no boss yet
			bool waiting = sim.D.Phase == DirectorPhase.Countdown && sim.SummonTicks.Count == 1;
			sim.D.Lose("every fighter is down");
			Check("a run lost during the round's Ready: the unmet boss has a record that never started, the run ends Lost", waiting && sim.D.Outcome == RunOutcome.Lost && sim.D.Records.Count == 2 && !sim.D.Records[1].Started && !sim.D.Records[1].Won && sim.D.Records[1].EndTick >= 0);
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(3));
			sim.Run(5000, s => s.BossOut);
			sim.Run(100);
			sim.KillBoss();
			sim.Run(5000, s => s.BossOut && s.SummonTicks.Count == 2);
			sim.Run(250);
			sim.D.Lose("every fighter is down");
			StageRecord r = sim.D.Records[1];
			Check("a run lost to a boss: its record is started, not won, its time runs from the summon to the end (about 250 ticks)", r.Started && !r.Won && r.Ticks >= 249 && r.Ticks <= 252 && sim.D.Outcome == RunOutcome.Lost && sim.D.StagesWon == 1, $"ticks {r.Ticks}");
			var sim2 = new RoundSim();
			sim2.Begin(RoundStages(2));
			sim2.Run(20);
			sim2.D.Cancel("the world was left");
			Check("cancelled during the first Ready: ends Cancelled, no summon, the record is closed", sim2.D.Phase == DirectorPhase.Ended && sim2.D.Outcome == RunOutcome.Cancelled && sim2.SummonTicks.Count == 0 && sim2.D.Records[0].EndTick >= 0);
		}
		{
			var sim = new RoundSim();
			sim.Begin(RoundStages(1));
			var input = new DirectorInput { Tick = 1, PlayersKnown = true, Participants = 1, Standing = 1, ReadyRunning = true, ForeignBossAlive = true, ForeignBossName = "Somebody's boss" };
			sim.D.Step(in input, k => false);
			Check("a boss of someone else in the arena still holds the stage in Prepare (unchanged rule)", sim.D.Phase == DirectorPhase.Prepare && sim.D.Commands.Count == 0);
		}
		{
			// the user's real run (client.log 21:56:35 - 21:57:20): the old design summoned at tick 150; the new one is tied to the countdown
			var sim = PlayRun(2, 60, ready: 85);
			Check("the old fixed pause is gone from the first stage: its summon tick follows the countdown length (85), whatever it is", PlayRun(1, 10, ready: 120).SummonTicks[0] == 120 + EncounterDirector.SummonAfterGoTicks && PlayRun(1, 10, ready: 60).SummonTicks[0] == 60 + EncounterDirector.SummonAfterGoTicks && sim.SummonTicks[0] == 85);
		}

		DetectionAndSkipTests();
		ReviewRound2Tests();

		Console.WriteLine("== 23. rounds: the fighters' reset between bosses (MatchLife.WithRoundReset / ResetForNewRound) ==");
		{
			var down = new MeleeModesNative.MtbSlotMatch
			{
				Size = 64, StocksLeft = 2, PlayerState = MeleeModesNative.StateRebirth, HpLeft = 40, HpMax = 150, DamageInt = 141, StaminaDead = 1,
				SubExists = 1, SubAsleep = 1, SubStaminaDead = 1, SubPercent = 77f,
			};
			MeleeModesNative.MtbSlotMatch reset = MatchLife.WithRoundReset(in down);
			Check("the pure reset: alive, no stamina KO, damage 0, HP full, the second fighter awake at 0 %", reset.PlayerState == MeleeModesNative.StateAlive && reset.StaminaDead == 0 && reset.DamageInt == 0 && reset.HpLeft == 150 && reset.SubAsleep == 0 && reset.SubStaminaDead == 0 && reset.SubPercent == 0f);
			Check("the reset never touches the stocks (the lives are the run's rule): 2 stay 2, never refilled to the maximum", reset.StocksLeft == 2);
			var eliminated = down;
			eliminated.PlayerState = MeleeModesNative.StateEliminated;
			eliminated.StocksLeft = 0;
			Check("a slot the host brings back with no stock left in the snapshot gets one (never a 0-stock alive body)", MatchLife.WithRoundReset(in eliminated).StocksLeft == 1);
			var carry = MatchLife.CarryFor(in reset, 0f);
			Check("what the engine is told (mtb_set_slot_carry): stocks 2, alive, 0 %, the second fighter awake at 0 %", carry.Stocks == 2 && carry.State == MeleeModesNative.StateAlive && carry.StaminaDead == 0 && carry.Percent == 0f && carry.SubState == 0 && carry.SubPercent == 0f);

			var life = new MatchLife();
			Check("nothing kept yet: nothing to reset", life.ResetForNewRound(null) == 0 && !life.TryGet(0, out _, out _));
			life.Keep(in down, 141.31f, 2, 2, 150, 3);
			Check("only slot 0 is held in this model (the other slots read as not loaded)", life.Count == 1 && life.TryGet(0, out _, out float before) && Math.Abs(before - 141.31f) < 1e-4f);
			Check("a slot the caller does not bring back (no life left) is left exactly as it is: still down at 141.31 %", life.ResetForNewRound(slot => false) == 0 && life.TryGet(0, out var kept, out float keptPercent) && kept.PlayerState == MeleeModesNative.StateRebirth && Math.Abs(keptPercent - 141.31f) < 1e-4f);
			Check("the slot with lives is reset: alive, 0 %, stocks kept (2)", life.ResetForNewRound(slot => slot == 0) == 1 && life.TryGet(0, out var now, out float p0) && now.PlayerState == MeleeModesNative.StateAlive && p0 == 0f && now.StocksLeft == 2 && now.DamageInt == 0);
			Check("the old regain (WithStocksAdded) and the new reset compose without adding twice: +1 then reset = +1", MatchLife.WithRoundReset(MatchLife.WithStocksAdded(in down, 1, 3)).StocksLeft == 3 && MatchLife.WithRoundReset(MatchLife.WithStocksAdded(in down, 1, 2)).StocksLeft == 2);
			Check("Regain All (add = the maximum) then the reset leaves exactly the maximum (3), never 6", MatchLife.WithRoundReset(MatchLife.WithStocksAdded(in down, 3, 3)).StocksLeft == 3);
		}

		Console.WriteLine("== 24. final results: the run's numbers, their pages, the flow (DamageLedger + BossRushSummary + ResultsFlow) ==");
		{
			var ledger = new DamageLedger();
			var boss = new NpcKey(1, 1);
			ledger.Observe(boss, 1000);   // first sight: the baseline
			ledger.Observe(boss, 900);
			ledger.Observe(boss, 950);    // a regeneration: nothing counted, nothing given back
			ledger.Observe(boss, 700);
			Check("damage dealt = the life the boss lost, tick by tick: 100 + 250 = 350 (a regeneration neither counts nor gives back)", ledger.Total == 350, $"total {ledger.Total}");
			ledger.Killed(boss);
			Check("the killing blow adds the life the boss had left (700): 1050 = 1000 + the 50 it regenerated; a second OnKill adds nothing", ledger.Total == 1050 && Killed2(ledger, boss) == 1050);
			var worm = new DamageLedger();
			for (int i = 0; i < 10; i++) worm.Observe(new NpcKey(10 + i, 10 + i), 100);
			for (int i = 0; i < 10; i++) worm.Killed(new NpcKey(10 + i, 10 + i));
			Check("a worm of ten 100-HP segments, all killed: 1000", worm.Total == 1000);
			var fled = new DamageLedger();
			fled.Observe(boss, 5000);
			fled.Observe(boss, 3000);
			fled.ForgetNpcs();   // the boss left without dying: nothing more, and the next summon is a new baseline
			fled.Observe(new NpcKey(2, 2), 3000);
			fled.Observe(new NpcKey(2, 2), 2500);
			Check("a flight adds nothing: 2000 before, then the restored boss at 3000 is a baseline and loses 500 more = 2500", fled.Total == 2500, $"total {fled.Total}");
			var unseen = new DamageLedger();
			unseen.Killed(new NpcKey(9, 9));
			unseen.Observe(new NpcKey(3, 3), 0);
			unseen.Killed(new NpcKey(3, 3));
			Check("a kill of an NPC never seen, or seen at 0 HP, adds nothing; Clear starts again", unseen.Total == 0 && Cleared(ledger) == 0);
		}
		{
			Check("the clock is Melee's m:ss.cc: 0, 125 ticks, 3725 ticks, one hour", BossRushSummary.Clock(0) == "0:00.00" && BossRushSummary.Clock(125) == "0:02.08" && BossRushSummary.Clock(3725) == "1:02.08" && BossRushSummary.Clock(216000) == "60:00.00" && BossRushSummary.Clock(-5) == "0:00.00");
			Check("big damage numbers keep their thousands", BossRushSummary.Number(1234567) == "1,234,567" && BossRushSummary.Number(0) == "0");
			var empty = new BossRushSummary();
			Check("pages: the run page alone for an empty list; 9 bosses = 2 pages; 10 = 3; 68 (the user's run) = 9", empty.PageCount == 1 && Summary(9, false).PageCount == 2 && Summary(10, false).PageCount == 3 && Summary(68, false).PageCount == 9 && BossRushSummary.RowsPerPage == 9);
			BossRushSummary lost = Summary(3, false);
			lost.Stages.Add(new BossRushStageRow("Skeletron", false, true, 540));
			lost.BossesBeaten = 3; lost.BossesTotal = 17; lost.DefeatedBy = "Skeletron"; lost.KnockOuts = 3; lost.DamageDealt = 1234567; lost.ModeName = "Stock";
			var rows = lost.PageRows(0, 431, 198);
			Check("page 0 of a lost run: RUN OVER, bosses beaten, time (sum of the boss times), times KO'd, damage dealt / taken / peak, and who won", rows[0].Label == "RUN OVER" && rows.Contains(("Bosses beaten", "3 / 17")) && rows.Contains(("Time", BossRushSummary.Clock(300 * 3 + 540))) && rows.Contains(("Times KO'd", "3"))
				&& rows.Contains(("Damage dealt", "1,234,567")) && rows.Contains(("Damage taken", "431%")) && rows.Contains(("Peak damage", "198%")) && rows.Contains(("Defeated by", "")) && rows.Contains(("Skeletron", "")));
			var unknown = lost.PageRows(0, -1, -1);
			Check("an unknown damage reads '-', never a made-up number", unknown.Contains(("Damage taken", "-")) && unknown.Contains(("Peak damage", "-")));
			BossRushSummary won = Summary(3, true);
			var wonRows = won.PageRows(0, 10, 20);
			Check("page 0 of a cleared run: BOSS RUSH CLEARED!, no 'Defeated by'", wonRows[0].Label == "BOSS RUSH CLEARED!" && !wonRows.Any(r => r.Label == "Defeated by"));
			var list = lost.PageRows(1, 0, 0);
			Check("page 1 lists the bosses with their times, the one that won marked LOST", list.Count == 4 && list[0] == ("1. Boss 1", "0:05.00") && list[3] == ("4. Skeletron", "LOST 0:09.00"), string.Join(" | ", list.Select(r => r.Label + "=" + r.Value)));
			BossRushSummary big = Summary(68, true);
			var last = big.PageRows(big.PageCount - 1, 0, 0);
			Check("68 bosses: the last page holds the rest (68 - 7 x 9 = 5) and a page out of range is clamped, not an error", last.Count == 5 && last[4].Label == "68. Boss 68" && big.PageRows(99, 0, 0).Count == 5 && big.PageRows(-4, 0, 0)[0].Label == "BOSS RUSH CLEARED!");

			// ---- the flow: the same sign / scene / panels as Melee's end, with the run's pages
			var one = Players(new[] { 0 }, won: false);
			var flowLost = new ResultsFlow();
			flowLost.BeginSign(MatchEndSign.Game, one, Standings.Rules.Stock, 0, "every fighter is down", () => 0, teams: true, settled: true, bossRush: lost);
			Check("a lost Boss Rush: the scene of a draw (nobody wins: no fanfare, no winner's name), the run's numbers on the panels", flowLost.Draw && flowLost.BossRush == lost && flowLost.PageCount == lost.PageCount && flowLost.Phase == ResultsPhase.Sign);
			var two = Players(new[] { 0, 2 }, won: true);
			var flowWon = new ResultsFlow();
			flowWon.BeginSign(MatchEndSign.Game, two, Standings.Rules.Stock, 0, "every chosen boss is dead", () => 0, teams: true, settled: true, bossRush: won);
			Check("a cleared Boss Rush with two humans on one side: NO draw between them (they both win), the winner's scene", !flowWon.Draw && flowWon.Winner == 2 && flowWon.PageCount == won.PageCount);
			var tie = Players(new[] { 0, 2 }, won: true);
			var flowTie = new ResultsFlow();
			flowTie.BeginSign(MatchEndSign.Game, tie, Standings.Rules.Stock, 0, "tie", () => 0, teams: false, settled: true);
			Check("(control) the same two winners as ordinary rivals are a DRAW in Melee's own end: the Boss Rush path is what avoids it", flowTie.Draw && flowTie.BossRush == null && flowTie.PageCount == ResultsFlow.Pages);

			int maxPage = DrivePages(flowWon, new[] { 0, 2 }, out bool exited);
			Check("two humans: the panels page to the last page of the run's list with A and START by BOTH ends the scene", maxPage == won.PageCount - 1 && exited, $"max page {maxPage}, run page count {won.PageCount}, exited {exited}");
			var bigFlow = new ResultsFlow();
			bigFlow.BeginSign(MatchEndSign.Game, Players(new[] { 0 }, true), Standings.Rules.Stock, 0, "x", () => 0, teams: true, settled: true, bossRush: big);
			int bigMax = DrivePages(bigFlow, new[] { 0 }, out bool bigExited);
			Check("68 bosses: page 8 (the 9th) is reachable and nothing is paged past it", bigMax == 8 && bigExited, $"max page {bigMax}, exited {bigExited}");
			var plain = new ResultsFlow();
			plain.BeginSign(MatchEndSign.Game, Players(new[] { 0 }, true), Standings.Rules.Stock, 0, "x", () => 0, settled: true);
			int plainMax = DrivePages(plain, new[] { 0 }, out bool plainExited);
			Check("(control) without a Boss Rush the panel keeps Melee's three pages", plainMax == ResultsFlow.Pages - 1 && plainExited, $"max page {plainMax}");
			bigFlow.Finish();
			Check("Finish forgets the run's numbers (the next match shows Melee's pages)", bigFlow.BossRush == null && bigFlow.PageCount == ResultsFlow.Pages && bigFlow.Phase == ResultsPhase.Off);
		}
	}

	static long Killed2(DamageLedger l, NpcKey k) { l.Killed(k); return l.Total; }

	static long Cleared(DamageLedger l) { l.Clear(); return l.Total; }

	/// <summary>A summary of <paramref name="n"/> beaten bosses, 300 ticks each (the clock reads 0:05.00).</summary>
	static BossRushSummary Summary(int n, bool won)
	{
		var s = new BossRushSummary { Won = won, Why = "test", BossesBeaten = n, BossesTotal = n, ModeName = "Stock" };
		for (int i = 0; i < n; i++)
			s.Stages.Add(new BossRushStageRow("Boss " + (i + 1), true, true, 300));
		return s;
	}

	static ResultPlayer[] Players(int[] ports, bool won)
	{
		var list = new ResultPlayer[ResultPlayer.Slots];
		for (int i = 0; i < list.Length; i++)
			list[i] = new ResultPlayer { Port = i };
		foreach (int port in ports)
		{
			ResultPlayer r = list[port];
			r.Present = true;
			r.Human = true;
			r.CharKind = 0;
			r.Team = 0;
			r.Rank = r.Place = won ? 0 : 1;
		}
		return list;
	}

	/// <summary>Plays the results scene as the players would: any button, then A on every other tick until the last page, then START by every human. Returns the highest page seen.</summary>
	static int DrivePages(ResultsFlow flow, int[] humans, out bool exited)
	{
		int max = 0;
		exited = false;
		for (int t = 0; t < 20000 && flow.Phase != ResultsPhase.Done; t++)
		{
			var pads = new ResultsPad[ResultPlayer.Slots];
			foreach (int h in humans)
				pads[h].Connected = true;
			if (flow.State == 2)
				pads[humans[0]].AnyTrigger = true;
			else if (flow.State == 3 && flow.PagesLive)
			{
				if (flow.Page[humans[0]] < flow.PageCount - 1)
				{
					if (t % 2 == 0)
						pads[humans[0]].ATrigger = true;
				}
				else
					foreach (int h in humans)
						if (!flow.Ready[h])
							pads[h].StartTrigger = true;
			}
			ResultsCue cue = flow.Step(pads);
			max = Math.Max(max, flow.Page[humans[0]]);
			if ((cue & ResultsCue.Exit) != 0)
				exited = true;
		}
		return max;
	}
}
