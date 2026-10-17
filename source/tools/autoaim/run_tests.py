# SPDX-License-Identifier: GPL-3.0-or-later
"""Copy the three headless test projects privately and run them against live source links.
No Terraria/tModLoader/Dolphin process is launched. No mod packaging targets are imported.
"""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess

p = argparse.ArgumentParser()
p.add_argument("--work", required=True)
p.add_argument("--dll", required=True)
p.add_argument("--old-dll", required=True)
p.add_argument("--files", required=True)
args = p.parse_args()
root = Path(__file__).resolve().parents[2]
work = Path(args.work).resolve()
if work == root or root in work.parents:
    raise SystemExit("Test workspace must be outside the live mod")
installed = [Path(p) for p in os.environ.get("MELEE_WATCH", "").split(os.pathsep) if p]
def hashes():
    return [hashlib.md5(path.read_bytes()).hexdigest() if path.is_file() else "absent" for path in installed]
before = hashes()
shutil.copytree(Path(__file__).parent, work, dirs_exist_ok=True,
    ignore=shutil.ignore_patterns("bin", "obj", "__pycache__"))
for file in work.rglob("*.csproj"):
    text = file.read_text().replace("../../../Common/", root.as_posix() + "/Common/")
    text = text.replace("../../Common/", root.as_posix() + "/Common/")
    text = text.replace("../../../Localization/", root.as_posix() + "/Localization/")
    if "BuildMod" in text or "tModLoader.targets" in text:
        raise SystemExit("Unexpected mod-packaging target in a headless test")
    file.write_text(text)
def run(name, project, extra=(), expected=0):
    with (work / (name + ".log")).open("w", encoding="utf-8") as log:
        r = subprocess.run(["dotnet", "run", "--project", str(work / project), "-c", "Release", "--", *extra],
            stdout=log, stderr=subprocess.STDOUT)
    (work / (name + ".exit")).write_text(str(r.returncode))
    print(f"{name}: exit {r.returncode}, expected {expected}; {work / (name + '.log')}")
    if r.returncode != expected:
        raise RuntimeError(name + " failed")
try:
    run("targeting", "AutoAimTests.csproj")
    run("glue", "Glue/Glue.csproj")
    run("transitions", "Transitions/Transitions.csproj")
    run("native", "Native/NativeAngles.csproj", (args.dll, args.files))
    run("native-old-control", "Native/NativeAngles.csproj", (args.old_dll, args.files, "old"), 1)
finally:
    after = hashes()
    if after != before:
        raise RuntimeError("Installed user hashes changed")
    print("Installed user hashes unchanged: " + ", ".join(after))
