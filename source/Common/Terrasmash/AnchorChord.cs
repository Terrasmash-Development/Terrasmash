// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>What one frame of G, the Fast anchor key and Select asks the host to do. At most one toggle.</summary>
	public readonly struct AnchorDecision
	{
		public readonly bool Fast;
		public readonly bool Menu;
		/// <summary>Pause menu (the default option): G or a Select tap opens the Terrasmash pause menu.</summary>
		public readonly bool Pause;

		public AnchorDecision(bool fast, bool menu, bool pause = false)
		{
			Fast = fast;
			Menu = menu;
			Pause = pause;
		}
	}

	/// <summary>Select this frame: still waiting, a tap (released early), or the hold that places the anchor.</summary>
	public enum SelectEdge
	{
		None,
		Tap,
		Hold,
	}

	/// <summary>
	/// How long Select has been down. A hold of <see cref="AnchorChord.SelectHoldFrames"/> places the anchor once.
	/// Releasing before that is a tap. One press never does both. Losing the window cancels the gesture.
	/// </summary>
	public struct SelectHold
	{
		public int Held;
		public bool Fired;

		public SelectEdge Step(bool down)
		{
			if (!down)
			{
				bool tap = Held > 0 && !Fired;
				Held = 0;
				Fired = false;
				return tap ? SelectEdge.Tap : SelectEdge.None;
			}
			if (Fired)
				return SelectEdge.None;
			if (Held < AnchorChord.SelectHoldFrames)
				Held++;
			if (Held >= AnchorChord.SelectHoldFrames)
			{
				Fired = true;
				return SelectEdge.Hold;
			}
			return SelectEdge.None;
		}

		/// <summary>Focus lost, or a Terraria text box took the keyboard: this press places nothing.</summary>
		public void Cancel()
		{
			Held = 0;
			Fired = false;
		}
	}

	/// <summary>
	/// One frame of the anchor buttons (Terraria-free). G and a Select tap follow <paramref name="option"/>: Fast anchor
	/// toggles, Main menu asks, Pause menu opens the Terrasmash pause menu. The dedicated key and a Select hold always place
	/// or remove. Two of those that want the same toggle still count as one <see cref="AnchorDecision.Fast"/>.
	/// </summary>
	public static class AnchorChord
	{
		/// <summary>Frames Select must be held. 30 frames is half a second at the engine's 60 Hz.</summary>
		public const int SelectHoldFrames = 30;

		public static AnchorDecision Resolve(MainMenuButtonBehavior option, bool gEdge, bool dedicatedEdge, SelectEdge select)
		{
			bool follows = gEdge || select == SelectEdge.Tap;
			bool always = dedicatedEdge || select == SelectEdge.Hold;
			bool optionFast = option == MainMenuButtonBehavior.FastAnchor;
			bool optionPause = option == MainMenuButtonBehavior.PauseMenu;
			// Any other saved number (an unknown value) keeps the old meaning of "not Fast anchor": the question.
			return new AnchorDecision(always || (follows && optionFast), follows && !optionFast && !optionPause, follows && optionPause);
		}

		/// <summary>Runs the frame's fast toggle once, then the menu question or the pause menu if this frame also asked.</summary>
		public static void Apply(AnchorDecision d, Action fast, Action menu, Action pause = null)
		{
			if (d.Fast)
				fast(); // g77-once
			if (d.Menu)
				menu();
			if (d.Pause)
				pause?.Invoke();
		}
	}
}
