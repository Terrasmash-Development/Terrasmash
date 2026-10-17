// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// One frame of melee_core.dll per Terraria tick (both run at 60 fps), for the local player in
	/// single player. Called ONLY from the hooks in MeleePlayer and FighterDrawLayer, and only when
	/// <see cref="EngineConfig.Enabled"/>. Every method returns false / leaves things untouched when the
	/// engine is not available, and the mod carries on with the C# engine (CONTRACT.md, the C &lt;-&gt; C#
	/// boundary: fallback until the next match or world entry). The 3D renderer cannot draw a fighter without the engine,
	/// so after a give-up the player is shown as the Terraria player and the chat says why (FighterRenderer).
	///
	/// Decisions of this version (docs/ENGINE_BRIDGE.md):
	///  - A6, how the engine writes the player: by POSITION. The feet go where the engine says, velocity
	///    is zeroed and SuppressHostMovement keeps Terraria from moving the player a second time.
	///  - A9, origin: local. Melee (0, 0) is a pixel point fixed when the fighter is created (the tile
	///    edge under its feet); it moves only when the fighter is created again.
	///  - Collision: loaded ONCE in a window around the fighter and reloaded only when the fighter nears
	///    the window's edge (the arena budget lives in EngineSession). Reloads are logged, never chatted.
	///  - Which fighter: the lab's MELEE_FIGHTER (LabCharKind) if set, else the one picked in the character select
	///    panel (K, SelectFighter), else Mario. Picking another fighter while playing re-creates the fighter where
	///    the player stands, through the same Spawn the lab uses (reset + init + create): no hot swap inside the
	///    engine. docs/FIGHTERS_3D.md section 11.
	/// </summary>
	public static partial class EngineDriver
	{
		public const int WindowTilesW = 120, WindowTilesH = 68;
		public const int ReloadMarginTiles = 16;
		public const float ResyncMarginPx = 16f;
		public const float SpawnLiftUnits = 1f;
		public const int MinTicksBetweenReloads = 30;

		// 24x16 and 16x16 last (fire run, finding 5): 16x16 has 256 cells, so never more than 256 joints, and no terrain tried
		// went past 833 lines there (5000 random grids + adversarial patterns, scratchpad fire-findings FFHost "search"); 30x20
		// overflows on a checkerboard of blocks (300 joints > 256). The engine no longer gives up on dense tiles.
		private static readonly (int W, int H)[] WindowSizes = { (WindowTilesW, WindowTilesH), (60, 34), (30, 20), (24, 16), (16, 16) };

		private static EngineSession _session;
		private static bool _gaveUp;
		private static bool _reentering;
		/// <summary>The fighter of the current re-entry exists. That request's one automatic try is spent until the session lives past warmup.</summary>
		private static bool _reentryAttemptSpent;
		private static string _giveUpReason;
		private static long _worldKey = long.MinValue;
		private static bool _haveTarget;
		private static Vector2 _targetFeet;
		private static uint _lastReloadTick;
		private static int? _selectedCharKind;
		private static bool _respawnRequested;
		private static uint _placedTick = uint.MaxValue;

		/// <summary>
		/// Host nudges undone by <see cref="PostUpdate"/> (Terraria moved the player less than the resync margin after the engine
		/// placed it), and host moves left for the resync (more than the margin). Diagnostics (docs/RENDER_BUGS.md).
		/// </summary>
		public static int HostNudges, HostMovesKept;

		public static EngineSession Session => _session;

		/// <summary>True after the engine gave up in this world (the C# engine took over until the next match or world entry).</summary>
		public static bool GaveUp => _gaveUp;

		/// <summary>Why the engine gave up, in English, short enough for the chat (details in client.log).</summary>
		public static string GiveUpReason => _giveUpReason;

		/// <summary>On screen (not chat) when a new match could not restart the native engine. Empty when there is nothing to say.</summary>
		public static string ScreenNotice { get; private set; }

		/// <summary>True after a re-entry's fighter was created, until that session lives past warmup or the next explicit request.</summary>
		internal static bool ReentryAttemptSpent => _reentryAttemptSpent;

		/// <summary>An explicit request (Start, anchor, rematch, a round, a KO) gets one new automatic try.</summary>
		internal static void AllowOneReentry() => _reentryAttemptSpent = false;

		/// <summary>
		/// A step left the engine alive. Past warmup the re-entry try is no longer spent.
		/// The give-up of that same step returns before this and still sees the bit.
		/// </summary>
		private static void NoteEngineLived()
			=> EngineReenter.NoteLiveStep(ref _reentryAttemptSpent, _session.StepsSinceSpawn, EngineSession.WarmupSteps);

		/// <summary>
		/// Raised on the main thread right before a fighter of this CharacterKind is created (world entry, a re-creation,
		/// a fighter change), so the renderer can load its model before the first frame that shows it.
		/// </summary>
		public static event Action<int> FighterCreating;

		/// <summary>
		/// Raised on the main thread right after every engine step of the local fighter (State is the new frame), for the
		/// hit bridge (Common/Combat/HitBridge.cs, docs/HIT_BRIDGE.md): its Melee hitboxes are read and tested against the
		/// Terraria enemies here. A handler that throws is logged once and the engine carries on.
		/// </summary>
		public static event Action<Player, EngineSession> AfterStep;
		private static readonly StepSubscribers<Player, EngineSession> _afterStepDispatch = new();

		/// <summary>
		/// LAB ONLY (LabScript, MELEE_LAB_RIVAL=1): when set, every spawn also creates slot 1 (a Mario on a
		/// neutral pad) this many Melee units to the right of the player's fighter, on the same floor. Null
		/// (the default, and always outside the lab) creates no rival.
		/// </summary>
		public static float? LabRivalDxUnits;
		public static float LabRivalFacing = -1f;

		/// <summary>LAB ONLY (fire tests): the CharacterKind of the rival; Mario by default.</summary>
		public static int LabRivalCharKind = EngineSession.MarioCharKind;

		/// <summary>
		/// LAB ONLY (LabScript, MELEE_FIGHTER; docs/FIGHTERS_ORACLE.md section 8): the CharacterKind (CSS) of
		/// slot 0 in every session created from now on. Null = the panel's choice (or Mario). Wins over the panel.
		/// </summary>
		public static int? LabCharKind;

		/// <summary>The CharacterKind (CSS) the next fighter is created with.</summary>
		public static int WantedCharKind => LabCharKind ?? _selectedCharKind ?? EngineSession.MarioCharKind;

		/// <summary>
		/// The character select panel's choice (MeleeRoster.Entry.Css). Without a session it only takes effect at the
		/// next creation; with a live fighter of another kind, the fighter is created again on the next tick.
		/// </summary>
		public static void SelectFighter(int css)
		{
			_selectedCharKind = css;
			if (_session != null && _session.HasFighter && _session.CharKind != WantedCharKind)
				_respawnRequested = true;
		}

		/// <summary>Melee units -> Terraria world pixels with the current session's origin (drawing).</summary>
		public static Vector2 UnitsToWorld(float ux, float uy)
			=> _session?.Mesh == null ? Vector2.Zero
			 : new Vector2(TileCollision.UnitsToPxX(ux, _session.Mesh.OriginPxX), TileCollision.UnitsToPxY(uy, _session.Mesh.OriginPxY));

		private static bool Applies(Player p) => p.whoAmI == Main.myPlayer && Main.netMode == NetmodeID.SinglePlayer;

		/// <summary>True while the engine, not the C# code, owns this player's movement and its 3D pose.</summary>
		public static bool Active(Player p)
			=> Applies(p) && !_gaveUp && _session != null && _session.Ready && _session.HasFighter && !_session.LocalDetached && _haveTarget;

		private static Vector2 Feet(Player p) => new(p.position.X + p.width * 0.5f, p.position.Y + p.height);

		/// <summary>The fighter's feet in world pixels after the last step (NaN without a fighter): the camera's fallback.</summary>
		public static Vector2 TargetFeet => _haveTarget ? _targetFeet : new Vector2(float.NaN, float.NaN);

		/// <summary>Publish an in-place slot-0 respawn to the host in the same tick, without re-creating the other slots.</summary>
		internal static void SyncLocalRespawn(Player p)
		{
			if (_session?.Mesh == null || MeleeCore.ReadStateSlot(0, out var state) < 0)
				return;
			_session.State = state;
			_targetFeet = new Vector2(TileCollision.UnitsToPxX(state.PosX, _session.Mesh.OriginPxX),
			                          TileCollision.UnitsToPxY(state.PosY, _session.Mesh.OriginPxY));
			p.RemoveAllGrapplingHooks();
			Common.Combat.NpcTargetWorldState.ForgetVanillaTongue(p);   // U01: the Wall of Flesh's tongue does not survive the respawn
			p.position = new Vector2(_targetFeet.X - p.width * 0.5f, _targetFeet.Y - p.height);
			p.velocity = Vector2.Zero;
			p.fallStart = (int)(p.position.Y / 16f);
			p.direction = state.Facing < 0f ? -1 : 1;
		}

		/// <summary>
		/// True while Terraria has moved this player away from where the engine put it (a teleport, a respawn, the KO
		/// respawn, Terraria's own physics while the select panel is open...): the engine re-creates the fighter at the
		/// feet on its next PreUpdate (the resync); until then the renderer shows the Terraria player there, instead of a
		/// fighter left behind at the old spot. Same threshold as the resync.
		/// </summary>
		public static bool HostMovedPlayer(Player p)
			=> Active(p) && Vector2.Distance(Feet(p), _targetFeet) > ResyncMarginPx;

		// ---------------------------------------------------------------- hooks

		/// <summary>From MeleePlayer.PreUpdate. True: the engine ran this frame and the C# rules must not.</summary>
		public static bool PreUpdate(MeleePlayer mp)
		{
			Player p = mp.Player;
			if (!Applies(p))
				return false;
			int spawnsSeen = _session?.Spawns ?? 0;
			// One signal: any pending re-creation, armed here, consumed once in ReenterAfterGiveUp.
			// The safe end screen owns the run until it finishes: a request armed underneath it waits.
			if (!global::MeleeTerraria.Common.UI.Results.ResultsSystem.SafeEndOwnsRun
				&& !global::MeleeTerraria.Common.Modes.MeleeModes.EndScreenCancelled)
			{
				if (_gaveUp && global::MeleeTerraria.Common.Modes.MeleeModes.RecreatePending)
					global::MeleeTerraria.Common.Modes.MeleeModes.ArmReentry();
				if (EngineReenter.Should(_gaveUp, global::MeleeTerraria.Common.Modes.MeleeModes.FreshMatchPending))
					ReenterAfterGiveUp();
			}
			if (!EnsureFighter(p))
				return false;
			// UI ownership freezes all native slots and their hit capsules, like the pause menu.
			if (MeleeCursorSystem.Active)
				return true;

			// A creation of this tick (the "entry" inside EnsureFighter, the fighter change, the damage mode): the
			// player is only placed on the new fighter in PostUpdateRunSpeeds, later this same tick, so until then the
			// resync's distance measures the spawn's own relocation (LiftOutOfSolid, the engine's spawn resolution),
			// not a host move. Checking anyway created the fighter a second time at once (real logs: a "damage mode"
			// creation with the spawn lifted out of a solid was followed by a "resync" creation in the same tick).
			bool createdThisTick = _session.Spawns != spawnsSeen;

			// A fighter was picked in the panel: create it where the player stands (same path as a resync).
			if (_respawnRequested)
			{
				_respawnRequested = false;
				if (_session.CharKind != WantedCharKind)
				{
					if (!SpawnAt(p, "fighter change"))
						return false;
					createdThisTick = true;
				}
			}

			// Integration (wave 1, docs/DAMAGE_MODES.md H2): a mode change (G, the select screen's Start) re-creates the fighter here.
			if (global::MeleeTerraria.Common.Modes.MeleeModes.TakeRecreateRequest())
			{
				if (!SpawnAt(p, "damage mode"))
					return false;
				createdThisTick = true;
			}

			// Terraria moved the player itself (HostOwnsMovement ended, a teleport, a respawn): the fighter
			// is created again where the player is (contract: "put the fighter back at the feet").
			if (!createdThisTick && Vector2.Distance(Feet(p), _targetFeet) > ResyncMarginPx)
			{
				Vector2 delta = Feet(p) - _targetFeet;
				Log($"[engine] resync requested at host tick {Main.GameUpdateCount}: feet delta ({delta.X:R}, {delta.Y:R}) px; " +
				    $"fighter action {_session.State.ActionState}, airborne {_session.State.Airborne}, floor line {_session.State.FloorLine}", chat: false);
				if (!(_session.LocalHandOverSeen && HasCompanions ? RejoinLocal(p, WantedCharKind) : SpawnAt(p, "resync")))
					return false;
			}

			if (!InsideReloadBox(p) && Main.GameUpdateCount - _lastReloadTick >= MinTicksBetweenReloads && !Reload(p))
				return false;

			MtbPad pad = EnginePad.FromRaw(MeleeControls.Read(p));
			LocalPads.Feed(_session);   // agent:fable-p2: the pads of the plan's local humans in slots 1..3 (their own controllers)
			MeleeCameraSystem.BeforeStep(_session);   // a new creation gets its camera follow mode (docs/RENDER_BUGS.md)
			_session.Step(pad);
			if (!_session.Ready)
				return GiveUp("the engine stopped", _session.FailReason);
			NoteEngineLived();
			MtbFighterState s = _session.State;
			_targetFeet = new Vector2(TileCollision.UnitsToPxX(s.PosX, _session.Mesh.OriginPxX),
			                          TileCollision.UnitsToPxY(s.PosY, _session.Mesh.OriginPxY));
			p.direction = s.Facing < 0f ? -1 : 1;
			_afterStepDispatch.Invoke(AfterStep, p, _session, message => Log(message, chat: false));
			return true;
		}

		/// <summary>From MeleePlayer.PostUpdateRunSpeeds. True: the position was written by the engine.</summary>
		public static bool PostUpdateRunSpeeds(MeleePlayer mp)
		{
			Player p = mp.Player;
			if (!Active(p))
				return false;
			p.position = new Vector2(_targetFeet.X - p.width * 0.5f, _targetFeet.Y - p.height);
			p.velocity = Vector2.Zero;
			MeleeMovement.SuppressHostMovement(p);
			p.direction = _session.State.Facing < 0f ? -1 : 1;
			// Terraria's own movement of this player (slopes, steps, conveyor belts...) is skipped until MeleePlayer.PostUpdate.
			HostMovementGate.Begin(p);
			_placedTick = Main.GameUpdateCount;
			return true;
		}

		/// <summary>
		/// From MeleePlayer.PostUpdate, at the end of the player's update: the rectangle goes back onto the engine's feet if
		/// Terraria nudged it after PostUpdateRunSpeeds (less than <see cref="ResyncMarginPx"/>), so the next PreUpdate sees no
		/// host move, NPCs and traps meet the fighter where it is, and nothing drifts. A larger move (an item teleport, a
		/// portal) is Terraria's and is left for the resync. gfxOffY (Terraria's slope smoothing) is zeroed.
		/// </summary>
		public static void PostUpdate(MeleePlayer mp)
		{
			HostMovementGate.End();
			Player p = mp.Player;
			if (_placedTick != Main.GameUpdateCount || !Active(p))
				return;
			_placedTick = uint.MaxValue;
			var want = new Vector2(_targetFeet.X - p.width * 0.5f, _targetFeet.Y - p.height);
			float d = Vector2.Distance(p.position, want);
			if (d > 0f)
			{
				if (d <= ResyncMarginPx)
				{
					p.position = want;
					HostNudges++;
				}
				else
					HostMovesKept++;
			}
			p.velocity = Vector2.Zero;
			p.gfxOffY = 0f;
		}

		/// <summary>
		/// RETIRED with the sprite-sheet fighter (FighterDrawLayer no longer calls it): the sheet and cell that followed
		/// action_state and action_frame. Kept because it has no side effects and documents the old mapping.
		/// </summary>
		public static void OverrideClip(Player player, Fighter fighter, ref string clip, ref int frame)
		{
			if (!Active(player))
				return;
			MtbFighterState s = _session.State;
			var (name, _) = EngineActionClips.ClipFor(s.ActionState, s.Airborne != 0, fighter.HasClip);
			if (name == null || !fighter.Clips.TryGetValue(name, out AnimClip c))
				return;
			clip = name;
			int cell = (int)(s.ActionFrame / c.FramesPerCell);
			frame = Math.Clamp(cell, 0, Math.Max(0, c.Frames - 1));
		}

		// ---------------------------------------------------------------- lifecycle

		/// <summary>End ownership immediately; the next pick creates a fresh native session.</summary>
		public static void ReleaseFighter()
		{
			HostMovementGate.End();
			_companionTick = uint.MaxValue;
			_session?.Shutdown();
			_session = null;
			_haveTarget = _respawnRequested = _gaveUp = _reentering = _reentryAttemptSpent = false;
			_giveUpReason = null;
			ScreenNotice = null;
			_worldKey = long.MinValue;
			_selectedCharKind = null;
			_placedTick = uint.MaxValue;
			LocalPads.Reset();
			MeleeCameraSystem.ReleaseFighter();
			Common.Rendering.FighterRenderer.ReleaseFighter();
			Common.UI.Hud.HudSystem.ReleaseFighter();
		}

		private static bool EnsureFighter(Player p)
		{
			// A new world ends a previous fallback (contract). No ModSystem on purpose: with the switch off
			// nothing in this folder may run, so the world change is detected here, lazily.
			// [hypothesis] the WorldFileData object is a new instance per world entry.
			long key = ((long)Main.worldID << 32) | (uint)RuntimeHelpers.GetHashCode(Main.ActiveWorldFileData);
			if (key != _worldKey)
			{
				_worldKey = key;
				_gaveUp = false;
				_giveUpReason = null;
				ScreenNotice = null;
				_reentering = false;
				_reentryAttemptSpent = false;
				_haveTarget = false;
				_respawnRequested = false;
				_session?.Shutdown();
				_session = null;
			}
			if (_gaveUp)
				return false;
			if (_session == null)
			{
				var cfg = ModContent.GetInstance<EngineConfig>();
				_session = new EngineSession { Log = m => Log(m, chat: false), CharKind = WantedCharKind };
				string dll = TerrasmashLocations.EngineDll(cfg?.EngineDllPath);
				string files = TerrasmashLocations.Files(cfg?.MeleeFilesDir);
				if (!System.IO.File.Exists(dll))
				{
					FirstRunNotice.ShowDll(dll);
					FirstRunNotice.ShowSetupIfMissing();
					return GiveUp(FirstRunNotice.DllSentence(dll), "the file is not there");
				}
				FirstRunNotice.ShowSetupIfMissing();
				if (!System.IO.Directory.Exists(files))
				{
					FirstRunNotice.ShowSetup(files);
					return GiveUp(FirstRunNotice.SetupSentence(files), "the files directory is not there");
				}
				if (!_session.Start(dll, files))
					return GiveUp("melee_core.dll could not start", _session.FailReason);
				Log($"[engine] melee_core.dll ready: {MeleeCore.LoadedPath} (MTB v{_session.Abi.Version}, " +
				    $"limits {_session.Abi.MaxVerts}/{_session.Abi.MaxLines})", chat: false);
			}
			if (!_session.HasFighter && !SpawnAt(p, "entry"))
				return false;
			return true;
		}

		/// <summary>
		/// The engine itself keeps the fighter's input off during "Ready" (mtb_set_start_lock armed at the match start's
		/// creation, docs/ENGINE_READY_INPUT.md): the select screen's countdown then lets the real pads through (Melee VS),
		/// instead of neutral ones. False with a DLL without the export, without a fighter, or after a re-creation without it.
		/// </summary>
		public static bool StartLockArmed => !_gaveUp && _session != null && _session.HasFighter && _session.StartLockArmed;

		private static bool SpawnAt(Player p, string why)
		{
			MeleeCameraSystem.NoteCreation(why);
			Vector2 feet = Feet(p);
			int ox = (int)MathF.Round(feet.X);
			int oy = (int)MathF.Round(feet.Y / TileCollision.TilePx) * TileCollision.TilePx;
			CollisionMesh mesh = BuildWindow(feet, ox, oy, out string err);
			float ux = TileCollision.PxToUnitsX((int)MathF.Round(feet.X), ox);
			float uy = TileCollision.PxToUnitsY((int)MathF.Round(feet.Y), oy) + SpawnLiftUnits;
			// A new match (the stage select, key G) creates at the stage point. Feet + 1 u is the resync and the
			// fighter change: the player is already standing where the fighter should be. On a built stage the point
			// is the published one (FD y = 10, Big Battlefield's dump). On terrain it is that height above the ground
			// under the column, so a hill does not swallow it down to the floor.
			if (why == "damage mode" && TryArenaSpawn(ox, oy, out float matchX, out float matchY))
			{
				ux = matchX;
				uy = matchY;
			}
			RivalSpec rival = LabRivalDxUnits.HasValue
				? new RivalSpec { CharKind = LabRivalCharKind, X = ux + LabRivalDxUnits.Value, Y = uy, Facing = LabRivalFacing }
				: null;
			// docs/TERRASMASH_MODES.md "CPU de entrenamiento": the CPU dummies of an original mode's match, in the same creation
			// (null = none). Before FighterCreating, so the renderer preloads their models too.
			SlotSpec[] dummies = CpuDummies.ForCreation(_session, ox, oy, why);
			if (dummies?.Length > 0)
			{
				var fighters = new (int X, int Y)[dummies.Length + 1];
				fighters[0] = ((int)MathF.Floor(feet.X / TileCollision.TilePx), (int)MathF.Floor(feet.Y / TileCollision.TilePx));
				for (int i = 0; i < dummies.Length; i++)
					fighters[i + 1] = ((int)MathF.Floor(TileCollision.UnitsToPxX(dummies[i].X, ox) / TileCollision.TilePx),
						(int)MathF.Floor(TileCollision.UnitsToPxY(dummies[i].Y, oy) / TileCollision.TilePx));
				mesh = LocalCollisionWindows.Build(fighters, TileCollisionWorld.Classify, ox, oy, out err);
			}
			if (mesh == null)
				return GiveUp("the terrain around the player is too complex for the engine's collision", err);
			int kind = WantedCharKind;
			_session.CharKind = kind;
			// The renderer loads this fighter's model now (a frame that already re-creates the engine), not on the
			// first frame that shows it (docs/FIGHTERS_3D.md, section 12).
			try { FighterCreating?.Invoke(kind); }
			catch (Exception e) { ModContent.GetInstance<MeleeTerraria>()?.Logger.Warn("[engine] FighterCreating handler failed: " + e.Message); }
			// Every creation during Ready keeps the lock until GO, including a resync in this tick.
			_session.StartLockFrames = global::MeleeTerraria.Common.UI.Css.CssMatchStart.ReadyStepsLeft;
			if (!_session.Spawn(mesh, ux, uy, p.direction < 0 ? -1f : 1f, rival, dummies))
				return GiveUp("the fighter could not be created", _session.FailReason);
			if (global::MeleeTerraria.Common.UI.Css.CssMatchStart.ReadyStepsLeft > 0 && !_session.StartLockArmed)
				global::MeleeTerraria.Common.UI.Css.CssMatchStart.InputLocked = true;
			if (dummies != null)
				Log($"[engine] extra fighters (CPU dummies, local humans): {_session.OtherCount} of {dummies.Length} created ({string.Join<SlotSpec>("; ", dummies)})", chat: false);
			if (_session.StartLockArmed)
				Log($"[engine] Ready: the input stays off in the engine until GO; the countdown feeds the real pads", chat: false);
			if (rival != null)
				Log($"[engine] rival (slot 1) {(_session.HasRival ? "created" : "NOT created")} at ({rival.X}, {rival.Y}) u, facing {rival.Facing}", chat: false);
			MtbFighterState s = _session.State;
			_targetFeet = new Vector2(TileCollision.UnitsToPxX(s.PosX, ox), TileCollision.UnitsToPxY(s.PosY, oy));
			_haveTarget = true;
			_lastReloadTick = Main.GameUpdateCount;
			// A re-entry's spawn spends the try. Do not wipe a failure notice that this spawn did not earn:
			// the step below may still give up, and that notice is what stops the referee from asking again.
			bool fromReentry = _reentering;
			EngineReenter.NoteSpawn(ref _reentering, ref _reentryAttemptSpent);
			if (!fromReentry)
				ScreenNotice = null;
			Log($"[engine] fighter created ({why}, spawn {_session.Spawns}, character kind {kind}): {mesh.Summary()}", chat: false);
			return true;
		}

		/// <summary>
		/// The local port's match-start point in this creation's units. Built arena: the stage's P1 point (the same point
		/// MoveLocalPlayerToSpawn stands on). Terrain: that point's height above the ground under its column.
		/// </summary>
		private static bool TryArenaSpawn(int originPxX, int originPxY, out float ux, out float uy)
		{
			ux = uy = 0f;
			if (!MeleeModes.AnchorActive || FinalDestinationWorld.FinalDestinationStage.Spawns.Length == 0)
				return false;
			bool built = FinalDestinationWorld.Current != null;
			var stage = built ? FinalDestinationWorld.Shape : FinalDestinationWorld.FinalDestinationStage;
			var published = stage.Spawns[0];
			var point = SpawnHeight.StageSpawn(built, published, MeleeModes.AnchorOriginPx.X, MeleeModes.AnchorOriginPx.Y,
				built ? null : new TerrasmashWorld());
			(ux, uy) = CpuDummyRules.StageToCreation(point.X, point.Y, MeleeModes.AnchorOriginPx.X, MeleeModes.AnchorOriginPx.Y,
				originPxX, originPxY, MeleeUnits.ToPixels);
			return float.IsFinite(ux) && float.IsFinite(uy);
		}

		private static bool Reload(Player p)
		{
			CollisionMesh old = _session.Mesh;
			CollisionMesh mesh = BuildWindow(Feet(p), old.OriginPxX, old.OriginPxY, out string err);
			var fighters = new System.Collections.Generic.List<(int X, int Y)>();
			fighters.Add(((int)MathF.Floor(Feet(p).X / TileCollision.TilePx), (int)MathF.Floor(Feet(p).Y / TileCollision.TilePx)));
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
				if (_session.HasOther(slot) && !(_session.IsPlanned(slot) && _session.OtherStates[slot].ActionState <= 11))
					fighters.Add(((int)MathF.Floor(TileCollision.UnitsToPxX(_session.OtherStates[slot].PosX, old.OriginPxX) / TileCollision.TilePx),
						(int)MathF.Floor(TileCollision.UnitsToPxY(_session.OtherStates[slot].PosY, old.OriginPxY) / TileCollision.TilePx)));
			if (fighters.Count > 1)
				mesh = LocalCollisionWindows.Build(fighters.ToArray(), TileCollisionWorld.Classify, old.OriginPxX, old.OriginPxY, out err);
			if (mesh == null)
				return GiveUp("the terrain around the player is too complex for the engine's collision", err);
			int recoveries = _session.ArenaRecoveries;
			if (!_session.ReloadCollision(mesh))
				return GiveUp("reloading the engine's collision failed", _session.FailReason);
			_lastReloadTick = Main.GameUpdateCount;
			// Frequent (every time the player leaves the window): the log only.
			Log($"[engine] collision reloaded: {_session.CollisionLoads} loads, {_session.LoadsSinceInit}/" +
			    $"{_session.ReloadBudget} since init, {_session.ArenaRecoveries} arena recoveries" +
			    (_session.ArenaRecoveries != recoveries ? " (the fighter was created again)" : ""), chat: false);
			return true;
		}

		private static bool InsideReloadBox(Player p)
		{
			CollisionMesh m = _session.Mesh;
			int margin = Math.Min(ReloadMarginTiles, Math.Min(m.Width, m.Height) / 4);
			Vector2 f = Feet(p);
			int tx = (int)(f.X / TileCollision.TilePx), ty = (int)(f.Y / TileCollision.TilePx);
			if (LocalCollisionWindows.IsUnion(m)) return LocalCollisionWindows.Contains(m, tx, ty, 3);
			return tx >= m.TileX + margin && tx < m.TileX + m.Width - margin
			    && ty >= m.TileY + margin && ty < m.TileY + m.Height - margin;
		}

		/// <summary>Samples Main.tile around the feet; shrinks the window if it does not fit the engine's limits.</summary>
		private static CollisionMesh BuildWindow(Vector2 feet, int ox, int oy, out string why)
		{
			why = null;
			int cx = (int)(feet.X / TileCollision.TilePx), cy = (int)(feet.Y / TileCollision.TilePx);
			foreach (var (w, h) in WindowSizes)
			{
				int x0 = cx - w / 2, y0 = cy - h / 2;
				CollisionMesh mesh = TileCollision.Build(Sample(x0, y0, w, h), x0, y0, ox, oy, out why);
				if (mesh != null)
					return mesh;
			}
			why = $"collision window too complex even at {WindowSizes[^1].W}x{WindowSizes[^1].H} tiles: " + why;
			return null;
		}

		// Integration (wave 1, docs/COLLISION_MELEE.md hook 1): the collision piece's sampling, so the driver's own spawn and
		// reload already see slopes, half blocks and platforms (TileCollisionStreaming skips identical reloads by hash).
		private static TileCell[,] Sample(int x0, int y0, int w, int h)
		{
			return TileCollisionWorld.Sample(x0, y0, w, h);
		}

		/// <summary>
		/// The engine stops until the next match or world entry: the C# engine takes over. <paramref name="reason"/> is
		/// short English for the chat notice (FighterRenderer shows "Melee fighter unavailable (the Melee engine gave up: ...)");
		/// the raw <paramref name="detail"/> from EngineSession / TileCollision goes to client.log only. A failed re-entry
		/// also leaves <see cref="ScreenNotice"/> for the interface (not the chat). A mode with a match end cancels a
		/// re-entry that was already requested and ends the run on the safe end screen.
		/// </summary>
		private static bool GiveUp(string reason, string detail)
		{
			bool failedAttempt = EngineReenter.AttemptFailed(_reentering, _reentryAttemptSpent);
			EngineReenter.NoteGiveUp(ref _gaveUp, ref _reentering);
			_haveTarget = false;
			_giveUpReason = reason;
			if (EngineReenter.EndScreenCancelsReentry(
					global::MeleeTerraria.Common.Terrasmash.TerrasmashModes.HasMatchEnd(
						global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode)))
				global::MeleeTerraria.Common.Modes.MeleeModes.CancelReentryForEndScreen();
			if (failedAttempt)
			{
				ScreenNotice = EngineReenter.FailedReentryNotice(reason);
				global::MeleeTerraria.Common.Modes.MeleeModes.DropFailedReentry();
			}
			Log($"[engine] gave up, the C# engine takes over until the next match or world entry: {reason}" +
			    (string.IsNullOrEmpty(detail) ? "" : $" ({detail})"), chat: false);
			return false;
		}

		/// <summary>
		/// A new match after a give-up. Closes live calls, resets the DLL, drops the session and lets
		/// <see cref="EnsureFighter"/> start it again. The fresh-match flag is consumed first so a failed start
		/// does not try again every frame.
		/// </summary>
		private static void ReenterAfterGiveUp()
		{
			global::MeleeTerraria.Common.Modes.MeleeModes.ConsumeFreshMatch();
			EngineReenter.BeginReentry(ref _gaveUp, ref _reentering);
			MeleeCore.CloseCalls();
			_session?.Shutdown();
			_session = null;
			_haveTarget = _respawnRequested = false;
			_giveUpReason = null;
			ScreenNotice = null;
			// The new session's first spawn is 1 again. Drop the camera, KO token and hit state that keyed on the old one.
			LocalPads.Reset();
			MeleeCameraSystem.ReleaseFighter();
			Common.Rendering.FighterRenderer.ReleaseFighter();
			Common.UI.Hud.HudSystem.ReleaseFighter();
			Common.Combat.HitBridge.Reset();
			CameraLimitSystem.ReleaseFighter();
			NativeBossCameraSystem.ReleaseFighter();
			Log("[engine] a new match starts the native engine again after it gave up", chat: false);
		}

		private static void Log(string msg, bool chat)
		{
			// Every caller passes chat: false. The flag stays so a future line cannot reach the chat from here:
			// fighter created, Ready and arena reloads are client.log only. FighterRenderer says a give-up.
			if (chat)
				msg = "[chat closed] " + msg;
			ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(msg);
		}
	}
}
