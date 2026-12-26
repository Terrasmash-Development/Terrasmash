// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Input
{
	/// <summary>A controller connected after the initial sample may open CSS with a fresh Start.</summary>
	public sealed class ControllerJoinGate
	{
		private int _connected, _pending, _held, _seats;
		private bool _sampled;
		public void Reset() { _connected = _pending = _held = _seats = 0; _sampled = false; }

		/// <summary>
		/// The one condition GamepadCapture evaluates before a new pad's Start may open CSS, kept pure so the UI test runs this very
		/// expression and checks that the caller feeds it (tools/ui). Typing is part of it (row 8, round 2): with the chat, a sign,
		/// a chest name or Terraria's input block up the keyboard owns the screen, so a pad's Start must not pull the select screen
		/// over it; these are the same four flags TerrariaLockout.Typing and MeleeControls.ReadKeyboard treat as typing.
		/// Round 3 (user answer to question 114, "Si que se bloquee, a tu criterio"): the inventory, an NPC dialogue (a talking NPC, or
		/// the text Terraria keeps in Main.npcChatText while the dialogue is shown) are windows that own the controller too, so
		/// they block it the same way. Terraria's settings window and fancy UIs were already in (optionsOpen, fancyUi); the mod has no
		/// text box or UIState of its own that tracks a text focus, so there is nothing more to wire.
		/// </summary>
		public static bool Allowed(bool direct, bool engineOn, bool optionsOpen, bool fancyUi, bool screenOpen, bool inputLocked,
			bool hudVisible, bool resultsActive, bool flowBusy, bool singlePlayer, bool dead,
			bool chatOpen, bool editingSign, bool editingChest, bool inputBlocked,
			bool inventoryOpen, bool talkingToNpc, bool npcChatShown)
			=> direct && engineOn && !optionsOpen && !fancyUi && !screenOpen && !inputLocked && hudVisible
				&& !resultsActive && !flowBusy && singlePlayer && !dead
				&& !chatOpen && !editingSign && !editingChest && !inputBlocked
				&& !inventoryOpen && !talkingToNpc && !npcChatShown;

		/// <summary>
		/// Whether a pad's Start may be forwarded to Terraria as the MapFull trigger that opens the pause menu (GamepadCapture.ForwardStart).
		/// Round 3: not while typing (chat, a sign, a chest name, Terraria's input block), the same four flags as <see cref="Allowed"/>.
		/// Pure for the same reason: tools/ui runs this expression and checks the caller feeds it.
		/// </summary>
		public static bool PauseStartForwarded(bool chatOpen, bool editingSign, bool editingChest, bool inputBlocked)
			=> !chatOpen && !editingSign && !editingChest && !inputBlocked;

		/// <summary>
		/// One tick: true when a new controller's fresh Start opens the select screen. fix-1225-t: a player's controller that dropped and is back
		/// is not a new one, so its Start pauses like before. <paramref name="seatPads"/>: the controller each port reads (MeleeMatchSetup.SeatPads);
		/// a port that had a controller before the new one came is a player's seat, and the controller it reads now is that player's.
		/// <paramref name="players"/> (bits): controllers known to be a player's by other facts (ControllerSlots.SeatedMask, a proven Steam copy).
		/// A port a new controller opened for itself is no seat yet: its Start still opens the screen.
		/// </summary>
		public bool Step(int connected, int start, bool screenOpen, bool allowed, bool focused, int[] seatPads = null, int players = 0)
		{
			int arrived = _sampled ? connected & ~_connected : 0;
			_pending |= arrived;
			_sampled = true;
			_connected = connected;
			_pending &= connected;
			int here = 0;
			for (int p = 0; seatPads != null && p < seatPads.Length; p++)
			{
				int pad = seatPads[p] >= 0 ? 1 << seatPads[p] & connected : 0;
				if (pad == 0)
					continue;
				here |= 1 << p;
				if ((_pending & pad) == 0) _seats |= 1 << p;
				else if ((_seats & 1 << p) != 0) _pending &= ~pad; // join-seat
			}
			_pending &= ~players; // join-players
			// a player's seat is empty and a controller comes with Start down: the ports have not said yet whether it is his, so that Start is held
			if (seatPads != null && (_seats & ~here) != 0) _held |= arrived;
			int pressed = start & ~_held;
			if ((pressed & ~_pending) != 0) pressed = 0;   // a player pauses in this very tick (Steam's copy of his controller may be the new one)
			// Unfocused, the pad reader hands over neutral buttons (MeleeGamepads.Read), so a Start still held proves nothing: until a
			// focused frame shows it released every Start counts as held, or the first focused frame would take it for a new press.
			_held = focused ? start : -1;
			if (screenOpen) _pending = 0;
			if (!focused || !allowed || (pressed & _pending) == 0) return false;
			_pending = 0;
			return true;
		}
	}

	/// <summary>
	/// Start -> pause menu (GamepadCapture.ForwardStart), round 3 (question 114): while typing nothing is forwarded, and once typing ends
	/// nothing is forwarded until a focused frame has shown every Start released, so a Start still held from while typing (the chat closed
	/// with it down) never opens the pause menu. The same idea as the join gate's held-Start bookkeeping; outside typing it forwards
	/// whatever is held, exactly as before. A Start pressed on the very first frame after typing is ignored (no release was observed
	/// yet): press it again. Unfocused frames hand over neutral buttons (MeleeGamepads.Read), so they never count as a release.
	/// </summary>
	public sealed class PauseStartGate
	{
		private bool _waitForRelease;
		public void Reset() => _waitForRelease = false;

		/// <summary>True when this frame's held Start may be handed to Terraria as MapFull.</summary>
		/// <param name="forwardable">false while typing (<see cref="ControllerJoinGate.PauseStartForwarded"/>)</param>
		/// <param name="startHeld">Start of any pad is down</param>
		/// <param name="focused">the window has the focus and the pad reader polled with it</param>
		public bool Step(bool forwardable, bool startHeld, bool focused)
		{
			if (!forwardable) { _waitForRelease = true; return false; }
			if (_waitForRelease && focused && !startHeld) _waitForRelease = false;
			return !_waitForRelease;
		}
	}
}
