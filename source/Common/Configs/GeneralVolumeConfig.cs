// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Configs
{
	public class GeneralVolumeConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;
		private float _smashSongsVolume = 0.7f;
		private static GeneralVolumeConfig _preview;

		[Header("Volume")]
		[DefaultValue(0.7f)]
		[Range(0f, 1f)]
		[Increment(0.05f)]
		public float SmashSongsVolume
		{
			get => _smashSongsVolume;
			set { _smashSongsVolume = System.Math.Clamp(value, 0f, 1f); _preview = this; }
		}

		// Sliders edit a pending clone. Preview it while config is open; closing/cancelling
		// returns to the saved instance. Never cache a gain on a song instance.
		public static float SongGain
		{
			get
			{
				bool editing = Main.InGameUI?.CurrentState?.GetType().Name == "UIModConfig"
					|| Main.MenuUI?.CurrentState?.GetType().Name == "UIModConfig";
				if (!editing) _preview = null;
				return _preview?.SmashSongsVolume
					?? ModContent.GetInstance<GeneralVolumeConfig>().SmashSongsVolume;
			}
		}
	}
}
