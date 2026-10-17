// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using MeleeTerraria.Common.Audio;
using MeleeTerraria.Common.Engine;

namespace MeleeTerraria.Common.Combat
{
    /// <summary>Hooks retain their actual host Player argument. Cooperating mods can inspect the native recipient here.</summary>
    public static class MeleeHeartPickupContext
    {
        public static int Slot { get; internal set; } = -1;
        public static uint Generation { get; internal set; }
        public static uint Life { get; internal set; }
        public static uint Frame { get; internal set; }
        public static ulong ItemLifetime { get; internal set; }
    }

    internal static class MeleeHeartCollector
    {
        private static readonly HashSet<ulong> InFlight = new();
        private static readonly HashSet<int> InFlightIndices = new();
        private static readonly DummyBody[] Bodies = { new(), new(), new(), new() };
        private static readonly MtbHurtbox[] Hurt = new MtbHurtbox[DummyBody.MaxCapsules];
        internal static int Accepted, FullConsumed, HookConsumed, Rejected;

        private static bool SameItem(int index, Item item, ulong serial, int type, int stack)
            => ReferenceEquals(Main.item[index], item) && item.active && item.type == type && item.stack == stack
                && HeartItemLifetime.Id(item) == serial;

        internal static void Reset()
        {
            InFlight.Clear(); InFlightIndices.Clear(); foreach (var body in Bodies) body.Clear();
            MeleeHeartPickupContext.Slot = -1;
            MeleeHeartPickupContext.Generation = MeleeHeartPickupContext.Life = MeleeHeartPickupContext.Frame = 0;
            MeleeHeartPickupContext.ItemLifetime = 0;
        }

        internal static void Collect(Player host, EngineSession session)
        {
            if (!MeleeHeartActors.WorldSession(out var current) || current != session) return;
            for (int index = 0; index < Main.maxItems; index++)
            {
                Item item = Main.item[index];
                if (!item.active || !WorldInteractSystem.IsHeart(item) || item.noGrabDelay != 0 || item.shimmerTime != 0
                    || !HeartParticipantGlue.ReservationMatchesHost(host, item.playerIndexTheItemIsReservedFor)
                    || (item.shimmered && item.velocity.Length() >= 0.2f)) continue;
                ulong serial = HeartItemLifetime.Id(item);
                if (InFlight.Contains(serial) || InFlightIndices.Contains(index)) continue;
                int type = item.type, stack = item.stack, nearest = -1;
                float distance = float.MaxValue;
                var health = default(MeleeHealingNative.State);
                // Native recipients own no Terraria inventory. Keep the host's inventory veto. Grab range does not collect.
                if (!host.CanAcceptItemIntoInventory(item)) continue;
                for (int slot = 0; slot < MeleeCore.MaxSlots; slot++)
                {
                    var body = Bodies[slot]; body.Clear();
                    if (!MeleeHeartActors.Read(session, slot, out var hp, out _, body, Hurt)
                        || !HostileHeartPolicy.PickupByTouch(body.Touches(item.position.X, item.position.Y, item.width, item.height))) continue;
                    float d = Vector2.DistanceSquared(item.Center, new Vector2(body.BoxX + body.BoxW / 2, body.BoxY + body.BoxH / 2));
                    // Pickup chooses physical proximity, including full bodies; it does not reserve hearts for the injured.
                    if (d < distance) { distance = d; nearest = slot; health = hp; }
                }
                if (nearest < 0) continue;
                var target = Bodies[nearest];
                // A detached Terrarian retains vanilla physical priority when closer to this item.
                if (!MeleeHeartActors.HostIsNative(session, host) && host.active && !host.dead && Vector2.DistanceSquared(host.Center, item.Center) <= distance) continue;
                bool previousChecking = WorldInteractSystem.CheckingPickup;
                int previousSlot = MeleeHeartPickupContext.Slot;
                uint previousGen = MeleeHeartPickupContext.Generation, previousLife = MeleeHeartPickupContext.Life, previousFrame = MeleeHeartPickupContext.Frame;
                ulong previousItem = MeleeHeartPickupContext.ItemLifetime;
                InFlight.Add(serial); InFlightIndices.Add(index);
                try
                {
                    WorldInteractSystem.CheckingPickup = true;
                    MeleeHeartPickupContext.Slot = nearest; MeleeHeartPickupContext.Generation = health.Generation;
                    MeleeHeartPickupContext.Life = health.Life; MeleeHeartPickupContext.ItemLifetime = serial;
                    MeleeHeartPickupContext.Frame = health.Frame;
                    if (!ItemLoader.CanPickup(item, host) || !SameItem(index, item, serial, type, stack)) continue;
                    // Recheck the touch after the pickup hooks. A heart that only sits in grab range stays where it fell.
                    if (!SameItem(index, item, serial, type, stack)
                        || !HostileHeartPolicy.PickupByTouch(target.Touches(item.position.X, item.position.Y, item.width, item.height))) continue;
                    bool vanillaPickup = CombinedHooks.OnPickup(item, host);
                    if (!SameItem(index, item, serial, type, stack)) continue;
                    if (!vanillaPickup)
                    {
                        // OnPickup(false) means the mod handled the item: vanilla consumes it, without a second heal.
                        HeartItemLifetime.Retire(item); Main.item[index] = new Item(); HookConsumed++; continue;
                    }
                    if (!MeleeHeartActors.WorldSession(out var afterCallback) || afterCallback != session
                        || !MeleeHeartActors.Read(session, nearest, out var now, out _, target, Hurt)
                        || now.Generation != health.Generation || now.Life != health.Life || now.Frame != health.Frame
                        || !HostileHeartPolicy.PickupByTouch(target.Touches(item.position.X, item.position.Y, item.width, item.height))) { Rejected++; continue; }
                    int result = MeleeHealingNative.QueueHeart(in now, serial, type);
                    if (result <= 0) { Rejected++; continue; }
                    // Acceptance is an explicit receipt, including a live full-health noop. No immediate HP delta is required.
                    HeartItemLifetime.Retire(item); Main.item[index] = new Item();
                    if (result == MeleeHealingNative.Full) FullConsumed++;
                    else
                    {
                        Accepted++;
                        // One life-up phrase per accepted heal. Full and duplicate receipts do not play.
                        if (result == MeleeHealingNative.Queued)
                            MeleeLifeUpAudio.OnQueued(nearest, now.Generation, now.Life, serial, type);
                    }
                    // Particles stay native. Do not also play Terraria's Grab.
                }
                finally
                {
                    InFlight.Remove(serial); InFlightIndices.Remove(index);
                    WorldInteractSystem.CheckingPickup = previousChecking;
                    MeleeHeartPickupContext.Slot = previousSlot; MeleeHeartPickupContext.Generation = previousGen;
                    MeleeHeartPickupContext.Life = previousLife; MeleeHeartPickupContext.ItemLifetime = previousItem;
                    MeleeHeartPickupContext.Frame = previousFrame;
                }
            }
        }
    }
}
