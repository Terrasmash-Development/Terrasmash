// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// Maps controller axes to a raw pad, clamps the sticks to a circle and the triggers to their range,
	/// derives direction bits using quarter-turn angle bounds, and scales the processed axes.
	/// Fighter dead zones and button synthesis run inside the native engine.
	/// Pure arithmetic, shared with the offline controller tests.
	/// </summary>
	public static class StickMath
	{
		public const int StickMax = 80, StickMin = 0, StickShift = 1, ScaleStick = 80;
		public const int TriggerMax = 140, TriggerMin = 0, TriggerShift = 1, ScaleTrigger = 140;
		public const int AdcTh = 30;
		public const float AdcAngle = 0f;
		public const uint StickUp = 0x10000, StickDown = 0x20000, StickLeft = 0x40000, StickRight = 0x80000;
		public const uint CUp = 0x100000, CDown = 0x200000, CLeft = 0x400000, CRight = 0x800000;

		// ------------------------------------------------------------------------------------------- 0. controller -> float

		/// <summary>XInput thumb axis (s16) -> -1..1, +Y up (XInput's Y is already up). The same divisor SDL2 and FNA use.</summary>
		public static float XInputAxis(short v) => Math.Clamp(v / 32767f, -1f, 1f);

		/// <summary>FNA's SDL2 backend: X = sdl / 32767, Y = sdl / -32767 (SDL's +Y is down), then GamePadDeadZone.None clamps to -1..1.</summary>
		public static float SdlAxisX(short v) => Math.Clamp(v / 32767f, -1f, 1f);
		public static float SdlAxisY(short v) => Math.Clamp(v / -32767f, -1f, 1f);

		/// <summary>XInput trigger byte -> 0..1.</summary>
		public static float XInputTrigger(byte v) => v / 255f;

		/// <summary>FNA's SDL2 trigger axis / 32767, clamped to 0..1.</summary>
		public static float SdlTrigger(short v) => Math.Clamp(v / 32767f, 0f, 1f);

		// ------------------------------------------------------------------------------------------- 1. float -> raw pad

		/// <summary>-1..1 -> the raw s8 stick axis: (int)(axis * 80), toward zero. NaN reads 0.</summary>
		public static sbyte StickToS8(float axis)
		{
			if (float.IsNaN(axis))
				return 0;
			return (sbyte)(int)(Math.Clamp(axis, -1f, 1f) * (float)ScaleStick);
		}

		/// <summary>0..1 -> the raw u8 trigger: (int)(trigger * 140), toward zero. NaN reads 0.</summary>
		public static byte TriggerToU8(float trigger)
		{
			if (float.IsNaN(trigger))
				return 0;
			return (byte)(int)(Math.Clamp(trigger, 0f, 1f) * (float)ScaleTrigger);
		}

		// ------------------------------------------------------------------------------------------- 2. stage A

		/// <summary>Radial clamp in f32; s8 stores truncate toward zero.</summary>
		public static void ClampCheck3(ref sbyte x, ref sbyte y, int shift = StickShift, int min = StickMin, int max = StickMax)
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
		public static void ClampCheck1(ref byte v, int shift = TriggerShift, int min = TriggerMin, int max = TriggerMax)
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

		/// <summary>Direction bits from the stick angle. The threshold is AdcTh and the bounds are the quarters of a half-turn (pi/4, pi/2, 3pi/4), compared in double.</summary>
		public static uint ADConvertCheck1(sbyte x, sbyte y, uint up, uint down, uint left, uint right)
		{
			float r = MathF.Sqrt(((float)x * (float)x) + ((float)y * (float)y));
			float a;
			if (Math.Abs((double)x) == 0.0f)
				a = y >= 0 ? (float)1.5707963267948966 : (float)-1.5707963267948966;
			else
				a = GameAtan2f(y, x);
			float ha = 0.5F * AdcAngle;
			if (r < AdcTh)
				return 0;
			uint b = 0;
			double ad = a, hd = ha;
			if (ad < -2.356194490192345 + hd) b |= left;
			if (ad >= -2.356194490192345 - hd && ad <= -0.7853981633974483 + hd) b |= down;
			if (ad > -0.7853981633974483 - hd && ad < 0.7853981633974483 + hd) b |= right;
			if (ad >= 0.7853981633974483 - hd && ad <= 2.356194490192345 + hd) b |= up;
			if (ad > 2.356194490192345 - hd) b |= left;
			return b;
		}

		/// <summary>The processed pad after clamping, direction conversion and scaling.</summary>
		public struct Processed
		{
			public sbyte StickX, StickY, CStickX, CStickY;
			public byte TriggerL, TriggerR;
			public uint Buttons;
			public float NmlStickX, NmlStickY, NmlSubStickX, NmlSubStickY, NmlTriggerL, NmlTriggerR;
		}

		/// <summary>The GameCube's hardware button bits (D-pad, Z, R, L, A, B, X, Y, Start).</summary>
		public const uint HardwareButtons = 0x1F7F;

		/// <summary>Process in order: clamp, derive direction bits, scale axes.</summary>
		public static Processed StageA(sbyte sx, sbyte sy, sbyte cx, sbyte cy, byte l, byte r, uint buttons)
		{
			ClampCheck3(ref sx, ref sy);
			ClampCheck3(ref cx, ref cy);
			ClampCheck1(ref l);
			ClampCheck1(ref r);
			uint b = buttons & HardwareButtons;
			b |= ADConvertCheck1(sx, sy, StickUp, StickDown, StickLeft, StickRight);
			b |= ADConvertCheck1(cx, cy, CUp, CDown, CLeft, CRight);
			return new Processed
			{
				StickX = sx, StickY = sy, CStickX = cx, CStickY = cy, TriggerL = l, TriggerR = r, Buttons = b,
				NmlStickX = (float)sx / (float)ScaleStick,
				NmlStickY = (float)sy / (float)ScaleStick,
				NmlSubStickX = (float)cx / (float)ScaleStick,
				NmlSubStickY = (float)cy / (float)ScaleStick,
				NmlTriggerL = (float)l / (float)ScaleTrigger,
				NmlTriggerR = (float)r / (float)ScaleTrigger,
			};
		}

		/// <summary>The whole chain for an XInput read (stage 0 + 1 + A). Buttons are already GameCube bits.</summary>
		public static Processed FromXInput(short lx, short ly, short rx, short ry, byte lt, byte rt, uint gcButtons)
			=> StageA(StickToS8(XInputAxis(lx)), StickToS8(XInputAxis(ly)), StickToS8(XInputAxis(rx)), StickToS8(XInputAxis(ry)),
			          TriggerToU8(XInputTrigger(lt)), TriggerToU8(XInputTrigger(rt)), gcButtons);

		// ------------------------------------------------------------------------------------------- atan2

		/// <summary>atan2 for the stick's AD convert. The native pad path uses MathF.Atan2 in EnginePad.</summary>
		public static float GameAtan2f(float y, float x) => MathF.Atan2(y, x);
	}
}
