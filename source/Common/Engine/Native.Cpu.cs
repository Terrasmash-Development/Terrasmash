// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
    public static class CpuNative
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetFn(int slot, int level);
        private static SetFn _set;
        private static IntPtr _address;
        public static bool Available
        {
            get
            {
                if (!MeleeCore.TryGetLoadedExport("mtb_set_slot_cpu", out IntPtr fn))
                {
                    _address = IntPtr.Zero;
                    _set = null;
                    return false;
                }
                if (_address != fn)
                {
                    _set = Marshal.GetDelegateForFunctionPointer<SetFn>(fn);
                    _address = fn;
                }
                return _set != null;
            }
        }
        public static int Set(int slot, int level) => MeleeCore.EnterLive() && Available ? _set(slot, level) : MeleeCore.E_STATE;
    }
}
