// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Physics;
using MeleeTerraria.Common.Terrasmash;

// Task br-worms-loot (2026-10-15 22:10-22:28): synthetic tests of the pure pieces of
//   1. worm / ground detection for mod bosses (ModdedBossCatalog.GroundReason) against Calamity 2.2.2's real class flags,
//   2. where every boss spawns (BossSpawn) in the arena, with a port of NPC.SpawnOnPlayer's random placement as the control,
//   3. the Destroyer's first seconds (a port of AI_037's head movement),
//   4. every escape / despawn condition of every roster boss (BossEscapeAudit),
//   5. no loot / no world flags / no town NPC from a run (RunSideEffects, ProgressLedger) against a model of NPC.NPCLoot.
// Evidence level: synthetic test (ports of the decompiled code; nothing here ran inside Terraria).
static class BossSpawnTests
{
	static Action<string, bool, string> _check;

	static void Check(string what, bool ok, string detail = "") => _check(what, ok, detail);

	public static void Run(Action<string, bool, string> check)
	{
		_check = check;
		Console.WriteLine("== 22. br-worms-loot: worms and walkers among the mod bosses need the long floor ==");
		ModGround();
		Console.WriteLine("== 23. br-worms-loot: where every boss spawns (BossSpawn) and where SpawnOnPlayer's random tile would put it ==");
		Spawns();
		Console.WriteLine("== 23b. fix-1225-h: a boss that collides with tiles never appears inside blocks ==");
		Blocked();
		Console.WriteLine("== 24. br-worms-loot: the Destroyer's first seconds from its spawn point (AI_037 head model) ==");
		DestroyerSeconds();
		Console.WriteLine("== 25. br-worms-loot: every escape / despawn condition of every boss in the arena (BossEscapeAudit) ==");
		Escapes();
		EaterAndBrain();
		Console.WriteLine("== 26. br-worms-loot: no loot, no death events, no world flags, no town NPC from a run ==");
		SideEffects();
	}

	// ================================================================ 22. mod bosses

	static int _type = 20000;

	static ModdedNpcFacts Fact(string mod, string cls, bool boss, bool head, bool noGravity, bool noTile, bool behind, int life, bool dontDamage = false, int ai = -1)
		=> new() { Type = _type++, ModName = mod, ModDisplayName = mod, InternalName = cls, DisplayName = cls, Boss = boss, HasBossHead = head, NoGravity = noGravity, NoTileCollide = noTile, BehindTiles = behind, LifeMax = life, DontTakeDamage = dontDamage, AiStyle = ai };

	/// <summary>
	/// Calamity 2.2.2's NPC classes as the catalog sees them after SetDefaults: class, boss, boss head icon, noGravity, noTileCollide, behindTiles,
	/// life, dontTakeDamage. Read from the user's own CalamityMod.dll (product-builds/ans-bossrush/calamity, decompiled read-only with the
	/// ILSpy-based tool of ans-bossrush) on 2026-10-15; every row has aiStyle -1 (Calamity's own AI). AquaticScourge* is listed as ContentSamples sees it:
	/// its head sets boss = true only in its AI once hit (AquaticScourgeHead.cs :280-291), so the catalog does not list it at all.
	/// </summary>
	static readonly (string Class, bool Boss, bool Head, bool NoGravity, bool NoTile, bool Behind, int Life, bool Invulnerable)[] Calamity =
	{
		("Yharon", true, true, true, true, false, 1000000, false),
		("SupremeCalamitas", true, true, true, true, false, 750000, false),
		("StormWeaverBody", true, false, true, true, true, 825000, false),
		("StormWeaverHead", true, true, true, true, true, 825000, false),
		("StormWeaverTail", true, false, true, true, true, 825000, false),
		("SlimeGodCore", true, true, true, true, false, 420, true),
		("Signus", true, true, true, true, false, 250000, false),
		("RavagerBody", true, true, true, true, false, 30000, false),
		("Providence", true, true, true, true, false, 250000, false),
		("ProfanedGuardianCommander", true, true, true, true, false, 80000, false),
		("PrimordialWyrmHead", true, true, true, true, true, 2500000, false),
		("Polterghast", true, true, true, true, false, 280000, false),
		("PlaguebringerGoliath", true, true, true, true, false, 70000, false),
		("PerforatorHive", true, true, true, true, false, 4000, false),
		("THELORDE", true, false, false, false, false, 2500000, false),
		("OldDuke", true, true, true, true, false, 400000, false),
		("Anahita", true, true, true, true, false, 25000, false),
		("Leviathan", true, true, true, true, false, 50000, false),
		("HiveMind", true, true, false, false, false, 5000, false),
		("ThanatosBody1", true, false, true, true, true, 960000, false),
		("ThanatosBody2", true, false, true, true, true, 960000, false),
		("ThanatosHead", true, true, true, true, true, 800000, false),
		("ThanatosTail", true, false, true, true, true, 960000, false),
		("Artemis", true, true, true, true, false, 1000000, false),
		("AresBody", true, true, true, true, false, 1000000, false),
		("AresGaussNuke", true, false, true, true, false, 1000000, false),
		("AresLaserCannon", true, false, true, true, false, 1000000, false),
		("AresPlasmaFlamethrower", true, false, true, true, false, 1000000, false),
		("AresTeslaCannon", true, false, true, true, false, 1000000, false),
		("Apollo", true, true, true, true, false, 1000000, false),
		("DevourerofGodsBody", true, false, true, true, true, 760000, false),
		("DevourerofGodsHead", true, true, true, true, true, 750000, false),
		("DevourerofGodsTail", true, false, true, true, true, 760000, false),
		("DesertScourgeBody", true, false, true, true, true, 4200, false),
		("DesertScourgeHead", true, true, true, true, true, 4000, false),
		("DesertScourgeTail", true, false, true, true, true, 4200, false),
		("Cryogen", true, true, true, true, false, 25000, false),
		("Crabulon", true, true, false, false, false, 3500, false),
		("CeaselessVoid", true, true, true, true, false, 50000, false),
		("CalamitasClone", true, true, true, true, false, 30000, false),
		("Dragonfolly", true, true, true, true, false, 150000, false),
		("BrimstoneElemental", true, true, true, true, false, 30000, false),
		("AstrumDeusBody", true, false, true, true, true, 200000, false),
		("AstrumDeusHead", true, true, true, true, true, 150000, false),
		("AstrumDeusTail", true, false, true, true, true, 200000, false),
		("AstrumAureus", true, true, true, true, false, 75000, false),
		("AquaticScourgeHead", false, true, true, true, true, 40000, false),
		("AquaticScourgeBody", false, false, true, true, true, 40000, false),
		("AquaticScourgeBodyAlt", false, false, true, true, true, 40000, false),
		("AquaticScourgeTail", false, false, true, true, true, 40000, false),
		("PrimordialWyrmBody", false, false, true, true, true, 2500000, true),
		("PrimordialWyrmTail", false, false, true, true, true, 2500000, true),
		("EbonianPaladin", false, false, false, false, false, 10000, false),
		("CrimulanPaladin", false, false, false, false, false, 10000, false),
	};

	static void ModGround()
	{
		var facts = Calamity.Select(c => Fact("CalamityMod", c.Class, c.Boss, c.Head, c.NoGravity, c.NoTile, c.Behind, c.Life, c.Invulnerable)).ToList();
		for (int i = 0; i < facts.Count; i++)
			if (facts[i].InternalName == "THELORDE") { var f = facts[i]; f.CountedAsBoss = true; facts[i] = f; }   // no boss head icon, but the user's run of 2026-10-15 21:56 listed it: tModLoader counts it as a boss
		var catalog = ModdedBossCatalog.Build(facts, "MeleeTerraria");
		var byName = catalog.ToDictionary(s => s.Id.Substring(s.Id.IndexOf('/') + 1));
		string[] worms = { "DesertScourgeHead", "StormWeaverHead", "DevourerofGodsHead", "AstrumDeusHead", "ThanatosHead", "PrimordialWyrmHead" };
		string[] walkers = { "Crabulon", "HiveMind", "THELORDE", "RavagerBody", "AstrumAureus" };
		var sb = new StringBuilder();
		sb.AppendLine("Calamity 2.2.2, every main boss the catalog lists, with its NeedsGround and why:");
		foreach (BossStage s in catalog.OrderBy(s => s.Id))
			sb.AppendLine($"  {s.Id.Substring(s.Id.IndexOf('/') + 1),-26} NeedsGround={(s.NeedsGround ? "YES" : "no ")} {s.GroundReason}{(s.Available ? "" : " [N/A: " + s.UnavailableReason + "]")}");
		Console.Write(sb.ToString());
		Check("every Calamity worm head is a stage that needs the long floor, by its class family (aiStyle -1 everywhere, so the vanilla aiStyle test saw none of them): " + string.Join(", ", worms),
			worms.All(w => byName.TryGetValue(w, out BossStage s) && s.NeedsGround && s.GroundReason.StartsWith("worm", StringComparison.Ordinal)), string.Join(",", worms.Where(w => !byName.TryGetValue(w, out BossStage s) || !s.NeedsGround)));
		Check("the walkers need it too: Crabulon, Hive Mind, THELORDE by gravity, the Ravager and Astrum Aureus by the named exceptions (their AI turns tile collision / gravity on): " + string.Join(", ", walkers),
			walkers.All(w => byName.TryGetValue(w, out BossStage s) && s.NeedsGround), string.Join(",", walkers.Where(w => !byName.TryGetValue(w, out BossStage s) || !s.NeedsGround)));
		var fliers = catalog.Where(s => !worms.Contains(s.Id.Substring(s.Id.IndexOf('/') + 1)) && !walkers.Contains(s.Id.Substring(s.Id.IndexOf('/') + 1))).ToList();
		Check("every other Calamity boss flies and keeps Final Destination's normal deck (" + fliers.Count + "): " + string.Join(", ", fliers.Select(s => s.Id.Substring(s.Id.IndexOf('/') + 1))), fliers.Count > 0 && fliers.All(s => !s.NeedsGround));
		Check("the Slime God's core (cannot be hurt directly) is listed unavailable, never summoned", byName["SlimeGodCore"].UnavailableReason == "cannot be hurt directly");
		var aquatic = facts.First(f => f.InternalName == "AquaticScourgeHead");
		Check("Aquatic Scourge: the head is a worm by its family (AquaticScourgeBody, BodyAlt, Tail), but the catalog does not list it (SetDefaults leaves boss = false; its AI sets it): not a stage", ModdedBossCatalog.GroundReason(in aquatic, facts) != null && !byName.ContainsKey("AquaticScourgeHead"));

		// the generic rule on synthetic mods
		var syn = new List<ModdedNpcFacts>
		{
			Fact("A", "VoidWyrmHead", true, true, true, true, false, 9000), Fact("A", "VoidWyrmBody", false, false, true, true, false, 9000), Fact("A", "VoidWyrmTail", false, false, true, true, false, 9000),
			Fact("B", "SerpentHead", true, true, true, true, false, 9000),                                    // a head name with no body or tail class: not a worm
			Fact("C", "Coil", true, true, true, true, true, 9000),                                           // a burrower by flags alone
			Fact("D", "Maw", true, true, true, false, false, 9000, ai: 6),                                   // the vanilla worm AI
			Fact("E", "Annihilator", true, true, true, false, false, 9000, ai: 37),                          // the Destroyer's AI
			Fact("F", "Roc", true, true, true, true, false, 9000),                                           // a flier
			Fact("G", "TitanHead", true, true, true, true, false, 9000), Fact("H", "TitanBody1", false, false, true, true, false, 9000),   // the body is another mod's: no worm
			Fact("I", "ChainHead", true, true, true, true, false, 9000), Fact("I", "ChainBodyAlt", false, false, true, true, false, 9000),
		};
		string R(string mod, string cls) { var f = syn.First(x => x.ModName == mod && x.InternalName == cls); return ModdedBossCatalog.GroundReason(in f, syn); }
		Check("worm by class family: VoidWyrmHead with VoidWyrmBody + VoidWyrmTail", R("A", "VoidWyrmHead") != null && R("A", "VoidWyrmHead").StartsWith("worm", StringComparison.Ordinal));
		Check("a head name alone is not a worm (SerpentHead has no body or tail class), and a body class of another mod does not count (TitanHead / TitanBody1)", R("B", "SerpentHead") == null && R("G", "TitanHead") == null);
		Check("BodyAlt and BodyN count as body classes (ChainHead with ChainBodyAlt)", R("I", "ChainHead") != null);
		Check("a burrower by flags (behindTiles + noTileCollide), the vanilla worm AI (aiStyle 6) and the Destroyer's (37) need the floor; a plain flier does not",
			R("C", "Coil") != null && R("D", "Maw") != null && R("E", "Annihilator") != null && R("F", "Roc") == null);
		Check("runtime net: a live core with gravity on, tile collision on or a worm AI is a ground boss; a free flier is not",
			BossSpawn.RuntimeGroundReason(-1, false, true) != null && BossSpawn.RuntimeGroundReason(-1, true, false) != null && BossSpawn.RuntimeGroundReason(6, true, true) != null && BossSpawn.RuntimeGroundReason(37, true, true) != null && BossSpawn.RuntimeGroundReason(-1, true, true) == null);
		Check("worm stages (vanilla Eater / Destroyer, mod worms) spawn at the plan; walkers and fliers keep SpawnOnPlayer",
			BossSpawn.UsesExplicitPoint(BossRushRoster.Find("the-destroyer")) && BossSpawn.UsesExplicitPoint(BossRushRoster.Find("eater-of-worlds")) && BossSpawn.UsesExplicitPoint(byName["DesertScourgeHead"]) && BossSpawn.UsesExplicitPoint(byName["ThanatosHead"])
			&& !BossSpawn.UsesExplicitPoint(BossRushRoster.Find("king-slime")) && !BossSpawn.UsesExplicitPoint(BossRushRoster.Find("the-twins")) && !BossSpawn.UsesExplicitPoint(byName["Crabulon"]) && !BossSpawn.UsesExplicitPoint(byName["Yharon"]));
	}

