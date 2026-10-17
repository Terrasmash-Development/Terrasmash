// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Engine
{
    /// <summary>
    /// R21 (task r21-turn-wire): the optional MTB v2.45 export mtb_set_article_turn(slot, 0/1) of task d2e-native (native-patch/README.md,
    /// v2.45). With it on and the slot's article aim on, a projectile of an aim_kind class fired from a special action (motion id &gt;= 341)
    /// at a target more than 4 units behind turns its owner first (facing, model, spawn position, velocity, capsules, ray). Off by default
    /// and cleared by every creation in the engine. The engine applies NO human mask: AutoAimSystem sends it for human slots only (R29).
    /// A DLL older than v2.45 has no such export: Set does nothing and client.log says so once per loaded DLL.
    /// </summary>
    public static class NativeArticleTurn
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SetFn(int slot, int enabled);
        private static SetFn _set;
        private static string _path;

        /// <summary>The "missing export" line goes to client.log; the synthetic binding test reads it instead.</summary>
        internal static Action<string> Log = message => ModContent.GetInstance<MeleeTerraria>()?.Logger.Info(message);

        public static bool Available
        {
            get
            {
                string path = MeleeCore.IsLoaded ? MeleeCore.LoadedPath : null;
                if (path != _path)
                {
                    _path = path;
                    _set = null;
                    if (path != null && MeleeCore.TryGetLoadedExport("mtb_set_article_turn", out var p))
                        _set = Marshal.GetDelegateForFunctionPointer<SetFn>(p);
                    else if (path != null)
                        Log?.Invoke("[aim] this melee_core.dll has no mtb_set_article_turn (MTB older than v2.45): \"Turn Toward Target When Firing\" does nothing");
                }
                return _set != null;
            }
        }

        public static int Set(int slot, bool enabled) => MeleeCore.EnterLive() && Available ? _set(slot, enabled ? 1 : 0) : MeleeCore.E_STATE;
    }
}
