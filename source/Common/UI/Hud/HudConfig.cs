// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.UI.Hud
{
	/// <summary>The Melee HUD's own options (client side). docs/HUD_CONTROLS.md, "Implementacion".</summary>
	public class HudConfig : ModConfig
	{
		// Keep moved keys when this old page is saved before their destination.
#pragma warning disable CS0169
		[Newtonsoft.Json.JsonExtensionData]
		private System.Collections.Generic.Dictionary<string, Newtonsoft.Json.Linq.JToken> _otherKeys;
#pragma warning restore CS0169

		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>Where each player's panel goes.</summary>
		public enum HudPanelPlacement
		{
			/// <summary>Melee's VS: four fixed places, each port in its own (rules x0_3 = 4). The default.</summary>
			Versus = 0,
			/// <summary>ifAll_802F343C's tables for 1..4 players (the 1P modes): centred by how many play.</summary>
			ByPlayerCount = 1,
		}

		/// <summary>On (default): Melee's HUD (percent, stocks, emblem, timer) is drawn during a match.</summary>
		[DefaultValue(true)]
		public bool ShowMeleeHud = true;

		[DefaultValue(HudPanelPlacement.Versus)]
		public HudPanelPlacement PanelPlacement = HudPanelPlacement.Versus;

		/// <summary>
		/// Where tools/hud_convert put the HUD's pictures, converted from YOUR IfAll.usd. Outside the mod on purpose: they
		/// are never packed or published. Without them the HUD draws plain stand-ins.
		/// </summary>
		[Newtonsoft.Json.JsonIgnore]
		public string ConvertedHudFolder { get => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.ConvertedHudFolder; set => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.ConvertedHudFolder = value; }

		public static HudConfig Get => ModContent.GetInstance<HudConfig>();
	}
}
