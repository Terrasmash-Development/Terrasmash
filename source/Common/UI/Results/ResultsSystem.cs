// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Css;

namespace MeleeTerraria.Common.UI.Results
{
	/// <summary>
	/// Melee's match end in Terraria (user decision D-user-melee-match-end; docs/TERRASMASH_MODES.md, "Final de partida como
	/// Melee"). An original mode's match (STOCK, TIME, STAMINA, with or without CPU dummies) never ends with Terraria's death:
	///  1. TerrasmashSystem.MatchOver asks <see cref="RequestEnd"/>. STOCK / TIME: the sign comes at once. STAMINA: the match
	///     goes on until the engine's own end (gmstamina.c: 101 game frames after the second-to-last elimination,
	///     mtb_read_slot_match.match_over), at Melee's game speed 0.4 for the 99 frames after every elimination: the whole
	///     world runs 2 ticks of every 5 (Main.CanPauseGame answers true on the others, the way the select screen pauses it).
	///  2. The sign: "GAME!" / "TIME!" (IfAll's own frames, tools/result_convert) over the frozen match for 114 ticks (gmvs.c:
	///     the end frame, fn_8016D634's 111 frames of xD = 110, and gm_801A4B60's frame), its voice at the sign's frame 8. The
	///     world is paused (the fighters, items, effects and Melee's camera stop with the engine; Terraria's world stops too),
	///     the HUD stays, the music stops.
	///  3. The results scene (gm_Scene_Results): the winner's victory pose in 3D with the game's camera (fn_8017A078), then the
	///     panels with every player's pose (the winner's Win1/2/3 picked by the held B / Y / X, else at random; the losers clap),
	///     the place and the KO / damage pages (Melee's standings rules, MatchEndRules.Standings); any button, then START by
	///     every human (CPUs are ready), then 10 frames: the end. Sounds through CssMatchStart.Sound, the winner's fanfare
	///     (ff_*.hps of the user's disc) through CssMusic.
	///  4. TerrasmashSystem.FinishMatch: the player back at the spawn point, Final Destination and the anchor gone, the world's
	///     match environment restored (MatchEnvironmentSystem, on its next world tick), Terrasmash again; then Melee's character
	///     screen opens with the same picks (CssSystem.Open with the match's plan), as Melee returns to its CSS.
	/// </summary>
	public sealed class ResultsSystem : ModSystem
	{
		private static Mod _mod;
		private static readonly ResultsFlow Flow = new();
		private static readonly GameSpeedPacer Pacer = new();
		private static readonly MatchStatsTracker Tracker = new();
		private static readonly Random Rng = new();
		private static TerrasmashMatchPlan _trackedPlan;
		private static bool _pauseThisTick, _screenOpenByUs, _loggedNoStats;
		private static ulong _uiTick;
		private static int _localPort;
		private static int _endingUiTicks;
		private static readonly int[] PortOfSlot = { -1, -1, -1, -1 };
		private static readonly int[] LastForms = new int[ResultPlayer.Slots];
		private static readonly SlotObservation[] Obs = new SlotObservation[ResultPlayer.Slots];
		private static readonly EngineSlotStats[] Stats = new EngineSlotStats[ResultPlayer.Slots];
		private static readonly HashSet<int> LoggedSounds = new();
		private static Action<Player, EngineSession> _afterStep;

		// input
		private static readonly ResultsPad[] Pads = new ResultsPad[ResultPlayer.Slots];
		private static readonly PadButton[] LastButtons = new PadButton[ResultPlayer.Slots];
		private static readonly int[] LastStickX = new int[ResultPlayer.Slots];
		private static KeyboardState _lastKeys;

		// drawing
		private static CssAssets _assets;
		private static string _assetsDir;
		private static CssSpriteBatchCanvas _canvas;
		private static CssMusic _fanfare;
		private static PoseRenderer _poseRenderer;
		private static readonly RenderTarget2D[] Rts = new RenderTarget2D[8];
		private static readonly PosePlayer[] Poses = { new(), new(), new(), new() };
		private static readonly MtbmModel[] Models = new MtbmModel[ResultPlayer.Slots];
		private static readonly Dictionary<string, MtraFile> PoseFiles = new(StringComparer.OrdinalIgnoreCase);
		private static readonly PosePictures Pictures = new();

		/// <summary>The match end is running (Ending, the sign or the results): no new end, no clock, no Terraria death.</summary>
		public static bool Active => Flow.Active;

		/// <summary>The world is stopped for the sign or the results.</summary>
		public static bool Frozen => Flow.Frozen;

		/// <summary>True while the safe end screen owns a give-up. The driver does not re-enter until it finishes.</summary>
		public static bool SafeEndOwnsRun => _matchEndFailed;

		public static ResultsPhase Phase => Flow.Phase;
		private static readonly SuddenDeathRules SuddenDeath = new();
		public static bool SuddenDeathRunning => SuddenDeath.Active;
		public static bool SuddenDeathCreationPending { get; private set; }
		private static bool _suddenDeathSettled;
		private static bool _suddenDeathStarted, _matchEndFailed;
		private static readonly MatchStatsTracker SuddenDeathTracker = new();

		/// <summary>After slot setup, before create: the native carry API starts tied ports at 300%, one stock.</summary>
		public static void BeforeSuddenDeathCreation()
		{
			if (!SuddenDeathCreationPending) return;
			var plan = TerrasmashSystem.Plan;
			for (int slot = 0; slot < ResultPlayer.Slots; slot++)
			{
				int port = TeamMatchSetup.PortForSlot(plan, slot);
				if (plan.Kinds[port] == PortKind.Closed || plan.CharKinds[port] < 0) continue;
				bool plays = SuddenDeath.Participants[port];
				var carry = new MeleeModesNative.MtbSlotCarry {
					Size = MeleeModesNative.SlotCarrySize, Stocks = plays ? SuddenDeathRules.Stocks : 0,
					State = plays ? MeleeModesNative.StateAlive : MeleeModesNative.StateEliminated,
					Percent = plays ? SuddenDeathRules.Percent : 0, SubPercent = plays ? SuddenDeathRules.Percent : 0,
					SubState = plays ? 0 : 1 };
				int rc = MeleeModesNative.SetSlotCarry(slot, ref carry);
				if (rc < 0)
				{
					BeginFailedEnd("Sudden Death carry refused: " + rc);
					return;
				}
			}
			SuddenDeathCreationPending = false;
		}

