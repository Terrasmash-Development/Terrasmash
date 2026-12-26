// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.Serialization;
using MeleeTerraria.Common.Configs;
using Newtonsoft.Json;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// U04: the Hit Bridge's technical tuning, apart from the options a player picks (HitBridgeConfig, "General - Hit Bridge").
	/// These keys used to live in HitBridgeConfig and kept their names; on the first load of this page they are taken from the
	/// saved HitBridgeConfig file (ConfigLegacyImport), nothing is lost. The bridge code still reads them through
	/// HitBridgeConfig's accessors of the same names (one source of truth: this class). Client-side, every value read live.
	/// </summary>
	public class HitBridgeAdvancedConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		public static HitBridgeAdvancedConfig Instance => ModContent.GetInstance<HitBridgeAdvancedConfig>();

		// ------------------------------------------------------------ Expert and Master (moved here from General, hitbridge-options)

		// N02 proposal: outgoing HP normalization already compensates scaled enemy life.
		[Header("ExpertMaster")]
		[DefaultValue(1f), Range(0f, 5f), Increment(0.05f)]
		public float ExpertOutgoingDamageScale = 1f;

		[DefaultValue(1f), Range(0f, 5f), Increment(0.05f)]
		public float MasterOutgoingDamageScale = 1f;

		[DefaultValue(0.75f), Range(0f, 2f), Increment(0.05f)]
		public float ExpertIncomingDamageScale = 0.75f;

		[DefaultValue(0.6f), Range(0f, 2f), Increment(0.05f)]
		public float MasterIncomingDamageScale = 0.6f;

		// ------------------------------------------------------------ Terraria -> Melee: the reactions of the fighter (moved here from General)

		/// <summary>Three incoming reactions: small non-explosive projectiles have none, ordinary enemies use Falco laser knockback,
		/// bosses/minibosses and strong projectiles keep normal knockback. Off restores the pre-T10 reaction.</summary>
		[Header("ProjectileFlinch")]
		[DefaultValue(true)]
		public bool EnableProjectileFlinchless = true;

		[DefaultValue(IncomingKnockbackChoice.Legacy)]
		public IncomingKnockbackChoice NormalEnemyKnockback = IncomingKnockbackChoice.Legacy;

		[DefaultValue(IncomingKnockbackChoice.Legacy)]
		public IncomingKnockbackChoice BossKnockbackReaction = IncomingKnockbackChoice.Legacy;

		[DefaultValue(IncomingKnockbackChoice.Legacy)]
		public IncomingKnockbackChoice MinibossKnockback = IncomingKnockbackChoice.Legacy;

		[DefaultValue(IncomingKnockbackChoice.Legacy)]
		public IncomingKnockbackChoice ProjectileKnockback = IncomingKnockbackChoice.Legacy;

		/// <summary>
		/// R20 (g11). On (default): a boss or miniboss too fast for its wind-up to be read (a dashing one) hurts on contact at once, and one
		/// that crosses the fighter between two ticks still counts as touching it. Ordinary enemies are never affected. Off: every
		/// enemy runs the full wind-up first.
		/// </summary>
		[DefaultValue(true)]
		public bool FastEnemiesHurtOnContact = true;

		// ------------------------------------------------------------ Melee -> Terraria: how much damage a hit does

		/// <summary>Typical move: median maximum positive hitbox damage per Attack/Special action, 26 fighters (568 actions, subroutines included).</summary>
		[Header("CategoryHits")]
		[DefaultValue(10f)]
		[Range(1f, 100f)]
		public float ReferenceMoveDamage = 10f;

		[DefaultValue(2.5f)]
		[Range(1f, 100f)]
		public float NormalEnemyHits = 2.5f;

		[DefaultValue(20f)]
		[Range(1f, 200f)]
		public float LargeEnemyHits = 20f;

		[DefaultValue(100f)]
		[Range(1f, 1000f)]
		public float BossEnemyHits = 100f;

		// ------------------------------------------------------------ Melee -> Terraria: how an enemy is launched

		[Header("EnemyKnockback")]
		[DefaultValue(50f)]
		[Range(0f, 200f)]
		public float NpcReferencePercent = 50f;

		[DefaultValue(1f)]
		[Range(0.25f, 3f)]
		public float NpcWeightScale = 1f;

		/// <summary>Off by default: bosses take the damage but are not pushed (those with no resistance never are).</summary>
		[DefaultValue(false)]
		public bool BossKnockback;

		[DefaultValue(0.05f)]
		[Range(0f, 0.1f)]
		public float NpcBossKnockbackScale = 0.05f;

		[DefaultValue(0.5f)]
		[Range(0f, 1f)]
		public float NpcHitstunScale = 0.5f;

		/// <summary>
		/// On (default): a Melee hitbox that hits a Terraria enemy is reported back to the engine (MTB v2.42 mtb_notify_contact),
		/// which then runs the attacker's own on-hit logic: hitlag and the action's hit callback (Link's down-air bounce).
		/// A melee_core.dll without that export ignores the option. CPU fighters never report (they do not interact with enemies).
		/// </summary>
		[DefaultValue(true)]
		public bool EnableContactFeedback = true;

		// ------------------------------------------------------------ Terraria -> Melee

		/// <summary>
		/// The damage curve: percent = MaxPercent * damage / (damage + Tau), then at least MinPercent. With the defaults a
		/// slime (7) gives about 3.7 %, a dart trap (40) 12.5 %, a 150 boss hit about 19.7 %.
		/// </summary>
		[Header("TerrariaHitsMelee")]
		[DefaultValue(25f)]
		[Range(1f, 100f)]
		[Increment(1f)]
		public float CurveMaxPercent = 25f;

		/// <summary>The Terraria damage that gives half of CurveMaxPercent.</summary>
		[DefaultValue(40f)]
		[Range(1f, 500f)]
		[Increment(5f)]
		public float CurveTau = 40f;

		/// <summary>The smallest percent a hit that does damage can give.</summary>
		[DefaultValue(1f)]
		[Range(0f, 10f)]
		[Increment(0.5f)]
		public float CurveMinPercent = 1f;

		/// <summary>The Melee angle of a Terraria hit (361 = Melee's Sakurai angle).</summary>
		[DefaultValue(361)]
		[Range(0, 361)]
		public int IncomingAngle = 361;

		/// <summary>The knockback growth of a Terraria hit (Melee's "KBG").</summary>
		[DefaultValue(100)]
		[Range(0, 200)]
		public int IncomingKnockbackGrowth = 100;

		/// <summary>The base knockback of a Terraria hit (Melee's "BKB").</summary>
		[DefaultValue(20)]
		[Range(0, 200)]
		public int IncomingBaseKnockback = 20;

		/// <summary>Spikes and other harmful tiles: at most one hit every this many frames while touching them.</summary>
		[DefaultValue(5)]
		[Range(1, 120)]
		public int SpikeWindowFrames = 5;

		// ------------------------------------------------------------ Terraria -> Melee: which hits flinch

		/// <summary>A projectile hit is weak only when its max(width, height) * Scale is at most this many pixels.</summary>
		[Header("ReactionOverrides")]
		[DefaultValue(30f)]
		[Range(4f, 200f)]
		public float WeakProjectileMaxSize = 30f;

		/// <summary>Per-type overrides: these projectile types are always weak (flinchless) regardless of the thresholds.</summary>
		public List<int> WeakProjectileTypes = new();

		/// <summary>Per-type overrides: always normal knockback; wins over the weak override list.</summary>
		public List<int> StrongProjectileTypes = new();

		/// <summary>Legacy light NPC overrides; ordinary NPCs now default to light. Boss classification always wins.</summary>
		public List<int> LightIncomingNpcTypes = new();

		/// <summary>NPC type overrides retaining normal knockback. Wins over the light list.</summary>
		public List<int> NormalIncomingNpcTypes = new();

		// ------------------------------------------------------------ Out of the menu, still saved
		// U04 "muy avanzadas": options with no gameplay effect for a player (a log switch, two thresholds nothing reads any more)
		// are not shown in the menu, but they are still saved and loaded under their old key, so a value somebody had set is
		// kept. To show one again, make its field public (and give it a label in the .hjson).

		/// <summary>Off by default. On: client.log gets one line per hit in either direction (and the bridge's counters).</summary>
		[JsonProperty("LogHits")]
		[DefaultValue(false)]
		private bool _logHits;

		/// <summary>Legacy threshold retained for config compatibility; normalized small-projectile reactions ignore damage.</summary>
		[JsonProperty("WeakProjectileMaxDamage")]
		[DefaultValue(40)]
		private int _weakProjectileMaxDamage = 40;

		/// <summary>Legacy threshold retained for config compatibility; normalized small-projectile reactions ignore Terraria knockback.</summary>
		[JsonProperty("StrongProjectileMinKnockback")]
		[DefaultValue(6f)]
		private float _strongProjectileMinKnockback = 6f;

		[JsonIgnore] public bool LogHits { get => _logHits; set => _logHits = value; }
		[JsonIgnore] public int WeakProjectileMaxDamage { get => _weakProjectileMaxDamage; set => _weakProjectileMaxDamage = value; }
		[JsonIgnore] public float StrongProjectileMinKnockback { get => _strongProjectileMinKnockback; set => _strongProjectileMinKnockback = value; }

		// ------------------------------------------------------------ Taking the saved values of the old page

		/// <summary>The keys U04 moved here from HitBridgeConfig (layout 1). NpcHitInvulnerabilityFrames and LavaAsHit were here and went back to General (layout 2).</summary>
		public static readonly string[] U04Keys =
		{
			nameof(ReferenceMoveDamage), nameof(NormalEnemyHits), nameof(LargeEnemyHits), nameof(BossEnemyHits),
			nameof(NpcReferencePercent), nameof(NpcWeightScale), nameof(BossKnockback), nameof(NpcBossKnockbackScale),
			nameof(NpcHitstunScale), nameof(EnableContactFeedback), nameof(CurveMaxPercent), nameof(CurveTau),
			nameof(CurveMinPercent), nameof(IncomingAngle), nameof(IncomingKnockbackGrowth),
			nameof(IncomingBaseKnockback), nameof(SpikeWindowFrames), nameof(WeakProjectileMaxSize),
			nameof(WeakProjectileTypes), nameof(StrongProjectileTypes), nameof(LightIncomingNpcTypes), nameof(NormalIncomingNpcTypes),
			"LogHits", "WeakProjectileMaxDamage", "StrongProjectileMinKnockback",
		};

		/// <summary>The keys hitbridge-options moved here from HitBridgeConfig (layout 2).</summary>
		public static readonly string[] OptionsKeys =
		{
			nameof(ExpertOutgoingDamageScale), nameof(MasterOutgoingDamageScale), nameof(ExpertIncomingDamageScale), nameof(MasterIncomingDamageScale),
			nameof(EnableProjectileFlinchless), nameof(NormalEnemyKnockback), nameof(BossKnockbackReaction), nameof(MinibossKnockback),
			nameof(ProjectileKnockback), nameof(FastEnemiesHurtOnContact),
		};

		/// <summary>Every key that used to be in HitBridgeConfig and is here now (ConfigLegacyImport).</summary>
		public static readonly string[] MovedKeys = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(U04Keys, OptionsKeys));

		/// <summary>
		/// The page's layout stamp. DefaultValueHandling.Include on purpose: with tModLoader's Ignore|Populate a populate of "{}"
		/// ("Restore defaults") would set it back to 0 and the saved page would take the old file's values again next time.
		/// </summary>
