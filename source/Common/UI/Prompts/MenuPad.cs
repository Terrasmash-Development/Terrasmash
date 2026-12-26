// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria.ModLoader;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Input;

namespace MeleeTerraria.Common.UI.Prompts
{
	/// <summary>
	/// The buttons of the MENUS (menu-ab): every screen the mod draws that a controller drives reads its buttons through the map this gives, not the fight's
	/// (<see cref="EngineConfig.GetButtonMap"/>): accept is the button printed A on that controller, back the one printed B, whatever "Controller layout" says.
	/// The family is the one the icons use: the Button icons option when it is a pick by hand, else the controller itself (a Switch pad's A is its right button,
	/// a PlayStation pad's cross is its bottom one). The fight never sees these maps.
	/// </summary>
	public static class MenuPad
	{
		/// <summary>The fight's layout (the option), unchanged.</summary>
		public static ButtonMap Gameplay => ModContent.GetInstance<EngineConfig>()?.GetButtonMap() ?? ButtonMap.Default;

		/// <summary>The map of P1's controller (controllers-screen: never the one another player touched last), for the lines the screens write and for a screen with one reader.</summary>
		public static ButtonMap Map()
		{
			PromptStyle.Touch();
			return MenuButtonMaps.ForMenus(Gameplay, PromptStyle.PadFamily);
		}

		/// <summary>The map of one controller: its own printed letters (a Switch pad and an Xbox pad in the same room accept with different buttons).</summary>
		public static ButtonMap MapForPad(int pad)
		{
			PromptStyle.Touch();
			ButtonIconChoice choice = ModContent.GetInstance<ControlsConfig>()?.ButtonIcons ?? ButtonIconChoice.Auto;
			return MenuButtonMaps.ForMenus(Gameplay, InputPrompts.FamilyOfPad(pad, choice == ButtonIconChoice.Off ? ButtonIconChoice.Auto : choice));
		}

		/// <summary>The device and the family of the pictures of a prompt for the player of <paramref name="port"/> whose controller is <paramref name="pad"/> (-1: none).</summary>
		public static PromptContext ContextOfPort(int port, int pad)
		{
			PromptDevice device = InputPrompts.DeviceOfPort(port, pad);
			PromptFamily family = InputPrompts.PictureFamilyOfPad(pad);
			return new PromptContext(family, device);
		}
	}
}
