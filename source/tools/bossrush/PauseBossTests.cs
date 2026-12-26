// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using MeleeTerraria.Common.BossRush;
using MeleeTerraria.Common.Terrasmash;

// Integration 1022 (user rules: in Terrasmash "Start boss fight here" only summons the boss, the way Terraria does, no Final Destination, no
// run, no screen; Cheats > Respect boss biome/time enrage, off by default): the Terraria-free pieces of that spawn. Which kind of fight each
// mode gets, what is summoned for a choice (the Twins are two summons; every boss goes through Terraria's own NPC.SpawnOnPlayer, the Golem and
// Duke Fishron with what that call needs: an altar, a bobber), the cap of the summon, the live groups that decide whose AI is shown its home
// (PauseBossGroups, by identity) and that the home environment exists for the bosses that enrage by biome or time (BossEnvironment's table).
// Evidence level: synthetic test.
static class PauseBossTests
{
	static Action<string, bool, string> _c;

	static void Check(string what, bool ok, string detail = "") => _c(what, ok, detail);

	public static void Run(Action<string, bool, string> check)
	{
		_c = check;
		Console.WriteLine("== 29. integration 1022: the pause menu's boss fight here: a spawn in Terrasmash, a run elsewhere ==");
		Kinds();
		Requests();
		Needs();
		Groups();
		Homes();
	}

	static void Kinds()
	{
		foreach (TerrasmashMode mode in new[] { TerrasmashMode.Terrasmash, TerrasmashMode.Stock, TerrasmashMode.Time, TerrasmashMode.Stamina, TerrasmashMode.BossRush })
		{
			BossHereKind want = mode == TerrasmashMode.Terrasmash ? BossHereKind.SpawnOnly : BossHereKind.KeepArenaRun;
			Check($"{TerrasmashModes.Name(mode)}: the boss fight here is {want}", BossFightHere.KindFor(mode) == want, BossFightHere.KindFor(mode).ToString());
		}
		Check("a fight with nobody to hand over is not ended first (Grok review)", !BossFightHere.MayEndFight(0) && BossFightHere.MayEndFight(1) && BossFightHere.MayEndFight(4));
		Check("the menu's cap and the rule's cap are one number", BossRushMenu.MaxSpawnAtOnce == BossFightHere.MaxSpawnAtOnce);
		Check("the long floor of a restart on the arena waits for the players (Sol review, finding 3); a match that ends for good removes it at once",
			BossFightHere.FloorAtMatchEnd(true) == FloorEnd.WhenFree && BossFightHere.FloorAtMatchEnd(false) == FloorEnd.Now);
	}

	static BossStage Stage(string id) => BossRushRoster.Find(id);

	static void Requests()
	{
		var twins = BossFightHere.Requests(new[] { Stage("the-twins") });
		Check("the Twins are two summons of Terraria's own path (Retinazer and Spazmatism)",
			twins.Count == 2 && twins.All(r => r.Need == SummonNeed.None) && twins.Select(r => r.Type).OrderBy(t => t).SequenceEqual(new[] { BossRushRoster.Retinazer, BossRushRoster.Spazmatism }),
			string.Join(", ", twins));
		var golem = BossFightHere.Requests(new[] { Stage("golem") });
		Check("the Golem goes through Terraria's own SpawnOnPlayer (which puts it on the altar); the request says it needs a Lihzahrd altar",
			golem.Count == 1 && golem[0].Type == BossRushRoster.Golem && golem[0].Need == SummonNeed.LihzahrdAltar, string.Join(", ", golem));
		var duke = BossFightHere.Requests(new[] { Stage("duke-fishron") });
		Check("Duke Fishron too (at the bobber); the request says it needs one of the player's fishing bobbers",
			duke.Count == 1 && duke[0].Type == BossRushRoster.DukeFishron && duke[0].Need == SummonNeed.FishingBobber, string.Join(", ", duke));
		var skel = BossFightHere.Requests(new[] { Stage("skeletron"), Stage("king-slime") });
		Check("the others need nothing, in the order given", skel.Count == 2 && skel.All(r => r.Need == SummonNeed.None) && skel[0].Type == BossRushRoster.SkeletronHead && skel[1].Type == BossRushRoster.KingSlime, string.Join(", ", skel));
		Check("nothing chosen, nothing summoned", BossFightHere.Requests(null).Count == 0 && BossFightHere.Requests(new BossStage[0]).Count == 0);
		var plan = BossRushPlan.FromSelection(new[] { true, false }.Concat(Enumerable.Repeat(false, BossRushRoster.Default.Count - 2)).ToArray(), false);
		Check("a choice's stages are the plan's stages in roster order", BossFightHere.StagesOf(plan).Count == 1 && BossFightHere.StagesOf(plan)[0] == BossRushRoster.Default[0]);
	}

