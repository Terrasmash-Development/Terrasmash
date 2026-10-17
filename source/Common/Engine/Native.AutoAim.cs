// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
    /// <summary>Optional MTB v2.30 export. Target positions are Melee units, Y up; no NPC pointers cross the ABI.</summary>
    public static class NativeAutoAim
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SetFn(int slot, int enabled, float x, float y);
        private static SetFn _set;
        private static string _path;
        public static bool Available
        {
            get
            {
                string path = MeleeCore.IsLoaded ? MeleeCore.LoadedPath : null;
                if (path != _path)
                {
                    _path = path;
                    _set = null;
                    if (path != null && MeleeCore.TryGetLoadedExport("mtb_set_article_aim", out var p))
                        _set = Marshal.GetDelegateForFunctionPointer<SetFn>(p);
                }
                return _set != null;
            }
        }
        public static int Set(int slot, bool enabled, float x = 0, float y = 0)
            => MeleeCore.EnterLive() && Available ? _set(slot, enabled ? 1 : 0, x, y) : MeleeCore.E_STATE;
    }
}
