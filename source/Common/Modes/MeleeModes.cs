// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;
using ArenaStage = MeleeTerraria.Common.Terrasmash.ArenaStage;
using FinalDestinationShape = MeleeTerraria.Common.Terrasmash.FinalDestinationShape;
using FinalDestinationWorld = MeleeTerraria.Common.Terrasmash.FinalDestinationWorld;
using SpawnHeight = MeleeTerraria.Common.Terrasmash.SpawnHeight;
using TerrasmashWorld = MeleeTerraria.Common.Terrasmash.TerrasmashWorld;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>What the next life plays when no arena anchor is placed (docs/DAMAGE_MODES.md section 1).</summary>
	public enum MeleeDamageMode
	{
		/// <summary>Melee's stamina mode: the number is HP (150), the KO is at 0 and the engine decides it. The default.</summary>
		Stamina = 0,
		/// <summary>Percent with a KO at <see cref="ModesConfig.PercentKOThreshold"/> (not in Melee). Off by default.</summary>
		PercentKO = 1,
	}

	/// <summary>The rules the engine actually got at the last fighter creation.</summary>
	public enum MatchRules
	{
		/// <summary>No rules sent: a DLL without mtb_set_match (v2.5 and older), or no creation yet. The v2.5 time match.</summary>
		None = 0,
		Stamina = 1,
		/// <summary>The arena anchor: stocks, blast zones, the game's own respawn.</summary>
		Smash = 2,
		/// <summary>PercentKO: no mtb_set_match (the time match, section 5); the host ends the life at the threshold and the
		/// next one comes from mtb_respawn_percent.</summary>
		Percent = 3,
	}

	/// <summary>
	/// The damage modes on the host side (docs/DAMAGE_MODES.md, "Implementacion" and "Intento 2"). Owns WHICH rules the next
	/// fighter creation gets and reads the engine's numbers back; the numbers themselves (HP, percent, stocks, the KO) belong
	/// to the DLL (mtb_set_match / mtb_read_slot_match / mtb_set_slot_carry, Native.Modes.cs).
	///
	/// API for the character select screen (docs/CSS_MATCH_START.md) and anything else that picks a mode:
	///   MeleeModes.SetMode(MeleeDamageMode.Stamina | MeleeDamageMode.PercentKO)  -- queued for the next creation;
	///   MeleeModes.ClearPickedMode()                                            -- back to ModesConfig.PercentKO;
	///   MeleeModes.PlaceAnchor(feetPx) / RemoveAnchor() / ToggleAnchor(feetPx)   -- Smash rules (key G does the same);
	///   MeleeModes.RequestRecreate()                                            -- a new match: one re-creation (hook 9; ModesSystem
	///                                                                              subscribes to the select screen's event itself);
	///   MeleeModes.NextRules, AppliedRules, AnchorActive, HasSlot0 / Slot0      -- read-only state for screens and HUD.
	/// Nothing here changes the life in progress: every change waits for the next mtb_create_fighters (a re-creation that
	/// EngineDriver performs when <see cref="TakeRecreateRequest"/> says so).
	///
	/// A re-creation that is NOT a new match (a resync after Terraria moved the player, an arena recovery) keeps the life: the
	/// stocks, the HP or percent, the KO and the respawn platform go back into the new fighter (mtb_set_slot_carry). A new match
	/// (a mode or fighter change, the anchor placed or removed, the select screen's Start, a new Terraria life) starts fresh.
	///
	/// Two calls come from files of other pieces (hooks the coordinator integrates; see the doc):
	///   EngineSession.Spawn, between mtb_set_slot and mtb_create_fighters: MeleeModes.BeforeCreateFighters(mesh);
	///   EngineDriver.PreUpdate, before the resync check: TakeRecreateRequest(out reason) then SpawnAt. The reason
	///   (SpawnPlacement) picks the site: the anchor toggle stays on the feet, a match start uses the arena point.
	///   The log string stays "damage mode".
	/// Without them the modes still read (HUD), but the engine keeps the v2.5 rules.
	/// Game thread only.
	/// </summary>
	public static class MeleeModes
	{
		/// <summary>The id of FD's spawn joint 0 in GrNLa.dat (-60, 10). Not where the anchor goes any more: the anchor is the
		/// stage's centre (attempt 2); kept for readers of the points.</summary>
		public const int PointSpawn0 = 0, PointCamCenter = 0x94, PointCamTopLeft = 0x95, PointCamBottomRight = 0x96,
			PointBlastTopLeft = 0x97, PointBlastBottomRight = 0x98;

		public static Action<string> Log = _ => { };

		// ---------------------------------------------------------------- the picked mode

		private static MeleeDamageMode? _picked;

		/// <summary>The mode without anchor: the screen's pick if any, else ModesConfig.PercentKO.</summary>
		public static MeleeDamageMode Mode
			=> _picked ?? (ModContent.GetInstance<ModesConfig>()?.PercentKO == true ? MeleeDamageMode.PercentKO : MeleeDamageMode.Stamina);

		/// <summary>The character select screen's pick. Queued: it applies at the next fighter creation, never mid-life.</summary>
		public static void SetMode(MeleeDamageMode mode)
		{
			_picked = mode;
			Log($"[modes] mode picked: {mode} (applies at the next fighter creation)");
		}

		/// <summary>Forget the screen's pick; ModesConfig.PercentKO decides again.</summary>
		public static void ClearPickedMode() => _picked = null;

		/// <summary>terrarian-p1: the pick itself (null = none), for TerrasmashSystem.StageForCreation to put back.</summary>
		internal static MeleeDamageMode? PickedMode => _picked;

		/// <summary>terrarian-p1: puts back a pick read through <see cref="PickedMode"/>.</summary>
		internal static void RestorePickedMode(MeleeDamageMode? picked) => _picked = picked;

		/// <summary>
		/// terrarian-p1: P1 became the Terrarian alone (no engine session any more): slot 0's last read and the life a re-creation would
		/// carry are dropped, so nothing reads a fighter that is gone. The anchor, the pick and a pending re-creation are left as they are.
		/// </summary>
		internal static void ReleaseLocal()
		{
			HasSlot0 = false;
			ForgetLife();
		}

		// ---------------------------------------------------------------- the arena anchor

		/// <summary>True while an arena anchor is placed: the next creations play Smash rules around it (or Melee's
		/// stamina rules, with <see cref="AnchorStamina"/>).</summary>
		public static bool AnchorActive { get; private set; }

		/// <summary>
		/// The anchor plays Melee's STAMINA (Special Melee > Stamina: HP, one life, Final Destination's blast zones) instead of
		/// stocks: the select screen's original STAMINA mode (Common/Terrasmash, TerrasmashSystem.Begin). Placing or removing
		/// an anchor turns it off (key G is always a stock match). Play-test round B2: before, any anchor sent Smash stocks,
		/// so STAMINA played four stocks with percent.
		/// </summary>
		public static bool AnchorStamina { get; private set; }

		/// <summary>The anchor's rules for the next creation: stamina (true) or stocks (false). Queued like every mode change.</summary>
		public static void SetAnchorStamina(bool stamina)
		{
			AnchorStamina = stamina;
			Log($"[modes] arena rules: {(stamina ? "stamina (HP, one life) around the anchor" : "stocks around the anchor")} (applies at the next fighter creation)");
		}

		/// <summary>World pixel where Final Destination's (0, 0) falls: the anchor, the CENTRE of the stage (attempt 2). Its x is
		/// the middle of the blast zones and of the camera bounds, its y is the stage floor. One origin for the points and the
		/// box (section 6).</summary>
		public static Vector2 AnchorOriginPx { get; private set; }

		/// <summary>Raised after the anchor is placed or removed (the argument is the new AnchorActive).</summary>
		public static event Action<bool> AnchorChanged;

		private static bool _recreate;
		private static uint _recreateSince;
		/// <summary>The next creation is a NEW match, not a re-creation of the life in progress (see the class summary).</summary>
		private static bool _fresh = true;
		/// <summary>Where the pending re-creation stands. Consumed with <see cref="TakeRecreateRequest(out SpawnPlacement.Reason)"/>.</summary>
		private static SpawnPlacement.Reason _spawnReason = SpawnPlacement.Reason.Entry;
		/// <summary>Feet captured when the anchor was placed or removed in place. One creation, then gone.</summary>
		private static bool _inPlaceFeet;
		private static float _inPlaceFeetX, _inPlaceFeetY;

		/// <summary>
		/// The one re-entry bit. Armed from <see cref="RecreatePending"/> when the engine has given up
		/// (<see cref="ArmReentry"/>), and also by <see cref="RequestRecreate"/> (character select Start, Sudden Death).
		/// Cleared when that creation runs, the world changes, a re-entry after a give-up consumes it,
		/// or the safe end screen cancels it.
		/// </summary>
		public static bool FreshMatchPending { get; private set; }

		/// <summary>True after a give-up in a mode with a match end, until the next explicit re-creation.</summary>
		internal static bool EndScreenCancelled => _endScreenCancelled;

		private static bool _endScreenCancelled;

		/// <summary>True while a fighter re-creation has been requested and not yet made.</summary>
		public static bool RecreatePending => _recreate;

		/// <summary>Ticks since a re-creation was requested and not yet made (0 = none pending).</summary>
		public static uint RecreatePendingTicks => _recreate ? Main.GameUpdateCount - _recreateSince : 0;

		/// <summary>The feet of an in-place anchor toggle, kept until that creation runs.</summary>
		private static void HoldInPlaceFeet(Vector2 feet)
		{
			_inPlaceFeet = true;
			_inPlaceFeetX = feet.X;
			_inPlaceFeetY = feet.Y;
		}

		/// <summary>Arms the bits. Does not clear an end-screen cancel or a spent automatic try.
		/// A reason that is not the in-place anchor drops any feet a toggle had saved.</summary>
		private static void ArmRecreate(bool freshLife, SpawnPlacement.Reason reason)
		{
			_recreate = true;
			_fresh = freshLife;
			_spawnReason = reason;
			_recreateSince = Main.GameUpdateCount;
			if (SpawnPlacement.SiteFor(reason) != SpawnPlacement.Site.ExactFeet)
				_inPlaceFeet = false;
		}

		/// <summary>
		/// A KO, regained stocks or a new round. Clears the spent automatic try.
		/// Does not lift an end-screen cancel: a give-up in a mode with a match end keeps that run closed.
		/// </summary>
		private static void NoteRecreate(bool freshLife, SpawnPlacement.Reason reason)
		{
			EngineDriver.AllowOneReentry();
			ArmRecreate(freshLife, reason);
		}

		/// <summary>Start, the anchor or a rematch. Lifts the end-screen cancel so this request re-enters once.</summary>
		private static void NoteUserReentry(bool freshLife, SpawnPlacement.Reason reason)
		{
			_endScreenCancelled = false;
			NoteRecreate(freshLife, reason);
		}

		/// <summary>
		/// The driver, while given up: a pending re-creation is the re-entry. Consumed once by
		/// <see cref="ConsumeFreshMatch"/> before the new session is created.
		/// </summary>
		internal static void ArmReentry()
		{
			if (_endScreenCancelled)
				return;
			if (EngineReenter.Should(EngineDriver.GaveUp, _recreate))
				FreshMatchPending = true;
		}

		/// <summary>
		/// The safe end screen owns this give-up. Drops a re-entry that was already requested.
		/// The next explicit request (Start, anchor, rematch) clears <see cref="EndScreenCancelled"/>.
		/// </summary>
		internal static void CancelReentryForEndScreen()
		{
			bool pending = _recreate;
			bool fresh = FreshMatchPending;
			if (!EngineReenter.CancelPending(true, ref pending, ref fresh))
				return;
			_recreate = pending;
			FreshMatchPending = fresh;
			_endScreenCancelled = true;
			_inPlaceFeet = false;
		}

		/// <summary>The re-entry was consumed and the new session did not start. Another explicit request is required.</summary>
		internal static void DropFailedReentry()
		{
			_recreate = false;
			_inPlaceFeet = false;
		}

		/// <summary>
		/// Places the anchor ON these feet (world pixels): Final Destination's (0, 0) is the player's feet, so the stage is
		/// centred on the player, as Melee's is on its own camera: blast zones, camera bounds and respawn points are the same
		/// distance to the left and to the right (attempt 2; attempt 1 put the spawn joint -60 on the feet, which left the
		/// blast zones 41 tiles to one side and 67 to the other). Requests a re-creation (Smash rules from then on).
		/// big-battlefield: <paramref name="stage"/> is the stage built at the anchor (the stage select passes Big Battlefield when it
		/// built one; everything else, key G and the terrain included, plays Final Destination's points): <see cref="Points"/> gives the
		/// engine that stage's spawns, respawns, camera bounds and blast zones.
		/// <paramref name="spawnReason"/> defaults to a match start (the stage's P1). The in-place toggle passes
		/// <see cref="SpawnPlacement.Reason.AnchorPlaced"/> so the fighter stays on <paramref name="feetPx"/>.
		/// </summary>
		public static void PlaceAnchor(Vector2 feetPx, ArenaStage stage = ArenaStage.FinalDestination,
			SpawnPlacement.Reason spawnReason = SpawnPlacement.Reason.MatchStart)
		{
			AnchorOriginPx = feetPx;
			AnchorActive = true;
			AnchorStamina = false;
			AnchorStage = stage;
			if (SpawnPlacement.SiteFor(spawnReason) == SpawnPlacement.Site.ExactFeet)
				HoldInPlaceFeet(feetPx);
			NoteUserReentry(freshLife: true, spawnReason);
			string box = "";
			var pts = Points(out _);
			if (pts != null && StageFile.TryGet(pts, PointBlastTopLeft, out var tl) && StageFile.TryGet(pts, PointBlastBottomRight, out var br))
				box = $"; blast zones {-tl.X * MeleeUnits.ToPixels / 16f:F1} tiles left, {br.X * MeleeUnits.ToPixels / 16f:F1} right, " +
				      $"{tl.Y * MeleeUnits.ToPixels / 16f:F1} up, {-br.Y * MeleeUnits.ToPixels / 16f:F1} down of the anchor";
			Log($"[modes] arena anchor placed: {FinalDestinationShape.TitleOf(stage)}'s (0, 0) at world px ({AnchorOriginPx.X:F1}, {AnchorOriginPx.Y:F1}) = the feet{box}");
			AnchorChanged?.Invoke(true);
		}

		/// <summary>big-battlefield: the stage whose points the anchor plays (Final Destination unless the stage select built Big Battlefield).</summary>
		public static ArenaStage AnchorStage { get; private set; }

		/// <summary>
		/// Removes the anchor: the next creation plays the no-anchor mode (stamina, or PercentKO). Requests a re-creation.
		/// The default reason is a match start, and with the anchor already gone the arena point is not used (the lifted feet,
		/// as before). The in-place toggle passes <see cref="SpawnPlacement.Reason.AnchorRemoved"/> after saving the feet.
		/// </summary>
		public static void RemoveAnchor(SpawnPlacement.Reason spawnReason = SpawnPlacement.Reason.MatchStart)
		{
			if (!AnchorActive)
				return;
			AnchorActive = false;
			AnchorStamina = false;
			AnchorStage = ArenaStage.FinalDestination;
			NoteUserReentry(freshLife: true, spawnReason);
			Log("[modes] arena anchor removed");
			AnchorChanged?.Invoke(false);
		}

		/// <summary>
		/// Key G, Insert, Select held and the pause menu's Fast anchor: places the anchor at these feet, or removes it.
		/// The fighter is recreated on these feet (same facing, same floor), with a fresh life. Returns the new AnchorActive.
		/// </summary>
		public static bool ToggleAnchor(Vector2 feetPx)
		{
			if (AnchorActive)
			{
				HoldInPlaceFeet(feetPx);
				RemoveAnchor(SpawnPlacement.Reason.AnchorRemoved);
			}
			else
				PlaceAnchor(feetPx, spawnReason: SpawnPlacement.Reason.AnchorPlaced);
			return AnchorActive;
		}

		/// <summary>Re-create with the other slots' current lives; BossRush supplies the local KO carry.</summary>
		internal static void KnockOutBossRushLocal()
		{
			NoteRecreate(freshLife: false, SpawnPlacement.Reason.KoRespawn);
		}

		/// <summary>
		/// Boss Rush v2.1, Stock mode, a boss defeated: every slot of the kept life gets <paramref name="regain"/> stocks more (never
		/// above <paramref name="max"/>; an eliminated slot comes back on the platform) and ONE carried re-creation hands them to the
		/// engine (mtb_set_slot_carry): the only way to change the stocks the DLL keeps. Returns how many slots gained a stock (0 =
		/// nothing to do, no re-creation).
		/// </summary>
		internal static int BossRushRegainStocks(int regain, int max)
		{
			if (regain <= 0 || !_life.HasLife)
				return 0;
			int n = _life.AddStocks(regain, max);
			if (n == 0)
				return 0;
			NoteRecreate(freshLife: false, SpawnPlacement.Reason.BossRush);
			Log($"[modes] boss rush: {n} slot(s) regain {regain} stock(s) (max {max}); one carried re-creation follows");
			return n;
		}

		/// <summary>
		/// br-rounds-results, Boss Rush, a new round between two bosses: every slot <paramref name="comesBack"/> accepts (the ones with a
		/// life left) gets its snapshot reset (alive, damage 0, the stocks it has: MatchLife.WithRoundReset) and ONE carried re-creation
		/// follows, where the Terraria player stands (the caller moved it to the stage's spawn point first) with the start lock armed from
		/// the Ready countdown. Never a fresh life: the stocks are the run's lives. Returns how many slots were reset; 0 = nothing was
		/// done (no snapshot yet, or a DLL that cannot carry a life): the caller then falls back to the engine's respawn.
		/// </summary>
		internal static int BossRushNewRound(Func<int, bool> comesBack)
		{
			if (!_life.HasLife || !MeleeModesNative.HasSlotCarry)
				return 0;
			int n = _life.ResetForNewRound(comesBack);
			if (n == 0)
				return 0;
			NoteRecreate(freshLife: false, SpawnPlacement.Reason.BossRush);
			Log($"[modes] boss rush: new round, {n} slot(s) reset (alive, 0 damage, their lives kept); one carried re-creation follows");
			return n;
		}

		/// <summary>
		/// A new match, even with the same fighter and the same rules (the select screen's Start; hook 9 of
		/// docs/CSS_MATCH_START.md, which ModesSystem subscribes to by itself): ONE re-creation where the player stands, with a
		/// fresh life (full stocks, full HP, 0 %). EngineDriver performs it through <see cref="TakeRecreateRequest"/>.
		/// </summary>
		public static void RequestRecreate()
		{
			NoteUserReentry(freshLife: true, SpawnPlacement.Reason.MatchStart);
			FreshMatchPending = true;
			Log("[modes] a new match was requested: one re-creation with a fresh life");
		}

		/// <summary>
		/// Boss Rush, the engine already given up: one carried re-creation so the referee can run on the new session.
		/// Does not replace a request that is already waiting (a fresh match, or a round that set its own carry).
		/// </summary>
		internal static void RequestCarriedReentry(EngineReenter.RecreatePath path)
		{
			if (_recreate || FreshMatchPending)
				return;
			// The referee is the automatic try. A round that has no snapshot to carry is an explicit request.
			bool automatic = path == EngineReenter.RecreatePath.BossRushReferee;
			if (automatic && !EngineReenter.RefereeMayRequest(EngineDriver.GaveUp,
					string.IsNullOrEmpty(EngineDriver.ScreenNotice), EngineDriver.ReentryAttemptSpent, _endScreenCancelled))
				return;
			if (!EngineReenter.Opens(EngineDriver.GaveUp, path))
				return;
			if (!automatic)
			{
				if (_endScreenCancelled)
					return;
				EngineDriver.AllowOneReentry();
			}
			ArmRecreate(false, SpawnPlacement.Reason.BossRush);
		}

		/// <summary>The driver consumed the fresh-match request (it is about to start the native engine again, or the start failed).</summary>
		public static void ConsumeFreshMatch() => FreshMatchPending = false;

		/// <summary>The player has a new Terraria life (respawned after dying): the next creation is a fresh Melee life too.</summary>
		public static void NoteNewLife() => _fresh = true;

		/// <summary>
		/// True once after a re-creation was requested. <paramref name="reason"/> says where that creation stands
		/// (the anchor toggle: the saved feet; a match start, a KO respawn, Boss Rush: the arena point).
		/// </summary>
		public static bool TakeRecreateRequest(out SpawnPlacement.Reason reason)
		{
			reason = _spawnReason;
			bool r = _recreate;
			_recreate = false;
			if (r)
				_spawnReason = SpawnPlacement.Reason.Entry;
			return r;
		}

		/// <summary>True once after a re-creation was requested. The spawn reason is discarded; prefer the out overload.</summary>
		public static bool TakeRecreateRequest() => TakeRecreateRequest(out _);

		/// <summary>The feet saved by the in-place anchor toggle. Consumed once, including when there were none.</summary>
		internal static bool TakeInPlaceFeet(out float x, out float y)
		{
			x = _inPlaceFeetX;
			y = _inPlaceFeetY;
			bool had = _inPlaceFeet;
			_inPlaceFeet = false;
			return had;
		}

		/// <summary>A new world forgets everything (no anchor, no pick, no reads, no earlier life).</summary>
		public static void ResetForWorld()
		{
			AnchorActive = false;
			AnchorStamina = false;
			AnchorStage = ArenaStage.FinalDestination;
			_recreate = false;
			_fresh = true;
			_spawnReason = SpawnPlacement.Reason.Entry;
			_inPlaceFeet = false;
			FreshMatchPending = false;
			_endScreenCancelled = false;
			_picked = null;
			HasSlot0 = false;
			AppliedRules = MatchRules.None;
			_warnedPercent = false;
			_warnedNoSub = false;
			_spawnKnown = false;
			ForgetLife();
			CarriedSlots = 0;
		}

		// ---------------------------------------------------------------- the creation

		/// <summary>The rules the next creation will get: anchor (stocks, or stamina with <see cref="AnchorStamina"/>) > PercentKO >
		/// stamina. PercentKO plays stamina with a DLL that has no mtb_respawn_percent (section 8: without the next life the mode
		/// cannot be turned on).</summary>
		public static MatchRules NextRules
			=> AnchorActive ? (AnchorStamina ? MatchRules.Stamina : MatchRules.Smash)
			 : Mode == MeleeDamageMode.PercentKO && MeleeModesNative.TryBind() && MeleeModesNative.HasRespawnPercent ? MatchRules.Percent
			 : MatchRules.Stamina;

		/// <summary>The rules the engine got at the last creation (None = no mtb_set_match sent).</summary>
		public static MatchRules AppliedRules { get; private set; }

		/// <summary>FD's points translated into the last creation's Melee units (the anchor's box), or null.</summary>
		public static MeleeModesNative.MtbStagePoint[] AppliedPoints { get; private set; }

		/// <summary>How many slots the last creation gave their earlier life back (0 = a fresh life).</summary>
		public static int CarriedSlots { get; private set; }

		private static bool _warnedPercent, _warnedNoModes, _warnedNoSub;

		/// <summary>
		/// HOOK (EngineSession.Spawn, after the mtb_set_slot calls, before mtb_create_fighters): sends the rules of the next
		/// match. With the anchor also FD's general points (mtb_set_stage_points), translated from the anchor's origin to the
		/// collision's origin (one origin: the contract's host_to_guest). Then, when this creation only re-creates the life in
		/// progress, the earlier life (mtb_set_slot_carry). Never fails the session: a DLL without the exports keeps the v2.5
		/// rules, and any refusal is logged and leaves the creation as it was. Returns the mtb_set_match code (0 when nothing was
		/// sent).
		/// </summary>
		public static int BeforeCreateFighters(CollisionMesh mesh)
		{
			bool newMatch = _fresh;
			_fresh = false;
			_recreate = false;   // any creation satisfies a pending request
			_spawnReason = SpawnPlacement.Reason.Entry;
			_inPlaceFeet = false;
			FreshMatchPending = false;
			AppliedRules = MatchRules.None;
			AppliedPoints = null;
			HasSlot0 = false;
			CarriedSlots = 0;
			if (!MeleeModesNative.TryBind())
			{
				ForgetLife();
				if (!_warnedNoModes)
					Log("[modes] the engine keeps its old rules: " + (MeleeModesNative.Why ?? "melee_core.dll not loaded"));
				_warnedNoModes = true;
				return 0;
			}
			var cfg = ModContent.GetInstance<ModesConfig>();
			if (!AnchorActive && Mode == MeleeDamageMode.PercentKO && !MeleeModesNative.HasRespawnPercent && !_warnedPercent)
			{
				_warnedPercent = true;
				Log("[modes] PercentKO needs mtb_respawn_percent, which this melee_core.dll does not have: playing stamina");
				ChatOnce("Percent KO is not available with this engine build: playing stamina (HP).");
			}
			MeleeModesNative.MtbMatch m;
			MatchRules rules = NextRules;
			_spawnKnown = false;
			// R2 (review R1, finding 2): a Boss Rush always plays Melee's 150 HP, whatever the global setting (TerrasmashModes.StaminaHpFor).
			int hp = global::MeleeTerraria.Common.Terrasmash.TerrasmashModes.StaminaHpFor(global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode, global::MeleeTerraria.Common.Terrasmash.MatchNumbers.StaminaHp(cfg?.StaminaHp ?? MeleeModesNative.StaminaHpDefault));
			int stocks = global::MeleeTerraria.Common.UI.Results.ResultsSystem.SuddenDeathRunning ? 1 : Math.Clamp(global::MeleeTerraria.Common.Terrasmash.MatchNumbers.Stocks(cfg?.Stocks ?? 4), 1, 99);
			var duel = global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Plan;
			// The plan stays after its match; only the Stock that is on gives its stocks (not a later fast anchor's fight).
			bool playerStock = duel?.Port0IsTerrarian == true && duel.Mode == global::MeleeTerraria.Common.Terrasmash.TerrasmashMode.Stock
				&& global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode == global::MeleeTerraria.Common.Terrasmash.TerrasmashMode.Stock;
			if (playerStock) stocks = Math.Clamp(duel.Stocks, 1, 99);
			if (rules == MatchRules.Percent)
			{
				if (global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode == global::MeleeTerraria.Common.Terrasmash.TerrasmashMode.Terrasmash
				    && global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Plan?.Teams == true)
				{
					int percentTeamRc = TeamMatchSetup.Configure(global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Plan, notice =>
					{
						Log("[modes] " + notice);
						ChatOnce(notice);
					});
					if (percentTeamRc < 0) return percentTeamRc;
				}
				// Section 5: PercentKO is not a rules_mode and sends no mtb_set_match (the engine's time match: percent,
				// knockback and no stock); the host ends the life at the threshold (OnAfterStep).
				AppliedRules = MatchRules.Percent;
				Log($"[modes] creation with percent rules: the host ends a life at {Threshold} %");
				CarryLife(rules, newMatch, hp, stocks);
				return 0;
			}
			if (AnchorActive && (rules == MatchRules.Smash || rules == MatchRules.Stamina))
			{
				// The anchor's Final Destination points (blast zones, camera bounds, respawn points): stocks, or Melee's
				// stamina on FD (its blast zones also KO, as in Melee: one life, so a KO there ends it).
				string why = SendAnchorPoints(mesh);
				if (why != null)
				{
					Log("[modes] the arena anchor cannot be used (" + why + "): playing stamina");
					ChatOnce("Arena anchor unavailable: " + why);
					AnchorActive = false;
					AnchorStamina = false;
					rules = MatchRules.Stamina;
					newMatch = true;   // the rules changed under the life
				}
			}
			// g16: the boss rush never lets the engine end the match by itself (its director ends it): EndHold, in both of its modes.
			bool bossRush = global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode == global::MeleeTerraria.Common.Terrasmash.TerrasmashMode.BossRush;
			if (rules == MatchRules.Smash)
			{
				m = MeleeModesNative.Smash(stocks, global::MeleeTerraria.Common.UI.Results.ResultsSystem.SuddenDeathRunning ? 0 : Math.Clamp(global::MeleeTerraria.Common.Terrasmash.MatchNumbers.TimeLimit(cfg?.TimeLimitSeconds ?? 0), 0, 5999));
				if (bossRush || playerStock)
				{
					// v2.1 Stock mode: the run's lives are the engine's stocks, no clock, the director decides the end.
					m.EndPolicy = MeleeModesNative.EndHold;
					m.TimeLimitS = 0;
				}
			}
			else
			{
				m = MeleeModesNative.Stamina(hp == MeleeModesNative.StaminaHpDefault ? 0 : hp, bossRush ? MeleeModesNative.EndHold : MeleeModesNative.EndAuto);
			}
			var plan = AnchorActive || (global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode == global::MeleeTerraria.Common.Terrasmash.TerrasmashMode.Terrasmash
				&& global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Plan?.Teams == true)
				? global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Plan : null;
            int teamRc = TeamMatchSetup.PrepareMatch(plan, ref m, notice =>
            {
                Log("[modes] " + notice);
                ChatOnce(notice);
            });
            if (teamRc < 0) return teamRc;
            int rc = MeleeModesNative.SetMatch(ref m);
			if (rc < 0)
			{
				Log($"[modes] mtb_set_match refused ({MeleeModesNative.Describe(rc)}): the engine keeps its old rules");
				ForgetLife();
				return rc;
			}
			AppliedRules = rules;
			Log(rules == MatchRules.Smash
				? $"[modes] creation with Smash rules: {m.Stocks} stocks, timer {m.TimeLimitS} s, {AppliedPoints?.Length ?? 0} FD points"
				: $"[modes] creation with stamina rules: {(m.StartHp == 0 ? 150 : m.StartHp)} HP" + (AppliedPoints != null ? $", one life around the anchor ({AppliedPoints.Length} FD points)" : ""));
			CarryLife(rules, newMatch, hp, stocks);
			global::MeleeTerraria.Common.BossRush.BossRushSystem.BeforeCreation();
			global::MeleeTerraria.Common.UI.Results.ResultsSystem.BeforeSuddenDeathCreation();
			return rc;
		}

		/// <summary>FD's points moved by (anchor origin - collision origin) / 3.5, the y axis flipped. Null if sent.
		/// Terrain (no built stage): points 0..7 keep their X and sit that point's own Y above the ground under the column.
		/// The stock KO's appear height (the higher camera bound) rises by the same column rise as joints 4..7; the lower
		/// camera bound and the blast zones stay. A built stage sends the published points.</summary>
		private static string SendAnchorPoints(CollisionMesh mesh)
		{
			if (mesh == null)
				return "no collision";
			if (!MeleeModesNative.HasStagePoints)
				return "this melee_core.dll has no mtb_set_stage_points";
			var pts = Points(out string why);
			if (pts == null)
				return why;
			if (FinalDestinationWorld.Current == null)
			{
				var world = new TerrasmashWorld();
				var lifted = new MeleeModesNative.MtbStagePoint[pts.Length];
				var ids = new int[pts.Length];
				var xs = new float[pts.Length];
				var ys = new float[pts.Length];
				for (int i = 0; i < pts.Length; i++)
				{
					ids[i] = pts[i].Id;
					xs[i] = pts[i].X;
					ys[i] = pts[i].Y;
				}
				SpawnHeight.LiftAnchorPoints(world, AnchorOriginPx.X, AnchorOriginPx.Y, ids, xs, ys);
				for (int i = 0; i < pts.Length; i++)
				{
					var q = pts[i];
					q.Y = ys[i];
					lifted[i] = q;
				}
				pts = lifted;
			}
			var moved = StageFile.MoveToAnchor(pts, AnchorOriginPx.X, AnchorOriginPx.Y, mesh.OriginPxX, mesh.OriginPxY);
			int rc = MeleeModesNative.SetStagePoints(moved, moved.Length);
			if (rc < 0)
				return "mtb_set_stage_points " + MeleeModesNative.Describe(rc);
			AppliedPoints = moved;
			return null;
		}

		private static MeleeModesNative.MtbStagePoint[] _points, _stagePoints, _stagePointsOf;
		private static ArenaStage _stagePointsFor;
		private static string _pointsFrom, _pointsWhy;

		/// <summary>
		/// FD's general points from the user's GrNLa.dat (EngineConfig.MeleeFilesDir), read once per folder. big-battlefield: with
		/// <see cref="AnchorStage"/> Big Battlefield, the same table with that stage's spawns 0..3, respawns 4..7, camera bounds 0x95 / 0x96
		/// and blast zones 0x97 / 0x98 (FinalDestinationShape.EnginePoints; the camera centre 0x94 and the rest as read), so every reader
		/// (the engine's mtb_set_stage_points, TryAnchorBox's camera cap and KO boxes, the CPUs' and sudden death's spawns) plays that stage.
		/// </summary>
		public static MeleeModesNative.MtbStagePoint[] Points(out string why)
		{
			var ec = ModContent.GetInstance<EngineConfig>();
			string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ec?.MeleeFilesDir);
			if (_pointsFrom != dir)
			{
				_pointsFrom = dir;
				_points = StageFile.ReadPoints(Path.Combine(dir, StageFile.FinalDestinationFile), out _pointsWhy);
				if (_points != null)
					Log($"[modes] {StageFile.FinalDestinationFile}: {_points.Length} general points read from {dir}");
			}
			why = _points == null ? $"{StageFile.FinalDestinationFile} not readable in {dir}: {_pointsWhy}" : null;
			if (_points == null || AnchorStage == ArenaStage.FinalDestination)
				return _points;
			if (_stagePoints == null || !ReferenceEquals(_stagePointsOf, _points) || _stagePointsFor != AnchorStage)
			{
				_stagePointsOf = _points;
				_stagePointsFor = AnchorStage;
				_stagePoints = StageFile.Override(_points, global::MeleeTerraria.Common.Terrasmash.FinalDestinationWorld.ShapeFor(AnchorStage).EnginePoints());
				Log($"[modes] {FinalDestinationShape.TitleOf(AnchorStage)}: its spawns, respawns, camera bounds and blast zones replace {StageFile.FinalDestinationFile}'s ({_stagePoints.Length} points)");
			}
			return _stagePoints;
		}

		/// <summary>The anchor's box in world pixels (blast zones 0x97/0x98, or the camera bounds 0x95/0x96), when the file
		/// gives them. For drawing and debugging only: the KO is the engine's.</summary>
		public static bool TryAnchorBox(int topLeftId, int bottomRightId, out Rectangle box)
		{
			box = default;
			var pts = Points(out _);
			if (!AnchorActive || pts == null || !StageFile.TryGet(pts, topLeftId, out var a) || !StageFile.TryGet(pts, bottomRightId, out var b))
				return false;
			float l = AnchorOriginPx.X + a.X * MeleeUnits.ToPixels, t = AnchorOriginPx.Y - a.Y * MeleeUnits.ToPixels;
			float r = AnchorOriginPx.X + b.X * MeleeUnits.ToPixels, bt = AnchorOriginPx.Y - b.Y * MeleeUnits.ToPixels;
			box = new Rectangle((int)l, (int)t, (int)(r - l), (int)(bt - t));
			return true;
		}

		// ---------------------------------------------------------------- the life that a re-creation keeps

		/// <summary>Every slot as the last step left it (Terraria-free: MatchLife.cs).</summary>
		private static readonly MatchLife _life = new MatchLife();

		/// <summary>terrarian-p1: a copy of the life snapshot, taken before a Terrarian start tries a creation that may fail.</summary>
		internal static MatchLife SaveLife() => _life.Copy();

		/// <summary>
		/// terrarian-p1 (Astra review 3, H3): a Terrarian start failed after its creation began. The life from before it comes back and the
		/// next creation is NOT a new match, so that creation (the one that rebuilds the match that was up) gives every slot its life back
		/// (CarryLife: mtb_set_slot_carry), as a resync does.
		/// </summary>
		internal static void RestoreLifeForUndo(MatchLife saved)
		{
			_life.CopyFrom(saved);
			_fresh = false;
		}
		// What the latest creation is, for the life that follows it.
		private static int _createdHp, _createdStocks;

		private static void ForgetLife() => _life.Forget();

		/// <summary>The kind of fighter the session is creating (EngineDriver sets it before the creation), or -1.</summary>
		private static int CreatingKind() => EngineDriver.Session?.CharKind ?? -1;

		/// <summary>
		/// Decides whether this creation re-creates the life in progress (a resync after Terraria moved the player, an arena
		/// recovery) or starts a new one, and in the first case sends the earlier life with mtb_set_slot_carry. Every other
		/// creation (a new match, other rules, another fighter, another HP / stocks option) is fresh. Attempt 1 gave a new match
		/// to every creation: a resync refilled the stocks and the HP, and a KO at 0 HP came back at 150.
		/// </summary>
		private static void CarryLife(MatchRules rules, bool newMatch, int hp, int stocks)
		{
			string why = _life.WhyFresh(newMatch, (int)rules, CreatingKind(), hp, stocks);
			_createdHp = hp;
			_createdStocks = stocks;
			if (why != null)
			{
				Log("[modes] fresh life: " + why);
				ForgetLife();
				return;
			}
			CarriedSlots = _life.Apply(Log);
			if (CarriedSlots == 0)
				ForgetLife();
		}

		// ---------------------------------------------------------------- reads after every step

		/// <summary>True when Slot0 holds the read of the last engine step.</summary>
		public static bool HasSlot0 { get; private set; }

		/// <summary>Slot 0's match numbers after the last step (mtb_read_slot_match).</summary>
		public static MeleeModesNative.MtbSlotMatch Slot0;

		/// <summary>Set for one host frame when slot 0 has just been KO'd at 0 HP (stamina) or lost its last stock (Smash).</summary>
		public static bool JustEliminated { get; private set; }

		/// <summary>Set when slot 0 lost a stock in the last step (Smash).</summary>
		public static bool JustLostStock { get; private set; }

		/// <summary>Set for one host frame when PercentKO ended a life (the next one is on the respawn platform).</summary>
		public static bool JustPercentKO { get; private set; }

		/// <summary>Set for one host frame when PercentKO ended the SECOND fighter's life (Ice Climbers' Nana).</summary>
		public static bool JustSubKO { get; private set; }

		/// <summary>Lives PercentKO has ended since the last creation.</summary>
		public static int PercentKOs { get; private set; }

		/// <summary>Lives PercentKO has ended for the second fighter (Nana) since the last creation.</summary>
		public static int SubKOs { get; private set; }

		/// <summary>PercentKO's threshold (ModesConfig.PercentKOThreshold).</summary>
		public static int Threshold => Math.Clamp(ModContent.GetInstance<ModesConfig>()?.PercentKOThreshold ?? 200, 1, 999);

		private static int _lastState = -1, _lastStocks = -1;
		private static bool _spawnKnown;
		private static float _spawnX, _spawnY, _spawnFacing;

		/// <summary>
		/// EngineDriver.AfterStep (subscribed by ModesSystem). Reads slot 0's match numbers (a pure read) and keeps every slot's
		/// life for a re-creation. With PercentKO it is also the host's KO (section 8): in the read after the step where the
		/// engine's float is at or past the threshold AND hitlag_frames is 0, the life ends and mtb_respawn_percent starts the
		/// next one on the respawn platform where this creation's first step stood (the fighter's own spawn), with the float at
		/// 0. Ice Climbers' Nana is the same with her own float (mtb_respawn_percent_ex): she dies at the threshold too. Nothing
		/// in C# writes a percent.
		/// </summary>
		public static void OnAfterStep(Player p, EngineSession s)
		{
			if (AfterStepCore(s))
				return;   // terrarian-p1: slot 0 is out; the partners' step ran there (DetachedStep)
			if (s == null || !HasSlot0)
				return;
			// The life a re-creation would keep is the one AFTER the host's own KO of this frame (the fighter is already on the
			// platform with the float at 0), so those two are read again.
			var sm = Slot0;
			float percent = s.State.Percent;
			if (JustPercentKO || JustSubKO)
			{
				if (MeleeModesNative.ReadSlotMatch(0, out var again) >= 0 && MeleeCore.ReadStateSlot(0, out MtbFighterState st) >= 0)
				{
					sm = again;
					Slot0 = again;   // the HUD shows the new life this frame
					percent = st.Percent;
				}
			}
			KeepLife(s, sm, percent);
		}

		/// <summary>True when slot 0 is out (the Terrarian next to partners) and the partners' own step ran instead.</summary>
		private static bool AfterStepCore(EngineSession s)
		{
			JustEliminated = false;
			JustLostStock = false;
			JustPercentKO = false;
			JustSubKO = false;
			if (!MeleeModesNative.TryBind())
			{
				HasSlot0 = false;
				return false;
			}
			// terrarian-p1 (Astra review 3, H4): with slot 0 taken out there is no slot 0 to read, but the partners' Percent KO at the
			// threshold and their life for a re-creation do not depend on it (before, both were skipped here: P2-P4 over the threshold
			// were never KO'd next to the Terrarian).
			if (s?.LocalDetached == true)
			{
				HasSlot0 = false;
				DetachedStep.Run(AppliedRules == MatchRules.Percent, () => NotePlannedOverThreshold(s),
					() => _life.KeepWithoutSlot0((int)AppliedRules, s.CharKind, _createdHp, _createdStocks, s.LocalHeld));
				return true;
			}
			if (MeleeModesNative.ReadSlotMatch(0, out var sm) < 0)
			{
				HasSlot0 = false;
				return false;
			}
			bool fresh = !HasSlot0;
			Slot0 = sm;
			HasSlot0 = true;
			if (!fresh)
			{
				JustEliminated = sm.PlayerState == MeleeModesNative.StateEliminated && _lastState != MeleeModesNative.StateEliminated;
				JustLostStock = sm.StocksLeft < _lastStocks;
			}
			_lastState = sm.PlayerState;
			_lastStocks = sm.StocksLeft;

			if (AppliedRules != MatchRules.Percent || s == null)
				return false;
			MtbFighterState st = s.State;
			if (!_spawnKnown)
			{
				_spawnKnown = true;
				_spawnX = st.PosX;
				_spawnY = st.PosY;
				_spawnFacing = st.Facing < 0f ? -1f : 1f;
				PercentKOs = 0;
				SubKOs = 0;
			}
			// Terrasmash places every port after the same wait. The creation point is only for an anchored percent match.
			NotePlannedOverThreshold(s);
			if (st.Percent >= Threshold && st.HitlagFrames == 0f)
			{
				bool place = global::MeleeTerraria.Common.Terrasmash.TerrasmashModes.OwesLocalRespawn(
					global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode, AnchorActive, false, true);
				if (place)
					global::MeleeTerraria.Common.Terrasmash.LocalRespawn.NoteImmediate(0);
				else
				{
					int rc = MeleeModesNative.RespawnPercent(0, _spawnX, _spawnY, _spawnFacing);
					Log($"[modes] PercentKO: float {st.Percent:F2} >= {Threshold} with hitlag 0 at frame {st.Frame}: mtb_respawn_percent " +
					    $"({_spawnX:F2}, {_spawnY:F2}) -> {MeleeModesNative.Describe(rc)}");
					if (rc >= 0)
					{
						PercentKOs++;
						JustPercentKO = true;
					}
				}
			}
			else if (sm.SubExists != 0 && sm.SubAsleep == 0 && sm.SubPercent >= Threshold && sm.SubHitlag == 0f)
			{
				// Nana: her own float crossed the threshold while Popo's did not.
				if (!MeleeModesNative.HasRespawnPercentEx)
				{
					if (!_warnedNoSub)
						Log("[modes] PercentKO cannot KO the second fighter (Nana): this melee_core.dll has no mtb_respawn_percent_ex");
					_warnedNoSub = true;
					return false;
				}
				int rc = MeleeModesNative.RespawnPercentEx(0, 1, _spawnX, _spawnY, _spawnFacing);
				Log($"[modes] PercentKO: second fighter's float {sm.SubPercent:F2} >= {Threshold} with hitlag 0 at frame {st.Frame}: " +
				    $"mtb_respawn_percent_ex ({_spawnX:F2}, {_spawnY:F2}) -> {MeleeModesNative.Describe(rc)}");
				if (rc >= 0)
				{
					SubKOs++;
					JustSubKO = true;
				}
			}
			return false;
		}

		/// <summary>P2-P4 in Terrasmash cross the percent threshold on their own clocks. Slot 0 is the block above. Arena modes do not owe this.</summary>
		private static void NotePlannedOverThreshold(EngineSession s)
		{
			if (s == null || !global::MeleeTerraria.Common.Terrasmash.TerrasmashModes.OwesLocalRespawn(
				    global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode, AnchorActive, false, true))
				return;
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
			{
				if (!s.IsPlanned(slot))
					continue;
				MtbFighterState st = s.OtherStates[slot];
				if (st.Exists == 0 || st.Percent < Threshold || st.HitlagFrames != 0f)
					continue;
				global::MeleeTerraria.Common.Terrasmash.LocalRespawn.NoteImmediate(slot);
			}
		}

		/// <summary>Remembers every slot the engine has, as this step left it, for the next re-creation.</summary>
		private static void KeepLife(EngineSession s, MeleeModesNative.MtbSlotMatch sm0, float percent0)
			=> _life.Keep(sm0, percent0, (int)AppliedRules, s.CharKind, _createdHp, _createdStocks);

		/// <summary>True when the HUD should show HP (the slot plays stamina).</summary>
		public static bool ShowsHp => HasSlot0 && Slot0.FlagsB2 != 0;

		private static void ChatOnce(string msg)
		{
			if (!Main.dedServ)
				Main.NewText(msg, new Color(255, 200, 120));
		}
	}
}
