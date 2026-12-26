// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>The director's phase (V3 Paquete F2: Prepare -> Active -> Resolved -> Cleanup -> Next -> End).</summary>
	public enum DirectorPhase
	{
		Idle,
		/// <summary>Before the summon: the stage notice, the arena must hold no boss of anyone else, a short pause.</summary>
		Prepare,
		/// <summary>
		/// br-rounds-results: the round's "Ready / GO!" (the fighters were reset and respawned by <see cref="CommandKind.BeginRound"/>, or the
		/// run's own start countdown is on): no boss yet, it is summoned when Ready ends, i.e. when GO! comes.
		/// </summary>
		Countdown,
		/// <summary>The summon commands went out; waiting for the cores to appear (a failed summon is retried near the anchor once).</summary>
		Summoning,
		/// <summary>The fight. Won only when every core really died (OnKill); a despawn, a recycled slot or time never win.</summary>
		Active,
		/// <summary>The cores are dead: a short settle for the parts and minions to go by themselves.</summary>
		Resolved,
		/// <summary>Whatever the stage still owns alive is despawned (only what it adopted).</summary>
		Cleanup,
		/// <summary>The next stage, the same stage again (the boss fled), or the end.</summary>
		Next,
		Ended,
	}

	public enum RunOutcome
	{
		None,
		/// <summary>Every chosen boss is dead.</summary>
		Won,
		/// <summary>No player standing and nobody with a life left.</summary>
		Lost,
		/// <summary>The match ended for another reason (the anchor removed, the world left, a new match).</summary>
		Cancelled,
		/// <summary>The run could not go on (a summon that never came, a foreign boss in the way, a boss that fled repeatedly).</summary>
		Failed,
	}

	public enum NpcFate
	{
		Alive,
		/// <summary>Its real death was reported (OnKill).</summary>
		Killed,
		/// <summary>It is not there any more and no death was reported: a despawn, or its slot recycled by another NPC.</summary>
		Gone,
	}

	/// <summary>Where a spawned NPC comes from, as the adapter can tell.</summary>
	public enum SpawnProvenance
	{
		/// <summary>Spawned by the director's own summon call (the boss summon source, inside the summon window).</summary>
		OurSummon,
		/// <summary>Spawned by an NPC the director already owns (a hand, a segment, a probe...).</summary>
		ChildOfTracked,
		/// <summary>Anything else: another mod, a statue, a natural spawn. Adopted only by type, during the stage, when the type is the stage's.</summary>
		Other,
	}

	/// <summary>
	/// The identity of one NPC instance: the host index plus an instance number the adapter gives each NPC object once (so a
	/// new NPC at the same index is a different key, and a transformed NPC (same object, new type) keeps its key).
	/// </summary>
	public readonly struct NpcKey : IEquatable<NpcKey>
	{
		public readonly int Index, Instance;

		public NpcKey(int index, int instance)
		{
			Index = index;
			Instance = instance;
		}

		public bool Equals(NpcKey o) => Index == o.Index && Instance == o.Instance;
		public override bool Equals(object o) => o is NpcKey k && Equals(k);
		public override int GetHashCode() => HashCode.Combine(Index, Instance);
		public override string ToString() => $"#{Index}.{Instance}";
	}

	public enum CommandKind
	{
		/// <summary>Terraria's summon path for every type of the stage (SummonMode.OnPlayer), or near the anchor (NearAnchor).</summary>
		Summon,
		/// <summary>The retry: NPC.SpawnBoss near the anchor for one type.</summary>
		SummonNearAnchor,
		/// <summary>Despawn this NPC the way vanilla despawns a far NPC (no loot). Only for keys the director owns.</summary>
		Despawn,
		/// <summary>A chat notice (English, visible).</summary>
		Notice,
		/// <summary>A stage begins (its index).</summary>
		StageBegin,
		/// <summary>A stage was won (its index).</summary>
		StageWon,
		/// <summary>The run ended (<see cref="EncounterDirector.Outcome"/>, <see cref="EncounterDirector.EndReason"/>).</summary>
		RunEnded,
		/// <summary>
		/// br-rounds-results: a new round starts between two bosses (not a restart of the same boss): every human's damage is reset, they
		/// respawn on the stage and Melee's "Ready / GO!" plays again, exactly as at the start of the run.
		/// </summary>
		BeginRound,
		/// <summary>
		/// br-rounds-results round 2: a stage ended WITHOUT a win (skipped by the player, or its boss vanished for good): the Ready that may
		/// be running is stopped, the last boss's hostile projectiles go. <see cref="DirectorCommand.Text"/> says "skipped" or "vanished".
		/// </summary>
		StageSkipped,
	}

	public struct DirectorCommand
	{
		public CommandKind Kind;
		public int StageIndex;
		public int Type;
		public NpcKey Key;
		public string Text;

		public override string ToString() => Kind switch
		{
			CommandKind.Summon => $"Summon stage {StageIndex}",
			CommandKind.SummonNearAnchor => $"SummonNearAnchor stage {StageIndex} type {Type}",
			CommandKind.Despawn => $"Despawn {Key} (type {Type})",
			CommandKind.Notice => $"Notice \"{Text}\"",
			CommandKind.StageBegin => $"StageBegin {StageIndex}",
			CommandKind.StageWon => $"StageWon {StageIndex}",
			CommandKind.BeginRound => $"BeginRound stage {StageIndex}",
			CommandKind.StageSkipped => $"StageSkipped {StageIndex} ({Text})",
			_ => $"RunEnded ({Text})",
		};
	}

	/// <summary>What the adapter knows this tick (one snapshot; nothing is read by the director itself).</summary>
	public struct DirectorInput
	{
		public long Tick;
		/// <summary>The engine runs and the slots can be read; false = the players' state is unknown this tick (never a defeat).</summary>
		public bool PlayersKnown;
		/// <summary>Human participants of the run.</summary>
		public int Participants;
		/// <summary>Human participants alive now (the last-standing referee's count: IStandingReferee).</summary>
		public int Standing;
		/// <summary>A KO'd participant still has a life and will come back (R07): nobody standing is not the end yet.</summary>
		public bool AnyoneCanRespawn;
		/// <summary>A boss-like NPC the director does not own is alive somewhere (never summoned by us, never touched).</summary>
		public bool ForeignBossAlive;
		public string ForeignBossName;
		/// <summary>
		/// br-rounds-results: Melee's "Ready" is on (the countdown of the run's start or of a round: the fighters are locked). The boss
		/// is summoned only after it has ended, i.e. when "GO!" comes; false when there is no countdown (turned off in the config).
		/// </summary>
		public bool ReadyRunning;
	}

	/// <summary>br-rounds-results round 2: how a stage ended.</summary>
	public enum StageEnd
	{
		None,
		/// <summary>Its cores died (or vanished with almost no life left: counted as dead): the win, with its lives back.</summary>
		Won,
		/// <summary>The player skipped the round (the key): no win, no lives back.</summary>
		Skipped,
		/// <summary>The boss vanished and the flee rules could not bring it back (<see cref="EncounterDirector.MaxRetries"/> times): the round ends without a win.</summary>
		Vanished,
	}

	/// <summary>
	/// br-rounds-results: what happened on one stage of the run, for the final results (time per boss, bosses beaten, the boss that
	/// won). Ticks are the host's game ticks (60 per second) from the summon (the fight starts) to the boss's death (or to the end of
	/// the run when it was not beaten); a stage that was restarted after a flight keeps its first summon.
	/// </summary>
	public sealed class StageRecord
	{
		public int Index;
		public string Name;
		/// <summary>The tick of the first summon (-1 = the boss never appeared).</summary>
		public long StartTick = -1;
		/// <summary>The tick the stage was won / skipped / its boss vanished, or the tick the run ended while it was on (-1 = still on).</summary>
		public long EndTick = -1;
		/// <summary>How the stage ended (None = still on, or the run ended on it: lost / cancelled / failed).</summary>
		public StageEnd Result;
		public bool Won => Result == StageEnd.Won;
		public int Retries;

		/// <summary>The fight time in ticks (0 while it never started or is still on).</summary>
		public long Ticks => StartTick >= 0 && EndTick >= StartTick ? EndTick - StartTick : 0;
		public bool Started => StartTick >= 0;
	}

	/// <summary>
	/// The seam for the last-standing referee (R09; branch g8-lifecycle's AnchorFightRules, not merged yet). The adapter
	/// fills <see cref="DirectorInput.Standing"/> / <see cref="DirectorInput.Participants"/> through this; the default reads the
	/// engine slots itself (BossRushSystem.SlotReferee). When g8 lands, an implementation over AnchorFightRules.Judge replaces it.
	/// </summary>
	public interface IStandingReferee
	{
		/// <summary>Human participants of the run and how many of them stand now; false when the engine cannot be read this tick.</summary>
		bool TryCount(out int participants, out int standing);
	}

	/// <summary>
	/// The boss rush director (V3 Paquete F2: StageSpec / EncounterDirector), Terraria-free. It owns the run's state machine
	/// and the identity of every NPC its stages adopted; the Terraria adapter (BossRushSystem) feeds it spawns, kills and one
	/// snapshot per tick, and executes the commands it emits. Rules:
	///  - a stage is won only when its cores REALLY died (<see cref="NoteKill"/>, the adapter's PreKill / OnKill; a core that changes
	///    shape stays a core; one that vanishes with <see cref="GoneCountsAsKilledPercent"/> % of its life or less counts as dead); an
	///    NPC that vanishes without a kill (despawn, recycled slot) is otherwise <see cref="NpcFate.Gone"/> and never a win: the boss
	///    "fled" and the stage is summoned again (up to <see cref="MaxRetries"/> times; then the round ends as <see cref="StageEnd.Vanished"/>
	///    and the run goes on); the player can also skip a round (<see cref="RequestSkip"/>);
	///  - adoption by provenance only: an NPC becomes the stage's when it comes from the director's own summon (and is of the
	///    stage's family) or from an NPC the stage owns (vanilla bosses spawn their hands, segments, probes and bees with
	///    GetSource_FromAI = EntitySource_Parent); an NPC of unknown origin, even of the stage's own type, is never touched;
	///  - cleanup is idempotent and only ever despawns what the stage adopted and is still alive;
	///  - defeat: no participant standing and nobody able to come back, seen for <see cref="DefeatConfirmTicks"/> ticks;
	///  - a cancel from any phase cleans up and ends; a second cancel does nothing.
	/// </summary>
	public sealed class EncounterDirector
	{
		public const int StagePauseTicks = 150;        // Prepare: 2.5 s between the stage notice and the summon
		public const int ForeignBossWaitTicks = 600;   // Prepare: a boss of someone else alive -> wait up to 10 s, then fail
		public const int SummonTimeoutTicks = 180;     // Summoning: no core within 3 s -> one retry near the anchor
		public const int SummonGraceTicks = 60;        // Summoning: after the first core, the other core types get 1 s more
		public const int SettleTicks = 180;            // Resolved: parts and minions get 3 s to go by themselves
		public const int DefeatConfirmTicks = 10;
		public const int MaxRetries = 2;
		/// <summary>
		/// br-rounds-results: the boss is summoned this many ticks after Ready ends, i.e. after "GO!" appears (0 = at GO!, the same tick the
		/// fighters get their input). Raise it (40 = the length of the GO! sign) to make the boss appear when the sign is gone.
		/// </summary>
		public const int SummonAfterGoTicks = 0;
		/// <summary>br-rounds-results: Countdown: Ready never ended within 10 s (a countdown that cannot finish): the boss is summoned anyway.</summary>
		public const int CountdownMaxTicks = 600;
		/// <summary>
		/// br-rounds-results round 2: a core that vanishes (active = false) with no kill reported but with this percent of its life or less
		/// left is counted as dead: bosses that die through their own death scene never reach the kill hooks, and one this close to death
		/// that leaves the fight is not worth a re-summon.
		/// </summary>
		public const int GoneCountsAsKilledPercent = 10;

		private sealed class Tracked
		{
			public NpcKey Key;
			public int Type;
			public NpcRole Role;
			public NpcFate Fate;
			/// <summary>br-rounds-results round 2: it has been a core (a core that changes shape keeps being one: Borean Strider -> Popped).</summary>
			public bool WasCore;
			/// <summary>The stage core type this instance stands for (its own type while it is one, the type it had when it changed shape).</summary>
			public int CoreType;
			/// <summary>The life seen on the last tick it was active (NoteLife); LastLifeMax 0 = never seen.</summary>
			public int LastLife, LastLifeMax;
		}

		private readonly Dictionary<NpcKey, Tracked> _tracked = new();
		private readonly List<DirectorCommand> _commands = new();
		private readonly HashSet<int> _coreTypesSeen = new();
		private long _phaseSince, _firstCoreTick = -1, _defeatSince = -1;
		private bool _retriedSummon;
		private int _retries;
		private bool _cancelPending;
		private string _cancelWhy;
		/// <summary>br-rounds-results: the stage in Prepare is the run's first and the match's own start countdown covers it (set by <see cref="Begin"/>).</summary>
		private bool _startCountdownStage;
		/// <summary>br-rounds-results: the tick Ready was seen ended in the Countdown phase (-1 = not yet).</summary>
		private long _goTick = -1;
		private readonly List<StageRecord> _records = new();
		private bool _skipPending, _allDown;
		private string _skipWhy;

		public IReadOnlyList<BossStage> Stages { get; private set; } = Array.Empty<BossStage>();
		public DirectorPhase Phase { get; private set; } = DirectorPhase.Idle;
		public int StageIndex { get; private set; } = -1;
		public RunOutcome Outcome { get; private set; }
		public string EndReason { get; private set; }
		public int StagesWon { get; private set; }
		/// <summary>br-rounds-results round 2: rounds the player skipped, and rounds whose boss vanished for good (neither is a win).</summary>
		public int StagesSkipped { get; private set; }
		public int StagesVanished { get; private set; }
		public long Tick { get; private set; }

		/// <summary>How many times the current stage restarted after its boss went without dying (0 = the first attempt): the adapter re-summons with the remembered life while this is positive.</summary>
		public int Retries => _retries;

		/// <summary>br-rounds-results: one record per stage the run reached, in order (the last one is the stage on, or the one the run ended on).</summary>
		public IReadOnlyList<StageRecord> Records => _records;

		/// <summary>The commands of the last <see cref="Step"/> / <see cref="Cancel"/>, in order. The adapter drains it.</summary>
		public IReadOnlyList<DirectorCommand> Commands => _commands;

		public bool Running => Phase != DirectorPhase.Idle && Phase != DirectorPhase.Ended;

		public BossStage CurrentStage => StageIndex >= 0 && StageIndex < Stages.Count ? Stages[StageIndex] : null;

		public Action<string> Log = _ => { };

		// ---------------------------------------------------------------- the run

		public void Begin(IReadOnlyList<BossStage> stages, long tick)
		{
			Reset();
			Stages = stages ?? Array.Empty<BossStage>();
			Tick = tick;
			if (Stages.Count == 0)
			{
				End(RunOutcome.Failed, "no boss was chosen");
				return;
			}
			StageIndex = 0;
			_startCountdownStage = true;   // the first stage plays under the match's own "Ready / GO!" (the select screen starts it with the match)
			EnterPrepare(tick);
		}

		/// <summary>Forgets everything (a new world; after the end).</summary>
		public void Reset()
		{
			_tracked.Clear();
			_commands.Clear();
			_coreTypesSeen.Clear();
			Stages = Array.Empty<BossStage>();
			Phase = DirectorPhase.Idle;
			StageIndex = -1;
			Outcome = RunOutcome.None;
			EndReason = null;
			StagesWon = 0;
			_retries = 0;
			_restartSameStage = false;
			_retriedSummon = false;
			_firstCoreTick = -1;
			_defeatSince = -1;
			_cancelPending = false;
			_cancelWhy = null;
			_startCountdownStage = false;
			_goTick = -1;
			_records.Clear();
			StagesSkipped = StagesVanished = 0;
			_skipPending = _allDown = false;
			_skipWhy = null;
		}

		/// <summary>The match ended from outside (anchor removed, world left, another match): clean up and end. Idempotent.</summary>
		public void Cancel(string why)
		{
			_commands.Clear();
			if (!Running)
				return;
			_cancelPending = false;
			Log($"cancelled during {Phase} (stage {StageIndex}): {why}");
			DespawnAllAlive();
			End(RunOutcome.Cancelled, why);
		}

		/// <summary>A cancel to be applied at the next Step (from a context that must not emit commands, e.g. inside a hook).</summary>
		public void RequestCancel(string why)
		{
			if (!Running)
				return;
			_cancelPending = true;
			_cancelWhy = why;
		}

		/// <summary>The players lost by a rule the adapter judged (a Terraria death with no life left): clean up and end as lost. Idempotent.</summary>
		public void Lose(string why)
		{
			_commands.Clear();
			if (!Running)
				return;
			Log($"lost during {Phase} (stage {StageIndex}): {why}");
			Notice("GAME OVER! " + why);
			DespawnAllAlive();
			End(RunOutcome.Lost, why);
		}

		public void Fail(string why)
		{
			_commands.Clear();
			if (!Running) return;
			DespawnAllAlive();
			End(RunOutcome.Failed, why);
		}

		// ---------------------------------------------------------------- what the adapter reports

		/// <summary>An NPC appeared. Adopted when it is the stage's (see the class summary); ignored otherwise.</summary>
		public void NoteSpawn(NpcKey key, int type, SpawnProvenance provenance)
		{
			BossStage stage = CurrentStage;
			if (stage == null || !StageOwnsSpawns())
				return;
			// Provenance only: our own summon (of the stage's family) or a child of something we own. An NPC of unknown origin is
			// never adopted, even of the stage's own type: another mod's boss is not ours to despawn (nor to count as our win).
			bool ours = (provenance == SpawnProvenance.OurSummon && stage.InFamily(type)) || provenance == SpawnProvenance.ChildOfTracked;
			if (!ours)
				return;
			if (_tracked.ContainsKey(key))
				return;
			var t = new Tracked { Key = key, Type = type, Role = stage.RoleOf(type), Fate = NpcFate.Alive };
			_tracked[key] = t;
			if (t.Role == NpcRole.Core)
			{
				t.WasCore = true;
				t.CoreType = type;
				_coreTypesSeen.Add(type);
				if (_firstCoreTick < 0)
					_firstCoreTick = Tick;
			}
			Log($"stage {StageIndex} adopted {key} type {type} as {t.Role} ({provenance})");
		}

		/// <summary>An NPC really died (OnKill). Unknown keys are ignored (a stranger's death never counts).</summary>
		public void NoteKill(NpcKey key)
		{
			if (_tracked.TryGetValue(key, out Tracked t) && t.Fate == NpcFate.Alive)
			{
				t.Fate = NpcFate.Killed;
				Log($"stage {StageIndex}: {key} type {t.Type} ({t.Role}) killed");
			}
		}

		/// <summary>A tracked NPC changed type in place (NPC.Transform: a worm segment becoming a head): same key, new role by type.</summary>
		public void NoteTransform(NpcKey key, int newType)
		{
			BossStage stage = CurrentStage;
			if (stage == null || !_tracked.TryGetValue(key, out Tracked t))
				return;
			t.Type = newType;
			NpcRole role = stage.RoleOf(newType);
			if (role == NpcRole.Core)
			{
				t.Role = NpcRole.Core;
				t.WasCore = true;
				t.CoreType = newType;
				_coreTypesSeen.Add(newType);
			}
			else if (t.WasCore)
			{
				// br-rounds-results round 2 (the user's log 23:09:41: Borean Strider 1043 -> Popped 1044, "type 1044 (Minion) killed", the round
				// never ended): a core that changes shape is still the core. Its death is the stage's win, and it counts for the core type it stood for.
				t.Role = NpcRole.Core;
				Log($"stage {StageIndex}: core {key} changed shape to type {newType}: still a core (stands for type {t.CoreType})");
			}
			else
				t.Role = role;
		}

		/// <summary>
		/// br-rounds-results round 2: the life of an NPC the stage owns, once per tick while it is active (the adapter). When it later
		/// vanishes without a reported kill, this is what tells a death from a flight (<see cref="GoneCountsAsKilledPercent"/>).
		/// </summary>
		public void NoteLife(NpcKey key, int life, int lifeMax)
		{
			if (_tracked.TryGetValue(key, out Tracked t) && t.Fate == NpcFate.Alive)
			{
				t.LastLife = life;
				t.LastLifeMax = lifeMax;
			}
		}

		public bool Owns(NpcKey key) => _tracked.TryGetValue(key, out Tracked t) && t.Fate == NpcFate.Alive;

		/// <summary>
		/// br-rounds-results round 3 (review): the role of an NPC the stage adopted, as the director sees it (a core that changed shape is
		/// still a core, alive or dead); for one it does not track, the role its current type has in the stage.
		/// </summary>
		public NpcRole RoleOf(NpcKey key, int type)
			=> _tracked.TryGetValue(key, out Tracked t) ? t.Role : CurrentStage?.RoleOf(type) ?? NpcRole.Minion;

		/// <summary>
		/// br-rounds-results round 3 (review finding 2): a new round (<see cref="CommandKind.BeginRound"/>) is coming before the next boss
		/// is summoned, and it will bring every human with lives back: the stage was won, skipped or lost to a vanished boss (Resolved,
		/// Cleanup, Next, with a stage after it), or the next stage is in its pause (Prepare, not the run's first and not a restart after a
		/// flight). A 3 s respawn timer started in this window would fire and the round would respawn the same fighter again.
		/// </summary>
		public bool NewRoundComing
		{
			get
			{
				if (!Running)
					return false;
				switch (Phase)
				{
					case DirectorPhase.Resolved:
					case DirectorPhase.Cleanup:
						return StageIndex + 1 < Stages.Count;
					case DirectorPhase.Next:
						return !_restartSameStage && StageIndex + 1 < Stages.Count;
					case DirectorPhase.Prepare:
						return !_startCountdownStage && _retries == 0;
					default:
						return false;
				}
			}
		}

		/// <summary>R4: this tracked NPC really died (its OnKill was reported); false for an unknown key and for one that only vanished. The family's life memory tells a death from a flight with it.</summary>
		public bool Killed(NpcKey key) => _tracked.TryGetValue(key, out Tracked t) && t.Fate == NpcFate.Killed;

		/// <summary>True while the stage is on and the type is the stage's own (parts and minions included): the clean-stage rule leaves it.</summary>
		public bool ProtectsType(int type) => StageOwnsSpawns() && CurrentStage != null && CurrentStage.InFamily(type);

		public IEnumerable<NpcKey> AliveKeys()
		{
			foreach (Tracked t in _tracked.Values)
				if (t.Fate == NpcFate.Alive)
					yield return t.Key;
		}

		public int TrackedCount => _tracked.Count;

		// ---------------------------------------------------------------- one tick

		/// <summary>
		/// One tick. <paramref name="alive"/> answers for every key the director tracks whether that same NPC instance is still
		/// active (the adapter checks the object identity: a recycled slot answers false).
		/// </summary>
		public void Step(in DirectorInput input, Func<NpcKey, bool> alive)
		{
			_commands.Clear();
			Tick = input.Tick;
			if (!Running)
				return;
			if (_cancelPending)
			{
				string why = _cancelWhy;
				_cancelPending = false;
				Cancel(why);
				return;
			}
			// Every fighter down is a defeat, not a round to leave: the skip waits for the answer. A tick that says nothing of the players
			// (READY!, the engine coming back) is no answer.
			if (input.PlayersKnown) // skip-known
				_allDown = AllDown(in input);
			if (_skipPending && !_allDown) // skip-not-down
			{
				string skipWhy = _skipWhy;
				_skipPending = false;
				if (SkipAllowed)
				{
					EndStageWithoutWin(StageEnd.Skipped, skipWhy ?? "skipped");
					return;
				}
			}
			ObserveFates(alive);
			if (CheckDefeat(in input))
				return;
			switch (Phase)
			{
				case DirectorPhase.Prepare: StepPrepare(in input); break;
				case DirectorPhase.Countdown: StepCountdown(in input); break;
				case DirectorPhase.Summoning: StepSummoning(); break;
				case DirectorPhase.Active: StepActive(); break;
				case DirectorPhase.Resolved: StepResolved(); break;
				case DirectorPhase.Cleanup: StepCleanup(); break;
				case DirectorPhase.Next: StepNext(); break;
			}
		}

		private void ObserveFates(Func<NpcKey, bool> alive)
		{
			foreach (Tracked t in _tracked.Values)
			{
				if (t.Fate != NpcFate.Alive)
					continue;
				if (alive == null || !alive(t.Key))
				{
					if (t.Role == NpcRole.Core && t.LastLifeMax > 0 && (long)t.LastLife * 100 <= (long)t.LastLifeMax * GoneCountsAsKilledPercent)
					{
						// br-rounds-results round 2: a boss that dies through its own death scene, or whose PreKill cancels the kill hooks,
						// vanishes with no kill reported: with this little life left it is dead, not fled
						t.Fate = NpcFate.Killed;
						Log($"stage {StageIndex}: {t.Key} type {t.Type} ({t.Role}) vanished with {t.LastLife} / {t.LastLifeMax} life left and no kill reported: counted as killed");
					}
					else
					{
						t.Fate = NpcFate.Gone;
						Log($"stage {StageIndex}: {t.Key} type {t.Type} ({t.Role}) is gone without a death (despawn or recycled slot)" +
						    (t.LastLifeMax > 0 ? $"; its last life was {t.LastLife} / {t.LastLifeMax}" : ""));
					}
				}
			}
		}

		/// <summary>Nobody standing and nobody able to come back, this tick.</summary>
		private static bool AllDown(in DirectorInput input) => input.PlayersKnown && input.Participants > 0 && input.Standing <= 0 && !input.AnyoneCanRespawn;

		private bool CheckDefeat(in DirectorInput input)
		{
			if (!AllDown(in input))
			{
				_defeatSince = -1;
				return false;
			}
			if (_defeatSince < 0)
				_defeatSince = input.Tick;
			if (input.Tick - _defeatSince < DefeatConfirmTicks)
				return false;
			Log($"defeat: nobody standing and nobody can come back (stage {StageIndex}, {Phase})");
			Notice("GAME OVER! Every fighter is down.");
			DespawnAllAlive();
			End(RunOutcome.Lost, "every fighter is down");
			return true;
		}

		private void EnterPrepare(long tick)
		{
			Phase = DirectorPhase.Prepare;
			_phaseSince = tick;
			_coreTypesSeen.Clear();
			_firstCoreTick = -1;
			_retriedSummon = false;
			_tracked.Clear();   // the earlier stage's dead are of no interest; its alive ones were despawned by Cleanup
			while (_records.Count <= StageIndex)   // br-rounds-results: one record per stage (a restart after a flight keeps its record)
				_records.Add(new StageRecord { Index = _records.Count, Name = _records.Count < Stages.Count ? Stages[_records.Count].Name : "?" });
			_records[StageIndex].Retries = _retries;
			_commands.Add(new DirectorCommand { Kind = CommandKind.StageBegin, StageIndex = StageIndex });
			Notice($"STAGE {StageIndex + 1} / {Stages.Count}: {CurrentStage.Name.ToUpperInvariant()}");
			Log($"stage {StageIndex} ({CurrentStage}) prepares{(_retries > 0 ? $" (retry {_retries})" : "")}");
		}

		private void StepPrepare(in DirectorInput input)
		{
			if (input.ForeignBossAlive)
			{
				// Never summon over someone else's boss fight, and never touch that boss: wait, then give up.
				if (Tick - _phaseSince >= ForeignBossWaitTicks)
				{
					Notice($"BOSS RUSH STOPPED: {(input.ForeignBossName ?? "A BOSS").ToUpperInvariant()} IS IN THE WAY");
					End(RunOutcome.Failed, "a boss the run did not summon is alive");
				}
				return;
			}
			// br-rounds-results. The run's first stage is covered by the start countdown the select screen began with the match (Ready is
			// on): there is nothing to wait for; without a countdown (turned off in the config) the old 2.5 s pause stays. Every later stage
			// keeps the pause (the notice, the floor, a breath) and then begins its ROUND: damage reset, respawn on the stage and Ready /
			// GO! again (BeginRound). A stage that restarts because its boss fled is not a new round: no reset, no countdown.
			bool newRound = !_startCountdownStage && _retries == 0;
			if (_startCountdownStage)
			{
				if (!input.ReadyRunning && Tick - _phaseSince < StagePauseTicks)
					return;
			}
			else if (Tick - _phaseSince < StagePauseTicks)
				return;
			_startCountdownStage = false;
			if (newRound)
			{
				_commands.Add(new DirectorCommand { Kind = CommandKind.BeginRound, StageIndex = StageIndex });
				Log($"stage {StageIndex}: a new round begins (damage reset, respawn, Ready / GO!)");
			}
			Phase = DirectorPhase.Countdown;
			_phaseSince = Tick;
			_goTick = -1;
		}

		/// <summary>
		/// br-rounds-results: waits for Ready to end and summons the boss then (SummonAfterGoTicks after GO!), so no boss acts during the
		/// countdown and the fighters cannot be hit before GO!. Ready never ending (CountdownMaxTicks) does not stop the run.
		/// </summary>
		private void StepCountdown(in DirectorInput input)
		{
			if (_goTick < 0)
			{
				if (input.ReadyRunning && Tick - _phaseSince < CountdownMaxTicks)
					return;
				_goTick = Tick;
				if (input.ReadyRunning)
					Log($"stage {StageIndex}: Ready did not end in {CountdownMaxTicks} ticks; the boss is summoned anyway");
			}
			if (Tick - _goTick < SummonAfterGoTicks)
				return;
			Phase = DirectorPhase.Summoning;
			_phaseSince = Tick;
			StageRecord rec = _records[StageIndex];
			if (rec.StartTick < 0)
				rec.StartTick = Tick;
			_commands.Add(new DirectorCommand { Kind = CommandKind.Summon, StageIndex = StageIndex });
			Log($"stage {StageIndex}: summon ({CurrentStage.Mode}) at GO!");
		}

		private void StepSummoning()
		{
			BossStage stage = CurrentStage;
			bool allCoreTypes = AllRequiredCoreTypesSeen(stage);
			if (_firstCoreTick >= 0 && (allCoreTypes || Tick - _firstCoreTick >= SummonGraceTicks))
			{
				if (!allCoreTypes)
				{
					// A mandatory core never came: retry once, then fail with cleanup.
					if (!_retriedSummon)
					{
						_retriedSummon = true;
						foreach (int type in stage.Cores)
							if (!_coreTypesSeen.Contains(type))
								_commands.Add(new DirectorCommand { Kind = CommandKind.SummonNearAnchor, StageIndex = StageIndex, Type = type });
						_firstCoreTick = Tick;   // a new grace period
						return;
					}
					DespawnAllAlive();
					End(RunOutcome.Failed, $"{stage.Name}: mandatory core missing after summon retry");
					return;
				}
				Phase = DirectorPhase.Active;
				_phaseSince = Tick;
				return;
			}
			if (_firstCoreTick < 0 && Tick - _phaseSince >= SummonTimeoutTicks)
			{
				if (!_retriedSummon)
				{
					_retriedSummon = true;
					_phaseSince = Tick;
					foreach (int type in stage.Summon)
						_commands.Add(new DirectorCommand { Kind = CommandKind.SummonNearAnchor, StageIndex = StageIndex, Type = type });
					Log($"stage {StageIndex}: nothing came from the summon; retrying near the anchor");
					return;
				}
				Notice($"BOSS RUSH STOPPED: {stage.Name.ToUpperInvariant()} COULD NOT BE SUMMONED HERE");
				DespawnAllAlive();
				End(RunOutcome.Failed, $"{stage.Name} could not be summoned");
			}
		}

		private bool AllRequiredCoreTypesSeen(BossStage stage)
		{
			if (!stage.AllCoreTypesMustDie)
				return _coreTypesSeen.Count > 0;
			foreach (int type in stage.Cores)
				if (!_coreTypesSeen.Contains(type))
					return false;
			return true;
		}

		private void StepActive()
		{
			BossStage stage = CurrentStage;
			int coresAlive = 0, coresKilled = 0, coresGone = 0;
			var killedTypes = new HashSet<int>();
			foreach (Tracked t in _tracked.Values)
			{
				if (t.Role != NpcRole.Core)
					continue;
				switch (t.Fate)
				{
					case NpcFate.Alive: coresAlive++; break;
					case NpcFate.Killed: coresKilled++; killedTypes.Add(t.CoreType != 0 ? t.CoreType : t.Type); break;
					default: coresGone++; break;
				}
			}
			if (coresGone > 0 && coresAlive == 0)
			{
				// The boss fled (or its slot was recycled) with cores unaccounted for: never a win. Once more, or the run fails.
				_retries++;
				if (_retries > MaxRetries)
				{
					// br-rounds-results round 2: a boss the flee rules cannot hold (it vanished MaxRetries + 1 times with life left) no longer
					// stops the whole run: the round ends as vanished (no win, no lives back) and the next one begins
					Notice($"{stage.Name.ToUpperInvariant()} VANISHED FOR GOOD: NEXT ROUND");
					EndStageWithoutWin(StageEnd.Vanished, $"{stage.Name} vanished {_retries} times");
					return;
				}
				Notice($"{stage.Name.ToUpperInvariant()} FLED: IT COMES BACK");
				Log($"stage {StageIndex}: {coresGone} core(s) gone without a death; the stage restarts (retry {_retries})");
				DespawnAllAlive();
				Phase = DirectorPhase.Next;
				_restartSameStage = true;
				return;
			}
			if (coresAlive > 0 || coresKilled == 0 || coresGone > 0)
				return;   // still fighting; or a mix of killed and gone: not a win
			if (stage.AllCoreTypesMustDie)
				foreach (int type in stage.Cores)
					if (!killedTypes.Contains(type))
						return;
			StagesWon++;
			StageRecord won = _records[StageIndex];
			won.Result = StageEnd.Won;
			won.EndTick = Tick;
			Phase = DirectorPhase.Resolved;
			_phaseSince = Tick;
			_commands.Add(new DirectorCommand { Kind = CommandKind.StageWon, StageIndex = StageIndex });
			Notice($"{stage.Name.ToUpperInvariant()} DEFEATED!");
			Log($"stage {StageIndex} won: {coresKilled} core(s) killed");
		}

		private bool _restartSameStage;

		private void StepResolved()
		{
			bool anyAlive = false;
			foreach (Tracked t in _tracked.Values)
				if (t.Fate == NpcFate.Alive)
					anyAlive = true;
			if (anyAlive && Tick - _phaseSince < SettleTicks)
				return;
			Phase = DirectorPhase.Cleanup;
		}

		private void StepCleanup()
		{
			DespawnAllAlive();
			Phase = DirectorPhase.Next;
		}

		private void StepNext()
		{
			if (_restartSameStage)
			{
				_restartSameStage = false;
				EnterPrepare(Tick);
				return;
			}
			_retries = 0;
			if (StageIndex + 1 < Stages.Count)
			{
				StageIndex++;
				_skipPending = false; // skip-own-round: one that waited while its boss died is not the next round's
				EnterPrepare(Tick);
				return;
			}
			Notice(StagesSkipped + StagesVanished == 0 ? "BOSS RUSH COMPLETE!" : "BOSS RUSH FINISHED!");
			End(RunOutcome.Won, StagesSkipped + StagesVanished == 0 ? "every chosen boss is dead" : $"the last round is over ({StagesSkipped} skipped, {StagesVanished} vanished)");
		}

		// ---------------------------------------------------------------- helpers

		// ---------------------------------------------------------------- skipping a round (br-rounds-results round 2)

		private bool SkipAllowed => Phase == DirectorPhase.Prepare || Phase == DirectorPhase.Countdown || Phase == DirectorPhase.Summoning || Phase == DirectorPhase.Active;

		/// <summary>The current round can be skipped now: the stage is being prepared, counted down, summoned or fought (not already won, cleaned up or over).</summary>
		public bool CanSkip => !_skipPending && !_cancelPending && SkipAllowed;

		/// <summary>
		/// The player skips the current round (the "next round" key). Applied at the next <see cref="Step"/>: the stage's NPCs are despawned,
		/// the round ends as <see cref="StageEnd.Skipped"/> (no win, no lives back) and the next round begins as usual (its pause, the
		/// reset, Ready / GO!); on the last stage the run ends. While every fighter is down it waits: the run is being lost. False, and nothing happens, when the round cannot be skipped now.
		/// </summary>
		public bool RequestSkip(string why)
		{
			if (!CanSkip)
				return false;
			_skipPending = true;
			_skipWhy = why;
			return true;
		}

		/// <summary>A stage ends without a win (skipped, or its boss vanished for good): clean up, record it and go to the next one.</summary>
		private void EndStageWithoutWin(StageEnd result, string why)
		{
			StageRecord rec = _records[StageIndex];
			rec.Result = result;
			rec.EndTick = Tick;
			if (result == StageEnd.Skipped)
			{
				StagesSkipped++;
				Notice($"{CurrentStage.Name.ToUpperInvariant()} SKIPPED");
			}
			else
				StagesVanished++;
			Log($"stage {StageIndex} ({CurrentStage.Name}) ends without a win: {result} ({why}) during {Phase}");
			DespawnAllAlive();
			_commands.Add(new DirectorCommand { Kind = CommandKind.StageSkipped, StageIndex = StageIndex, Text = result == StageEnd.Skipped ? "skipped" : "vanished" });
			_restartSameStage = false;
			_startCountdownStage = false;
			Phase = DirectorPhase.Next;
		}

		/// <summary>Only while a stage can own spawns: from the summon to its cleanup (never between stages or after the end).</summary>
		private bool StageOwnsSpawns() => Phase == DirectorPhase.Summoning || Phase == DirectorPhase.Active || Phase == DirectorPhase.Resolved || Phase == DirectorPhase.Cleanup;

		/// <summary>Despawn commands for everything adopted and still alive (once each: their fate becomes Gone here).</summary>
		private void DespawnAllAlive()
		{
			foreach (Tracked t in _tracked.Values)
			{
				if (t.Fate != NpcFate.Alive)
					continue;
				t.Fate = NpcFate.Gone;
				_commands.Add(new DirectorCommand { Kind = CommandKind.Despawn, StageIndex = StageIndex, Key = t.Key, Type = t.Type });
			}
		}

		private void Notice(string text) => _commands.Add(new DirectorCommand { Kind = CommandKind.Notice, StageIndex = StageIndex, Text = text });

		private void End(RunOutcome outcome, string why)
		{
			if (StageIndex >= 0 && StageIndex < _records.Count && _records[StageIndex].EndTick < 0)
				_records[StageIndex].EndTick = Tick;   // br-rounds-results: the stage the run ended on (not beaten)
			Phase = DirectorPhase.Ended;
			Outcome = outcome;
			EndReason = why;
			_commands.Add(new DirectorCommand { Kind = CommandKind.RunEnded, StageIndex = StageIndex, Text = why });
			Log($"run ended: {outcome} ({why}); {StagesWon} stage(s) won");
		}
	}
}