	// ================================================================ 23. spawns

	/// <summary>The roster's bodies at spawn (width, height in px): Terraria's SetDefaults in product-builds/ans-grab/decomp/out_NPC_all.txt (type id -> :line), King Slime at its largest (x1.25 scale at full life).</summary>
	static readonly (string Id, int Type, int W, int H)[] Bodies =
	{
		("king-slime", 50, 123, 115), ("eye-of-cthulhu", 4, 100, 110), ("eater-of-worlds", 13, 38, 38), ("brain-of-cthulhu", 266, 160, 110), ("queen-bee", 222, 66, 66),
		("skeletron", 35, 80, 102), ("deerclops", 668, 60, 154), ("queen-slime", 657, 114, 100), ("the-twins", 125, 100, 110), ("the-destroyer", 134, 38, 38),
		("skeletron-prime", 127, 80, 102), ("plantera", 262, 86, 86), ("golem", 245, 140, 140), ("duke-fishron", 370, 150, 100), ("empress-of-light", 636, 100, 100),
		("lunatic-cultist", 439, 24, 50), ("moon-lord", 398, 46, 66),
	};

	sealed class Scenario
	{
		public string Name;
		public int WorldW, WorldH, AnchorTileX, AnchorTileY, SurfaceRow;
		public override string ToString() => $"{Name}: world {WorldW}x{WorldH}, anchor ({AnchorTileX}, {AnchorTileY}), terrain from row {SurfaceRow}";
	}

	static readonly Scenario[] Scenarios =
	{
		new() { Name = "mid-world sky (the user's)", WorldW = 6400, WorldH = 1800, AnchorTileX = 3260, AnchorTileY = 292, SurfaceRow = 560 },
		new() { Name = "left edge", WorldW = 6400, WorldH = 1800, AnchorTileX = 70, AnchorTileY = 292, SurfaceRow = 560 },
		new() { Name = "right edge", WorldW = 6400, WorldH = 1800, AnchorTileX = 6400 - 70, AnchorTileY = 292, SurfaceRow = 560 },
		new() { Name = "near the top", WorldW = 4200, WorldH = 1200, AnchorTileX = 2100, AnchorTileY = 70, SurfaceRow = 300 },
		new() { Name = "near the bottom (terrain 40 tiles under the deck)", WorldW = 4200, WorldH = 1200, AnchorTileX = 2100, AnchorTileY = 1060, SurfaceRow = 1100 },
		new() { Name = "hill 60 tiles under the deck", WorldW = 6400, WorldH = 1800, AnchorTileX = 3260, AnchorTileY = 292, SurfaceRow = 352 },
	};

	static readonly FinalDestinationShape Fd = TestShapes.FinalDestination();

	/// <summary>The floor's footprint the mod builds on a 2560x1440 screen (the user's), and a 3840x2160 one.</summary>
	static ArenaFloor.Footprint FloorFor(int w, int h) => ArenaFloor.FootprintFor(ArenaFloor.VisibleWorldRect(w, h, ArenaFloor.TerrariaForcedMinimumZoom(w, h)));

	static BossSpawn.Arena ArenaOf(Scenario s, bool extended, ArenaFloor.Footprint floor)
	{
		float ax = s.AnchorTileX * 16f + 8f, ay = s.AnchorTileY * 16f;
		float tp = MeleeUnits.ToPixels;
		float support = extended ? floor.HalfWidth * 16f : Fd.DeckWidthTiles * 8f;
		return new BossSpawn.Arena(ax, ay, ax + FinalDestinationShape.BlastLeftUnits * tp, ay - FinalDestinationShape.BlastTopUnits * tp, ax + FinalDestinationShape.BlastRightUnits * tp, ay - FinalDestinationShape.BlastBottomUnits * tp, support, s.WorldW, s.WorldH);
	}

	/// <summary>Terraria's solid tiles in the scenario: terrain from the surface row down, Final Destination's rows, and the extended floor's box when it stands.</summary>
	static Func<int, int, bool> Solid(Scenario s, bool extended, ArenaFloor.Footprint floor)
	{
		return (x, y) =>
		{
			if (x < 0 || y < 0 || x >= s.WorldW || y >= s.WorldH) return false;
			if (y >= s.SurfaceRow) return true;
			int dy = y - s.AnchorTileY;
			if (extended && dy >= 0 && dy <= floor.RowsDown && Math.Abs(x - s.AnchorTileX) <= floor.HalfWidth) return true;
			return dy >= 0 && dy < Fd.Rows && Math.Abs(x - s.AnchorTileX) <= Fd.RowHalfTiles[dy];
		};
	}

	/// <summary>
	/// Round 3 (review finding 3): what is really in the way in a scenario: the scenario's solid tiles (Terraria's strict box-overlap test, as
	/// Collision.SolidCollision) and one player standing on the deck at <paramref name="playerX"/>.
	/// </summary>
	static BossSpawn.Obstacles Obs(Scenario sc, bool extended, ArenaFloor.Footprint floor, float playerX)
	{
		var solid = Solid(sc, extended, floor);
		return new BossSpawn.Obstacles
		{
			Solid = (l, t, w, h) => TouchesSolid(solid, l, t, w, h),
			Players = new[] { new BossFleeRules.Box(playerX - 10f, sc.AnchorTileY * 16f - 48f, 20f, 48f) },
		};
	}

	static bool TouchesSolid(Func<int, int, bool> solid, float l, float t, float w, float h)
	{
		for (int tx = (int)Math.Floor(l / 16f); tx <= (int)Math.Floor((l + w) / 16f); tx++)
			for (int ty = (int)Math.Floor(t / 16f); ty <= (int)Math.Floor((t + h) / 16f); ty++)
				if (solid(tx, ty) && l + w > tx * 16 && l < tx * 16 + 16 && t + h > ty * 16 && t < ty * 16 + 16)
					return true;
		return false;
	}

	/// <summary>The first solid row at or below y in column x (int.MaxValue when none): the same grid as <see cref="Solid"/>, answered without scanning (the ring port asks ~10^8 times).</summary>
	static Func<int, int, int> NextSolid(Scenario s, bool extended, ArenaFloor.Footprint floor)
	{
		return (x, y) =>
		{
			if (x < 0 || x >= s.WorldW) return int.MaxValue;
			int best = Math.Max(y, s.SurfaceRow);
			int dx = Math.Abs(x - s.AnchorTileX), top = s.AnchorTileY, bottom = -1;
			if (extended && dx <= floor.HalfWidth) bottom = s.AnchorTileY + floor.RowsDown;
			else
			{
				int last = -1;
				for (int r = 0; r < Fd.Rows; r++) { if (dx <= Fd.RowHalfTiles[r]) last = r; else break; }
				if (last >= 0) bottom = s.AnchorTileY + last;
			}
			if (bottom >= top && y <= bottom) best = Math.Min(best, Math.Max(y, top));
			return best >= s.WorldH ? int.MaxValue : best;
		};
	}

