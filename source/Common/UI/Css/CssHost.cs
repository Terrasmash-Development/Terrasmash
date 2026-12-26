// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>The keyboard and mouse of one frame, as the game read them (Terraria-free).</summary>
	public struct CssRawInput
	{
		/// <summary>The game window has the focus (Main.hasFocus) and the chat is not being typed in.</summary>
		public bool Focus;

		/// <summary>Arrows or WASD.</summary>
		public bool Left, Right, Up, Down;

		/// <summary>X or Space (A).</summary>
		public bool KeyConfirm;

		/// <summary>Z or Backspace (B).</summary>
		public bool KeyCancel;

		public bool KeyEnter, KeyEscape;

		/// <summary>E and Q: the pad's X and Y (next / previous costume) for a player without a controller.</summary>
		public bool KeyColorNext, KeyColorPrev;

		public bool MouseLeft, MouseRight;

		/// <summary>The mouse in backbuffer pixels.</summary>
		public int MouseX, MouseY;

		/// <summary>br-music-font: the wheel's running value (Mouse.ScrollWheelValue, 120 per notch); the Boss Rush menu takes the difference.</summary>
		public int MouseWheel;
	}

	/// <summary>
	/// Everything the select screen does per frame between the devices and <see cref="CssSession"/>, without Terraria:
	/// which controller is whose hand (the fighters' own rule), joining, the keyboard / mouse latches, and the release
	/// guard after Start or BACK. CssSystem feeds it the keyboard and mouse and performs the game-side effects; the fire
	/// tests drive it with fake controllers, keys and mouse, opening and closing the screen.
	///
	/// Controllers come from MeleeGamepads (focus-aware: neutral without the window's focus), polled every frame with two
	/// keys no game tick reaches (the world's tick stands still while the screen pauses it). The hands follow
	/// MeleeMatchSetup.ResolveLocalPad (port 0; with a setup this screen built itself, the same call with no setup, as the
	/// fighter does) and IMeleeMatchSetup.PadOf (ports 1..3), plus the controller a door had before it turned CPU or NA.
	///
	/// The release guard (verification B1 / M1 / M3): after the session finishes (Start or BACK) the screen stays up and
	/// the world stays paused until every button and key that could have closed it is let go, however long that takes (review
	/// g9 R1 finding 3: the 5 s limit used to hand a button still held to the fighter). So the Start that begins the match
	/// never reaches Terraria as the pause menu's button, Enter never opens the chat, and a held A never becomes the fighter's
	/// first attack.
	/// </summary>
	public sealed class CssHost
	{
		/// <summary>NOT a time limit any more (review g9 R1 finding 3): the guards wait for the release with focus, however long.
		/// Kept for code that names it.</summary>
		public const int MaxReleaseWaitFrames = 300;

		/// <summary>The keyboard or mouse counts as "in use" for this many frames after its last use.</summary>
		public const int KeyboardRecentFrames = 600;

		/// <summary>Poll keys for MeleeGamepads.Poll (alternated, so every frame reads afresh).</summary>
		public const ulong PollKeyBase = ulong.MaxValue - 8;

		private ulong _pollFlip;
		private long _readSeen;
		private int _frame;
		private int _keyboardFrame = int.MinValue / 2;
		private int[] _hands = { -1, -1, -1, -1 };
		private readonly int[] _sticky = { -1, -1, -1, -1 };
		private readonly int[] _handPrev = { -1, -1, -1, -1 };
		private readonly PadButton[] _freePrev = new PadButton[MeleeGamepads.MaxPads];
		private int _freeMask, _freeMaskPrev;
		/// <summary>R01: the connected controllers of the last frame: a controller plugged in while the screen is up joins by itself.</summary>
		private int _connectedPrev;
		private CssEnterLatch _enter, _click;
		private bool _enterBlocked, _clickBlocked;
		private int _mouseX, _mouseY;
		private bool _mouseKnown;
		private int _closingFrames;
		/// <summary>fix-1225-ee: each door's fighter cell and own costume at the last Start, for a screen opened again without a plan (the way through the main menu).</summary>
		private readonly int[] _startCell = { -1, -1, -1, -1 };
		private readonly int[] _startCostume = new int[4];
		/// <summary>int-1225-b: the controllers that asked for a door (A, Start or LB + RB) since they are connected, on this screen or an earlier one of this world.</summary>
		private int _asked;

		public CssSession Session { get; private set; }
		public bool TerrarianPvp;
		public IMeleeMatchSetup Setup { get; private set; }
		public bool SetupIsLocal { get; private set; }

		/// <summary>The 16:9 view of this frame (for the mouse).</summary>
		public CssView View;

		/// <summary>The controller layout (EngineConfig).</summary>
		public ButtonMap Map = ButtonMap.Default;

		/// <summary>menu-ab: the map of one controller (its own printed letters). Null: <see cref="Map"/> for every one.</summary>
		public Func<int, ButtonMap> PadMap;

		private ButtonMap MapOf(int pad) => pad >= 0 && PadMap != null ? PadMap(pad) : Map;

		/// <summary>The controller index port 0 prefers (MeleeControls.PreferredControllerIndex).</summary>
		public int PreferredPad;

		/// <summary>
		/// controllers-screen: the Controllers screen's slots, when the player set them (<see cref="SlotsVersion"/> above 0). A free controller's
		/// A, Start or LB + RB then asks them for the lowest free slot (ControllerSlotsSystem.CssJoin: a proven Steam copy of a player's controller is
		/// refused there), and the door of that slot opens when the setup follows it (<see cref="SyncDoors"/>); nothing joins by being plugged in.
		/// Null (the tests of the screen's own rule): the door rule below, as before.
		/// </summary>
		public SlotJoinHook SlotJoin;

		/// <summary>
		/// The slots' answer to controller <paramref name="pad"/>'s request (ControllerSlots.TryJoinDoor): <paramref name="cpuDoors"/> the CPU doors
		/// (bits), <paramref name="hands"/> the controller of each HUMAN door's hand (-1: none), <paramref name="slot"/> the slot it holds after it.
		/// </summary>
		public delegate ControllerSlots.JoinResult SlotJoinHook(int pad, int cpuDoors, int[] hands, out int slot);

		/// <summary>
		/// Round 2 (Sol S2): the join of a controller that is PRESENT but does not play (an SDL pad beside XInput's list, an SDL pad nobody assigned once
		/// the slots are in charge): its A, Start or LB + RB asks for the lowest free slot, a waiting one included (ControllerSlotsSystem.CssJoinUnassigned).
		/// Its buttons move no hand and control nothing else (<see cref="UnassignedJoins"/>). Null (the tests of the screen's own rule): they cannot join here.
		/// </summary>
		public SlotJoinHook SlotJoinUnassigned;

		private readonly UnassignedJoins _unassigned = new();
		private readonly PadButton[] _unHeld = new PadButton[UnassignedJoins.Pads];
		private readonly bool[] _unPair = new bool[UnassignedJoins.Pads];
		private readonly JoinEcho _echo = new();
		private readonly CssInput.FreePadJoin[] _freeAction = new CssInput.FreePadJoin[MeleeGamepads.MaxPads];

		/// <summary>controllers-screen: the slots' version while they are in charge, 0 otherwise (MeleeMatchSetup.Slots.Version). Null: 0.</summary>
		public Func<long> SlotsVersion;

		private long _slotsSeen;
		private readonly bool[] _pairPrev = new bool[MeleeGamepads.MaxPads];

		private bool SlotsInCharge => (SlotsVersion?.Invoke() ?? 0) != 0;

		/// <summary>controllers-screen: frames P1's hand stays shown after the keyboard moved it (the mouse hand's own rest, 4 s).</summary>
		public const int KeyboardHandFrames = 240;

		/// <summary>The keyboard (arrows, confirm, back) was used on this screen within <see cref="KeyboardHandFrames"/>.</summary>
		public bool KeyboardMovedRecently => IsOpen && _frame - _keyboardFrame <= KeyboardHandFrames;

		/// <summary>Up (open or closing): the world must stay paused.</summary>
		public bool IsOpen { get; private set; }

		/// <summary>The session finished; waiting for the buttons to be released.</summary>
		public bool Closing { get; private set; }

		public bool StartedThisFrame { get; private set; }
		public bool BackThisFrame { get; private set; }
		public bool ClosedThisFrame { get; private set; }

		/// <summary>The session's events of this frame plus the joins (for sounds and logs).</summary>
		public readonly List<CssEvent> Events = new();

		public Action<string> Log;

		/// <summary>
		/// The keyboard drives port 0's fighter. The select screen still reads the keyboard and the mouse either way.
		/// While this is false, a recent keyboard does not share port 0's hand (no split that would leave P1 on the keyboard).
		/// Left true when the page has not been applied, so a driver that does not know the option keeps today's split.
		/// </summary>
		public bool KeyboardDrivesFighter = true;

		public int[] Hands => (int[])_hands.Clone();
		public int FreeMask => _freeMask;

		// ---------------------------------------------------------------- open

		/// <summary>
		/// Opens on these ports. <paramref name="cells"/> is each port's fighter cell (-1: none). Everything held right now
		/// (a pad's Start, the Enter that sent /meleecss, the mouse button) counts as held, not as a press.
		/// <paramref name="resume"/>: the plan of the Start the stage select went back from; its costumes and team battle come
		/// back with the cells (CssSession.RestoreFromPlan; verification B.1).
		/// </summary>
		public void Open(IMeleeMatchSetup setup, bool setupIsLocal, int[] cells, TerrasmashMode rules, in CssRawInput raw, TerrasmashMatchPlan resume = null)
		{
			Setup = setup;
			SetupIsLocal = setupIsLocal;
			Events.Clear();
			StartedThisFrame = BackThisFrame = ClosedThisFrame = false;
			Closing = false;
			IsOpen = true;
			_frame = 0;
			_keyboardFrame = int.MinValue / 2;
			Array.Fill(_sticky, -1);
			_readSeen = MeleeGamepads.Reads;   // the screen opens on a read of its own
			Poll();
			(setup as MeleeMatchSetup)?.ScreenOpened();
			ResolveHands();
			// HumanPads: with "Direct Controller Input" off P2-P4 cannot join (CssSession.HumanPads says why).
			var s = new CssSession { TerrarianPvp = TerrarianPvp, CpuSupported = setup?.CpuSupported ?? false, Rules = rules, HumanPads = MeleeControls.DirectOption, TerrasmashCpus = TerrasmashSystem.CpuEnemiesOption };   // cpu-focus: the option as the screen opens
			PortBinding[] ports = setup?.Ports ?? new PortBinding[4];
			for (int i = 0; i < CssSession.PortCount; i++)
			{
				int cell = cells != null && i < cells.Length ? cells[i] : -1;
				s.InitPort(i, ports[i].Kind, _hands[i], _hands[i] >= 0, cell, cell >= 0 && cell == _startCell[i] ? _startCostume[i] : 0); // h4-costume
			}
			s.RestoreFromPlan(resume);
			Session = s;
			// Enter and the left button held at the opening (the Enter that sent /meleecss, a click) mean nothing until
			// they are released once, whatever the focus or the chat say in between (verification M3).
			_enter = default;
			_click = default;
			_enterBlocked = raw.KeyEnter;
			_clickBlocked = raw.MouseLeft;
			_mouseX = raw.MouseX;
			_mouseY = raw.MouseY;
			_mouseKnown = true;
			// Prime every hand with what its controller (and port 0's keyboard) holds now.
			CssPadFrame[] frames = BuildFrames(raw, out _);
			for (int i = 0; i < 4; i++)
			{
				s.PrimeHeld(i, frames[i].Held, frames[i].PadHeld);
				_handPrev[i] = _hands[i];
			}
			_freeMaskPrev = _freeMask;
			_connectedPrev = MeleeGamepads.ConnectedMask;
			for (int k = 0; k < _freePrev.Length; k++)
			{
				_freePrev[k] = HeldStartOrA(k);
				_pairPrev[k] = MeleeGamepads.IsConnected(k) && ControllerSlots.HoldsPair(MeleeGamepads.Get(k));
			}
			_slotsSeen = SlotsVersion?.Invoke() ?? 0;
			LookAtPresent();
			_echo.Reset();
			_unassigned.Prime(MeleeGamepads.PresentMask, _unHeld, _unPair);
			s.Open();
			Events.AddRange(s.Events);
			// The opening mode's port rule (Terrasmash closes P2-P4) reaches the setup like any later change.
			HandleSetupEvents(s.Events);
		}

		// ---------------------------------------------------------------- one frame

		public void Frame(in CssRawInput raw)
		{
			Events.Clear();
			StartedThisFrame = BackThisFrame = ClosedThisFrame = false;
			if (!IsOpen)
				return;
			_frame++;
			Poll();
			if (Closing)
			{
				// Without the window's focus the controllers read neutral and the keys are unknown: that is not "released".
				// Wait for the focus to come back (the cap does not run meanwhile), or a Start still held then would reach
				// Terraria as a fresh press (verification N-7).
				if (!raw.Focus || !MeleeGamepads.LastPollFocused)
					return;
				_closingFrames++;
				if (!AnyHeld(raw))
				{
					Closing = false;
					IsOpen = false;
					ClosedThisFrame = true;
					(Setup as MeleeMatchSetup)?.ScreenClosed(FriendsPads());
					Log?.Invoke($"closed after {_closingFrames} frame(s) waiting for the buttons to be released");
				}
				return;
			}
			CssSession s = Session;

			// R01: the world is paused while the screen is up, so the setup's own Refresh (WidescreenSystem) does not run: a
			// controller that comes back on another index returns to the port that lost it here (rules 1-2 only; the screen
			// opens its doors itself, JoinFreePads).
			(Setup as MeleeMatchSetup)?.Refresh(MeleeGamepads.ConnectedMask, openPorts: false);
			SyncDoors();
			ResolveHands();
			ApplyHands();
			JoinFreePads();

			CssPadFrame[] frames = BuildFrames(raw, out bool keyboardActive);
			if (keyboardActive)
				_keyboardFrame = _frame;
			for (int i = 0; i < 4; i++)
			{
				if (_hands[i] != _handPrev[i] && _hands[i] >= 0)
					s.PrimeHeld(i, frames[i].Held, frames[i].PadHeld);
				_handPrev[i] = _hands[i];
			}
			bool keyboardRecent = _frame - _keyboardFrame <= KeyboardRecentFrames;
			// g76: keyboard fighter controls off -> the keyboard does not co-own port 0's hand. On -> the same line as before.
			frames[0].Shared = keyboardRecent && KeyboardDrivesFighter && _hands[0] >= 0 && s.HumansMayJoin && SplitAllowed(_hands[0]);
			s.SharedJoinable = frames[0].Shared;
			s.JoinablePads = s.HumansMayJoin ? CountBits(_freeMask) : 0;

			s.Step(frames);
			Events.AddRange(s.Events);
			HandleSetupEvents(s.Events);
			if (s.Finished)
			{
				if (s.Started)
				{
					HandP1HisPad(s);
					foreach (CssPort p in s.Ports)
					{
						_startCell[p.Index] = p.HasFighter ? p.Cell : -1;
						_startCostume[p.Index] = p.OwnCostume;
					}
				}
				StartedThisFrame = s.Started;
				BackThisFrame = !s.Started;
				Closing = true;
				_closingFrames = 0;
			}
		}

		/// <summary>
		/// fix-1225-aa: at the start, before the match plan is made of the session: a P1 who never had a controller, with one plugged in that is
		/// nobody else's (MeleeMatchSetup.IndexForPort0), takes it as his hand and his controller of the match.
		/// </summary>
		private void HandP1HisPad(CssSession s)
		{
			if (SetupIsLocal || Setup is not MeleeMatchSetup { PlugWaits: true } mine || s.Ports[0].Kind != PortKind.Human)
				return;
			mine.ScreenClosed(FriendsPads()); // start-friends
			int k = MeleeMatchSetup.ResolveLocalPad(Setup, PreferredPad);
			if (k >= 0)
				s.SetHand(0, k); // start-p1-pad
		}

		/// <summary>The controllers that are somebody else's than P1's: the ones that asked for a door, and the hands of P2-P4's doors (an NA or CPU door's too).</summary>
		private int FriendsPads()
		{
			int pads = _asked;
			for (int d = 1; d < _hands.Length; d++)
				if (_hands[d] >= 0)
					pads |= 1 << _hands[d];
			return pads;
		}

		/// <summary>Escape (Terraria's inventory key, from the keyboard): BACK. True = handled (Terraria must not toggle).</summary>
		public bool Escape()
		{
			if (!IsOpen)
				return false;
			if (Closing)
				return true;
			Events.Clear();
			Session.Events.Clear();
			Session.Leave(0);
			Events.AddRange(Session.Events);
			StartedThisFrame = false;
			BackThisFrame = true;
			Closing = true;
			_closingFrames = 0;
			return true;
		}

		/// <summary>World exit or unload: drop everything.</summary>
		public void Reset()
		{
			(Setup as MeleeMatchSetup)?.ScreenClosed();
			Array.Fill(_startCell, -1);
			_asked = 0;
			IsOpen = false;
			Closing = false;
			Session = null;
			Setup = null;
		}

		// ---------------------------------------------------------------- controllers

		/// <summary>
		/// One read a frame: when somebody else read since the screen last looked (GamepadCapture does every frame), those samples serve the screen
		/// too, so a short press they saw is not lost in a second read. Nobody else read: the screen reads by itself.
		/// </summary>
		private void Poll()
		{
			if (MeleeGamepads.Reads == _readSeen) // css-same-read
			{
				_pollFlip ^= 1;
				MeleeGamepads.Poll(PollKeyBase + _pollFlip);
			}
			_readSeen = MeleeGamepads.Reads;
		}

		private void ResolveHands()
		{
			var padOf = new int[4];
			for (int p = 0; p < 4; p++)
				padOf[p] = Setup?.PadOf(p) ?? -1;
			int local = MeleeMatchSetup.ResolveLocalPad(SetupIsLocal ? null : Setup, PreferredPad);
			_hands = CssInput.Hands(padOf, local, MeleeGamepads.ConnectedMask, out _freeMask, _sticky);
		}

		private void ApplyHands()
		{
			if (Session == null)
				return;
			for (int i = 0; i < 4; i++)
			{
				Session.SetHand(i, _hands[i]);
				int k = i > 0 && _hands[i] < 0 && SlotsInCharge ? MeleeMatchSetup.Slots?.IndexOf(i) ?? -1 : -1;
				Session.Ports[i].PadWaiting = k >= 0 && (_freeMask & (1 << k)) != 0;
			}
		}

		private PadButton HeldStartOrA(int k)
		{
			if (!MeleeGamepads.IsConnected(k))
				return PadButton.None;
			MeleePad raw = GamepadMapping.ToMeleePad(MeleeGamepads.Get(k).Unmapped(), MapOf(k));
			return raw.Buttons & (PadButton.A | PadButton.Start);
		}

		private PadButton HeldAll(int k)
		{
			if (!MeleeGamepads.IsConnected(k))
				return PadButton.None;
			MeleePad raw = GamepadMapping.ToMeleePad(MeleeGamepads.Get(k).Unmapped(), MapOf(k));
			return raw.Buttons & (PadButton.A | PadButton.B | PadButton.X | PadButton.Y | PadButton.Start);
		}

		/// <summary>
		/// A free controller joins with A or Start: its own door if that is NA, else the lowest NA door. A controller that
		/// has just become free (its door turned CPU or NA) does not join with the button still held from that press.
		/// R01: a controller PLUGGED IN while the screen is up (connected now, not on the last frame) joins by itself, the way
		/// a controller connected at the world entry gets its port (MeleeMatchSetup's constructor); before, it had no hand
		/// and nothing on the screen until A or Start. Not while P1 never had a controller (MeleeMatchSetup.PlugWaits).
		/// </summary>
		private void JoinFreePads()
		{
			CssSession s = Session;
			int connected = MeleeGamepads.ConnectedMask;
			int plugged = connected & ~_connectedPrev;
			_connectedPrev = connected;
			_asked &= connected;
			bool slots = SlotJoin != null && SlotsInCharge && s.HumansMayJoin;
			int edges = LookAtPresent();
			int asks = _unassigned.Step(MeleeGamepads.PresentMask, MeleeGamepads.ConnectedMask, _unHeld, _unPair); // css-unassigned
			for (int k = 0; k < _freePrev.Length; k++)
			{
				bool free = (_freeMask & (1 << k)) != 0;
				PadButton held = free ? HeldStartOrA(k) : PadButton.None;
				bool newlyFree = free && (_freeMaskPrev & (1 << k)) == 0;
				_freeAction[k] = CssInput.FreePadAction(free, held, _freePrev[k], newlyFree, (plugged & (1 << k)) != 0, s.MultiplayerAllowed);
				_freePrev[k] = held;
				bool pair = free && MeleeGamepads.IsConnected(k) && ControllerSlots.HoldsPair(MeleeGamepads.Get(k));
				bool pairPressed = pair && !_pairPrev[k] && !newlyFree;
				_pairPrev[k] = pair;
				if (pairPressed)
					_freeAction[k] = CssInput.FreePadJoin.Pressed; // css-pair: LB + RB asks like A, also with the automatic slots
				if (_freeAction[k] == CssInput.FreePadJoin.Pressed)
				{
					asks |= 1 << k;
					_freeAction[k] = CssInput.FreePadJoin.None;
				}
			}
			int playing = 0;
			foreach (int k in _hands)
				if (k >= 0)
					playing |= 1 << k;
			asks = _echo.Step(MeleeGamepads.Devices, edges, asks, playing); // css-echo
			for (int k = 0; k < _freePrev.Length; k++)
			{
				if ((_freeMask & (1 << k)) == 0)
					continue;
				CssInput.FreePadJoin action = (asks & (1 << k)) != 0 ? CssInput.FreePadJoin.Pressed : _freeAction[k];
				asks &= ~(1 << k);
				if (action == CssInput.FreePadJoin.Pressed)
					_asked |= 1 << k; // pad-asked
				if (slots)
				{
					// controllers-screen: the slots decide (A, Start or LB + RB on this free controller asks for the lowest free slot)
					if (action == CssInput.FreePadJoin.Pressed)
						AskSlots(s, k, SlotJoin); // slots-join
					continue; // slots-noplug
				}
				if (action == CssInput.FreePadJoin.None)
					continue;
				// fix-1225-aa: with a P1 who never had a controller a plugged one may be his own: it asks for a door with a button.
				if (action == CssInput.FreePadJoin.Plugged && !SetupIsLocal && Setup is MeleeMatchSetup { PlugWaits: true })
					continue; // css-plug-waits
				if (!s.MultiplayerAllowed)
				{
					// Terrasmash is one player per PC: a free controller's press only shows the notice.
					s.Say(TerrasmashModes.OnePlayerNotice);
					continue;
				}
				int door = s.DoorForFreePad(k);
				if (door < 0)
				{
					if (action == CssInput.FreePadJoin.Pressed)
						Refuse(s, k, CssSession.NoDoorNotice);
					continue;
				}
				OpenDoor(s, door, k, byPlayer: action == CssInput.FreePadJoin.Pressed);   // a plug-in alone opens the door, it does not make it used
			}
			JoinUnassigned(s, asks & ~connected);
			_freeMaskPrev = _freeMask;
		}

		/// <summary>Controller <paramref name="k"/> becomes the player of a door: the session's join, and the setup with it.</summary>
		private void OpenDoor(CssSession s, int door, int k, bool byPlayer = true)
		{
			int before = s.Events.Count;
			s.JoinDoor(s.Ports[door], k, HeldAll(k), byPlayer);
			var joined = s.Events.GetRange(before, s.Events.Count - before);
			Events.AddRange(joined);
			HandleSetupEvents(joined);
		}

		/// <summary>
		/// Controller <paramref name="k"/> asks the slots to join, and the door of the slot it holds then opens: also when it held it already
		/// behind an NA door (P1 closed the door, or a mode did). A refusal is said on the rules line.
		/// </summary>
		private void AskSlots(CssSession s, int k, SlotJoinHook hook)
		{
			int cpus = 0;
			var hands = new int[CssSession.PortCount];
			for (int d = 0; d < hands.Length; d++)
			{
				if (s.Ports[d].Kind == PortKind.Cpu)
					cpus |= 1 << d;
				hands[d] = d == 0 || s.Ports[d].Kind == PortKind.Human ? _hands[d] : -1;
			}
			switch (hook(k, cpus, hands, out int slot))
			{
				case ControllerSlots.JoinResult.Joined or ControllerSlots.JoinResult.AlreadyIn when slot > 0 && s.Ports[slot].Kind == PortKind.Closed:
					OpenDoor(s, slot, k); // slots-reopen
					break;
				case ControllerSlots.JoinResult.Full:
					Refuse(s, k, CssSession.NoDoorNotice);
					break;
				case ControllerSlots.JoinResult.Copy:
					Refuse(s, k, CssSession.CopyNotice(slot));
					break;
			}
		}

		private void Refuse(CssSession s, int k, string why)
		{
			s.Say(why); // join-says
			Events.Add(new CssEvent(CssEventKind.MenuSound, 0, 3));
			Log?.Invoke($"controller {k} cannot join: {why}");
		}

		/// <summary>The present controllers' A / Start (through each one's own menu map) and LB + RB, assigned or not (the unassigned ones have to be seen to ask). Returns the ones with a new press (bits).</summary>
		private int LookAtPresent()
		{
			int edges = 0;
			for (int k = 0; k < _unHeld.Length; k++)
			{
				bool on = MeleeGamepads.IsPresent(k);
				PadButton held = on ? GamepadMapping.ToMeleePad(MeleeGamepads.GetRaw(k).Unmapped(), MapOf(k)).Buttons & (PadButton.A | PadButton.Start) : PadButton.None;
				bool pair = on && ControllerSlots.HoldsPair(MeleeGamepads.GetRaw(k));
				if ((held & ~_unHeld[k]) != PadButton.None || pair && !_unPair[k])
					edges |= 1 << k;
				_unHeld[k] = held;
				_unPair[k] = pair;
			}
			return edges;
		}

		/// <summary>
		/// Round 2 (Sol S2): a present controller that does not play (<see cref="UnassignedJoins"/>) joins with A, Start or LB + RB through the slots,
		/// the way the Controllers screen does. A mode of one player per PC only shows its notice, like a free controller's press.
		/// </summary>
		private void JoinUnassigned(CssSession s, int asks)
		{
			for (int k = 0; asks != 0 && k < _unHeld.Length; k++)
			{
				if ((asks & (1 << k)) == 0)
					continue;
				if (!s.MultiplayerAllowed)
					s.Say(TerrasmashModes.OnePlayerNotice);
				else if (!s.HumansMayJoin)
					Refuse(s, k, CssSession.DirectInputNotice);
				else if (SlotJoinUnassigned != null)
					AskSlots(s, k, SlotJoinUnassigned); // css-unassigned-join
			}
		}

		/// <summary>
		/// controllers-screen: while the slots are in charge, a slot taken since the last look (a join here through <see cref="SlotJoin"/>, or a waiting
		/// slot LB + RB took back) has made the setup's port Human on that controller (MeleeMatchSetup.FollowSlots): its door opens as
		/// that player's, the way a join opens it. A door the setup does not open is left as the screen has it.
		/// </summary>
		private void SyncDoors()
		{
			long version = SlotsVersion?.Invoke() ?? 0;
			if (version == 0 || version == _slotsSeen || Session == null || Setup == null)
			{
				_slotsSeen = version;
				return;
			}
			_slotsSeen = version;
			CssSession s = Session;
			for (int d = 1; d < CssSession.PortCount; d++)
			{
				int k = Setup.PadOf(d);
				if (Setup.KindOf(d) != PortKind.Human || s.Ports[d].Kind != PortKind.Closed || k < 0 || !MeleeGamepads.IsConnected(k)) // slots-door
					continue;
				OpenDoor(s, d, k);
				Log?.Invoke($"controller {k} took slot P{d + 1}: its door opens");
			}
		}

		/// <summary>
		/// The shared-P1 split may give controller k its own door only if, afterwards, port 0's fighter reads a controller
		/// nobody else holds (or none). Simulated with the fighter's own rule: MeleeMatchSetup.ResolveLocalPad = Resolve(own
		/// pad or the preferred index, the other ports' pads), where port 0 loses k (AssignPad hands it to the door) - or,
		/// with a setup this screen built itself, Resolve(preferred) with no taken mask. Verification N1 and N-5: a split
		/// that would leave two players on one controller is not offered. With hook 10 (MeleeGamepads.Resolve skips a
		/// controller another port holds, integrated in Common/Input) the published case always passes; the private case
		/// still needs this check.
		/// </summary>
		private bool SplitAllowed(int k)
		{
			int takenAfter = 1 << k;
			if (Setup != null)
				for (int p = 1; p < 4; p++)
				{
					int q = Setup.PadOf(p);
					if (q >= 0 && MeleeGamepads.IsConnected(q))
						takenAfter |= 1 << q;
				}
			int resolved;
			if (SetupIsLocal || Setup == null)
				resolved = MeleeGamepads.Resolve(PreferredPad);
			else
			{
				int own = Setup.PadOf(0);
				if (own == k)
					own = -1;
				resolved = MeleeGamepads.Resolve(own >= 0 ? own : PreferredPad, takenAfter);
			}
			return resolved < 0 || (takenAfter & (1 << resolved)) == 0;
		}

		private void HandleSetupEvents(List<CssEvent> events)
		{
			if (Setup == null)
				return;
			bool changed = false;
			foreach (CssEvent e in events)
			{
				switch (e.Kind)
				{
					case CssEventKind.KindChanged:
					{
						var kind = (PortKind)e.Id;
						int d = e.Port;
						if (kind != PortKind.Human && d >= 1 && _hands[d] >= 0)
							_sticky[d] = CssInput.HandStaysWithController(kind, Session?.HumanPads ?? true) ? _hands[d] : -1;   // the hand stays with its controller, unless controllers cannot play (Direct Controller Input off) and the door is NA: then it is free
						Setup.SetPortKind(d, kind);
						if (kind == PortKind.Human && d >= 1 && _sticky[d] >= 0)
						{
							Setup.AssignPad(d, _sticky[d]);
							_sticky[d] = -1;
						}
						changed = true;
						break;
					}
					case CssEventKind.PadJoin:
						// Verification X (docs/VERIFY_multiplayer_impl.md, attempt 3): SetPortKind(Human) hands the door the
						// lowest FREE controller, and the AssignPad swap would then leave that controller (a friend's) in the
						// port that gave up e.Id. Clearing the door's controller first makes the swap give back -1.
						Setup.SetPortKind(e.Port, PortKind.Human);
						Setup.AssignPad(e.Port, -1);
						Setup.AssignPad(e.Port, e.Id);
						if (e.Port >= 1)
							_sticky[e.Port] = -1;
						for (int d = 1; d < 4; d++)
							if (_sticky[d] == e.Id)
								_sticky[d] = -1;
						Log?.Invoke($"controller {e.Id} joins as P{e.Port + 1}");
						changed = true;
						break;
				}
			}
			if (changed)
			{
				ResolveHands();
				ApplyHands();
			}
		}

		// ---------------------------------------------------------------- keyboard and mouse

		private CssPadFrame[] BuildFrames(in CssRawInput raw, out bool keyboardActive)
		{
			bool focus = raw.Focus;
			var keys = new CssKeys
			{
				Left = focus && raw.Left,
				Right = focus && raw.Right,
				Up = focus && raw.Up,
				Down = focus && raw.Down,
			};
			bool ready = Session?.Ready ?? false;
			if (_enterBlocked && !raw.KeyEnter)
				_enterBlocked = false;
			if (_clickBlocked && !raw.MouseLeft)
				_clickBlocked = false;
			keys.Enter = CssInput.EnterRole(ref _enter, focus && raw.KeyEnter && !_enterBlocked, ready);

			// The mouse: the fingertip goes where it points; a click is A, or Start when it lands on "ready to fight"
			// (decided when the button goes down and kept while held: verification M2).
			bool moved = focus && _mouseKnown && (raw.MouseX != _mouseX || raw.MouseY != _mouseY);
			_mouseX = raw.MouseX;
			_mouseY = raw.MouseY;
			_mouseKnown = true;
			var (px, py) = View.Scale > 0 ? View.FromScreen(raw.MouseX, raw.MouseY) : (0f, 0f);
			bool left = focus && raw.MouseLeft && !_clickBlocked;
			if (left && !_click.WasDown)
				_click.Role = ready && py > CssGeometry.ReadyBannerBox.Bottom && py < CssGeometry.ReadyBannerBox.Top ? PadButton.Start : PadButton.A;
			_click.WasDown = left;
			PadButton click = left ? _click.Role : PadButton.None;

			keys.Confirm = focus && raw.KeyConfirm || click == PadButton.A;
			keys.Cancel = focus && (raw.KeyCancel || raw.MouseRight);
			keys.ColorNext = focus && raw.KeyColorNext;
			keys.ColorPrev = focus && raw.KeyColorPrev;
			keys.Enter |= click == PadButton.Start ? PadButton.Start : PadButton.None;
			keyboardActive = keys.Left || keys.Right || keys.Up || keys.Down || keys.Confirm || keys.Cancel
			                 || keys.ColorNext || keys.ColorPrev || keys.Enter != PadButton.None || moved;

			var frames = new CssPadFrame[4];
			for (int i = 0; i < 4; i++)
			{
				GamepadSample pad = _hands[i] >= 0 ? MeleeGamepads.Get(_hands[i]).Unmapped() : default;
				// Port 0's select hand keeps the keyboard and the mouse (g76). The fighter option does not close this.
				frames[i] = i == 0
					? CssInput.Frame(pad, MapOf(_hands[i]), keyboard: true, keys, moved, px, py)
					: CssInput.Frame(pad, MapOf(_hands[i]), keyboard: false, default);
			}
			return frames;
		}

		/// <summary>The buttons of a player's controller the release wait watches: Start and the four face buttons.</summary>
		public const GamepadButtons WatchedButtons = GamepadButtons.Start | GamepadButtons.A | GamepadButtons.B | GamepadButtons.X | GamepadButtons.Y;

		/// <summary>
		/// Anything still held that closed the screen or could act right after it (verification N-6: no d-pad, triggers,
		/// sticks or Back, and no face button of a controller nobody plays with):
		///  - Enter, Escape, X / Space, Z / Backspace and the mouse buttons;
		///  - Start or a face button of a controller that is a player's hand (the ports' assigned controllers);
		///  - Start of ANY connected controller, because GamepadCapture.ForwardStart turns any controller's Start into
		///    Terraria's pause-menu button: a free controller's Start held across the close would open the settings.
		/// </summary>
		private bool AnyHeld(in CssRawInput raw)
		{
			if (raw.Focus && (raw.KeyEnter || raw.KeyEscape || raw.KeyConfirm || raw.KeyCancel || raw.MouseLeft || raw.MouseRight))
				return true;
			int hands = 0;
			foreach (int k in _hands)
				if (k >= 0)
					hands |= 1 << k;
			for (int k = 0; k < MeleeGamepads.MaxPads; k++)
			{
				if (!MeleeGamepads.IsConnected(k))
					continue;
				GamepadButtons watched = (hands & (1 << k)) != 0 ? WatchedButtons : GamepadButtons.Start;
				GamepadSample pad = MeleeGamepads.Get(k);
				if (((pad.Buttons | pad.Unmapped().Buttons) & watched) != GamepadButtons.None) // the screen reads its own buttons, the fight its mapped ones
					return true;
			}
			return false;
		}

		private static int CountBits(int m)
		{
			int n = 0;
			for (; m != 0; m &= m - 1)
				n++;
			return n;
		}
	}
}
