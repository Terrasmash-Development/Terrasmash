// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.Rendering;
using MeleeTerraria.Common.Systems;

namespace MeleeTerraria.Common.Camera
{
	/// <summary>
	/// Melee's camera in Terraria (docs/RENDER_BUGS.md, "Implementacion"; decisions D-user-melee-camera and
	/// D-user-camera-default). The camera and the fighter come from ONE source, the engine state after the same step: the
	/// screen follows the engine's match camera (mtb_read_camera), never the Terraria player's rectangle.
	///  - The match camera needs Final Destination's camera block at every creation (mtb_set_stage_camera, read from the user's
	///    GrNLa.dat): <see cref="BeforeCreateFighters"/>, a hook in EngineSession.Spawn right after the damage modes' one.
	///  - With the arena anchor (FD's points sent by the modes) it is Melee's camera exactly: its bounds, blast zones and
	///    off-screen rules around the anchor. Exploring, the stage's camera centre travels with the fighters
	///    (mtb_set_camera_follow, MTB v2.13, from <see cref="BeforeStep"/>) and the magnifier is off, so nothing clamps and no
	///    off-screen damage is counted. A DLL without mtb_set_camera_follow explores with a rigid follow of the engine's feet.
	///  - Every draw: <see cref="PrepareFrame"/> (from FighterRenderer.OnPreDraw, before the render targets) computes the frame
	///    with <see cref="CameraRig"/>; ModifyScreenPosition writes it; ModifyTransformMatrix sets the zoom and gives the world
	///    matrix back the fraction Terraria truncated (a detour of SpriteViewMatrix.Rebuild), so the world scrolls smoothly.
	///  - Terraria's camera comes back whenever Terraria owns the player (mount, hook, rope, bed, death, chair, the Wall of
	///    Flesh's tongue, shimmer, a teleport the engine has not caught up with), with a short zoom ease between the two.
	/// </summary>
	public sealed class MeleeCameraSystem : ModSystem
	{
		private static readonly CameraRig.ZoomEase Ease = new();
		private static readonly CameraRig.Recovery Recovery = new();
		private static readonly CameraRecreation Recreation = new();
		private static bool _resyncCreation, _cutPending, _cutView;
		// agent:g6-camera-viewport: the viewport contract's epoch (ViewportContract.Epoch) and what the last published contract was
		// made of, so a resize, an aspect / UI-scale change or a new creation bumps it too.
		private static uint _epoch;
		private static int _epochBackW, _epochBackH, _epochSpawn = int.MinValue;
		private static PixelRect _epochContent;
		private static float _epochUi;
		private static ViewportAspect _epochAspect;
		private static bool _epochSeeded;

		/// <summary>The viewport contract's epoch: bumped on every discontinuity (see <see cref="ViewportContract.Epoch"/>).</summary>
		public static uint ViewportEpoch => _epoch;

		/// <summary>agent:ans-camera (row 43): the epoch of the PICTURE: every discontinuity bumps it except a fighter's respawn
		/// (<see cref="CutForRespawn"/>), so the camera-limit KO keeps the other players' seniority across it.</summary>
		public static uint PictureEpoch => _pictureEpoch;

		private static uint _pictureEpoch;

		private static void BumpEpoch(bool picture = true)
		{
			_epoch = _epoch == uint.MaxValue ? 1 : _epoch + 1;
			if (picture)
				_pictureEpoch = _pictureEpoch == uint.MaxValue ? 1 : _pictureEpoch + 1;
		}

		internal static void CutForDiscontinuity() => Cut(picture: true);

		/// <summary>agent:ans-camera (row 43): the same camera cut for a fighter's respawn in place (LocalRespawn), without bumping
		/// <see cref="PictureEpoch"/>: nobody else's camera-limit seniority is reset by it.</summary>
		internal static void CutForRespawn() => Cut(picture: false);

		private static void Cut(bool picture)
		{
			Recreation.Reset();
			Recovery.Reset();
			Ease.Reset();
			_resyncCreation = false;
			_cutPending = true;
			_cutView = true;
			_prepared = false;
			BumpEpoch(picture);
		}

		/// <summary>R12 / R23: the arena anchor placed or removed (key G) is a discontinuity: a fresh epoch, no stale view or origin.</summary>
		private static void OnAnchorChanged(bool active) => CutForDiscontinuity();

		internal static void NoteCreation(string reason)
		{
			bool resync = reason == "resync" && !_cutPending;
			if (!resync) CutForDiscontinuity();
			_resyncCreation = resync;
			_cutPending = false;
		}

		private static void Teleport(On_Player.orig_Teleport orig, Player p, Vector2 position, int style, int extraInfo)
		{
			if (p.whoAmI == Main.myPlayer) CutForDiscontinuity();
			orig(p, position, style, extraInfo);
		}

		private static CameraSnapshot _snap;
		private static CameraFrame _frame;
		private static bool _prepared, _asked, _arena, _followWanted, _followOn;
		private static double _askedX, _askedY;
		private static double _zoomShown = -1;
		private static bool _zoomOverridden;
		private static int _lastSpawn = -1;
		private static Vector2 _subPixel, _subPixelApplied;
		private static FieldInfo _fTransform;
		private static bool _subPixelBroken, _broken;
		// docs/RENDER_BUGS.md "Arreglo (ronda tras la verificacion)": ZoomMatrix / NormalizedTransformationmatrix get the same
		// fraction (P2-2); the last valid camera follows the feet through MTB_E_CAMERA steps (P2-1/P3-C); a failed follow falls back to the
		// engine's feet for that creation and skips Melee's camera while exploring from then on (P3-4).
		private static FieldInfo _fZoomMatrix, _fNormalized;
		private static bool _zoomShiftBroken, _feetOnly, _followBroken;
		private static int _held;
		// docs/RENDER_BUGS.md "Encuadre y lupa": the magnifier's is_offscreen bits after the last step (mtb_read_camera_offscreen)
		// and that step's own camera (never the held one), for Common/UI/Hud/MagnifierSystem.
		private static int _offscreenBits;
		private static CameraSnapshot _stepSnap;

