// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>NPC substitutes; the actual move parameters and combat formula remain Melee's.</summary>
	public static class NpcKnockbackMath
	{
		public readonly struct Launch
		{
			public readonly float Knockback, Angle, Speed, X, Y;
			public readonly int Hitstun;
			public Launch(float kb, float angle, float speed, int direction, float hitstunScale)
			{
				Knockback = kb; Angle = angle; Speed = speed;
				float rad = KnockbackMath.AngleToRadians(angle);
				X = MathF.Cos(rad) * speed * (direction < 0 ? -1 : 1);
				Y = -MathF.Sin(rad) * speed;
				Hitstun = speed > 0f ? Math.Clamp((int)(KnockbackMath.Hitstun(kb) * hitstunScale), 0, 30) : 0;
			}
		}

		// A 32x48 enemy weighs 100. Big enemies approach 200; tiny ones stop at 60.
		public static float Weight(int width, int height, float scale)
			=> Math.Clamp(100f * MathF.Sqrt(Math.Max(1f, (float)width * height) / 1536f) * scale, 60f, 200f);

		// Community-documented launch angle: airborne 45; grounded 0 below 32, then 1 + 44*(KB-32)/(32.1-32), capped at 44.
		public static float Angle(int angle, float kb, bool grounded)
			=> angle != 361 ? angle : !grounded ? 45f : kb < 32f ? 0f
				: Math.Min(44f, 1f + 44f * ((kb - 32f) / (32.1f - 32f)));

		public static Launch Calculate(float damage, int angle, float bkb, float kbg, float setKb,
			int width, int height, float resist, bool boss, bool grounded, int direction,
			float referencePercent, float weightScale, float launchScale, float bossScale, float hitstunScale)
		{
			float kb = KnockbackMath.Knockback(Math.Max(0f, referencePercent) + damage, damage,
				Weight(width, height, weightScale), bkb, kbg, setKb);
			float resistance = Math.Clamp(resist, 0f, 1f);
			float speed = MeleeUnits.Px(KnockbackMath.LaunchSpeed(kb)) * Math.Max(0f, launchScale)
				* resistance * (boss ? Math.Clamp(bossScale, 0f, 0.1f) : 1f);
			return new Launch(kb, Angle(angle, kb, grounded), speed, direction, Math.Max(0f, hitstunScale));
		}
	}
}
