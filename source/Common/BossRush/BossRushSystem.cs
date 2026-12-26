// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>
	/// The Terraria side of the boss rush (R17, task g16; v2 of 2026-10-15): drives the <see cref="EncounterDirector"/> once per
	/// world tick (PostUpdateNPCs), feeds it spawns and real deaths (BossRushNpc), executes its commands (the summons through
	/// Terraria's own boss spawn path, the despawns of what the run adopted, the notices) and keeps the players' lives and the
	/// 3 s respawn (R07) on the arena's own respawn points. Single player only (the engine's matches are).
	/// v2: the run's own rules (BossRushRules: lives, lives regained per boss, Terraria's bosses in or out), the order of the run
	/// (BossRushRunBuilder: Terraria's first in progression order, each with a chance when mod bosses are in, then the mod
	/// bosses by life), bosses never flee (BossRushNpc.PostAI with BossFleeRules), always night while the world is paused
	/// (NightRules; the clock kept in the world data as a journal), the extended floor for ground bosses (BossRushFloorWorld),
	/// and the catalog of other mods' bosses (ModdedBossCatalog, from ContentSamples at the current difficulty).
	/// Seams: TerrasmashSystem.Begin -> <see cref="BeginRun"/>; TerrasmashSystem.EndMatch -> <see cref="OnMatchEnded"/>;
	/// MatchEnvironmentSystem: <see cref="Protects"/>, <see cref="SummonWindowOpen"/>; AutoAimSystem: <see cref="Running"/>
	/// (AutoAimWorldGate); FightMusicSystem.SongBeatsBossMusic from <see cref="SmashMusicWins"/>; <see cref="Referee"/>.
	/// The Lunatic Cultist's death never starts the Lunar Events during a run (four pillars for good otherwise).
	/// </summary>
	public sealed class BossRushSystem : ModSystem
	{
		public const int RespawnDelayTicks = 180;   // R07: 3 s
		public const int MenuAfterEndTicks = 180;
		/// <summary>br-rounds-results: after the final results the world runs this long (the match is cleaned up) before the Boss Rush menu opens.</summary>
		public const int MenuAfterResultsTicks = 20;
		public const string WarningKey = "Mods.MeleeTerraria.BossRush.ModsWarning";
		public const string TipKey = "Mods.MeleeTerraria.BossRush.BossChecklistTip";

		private sealed class InstanceBox { public int Id; }

		private static Mod _mod;
		private static readonly EncounterDirector Director = new();
		private static readonly ConditionalWeakTable<NPC, InstanceBox> Instances = new();
		private static readonly Dictionary<NpcKey, NPC> Owned = new();
		private static int _nextInstance;
		private static TerrasmashMatchPlan _matchPlan;
		private static BossRushPlan _plan;
		private static readonly BossRushStandIn StandIn = new();
		private static readonly BodyLoan<Player> Loan = new(p => (p.position.X, p.position.Y), (p, x, y) => p.position = new Vector2(x, y));
		private static readonly BossRushShots Shots = new(Main.maxProjectiles + 1);
		private static bool _summonWindow, _ending, _terrariaKo, _nightSaid;
		private static long _openMenuAt = -1;
		private static int _stock = BossRushRules.DefaultStock, _regain = BossRushRules.DefaultRegain;
		private static BossRushMode _mode = BossRushRules.DefaultMode;
		private static readonly int[] Lives = new int[MeleeCore.MaxSlots];
		private static readonly bool[] Down = new bool[MeleeCore.MaxSlots];
		private static readonly long[] RespawnAt = new long[MeleeCore.MaxSlots];
		private static (RunOutcome Outcome, string Why, string Notice)? _pendingEnd;
		/// <summary>
		/// R2/R3/R4 (layer D): the family's progress per NPC type as last seen alive (cores and parts: how many are ALIVE, their lives'
		/// sum, their maxes' sum, the last exact life), for a re-summon after a flight without a death. Terraria-free and driven by the
		/// tests (FamilyLifeMemory): a destroyed member stops counting at once, so it does not come back; no per-type "killed" flag.
		/// </summary>
		private static readonly FamilyLifeMemory _memory = new();
		/// <summary>R4: re-summoned parts that stand for destroyed ones leave on the next tick (no loot, no kill count).</summary>
		private static readonly List<NpcKey> _despawnOnArrival = new();
		private static readonly long[] _pullBackSaid = new long[Main.maxNPCs];
		/// <summary>hotfix-bossrush (item 1): the last tick a leave state was undone per NPC slot (the log says it at most once a second).</summary>
		private static readonly long[] _leaveSaid = new long[Main.maxNPCs];
		/// <summary>hotfix-bossrush R2 (review R1, finding 2): the rescue jumps this run armed, per NPC slot: the NPC instance and how many ticks its jump waited for a free landing.</summary>
		private static readonly Dictionary<int, (NpcKey Key, int Held)> _rescue = new();
		/// <summary>br-rounds-results: how many times each engine slot's human was knocked out in this run (the lives lost), for the final results.</summary>
		private static readonly int[] KnockOuts = new int[MeleeCore.MaxSlots];
		/// <summary>br-rounds-results: the life the owned bosses lost in this run, summed tick by tick from their life (DamageLedger), for the final results.</summary>
		private static readonly DamageLedger Damage = new();
		/// <summary>br-rounds-results round 2: hostile projectiles removed since the stage began (the boss's leftovers during the pause and Ready), and the slots whose old 3 s respawn was cancelled when the boss died.</summary>
		private static int _projectilesCleared;
		private static readonly bool[] RespawnCancelled = new bool[MeleeCore.MaxSlots];
		/// <summary>The "Boss Rush: next round" keybind (default N); null until Load.</summary>
		private static ModKeybind _nextRoundBind;
		private static bool _nextRoundKeyEverAssigned, _nextRoundFallbackWasDown;
		private static long _nextRoundHintAt = -1;
		private static long _familyMovedTick = -1;
		private static readonly List<BossFleeRules.Box> _familyBoxes = new();
		private static readonly List<NPC> _familyMembers = new();
		private static List<BossStage> _catalog;
		private static int _catalogWorld = -1;
		/// <summary>br-worms-loot: the stage whose long floor was asked for while it fights (WatchGroundBosses), -1 when none.</summary>
		private static int _floorForcedStage = -1;

		/// <summary>A run is on (from Begin to its end).</summary>
		public static bool Running => Director.Running;

		public static DirectorPhase Phase => Director.Phase;

		/// <summary>The run's music choice (user decision G13/U16): true = the Smash song keeps playing over the bosses. False outside a run.</summary>
		public static bool SmashMusicWins { get; private set; }

		/// <summary>hotfix-bossrush (items 3 and 4): the run's Smash songs (Random or the chosen ones; Final Destination by default); null outside a run. br-music-font: the song plays until it ends, whatever the boss or the round (no stage index here any more).</summary>
		public static SongPicks RunSongs => Director.Running ? _plan?.Songs : null;

		/// <summary>
		/// v2.1: the run's rules. Stock (default): Melee's stock rules on the anchor (percent, knockback, KO past the blast zones);
		/// the engine owns the stocks (= the lives) and its own respawn platform, the host only keeps the count and the Terraria-death
		/// KO. Stamina: Melee's Stamina (150 HP, KO at 0 HP or past the blast zones); the host keeps the lives and the 3 s respawn.
		/// </summary>
		public static BossRushMode Mode => _mode;
		public static bool StaminaMode => _mode == BossRushMode.Stamina;

		/// <summary>True while the director's own NPC.SpawnOnPlayer / SpawnBoss call runs (MatchEnvironmentSystem lets it through).</summary>
		public static bool SummonWindowOpen => _summonWindow;

		/// <summary>The last-standing referee (seam for AnchorFightRules). The default reads the engine slots.</summary>
		public static IStandingReferee Referee = new SlotReferee();

		/// <summary>The screen's last choice, the player's (CssPlayer saves and loads them): the vanilla mask, the mod boss ids, the rules.</summary>
		public static bool[] RememberedSelection;
		public static readonly HashSet<string> RememberedModIds = new();
		public static BossRushRules Rules = BossRushRules.Defaults();
		/// <summary>Kept for the older callers (the rules hold the choice now).</summary>
		public static bool RememberedSmashMusic { get => Rules.SmashMusicWins; set => Rules.SmashMusicWins = value; }

		/// <summary>The localized warning of the mod sections (hjson: BossRush.ModsWarning).</summary>
		public static string ModsWarning => Language.GetTextValue(WarningKey);

		/// <summary>
		/// v2.3 (user answer 123): the plain-text tip of the Boss Rush screen when Boss Checklist (a weak reference in build.txt:
		/// recommended, never required) is not loaded, so mod bosses go by the life fallback; null when it is loaded. The screen shows
		/// it only with mod sections (BossRushMenu.ShowTip).
		/// </summary>
		public static string BossChecklistTip => BossRushMenu.TipFor(ModLoader.HasMod(ModdedProgression.BossChecklistModName), Language.GetTextValue(TipKey));

		/// <summary>
		/// The screen's selection the first time it opens in a world: every stage, except that only this world's evil boss is on
		/// (the Eater of Worlds in a corruption world, the Brain of Cthulhu in a crimson one; the player may still turn the other on).
		/// Null outside a world.
		/// </summary>
		public static bool[] SelectionForWorld()
		{
			if (Main.gameMenu)
				return null;
			IReadOnlyList<BossStage> roster = BossRushRoster.Default;
			var sel = new bool[roster.Count];
			for (int i = 0; i < sel.Length; i++)
			{
				sel[i] = roster[i].DefaultSelected;
				if (roster[i].IsCore(BossRushRoster.EaterofWorldsHead)) sel[i] = !WorldGen.crimson;
				if (roster[i].IsCore(BossRushRoster.BrainofCthulhu)) sel[i] = WorldGen.crimson;
			}
			return sel;
		}

		/// <summary>Lives left by engine slot.</summary>
		public static int LivesOf(int slot) => slot >= 0 && slot < Lives.Length ? Lives[slot] : 0;

		/// <summary>P1 has no life left in a run its partners go on with: nothing of Terraria may hit its player.</summary>
		public static bool LocalOut => BossRushStandIn.LocalOut(Director.Running, Down[0], Lives[0]);

		public static void Log(string s) => _mod?.Logger.Info("[bossrush] " + s);

		// ---------------------------------------------------------------- lifecycle

		public override void Load()
		{
			_mod = Mod;
			Director.Log = Log;
			On_WorldGen.TriggerLunarApocalypse += SkipLunarEventsDuringRun;
			On_NPC.AI += AiInOwnedContext;   // hotfix-bossrush R2: the reader context around every NPC's whole AI
			On_NPC.UpdateCollision += CollisionAtPartner;
			On_Projectile.AI += ShotAiAtPartner;
			_nextRoundBind = KeybindLoader.RegisterKeybind(Mod, NextRoundKey.BindName, Keys.N);   // br-rounds-results round 2
		}

		public override void PostSetupContent()
		{
			string bad = RosterCheck();
			if (bad != null)
				_mod?.Logger.Warn("[bossrush] the roster's NPC ids differ from NPCID: " + bad);
		}

		public override void Unload()
		{
			On_WorldGen.TriggerLunarApocalypse -= SkipLunarEventsDuringRun;
			On_NPC.AI -= AiInOwnedContext;
			On_NPC.UpdateCollision -= CollisionAtPartner;
			On_Projectile.AI -= ShotAiAtPartner;
			_nextRoundBind = null;
			ResetAll();
			_catalog = null;
			_catalogWorld = -1;
			_mod = null;
		}

		public override void OnWorldLoad()
		{
			ResetAll();
			_catalog = null;
			_catalogWorld = -1;
		}

		public override void OnWorldUnload()
		{
			// Leaving the world mid-run: nothing of the run may stay (the NPCs are not saved anyway; the state must not leak).
			if (Director.Running)
			{
				Director.Cancel("the world was left");
				Execute(Director.Commands);
			}
			ResetAll();
		}

		private static void ResetAll()
		{
			StandIn.Clear();
			Shots.Clear();
			Director.Reset();
			Owned.Clear();
			_matchPlan = null;
			_plan = null;
			_summonWindow = false;
			_ending = false;
			_openMenuAt = -1;
			_pendingEnd = null;
			_terrariaKo = false;
			_nightSaid = false;
			SmashMusicWins = false;
			FightMusicSystem.SongBeatsBossMusic = false;
			_mode = BossRushRules.DefaultMode;
			_memory.Clear();
			_despawnOnArrival.Clear();
			_familyMovedTick = -1;
			_familyBoxes.Clear();
			_familyMembers.Clear();
			Array.Clear(_pullBackSaid, 0, _pullBackSaid.Length);
			Array.Clear(_leaveSaid, 0, _leaveSaid.Length);
			_rescue.Clear();
			ClearRunNumbers();
			CpuDummies.NextCreationAtSpawnPoints = false;
			Combat.LocalParticipantRegistry.OwnedBossAi.Clear();
			BossRushLootGuards.Reset();
			_floorForcedStage = -1;
			Array.Clear(Lives, 0, Lives.Length);
			Array.Clear(Down, 0, Down.Length);
			Array.Fill(RespawnAt, -1L);
		}

		// ---------------------------------------------------------------- the match (TerrasmashSystem's seams)

		/// <summary>TerrasmashSystem.Begin for a BossRush plan (the anchor is placed, the stamina rules queued).</summary>
		internal static void BeginRun(TerrasmashMatchPlan plan)
		{
			if (Director.Running)
			{
				Director.Cancel("a new boss rush starts");
				Execute(Director.Commands);
			}
			Owned.Clear();
			StandIn.Clear();
			ClearRunNumbers();
			_matchPlan = plan;
			_plan = plan?.BossRush ?? BossRushPlan.FromSelection(null, false);
			_ending = false;
			_openMenuAt = -1;
			_pendingEnd = null;
			_terrariaKo = false;
			_nightSaid = false;
			_stock = Math.Clamp(_plan.Stock, BossRushRules.MinStock, BossRushRules.MaxStock);
			_regain = _plan.EffectiveRegain;   // Regain All = the stock (a refill after every boss)
			_mode = _plan.Mode;
			for (int slot = 0; slot < Lives.Length; slot++)
			{
				Lives[slot] = _stock;
				Down[slot] = false;
				RespawnAt[slot] = -1;
			}
			SmashMusicWins = _plan.SmashMusicWins;
			FightMusicSystem.SongBeatsBossMusic = SmashMusicWins;
			// v2.2: Terraria's progression, the mod bosses by their detected progression or (fallback) by life with a coin; nobody
			// dropped (BossRushRunBuilder.Order). The coins come from one seed per run; every placement is logged with its source.
			int tolerance = ModContent.GetInstance<ModesConfig>()?.BossRushLifeTolerancePercent ?? BossRushRunBuilder.DefaultTolerancePercent;
			int seed = Main.rand.Next(int.MaxValue);
			var coin = new Random(seed);
			var decisions = new List<string>();
			List<BossStage> stages = BossRushRunBuilder.Order(_plan.VanillaStages(), _plan.ModdedStages, _plan.IncludeVanilla, tolerance,
				() => coin.Next(2) == 0, decisions);
			Log($"run begins: {_plan}; {BossRushRules.ModeName(_mode)} rules, {_stock} life/lives per player, {_regain} back per boss; {stages.Count} stage(s); " +
			    $"order seed {seed}, life tolerance {tolerance}% (the fallback for mod bosses without a progression)");
			foreach (string d in decisions)
				Log("  " + d);
			BossRushLootGuards.RunBegins();   // br-worms-loot: the world's flags as the run found them
			Director.Begin(stages, Main.GameUpdateCount);
			Execute(Director.Commands);
			string skipKey = NextRoundKeyLabel();   // br-rounds-results round 2
			if (skipKey != null)
				Say($"Boss Rush: press {skipKey} to skip the current round.", chat: false);
		}

		/// <summary>
		/// TerrasmashSystem.EndMatch (the anchor removed, another match, a Terraria death, the world left): cleanup, idempotent.
		/// <paramref name="keepArena"/> (TerrasmashSystem.EndMatchKeepingArena, the pause menu's restart on the same arena): the players stay
		/// where they are, so the long floor is asked to go when nobody stands on it instead of being pulled from under them (Sol review, finding 3).
		/// </summary>
		internal static void OnMatchEnded(string why, bool keepArena = false)
		{
			if (BossFightHere.FloorAtMatchEnd(keepArena) == FloorEnd.WhenFree)
				BossRushFloorWorld.RequestNormal();
			else
				BossRushFloorWorld.RemoveNow(why);
			if (!Director.Running)
				return;
			if (_ending)
				return;   // our own end is already finishing the match
			Director.Cancel(why);
			Execute(Director.Commands);
		}

		/// <summary>The clean-stage rule (MatchEnvironmentSystem.CleanArenas) must leave this NPC: it is the stage's own.</summary>
		internal static bool Protects(NPC n)
			=> Director.Running && n != null && (Director.ProtectsType(n.type) || Director.Owns(KeyOf(n)));

		/// <summary>A Terraria death uses the same delayed KO and collective referee as a native KO.</summary>
		internal static void NoteTerrariaDeath(Player p)
		{
			if (!Director.Running || p == null || p.whoAmI != Main.myPlayer || Down[0])
				return;
			Down[0] = true;
			_terrariaKo = true;
			KnockOuts[0]++;
			Lives[0] = BossRushLives.AfterKo(Lives[0]);
			RespawnAt[0] = Lives[0] > 0 ? (long)Main.GameUpdateCount + RespawnDelayTicks : -1;
			MeleeModes.KnockOutBossRushLocal();
			Say($"P{LocalPort() + 1} went down to a Terraria hit! {LivesText(0)}", chat: false);
		}

		/// <summary>
		/// The carried re-creation after a Terraria death (KnockOutBossRushLocal): slot 0 comes back eliminated until the host's 3 s
		/// respawn (RespawnSlot). Stamina: the stamina KO flag too. Stock (v2.1): the engine's stocks become the lives left, so the
		/// HUD and the referee agree with the host (no stamina flag: Smash rules).
		/// </summary>
		internal static void BeforeCreation()
		{
			if (!Running || !_terrariaKo) return;
			var carry = StaminaMode
				? new MeleeModesNative.MtbSlotCarry { State = MeleeModesNative.StateEliminated, StaminaDead = 1, SubState = 1, SubPercent = 0 }
				: TerrariaKoCarry(Lives[0]);
			int rc = MeleeModesNative.SetSlotCarry(0, ref carry);
			if (rc < 0)
			{
				Director.Fail("the engine cannot carry the Terraria KO");
				Execute(Director.Commands);
			}
		}

		/// <summary>Stock mode's Terraria-death carry for slot 0: eliminated (until RespawnSlot), the lives left as the stocks, 0 %.</summary>
		internal static MeleeModesNative.MtbSlotCarry TerrariaKoCarry(int livesLeft)
			=> new() { Stocks = Math.Clamp(livesLeft, 0, 99), State = MeleeModesNative.StateEliminated, StaminaDead = 0, Percent = 0f, SubState = 1, SubPercent = 0 };

		// ---------------------------------------------------------------- per tick

		/// <summary>Always night while the run keeps the world paused (after the environment saved the real clock; it writes it back at the end).</summary>
		public override void PostUpdateTime()
		{
			if (Main.dedServ || Main.gameMenu || !Director.Running)
				return;
			if (NightRules.MustWriteNight(Director.Running, MatchEnvironmentSystem.PauseWorld, Main.dayTime, Main.time))
			{
				Main.dayTime = false;
				Main.time = NightRules.Midnight;
				if (!_nightSaid)
				{
					_nightSaid = true;
					Log($"always night: the clock is held at midnight (the real clock {MatchEnvironmentSystem.World.Saved} comes back when the match ends)");
				}
			}
		}

		/// <summary>
		/// P1 is out and a partner fights on: the bosses' target (always the local player, KeepNear) is shown on the partner's feet
		/// (BossRushStandIn). Only for one call, that the caller ends with <see cref="EndPlace"/> in its finally: the AI of an NPC the run
		/// owns or its fall through platforms, the AI of one of its projectiles, or a summon. For anybody else (<paramref name="ofRun"/> false) P1's player is where it is.
		/// </summary>
		private static BodyLoan<Player>.Held PlaceFor(bool ofRun)
		{
			BodyLoan<Player>.Held held = default;
			if (!ofRun)
				held = Loan.GoHome();
			else if (!Loan.Away && PartnerPlace(out Player p, out Vector2 place))
				held = Loan.Lend(p, place.X, place.Y);
			EngineDriver.HostBodyLent = Loan.Away;
			return held;
		}

		private static void EndPlace(in BodyLoan<Player>.Held held)
		{
			Loan.End(in held);
			EngineDriver.HostBodyLent = Loan.Away;
		}

		/// <summary>Where P1's player would be with its feet on those of the partner the bosses go for, or false when they go for P1 itself.</summary>
		private static bool PartnerPlace(out Player p, out Vector2 place)
		{
			p = Main.LocalPlayer;
			place = default;
			EngineSession s = EngineDriver.Session;
			if (!LocalOut || Main.netMode != NetmodeID.SinglePlayer || Main.gameMenu || p == null || p.dead || !EngineDriver.Active(p) || s?.Mesh == null)
			{
				StandIn.Clear();
				return false;
			}
			Span<bool> standing = stackalloc bool[MeleeCore.MaxSlots];
			for (int slot = 1; slot < standing.Length; slot++)
				standing[slot] = s.IsHuman(slot) && Lives[slot] > 0 && !Down[slot] && !Combat.DummyBody.Bodyless(in s.OtherStates[slot]);
			int before = StandIn.Slot, partner = BossRushStandIn.Partner(before, standing);
			float fx = 0f, fy = 0f;
			if (partner > 0)
			{
				fx = TileCollision.UnitsToPxX(s.OtherStates[partner].PosX, s.Mesh.OriginPxX);
				fy = TileCollision.UnitsToPxY(s.OtherStates[partner].PosY, s.Mesh.OriginPxY);
			}
			if (!StandIn.Follow(partner, fx, fy, out float x, out float y))
				return false;
			if (StandIn.Slot != before)
				Log($"P1 is out of lives: the bosses go for slot {StandIn.Slot} now");
			place = new Vector2(x - p.width * 0.5f, y - p.height);
			return true;
		}

		public override void PostUpdateNPCs()
		{
			Combat.LocalParticipantRegistry.OwnedBossAi.Clear();   // hotfix-bossrush: never past the NPC update (an extra defense; the AI detour's finally gives it back)
			if (Main.dedServ || Main.gameMenu)
				return;
			long tick = Main.GameUpdateCount;
			if (!Director.Running)
			{
				if (_openMenuAt >= 0 && tick >= _openMenuAt)
				{
					_openMenuAt = -1;
					if (!CssSystem.OpenMenu("boss rush over"))
						Log("the mode menu could not open after the run");
				}
				return;
			}
			if (TerrasmashSystem.Mode != TerrasmashMode.BossRush || !MeleeModes.AnchorActive)
			{
				// The match went away under the run without EndMatch (should not happen): never leave the run's NPCs behind.
				Director.Cancel("the boss rush match is no longer on");
				Execute(Director.Commands);
				return;
			}
			BossRushFloorWorld.Tick();
			BossRushLootGuards.Tick();   // br-worms-loot: a world flag some mod set during the run is put back
			WatchGroundBosses();         // br-worms-loot: a mod boss that turns out to walk or burrow gets the long floor
			DespawnArrivals();
			RememberFamilyLives();
			CountDamageDealt();
			UpdatePlayers(tick, out DirectorInput input);
			input.Tick = tick;
			input.ReadyRunning = CssSystem.ReadyRunning;   // br-rounds-results: no boss while Melee's Ready is on; it comes with GO!
			FindForeignBoss(out input.ForeignBossAlive, out input.ForeignBossName);
			Director.Step(in input, Alive);
			Execute(Director.Commands);
			// br-rounds-results round 2 (review finding C): between the boss's death and the next GO! nothing hostile may still be in
			// the air (the fighters could be hit during the 2.5 s pause): the leftovers go every tick of those phases, not only at BeginRound
			if (Director.Phase == DirectorPhase.Prepare || Director.Phase == DirectorPhase.Countdown)
				_projectilesCleared += ClearHostileProjectiles();
		}

		/// <summary>KOs, lives and the 3 s respawn (R07) of every human participant; the referee's counts for the director.</summary>
		private static void UpdatePlayers(long tick, out DirectorInput input)
		{
			input = default;
			EngineSession s = EngineDriver.Session;
			Player p = Main.LocalPlayer;
			if (EngineDriver.GaveUp)
			{
				// One automatic try per explicit request. An end screen cancels it. A try whose fighter
				// already existed leaves the notice; Start, the anchor or a rematch may ask again.
				if (EngineReenter.RefereeMayRequest(EngineDriver.GaveUp, string.IsNullOrEmpty(EngineDriver.ScreenNotice),
						EngineDriver.ReentryAttemptSpent, MeleeModes.EndScreenCancelled)
					&& !UI.Results.ResultsSystem.SafeEndOwnsRun)
					MeleeModes.RequestCarriedReentry(EngineReenter.RecreatePath.BossRushReferee);
				return;
			}
			bool ready = s != null && s.Ready && s.HasFighter && EngineDriver.Active(p) && MeleeModesNative.TryBind()
			             && !ResultsSystemFrozen() && !CssMatchStart.InputLocked;
			if (!ready)
				return;
			if (!Referee.TryCount(out int participants, out int standing))
				return;
			input.PlayersKnown = true;
			input.Participants = participants;
			input.Standing = standing;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!IsHumanSlot(s, slot))
					continue;
				if (!TryStanding(slot, out SlotStanding st, out int engineStocks))
					continue;
				bool dead = st.Down;
				bool terrariaWindow = slot == 0 && _terrariaKo;   // the Terraria KO until the host's respawn (the engine may still read the slot alive)
				if (!dead && Down[slot] && (Lives[slot] == 0 || RespawnAt[slot] >= 0 || terrariaWindow))
					input.Standing = Math.Max(0, input.Standing - 1);
				if (dead && !Down[slot])
				{
					Down[slot] = true;
					KnockOuts[slot]++;
					// Stock mode: the engine already took the stock (the lives are its stocks); the min() covers either order of the two reads.
					Lives[slot] = StaminaMode ? BossRushLives.AfterKo(Lives[slot]) : Math.Min(BossRushLives.AfterKo(Lives[slot]), BossRushLives.LivesFromStocks(engineStocks));
					int port = slot == 0 ? LocalPort() : CpuDummies.PortOfSlot(slot);
					if (Lives[slot] > 0 && StaminaMode)
					{
						RespawnAt[slot] = tick + RespawnDelayTicks;
						Say($"P{port + 1} is down! {LivesText(slot)}, back in {RespawnDelayTicks / 60} s.", chat: false);
					}
					else if (Lives[slot] > 0)
					{
						RespawnAt[slot] = -1;   // Stock mode: Melee's own respawn platform brings the fighter back
						Say($"P{port + 1} is down! {LivesText(slot)}.", chat: false);
					}
					else
					{
						RespawnAt[slot] = -1;
						Say($"P{port + 1} is out of lives!", chat: false);
					}
					Log($"slot {slot} KO'd ({st}): {Lives[slot]} life/lives left");
				}
				else if (!dead && Down[slot] && Lives[slot] > 0 && RespawnAt[slot] < 0 && !terrariaWindow)
				{
					Down[slot] = false;
					RespawnAt[slot] = -1;
				}
				if (!StaminaMode && !dead && !Down[slot] && !terrariaWindow)
					Lives[slot] = BossRushLives.LivesFromStocks(engineStocks);   // Stock mode: the engine's count is the truth while the fighter stands
				// br-rounds-results round 3 (review finding 2): while a new round is coming (the boss was just beaten / skipped, or the next
				// one is in its pause) its BeginRound brings this fighter back; a 3 s timer that comes due before it (a KO during the settle
				// time re-arms it) waits, so the fighter does not respawn twice. BeginRound clears it, or gives it back if it cannot reset.
				if (Down[slot] && RespawnAt[slot] >= 0 && tick >= RespawnAt[slot] && !Director.NewRoundComing)
				{
					RespawnAt[slot] = -1;
					RespawnSlot(slot, p);
				}
				if (Down[slot] && Lives[slot] > 0)
					input.AnyoneCanRespawn = true;
			}
		}

		/// <summary>
		/// A boss defeated: every human regains the rules' lives (never above the stock); a player out of lives comes back in 3 s.
		/// Stock mode (v2.1): the lives are the engine's stocks, which only a carried re-creation can change (mtb_set_slot_carry), so
		/// MeleeModes.BossRushRegainStocks adds them to the kept life and asks for one; an eliminated slot stays eliminated in the
		/// carry and the host's respawn (RespawnSlot, 3 s) brings it back, as in Stamina.
		/// </summary>
		private static void RegainLives()
		{
			if (_regain <= 0)
				return;
			EngineSession s = EngineDriver.Session;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!HumanInRun(s, slot))
					continue;
				int before = Lives[slot];
				Lives[slot] = BossRushLives.AfterBossDefeated(before, _stock, _regain);
				if (BossRushLives.RegainRevives(before, Lives[slot]) && Down[slot] && RespawnAt[slot] < 0)
					RespawnAt[slot] = Main.GameUpdateCount + RespawnDelayTicks;
			}
			if (!StaminaMode)
			{
				int n = MeleeModes.BossRushRegainStocks(_regain, _stock);
				Log($"stock mode: {n} slot(s) get their stocks back through a carried re-creation");
			}
			Say($"Lives back: +{_regain} (up to {_stock}).", chat: false);
		}

		private static bool ResultsSystemFrozen() => UI.Results.ResultsSystem.Frozen;

		private static bool IsHumanSlot(EngineSession s, int slot) => slot == 0 || s.IsHuman(slot);

		/// <summary>
		/// A human still in this run (CpuDummyRules.HumanInRun). The engine may not hold its fighter: a player with no life left is
		/// not created again, and a give-up forgets every fighter. Lives still decides who comes back.
		/// </summary>
		private static bool HumanInRun(EngineSession s, int slot)
		{
			TerrasmashMatchPlan plan = _matchPlan;
			bool[] cpu = null;
			if (plan != null)
			{
				cpu = new bool[TerrasmashMatchPlan.PortCount];
				for (int i = 0; i < cpu.Length; i++)
					cpu[i] = plan.Kinds[i] == Multiplayer.PortKind.Cpu;
			}
			return CpuDummyRules.HumanInRun(slot, s != null && s.IsHuman(slot), cpu, plan?.CharKinds, plan?.Port0IsTerrarian ?? false);
		}

		/// <summary>The slot's standing under the run's mode (BossRushLives.Read) and the engine's stocks; false when the engine cannot say.</summary>
		private static bool TryStanding(int slot, out SlotStanding st, out int stocks)
		{
			st = default;
			stocks = 0;
			if (MeleeModesNative.ReadSlotMatch(slot, out var m) < 0)
				return false;
			stocks = m.StocksLeft;
			st = BossRushLives.Read(_mode, m.PlayerState, m.StaminaDead != 0, m.StocksLeft);
			return true;
		}

		/// <summary>
		/// The fighter comes back on the arena's respawn point of its port (Final Destination's map_head joints 4..7, Big
		/// Battlefield's published points, or that joint's height above the terrain), on the engine's respawn platform
		/// (mtb_respawn_percent: the KO's cleanup, Rebirth, the damage at 0). A blast-zone KO under stamina rules took the slot's one
		/// stock, so BossRushComeback gives the slot a new fighter first. If the engine refuses, this slot is out: a fresh match would
		/// revive other eliminated/waiting players.
		/// </summary>
		private static void RespawnSlot(int slot, Player p)
		{
			EngineSession s = EngineDriver.Session;
			if (s?.Mesh == null || !MeleeModesNative.HasRespawnPercent)
			{
				Lives[slot] = 0;
				return;
			}
			// Built Big Battlefield: its own respawn point (the dump's row at y 87.5). Built Final Destination: map_head joints
			// 4..7 at y 45, not the spawn point plus 8 tiles. Terrain: that joint's X, 45 u above the ground under it.
			bool built = FinalDestinationWorld.Current != null;
			FinalDestinationShape arena = FinalDestinationWorld.ShapeFor(MeleeModes.AnchorStage);
			int port = Math.Clamp(slot == 0 ? LocalPort() : CpuDummies.PortOfSlot(slot), 0, arena.Spawns.Length - 1);
			Vector2 o = MeleeModes.AnchorOriginPx;
			var (sx, sy) = SpawnHeight.StageRespawn(built, arena.Respawns, port, o.X, o.Y, built ? null : new TerrasmashWorld());
			float px = o.X + sx * MeleeUnits.ToPixels;
			float py = o.Y - sy * MeleeUnits.ToPixels;
			float ux = TileCollision.PxToUnitsX(px, s.Mesh.OriginPxX), uy = TileCollision.PxToUnitsY(py, s.Mesh.OriginPxY);
			float facing = CssStart.FacingAlone(sx);
			int rc = BossRushComeback.Respawn(slot, ux, uy, facing);
			Log($"respawn slot {slot} (port {port}) at ({ux:F2}, {uy:F2}) u: {MeleeModesNative.Describe(rc)}");
			if (rc >= 0)
			{
				if (slot > 0)
					CpuDummySystem.ForgetOut(slot);   // a blast-zone KO had left the referee's sticky "out" on it
				// Down[slot] clears when the engine reports the slot alive again (UpdatePlayers): never here, so the dead read of
				// the tick before the respawn's step cannot count as a second KO.
				Camera.MeleeCameraSystem.CutForDiscontinuity();
				if (slot == 0 && p != null)
				{
					_terrariaKo = false;
					EngineDriver.SyncLocalRespawn(p);
					p.immune = true;
					p.immuneTime = 120;
				}
				return;
			}
			// Nothing can bring this fighter back: it is out (otherwise the run could wait for a respawn that never comes).
			Lives[slot] = 0;
			Say($"P{port + 1} cannot come back: out.");
			Log($"slot {slot}: respawn refused; the slot is out of lives");
		}

		private static int LocalPort()
		{
			TerrasmashMatchPlan plan = _matchPlan;
			if (plan == null)
				return 0;
			var cpu = new bool[TerrasmashMatchPlan.PortCount];
			for (int i = 0; i < cpu.Length; i++)
				cpu[i] = plan.Kinds[i] == Multiplayer.PortKind.Cpu;
			return Math.Max(0, CpuDummyRules.LocalPort(cpu, plan.CharKinds, plan.Port0IsTerrarian));
		}

		private static string LivesText(int slot) => Lives[slot] == 1 ? "1 life left" : $"{Lives[slot]} lives left";

		/// <summary>A boss-like NPC the run does not own, alive anywhere (the director waits for it, never touches it).</summary>
		private static void FindForeignBoss(out bool alive, out string name)
		{
			alive = false;
			name = null;
			for (int i = 0; i < Main.maxNPCs; i++)
			{
				NPC n = Main.npc[i];
				if (n == null || !n.active)
					continue;
				if (!ArenaCleanup.IsBossLike(MatchEnvironmentSystem.Facts(n)))
					continue;
				if (Director.Owns(KeyOf(n)) || Director.ProtectsType(n.type))
					continue;
				alive = true;
				name = n.FullName;
				return;
			}
		}

		// ---------------------------------------------------------------- NPC identity (BossRushNpc reports through these)

		private static NpcKey KeyOf(NPC n) => new(n.whoAmI, Instances.GetValue(n, _ => new InstanceBox { Id = ++_nextInstance }).Id);

		/// <summary>The same NPC instance is still active at its index (a recycled slot answers false).</summary>
		private static bool Alive(NpcKey key)
			=> Owned.TryGetValue(key, out NPC n) && key.Index >= 0 && key.Index < Main.maxNPCs && ReferenceEquals(Main.npc[key.Index], n) && n.active;

		/// <summary>The run owns this NPC (the flee guard asks after every AI).</summary>
		internal static bool Owns(NPC n) => Director.Running && n != null && Director.Owns(KeyOf(n));

		internal static void NoteSpawn(NPC n, IEntitySource source)
		{
			if (!Director.Running || n == null)
				return;
			SpawnProvenance prov = SpawnProvenance.Other;
			if (_summonWindow && source is EntitySource_BossSpawn)
				prov = SpawnProvenance.OurSummon;
			else if (source is EntitySource_Parent parent && parent.Entity is NPC parentNpc && Director.Owns(KeyOf(parentNpc)))
				prov = SpawnProvenance.ChildOfTracked;
			NpcKey key = KeyOf(n);
			Director.NoteSpawn(key, n.type, prov);
			if (!Director.Owns(key))
				return;
			Owned[key] = n;
			// R2/R3/R4 (layer D): after the family went without dying, each core and part that appears again (our summon, or
			// spawned by one of ours: segments, hands, clones) is judged against the fight as it was (FamilyLifeMemory): the first N
			// arrivals of a type are its N survivors and get their progress; an arrival beyond N stands for a destroyed member: a core
			// comes back with 1 HP (it must still die for the win), a part stays dead (despawned next tick, no loot). A type never
			// seen alive: its fresh stats. Only inside the restart's window: a clone that spawns later in the fight is a new spawn.
			NpcRole role = Director.CurrentStage?.RoleOf(n.type) ?? NpcRole.Minion;
			if (role == NpcRole.Minion || !_memory.Judging(Main.GameUpdateCount, Director.Retries))
				return;
			FamilyLifeMemory.Verdict v = _memory.Arrive(n.type, n.lifeMax, role == NpcRole.Core);
			if (!v.Known)
				return;
			switch (v.Fate)
			{
				case BossFleeRules.ArrivalFate.Restored:
					n.life = v.Life;
					n.netUpdate = true;
					Log($"re-summon of type {n.type} ({role}, retry {Director.Retries}, arrival {v.ArrivalIndex + 1} of {v.Alive} alive at the flight): life {v.Life} / {n.lifeMax} ({(v.Alive == 1 ? "exact" : $"the fraction of {v.Alive} of this type: {v.SumLife}/{v.SumMax}")})");
					break;
				case BossFleeRules.ArrivalFate.AsGoodAsDead:
					n.life = v.Life;
					n.netUpdate = true;
					Log($"re-summon of type {n.type} (core, retry {Director.Retries}, arrival {v.ArrivalIndex + 1} beyond the {v.Alive} alive at the flight): it had died: {v.Life} HP");
					break;
				default:
					_despawnOnArrival.Add(key);
					Log($"re-summon of type {n.type} (part, retry {Director.Retries}, arrival {v.ArrivalIndex + 1} beyond the {v.Alive} alive at the flight): it had been destroyed: it stays dead");
					break;
			}
		}

		/// <summary>R4: the re-summoned parts that stand for destroyed ones leave now (vanilla's far despawn: no loot, no kill count).</summary>
		private static void DespawnArrivals()
		{
			if (_despawnOnArrival.Count == 0)
				return;
			foreach (NpcKey key in _despawnOnArrival)
				Despawn(key);
			_despawnOnArrival.Clear();
		}

		/// <summary>
		/// Every tick: layer D's memory sees the family the run owns (FamilyLifeMemory): per type, how many cores and parts are alive
		/// and their lives. A destroyed member stops counting at once and a type with nobody alive counts zero; a tick in which a
		/// flight is under way (every core gone without a death) is not recorded; from a restart until the family is back (Active
		/// again) observation waits; during grace only pending arrivals are protected. Arrived members keep their current damage and deaths.
		/// </summary>
		private static void RememberFamilyLives()
		{
			BossStage stage = Director.CurrentStage;
			if (stage == null || !_memory.Observing(Main.GameUpdateCount, Director.Retries, Director.Phase == DirectorPhase.Active))
				return;
			_memory.BeginObservation();
			foreach (KeyValuePair<NpcKey, NPC> kv in Owned)
			{
				NPC n = kv.Value;
				if (n == null)
					continue;
				NpcRole role = Director.RoleOf(kv.Key, n.type);   // round 3: a core that changed shape is still a core
				_memory.Add(n.type, role == NpcRole.Core, role == NpcRole.Minion, n.active, Director.Killed(kv.Key), n.life, n.lifeMax, kv.Key);
			}
			_memory.EndObservation();
		}

		/// <summary>
		/// R2/R3 (review R1 finding 3, review R2 findings 1-2), before the AI of every NPC the run owns: layer B, a valid target
		/// (the local player, active and never dead in a run); layer C for a CORE: the real distance to its target, both axes, in
		/// that AI's own metric (BossFleeRules.ExitRuleFor); past the exit minus the margin the family is brought back toward the
		/// target, to a spot whose hitbox is free of solid tiles (Collision.SolidCollision on the NPC's real size, walking back
		/// toward the target), every NPC of the stage by the same offset in the same tick; no free spot = no relocation.
		/// </summary>
		internal static void KeepNear(NPC n)
		{
			if (n == null || Main.netMode != NetmodeID.SinglePlayer)
				return;
			Player local = Main.LocalPlayer;
			bool valid = n.target >= 0 && n.target < Main.maxPlayers && BossFleeRules.TargetIsValid(n.target, Main.player[n.target].active, Main.player[n.target].dead);
			if (!valid && local != null && local.active && !local.dead)
				n.target = Main.myPlayer;
			if (n.target < 0 || n.target >= Main.maxPlayers || Director.RoleOf(KeyOf(n), n.type) != NpcRole.Core)   // round 3: a core that changed shape keeps its leash
				return;
			if (_familyMovedTick == Main.GameUpdateCount)
				return;   // the family already moved this tick
			Player target = Main.player[n.target];
			BossFleeRules.ExitRule rule = BossFleeRules.ExitRuleFor(n.type);
			Vector2 c = n.Center, t = target.Center;
			if (!BossFleeRules.NeedsPullBack(c.X, c.Y, t.X, t.Y, in rule))
				return;
			// R4 (review R3, finding 1): the family's boxes (every NPC the run owns); the move is allowed only where EVERY member's box
			// is free of solid tiles at its destination (BossFleeRules.TryRelocateFamily), never just the core's
			_familyBoxes.Clear();
			_familyMembers.Clear();
			foreach (KeyValuePair<NpcKey, NPC> kv in Owned)
			{
				NPC member = kv.Value;
				if (member == null || !member.active)
					continue;
				_familyMembers.Add(member);
				_familyBoxes.Add(new BossFleeRules.Box(member.position.X, member.position.Y, Math.Max(1, member.width), Math.Max(1, member.height)));
			}
			static bool BoxFree(BossFleeRules.Box b) => !Collision.SolidCollision(new Vector2(b.X, b.Y), (int)b.W, (int)b.H);
			if (!BossFleeRules.TryRelocateFamily(_familyBoxes, c.X, c.Y, t.X, t.Y, in rule, BoxFree, out float offX, out float offY))
			{
				if (n.whoAmI >= 0 && n.whoAmI < _pullBackSaid.Length && Main.GameUpdateCount - _pullBackSaid[n.whoAmI] >= 60)
				{
					_pullBackSaid[n.whoAmI] = Main.GameUpdateCount;
					Log($"leash: {n.TypeName} (type {n.type}) is {BossFleeRules.Distance(rule.Metric, t.X, t.Y, c.X, c.Y):F0} px from its target ({rule}) but no spot toward it keeps every one of its {_familyBoxes.Count} boxes out of solid tiles: not relocated (layers A, B and D remain)");
				}
				return;
			}
			var offset = new Vector2(offX, offY);
			int moved = 0;
			foreach (NPC member in _familyMembers)
			{
				member.position += offset;
				member.netUpdate = true;
				moved++;
			}
			_familyMovedTick = Main.GameUpdateCount;
			if (n.whoAmI >= 0 && n.whoAmI < _pullBackSaid.Length && Main.GameUpdateCount - _pullBackSaid[n.whoAmI] >= 60)
			{
				_pullBackSaid[n.whoAmI] = Main.GameUpdateCount;
				Log($"leash: {n.TypeName} (type {n.type}) was {BossFleeRules.Distance(rule.Metric, t.X, t.Y, c.X, c.Y):F0} px from its target ({rule}): the family ({moved} NPC) moved by ({offset.X:F0}, {offset.Y:F0}) to a free spot");
			}
		}

		/// <summary>
		/// hotfix-bossrush (item 1), before the AI of an NPC the run owns: Skeletron's / Skeletron Prime's leave state (ai[1] = 3,
		/// never reset by vanilla) is cleared once the target is valid and inside their axis limit (BossFleeRules.ClearsStickyLeave).
		/// </summary>
		internal static void ClearStickyLeave(NPC n)
		{
			if (n == null || (n.aiStyle != BossFleeRules.SkeletronAiStyle && n.aiStyle != BossFleeRules.PrimeAiStyle))
				return;
			bool valid = n.target >= 0 && n.target < Main.maxPlayers && BossFleeRules.TargetIsValid(n.target, Main.player[n.target].active, Main.player[n.target].dead);
			float axis = valid ? BossFleeRules.Distance(BossFleeRules.DistanceMetric.Chebyshev, Main.player[n.target].position.X, Main.player[n.target].position.Y, n.position.X, n.position.Y) : float.NaN;
			if (!BossFleeRules.ClearsStickyLeave(n.aiStyle, n.ai[1], valid, axis))
				return;
			n.ai[1] = 0f;
			n.netUpdate = true;
			if (SayLeave(n))
				Log($"{n.TypeName} (type {n.type}): its leave state (ai[1] = 3) is cleared, the target is back {axis:F0} px away: it fights again");
		}

		/// <summary>
		/// hotfix-bossrush (item 1; R2, review R1 finding 2), after the AI of an NPC the run owns: King Slime's leave teleport (to the
		/// world's bottom-right corner, BossFleeRules.IsLeaveTeleport) lands in the arena instead, on a spot of the arena's floor where
		/// its box at full size is free of solid tiles and of every live player's box (BossFleeRules.TryFindLanding); no such spot
		/// (or no arena): the jump is given up and King Slime stays where it is. Its normal teleport (a spot near the player) is never
		/// touched.
		/// </summary>
		internal static void RedirectLeaveTeleport(NPC n)
		{
			if (n == null || n.aiStyle != BossFleeRules.KingSlimeAiStyle)
				return;
			if (!BossFleeRules.IsLeaveTeleport(n.ai[1], n.localAI[1], n.localAI[2], Main.maxTilesX * 16f, Main.maxTilesY * 16f))
				return;
			if (!TryRescueLanding(n, out Vector2 to))
			{
				CancelRescue(n, "no free spot of the arena for it (solid tiles or players everywhere, or no arena)");
				return;
			}
			n.localAI[1] = to.X;
			n.localAI[2] = to.Y;
			n.netUpdate = true;
			_rescue[n.whoAmI] = (KeyOf(n), 0);
			if (SayLeave(n))
				Log($"{n.TypeName} (type {n.type}) armed its leave teleport to the world's corner: it lands at ({to.X:F0}, {to.Y:F0}) px in the arena instead, clear of the players");
		}

		/// <summary>
		/// hotfix-bossrush R2 (review R1 finding 2), before King Slime's AI while the rescue jump this run armed is on (it jumps when
		/// its AI counts ai[0] to 60): the landing is checked again, as the players move during the shrink. Still free: kept; else
		/// another free landing; none: the jump waits (BossFleeRules.HeldAi0) for at most RescueHoldTicks, then it is given up.
		/// </summary>
		internal static void GuardRescueJump(NPC n)
		{
			if (n == null || n.aiStyle != BossFleeRules.KingSlimeAiStyle || !_rescue.TryGetValue(n.whoAmI, out var r))
				return;
			if (!r.Key.Equals(KeyOf(n)) || n.ai[1] != 5f)
			{
				_rescue.Remove(n.whoAmI);
				return;
			}
			bool free = RescueLandingFree(n, n.localAI[1], n.localAI[2]);
			Vector2 other = default;
			bool found = !free && TryRescueLanding(n, out other);
			switch (BossFleeRules.RescueBeforeAi(free, found, r.Held))
			{
				case BossFleeRules.RescueAction.Retarget:
					n.localAI[1] = other.X;
					n.localAI[2] = other.Y;
					n.netUpdate = true;
					break;
				case BossFleeRules.RescueAction.Hold:
					n.ai[0] = BossFleeRules.HeldAi0(n.ai[0]);
					_rescue[n.whoAmI] = (r.Key, r.Held + 1);
					break;
				case BossFleeRules.RescueAction.Cancel:
					CancelRescue(n, $"no free spot of the arena for {BossFleeRules.RescueHoldTicks / 60} s");
					break;
			}
		}

		/// <summary>The jump is given up: King Slime goes back to its hops where it is (ai[0] and ai[1] at 0, as its own AI does when its timer runs low).</summary>
		private static void CancelRescue(NPC n, string why)
		{
			n.ai[1] = 0f;
			n.ai[0] = 0f;
			n.netUpdate = true;
			_rescue.Remove(n.whoAmI);
			if (SayLeave(n))
				Log($"{n.TypeName} (type {n.type}): its leave teleport is given up ({why}): it stays where it is");
		}

		/// <summary>The live players' boxes (active and not dead: P1, and the participant registry's local fighters when it lends them).</summary>
		private static List<BossFleeRules.Box> PlayerBoxes()
		{
			var boxes = new List<BossFleeRules.Box>();
			for (int i = 0; i < Main.maxPlayers; i++)
			{
				Player p = Main.player[i];
				if (p != null && p.active && !p.dead)
					boxes.Add(new BossFleeRules.Box(p.position.X, p.position.Y, p.width, p.height));
			}
			return boxes;
		}

		private static bool BoxFreeOfSolids(BossFleeRules.Box b) => !Collision.SolidCollision(new Vector2(b.X, b.Y), (int)Math.Ceiling(b.W), (int)Math.Ceiling(b.H));

		/// <summary>King Slime's box on landing at this Bottom (its full size) touches no solid tile and no live player.</summary>
		private static bool RescueLandingFree(NPC n, float bottomX, float bottomY)
		{
			if (!float.IsFinite(bottomX) || !float.IsFinite(bottomY))
				return false;
			var (w, h) = BossFleeRules.KingSlimeFullSize(n.life, n.lifeMax, Main.getGoodWorld);
			BossFleeRules.Box box = BossFleeRules.LandingBox(bottomX, bottomY, w, h);
			return BossFleeRules.LandingClear(in box, PlayerBoxes(), BossFleeRules.LandingPlayerMarginPx) && BoxFreeOfSolids(box);
		}

		/// <summary>
		/// A free landing on the arena's floor (BossFleeRules.TryFindLanding): along the extended floor when it stands (else Final
		/// Destination's deck), never past the blast zones, each column on its own ground (the top of the first solid tile with an
		/// open cell above it, 12 rows around the deck).
		/// </summary>
		private static bool TryRescueLanding(NPC n, out Vector2 to)
		{
			to = default;
			if (!MeleeModes.AnchorActive)
				return false;
			Vector2 o = MeleeModes.AnchorOriginPx;
			var (w, h) = BossFleeRules.KingSlimeFullSize(n.life, n.lifeMax, Main.getGoodWorld);
			// big-battlefield: the anchor's stage's blast zone (Big Battlefield +-290.33 u) and the standing stage's deck (FinalDestinationWorld.Shape)
			float blastHalf = FinalDestinationWorld.ShapeFor(MeleeModes.AnchorStage).BlastUnits.Right * MeleeUnits.ToPixels;
			var floor = BossRushFloorWorld.Current;
			float floorHalf = floor != null ? (floor.Right - floor.Left + 1) * 8f
				: FinalDestinationWorld.Current != null ? FinalDestinationWorld.Shape.DeckWidthTiles * 8f : blastHalf;
			float half = Math.Min(floorHalf, blastHalf) - w * 0.5f;
			int deckRow = (int)Math.Floor(o.Y / 16f);
			float Surface(float x)
			{
				int cx = (int)Math.Floor(x / 16f);
				for (int row = deckRow - 12; row <= deckRow + 12; row++)
					if (WorldGen.InWorld(cx, row, 2) && WorldGen.SolidTile(cx, row) && !WorldGen.SolidTile(cx, row - 1))
						return row * 16f;
				return float.NaN;
			}
			if (!BossFleeRules.TryFindLanding(o.X, half, BossFleeRules.LandingStepPx, w, h, PlayerBoxes(), BossFleeRules.LandingPlayerMarginPx, Surface, BoxFreeOfSolids, out float bx, out float by))
				return false;
			to = new Vector2(bx, by);
			return true;
		}

		private static bool SayLeave(NPC n)
		{
			if (n.whoAmI < 0 || n.whoAmI >= _leaveSaid.Length || Main.GameUpdateCount - _leaveSaid[n.whoAmI] < 60)
				return false;
			_leaveSaid[n.whoAmI] = Main.GameUpdateCount;
			return true;
		}

		internal static void NoteKill(NPC n)
		{
			if (Director.Running && n != null)
			{
				NpcKey key = KeyOf(n);
				if (Director.Owns(key))
					Damage.Killed(key);   // br-rounds-results: the blow that killed it took the life it had left
				Director.NoteKill(key);   // the memory needs no kill flag: a destroyed member simply stops counting as alive
			}
		}

		// ---------------------------------------------------------------- the numbers of the final results (br-rounds-results)

		private static void ClearRunNumbers()
		{
			Array.Clear(KnockOuts, 0, KnockOuts.Length);
			Array.Clear(RespawnCancelled, 0, RespawnCancelled.Length);
			_projectilesCleared = 0;
			Damage.Clear();
		}

		/// <summary>
		/// Every tick: the life the owned NPCs lost since the last tick is the damage the players dealt (a rise, a regeneration or a
		/// heal, counts nothing). The blow that kills is added by <see cref="NoteKill"/> from the life seen the tick before.
		/// </summary>
		private static void CountDamageDealt()
		{
			foreach (KeyValuePair<NpcKey, NPC> kv in Owned)
			{
				NPC n = kv.Value;
				if (n != null && n.active)
				{
					Damage.Observe(kv.Key, n.life);
					Director.NoteLife(kv.Key, n.life, n.lifeMax);   // br-rounds-results round 2: what tells a death from a flight when it vanishes
				}
			}
		}

		/// <summary>The run's numbers for the results screen (<see cref="UI.Results.BossRushSummary"/>): from the director's records and this class's counters.</summary>
		private static UI.Results.BossRushSummary BuildSummary(RunOutcome outcome, string why)
		{
			var sum = new UI.Results.BossRushSummary
			{
				Won = outcome == RunOutcome.Won, Why = why, BossesBeaten = Director.StagesWon, BossesTotal = Director.Stages.Count,
				ModeName = BossRushRules.ModeName(_mode), DamageDealt = Damage.Total,
			};
			foreach (int ko in KnockOuts)
				sum.KnockOuts += ko;
			sum.Skipped = Director.StagesSkipped;
			sum.Gone = Director.StagesVanished;
			foreach (StageRecord r in Director.Records)
			{
				if (!(r.Started || r.Result != StageEnd.None))   // a boss the run never met (and the player did not skip) is not listed
					continue;
				UI.Results.BossRushRowEnd end = r.Result switch
				{
					StageEnd.Won => UI.Results.BossRushRowEnd.Beaten,
					StageEnd.Skipped => UI.Results.BossRushRowEnd.Skipped,
					StageEnd.Vanished => UI.Results.BossRushRowEnd.Vanished,
					_ => UI.Results.BossRushRowEnd.Lost,
				};
				sum.Stages.Add(new UI.Results.BossRushStageRow(r.Name, end, r.Started, r.Ticks));
			}
			if (!sum.Won && Director.Records.Count > 0)
			{
				StageRecord last = Director.Records[Director.Records.Count - 1];
				if (last.Started && last.Result == StageEnd.None)
					sum.DefeatedBy = last.Name;
			}
			return sum;
		}

		/// <summary>ResultsSystem.FinishNow, the final results are over and the match is cleaned up: the Boss Rush menu comes back in a moment.</summary>
		internal static void OpenMenuAfterResults() => _openMenuAt = Main.GameUpdateCount + MenuAfterResultsTicks;

		/// <summary>SetDefaults on an NPC object the run owns = NPC.Transform (a worm segment becoming a head): same key, new type.</summary>
		internal static void NoteDefaults(NPC n)
		{
			if (!Director.Running || n == null || !Instances.TryGetValue(n, out InstanceBox box))
				return;
			var key = new NpcKey(n.whoAmI, box.Id);
			if (Director.Owns(key))
				Director.NoteTransform(key, n.type);
		}

		// ---------------------------------------------------------------- the director's commands

		private static void Execute(IReadOnlyList<DirectorCommand> commands)
		{
			if (commands == null || commands.Count == 0)
				return;
			var list = new List<DirectorCommand>(commands);   // the director clears its list on the next call
			foreach (DirectorCommand c in list)
			{
				switch (c.Kind)
				{
					case CommandKind.StageBegin:
						BossRushLootGuards.StageBegins(Director.CurrentStage);   // br-worms-loot: the finished stage's unadopted leftovers go
						_floorForcedStage = -1;
						Owned.Clear();
						Damage.ForgetNpcs();
						_projectilesCleared = 0;
						_despawnOnArrival.Clear();
						_memory.StageBegin(Director.Retries);   // a new stage: no progress to carry; a restart after a flight keeps the memory and counts its arrivals from zero (layer D)
						StageFloor(c.StageIndex);
						break;
					case CommandKind.Summon:
						BodyLoan<Player>.Held place = PlaceFor(ofRun: true);   // around the partner the boss will go for
						try { Summon(c.StageIndex); }
						finally { EndPlace(in place); }
						break;
					case CommandKind.SummonNearAnchor:
						BodyLoan<Player>.Held near = PlaceFor(ofRun: true);   // the free point it looks for is off the partner too
						try { SummonNearAnchor(c.Type); }
						finally { EndPlace(in near); }
						break;
					case CommandKind.Despawn:
						Despawn(c.Key);
						break;
					case CommandKind.Notice:
						Say(c.Text, chat: false);   // stage name, GAME OVER, defeated, skipped: the round and the results. A stop is said by FinishMatch.
						break;
					case CommandKind.StageWon:
						RegainLives();
						CancelRespawnsBeforeNextRound();
						break;
					case CommandKind.StageSkipped:
						StageLeftWithoutWin(c.Text);
						break;
					case CommandKind.BeginRound:
						BeginRound(c.StageIndex);
						break;
					case CommandKind.RunEnded:
						RunEnded(c.Text);
						break;
				}
			}
		}

		/// <summary>
		/// br-rounds-results, between two bosses (the director's BeginRound, after the stage's notice and pause): every human with a life
		/// left starts the round fresh on the stage, like the start of the run, and Melee's "Ready / GO!" plays; the next boss is
		/// summoned when GO! comes (the director waits for the end of Ready).
		/// The lives are the run's rule, untouched here: they were regained when the last boss died (RegainLives: Regain All refills them,
		/// a number adds that many, never above Lives) and are neither refilled nor taken away now. Stock mode: the carried re-creation
		/// (MeleeModes.BossRushNewRound) keeps the engine's stocks and zeroes the percent, puts the fighter alive on Final Destination's
		/// spawn point. Stamina mode: the same carry zeroes the damage, so the 150 HP are full again, one life as always (the lives are
		/// the host's). A player with no life left stays out. Without a snapshot or a carry-capable engine nothing is reset (logged):
		/// the countdown still plays, and the lives are never touched.
		/// </summary>
		private static void BeginRound(int stageIndex)
		{
			EngineSession s = EngineDriver.Session;
			Player p = Main.LocalPlayer;
			bool dead = EngineDriver.GaveUp;
			bool engine = s != null && s.Ready && s.HasFighter && !dead && p != null && (EngineDriver.Active(p) || EngineDriver.LocalHeld) && MeleeModes.AnchorActive;
			bool reopen = dead && p != null && MeleeModes.AnchorActive;
			int reset = 0;
			if (engine || reopen)
			{
				reset = MeleeModes.BossRushNewRound(slot => Lives[slot] > 0 && HumanInRun(s, slot));
				if (reopen && reset == 0)
					MeleeModes.RequestCarriedReentry(EngineReenter.RecreatePath.BossRushNewRound);
				if (reset > 0)
				{
					MovePlayerToSpawn(p);
					CpuDummies.NextCreationAtSpawnPoints = true;   // the other humans go back to their spawn points in the same creation
					for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
					{
						if (Lives[slot] <= 0 || !HumanInRun(s, slot))
							continue;
						RespawnAt[slot] = -1;   // the 3 s respawn of the old round (Stamina) must not fire during Ready; Down clears when the engine reports the fighter alive
						RespawnCancelled[slot] = false;
						// review finding B: a human of P2..P4 that was out earlier in a Stamina run must be created again with the round (the referee's
						// sticky "out" bit would make CpuDummies.ForCreation skip it); it has lives, so it plays
						if (slot > 0)
							CpuDummySystem.ForgetOut(slot);
					}
					if (Lives[0] > 0)
						_terrariaKo = false;
				}
			}
			if (reset == 0)
			{
				// nothing could be reset (no snapshot, no carry, no engine): a respawn this method cancelled when the boss died is given back now
				for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
					if (RespawnCancelled[slot] && Down[slot] && Lives[slot] > 0 && RespawnAt[slot] < 0)
						RespawnAt[slot] = Main.GameUpdateCount;
				Array.Clear(RespawnCancelled, 0, RespawnCancelled.Length);
			}
			int projectiles = _projectilesCleared + ClearHostileProjectiles();
			_projectilesCleared = 0;
			bool countdown = CssSystem.BeginRoundCountdown();
			Log($"round {stageIndex + 1} begins: {reset} slot(s) reset ({(reset > 0 ? "alive, 0 damage, a carried re-creation on the stage's spawn points" : reopen ? "engine given up: re-entry requested, no snapshot to carry" : !engine ? "no engine: nothing to reset" : "no life snapshot or no carry in this engine: damage not reset")}), " +
			    $"countdown {(countdown ? "on" : "off")}, {projectiles} hostile projectile(s) of the last boss removed; lives {string.Join("/", Lives)}");
		}

		/// <summary>
		/// br-rounds-results round 2 (review finding D): when a boss dies and another round follows, the 3 s respawn that RegainLives or an
		/// earlier KO scheduled is cancelled: BeginRound brings every human with lives back anyway (and gives the respawn back if it cannot),
		/// so nobody respawns twice (once at +3 s, again when the new round re-creates the fighters). The last boss keeps its respawns.
		/// </summary>
		private static void CancelRespawnsBeforeNextRound()
		{
			if (!Director.NewRoundComing)
				return;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				if (Lives[slot] > 0 && Down[slot] && RespawnAt[slot] >= 0)
				{
					RespawnAt[slot] = -1;
					RespawnCancelled[slot] = true;
				}
			}
		}

		/// <summary>
		/// br-rounds-results round 2: the director ended the stage without a win (the player skipped it, or its boss vanished for good): the
		/// Ready that may be running stops (the next round starts its own after its pause) and the hostile projectiles go: all of them when
		/// another round follows (nothing may hit the fighters before its GO!), only the run's own when this was the last one.
		/// </summary>
		private static void StageLeftWithoutWin(string how)
		{
			bool stopped = CssSystem.StopRoundCountdown();
			CancelRespawnsBeforeNextRound();   // review finding 2: the next round resets everybody; a pending 3 s respawn must not fire first
			int n = Director.NewRoundComing ? ClearHostileProjectiles() : ClearRunShots();
			Log($"the round ended without a win ({how}): the countdown was {(stopped ? "running and is stopped" : "not running")}, {n} hostile projectile(s) removed; no lives back for it");
		}

		/// <summary>What the last boss left in the air (its hostile projectiles) is removed when a new round begins, so nothing can hit the fighters before GO! (a plain deactivation: no explosion, no damage).</summary>
		private static int ClearHostileProjectiles()
		{
			int n = 0;
			for (int i = 0; i < Main.maxProjectiles; i++)
			{
				Projectile pr = Main.projectile[i];
				if (pr != null && pr.active && pr.hostile && !pr.friendly)
				{
					pr.active = false;
					n++;
				}
			}
			return n;
		}

		/// <summary>BossRushProjectile, a projectile appeared: the run's bosses' ones are marked (BossRushShots). Its index is its identity in single player.</summary>
		internal static void NoteProjectile(Projectile pr, IEntitySource source)
		{
			Entity parent = (source as EntitySource_Parent)?.Entity;
			bool running = Director.Running;
			object ai = Combat.LocalParticipantRegistry.OwnedBossAi.Current;
			bool otherOrigin = parent is NPC or Projectile || source is AEntitySource_Tile or EntitySource_TileEntity or EntitySource_WorldEvent;
			Shots.Note(pr.identity, running, ai != null, running && parent is NPC n && (ReferenceEquals(n, ai) || Director.Owns(KeyOf(n))),
				parent is Projectile shot ? shot.identity : -1, otherOrigin);
		}

		/// <summary>The run is over (lost, left, failed, won): its bosses' projectiles go with them, so none hits or shows once the world is back. No other projectile is touched.</summary>
		private static int ClearRunShots()
		{
			int n = 0;
			for (int i = 0; i < Main.maxProjectiles; i++)
			{
				Projectile pr = Main.projectile[i];
				if (pr != null && Shots.Goes(i, pr.active, pr.friendly))
				{
					pr.active = false;
					n++;
				}
			}
			Shots.Clear();
			return n;
		}

		/// <summary>The local player goes to the selected stage's P1 spawn point of the anchor (the match start's own placement); the carried re-creation puts the fighter there.</summary>
		private static void MovePlayerToSpawn(Player p)
		{
			var (sx, sy) = FinalDestinationWorld.ShapeFor(MeleeModes.AnchorStage).Spawns[0];
			Vector2 o = MeleeModes.AnchorOriginPx;
			float fx = o.X + sx * MeleeUnits.ToPixels, fy = o.Y - sy * MeleeUnits.ToPixels;
			p.RemoveAllGrapplingHooks();
			p.position = new Vector2(fx - p.width * 0.5f, fy - p.height);
			p.velocity = Vector2.Zero;
			p.fallStart = (int)(p.position.Y / 16f);
			Camera.MeleeCameraSystem.CutForDiscontinuity();
		}

		/// <summary>The stage's floor: extended for a ground boss (ArenaFloor), the normal Final Destination back for the others.</summary>
		private static void StageFloor(int stageIndex)
		{
			BossStage stage = stageIndex >= 0 && stageIndex < Director.Stages.Count ? Director.Stages[stageIndex] : null;
			if (stage == null)
				return;
			if (stage.NeedsGround)
			{
				int n = BossRushFloorWorld.Extend(out string why);
				Log($"stage {stageIndex} ({stage.Name}) needs the ground{(stage.GroundReason != null ? " [" + stage.GroundReason + "]" : "")}: {(why == null ? n + " floor tiles" : "no extension (" + why + ")")}");
			}
			else
				BossRushFloorWorld.RequestNormal();
		}

		/// <summary>client.log always. The chat only when <paramref name="chat"/> is true: a failure the player cannot see otherwise
		/// (a respawn the engine refused, a skip key that did nothing). A KO, a life lost, round banners, the start hint and results pass false.</summary>
		private static void Say(string text, bool chat = true)
		{
			if (chat && !Main.dedServ && !string.IsNullOrEmpty(text))
				Main.NewText(text, new Color(255, 200, 120));
			Log("notice: " + text);
		}

		/// <summary>Terraria's own summon path (the boss items' NPC.SpawnOnPlayer), or SpawnBoss near the anchor for the stages that need it.</summary>
		private static void Summon(int stageIndex)
		{
			BossStage stage = stageIndex >= 0 && stageIndex < Director.Stages.Count ? Director.Stages[stageIndex] : null;
			if (stage == null || Main.netMode != NetmodeID.SinglePlayer)
				return;
			foreach (int type in stage.Summon)
			{
				if (stage.Mode == SummonMode.NearAnchor)
				{
					SummonNearAnchor(type);
					continue;
				}
				if (BossSpawn.UsesExplicitPoint(stage) && SummonAtPlan(stageIndex, stage, type))
					continue;   // br-worms-loot: a worm appears at BossSpawn.Plan's point, not at SpawnOnPlayer's random tile
				_summonWindow = true;
				try { NPC.SpawnOnPlayer(Main.myPlayer, type); }
				catch (Exception e) { Log($"SpawnOnPlayer({type}) threw: {e.Message}"); }
				finally { _summonWindow = false; }
				Log($"stage {stageIndex}: NPC.SpawnOnPlayer({type})");
				KeepRingSpawnInArena(stageIndex, stage);
			}
		}

		/// <summary>br-worms-loot: the arena as the spawn rules see it (anchor, blast box, what stands on the feet line, the world), or false without an arena.</summary>
		private static bool TryArena(out BossSpawn.Arena arena)
		{
			arena = default;
			if (!MeleeModes.AnchorActive || !MeleeModes.TryAnchorBox(MeleeModes.PointBlastTopLeft, MeleeModes.PointBlastBottomRight, out Rectangle box))
				return false;
			Vector2 o = MeleeModes.AnchorOriginPx;
			var floor = BossRushFloorWorld.Current;
			float support = floor != null ? (floor.Right - floor.Left + 1) * 8f : FinalDestinationWorld.Current != null ? FinalDestinationWorld.Shape.DeckWidthTiles * 8f : 0f;
			arena = new BossSpawn.Arena(o.X, o.Y, box.Left, box.Top, box.Right, box.Bottom, support, Main.maxTilesX, Main.maxTilesY);
			return true;
		}

		/// <summary>br-worms-loot round 3: what is really in the arena's way - solid tiles (Collision.SolidCollision) and the live players' boxes.</summary>
		private static BossSpawn.Obstacles ArenaObstacles() => new()
		{
			Solid = (left, top, w, h) => Collision.SolidCollision(new Vector2(left, top), (int)Math.Ceiling(w), (int)Math.Ceiling(h)),
			Ground = (left, top, w, h) => Collision.SolidCollision(new Vector2(left, top), (int)Math.Ceiling(w), (int)Math.Ceiling(h), acceptTopSurfaces: true),
			Players = PlayerBoxes(),
		};

		/// <summary>
		/// br-worms-loot: NPC.SpawnBoss at BossSpawn.Plan's point (above the floor, away from the player, inside the blast box and the
		/// world) for a worm. False (nothing spawned) when there is no arena or the planned point fails its own check: the caller then
		/// falls back to SpawnOnPlayer.
		/// </summary>
		private static bool SummonAtPlan(int stageIndex, BossStage stage, int type)
		{
			if (Main.netMode != NetmodeID.SinglePlayer || !TryArena(out BossSpawn.Arena arena))
				return false;
			NPC sample = ContentSamples.NpcsByNetId.TryGetValue(type, out NPC s) ? s : null;
			var body = new BossSpawn.Body(sample?.width ?? 100, sample?.height ?? 100, BossSpawn.KindOf(stage), sample?.noTileCollide ?? false);
			BossSpawn.Obstacles obstacles = ArenaObstacles();
			if (!BossSpawn.PlanIsValid(in arena, in body, Main.LocalPlayer.Center.X, out BossSpawn.Point p, out string bad, obstacles))
			{
				Log($"stage {stageIndex}: the planned spawn point {p} is not good ({bad}); {arena}: SpawnOnPlayer instead");
				return false;
			}
			_summonWindow = true;
			try { NPC.SpawnBoss((int)p.X, (int)p.Y, type, Main.myPlayer); }
			catch (Exception e) { Log($"SpawnBoss({type}) threw: {e.Message}"); }
			finally { _summonWindow = false; }
			Log($"stage {stageIndex}: NPC.SpawnBoss({type}) at the planned point {p}; {arena}");
			return true;
		}

		/// <summary>
		/// br-worms-loot: SpawnOnPlayer's random tile (:89978-90322) knows nothing of the arena; a core it put outside BossSpawn.Check's
		/// idea of the arena (far terrain below it, past the blast zones, under the floor line) is moved to the plan before its first AI
		/// tick. A core in a good place is left exactly where vanilla put it.
		/// </summary>
		private static void KeepRingSpawnInArena(int stageIndex, BossStage stage)
		{
			if (!BossSpawn.RelocateRingSpawns || Main.netMode != NetmodeID.SinglePlayer || !TryArena(out BossSpawn.Arena arena))
				return;
			BossSpawn.Obstacles obstacles = ArenaObstacles();
			foreach (KeyValuePair<NpcKey, NPC> kv in Owned)
			{
				NPC n = kv.Value;
				if (n == null || !n.active || stage.RoleOf(n.type) != NpcRole.Core)
					continue;
				var body = new BossSpawn.Body(n.width, n.height, BossSpawn.KindOf(stage), n.noTileCollide);
				string bad = BossSpawn.Check(in arena, in body, n.Center.X, n.Bottom.Y, obstacles);
				if (bad == null)
					continue;
				if (!BossSpawn.PlanIsValid(in arena, in body, Main.LocalPlayer.Center.X, out BossSpawn.Point p, out _, obstacles))
				{
					Log($"stage {stageIndex}: {n.TypeName} #{n.whoAmI} spawned at ({n.Center.X:F0}, {n.Bottom.Y:F0}) outside the arena ({bad}) and no better point exists; left there");
					continue;
				}
				Log($"stage {stageIndex}: {n.TypeName} #{n.whoAmI} spawned at ({n.Center.X:F0}, {n.Bottom.Y:F0}) outside the arena ({bad}); moved to {p}");
				n.position = new Vector2(p.X - n.width * 0.5f, p.Y - n.height);
				n.velocity = Vector2.Zero;
				n.netUpdate = true;
			}
		}

		/// <summary>
		/// br-worms-loot: a mod boss the catalog took for a flier (ModdedBossCatalog.GroundReason said nothing) that turns out to walk, hop
		/// or tunnel (an owned core with gravity or tile collision on, or a worm AI) gets the stage's long floor now (idempotent, only
		/// into free cells). Vanilla stages are curated (NeedsGround in the roster) and never touched.
		/// </summary>
		private static void WatchGroundBosses()
		{
			BossStage stage = Director.CurrentStage;
			if (stage == null || !stage.IsModded || stage.NeedsGround || _floorForcedStage == Director.StageIndex || Director.Phase == DirectorPhase.Prepare)
				return;
			foreach (KeyValuePair<NpcKey, NPC> kv in Owned)
			{
				NPC n = kv.Value;
				if (n == null || !n.active || stage.RoleOf(n.type) != NpcRole.Core)
					continue;
				string why = BossSpawn.RuntimeGroundReason(n.aiStyle, n.noGravity, n.noTileCollide);
				if (why == null)
					continue;
				_floorForcedStage = Director.StageIndex;
				int placed = BossRushFloorWorld.Extend(out string refused);
				Log($"stage {Director.StageIndex} ({stage.Name}) needs the ground, seen while it fights: {n.TypeName} {why}: {(refused == null ? placed + " floor tiles" : "no extension (" + refused + ")")}");
				return;
			}
		}

		/// <summary>NPC.SpawnBoss above the anchor's centre, a little to the side (the tail of SpawnOnPlayer's own path).</summary>
		private static void SummonNearAnchor(int type)
		{
			if (Main.netMode != NetmodeID.SinglePlayer)
				return;
			Vector2 o = MeleeModes.AnchorOriginPx;
			int side = (_nextInstance & 1) == 0 ? 1 : -1;
			int px = (int)(o.X + side * 30 * 16), py = (int)(o.Y - 25 * 16);
			px = Math.Clamp(px, 16 * 20, (Main.maxTilesX - 20) * 16);
			py = Math.Clamp(py, 16 * 20, (Main.maxTilesY - 20) * 16);
			// fix-1225-h: a boss that collides with tiles (the Golem) must not appear inside a block
			if (TryArena(out BossSpawn.Arena arena) && ContentSamples.NpcsByNetId.TryGetValue(type, out NPC sample))
			{
				var body = new BossSpawn.Body(sample.width, sample.height, BossSpawn.KindOf(Director.CurrentStage), sample.noTileCollide);
				if (!BossSpawn.TryNearAnchor(in arena, in body, px, py, Main.LocalPlayer.Center.X, ArenaObstacles(), out BossSpawn.Point p))
					Log($"SpawnBoss({type}): no point of the arena is free of blocks ({arena}): the usual point is used");
				else if ((int)p.X != px || (int)p.Y != py)
					Log($"SpawnBoss({type}): ({px}, {py}) is blocked or has nothing under it: moved to {p}");
				px = (int)p.X;
				py = (int)p.Y;
			}
			_summonWindow = true;
			try { NPC.SpawnBoss(px, py, type, Main.myPlayer); }
			catch (Exception e) { Log($"SpawnBoss({type}) threw: {e.Message}"); }
			finally { _summonWindow = false; }
			Log($"NPC.SpawnBoss({type}) at ({px}, {py}) px near the anchor");
		}

		/// <summary>Vanilla's far despawn (NPC.CheckActive: active = false, no loot, no kill count), only for an NPC the run owns and that is still that instance.</summary>
		private static void Despawn(NpcKey key)
		{
			if (!Owned.TryGetValue(key, out NPC n))
				return;
			Owned.Remove(key);
			if (key.Index < 0 || key.Index >= Main.maxNPCs || !ReferenceEquals(Main.npc[key.Index], n) || !n.active)
				return;
			if (NPCLoader.SavesAndLoads(n))
				return;
			n.active = false;
			if (n.extraValue > 0)
				NPC.RevengeManager.CacheEnemy(n);
			Log($"despawned {key}: {n.FullName} (type {n.type})");
		}

		private static void RunEnded(string why)
		{
			RunOutcome outcome = Director.Outcome;
			BossRushLootGuards.RunEnds(why);   // br-worms-loot
			SmashMusicWins = false;
			FightMusicSystem.SongBeatsBossMusic = false;
			CssSystem.StopRoundCountdown();   // br-rounds-results round 2 (review finding A): a run that ends in READY / GO! leaves no countdown behind
			int shots = ClearRunShots();
			Owned.Clear();
			Log($"run ended: {outcome} ({why}); {Director.StagesWon} / {Director.Stages.Count} stage(s) won; {shots} projectile(s) of its bosses removed");
			if (outcome == RunOutcome.Cancelled)
				return;   // the match's own end is in progress (EndMatch called us)
			string notice = outcome switch
			{
				RunOutcome.Won when Director.StagesSkipped + Director.StagesVanished > 0 => $"BOSS RUSH FINISHED! {Director.StagesWon} / {Director.Stages.Count} bosses beaten, {Director.StagesSkipped} skipped, {Director.StagesVanished} gone.",
				RunOutcome.Won => $"BOSS RUSH COMPLETE! {Director.StagesWon} boss{(Director.StagesWon == 1 ? "" : "es")} down.",
				RunOutcome.Lost => $"BOSS RUSH OVER: {Director.StagesWon} / {Director.Stages.Count} bosses beaten.",
				_ => $"BOSS RUSH STOPPED ({why}): {Director.StagesWon} / {Director.Stages.Count} bosses beaten.",
			};
			// Finished in the player's PostUpdate (like ModesPlayer / CpuDummyPlayer: never inside the NPC update).
			_pendingEnd = (outcome, why, notice);
		}

		/// <summary>BossRushPlayer.PostUpdate: the match ends the way every original mode does (FinishMatch), then the mode menu comes back.</summary>
		internal static void FinishPendingEnd(Player p)
		{
			if (_pendingEnd == null || p == null || p.whoAmI != Main.myPlayer)
				return;
			var (outcome, why, notice) = _pendingEnd.Value;
			_pendingEnd = null;
			_ending = true;
			try
			{
				// br-rounds-results: a run that was beaten or lost ends like the original modes' matches: Melee's GAME! sign and the
				// results (Common/UI/Results) with the run's numbers; the match is cleaned up (Final Destination removed, as the hotfix
				// does) when the players leave them, and the Boss Rush menu opens again (OpenMenuAfterResults). A run that could not go on
				// (a summon that never came, a boss in the way) or a world without the engine ends plainly, as before.
				if ((outcome == RunOutcome.Won || outcome == RunOutcome.Lost) && UI.Results.ResultsSystem.RequestBossRushEnd(p, BuildSummary(outcome, why)))
				{
					if (!string.IsNullOrEmpty(notice))
						Log("end notice: " + notice);
					return;
				}
				TerrasmashSystem.FinishMatch(p, "boss rush " + outcome.ToString().ToLowerInvariant() + ": " + why, notice);
			}
			finally
			{
				_ending = false;
			}
			_openMenuAt = Main.GameUpdateCount + MenuAfterEndTicks;
		}

		// ---------------------------------------------------------------- the catalog of other mods' bosses

		/// <summary>
		/// The bosses other loaded mods add (ModdedBossCatalog), built once per world from ContentSamples with a fresh SetDefaults
		/// at the current difficulty (its ScaleStats), never this mod's NPCs. Empty when no other mod adds a boss.
		/// </summary>
		public static IReadOnlyList<BossStage> ModdedCatalog()
		{
			if (Main.gameMenu)
				return Array.Empty<BossStage>();
			int world = Main.worldID;
			if (_catalog != null && _catalogWorld == world)
				return _catalog;
			var facts = new List<ModdedNpcFacts>();
			string thisMod = _mod?.Name ?? "MeleeTerraria";
			Dictionary<int, ModdedProgression.Placed> checklist = BossChecklistProgressions();
			try
			{
				foreach (KeyValuePair<int, NPC> kv in ContentSamples.NpcsByNetId)
				{
					int type = kv.Key;
					if (type < NPCID.Count || kv.Value?.ModNPC == null || kv.Value.ModNPC.Mod == null)
						continue;
					ModNPC mod = kv.Value.ModNPC;
					if (string.Equals(mod.Mod.Name, thisMod, StringComparison.Ordinal))
						continue;
					var npc = new NPC();
					try { npc.SetDefaults(type); }
					catch (Exception e) { Log($"catalog: SetDefaults({type}) of {mod.Mod.Name}/{mod.Name} threw: {e.Message}"); continue; }
					var f = new ModdedNpcFacts
					{
						Type = type, ModName = mod.Mod.Name, ModDisplayName = mod.Mod.DisplayName, InternalName = mod.Name,
						DisplayName = Lang.GetNPCNameValue(type), Boss = npc.boss, NoGravity = npc.noGravity, DontTakeDamage = npc.dontTakeDamage,
						NoTileCollide = npc.noTileCollide, BehindTiles = npc.behindTiles,
						LifeMax = npc.lifeMax, AiStyle = npc.aiStyle,
						HasBossHead = type < NPCID.Sets.BossHeadTextures.Length && NPCID.Sets.BossHeadTextures[type] >= 0,
						CountedAsBoss = (type < NPCID.Sets.ShouldBeCountedAsBoss.Length && NPCID.Sets.ShouldBeCountedAsBoss[type]) || NPCID.Sets.BossBestiaryPriority.Contains(type),
						Progression = float.NaN,
					};
					// v2.2: the boss's progression, from Boss Checklist's registrations (when it is loaded) or the bestiary order
					if (checklist.TryGetValue(type, out ModdedProgression.Placed placed)
					    || ModdedProgression.FromBestiaryOrder(NPCID.Sets.BossBestiaryPriority, type, VanillaProgressionOf, out placed))
					{
						f.Progression = placed.Progression;
						f.ProgressionSource = placed.Source;
					}
					facts.Add(f);
				}
			}
			catch (Exception e)
			{
				Log("catalog: " + e.Message);
			}
			_catalog = ModdedBossCatalog.Build(facts, thisMod);
			_catalogWorld = world;
			Log($"mod boss catalog: {_catalog.Count} boss(es) of other mods ({facts.Count} modded NPC types seen)" +
			    (_catalog.Count > 0 ? ": " + string.Join(", ", _catalog.ConvertAll(s => $"{s.ModDisplayName}/{s.Name} {s.LifeMax} HP{(s.HasProgression ? $" progression {s.Progression} [{s.ProgressionSource}]" : " (no progression: the life fallback)")}{(s.Available ? "" : " (N/A: " + s.UnavailableReason + ")")}")) : ""));
			return _catalog;
		}

		/// <summary>A vanilla NPC type's progression and name when it is a core of the roster (NaN otherwise): the bestiary-order anchor.</summary>
		private static (float Progression, string Name) VanillaProgressionOf(int type)
		{
			foreach (BossStage s in BossRushRoster.Default)
				if (s.IsCore(type))
					return (s.Progression, s.Name);
			return (float.NaN, null);
		}

		/// <summary>
		/// v2.2: the progressions other mods registered with Boss Checklist, read through its own Mod.Call("GetBossInfoDictionary")
		/// when it is loaded (BossChecklist 2.2.4 decompiled: the call logs the registration and returns key -> entry). Empty when it
		/// is not loaded (then no mod registers anything) or when the call fails (logged, never thrown).
		/// </summary>
		private static Dictionary<int, ModdedProgression.Placed> BossChecklistProgressions()
		{
			var none = new Dictionary<int, ModdedProgression.Placed>();
			if (!ModLoader.TryGetMod(ModdedProgression.BossChecklistModName, out Mod bc) || bc == null || _mod == null)
			{
				Log("progression: Boss Checklist is not loaded; mod bosses go by the bestiary order or the life fallback");
				return none;
			}
			try
			{
				object result = bc.Call("GetBossInfoDictionary", _mod, ModdedProgression.BossChecklistApiVersion);
				var map = ModdedProgression.FromBossChecklist(result);
				Log($"progression: Boss Checklist {bc.Version} answered GetBossInfoDictionary with {map.Count} boss NPC type(s)");
				return map;
			}
			catch (Exception e)
			{
				Log("progression: Boss Checklist's GetBossInfoDictionary failed (" + e.Message + "); the life fallback applies");
				return none;
			}
		}

		/// <summary>The sections of the screen (one per mod), or an empty list.</summary>
		public static List<ModdedBossCatalog.ModSection> ModdedSections() => ModdedBossCatalog.Sections(ModdedCatalog());

		// ---------------------------------------------------------------- the "next round" key (br-rounds-results round 2)

		/// <summary>Where the keybind stands in the keyboard profile (positive evidence only, like the arena anchor's key G).</summary>
		private static KeyAssignment NextRoundAssignment()
		{
			if (_nextRoundBind == null)
				return KeyAssignment.Removed;
			try
			{
				var assigned = _nextRoundBind.GetAssignedKeys(InputMode.Keyboard);
				if (assigned != null && assigned.Count > 0)
				{
					_nextRoundKeyEverAssigned = true;
					return KeyAssignment.Assigned;
				}
				return _nextRoundKeyEverAssigned ? KeyAssignment.Removed : KeyAssignment.NeverAssigned;
			}
			catch (Exception)
			{
				return KeyAssignment.Assigned;
			}
		}

		/// <summary>The key's name for the run's start notice (its first assigned key, else the default N); null when the player removed it.</summary>
		private static string NextRoundKeyLabel()
		{
			KeyAssignment state = NextRoundAssignment();
			if (state == KeyAssignment.Removed)
				return null;
			if (state == KeyAssignment.Assigned)
			{
				try { return _nextRoundBind.GetAssignedKeys(InputMode.Keyboard)[0]; }
				catch (Exception) { }
			}
			return NextRoundKey.DefaultKeyName;
		}

		/// <summary>BossRushPlayer.ProcessTriggers: one poll per tick. A press skips the current round when it can be skipped.</summary>
		internal static void PollNextRoundKey()
		{
			if (_nextRoundBind == null)
				return;
			bool rawDown = Main.hasFocus && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !Main.blockInput && Main.keyState.IsKeyDown(Keys.N);
			if (!NextRoundKey.Pressed(_nextRoundBind.JustPressed, NextRoundAssignment(), rawDown, ref _nextRoundFallbackWasDown))
				return;
			SkipRoundByKey();
		}

		private static void SkipRoundByKey()
		{
			bool screen = CssSystem.IsOpen || CssMatchStart.ScreenOpen || StageSelectSystem.IsOpen;
			bool can = NextRoundKey.CanSkipNow(Director.Running, Director.CanSkip, UI.Results.ResultsSystem.Active, screen, Main.gameMenu,
				Main.netMode == NetmodeID.SinglePlayer, _pendingEnd != null || _ending);
			if (can && Director.RequestSkip("the player pressed the next-round key"))
			{
				Log($"next-round key: the round of stage {Director.StageIndex} ({Director.CurrentStage?.Name}) is skipped at the next tick (phase {Director.Phase})");
				return;
			}
			// a run is on but this round is already ending (its boss was just beaten, it is being cleaned up): say so, at most once a second
			if (Director.Running && !screen && !UI.Results.ResultsSystem.Active && !Main.gameMenu && Main.netMode == NetmodeID.SinglePlayer && Main.GameUpdateCount - _nextRoundHintAt >= 60)
			{
				_nextRoundHintAt = Main.GameUpdateCount;
				Say("This round is already ending.");
			}
		}

		// ---------------------------------------------------------------- detours

		/// <summary>
		/// hotfix-bossrush R2 (review R1, finding 1): every NPC's whole AI (NPC.AI: tModLoader's NPCLoader.NPCAI, PreAI .. PostAI) runs
		/// inside the participant registry's reader context during a run: the NPC is the exempt reader when the run owns it, nobody
		/// when not, and the reader of the call before comes back in the finally, whatever the AI threw and however AIs nest.
		/// </summary>
		private static void AiInOwnedContext(On_NPC.orig_AI orig, NPC self)
		{
			if (!Director.Running)
			{
				// Terrasmash, the pause menu's "Start boss fight here": a boss it summoned fights as at home unless Cheats > Respect boss
				// biome/time enrage is on (BossHere; the same lie, inside the same one AI call, as a run's boss)
				if (BossHere.WantsHome(self))
				{
					EnvironmentLie home = BossRushEnvironment.LieFor(self);
					if (!home.IsNone)
					{
						BossHere.RunAtHome(self, in home, () => orig(self));   // Prepare, the whole lie, the AI; held back while a world save runs (never the real world)
						return;
					}
				}
				orig(self);
				return;
			}
			bool owned = Owns(self);
			object previous = Combat.LocalParticipantRegistry.OwnedBossAi.Enter(self, owned);
			BodyLoan<Player>.Held place = default;
			try
			{
				place = PlaceFor(owned);
				// br-worms-loot (G15): what the boss's own AI reads of its surroundings (zone flags, the surface, the ocean clause, the Empress's
				// rage, Skeletron's day mode) is shown as the boss's home for this one call, and put back in the finally (BossEnvironment)
				EnvironmentLie lie = owned ? BossRushEnvironment.LieFor(self) : default;
				if (lie.IsNone)
				{
					orig(self);
				}
				else
				{
					BossRushEnvironment.Prepare(self, in lie);
					BossEnvironment.Run(LiveEnvironment.Instance, in lie, () => orig(self));   // its own finally puts the environment back before the next line's finally runs
				}
			}
			finally
			{
				EndPlace(in place);
				Combat.LocalParticipantRegistry.OwnedBossAi.Exit(previous);
			}
		}

		/// <summary>After its AI, King Slime and others fall through platforms while their target is below them: that target is the partner too.</summary>
		private static void CollisionAtPartner(On_NPC.orig_UpdateCollision orig, NPC self)
		{
			if (!Loan.Away && !LocalOut)
			{
				orig(self);
				return;
			}
			BodyLoan<Player>.Held place = PlaceFor(Owns(self));
			try { orig(self); }
			finally { EndPlace(in place); }
		}

		/// <summary>The run's own projectiles aim at the same place as its bosses; every other one, and any outside a run, sees P1's player where it is.</summary>
		private static void ShotAiAtPartner(On_Projectile.orig_AI orig, Projectile self)
		{
			if (!Loan.Away && !LocalOut)
			{
				orig(self);
				return;
			}
			BodyLoan<Player>.Held place = PlaceFor(Shots.Goes(self.whoAmI, self.active, self.friendly));
			try { orig(self); }
			finally { EndPlace(in place); }
		}

		private static void SkipLunarEventsDuringRun(On_WorldGen.orig_TriggerLunarApocalypse orig)
		{
			if (Director.Running && Director.CurrentStage != null && Director.CurrentStage.IsCore(BossRushRoster.CultistBoss))
			{
				Log("the Lunatic Cultist's death does not start the Lunar Events during a boss rush (no pillars in the world)");
				return;
			}
			orig();
		}

		// ---------------------------------------------------------------- the roster against NPCID

		/// <summary>The roster's literal ids against tModLoader's NPCID (null when every one matches).</summary>
		public static string RosterCheck()
		{
			(int Ours, int Theirs, string Name)[] pairs =
			{
				(BossRushRoster.BlueSlime, NPCID.BlueSlime, "BlueSlime"), (BossRushRoster.EyeofCthulhu, NPCID.EyeofCthulhu, "EyeofCthulhu"),
				(BossRushRoster.ServantofCthulhu, NPCID.ServantofCthulhu, "ServantofCthulhu"), (BossRushRoster.EaterofWorldsHead, NPCID.EaterofWorldsHead, "EaterofWorldsHead"),
				(BossRushRoster.EaterofWorldsBody, NPCID.EaterofWorldsBody, "EaterofWorldsBody"), (BossRushRoster.EaterofWorldsTail, NPCID.EaterofWorldsTail, "EaterofWorldsTail"),
				(BossRushRoster.SkeletronHead, NPCID.SkeletronHead, "SkeletronHead"), (BossRushRoster.SkeletronHand, NPCID.SkeletronHand, "SkeletronHand"),
				(BossRushRoster.KingSlime, NPCID.KingSlime, "KingSlime"), (BossRushRoster.Retinazer, NPCID.Retinazer, "Retinazer"),
				(BossRushRoster.Spazmatism, NPCID.Spazmatism, "Spazmatism"), (BossRushRoster.SkeletronPrime, NPCID.SkeletronPrime, "SkeletronPrime"),
				(BossRushRoster.PrimeCannon, NPCID.PrimeCannon, "PrimeCannon"), (BossRushRoster.PrimeSaw, NPCID.PrimeSaw, "PrimeSaw"),
				(BossRushRoster.PrimeVice, NPCID.PrimeVice, "PrimeVice"), (BossRushRoster.PrimeLaser, NPCID.PrimeLaser, "PrimeLaser"),
				(BossRushRoster.TheDestroyer, NPCID.TheDestroyer, "TheDestroyer"), (BossRushRoster.TheDestroyerBody, NPCID.TheDestroyerBody, "TheDestroyerBody"),
				(BossRushRoster.TheDestroyerTail, NPCID.TheDestroyerTail, "TheDestroyerTail"), (BossRushRoster.Probe, NPCID.Probe, "Probe"),
				(BossRushRoster.Bee, NPCID.Bee, "Bee"), (BossRushRoster.BeeSmall, NPCID.BeeSmall, "BeeSmall"), (BossRushRoster.QueenBee, NPCID.QueenBee, "QueenBee"),
				(BossRushRoster.Golem, NPCID.Golem, "Golem"), (BossRushRoster.GolemHead, NPCID.GolemHead, "GolemHead"),
				(BossRushRoster.GolemFistLeft, NPCID.GolemFistLeft, "GolemFistLeft"), (BossRushRoster.GolemFistRight, NPCID.GolemFistRight, "GolemFistRight"),
				(BossRushRoster.GolemHeadFree, NPCID.GolemHeadFree, "GolemHeadFree"), (BossRushRoster.Plantera, NPCID.Plantera, "Plantera"),
				(BossRushRoster.PlanterasHook, NPCID.PlanterasHook, "PlanterasHook"), (BossRushRoster.PlanterasTentacle, NPCID.PlanterasTentacle, "PlanterasTentacle"),
				(BossRushRoster.Spore, NPCID.Spore, "Spore"), (BossRushRoster.BrainofCthulhu, NPCID.BrainofCthulhu, "BrainofCthulhu"),
				(BossRushRoster.Creeper, NPCID.Creeper, "Creeper"), (BossRushRoster.DukeFishron, NPCID.DukeFishron, "DukeFishron"),
				(BossRushRoster.Sharkron, NPCID.Sharkron, "Sharkron"), (BossRushRoster.Sharkron2, NPCID.Sharkron2, "Sharkron2"),
				(BossRushRoster.MoonLordHead, NPCID.MoonLordHead, "MoonLordHead"), (BossRushRoster.MoonLordHand, NPCID.MoonLordHand, "MoonLordHand"),
				(BossRushRoster.MoonLordCore, NPCID.MoonLordCore, "MoonLordCore"), (BossRushRoster.MoonLordFreeEye, NPCID.MoonLordFreeEye, "MoonLordFreeEye"),
				(BossRushRoster.MoonLordLeechBlob, NPCID.MoonLordLeechBlob, "MoonLordLeechBlob"), (BossRushRoster.CultistBoss, NPCID.CultistBoss, "CultistBoss"),
				(BossRushRoster.CultistBossClone, NPCID.CultistBossClone, "CultistBossClone"), (BossRushRoster.CultistDragonHead, NPCID.CultistDragonHead, "CultistDragonHead"),
				(BossRushRoster.CultistDragonBody1, NPCID.CultistDragonBody1, "CultistDragonBody1"), (BossRushRoster.CultistDragonBody2, NPCID.CultistDragonBody2, "CultistDragonBody2"),
				(BossRushRoster.CultistDragonBody3, NPCID.CultistDragonBody3, "CultistDragonBody3"), (BossRushRoster.CultistDragonBody4, NPCID.CultistDragonBody4, "CultistDragonBody4"),
				(BossRushRoster.CultistDragonTail, NPCID.CultistDragonTail, "CultistDragonTail"), (BossRushRoster.AncientLight, NPCID.AncientLight, "AncientLight"),
				(BossRushRoster.AncientDoom, NPCID.AncientDoom, "AncientDoom"), (BossRushRoster.SlimeSpiked, NPCID.SlimeSpiked, "SlimeSpiked"),
				(BossRushRoster.HallowBoss, NPCID.HallowBoss, "HallowBoss"), (BossRushRoster.QueenSlimeBoss, NPCID.QueenSlimeBoss, "QueenSlimeBoss"),
				(BossRushRoster.QueenSlimeMinionBlue, NPCID.QueenSlimeMinionBlue, "QueenSlimeMinionBlue"), (BossRushRoster.QueenSlimeMinionPink, NPCID.QueenSlimeMinionPink, "QueenSlimeMinionPink"),
				(BossRushRoster.QueenSlimeMinionPurple, NPCID.QueenSlimeMinionPurple, "QueenSlimeMinionPurple"), (BossRushRoster.Deerclops, NPCID.Deerclops, "Deerclops"),
			};
			var bad = new List<string>();
			foreach (var (ours, theirs, name) in pairs)
				if (ours != theirs)
					bad.Add($"{name} {ours} != {theirs}");
			return bad.Count == 0 ? null : string.Join("; ", bad);
		}
	}

	/// <summary>The default last-standing referee: the engine's own slot states, humans only (P1 and the plan's local humans).</summary>
	public sealed class SlotReferee : IStandingReferee
	{
		public bool TryCount(out int participants, out int standing)
		{
			participants = 0;
			standing = 0;
			EngineSession s = EngineDriver.Session;
			if (s == null || !MeleeModesNative.TryBind())
				return false;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				if (slot != 0 && !s.IsHuman(slot))
					continue;
				if (MeleeModesNative.ReadSlotMatch(slot, out var m) < 0)
				{
					if (slot == 0) return false;
					continue;
				}
				participants++;
				if (!BossRushLives.Read(BossRushSystem.Mode, m.PlayerState, m.StaminaDead != 0, m.StocksLeft).Down)
					standing++;
			}
			return true;
		}
	}

	/// <summary>Spawns, transforms, real deaths and the flee guard of every NPC, for the director (it keeps only what its stages adopted).</summary>
	public sealed class BossRushNpc : GlobalNPC
	{
		public override void OnSpawn(NPC npc, IEntitySource source) => BossRushSystem.NoteSpawn(npc, source);

		public override void SetDefaults(NPC npc) => BossRushSystem.NoteDefaults(npc);

		/// <summary>Vanilla fires this from NPC.NPCLoot only (a real death with loot); never on a despawn (NPC.CheckActive).</summary>
		public override void OnKill(NPC npc) => BossRushSystem.NoteKill(npc);

		/// <summary>
		/// br-rounds-results round 2: NPC.NPCLoot calls NPCLoader.OnKill only AFTER NPCLoader.PreKill returned true, and a mod boss whose
		/// PreKill returns false (its own death scene) never reaches OnKill; NPCLoader.PreKill runs EVERY GlobalNPC.PreKill first (decompiled
		/// from the installed tModLoader.dll, flag &= current.PreKill), so this hook sees the death of such a boss. It only reports a real
		/// death (life 0 or less) and changes nothing (returns true); the director takes a second report of the same NPC as nothing.
		/// </summary>
		public override bool PreKill(NPC npc)
		{
			if (npc.life <= 0)
				BossRushSystem.NoteKill(npc);
			return true;
		}

		/// <summary>
		/// R2: before the AI of a boss the run owns, its target is kept valid and it is kept within its leash (BossFleeRules layers B and
		/// C). hotfix-bossrush (item 1): Skeletron's / Prime's sticky leave state is cleared once the target is back, and King Slime's
		/// rescue jump is checked again (R2). Its AI keeps seeing P1 through P1's engine KO: BossRushSystem's On_NPC.AI detour.
		/// </summary>
		public override bool PreAI(NPC npc)
		{
			if (BossRushSystem.Running && BossRushSystem.Owns(npc))
			{
				BossRushSystem.KeepNear(npc);
				BossRushSystem.ClearStickyLeave(npc);
				BossRushSystem.GuardRescueJump(npc);   // R2: King Slime's rescue jump never lands on a player
			}
			return true;
		}

		/// <summary>
		/// v2: a boss the run owns never completes a flight (BossFleeRules layer A): its timer is put back after every AI, before
		/// NPC.CheckActive. hotfix-bossrush (item 1): King Slime's leave teleport lands in the arena, and the KO view comes back for
		/// every other reader.
		/// </summary>
		public override void PostAI(NPC npc)
		{
			if (!BossRushSystem.Running || !BossRushSystem.Owns(npc))
				return;
			npc.timeLeft = BossFleeRules.TimeLeftAfterAi(npc.timeLeft, true, true);
			npc.despawnEncouraged = BossFleeRules.DespawnEncouragedAfterAi(npc.despawnEncouraged, true, true);
			BossRushSystem.RedirectLeaveTeleport(npc);
		}
	}

	/// <summary>Every projectile spawn, for the run (BossRushSystem.NoteProjectile).</summary>
	public sealed class BossRushProjectile : GlobalProjectile
	{
		public override void OnSpawn(Projectile projectile, IEntitySource source) => BossRushSystem.NoteProjectile(projectile, source);
	}

	/// <summary>The run's end runs in the local player's PostUpdate (never inside the NPC update), like the other modes' match ends.</summary>
	public sealed class BossRushPlayer : ModPlayer
	{
		/// <summary>The "Boss Rush: next round" key (br-rounds-results round 2).</summary>
		public override void ProcessTriggers(TriggersSet triggersSet)
		{
			if (Player.whoAmI == Main.myPlayer)
				BossRushSystem.PollNextRoundKey();
		}

		public override void PostUpdate()
		{
			if (Player.whoAmI == Main.myPlayer)
				BossRushSystem.FinishPendingEnd(Player);
		}

		// P1 is out of lives and its partners go on: its player only shows the run's bosses where a partner is (BossRushStandIn), so
		// nothing may touch it. The partner's own hits do not come through here (HitBridgeDummies).
		private bool Out => Player.whoAmI == Main.myPlayer && BossRushSystem.LocalOut;
		public override bool CanBeHitByNPC(NPC npc, ref int cooldownSlot) => !Out;
		public override bool CanBeHitByProjectile(Projectile proj) => !Out;
		public override bool ImmuneTo(PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable) => Out;
	}
}