	/// <summary>
	/// Sol review of round 2, finding 6: the Golem and Duke Fishron are placed by Terraria's own summon (at the altar, at the bobber), never at
	/// an offset of this mod's; what that call needs near the player is checked beforehand and said when it is missing.
	/// </summary>
	static void Needs()
	{
		Check("the types: the Golem needs an altar, Duke Fishron a bobber, every other boss nothing",
			SummonNeeds.Of(BossRushRoster.Golem) == SummonNeed.LihzahrdAltar && SummonNeeds.Of(BossRushRoster.DukeFishron) == SummonNeed.FishingBobber
			&& BossRushRoster.Default.Where(s => s.Id != "golem" && s.Id != "duke-fishron").All(s => SummonNeeds.Of(s) == SummonNeed.None));
		Check("the stages: golem and duke-fishron carry the need of the type they summon",
			SummonNeeds.Of(Stage("golem")) == SummonNeed.LihzahrdAltar && SummonNeeds.Of(Stage("duke-fishron")) == SummonNeed.FishingBobber && SummonNeeds.Of((BossStage)null) == SummonNeed.None);
		Check("the roster's own flag agrees: exactly the stages that Terraria's summon refuses away from their place are the ones with a need",
			BossRushRoster.Default.All(s => (s.Mode == SummonMode.NearAnchor) == (SummonNeeds.Of(s) != SummonNeed.None)));

		// the altar scan is vanilla's (NPC.SpawnOnPlayer :90010-90037): x and y in [centre - 20, centre + 20)
		int cx = 500, cy = 300;
		bool Scan(int ax, int ay) => SummonNeeds.AltarNear(cx, cy, (x, y) => x == ax && y == ay);
		Check("the altar under the player's centre tile is found", Scan(cx, cy));
		Check("... at the near edge of the scan (centre - 20), both axes", Scan(cx - 20, cy - 20) && Scan(cx - 20, cy) && Scan(cx, cy - 20));
		Check("... and at the far edge that vanilla still reads (centre + 19)", Scan(cx + 19, cy + 19) && Scan(cx + 19, cy) && Scan(cx, cy + 19));
		Check("... but not a tile past it: centre + 20 and centre - 21 are outside the scan", !Scan(cx + 20, cy) && !Scan(cx, cy + 20) && !Scan(cx - 21, cy) && !Scan(cx, cy - 21));
		Check("no altar anywhere: nothing found", !SummonNeeds.AltarNear(cx, cy, (x, y) => false) && SummonNeeds.AltarReach == 20);
		Check("the altar's anchor tile is vanilla's: tile 237, frame (18, 0)", SummonNeeds.AltarTileType == 237 && SummonNeeds.AltarFrameX == 18 && SummonNeeds.AltarFrameY == 0);

		Check("the reasons say what is missing and where Terraria puts the boss",
			SummonNeeds.Missing(SummonNeed.LihzahrdAltar).Contains("Lihzahrd altar") && SummonNeeds.Missing(SummonNeed.LihzahrdAltar).Contains("20 tiles")
			&& SummonNeeds.Missing(SummonNeed.FishingBobber).Contains("fishing line") && SummonNeeds.Missing(SummonNeed.FishingBobber).Contains("bobber")
			&& SummonNeeds.Missing(SummonNeed.None) == null);
		Check("the hints for the picker name the altar and the fishing line, and nothing for the others",
			SummonNeeds.Hint(SummonNeed.LihzahrdAltar).Contains("Lihzahrd altar") && SummonNeeds.Hint(SummonNeed.FishingBobber).Contains("fishing line") && SummonNeeds.Hint(SummonNeed.None) == null);

		Check("nothing skipped, no line of chat", BossFightHere.Notice(null) == null && BossFightHere.Notice(new (string, string)[0]) == null);
		string notice = BossFightHere.Notice(new[] { ("Golem", SummonNeeds.Missing(SummonNeed.LihzahrdAltar)), ("Duke Fishron", SummonNeeds.Missing(SummonNeed.FishingBobber)) });
		Check("what was skipped is named, with its reason, in one line", notice != null && notice.StartsWith("Boss fight here: Golem needs", StringComparison.Ordinal) && notice.Contains("; Duke Fishron needs") && !notice.Contains("\n"), notice);

		Check("multiplayer stays off, with its reason: single player, the server makes the boss, no message to ask it",
			BossFightHere.MultiplayerRefusal.StartsWith("single player only", StringComparison.Ordinal) && BossFightHere.MultiplayerRefusal.Contains("server") && BossFightHere.MultiplayerRefusal.Contains("NPC.SpawnOnPlayer"));
	}

