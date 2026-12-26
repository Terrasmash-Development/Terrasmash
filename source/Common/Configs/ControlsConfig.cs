// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.Serialization;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.UI.Prompts;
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
	/// button list stays on EngineConfig. G and a Select tap read <see cref="MainMenuButton"/> (ModesPlayer: PauseMenuSystem or
	/// AnchorFlowSystem). The Fast anchor key and holding Select do not. The Terrasmash pause menu's "Melee settings" page edits
	/// this page in place (PauseConfigRows, saved through ModConfig.SaveChanges).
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
		/// Main menu button behavior. Pause menu (the default since the pause-menu task) pauses the match and opens the Terrasmash
		/// pause menu. Main menu asks, and Yes opens the Terrasmash Main Menu and ends the fight. Fast anchor places or removes the
		/// arena anchor at once. The save is the number: 0 place, 1 menu, 2 pause menu; a saved 0 or 1 keeps winning.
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

		/// <summary>
		/// Button icons (the pictures of Kenney's Input Prompts Pixel, CC0, inside the mod): on-screen hints show a picture where they name a button or a key
		/// (A / B / X / Y, LB / RB, LT / RT, Start, the D-pad, Enter, Esc, G...). Auto draws the controller in use (Xbox when XInput or no controller; a
		/// PlayStation, Switch or GameCube pad by its name on the FNA route); Xbox, PlayStation, Switch and GameCube pick one by hand; Off keeps the words.
		/// A control a family has no picture for keeps its word.
		/// </summary>
		[DefaultValue(ButtonIconChoice.Auto)]
		public ButtonIconChoice ButtonIcons = ButtonIconChoice.Auto;

		/// <summary>
		/// The user's rule (2026-10-23): a controller the system names as Nintendo (Switch Pro, Joy-Con, NSO pads, licensed Switch pads, an
		/// 8BitDo in Switch mode) keeps the Nintendo layout, and a GameCube controller or adapter the GameCube layout, whether Controller
		/// layout is Nintendo or Xbox, through Steam Input too (PadFaces). Off: one layout for every controller, as before.
		/// </summary>
		[DefaultValue(true)]
		public bool NintendoControllersOwnLetters = true;

		/// <summary>
		/// Steam Input's own "Use Nintendo Button Layout" (on in Steam by default), which the game cannot read: on, a Nintendo controller
		/// through Steam arrives by its letters. Only Nintendo and GameCube controllers through Steam Input depend on it.
		/// </summary>
		[DefaultValue(true)]
		public bool SteamNintendoButtonLayout = true;

		/// <summary>
		/// traps-switches: the left face button (Xbox X, PlayStation Square, Switch Y; Y on a GameCube pad; the keyboard's jump key) toggles a
		/// lever, switch, timer or detonator within reach of the fighter, instead of jumping (Common/Mechanisms/MechanismSystem.cs). Off: the
		/// button always does what the layout says, for competitive matches. Pressure plates and trap damage do not read this switch.
		/// </summary>
		[DefaultValue(true)]
		public bool FighterSwitches = true;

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

		public override void OnLoaded() => Publish();

		public override void OnChanged() => Publish();

		private void Publish()
		{
			KeyboardFighter.Publish(KeyboardMeleeFighter);
			PadFacesOptions.Publish(NintendoControllersOwnLetters, SteamNintendoButtonLayout);
		}
	}
}
