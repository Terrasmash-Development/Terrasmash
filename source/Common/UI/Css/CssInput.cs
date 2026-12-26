// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>The keys and mouse buttons the screen reads this frame (port 0's keyboard). Plain booleans: no Terraria.</summary>
	public struct CssKeys
	{
		public bool Left, Right, Up, Down;

		/// <summary>X (the Melee attack key), Space, or the left mouse button.</summary>
		public bool Confirm;

		/// <summary>Z (the Melee special key), Backspace, or the right mouse button.</summary>
		public bool Cancel;

		/// <summary>What Enter presses this frame (see <see cref="CssInput.EnterRole"/>): Start, A, or nothing.</summary>
		public PadButton Enter;

		/// <summary>E (the pad's X: next costume) and Q (the pad's Y: previous costume): the keyboard's colour keys.</summary>
		public bool ColorNext, ColorPrev;
	}

	/// <summary>Remembers what Enter meant when it went down, so holding it never turns an A into a Start.</summary>
	public struct CssEnterLatch
	{
		public bool WasDown;
		public PadButton Role;
	}

	/// <summary>
	/// Which controller drives which port, and one frame of a port's pad (docs/CSS_MATCH_START.md 3.1 and 4, the
	/// controller layout of EngineConfig, default Nintendo/Switch by position: Xbox B = A confirms, Xbox A = B goes back,
	/// Start starts). Terraria-free.
	/// </summary>
	public static class CssInput
	{
		/// <summary>
		/// The hands, with THE SAME rule the fighters use (docs/MULTIPLAYER_CAMERA_BLASTZONES.md 7, verification N3):
		/// port 0's hand is the local fighter's controller, MeleeMatchSetup.ResolveLocalPad (passed in as
		/// <paramref name="localPad"/>); port p &gt; 0 has a hand when it is Human and its controller (IMeleeMatchSetup.PadOf,
		/// in <paramref name="padOf"/>) is connected. A connected controller that is nobody's hand is FREE
		/// (<paramref name="freeMask"/>): it gets a hand when it presses A or Start (it joins an NA door, through
		/// IMeleeMatchSetup.SetPortKind / AssignPad).
		///
		/// <paramref name="sticky"/> (optional, ports 1..3): the controller that WAS a door's hand before that door turned CPU
		/// or NA keeps being its hand, as in Melee, where the hand belongs to the controller and not to the door's kind (it
		/// picks the CPU's fighter, or turns the door back to HMN). The setup no longer lists that controller for the door.
		/// </summary>
		public static int[] Hands(int[] padOf, int localPad, int connectedMask, out int freeMask, int[] sticky = null)
		{
			var hands = new int[4];
			int used = 0;
			hands[0] = localPad >= 0 && (connectedMask & (1 << localPad)) != 0 ? localPad : -1;
			if (hands[0] >= 0)
				used |= 1 << hands[0];
			for (int p = 1; p < 4; p++)
			{
				int k = p < padOf.Length ? padOf[p] : -1;
				hands[p] = k >= 0 && (connectedMask & (1 << k)) != 0 && (used & (1 << k)) == 0 ? k : -1;
				if (hands[p] >= 0)
					used |= 1 << hands[p];
			}
			if (sticky != null)
				for (int p = 1; p < 4 && p < sticky.Length; p++)
				{
					int k = sticky[p];
					if (hands[p] < 0 && k >= 0 && (connectedMask & (1 << k)) != 0 && (used & (1 << k)) == 0)
					{
						hands[p] = k;
						used |= 1 << k;
					}
				}
			freeMask = connectedMask & ~used; // free-every-pad
			return hands;
		}

		/// <summary>
		/// Whether a controller keeps being the hand of the door it held when that door turns CPU or NA (CssHost.HandleSetupEvents;
		/// <c>sticky</c> in <see cref="Hands"/>): yes, as in Melee, except when the door was closed because controllers cannot play.
		/// With Direct Controller Input off (<paramref name="humanPads"/> false) an NA door means "this controller is refused", so its
		/// controller is FREE again: A or Start on it reaches CssSession.JoinDoor, which says why and plays the error sound, instead of
		/// leaving a live hand on a closed door that drives the menu (integration 1022, low item of bug review finding 6).
		/// </summary>
		public static bool HandStaysWithController(PortKind kind, bool humanPads) => !(kind == PortKind.Closed && !humanPads); // dci-sticky

		/// <summary>What a free controller (nobody's hand) does in a frame: nothing, join with a press (a player), or join only by being plugged in.</summary>
		public enum FreePadJoin
		{
			None,
			Pressed,
			Plugged,
		}

		/// <summary>
		/// A free controller's frame (CssHost.JoinFreePads): <paramref name="held"/> is its A / Start now (none unless it is free),
		/// <paramref name="prevHeld"/> what it held last frame, <paramref name="newlyFree"/> that it became free this frame (the press that
		/// freed it is not a join), <paramref name="plugged"/> that it was connected this frame and not the one before. A press joins, and
		/// is a player using the pad; a controller plugged in with the screen open joins too (in a mode for several players) but nobody
		/// has used it yet, so its door does not hold the start back until someone does.
		/// </summary>
		public static FreePadJoin FreePadAction(bool free, PadButton held, PadButton prevHeld, bool newlyFree, bool plugged, bool multiplayerAllowed)
		{
			PadButton pressed = newlyFree ? PadButton.None : held & ~prevHeld;
			if (pressed != PadButton.None)
				return FreePadJoin.Pressed; // css-start-press
			return free && plugged && multiplayerAllowed ? FreePadJoin.Plugged : FreePadJoin.None; // css-start-plug
		}

		/// <summary>
		/// Enter is Start when "ready to fight" shows at the moment it goes down, otherwise A; the meaning holds until it
		/// is released (placing a token with Enter and keeping it down must not start the match).
		/// </summary>
		public static PadButton EnterRole(ref CssEnterLatch latch, bool down, bool ready)
		{
			if (down && !latch.WasDown)
				latch.Role = ready ? PadButton.Start : PadButton.A;
			latch.WasDown = down;
			return down ? latch.Role : PadButton.None;
		}

		/// <summary>One port's frame: the controller mapped to a raw GameCube pad, plus (port 0) the keyboard and mouse.</summary>
		public static CssPadFrame Frame(in GamepadSample pad, in ButtonMap map, bool keyboard, in CssKeys keys,
		                                bool pointerMoved = false, float pointerX = 0f, float pointerY = 0f)
		{
			var f = new CssPadFrame();
			MeleePad raw = pad.Connected ? GamepadMapping.ToMeleePad(pad, map) : new MeleePad();
			f.Present = pad.Connected || keyboard;
			f.StickX = raw.StickX;
			f.StickY = raw.StickY;
			f.PadStickX = raw.StickX;   // the controller's own stick, before the keyboard's keys win axes below
			f.PadStickY = raw.StickY;
			// Z only matters for the shared-P1 split (hold Z on an N/A tab); nothing else on the screen reads it.
			f.Held = raw.Buttons & (PadButton.A | PadButton.B | PadButton.X | PadButton.Y | PadButton.Start | PadButton.Z);
			f.PadHeld = f.Held;
			if (keyboard)
			{
				int kx = (keys.Right ? 80 : 0) - (keys.Left ? 80 : 0);
				int ky = (keys.Up ? 80 : 0) - (keys.Down ? 80 : 0);
				if (kx != 0 || ky != 0)
				{
					// Keys win over a resting stick, axis by axis (the PC port's keyboard mix keeps the larger value).
					if (Math.Abs(kx) > Math.Abs(f.StickX)) f.StickX = kx;
					if (Math.Abs(ky) > Math.Abs(f.StickY)) f.StickY = ky;
				}
				if (keys.Confirm) f.Held |= PadButton.A;
				if (keys.Cancel) f.Held |= PadButton.B;
				if (keys.ColorNext) f.Held |= PadButton.X;
				if (keys.ColorPrev) f.Held |= PadButton.Y;
				f.Held |= keys.Enter;
				f.PointerMoved = pointerMoved;
				f.PointerX = pointerX;
				f.PointerY = pointerY;
			}
			return f;
		}
	}

	/// <summary>
	/// Round 2 (Sol S2): who asks to join among the controllers that are PRESENT but do not play: an SDL pad beside XInput's list, or one nobody
	/// assigned once the slots are in charge. The select screen's hands and free controllers (<see cref="CssInput.Hands"/>) are the PLAYING
	/// controllers only (a free one is masked to the primary list); this reads the others for one thing, their request to join: A or Start, or
	/// LB + RB together (or both triggers), each on its own edge. What they press never moves a hand or controls the screen. A request is not
	/// made by a press still held from before the pad was first seen, or from before it stopped playing (a pad the player just removed), or
	/// from before the screen opened. Pure: the host gives it each present pad's A / Start (through that pad's menu map) and its pair.
	/// </summary>
	public sealed class UnassignedJoins
	{
		/// <summary>The controller indices (MeleeGamepads.MaxPads): 0..3 the primary list, 4..7 SDL's own devices beside XInput's.</summary>
		public const int Pads = 8;

		private readonly PadButton[] _prev = new PadButton[Pads];
		private readonly bool[] _pairPrev = new bool[Pads];
		private int _seen;

		/// <summary>The screen opens: everything held now is not a request.</summary>
		public void Prime(int presentMask, PadButton[] held, bool[] pair)
		{
			for (int k = 0; k < _prev.Length; k++)
			{
				bool on = (presentMask & (1 << k)) != 0;
				_prev[k] = on && k < held.Length ? held[k] : PadButton.None;
				_pairPrev[k] = on && k < pair.Length && pair[k];
			}
			_seen = presentMask;
		}

		/// <summary>
		/// One frame. Bit k of the result: present controller k, which does not play (not in <paramref name="playingMask"/>), asks to join.
		/// <paramref name="held"/> is each present controller's A / Start held now, <paramref name="pair"/> whether it holds LB + RB.
		/// </summary>
		public int Step(int presentMask, int playingMask, PadButton[] held, bool[] pair)
		{
			int asks = 0;
			for (int k = 0; k < _prev.Length; k++)
			{
				bool on = (presentMask & (1 << k)) != 0;
				PadButton now = on && k < held.Length ? held[k] & (PadButton.A | PadButton.Start) : PadButton.None;
				bool both = on && k < pair.Length && pair[k];
				bool known = (_seen & (1 << k)) != 0;
				if (on && known && (playingMask & (1 << k)) == 0 // un-join
				    && ((now & ~_prev[k]) != PadButton.None || both && !_pairPrev[k]))
					asks |= 1 << k;
				_prev[k] = now;
				_pairPrev[k] = both;
			}
			_seen = presentMask;
			return asks;
		}
	}
}
