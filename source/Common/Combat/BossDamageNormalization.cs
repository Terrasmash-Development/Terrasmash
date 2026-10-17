// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Combat
{
	/// <summary>
	/// Task boss-damage-norm (user request 2026-10-15 20:35: x3 felt right for the first bosses, Golem is quite easy; the harder
	/// bosses must never be easier than the easy ones; "the Destroyer was certainly easy too"; round 3: a HYBRID calibration "so
	/// that mod bosses have their place too"). A per-boss factor on top of the boss and part scales, Terraria-free.
	///
	/// The bridge turns a Melee hit into a FRACTION of the victim's max life (<see cref="NpcDamageNormalization"/>), so one health
	/// pool takes the same number of hits whatever its life, defense, Expert/Master or player count: at the default scales a boss
	/// pool takes 100/3 typical 10 % hits and a boss part 10 (Large category, part scale 2). What still differs between bosses is
	/// how many pools must die and how much of the fight a fighter can land hits: effective hits = hits / reach, the model's
	/// estimate of a fight's length.
	///
	/// Round 3 (coordinator, research G11 + G12 in research\grok): one target curve <see cref="H"/> on Boss Checklist's scale, 0 up
	/// to the Wall of Flesh (the user's x3 untouched), then piecewise linear through the table's anchors (the mean of G11's targets
	/// and round 2's reach-0.75 proposal; the three mechanical bosses flat at one value), then a gentle slope past Moon Lord up to a
	/// cap. A boss's factor is min(1, its effective hits / H(progression)): never more damage, and a boss already longer than the
	/// curve (the Twins, Moon Lord's real four-pool fight) keeps 1 without lifting the bosses after it.
	/// Mod bosses: a known encounter of <see cref="Modded"/> (Calamity: its kind of fight, pools and members, one factor for the
	/// whole fight), else a generic one (a ground boss reach 0.9, any other 0.6, one pool); the progression from Boss Checklist,
	/// the bestiary order, the known table, else the life ladder. Boss Checklist's minibosses, life-1 decoys, event minibosses,
	/// the pillars and every vanilla NPC the table does not list: 1.
	/// </summary>
	public static class BossDamageNormalization
	{
		// Typical 10 % hits that empty one health pool at the default scales (HitsFor: Boss 100, Large 20, Normal 2.5; boss scale 3,
		// part scale 2, normal scale 3; reference move 10 %). The damage tests count the real hits of each row with the real code.
		public const float BossPool = 100f / 3f, PartPool = 20f / 2f, BossFlaggedPartPool = 100f / 2f, OneHit = 1f;

		/// <summary>Boss Checklist's scale: the last boss that keeps the base scale (Wall of Flesh) and Moon Lord.</summary>
		public const float KeepThrough = 7f, MoonLord = 18f;

		// ================================================================ THE TABLE: every per-boss value (recalibrate here)
		// Vanilla. Progression: Boss Checklist's (as BossRushRoster). Tier: the last progression of the boss's tier (the mechanical
		// three: 11). Hits: typical 10 % hits that win the fight at the default scales (the pools that must die; optional parts not
		// counted). Reach: the share of the fight a fighter can land hits (an estimate from the AI; TASK_REPORT.md). Target: the
		// anchor of the curve H at this progression, in effective hits (0 = none; research G12, section 1: the mean of G11's targets
		// and the reach-0.75 proposal; Moon Lord's 133.056 is a ONE-pool boss at 18, the real four-pool fight stays above it).
		// Types: every NPC type of the fight that takes the boss or part scale (core, segments, parts; Moon Lord's True Eyes, 400, too,
		// so that its Fixed flag covers every NPC of the fight). Fixed (round 5, user request
		// 2026-10-15 23:40: "Moon Lord is very hard, do not normalize it, keep it at plain x3 and do not raise its life for more
		// players"): the fight is never normalized (factor exactly 1, whatever its hits, reach or target) and Boss Rush's life per
		// extra fighter never touches it; its target stays an anchor of the curve for the mod bosses past it.
		// AI notes (decompiled NPC.AI): King Slime hops, dontTakeDamage only while it teleports; the Eye hovers and dashes; the Eater:
		// 65 segments, a split piece is its own pool (NpcDamageProfile.Snapshot), 65 hits head first, hundreds when it splits; the
		// Brain is invulnerable until its 20 Creepers (normal enemies, one hit each) die, then teleports; Deerclops walks, dontTakeDamage
		// only while the fighter stays 450 px away; the Twins are two bosses at once, both flying and dashing; the Destroyer's 80
		// segments share one pool (realLife) and fill the arena: any segment in reach takes the whole worm's hit; Golem's head (a part,
		// 25000 Classic life) must die before the body (dontTakeDamage while it lives), a slow ground hopper with the head fixed on top;
		// Moon Lord: the head's and both hands' eyes (boss category at the part scale) before the core, the eyes close (dontTakeDamage).
		public static readonly IReadOnlyList<Encounter> Vanilla = new[]
		{
			//  name                   prog. tier hits                                reach  target    fixed  types
			Row("King Slime",          1f,   1f,  BossPool,                           0.9f,  0f,       false, 50),
			Row("Eye of Cthulhu",      2f,   2f,  BossPool,                           0.6f,  0f,       false, 4),
			Row("Eater of Worlds",     3f,   3f,  65f,                                0.6f,  0f,       false, 13, 14, 15),
			Row("Brain of Cthulhu",    3f,   3f,  20 * OneHit + BossPool,             0.75f, 0f,       false, 266),
			Row("Queen Bee",           4f,   4f,  BossPool,                           0.6f,  0f,       false, 222),
			Row("Skeletron",           5f,   5f,  BossPool,                           0.75f, 0f,       false, 35, 36),
			Row("Deerclops",           6f,   6f,  BossPool,                           0.9f,  0f,       false, 668),
			Row("Wall of Flesh",       7f,   7f,  BossPool,                           0.75f, 0f,       false, 113, 114, 115, 116),
			Row("Queen Slime",         8f,   8f,  BossPool,                           0.75f, 64.303f,  false, 657),
			Row("The Twins",           9f,   11f, 2 * BossPool,                       0.5f,  86.944f,  false, 125, 126),
			Row("The Destroyer",       10f,  11f, BossPool,                           0.9f,  86.944f,  false, 134, 135, 136),
			Row("Skeletron Prime",     11f,  11f, BossPool,                           0.6f,  86.944f,  false, 127, 128, 129, 130, 131),
			Row("Plantera",            12f,  12f, BossPool,                           0.75f, 93.444f,  false, 262, 264),
			Row("Golem",               13f,  13f, PartPool + BossPool,                0.9f,  99.444f,  false, 245, 246, 247, 248),
			Row("Duke Fishron",        14f,  14f, BossPool,                           0.5f,  106.455f, false, 370),
			Row("Empress of Light",    15f,  15f, BossPool,                           0.5f,  114.980f, false, 636),
			Row("Lunatic Cultist",     17f,  17f, BossPool,                           0.6f,  127.030f, false, 439),
			Row("Moon Lord",           18f,  18f, 3 * BossFlaggedPartPool + BossPool, 0.6f,  133.056f, true,  396, 397, 398, 400),
		};

		/// <summary>Past the last anchor H rises this much per progression step (half the Empress-to-Cultist slope per step) up to the cap (G12, section 2).</summary>
		public const float PostMoonLordSlope = 3.0126f, PostMoonLordCap = 160f;

		/// <summary>Reach of the kinds of fight (the vanilla rows' scale): a ground boss or an arena-filling worm, a slow flier, a flier that dashes (and a worm with intangible phases), a fast dasher or bullet hell.</summary>
		public const float GroundReach = 0.9f, SlowFlierReach = 0.75f, FlierReach = 0.6f, FastReach = 0.5f;

		// Known mod encounters (research G12 section 3; class names checked against the user's CalamityMod.dll metadata and the boss
		// dump product-builds/ans-bossrush/r5-bossrush/calamity/calamity_bosses.txt). Progression: Calamity's Boss Checklist value
		// (used only when Boss Checklist and the bestiary give none). Hits / reach as the vanilla rows. Bosses: the NPC classes that
		// take the boss scale (segments included); Parts: classes that must die and take the PART scale with the encounter's factor.
		public static readonly IReadOnlyList<ModEncounter> Modded = new[]
		{
			//     mod            encounter               progression hits                     reach           bosses / parts
			ModRow("CalamityMod", "Desert Scourge",       1.6f,   BossPool,                GroundReach,    B("DesertScourgeHead", "DesertScourgeBody", "DesertScourgeTail")),
			ModRow("CalamityMod", "Crabulon",             2.7f,   BossPool,                GroundReach,    B("Crabulon")),
			ModRow("CalamityMod", "Hive Mind",            3.98f,  BossPool,                SlowFlierReach, B("HiveMind")),
			ModRow("CalamityMod", "Perforators",          3.99f,  BossPool,                SlowFlierReach, B("PerforatorHive")),
			ModRow("CalamityMod", "Slime God",            6.7f,   2 * BossPool,            FlierReach,     B("SlimeGodCore")),
			ModRow("CalamityMod", "Cryogen",              8.5f,   BossPool,                FlierReach,     B("Cryogen")),
			ModRow("CalamityMod", "Aquatic Scourge",      9.5f,   BossPool,                GroundReach,    B("AquaticScourgeHead", "AquaticScourgeBody", "AquaticScourgeBodyAlt", "AquaticScourgeTail")),
			ModRow("CalamityMod", "Brimstone Elemental",  10.5f,  BossPool,                FlierReach,     B("BrimstoneElemental")),
			ModRow("CalamityMod", "Calamitas Clone",      11.7f,  BossPool,                FlierReach,     B("CalamitasClone")),
			ModRow("CalamityMod", "Leviathan and Anahita", 12.8f, 2 * BossPool,            FlierReach,     B("Leviathan", "Anahita")),
			ModRow("CalamityMod", "Astrum Aureus",        12.81f, BossPool,                FlierReach,     B("AstrumAureus")),
			ModRow("CalamityMod", "Plaguebringer Goliath", 14.5f, BossPool,                FlierReach,     B("PlaguebringerGoliath")),
			ModRow("CalamityMod", "Ravager",              16.5f,  5 * PartPool + BossPool, GroundReach,    B("RavagerBody"), P("RavagerHead", "RavagerClawLeft", "RavagerClawRight", "RavagerLegLeft", "RavagerLegRight")),
			ModRow("CalamityMod", "Astrum Deus",          17.5f,  BossPool,                GroundReach,    B("AstrumDeusHead", "AstrumDeusBody", "AstrumDeusTail")),
			ModRow("CalamityMod", "Profaned Guardians",   18.5f,  BossPool,                FlierReach,     B("ProfanedGuardianCommander")),
			ModRow("CalamityMod", "Dragonfolly",          18.6f,  BossPool,                FastReach,      B("Dragonfolly")),
			ModRow("CalamityMod", "Providence",           19f,    BossPool,                FastReach,      B("Providence")),
			ModRow("CalamityMod", "Ceaseless Void",       19.6f,  BossPool,                FlierReach,     B("CeaselessVoid")),
			ModRow("CalamityMod", "Storm Weaver",         19.61f, BossPool,                FlierReach,     B("StormWeaverHead", "StormWeaverBody", "StormWeaverTail")),
			ModRow("CalamityMod", "Signus",               19.62f, BossPool,                FastReach,      B("Signus")),
			ModRow("CalamityMod", "Polterghast",          20f,    BossPool,                FlierReach,     B("Polterghast")),
			ModRow("CalamityMod", "Old Duke",             20.5f,  BossPool,                FastReach,      B("OldDuke")),
			ModRow("CalamityMod", "Devourer of Gods",     21f,    BossPool,                FlierReach,     B("DevourerofGodsHead", "DevourerofGodsBody", "DevourerofGodsTail")),
			ModRow("CalamityMod", "Yharon",               22f,    BossPool,                FastReach,      B("Yharon")),
			ModRow("CalamityMod", "Exo Mechs",            22.99f, 2 * BossPool,            FastReach,      B("Apollo", "Artemis", "AresBody", "ThanatosHead", "ThanatosBody1", "ThanatosBody2", "ThanatosTail",
			                                                                                                 "AresGaussNuke", "AresLaserCannon", "AresPlasmaFlamethrower", "AresTeslaCannon")),
			ModRow("CalamityMod", "Supreme Calamitas",    23f,    BossPool,                FastReach,      B("SupremeCalamitas")),
			ModRow("CalamityMod", "Primordial Wyrm",      23.5f,  BossPool,                FlierReach,     B("PrimordialWyrmHead", "PrimordialWyrmBody", "PrimordialWyrmBodyAlt", "PrimordialWyrmTail")),
			// a seed joke, no map icon and outside Boss Rush: never normalized
			ModRow("CalamityMod", "THE LORDE",            float.NaN, 0f,                   0f,             B("THELORDE"), skip: true),
		};

		/// <summary>
		/// Review R1, finding 2: the life fallback's explicit ladder, one Classic reference life per progression step 1..18, strictly
		/// increasing; a life up to the geometric mean of two consecutive steps belongs to the lower one, above the last mean to Moon
		/// Lord. Vanilla's own lives are not monotonic in the progression, so the steps where the sequence keeps rising take the boss's
		/// Classic life (decompiled SetDefaults: King Slime 2000, Eye 2800, Queen Bee 3400, Skeletron 4400, Deerclops 7000, Wall 8000,
		/// Queen Slime 18000, Twins 43000 both eyes, Duke 60000, Empress 70000, Moon Lord 145000 = core 50000 + head 45000 + hands 2 x
		/// 25000, all of which must die), and the others are geometric interpolation between those neighbours: step 3 (Eater 65 x 150 =
		/// 9750, Brain 1250 + Creepers), 10-13 (Destroyer 80000 above, Prime 28000, Plantera 30000, Golem 15000 / 40000 with its head
		/// below) and 16-17 (Betsy is no boss here, Cultist 32000 below).
		/// </summary>
		public static readonly int[] LifeLadder =
		{
			2000, 2800, 3085, 3400, 4400, 7000, 8000, 18000, 43000, 45963, 49129, 52514, 56133, 60000, 70000, 89232, 113748, 145000,
		};
		// ================================================================ end of the table

		public sealed class Encounter
		{
			public string Name;
			public float Progression, Tier, Hits, Reach, Target;
			/// <summary>Never normalized and never scaled by Boss Rush's players (round 5: Moon Lord).</summary>
			public bool Fixed;
			public int[] Types;
			public float EffectiveHits => Hits / Reach;
			/// <summary>Computed by <see cref="Recompute"/>: H at its progression (0 = none), the factor, the length after it.</summary>
			public float Goal { get; internal set; }
			public float Factor { get; internal set; } = 1f;
			public float Normalized { get; internal set; }
		}

		public sealed class ModEncounter
		{
			public string Mod, Name;
			public float Progression, Hits, Reach;
			public string[] Bosses, Parts;
			public bool Skip;
			public float EffectiveHits => Hits / Reach;
		}

		public enum ModRole { Boss, Part }

		/// <summary>A mod NPC type of a known encounter (the Terraria side resolves the class names): its encounter, role and the encounter's first boss type.</summary>
		public readonly struct Known
		{
			public readonly ModEncounter Encounter;
			public readonly ModRole Role;
			public readonly int MainType;
			public Known(ModEncounter encounter, ModRole role, int mainType) { Encounter = encounter; Role = role; MainType = mainType; }
		}

		private static Encounter Row(string name, float progression, float tier, float hits, float reach, float target, bool isFixed, params int[] types)
			=> new Encounter { Name = name, Progression = progression, Tier = tier, Hits = hits, Reach = reach, Target = target, Fixed = isFixed, Types = types };

		private static ModEncounter ModRow(string mod, string name, float progression, float hits, float reach, string[] bosses, string[] parts = null, bool skip = false)
			=> new ModEncounter { Mod = mod, Name = name, Progression = progression, Hits = hits, Reach = reach, Bosses = bosses, Parts = parts ?? Array.Empty<string>(), Skip = skip };

		private static string[] B(params string[] names) => names;
		private static string[] P(params string[] names) => names;

		private static Dictionary<int, Encounter> _byType;
		private static (float P, float V)[] _points;

		static BossDamageNormalization() => Recompute();

		/// <summary>
		/// Builds the curve's points from the anchors (the Eye's effective hits at the Wall of Flesh, then every row's Target; an
		/// anchor below an earlier one is raised to it, so the curve never falls) and every row's goal, factor and length. Call it
		/// again after editing a row (the tests do).
		/// </summary>
		public static void Recompute()
		{
			_byType = null;
			var points = new List<(float P, float V)> { (KeepThrough, AnchorEffectiveHits) };
			foreach (Encounter e in Vanilla)
				if (e.Progression > KeepThrough && e.Target > 0f)
					points.Add((e.Progression, e.Target));
			points.Sort((a, b) => a.P.CompareTo(b.P));
			for (int i = 1; i < points.Count; i++)
				if (points[i].V < points[i - 1].V)
					points[i] = (points[i].P, points[i - 1].V);
			_points = points.ToArray();
			foreach (Encounter e in Vanilla)
			{
				e.Goal = H(e.Progression);
				e.Factor = e.Fixed ? 1f : FactorFor(e.Progression, e.EffectiveHits);
				e.Normalized = Math.Max(e.EffectiveHits, e.Goal);
			}
		}

		/// <summary>The table's encounter of a vanilla NPC type, or null.</summary>
		public static Encounter Of(int type)
		{
			if (_byType == null)
			{
				var map = new Dictionary<int, Encounter>();
				foreach (Encounter e in Vanilla)
					foreach (int t in e.Types)
						map[t] = e;
				_byType = map;
			}
			return _byType.TryGetValue(type, out Encounter found) ? found : null;
		}

		/// <summary>Round 5: a type of a Fixed fight (Moon Lord's core, head, hands and True Eyes): factor 1, no Boss Rush player life.</summary>
		public static bool IsFixed(int type) => Of(type)?.Fixed == true;

		public static bool TryVanilla(int type, out float factor)
		{
			Encounter e = Of(type);
			factor = e?.Factor ?? 1f;
			return e != null;
		}

		/// <summary>The curve's start at the Wall of Flesh: the Eye of Cthulhu's effective hits (the longest single pre-Hardmode boss).</summary>
		public static float AnchorEffectiveHits => Of(4).EffectiveHits;

		/// <summary>
		/// The target length in effective hits at this progression (0 = none: the base scale): piecewise linear through the anchors,
		/// flat between equal ones (the mechanical tier), past the last one <see cref="PostMoonLordSlope"/> per step up to the cap.
		/// </summary>
		public static float H(float progression)
		{
			if (float.IsNaN(progression) || progression <= KeepThrough)
				return 0f;
			(float P, float V)[] points = _points;
			for (int i = 1; i < points.Length; i++)
				if (progression <= points[i].P)
				{
					var (p0, v0) = points[i - 1];
					var (p1, v1) = points[i];
					return p1 > p0 ? v0 + (v1 - v0) * (progression - p0) / (p1 - p0) : v1;
				}
			var (pl, vl) = points[points.Length - 1];
			return Math.Max(vl, Math.Min(PostMoonLordCap, vl + PostMoonLordSlope * (progression - pl)));
		}

		/// <summary>The factor of a fight with these effective hits at this progression: min(1, effective hits / H).</summary>
		public static float FactorFor(float progression, float effectiveHits)
		{
			float goal = H(progression);
			if (!(goal > 0f) || !(effectiveHits > 0f) || float.IsInfinity(effectiveHits))
				return 1f;
			return Math.Min(1f, effectiveHits / goal);
		}

		/// <summary>The Terraria side (BossDamageNormalizationSystem): a mod boss type's progression (Boss Checklist, then the bestiary order), NaN when none.</summary>
		public static Func<int, float> ProgressionOfModded;

		/// <summary>The Terraria side: this world's max-life multiplier (Expert 2, Master 3, Journey's slider), so a mod boss's life meets the Classic ladder.</summary>
		public static Func<float> LifeMultiplier;

		/// <summary>The Terraria side: the known encounter of a mod NPC type (<see cref="Modded"/>'s class names resolved), or null.</summary>
		public static Func<int, Known?> KnownOfType;

		/// <summary>The Terraria side: a type Boss Checklist lists as a miniboss (never normalized, like the vanilla minibosses).</summary>
		public static Func<int, bool> ModdedMiniboss;

		public static bool IsModdedMiniboss(int type) => ModdedMiniboss?.Invoke(type) == true;

		/// <summary>A known mod part (it takes the part scale with its encounter's factor while the option is on).</summary>
		public static bool IsKnownPart(int type) => KnownOfType?.Invoke(type) is Known k && k.Role == ModRole.Part && !k.Encounter.Skip;

		/// <summary>The factor of a known mod encounter for this NPC or its root (1 for a skipped one); false when neither is known.</summary>
		public static bool TryKnown(int type, int rootType, out float factor)
		{
			Known? known = KnownOfType?.Invoke(type) ?? KnownOfType?.Invoke(rootType);
			factor = known is Known k ? KnownFactor(k.Encounter, k.MainType) : 1f;
			return known.HasValue;
		}

		/// <summary>A known encounter's factor: its progression from Boss Checklist / the bestiary for its first boss, else the table's.</summary>
		public static float KnownFactor(ModEncounter e, int mainType)
		{
			if (e.Skip)
				return 1f;
			float progression = ProgressionOfModded?.Invoke(mainType) ?? float.NaN;
			if (float.IsNaN(progression))
				progression = e.Progression;
			return FactorFor(progression, e.EffectiveHits);
		}

		/// <summary>The upper life of a ladder step (1..17: the geometric mean with the next step); step 18 has none.</summary>
		public static float LifeThreshold(int step) => (float)Math.Sqrt((double)LifeLadder[step - 1] * LifeLadder[step]);

		/// <summary>The life fallback: the first step of <see cref="LifeLadder"/> whose threshold reaches this Classic life; Moon Lord above them all.</summary>
		public static float ProgressionFromLife(float classicLife)
		{
			for (int step = 1; step < LifeLadder.Length; step++)
				if (classicLife <= LifeThreshold(step))
					return step;
			return MoonLord;
		}

		/// <summary>
		/// An unknown mod boss (or its segment): its progression, else its life on the ladder; one pool, reach 0.9 for a ground boss
		/// (gravity, not a segmented worm), else 0.6.
		/// </summary>
		public static float ModdedFactor(int type, int lifeMax, bool ground)
		{
			float progression = ProgressionOfModded?.Invoke(type) ?? float.NaN;
			if (float.IsNaN(progression))
			{
				float multiplier = LifeMultiplier?.Invoke() ?? 1f;
				progression = ProgressionFromLife(lifeMax / (multiplier >= 1f ? multiplier : 1f));
			}
			return FactorFor(progression, BossPool / (ground ? GroundReach : FlierReach));
		}

		/// <summary>Boss Checklist's GetBossInfoDictionary entries flagged "isMiniboss": their NPC types (any shape mismatch skipped).</summary>
		public static HashSet<int> MinibossTypes(object callResult)
		{
			var set = new HashSet<int>();
			if (callResult is not IDictionary<string, Dictionary<string, object>> entries)
				return set;
			foreach (KeyValuePair<string, Dictionary<string, object>> kv in entries)
			{
				Dictionary<string, object> e = kv.Value;
				if (e == null || !e.TryGetValue("isMiniboss", out object mini) || mini is not bool isMini || !isMini)
					continue;
				if (e.TryGetValue("npcIDs", out object ids) && ids is IEnumerable<int> list)
					foreach (int t in list)
						set.Add(t);
			}
			return set;
		}

		/// <summary>The vanilla progression and name of a type of the table (NaN otherwise): the bestiary order's anchor.</summary>
		public static (float Progression, string Name) VanillaProgressionOf(int type)
		{
			Encounter e = Of(type);
			return e == null ? (float.NaN, null) : (e.Progression, e.Name);
		}

		/// <summary>One line for the log: every vanilla factor.</summary>
		public static string Describe()
		{
			var parts = new List<string>();
			foreach (Encounter e in Vanilla)
				parts.Add($"{e.Name} {e.Factor:0.###}");
			return string.Join(", ", parts);
		}
	}
}
