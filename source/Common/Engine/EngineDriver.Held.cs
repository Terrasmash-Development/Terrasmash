// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Systems;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Engine
{
    // lote GG: Terraria holds a fighter P1 (Shimmer, the Wall of Flesh's tongue without its bridge, another mod's mount).
    public static partial class EngineDriver
    {
        /// <summary>
        /// Slot 0 is out of the engine only because Terraria holds P1's body: he is still in the match (his life is kept, no verdict is
        /// given without him), unlike the Terrarian, whose slot is out too.
        /// </summary>
        public static bool LocalHeld => !_gaveUp && _session?.LocalHeld == true;

        /// <summary>
        /// From MeleePlayer.PreUpdate while Terraria holds a living fighter P1. With partners, slot 0 leaves the engine (so it cannot
        /// move, attack, be hit or lose a stock) and the partners go on, on the Terrarian's path (<see cref="StepCompanions"/>). Alone,
        /// or with a DLL without mtb_replace_slot, the engine waits as before.
        /// </summary>
        public static void HoldLocal(Player p)
        {
            if (p == null || !Applies(p) || !HasCompanions)
                return;
            if (!_session.LocalDetached)
            {
                if (!DetachLocal())
                    return;
                _session.LocalHeld = true;
            }
            if (_session.LocalHeld)
                StepCompanions(p);
        }

        /// <summary>A held P1's partners wait behind the screens that take the game's input, as a free P1's do.</summary>
        internal static bool HeldBehindUi => _session?.LocalHeld == true
            && (MeleeCursorSystem.Active || CharacterSelectSystem.IsOpen || StageSelectSystem.IsOpen);

        /// <summary>Terraria moved P1, or has just let go of him: the engine's fighter is put back at his feet.</summary>
        private static bool NeedsResync(Player p) => _session.LocalHeld || Vector2.Distance(Feet(p), _targetFeet) > ResyncMarginPx;

        /// <summary>
        /// After a hold: the carried re-creation (MatchLife gives P1 his stocks and damage back). <see cref="RejoinLocal"/> gives a new
        /// life, so it stays for the hand-over it was made for.
        /// </summary>
        private static bool Resync(Player p)
            => _session.LocalHandOverSeen && !_session.LocalHeld && HasCompanions
                ? RejoinLocal(p, WantedCharKind)
                : SpawnAt(p, "resync", SpawnPlacement.Reason.Resync);
    }
}