		/// <summary>Bit slot = Melee's magnifier shows that slot's fighter after the last step (0: none, or no camera / export).</summary>
		public static int OffscreenBits => _offscreenBits;

		/// <summary>The camera read after the last step (screen_pos and subject_pos place the bubbles); Valid false when unusable.</summary>
		public static CameraSnapshot StepSnapshot => _stepSnap;

		private static MeleeCameraNative.MtbStageCamera _fd;
		private static string _fdFrom, _fdWhy;
		private static bool _fdOk;
		private static readonly System.Collections.Generic.HashSet<string> Said = new();

		/// <summary>The camera prepared for the current draw (Active false = Terraria's camera).</summary>
		public static CameraFrame Frame => _frame;

		/// <summary>The last engine camera read (after the last step).</summary>
		public static CameraSnapshot Snapshot => _snap;

		/// <summary>True when this creation runs Melee's camera with the stage centre following the fighters.</summary>
		public static bool Following => _followOn;

		/// <summary>Steps whose camera read answered MTB_E_CAMERA (an unusable match camera), since the mod loaded: the lab autotest's D19 counts them.</summary>
		public static int CameraErrors;

		/// <summary>g52: the shared Melee camera is the session's picture in Terrasmash (held across a KO and a respawn). Not "this draw's frame is active".</summary>
		private static bool _sharedHeld;

		/// <summary>g52: Terrasmash should show the 16:9 frame. False for the anchor, for every other mode, and when Melee's camera is off or has failed over to the feet.</summary>
		public static bool TerrasmashSharedFrame =>
			(!MeleeModes.AnchorActive && TerrarianView.Shared(Main.LocalPlayer)) ||
			global::MeleeTerraria.Common.Terrasmash.TerrasmashModes.SharedWidescreen(
				global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode, MeleeModes.AnchorActive, _sharedHeld);

		/// <summary>Recomputes <see cref="_sharedHeld"/>. A false <see cref="_followWanted"/> during the next creation does not drop a hold; a failed follow does.</summary>
		private static void UpdateSharedHold()
		{
			bool melee = !_broken && !_followBroken && !_feetOnly && !Main.dedServ && EngineConfig.Enabled && Config?.UseMeleeCamera != false;
			_sharedHeld = global::MeleeTerraria.Common.Terrasmash.TerrasmashModes.UpdateSharedHold(
				_sharedHeld, melee, global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode,
				MeleeModes.AnchorActive, _followWanted, _followOn, humans: 0);
		}

		/// <summary>True when this creation runs Melee's camera inside the arena anchor's Final Destination.</summary>
		public static bool Arena => _arena;

		private static void Log(string m) => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info("[camera] " + m);

		private static void LogOnce(string key, string m)
		{
			if (Said.Add(key)) Log(m);
		}

		public override void Load()
		{
			if (Main.dedServ)
				return;
			EngineDriver.AfterStep += OnAfterStep;
			On_Player.Teleport += Teleport;
			MeleeModes.AnchorChanged += OnAnchorChanged;
			_fTransform = typeof(SpriteViewMatrix).GetField("_transformationMatrix", BindingFlags.Instance | BindingFlags.NonPublic);
			if (_fTransform == null || _fTransform.FieldType != typeof(Matrix))
			{
				_subPixelBroken = true;
				Log("SpriteViewMatrix._transformationMatrix not found: the camera snaps to whole pixels");
			}
			_fZoomMatrix = typeof(SpriteViewMatrix).GetField("_zoomMatrix", BindingFlags.Instance | BindingFlags.NonPublic);
			_fNormalized = typeof(SpriteViewMatrix).GetField("_normalizedTransformationMatrix", BindingFlags.Instance | BindingFlags.NonPublic);
			if (_fZoomMatrix?.FieldType != typeof(Matrix) || _fNormalized?.FieldType != typeof(Matrix))
			{
				_zoomShiftBroken = true;
				Log("SpriteViewMatrix._zoomMatrix / _normalizedTransformationMatrix not found: damage numbers and health bars stay on whole pixels");
			}
			On_SpriteViewMatrix.Rebuild += Rebuild;
		}

		public override void Unload()
		{
			EngineDriver.AfterStep -= OnAfterStep;
			On_Player.Teleport -= Teleport;
			MeleeModes.AnchorChanged -= OnAnchorChanged;
			_fTransform = null;
			_fZoomMatrix = _fNormalized = null;
		}

		public override void OnWorldLoad() => ResetState();

		public override void OnWorldUnload() => ResetState();

		public static void ReleaseFighter()
		{
			ResetState();
			if (!Main.dedServ)
				Main.GameViewMatrix.Zoom = new Vector2(Main.ForcedMinimumZoom * MathHelper.Clamp(Main.GameZoomTarget, 1f, 2f));
		}

		private static void ResetState()
		{
			_resyncCreation = _cutPending = _cutView = false;
			_snap = default;
			_frame = default;
			_prepared = _asked = _arena = _followWanted = _followOn = false;
			_sharedHeld = false;
			_zoomShown = -1;
			_zoomOverridden = false;
			Ease.Reset();
			Recovery.Reset();
			Recreation.Reset();
			_lastSpawn = -1;
			_held = 0;
			_feetOnly = _followBroken = false;
			_subPixel = _subPixelApplied = Vector2.Zero;
			_offscreenBits = 0;
			_stepSnap = default;
			CameraSubjects.Reset();
			ViewportContract.Clear();
			_epochSeeded = false;
			BumpEpoch();
		}

		private static CameraConfig Config => ModContent.GetInstance<CameraConfig>();

		// ---------------------------------------------------------------- the engine side