		/// <summary>A new match begins (TerrasmashSystem.Begin): a Sudden Death of the match before must not reach it.</summary>
		internal static void NewMatch()
		{
			SuddenDeath.Reset();
			SuddenDeathCreationPending = _suddenDeathSettled = _suddenDeathStarted = false;
			SuddenDeathTracker.Reset();
		}

		/// <summary>The Melee engine was turned off: whatever end screen or Sudden Death was running goes.</summary>
		internal static void EngineOff() => ResetAll(dispose: false);

		private static bool StartSuddenDeath()
		{
			if (TerrarianStock.Active) return false;
			if (_suddenDeathStarted || _matchEndFailed || _suddenDeathSettled || !Flow.Draw || Flow.BossRush != null) return false;   // br-rounds-results: a lost Boss Rush is no tie
			// A give-up still has a session to rebuild. RequestRecreate arms the re-entry; the new creation applies the 300% carry.
			if (!EngineDriver.GaveUp && (EngineDriver.Session == null || !EngineDriver.Session.Ready || !EngineDriver.Session.HasFighter))
			{
				BeginFailedEnd("the engine stopped before Sudden Death");
				return false;
			}
			if (!MeleeModesNative.TryBind() || !MeleeModesNative.HasSlotCarry)
			{
				if (EngineDriver.GaveUp)
					BeginFailedEnd("the engine stopped before Sudden Death");
				return false;
			}
			Standings.Rules rules = TerrasmashSystem.Mode == TerrasmashMode.Time ? Standings.Rules.Time
				: TerrasmashSystem.Mode == TerrasmashMode.Stock ? Standings.Rules.Stock : Standings.Rules.Stamina;
			if (!SuddenDeath.Begin(Flow.Players, rules, TerrasmashSystem.Plan.Teams, Tracker.FrameCount)) return false;
			_suddenDeathStarted = true; // Sticky for this match, including creation failures and simultaneous KOs.
			SuddenDeathTracker.Reset();
			Flow.Reset();
			RestartSuddenDeath();
			Sound(0x7C858); // ifStatus_803F9628: Sudden Death announcer
			Log("Sudden Death: tied first places only; one stock at 300%; original match counters retained");
			return true;
		}

		private static void RestartSuddenDeath()
		{
			CpuDummySystem.ResetSuddenDeath();
			SuddenDeathCreationPending = true;
			// The local slot remains allocated even when it is only a spectator.
			var sp = CpuDummyRules.StageSpawn(MeleeModes.Points(out _), 0);
			var feet = MeleeModes.AnchorOriginPx + new Vector2(sp.X * Physics.MeleeUnits.ToPixels, -sp.Y * Physics.MeleeUnits.ToPixels);
			Main.LocalPlayer.position = feet - new Vector2(Main.LocalPlayer.width / 2f, Main.LocalPlayer.height);
			Main.LocalPlayer.velocity = Vector2.Zero;
			TerrasmashSystem.StopClock();
			MeleeModes.RequestRecreate();
		}

		private static void BeginFailedEnd(string why)
		{
			if (_matchEndFailed) return;
			_matchEndFailed = true;
			MeleeModes.CancelReentryForEndScreen();
			var players = SuddenDeath.Active ? SuddenDeath.Original : BuildPlayers(TerrasmashSystem.Plan);
			SuddenDeath.Reset();
			SuddenDeathCreationPending = false;
			foreach (var player in players)
				if (player.Present) player.Rank = player.Place = 0;
			Flow.Reset();
			Flow.BeginSign(MatchEndSign.Game, players, Standings.Rules.Stock, Tracker.FrameCount, why,
				() => Rng.Next(3), TerrasmashSystem.Plan?.Teams == true, settled: true);
			Pacer.Reset();
			TerrasmashSystem.StopClock();
			Log("DRAW: " + why);
		}

		public static void Log(string s) => _mod?.Logger.Info("[results] " + s);

		// ---------------------------------------------------------------- lifecycle

		public override void Load()
		{
			_mod = Mod;
			if (Main.dedServ)
				return;
			On_Main.CanPauseGame += PauseWhileEnding;
			On_Player.ToggleInv += NoInventoryWhileFrozen;
			On_Main.UpdateAudio_DecideOnNewMusic += SilenceWhileFrozen;
			On_Main.UpdateAudio_DecideOnTOWMusic += SilenceWhileFrozenTow;
			Main.OnPreDraw += RenderPoses;
		}

		public override void PostSetupContent()
		{
			_afterStep = AfterStep;
			EngineDriver.AfterStep += _afterStep;
		}

		public override void Unload()
		{
			if (_afterStep != null)
				EngineDriver.AfterStep -= _afterStep;
			_afterStep = null;
			if (!Main.dedServ)
			{
				On_Main.CanPauseGame -= PauseWhileEnding;
				On_Player.ToggleInv -= NoInventoryWhileFrozen;
				On_Main.UpdateAudio_DecideOnNewMusic -= SilenceWhileFrozen;
				On_Main.UpdateAudio_DecideOnTOWMusic -= SilenceWhileFrozenTow;
				Main.OnPreDraw -= RenderPoses;
			}
			ResetAll(dispose: true);
			_mod = null;
		}

		public override void OnWorldLoad() => ResetAll(dispose: false);

		public override void OnWorldUnload() => ResetAll(dispose: false);

		private static void ResetAll(bool dispose)
		{
			if (Flow.Phase != ResultsPhase.Off)
				Log($"reset ({(dispose ? "unload" : "world change")}) during {Flow.Phase}");
			Flow.Finish();
			SuddenDeath.Reset();
			SuddenDeathCreationPending = _suddenDeathSettled = false;
			_suddenDeathStarted = _matchEndFailed = false;
			Pacer.Reset();
			Tracker.Reset();
			_trackedPlan = null;
			_pauseThisTick = false;
			if (_screenOpenByUs)
			{
				CssMatchStart.ScreenOpen = false;
				_screenOpenByUs = false;
			}
			StopFanfare(now: true);
			ReleasePoses();
			if (dispose)
			{
				_canvas?.Dispose();
				_canvas = null;
				_assets?.Dispose();
				_assets = null;
				_assetsDir = null;
				_poseRenderer?.Dispose();
				_poseRenderer = null;
				for (int i = 0; i < Rts.Length; i++)
				{
					Rts[i]?.Dispose();
					Rts[i] = null;
				}
				PoseFiles.Clear();
			}
		}

		// ---------------------------------------------------------------- the match (one call per engine step)

		/// <summary>The plan of the original mode's match in progress (its anchor placed), else null.</summary>
		private static TerrasmashMatchPlan LivePlan()
			=> TerrasmashModes.HasMatchEnd(TerrasmashSystem.Mode) && MeleeModes.AnchorActive ? TerrasmashSystem.Plan : null;

