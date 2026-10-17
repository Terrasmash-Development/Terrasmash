// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Fighters;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;

namespace MeleeTerraria.Common.Rendering
{
    /// <summary>A small host-world light, submitted anew each tick only for a live Melee body.</summary>
    public sealed class MeleeCharacterLightSystem : ModSystem
    {
        internal static bool LocalInputPresent(bool direct, IMeleeMatchSetup setup, int preferred)
        {
            if (!direct)
                return true; // Terraria's keyboard/legacy input path has no direct controller owner.
            if (setup == null)
                return false;
            if ((setup is MeleeMatchSetup localSetup && localSetup.Port0KeyboardOnly)
                || !setup.Port0HadController)
                return true;
            // Resolve ownership, not the last sample: disconnect publishes -1; explicit keyboard-only is different.
            return MeleeMatchSetup.ResolveLocalPad(setup, preferred) >= 0;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer
                || Main.instance?.GraphicsDevice == null)
                return;
            EngineSession session = EngineDriver.Session;
            Player local = Main.LocalPlayer;
            if (session?.Mesh == null || !session.Ready || EngineDriver.GaveUp
                || local == null || !local.active)
                return;

            for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
            {
                if (slot == 0)
                {
                    if (local.dead || !EngineDriver.Active(local) || EngineDriver.HostMovedPlayer(local))
                        continue;
                    if (!LocalInputPresent(MeleeControls.ControllersDirect, MeleeMatchSetup.Current,
                        MeleeControls.PreferredControllerIndex))
                        continue;
                }
                else
                {
                    if (!session.HasOther(slot) || !session.IsHuman(slot))
                        continue;
                    int controller = LocalPads.ControllerOfSlot(slot);
                    if (controller < 0 || !MeleeGamepads.IsConnected(controller))
                        continue;
                }

                MtbFighterState state = slot == 0 ? session.State : session.OtherStates[slot];
                if (DummyBody.Bodyless(in state) || MeleeRoster.IndexOfCss(state.CharKind) < 0)
                    continue;
                // State positions are feet, in Melee units; lift to the torso in host world pixels.
                Vector2 center = EngineDriver.UnitsToWorld(state.PosX, state.PosY + 6f);
                if (!float.IsFinite(center.X) || !float.IsFinite(center.Y)
                    || center.X < 16f || center.Y < 16f
                    || center.X >= (Main.maxTilesX - 1) * 16f || center.Y >= (Main.maxTilesY - 1) * 16f)
                    continue;
                // Terraria owns attenuation and daylight mixing; this is not a screen overlay or global light.
                Lighting.AddLight(center, 0.28f, 0.26f, 0.23f);
            }
        }
    }
}
