// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Terraria.GameContent.Creative;
using System.ComponentModel;
using System.Runtime.Serialization;
using MeleeTerraria.Common.Configs;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// The hit bridge's own settings (docs/HIT_BRIDGE.md, last section), "General - Hit Bridge" in Mod Configuration: the options a
	/// player picks. U04 moved the technical tuning to <see cref="HitBridgeAdvancedConfig"/> ("Advanced - Hit Bridge"); the
	/// accessors at the end keep the bridge's code reading them as before. Client-side: the bridge only runs for the local
	/// player in single player, like the native engine it talks to. Every value is read live, so a change applies on the
	/// next hit; nothing here needs a reload.
	/// </summary>
	public class HitBridgeConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		/// <summary>U04: "Damage To Enemies" goes from 0 to this (the user's maximum); a saved value above it is read as this.</summary>
		public const float MaxDamageToEnemies = 8f;

		/// <summary>
		/// On: while the native engine owns the fighter, its Melee hitboxes hit Terraria enemies, and Terraria enemies,
		/// projectiles and traps hit the fighter through Melee's own damage, knockback and hitstun. Off (or a melee_core.dll
		/// without the bridge): the old behaviour.
		/// </summary>
		[Header("General")]
		[DefaultValue(true)]
		public bool EnableHitBridge = true;

		/// <summary>
		/// N03, off by default. On: while the arena anchor is placed (key G), an ordinary Terraria enemy that a fighter has hit,
		/// that was inside the anchor's blast zones and then leaves them while launched by a fighter's hit is KO'd (a normal Terraria kill). One that appears outside is
		/// never KO'd for being there: it has to come in first. Bosses, minibosses, boss parts, the Martian Probe, town NPCs and
		/// critters never. Single player. Common/Modes/NpcBlastZoneSystem.cs. U04: General (it was in Damage Modes, before that here).
		/// </summary>
		[DefaultValue(false)]
		public bool BlastZonesKONormalEnemies;

		// ExperimentalExtraFighterTargeting and TerrasmashCpuEnemies live on the Experimental page now (ExperimentalConfig, "3. Experimental").
		// Their saved values come from this page's file (and, for the first one, from the retired ExtraFighterTargetConfig page): see
		// AfterLoad and MovedToExperimentalKeys.

		// ------------------------------------------------------------ Melee -> Terraria

		/// <summary>Multiplier of the normalized fraction of enemy max health (one strike per activation). Every enemy except
		/// bosses and minibosses (<see cref="FighterToBossDamageScale"/>) and boss parts (<see cref="FighterToBossPartDamageScale"/>).
		/// U04: 0 to <see cref="MaxDamageToEnemies"/>.</summary>
		[Header("MeleeHitsTerraria")]
		[DefaultValue(3f)]
		[Range(0f, MaxDamageToEnemies)]
		[Increment(0.25f)]
		public float FighterToNpcDamageScale = 3f;

		/// <summary>
		/// N12: the same multiplier for bosses and minibosses (<see cref="NpcDamageProfile.IsBossOrMiniboss"/>, segments and
		/// Eater of Worlds included). hotfix-bossrush (item 2, user request 2026-10-15: x3 damage to bosses): 3 by default
		/// (it was 1). tModLoader saves a page with DefaultValueHandling IgnoreAndPopulate (ConfigManager.Save / Load, decompiled
		/// 2026-10-15), so a saved file never holds a value equal to the default it was saved with: a file saved while the default was
		/// 1 has no key here unless its player picked another number, and it loads 3 now; a number the player picked stays theirs.
		/// No migration is needed (and none is done). Boss parts keep their own option below.
		/// </summary>
		[DefaultValue(3f)]
		[Range(0f, MaxDamageToEnemies)]
		[Increment(0.25f)]
		public float FighterToBossDamageScale = 3f;

		/// <summary>
		/// N12 R2: the same multiplier for vanilla boss pieces with their own health that are not bosses themselves
		/// (<see cref="NpcDamageProfile.BossPart"/>: Skeletron's hands, Prime's arms, Golem's head and fists, ...). Bosses and
		/// minibosses take precedence, except Moon Lord's head and hands (R3). A config saved before this field existed gets 2 here.
		/// </summary>
		[DefaultValue(2f)]
		[Range(0f, MaxDamageToEnemies)]
		[Increment(0.25f)]
		public float FighterToBossPartDamageScale = 2f;

		/// <summary>
		/// g20-pillars-x3 (user request 2026-10-16): how many times longer the four Lunar pillars take to destroy once their shield is
		/// down. <see cref="NpcDamageProfile.NormalizedDamage"/> divides that hit's scale by this
		/// (<see cref="NpcDamageProfile.LunarPillarDivisor"/>). 3 (default) is one third of today's damage; 1 is today's damage.
		/// The shield and the kills that lower it are not this option (<see cref="NpcEventCredit"/>). A new key: no migration
		/// (a saved page with no key loads 3, same as the boss scale above).
		/// </summary>
		[DefaultValue(3f)]
		[Range(1f, MaxDamageToEnemies)]
		[Increment(0.25f)]
		public float LunarPillarToughness = 3f;

		/// <summary>
		/// Task boss-damage-norm (user request 2026-10-15; round 3: the hybrid calibration). On (default): the two scales above are
		/// multiplied, per boss, by <see cref="NpcDamageProfile.BossFactor"/> (<see cref="BossDamageNormalization"/>, from the model's
		/// estimate of a fight's length): up to the Wall of Flesh every boss keeps them; from Queen Slime on a boss is brought up to a
		/// target length that rises with the progression (one target for the three mechanical bosses); a boss already longer (the
		/// Twins) keeps them; Moon Lord is never normalized (round 5). Parts and segments take their boss's factor; minibosses, event bosses and normal enemies are
		/// not touched; mod bosses go by their progression and kind of fight (a built-in table for Calamity) or their life. Off:
		/// exactly the two scales, as before. A new key: no migration.
		/// </summary>
		[DefaultValue(true)]
		public bool NormalizeBossDamage = true;

		/// <summary>
		/// Task boss-damage-norm, round 4 (user request 2026-10-15 22:15). In a Boss Rush run only: every extra fighter (P2-P4) adds
		/// this much to each boss's max life: 1 fighter x1, 2 x1.5, 3 x2, 4 x2.5 at the default 0.5; parts and segments follow their
		/// boss (BossRushPlayerLife); never Moon Lord (round 5). A hit still takes what it takes with one fighter, so the fight lasts that many times the hits.
		/// 0 = off. Outside Boss Rush nothing changes. A new key: no migration.
		/// </summary>
		[DefaultValue(0.5f)]
		[Range(0f, 2f)]
		[Increment(0.25f)]
		public float BossRushLifePerExtraPlayer = 0.5f;

		/// <summary>
		/// Multiplies the push a hit gives an enemy. 1 = Melee's launch speed (knockback x 0.03 units per frame) turned into
		/// pixels per tick; the enemy's own knockback resistance still applies.
		/// </summary>
		[DefaultValue(1f)]
		[Range(0f, 5f)]
		[Increment(0.1f)]
		public float NpcKnockbackScale = 1f;

		/// <summary>
		/// R16 (task d2b-grabs). On (default): a human fighter's grab (and the command grabs: Falcon's and Ganondorf's up-B,
		/// Bowser's Koopa Klaw) catches a Terraria enemy up to giant Bowser's size (never a boss, a miniboss or a worm segment):
		/// the enemy freezes in the hold, pummels damage it, Melee's own timer lets it go, the stick throws it with the throw's own
		/// knockback. Needs a melee_core.dll with the grab seam (MTB v2.44); older DLLs ignore this option. CPU fighters never grab enemies.
		/// A new key (never installed before the integration): no migration, not in the moved keys.
		/// </summary>
		[Header("FighterMechanics")]
		[DefaultValue(true)]
		public bool EnableNpcGrabs = true;

		/// <summary>
		/// R28 (task d2b-grabs). On (default): a human fighter and the enemies standing on its ground push each other apart the way
		/// two Melee fighters do (Melee's rule and magnitude), so an enemy stays in front for combos and grabs instead of overlapping
		/// the fighter. Needs the MTB v2.44 DLL. CPU fighters never push enemies. A new key: no migration.
		/// </summary>
		[DefaultValue(true)]
		public bool EnableNpcBodyBlock = true;

		private AimConfig _aimFallback;
		[JsonIgnore] public bool TurnTowardTargetWhenFiring
		{
			get => (ModContent.GetInstance<AimConfig>() ?? (_aimFallback ??= new AimConfig())).TurnTowardTargetWhenFiring;
			set => (ModContent.GetInstance<AimConfig>() ?? (_aimFallback ??= new AimConfig())).TurnTowardTargetWhenFiring = value;
		}

		/// <summary>
		/// R15 (task d2c-swallow). On (default): a human Kirby's inhale (B) catches up to three Terraria enemies no bigger than a
		/// humanoid (and the demons); never a boss, a miniboss, a boss part, a worm or a critter. B or down swallows them: they are eaten
		/// (no loot, coins, banner or kill count: row 94) and each one heals 25 HP under stamina rules, 10 % otherwise (rows 95 / 98; the mode's cap).
		/// They still count for the events as a kill would (row 128): invasion progress, the Frost and Pumpkin Moon points, the Old One's Army,
		/// the Lunar pillars' shields, slime rain; the server owns that progress.
		/// A spits them as Melee's star, which hits other enemies. Needs a melee_core.dll with the swallow seam (MTB v2.46); older
		/// DLLs ignore this option. CPU fighters never swallow enemies. A new key: no migration.
		/// </summary>
		[DefaultValue(true)]
		public bool EnableKirbySwallow = true;

		/// <summary>
		/// U08 (task d2c-swallow). On (default): some enemies give Kirby a copy when he swallows them, with Melee's own neutral-B of that
		/// fighter (swords: Link, Marth, Roy; electricity: Pikachu, Pichu; fire: Mario; ...: SwallowTables.cs; row 128: event enemies too,
		/// Snow Balla, Pirate Crossbower, Poltergeist...); those heal too (row 95).
		/// Off: no copies; every swallowed enemy still heals. Needs MTB v2.46. A new key: no migration.
		/// </summary>
		[DefaultValue(true)]
		public bool EnableKirbyCopies = true;

		/// <summary>
		/// U05 (task d2c-swallow). On (default): a human Yoshi's egg lay (B) swallows a Terraria enemy (the same sizes as Kirby's): Yoshi
		/// heals once per enemy with the hearts' amount (25 HP under stamina rules, 10 % otherwise) and lays it in Melee's egg, which
		/// breaks after Melee's time (about 3 s). Needs MTB v2.46. CPU fighters never swallow enemies. A new key: no migration.
		/// </summary>
		[DefaultValue(true)]
		public bool EnableYoshiSwallow = true;

		/// <summary>
		/// U12 (task d2c-swallow). On (default): a human Donkey Kong's side-B buries an enemy standing on the ground (never a boss or a
		/// miniboss) with Melee's own bury: the mound, Melee's time (95 frames + 0.7 x percent), then it hops out; a strong hit
		/// (knockback 80 or more) digs it out at once. Needs MTB v2.46. CPU fighters never bury enemies. A new key: no migration.
		/// </summary>
		[DefaultValue(true)]
		public bool EnableDkBury = true;

		/// <summary>
		/// R18 (task d2d-reflect). On (default): Melee's reflectors send Terraria projectiles back as Melee does (Fox's and Falco's
		/// down-B, Mario's cape, Dr. Mario's sheet, Zelda's Nayru's Love, Mewtwo's Confusion, Ness's bat, every fighter's powershield):
		/// the projectile turns around at the reflector's speed and, now yours, hurts enemies for what it would have done to you x the
		/// reflector's multiplier (1.5; the powershield 0.5), against their defense. Mewtwo's Confusion turns it without making it yours.
		/// Bombs, rockets and explosives are never reflected. Needs the MTB v2.47 DLL (older DLLs ignore it). Humans only (R29). New key.
		/// </summary>
		[DefaultValue(true)]
		public bool EnableReflectors = true;

		/// <summary>
		/// The 2026-10-15 decision and U13 (task d2d-reflect). On (default): Ness's PSI Magnet and Game &amp; Watch's bucket take Terraria's
		/// energy projectiles (lasers, magic bolts, fireballs) and the casters' orbs: Ness heals twice what he absorbs (percent or stamina,
		/// as Melee), the bucket fills after three and its oil hits for trunc(sum x 1.5) + 5 %. Needs the MTB v2.47 DLL. Humans only. New key.
		/// </summary>
		[DefaultValue(true)]
		public bool EnableAbsorbers = true;

		/// <summary>
		/// U15 (task d2d-reflect). On (default): Marth's and Roy's counter and Peach's Toad answer Terraria hits (an enemy's touch, a boss's
		/// included, or a projectile; never spikes, lava or other hazards): Roy's counter hits for trunc(hit x 1.5), Marth's for its fixed
		/// damage, the Toad's spores as always. A countered hit is spent and gives no invulnerability. Needs the MTB v2.47 DLL. Humans only. New key.
		/// </summary>
		[DefaultValue(true)]
		public bool EnableCounters = true;

		// Journey interpolates the same tuning points; Master must win over Expert in ordinary worlds.
		public float OutgoingDifficultyScale() => DifficultyScale(ExpertOutgoingDamageScale, MasterOutgoingDamageScale);
		private static float DifficultyScale(float expert, float master)
		{
			expert = float.IsFinite(expert) && expert >= 0f ? expert : 1f;
			master = float.IsFinite(master) && master >= 0f ? master : 1f;
			if (Terraria.Main.GameModeInfo.IsJourneyMode)
			{
				float strength = CreativePowerManager.Instance.GetPower<CreativePowers.DifficultySliderPower>().StrengthMultiplierToGiveNPCs;
				if (!float.IsFinite(strength) || strength <= 1f) return 1f;
				if (strength < 2f) return 1f + (expert - 1f) * (strength - 1f);
				if (strength < 3f) return expert + (master - expert) * (strength - 2f);
				return master;
			}
			return Terraria.Main.masterMode ? master : Terraria.Main.expertMode ? expert : 1f;
		}

		// ------------------------------------------------------------ Terraria -> Melee: what hurts the fighter, and how

		/// <summary>
		/// On (default). While an arena anchor is placed and the live match is Smash (stock, not stamina),
		/// ordinary enemy hits use full Melee knockback (strong launches at high percent). Off: ordinary
		/// enemies keep their configured reaction with or without the anchor. Bosses, minibosses
		/// and projectiles keep their choices. A saved EnableKnockbackWhenSmashMode is not copied (g75b).
		/// </summary>
		[Header("IncomingHits")]
		[DefaultValue(true)]
		public bool FullMeleeKnockbackWithAnchor = true;

		/// <summary>
		/// R10 (g11). On (default): damage from ANY Terraria source (spikes, thorny bushes, traps, lava, tiles, enemies, projectiles, modded
		/// sources that reach the fighter as a hit) starts the SAME recovery window as an enemy hit, one shared timer, never stacked.
		/// Off: only enemy contacts and projectiles do (the original rule). CPU fighters keep the original rule either way. The length of
		/// that window is <see cref="NpcHitInvulnerabilityFrames"/> (below).
		/// </summary>
		[DefaultValue(true)]
		public bool AnyTerrariaDamageGrantsInvulnerability = true;

		/// <summary>
		/// Recovery after an applied Terraria hit; does not change Melee combat. The user approved 120 (2 s) after an enemy hit. With
		/// <see cref="AnyTerrariaDamageGrantsInvulnerability"/> the same single timer follows ANY Terraria damage to a human fighter.
		/// Moved here from the Advanced page (hitbridge-options, layout 2): a rule of play the player sees.
		/// </summary>
		[DefaultValue(120)]
		[Range(0, 600)]
		public int NpcHitInvulnerabilityFrames = 120;

		/// <summary>
		/// R19 (g11). On (default): while your fighter's shield is up (its start, Guard, hit-stunned shield), nothing from Terraria reaches
		/// it: enemies, projectiles (vanilla and modded), traps, spikes, lava. It is not an immortality: once the shield is released
		/// (GuardOff), broken or gone, hits land as usual. Off: only the engine's own shield rule applies.
		/// native-v249 (row 18, MTB v2.49): an enemy's contact or a projectile so blocked costs the shield Melee's shield damage and shieldstun,
		/// once, then 1 s in which no Terraria hit counts (HitBridge.OfferTo, HitTickBrain.ShieldWindowFrames); spikes and lava cost nothing.
		/// </summary>
		[DefaultValue(true)]
		public bool ShieldBlocksTerrariaDamage = true;

		/// <summary>
		/// On by default: lava is Melee's Brinstar acid (docs/LAVA_BRINSTAR.md): 14 % fire damage straight up (angle 90,
		/// growth 35, base 110), through the shield, not while intangible, and again only after 30 frames in it. Terraria's
		/// lava damage and On Fire! never apply either way. Off: lava does nothing to the fighter. Moved here from the Advanced page (layout 2).
		/// </summary>
		[DefaultValue(true)]
		public bool LavaAsHit = true;


		// ------------------------------------------------------------ Methods the bridge calls

		public float HitsFor(NpcDamageNormalization.Category category) => category switch
		{
			NpcDamageNormalization.Category.Boss => BossEnemyHits,
			NpcDamageNormalization.Category.Large => LargeEnemyHits,
			_ => NormalEnemyHits
		};

		/// <summary>The curve, as the bridge uses it (shared with the docs' numbers).</summary>
		public float Percent(int terrariaDamage, bool balanceEnemyHit = false)
		{
			if (terrariaDamage <= 0)
				return 0f;
			float d = terrariaDamage;
			if (balanceEnemyHit) d *= DifficultyScale(ExpertIncomingDamageScale, MasterIncomingDamageScale);
			float tau = CurveTau > 0f ? CurveTau : 40f;
			float p = CurveMaxPercent * d / (d + tau);
			if (p > CurveMaxPercent) p = CurveMaxPercent;
			if (p > 0f && p < CurveMinPercent) p = CurveMinPercent;
			if (p > 500f) p = 500f;   // the engine refuses more (ftcoll.c: "attack power over 500")
			return p;
		}

		[JsonIgnore] public bool ShowAutoAimMarker
		{
			get => (ModContent.GetInstance<AimConfig>() ?? (_aimFallback ??= new AimConfig())).ShowAutoAimMarker;
			set => (ModContent.GetInstance<AimConfig>() ?? (_aimFallback ??= new AimConfig())).ShowAutoAimMarker = value;
		}

		public static HitBridgeConfig Instance => ModContent.GetInstance<HitBridgeConfig>();

		// ------------------------------------------------------------ Saved values: layout, clamp, nothing lost (U04)

		/// <summary>
		/// The page's layout stamp (ConfigLegacyImport). DefaultValueHandling.Include on purpose: with tModLoader's Ignore|Populate a
		/// populate of "{}" ("Restore defaults") would set it back to 0 and the saved page would take the old files' values again.
		/// </summary>
