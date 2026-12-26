// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>A digital GameCube button bit an Xbox input can write (the D-pad is fixed and not listed).</summary>
	public enum GameCubeButton
	{
		None,
		A,
		B,
		X,
		Y,
		Z,
		L,
		R,
		Start,
	}

	/// <summary>The controller layout presets (General - Controls, "Controller layout"). Numbers are part of the save.</summary>
	public enum ControllerPreset
	{
		/// <summary>
		/// Nintendo layout (Switch, the default): the buttons by POSITION as on a Nintendo pad, the way Switch emulators
		/// lay them on an Xbox controller. Smash Ultimate's Pro Controller defaults: A attacks, B specials, X/Y jump,
		/// L/R grab, ZL/ZR shield.
		/// </summary>
		NintendoSwitch = 0,
		/// <summary>GameCube/Dolphin layout: the buttons by POSITION as on a GameCube pad (big A in the middle).</summary>
		GameCubeDolphin = 1,
		/// <summary>Every Xbox button set by hand in the "Custom ..." options (Advanced - Engine Config).</summary>
		Custom = 2,
		/// <summary>
		/// Xbox layout: the buttons by LETTER. Physical A attacks and selects, physical B is the special and goes back,
		/// physical X and Y jump. Shoulders, sticks, the D-pad, the triggers and Start match Nintendo. Back stays unmapped.
		/// </summary>
		Xbox = 3,
	}

	/// <summary>
	/// Which GameCube bit each Xbox input writes. Several inputs may write the same bit (it is an OR of one bit, so the
	/// engine sees exactly the pad a GameCube controller would give). Fixed and not part of the map: left stick -> stick,
	/// right stick -> C-stick, D-pad -> D-pad, LT -> analog L, RT -> analog R.
	/// </summary>
	public struct ButtonMap
	{
		public GameCubeButton XboxA, XboxB, XboxX, XboxY;
		public GameCubeButton LeftBumper, RightBumper;
		/// <summary>LT / RT pressed to the end (<see cref="GamepadMapping.TriggerClick"/>): the digital click.</summary>
		public GameCubeButton LeftTriggerFull, RightTriggerFull;
		public GameCubeButton LeftStickClick, RightStickClick, Back, Start;

		/// <summary>
		/// The layout is an explicit choice by position (the GameCube/Dolphin or the Custom preset: <see cref="For"/>), so it applies to
		/// every controller, a Nintendo one too, whatever buttons it holds (a Custom equal to Nintendo or Xbox stays Custom: Sol's review
		/// of 2026-10-23). Not part of <see cref="SameAs"/>, which compares the buttons only.
		/// </summary>
		public bool Explicit;

		/// <summary>
		/// menu-ab: 0 for the layout of the fight; otherwise a map the MENUS read (<see cref="MenuButtonMaps.ForMenus"/>): its faces are the controller family's
		/// printed letters (the value is the PromptFamily), everything else the fight's. The hints name no layout for such a map.
		/// </summary>
		public byte MenuFace;

		/// <summary>
		/// The default (the user's choice, 2026-10-09): Smash Ultimate's Switch Pro Controller defaults by position on an
		/// Xbox pad. SmashWiki, "Switch Pro Controller": A "Standard attacks", B "Special moves", X and Y "Jump", L and R
		/// "Grab", ZL and ZR "Shield". The Switch's A/B/X/Y sit where the Xbox's B/A/Y/X are, and L/R/ZL/ZR where
		/// LB/RB/LT/RT are, so:
		///   Xbox B (right) -> A, Xbox A (bottom) -> B, Xbox Y (top) -> X, Xbox X (left) -> Y,
		///   RB -> Z and LB -> Z (Ultimate grabs with either L or R; GameCube has one Z bit, so two buttons on it change
		///   nothing in what the engine receives), LT / RT -> L / R (analog, plus the click at the end), Start -> Start.
		/// </summary>
		public static ButtonMap Nintendo => new()
		{
			XboxA = GameCubeButton.B, XboxB = GameCubeButton.A, XboxX = GameCubeButton.Y, XboxY = GameCubeButton.X,
			LeftBumper = GameCubeButton.Z, RightBumper = GameCubeButton.Z,
			LeftTriggerFull = GameCubeButton.L, RightTriggerFull = GameCubeButton.R,
			Start = GameCubeButton.Start,
		};

		/// <summary>
		/// GameCube/Dolphin layout, by position on a GameCube pad: Xbox A -> A, X -> B, B -> X, Y -> Y (the first of the two
		/// Xbox 360 layouts a Dolphin team member lists, forums.dolphin-emu.org, 2015-01-16; Dolphin's own LoadDefaults
		/// only ships keyboard keys), RB -> Z (Z sits above R on a GameCube pad), LT / RT -> L / R analog plus the click
		/// (Dolphin's usual advice: the trigger on both "L" and "L-Analog"), Start -> Start, LB free.
		/// </summary>
		public static ButtonMap GameCube => new()
		{
			XboxA = GameCubeButton.A, XboxX = GameCubeButton.B, XboxB = GameCubeButton.X, XboxY = GameCubeButton.Y,
			RightBumper = GameCubeButton.Z,
			LeftTriggerFull = GameCubeButton.L, RightTriggerFull = GameCubeButton.R,
			Start = GameCubeButton.Start,
		};

		/// <summary>
		/// Xbox layout, by letter. Shoulders, triggers and Start match <see cref="Nintendo"/> so grab, shield and pause
		/// stay on the same physical buttons. Back is left unset: Select remains the anchor button.
		/// </summary>
		public static ButtonMap Xbox => new()
		{
			XboxA = GameCubeButton.A, XboxB = GameCubeButton.B, XboxX = GameCubeButton.X, XboxY = GameCubeButton.Y, // g58-xbox
			LeftBumper = GameCubeButton.Z, RightBumper = GameCubeButton.Z,
			LeftTriggerFull = GameCubeButton.L, RightTriggerFull = GameCubeButton.R,
			Start = GameCubeButton.Start,
		};

		public static ButtonMap Default => Nintendo;

		public static ButtonMap For(ControllerPreset preset, in ButtonMap custom) => preset switch
		{
			ControllerPreset.GameCubeDolphin => Chosen(GameCube),
			ControllerPreset.Custom => Chosen(custom), // pf-custom
			ControllerPreset.Xbox => Xbox, // g58-for
			_ => Nintendo,
		};

		/// <summary>
		/// The map a controller with these printed letters uses (the user's rule, 2026-10-23: "the Nintendo layout stays as Nintendo is,
		/// and it must not change when the option is off either"). With the Nintendo or the Xbox layout, a Nintendo controller keeps its
		/// own letters: <see cref="Nintendo"/>, the buttons by position on a Nintendo pad, which ARE its printed letters (its A attacks).
		/// A GameCube controller uses <see cref="GameCube"/> (its big A attacks). Whichever of the two layouts is chosen. Every other
		/// controller (Xbox, PlayStation, one that did not say what it is) uses this map as it is, and so do the explicit GameCube/Dolphin
		/// and Custom layouts (<see cref="Explicit"/>), which are choices by position, whatever buttons they hold.
		/// </summary>
		public ButtonMap ForLabels(FaceLabels labels)
		{
			if (labels != FaceLabels.Nintendo && labels != FaceLabels.GameCube)
				return this;
			if (Explicit) // pf-explicit
				return this;
			return labels == FaceLabels.GameCube ? GameCube : Nintendo;
		}

		/// <summary>The same buttons, marked as an explicit choice.</summary>
		private static ButtonMap Chosen(ButtonMap map)
		{
			map.Explicit = true;
			return map;
		}

		public bool SameAs(in ButtonMap o)
			=> XboxA == o.XboxA && XboxB == o.XboxB && XboxX == o.XboxX && XboxY == o.XboxY
			   && LeftBumper == o.LeftBumper && RightBumper == o.RightBumper
			   && LeftTriggerFull == o.LeftTriggerFull && RightTriggerFull == o.RightTriggerFull
			   && LeftStickClick == o.LeftStickClick && RightStickClick == o.RightStickClick && Back == o.Back && Start == o.Start;

		/// <summary>One line for the log: "B->A A->B ...".</summary>
		public override string ToString()
		{
			string s = "";
			void Add(string xbox, GameCubeButton gc)
			{
				if (gc != GameCubeButton.None)
					s += (s.Length == 0 ? "" : ", ") + $"{xbox}->{gc}";
			}
			Add("A", XboxA); Add("B", XboxB); Add("X", XboxX); Add("Y", XboxY);
			Add("LB", LeftBumper); Add("RB", RightBumper); Add("LT(end)", LeftTriggerFull); Add("RT(end)", RightTriggerFull);
			Add("LS click", LeftStickClick); Add("RS click", RightStickClick); Add("Back", Back); Add("Start", Start);
			return s.Length == 0 ? "no buttons" : s;
		}
	}

	/// <summary>
	/// Xbox controller -> the RAW GameCube pad (<see cref="MeleePad"/>) that EnginePad.FromRaw then turns into the
	/// processed pad (stage A, the controller library: radial clamp at 80, triggers at 140, direction bits, scale).
	/// Nothing here clamps radially, applies a dead zone or synthesises Z: FromRaw does stage A, the DLL's
	/// Fighter_procInput does stage B (docs/HUD_CONTROLS.md 2.1-2.3). The layout only decides WHICH raw GameCube bit
	/// each button writes, so everything after it stays bit-exact.
	///
	/// Fixed: left stick -> stick, right stick -> C-stick, D-pad -> D-pad, LT -> L analog, RT -> R analog.
	/// Configurable (<see cref="ButtonMap"/>, default <see cref="ButtonMap.Nintendo"/>): the digital bits. Only the
	/// digital click makes the fighter force the analog to 1.0 (stage B); a trigger short of the end is analog only, so
	/// light shield exists.
	///
	/// Arithmetic (docs/HUD_CONTROLS.md 2.5): s8 = (int)(axis * 80) and u8 = (int)(trigger * 140), truncated toward
	/// zero, on the -1..1 / 0..1 floats of <see cref="GamepadSample"/>. No second Y flip, no Quantise, no MeleePad.Clamp.
	///
	/// Terraria-free and FNA-free: the synthetic tests compile it as-is.
	/// </summary>
	public static class GamepadMapping
	{
		/// <summary>clamp_stickMax / scale_stick of the controller library (gmMain).</summary>
		public const float StickScale = 80f;

		/// <summary>clamp_analogLRMax / scale_analogLR of the controller library (gmMain).</summary>
		public const float TriggerScale = 140f;

		/// <summary>
		/// "Pressed to the end" for the LT / RT digital click: 95 % of the travel (243/255 on XInput), so a trigger that
		/// stops at 250 still clicks.
		/// </summary>
		public const float TriggerClick = 0.95f;

		/// <summary>A -1..1 axis -> the raw s8 GameCube value, truncated toward zero. NaN reads as 0.</summary>
		public static int StickToRaw(float axis)
		{
			if (float.IsNaN(axis))
				return 0;
			return (int)(Math.Clamp(axis, -1f, 1f) * StickScale);
		}

		/// <summary>A 0..1 trigger -> the raw u8 GameCube value, truncated toward zero. NaN reads as 0.</summary>
		public static int TriggerToRaw(float trigger)
		{
			if (float.IsNaN(trigger))
				return 0;
			return (int)(Math.Clamp(trigger, 0f, 1f) * TriggerScale);
		}

		/// <summary>One controller read -> the raw GameCube pad, with the default layout.</summary>
		public static MeleePad ToMeleePad(in GamepadSample s) => ToMeleePad(s, ButtonMap.Default);

		/// <summary>
		/// One controller read -> the raw GameCube pad. A disconnected controller is a neutral pad. A Nintendo or GameCube controller
		/// keeps its own letters (<see cref="ButtonMap.ForLabels"/>); every other one uses <paramref name="layout"/>.
		/// </summary>
		public static MeleePad ToMeleePad(in GamepadSample s, in ButtonMap layout)
		{
			var pad = new MeleePad();
			if (!s.Connected)
				return pad;
			ButtonMap map = s.ActionMapped ? ButtonMap.GameCube : layout.ForLabels(s.Labels); // pf-for-labels

			pad.StickX = SampleStick(s.LeftX, s.GameCubeStickUnits);
			pad.StickY = SampleStick(s.LeftY, s.GameCubeStickUnits);
			pad.CStickX = SampleStick(s.RightX, s.GameCubeStickUnits);
			pad.CStickY = SampleStick(s.RightY, s.GameCubeStickUnits);
			pad.TriggerL = s.GameCubeTriggerUnits ? (int)MathF.Round(s.LeftTrigger * TriggerScale) : TriggerToRaw(s.LeftTrigger);
			pad.TriggerR = s.GameCubeTriggerUnits ? (int)MathF.Round(s.RightTrigger * TriggerScale) : TriggerToRaw(s.RightTrigger);

			PadButton b = PadButton.None;
			if (s.Held(GamepadButtons.A)) b |= Bit(map.XboxA);
			if (s.Held(GamepadButtons.B)) b |= Bit(map.XboxB);
			if (s.Held(GamepadButtons.X)) b |= Bit(map.XboxX);
			if (s.Held(GamepadButtons.Y)) b |= Bit(map.XboxY);
			if (s.Held(GamepadButtons.LeftShoulder)) b |= Bit(map.LeftBumper);
			if (s.Held(GamepadButtons.RightShoulder)) b |= Bit(map.RightBumper);
			if (s.HasTriggerSwitches ? s.LeftTriggerSwitch : s.LeftTrigger >= TriggerClick) b |= Bit(map.LeftTriggerFull);
			if (s.HasTriggerSwitches ? s.RightTriggerSwitch : s.RightTrigger >= TriggerClick) b |= Bit(map.RightTriggerFull);
			if (s.Held(GamepadButtons.LeftStick)) b |= Bit(map.LeftStickClick);
			if (s.Held(GamepadButtons.RightStick)) b |= Bit(map.RightStickClick);
			if (s.Held(GamepadButtons.Back)) b |= Bit(map.Back);
			if (s.Held(GamepadButtons.Start)) b |= Bit(map.Start);
			if (s.Held(GamepadButtons.DPadUp)) b |= PadButton.DPadUp;
			if (s.Held(GamepadButtons.DPadDown)) b |= PadButton.DPadDown;
			if (s.Held(GamepadButtons.DPadLeft)) b |= PadButton.DPadLeft;
			if (s.Held(GamepadButtons.DPadRight)) b |= PadButton.DPadRight;
			pad.Buttons = b;
			return pad;
		}

		private static int SampleStick(float axis, bool gameCubeUnits)
			=> gameCubeUnits ? (int)MathF.Round(axis * StickScale) : StickToRaw(axis);

		/// <summary>The hardware bit of a GameCube button (PAD_BUTTON_*), or none.</summary>
		public static PadButton Bit(GameCubeButton b) => b switch
		{
			GameCubeButton.A => PadButton.A,
			GameCubeButton.B => PadButton.B,
			GameCubeButton.X => PadButton.X,
			GameCubeButton.Y => PadButton.Y,
			GameCubeButton.Z => PadButton.Z,
			GameCubeButton.L => PadButton.L,
			GameCubeButton.R => PadButton.R,
			GameCubeButton.Start => PadButton.Start,
			_ => PadButton.None,
		};

		/// <summary>
		/// Two raw pads on the same port -> one, the way the PC port mixes its keyboard into port 0
		/// (pc_keyboard_apply): buttons OR'ed, per stick axis the value with the larger magnitude (a tie keeps
		/// <paramref name="a"/>), the larger trigger.
		/// </summary>
		public static MeleePad Merge(in MeleePad a, in MeleePad b)
		{
			return new MeleePad
			{
				StickX = Larger(a.StickX, b.StickX),
				StickY = Larger(a.StickY, b.StickY),
				CStickX = Larger(a.CStickX, b.CStickX),
				CStickY = Larger(a.CStickY, b.CStickY),
				TriggerL = Math.Max(a.TriggerL, b.TriggerL),
				TriggerR = Math.Max(a.TriggerR, b.TriggerR),
				Buttons = a.Buttons | b.Buttons,
			};
		}

		private static int Larger(int a, int b) => Math.Abs(b) > Math.Abs(a) ? b : a;
	}
}
