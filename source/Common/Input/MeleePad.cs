// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>Melee's button bits, as the hardware lays them out.</summary>
	[Flags]
	public enum PadButton : uint
	{
		None = 0,
		DPadLeft = 1u << 0,
		DPadRight = 1u << 1,
		DPadDown = 1u << 2,
		DPadUp = 1u << 3,
		Z = 1u << 4,
		R = 1u << 5,
		L = 1u << 6,
		A = 1u << 8,
		B = 1u << 9,
		X = 1u << 10,
		Y = 1u << 11,
		Start = 1u << 12,

		/// <summary>
		/// Not a hardware bit. Melee synthesises it to mean "a shoulder is engaged",
		/// digitally or analogically, and Z sets it too.
		/// </summary>
		LR = 1u << 31,

		Jump = X | Y,
		AB = A | B,
	}

	/// <summary>
	/// One frame of a GameCube controller, in the form Melee reads it.
	///
	/// The quantisation is not a detail. Each stick axis is an s8 integer and the pair is
	/// clamped RADIALLY to a circle of radius 80 before being divided by 80 (the octagon
	/// players feel is the stick's physical gate, not this code). The triggers are integers
	/// clamped to 140 and divided by 140. Stacking a modern controller's own deadzone on top
	/// of this shifts every threshold in the game, so the raw values go in untouched and
	/// Melee's own deadzone is the only one applied.
	///
	/// From HSD_PadClamp / HSD_PadClampCheck3 / HSD_PadScale in
	/// src/sysdolphin/baselib/controller.c, with the limits set in gmMain_8015FD24.
	/// On the engine path EnginePad.FromRaw does that clamp; nothing may clamp before it
	/// (no <see cref="Clamp()"/>, no per-axis clip): the controller arrives through
	/// GamepadMapping as (int)(axis * 80).
	/// </summary>
	public struct MeleePad
	{
		public const int StickMax = 80;
		public const int TriggerMax = 140;

		/// <summary>Raw stick, -80..80.</summary>
		public int StickX, StickY;

		/// <summary>Raw C-stick, -80..80.</summary>
		public int CStickX, CStickY;

		/// <summary>Raw triggers, 0..140.</summary>
		public int TriggerL, TriggerR;

		public PadButton Buttons;

		/// <summary>Radial clamp, exactly as the hardware layer does it.</summary>
		private static void Clamp(ref int x, ref int y)
		{
			float r = MathF.Sqrt((float)x * x + (float)y * y);
			if (r <= StickMax || r <= 0f)
				return;
			float k = StickMax / r;
			x = (int)(x * k);
			y = (int)(y * k);
		}

		public void Clamp()
		{
			Clamp(ref StickX, ref StickY);
			Clamp(ref CStickX, ref CStickY);
			TriggerL = Math.Clamp(TriggerL, 0, TriggerMax);
			TriggerR = Math.Clamp(TriggerR, 0, TriggerMax);
		}

		public float X => StickX / (float)StickMax;
		public float Y => StickY / (float)StickMax;
		public float CX => CStickX / (float)StickMax;
		public float CY => CStickY / (float)StickMax;

		/// <summary>The shoulder Melee actually uses: whichever is pressed further.</summary>
		public float Trigger => Math.Max(TriggerL, TriggerR) / (float)TriggerMax;

		public bool Held(PadButton b) => (Buttons & b) != 0;

		/// <summary>Sets a stick axis from a -1..1 float, quantising it the way the hardware does.</summary>
		public static int Quantise(float v)
			=> Math.Clamp((int)MathF.Round(v * StickMax), -StickMax, StickMax);
	}
}
