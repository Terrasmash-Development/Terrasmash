// SPDX-License-Identifier: GPL-3.0-or-later
using System.Threading;
using Terraria;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
    /// <summary>Physical item identity changes on SetDefaults, even when an item index/object is recycled.</summary>
    public sealed class HeartItemLifetime : GlobalItem
    {
        public override bool InstancePerEntity => true;
        private static long _next;
        internal ulong Serial;
        private static ulong Next()
        {
            ulong serial = unchecked((ulong)Interlocked.Increment(ref _next));
            return serial != 0 ? serial : unchecked((ulong)Interlocked.Increment(ref _next));
        }
        public override void SetDefaults(Item item)
        {
            Serial = Next();
        }
        public override GlobalItem Clone(Item from, Item to)
        {
            var clone = (HeartItemLifetime)base.Clone(from, to);
            clone.Serial = Next();
            return clone;
        }
        internal static void Retire(Item item) => item.GetGlobalItem<HeartItemLifetime>().Serial = 0;
        internal static ulong Id(Item item)
        {
            var state = item.GetGlobalItem<HeartItemLifetime>();
            if (state.Serial == 0) state.Serial = Next();
            return state.Serial;
        }
    }
}
