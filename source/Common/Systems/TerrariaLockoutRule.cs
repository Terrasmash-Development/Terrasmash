// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Systems
{
	/// <summary>
	/// The decision of <see cref="TerrariaLockout.IsLockedOutTool"/> on plain facts, so it can be tested outside the game
	/// (tools/damage/DeflectTests.cs). THIS FILE MUST STAY TERRARIA-FREE.
	///
	/// A projectile of the locked-out local player that comes from Terraria's own tools -- friendly, not hostile, not a trap's, not a
	/// town NPC's, not this mod's own, owned by a player the lockout blocks -- never hurts an NPC or another player. One exception
	/// (task d2d-reflect, review R1 finding 1): an enemy's projectile a human fighter REFLECTED is friendly and the local player's after
	/// the reflect (that is how Terraria lets it hit NPCs), but it is the fighter's Melee reflect, not a Terraria tool, so it is let through.
	/// </summary>
	public static class TerrariaLockoutRule
	{
		public static bool IsLockedOutTool(bool friendly, bool hostile, bool trap, bool npcProj, bool ownModContent, bool ownerIsPlayer,
		                                   bool ownerBlocked, bool reflectedByFighter)
			=> friendly && !hostile && !trap && !npcProj && !ownModContent && ownerIsPlayer && ownerBlocked && !reflectedByFighter;
	}
}
