// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.ComponentModel;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Modes
{
	/// <summary>
	/// The damage-mode options (docs/DAMAGE_MODES.md section 13), "Advanced - Damage Modes" in Mod Configuration since U04. Client-side: the engine drives the local player only.
	/// Every change applies at the NEXT fighter creation (the arena anchor, a fighter pick, a resync), never to the life in
	/// progress: an 80 % is never turned into HP or the other way round (section 12).
	/// During a match, Stocks, TimeLimitSeconds and StaminaHp are the ones it started with (Terrasmash.MatchNumbers).
	/// </summary>
	public class ModesConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>
		/// Without an arena anchor: false (the default) = stamina, Melee's HP mode; true = percent with a KO at the threshold
		/// (not in Melee). The 200 % mode needs the engine's mtb_respawn_percent; a DLL without it stays in stamina.
		/// </summary>
		[DefaultValue(false)]
		public bool PercentKO;

		/// <summary>The percent at which PercentKO ends a life (the engine's float, read after the step).</summary>
		[DefaultValue(200)]
		[Range(1, 999)]
		public int PercentKOThreshold = 200;

		/// <summary>Stamina HP. 150 is Melee's (its menu offers nothing else); any other value is an extension of the mod.</summary>
		[DefaultValue(150)]
		[Range(1, 999)]
		public int StaminaHp = 150;

		/// <summary>Stocks of a match with the arena anchor (Smash rules). Stamina always has 1.</summary>
		[DefaultValue(4)]
		[Range(1, 99)]
		public int Stocks = 4;

		/// <summary>Seconds of a Smash match's timer, 0 = no timer (stored in the rules; the timer's end is not checked yet).</summary>
		[DefaultValue(0)]
		[Range(0, 5999)]
		public int TimeLimitSeconds;

		/// <summary>
		/// The arena keys when Settings > Controls gives them no key: true (the default) = G for "Place arena anchor" and Insert
		/// for "Fast anchor", read from the keyboard; false = no key, the arena only through the select screen. A key removed in
		/// the same session is respected whatever this says; across restarts only this switch is lasting (tModLoader does not save an unbound key).
		/// </summary>
		[DefaultValue(true)]
		public bool AnchorKeyFallback = true;

		/// <summary>
		/// Boss Rush v2.2 (user answers 110, 119, 120, 2026-10-15): Terraria's bosses keep their progression order; a mod boss joins by
		/// its detected progression, or, without one, by life: before the first Terraria boss whose life reaches it, and when the two
		/// lives are comparable (the higher at most the lower x (1 + this percent)) a coin says who goes first and the other fights
		/// right after. 0 = a coin only on equal lives.
		/// Common/BossRush/BossRushRules.cs (BossRushRunBuilder). Replaces v2's BossRushVanillaChancePercent, which no build ever
		/// shipped (an unknown key in an old config file is simply dropped).
		/// </summary>
		[DefaultValue(25)]
		[Range(0, 200)]
		public int BossRushLifeTolerancePercent = 25;

		/// <summary>
		/// Keys this page no longer owns: BlastZonesKONormalEnemies (now "General - Hit Bridge") and FastMeleeAnchor (retired in
		/// g57: still read so an old file does not throw, then dropped; everyone gets Main menu). Anything a newer build wrote is
		/// kept here too. They are written back unchanged when this page is saved, so saving it never deletes a saved value (U04).
		/// </summary>
#pragma warning disable CS0169   // only Newtonsoft.Json touches it (it fills the dictionary when it loads and writes it back when it saves)
		[JsonExtensionData]
		private Dictionary<string, JToken> _otherKeys;
#pragma warning restore CS0169
	}
}