	/// <summary>
	/// A port of NPC.SpawnOnPlayer's placement (out_NPC_all.txt :90150-90320, spawnRange 84 x 46, safeRange 62 x 34, spawnSpace 3 x 3, screen 1920 x 1080):
	/// 1000 rounds of 100 random points; the first solid tile below a random point that is outside the player's safe box and inside the +-2 x spawnRange
	/// box, with room above; after 1000 rounds (m == 999) any solid tile below any point. Returns the tile the boss stands on, or false when nothing was found.
	/// </summary>
	static bool RingTile(Func<int, int, bool> solid, Func<int, int, int> nextSolid, int worldW, int worldH, int playerTileX, int playerTileY, Random rng, out int tx, out int ty, out int round)
	{
		const int spawnRangeX = 84, spawnRangeY = 46, safeX = 62, safeY = 34, spaceX = 3, spaceY = 3, sWidth = 1920, sHeight = 1080;
		int x0 = Math.Max(0, playerTileX - spawnRangeX * 2), x1 = Math.Min(worldW, playerTileX + spawnRangeX * 2);
		int y0 = Math.Max(0, playerTileY - spawnRangeY * 2), y1 = Math.Min(worldH, playerTileY + spawnRangeY * 2);
		int sx0 = playerTileX - safeX, sx1 = playerTileX + safeX, sy0 = playerTileY - safeY, sy1 = playerTileY + safeY;
		bool found = false;
		tx = ty = 0;
		round = 0;
		for (int m = 0; m < 1000; m++)
		{
			round = m;
			for (int n = 0; n < 100; n++)
			{
				int rx = rng.Next(x0, x1), ry = rng.Next(y0, y1);
				if (solid(rx, ry))
				{
					if (found) break;
					continue;
				}
				int yy = nextSolid(rx, ry);   // the scan down for the first solid tile (:90223-90245)
				if (yy != int.MaxValue)
				{
					if ((rx < sx0 || rx > sx1 || yy < sy0 || yy > sy1 || m == 999) && ((rx >= x0 && rx <= x1 && yy >= y0 && yy <= y1) || m == 999))
					{
						tx = rx; ty = yy; found = true;
					}
				}
				if (found && m < 999)
				{
					int a = tx - spaceX / 2, b = tx + spaceX / 2, c = ty - spaceY, d = ty;
					if (a < 0 || b > worldW || c < 0 || d > worldH) found = false;
					else
						for (int ix = a; ix < b && found; ix++)
							for (int iy = c; iy < d; iy++)
								if (solid(ix, iy)) { found = false; break; }
				}
				if (found) break;
			}
			if (found && m < 999)
			{
				// the spawn tile must be off every player's screen rectangle (pixels; the safe range is added as pixels, as the decompile does)
				float cx = playerTileX * 16f + 8f, cy = playerTileY * 16f + 24f;
				float rl = cx - sWidth / 2 - safeX, rt = cy - sHeight / 2 - safeY, rw = sWidth + safeX * 2, rh = sHeight + safeY * 2;
				float tl = tx * 16, tt = ty * 16;
				if (tl < rl + rw && tl + 16 > rl && tt < rt + rh && tt + 16 > rt)
					found = false;
			}
			if (found) break;
		}
		return found;
	}

	static void Spawns()
	{
		ArenaFloor.Footprint floor = FloorFor(2560, 1440), floorBig = FloorFor(3840, 2160);
		Check("the extended floor is +-" + floor.HalfWidth + " tiles wide (2560x1440) / +-" + floorBig.HalfWidth + " (3840x2160), " + floor.RowsDown + " / " + floorBig.RowsDown + " rows down; the blast box is +-54 tiles: the numbers the spawn rules work with",
			floor.HalfWidth >= 54 && floorBig.HalfWidth >= floor.HalfWidth);

		// ---- the plan for every boss, every scenario, both floors, the player on either side
		var failures = new List<string>();
		var table = new StringBuilder();
		table.AppendLine("Planned spawn point per boss (tiles from the anchor: dx, dy; kind; floor mode checked: normal deck / extended floor; 6 scenarios x 2 player sides each):");
		var kinds = new Dictionary<string, BossSpawn.Kind>();
		foreach (var body in Bodies)
		{
			BossStage stage = BossRushRoster.Find(body.Id);
			BossSpawn.Kind kind = BossSpawn.KindOf(stage);
			kinds[body.Id] = kind;
			int okCount = 0, total = 0;
			string sample = "";
			foreach (Scenario sc in Scenarios)
				foreach (bool extended in new[] { false, true })
				{
					if (extended && !stage.NeedsGround) continue;   // the normal deck is what a non-ground stage has
					BossSpawn.Arena arena = ArenaOf(sc, extended, floor);
					var b = new BossSpawn.Body(body.W, body.H, kind);
					foreach (float side in new[] { -250f, 250f })
					{
						total++;
						bool ok = BossSpawn.PlanIsValid(in arena, in b, arena.AnchorX + side, out BossSpawn.Point p, out string why, Obs(sc, extended, floor, arena.AnchorX + side));
						if (ok) okCount++; else failures.Add($"{body.Id} / {sc.Name} / {(extended ? "extended" : "deck")} / player {side:+0;-0}: {p} {why}");
						if (sc == Scenarios[0] && !extended && side < 0) sample = $"({(p.X - arena.AnchorX) / 16f:+0.0;-0.0}, {(p.Y - arena.AnchorY) / 16f:+0.0;-0.0})";
					}
				}
			table.AppendLine($"  {body.Id,-18} {kind,-6} {okCount}/{total} valid   mid-world, deck, player left of the anchor: {sample}");
		}
		Console.Write(table.ToString());
		if (failures.Count > 0) Console.WriteLine("  PLAN FAILURES: " + string.Join(" | ", failures.Take(6)));
		foreach (var body in Bodies)
		{
			BossStage stage = BossRushRoster.Find(body.Id);
			int bad = 0;
			foreach (Scenario sc in Scenarios)
				foreach (bool extended in new[] { false, true })
				{
					if (extended && !stage.NeedsGround) continue;
					BossSpawn.Arena arena = ArenaOf(sc, extended, floor);
					var b = new BossSpawn.Body(body.W, body.H, kinds[body.Id]);
					foreach (float side in new[] { -250f, 250f })
						if (!BossSpawn.PlanIsValid(in arena, in b, arena.AnchorX + side, out _, out _, Obs(sc, extended, floor, arena.AnchorX + side))) bad++;
				}
			Check($"{body.Id}: the planned spawn point is inside the world, inside the blast box, over the floor and not under it, clear of solid tiles and of a player standing on the deck, in all six scenarios (world edges, top, bottom, a hill), normal deck and extended floor, player on either side", bad == 0, bad + " bad");
		}

		// ---- the three stages that do not use SpawnOnPlayer's ring: Golem and Duke Fishron (SummonNearAnchor: 30 tiles to a side, 25 up) and Moon Lord (150 px above the player)
		foreach (var (id, w, h) in new[] { ("golem", 140, 140), ("duke-fishron", 150, 100) })
		{
			int bad = 0; string first = "";
			foreach (Scenario sc in Scenarios)
				foreach (bool extended in new[] { false, true })
					foreach (int side in new[] { 1, -1 })
					{
						BossSpawn.Arena arena = ArenaOf(sc, extended, floor);
						float px = Math.Clamp(arena.AnchorX + side * 30 * 16, 16 * 20, (sc.WorldW - 20) * 16), py = Math.Clamp(arena.AnchorY - 25 * 16, 16 * 20, (sc.WorldH - 20) * 16);   // BossRushSystem.SummonNearAnchor
						string why = BossSpawn.Check(in arena, new BossSpawn.Body(w, h, BossSpawn.Kind.Air), px, py, Obs(sc, extended, floor, arena.AnchorX - 200f));
						if (why != null) { bad++; if (first == "") first = $"{sc.Name}/{(extended ? "extended" : "deck")}/{side}: {why}"; }
					}
			Check($"{id}: SummonNearAnchor's point (30 tiles to a side, 25 tiles above the deck, then dropped by gravity or flown) is inside the world and the blast box in all six scenarios, either side, deck and extended floor", bad == 0, first);
		}
		{
			int bad = 0;
			foreach (Scenario sc in Scenarios)
			{
				BossSpawn.Arena arena = ArenaOf(sc, false, floor);
				float x = arena.AnchorX, y = arena.AnchorY - 48f - 150f;   // NPC.SpawnOnPlayer(398): NewNPC at the player's centre - 150 (:90111), the player on the deck
				if (BossSpawn.Check(in arena, new BossSpawn.Body(46, 66, BossSpawn.Kind.Air), x, y, Obs(sc, false, floor, arena.AnchorX)) != null) bad++;
			}
			Check("moon-lord: its core appears 150 px above the player (SpawnOnPlayer case 398 :90107-90111, no ring): inside the world and the blast box in all six scenarios", bad == 0, bad + " bad");
		}

		// ---- the first tick: no escape condition of the boss holds at the spawn point (distance to the player included)
		foreach (var body in Bodies)
		{
			BossSpawn.Arena arena = ArenaOf(Scenarios[0], true, floor);
			var b = new BossSpawn.Body(body.W, body.H, kinds[body.Id]);
			BossSpawn.Point p = BossSpawn.Plan(in arena, in b, arena.AnchorX - 400f);
			float dx = p.X - (arena.AnchorX - 400f), dy = p.Y - arena.AnchorY;
			var s0 = new EscapeSituation(true, false, dx, dy, ArenaZones.AboveSurface);
			var firing = BossEscapeAudit.Of(body.Id).Where(c => c.Effect == BossEscapeAudit.Effect.Leaves && BossEscapeAudit.FiresInRun(c, in s0)).Select(c => c.What).ToList();
			Check($"{body.Id}: at its spawn point ({dx:F0}, {dy:F0}) px from the player no way of leaving holds on the first tick", firing.Count == 0, string.Join(" | ", firing));
		}

		// ---- SpawnOnPlayer's random tile, in the same scenarios: what the control does
		var report = new StringBuilder();
		report.AppendLine("SpawnOnPlayer's random tile (port of :90150-90320), 60 spawns per case; 'outside' = BossSpawn.Check fails for that boss's kind, or vanilla finds no tile and spawns nothing; fallback = the m == 999 round (any solid tile below any point):");
		int outsideAll = 0, totalAll = 0, nothing = 0, movedCount = 0, movedValid = 0, keptCount = 0, endValid = 0;
		var perBoss = new Dictionary<string, (int Out, int Total, int Fallback)>();
		foreach (var body in Bodies)
		{
			BossStage stage = BossRushRoster.Find(body.Id);
			int outside = 0, total = 0, fallbacks = 0;
			foreach (Scenario sc in Scenarios)
			{
				bool extended = stage.NeedsGround;
				BossSpawn.Arena arena = ArenaOf(sc, extended, floor);
				var solid = Solid(sc, extended, floor);
				var next = NextSolid(sc, extended, floor);
				var b = new BossSpawn.Body(body.W, body.H, kinds[body.Id]);
				var rng = new Random(1000 + sc.AnchorTileX + sc.AnchorTileY);
				BossSpawn.Obstacles obs = Obs(sc, extended, floor, arena.AnchorX);
				int playerTx = sc.AnchorTileX, playerTy = sc.AnchorTileY - 3;
				for (int i = 0; i < 60; i++)
				{
					total++;
					if (!RingTile(solid, next, sc.WorldW, sc.WorldH, playerTx, playerTy, rng, out int tx, out int ty, out int round))
					{
						outside++; nothing++; endValid++;   // vanilla spawns nothing; the director's own retry (SummonNearAnchor) follows
						continue;
					}
					if (round == 999) fallbacks++;
					float x = tx * 16f + 8f, y = ty * 16f;
					if (BossSpawn.Check(in arena, in b, x, y, obs) == null)
					{
						keptCount++; endValid++;            // inside: stays exactly where vanilla put it
						continue;
					}
					outside++;
					BossSpawn.Point p = BossSpawn.Plan(in arena, in b, arena.AnchorX, obs);   // outside: moved to the plan
					movedCount++;
					if (BossSpawn.Check(in arena, in b, p.X, p.Y, obs) == null) { movedValid++; endValid++; }
				}
			}
			perBoss[body.Id] = (outside, total, fallbacks);
			outsideAll += outside; totalAll += total;
			report.AppendLine($"  {body.Id,-18} {(stage.NeedsGround ? "extended floor" : "normal deck  ")}  outside the arena (or nothing spawned) {outside,4}/{total}   m == 999 fallback {fallbacks,4}");
		}
		Console.Write(report.ToString());
		Check($"control: vanilla's random tile alone puts {outsideAll} of {totalAll} spawns outside the arena or nowhere over the roster and the six scenarios: the problem exists", outsideAll > 0);
		var worms = new[] { "eater-of-worlds", "the-destroyer" };
		Check("control: the worms are among those that land outside: " + string.Join(", ", worms.Select(w => $"{w} {perBoss[w].Out}/{perBoss[w].Total}")), worms.All(w => perBoss[w].Out > 0));
		Check($"with the host's rule (a ring spawn outside the arena moves to the plan, one inside stays) every spawn that happens ends inside the arena: {endValid} of {totalAll} (kept {keptCount}, moved {movedCount} of which valid {movedValid}, nothing spawned {nothing})", endValid == totalAll && movedValid == movedCount);

		{
			var sc = Scenarios[0];
			BossSpawn.Arena arena = ArenaOf(sc, false, floor);
			var eye = new BossSpawn.Body(100, 110, BossSpawn.Kind.Air);
			Check("a body standing on the terrain 268 tiles under the deck (where the m == 999 fallback puts it) is judged 'under the floor line'; one over the deck is not",
				BossSpawn.Check(in arena, in eye, arena.AnchorX + 300, sc.SurfaceRow * 16f) == "under the floor line" && BossSpawn.Check(in arena, in eye, arena.AnchorX + 300, arena.AnchorY - 18 * 16f) == null);
		}

		// ---- round 3 (review finding 3): the check also rejects solid tiles and a player, and the plan walks around them
		{
			var sc = Scenarios[0];
			BossSpawn.Arena arena = ArenaOf(sc, true, floor);
			var eye = new BossSpawn.Body(100, 110, BossSpawn.Kind.Air);
			var king = new BossSpawn.Body(123, 115, BossSpawn.Kind.Ground);
			var worm = new BossSpawn.Body(38, 38, BossSpawn.Kind.Worm);
			float pX = arena.AnchorX - 200f;
			BossSpawn.Point first = BossSpawn.Plan(in arena, in eye, pX);
			// a block of solid tiles exactly where the flier would appear
			BossSpawn.Obstacles block = new() { Solid = (l, t, w, h) => l + w > first.X - 60 && l < first.X + 60 && t + h > first.Y - 160 && t < first.Y + 20, Players = new BossFleeRules.Box[0] };
			BossSpawn.Point moved = BossSpawn.Plan(in arena, in eye, pX, block);
			Check($"a body inside solid tiles is rejected ('{BossSpawn.Check(in arena, in eye, first.X, first.Y, block)}'), and the plan walks around the block to {moved} (x moved {(moved.X - first.X) / 16f:+0.0;-0.0} tiles)",
				BossSpawn.Check(in arena, in eye, first.X, first.Y, block) == "inside solid tiles" && BossSpawn.Check(in arena, in eye, moved.X, moved.Y, block) == null && moved.X != first.X);
			BossSpawn.Obstacles everything = new() { Solid = (l, t, w, h) => true };
			Check("with solid tiles everywhere no point is good: the plan reports it (PlanIsValid false), and the host then falls back / leaves the spawn alone", !BossSpawn.PlanIsValid(in arena, in eye, pX, out _, out string why, everything) && why == "inside solid tiles");
			// a player standing exactly where the walker or the worm would appear
			var onKing = BossSpawn.Plan(in arena, in king, pX);
			BossSpawn.Obstacles crowd = new() { Players = new[] { new BossFleeRules.Box(onKing.X - 10f, onKing.Y - 48f, 20f, 48f) } };
			var kingMoved = BossSpawn.Plan(in arena, in king, pX, crowd);
			Check($"a player standing on the walker's planned spot: 'Check' says '{BossSpawn.Check(in arena, in king, onKing.X, onKing.Y, crowd)}' and the plan moves {(kingMoved.X - onKing.X) / 16f:+0.0;-0.0} tiles to a clear spot",
				BossSpawn.Check(in arena, in king, onKing.X, onKing.Y, crowd) == "on top of a player" && BossSpawn.Check(in arena, in king, kingMoved.X, kingMoved.Y, crowd) == null && kingMoved.X != onKing.X);
			var onWorm = BossSpawn.Plan(in arena, in worm, pX);
			BossSpawn.Obstacles crowd2 = new() { Players = new[] { new BossFleeRules.Box(onWorm.X - 10f, onWorm.Y - 48f, 20f, 48f) } };
			Check("a player on the worm's planned spot: the worm's plan also moves off it", BossSpawn.Check(in arena, in worm, onWorm.X, onWorm.Y, crowd2) == "on top of a player" && BossSpawn.PlanIsValid(in arena, in worm, pX, out _, out _, crowd2));
			// players on every candidate: nothing is valid
			var allPlayers = new List<BossFleeRules.Box>();
			for (float x = arena.AnchorX - 900f; x <= arena.AnchorX + 900f; x += 24f) allPlayers.Add(new BossFleeRules.Box(x, arena.AnchorY - 600f, 20f, 700f));
			Check("players on every candidate: no valid point, reported", !BossSpawn.PlanIsValid(in arena, in king, pX, out _, out _, new BossSpawn.Obstacles { Players = allPlayers }));
			// the feet may stand ON the floor: a walker resting on the deck is not 'inside' it
			Check("a walker with its feet on the floor line is not inside the floor (the check box is 2 px shorter than the body), but 3 px lower it would be under the floor line", BossSpawn.Check(in arena, in king, arena.AnchorX + 100f, arena.AnchorY, Obs(sc, true, floor, pX)) == null && BossSpawn.Check(in arena, in king, arena.AnchorX + 100f, arena.AnchorY + 3f, Obs(sc, true, floor, pX)) == "under the floor line");
		}

		// ---- the worms never use the ring
		Check("a worm's explicit point is the same no matter what lies below the arena (no dependence on terrain: it takes the arena, not the world)",
			Scenarios.All(sc => { var arena = ArenaOf(sc, true, floor); var b = new BossSpawn.Body(38, 38, BossSpawn.Kind.Worm); var p1 = BossSpawn.Plan(in arena, in b, arena.AnchorX - 300); var p2 = BossSpawn.Plan(in arena, in b, arena.AnchorX - 300); return p1.X == p2.X && p1.Y == p2.Y; }));
		var edgeL = ArenaOf(Scenarios[1], true, floor);
		var edgeR = ArenaOf(Scenarios[2], true, floor);
		var wb = new BossSpawn.Body(38, 38, BossSpawn.Kind.Worm);
		BossSpawn.Point pl = BossSpawn.Plan(in edgeL, in wb, edgeL.AnchorX + 300), pr = BossSpawn.Plan(in edgeR, in wb, edgeR.AnchorX - 300);
		Check($"near the world's left edge (anchor tile 70) with the player right of the anchor, and near the right edge with the player left of it, the worm appears on the side with room: left plan x = {pl.X / 16f:F1} tiles, right plan x = {pr.X / 16f:F1} tiles (world 6400)",
			BossSpawn.Check(in edgeL, in wb, pl.X, pl.Y) == null && BossSpawn.Check(in edgeR, in wb, pr.X, pr.Y) == null && pl.X / 16f > BossSpawn.WorldMarginTiles && pr.X / 16f < 6400 - BossSpawn.WorldMarginTiles);
	}

