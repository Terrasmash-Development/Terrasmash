// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Combat;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// Melee's per-fighter input processing: <c>Fighter_procInput</c> in
	/// <c>src/melee/ft/fighter.c</c>.
	///
	/// This is where most of the feel lives, and it is not obvious from the outside.
	/// There is no "smash input" flag anywhere in Melee. What exists is, per stick axis,
	/// a counter of how many frames it has been since that axis left the deadzone; a move
	/// asks "is the axis past MY threshold while that counter is under MY window?". A
	/// forward smash wants 0.8 within 2 frames, an up smash wants 0.6625 within 4, and a
	/// dash wants the same stick condition as a forward smash with no A -- which is why
	/// the forward smash has to be checked first or it can never come out of a dash.
	///
	/// The counter is also CONSUMED when a move uses it (stamped to 254), so one flick
	/// cannot trigger two actions.
	///
	/// Approximating all of that with "the stick moved a lot since last frame", which is
	/// what this mod did before, gets dashes and smashes roughly right and everything
	/// that depends on the window subtly wrong.
	/// </summary>
	public class MeleeInputState
	{
		/// <summary>Timers for one axis. Names follow the decomp's four sets.</summary>
		public struct AxisTimers
		{
			/// <summary>Frames since this axis crossed out of the deadzone. 254 = idle or consumed.</summary>
			public int Active;

			/// <summary>The same, but nothing resets it.</summary>
			public int Sticky;

			/// <summary>Survives the input ending.</summary>
			public int Duration;

			/// <summary>Which way the axis last crossed. Used for B-reversal.</summary>
			public bool PositiveLatch;

			public void Idle()
			{
				Active = Consumed;
				Sticky = Consumed;
			}
		}

		/// <summary>The value a consumed or idle timer is stamped with.</summary>
		public const int Consumed = 254;

		/// <summary>This frame's pad and last frame's, after the deadzone.</summary>
		public float X, Y, PrevX, PrevY;
		public float CX, CY, PrevCX, PrevCY;
		public float Trigger, PrevTrigger;

		public AxisTimers TimerX, TimerY, TimerTrigger;
		public AxisTimers TimerCX, TimerCY;

		public PadButton Held, Pressed, Released;
		private PadButton _prevHeld;

		/// <summary>Frames each of the buttons that matter has been held.</summary>
		public int FramesA, FramesB, FramesJump, FramesShield;

		/// <summary>
		/// One frame. Pass the raw pad; the deadzone and the Z/LR synthesis happen here,
		/// in the same order Fighter_procInput does them.
		/// </summary>
		/// <param name="inHitlag">
		/// During hitlag Melee accumulates presses rather than replacing them, so an
		/// input made during the freeze is not simply lost.
		/// </param>
		public void Step(MeleePad pad, bool inHitlag = false)
		{
			pad.Clamp();

			PrevX = X; PrevY = Y;
			PrevCX = CX; PrevCY = CY;
			PrevTrigger = Trigger;

			float dz = MeleeCommon.StickDeadzoneX;
			X = Deadzone(pad.X, dz);
			Y = Deadzone(pad.Y, MeleeCommon.StickDeadzoneY);
			CX = Deadzone(pad.CX, dz);
			CY = Deadzone(pad.CY, MeleeCommon.StickDeadzoneY);

			float trigger = pad.Trigger;

			// LR and Z synthesis, verbatim from fighter.c: a digital shoulder click
			// forces the analog to full, and Z is a shoulder AND an attack on the same
			// frame with the analog at its own value. That one line is what makes grab,
			// Z-drop, Z-aerial and Z-L-cancel all work from a single button.
			PadButton held = pad.Buttons;
			if (pad.Held(PadButton.L) || pad.Held(PadButton.R))
			{
				held |= PadButton.LR;
				trigger = 1f;
			}
			else if (trigger > 0f)
			{
				held |= PadButton.LR;
			}
			if (pad.Held(PadButton.Z))
			{
				held |= PadButton.LR | PadButton.A;
				trigger = MeleeCommon.ZPressAnalogValue;
			}

			Trigger = trigger < MeleeCommon.AnalogShoulderDeadzone ? 0f : trigger;

			PadButton newlyPressed = held & ~_prevHeld;
			Released = _prevHeld & ~held;
			// Melee keeps accumulating presses through hitlag instead of overwriting.
			Pressed = inHitlag ? (Pressed | newlyPressed) : newlyPressed;
			Held = held;
			_prevHeld = held;

			FramesA = (held & PadButton.A) != 0 ? FramesA + 1 : 0;
			FramesB = (held & PadButton.B) != 0 ? FramesB + 1 : 0;
			FramesJump = (held & PadButton.Jump) != 0 ? FramesJump + 1 : 0;
			FramesShield = (held & PadButton.LR) != 0 ? FramesShield + 1 : 0;

			float smash = MeleeCommon.SmashDeadzoneX;
			UpdateAxis(ref TimerX, X, PrevX, smash);
			UpdateAxis(ref TimerY, Y, PrevY, MeleeCommon.SmashDeadzoneY);
			UpdateAxis(ref TimerCX, CX, PrevCX, smash);
			UpdateAxis(ref TimerCY, CY, PrevCY, MeleeCommon.SmashDeadzoneY);
			UpdateAxis(ref TimerTrigger, Trigger, PrevTrigger, MeleeCommon.ShieldPressThreshold);
		}

		private static float Deadzone(float v, float dz) => MathF.Abs(v) < dz ? 0f : v;

		/// <summary>
		/// The timer rule from fighter.c. The important case is the middle one: the axis
		/// is past the deadzone now but was not last frame, so this is the frame it
		/// crossed, and the counter resets to zero.
		/// </summary>
		private static void UpdateAxis(ref AxisTimers t, float cur, float prev, float deadzone)
		{
			if (t.Duration < Consumed) t.Duration++;

			if (cur >= deadzone)
			{
				if (prev >= deadzone)
				{
					if (t.Active < Consumed) t.Active++;
					if (t.Sticky < Consumed) t.Sticky++;
				}
				else
				{
					t.Active = 0; t.Sticky = 0; t.Duration = 0;
					t.PositiveLatch = true;
				}
			}
			else if (cur <= -deadzone)
			{
				if (prev <= -deadzone)
				{
					if (t.Active < Consumed) t.Active++;
					if (t.Sticky < Consumed) t.Sticky++;
				}
				else
				{
					t.Active = 0; t.Sticky = 0; t.Duration = 0;
					t.PositiveLatch = false;
				}
			}
			else
			{
				t.Idle();
			}
		}

		// ------------------------------------------------------------------ queries

		/// <summary>
		/// Melee's smash input: the axis is past this move's threshold AND crossed out of
		/// the deadzone recently enough for this move's window.
		/// </summary>
		public bool SmashX(float threshold, int window)
			=> MathF.Abs(X) >= threshold && TimerX.Active < window;

		/// <summary>Facing-relative, which is the variant a dash uses.</summary>
		public bool SmashXTowards(float threshold, int window, int facing)
			=> X * facing >= threshold && TimerX.Active < window;

		public bool SmashUp(float threshold, int window)
			=> Y >= threshold && TimerY.Active < window;

		public bool SmashDown(float threshold, int window)
			=> Y <= -threshold && TimerY.Active < window;

		/// <summary>Spends the horizontal input so it cannot trigger a second action.</summary>
		public void ConsumeX() => TimerX.Active = Consumed;

		public void ConsumeY() => TimerY.Active = Consumed;

		/// <summary>True on the frame the button went down.</summary>
		public bool JustPressed(PadButton b) => (Pressed & b) != 0;

		public bool IsHeld(PadButton b) => (Held & b) != 0;

		/// <summary>Clears the accumulated press set, after hitlag ends.</summary>
		public void ClearPressed() => Pressed = PadButton.None;

		public void Reset()
		{
			X = Y = PrevX = PrevY = 0f;
			CX = CY = PrevCX = PrevCY = 0f;
			Trigger = PrevTrigger = 0f;
			TimerX = TimerY = TimerTrigger = default;
			TimerCX = TimerCY = default;
			TimerX.Idle(); TimerY.Idle(); TimerTrigger.Idle();
			TimerCX.Idle(); TimerCY.Idle();
			Held = Pressed = Released = PadButton.None;
			_prevHeld = PadButton.None;
			FramesA = FramesB = FramesJump = FramesShield = 0;
		}
	}
}
