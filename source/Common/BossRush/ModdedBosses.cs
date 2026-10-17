// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>What the catalog needs to know about one NPC type of another mod (filled from ContentSamples / NPCID.Sets by the Terraria side).</summary>
	public struct ModdedNpcFacts
	{
		public int Type;
		/// <summary>The mod's internal name (Mod.Name), its display name (Mod.DisplayName), the NPC's class name (ModNPC.Name) and its shown name.</summary>
		public string ModName, ModDisplayName, InternalName, DisplayName;
		/// <summary>After SetDefaults at the current difficulty.</summary>
		public bool Boss, NoGravity, DontTakeDamage;
		/// <summary>br-worms-loot: noTileCollide and behindTiles after SetDefaults (a burrowing worm has both: its segments are drawn behind the tiles it digs through).</summary>
		public bool NoTileCollide, BehindTiles;
		public int LifeMax, AiStyle;
		/// <summary>NPCID.Sets.BossHeadTextures[type] &gt;= 0 (a map icon: the main body of a boss).</summary>
		public bool HasBossHead;
		/// <summary>NPCID.Sets.ShouldBeCountedAsBoss[type] or listed in NPCID.Sets.BossBestiaryPriority.</summary>
		public bool CountedAsBoss;
		/// <summary>v2.2: the boss's progression on Boss Checklist's scale when a source gave one (NaN = none), and that source.</summary>
		public float Progression;
		public string ProgressionSource;

		public override string ToString() => $"{ModName}/{InternalName} ({DisplayName}, type {Type}, life {LifeMax})";
	}

	/// <summary>
	/// v2.2 (user answer 120, 2026-10-15): where a mod boss sits in the progression, from the real sources, read only (decompiled
	/// 2026-10-15, the user's Workshop copies):
	///  1. Boss Checklist 2.2.4 (Workshop 2669644269, installed, NOT enabled): mods register their bosses with
	///     bossChecklist.Call("LogBoss", mod, name, progression, downed, npcIDs, extra) ONLY while Boss Checklist is loaded
	///     (Calamity 2.2.2 WeakReferenceSupport.AddCalamityBosses: `if (bossChecklist != null)`, values in its private
	///     BossChecklistProgressionValues: Desert Scourge 1.6, Crabulon 2.7, Hive Mind 3.98, ... Yharon 22, Calamitas 23). With it
	///     loaded, Call("GetBossInfoDictionary", mod, "1.6") returns every entry (EntryInfo.ConvertToDictionary: "key", "modSource",
	///     "displayName", "progression", "isBoss", "npcIDs", ...): <see cref="FromBossChecklist"/> reads it. Without it loaded no mod
	///     registers anything, and reading another mod's private tables by reflection is neither clean nor safe: not done.
	///  2. NPCID.Sets.BossBestiaryPriority (vanilla: 664, 4, 5, 50, ..., 398 in progression order; a mod may Insert / Add its types):
	///     a mod type in the list is placed right after the last vanilla boss before it (<see cref="FromBestiaryOrder"/>). Calamity
	///     never touches the list (no reference in its assembly).
	///  3. Otherwise unknown: BossRushRunBuilder's fallback by life.
	/// Terraria-free (the Terraria side hands in the call's result and the list).
	/// </summary>
	public static class ModdedProgression
	{
		/// <summary>Boss Checklist's Mod.Call API version this reads (its Call logs the registration and returns the dictionary).</summary>
		public const string BossChecklistApiVersion = "1.6";
		public const string BossChecklistModName = "BossChecklist";

		public struct Placed
		{
			public float Progression;
			public string Source;
		}

		/// <summary>
		/// The entries of GetBossInfoDictionary (key -> entry) as NPC type -> progression; only bosses ("isBoss" true, or no flag).
		/// Any shape mismatch is skipped, never thrown. The source names the registering mod ("modSource").
		/// </summary>
		public static Dictionary<int, Placed> FromBossChecklist(object callResult)
		{
			var map = new Dictionary<int, Placed>();
			if (callResult is not IDictionary<string, Dictionary<string, object>> entries)
				return map;
			foreach (KeyValuePair<string, Dictionary<string, object>> kv in entries)
			{
				Dictionary<string, object> e = kv.Value;
				if (e == null || !e.TryGetValue("progression", out object p) || !e.TryGetValue("npcIDs", out object ids))
					continue;
				if (e.TryGetValue("isBoss", out object isBoss) && isBoss is bool b && !b)
					continue;
				float prog;
				try { prog = Convert.ToSingle(p); } catch { continue; }
				if (float.IsNaN(prog) || float.IsInfinity(prog))
					continue;
				string mod = e.TryGetValue("modSource", out object ms) && ms is string s ? s : "?";
				if (ids is not IEnumerable<int> list)
					continue;
				foreach (int type in list)
					if (!map.ContainsKey(type))
						map[type] = new Placed { Progression = prog, Source = $"Boss Checklist ({mod}: {kv.Key} = {prog})" };
			}
			return map;
		}

		/// <summary>
		/// A mod type listed in BossBestiaryPriority sits right after the last vanilla boss listed before it (that boss's progression
		/// + 0.5), or before King Slime (0.5) when none precedes it. <paramref name="vanillaProgression"/>: a vanilla type's progression
		/// (NaN when it is not one of the roster's bosses). False when the type is not in the list.
		/// </summary>
		public static bool FromBestiaryOrder(IReadOnlyList<int> priority, int type, Func<int, (float Progression, string Name)> vanillaProgression, out Placed placed)
		{
			placed = default;
			if (priority == null)
				return false;
			int at = -1;
			for (int i = 0; i < priority.Count; i++)
				if (priority[i] == type) { at = i; break; }
			if (at < 0)
				return false;
			for (int i = at - 1; i >= 0; i--)
			{
				var v = vanillaProgression(priority[i]);
				if (!float.IsNaN(v.Progression))
				{
					placed = new Placed { Progression = v.Progression + 0.5f, Source = $"bestiary order (after {v.Name})" };
					return true;
				}
			}
			placed = new Placed { Progression = 0.5f, Source = "bestiary order (before King Slime)" };
			return true;
		}
	}

	/// <summary>
	/// The "Mod bosses" section of the Boss Rush screen (user request 2026-10-15, v2): the bosses other loaded mods add,
	/// detected generically and listed from the LOWEST to the HIGHEST max life (ties by name). Shown only when there is one.
	///  - A candidate is a ModNPC of another mod with boss = true after SetDefaults.
	///  - Worm segments are out: aiStyle 6 (the worm AI) without a boss head icon, or a class name ending in Body, Body1..9,
	///    Tail, Segment (the head keeps its icon and drives the worm).
	///  - Parts and minions without a map icon are out: a boss's hands, arms, cannons and summons carry no boss head; the
	///    main body does (ModNPC.BossHeadTexture) or is counted as a boss by tModLoader's sets.
	///  - Unavailable (shown dimmed, with the reason, never summoned): dontTakeDamage after SetDefaults (an invulnerable core
	///    whose fight is driven by parts this screen cannot summon), or no life.
	/// Spawning uses the vanilla list's path (NPC.SpawnOnPlayer, then SpawnBoss near the anchor); a mod that refuses it there
	/// (a biome or event condition in its own code) ends in the director's "could not be summoned" stop, never in a crash.
	/// Terraria-free (the tests feed synthetic facts).
	/// </summary>
	public static class ModdedBossCatalog
	{
		public const string IdPrefix = "mod:";

		/// <summary>
		/// A worm segment by name: XBody, XBody1.., XTail, XSegment WHEN the same mod also has XHead (or XTail for a body): a boss
		/// whose main class happens to end in Body (Calamity's AresBody, RavagerBody) has no such sibling and is the boss itself.
		/// <paramref name="siblingExists"/> answers whether a class of that name exists in the mod.
		/// </summary>
		public static bool IsWormSegmentName(string internalName, Func<string, bool> siblingExists)
		{
			if (string.IsNullOrEmpty(internalName))
				return false;
			string n = internalName;
			string stem = null;
			if (n.EndsWith("Tail", StringComparison.Ordinal)) stem = n[..^4];
			else if (n.EndsWith("Segment", StringComparison.Ordinal)) stem = n[..^7];
			else if (n.EndsWith("Body", StringComparison.Ordinal)) stem = n[..^4];
			else
			{
				// Body1, Body2... (the Destroyer's and many mods' pattern)
				int i = n.Length - 1;
				while (i >= 0 && char.IsDigit(n[i])) i--;
				if (i < n.Length - 1 && n.Substring(0, i + 1).EndsWith("Body", StringComparison.Ordinal))
					stem = n.Substring(0, i + 1)[..^4];
			}
			if (stem == null || stem.Length == 0)
				return false;
			return siblingExists != null && (siblingExists(stem + "Head") || (!n.EndsWith("Tail", StringComparison.Ordinal) && siblingExists(stem + "Tail")));
		}

		/// <summary>The main body of a boss (true), or something to leave out (false, with why). <paramref name="all"/>: the mod's other NPCs (for the segment rule).</summary>
		public static bool IsMainBoss(in ModdedNpcFacts f, IReadOnlyList<ModdedNpcFacts> all, out string why)
		{
			why = null;
			if (!f.Boss) { why = "not a boss"; return false; }
			string mod = f.ModName;
			bool Sibling(string name)
			{
				if (all == null) return false;
				foreach (ModdedNpcFacts g in all)
					if (string.Equals(g.ModName, mod, StringComparison.Ordinal) && string.Equals(g.InternalName, name, StringComparison.Ordinal))
						return true;
				return false;
			}
			if (IsWormSegmentName(f.InternalName, Sibling)) { why = "a worm segment"; return false; }
			if (f.AiStyle == 6 && !f.HasBossHead) { why = "a worm segment"; return false; }
			if (!f.HasBossHead && !f.CountedAsBoss) { why = "a part or a minion (no map icon)"; return false; }
			return true;
		}

		/// <summary>Why a main boss cannot be fought here (null = available).</summary>
		public static string Unavailable(in ModdedNpcFacts f)
		{
			if (f.LifeMax <= 0) return "no life";
			if (f.DontTakeDamage) return "cannot be hurt directly";
			return null;
		}

		/// <summary>The vanilla worm AIs: aiStyle 6 (Eater of Worlds, Giant Worm, Devourer...) and aiStyle 37 (the Destroyer).</summary>
		public const int WormAiStyle = 6, DestroyerAiStyle = 37;

		/// <summary>
		/// br-worms-loot: a worm HEAD by its class names: "XHead" whose mod also has XBody (or XBody1, XBody2, XBody3, XBodyAlt), XSegment or
		/// XTail. <paramref name="siblingExists"/> answers whether a class of that exact name exists in the same mod. Calamity's worms all have
		/// aiStyle -1 (their own AI), so the vanilla aiStyle test misses every one of them; the class family does not.
		/// </summary>
		public static bool IsWormHeadName(string internalName, Func<string, bool> siblingExists)
		{
			if (siblingExists == null || string.IsNullOrEmpty(internalName) || internalName.Length <= 4 || !internalName.EndsWith("Head", StringComparison.Ordinal))
				return false;
			string stem = internalName[..^4];
			foreach (string suffix in new[] { "Body", "Body1", "Body2", "Body3", "BodyAlt", "Segment", "Tail" })
				if (siblingExists(stem + suffix))
					return true;
			return false;
		}

		/// <summary>
		/// br-worms-loot: bosses whose AI keeps them on the ground although their SetDefaults say they fly (read from the decompiled
		/// Calamity 2.2.2 assembly, product-builds/ans-bossrush/calamity, read-only): the AI turns noTileCollide / noGravity off and
		/// walks, stomps or hops on its own gravity. The catalog cannot see an AI, so these are named. Others are caught while they fight
		/// (BossRushSystem.WatchGroundBosses: an owned core with tile collision or gravity on).
		/// </summary>
		public static readonly (string Mod, string Class, string Why)[] KnownGroundBosses =
		{
			("CalamityMod", "RavagerBody", "noTileCollide off while it walks, its own gravity (velocity.Y +=), SolidCollision checks"),
			("CalamityMod", "AstrumAureus", "noGravity and noTileCollide off in its slime phases, CustomGravity()"),
		};

		/// <summary>
		/// br-worms-loot: why a boss needs the stage's long floor (ArenaFloor), or null when it flies. In order: the vanilla worm AIs; a
		/// head with body/tail classes of its own (<see cref="IsWormHeadName"/>); a burrower (behindTiles and noTileCollide, the flags
		/// every digging worm sets); gravity on (it walks); the named exceptions (<see cref="KnownGroundBosses"/>). <paramref name="all"/>:
		/// the mod's other NPC classes (the sibling rule).
		/// </summary>
		public static string GroundReason(in ModdedNpcFacts f, IReadOnlyList<ModdedNpcFacts> all)
		{
			if (f.AiStyle == WormAiStyle || f.AiStyle == DestroyerAiStyle)
				return $"worm AI (aiStyle {f.AiStyle})";
			string mod = f.ModName;
			bool Sibling(string name)
			{
				if (all == null) return false;
				foreach (ModdedNpcFacts g in all)
					if (string.Equals(g.ModName, mod, StringComparison.Ordinal) && string.Equals(g.InternalName, name, StringComparison.Ordinal))
						return true;
				return false;
			}
			if (IsWormHeadName(f.InternalName, Sibling))
				return "worm: a head with body or tail classes of its own";
			if (f.BehindTiles && f.NoTileCollide)
				return "burrows (behindTiles and noTileCollide)";
			if (!f.NoGravity)
				return "walks (gravity on)";
			foreach (var k in KnownGroundBosses)
				if (string.Equals(k.Mod, mod, StringComparison.Ordinal) && string.Equals(k.Class, f.InternalName, StringComparison.Ordinal))
					return "walks (" + k.Why + ")";
			return null;
		}

		/// <summary>The stage id of a modded boss: stable across sessions (mod name and class name, never the type number).</summary>
		public static string IdOf(string modName, string internalName) => IdPrefix + modName + "/" + internalName;

		/// <summary>
		/// The stages of every main boss of other mods, lowest max life first (ties by display name, then internal name). The family
		/// of a stage (its parts for the clean-stage protection and the cleanup) is every NPC of the same mod whose class name
		/// starts with the boss's class name (DesertScourgeHead -> DesertScourge: Body, Tail), plus whatever it spawns (provenance).
		/// </summary>
		public static List<BossStage> Build(IReadOnlyList<ModdedNpcFacts> facts, string thisMod)
		{
			var stages = new List<(BossStage Stage, int Life, string Name)>();
			if (facts == null)
				return new List<BossStage>();
			foreach (ModdedNpcFacts f in facts)
			{
				if (string.IsNullOrEmpty(f.ModName) || string.Equals(f.ModName, thisMod, StringComparison.Ordinal))
					continue;
				if (!IsMainBoss(in f, facts, out _))
					continue;
				string reason = GroundReason(in f, facts);
				var parts = new List<int>();
				string stem = Stem(f.InternalName);
				foreach (ModdedNpcFacts g in facts)
					if (g.Type != f.Type && string.Equals(g.ModName, f.ModName, StringComparison.Ordinal) && !string.IsNullOrEmpty(g.InternalName)
					    && g.InternalName.StartsWith(stem, StringComparison.Ordinal) && !IsMainBoss(in g, facts, out _))
						parts.Add(g.Type);
				var stage = new BossStage
				{
					Id = IdOf(f.ModName, f.InternalName),
					Name = string.IsNullOrEmpty(f.DisplayName) ? f.InternalName : f.DisplayName,
					Mode = SummonMode.OnPlayer,
					Summon = new[] { f.Type },
					Cores = new[] { f.Type },
					Parts = parts.ToArray(),
					Icons = new[] { f.Type },
					NeedsGround = reason != null,
					GroundReason = reason,
					ModName = f.ModName,
					ModDisplayName = string.IsNullOrEmpty(f.ModDisplayName) ? f.ModName : f.ModDisplayName,
					LifeMax = f.LifeMax,
					Progression = f.Progression == 0f && f.ProgressionSource == null ? float.NaN : f.Progression,
					ProgressionSource = f.ProgressionSource,
					UnavailableReason = Unavailable(in f),
					DefaultSelected = false,
					Note = f.ModName,
				};
				stages.Add((stage, f.LifeMax, stage.Name));
			}
			stages.Sort((a, b) =>
			{
				int c = a.Life.CompareTo(b.Life);
				if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
				return c == 0 ? string.Compare(a.Stage.Id, b.Stage.Id, StringComparison.Ordinal) : c;
			});
			var list = new List<BossStage>(stages.Count);
			foreach (var s in stages)
				list.Add(s.Stage);
			return list;
		}

		/// <summary>One section of the screen per mod (user request): the mod's display name and its bosses, lowest life first.</summary>
		public sealed class ModSection
		{
			public string ModName, Title;
			public readonly List<BossStage> Stages = new();
		}

		/// <summary>The catalog's stages grouped by mod, sections in the order of the mods' display names (then internal names).</summary>
		public static List<ModSection> Sections(IReadOnlyList<BossStage> catalog)
		{
			var sections = new List<ModSection>();
			if (catalog == null)
				return sections;
			foreach (BossStage s in catalog)
			{
				if (!s.IsModded)
					continue;
				ModSection sec = sections.Find(x => x.ModName == s.ModName);
				if (sec == null)
				{
					sec = new ModSection { ModName = s.ModName, Title = s.ModDisplayName ?? s.ModName };
					sections.Add(sec);
				}
				sec.Stages.Add(s);   // the catalog is already lowest life first
			}
			sections.Sort((a, b) =>
			{
				int c = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
				return c == 0 ? string.Compare(a.ModName, b.ModName, StringComparison.Ordinal) : c;
			});
			return sections;
		}

		/// <summary>DesertScourgeHead -> DesertScourge, AresBody -> Ares (its cannons are AresLaserCannon...); any other name is its own stem.</summary>
		public static string Stem(string internalName)
		{
			if (string.IsNullOrEmpty(internalName))
				return "";
			if ((internalName.EndsWith("Head", StringComparison.Ordinal) || internalName.EndsWith("Body", StringComparison.Ordinal)) && internalName.Length > 4)
				return internalName[..^4];
			return internalName;
		}
	}
}
