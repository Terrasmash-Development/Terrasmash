// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.Serialization;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Terrasmash;
using Newtonsoft.Json;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// "1. General - Controls". The controller layout and Main menu button behavior are stored here and nowhere else.
	/// <see cref="EngineConfig.ControllerLayout"/> reads and writes the layout, and the fight and every menu read
	/// <see cref="EngineConfig.GetButtonMap"/>, which asks <see cref="ButtonMap.For"/> for this preset. Saving the page
	/// applies the layout on the next frame: nothing caches the map. The layout does not change the keyboard.
	/// <see cref="KeyboardMeleeFighter"/> (off by default) is the only keyboard switch on this page. The Custom
	/// button list stays on EngineConfig. G and a Select tap read <see cref="MainMenuButton"/> (AnchorFlowSystem).
	/// The Fast anchor key and holding Select do not.
	/// </summary>
	public class ControlsConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>
		/// Nintendo (default), Xbox, GameCube/Dolphin or Custom. The numbers are the save: 0, 1, 2 and 3, so an old file
		/// that stored Custom as 2 still means Custom.
		/// </summary>
		[DefaultValue(ControllerPreset.NintendoSwitch)]
		public ControllerPreset ControllerLayout = ControllerPreset.NintendoSwitch;

		/// <summary>
		/// Main menu button behavior. Main menu (the default) asks, and Yes opens the Terrasmash Main Menu and ends the fight.
		/// Fast anchor places or removes the arena anchor at once. The save is the number: 0 place, 1 menu.
		/// G and a Select tap follow this. The Fast anchor key and holding Select always place or remove.
		/// A value saved on Character Select Screen is taken once. A saved FastMeleeAnchor bool is not this: On was its old default.
		/// </summary>
		[DefaultValue(MainMenuButtonDefaults.Default)]
		public MainMenuButtonBehavior MainMenuButton = MainMenuButtonDefaults.Default;

		/// <summary>
		/// Enable keyboard controls for Melee fighter. Off (the default): X, Z, Space, LeftControl, Tab, LeftShift,
		/// I J K L and the movement keys do not move the fighter. A controller still does. Character select, inventory,
		/// chat, menus, F8, G, the Fast anchor key, Y, N and the aim keys stay on the keyboard. On: the keyboard mixes into port 0 as before.
		/// </summary>
		[DefaultValue(false)]
		public bool KeyboardMeleeFighter = false;

		public static readonly (string From, string[] Keys)[] MovedKeys =
		{
			("EngineConfig", new[] { nameof(ControllerLayout) }), // g58-move
		};

		/// <summary>Layout 2 takes the button. Layout 1 already shipped with the controller preset (g58).</summary>
		public const int ButtonLayout = 2;

		public static readonly (string From, string[] Keys)[] ButtonMovedKeys =
		{
			("CssConfig", new[] { nameof(MainMenuButton) }), // g74-move
		};

		[JsonIgnore]
		public static ControlsConfig Get => ModContent.GetInstance<ControlsConfig>();

		// Newtonsoft writes this stamp even when Restore defaults omits the layout (it is the default).
#pragma warning disable CS0414
		[JsonProperty(ConfigLegacyImport.LayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _layout;
#pragma warning restore CS0414

		[OnDeserialized]
		private void AfterLoad(StreamingContext context)
		{
			if (ConfigLegacyImport.Take(this, nameof(ControlsConfig), MovedKeys))
				_layout = ConfigLegacyImport.Layout;
			// A page saved at layout 1 has the preset and no button. This stamp still copies a saved value, and a key already in this file wins.
			if (ConfigLegacyImport.TakeVersion(this, nameof(ControlsConfig), ButtonLayout, ButtonMovedKeys))
				_layout = ButtonLayout;
		}

		public override void OnLoaded() => KeyboardFighter.Publish(KeyboardMeleeFighter);

		public override void OnChanged() => KeyboardFighter.Publish(KeyboardMeleeFighter);
	}
}