		/// <summary>
		/// HOOK (EngineSession.Spawn, after MeleeModes.BeforeCreateFighters, before mtb_create_fighters): sends Final Destination's
		/// camera block, which turns Melee's match camera on for this creation, when it can be used: in the arena (the modes sent
		/// FD's points), or exploring with a DLL that can make the stage follow (mtb_set_camera_follow). Never fails the session.
		/// </summary>
		public static void BeforeCreateFighters()
		{
			_followWanted = false;
			_followOn = false;
			_arena = false;
			_snap.Valid = false;
			try
			{
				if (Main.dedServ || Config?.UseMeleeCamera == false)
					return;
				if (!MeleeCameraNative.TryBind())
				{
					LogOnce("nobind", "Melee's camera is not available (" + MeleeCameraNative.Why + "): the screen follows the engine's feet");
					return;
				}
				bool arena = MeleeModes.AnchorActive && MeleeModes.AppliedPoints != null;
				if (!arena && !MeleeCameraNative.HasFollow)
				{
					LogOnce("nofollow", "this melee_core.dll has no mtb_set_camera_follow (MTB v2.13): exploring, the screen follows the engine's feet with Terraria's zoom; the arena anchor still gets Melee's camera");
					return;
				}
				if (!arena && _followBroken)
				{
					// P3-4: without the follow mode Melee's camera would stay inside the stage's bounds around the creation point,
					// with the magnifier and its off-screen damage on; no camera block = no match camera while exploring.
					LogOnce("followbroken", "mtb_set_camera_follow failed earlier in this world: exploring without Melee's camera (the screen follows the engine's feet)");
					return;
				}
				if (!FinalDestinationCamera(out MeleeCameraNative.MtbStageCamera cam))
					return;
				int rc = MeleeCameraNative.SetStageCamera(ref cam);
				if (rc < 0)
				{
					LogOnce("setcam" + rc, $"mtb_set_stage_camera refused Final Destination's block ({MeleeCameraNative.Describe(rc)}): the screen follows the engine's feet");
					return;
				}
				_arena = arena;
				_followWanted = !arena;
			}
			catch (Exception e)
			{
				LogOnce("hookfail", "the camera's creation hook failed (the screen follows the engine's feet): " + e.Message);
			}
			finally
			{
				UpdateSharedHold();
			}
		}

		private static bool FinalDestinationCamera(out MeleeCameraNative.MtbStageCamera cam)
		{
			var ec = ModContent.GetInstance<EngineConfig>();
			string dir = global::MeleeTerraria.Common.Configs.TerrasmashLocations.Files(ec?.MeleeFilesDir);
			if (_fdFrom != dir)
			{
				_fdFrom = dir;
				_fdOk = StageCameraFile.TryRead(Path.Combine(dir, StageCameraFile.FinalDestinationFile), out _fd, out _fdWhy);
				Log(_fdOk ? $"Final Destination's camera from {dir}: {StageCameraFile.Describe(_fd)}"
				          : $"Final Destination's camera block not readable in {dir} ({_fdWhy}): the screen follows the engine's feet");
			}
			cam = _fd;
			return _fdOk;
		}

		/// <summary>From EngineDriver.PreUpdate right before every engine step: a new creation gets its follow mode.</summary>
		public static void BeforeStep(EngineSession s)
		{
			UpdateSharedHold();
			HostVisibility.Publish(s);
			if (s == null || s.Spawns == _lastSpawn)
				return;
			_lastSpawn = s.Spawns;
			// agent:camera-dead-focus: a creation that brings a fighter back KO'd (a round's carried re-creation) has it out of the camera from
			// its first step, and everybody else a subject again (the DLL clears the mask at every creation).
			CameraSubjects.Refresh(s);
			_snap.Valid = false;
			_followOn = false;
			_feetOnly = false;
			_held = 0;
			if (!_followWanted)
				return;
			int rc;
			// agent:ans-camera (URGENT, "se bugea al lanzar a los enemigos" / Kirby swallowing): melee_core.dll up to v2.47 averages EVERY
			// slot's main fighter for the followed point (mtb_cam.c mtbcam_point, slot -1), the phantom victim of the grabs, swallows
			// and buries included (NpcGrab.EnsurePhantom creates it later in this creation, parked at (-9000, 9000) u or held next to
			// the NPC): the stage centre and its camera bounds jumped thousands of units away. With P1 the only fighter of the
			// creation, following slot 0 is the same point the mean gave and the phantom can never enter it. Several fighters still
			// need the mean (MTB v2.48 skips the phantom in it; an older engine never gets a phantom: PhantomCameraPolicy).
			int followSlot = OnlyLocalFighter(s) ? 0 : MeleeCameraNative.FollowAllFighters;
			try { rc = MeleeCameraNative.SetCameraFollow(MeleeCameraNative.FollowOn, followSlot, MeleeCameraNative.FollowNoOffscreen); }
			catch (Exception e) { rc = MeleeCore.E_INTERNAL; LogOnce("followthrow", "mtb_set_camera_follow threw: " + e.Message); }
			_followOn = rc >= 0;
			if (rc < 0)
			{
				// P3-4 of docs/VERIFY_camera.md: exploring, a camera bound to the creation point is worse than the feet camera. The
				// engine keeps its match camera (and the magnifier) until the next creation, which then explores without it.
				_feetOnly = true;
				_followBroken = true;
				LogOnce("follow" + rc, $"mtb_set_camera_follow failed ({MeleeCameraNative.Describe(rc)}): the screen follows the engine's feet; later creations explore without Melee's camera");
			}
			else
				LogOnce("followok" + (followSlot == 0 ? "0" : "all"), "Melee's camera follows " + (followSlot == 0 ? "the local fighter (the creation's only fighter)" : "the mean of the creation's fighters") +
				        " anywhere (mtb_set_camera_follow), off-screen damage off while exploring");
			UpdateSharedHold();
		}

		/// <summary>agent:ans-camera (URGENT): no other fighter (human or CPU) planned or alive in slots 1..3 of this creation.</summary>
		private static bool OnlyLocalFighter(EngineSession s)
		{
			for (int k = 1; k < MeleeCore.MaxSlots; k++)
				if (s.HasOther(k) || s.OtherSpec(k) != null)
					return false;
			return true;
		}

