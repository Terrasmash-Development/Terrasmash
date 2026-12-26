// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Input
{
	internal readonly record struct ControllerSetupDevice(int Id, string Model, string Name, bool NeedsMapping, bool XInput = false,
		long Device = 0, bool MayflashGameCube = false)
	{
		internal static string SdlModel(byte[] guid) => "sdl:" + Convert.ToHexString(guid);

		private static readonly Dictionary<int, string> XInputModels = new();

		internal static string XInputModel(int slot)
			=> XInputNative.TryGetCapabilitiesEx(slot, out ushort vendor, out ushort product, out _, out _) && vendor != 0
				? XInputModel(vendor, product) : null;

		/// <summary>The profile key of an XInput model, made once: with a saved XInput mapping it is asked on every read of the controllers.</summary>
		internal static string XInputModel(ushort vendor, ushort product)
		{
			int key = vendor << 16 | product;
			if (!XInputModels.TryGetValue(key, out string model))
				XInputModels.Add(key, model = $"xinput:{vendor:x4}:{product:x4}");
			return model;
		}

		internal static void ListSdl(List<ControllerSetupDevice> devices)
		{
			SdlJoystickNative.SDL_LockJoysticks();
			try
			{
				int count = SdlJoystickNative.SDL_NumJoysticks();
				for (int index = 0; index < count; index++)
				{
					int id = SdlJoystickNative.SDL_JoystickGetDeviceInstanceID(index);
					if (id < 0)
						continue;
					byte[] guid = SdlJoystickNative.SDL_JoystickGetDeviceGUID(index).ToByteArray();
					int vendor = SdlJoystickNative.SDL_JoystickGetDeviceVendor(index), product = SdlJoystickNative.SDL_JoystickGetDeviceProduct(index);
					string path = Marshal.PtrToStringUTF8(SdlJoystickNative.SDL_JoystickPathForIndex(index));
					if (SdlView.From(path, guid[14], id, vendor, product).IsXInput)
						continue;
					string model = SdlModel(guid);
					string name = Marshal.PtrToStringUTF8(SdlJoystickNative.SDL_JoystickNameForIndex(index));
					bool unmapped = ControllerProfiles.Active.Find(model) == null && SdlJoystickNative.SDL_IsGameController(index) == 0;
					devices.Add(new ControllerSetupDevice(id, model, string.IsNullOrWhiteSpace(name) ? "Controller" : name, unmapped,
						MayflashGameCube: GameCubeUsbPad.IsMayflashGameCube(vendor, product)));
				}
			}
			finally
			{
				SdlJoystickNative.SDL_UnlockJoysticks();
			}
		}
	}

	internal sealed class ControllerSetupReader : IDisposable
	{
		internal readonly ControllerSetupDevice Device;
		internal readonly ControllerRawInput State = new();
		private IntPtr _joystick;
		private readonly Func<long> _currentDevice;

		internal ControllerSetupReader(ControllerSetupDevice device, Func<long> currentDevice = null)
		{
			Device = device;
			_currentDevice = currentDevice;
		}

		internal bool Read()
		{
			if (Device.XInput)
			{
				if (_currentDevice?.Invoke() != Device.Device || !XInputNative.TryRead(Device.Id, out GamepadSample sample))
					return false;
				State.FromXInput(sample);
				return true;
			}
			SdlJoystickNative.SDL_LockJoysticks();
			try
			{
				if (_joystick == IntPtr.Zero)
				{
					int index = SdlJoystickNative.IndexOf(Device.Id);
					if (index >= 0)
						_joystick = SdlJoystickNative.SDL_JoystickOpen(index);
				}
				if (_joystick == IntPtr.Zero || SdlJoystickNative.SDL_JoystickGetAttached(_joystick) == 0)
					return false;
				SdlJoystickNative.ReadRaw(_joystick, State);
				return true;
			}
			finally
			{
				SdlJoystickNative.SDL_UnlockJoysticks();
			}
		}

		public void Dispose()
		{
			if (_joystick != IntPtr.Zero)
				SdlJoystickNative.SDL_JoystickClose(_joystick);
			_joystick = IntPtr.Zero;
		}
	}

	internal static partial class SdlJoystickNative
	{
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern IntPtr SDL_JoystickNameForIndex(int index);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern IntPtr SDL_JoystickOpen(int index);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern void SDL_JoystickClose(IntPtr joystick);
		[DllImport(Library, CallingConvention = Cdecl)] internal static extern int SDL_JoystickGetAttached(IntPtr joystick);
		[DllImport(Library, CallingConvention = Cdecl)] private static extern int SDL_JoystickNumAxes(IntPtr joystick);
		[DllImport(Library, CallingConvention = Cdecl)] private static extern int SDL_JoystickNumButtons(IntPtr joystick);
		[DllImport(Library, CallingConvention = Cdecl)] private static extern int SDL_JoystickNumHats(IntPtr joystick);
		[DllImport(Library, CallingConvention = Cdecl)] private static extern short SDL_JoystickGetAxis(IntPtr joystick, int axis);
		[DllImport(Library, CallingConvention = Cdecl)] private static extern byte SDL_JoystickGetHat(IntPtr joystick, int hat);

		internal static int IndexOf(int id)
		{
			int count = SDL_NumJoysticks();
			for (int i = 0; i < count; i++)
				if (SDL_JoystickGetDeviceInstanceID(i) == id)
					return i;
			return -1;
		}

		internal static void ReadRaw(IntPtr joystick, ControllerRawInput raw)
		{
			int axes = Math.Min(raw.Axes.Length, SDL_JoystickNumAxes(joystick));
			for (int i = 0; i < axes; i++)
				raw.Axes[i] = SDL_JoystickGetAxis(joystick, i);
			int buttons = Math.Min(raw.Buttons.Length, SDL_JoystickNumButtons(joystick));
			for (int i = 0; i < buttons; i++)
				raw.Buttons[i] = SDL_JoystickGetButton(joystick, i) != 0;
			int hats = Math.Min(raw.Hats.Length, SDL_JoystickNumHats(joystick));
			for (int i = 0; i < hats; i++)
				raw.Hats[i] = SDL_JoystickGetHat(joystick, i);
		}
	}
}
