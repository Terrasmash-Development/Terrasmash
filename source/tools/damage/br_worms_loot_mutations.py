# SPDX-License-Identifier: GPL-3.0-or-later
"""br-worms-loot: the negative controls of this task, kept in a file of their own so that merging other tasks' mutation lists into
run_private.py cannot collide with them. run_private.py calls mutations(BOSS_SUITE) once and appends the result to its own list.

Each entry is (name, suite, file relative to the mod's source folder, text before, text after): the text is replaced in a private copy,
the Boss Rush suite is built over that copy, and the run is EXPECTED TO FAIL (exit 1). A text that no longer matches stops the run.
"""


def mutations(boss_suite):
    suite = boss_suite
    return [
        # ---- round 1 (2026-10-15): mod worms found by their class family (the vanilla aiStyle test saw none of Calamity's), a death in a run
        # reaching the loot and the death events (the Nerdy Slime), the item net, the town guard, the Brain's and the Eater's zones, the
        # Destroyer's point under the floor line or on the wrong side of a world edge, the Brain's Euclidean leash, the progress ledger,
        # the leftover sweep, and the spawn check that judges SpawnOnPlayer's tile.
        ("worm-family", suite, "Common/BossRush/ModdedBosses.cs", "if (IsWormHeadName(f.InternalName, Sibling))", "if (false)"),
        ("kill-gate", suite, "Common/BossRush/RunSideEffects.cs", "public static bool SuppressesKill(bool running) => running;", "public static bool SuppressesKill(bool running) => false;"),
        ("item-net", suite, "Common/BossRush/RunSideEffects.cs", "=> running && lootOrDeathSource && sourceEntityIsNpc;", "=> false;"),
        ("town-guard", suite, "Common/BossRush/RunSideEffects.cs", "public static bool CancelsTownSpawn(bool running, bool townLike) => running && townLike;", "public static bool CancelsTownSpawn(bool running, bool townLike) => false;"),
        ("zone-brain", suite, "Common/BossRush/BossEnvironment.cs", 'new[] { 266 }, new EnvironmentLie(ArenaZones.Crimson, SurfaceLie.Zero)', 'new[] { 266 }, new EnvironmentLie(ArenaZones.None, SurfaceLie.Zero)'),
        ("zone-eater", suite, "Common/BossRush/BossEnvironment.cs", 'new[] { 13, 14, 15 }, new EnvironmentLie(ArenaZones.Corrupt | ArenaZones.Crimson)', 'new[] { 13, 14, 15 }, new EnvironmentLie(ArenaZones.None)'),
        ("spawn-below", suite, "Common/BossRush/BossSpawn.cs", "y = a.AnchorY - WormLiftTiles * TilePx;", "y = a.AnchorY + 20f * TilePx;"),
        ("spawn-edge", suite, "Common/BossRush/BossSpawn.cs", "side = roomLeft < roomRight ? -1f : 1f;", "side = roomLeft < roomRight ? 1f : -1f;"),
        ("spawn-judge", suite, "Common/BossRush/BossSpawn.cs", 'return "under the floor line";', "return null;"),
        ("brain-metric", suite, "Common/BossRush/BossFleeRules.cs", "BossRushRoster.BrainofCthulhu => new ExitRule(DistanceMetric.Manhattan,", "BossRushRoster.BrainofCthulhu => new ExitRule(DistanceMetric.Euclidean,"),
        ("ledger", suite, "Common/BossRush/RunSideEffects.cs", "if (now(name) != was)", "if (false)"),
        ("leftover", suite, "Common/BossRush/RunSideEffects.cs", "=> active && !friendlyOrTown && inFamily && !adopted && distancePx <= LeftoverRadiusPx;", "=> active && !friendlyOrTown && inFamily && distancePx <= LeftoverRadiusPx;"),
        # ---- round 2 (G15): the environment lies. Plantera's jungle, the restore of the surface, the Empress assigning 0 blindly, the Duke's
        # narrowed world still wide enough for the clause, a lie that ignores the save hold, a Run without its finally, the Duke's surface the wrong way round.
        ("env-plantera", suite, "Common/BossRush/BossEnvironment.cs", 'new[] { 262, 263 }, new EnvironmentLie(ArenaZones.Jungle, SurfaceLie.Zero), Vanilla +', 'new[] { 262, 263 }, new EnvironmentLie(ArenaZones.None, SurfaceLie.Zero), Vanilla +'),
        ("env-restore", suite, "Common/BossRush/BossEnvironment.cs", "if (saved.SurfaceApplied) { saved.SurfaceApplied = false; w.WorldSurface = saved.Surface; }", "if (saved.SurfaceApplied) { saved.SurfaceApplied = false; }"),
        ("env-empress", suite, "Common/BossRush/BossEnvironment.cs", "public static float EmpressNightAi3(float ai3) => ai3 == 2f ? 0f : ai3 == 3f ? 1f : ai3;", "public static float EmpressNightAi3(float ai3) => 0f;"),
        ("env-duke", suite, "Common/BossRush/BossEnvironment.cs", "(int)Math.Floor((playerX + bandPx) / 16f)));", "(int)Math.Floor((playerX + bandPx) / 16f) + 40));"),
        ("env-hold", suite, "Common/BossRush/BossEnvironment.cs", "if (!w.TryHoldGlobals())", "if (!(w.TryHoldGlobals() || true))"),
        ("env-finally", suite, "Common/BossRush/BossEnvironment.cs", "Exit(w, ref saved);", ";"),
        # ---- round 3 (Grok review): the Deep surface is the world's last row (and still the wrong way round if inverted), the hold is released,
        # the Remix Empress needs BOTH halves of her lie, a save never runs under a lie (timeout), the spawn check rejects solids and a player,
        # a death that never reaches PreKill is still reported after checkDead, and a linked worm segment is never 'dying'.
        ("env-deep", suite, "Common/BossRush/BossEnvironment.cs", "w.WorldSurface = lie.Surface == SurfaceLie.Deep ? Math.Max(0, w.TilesY - 1) : 0.0;", "w.WorldSurface = lie.Surface == SurfaceLie.Deep ? 0.0 : Math.Max(0, w.TilesY - 1);"),
        ("env-deep-past-world", suite, "Common/BossRush/BossEnvironment.cs", "w.WorldSurface = lie.Surface == SurfaceLie.Deep ? Math.Max(0, w.TilesY - 1) : 0.0;", "w.WorldSurface = lie.Surface == SurfaceLie.Deep ? w.TilesY + 1 : 0.0;"),
        ("env-release", suite, "Common/BossRush/BossEnvironment.cs", "if (saved.GlobalsHeld) { saved.GlobalsHeld = false; w.ReleaseGlobals(); }", "if (saved.GlobalsHeld) { saved.GlobalsHeld = false; }"),
        ("env-remix-surface", suite, "Common/BossRush/BossEnvironment.cs", "bool surface = lie.Surface != SurfaceLie.None || (lie.EmpressNight && w.Remix);", "bool surface = lie.Surface != SurfaceLie.None;"),
        ("env-remix-rage", suite, "Common/BossRush/BossEnvironment.cs", "w.EmpressRageMode = false;", "w.EmpressRageMode = w.EmpressRageMode;"),
        ("hold-timeout", suite, "Common/BossRush/BossEnvironment.cs", "if (clock.ElapsedMilliseconds >= maxWaitMs)\n\t\t\t\t\t\treturn false;", "if (clock.ElapsedMilliseconds >= maxWaitMs)\n\t\t\t\t\t\tbreak;"),
        ("hold-wait", suite, "Common/BossRush/BossEnvironment.cs", "while (System.Threading.Interlocked.CompareExchange(ref _lies, 0, 0) != 0)", "while (false)"),
        ("hold-refuse", suite, "Common/BossRush/BossEnvironment.cs", "if (System.Threading.Interlocked.CompareExchange(ref _saving, 0, 0) != 0)", "if (false)"),
        ("check-solid", suite, "Common/BossRush/BossSpawn.cs", 'return "inside solid tiles";', "return null;"),
        ("check-player", suite, "Common/BossRush/BossSpawn.cs", 'return "on top of a player";', "return null;"),
        # ---- fix-1225-h: a boss that collides with tiles: no wider search, the near-anchor point taken as it comes, nothing asked under a walker's
        # feet, and a boss that passes through blocks searched like the rest
        ("spawn-gaps", suite, "Common/BossRush/BossSpawn.cs", "if (obstacles != null && !b.ThroughTiles)", "if (false)"),
        ("spawn-near-anchor", suite, "Common/BossRush/BossSpawn.cs", "if (b.ThroughTiles || obstacles == null)", "if (true)"),
        ("spawn-stands", suite, "Common/BossRush/BossSpawn.cs", "return ground == null || ground(", "return true || ground("),
        ("spawn-through", suite, "Common/BossRush/BossSpawn.cs", "if (b.ThroughTiles || obstacles == null)", "if (obstacles == null)"),
        # fix-1225-aa: a room at any other height (a dug chamber) is not looked for
        ("spawn-any-height", suite, "Common/BossRush/BossSpawn.cs", "foreach (float y in heights) // near-any-height", "foreach (float y in heights.GetRange(0, 0)) // near-any-height"),
        ("checkdead-report", suite, "Common/BossRush/RunSideEffects.cs", "=> gateOpen && wasDying && !stillActive;", "=> false;"),
        ("checkdead-segment", suite, "Common/BossRush/RunSideEffects.cs", "&& !(realLife >= 0 && realLife != whoAmI);", ";"),
    ]