	// ================================================================ 23b. walls in the arena

	static void Blocked()
	{
		ArenaFloor.Footprint floor = FloorFor(2560, 1440);
		Scenario sc = Scenarios[0];
		BossSpawn.Arena arena = ArenaOf(sc, true, floor), deck = ArenaOf(sc, false, floor);
		var golem = new BossSpawn.Body(140, 140, BossSpawn.Kind.Ground);
		var eye = new BossSpawn.Body(100, 110, BossSpawn.Kind.Air);
		float ax = arena.AnchorX, ay = arena.AnchorY, pX = ax - 200f;

		BossSpawn.Obstacles With(bool extended, Func<int, int, bool> extra)
		{
			var ground = Solid(sc, extended, floor);
			Func<int, int, bool> all = (x, y) => ground(x, y) || extra(x - sc.AnchorTileX, y - sc.AnchorTileY);
			return new BossSpawn.Obstacles { Solid = (l, t, w, h) => TouchesSolid(all, l, t, w, h), Players = new BossFleeRules.Box[0] };
		}

		// one-tile pillars exactly on Plan's five X (0, +-half offset, +-offset): free room is left between them
		float off = BossSpawn.GroundOffsetShare * arena.HalfBlastPx;
		int[] pillars = { 0, (int)Math.Floor((8f + off * 0.5f) / 16f), (int)Math.Floor((8f - off * 0.5f) / 16f), (int)Math.Floor((8f + off) / 16f), (int)Math.Floor((8f - off) / 16f) };
		BossSpawn.Obstacles five = With(true, (dx, dy) => dy < 0 && dy >= -45 && pillars.Contains(dx));
		bool ok = BossSpawn.PlanIsValid(in arena, in golem, pX, out BossSpawn.Point p, out string why, five);
		Check("walls on the five X of the plan: it still finds a free point on the floor between them", ok && p.Y == ay, $"{p} {why}");

		// SummonNearAnchor (the Golem): a wall exactly where the point is, 30 tiles to the side and 25 up
		foreach (int side in new[] { 1, -1 })
		{
			float x0 = ax + side * 30 * 16, y0 = ay - 25 * 16;
			BossSpawn.Obstacles wall = With(true, (dx, dy) => Math.Abs(dx - side * 30) <= 6 && dy >= -36 && dy <= -20);
			bool found = BossSpawn.TryNearAnchor(in arena, in golem, x0, y0, pX, wall, out BossSpawn.Point q);
			Check($"golem, side {side}: the near-anchor point is inside a wall: another point, free and in the arena ({q})",
				found && (q.X != x0 || q.Y != y0) && BossSpawn.Check(in arena, new BossSpawn.Body(140, 140, BossSpawn.Kind.Air), q.X, q.Y, wall) == null
				&& wall.Solid(q.X - 70f, q.Y, 140f, ay + 4f - q.Y));
		}

		// only the normal deck stands: 30 tiles to the side is over the void
		{
			BossSpawn.Obstacles bare = With(false, (dx, dy) => false);
			bool found = BossSpawn.TryNearAnchor(in deck, in golem, ax + 480, ay - 400, pX, bare, out BossSpawn.Point q);
			Check($"golem with no floor under the near-anchor point: it goes over the deck instead ({q})", found && Math.Abs(q.X - ax) <= deck.SupportHalfWidthPx && bare.Solid(q.X - 70f, q.Y, 140f, ay + 4f - q.Y));
		}

		// a free point today is kept to the pixel, in every scenario
		int moved = 0;
		foreach (Scenario s in Scenarios)
			foreach (int side in new[] { 1, -1 })
			{
				BossSpawn.Arena a = ArenaOf(s, true, floor);
				float px = Math.Clamp(a.AnchorX + side * 30 * 16, 16 * 20, (s.WorldW - 20) * 16), py = Math.Clamp(a.AnchorY - 25 * 16, 16 * 20, (s.WorldH - 20) * 16);
				if (!BossSpawn.TryNearAnchor(in a, in golem, px, py, a.AnchorX - 200f, Obs(s, true, floor, a.AnchorX - 200f), out BossSpawn.Point q) || q.X != px || q.Y != py) moved++;
			}
		Check("golem: the near-anchor point that is free today is kept exactly (six scenarios, both sides)", moved == 0, moved + " moved");

		BossSpawn.Obstacles full = new() { Solid = (l, t, w, h) => true, Players = new BossFleeRules.Box[0] };
		bool any = BossSpawn.TryNearAnchor(in arena, in golem, ax + 480, ay - 400, pX, full, out BossSpawn.Point last);
		Check("blocks everywhere: reported as not found and the old point is the answer", !any && last.X == ax + 480 && last.Y == ay - 400);

		// a boss that passes through blocks is left as it was
		{
			var fish = new BossSpawn.Body(150, 100, BossSpawn.Kind.Air, throughTiles: true);
			BossSpawn.Obstacles all = new() { Solid = (l, t, w, h) => true };
			bool keep = BossSpawn.TryNearAnchor(in arena, in fish, ax + 480, ay - 400, pX, all, out BossSpawn.Point q);
			BossSpawn.Point planned = BossSpawn.Plan(in arena, new BossSpawn.Body(140, 140, BossSpawn.Kind.Ground, throughTiles: true), pX, five);
			Check("a boss that passes through blocks keeps the usual points, near the anchor and planned", keep && q.X == ax + 480 && q.Y == ay - 400 && planned.X == BossSpawn.Plan(in arena, in golem, pX).X);
		}

		// fix-1225-aa: a dug arena whose only room is a chamber at another height (not on the floor line, not at the usual point's height)
		foreach (var (label, left, right, top, bottom) in new[] {
			("a chamber ten tiles above the anchor", -6, 6, -21, -11),
			("a chamber just the body's size", -4, 4, -19, -11),
			("a chamber above the usual point", -6, 6, -44, -33) })
			foreach (int side in new[] { 1, -1 })
			{
				float x0 = ax + side * 30 * 16, y0 = ay - 25 * 16;
				Func<int, int, bool> rock = (x, y) => x - sc.AnchorTileX < left || x - sc.AnchorTileX > right || y - sc.AnchorTileY < top || y - sc.AnchorTileY > bottom;
				var dug = new BossSpawn.Obstacles { Solid = (l, t, w, h) => TouchesSolid(rock, l, t, w, h), Players = new BossFleeRules.Box[0] };
				bool found = BossSpawn.TryNearAnchor(in arena, in golem, x0, y0, pX, dug, out BossSpawn.Point q);
				Check($"golem, side {side}: {label}: the body goes into it, on its floor or above it ({q})",
					found && BossSpawn.Check(in arena, new BossSpawn.Body(140, 140, BossSpawn.Kind.Air), q.X, q.Y, dug) == null
					&& dug.Solid(q.X - 70f, q.Y, 140f, ay + 4f - q.Y));
			}

		// the arena only has room where a player stands: a boss on a player beats a boss inside a wall
		{
			BossSpawn.Obstacles room = With(true, (dx, dy) => dy < 0 && Math.Abs(dx) > 6);
			room.Players = new[] { new BossFleeRules.Box(ax - 10f, ay - 48f, 20f, 48f) };
			bool found = BossSpawn.TryNearAnchor(in arena, in golem, ax + 480, ay - 400, pX, room, out BossSpawn.Point q);
			Check($"the only free room has a player in it: it is used ({q})", found && Math.Abs(q.X - ax) <= 6 * 16);
		}
	}

