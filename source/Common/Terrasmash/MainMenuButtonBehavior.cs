// SPDX-License-Identifier: GPL-3.0-or-later
namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>
	/// What G and a tap of Select do (General - Controls &gt; Main menu button behavior).
	/// Pause menu is the default (pause-menu task). The saved numbers stay 0 and 1; Pause menu is 2.
	/// The Fast anchor key and holding Select do not read this: they always place or remove.
	/// </summary>
	public enum MainMenuButtonBehavior
	{
		/// <summary>Place the arena anchor at once, or remove a placed one at once, with no question.</summary>
		FastAnchor = 0,
		/// <summary>Ask, then open the Terrasmash Main Menu.</summary>
		MainMenu = 1,
		/// <summary>Open the Terrasmash pause menu (Common/Terrasmash/PauseMenu.cs): the world pauses as with Melee's START. The default.</summary>
		PauseMenu = 2,
	}

	/// <summary>
	/// The one default. A saved FastMeleeAnchor bool is not read back into this (g57). tModLoader never writes a value equal to
	/// the default, so a saved 0 (Fast anchor) or 1 (Main menu) keeps winning and only a page without the key reads Pause menu.
	/// </summary>
	public static class MainMenuButtonDefaults
	{
		public const MainMenuButtonBehavior Default = MainMenuButtonBehavior.PauseMenu; // g57-default
	}

	/// <summary>Which controller's Select is the anchor button, and when that press is ignored. Terraria-free.</summary>
	public static class AnchorSelect
	{
		/// <summary>
		/// Only the local fighter's pad (port 0, the same index <c>MeleeControls</c> reads). Another port's Select is a
		/// second player, and a keyboard-only port 0 (<paramref name="localPad"/> -1) has no Select. G stays the keyboard.
		/// With Pause menu, another human port's Select tap opens the pause menu for that port (ModesPlayer.ReadOtherSelects).
		/// </summary>
		public static bool Counts(int padIndex, int localPad) => localPad >= 0 && padIndex == localPad; // g57-pad

		/// <summary>Menus, the character select, the stage select, results, and a question already open.</summary>
		public static bool Blocked(bool modeMenu, bool characterSelect, bool stageSelect, bool results, bool flowBusy)
			=> modeMenu || characterSelect || stageSelect || results || flowBusy; // g57-block
	}
}
