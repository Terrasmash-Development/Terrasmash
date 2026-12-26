// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.Multiplayer;

namespace MeleeTerraria.Common.Engine
{
    public static class TeamMatchSetup
    {
        public static int PortForSlot(TerrasmashMatchPlan p, int slot)
        {
            var cpu = new bool[4];
            for (int i = 0; i < 4; i++) cpu[i] = p.Kinds[i] == PortKind.Cpu;
            int local = CpuDummyRules.LocalPort(cpu, p.CharKinds, p.Port0IsTerrarian);
            if (local < 0) local = 0;
            return slot == 0 ? local : slot == local ? 0 : slot;
        }
        public static int[] TeamsOfSlots(TerrasmashMatchPlan p)
        {
            var t = new int[4];
            for (int i = 0; i < 4; i++) t[i] = p.TeamOf[PortForSlot(p, i)];
            return t;
        }
        /// <summary>The new TIME contract is available alongside the additive teams export.
        /// Older DLLs keep their original match rules and CPU referee.</summary>
        public static bool UsesNativeTime(TerrasmashMatchPlan p) => p?.Mode == TerrasmashMode.Time && MeleeTeamsNative.Available
            && !global::MeleeTerraria.Common.UI.Results.ResultsSystem.SuddenDeathRunning;

        public static int PrepareMatch(TerrasmashMatchPlan p, ref MeleeModesNative.MtbMatch match, Action<string> fallback = null)
        {
            int rc = Configure(p, fallback);
            // The world party respawns indefinitely; retail stamina would end when only one team survives.
            if (rc >= 0 && p?.Mode == TerrasmashMode.Terrasmash && match.RulesMode == MeleeModesNative.RulesStamina)
                match.EndPolicy = MeleeModesNative.EndHold;
            if (rc >= 0 && UsesNativeTime(p)) { match.MatchKind = 0; match.Stocks = 0; }
            return rc;
        }

        public static int Configure(TerrasmashMatchPlan p, Action<string> fallback = null)
        {
            if (p == null) return 0;
            if (!MeleeTeamsNative.Available)
            {
                if (p.Teams)
                {
                    // Update the effective plan so HUD, referee and results also use free-for-all.
                    p.Teams = false;
                    fallback?.Invoke("Team Battle is unavailable with this engine build; playing free-for-all.");
                }
                return 0;
            }
            var t = TeamsOfSlots(p); var c = new int[4];
            for (int i = 0; i < 4; i++) c[i] = Math.Clamp(p.Costumes[PortForSlot(p, i)], 0, 5);
            var rules = new MeleeTeamsNative.MtbTeams { Enabled = p.Teams ? 1 : 0, FriendlyFire = p.FriendlyFire ? 1 : 0,
                Team0 = t[0], Team1 = t[1], Team2 = t[2], Team3 = t[3], Costume0 = c[0], Costume1 = c[1], Costume2 = c[2], Costume3 = c[3] };
            return MeleeTeamsNative.Set(ref rules);
        }
    }
}