	// ================================================================ 24. the Destroyer's head

	/// <summary>
	/// A port of AI_037_Destroyer's HEAD (out_NPC_all.txt :51254-51760, type 134 at night with a living target): tile contact decides gravity or chase;
	/// the head is noTileCollide, so it only moves by its velocity. Tiles: the scenario's solid grid. The player stands still.
	/// </summary>
	sealed class DestroyerHead
	{
		public float X, Y, Vx, Vy;       // top-left, velocity
		public const float W = 38, H = 38;
		public bool Touching;
		readonly Func<int, int, bool> _solid;
		readonly float _px, _py, _pw = 20, _ph = 42;   // the player's top-left and size

		public DestroyerHead(float centerX, float bottomY, float playerX, float playerTopY, Func<int, int, bool> solid)
		{
			X = centerX - W / 2; Y = bottomY - H; _px = playerX; _py = playerTopY; _solid = solid;
		}

		bool Touches()
		{
			int x0 = (int)(X / 16f) - 1, x1 = (int)((X + W) / 16f) + 2, y0 = (int)(Y / 16f) - 1, y1 = (int)((Y + H) / 16f) + 2;
			for (int tx = Math.Max(0, x0); tx < x1; tx++)
				for (int ty = Math.Max(0, y0); ty < y1; ty++)
					if (_solid(tx, ty) && X + W > tx * 16 && X < tx * 16 + 16 && Y + H > ty * 16 && Y < ty * 16 + 16)
						return true;
			return false;
		}

		public void Step()
		{
			bool flag2 = Touches();
			if (!flag2)
			{
				// :51477-51506: above the player, or with a player within 1000 px, the head falls; below it with nobody near, it flies straight at the player
				if (Y > _py)
				{
					bool flag3 = !(X < _px + _pw + 1000 && X + W > _px - 1000 && Y < _py + _ph + 1000 && Y + H > _py - 1000);
					if (flag3) flag2 = true;
				}
			}
			Touching = flag2;
			float num18 = 16f, num19 = 0.1f, num20 = 0.15f;
			float cx = X + W * 0.5f, cy = Y + H * 0.5f;
			float tx2 = _px + 10, ty2 = _py + 21;
			float num21 = (int)(tx2 / 16f) * 16 - (int)(cx / 16f) * 16, num22 = (int)(ty2 / 16f) * 16 - (int)(cy / 16f) * 16;
			if (!flag2)
			{
				Vy += 0.15f;
				if (Vy > num18) Vy = num18;
				if (Math.Abs(Vx) + Math.Abs(Vy) < num18 * 0.4) Vx += (Vx < 0 ? -1 : 1) * num19 * 1.1f;
				else if (Vy == num18) { if (Vx < num21) Vx += num19; else if (Vx > num21) Vx -= num19; }
				else if (Vy > 4f) Vx += (Vx < 0 ? 1 : -1) * num19 * 0.9f;
			}
			else
			{
				float d = MathF.Sqrt(num21 * num21 + num22 * num22);
				float a27 = Math.Abs(num21), a28 = Math.Abs(num22);
				float k = num18 / d;
				num21 *= k; num22 *= k;
				if (((Vx > 0 && num21 > 0) || (Vx < 0 && num21 < 0)) && ((Vy > 0 && num22 > 0) || (Vy < 0 && num22 < 0)))
				{
					Vx += Vx < num21 ? num20 : Vx > num21 ? -num20 : 0;
					Vy += Vy < num22 ? num20 : Vy > num22 ? -num20 : 0;
				}
				if ((Vx > 0 && num21 > 0) || (Vx < 0 && num21 < 0) || (Vy > 0 && num22 > 0) || (Vy < 0 && num22 < 0))
				{
					Vx += Vx < num21 ? num19 : Vx > num21 ? -num19 : 0;
					Vy += Vy < num22 ? num19 : Vy > num22 ? -num19 : 0;
					if (Math.Abs(num22) < num18 * 0.2 && ((Vx > 0 && num21 < 0) || (Vx < 0 && num21 > 0))) Vy += (Vy > 0 ? 1 : -1) * num19 * 2f;
					if (Math.Abs(num21) < num18 * 0.2 && ((Vy > 0 && num22 < 0) || (Vy < 0 && num22 > 0))) Vx += (Vx > 0 ? 1 : -1) * num19 * 2f;
				}
				else if (a27 > a28)
				{
					Vx += Vx < num21 ? num19 * 1.1f : Vx > num21 ? -num19 * 1.1f : 0;
					if (Math.Abs(Vx) + Math.Abs(Vy) < num18 * 0.5) Vy += (Vy > 0 ? 1 : -1) * num19;
				}
				else
				{
					Vy += Vy < num22 ? num19 * 1.1f : Vy > num22 ? -num19 * 1.1f : 0;
					if (Math.Abs(Vx) + Math.Abs(Vy) < num18 * 0.5) Vx += (Vx > 0 ? 1 : -1) * num19;
				}
			}
			X += Vx; Y += Vy;
		}
	}

