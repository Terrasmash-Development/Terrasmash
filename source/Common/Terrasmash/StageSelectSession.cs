// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Text.Json;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>One frame of input for the stage select, from any device (Terraria-free).</summary>
	public struct StageInput
	{
		public bool Focus;
		/// <summary>The stick or the arrow keys, -1..1 per axis, +Y up.</summary>
		public float StickX, StickY;
		/// <summary>Held buttons (the session makes the edges): A / Enter / click, B / Escape / right click, the FD toggle,
		/// the time-of-day toggle (physical Xbox X / V), zoom.</summary>
		public bool Confirm, Cancel, ToggleFd, ToggleTime, ZoomIn, ZoomOut;
		/// <summary>Right stick Y, -1..1, +Y up. Up zooms in and down zooms out. The left stick stays <see cref="StickY"/>.</summary>
		public float ZoomStick;
		/// <summary>D-pad, -1..1 on each axis, +Y up. One tile per press. The arrow keys are not this: they are the coarse stick.</summary>
		public int NudgeX, NudgeY;
		/// <summary>The mouse moved: the ring goes to (PointerX, PointerY), screen pixels.</summary>
		public bool PointerMoved;
		public float PointerX, PointerY;
		/// <summary>Mouse wheel notches this frame (+ = in).</summary>
		public int Wheel;
	}

	/// <summary>
	/// Melee's stage select screen, with the Terraria map where Melee shows its stage pictures (docs/TERRASMASH_MODES.md):
	/// the ring cursor picks the arena anchor, the preview shows Final Destination's deck and its blast-zone and camera
	/// boxes to scale, and the verdict says whether the spot is valid (FinalDestinationPlacement). The map shows the
	/// surface and the sky, plus the underground the player's map has revealed. Pure state machine: the Terraria side
	/// feeds StageInput and draws through StageSelectPainter.
	///
	/// Cursor: the stick / arrows move the ring at up to <see cref="MaxCursorTilesPerFrame"/> tiles a frame (faster when
	/// zoomed out), the mouse puts it under the pointer; the view pans to keep the ring inside its inner 70 %. Zoom:
	/// 1..8 pixels per tile, around the ring (L/R and the wheel step by 1.5; g64: the right stick moves it smoothly).
	/// The D-pad steps the ring one tile (16 px) and does not add to the stick. Confirm needs a valid spot (an invalid
	/// one buzzes); Cancel goes back.
	/// big-battlefield: the session can hold several stages (<see cref="Stages"/>: Big Battlefield and Final Destination); the toggle
	/// (X) cycles them and then the terrain, and every check, preview and fit map is the chosen stage's. One stage: on / off as before.
	/// </summary>
	public sealed class StageSelectSession
	{
		public const float MinZoom = 1f, MaxZoom = 8f, DefaultZoom = 2f;
		public const float MaxCursorTilesPerFrame = 6f;
		public const float PanInnerFraction = 0.7f;

		public readonly IArenaWorld World;
		/// <summary>big-battlefield: the stages the toggle cycles through, in order, before the terrain.</summary>
		public readonly FinalDestinationShape[] Stages;
		/// <summary>big-battlefield: the chosen stage (an index into <see cref="Stages"/>), built when <see cref="CreateFd"/> is on.</summary>
		public int StageIndex { get; private set; }
		/// <summary>The chosen stage's shape (big-battlefield: was the one Final Destination).</summary>
		public FinalDestinationShape Shape => Stages[StageIndex];
		public readonly TerrasmashMode Mode;

		/// <summary>The ring (the anchor candidate), in tiles (fractional: the anchor is its floor).</summary>
		public float CursorX, CursorY;

		/// <summary>The tile under the ring: the anchor if confirmed.</summary>
		public int AnchorX => (int)Math.Floor(CursorX);

		public int AnchorY => (int)Math.Floor(CursorY);

		/// <summary>Pixels per tile.</summary>
		public float Zoom = DefaultZoom;

		/// <summary>The world tile at the view's top-left corner (fractional).</summary>
		public float ViewTileX, ViewTileY;

		/// <summary>The map view in screen pixels (the Terraria side sets it from the layout every frame).</summary>
		public float ViewX, ViewY, ViewW, ViewH;

		/// <summary>"Create Final Destination here": on by default in the modes with an anchor (the user's option is to turn it off).</summary>
		public bool CreateFd = true;

		/// <summary>g63: the match plays at noon when this is true, at midnight when false. The screen opens on day. Boss Rush
		/// ignores it (<see cref="StageTimeOfDay.Offers"/>).</summary>
		public bool Day = true;

		/// <summary>g63: "TIME OF DAY: DAY" or "TIME OF DAY: NIGHT".</summary>
		public string TimeLabel => StageTimeOfDay.Label(Day);

		public int Frame { get; private set; }
		public bool Finished { get; private set; }
		public bool Confirmed { get; private set; }

		/// <summary>g59: the boss-fight refusal drawn over the map this frame, or null once that fight is over. The Terraria
		/// side sets it from <see cref="StageBossWarning.ScreenLine"/>.</summary>
		public string BossWarning;

		/// <summary>The last verdict (recomputed when the ring or the toggle changes).</summary>
		public AnchorCheck Verdict { get; private set; }

		/// <summary>Sounds the frame asked for: 0 back, 1 forward, 2 move, 3 error (lbAudioAx_80024030's four).</summary>
		public readonly List<int> MenuSounds = new();

		/// <summary>Where the chosen stage fits (the green highlight), built lazily (big-battlefield: one map per stage: their boxes differ).</summary>
		public FinalDestinationPlacement.FitMap Fit => _fits[StageIndex] ??= new FinalDestinationPlacement.FitMap(World, Shape);

		/// <summary>big-battlefield: the shape the preview draws: the chosen stage, or on the terrain Final Destination's outline (its box is the terrain's).</summary>
		public FinalDestinationShape PreviewShape => CreateFd ? Shape : Array.Find(Stages, s => s.Stage == ArenaStage.FinalDestination) ?? Shape;

		private readonly FinalDestinationPlacement.FitMap[] _fits;
		private bool _prevConfirm, _prevCancel, _prevToggle, _prevZoomIn, _prevZoomOut, _prevTime;
		/// <summary>g64: D-pad repeat, and the focus latch (a pad held when the window comes back is not a press).</summary>
		private int _prevNx, _prevNy, _heldNx, _heldNy;
		private bool _nudgeGate;
		private int _lastAnchorX = int.MinValue, _lastAnchorY = int.MinValue, _lastStage;
		private bool _lastCreateFd;

		public StageSelectSession(IArenaWorld world, FinalDestinationShape shape, TerrasmashMode mode, int startTileX, int startTileY, bool createFd = true)
			: this(world, new[] { shape }, 0, mode, startTileX, startTileY, createFd)
		{
		}

		/// <summary>big-battlefield: a session with several stages (X cycles them, then the terrain), starting on <paramref name="stageIndex"/>.</summary>
		public StageSelectSession(IArenaWorld world, FinalDestinationShape[] stages, int stageIndex, TerrasmashMode mode, int startTileX, int startTileY, bool createFd = true)
		{
			World = world;
			Stages = stages;
			StageIndex = Math.Clamp(stageIndex, 0, stages.Length - 1);
			_fits = new FinalDestinationPlacement.FitMap[stages.Length];
			Mode = mode;
			CreateFd = createFd;   // before the first verdict: the opening frame already shows the right one
			CursorX = Math.Clamp(startTileX + 0.5f, 0f, world.Width - 1f);
			CursorY = Math.Clamp(startTileY + 0.5f, 0f, world.Height - 1f);
			Verdict = FinalDestinationPlacement.Check(World, AnchorX, AnchorY, CreateFd, Shape);
			_lastAnchorX = AnchorX;
			_lastAnchorY = AnchorY;
			_lastCreateFd = CreateFd;
			_lastStage = StageIndex;
		}

		/// <summary>The screen pixel of a world tile corner.</summary>
		public (float X, float Y) ToScreen(float tileX, float tileY) => (ViewX + (tileX - ViewTileX) * Zoom, ViewY + (tileY - ViewTileY) * Zoom);

		/// <summary>The world tile under a screen pixel.</summary>
		public (float X, float Y) FromScreen(float px, float py) => (ViewTileX + (px - ViewX) / Zoom, ViewTileY + (py - ViewY) / Zoom);

		/// <summary>Centres the view on the ring (the opening, and a zoom change).</summary>
		public void CentreOnCursor()
		{
			ViewTileX = CursorX - ViewW * 0.5f / Zoom;
			ViewTileY = CursorY - ViewH * 0.5f / Zoom;
			ClampView();
		}

		private void ClampView()
		{
			float tilesW = ViewW / Zoom, tilesH = ViewH / Zoom;
			ViewTileX = Math.Clamp(ViewTileX, -tilesW * 0.25f, Math.Max(-tilesW * 0.25f, World.Width - tilesW * 0.75f));
			ViewTileY = Math.Clamp(ViewTileY, -tilesH * 0.25f, Math.Max(-tilesH * 0.25f, World.Height - tilesH * 0.75f));
		}

		public void Step(in StageInput input)
		{
			MenuSounds.Clear();
			if (Finished)
				return;
			Frame++;
			if (!input.Focus)
			{
				// Without the window's focus the buttons are unknown: whatever is held when the focus comes back is NOT a
				// press (the character select's rule, verification N-7): release and press again.
				_prevConfirm = _prevCancel = _prevToggle = _prevZoomIn = _prevZoomOut = _prevTime = true;
				_prevNx = _prevNy = _heldNx = _heldNy = 0;
				_nudgeGate = true;
				return;
			}
			bool confirm = input.Confirm && !_prevConfirm;
			bool cancel = input.Cancel && !_prevCancel;
			bool toggle = input.ToggleFd && !_prevToggle;
			bool time = input.ToggleTime && !_prevTime;
			bool zin = input.ZoomIn && !_prevZoomIn;
			bool zout = input.ZoomOut && !_prevZoomOut;
			_prevConfirm = input.Confirm;
			_prevCancel = input.Cancel;
			_prevToggle = input.ToggleFd;
			_prevTime = input.ToggleTime;
			_prevZoomIn = input.ZoomIn;
			_prevZoomOut = input.ZoomOut;

			if (ViewW <= 0 || ViewH <= 0)
				return;
			if (Frame == 1)
				CentreOnCursor();

			// Zoom around the ring: its screen position stays put. L/R and the wheel step; the right stick is smooth.
			void ZoomAround(float z)
			{
				if (z == Zoom)
					return;
				var (sx, sy) = ToScreen(CursorX, CursorY);
				Zoom = z;
				ViewTileX = CursorX - (sx - ViewX) / Zoom;
				ViewTileY = CursorY - (sy - ViewY) / Zoom;
				ClampView();
			}
			int zoomSteps = (zin ? 1 : 0) - (zout ? 1 : 0) + input.Wheel;
			if (zoomSteps != 0)
			{
				float z = Zoom;
				for (int k = 0; k < Math.Abs(zoomSteps); k++)
					z = zoomSteps > 0 ? Math.Min(MaxZoom, z * 1.5f) : Math.Max(MinZoom, z / 1.5f);
				ZoomAround(z);
			}
			ZoomAround(StageMapZoom.Apply(Zoom, input.ZoomStick));

			// The ring: the pointer, or the stick / arrows (faster when zoomed out). The D-pad is a separate one-tile step.
			if (input.PointerMoved)
			{
				var (tx, ty) = FromScreen(input.PointerX, input.PointerY);
				CursorX = tx;
				CursorY = ty;
			}
			int nx = Math.Clamp(input.NudgeX, -1, 1), ny = Math.Clamp(input.NudgeY, -1, 1);
			if (_nudgeGate)
			{
				if (nx == 0 && ny == 0)
					_nudgeGate = false;
				else
					nx = ny = 0;
			}
			float sxv = Math.Clamp(input.StickX, -1f, 1f), syv = Math.Clamp(input.StickY, -1f, 1f);
			// A held D-pad owns that axis, so the coarse stick does not add its step on top of the one tile.
			if (nx != 0) sxv = 0f;
			if (ny != 0) syv = 0f;
			if (Math.Abs(sxv) > 0.2f || Math.Abs(syv) > 0.2f)
			{
				float speed = MaxCursorTilesPerFrame * (DefaultZoom / Zoom);
				CursorX += sxv * speed;
				CursorY -= syv * speed;
			}
			if (StageNudge.Fire(nx, ref _prevNx, ref _heldNx))
				CursorX += nx * StageNudge.Tiles;
			if (StageNudge.Fire(ny, ref _prevNy, ref _heldNy))
				CursorY -= ny * StageNudge.Tiles;
			CursorX = Math.Clamp(CursorX, 0f, World.Width - 0.001f);
			CursorY = Math.Clamp(CursorY, 0f, World.Height - 0.001f);

			// The view follows the ring inside its inner 70 %.
			float tilesW = ViewW / Zoom, tilesH = ViewH / Zoom;
			float marginX = tilesW * (1f - PanInnerFraction) * 0.5f, marginY = tilesH * (1f - PanInnerFraction) * 0.5f;
			if (CursorX < ViewTileX + marginX) ViewTileX = CursorX - marginX;
			if (CursorX > ViewTileX + tilesW - marginX) ViewTileX = CursorX - tilesW + marginX;
			if (CursorY < ViewTileY + marginY) ViewTileY = CursorY - marginY;
			if (CursorY > ViewTileY + tilesH - marginY) ViewTileY = CursorY - tilesH + marginY;
			ClampView();

			if (toggle)
			{
				// big-battlefield: the next stage, then the terrain, then the first stage again (one stage: on / off as before)
				if (CreateFd && StageIndex + 1 < Stages.Length)
					StageIndex++;
				else if (CreateFd)
					CreateFd = false;
				else
				{
					CreateFd = true;
					StageIndex = 0;
				}
				MenuSounds.Add(2);
			}
			if (time && StageTimeOfDay.Offers(Mode))
			{
				Day = !Day;
				MenuSounds.Add(2);
			}
			if (AnchorX != _lastAnchorX || AnchorY != _lastAnchorY || CreateFd != _lastCreateFd || StageIndex != _lastStage)
			{
				Verdict = FinalDestinationPlacement.Check(World, AnchorX, AnchorY, CreateFd, Shape);
				_lastAnchorX = AnchorX;
				_lastAnchorY = AnchorY;
				_lastCreateFd = CreateFd;
				_lastStage = StageIndex;
			}

			if (confirm)
			{
				if (Verdict.Ok)
				{
					Finished = true;
					Confirmed = true;
					MenuSounds.Add(1);
				}
				else
					MenuSounds.Add(3);
				return;
			}
			if (cancel)
			{
				Finished = true;
				Confirmed = false;
				MenuSounds.Add(0);
			}
		}

		/// <summary>Leave without choosing (Escape from the keyboard).</summary>
		public void Leave()
		{
			if (Finished)
				return;
			Finished = true;
			Confirmed = false;
			MenuSounds.Add(0);
		}

		/// <summary>True when the map shows this row: above the surface always; below it only where the player's map has it.</summary>
		public bool Visible(int x, int y) => y < World.Surface || World.Revealed(x, y);

		/// <summary>g56: the layout the controls line names. The Terraria side sets it each frame; a session left alone uses Nintendo.</summary>
		public ButtonMap Buttons = ButtonMap.Default;

		/// <summary>g64: right-stick zoom and the one-tile D-pad step, on every controls line.</summary>
		public const string ZoomHint = "R-Stick: Zoom   D-Pad: 1 tile";

		/// <summary>The one short controls line for the default layout (Nintendo), with time of day. Shown for a few seconds.</summary>
		public static string Hint => ControlsLine(ButtonMap.Default, false, true);

		/// <summary>big-battlefield: several stages, default layout, with time of day (the hint names the physical stage button).</summary>
		public static string HintStages => ControlsLine(ButtonMap.Default, true, true);

		/// <summary>g63: Boss Rush keeps the line without the time of day. It pins midnight itself, so that control is not offered.</summary>
		public static string HintNoTime => ControlsLine(ButtonMap.Default, false, false);

		/// <summary>g63: the several-stages line with no time-of-day control (Boss Rush).</summary>
		public static string HintStagesNoTime => ControlsLine(ButtonMap.Default, true, false);

		/// <summary>rv-stage-select: spare Back when physical Xbox X is the only Back (GameCube/Dolphin: Xbox Y).
		/// "B: BACK" is the sentinel from <see cref="StagePadFold.BackHint"/>: the layout helper's own letter stays.</summary>
		public string BackHint = "B: BACK";

		/// <summary>The controls line this session draws: the layout's letters, time of day when this mode offers it, zoom and the D-pad.</summary>
		public string ControlsHint
		{
			get
			{
				string line = ControlsLine(Buttons, Stages.Length > 1, StageTimeOfDay.Offers(Mode));
				const string unchanged = "B: BACK";
				if (BackHint == unchanged || PromptStyle.Device == PromptDevice.Keyboard)   // the spare back is a controller button
					return line;
				string clause = MenuButtonHints.Back(Buttons) + ": BACK";
				int at = line.LastIndexOf(clause, StringComparison.Ordinal);
				if (at < 0)
					return line;
				return line.Substring(0, at) + BackHint + line.Substring(at + clause.Length);
			}
		}

		/// <summary><see cref="MenuButtonHints.Stage(in ButtonMap, bool, bool)"/> plus the time-of-day fragment (when offered) and <see cref="ZoomHint"/>.</summary>
		private static string ControlsLine(ButtonMap map, bool several, bool time)
		{
			PromptDevice device = PromptStyle.Device;
			string core = MenuButtonHints.Stage(map, several, time);
			string zoom = MenuButtonHints.ZoomClause(device);
			int at = core.IndexOf(zoom, StringComparison.Ordinal);
			if (at < 0)
				return core;
			string timePart = time ? StageTimeOfDay.TimeHintFor(device) + "   " : "";
			string withTime = core.Insert(at, timePart);
			// the right stick and the D-pad are the controller's; the keyboard's zoom is the wheel, already in the clause
			return device == PromptDevice.Keyboard ? withTime : withTime.Insert(at + timePart.Length + zoom.Length, "   " + ZoomHint);
		}

		/// <summary>The stage's name the screen writes: the chosen stage's, or "TERRAIN".</summary>
		public string StageName => CreateFd ? Shape.DisplayName : "TERRAIN";

		/// <summary>Frames the controls line stays, then it fades (agent:melee-ui).</summary>
		public const int HintFrames = 300;
	}

	/// <summary>
	/// g59: the boss-fight refusal on the stage select. The sentence is the one <c>ArenaCleanup.StartRefusal</c> already
	/// returns (what the chat used to print). The screen draws it; chat does not. The blink is one cycle a second at 60 fps
	/// (<see cref="BlinkPeriodFrames"/> frames): on for <see cref="BlinkOnFrames"/>, off for the other 15, so it stays
	/// readable and still reads as blinking.
	/// </summary>
	public static class StageBossWarning
	{
		/// <summary>Frames in one blink. 60 frames at 60 fps is 1 Hz.</summary>
		public const int BlinkPeriodFrames = 60;
		/// <summary>Frames of that cycle the letters are drawn (45 on, 15 off).</summary>
		public const int BlinkOnFrames = 45;
		/// <summary>Wanted letter size, in CSS units, the same scale as the stage name. The painter fits it to the map.</summary>
		public const float SizeUnits = 1.8f;

		/// <summary>The letters: red.</summary>
		public static readonly UI.Css.CssColor Ink = new(255, 40, 40);
		/// <summary>The dark plate behind them, so the line stays readable over any map picture.</summary>
		public static readonly UI.Css.CssColor Backing = new(0, 0, 0, 188);

		/// <summary>True on the visible part of the cycle. Frame 0 is visible, so the line is up the moment the fight starts.</summary>
		public static bool BlinkVisible(int frame) => frame % BlinkPeriodFrames < BlinkOnFrames;

		/// <summary>The line the map draws: the refusal itself, or null when there is nothing to refuse.</summary>
		public static string ScreenLine(string refusal) => string.IsNullOrEmpty(refusal) ? null : refusal;

		/// <summary>What would be printed to chat. Always null: this refusal is not a chat message.</summary>
		public static string ChatLine(string refusal) => null;

		/// <summary>Confirm builds nothing while a refusal is in force (the screen stays). False the moment it is gone.</summary>
		public static bool BlocksStart(string refusal) => refusal != null;
	}

	/// <summary>
	/// g63: day or night for the match, chosen on the stage select. The label shows the choice. The button is the physical
	/// Xbox X (before the controller layout maps it) or the V key. When the match starts, the live clock becomes noon or
	/// midnight AFTER <see cref="PausedWorld.Begin"/> has saved the real one, so <see cref="PausedWorld.End"/> writes the
	/// real one back. Boss Rush is not offered: it already pins midnight every tick (NightRules).
	/// </summary>
	public static class StageTimeOfDay
	{
		/// <summary>Terraria noon: the middle of a 54000-tick day (LabScript forces this same value).</summary>
		public const double Noon = 27000.0;
		/// <summary>Terraria midnight: the middle of a 32400-tick night. The same value as NightRules.Midnight.</summary>
		public const double Midnight = 16200.0;
		/// <summary>Gap between the stage name and this label, in CSS units.</summary>
		public const float GapUnits = 1.2f;
		public const string DayLabel = "TIME OF DAY: DAY";
		public const string NightLabel = "TIME OF DAY: NIGHT";
		/// <summary>The hint fragment. "XBOX X" is the physical button in every layout. On the Xbox layout the stage cycle is another face.</summary>
		public const string TimeHint = "XBOX X / V: DAY / NIGHT";

		/// <summary>menu-ab: the same fragment for one device: the controller's button, or the key.</summary>
		public static string TimeHintFor(PromptDevice device)
			=> device == PromptDevice.Keyboard ? "V: DAY / NIGHT" : device == PromptDevice.Pad ? "XBOX X: DAY / NIGHT" : TimeHint;
		/// <summary>The keyboard key (XNA name). Free of Terraria's desktop defaults, of the mod's keybinds and of the stage select's other keys.</summary>
		public const string KeyName = "V";

		/// <summary>Stock, Time and Stamina. Not Terrasmash (no stage select) and not Boss Rush (midnight is forced).</summary>
		public static bool Offers(TerrasmashMode mode)
			=> TerrasmashModes.Arena(mode) == ArenaKind.MapAnchor && mode != TerrasmashMode.BossRush;

		public static string Label(bool day) => day ? DayLabel : NightLabel;

		/// <summary>True while the time-of-day button is held: the V key, or the physical Xbox X button.</summary>
		public static bool Button(bool keyV, bool physicalXboxX) => keyV || physicalXboxX;

		/// <summary>The live clock to write after the real one was saved. Null when this match does not set the time.</summary>
		public static WorldClock? LiveClock(bool stageTimeSet, TerrasmashMode mode, bool day, WorldClock saved)
		{
			if (!stageTimeSet || !Offers(mode))
				return null;
			WorldClock live = saved;
			live.DayTime = day;
			live.Time = day ? Noon : Midnight;
			return live;
		}

		/// <summary>Save the real clock, the live clock the match plays, and the clock the end writes back (the saved one).</summary>
		public static void MatchClocks(WorldClock real, bool stageTimeSet, TerrasmashMode mode, bool day,
			out WorldClock saved, out WorldClock live, out WorldClock restored)
		{
			var world = new PausedWorld();
			world.Begin(real);
			saved = world.Saved;
			WorldClock? written = LiveClock(stageTimeSet, mode, day, saved);
			live = written ?? saved;
			world.End(out restored, out _);
		}
	}

	/// <summary>
	/// g64: smooth zoom of the map from the right stick. Up zooms in, down zooms out, on a log scale so the same
	/// deflection feels the same at 1 px a tile and at 8. A full stick crosses the whole range in <see cref="FullRangeFrames"/>
	/// frames. Inside <see cref="Deadzone"/> the zoom stays put. The result is always inside <see cref="StageSelectSession.MinZoom"/>
	/// .. <see cref="StageSelectSession.MaxZoom"/>.
	/// </summary>
	public static class StageMapZoom
	{
		public const float Deadzone = 0.2f;
		/// <summary>Frames a full stick takes to go from the minimum zoom to the maximum.</summary>
		public const float FullRangeFrames = 45f;

		public static float Apply(float zoom, float stickUp)
		{
			if (float.IsNaN(zoom) || float.IsNaN(stickUp))
				return StageSelectSession.MinZoom;
			float a = Math.Clamp(stickUp, -1f, 1f);
			float z0 = Math.Clamp(zoom, StageSelectSession.MinZoom, StageSelectSession.MaxZoom);
			if (Math.Abs(a) <= Deadzone)
				return z0;
			float sign = a > 0f ? 1f : -1f;
			float mag = (Math.Abs(a) - Deadzone) / (1f - Deadzone);
			float logMin = MathF.Log(StageSelectSession.MinZoom);
			float logMax = MathF.Log(StageSelectSession.MaxZoom);
			float logZ = MathF.Log(z0);
			logZ += sign * mag * (logMax - logMin) / FullRangeFrames;
			return Math.Clamp(MathF.Exp(logZ), StageSelectSession.MinZoom, StageSelectSession.MaxZoom);
		}
	}

	/// <summary>
	/// g64: one D-pad press moves the ring one tile (16 world px; the cursor is in tiles). Holding it repeats with
	/// Melee's menu timing (20 frames, then every 4). +Y of the caller is up.
	/// </summary>
	public static class StageNudge
	{
		public const float Tiles = 1f;
		public const int RepeatDelay = 20, RepeatEvery = 4;

		/// <summary>True on the first frame of a direction and on each repeat. <paramref name="dir"/> is -1, 0 or +1.</summary>
		public static bool Fire(int dir, ref int prevDir, ref int held)
		{
			if (dir != prevDir)
			{
				prevDir = dir;
				held = 0;
				return dir != 0;
			}
			if (dir == 0)
				return false;
			held++;
			return held >= RepeatDelay && (held - RepeatDelay) % RepeatEvery == 0;
		}
	}

	/// <summary>
	/// g64b: where the map picture puts each texel. The ring, the arena outline and the blast box use
	/// <see cref="StageSelectSession.ToScreen"/>. The picture uses that same transform: the texel of whole tile
	/// <c>ix</c> (the floor of the origin, clipped to the texture) is drawn at that tile's screen position, and the
	/// source rectangle is whole tiles through the end of the window. A view that starts on a fraction of a tile
	/// used to pin texel <c>ix</c> to the window edge, so the overlays sat <c>frac * zoom</c> pixels away.
	/// </summary>
	public static class StageMapPicture
	{
		/// <summary>The source rectangle (one texel a tile) and the screen position of its top-left texel. <see cref="Visible"/> is false when the window misses the texture.</summary>
		public readonly struct Placement
		{
			public readonly int SrcX, SrcY, SrcW, SrcH;
			public readonly float X, Y, ScaleX, ScaleY;
			public readonly bool Visible;

			public Placement(int srcX, int srcY, int srcW, int srcH, float x, float y, float scaleX, float scaleY)
			{
				SrcX = srcX;
				SrcY = srcY;
				SrcW = srcW;
				SrcH = srcH;
				X = x;
				Y = y;
				ScaleX = scaleX;
				ScaleY = scaleY;
				Visible = true;
			}
		}

		/// <summary>
		/// Tiles [<paramref name="tx0"/>, <paramref name="tx1"/>) x [<paramref name="ty0"/>, <paramref name="ty1"/>)
		/// drawn in the screen rectangle (<paramref name="x"/>, <paramref name="y"/>, <paramref name="w"/>, <paramref name="h"/>).
		/// <paramref name="texW"/> x <paramref name="texH"/> is the map texture.
		/// </summary>
		public static Placement Place(float x, float y, float w, float h, float tx0, float ty0, float tx1, float ty1, int texW, int texH)
		{
			if (texW <= 0 || texH <= 0 || tx1 <= tx0 || ty1 <= ty0)
				return default;
			float sx = w / (tx1 - tx0), sy = h / (ty1 - ty0);
			float cx0 = Math.Max(0f, tx0), cy0 = Math.Max(0f, ty0), cx1 = Math.Min(texW, tx1), cy1 = Math.Min(texH, ty1);
			if (cx1 <= cx0 || cy1 <= cy0)
				return default;
			int ix = (int)cx0, iy = (int)cy0;
			// Whole texels from ix through the end of the window, and never past the bitmap.
			int iw = Math.Clamp((int)Math.Ceiling(cx1), ix, texW) - ix;
			int ih = Math.Clamp((int)Math.Ceiling(cy1), iy, texH) - iy;
			if (iw < 1 || ih < 1)
				return default;
			// ix is the whole tile. Its screen position is ToScreen(ix): left of the window by frac * scale, not on the edge.
			float px = x + (ix - tx0) * sx, py = y + (iy - ty0) * sy;
			return new Placement(ix, iy, iw, ih, px, py, sx, sy);
		}
	}

	/// <summary>
	/// The fighter's pad while the stage select is open. Character select leaves <c>MeleePlayer.PreUpdate</c> before
	/// the engine reads the controller; CSS "Ready" hands over a neutral pad (<c>MeleeControls.Read</c>). This screen
	/// does both. A closed screen passes the live pad through.
	/// </summary>
	public static class StageFighterPad
	{
		public static bool Blocked(bool stageSelectOpen) => stageSelectOpen;

		public static MeleePad ForEngine(bool stageSelectOpen, MeleePad live)
			=> Blocked(stageSelectOpen) ? default : live;
	}

	/// <summary>
	/// One controller, folded into the stage select (Terraria-free, so the stage suite can see it). Physical Xbox X
	/// is the time of day when that choice is offered, and it is taken off the sample before the layout maps it.
	/// Melee's X (the stage cycle) stays on its own button, except on the Xbox layout, where that button is the same
	/// physical X: the cycle moves to a free face (<see cref="MenuButtonHints.StageCycleButton"/>) and the hint names
	/// it. On a layout where that X is the only button that writes Melee's B (GameCube/Dolphin), Back is the spare
	/// button this screen does not already read: physical Y, which writes GameCube Y. The right stick is zoom.
	/// The D-pad is the one-tile step and is not added to the left stick.
	/// </summary>
	public static class StagePadFold
	{
		public struct Result
		{
			public float StickX, StickY, ZoomStick;
			public int NudgeX, NudgeY;
			public bool Confirm, Cancel, ToggleFd, ZoomIn, ZoomOut, PhysicalX;
		}

		public static Result Read(GamepadSample raw, ButtonMap map, bool offerTime)
		{
			var r = new Result();
			if (!raw.Connected)
				return r;
			// A joystick only its saved mapping can read (GamepadSample.Unmapped gives the mapped one): it has the fight's actions and no B, so
			// special goes back, grab changes the stage and jump is the time of day.
			bool actions = raw.ActionMapped && !raw.GameCubeTriggerUnits; // stage-actions
			bool physicalX = offerTime && raw.Held(actions ? GamepadButtons.Y : GamepadButtons.X);
			GamepadSample sample = raw;
			if (physicalX && !actions)
				sample.Buttons &= ~GamepadButtons.X;
			MeleePad pad = GamepadMapping.ToMeleePad(sample, map);
			r.PhysicalX = physicalX;
			r.StickX = pad.StickX / (float)MeleePad.StickMax;
			r.StickY = pad.StickY / (float)MeleePad.StickMax;
			r.ZoomStick = pad.CStickY / (float)MeleePad.StickMax;
			r.Confirm = (pad.Buttons & PadButton.A) != 0;
			r.Cancel = (pad.Buttons & PadButton.B) != 0;
			// Xbox: physical X writes Melee's X and is also TIME OF DAY, so the cycle is the free face the hint names.
			GamepadButtons cycle = MenuButtonHints.StageCycleButton(map, offerTime);
			GamepadButtons mapped = MenuButtonHints.ButtonOf(map, GameCubeButton.X);
			r.ToggleFd = actions ? raw.Held(GamepadButtons.RightShoulder)
				: cycle != GamepadButtons.None && cycle != mapped ? raw.Held(cycle)
				: (pad.Buttons & PadButton.X) != 0;
			r.ZoomIn = pad.TriggerR > MeleePad.TriggerMax / 2;
			r.ZoomOut = pad.TriggerL > MeleePad.TriggerMax / 2;
			r.NudgeX = ((pad.Buttons & PadButton.DPadRight) != 0 ? 1 : 0) - ((pad.Buttons & PadButton.DPadLeft) != 0 ? 1 : 0);
			r.NudgeY = ((pad.Buttons & PadButton.DPadUp) != 0 ? 1 : 0) - ((pad.Buttons & PadButton.DPadDown) != 0 ? 1 : 0);
			if (offerTime && !actions && XIsOnlyBack(map))
			{
				GamepadButtons spare = SpareBack(map);
				if (spare != GamepadButtons.None && raw.Held(spare)) r.Cancel = true;
			}
			return r;
		}

		/// <summary>True when physical Xbox X is the only input that writes Melee's B.</summary>
		public static bool XIsOnlyBack(ButtonMap map)
		{
			int n = 0;
			bool x = false;
			void See(GameCubeButton b, bool isX)
			{
				if (b != GameCubeButton.B)
					return;
				n++;
				x |= isX;
			}
			See(map.XboxA, false);
			See(map.XboxB, false);
			See(map.XboxX, true);
			See(map.XboxY, false);
			See(map.LeftBumper, false);
			See(map.RightBumper, false);
			See(map.LeftTriggerFull, false);
			See(map.RightTriggerFull, false);
			See(map.LeftStickClick, false);
			See(map.RightStickClick, false);
			See(map.Back, false);
			See(map.Start, false);
			return x && n == 1;
		}

		/// <summary>A physical button whose GameCube bit this screen does not read. Physical Y first (GameCube Y on the Dolphin preset).</summary>
		public static GamepadButtons SpareBack(ButtonMap map)
		{
			if (Unread(map.XboxY)) return GamepadButtons.Y;
			if (Unread(map.RightBumper)) return GamepadButtons.RightShoulder;
			if (Unread(map.LeftBumper)) return GamepadButtons.LeftShoulder;
			if (Unread(map.Back)) return GamepadButtons.Back;
			return GamepadButtons.None;
		}

		/// <summary>The Back label for this map. "B: BACK" unless the time-of-day button stole the only Back.</summary>
		public static string BackHint(bool offerTime, ButtonMap map)
		{
			if (!offerTime || !XIsOnlyBack(map))
				return "B: BACK";
			return SpareBack(map) switch
			{
				GamepadButtons.Y => "XBOX Y: BACK",
				GamepadButtons.RightShoulder => "RB: BACK",
				GamepadButtons.LeftShoulder => "LB: BACK",
				GamepadButtons.Back => "VIEW: BACK",
				_ => "B: BACK",
			};
		}

		/// <summary>Y, Z and Start are not confirm, cancel, the stage cycle or a trigger. None is free too.</summary>
		private static bool Unread(GameCubeButton b)
			=> b == GameCubeButton.None || b == GameCubeButton.Y || b == GameCubeButton.Z || b == GameCubeButton.Start;
	}

	/// <summary>A canvas that can also draw the map texture the Terraria side built (the painter asks for it by rectangle).</summary>
	public interface IStageCanvas : UI.Css.ICssCanvas
	{
		/// <summary>Draws the part of the map texture covering world tiles [tx0, tx1) x [ty0, ty1) at the screen rectangle.</summary>
		void Map(float x, float y, float w, float h, float tx0, float ty0, float tx1, float ty1);
	}

	/// <summary>stage_select.json. A missing key keeps the unit-box stand-in. The notice is DiscData's, once.</summary>
	static class StageDisc
	{
		static readonly UI.Css.CssBox Unit = new(-1f, 1f, 1f, -1f);
		public static readonly UI.Css.CssBox Frame, Map, Title, Name;
		public static readonly float DividerX, DividerY, Ring;
        static readonly float UnitScale;

		static StageDisc()
		{
			Frame = Map = Title = Name = Unit;
            UnitScale = UI.Css.CssGeometry.HalfHeight;
			Ring = 0.08f;
			if (!DiscData.TryJson("sss", "stage_select.json", out JsonElement root))
				return;
			Frame = Box(root, "frame", Unit);
			Map = Box(root, "map", Unit);
			Title = Box(root, "title", Unit);
			Name = Box(root, "name", Unit);
			if (DiscData.Has(root, "divider_x"))
				DividerX = DiscData.Num(root, 0f, "divider_x") * UnitScale;
			if (DiscData.Has(root, "divider_y"))
				DividerY = DiscData.Num(root, 0f, "divider_y") * UnitScale;
			if (DiscData.Has(root, "ring_height_fraction"))
				Ring = DiscData.Num(root, 0.08f, "ring_height_fraction");
		}

		static UI.Css.CssBox Box(JsonElement root, string key, UI.Css.CssBox fallback)
		{
			float[] a = DiscData.Nums(root, key);
			if (a == null || a.Length < 4)
				return fallback;
			return new UI.Css.CssBox(a[0]*UnitScale, a[1]*UnitScale, a[2]*UnitScale, a[3]*UnitScale);
		}
	}

	/// <summary>
	/// Draws the stage select from a <see cref="StageSelectSession"/> (Terraria-free apart from the path lookup): the
	/// converted pictures of the user's MnSlMap when the converter has made them (background, the ring cursor), stand-ins
	/// otherwise; the map in the central window; the green cells where Final Destination fits; the preview (blast
	/// zones, camera bounds, the deck and hull) around the ring; the blockers in red; the verdict and the controls.
	/// The frame, the dividers, the map window and the ring height are read from stage_select.json, which tools/sss_convert
	/// writes from the rendered meshes. A missing file uses a unit box and a small ring so the stand-in still draws.
	/// </summary>
	public static class StageSelectPainter
	{
		/// <summary>The outer frame. The stand-in frame draws this when there is no converted bg.png.</summary>
		public static UI.Css.CssBox FrameBox => StageDisc.Frame;
		/// <summary>The centre lines of the two dividers (the stand-in frame draws one thin line on each). Zero when not measured.</summary>
		public static float DividerX => StageDisc.DividerX;
		public static float DividerY => StageDisc.DividerY;
		public static UI.Css.CssBox MapBox => StageDisc.Map;
		/// <summary>The title picture's box. A unit box when the converter could not separate it.</summary>
		public static UI.Css.CssBox TitleBox => StageDisc.Title;
		/// <summary>Where the stage's name goes.</summary>
		public static UI.Css.CssBox NameBox => StageDisc.Name;

		/// <summary>The ring picture's height as a fraction of the view. 0.08 when the cursor was not measured.</summary>
		public static float RingHeightFraction => StageDisc.Ring;

		public static readonly UI.Css.CssColor Blast = new(240, 60, 60), Camera = new(250, 220, 90), Deck = new(255, 255, 255),
			Hull = new(170, 180, 220), Fit = new(60, 220, 90, 70), Block = new(255, 40, 40, 200), Ring = new(240, 240, 255),
			Reach = new(70, 235, 110, 220);

		/// <summary>The map window in screen pixels for a view (the session's ViewX..ViewH).</summary>
		public static (float X, float Y, float W, float H) MapWindow(UI.Css.CssView v) => v.ToScreen(MapBox);

		public static void Draw(IStageCanvas c, StageSelectSession s, UI.Css.CssView v, int backbufferW, int backbufferH, int highlightStep = 4)
		{
			c.Rect(0, 0, backbufferW, backbufferH, UI.Css.CssColor.Black);
			c.Clip(v.X, v.Y, v.Width, v.Height);
			// agent:ans-camera (row 24): the 16:9 picture keeps its proportions; in a 4:3 view the clip shows its middle (the frame fits)
			var bg = v.WidePicture;
			bool real = c.Image("bg", bg.X, bg.Y, bg.W, bg.H, UI.Css.CssColor.White);
			if (!real)
			{
				c.Gradient(v.X, v.Y, v.Width, v.Height, new UI.Css.CssColor(12, 10, 48), new UI.Css.CssColor(30, 26, 90));
				var (fx, fy, fw, fh) = v.ToScreen(FrameBox);
				float t = Math.Max(2f, v.Scale * 0.25f);
				c.Rect(fx, fy, fw, t, new UI.Css.CssColor(200, 205, 240, 200));
				c.Rect(fx, fy + fh - t, fw, t, new UI.Css.CssColor(200, 205, 240, 200));
				c.Rect(fx, fy, t, fh, new UI.Css.CssColor(200, 205, 240, 200));
				c.Rect(fx + fw - t, fy, t, fh, new UI.Css.CssColor(200, 205, 240, 200));
				var (dvx, dvy) = v.ToScreen(DividerX, DividerY);
				c.Rect(dvx - t * 0.5f, fy, t, fh, new UI.Css.CssColor(200, 205, 240, 200));
				c.Rect(fx, dvy - t * 0.5f, fw, t, new UI.Css.CssColor(200, 205, 240, 200));
				var (tx, ty) = v.ToScreen(TitleBox.Right, -17.5f);
				c.Text("STAGE SELECT", tx, ty, v.Scale * 3.4f, new UI.Css.CssColor(225, 228, 250), 1f, true);
			}

			// The map window.
			var (mx, my, mw, mh) = MapWindow(v);
			c.Rect(mx, my, mw, mh, new UI.Css.CssColor(0, 0, 0, 230));
			c.Clip(mx, my, mw, mh);
			float tilesW = mw / s.Zoom, tilesH = mh / s.Zoom;
			c.Map(mx, my, mw, mh, s.ViewTileX, s.ViewTileY, s.ViewTileX + tilesW, s.ViewTileY + tilesH);
			// The surface line.
			var (_, sy) = s.ToScreen(0f, (float)s.World.Surface);
			c.Rect(mx, sy, mw, 1f, new UI.Css.CssColor(120, 200, 255, 140));

			// Where Final Destination fits: sampled every highlightStep tiles, in the window.
			if (s.CreateFd)
			{
				int x0 = Math.Max(0, (int)s.ViewTileX), y0 = Math.Max(0, (int)s.ViewTileY);
				int x1 = Math.Min(s.World.Width - 1, (int)(s.ViewTileX + tilesW) + 1), y1 = Math.Min(s.World.Height - 1, (int)(s.ViewTileY + tilesH) + 1);
				int step = Math.Max(1, highlightStep);
				for (int y = y0 - y0 % step; y <= y1; y += step)
				for (int x = x0 - x0 % step; x <= x1; x += step)
					if (s.Fit.Fits(x, y))
					{
						var (px, py) = s.ToScreen(x, y);
						c.Rect(px, py, step * s.Zoom, step * s.Zoom, Fit);
					}
			}

			// The preview around the ring: the blast box, the camera box, the deck and the hull (big-battlefield: the chosen stage's; and its
			// platforms). On the terrain: Final Destination's boxes, which the engine plays there.
			int ax = s.AnchorX, ay = s.AnchorY;
			FinalDestinationShape stage = s.CreateFd ? s.Shape : null;
			var bb = FinalDestinationPlacement.BlastBox(ax, ay, stage);
			Outline(c, s, bb.Left, bb.Top, bb.Right + 1, bb.Bottom + 1, Blast, Math.Max(1f, s.Zoom * 0.5f));
			var cb = FinalDestinationShape.CameraBoxOffsets(stage);
			Outline(c, s, ax + cb.Left, ay + cb.Top, ax + cb.Right + 1, ay + cb.Bottom + 1, Camera, Math.Max(1f, s.Zoom * 0.35f));
			if (!s.CreateFd)
			{
				// U18 on the terrain: the blast-zone sides a fighter can be sent through (green) and the four start spots (white).
				ArenaSpace.Side reach = s.Verdict.Space?.Reachable ?? ArenaSpace.Side.None;
				var (lx0, ly0) = s.ToScreen(bb.Left, bb.Top);
				var (lx1, ly1) = s.ToScreen(bb.Right + 1, bb.Bottom + 1);
				float rt = Math.Max(2f, s.Zoom);
				if ((reach & ArenaSpace.Side.Top) != 0) c.Rect(lx0, ly0, lx1 - lx0, rt, Reach);
				if ((reach & ArenaSpace.Side.Bottom) != 0) c.Rect(lx0, ly1 - rt, lx1 - lx0, rt, Reach);
				if ((reach & ArenaSpace.Side.Left) != 0) c.Rect(lx0, ly0, rt, ly1 - ly0, Reach);
				if ((reach & ArenaSpace.Side.Right) != 0) c.Rect(lx1 - rt, ly0, rt, ly1 - ly0, Reach);
				foreach (var (ux, uy) in FinalDestinationShape.SpawnUnits)
				{
					var (tx, ty) = ArenaSpace.SpawnFeetTile(ax, ay, ux, uy);
					var (px, py) = s.ToScreen(tx, ty - ArenaSpace.BodyTiles + 1);
					c.Rect(px, py, Math.Max(2f, s.Zoom), Math.Max(4f, ArenaSpace.BodyTiles * s.Zoom), Deck.WithAlpha(190));
				}
			}
			FinalDestinationShape shown = s.PreviewShape;
			for (int r = 0; r < shown.Rows; r++)
			{
				int h = shown.RowHalfTiles[r];
				var (px, py) = s.ToScreen(ax - h, ay + r);
				c.Rect(px, py, (2 * h + 1) * s.Zoom, s.Zoom, r == 0 ? Deck : Hull.WithAlpha(s.CreateFd ? 230 : 110));
			}
			if (s.CreateFd)
				foreach (ArenaPlatform p in shown.Platforms)
				{
					var (px, py) = s.ToScreen(ax + p.Left, ay + p.Dy);
					c.Rect(px, py, p.Width * s.Zoom, s.Zoom, Deck);
				}
			// Blockers in red.
			foreach (var (bx, by, _) in s.Verdict.Blockers)
			{
				var (px, py) = s.ToScreen(bx, by);
				c.Rect(px, py, Math.Max(2f, s.Zoom), Math.Max(2f, s.Zoom), Block);
			}
			// The ring cursor (Melee's SelectCursor picture when converted).
			var (cx, cy) = s.ToScreen(s.CursorX, s.CursorY);
			float rr = Math.Max(8f, v.Height * RingHeightFraction * 0.5f);
			if (!c.Image("cursor", cx - rr, cy - rr, 2 * rr, 2 * rr, UI.Css.CssColor.White))
			{
				c.Ring(cx, cy, rr, Math.Max(2f, rr * 0.16f), Ring);
				c.Ring(cx, cy, rr * 0.55f, Math.Max(1f, rr * 0.1f), Ring.WithAlpha(150));
			}
			// g59: on top of the map picture and its preview, still inside the map clip, for as long as the fight blocks the start.
			DrawBossWarning(c, s, v, mx, my, mw, mh);
			c.Unclip();
			c.Clip(v.X, v.Y, v.Width, v.Height);

			// Texts, as few as Melee's (agent:melee-ui): the mode's word above the map (where Melee's screen has its
			// mode box), the stage's name at the bottom right where Melee names the hovered stage ("Final Destination",
			// or the terrain when the toggle is off), the verdict only while the spot is NOT valid, and one short controls
			// line that fades out.
			var (lx, ly) = v.ToScreen(MapBox.Left, 26.9f);   // its line box ends above the frame's outer top line (edge y 25.03)
			c.Text(TerrasmashModes.Name(s.Mode), lx, ly, v.Scale * 1.6f, new UI.Css.CssColor(235, 238, 255), 0f, true);
			if (!s.Verdict.Ok)
			{
				var (vx, vy) = v.ToScreen(MapBox.CenterX, MapBox.Top - 0.4f);
				string verdict = s.Verdict.Message(s.CreateFd, s.Shape.DisplayName);
				c.Text(verdict, vx, vy, FitSize(c, verdict, v.Scale * 1.4f, mw - v.Scale * 0.6f), new UI.Css.CssColor(255, 170, 120), 0.5f, true);
			}
			var (nx, ny) = v.ToScreen(NameBox.Left, NameBox.Top);
			string name = s.StageName;
			var nameColor = s.CreateFd ? new UI.Css.CssColor(255, 240, 170) : new UI.Css.CssColor(200, 205, 230);
			float wanted = v.Scale * 1.8f;
			float maxW = v.Scale * NameBox.Width;
			// g63: "TIME OF DAY: DAY / NIGHT" on the same line as the stage name, same size and colour. Boss Rush draws the name alone.
			string tod = StageTimeOfDay.Offers(s.Mode) ? s.TimeLabel : null;
			if (tod == null)
				c.Text(name, nx, ny, FitSize(c, name, wanted, maxW), nameColor, 0f, true);
			else
			{
				float gap = v.Scale * StageTimeOfDay.GapUnits;
				float need = c.TextWidth(name, wanted) + gap + c.TextWidth(tod, wanted);
				float size = need > maxW && need > 0f ? Math.Max(8f, wanted * maxW / need) : wanted;
				c.Text(name, nx, ny, size, nameColor, 0f, true);
				float tx = nx + c.TextWidth(name, size) + gap * (size / wanted);
				c.Text(tod, tx, ny, size, nameColor, 0f, true);
			}
			int hintAlpha = s.Frame < StageSelectSession.HintFrames ? 210 : Math.Max(0, 210 - (s.Frame - StageSelectSession.HintFrames) * 2);
			if (hintAlpha > 0)
			{
				var (hx, hy) = v.ToScreen(0f, -26.9f);
				float hintSize = Math.Max(10f, v.Scale * 0.9f);
				UI.Css.CssPrompt.Text(c, s.ControlsHint, hx, hy, FitHint(c, s.ControlsHint, hintSize, v.Width - v.Scale * 1.2f), new UI.Css.CssColor(190, 196, 220, hintAlpha), 0.5f, true);
			}
			c.Unclip();
		}

		/// <summary>The font size at which the text fits the width: the wanted size when it already does (the map window is narrower than Melee's frame is wide, and a long verdict must not run over the frame's lines).</summary>
		private static float FitSize(IStageCanvas c, string text, float size, float maxWidth)
		{
			float w = c.TextWidth(text, size);
			return w > maxWidth && maxWidth > 0f ? Math.Max(8f, size * maxWidth / w) : size;
		}

		/// <summary>button-icons: the controls line fits with its pictures counted (they are a little wider than the letters they replace).</summary>
		private static float FitHint(IStageCanvas c, string text, float size, float maxWidth)
		{
			float w = UI.Css.CssPrompt.Width(c, text, size);
			return w > maxWidth && maxWidth > 0f ? Math.Max(8f, size * maxWidth / w) : size;
		}

		private static void Outline(IStageCanvas c, StageSelectSession s, int tx0, int ty0, int tx1, int ty1, UI.Css.CssColor col, float t)
		{
			var (x0, y0) = s.ToScreen(tx0, ty0);
			var (x1, y1) = s.ToScreen(tx1, ty1);
			c.Rect(x0, y0, x1 - x0, t, col);
			c.Rect(x0, y1 - t, x1 - x0, t, col);
			c.Rect(x0, y0, t, y1 - y0, col);
			c.Rect(x1 - t, y0, t, y1 - y0, col);
		}

		/// <summary>g59: the refusal, red, blinking, centred on the map. Two lines (split after the colon) so each keeps the
		/// stage name's size; a dark plate plus the painter's outline keeps it readable over the picture. Nothing when the
		/// fight is over or the blink is in its off phase.</summary>
		private static void DrawBossWarning(IStageCanvas c, StageSelectSession s, UI.Css.CssView v, float mx, float my, float mw, float mh)
		{
			string text = s.BossWarning;
			if (string.IsNullOrEmpty(text) || !StageBossWarning.BlinkVisible(s.Frame))
				return;
			WarningLines(text, out string first, out string second);
			float maxW = Math.Max(8f, mw - v.Scale * 1.6f);
			float size = WarningSize(c, first, second, v.Scale * StageBossWarning.SizeUnits, maxW);
			float gap = size * 0.16f;
			bool two = !string.IsNullOrEmpty(second);
			float blockH = two ? size * 2f + gap : size;
			float x = mx + mw * 0.5f;
			float y = my + (mh - blockH) * 0.5f;
			float w1 = c.TextWidth(first, size);
			float w2 = two ? c.TextWidth(second, size) : 0f;
			float widest = Math.Max(w1, w2);
			float pad = Math.Max(4f, size * 0.22f);
			c.Rect(x - widest * 0.5f - pad, y - pad, widest + pad * 2f, blockH + pad * 2f, StageBossWarning.Backing);
			c.Text(first, x, y, size, StageBossWarning.Ink, 0.5f, true);
			if (two)
				c.Text(second, x, y + size + gap, size, StageBossWarning.Ink, 0.5f, true);
		}

		/// <summary>The chat sentence in two lines, broken after the first ": ", or one line when it has no colon.</summary>
		private static void WarningLines(string text, out string first, out string second)
		{
			int i = text.IndexOf(": ", StringComparison.Ordinal);
			if (i > 0 && i + 2 < text.Length)
			{
				first = text.Substring(0, i + 1);
				second = text.Substring(i + 2);
				return;
			}
			first = text;
			second = null;
		}

		/// <summary>The size at which every line fits the map, capped at the wanted size.</summary>
		private static float WarningSize(IStageCanvas c, string first, string second, float wanted, float maxW)
		{
			float fit = FitSize(c, first, wanted, maxW);
			if (!string.IsNullOrEmpty(second))
				fit = Math.Min(fit, FitSize(c, second, wanted, maxW));
			return fit;
		}
	}
}
