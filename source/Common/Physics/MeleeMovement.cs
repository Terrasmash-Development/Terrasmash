// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using MeleeTerraria.Common.Debug;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Physics
{
	/// <summary>
	/// The Terraria side of Melee's movement: read this game's input into the pure state
	/// machine, then write the result back as a Terraria velocity.
	///
	/// The state machine itself is MeleeMovementCore, which knows nothing about Terraria.
	/// Who owns what, and when Terraria gets the player back, is in docs/CONTRACT.md.
	/// </summary>
	public class MeleeMovement : MeleeMovementCore
	{
		private float _prevStickX;
		private bool _usingGamepad;

		// Keyboard double-tap, standing in for a stick slam. A key going from released to
		// held is always a full-speed deflection, so on a keyboard the smash input cannot
		// be read from the input's own speed -- there is nothing in between.
		private int _tapDir;
		private int _tapTimer;
		private bool _lastLeft, _lastRight;

		/// <summary>Frames a direction tap stays armed for a double tap.</summary>
		public const int DoubleTapWindow = 14;

		/// <summary>
		/// Stick read with no instance state, for callers outside the movement machine
		/// (the launch drift). Same orientation: +X right, +Y up.
		/// </summary>
		public static Vector2 ReadStickStatic(Player p)
		{
			if (LabScript.Driving)
				return new Vector2(LabScript.StickX, LabScript.StickY);
			if (!LabSystem.AcceptsRealInput)
				return Vector2.Zero;

			Vector2 s = PlayerInput.GamepadThumbstickLeft;
			if (s.LengthSquared() > StickDeadzone * StickDeadzone)
				return new Vector2(s.X, -s.Y);
			// The movement keys are fighter input. Off: they do not stand in for the stick. The thumbstick above is unchanged.
			if (!KeyboardFighter.Enabled)
				return Vector2.Zero;
			return new Vector2(
				(p.controlRight ? 1f : 0f) - (p.controlLeft ? 1f : 0f),
				(p.controlUp ? 1f : 0f) - (p.controlDown ? 1f : 0f));
		}

		/// <summary>Reads the stick in maths orientation: +X right, +Y up.</summary>
		public Vector2 ReadStick(Player p)
		{
			// The lab script feeds the simulation directly, so a test run needs no
			// synthetic mouse or keyboard and can run while someone is using the machine.
			if (LabScript.Driving)
			{
				_usingGamepad = true;
				return new Vector2(LabScript.StickX, LabScript.StickY);
			}

			// Behind another window: the keyboard is not ours to read.
			if (!LabSystem.AcceptsRealInput)
				return Vector2.Zero;

			Vector2 s = PlayerInput.GamepadThumbstickLeft;
			if (s.LengthSquared() > StickDeadzone * StickDeadzone)
			{
				_usingGamepad = true;
				return new Vector2(s.X, -s.Y);
			}

			_usingGamepad = false;
			if (!KeyboardFighter.Enabled)
				return Vector2.Zero;
			return new Vector2(
				(p.controlRight ? 1f : 0f) - (p.controlLeft ? 1f : 0f),
				(p.controlUp ? 1f : 0f) - (p.controlDown ? 1f : 0f));
		}

		/// <summary>
		/// Was this frame a Melee smash input?
		///
		/// On a stick, from how fast it moved. On a keyboard, from a double tap -- which is
		/// also how vanilla Terraria asks for a dash, so it is already in the player's
		/// hands. Without this a keyboard would dash on every key press and walking would
		/// be unreachable; the substitution is listed in PARITY.md.
		/// </summary>
		private bool ReadSmashInput(Player player, float stickX)
		{
			if (LabScript.Driving)
				return LabScript.SmashInput;

			if (_usingGamepad)
				return IsSmashInput(_prevStickX, stickX);
			if (!KeyboardFighter.Enabled)
			{
				_lastLeft = _lastRight = false;
				return false;
			}

			bool left = player.controlLeft, right = player.controlRight;
			bool pressLeft = left && !_lastLeft, pressRight = right && !_lastRight;
			_lastLeft = left; _lastRight = right;

			if (_tapTimer > 0) _tapTimer--;

			if (pressLeft || pressRight)
			{
				int dir = pressRight ? 1 : -1;
				if (_tapTimer > 0 && _tapDir == dir)
				{
					_tapTimer = 0;
					return true;
				}
				_tapDir = dir;
				_tapTimer = DoubleTapWindow;
			}
			return false;
		}

		/// <summary>
		/// One frame, driven by Melee's own processed input.
		///
		/// The dash condition is the real one now: the stick is past 0.8 AND left the
		/// deadzone within the last 2 frames, from the game's own constants. And it is
		/// CONSUMED when the dash starts, so a single flick cannot also trigger
		/// something else -- which is the part an "is the stick far over?" test can
		/// never reproduce.
		/// </summary>
		public void Update(Player player, Fighter fighter, bool grounded,
		                   MeleeInputState input, bool attacking = false)
		{
			bool jump = input.JustPressed(PadButton.Jump) || input.IsHeld(PadButton.Jump);
			bool smash = input.SmashX(MeleeCommon.DashSmashStickThreshold,
			                          MeleeCommon.DashSmashWindow);

			MoveState before = State;
			Step(fighter.Attributes, input.X, input.Y, jump, grounded, attacking, smash);

			if (State == MoveState.Dash && before != MoveState.Dash)
				input.ConsumeX();
		}

		/// <summary>
		/// Writes our velocity into Terraria and switches its own movement off.
		///
		/// Call this from PostUpdateRunSpeeds, not from PreUpdate: Terraria recomputes
		/// maxRunSpeed and accRunSpeed in UpdateEquips, so values written earlier are
		/// overwritten before the player is actually moved.
		/// </summary>
		public void Apply(Player player)
		{
			player.velocity = new Vector2(
				MeleeUnits.Px(VX),
				MeleeUnits.Px(-VY));        // Terraria's +Y points down

			player.direction = Facing;
			SuppressHostMovement(player);
		}

		/// <summary>
		/// Switches off every Terraria movement input that would fight ours.
		///
		/// These are fields Terraria owns and rewrites every frame, so this is a takeover
		/// for the current frame only -- Release gives them straight back. It is recorded
		/// in docs/CONTRACT.md as the one place the two systems touch the same values.
		/// </summary>
		public static void SuppressHostMovement(Player player)
		{
			player.gravity = 0f;
			player.maxRunSpeed = 0f;
			player.runAcceleration = 0f;
			player.accRunSpeed = 0f;
			player.runSlowdown = 0f;
			player.noFallDmg = true;

			// Terraria's own jump would stack with ours on the same frame. 1.4.4 moved
			// the accessory jumps (cloud, sandstorm, fart...) behind the ExtraJump
			// registry, so they are NOT cleared here -- if an accessory jump turns out
			// to fire on top of a Melee jump in game, that is where to look.
			player.jump = 0;
		}

		/// <summary>
		/// Hands the player back to Terraria. Nothing is forced after this, so mounts,
		/// grapples, pulleys, beds, death and respawn behave normally.
		/// </summary>
		public void Release()
		{
			SetVelocity(0f, 0f);
			FastFalling = false;
			LandingLagFrames = 0;
			Reset();
		}
	}
}