		private static void AfterStep(Player p, EngineSession s)
		{
			if (p == null || s == null || p.whoAmI != Main.myPlayer || Flow.Frozen)
				return;
			TerrasmashMatchPlan plan = LivePlan();
			if (plan == null)
			{
				if (_trackedPlan != null && !Flow.Active)
				{
					Tracker.Reset();
					Pacer.Reset();
				}
				_trackedPlan = null;
				return;
			}
			if (!ReferenceEquals(plan, _trackedPlan))
			{
				_trackedPlan = plan;
				Array.Clear(LastForms);
				_suddenDeathStarted = _matchEndFailed = false;
				Tracker.Reset();
				Pacer.Reset();
				LoggedSounds.Clear();
				_loggedNoStats = false;
			}
			Observe(plan, s);
			if (SuddenDeath.Active)
			{
				if (SuddenDeathCreationPending) return;
				SuddenDeathTracker.Step(Obs, true, Stats);
				var alive = new bool[ResultPlayer.Slots];
				for (int i = 0; i < alive.Length; i++)
					alive[i] = Obs[i].Present && Obs[i].Stocks > 0 && Obs[i].State != MeleeModesNative.StateEliminated;
				int survivor = SuddenDeath.Survivor(alive);
				if (survivor == -1) BeginFailedEnd("Sudden Death ended in a simultaneous KO");
				else if (survivor >= 0)
				{
					var round = new ResultPlayer[ResultPlayer.Slots];
					for (int port = 0; port < round.Length; port++)
					{
						round[port] = new ResultPlayer { Port = port, Present = SuddenDeath.Participants[port], Team = plan.TeamOf[port] };
						SuddenDeathTracker.Fill(round[port], port);
					}
					Standings.Compute(round, Standings.Rules.Stock, SuddenDeathTracker.FrameCount, teams: plan.Teams);
					if (plan.Teams) TeamStandings.Compute(round, Standings.Rules.Stock);
					var players = SuddenDeath.Resolve(survivor, round);
					foreach (var r in players)
						if (r.Present && SuddenDeath.Participants[r.Port])
							r.CharKind = ResultForm(r.CharKind, s, Array.IndexOf(PortOfSlot, r.Port), LastForms[r.Port]);
					_suddenDeathSettled = true;
					Flow.BeginSign(MatchEndSign.Game, players, Standings.Rules.Stock, Tracker.FrameCount,
						"Sudden Death resolved", () => Rng.Next(3), plan.Teams, settled: true);
					Log("Sudden Death winner: P" + (survivor + 1));
				}
				return;
			}
			bool stats = MatchStatsNative.TryBind();
			if (!stats && !_loggedNoStats)
			{
				_loggedNoStats = true;
				Log("this melee_core.dll has no mtb_read_slot_stats (MTB v2.24): KOs, falls and damage are counted by the mod");
			}
			Tracker.Attacker = _localPort;
			Tracker.Step(Obs, CssMatchStart.HudVisible, stats ? Stats : null);
			bool over = false;
			for (int i = 0; i < ResultPlayer.Slots; i++)
				over |= Obs[i].Present && Obs[i].MatchOver;
			if (MeleeModes.AnchorStamina)
			{
				bool fresh = false;
				for (int i = 0; i < ResultPlayer.Slots; i++)
					if (Obs[i].Present && Obs[i].State == MeleeModesNative.StateEliminated && Pacer.NoteEliminated(i))
					{
						fresh = true;
						Log($"P{i + 1} is out: Melee's slow motion (speed {MatchEndTiming.StaminaSlowMoSpeed}) for {Pacer.SlowFramesLeft} game frames");
					}
				if (!fresh)
					Pacer.GameFrame();
			}
			if (Flow.Phase == ResultsPhase.Ending)
			{
				if (over)
					BeginSignNow(MatchEndSign.Game, "the engine ended the match (terminate_match)");
				else if (Flow.EndingStep())
					BeginSignNow(MatchEndSign.Game, $"the engine did not end the match in {ResultsFlow.EndingFallbackFrames} frames");
			}
		}

		/// <summary>Every engine slot's numbers after the step, by PORT (the local player's port for slot 0).</summary>
		private static void Observe(TerrasmashMatchPlan plan, EngineSession s)
		{
			bool[] cpu = new bool[ResultPlayer.Slots];
			for (int i = 0; i < ResultPlayer.Slots; i++)
				cpu[i] = plan.Kinds[i] == PortKind.Cpu;
			_localPort = Math.Max(0, CpuDummyRules.LocalPort(cpu, plan.CharKinds, plan.Port0IsTerrarian));
			Array.Fill(PortOfSlot, -1);
			PortOfSlot[0] = _localPort;
			for (int slot = 1; slot < ResultPlayer.Slots; slot++)
				PortOfSlot[slot] = s.HasOther(slot) ? CpuDummies.PortOfSlot(slot) : -1;
			Array.Clear(Obs, 0, Obs.Length);
			Array.Clear(Stats, 0, Stats.Length);
			bool modes = MeleeModesNative.TryBind(), stats = MatchStatsNative.Available;
			for (int slot = 0; slot < ResultPlayer.Slots; slot++)
			{
				int port = PortOfSlot[slot];
				if (port < 0 || port >= ResultPlayer.Slots)
					continue;
				int form = ReadForm(s, slot);
				if (plan.CharKinds[port] is 18 or 19 && form != 0)
					LastForms[port] = form; // results-remember-form
				if (!modes || MeleeModesNative.ReadSlotMatch(slot, out var m) < 0)
					continue;
				Obs[port] = new SlotObservation
				{
					Present = true,
					State = m.PlayerState,
					Stocks = m.StocksLeft,
					Percent = m.DamageInt,
					HpLeft = m.FlagsB2 != 0 ? m.HpLeft : 0,
					Stamina = m.FlagsB2 != 0,
					StaminaDead = m.StaminaDead != 0,
					MatchOver = m.MatchOver != 0,
				};
				if (stats && MatchStatsNative.ReadSlotStats(slot, out var st) >= 0)
				{
					// the KO table is by engine slot: turned into ports
					int[] bySlot = MatchStatsNative.Kills(st), byPort = new int[6];
					for (int j = 0; j < ResultPlayer.Slots; j++)
						if (PortOfSlot[j] >= 0 && PortOfSlot[j] < 6)
							byPort[PortOfSlot[j]] += bySlot[j];
					Stats[port] = new EngineSlotStats
					{
						Valid = true, Falls = st.Falls, SelfDestructs = st.SelfDestructs, MatchFrames = st.MatchFrames,
						FrameCount = st.FrameCount, Kills = byPort, DamageGiven = st.DamageGiven, DamageTaken = st.DamageTaken,
						PeakDamage = st.PeakDamage, DamageRecovered = st.DamageRecovered,
					};
				}
			}
		}

