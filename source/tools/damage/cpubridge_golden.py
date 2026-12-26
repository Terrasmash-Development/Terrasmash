# SPDX-License-Identifier: GPL-3.0-or-later
"""Makes tools/damage/fixtures/cpubridge_base_journal.txt, the golden file of the cpubridge suite.

The suite drives the REAL hit bridge (HitBridge.cs, HitBridgeDummies.cs and the files they call) through scripted scenarios and writes a
journal of every Terraria effect, mod call and native call it made. The golden file is that journal for the sources BEFORE the TerrasmashCpuEnemies
option existed. With the option off, the journal of the current sources must be that file, byte for byte (suite job cpubridge-new).

  python cpubridge_golden.py --base <git commit or a source directory> [--out fixtures/cpubridge_base_journal.txt]

--base takes a git commit of this repository (the last one before the option: the parent of the first cpu-enemies-p1 commit) or the `source`
directory of an extracted copy of it. The driver and the Terraria / mod substitutes are the current ones; only the code under test is the base's,
and the project is the suite's own with the includes of files the base does not have (CpuEnemyPolicy.cs, the Gates) dropped and BASE defined.
Run it from the PowerShell tool or a shell; it builds in a temp directory and writes nothing in the mod tree except --out.
"""
import argparse
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

ap = argparse.ArgumentParser()
ap.add_argument("--base", required=True)
ap.add_argument("--out", type=Path)
a = ap.parse_args()
here = Path(__file__).resolve().parent
mod = here.parents[1]
out = (a.out or here / "fixtures" / "cpubridge_base_journal.txt").resolve()
tmp = Path(tempfile.mkdtemp(prefix="cpubridge-golden-"))
try:
    base = Path(a.base)
    if not base.is_dir():
        repo = subprocess.run(["git", "rev-parse", "--show-toplevel"], cwd=here, stdout=subprocess.PIPE, check=True).stdout.decode().strip()
        subprocess.run(["git", "archive", a.base, "source", "-o", str(tmp / "base.tar")], cwd=repo, check=True)
        (tmp / "base").mkdir()
        subprocess.run(["tar", "-xf", str(tmp / "base.tar"), "-C", str(tmp / "base")], check=True)
        base = tmp / "base" / "source"
    base = base.resolve()
    work = tmp / "work"
    work.mkdir()
    (work / "Directory.Build.props").write_text(
        "<Project><PropertyGroup><BaseIntermediateOutputPath>obj/$(MSBuildProjectName)/</BaseIntermediateOutputPath>"
        "<BaseOutputPath>bin/$(MSBuildProjectName)/</BaseOutputPath></PropertyGroup></Project>")
    for f in here.glob("CpuBridge*.cs"):
        shutil.copy2(f, work / f.name)
    text = (here / "cpubridge.csproj").read_text().replace("../../", base.as_posix() + "/")

    def keep(m):
        path = m.group(1)
        return m.group(0) if Path(path).exists() or not path.startswith(base.as_posix()) else ""

    text = re.sub(r'[ \t]*<(?:Compile|EmbeddedResource) Include="([^"]+)"[^>]*/>[ \t]*\r?\n', keep, text)
    text = text.replace("<NoWarn>", "<DefineConstants>BASE</DefineConstants><NoWarn>")
    (work / "cpubridge.csproj").write_text(text)
    r = subprocess.run(["dotnet", "run", "--project", str(work / "cpubridge.csproj"), "-c", "Release", "--", "--write", str(out)],
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    print(r.stdout.decode("utf-8", "replace")[-3000:])
    sys.exit(r.returncode)
finally:
    shutil.rmtree(tmp, ignore_errors=True)
