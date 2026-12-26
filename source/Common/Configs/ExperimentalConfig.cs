// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.Serialization;
using MeleeTerraria.Common.Combat;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// "3. Experimental": the options that are not finished or not settled, kept apart from the General and Advanced pages so a player
	/// does not turn one on by accident. Both are off by default and both were on "1. General - Hit Bridge" before (the extra fighter
	/// flag was on its own page, ExtraFighterTargetConfig, before U04). Client-side; every value is read live where it is used.
	/// <para>
	/// Saved values move here without loss (<see cref="ConfigLegacyImport"/>): this page takes both keys from the Hit Bridge file and
	/// the extra fighter flag, when Hit Bridge was never saved by the U04 layout, from the retired page's file. Hit Bridge keeps the two
	/// keys in its extension data and writes them back when it is saved, and it carries the retired page's flag into its file at its
	/// first load, so saving Hit Bridge, this page, or both in any order never loses a value. After this page is saved, its file is the truth.
	/// </para>
	/// </summary>
	public class ExperimentalConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		public static ExperimentalConfig Instance => ModContent.GetInstance<ExperimentalConfig>();

		/// <summary>
		/// Off by default (a missing key stays off; a saved true is kept). Captured when a session starts
		/// (<see cref="CpuEnemySession"/>): while that capture is on, in Terrasmash only, a declared CPU and Terraria enemies
		/// may hit each other through the hit bridge. Healing, loot and grabs stay closed. cpu-focus phase A: the same capture opens the
		/// character screen's CPU ports (P2-P4, Melee's Versus AI) in Terrasmash and gives each CPU an automatic focus on a Terraria enemy
		/// that its Fox / Falco lasers are aimed at (<see cref="CpuFocusDirector"/>, AutoAimSystem.CpuFocus.cs).
		/// Changing it mid-session waits for the next Terrasmash start. Was on "1. General - Hit Bridge".
		/// </summary>
		[DefaultValue(false)]
		public bool TerrasmashCpuEnemies;

		/// <summary>
		/// Off by default. The character screen reads it when it opens (X on the screen turns it on) and a Stock start checks it: a
		/// Stock match already running goes on. In Terrasmash it is read live, so turning it off or on mid-match stops or starts the
		/// Terrarian's hits against the fighters at once.
		/// </summary>
		[DefaultValue(false)]
		public bool TerrarianPvpEnabled;

		/// <summary>
		/// Client-side request flag, off by default. When it is on, and only in single-player while the engine owns the
		/// local fighter, supported vanilla selectors can target local human ports 2-4. Wall of Flesh is not supported.
		/// This flag does not swap or rewrite the real player and deliberately cannot enable the rejected real-Player swap.
		/// Was on "1. General - Hit Bridge" (U04), and before that on its own page, ExtraFighterTargetConfig.
		/// </summary>
		[DefaultValue(false)]
		public bool ExperimentalExtraFighterTargeting;

		/// <summary>The keys this page took from Hit Bridge (the same list Hit Bridge keeps in its extension data).</summary>
		public static readonly string[] MovedKeys = { nameof(TerrasmashCpuEnemies), nameof(ExperimentalExtraFighterTargeting) };

		/// <summary>
		/// The page's layout stamp. DefaultValueHandling.Include on purpose: with tModLoader's Ignore|Populate a populate of "{}"
		/// ("Restore defaults") would set it back to 0 and the saved page would take the old files' values again next time.
		/// </summary>
#pragma warning disable CS0414   // written by AfterLoad and saved by Newtonsoft.Json; nothing else reads it
		[JsonProperty(ConfigLegacyImport.LayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _layout;
#pragma warning restore CS0414

		/// <summary>Keys this build does not own (anything a newer build wrote), written back unchanged so saving this page never deletes a saved value.</summary>
#pragma warning disable CS0169   // only Newtonsoft.Json touches it
		[JsonExtensionData]
		private Dictionary<string, JToken> _otherKeys;
#pragma warning restore CS0169

		/// <summary>
		/// After every load of this page, until it has been saved: Hit Bridge's file gives both keys (a key it has wins over everything
		/// else); and while Hit Bridge has never been saved by the U04 layout the retired extra fighter page gives that flag. A Hit Bridge
		/// saved by U04 or later without the key had the flag at its default (or, from this layout on, carries it), so the retired page
		/// is not read again: a flag the player turned off stays off.
		/// </summary>
		[OnDeserialized]
		private void AfterLoad(StreamingContext context)
		{
			bool hitBridgeSaved = ConfigLegacyImport.Stamped(nameof(HitBridgeConfig));
			(string From, string[] Keys) retired = (HitBridgeConfig.RetiredExtraFighterPage, hitBridgeSaved ? Array.Empty<string>() : new[] { nameof(ExperimentalExtraFighterTargeting) });
			// The retired page first, Hit Bridge second: a later source overwrites an earlier one.
			if (ConfigLegacyImport.Take(this, nameof(ExperimentalConfig), retired, (nameof(HitBridgeConfig), MovedKeys)))
				_layout = ConfigLegacyImport.Layout;
		}
	}
}
