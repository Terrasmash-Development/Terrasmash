// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace MeleeTerraria.Common.Combat
{
    /// <summary>
    /// R21: which ports (P1..P4, one bit each) play in Auto Aim Assist Mode, saved with the local Terraria character like its
    /// other client settings (MeleePlayer's fighter, CssPlayer's Custom Rules), so the choice lasts into the next games until
    /// the player toggles it again (AimConfig.AutoAimToggleButton, D-pad down). P2-P4 are ephemeral identities with no player
    /// file (LocalParticipantIdentities skips their saves), so the character in the world keeps all four ports' bits. Keyed by
    /// port, never by controller index: a controller that moves to another port does not take a preference along. Only the mode
    /// is saved; never a target, the marker's state or a hold in progress.
    /// g46: every port starts ON. A new character, and a save that never stored a choice, stay ON. An explicit OFF is
    /// <c>autoAimAssistOffPorts</c> (one bit per port, including 0xF when all four are off) and reloads as OFF. A save from before
    /// this change has <c>autoAimAssistPorts</c> only when at least one port was ON; those bits keep their meaning (set = ON,
    /// clear = OFF). That key was omitted when every port was OFF, the same bytes as "never chose", so an old all-OFF file loads
    /// ON. The new key is what makes a chosen OFF survive. When both keys are present, the off-ports key wins.
    /// </summary>
    public sealed class AutoAimAssistPlayer : ModPlayer
    {
        /// <summary>Legacy ON-mask. Present only in saves from before g46, and only when at least one port was ON.</summary>
        private const string Key = "autoAimAssistPorts";
        /// <summary>Ports the player turned OFF. Absent, with no legacy key, means every port is ON.</summary>
        private const string OffKey = "autoAimAssistOffPorts";
        private const int DefaultOn = 0xF;
        private int _ports = DefaultOn;

        public override void SaveData(TagCompound tag)
        {
            int off = (~_ports) & 0xF;
            if (off != 0)
                tag[OffKey] = off;
        }

        public override void LoadData(TagCompound tag)
        {
            // The off-ports key is the record written from here on, so it wins when a legacy ON-mask is still beside it.
            if (tag.ContainsKey(OffKey))
                _ports = (~tag.GetInt(OffKey)) & 0xF;
            else if (tag.ContainsKey(Key))
                _ports = tag.GetInt(Key) & 0xF;
            else
                _ports = DefaultOn;
        }

        /// <summary>The store of the character in the world, or null (no real local player).</summary>
        private static AutoAimAssistPlayer Local
            => LocalParticipantRegistry.IsRealLocal(Main.LocalPlayer) ? Main.LocalPlayer.GetModPlayer<AutoAimAssistPlayer>() : null;

        /// <summary>Port <paramref name="port"/> (0 = P1) plays in Auto Aim Assist Mode. False when there is no real local player.</summary>
        public static bool IsOn(int port) => (uint)port < 4 && Local is { } store && (store._ports >> port & 1) != 0;

        /// <summary>Flips the port's mode; false (nothing changed) when there is no character to keep it.</summary>
        public static bool Toggle(int port, out bool on)
        {
            on = false;
            if ((uint)port >= 4 || Local is not { } store)
                return false;
            store._ports ^= 1 << port;
            on = (store._ports >> port & 1) != 0;
            return true;
        }
    }
}
