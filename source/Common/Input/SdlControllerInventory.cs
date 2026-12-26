// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Input
{
	/// <summary>The SDL endpoints that can supply Terrasmash's four SDL positions, including endpoints FNA had no room to open.</summary>
	internal sealed class SdlControllerInventory : IDisposable
	{
		private readonly Dictionary<int, Endpoint> _endpoints = new();
		private readonly List<int> _gone = new();
		private readonly int[] _previous = new int[PadDeviceTracker.PrimaryPads];
		private readonly Endpoint[] _direct = new Endpoint[PadDeviceTracker.PrimaryPads];

		internal string GuidAt(int index) => IsDirect(index) ? _direct[index].GuidExt : null;
		internal bool? HasStickAt(int index) => IsDirect(index) ? _direct[index].HasStick : null;
		internal bool IsDirect(int index) => (uint)index < _direct.Length && _direct[index] != null;

		internal void Fill(GamepadSample[] samples, SdlView[] views, Predicate<int> include = null)
		{
			Array.Clear(_direct);
			SdlJoystickNative.SDL_LockJoysticks();
			try
			{
				foreach (Endpoint endpoint in _endpoints.Values)
					endpoint.Present = endpoint.InFna = false;
				int count = SdlJoystickNative.SDL_NumJoysticks();
				for (int i = 0; i < count; i++)
				{
					int id = SdlJoystickNative.SDL_JoystickGetDeviceInstanceID(i);
					if (id < 0 || (include != null && !include(id)))
						continue;
					int slot = -1;
					for (int j = 0; j < views.Length; j++)
						if (views[j].Instance == id)
						{
							slot = j;
							break;
						}
					if (!_endpoints.TryGetValue(id, out Endpoint endpoint))
					{
						endpoint = new Endpoint(i, id);
						_endpoints.Add(id, endpoint);
					}
					endpoint.Present = true;
					if (slot < 0)
						continue;
					endpoint.InFna = true;
					endpoint.Close();   // FNA holds its own handle
					if (!endpoint.ReadFna(ref samples[slot]))
					{
						samples[slot] = default;
						views[slot] = default;
					}
				}

				_gone.Clear();
				foreach ((int id, Endpoint endpoint) in _endpoints)
					if (!endpoint.Present)
					{
						endpoint.Close();
						_gone.Add(id);
					}
				foreach (int id in _gone)
					_endpoints.Remove(id);

				// Reuse a direct SDL position if FNA hasn't filled it in the meantime.
				for (int slot = 0; slot < _direct.Length; slot++)
					if (!samples[slot].Connected && _previous[slot] != 0 && _endpoints.TryGetValue(_previous[slot] - 1, out Endpoint endpoint))
						TryPlace(endpoint, slot, samples, views);
				foreach (Endpoint endpoint in _endpoints.Values)
				{
					int slot = Array.FindIndex(samples, sample => !sample.Connected);
					if (slot < 0)
						break;
					TryPlace(endpoint, slot, samples, views);
				}
				for (int slot = 0; slot < _direct.Length; slot++)
					_previous[slot] = _direct[slot] is Endpoint endpoint ? endpoint.Id + 1 : 0;
			}
			finally
			{
				SdlJoystickNative.SDL_UnlockJoysticks();
			}
		}

		private void TryPlace(Endpoint endpoint, int slot, GamepadSample[] samples, SdlView[] views)
		{
			if (endpoint.InFna || endpoint.View.IsXInput || Array.IndexOf(_direct, endpoint) >= 0
				|| !endpoint.TryRead(out GamepadSample sample))
				return;
			samples[slot] = sample;
			views[slot] = endpoint.View;
			_direct[slot] = endpoint;
		}

		public void Dispose()
		{
			foreach (Endpoint endpoint in _endpoints.Values)
				endpoint.Close();
			_endpoints.Clear();
			Array.Clear(_direct);
			Array.Clear(_previous);
		}

		private sealed class Endpoint
		{
			public readonly int Id;
			public readonly SdlView View;
			public readonly string GuidExt;
			private readonly bool _mayflash;
			private readonly bool _gameCubeModel;
			private readonly string _model;
			private GameCubeUsbPad _gameCube;
			private bool _used;
			private IntPtr _controller, _joystick;
			private int _profileVersion = -1;
			private ControllerProfile _profile;
			private ControllerRawInput _raw;
			private short[] _center;
			private const int Unasked = -2;
			private int _back = Unasked;

			public bool Present, InFna;
			public bool HasStick => _profile != null || _controller != IntPtr.Zero && SdlJoystickNative.SDL_GameControllerHasAxis(_controller, 0) != 0;

			public Endpoint(int index, int id)
			{
				Id = id;
				byte[] guid = SdlJoystickNative.SDL_JoystickGetDeviceGUID(index).ToByteArray();
				int vendor = SdlJoystickNative.SDL_JoystickGetDeviceVendor(index);
				int product = SdlJoystickNative.SDL_JoystickGetDeviceProduct(index);
				string path = Marshal.PtrToStringUTF8(SdlJoystickNative.SDL_JoystickPathForIndex(index));
				View = SdlView.From(path, guid[14], id, vendor, product);
				GuidExt = $"{(byte)vendor:x2}{vendor >> 8:x2}{(byte)product:x2}{product >> 8:x2}";
				_mayflash = GameCubeUsbPad.IsMayflashPc(vendor, product);
				_gameCubeModel = GameCubeUsbPad.IsMayflashGameCube(vendor, product);
				_model = ControllerSetupDevice.SdlModel(guid);
			}

			public void Close()
			{
				CloseController();
				CloseJoystick();
			}

			private void CloseController()
			{
				if (_controller != IntPtr.Zero)
					SdlJoystickNative.SDL_GameControllerClose(_controller);
				_controller = IntPtr.Zero;
			}

			private void CloseJoystick()
			{
				if (_joystick != IntPtr.Zero)
					SdlJoystickNative.SDL_JoystickClose(_joystick);
				_joystick = IntPtr.Zero;
			}

			public bool ReadFna(ref GamepadSample sample)
				=> Read(ref sample, SdlJoystickNative.SDL_JoystickFromInstanceID(Id));

			public bool TryRead(out GamepadSample sample)
			{
				sample = default;
				RefreshProfile();
				if (_profile != null)
				{
					CloseController();
					if (_joystick == IntPtr.Zero)
					{
						int index = SdlJoystickNative.IndexOf(Id);
						if (index >= 0)
							_joystick = SdlJoystickNative.SDL_JoystickOpen(index);
					}
					return _joystick != IntPtr.Zero && ReadProfile(ref sample, _joystick);
				}
				CloseJoystick();
				if (_controller == IntPtr.Zero)
				{
					int index = SdlJoystickNative.IndexOf(Id);
					if (index >= 0 && SdlJoystickNative.SDL_IsGameController(index) != 0)
						_controller = SdlJoystickNative.SDL_GameControllerOpen(index);
				}
				if (_controller == IntPtr.Zero)
					return false;
				sample = SdlJoystickNative.ReadController(_controller);
				return Read(ref sample, SdlJoystickNative.SDL_JoystickFromInstanceID(Id));
			}

			private void RefreshProfile()
			{
				var profiles = ControllerProfiles.Active;
				if (_profileVersion == profiles.Version)
					return;
				ControllerProfile profile = profiles.Find(_model);
				if (_profile != profile)
					_center = null;
				_profile = profile;
				_profileVersion = profiles.Version;
			}

			private bool Read(ref GamepadSample sample, IntPtr joystick)
			{
				RefreshProfile();
				return _profile != null && joystick != IntPtr.Zero ? ReadProfile(ref sample, joystick) : Filter(ref sample, joystick);
			}

			private bool ReadProfile(ref GamepadSample sample, IntPtr joystick)
			{
				_raw ??= new ControllerRawInput();
				SdlJoystickNative.ReadRaw(joystick, _raw);
				if (_gameCubeModel && EmptyGameCubeReport())
				{
					_center = null;
					_gameCube = null;
					_used = false;
					return false;
				}
				_center ??= _profile.RestOf(_raw);
				if (_mayflash && sample.Connected)
				{
					MayflashClicks(joystick, out bool left, out bool right);
					(_gameCube ??= new GameCubeUsbPad()).Apply(ref sample, left, right);
				}
				if (sample.Connected && _back == Unasked)
					_back = SdlJoystickNative.BackButton(Id);
				PadPhysical own = _profile.Own(sample, _back);   // FNA's read; none for a joystick only the mapping can read
				sample = _profile.Sample(_raw, _center, _gameCubeModel);
				sample.Physical = own; // pad-unmapped-sdl
				if (!_gameCubeModel)
					return true;
				if (_mayflash)
				{
					// The PC adapter exposes the analog travel separately from any learned click.
					sample.LeftTrigger = (_raw.Axes[3] + 32768) / 65535f;
					sample.RightTrigger = (_raw.Axes[4] + 32768) / 65535f;
				}
				_used |= PadDeviceTracker.UsedSample(sample) || sample.LeftTriggerSwitch || sample.RightTriggerSwitch;
				return _used;
			}

			private static void MayflashClicks(IntPtr joystick, out bool left, out bool right)
			{
				left = joystick != IntPtr.Zero && SdlJoystickNative.SDL_JoystickGetButton(joystick, GameCubeUsbPad.MayflashLeftClick) != 0;
				right = joystick != IntPtr.Zero && SdlJoystickNative.SDL_JoystickGetButton(joystick, GameCubeUsbPad.MayflashRightClick) != 0;
			}

			private bool EmptyGameCubeReport()
			{
				int x = _profile.Bindings[ControllerProfile.MoveX].Index;
				int y = _profile.Bindings[ControllerProfile.MoveY].Index;
				return _raw.Axes[x] <= -32605 && _raw.Axes[y] <= -32605 && Array.IndexOf(_raw.Buttons, true) < 0;
			}

			private bool Filter(ref GamepadSample sample, IntPtr joystick)
			{
				if (!_mayflash)
					return true;
				MayflashClicks(joystick, out bool left, out bool right);
				bool buttons = sample.Buttons != GamepadButtons.None || left || right;
				// Some ports report the endpoint's HID minimum on every stick axis when empty.
				if (!buttons && sample.LeftX <= -0.995f && sample.LeftY >= 0.995f && sample.RightX <= -0.995f && sample.RightY >= 0.995f)
				{
					_used = false;
					_gameCube = null;
					return false;
				}
				_gameCube ??= new GameCubeUsbPad();
				_gameCube.Apply(ref sample, left, right);
				// For firmware with a neutral empty report, require an intentional press or movement before admission.
				_used |= buttons || PadDeviceTracker.UsedSample(sample);
				return _used;
			}
		}
	}

	internal static partial class SdlJoystickNative
	{
		private const string Library = "SDL2";
		private const CallingConvention Cdecl = CallingConvention.Cdecl;
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern void SDL_LockJoysticks();
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern void SDL_UnlockJoysticks();
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern int SDL_NumJoysticks();
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern int SDL_JoystickGetDeviceInstanceID(int index);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern Guid SDL_JoystickGetDeviceGUID(int index);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern ushort SDL_JoystickGetDeviceVendor(int index);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern ushort SDL_JoystickGetDeviceProduct(int index);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern IntPtr SDL_JoystickPathForIndex(int index);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern IntPtr SDL_JoystickFromInstanceID(int id);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern byte SDL_JoystickGetButton(IntPtr joystick, int button);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern int SDL_IsGameController(int index);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern IntPtr SDL_GameControllerOpen(int index);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern void SDL_GameControllerClose(IntPtr controller);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern int SDL_GameControllerHasAxis(IntPtr controller, int axis);
		[DllImport(Library, CallingConvention = Cdecl)] private static extern short SDL_GameControllerGetAxis(IntPtr controller, int axis);
		[DllImport(Library, CallingConvention = Cdecl)] private static extern byte SDL_GameControllerGetButton(IntPtr controller, int button);

		[DllImport(Library, CallingConvention = Cdecl)] private static extern IntPtr SDL_GameControllerFromInstanceID(int id);
		[DllImport(Library, CallingConvention = Cdecl)] private static extern ButtonBind SDL_GameControllerGetBindForButton(IntPtr controller, int button);

		/// <summary>SDL_GameControllerButtonBind: type 1 is a joystick button, whose number comes first in the union.</summary>
		[StructLayout(LayoutKind.Sequential)]
		private struct ButtonBind { public int Type, Value, HatMask; }

		/// <summary>The joystick button SDL reads as Back on an open controller, or -1.</summary>
		internal static int BackButton(int id)
		{
			IntPtr controller = SDL_GameControllerFromInstanceID(id);
			if (controller == IntPtr.Zero)
				return -1;
			ButtonBind bind = SDL_GameControllerGetBindForButton(controller, Array.IndexOf(Buttons, GamepadButtons.Back));
			return bind.Type == 1 ? bind.Value : -1;
		}

		private static readonly GamepadButtons[] Buttons =
		{
			GamepadButtons.A, GamepadButtons.B, GamepadButtons.X, GamepadButtons.Y, GamepadButtons.Back, GamepadButtons.None, GamepadButtons.Start,
			GamepadButtons.LeftStick, GamepadButtons.RightStick, GamepadButtons.LeftShoulder, GamepadButtons.RightShoulder,
			GamepadButtons.DPadUp, GamepadButtons.DPadDown, GamepadButtons.DPadLeft, GamepadButtons.DPadRight,
		};

		internal static GamepadSample ReadController(IntPtr controller)
		{
			GamepadButtons buttons = GamepadButtons.None;
			for (int i = 0; i < Buttons.Length; i++)
				if (SDL_GameControllerGetButton(controller, i) != 0)
					buttons |= Buttons[i];
			return new GamepadSample
			{
				Connected = true, Buttons = buttons,
				LeftX = GamepadSample.Axis(SDL_GameControllerGetAxis(controller, 0)),
				LeftY = -GamepadSample.Axis(SDL_GameControllerGetAxis(controller, 1)),
				RightX = GamepadSample.Axis(SDL_GameControllerGetAxis(controller, 2)),
				RightY = -GamepadSample.Axis(SDL_GameControllerGetAxis(controller, 3)),
				LeftTrigger = Math.Clamp(SDL_GameControllerGetAxis(controller, 4) / 32767f, 0f, 1f),
				RightTrigger = Math.Clamp(SDL_GameControllerGetAxis(controller, 5) / 32767f, 0f, 1f),
			};
		}
	}
}
