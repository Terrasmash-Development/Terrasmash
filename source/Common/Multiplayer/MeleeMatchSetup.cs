// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.Multiplayer
{
	/// <summary>
	/// The implementation of <see cref="IMeleeMatchSetup"/>. Terraria-free (FNA only, through MeleeGamepads), so the
	/// synthetic tests build and drive it. WidescreenSystem creates one per world entry once the resolution is final
	/// and publishes it; it is withdrawn when the world closes.
	///
	/// Defaults when published (design 5.3): each connected controller i makes port i Human on controller i (the
	/// number of an Xbox pad's light); a port without a controller is Closed. Port 0 is always Human, because the PC
	/// port's keyboard is port 0 too. If controller 0 is NOT connected, port 0 takes the lowest connected controller
	/// and that controller's own port stays Closed (verification H1: a lone pad on XInput index 1 drove nothing).
	///
	/// fix-1225-t: when port 0's controller drops and port 0 takes a free one meanwhile, port 0 goes back to its own when that returns.
	///
	/// Afterwards <see cref="Refresh"/> (every unpaused tick, WidescreenSystem; R01: also every frame of the select screen,
	/// rules 1-2 only) follows the controllers with a stable rule, on AUTO ports (a port the select screen CHANGED with
	/// SetPortKind, or set with AssignPad, is pinned; R01: the Start's hand-over setting a port to the kind it already has
	/// does not pin it, so a controller plugged in after the first match still opens its own Closed port), except rule 2:
	///  - a controller that goes away leaves its port where it is (neutral pad, PadConnected false), so the same
	///    controller coming back returns to the same port;
	///  - a controller that appears and that no Human port holds goes, in this order:
	///     1. to port 0, if port 0's controller is missing AND port 0 has had a controller in this world (it is
	///        probably that one coming back, on another index);
	///     2. else to the Human port (lowest first) whose controller is missing, pinned or not (R01: a controller back on
	///        another index returns to its port; before, a port the screen had pinned kept a dead index for good);
	///     3. else to its own port i, if that is an auto Closed port;
	///     4. else to the lowest auto Closed port, but only if its own port is auto too: when the select screen set
	///        its own port, no other port is opened for it behind the screen's back (verification N2);
	///  - if port 0's controller is missing, port 0 has had one, and some connected controller is held by nobody,
	///    port 0 takes the lowest.
	///
	/// THE KEYBOARD ON PORT 0 (verification N1, attempt 3). While port 0 has never had a controller in this world
	/// (<see cref="Port0HadController"/> false: the keyboard player entered without one), a controller that appears on
	/// index 1..3 is a SECOND PLAYER: it opens its own port (rule 3) and the local fighter never borrows it
	/// (<see cref="ResolveLocalPad"/>); on the select screen it is a free controller that joins with A or Start. A
	/// controller on index 0 is port 0's own (the PC port mixes the keyboard and controller 0 into port 0), so a single
	/// player who switches the controller on after entering still drives the fighter; a second person on index 0 takes a
	/// port of their own with the select screen's shared-P1 gesture (AssignPad), and hook 10 (MeleeGamepads.Resolve
	/// never returns a controller another port holds) keeps port 0's fighter off it afterwards. Once port 0 has had a
	/// controller (also through that gesture) it may borrow a free one again: its own, back on another index.
	///
	/// KEYBOARD ONLY AFTER THE SPLIT (item X'). When the select screen takes port 0's controller for another player (the
	/// shared-P1 split: AssignPad hands it away and port 0 gets nothing back) or assigns port 0 "no controller", port 0 is
	/// KEYBOARD ONLY (<see cref="Port0KeyboardOnly"/>) until a controller is explicitly assigned to it again with AssignPad:
	/// the person who split said "I play with the keyboard", so port 0's fighter and its hand never borrow a free
	/// controller (those are the friends', waiting to join), and a friend's A joins instead of moving P1's hand.
	///
	/// Connections are read LIVE from MeleeGamepads (verification N2): while the world is paused (the select screen
	/// pauses it) Refresh does not run, but PadConnected, ParticipantCount, ArenaRules and the controller SetPortKind
	/// hands a new Human port are still right, because the GamePadInput detour and the screen keep polling.
	/// A Human port counts as a participant only while its controller is connected (port 0 always: the keyboard), so
	/// ArenaRules is never true with one player (H1).
	/// No fighter is chosen (-1): the select screen picks them.
	/// </summary>
	public sealed class MeleeMatchSetup : IMeleeMatchSetup
	{
		public const int PortCount = 4;

		/// <summary>The published setup, or null before the resolution is final / outside a world.</summary>
		public static IMeleeMatchSetup Current { get; private set; }

		/// <summary>Raised once per world entry, when <see cref="Current"/> is ready.</summary>
		public static event Action<IMeleeMatchSetup> Published;

		/// <summary>Raised when the setup is withdrawn (world exit).</summary>
		public static event Action Withdrawn;

		/// <summary>One line per change, in English, for client.log (set by the mod).</summary>
		public static Action<string> Log;

		/// <summary>
		/// controllers-screen: the four slots of the Controllers screen (ControllerSlots, keyed by DEVICE), as the setup sees them. While
		/// <see cref="IPortSlots.Version"/> is not 0 (the player changed the slots in this session) every Human port follows them instead of the
		/// automatic rules of the class comment: port p reads the index its slot's controller is on now, a port whose slot is empty is closed
		/// (port 0 stays Human with the keyboard alone), a CPU port is left alone (<see cref="FollowSlots"/>). A controller the select screen puts
		/// in a port (a join there, the shared-P1 split) is told back (<see cref="IPortSlots.Assigned"/>), so the two agree.
		/// </summary>
		public interface IPortSlots
		{
			/// <summary>0 while the slots are not in charge (the automatic rules); otherwise a number that changes with every change of a slot.</summary>
			long Version { get; }

			/// <summary>The index slot <paramref name="slot"/>'s controller is on now; -1 when the slot is empty or its controller is gone.</summary>
			int IndexOf(int slot);

			/// <summary>Who holds the slot (its controller connected, or gone and waited for): a number that a drop and return of his controller does not change; 0 for nobody.</summary>
			long PlayerOf(int slot);

			/// <summary>The select screen gave port <paramref name="port"/> the controller at <paramref name="index"/> (-1: none).</summary>
			void Assigned(int port, int index);

			/// <summary>A copy of the slots, for <see cref="Load"/>.</summary>
			object Save();

			/// <summary>A select screen closed without a start: the slots as they were at <see cref="Save"/>, except what the player set on the Controllers screen since.</summary>
			void Load(object saved);
		}

		/// <summary>The Controllers screen's slots (set by the mod; null in the tests of the automatic rules and before the mod loads).</summary>
		public static IPortSlots Slots;

		private readonly PortBinding[] _ports = new PortBinding[PortCount];
		private readonly bool[] _auto = new bool[PortCount];
		private readonly Func<ButtonMap> _layout;
		private bool _cpuSupported;

		/// <summary>The connected mask at the last Refresh (or at construction): only to tell which controllers APPEARED.</summary>
		private int _seenMask;

		private bool _port0HadController;

		/// <summary>Port 0 was left without a controller by the select screen (AssignPad), not by a disconnection.</summary>
		private bool _port0KeyboardOnly;
		private bool _screenUp;   // the select screen is up (ScreenOpened .. ScreenClosed)

		/// <summary>controllers-screen: the ports follow the slots, and who held each slot when they last did.</summary>
		private bool _following;
		private readonly long[] _slotPlayer = new long[PortCount];

		/// <summary>fix-1225-t: port 0's own controller (its last index and what it is), and whether port 0 plays with another one while it is gone.</summary>
		private int _ownPad = -1;
		private PadIdentity _ownIdentity;
		private bool _covered;

		public int BackBufferWidth { get; }
		public int BackBufferHeight { get; }
		public bool BackBufferIs16By9 { get; }
		public int WidescreenMode { get; }
		public PixelRect MeleeViewport { get; }
		public bool ResolutionSwitched { get; }
		public bool CpuSupported => _cpuSupported || global::MeleeTerraria.Common.Engine.CpuNative.Available;
		public bool Port0HadController
		{
			get
			{
				// Latched as soon as port 0's own controller is seen connected, also while the world is paused and Refresh
				// does not run (the select screen asks every frame through ResolveLocalPad).
				if (!_port0HadController && _ports[0].Kind == PortKind.Human && Connected(_ports[0].XInputIndex))
					_port0HadController = true;
				return _port0HadController;
			}
		}

		/// <summary>
		/// Item X': port 0 is KEYBOARD ONLY because the select screen gave its controller to another player (the shared-P1
		/// split) or assigned it none (AssignPad). While true, <see cref="ResolveLocalPad"/> returns -1 and nothing lends port
		/// 0 a free controller. Cleared only by AssignPad giving port 0 a controller; never by a controller (dis)connecting.
		/// A disconnected controller is different: port 0 keeps its index and may follow it to another one.
		/// </summary>
		public bool Port0KeyboardOnly => _port0KeyboardOnly;

		public event Action<IMeleeMatchSetup> StartRequested;

		/// <param name="layout">The controller layout in force (EngineConfig); null = the default layout.</param>
		/// <param name="connectedMask">Which controllers are connected now (MeleeGamepads.ConnectedMask).</param>
		public MeleeMatchSetup(int backBufferWidth, int backBufferHeight, bool switched, int connectedMask, Func<ButtonMap> layout = null)
		{
			BackBufferWidth = backBufferWidth;
			BackBufferHeight = backBufferHeight;
			BackBufferIs16By9 = WidescreenMath.Is16By9(backBufferWidth, backBufferHeight);
			WidescreenMode = WidescreenMath.WidescreenModeFor(backBufferWidth, backBufferHeight);
			MeleeViewport = WidescreenMath.Viewport16x9(backBufferWidth, backBufferHeight);
			ResolutionSwitched = switched;
			_layout = layout;
			_seenMask = connectedMask & 0xF;
			int port0Pad = (_seenMask & 1) != 0 ? 0 : Lowest(_seenMask);
			_port0HadController = port0Pad >= 0;
			for (int i = 0; i < PortCount; i++)
			{
				_auto[i] = true;
				bool human = i == 0 || ((_seenMask & (1 << i)) != 0 && i != port0Pad);
				_ports[i] = new PortBinding
				{
					Port = i,
					Kind = human ? PortKind.Human : PortKind.Closed,
					XInputIndex = i == 0 ? (port0Pad >= 0 ? port0Pad : 0) : human ? i : -1,
					CharKind = -1,
				};
			}
			FollowSlots();   // controllers-screen: a world entered after the player set the slots starts with them
		}

		/// <summary>
		/// controllers-screen: the ports follow the Controllers screen's slots (<see cref="Slots"/>) while they are in charge.
		///  - When a slot's player CHANGED (a join or a removal there; the first time, every slot): port 0 is Human on its slot's controller; ports
		///    1-3 are Human on a taken slot's controller and a Human port whose slot is empty closes. CPU ports are never touched. Those ports are
		///    pinned. The other ports stay as the player left them: P3 joining does not open the door P1 set to NA for P2.
		///  - Every call: a port follows its slot's controller to whatever index that controller is on now (the same device, never another one),
		///    and a port whose slot's controller is gone reads nothing (-1; port 0 the keyboard alone) instead of whatever takes that index next.
		///    The select screen's own door changes stand until the slots change again (a controller it puts in a port is told back: <see cref="TellSlots"/>).
		/// Returns true when a port changed. Cheap: four lookups.
		/// </summary>
		public bool FollowSlots()
		{
			IPortSlots slots = Slots;
			long version = slots?.Version ?? 0;
			if (version == 0)
			{
				_following = false;
				return false;
			}
			bool first = !_following;
			_following = true;
			bool moved = false;
			for (int p = 0; p < PortCount; p++)
			{
				ref PortBinding port = ref _ports[p];
				long player = slots.PlayerOf(p);
				bool taken = player != 0;
				bool changed = first || player != _slotPlayer[p]; // slots-own-change
				_slotPlayer[p] = player;
				int index = taken ? slots.IndexOf(p) : -1;
				if (port.Kind == PortKind.Cpu && (p != 0 || !changed))
					continue; // slots-cpu
				if (changed)
				{
					PortKind kind = taken || p == 0 ? PortKind.Human : port.Kind == PortKind.Human ? PortKind.Closed : port.Kind; // slots-close
					if (port.Kind != kind)
					{
						port.Kind = kind;
						port.CpuLevel = 0;
						if (kind != PortKind.Human)
							port.XInputIndex = -1;
						moved = true;
					}
					_auto[p] = false;
				}
				if (port.Kind != PortKind.Human)
					continue;
				if (p == 0)
				{
					bool keyboardOnly = index < 0;   // P1 without a controller (none, or gone) plays with the keyboard and borrows nothing
					if (port.XInputIndex != index || _port0KeyboardOnly != keyboardOnly)
					{
						port.XInputIndex = index;
						_port0KeyboardOnly = keyboardOnly; // slots-p0-keyboard
						if (index >= 0 && Connected(index))
							_port0HadController = true;
						moved = true;
					}
					continue;
				}
				if (taken && port.XInputIndex != index) // slots-follow
				{
					port.XInputIndex = index;
					moved = true;
				}
			}
			if (moved)
				Log?.Invoke("[setup] the Controllers screen's slots: " + Describe());
			return moved;
		}

		// dual reader (R8-1): the automatic rules below know the PRIMARY list only (MeleeGamepads.PrimaryPads, controllers 0..3 as before). SDL's own devices
		// beside XInput's list (4..7) take a port only through the Controllers screen's slots.
		private static int Lowest(int mask)
		{
			for (int i = 0; i < MeleeGamepads.PrimaryPads; i++)
				if ((mask & (1 << i)) != 0)
					return i;
			return -1;
		}

		/// <summary>Live (MeleeGamepads, polled every frame even while the world is paused): verification N2.</summary>
		private static bool Connected(int index) => MeleeGamepads.IsConnected(index);

		private bool HeldByHuman(int index)
		{
			for (int p = 0; p < PortCount; p++)
				if (_ports[p].Kind == PortKind.Human && _ports[p].XInputIndex == index)
					return true;
			return false;
		}

		/// <summary>
		/// Follows the connected controllers (MeleeGamepads.ConnectedMask) with the stable rule of the class comment.
		/// Cheap when nothing changed. Returns true when a port moved. <paramref name="openPorts"/> false (the select screen,
		/// which opens its own doors): only rules 1 and 2, a controller coming back to the port that lost it.
		/// </summary>
		public bool Refresh(int connectedMask, bool openPorts = true)
		{
			if (Slots != null && Slots.Version != 0)
			{
				// controllers-screen: the slots decide; the automatic rules below are for a session where nobody set them
				_seenMask = connectedMask & 0xF;
				return FollowSlots(); // slots-refresh
			}
			connectedMask &= 0xF;
			WatchOwnPad();
			if (connectedMask == _seenMask)
				return false;
			int appeared = connectedMask & ~_seenMask;
			_seenMask = connectedMask;
			bool On(int index) => index >= 0 && index < MeleeGamepads.PrimaryPads && (connectedMask & (1 << index)) != 0;
			bool port0Missing = _auto[0] && _ports[0].Kind == PortKind.Human && !On(_ports[0].XInputIndex);
			bool had = Port0HadController;
			bool moved = false;
			int own = _covered ? OwnPadBack(appeared) : -1;
			if (own >= 0) // own-pad-back
			{
				Log?.Invoke($"[setup] port 1's own controller is back on {own}; controller {_ports[0].XInputIndex} is free again");
				_ports[0].XInputIndex = own;
				_covered = false;
				port0Missing = false;
				moved = true;
			}
			for (int i = 0; i < MeleeGamepads.PrimaryPads; i++)
			{
				if ((appeared & (1 << i)) == 0 || HeldByHuman(i))
					continue;
				int port = -1;
				// 1. Port 0 takes it back only if port 0 has had a controller: a keyboard-only port 0 leaves a second
				//    player's controller to its own port (verification N1).
				if (port0Missing && had)
					port = 0;
				// 2. The Human port whose controller is missing (the same controller back on another index), pinned or not (R01).
				for (int p = 1; p < PortCount && port < 0; p++)
					if (_ports[p].Kind == PortKind.Human && !On(_ports[p].XInputIndex))
						port = p;
				// 3. Its own port, while it is auto and Closed.
				if (port < 0 && openPorts && i > 0 && _auto[i] && _ports[i].Kind == PortKind.Closed)
					port = i;
				// 4. The lowest auto Closed port, unless the select screen set its own port (verification N2: a controller
				//    connected while the screen was up used to open P3 when the screen had set P2).
				for (int p = 1; p < PortCount && port < 0 && openPorts && _auto[i]; p++)
					if (_auto[p] && _ports[p].Kind == PortKind.Closed)
						port = p;
				if (port < 0)
					continue;
				_ports[port].Kind = PortKind.Human;
				_ports[port].XInputIndex = i;
				_ports[port].CpuLevel = 0;
				if (port == 0)
				{
					port0Missing = false;
					_covered = !IsOwnPad(i);
				}
				moved = true;
				Log?.Invoke($"[setup] controller {i} connected -> {Ports[port]}");
			}
			if (port0Missing && had)
			{
				for (int i = 0; i < MeleeGamepads.PrimaryPads; i++)
				{
					if (!On(i) || HeldByHuman(i))
						continue;
					_ports[0].XInputIndex = i;
					_covered = true;
					moved = true;
					Log?.Invoke($"[setup] port 1's controller is missing -> {Ports[0]}");
					break;
				}
			}
			if (_ports[0].Kind == PortKind.Human && On(_ports[0].XInputIndex))
				_port0HadController = true;
			return moved;
		}

		/// <summary>Port 0's own controller while it is here: where it is and what it is.</summary>
		private void WatchOwnPad()
		{
			int k = _ports[0].Kind == PortKind.Human ? _ports[0].XInputIndex : -1;
			if (_covered || !Connected(k))
				return;
			_ownPad = k;
			_ownIdentity = MeleeGamepads.IdentityOf(k);
		}

		/// <summary>
		/// Which of the controllers that just <paramref name="appeared"/> is port 0's own one: the same identity, its old index before another; one
		/// without identity only on its old index (the rule of ControllerSlots.HomeBack). -1: none.
		/// </summary>
		private int OwnPadBack(int appeared)
		{
			int back = -1;
			for (int i = 0; i < MeleeGamepads.PrimaryPads; i++)
			{
				if ((appeared & (1 << i)) == 0 || HeldByHuman(i))
					continue;
				if (IsOwnPad(i) && (back < 0 || i == _ownPad))
					back = i;
			}
			return back;
		}

		private bool IsOwnPad(int index)
		{
			PadIdentity id = MeleeGamepads.IdentityOf(index);
			return _ownIdentity.Known ? id.SameAs(_ownIdentity) : !id.Known && index == _ownPad;
		}

		/// <summary>
		/// fix-1225-aa: the select screen opens. A port 0 that never had a controller is on the keyboard, and the index it holds since the world entry
		/// is nobody's: a controller that appears on the screen is a free one on any index (it joins with a button, <see cref="PlugWaits"/>),
		/// instead of becoming port 0's on that one.
		/// </summary>
		public void ScreenOpened()
		{
			_screenUp = true;
			if (_ports[0].Kind == PortKind.Human && !SlotsInCharge && !Port0HadController)
				_ports[0].XInputIndex = -1; // screen-keyboard-p1
		}

		/// <summary>
		/// Port 0 never had a controller (the slots not in charge): a controller plugged in on the select screen may be its player's own, so it does
		/// not open a door by being there; A, Start or LB + RB does.
		/// </summary>
		public bool PlugWaits => !SlotsInCharge && !Port0HadController;

		/// <summary>
		/// The select screen is gone, or starts the match: a port 0 still without a controller takes back a free index, so its own pad, plugged in and
		/// not touched or turned on later, is its own. <paramref name="friends"/>: the connected controllers that asked for a door or have one's hand.
		/// </summary>
		public void ScreenClosed(int friends = 0)
		{
			_screenUp = false;
			if (_ports[0].Kind != PortKind.Human || _ports[0].XInputIndex >= 0 || _port0KeyboardOnly || SlotsInCharge)
				return;
			_ports[0].XInputIndex = IndexForPort0(0, friends); // screen-p1-back
		}

		/// <summary>
		/// The index for a port 0 without a controller: a connected one nobody plays with, else the first nobody holds (none of <paramref name="taken"/>).
		/// int-1225-b: one of <paramref name="friends"/> (its player set to NA or CPU, or Steam's copy of a player's) is not port 0's while somebody
		/// else plays. With nobody else it is, after any untouched one: whoever is alone with the keyboard and a pad he pressed A on keeps both.
		/// </summary>
		private int IndexForPort0(int taken, int friends = 0)
		{
			int free = -1, pressed = -1;
			bool alone = true;
			for (int p = 1; p < PortCount; p++)
				alone &= _ports[p].Kind != PortKind.Human || !Connected(_ports[p].XInputIndex);
			for (int k = 0; k < MeleeGamepads.PrimaryPads; k++)
			{
				if (HeldByHuman(k) || (taken & (1 << k)) != 0)
					continue;
				if (Connected(k))
				{
					if ((friends & (1 << k)) == 0) // p1-not-a-friends
						return k;
					if (pressed < 0)
						pressed = k;
				}
				else if (free < 0)
					free = k;
			}
			return alone && pressed >= 0 ? pressed : free; // p1-alone
		}

		/// <summary>The controller each port reads now into <paramref name="pads"/> (-1: none): port 0's fighter's, and the Human ports'.</summary>
		public static void SeatPads(IMeleeMatchSetup setup, int preferred, int[] pads)
		{
			pads[0] = ResolveLocalPad(setup, preferred);
			for (int p = 1; p < PortCount; p++)
				pads[p] = setup?.PadOf(p) ?? -1;
		}

		/// <summary>
		/// The controller of the local fighter (port 0) this tick: what MeleeControls uses, and the select screen's P1
		/// hand (the same call, so both always agree: verification N3). Never a controller another Human port holds
		/// while it is connected. With a published setup: port 0's controller if connected; else, if port 0 has had a
		/// controller in this world (<see cref="IMeleeMatchSetup.Port0HadController"/>), the preferred one or the lowest
		/// free one (port 0's own coming back on another index); else none: a keyboard-only port 0 does not borrow a
		/// controller that is not its own, it is a second player's (verification N1). A port 0 the select screen left
		/// KEYBOARD ONLY (<see cref="Port0KeyboardOnly"/>, the split) reads none either, whatever is free (item X').
		/// Without a setup (before publishing): <paramref name="preferred"/> or the lowest connected. -1 = none
		/// (keyboard only).
		/// </summary>
		public static int ResolveLocalPad(IMeleeMatchSetup setup, int preferred)
		{
			if (setup == null)
				return MeleeGamepads.Resolve(preferred);
			if (setup is MeleeMatchSetup mine && mine._port0KeyboardOnly)
				return -1;
			int taken = 0;
			for (int p = 1; p < PortCount; p++)
			{
				int k = setup.PadOf(p);
				if (k >= 0 && MeleeGamepads.IsConnected(k))
					taken |= 1 << k;
			}
			int own = setup.PadOf(0);
			if (!setup.Port0HadController)
				return own >= 0 && MeleeGamepads.IsConnected(own) && (taken & (1 << own)) == 0 ? own : -1;
			return MeleeGamepads.Resolve(own >= 0 ? own : preferred, taken);
		}

		// ---------------------------------------------------------------- publishing (WidescreenSystem)

		public static void Publish(MeleeMatchSetup setup)
		{
			Current = setup;
			Log?.Invoke($"[setup] published: backbuffer {setup.BackBufferWidth}x{setup.BackBufferHeight} " +
			            $"(16:9 {setup.BackBufferIs16By9}, widescreen mode {setup.WidescreenMode}, Melee viewport {setup.MeleeViewport}" +
			            $"{(setup.ResolutionSwitched ? ", switched for this world" : "")}); {setup.Describe()}");
			Published?.Invoke(setup);
		}

		public static void Withdraw()
		{
			if (Current == null)
				return;
			Current = null;
			Withdrawn?.Invoke();
		}

		/// <summary>Part 4 sets this when the DLL it loaded exports mtb_set_slot_cpu.</summary>
		public void SetCpuSupported(bool supported) => _cpuSupported = supported;

		// ---------------------------------------------------------------- IMeleeMatchSetup

		public PortBinding[] Ports
		{
			get
			{
				var copy = new PortBinding[PortCount];
				for (int i = 0; i < PortCount; i++)
				{
					copy[i] = _ports[i];
					copy[i].PadConnected = Connected(_ports[i].XInputIndex);
					copy[i].AutoAssigned = _auto[i];
				}
				return copy;
			}
		}

		public int ParticipantCount
		{
			get
			{
				int n = 0;
				for (int i = 0; i < PortCount; i++)
				{
					PortBinding p = _ports[i];
					if (p.Kind == PortKind.Cpu || (p.Kind == PortKind.Human && (i == 0 || Connected(p.XInputIndex))))
						n++;
				}
				return n;
			}
		}

		public bool ArenaRules => ParticipantCount >= 2;

		private static bool Valid(int port) => port >= 0 && port < PortCount;

		public bool SetPortKind(int port, PortKind kind)
		{
			if (!Valid(port) || kind < PortKind.Closed || kind > PortKind.Cpu)
				return false;
			ref PortBinding p = ref _ports[port];
			// R01: only a CHANGE pins the port. The Start's hand-over (CssSystem) sets every port to the kind it already has; that
			// used to pin all four, and Refresh never opened a port again in that world for a controller plugged in later.
			if (p.Kind == kind)
				return true;
			_auto[port] = false;
			p.Kind = kind;
			if (kind == PortKind.Human)
			{
				if (p.XInputIndex < 0)
					// controllers-screen: with the slots in charge a door opened as HMN takes its own slot's controller or none (a free
					// controller is somebody's who has not joined, or Steam's echo of one), never the lowest free one
					p.XInputIndex = SlotsInCharge ? Slots.IndexOf(port) // slots-open
						: port == 0 ? Port0PadWhenHuman() : FreeConnectedPad();
				p.CpuLevel = 0;
			}
			else
			{
				p.XInputIndex = -1;
				p.CpuLevel = kind == PortKind.Cpu ? Math.Max(1, p.CpuLevel) : 0;
			}
			Log?.Invoke($"[setup] {Ports[port]}");
			return true;
		}

		/// <summary>The slots are in charge (the player set them in this session).</summary>
		private static bool SlotsInCharge => Slots != null && Slots.Version != 0;

		/// <summary>
		/// controllers-screen: the select screen PUT a controller in a port (a join, the shared-P1 split, a door given its controller back): the
		/// slot follows, so the Controllers screen and the ports agree. A door closed or made a CPU does not free its slot (a mode that closes
		/// P2-P4, Terrasmash, must not undo the player's slots): the slot keeps its controller for the next match.
		/// </summary>
		private void TellSlots(int port)
		{
			IPortSlots slots = Slots;
			if (slots == null || slots.Version == 0 || _ports[port].Kind != PortKind.Human)
				return;
			slots.Assigned(port, _ports[port].XInputIndex); // slots-mirror
			// what this slot says now is what its port already is; the slot its controller left (a closed door's) has nothing to follow either
			long player = slots.PlayerOf(port);
			for (int p = 0; p < PortCount; p++)
				if (p == port || player != 0 && _slotPlayer[p] == player)
					_slotPlayer[p] = slots.PlayerOf(p);
		}

		public bool AssignPad(int port, int xinputIndex)
		{
			if (!Valid(port) || xinputIndex < -1 || xinputIndex >= MeleeGamepads.MaxPads || _ports[port].Kind != PortKind.Human)
				return false;
			int old = _ports[port].XInputIndex;
			if (xinputIndex >= 0)
				for (int i = 0; i < PortCount; i++)
					if (i != port && _ports[i].Kind == PortKind.Human && _ports[i].XInputIndex == xinputIndex)
					{
						_ports[i].XInputIndex = old;
						_auto[i] = false;
						// The screen gave port 0's connected controller to another player (the shared-P1 split): port 0
						// did have a controller (Port0HadController), but it gets nothing back unless the other port had
						// one to swap: then it is KEYBOARD ONLY and borrows nothing (item X'); with a controller back it
						// reads that one.
						if (i == 0)
						{
							_port0KeyboardOnly = old < 0;
							if (Connected(xinputIndex))
								_port0HadController = true;
						}
						Log?.Invoke($"[setup] {Ports[i]}");
						TellSlots(i);
					}
			_ports[port].XInputIndex = xinputIndex;
			_auto[port] = false;
			if (port == 0)
			{
				_port0KeyboardOnly = xinputIndex < 0;
				_covered = false;
			}
			if (port == 0 && xinputIndex >= 0)
				_port0HadController = true;
			Log?.Invoke($"[setup] {Ports[port]}");
			TellSlots(port);
			return true;
		}

		public bool SetFighter(int port, int charKind, int costume)
		{
			if (!Valid(port) || charKind < -1 || charKind > 25 || costume < 0)
				return false;
			_ports[port].CharKind = charKind;
			_ports[port].Costume = charKind < 0 ? 0 : costume;
			return true;
		}

		public bool SetCpuLevel(int port, int level)
		{
			if (!Valid(port) || level < 1 || level > 9 || _ports[port].Kind != PortKind.Cpu)
				return false;
			_ports[port].CpuLevel = level;
			return true;
		}

		public int PadOf(int port) => Valid(port) && _ports[port].Kind == PortKind.Human ? _ports[port].XInputIndex : -1;

		public PortKind KindOf(int port) => Valid(port) ? _ports[port].Kind : PortKind.Closed;

		public GamepadSample ReadSample(int port)
		{
			int i = PadOf(port);
			return i < 0 ? default : MeleeGamepads.Get(i);
		}

		public MeleePad ReadPad(int port)
		{
			GamepadSample s = ReadSample(port);
			return s.Connected ? GamepadMapping.ToMeleePad(s, _layout?.Invoke() ?? ButtonMap.Default) : new MeleePad();
		}

		public void HoldControllers() => MeleeGamepads.Hold();

		public void ReleaseControllers() => MeleeGamepads.Unhold();

		public bool RequestStart(out string why)
		{
			why = null;
			if (ParticipantCount == 0)
				why = "every port is closed";
			for (int i = 0; i < PortCount && why == null; i++)
			{
				PortBinding p = _ports[i];
				if (p.Kind == PortKind.Closed)
					continue;
				if (p.CharKind < 0)
					why = $"port {i + 1} has no fighter";
				else if (p.Kind == PortKind.Cpu && !CpuSupported)
					why = $"port {i + 1} is a CPU and the engine has no CPU slots yet (mtb_set_slot_cpu)";
			}
			if (why == null && StartRequested == null)
				why = "no match starter is registered yet (multiplayer part 4)";
			if (why != null)
			{
				Log?.Invoke("[setup] start refused: " + why);
				return false;
			}
			Log?.Invoke("[setup] start requested: " + Describe());
			StartRequested?.Invoke(this);
			return true;
		}

		private int FreeConnectedPad()
		{
			for (int i = 0; i < MeleeGamepads.PrimaryPads; i++)
				if (Connected(i) && !HeldByHuman(i))
					return i;
			return -1;
		}

		/// <summary>
		/// Port 0 turned Human again (from CPU or NA): a free connected controller if port 0 has had one in this world
		/// (most likely its own); a port 0 that never had one takes no other index (N1). Else controller 0 while no other
		/// Human port holds it (the PC port's keyboard + controller 0; not connected yet = for a controller switched on
		/// later), else the keyboard alone (-1).
		/// </summary>
		private int Port0PadWhenHuman()
		{
			if (_port0KeyboardOnly)
				return -1;   // left keyboard only by the select screen (item X'): not even controller 0 comes back by itself
			if (_screenUp && !Port0HadController)
				return -1; // screen-keyboard-again: door to CPU and back with the screen up, still nobody's index
			int k = Port0HadController ? FreeConnectedPad() : -1;
			if (k < 0 && !HeldByHuman(0))
				k = 0;
			if (Connected(k))
				_port0HadController = true;
			return k;
		}

		/// <summary>
		/// Everything the select screen can change in this setup before a match starts: every port (kind, controller,
		/// fighter, costume, CPU level), the auto / pinned flags, the controllers seen, and port 0's controller history and
		/// keyboard-only state. Opaque. Not the CPU support (the match starter's, not the screen's).
		/// </summary>
		public sealed class State
		{
			internal readonly PortBinding[] Ports = new PortBinding[PortCount];
			internal readonly bool[] Auto = new bool[PortCount];
			internal int SeenMask;
			internal bool Port0HadController, Port0KeyboardOnly;
			internal bool Following, Covered;
			internal readonly long[] SlotPlayer = new long[PortCount];
			internal object Slots;
		}

		/// <summary>A copy of what the select screen can change (a transaction's snapshot: Common/Terrasmash/AnchorFlowSystem).</summary>
		public State Capture()
		{
			var s = new State { SeenMask = _seenMask, Port0HadController = _port0HadController, Port0KeyboardOnly = _port0KeyboardOnly,
				Following = _following, Covered = _covered, Slots = Slots?.Save() };
			Array.Copy(_slotPlayer, s.SlotPlayer, PortCount);
			Array.Copy(_ports, s.Ports, PortCount);
			Array.Copy(_auto, s.Auto, PortCount);
			return s;
		}

		/// <summary>
		/// Puts back a <see cref="Capture"/>: a transaction that ended without a match start (review R1 finding 2: joins, door
		/// changes and controller swaps made on the select screen are undone, a controller handed from P1 to another door goes
		/// back to P1). The next <see cref="Refresh"/> follows any controller that changed since, as it would have.
		/// The slots go back with the ports, so a player who joined there can join again; what the player set on the Controllers screen
		/// meanwhile stays, and the ports take it.
		/// </summary>
		public void Restore(State s)
		{
			if (s == null)
				return;
			int joined = 0;   // the controllers players 2-4 hold now: joined on the screens whose changes are undone
			for (int p = 1; p < PortCount; p++)
				if (_ports[p].Kind == PortKind.Human && _ports[p].XInputIndex >= 0)
					joined |= 1 << _ports[p].XInputIndex;
			Array.Copy(s.Ports, _ports, PortCount);
			Array.Copy(s.Auto, _auto, PortCount);
			_seenMask = s.SeenMask;
			_port0HadController = s.Port0HadController;
			_port0KeyboardOnly = s.Port0KeyboardOnly;
			_covered = s.Covered;
			Slots?.Load(s.Slots); // restore-slots
			_following = SlotsInCharge;   // the ports of a session nobody had set are as if they had followed empty slots: only a slot with a player changes one
			for (int p = 0; p < PortCount; p++)
				_slotPlayer[p] = s.Following ? s.SlotPlayer[p] : 0;
			FollowSlots();
			// A port 0 that never had a controller does not get, by the snapshot's index, the one a friend joined with.
			if (!SlotsInCharge && !_port0HadController && _ports[0].Kind == PortKind.Human && _ports[0].XInputIndex >= 0
			    && (joined & (1 << _ports[0].XInputIndex)) != 0)
				_ports[0].XInputIndex = IndexForPort0(joined); // restore-p1-joined
			Log?.Invoke("[setup] restored (a select screen closed without a start): " + Describe());
		}

		public string Describe()
		{
			PortBinding[] ports = Ports;
			string s = "";
			foreach (PortBinding p in ports)
				s += (s.Length == 0 ? "" : "; ") + p;
			return $"{s} | participants {ParticipantCount}, arena rules {ArenaRules}";
		}
	}
}