		/// <summary>agent:ans-camera (URGENT, the user's rule "los luchadores fantasma no deberían de mover la cámara bajo ninguna
		/// circunstancia"): MTB v2.48 keeps the phantom victim out of every camera path of the engine (follow point, subjects, on/off
		/// screen bits).</summary>
		public const uint PhantomSafeMinor = PhantomCameraPolicy.SafeMinor;

		private static string _phantomSafeFor;
		private static PhantomCameraPolicy.Situation _engine;

		/// <summary>The loaded melee_core.dll's version as PhantomCameraPolicy reads it (MtbAbiV2.reserved0); read once per loaded DLL.</summary>
		private static PhantomCameraPolicy.Situation LoadedEngine
		{
			get
			{
				if (!MeleeCore.IsLoaded) return default;
				if (_phantomSafeFor != MeleeCore.LoadedPath)
				{
					_phantomSafeFor = MeleeCore.LoadedPath;
					_engine = default;
					if (MeleeCore.AbiV2(out MtbAbiV2 abi) >= 0)
					{
						_engine.AbiRead = true;
						_engine.EngineMinor = abi.Reserved0;
					}
				}
				return _engine;
			}
		}

		/// <summary>The loaded melee_core.dll is MTB v2.48 or later: it keeps the phantom out of every camera path.</summary>
		public static bool EngineKeepsPhantomOutOfCamera => PhantomCameraPolicy.MayCreatePhantom(LoadedEngine);

		/// <summary>The loaded engine's MTB minor (0 when unread), for the logs.</summary>
		public static uint LoadedEngineMinor => LoadedEngine.EngineMinor;

		/// <summary>agent:ans-camera (review R1 finding 1, FIX_ANS_CAMERA_R3.md point 1): true when a phantom victim must NOT be created:
		/// an engine before v2.48, in ANY camera situation (the arena / anchor camera included, any number of fighters, any mode;
		/// PhantomCameraPolicy). NpcGrab then creates no phantom (enemy grabs, swallows and buries whiff) until v2.48 is installed.</summary>
		public static bool PhantomWouldMoveCamera => !EngineKeepsPhantomOutOfCamera;

		/// <summary>EngineDriver.AfterStep: the camera after this step, with the collision origin it is relative to.</summary>
		private static void OnAfterStep(Player p, EngineSession s)
		{
			if (s?.Mesh == null || !MeleeCameraNative.Available)
			{
				_snap.Valid = false;
				_offscreenBits = 0;
				_stepSnap = default;
				return;
			}
			// agent:camera-dead-focus: who the camera frames from the next step on (a fighter KO'd past Melee's death time is out of it).
			// Nobody standing: the read's interest, eye/position and fov are replaced with the last shot. The engine keeps integrating
			// the fallen bodies; the snapshot below is what the screen applies. A respawn (somebody stands) releases it on that step.
			CameraSubjects.Refresh(s);
			int rc = MeleeCameraNative.ReadCamera(out MeleeCameraNative.MtbCameraState c);
			if (TileCollision.LabArmed) // at-p3-inert-camera
			{
				if (rc == MeleeCameraNative.E_CAMERA)
					CameraErrors++;
			}
			// A failed read stays the unusable struct CameraRig already keeps the last view for. It must not become the held shot.
			if (rc >= 0)
				CameraSubjects.HoldFraming(ref c);
			// agent:ans-camera (URGENT): the phantom victim (MeleeCore.HiddenMask, PhantomPool) is never one of the fighters Melee counts
			// on screen: its bit made the camera fit (CameraRig.FitZoom) zoom out after a held / thrown enemy (OnscreenMask 1 -> 9 in
			// the live trace), and it never gets a magnifier.
			uint phantomBit = (uint)MeleeCore.HiddenMask;
			c.OnscreenMask &= ~phantomBit;
			var fresh = new CameraSnapshot
			{
				Valid = !_feetOnly && rc >= 0 && (c.Flags & MeleeCameraNative.CamCobj) != 0,
				State = c,
				OriginPxX = s.Mesh.OriginPxX,
				OriginPxY = s.Mesh.OriginPxY,
				Frame = c.Frame,
				Spawn = s.Spawns,
			};
			// P2-1: MTB_E_CAMERA (the step itself ran, EngineSession keeps it) holds the last valid view of this creation for up to
			// CameraRig.HoldSteps steps instead of jumping to the feet camera and easing the zoom out and back in.
			_snap = CameraRig.Hold(fresh, _snap, ref _held);
			// The magnifier follows this step only: an unusable camera marks nobody off screen (mtb.h, MTB_E_CAMERA).
			_stepSnap = fresh;
			int bits = fresh.Valid ? MeleeCameraNative.ReadOffscreen() : 0;
			_offscreenBits = bits > 0 ? bits & 0x3F & (int)~phantomBit : 0;
			if (rc < 0 && rc != MeleeCore.E_UNSUPPORTED)
				LogOnce("read" + rc, $"mtb_read_camera returned {MeleeCameraNative.Describe(rc)}: the screen keeps Melee's last view for up to {CameraRig.HoldSteps} steps, then follows the engine's feet while it lasts");
		}

		// ---------------------------------------------------------------- the draw side

		/// <summary>True while the engine, not Terraria, places the local player and its fighter (Entry frames included).</summary>
		private static bool EngineOwnsView(Player p)
		{
			if (p == null || !p.active || Main.gameMenu || Main.dedServ || !EngineConfig.Enabled || CharacterSelectSystem.IsOpen)
				return false;
			MeleePlayer mp = p.GetModPlayer<MeleePlayer>();
			if (!mp.MeleeModeActive || !EngineDriver.Active(p) || mp.HostOwnsMovement)
				return false;
			// A nearby terrain nudge awaits next tick's resync; do not flash Terraria's camera for that draw.
			Vector2 feet = new(p.position.X + p.width * 0.5f, p.position.Y + p.height);
			return Vector2.Distance(feet, EngineDriver.TargetFeet) <= CameraRecreation.MaxResyncDistance;
		}

