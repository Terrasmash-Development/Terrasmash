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
		private int _frame;
		private int _keyboardFrame = int.MinValue / 2;
		private int[] _hands = { -1, -1, -1, -1 };
		private readonly int[] _sticky = { -1, -1, -1, -1 };
		private readonly int[] _handPrev = { -1, -1, -1, -1 };
		private readonly PadButton[] _freePrev = new PadButton[4];
		private int _freeMask, _freeMaskPrev;
		/// <summary>R01: the connected controllers of the last frame: a controller plugged in while the screen is up joins by itself.</summary>
		private int _connectedPrev;
		private CssEnterLatch _enter, _click;
		private bool _enterBlocked, _clickBlocked;
		private int _mouseX, _mouseY;
		private bool _mouseKnown;
		private int _closingFrames;

		public CssSession Session { get; private set; }
		public IMeleeMatchSetup Setup { get; private set; }
		public bool SetupIsLocal { get; private set; }

		/// <summary>The 16:9 view of this frame (for the mouse).</summary>
		public CssView View;

		/// <summary>The controller layout (EngineConfig).</summary>
		public ButtonMap Map = ButtonMap.Default;

		/// <summary>The controller index port 0 prefers (MeleeControls.PreferredControllerIndex).</summary>
		public int PreferredPad;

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
			Poll();
			ResolveHands();
			var s = new CssSession { CpuSupported = setup?.CpuSupported ?? false, Rules = rules };
			PortBinding[] ports = setup?.Ports ?? new PortBinding[4];
			for (int i = 0; i < CssSession.PortCount; i++)
			{
				int cell = cells != null && i < cells.Length ? cells[i] : -1;
				s.InitPort(i, ports[i].Kind, _hands[i], _hands[i] >= 0, cell);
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
			for (int k = 0; k < 4; k++)
				_freePrev[k] = HeldStartOrA(k);
			s.Open();
			Events.AddRange(s.Events);
			// The opening mode's port rule (TERRASMASH! closes P2-P4) reaches the setup like any later change.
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
					Log?.Invoke($"closed after {_closingFrames} frame(s) waiting for the buttons to be released");
				}
				return;
			}
			CssSession s = Session;

			// R01: the world is paused while the screen is up, so the setup's own Refresh (WidescreenSystem) does not run: a
			// controller that comes back on another index returns to the port that lost it here (rules 1-2 only; the screen
			// opens its doors itself, JoinFreePads).
			(Setup as MeleeMatchSetup)?.Refresh(MeleeGamepads.ConnectedMask, openPorts: false);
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
			frames[0].Shared = keyboardRecent && KeyboardDrivesFighter && _hands[0] >= 0 && s.MultiplayerAllowed && SplitAllowed(_hands[0]);
			s.SharedJoinable = frames[0].Shared;
			s.JoinablePads = s.MultiplayerAllowed ? CountBits(_freeMask) : 0;

			s.Step(frames);
			Events.AddRange(s.Events);
			HandleSetupEvents(s.Events);
			if (s.Finished)
			{
				StartedThisFrame = s.Started;
				BackThisFrame = !s.Started;
				Closing = true;
				_closingFrames = 0;
			}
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
			IsOpen = false;
			Closing = false;
			Session = null;
			Setup = null;
		}

		// ---------------------------------------------------------------- controllers

		private void Poll()
		{
			_pollFlip ^= 1;
			MeleeGamepads.Poll(PollKeyBase + _pollFlip);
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
				Session.Ports[i].PadIndex = _hands[i];
				Session.Ports[i].PadConnected = _hands[i] >= 0;
			}
		}

		private PadButton HeldStartOrA(int k)
		{
			if (!MeleeGamepads.IsConnected(k))
				return PadButton.None;
			MeleePad raw = GamepadMapping.ToMeleePad(MeleeGamepads.Get(k), Map);
			return raw.Buttons & (PadButton.A | PadButton.Start);
		}

		private PadButton HeldAll(int k)
		{
			if (!MeleeGamepads.IsConnected(k))
				return PadButton.None;
			MeleePad raw = GamepadMapping.ToMeleePad(MeleeGamepads.Get(k), Map);
			return raw.Buttons & (PadButton.A | PadButton.B | PadButton.X | PadButton.Y | PadButton.Start);
		}

		/// <summary>
		/// A free controller joins with A or Start: its own door if that is NA, else the lowest NA door. A controller that
		/// has just become free (its door turned CPU or NA) does not join with the button still held from that press.
		/// R01: a controller PLUGGED IN while the screen is up (connected now, not on the last frame) joins by itself, the way
		/// a controller connected at the world entry gets its port (MeleeMatchSetup's constructor); before, it had no hand
		/// and nothing on the screen until A or Start.
		/// </summary>
		private void JoinFreePads()
		{
			CssSession s = Session;
			int connected = MeleeGamepads.ConnectedMask;
			int plugged = connected & ~_connectedPrev;
			_connectedPrev = connected;
			for (int k = 0; k < 4; k++)
			{
				bool free = (_freeMask & (1 << k)) != 0;
				PadButton held = free ? HeldStartOrA(k) : PadButton.None;
				bool newlyFree = free && (_freeMaskPrev & (1 << k)) == 0;
				PadButton pressed = newlyFree ? PadButton.None : held & ~_freePrev[k];
				_freePrev[k] = held;
				bool joinByPlug = free && (plugged & (1 << k)) != 0 && s.MultiplayerAllowed;
				if (pressed == PadButton.None && !joinByPlug)
					continue;
				if (!s.MultiplayerAllowed)
				{
					// TERRASMASH! is one player per PC: a free controller's press only shows the notice.
					s.Say(TerrasmashModes.OnePlayerNotice);
					continue;
				}
				int door = s.DoorForFreePad(k);
				if (door < 0)
				{
					Log?.Invoke($"controller {k} pressed a button but every door is taken");
					continue;
				}
				int before = s.Events.Count;
				s.JoinDoor(s.Ports[door], k, HeldAll(k));
				var joined = s.Events.GetRange(before, s.Events.Count - before);
				Events.AddRange(joined);
				HandleSetupEvents(joined);
			}
			_freeMaskPrev = _freeMask;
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
							_sticky[d] = _hands[d];          // the hand stays with its controller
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
				GamepadSample pad = _hands[i] >= 0 ? MeleeGamepads.Get(_hands[i]) : default;
				// Port 0's select hand keeps the keyboard and the mouse (g76). The fighter option does not close this.
				frames[i] = i == 0
					? CssInput.Frame(pad, Map, keyboard: true, keys, moved, px, py)
					: CssInput.Frame(pad, Map, keyboard: false, default);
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
				if ((MeleeGamepads.Get(k).Buttons & watched) != GamepadButtons.None)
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
