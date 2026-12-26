# SPDX-License-Identifier: GPL-3.0-or-later
"""Nana fix (2026-10-22): run the partner-coverage suite from a private directory (never the mod project, never ModSources),
then its mutants. Each mutant puts one old behaviour back and must FAIL. Grok review (same day): the suite also runs the streamer's
brain (WindowPlanner) for hundreds of ticks, with the box cap, the lead, the retry cadence, the log gate and timing assertions."""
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
project = (source / "nanacover.csproj").read_text(encoding="utf-8")
project = re.sub(r'Include="([^" ]+\.cs)"', lambda m: 'Include="' + (source / m[1]).resolve().as_posix() + '"', project)
streamer = (mod / "Common/Engine/TileCollisionWorld.cs").resolve()
driver = (mod / "Common/Engine/EngineDriver.cs").resolve()
planner = (mod / "Common/Engine/WindowPlanner.cs").resolve()


def project_dir(name, text):
    dest = work / name
    dest.mkdir(exist_ok=True)
    (dest / "nanacover.csproj").write_text(text, encoding="utf-8")


project_dir("nanacover", project)
jobs = [("unit", "nanacover", [], 0), ("glue", "nanacover", ["glue", str(streamer), str(driver), str(planner)], 0)]
# "unit" mutants are compiled into a copy of the suite; "glue" mutants are read as text by the glue check.
mutations = [
    # The partners' 8 x 8 support before a main's ring shrinks: without it Popo's ring shrinks for busy terrain around Nana.
    ("support-off", "unit", "Common/Engine/LocalCollisionWindows.cs",
     "if (m == null && partners.Length > 0 && radius > MinRadius)", "if (false && m == null && partners.Length > 0 && radius > MinRadius)"),
    # The supports on top of the tile cap: without it four Ice Climbers apart shrink every Popo's ring to 30.
    ("allowance-off", "unit", "Common/Engine/LocalCollisionWindows.cs",
     "if (count > MaxSampledTiles + partners.Length * SupportTiles) {", "if (count > MaxSampledTiles) {"),
    # A dead or sleeping Nana gets no window.
    ("dead-covered", "unit", "Common/Engine/LocalCollisionWindows.cs",
     " && !(actionState >= 0 && actionState <= 11);", ";"),
    # The partners' feet in the step-ramp keep-out.
    ("keepout-off", "glue", "Common/Engine/TileCollisionWorld.cs",
     "TileCollision.KeepOut.Add((TileCollision.UnitsToPxX(ps.PosX, m.OriginPxX), TileCollision.UnitsToPxY(ps.PosY, m.OriginPxY)));",
     "TileCollision.KeepOut.TrimExcess();"),
    # The planner's window with the partners (the bug: the mains only).
    ("window-off", "glue", "Common/Engine/WindowPlanner.cs",
     "mesh = LocalCollisionWindows.Build(span, partners, classify, m.OriginPxX, m.OriginPxY, out why, input.LeadX, input.LeadY);",
     "mesh = LocalCollisionWindows.Build(span, classify, m.OriginPxX, m.OriginPxY, out why);"),
    # Grok review. The box cap back to the old 4 M cells: a Nana thousands of tiles away is built (tens of ms) instead of left out.
    ("cap-off", "unit", "Common/Engine/LocalCollisionWindows.cs",
     "public const int MaxPartnerBoundingTiles = 250_000;", "public const int MaxPartnerBoundingTiles = 4 * 1024 * 1024;"),
    # The local ring without its lead (a Nana alive costs Popo the lead a lone Popo's window has).
    ("lead-off", "unit", "Common/Engine/LocalCollisionWindows.cs",
     "dy = ClampLead(leadY, ry0, TileCollision.WindowMarginY(2 * ry0));", "dy = 0;"),
    ("lead-unclamped", "unit", "Common/Engine/LocalCollisionWindows.cs",
     "return Math.Clamp(lead, Math.Min(0, m - half + 1), Math.Max(0, half - m));", "return lead;"),
    # The partners tried at every rebuild (no retry cadence).
    ("cadence-off", "unit", "Common/Engine/WindowPlanner.cs",
     "return !LeftOut || now - LeftOutAt >= RetryTicks;", "return true;"),
    # Every window move writes its line.
    ("gate-off", "unit", "Common/Engine/WindowPlanner.cs",
     "if (!_any || now - _last >= EveryTicks)", "if (true)"),
    # EngineDriver's reload without the cadence (glue).
    ("reload-cadence-off", "glue", "Common/Engine/EngineDriver.cs",
     "ReloadPartners.Count > 0 && TileCollisionStreaming.Cadence.MayTry(ReloadPartners.Count, Main.GameUpdateCount)", "ReloadPartners.Count > 0"),
    # EngineDriver's own reload with the partners.
    ("reload-off", "glue", "Common/Engine/EngineDriver.cs",
     "TileCollisionStreaming.ReadPartners(_session, ReloadPartners);", "ReloadPartners.Clear();"),
]
for name, kind, relative, before, after in mutations:
    original = (mod / relative).resolve()
    code = original.read_bytes().decode("utf-8")
    if code.count(before) != 1:
        raise SystemExit("Mutation no longer matches exactly once: " + name)
    mutant = work / (name + ".mutant.cs")
    mutant.write_bytes(code.replace(before, after, 1).encode("utf-8"))
    if kind == "unit":
        if original.as_posix() not in project:
            raise SystemExit("Project mutation did not link: " + name)
        project_dir(name, project.replace(original.as_posix(), mutant.resolve().as_posix()))
        jobs.append((name + "-control", name, [], 1))
    else:
        files = [str(mutant) if f == original else str(f) for f in (streamer, driver, planner)]
        jobs.append((name + "-control", "nanacover", ["glue", *files], 1))
failed = False
for name, project_name, args, expected in jobs:
    result = subprocess.run(["dotnet", "run", "--project", str(work / project_name / "nanacover.csproj"), "--", *args],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    (work / (name + ".log")).write_bytes(result.stdout)
    print(name, "exit", result.returncode, "expected", expected, flush=True)
    failed |= result.returncode != expected
raise SystemExit(int(failed))
