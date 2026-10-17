// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	public sealed class NpcDamageLifetime : GlobalNPC
	{
		public override void OnSpawn(NPC npc, IEntitySource source) => NpcDamageProfile.OnSpawn(npc);
	}
}
