// SPDX-License-Identifier: GPL-3.0-or-later
using Terraria.ModLoader;
namespace MeleeTerraria.Common.Terrasmash
{
	/// <summary>Options of TERRASMASH! and the stage select (client side).</summary>
	public class TerrasmashConfig : Terraria.ModLoader.Config.ModConfig
	{
		// Keep moved keys when this old page is saved before their destination.
#pragma warning disable CS0169
		[Newtonsoft.Json.JsonExtensionData]
		private System.Collections.Generic.Dictionary<string, Newtonsoft.Json.Linq.JToken> _otherKeys;
#pragma warning restore CS0169

		public override Terraria.ModLoader.Config.ConfigScope Mode => Terraria.ModLoader.Config.ConfigScope.ClientSide;

		/// <summary>Where tools/sss_convert put Melee's stage select pictures, converted from YOUR disc (outside the mod on purpose).</summary>
		[Newtonsoft.Json.JsonIgnore]
		public string StageSelectFolder { get => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.StageSelectFolder; set => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.StageSelectFolder = value; }

		/// <summary>On (default): "Create Final Destination here" starts ON in the stage select (big-battlefield: a stage is built, see below).</summary>
		[System.ComponentModel.DefaultValue(true)]
		public bool CreateFinalDestinationByDefault = true;

		/// <summary>
		/// big-battlefield (user 2026-10-15): On (default): the stage the stage select starts on is Smash Ultimate's 8-player Big Battlefield;
		/// off: Final Destination. X cycles Big Battlefield, Final Destination and the terrain either way (StageSelectSystem.DefaultStageIndex).
		/// </summary>
		[System.ComponentModel.DefaultValue(true)]
		public bool BigBattlefieldByDefault = true;

		public static TerrasmashConfig Get => ModContent.GetInstance<TerrasmashConfig>();
	}
}