#pragma warning disable CS0414   // written by AfterLoad and saved by Newtonsoft.Json; nothing else reads it
		[JsonProperty(ConfigLegacyImport.LayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _layout;

		/// <summary>hitbridge-options: the stamp both Hit Bridge pages save once they have taken the options that changed page.</summary>
		public const string OptionsLayoutKey = "OptionsLayoutVersion";
		public const int OptionsLayout = 1;

#pragma warning disable CS0414   // written by AfterLoad and saved by Newtonsoft.Json; nothing else reads it
		[JsonProperty(OptionsLayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _optionsLayout;
#pragma warning restore CS0414

		/// <summary>The options that used to be on the Advanced page and are here now, with their defaults (ConfigLegacyImport).</summary>
		public static readonly (string Key, object Default)[] MovedFromAdvanced = { (nameof(NpcHitInvulnerabilityFrames), 120), (nameof(LavaAsHit), true) };

		/// <summary>The keys of <see cref="MovedFromAdvanced"/>.</summary>
		public static readonly string[] MovedFromAdvancedKeys = System.Array.ConvertAll(MovedFromAdvanced, m => m.Key);
#pragma warning restore CS0414

		/// <summary>
		/// The two options that moved to the Experimental page (ExperimentalConfig). They are no longer members of this page: they stay
		/// in this file's extension data until that page has saved them, and are written back unchanged when this page is saved.
		/// </summary>
		public static readonly string[] MovedToExperimentalKeys = { CpuEnemiesKey, ExtraFighterKey };

		public const string CpuEnemiesKey = "TerrasmashCpuEnemies";
		public const string ExtraFighterKey = "ExperimentalExtraFighterTargeting";

		/// <summary>The retired page that held the extra fighter flag before U04 (its file is never written; tModLoader leaves it alone).</summary>
		public const string RetiredExtraFighterPage = "ExtraFighterTargetConfig";

		/// <summary>
		/// Keys this build does not own: the technical options that moved to <see cref="HitBridgeAdvancedConfig"/> (until that
		/// page has saved them) and anything a newer build wrote. They are written back unchanged when this page is saved, so
		/// saving this page never deletes a saved value.
		/// </summary>
#pragma warning disable CS0169   // only Newtonsoft.Json touches it (it fills the dictionary when it loads and writes it back when it saves)
		[JsonExtensionData]
		private Dictionary<string, JToken> _otherKeys;
#pragma warning restore CS0169

		/// <summary>
		/// After every load of this page (Newtonsoft allows one such method per class): a saved Damage To Enemies above the maximum
		/// is read as the maximum (U04), and "Blast zones KO normal enemies" is taken from Damage Modes (ConfigLegacyImport).
		/// The extra fighter flag of the retired ExtraFighterTargetConfig page is no longer an option of this page, but the first
		/// save of this page must not make it unreachable for the Experimental page: it is carried into this file's extension data.
		/// g75b: a saved EnableKnockbackWhenSmashMode is dropped here and is not copied onto <see cref="FullMeleeKnockbackWithAnchor"/>.
		/// </summary>
		[OnDeserialized]
		private void AfterLoad(StreamingContext context)
		{
			if (FighterToNpcDamageScale > MaxDamageToEnemies)
			{
				ConfigLegacyImport.Say($"[config] HitBridgeConfig: Damage To Enemies is {FighterToNpcDamageScale} in the saved file, above the maximum {MaxDamageToEnemies}: it is read as {MaxDamageToEnemies} (the file keeps its number until the page is saved)");
				FighterToNpcDamageScale = MaxDamageToEnemies;
			}
			ClampBossScale(ref FighterToBossDamageScale, "Damage To Bosses And Minibosses");
			ClampBossScale(ref FighterToBossPartDamageScale, "Damage To Boss Parts");
			ClampPillarToughness(ref LunarPillarToughness);
			if (ConfigLegacyImport.Take(this, nameof(HitBridgeConfig), ("ModesConfig", new[] { nameof(BlastZonesKONormalEnemies) })))
			{
				_layout = ConfigLegacyImport.Layout;
				// This page is saved by this layout only after it took its options once, and that save stamps LayoutKey: from then on the
				// retired page is not read for the Experimental page any more (ExperimentalConfig.AfterLoad), so the flag has to be in this file.
				ConfigLegacyImport.Carry(ref _otherKeys, nameof(HitBridgeConfig), RetiredExtraFighterPage, ExtraFighterKey);
			}
			// hitbridge-options: two options came back from the Advanced page. Its own stamp, so LayoutKey (read by AimConfig) is untouched.
			// The General file may still hold a stale copy of them (Newtonsoft filled the fields from it before this method), so the
			// value comes from Advanced, where it lived last, and not from the own file; once, until the stamp is saved. A key Advanced
			// omits means "default" only in an Advanced file written while it owned the keys (no options stamp yet): see WrittenWhileOwning.
			if (ConfigLegacyImport.TakeFromDonor(this, nameof(HitBridgeConfig), OptionsLayoutKey, OptionsLayout, nameof(HitBridgeAdvancedConfig),
				ConfigLegacyImport.Layout, OptionsLayoutKey, MovedFromAdvanced))
				_optionsLayout = OptionsLayout;
			// The retired key defaulted to true. It is not a member, so it lands in _otherKeys; drop it. Do not copy it.
			_otherKeys?.Remove("EnableKnockbackWhenSmashMode");
		}

		private static void ClampBossScale(ref float value, string label)
		{
			if (!(value > MaxDamageToEnemies)) return;
			ConfigLegacyImport.Say($"[config] HitBridgeConfig: {label} is {value} in the saved file, above the maximum {MaxDamageToEnemies}: it is read as {MaxDamageToEnemies} (the file keeps its number until the page is saved)");
			value = MaxDamageToEnemies;
		}

		/// <summary>g20: the slider is 1 to <see cref="MaxDamageToEnemies"/>. Below 1 (and NaN) is today's damage; above the maximum is the maximum.</summary>
		private static void ClampPillarToughness(ref float value)
		{
			if (float.IsFinite(value) && value >= 1f && value <= MaxDamageToEnemies) return;
			float was = value;
			value = !float.IsFinite(value) || value < 1f ? 1f : MaxDamageToEnemies;
			ConfigLegacyImport.Say($"[config] HitBridgeConfig: Lunar Pillar Toughness is {was} in the saved file, outside 1 to {MaxDamageToEnemies}: it is read as {value} (the file keeps its number until the page is saved)");
		}

		// ------------------------------------------------------------ Accessors of the technical options (U04, hitbridge-options)
		// The values live in HitBridgeAdvancedConfig; these keep `cfg.X` in the bridge's code working. [JsonIgnore]: they are not
		// options of this page (tModLoader neither lists nor saves them here).

		private HitBridgeAdvancedConfig _fallback;
		private HitBridgeAdvancedConfig Advanced => HitBridgeAdvancedConfig.Instance ?? (_fallback ??= new HitBridgeAdvancedConfig());

		[JsonIgnore] public float ReferenceMoveDamage { get => Advanced.ReferenceMoveDamage; set => Advanced.ReferenceMoveDamage = value; }
		[JsonIgnore] public float NormalEnemyHits { get => Advanced.NormalEnemyHits; set => Advanced.NormalEnemyHits = value; }
		[JsonIgnore] public float LargeEnemyHits { get => Advanced.LargeEnemyHits; set => Advanced.LargeEnemyHits = value; }
		[JsonIgnore] public float BossEnemyHits { get => Advanced.BossEnemyHits; set => Advanced.BossEnemyHits = value; }
		[JsonIgnore] public float NpcReferencePercent { get => Advanced.NpcReferencePercent; set => Advanced.NpcReferencePercent = value; }
		[JsonIgnore] public float NpcWeightScale { get => Advanced.NpcWeightScale; set => Advanced.NpcWeightScale = value; }
		[JsonIgnore] public bool BossKnockback { get => Advanced.BossKnockback; set => Advanced.BossKnockback = value; }
		[JsonIgnore] public float NpcBossKnockbackScale { get => Advanced.NpcBossKnockbackScale; set => Advanced.NpcBossKnockbackScale = value; }
		[JsonIgnore] public float NpcHitstunScale { get => Advanced.NpcHitstunScale; set => Advanced.NpcHitstunScale = value; }
		[JsonIgnore] public bool EnableContactFeedback { get => Advanced.EnableContactFeedback; set => Advanced.EnableContactFeedback = value; }
		[JsonIgnore] public float CurveMaxPercent { get => Advanced.CurveMaxPercent; set => Advanced.CurveMaxPercent = value; }
		[JsonIgnore] public float CurveTau { get => Advanced.CurveTau; set => Advanced.CurveTau = value; }
		[JsonIgnore] public float CurveMinPercent { get => Advanced.CurveMinPercent; set => Advanced.CurveMinPercent = value; }
		[JsonIgnore] public int IncomingAngle { get => Advanced.IncomingAngle; set => Advanced.IncomingAngle = value; }
		[JsonIgnore] public int IncomingKnockbackGrowth { get => Advanced.IncomingKnockbackGrowth; set => Advanced.IncomingKnockbackGrowth = value; }
		[JsonIgnore] public int IncomingBaseKnockback { get => Advanced.IncomingBaseKnockback; set => Advanced.IncomingBaseKnockback = value; }
		[JsonIgnore] public int SpikeWindowFrames { get => Advanced.SpikeWindowFrames; set => Advanced.SpikeWindowFrames = value; }
		[JsonIgnore] public float WeakProjectileMaxSize { get => Advanced.WeakProjectileMaxSize; set => Advanced.WeakProjectileMaxSize = value; }
		[JsonIgnore] public List<int> WeakProjectileTypes { get => Advanced.WeakProjectileTypes; set => Advanced.WeakProjectileTypes = value; }
		[JsonIgnore] public List<int> StrongProjectileTypes { get => Advanced.StrongProjectileTypes; set => Advanced.StrongProjectileTypes = value; }
		[JsonIgnore] public List<int> LightIncomingNpcTypes { get => Advanced.LightIncomingNpcTypes; set => Advanced.LightIncomingNpcTypes = value; }
		[JsonIgnore] public List<int> NormalIncomingNpcTypes { get => Advanced.NormalIncomingNpcTypes; set => Advanced.NormalIncomingNpcTypes = value; }
		[JsonIgnore] public bool LogHits { get => Advanced.LogHits; set => Advanced.LogHits = value; }
		[JsonIgnore] public float ExpertOutgoingDamageScale { get => Advanced.ExpertOutgoingDamageScale; set => Advanced.ExpertOutgoingDamageScale = value; }
		[JsonIgnore] public float MasterOutgoingDamageScale { get => Advanced.MasterOutgoingDamageScale; set => Advanced.MasterOutgoingDamageScale = value; }
		[JsonIgnore] public float ExpertIncomingDamageScale { get => Advanced.ExpertIncomingDamageScale; set => Advanced.ExpertIncomingDamageScale = value; }
		[JsonIgnore] public float MasterIncomingDamageScale { get => Advanced.MasterIncomingDamageScale; set => Advanced.MasterIncomingDamageScale = value; }
		[JsonIgnore] public bool EnableProjectileFlinchless { get => Advanced.EnableProjectileFlinchless; set => Advanced.EnableProjectileFlinchless = value; }
		[JsonIgnore] public IncomingKnockbackChoice NormalEnemyKnockback { get => Advanced.NormalEnemyKnockback; set => Advanced.NormalEnemyKnockback = value; }
		[JsonIgnore] public IncomingKnockbackChoice BossKnockbackReaction { get => Advanced.BossKnockbackReaction; set => Advanced.BossKnockbackReaction = value; }
		[JsonIgnore] public IncomingKnockbackChoice MinibossKnockback { get => Advanced.MinibossKnockback; set => Advanced.MinibossKnockback = value; }
		[JsonIgnore] public IncomingKnockbackChoice ProjectileKnockback { get => Advanced.ProjectileKnockback; set => Advanced.ProjectileKnockback = value; }
		[JsonIgnore] public bool FastEnemiesHurtOnContact { get => Advanced.FastEnemiesHurtOnContact; set => Advanced.FastEnemiesHurtOnContact = value; }
	}
}
