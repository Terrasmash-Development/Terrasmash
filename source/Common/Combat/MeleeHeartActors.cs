// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Multiplayer;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.Rendering;

namespace MeleeTerraria.Common.Combat
{
    /// <summary>A private cohort for heart consumers only. It never registers synthetic Main.player entries.</summary>
    internal static class MeleeHeartActors
    {
        internal static bool WorldSession(out EngineSession session)
        {
            session = EngineDriver.Session;
            return !Main.gameMenu && Main.netMode == NetmodeID.SinglePlayer && !MatchEnvironmentSystem.PauseWorld
                && !EngineDriver.GaveUp && session?.Mesh != null && session.Ready && MeleeHealingNative.Available;
        }

        internal static bool HostIsNative(EngineSession session, Player host)
            => host != null && !session.LocalDetached && EngineDriver.Active(host) && !EngineDriver.HostMovedPlayer(host);

        internal static bool Connected(EngineSession session, int slot)
        {
            if (slot == 0)
                return Main.LocalPlayer != null && Main.LocalPlayer.active && !Main.LocalPlayer.dead
                    && HostIsNative(session, Main.LocalPlayer) && MeleeCharacterLightSystem.LocalInputPresent(MeleeControls.ControllersDirect,
                    MeleeMatchSetup.Current, MeleeControls.PreferredControllerIndex);
            int pad = LocalPads.ControllerOfSlot(slot);
            // R29 (InteractionPolicy): the hearts enemies drop never heal or go to a CPU fighter.
            return InteractionPolicyHost.MeetsNpcs(session, slot, InteractionPolicy.Operation.Heal) && pad >= 0 && MeleeGamepads.IsConnected(pad);
        }

        internal static bool Read(EngineSession session, int slot, out MeleeHealingNative.State hp,
            out MtbFighterState state, DummyBody body, MtbHurtbox[] hurt)
        {
            hp = default; state = default;
            if (!Connected(session, slot) || MeleeHealingNative.Read(slot, 0, out hp) < 0 || hp.Alive == 0
                || MeleeCore.ReadStateSlot(slot, out state) < 0 || state.Generation != hp.Generation || state.Frame != hp.Frame
                || DummyBody.Bodyless(in state)) return false;
            int count = HitBridgeVictimNative.HasHurtboxes ? HitBridgeVictimNative.ReadHurtboxes(slot, hurt) : 0;
            body.Set(slot, in state, session.Mesh.OriginPxX, session.Mesh.OriginPxY, hurt, Math.Max(0, count));
            return body.Live;
        }

        internal static bool ClosestNeedsHp(NPC npc, bool vanilla)
        {
            if (!WorldSession(out var session)) return vanilla;
            Span<HeartDropLogic.Candidate> candidates = stackalloc HeartDropLogic.Candidate[259];
            int count = 0;
            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player player = Main.player[i];
                // Ephemeral P2-P4 leases are the same native humans added below. They are not extra Terrarians.
                if (player == null || !player.active || player.dead || HeartParticipantGlue.IsRegistryBody(player)
                    || (i == Main.myPlayer && HostIsNative(session, player))) continue;
                candidates[count++] = new(i * 4, player.Center.X, player.Center.Y, player.statLife < player.statLifeMax2);
            }
            var body = new DummyBody();
            var hurt = new MtbHurtbox[DummyBody.MaxCapsules];
            for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
            {
                if (!Read(session, slot, out var hp, out _, body, hurt)) continue;
                // A percent-only body remains a nearest actor but cannot request host HP drops.
                candidates[count++] = new(Main.myPlayer * 4 + slot, body.BoxX + body.BoxW / 2,
                    body.BoxY + body.BoxH / 2, hp.NeedsHp);
            }
            int best = HeartDropLogic.Closest(candidates[..count], npc.Center.X, npc.Center.Y);
            return best >= 0 && candidates[best].NeedsHp;
        }
    }
}
