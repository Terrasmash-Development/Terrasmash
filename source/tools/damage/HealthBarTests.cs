// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;

// Task fighter-hpbar: the decision "does Terraria's entity health-bar pass draw a bar under this player", Terraria-free. Suite
// healthbar-new (run_private.py); the mutation controls healthbar-no-mask and healthbar-mask-all put the old / an over-wide rule back
// in the real FighterHealthBarRule.cs and must FAIL here (exit 1). Evidence level: synthetic test of the decision against a MODEL of
// the vanilla condition (Main.DrawInterface_14_EntityHealthBars, decompiled tModLoader 2026.8: the player loop after the NPC loop,
// product-builds/ans-bossrush/decomp/out_Main_all.txt:58012-58014). The hook that applies the rule while the vanilla pass runs
// (EphemeralAvatarGate.HideFighterHealthBars) is checked by source inspection and by the build, not here; nothing here runs the game.
static class HealthBarTests
{
	static int checks, failed;
	static void Check(bool ok, string name) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL " + name); } }

	const int MyPlayer = 0;

	/// <summary>One slot of Main.player as the vanilla loop reads it. Fighter = a private Melee lease (P2-P4); P1 and Terraria players are not.</summary>
	readonly record struct Slot(string Name, int Index, bool Fighter, bool Active, bool Ghost, bool Dead, bool Invis, int Life, int LifeMax);

	/// <summary>The vanilla condition for one slot k, verbatim from the decompile: k != myPlayer && active && !ghost && !dead && !invis && statLife != statLifeMax2.</summary>
	static bool VanillaDrawsBar(Slot s, int life)
		=> s.Index != MyPlayer && s.Active && !s.Ghost && !s.Dead && !s.Invis && life != s.LifeMax;

	/// <summary>The bar of one slot with the mod: the vanilla pass reads the life the rule shows (what the hook writes for its length).</summary>
	static bool ModDrawsBar(Slot s) => VanillaDrawsBar(s, FighterHealthBarRule.ShownLife(s.Fighter, s.Life, s.LifeMax));

	static Slot Lease(int index, int life, int lifeMax, bool active = true, bool dead = false)
		=> new("lease " + index, index, true, active, false, dead, false, life, lifeMax);

	static int Main()
	{
		BugReproduced();
		FighterNeverShowsABar();
		OthersKeepTerraria();
		Rule();
		Console.WriteLine($"HEALTHBAR TESTS {checks - failed}/{checks}, failures {failed}");
		return failed == 0 ? 0 : 1;
	}

	// The user's case: three local humans in Stamina rules (150 HP, the log's "creation with stamina rules: 150 HP"). The model of the
	// vanilla pass, WITHOUT the rule, draws a bar under P2/P3 from the first hit, and none under P1 (k == myPlayer) or at full life.
	static void BugReproduced()
	{
		Slot p1 = new("P1 (local player)", MyPlayer, false, true, false, false, false, 100, 150);
		Check(!VanillaDrawsBar(p1, p1.Life), "the model: no vanilla bar under the local player P1, however hurt it is");
		Slot full = Lease(254, 150, 150);
		Check(!VanillaDrawsBar(full, full.Life), "the model: a lease at full life has no vanilla bar");
		Slot hurt = Lease(254, 149, 150);
		Check(VanillaDrawsBar(hurt, hurt.Life), "the model: a lease one point down has the vanilla bar (the user's bar under P2/P3 in Stamina)");
		Slot koTomb = Lease(254, 0, 150, active: false, dead: true);
		Check(!VanillaDrawsBar(koTomb, koTomb.Life), "the model: a KO'd lease (tombstone: inactive and dead) has no vanilla bar");
	}

