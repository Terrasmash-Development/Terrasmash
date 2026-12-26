// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Combat
{
	/// <summary>What spawned the item, as far as the no-loot cheat cares. A gift, a tile, a death source and a player's drop are <see cref="Other"/>.</summary>
	public enum NpcDropSource
	{
		/// <summary>EntitySource_Loot whose entity is an NPC (NPC.GetSource_Loot: the NPC's own drops, coins included).</summary>
		Loot,
		Other,
	}

	/// <summary>
	/// What the item is. Hearts and mana stars are kept (they are not loot in the user's sense, and the mod's own heart
	/// pickup is a heart item from the same loot source). Coins and every other item are loot.
	/// </summary>
	public enum NpcDropKind
	{
		Item,
		Coin,
		Heart,
		ManaStar,
	}

	/// <summary>
	/// Whether an item that just spawned is removed. The cheat has to be on, the mode has to be Terrasmash, and the
	/// game has to be single player. A loot drop from an NPC is removed, except a heart or a mana star. Any other source
	/// is kept. This does not decide death: PreKill is not involved, so downed flags, progression and death effects still run.
	/// Known limits, not done here: gather does not move players on other clients, Terrasmash CPUs stay excluded, and
	/// this cheat is not server authority. singlePlayer is Main.netMode == NetmodeID.SinglePlayer.
	/// A multiplayer client cannot suppress drops the server spawns, so multiplayer keeps the loot.
	/// </summary>
	public static class NoLootDecision
	{
		public static bool Remove(bool cheatOn, bool terrasmash, bool singlePlayer, NpcDropSource source, NpcDropKind kind)
		{
			if (!cheatOn || !terrasmash) // nl-gate
				return false;
			if (!singlePlayer) // nl-single
				return false;
			if (source != NpcDropSource.Loot) // nl-source
				return false;
			if (kind == NpcDropKind.Heart || kind == NpcDropKind.ManaStar) // nl-heart
				return false;
			return true;
		}
	}
}
