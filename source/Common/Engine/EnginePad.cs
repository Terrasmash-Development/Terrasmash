// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>
	/// Processes the raw controller pad before it crosses into the engine: circular stick clamping,
	/// trigger clamping, direction bits from quarter-turn angle bounds, then axis scaling.
	/// Fighter dead zones and button synthesis run inside the engine, after this stage.
	/// Pure arithmetic shared with the offline controller tests.
	/// </summary>
	public static class EnginePad
	{
		public const int ClampStickShift = 1, ClampStickMax = 80, ClampStickMin = 0, ScaleStick = 80;
		public const int ClampAnalogLRShift = 1, ClampAnalogLRMax = 140, ClampAnalogLRMin = 0, ScaleAnalogLR = 140;
		public const int AdcTh = 30;
		public const float AdcAngle = 0f;

		/// <summary>The GameCube hardware bits: D-pad, Z, R, L, A, B, X, Y, Start (PAD_BUTTON_*).</summary>
		public const uint HardwareButtons = 0x1F7F;

		// Synthesized direction bits from the processed stick angle.
		public const uint StickUp = 0x10000, StickDown = 0x20000, StickLeft = 0x40000, StickRight = 0x80000;
		public const uint CUp = 0x100000, CDown = 0x200000, CLeft = 0x400000, CRight = 0x800000;

		/// <summary>Raw GameCube pad (MeleeControls' output) -> the processed pad the fighter reads.</summary>
		public static MtbPad FromRaw(in MeleePad raw)
		{
			sbyte sx = S8(raw.StickX), sy = S8(raw.StickY);
			sbyte cx = S8(raw.CStickX), cy = S8(raw.CStickY);
			byte al = U8(raw.TriggerL), ar = U8(raw.TriggerR);

			// Circular stick and trigger clamping.
			ClampCheck3(ref sx, ref sy, ClampStickShift, ClampStickMin, ClampStickMax);
			ClampCheck3(ref cx, ref cy, ClampStickShift, ClampStickMin, ClampStickMax);
			ClampCheck1(ref al, ClampAnalogLRShift, ClampAnalogLRMin, ClampAnalogLRMax);
			ClampCheck1(ref ar, ClampAnalogLRShift, ClampAnalogLRMin, ClampAnalogLRMax);

			uint buttons = (uint)raw.Buttons & HardwareButtons;

			// Direction bits from the stick angle.
			buttons |= ADConvertCheck1(sx, sy, StickUp, StickDown, StickLeft, StickRight);
			buttons |= ADConvertCheck1(cx, cy, CUp, CDown, CLeft, CRight);

			// No directional conflict correction is enabled.

			// Axis scaling.
			return new MtbPad
			{
				Buttons = buttons,
				StickX = (float)sx / (float)ScaleStick,
				StickY = (float)sy / (float)ScaleStick,
				CStickX = (float)cx / (float)ScaleStick,
				CStickY = (float)cy / (float)ScaleStick,
				TriggerL = (float)al / (float)ScaleAnalogLR,
				TriggerR = (float)ar / (float)ScaleAnalogLR,
				Reserved = 0,
			};
		}

		// The hardware gives s8 sticks and u8 triggers; saturate whatever C# built into that range.
		private static sbyte S8(int v) => (sbyte)Math.Clamp(v, sbyte.MinValue, sbyte.MaxValue);
		private static byte U8(int v) => (byte)Math.Clamp(v, 0, 255);

		/// <summary>Radial clamp in f32, then the s8 store truncates toward zero.</summary>
		private static void ClampCheck3(ref sbyte x, ref sbyte y, int shift, int min, int max)
		{
			float r = MathF.Sqrt(((float)x * (float)x) + ((float)y * (float)y));
			if (r < min)
			{
				y = 0;
				x = 0;
				return;
			}
			if (r > max)
			{
				x = (sbyte)(int)(((float)x * (float)max) / r);
				y = (sbyte)(int)(((float)y * (float)max) / r);
				r = MathF.Sqrt(((float)x * (float)x) + ((float)y * (float)y));
			}
			if (shift == 1 && r > 1.000000013351432e-10f)
			{
				x = (sbyte)(int)((float)x - (((float)x * (float)min) / r));
				y = (sbyte)(int)((float)y - (((float)y * (float)min) / r));
			}
		}

		/// <summary>Clamp an unsigned trigger byte.</summary>
		private static void ClampCheck1(ref byte v, int shift, int min, int max)
		{
			if (v < min)
			{
				v = 0;
				return;
			}
			if (v > max)
				v = (byte)max;
			if (shift != 1)
				return;
			v = (byte)(v - min);
		}

		/// <summary>
		/// Stick angle to direction bits. The angle is a float and the bounds are the quarters of a
		/// half-turn (pi/4, pi/2, 3pi/4), compared in double. On an exact diagonal the float rounding
		/// of pi/4 sits above the double cutoff, so the diagonal reads as up or down.
		/// </summary>
		private static uint ADConvertCheck1(sbyte x, sbyte y, uint up, uint down, uint left, uint right)
		{
			float r = MathF.Sqrt(((float)x * (float)x) + ((float)y * (float)y));
			float a;
			if (MathF.Abs(x) == 0.0f)
				a = y >= 0 ? (float)1.5707963267948966 : (float)-1.5707963267948966;
			else
				a = MathF.Atan2(y, x);

			float ha = 0.5f * AdcAngle;
			if (r < AdcTh)
				return 0;

			double ad = a, hd = ha;
			uint b = 0;
			if (ad < -2.356194490192345 + hd) b |= left;
			if (ad >= -2.356194490192345 - hd && ad <= -0.7853981633974483 + hd) b |= down;
			if (ad > -0.7853981633974483 - hd && ad < 0.7853981633974483 + hd) b |= right;
			if (ad >= 0.7853981633974483 - hd && ad <= 2.356194490192345 + hd) b |= up;
			if (ad > 2.356194490192345 - hd) b |= left;
			return b;
		}
	}
}
