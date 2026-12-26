// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// terrarian-p1 round 7 (Astra review 6, R6-1 and R6-2): whose controller is whose while P1 plays the Terrarian next to partners, by
	/// DEVICE (PadDeviceTracker's numbers), for every human player: the Terrarian on port 0 and each human partner. The Start links each
	/// player to the device he used on the character screen (MeleeGamepads.ConfirmableDevice). He keeps it while it is the same device,
	/// at whatever index it is now: a switch of reader re-keys it when the device can be told apart, and alt-tab or a stall keep it when
	/// the same controller is still there. That device is his alone: nobody else reads it, and Steam's copy of it is never offered to
	/// another player's LB + RB.
	///
	/// A player whose device is gone (unplugged, replaced by another, or not identifiable after a change) reads nothing. When he is the
	/// ONLY player without a controller, he links one again by holding LB + RB (<see cref="Gesture"/>, <see cref="HeldOn"/>) for <see cref="HoldTicks"/> ticks
	/// on a connected controller nobody holds; one controller only, counting Steam's copy of a controller as the same (<see cref="Copies"/>). When two or more
	/// players lost theirs, nobody can tell which controller is whose: no hold links anything, and the players pick their controllers
	/// again on the character screen (<see cref="Change.Several"/>). A player who started without a controller (P1 on the keyboard) never
	/// links one. The linking hold never reaches the game: that player reads nothing until both buttons are let go. Terraria-free and
	/// FNA-free.
	/// </summary>
	public sealed class PadLinks
	{
		public const int Ports = 4, HoldTicks = 30;
		/// <summary>A trigger pulled this far is held (ControllerSlots.PairTrigger).</summary>
		private const float TriggerHeld = 0.6f;
		public const GamepadButtons Gesture = GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder;

		/// <summary>What a tick changed, for the notice and the log.</summary>
		public enum Change
		{
			None,
			/// <summary>A player lost his controller and is the only one without: he may link one.</summary>
			Unlinked,
			/// <summary>A player just linked a controller with the hold.</summary>
			Linked,
			/// <summary>Two or more players have no controller: they pick them again on the character screen.</summary>
			Several,
		}

		private readonly long[] _device = new long[Ports];
		private readonly int[] _preferred = { -1, -1, -1, -1 };
		private readonly bool[] _plays = new bool[Ports], _withController = new bool[Ports], _muted = new bool[Ports];
		private long _holdDevice;
		private int _holdPort = -1, _holdTicks, _lost;

		/// <summary>
		/// The Start: each port's device (0: none, or not confirmable), the index it was on (read first while it holds that device),
		/// whether the port is a human player of this match, and whether he played with a controller. One device, one player: a device
		/// already linked to a lower port is not linked again (a Steam copy of P1's pad never drives a partner too).
		/// </summary>
		public void Confirm(long[] devices, int[] indices, bool[] plays, bool[] withController)
		{
			for (int p = 0; p < Ports; p++)
			{
				_plays[p] = plays != null && p < plays.Length && plays[p];
				_withController[p] = _plays[p] && withController != null && p < withController.Length && withController[p];
				long d = _plays[p] && devices != null && p < devices.Length ? devices[p] : 0;
				for (int q = 0; q < p; q++)
					if (d != 0 && _device[q] == d) // tp1-one-device
						d = 0;
				_device[p] = d;
				_preferred[p] = indices != null && p < indices.Length ? indices[p] : -1;
				_muted[p] = false;
			}
			_holdDevice = 0;
			_holdPort = -1;
			_holdTicks = 0;
			_lost = 0;
		}

		public void Forget() => Confirm(null, null, null, null);

		/// <summary>Ports that left the match (a partial rebuild closed them): their devices are free again.</summary>
		public void Drop(int portMask)
		{
			for (int p = 0; p < Ports; p++)
			{
				if ((portMask & (1 << p)) == 0)
					continue;
				_plays[p] = _withController[p] = _muted[p] = false;
				_device[p] = 0;
				_preferred[p] = -1;
			}
		}

		public bool Plays(int port) => port >= 0 && port < Ports && _plays[port];

		public long DeviceOf(int port) => port >= 0 && port < Ports ? _device[port] : 0;

		/// <summary>The indices <paramref name="device"/> is on (two with Steam's copy), as bits.</summary>
		public static int SlotsOf(IPadDeviceView view, long device)
		{
			int slots = 0;
			for (int i = 0; device != 0 && view != null && i < PadDeviceTracker.Slots; i++)
				if (view.DeviceAt(i) == device)
					slots |= 1 << i;
			return slots;
		}

		/// <summary>The index a port's device is on now: the one it was on at the Start or the link while it still holds it, else its lowest. -1: gone.</summary>
		public int IndexOf(int port, IPadDeviceView view)
		{
			int slots = SlotsOf(view, DeviceOf(port));
			if (slots == 0)
				return -1;
			int preferred = _preferred[port];
			if (preferred >= 0 && preferred < PadDeviceTracker.Slots && (slots & (1 << preferred)) != 0)
				return preferred;
			for (int i = 0; i < PadDeviceTracker.Slots; i++)
				if ((slots & (1 << i)) != 0)
					return i;
			return -1;
		}

		/// <summary>The index a port reads this tick: its device's, nothing while the linking hold is still held.</summary>
		public int ReadIndex(int port, IPadDeviceView view) => port >= 0 && port < Ports && _muted[port] ? -1 : IndexOf(port, view); // tp1-mute

		/// <summary>
		/// Steam Input's copy of a controller (Steam shows a second XInput pad that repeats a real one; the user has one): two indices whose
		/// identities name the same model, one Steam's virtual pad and the other not, holding exactly the same buttons this tick. Only a
		/// sign, never a merge (Astra review 7, R7-3: the same model does not prove the same controller): a copy of a taken controller is
		/// never offered to the LB + RB hold, and two free copies holding together are one controller, the lower index. Two people each
		/// holding the same buttons tick after tick on two pads of one model, one through Steam, would be taken for a copy (they then link
		/// nothing, or the lower index).
		/// </summary>
		public static bool Copies(IPadDeviceView view, GamepadButtons[] held, int a, int b)
		{
			if (view == null || held == null || a == b || a < 0 || b < 0 || a >= held.Length || b >= held.Length)
				return false;
			PadIdentity ia = view.IdentityAt(a), ib = view.IdentityAt(b);
			return ia.Known && ib.Known && ia.RealKey == ib.RealKey && ia.IsSteamVirtual != ib.IsSteamVirtual && held[a] == held[b];
		}

		/// <summary>
		/// The buttons a controller holds, for the hold. A controller with a saved mapping shows its own (the mapping has no LB). A GameCube
		/// controller (<paramref name="gameCube"/>: by its identity, whatever letters the options show) has no LB, and a joystick only its
		/// mapping can read shows none: their L and R, the triggers, count as LB and RB, and what arrives as RB (Z, the grab) does not. Every
		/// other controller: its buttons, the triggers never.
		/// </summary>
		internal static GamepadButtons HeldOn(in GamepadSample pad, bool gameCube)
		{
			GamepadSample own = pad.Unmapped();
			GamepadButtons held = own.Buttons;
			if (own.ActionMapped || gameCube) // tp1-relink-mapped
			{
				held &= ~Gesture; // tp1-relink-z
				if (own.LeftTriggerSwitch || own.LeftTrigger >= TriggerHeld)
					held |= GamepadButtons.LeftShoulder;
				if (own.RightTriggerSwitch || own.RightTrigger >= TriggerHeld)
					held |= GamepadButtons.RightShoulder;
			}
			return held;
		}

		/// <summary>Every index of a linked device, as bits: nobody else reads them.</summary>
		public int TakenSlots(IPadDeviceView view)
		{
			int taken = 0;
			for (int p = 0; p < Ports; p++)
				taken |= SlotsOf(view, _device[p]);
			return taken;
		}

		/// <summary>The players who played with a controller and have none now, as bits.</summary>
		public int LostPorts(IPadDeviceView view)
		{
			int lost = 0;
			for (int p = 0; p < Ports; p++)
				if (_withController[p] && IndexOf(p, view) < 0) // tp1-relink-keyboard
					lost |= 1 << p;
			return lost;
		}

		/// <summary>
		/// Once per tick while the match runs: the explicit link of the one player without a controller, the change for the notice
		/// (<paramref name="port"/>: whose), and the end of a linking hold. <paramref name="held"/>: <see cref="HeldOn"/> of every controller.
		/// </summary>
		public Change Step(IPadDeviceView view, GamepadButtons[] held, out int port)
		{
			port = -1;
			Change change = Change.None;
			int lost = LostPorts(view);
			if (lost != 0 && (lost & (lost - 1)) == 0) // tp1-relink-one
			{
				int who = 0;
				while ((lost & (1 << who)) == 0)
					who++;
				int taken = TakenSlots(view);
				long candidate = 0;
				int heldAt = -1, devices = 0, holding = 0;
				for (int i = 0; i < PadDeviceTracker.Slots; i++)
				{
					long d = view?.DeviceAt(i) ?? 0;
					if (d == 0 || (taken & (1 << i)) != 0 // tp1-relink-partner
						|| held == null || i >= held.Length || (held[i] & Gesture) != Gesture)
						continue;
					bool copy = false;
					for (int j = 0; j < PadDeviceTracker.Slots; j++)
						if (((taken | holding) & (1 << j)) != 0 && Copies(view, held, i, j)) // tp1-copy
							copy = true;   // Steam's copy of a taken controller (P1 using his hotbar), or of a controller already counted
					holding |= 1 << i;
					if (copy || d == candidate)
						continue;
					devices++;
					candidate = d;
					heldAt = i;
				}
				if (devices != 1)
					candidate = 0;
				if (candidate == 0 || candidate != _holdDevice || who != _holdPort)
				{
					_holdDevice = candidate;
					_holdPort = who;
					_holdTicks = 0;
				}
				if (candidate != 0 && ++_holdTicks >= HoldTicks) // tp1-relink-hold
				{
					_device[who] = candidate;
					_preferred[who] = heldAt;
					_muted[who] = true;
					_holdDevice = 0;
					_holdPort = -1;
					_holdTicks = 0;
					lost &= ~(1 << who);
					change = Change.Linked;
					port = who;
				}
			}
			else
			{
				_holdDevice = 0;
				_holdPort = -1;
				_holdTicks = 0;
			}
			int fresh = lost & ~_lost;
			if (change == Change.None && fresh != 0)
			{
				if ((lost & (lost - 1)) != 0)
					change = Change.Several;
				else
				{
					change = Change.Unlinked;
					port = 0;
					while ((fresh & (1 << port)) == 0)
						port++;
				}
			}
			_lost = lost;
			// The linking hold ends when both buttons are let go on every index of that controller.
			for (int p = 0; p < Ports; p++)
			{
				if (!_muted[p])
					continue;
				int slots = SlotsOf(view, _device[p]);
				bool holding = false;
				for (int i = 0; i < PadDeviceTracker.Slots; i++)
					if ((slots & (1 << i)) != 0 && held != null && i < held.Length && (held[i] & Gesture) != 0)
						holding = true;
				if (!holding)
					_muted[p] = false;
			}
			return change;
		}
	}

	/// <summary>
	/// terrarian-p1: whose controller is whose while P1 plays the Terrarian next to engine partners (P2-P4 on their own controllers).
	/// Terraria-free (the synthetic tests compile it as-is).
	///
	/// The problem (Astra reviews 2 and 3, controls): the partners' controllers are read by the mod itself (LocalPads, the mod's own
	/// numbering: XInput user indices, or FNA's when only SDL sees the controllers), and Terraria's own gamepad input
	/// (PlayerInput.GamePadInput) takes the FIRST connected controller in FNA's order, which can differ from the mod's. Capturing every
	/// controller (as for a fighter) takes P1's own controller away from the Terrarian; capturing none lets a partner's, or any other
	/// connected controller, drive the Terrarian; telling P1's controller apart in FNA's order by what it shows is a guess (review 3).
	///
	/// So Terraria is never shown a controller it has to be trusted to pick: while the filter is active, its index 0 is P1's controller
	/// AS THE MOD READ IT this tick (the device linked for P1, <see cref="PadLinks"/>: never a bare index), turned
	/// into Terraria's view exactly the way FNA's own GamePad.GetState(PlayerIndex) does (<see cref="ToVanilla"/>), and every other index
	/// is disconnected. P1 with the keyboard alone, or P1's controller gone: Terraria sees no controller. The partners never read P1's
	/// controller (LocalPads).
	/// </summary>
	public static class TerrarianPads
	{
		/// <summary>Terraria's gamepad input is limited to P1's controller: in a world, P1 is the Terrarian and engine partners play.</summary>
		public static bool FilterActive(bool inWorld, bool terrarianSelected, bool partnersPlay)
			=> inWorld && terrarianSelected && partnersPlay; // tp1-filter

		/// <summary>What Terraria's GetState of one FNA index answers.</summary>
		public enum VanillaSource
		{
			/// <summary>The controller itself (no filter: everything as before).</summary>
			Real,
			/// <summary>P1's controller as the mod read it (the filter's index 0, when P1 holds a connected controller).</summary>
			P1,
			/// <summary>Disconnected.</summary>
			None,
		}

		/// <summary>
		/// The filter: index 0 is P1's own controller, read by the mod (<paramref name="p1Pad"/> its index in the mod's numbering, -1 for
		/// none); every other index, and index 0 when P1 has no connected controller, is disconnected. Never a guess about FNA's order.
		/// </summary>
		public static VanillaSource SourceOf(int fnaIndex, bool filterActive, int p1Pad, bool p1Connected)
		{
			if (!filterActive)
				return VanillaSource.Real;
			return fnaIndex == 0 && p1Pad >= 0 && p1Connected ? VanillaSource.P1 : VanillaSource.None; // tp1-vanilla
		}

		/// <summary>
		/// Without the filter installed (its IL edit did not apply), the only safe choice while it is needed is to keep every
		/// controller away from Terraria (the Terrarian then plays with keyboard and mouse): Terraria would take the first connected one.
		/// </summary>
		public static bool BlockAllVanillaPads(bool filterActive, bool filterInstalled) => filterActive && !filterInstalled; // tp1-fallback

		/// <summary>
		/// GamepadCapture.ShouldCapture, as a rule: true = Terraria reads no controller this tick. The fallback above is decided FIRST,
		/// before every exception that hands the controllers back to Terraria (its options window, a fancy UI, Direct Controller Input off,
		/// the mod's reader seeing none): without the filter a partner's controller would drive P1 or P1's menus there too (Astra reviews
		/// 3, H2, and 4, R4-2). Keyboard and mouse still work.
		/// </summary>
		public static bool ShouldCapture(bool dedServ, bool gameMenu, bool optionsOpen, bool fancyUi, bool direct, bool anyConnected, int holds,
			bool matchActive, bool filterActive, bool filterInstalled)
		{
			if (dedServ || gameMenu)
				return false;
			// Before "no controller": that is the MOD's reader, and FNA may still see one (a controller in SDL's grace window, a failed
			// read). Without the filter, Terraria must not read any while partners play (Astra review 4, R4-2).
			if (BlockAllVanillaPads(filterActive, filterInstalled)) // tp1-fallback-first
				return true;
			if (!anyConnected || optionsOpen || fancyUi || !direct)
				return false;
			return holds > 0 || matchActive;
		}

		/// <summary>A captured tick hands any controller's Start to Terraria's pause (MapFull), except inside its options window or a fancy UI.</summary>
		public static bool ForwardsStart(bool optionsOpen, bool fancyUi) => !optionsOpen && !fancyUi;

		/// <summary>
		/// The controller engine slot 0's player holds this tick, which a partner may never read: the fighter's own read when slot 0
		/// is a fighter; the Terrarian's linked device (LocalPads.TerrarianPad) when slot 0 was taken out for him. Never the last
		/// controller a fighter read before it left (it may belong to a partner by now).
		/// </summary>
		public static int Slot0Pad(bool slot0Detached, int fighterRead, int p1Assigned) => slot0Detached ? p1Assigned : fighterRead; // tp1-pad

		/// <summary>A partner's controller: the one assigned to its port, unless slot 0's player holds that one.</summary>
		public static int PartnerPad(int assigned, int slot0Pad) => assigned >= 0 && assigned == slot0Pad ? -1 : assigned;

		// ---------------------------------------------------------------- Terraria's view of one controller (FNA's own processing)

		/// <summary>FNA's GamePad.LeftDeadZone (7849 / 32768), RightDeadZone (8689 / 32768) and TriggerThreshold (30 / 255), read from the
		/// IL of the installed FNA.dll (GamePadThumbSticks.ApplyDeadZone, GamePadTriggers' dead-zone constructor, GamePadState's constructor).</summary>
		public const float LeftDeadZone = 7849f / 32768f, RightDeadZone = 8689f / 32768f, TriggerThreshold = 30f / 255f;

		/// <summary>FNA's GamePad.ExcludeAxisDeadZone: inside the dead zone 0, outside it moved in by the dead zone and rescaled to 0..1.</summary>
		public static float ExcludeAxisDeadZone(float value, float deadZone)
		{
			if (value < -deadZone)
				value += deadZone;
			else if (value > deadZone)
				value -= deadZone;
			else
				return 0f;
			return value / (1f - deadZone);
		}

		/// <summary>What FNA's GamePad.GetState(PlayerIndex) (GamePadDeadZone.IndependentAxes) makes of one raw read.</summary>
		public readonly struct VanillaView
		{
			public readonly float LeftX, LeftY, RightX, RightY, LeftTrigger, RightTrigger;

			/// <summary>XNA's Buttons bits (the same values as XInput's, D-pad included); GamePadState's constructor adds the trigger and
			/// stick buttons from the values above, as FNA's own read does.</summary>
			public readonly int Buttons;

			public readonly bool DPadUp, DPadDown, DPadLeft, DPadRight;

			public VanillaView(float lx, float ly, float rx, float ry, float lt, float rt, int buttons)
			{
				LeftX = lx;
				LeftY = ly;
				RightX = rx;
				RightY = ry;
				LeftTrigger = lt;
				RightTrigger = rt;
				Buttons = buttons;
				DPadUp = (buttons & (int)GamepadButtons.DPadUp) != 0;
				DPadDown = (buttons & (int)GamepadButtons.DPadDown) != 0;
				DPadLeft = (buttons & (int)GamepadButtons.DPadLeft) != 0;
				DPadRight = (buttons & (int)GamepadButtons.DPadRight) != 0;
			}
		}

		/// <summary>
		/// One raw read of the mod (no dead zone, -1..1 with +Y up, triggers 0..1: GamepadSample) as Terraria's GetState would have it:
		/// each stick axis through the IndependentAxes dead zone, then clamped to -1..1 (ApplySquareClamp); each trigger through its dead
		/// zone, then clamped to 0..1; the buttons with their XInput bits, which are XNA's. A disconnected read gives a disconnected view.
		/// </summary>
		public static VanillaView ToVanilla(in GamepadSample s)
			=> new(Math.Clamp(ExcludeAxisDeadZone(s.LeftX, LeftDeadZone), -1f, 1f), Math.Clamp(ExcludeAxisDeadZone(s.LeftY, LeftDeadZone), -1f, 1f),
				Math.Clamp(ExcludeAxisDeadZone(s.RightX, RightDeadZone), -1f, 1f), Math.Clamp(ExcludeAxisDeadZone(s.RightY, RightDeadZone), -1f, 1f),
				Math.Clamp(ExcludeAxisDeadZone(s.LeftTrigger, TriggerThreshold), 0f, 1f), Math.Clamp(ExcludeAxisDeadZone(s.RightTrigger, TriggerThreshold), 0f, 1f),
				(int)s.Buttons);
	}
}
