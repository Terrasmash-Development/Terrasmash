# SPDX-License-Identifier: GPL-3.0-or-later
"""Integration 2026-10-22: this branch's own jobs and negative controls, in a file of their own so that merging other tasks' lists into
run_private.py cannot collide with them. run_private.py calls jobs(...) and mutations() once each.

 1. User rule: the cheats (Infinite Air Jumps, Immune To Everything) and the fast anchor (the Fast anchor key, holding Select, the pause
    menu's Fast anchor, the Fast anchor value of Main menu button behavior) work only in Terrasmash mode; in Melee's original modes they
    are off and the pause menu greys out its Fast anchor and Cheats rows (PauseMenuTests.TerrasmashOnly, tonly-*).
 2. Bug review finding 6, low item: Direct Controller Input is read once per match plan, so switching it mid-match does not freeze
    P2-P4 (PauseMenuTests.DirectInputLatch, dci-*).
 3. Grok review of the pause menu, and the user's rules of 2026-10-22 for "Start boss fight here": in Terrasmash it only summons the
    bosses the way Terraria does (no Final Destination, run, screen, background or time change; the match stays Terrasmash), elsewhere
    a Boss Rush runs on the arena that is up, after the participants are known; Cheats > Respect boss biome/time enrage (off) shows the
    bosses of those spawns their home environment (PauseBossTests in the bossrush suite, PauseMenuTests.BossFightHereRules, bh-*).

jobs: (name, project, parameters, expected exit code). The pausemenu suite carries these rules' own checks; its "glue" mode reads the
Terraria-bound host files as text and takes a check name as a negative control (that check's text is cut out first).
mutations: (name, suite, file relative to the mod's source folder, text before, text after), the suite must FAIL (exit 1) over the mutant.
"""


import os


def jobs(common):
    out = [("terrasmash-only-glue", "pausemenu", ["glue", common], 0)]
    for check in ("hit", "air", "flow", "pause", "toggle", "latch", "direct", "sticky", "audio", "bhkind", "bhorder", "bhpure", "bhai", "bhpad", "bhback", "bhmusic", "bhchat", "bhff", "bhrefusal", "bhfloor", "bhmp", "bhneeds", "bhnochat", "bhtime", "bhlive", "bhstrict", "bhtip", "autotestinert", "autotestcallers"):
        if check.startswith("autotest") and not os.path.isdir(os.path.join(common, "Debug", "Autotest")):
            continue   # the published tree does not carry the lab's autotest
        out.append((f"terrasmash-only-glue-{check}-control", "pausemenu", ["glue", common, check], 1))
    return out


BOSS = "bossrush/run/nested/BossRushV2Tests"


