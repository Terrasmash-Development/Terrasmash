// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Moves;
using MeleeTerraria.Common.Physics;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Everything a fighter does that is not an attack: shielding, rolling, dodging,
	/// teching, grabbing, throwing, crouching, hanging off a ledge.
	///
	/// All of it runs off MeleeAction data pulled out of the fighter's own subaction
	/// scripts, so the intangibility windows come from the player's fighter data.
	///
	/// Wavedash is deliberately absent from this file. It is not a move: it is what
	/// happens when an air dodge angled into the ground meets Melee's landing friction.
	/// If the air dodge and the friction are right it appears on its own, and if it does
	/// not appear, one of those two is wrong.
	/// </summary>
	public class DefenseState
	{
		public enum Kind
		{
			None, Shield, Roll, SpotDodge, AirDodge, Tech, Grab, Throw, Crouch, Ledge
		}

		public Kind Current = Kind.None;
		public MeleeAction Action;
		public int Frame;

		/// <summary>Shield health from the common fighter data. Breaks at zero.</summary>
		public float ShieldHealth = MeleeCommon.ShieldHealth;

		/// <summary>Frames of shieldstun left. You cannot drop shield during it.</summary>
		public int ShieldStun;

		/// <summary>Set while the shield is held, so the fighter cannot move.</summary>
		public bool Shielding;

		/// <summary>Frames the shield stays broken for.</summary>
		public int ShieldBrokenFrames;

		/// <summary>The NPC currently grabbed, or -1.</summary>
		public int GrabbedNpc = -1;

		/// <summary>Frames the grab holds before it slips.</summary>
		public int GrabHold;

		public bool Busy => Current != Kind.None && Current != Kind.Shield
		                    && Current != Kind.Crouch;

		/// <summary>True while the action's own data says the fighter cannot be hit.</summary>
		public bool Intangible => Action != null && Action.IsIntangible(Frame);

		/// <summary>Air dodge gives a burst of speed in the stick direction.</summary>
		public float DodgeVX, DodgeVY;

		/// <summary>Air dodge speed from the generated common fighter data.</summary>
		public static float AirDodgeSpeed => MeleeCommon.AirDodgeSpeed;

		/// <summary>True when the running action is a backward roll.</summary>
		public bool Backward;

		/// <summary>
		/// The published build does not carry a sampled roll curve. The native engine
		/// owns the roll. This C# fallback, used only when the engine does not take
		/// the frame, leaves the roll velocity at 0. Intangibility still comes from
		/// the action script.
		/// </summary>
		private static float RollProfile() => 0f;

		/// <summary>Total distance a roll covers, in Melee world units. 0 in this fallback: the curve is not in the published build.</summary>
		public static float RollDistance => 0f;

		public void Begin(Kind kind, MeleeAction action, bool backward = false)
		{
			Current = kind;
			Action = action;
			Frame = 0;
			Backward = backward;
		}

		public void Cancel()
		{
			Current = Kind.None;
			Action = null;
			Frame = 0;
			DodgeVX = DodgeVY = 0f;
		}

		/// <summary>
		/// Shield upkeep, every frame, whether or not the shield is up.
		/// The common fighter data supplies the health and recovery rate.
		/// </summary>
		public void UpdateShield(bool held)
		{
			if (ShieldBrokenFrames > 0)
			{
				ShieldBrokenFrames--;
				Shielding = false;
				return;
			}

			if (ShieldStun > 0)
				ShieldStun--;

			Shielding = held && ShieldStun <= 0 && ShieldHealth > 0f;

			if (Shielding)
			{
				ShieldHealth -= MeleeCommon.ShieldDecayPerFrame;
				if (ShieldHealth <= 0f)
					Break();
			}
			else if (ShieldHealth < MeleeCommon.ShieldHealth)
			{
				ShieldHealth = Math.Min(MeleeCommon.ShieldHealth,
				                        ShieldHealth + MeleeCommon.ShieldRegenPerFrame);
			}
		}

		/// <summary>A hit absorbed by the shield. Returns true if it broke.</summary>
		public bool AbsorbHit(float damage, float shieldDamage)
		{
			ShieldHealth -= MeleeCommon.ShieldDamageMultiplier * damage + shieldDamage;
			ShieldStun = Shieldstun(damage);
			if (ShieldHealth <= 0f)
			{
				Break();
				return true;
			}
			return false;
		}

		private void Break()
		{
			ShieldHealth = MeleeCommon.ShieldHealthOnBreak;
			ShieldBrokenFrames = 100;
			Shielding = false;
		}

		/// <summary>
		/// Shieldstun. Melee's own expression has not been recovered from the
		/// decompilation yet, so this is the community formula: floor(damage * 0.3).
		/// Flagged in PARITY.md as the one combat number still taken on trust.
		/// </summary>
		public static int Shieldstun(float damage) => Math.Max(1, (int)(damage * 0.3f));

		/// <summary>Starts an air dodge in the stick's direction, at Melee's fixed speed.</summary>
		public void BeginAirDodge(MeleeAction action, float stickX, float stickY)
		{
			Begin(Kind.AirDodge, action);
			float mag = MathF.Sqrt(stickX * stickX + stickY * stickY);
			if (mag < 0.1f)
			{
				DodgeVX = DodgeVY = 0f;      // a neutral air dodge just floats
				return;
			}
			DodgeVX = stickX / mag * AirDodgeSpeed;
			DodgeVY = stickY / mag * AirDodgeSpeed;
		}

		/// <summary>
		/// One frame of whatever is running. Returns the velocity the fighter should have
		/// this frame, in Melee units, or null to leave movement alone.
		/// </summary>
		public Vector2? Step(FighterAttributes attrs, int facing)
		{
			if (Action == null)
				return null;

			Vector2? velocity = null;

			switch (Current)
			{
				case Kind.Roll:
				{
					// No sampled curve in this build, so the fallback velocity is 0.
					// The action script still supplies the intangibility window.
					float speed = RollProfile();
					int dir = Backward ? -facing : facing;
					velocity = new Vector2(speed * dir, 0f);
					break;
				}

				case Kind.SpotDodge:
				case Kind.Crouch:
					velocity = new Vector2(0f, 0f);
					break;

				case Kind.AirDodge:
				{
					// Melee's air dodge: a burst that decays to nothing over the action.
					// Angled into the ground, what is left of it becomes a wavedash.
					float t = Action.Total <= 0 ? 1f : Frame / (float)Action.Total;
					float decay = Math.Max(0f, 1f - t * 2f);
					velocity = new Vector2(DodgeVX * decay, DodgeVY * decay);
					break;
				}

				case Kind.Tech:
					velocity = new Vector2(0f, 0f);
					break;
			}

			Frame++;
			if (Frame >= Action.Total)
			{
				// End at rest. A roll that hands its last velocity back to the movement
				// machine keeps sliding into whatever comes next -- the comparison saw
				// the fighter still travelling at the roll's peak during the following
				// beat, where Melee was standing still.
				Cancel();
				velocity = Vector2.Zero;
			}

			return velocity;
		}

		public void Reset()
		{
			Cancel();
			ShieldHealth = MeleeCommon.ShieldHealth;
			ShieldStun = 0;
			ShieldBrokenFrames = 0;
			Shielding = false;
			GrabbedNpc = -1;
			GrabHold = 0;
		}
	}
}
