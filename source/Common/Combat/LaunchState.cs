// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// A launched fighter, the way Melee actually moves one.
	///
	/// The thing that makes a Melee launch look like a Melee launch is that it is TWO
	/// velocities added together, not one:
	///
	///   knockback velocity  a fixed direction whose speed decays linearly, 0.051 a frame
	///   self velocity       ordinary air physics -- gravity, terminal velocity, air drift
	///
	/// <c>ftCo_DamageFly_Phys</c> in the decompilation calls the same airborne update an
	/// un-hit fighter gets (<c>ft_80084DB0</c>: CheckFallFast, Fall with the character's own
	/// gravity and terminal velocity, then CalcSelfAccel_Drift) and keeps the knockback
	/// vector beside it in <c>x8c_kb_vel</c>. Gravity never stops.
	///
	/// Switching gravity off for the duration, which is what this mod did first, turns the
	/// launch into a straight line that fades out. It reads as floating, not as being hit,
	/// and it was the first thing a player noticed.
	///
	/// The orientation is from the same place: <c>doFlyRoll</c> sets the fighter's X rotation
	/// to <c>facing * atan2(self_vel.x + kb_vel.x, self_vel.y + kb_vel.y)</c>, so a tumbling
	/// fighter points along its combined trajectory. It is not a free spin.
	/// </summary>
	public class LaunchState
	{
		/// <summary>Unit vector of the knockback, in maths orientation (+Y up).</summary>
		public float DirX, DirY;

		/// <summary>Knockback speed in Melee units per frame. Zero means not launched.</summary>
		public float Speed;

		/// <summary>The fighter's own velocity, which gravity and drift act on.</summary>
		public float SelfX, SelfY;

		public bool Active => Speed > 0f;

		/// <summary>Total velocity this frame, Melee units, +Y up.</summary>
		public float TotalX => DirX * Speed + SelfX;
		public float TotalY => DirY * Speed + SelfY;

		public void Begin(float angleRad, int direction, float knockback, float carryX, float carryY)
		{
			DirX = MathF.Cos(angleRad) * direction;
			DirY = MathF.Sin(angleRad);
			Speed = KnockbackMath.LaunchSpeed(knockback);

			// Melee does not throw away the momentum the fighter already had.
			SelfX = carryX;
			SelfY = carryY;
		}

		/// <summary>
		/// One frame of launch. <paramref name="driftX"/> is the stick, which only matters
		/// once hitstun is over -- during hitstun the fighter has no control, so the caller
		/// passes zero.
		/// </summary>
		public void Step(FighterAttributes a, float driftX, bool fastFall)
		{
			if (!Active)
				return;

			Speed -= KnockbackMath.MeleeDecayPerFrame;
			if (Speed < 0f)
				Speed = 0f;

			// Self velocity gets the ordinary airborne update, exactly as ft_80084DB0 does.
			if (MathF.Abs(driftX) > MeleeMovementCore.StickDeadzone)
			{
				SelfX += MathF.Sign(driftX) * a.AerialSpeed;
				SelfX = Math.Clamp(SelfX, -a.MaxAerialHorizontalSpeed, a.MaxAerialHorizontalSpeed);
			}
			else
			{
				float f = a.AirFriction;
				SelfX = MathF.Abs(SelfX) <= f ? 0f : SelfX - MathF.Sign(SelfX) * f;
			}

			SelfY -= a.Gravity;
			float cap = fastFall ? a.FastFallTerminalVelocity : a.TerminalVelocity;
			if (SelfY < -cap) SelfY = -cap;
		}

		/// <summary>
		/// How the fighter is oriented while tumbling: along the combined trajectory.
		/// Returns radians for a screen-space rotation, where +Y points down.
		/// </summary>
		public float TumbleRotation(int facing)
		{
			float x = TotalX, y = TotalY;
			if (MathF.Abs(x) < 0.001f && MathF.Abs(y) < 0.001f)
				return 0f;

			// doFlyRoll: facing * atan2f(vel.x, vel.y), measured from straight UP.
			//
			// Both arguments stay in Melee's orientation. Negating the vertical one --
			// which looked right, because Terraria's screen Y points down -- turns the
			// angle inside out: a fighter launched straight up came out upside down and
			// one launched sideways leaned the wrong way. The flip belongs in the
			// velocity written to Terraria, not in an angle measured from vertical.
			//
			// Check it against the three cases that matter:
			//   straight up    atan2(0, +) = 0          upright
			//   straight right atan2(+, 0) = +90 deg    head leading, horizontal
			//   straight down  atan2(0, -) = 180 deg    upside down
			return facing * MathF.Atan2(x, y);
		}

		/// <summary>
		/// Hitlag shake. Melee rattles both fighters in place on contact, and it is a
		/// surprising amount of what makes a hit land -- without it the freeze reads as
		/// the game stuttering rather than as impact.
		/// </summary>
		public static Microsoft.Xna.Framework.Vector2 HitlagShake(int framesLeft, float damage)
		{
			// Alternating every frame, scaled by the hit's weight, decaying as the
			// freeze runs out.
			float amplitude = MathF.Min(3f, 0.6f + damage * 0.12f);
			float sign = (framesLeft % 2 == 0) ? 1f : -1f;
			return new Microsoft.Xna.Framework.Vector2(sign * amplitude, 0f);
		}

		public void Clear()
		{
			DirX = DirY = 0f;
			Speed = 0f;
			SelfX = SelfY = 0f;
		}

		/// <summary>Called on touchdown: the ground stops a launch.</summary>
		public void Land()
		{
			Clear();
		}
	}
}
