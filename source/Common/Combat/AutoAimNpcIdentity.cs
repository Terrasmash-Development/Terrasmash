// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
    // A spawn serial distinguishes even same-type reuse of the same NPC object and slot.
    public sealed class AutoAimNpcIdentity : GlobalNPC
    {
        public override bool InstancePerEntity => true;
        private static ulong _serial;
        private ulong _generation;
        public ulong Generation => _generation == 0 ? _generation = ++_serial : _generation;
        // Spawn provenance survives owner death/recycling; unrelated nearby NPCs never inherit priority.
        public int ParentId { get; private set; } = -1;
        public ulong ParentGeneration { get; private set; }
        public bool BossFamilySpawn { get; private set; }
        public override void OnSpawn(NPC npc, IEntitySource source)
        {
            _generation = ++_serial;
            ParentId = -1; ParentGeneration = 0; BossFamilySpawn = false;
            if (source is EntitySource_Parent parent && parent.Entity is NPC owner && owner != npc)
            {
                ParentId = owner.whoAmI;
                ParentGeneration = owner.TryGetGlobalNPC<AutoAimNpcIdentity>(out var identity) ? identity.Generation : 0;
                BossFamilySpawn = AutoAimNpcPriority.Get(owner) > 0;
            }
        }
    }
}