		/// <summary>True while a STAMINA match with two fighters or more waits for the engine's own end.</summary>
		private static bool StaminaEndPending()
		{
			int present = 0;
			bool over = false;
			for (int i = 0; i < ResultPlayer.Slots; i++)
				if (Obs[i].Present)
				{
					present++;
					over |= Obs[i].MatchOver;
				}
			return present >= 2 && !over && EngineDriver.Active(Main.LocalPlayer);
		}

		/// <summary>
		/// The match of an original mode is over (TerrasmashSystem.MatchOver). True when Melee's end takes it from here (the
		/// caller does nothing more); false when it cannot run (multiplayer, no plan, a mode without a match end): the caller
		/// ends the match the old way.
		/// </summary>
		public static bool RequestEnd(Player p, MatchEndSign sign, string why)
		{
			if (SuddenDeath.Active) return true; // the same slot/team standings decide the extra round in AfterStep
			if (Flow.Active)
				return true;
			if (Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer || p == null || p.whoAmI != Main.myPlayer)
				return false;
			if (!TerrasmashModes.HasMatchEnd(TerrasmashSystem.Mode) || TerrasmashSystem.Plan == null)
				return false;
			if (sign == MatchEndSign.Game && TerrasmashSystem.Mode == TerrasmashMode.Stamina && StaminaEndPending())
			{
				Flow.BeginEnding(why);
				_endingUiTicks = 0;
				Log($"STAMINA: {why}; the match goes on until the engine ends it (Melee: 101 game frames, slow motion)");
				return true;
			}
			BeginSignNow(sign, why);
			return true;
		}

		/// <summary>
		/// br-rounds-results: a Boss Rush ended (every boss beaten, or the players out of lives): the same "GAME!" sign, victory scene
		/// (or the scene of a draw when lost: nobody wins) and START-to-leave panels as an original mode's end, with the run's numbers as
		/// the panels' pages (<see cref="BossRushSummary"/>). True when this took the end over (the caller does nothing more: FinishNow
		/// ends the match and opens the Boss Rush menu again); false when it cannot run (multiplayer, no engine, nobody to show): the
		/// caller ends the match plainly, as before.
		/// </summary>
		public static bool RequestBossRushEnd(Player p, BossRushSummary summary)
		{
			if (Flow.Active)
				return true;
			if (summary == null || Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer || p == null || p.whoAmI != Main.myPlayer)
				return false;
			TerrasmashMatchPlan plan = TerrasmashSystem.Plan;
			if (TerrasmashSystem.Mode != TerrasmashMode.BossRush || plan == null || EngineDriver.GaveUp || EngineDriver.Session?.Ready != true)
				return false;
			ResultPlayer[] players = BuildPlayers(plan);
			TerrarianStock.FillResults(players, Tracker.FrameCount);
			int present = 0;
			foreach (ResultPlayer r in players)
			{
				if (!r.Present)
					continue;
				present++;
				r.Team = 0;   // one side: every human wins (or loses) together
				r.Rank = r.Place = summary.Won ? 0 : 1;
				// the engine's damage counters start again with every re-creation (every round, every KO): the mod's own count of the whole run is the truth
				r.DamageTaken = Tracker.DamageTaken[r.Port];
				r.PeakDamage = Tracker.PeakDamage[r.Port];
				r.EngineStats = false;
			}
			if (present == 0)
				return false;
			CssSystem.StopRoundCountdown();   // review finding A: a run that ends in READY / GO! must not keep the countdown (its layer, its input lock, its hidden HUD) under the results
			Flow.BeginSign(MatchEndSign.Game, players, Standings.Rules.Stock, Tracker.FrameCount, summary.Why, () => Rng.Next(3), teams: true, settled: true, bossRush: summary);
			Pacer.Reset();
			TerrasmashSystem.StopClock();
			Log($"BOSS RUSH {(summary.Won ? "CLEARED" : "OVER")} ({summary.Why}): {summary.BossesBeaten} / {summary.BossesTotal} bosses, time {BossRushSummary.Clock(summary.TotalTicks)}, " +
			    $"{summary.KnockOuts} KO'd, damage dealt {summary.DamageDealt}{(summary.Won || string.IsNullOrEmpty(summary.DefeatedBy) ? "" : ", defeated by " + summary.DefeatedBy)}; " +
			    $"{present} human(s) on the panels, {summary.PageCount} page(s)");
			return true;
		}

		private static void BeginSignNow(MatchEndSign sign, string why)
		{
			if (SuddenDeath.Active || EngineDriver.GaveUp || EngineDriver.Session?.Ready == false)
			{
				BeginFailedEnd(why);
				return;
			}
			TerrasmashMatchPlan plan = TerrasmashSystem.Plan;
			ResultPlayer[] players = BuildPlayers(plan);
			TerrarianStock.FillResults(players, Tracker.FrameCount);
			Standings.Rules rules = TerrasmashSystem.Mode switch
			{
				TerrasmashMode.Time => Standings.Rules.Time,
				TerrasmashMode.Stamina => Standings.Rules.Stamina,
				_ => Standings.Rules.Stock,
			};
			Flow.BeginSign(sign, players, rules, Tracker.FrameCount, why, () => Rng.Next(3), plan?.Teams == true);
			Pacer.Reset();
			TerrasmashSystem.StopClock();
			var parts = new List<string>();
			foreach (ResultPlayer r in players)
				if (r.Present)
					parts.Add($"P{r.Port + 1} {(r.Human ? "human" : "CPU")} kind {r.CharKind}: place {r.Place} rank {r.Rank} score {r.Score}, " +
					          $"stocks {r.Stocks}, KOs {r.TotalKOs}, falls {r.TotalFalls}, SDs {r.SelfDestructs}, out at {r.ElimFrame}, " +
					          $"damage taken {r.DamageTaken}{(r.EngineStats ? " (engine counters)" : " (counted by the mod)")}");
			Log($"{(sign == MatchEndSign.Time ? "TIME!" : "GAME!")} {why}; frame {Tracker.FrameCount}; rules {rules}; " + string.Join("; ", parts));
		}

