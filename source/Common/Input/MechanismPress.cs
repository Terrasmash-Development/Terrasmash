// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.UI.Prompts;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// traps-switches (DISENO_SOL_TRAMPAS_INTERRUPTORES_20261023.md, section 1): what one port's LEFT face button does this tick. A NEW
	/// press that starts with a mechanism in reach toggles it and the whole press is consumed until the button is released (no jump, not
	/// even a late one); a press that starts with nothing in reach is the normal Melee button. Holding the button and walking into reach
	/// activates nothing (a new press is needed); walking out of reach while still holding never turns that press into a jump. While
	/// <c>blocked</c> (a menu, the pause, the select screens, no focus, a respawn) nothing is activated or stored. A controller or layout
	/// change (<see cref="RequireRelease"/>) asks for a release first, so a held button is never a fresh press.
	///
	/// Only the physical left button is ever filtered: the other jump button keeps its own input. Terraria-free; the tests drive it.
	/// </summary>
	public sealed class MechanismPressRule
	{
		public readonly struct Verdict
		{
			/// <summary>Toggle the mechanism in reach now (at most once per press).</summary>
			public readonly bool Activate;

			/// <summary>Take the left button out of the pad Melee receives this tick.</summary>
			public readonly bool Suppress;

			public Verdict(bool activate, bool suppress)
			{
				Activate = activate;
				Suppress = suppress;
			}
		}

		private bool _prevHeld, _consuming, _mustRelease;

		/// <summary>True while the current press belongs to a mechanism (consumed until release).</summary>
		public bool Consuming => _consuming;

		public Verdict Step(bool held, bool inReach, bool blocked)
		{
			bool edge = held && !_prevHeld && !_mustRelease;
			_prevHeld = held;
			if (!held)
			{
				_mustRelease = false;
				_consuming = false;   // msw-release
				return new Verdict(false, false);
			}
			if (blocked)
				return new Verdict(false, _consuming);   // msw-blocked: nothing activated or stored; a consumed press stays consumed
			if (edge)
			{
				_consuming = inReach;   // msw-edge
				return new Verdict(inReach, inReach);
			}
			return new Verdict(false, _consuming);   // msw-hold: no activation without a new press
		}

		/// <summary>The controller, its family or the layout changed: a button held now is not a new press.</summary>
		public void RequireRelease()
		{
			_mustRelease = true;   // msw-require
			_consuming = false;
		}

		/// <summary>
		/// Decide did not run (a screen returned first, a pad was absent): a button held across that gap is not a new press.
		/// A press that already belonged to a mechanism stays consumed, so it does not come back as a jump.
		/// </summary>
		public void ArmRelease()
		{
			_mustRelease = true; // msw-arm
		}

		public void Reset()
		{
			_prevHeld = _consuming = _mustRelease = false;
		}
	}

	/// <summary>
	/// Which physical button is "the left face button" of a controller, by the family the DEVICE says it is (never the Button icons
	/// option: the pictures may be picked by hand, the mapping may not). Every controller reaches the mod with Xbox positions (XInput, and
	/// FNA's SDL GameController with positional faces), so GamepadButtons.X is the left button of an Xbox pad (X), a PlayStation pad
	/// (Square) and a Switch pad (Y) alike, under every layout preset. A GameCube pad has no diamond: its leftmost button is B, the
	/// special, so it interacts with Y (top left, a jump), as the design recommends.
	/// </summary>
	public static class MechanismButtons
	{
		public static GamepadButtons Physical(PromptFamily device)
			=> device == PromptFamily.GameCube ? GamepadButtons.Y : GamepadButtons.X;   // msw-gc

		/// <summary>The prompt picture of that button (the atlas names faces by the Xbox position).</summary>
		public static PromptKey PromptKeyFor(PromptFamily device)
			=> device == PromptFamily.GameCube ? PromptKey.PadY : PromptKey.PadX;

		/// <summary>The word the prompt line carries for it (the tokenizer turns it into the picture).</summary>
		public static string PromptWordFor(PromptFamily device)
			=> device == PromptFamily.GameCube ? "Y" : "X";

		/// <summary>The sample with <paramref name="button"/> released; every other input untouched.</summary>
		public static GamepadSample Without(in GamepadSample s, GamepadButtons button)
		{
			GamepadSample o = s;
			o.Buttons &= ~button;   // msw-strip
			return o;
		}
	}
}
