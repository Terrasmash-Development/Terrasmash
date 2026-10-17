# SPDX-License-Identifier: GPL-3.0-or-later
"""Run the damage regressions in a private directory; never build in ModSources."""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile


ICON_ANCHOR = "public override void PostAI(NPC npc)"
BOSS_SUITE = "bossrush/run/nested/BossRushV2Tests"
ICON_DRAW = ("public override void PostDraw(NPC npc, Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)\n"
             "\t\t{\n\t\t\tif (!Active(npc) || NpcDamageProfile.Root(npc) != npc) return;\n%s"
             "\t\t\tvar icon = Terraria.GameContent.TextureAssets.Buff[ModContent.BuffType<Stunned>()].Value;\n"
             "\t\t\tspriteBatch.Draw(icon, npc.Top - screenPos - new Vector2(0f, 18f), null, Color.White,\n"
             "\t\t\t\t0f, icon.Size() * 0.5f, 0.6f, Microsoft.Xna.Framework.Graphics.SpriteEffects.None, 0f);\n\t\t}\n\n\t\t")
ICON_ALWAYS = ICON_DRAW % ""
ICON_FALLBACK = ICON_DRAW % "\t\t\tif (_sleep && NpcSleepFx.Drawn) return;\n"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--work", type=Path)
    parser.add_argument("--only", nargs="+", metavar="JOB", help="run only the named jobs (including explicit control jobs)")
    parser.add_argument("--dll", type=Path)
    parser.add_argument("--old-dll", type=Path)
    parser.add_argument("--old-profile", type=Path)
    parser.add_argument("--old-effects", type=Path)
    parser.add_argument("--old-stage", type=Path)
    parser.add_argument("--files", type=Path)
    parser.add_argument("--engine-dll", type=Path, help="melee_core.dll for the kbcopy engine suite (Kirby swallows the 26 fighters); needs --files")
    args = parser.parse_args()
    source = Path(__file__).resolve().parent
    mod = source.parents[1]
    work = args.work.resolve() if args.work else Path(tempfile.mkdtemp(prefix="melee-damage-"))
    if work == mod or work.is_relative_to(mod):
        parser.error("The build directory must be outside the mod source tree.")
    if (args.dll or args.old_dll or args.engine_dll) and not args.files:
        parser.error("Native tests require --files pointing to the user's extracted files.")
    work.mkdir(parents=True, exist_ok=True)
    # Each project needs its own obj/bin; a shared incremental cache can execute another suite's apphost.
    (work / "Directory.Build.props").write_text(
        '<Project><PropertyGroup><BaseIntermediateOutputPath>obj/$(MSBuildProjectName)/</BaseIntermediateOutputPath>'
        '<BaseOutputPath>bin/$(MSBuildProjectName)/</BaseOutputPath></PropertyGroup></Project>')
    for file in source.glob("*.cs"):
        shutil.copy2(file, work / file.name)
    for file in source.glob("*.csproj"):
        text = file.read_text().replace("../../", mod.as_posix() + "/")
        (work / file.name).write_text(text)
    # G18 lock-on: the autoaim harness (pure rule + host glue). Paths rewritten the same way as tools/autoaim/run_tests.py.
    autoaim_src = source.parent / "autoaim"
    shutil.copytree(autoaim_src, work / "autoaim", dirs_exist_ok=True, ignore=shutil.ignore_patterns("bin", "obj", "__pycache__"))
    for file in (work / "autoaim").rglob("*.csproj"):
        text = file.read_text()
        text = text.replace("../../../Common/", mod.as_posix() + "/Common/")
        text = text.replace("../../Common/", mod.as_posix() + "/Common/")
        text = text.replace("../../../Localization/", mod.as_posix() + "/Localization/")
        file.write_text(text)
    # g49 fighter-select key: the harness reads Common as text. Pass that directory: a walk up from the
    # exe cannot see it after this copy (the work folder is outside the mod tree). "control" rewrites the
    # select default onto K so it collides with C-stick down; that job must fail.
    shutil.copytree(source.parent / "keydefaults", work / "keydefaults", dirs_exist_ok=True, ignore=shutil.ignore_patterns("bin", "obj", "__pycache__"))
    shutil.copytree(source.parent / "paths", work / "paths", dirs_exist_ok=True, ignore=shutil.ignore_patterns("bin", "obj", "__pycache__"))
    for file in (work / "paths").rglob("*.csproj"):
        file.write_text(file.read_text().replace("../../", mod.as_posix() + "/"))
    key_common = str((mod / "Common").resolve())
    jobs = [("songvolume-new", "songvolume", [], 0), ("songvolume-control", "songvolume", ["control"], 1),
            ("songloudness-new", "songloudness", [], 0),
            ("damage-new", "damage", [], 0), ("damage-old", "damage", ["old"], 1),
            ("incoming-new", "incoming", [], 0), ("sources-new", "sources", [], 0),
            ("worm-new", "worm", [], 0), ("effects-new", "effects", [], 0), ("measure", "measure", [], 0), ("balance-new", "balance", [], 0),
            ("config-new", "config", [], 0), ("config-nomigrate", "config", ["nomigrate"], 1),
            ("keyboardfighter-new", "keyboardfighter", [], 0),
            ("grab-new", "grab", [], 0), ("stage-new", "stage", [], 0), ("swallow-new", "swallow", [], 0), ("swallow-control", "swallow", ["control"], 1),
            ("deflect-new", "deflect", [], 0), ("deflect-naive", "deflect", ["naive"], 1),
            ("camera-new", "camera", [], 0), ("camera-control", "camera", ["control"], 1),
            ("camera-control-r2", "camera", ["control-r2"], 1), ("camera-control-r3", "camera", ["control-r3"], 1),
            ("camera-control-r4", "camera", ["control-r4"], 1), ("camera-control-r5", "camera", ["control-r5"], 1),
            ("streams-new", "streams", [], 0), ("solar-new", "solar", [], 0), ("css-new", "css", [], 0), ("cpuai-new", "cpuai", [], 0),
            ("healtick-new", "healtick", [], 0),
            ("healthbar-new", "healthbar", [], 0),
            ("icekb-new", "icekb", [], 0),
            ("anchorkb-new", "anchorkb", [], 0),
            ("v249-new", "v249", [], 0),
            ("autoaim-targeting", "autoaim/AutoAimTests", [], 0),
            ("autoaim-glue", "autoaim/Glue/Glue", [], 0),
            ("kbcopy-new", "kbcopy", [], 0),
            ("paths-new", "paths/PathsTests", [], 0),
            ("keydefaults-new", "keydefaults/KeyDefaultTests", [key_common], 0),
            ("keydefaults-control", "keydefaults/KeyDefaultTests", [key_common, "control"], 1),
            # g70: gameplay chatter stays out of Main.NewText. "control" splices a KO line and a Boss Rush
            # "is down" Say back into the scanned text; quietchat-new must pass and that splice must fail.
            ("quietchat-new", "quietchat", [key_common], 0),
            ("quietchat-control", "quietchat", [key_common, "control"], 1),
            ("menubuttons-new", "menubuttons", [], 0),
            ("selectmenu-new", "selectmenu", [], 0),
            ("watchdog-new", "watchdog", [], 0)]
    # Boss Rush's private harness must link this integration, not the original task worktree.
    boss_source = source.parent / "bossrush"
    boss_work = work / "bossrush" / "run" / "nested"
    boss_work.mkdir(parents=True, exist_ok=True)
    old_root = "__BOSSRUSH_SOURCE__"
    for file in boss_source.iterdir():
        if file.suffix in (".cs", ".csproj"):
            (boss_work / file.name).write_text(file.read_text().replace(old_root, mod.as_posix()))
    # the Terrasmash root is the first ancestor holding product-builds (main checkout: product/source; worktrees: product-wt/<task>/source)
    root = next((d for d in mod.parents if (d / "product-builds").is_dir()), mod.parents[2])
    fixture = root / "product-builds" / "ans-bossrush" / "r5-bossrush" / "calamity" / "calamity_bosses.txt"
    if not fixture.is_file():
        raise FileNotFoundError("Boss Rush requires the existing private Calamity fixture: " + str(fixture))
    (work / "bossrush" / "calamity").mkdir(parents=True, exist_ok=True)
    shutil.copy2(fixture, work / "bossrush" / "calamity" / fixture.name)
    jobs.append(("bossrush-new", BOSS_SUITE, [], 0))
    jobs.append(("bigbf-new", "bigbf", [], 0))   # big-battlefield: the stage, its tiles, its collision, its points, its floor
    jobs.append(("spawnheight-new", "spawnheight", [], 0))   # g65: FD/BBF points, terrain = ground + Melee height, never inside a solid
    if args.old_effects:
        project = (work / "effects.csproj").read_text().replace(
            mod.as_posix() + "/Common/Combat/NpcHitEffects.cs", args.old_effects.resolve().as_posix())
        project = project.replace("</PropertyGroup>", "<DefineConstants>$(DefineConstants);OLD</DefineConstants></PropertyGroup>")
        (work / "effects-old.csproj").write_text(project)
        jobs.append(("effects-old", "effects-old", [], 1))
    if args.old_stage:
        project = (work / "stage.csproj").read_text().replace(
            mod.as_posix() + "/Common/Terrasmash/StageSelectSession.cs", args.old_stage.resolve().as_posix())
        (work / "stage-old.csproj").write_text(project)
        jobs.append(("stage-old", "stage-old", ["old"], 1))
    if args.old_profile:
        project = (work / "worm.csproj").read_text().replace(
            mod.as_posix() + "/Common/Combat/NpcDamageProfile.cs", args.old_profile.resolve().as_posix())
        (work / "worm-old.csproj").write_text(project)
        jobs.append(("worm-old", "worm-old", [], 1))
    if args.dll:
        jobs.append(("bomb-new", "bomb", [str(args.dll.resolve()), str(args.files.resolve()), "note"], 0))
    if args.old_dll:
        jobs.append(("bomb-old", "bomb", [str(args.old_dll.resolve()), str(args.files.resolve()), "note"], 1))
    if args.engine_dll:
        jobs.append(("kbcopy-engine", "kbcopy", ["engine", str(args.engine_dll.resolve()), str(args.files.resolve())], 0))
    # Actual source mutations: each new rule must detect the corresponding old behaviour.
    mutations = [
        ("cpu-cut", "damage", "Common/Combat/InteractionPolicy.cs", "fighter == Role.Human;", "true;"),
        ("cpu-owner", "damage", "Common/Combat/InteractionPolicy.cs", "e.Owners = ownerSlot >= 0 ? s : e.Owners | s;", "e.Owners |= s;"),
        ("world-event", "sources", "Common/Combat/InteractionSpawn.cs", "return InteractionPolicy.Spawn.WorldEvent;", "return InteractionPolicy.Spawn.Other;"),
        ("lava-window", "incoming", "Common/Combat/HitBridgeLogic.cs", "id.Index != 1", "true"),
        # Row 78 round 2: the Stunned icon must not be drawn. sleep-icon puts back the round-1 PostDraw (icon always); icon-fallback the original
        # one (icon unless a sleep has its bubbles painted). Both must be caught by the "NO icon" checks.
        ("sleep-icon", "effects", "Common/Combat/NpcStunned.cs", ICON_ANCHOR, ICON_ALWAYS + ICON_ANCHOR),
        ("icon-fallback", "effects", "Common/Combat/NpcStunned.cs", ICON_ANCHOR, ICON_FALLBACK + ICON_ANCHOR),
        ("boss-cap", "config", "Common/Combat/HitBridgeConfig.cs", 'ClampBossScale(ref FighterToBossDamageScale, "Damage To Bosses And Minibosses");', ""),
        ("part-cap", "config", "Common/Combat/HitBridgeConfig.cs", 'ClampBossScale(ref FighterToBossPartDamageScale, "Damage To Boss Parts");', ""),
        # native-v249 (MTB v2.49): row 18 without the 2 s shield window / with the shield hit given back (re-offered), row 63 with
        # v2.44's slot rule (no engine-only slots: four fighters leave no phantom), row 115 spawning the old explosion online.
        ("v249-shield-window", "v249", "Common/Combat/HitBridgeLogic.cs", "_shieldFrames = ShieldWindowFrames;", "_shieldFrames = 0;"),
        ("v249-shield-spent", "v249", "Common/Combat/HitBridgeLogic.cs", "f != Fate.Applied && f != Fate.Countered && f != Fate.ShieldHit", "f != Fate.Applied && f != Fate.Countered"),
        # phantoms-unlimited (MTB v2.50): the pool is outside player_slots. v249-pool-slots puts back v2.49's engine-slot candidates
        # (4, 5), v250-slot-rule its rule that engine slots 4..5 are free for a phantom, v250-bury-stale a logical bury whose capsule
        # went stale read as still falling (the skipped launch never given back).
        ("v249-pool-slots", "v249", "Common/Combat/PhantomPoolPolicy.cs", "PoolOrder = Handles();", "PoolOrder = { 4, 5 };"),
        ("v250-slot-rule", "v249", "Common/Combat/PhantomPoolPolicy.cs",
         "=> slot >= GrabSeamNative.HandleBase && slot < GrabSeamNative.HandleBase + GrabSeamNative.PoolCapacity;",
         "=> slot >= MeleeCore.MaxSlots && slot < GrabSeamNative.EngineSlots;"),
        ("v250-bury-stale", "swallow", "Common/Combat/SwallowPolicy.cs",
         "=> !found || state == LogicalNoFloor || state == LogicalStale;", "=> !found || state == LogicalNoFloor;"),
        ("v249-ko-online", "v249", "Common/Camera/KoEffectPolicy.cs", "minor >= IsolatedMinor", "true"),
        # hotfix-bossrush (2026-10-15): each new rule must catch its old behaviour. Config: bosses back to x1 by default (item 2), the
        # fight song back to Random by default (item 3). Boss Rush: Final Destination removed with the default state instead of each
        # cell's own (item 5), Save and Exit removing nothing before the save (item 5), the sweep leaving the orphans' tiles (item 5),
        # the same song allowed twice in a row (items 3-4), the songs page unable to turn a song on or off (item 4).
        ("boss-x3", "config", "Common/Combat/HitBridgeConfig.cs",
         "[DefaultValue(3f)]\n\t\t[Range(0f, MaxDamageToEnemies)]\n\t\t[Increment(0.25f)]\n\t\tpublic float FighterToBossDamageScale = 3f;",
         "[DefaultValue(1f)]\n\t\t[Range(0f, MaxDamageToEnemies)]\n\t\t[Increment(0.25f)]\n\t\tpublic float FighterToBossDamageScale = 1f;"),
        ("fd-song-default", "config", "Common/UI/Css/CssConfig.cs", 'public const string DefaultSmashFightSong = "sp_end.hps";', 'public const string DefaultSmashFightSong = "";'),
        # g73: the refill must read General - Cheats. Dropping that read leaves infinite air jumps off, so config must fail.
        ("air-jumps-ignore", "config", "Common/Terrasmash/InfiniteAirJumps.cs", "CheatsConfig.Get?.InfiniteAirJumps == true", "false"),
        ("fd-exact", BOSS_SUITE, "Common/Terrasmash/FinalDestinationBuild.cs", "cells.Write(x, y, in back);", "cells.Write(x, y, default);"),
        ("fd-presave", BOSS_SUITE, "Common/Terrasmash/FinalDestinationBuild.cs",
         "public int PreSaveAndQuit(IFdCells cells, List<(int X, int Y)> restored = null) => Remove(cells, restored);",
         "public int PreSaveAndQuit(IFdCells cells, List<(int X, int Y)> restored = null) => 0;"),
        ("fd-sweep", BOSS_SUITE, "Common/Terrasmash/FinalDestinationBuild.cs", "write(x, y, Cleared(read(x, y)));", "write(x, y, read(x, y));"),
        ("song-repeat", BOSS_SUITE, "Common/UI/Css/FightMusic.cs", "if (candidates.Count > 1 && !string.IsNullOrEmpty(last))", "if (false)"),
        ("song-toggle", BOSS_SUITE, "Common/UI/Css/FightMusic.cs", "Refused = !Multi.Toggle(song.File);", "Refused = false;"),
        # hotfix-bossrush round 2 (review R1): the KO exemption without its finally / without the reader's identity, the rescue landing
        # without the players' boxes / never checked again before the jump.
        ("ai-context-finally", BOSS_SUITE, "Common/BossRush/BossFleeRules.cs", "finally { Exit(previous); }", "finally { }"),
        ("ai-context-identity", BOSS_SUITE, "Common/BossRush/BossFleeRules.cs",
         "public bool Exempts(object reader) => reader != null && ReferenceEquals(reader, Current);", "public bool Exempts(object reader) => Current != null;"),
        ("rescue-players", BOSS_SUITE, "Common/BossRush/BossFleeRules.cs",
         "if (!LandingClear(in box, players, playerMarginPx) || !boxFree(box))", "if (!boxFree(box))"),
        ("rescue-revalidate", BOSS_SUITE, "Common/BossRush/BossFleeRules.cs",
         "=> destinationFree ? RescueAction.Keep : otherLanding ? RescueAction.Retarget", "=> true ? RescueAction.Keep : otherLanding ? RescueAction.Retarget"),
        # boss-damage-norm: every vanilla boss at factor 1 (today's curve: Golem easier than the Eye) / the option's Off ignored (no Off
        # parity) / round 3 (the hybrid of research G11 + G12): the table's anchors ignored / every mod boss as the Eye (no kind of
        # fight) / no cap past Moon Lord / life-1 decoys normalized / the known mod encounters ignored.
        ("boss-norm-off", "damage", "Common/Combat/BossDamageNormalization.cs", "e.Factor = e.Fixed ? 1f : FactorFor(e.Progression, e.EffectiveHits);", "e.Factor = 1f;"),
        ("boss-norm-no-anchors", "damage", "Common/Combat/BossDamageNormalization.cs", "if (e.Progression > KeepThrough && e.Target > 0f)", "if (false)"),
        ("boss-norm-no-archetype", "damage", "Common/Combat/BossDamageNormalization.cs",
         "return FactorFor(progression, BossPool / (ground ? GroundReach : FlierReach));", "return FactorFor(progression, AnchorEffectiveHits);"),
        ("boss-norm-no-cap", "damage", "Common/Combat/BossDamageNormalization.cs",
         "Math.Min(PostMoonLordCap, vl + PostMoonLordSlope * (progression - pl))", "vl + PostMoonLordSlope * (progression - pl)"),
        ("boss-norm-decoy", "damage", "Common/Combat/NpcDamageProfile.cs", " || root.Life <= 1 || ", " || "),
        ("boss-norm-known-off", "damage", "Common/Combat/NpcDamageProfile.cs",
         "if (BossDamageNormalization.TryKnown(npc.type, root.Type, out factor)) return factor;", ""),
        # round 4 (Boss Rush life per extra fighter): the hit not divided by the multiplier (the bar x m, the hits x1) / the bar not scaled.
        # g20: the pillar divisor now follows PlayerLifeOf on the next line, so the control removes only that division.
        ("boss-rush-life-no-divide", "damage", "Common/Combat/NpcDamageProfile.cs", " / PlayerLifeOf(Root(npc))", ""),
        ("boss-rush-life-no-scale", "damage", "Common/Combat/NpcDamageProfile.cs",
         "npc.lifeMax = (int)Math.Min(int.MaxValue, Math.Round(npc.lifeMax * (double)m));", ""),
        # round 5 (Moon Lord as it is): its fight normalized like the others / scaled by Boss Rush's fighters.
        ("moon-lord-normalized", "damage", "Common/Combat/BossDamageNormalization.cs",
         "e.Factor = e.Fixed ? 1f : FactorFor(e.Progression, e.EffectiveHits);", "e.Factor = FactorFor(e.Progression, e.EffectiveHits);"),
        ("moon-lord-players", "damage", "Common/Combat/NpcDamageProfile.cs", " && !BossDamageNormalization.IsFixed(npc.type);", ";"),
        ("boss-norm-toggle", "damage", "Common/Combat/NpcDamageProfile.cs", "if (!cfg.NormalizeBossDamage) return 1f;", ""),
        # br-music-font (2026-10-15): each new rule must catch its old behaviour. Music: the Boss Rush's song restarting with every boss (the
        # resolution always stale), a stream that never stops at its loop point / a single song told to stop, a .hps that loops when asked not to.
        # Font: a long word refused instead of squeezed / never scaled. Boss list: no scrolling, the view not following the cursor, the cursor
        # left out of view by the wheel, a dead wheel, a dead scroll bar drag, a short last row unreachable by Down, only-visible cells not drawn.
        # Tabs: no wrapping at the ends, the list not back to the top, a held button switching every frame, the hint not naming its keys / device.
        ("song-restart", BOSS_SUITE, "Common/UI/Css/FightMusic.cs",
         "=> resolved && !string.Equals(smashSong, resolvedFor, StringComparison.OrdinalIgnoreCase);", "=> resolved;"),
        ("song-loop-flag", BOSS_SUITE, "Common/UI/Css/FightMusic.cs",
         "EndsAtLoop = FightMusicRules.BossRushCandidates(picks, randomPool, onDisc).Count > 1;", "EndsAtLoop = false;"),
        ("song-single-stops", BOSS_SUITE, "Common/UI/Css/FightMusic.cs",
         "EndsAtLoop = FightMusicRules.BossRushCandidates(picks, randomPool, onDisc).Count > 1;", "EndsAtLoop = true;"),
        ("hps-pass-end", BOSS_SUITE, "Common/UI/Css/HpsStream.cs", "else if (loop && LoopBlock >= 0)", "else if (LoopBlock >= 0)"),
        ("squeeze-refuse", BOSS_SUITE, "Common/UI/Css/CssMenuLabel.cs", "float k = (float)(width - 2 * SqueezeMargin) / span;", "float k = 0f;"),
        ("squeeze-none", BOSS_SUITE, "Common/UI/Css/CssMenuLabel.cs",
         "float a = centre + (u - dstW * 0.5f) / k, b = centre + (u + 1 - dstW * 0.5f) / k;", "float a = centre + (u - dstW * 0.5f), b = centre + (u + 1 - dstW * 0.5f);"),
        ("scroll-max", BOSS_SUITE, "Common/BossRush/BossRushMenu.cs", "public int MaxRowTop => Math.Max(0, Rows - VisibleGridRows);", "public int MaxRowTop => 0;"),
        ("scroll-follow", BOSS_SUITE, "Common/BossRush/BossRushMenu.cs", "RowTop = row - VisibleGridRows + 1;", "RowTop = RowTop;"),
        ("scroll-visible", BOSS_SUITE, "Common/BossRush/BossRushMenu.cs", "if (OnCell && !CellVisible(Cursor))", "if (false)"),
        ("scroll-wheel", BOSS_SUITE, "Common/BossRush/BossRushMenu.cs", "ScrollView(-input.Wheel);", "ScrollView(0);"),
        ("scroll-drag", BOSS_SUITE, "Common/BossRush/BossRushMenu.cs", "ScrollToPointer(input.PointerY);", "{ }"),
        ("scroll-short-row", BOSS_SUITE, "Common/BossRush/BossRushMenu.cs", "else if (row < Rows - 1) Cursor = n - 1;", ""),
        ("scroll-draw-all", BOSS_SUITE, "Common/BossRush/BossRushMenuPainter.cs", "for (int i = firstCell; i < endCell; i++)", "for (int i = 0; i < sec.Stages.Count; i++)"),
        ("tabs-wrap", BOSS_SUITE, "Common/BossRush/BossRushMenu.cs",
         "public int TabAfter(int delta) => Sections.Count == 0 ? 0 : ((SectionIndex + delta) % Sections.Count + Sections.Count) % Sections.Count;",
         "public int TabAfter(int delta) => Sections.Count == 0 ? 0 : Math.Clamp(SectionIndex + delta, 0, Sections.Count - 1);"),
        ("tabs-top", BOSS_SUITE, "Common/BossRush/BossRushMenu.cs", "\t\t\tRowTop = 0;\n\t\t\tOnBars = false;\n\t\t\tCursor = 0;", "\t\t\tOnBars = false;\n\t\t\tCursor = 0;"),
        ("tabs-hint", BOSS_SUITE, "Common/BossRush/BossRushMenu.cs", "ControllerHint = input.Controller;", "ControllerHint = false;"),
        ("tabs-hint-draw", BOSS_SUITE, "Common/BossRush/BossRushMenuPainter.cs",
         'string left = $"{m.TabKey(-1)} < {m.TabTitle(-1)}"', 'string left = $"< {m.TabTitle(-1)}"'),
        ("tabs-session-edge", BOSS_SUITE, "Common/UI/Css/CssMenu.cs",
         "bool tabPrev = input.TabPrev && !_prevTabPrev, tabNext = input.TabNext && !_prevTabNext;", "bool tabPrev = input.TabPrev, tabNext = input.TabNext;"),
        ("tabs-device", BOSS_SUITE, "Common/UI/Css/CssMenu.cs", "Controller = _padLast,", "Controller = false,"),
        # br-rounds-results (2026-10-15): each new behaviour must be caught when it is taken away. The boss summoned during Ready (no GO gate),
        # a boss that fled treated as a new round (reset + countdown again), the first boss back to the fixed pause, the fighter's percent /
        # state / stocks not reset (or refilled) between rounds, the boss times lost, the results panel paging only Melee's three pages, and a
        # lost run shown as a winner.
        ("round-go-gate", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "if (input.ReadyRunning && Tick - _phaseSince < CountdownMaxTicks)", "if (false && input.ReadyRunning && Tick - _phaseSince < CountdownMaxTicks)"),
        ("round-retry", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "bool newRound = !_startCountdownStage && _retries == 0;", "bool newRound = !_startCountdownStage;"),
        ("round-first-boss", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "if (!input.ReadyRunning && Tick - _phaseSince < StagePauseTicks)", "if (Tick - _phaseSince < StagePauseTicks)"),
        ("round-record-end", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "won.EndTick = Tick;", "won.EndTick = -1;"),
        ("round-reset-damage", BOSS_SUITE, "Common/Modes/MatchLife.cs", "s.Percent = 0f;", "s.Percent = s.Percent;"),
        ("round-reset-alive", BOSS_SUITE, "Common/Modes/MatchLife.cs", "r.PlayerState = MeleeModesNative.StateAlive;", "r.PlayerState = sm.PlayerState;"),
        ("round-reset-stocks", BOSS_SUITE, "Common/Modes/MatchLife.cs", "r.StocksLeft = Math.Clamp(Math.Max(1, sm.StocksLeft), 1, 99);", "r.StocksLeft = 99;"),
        ("results-pages", BOSS_SUITE, "Common/UI/Results/ResultsFlow.cs", "if (Page[i] < PageCount - 1)", "if (Page[i] < Pages - 1)"),
        ("results-lost-draw", BOSS_SUITE, "Common/UI/Results/ResultsFlow.cs", "Draw = !bossRush.Won;", "Draw = false;"),
        ("damage-kill", BOSS_SUITE, "Common/BossRush/DamageLedger.cs", "Total += rest;", "Total += 0;"),
        ("damage-regen", BOSS_SUITE, "Common/BossRush/DamageLedger.cs", "if (_seen.TryGetValue(key, out int last) && life < last)", "if (_seen.TryGetValue(key, out int last) && life != last)"),
        # br-rounds-results round 2 (2026-10-15 23:00): the detection of a dead / vanished boss and the "next round" key. A core that changes shape
        # stops being a core (the Borean Strider log), a transformed core counted by its new type, a vanished core with almost no life treated
        # as a flight (and its boundary), a boss that vanishes for good failing the whole run, a skip counted as a win / allowed after the win /
        # not clearing the first stage's start-countdown flag / taken twice, the key reading the keyboard when removed / working in the results,
        # the summary not listing skipped rounds, and a CPU panel paging past the flow's page count.
        ("core-shape", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "else if (t.WasCore)", "else if (false)"),
        ("core-types", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "killedTypes.Add(t.CoreType != 0 ? t.CoreType : t.Type);", "killedTypes.Add(t.Type);"),
        ("gone-dead", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "if (t.Role == NpcRole.Core && t.LastLifeMax > 0 && (long)t.LastLife * 100 <= (long)t.LastLifeMax * GoneCountsAsKilledPercent)",
         "if (false && t.Role == NpcRole.Core && t.LastLifeMax > 0 && (long)t.LastLife * 100 <= (long)t.LastLifeMax * GoneCountsAsKilledPercent)"),
        ("gone-dead-edge", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "(long)t.LastLife * 100 <= (long)t.LastLifeMax * GoneCountsAsKilledPercent", "(long)t.LastLife * 100 < (long)t.LastLifeMax * GoneCountsAsKilledPercent"),
        ("vanish-fails-run", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", 'EndStageWithoutWin(StageEnd.Vanished, $"{stage.Name} vanished {_retries} times");', 'End(RunOutcome.Failed, "keeps fleeing");'),
        ("skip-credit", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "rec.Result = result;", "rec.Result = StageEnd.Won;"),
        ("skip-resolved", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "Phase == DirectorPhase.Summoning || Phase == DirectorPhase.Active;", "Phase == DirectorPhase.Summoning || Phase == DirectorPhase.Active || Phase == DirectorPhase.Resolved;"),
        ("skip-startstage", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "_restartSameStage = false;\n\t\t\t_startCountdownStage = false;\n\t\t\tPhase = DirectorPhase.Next;", "_restartSameStage = false;\n\t\t\tPhase = DirectorPhase.Next;"),
        ("skip-pending", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "public bool CanSkip => !_skipPending && !_cancelPending && SkipAllowed;", "public bool CanSkip => !_cancelPending && SkipAllowed;"),
        ("key-removed", BOSS_SUITE, "Common/BossRush/NextRoundKey.cs", "if (state != KeyAssignment.NeverAssigned)", "if (false)"),
        ("key-results", BOSS_SUITE, "Common/BossRush/NextRoundKey.cs", "&& !resultsActive ", ""),
        ("skip-summary", BOSS_SUITE, "Common/UI/Results/BossRushSummary.cs", "if (Skipped > 0 || Gone > 0)", "if (false)"),
        ("cpu-page", BOSS_SUITE, "Common/UI/Results/ResultsFlow.cs", "Page[i] = Math.Min(PageCount - 1, 1);", "Page[i] = 1;"),
        # br-rounds-results round 3 (Grok review of round 2): a respawn timer that runs while a new round is coming (a retry must keep its
        # timer; the last boss has no round after it; the pause of every stage after the first does), a Stamina player with no life left that a
        # round's creation would bring back, a Boss Rush human with lives left that it would leave out, and the role of a core that changed shape.
        ("round-coming-retry", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "return !_restartSameStage && StageIndex + 1 < Stages.Count;", "return StageIndex + 1 < Stages.Count;"),
        ("round-coming-prepare", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "return !_startCountdownStage && _retries == 0;", "return !_startCountdownStage;"),
        ("round-coming-last", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "return StageIndex + 1 < Stages.Count;", "return true;"),
        ("stamina-out-round", BOSS_SUITE, "Common/Engine/CpuDummyRules.cs", "=> !world && !freshMatch && outSeen && anchorStamina && !bossRushHumanWithLives;", "=> !world && !freshMatch && outSeen && anchorStamina && !bossRushHumanWithLives && !roundCreation;"),
        ("stamina-out-lives", BOSS_SUITE, "Common/Engine/CpuDummyRules.cs", "=> !world && !freshMatch && outSeen && anchorStamina && !bossRushHumanWithLives;", "=> !world && !freshMatch && outSeen && anchorStamina;"),
        ("role-of-key", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "=> _tracked.TryGetValue(key, out Tracked t) ? t.Role :", "=> _tracked.TryGetValue(key, out Tracked t) && false ? t.Role :"),
        # big-battlefield (2026-10-16): each new rule must catch its absence. The platforms' ends grabbable again (the engine's generic platform),
        # the platforms built as the deck's block, the record without its platforms (never built nor written back), the journal dropping them,
        # the engine points not replaced, Final Destination's box for Big Battlefield's check, FD's camera for the extended floor, the platform
        # rows rounded up, P1..P4 not on the dump's first four; the stage select stuck on its first stage, its preview drawing FD's box.
        ("bbf-ledges", "bigbf", "Common/Engine/TileCollision.cs", "bool right = f.Plat ? f.Next < 0 && !f.NoLedge", "bool right = f.Plat ? f.Next < 0"),
        ("bbf-platform-tile", "bigbf", "Common/Terrasmash/FinalDestinationBuild.cs", "if (record.IsPlatformTile(x, y))", "if (false)"),
        ("bbf-record", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs", "yield return (AnchorX + dx, AnchorY + PlatformTiles[p + 2]);", "yield break;"),
        ("bbf-journal", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs", "r.PlatformTiles = (int[])platforms.Clone();", "r.PlatformTiles = Array.Empty<int>();"),
        ("bbf-points", "bigbf", "Common/Modes/StageFile.cs", "if (pts == null || with == null || with.Count == 0)", "if (true)"),
        ("bbf-box", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs", "var box = createFd ? BlastBox(ax, ay, shape) : BlastBox(ax, ay);", "var box = BlastBox(ax, ay);"),
        ("bbf-floor-camera", "bigbf", "Common/BossRush/ArenaFloor.cs", "var cam = stage?.CameraUnits ??", "var cam = ((FinalDestinationShape)null)?.CameraUnits ??"),
        ("bbf-rows", "bigbf", "Common/Terrasmash/FinalDestinationShape.cs", "int dy = -(int)MathF.Round(y / upt, MidpointRounding.AwayFromZero);", "int dy = -(int)MathF.Ceiling(y / upt);"),
        ("bbf-spawn-order", "bigbf", "Common/Terrasmash/FinalDestinationShape.cs", "BigBattlefieldPortSpawn = { 0, 1, 2, 3 };", "BigBattlefieldPortSpawn = { 6, 7, 4, 5 };"),
        ("bbf-cycle", "stage", "Common/Terrasmash/StageSelectSession.cs", "StageIndex++;", "CreateFd = false;"),
        ("bbf-preview", "stage", "Common/Terrasmash/StageSelectSession.cs", "var bb = FinalDestinationPlacement.BlastBox(ax, ay, stage);", "var bb = FinalDestinationPlacement.BlastBox(ax, ay);"),
        # g28-arena-spawn-revert: the spawn recorded before the arena must come back when it is removed. spawn-forget records nothing,
        # spawn-keep-arena gives the anchor back, spawn-journal-drop loses the bed on the next load, spawn-no-move never moves a player
        # still standing on the removed arena, spawn-match forbids the stage spawn while the arena stands. Each must FAIL bigbf.
        ("spawn-forget", "bigbf", "Common/Terrasmash/FinalDestinationBuild.cs",
         "record.RememberReturn(prior);", "record.RememberReturn(default);"),
        ("spawn-keep-arena", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "return ArenaSpawnRestore.AfterRemoval(recorded);", "return new ArenaReturnSpawn(true, false, AnchorX, AnchorY);"),
        ("spawn-journal-drop", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "r.SpawnKind = ski;", "r.SpawnKind = 0;"),
        ("spawn-no-move", "bigbf", "Common/Terrasmash/FinalDestinationBuild.cs",
         "bool move = spawn.Known && feetInsideArena;", "bool move = false;"),
        ("spawn-match", "bigbf", "Common/Terrasmash/FinalDestinationBuild.cs",
         "public static bool MatchMayUseStageSpawn(bool arenaStands) => arenaStands;",
         "public static bool MatchMayUseStageSpawn(bool arenaStands) => false;"),
        # g65: Melee's height above the ground. feet = the old +1 lift, inside = the point stays buried, ignore-ground = the
        # anchor's absolute Y even when the column's floor is a hill. Each must fail spawnheight.
        ("g65-feet", "spawnheight", "Common/Terrasmash/SpawnHeight.cs",
         "return groundUnits + clearanceUnits;",
         "return groundUnits + 1f;"),
        ("g65-inside", "spawnheight", "Common/Terrasmash/SpawnHeight.cs",
         "if (!Inside(blocks, y))\n\t\t\t\t\treturn y < floorY ? floorY : y;",
         "return y;"),
        ("g65-ignore-ground", "spawnheight", "Common/Terrasmash/SpawnHeight.cs",
         "if (built || world == null)",
         "if (true)"),
        # g65b: the stock KO's body is the camera top. Dropping the column rise leaves it at 114 inside a tall floor.
        ("g65b-stock-column", "spawnheight", "Common/Terrasmash/SpawnHeight.cs",
         "if (rise <= 0f)\n\t\t\t\treturn;",
         "if (true)\n\t\t\t\treturn;"),
        # g65c: a column through the top blast must not publish that point. Dropping the cap must fail.
        ("g65c-blast-cap", "spawnheight", "Common/Terrasmash/SpawnHeight.cs",
         "if (y[i] > cap) y[i] = cap;",
         "if (false) y[i] = cap;"),
        # boss-hits-debuffs-team (2026-10-16): each new rule must catch its old behaviour. Streams / beams: back in the 120-frame window (the
        # Twins' fire once per 2 s), spending the tick's losers (a ball swallowed by a flame), no cadence (a flame every step), not refused by
        # the shield window. Boss burns: none on bosses (the old exclusion), stacked time, a heal when the flat damage is taken back, none on an
        # immune boss. Boss Rush teams: the two-teams gate and the "Red team wins" referee back, the screen's team default off, the plan's
        # own teams overwritten on the way back from the stage select.
        ("streams-window", "streams", "Common/Combat/HitBridgeLogic.cs",
         "private bool SharesWindow(in HitSourceId id) => !id.Continuous && (NpcSource(id) || (ProtectsAllSources && id.Kind == HitBridgeLogic.KindEnvironment && id.Index != 1));",
         "private bool SharesWindow(in HitSourceId id) => NpcSource(id) || (ProtectsAllSources && id.Kind == HitBridgeLogic.KindEnvironment && id.Index != 1);"),
        ("streams-losers", "streams", "Common/Combat/HitBridgeLogic.cs", "if (w.Src.Continuous || _cands[i].Src.Continuous)\n\t\t\t\t\tcontinue;\n", ""),
        ("streams-cadence", "streams", "Common/Combat/HitBridgeLogic.cs", "_contFrames = ContinuousRehitFrames;", "_contFrames = 0;"),
        ("streams-shield", "streams", "Common/Combat/HitBridgeLogic.cs", "(SharesWindow(id) || id.Continuous || (hit.Flags", "(SharesWindow(id) || (hit.Flags"),
        # g16b: the stream rule is a list, not "penetrate -1 and the hit missed the box". Dropping the vanilla cutoff makes
        # DD2BetsyFireball (686) a stream when lineHit is set. Dropping the beam list makes PhantasmalDeathray a ball.
        ("streams-betsy-ball", "streams", "Common/Combat/HitBridgeLogic.cs",
         "if (type > 0 && type < VanillaProjectileCount)\n\t\t\t\treturn false;\n\t\t\treturn lineHit;",
         "return lineHit;"),
        ("streams-deathray", "streams", "Common/Combat/HitBridgeLogic.cs",
         "if (IsVanillaBeam(type))\n\t\t\t\treturn true;\n",
         ""),
        # g29: CursedFlameHostile (96) is a stream. Dropping the check makes it a ball again (one hit, then the window).
        ("streams-cursed-flame", "streams", "Common/Combat/HitBridgeLogic.cs",
         "\t\t\t// g29: CursedFlameHostile (96), Spazmatism's green fire (aiStyle 8). A lingering flame, not a ball.\n\t\t\tif (type == 96)\n\t\t\t\treturn true;\n",
         ""),
        # g16c: the stand-in's whoAmI must not be the local player's. Putting myPlayer back fails StandIn().
        ("standin-who", "streams", "Common/Combat/HitBridgeLogic.cs",
         "for (int i = n - 1; i >= 0; i--)\n\t\t\t\tif (i != myPlayer)\n\t\t\t\t\treturn i;\n",
         "for (int i = n - 1; i >= 0; i--)\n\t\t\t\treturn myPlayer >= 0 && myPlayer < n ? myPlayer : 0;\n"),
        # g31 hit-header-stamp: the elemental export must stamp the copy. Removing that call leaves magic 0 and Header() fails.
        ("header-stamp", "streams", "Common/Combat/EnemyElementalHits.cs",
         "HitBridgeNative.Stamp(ref copy);",
         ""),
        ("burn-boss-skip", "effects", "Common/Combat/NpcHitEffects.cs", "if (burn >= 0 && NpcDamageProfile.IsBossOrMiniboss(npc))", "if (false)"),
        ("burn-stack", "effects", "Common/Combat/BossBurn.cs", "_left[kind] = Math.Max(_left[kind], ticks);", "_left[kind] += ticks;"),
        ("burn-heal", "effects", "Common/Combat/NpcHitEffects.cs", "npc.lifeRegen = Math.Min(0, npc.lifeRegen + flat);", "npc.lifeRegen += flat;"),
        ("burn-immune", "effects", "Common/Combat/NpcHitEffects.cs", "target.GetGlobalNPC<BossBurnNpc>().Start(burn, FireTicks, human);",
         "if (!target.buffImmune[buff]) target.GetGlobalNPC<BossBurnNpc>().Start(burn, FireTicks, human);"),
        ("css-teams-win", "css", "Common/Terrasmash/TerrasmashModes.cs", "public static bool TeamsCanWin(TerrasmashMode m) => m != TerrasmashMode.BossRush;",
         "public static bool TeamsCanWin(TerrasmashMode m) => true;"),
        ("css-default", "css", "Common/UI/Css/CssSession.cs", "if (Rules == TerrasmashMode.BossRush && !_restored && TeamsAllowed)", "if (false)"),
        ("css-restore", "css", "Common/UI/Css/CssSession.cs", "_restored = true;", ""),
        # g39b: the dummy notice follows CpuAiGate.VersusAi. Putting !CpuSupported back hides it on Boss Rush when the export exists. Terrasmash never reaches this line (g51).
        ("css-cpu-notice", "css", "Common/UI/Css/CssSession.cs",
         "if (next == PortKind.Cpu && !CpuAiGate.VersusAi(Rules, CpuSupported))",
         "if (next == PortKind.Cpu && !CpuSupported)"),
        # g51: Terrasmash must not offer CPU. Putting the select back on makes the Human tab land on CPU again.
        ("nocpu-select", "css", "Common/Terrasmash/TerrasmashModes.cs",
         "public static bool AllowsCpuSelect(TerrasmashMode m) => m != TerrasmashMode.Terrasmash;",
         "public static bool AllowsCpuSelect(TerrasmashMode m) => true;"),
        # g39c: the level bar. Each control puts one rule back and the css suite must fail.
        # wrap: a click increments and wraps, the old LEVEL + box. drag: Melee's (int)(0.8*x+0.5)+1 becomes (int)x+1.
        # down: the step ignores direction and always adds one. notch: every point on the bar is notch 1.
        # grab: the knob's disk never hits. clamp: 0 and 10 pass through. gate: Terrasmash and a DLL without the export
        # still edit the level. human: a human port's plate edits the level.
        ("css-level-wrap", "css", "Common/UI/Css/CssSession.cs",
         "door.CpuLevel = CssGeometry.ClampCpuLevel(level);",
         "door.CpuLevel = door.CpuLevel % 9 + 1;"),
        ("css-level-drag", "css", "Common/UI/Css/CssGeometry.cs",
         "return (int)(0.8f * x + 0.5f) + 1;",
         "return (int)x + 1;"),
        ("css-level-down", "css", "Common/UI/Css/CssGeometry.cs",
         "int step = direction < 0 ? -1 : direction > 0 ? 1 : 0;",
         "int step = 1;"),
        ("css-level-notch", "css", "Common/UI/Css/CssGeometry.cs",
         "return i + 1;",
         "return 1;"),
        ("css-level-grab", "css", "Common/UI/Css/CssGeometry.cs",
         "return dx * dx + dy * dy < CpuSliderGrabRadiusSq;",
         "return false;"),
        ("css-level-clamp", "css", "Common/UI/Css/CssGeometry.cs",
         "level < CpuLevelMin ? CpuLevelMin : level > CpuLevelMax ? CpuLevelMax : level",
         "level"),
        ("css-level-gate", "css", "Common/UI/Css/CssSession.cs",
         "Ports[port].Kind == PortKind.Cpu && CpuAiGate.VersusAi(Rules, CpuSupported)",
         "Ports[port].Kind == PortKind.Cpu"),
        ("css-level-human", "css", "Common/UI/Css/CssSession.cs",
         "Ports[port].Kind == PortKind.Cpu && CpuAiGate.VersusAi(Rules, CpuSupported)",
         "CpuAiGate.VersusAi(Rules, CpuSupported)"),
        # fighter-hpbar (2026-10-15): the rule that keeps Terraria's entity health bar off the Melee fighter leases. healthbar-no-mask puts the
        # old behaviour back (every player shown its own life: the lease gets the bar), healthbar-mask-all an over-wide rule (every player shown
        # the max life: a Terraria player would lose Terraria's bar). Both must FAIL the healthbar suite.
        ("healthbar-no-mask", "healthbar", "Common/Combat/FighterHealthBarRule.cs", "fighter ? lifeMax : life", "life"),
        ("healthbar-mask-all", "healthbar", "Common/Combat/FighterHealthBarRule.cs", "fighter ? lifeMax : life", "lifeMax"),
        # G18 swallowed lock-on. Each line is the rule put back to the old behaviour: a swallowed enemy stays the lock,
        # can be acquired, is never excluded, still draws its ring, still fades onto the swallower, or is not fed as suppressed.
        ("lockon-find", "autoaim/AutoAimTests", "Common/Combat/AutoAimTargeting.cs",
         "&& npcs[i].Alive && !npcs[i].Suppressed) return i;", "&& npcs[i].Alive) return i;"),
        ("lockon-eligible", "autoaim/AutoAimTests", "Common/Combat/AutoAimTargeting.cs",
         "return !n.Suppressed && n.Alive && n.Valid", "return n.Alive && n.Valid"),
        ("lockon-exclude", "autoaim/AutoAimTests", "Common/Combat/AutoAimTargeting.cs",
         "public static bool ExcludedFromLockOn(bool hiddenInside, bool inEgg) => hiddenInside || inEgg;",
         "public static bool ExcludedFromLockOn(bool hiddenInside, bool inEgg) => false;"),
        ("lockon-facts", "autoaim/Glue/Glue", "Common/Combat/AutoAimSystem.cs", ", suppressed: away);", ");"),
        ("lockon-ring", "autoaim/Glue/Glue", "Common/Combat/AutoAimSystem.cs",
         "if (SwallowedAway(n)) return false;", "if (SwallowedAway(n) && n == null) return false;"),
        ("lockon-fade", "autoaim/Glue/Glue", "Common/Combat/AutoAimSystem.cs", "&& !SwallowedAway(Main.npc[old])", ""),
        ("lockon-fade-cut", "autoaim/Glue/Glue", "Common/Combat/AutoAimSystem.cs",
         "if (SwallowedAway(n)) { Gone[g].Fade = 0; continue; }", "if (SwallowedAway(n) && n == null) { Gone[g].Fade = 0; continue; }"),
        # g46: Auto Aim Assist Mode defaults ON. Each control puts one rule back and the glue suite must fail.
        # default-off: a new character and a save that never chose load OFF again.
        # legacy-inverted: the old key's set bits are read as OFF (an old save would be misread).
        # offkey-as-on: the new key's set bits are read as ON (an explicit OFF would come back on).
        # save-inverted: all ON is written and an explicit OFF is omitted, so the next load cannot tell them apart.
        ("autoaim-default-off", "autoaim/Glue/Glue", "Common/Combat/AutoAimAssistPlayer.cs",
         "private const int DefaultOn = 0xF;",
         "private const int DefaultOn = 0;"),
        ("autoaim-legacy-inverted", "autoaim/Glue/Glue", "Common/Combat/AutoAimAssistPlayer.cs",
         "_ports = tag.GetInt(Key) & 0xF;",
         "_ports = (~tag.GetInt(Key)) & 0xF;"),
        ("autoaim-offkey-as-on", "autoaim/Glue/Glue", "Common/Combat/AutoAimAssistPlayer.cs",
         "_ports = (~tag.GetInt(OffKey)) & 0xF;",
         "_ports = tag.GetInt(OffKey) & 0xF;"),
        ("autoaim-save-inverted", "autoaim/Glue/Glue", "Common/Combat/AutoAimAssistPlayer.cs",
         "if (off != 0)",
         "if (off == 0)"),
        # g19: a serial already seen in this inhale is a repeat, even when the earlier one was not accepted (living 9, then
        # that 9 gone, must not heal). The old check only refused a serial already written into accepted, so the second 9 healed.
        # Heal on the catch is Yoshi the fighter (kind 14). Kirby with that hat stays Who == Yoshi (catch 4) and must not heal.
        ("kirby-heal-repeat", "swallow", "Common/Combat/SwallowPolicy.cs",
         " || Contains(serials.Slice(0, i), serial)", ""),
        ("kirby-heal-on-catch", "swallow", "Common/Combat/SwallowPolicy.cs",
         "who == Swallower.Yoshi && fighterKind == SwallowTables.FtYoshi", "who == Swallower.Yoshi"),
        # g20-pillars-x3: a tower's hit is divided by LunarPillarToughness. Dropping the call, or the divisor always returning 1,
        # gives today's hits. Treating every NPC as a tower divides the shield fight and every other boss too.
        ("pillar-toughness-ignored", "damage", "Common/Combat/NpcDamageProfile.cs",
         "/ LunarPillarDivisor(npc.type, cfg.LunarPillarToughness)", ""),
        ("pillar-divisor-one", "damage", "Common/Combat/NpcDamageProfile.cs",
         "LunarPillar(type) && float.IsFinite(toughness) && toughness > 0f ? toughness : 1f", "1f"),
        ("pillar-any-npc", "damage", "Common/Combat/NpcDamageProfile.cs",
         "type == NPCID.LunarTowerSolar || type == NPCID.LunarTowerVortex", "true"),
        # kirby-dk-copy (u09c): Kirby's body while a parts copy lasts is the copy's own model. no-parts = the rule before (the base meshes
        # alone: the five copies end in "no visible mesh"); no-plain = a copy model that cannot be drawn leaves nothing to draw;
        # remember-metal = Stone Kirby's meshes kept as the plain body.
        # no-parts used to delete that if and leave the metal else-if with nothing to attach to (CS8641, the control proved nothing).
        # Visible is never negative, so the parts body is still not chosen and the else-if still compiles.
        ("kbcopy-no-parts", "kbcopy", "Common/Rendering/KirbyCopyModels.cs",
         "if (Visible(partsVis, p.Meshes.Length) > 0) { parts = p; draw |= BodyDraw.Parts; }",
         "if (Visible(partsVis, p.Meshes.Length) < 0) { parts = p; draw |= BodyDraw.Parts; }"),
        ("kbcopy-no-plain", "kbcopy", "Common/Rendering/KirbyCopyModels.cs",
         "if (draw == BodyDraw.None && plain.Restore(slot, body, vis)) draw = BodyDraw.Plain;", ""),
        ("kbcopy-remember-metal", "kbcopy", "Common/Rendering/KirbyCopyModels.cs", "(U(pose, 52) & PoseMetal) == 0)", "true)"),
        # g23: metal body box (restore / cold unhide), Mr. Game & Watch with no _metal file, one throwing slot
        # (the others still draw), the back-off, and the warn key logged once. Each mutant fails the matching checks.
        ("g23-metal-no-restore", "kbcopy", "Common/Rendering/MetalLook.cs",
         "return mem.Restore(slot, body, vis);", "return false;"),
        ("g23-metal-no-unhide", "kbcopy", "Common/Rendering/MetalLook.cs",
         "if (!vis[mi]) { vis[mi] = true; marked++; }", "if (!vis[mi]) { marked++; }"),
        ("g23-gw-no-metal-look", "kbcopy", "Common/Rendering/KirbyCopyModels.cs",
         "PartsSkin(pose, body, p, S, partsVis, true);", "PartsSkin(pose, body, p, S, partsVis);"),
        ("g23-fault-kills-all", "kbcopy", "Common/Rendering/SlotFault.cs",
         "HoldSlot(slot); // this slot only; the others keep drawing",
         "_failed = true; HoldSlot(slot); // this slot only; the others keep drawing"),
        ("g23-fault-no-backoff", "kbcopy", "Common/Rendering/SlotFault.cs",
         "_fault[slot].Until = _frame + wait;", "_fault[slot].Until = _frame;"),
        ("g23-fault-log-every-retry", "kbcopy", "Common/Rendering/SlotFault.cs",
         'WarnOnce("drawfail" + slot + ":" + model,',
         'WarnOnce("drawfail" + slot + ":" + model + ":" + _frame,'),
        # camera-dead-focus: each rule of CameraSubjectPolicy must be caught by the camera suite. subjects-never: nobody is ever taken out (the
        # engine's old behaviour); subjects-no-hold: out the step the KO is read (Melee's death time ignored); subjects-carried-hold: a KO carried
        # into a round's re-creation holds again; subjects-no-last-shot: everybody KO'd takes everybody out (an empty camera);
        # subjects-shot-follows: the subject set stays, but the held interest, eye and fov are not written back, so the fallen bodies keep moving the shot.
        ("subjects-never", "camera", "Common/Camera/CameraSubjectPolicy.cs", "if (!Rules.Enabled || (!standing && Rules.KeepLastShot))", "if (true)"),
        ("subjects-no-hold", "camera", "Common/Camera/CameraSubjectPolicy.cs", "if (_down[i] >= Rules.HoldSteps)", "if (true)"),
        ("subjects-carried-hold", "camera", "Common/Camera/CameraSubjectPolicy.cs", "_down[i] = _sawUp[i] ? 0 : Math.Max(0, Rules.HoldSteps);", "_down[i] = 0;"),
        ("subjects-no-last-shot", "camera", "Common/Camera/CameraSubjectPolicy.cs", "(!standing && Rules.KeepLastShot)", "(false)"),
        ("subjects-shot-follows", "camera", "Common/Camera/CameraSubjectPolicy.cs", "if (HoldingShot && _haveShot)", "if (false)"),
        # g32-respawn-camera-fixes: mode 1 while the camera limit is on, a bounded pending hold, Percent KO owes the same respawn.
        ("g32-mode2", "camera", "Common/Terrasmash/TerrasmashModes.cs",
         "anchorActive || cameraLimitActive ? 1u : 2u", "anchorActive ? 1u : 2u"),
        ("g32-pending-forever", "camera", "Common/Terrasmash/TerrasmashModes.cs",
         "maxHoldFrames <= 0 ? 0 : 180 + maxHoldFrames", "0"),
        ("g32-stamina-only", "camera", "Common/Terrasmash/TerrasmashModes.cs",
         "&& (staminaRules || percentRules)", "&& staminaRules"),
        # g52-terrasmash-bars: the shared frame, the host picture, an inactive crop, and a screen that has not caught up.
        # Each mutant must fail camera-new. HostPictureMode's own expression is left alone (g32-mode2 still matches once).
        ("g52-no-shared-frame", "camera", "Common/Terrasmash/TerrasmashModes.cs",
         "mode == TerrasmashMode.Terrasmash && !anchorActive && sharedCamera",
         "mode == TerrasmashMode.Terrasmash && !anchorActive && sharedCamera && false"),
        ("g52-picture-ignores-frame", "camera", "Common/Terrasmash/TerrasmashModes.cs",
         "HostPictureMode(anchorActive, cameraLimitActive) == 1u || sharedWidescreen ? 1u : 2u",
         "HostPictureMode(anchorActive, cameraLimitActive) == 1u ? 1u : 2u"),
        ("g52-bars-need-active", "camera", "Common/Camera/ViewportContract.cs",
         "HasBars && ((Active && Anchored) || CropToContent)",
         "Active && (Anchored || CropToContent) && HasBars"),
        ("g52-screen-ignored", "camera", "Common/Camera/ViewportContract.cs",
         "return screenContent.X > 0 || screenContent.Y > 0 || screenContent.X + screenContent.Width < screenW || screenContent.Y + screenContent.Height < screenH;",
         "return false;"),
        # g52c: each BarsWanted arm paints on its own when contract bars are off. Killing one must fail camera-new.
        ("g52-shared-frame-arm", "camera", "Common/Camera/ViewportContract.cs",
         "|| sharedFrame ||",
         "|| (sharedFrame && false) ||"),
        ("g52-crop-arm", "camera", "Common/Camera/ViewportContract.cs",
         "(published && cropToContent)",
         "(published && cropToContent && false)"),
        # g39-cpu-arena-port: the export is required, Boss Rush is not "not the world", the stage is not the switch,
        # the missing-export chat stays main's dummy sentence, and Boss Rush still closes CPU ports.
        ("cpu-ai-no-export", "cpuai", "Common/Engine/CpuAiGate.cs",
         "=> exportAvailable && VersusMode(mode);", "=> VersusMode(mode);"),
        ("cpu-ai-world-gate", "cpuai", "Common/Engine/CpuAiGate.cs",
         "mode == TerrasmashMode.Stock || mode == TerrasmashMode.Time || mode == TerrasmashMode.Stamina",
         "TerrasmashModes.Arena(mode) != ArenaKind.World"),
        ("cpu-ai-stage", "cpuai", "Common/Engine/CpuAiGate.cs",
         "&& stage >= 0;", "&& stage == 0;"),
        ("cpu-ai-notice", "cpuai", "Common/Engine/CpuAiGate.cs",
         "until the Melee AI arrives", "until the Melee AI is ready"),
        ("cpu-ai-boss", "cpuai", "Common/Terrasmash/TerrasmashMatchPlan.cs",
         "if (Mode != TerrasmashMode.BossRush) return;", "if (Mode == TerrasmashMode.BossRush) return;"),
        # g51: Terrasmash's plan must close CPU ports, and that closer must not touch arena or Boss Rush plans.
        ("nocpu-plan", "cpuai", "Common/Terrasmash/TerrasmashMatchPlan.cs",
         "if (Mode != TerrasmashMode.Terrasmash) return;", "if (Mode == TerrasmashMode.Terrasmash) return;"),
        # g51: Terrasmash's hand-over must stay empty, including when the engine is off. Dropping the guard restores the dummy sentence.
        ("nocpu-chat", "cpuai", "Common/Engine/CpuAiGate.cs",
         "if (mode == TerrasmashMode.Terrasmash)",
         "if (false)"),
        # g45-heal-tick-mod: 15 onsets, one per frame, one sounding burst per player, silence when main.ssm is missing.
        ("healtick-ten", "healtick", "Common/Audio/HealTickBurst.cs",
         "public const int TicksPerHeal = 15;", "public const int TicksPerHeal = 10;"),
        ("healtick-oneshot", "healtick", "Common/Audio/HealTickBurst.cs",
         "slot.Next = posted + 1;", "slot.Next = TicksPerHeal;"),
        ("healtick-stack", "healtick", "Common/Audio/HealTickBurst.cs",
         "if (Slots[player].Sounding) return false;", "if (false) return false;"),
        ("healtick-shared", "healtick", "Common/Audio/HealTickBurst.cs",
         "if (Slots[player].Sounding) return false;", "if (Slots[0].Sounding) return false;"),
        ("healtick-no-tail", "healtick", "Common/Audio/HealTickBurst.cs",
         "public const int TailFrames = 6;", "public const int TailFrames = 0;"),
        ("healtick-missing", "healtick", "Common/Audio/HealTickBurst.cs",
         "if (!sampleReady) return false;", "if (false) return false;"),
        ("healtick-always-file", "healtick", "Common/Audio/HealTickBurst.cs",
         "return path != null && File.Exists(path);", "return true;"),
        ("healtick-group0", "healtick", "Common/Audio/HealTickBurst.cs",
         "public const int HealTrackBase = 0x5A;", "public const int HealTrackBase = 0;"),
        # g53-deerclops-ice-kb: the spike must be 961, its base must stay 20, its angle must stay 80, and the stamp must
        # not run for every projectile. Each control puts that one piece back and icekb-new must fail.
        ("icekb-no-spike", "icekb", "Common/Combat/DeerclopsIceLaunch.cs",
         "projectileType == IceSpike", "projectileType < 0"),
        ("icekb-zero-bkb", "icekb", "Common/Combat/DeerclopsIceLaunch.cs",
         "request.BaseKb = BaseKb;", "request.BaseKb = 0;"),
        ("icekb-sakurai", "icekb", "Common/Combat/DeerclopsIceLaunch.cs",
         "request.Angle = Angle;", "request.Angle = 361;"),
        ("icekb-rubble", "icekb", "Common/Combat/DeerclopsIceLaunch.cs",
         "if (!IsIceSpike(projectileType))", "if (false)"),
        # g84: FullMeleeKnockbackWithAnchor defaults on. anchorkb still passes the option off explicitly, and
        # on only with a live stock anchor (ordinary NPCs, pillar enemies included, go to Normal).
        # anchor-kb-smash drops that force (the option is a no-op). anchor-kb-promote ignores the option,
        # so a live anchor promotes anyway. Both must fail.
        ("anchor-kb-smash", "anchorkb", "Common/Combat/IncomingKnockbackPolicy.cs",
         "if (normalOverride || smash) return 0;",
         "if (normalOverride) return 0;"),
        ("anchor-kb-promote", "anchorkb", "Common/Combat/SmashKnockbackPolicy.cs",
         "=> optionEnabled && anchorActive && !anchorStamina && appliedRules == AppliedSmash && matchLive;",
         "=> anchorActive && !anchorStamina && appliedRules == AppliedSmash && matchLive;"),
        # g55c: projectile NPCs (Solar Flare, Solar Goop) drop hearts again / a heart in grab range counts as a touch /
        # the shot waits out the 12-frame wind-up it dies inside.
        ("solar-heart", "solar", "Common/Combat/HostileHeartPolicy.cs",
         "&& !projectileNpc && !synthetic;", "&& !synthetic;"),
        ("solar-touch", "solar", "Common/Combat/HostileHeartPolicy.cs",
         "public static bool PickupByTouch(bool bodyTouchesItem) => bodyTouchesItem;",
         "public static bool PickupByTouch(bool bodyTouchesItem) => true;"),
        ("solar-windup", "solar", "Common/Combat/HitBridgeVictims.cs",
         "if (instant && inRange && canStart && (phase == Idle || phase == Startup))",
         "if (false && inRange && canStart && (phase == Idle || phase == Startup))"),
        # g78: a contact shot stays Active while it is in range. Putting the five-frame expiry back means the Burning Sphere
        # (5 px/frame) overlaps only after Recovery, so solar-new's overlap checks must fail.
        ("orb-hold", "solar", "Common/Combat/HitBridgeVictims.cs",
         "if (instant && phase == Active)",
         "if (false && phase == Active)"),
        # g78: straight energy orbs are reflected. Restoring absorb-only fails F1.
        ("orb-reflect", "deflect", "Common/Combat/DeflectPolicy.cs",
         "return Deflect.Reflect | Deflect.Absorb;",
         "return Deflect.Absorb;"),
        # g78: the reflected orb strikes one enemy. Letting the second overlap through fails F4.
        ("orb-twice", "deflect", "Common/Combat/DeflectPolicy.cs",
         "if (spent) return false;",
         "if (false) return false;"),
        # g78: Ancient Light is a contact shot even though it is not in NPCID.Sets.ProjectileNPC.
        ("orb-ancient", "deflect", "Common/Combat/DeflectPolicy.cs",
         "=> projectileNpcSet || type == VanillaDeflectTable.AncientLight;",
         "=> projectileNpcSet;"),
        # g78: a small contact shot is flinchless, the same size rule as a projectile.
        ("orb-flinch", "deflect", "Common/Combat/DeflectPolicy.cs",
         "return float.IsFinite(size) && size > 0f && size <= weakMaxSize;",
         "return false;"),
        # g56: back at the VS list must stay in the menu. Restoring the exit in that early return fails menubuttons.
        ("menu-root-back", "menubuttons", "Common/UI/Css/CssMenu.cs",
         "return; // g56-root: back at the VS list does not close the menus",
         "{ Finished = true; Picked = null; return; } // g56-root removed"),
        # g56: hints name the physical letter. Skipping the face lookup makes Nintendo select read as the GameCube name.
        ("menu-hint-letters", "menubuttons", "Common/Input/MenuButtonHints.cs",
         "if (map.XboxA == gc) return \"A\";",
         "return gc.ToString();"),
        # g56: the Nintendo preset must say so. Calling it Xbox fails the note check.
        ("menu-hint-note", "menubuttons", "Common/Input/MenuButtonHints.cs",
         "if (map.SameAs(ButtonMap.Nintendo)) return NintendoNote;",
         "if (map.SameAs(ButtonMap.Nintendo)) return XboxNote;"),
        # g57: the question, the default, the pause-row target, which pad's Select counts, the hint letter, the stage-select gate, the fight end.
        ("select-question", "selectmenu", "Common/Terrasmash/AnchorFlow.cs",
         "public const string Question = \"Are you sure you want to go back to main menu?\";",
         "public const string Question = \"Are you sure you want to go back to Terrasmash main screen?\";"),
        ("select-default", "selectmenu", "Common/Terrasmash/MainMenuButtonBehavior.cs",
         "public const MainMenuButtonBehavior Default = MainMenuButtonBehavior.MainMenu; // g57-default",
         "public const MainMenuButtonBehavior Default = MainMenuButtonBehavior.FastAnchor; // g57-default"),
        ("select-pause", "selectmenu", "Common/Terrasmash/AnchorFlow.cs",
         "public FlowScreen ScreenToOpen => FlowScreen.ModeMenu; // g57-menu: pause row and Yes open the mode menu",
         "public FlowScreen ScreenToOpen => Origin == AnchorFlowOrigin.StartMenu ? FlowScreen.TerrasmashCharacterScreen : FlowScreen.ModeMenu; // g57-menu"),
        ("select-pad", "selectmenu", "Common/Terrasmash/MainMenuButtonBehavior.cs",
         "localPad >= 0 && padIndex == localPad; // g57-pad",
         "padIndex >= 0; // g57-pad"),
        ("select-hint", "selectmenu", "Common/Input/MenuButtonHints.cs",
         "return \"-\"; // g57-hint",
         "return \"BACK\"; // g57-hint"),
        ("select-block", "selectmenu", "Common/Terrasmash/MainMenuButtonBehavior.cs",
         "modeMenu || characterSelect || stageSelect || results || flowBusy; // g57-block",
         "modeMenu || characterSelect || results || flowBusy; // g57-block"),
        ("select-fight", "selectmenu", "Common/Terrasmash/AnchorFlow.cs",
         "Origin == AnchorFlowOrigin.KeyG || Origin == AnchorFlowOrigin.StartMenu; // g57-fight",
         "Origin == AnchorFlowOrigin.StartMenu; // g57-fight"),
        # g58: Xbox faces are the printed letters, For() returns that map, and the saved layout moves off Engine Config.
        ("layout-xbox-face", "menubuttons", "Common/Input/GamepadMapping.cs",
         "XboxA = GameCubeButton.A, XboxB = GameCubeButton.B, XboxX = GameCubeButton.X, XboxY = GameCubeButton.Y, // g58-xbox",
         "XboxA = GameCubeButton.B, XboxB = GameCubeButton.A, XboxX = GameCubeButton.Y, XboxY = GameCubeButton.X, // g58-xbox"),
        ("layout-for", "menubuttons", "Common/Input/GamepadMapping.cs",
         "ControllerPreset.Xbox => Xbox, // g58-for",
         "ControllerPreset.Xbox => Nintendo, // g58-for"),
        ("layout-move", "config", "Common/Configs/ControlsConfig.cs",
         "(\"EngineConfig\", new[] { nameof(ControllerLayout) }), // g58-move",
         "(\"EngineConfig\", System.Array.Empty<string>()), // g58-move"),
        # g74: a saved Fast anchor must move off Character Select Screen. An empty take leaves Open main menu and config must fail.
        ("anchor-move", "config", "Common/Configs/ControlsConfig.cs",
         "(\"CssConfig\", new[] { nameof(MainMenuButton) }), // g74-move",
         "(\"CssConfig\", System.Array.Empty<string>()), // g74-move"),
        # g58c: song-list descriptions name the physical letter. Putting Melee's A and B back fails menubuttons on Nintendo.
        ("song-hint-letters", "menubuttons", "Common/UI/Css/FightMusic.cs",
         "string select = MenuButtonHints.Select(buttons), back = MenuButtonHints.Back(buttons); // g58c-songs",
         "string select = \"A\", back = \"B\"; // g58c-songs"),
        # g66-arena-liquids: terrain may sit in the ocean band and in liquid; Final Destination and Big Battlefield keep both
        # refusals, and the blast box still has to fit in the world. Each control puts one rule back or takes one away, and bigbf must fail.
        ("terrain-ocean-back", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "if (createFd && (IsOceanColumn(w, box.Left) || IsOceanColumn(w, box.Right)))",
         "if (IsOceanColumn(w, box.Left) || IsOceanColumn(w, box.Right))"),
        ("built-ocean-off", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "if (createFd && (IsOceanColumn(w, box.Left) || IsOceanColumn(w, box.Right)))",
         "if (false && (IsOceanColumn(w, box.Left) || IsOceanColumn(w, box.Right)))"),
        ("terrain-liquid-back", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "private static bool TerrainLiquidRefused() => false;",
         "private static bool TerrainLiquidRefused() => true;"),
        ("terrain-bounds-off", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "if (!InWorld(w, box.Left, box.Top) || !InWorld(w, box.Right, box.Bottom))",
         "if (false && (!InWorld(w, box.Left, box.Top) || !InWorld(w, box.Right, box.Bottom)))"),
        ("built-liquid-off", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "if (createFd && c != CellStuff.Empty)",
         "if (createFd && c != CellStuff.Empty && (c & (CellStuff.Water | CellStuff.Lava)) == 0)"),
        ("built-highlight-ocean", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "if (IsOceanColumn(_world, box.Left) || IsOceanColumn(_world, box.Right))",
         "if (false)"),
        # g59: the boss-fight refusal is drawn on the stage map and is not a chat line. Each control puts one rule back
        # and the stage suite must fail. no-boss / no-moon drop a condition. case stops uppercasing the boss name.
        # chat prints the sentence again. screen drops the map line. allow lets the match start. blink-off never draws,
        # blink-on never hides. orange is the old chat colour. plate clears the backing. tiny shrinks the letters.
        # oneline keeps one line, so the sentence no longer fits at the stage name's size. nofit skips the fit on a long name.
        ("boss-warn-no-boss", "stage", "Common/Modes/MatchEnvironment.cs", "if (IsBossLike(f))", "if (false)"),
        ("boss-warn-no-moon", "stage", "Common/Modes/MatchEnvironment.cs", "if (moonLordCountdown > 0)", "if (false)"),
        ("boss-warn-case", "stage", "Common/Modes/MatchEnvironment.cs", "f.Name.ToUpperInvariant()", "f.Name"),
        ("boss-warn-chat", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "ChatLine(string refusal) => null;", "ChatLine(string refusal) => refusal;"),
        ("boss-warn-screen", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "ScreenLine(string refusal) => string.IsNullOrEmpty(refusal) ? null : refusal;",
         "ScreenLine(string refusal) => null;"),
        ("boss-warn-allow", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "BlocksStart(string refusal) => refusal != null;", "BlocksStart(string refusal) => false;"),
        ("boss-warn-blink-off", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "frame % BlinkPeriodFrames < BlinkOnFrames", "false"),
        ("boss-warn-blink-on", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "frame % BlinkPeriodFrames < BlinkOnFrames", "true"),
        ("boss-warn-orange", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "Ink = new(255, 40, 40);", "Ink = new(255, 170, 120);"),
        ("boss-warn-plate", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "Backing = new(0, 0, 0, 188);", "Backing = new(0, 0, 0, 0);"),
        ("boss-warn-tiny", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "SizeUnits = 1.8f;", "SizeUnits = 0.4f;"),
        ("boss-warn-oneline", "stage", "Common/Terrasmash/StageSelectSession.cs",
         'text.IndexOf(": ", StringComparison.Ordinal)', "-1"),
        ("boss-warn-nofit", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "float fit = FitSize(c, first, wanted, maxW);", "float fit = wanted;"),
        # g63: time of day on the stage select. Each control puts one rule back and the stage suite must fail.
        # stuck never flips. default opens on night. level flips again while the button is held. label keeps saying DAY.
        # no-xbox / no-key drop one of the two buttons. noon / midnight write the wrong hour. no-apply writes nothing.
        # boss offers the choice on Boss Rush and takes it off Stock. no-restore gives back the match clock.
        # nolabel draws the stage name where the time label goes. gap puts the label on top of the name. hint drops the control.
        ("tod-stuck", "stage", "Common/Terrasmash/StageSelectSession.cs", "Day = !Day;", "Day = Day;"),
        ("tod-default-night", "stage", "Common/Terrasmash/StageSelectSession.cs", "public bool Day = true;", "public bool Day = false;"),
        ("tod-level", "stage", "Common/Terrasmash/StageSelectSession.cs", "input.ToggleTime && !_prevTime", "input.ToggleTime"),
        ("tod-label-stuck", "stage", "Common/Terrasmash/StageSelectSession.cs", "day ? DayLabel : NightLabel", "DayLabel"),
        ("tod-no-xbox", "stage", "Common/Terrasmash/StageSelectSession.cs", "keyV || physicalXboxX", "keyV"),
        ("tod-no-key", "stage", "Common/Terrasmash/StageSelectSession.cs", "keyV || physicalXboxX", "physicalXboxX"),
        ("tod-noon", "stage", "Common/Terrasmash/StageSelectSession.cs", "Noon = 27000.0;", "Noon = 1.0;"),
        ("tod-midnight", "stage", "Common/Terrasmash/StageSelectSession.cs", "Midnight = 16200.0;", "Midnight = 1.0;"),
        ("tod-no-apply", "stage", "Common/Terrasmash/StageSelectSession.cs", "if (!stageTimeSet || !Offers(mode))", "if (true)"),
        ("tod-boss", "stage", "Common/Terrasmash/StageSelectSession.cs", "mode != TerrasmashMode.BossRush", "mode == TerrasmashMode.BossRush"),
        ("tod-no-restore", "stage", "Common/Terrasmash/StageSelectSession.cs", "world.End(out restored, out _);", "restored = live;"),
        ("tod-nolabel", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "c.Text(tod, tx, ny, size, nameColor, 0f, true);", "c.Text(name, tx, ny, size, nameColor, 0f, true);"),
        ("tod-gap", "stage", "Common/Terrasmash/StageSelectSession.cs", "GapUnits = 1.2f;", "GapUnits = 0f;"),
        ("tod-hint", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "TimeHint = \"XBOX X / V: DAY / NIGHT\";", "TimeHint = \"ZOOM\";"),
        # g64: right-stick zoom and a one-tile D-pad step, plus the GameCube Back spare (rv-stage-select).
        # noclamp lets the zoom pass 8. invert swaps up and down. dead zooms inside the dead zone.
        # offcenter moves the ring when the zoom changes. tiles steps two tiles. repeat never repeats.
        # edge lets the ring leave the world. fight adds the coarse stick on top of the D-pad.
        # strip lets physical X cancel on GameCube. spare drops the Y that replaced it. hint drops the new line.
        ("zoom-noclamp", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "return Math.Clamp(MathF.Exp(logZ), StageSelectSession.MinZoom, StageSelectSession.MaxZoom);",
         "return Math.Clamp(MathF.Exp(logZ), StageSelectSession.MinZoom, 100f);"),
        ("zoom-invert", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "float sign = a > 0f ? 1f : -1f;", "float sign = a > 0f ? -1f : 1f;"),
        ("zoom-dead", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "if (Math.Abs(a) <= Deadzone)", "if (false)"),
        ("zoom-offcenter", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "ViewTileX = CursorX - (sx - ViewX) / Zoom;", "ViewTileX = CursorX - (sx - ViewX) / Zoom + 40f;"),
        ("nudge-tiles", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "public const float Tiles = 1f;", "public const float Tiles = 2f;"),
        ("nudge-repeat", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "RepeatDelay = 20", "RepeatDelay = 1000"),
        ("nudge-edge", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "World.Width - 0.001f", "World.Width + 80f"),
        ("nudge-fight", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "if (nx != 0) sxv = 0f;", "if (false) sxv = 0f;"),
        ("back-strip", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "sample.Buttons &= ~GamepadButtons.X;", "sample.Buttons &= ~GamepadButtons.None;"),
        ("back-spare", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "if (spare != GamepadButtons.None && raw.Held(spare)) r.Cancel = true;", "if (false) r.Cancel = true;"),
        ("zoom-hint", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "ZoomHint = \"R-Stick: Zoom   D-Pad: 1 tile\";", "ZoomHint = \"ZOOM\";"),
        # g64b: the map picture shares the overlays' tile origin. edge pins the floored texel to the window edge.
        ("map-origin", "stage", "Common/Terrasmash/StageSelectSession.cs",
         "float px = x + (ix - tx0) * sx, py = y + (iy - ty0) * sy;",
         "float px = x + (cx0 - tx0) * sx, py = y + (cy0 - ty0) * sy;"),
        # g76: keyboard fighter controls off must drop the keyboard pad. Returning the keys makes OFF no longer neutral.
        ("g76-gate", "keyboardfighter", "Common/Input/KeyboardFighter.cs",
         "enabled ? keys : new MeleePad(); // g76-gate",
         "keys; // g76-gate"),
        # g77: one frame toggles the anchor once. Calling the fast action twice makes selectmenu fail.
        ("g77-once", "selectmenu", "Common/Terrasmash/AnchorChord.cs",
         "fast(); // g77-once",
         "{ fast(); fast(); } // g77-once"),
        # g72: the watchdog. A 4 ms spike must not stop the engine; a stuck step must; a long overload must;
        # a fresh match must re-enter; a stopped session must refuse the DLL. Each control breaks one of those.
        ("watchdog-old-budget", "watchdog", "Common/Engine/StepWatch.cs",
         "bool stop = stepMs > StuckMs || (Samples >= WindowFrames && OverFrameInWindow >= SustainedOverFrame); // g72-stop",
         "bool stop = stepMs > 4.0; // g72-stop"),
        ("watchdog-no-sustained", "watchdog", "Common/Engine/StepWatch.cs",
         "bool stop = stepMs > StuckMs || (Samples >= WindowFrames && OverFrameInWindow >= SustainedOverFrame); // g72-stop",
         "bool stop = stepMs > StuckMs; // g72-stop"),
        ("watchdog-stuck-ignored", "watchdog", "Common/Engine/StepWatch.cs",
         "bool stop = stepMs > StuckMs || (Samples >= WindowFrames && OverFrameInWindow >= SustainedOverFrame); // g72-stop",
         "bool stop = Samples >= WindowFrames && OverFrameInWindow >= SustainedOverFrame; // g72-stop"),
        ("watchdog-reenter-off", "watchdog", "Common/Engine/StepWatch.cs",
         "return gaveUp && freshMatchPending; // g72-reenter",
         "return false && freshMatchPending; // g72-reenter"),
        ("watchdog-gate-off", "watchdog", "Common/Engine/MeleeCore.cs",
         "if (!CallsOpen) // g72-gate",
         "if (false) // g72-gate"),
        # g72c: a Boss Rush give-up cancels the pending re-entry; a spawn that dies does not ask again.
        ("watchdog-end-keeps-reentry", "watchdog", "Common/Engine/StepWatch.cs",
         "public static bool EndScreenCancelsReentry(bool hasMatchEnd) => hasMatchEnd; // g72c-end",
         "public static bool EndScreenCancelsReentry(bool hasMatchEnd) => false && hasMatchEnd; // g72c-end"),
        ("watchdog-spent-ignored", "watchdog", "Common/Engine/StepWatch.cs",
         "attemptSpent = true; // g72c-spent",
         "attemptSpent = false; // g72c-spent"),
        ("watchdog-referee-loops", "watchdog", "Common/Engine/StepWatch.cs",
         "=> gaveUp && noticeEmpty && !attemptSpent && !endScreenCancelled; // g72c-referee",
         "=> gaveUp && noticeEmpty; // g72c-referee"),
        # g72d: Sudden Death is in flight only while the re-entry stays armed; a session that lives past warmup clears the spent try.
        ("watchdog-sd-flight-ignores-cancel", "watchdog", "Common/Engine/StepWatch.cs",
         "=> creationPending && noticeEmpty && freshMatchPending && !endScreenCancelled; // g72d-sd-flight",
         "=> creationPending && noticeEmpty; // g72d-sd-flight"),
        ("watchdog-lived-keeps-spent", "watchdog", "Common/Engine/StepWatch.cs",
         "attemptSpent = false; // g72d-lived",
         "attemptSpent = true; // g72d-lived"),
        # g79: an explicit saved path must win. Returning the automatic path makes paths-new fail.
        ("g79-explicit", "paths/PathsTests", "Common/Configs/TerrasmashPaths.cs",
         "return configured; // g79-explicit",
         "return automatic; // g79-explicit"),
    ]
    # br-worms-loot: its negative controls live in their own file (br_worms_loot_mutations.py), so a merge of other tasks' lists cannot collide with them
    mutations += __import__("runpy").run_path(str(source / "br_worms_loot_mutations.py"))["mutations"](BOSS_SUITE)
    # g71: stage songs attenuate to the menu song. Each control drops one rule; songloudness must fail.
    # g71b: the premeasure queue, the corrupt-cache rewrite, unload cancel, and the low-priority worker.
    # g71c: unload must join the measure thread. Dropping the join leaves song-loudness alive and songloudness must fail.
    mutations += __import__("runpy").run_path(str(source / "song_loudness_mutations.py"))["mutations"]()
    for name, suite, relative, before, after in mutations:
        original = mod / relative
        code = original.read_text()
        if before not in code:
            raise RuntimeError("Mutation no longer matches: " + name)
        mutant = work / (name + ".mutant.cs")
        mutant.write_text(code.replace(before, after))
        project = (work / (suite + ".csproj")).read_text().replace(original.as_posix(), mutant.as_posix())
        # the Boss Rush suite names its BossRush folder through a property: that file's include is swapped for the mutant
        project = project.replace("$(BossRushDir)/" + original.name, mutant.as_posix()) if relative.startswith("Common/BossRush/") else project
        if mutant.as_posix() not in project:
            raise RuntimeError("Project mutation did not link: " + name)
        # a suite in a subfolder (Boss Rush) keeps its relative files: its mutant project sits next to it and runs from there
        target = (work / suite).parent / (name + ".csproj")
        target.write_text(project)
        jobs.append((name + "-control", target.relative_to(work).with_suffix("").as_posix(), [], 1))
    if args.engine_dll:   # the rule before, against the real engine: it must give up on the five parts copies
        jobs.append(("kbcopy-no-parts-engine-control", "kbcopy-no-parts", ["engine", str(args.engine_dll.resolve()), str(args.files.resolve())], 1))
    if args.only:
        selected = set(args.only)
        unknown = selected - {name for name, *_ in jobs}
        if unknown:
            parser.error("Unknown job(s): " + ", ".join(sorted(unknown)))
        jobs = [job for job in jobs if job[0] in selected]
    failed = False
    for name, project, params, expected in jobs:
        result = subprocess.run(["dotnet", "run", "--project", str(work / (project + ".csproj")),
                                 "-c", "Release", "--", *params], cwd=boss_work if project.startswith("bossrush/") else work,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        (work / (name + ".out")).write_bytes(result.stdout)
        output = result.stdout.decode(errors="replace").strip().splitlines()
        print(name, "exit", result.returncode, "expected", expected, output[-1] if output else "EMPTY")
        failed |= result.returncode != expected or not any("TEST" in line for line in output)
    print("Private results:", work)
    return int(failed)


if __name__ == "__main__":
    raise SystemExit(main())
