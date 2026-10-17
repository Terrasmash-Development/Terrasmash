// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria;
using MeleeTerraria.Common.Players;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Hud;

namespace MeleeTerraria.Common.UI
{
	/// <summary>
	/// Melee's in-match HUD (docs/HUD_CONTROLS.md, "Implementacion", agent:melee-hud): per player the damage number (Melee's
	/// own digits, coloured by damage, with the "1" gap and the shake when hit), the % sign (or Melee's HP sign in stamina),
	/// the series emblem in the port's colour, the stock icons (or "icon x N" above five), and the match timer when there is
	/// a time limit, drawn through the HUD camera inside the 16:9 area. The pictures come from the user's own IfAll file
	/// (tools/hud_convert, a folder outside the mod); without them plain stand-ins are drawn. Everything is in
	/// Common/UI/Hud: the arithmetic (HudMath), the state machines (HudPanel), the drawing (HudPainter), the game side
	/// (HudSystem).
	///
	/// Damage modes (docs/DAMAGE_MODES.md section 12, kept): while the native engine runs, the numbers are the engine's
	/// (mtb_read_slot_match): stamina shows the HP left (Player_GetRemainingHP) with Melee's HP sign, coloured white -> {80,
	/// 0, 0} by 1 - clamp(hp, 0, 100) / 100, shaking when the HP drops; Smash (arena anchor) shows Player_GetDamage with %
	/// and the stocks; PercentKO (KO at 200 %) shows the percent with the single stock icon of a time match. Without the
	/// engine, the C# fighter's percent and stocks.
	///
	/// Inserted by Common/Systems/CharacterSelectSystem as the "MeleeTerraria: Percent HUD" layer (InterfaceScaleType.None since E-HUD-1).
	/// </summary>
	public static class MeleeHUD
	{
		public static bool Draw()
		{
			// HOOK 2 of docs/CSS_MATCH_START.md: nothing from Start until "GO!" ends (the game's fn_8016B784).
			if (!CssMatchStart.HudVisible)
				return true;
			if (Main.gameMenu || Main.hideUI || CssMatchStart.ScreenOpen)
				return true;
			if (HudConfig.Get?.ShowMeleeHud == false)
				return true;
			Player player = Main.LocalPlayer;
			if (player == null || !player.active)
				return true;
			if (!player.GetModPlayer<MeleePlayer>().MeleeModeActive && !Common.Engine.EngineDriver.CompanionsOnly)
				return true;
			HudSystem.Draw(Main.spriteBatch);
			return true;
		}
	}
}
