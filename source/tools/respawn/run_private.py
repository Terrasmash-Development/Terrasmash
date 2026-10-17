# SPDX-License-Identifier: GPL-3.0-or-later
"""Compile only private copies; run the actual respawn logic and the combined native camera regression."""
import argparse
import re
import subprocess
from pathlib import Path

p = argparse.ArgumentParser()
p.add_argument("--work", required=True, type=Path)
p.add_argument("--dll", required=True, type=Path)
p.add_argument("--files", required=True, type=Path)
p.add_argument("--baseline", required=True, type=Path)
a = p.parse_args()
source = Path(__file__).resolve().parent
work = a.work.resolve()
if work == source or work.is_relative_to(source.parents[1]):
    p.error("Use a private output outside the source tree")
work.mkdir(parents=True, exist_ok=True)
for name in ("respawn", "deadfocus"):
    dest = work / name
    dest.mkdir(exist_ok=True)
    project = (source / (name + ".csproj")).read_text(encoding="utf-8")
    project = re.sub(r'Include="([^" ]+\.cs)"', lambda m: 'Include="' + (source / m[1]).resolve().as_posix() + '"', project)
    (dest / (name + ".csproj")).write_text(project, encoding="utf-8")
mod = source.parents[1]
# g32: each new rule must fail when put back. The respawn suite asserts mode 1, the pending bound and Percent KO.
mutations = [
    ("g32-mode2", "Common/Terrasmash/TerrasmashModes.cs", "anchorActive || cameraLimitActive ? 1u : 2u", "anchorActive ? 1u : 2u"),
    ("g32-pending-forever", "Common/Terrasmash/TerrasmashModes.cs", "maxHoldFrames <= 0 ? 0 : 180 + maxHoldFrames", "0"),
    ("g32-stamina-only", "Common/Terrasmash/TerrasmashModes.cs", "&& (staminaRules || percentRules)", "&& staminaRules"),
    # g50: the three respawn rules fail when put back. The suite respawns only after the wait, at the nearest living player, or on the spawn platform.
    ("g50-skip-wait", "Common/Terrasmash/LocalRespawn.cs", "if (engineKo[slot] && !due) continue;", "if (false && engineKo[slot] && !due) continue;"),
    ("g50-farthest", "Common/Terrasmash/LocalRespawn.cs", "if (dist < nearestDist)", "if (best < 0 || dist > nearestDist)"),
    ("g50-corpse", "Common/Terrasmash/LocalRespawn.cs", "alonePlatform()", "(states[slot].PosX, states[slot].PosY)"),
    ("g50-blast-not-dead", "Common/Terrasmash/LocalRespawn.cs", "DownAction(actionState)", "false"),
    # g65: the platform is Melee's 45 u, not the old 8-tile pixel. Putting that pixel back must fail.
    # g65b: placement and the camera-limit acceptance both read PlatformPoint, so this also puts the acceptance height back.
    ("g65-platform-8", "Common/Terrasmash/LocalRespawn.cs",
     "SpawnHeight.AboveGround(TileCollision.PxToUnitsY(feet.Y, originY), SpawnHeight.PlatformUnits)",
     "TileCollision.PxToUnitsY(SafeSpawnFinder.PlatformPixel(feetX, feetY).Y, originY)"),
    # g65b: a low cave must clamp the deadline lift. Forcing the full 45 u buries the body.
    ("g65b-cave", "Common/Terrasmash/LocalRespawn.cs",
     "float liftPx = MathF.Min(wantPx, MathF.Max(0f, free - bodyPx));",
     "float liftPx = wantPx;"),
    # g65b: the air check is the body above the 45 u platform. The old 8-tile clearance accepts a ceiling there.
    ("g65b-clearance", "Common/Terrasmash/SafeSpawnFinder.cs",
     "public static int ClearanceHeight => PlatformClearTiles + BodyHeight;",
     "public static int ClearanceHeight => PlatformLiftTiles + BodyHeight;"),
    # g65c: a low ceiling on the no-partner platform must not bury the body. Putting the raw feet + 45 back must fail.
    ("g65c-alone-solid", "Common/Terrasmash/LocalRespawn.cs",
     "if (!TryAlonePlatform(world, originX, originY, aloneAt.Value.X, aloneAt.Value.Y, out float ay)) continue;",
     "float ay = aloneAt.Value.Y; if (ay < float.NegativeInfinity) continue;"),
]
respawn_project = (work / "respawn" / "respawn.csproj").read_text(encoding="utf-8")
jobs = [
    ("respawn", "respawn", [], 0),
    ("deadfocus", "deadfocus", ["--dll", str(a.dll), "--files", str(a.files), "--mode", "native", "--parity-base", str(a.baseline)], 0),
    ("deadfocus-control", "deadfocus", ["--dll", str(a.baseline), "--files", str(a.files), "--mode", "native"], 1),
]
for name, relative, before, after in mutations:
    original = (mod / relative).resolve()
    code = original.read_text(encoding="utf-8")
    if before not in code:
        raise SystemExit("Mutation no longer matches: " + name)
    mutant = work / (name + ".mutant.cs")
    mutant.write_text(code.replace(before, after, 1), encoding="utf-8")
    if original.as_posix() not in respawn_project:
        raise SystemExit("Project mutation did not link: " + name)
    dest = work / name
    dest.mkdir(exist_ok=True)
    (dest / (name + ".csproj")).write_text(respawn_project.replace(original.as_posix(), mutant.resolve().as_posix()), encoding="utf-8")
    jobs.append((name + "-control", name, [], 1))
failed = False
for name, project, args, expected in jobs:
    result = subprocess.run(["dotnet", "run", "--project", str(work / project / (project + ".csproj")), "--", *args], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    (work / (name + ".log")).write_bytes(result.stdout)
    print(name, "exit", result.returncode, "expected", expected, flush=True)
    failed |= result.returncode != expected
raise SystemExit(int(failed))
