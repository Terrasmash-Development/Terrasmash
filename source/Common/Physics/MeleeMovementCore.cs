// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Physics
{
	public enum MoveState
	{
		Wait, Walk, Dash, Run, Turn, JumpSquat, Airborne, Landing
	}

	/// <summary>
	/// Melee's ground and air movement as a pure state machine: attributes and a stick in,
	/// a velocity out. No Terraria types appear here on purpose, so the headless bench
	/// (tools/bench) can compile and step THIS code rather than a copy of it. A copy would
	/// drift, and a bench that tests a copy proves nothing.
	///
	/// Everything is in Melee units per frame. Both games tick at 60 fps, so only distance
	/// needs converting, and that happens once in MeleeMovement.Apply.
	/// </summary>
	public class MeleeMovementCore
	{
		public MoveState State = MoveState.Wait;
		public int StateFrames;          // frames spent in the current state
		public int JumpsUsed;
		public bool FastFalling;
		public int LandingLagFrames;
		public int Facing = 1;

		protected float _vx, _vy;        // Melee units per frame
		private int _dashFrames;
		private bool _jumpHeld, _jumpWasHeld;

		public float VX => _vx;
		public float VY => _vy;

		/// <summary>
		/// Melee's absolute stick deadzone, from the game's own data. Everything inside
		/// it reads as centred. It is 0.28, not the 0.2 this used to guess, and because
		/// the stick is quantised to 80 steps the smallest non-zero value is 23/80 =
		/// 0.2875 -- there is nothing between "centred" and that.
		/// </summary>
		public const float StickDeadzone = 0.28f;

		/// <summary>
		/// Stick magnitude that turns a walk into a dash and a tilt into a smash, from
		/// the game's data. Reaching it is not enough on its own: the axis also has to
		/// have left the deadzone within the last couple of frames. See IsSmashInput.
		/// </summary>
		public const float TapThreshold = 0.8f;

		/// <summary>
		/// One frame of movement.
		/// </summary>
		/// <param name="stickX">-1..1, positive right.</param>
		/// <param name="stickY">-1..1, positive UP (maths orientation, not screen).</param>
		/// <param name="smashInput">
		/// True on the frame the stick was SLAMMED to the side. Melee starts a dash on the
		/// speed of the stick's movement, not on where the stick ends up, which is why a
		/// slow push to the edge walks at full speed and a flick dashes. Deriving it from
		/// position alone made max-speed walking unreachable.
		/// </param>
		/// <param name="jumpHeld">Jump button state this frame.</param>
		/// <param name="grounded">Standing on something solid.</param>
		/// <param name="attacking">
		/// True while an attack is running. Melee locks a grounded fighter in place for the
		/// whole move and leaves an airborne one drifting, which is why aerials keep their
		/// momentum and ground moves do not.
		/// </param>
		public void Step(FighterAttributes a, float stickX, float stickY,
		                 bool jumpHeld, bool grounded, bool attacking,
		                 bool smashInput = false)
		{
			_jumpWasHeld = _jumpHeld;
			_jumpHeld = jumpHeld;
			bool jumpPressed = _jumpHeld && !_jumpWasHeld;

			StateFrames++;

			if (grounded)
			{
				JumpsUsed = 0;
				FastFalling = false;
				_vy = 0f;

				if (attacking)
				{
					// Grounded attacks do not slide: friction only, no new input.
					_vx = Math.Abs(_vx) <= a.Friction ? 0f : _vx - Math.Sign(_vx) * a.Friction;
					return;
				}

				if (LandingLagFrames > 0)
				{
					// Landing lag: on the ground but unable to act. L-cancel halves it.
					LandingLagFrames--;
					_vx *= (1f - a.Friction);
					return;
				}

				if (jumpPressed) Enter(MoveState.JumpSquat);

				if (State == MoveState.JumpSquat)
				{
					// StateFrames is 0 on the frame jump was pressed, and that frame is
					// jumpsquat frame 1 -- so a 4-frame jumpsquat leaves the ground on the
					// fourth grounded frame, not the fifth.
					//
					// Melee decides short vs full hop by whether jump is STILL held when
					// jumpsquat ends. That single check is the whole mechanic.
					if (StateFrames + 1 >= a.JumpStartupLag)
					{
						_vy = _jumpHeld ? a.InitialVerticalJumpVelocity
						                : a.MaximumShorthopVerticalVelocity;
						if (Math.Abs(stickX) > StickDeadzone)
							_vx += Math.Sign(stickX) * a.InitialHorizontalJumpVelocity
							       * a.GroundToAirJumpMomentumMultiplier;
						Enter(MoveState.Airborne);
					}
					return;
				}

				GroundMove(a, stickX, smashInput);
				return;
			}

			if (State != MoveState.Airborne) Enter(MoveState.Airborne);

			// Air drift: accelerate toward the stick, clamped to the air speed cap. This
			// keeps running during an aerial, which is what lets you cross up.
			if (Math.Abs(stickX) > StickDeadzone)
			{
				_vx += Math.Sign(stickX) * a.AerialSpeed;
				_vx = Math.Clamp(_vx, -a.MaxAerialHorizontalSpeed, a.MaxAerialHorizontalSpeed);
			}
			else
			{
				float f = a.AirFriction;
				_vx = Math.Abs(_vx) <= f ? 0f : _vx - Math.Sign(_vx) * f;
			}

			if (!attacking)
			{
				if (jumpPressed && JumpsUsed < a.AirJumps)
				{
					JumpsUsed++;
					FastFalling = false;
					_vy = a.InitialVerticalJumpVelocity * a.VerticalAirJumpMultiplier;
					if (Math.Abs(stickX) > StickDeadzone)
						_vx = Math.Sign(stickX) * a.MaxAerialHorizontalSpeed
						      * a.HorizontalAirJumpMultiplier;
				}

				// Fast fall: flick down while already descending. It snaps to the fast-fall
				// speed rather than accelerating into it, which is why it feels instant.
				// The threshold is its own value (0.6625), well below the smash threshold
				// -- using 0.8 here made fast falling much harder than Melee's.
				if (!FastFalling && _vy < 0f && stickY < -Combat.MeleeCommon.FastFallThreshold)
				{
					FastFalling = true;
					_vy = -a.FastFallTerminalVelocity;
				}
			}

			_vy -= a.Gravity;
			float cap = FastFalling ? a.FastFallTerminalVelocity : a.TerminalVelocity;
			if (_vy < -cap) _vy = -cap;
		}

		private void GroundMove(FighterAttributes a, float sx, bool smashInput)
		{
			float mag = Math.Abs(sx);

			if (mag <= StickDeadzone)
			{
				float f = a.Friction;
				_vx = Math.Abs(_vx) <= f ? 0f : _vx - Math.Sign(_vx) * f;
				if (_vx == 0f) Enter(MoveState.Wait);
				_dashFrames = 0;
				return;
			}

			int dir = Math.Sign(sx);

			// A SLAMMED stick the other way is a dash back, not a slow turnaround.
			//
			// Checking the turn first swallowed it: walking left and flicking right gave
			// a 5-frame Turn at 0.3 while real Melee was already running at 1.5. Caught
			// by the trace comparison -- the `run` beat showed Walk/1.100 in the mod
			// against Run/1.500 in the game.
			// A turn already running holds for its whole duration. Melee commits to it.
			//
			// MEASURED: eleven turns in the ground truth trace, every one exactly 11
			// frames, every one moving ~0 units. Facing flips part way through, on the
			// frame the extracted attribute names, but the STATE does not end there.
			if (State == MoveState.Turn && StateFrames < a.StandingTurnFrames && !smashInput)
			{
				float tf = a.Friction;
				_vx = Math.Abs(_vx) <= tf ? 0f : _vx - Math.Sign(_vx) * tf;
				if (StateFrames >= a.FramesToChangeDirectionOnStandingTurn) Facing = dir;
				return;
			}

			// Pointing the stick away from where the fighter faces starts the turn, at
			// ANY speed -- standing still included.
			//
			// The old condition also required Math.Abs(_vx) > StopTurnInitialSpeedA,
			// which meant a fighter at rest never turned at all: it just walked off
			// backwards on the same frame. The trace comparison caught it twice. On the
			// `turn` beat Melee spent 14.7 px in TURNING while the mod ran 126 px, and
			// every walkramp/walkback beat after the first came out at double Melee's
			// distance -- because those beats alternate direction, so Melee paid 11
			// frames of turn each time and the mod paid none. The first walk beat, the
			// only one with no direction change, already matched to 3 px.
			//
			// This is a large part of why the movement did not feel like Melee:
			// reversing was free.
			if (!smashInput && dir != Facing)
			{
				Enter(MoveState.Turn);
				float tf = a.Friction;
				_vx = Math.Abs(_vx) <= tf ? 0f : _vx - Math.Sign(_vx) * tf;
				if (StateFrames >= a.FramesToChangeDirectionOnStandingTurn) Facing = dir;
				return;
			}
			Facing = dir;

			// A SLAMMED stick starts a dash; Melee then rolls it into a run. Position
			// alone is not enough: pushing the stick to the edge slowly is a full-speed
			// walk, and that is the difference between walking up to an opponent and
			// committing to a dash.
			if ((smashInput || State == MoveState.Dash) && State != MoveState.Run)
			{
				if (State != MoveState.Dash) { Enter(MoveState.Dash); _dashFrames = 0; }
				_dashFrames++;
				_vx = dir * a.InitialDashSpeed;
				if (_dashFrames >= a.DashDurationBeforeRunning) Enter(MoveState.Run);
				return;
			}

			if (State == MoveState.Run)
			{
				_vx = dir * a.InitialRunSpeed;
				return;
			}

			// Walk speed is linear in the stick: the fighter attribute MaxWalkSpeed
			// times how far the stick is pushed. WalkSlow / WalkMiddle / WalkFast and
			// MidWalkPoint choose the animation, not a second speed curve. The native
			// engine owns the walk when it is driving this fighter.
			float target = a.MaxWalkSpeed * mag * dir;
			if (Math.Abs(target - _vx) <= a.WalkAcceleration) _vx = target;
			else _vx += Math.Sign(target - _vx) * a.WalkAcceleration;
			Enter(MoveState.Walk);
		}

		private static float Lerp(float a, float b, float t) => a + (b - a) * t;

		/// <summary>
		/// Kept only so the bench can still exercise the old approximation against the
		/// real rule. Melee does not work this way: see MeleeInputState.SmashX, which
		/// asks whether the axis is past a threshold while the frames-since-it-left-the-
		/// deadzone counter is under a window. A one-frame delta gets dashes roughly
		/// right and everything that depends on the window subtly wrong.
		/// </summary>
		public const float SmashDelta = 0.4f;

		public static bool IsSmashInput(float previousX, float currentX)
			=> Math.Abs(currentX) > TapThreshold
			   && Math.Abs(currentX) - Math.Abs(previousX) > SmashDelta;

		protected void Enter(MoveState s)
		{
			if (State != s) { State = s; StateFrames = 0; }
		}

		/// <summary>Called on touchdown. Melee charges landing lag here.</summary>
		public void OnLand(FighterAttributes a, int lagFrames = -1)
		{
			LandingLagFrames = lagFrames < 0 ? a.NormalLandingLag : lagFrames;
			FastFalling = false;
			_vy = 0f;
			Enter(MoveState.Landing);
		}

		public void Reset()
		{
			_vx = _vy = 0f; JumpsUsed = 0; FastFalling = false;
			LandingLagFrames = 0; _dashFrames = 0; State = MoveState.Wait; StateFrames = 0;
		}

		/// <summary>Lets the bench put the fighter into a known state before stepping.</summary>
		public void SetVelocity(float vx, float vy) { _vx = vx; _vy = vy; }
	}
}
