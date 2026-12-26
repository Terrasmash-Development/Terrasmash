// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Configs
{
	/// <summary>
	/// "1. General - Cheats". <see cref="InfiniteAirJumps"/>, <see cref="ImmuneToEverything"/>, <see cref="RespectBossEnrage"/>
	/// and <see cref="NoEnemyLoot"/> are stored here and nowhere else.
	/// The air-jump refill reads this page (Common/Terrasmash/InfiniteAirJumps.cs), the hit bridge reads the immunity
	/// (Common/Combat/HitBridge.cs, HitBridgeLava.cs), and the no-loot cheat reads <see cref="NoEnemyLoot"/>
	/// (Common/Combat/NoEnemyLoot.cs). The Terrasmash pause menu's Cheats page edits these values and
	/// saves them through this page (ModConfig.SaveChanges). All four work only in Terrasmash mode (user rule 2026-10-22,
	/// TerrasmashModes.TerrasmashOnlyAllowed): Melee's original modes ignore them and the pause menu greys the Cheats entry out.
	/// Entering an original mode (STOCK, TIME, STAMINA or BOSS RUSH) turns every cheat off and saves it off
	/// (Common/Configs/CheatSession.cs, the same SaveChanges). Coming back to Terrasmash does not turn them on.
	/// A value saved on Character Select Screen is taken once
	/// (<see cref="ConfigLegacyImport"/>); after this page is saved, this file is the truth.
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

		/// <summary>
		/// pause-menu task. Off by default. On: nothing from Terraria hurts the human fighters (enemies, bosses, projectiles, traps and
		/// tiles, lava): no damage, no knockback, no hitstun, no debuff. CPU fighters never receive it. Hits between Melee fighters
		/// (another player, a CPU) are the engine's own and still land: the engine has no export to make a fighter intangible.
		/// Terrasmash mode only (HitBridge.CheatImmune).
		/// </summary>
		[DefaultValue(false)]
		public bool ImmuneToEverything = false;

		/// <summary>
		/// User, 2026-10-22: "que se respeten los biomas o el tiempo en el que el boss es mas fuerte, off por default". The bosses the
		/// pause menu's "Start boss fight here" summons in Terrasmash fight as at home while this is Off: the enrage their biome, depth or
		/// time of day gives (the Empress of Light by day, Duke Fishron away from the ocean, Plantera outside the jungle, the Golem outside the
		/// temple, Skeletron by day...) is not shown to their AI (BossRush/BossHere, BossEnvironment): while the boss's own AI call runs, the AI is told it
		/// is night when it asks for the hour and the zones and the surface it reads are the boss's home; the clock is never written. On: vanilla
		/// behaviour. Terrasmash mode only, like the other cheats; a boss that appears any other way, a natural one of the same type included, is not
		/// touched. The bosses covered (and those that are not) are listed in the tooltip; BossEnvironment's table is the source of that list.
		/// </summary>
		[DefaultValue(false)]
		public bool RespectBossEnrage = false;

		/// <summary>
		/// Off by default. On, in Terrasmash and in single player only: an enemy's own drops (items and coins) are removed
		/// as they spawn. This page is ClientSide and the hook is not server authority, so multiplayer keeps the loot.
		/// Hearts and mana stars stay, including this mod's heart pickups. Boss downed flags, progression, events and
		/// death effects still run (nothing returns false from PreKill). STOCK, TIME, STAMINA and BOSS RUSH ignore it,
		/// and switching into one of them saves it off with the other cheats.
		/// </summary>
		[DefaultValue(false)]
		public bool NoEnemyLoot = false;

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

		/// <summary>Immunity to everything is on (the live page; false without the page).</summary>
		public static bool Immune => Get?.ImmuneToEverything == true;
	}
}
