// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.UI.Results
{
	/// <summary>The match end's own options (client side; docs/TERRASMASH_MODES.md, "Final de partida como Melee").</summary>
	public class ResultsConfig : ModConfig
	{
		// Keep moved keys when this old page is saved before their destination.
#pragma warning disable CS0169
		[Newtonsoft.Json.JsonExtensionData]
		private System.Collections.Generic.Dictionary<string, Newtonsoft.Json.Linq.JToken> _otherKeys;
#pragma warning restore CS0169

		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>
		/// Where tools/result_convert put the match end's pictures ("GAME!", "TIME!") and the results screen's poses, converted
		/// from YOUR disc. Outside the mod on purpose: they are never packed or published. Without them the screen draws its own
		/// stand-ins and no 3D pose.
		/// </summary>
		[Newtonsoft.Json.JsonIgnore]
		public string ConvertedResultsFolder { get => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.ConvertedResultsFolder; set => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.ConvertedResultsFolder = value; }

		/// <summary>On: the results screen plays the winner's victory fanfare from your disc (Engine Config's Melee Files Dir).</summary>
		[DefaultValue(true)]
		public bool VictoryFanfare = true;

		/// <summary>The fanfare's volume, on top of Terraria's music volume.</summary>
		[DefaultValue(1f)]
		[Range(0f, 1f)]
		[Increment(0.05f)]
		public float FanfareVolume = 1f;

		public static ResultsConfig Get => ModContent.GetInstance<ResultsConfig>();
	}
}
