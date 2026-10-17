// SPDX-License-Identifier: GPL-3.0-or-later
// U04 synthetic test: the General / Advanced config layout loses no saved value.
//
// What is real: the config classes (HitBridgeConfig, HitBridgeAdvancedConfig, CssConfig, ModesConfig, CameraConfig, EngineConfig,
// HudConfig, ResultsConfig, MeleeAudioConfig) and ConfigLegacyImport are the mod's own source files, compiled here, and
// Newtonsoft.Json is the DLL tModLoader ships (13.0.3).
// What is a model: the host. ConfigHost below repeats what tModLoader.dll does with a config (read from its IL, ConfigManager.Load /
// Save / GeneratePopulatedClone / Reset, ModConfig.SaveChanges, UIModConfig's list of members): the same JsonSerializerSettings
// (indented, DefaultValueHandling Ignore|Populate, ObjectCreationHandling Replace, NullValueHandling Ignore, and the reference-defaults
// contract resolver), a file that fails to parse is deleted, OnLoaded after the first load. It is a synthetic test, not the game.
//
// Usage: config.exe                     everything, with the built-in copies of the user's files
//        config.exe real <folder>       also the user's own files, copied to <folder> beforehand (never the originals)
//        config.exe nomigrate           NEGATIVE CONTROL: the import finds nothing; the migration checks MUST fail (exit 1)
using System.Reflection;
using System.Text.RegularExpressions;
using MeleeTerraria.Common.Audio;
using MeleeTerraria.Common.Terrasmash;
using MeleeTerraria.Common.Camera;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Configs;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Input;
using MeleeTerraria.Common.Modes;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.UI.Hud;
using MeleeTerraria.Common.UI.Results;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

// ---------------------------------------------------------------------------------------------------------------- the host model

/// <summary>tModLoader's ReferenceDefaultsPreservingResolver (tModLoader.dll IL): reference-type members are written only when they differ from a fresh instance's.</summary>
sealed class RefDefaultsResolver : DefaultContractResolver
{
	protected override IList<JsonProperty> CreateProperties(Type type, MemberSerialization memberSerialization)
	{
		IList<JsonProperty> props = base.CreateProperties(type, memberSerialization);
		if (!type.IsClass)
			return props;
		ConstructorInfo ctor = type.GetConstructor(Type.EmptyTypes);
		if (ctor == null)
			return props;
		object reference = ctor.Invoke(null);
		foreach (JsonProperty prop in props.Where(p => p.Readable))
		{
			JsonProperty p = prop;
			if (p.PropertyType == null || p.PropertyType.IsValueType)
				continue;
			if (p.Writable && (p.PropertyType.GetConstructor(Type.EmptyTypes) != null || p.PropertyType.IsArray))
				p.ValueProvider = new NullToDefault(p.ValueProvider, () => p.ValueProvider.GetValue(ctor.Invoke(null)));
			if (p.ShouldSerialize == null)
				p.ShouldSerialize = o => !ConfigHost.ObjectEquals(p.ValueProvider.GetValue(o), p.ValueProvider.GetValue(reference));
		}
		return props;
	}

	sealed class NullToDefault : IValueProvider
	{
		readonly IValueProvider _inner;
		readonly Func<object> _default;
		public NullToDefault(IValueProvider inner, Func<object> dflt) { _inner = inner; _default = dflt; }
		public object GetValue(object target) => _inner.GetValue(target);
		public void SetValue(object target, object value) => _inner.SetValue(target, value ?? _default());
	}
}

/// <summary>The part of tModLoader a config page goes through: Load, OnLoaded, the Mod Configuration screen's pending copy, Save, Restore defaults.</summary>
sealed class ConfigHost
{
	// ConfigManager..cctor: Formatting.Indented, DefaultValueHandling = 3 (Ignore | Populate), ObjectCreationHandling.Replace, NullValueHandling.Ignore.
	public static readonly JsonSerializerSettings Settings = new()
	{
		Formatting = Formatting.Indented,
		DefaultValueHandling = DefaultValueHandling.Ignore | DefaultValueHandling.Populate,
		ObjectCreationHandling = ObjectCreationHandling.Replace,
		NullValueHandling = NullValueHandling.Ignore,
		ContractResolver = new RefDefaultsResolver(),
	};

	/// <summary>Every member, defaults included, no resolver tricks: the "state" the tests compare.</summary>
	static readonly JsonSerializer Full = JsonSerializer.Create(new JsonSerializerSettings { DefaultValueHandling = DefaultValueHandling.Include });

	/// <summary>Negative control only: where the import looks (an empty folder = as if the migration did not exist).</summary>
	public static string ImportFolder;

	public readonly string Dir;
	public readonly List<ModConfig> Configs = new();
	public readonly List<string> Warnings = new();

	public ConfigHost(string dir) { Dir = dir; Directory.CreateDirectory(dir); }

	public static bool ObjectEquals(object a, object b)
	{
		if (a == b) return true;
		if (a == null || b == null) return false;
		if (a is System.Collections.IEnumerable ea && b is System.Collections.IEnumerable eb && a is not string && b is not string)
		{
			var la = ea.Cast<object>().ToList();
			var lb = eb.Cast<object>().ToList();
			return la.Count == lb.Count && la.Zip(lb).All(t => ObjectEquals(t.First, t.Second));
		}
		return a.Equals(b);
	}

	public string PathOf(string name) => Path.Combine(Dir, "MeleeTerraria_" + name + ".json");

	/// <summary>
	/// A new game session: fresh instances, loaded in FullName order the way Mod.AddConfig does it: Name and Mod set, ConfigManager.Add
	/// (Load, OnLoaded, OnChanged, the reload-check clone) and only AFTER that ContentInstance.Register, so while a page loads
	/// ModContent.GetInstance returns null. That is also true after an in-process mod reload: ModContent.Unload runs
	/// TypeCaching.Clear, which runs ContentInstance.Clear (tModLoader.dll IL), so the old session's pages are gone.
	/// </summary>
	public void Boot(params Type[] pages)
	{
		ModContent.Instances.Clear();
		Configs.Clear();
		ConfigLegacyImport.ForgetSaid();
		ConfigLegacyImport.FolderOverride = ImportFolder ?? Dir;
		foreach (Type t in pages.OrderBy(t => t.FullName, StringComparer.InvariantCulture))
		{
			var cfg = (ModConfig)Activator.CreateInstance(t);
			cfg.Name = t.Name;
			Load(cfg);
			Configs.Add(cfg);
			cfg.OnLoaded();
			cfg.OnChanged();
			Pending(cfg);                  // ConfigManager.Add keeps a clone for the reload check
			ModContent.Instances[t] = cfg; // ContentInstance.Register
		}
	}

	public T Get<T>() where T : ModConfig => (T)ModContent.Instances[typeof(T)];

	/// <summary>ConfigManager.Load: a file that fails to parse is DELETED and the defaults load (tModLoader's own rule).</summary>
	public void Load(ModConfig cfg)
	{
		string path = PathOf(cfg.Name);
		bool exists = File.Exists(path);
		string json = exists ? File.ReadAllText(path) : "{}";
		try { JsonConvert.PopulateObject(json, cfg, Settings); }
		catch (Exception e) when (exists && (e is JsonReaderException || e is JsonSerializationException))
		{
			Warnings.Add($"{cfg.Name}: file deleted by tModLoader's load rule ({e.GetType().Name}: {e.Message})");
			File.Delete(path);
			JsonConvert.PopulateObject("{}", cfg, Settings);
		}
	}

	/// <summary>ConfigManager.LoadAll: Load for every config, WITHOUT OnLoaded (Main.PrepareLoadedModsAndConfigsForSingleplayer, UIMods.OnActivate).</summary>
	public void LoadAll()
	{
		foreach (ModConfig c in Configs)
			Load(c);
	}

	public void Save(ModConfig cfg) => File.WriteAllText(PathOf(cfg.Name), JsonConvert.SerializeObject(cfg, Settings));

	/// <summary>ConfigManager.GeneratePopulatedClone: serialize, MemberwiseClone, populate the clone (what the screen edits).</summary>
	public ModConfig Pending(ModConfig cfg)
	{
		string json = JsonConvert.SerializeObject(cfg, Settings);
		ModConfig clone = cfg.Clone();
		JsonConvert.PopulateObject(json, clone, Settings);
		return clone;
	}

	/// <summary>ModConfig.SaveChanges: the pending copy goes to disk, then the live config is loaded from that file.</summary>
	public void SaveChanges(ModConfig cfg, ModConfig pending = null)
	{
		Save(pending ?? cfg);
		Load(cfg);
		cfg.OnChanged();
	}

	/// <summary>Open the page, change something, press Save.</summary>
	public void Edit<T>(Action<T> change) where T : ModConfig
	{
		T cfg = Get<T>();
		var pending = (T)Pending(cfg);
		change(pending);
		SaveChanges(cfg, pending);
	}

	/// <summary>Open the page and press Save without changing anything.</summary>
	public void SavePage<T>() where T : ModConfig => Edit<T>(_ => { });

	/// <summary>Open the page, press Restore defaults (ConfigManager.Reset = populate "{}"), press Save.</summary>
	public void RestoreDefaults<T>() where T : ModConfig
	{
		T cfg = Get<T>();
		var pending = (T)Pending(cfg);
		JsonConvert.PopulateObject("{}", pending, Settings);
		SaveChanges(cfg, pending);
	}

	public void SaveAllPages()
	{
		foreach (ModConfig c in Configs.ToList())
			SaveChanges(c, Pending(c));
	}

	/// <summary>The members the Mod Configuration screen lists, in order, with the header that precedes each (UIModConfig.OnActivate).</summary>
	public static List<(string Name, string Header)> Visible(Type t)
	{
		var list = new List<(string, string)>();
		var members = t.GetFields(BindingFlags.Instance | BindingFlags.Public).Cast<MemberInfo>()
			.Concat(t.GetProperties(BindingFlags.Instance | BindingFlags.Public));
		foreach (MemberInfo m in members)
		{
			if (m is PropertyInfo && m.Name == "Mode") continue;
			if (Attribute.IsDefined(m, typeof(JsonIgnoreAttribute))) continue;
			list.Add((m.Name, (Attribute.GetCustomAttribute(m, typeof(HeaderAttribute)) as HeaderAttribute)?.Identifier));
		}
		return list;
	}

	/// <summary>Everything a page would write with no default skipped: its saved keys and their values, the layout stamp left out.</summary>
	public static JObject State(ModConfig cfg)
	{
		JObject o = JObject.FromObject(cfg, Full);
		o.Remove(ConfigLegacyImport.LayoutKey);
		return o;
	}

	public JObject State(Type t) => State((ModConfig)ModContent.Instances[t]);

	public JObject File_(string name) => File.Exists(PathOf(name)) ? JObject.Parse(File.ReadAllText(PathOf(name))) : null;
}

// ---------------------------------------------------------------------------------------------------------------- the tests

class ConfigTests
{
	static int count, failed;
	static readonly List<string> Said = new();
	static readonly List<string> Logged = new();   // what ConfigLegacyImport said (client.log in the game)

	static void Check(bool ok, string name)
	{
		count++;
		if (!ok) { failed++; Console.WriteLine("FAIL " + name); }
	}

