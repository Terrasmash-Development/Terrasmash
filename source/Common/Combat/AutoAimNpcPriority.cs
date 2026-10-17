// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.ID;

namespace MeleeTerraria.Common.Combat
{
    public static class AutoAimNpcPriority
    {
        /// <summary>Vanilla has no universal miniboss flag. Include its named elites and boss-head indicators.</summary>
        public static int Get(NPC npc)
        {
            int category = Direct(npc);
            // realLife is the host's actual shared-life root, not a proximity guess or a minion relation.
            int root = npc.realLife;
            if (root >= 0 && root < Main.maxNPCs && root != npc.whoAmI && Main.npc[root] is NPC owner && owner.active)
                category = System.Math.Max(category, Direct(owner));
            if (category > 0) return category;
            return BossFamilySpawn(npc) ? 1 : 0;
        }

        /// <summary>
        /// Boss-family provenance lives on the spawn global. A raw NPC has no entity globals yet;
        /// <c>GetGlobalNPC</c> throws on that object. Missing identity means the spawn was not a boss child.
        /// </summary>
        private static bool BossFamilySpawn(NPC npc)
        {
            if (npc == null) return false;
            try
            {
                return npc.TryGetGlobalNPC<AutoAimNpcIdentity>(out var id) && id != null && id.BossFamilySpawn;
            }
            catch (System.NullReferenceException)
            {
                return false;
            }
        }
        private static int Direct(NPC npc)
        {
            if (npc.boss || NPCID.Sets.ShouldBeCountedAsBoss[npc.type]) return 3;
            if (npc.GetBossHeadTextureIndex() >= 0 || NPCID.Sets.BossHeadTextures[npc.type] >= 0) return 2;
            return npc.type is NPCID.Mothron or NPCID.Paladin or NPCID.WyvernHead or NPCID.IceGolem
                or NPCID.SandElemental or NPCID.GoblinSummoner or NPCID.PirateCaptain or NPCID.PirateShip
                or NPCID.PirateShipCannon or NPCID.MartianSaucerCore or NPCID.BloodNautilus
                or NPCID.BigMimicCorruption or NPCID.BigMimicCrimson or NPCID.BigMimicHallow
                or NPCID.DD2DarkMageT1 or NPCID.DD2DarkMageT3 or NPCID.DD2OgreT2 or NPCID.DD2OgreT3
                or NPCID.DungeonGuardian ? 2 : 0;
        }
    }
}