		/// <summary>
		/// Computes this draw's camera. FighterRenderer.OnPreDraw calls it first, so its render targets use the same camera;
		/// ModifyScreenPosition calls it if nothing did. Once per draw.
		/// </summary>
		public static void PrepareFrame()
		{
			_prepared = true;
			_asked = false;
			UpdateSharedHold();
			if (_broken)
			{
				_frame = default;
				_zoomOverridden = false;
				PublishTerrariaContract();
				return;
			}
			try
			{
				PrepareFrameCore();
			}
			catch (Exception e)
			{
				// Never take Terraria's draw down: Terraria's camera from now on, and why in client.log.
				_broken = true;
				_frame = default;
				_zoomOverridden = false;
				Log("Melee's camera failed and is off until the mod reloads (Terraria's camera is used): " + e);
				PublishTerrariaContract();
			}
		}

		/// <summary>The contract of a draw with Terraria's camera (the camera off or broken): the game area still has its aspect.</summary>
		private static void PublishTerrariaContract()
		{
			try
			{
				BackBuffer(out int backW, out int backH);
				ViewportAspect aspect = AspectFor(backW, backH);
				PublishContract(backW, backH, ViewportMath.ContentRect(backW, backH, aspect), aspect, final: false);
			}
			catch (Exception)
			{
				// the contract is a convenience here; a draw without one falls back to the config's rectangle (ContentRectFor)
			}
		}

		private static void PrepareFrameCore()
		{
			Player p = Main.LocalPlayer;
			CameraConfig cfg = Config;
			bool duel = TerrarianView.Shared(p);
			bool owns = duel || EngineOwnsView(p);
			double terrariaZoom = Main.ForcedMinimumZoom * MathHelper.Clamp(Main.GameZoomTarget, 1f, 2f);
			Vector2 feet = duel ? p.Bottom : EngineDriver.TargetFeet;
			// agent:g6-camera-viewport: the game area of the viewport contract (CameraConfig.Aspect, decision D01), the one every
			// consumer shares; the frame's zoom fills its height with Melee's view. agent:ans-camera (row 22): a 4:3 screen plays 4:3.
			BackBuffer(out int backW, out int backH);
			ViewportAspect aspect = AspectFor(backW, backH);
			PixelRect content = ViewportMath.ContentRect(backW, backH, aspect);
			var inputs = new CameraRig.Inputs
			{
				EngineShown = owns,
				Snapshot = cfg?.UseMeleeCamera == false || _snap.Spawn != EngineDriver.Session?.Spawns ? default : _snap,
				FeetX = feet.X,
				FeetY = feet.Y,
				ScreenWidth = Main.screenWidth,
				ScreenHeight = Main.screenHeight,
				View = new CameraRig.Viewport(content.X, content.Y, content.Width, content.Height),
				MeleeZoom = _arena || cfg?.ExplorationCamera != CameraConfig.ExplorationCameraKind.Terraria,
				TerrariaZoom = terrariaZoom,
				MinZoom = Main.ForcedMinimumZoom,
			};
			// R24 (correction R2, M3): Melee's own zoom is the limit ONLY where a fighter that leaves the picture is shown by the
			// magnifier: the anchored arena (the host view, MTB 2.25, tells the engine exactly what the screen shows) and Terrasmash
			// with the camera-limit rule in force (its own host-side bubbles). Exploring otherwise (one human, a far CPU) the P3-3 fit
			// and the local-body clamp keep the local fighter on screen as before.
			_canonicalFrame = HostVisibility.UsesHostView && (_arena || CameraLimitSystem.Active);
			inputs.CanonicalZoom = _canonicalFrame;
			// The local fighter's body, not a boss. FitZoom and Recovery use it; bosses stay with the native solver.
			// agent:camera-dead-focus: not while the engine has accepted that the local fighter is out (CameraSubjects.AppliedMask).
			// A missing export or a failed call leaves the body in the picture, as it did before this task.
			if (p != null && p.active && !CameraSubjects.LocalFighterOut && !Terrasmash.TerrarianStock.Waiting)
			{
				inputs.Bodies = new[]
				{
					new CameraRig.WorldBox
					{
						MinX = p.position.X, MinY = p.position.Y,
						MaxX = p.position.X + p.width, MaxY = p.position.Y + p.height,
						Player = true,
					},
				};
			}
			// P3-3: the fighters Melee counts on screen stay inside the arena's 16:9 view, or the whole screen while exploring
			// g52: the shared frame fits inside the 16:9 picture. The full backbuffer would zoom the bodies out under the bars.
			inputs.Visible = _arena || TerrasmashSharedFrame ? inputs.View : new CameraRig.Viewport(0, 0, Main.screenWidth, Main.screenHeight);
			CameraFrame f = CameraRig.Compute(inputs);
			// docs/RENDER_BUGS.md "Encuadre y lupa": the framing is Melee's (same size against the picture's height) unless the
			// window is too small for it (the lab's 800x720: a 16:9 view of 450 lines), where Terraria's minimum zoom wins.
			if (f.Active && f.Source == CameraSource.Melee && f.ZoomClamped && f.MeleeZoom < inputs.MinZoom)
				LogOnce("minzoom", $"the 16:9 view ({inputs.View.Width}x{inputs.View.Height}) is too small for Melee's framing: Melee asks for zoom {f.MeleeZoom:F3}, Terraria's minimum is {inputs.MinZoom:F3}, so the view is closer than Melee's (a 16:9 window of 1280x720 or more frames exactly like Melee)");

			// The zoom eases for a few ticks when the source changes (a mount after the fighter...), never otherwise.
			if (f.Active && _cutView)
			{
				Ease.Reset();
				Ease.Source = f.Source;
				_cutView = false;
			}
			_zoomShown = Ease.Update(f.Active ? f.Source : CameraSource.Terraria, f.Active ? f.Zoom : terrariaZoom, Main.GameUpdateCount);
			if (f.Active && _zoomShown != f.Zoom)
				f = CameraRig.WithZoom(f, _zoomShown, Main.screenWidth, Main.screenHeight, inputs.View);
			_zoomOverridden = f.Active || Ease.Easing;
			f = Recovery.Update(f, inputs, cfg?.UseMeleeCamera != false ? _held : 0, Main.GameUpdateCount);
			// Terrain resyncs create a cold native camera at the same feet. Preserve only that transition.
			uint localMask = CameraSubjects.LocalFighterOut ? 0u : 1u;
			for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
				if (EngineDriver.Session?.IsHuman(slot) == true && (CameraSubjects.AppliedMask & CameraSubjectPolicy.MainBit(slot)) == 0) localMask |= 1u << slot;
			f = Recreation.Update(f, inputs, Main.GameUpdateCount, _resyncCreation, localMask);
			// agent:ans-camera (row 44): with the arena anchor the picture never shows past the blast zones (BlastZoneView.Cap: moved back
			// inside FD's 0x97 / 0x98 box around the anchor, zoomed in only if the picture is bigger than the box).
			if (duel) f = TerrarianView.Fit(f, in inputs, p);
			if (f.Active && (_arena || duel) && MeleeModes.AnchorActive && MeleeModes.TryAnchorBox(0x97, 0x98, out Rectangle blast))
			{
				f = BlastZoneView.Cap(f, inputs.View, Main.screenWidth, Main.screenHeight, blast.Left, blast.Top, blast.Right, blast.Bottom, out bool capped);
				if (capped)
					LogOnce("blastcap", $"the picture reached past a blast zone: kept inside the anchor's blast zones ({blast}); frame {f}");
			}
			if (f.Active) _zoomShown = f.Zoom;
			_frame = f;
			PublishContract(backW, backH, content, aspect, final: false);
		}

