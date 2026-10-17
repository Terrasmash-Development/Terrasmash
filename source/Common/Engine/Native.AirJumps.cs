// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
    // Optional v2.43 capability, bound from the engine already loaded by MeleeCore.
    public static class AirJumpsNative
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetFn(uint mask);
        private static SetFn _set;
        private static string _path;
        public static bool TryBind()
        {
            if (!MeleeCore.IsLoaded) return false;
            if (_path == MeleeCore.LoadedPath) return _set != null;
            _path = MeleeCore.LoadedPath;
            _set = null;
            IntPtr h = IntPtr.Zero;
            try
            {
                h = NativeLibrary.Load(_path);
                if (NativeLibrary.TryGetExport(h, "mtb_set_air_jump_refill", out IntPtr fn))
                    _set = Marshal.GetDelegateForFunctionPointer<SetFn>(fn);
            }
            catch { return false; }
            finally { if (h != IntPtr.Zero) NativeLibrary.Free(h); }
            return _set != null;
        }
        public static int Set(uint mask) => MeleeCore.EnterLive() && TryBind() ? _set(mask) : MeleeCore.E_STATE;
    }
}
