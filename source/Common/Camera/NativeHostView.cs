// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Camera
{
    /// <summary>Optional MTB 2.25 host visibility. No Terraria dependency; fixed C layout.</summary>
    public static class NativeHostView
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Box { public float Left, Right, Bottom, Top, PosX, PosY; }
        [StructLayout(LayoutKind.Sequential)]
        public struct View
        {
            public uint Size, Mode, ValidMask, Reserved;
            public float Left, Right, Bottom, Top;
            public Box Box0, Box1, Box2, Box3;
            public void SetBox(int slot, Box b)
            {
                if (slot == 0) Box0 = b; else if (slot == 1) Box1 = b;
                else if (slot == 2) Box2 = b; else if (slot == 3) Box3 = b;
                else throw new ArgumentOutOfRangeException(nameof(slot));
                ValidMask |= 1u << slot;
            }
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetFn(ref View view);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadFn();
        private static SetFn _set;
        private static ReadFn _read;
        private static string _path;
        public static bool Available
        {
            get
            {
                if (!MeleeCore.IsLoaded) { _path = null; _set = null; _read = null; return false; }
                if (_path != MeleeCore.LoadedPath)
                {
                    _path = MeleeCore.LoadedPath; _set = null; _read = null;
                    if (Marshal.SizeOf<View>() != 128 || Marshal.SizeOf<Box>() != 24 ||
                        Marshal.OffsetOf<View>(nameof(View.Box0)).ToInt32() != 32) return false;
                    if (NativeLibrary.TryLoad(_path, out IntPtr h))
                    {
                        try
                        {
                            if (NativeLibrary.TryGetExport(h, "mtb_set_host_view", out IntPtr f)) _set = Marshal.GetDelegateForFunctionPointer<SetFn>(f);
                            if (NativeLibrary.TryGetExport(h, "mtb_read_host_offscreen", out f)) _read = Marshal.GetDelegateForFunctionPointer<ReadFn>(f);
                        }
                        finally { NativeLibrary.Free(h); } // MeleeCore owns the loaded module.
                    }
                }
                return _set != null && _read != null;
            }
        }
        public static int Set(ref View view)
        {
            if (!MeleeCore.EnterLive() || !Available) return MeleeCore.E_UNSUPPORTED;
            view.Size = 128;
            return _set(ref view);
        }
        public static int ReadBits() => MeleeCore.EnterLive() && Available ? _read() : MeleeCore.E_UNSUPPORTED;
    }
}