def mutations():
    modes = "Common/Terrasmash/TerrasmashModes.cs"
    menu = "Common/Terrasmash/PauseMenu.cs"
    flow = "Common/Terrasmash/AnchorFlow.cs"
    plan = "Common/Terrasmash/TerrasmashMatchPlan.cs"
    return [
        # every mode gets the cheats and the fast anchor
        ("tonly-rule-open", "pausemenu", modes, "public static bool TerrasmashOnlyAllowed(TerrasmashMode m) => m == TerrasmashMode.Terrasmash;",
         "public static bool TerrasmashOnlyAllowed(TerrasmashMode m) => true;"),
        # Boss Rush counted as Terrasmash (it is the pause menu's "boss fight here" mode)
        ("tonly-rule-bossrush", "pausemenu", modes, "public static bool TerrasmashOnlyAllowed(TerrasmashMode m) => m == TerrasmashMode.Terrasmash;",
         "public static bool TerrasmashOnlyAllowed(TerrasmashMode m) => m == TerrasmashMode.Terrasmash || m == TerrasmashMode.BossRush;"),
        # the reason missing
        ("tonly-reason", "pausemenu", modes, "TerrasmashOnlyAllowed(m) ? null : \"only in Terrasmash mode\";", "null;"),
        # the Fast anchor row not greyed out / the Cheats row not greyed out
        ("tonly-row-fast", "pausemenu", menu, "e == PauseEntry.FastAnchor || e == PauseEntry.Cheats ?", "e == PauseEntry.Cheats ?"),
        ("tonly-row-cheats", "pausemenu", menu, "e == PauseEntry.FastAnchor || e == PauseEntry.Cheats ?", "e == PauseEntry.FastAnchor ?"),
        # another row greyed out too
        ("tonly-row-wide", "pausemenu", menu, "e == PauseEntry.FastAnchor || e == PauseEntry.Cheats ?", "e != PauseEntry.MainScreen ?"),
        # the flow still toggles at once with the fast anchor off
        ("tonly-flow-toggle", "pausemenu", flow, "return !fastAllowed ? KeyGAction.Ignore : anchorActive ? KeyGAction.RemoveAnchorNow : KeyGAction.PlaceAnchorNow;",
         "return anchorActive ? KeyGAction.RemoveAnchorNow : KeyGAction.PlaceAnchorNow;"),
        # the flow also drops the Main menu question when the fast anchor is off
        ("tonly-flow-ask", "pausemenu", flow, "if (fast || !menusAvailable)\n\t\t\t\treturn !fastAllowed",
         "if (fast || !menusAvailable || !fastAllowed)\n\t\t\t\treturn !fastAllowed"),
        # Direct Controller Input, read once per plan: the latch never records / the second Begin overwrites it / the plan ignores it and
        # follows the live option / it latches even without guests (a single player would no longer see the change) / a CPU counts as a
        # guest / "boss fight here" forgets the match's latch.
        ("dci-latch-never", "pausemenu", plan, "public void LatchDirectInput(bool option) => DirectInput ??= option;",
         "public void LatchDirectInput(bool option) { }"),
        ("dci-latch-overwrite", "pausemenu", plan, "public void LatchDirectInput(bool option) => DirectInput ??= option;",
         "public void LatchDirectInput(bool option) => DirectInput = option;"),
        ("dci-live", "pausemenu", plan, "HasLocalGuests && DirectInput.HasValue ? DirectInput.Value : liveOption;", "liveOption;"),
        ("dci-always", "pausemenu", plan, "HasLocalGuests && DirectInput.HasValue ? DirectInput.Value : liveOption;", "DirectInput.HasValue ? DirectInput.Value : liveOption;"),
        ("dci-guest-cpu", "pausemenu", plan, "if (Kinds[i] == PortKind.Human && CharKinds[i] >= 0)", "if (Kinds[i] != PortKind.Closed)"),
        ("dci-here-drop", "pausemenu", plan, "p.DirectInput = from.DirectInput;", ""),
        # Grok review / user rules: the boss fight here. The menu's cap (every boss at once) / the plan that keeps the arena / BACK on the
        # pause menu's character screen / the kind per mode / ending the fight with nobody to hand over
        ("bh-menu-cap", "pausemenu", "Common/BossRush/BossRushMenu.cs", "if (SelectedCount == 0 || SpawnOnly && SelectedCount > MaxSpawnAtOnce)", "if (SelectedCount == 0)"),
        ("bh-plan-keep", "pausemenu", plan, "if (keepArena && from != null && from.HasAnchor)", "if (false && keepArena && from != null && from.HasAnchor)"),
        ("bh-back", "pausemenu", "Common/Terrasmash/AnchorFlow.cs", "public bool BackLeavesScreens => State == AnchorFlowState.InMenus && Origin == AnchorFlowOrigin.PauseMenu && _pauseScreen == FlowScreen.TerrasmashCharacterScreen;",
         "public bool BackLeavesScreens => false;"),
        ("bh-kind", BOSS, "Common/Terrasmash/BossFightHere.cs", "TerrasmashModes.TerrasmashOnlyAllowed(mode) ? BossHereKind.SpawnOnly : BossHereKind.KeepArenaRun;", "BossHereKind.KeepArenaRun;"),
        ("bh-mayend", BOSS, "Common/Terrasmash/BossFightHere.cs", "public static bool MayEndFight(int participants) => participants > 0;", "public static bool MayEndFight(int participants) => true;"),
        # Sol review of round 2, finding 6: the Golem and Duke Fishron go through Terraria's own summon with what it needs (an altar, a bobber), and the
        # vanilla altar scan's reach; the picker says what they need
        ("bh-requests-need", BOSS, "Common/Terrasmash/BossFightHere.cs", "list.Add(new SpawnRequest(type, SummonNeeds.Of(type), s.Id));", "list.Add(new SpawnRequest(type, SummonNeed.None, s.Id));"),
        ("bh-altar-reach", BOSS, "Common/BossRush/BossRushRoster.cs", "x < centerTileX + AltarReach; x++)", "x <= centerTileX + AltarReach; x++)"),
        ("bh-altar-type", BOSS, "Common/BossRush/BossRushRoster.cs", "npcType == BossRushRoster.Golem ? SummonNeed.LihzahrdAltar :", "npcType == BossRushRoster.Golem ? SummonNeed.None :"),
        ("bh-picker-hint", "pausemenu", "Common/BossRush/BossRushMenu.cs", "string place = SpawnOnly ? SummonNeeds.Hint(SummonNeeds.Of(s)) : null;", "string place = null;"),
        # the groups are IDENTITIES (Sol review of round 2, finding 2): the option / the mode / a natural boss of the same type / the window's
        # type check and source check / a summon that made nothing / the core test of the prune / the parent chain
        ("bh-groups-respect", BOSS, "Common/Terrasmash/BossFightHere.cs", "=> _byMember.Count != 0 && !respectEnrage && TerrasmashModes.TerrasmashOnlyAllowed(mode) && _byMember.ContainsKey(instance);",
         "=> _byMember.Count != 0 && TerrasmashModes.TerrasmashOnlyAllowed(mode) && _byMember.ContainsKey(instance);"),
        ("bh-groups-mode", BOSS, "Common/Terrasmash/BossFightHere.cs", "=> _byMember.Count != 0 && !respectEnrage && TerrasmashModes.TerrasmashOnlyAllowed(mode) && _byMember.ContainsKey(instance);",
         "=> _byMember.Count != 0 && !respectEnrage && _byMember.ContainsKey(instance);"),
        ("bh-groups-identity", BOSS, "Common/Terrasmash/BossFightHere.cs", "TerrasmashModes.TerrasmashOnlyAllowed(mode) && _byMember.ContainsKey(instance);",
         "TerrasmashModes.TerrasmashOnlyAllowed(mode);"),
        ("bh-groups-type", BOSS, "Common/Terrasmash/BossFightHere.cs", "if (bossSpawnSource && _window != null && Array.IndexOf(_window.Summon, npcType) >= 0)",
         "if (bossSpawnSource && _window != null)"),
        ("bh-groups-source", BOSS, "Common/Terrasmash/BossFightHere.cs", "if (bossSpawnSource && _window != null && Array.IndexOf(_window.Summon, npcType) >= 0)",
         "if (_window != null && Array.IndexOf(_window.Summon, npcType) >= 0)"),
        ("bh-groups-empty", BOSS, "Common/Terrasmash/BossFightHere.cs", "if (g.Members.Count == 0)\n\t\t\t\treturn 0;", "if (false)\n\t\t\t\treturn 0;"),
        ("bh-groups-core", BOSS, "Common/Terrasmash/BossFightHere.cs", "else if (Array.IndexOf(g.Cores, type) >= 0)\n\t\t\t\t\t\tcoreOn = true;", "else\n\t\t\t\t\t\tcoreOn = true;"),
        ("bh-groups-parent", BOSS, "Common/Terrasmash/BossFightHere.cs", "else if (parentInstance >= 0 && _byMember.TryGetValue(parentInstance, out Group parentGroup))", "else if (false && _byMember.TryGetValue(parentInstance, out Group parentGroup))"),
        # Sol review of round 2, finding 1: the hour's decisions are set / put back / asked / strict, and the rows cover the right bosses
        ("env-night-enter", BOSS, "Common/BossRush/BossEnvironment.cs", "w.NightDecisions = true;", "w.NightDecisions = false;"),
        ("env-night-exit", BOSS, "Common/BossRush/BossEnvironment.cs", "w.NightDecisions = saved.Decisions; }", "}"),
        ("env-strict", BOSS, "Common/BossRush/BossEnvironment.cs", "if (saved.GlobalsRefused)\n\t\t\t\t\treturn false;", "if (false)\n\t\t\t\t\treturn false;"),
        ("env-refused-flag", BOSS, "Common/BossRush/BossEnvironment.cs", "saved.GlobalsRefused = true;", "saved.GlobalsRefused = false;"),
        ("env-time-ask", BOSS, "Common/BossRush/BossEnvironment.cs", "public static bool IsItDay(bool real) => !_night && real;", "public static bool IsItDay(bool real) => real;"),
        ("env-skeletron-hour", BOSS, "Common/BossRush/BossEnvironment.cs", "new EnvironmentLie(clearDayMode: true, nightDecisions: true), Vanilla + \" :20552", "new EnvironmentLie(clearDayMode: true), Vanilla + \" :20552"),
        ("env-eye-hour", BOSS, "Common/BossRush/BossEnvironment.cs", "new[] { 4, 5 }, new EnvironmentLie(nightDecisions: true)", "new[] { 4, 5 }, new EnvironmentLie(ArenaZones.Jungle)"),
        ("env-empress-hour", BOSS, "Common/BossRush/BossEnvironment.cs", "new EnvironmentLie(empressNight: true, nightDecisions: true)", "new EnvironmentLie(empressNight: true)"),
        ("env-uncovered", BOSS, "Common/BossRush/BossEnvironment.cs", "playerTopY < 800f)", "playerTopY < 80f)"),
        ("bh-floor-policy", BOSS, "Common/Terrasmash/BossFightHere.cs", "keepArena ? FloorEnd.WhenFree : FloorEnd.Now;", "FloorEnd.Now;"),
        ("bh-enrage-default", "config", "Common/Configs/CheatsConfig.cs", "[DefaultValue(false)]\n\t\tpublic bool RespectBossEnrage = false;",
         "[DefaultValue(true)]\n\t\tpublic bool RespectBossEnrage = true;"),
        # a controller on a door the rule closed (Direct Controller Input off) keeps its hand there: A never reaches JoinDoor, no error sound
        ("dci-sticky", "css", "Common/UI/Css/CssInput.cs", "=> !(kind == PortKind.Closed && !humanPads); // dci-sticky", "=> true; // dci-sticky"),
    ]
