// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace MeleeTerraria.Common.Input
{
	/// <summary>Which API the four controllers were read through this tick.</summary>
	public enum GamepadRoute
	{
		/// <summary>No controller connected on either route.</summary>
		None,
		/// <summary>XInputGetState, user indices 0..3 (the preferred route).</summary>
		XInput,
		/// <summary>FNA's GamePad.GetState(i, GamePadDeadZone.None), SDL order (when XInput sees no controller).</summary>
		Fna,
	}

	/// <summary>Where the controllers come from. The game uses <see cref="SystemGamepadSource"/>; tests inject a fake.</summary>
	public interface IGamepadSource
	{
		/// <summary>Reads all four indices into <paramref name="pads"/> (length 4) and says which route answered.</summary>
		GamepadRoute ReadAll(GamepadSample[] pads, ulong tick);
	}

	/// <summary>
	/// XInput first; FNA with <see cref="GamePadDeadZone.None"/> only when XInput sees no controller (a pad SDL knows
	/// and XInput does not, e.g. a DualSense without Steam Input). A disconnected XInput slot is asked again only every
	/// <see cref="RecheckDisconnectedMs"/> ms (XInputGetState on an empty slot is the slow call), timed with a
	/// MONOTONIC clock (Environment.TickCount64): Terraria sets GameUpdateCount back to 0 at every world load
	/// (Main.ResetGameCounter), so a deadline in game ticks could freeze a slot for hours (verification H2).
	///
	/// An XInput controller is never read through FNA (verification N5). SDL also sees XInput controllers, in its own
	/// order, so when a lone XInput controller reconnected while its slot waited for the recheck, the route used to
	/// flip to FNA (another index: the ports could move) for up to 500 ms. Now a controller that FNA shows and XInput
	/// has not explained yet is a SUSPECT: every XInput slot is asked at once (throttle ignored), again every
	/// <see cref="SuspectRecheckMs"/> ms, and until XInput answers the controllers read as absent (route None, never
	/// FNA). Only after <see cref="FnaGraceMs"/> without an XInput answer is that set of FNA controllers accepted as
	/// SDL-only (route FNA); an accepted set (or a smaller one) is read through FNA at once from then on.
	/// The readers and the clock are injectable so the synthetic tests can drive this class without hardware.
	/// </summary>
	public sealed class SystemGamepadSource : IGamepadSource
	{
		public const long RecheckDisconnectedMs = 500;

		/// <summary>While a controller is a suspect (FNA shows it, XInput not yet), every XInput slot is asked this often.</summary>
		public const long SuspectRecheckMs = 50;

		/// <summary>How long a suspect waits for XInput before it is accepted as an SDL-only controller (FNA route).</summary>
		public const long FnaGraceMs = 500;

		public delegate bool TryReadFn(int index, out GamepadSample sample);

		private readonly long[] _nextCheckMs = new long[XInputNative.MaxUsers];
		private readonly GamepadSample[] _fnaPads = new GamepadSample[XInputNative.MaxUsers];
		private readonly Func<bool> _xinputAvailable;
		private readonly TryReadFn _xinput, _fna;
		private readonly Func<long> _clockMs;

		/// <summary>FNA indices accepted as SDL-only controllers (XInput was asked on every slot and did not see them).</summary>
		private int _fnaAccepted;

		/// <summary>FNA indices XInput has not explained yet; since when, and when XInput is asked again.</summary>
		private int _suspectMask;
		private long _suspectSinceMs, _suspectNextMs;

		/// <summary>The real controllers: XInputGetState, FNA's GetState(i, None), Environment.TickCount64.</summary>
		public SystemGamepadSource() : this(() => XInputNative.Available, XInputNative.TryRead, TryReadFna, () => Environment.TickCount64)
		{
		}

		public SystemGamepadSource(Func<bool> xinputAvailable, TryReadFn xinput, TryReadFn fna, Func<long> clockMs)
		{
			_xinputAvailable = xinputAvailable;
			_xinput = xinput;
			_fna = fna;
			_clockMs = clockMs;
		}

		public GamepadRoute ReadAll(GamepadSample[] pads, ulong tick)
		{
			long now = _clockMs();
			bool xinput = _xinputAvailable();
			if (xinput && ReadXInput(pads, now, ignoreThrottle: false))
			{
				_suspectMask = 0;
				return GamepadRoute.XInput;
			}

			// XInput reports no controller (its connected slots are none; its empty slots were asked or are waiting).
			int fnaMask = 0;
			for (int i = 0; i < XInputNative.MaxUsers; i++)
			{
				_fnaPads[i] = default;
				if (_fna(i, out GamepadSample s))
				{
					_fnaPads[i] = s;
					fnaMask |= 1 << i;
				}
			}
			if (fnaMask == 0)
			{
				_fnaAccepted = 0;
				_suspectMask = 0;
				Array.Clear(pads, 0, XInputNative.MaxUsers);
				return GamepadRoute.None;
			}
			if (xinput)
			{
				int unexplained = fnaMask & ~_fnaAccepted;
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
						if (ReadXInput(pads, now, ignoreThrottle: true))
						{
							_suspectMask = 0;
							return GamepadRoute.XInput;
						}
					}
					if (now - _suspectSinceMs < FnaGraceMs)
					{
						Array.Clear(pads, 0, XInputNative.MaxUsers);
						return GamepadRoute.None;
					}
					_suspectMask = 0;
				}
				_fnaAccepted = fnaMask;
			}
			Array.Copy(_fnaPads, pads, XInputNative.MaxUsers);
			return GamepadRoute.Fna;
		}

		/// <summary>XInput slots 0..3 into <paramref name="pads"/>; empty slots wait for their recheck unless told otherwise.</summary>
		private bool ReadXInput(GamepadSample[] pads, long now, bool ignoreThrottle)
		{
			bool any = false;
			for (int i = 0; i < XInputNative.MaxUsers; i++)
			{
				pads[i] = default;
				if (!ignoreThrottle && now - _nextCheckMs[i] < 0)
					continue;
				if (_xinput(i, out GamepadSample s))
				{
					pads[i] = s;
					any = true;
					_nextCheckMs[i] = 0;
				}
				else
					_nextCheckMs[i] = now + RecheckDisconnectedMs;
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
	/// The four controllers, read ONCE per game tick (the first caller of <see cref="Poll"/> in a tick reads, the others
	/// get the same samples), on the game thread, right before the engine step that consumes them
	/// (docs/HUD_CONTROLS.md 2.8: one sample per step). Index i is XInput user index i on the XInput route, SDL's
	/// order on the FNA route. Terraria-free (FNA only).
	/// </summary>
	public static class MeleeGamepads
	{
		public const int MaxPads = 4;

		private static readonly GamepadSample[] _pads = new GamepadSample[MaxPads];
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

		/// <summary>The real controllers by default; tests replace it (and call <see cref="ResetForTests"/>).</summary>
		public static IGamepadSource Source = new SystemGamepadSource();

		/// <summary>One line per route or connection change, in English (the mod sends it to client.log).</summary>
		public static Action<string> Log;

		public static GamepadRoute Route { get; private set; }

		/// <summary>Bit i set: controller i is connected.</summary>
		public static int ConnectedMask { get; private set; }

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

		/// <summary>Reads the four controllers unless they were already read in this tick.</summary>
		public static void Poll(ulong tick)
		{
			long now = ClockMs();
			if (tick == _polledTick && now - _polledAtMs >= 0 && now - _polledAtMs < PollCacheMs)
				return;
			Read(tick, now);
		}

		/// <summary>
		/// Reads the four controllers NOW, whatever the per-tick cache holds: for a screen that runs while the world is
		/// paused (the select screen: GameUpdateCount stands still then, so <see cref="Poll"/> would serve the same
		/// samples for <see cref="PollCacheMs"/>). Focus-aware like <see cref="Poll"/>. It keeps the cache's tick, so a
		/// Poll of that tick right after (GamepadCapture in the same frame) gets these same samples: one read per frame.
		/// </summary>
		public static void PollFresh() => Read(_polledTick, ClockMs());

		private static void Read(ulong tick, long now)
		{
			_polledTick = tick;
			_polledAtMs = now;
			bool focused = Focused?.Invoke() ?? true;
			LastPollFocused = focused;
			if (!focused)
			{
				for (int i = 0; i < MaxPads; i++)
					_pads[i] = new GamepadSample { Connected = _pads[i].Connected };
				return;
			}
			GamepadRoute route;
			try
			{
				route = Source.ReadAll(_pads, tick);
			}
			catch (Exception e)
			{
				Array.Clear(_pads);
				route = GamepadRoute.None;
				Log?.Invoke($"[input] reading the controllers failed ({e.GetType().Name}: {e.Message}); neutral pads this tick");
			}
			int mask = 0;
			for (int i = 0; i < MaxPads; i++)
				if (_pads[i].Connected)
					mask |= 1 << i;
			Route = mask == 0 ? GamepadRoute.None : route;
			ConnectedMask = mask;
			if (Route != _lastLoggedRoute || mask != _lastLoggedMask)
			{
				_lastLoggedRoute = Route;
				_lastLoggedMask = mask;
				Log?.Invoke($"[input] controllers: route {Describe(Route)}, connected {MaskText(mask)}");
			}
		}

		/// <summary>The sample of controller <paramref name="index"/> from the last poll (neutral if out of range or absent).</summary>
		public static GamepadSample Get(int index)
			=> index >= 0 && index < MaxPads ? _pads[index] : default;

		public static bool IsConnected(int index) => index >= 0 && index < MaxPads && (ConnectedMask & (1 << index)) != 0;

		/// <summary>
		/// The controller of a fighter that wants <paramref name="preferred"/>: that index when it is connected and its
		/// bit is not in <paramref name="takenMask"/>, else the lowest connected index whose bit is not in
		/// <paramref name="takenMask"/>, else -1. A controller another player holds is never returned, not even as the
		/// preferred one (select screen hook 10, verification N1 / N-5: after the screen gave controller 0 to P2, port 0's
		/// fighter, which prefers 0, kept reading it too). With takenMask = 0 nothing changes: port 0's fighter in single
		/// player still gets a lone pad on XInput index 1 (it happens with virtual pads).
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
			Array.Clear(_pads);
			Route = GamepadRoute.None;
			ConnectedMask = 0;
			_holds = 0;
		}
	}
}