	static void DestroyerSeconds()
	{
		ArenaFloor.Footprint floor = FloorFor(2560, 1440);
		var rows = new StringBuilder();
		bool arrives = true, bounded = true, windowIn = true, segmentsIn = true, touches = true;
		int plannedArrival = -1;
		foreach (Scenario sc in Scenarios)
			foreach (bool extended in new[] { false, true })
			{
				BossSpawn.Arena arena = ArenaOf(sc, extended, floor);
				var solid = Solid(sc, extended, floor);
				float playerX = arena.AnchorX - 200f, playerCy = arena.AnchorY - 24f;
				var body = new BossSpawn.Body(38, 38, BossSpawn.Kind.Worm);
				BossSpawn.Point p = BossSpawn.Plan(in arena, in body, playerX);
				var head = new DestroyerHead(p.X, p.Y, playerX - 10, arena.AnchorY - 48, solid);
				var chain = new List<(float X, float Y)>();
				for (int i = 0; i < 82; i++) chain.Add((p.X, p.Y - 19));
				int touchedAt = -1, reachedAt = -1;
				float minY = float.MaxValue, maxY = float.MinValue, minX = float.MaxValue, maxX = float.MinValue, maxDist = 0;
				float winMinX = float.MaxValue, winMaxX = float.MinValue, winMaxY = float.MinValue;
				bool chainIn = true, chain5 = true;
				for (int t = 0; t < 900; t++)
				{
					head.Step();
					float hx = head.X + 19, hy = head.Y + 19;
					if (head.Touching && touchedAt < 0) touchedAt = t;
					if (Math.Abs(hx - playerX) < 400 && Math.Abs(hy - playerCy) < 400 && reachedAt < 0) reachedAt = t;
					minY = Math.Min(minY, hy); maxY = Math.Max(maxY, hy); minX = Math.Min(minX, hx); maxX = Math.Max(maxX, hx);
					maxDist = Math.Max(maxDist, MathF.Sqrt((hx - playerX) * (hx - playerX) + (hy - playerCy) * (hy - playerCy)));
					if (t < 300) { winMinX = Math.Min(winMinX, hx); winMaxX = Math.Max(winMaxX, hx); winMaxY = Math.Max(winMaxY, hy); }
					float px = hx, py = hy;
					for (int sg = 0; sg < chain.Count; sg++)
					{
						float dx = px - chain[sg].X, dy = py - chain[sg].Y, d = MathF.Sqrt(dx * dx + dy * dy);
						float nx = chain[sg].X, ny = chain[sg].Y;
						if (d > 0.001f) { float k = (d - 44f) / d; nx += dx * k; ny += dy * k; }
						chain[sg] = (nx, ny);
						px = nx; py = ny;
						bool inside = nx >= 0 && nx <= sc.WorldW * 16f && ny >= 0 && ny <= sc.WorldH * 16f;
						if (!inside) { chainIn = false; if (t < 300) chain5 = false; }
					}
				}
				bool head5In = winMinX >= 0 && winMaxX <= sc.WorldW * 16f;
				float floorBottom = arena.AnchorY + (extended ? floor.RowsDown : Fd.Rows) * 16f;
				rows.AppendLine($"  {sc.Name,-50} {(extended ? "extended floor" : "normal deck   ")}: touches the floor at tick {touchedAt,3}, within 400 px of the player at tick {reachedAt,4}, head x {(minX - arena.AnchorX) / 16f:+0;-0}..{(maxX - arena.AnchorX) / 16f:+0;-0} tiles, y {(minY - arena.AnchorY) / 16f:+0;-0}..{(maxY - arena.AnchorY) / 16f:+0;-0} tiles, farthest from the player {maxDist:F0} px; first 5 s: head and 82 segments in the world {head5In && chain5}; 15 s: {(chainIn ? "all in the world" : "some segments outside the world")}");
				if (!extended) continue;   // the Destroyer's stage always has the extended floor (NeedsGround): only that case is judged; the deck-only run is printed for the record
				touches &= touchedAt >= 0 && touchedAt < 60;
				arrives &= reachedAt >= 0 && reachedAt < 600;
				bounded &= maxDist < BossFleeRules.ExitRuleFor(BossRushRoster.TheDestroyer).TriggerPx && maxY < floorBottom + 40 * 16f;
				windowIn &= head5In && chain5;
				segmentsIn &= chainIn || sc.AnchorTileX < 140 || sc.AnchorTileX > sc.WorldW - 140;   // the swing (turning radius ~1700 px) can pass the edge of a world when the arena is within 140 tiles of it
				if (sc == Scenarios[0]) plannedArrival = reachedAt;
			}
		Console.Write("The Destroyer from BossSpawn's point, 900 ticks (15 s); the head is a port of AI_037 and swings wide on purpose (16 px/tick, 0.1-0.15 px/tick^2 turn):\n" + rows);
		Check("the Destroyer's head falls onto the extended floor within 1 s of spawning in all six scenarios (world edges, top, bottom, a hill)", touches);
		Check("it tunnels to within 400 px of the player within 10 s, never gets farther from the player than the leash's trigger (so layer C never has to act), and never swings more than 40 tiles under the floor", arrives && bounded);
		Check("in the first 5 s the head and all 82 segments stay inside the world in every scenario, edges included", windowIn);
		Check("over 15 s all 82 segments stay inside the world wherever the arena is at least 140 tiles from an edge (an arena closer than that lets the swing of a 1700 px turn pass the edge, which is the worm's own movement, not its spawn)", segmentsIn);

		// control: what SpawnOnPlayer's fallback does in the user's world: the head on the terrain 268 tiles under the arena
		{
			var sc = Scenarios[0];
			BossSpawn.Arena arena = ArenaOf(sc, true, floor);
			var solid = Solid(sc, true, floor);
			float playerX = arena.AnchorX - 200f, playerCy = arena.AnchorY - 24f;
			var head = new DestroyerHead(arena.AnchorX + 300f, sc.SurfaceRow * 16f, playerX - 10, arena.AnchorY - 48, solid);
			int reachedAt = -1;
			for (int t = 0; t < 900 && reachedAt < 0; t++)
			{
				head.Step();
				if (Math.Abs(head.X + 19 - playerX) < 400 && Math.Abs(head.Y + 19 - playerCy) < 400) reachedAt = t;
			}
			Check($"control: a head the ring left on the terrain {sc.SurfaceRow - sc.AnchorTileY} tiles under the arena (the m == 999 fallback) needs {reachedAt} ticks to arrive, with 82 segments strung out through the ground; the planned point needs {plannedArrival}", reachedAt > plannedArrival + 120 && plannedArrival > 0, $"{reachedAt} vs {plannedArrival}");
		}
	}

	// ================================================================ 25. escapes

	static void Escapes()
	{
		var roster = BossRushRoster.Default;
		var all = BossEscapeAudit.All;
		Check("every boss of the roster has at least one row in the audit, and every row names a decompile source and the arena's answer",
			roster.All(s => BossEscapeAudit.Of(s.Id).Any()) && all.All(c => !string.IsNullOrEmpty(c.Source) && !string.IsNullOrEmpty(c.Arena) && !string.IsNullOrEmpty(c.What)));
		var expectedZones = new Dictionary<int, ArenaZones>
		{
			[BossRushRoster.EaterofWorldsHead] = ArenaZones.Corrupt | ArenaZones.Crimson, [BossRushRoster.EaterofWorldsBody] = ArenaZones.Corrupt | ArenaZones.Crimson, [BossRushRoster.EaterofWorldsTail] = ArenaZones.Corrupt | ArenaZones.Crimson,
			[BossRushRoster.BrainofCthulhu] = ArenaZones.Crimson, [BossRushRoster.Plantera] = ArenaZones.Jungle, [BossRushRoster.PlanterasHook] = ArenaZones.Jungle, [BossRushRoster.QueenBee] = ArenaZones.Jungle,
			[BossRushRoster.Golem] = ArenaZones.Jungle | ArenaZones.Temple, [BossRushRoster.GolemHead] = ArenaZones.Jungle | ArenaZones.Temple, [BossRushRoster.GolemFistLeft] = ArenaZones.Jungle | ArenaZones.Temple,
			[BossRushRoster.GolemFistRight] = ArenaZones.Jungle | ArenaZones.Temple, [BossRushRoster.GolemHeadFree] = ArenaZones.Jungle | ArenaZones.Temple,
		};
		Check("the zone flags forced for an owned NPC's AI are exactly the table's (Eater: both Corruption and Crimson; Brain: Crimson; Plantera and its hook, Queen Bee: jungle; Golem and its parts: jungle + temple); every other roster type, part and minion is left alone",
			roster.SelectMany(s => s.Cores.Concat(s.Parts).Concat(s.Minions)).Distinct().All(t => BossEscapeAudit.ZonesFor(t) == (expectedZones.TryGetValue(t, out ArenaZones z) ? z : ArenaZones.None)));

		var sky = new EscapeSituation(true, false, 600, -100, ArenaZones.AboveSurface);          // night, alive, near, in the sky
		var ko = sky.With(targetReadDead: true);                                                 // P1 in the engine's KO
		var day = sky.With(night: false);                                                        // the clock at day
		var far = sky.With(dx: 9000, dy: 400);                                                   // thrown far away
		var sb = new StringBuilder();
		sb.AppendLine("Escape / despawn audit (vanilla AI in the sky arena; 'now' = what the run does about it):");
		foreach (BossStage s in roster)
			foreach (BossEscapeAudit.Condition c in BossEscapeAudit.Of(s.Id))
				sb.AppendLine($"  {s.Name,-18} [{c.Effect}/{c.Status}] sky:{(BossEscapeAudit.Fires(c, in sky) ? "FIRES" : "no   ")} ko:{(BossEscapeAudit.Fires(c, in ko) ? "FIRES" : "no   ")} day:{(BossEscapeAudit.Fires(c, in day) ? "FIRES" : "no   ")} | in the run, sky:{(BossEscapeAudit.FiresInRun(c, in sky) ? "FIRES" : "no   ")}  {c.What}  ({c.Source}) -> {c.Arena}");
		Console.Write(sb.ToString());

		foreach (BossStage s in roster)
		{
			var leaves = BossEscapeAudit.Of(s.Id).Where(c => c.Effect == BossEscapeAudit.Effect.Leaves).ToList();
			var rowsNow = new List<string>();
			foreach (var (name, sit) in new[] { ("sky", sky), ("engine KO", ko), ("daytime clock", day), ("thrown far", far) })
				foreach (var c in leaves)
					if (BossEscapeAudit.FiresInRun(c, in sit, reallyDead: false)) rowsNow.Add(name + ": " + c.What);
			Check($"{s.Name}: with the run's guards none of its ways of leaving holds in the sky arena, in the engine KO, with the clock at day, or thrown 9000 px away (" + string.Join(" / ", BossEscapeAudit.Of(s.Id).Select(c => c.Status.ToString())) + ")", rowsNow.Count == 0, string.Join(" | ", rowsNow));
		}
		var fixedLeaves = all.Where(c => c.Status == EscapeStatus.FixedNow && c.Effect == BossEscapeAudit.Effect.Leaves).ToList();
		Check("the ways of LEAVING that were not covered and are fixed now are exactly the Eater of Worlds' and the Brain of Cthulhu's biome checks",
			fixedLeaves.Count == 2 && fixedLeaves.Select(c => c.BossId).OrderBy(x => x).SequenceEqual(new[] { "brain-of-cthulhu", "eater-of-worlds" }));
		foreach (var c in fixedLeaves)
			Check($"{c.BossId}: in the sky arena the vanilla AI takes its exit ({(BossEscapeAudit.Fires(c, in sky) ? "yes" : "NO")}); with the zone forced it does not; with the zone NOT forced (control) it still does",
				BossEscapeAudit.Fires(c, in sky) && !BossEscapeAudit.FiresInRun(c, in sky) && BossEscapeAudit.FiresInRun(c, in sky, forceZones: false));
		var brain = BossFleeRules.ExitRuleFor(BossRushRoster.BrainofCthulhu);
		Check("the Brain's exit distance is measured the way its AI does, MANHATTAN 6000 (|dx| + |dy|, ans-grab :31455-31465), not Euclidean: a Brain 3000 px right and 3100 px below its target (4313 px away) is past the exit and is pulled back; the Euclidean rule left it",
			brain.Metric == BossFleeRules.DistanceMetric.Manhattan && brain.ExitPx == 6000 && BossFleeRules.NeedsPullBack(3000, 3100, 0, 0, in brain) && BossFleeRules.Distance(BossFleeRules.DistanceMetric.Euclidean, 0, 0, 3000, 3100) < 5800);
		// the Destroyer's first AI tick must be a night tick (ans-grab :51510-51527: one day tick below the rock layer deactivates every aiStyle 37 NPC)
		var director = new EncounterDirector();
		director.Begin(new[] { BossRushRoster.Find("the-destroyer") }, 0);
		long summonTick = -1;
		for (long t = 1; t < 3000 && summonTick < 0; t++)
		{
			director.Step(new DirectorInput { Tick = t, PlayersKnown = true, Participants = 1, Standing = 1 }, _ => true);
			if (director.Commands.Any(c => c.Kind == CommandKind.Summon)) summonTick = t;
		}
		Check($"the Destroyer is summoned {summonTick} ticks after the run begins, and the night is written on every tick from the first (PostUpdateTime; the paused world's UpdateTime is skipped, so the clock cannot advance): its first AI tick is a night tick",
			summonTick >= 2 && NightRules.MustWriteNight(true, true, true, 27000.0) && NightRules.MustWriteNight(true, true, false, 100.0) && !NightRules.MustWriteNight(true, true, false, NightRules.Midnight) && !NightRules.MustWriteNight(false, true, true, 27000.0));
		var enrages = all.Where(c => c.Effect == BossEscapeAudit.Effect.Enrages).ToList();
		Check("round 2 (G15): every 'enrage' row (Plantera, Queen Bee, Golem, Duke Fishron out of their biomes, the Empress's day form) is fixed now, and none of them holds in the sky arena with the run's guards",
			enrages.Select(c => c.BossId).Distinct().OrderBy(x => x).SequenceEqual(new[] { "duke-fishron", "empress-of-light", "golem", "plantera", "queen-bee" })
			&& enrages.All(c => c.Status == EscapeStatus.FixedNow && !BossEscapeAudit.FiresInRun(c, in sky)));
		foreach (var c in enrages.Where(c => c.BossId != "empress-of-light"))
			Check($"{c.BossId}: the enrage holds in the sky arena without the lie (control) and not with it", BossEscapeAudit.Fires(c, in sky) && BossEscapeAudit.FiresInRun(c, in sky, forceZones: false) && !BossEscapeAudit.FiresInRun(c, in sky));
		BossEnvironmentTests.Run(_check);
	}

