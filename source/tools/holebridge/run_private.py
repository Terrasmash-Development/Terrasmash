# SPDX-License-Identifier: GPL-3.0-or-later
"""1-tile hole bridges (2026-10-22): run the holebridge suite from a private directory (never the mod project, never ModSources),
then its mutants. Each mutant puts one rule back and must FAIL, still compile, and print a line containing TEST.
Release, so the Build cost check is the one the brief measures. The coordinator runs this; the implementer does not."""
import argparse
import re
import subprocess
from pathlib import Path

p = argparse.ArgumentParser()
p.add_argument("--work", required=True, type=Path)
a = p.parse_args()
source = Path(__file__).resolve().parent
mod = source.parents[1]
work = a.work.resolve()
if work == mod or work.is_relative_to(mod):
    p.error("Use a private output outside the source tree")
work.mkdir(parents=True, exist_ok=True)
project = (source / "holebridge.csproj").read_text(encoding="utf-8")
project = re.sub(r'Include="([^" ]+\.cs)"', lambda m: 'Include="' + (source / m[1]).resolve().as_posix() + '"', project)


def project_dir(name, text):
    dest = work / name
    dest.mkdir(exist_ok=True)
    (dest / "holebridge.csproj").write_text(text, encoding="utf-8")


project_dir("holebridge", project)
fixture = (mod / "tools" / "fire" / "fixtures" / "mesh_install_events.txt").as_posix()
suite_args = [fixture, (mod / "Common" / "Engine" / "EngineSession.cs").as_posix(), (mod / "Common" / "Engine" / "EngineDriver.cs").as_posix()]
jobs = [("holebridge", "holebridge", suite_args, 0)]
# Each 'before' is one string in Common/Engine/TileCollision.cs. The mutant still compiles and the suite exits 1.
mutations = [
    ("order", "Common/Engine/TileCollision.cs",
     "bool gapBeforeRamps = true; // hb-order", "bool gapBeforeRamps = false; // hb-order"),
    ("trim", "Common/Engine/TileCollision.cs",
     "bool trimHoleWalls = true; // hb-trim", "bool trimHoleWalls = false; // hb-trim"),
    ("width", "Common/Engine/TileCollision.cs",
     "int maxTiles = requested; // hb-width", "int maxTiles = 2; // hb-width"),
    ("defer", "Common/Engine/TileCollision.cs",
     "bool deferGap = true; // hb-defer", "bool deferGap = false; // hb-defer"),
    ("installed", "Common/Engine/TileCollision.cs",
     "bool fresh = held == null || Array.BinarySearch(held, key) < 0; // hb-installed",
     "bool fresh = true; // hb-installed"),
    ("half", "Common/Engine/TileCollision.cs",
     "bool halfTileRims = true; // hb-half", "bool halfTileRims = false; // hb-half"),
    ("deeper", "Common/Engine/TileCollision.cs",
     "bool deeperThanRims = true; // hb-deeper", "bool deeperThanRims = false; // hb-deeper"),
    ("both-plat", "Common/Engine/TileCollision.cs",
     "bool bothPlatforms = !solidL && !solidR; // hb-both-plat",
     "bool bothPlatforms = !(solidL && solidR); // hb-both-plat"),
    ("join", "Common/Engine/TileCollision.cs",
     "bool joinRims = true; // hb-join", "bool joinRims = false; // hb-join"),
    # a floor under a platform is not a rim (the first build-check run: the mixed-rim scenes made a second bridge under the platform)
    ("covered", "Common/Engine/TileCollision.cs",
     "return col >= 0 && row >= 0 && col < w && row < h && IsPlatformShape(grid[col, row]);", "return false;"),
    # the install event of the lab analyser (Sol review, round 2): no event / the same arrays written again / the waiting holes left out / no frame
    ("slot-silent", "Common/Engine/MeshSlot.cs",
     "_log?.Invoke()?.Invoke(value.InstallEvent(_frame?.Invoke() ?? 0));", ";"),
    ("slot-dedupe", "Common/Engine/MeshSlot.cs",
     "if (old != null && value.Hash != 0 && value.Hash == old.Hash)", "if (false)"),
    ("slot-waiting", "Common/Engine/TileCollision.cs",
     "+ (DeferredGaps > 0 ? $\", {DeferredGaps} waiting for a fighter to leave the hole{FormatSpans(DeferredGapSpans)}\" : \"\");", ";"),
    ("slot-frame", "Common/Engine/TileCollision.cs",
     "public string InstallEvent(uint frame) => $\"[engine] mesh installed: {GapBody()}; f={frame}\";", "public string InstallEvent(uint frame) => $\"[engine] mesh installed: {GapBody()}\";"),
]
for name, relative, before, after in mutations:
    original = (mod / relative).resolve()
    code = original.read_bytes().decode("utf-8")
    if code.count(before) != 1:
        raise SystemExit("Mutation no longer matches exactly once: " + name)
    mutant = work / (name + ".mutant.cs")
    mutant.write_bytes(code.replace(before, after, 1).encode("utf-8"))
    if original.as_posix() not in project:
        raise SystemExit("Project mutation did not link: " + name)
    project_dir(name, project.replace(original.as_posix(), mutant.resolve().as_posix()))
    jobs.append((name + "-control", name, suite_args, 1))
failed = False
for name, project_name, args, expected in jobs:
    result = subprocess.run(
        ["dotnet", "run", "--project", str(work / project_name / "holebridge.csproj"), "-c", "Release", "--", *args],
        stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    (work / (name + ".log")).write_bytes(result.stdout)
    text = result.stdout.decode(errors="replace")
    print(name, "exit", result.returncode, "expected", expected, flush=True)
    failed |= result.returncode != expected or "TEST" not in text
raise SystemExit(int(failed))
