// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace MeleeTerraria.Common.Engine
{
    /// <summary>MTB v2.26 additive CSS setup (agent:codex-teams' private DLL reported minor 22; renumbered at integration 2, where 22 is
    /// the hit bridge for the CPU dummies). Found by name: a DLL without mtb_set_teams plays free-for-all (TeamMatchSetup). 44 bytes,
    /// four-byte fields, native little endian.</summary>
    public static class MeleeTeamsNative
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MtbTeams
        {
            public uint Size;
            public int Enabled, FriendlyFire, Team0, Team1, Team2, Team3, Costume0, Costume1, Costume2, Costume3;
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetTeamsFn(ref MtbTeams t);
        private static SetTeamsFn _set;
        private static string _path;
        public static bool Available
        {
            get
            {
                if (!MeleeCore.IsLoaded) return false;
                if (_path != MeleeCore.LoadedPath)
                {
                    _path = MeleeCore.LoadedPath;
                    _set = null;
                    if (Marshal.SizeOf<MtbTeams>() == 44 && NativeLibrary.TryGetExport(NativeLibrary.Load(_path), "mtb_set_teams", out var fn))
                        _set = Marshal.GetDelegateForFunctionPointer<SetTeamsFn>(fn);
                }
                return _set != null;
            }
        }
        public static int Set(ref MtbTeams t)
        {
            t.Size = 44;
            return MeleeCore.EnterLive() && Available ? _set(ref t) : MeleeCore.E_STATE;
        }
    }
}
