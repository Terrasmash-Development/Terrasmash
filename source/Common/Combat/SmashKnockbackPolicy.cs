// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Whether FullMeleeKnockbackWithAnchor (on by default) applies to the live Smash (stock) anchor.
	/// IncomingKnockbackPolicy then uses Melee's normal reaction for an ordinary NPC. Projectiles are not
	/// classified here. Reaction ordinals match HitBridgeLogic.IncomingReaction: Normal 0, None 1, Light 2.
	/// AppliedSmash matches MatchRules.Smash.
	/// </summary>
	public static class SmashKnockbackPolicy
	{
		public const int ReactionNormal = 0;
		public const int ReactionNone = 1;
		public const int ReactionLight = 2;
		public const int AppliedSmash = 2;

		public static bool MatchLive(bool matchActive, bool gameMenu, bool inGameOptions, bool characterSelectOpen, bool otherMenu)
			=> matchActive && !gameMenu && !inGameOptions && !characterSelectOpen && !otherMenu;

		/// <summary>
		/// True only for an enabled option, a live G anchor that is not stamina, and rules the last creation actually applied as Smash.
		/// A pending recreate that still has Stamina rules does not act. A one-frame key press is not an input to this method.
		/// </summary>
		public static bool OptionActs(bool optionEnabled, bool anchorActive, bool anchorStamina, int appliedRules, bool matchLive)
			=> optionEnabled && anchorActive && !anchorStamina && appliedRules == AppliedSmash && matchLive;

		/// <summary>
		/// Flinchless off keeps the pre-T10 normal reaction. Bosses, minibosses and the normal-type list stay normal.
		/// optionActs (the option on, and a live stock anchor) promotes every other NPC from light (Falco laser) to normal.
		/// </summary>
		public static int NpcReaction(bool flinchlessEnabled, bool bossOrNormalOverride, bool optionActs)
		{
			if (!flinchlessEnabled || bossOrNormalOverride || optionActs)
				return ReactionNormal;
			return ReactionLight;
		}
	}
}