		// ---------------------------------------------------------------- the viewport contract (agent:g6-camera-viewport)

		private static void BackBuffer(out int w, out int h)
		{
			PresentationParameters pp = Main.instance?.GraphicsDevice?.PresentationParameters;
			w = pp != null && pp.BackBufferWidth > 0 ? pp.BackBufferWidth : Main.screenWidth;
			h = pp != null && pp.BackBufferHeight > 0 ? pp.BackBufferHeight : Main.screenHeight;
		}

		/// <summary>agent:ans-camera (row 22): the aspect played on a backbuffer of this size: 4:3 on a 4:3 screen, else the option.
		/// Round 2 (answer 118): 16:9 on any screen while Boss Rush is played (<see cref="BossRushWidescreen"/>).
		/// g52: the shared Terrasmash frame also plays 16:9 on any window, a 4:3 one included. Menus do not (<see cref="MenuViewport"/>).</summary>
		public static ViewportAspect AspectFor(int backW, int backH)
			=> ViewportMath.AspectFor(backW, backH, Config?.Aspect ?? ViewportAspect.Widescreen16x9,
				BossRushWidescreen, TerrasmashSharedFrame);

		/// <summary>
		/// agent:ans-camera (round 2, answer 118; the user: "Forcemos 16:9 en modo boss rush aún con resolución 4:3, pero ojo, solo con
		/// este modo por ser más complicado de mantener foco en los bosses en 4:3"): true while a Boss Rush match is on (from
		/// TerrasmashSystem.Begin of a BossRush plan, which sets the mode, to its EndMatch, which puts the default back; or while the
		/// run's director runs). The game area is then 16:9 on any screen: a 4:3 one gets a 16:9 band with the anchor's bars above and
		/// below, and the resolution is never touched (WidescreenSystem decides at world entry and does not read this). Every other
		/// mode keeps row 22 (a 4:3 screen plays 4:3). The Boss Rush screens before the match (its character select and stage select)
		/// pass their own plan's mode to <see cref="MenuViewport"/>.
		/// </summary>
		public static bool BossRushWidescreen
			=> ViewportMath.ForcesWidescreen(global::MeleeTerraria.Common.Terrasmash.TerrasmashSystem.Mode)
			   || global::MeleeTerraria.Common.BossRush.BossRushSystem.Running;

		/// <summary>The game area for a backbuffer of this size (CameraConfig.Aspect): the contract's when it is of that size.</summary>
		public static PixelRect ContentRectFor(int backW, int backH)
		{
			ViewportContract c = ViewportContract.Current;
			if (ViewportContract.Published && c.BackBufferWidth == backW && c.BackBufferHeight == backH)
				return c.Content;
			return ViewportMath.ContentRect(backW, backH, AspectFor(backW, backH));
		}

		/// <summary>agent:ans-camera (row 23): what the player sees on a backbuffer of this size: the contract's
		/// <see cref="ViewportContract.Visible"/> (the game area with the bars of the arena anchor, else the whole screen).
		/// g52: without a matching contract, the shared Terrasmash frame uses the content rectangle too.</summary>
		public static PixelRect VisibleRectFor(int backW, int backH)
		{
			ViewportContract c = ViewportContract.Current;
			if (ViewportContract.Published && c.BackBufferWidth == backW && c.BackBufferHeight == backH)
				return c.Visible;
			return MeleeModes.AnchorActive || TerrasmashSharedFrame ? ContentRectFor(backW, backH) : new PixelRect(0, 0, backW, backH);
		}

		/// <summary>agent:ans-camera (row 24): the rectangle of Melee's full-screen menus (character select, stage select, results, the
		/// READY / GO and GAME / TIME signs): 4:3 only in the 4:3 modes, 16:9 otherwise (ViewportMath.MenuRect). Round 2 (answer 118):
		/// always 16:9 for a Boss Rush screen. <paramref name="bossRush"/>: the screen's OWN mode when it has one (the character select's
		/// rules, the stage select's plan: they open before the match and may show another mode than the one being played); null = the
		/// match being played (<see cref="BossRushWidescreen"/>: its READY / GO, the results).</summary>
		public static PixelRect MenuViewport(int backW, int backH, bool? bossRush = null)
			=> ViewportMath.MenuRect(backW, backH, Config?.Aspect ?? ViewportAspect.Widescreen16x9, bossRush ?? BossRushWidescreen);

