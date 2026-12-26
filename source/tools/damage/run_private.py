# SPDX-License-Identifier: GPL-3.0-or-later
"""Run the damage regressions in a private directory; never build in ModSources."""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile


ICON_ANCHOR = "public override void PostAI(NPC npc)"
BOSS_SUITE = "bossrush/run/nested/BossRushV2Tests"
SDL_DLL = Path("C:/Program Files (x86)/Steam/steamapps/common/tModLoader/Libraries/Native/Windows/SDL2.dll")
ICON_DRAW = ("public override void PostDraw(NPC npc, Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)\n"
             "\t\t{\n\t\t\tif (!Active(npc) || NpcDamageProfile.Root(npc) != npc) return;\n%s"
             "\t\t\tvar icon = Terraria.GameContent.TextureAssets.Buff[ModContent.BuffType<Stunned>()].Value;\n"
             "\t\t\tspriteBatch.Draw(icon, npc.Top - screenPos - new Vector2(0f, 18f), null, Color.White,\n"
             "\t\t\t\t0f, icon.Size() * 0.5f, 0.6f, Microsoft.Xna.Framework.Graphics.SpriteEffects.None, 0f);\n\t\t}\n\n\t\t")
ICON_ALWAYS = ICON_DRAW % ""
ICON_FALLBACK = ICON_DRAW % "\t\t\tif (_sleep && NpcSleepFx.Drawn) return;\n"

# Mutation controls that only the checks needing the player's converted files can catch (NeedsData.cs): without
# TERRASMASH_TEST_DATA those checks are skipped, so these jobs are not run and are counted as skipped.
NEEDS_DATA_CONTROLS = {
    "bbf-cycle-control", "boss-warn-nofit-control", "boss-warn-oneline-control", "boss-warn-tiny-control", "cpufocus-css-cycle-control",
    "cpufocus-css-engine-notice-control", "cpufocus-css-hint-control", "cpufocus-css-hint-mode-control", "css-cpu-notice-control",
    "css-level-gate-control", "css-level-grab-control", "css-level-human-control", "css-level-notch-control", "css-level-wrap-control",
    "css-start-cycle-control", "ctl-pic-own-size-control", "directinput-tab-control", "fd-exact-control", "g65b-stock-column-control",
    "g65c-blast-cap-control", "map-origin-control", "nudge-edge-control", "nudge-fight-control", "nudge-repeat-control", "nudge-tiles-control",
    "rescue-players-control", "spawn-edge-control", "stage-clamp-void-control", "stage-clamp-wide-control", "terrain-liquid-back-control",
    "tod-gap-control", "tod-label-stuck-control", "tod-level-control", "tod-nolabel-control", "tod-stuck-control", "tp1-cell-control",
    "tp1-random-control", "tp1-random-empty-control", "zoom-offcenter-control",
    "bossbar-invasion-ignored-control", "bossbar-never-forgotten-control", "bossbar-not-noted-control", "bossbar-panels-not-raised-control",
    "cs-friends-pad-control", "cs-p1-alone-control", "cs-pad-asked-control", "cs-screen-again-control", "cs-sheik-frame-control", "cs-start-friends-control",
    "magsep-not-separated-control", "magsep-old-arrow-control", "magsep-push-order-control",
    "cs-closed-says-control", "cs-cpu-door-control", "cs-free-eight-control", "cs-tab-slot-control", "spawn-gaps-control",
}


def copy_host_methods(code, names):
    """Copy whole methods for compilation with headless host dependencies."""
    methods = []
    for name in names:
        start = re.search(r"^\t\t(?:private|internal) static [\w\[\]]+ " + name + r"\(", code, re.MULTILINE).start()
        end = code.index("\n\t\t}", start) + len("\n\t\t}")
        methods.append(code[start:end])
    return "\n".join(methods)


def hud_host(code):
    methods = copy_host_methods(code, ("Get", "Remove", "ModeFor", "TickEngine", "ReleaseLocal"))
    return ("using Terraria.ModLoader;\nusing MeleeTerraria.Common.Engine;\nusing MeleeTerraria.Common.Modes;\n"
            "using MeleeTerraria.Common.Terrasmash;\nusing MeleeTerraria.Common.BossRush;\n"
            "namespace MeleeTerraria.Common.UI.Hud;\npublic static partial class HudSystem\n{\n" + methods + "\n}\n")


