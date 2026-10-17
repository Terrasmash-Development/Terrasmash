// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.BossRush
{
	/// <summary>Where the "next round" keybind stands in the keyboard profile (the same three states as the arena anchor's key G).</summary>
	public enum KeyAssignment
	{
		/// <summary>The profile gives the keybind at least one key: its press is ModKeybind.JustPressed, nothing else.</summary>
		Assigned,
		/// <summary>The keybind had a key earlier in this session and now has none: the player removed it on purpose, it does nothing.</summary>
		Removed,
		/// <summary>No key, and none seen in this session (tModLoader gives a new keybind no key in an existing profile): the default key is read straight from the keyboard.</summary>
		NeverAssigned,
	}

	/// <summary>
	/// br-rounds-results round 2: the Boss Rush "next round" key ("Boss Rush: next round", ModKeybind BossRushNextRound, default N), as
	/// pure rules. N is free in Terraria's own input profiles (the user's input profiles.json: no trigger of any profile uses it) and among
	/// this mod's keys (X Z Space LeftControl Tab LeftShift I K J L O U P F8 G Y). There is no controller binding: the mod has no
	/// combo pattern for run-level actions (its host buttons, the auto-aim ones, are single configurable buttons in AimConfig).
	/// </summary>
	public static class NextRoundKey
	{
		public const string BindName = "BossRushNextRound";
		public const string DefaultKeyName = "N";

		/// <summary>
		/// A press edge. <paramref name="justPressed"/>: the ModKeybind's own press. With no key in the profile (and none removed on purpose)
		/// the default key is read straight from the keyboard (<paramref name="fallbackKeyDown"/>) as an edge, so a key held across ticks
		/// presses once. <paramref name="fallbackWasDown"/> is the caller's memory of the last tick.
		/// </summary>
		public static bool Pressed(bool justPressed, KeyAssignment state, bool fallbackKeyDown, ref bool fallbackWasDown)
		{
			if (justPressed)
			{
				fallbackWasDown = fallbackKeyDown;
				return true;
			}
			if (state != KeyAssignment.NeverAssigned)
			{
				fallbackWasDown = false;
				return false;
			}
			bool edge = fallbackKeyDown && !fallbackWasDown;
			fallbackWasDown = fallbackKeyDown;
			return edge;
		}

		/// <summary>
		/// The key does something only while a Boss Rush run is on and its round can be skipped (the director says: preparing, counting
		/// down, summoning or fighting), never in the results, in a Melee screen or the main menu, outside single player, or when the
		/// run is already ending.
		/// </summary>
		public static bool CanSkipNow(bool runActive, bool directorCanSkip, bool resultsActive, bool screenOpen, bool gameMenu, bool singlePlayer, bool endPending)
			=> runActive && directorCanSkip && !resultsActive && !screenOpen && !gameMenu && singlePlayer && !endPending;
	}
}