		/// <summary>
		/// Publishes this draw's contract: at the end of PrepareFrame with the camera asked for (OnPreDraw consumers: the effects, the
		/// magnifier's pictures), and again from ModifyTransformMatrix with the final transform (the interface pass: bubbles, HUD,
		/// scissor, the host view). A resize, an aspect or UI-scale change or a new creation bumps the epoch first.
		/// </summary>
		private static void PublishContract(int backW, int backH, PixelRect content, ViewportAspect aspect, bool final)
		{
			float ui = Main.UIScale;
			int spawn = _frame.Active && _frame.Source == CameraSource.Melee ? _snap.Spawn : EngineDriver.Session?.Spawns ?? -1;
			bool same = _epochSeeded && _epochBackW == backW && _epochBackH == backH && _epochContent.X == content.X && _epochContent.Y == content.Y
			            && _epochContent.Width == content.Width && _epochContent.Height == content.Height && _epochUi == ui && _epochAspect == aspect
			            && _epochSpawn == spawn;
			if (!same)
			{
				if (_epochSeeded) BumpEpoch();
				_epochSeeded = true;
				_epochBackW = backW; _epochBackH = backH; _epochContent = content; _epochUi = ui; _epochAspect = aspect; _epochSpawn = spawn;
			}
			double zoom, sx, sy, subX = 0, subY = 0;
			if (final)
			{
				zoom = _zoomOverridden ? _zoomShown : Main.GameViewMatrix.Zoom.X;
				sx = Main.screenPosition.X;
				sy = Main.screenPosition.Y;
				subX = _subPixel.X;
				subY = _subPixel.Y;
			}
			else if (_frame.Active)
			{
				zoom = _frame.Zoom;
				bool smooth = SmoothOn;
				sx = CameraRig.Truncate(_frame.ScreenX);
				sy = CameraRig.Truncate(_frame.ScreenY);
				if (smooth) { subX = _frame.ScreenX - sx; subY = _frame.ScreenY - sy; }
			}
			else
			{
				zoom = _zoomOverridden ? _zoomShown : Main.GameViewMatrix.Zoom.X;
				sx = Main.screenPosition.X;
				sy = Main.screenPosition.Y;
			}
			if (!(zoom > 0.01) || !double.IsFinite(zoom)) zoom = 1.0;
			int ox = 0, oy = 0;
			uint frame = 0;
			if (_frame.Active && _frame.Source == CameraSource.Melee && _snap.Valid) { ox = _snap.OriginPxX; oy = _snap.OriginPxY; frame = _snap.Frame; }
			else if (EngineDriver.Session?.Mesh != null) { ox = EngineDriver.Session.Mesh.OriginPxX; oy = EngineDriver.Session.Mesh.OriginPxY; frame = EngineDriver.Session.State.Frame; }
			ViewportContract.Publish(new ViewportContract(_epoch, spawn, frame, ox, oy, backW, backH, Main.screenWidth, Main.screenHeight, content, aspect, ui,
				_frame.Active, final, zoom, sx, sy, subX, subY, FlipY(), MeleeModes.AnchorActive, TerrasmashSharedFrame));
		}

		/// <summary>Reverse gravity: Terraria's world matrix mirrors y (SpriteViewMatrix.Effects FlipVertically).</summary>
		private static bool FlipY()
		{
			try { return (Main.GameViewMatrix.Effects & SpriteEffects.FlipVertically) != 0; }
			catch (Exception) { return false; }
		}

		/// <summary>True for this draw when Melee's canonical zoom is in force (the arena, or Terrasmash with the camera-limit rule).</summary>
		private static bool _canonicalFrame;

		/// <summary>
		/// The camera this draw uses, for the render targets (FighterRenderer.DrawView): the screen position the world matrix
		/// will apply (the unrounded one with smooth scrolling) and the zoom. With Terraria's camera, the last screen position.
		/// </summary>
		public static void DrawCamera(out double screenX, out double screenY, out double zoom)
		{
			if (!_prepared)
				PrepareFrame();
			if (_frame.Active)
			{
				bool smooth = SmoothOn;
				screenX = smooth ? _frame.ScreenX : CameraRig.Truncate(_frame.ScreenX);
				screenY = smooth ? _frame.ScreenY : CameraRig.Truncate(_frame.ScreenY);
				zoom = _frame.Zoom;
				return;
			}
			screenX = Main.screenPosition.X;
			screenY = Main.screenPosition.Y;
			zoom = _zoomOverridden ? _zoomShown : Main.GameViewMatrix.Zoom.X;
			if (!(zoom > 0.1) || !double.IsFinite(zoom)) zoom = 1.0;
		}

		private static bool SmoothOn => !_subPixelBroken && Config?.SmoothScrolling != false;

		public override void ModifyScreenPosition()
		{
			if (!_prepared)
				PrepareFrame();
			// P3-1 of docs/VERIFY_camera.md: Terraria's ClampScreenPositionToWorld (right after this hook, IL of
			// DoDraw_UpdateCameraPosition) reads GameViewMatrix.Translation, i.e. the PREVIOUS draw's zoom; near the world's edge that
			// misplaced the first draw of every tick (hundreds of pixels while the zoom eases). Give it this draw's zoom.
			if (_zoomOverridden && !_broken && _zoomShown > 0.01 && double.IsFinite(_zoomShown))
			{
				try { Main.GameViewMatrix.Zoom = new Vector2((float)_zoomShown); }
				catch (Exception e) { _broken = true; _frame = default; _zoomOverridden = false; Log("Melee's camera zoom failed and the camera is off until the mod reloads: " + e); }
			}
			if (!_frame.Active)
				return;
			_askedX = _frame.ScreenX;
			_askedY = _frame.ScreenY;
			_asked = true;
			Main.screenPosition = new Vector2((float)_askedX, (float)_askedY);
		}

