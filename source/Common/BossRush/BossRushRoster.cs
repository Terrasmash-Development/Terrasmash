// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.BossRush
{
	/// <summary>How a stage's bosses are summoned (the Terraria adapter, BossRushSystem, performs it).</summary>
	public enum SummonMode
	{
		/// <summary>Terraria's own summon-item path: NPC.SpawnOnPlayer(local player, type) for every <see cref="BossStage.Summon"/> type.</summary>
		OnPlayer,
		/// <summary>
		/// NPC.SpawnBoss at a point above the arena anchor. For the bosses whose SpawnOnPlayer refuses outside their place
		/// (tModLoader decompile 2026-10-15, NPC.SpawnOnPlayer: Golem (245) needs a Lihzahrd altar tile within 20 tiles, Duke
		/// Fishron (370) needs the player's fishing bobber).
		/// </summary>
		NearAnchor,
	}

	/// <summary>
	/// What Terraria's own summon of a boss needs near the player before NPC.SpawnOnPlayer puts it in the world (it does nothing otherwise).
	/// tModLoader decompile 2026-10-15, ans-grab out_NPC_all.txt: NPC.SpawnOnPlayer is :89978-90322; its Golem case (:90004-90078) scans the
	/// tiles of the player's surroundings for a Lihzahrd altar and returns when there is none; its Duke Fishron case (:90080-90105) looks for
	/// the player's own fishing bobber and spawns nothing without one.
	/// </summary>
	public enum SummonNeed
	{
		None,
		/// <summary>A Lihzahrd altar within <see cref="SummonNeeds.AltarReach"/> tiles of the player; the Golem appears at the altar.</summary>
		LihzahrdAltar,
		/// <summary>One of the player's own fishing bobbers in the world; Duke Fishron appears at it (100 px below its centre).</summary>
		FishingBobber,
	}

	/// <summary>
	/// The Terraria-free side of <see cref="SummonNeed"/>: which boss needs what, the vanilla altar scan, and the words the player reads. The
	/// pause menu's Start boss fight here calls NPC.SpawnOnPlayer for every boss, the Golem and Duke Fishron included, so Terraria itself
	/// places them (at the altar, at the bobber); this class only says beforehand, and when nothing happens, why (Sol review of round 2,
	/// finding 6: the first version put them 30 tiles aside and 25 up with NPC.SpawnBoss, which no summon item does).
	/// </summary>
	public static class SummonNeeds
	{
		/// <summary>NPC.SpawnOnPlayer (:90010-90020): tiles x in [centre - 20, centre + 20) and y in [centre - 20, centre + 20) around the player's Center.</summary>
		public const int AltarReach = 20;

		/// <summary>The altar's anchor tile in the world: tile 237 (TileID.LihzahrdAltar), frame (18, 0) (:90025-90033).</summary>
		public const int AltarTileType = 237, AltarFrameX = 18, AltarFrameY = 0;

		public static SummonNeed Of(int npcType)
			=> npcType == BossRushRoster.Golem ? SummonNeed.LihzahrdAltar : npcType == BossRushRoster.DukeFishron ? SummonNeed.FishingBobber : SummonNeed.None;

		/// <summary>The need of a stage: the strongest need of the types it summons.</summary>
		public static SummonNeed Of(BossStage stage)
		{
			SummonNeed need = SummonNeed.None;
			if (stage != null)
				foreach (int type in stage.Summon)
					if (Of(type) != SummonNeed.None)
						need = Of(type);
			return need;
		}

		/// <summary>
		/// The vanilla altar scan, as Terraria runs it for the Golem: is there an altar anchor in the 40 x 40 tiles around the player's centre tile.
		/// <paramref name="isAltarAnchor"/> answers for one tile (the host reads Main.tile; a tile outside the world is not an altar).
		/// </summary>
		public static bool AltarNear(int centerTileX, int centerTileY, Func<int, int, bool> isAltarAnchor)
		{
			for (int x = centerTileX - AltarReach; x < centerTileX + AltarReach; x++)
				for (int y = centerTileY - AltarReach; y < centerTileY + AltarReach; y++)
					if (isAltarAnchor(x, y))
						return true;
			return false;
		}

		/// <summary>Why the summon would do nothing (the player reads it when the boss is skipped), or null when it needs nothing.</summary>
		public static string Missing(SummonNeed need) => need switch
		{
			SummonNeed.LihzahrdAltar => $"needs a Lihzahrd altar within {AltarReach} tiles of you (Terraria's summon puts the Golem on the altar, and there is none near)",
			SummonNeed.FishingBobber => "needs your fishing line in the world (Terraria's summon puts Duke Fishron at your bobber, and none of yours is out)",
			_ => null,
		};

		/// <summary>What to do beforehand (the picker shows it under the boss).</summary>
		public static string Hint(SummonNeed need) => need switch
		{
			SummonNeed.LihzahrdAltar => $"Stand within {AltarReach} tiles of a Lihzahrd altar: it appears there.",
			SummonNeed.FishingBobber => "Cast your fishing line first: it appears at your bobber.",
			_ => null,
		};
	}

	/// <summary>
	/// One stage of the boss rush, as declarative data (V3 Paquete F2: StageSpec). Terraria-free: the NPC types are vanilla
	/// NPCID numbers (verified against the tModLoader decompile of Terraria.ID.NPCID, 2026-10-15; BossRushSystem checks them
	/// again against NPCID at mod load and logs any mismatch). A future modded adapter adds stages with its own ids.
	///  - Cores: the NPCs whose REAL death (GlobalNPC.OnKill, which vanilla fires only from NPC.NPCLoot, never on a despawn)
	///    wins the stage. With <see cref="AllCoreTypesMustDie"/> every core type must have died (the Twins); otherwise every
	///    adopted core must have died (the Eater of Worlds: all its segments, whatever they transformed into).
	///  - Parts: pieces with their own life that the boss brings (hands, arms, fists, tentacles, Moon Lord's head and hands)
	///    and Minions: enemies it spawns (servants, probes, bees...). Both are owned by the stage: never required for the win,
	///    removed by the stage's cleanup if they are still there, protected from the clean-stage rule while the stage is on.
	/// </summary>
	public sealed class BossStage
	{
		public string Id;
		/// <summary>English, visible (the selection screen).</summary>
		public string Name;
		public SummonMode Mode = SummonMode.OnPlayer;
		public int[] Summon = Array.Empty<int>();
		public int[] Cores = Array.Empty<int>();
		public int[] Parts = Array.Empty<int>();
		public int[] Minions = Array.Empty<int>();
		public bool AllCoreTypesMustDie;
		/// <summary>The NPC types drawn on the selection screen (their vanilla textures), left to right.</summary>
		public int[] Icons = Array.Empty<int>();
		/// <summary>Chosen when the screen opens for the first time.</summary>
		public bool DefaultSelected = true;
		/// <summary>A short note shown under the name (English), or null.</summary>
		public string Note;
		/// <summary>
		/// v2: the boss depends on the ground (walks, hops, burrows, or grabs tiles): the stage's floor is extended to the whole
		/// blast-zone box (ArenaFloor); false = the normal Final Destination.
		/// </summary>
		public bool NeedsGround;
		/// <summary>br-worms-loot: why a mod boss needs the long floor (ModdedBossCatalog.GroundReason), for the log and the report; null otherwise.</summary>
		public string GroundReason;
		/// <summary>v2: the mod that adds this boss (null = vanilla; its internal name and its display name); why it cannot be fought (null = it can).</summary>
		public string ModName, ModDisplayName;
		/// <summary>
		/// The core NPC's max life (the mod catalog: SetDefaults in the world; the vanilla roster: Classic mode, Terraria's NPC.SetDefaults
		/// from the decompile, 2026-10-15; the Twins both eyes, the Eater of Worlds every segment). The measure of the run's order.
		/// </summary>
		public int LifeMax;
		/// <summary>
		/// v2.2: where the boss sits in the game's progression, on Boss Checklist's scale (BossChecklist 2.2.4 BossTracker: King
		/// Slime 1, Eye 2, Eater/Brain 3, Queen Bee 4, Skeletron 5, Deerclops 6, Wall of Flesh 7, Queen Slime 8, Twins 9, Destroyer 10,
		/// Prime 11, Plantera 12, Golem 13, Fishron 14, Empress 15, Betsy 16, Cultist 17, Moon Lord 18; mods register their own
		/// values in between). NaN = unknown (a mod boss nobody placed: the life fallback). <see cref="ProgressionSource"/> says who said so.
		/// </summary>
		public float Progression = float.NaN;
		public string ProgressionSource;
		public bool HasProgression => !float.IsNaN(Progression);
		public string UnavailableReason;

		public bool IsModded => ModName != null;
		public bool Available => UnavailableReason == null;

		public bool IsCore(int type) => Array.IndexOf(Cores, type) >= 0;
		public bool IsPart(int type) => Array.IndexOf(Parts, type) >= 0;
		public bool IsMinion(int type) => Array.IndexOf(Minions, type) >= 0;
		/// <summary>Every type the stage owns (cores, parts and minions).</summary>
		public bool InFamily(int type) => IsCore(type) || IsPart(type) || IsMinion(type);

		public NpcRole RoleOf(int type) => IsCore(type) ? NpcRole.Core : IsPart(type) ? NpcRole.Part : NpcRole.Minion;

		public override string ToString() => $"{Id} ({Name})";
	}

	/// <summary>What a tracked NPC is to its stage.</summary>
	public enum NpcRole { Core, Part, Minion }

	/// <summary>
	/// The vanilla roster in Terraria's progression order (user decision 2026-10-15: "from King Slime to the Moon Lord", the
	/// player picks which ones). Each main boss once; event bosses and the Wall of Flesh are out (see TASK_REPORT.md). The
	/// numbers are NPCID values; the names in the comments are NPCID's field names.
	/// </summary>
	public static class BossRushRoster
	{
		// NPCID values (tModLoader decompile, Terraria.ID.NPCID, 2026-10-15)
		public const int BlueSlime = 1, EyeofCthulhu = 4, ServantofCthulhu = 5, EaterofWorldsHead = 13, EaterofWorldsBody = 14, EaterofWorldsTail = 15,
			SkeletronHead = 35, SkeletronHand = 36, KingSlime = 50, Retinazer = 125, Spazmatism = 126, SkeletronPrime = 127, PrimeCannon = 128,
			PrimeSaw = 129, PrimeVice = 130, PrimeLaser = 131, TheDestroyer = 134, TheDestroyerBody = 135, TheDestroyerTail = 136, Probe = 139,
			Bee = 210, BeeSmall = 211, QueenBee = 222, Golem = 245, GolemHead = 246, GolemFistLeft = 247, GolemFistRight = 248, GolemHeadFree = 249,
			Plantera = 262, PlanterasHook = 263, PlanterasTentacle = 264, Spore = 265, BrainofCthulhu = 266, Creeper = 267, DukeFishron = 370,
			Sharkron = 372, Sharkron2 = 373, MoonLordHead = 396, MoonLordHand = 397, MoonLordCore = 398, MoonLordFreeEye = 400,
			MoonLordLeechBlob = 401, CultistBoss = 439, CultistBossClone = 440, CultistDragonHead = 454, CultistDragonBody1 = 455,
			CultistDragonBody2 = 456, CultistDragonBody3 = 457, CultistDragonBody4 = 458, CultistDragonTail = 459, AncientLight = 522,
			AncientDoom = 523, SlimeSpiked = 535, HallowBoss = 636, QueenSlimeBoss = 657, QueenSlimeMinionBlue = 658, QueenSlimeMinionPink = 659,
			QueenSlimeMinionPurple = 660, Deerclops = 668;

		/// <summary>The stages, in order. The list is versioned by <see cref="Version"/> (a saved choice of another version is dropped).</summary>
		public static readonly IReadOnlyList<BossStage> Default = new[]
		{
			new BossStage { Id = "king-slime", Progression = 1f, LifeMax = 2000, Name = "King Slime", Summon = new[] { KingSlime }, Cores = new[] { KingSlime },
				Minions = new[] { BlueSlime, SlimeSpiked }, Icons = new[] { KingSlime }, NeedsGround = true },
			new BossStage { Id = "eye-of-cthulhu", Progression = 2f, LifeMax = 2800, Name = "Eye of Cthulhu", Summon = new[] { EyeofCthulhu }, Cores = new[] { EyeofCthulhu },
				Minions = new[] { ServantofCthulhu }, Icons = new[] { EyeofCthulhu } },
			new BossStage { Id = "eater-of-worlds", Progression = 3f, LifeMax = 7500, Name = "Eater of Worlds", Summon = new[] { EaterofWorldsHead },
				Cores = new[] { EaterofWorldsHead, EaterofWorldsBody, EaterofWorldsTail }, Icons = new[] { EaterofWorldsHead }, Note = "every segment", NeedsGround = true },
			new BossStage { Id = "brain-of-cthulhu", Progression = 3f, LifeMax = 1250, Name = "Brain of Cthulhu", Summon = new[] { BrainofCthulhu }, Cores = new[] { BrainofCthulhu },
				Minions = new[] { Creeper }, Icons = new[] { BrainofCthulhu } },
			new BossStage { Id = "queen-bee", Progression = 4f, LifeMax = 3400, Name = "Queen Bee", Summon = new[] { QueenBee }, Cores = new[] { QueenBee },
				Minions = new[] { Bee, BeeSmall }, Icons = new[] { QueenBee } },
			new BossStage { Id = "skeletron", Progression = 5f, LifeMax = 4400, Name = "Skeletron", Summon = new[] { SkeletronHead }, Cores = new[] { SkeletronHead },
				Parts = new[] { SkeletronHand }, Icons = new[] { SkeletronHead } },
			new BossStage { Id = "deerclops", Progression = 6f, LifeMax = 7000, Name = "Deerclops", Summon = new[] { Deerclops }, Cores = new[] { Deerclops }, Icons = new[] { Deerclops }, NeedsGround = true },
			new BossStage { Id = "queen-slime", Progression = 8f, LifeMax = 18000, Name = "Queen Slime", Summon = new[] { QueenSlimeBoss }, Cores = new[] { QueenSlimeBoss },
				Minions = new[] { QueenSlimeMinionBlue, QueenSlimeMinionPink, QueenSlimeMinionPurple }, Icons = new[] { QueenSlimeBoss }, NeedsGround = true },
			new BossStage { Id = "the-twins", Progression = 9f, LifeMax = 43000, Name = "The Twins", Summon = new[] { Retinazer, Spazmatism }, Cores = new[] { Retinazer, Spazmatism },
				AllCoreTypesMustDie = true, Icons = new[] { Retinazer, Spazmatism }, Note = "both eyes" },
			new BossStage { Id = "the-destroyer", Progression = 10f, LifeMax = 80000, Name = "The Destroyer", Summon = new[] { TheDestroyer }, Cores = new[] { TheDestroyer },
				Parts = new[] { TheDestroyerBody, TheDestroyerTail }, Minions = new[] { Probe }, Icons = new[] { TheDestroyer }, NeedsGround = true },
			new BossStage { Id = "skeletron-prime", Progression = 11f, LifeMax = 28000, Name = "Skeletron Prime", Summon = new[] { SkeletronPrime }, Cores = new[] { SkeletronPrime },
				Parts = new[] { PrimeCannon, PrimeSaw, PrimeVice, PrimeLaser }, Icons = new[] { SkeletronPrime } },
			new BossStage { Id = "plantera", Progression = 12f, LifeMax = 30000, Name = "Plantera", Summon = new[] { Plantera }, Cores = new[] { Plantera },
				Parts = new[] { PlanterasHook, PlanterasTentacle }, Minions = new[] { Spore }, Icons = new[] { Plantera }, NeedsGround = true },
			new BossStage { Id = "golem", Progression = 13f, LifeMax = 15000, Name = "Golem", Mode = SummonMode.NearAnchor, Summon = new[] { Golem }, Cores = new[] { Golem },
				Parts = new[] { GolemHead, GolemFistLeft, GolemFistRight, GolemHeadFree }, Icons = new[] { Golem }, NeedsGround = true },
			new BossStage { Id = "duke-fishron", Progression = 14f, LifeMax = 60000, Name = "Duke Fishron", Mode = SummonMode.NearAnchor, Summon = new[] { DukeFishron }, Cores = new[] { DukeFishron },
				Minions = new[] { Sharkron, Sharkron2 }, Icons = new[] { DukeFishron } },
			new BossStage { Id = "empress-of-light", Progression = 15f, LifeMax = 70000, Name = "Empress of Light", Summon = new[] { HallowBoss }, Cores = new[] { HallowBoss },
				Icons = new[] { HallowBoss }, Note = "deadly by day" },
			new BossStage { Id = "lunatic-cultist", Progression = 17f, LifeMax = 32000, Name = "Lunatic Cultist", Summon = new[] { CultistBoss }, Cores = new[] { CultistBoss },
				Parts = new[] { CultistBossClone }, Minions = new[] { CultistDragonHead, CultistDragonBody1, CultistDragonBody2, CultistDragonBody3,
					CultistDragonBody4, CultistDragonTail, AncientLight, AncientDoom }, Icons = new[] { CultistBoss } },
			new BossStage { Id = "moon-lord", Progression = 18f, LifeMax = 50000, Name = "Moon Lord", Summon = new[] { MoonLordCore }, Cores = new[] { MoonLordCore },
				Parts = new[] { MoonLordHead, MoonLordHand, MoonLordFreeEye }, Minions = new[] { MoonLordLeechBlob }, Icons = new[] { MoonLordHead } },
		};

		/// <summary>Bumped when the order or the ids change (a remembered choice of another version is forgotten).</summary>
		public const int Version = 1;

		public static int IndexOf(string id)
		{
			for (int i = 0; i < Default.Count; i++)
				if (string.Equals(Default[i].Id, id, StringComparison.Ordinal))
					return i;
			return -1;
		}

		public static BossStage Find(string id)
		{
			int i = IndexOf(id);
			return i < 0 ? null : Default[i];
		}
	}

	/// <summary>
	/// The boss rush of one match, as plain data the match plan carries (TerrasmashMatchPlan.BossRush): the chosen stages in
	/// roster order and the music choice (user decision G13/U16: in the boss rush the player chooses whether the Smash song
	/// beats Terraria's boss music; Terraria's wins by default, as everywhere else).
	/// </summary>
	public sealed class BossRushPlan
	{
		public readonly List<string> StageIds = new();
		public bool SmashMusicWins;
		/// <summary>v2: Boss Rush's own Custom Rules (lives, the lives regained per boss, Terraria's bosses in or out); the defaults when absent.</summary>
		public int Stock = BossRushRules.DefaultStock, Regain = BossRushRules.DefaultRegain;
		public bool IncludeVanilla = true;
		/// <summary>v2.1: Stock (percent, knockback, the engine's stocks; the default) or Stamina (HP, the host's lives).</summary>
		public BossRushMode Mode = BossRushRules.DefaultMode;
		public bool StaminaMode => Mode == BossRushMode.Stamina;
		/// <summary>The lives back per boss as a number (Regain All = the stock).</summary>
		public int EffectiveRegain => Regain < 0 ? Stock : Math.Clamp(Regain, 0, Stock);
		/// <summary>v2: the "Mod bosses" the player chose (their stages, from the catalog of the session: ModdedBossCatalog), after the vanilla ones.</summary>
		public readonly List<BossStage> ModdedStages = new();
		/// <summary>hotfix-bossrush (items 3 and 4): the run's Smash songs (Boss Rush Rules > Smash Songs); Final Destination only when absent.</summary>
		public UI.Css.SongPicks Songs = new();

		public int Count => StageIds.Count + ModdedStages.Count;

		/// <summary>The chosen Terraria stages in roster order (empty when Terraria's bosses are off); unknown ids are skipped.</summary>
		public List<BossStage> VanillaStages()
		{
			var list = new List<BossStage>();
			if (!IncludeVanilla)
				return list;
			foreach (BossStage s in BossRushRoster.Default)
				if (StageIds.Contains(s.Id))
					list.Add(s);
			return list;
		}

		/// <summary>Every stage this plan may play: the Terraria ones in roster order, then the chosen mod bosses in their catalog order (before the run's roll: BossRushRunBuilder).</summary>
		public List<BossStage> Stages()
		{
			List<BossStage> list = VanillaStages();
			foreach (BossStage s in ModdedStages)
				if (s.Available)
					list.Add(s);
			return list;
		}

		/// <summary>The plan of a selection mask over the roster (true = fight it), the rules and the chosen mod bosses.</summary>
		public static BossRushPlan FromSelection(IReadOnlyList<bool> selected, bool smashMusicWins, BossRushRules rules = null,
		                                         IReadOnlyList<BossStage> modded = null, IReadOnlyList<bool> moddedSelected = null)
		{
			var p = new BossRushPlan { SmashMusicWins = smashMusicWins };
			if (rules != null) { p.Stock = rules.Stock; p.Regain = rules.Regain; p.SmashMusicWins = rules.SmashMusicWins; p.IncludeVanilla = rules.IncludeVanilla; p.Mode = rules.Mode; p.Songs = (rules.Songs ?? new UI.Css.SongPicks()).Clone(); }
			for (int i = 0; i < BossRushRoster.Default.Count; i++)
				if (selected != null && i < selected.Count && selected[i])
					p.StageIds.Add(BossRushRoster.Default[i].Id);
			if (modded != null && moddedSelected != null)
				for (int i = 0; i < modded.Count && i < moddedSelected.Count; i++)
					if (moddedSelected[i] && modded[i] != null && modded[i].Available)
						p.ModdedStages.Add(modded[i]);
			return p;
		}

		/// <summary>Flat fields for the plan's dictionary (TerrasmashMatchPlan.ToFields): the vanilla ids, then the mod ids.</summary>
		public string IdsField
		{
			get
			{
				var ids = new List<string>(StageIds);
				foreach (BossStage s in ModdedStages)
					ids.Add(s.Id);
				return string.Join(",", ids);
			}
		}

		/// <summary>The modded stages cannot be rebuilt from ids alone (the catalog is the session's): <paramref name="catalog"/> resolves them.</summary>
		public static BossRushPlan FromFields(string ids, bool smashMusicWins, int stock = BossRushRules.DefaultStock, int regain = BossRushRules.DefaultRegain,
		                                      IReadOnlyList<BossStage> catalog = null, bool includeVanilla = true, int mode = (int)BossRushRules.DefaultMode)
		{
			var p = new BossRushPlan { SmashMusicWins = smashMusicWins, IncludeVanilla = includeVanilla, Mode = BossRushRules.ModeOf(mode) };
			p.Stock = Math.Clamp(stock, BossRushRules.MinStock, BossRushRules.MaxStock);
			p.Regain = regain < 0 ? BossRushRules.RegainAll : Math.Clamp(regain, 0, p.Stock);
			if (!string.IsNullOrEmpty(ids))
				foreach (string id in ids.Split(','))
				{
					if (BossRushRoster.IndexOf(id) >= 0 && !p.StageIds.Contains(id))
						p.StageIds.Add(id);
					else if (catalog != null && id.StartsWith(ModdedBossCatalog.IdPrefix, StringComparison.Ordinal))
						foreach (BossStage s in catalog)
							if (s.Id == id && !p.ModdedStages.Contains(s)) { p.ModdedStages.Add(s); break; }
				}
			return p;
		}

		public override string ToString() => $"{Count} boss(es): {IdsField}; {BossRushRules.ModeName(Mode)}, lives {Stock}, regain {BossRushRules.RegainName(Regain)}; Terraria bosses {(IncludeVanilla ? "on" : "off")}; music {(SmashMusicWins ? "Smash" : "Terraria")}; Smash songs {Songs}";
	}
}
