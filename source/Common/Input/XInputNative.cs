// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Input
{
	/// <summary>
	/// XInputGetState, the way docs/MULTIPLAYER_CAMERA_BLASTZONES.md 5.1 prefers to read the controllers: user indices
	/// 0..3, so controller 1 is Windows' player 1 whatever order SDL opened them in. Loaded from System32 only
	/// (xinput1_4.dll, then xinput1_3.dll, then xinput9_1_0.dll), never from the game folder. XInputGetState applies no
	/// dead zone. Off Windows, or without any of those DLLs, <see cref="Available"/> is false and the caller uses FNA.
	///
	/// Terraria-free and FNA-free.
	/// </summary>
	public static class XInputNative
	{
		public const int MaxUsers = 4;
		public const uint ErrorSuccess = 0, ErrorDeviceNotConnected = 1167;

		[StructLayout(LayoutKind.Sequential)]
		public struct XInputGamepad
		{
			public ushort Buttons;
			public byte LeftTrigger, RightTrigger;
			public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct XInputState
		{
			public uint PacketNumber;
			public XInputGamepad Gamepad;
		}

		/// <summary>XINPUT_CAPABILITIES (20 bytes).</summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct XInputCapabilities
		{
			public byte Type, SubType;
			public ushort Flags;
			public XInputGamepad Gamepad;
			public ushort LeftMotorSpeed, RightMotorSpeed;
		}

		/// <summary>
		/// What xinput1_4.dll's unnamed export 108 (XInputGetCapabilitiesEx) fills: the capabilities, then the device's vendor and product
		/// ids, its version, and a field that holds Steam's slot for Steam's virtual pad (28DE:11FF). 32 bytes. Undocumented (SDL's
		/// SDL_xinput.h describes it); terrarian-p1 round 7 reads only the ids and that slot.
		/// </summary>
		[StructLayout(LayoutKind.Sequential)]
		public struct XInputCapabilitiesEx
		{
			public XInputCapabilities Capabilities;
			public ushort VendorId, ProductId, ProductVersion, Unk1;
			public uint Unk2;
		}

		/// <summary>XINPUT_CAPS_WIRELESS: SDL reads a wireless pad with product 0 as Microsoft's wireless 360 receiver (045E:028E).</summary>
		public const ushort CapsWireless = 0x0002;

		[UnmanagedFunctionPointer(CallingConvention.Winapi)]
		private delegate uint GetStateFn(uint userIndex, out XInputState state);

		[UnmanagedFunctionPointer(CallingConvention.Winapi)]
		private delegate uint GetCapabilitiesExFn(uint reserved, uint userIndex, uint flags, out XInputCapabilitiesEx caps);

		/// <summary>GetProcAddress by ordinal (NativeLibrary.GetExport takes names only).</summary>
		[DllImport("kernel32.dll", EntryPoint = "GetProcAddress", ExactSpelling = true)]
		private static extern IntPtr GetProcAddressOrdinal(IntPtr module, IntPtr ordinal);

		private static readonly string[] Libraries = { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" };
		private static GetStateFn _getState;
		private static GetCapabilitiesExFn _getCapabilitiesEx;
		private static bool _tried;

		/// <summary>The DLL XInputGetState was bound from, or null.</summary>
		public static string LibraryName { get; private set; }

		/// <summary>Why it is not available (null when it is).</summary>
		public static string Unavailable { get; private set; }

		public static bool Available
		{
			get
			{
				EnsureLoaded();
				return _getState != null;
			}
		}

		private static void EnsureLoaded()
		{
			if (_tried)
				return;
			_tried = true;
			if (!OperatingSystem.IsWindows())
			{
				Unavailable = "not Windows";
				return;
			}
			foreach (string name in Libraries)
			{
				try
				{
					if (NativeLibrary.TryLoad(name, Assembly.GetExecutingAssembly(), DllImportSearchPath.System32, out IntPtr h)
					    && NativeLibrary.TryGetExport(h, "XInputGetState", out IntPtr fn))
					{
						_getState = Marshal.GetDelegateForFunctionPointer<GetStateFn>(fn);
						LibraryName = name;
						Unavailable = null;
						// terrarian-p1 round 7: the device's ids (only xinput1_4 has ordinal 108; without it every XInput pad is "identity unknown")
						if (name == "xinput1_4.dll")
						{
							try
							{
								IntPtr ex = GetProcAddressOrdinal(h, (IntPtr)108);
								if (ex != IntPtr.Zero)
									_getCapabilitiesEx = Marshal.GetDelegateForFunctionPointer<GetCapabilitiesExFn>(ex);
							}
							catch (Exception)
							{
								_getCapabilitiesEx = null;
							}
						}
						return;
					}
				}
				catch (Exception e)
				{
					Unavailable = $"{name}: {e.GetType().Name}: {e.Message}";
				}
			}
			Unavailable ??= "no xinput DLL in System32";
		}

		/// <summary>One controller. False when not connected, out of range or XInput is unavailable.</summary>
		public static bool TryRead(int userIndex, out GamepadSample sample)
		{
			sample = default;
			if (userIndex < 0 || userIndex >= MaxUsers || !Available)
				return false;
			uint rc;
			XInputState s;
			try
			{
				rc = _getState((uint)userIndex, out s);
			}
			catch (Exception e)
			{
				_getState = null;
				Unavailable = $"XInputGetState threw {e.GetType().Name}: {e.Message}";
				return false;
			}
			if (rc != ErrorSuccess)
				return false;
			XInputGamepad g = s.Gamepad;
			sample = GamepadSample.FromXInput(g.Buttons, g.LeftTrigger, g.RightTrigger, g.ThumbLX, g.ThumbLY, g.ThumbRX, g.ThumbRY);
			return true;
		}

		/// <summary>
		/// terrarian-p1 round 7: the ids of the device on one connected user index, through XInputGetCapabilitiesEx(1, index, 0). False when
		/// the export is missing (xinput1_3, 9_1_0), the index is empty, or the call fails (then the export is not used again). Called only
		/// when a controller appears or after the controllers went unobserved, never every tick.
		/// </summary>
		public static bool TryGetCapabilitiesEx(int userIndex, out ushort vendorId, out ushort productId, out uint unk2, out ushort flags)
		{
			vendorId = productId = flags = 0;
			unk2 = 0;
			if (userIndex < 0 || userIndex >= MaxUsers || !Available || _getCapabilitiesEx == null)
				return false;
			uint rc;
			XInputCapabilitiesEx caps;
			try
			{
				rc = _getCapabilitiesEx(1, (uint)userIndex, 0, out caps);
			}
			catch (Exception)
			{
				_getCapabilitiesEx = null;
				return false;
			}
			if (rc != ErrorSuccess)
				return false;
			vendorId = caps.VendorId;
			productId = caps.ProductId;
			unk2 = caps.Unk2;
			flags = caps.Capabilities.Flags;
			return true;
		}
	}
}
