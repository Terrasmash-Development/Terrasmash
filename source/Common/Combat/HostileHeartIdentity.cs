// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// One decision per NPC instance lifetime. OnSpawn starts a new lifetime, so a reused slot can roll again.
	/// A second NPCLoot on the same life (checkDead, DropEoWLoot) does not reroll. Each segment is its own instance.
	/// </summary>
	public sealed class HostileHeartIdentity : GlobalNPC
	{
		public override bool InstancePerEntity => true;

		public uint SpawnSerial { get; private set; }
		public uint ResolvedSerial { get; private set; }
		public bool Decided { get; private set; }
		public bool Rolled { get; private set; }
		public bool Dropped { get; private set; }

		public override void OnSpawn(NPC npc, IEntitySource source)
		{
			SpawnSerial++;
			ResolvedSerial = 0;
			Decided = false;
			Rolled = false;
			Dropped = false;
		}

		public bool AlreadyDecidedThisLife => Decided && ResolvedSerial == SpawnSerial;

		public void Commit(bool rolled, bool dropped)
		{
			Decided = true;
			ResolvedSerial = SpawnSerial;
			Rolled = rolled;
			Dropped = dropped;
		}
	}
}
