// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Terrasmash
{
    internal static class InfiniteAirJumps
    {
        private static bool _warned;

        internal static void Sync(EngineSession session)
        {
            bool on = TerrasmashModes.TerrasmashOnlyAllowed(TerrasmashSystem.Mode) && CheatsConfig.Get?.InfiniteAirJumps == true;   // Terrasmash only (user rule 2026-10-22)
            if (!AirJumpsNative.TryBind())
            {
                if (on && !_warned && MeleeCore.IsLoaded)
                {
                    _warned = true;
                    session.Log("[air jumps] InfiniteAirJumps needs an engine build with mtb_set_air_jump_refill; option has no effect.");
                }
                return;
            }
            // Slot 0 is the local human; IsHuman describes only the extra slots.
            uint mask = 0;
            if (on)
            {
                mask = 1u;
                for (int slot = 1; slot < MeleeCore.MaxSlots; slot++)
                    if (session.IsHuman(slot)) mask |= 1u << slot;
            }
            int rc = AirJumpsNative.Set(mask);
            if (rc < 0) session.Log($"[air jumps] mtb_set_air_jump_refill({mask:X}): {MeleeCore.Describe(rc)}");
        }

        internal static void Clear()
        {
            if (AirJumpsNative.TryBind()) AirJumpsNative.Set(0);
        }
    }
}