def results_host(code):
    methods = copy_host_methods(code, ("AfterStep", "Observe", "BuildPlayers", "ResultForm", "ReadForm"))
    return ("using Terraria;\nusing MeleeTerraria.Common.Engine;\nusing MeleeTerraria.Common.Modes;\n"
            "using MeleeTerraria.Common.Multiplayer;\nusing MeleeTerraria.Common.Terrasmash;\n"
            "namespace MeleeTerraria.Common.UI.Results;\npublic static partial class ResultsSystem\n{\n" + methods + "\n}\n")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--work", type=Path)
    parser.add_argument("--dll", type=Path)
    parser.add_argument("--old-dll", type=Path)
    parser.add_argument("--old-profile", type=Path)
    parser.add_argument("--old-effects", type=Path)
    parser.add_argument("--old-stage", type=Path)
    parser.add_argument("--files", type=Path)
    parser.add_argument("--engine-dll", type=Path, help="melee_core.dll for the kbcopy engine suite (Kirby swallows the 26 fighters); needs --files")
    parser.add_argument("--sdl-dll", type=Path, default=SDL_DLL, help="game's SDL2.dll for mm-sdl (skips if absent)")
    parser.add_argument("--only", nargs="+", metavar="TEXT",
                        help="run only the jobs whose name contains one of these texts, space or comma separated (e.g. bugfix1022,nativepath)")
    args = parser.parse_args()
    args.only = [w for text in (args.only or []) for w in text.split(",") if w]

    def selected(name):
        return not args.only or any(word in name for word in args.only)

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
    # kirby-stuck: the wiring checks read these sources as text (the hook after the engine step, the release that reads the identity first...)
    ks_args = [(mod / "Common" / "Engine" / "EngineDriver.cs").as_posix(), (mod / "Common" / "Engine" / "EngineDriver.Stuck.cs").as_posix(),
               (mod / "Common" / "Combat" / "NpcGrab.cs").as_posix(), (mod / "Common" / "Combat" / "PhantomPool.cs").as_posix()]
    jobs = [("songvolume-new", "songvolume", [], 0), ("songvolume-control", "songvolume", ["control"], 1),
            ("songloudness-new", "songloudness", [], 0),
            ("damage-new", "damage", [], 0), ("damage-old", "damage", ["old"], 1),
            ("incoming-new", "incoming", [], 0), ("sources-new", "sources", [], 0),
            ("worm-new", "worm", [], 0), ("effects-new", "effects", [], 0), ("effectstarget-new", "effectstarget", [], 0), ("effectstarget-control", "effectstarget", ["control"], 1), ("measure", "measure", [], 0), ("balance-new", "balance", [], 0),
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
            # autoaim-self: the input-transition suite (R21 holds/taps, the aim notices, the no-self-activation rows) runs here too.
            ("autoaim-transitions", "autoaim/Transitions/Transitions", [], 0),
            ("kbcopy-new", "kbcopy", [], 0),
            ("paths-new", "paths/PathsTests", [], 0),
            # anchorfight: who ends the anchor's fight; one team alone (a cooperative party) is not "the last one standing" on its first step.
            ("anchorfight-new", "anchorfight", [], 0),
            # heartsites: the vanilla loot methods MeleeHeartDropSystem edits, read from the INSTALLED tModLoader.dll (a monthly update that
            # changes them must fail here, not turn the hearts off in a game).
            ("heartsites-new", "heartsites", [], 0),
            ("keydefaults-new", "keydefaults/KeyDefaultTests", [key_common], 0),
            ("keydefaults-control", "keydefaults/KeyDefaultTests", [key_common, "control"], 1),
            # g70: gameplay chatter stays out of Main.NewText. "control" splices a KO line and a Boss Rush
            # "is down" Say back into the scanned text; quietchat-new must pass and that splice must fail.
            ("quietchat-new", "quietchat", [key_common], 0),
            ("quietchat-control", "quietchat", [key_common, "control"], 1),
            ("menubuttons-new", "menubuttons", [], 0),
            # button-icons: Kenney's Input Prompts Pixel (CC0) tile map, the family of a controller, the tokenizer over the hint lines, the layout and its fallbacks.
            ("buttonicons-new", "buttonicons", [str(mod / "Assets" / "UI" / "InputPrompts" / "tilemap_packed.png")], 0),
            ("selectmenu-new", "selectmenu", [], 0),
            ("pausemenu-new", "pausemenu", [], 0),   # pause-menu: the Terrasmash pause menu, its pages, the boss picker alone, the boss fight here
            ("watchdog-new", "watchdog", [], 0),
            # kirby-stuck (2026-10-23): the phantom pool's bookkeeping (a park's answer, the parked-and-held invariant, the release line) and the
            # stuck-fighter detector with the tiles around the feet; the native bench is native-patch/harness/KirbyStuckTest (needs the DLL).
            ("kirbystuck-new", "kirbystuck", ks_args, 0),
            # kirby-stuck round 2 (2026-10-23): the terrain squeeze. The hole rescue's rules, the hole queries on the real TileCollision.Build output, and the
            # wiring (the driver sources are embedded in the test exe as text, so the mutation controls can change them). Native bench: mode holes / terrain --rescue 1.
            ("holerescue-new", "holerescue", [], 0)]
    # Boss Rush's private harness must link this integration, not the original task worktree.
    boss_source = source.parent / "bossrush"
    boss_work = work / "bossrush" / "run" / "nested"
    boss_work.mkdir(parents=True, exist_ok=True)
    # its project names the Boss Rush sources by an absolute default (the task worktree it was written in): any such root becomes this mod
    old_root = re.compile(r"(?:[A-Za-z]:/[^<>\"'\r\n]*?/source|__BOSSRUSH_SOURCE__)(?=/Common/|/build\.txt|/tools/damage/)")
    for file in boss_source.iterdir():
        if file.suffix in (".cs", ".csproj"):
            (boss_work / file.name).write_text(old_root.sub(lambda m: mod.as_posix(), file.read_text()))
    # the Terrasmash root is the first ancestor holding product-builds (main checkout: product/source; worktrees: product-wt/<task>/source)
    root = next((d for d in mod.parents if (d / "product-builds").is_dir()), mod.parents[2])
    fixture = root / "product-builds" / "ans-bossrush" / "r5-bossrush" / "calamity" / "calamity_bosses.txt"
    # a private fixture (game data, never in the repo): required only when a Boss Rush job is run (checked after --only; Kimi 9)
    boss_fixture_ok = fixture.is_file()
    if boss_fixture_ok:
        (work / "bossrush" / "calamity").mkdir(parents=True, exist_ok=True)
        shutil.copy2(fixture, work / "bossrush" / "calamity" / fixture.name)
    jobs.append(("bossrush-new", BOSS_SUITE, [], 0))
    jobs.append(("bigbf-new", "bigbf", [], 0))   # big-battlefield: the stage, its tiles, its collision, its points, its floor
    jobs.append(("tdt-new", "tdt", [], 0))   # g38-debug-teaser-tools: blast zones; g54: the flying sword is centred, not stood on a tile
    jobs.append(("spawnheight-new", "spawnheight", [], 0))   # g65: FD/BBF points, terrain = ground + Melee height, never inside a solid
    # fix-holes: 1-tile hole bridges. The suite links TileCollision; rewrite Common the same way as autotest.
    hole_src = source.parent / "holebridge"
    hole_work = work / "holebridge"
    shutil.copytree(hole_src, hole_work, dirs_exist_ok=True, ignore=shutil.ignore_patterns("bin", "obj", "__pycache__"))
    for file in hole_work.rglob("*.csproj"):
        text = file.read_text()
        text = text.replace("../../Common/", mod.as_posix() + "/Common/")
        file.write_text(text)
    hole_args = [(mod / "tools" / "fire" / "fixtures" / "mesh_install_events.txt").as_posix(),
                 (mod / "Common" / "Engine" / "EngineSession.cs").as_posix(), (mod / "Common" / "Engine" / "EngineDriver.cs").as_posix()]
    jobs.append(("holebridge-new", "holebridge/holebridge", hole_args, 0))
    # fix-1225-e: a Boss Rush fighter comes back after a blast zone took its one stamina stock, and a player with no life left still
    # regains lives. With --engine-dll the real engine too; "before" (mtb_respawn_percent only, the old way) must fail.
    jobs.append(("stockreturn-new", "stockreturn", [], 0))
    if args.engine_dll:
        engine_args = ["engine", str(args.engine_dll.resolve()), str(args.files.resolve())]
        jobs.append(("stockreturn-engine", "stockreturn", engine_args, 0))
        jobs.append(("stockreturn-engine-before-control", "stockreturn", engine_args + ["before"], 1))
    # fix-1225-x: with P1 out of lives and a partner standing, the run's bosses, and nobody else, see Terraria's local player on that partner's feet.
    jobs.append(("standin-new", "standin", [], 0))
    # fix-1225-x: a run that is lost or left takes its bosses' projectiles with it, and only those.
    jobs.append(("runshots-new", "runshots", [], 0))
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
        ("cpu-owner", "damage", "Common/Combat/InteractionPolicy.cs", "e.Owners = s;", "e.Owners |= s;"),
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
        # astra-b1: the "next round" key with every fighter down ends the run as won
        ("round-skip-down", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "if (_skipPending && !_allDown)", "if (_skipPending)"),
        # astra-r2: a skip that waited goes on to the next round / a tick without a reading answers it
        ("round-skip-carried", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "_skipPending = false; // skip-own-round", "// skip-own-round"),
        ("round-skip-unknown", BOSS_SUITE, "Common/BossRush/EncounterDirector.cs", "if (input.PlayersKnown) // skip-known", "// skip-known"),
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
        # user 2026-12-26: the attacks of the Terrarian start and respect the enemies' recovery and shield windows; CPUs shield them.
        ("terrarian-window", "terrarian-pvp", "Common/Combat/HitBridgeLogic.cs", " or HitBridgeLogic.KindTerrarian;", ";"),
        ("terrarian-shield-window", "terrarian-pvp", "Common/Combat/HitBridgeLogic.cs", "if (f == Fate.ShieldHit)", "if (f == Fate.ShieldHit && _inSrc.Kind != HitBridgeLogic.KindTerrarian)"),
        ("terrarian-cpu-shield", "terrarian-pvp", "Common/Engine/TerrarianCpuRules.cs", "=> threat && !air && shield >", "=> threat && shield >"),
        ("terrarian-broken-holder", "terrarian-pvp", "Common/Combat/TerrarianPvpPolicy.cs", ">= 205 and <= 211 or ", ""),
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
         "if (next == PortKind.Cpu && !CpuHasBrain)",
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
         "Ports[port].Kind == PortKind.Cpu && CpuHasBrain",
         "Ports[port].Kind == PortKind.Cpu"),
        ("css-level-human", "css", "Common/UI/Css/CssSession.cs",
         "Ports[port].Kind == PortKind.Cpu && CpuHasBrain",
         "CpuHasBrain"),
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
        # autoaim-self (user 2026-10-22: Auto Aim turned itself on without D-pad down). Each control puts one old path back and must fail.
        # sync-arms: the per-update restore of the saved mode arms the marker again (a world entry with the mode ON marks by itself).
        # reset-rearms: a lock reset (KO, respawn/resync, new fighter or session, closed world) turns a Down OFF back ON in the mode.
        # reset-drops-on: a lock reset forgets an ON marker too (it would go OFF on every KO or resync).
        # forget-keeps: a new world keeps the player's switch ON (the last world's aim arms by itself).
        # tap-keeps-armed: the old "never an invisible OFF": a tap on a searching marker re-arms it instead of switching it off.
        ("autoaimself-sync-arms", "autoaim/AutoAimTests", "Common/Combat/AutoAimTargeting.cs",
         "if (on) { if (byHold) _wanted = true; }", "if (on) { _wanted = true; }"),
        ("autoaimself-sync-arms-world", "autoaim/Transitions/Transitions", "Common/Combat/AutoAimTargeting.cs",
         "if (on) { if (byHold) _wanted = true; }", "if (on) { _wanted = true; }"),
        ("autoaimself-reset-rearms", "autoaim/AutoAimTests", "Common/Combat/AutoAimTargeting.cs",
         "if (!Assist) _wanted = false;", "_wanted = Assist;"),
        ("autoaimself-reset-rearms-world", "autoaim/Transitions/Transitions", "Common/Combat/AutoAimTargeting.cs",
         "if (!Assist) _wanted = false;", "_wanted = Assist;"),
        ("autoaimself-reset-drops-on", "autoaim/AutoAimTests", "Common/Combat/AutoAimTargeting.cs",
         "if (!Assist) _wanted = false;", "_wanted = false;"),
        ("autoaimself-forget-keeps", "autoaim/AutoAimTests", "Common/Combat/AutoAimTargeting.cs",
         "public void Forget() { Reset(preserveInput: true); _wanted = false; }", "public void Forget() { Reset(preserveInput: true); }"),
        ("autoaimself-tap-keeps-armed", "autoaim/AutoAimTests", "Common/Combat/AutoAimTargeting.cs",
         "if (Assist) { if (Enabled) Release(); else { _wanted = true; Seek(); } }", "if (Assist) { _wanted = true; Seek(); }"),
        # AutoAimSystem. no-notice: the aim's notice is gone. world-keeps: the end of a world forgets nothing. hold-no-arm: the hold entering
        # the mode becomes a mere restore. phantom-pad: the D-pad down of a controller no human fighter reads (a duplicate, spare or
        # drifting pad on a CPU or empty slot) reaches the human ports' toggle.
        ("autoaimself-no-notice", "autoaim/Transitions/Transitions", "Common/Combat/AutoAimSystem.cs",
         "if (world) NoteAim(port, Ports[port].Enabled);", "if (false) NoteAim(port, Ports[port].Enabled);"),
        ("autoaimself-world-keeps", "autoaim/Transitions/Transitions", "Common/Combat/AutoAimSystem.cs",
         "public override void OnWorldUnload() { _failedSession = null; Reset(); ForgetAim(); }",
         "public override void OnWorldUnload() { _failedSession = null; Reset(); }"),
        ("autoaimself-hold-no-arm", "autoaim/Transitions/Transitions", "Common/Combat/AutoAimSystem.cs",
         "Ports[port].SetAssist(assist, byHold: true);", "Ports[port].SetAssist(assist);"),
        # pause: only a long pause (more than 20 whole ticks) cancels the press in progress; a quick pause menu keeps it and the release inside it is a tap on return.
        ("autoaimself-pause-short", "autoaim/Transitions/Transitions", "Common/Combat/AutoAimSystem.cs",
         "if (skippedTicks) // autoaim-self-pause", "if (skippedTicks && _uiTicks - _lastPrepareTicks > 20) // autoaim-self-pause"),
        ("autoaimself-phantom-pad", "autoaim/Transitions/Transitions", "Common/Combat/AutoAimSystem.cs",
         "if (portInput) buttons = AutoAimButtons.Read(sample, cfg.AutoAimToggleButton, cfg.AutoAimLeftButton, cfg.AutoAimRightButton);",
         "if (portInput) { buttons = AutoAimButtons.Read(sample, cfg.AutoAimToggleButton, cfg.AutoAimLeftButton, cfg.AutoAimRightButton);"
         " for (int k = 0; k < 4; k++) if (k != controller && !s.IsHuman(k)) buttons |= AutoAimButtons.Read(MeleeGamepads.Get(k), cfg.AutoAimToggleButton, GamepadButtons.None, GamepadButtons.None); }"),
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
        # anchorfight: without the "at least two teams took part" rule a cooperative party's fight is over at once; counting only the teams
        # still standing would never end a real team fight.
        ("anchorfight-one-team-ends", "anchorfight", "Common/Terrasmash/AnchorFightRules.cs",
         "if (TeamsPresent(slots, teamOfSlot) < 2 ||", "if ("),
        ("anchorfight-teams-standing", "anchorfight", "Common/Terrasmash/AnchorFightRules.cs",
         "if (slots[i].Present) // af-present", "if (slots[i].Present && !slots[i].Out)"),
        # heartsites: another overload accepted, a mana star taken for a heart, a heart left out in silence.
        ("heartsites-any-overload", "heartsites", "Common/Combat/HeartLootSites.cs", "method.FullName != NewItem", 'method.Name != "NewItem"'),
        ("heartsites-wrong-argument", "heartsites", "Common/Combat/HeartLootSites.cs", "i < 5; i++", "i < 4; i++"),
        ("heartsites-stray-heart", "heartsites", "Common/Combat/HeartLootSites.cs", "sites >= known && sites == constants", "sites >= known"),
        ("heartsites-moved-hearts", "heartsites", "Common/Combat/HeartLootSites.cs", "sites >= known && sites == constants", "sites > 0 && sites == constants"),
        ("heartsites-used-index", "heartsites", "Common/Combat/HeartLootSites.cs", "call.Next?.OpCode != OpCodes.Pop", "false"),
        # g32-respawn-camera-fixes: mode 1 while the camera limit is on, a bounded pending hold, Percent KO owes the same respawn.
        ("g32-mode2", "camera", "Common/Terrasmash/TerrasmashModes.cs",
         "anchorActive || cameraLimitActive ? 1u : 2u", "anchorActive ? 1u : 2u"),
        ("g32-pending-forever", "camera", "Common/Terrasmash/TerrasmashModes.cs",
         "maxHoldFrames <= 0 ? 0 : 180 + maxHoldFrames", "0"),
        ("g32-stamina-only", "camera", "Common/Terrasmash/TerrasmashModes.cs",
         "&& (staminaRules || percentRules)", "&& staminaRules"),
        # g38-debug-teaser-tools: each rule of the teaser debug keys must fail when put back.
        ("tdt-default-on", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public const bool BlastZonesOffDefault = false;",
         "public const bool BlastZonesOffDefault = true;"),
        ("tdt-blast-still-kos", "tdt", "Common/Debug/TeaserDebugRules.cs",
         'return side == "bottom" || side == "top" || side == "left" || side == "right" || side == "blast zone";',
         "return false;"),
        ("tdt-percent-suppressed", "tdt", "Common/Debug/TeaserDebugRules.cs",
         'if (side == "percent" || side == "command") return false;',
         'if (side == "percent" || side == "command") return true;'),
        ("tdt-open-blast-small", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public const float OpenBlast = 99999f;",
         "public const float OpenBlast = 1f;"),
        ("tdt-blast-id", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public const int PointBlastTopLeft = 0x97;",
         "public const int PointBlastTopLeft = 0x95;"),
        ("tdt-widen-camera", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "else if (id == PointBlastBottomRight)",
         "else if (id == PointBlastBottomRight || id == 0x95)"),
        ("tdt-widen-while-off", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "if (!blastZonesOff) return;",
         "if (false) return;"),
        ("tdt-meters-per-foot", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public const double MetersPerFoot = 0.3048;",
         "public const double MetersPerFoot = 1.0;"),
        ("tdt-spawn-meters", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public const double SpawnMeters = 20.0;",
         "public const double SpawnMeters = 10.0;"),
        ("tdt-tile-pixels", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public const int TilePixels = 16;",
         "public const int TilePixels = 8;"),
        ("tdt-ground-embedded", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "=> solidAtY(y) && !solidAtY(y - 1);",
         "=> solidAtY(y);"),
        ("tdt-ground-down", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "for (int y = feetTileY; y <= feetTileY + downTiles; y++)",
         "for (int y = feetTileY; y < feetTileY; y++)"),
        ("tdt-ground-up", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "for (int y = feetTileY - 1; y >= feetTileY - upTiles; y--)",
         "for (int y = feetTileY - 1; y > feetTileY; y--)"),
        ("tdt-ground-down-short", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public const int GroundDownTiles = 40;",
         "public const int GroundDownTiles = 5;"),
        ("tdt-ground-up-short", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public const int GroundUpTiles = 20;",
         "public const int GroundUpTiles = 5;"),
        ("tdt-no-ground", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public const int NoGround = int.MinValue;",
         "public const int NoGround = 0;"),
        ("tdt-facing", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "=> spawnedToTheRight ? FaceLeft : FaceRight;",
         "=> spawnedToTheRight ? FaceRight : FaceLeft;"),
        ("tdt-camera-limit", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public static bool SuppressesCameraLimitKo(bool blastZonesOff) => blastZonesOff;",
         "public static bool SuppressesCameraLimitKo(bool blastZonesOff) => false;"),
        # g38b: NPC blast KOs stay suppressed only while the switch is on. => false leaves them killing.
        ("tdt-npc-blast-still-kos", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "public static bool SuppressesNpcBlastKo(bool blastZonesOff) => blastZonesOff;",
         "public static bool SuppressesNpcBlastKo(bool blastZonesOff) => false;"),
        ("tdt-recreate-without-life", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "=> anchorActive && hasSlot0 && engineEnabled;",
         "=> anchorActive && engineEnabled;"),
        ("tdt-feet", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "=> solidTileY * TilePixels - npcHeight;",
         "=> solidTileY * TilePixels;"),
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
         "if (mode == TerrasmashMode.Terrasmash && !terrasmashCpus)",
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
        # g54: the flying sword is centred on the player. Dropping the half-height plants its top on the centre.
        ("tdt-flyer-top", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "=> playerCenterY - npcHeight * 0.5f;",
         "=> playerCenterY;"),
        # g54: centring must not collapse into the ground snap the sword no longer uses.
        ("tdt-flyer-on-tile", "tdt", "Common/Debug/TeaserDebugRules.cs",
         "=> playerCenterY - npcHeight * 0.5f;",
         "=> FeetOnSurfaceY(10, npcHeight);"),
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
        # g75b: the anchor opt-in defaults off, so a pillar enemy's contact stays as configured. Option on and a
        # live stock anchor forces ordinary NPCs to Normal. anchor-kb-smash drops that force (the option is a
        # no-op again). anchor-kb-promote ignores the option, so a live anchor promotes anyway. Both must fail.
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
        ("deflect-duel-damage", "deflect", "Common/Combat/DeflectPolicy.cs", "duel ? projectileDamage :", ""),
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
        # button-icons. Each control puts one rule of PromptText.cs back; buttonicons must fail. tilemap-*: a tile the table points at is not what it says
        # (Xbox A on the B tile; the PlayStation cross loses its second half; the Switch's A and B on one tile). family-*: Sony is not PlayStation, the XInput
        # route reads the GUID, Off draws Xbox. token-*: a word anywhere is a control (a boss called X), a group with no colon, "UP / DOWN" not one picture.
        # layout-*: a line with no picture still gets the layout, a control with no picture stays a control, a centred line is not centred, no gap after a
        # picture, a refused picture leaves a hole.
        ("tilemap-xbox-a", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "Add(PromptFamily.Xbox, PromptKey.PadA, new PromptIcon(4, 0));", "Add(PromptFamily.Xbox, PromptKey.PadA, new PromptIcon(5, 0));"),
        ("tilemap-ps-over", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "new PromptIcon(23, 16, overCol: 24, overRow: 16)", "new PromptIcon(23, 16)"),
        ("tilemap-switch-ab", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "Add(PromptFamily.Switch, PromptKey.PadA, new PromptIcon(14, 0));", "Add(PromptFamily.Switch, PromptKey.PadA, new PromptIcon(13, 0));"),
        ("family-sony", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "if (vendor == VendorSony)", "if (vendor == VendorMicrosoft)"),
        ("family-xinput", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "if (!padConnected || xinputRoute)", "if (!padConnected)"),
        ("family-off", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "case ButtonIconChoice.Off: return PromptFamily.None;", "case ButtonIconChoice.Off: return PromptFamily.Xbox;"),
        ("token-boundary", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "if (i >= 2 && (s[i - 2] == ' ' || s[i - 2] == '.' || s[i - 2] == '>'))", "if (i >= 2)"),
        ("token-colon", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "bool colon = p < s.Length && s[p] == ':';", "bool colon = true;"),
        ("token-collapse", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "Collapse(parts);", ";"),
        ("layout-plain", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "return any ? PromptTokenizer.Merge(parts) : null;", "return PromptTokenizer.Merge(parts);"),
        ("layout-nopicture", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "parts[i] = new PromptPart(parts[i].Text);", ";"),
        ("layout-align", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "float left = x - width * align, top = y - (lineSize - size) * 0.5f, iconH = IconHeight(lineSize, zoom);", "float left = x, top = y - (lineSize - size) * 0.5f, iconH = IconHeight(lineSize, zoom);"),
        ("layout-gap", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "x += w + gap;", "x += w;"),
        ("style-touch", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "if (_seen == _generation && _touched != long.MinValue && now - _touched < 500)", "if (false)"),
        ("layout-iconheight", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "int k = (int)Math.Ceiling(lineSize * IconScale / 16f - 0.1f);", "int k = 1;"),
        ("layout-refused", "buttonicons", "Common/UI/Prompts/PromptText.cs",
         "s.Text(item.Text, left + item.X, top, lineSize, r, g, b, a, outline);   // refused at the last moment: the word, where the picture was", ";"),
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
         "public const MainMenuButtonBehavior Default = MainMenuButtonBehavior.PauseMenu; // g57-default",
         "public const MainMenuButtonBehavior Default = MainMenuButtonBehavior.FastAnchor; // g57-default"),
        ("select-pause", "selectmenu", "Common/Terrasmash/AnchorFlow.cs",
         "public FlowScreen ScreenToOpen => Origin == AnchorFlowOrigin.PauseMenu ? _pauseScreen : FlowScreen.ModeMenu; // g57-menu: pause row and Yes open the mode menu",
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
         "Origin == AnchorFlowOrigin.KeyG || Origin == AnchorFlowOrigin.StartMenu || Origin == AnchorFlowOrigin.PauseMenu; // g57-fight",
         "Origin == AnchorFlowOrigin.StartMenu || Origin == AnchorFlowOrigin.PauseMenu; // g57-fight"),
        # pause-menu: each control puts one old or broken rule back and pausemenu must fail. default: Main menu stays the default.
        # chord: G / a Select tap never open the pause menu. held: what is held at the opening acts. header: the cursor lands on a
        # section title. refused: a refused entry still runs. save: leaving an option page by closing does not save it. screen: the
        # pause menu's character selection opens the mode menu. fight: its screens do not end the fight. picker: the boss picker's B
        # goes to Special Melee. cpu: a CPU joins the boss fight here. grid: a float between two marks jumps a whole step past it.
        ("pause-default", "pausemenu", "Common/Terrasmash/MainMenuButtonBehavior.cs",
         "public const MainMenuButtonBehavior Default = MainMenuButtonBehavior.PauseMenu; // g57-default",
         "public const MainMenuButtonBehavior Default = MainMenuButtonBehavior.MainMenu; // g57-default"),
        ("pause-chord", "pausemenu", "Common/Terrasmash/AnchorChord.cs",
         "follows && !optionFast && !optionPause, follows && optionPause);",
         "follows && !optionFast, false);"),
        ("pause-held", "pausemenu", "Common/Terrasmash/PauseMenu.cs",
         "_prevToggle = true, _prevStart = true;",
         "_prevToggle = false, _prevStart = false;"),
        ("pause-held-repeat", "pausemenu", "Common/Terrasmash/PauseMenu.cs", "int dir = _repUp ? -1 : _repDown ? 1 : 0;", "int dir = input.Up ? -1 : input.Down ? 1 : 0;"),
        ("pause-still-mouse", "pausemenu", "Common/Terrasmash/PauseMenu.cs", "(!input.MouseStill || wheeled)", "true"),
        ("pause-wheel-row", "pausemenu", "Common/Terrasmash/PauseMenu.cs", "(!input.MouseStill || wheeled)", "!input.MouseStill"),
        ("pause-header", "pausemenu", "Common/Terrasmash/PauseMenu.cs",
         "if (!IsHeader(next))",
         "if (true)"),
        ("pause-refused", "pausemenu", "Common/Terrasmash/PauseMenu.cs",
         "if (Refusal(entry) != null)",
         "if (false)"),
        ("pause-save", "pausemenu", "Common/Terrasmash/PauseMenu.cs",
         "PageLeft = Page;   // the host saves that page before anything else happens",
         "// PageLeft not set"),
        ("pause-screen", "pausemenu", "Common/Terrasmash/AnchorFlow.cs",
         "public FlowScreen ScreenToOpen => Origin == AnchorFlowOrigin.PauseMenu ? _pauseScreen : FlowScreen.ModeMenu; // g57-menu: pause row and Yes open the mode menu",
         "public FlowScreen ScreenToOpen => FlowScreen.ModeMenu; // g57-menu"),
        ("pause-fight", "pausemenu", "Common/Terrasmash/AnchorFlow.cs",
         "Origin == AnchorFlowOrigin.KeyG || Origin == AnchorFlowOrigin.StartMenu || Origin == AnchorFlowOrigin.PauseMenu; // g57-fight",
         "Origin == AnchorFlowOrigin.KeyG || Origin == AnchorFlowOrigin.StartMenu; // g57-fight"),
        ("pause-picker", "pausemenu", "Common/UI/Css/CssMenu.cs",
         "else if (BossRush.WentBack && BossOnly)",
         "else if (false)"),
        ("pause-cpu", "pausemenu", "Common/Terrasmash/TerrasmashMatchPlan.cs",
         "p.ExcludeBossRushCpus();",
         ""),
        ("pause-teams", "pausemenu", "Common/Terrasmash/TerrasmashMatchPlan.cs",
         "Teams = from?.Mode != TerrasmashMode.BossRush || from.Teams,",
         "Teams = false,"),
        ("pause-grid", "pausemenu", "Common/Terrasmash/PauseMenu.cs",
         "double from = Math.Abs(marks - nearest) < 1e-4 ? nearest : delta > 0 ? Math.Floor(marks) : Math.Ceiling(marks);",
         "double from = nearest;"),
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
         "string select = MenuButtonHints.AcceptWord(buttons), back = MenuButtonHints.BackWord(buttons); // g58c-songs, menu-ab: the device's words",
         "string select = \"A\", back = \"B\"; // g58c-songs, menu-ab: the device's words"),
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
        # W-r1 (2026-12-25): a built stage stays clear of the ceiling at the top of the world. Without the rule, with the four rows of
        # headroom taken away (the review's proposed rule) or with the highlight forgetting it, bigbf must fail.
        ("built-ceiling-off", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "if (createFd && box.Top < WorldBorder.ArenaTopTiles)", "if (false)"),
        ("built-ceiling-no-headroom", "bigbf", "Common/Engine/WorldBorder.cs",
         "ArenaTopTiles = TopTiles + HeadroomTiles;", "ArenaTopTiles = TopTiles;"),
        ("built-highlight-ceiling", "bigbf", "Common/Terrasmash/FinalDestinationPlacement.cs",
         "if (box.Top < WorldBorder.ArenaTopTiles)\n\t\t\t\t\treturn false;", "if (false)\n\t\t\t\t\treturn false;"),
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
        # astra-m4: a controller with a saved mapping: its own buttons lost, and a joystick only the mapping reads left without back or stage
        ("stage-unmapped", "stage", "Common/Input/GamepadSample.cs", "=> !Physical.Known ? this :", "=> Connected || !Physical.Known ? this :"),
        ("stage-actions", "stage", "Common/Terrasmash/StageSelectSession.cs", "bool actions = raw.ActionMapped && !raw.GameCubeTriggerUnits; // stage-actions", "bool actions = false; // stage-actions"),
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
    # css-start-ready: START needs every human door with a hand to have a fighter, and P1 to be a human with one. Controls in their own file.
    mutations += __import__("runpy").run_path(str(source / "css_start_mutations.py"))["mutations"]()
    # terrarian-p1: the Terrarian in the character screen (P1 only, Terrasmash only), its start's transaction (fake engine) and whose
    # controller is whose. The Common path lets it read a few lines of glue no suite compiles. Controls in their own file.
    jobs.append(("terrarian-css-new", "terrarian-css", [key_common], 0))
    jobs.append(("terrarian-pvp-new", "terrarian-pvp", [], 0))
    # terrarian-stress (2026-12-26): seeded matches of the arbiter, the hold, the immunity and the CPU shield. Controls below.
    jobs.append(("terrarian-stress-new", "terrarian-stress", [], 0))
    mutations += [("tts-" + name, "terrarian-stress", "Common/" + path, before, after) for name, path, before, after in (
        ("body-window", "Combat/HitBridgeLogic.cs", "_protectionFrames = _inProtectionFrames;", "_protectionFrames = _inProtectionFrames / 2;"),
        ("shield-window", "Combat/HitBridgeLogic.cs", "ShieldWindowFrames = 60;", "ShieldWindowFrames = 30;"),
        ("rejected-spent", "Combat/HitBridgeLogic.cs", "&& f != Fate.ShieldHit)", "&& f != Fate.ShieldHit && f != Fate.Intangible)"),
        ("wrap", "Combat/HitBridgeLogic.cs", "unchecked(frame - _protectedFrom) < (uint)_protectionFrames", "frame < (ulong)_protectedFrom + (ulong)_protectionFrames"),
        ("new-life", "Combat/HitBridgeLogic.cs", "_shieldFrames = 0;   // nor", "// nor"),
        ("one-counter", "Combat/HitBridgeVictims.cs", "in g, held,", "in g, false,"),
        ("hold-64", "Combat/TerrarianHold.cs", ">= 64", ">= 96"),
        ("hold-owner", "Combat/TerrarianHold.cs", "Slot != 0 || slot < 1", "slot < 1"),
        ("immunity", "Combat/TerrarianPvpPolicy.cs", "stun + 15", "stun + 5"),
        ("shield-air", "Engine/TerrarianCpuRules.cs", "threat && !air &&", "threat &&"),
        ("shield-spent", "Engine/TerrarianCpuRules.cs", "shield > ShieldReserve + (raised ? 0 : ShieldRefill) &&", "shield > 0 &&"),
        ("shield-refill", "Engine/TerrarianCpuRules.cs", "(raised ? 0 : ShieldRefill)", "0"),
        ("shield-flicker", "Engine/TerrarianCpuRules.cs", "frame / 24 *", "frame / 2 *"),
        ("shield-forever", "Engine/TerrarianCpuRules.cs", "% 12 < Math.Clamp", "% 1 < Math.Clamp"))]
    mutations += __import__("runpy").run_path(str(source / "terrarian_css_mutations.py"))["mutations"]()
    # nintendo-letters (2026-10-23): Nintendo and GameCube controllers keep their own letters whatever Controller layout says, through
    # Steam Input too (PadFaces, MeleeGamepads.Read, ButtonMap.ForLabels). Controls in their own file.
    jobs.append(("padfaces-new", "padfaces", [], 0))
    mutations += __import__("runpy").run_path(str(source / "padfaces_mutations.py"))["mutations"]()
    # bug review 2026-10-22: findings 3 (non-ASCII data folder) and 6 (P2-P4 pads with Direct Controller Input off); its own file
    bugfix_jobs = __import__("runpy").run_path(str(source / "bugfix1022_jobs.py"))
    jobs += bugfix_jobs["jobs"](key_common, args.dll, args.files)
    mutations += bugfix_jobs["mutations"]()
    # integration 2026-10-22: the cheats and the fast anchor work only in Terrasmash mode (user rule); Direct Controller Input is read
    # once per match plan (bug review finding 6, low item); its own file
    integration_jobs = __import__("runpy").run_path(str(source / "integration1022_jobs.py"))
    jobs += integration_jobs["jobs"](key_common)
    mutations += integration_jobs["mutations"]()
    # menu-ab 2026-10-23: accept = the printed A / back = the printed B in every menu, the prompts of the device used last, bigger icons, the boss picker with a
    # controller, Save and exit; its own file
    menuab_jobs = __import__("runpy").run_path(str(source / "menuab_jobs.py"))
    jobs += menuab_jobs["jobs"](key_common)
    mutations += menuab_jobs["mutations"]()
    # menu audio: Melee's menu sounds on the pause menu and the stage select, nothing late in a burst, menu audio sessions; its own file
    menuaudio_jobs = __import__("runpy").run_path(str(source / "menuaudio_jobs.py"))
    jobs += menuaudio_jobs["jobs"]()
    mutations += menuaudio_jobs["mutations"]()
    # menu-ab round 2: per-port last device, family invalidation on LastPad, one key sample per frame, Melee audio stops before Save and Quit.
    menuab2_jobs = __import__("runpy").run_path(str(source / "menuab2_jobs.py"))
    jobs += menuab2_jobs["jobs"](key_common)
    mutations += menuab2_jobs["mutations"]()
    # controllers-screen 2026-10-23: the Controllers screen (slots by device, Nintendo's join order, P1's hand and X, B from P1 only, Steam's echo,
    # the highlight, the setup following the slots, P1-only prompts, the menus' mouse hand); its own file
    controllers_jobs = __import__("runpy").run_path(str(source / "controllers_jobs.py"))
    jobs += controllers_jobs["jobs"](key_common)
    mutations += controllers_jobs["mutations"]()
    # dual reader 2026-10-23 (bug R8-1): XInput and SDL pads in ONE inventory every tick, de-duplicated by facts (SDL's path "XInput#n" is XInput user n), SDL-only
    # entries beside XInput's list playing only from a slot of the Controllers screen; its own file
    dualreader_jobs = __import__("runpy").run_path(str(source / "dualreader_jobs.py"))
    jobs += dualreader_jobs["jobs"](key_common)
    mutations += dualreader_jobs["mutations"]()
    # fix-1225-t (O16-H2, H3, H4, H6): who may join on the select screen, what a cancel puts back, whose Start pauses; its own file
    cssslots_jobs = __import__("runpy").run_path(str(source / "cssslots_jobs.py"))
    jobs += cssslots_jobs["jobs"](key_common)
    mutations += cssslots_jobs["mutations"]()
    # cpu-focus phase A (2026-10-23): CPU ports in Terrasmash with the Experimental option, the per-CPU enemy focus, the CPU projectile aim; its own file
    cpufocus_jobs = __import__("runpy").run_path(str(source / "cpufocus_jobs.py"))
    jobs += cpufocus_jobs["jobs"](key_common, work, mod)
    mutations += cpufocus_jobs["mutations"]()
    # diagnostics 2026-10-23: the "[cursor]" line (double cursor of the Terrarian), the "[holediag]" lines and the Cavities fixtures (holebridge), the
    # controls of the stage / keydefaults / quietchat fixes; its own file
    diag1023_jobs = __import__("runpy").run_path(str(source / "diagnostics1023_jobs.py"))
    jobs += diag1023_jobs["jobs"](key_common)
    mutations += diag1023_jobs["mutations"]()
    # fix-1225-cc: a world saved during a match keeps the real clock, and after a crash whoever enters first keeps their own bed; its own file
    worldsave_jobs = __import__("runpy").run_path(str(source / "worldsave_jobs.py"))
    jobs += worldsave_jobs["jobs"]()
    mutations += worldsave_jobs["mutations"]()
    # fix-holes: each control puts one hole-bridge rule back. The mutant still compiles, prints TEST, and exits 1.
    mutations += [
        ("holebridge-order", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "bool gapBeforeRamps = true; // hb-order",
         "bool gapBeforeRamps = false; // hb-order"),
        ("holebridge-trim", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "bool trimHoleWalls = true; // hb-trim",
         "bool trimHoleWalls = false; // hb-trim"),
        ("holebridge-width", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "int maxTiles = requested; // hb-width",
         "int maxTiles = 2; // hb-width"),
        ("holebridge-defer", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "bool deferGap = true; // hb-defer",
         "bool deferGap = false; // hb-defer"),
        ("holebridge-installed", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "bool fresh = held == null || Array.BinarySearch(held, key) < 0; // hb-installed",
         "bool fresh = true; // hb-installed"),
        ("holebridge-half", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "bool halfTileRims = true; // hb-half",
         "bool halfTileRims = false; // hb-half"),
        ("holebridge-deeper", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "bool deeperThanRims = true; // hb-deeper",
         "bool deeperThanRims = false; // hb-deeper"),
        ("holebridge-both-plat", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "bool bothPlatforms = !solidL && !solidR; // hb-both-plat",
         "bool bothPlatforms = !(solidL && solidR); // hb-both-plat"),
        ("holebridge-join", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "bool joinRims = true; // hb-join",
         "bool joinRims = false; // hb-join"),
        ("holebridge-covered", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "return col >= 0 && row >= 0 && col < w && row < h && IsPlatformShape(grid[col, row]);", "return false;"),
        ("holebridge-slot-silent", "holebridge/holebridge", "Common/Engine/MeshSlot.cs",
         "_log?.Invoke()?.Invoke(value.InstallEvent(_frame?.Invoke() ?? 0));", ";"),
        ("holebridge-slot-dedupe", "holebridge/holebridge", "Common/Engine/MeshSlot.cs",
         "if (old != null && value.Hash != 0 && value.Hash == old.Hash)", "if (false)"),
        ("holebridge-slot-waiting", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "+ (DeferredGaps > 0 ? $\", {DeferredGaps} waiting for a fighter to leave the hole{FormatSpans(DeferredGapSpans)}\" : \"\");", ";"),
        ("holebridge-slot-frame", "holebridge/holebridge", "Common/Engine/TileCollision.cs",
         "public string InstallEvent(uint frame) => $\"[engine] mesh installed: {GapBody()}; f={frame}\";", "public string InstallEvent(uint frame) => $\"[engine] mesh installed: {GapBody()}\";"),
    ]
    # fix-aim-labfire: Smart Cursor wants are saved on the first suppress tick and restored once.
    # Each control drops one rule of that state machine; aimcursor must exit 1.
    jobs.append(("aimcursor-new", "aimcursor", [], 0))
    mutations += [
        ("aim-nosave", "aimcursor", "Common/Systems/SmartCursorRestore.cs",
         "Held = true; // aim-save",
         "Held = false; // aim-save"),
        ("aim-norestore", "aimcursor", "Common/Systems/SmartCursorRestore.cs",
         "return new SmartCursorWants(_mouse, _gamePad); // aim-restore",
         "return null; // aim-restore"),
        ("aim-sticky", "aimcursor", "Common/Systems/SmartCursorRestore.cs",
         "Held = false; // aim-handback",
         "Held = true; // aim-handback"),
    ]
    # cpu-enemies-p1. cpuenemies-new: the pure rules (the permission matrix, the session gate, the confirm mask, the PvE curve). The controls below put one
    # rule back and the suite must fail.
    jobs.append(("cpuenemies-new", "cpuenemies", [], 0))
    mutations += [
        ("cpuenemies-off-hit", "cpuenemies", "Common/Combat/InteractionPolicy.cs",
         "if (Combat && (op == Operation.Strike || op == Operation.Item || op == Operation.Contact || op == Operation.Projectile || op == Operation.Status))",
         "if (true && (op == Operation.Strike || op == Operation.Item || op == Operation.Contact || op == Operation.Projectile || op == Operation.Status))"),
        ("cpuenemies-off-open", "cpuenemies", "Common/Combat/CpuEnemyPolicy.cs",
         "public static bool Open => Captured && Terrasmash;",
         "public static bool Open => true;"),
        ("cpuenemies-terrarian", "cpuenemies", "Common/Combat/InteractionPolicy.cs",
         "if (fighter == Role.Cpu && origin == Origin.Npc && perm.AllowsIncoming(op))",
         "if (fighter == Role.Cpu && perm.AllowsIncoming(op))"),
        ("cpuenemies-target", "cpuenemies", "Common/Combat/InteractionPolicy.cs",
         "if (Target && (op == Operation.Target || op == Operation.Aim))",
         "if (Combat && (op == Operation.Target || op == Operation.Aim))"),
        ("cpuenemies-citizen", "cpuenemies", "Common/Combat/CpuEnemyPolicy.cs",
         "=> friendly || dontTakeDamage || immortal || townNpc || actsLikeTown || townPet || townSlime || townChild;",
         "=> false;"),
        ("cpuenemies-deal-open", "cpuenemies", "Common/Combat/CpuEnemyPolicy.cs",
         "public static bool MayDeal(bool legacyHuman, bool combatStrike) => legacyHuman || combatStrike; // cpu-enemies-deal",
         "public static bool MayDeal(bool legacyHuman, bool combatStrike) => true || combatStrike; // cpu-enemies-deal"),
        ("cpuenemies-body-open", "cpuenemies", "Common/Combat/CpuEnemyPolicy.cs",
         "public static bool BodyMeets(bool human, bool combatContact) => human || combatContact; // cpu-enemies-body",
         "public static bool BodyMeets(bool human, bool combatContact) => true || combatContact; // cpu-enemies-body"),
        ("cpuenemies-grab-shut", "cpuenemies", "Common/Combat/CpuEnemyPolicy.cs",
         "public static bool MayGrab(bool legacyHuman) => legacyHuman; // cpu-enemies-grab",
         "public static bool MayGrab(bool legacyHuman) => false && legacyHuman; // cpu-enemies-grab"),
        ("cpuenemies-detect-open", "cpuenemies", "Common/Combat/CpuEnemyPolicy.cs",
         "public static bool MayDetectCapsule(bool legacyHuman) => legacyHuman; // cpu-enemies-detect",
         "public static bool MayDetectCapsule(bool legacyHuman) => true; // cpu-enemies-detect"),
        ("cpuenemies-confirm-never", "cpuenemies", "Common/Combat/ContactFeedback.cs",
         "if (!combatSlot || ownerSlot <= 0 || ownerSlot >= MaxSlots) // cpu-enemies-confirm",
         "if (true || ownerSlot <= 0 || ownerSlot >= MaxSlots) // cpu-enemies-confirm"),
        ("cpuenemies-mask-human", "cpuenemies", "Common/Combat/ContactFeedback.cs",
         "if (StrikeConfirm == null) // cpu-enemies-mask",
         "if (StrikeConfirm == null || true) // cpu-enemies-mask"),
        ("cpu-enemies-duel-mask", "cpuenemies", "Common/Combat/ContactFeedback.cs", "if (DuelSlot(s, slot))", "if (false)"),
        ("cpuenemies-item-released", "cpuenemies", "Common/Combat/InteractionPolicy.cs",
         "return Allow(Reason.CpuCombat); // cpu-enemies-item",
         "return Reject(Reason.CpuAndNpc); // cpu-enemies-item"),
        ("cpuenemies-gap-off", "cpuenemies", "Common/Combat/InteractionPolicy.cs",
         "return Reject(Reason.CpuAndNpc); // cpu-enemies-gap-off",
         "return Reject(Reason.UnknownOrigin); // cpu-enemies-gap-off"),
        ("cpuenemies-balance", "cpuenemies", "Common/Combat/HumanBalance.cs",
         "return true; // cpu-enemies-balance",
         "return false; // cpu-enemies-balance"),
    ]
    # cpubridge-new: the REAL hit bridge (HitBridge.cs, HitBridgeDummies.cs and what they call) driven through its game entry points with Terraria,
    # the unbuilt mod classes and the engine's exports replaced by recorders. With the option off its journal must equal the base's
    # (fixtures/cpubridge_base_journal.txt, made by cpubridge_golden.py from the commit before the option); with it on, the real code must do what
    # the design says. cpubridge_mutations.py puts one rule or one real effect (a draw, the contact confirm, the curve flag) back, in the real files.
    jobs.append(("cpubridge-new", "cpubridge", [], 0))
    mutations += __import__("runpy").run_path(str(source / "cpubridge_mutations.py"))["mutations"]()
    # fix-1225-z: Nana is a victim of her own (the same bridge; with --engine-dll / --old-dll on the real engine too).
    nanahits_jobs = __import__("runpy").run_path(str(source / "nanahits_jobs.py"))
    jobs += nanahits_jobs["jobs"](args.engine_dll, args.old_dll, args.files)
    mutations += nanahits_jobs["mutations"]()
    # hitbridge-options round 3: the Hit Bridge, Advanced and Experimental pages lose no saved value in any order of saves, restarts and reloads.
    # Each control puts one rule of the migration back to the way it was (or takes it away); the config suite (the order matrix and the
    # explicit scenarios) must fail. hb-owned: an Advanced file counts as "owning" the two options that came back to General once it is
    # stamped (round 2, Sol's High); hb-keep: Advanced does not write the omitted defaults down; hb-carry: General does not carry the retired
    # page's flag; hb-legacy-always / hb-legacy-never / hb-exp-no-general: the Experimental page reads the retired page even when General was
    # saved by U04, never reads it, or never reads General; hb-donor-default / hb-donor-present: General's two options ignore an omitted default
    # in an Advanced file that owned them, or ignore a key Advanced has.
    mutations += [
        ("config-hb-owned", "config", "Common/Configs/ConfigLegacyImport.cs",
         "=> Stamped(config, ownedLayout) && !Stamped(config, 1, sinceKey);", "=> Stamped(config, ownedLayout);"),
        ("config-hb-keep", "config", "Common/Configs/ConfigLegacyImport.cs",
         "if (!WrittenWhileOwning(ownConfig, ownedLayout, sinceKey))\n\t\t\t\t\treturn;", "return;"),
        ("config-hb-carry", "config", "Common/Configs/ConfigLegacyImport.cs",
         "JObject old = Read(fromConfig);\n\t\t\t\tif (old == null || !old.TryGetValue(key", "JObject old = null;\n\t\t\t\tif (old == null || !old.TryGetValue(key"),
        ("config-hb-legacy-always", "config", "Common/Configs/ExperimentalConfig.cs",
         "hitBridgeSaved ? Array.Empty<string>() : new[] { nameof(ExperimentalExtraFighterTargeting) }", "new[] { nameof(ExperimentalExtraFighterTargeting) }"),
        ("config-hb-legacy-never", "config", "Common/Configs/ExperimentalConfig.cs",
         "hitBridgeSaved ? Array.Empty<string>() : new[] { nameof(ExperimentalExtraFighterTargeting) }", "Array.Empty<string>()"),
        ("config-hb-exp-no-general", "config", "Common/Configs/ExperimentalConfig.cs",
         "(nameof(HitBridgeConfig), MovedKeys)", "(nameof(HitBridgeConfig), Array.Empty<string>())"),
        ("config-hb-donor-default", "config", "Common/Configs/ConfigLegacyImport.cs",
         "else if (donorOwned)", "else if (false)"),
        ("config-hb-donor-present", "config", "Common/Configs/ConfigLegacyImport.cs",
         "\t\t\t\t\t\tvalue = found;", "\t\t\t\t\t\tvalue = null;"),
    ]
    mutations += [
        ("pausemenu-page-title", "pausemenu", "Common/Terrasmash/PauseMenu.cs", "if (dot > 0 && dot <= 2)", "if (false)"),
    ]
    # rename-terrasmash: player-facing "TERRASMASH!" is "Terrasmash". Each control puts that old text back.
    # modename must fail. The menu-label control also asks for a word the letter bank cannot spell.
    jobs.append(("modename-new", "modename", [], 0))
    mutations += [
        ("modename-old-name", "modename", "Common/Terrasmash/TerrasmashModes.cs",
         "TerrasmashMode.Terrasmash => \"Terrasmash\",   // N05 R3: the mode's own name, written as the user wants",
         "TerrasmashMode.Terrasmash => \"TERRASMASH!\",   // N05 R3: the mode's own name, written as the user wants"),
        ("modename-old-refusal", "modename", "Common/Terrasmash/TerrasmashModes.cs",
         "TerrasmashOnlyAllowed(m) ? null : \"only in Terrasmash mode\";",
         "TerrasmashOnlyAllowed(m) ? null : \"only in TERRASMASH! mode\";"),
        ("modename-old-notice", "modename", "Common/Combat/CpuEnemyPolicy.cs",
         "public const string PendingRestart = \"It will apply when Terrasmash is restarted.\";",
         "public const string PendingRestart = \"It will apply when TERRASMASH! is restarted.\";"),
        ("modename-old-reason", "modename", "Common/Combat/InteractionPolicy.cs",
         "Reason.CpuCombat => \"Terrasmash: an authorized CPU and a Terraria enemy may hit each other\",",
         "Reason.CpuCombat => \"TERRASMASH!: an authorized CPU and a Terraria enemy may hit each other\","),
        ("modename-old-label", "modename", "Common/UI/Css/CssMenuLabel.cs",
         "public const string Word = \"Terrasmash\";",
         "public const string Word = \"TERRASMASH!\";"),
    ]
    # kirby-preload: which EfKb* banks and Kb/ copy models to warm for Kirby. Controls live in their own file.
    kirby_preload = __import__("runpy").run_path(str(source / "kirby_preload_jobs.py"))
    jobs += kirby_preload["jobs"]()
    mutations += kirby_preload["mutations"]()
    # fix-fastanchor-spawn: placing or removing the arena anchor stays on the player's feet. A match start, a KO
    # respawn and Boss Rush keep the arena point. Round 2: cheats turn off on a switch to an original mode, the fast
    # anchor gathers P2-P4, and No enemy loot removes an NPC's loot. Round 3: Popo's creation offset is cancelled for
    # ExactFeet, gather checks the whole body, a slot with no spot stays put, and no-loot is single player only.
    # Each control puts one rule back; fastanchor must exit 1.
    jobs.append(("fastanchor-new", "fastanchor", [], 0))
    mutations += [
        ("fa-place-arena", "fastanchor", "Common/Engine/SpawnPlacement.cs",
         "Reason.AnchorPlaced => Site.ExactFeet, // fa-place",
         "Reason.AnchorPlaced => Site.ArenaSpawn, // fa-place"),
        ("fa-remove-arena", "fastanchor", "Common/Engine/SpawnPlacement.cs",
         "Reason.AnchorRemoved => Site.ExactFeet, // fa-remove",
         "Reason.AnchorRemoved => Site.ArenaSpawn, // fa-remove"),
        ("fa-match-feet", "fastanchor", "Common/Engine/SpawnPlacement.cs",
         "Reason.MatchStart => Site.ArenaSpawn, // fa-match",
         "Reason.MatchStart => Site.ExactFeet, // fa-match"),
        ("fa-ko-feet", "fastanchor", "Common/Engine/SpawnPlacement.cs",
         "Reason.KoRespawn => Site.ArenaSpawn, // fa-ko",
         "Reason.KoRespawn => Site.ExactFeet, // fa-ko"),
        ("fa-boss-feet", "fastanchor", "Common/Engine/SpawnPlacement.cs",
         "Reason.BossRush => Site.ArenaSpawn, // fa-boss",
         "Reason.BossRush => Site.ExactFeet, // fa-boss"),
        ("fa-exact-lift", "fastanchor", "Common/Engine/SpawnPlacement.cs",
         "if (site == Site.ExactFeet) // fa-exact",
         "if (false) // fa-exact"),
        ("fa-lift-skip", "fastanchor", "Common/Engine/SpawnPlacement.cs",
         "public static bool SkipSolidLift(Site site) => site == Site.ExactFeet; // fa-lift-skip",
         "public static bool SkipSolidLift(Site site) => false; // fa-lift-skip"),
        ("fa-facing", "fastanchor", "Common/Engine/SpawnPlacement.cs",
         "public static float FacingOf(int playerDirection) => playerDirection < 0 ? -1f : 1f; // fa-facing",
         "public static float FacingOf(int playerDirection) => 1f; // fa-facing"),
        ("ch-original", "fastanchor", "Common/Terrasmash/CheatModePolicy.cs",
         "mode != TerrasmashMode.Terrasmash; // ch-original",
         "mode == TerrasmashMode.Terrasmash; // ch-original"),
        ("ch-clear", "fastanchor", "Common/Terrasmash/CheatModePolicy.cs",
         "=> from != to && IsOriginal(to); // ch-clear",
         "=> false; // ch-clear"),
        ("ch-back", "fastanchor", "Common/Terrasmash/CheatModePolicy.cs",
         "=> false; // ch-back",
         "=> true; // ch-back"),
        ("ch-keep", "fastanchor", "Common/Terrasmash/CheatModePolicy.cs",
         "return now; // ch-keep",
         "return default; // ch-keep"),
        ("ag-place", "fastanchor", "Common/Terrasmash/AnchorGather.cs",
         "=> reason == SpawnPlacement.Reason.AnchorPlaced; // ag-place",
         "=> true; // ag-place"),
        ("ag-lava", "fastanchor", "Common/Terrasmash/AnchorGather.cs",
         "if (c == Cell.Lava) return false; // ag-lava",
         "if (c == Cell.Lava) return true; // ag-lava"),
        ("ag-hole", "fastanchor", "Common/Terrasmash/AnchorGather.cs",
         "if (c == Cell.Hole) return false; // ag-hole",
         "if (c == Cell.Hole) return true; // ag-hole"),
        ("ag-spread", "fastanchor", "Common/Terrasmash/AnchorGather.cs",
         "public const int SpreadTiles = 2; // ag-spread",
         "public const int SpreadTiles = 0; // ag-spread"),
        ("nl-gate", "fastanchor", "Common/Combat/NoLootDecision.cs",
         "if (!cheatOn || !terrasmash) // nl-gate",
         "if (false) // nl-gate"),
        ("nl-source", "fastanchor", "Common/Combat/NoLootDecision.cs",
         "if (source != NpcDropSource.Loot) // nl-source",
         "if (false) // nl-source"),
        ("nl-heart", "fastanchor", "Common/Combat/NoLootDecision.cs",
         "if (kind == NpcDropKind.Heart || kind == NpcDropKind.ManaStar) // nl-heart",
         "if (false) // nl-heart"),
        ("popo-shift", "fastanchor", "Common/Engine/SpawnShift.cs",
         "return charKind == PopoCharKind ? PopoUnits : 0f; // popo-shift",
         "return 0f; // popo-shift"),
        ("popo-exact", "fastanchor", "Common/Engine/SpawnShift.cs",
         "=> exactFeet ? wantX - Sign(facing) * shift : wantX; // popo-exact",
         "=> wantX; // popo-exact"),
        ("ag-body", "fastanchor", "Common/Terrasmash/AnchorGather.cs",
         "public const int BodyHeight = 5; // ag-body",
         "public const int BodyHeight = 1; // ag-body"),
        ("ag-width", "fastanchor", "Common/Terrasmash/AnchorGather.cs",
         "public const int BodyWidth = 3; // ag-width",
         "public const int BodyWidth = 1; // ag-width"),
        ("ag-stay", "fastanchor", "Common/Terrasmash/AnchorGather.cs",
         "if (hasCurrent) // ag-stay",
         "if (false) // ag-stay"),
        ("ag-hazard", "fastanchor", "Common/Terrasmash/AnchorGather.cs",
         "return false; // ag-hazard",
         "return true; // ag-hazard"),
        ("nl-single", "fastanchor", "Common/Combat/NoLootDecision.cs",
         "if (!singlePlayer) // nl-single",
         "if (false) // nl-single"),
        # kirby-stuck (2026-10-23): each rule must be caught when it is taken away. The park's answer dropped again (a refused release read as
        # parked), the invariant "parked and held" without the held bit, the log gate that never holds back (a stream), the release line that
        # prints the identity after the lease was cleared (#-1), the detector's first report moved from 1.5 s to 15 s, its repeats made a
        # stream, a vibrating wedge (the box shrunk to nothing) or a walker (no box) read wrong, a ledge hang not exempt, a hitlag counted,
        # and the surroundings that no longer tell a wedge's gap.
        ("ks-park-answer", "kirbystuck", "Common/Combat/PhantomLinkPolicy.cs",
         "rc == 0 ? ParkOutcome.Parked : ParkOutcome.Refused;", "ParkOutcome.Parked;"),
        ("ks-released", "kirbystuck", "Common/Combat/PhantomLinkPolicy.cs",
         "public static bool Released(ParkOutcome o) => o != ParkOutcome.Refused;", "public static bool Released(ParkOutcome o) => true;"),
        ("ks-invariant", "kirbystuck", "Common/Combat/PhantomLinkPolicy.cs",
         "&& (entryFlags & EntryHeld) != 0 ? Fault.ParkedButHeld", "? Fault.ParkedButHeld"),
        ("ks-gate", "kirbystuck", "Common/Combat/PhantomLinkPolicy.cs",
         "unchecked(now - last) < repeatTicks", "unchecked(now - last) < 0u"),
        ("ks-identity", "kirbystuck", "Common/Combat/PhantomLinkPolicy.cs",
         '$"{npcName} #{npcIndex} (serial {serial})"', '$"{npcName} #-1 (serial 0)"'),
        ("ks-first-report", "kirbystuck", "Common/Engine/StuckWatchPolicy.cs",
         "public const int ReportFrames = 90;", "public const int ReportFrames = 900;"),
        ("ks-repeats", "kirbystuck", "Common/Engine/StuckWatchPolicy.cs",
         "public static readonly int[] RepeatFrames = { 300, 900, 1800, 3600 };", "public static readonly int[] RepeatFrames = { 91, 92, 93, 94 };"),
        ("ks-box-zero", "kirbystuck", "Common/Engine/StuckWatchPolicy.cs",
         "public const float BoxUnits = 3f;", "public const float BoxUnits = 0.001f;"),
        ("ks-box-none", "kirbystuck", "Common/Engine/StuckWatchPolicy.cs",
         "if (Frames == 0 || Math.Abs(s.X - _anchorX) > BoxUnits || Math.Abs(s.Y - _anchorY) > BoxUnits)", "if (Frames == 0)"),
        ("ks-ledge-hang", "kirbystuck", "Common/Engine/StuckWatchPolicy.cs",
         "|| (action >= 252 && action <= 270)", "|| false"),
        ("ks-hitlag", "kirbystuck", "Common/Engine/StuckWatchPolicy.cs",
         "s.Demands && s.Alive && !s.Hitlag && !s.Locked", "s.Demands && s.Alive && !s.Locked"),
        ("ks-gap", "kirbystuck", "Common/Engine/StuckWatchPolicy.cs",
         "public int GapPx => LeftPx <= ReachPx && RightPx <= ReachPx ? LeftPx + RightPx : -1;", "public int GapPx => -1;"),
        # kirby-stuck round 2 (the terrain squeeze, 2026-10-23): each rule of the hole rescue must be caught when it is taken away. The wait cut to one
        # step (a fighter that drops in is lifted), the progress box gone (a fighter walking inside the slot is lifted), the exemptions gone (a ledge
        # hang, hitlag, a hold), "squeezed" always true (a fighter in the cavity under the opening is lifted), the attempts without end, a lift in one
        # step past the engine's cap, no cool-down, the lift never done; the hole queries that forget the deferred holes, count the rim and the sides
        # as the hole, the bottom, or every pixel as solid; the hooks that are not wired (the lift part before the step, the observer, flag 3, the
        # rebuild that lays the bridge, the Wall of Flesh fight).
        ("hr-wait", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "public const int WaitFrames = 20;", "public const int WaitFrames = 1;"),
        ("hr-box", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "if (Waited == 0 || Math.Abs(s.X - _anchorX) > BoxUnits || Math.Abs(s.Y - _anchorY) > BoxUnits)", "if (Waited == 0)"),
        ("hr-exempt", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "bool candidate = s.InSlot && !s.Exempt && _cool == 0 && !GaveUpOn(holeKey);", "bool candidate = s.InSlot && _cool == 0 && !GaveUpOn(holeKey);"),
        ("hr-squeezed", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "public static bool Squeezed(int gapPx) => gapPx >= 0 && gapPx <= MaxGapPx;", "public static bool Squeezed(int gapPx) => true;"),
        ("hr-attempts", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "if (Attempts > MaxAttempts)", "if (false)"),
        ("hr-step", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "return Math.Min(MaxLiftUnits, left);", "return left;"),
        ("hr-cooldown", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "_cool = CooldownFrames;", "_cool = 0;"),
        ("hr-done", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "bool reached = _target - y <= DoneUnits;", "bool reached = true;"),
        ("hr-deferred-region", "holerescue", "Common/Engine/TileCollision.cs",
         "deferredRegionPx.AddRange(new[] { WX(x0), WY(y0), WX(x1), WY(y1), WY(bottom) });", "deferredRegionPx.AddRange(new float[0]);"),
        ("hr-surface", "holerescue", "Common/Engine/TileCollision.cs",
         "if (py > h.SurfaceAt(px) + 0.5f && py < h.Bottom + TileCollision.TilePx)", "if (py > h.SurfaceAt(px) - 20f && py < h.Bottom + TileCollision.TilePx)"),
        ("hr-margin", "holerescue", "Common/Engine/TileCollision.cs",
         "if (px < h.X0 - marginPx || px > h.X1 + marginPx)", "if (false)"),
        ("hr-bottom", "holerescue", "Common/Engine/TileCollision.cs",
         "py < h.Bottom + TileCollision.TilePx", "py < h.Bottom - 1000f"),
        ("hr-solid", "holerescue", "Common/Engine/TileCollision.cs",
         "return TileCollision.InsideShape(Grid[i, j], px - tx * TileCollision.TilePx, py - ty * TileCollision.TilePx);", "return true;"),
        ("hr-hook", "holerescue", "Common/Engine/EngineDriver.cs",
         "HoleBeforeStep();   // kirby-stuck: a fighter being carried out of a 1-tile hole (EngineDriver.Hole.cs)", "// HoleBeforeStep removed"),
        ("hr-observe", "holerescue", "Common/Engine/EngineDriver.Stuck.cs",
         "ObserveHole(sample.Demands && sample.Alive, locked, holding);", "// ObserveHole removed"),
        ("hr-flags", "holerescue", "Common/Engine/EngineDriver.Hole.cs",
         "public const uint HoleLiftFlags = 3u;", "public const uint HoleLiftFlags = 1u;"),
        ("hr-rebuild", "holerescue", "Common/Engine/EngineDriver.Hole.cs",
         "public void Rebuild(in HoleSpot spot) => TileCollisionStreaming.MarkDirty(spot.TileX, spot.TileY);", "public void Rebuild(in HoleSpot spot) { }"),
        ("hr-wof-fight", "holerescue", "Common/Engine/EngineDriver.Hole.cs",
         "_holeLocked, _holeHolding, _holeHeld, LocalParticipantSystem.WallOfFleshFight());", "_holeLocked, _holeHolding, _holeHeld, false);"),
        # kirby-stuck round 3 (Astra's review of 3001d1b, 2026-10-23): the temporal contract. Standing is not stuck: the demand dropped, the rests the
        # player chose dropped, the grace of idle steps removed; the give-up made global or permanent; the lifecycle: the identity of the fighter
        # (any of its three parts) not checked before the command, the fighter moved by the host between steps accepted, every exemption (and the
        # check itself, before the command and after the step) taken away one by one, the slot and the hole not validated, the engine's refusals and
        # its declines ignored, an unsupported DLL asked again, the bridge reported without looking at the mesh, no rebuild, the fall actions of the
        # lift's own Fall_Enter refused, an aborted lift counted as completed; the hooks that feed the controller.
        ("hr-demand", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "if (!s.Demand)", "if (false)"),
        ("hr-effort", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "public static bool IsEffort(int action) => action >= LiftFirst && action <= LiftLast;", "public static bool IsEffort(int action) => true;"),
        ("hr-grace", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "if (++_idle > IdleGraceFrames) Waited = 0;", "++_idle;"),
        ("hr-giveup-global", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "!GaveUpOn(holeKey)", "!GaveUp"),
        ("hr-giveup-forever", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "_gaveUpLeft[slot] = RepeatFrames;", "_gaveUpLeft[slot] = int.MaxValue;"),
        ("hr-abort-completes", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "public void Abort() { if (Lifting) End(); }", "public void Abort() { if (Lifting) { End(); Completed++; } }"),
        ("hr-owner", "holerescue", "Common/Engine/HoleRescueController.cs",
         "if (!f.SameAs(in _owner))   // hr-owner", "if (false)"),
        ("hr-same-session", "holerescue", "Common/Engine/HoleRescueController.cs",
         "Session == o.Session && Spawn == o.Spawn && Generation == o.Generation", "Spawn == o.Spawn && Generation == o.Generation"),
        ("hr-same-spawn", "holerescue", "Common/Engine/HoleRescueController.cs",
         "Session == o.Session && Spawn == o.Spawn && Generation == o.Generation", "Session == o.Session && Generation == o.Generation"),
        ("hr-same-generation", "holerescue", "Common/Engine/HoleRescueController.cs",
         "Session == o.Session && Spawn == o.Spawn && Generation == o.Generation", "Session == o.Session && Spawn == o.Spawn"),
        ("hr-continuity", "holerescue", "Common/Engine/HoleRescueController.cs",
         "if (f.Frame != _lastFrame || MathF.Abs(f.X - _lastX) > ContinuityUnits || MathF.Abs(f.Y - _lastY) > ContinuityUnits)", "if (false)"),
        ("hr-before", "holerescue", "Common/Engine/HoleRescueController.cs",
         "string why = Exemption(in f, _startAction) ?? SpotProblem(in f);   // hr-before", "string why = null;"),
        ("hr-after", "holerescue", "Common/Engine/HoleRescueController.cs",
         "string why = Exemption(in f, _startAction);   // hr-after", "string why = null;"),
        ("hr-ex-hitlag", "holerescue", "Common/Engine/HoleRescueController.cs",
         'if (f.Hitlag > 0f) return "hitlag";', ""),
        ("hr-ex-locked", "holerescue", "Common/Engine/HoleRescueController.cs",
         'if (f.Locked) return "the input is locked";', ""),
        ("hr-ex-holding", "holerescue", "Common/Engine/HoleRescueController.cs",
         'if (f.Holding) return "it holds someone";', ""),
        ("hr-ex-held", "holerescue", "Common/Engine/HoleRescueController.cs",
         'if (f.Held) return "it is held";', ""),
        ("hr-ex-wof", "holerescue", "Common/Engine/HoleRescueController.cs",
         'if (f.WallOfFlesh) return "the Wall of Flesh fight";', ""),
        ("hr-ex-design", "holerescue", "Common/Engine/HoleRescueController.cs",
         'if (StuckWatchPolicy.StandsStillByDesign(f.Action)) return $"action {f.Action} stands still by design";', ""),
        ("hr-ex-action", "holerescue", "Common/Engine/HoleRescueController.cs",
         "if (startAction != int.MinValue && !HoleRescuePolicy.LiftMayGoOn(startAction, f.Action))", "if (false)"),
        ("hr-ex-detached", "holerescue", "Common/Engine/HoleRescueController.cs",
         'if (f.Detached) return "the local fighter is detached";', ""),
        ("hr-fall", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "public static bool IsFall(int action) => action >= FallFirst && action <= FallLast;", "public static bool IsFall(int action) => false;"),
        ("hr-gone", "holerescue", "Common/Engine/HoleRescueController.cs",
         "if (now == HoleBridge.Gone)   // hr-gone", "if (false)   // hr-gone"),
        ("hr-slot", "holerescue", "Common/Engine/HoleRescueController.cs",
         "if (!_engine.OverSlot(in _spot, f.X))", "if (false)"),
        ("hr-progress", "holerescue", "Common/Engine/HoleRescueController.cs",
         "if (_queuedDy > 0f && f.Y - _queuedFromY < _queuedDy * MinProgressShare)", "if (false)"),
        ("hr-refusals", "holerescue", "Common/Engine/HoleRescueController.cs",
         "else if (++_refusals >= MaxRefusals)", "else if (false)"),
        ("hr-unsupported", "holerescue", "Common/Engine/HoleRescueController.cs",
         '_unsupportedFor = _engine.DllKey ?? "";', "_unsupportedFor = null;"),
        ("hr-watch", "holerescue", "Common/Engine/HoleRescueController.cs",
         "if (b == HoleBridge.Laid && !back)   // hr-watch", "if (b != HoleBridge.Gone)"),
        ("hr-rebuild-call", "holerescue", "Common/Engine/HoleRescueController.cs",
         "_engine.Rebuild(in _spot);", ""),
        ("hr-demand-wire", "holerescue", "Common/Engine/EngineDriver.Stuck.cs",
         "ObserveHole(sample.Demands && sample.Alive, locked, holding);", "ObserveHole(true, locked, holding);"),
        ("hr-live-id", "holerescue", "Common/Engine/EngineDriver.Hole.cs",
         "s.Spawns, st.Generation, st.Frame", "0, 0, 0"),
        ("hr-live-session", "holerescue", "Common/Engine/EngineDriver.Hole.cs",
         "_holeSessionToken++;", ";"),
        ("hr-live-bridge", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "return Same(in spot, in best) ? (best.Installed ? HoleBridge.Laid : HoleBridge.Waiting) : HoleBridge.Changed;", "return HoleBridge.Laid;"),
        ("hr-live-gate", "holerescue", "Common/Engine/EngineDriver.Hole.cs",
         "if (_hole.State != HoleRescueController.Phase.Lifting)", "if (false)"),
        # kirby-stuck round 4 (Astra's review of the round-3 fixes, 2026-10-23): the hole's identity is its whole rim geometry (the column, each rim, not
        # only the lower one), a changed hole stops the lift, a hole gone from the mesh is never a success (and neither is a fighter back under the
        # bridge), the give-up remembers several holes, and the controller and the engine's guard share one rule (the action of the decision, which the
        # command carries, or the fall family; the patch's numbers are the host's).
        ("hr-rim-column", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "if (MathF.Abs(now.X0 - spot.X0) > SamePx || MathF.Abs(now.X1 - spot.X1) > SamePx) return false;   // hr-rim-column", ";"),
        ("hr-rim-geometry", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "if (MathF.Abs(now.Y0 - spot.Y0) > SamePx || MathF.Abs(now.Y1 - spot.Y1) > SamePx || MathF.Abs(now.SurfaceAt(spot.FighterPx) - spot.SurfacePx) > SamePx) return false;   // hr-rim-geometry", ";"),
        ("hr-rim-max", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "if (MathF.Abs(now.Y0 - spot.Y0) > SamePx || MathF.Abs(now.Y1 - spot.Y1) > SamePx || MathF.Abs(now.SurfaceAt(spot.FighterPx) - spot.SurfacePx) > SamePx) return false;   // hr-rim-geometry",
         "if (MathF.Abs(MathF.Max(now.Y0, now.Y1) - spot.RimPx) > SamePx) return false;"),
        ("hr-rim-y0-only", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "if (MathF.Abs(now.Y0 - spot.Y0) > SamePx || MathF.Abs(now.Y1 - spot.Y1) > SamePx || MathF.Abs(now.SurfaceAt(spot.FighterPx) - spot.SurfacePx) > SamePx) return false;   // hr-rim-geometry",
         "if (MathF.Abs(now.Y0 - spot.Y0) > SamePx) return false;"),
        ("hr-rim-y1-only", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "if (MathF.Abs(now.Y0 - spot.Y0) > SamePx || MathF.Abs(now.Y1 - spot.Y1) > SamePx || MathF.Abs(now.SurfaceAt(spot.FighterPx) - spot.SurfacePx) > SamePx) return false;   // hr-rim-geometry",
         "if (MathF.Abs(now.Y1 - spot.Y1) > SamePx) return false;"),
        ("hr-rim-surface-only", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "if (MathF.Abs(now.Y0 - spot.Y0) > SamePx || MathF.Abs(now.Y1 - spot.Y1) > SamePx || MathF.Abs(now.SurfaceAt(spot.FighterPx) - spot.SurfacePx) > SamePx) return false;   // hr-rim-geometry",
         "if (MathF.Abs(now.SurfaceAt(spot.FighterPx) - spot.SurfacePx) > SamePx) return false;"),
        ("hr-probe-column", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "if (MathF.Abs(regions[r] - spot.X0) > SamePx || MathF.Abs(regions[r + 2] - spot.X1) > SamePx)", "if (false)"),
        ("hr-probe-squeezed", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "if (!HoleRescuePolicy.Squeezed(gap))", "if (false)"),
        ("hr-probe-target", "holerescue", "Common/Engine/HoleMeshProbe.cs",
         "mesh.OriginPxY) + spawnClearanceUnits;", "mesh.OriginPxY);"),
        ("hr-changed", "holerescue", "Common/Engine/HoleRescueController.cs",
         "if (now == HoleBridge.Changed)   // hr-changed", "if (false)   // hr-changed"),
        ("hr-lost-claims", "holerescue", "Common/Engine/HoleRescueController.cs",
         'Say($"[hole] lift ended, outcome NOT verified: {_watch} steps', 'Say($"[hole] lift done: the fighter is out of the hole {_watch} steps'),
        ("hr-after-hole", "holerescue", "Common/Engine/HoleRescueController.cs",
         "why = SpotProblem(in f);   // hr-after-hole", ";"),
        ("hr-back", "holerescue", "Common/Engine/HoleRescueController.cs",
         "if (b == HoleBridge.Laid && !back)   // hr-watch", "if (b == HoleBridge.Laid)"),
        ("hr-giveup-last", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "_gaveUpKey[slot] = holeKey;", "slot = 0; _gaveUpKey[slot] = holeKey;"),
        ("hr-rule-loose", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "public static bool LiftMayGoOn(int startAction, int action) => action == startAction || IsFall(action);", "public static bool LiftMayGoOn(int startAction, int action) => IsEffort(action);"),
        ("hr-rule-nofall", "holerescue", "Common/Engine/HoleRescuePolicy.cs",
         "public static bool LiftMayGoOn(int startAction, int action) => action == startAction || IsFall(action);", "public static bool LiftMayGoOn(int startAction, int action) => action == startAction;"),
        ("hr-start-pass", "holerescue", "Common/Engine/HoleRescueController.cs",
         "int rc = _engine.QueueLift(f.Frame, dy, _startAction);", "int rc = _engine.QueueLift(f.Frame, dy, f.Action);"),
        ("hr-reserved", "holerescue", "Common/Engine/EngineDriver.Hole.cs",
         "Reserved = (uint)startAction", "Reserved = 0u"),
        ("hr-patch-lift", "holerescue", "../native-patch/kirby-stuck-v2.50r3.patch",
         "#define MTBW_LIFT_LAST 37", "#define MTBW_LIFT_LAST 38"),
        ("hr-patch-fall", "holerescue", "../native-patch/kirby-stuck-v2.50r3.patch",
         "#define MTBW_FALL_LAST 34", "#define MTBW_FALL_LAST 35"),
        ("hr-patch-rule", "holerescue", "../native-patch/kirby-stuck-v2.50r3.patch",
         "return m == start || (m >= MTBW_FALL_FIRST && m <= MTBW_FALL_LAST);", "return m >= MTBW_LIFT_FIRST && m <= MTBW_LIFT_LAST;"),
        ("hr-patch-hitlag", "holerescue", "../native-patch/kirby-stuck-v2.50r3.patch",
         "if (fp->dmg.x195c_hitlag_frames > 0.0F) return 1;   /* Exemption: hitlag */", ""),
        ("hr-patch-pre", "holerescue", "../native-patch/kirby-stuck-v2.50r3.patch",
         "mtbw_lift_pre_ok(w->entity, GET_FIGHTER(w->entity), (int) w->command.reserved)", "1"),
        ("hr-patch-call", "holerescue", "../native-patch/kirby-stuck-v2.50r3.patch",
         "return m == 14 || (m >= MTBW_LIFT_FIRST && m <= MTBW_LIFT_LAST);", "return 1;"),
        ("hr-patch-late", "holerescue", "../native-patch/kirby-stuck-v2.50r3.patch",
         "if (w->applied) fp->self_vel = w->previous_self_vel;", ""),
    ]
    # traps-switches: the left face button toggles one lever / switch / timer / detonator in reach (48 px from a 20 x 42 body, clear line,
    # nearest, ties by origin), consuming the whole press; the button per controller family and layout; the multitiles; pressure plates by
    # each fighter's own previous body. Each control puts one rule back; its suite must exit 1.
    jobs += [("mechreach-new", "mechreach", [], 0), ("mechlayout-new", "mechlayout", [], 0),
             ("mechmultitile-new", "mechmultitile", [], 0), ("mechplates-new", "mechplates", [], 0)]
    geometry, press, plates = "Common/Mechanisms/MechanismGeometry.cs", "Common/Input/MechanismPress.cs", "Common/Mechanisms/PlateRules.cs"
    mutations += [
        ("mr-reach", "mechreach", geometry, "public const float ReachPx = 48f;   // mg-reach", "public const float ReachPx = 64f;   // mg-reach"),
        ("mr-blocked", "mechreach", geometry, "return false;   // mg-blocked", "{ }   // mg-blocked"),
        ("mr-nearest", "mechreach", geometry, "return d < best.DistSq;   // mg-nearest", "return d > best.DistSq;   // mg-nearest"),
        ("mr-tie", "mechreach", geometry, "return x < best.X;   // mg-tie", "return x > best.X;   // mg-tie"),
        ("mr-hold", "mechreach", press, "return new Verdict(false, _consuming);   // msw-hold", "return new Verdict(inReach, inReach);   // msw-hold"),
        ("mr-edge", "mechreach", press, "_consuming = inReach;   // msw-edge", "_consuming = false;   // msw-edge"),
        ("mr-blocked-rule", "mechreach", press, "return new Verdict(false, _consuming);   // msw-blocked", "return new Verdict(inReach, inReach);   // msw-blocked"),
        ("mr-require", "mechreach", press, "_mustRelease = true;   // msw-require", "_mustRelease = false;   // msw-require"),
        ("ml-gc", "mechlayout", press, "=> device == PromptFamily.GameCube ? GamepadButtons.Y : GamepadButtons.X;   // msw-gc", "=> GamepadButtons.X;   // msw-gc"),
        ("ml-strip", "mechlayout", press, "o.Buttons &= ~button;   // msw-strip", "o.Buttons &= ~GamepadButtons.X;   // msw-strip"),
        ("ml-strip-all", "mechlayout", press, "o.Buttons &= ~button;   // msw-strip", "o.Buttons = GamepadButtons.None;   // msw-strip"),
        ("ml-prompt", "mechlayout", press, "=> device == PromptFamily.GameCube ? PromptKey.PadY : PromptKey.PadX;", "=> PromptKey.PadX;"),
        ("mt-col", "mechmultitile", geometry, "int col = frameX / 18 % 4 % 2;   // mg-col", "int col = frameX / 18 % 4;   // mg-col"),
        ("mt-row", "mechmultitile", geometry, "oy = y - frameY / 18;   // mg-row", "oy = y;   // mg-row"),
        ("mt-detonator", "mechmultitile", geometry, "=> k != MechanismKind.Detonator || frameX < 36;   // mg-detonator", "=> true;   // mg-detonator"),
        ("mt-origin", "mechmultitile", geometry, "if (!o.InWorld || !o.Active || o.Type != t.Type)", "if (false)"),
        ("mp-p1bug", "mechplates", plates, "usable = dx * dx + dy * dy <= TeleportPx * TeleportPx;   // ph-jump", "usable = false;   // ph-jump"),
        ("mp-life", "mechplates", plates, "bool usable = _have[slot] && _life[slot] == life;   // ph-life", "bool usable = _have[slot];   // ph-life"),
        ("mp-teleport", "mechplates", plates, "public const float TeleportPx = 64f;   // ph-teleport", "public const float TeleportPx = 100000f;   // ph-teleport"),
        ("mp-substitute", "mechplates", plates, "=> engineOwnsPlayer && isLocalPlayer && objType == ObjTypePlayer;   // ph-substitute",
         "=> engineOwnsPlayer && isLocalPlayer;   // ph-substitute"),
        ("mp-slots", "mechplates", plates, "=> slot >= 1 && slot < FighterStepHistory.Slots && planned && !bodyless;   // ph-slots",
         "=> slot >= 0 && slot < FighterStepHistory.Slots && planned && !bodyless;   // ph-slots"),
        ("mp-forget", "mechplates", plates, "_have[slot] = false;   // ph-forget", "_have[slot] = _have[slot];   // ph-forget"),
        ("mp-leave", "mechplates", plates, "occ.Leave(i, j);   // ph-leave", "{ }   // ph-leave"),
    ]
    # traps-switches round 2: MechanismSystem's wiring (skipped Decide, each port's own fighter, separate keyboard and pad
    # presses, a reconnect generation, Nana's plate body, the prompt's sources). Each control puts one rule back and must exit 1.
    jobs += [("mechwire-new", "mechwire", [], 0)]
    wire = "Common/Mechanisms/MechanismWire.cs"
    mutations += [
        ("mw-skip", "mechwire", wire, "_pad[slot].ArmRelease(); // mi-skip", "{ } // mi-skip"),
        ("mw-seen", "mechwire", wire, "if (!_seen[slot]) // mi-seen", "if (true) // mi-seen"),
        ("mw-ownport", "mechwire", wire, "return !thisHuman || thisBodyless; // mi-ownport",
         "return !p1HasFighter || !thisHuman || thisBodyless; // mi-ownport"),
        ("mw-sources", "mechwire", wire,
         "MechanismPressRule.Verdict pad = _pad[slot].Step(padHeld, inReach, blocked); // mi-sources",
         "MechanismPressRule.Verdict pad = _pad[slot].Step(padHeld || keyHeld, inReach, blocked); // mi-sources"),
        ("mw-nana", "mechwire", wire,
         "=> exists != 0 && float.IsFinite(x) && float.IsFinite(y) && !(actionState >= 0 && actionState <= 11); // mi-nana",
         "=> false; // mi-nana"),
        ("mw-prompt", "mechwire", wire, "string key = keyboardEnabled ? keyboardKey : null; // mi-prompt",
         "string key = keyboardKey; // mi-prompt"),
        ("mw-icons", "mechwire", wire, 'case PromptFamily.Switch: return "Y"; // mi-icons',
         'case PromptFamily.Switch: return "X"; // mi-icons'),
        ("mw-conn", "mechwire", wire, "_gen[index]++; // mi-conn", "{ } // mi-conn"),
        ("mw-companions", "mechwire", wire, "=> sessionReady && (p1HasFighter || companions); // mi-companions",
         "=> sessionReady && p1HasFighter; // mi-companions"),
        ("mw-both", "mechwire", wire,
         'text = iconsOn ? padWord + ": " + action + " (" + key + ")" : padWord + " / " + key + ": " + action; // mi-both',
         'text = padWord + ": " + action; // mi-both'),
        ("mw-keep", "mechwire", press, "_mustRelease = true; // msw-arm",
         "_mustRelease = true; _consuming = false; // msw-arm"),
        ("mw-empty", "mechwire", wire, "id = _id[index]; // mi-empty", "id = incoming; // mi-empty"),
    ]
    # traps-switches round 3: the real adapters (MechanismSystem, MeleeControls, LocalPads) plus the empty-GUID keep.
    # Each control removes one integration call. mechadapt must exit 1.
    jobs += [("mechadapt-new", "mechadapt", [], 0)]
    wire_id = "Common/Mechanisms/MechanismWire.cs"
    system = "Common/Mechanisms/MechanismSystem.cs"
    controls = "Common/Input/MeleeControls.cs"
    local_pads = "Common/Engine/LocalPads.cs"
    mutations += [
        ("ma-empty", "mechadapt", wire_id, "id = _id[index]; // mi-empty", "id = incoming; // mi-empty"),
        ("ma-close", "mechadapt", system, "_watch.CloseFrame(_press); // ma-close", "{ } // ma-close"),
        ("ma-partner", "mechadapt", system, "StepPartner(s, slot); // ma-partner", "continue; // ma-partner"),
        ("ma-port", "mechadapt", system,
         "if (PortGate.PressBlocked(slot, UiBlocked(), sessionReady, p1Fighter, human, slotBodyless)) // ma-port",
         "if (PortGate.PressBlocked(slot, UiBlocked(), sessionReady, p1Fighter, human, slotBodyless) || !p1Fighter) // ma-port"),
        ("ma-decide", "mechadapt", controls,
         "Mechanisms.PressSources.Result press = Mechanisms.MechanismSystem.Decide(0, sample.Held(left), keyJump, Mechanisms.MechanismSystem.DeviceKey(index, map), index); // ma-decide",
         "Mechanisms.PressSources.Result press = default; // ma-decide"),
        ("ma-sup-pad", "mechadapt", controls,
         "sample = MechanismButtons.Without(sample, left); // ma-sup-pad", "sample = sample; // ma-sup-pad"),
        ("ma-sup-key", "mechadapt", controls,
         "keys.Buttons &= ~PadButton.X; // ma-sup-key", "{ } // ma-sup-key"),
        ("ma-local-decide", "mechadapt", local_pads,
         "Mechanisms.PressSources.Result press = Mechanisms.MechanismSystem.Decide(slot, sample.Held(left), false, Mechanisms.MechanismSystem.DeviceKey(index, map), index); // ma-local-decide",
         "Mechanisms.PressSources.Result press = default; // ma-local-decide"),
        ("ma-local", "mechadapt", local_pads,
         "sample = MechanismButtons.Without(sample, left); // ma-local", "sample = sample; // ma-local"),
    ]
    # world-prompt-size: the in-world mechanism line stays one HUD size at every camera zoom, and it follows the UI scale.
    # The icon is rounded in on-screen pixels (line size times the zoom) and divided back, so it matches a screen-space line.
    # wps-no-zoom drops the division by zoom (the line grows with the camera). wps-no-ui drops the UI scale.
    # wps-times-zoom multiplies by the zoom (the old giant line, worse). wps-raw-zoom feeds NaN and 0 straight through.
    # wps-batch-icon keeps the old rounding in batch units (at zoom 3 a ~29 px line's icon is 48 px on screen).
    # Each must fail worldprompt. The block is self-contained so it merges.
    jobs.append(("worldprompt-new", "worldprompt", [], 0))
    mutations += [
        ("wps-no-zoom", "worldprompt", "Common/UI/Prompts/WorldPromptScale.cs",
         "return nominal * u / z; // wps-comp",
         "return nominal * u; // wps-comp"),
        ("wps-no-ui", "worldprompt", "Common/UI/Prompts/WorldPromptScale.cs",
         "return nominal * u / z; // wps-comp",
         "return nominal / z; // wps-comp"),
        ("wps-times-zoom", "worldprompt", "Common/UI/Prompts/WorldPromptScale.cs",
         "return nominal * u / z; // wps-comp",
         "return nominal * u * z; // wps-comp"),
        ("wps-raw-zoom", "worldprompt", "Common/UI/Prompts/WorldPromptScale.cs",
         "float z = zoom > 1e-4f && float.IsFinite(zoom) ? zoom : 1f; // wps-zoom",
         "float z = zoom; // wps-zoom"),
        ("wps-batch-icon", "worldprompt", "Common/UI/Prompts/PromptText.cs",
         "return IconHeight(lineSize * z) / z; // wps-icon",
         "return IconHeight(lineSize); // wps-icon"),
        # fix-1225-e: no new fighter (the old comeback), stock rules given a new fighter, only live fighters regain, and the host
        # calling the engine's respawn directly.
        ("stockreturn-none", "stockreturn", "Common/BossRush/BossRushComeback.cs", "=> stamina && stocks <= 0;", "=> false;"),
        ("stockreturn-stock-rules", "stockreturn", "Common/BossRush/BossRushComeback.cs", "=> stamina && stocks <= 0;", "=> stocks <= 0;"),
        ("stockreturn-live-only", "stockreturn", "Common/Engine/CpuDummyRules.cs", "return Array.IndexOf(humans, slot) >= 0;", "return false;"),
        ("stockreturn-unwired", "stockreturn", "Common/BossRush/BossRushSystem.cs", "BossRushComeback.Respawn(slot, ux, uy, facing)",
         "MeleeModesNative.RespawnPercent(slot, ux, uy, facing)"),
        # fix-1225-x and bb: a P1 that is coming back lent too, a target that jumps to the first partner every tick, a player never brought
        # back, the host not lending it, the engine taking the loan for a teleport, and P1's player hit in the partner's place. bb: not
        # ended when the AI throws, the old whole-phase loan, the place written on whoever is the player now, and other NPCs seeing it.
        ("standin-temporary-ko", "standin", "Common/BossRush/BossRushStandIn.cs", "=> running && down && lives <= 0;", "=> running && down;"),
        ("standin-jumpy", "standin", "Common/BossRush/BossRushStandIn.cs", "standing[current])\n\t\t\t\treturn current;", "standing[current])\n\t\t\t\t{ }"),
        ("standin-stuck", "standin", "Common/BossRush/BossRushStandIn.cs", "_put(held.Body, held.X, held.Y);", ""),
        ("standin-unwired", "standin", "Common/BossRush/BossRushSystem.cs", "place = PlaceFor(owned);", ""),
        ("standin-retry", "standin", "Common/BossRush/BossRushSystem.cs", "try { SummonNearAnchor(c.Type); }", "SummonNearAnchor(c.Type); try { }"),
        ("standin-no-finally", "standin", "Common/BossRush/BossRushSystem.cs",
         "finally\n\t\t\t{\n\t\t\t\tEndPlace(in place);\n\t\t\t\tCombat", "finally\n\t\t\t{\n\t\t\t\tCombat"),
        ("standin-phase", "standin", "Common/BossRush/BossRushSystem.cs", "\t\tpublic override void PostUpdateNPCs()",
         "\t\tpublic override void PreUpdateNPCs() => PlaceFor(true);\n\n\t\tpublic override void PostUpdateNPCs()"),
        ("standin-everyone", "standin", "Common/BossRush/BossRushStandIn.cs", "_put(body, _homeX, _homeY);", ""),
        ("standin-nested", "standin", "Common/BossRush/BossRushStandIn.cs", "_away = held.AwayAfter ? held.Body : null;", "_away = null;"),
        ("standin-resync", "standin", "Common/Engine/EngineDriver.cs", "!createdThisTick && !HostBodyLent && ", "!createdThisTick && "),
        ("standin-hit", "standin", "Common/BossRush/BossRushSystem.cs", "CanBeHitByProjectile(Projectile proj) => !Out;",
         "CanBeHitByProjectile(Projectile proj) => true;"),
        # fix-1225-x: the end of the run leaving them in the air (before), and every non-friendly projectile of the world taken.
        ("runshots-left", "runshots", "Common/BossRush/BossRushSystem.cs", "int shots = ClearRunShots();", "int shots = 0;"),
        ("runshots-all", "runshots", "Common/BossRush/BossRushShots.cs", "=> active && !friendly && OfRun(index);", "=> active && !friendly;"),
        # fix-1225-bb: whatever appears inside a boss's AI taken for the boss's, although its source says another one's.
        ("runshots-context", "runshots", "Common/BossRush/BossRushShots.cs", "insideOwnedAi && !otherOrigin", "insideOwnedAi"),
        # fix-1225-bb: an effects target kept for ever once nothing is drawn, kept at its biggest, and a refused allocation that goes out
        # to the renderer (which turned the effects off until the mod was reloaded).
        ("effectstarget-kept", "effectstarget", "Common/Rendering/EffectsTarget.cs", "Rt != null && now - _usedAt >= IdleMs", "false"),
        ("effectstarget-biggest", "effectstarget", "Common/Rendering/EffectsTarget.cs", "if (now - _windowAt < ShrinkMs)", "if (true)"),
        ("effectstarget-refused", "effectstarget", "Common/Rendering/EffectsTarget.cs", "catch (Exception e)", "catch (Exception e) when (e is null)"),
        ("effectstarget-every-frame", "effectstarget", "Common/Rendering/EffectsTarget.cs", "_limit = Math.Max(1, limit);", ""),
        ("effectstarget-no-tick", "effectstarget", "Common/Rendering/EffectsRenderer.cs", "Main.OnTickForThirdPartySoftwareOnly += ReleaseIdleTargets;", ""),
        # fix-1225-bb: the last round skipped with the "next round" key takes every hostile projectile of the world.
        ("runshots-last-skip", "runshots", "Common/BossRush/BossRushSystem.cs", "Director.NewRoundComing ? ClearHostileProjectiles() : ClearRunShots();",
         "ClearHostileProjectiles();"),
    ]
    # lote A 2026-12-25 (padpause): the controller around Terraria's options window (Start must close it for good). Controls in their own file.
    jobs.append(("padpause-new", "padpause", [], 0))
    mutations += __import__("runpy").run_path(str(source / "padpause_mutations.py"))["mutations"]()
    jobs += [("mm-gamecube-new", "mm-gamecube", [], 0),
             ("mm-wup028-new", "mm-wup028", [], 0),
             ("mm-wup028-before-control", "mm-wup028", ["before"], 1)]
    if selected("mm-gamecube-before-control"):
        project = (work / "mm-gamecube.csproj").read_text().replace(
            "</PropertyGroup>", "<DefineConstants>$(DefineConstants);BEFORE</DefineConstants></PropertyGroup>")
        (work / "mm-gamecube-before.csproj").write_text(project)
        jobs.append(("mm-gamecube-before-control", "mm-gamecube-before", [], 1))
    sdl_dll = args.sdl_dll.resolve()
    for name, flags, expected in (("mm-sdl-new", [], 0),
                                  ("mm-sdl-before-control", ["before"], 1),
                                  ("mm-sdl-before-b-control", ["before-b"], 1)):
        if not selected(name):
            continue
        if not sdl_dll.is_file():
            print(f"{name} SKIP: SDL2.dll missing at {sdl_dll}")
            continue
        profile = Path(tempfile.mkdtemp(prefix=name + "-", dir=work)) / "controller-profiles.json"
        jobs.append((name, "mm-sdl", [str(sdl_dll), str(profile), *flags], expected))
    if selected("controllers-setup-new"):
        if sdl_dll.is_file():
            jobs.append(("controllers-setup-new", "controllers", ["setup", str(sdl_dll)], 0))
        else:
            print(f"controllers-setup-new SKIP: SDL2.dll missing at {sdl_dll}")
    # lote FF (S20-H1, S20-H2): the Y panel's pick while engine partners play. Controls in their own file.
    jobs.append(("panelpick-new", "panelpick", [], 0))
    mutations += __import__("runpy").run_path(str(source / "panelpick_mutations.py"))["mutations"]()
    # lote GG: Terraria holds a fighter P1 (Shimmer) while engine partners play. Controls in their own file.
    jobs.append(("heldp1-new", "heldp1", [], 0))
    mutations += __import__("runpy").run_path(str(source / "heldp1_mutations.py"))["mutations"]()
    # lote A 2026-12-25 (doorrule): a door with furniture behind it swings the other way; the control is the one-way door of before.
    jobs.append(("doorrule-new", "doorrule", [key_common], 0))
    jobs.append(("doorreach-new", "doorreach", [], 0))
    jobs.append(("doorpartner-new", "doorpartner", [], 0))
    host_sources = {
        mod / "Common/UI/Hud/HudSystem.cs": ("HudSlotHost.cs", hud_host),
        mod / "Common/UI/Results/ResultsSystem.cs": ("ResultsSlotHost.cs", results_host),
    }
    # lot DD 2026-12-25: the camera-limit KO's two pictures (H3).
    dd = __import__("runpy").run_path(str(source / "dd_hosts.py"))
    host_sources[mod / "Common/Camera/CameraLimitSystem.cs"] = ("CamReachHost.cs", dd["camreach_host"])
    jobs.append(("camreach-new", "camreach", [], 0))
    # H5: two magnifier bubbles off the same part of the screen.
    host_sources[mod / "Common/UI/Hud/MagnifierSystem.cs"] = ("MagSepHost.cs", dd["magsep_host"])
    jobs.append(("magsep-new", "magsep", [], 0))
    mutations += [
        ("magsep-not-separated", "magsep", "Common/UI/Hud/MagnifierSystem.cs", "SeparateBubbles();", ""),
        ("magsep-push-order", "magsep", "Common/UI/Hud/HostMagnifierMath.cs", "if (order < 0f) push = -push;", "if (order > 0f) push = -push;"),
        ("magsep-old-arrow", "magsep", "Common/UI/Hud/HostMagnifierMath.cs",
         "b.ArrowRadians = MathF.Atan2(b.TargetHudY - b.HudY, b.TargetHudX - b.HudX);", ""),
    ]
    mutations += [
        ("camreach-unlimited-target", "camreach", "Common/Camera/CameraLimitSystem.cs", "double scale = asked / reach;", "double scale = 1.0;"),
        ("camreach-no-terraria-zoom", "camreach", "Common/Camera/CameraLimitSystem.cs",
         "Config?.ExplorationCamera != CameraConfig.ExplorationCameraKind.Terraria, asked,", "true, asked,"),
    ]
    # graves-1225: the Terrarian of a visit only (multiplayer, no engine) and the life after the panel's hand-over.
    jobs.append(("terravisit-new", "terravisit", [], 0))
    mutations += __import__("runpy").run_path(str(source / "terravisit_mutations.py"))["mutations"]()
    # S18 (2026-12-25): suites with their jobs and controls in their own files; their controls take the suite's arguments.
    control_args = {}
    for extra in ("worldedge_jobs.py", "bossbar_jobs.py", "resultsteam_jobs.py", "timeup_jobs.py", "loteoo_jobs.py"):
        extra_jobs, extra_mutations = __import__("runpy").run_path(str(source / extra))["register"](mod, work)
        jobs += extra_jobs
        mutations += extra_mutations
        control_args[extra_jobs[0][1]] = extra_jobs[0][2]
    # standinshield: the plain disc drawn while Melee's own shield effect cannot be (FighterDrawLayer.StandInShield.cs).
    jobs.append(("standinshield-new", "standinshield", [key_common], 0))
    control_args["standinshield"] = [key_common]
    shield = "Common/DrawLayers/FighterDrawLayer.StandInShield.cs"
    mutations += [
        ("standinshield-always", "standinshield", shield, "if (EffectsRenderer.DrawsMeleeShields)", "if (false)"),
        ("standinshield-lowered", "standinshield", shield, "if (!ShieldRule.IsRaised(true, st.FighterKind, st.ActionState, st.ShieldHealth))", "if (st.ShieldHealth <= 0f)"),
        ("standinshield-fixed-size", "standinshield", shield, "+ StandInShieldUnitsPerHealth * health)", ")"),
    ]
    for host, (file, render) in host_sources.items():
        (work / file).write_text(render(host.read_text(encoding="utf-8")), encoding="utf-8")
    jobs.append(("hud-boss-lives-new", "hud-boss-lives", [], 0))
    jobs.append(("results-forms-new", "results-forms", [], 0))
    mutations += [("door-one-way", "doorrule", "Common/Combat/DoorOpenRule.cs",
                   "=> open(direction) || open(-direction); // door-both", "=> open(direction); // door-both")]
    jobs.append(("renderbanks-new", "renderbanks", [], 0))
    mutations += [
        ("renderbanks-uncached", "renderbanks", "Common/Rendering/FxBankNames.cs", "i < _count && old.Index", "false && old.Index"),
        ("renderbanks-stale", "renderbanks", "Common/Rendering/FxBankNames.cs", "&& old.File3 == b.File3", ""),
    ]
    # Compile the renderer's decision, Entry and distance checks with headless host state.
    view = (mod / "Common/Rendering/FighterRenderer.cs").read_text()
    decision = view[view.index("private static bool DecideShows("):].split("\n\t\t}")[0] + "\n\t\t}"
    entry = view[view.index("public const int EntryActionState"):view.index("\n\n", view.index("private static bool HeldViewNear("))]
    (work / "DecideShows.cs").write_text("using System.Numerics; static partial class RenderViewTests {\n" + decision + "\n" + entry + "\n}")
    jobs.append(("renderview-new", "renderview", [], 0))
    cold = (work / "DecideShows.cs").read_text().replace("return HeldViewNear(p);", "return true;")
    (work / "ColdView.cs").write_text(cold)
    (work / "coldview.csproj").write_text((work / "renderview.csproj").read_text().replace("DecideShows.cs", "ColdView.cs"))
    jobs.append(("renderview-control", "coldview", [], 1))
    jobs.append(("collisionwindow-new", "collisionwindow", [], 0))
    mutations += [
        ("collisionwindow-rebuild", "collisionwindow", "Common/Engine/WindowPlanner.cs", "fresh && !near", "false && !near"),
        ("collisionwindow-stale", "collisionwindow", "Common/Engine/WindowPlanner.cs", "&& Current(m, classify)", ""),
        ("collisionwindow-allocate", "collisionwindow", "Common/Engine/WindowPlanner.cs", "var tiles = _byCount[Count];", "var tiles = new (int, int)[Count];"),
    ]
    jobs.append(("effectsload-new", "effectsload", [], 0))
    mutations += [
        ("effectsload-unlimited", "effectsload", "Common/Rendering/EffectsAssets.cs",
         "if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 1.5) break;", ""),
        ("effectsload-no-fallback", "effectsload", "Common/Rendering/EffectsAssets.cs",
         "if (!File.Exists(path))", "if (true)"),
    ]
    mutations += [("doorreach-farthest", "doorreach", "Common/Combat/WorldInteractSystem.cs",
                   "int first = (int)MathF.Floor(body.FeetX / 16f); // door-reach-first", "int first = last; // door-reach-first")]
    mutations += [("doorreach-hurtbox-rows", "doorreach", "Common/Combat/WorldInteractSystem.cs",
                   "(Math.Min(body.BoxY + body.BoxH, body.FeetY) - 1) / 16f); // door-reach-feet",
                   "(body.BoxY + body.BoxH - 1) / 16f); // door-reach-feet")]
    mutations += [("doorreach-step-is-wall", "doorreach", "Common/Combat/WorldInteractSystem.cs",
                   "!(y == bottom && IsStep(x, y)); // door-reach-step", "true; // door-reach-step")]
    # fix-1225-aa: a hatch opens through the block that covers it
    mutations += [("doorreach-hatch-covered", "doorreach", "Common/Combat/WorldInteractSystem.cs",
                   "if (cover == y && TryOpenDoor(x, y, direction, body, true)) return; // hatch-covered",
                   "if (TryOpenDoor(x, y, direction, body, true)) return; // hatch-covered")]
    mutations += [("doorpartner-facing-always", "doorpartner", "Common/Combat/WorldInteractSystem.cs",
                   "float direction = partner.ActionState is >= 15 and <= 17 or >= 20 and <= 22 ? partner.Facing : 0f;",
                   "float direction = partner.Facing;")]
    mutations += [("doorpartner-leader-only", "doorpartner", "Common/Combat/WorldInteractSystem.cs",
                   "OpenDoors(_partnerBody, in partner, direction); // door-partner",
                   "{ } // door-partner")]
    mutations += [
        ("hud-native-stocks", "hud-boss-lives", "Common/UI/Hud/HudSystem.cs",
         "int stocks = runLives ? BossRushSystem.LivesOf(slot) : hasMatch ? sm.StocksLeft : 1; // hud-run-lives",
         "int stocks = hasMatch ? sm.StocksLeft : 1; // hud-run-lives"),
        ("hud-release-forgets-match", "hud-boss-lives", "Common/UI/Hud/HudSystem.cs",
         "if (joined)", "if (true)"),
        ("hud-release-restarts-others", "hud-boss-lives", "Common/UI/Hud/HudSystem.cs",
         "_creationPending = false; // hud-release-joined", "{ } // hud-release-joined"),
        ("hud-drop-ko-row", "hud-boss-lives", "Common/UI/Hud/HudSystem.cs",
         "if (runLives && !hasMatch) // hud-keep-ko-row", "if (false) // hud-keep-ko-row"),
    ]
    mutations += [
        ("results-local-form", "results-forms", "Common/UI/Results/ResultsSystem.cs",
         "MtbFighterState st = slot == 0 ? s.State : s.OtherStates[slot]; // results-read-form-slot",
         "MtbFighterState st = slot == 0 ? s.State : default; // results-read-form-slot"),
        ("results-forget-form", "results-forms", "Common/UI/Results/ResultsSystem.cs",
         "LastForms[port] = form; // results-remember-form", "{ } // results-remember-form"),
    ]
    # lab_jobs.py (the CPU autotest and the personal debug tools) stays in the development repo: the published tree does not carry it.
    lab_path = source / "lab_jobs.py"
    lab = __import__("runpy").run_path(str(lab_path)) if lab_path.is_file() else None
    if lab:
        lab["add"](jobs, mutations, args, source, mod, work, root, key_common)
    for name, suite, relative, before, after in mutations:
        if not selected(name + "-control"):
            continue
        original = mod / relative
        if not lab and not original.is_file():
            print(name, "skipped: the published tree does not carry", relative)
            continue
        code = original.read_text(encoding="utf-8") if original in host_sources else original.read_text()
        if before not in code:
            raise RuntimeError("Mutation no longer matches: " + name)
        mutant = work / (name + ".mutant.cs")
        code = code.replace(before, after)
        if original in host_sources:
            include, render = host_sources[original]
            mutant.write_text(render(code), encoding="utf-8")
        else:
            mutant.write_text(code)
            include = original.as_posix()
        project = (work / (suite + ".csproj")).read_text().replace(include, mutant.as_posix())
        # the Boss Rush suite names its BossRush folder through a property: that file's include is swapped for the mutant
        project = project.replace("$(BossRushDir)/" + original.name, mutant.as_posix()) if relative.startswith("Common/BossRush/") else project
        if mutant.as_posix() not in project:
            raise RuntimeError("Project mutation did not link: " + name)
        # a suite in a subfolder (Boss Rush) keeps its relative files: its mutant project sits next to it and runs from there
        target = (work / suite).parent / (name + ".csproj")
        target.write_text(project)
        jobs.append((name + "-control", target.relative_to(work).with_suffix("").as_posix(), hole_args if suite.startswith("holebridge") else ks_args if suite == "kirbystuck" else control_args.get(suite, []), 1))
    if args.engine_dll:   # the rule before, against the real engine: it must give up on the five parts copies
        jobs.append(("kbcopy-no-parts-engine-control", "kbcopy-no-parts", ["engine", str(args.engine_dll.resolve()), str(args.files.resolve())], 1))
    failed = lab["checks"](args, source, work) if lab else False
    if args.only:
        jobs = [j for j in jobs if any(w in j[0] for w in args.only)]
    if not os.path.isdir(os.environ.get("TERRASMASH_TEST_DATA") or ""):
        left = [j[0] for j in jobs if j[0] in NEEDS_DATA_CONTROLS]
        jobs = [j for j in jobs if j[0] not in NEEDS_DATA_CONTROLS]
        if left:
            print("TEST SKIP", len(left), "mutation controls need TERRASMASH_TEST_DATA:", " ".join(left))
    if not boss_fixture_ok and any(j[1].startswith("bossrush/") for j in jobs):
        raise FileNotFoundError("Boss Rush requires the existing private Calamity fixture: " + str(fixture))
    if not lab:  # the published tree leaves some suites' sources out: say so instead of failing to compile them
        def carried(project):
            text = (work / (project + ".csproj")).read_text()
            here = (work / (project + ".csproj")).parent
            return all((here / i).is_file() for i in re.findall(r'<(?:Compile|EmbeddedResource) Include="([^"*$]+)"(?! *Condition="[^"]*Exists)', text))
        left = [j[0] for j in jobs if not carried(j[1])]
        jobs = [j for j in jobs if j[0] not in left]
        if left:
            print("TEST SKIP", len(left), "jobs whose sources the published tree does not carry:", " ".join(left))
    skipped = []  # jobs that printed TEST SKIP: a check that needs the player's own tables or assets did not run
    for name, project, params, expected in jobs:
        result = subprocess.run(["dotnet", "run", "--project", str(work / (project + ".csproj")),
                                 "-c", "Release", "--", *params], cwd=boss_work if project.startswith("bossrush/") else work,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        (work / (name + ".out")).write_bytes(result.stdout)
        output = result.stdout.decode(errors="replace").strip().splitlines()
        print(name, "exit", result.returncode, "expected", expected, output[-1] if output else "EMPTY")
        failed |= result.returncode != expected or not any("TEST" in line for line in output)
        if any("TEST SKIP" in line for line in output):
            skipped.append(name)
    print("Skipped checks in", len(skipped), "jobs:", " ".join(skipped) if skipped else "none")
    print("Private results:", work)
    return int(failed)


if __name__ == "__main__":
    raise SystemExit(main())
