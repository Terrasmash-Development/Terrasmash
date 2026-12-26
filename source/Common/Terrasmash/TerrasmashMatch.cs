// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Results;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// The match in progress: which mode plays, Terrasmash's instant respawn, the TIME clock, and the match end of the
	/// original modes (docs/TERRASMASH_MODES.md). The numbers (HP, stocks, the KO) stay the engine's, through
	/// Common/Modes; this class only answers what the mode asks for.
	///
	/// R07: every KO'd slot (P1-P4, each on its own clock) comes back 3 s after its KO (LocalRespawn.RespawnDelaySteps engine
	/// steps; a paused engine does not step), while the engine's own collapse and KO voice play. With a living local partner,
	/// LocalRespawn revives only dead slots in place near the nearest one (on that partner's own feet when no safe spot was found in
	/// those 3 s) and SyncLocalRespawn publishes slot 0's new feet to the host without a re-creation. With nobody alive, the
	/// fallback is the world spawn platform (bed if it still stands, else the world spawn), not the corpse and not a skipped life.
	/// A Terraria death that still arrives (PreKill) is cancelled and answered the same way; in STOCK / TIME / STAMINA it ends
	/// the match instead (TerrariaDeathRule: never Terraria's death in any mode, D-user-melee-match-end).
	/// </summary>
	public class TerrasmashSystem : ModSystem
	{
		/// <summary>The mode of the match in progress (Terrasmash until a start says otherwise).</summary>
		public static TerrasmashMode Mode { get; private set; } = TerrasmashModes.Default;

		/// <summary>
		/// Stores the match mode, then applies the cheat rule. Entering STOCK, TIME, STAMINA or BOSS RUSH turns every
		/// cheat off and saves it off. Staying in Terrasmash, or coming back to it, does not turn one on.
		/// </summary>
		private static void AssignMode(TerrasmashMode next)
		{
			TerrasmashMode from = Mode;
			Mode = next;
			CheatSession.OnModeChanged(from, next);
		}

		/// <summary>The plan the last start used (null before the first start).</summary>
		public static TerrasmashMatchPlan Plan { get; private set; }

		/// <summary>True while Terrasmash answers a stamina KO itself (Common/Modes then keeps its own KO notice quiet).</summary>
		public static bool HandlesStaminaKO => Mode == TerrasmashMode.Terrasmash && EngineConfig.Enabled;

		/// <summary>
		/// The match's clock (0 = no clock). Melee's rule (gm_80167BC8, gmvs.c 898-912): TIME runs one only with a time limit
		/// (0 = "None": no clock, no time-out); STOCK only with a stock time limit (Melee's stock_time_limit, default None: the
		/// screen's STOCK has none; key G's match takes ModesConfig.TimeLimitSeconds). It is Melee's own timer (MeleeMatchTimer:
		/// gmvs.c's start values, fn_8016CD98's count, gm_GetMatchOutcome's time-out test), counted once per game frame from the
		/// moment the HUD comes on (hud_enabled, set by the GO sign's end: CssMatchStart.HudVisible, the same gate as the HUD's
		/// own HudClock), so "TIME!" comes after exactly 60 x limit frames, the frame the display reads 0:00.00 (agent:match-end;
		/// before it, the count started at InputOn, 40 frames earlier, and TIME! came with the HUD at 00:00.67).
		/// </summary>
		public static readonly MeleeMatchTimer Timer = new();

		/// <summary>Frames left of the match's clock (0 = no clock or time up).</summary>
		public static int ClockFrames => Timer.FramesLeft;

		// Over once TIME! was said, not when this count reads zero: the HUD's timer decides, and it is a tick behind or started again.
		public static bool ClockRunning => Timer.Enabled && _clockStarted && !_timeUpSaid;


		/// <summary>Respawns Terrasmash performed since the match started.</summary>
		public static int Respawns { get; private set; }

		private static bool _respawnPending, _platformPending, _clockStarted, _timeUpSaid, _timeUp;
		private static int _creationSeen = -1, _platformWait;

		/// <summary>Ticks the platform entry waits for a re-creation before using the in-place respawn instead.</summary>
		public const int MaxPlatformWaitTicks = 6;
		private static Action<Player, EngineSession> _afterStep;
		private static Action<bool> _onAnchor;

		/// <summary>Where the next respawn goes (world feet pixel) and the platform above it; set when the respawn is requested.</summary>
		private static Vector2 _respawnFeet, _respawnPlatform;

		public override void PostSetupContent()
		{
			// Subscribed after ModesSystem.Load: MeleeModes.OnAfterStep reads the slot first, this reacts to it.
			_afterStep = AfterStep;
			EngineDriver.AfterStep += _afterStep;
			_onAnchor = OnAnchorChanged;
			MeleeModes.AnchorChanged += _onAnchor;
		}

		private static void OnAnchorChanged(bool active)
		{
			if (active)
			{
				_anchorFightOver = _anchorEndPending = false;   // R09: a new fight on the anchor
				// Key G's arena (no match from the screen): Smash rules with ModesConfig's timer, which now ends the match like
				// Melee's stock time limit. A screen's match calls Begin right after placing its anchor and sets its own clock.
				if (Mode == TerrasmashMode.Terrasmash)
				{
					var cfg = ModContent.GetInstance<ModesConfig>();
					LatchNumbers(null, cfg); // oo4-anchor: key G's arena is a match of its own
					Timer.Start(TerrasmashModes.TimeLimitFor(cfg?.TimeLimitSeconds ?? 0));
					_clockStarted = Timer.Enabled;
					_timeUpSaid = _timeUp = false;
				}
				return;
			}
			if (TerrasmashModes.Arena(Mode) == ArenaKind.MapAnchor)
				EndMatch("the arena anchor was removed");
			if (Plan?.Mode != TerrasmashMode.Terrasmash)
				MatchNumbers.Release();   // free play again (an ended match leaves its plan behind)
			Timer.Stop();
			_clockStarted = false;
		}

		public override void Unload()
		{
			InfiniteAirJumps.Clear();
			if (_afterStep != null)
				EngineDriver.AfterStep -= _afterStep;
			if (_onAnchor != null)
				MeleeModes.AnchorChanged -= _onAnchor;
			_afterStep = null;
			_onAnchor = null;
			MatchNumbers.Release();
			AssignMode(TerrasmashModes.Default);
			Plan = null;
			CpuEnemySession.Clear();
		}

		public override void OnWorldLoad() => Reset();

		public override void OnWorldUnload()
		{
			Reset();
			CpuEnemySession.Clear();
		}

		private static void Reset()
		{
			InfiniteAirJumps.Clear();
			LocalRespawn.ResetSearch();
			MatchNumbers.Release();
			_engineWasOn = false;
			AssignMode(TerrasmashModes.Default);
			Plan = null;
			_respawnPending = _platformPending = _clockStarted = _timeUpSaid = _timeUp = false;
			_deathEndsMatch = false;
			_anchorFightOver = _anchorEndPending = false;
			Timer.Stop();
			Respawns = 0;
			_creationSeen = -1;
			_platformWait = 0;
			_aloneReady = false;
			CaptureCpuEnemies();
		}

		/// <summary>The Experimental page's "CPUs vs enemies" option as it stands now (false when the config is missing). The character screen reads it when it opens; a session captures it at Start.</summary>
		public static bool CpuEnemiesOption => ModContent.GetInstance<ExperimentalConfig>()?.TerrasmashCpuEnemies == true;

		/// <summary>The CPU-vs-enemy option, read once for this session. Off, or any mode but Terrasmash, leaves the gate closed.</summary>
		private static void CaptureCpuEnemies()
		{
			CpuEnemySession.Capture(CpuEnemiesOption, Mode == TerrasmashMode.Terrasmash);
		}

		/// <summary>Cancel pending Melee KOs and plans when vanilla play is selected.</summary>
		internal static void ReleaseForTerrarian() => Reset();

		internal static void ReleaseLocalForTerrarian()
		{
			LocalRespawn.ForgetLocal();
			_respawnPending = _platformPending = _deathEndsMatch = false;
			_platformWait = 0;
		}

		/// <summary>The damage mode Terrasmash plays (Begin picks it): stamina HP, or the optional percent variant.</summary>
		private static MeleeDamageMode TerrasmashDamageMode(ModesConfig cfg) => cfg?.PercentKO == true ? MeleeDamageMode.PercentKO : MeleeDamageMode.Stamina;

		/// <summary>
		/// terrarian-p1: the Terrarian's character-screen Start creates the partners (engine slots 1..3) BEFORE anything is published,
		/// so that a creation that fails leaves the match that was up as it was. That creation reads the plan and the rules the way a
		/// match start's creation does (CpuDummies.WorldPlan for the partners and their places, MeleeModes.BeforeCreateFighters for the
		/// teams and the damage mode), so for the length of that one creation the new Terrasmash plan stands in for the published one.
		/// Dispose puts the published plan, mode and picked damage mode back, whatever happened; <see cref="Begin"/> then publishes the
		/// same plan when the start goes on. Only for a Terrasmash plan with no arena up (TerrarianStart refuses a start with partners
		/// while an arena is up, so no anchor, Final Destination or Boss Rush is ever ended before the partners exist).
		/// </summary>
		internal static CreationStage StageForCreation(TerrasmashMatchPlan plan)
		{
			var stage = new CreationStage(Plan, Mode, MeleeModes.PickedMode, MatchNumbers.Save());
			LatchNumbers(plan, ModContent.GetInstance<ModesConfig>());
			plan.ExcludeTerrasmashCpus();
			plan.LatchDirectInput(MeleeControls.DirectOption);
			Plan = plan; // tp1-stage
			Mode = plan.Mode;
			MeleeModes.SetMode(TerrasmashDamageMode(ModContent.GetInstance<ModesConfig>()));
			return stage;
		}

		/// <summary>What <see cref="StageForCreation"/> replaced; Dispose puts it back.</summary>
		internal readonly struct CreationStage : IDisposable
		{
			private readonly TerrasmashMatchPlan _plan;
			private readonly TerrasmashMode _mode;
			private readonly MeleeDamageMode? _picked;
			private readonly MatchNumbers.Values? _numbers;

			internal CreationStage(TerrasmashMatchPlan plan, TerrasmashMode mode, MeleeDamageMode? picked, MatchNumbers.Values? numbers)
			{
				_numbers = numbers;
				_plan = plan;
				_mode = mode;
				_picked = picked;
			}

			public void Dispose()
			{
				Plan = _plan;
				Mode = _mode;
				MeleeModes.RestorePickedMode(_picked);
				MatchNumbers.Restore(_numbers);
			}
		}

		/// <summary>
		/// A match starts with this plan (the select screen's Start, after the stage select for the original modes).
		/// Applies the mode through Common/Modes: Terrasmash and STAMINA pick stamina HP (Terrasmash never places an
		/// anchor: the whole world is the arena); STOCK and TIME play the engine's stock rules around the anchor the plan
		/// carries. The caller places the anchor itself (MeleeModes.PlaceAnchor) and builds Final Destination when asked.
		/// </summary>
		public static void Begin(TerrasmashMatchPlan plan)
		{
			KeyboardFighter.NoteMatch(); // g76: the port-1 hint may show once for this match
			// Terrasmash started while an original mode's match is on (the screen reopened mid-match): that match ends first,
			// with its Final Destination (Begin's RemoveAnchor below would not, the mode being Terrasmash already).
			if (plan.Mode == TerrasmashMode.Terrasmash && TerrasmashModes.Arena(Mode) == ArenaKind.MapAnchor)
				EndMatch("a Terrasmash match starts");
			plan.ExcludeBossRushCpus();
			// cpu-focus phase A: the CPU ports the screen kept for the option are kept only while the option is still on at Start (it was turned off
			// in between: Terrasmash has no CPU, as with the option off). The session below captures the same live value.
			plan.TerrasmashCpus &= CpuEnemiesOption;
			plan.ExcludeTerrasmashCpus();
			plan.LatchDirectInput(MeleeControls.DirectOption);   // read once per plan: switching it mid-match must not freeze P2-P4
			Plan = plan;
			// g63: if a match is already paused, the real clock is saved. Write this plan's noon or midnight now. The first
			// match is not paused yet; MatchEnvironmentSystem.Begin writes it after the save, on the next tick.
			MatchEnvironmentSystem.ApplyStageTimeIfPaused();
			InfiniteAirJumps.Clear();
			AssignMode(plan.Mode);
			CaptureCpuEnemies();
			_respawnPending = _platformPending = false;
			LocalRespawn.ResetSearch();   // R07: a new plan's participants start with no KO, nor one still owed (percent, Terraria death)
			_aloneReady = false;
			_timeUpSaid = _timeUp = false;
			Respawns = 0;
			_creationSeen = EngineDriver.Session?.Spawns ?? -1;
			var cfg = ModContent.GetInstance<ModesConfig>();
			ResultsSystem.NewMatch(); // oo2-begin
			// The plan's time limit (the screen: STOCK 0, TIME its Custom Rules value), else ModesConfig's (a lab plan).
			int clockSeconds = plan.TimeLimitSeconds >= 0 ? plan.TimeLimitSeconds : cfg?.TimeLimitSeconds ?? 0;
			switch (Mode)
			{
				case TerrasmashMode.Terrasmash:
					MeleeModes.RemoveAnchor();
					// HP by default; the optional percent variant (ModesConfig.PercentKO) keeps the modes piece's own respawn.
					MeleeModes.SetMode(TerrasmashDamageMode(cfg));
					Timer.Stop();
					_clockStarted = false;
					break;
				case TerrasmashMode.Stamina:
					// Melee's Stamina on the anchor: HP and one life with Final Destination's blast zones (not stocks).
					MeleeModes.SetMode(MeleeDamageMode.Stamina);
					MeleeModes.SetAnchorStamina(true);
					Timer.Stop();
					_clockStarted = false;
					break;
				case TerrasmashMode.BossRush:
					// g16 / v2.1: the engine holds the end (MeleeModes: EndHold) and the encounter director ends the match. Stamina mode =
					// Melee's Stamina on the anchor (as the STAMINA case above); Stock mode (the default) = Melee's stock rules on the
					// anchor (percent, knockback, the engine's own stocks and respawn), the run's lives being the plan's stocks.
					if (plan.BossRush?.StaminaMode == true)
					{
						MeleeModes.SetMode(MeleeDamageMode.Stamina);
						MeleeModes.SetAnchorStamina(true);
					}
					else
					{
						MeleeModes.ClearPickedMode();
						MeleeModes.SetAnchorStamina(false);
					}
					Timer.Stop();
					_clockStarted = false;
					BossRush.BossRushSystem.BeginRun(plan);
					break;
				case TerrasmashMode.Stock:
				case TerrasmashMode.Time:
					// Both play the engine's stock rules; the clock is TIME's limit, or STOCK's stock time limit (none from the screen).
					MeleeModes.ClearPickedMode();
					MeleeModes.SetAnchorStamina(false);
					Timer.Start(TerrasmashModes.TimeLimitFor(clockSeconds));
					_clockStarted = false;
					break;
			}
			LatchNumbers(plan, cfg); // oo4-begin: after the switch, which may remove an anchor
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[terrasmash] match begins: " + plan +
				(TerrasmashModes.UsesStocks(Mode) ? $"; {MatchNumbers.Stocks(cfg?.Stocks ?? 0)} stocks, {(ClockFrames > 0 ? $"clock {ClockFrames / 60} s" : "no clock")}" : ""));
		}

		/// <summary>
		/// The select screen's countdown reached GO's input (or the match starts without a countdown): the clock is armed. It
		/// counts from the frame the HUD comes on (CssMatchStart.HudVisible: the end of GO, Melee's hud_enabled), like HudClock.
		/// </summary>
		public static void StartClock() => _clockStarted = Timer.Enabled && TerrasmashModes.Arena(Mode) == ArenaKind.MapAnchor;

		/// <summary>The match end stops the clock (Melee frees it: fn_8016C7F0's ifTime_FreeCountdown).</summary>
		public static void StopClock() => _clockStarted = false;

		/// <summary>
		/// One game frame of the clock (fn_8016CD98), then gm_GetMatchOutcome's test before the next: TIME!. The test is the
		/// HUD's own timer whenever it runs (HudSystem.TimeOut, agent:hud-fix: the timer the player sees, from the engine's start
		/// lock + GO's 40 frames, not restarted by a re-creation that carries the life), so "TIME!" comes with the HUD at 0:00.00
		/// (match frame 60 x limit + 1); this class's own MeleeMatchTimer (same rule, counted under CssMatchStart.HudVisible) only
		/// decides when the HUD's timer does not run (the HUD's clock off, the C# fighter).
		/// </summary>
		private static void CountClock(Player p)
		{
			if (!_clockStarted || !Timer.Enabled || ResultsSystem.Active)
				return;
			if (CssMatchStart.HudVisible)
				Timer.Count();
			bool hud = UI.Hud.HudSystem.ClockEnabled && UI.Hud.HudSystem.TimerRunning;
			// Both tests are true for one frame only: remembered. TIME! waits for a held P1, the results would be written without him.
			_timeUp |= hud ? UI.Hud.HudSystem.TimeOut : Timer.TimeUp;
			if (_timeUp && !_timeUpSaid && !EngineDriver.LocalHeld)
			{
				_timeUpSaid = true;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] TIME! ({(hud ? $"the HUD's timer: frame count {UI.Hud.HudSystem.ClockFrameCount}, " : "")}" +
					$"{Timer.Counted} frames counted here, limit {Timer.Limit} s)");
				MatchOver(p ?? Main.LocalPlayer, "TIME! The match is over.", TimeUpWhy);
			}
		}

		/// <summary>The why of a TIME! end (MatchOver shows the "TIME!" sign for it).</summary>
		public const string TimeUpWhy = "the time limit ran out";

		/// <summary>The numbers the match plays with (MatchNumbers), from the plan (null: key G's arena) over ModesConfig.</summary>
		private static void LatchNumbers(TerrasmashMatchPlan plan, ModesConfig cfg)
		{
			if (cfg != null)
				MatchNumbers.Latch(plan?.Stocks ?? -1, plan?.TimeLimitSeconds ?? -1, cfg.Stocks, cfg.TimeLimitSeconds, cfg.StaminaHp);
		}

		/// <summary>
		/// The match of an original mode is over (the last stock, the stamina KO, or TIME's clock; play-test round M2/M3): the
		/// notice, then the player goes back to the spawn point (the Terrasmash respawn spot: bed if valid, else the world
		/// spawn) on the respawn platform with a fresh life, Final Destination goes and the anchor goes, and Terrasmash plays
		/// again. NEVER Terraria's death: Player.KillMe drops the coins (softcore), the items (mediumcore) and, in hardcore,
		/// deletes the character (tModLoader IL, Player.KillMe IL_02FE..IL_031F: DropItems + KillMeForGood); the installed
		/// code killed the player and Terrasmash's PreKill turned it into a respawn anyway.
		/// Melee's end (agent:match-end, D-user-melee-match-end): an original mode's match goes to Common/UI/Results
		/// (ResultsSystem.RequestEnd: "GAME!" / "TIME!", the victory poses, the results, then FinishMatch and Melee's character
		/// screen); the notice is only logged then. Only when that cannot run (multiplayer, key G's arena, no plan) the match
		/// ends here at once, as before (FinishMatch).
		/// </summary>
		public static void MatchOver(Player p, string notice, string why)
		{
			InfiniteAirJumps.Clear();
			if (p == null || p.whoAmI != Main.myPlayer)
				return;
			if (ResultsSystem.Active)
				return;   // Melee's end is already running: it finishes the match itself
			if (Mode == TerrasmashMode.BossRush)
			{
				// g16: no Melee results for the boss rush (there is no standing between fighters): the match ends at once.
				FinishMatch(p, why, notice);
				return;
			}
			if (TerrasmashModes.HasMatchEnd(Mode) && TerrasmashModes.Arena(Mode) == ArenaKind.MapAnchor &&
			    ResultsSystem.RequestEnd(p, why == TimeUpWhy ? MatchEndSign.Time : MatchEndSign.Game, why))
			{
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] match over ({why}): Melee's end{(string.IsNullOrEmpty(notice) ? "" : " (notice: " + notice + ")")}");
				return;
			}
			FinishMatch(p, why, notice);
		}

		/// <summary>
		/// Ends the match now (after Melee's results, or when they cannot run): the notice goes to client.log (the chat only when a
		/// Boss Rush stopped and nothing else will say so), the player back to the spawn point
		/// (the Terrasmash respawn spot) on the respawn platform with a fresh life, Final Destination and the anchor gone, the
		/// world's match environment restored on its next tick (MatchEnvironmentSystem), Terrasmash again.
		/// </summary>
		public static void FinishMatch(Player p, string why, string notice = null)
		{
			if (p == null || p.whoAmI != Main.myPlayer)
				return;
			if (!string.IsNullOrEmpty(notice))
			{
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[terrasmash] " + notice);
				// GAME!, TIME! and a Boss Rush win are the results screen (or the world going back to the spawn). Only a run
				// that stopped because it could not continue has no other sentence.
				if (!Main.dedServ && notice.StartsWith("BOSS RUSH STOPPED", StringComparison.Ordinal))
					Main.NewText(notice, new Color(255, 120, 90));
			}
			if (TerrarianStock.Active)
			{
				EndMatch(why);
				return;
			}
			RequestRespawn(p, "match over: " + why, quiet: true);
			PerformRespawnIfPending(p);               // now, before Final Destination's floor goes (the world may be paused)
			if (MeleeModes.AnchorActive)
				MeleeModes.RemoveAnchor();            // AnchorChanged(false): EndMatch (original modes) and the FD removal
			EndMatch(why);                             // a no-op when the anchor's event already ended it
		}

		/// <summary>The match of an original mode is over (GAME!): Final Destination goes, the anchor goes, back to Terrasmash.</summary>
		public static void EndMatch(string why)
		{
			InfiniteAirJumps.Clear();
			if (TerrasmashModes.Arena(Mode) != ArenaKind.MapAnchor)
				return;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[terrasmash] match over: " + why);
			if (Mode == TerrasmashMode.BossRush)
				BossRush.BossRushSystem.OnMatchEnded(why);   // g16: the run's own NPCs go (idempotent; a no-op when the run ended itself)
			TerrarianStock.Finish();
			FinalDestinationWorld.RemoveIfPlaced(why);
			AssignMode(TerrasmashModes.Default);
			Timer.Stop();
			_clockStarted = false;
			MatchNumbers.Release();
			MeleeModes.RemoveAnchor();
			CaptureCpuEnemies();
		}

		/// <summary>
		/// The pause menu's "Start boss fight here" from a match with an arena (Grok review): the match ends as <see cref="EndMatch"/> ends it
		/// (the run, the clock, the player's config numbers, the mode back to Terrasmash) but the anchor and the Final Destination under the
		/// players STAY, and nobody is moved: the Boss Rush that follows runs on the same arena, so the players are never left without a floor
		/// (the Boss Rush's long floor included: it is only asked to go, and goes once nobody stands on the extension; Sol review, finding 3).
		/// Says what ended.
		/// </summary>
		public static string EndMatchKeepingArena(string why)
		{
			InfiniteAirJumps.Clear();
			TerrasmashMode ended = Mode;
			if (TerrasmashModes.Arena(Mode) != ArenaKind.MapAnchor)
				return "none (no match with an arena)";
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[terrasmash] match over, arena kept: " + why);
			TerrarianStock.Finish();
			if (Mode == TerrasmashMode.BossRush)
				BossRush.BossRushSystem.OnMatchEnded(why, keepArena: true);   // the run's own NPCs go; the long floor goes once nobody stands on it; the Final Destination stays
			AssignMode(TerrasmashModes.Default);
			Timer.Stop();
			_clockStarted = false;
			MatchNumbers.Release();
			CaptureCpuEnemies();
			return $"the {TerrasmashModes.Name(ended)} match ended on its arena (the anchor and the floor stay; no results, no respawn at the spawn point)";
		}

		private static bool _engineWasOn;

		public override void PostUpdateEverything()
		{
			if (!Main.gameMenu && !Main.dedServ)
				WatchEngineSwitch(EngineConfig.Enabled);
		}

		/// <summary>"Use Melee Engine" turned off while the world runs: the match ends once, on that change.</summary>
		private static void WatchEngineSwitch(bool on)
		{
			bool turnedOff = _engineWasOn && !on;
			_engineWasOn = on;
			if (turnedOff)
				EndForEngineOff(Main.LocalPlayer); // oo5-off
		}

		/// <summary>
		/// Nothing can finish a match without the engine: the arena, the anchor, the clock and the numbers go back (the weather follows
		/// from the anchor on the next tick), the engine's fighters and panels are released and the world is Terraria's again.
		/// </summary>
		private static void EndForEngineOff(Player p)
		{
			const string why = "the Melee engine was turned off";
			CssSystem.StopRoundCountdown();
			ResultsSystem.EngineOff();
			int fighter = EngineDriver.WantedCharKind;
			if (TerrarianStock.Active)
				EndMatch(why);   // TerrarianStock.Finish puts P1 back where he was
			else
			{
				HitBridge.Reset();
				EngineDriver.ReleaseFighter();
				if (MeleeModes.AnchorActive || TerrasmashModes.Arena(Mode) == ArenaKind.MapAnchor)
					FinishMatch(p, why); // oo5-arena
			}
			EngineDriver.SelectFighter(fighter);   // the pick stays for when the engine comes back
			MeleeModes.ReleaseLocal();
			Reset();
		}

		/// <summary>The clock without the engine (the C# fighter, a tick without a step): one frame per world tick.</summary>
		public override void PostUpdateWorld()
		{
			if (!ClockRunning || Main.gameMenu || EngineDriver.Active(Main.LocalPlayer) || EngineDriver.CompanionsOnly)
				return;
			CountClock(Main.LocalPlayer);
		}

		private static void AfterStep(Player p, EngineSession s)
		{
			if (p == null || s == null || p.whoAmI != Main.myPlayer)
				return;
			// Melee's timer: one count per game frame (the engine's step), TIME! checked right after it
			if (ClockRunning)
				CountClock(p);
			// g32: stamina and Percent KO both owe the clock and the visible placement. Stock, TIME, menu Stamina and Boss Rush do not.
			bool owesRespawn = TerrasmashModes.OwesLocalRespawn(Mode, MeleeModes.AnchorActive,
				MeleeModes.AppliedRules == MatchRules.Stamina, MeleeModes.AppliedRules == MatchRules.Percent);
			// R07: every KO'd slot counts its own 3 s, one engine step at a time (a paused or UI-frozen engine does not step).
			if (owesRespawn)
				CountDeadTime(s);
			// R09: a Terrasmash fight on the arena anchor (key G) ends from one snapshot of every participant, any port.
			if (Mode == TerrasmashMode.Terrasmash && MeleeModes.AnchorActive && MeleeModes.AppliedRules == MatchRules.Smash)
				JudgeAnchorFight(s);
			if (s.LocalDetached)
			{
				if (owesRespawn) RespawnOthers(p, s);
				return;
			}
			// A new creation (the respawn's re-creation, a resync, a fighter change): the platform entry waits for its first step.
			if (s.Spawns != _creationSeen)
			{
				_creationSeen = s.Spawns;
				if (_platformPending && Mode == TerrasmashMode.Terrasmash)
				{
					_platformPending = false;
					SendToPlatform(s);
				}
			}
			else if (_platformPending && Mode == TerrasmashMode.Terrasmash && ++_platformWait > MaxPlatformWaitTicks)
			{
				// No re-creation came (the KO happened within the resync margin of the safe spot, or the driver did not
				// re-create): the engine's respawn routine on the fighter IN PLACE does the same (bench scenario 2).
				_platformPending = false;
				SendToPlatform(s);
			}
			if (Mode != TerrasmashMode.Terrasmash || !MeleeModes.HasSlot0 || _respawnPending || _platformPending)
				return;
			if (owesRespawn && RespawnOthers(p, s))
				return;
			// Compatibility fallback only when the native in-place respawn was not accepted. Percent KO cannot run without that export.
			if (!MeleeModesNative.HasRespawnPercent && MeleeModes.AppliedRules == MatchRules.Stamina && MeleeModes.Slot0.StaminaDead != 0 && LocalRespawn.Due(0))
				RequestRespawn(p, "KO at 0 HP");
		}

		/// <summary>R07: one engine step of every slot's dead-time clock (LocalRespawn.CountDeadStep), read after the step.</summary>
		private static void CountDeadTime(EngineSession s)
		{
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				if (slot == 0 && s.LocalHeld) continue;   // a held P1 is the same participant: his clock stays where it was
				bool member = slot == 0 ? !s.LocalDetached : s.IsPlanned(slot);
				bool dead = false;
				if (member)
				{
					int stamina = 0, playerState = -1, action = 0;
					bool exists = false;
					if (MeleeModesNative.ReadSlotMatch(slot, out var m) >= 0)
					{
						stamina = m.StaminaDead;
						playerState = m.PlayerState;
					}
					MtbFighterState st = slot == 0 ? s.State : s.OtherStates[slot];
					action = st.ActionState;
					exists = st.Exists != 0;
					// Stamina HP, blast / camera-limit (Dead* or eliminated) and Percent KO share one clock.
					// A down-action with stamina_dead still 0 used to leave Due false forever (engineKo && !due).
					dead = LocalRespawn.ClockDead(stamina, playerState, action, exists,
						LocalRespawn.ImmediatePending(slot), slot == 0 && LocalRespawn.ForcedPending);
				}
				LocalRespawn.CountDeadStep(slot, dead, member ? ParticipantOf(s, slot) : -1);
			}
		}

		/// <summary>R07: who a slot holds (the plan's port, the fighter, human or CPU); another value is a recycled slot.</summary>
		private static long ParticipantOf(EngineSession s, int slot)
		{
			if (slot == 0)
				return s.CharKind;
			SlotSpec spec = s.OtherSpec(slot);
			return spec == null ? -1 : 1000L + spec.Port * 100L + spec.CharKind + (spec.Human ? 10000L : 0L);
		}

		// R09: the verdict of the Terrasmash fight on the arena anchor, decided once and carried out in the player's PostUpdate.
		private static bool _anchorFightOver, _anchorEndPending, _anchorEndP1Out;
		private static string _anchorEndWhy, _anchorEndNotice;
		private static readonly CpuDummyRules.SlotRead[] _anchorReads = new CpuDummyRules.SlotRead[MeleeCore.MaxSlots];

		/// <summary>
		/// R09 (AnchorFightRules): one snapshot of every participant of the anchor's fight (P1 unless it plays the Terrarian, the
		/// plan's humans and CPU dummies), judged once per step. Without a boss the fight is over when one fighter (or team) is left
		/// standing; an active Terraria boss (the boss camera's rule, NativeBossCameraSystem.BossAlive) keeps it on until no player
		/// is standing. Before, only P1's own elimination ended it (ModesPlayer), and P2-P4 being out did nothing.
		/// </summary>
		private static void JudgeAnchorFight(EngineSession s)
		{
			if (_anchorFightOver || s.LocalHeld)   // held: the fight is not judged without its P1
				return;
			for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
			{
				_anchorReads[slot] = default;
				bool member = slot == 0 ? !s.LocalDetached : s.IsPlanned(slot);
				if (!member || MeleeModesNative.ReadSlotMatch(slot, out var m) < 0)
					continue;
				_anchorReads[slot] = new CpuDummyRules.SlotRead
				{
					Present = true,
					State = m.PlayerState,
					Stocks = m.StocksLeft,
					Human = slot == 0 || s.IsHuman(slot),
				};
			}
			int[] teams = Plan?.Teams == true ? TeamMatchSetup.TeamsOfSlots(Plan) : null;
			var verdict = AnchorFightRules.Judge(_anchorReads, teams, out string why, out int winner);
			if (verdict == AnchorFightRules.Verdict.Playing)
				return;
			bool boss = verdict == AnchorFightRules.Verdict.LastStanding && Camera.NativeBossCameraSystem.BossAlive();
			if (!AnchorFightRules.Ends(verdict, boss))
				return;
			_anchorFightOver = _anchorEndPending = true;
			_anchorEndP1Out = _anchorReads[0].Present && _anchorReads[0].Out;
			_anchorEndWhy = why;
			_anchorEndNotice = verdict == AnchorFightRules.Verdict.AllOut ? "GAME! Everyone is out."
				: winner >= 0 ? $"GAME! P{PortOfSlot(s, winner) + 1} wins." : "GAME! " + why + ".";
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] anchor fight over at engine frame {s.State.Frame}: {why} " +
				$"(slots {string.Join(", ", Array.ConvertAll(_anchorReads, r => !r.Present ? "-" : (r.Human ? "human " : "CPU ") + MeleeModesNative.DescribeState(r.State)))})");
		}

		private static int PortOfSlot(EngineSession s, int slot)
		{
			if (slot != 0)
				return s.OtherSpec(slot)?.Port ?? slot;
			if (Plan == null)
				return 0;
			var cpu = Array.ConvertAll(Plan.Kinds, k => k == Multiplayer.PortKind.Cpu);
			return Math.Max(0, CpuDummyRules.LocalPort(cpu, Plan.CharKinds, Plan.Port0IsTerrarian));
		}

		/// <summary>
		/// R09, the player's PostUpdate: the anchor's fight that AfterStep judged over ends now, once. P1 out: back to the spawn point
		/// with the anchor gone (FinishMatch, as P1's own elimination did before). P1 still standing (or playing the Terrarian):
		/// only the anchor goes, the re-creation is where P1 stands.
		/// </summary>
		internal static void EndAnchorFightIfPending(Player p)
		{
			if (!_anchorEndPending)
				return;
			_anchorEndPending = false;
			if (Mode != TerrasmashMode.Terrasmash || !MeleeModes.AnchorActive)
				return;   // already gone (G pressed again, a new match)
			if (_anchorEndP1Out)
			{
				FinishMatch(p, "anchor fight over: " + _anchorEndWhy, _anchorEndNotice);
				return;
			}
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[terrasmash] " + _anchorEndNotice);
			MeleeModes.RemoveAnchor();
		}

		/// <summary>Respawns of the plan's P2-P4 (slots 1..3) in Terrasmash since the match started (agent:fable-p2).</summary>
		public static int OtherRespawns { get; private set; }

		private static bool _aloneReady;
		private static int _aloneOriginX, _aloneOriginY, _aloneBedX, _aloneBedY;
		private static float _aloneUx, _aloneUy;

		/// <summary>The respawn platform above the bed, or above the world spawn when the bed is gone. Cached per collision origin and bed.</summary>
		private static (float X, float Y) AlonePlatform(Player p, EngineSession s)
		{
			int ox = s.Mesh.OriginPxX, oy = s.Mesh.OriginPxY;
			p.FindSpawn();
			if (_aloneReady && _aloneOriginX == ox && _aloneOriginY == oy && _aloneBedX == p.SpawnX && _aloneBedY == p.SpawnY)
				return (_aloneUx, _aloneUy);
			bool hasBed = p.SpawnX >= 0 && p.SpawnY >= 0;
			bool bedValid = hasBed && Player.CheckSpawn(p.SpawnX, p.SpawnY);
			var (sx, sy) = SafeSpawnFinder.PickRespawn(new TerrasmashWorld(), bedValid, p.SpawnX, p.SpawnY, Main.spawnTileX, Main.spawnTileY,
			                                           out _, out _, out _);
			var feetPx = SafeSpawnFinder.FeetPixel(sx, sy);
			_aloneUx = TileCollision.PxToUnitsX(feetPx.X, ox);
			_aloneUy = SpawnHeight.AboveGround(TileCollision.PxToUnitsY(feetPx.Y, oy), SpawnHeight.PlatformUnits);
			_aloneOriginX = ox;
			_aloneOriginY = oy;
			_aloneBedX = p.SpawnX;
			_aloneBedY = p.SpawnY;
			_aloneReady = true;
			return (_aloneUx, _aloneUy);
		}

		/// <summary>
		/// All local slots respawn in place next to the nearest living player, or on the world spawn platform when nobody is alive.
		/// </summary>
		private static bool RespawnOthers(Player p, EngineSession s, bool forceLocal = false)
		{
			if (s?.Mesh == null || !MeleeModesNative.HasRespawnPercent)
				return false;
			var view = global::MeleeTerraria.Common.Camera.ViewportContract.Current;
			bool guarded = global::MeleeTerraria.Common.Camera.CameraLimitSystem.Active;
			bool Visible(float x, float y)
			{
				if (!view.Valid || !view.Active || view.OriginPxX != s.Mesh.OriginPxX || view.OriginPxY != s.Mesh.OriginPxY) return false;
				view.VisibleUnits(out float l, out float r, out float b, out float t);
				return x > l + 8 && x < r - 8 && y > b + 8 && y < t - 16;
			}
			bool Accept(int x, int y)
			{
				// The same point Place writes (feet + PlatformUnits). The old 8-tile platform was lower, so a spot
				// the camera limit accepted could be placed outside that band.
				var point = LocalRespawn.PlatformPoint(x, y, s.Mesh.OriginPxX, s.Mesh.OriginPxY);
				return LocalRespawn.FitsCollision(s.Mesh, x, y) && (!guarded || Visible(point.X, point.Y));
			}
			int mask = LocalRespawn.NearPartners(new TerrasmashWorld(), s.Mesh.OriginPxX, s.Mesh.OriginPxY,
			                                    s.IsPlanned, forceLocal, out bool localHasPartner,
			                                    Accept, Main.GameUpdateCount,
			                                    Plan?.Teams == true ? TeamMatchSetup.TeamsOfSlots(Plan) : null, engineFrame: s.State.Frame,
			                                    alonePlatform: () => AlonePlatform(p, s));
			if ((mask & 1) != 0)
			{
				Respawns++;
				EngineDriver.SyncLocalRespawn(p);
				p.immune = true;
				p.immuneTime = 120;
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] KO: back on the respawn platform with full HP ({Respawns})");
			}
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
			{
				if ((mask & (1 << slot)) != 0)
					OtherRespawns++;
			}
			if (mask != 0)
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] local respawn near living partners: slots mask {mask}");
			return localHasPartner || (mask & 1) != 0;
		}

		/// <summary>
		/// Picks the safe spot near the player's spawn point and asks the player's PostUpdate to move there. The spawn point
		/// is vanilla's (tModLoader IL, Player.Spawn): FindSpawn gives this world's bed or -1 / -1 (it has NO fallback:
		/// play-test B1, the installed code sent the player to pixel (-8, -16)); CheckSpawn drops a bed that is gone,
		/// obstructed or out of a valid room; then the world spawn (Main.spawnTileX / spawnTileY). No Spawn_* helper is
		/// called (Spawn_SetPositionAtWorldSpawn / Shellphone_Spawn may run Spawn_ForceClearArea, which deletes tiles).
		/// </summary>
		internal static void RequestRespawn(Player p, string why, bool quiet = false)
		{
			if (!quiet && Mode == TerrasmashMode.Terrasmash && EngineDriver.Active(p) &&
			    RespawnOthers(p, EngineDriver.Session, forceLocal: true))
				return;
			p.FindSpawn();
			bool hasBed = p.SpawnX >= 0 && p.SpawnY >= 0;
			// Player.CheckSpawn is vanilla's own test (and, like vanilla's respawn, says "bed obstructed" in the chat).
			bool bedValid = hasBed && Player.CheckSpawn(p.SpawnX, p.SpawnY);
			var world = new TerrasmashWorld();
			var (sx, sy) = SafeSpawnFinder.PickRespawn(world, bedValid, p.SpawnX, p.SpawnY, Main.spawnTileX, Main.spawnTileY,
			                                           out RespawnSource source, out int tested, out SpawnSpotVerdict preferred);
			var feet = SafeSpawnFinder.FeetPixel(sx, sy);
			var plat = SafeSpawnFinder.PlatformPixel(sx, sy);
			_respawnFeet = new Vector2(feet.X, feet.Y);
			_respawnPlatform = new Vector2(plat.X, plat.Y);
			_respawnPending = true;
			_respawnQuiet = quiet;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] {why}: respawn at feet tile ({sx}, {sy}), {source} " +
				$"(bed {(hasBed ? $"({p.SpawnX}, {p.SpawnY}) {(bedValid ? "valid" : "refused by CheckSpawn")}" : "none in this world")}; " +
				$"world spawn ({Main.spawnTileX}, {Main.spawnTileY}); preferred spot {preferred}; {tested} spots tested)");
		}

		private static bool _respawnQuiet;

		/// <summary>Terraria deaths the mod stopped since the mod loaded (PreKill returned false).</summary>
		public static int TerrariaDeathsStopped { get; private set; }

		private static bool _deathEndsMatch;

		/// <summary>
		/// From TerrasmashPlayer.PreKill (inside Player.KillMe, inside Hurt / UpdateLifeRegen / CheckDrowning...): the life is
		/// already full again. Terrasmash: the instant respawn, as before. An original mode: the match ends, in the player's
		/// PostUpdate (MatchOver removes Final Destination's tiles: not from inside Hurt).
		/// </summary>
		internal static void AnswerTerrariaDeath(Player p, TerrariaDeathAnswer answer, double damage, PlayerDeathReason reason)
		{
			TerrariaDeathsStopped++;
			string what;
			try { what = reason?.GetDeathText(p.name)?.ToString(); }
			catch (Exception) { what = null; }
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] a Terraria death was stopped ({TerrasmashModes.Name(Mode)}, " +
				$"{damage:F0} damage, difficulty {p.difficulty}{(string.IsNullOrEmpty(what) ? "" : ": " + what)}): " +
				(answer == TerrariaDeathAnswer.EndMatch ? "the match ends" : "the Terrasmash respawn"));
			if (answer == TerrariaDeathAnswer.EndMatch)
				_deathEndsMatch = true;
			else
				RequestRespawn(p, "a Terraria death was asked for");
		}

		/// <summary>The player's PostUpdate: the match a Terraria death would have ended ends now (once).</summary>
		internal static void EndMatchForTerrariaDeathIfPending(Player p)
		{
			if (!_deathEndsMatch)
				return;
			_deathEndsMatch = false;
			if (Mode == TerrasmashMode.BossRush)
				BossRush.BossRushSystem.NoteTerrariaDeath(p);   // g16: a life of the run, not the match's end
			else if (TerrasmashModes.Arena(Mode) == ArenaKind.MapAnchor)
				MatchOver(p, TerrariaDeathRule.EndMatchNotice, "a Terraria death was asked for");
			else if (!_respawnPending)
				RequestRespawn(p, "a Terraria death was asked for (the match had already ended)", quiet: true);
		}

		/// <summary>The Terraria player goes to the spot now (the player's PostUpdate); the engine re-creates the fighter there next tick.</summary>
		internal static void PerformRespawnIfPending(Player p)
		{
			if (!_respawnPending)
				return;
			_respawnPending = false;
			global::MeleeTerraria.Common.Camera.MeleeCameraSystem.CutForDiscontinuity();
			// The engine's platform entry only with the engine running (the C# fighter, or an engine that gave up, just moves).
			_platformPending = EngineDriver.Active(p);
			_platformWait = 0;
			Respawns++;
			MeleeModes.NoteNewLife();
			p.RemoveAllGrapplingHooks();
			Combat.NpcTargetWorldState.ForgetVanillaTongue(p);   // U01: the Wall of Flesh's tongue does not survive the respawn
			p.position = new Vector2(_respawnFeet.X - p.width * 0.5f, _respawnFeet.Y - p.height);
			p.velocity = Vector2.Zero;
			p.fallStart = (int)(p.position.Y / 16f);
			p.immune = true;
			p.immuneTime = 120;
			p.immuneNoBlink = false;
			if (Main.netMode == NetmodeID.MultiplayerClient)
				NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, p.whoAmI);
			if (!_respawnQuiet)
				ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] KO: back on the respawn platform with full HP ({Respawns})");
			_respawnQuiet = false;
		}

		/// <summary>The engine's own respawn routine on the fresh fighter: Rebirth on the platform above the spot, damage 0.</summary>
		private static void SendToPlatform(EngineSession s)
		{
			if (s?.Mesh == null || !MeleeModesNative.HasRespawnPercent)
				return;
			float ux = TileCollision.PxToUnitsX(_respawnPlatform.X, s.Mesh.OriginPxX);
			float uy = TileCollision.PxToUnitsY(_respawnPlatform.Y, s.Mesh.OriginPxY);
			float facing = s.State.Facing < 0f ? -1f : 1f;
			int rc = MeleeModesNative.RespawnPercent(0, ux, uy, facing);
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info($"[terrasmash] respawn platform at ({ux:F2}, {uy:F2}) u: mtb_respawn_percent -> {MeleeModesNative.Describe(rc)}");
		}
	}

	/// <summary>The player's side of the modes: Melee respawns and vanilla death only for the selected Terrarian.</summary>
	public class TerrasmashPlayer : ModPlayer
	{
		public override bool PreKill(double damage, int hitDirection, bool pvp, ref bool playSound, ref bool genDust, ref PlayerDeathReason damageSource)
		{
			// For a selected Melee fighter, every mode and every moment (Terrasmash, STOCK, TIME, STAMINA, the countdown, a match ending, the engine off or not
			// stepping, Terraria owning the player on a mount / rope / hook): false here returns from KillMe before it drops the
			// coins or the items or deletes a hardcore character (TerrariaDeathRule). The life goes back to full at once, so a
			// source that keeps hurting cannot ask for KillMe again every tick (UpdateLifeRegen calls it while statLife <= 0).
			if (TerrarianStock.PreventDeath(Player))
			{
				playSound = genDust = false;
				return false;
			}
			TerrariaDeathAnswer answer = TerrariaDeathRule.Answer(Player.whoAmI == Main.myPlayer, !Main.gameMenu, TerrasmashSystem.Mode,
				!Player.GetModPlayer<MeleePlayer>().TerrarianSelected);
			if (answer == TerrariaDeathAnswer.Allow)
				return true;
			playSound = false;
			genDust = false;
			Player.statLife = Player.statLifeMax2;
			TerrasmashSystem.AnswerTerrariaDeath(Player, answer, damage, damageSource);
			return false;
		}

		public override void PostUpdate()
		{
			if (Player.whoAmI != Main.myPlayer)
				return;
			TerrasmashSystem.EndMatchForTerrariaDeathIfPending(Player);
			TerrasmashSystem.EndAnchorFightIfPending(Player);
			TerrasmashSystem.PerformRespawnIfPending(Player);
		}
	}
}