	// The fix: for every lease, in every state, every life of every max life, the mod's pass draws no bar.
	static void FighterNeverShowsABar()
	{
		int bars = 0, cases = 0;
		foreach (int max in new[] { 1, 2, 99, 100, 150, 400, 999 })
			foreach (int index in new[] { 1, 253, 254, 255 })   // any index but P1's: the leases sit at the highest free host indexes
				for (int life = 0; life <= max; life++)
					foreach (var (active, dead, ghost, invis) in new[] { (true, false, false, false), (false, true, false, false), (true, true, false, false), (true, false, true, false), (true, false, false, true) })
					{
						var s = new Slot("lease", index, true, active, ghost, dead, invis, life, max);
						cases++;
						if (ModDrawsBar(s)) { bars++; if (bars <= 3) Console.WriteLine($"  bar: max {max}, index {index}, life {life}, active {active}, dead {dead}, ghost {ghost}, invis {invis}"); }
					}
		Check(cases > 20000, "the sweep is big enough to mean something (" + cases + " cases)");
		Check(bars == 0, "no Terraria health bar under any lease: any life, any max life, active/KO/ghost/invisible (" + bars + " bars in " + cases + " cases)");

		// the named states of the task: damaged, KO, respawn, shield, held by a boss. A lease is one object whatever the engine does with
		// the fighter, so the same rule covers them; the life they show is what differs.
		Check(!ModDrawsBar(Lease(254, 90, 150)), "damaged: no bar");
		Check(!ModDrawsBar(Lease(254, 0, 150, active: false, dead: true)), "KO (tombstone): no bar");
		Check(!ModDrawsBar(Lease(254, 150, 150)), "respawn (full life again): no bar");
		Check(!ModDrawsBar(Lease(254, 1, 150)), "shield / held / last hit point (1 of 150): no bar");
		Check(!ModDrawsBar(Lease(254, 140, 150)), "shield / held by a boss, damaged: no bar");
		// the whole table of a Terrasmash match with three humans at once, as the user played it (22:51 in the log: P1 Kirby, P2 DK, P3 Zelda)
		Slot[] table =
		{
			new("P1", MyPlayer, false, true, false, false, false, 120, 150),
			Lease(254, 77, 150),
			Lease(253, 3, 150),
			Lease(252, 0, 150, active: false, dead: true),
		};
		Check(table.All(s => !ModDrawsBar(s)), "a 3-human Terrasmash table: no bar anywhere");
		Check(table.Count(s => VanillaDrawsBar(s, s.Life)) == 2, "and without the rule the same table has two bars (P2 and P3)");
	}

	// A Terraria player (Melee mode off, or a remote player) is not a fighter: the rule shows it its own life, so Terraria's bar is unchanged.
	static void OthersKeepTerraria()
	{
		int differences = 0, cases = 0;
		foreach (int max in new[] { 1, 100, 400, 500 })
			for (int life = 0; life <= max; life++)
				foreach (int index in new[] { 0, 1, 5, 254 })
					foreach (var (active, dead, ghost, invis) in new[] { (true, false, false, false), (true, true, false, false), (false, false, false, false), (true, false, true, false), (true, false, false, true) })
					{
						var s = new Slot("terraria", index, false, active, ghost, dead, invis, life, max);
						cases++;
						if (ModDrawsBar(s) != VanillaDrawsBar(s, s.Life)) differences++;
					}
		Check(differences == 0, "a Terraria player: the same bar as vanilla in all " + cases + " cases (" + differences + " differ)");
		var hurt = new Slot("remote Terraria player", 5, false, true, false, false, false, 250, 400);
		Check(ModDrawsBar(hurt), "a hurt Terraria player keeps Terraria's bar (the negative control of the fix)");
		var full = new Slot("remote Terraria player", 5, false, true, false, false, false, 400, 400);
		Check(!ModDrawsBar(full), "a Terraria player at full life has none, as in vanilla");
	}

	static void Rule()
	{
		Check(FighterHealthBarRule.ShownLife(true, 10, 150) == 150, "a fighter is shown its max life");
		Check(FighterHealthBarRule.ShownLife(false, 10, 150) == 10, "anyone else is shown its own life");
		bool idem = true;
		for (int life = 0; life <= 200; life++) idem &= FighterHealthBarRule.ShownLife(true, life, 150) == 150 && FighterHealthBarRule.ShownLife(false, life, 150) == life;
		Check(idem, "the rule depends on the fighter flag only, for every life");
	}
}
