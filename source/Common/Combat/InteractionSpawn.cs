// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.DataStructures;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// R29 / D12: what spawned a Terraria projectile, read from its IEntitySource (InteractionPolicy.SpawnOrigin turns it into an
	/// origin; HitBridgeProjectile.OnSpawn stores it, so a later owner change or reflect never rewrites it). EntitySource_Parent
	/// is every "from this entity" source of tModLoader (AI, hit effect, death, on-hit, item use, buff, mount); AEntitySource_Tile
	/// is wiring and a broken, updated, shaken or interacted tile; EntitySource_TileEntity a placed tile entity. Anything else
	/// (misc or an unknown mod source) is Other, and no source is None: both stay Unknown.
	/// WorldEvent and OldOnesArmy are explicit environment sources, never inferred from an active invasion.
	/// Only tModLoader types here, so the synthetic test runs it against the real host assembly.
	/// </summary>
	public static class InteractionSpawn
	{
		public static InteractionPolicy.Spawn Of(IEntitySource source, out Projectile parent)
		{
			parent = null;
			switch (source)
			{
				case null:
					return InteractionPolicy.Spawn.None;
				case EntitySource_Parent from:
					switch (from.Entity)
					{
						case NPC:
							return InteractionPolicy.Spawn.Npc;
						case Projectile projectile:
							parent = projectile;
							return InteractionPolicy.Spawn.Projectile;
						case Player:
							return InteractionPolicy.Spawn.Terrarian;
						default:
							return InteractionPolicy.Spawn.Other;
					}
				// Explicit world controllers only; an NPC parent above always stays NPC.
				case EntitySource_WorldEvent:
				case EntitySource_OldOnesArmy:
					return InteractionPolicy.Spawn.WorldEvent;
				case AEntitySource_Tile:
				case EntitySource_TileEntity:
					return InteractionPolicy.Spawn.Tile;
				default:
					return InteractionPolicy.Spawn.Other;
			}
		}
	}
}
