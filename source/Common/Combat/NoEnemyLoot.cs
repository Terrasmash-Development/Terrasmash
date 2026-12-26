// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Terrasmash;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The No enemy loot cheat. An item that spawns from an NPC's own loot (<see cref="EntitySource_Loot"/>, which is also
	/// how coins and this mod's heart pickup are born) is removed while the cheat is on in Terrasmash, and only in single
	/// player (<see cref="Main.netMode"/> == <see cref="NetmodeID.SinglePlayer"/>). The config is ClientSide. This hook is
	/// not server authority: a multiplayer client does not suppress drops the server spawns, so multiplayer keeps the loot.
	/// Hearts (<see cref="WorldInteractSystem.IsHeart"/>: the mod's heart, a vanilla heart, a candy apple, a candy cane) and
	/// mana stars (a star, a soul cake, a sugar plum) stay. A death source, a player's drop and any other source stay.
	/// PreKill is not overridden: downed flags, progression, events and death effects still run.
	/// Known limits: gather does not move players on other clients (AnchorGatherHost sends no packet), and Terrasmash CPU
	/// ports stay closed (CpuDummies.ExcludeTerrasmashCpus). Neither is implemented here.
	/// </summary>
	public sealed class NoEnemyLootItem : GlobalItem
	{
		public override void OnSpawn(Item item, IEntitySource source)
		{
			if (item == null || source == null)
				return;
			bool loot = source is EntitySource_Loot from && from.Entity is NPC;
			// Single player only. NetmodeID.MultiplayerClient and Server keep the loot: this page is not authoritative.
			bool singlePlayer = Main.netMode == NetmodeID.SinglePlayer;
			if (!NoLootDecision.Remove(
				CheatsConfig.Get?.NoEnemyLoot == true,
				TerrasmashModes.TerrasmashOnlyAllowed(TerrasmashSystem.Mode),
				singlePlayer,
				loot ? NpcDropSource.Loot : NpcDropSource.Other,
				Kind(item)))
				return;
			item.TurnToAir();
			item.active = false;
		}

		static NpcDropKind Kind(Item item)
		{
			if (WorldInteractSystem.IsHeart(item))
				return NpcDropKind.Heart;
			if (item.type == ItemID.Star || item.type == ItemID.SoulCake || item.type == ItemID.SugarPlum)
				return NpcDropKind.ManaStar;
			if (item.type == ItemID.CopperCoin || item.type == ItemID.SilverCoin || item.type == ItemID.GoldCoin || item.type == ItemID.PlatinumCoin)
				return NpcDropKind.Coin;
			return NpcDropKind.Item;
		}
	}
}
