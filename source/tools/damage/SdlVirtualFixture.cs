// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Runtime.InteropServices;
using MeleeTerraria.Common.Input;

internal static class SdlVirtualFixture
{
    internal static readonly Dictionary<int, IntPtr> Handles = new();

    internal static IntPtr Init(string path, bool preloaded = false)
    {
        IntPtr sdl = NativeLibrary.Load(Path.GetFullPath(path));
        if (!preloaded)
            NativeLibrary.SetDllImportResolver(Assembly.GetExecutingAssembly(), (name, _, _) => name == "SDL2" ? sdl : IntPtr.Zero);
        // The suites see only the virtual joysticks they attach: whatever pad, real or emulated, is plugged into this PC stays unopened.
        foreach (string driver in new[] { "SDL_JOYSTICK_HIDAPI", "SDL_JOYSTICK_RAWINPUT", "SDL_XINPUT_ENABLED", "SDL_DIRECTINPUT_ENABLED", "SDL_JOYSTICK_WGI" })
            SDL_SetHintWithPriority(driver, "0", 2);
        Require(SDL_Init(0x2000) == 0, "SDL_Init");
        return sdl;
    }

    internal static void Quit()
    {
        foreach (int id in Handles.Keys.ToArray())
            Detach(id);
        SDL_Quit();
    }

    internal static void Require(bool result, string detail)
    {
        if (!result) throw new InvalidOperationException(detail);
    }

    internal static int Index(int id)
    {
        for (int index = 0; index < SdlJoystickNative.SDL_NumJoysticks(); index++)
            if (SdlJoystickNative.SDL_JoystickGetDeviceInstanceID(index) == id)
                return index;
        return -1;
    }

    internal static int Attach(ushort vendor, ushort product, string name)
    {
        var desc = new VirtualJoystickDesc { Version = 1, Axes = 6, Buttons = 12, Hats = 1, Vendor = vendor, Product = product, Name = name };
        int index = SDL_JoystickAttachVirtualEx(ref desc);
        Require(index >= 0, "SDL_JoystickAttachVirtualEx");
        int id = SdlJoystickNative.SDL_JoystickGetDeviceInstanceID(index);
        IntPtr handle = SDL_JoystickOpen(index);
        Require(handle != IntPtr.Zero, "SDL_JoystickOpen virtual");
        Handles.Add(id, handle);
        return id;
    }

    internal static void Detach(int id)
    {
        int index = Index(id);
        SDL_JoystickClose(Handles[id]);
        Handles.Remove(id);
        Require(index >= 0 && SDL_JoystickDetachVirtual(index) == 0, "SDL_JoystickDetachVirtual");
    }

    internal static void Map(int id, string bindings)
    {
        string guid = Convert.ToHexString(SdlJoystickNative.SDL_JoystickGetDeviceGUID(Index(id)).ToByteArray()).ToLowerInvariant();
        Require(SDL_GameControllerAddMapping($"{guid},Test,{bindings},") >= 0, "SDL_GameControllerAddMapping");
        Require(SdlJoystickNative.SDL_IsGameController(Index(id)) != 0, "mapped joystick recognized");
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct byteVersion { public byte Major, Minor, Patch; }

    [StructLayout(LayoutKind.Sequential)]
    private struct VirtualJoystickDesc
    {
        public ushort Version, Type, Axes, Buttons, Hats, Vendor, Product, Padding;
        public uint ButtonMask, AxisMask;
        [MarshalAs(UnmanagedType.LPUTF8Str)] public string Name;
        public IntPtr UserData, Update, SetPlayerIndex, Rumble, RumbleTriggers, SetLed, SendEffect;
    }

    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_SetHintWithPriority([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int priority);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_Init(uint flags);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] internal static extern void SDL_GetVersion(out byteVersion version);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_Quit();
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_JoystickAttachVirtualEx(ref VirtualJoystickDesc desc);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] internal static extern int SDL_JoystickDetachVirtual(int index);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr SDL_JoystickOpen(int index);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] internal static extern void SDL_JoystickClose(IntPtr handle);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] internal static extern int SDL_JoystickSetVirtualButton(IntPtr handle, int button, byte value);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] internal static extern int SDL_JoystickSetVirtualAxis(IntPtr handle, int axis, short value);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] internal static extern int SDL_JoystickSetVirtualHat(IntPtr handle, int hat, byte value);
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] internal static extern void SDL_JoystickUpdate();
    [DllImport("SDL2", CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_GameControllerAddMapping([MarshalAs(UnmanagedType.LPUTF8Str)] string mapping);
}
