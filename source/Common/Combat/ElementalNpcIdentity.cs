// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Encounter serial for an NPC instance. Headless fixtures construct NPCs without tModLoader's
	/// global table, so this is not <c>GetGlobalNPC</c>. A new serial is issued on SetDefaults and OnSpawn.
	/// </summary>
	public sealed class ElementalNpcIdentity : GlobalNPC
	{
		private sealed class Identity
		{
			public uint Serial;
		}

		private static readonly ConditionalWeakTable<NPC, Identity> Identities = new();
		private static uint next;

		private static uint Next()
		{
			if (++next == 0) ++next;
			return next;
		}

		public static uint GetSerial(NPC npc) => Identities.GetValue(npc, _ => new Identity { Serial = Next() }).Serial;

		private static void Renew(NPC npc)
		{
			Identities.Remove(npc);
			Identities.Add(npc, new Identity { Serial = Next() });
		}

		public override void SetDefaults(NPC npc) => Renew(npc);

		public override void OnSpawn(NPC npc, IEntitySource source) => Renew(npc);
	}
}
