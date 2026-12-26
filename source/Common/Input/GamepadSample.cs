// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>The buttons of an Xbox-layout controller, with XInput's own bit values (XINPUT_GAMEPAD_*).</summary>
	[Flags]
	public enum GamepadButtons : ushort
	{
		None = 0,
		DPadUp = 0x0001,
		DPadDown = 0x0002,
		DPadLeft = 0x0004,
		DPadRight = 0x0008,
		Start = 0x0010,
		Back = 0x0020,
		LeftStick = 0x0040,
		RightStick = 0x0080,
		LeftShoulder = 0x0100,
		RightShoulder = 0x0200,
		A = 0x1000,
		B = 0x2000,
		X = 0x4000,
		Y = 0x8000,
	}

	/// <summary>
	/// The letters printed on a controller's face buttons (PadFaces). Unknown: the controller did not say, and it follows the Controller
	/// layout exactly as before. Here because every suite compiles this file.
	/// </summary>
	public enum FaceLabels : byte
	{
		Unknown = 0,
		Xbox,
		Nintendo,
		GameCube,
	}

	/// <summary>
	/// One read of one controller, with NO dead zone applied by anybody (docs/HUD_CONTROLS.md 2.4-2.5): sticks in
	/// -1..1 with +Y UP, triggers in 0..1. Both routes produce exactly this:
	///  - XInput (XInputGetState): the s16 axis / 32767, clamped to -1..1 (only -32768 needs the clamp); XInput's Y is
	///    already +up. The u8 trigger / 255.
	///  - FNA (GamePad.GetState(i, GamePadDeadZone.None)): the installed FNA already divides by 32767 and negates SDL's Y
	///    (IL of SDL2_FNAPlatform.GetGamePadState read on this machine), and None skips its 7849/32768 dead zone.
	///
	/// Terraria-free and FNA-free: the synthetic tests compile it as-is.
	/// </summary>
	public struct GamepadSample
	{
		public bool Connected;

		/// <summary>Left and right sticks, -1..1, +Y up.</summary>
		public float LeftX, LeftY, RightX, RightY;

		/// <summary>Analog triggers, 0..1.</summary>
		public float LeftTrigger, RightTrigger;
		// Raw GameCube units encoded as fractions of the engine's divisors.
		internal bool GameCubeStickUnits { get; set; }
		internal bool GameCubeTriggerUnits { get; set; }
		internal bool HasTriggerSwitches { get; set; }
		internal bool LeftTriggerSwitch { get; set; }
		internal bool RightTriggerSwitch { get; set; }
		internal bool ActionMapped { get; set; }

		/// <summary>What the controller itself read before a player's saved mapping turned it into actions (<see cref="Unmapped"/>).</summary>
		internal PadPhysical Physical;

		public GamepadButtons Buttons;

		/// <summary>
		/// The controller's printed letters (MeleeGamepads sets it from the controller's identity; Unknown otherwise). The buttons above
		/// are always by POSITION by then (PadFaces.ToPositional), whatever the controller delivered.
		/// </summary>
		public FaceLabels Labels;

		public bool Held(GamepadButtons b) => (Buttons & b) != 0;

		/// <summary>True when nothing is pressed and every axis is exactly at rest.</summary>
		public bool IsNeutral => Buttons == GamepadButtons.None && !LeftTriggerSwitch && !RightTriggerSwitch && LeftX == 0f && LeftY == 0f && RightX == 0f
		                         && RightY == 0f && LeftTrigger == 0f && RightTrigger == 0f;

		/// <summary>
		/// The controller's own buttons, sticks and triggers. A saved mapping (Controllers - Set up) only knows fight actions: it has no LB,
		/// B or Select. Without a mapping, or when nothing but the mapping can read this joystick: this sample.
		/// </summary>
		internal readonly GamepadSample Unmapped()
			=> !Physical.Known ? this : new GamepadSample
			{
				Connected = Connected, Labels = Labels, Buttons = Physical.Buttons,
				LeftX = Physical.LeftX, LeftY = Physical.LeftY, RightX = Physical.RightX, RightY = Physical.RightY,
				LeftTrigger = Physical.LeftTrigger, RightTrigger = Physical.RightTrigger,
				GameCubeStickUnits = Physical.GameCubeStickUnits, HasTriggerSwitches = Physical.HasTriggerSwitches,
				LeftTriggerSwitch = Physical.LeftTriggerSwitch, RightTriggerSwitch = Physical.RightTriggerSwitch,
			};

		/// <summary>XINPUT_GAMEPAD fields -> a sample. No dead zone (XInputGetState applies none either).</summary>
		public static GamepadSample FromXInput(ushort buttons, byte leftTrigger, byte rightTrigger,
		                                       short thumbLX, short thumbLY, short thumbRX, short thumbRY)
		{
			return new GamepadSample
			{
				Connected = true,
				LeftX = Axis(thumbLX),
				LeftY = Axis(thumbLY),
				RightX = Axis(thumbRX),
				RightY = Axis(thumbRY),
				LeftTrigger = leftTrigger / 255f,
				RightTrigger = rightTrigger / 255f,
				Buttons = (GamepadButtons)buttons,
			};
		}

		/// <summary>s16 / 32767 (the divisor SDL2 and FNA use), clamped so -32768 lands on -1.</summary>
		public static float Axis(short v) => Math.Clamp(v / 32767f, -1f, 1f);
	}

	/// <summary>The read of a controller with a saved mapping, as it was before the mapping (GamepadSample.Unmapped).</summary>
	internal struct PadPhysical
	{
		internal bool Known, GameCubeStickUnits, HasTriggerSwitches, LeftTriggerSwitch, RightTriggerSwitch;
		internal GamepadButtons Buttons;
		internal float LeftX, LeftY, RightX, RightY, LeftTrigger, RightTrigger;

		internal static PadPhysical Of(in GamepadSample s) => new()
		{
			Known = s.Connected, Buttons = s.Buttons, LeftX = s.LeftX, LeftY = s.LeftY, RightX = s.RightX, RightY = s.RightY,
			LeftTrigger = s.LeftTrigger, RightTrigger = s.RightTrigger, GameCubeStickUnits = s.GameCubeStickUnits,
			HasTriggerSwitches = s.HasTriggerSwitches, LeftTriggerSwitch = s.LeftTriggerSwitch, RightTriggerSwitch = s.RightTriggerSwitch,
		};
	}
}