	static readonly TerrasmashMode T = TerrasmashMode.Terrasmash;

	/// <summary>A model of the world for the groups: the NPCs that are on, by instance id (the type they have now).</summary>
	sealed class Npcs
	{
		public readonly Dictionary<int, int> On = new();
		public int Probe(int id) => On.TryGetValue(id, out int t) ? t : -1;
	}

	/// <summary>Terraria's summon of a stage inside the window: each (instance, type) is made with the boss-spawn source; returns what the window took.</summary>
	static int Summon(PauseBossGroups g, Npcs world, BossStage stage, params (int Id, int Type)[] made)
	{
		g.BeginSummon(stage);
		foreach (var (id, type) in made)
		{
			world.On[id] = type;
			g.NoteSpawn(id, type, true, -1);
		}
		return g.EndSummon();
	}

	static void Groups()
	{
		// Sol review of round 2, finding 2: the groups are made of IDENTITIES. A natural boss of the same type, a summon that made nothing,
		// and a boss that outlives the summoned one must never be shown the lie, and a dead group must be gone at once.
		var g = new PauseBossGroups();
		var w = new Npcs();
		Check("no group: nothing applies (the AI detour costs nothing)", !g.Applies(1, false, T) && g.Count == 0 && g.MemberCount == 0 && !g.WindowOpen);

		// a natural Empress is on before the summon
		w.On[5] = BossRushRoster.HallowBoss;
		g.NoteSpawn(5, BossRushRoster.HallowBoss, false, -1);
		Check("a natural Empress (no window, no parent) is not taken", g.Count == 0 && !g.Applies(5, false, T));
		g.BeginSummon(Stage("empress-of-light"));
		Check("the window is open inside Terraria's summon call", g.WindowOpen);
		Check("... and a natural boss spawning of its own accord inside it, without the boss-spawn source (a night spawn), is not taken", !g.NoteSpawn(6, BossRushRoster.HallowBoss, false, -1) && !g.IsMember(6));
		Check("... nor an NPC of another type that carries the boss-spawn source (the summon asked for the Empress)", !g.NoteSpawn(7, BossRushRoster.Plantera, true, -1) && !g.IsMember(7));
		g.EndSummon();
		Check("a summon that made nothing leaves no group behind (no 5-second grace)", g.Count == 0 && g.MemberCount == 0 && !g.WindowOpen);

		// the real summon of the Empress
		int made = Summon(g, w, Stage("empress-of-light"), (10, BossRushRoster.HallowBoss));
		Check("the Empress the summon made is one of a live group", made == 1 && g.Count == 1 && g.Applies(10, false, T));
		Check("the natural Empress of the same type, there before, is NOT shown the lie", !g.Applies(5, false, T));
		Check("... and neither is another that appears later without the window (a night spawn, another summon item)", !g.NoteSpawn(11, BossRushRoster.HallowBoss, true, -1) && !g.Applies(11, false, T));
		Check("Respect boss biome/time enrage on: vanilla, nothing applies", !g.Applies(10, true, T));
		Check("only in Terrasmash: in the other modes nothing applies", !g.Applies(10, false, TerrasmashMode.Stock) && !g.Applies(10, false, TerrasmashMode.BossRush));
		Check("an NPC nobody asked about (an id that was never seen) is not touched", !g.Applies(999, false, T));

		// the natural boss outlives the summoned one: the group is gone with its core
		w.On.Remove(10);
		int dropped = g.Prune(w.Probe);
		Check("when the summoned Empress dies the group goes at once even though ANOTHER Empress of the same type is alive", dropped == 1 && g.Count == 0 && g.MemberCount == 0 && !g.Applies(10, false, T) && !g.Applies(5, false, T));
		w.On.Remove(5);

		// children: what a member's own AI makes (Skeletron's hands) are members; the same type from elsewhere is not
		Summon(g, w, Stage("skeletron"), (20, BossRushRoster.SkeletronHead));
		Check("Skeletron's hand made by his AI (parent = him) is one of the group", g.NoteSpawn(21, BossRushRoster.SkeletronHand, false, 20) && g.Applies(21, false, T));
		Check("a hand whose parent is not ours is not", !g.NoteSpawn(22, BossRushRoster.SkeletronHand, false, 777) && !g.Applies(22, false, T));
		w.On[21] = BossRushRoster.SkeletronHand;
		Check("a head that appears by itself, near the group (a natural Skeletron), is not", !g.NoteSpawn(23, BossRushRoster.SkeletronHead, false, -1) && !g.Applies(23, false, T));
		w.On[23] = BossRushRoster.SkeletronHead;
		g.Prune(w.Probe);
		Check("with the summoned head alive the group stays, its hand included, and the natural head beside it is not a member",
			g.Count == 1 && g.Applies(21, false, T));
		w.On[20] = BossRushRoster.SkeletronHead;
		w.On.Remove(20);
		g.Prune(w.Probe);
		Check("... the head dies: the group and its hand go; the natural head was never in it", g.Count == 0 && !g.Applies(21, false, T) && !g.Applies(23, false, T));
		w.On.Clear();

		// the Twins: two summons in one window, one group; it lives while either eye does
		Check("the Twins: both eyes the window made are in one group", Summon(g, w, Stage("the-twins"), (30, BossRushRoster.Retinazer), (31, BossRushRoster.Spazmatism)) == 2 && g.Count == 1 && g.Applies(30, false, T) && g.Applies(31, false, T));
		w.On.Remove(30);
		g.Prune(w.Probe);
		Check("... one eye dead: the group stays for the other, and the dead one stops counting", g.Count == 1 && !g.IsMember(30) && g.Applies(31, false, T));
		w.On.Remove(31);
		g.Prune(w.Probe);
		Check("... both dead: the group is gone", g.Count == 0 && g.MemberCount == 0);

		// a core that changes type (a worm segment becomes a head) is judged by the type it has now
		Summon(g, w, Stage("eater-of-worlds"), (40, BossRushRoster.EaterofWorldsHead));
		g.NoteSpawn(41, BossRushRoster.EaterofWorldsBody, false, 40);
		w.On[41] = BossRushRoster.EaterofWorldsBody;
		w.On.Remove(40);
		g.Prune(w.Probe);
		Check("Eater of Worlds: the head is dead but a segment (a core by its type) lives: the group stays", g.Count == 1 && g.Applies(41, false, T));
		w.On[41] = BossRushRoster.Creeper;   // the member turned into something that is not a core of the stage
		g.Prune(w.Probe);
		Check("... and when no member is a core any more by the type it has now, the group goes", g.Count == 0);
		w.On.Clear();

		// two summons at once, different stages: independent groups
		Summon(g, w, Stage("plantera"), (50, BossRushRoster.Plantera));
		Summon(g, w, Stage("queen-bee"), (51, BossRushRoster.QueenBee));
		w.On.Remove(50);
		g.Prune(w.Probe);
		Check("two groups are independent: Plantera's dies, the Queen Bee's stays", g.Count == 1 && !g.Applies(50, false, T) && g.Applies(51, false, T));

		// a new window while one is open (the host crashed between Begin and End): the first is discarded, not leaked into the next
		g.BeginSummon(Stage("king-slime"));
		g.NoteSpawn(60, BossRushRoster.KingSlime, true, -1);
		g.BeginSummon(Stage("brain-of-cthulhu"));
		Check("a window left open is discarded by the next one (its NPC is not a member)", !g.IsMember(60));
		g.EndSummon();
		g.Clear();
		Check("a world change clears the groups and the window", g.Count == 0 && g.MemberCount == 0 && !g.WindowOpen);
	}