	static readonly Type[] AllPages =
	{
		typeof(CameraConfig), typeof(CssConfig), typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig), typeof(ModesConfig),
		typeof(AimConfig), typeof(ControlsConfig), typeof(CheatsConfig), typeof(EngineConfig), typeof(HudConfig), typeof(ResultsConfig), typeof(MeleeAudioConfig), typeof(AssetsConfig), typeof(TerrasmashConfig),
	};

	static string Sandbox;
	static bool NoMigrate;

	static string Fresh(string name)
	{
		string dir = Path.Combine(Sandbox, name);
		if (Directory.Exists(dir)) Directory.Delete(dir, true);
		Directory.CreateDirectory(dir);
		return dir;
	}

	static void Write(string dir, string config, string json) => File.WriteAllText(Path.Combine(dir, "MeleeTerraria_" + config + ".json"), json);
	static string Read(string dir, string config) => File.ReadAllText(Path.Combine(dir, "MeleeTerraria_" + config + ".json"));
	static Dictionary<string, string> Snapshot(string dir) => Directory.GetFiles(dir, "*.json").ToDictionary(Path.GetFileName, File.ReadAllText);
	static bool SameFiles(Dictionary<string, string> a, Dictionary<string, string> b) => a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

	static bool Near(float a, float b) => Math.Abs(a - b) < 0.0001f;

	// -------- the user's four files as they were on 2026-10-15 (copied, never the originals)
	const string UserCamera = "{\n  \"ExplorationCamera\": 1,\n  \"UseNativeBossCamera\": true\n}";
	const string UserEngine = "{\n  \"EngineDllPath\": \"" + "H:" + "\\\\MeleeLab\\\\native\\\\melee_core.dll" + "\",\n  \"HeartDropDenominator\": 3,\n  \"EnemyElementalProcs\": true\n}";
	const string UserExtra = "{\n  \"ExperimentalExtraFighterTargeting\": true\n}";
	const string UserHitBridge = "{\n  \"NpcKnockbackScale\": 3.0\n}";

	// -------- a pre-U04 set of files with EVERY option away from its default
	const string LegacyHitBridge = @"{
  'EnableHitBridge': false, 'LogHits': true, 'FighterToNpcDamageScale': 5.5, 'FighterToBossDamageScale': 2.5, 'FighterToBossPartDamageScale': 4.0,
  'ExpertOutgoingDamageScale': 1.5, 'MasterOutgoingDamageScale': 1.25, 'ExpertIncomingDamageScale': 0.5, 'MasterIncomingDamageScale': 0.4,
  'ReferenceMoveDamage': 12.0, 'NormalEnemyHits': 3.0, 'LargeEnemyHits': 25.0, 'BossEnemyHits': 150.0, 'NpcKnockbackScale': 3.0,
  'NpcReferencePercent': 60.0, 'NpcWeightScale': 1.5, 'NpcBossKnockbackScale': 0.08, 'NpcHitstunScale': 0.25, 'BossKnockback': true,
  'EnableContactFeedback': false, 'CurveMaxPercent': 30.0, 'CurveTau': 50.0, 'CurveMinPercent': 2.0, 'NpcHitInvulnerabilityFrames': 90,
  'IncomingAngle': 45, 'IncomingKnockbackGrowth': 80, 'IncomingBaseKnockback': 30, 'EnableProjectileFlinchless': false,
  'EnableKnockbackWhenSmashMode': true, 'NormalEnemyKnockback': 2, 'BossKnockbackReaction': 1, 'MinibossKnockback': 3,
  'ProjectileKnockback': 0, 'WeakProjectileMaxDamage': 55, 'WeakProjectileMaxSize': 40.0, 'StrongProjectileMinKnockback': 9.0,
  'WeakProjectileTypes': [12, 13], 'StrongProjectileTypes': [14], 'LightIncomingNpcTypes': [1, 2, 3], 'NormalIncomingNpcTypes': [4],
  'SpikeWindowFrames': 9, 'LavaAsHit': false }";
	const string LegacyModes = @"{ 'PercentKO': true, 'PercentKOThreshold': 150, 'StaminaHp': 200, 'Stocks': 6, 'TimeLimitSeconds': 300,
  'AnchorKeyFallback': false, 'BlastZonesKONormalEnemies': true, 'FastMeleeAnchor': false }";
	const string LegacyCss = @"{ 'ShowSelectScreenOnWorldEntry': false, 'MenuMusic': false, 'MenuMusicVolume': 0.5, 'MatchStartCountdown': false,
  'ConvertedFilesFolder': 'D:\\css', 'MenuSongFile': 'other.hps', 'SmashMusicInFights': true, 'SmashFightSong': 'izumi.hps',
  'TerrariaFightSong': 12, 'FightMusicVolume': 0.25 }";
	const string LegacyCamera = @"{ 'UseMeleeCamera': false, 'UseNativeBossCamera': true, 'ExplorationCamera': 1, 'SmoothScrolling': false,
  'Aspect': 1, 'FollowBossWithAnchor': false, 'CameraLimitKO': false }";

	static void Pre(string dir)
	{
		Write(dir, "HitBridgeConfig", LegacyHitBridge);
		Write(dir, "ModesConfig", LegacyModes);
		Write(dir, "ExtraFighterTargetConfig", "{ 'ExperimentalExtraFighterTargeting': true }");
		Write(dir, "CssConfig", LegacyCss);
		Write(dir, "CameraConfig", LegacyCamera);
	}

	static void LegacyValuesAreThere(ConfigHost h, string what)
	{
		var g = h.Get<HitBridgeConfig>();
		var a = h.Get<HitBridgeAdvancedConfig>();
		var m = h.Get<ModesConfig>();
		var c = h.Get<CssConfig>();
		Check(!g.EnableHitBridge && g.FighterToNpcDamageScale == 5.5f && g.FighterToBossDamageScale == 2.5f && g.FighterToBossPartDamageScale == 4f, what + ": hit bridge damage scales");
		Check(g.NpcKnockbackScale == 3f && g.ExpertOutgoingDamageScale == 1.5f && g.MasterOutgoingDamageScale == 1.25f && g.ExpertIncomingDamageScale == .5f && g.MasterIncomingDamageScale == .4f, what + ": knockback and difficulty factors");
		Check(!g.EnableProjectileFlinchless && g.FullMeleeKnockbackWithAnchor && g.NormalEnemyKnockback == IncomingKnockbackChoice.Light && g.BossKnockbackReaction == IncomingKnockbackChoice.None
			&& g.MinibossKnockback == IncomingKnockbackChoice.High && g.ProjectileKnockback == IncomingKnockbackChoice.Normal, what + ": T10 selectors; the missing anchor key loads the default on (saved EnableKnockbackWhenSmashMode is not copied)");
		Check(g.BlastZonesKONormalEnemies, what + ": blast zones moved from Damage Modes");
		Check(g.ExperimentalExtraFighterTargeting, what + ": extra fighter targeting moved from its own page");
		Check(h.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu, what + ": a saved Fast Melee Anchor is not Fast anchor; everyone gets Open main menu");
		Check(a.ReferenceMoveDamage == 12f && a.NormalEnemyHits == 3f && a.LargeEnemyHits == 25f && a.BossEnemyHits == 150f, what + ": hit counts");
		Check(a.NpcReferencePercent == 60f && a.NpcWeightScale == 1.5f && a.NpcBossKnockbackScale == .08f && a.NpcHitstunScale == .25f && a.BossKnockback && !a.EnableContactFeedback, what + ": enemy knockback tuning");
		Check(a.CurveMaxPercent == 30f && a.CurveTau == 50f && a.CurveMinPercent == 2f && a.NpcHitInvulnerabilityFrames == 90 && a.IncomingAngle == 45
			&& a.IncomingKnockbackGrowth == 80 && a.IncomingBaseKnockback == 30 && a.SpikeWindowFrames == 9 && !a.LavaAsHit, what + ": incoming curve and angles");
		Check(a.WeakProjectileMaxSize == 40f && a.WeakProjectileTypes.SequenceEqual(new[] { 12, 13 }) && a.StrongProjectileTypes.SequenceEqual(new[] { 14 })
			&& a.LightIncomingNpcTypes.SequenceEqual(new[] { 1, 2, 3 }) && a.NormalIncomingNpcTypes.SequenceEqual(new[] { 4 }), what + ": override lists");
		Check(a.LogHits && a.WeakProjectileMaxDamage == 55 && a.StrongProjectileMinKnockback == 9f, what + ": hidden options keep their saved values");
		Check(m.PercentKO && m.PercentKOThreshold == 150 && m.StaminaHp == 200 && m.Stocks == 6 && m.TimeLimitSeconds == 300 && !m.AnchorKeyFallback, what + ": the options Damage Modes keeps");
		Check(!c.ShowSelectScreenOnWorldEntry && !c.MenuMusic && c.MenuMusicVolume == .5f && !c.MatchStartCountdown && c.ConvertedFilesFolder == @"D:\css"
			&& c.MenuSongFile == "other.hps" && c.SmashMusicInFights && c.SmashFightSong == "izumi.hps" && c.TerrariaFightSong == 12 && c.FightMusicVolume == .25f, what + ": character select page");
		var cam = h.Get<CameraConfig>();
		Check(!cam.UseMeleeCamera && cam.UseNativeBossCamera && cam.ExplorationCamera == CameraConfig.ExplorationCameraKind.Terraria && !cam.SmoothScrolling
			&& cam.Aspect == ViewportAspect.Standard4x3 && !cam.FollowBossWithAnchor && !cam.CameraLimitKO, what + ": camera page");
	}

	// ---------------------------------------------------------------------------------------------------------------- scenarios

	static void UserFiles(string source, string label)
	{
		Logged.Clear();
		string dir = Fresh("user-" + label);
		var originals = new[] { ("CameraConfig", UserCamera), ("EngineConfig", UserEngine), ("ExtraFighterTargetConfig", UserExtra), ("HitBridgeConfig", UserHitBridge) };
		if (source == null)
			foreach (var (name, json) in originals) Write(dir, name, json);
		else
			foreach (string f in Directory.GetFiles(source, "MeleeTerraria_*.json")) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true);
		var before = Snapshot(dir);
		var h = new ConfigHost(dir);
		h.Boot(AllPages);
		var cam = h.Get<CameraConfig>(); var eng = h.Get<EngineConfig>(); var hb = h.Get<HitBridgeConfig>(); var adv = h.Get<HitBridgeAdvancedConfig>();
		Check(cam.ExplorationCamera == CameraConfig.ExplorationCameraKind.Terraria && cam.UseNativeBossCamera, label + ": camera values (Exploration camera = Terraria, native boss camera on)");
		Check(eng.EngineDllPath == "H:" + @"\MeleeLab\native\melee_core.dll" && eng.HeartDropDenominator == 3 && eng.EnemyElementalProcs, label + ": engine values");
		Check(hb.NpcKnockbackScale == 3f, label + ": the user's Enemy Knockback 3 is still 3");
		// hotfix-bossrush item 2: the user's file has no FighterToBossDamageScale key (IgnoreAndPopulate never wrote the old default 1), so the new default 3 reaches him
		Check(hb.FighterToNpcDamageScale == 3f && hb.FighterToBossDamageScale == 3f && hb.FighterToBossPartDamageScale == 2f, label + ": the user's Damage To Enemies is still 3; bosses get the new default 3 (his file has no key for it), parts 2");
		Check(hb.ExperimentalExtraFighterTargeting, label + ": extra fighter targeting (the user turned it on) reached Hit Bridge");
		Check(!hb.BlastZonesKONormalEnemies && h.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu, label + ": options without a saved value read their defaults");
		Check(adv.ReferenceMoveDamage == 10f && adv.NpcHitInvulnerabilityFrames == 120 && !adv.LogHits && adv.WeakProjectileTypes.Count == 0, label + ": advanced hit bridge options at their defaults");
		Check(SameFiles(before, Snapshot(dir)), label + ": loading changes no file");
		int told = Logged.Count(l => l.Contains("HitBridgeConfig: took 1 saved option(s) from ExtraFighterTargetConfig.json"));
		h.LoadAll();   // the player opens Singleplayer: tModLoader loads every page again from disk, without OnLoaded
		Check(hb.ExperimentalExtraFighterTargeting && hb.NpcKnockbackScale == 3f && h.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu && cam.UseNativeBossCamera, label + ": the same values after tModLoader's LoadAll (Singleplayer opened)");
		Check(SameFiles(before, Snapshot(dir)), label + ": LoadAll changes no file");
		Check(told == 1 && Logged.Count(l => l.Contains("took 1 saved option(s) from ExtraFighterTargetConfig.json")) == told, label + ": client.log says once that the extra fighter flag was taken from its old page (not at every reload)");
		Check(!Logged.Any(l => l.Contains("AdvancedConfig") || l.Contains("CssConfig")), label + ": nothing else was imported, so nothing else is said");

		// restart without saving: the same state, still nothing written
		var state1 = h.Configs.ToDictionary(c => c.Name, c => ConfigHost.State(c).ToString());
		var h2 = new ConfigHost(dir); h2.Boot(AllPages);
		Check(h2.Configs.All(c => ConfigHost.State(c).ToString() == state1[c.Name]), label + ": a second launch without saving gives the same values");
		Check(SameFiles(before, Snapshot(dir)), label + ": still no file written");

		// press Save on every page, then restart: identical values
		h2.SaveAllPages();
		var h3 = new ConfigHost(dir); h3.Boot(AllPages);
		Check(h3.Configs.All(c => ConfigHost.State(c).ToString() == state1[c.Name]), label + ": save every page, restart: every value identical");
		JObject hbFile = h3.File_("HitBridgeConfig");
		Check(hbFile != null && hbFile.Value<double>("NpcKnockbackScale") == 3.0 && hbFile.Value<bool>("ExperimentalExtraFighterTargeting"), label + ": the saved Hit Bridge file keeps Enemy Knockback 3 and holds the extra fighter flag");
		Check(h3.File_("ExtraFighterTargetConfig") != null && Read(dir, "ExtraFighterTargetConfig") == before["MeleeTerraria_ExtraFighterTargetConfig.json"], label + ": the old extra fighter file is still there, untouched");
		var camFile = h3.File_("CameraConfig");
		Check(camFile.Value<int>("ExplorationCamera") == 1 && camFile.Value<bool>("UseNativeBossCamera"), label + ": camera file after saving");
	}

	static void FullLegacy()
	{
		string dir = Fresh("full-legacy");
		Pre(dir);
		var before = Snapshot(dir);
		var h = new ConfigHost(dir);
		h.Boot(AllPages);
		LegacyValuesAreThere(h, "launch 1");
		Check(SameFiles(before, Snapshot(dir)), "full legacy: the launch writes nothing");
		h.LoadAll();
		LegacyValuesAreThere(h, "launch 1 after LoadAll (Singleplayer opened)");
		h.LoadAll();
		LegacyValuesAreThere(h, "launch 1 after a second LoadAll (the Mods menu opened)");
		Check(SameFiles(before, Snapshot(dir)), "full legacy: LoadAll writes nothing");
		// the Mod Configuration screen opens the advanced page: its pending copy shows the imported values, and Restore defaults on
		// the copy gives defaults (the copy never imports)
		var pendingAdvanced = (HitBridgeAdvancedConfig)h.Pending(h.Get<HitBridgeAdvancedConfig>());
		Check(pendingAdvanced.CurveTau == 50f && pendingAdvanced.LogHits && pendingAdvanced.WeakProjectileTypes.SequenceEqual(new[] { 12, 13 }), "the pending copy of the advanced page shows the imported values");
		JsonConvert.PopulateObject("{}", pendingAdvanced, ConfigHost.Settings);
		Check(pendingAdvanced.CurveTau == 40f && !pendingAdvanced.LogHits && pendingAdvanced.WeakProjectileTypes.Count == 0, "Restore defaults on the pending copy gives defaults (no import into the copy)");
		Check(h.Get<HitBridgeAdvancedConfig>().CurveTau == 50f, "...and the live page is not touched until Save");

		// second launch, nothing saved: identical
		var s1 = h.Configs.ToDictionary(c => c.Name, c => ConfigHost.State(c).ToString());
		var h2 = new ConfigHost(dir); h2.Boot(AllPages);
		LegacyValuesAreThere(h2, "launch 2 (nothing saved)");

		// the player saves ONLY the General Hit Bridge page (damage 4) before ever opening the advanced one
		h2.Edit<HitBridgeConfig>(c => c.FighterToNpcDamageScale = 4f);
		JObject afterGeneral = h2.File_("HitBridgeConfig");
		foreach (string key in HitBridgeAdvancedConfig.MovedKeys)
			Check(afterGeneral.ContainsKey(key), "general page saved first: the old file still holds '" + key + "'");
		h2.LoadAll();
		Check(h2.Get<HitBridgeConfig>().FighterToNpcDamageScale == 4f && h2.Get<HitBridgeAdvancedConfig>().CurveTau == 50f && h2.Get<HitBridgeAdvancedConfig>().LogHits,
			"general page saved, then LoadAll: the advanced page still has the imported values");
		var h3 = new ConfigHost(dir); h3.Boot(AllPages);
		Check(h3.Get<HitBridgeConfig>().FighterToNpcDamageScale == 4f, "general page saved first: the new damage value is kept");
		var a3 = h3.Get<HitBridgeAdvancedConfig>();
		Check(a3.CurveTau == 50f && a3.WeakProjectileTypes.SequenceEqual(new[] { 12, 13 }) && a3.LogHits && a3.WeakProjectileMaxDamage == 55 && a3.NpcHitInvulnerabilityFrames == 90,
			"general page saved first, restart: the advanced values are still those of the old file");

		// the player saves ONLY the Damage Modes page: the two options that moved out are kept in its file
		h3.Edit<ModesConfig>(c => c.Stocks = 8);
		var modesFile = h3.File_("ModesConfig");
		Check(modesFile.Value<bool>("BlastZonesKONormalEnemies") && !modesFile.Value<bool>("FastMeleeAnchor") && modesFile.Value<int>("Stocks") == 8, "modes page saved first: the old file still holds the two moved keys");
		var h4 = new ConfigHost(dir); h4.Boot(AllPages);
		Check(h4.Get<HitBridgeConfig>().BlastZonesKONormalEnemies && h4.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu && h4.Get<ModesConfig>().Stocks == 8, "modes page saved first, restart: blast zones keep the old value; Fast Melee Anchor false does not select Fast anchor");

		// now the advanced page is saved: its own file takes over
		h4.SavePage<HitBridgeAdvancedConfig>();
		h4.SavePage<CssConfig>();
		h4.SavePage<HitBridgeConfig>();
		JObject advFile = h4.File_("HitBridgeAdvancedConfig");
		Check(advFile.Value<int>(ConfigLegacyImport.LayoutKey) == ConfigLegacyImport.Layout && advFile.Value<double>("CurveTau") == 50.0 && advFile.Value<bool>("LogHits")
			&& advFile.Value<int>("WeakProjectileMaxDamage") == 55 && advFile["WeakProjectileTypes"].Count() == 2, "advanced page saved: its file has the layout stamp and every moved value, hidden ones included");
		// the old file is changed away from the old values behind the new pages' back: the saved pages do not care
		JObject old = h4.File_("HitBridgeConfig");
		old["CurveTau"] = 77; old["LogHits"] = false; old["WeakProjectileTypes"] = new JArray(99);
		File.WriteAllText(h4.PathOf("HitBridgeConfig"), old.ToString());
		var h5 = new ConfigHost(dir); h5.Boot(AllPages);
		h5.LoadAll();
		var a5 = h5.Get<HitBridgeAdvancedConfig>();
		Check(a5.CurveTau == 50f && a5.LogHits && a5.WeakProjectileTypes.SequenceEqual(new[] { 12, 13 }), "after the advanced page saved, the old file is never read again");
		Check(h5.Get<HitBridgeConfig>().FighterToNpcDamageScale == 4f && h5.Get<HitBridgeConfig>().BlastZonesKONormalEnemies && h5.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu, "the general pages keep what they had; Open main menu stays");
	}

	/// <summary>Reloading mods in the same process: ModContent.Unload clears every ContentInstance, so the second session loads exactly like the first and imports at once.</summary>
	static void SecondSessionInProcess()
	{
		string dir = Fresh("reload");
		Pre(dir);
		var h = new ConfigHost(dir);
		h.Boot(AllPages);
		LegacyValuesAreThere(h, "first session");
		var again = new ConfigHost(dir);
		again.Boot(AllPages);   // a new session in the same process
		LegacyValuesAreThere(again, "second session, straight after the load (no LoadAll yet)");
		again.LoadAll();        // Singleplayer opened
		LegacyValuesAreThere(again, "second session after LoadAll");
	}

	/// <summary>L4(a): a moved option put back to its default on the NEW page, by hand and not with Restore defaults, while the old file still holds another value.</summary>
	static void FlipBackToDefault()
	{
		string dir = Fresh("flip-back");
		Pre(dir);
		var h = new ConfigHost(dir);
		h.Boot(AllPages);
		h.Edit<ControlsConfig>(c => c.MainMenuButton = MainMenuButtonBehavior.MainMenu);       // the old Damage Modes file says FastMeleeAnchor false
		h.Edit<HitBridgeConfig>(c => { c.BlastZonesKONormalEnemies = false; c.ExperimentalExtraFighterTargeting = false; });   // the old files say true
		h.Edit<HitBridgeAdvancedConfig>(c => { c.CurveTau = 40f; c.LogHits = false; c.WeakProjectileTypes = new List<int>(); c.NpcHitInvulnerabilityFrames = 120; });   // the old file says 50 / true / [12, 13] / 90
		void AllDefault(ConfigHost x, string what)
		{
			Check(x.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu && !x.Get<HitBridgeConfig>().BlastZonesKONormalEnemies && !x.Get<HitBridgeConfig>().ExperimentalExtraFighterTargeting, what + ": moved options stay at their default");
			var a = x.Get<HitBridgeAdvancedConfig>();
			Check(a.CurveTau == 40f && !a.LogHits && a.WeakProjectileTypes.Count == 0 && a.NpcHitInvulnerabilityFrames == 120, what + ": advanced options stay at their default");
		}
		AllDefault(h, "flip back, live page after Save");
		h.LoadAll();
		AllDefault(h, "flip back, after LoadAll");
		var h2 = new ConfigHost(dir); h2.Boot(AllPages);
		AllDefault(h2, "flip back, after a restart");
		Check(h2.File_("ModesConfig").Value<bool>("BlastZonesKONormalEnemies") && !h2.File_("ModesConfig").Value<bool>("FastMeleeAnchor") && h2.File_("HitBridgeConfig").Value<double>("CurveTau") == 50.0,
			"flip back: the old files still hold the other values (so the check above means something)");
	}

	/// <summary>L4(b): FightMusicSystem.SaveChoice changes the LIVE CssConfig and calls SaveChanges(null, ...): the stamp is written and nothing the page took over is lost.</summary>
	static void LivePageSave()
	{
		string dir = Fresh("live-save");
		Write(dir, "ModesConfig", "{ 'FastMeleeAnchor': false, 'Stocks': 9 }");
		var h = new ConfigHost(dir);
		h.Boot(AllPages);
		Check(h.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu, "live save: a saved Fast Melee Anchor false is not Fast anchor");
		CssConfig live = h.Get<CssConfig>();
		live.SmashMusicInFights = true;       // FightMusicSystem.SaveChoice
		live.SmashFightSong = "izumi.hps";
		live.TerrariaFightSong = 7;
		h.SaveChanges(live);                  // cfg.SaveChanges(null, null, true, false): the live page is both the pending and the active copy
		JObject f = h.File_("CssConfig");
		Check(f.Value<int>(ConfigLegacyImport.LayoutKey) == 2 && f["FastMeleeAnchor"] == null && f["MainMenuButton"] == null && f.Value<bool>("SmashMusicInFights")
			&& f.Value<string>("SmashFightSong") == "izumi.hps" && f.Value<int>("TerrariaFightSong") == 7, "live save: the file has the stamp and the music choice, and does not write the retired bool or the Main menu default");
		Check(h.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu && h.Get<CssConfig>().SmashMusicInFights, "live save: the live page keeps Open main menu and the music after SaveChanges reloaded it");
		var h2 = new ConfigHost(dir); h2.Boot(AllPages);
		Check(h2.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu && h2.Get<CssConfig>().SmashMusicInFights && h2.Get<CssConfig>().TerrariaFightSong == 7 && h2.Get<ModesConfig>().Stocks == 9, "live save: after a restart nothing is lost");
		Check(h2.File_("ModesConfig").Value<int>("Stocks") == 9 && !h2.File_("ModesConfig").Value<bool>("FastMeleeAnchor"), "live save: the Damage Modes file is untouched");
	}

	/// <summary>Options born after the layout was decided (g11's three, u07's one, d2b's two, r21's turn): General options; ANS now migrates the turn key from Hit Bridge to Aim.</summary>
	static void NewOptions()
	{
		string fresh = Fresh("new-options-fresh");
		var f = new ConfigHost(fresh); f.Boot(AllPages);
		Check(f.Get<HitBridgeConfig>().AnyTerrariaDamageGrantsInvulnerability && f.Get<HitBridgeConfig>().ShieldBlocksTerrariaDamage && f.Get<HitBridgeConfig>().FastEnemiesHurtOnContact && !f.Get<CheatsConfig>().InfiniteAirJumps,
			"new options: defaults are On (the three Terraria-hit rules) and Off (Infinite Air Jumps)");
		Check(f.Get<HitBridgeConfig>().EnableNpcGrabs && f.Get<HitBridgeConfig>().EnableNpcBodyBlock, "new options (d2b): Grab Enemies and Body Block With Enemies default On");
		Check(f.Get<HitBridgeConfig>().TurnTowardTargetWhenFiring, "new option (r21 turn wire): Turn Toward Target When Firing defaults On");
		Check(f.Get<HitBridgeConfig>().EnableKirbySwallow && f.Get<HitBridgeConfig>().EnableKirbyCopies && f.Get<HitBridgeConfig>().EnableYoshiSwallow && f.Get<HitBridgeConfig>().EnableDkBury,
			"new options (d2c): Kirby Swallows / Copies Enemies, Yoshi Swallows Enemies, Donkey Kong Buries Enemies default On");
		Check(f.Get<HitBridgeConfig>().EnableReflectors && f.Get<HitBridgeConfig>().EnableAbsorbers && f.Get<HitBridgeConfig>().EnableCounters, "new options (d2d): Reflect, Absorb and Counters default On");
		Check(f.Get<HitBridgeConfig>().NormalizeBossDamage, "new option (boss-damage-norm): Normalize Damage To Bosses defaults On");
		Check(f.Get<HitBridgeConfig>().BossRushLifePerExtraPlayer == 0.5f, "new option (boss-damage-norm round 4): Boss Rush Boss Life Per Extra Player defaults 0.5");
		Check(f.Get<HitBridgeConfig>().FullMeleeKnockbackWithAnchor, "g84: full Melee knockback while an arena anchor is placed defaults On");
		string dir = Fresh("new-options");
		Write(dir, "HitBridgeConfig", "{ 'ShieldBlocksTerrariaDamage': false, 'FastEnemiesHurtOnContact': false, 'EnableNpcGrabs': false, 'TurnTowardTargetWhenFiring': false, 'EnableKirbyCopies': false, 'EnableDkBury': false, 'EnableAbsorbers': false, 'NormalizeBossDamage': false }");
		Write(dir, "CssConfig", "{ 'InfiniteAirJumps': true }");   // g73: saved on Character Select Screen; General - Cheats takes it
		var h = new ConfigHost(dir); h.Boot(AllPages);
		void Values(ConfigHost x, string what)
		{
			var g = x.Get<HitBridgeConfig>();
			Check(g.AnyTerrariaDamageGrantsInvulnerability && !g.ShieldBlocksTerrariaDamage && !g.FastEnemiesHurtOnContact && x.Get<CheatsConfig>().InfiniteAirJumps, what + ": saved values of the new options");
			Check(!g.EnableNpcGrabs && g.EnableNpcBodyBlock, what + ": saved values of d2b's options (grabs Off, body block at its default On)");
			Check(!g.TurnTowardTargetWhenFiring, what + ": saved value of r21's turn option (Off)");
			Check(g.EnableKirbySwallow && !g.EnableKirbyCopies && g.EnableYoshiSwallow && !g.EnableDkBury, what + ": saved values of d2c's options (copies and bury Off, the swallows at their default On)");
			Check(g.EnableReflectors && !g.EnableAbsorbers && g.EnableCounters, what + ": saved values of d2d's options (absorb Off, reflect and counters at their default On)");
			Check(!g.NormalizeBossDamage, what + ": saved value of boss-damage-norm's option (Off)");
		}
		Values(h, "new options, load");
		h.LoadAll();
		Values(h, "new options, LoadAll");
		h.SaveAllPages();
		var h2 = new ConfigHost(dir); h2.Boot(AllPages);
		Values(h2, "new options, save everything and restart");
		JObject hb = h2.File_("HitBridgeConfig");
		Check(hb.ContainsKey("ShieldBlocksTerrariaDamage") && hb.ContainsKey("FastEnemiesHurtOnContact") && !hb.ContainsKey("AnyTerrariaDamageGrantsInvulnerability"), "new options: only the non-default ones are written, to the General page's file");
		Check(hb.ContainsKey("EnableNpcGrabs") && !hb.ContainsKey("EnableNpcBodyBlock"), "new options (d2b): the changed one is written to the General page's file, the default one is not");
		Check(JObject.Parse(File.ReadAllText(h2.PathOf("AimConfig"))).ContainsKey("TurnTowardTargetWhenFiring"), "new option (r21 turn wire): the changed value is written to the General page's file");
		Check(hb.ContainsKey("EnableKirbyCopies") && hb.ContainsKey("EnableDkBury") && !hb.ContainsKey("EnableKirbySwallow") && !hb.ContainsKey("EnableYoshiSwallow"),
			"new options (d2c): the changed ones are written to the General page's file, the defaults are not");
		Check(hb.ContainsKey("EnableAbsorbers") && !hb.ContainsKey("EnableReflectors") && !hb.ContainsKey("EnableCounters"), "new options (d2d): the changed one is written to the General page's file, the default ones are not");
		Check(hb.ContainsKey("NormalizeBossDamage") && !HitBridgeAdvancedConfig.MovedKeys.Contains("NormalizeBossDamage"), "new option (boss-damage-norm): the changed value is written to the General page's file");
		Check(!HitBridgeAdvancedConfig.MovedKeys.Any(k => k is "AnyTerrariaDamageGrantsInvulnerability" or "ShieldBlocksTerrariaDamage" or "FastEnemiesHurtOnContact" or "EnableNpcGrabs" or "EnableNpcBodyBlock" or "TurnTowardTargetWhenFiring"
			or "EnableKirbySwallow" or "EnableKirbyCopies" or "EnableYoshiSwallow" or "EnableDkBury" or "EnableReflectors" or "EnableAbsorbers" or "EnableCounters"), "new options: none is in MovedKeys");
		Check(!h2.State(typeof(HitBridgeAdvancedConfig)).ContainsKey("ShieldBlocksTerrariaDamage") && !h2.State(typeof(HitBridgeAdvancedConfig)).ContainsKey("EnableNpcGrabs")
			&& !h2.State(typeof(HitBridgeAdvancedConfig)).ContainsKey("TurnTowardTargetWhenFiring") && !h2.State(typeof(HitBridgeAdvancedConfig)).ContainsKey("EnableKirbyCopies") && !h2.State(typeof(HitBridgeAdvancedConfig)).ContainsKey("EnableAbsorbers"), "new options: the advanced page does not hold them");

		// g75b/g84: the retired key is dropped and is not copied. A file that only has it loads the new default (on).
		string oldTrue = Fresh("anchor-kb-old-true");
		Write(oldTrue, "HitBridgeConfig", "{ 'EnableKnockbackWhenSmashMode': true, 'NpcKnockbackScale': 3.0 }");
		var oldHost = new ConfigHost(oldTrue);
		oldHost.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		Check(oldHost.Warnings.Count == 0 && File.Exists(oldHost.PathOf("HitBridgeConfig")) && oldHost.Get<HitBridgeConfig>().FullMeleeKnockbackWithAnchor && oldHost.Get<HitBridgeConfig>().NpcKnockbackScale == 3f,
			"g84: saved EnableKnockbackWhenSmashMode true does not throw; the anchor option stays the default on");
		oldHost.SavePage<HitBridgeConfig>();
		JObject savedOld = oldHost.File_("HitBridgeConfig");
		Check(savedOld["EnableKnockbackWhenSmashMode"] == null && savedOld["FullMeleeKnockbackWithAnchor"] == null && savedOld.Value<double>("NpcKnockbackScale") == 3.0,
			"g84: saving drops the retired key and does not write the on default");
		var oldAgain = new ConfigHost(oldTrue);
		oldAgain.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		Check(oldAgain.Warnings.Count == 0 && oldAgain.Get<HitBridgeConfig>().FullMeleeKnockbackWithAnchor && oldAgain.Get<HitBridgeConfig>().NpcKnockbackScale == 3f,
			"g84: after a save and a restart the anchor option is still the default on and Enemy Knockback stays");
		string garbage = Fresh("anchor-kb-old-garbage");
		Write(garbage, "HitBridgeConfig", "{ 'EnableKnockbackWhenSmashMode': 'maybe' }");
		var garbageHost = new ConfigHost(garbage);
		garbageHost.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		Check(garbageHost.Warnings.Count == 0 && File.Exists(garbageHost.PathOf("HitBridgeConfig")) && garbageHost.Get<HitBridgeConfig>().FullMeleeKnockbackWithAnchor,
			"g84: a retired key that is not a bool does not throw and does not change the default on");
		string oldFalse = Fresh("anchor-kb-old-false");
		Write(oldFalse, "HitBridgeConfig", "{ 'EnableKnockbackWhenSmashMode': false }");
		var oldFalseHost = new ConfigHost(oldFalse);
		oldFalseHost.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		Check(oldFalseHost.Warnings.Count == 0 && oldFalseHost.Get<HitBridgeConfig>().FullMeleeKnockbackWithAnchor,
			"g84: a saved EnableKnockbackWhenSmashMode false is ignored; the default stays on");
		string both = Fresh("anchor-kb-both");
		Write(both, "HitBridgeConfig", "{ 'FullMeleeKnockbackWithAnchor': true, 'EnableKnockbackWhenSmashMode': true }");
		var bothHost = new ConfigHost(both);
		bothHost.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		Check(bothHost.Warnings.Count == 0 && bothHost.Get<HitBridgeConfig>().FullMeleeKnockbackWithAnchor,
			"g84: an explicit new key true stays on even if the old key is also true");
		string savedOff = Fresh("anchor-kb-saved-off");
		Write(savedOff, "HitBridgeConfig", "{ 'FullMeleeKnockbackWithAnchor': false, 'EnableKnockbackWhenSmashMode': true }");
		var offHost = new ConfigHost(savedOff);
		offHost.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		Check(offHost.Warnings.Count == 0 && !offHost.Get<HitBridgeConfig>().FullMeleeKnockbackWithAnchor,
			"g84: an explicit FullMeleeKnockbackWithAnchor false stays off even when the retired key is true");
		offHost.SavePage<HitBridgeConfig>();
		JObject savedOffFile = offHost.File_("HitBridgeConfig");
		Check(savedOffFile["EnableKnockbackWhenSmashMode"] == null && savedOffFile.Value<bool>("FullMeleeKnockbackWithAnchor") == false,
			"g84: saving an explicit off writes false and drops the retired key");
		var offAgain = new ConfigHost(savedOff);
		offAgain.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		Check(!offAgain.Get<HitBridgeConfig>().FullMeleeKnockbackWithAnchor, "g84: the explicit off reloads");
	}

	/// <summary>g73: Infinite Air Jumps leaves Character Select Screen for General - Cheats. The refill reads that page. A saved true stays true.</summary>
	static void CheatsPage()
	{
		string fresh = Fresh("cheats-fresh");
		var f = new ConfigHost(fresh);
		f.Boot(AllPages);
		Check(!f.Get<CheatsConfig>().InfiniteAirJumps, "cheats: Infinite Air Jumps defaults Off");
		Check(string.Join(",", ConfigHost.Visible(typeof(CheatsConfig)).Select(v => v.Name)) == "InfiniteAirJumps", "General - Cheats lists Infinite Air Jumps only");
		Check(!ConfigHost.Visible(typeof(CssConfig)).Any(v => v.Name == "InfiniteAirJumps"), "Character Select Screen does not list Infinite Air Jumps");

		string dir = Fresh("cheats-saved-true");
		Write(dir, "CssConfig", "{ 'InfiniteAirJumps': true, 'MenuMusic': false }");
		var h = new ConfigHost(dir);
		h.Boot(AllPages);
		Check(h.Warnings.Count == 0 && h.Get<CheatsConfig>().InfiniteAirJumps && !h.Get<CssConfig>().MenuMusic, "migration: a saved Infinite Air Jumps true stays on, and the old file still loads");
		h.SavePage<CheatsConfig>();
		JObject saved = h.File_("CheatsConfig");
		Check(saved.Value<bool>("InfiniteAirJumps") && saved.Value<int>(ConfigLegacyImport.LayoutKey) == ConfigLegacyImport.Layout, "migration: the cheats page saves the true and the layout stamp");
		h.SavePage<CssConfig>();
		Check(h.File_("CssConfig").Value<bool>("InfiniteAirJumps") && !h.File_("CssConfig").Value<bool>("MenuMusic"), "migration: saving Character Select Screen keeps the old key");
		var h2 = new ConfigHost(dir);
		h2.Boot(AllPages);
		Check(h2.Get<CheatsConfig>().InfiniteAirJumps && !h2.Get<CssConfig>().MenuMusic, "migration: after a restart the saved true stays on");

		h2.Get<CheatsConfig>().InfiniteAirJumps = true;
		TerrasmashSystem.Mode = TerrasmashMode.Terrasmash;
		AirJumpsNative.Bound = true;
		var session = new EngineSession();
		session.Humans[2] = true;
		InfiniteAirJumps.Sync(session);
		Check(AirJumpsNative.LastMask == (1u | (1u << 2)), "air-jump refill reads General - Cheats and fills the human slots");
		h2.Get<CheatsConfig>().InfiniteAirJumps = false;
		InfiniteAirJumps.Sync(session);
		Check(AirJumpsNative.LastMask == 0u, "air-jump refill reads General - Cheats: Off sends an empty mask");
		h2.Get<CheatsConfig>().InfiniteAirJumps = true;
		TerrasmashSystem.Mode = TerrasmashMode.Stock;
		InfiniteAirJumps.Sync(session);
		Check(AirJumpsNative.LastMask == 0u, "air-jump refill stays off outside Terrasmash mode");
		TerrasmashSystem.Mode = TerrasmashMode.Terrasmash;

		h2.RestoreDefaults<CheatsConfig>();
		var h3 = new ConfigHost(dir);
		h3.Boot(AllPages);
		Check(!h3.Get<CheatsConfig>().InfiniteAirJumps && h3.File_("CssConfig").Value<bool>("InfiniteAirJumps"), "restore defaults stays Off and does not read the old true again");

		string wins = Fresh("cheats-own-wins");
		Write(wins, "CssConfig", "{ 'InfiniteAirJumps': true }");
		Write(wins, "CheatsConfig", "{ 'InfiniteAirJumps': false }");
		var w = new ConfigHost(wins);
		w.Boot(AllPages);
		Check(!w.Get<CheatsConfig>().InfiniteAirJumps, "migration: an explicit Off on General - Cheats wins over the old true");

		string bad = Fresh("cheats-bad");
		Write(bad, "CssConfig", "{ 'InfiniteAirJumps': 'maybe', 'MenuMusic': false }");
		var b = new ConfigHost(bad);
		b.Boot(AllPages);
		Check(b.Warnings.Count == 0 && !b.Get<CheatsConfig>().InfiniteAirJumps && !b.Get<CssConfig>().MenuMusic, "migration: a bad saved value does not throw and the option stays Off");
	}

	static void RestoreDefaults()
	{
		string dir = Fresh("restore-defaults");
		Pre(dir);
		var h = new ConfigHost(dir);
		h.Boot(AllPages);
		h.RestoreDefaults<HitBridgeAdvancedConfig>();
		h.RestoreDefaults<HitBridgeConfig>();
		h.RestoreDefaults<CssConfig>();
		var h2 = new ConfigHost(dir); h2.Boot(AllPages);
		var a = h2.Get<HitBridgeAdvancedConfig>();
		Check(a.CurveTau == 40f && a.ReferenceMoveDamage == 10f && !a.LogHits && a.WeakProjectileMaxDamage == 40 && a.WeakProjectileTypes.Count == 0 && a.NpcHitInvulnerabilityFrames == 120,
			"restore defaults on the advanced page: the old file's values do not come back after a restart");
		var g = h2.Get<HitBridgeConfig>();
		Check(g.EnableHitBridge && g.FighterToNpcDamageScale == 3f && g.NpcKnockbackScale == 1f && !g.BlastZonesKONormalEnemies && !g.ExperimentalExtraFighterTargeting && g.FullMeleeKnockbackWithAnchor,
			"restore defaults on Hit Bridge: the old files' values do not come back (blast zones and extra fighter targeting stay off; full Melee knockback with an anchor is the default on)");
		Check(h2.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu && h2.Get<CssConfig>().MenuMusic, "restore defaults on Character Select Screen: G / Select button stays Open main menu and menu music returns");
		Check(h2.File_("HitBridgeAdvancedConfig").Value<int>(ConfigLegacyImport.LayoutKey) == ConfigLegacyImport.Layout, "restore defaults still writes the layout stamp");
	}

	static void OwnValueWins()
	{
		string dir = Fresh("own-wins");
		Write(dir, "ModesConfig", "{ 'FastMeleeAnchor': false, 'BlastZonesKONormalEnemies': true }");
		Write(dir, "CssConfig", "{ 'FastMeleeAnchor': true, 'MenuMusic': false }");                       // the retired bool on the new page
		Write(dir, "HitBridgeConfig", "{ 'BlastZonesKONormalEnemies': false, 'NpcKnockbackScale': 2.0 }");  // explicit false equals the default, but it is explicit
		var h = new ConfigHost(dir); h.Boot(AllPages);
		Check(h.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu && !h.Get<CssConfig>().MenuMusic, "own value wins: an old Fast Melee Anchor true does not win; MenuMusic false stays");
		Check(h.Get<HitBridgeConfig>().BlastZonesKONormalEnemies == false && h.Get<HitBridgeConfig>().NpcKnockbackScale == 2f, "own value wins: blast zones written on the new page stays");
		string picked = Fresh("own-wins-fast");
		Write(picked, "ModesConfig", "{ 'FastMeleeAnchor': true }");
		Write(picked, "CssConfig", "{ 'MainMenuButton': 0, 'MenuMusic': false }");   // explicit Fast anchor (enum 0)
		var pickedHost = new ConfigHost(picked); pickedHost.Boot(AllPages);
		Check(pickedHost.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.FastAnchor && !pickedHost.Get<CssConfig>().MenuMusic, "migration keeps a saved Fast anchor from Character Select Screen");
	}

	static void BadInput()
	{
		string dir = Fresh("bad-input");
		// a legacy file that is not an object (no page of ours owns it any more, so tModLoader never touches it): nothing is imported,
		// nothing is thrown and the file is left as it is
		Write(dir, "ExtraFighterTargetConfig", "[1,2,3]");
		// a damaged file of a page that still exists: the advanced page loads first and finds nothing to import; tModLoader's own
		// rule then deletes the damaged file for its owner (existing behaviour of every page, not new)
		Write(dir, "HitBridgeConfig", "{ this is not json");
		Write(dir, "ModesConfig", "{ 'PercentKO': true, 'FastMeleeAnchor': 'maybe' }");
		var before = Snapshot(dir);
		var h = new ConfigHost(dir);
		h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig), typeof(CssConfig), typeof(ModesConfig), typeof(ControlsConfig));
		Check(h.Get<HitBridgeAdvancedConfig>().CurveTau == 40f && !h.Get<HitBridgeConfig>().ExperimentalExtraFighterTargeting, "malformed legacy files: defaults, no exception");
		Check(h.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu, "a legacy value of the wrong type ('maybe') does not throw: Open main menu stays");
		Check(h.Warnings.Count == 1 && h.Warnings[0].StartsWith("HitBridgeConfig"), "malformed legacy files: only tModLoader's existing delete-and-default rule fires");
		Check(Snapshot(dir)["MeleeTerraria_ExtraFighterTargetConfig.json"] == before["MeleeTerraria_ExtraFighterTargetConfig.json"], "a legacy file that is not an object is left alone");

		// a value of the wrong type: that key keeps its default, the others come in
		dir = Fresh("bad-type");
		Write(dir, "ExtraFighterTargetConfig", "{ 'ExperimentalExtraFighterTargeting': 'yes please' }");
		Write(dir, "HitBridgeConfig", "{ 'CurveTau': 'forty', 'CurveMaxPercent': 33.0, 'WeakProjectileTypes': [1, 'x'], 'StrongProjectileTypes': [5], 'NormalIncomingNpcTypes': null, 'Mystery': 7 }");
		var lines = new List<string>();
		ConfigLegacyImport.Log = m => { lines.Add(m); return true; };
		h = new ConfigHost(dir);
		h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		var a = h.Get<HitBridgeAdvancedConfig>();
		Check(a.CurveTau == 40f && a.CurveMaxPercent == 33f && a.StrongProjectileTypes.SequenceEqual(new[] { 5 }), "a value of the wrong type is skipped alone");
		Check(a.NormalIncomingNpcTypes != null && a.NormalIncomingNpcTypes.Count == 0, "a null list in the old file stays the default list");
		Check(!h.Get<HitBridgeConfig>().ExperimentalExtraFighterTargeting, "a string where a bool belongs is skipped");
		Check(lines.Count(l => l.Contains("could not be read")) >= 2, "the skipped keys are said in the log");
		ConfigLegacyImport.Log = m => { Logged.Add(m); return true; };
		// unknown keys survive a save of the page that owned them
		h.Edit<HitBridgeConfig>(c => c.NpcKnockbackScale = 2f);
		Check(h.File_("HitBridgeConfig").Value<int>("Mystery") == 7, "an unknown key in a page's file is written back unchanged");
	}

	static void Clamp()
	{
		Logged.Clear();
		string dir = Fresh("clamp");
		Write(dir, "HitBridgeConfig", "{ 'FighterToNpcDamageScale': 12.0 }");
		var h = new ConfigHost(dir); h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		Check(h.Get<HitBridgeConfig>().FighterToNpcDamageScale == 8f, "Damage To Enemies saved above 8 (12) reads as 8");
		Check(Logged.Any(l => l.Contains("Damage To Enemies is 12") && l.Contains("read as 8")), "...and client.log says so");
		Check(File.ReadAllText(h.PathOf("HitBridgeConfig")).Contains("12.0"), "the clamp does not touch the file until the player saves");
		h.SavePage<HitBridgeConfig>();
		Check(h.File_("HitBridgeConfig").Value<double>("FighterToNpcDamageScale") == 8.0, "saving writes 8");
		foreach (var (saved, expected) in new[] { (8.0f, 8f), (7.75f, 7.75f), (8.01f, 8f), (100f, 8f), (0f, 0f), (0.25f, 0.25f), (3f, 3f) })
		{
			dir = Fresh("clamp-v");
			Write(dir, "HitBridgeConfig", "{ 'FighterToNpcDamageScale': " + saved.ToString(System.Globalization.CultureInfo.InvariantCulture) + " }");
			h = new ConfigHost(dir); h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
			Check(h.Get<HitBridgeConfig>().FighterToNpcDamageScale == expected, "Damage To Enemies " + saved + " reads as " + expected);
		}
		var field = typeof(HitBridgeConfig).GetField(nameof(HitBridgeConfig.FighterToNpcDamageScale));
		var range = (RangeAttribute)Attribute.GetCustomAttribute(field, typeof(RangeAttribute));
		Check(Convert.ToSingle(range.Min) == 0f && Convert.ToSingle(range.Max) == 8f, "the slider's Range is 0 to 8");
		var bossRange = (RangeAttribute)Attribute.GetCustomAttribute(typeof(HitBridgeConfig).GetField(nameof(HitBridgeConfig.FighterToBossDamageScale)), typeof(RangeAttribute));
		var partRange = (RangeAttribute)Attribute.GetCustomAttribute(typeof(HitBridgeConfig).GetField(nameof(HitBridgeConfig.FighterToBossPartDamageScale)), typeof(RangeAttribute));
		Check(Convert.ToSingle(bossRange.Max) == 8f && Convert.ToSingle(partRange.Max) == 8f, "row 56: boss and boss part sliders have maximum 8");
		foreach (string key in new[] { "FighterToBossDamageScale", "FighterToBossPartDamageScale" })
		foreach (float saved in new[] { 0f, 1f, 2f, 7.75f, 8f, 8.25f, 20f, 100f })
		{
			dir = Fresh("boss-clamp");
			Write(dir, "HitBridgeConfig", "{ '" + key + "': " + saved.ToString(System.Globalization.CultureInfo.InvariantCulture) + " }");
			string original = File.ReadAllText(Path.Combine(dir, "MeleeTerraria_HitBridgeConfig.json"));
			ConfigLegacyImport.ForgetSaid(); Logged.Clear();
			h = new ConfigHost(dir); h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
			float actual = (float)typeof(HitBridgeConfig).GetField(key).GetValue(h.Get<HitBridgeConfig>());
			Check(actual == Math.Min(8f, saved), "row 56: " + key + " loaded " + saved);
			Check(File.ReadAllText(h.PathOf("HitBridgeConfig")) == original, "row 56: load leaves saved file untouched");
			h.LoadAll();
			Check(Logged.Count(l => l.Contains("above the maximum")) == (saved > 8f ? 1 : 0), "row 56: one clamp log across repeated loads");
			h.SavePage<HitBridgeConfig>();
			Check((float)typeof(HitBridgeConfig).GetField(key).GetValue(h.Get<HitBridgeConfig>()) == Math.Min(8f, saved), "row 56: saving preserves clamped value");
		}

		// a pending copy edited above the maximum by hand and a Restore defaults
		h.RestoreDefaults<HitBridgeConfig>();
		Check(h.Get<HitBridgeConfig>().FighterToNpcDamageScale == 3f, "Restore defaults gives Damage To Enemies 3");
	}

	/// <summary>Every key of the old pages has a home, and the pages list what they should.</summary>

	static void AnswerMigration()
	{
		foreach (int version in new[] { 0, 1 })
		{
			string dir = Fresh("answers-v" + version);
			var h = new ConfigHost(dir);
			var expected = new Dictionary<string, string>();
			foreach (var source in AssetsConfig.MovedKeys)
			{
				var old = new JObject();
				foreach (string key in source.Keys) old[key] = expected[key] = "D:/custom/" + key;
				if (source.From == "EngineConfig") old["ShowAutoAimMarker"] = false;
				if (source.From == "MeleeAudioConfig") old["Volume"] = 0.35f;
				if (source.From == "CssConfig") old["LayoutVersion"] = version;
				File.WriteAllText(h.PathOf(source.From), old.ToString());
			}
			File.WriteAllText(h.PathOf("HitBridgeConfig"), new JObject { ["LayoutVersion"] = version }.ToString());
			File.WriteAllText(h.PathOf("ModesConfig"), "{\"BlastZonesKONormalEnemies\":true}");
			var original = Snapshot(dir);
			h.Boot(AllPages);
			Check(SameFiles(original, Snapshot(dir)), "answers: loading never writes originals v" + version);
			Check(!h.Get<HitBridgeConfig>().ShowAutoAimMarker, "answers: marker imported even from v1");
			Check(h.Get<HitBridgeConfig>().BlastZonesKONormalEnemies == (version == 0), "answers: v1 default not resurrected");
			Check(h.Get<MeleeAudioConfig>().Volume == 0.35f, "answers: sound volume imported");
			Check(!h.Get<CssConfig>().MinimalPlayerIndicators, "answers: minimal indicators default off");
			foreach (var kv in expected) Check(h.State(typeof(AssetsConfig)).Value<string>(kv.Key) == kv.Value, "answers: import " + kv.Key);
			// Save every donor BEFORE the recipient, then boot again: no key may be lost.
			foreach (var c in h.Configs.Where(c => c is not AssetsConfig)) h.Save(c);
			h.Boot(AllPages);
			foreach (var kv in expected) Check(h.State(typeof(AssetsConfig)).Value<string>(kv.Key) == kv.Value, "answers: donor-first " + kv.Key);
			h.LoadAll();
			h.SaveAllPages();
			h.Boot(AllPages);
			foreach (var kv in expected) Check(h.State(typeof(AssetsConfig)).Value<string>(kv.Key) == kv.Value, "answers: roundtrip " + kv.Key);
			h.Edit<AssetsConfig>(c => c.ModelsDir = "E:/new-models");
			h.Boot(AllPages);
			Check(h.Get<AssetsConfig>().ModelsDir == "E:/new-models", "answers: explicit destination wins");
			var pending = (AssetsConfig)h.Pending(h.Get<AssetsConfig>());
			JsonConvert.PopulateObject("{}", pending, ConfigHost.Settings);
			h.SaveChanges(h.Get<AssetsConfig>(), pending);
			h.Edit<AimConfig>(c => c.ShowAutoAimMarker = true);
			h.Edit<CssConfig>(c => c.Volume = 1f);
			h.Boot(AllPages);
			Check(h.Get<AssetsConfig>().ModelsDir == EngineConfig.DefaultModelsDir, "answers: restored asset default stays default");
			Check(h.Get<HitBridgeConfig>().ShowAutoAimMarker, "answers: restored marker default stays default");
			Check(h.Get<CssConfig>().Volume == 1f, "answers: restored volume default stays default");
		}
	}

	static void MarkerMigration()
	{
		foreach (bool reverse in new[] { false, true })
		foreach (var sample in new[] {
			("engine", "{}", false),
			("bridge-false", "{ 'ShowAutoAimMarker': false }", false),
			("bridge-true", "{ 'ShowAutoAimMarker': true }", true),
			("bridge-default", "{ 'LayoutVersion': 2 }", true),
			("bridge-saved-false", "{ 'LayoutVersion': 2, 'ShowAutoAimMarker': false }", false) })
		{
			string dir = Fresh("marker-" + sample.Item1 + reverse);
			Write(dir, "EngineConfig", "{ 'ShowAutoAimMarker': false }");
			Write(dir, "HitBridgeConfig", sample.Item2);
			var original = Snapshot(dir);
			var pages = reverse ? AllPages.Reverse().ToArray() : AllPages;
			var h = new ConfigHost(dir); h.Boot(pages);
			Check(h.Get<AimConfig>().ShowAutoAimMarker == sample.Item3, "marker source " + sample.Item1 + reverse);
			Check(SameFiles(original, Snapshot(dir)), "marker import never writes donors");
			h.SavePage<HitBridgeConfig>(); h.SavePage<EngineConfig>();
			h.Boot(pages);
			Check(h.Get<AimConfig>().ShowAutoAimMarker == sample.Item3, "marker donor-first " + sample.Item1 + reverse);
			h.SaveAllPages(); h.Boot(pages);
			Check(h.Get<AimConfig>().ShowAutoAimMarker == sample.Item3, "marker roundtrip " + sample.Item1 + reverse);
			h.Edit<AimConfig>(a => a.ShowAutoAimMarker = !sample.Item3);
			h.Boot(pages);
			Check(h.Get<AimConfig>().ShowAutoAimMarker == !sample.Item3, "marker saved Aim wins " + sample.Item1 + reverse);
		}
	}

	static void AimPage()
	{
		string dir = Fresh("aim-page");
		Write(dir, "EngineConfig", "{ 'LayoutVersion': 1, 'ShowAutoAimMarker': false, 'AutoAimToggleButton': 32, 'AutoAimLeftButton': 64, 'AutoAimRightButton': 128, 'FutureAimKey': 77 }");
		Write(dir, "HitBridgeConfig", "{ 'LayoutVersion': 1, 'TurnTowardTargetWhenFiring': false }");
		var before = Snapshot(dir);
		var h = new ConfigHost(dir); h.Boot(AllPages);
		void Values(ConfigHost host, string label)
		{
			var a = host.Get<AimConfig>();
			Check(!a.TurnTowardTargetWhenFiring && !a.ShowAutoAimMarker && (int)a.AutoAimToggleButton == 32
				&& (int)a.AutoAimLeftButton == 64 && (int)a.AutoAimRightButton == 128, label + ": all five aim values preserved");
			Check(!host.Get<EngineConfig>().ShowAutoAimMarker && !host.Get<HitBridgeConfig>().TurnTowardTargetWhenFiring, label + ": runtime accessors use Aim");
		}
		Values(h, "first import from stamped legacy pages");
		Check(SameFiles(before, Snapshot(dir)), "aim import is read-only");
		h.LoadAll(); Values(h, "LoadAll before save");
		h.SavePage<EngineConfig>(); h.SavePage<HitBridgeConfig>();
		Check(h.File_("EngineConfig").Value<int>("FutureAimKey") == 77 && h.File_("EngineConfig").Value<bool>("ShowAutoAimMarker") == false,
			"saving old page first preserves moved and unknown keys");
		var next = new ConfigHost(dir); next.Boot(AllPages); Values(next, "restart after old pages saved first");
		next.SaveAllPages();
		var saved = new ConfigHost(dir); saved.Boot(AllPages); Values(saved, "round trip");
		Check(saved.File_("AimConfig").Value<int>("LayoutVersion") == ConfigLegacyImport.Layout, "Aim saves its own layout stamp");
		saved.Edit<AimConfig>(a => { a.ShowAutoAimMarker = true; a.TurnTowardTargetWhenFiring = true; });
		var changed = new ConfigHost(dir); changed.Boot(AllPages);
		Check(changed.Get<AimConfig>().ShowAutoAimMarker && changed.Get<AimConfig>().TurnTowardTargetWhenFiring, "saved defaults win over stale legacy false values");
		var pending = (AimConfig)changed.Pending(changed.Get<AimConfig>());
		JsonConvert.PopulateObject("{}", pending, ConfigHost.Settings);
		changed.SaveChanges(changed.Get<AimConfig>(), pending);
		var reset = new ConfigHost(dir); reset.Boot(AllPages);
		Check(reset.Get<AimConfig>().AutoAimToggleButton == MeleeTerraria.Common.Input.GamepadButtons.DPadDown
			&& reset.Get<AimConfig>().AutoAimLeftButton == MeleeTerraria.Common.Input.GamepadButtons.DPadLeft
			&& reset.Get<AimConfig>().AutoAimRightButton == MeleeTerraria.Common.Input.GamepadButtons.DPadRight, "restore defaults survives restart without reimport");
		string explicitDir = Fresh("aim-explicit");
		Write(explicitDir, "EngineConfig", "{ 'ShowAutoAimMarker': false }");
		Write(explicitDir, "AimConfig", "{ 'ShowAutoAimMarker': true, 'FutureAimKey': 42 }");
		var explicitHost = new ConfigHost(explicitDir); explicitHost.Boot(AllPages); explicitHost.SavePage<AimConfig>();
		Check(explicitHost.Get<AimConfig>().ShowAutoAimMarker && explicitHost.File_("AimConfig").Value<int>("FutureAimKey") == 42,
			"explicit unstamped destination wins and unknown destination keys survive");
		Check(string.Join(",", ConfigHost.Visible(typeof(AimConfig)).Select(v => v.Name)) == string.Join(",", AimConfig.MovedKeys), "Aim lists exactly the five moved keys");
	}

	/// <summary>g74: the G / Select button lives on General - Controls. A saved Fast anchor is kept. The default is Open main menu.</summary>
	static void AnchorButtonPage()
	{
		string fresh = Fresh("anchor-fresh");
		var f = new ConfigHost(fresh);
		f.Boot(AllPages);
		Check(f.Get<ControlsConfig>().MainMenuButton == MainMenuButtonDefaults.Default && f.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu, "no save: the reader uses General - Controls and the default is Open main menu");
		Check(ConfigHost.Visible(typeof(ControlsConfig)).Any(v => v.Name == nameof(ControlsConfig.MainMenuButton)) && !ConfigHost.Visible(typeof(CssConfig)).Any(v => v.Name == "MainMenuButton"), "the button is listed on General - Controls and not on Character Select Screen");

		string dir = Fresh("anchor-move");
		Write(dir, "CssConfig", "{ 'MainMenuButton': 0, 'MenuMusic': false }");
		var before = Snapshot(dir);
		var h = new ConfigHost(dir);
		h.Boot(AllPages);
		Check(h.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.FastAnchor, "a saved Fast anchor moves onto General - Controls");
		Check(!h.Get<CssConfig>().MenuMusic, "the character select page keeps its own values");
		Check(SameFiles(before, Snapshot(dir)), "the move reads the old file and writes nothing");
		h.SavePage<CssConfig>();
		Check(h.File_("CssConfig").Value<int>("MainMenuButton") == 0, "saving Character Select Screen first still holds the saved Fast anchor");
		h.SavePage<ControlsConfig>();
		JObject saved = h.File_("ControlsConfig");
		Check(saved.Value<int>(ConfigLegacyImport.LayoutKey) == ControlsConfig.ButtonLayout && saved.Value<int>("MainMenuButton") == 0, "General - Controls saves Fast anchor and layout 2");
		JObject old = h.File_("CssConfig");
		old["MainMenuButton"] = 1;
		File.WriteAllText(h.PathOf("CssConfig"), old.ToString());
		var h2 = new ConfigHost(dir);
		h2.Boot(AllPages);
		Check(h2.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.FastAnchor, "after General - Controls is saved, the old file is not read again");

		string mid = Fresh("anchor-layout1");
		Write(mid, "ControlsConfig", "{ 'LayoutVersion': 1, 'ControllerLayout': 3 }");
		Write(mid, "CssConfig", "{ 'MainMenuButton': 0 }");
		var m = new ConfigHost(mid);
		m.Boot(AllPages);
		Check(m.Get<ControlsConfig>().ControllerLayout == ControllerPreset.Xbox && m.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.FastAnchor, "a controls page saved before the button still keeps a saved Fast anchor");

		string win = Fresh("anchor-explicit");
		Write(win, "CssConfig", "{ 'MainMenuButton': 0 }");
		Write(win, "ControlsConfig", "{ 'MainMenuButton': 1 }");
		var w = new ConfigHost(win);
		w.Boot(AllPages);
		Check(w.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu, "an explicit Open main menu on General - Controls wins over the old page");

		string bad = Fresh("anchor-bad");
		Write(bad, "CssConfig", "{ 'MainMenuButton': 'maybe', 'MenuMusic': false }");
		var b = new ConfigHost(bad);
		b.Boot(AllPages);
		Check(b.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu && !b.Get<CssConfig>().MenuMusic, "a saved button of the wrong type does not throw: Open main menu stays");

		string junk = Fresh("anchor-junk");
		Write(junk, "CssConfig", "{ this is not json");
		var j = new ConfigHost(junk);
		j.Boot(typeof(ControlsConfig), typeof(CssConfig));
		Check(j.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu, "a damaged Character Select Screen file does not throw: Open main menu stays");

		string back = Fresh("anchor-restore");
		Write(back, "CssConfig", "{ 'MainMenuButton': 0 }");
		var r = new ConfigHost(back);
		r.Boot(AllPages);
		Check(r.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.FastAnchor, "restore setup: the saved Fast anchor is loaded");
		r.RestoreDefaults<ControlsConfig>();
		var r2 = new ConfigHost(back);
		r2.Boot(AllPages);
		Check(r2.Get<ControlsConfig>().MainMenuButton == MainMenuButtonBehavior.MainMenu, "restore defaults on General - Controls returns to Open main menu and does not reimport");
	}

	/// <summary>g76: Enable keyboard controls for Melee fighter lives on General - Controls and defaults off.</summary>
	static void KeyboardFighterPage()
	{
		Check(new ControlsConfig().KeyboardMeleeFighter == false, "the field starts off");

		string fresh = Fresh("kb-fighter-fresh");
		var f = new ConfigHost(fresh);
		f.Boot(AllPages);
		Check(!f.Get<ControlsConfig>().KeyboardMeleeFighter, "no save: keyboard fighter controls load off");
		Check(!KeyboardFighter.Enabled, "no save: the page publishes off");
		var rows = ConfigHost.Visible(typeof(ControlsConfig)).Select(v => v.Name).ToList();
		Check(rows.Count == 3 && rows[0] == "ControllerLayout" && rows[1] == "MainMenuButton" && rows[2] == nameof(ControlsConfig.KeyboardMeleeFighter), "the switch is the third row on General - Controls");
		f.SavePage<ControlsConfig>();
		Check(f.File_("ControlsConfig")["KeyboardMeleeFighter"] == null, "off is the default, so a fresh save omits the key");

		f.Edit<ControlsConfig>(c => c.KeyboardMeleeFighter = true);
		Check(f.Get<ControlsConfig>().KeyboardMeleeFighter && KeyboardFighter.Enabled, "turning it on publishes on");
		Check(f.File_("ControlsConfig").Value<bool>("KeyboardMeleeFighter"), "on is written");
		var again = new ConfigHost(fresh);
		again.Boot(AllPages);
		Check(again.Get<ControlsConfig>().KeyboardMeleeFighter && KeyboardFighter.Enabled, "a saved on loads and publishes on");

		string old = Fresh("kb-fighter-old");
		Write(old, "ControlsConfig", "{ 'ControllerLayout': 3 }");
		var o = new ConfigHost(old);
		o.Boot(AllPages);
		Check(!o.Get<ControlsConfig>().KeyboardMeleeFighter && o.Get<ControlsConfig>().ControllerLayout == ControllerPreset.Xbox, "a save from before this option loads off and keeps the layout");
		o.Edit<ControlsConfig>(c => c.KeyboardMeleeFighter = true);
		o.RestoreDefaults<ControlsConfig>();
		var back = new ConfigHost(old);
		back.Boot(AllPages);
		Check(!back.Get<ControlsConfig>().KeyboardMeleeFighter && back.Get<ControlsConfig>().ControllerLayout == ControllerPreset.NintendoSwitch, "restore defaults turns the switch off and returns Nintendo");

		string loc = Path.Combine(ModDir(), "Localization", "en-US_Mods.MeleeTerraria.Configs.ControlsConfig.hjson");
		var page = (Hjson.JsonObject)Hjson.HjsonValue.Load(loc);
		var entry = page.ContainsKey("KeyboardMeleeFighter") ? page["KeyboardMeleeFighter"] as Hjson.JsonObject : null;
		string label = entry != null && entry.ContainsKey("Label") ? entry["Label"].ToString().Trim() : "";
		if (label.Length >= 2 && label[0] == '"' && label[label.Length - 1] == '"')
			label = label.Substring(1, label.Length - 2);
		Check(label == "Enable keyboard controls for Melee fighter", "the label is Enable keyboard controls for Melee fighter");
	}

	/// <summary>g58: ControllerLayout moves to General - Controls, the custom map stays, and the two names are one field.</summary>
	static void ControllerLayoutPage()
	{
		string dir = Fresh("layout-move");
		Write(dir, "EngineConfig", "{ 'ControllerLayout': 'Custom', 'CustomXboxA': 'Y', 'CustomBack': 'A', 'PixelScale': 2 }");
		var h = new ConfigHost(dir);
		h.Boot(AllPages);
		var controls = h.Get<ControlsConfig>();
		var eng = h.Get<EngineConfig>();
		Check(controls.ControllerLayout == ControllerPreset.Custom, "saved Custom layout moves onto General - Controls");
		Check(eng.ControllerLayout == ControllerPreset.Custom, "EngineConfig.ControllerLayout reads that same field");
		Check(eng.CustomXboxA == GameCubeButton.Y && eng.CustomBack == GameCubeButton.A && eng.PixelScale == 2, "the custom map stays on Engine Config");
		eng.ControllerLayout = ControllerPreset.Xbox;
		Check(controls.ControllerLayout == ControllerPreset.Xbox && eng.ControllerLayout == ControllerPreset.Xbox, "writing either side writes the one field");
		h.SavePage<ControlsConfig>();
		JObject saved = h.File_("ControlsConfig");
		Check(saved.Value<int>(ConfigLegacyImport.LayoutKey) == ControlsConfig.ButtonLayout, "controls page saves layout 2");
		JToken layout = saved["ControllerLayout"];
		Check(layout != null && layout.Type == JTokenType.Integer && (int)layout == (int)ControllerPreset.Xbox && (int)ControllerPreset.Custom == 2 && (int)ControllerPreset.Xbox == 3, "xbox is saved as 3, and Custom stays 2");
		h.SavePage<EngineConfig>();
		JObject engineFile = h.File_("EngineConfig");
		JToken customA = engineFile["CustomXboxA"];
		Check(customA != null && (customA.Type == JTokenType.Integer ? (int)customA == (int)GameCubeButton.Y : (string)customA == "Y"), "custom A is still in the engine file");
		Check(engineFile["ControllerLayout"] != null, "the old file still holds ControllerLayout, so saving Engine Config cannot drop it");
		engineFile["ControllerLayout"] = "NintendoSwitch";
		File.WriteAllText(h.PathOf("EngineConfig"), engineFile.ToString());
		var h2 = new ConfigHost(dir);
		h2.Boot(AllPages);
		Check(h2.Get<ControlsConfig>().ControllerLayout == ControllerPreset.Xbox, "after the controls page is saved, the old file is not read again");
		Check(h2.Get<EngineConfig>().CustomBack == GameCubeButton.A, "custom Back survives the restart");
		h2.RestoreDefaults<ControlsConfig>();
		var h3 = new ConfigHost(dir);
		h3.Boot(AllPages);
		Check(h3.Get<ControlsConfig>().ControllerLayout == ControllerPreset.NintendoSwitch && h3.Get<EngineConfig>().ControllerLayout == ControllerPreset.NintendoSwitch, "restore defaults returns to Nintendo and does not reimport");
		Check(h3.Get<EngineConfig>().CustomXboxA == GameCubeButton.Y, "restore defaults does not clear the custom map");

		string nums = Fresh("layout-number");
		Write(nums, "EngineConfig", "{ 'ControllerLayout': 2, 'CustomXboxB': 5 }");
		var n = new ConfigHost(nums);
		n.Boot(AllPages);
		Check(n.Get<ControlsConfig>().ControllerLayout == ControllerPreset.Custom && n.Get<EngineConfig>().CustomXboxB == GameCubeButton.Z, "integer 2 is still Custom, and the custom map fields come with it");

		string win = Fresh("layout-explicit");
		Write(win, "EngineConfig", "{ 'ControllerLayout': 'NintendoSwitch' }");
		Write(win, "ControlsConfig", "{ 'ControllerLayout': 'Xbox' }");
		var w = new ConfigHost(win);
		w.Boot(AllPages);
		Check(w.Get<ControlsConfig>().ControllerLayout == ControllerPreset.Xbox && w.Get<EngineConfig>().ControllerLayout == ControllerPreset.Xbox, "an explicit controls value wins over the old engine file");

		string bad = Fresh("layout-bad");
		Write(bad, "EngineConfig", "{ 'ControllerLayout': 'maybe', 'CustomXboxA': 'Y' }");
		var b = new ConfigHost(bad);
		b.Boot(AllPages);
		Check(b.Get<ControlsConfig>().ControllerLayout == ControllerPreset.NintendoSwitch && b.Get<EngineConfig>().CustomXboxA == GameCubeButton.Y, "a bad layout name stays Nintendo and keeps the custom map");

		string fresh = Fresh("layout-fresh");
		var f = new ConfigHost(fresh);
		f.Boot(AllPages);
		Check(f.Get<ControlsConfig>().ControllerLayout == ControllerPreset.NintendoSwitch && f.Get<EngineConfig>().ControllerLayout == ControllerPreset.NintendoSwitch, "no save: Nintendo on both sides");
		f.SavePage<ControlsConfig>();
		JObject blank = f.File_("ControlsConfig");
		Check(blank.Value<int>(ConfigLegacyImport.LayoutKey) == ControlsConfig.ButtonLayout && blank["ControllerLayout"] == null && blank["MainMenuButton"] == null && blank["KeyboardMeleeFighter"] == null, "Nintendo, Open main menu and keyboard fighter controls off are the defaults, so the file stores the stamp and not the values");
	}

	static void Layout()
	{
		var OldKeys = new Dictionary<string, string[]>
		{
			["HitBridgeConfig"] = "EnableHitBridge LogHits FighterToNpcDamageScale FighterToBossDamageScale FighterToBossPartDamageScale ExpertOutgoingDamageScale MasterOutgoingDamageScale ExpertIncomingDamageScale MasterIncomingDamageScale ReferenceMoveDamage NormalEnemyHits LargeEnemyHits BossEnemyHits NpcKnockbackScale NpcReferencePercent NpcWeightScale NpcBossKnockbackScale NpcHitstunScale BossKnockback EnableContactFeedback CurveMaxPercent CurveTau CurveMinPercent NpcHitInvulnerabilityFrames IncomingAngle IncomingKnockbackGrowth IncomingBaseKnockback EnableProjectileFlinchless EnableKnockbackWhenSmashMode NormalEnemyKnockback BossKnockbackReaction MinibossKnockback ProjectileKnockback WeakProjectileMaxDamage WeakProjectileMaxSize StrongProjectileMinKnockback WeakProjectileTypes StrongProjectileTypes LightIncomingNpcTypes NormalIncomingNpcTypes SpikeWindowFrames LavaAsHit".Split(' '),
			["ModesConfig"] = "PercentKO PercentKOThreshold StaminaHp Stocks TimeLimitSeconds AnchorKeyFallback BlastZonesKONormalEnemies FastMeleeAnchor".Split(' '),
			["CssConfig"] = "ShowSelectScreenOnWorldEntry MenuMusic MenuMusicVolume MatchStartCountdown ConvertedFilesFolder MenuSongFile SmashMusicInFights SmashFightSong TerrariaFightSong FightMusicVolume".Split(' '),
			["CameraConfig"] = "UseMeleeCamera UseNativeBossCamera ExplorationCamera SmoothScrolling Aspect FollowBossWithAnchor CameraLimitKO".Split(' '),
			["EngineConfig"] = "UseMeleeEngine EngineDllPath MeleeFilesDir ModelsDir PixelScale Lighting MinBrightness DirectControllerInput LogControllerInput ControllerLayout CustomXboxA CustomXboxB CustomXboxX CustomXboxY CustomLeftBumper CustomRightBumper CustomLeftTriggerFull CustomRightTriggerFull CustomLeftStickClick CustomRightStickClick CustomBack CustomStart ShowAutoAimMarker AutoAimToggleButton AutoAimLeftButton AutoAimRightButton AutoWidescreen16x9 ProjectileLights BombExplosionDust BombVanillaExplosionSound ProjectileLightScale HeartDropDenominator EnemyElementalProcs".Split(' '),
			["ExtraFighterTargetConfig"] = new[] { "ExperimentalExtraFighterTargeting" },
			["HudConfig"] = "ShowMeleeHud PanelPlacement ConvertedHudFolder".Split(' '),
			["ResultsConfig"] = "ConvertedResultsFolder VictoryFanfare FanfareVolume".Split(' '),
			["MeleeAudioConfig"] = "PlayMeleeSounds AudioRoot Volume".Split(' '),
			["TerrasmashConfig"] = "StageSelectFolder CreateFinalDestinationByDefault".Split(' '),
		};
		// keys that did not exist before U04 (g11's three, u07's one, d2b's two, r21's turn, d2c's four, d2d's three, ans-ui's indicator): new, on General pages, never installed, nothing to take over
		var AddedKeys = new[] { ("CssConfig", "MinimalPlayerIndicators"), ("HitBridgeConfig", "AnyTerrariaDamageGrantsInvulnerability"), ("HitBridgeConfig", "ShieldBlocksTerrariaDamage"), ("HitBridgeConfig", "FastEnemiesHurtOnContact"), ("CheatsConfig", "InfiniteAirJumps"),
			("HitBridgeConfig", "EnableNpcGrabs"), ("HitBridgeConfig", "EnableNpcBodyBlock"), ("AimConfig", "TurnTowardTargetWhenFiring"),
			("HitBridgeConfig", "EnableKirbySwallow"), ("HitBridgeConfig", "EnableKirbyCopies"), ("HitBridgeConfig", "EnableYoshiSwallow"), ("HitBridgeConfig", "EnableDkBury"),
			("HitBridgeConfig", "EnableReflectors"), ("HitBridgeConfig", "EnableAbsorbers"), ("HitBridgeConfig", "EnableCounters"),
			("ModesConfig", "BossRushLifeTolerancePercent"),   // ans-bossrush (Boss Rush v2.1): the life tolerance of the coin in a mixed run
			("HitBridgeConfig", "NormalizeBossDamage"),   // boss-damage-norm: the per-boss factor on the boss and part scales
			("HitBridgeConfig", "BossRushLifePerExtraPlayer"),   // boss-damage-norm round 4: Boss Rush's boss life per extra fighter
			("TerrasmashConfig", "BigBattlefieldByDefault"),   // big-battlefield: the stage select starts on Big Battlefield
			("HitBridgeConfig", "LunarPillarToughness"),   // g20-pillars-x3: Lunar pillar damage divisor (default 3, 1 = today's damage)
			("HitBridgeConfig", "FullMeleeKnockbackWithAnchor"),   // g84: on by default; a saved EnableKnockbackWhenSmashMode is not copied
			("ControlsConfig", "MainMenuButton"),   // g74: G / Select button, moved off Character Select Screen; default Open main menu
			("ControlsConfig", "KeyboardMeleeFighter") };   // g76: keyboard fighter controls, default off
		// where each page's keys are now (a fresh instance: no extension data); the layout stamp is not an option
		var newKeys = new Dictionary<string, HashSet<string>>();
		foreach (Type t in AllPages)
		{
			var inst = (ModConfig)Activator.CreateInstance(t);
			var keys = JObject.FromObject(inst, JsonSerializer.Create(new JsonSerializerSettings { DefaultValueHandling = DefaultValueHandling.Include })).Properties().Select(p => p.Name).ToHashSet();
			keys.Remove(ConfigLegacyImport.LayoutKey);
			newKeys[t.Name] = keys;
		}
		var expectedHome = new Dictionary<string, string>();
		int retired = 0;
		foreach (var kv in OldKeys)
			foreach (string key in kv.Value)
			{
				// g57: a saved true was the old default, so the bool is not a member any more. MainMenuButton replaces it.
				// g75b: EnableKnockbackWhenSmashMode defaulted to true. FullMeleeKnockbackWithAnchor replaces it and does not copy the saved value.
				if (key == "FastMeleeAnchor" || key == "EnableKnockbackWhenSmashMode")
				{
					retired++;
					Check(!newKeys.Values.Any(set => set.Contains(key)), "key conservation: " + key + " is retired");
					continue;
				}
				string home = kv.Key;
				if (AssetsConfig.MovedKeys.Any(m => m.From == kv.Key && m.Keys.Contains(key))) home = "AssetsConfig";
				if (kv.Key == "MeleeAudioConfig" && key == "Volume") home = "CssConfig";
				if (AimConfig.MovedKeys.Contains(key)) home = "AimConfig";
				if (ControlsConfig.MovedKeys.Any(m => m.Keys.Contains(key))) home = "ControlsConfig";
				if (kv.Key == "HitBridgeConfig" && HitBridgeAdvancedConfig.MovedKeys.Contains(key)) home = "HitBridgeAdvancedConfig";
				if (key == "BlastZonesKONormalEnemies") home = "HitBridgeConfig";
				if (kv.Key == "ExtraFighterTargetConfig") home = "HitBridgeConfig";
				expectedHome[kv.Key + "." + key] = home;
				Check(newKeys[home].Contains(key), $"key conservation: {kv.Key}.{key} is saved by {home}");
			}
		foreach (var (page, key) in AddedKeys)
			Check(newKeys[page].Contains(key), $"new option {key} is saved by {page}");
		int oldTotal = OldKeys.Values.Sum(v => v.Length);
		int newTotal = newKeys.Values.Sum(v => v.Count);
		Check(newTotal == oldTotal - retired + AddedKeys.Length, $"key conservation: {oldTotal} old keys - {retired} retired + {AddedKeys.Length} new options = {newTotal} saved keys now (none dropped, none unexplained)");
		Check(!newKeys["HitBridgeConfig"].Overlaps(newKeys["HitBridgeAdvancedConfig"]), "no option is saved by both Hit Bridge pages");
		Check(newKeys["ModesConfig"].SetEquals("PercentKO PercentKOThreshold StaminaHp Stocks TimeLimitSeconds AnchorKeyFallback BossRushLifeTolerancePercent".Split(' ')), "Damage Modes keeps its six options plus Boss Rush's life tolerance");
		Check(newKeys["EngineConfig"].SetEquals(OldKeys["EngineConfig"].Except(new[] { "EngineDllPath", "MeleeFilesDir", "ModelsDir", "ShowAutoAimMarker", "AutoAimToggleButton", "AutoAimLeftButton", "AutoAimRightButton", "ControllerLayout" })), "Engine Config is complete: all " + OldKeys["EngineConfig"].Length + " options");
		Check(!newKeys["EngineConfig"].Contains("ControllerLayout") && newKeys["ControlsConfig"].SetEquals(new[] { "ControllerLayout", "MainMenuButton", "KeyboardMeleeFighter" }), "General - Controls saves the controller layout, the G / Select button and the keyboard fighter switch");
		Check(!newKeys["CssConfig"].Contains("InfiniteAirJumps") && newKeys["CheatsConfig"].SetEquals(new[] { "InfiniteAirJumps" }), "infinite air jumps is saved only by General - Cheats");
		foreach (string unchanged in new[] { "CameraConfig" })
			Check(newKeys[unchanged].SetEquals(OldKeys[unchanged]), unchanged + " keys unchanged");

		// the Mod Configuration screen lists exactly these members, in this order, under these headers
		List<(string Name, string Header)> vis(Type t) => ConfigHost.Visible(t);
		string order(Type t) => string.Join(",", vis(t).Select(v => v.Name));
		string headers(Type t) => string.Join(",", vis(t).Where(v => v.Header != null).Select(v => v.Header + "@" + v.Name));
		Check(order(typeof(HitBridgeConfig)) == "EnableHitBridge,BlastZonesKONormalEnemies,ExperimentalExtraFighterTargeting,FighterToNpcDamageScale,FighterToBossDamageScale,FighterToBossPartDamageScale,LunarPillarToughness,NormalizeBossDamage,BossRushLifePerExtraPlayer,NpcKnockbackScale,EnableNpcGrabs,EnableNpcBodyBlock,EnableKirbySwallow,EnableKirbyCopies,EnableYoshiSwallow,EnableDkBury,ExpertOutgoingDamageScale,MasterOutgoingDamageScale,ExpertIncomingDamageScale,MasterIncomingDamageScale,EnableProjectileFlinchless,FullMeleeKnockbackWithAnchor,NormalEnemyKnockback,BossKnockbackReaction,MinibossKnockback,ProjectileKnockback,AnyTerrariaDamageGrantsInvulnerability,ShieldBlocksTerrariaDamage,FastEnemiesHurtOnContact,EnableReflectors,EnableAbsorbers,EnableCounters",
			"General - Hit Bridge lists: " + order(typeof(HitBridgeConfig)));
		Check(headers(typeof(HitBridgeConfig)) == "General@EnableHitBridge,MeleeHitsTerraria@FighterToNpcDamageScale,ExpertMaster@ExpertOutgoingDamageScale,ProjectileFlinch@EnableProjectileFlinchless", "General - Hit Bridge headers: " + headers(typeof(HitBridgeConfig)));
		Check(vis(typeof(HitBridgeAdvancedConfig)).Count == 24 && !order(typeof(HitBridgeAdvancedConfig)).Contains("LogHits") && !order(typeof(HitBridgeAdvancedConfig)).Contains("WeakProjectileMaxDamage")
			&& !order(typeof(HitBridgeAdvancedConfig)).Contains("StrongProjectileMinKnockback") && !order(typeof(HitBridgeAdvancedConfig)).Contains("MovedKeys"), "Advanced - Hit Bridge lists 24 options and hides the three with no gameplay effect: " + order(typeof(HitBridgeAdvancedConfig)));
		Check(vis(typeof(HitBridgeAdvancedConfig)).Select(v => v.Name).Intersect(vis(typeof(HitBridgeConfig)).Select(v => v.Name)).Count() == 0, "no option is listed on both Hit Bridge pages (the accessors are not options)");
		Check(order(typeof(CssConfig)) == "ShowSelectScreenOnWorldEntry,MenuMusic,MenuMusicVolume,MatchStartCountdown,SmashMusicInFights,SmashFightSong,TerrariaFightSong,FightMusicVolume,Volume,MinimalPlayerIndicators", "General - Character Select Screen lists: " + order(typeof(CssConfig)));
		Check(headers(typeof(CssConfig)) == "FightMusic@SmashMusicInFights", "Character Select Screen headers: " + headers(typeof(CssConfig)));
		Check(order(typeof(CheatsConfig)) == "InfiniteAirJumps", "General - Cheats lists Infinite Air Jumps only: " + order(typeof(CheatsConfig)));
		Check(order(typeof(ModesConfig)) == "PercentKO,PercentKOThreshold,StaminaHp,Stocks,TimeLimitSeconds,AnchorKeyFallback,BossRushLifeTolerancePercent", "Advanced - Damage Modes lists: " + order(typeof(ModesConfig)));
		Check(vis(typeof(EngineConfig)).Count == 25, "Advanced - Engine Config lists its 25 remaining options (ControllerLayout moved to General - Controls; RenderMode stays retired): " + vis(typeof(EngineConfig)).Count);
		Check(order(typeof(ControlsConfig)) == "ControllerLayout,MainMenuButton,KeyboardMeleeFighter", "General - Controls lists the layout, the G / Select button and the keyboard fighter switch: " + order(typeof(ControlsConfig)));
		Check(vis(typeof(CameraConfig)).Count == 7, "General - Camera lists its 7 options");

	}

	/// <summary>Labels exist for what the screen lists, headers have text, and the page names sort General first (the real Hjson reader).</summary>
	// -------- hotfix-bossrush items 2 and 3 (2026-10-15): the new defaults and whether they reach a saved config

	/// <summary>A page as the builds before this hotfix declared the two options (the old defaults), saved with tModLoader's settings.</summary>
	sealed class OldDefaultsPage
	{
		[System.ComponentModel.DefaultValue(1f)] public float FighterToBossDamageScale = 1f;
		[System.ComponentModel.DefaultValue("")] public string SmashFightSong = "";
	}

	static void HotfixDefaults()
	{
		// 1. no file at all: the new defaults
		string dir = Fresh("hotfix-defaults");
		var h = new ConfigHost(dir); h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig), typeof(CssConfig));
		Check(h.Get<HitBridgeConfig>().FighterToBossDamageScale == 3f && h.Get<HitBridgeConfig>().FighterToBossPartDamageScale == 2f, "hotfix item 2: Damage To Bosses And Minibosses is 3 by default (boss parts keep 2)");
		Check(h.Get<CssConfig>().SmashFightSong == "sp_end.hps" && h.Get<CssConfig>().SmashFightSong == CssConfig.DefaultSmashFightSong, "hotfix item 3: the Smash fight song is Final Destination (sp_end.hps) by default");
		// 2. a page saved by the old build at its old defaults: tModLoader's IgnoreAndPopulate never writes a default, so the file has no key and the new default loads
		string oldAtDefaults = JsonConvert.SerializeObject(new OldDefaultsPage(), ConfigHost.Settings);
		Check(!oldAtDefaults.Contains("FighterToBossDamageScale") && !oldAtDefaults.Contains("SmashFightSong"), "hotfix: a page saved at the OLD defaults (1 and Random) holds neither key (IgnoreAndPopulate): " + oldAtDefaults.Replace("\n", " "));
		dir = Fresh("hotfix-old-defaults");
		Write(dir, "HitBridgeConfig", "{ 'NpcKnockbackScale': 3.0 }");   // the user's own file of 2026-10-15
		Write(dir, "CssConfig", oldAtDefaults);
		h = new ConfigHost(dir); h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig), typeof(CssConfig));
		Check(h.Get<HitBridgeConfig>().FighterToBossDamageScale == 3f && h.Get<HitBridgeConfig>().NpcKnockbackScale == 3f, "hotfix item 2: the user's saved page (no boss key) loads x3 and keeps his Enemy Knockback 3: no migration needed");
		Check(h.Get<CssConfig>().SmashFightSong == "sp_end.hps", "hotfix item 3: a page saved with the old default song (Random, never written) loads Final Destination");
		// 3. a value the player picked under the old build is kept (it is a key in the file)
		dir = Fresh("hotfix-picked");
		Write(dir, "HitBridgeConfig", JsonConvert.SerializeObject(new OldDefaultsPage { FighterToBossDamageScale = 2.5f }, ConfigHost.Settings));
		Write(dir, "CssConfig", JsonConvert.SerializeObject(new OldDefaultsPage { SmashFightSong = "izumi.hps" }, ConfigHost.Settings));
		h = new ConfigHost(dir); h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig), typeof(CssConfig));
		Check(h.Get<HitBridgeConfig>().FighterToBossDamageScale == 2.5f && h.Get<CssConfig>().SmashFightSong == "izumi.hps", "hotfix: a boss scale (2.5) and a song (Fountain of Dreams) the player picked stay theirs");
		// 4. after the hotfix: the defaults are not written, a choice of 1 or Random now is written and kept
		h.Edit<HitBridgeConfig>(c => c.FighterToBossDamageScale = 3f);
		h.Edit<CssConfig>(c => c.SmashFightSong = "sp_end.hps");
		JObject hb = h.File_("HitBridgeConfig"), css = h.File_("CssConfig");
		Check(hb != null && hb["FighterToBossDamageScale"] == null && css != null && css["SmashFightSong"] == null, "hotfix: saved at the new defaults (3, Final Destination), the files hold neither key");
		h.Edit<HitBridgeConfig>(c => c.FighterToBossDamageScale = 1f);
		h.Edit<CssConfig>(c => c.SmashFightSong = "");
		hb = h.File_("HitBridgeConfig"); css = h.File_("CssConfig");
		Check(hb["FighterToBossDamageScale"] != null && (float)hb["FighterToBossDamageScale"] == 1f && css["SmashFightSong"] != null && (string)css["SmashFightSong"] == "", "hotfix: x1 and Random chosen now are written (no longer the defaults)");
		h = new ConfigHost(dir); h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig), typeof(CssConfig));
		Check(h.Get<HitBridgeConfig>().FighterToBossDamageScale == 1f && h.Get<CssConfig>().SmashFightSong == "", "hotfix: and they load back as chosen (x1, Random) in the next session");
		h.RestoreDefaults<HitBridgeConfig>(); h.RestoreDefaults<CssConfig>();
		Check(h.Get<HitBridgeConfig>().FighterToBossDamageScale == 3f && h.Get<CssConfig>().SmashFightSong == "sp_end.hps", "hotfix: Restore defaults gives x3 and Final Destination");
	}

	static void Localization()
	{
		string loc = Path.Combine(ModDir(), "Localization");
		// every localization file parses (a missing brace would silently drop a page's text in the game)
		foreach (string f in Directory.GetFiles(loc, "en-US_Mods.MeleeTerraria*.hjson"))
		{
			bool ok = true;
			try { Hjson.HjsonValue.Load(f); } catch (Exception e) { ok = false; Console.WriteLine("hjson error in " + Path.GetFileName(f) + ": " + e.Message); }
			Check(ok, "parses as Hjson: " + Path.GetFileName(f));
		}
		var names = new Dictionary<Type, string>();
		foreach (Type t in AllPages)
		{
			var objs = new List<Hjson.JsonObject>();
			string file = Path.Combine(loc, "en-US_Mods.MeleeTerraria.Configs." + t.Name + ".hjson");
			if (File.Exists(file)) objs.Add((Hjson.JsonObject)Hjson.HjsonValue.Load(file));
			if (t == typeof(EngineConfig))   // Engine Config's text lives in both files
				objs.Add((Hjson.JsonObject)((Hjson.JsonObject)((Hjson.JsonObject)Hjson.HjsonValue.Load(Path.Combine(loc, "en-US_Mods.MeleeTerraria.hjson")))["Configs"])["EngineConfig"]);
			Check(objs.Count > 0, t.Name + ": has a localization file");
			string display = objs.Where(o => o.ContainsKey("DisplayName")).Select(o => o["DisplayName"].ToString()).FirstOrDefault();
			Check(display != null, t.Name + ": has a DisplayName");
			names[t] = display ?? t.Name;
			foreach (var (member, header) in ConfigHost.Visible(t))
			{
				Hjson.JsonObject entry = objs.Where(o => o.ContainsKey(member) && o[member] is Hjson.JsonObject).Select(o => (Hjson.JsonObject)o[member]).FirstOrDefault();
				Check(entry != null && entry.ContainsKey("Label") && entry["Label"].ToString().Length > 0, t.Name + "." + member + " has a label");
				Check(entry != null && entry.ContainsKey("Tooltip"), t.Name + "." + member + " has a tooltip");
				if (header != null)
				{
					bool has = objs.Any(o => o.ContainsKey("Headers") && ((Hjson.JsonObject)o["Headers"]).ContainsKey(header) && ((Hjson.JsonObject)o["Headers"])[header].ToString().Length > 0);
					Check(has, t.Name + ": header '" + header + "' has text");
				}
			}
		}
		var sorted = names.OrderBy(kv => kv.Value).Select(kv => kv.Key.Name).ToList();   // UIModConfigList: OrderBy(DisplayName.Value)
		var general = new[] { "AimConfig", "CameraConfig", "CssConfig", "CheatsConfig", "ControlsConfig", "HitBridgeConfig" };
		var advanced = new[] { "HitBridgeAdvancedConfig", "ModesConfig", "EngineConfig", "HudConfig", "ResultsConfig", "AssetsConfig", "TerrasmashConfig", "MeleeAudioConfig" };
		Check(sorted.Take(general.Length).OrderBy(x => x).SequenceEqual(general.OrderBy(x => x)), "the page list shows the General pages first: " + string.Join(" | ", names.OrderBy(kv => kv.Value).Select(kv => kv.Value)));
		Check(sorted.Skip(general.Length).OrderBy(x => x).SequenceEqual(advanced.OrderBy(x => x)), "then the Advanced pages");
		Check(names.Where(kv => general.Contains(kv.Key.Name)).All(kv => kv.Value.Contains("General")) && names.Where(kv => advanced.Contains(kv.Key.Name)).All(kv => kv.Value.Contains("Advanced")), "page names say General or Advanced");
		Check(!File.Exists(Path.Combine(loc, "en-US_Mods.MeleeTerraria.Configs.ExtraFighterTargetConfig.hjson")), "no localization file for the removed page");
		Said.Add(string.Join(" | ", names.OrderBy(kv => kv.Value).Select(kv => kv.Value)));
	}

	static string ModDir()
	{
		string v = typeof(ConfigTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "ModDir").Value;
		return v;
	}

	/// <summary>The duplicated JSON name of a hidden option and its accessor does not break the contract (it would delete the player's file in the game).</summary>
	static void HiddenOptions()
	{
		string dir = Fresh("hidden");
		var h = new ConfigHost(dir);
		h.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		h.Edit<HitBridgeAdvancedConfig>(c => { c.LogHits = true; c.WeakProjectileMaxDamage = 77; c.StrongProjectileMinKnockback = 3f; });
		JObject f = h.File_("HitBridgeAdvancedConfig");
		Check(f.Value<bool>("LogHits") && f.Value<int>("WeakProjectileMaxDamage") == 77 && f.Value<double>("StrongProjectileMinKnockback") == 3.0, "hidden options are written under their old keys");
		Check(f.Properties().Count(p => p.Name == "LogHits") == 1, "one 'LogHits' key, no duplicate");
		var h2 = new ConfigHost(dir);
		h2.Boot(typeof(HitBridgeConfig), typeof(HitBridgeAdvancedConfig));
		var a = h2.Get<HitBridgeAdvancedConfig>();
		Check(a.LogHits && a.WeakProjectileMaxDamage == 77 && a.StrongProjectileMinKnockback == 3f && h2.Get<HitBridgeConfig>().LogHits, "hidden options load back, and the bridge's accessor sees them");
		// the accessors write through to the page that owns the values
		var g = h2.Get<HitBridgeConfig>();
		g.CurveTau = 55f;
		Check(h2.Get<HitBridgeAdvancedConfig>().CurveTau == 55f && g.Percent(55) == 25f * 55f / 110f, "the accessors on Hit Bridge read and write the advanced page");
		h2.SavePage<HitBridgeConfig>();
		Check(!Regex.IsMatch(File.ReadAllText(h2.PathOf("HitBridgeConfig")), "CurveTau"), "the accessors are never written to the Hit Bridge file");
	}

	static int Main(string[] args)
	{
		string mode = args.Length > 0 ? args[0] : "";
		NoMigrate = mode == "nomigrate";
		Sandbox = Path.Combine(Environment.CurrentDirectory, "config-sandbox" + (NoMigrate ? "-nomigrate" : ""));
		Directory.CreateDirectory(Sandbox);
		ConfigLegacyImport.Log = m => { Logged.Add(m); return true; };
		try
		{
			// negative control: the import is pointed at a folder with nothing in it, as if the migration did not exist
			if (NoMigrate)
			{
				string empty = Fresh("empty-folder");
				ConfigHost.ImportFolder = empty;
			}
			UserFiles(null, "built-in copies");
			if (mode == "real" && args.Length > 1)
				UserFiles(args[1], "real copies");
			FullLegacy();
			SecondSessionInProcess();
			FlipBackToDefault();
			LivePageSave();
			NewOptions();
			AimPage();
			MarkerMigration();
			ControllerLayoutPage();
			CheatsPage();
			AnchorButtonPage();
			KeyboardFighterPage();
			RestoreDefaults();
			OwnValueWins();
			BadInput();
			Clamp();
			HiddenOptions();
			AnswerMigration();
			Layout();
			Localization();
			HotfixDefaults();
		}
		catch (Exception e)
		{
			failed++; count++;
			Console.WriteLine("FAIL unexpected exception: " + e);
		}
		Console.WriteLine($"CONFIG TESTS {count - failed}/{count}, failures {failed}, mode={(mode == "" ? "all" : mode)}");
		return failed == 0 ? 0 : 1;
	}
}