	// ---- the Eater of Worlds' head (a port of AI_006_Worms, type 13, expert: ans-grab :52692-54200) and the Brain of Cthulhu's flight (aiStyle 54, :31434-31730)

	/// <summary>The Eater's head over a solid grid. targetInZone: whether the target counts as inside the Corruption / Crimson. Returns the tick it deactivates (or -1), the distance from the target at tick 1000 and the deepest y.</summary>
	static (int DespawnTick, float DistanceAt1000, float MaxY) EaterHead(Func<int, int, bool> solid, float startX, float startBottom, float playerX, float playerTopY, bool targetInZone, int worldTilesY, double rockLayerRow)
	{
		float W = 38, H = 38, X = startX - W / 2, Y = startBottom - H, vx = 0, vy = 0;
		float num48 = 12f, num49 = 0.15f, maxY = 0, distAt = 0;
		float pcx = playerX + 10, pcy = playerTopY + 21;
		for (int t = 0; t < 3000; t++)
		{
			bool flag2 = false;
			int x0 = (int)(X / 16f) - 1, x1 = (int)((X + W) / 16f) + 2, y0 = (int)(Y / 16f) - 1, y1 = (int)((Y + H) / 16f) + 2;
			for (int tx = Math.Max(0, x0); tx < x1 && !flag2; tx++)
				for (int ty = Math.Max(0, y0); ty < y1; ty++)
					if (solid(tx, ty) && X + W > tx * 16 && X < tx * 16 + 16 && Y + H > ty * 16 && Y < ty * 16 + 16) { flag2 = true; break; }
			if (!flag2)
			{
				// with no player within 1000 px of the head the worm is treated as inside the ground and flies straight
				bool near = X < playerX + 20 + 1000 && X + W > playerX - 1000 && Y < playerTopY + 42 + 1000 && Y + H > playerTopY - 1000;
				if (!near) flag2 = true;
			}
			float cx = X + W * 0.5f, cy = Y + H * 0.5f;
			float dx = (int)(pcx / 16f) * 16 - (int)(cx / 16f) * 16, dy = (int)(pcy / 16f) * 16 - (int)(cy / 16f) * 16;
			if (!flag2)
			{
				vy += 0.11f;
				if (vy > num48) vy = num48;
				if (Math.Abs(vx) + Math.Abs(vy) < num48 * 0.4) vx += (vx < 0 ? -1 : 1) * num49 * 1.1f;
				else if (vy == num48) { if (vx < dx) vx += num49; else if (vx > dx) vx -= num49; }
				else if (vy > 4f) vx += (vx < 0 ? 1 : -1) * num49 * 0.9f;
			}
			else
			{
				float d = MathF.Sqrt(dx * dx + dy * dy), a67 = Math.Abs(dx), a68 = Math.Abs(dy), k = num48 / d;
				dx *= k; dy *= k;
				if (!targetInZone)   // flag4 (:53935): the target is in neither zone -> straight down, and past the middle of the underground the chain is deactivated (:53958-53972)
				{
					if (Y / 16f > (rockLayerRow + worldTilesY) / 2.0) return (t, distAt, maxY);
					dx = 0; dy = num48;
				}
				if ((vx > 0 && dx > 0) || (vx < 0 && dx < 0) || (vy > 0 && dy > 0) || (vy < 0 && dy < 0))
				{
					vx += vx < dx ? num49 : vx > dx ? -num49 : 0;
					vy += vy < dy ? num49 : vy > dy ? -num49 : 0;
					if (Math.Abs(dy) < num48 * 0.2 && ((vx > 0 && dx < 0) || (vx < 0 && dx > 0))) vy += (vy > 0 ? 1 : -1) * num49 * 2f;
					if (Math.Abs(dx) < num48 * 0.2 && ((vy > 0 && dy < 0) || (vy < 0 && dy > 0))) vx += (vx > 0 ? 1 : -1) * num49 * 2f;
				}
				else if (a67 > a68)
				{
					vx += vx < dx ? num49 * 1.1f : vx > dx ? -num49 * 1.1f : 0;
					if (Math.Abs(vx) + Math.Abs(vy) < num48 * 0.5) vy += (vy > 0 ? 1 : -1) * num49;
				}
				else
				{
					vy += vy < dy ? num49 * 1.1f : vy > dy ? -num49 * 1.1f : 0;
					if (Math.Abs(vx) + Math.Abs(vy) < num48 * 0.5) vx += (vx > 0 ? 1 : -1) * num49;
				}
			}
			X += vx; Y += vy;
			maxY = Math.Max(maxY, Y);
			if (t == 999) distAt = MathF.Sqrt((X + W / 2 - pcx) * (X + W / 2 - pcx) + (Y + H / 2 - pcy) * (Y + H / 2 - pcy));
		}
		return (-1, distAt, maxY);
	}

	/// <summary>The Brain's phase-1 flight (:31470-31560, :31720-31730): speed 1 toward the target; outside the Crimson localAI[3] counts to 120 and adds (localAI[3] - 60) * 0.25 to velocity.Y every tick; |dx| + |dy| over 6000 px deactivates it. Returns the tick it leaves (-1: never within 3600 ticks) and the farthest Manhattan distance.</summary>
	static (int LeaveTick, float MaxManhattan) BrainFlight(bool inCrimson)
	{
		float x = 600, y = -100, localAI3 = 0, maxM = 0;   // px from the target, which stands still
		for (int t = 0; t < 3600; t++)
		{
			float dx = -x, dy = -y, d = MathF.Sqrt(dx * dx + dy * dy);
			float vx = d < 1 ? dx : dx / d, vy = d < 1 ? dy : dy / d;
			if (!inCrimson)
			{
				if (localAI3 < 120f) localAI3++;
				if (localAI3 > 60f) vy += (localAI3 - 60f) * 0.25f;
			}
			else if (localAI3 > 0f) localAI3--;
			x += vx; y += vy;
			float m = Math.Abs(x) + Math.Abs(y);
			maxM = Math.Max(maxM, m);
			if (m > 6000f) return (t, maxM);
		}
		return (-1, maxM);
	}

	static void EaterAndBrain()
	{
		ArenaFloor.Footprint floor = FloorFor(2560, 1440);
		var sc = Scenarios[0];
		BossSpawn.Arena arena = ArenaOf(sc, true, floor);
		var solid = Solid(sc, true, floor);
		float playerX = arena.AnchorX - 200f, playerTop = arena.AnchorY - 48f;
		var body = new BossSpawn.Body(38, 38, BossSpawn.Kind.Worm);
		BossSpawn.Point p = BossSpawn.Plan(in arena, in body, playerX);
		double rockLayer = sc.SurfaceRow + 140;   // the underground's top (a value for the model; the despawn depth is (rockLayer + tiles high) / 2)
		var inZone = EaterHead(solid, p.X, p.Y, playerX - 10, playerTop, true, sc.WorldH, rockLayer);
		var outZone = EaterHead(solid, p.X, p.Y, playerX - 10, playerTop, false, sc.WorldH, rockLayer);
		Console.WriteLine($"Eater of Worlds head (port of AI_006), planned point, extended floor: target in a zone: never deactivated, {inZone.DistanceAt1000:F0} px from the target at tick 1000, deepest {(inZone.MaxY - arena.AnchorY) / 16f:F0} tiles under the deck | target in no zone (the sky arena, nothing forced): deactivated at tick {outZone.DespawnTick} ({outZone.DespawnTick / 60f:F1} s), deepest {(outZone.MaxY - arena.AnchorY) / 16f:F0} tiles under the deck");
		Check("Eater of Worlds head: with the zone forced it keeps chasing the target for 50 s and stays within 2500 px of it (no despawn)", inZone.DespawnTick < 0 && inZone.DistanceAt1000 < 2500 && inZone.MaxY < arena.AnchorY + (floor.RowsDown + 40) * 16f);
		Check($"control: with the target in no zone (the sky arena, as it ran on 2026-10-15) the same head runs straight down and is deactivated at tick {outZone.DespawnTick} ({outZone.DespawnTick / 60f:F0} s): the user's client.log has 'Eater of Worlds despawned 3 times'", outZone.DespawnTick > 0 && outZone.DespawnTick < 3000, $"tick {outZone.DespawnTick}");
		var inC = BrainFlight(true);
		var outC = BrainFlight(false);
		Console.WriteLine($"Brain of Cthulhu flight (port of aiStyle 54): in the Crimson never leaves (farthest {inC.MaxManhattan:F0} px Manhattan in 60 s); outside it leaves at tick {outC.LeaveTick} ({outC.LeaveTick / 60f:F1} s)");
		Check("Brain of Cthulhu: with the Crimson forced it stays with its target for 60 s (never past 6000 px Manhattan)", inC.LeaveTick < 0 && inC.MaxManhattan < 1000);
		Check($"control: with the target outside the Crimson (the sky arena) it dives and leaves at tick {outC.LeaveTick} ({outC.LeaveTick / 60f:F1} s): the 'escaped' the user saw", outC.LeaveTick > 0 && outC.LeaveTick < 60 * 30, $"tick {outC.LeaveTick}");
	}

	// ================================================================ 26. side effects

	sealed class World
	{
		public readonly HashSet<string> Flags = new();
		public readonly List<string> Spawned = new(), Items = new();
		/// <summary>The banner kill counter (starts one short of a multiple of 50, so one kill drops the banner item), the bestiary kills, the achievement notifications, the banner items.</summary>
		public int Tally = 49, Bestiary, Achievements, BannerItems;
		/// <summary>Deaths reported to the run (the director's NoteKill).</summary>
		public int Reported;
	}

	/// <summary>How a death is cut off while a run is on: not at all (vanilla), by PreKill only (rounds 1-2), or at NPCLoot itself (round 3).</summary>
	enum Gate { None, PreKillOnly, CutAtNpcLoot }

