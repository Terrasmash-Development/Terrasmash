// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.Serialization;
using MeleeTerraria.Common.Configs;
using Newtonsoft.Json;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.UI.Css
{
	/// <summary>
	/// The Melee select screen's own options (client side). The screen needs the native engine (Engine Config > Use
	/// Melee Engine) and single player; with either off it does not open by itself.
	/// </summary>
	public class CssConfig : ModConfig
	{
		// Keep moved keys when this old page is saved before their destination.
#pragma warning disable CS0169
		[Newtonsoft.Json.JsonExtensionData]
		private System.Collections.Generic.Dictionary<string, Newtonsoft.Json.Linq.JToken> _otherKeys;
#pragma warning restore CS0169

		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>On: Melee's character select screen opens every time you enter a world.</summary>
		[DefaultValue(true)]
		public bool ShowSelectScreenOnWorldEntry = true;

		/// <summary>On: the screen plays Melee's menu song from your own disc (see Converted Files Folder).</summary>
		[DefaultValue(true)]
		public bool MenuMusic = true;

		/// <summary>The song's volume, on top of Terraria's music volume.</summary>
		[DefaultValue(1f)]
		[Range(0f, 1f)]
		[Increment(0.05f)]
		public float MenuMusicVolume = 1f;

		/// <summary>On: "Ready" and "GO!" after the screen, the fighters waiting for GO.</summary>
		[DefaultValue(true)]
		public bool MatchStartCountdown = true;

		// g73: Infinite Air Jumps moved to CheatsConfig ("1. General - Cheats"). g74: Main menu button behavior moved to
		// ControlsConfig ("1. General - Controls"). A saved value of either stays in this file (JsonExtensionData) until its
		// page takes it once. Do not drop those keys here.

		// U16: the music of fights (a match of an original Melee mode: Melee Stock / Time, Special Melee Stamina; not TERRASMASH!).
		// The Melee menu's Custom Rules edits these (FightMusicSystem.SaveChoice); the defaults are the behaviour before U16.
		// Terraria's boss music always wins (user decision G13/U16): no option here; the future boss rush mode has a hook
		// (FightMusicSystem.SongBeatsBossMusic).

		/// <summary>Off (default): fights play Terraria's music. On: a Melee song from your own disc (Engine Config > Melee Files Dir).</summary>
		[Header("FightMusic")]
		[DefaultValue(false)]
		public bool SmashMusicInFights;

		/// <summary>
		/// The Melee song of fights: a .hps file name of SmashFightSongs; empty = Random (one pick per fight). hotfix-bossrush (item 3,
		/// user 2026-10-15: "la canción de destino final en los modos originales está bien"): Final Destination by default (it was
		/// Random). tModLoader's IgnoreAndPopulate never wrote the old default ("") to a saved file, so a file without the key loads
		/// Final Destination now, and a song the player picked stays theirs; Random picked from now on is saved as "" and kept.
		/// </summary>
		[DefaultValue(DefaultSmashFightSong)]
		public string SmashFightSong = DefaultSmashFightSong;

		/// <summary>Final Destination's song (SmashFightSongs.FinalDestination; this page is compiled without the catalog by the config tests).</summary>
		public const string DefaultSmashFightSong = "sp_end.hps";

		/// <summary>The Terraria song of fights (a MusicID); 0 = Automatic, Terraria decides as always.</summary>
		[DefaultValue(0)]
		[Range(0, 100)]
		public int TerrariaFightSong;

		/// <summary>The Melee song's volume in fights, on top of Terraria's music volume.</summary>
		[DefaultValue(1f)]
		[Range(0f, 1f)]
		[Increment(0.05f)]
		public float FightMusicVolume = 1f;

		/// <summary>
		/// Where tools/css_convert put the screen's pictures and song, converted from YOUR disc. Outside the mod on purpose:
		/// they are never packed or published. If the song is not there, it is read from Engine Config's Melee Files Dir.
		/// Compatibility accessor: the editable location now lives on Advanced - Assets.
		/// </summary>
		[Newtonsoft.Json.JsonIgnore]
		public string ConvertedFilesFolder { get => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.ConvertedFilesFolder; set => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.ConvertedFilesFolder = value; }

		/// <summary>The menu song file (Melee's own select screen song is menu01.hps).</summary>
		[Newtonsoft.Json.JsonIgnore]
		public string MenuSongFile { get => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.MenuSongFile; set => global::MeleeTerraria.Common.Configs.AssetsConfig.Get.MenuSongFile = value; }

		[DefaultValue(1f)]
		[Range(0f, 2f)]
		[Increment(0.05f)]
		public float Volume = 1f;

		public static readonly string[] GeneralMovedKeys = { nameof(Volume) };

		[DefaultValue(false)]
		public bool MinimalPlayerIndicators = false;

		public static CssConfig Get => ModContent.GetInstance<CssConfig>();

		/// <summary>
		/// The page's layout stamp (ConfigLegacyImport). DefaultValueHandling.Include on purpose: with tModLoader's Ignore|Populate a
		/// populate of "{}" ("Restore defaults") would set it back to 0 and the saved page would take the old file's value again.
		/// </summary>
#pragma warning disable CS0414   // written by AfterLoad and saved by Newtonsoft.Json; nothing else reads it
		[JsonProperty(ConfigLegacyImport.LayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _layout;
#pragma warning restore CS0414

		/// <summary>
		/// After every load: the old FastMeleeAnchor bool is still read from Damage Modes (ConfigLegacyImport) so an old
		/// file cannot throw, then dropped. A saved true was the old default, so it is not Fast anchor. Main menu button
		/// behavior is <see cref="MeleeTerraria.Common.Configs.ControlsConfig.MainMenuButton"/>; a saved MainMenuButton key
		/// stays in this file (JsonExtensionData) until that page takes it.
		/// </summary>
		[OnDeserialized]
		private void AfterLoad(StreamingContext context)
		{
			if (ConfigLegacyImport.Take(this, nameof(CssConfig), ("ModesConfig", new[] { "FastMeleeAnchor" })))
				_layout = ConfigLegacyImport.Layout;
			_otherKeys?.Remove("FastMeleeAnchor");
			if (ConfigLegacyImport.TakeVersion(this, nameof(CssConfig), 2, ("MeleeAudioConfig", GeneralMovedKeys)))
				_layout = 2;
		}
	}
}
