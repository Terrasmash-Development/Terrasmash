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

		public GamepadButtons Buttons;

		public bool Held(GamepadButtons b) => (Buttons & b) != 0;

		/// <summary>True when nothing is pressed and every axis is exactly at rest.</summary>
		public bool IsNeutral => Buttons == GamepadButtons.None && LeftX == 0f && LeftY == 0f && RightX == 0f
		                         && RightY == 0f && LeftTrigger == 0f && RightTrigger == 0f;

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
}
