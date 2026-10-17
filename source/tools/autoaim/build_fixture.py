# SPDX-License-Identifier: GPL-3.0-or-later
"""Build the production article-launch fixture in a private directory using WSL's MinGW toolchain.

Usage (WSL): python3 build_fixture.py --core <core-tree> --out <private-fixture>
The core must already be built. Does not compile, change or package the mod or installed DLL.
"""
import argparse
from pathlib import Path
import re
import shlex
import shutil
import subprocess

p = argparse.ArgumentParser()
p.add_argument("--core", required=True)
p.add_argument("--out", required=True)
args = p.parse_args()
core, out = Path(args.core).resolve(), Path(args.out).resolve()
workspace = Path(__file__).resolve().parents[2]
if out == workspace or workspace in out.parents:
    raise SystemExit("Output must be outside the live mod workspace")
out.mkdir(parents=True, exist_ok=True)
source = Path(__file__).with_name("launch_fixture.c")
code = (core / "src/mtb_items.c").read_text()
kinds = set(re.findall(r"case (It_Kind_\w+):", code.split("static int aim_kind")[1].split("static struct aim_launch*")[0]))
fixture = source.read_text()
covered = set(re.findall(r"It_Kind_\w+", fixture.split("int kinds[]={")[1].split("};")[0]))
if kinds != covered:
    raise SystemExit(f"Fixture coverage differs: missing {kinds - covered}, extra {covered - kinds}")
shutil.copy2(source, out / "fixture.c")
line = next(l for l in (core / "build/cmds.txt").read_text().splitlines() if l.startswith("GAME\t"))
flags = shlex.split(line.split("\t")[3])
for name, extra in [("launch-fixture-new", []), ("launch-fixture-old", ["-DOLD_CODE=1"])]:
    command = ["x86_64-w64-mingw32-gcc", *flags, *extra, "-ffunction-sections", "-fdata-sections",
        "-I" + str(core / "src"), str(out / "fixture.c"), "-Wl,--gc-sections",
        str(core / "build/msl_trig.o"), str(core / "build/ppc_fma.o"), "-static", "-o", str(out / (name + ".exe"))]
    subprocess.run(command, check=True)
print(f"Built both fixtures outside the mod; {len(kinds)} article kinds; run the new exe on Windows (expected 0), old exe (expected 1)")