#pragma warning disable CS0414   // written by AfterLoad and saved by Newtonsoft.Json; nothing else reads it
		[JsonProperty(ConfigLegacyImport.LayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _layout;

		[JsonProperty(HitBridgeConfig.OptionsLayoutKey, DefaultValueHandling = DefaultValueHandling.Include)]
		private int _optionsLayout;
#pragma warning restore CS0414

		/// <summary>
		/// Keys this build does not own: NpcHitInvulnerabilityFrames and LavaAsHit, which went back to HitBridgeConfig (kept until that
		/// page has saved them; when this page's file omitted them because they were at their defaults, AfterLoad writes the defaults down
		/// here, see ConfigLegacyImport.KeepOmitted) and anything a newer build wrote. Written back unchanged, so saving this page never
		/// deletes a saved value.
		/// </summary>
#pragma warning disable CS0169   // only Newtonsoft.Json touches it
		[JsonExtensionData]
		private Dictionary<string, Newtonsoft.Json.Linq.JToken> _otherKeys;
#pragma warning restore CS0169

		/// <summary>After every load of this page: the technical options come from the old Hit Bridge page (ConfigLegacyImport).</summary>
		[OnDeserialized]
		private void AfterLoad(StreamingContext context)
		{
			if (ConfigLegacyImport.Take(this, nameof(HitBridgeAdvancedConfig), (nameof(HitBridgeConfig), U04Keys)))
				_layout = ConfigLegacyImport.Layout;
			// hitbridge-options: a page already stamped takes only the ten options that moved now, once (its own stamp key).
			if (ConfigLegacyImport.TakeStamped(this, nameof(HitBridgeAdvancedConfig), HitBridgeConfig.OptionsLayoutKey, HitBridgeConfig.OptionsLayout, (nameof(HitBridgeConfig), OptionsKeys)))
				_optionsLayout = HitBridgeConfig.OptionsLayout;
			if (ConfigLegacyImport.Stamped(nameof(HitBridgeConfig), HitBridgeConfig.OptionsLayout, HitBridgeConfig.OptionsLayoutKey))
			{
				// General has saved the two options that went back: Advanced's copies are stale and are not written again.
				if (_otherKeys != null)
					foreach (string key in HitBridgeConfig.MovedFromAdvancedKeys)
						_otherKeys.Remove(key);
			}
			else
			{
				// General has not saved them yet and this page no longer owns them. A file written while it did owned them leaves a key out
				// when its value was the default (tModLoader omits those); once this page is saved with its options stamp that absence would
				// read as "nothing known", and General's own stale copy (a pre-U04 value) would win. Write the default down now, in memory.
				ConfigLegacyImport.KeepOmitted(ref _otherKeys, nameof(HitBridgeAdvancedConfig), ConfigLegacyImport.Layout, HitBridgeConfig.OptionsLayoutKey,
					HitBridgeConfig.MovedFromAdvanced);
			}
		}
	}
}