		private static ResultPlayer[] BuildPlayers(TerrasmashMatchPlan plan)
		{
			var list = new ResultPlayer[ResultPlayer.Slots];
			for (int port = 0; port < ResultPlayer.Slots; port++)
			{
				var r = new ResultPlayer { Port = port, Slot = Array.IndexOf(PortOfSlot, port) };
				list[port] = r;
				if (plan == null || plan.Kinds[port] == PortKind.Closed || plan.CharKinds[port] < 0)
					continue;
				bool local = port == _localPort;
				// a port the engine never had (a human of another controller: no engine slot yet) is not in the standings
				if (!local && !Tracker.Seen(port))
					continue;
				r.Present = true;
				r.Human = plan.Kinds[port] == PortKind.Human;
				int lastForm = ReferenceEquals(plan, _trackedPlan) ? LastForms[port] : 0;
				r.CharKind = ResultForm(plan.CharKinds[port], EngineDriver.Session, r.Slot, lastForm);
				r.Costume = Math.Max(0, plan.Costumes[port]);
				r.Team = plan.TeamOf[port];
				Tracker.Fill(r, port);
			}
			return list;
		}

		private static int ResultForm(int selected, EngineSession s, int slot, int lastForm)
		{
			if (selected is not (18 or 19)) return selected;
			int form = ReadForm(s, slot);
			return form != 0 ? form : lastForm != 0 ? lastForm : selected;
		}

		private static int ReadForm(EngineSession s, int slot)
		{
			if (s == null || slot < 0 || (slot == 0 ? !s.HasFighter || s.LocalDetached : !s.HasOther(slot)))
				return 0;
			MtbFighterState st = slot == 0 ? s.State : s.OtherStates[slot]; // results-read-form-slot
			// Results use the current fighter kind, including for Zelda and Sheik.
			return st.Exists == 0 ? 0 : st.FighterKind switch { 19 => 18, 7 => 19, _ => 0 };
		}

		// ---------------------------------------------------------------- every tick (the UI update runs while the world is paused)

		public override void UpdateUI(GameTime gameTime)
		{
			if (Main.dedServ)
				return;
			_uiTick++;
			if (Main.gameMenu)
			{
				if (Flow.Phase != ResultsPhase.Off)
					ResetAll(dispose: false);
				_pauseThisTick = false;
				return;
			}
			try
			{
				// The safe end keeps the cancel until the screen finishes (a KO or the referee must not re-arm under it).
				if (_matchEndFailed)
					MeleeModes.CancelReentryForEndScreen();
				// A failed engine cannot finish a stock match; leave its arena through the same results cleanup.
				// A draw sign may still start Sudden Death, and a re-entry in flight has to reach the new session's carry.
				bool drawSign = Flow.Phase == ResultsPhase.Sign && Flow.Draw && !_suddenDeathStarted && Flow.BossRush == null;
				// In flight only while the re-creation is still armed. A give-up before BeforeCreateFighters
				// cancels it and leaves the notice empty: the safe end below opens and clears the pending flag.
				bool reentryInFlight = EngineReenter.SuddenDeathReentryInFlight(
					SuddenDeathCreationPending, string.IsNullOrEmpty(EngineDriver.ScreenNotice),
					MeleeModes.FreshMatchPending, MeleeModes.EndScreenCancelled);
				if (SuddenDeathCreationPending && EngineDriver.GaveUp && !string.IsNullOrEmpty(EngineDriver.ScreenNotice))
					BeginFailedEnd("the engine stopped before Sudden Death");
				else if (!_matchEndFailed && LivePlan() != null && (EngineDriver.GaveUp || EngineDriver.Session?.Ready == false) && !drawSign && !reentryInFlight)
					BeginFailedEnd("the engine stopped; the match was ended safely");
				// Engine-step fallback cannot advance if the engine stops stepping during Stamina's ending.
				if (Flow.Phase == ResultsPhase.Ending && ++_endingUiTicks >= 600)
					BeginFailedEnd("the engine stopped during the match end");
				if (Flow.Frozen)
				{
					ReadPads();
					ResultsCue cue = Flow.Phase == ResultsPhase.Sign && Flow.Frame >= MatchEndTiming.SignTicks - 1 && StartSuddenDeath()
						? ResultsCue.None : Flow.Step(Pads);
					Handle(cue);
					if (Flow.Phase == ResultsPhase.Results)
						StepPoses();
					_pauseThisTick = Flow.Frozen;
				}
				else if (Pacer.SlowFramesLeft > 0 && LivePlan() != null)
					_pauseThisTick = !Pacer.RunThisTick();
				else
					_pauseThisTick = false;
				PumpFanfare();
			}
			catch (Exception e)
			{
				// nothing may escape UpdateUI: the end is finished the plain way
				Log("the match end failed, finishing it plainly: " + e);
				if (_matchEndFailed) FinishNow("an error in the results screen");
				else BeginFailedEnd("an error in the match end");
			}
		}

		private static void Handle(ResultsCue cue)
		{
			if (cue == ResultsCue.None)
				return;
			if ((cue & ResultsCue.SignShown) != 0)
				Log($"{(Flow.Sign == MatchEndSign.Time ? "TIME!" : "GAME!")} on screen ({MatchEndTiming.SignTicks} ticks)");
			if ((cue & ResultsCue.SignVoice) != 0)
				Sound(Flow.Sign == MatchEndSign.Time ? MatchEndTiming.TimeVoice : MatchEndTiming.GameVoice);
			if ((cue & ResultsCue.ResultsStart) != 0)
			{
				if (!CssMatchStart.ScreenOpen)
				{
					CssMatchStart.ScreenOpen = true;   // a Melee screen is up: the HUD, key G and the pause menu keep quiet
					_screenOpenByUs = true;
				}
				StartFanfare();
				StartPoses();
				Log($"results: winner P{Flow.Winner + 1}; poses {string.Join(", ", Describe())}");
			}
			if ((cue & ResultsCue.Jingle) != 0)
			{
				Sound(MatchEndTiming.ResultsJingle);
				Sound(MatchEndTiming.ResultsJingle2);
			}
			if ((cue & ResultsCue.WinnerName) != 0 && !Flow.Draw && Flow.Winner >= 0 && Flow.Winner < Flow.Players.Length)
				if (Flow.Players[Flow.Winner].CharKind >= 0) Sound(MatchEndTiming.NameVoice(Flow.Players[Flow.Winner].CharKind));
			if ((cue & ResultsCue.PanelSfx) != 0)
				Sound(MatchEndTiming.PanelSfx);
			if ((cue & ResultsCue.PanelMove) != 0)
				MenuSound(2);
			if ((cue & ResultsCue.Exit) != 0)
				FinishNow(Flow.Why ?? "the results are over");
		}

