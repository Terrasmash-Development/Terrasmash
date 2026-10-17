// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>What the mod answers when Terraria asks for the local player's death (Player.KillMe, through ModPlayer.PreKill).</summary>
	public enum TerrariaDeathAnswer
	{
		/// <summary>Not the mod's to answer: another client's player, or no world (the main menu). Terraria's own death runs.</summary>
		Allow,
		/// <summary>TERRASMASH! (and whenever no original-mode match is on): the instant respawn at the safe spot, full HP.</summary>
		Respawn,
		/// <summary>An original mode's match (STOCK, TIME, STAMINA) is on: the match ends (TerrasmashSystem.MatchOver).</summary>
		EndMatch,
	}

	/// <summary>
	/// Never Terraria's death in a Melee mode (user rule D-user-melee-match-end; docs/CSS_MATCH_START.md, "Arreglos tras la
	/// verificación"). The Terrarian selection uses vanilla death; selected Melee fighters always retain this protection,
	/// including temporary host movement ownership and the final stock. Player.KillMe (tModLoader IL, KillMe
	/// IL_001C..IL_002E) calls PlayerLoader.PreKill (the AND of every ModPlayer.PreKill) and returns at once when it is false,
	/// BEFORE DropItems (mediumcore, IL_0308), DropItems + KillMeForGood (hardcore: the character file is deleted, IL_0319 /
	/// IL_031F), dead = true (IL_092B) and DropCoins (softcore, IL_0A0C). So for the local player in a world the answer is
	/// never <see cref="TerrariaDeathAnswer.Allow"/> while a Melee fighter is selected: TerrasmashPlayer.PreKill returns false, puts the life back to full and
	/// lets TerrasmashSystem answer the way the mode answers a KO. Terraria-free (the fire tests run it).
	/// </summary>
	public static class TerrariaDeathRule
	{
		/// <param name="localPlayer">The dying player is this client's own (Player.whoAmI == Main.myPlayer).</param>
		/// <param name="inWorld">A world is being played (!Main.gameMenu).</param>
		/// <param name="mode">The mode of the match in progress (TerrasmashSystem.Mode: TERRASMASH! outside a match).</param>
		/// <param name="meleeSelected">A Melee fighter is selected, even if its movement is temporarily owned by Terraria.</param>
		public static TerrariaDeathAnswer Answer(bool localPlayer, bool inWorld, TerrasmashMode mode, bool meleeSelected = true)
		{
			if (!localPlayer || !inWorld || !meleeSelected)
				return TerrariaDeathAnswer.Allow;
			return TerrasmashModes.Arena(mode) == ArenaKind.MapAnchor ? TerrariaDeathAnswer.EndMatch : TerrariaDeathAnswer.Respawn;
		}

		/// <summary>The chat line when a Terraria death would have ended an original mode's match (English, visible).</summary>
		public const string EndMatchNotice = "GAME! A Terraria hit would have killed you: the match is over (nothing was dropped).";
	}
}
