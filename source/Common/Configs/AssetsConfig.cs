// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Configs
{
	public class AssetsConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;
		private static readonly AssetsConfig Fallback = new();
		public static AssetsConfig Get => ModContent.GetInstance<AssetsConfig>() ?? Fallback;

		// Empty means the folder under the player data root (TerrasmashLocations). A saved path is kept as written.
		[DefaultValue("")]
		public string EngineDllPath = "";

		[DefaultValue("")]
		public string MeleeFilesDir = "";

		[DefaultValue("")]
		public string ModelsDir = "";

		[DefaultValue("")]
		public string ConvertedFilesFolder = "";

		[DefaultValue("menu01.hps")]
		public string MenuSongFile = "menu01.hps";

		[DefaultValue("")]
		public string ConvertedHudFolder = "";

		[DefaultValue("")]
		public string ConvertedResultsFolder = "";

		[DefaultValue("")]
		public string AudioRoot = "";

		[DefaultValue("")]
		public string StageSelectFolder = "";

		public static readonly (string From, string[] Keys)[] MovedKeys =
		{
			("EngineConfig", new[] { "EngineDllPath", "MeleeFilesDir", "ModelsDir" }),
			("CssConfig", new[] { "ConvertedFilesFolder", "MenuSongFile" }),
			("HudConfig", new[] { "ConvertedHudFolder" }),
			("ResultsConfig", new[] { "ConvertedResultsFolder" }),
			("MeleeAudioConfig", new[] { "AudioRoot" }),
			("TerrasmashConfig", new[] { "StageSelectFolder" }),
		};
		// Newtonsoft writes this stamp even when Restore defaults omits every asset key.
#pragma warning disable CS0414
		// Preserve the stamp through Restore defaults.
#pragma warning disable CS0414
		[JsonProperty(ConfigLegacyImport.LayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _layout;
#pragma warning restore CS0414
#pragma warning restore CS0414
		[OnDeserialized]
		private void AfterLoad(StreamingContext context)
		{
			if (ConfigLegacyImport.Take(this, nameof(AssetsConfig), MovedKeys))
				_layout = ConfigLegacyImport.Layout;
		}
	}
}