	/// <summary>
	/// A model of NPC.NPCLoot (out_NPC_all.txt :83513-83560) and DoDeathEvents (:83920-84160) for the roster's types: what a death does to the
	/// world. Achievements, the bestiary kill and the banner tally (counter, item at the multiple) run BEFORE PreKill (:83522-83533); the drops,
	/// OnKill and the death events after it. <paramref name="gate"/> says how the run cuts the death off when <paramref name="running"/>.
	/// </summary>
	static void Die(World w, int type, bool boss, Gate gate, bool running)
	{
		if (running && gate == Gate.CutAtNpcLoot) { w.Reported++; return; }   // BossRushLootSystem's detour: only NPCLoader.PreKill is called (ours reports)
		w.Achievements++; w.Bestiary++;                   // CountKillForAchievements / RegisterKill (before PreKill)
		w.Tally++; if (w.Tally % 50 == 0) w.BannerItems++;   // CountKillForBannersAndDropThem
		if (running && gate == Gate.PreKillOnly) { w.Reported++; return; }   // NPCLoader.PreKill returned false
		w.Items.Add("drops");                             // NPCLoot_DropItems: bags, trophies, masks, relics, weapons
		w.Items.Add("mod OnKill");
		switch (type)                                     // DoDeathEvents
		{
			case 50: if (!w.Flags.Contains("unlockedSlimeBlueSpawn")) { w.Flags.Add("unlockedSlimeBlueSpawn"); w.Spawned.Add("Nerdy Slime"); } w.Flags.Add("downedSlimeKing"); break;
			case 4: w.Flags.Add("downedBoss1"); break;
			case 13: case 14: case 15: case 266: if (boss) { w.Flags.Add("spawnMeteor"); w.Flags.Add("downedBoss2"); } break;
			case 35: if (boss) w.Flags.Add("downedBoss3"); break;
			case 222: w.Flags.Add("downedQueenBee"); break;
			case 134: if (boss) { w.Flags.Add("downedMechBoss1"); w.Flags.Add("downedMechBossAny"); } break;
			case 125: case 126: if (boss) { w.Flags.Add("downedMechBoss2"); w.Flags.Add("downedMechBossAny"); } break;
			case 127: if (boss) { w.Flags.Add("downedMechBoss3"); w.Flags.Add("downedMechBossAny"); } break;
			case 262: w.Flags.Add("downedPlantBoss"); break;
			case 245: w.Flags.Add("downedGolemBoss"); break;
			case 370: w.Flags.Add("downedFishron"); break;
			case 636: w.Flags.Add("downedEmpressOfLight"); break;
			case 668: w.Flags.Add("downedDeerclops"); break;
			case 657: w.Flags.Add("downedQueenSlime"); break;
			case 439: w.Flags.Add("downedAncientCultist"); w.Flags.Add("lunarEvents"); break;
			case 398: w.Flags.Add("downedMoonlord"); break;
			case 113: w.Flags.Add("hardMode"); break;
		}
		if (boss) { w.Items.Add("boss potions and hearts"); w.Items.Add("treasure bag"); }
		w.Items.Add("coins"); w.Items.Add("hearts");      // NPCLoot_DropMoney / DropHeals
	}

	static bool Untouched(World w) => w.Items.Count == 0 && w.Flags.Count == 0 && w.Spawned.Count == 0 && w.Tally == 49 && w.Bestiary == 0 && w.Achievements == 0 && w.BannerItems == 0;

	static bool SameAs(World a, World b) => a.Items.SequenceEqual(b.Items) && a.Flags.SetEquals(b.Flags) && a.Spawned.SequenceEqual(b.Spawned) && a.Tally == b.Tally && a.Bestiary == b.Bestiary && a.Achievements == b.Achievements && a.BannerItems == b.BannerItems;

	static void SideEffects()
	{
		// ---- the predicates, running and not running
		bool[] bools = { false, true };
		Check("outside a run every predicate is false: normal play is untouched (PreKill, the item net, the town guard, the heart policy)",
			!RunSideEffects.SuppressesKill(false) && bools.All(a => bools.All(b => !RunSideEffects.CancelsItem(false, a, b))) && bools.All(t => !RunSideEffects.CancelsTownSpawn(false, t)) && !RunSideEffects.SuppressesHeartPolicy(false));
		Check("in a run an NPC's loot or death item is cancelled; a player's death drop, a thrown item and a non-loot source are not",
			RunSideEffects.CancelsItem(true, true, true) && !RunSideEffects.CancelsItem(true, true, false) && !RunSideEffects.CancelsItem(true, false, true) && !RunSideEffects.CancelsItem(true, false, false));
		Check("in a run a town NPC or town slime that appears is removed; a hostile one is not the guard's business", RunSideEffects.CancelsTownSpawn(true, true) && !RunSideEffects.CancelsTownSpawn(true, false));

		// ---- every boss of the roster, its parts and minions: dying in a run leaves nothing; outside a run it is exactly vanilla
		var typesByBoss = new List<(string Id, int Type, bool Boss)>();
		foreach (BossStage s in BossRushRoster.Default)
			foreach (int t in s.Cores.Concat(s.Parts).Concat(s.Minions).Distinct())
				typesByBoss.Add((s.Id, t, s.IsCore(t)));
		var failing = new List<string>();
		int vanillaEffects = 0;
		int controlLeaks = 0;
		foreach (var (id, type, boss) in typesByBoss)
		{
			var inRun = new World();
			Die(inRun, type, boss, Gate.CutAtNpcLoot, RunSideEffects.SuppressesKill(true));
			var outside = new World();
			Die(outside, type, boss, Gate.CutAtNpcLoot, RunSideEffects.SuppressesKill(false));
			var baseline = new World();
			Die(baseline, type, boss, Gate.None, false);
			var oldGate = new World();
			Die(oldGate, type, boss, Gate.PreKillOnly, true);
			vanillaEffects += baseline.Items.Count + baseline.Flags.Count + baseline.Spawned.Count;
			if (oldGate.Achievements > 0 && oldGate.Bestiary > 0 && oldGate.BannerItems > 0) controlLeaks++;
			if (!Untouched(inRun) || inRun.Reported != 1) failing.Add($"{id}/{type} in a run: {string.Join(",", inRun.Items)}{string.Join(",", inRun.Flags)}{string.Join(",", inRun.Spawned)} tally {inRun.Tally} bestiary {inRun.Bestiary} achievements {inRun.Achievements} banners {inRun.BannerItems} reported {inRun.Reported}");
			if (!SameAs(outside, baseline) || outside.Reported != 0) failing.Add($"{id}/{type} outside a run differs from vanilla");
		}
		Check($"{typesByBoss.Count} roster NPC types (cores, parts, minions of the 17 bosses): dying in a run adds no item, flag, spawn, achievement, bestiary kill, banner count or banner item, and is still reported to the run once; dying outside a run is identical to vanilla (the baseline alone adds {vanillaEffects} effects, so the model is not empty)", failing.Count == 0 && vanillaEffects > typesByBoss.Count, string.Join(" | ", failing.Take(5)));
		Check($"control (review finding 1): the rounds 1-2 gate - PreKill alone - let the achievement, the bestiary kill, the banner count and the banner ITEM through on all {typesByBoss.Count} types ({controlLeaks} of them in the model), so the cut moved to NPCLoot itself", controlLeaks == typesByBoss.Count);
		var king = new World();
		Die(king, 50, true, Gate.None, false);
		var kingInRun = new World();
		Die(kingInRun, 50, true, Gate.CutAtNpcLoot, true);
		Check("King Slime: vanilla's first death sets downedSlimeKing + unlockedSlimeBlueSpawn and spawns the Nerdy Slime (the NPC the user saw come out of it, ViolentlySpawnNerdySlime ans-grab :84158-84159); in a run it spawns nobody", king.Spawned.SequenceEqual(new[] { "Nerdy Slime" }) && king.Flags.Contains("downedSlimeKing") && kingInRun.Spawned.Count == 0 && kingInRun.Flags.Count == 0);
		var wof = new World(); Die(wof, 113, true, Gate.None, false);
		var wofRun = new World(); Die(wofRun, 113, true, Gate.CutAtNpcLoot, true);
		Check("Wall of Flesh (not in the roster, but a mod or a foreign boss could be it): vanilla starts Hardmode, in a run it does not", wof.Flags.Contains("hardMode") && wofRun.Flags.Count == 0);
		var eater = new World(); Die(eater, 13, true, Gate.None, false);
		var cultist = new World(); Die(cultist, 439, true, Gate.None, false);
		Check("the Eater / Brain meteor flag and the Cultist's Lunar Events are in the model's baseline (so the run's silence is a real gate): " + string.Join(",", eater.Flags) + " / " + string.Join(",", cultist.Flags), eater.Flags.Contains("spawnMeteor") && cultist.Flags.Contains("lunarEvents"));
		var blueSlime = new World(); Die(blueSlime, 1, false, Gate.CutAtNpcLoot, true);
		var blueSlimeVanilla = new World(); Die(blueSlimeVanilla, 1, false, Gate.None, false);
		Check("an ordinary enemy (Blue Slime) is cut off the same way in a run (the scope is every NPC death, as the user asked), and its 50th kill drops the banner item in vanilla only", Untouched(blueSlime) && blueSlime.Reported == 1 && blueSlimeVanilla.BannerItems == 1);
		Check("the run's gate is closed off single player and outside a run: the predicate is the whole truth table (SuppressesKill is the identity on 'the gate is open')", RunSideEffects.SuppressesKill(true) && !RunSideEffects.SuppressesKill(false));

		// ---- review finding 4: a death that never reaches PreKill (ModNPC.SpecialOnKill returning true) is still reported after checkDead
		Check("checkDead's report: a dying NPC that is gone is reported when the gate is open; one whose CheckDead kept it alive (a phase change) is not; a linked worm segment is never 'dying'; with the gate closed nothing is reported",
			RunSideEffects.IsDying(true, 0, -1, 7) && !RunSideEffects.IsDying(true, 5, -1, 7) && !RunSideEffects.IsDying(false, 0, -1, 7) && !RunSideEffects.IsDying(true, 0, 3, 7) && RunSideEffects.IsDying(true, 0, 7, 7)
			&& RunSideEffects.ReportsAfterCheckDead(true, true, false) && !RunSideEffects.ReportsAfterCheckDead(true, true, true) && !RunSideEffects.ReportsAfterCheckDead(true, false, false) && !RunSideEffects.ReportsAfterCheckDead(false, true, false));

		// ---- the ledger: a flag that changed during a run is put back exactly
		var led = new ProgressLedger();
		var flags = new Dictionary<string, bool> { ["downedSlimeKing"] = false, ["downedBoss2"] = true, ["hardMode"] = false, ["unlockedSlimeBlueSpawn"] = false };
		led.Snapshot(flags.Select(kv => (kv.Key, kv.Value)));
		flags["downedSlimeKing"] = true; flags["unlockedSlimeBlueSpawn"] = true; flags["downedBoss2"] = true;
		var changed = led.Restore(n => flags[n], (n, v) => flags[n] = v);
		Check("ProgressLedger: the two flags a mod set during the run are put back exactly, the one already true stays true, the order is the snapshot's", changed.SequenceEqual(new[] { "downedSlimeKing", "unlockedSlimeBlueSpawn" }) && !flags["downedSlimeKing"] && !flags["unlockedSlimeBlueSpawn"] && flags["downedBoss2"] && !flags["hardMode"]);
		Check("ProgressLedger: nothing changed, nothing restored; without a snapshot nothing happens", led.Restore(n => flags[n], (n, v) => flags[n] = v).Count == 0 && new ProgressLedger().Restore(n => true, (n, v) => throw new InvalidOperationException()).Count == 0);

		// ---- leftovers of a finished stage
		Check("leftovers: an active hostile NPC of the stage's family that the director never adopted, near the arena, is swept; an adopted one (the director owns it), a town NPC, an unrelated type, an inactive one and a far one are not",
			RunSideEffects.IsLeftover(true, false, true, false, 3000) && !RunSideEffects.IsLeftover(true, false, true, true, 3000) && !RunSideEffects.IsLeftover(true, true, true, false, 3000)
			&& !RunSideEffects.IsLeftover(true, false, false, false, 3000) && !RunSideEffects.IsLeftover(false, false, true, false, 3000) && !RunSideEffects.IsLeftover(true, false, true, false, RunSideEffects.LeftoverRadiusPx + 1));
	}
}