		private static IEnumerable<string> Describe()
		{
			for (int i = 0; i < Flow.Players.Length; i++)
				if (Flow.Players[i].Present)
					yield return $"P{i + 1} variant {Flow.Variant[i]}{(Poses[i].Ready ? "" : " (no pose file)")}";
		}

		/// <summary>The end of the results: the match is cleaned up and Melee's character screen opens with the same picks.</summary>
		private static void FinishNow(string why)
		{
			TerrasmashMatchPlan plan = TerrasmashSystem.Plan;
			bool bossRush = plan?.Mode == TerrasmashMode.BossRush;   // br-rounds-results: back to the Boss Rush menu, not Melee's character screen
			if (bossRush)
				CssSystem.StopRoundCountdown();   // the same clean state as RequestBossRushEnd left, whatever happened meanwhile, until the menu opens (20 ticks later)
			StopFanfare(now: false);
			ReleasePoses();
			Flow.Finish();
			SuddenDeath.Reset();
			SuddenDeathCreationPending = _suddenDeathSettled = false;
			_suddenDeathStarted = _matchEndFailed = false;
			Pacer.Reset();
			Tracker.Reset();
			_trackedPlan = null;
			_pauseThisTick = false;
			Player p = Main.LocalPlayer;
			TerrasmashSystem.FinishMatch(p, "results: " + why);
			bool opened = false;
			if (CssMatchStart.ScreenOpen && _screenOpenByUs)
				CssMatchStart.ScreenOpen = false;   // CssSystem.Open sets it again
			_screenOpenByUs = false;
			if (Debug.LabSystem.LabMode)
				Log("lab run: the character screen is not opened after the results (the lab cannot press its buttons)");
			else if (bossRush)
			{
				global::MeleeTerraria.Common.BossRush.BossRushSystem.OpenMenuAfterResults();
				opened = true;
			}
			else
			{
				try { opened = CssSystem.Open("after the results", plan); }
				catch (Exception e) { Log("the character screen did not open: " + e.Message); }
			}
			Log($"match end done ({why}); back to {(bossRush ? "the Boss Rush menu (it opens in a moment)" : opened ? "Melee's character screen with the same picks" : "the world (the character screen did not open)")}");
		}

		// ---------------------------------------------------------------- input

		private static void ReadPads()
		{
			MeleeGamepads.PollFresh();
			PortBinding[] ports = MeleeMatchSetup.Current?.Ports;
			KeyboardState k = Keyboard.GetState();
			bool focus = Main.hasFocus;
			for (int port = 0; port < ResultPlayer.Slots; port++)
			{
				int index = ports != null && port < ports.Length ? ports[port].XInputIndex : -1;
				if (port == _localPort && index < 0)
					index = MeleeMatchSetup.ResolveLocalPad(MeleeMatchSetup.Current, MeleeControls.PreferredControllerIndex);
				GamepadSample g = index >= 0 ? MeleeGamepads.Get(index).Unmapped() : default;
				MeleePad pad = g.Connected ? GamepadMapping.ToMeleePad(g, global::MeleeTerraria.Common.UI.Prompts.MenuPad.MapForPad(index)) : default;   // menu-ab: that controller's printed letters
				PadButton b = pad.Buttons;
				bool kb = port == _localPort && focus;
				if (kb)
				{
					if (k.IsKeyDown(Keys.Enter)) b |= PadButton.Start;
					if (k.IsKeyDown(Keys.X) || k.IsKeyDown(Keys.Space)) b |= PadButton.A;
					if (k.IsKeyDown(Keys.Z) || k.IsKeyDown(Keys.Back)) b |= PadButton.B;
					if (k.IsKeyDown(Keys.Left) || k.IsKeyDown(Keys.A)) b |= PadButton.DPadLeft;
					if (k.IsKeyDown(Keys.Right) || k.IsKeyDown(Keys.D)) b |= PadButton.DPadRight;
				}
				PadButton trig = b & ~LastButtons[port];
				int sx = pad.StickX;
				bool right = (trig & PadButton.DPadRight) != 0 || (sx > 56 && LastStickX[port] <= 56);
				bool left = (trig & PadButton.DPadLeft) != 0 || (sx < -56 && LastStickX[port] >= -56);
				Pads[port] = new ResultsPad
				{
					Connected = g.Connected || kb,
					AnyTrigger = (trig & ~PadButton.LR) != 0,
					StartTrigger = (trig & PadButton.Start) != 0,
					ATrigger = (trig & PadButton.A) != 0,
					BTrigger = (trig & PadButton.B) != 0,
					RightTrigger = right,
					LeftTrigger = left,
					StickY = pad.Y,
					HoldB = (b & PadButton.B) != 0,
					HoldX = (b & PadButton.X) != 0,
					HoldY = (b & PadButton.Y) != 0,
				};
				LastButtons[port] = b;
				LastStickX[port] = sx;
			}
			_lastKeys = k;
			// The lab (LabSystem.LabMode: no input reaches the game) is the player who presses a button when the panels wait and
			// START when the pages are live, so a scripted run goes through Melee's whole end with Melee's own timings.
			if (Debug.LabSystem.LabMode && _localPort >= 0 && _localPort < ResultPlayer.Slots)
			{
				Pads[_localPort].Connected = true;
				if (Flow.Phase == ResultsPhase.Results && Flow.State == 2)
					Pads[_localPort].AnyTrigger = true;
				if (Flow.PagesLive && Flow.State == 3 && !Flow.Ready[_localPort])
				{
					Pads[_localPort].StartTrigger = true;
					Pads[_localPort].AnyTrigger = true;
				}
			}
		}

		// ---------------------------------------------------------------- sound and music

		private static void Sound(int id)
		{
			if (id < 0)
				return;
			ICssSoundSink sink = CssMatchStart.Sound;
			if (sink != null)
			{
				try
				{
					sink.PlaySound(id, 0);
					return;
				}
				catch (Exception e)
				{
					Log($"sound 0x{id:X} failed in the audio piece: {e.Message}");
				}
			}
			if (LoggedSounds.Add(id))
				Log($"sound 0x{id:X} requested: no Melee 'play this id' path is registered yet (CssMatchStart.Sound), silent like the countdown's voices");
		}

		private static void MenuSound(int which)
		{
			try { CssMatchStart.Sound?.PlayMenuSound(which); }
			catch (Exception) { }
		}

		public static bool MixingResultAudio => Flow.Phase == ResultsPhase.Results;

		/// <summary>controllers-screen: the results screen is up (the menus' mouse hand is its cursor).</summary>
		public static bool ResultsScreenUp => Flow.Phase == ResultsPhase.Results;
		private static float FanfareGain => ResultsAudioMix.Music(Main.musicVolume,
			ResultsConfig.Get?.FanfareVolume ?? 1f,
			Main.soundVolume * (ModContent.GetInstance<Audio.MeleeAudioConfig>()?.Volume ?? 1f));

		private static void StartFanfare()
		{
			StopFanfare(now: true);
			if (Flow.Draw || ResultsConfig.Get?.VictoryFanfare == false || Flow.Winner < 0 || Flow.Winner >= Flow.Players.Length)
				return;
			if (Flow.Players[Flow.Winner].CharKind < 0) return;
			string file = MatchEndTiming.VictoryTheme(Flow.Players[Flow.Winner].CharKind);
			if (file == null)
				return;
			string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ModContent.GetInstance<EngineConfig>()?.MeleeFilesDir);
			_fanfare = CssMusic.TryOpen(Path.Combine(dir, file), out string why);
			if (_fanfare == null)
			{
				Log("no victory fanfare: " + why);
				return;
			}
			try
			{
				_fanfare.Play(FanfareGain);
				Log($"victory fanfare {file} ({_fanfare.Stream.SampleRate} Hz)");
			}
			catch (Exception e)
			{
				Log("the victory fanfare failed: " + e.Message);
				_fanfare.Dispose();
				_fanfare = null;
			}
		}

