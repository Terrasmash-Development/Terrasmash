// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// Keeps a press made in Terraria's options window off the fighter. The window closes on a PRESS (B and Y, A on "Close Menu", or
	/// whatever the player bound to a click), so the button is still down on the fighter's next step, which would read it as a new one.
	/// The mod's pause menu and the stage select wait for the buttons THEY read (the controller's own); what a saved mapping makes of another
	/// one is hidden here too.
	///
	/// When the window closes every controller is armed. On the next step, the inputs that are down and have not been down without a break
	/// since the step before the window opened are hidden until each is let go. An input held since before the pause (a shield, a charge)
	/// passes. The world never waits, so no controller can stop the match. It works on the physical inputs, before the button layout.
	/// Without the focus every sample is neutral and says nothing: nothing changes until it is back.
	///
	/// Terraria-free: the padpause suite runs it as-is.
	/// </summary>
	public static class PadReleaseMask
	{
		/// <summary>A trigger past this is held (the engine's analog shield starts later); below it, let go.</summary>
		public const float TriggerHeld = 0.12f;

		private struct Inputs
		{
			public GamepadButtons Buttons;
			public bool Left, Right;

			public static Inputs Of(in GamepadSample s) => new()
			{
				Buttons = s.Buttons,
				Left = s.LeftTrigger > TriggerHeld || s.LeftTriggerSwitch,
				Right = s.RightTrigger > TriggerHeld || s.RightTriggerSwitch,
			};
		}

		private static readonly Inputs[] _last = new Inputs[MeleeGamepads.MaxPads], _hidden = new Inputs[MeleeGamepads.MaxPads];
		private static readonly bool[] _armed = new bool[MeleeGamepads.MaxPads];

		/// <summary>The window just closed.</summary>
		public static void Arm() => Array.Fill(_armed, true);

		public static void Reset()
		{
			Array.Clear(_last);
			Array.Clear(_hidden);
			Array.Clear(_armed);
		}

		/// <summary>The window is up: an input let go now is no longer held since before the pause, even if it goes down again to close it.</summary>
		public static void WhileOpen()
		{
			if (!MeleeGamepads.LastPollFocused)
				return;
			for (int i = 0; i < _last.Length; i++)
			{
				Inputs now = Inputs.Of(MeleeGamepads.Get(i));
				_last[i].Buttons &= now.Buttons; // pp-let-go
				_last[i].Left &= now.Left;
				_last[i].Right &= now.Right;
			}
		}

		/// <summary>Every connected controller sees every step, also those whose fighter is out or whose player uses the keyboard.</summary>
		public static void StepAll()
		{
			for (int i = 0; i < _last.Length; i++)
				if (MeleeGamepads.IsConnected(i))
					Filter(i, MeleeGamepads.Get(i)); // pp-step-all
		}

		/// <summary>What the fighter may read of controller <paramref name="index"/> on this step. Reading twice in a step changes nothing.</summary>
		public static GamepadSample Filter(int index, in GamepadSample sample)
		{
			if (index < 0 || index >= _last.Length || !MeleeGamepads.LastPollFocused) // pp-focus
				return sample;
			Inputs now = Inputs.Of(sample);
			ref Inputs hidden = ref _hidden[index];
			if (_armed[index])
			{
				_armed[index] = false;
				Inputs last = _last[index];
				hidden.Buttons |= now.Buttons & ~last.Buttons; // pp-new
				hidden.Left |= now.Left && !last.Left;
				hidden.Right |= now.Right && !last.Right;
			}
			hidden.Buttons &= now.Buttons; // pp-until-up
			hidden.Left &= now.Left;
			hidden.Right &= now.Right;
			_last[index] = now;

			GamepadSample o = sample;
			o.Buttons &= ~hidden.Buttons; // pp-hide
			if (hidden.Left)
			{
				o.LeftTrigger = 0f;
				o.LeftTriggerSwitch = false; // pp-switch
			}
			if (hidden.Right)
			{
				o.RightTrigger = 0f;
				o.RightTriggerSwitch = false;
			}
			return o;
		}
	}
}