	/// <summary>The home environment exists for the bosses that the biome, the depth or the time of day enrage (BossEnvironment's table, the one a Boss Rush run uses).</summary>
	static void Homes()
	{
		EnvironmentLie empress = BossEnvironment.ForVanilla(BossRushRoster.HallowBoss);
		Check("the Empress of Light: fought as at night (ai[3] enraged bits off), not by changing the time of day", empress.EmpressNight && !empress.IsNone, empress.ToString());
		Check("... and her AI is told it is night when it asks (NPC.ShouldEmpressBeEnraged), so the day can never set the rage bit again inside the same call (Sol review, finding 1)", empress.NightDecisions, empress.ToString());
		EnvironmentLie skeletron = BossEnvironment.ForVanilla(BossRushRoster.SkeletronHead);
		Check("Skeletron: the day mode (ai[1] == 2) is cleared before its AI", skeletron.ClearDayMode, skeletron.ToString());
		Check("... and his AI is told it is night when it asks (Main.IsItDay), Skeletron Prime's too: the dawn mode is not set again inside the call",
			skeletron.NightDecisions && BossEnvironment.ForVanilla(BossRushRoster.SkeletronPrime).NightDecisions);
		Check("the Eye of Cthulhu and its servants, both Twins and every segment of the Destroyer would fly away by day: they are told it is night too",
			new[] { BossRushRoster.EyeofCthulhu, BossRushRoster.ServantofCthulhu, BossRushRoster.Retinazer, BossRushRoster.Spazmatism, BossRushRoster.TheDestroyer, BossRushRoster.TheDestroyerBody, BossRushRoster.TheDestroyerTail }
				.All(t => BossEnvironment.ForVanilla(t).NightDecisions));
		EnvironmentLie fishron = BossEnvironment.ForVanilla(BossRushRoster.DukeFishron);
		Check("Duke Fishron: the ocean clause is answered (a narrower world width inside its AI)", fishron.NarrowBandPx == BossEnvironment.OceanBandPx, fishron.ToString());
		EnvironmentLie plantera = BossEnvironment.ForVanilla(BossRushRoster.Plantera);
		Check("Plantera: shown the jungle and a surface that is not above her", (plantera.Zones & ArenaZones.Jungle) != 0 && plantera.Surface != SurfaceLie.None, plantera.ToString());
		EnvironmentLie golem = BossEnvironment.ForVanilla(BossRushRoster.Golem);
		Check("the Golem: shown the temple and the jungle", (golem.Zones & ArenaZones.Temple) != 0 && (golem.Zones & ArenaZones.Jungle) != 0, golem.ToString());
		EnvironmentLie bee = BossEnvironment.ForVanilla(BossRushRoster.QueenBee);
		Check("the Queen Bee: shown the jungle", (bee.Zones & ArenaZones.Jungle) != 0, bee.ToString());
		Check("a boss with no biome or time enrage has no lie (King Slime)", BossEnvironment.ForVanilla(BossRushRoster.KingSlime).IsNone);
		// the lie lives inside one AI call and puts everything back (the same scope the host uses)
		var world = new BossEnvironment.EnvWorld();
		var before = world.Clone();
		bool ran = false;
		BossEnvironment.Run(world, in plantera, () => { ran = true; Check("inside Plantera's AI the world shows the jungle", (world.Zones & ArenaZones.Jungle) != 0); });
		Check("after the AI call the world is as it was (zones, surface, width), so the background and the time are untouched", ran && world.SameState(before));
		Check("the lie never touches the time of day: the model world's night flag is the one it had", world.Night == before.Night);
	}
}
