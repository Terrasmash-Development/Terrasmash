// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace MeleeTerraria.Common.Input
{
	/// <summary>Where the controllers come from. The game uses <see cref="SystemGamepadSource"/>; tests inject a fake.</summary>
	public interface IGamepadSource
	{
		/// <summary>Reads all four indices into <paramref name="pads"/> (length 4) and says which route answered.</summary>
		GamepadRoute ReadAll(GamepadSample[] pads, ulong tick);
	}

	/// <summary>
	/// The reader beyond <see cref="IGamepadSource"/> (dual reader, R8-1): besides the primary list it hands over SDL's own devices that sit
	/// BESIDE XInput's list, and the hard keys (SDL's instance ids) of every controller it read through SDL.
	/// </summary>
	public interface IDualPadSource : IGamepadSource
	{
		/// <summary>
		/// Of the last ReadAll: SDL's own devices beside XInput's list go to <c>pads[PrimaryPads + j]</c> (j: the FNA index) and set bit j of the
		/// mask returned; <c>keys[i]</c> (index i of the whole inventory): SDL's instance id + 1 of the controller read through SDL there, else 0.
		/// </summary>
		int ReadExtras(GamepadSample[] pads, long[] keys);

		/// <summary>What SDL said of the controllers FNA opened in the last read, one line; it changes only when something SDL says changed (to log it).</summary>
		string Notes { get; }
	}

	/// <summary>
	/// XInput AND SDL, every tick, de-duplicated by FACTS only (dual reader, R8-1; before, ONE path at a time: while any XInput pad existed an
	/// SDL-only pad such as a DualSense with Steam Input off was never read).
	///  - XInput users 0..3 are read as before (an empty user is asked again only every <see cref="RecheckDisconnectedMs"/> ms: XInputGetState on
	///    an empty slot is the slow call; timed with a MONOTONIC clock, Environment.TickCount64: Terraria sets GameUpdateCount back to 0 at every
	///    world load, so a deadline in game ticks could freeze a slot for hours, verification H2).
	///  - FNA (SDL) with <see cref="GamePadDeadZone.None"/> is read too, and each SDL view is classified by what SDL itself says (<see cref="SdlView"/>):
	///    a view whose path is "XInput#n" is the SAME device as XInput user n (that user is asked at once, never waited for), a view SDL proves
	///    to be an XInput device without naming the user (the "IG_" interface, the raw input driver) is one XInput lists, so neither is an entry
	///    of its own; everything else SDL opened itself (HIDAPI, DirectInput...) is its own entry. No timer, no comparison of what the pads press.
	///  - While XInput has controllers the primary list (indices 0..3) is XInput's and SDL's own devices are the EXTRAS (index 4 + FNA index,
	///    <see cref="IDualPadSource.ReadExtras"/>); while it has none, SDL's own devices ARE the primary list (index = FNA index), exactly as
	///    before. A machine without XInput reads everything through SDL.
	///  - A view SDL cannot be asked about (<see cref="SdlViewKind.Unknown"/>: no bridge, no path, no driver) keeps the old rule, the only
	///    one left that waits: it is hidden while XInput has controllers, and with none it is a SUSPECT (an XInput controller whose slot waits for
	///    its recheck): every XInput slot is asked at once, again every <see cref="SuspectRecheckMs"/> ms, the controllers read as absent (route
	///    None, never FNA) and only after <see cref="FnaGraceMs"/> without an XInput answer is that set of SDL controllers accepted as SDL-only.
	/// The readers, the clock and SDL's answers are injectable so the synthetic tests can drive this class without hardware.
	/// </summary>
	public sealed class SystemGamepadSource : IDualPadSource
	{
		public const long RecheckDisconnectedMs = 500;

		/// <summary>While a controller is a suspect (FNA shows it, XInput not yet), every XInput slot is asked this often.</summary>
		public const long SuspectRecheckMs = 50;

		/// <summary>How long a suspect waits for XInput before it is accepted as an SDL-only controller (FNA route).</summary>
		public const long FnaGraceMs = 500;

		public delegate bool TryReadFn(int index, out GamepadSample sample);

		private readonly long[] _nextCheckMs = new long[XInputNative.MaxUsers];
		private readonly GamepadSample[] _fnaPads = new GamepadSample[XInputNative.MaxUsers];
		private readonly SdlView[] _views = new SdlView[XInputNative.MaxUsers];
		private readonly GamepadSample[] _extras = new GamepadSample[XInputNative.MaxUsers];
		private readonly long[] _keys = new long[PadDeviceTracker.Slots];
		private readonly Func<bool> _xinputAvailable;
		private readonly TryReadFn _xinput, _fna;
		private readonly Func<long> _clockMs;
		private readonly ISdlViews _sdl;
		private readonly ControllerRawInput[] _xRaw = new ControllerRawInput[XInputNative.MaxUsers];
		private readonly short[][] _xCenter = new short[XInputNative.MaxUsers][];
		private readonly ControllerProfile[] _xProfiles = new ControllerProfile[XInputNative.MaxUsers];

		/// <summary>FNA indices (SDL's views SDL cannot be asked about) accepted as SDL-only controllers (XInput was asked on every slot and did not see them).</summary>
		private int _fnaAccepted;

		/// <summary>This read's FNA views by kind (bit = FNA index): all of them connected, XInput user n, XInput by interface, SDL's own, unknown.</summary>
		private int _fnaMask, _userMask, _backedMask, _ownMask, _unknownMask;

		/// <summary>SDL's own devices beside XInput's list in this read (bit = FNA index).</summary>
		private int _extraMask;

		/// <summary>Pacing of the extra asks of XInput (polling cadence only; it decides nothing about who a controller is): when SDL names an XInput user or shows an XInput device the list lacks.</summary>
		private readonly long[] _forcedNextMs = new long[XInputNative.MaxUsers];
		private long _nextForcedMs, _forcedGapMs = SuspectRecheckMs;
		private long _notesSignature = -1;
		private string _notes = "";

		/// <summary>
		/// The last read answered None only because it waits for XInput to explain FNA's controllers (a suspect): the controllers were
		/// hidden, not gone. terrarian-p1 round 7: the device tracker counts that read as unobserved, not as "every controller left".
		/// </summary>
		public bool Waiting { get; private set; }

		/// <summary>FNA indices XInput has not explained yet; since when, and when XInput is asked again.</summary>
		private int _suspectMask;
		private long _suspectSinceMs, _suspectNextMs;

		public string Notes => _notes;

		/// <summary>The real controllers: XInputGetState, FNA's GetState(i, None), Environment.TickCount64, and what SDL says of each FNA controller.</summary>
		public SystemGamepadSource() : this(() => XInputNative.Available, XInputNative.TryRead, TryReadFna, () => Environment.TickCount64, SdlPads.Instance)
		{
		}

		/// <param name="sdl">What SDL says of each FNA controller; null: SDL is never asked (every view is Unknown: the old single-path rule).</param>
		public SystemGamepadSource(Func<bool> xinputAvailable, TryReadFn xinput, TryReadFn fna, Func<long> clockMs, ISdlViews sdl = null)
		{
			_xinputAvailable = xinputAvailable;
			_xinput = xinput;
			_fna = fna;
			_clockMs = clockMs;
			_sdl = sdl;
		}

		public GamepadRoute ReadAll(GamepadSample[] pads, ulong tick)
		{
			Waiting = false;
			_extraMask = 0;
			Array.Clear(_keys);
			_fnaMask = _userMask = _backedMask = _ownMask = _unknownMask = 0;
			long now = _clockMs();
			bool xinput = _xinputAvailable();
			if (_sdl != null)
				LookAtSdl();   // SDL's views first: the XInput users they name are asked at once

			int forced = 0;
			for (int i = 0; i < XInputNative.MaxUsers; i++)
				if ((_userMask & (1 << i)) != 0)
					forced |= 1 << _views[i].XInputUser;   // dr-ask-named: SDL shows "XInput#n" before our recheck of user n would find it
			bool anyX = xinput && ReadXInput(pads, now, ignoreThrottle: false, forced);
			if (xinput && _backedMask != 0 && ConnectedUsers(pads) < PopCount(_userMask | _backedMask))
			{
				// SDL shows an XInput device (by interface, user unknown) that XInput has not listed yet: ask every user now, as often as the
				// suspects at first and less and less often if XInput keeps not listing it (a fifth XInput device) - a polling cadence, nothing more
				if (now - _nextForcedMs >= 0)
				{
					_nextForcedMs = now + _forcedGapMs;
					_forcedGapMs = Math.Min(_forcedGapMs * 2, RecheckDisconnectedMs);
					anyX = ReadXInput(pads, now, ignoreThrottle: true, 0);
				}
			}
			else
				_forcedGapMs = SuspectRecheckMs;
			if (anyX)
			{
				_suspectMask = 0;
				BuildExtras();
				return GamepadRoute.XInput;
			}

			// XInput reports no controller (its connected slots are none; its empty slots were asked or are waiting).
			if (_sdl == null)
				LookAtSdl();   // the old rule: FNA is read only when XInput sees no controller
			if (_fnaMask == 0)
			{
				_fnaAccepted = 0;
				_suspectMask = 0;
				Array.Clear(pads, 0, XInputNative.MaxUsers);
				return GamepadRoute.None;
			}
			// SDL's own devices (and every view when this machine has no XInput) are the primary list at once. The views SDL PROVES are XInput
			// devices are not: XInput was asked for them and lists none, so there is nothing to play with (no timer decides it).
			int show = _ownMask;   // dr-own-primary
			if (!xinput)
				show |= _fnaMask; // dr-no-xinput
			bool held = false;
			if (xinput && _unknownMask != 0)
			{
				int unexplained = _unknownMask & ~_fnaAccepted;
				if (unexplained != 0)
				{
					// N5: maybe an XInput controller whose slot is waiting for its recheck. Ask XInput on every slot now.
					if (unexplained != _suspectMask)
					{
						_suspectMask = unexplained;
						_suspectSinceMs = now;
						_suspectNextMs = now;
					}
					if (now - _suspectNextMs >= 0)
					{
						_suspectNextMs = now + SuspectRecheckMs;
						if (ReadXInput(pads, now, ignoreThrottle: true, 0))
						{
							_suspectMask = 0;
							BuildExtras();
							return GamepadRoute.XInput;
						}
					}
					if (now - _suspectSinceMs < FnaGraceMs)
						held = true;
					else
						_suspectMask = 0;
				}
				if (!held)
				{
					_fnaAccepted = _unknownMask;
					show |= _unknownMask;
				}
			}
			else if (xinput)
			{
				_suspectMask = 0;
				_fnaAccepted = 0;
			}
			if (show == 0)
			{
				Array.Clear(pads, 0, XInputNative.MaxUsers);
				Waiting = held;
				return GamepadRoute.None;
			}
			for (int i = 0; i < XInputNative.MaxUsers; i++)
			{
				bool on = (show & (1 << i)) != 0;
				pads[i] = on ? _fnaPads[i] : default;
				_keys[i] = on ? _views[i].Key : 0;
			}
			return GamepadRoute.Fna;
		}

		public int ReadExtras(GamepadSample[] pads, long[] keys)
		{
			for (int j = 0; j < XInputNative.MaxUsers; j++)
				if ((_extraMask & (1 << j)) != 0)
					pads[PadDeviceTracker.PrimaryPads + j] = _extras[j];
			if (keys != null)
				Array.Copy(_keys, keys, Math.Min(_keys.Length, keys.Length));
			return _extraMask;
		}

		/// <summary>SDL's own devices go beside XInput's list (index 4 + FNA index), each with its instance id as the key the tracker follows.</summary>
		private void BuildExtras()
		{
			for (int j = 0; j < XInputNative.MaxUsers; j++)
			{
				if ((_ownMask & (1 << j)) == 0) // dr-extra-own
					continue;
				_extras[j] = _fnaPads[j];
				_extraMask |= 1 << j;
				_keys[PadDeviceTracker.PrimaryPads + j] = _views[j].Key;
			}
		}

		/// <summary>FNA's four controllers and what SDL says of each (nothing when SDL is never asked: every view is Unknown).</summary>
		private void LookAtSdl()
		{
			for (int i = 0; i < XInputNative.MaxUsers; i++)
			{
				_fnaPads[i] = default;
				_views[i] = default;
				if (!_fna(i, out GamepadSample s))
					continue;
				_fnaPads[i] = s;
				_views[i] = _sdl != null ? _sdl.View(i) : default;
			}
			if (_sdl is SdlPads native)
				native.Fill(_fnaPads, _views);
			long signature = 0;
			for (int i = 0; i < XInputNative.MaxUsers; i++)
			{
				signature <<= 12;
				if (!_fnaPads[i].Connected)
					continue;
				_fnaMask |= 1 << i;
				SdlView v = _views[i];
				signature |= 0x800L | (long)(byte)v.Kind << 8 | (byte)Math.Min(255L, v.Instance + 1);
				switch (v.Kind)
				{
					case SdlViewKind.XInputUser:
						_userMask |= 1 << i;
						break;
					case SdlViewKind.XInputBacked:
						_backedMask |= 1 << i;
						break;
					case SdlViewKind.Independent:
						_ownMask |= 1 << i;
						break;
					default:
						_unknownMask |= 1 << i; // dr-unknown
						break;
				}
			}
			if (signature != _notesSignature)
			{
				_notesSignature = signature;
				var text = new System.Text.StringBuilder();
				for (int i = 0; i < XInputNative.MaxUsers; i++)
					if ((_fnaMask & (1 << i)) != 0)
						text.Append(text.Length == 0 ? "" : "; ").Append("SDL view ").Append(i).Append(" (instance ").Append(_views[i].Instance).Append("): ").Append(_views[i]);
				_notes = text.ToString();
			}
		}

		private static int PopCount(int mask)
		{
			int n = 0;
			for (; mask != 0; mask &= mask - 1)
				n++;
			return n;
		}

		private static int ConnectedUsers(GamepadSample[] pads)
		{
			int n = 0;
			for (int i = 0; i < XInputNative.MaxUsers; i++)
				if (pads[i].Connected)
					n++;
			return n;
		}

		/// <summary>XInput slots 0..3 into <paramref name="pads"/>; empty slots wait for their recheck unless told otherwise or named in <paramref name="forceMask"/>.</summary>
		private bool ReadXInput(GamepadSample[] pads, long now, bool ignoreThrottle, int forceMask)
		{
			bool any = false;
			for (int i = 0; i < XInputNative.MaxUsers; i++)
			{
				pads[i] = default;
				bool named = (forceMask & (1 << i)) != 0 && now - _forcedNextMs[i] >= 0;   // a named user that did not answer is asked again every SuspectRecheckMs only
				if (!ignoreThrottle && !named && now - _nextCheckMs[i] < 0)
					continue;
				if (_xinput(i, out GamepadSample s))
				{
					if (_sdl is SdlPads && ControllerProfiles.Active.HasXInput)
					{
						ControllerProfile profile = ControllerProfiles.Active.Find(ControllerSetupDevice.XInputModel(i));
						if (profile != null)
						{
							var raw = _xRaw[i] ??= new ControllerRawInput();
							raw.FromXInput(s);
							if (profile != _xProfiles[i] || _xCenter[i] == null)
								_xCenter[i] = (short[])raw.Axes.Clone();
							s = profile.Sample(raw, _xCenter[i], gameCube: false);
						}
						_xProfiles[i] = profile;
					}
					pads[i] = s;
					any = true;
					_nextCheckMs[i] = 0;
				}
				else
				{
					_xCenter[i] = null;
					_nextCheckMs[i] = now + RecheckDisconnectedMs;
					if ((forceMask & (1 << i)) != 0)
						_forcedNextMs[i] = now + SuspectRecheckMs;
				}
			}
			return any;
		}

		/// <summary>FNA's GamePad.GetState(i, GamePadDeadZone.None); false when not connected or when FNA throws.</summary>
		public static bool TryReadFna(int index, out GamepadSample sample)
		{
			sample = default;
			GamePadState st;
			try
			{
				st = GamePad.GetState((PlayerIndex)index, GamePadDeadZone.None);
			}
			catch (Exception)
			{
				return false;
			}
			if (!st.IsConnected)
				return false;
			sample = FromFna(st);
			return true;
		}

		/// <summary>FNA's state (already -1..1, +Y up, triggers 0..1 with GamePadDeadZone.None) -> a sample.</summary>
		public static GamepadSample FromFna(in GamePadState st)
		{
			GamepadButtons b = GamepadButtons.None;
			if (st.Buttons.A == ButtonState.Pressed) b |= GamepadButtons.A;
			if (st.Buttons.B == ButtonState.Pressed) b |= GamepadButtons.B;
			if (st.Buttons.X == ButtonState.Pressed) b |= GamepadButtons.X;
			if (st.Buttons.Y == ButtonState.Pressed) b |= GamepadButtons.Y;
			if (st.Buttons.LeftShoulder == ButtonState.Pressed) b |= GamepadButtons.LeftShoulder;
			if (st.Buttons.RightShoulder == ButtonState.Pressed) b |= GamepadButtons.RightShoulder;
			if (st.Buttons.Start == ButtonState.Pressed) b |= GamepadButtons.Start;
			if (st.Buttons.Back == ButtonState.Pressed) b |= GamepadButtons.Back;
			if (st.Buttons.LeftStick == ButtonState.Pressed) b |= GamepadButtons.LeftStick;
			if (st.Buttons.RightStick == ButtonState.Pressed) b |= GamepadButtons.RightStick;
			if (st.DPad.Up == ButtonState.Pressed) b |= GamepadButtons.DPadUp;
			if (st.DPad.Down == ButtonState.Pressed) b |= GamepadButtons.DPadDown;
			if (st.DPad.Left == ButtonState.Pressed) b |= GamepadButtons.DPadLeft;
			if (st.DPad.Right == ButtonState.Pressed) b |= GamepadButtons.DPadRight;
			return new GamepadSample
			{
				Connected = true,
				LeftX = Math.Clamp(st.ThumbSticks.Left.X, -1f, 1f),
				LeftY = Math.Clamp(st.ThumbSticks.Left.Y, -1f, 1f),
				RightX = Math.Clamp(st.ThumbSticks.Right.X, -1f, 1f),
				RightY = Math.Clamp(st.ThumbSticks.Right.Y, -1f, 1f),
				LeftTrigger = Math.Clamp(st.Triggers.Left, 0f, 1f),
				RightTrigger = Math.Clamp(st.Triggers.Right, 0f, 1f),
				Buttons = b,
			};
		}
	}

	/// <summary>
	/// The controllers, read ONCE per game tick (the first caller of <see cref="Poll"/> in a tick reads, the others
	/// get the same samples), on the game thread, right before the engine step that consumes them
	/// (docs/HUD_CONTROLS.md 2.8: one sample per step). Terraria-free (FNA only).
	///
	/// Dual reader (R8-1): the controller INDICES are 0..7. 0..3 are the PRIMARY list, as before: XInput user i while XInput has controllers,
	/// else SDL's order. 4..7 are SDL's own devices BESIDE XInput's list (index 4 + the FNA index): a DualSense with Steam Input off, an 8BitDo in
	/// Switch mode, a GameCube adapter. Two views of ONE device are one entry (<see cref="SystemGamepadSource"/>: SDL's path "XInput#n" is XInput
	/// user n). Two APIs, two ways to ask about an index:
	///  - PUBLISHED (<see cref="IsConnected"/>, <see cref="Get"/>, <see cref="ConnectedMask"/>): what plays. The primary list always; an extra only while
	///    its device holds a slot of the Controllers screen (<see cref="Admitted"/>). So an entry nobody assigned never drives a fighter, a
	///    menu, a prompt or the pause: at worst it is an extra entry the player can join with (and P1 remove with its X).
	///  - PRESENT (<see cref="IsPresent"/>, <see cref="GetRaw"/>, <see cref="PresentMask"/>, <see cref="Devices"/>): every entry, the unassigned
	///    ones too. Only the Controllers screen and the slots read this: they have to see a controller to let it join.
	/// </summary>
	public static class MeleeGamepads
	{
		/// <summary>The controller indices: 0..3 the primary list (<see cref="PrimaryPads"/>), 4..7 SDL's own devices beside XInput's list.</summary>
		public const int MaxPads = PadDeviceTracker.Slots;

		/// <summary>The primary list, indices 0..3: what the match setup's automatic rules (one controller, one port) know.</summary>
		public const int PrimaryPads = PadDeviceTracker.PrimaryPads;

		private static readonly GamepadSample[] _pads = new GamepadSample[MaxPads];
		private static readonly GamepadSample[] _primary = new GamepadSample[PrimaryPads];
		private static readonly long[] _keys = new long[MaxPads];
		private static int _primaryMask, _extraMask;
		private static ulong _polledTick = ulong.MaxValue;
		private static long _polledAtMs = long.MinValue;

		/// <summary>The cache of one tick is trusted only this long (GameUpdateCount restarts at 0 in every world).</summary>
		public const long PollCacheMs = 100;

		/// <summary>Monotonic milliseconds for the poll cache; tests replace it.</summary>
		public static Func<long> ClockMs = () => Environment.TickCount64;

		/// <summary>
		/// The game window has the focus (the mod sets it to Main.hasFocus). While it returns false the controllers are
		/// NOT read, like Terraria's own GamePadInput (it returns early when the game is not active): every connected
		/// controller reads neutral and stays "connected", so no port is reassigned just because the window lost the
		/// focus (verification H5). Null = always focused (tests).
		/// </summary>
		public static Func<bool> Focused;

		/// <summary>False on the ticks the window had no focus (the samples are neutral).</summary>
		public static bool LastPollFocused { get; private set; } = true;
		private static GamepadRoute _lastLoggedRoute = (GamepadRoute)(-1);
		private static int _lastLoggedMask = -1;
		private static string _lastLoggedNotes = "";

		/// <summary>The real controllers by default; tests replace it (and call <see cref="ResetForTests"/>).</summary>
		public static IGamepadSource Source = new SystemGamepadSource();

		/// <summary>One line per route or connection change, in English (the mod sends it to client.log).</summary>
		public static Action<string> Log;

		/// <summary>
		/// The device of an SDL pad holds a slot of the Controllers screen: it plays, wherever it is listed. The mod sets it (ControllerSlotsSystem);
		/// null: no SDL pad plays by a slot (they are still present for the screen that lets them join).
		/// </summary>
		public static Func<long, bool> Admitted;

		/// <summary>
		/// Round 2 (Sol S1): the slots are NOT in charge yet (nobody changed anything on the Controllers screen). Then an SDL pad that was BORN on the
		/// primary list (it appeared while XInput had no controller: the old single-path case) plays by the old automatic rules without a slot.
		/// Any other SDL pad, and every SDL pad once the slots are in charge, plays only while it holds a slot. Null: the slots are not in charge.
		/// </summary>
		public static Func<bool> LegacyRules;

		/// <summary>The API that read the primary list this tick (XInput, or FNA while XInput has no controller).</summary>
		public static GamepadRoute Route { get; private set; }

		/// <summary>The API that reads controller <paramref name="index"/>: the primary list's, SDL for the extras; None when none is present there.</summary>
		public static GamepadRoute RouteOf(int index) => !IsPresent(index) ? GamepadRoute.None : index >= PrimaryPads ? GamepadRoute.Fna : Route;

		/// <summary>The FNA index of controller <paramref name="index"/> when SDL reads it (the extras are 4 + the FNA index; the primary list on the FNA route is the FNA index).</summary>
		public static int FnaIndexOf(int index)
		{
			int slot = index >= PrimaryPads ? index - PrimaryPads : index;
			return RouteOf(index) == GamepadRoute.Fna && SdlPads.Instance.IsDirect(slot) ? -1 : slot;
		}

		/// <summary>Bit i set: controller i is connected AND plays (<see cref="IsConnected"/>).</summary>
		public static int ConnectedMask
		{
			get
			{
				int mask = 0;
				for (int i = 0; i < MaxPads; i++)
					if (Published(i)) // dr-mask
						mask |= 1 << i;
				return mask;
			}
		}

		/// <summary>Bit i set: controller i is connected, assigned or not (the Controllers screen and the slots).</summary>
		public static int PresentMask => _primaryMask | _extraMask;

		// ---------------------------------------------------------------- terrarian-p1 round 7: each controller's real device

		private static readonly PadDeviceTracker _devices = new();
		private static readonly long[] _loggedDevice = new long[MaxPads];

		/// <summary>Who tells a controller's identity: the system (XInput's ids, FNA's GUID, Steam's slots); tests replace it.</summary>
		public static IPadIdentifier Identifier = SystemIdentifier();

		/// <summary>
		/// Which device sits on each index (PadDeviceTracker): a player's controller is kept by device, not by index. Dual reader: every PRESENT
		/// entry has one, the unassigned extras too (the Controllers screen lists them and lets them join).
		/// </summary>
		public static IPadDeviceView Devices => _devices;

		/// <summary>
		/// The identity of controller <paramref name="index"/>: vendor and product, the real controller behind Steam's virtual pad,
		/// IsSteamVirtual, IsNintendo (PadIdentity). Unknown when it is not present or the system does not say.
		/// </summary>
		public static PadIdentity IdentityOf(int index) => IsPresent(index) ? _devices.IdentityAt(index) : PadIdentity.Unknown();

		/// <summary>The device on controller <paramref name="index"/> (0: none).</summary>
		public static long DeviceAt(int index) => IsPresent(index) ? _devices.DeviceAt(index) : 0;

		/// <summary>
		/// The device a Start may confirm on controller <paramref name="index"/>: one its holder USED since it became that device (a press, a
		/// stick or a trigger past half). 0 otherwise: an index whose device changed since the player used it is never confirmed.
		/// </summary>
		public static long ConfirmableDevice(int index)
		{
			long device = DeviceAt(index);
			return _devices.Used(device) ? device : 0; // tp1-used
		}

		/// <summary>The system's identities: XInputGetCapabilitiesEx, FNA's GamePad.GetGUIDEXT, Steam's SteamVirtualGamepadInfo file.</summary>
		public static IPadIdentifier SystemIdentifier() => new PadIdentifier(XInputNative.TryGetCapabilitiesEx, FnaGuid, SteamVirtualPadFile.Slots, FnaHasStick);

		/// <summary>SDL gives the controller an analog stick (FNA's GamePad.GetCapabilities); true when FNA cannot say.</summary>
		private static bool FnaHasStick(int index)
		{
			try
			{
				return SdlPads.Instance.NativeHasStick(index) ?? GamePad.GetCapabilities((PlayerIndex)index).HasLeftXThumbStick;
			}
			catch (Exception)
			{
				return true;
			}
		}

		private static string FnaGuid(int index)
		{
			try
			{
				return SdlPads.Instance.NativeGuid(index) ?? GamePad.GetGUIDEXT((PlayerIndex)index);
			}
			catch (Exception)
			{
				return null;
			}
		}

		/// <summary>One log line per index whose device changed (its identity and number, and what SDL says of it).</summary>
		private static void LogDevices()
		{
			for (int i = 0; i < MaxPads; i++)
			{
				long d = _devices.DeviceAt(i);
				if (d == _loggedDevice[i])
					continue;
				_loggedDevice[i] = d;
				Log?.Invoke(d == 0 ? $"[input] controller {i}: none"
					: $"[input] controller {i}: {_devices.IdentityAt(i)} (device #{d}{(i >= PrimaryPads ? ", SDL's own device beside XInput's list: plays only in a slot" : "")})");
			}
		}

		public static bool AnyConnected => ConnectedMask != 0;

		private static int _holds;

		/// <summary>
		/// A screen that reads the controllers itself (the Melee select screen) holds them; GamepadCapture then keeps them
		/// away from Terraria even when no fighter is active. Counted; <see cref="Unhold"/> when it closes.
		/// </summary>
		public static void Hold() => _holds++;

		public static void Unhold()
		{
			if (_holds > 0)
				_holds--;
		}

		public static int Holds => _holds;

		/// <summary>Drops every hold (world exit).</summary>
		public static void ClearHolds() => _holds = 0;

		/// <summary>Reads the controllers unless they were already read in this tick.</summary>
		public static void Poll(ulong tick)
		{
			long now = ClockMs();
			if (tick == _polledTick && now - _polledAtMs >= 0 && now - _polledAtMs < PollCacheMs)
				return;
			Read(tick, now);
		}

		/// <summary>
		/// Reads the controllers NOW, whatever the per-tick cache holds: for a screen that runs while the world is
		/// paused (the select screen: GameUpdateCount stands still then, so <see cref="Poll"/> would serve the same
		/// samples for <see cref="PollCacheMs"/>). Focus-aware like <see cref="Poll"/>. It keeps the cache's tick, so a
		/// Poll of that tick right after (GamepadCapture in the same frame) gets these same samples: one read per frame.
		/// </summary>
		public static void PollFresh() => Read(_polledTick, ClockMs());

		/// <summary>
		/// The frame's one real read, for GamepadCapture at the start of Terraria's GamePadInput: reads NOW and keeps the
		/// read under <paramref name="tick"/>, so every later <see cref="Poll"/> of that tick gets these samples. While the
		/// world is paused GameUpdateCount stands still and Poll would serve a sample up to <see cref="PollCacheMs"/> old:
		/// the Start that closed Terraria's options window then looked let go and pressed again, and reopened it.
		/// </summary>
		public static void PollFrame(ulong tick) => Read(tick, ClockMs()); // pp-frame

		/// <summary>How many reads there have been: tells a screen whether somebody else read since it last looked (CssHost.Poll).</summary>
		public static long Reads { get; private set; }

		private static void Read(ulong tick, long now)
		{
			Reads++;
			_polledTick = tick;
			_polledAtMs = now;
			bool focused = Focused?.Invoke() ?? true;
			LastPollFocused = focused;
			if (!focused)
			{
				for (int i = 0; i < MaxPads; i++)
					_pads[i] = new GamepadSample { Connected = _pads[i].Connected, Labels = _pads[i].Labels };
				_devices.Missed();   // nothing is read now: the next read checks each device's identity
				return;
			}
			GamepadRoute route;
			bool failed = false, waiting = false;
			int extra = 0;
			try
			{
				Array.Clear(_keys);
				route = Source.ReadAll(_primary, tick);
				waiting = Source is SystemGamepadSource system && system.Waiting; // tp1-waiting
				Array.Clear(_pads);
				Array.Copy(_primary, _pads, PrimaryPads);
				if (Source is IDualPadSource dual && route == GamepadRoute.XInput)
					extra = dual.ReadExtras(_pads, _keys) << PrimaryPads;   // dr-extras: SDL's own devices beside XInput's list
				else if (Source is IDualPadSource keyed)
					keyed.ReadExtras(_pads, _keys);   // the primary list on the FNA route: only the keys
			}
			catch (Exception e)
			{
				Array.Clear(_pads);
				Array.Clear(_keys);
				extra = 0;
				route = GamepadRoute.None;
				failed = true;
				Log?.Invoke($"[input] reading the controllers failed ({e.GetType().Name}: {e.Message}); neutral pads this tick");
			}
			int mask = 0;
			for (int i = 0; i < PrimaryPads; i++)
				if (_pads[i].Connected)
					mask |= 1 << i;
			for (int i = PrimaryPads; i < MaxPads; i++)
				if ((extra & (1 << i)) == 0)
					_pads[i] = default;
			if (mask == 0)
				extra = 0;   // extras exist only beside a primary list on XInput
			_primaryMask = mask;
			_extraMask = extra;
			Route = mask == 0 ? GamepadRoute.None : route;
			int present = mask | extra;
			if (failed || waiting)
				_devices.Missed();
			else
			{
				SteamVirtualPadFile.Refresh();   // Steam's file as it is now: its virtual pads' real controllers (Astra review 7, R7-2)
				_devices.Observe(Route, present, _pads, now, Identifier, _keys);
				if (Log != null)
					LogDevices();
				// The user's rule (2026-10-23): a Nintendo or GameCube controller keeps its own letters; its buttons become positions here, once.
				for (int i = 0; i < MaxPads; i++)
					if (_pads[i].Connected && PadFaces.Apply(ref _pads[i], i, _devices.DeviceAt(i), _devices.IdentityAt(i))) // pf-apply
						Log?.Invoke($"[input] controller {i}: {_devices.IdentityAt(i)} -> {PadFaces.FaceOf(i)}");
			}
			if (Log != null)
			{
				string notes = (Source as IDualPadSource)?.Notes ?? "";
				if (Route != _lastLoggedRoute || present != _lastLoggedMask || notes != _lastLoggedNotes)
				{
					_lastLoggedRoute = Route;
					_lastLoggedMask = present;
					_lastLoggedNotes = notes;
					Log.Invoke($"[input] controllers: route {Describe(Route)}, connected {MaskText(mask)}{(extra != 0 ? ", beside XInput's list (SDL's own devices) " + MaskText(extra) : "")}"
					           + (notes.Length > 0 ? "; " + notes : ""));
				}
			}
			else
			{
				_lastLoggedRoute = Route;
				_lastLoggedMask = present;
			}
		}

		/// <summary>The sample of controller <paramref name="index"/> from the last poll (neutral if out of range, absent, or an SDL pad that is not admitted).</summary>
		public static GamepadSample Get(int index)
			=> Published(index) ? _pads[index] : default; // dr-get

		/// <summary>The sample of controller <paramref name="index"/> whether or not it plays (the Controllers screen: a controller has to be seen to join).</summary>
		public static GamepadSample GetRaw(int index)
			=> index >= 0 && index < PrimaryPads ? _pads[index] : IsPresent(index) ? _pads[index] : default; // dr-raw

		/// <summary>The controller is connected and plays (<see cref="Published"/>).</summary>
		public static bool IsConnected(int index) => Published(index);

		/// <summary>The controller is connected, assigned or not.</summary>
		public static bool IsPresent(int index) => index >= 0 && index < MaxPads && ((_primaryMask | _extraMask) & (1 << index)) != 0;

		/// <summary>
		/// Whether the controller on <paramref name="index"/> plays. Round 2 (Sol S1): by its DEVICE, never by the index range it sits in now.
		/// Round 3 (Sol S1, the bridge): and never by what SDL happens to say in this read - an SDL read without a key (the bridge failed) is judged
		/// by its device like any other.
		///  - XInput's users always play (the old list and its automatic rules).
		///  - An SDL pad, keyed or not, plays while its device holds a slot (<see cref="Admitted"/>: a slot assigned on the Controllers screen, P1's
		///    default one included); and, only while the slots are not in charge (no assignment was ever made: <see cref="LegacyRules"/>), when it was
		///    born on the primary list (<see cref="PadDeviceTracker.BornInPrimary"/>: the old single-path case, SDL's word or not). A pad that
		///    appeared beside XInput's list never gets the second reason, so when the last XInput pad leaves and it moves to the primary list it still
		///    does nothing until it joins. Once the slots are in charge an SDL pad nobody assigned waits, whatever the bridge says: it is present
		///    (the Controllers screen lists it and lets it join) and plays nothing.
		/// </summary>
		private static bool Published(int index)
		{
			if (index < 0 || index >= MaxPads || ((_primaryMask | _extraMask) & (1 << index)) == 0)
				return false;
			if (index < PrimaryPads && Route == GamepadRoute.XInput) // dr-xinput-users
				return true;
			long device = _devices.DeviceAt(index);
			if (device == 0)
				return false;
			Func<long, bool> admitted = Admitted;
			if (admitted != null && admitted(device)) // dr-admitted
				return true;
			return index < PrimaryPads && _devices.BornInPrimary(device) && (LegacyRules?.Invoke() ?? true); // dr-born
		}

		/// <summary>
		/// The controller of a fighter that wants <paramref name="preferred"/>: that index when it is connected and its
		/// bit is not in <paramref name="takenMask"/>, else the lowest connected index whose bit is not in
		/// <paramref name="takenMask"/>, else -1. A controller another player holds is never returned, not even as the
		/// preferred one (select screen hook 10, verification N1 / N-5: after the screen gave controller 0 to P2, port 0's
		/// fighter, which prefers 0, kept reading it too). With takenMask = 0 nothing changes: port 0's fighter in single
		/// player still gets a lone pad on XInput index 1 (it happens with virtual pads). Only controllers that PLAY are
		/// returned (an extra without a slot never is).
		/// </summary>
		public static int Resolve(int preferred, int takenMask = 0)
		{
			if (IsConnected(preferred) && (takenMask & (1 << preferred)) == 0)
				return preferred;
			for (int i = 0; i < MaxPads; i++)
				if (IsConnected(i) && (takenMask & (1 << i)) == 0)
					return i;
			return -1;
		}

		public static string Describe(GamepadRoute r) => r switch
		{
			GamepadRoute.XInput => $"XInput ({XInputNative.LibraryName})",
			GamepadRoute.Fna => "FNA GamePad.GetState with GamePadDeadZone.None (XInput sees no controller"
			                    + (XInputNative.Available ? ")" : $": {XInputNative.Unavailable})"),
			_ => "none",
		};

		public static string MaskText(int mask)
		{
			if (mask == 0)
				return "none";
			string s = "";
			for (int i = 0; i < MaxPads; i++)
				if ((mask & (1 << i)) != 0)
					s += (s.Length == 0 ? "" : ", ") + i;
			return s;
		}

		/// <summary>TEST ONLY: forget the cached tick and the logged state.</summary>
		public static void ResetForTests()
		{
			_polledTick = ulong.MaxValue;
			_polledAtMs = long.MinValue;
			LastPollFocused = true;
			_lastLoggedRoute = (GamepadRoute)(-1);
			_lastLoggedMask = -1;
			_lastLoggedNotes = "";
			Array.Clear(_pads);
			Array.Clear(_primary);
			Array.Clear(_keys);
			_primaryMask = _extraMask = 0;
			Route = GamepadRoute.None;
			_holds = 0;
			_devices.Forget();
			Array.Clear(_loggedDevice);
			PadFaces.ResetForTests();
		}
	}
}

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// terrarian-p1 rounds 7 and 8: Steam's SteamVirtualGamepadInfo file (its path is in that environment variable, which Steam sets when
	/// it launches the game), checked at every read of the controllers (<see cref="SteamPadFile"/>: read again when its stamp moved; no
	/// slots while it is being written or on any error, never the old ones).
	/// </summary>
	internal static class SteamVirtualPadFile
	{
		private static readonly string Path = SafePath();
		private static readonly SteamPadFile File = new(Stat, Read);

		/// <summary>The slots of the last check.</summary>
		public static IReadOnlyDictionary<int, SteamPadInfo> Slots() => File.Current;

		/// <summary>Once per read of the controllers, before their identities are asked.</summary>
		public static void Refresh()
		{
			if (Path != null)
				File.Check();
		}

		private static string SafePath()
		{
			try
			{
				string path = Environment.GetEnvironmentVariable("SteamVirtualGamepadInfo");
				return string.IsNullOrEmpty(path) ? null : path;
			}
			catch (Exception)
			{
				return null;
			}
		}

		private static bool Stat(out DateTime stamp, out long length)
		{
			var info = new FileInfo(Path);
			info.Refresh();
			stamp = info.Exists ? info.LastWriteTimeUtc : default;
			length = info.Exists ? info.Length : 0;
			return info.Exists;
		}

		private static byte[] Read() => System.IO.File.ReadAllBytes(Path);
	}

	/// <summary>
	/// Dual reader (R8-1): what SDL says of the device FNA opened on each PlayerIndex, so an SDL view of an XInput pad is told from an SDL-only
	/// controller. FNA keeps its SDL_GameController handles in SDL2_FNAPlatform.INTERNAL_devices (read by reflection); the device's path comes from
	/// SDL_GameControllerPath (SDL 2.24+, not in FNA's bindings: taken from the SDL2.dll the game already loaded; the installed one is 2.28.2) and
	/// its driver from byte 14 of the joystick GUID; the instance id (unique for the life of the process) is the hard key the device tracker
	/// follows. The rules that turn those facts into a kind are <see cref="SdlView.From"/> (tested). A missing FNA field is a permanent
	/// Unknown (the old single-path rule); an exception only blinds that index for a few reads (counted in reads, not in time).
	/// </summary>
	internal sealed class SdlPads : ISdlViews
	{
		public static readonly SdlPads Instance = new();

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		private delegate IntPtr PathFn(IntPtr gameController);

		[DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)]
		private static extern IntPtr GetModuleHandle(string name);

		/// <summary>After a failed call that index is not asked again for this many reads.</summary>
		private const int BackoffReads = 30;

		private FieldInfo _devices;
		private PathFn _path;
		private int _state;   // 0 not set up, 1 ready, -1 FNA's field is missing for good
		private readonly long[] _instance = { -1, -1, -1, -1 };
		private readonly SdlView[] _view = new SdlView[4];
		private readonly int[] _skip = new int[4];
		public readonly SdlControllerInventory Inventory = new();
		private bool _inventoryUnavailable;
		private int _wupMask;

		internal bool IsDirect(int index) => IsWup(index) || Inventory.IsDirect(index);
		internal string NativeGuid(int index) => IsWup(index) ? "7e053703" : Inventory.GuidAt(index);
		internal bool? NativeHasStick(int index) => IsWup(index) ? true : Inventory.HasStickAt(index);
		private bool IsWup(int index) => (uint)index < PadDeviceTracker.PrimaryPads && (_wupMask & (1 << index)) != 0;

		public void Fill(GamepadSample[] samples, SdlView[] views)
		{
			if (!_inventoryUnavailable && _state >= 0)
			{
				try
				{
					Inventory.Fill(samples, views);
				}
				catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
				{
					_inventoryUnavailable = true;
					MeleeGamepads.Log?.Invoke("[input] SDL controller inventory unavailable: " + e.Message);
				}
			}
			_wupMask = WinUsbGameCubeSource.Fill(samples, views);
		}

		public SdlView View(int index)
		{
			if ((uint)index >= 4)
				return default;
			if (_state == 0)
				Setup();
			if (_state < 0)
				return default;
			if (_skip[index] > 0)
			{
				_skip[index]--;
				return default;
			}
			try
			{
				if (_devices.GetValue(null) is not IntPtr[] devices || index >= devices.Length || devices[index] == IntPtr.Zero)
					return default;   // FNA has no handle there (it is not open, or just closed)
				IntPtr joystick = SDL2.SDL.SDL_GameControllerGetJoystick(devices[index]);
				if (joystick == IntPtr.Zero)
					return default;
				int instance = SDL2.SDL.SDL_JoystickInstanceID(joystick);
				if (_instance[index] == instance)
					return _view[index];   // a device keeps its path: asked once per instance
				byte[] guid = SDL2.SDL.SDL_JoystickGetGUID(joystick).ToByteArray();
				int driver = guid.Length == 16 ? guid[14] : -1;
				int vendor = guid.Length == 16 ? guid[4] | guid[5] << 8 : 0, product = guid.Length == 16 ? guid[8] | guid[9] << 8 : 0;   // SDL's GUID: vendor at 4, product at 8, little-endian
				string path = _path != null ? Marshal.PtrToStringUTF8(_path(devices[index])) : null;
				SdlView view = SdlView.From(path, driver, instance, vendor, product);
				_instance[index] = instance;
				_view[index] = view;
				return view;
			}
			catch (Exception)
			{
				_instance[index] = -1;
				_skip[index] = BackoffReads;
				return default;
			}
		}

		private void Setup()
		{
			try
			{
				FieldInfo field = typeof(GamePad).Assembly.GetType("Microsoft.Xna.Framework.SDL2_FNAPlatform")
					?.GetField("INTERNAL_devices", BindingFlags.NonPublic | BindingFlags.Static);
				if (field == null || field.FieldType != typeof(IntPtr[]))
				{
					_state = -1;
					return;
				}
				_devices = field;
				try
				{
					IntPtr sdl = OperatingSystem.IsWindows() ? GetModuleHandle("SDL2.dll") : IntPtr.Zero;
					if (sdl != IntPtr.Zero && NativeLibrary.TryGetExport(sdl, "SDL_GameControllerPath", out IntPtr fn))
						_path = Marshal.GetDelegateForFunctionPointer<PathFn>(fn);
				}
				catch (Exception)
				{
					_path = null;   // no path: the GUID's driver byte still says something
				}
				_state = 1;
			}
			catch (Exception)
			{
				_state = -1;
			}
		}
	}
}
