// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MeleeTerraria.Common.Input
{
	internal sealed class WinUsbGameCubeSource
	{
		internal enum State { Absent, DriverMissing, Unavailable, Reading }

		/// <summary>How long the reader waits before it looks again. With no adapter plugged in the search of the USB devices runs less often.</summary>
		internal static int RetryMs(State state) => state == State.Absent ? 3000 : 750;

		private static WinUsbGameCubeSource _active;
		private static long _nextKey;
		private readonly CancellationTokenSource _stop = new();
		private readonly object _sync = new();
		private readonly GamepadSample[] _samples = new GamepadSample[Wup028Reader.Ports];
		private readonly long[] _keys = new long[Wup028Reader.Ports];
		private State _state;

		internal static string Notice
		{
			get
			{
				var source = Volatile.Read(ref _active);
				if (source == null)
					return null;
				lock (source._sync)
					return source._state switch
					{
						State.DriverMissing => "GameCube adapter: WinUSB driver missing. SDL may provide the adapter.",
						State.Unavailable => "GameCube adapter: unavailable or in use by another program.",
						_ => null,
					};
			}
		}

		internal static void Enable()
		{
			if (!OperatingSystem.IsWindows() || _active != null)
				return;
			var source = new WinUsbGameCubeSource();
			Volatile.Write(ref _active, source);
			_ = Task.Run(source.Run);
		}

		internal static void Disable() => Interlocked.Exchange(ref _active, null)?._stop.Cancel();

		internal static int Fill(GamepadSample[] samples, SdlView[] views)
		{
			var source = Volatile.Read(ref _active);
			if (source == null)
				return 0;
			int mask = 0, slot = 0;
			lock (source._sync)
				for (int port = 0; port < Wup028Reader.Ports; port++)
				{
					if (!source._samples[port].Connected)
						continue;
					while (slot < samples.Length && samples[slot].Connected)
						slot++;
					if (slot == samples.Length)
						break;
					samples[slot] = source._samples[port];
					views[slot] = SdlView.External(source._keys[port]);
					mask |= 1 << slot++;
				}
			return mask;
		}

		[SupportedOSPlatform("windows")]
		private void Run()
		{
			CancellationToken stop = _stop.Token;
			while (!stop.IsCancellationRequested)
			{
				try
				{
					var (found, path) = WinUsbAdapter.Discover();
					if (path == null)
						Publish(found);
					else
					{
						using WinUsbAdapter adapter = WinUsbAdapter.Open(path);
						if (adapter == null)
							Publish(State.Unavailable);
						else
						{
							var reader = new Wup028Reader(adapter, () => -Interlocked.Increment(ref _nextKey));
							if (!reader.Start())
								Publish(State.Unavailable);
							else
							{
								Publish(State.Reading);
								while (!stop.IsCancellationRequested && reader.Poll(Environment.TickCount64))
									Publish(State.Reading, reader);
								Publish(State.Absent);
							}
						}
					}
				}
				catch (Exception)
				{
					// The driver, the DLLs or the registry: whatever it is, the reader reports it and keeps trying instead of ending in silence.
					Publish(State.Unavailable);
				}
				stop.WaitHandle.WaitOne(RetryMs(_state));
			}
		}

		private void Publish(State state, Wup028Reader reader = null)
		{
			lock (_sync)
			{
				_state = state;
				if (reader == null)
				{
					Array.Clear(_samples);
					Array.Clear(_keys);
				}
				else
				{
					Array.Copy(reader.Samples, _samples, _samples.Length);
					Array.Copy(reader.Keys, _keys, _keys.Length);
				}
			}
		}
	}

	[SupportedOSPlatform("windows")]
	internal sealed class WinUsbAdapter : IWup028Reports
	{
		private const byte InputPipe = 0x81, OutputPipe = 0x02;
		private const int ErrorSemaphoreTimeout = 121, ErrorTimeout = 1460;
		private readonly SafeFileHandle _file;
		private readonly IntPtr _usb;
		private bool _started;

		private WinUsbAdapter(SafeFileHandle file, IntPtr usb)
		{
			_file = file;
			_usb = usb;
		}

		internal static WinUsbAdapter Open(string path)
		{
			// Exclusive access makes a device already in use unavailable instead of sharing its report stream.
			SafeFileHandle file = CreateFileW(path, 0xC0000000, 0, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
			try
			{
				if (!file.IsInvalid && WinUsb_Initialize(file, out IntPtr usb))
					return new WinUsbAdapter(file, usb);
			}
			catch
			{
				file.Dispose();
				throw;
			}
			file.Dispose();
			return null;
		}

		public bool StartInput()
		{
			if (_started)
				return true;
			uint timeout = 50;
			if (!WinUsb_SetPipePolicy(_usb, InputPipe, 3, sizeof(uint), ref timeout) ||
				!WinUsb_SetPipePolicy(_usb, OutputPipe, 3, sizeof(uint), ref timeout))
				return false;
			// The only USB write: request input reports. No LED, mode, or rumble commands.
			_started = WinUsb_WritePipe(_usb, OutputPipe, new byte[] { 0x13 }, 1, out int written, IntPtr.Zero) && written == 1;
			return _started;
		}

		public AdapterReadResult Read(byte[] buffer, out int count)
		{
			if (WinUsb_ReadPipe(_usb, InputPipe, buffer, buffer.Length, out count, IntPtr.Zero))
				return AdapterReadResult.Data;
			return Marshal.GetLastWin32Error() is ErrorSemaphoreTimeout or ErrorTimeout ? AdapterReadResult.Timeout : AdapterReadResult.Disconnected;
		}

		public void Dispose()
		{
			WinUsb_Free(_usb);
			_file.Dispose();
		}

		internal static (WinUsbGameCubeSource.State State, string Path) Discover()
		{
			using var devices = SetupDiGetClassDevsW(IntPtr.Zero, "USB", IntPtr.Zero, 0x06); // PRESENT | ALLCLASSES
			if (devices.IsInvalid)
				return (WinUsbGameCubeSource.State.Absent, null);
			var state = WinUsbGameCubeSource.State.Absent;
			var details = new DeviceInfo { Size = Marshal.SizeOf<DeviceInfo>() };
			for (uint i = 0; SetupDiEnumDeviceInfo(devices, i, ref details); i++)
			{
				string ids = DeviceProperty(devices, ref details, 1); // SPDRP_HARDWAREID
				if (!ids.StartsWith(@"USB\VID_057E&PID_0337", StringComparison.OrdinalIgnoreCase))
					continue;
				string service = DeviceProperty(devices, ref details, 4).TrimEnd('\0'); // SPDRP_SERVICE
				if (!string.Equals(service, "WinUSB", StringComparison.OrdinalIgnoreCase))
				{
					if (state == WinUsbGameCubeSource.State.Absent)
						state = WinUsbGameCubeSource.State.DriverMissing;
					continue;
				}
				state = WinUsbGameCubeSource.State.Unavailable;
				var instance = new StringBuilder(512);
				if (!SetupDiGetDeviceInstanceIdW(devices, ref details, instance, instance.Capacity, out _))
					continue;
				string path = FindInterface(devices, ref details, instance.ToString());
				if (path != null)
					return (state, path);
			}
			return (state, null);
		}

		private static string DeviceProperty(DeviceList devices, ref DeviceInfo details, uint property)
		{
			byte[] data = new byte[2048];
			return SetupDiGetDeviceRegistryPropertyW(devices, ref details, property, out _, data, data.Length, out int length)
				? Encoding.Unicode.GetString(data, 0, length) : "";
		}

		private static string FindInterface(DeviceList devices, ref DeviceInfo details, string instance)
		{
			var interfaces = new HashSet<Guid>();
			for (uint type = 1; type <= 2; type++)
			{
				using SafeRegistryHandle key = SetupDiOpenDevRegKey(devices, ref details, 1, 0, type, 0x0001);
				if (key.IsInvalid)
					continue;
				using RegistryKey registry = RegistryKey.FromHandle(key);
				foreach (string name in new[] { "DeviceInterfaceGUIDs", "DeviceInterfaceGUID" })
				{
					object value = registry.GetValue(name);
					if (value is string single && Guid.TryParse(single, out Guid guid))
						interfaces.Add(guid);
					if (value is string[] list)
						foreach (string item in list)
							if (Guid.TryParse(item, out Guid entry))
								interfaces.Add(entry);
				}
			}
			interfaces.Add(new Guid("DEE824EF-729B-4A0E-9C14-B7117D33A817")); // WINUSB
			interfaces.Add(new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED")); // USB_DEVICE
			foreach (Guid item in interfaces)
			{
				Guid guid = item;
				if (CM_Get_Device_Interface_List_SizeW(out int length, ref guid, instance, 0) != 0 || length <= 1)
					continue;
				char[] names = new char[length];
				if (CM_Get_Device_Interface_ListW(ref guid, instance, names, length, 0) != 0)
					continue;
				int end = Array.IndexOf(names, '\0');
				if (end > 0)
					return new string(names, 0, end);
			}
			return null;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct DeviceInfo { internal int Size; internal Guid Class; internal uint Instance; internal IntPtr Reserved; }

		private sealed class DeviceList : SafeHandleZeroOrMinusOneIsInvalid
		{
			private DeviceList() : base(ownsHandle: true) { }
			protected override bool ReleaseHandle() => SetupDiDestroyDeviceInfoList(handle);
		}

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
		private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
		[DllImport("winusb.dll", SetLastError = true)] private static extern bool WinUsb_Initialize(SafeFileHandle file, out IntPtr usb);
		[DllImport("winusb.dll")] private static extern bool WinUsb_Free(IntPtr usb);
		[DllImport("winusb.dll", SetLastError = true)] private static extern bool WinUsb_SetPipePolicy(IntPtr usb, byte pipe, uint policy, uint length, ref uint value);
		[DllImport("winusb.dll", SetLastError = true)] private static extern bool WinUsb_WritePipe(IntPtr usb, byte pipe, byte[] data, int size, out int written, IntPtr overlapped);
		[DllImport("winusb.dll", SetLastError = true)] private static extern bool WinUsb_ReadPipe(IntPtr usb, byte pipe, [Out] byte[] data, int size, out int read, IntPtr overlapped);
		[DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
		private static extern DeviceList SetupDiGetClassDevsW(IntPtr classGuid, string enumerator, IntPtr parent, uint flags);
		[DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);
		[DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInfo(DeviceList devices, uint index, ref DeviceInfo details);
		[DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
		private static extern bool SetupDiGetDeviceRegistryPropertyW(DeviceList devices, ref DeviceInfo details, uint property, out uint type, [Out] byte[] data, int size, out int required);
		[DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
		private static extern bool SetupDiGetDeviceInstanceIdW(DeviceList devices, ref DeviceInfo details, StringBuilder id, int size, out int required);
		[DllImport("setupapi.dll")] private static extern SafeRegistryHandle SetupDiOpenDevRegKey(DeviceList devices, ref DeviceInfo details, uint scope, uint profile, uint type, uint access);
		[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
		private static extern int CM_Get_Device_Interface_List_SizeW(out int length, ref Guid guid, string id, uint flags);
		[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
		private static extern int CM_Get_Device_Interface_ListW(ref Guid guid, string id, [Out] char[] paths, int length, uint flags);
	}
}
