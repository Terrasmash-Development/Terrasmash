// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// "1. General - Cheats". <see cref="InfiniteAirJumps"/> is stored here and nowhere else.
	/// The air-jump refill reads this page (Common/Terrasmash/InfiniteAirJumps.cs). A value saved on
	/// Character Select Screen is taken once (<see cref="ConfigLegacyImport"/>); after this page is saved, this file is the truth.
	/// </summary>
	public class CheatsConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>
		/// U07 (u07-air-jumps). Off by default. In Terrasmash mode the human fighters can keep jumping in the air (Kirby and Jigglypuff
		/// included); CPU fighters never get it. Needs an engine build with mtb_set_air_jump_refill (v2.43), else it has no effect
		/// (Common/Terrasmash/InfiniteAirJumps.cs). g73: it left "1. General - Character Select Screen". It was born in TerrasmashConfig,
		/// never installed; a true saved later on CssConfig is kept.
		/// </summary>
		[DefaultValue(false)]
		public bool InfiniteAirJumps = false;

		public static readonly (string From, string[] Keys)[] MovedKeys =
		{
			("CssConfig", new[] { nameof(InfiniteAirJumps) }), // g73
		};

		// Newtonsoft writes this stamp even when Restore defaults omits the option (it is the default).
#pragma warning disable CS0414
		[JsonProperty(ConfigLegacyImport.LayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _layout;
#pragma warning restore CS0414

		[OnDeserialized]
		private void AfterLoad(StreamingContext context)
		{
			if (ConfigLegacyImport.Take(this, nameof(CheatsConfig), MovedKeys))
				_layout = ConfigLegacyImport.Layout;
		}

		public static CheatsConfig Get => ModContent.GetInstance<CheatsConfig>();
	}
}
