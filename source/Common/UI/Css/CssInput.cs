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
			freeMask = connectedMask & 0xF & ~used;
			return hands;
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
}