		public override void ModifyTransformMatrix(ref SpriteViewMatrix Transform)
		{
			if (!_prepared)
				PrepareFrame();
			_prepared = false;   // the next draw prepares again
			// Terraria's ClampScreenPositionToWorld has already run. Put the fighter body back inside the final game area without
			// changing zoom and without pulling a boss in. agent:g6-camera-viewport (R23, R24, correction R2 M3): with Melee's canonical
			// zoom in force (the arena, or Terrasmash with the camera-limit rule, where the magnifier shows whoever leaves the picture)
			// ONLY when the clamp moved the screen (the world's edge), so a fighter past Melee's camera bounds leaves the picture instead
			// of dragging the view after it; otherwise (exploring) always, as before. B6: the limits are the game area's edges, never
			// a bar. Sub-pixel reads this position.
			if (_frame.Active && _asked && _frame.Zoom > 0)
			{
				Player body = Main.LocalPlayer;
				bool clampedX = Math.Abs(Main.screenPosition.X - CameraRig.Truncate(_askedX)) >= 1.0;
				bool clampedY = Math.Abs(Main.screenPosition.Y - CameraRig.Truncate(_askedY)) >= 1.0;
				bool keepX = !_canonicalFrame || clampedX, keepY = !_canonicalFrame || clampedY;
				if (body != null && body.active && !Terrasmash.TerrarianStock.Waiting && !CameraSubjects.LocalFighterOut && (keepX || keepY))
				{
					// agent:ans-camera (row 23): what the player sees (the game area with the anchor's bars, else the whole screen)
					PixelRect area = VisibleRectFor(Main.screenWidth, Main.screenHeight);
					if (area.Width <= 0 || area.Height <= 0) area = new PixelRect(0, 0, Main.screenWidth, Main.screenHeight);
					bool relaxX = false, relaxY = false;
					double sx = Main.screenPosition.X, sy = Main.screenPosition.Y;
					if (keepX)
						sx = CameraRig.KeepBodyOnScreen(sx, _frame.Zoom, body.position.X, body.position.X + body.width, Main.screenWidth, area.X + 1, area.X + area.Width - 1, out relaxX, out _);
					if (keepY)
						sy = CameraRig.KeepBodyOnScreen(sy, _frame.Zoom, body.position.Y, body.position.Y + body.height, Main.screenHeight, area.Y + 1, area.Y + area.Height - 1, out relaxY, out _);
					if (relaxX || relaxY)
						Main.screenPosition = new Vector2((float)sx, (float)sy);
				}
			}
			Vector2 sub = Vector2.Zero;
			if (_frame.Active && _asked && SmoothOn)
				sub = new Vector2((float)CameraRig.SubPixel(_askedX, Main.screenPosition.X), (float)CameraRig.SubPixel(_askedY, Main.screenPosition.Y));
			_subPixel = sub;
			// The final transform of this draw for the interface pass (agent:g6-camera-viewport).
			if (ViewportContract.Published)
			{
				ViewportContract c = ViewportContract.Current;
				ViewportContract.Publish(c.WithFinalTransform(_zoomOverridden ? _zoomShown : Transform.Zoom.X, Main.screenPosition.X, Main.screenPosition.Y, sub.X, sub.Y, FlipY()));
			}
			if (!_zoomOverridden && _subPixelApplied == Vector2.Zero && sub == Vector2.Zero)
				return;
			float z = (float)(_zoomOverridden ? _zoomShown : Transform.Zoom.X);
			if (!(z > 0.01f) || !float.IsFinite(z)) z = 1f;
			try
			{
				// Zoom's setter only marks a rebuild when the value changes: change it twice so the Rebuild detour runs again with
				// this frame's fraction (and with no fraction once the Melee camera lets go).
				Transform.Zoom = new Vector2(z + 1e-3f);
				Transform.Zoom = new Vector2(z);
				_subPixelApplied = sub;
			}
			catch (Exception e)
			{
				_broken = true;
				_subPixel = Vector2.Zero;
				Log("Melee's camera zoom failed and the camera is off until the mod reloads: " + e);
			}
		}

		/// <summary>
		/// Main.GameViewMatrix only: after Terraria builds the world matrix, the world is moved by the fraction of a pixel the
		/// camera asked for and Terraria's truncation dropped (screen = ((world - screenPosition) - fraction) * zoom ...).
		/// </summary>
		private static void Rebuild(On_SpriteViewMatrix.orig_Rebuild orig, SpriteViewMatrix self)
		{
			orig(self);
			if (_subPixelBroken || _subPixel == Vector2.Zero || !ReferenceEquals(self, Main.GameViewMatrix))
				return;
			try
			{
				_fTransform.SetValue(self, SubPixelShift.World((Matrix)_fTransform.GetValue(self), _subPixel));
			}
			catch (Exception e)
			{
				_subPixelBroken = true;
				Log("sub-pixel scrolling turned off: " + e.Message);
				return;
			}
			// P2-2 of docs/VERIFY_camera.md: what Terraria draws with ZoomMatrix (damage numbers, health bars, Game-scale interface
			// layers, chat and emote bubbles...) and other mods' trails (NormalizedTransformationmatrix) move with the world.
			if (_zoomShiftBroken)
				return;
			try
			{
				_fZoomMatrix.SetValue(self, SubPixelShift.Zoom((Matrix)_fZoomMatrix.GetValue(self), _subPixel, self.Effects));
				_fNormalized.SetValue(self, SubPixelShift.Normalized((Matrix)_fNormalized.GetValue(self), _subPixel));
			}
			catch (Exception e)
			{
				_zoomShiftBroken = true;
				Log("the sub-pixel shift of damage numbers and health bars is off: " + e.Message);
			}
		}
	}

	public sealed class CameraLifePlayer : ModPlayer
	{
		public override void OnRespawn()
		{
			if (Player.whoAmI == Main.myPlayer) MeleeCameraSystem.CutForDiscontinuity();
		}

		public override void UpdateDead()
		{
			if (Player.whoAmI == Main.myPlayer) MeleeCameraSystem.CutForDiscontinuity();
		}
	}
}
