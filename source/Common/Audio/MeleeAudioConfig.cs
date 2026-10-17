// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Audio
{
	/// <summary>
	/// Options of Melee's own sound (docs/SOUNDS.md, "Implementación"). Its own ModConfig: EngineConfig belongs to
	/// another piece of the mod and is not edited from here.
	/// </summary>
	public class MeleeAudioConfig : ModConfig
	{
		// Keep moved keys when this old page is saved before their destination.
#pragma warning disable CS0169
		[Newtonsoft.Json.JsonExtensionData]
		private System.Collections.Generic.Dictionary<string, Newtonsoft.Json.Linq.JToken> _otherKeys;
#pragma warning restore CS0169

		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>Play the sound the engine mixes (the fighters' sound effects and voices).</summary>
		[DefaultValue(true)]
		public bool PlayMeleeSounds = true;

		/// <summary>Folder that holds audio\us\smash2.sem and audio\us\*.ssm, written from the user's own disc by
		/// tools/sound_extract/extract_audio_us.py. Never part of the mod.</summary>
		[Newtonsoft.Json.JsonIgnore]
		public string AudioRoot { get => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.AudioRoot; set => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.AudioRoot = value; }

		/// <summary>Melee's mix times Terraria's sound volume times this.</summary>
		[Newtonsoft.Json.JsonIgnore]
		public float Volume { get => global::MeleeTerraria.Common.UI.Css.CssConfig.Get?.Volume ?? 1f; set { if (global::MeleeTerraria.Common.UI.Css.CssConfig.Get != null) global::MeleeTerraria.Common.UI.Css.CssConfig.Get.Volume = value; } }
	}
}