		private static void PumpFanfare()
		{
			if (_fanfare == null)
				return;
			try
			{
				float vol = FanfareGain;
				_fanfare.Update(vol, Main.hasFocus || Main.instance.IsActive);
			}
			catch (Exception e)
			{
				Log("the victory fanfare stopped: " + e.Message);
				_fanfare.Dispose();
			}
			if (_fanfare.Finished)
				_fanfare = null;
		}

		private static void StopFanfare(bool now)
		{
			if (_fanfare == null)
				return;
			if (now)
			{
				_fanfare.Dispose();
				_fanfare = null;
			}
			else
				_fanfare.FadeOut(30);
		}

		/// <summary>Save and exit: the victory fanfare stops on this thread.</summary>
		internal static void StopForQuit() => StopFanfare(now: true);

		// ---------------------------------------------------------------- detours

		private static bool PauseWhileEnding(On_Main.orig_CanPauseGame orig)
			=> orig() || (_pauseThisTick && Main.netMode == NetmodeID.SinglePlayer && !Main.gameMenu);

		private static void NoInventoryWhileFrozen(On_Player.orig_ToggleInv orig, Player self)
		{
			if (Flow.Frozen)
				return;
			orig(self);
		}

		private static void SilenceWhileFrozen(On_Main.orig_UpdateAudio_DecideOnNewMusic orig, Main self)
		{
			orig(self);
			if (Flow.Frozen)
				Main.newMusic = 0;
		}

		private static void SilenceWhileFrozenTow(On_Main.orig_UpdateAudio_DecideOnTOWMusic orig, Main self)
		{
			orig(self);
			if (Flow.Frozen)
				Main.newMusic = 0;
		}

		// ---------------------------------------------------------------- drawing

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			if (Main.dedServ)
				return;
			if (Flow.Phase == ResultsPhase.Sign)
			{
				int index = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
				var layer = new LegacyGameInterfaceLayer("MeleeTerraria: Match End", DrawSign, InterfaceScaleType.None);
				if (index >= 0)
					layers.Insert(index, layer);
				else
					layers.Add(layer);
			}
			else if (Flow.Phase == ResultsPhase.Results)
			{
				foreach (GameInterfaceLayer layer in layers)
					layer.Active = false;
				layers.Add(new LegacyGameInterfaceLayer("MeleeTerraria: Results", DrawResults, InterfaceScaleType.None));
			}
		}

		/// <summary>agent:ans-camera (row 24): 4:3 only in the 4:3 modes (a 4:3 screen, or Camera > Aspect ratio 4:3), 16:9 otherwise,
		/// exactly as before (MeleeCameraSystem.MenuViewport).</summary>
		private static CssView View()
		{
			PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
			int w = pp.BackBufferWidth, h = pp.BackBufferHeight;
			PixelRect r = global::MeleeTerraria.Common.Camera.MeleeCameraSystem.MenuViewport(w, h);
			if (r.Width > 0 && r.Height > 0)
				return new CssView(r.X, r.Y, r.Width, r.Height);
			return CssView.ForBackbuffer(w, h);
		}

		private static CssSpriteBatchCanvas Canvas()
		{
			string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Results(ResultsConfig.Get?.ConvertedResultsFolder);
			if (_assets == null || !string.Equals(dir, _assetsDir, StringComparison.OrdinalIgnoreCase))
			{
				_canvas?.Dispose();
				_assets?.Dispose();
				_assetsDir = dir;
				_assets = new CssAssets(dir);
				_assets.BeginLoad();
				_canvas = new CssSpriteBatchCanvas(Main.spriteBatch, Main.graphics.GraphicsDevice, _assets, new CssTerrariaFont());
			}
			if (!_assets.Completed)
				_assets.TryComplete(Main.graphics.GraphicsDevice);
			return _canvas;
		}

		/// <summary>Starts decoding the converted pictures early (the match start), so the sign has them when it comes.</summary>
		public override void PostUpdateEverything()
		{
			if (!Main.dedServ && LivePlan() != null && _assets == null)
				Canvas();
		}

		private static bool DrawSign()
		{
			try
			{
				ResultsPainter.DrawSign(Canvas(), Flow, View());
			}
			catch (Exception e)
			{
				Log("the sign could not be drawn: " + e.Message);
			}
			return true;
		}

		private static bool DrawResults()
		{
			try
			{
				PresentationParameters pp = Main.graphics.GraphicsDevice.PresentationParameters;
				ButtonMap map = global::MeleeTerraria.Common.UI.Prompts.MenuPad.Map();
				ResultsPainter.DrawResults(Canvas(), Flow, View(), pp.BackBufferWidth, pp.BackBufferHeight, Pictures, MenuButtonHints.Results(map));
				global::MeleeTerraria.Common.UI.Prompts.MenuHandSystem.DrawOver();   // controllers-screen: the mouse hand, last
			}
			catch (Exception e)
			{
				Log("the results could not be drawn: " + e.Message);
				_canvas?.Unclip();
			}
			return true;
		}

		private sealed class PosePictures : IPosePictures
		{
			public bool Draw(int which, float x, float y, float w, float h)
			{
				RenderTarget2D rt = which >= 0 && which < Rts.Length ? Rts[which] : null;
				if (rt == null || rt.IsDisposed || !_rtDrawn[which])
					return false;
				Main.spriteBatch.Draw(rt, new Rectangle((int)x, (int)y, (int)w, (int)h), Color.White);
				return true;
			}
		}

		private static readonly bool[] _rtDrawn = new bool[8];

		// ---------------------------------------------------------------- the poses

		private static string ModelsDir()
		{
			var cfg = ModContent.GetInstance<EngineConfig>();
			return global::MeleeTerraria.Common.Configs.TerrasmashLocations.Models(cfg?.ModelsDir);
		}

		private static void StartPoses()
		{
			ReleasePoses();
			string dir = Path.Combine(global::MeleeTerraria.Common.Configs.TerrasmashLocations.Results(ResultsConfig.Get?.ConvertedResultsFolder), "poses");
			GraphicsDevice gd = Main.graphics.GraphicsDevice;
			for (int port = 0; port < Flow.Players.Length && port < ResultPlayer.Slots; port++)
			{
				ResultPlayer r = Flow.Players[port];
				if (!r.Present)
					continue;
				string code = Fighters.MeleeRoster.CodeOfCss(r.CharKind);
				if (code == null)
					continue;
				if (!PoseFiles.TryGetValue(code, out MtraFile f))
				{
					f = MtraFile.Load(Path.Combine(dir, code + ".mtra"), out string why);
					if (f == null)
						Log("no results pose for " + code + ": " + why);
					PoseFiles[code] = f;
				}
				if (f == null)
					continue;
				try
				{
					string suffix = CssCostume.FileSuffixByCode(code, r.Costume);
					string path = Path.Combine(ModelsDir(), code, $"Pl{code}{suffix}.mtbm");
					if (!File.Exists(path))
						path = Path.Combine(ModelsDir(), code, $"Pl{code}Nr.mtbm");
					Models[port] = File.Exists(path) ? MtbmModel.Load(path, gd) : null;
					if (Models[port] == null)
						Log("no model for the results pose: " + path);
				}
				catch (Exception e)
				{
					Models[port] = null;
					Log($"the results model of {code} did not load: {e.Message}");
				}
				Poses[port].Start(f, Flow.Variant[port]);
				if (PosePlayer.NeedsNeutralPose(r.CharKind))
					Poses[port].StartNeutral(f);
			}
		}

		private static void StepPoses()
		{
			for (int port = 0; port < ResultPlayer.Slots; port++)
			{
				if (!Poses[port].Ready)
					continue;
				foreach (int[] e in Poses[port].Step())
					Sound(e[1] == 5 && e[3] >= 0 && Rng.Next(2) == 1 ? e[3] : e[2]);
			}
		}

		private static void ReleasePoses()
		{
			for (int i = 0; i < Models.Length; i++)
			{
				Models[i]?.Dispose();
				Models[i] = null;
				Poses[i].Start(null, 4);
			}
			Array.Clear(_rtDrawn, 0, _rtDrawn.Length);
		}

		/// <summary>Main.OnPreDraw (outside any SpriteBatch): this frame's poses into their render targets.</summary>
		private static void RenderPoses(GameTime gameTime)
		{
			if (Flow.Phase != ResultsPhase.Results || Main.dedServ)
				return;
			GraphicsDevice gd = Main.graphics.GraphicsDevice;
			BlendState blend = gd.BlendState;
			DepthStencilState depth = gd.DepthStencilState;
			RasterizerState raster = gd.RasterizerState;
			SamplerState s0 = gd.SamplerStates[0];
			try
			{
				_poseRenderer ??= new PoseRenderer(gd);
				_poseRenderer.ModelsDir = ModelsDir();
				CssView v = View();
				bool shot = Flow.State < 1;
				int winners = 0;
				for (int i = 0; i < Flow.Players.Length; i++)
					if (Flow.Players[i].Present && Flow.Players[i].Rank == 0)
						winners++;
				int widx = 0;
				for (int port = 0; port < ResultPlayer.Slots && port < Flow.Players.Length; port++)
				{
					ResultPlayer r = Flow.Players[port];
					PosePlayer pp = Poses[port];
					bool isWinner = r.Present && r.Rank == 0;
					if (!r.Present || !pp.Ready || Models[port] == null)
						continue;
					if (shot)
					{
						if (!isWinner)
							continue;
						int which = 4 + port;
						int w = Math.Clamp((int)v.Width, 64, 1280), h = Math.Clamp((int)(w * v.Height / Math.Max(1f, v.Width)), 36, 720);
						RenderTarget2D rt = Target(which, w, h);
						var (eye, target) = ResultsCamera.Winner(pp.File, pp.Variant, winners, widx++);
						_rtDrawn[which] = _poseRenderer.Draw(Models[port], pp.File, pp.Current, pp.Frame, ResultsCamera.ModelScale(pp.File, pp.Variant, 0),
						                                     eye, target, ResultsCamera.FullProjection(w / (float)h), rt, pp);
					}
					else
					{
						var box = ResultsPainter.ModelBox(v, port);
						int h = Math.Clamp((int)box.H, 32, 608), w = Math.Max(16, h * 100 / 152);
						RenderTarget2D rt = Target(port, w, h);
						var (eye, target) = ResultsCamera.Panel(pp.File, pp.Variant, r.Rank);
						_rtDrawn[port] = _poseRenderer.Draw(Models[port], pp.File, pp.Current, pp.Frame, ResultsCamera.ModelScale(pp.File, pp.Variant, r.Rank),
						                                    eye, target, ResultsCamera.PanelProjection(), rt, pp);
					}
				}
			}
			catch (Exception e)
			{
				Log("the results poses could not be drawn (no 3D poses this time): " + e.Message);
				ReleasePoses();
			}
			finally
			{
				gd.BlendState = blend;
				gd.DepthStencilState = depth;
				gd.RasterizerState = raster;
				gd.SamplerStates[0] = s0;
			}
		}

		private static RenderTarget2D Target(int which, int w, int h)
		{
			RenderTarget2D rt = Rts[which];
			if (rt == null || rt.IsDisposed || rt.Width != w || rt.Height != h)
			{
				rt?.Dispose();
				rt = new RenderTarget2D(Main.graphics.GraphicsDevice, w, h, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
				Rts[which] = rt;
			}
			return rt;
		}
	}
}
