# SPDX-License-Identifier: GPL-3.0-or-later
"""Task ans-grab: run the three native harnesses (GrabSeamTest, SwallowSeamTest, DeflectSeamTest) on the integrated MTB v2.47
DLL, entirely inside a private product-builds directory (never in the worktree, never in ModSources, nothing installed).

The DLL and its map are COPIED from product-builds/d2d-reflect/native (never rebuilt); TERRASMASH_FILES is only read.
The harness sources stay untouched in native-patch/harness: they are copied to <work>/harness/<name>, with
  - the exact-minor pins of the older seams (44, 46) retargeted to 47 (v2.47 carries every older seam);
  - this task's extra checks added (AnswersGrabChecks.cs, AnswersSwallowChecks.cs, AnswersNativeChecks.cs, in this folder),
    called after each harness's own checks; GrabSeamTest also links the mod's real NpcGrabPolicy.cs and lets GrabCase take
    the percent the host asks for.
Usage: python run_answers_native.py --work <private-product-builds-dir>
Exit code 0 = every harness passed every check.
"""
from pathlib import Path
import argparse
import os
import shutil
import subprocess


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--work", type=Path, required=True)
    parser.add_argument("--only", choices=["GrabSeamTest", "SwallowSeamTest", "DeflectSeamTest"])
    args = parser.parse_args()
    repo = Path(__file__).resolve().parents[3]
    here = Path(__file__).resolve().parent
    out = args.work.resolve()
    if out.is_relative_to(repo) or "ModSources" in out.parts or "Mods" in out.parts:
        parser.error("Use a private product-builds directory outside the worktree, ModSources and Mods")
    files = os.environ.get("TERRASMASH_FILES") or ""
    if not files:
        print("SKIP run_answers_native: TERRASMASH_FILES is unset. TEST SKIP")
        return 0
    (out / "native").mkdir(parents=True, exist_ok=True)
    for name in ["melee_core.dll", "melee_core.dll.map"]:
        shutil.copy2(out.parent / "d2d-reflect/native" / name, out / "native" / name)
    extra = {"GrabSeamTest": "AnswersGrabChecks.cs", "SwallowSeamTest": "AnswersSwallowChecks.cs", "DeflectSeamTest": "AnswersNativeChecks.cs"}
    failed = False
    for name in ["GrabSeamTest", "SwallowSeamTest", "DeflectSeamTest"]:
        if args.only and name != args.only:
            continue
        src = repo / "native-patch/harness" / name
        dest = out / "harness" / name
        dest.mkdir(parents=True, exist_ok=True)
        for file in src.iterdir():
            if file.suffix not in [".cs", ".csproj"]:
                continue
            text = file.read_text(encoding="utf-8-sig")
            text = text.replace("../../../source/", (repo / "source").as_posix() + "/")
            if name in ("GrabSeamTest", "SwallowSeamTest"):
                minor = "44" if name == "GrabSeamTest" else "46"
                text = text.replace("ABI minor is " + minor, "ABI minor is 47").replace("s.Abi2.Reserved0 == " + minor, "s.Abi2.Reserved0 == 47")
            if name == "GrabSeamTest" and file.name == "Program.cs":
                text = text.replace("static class Program", "static partial class Program")
                text = text.replace("try { Run(s, baseDll); }", "try { Run(s, baseDll); AnswerChecks(s); }")
                text = text.replace("out int catchFrame)\n", "out int catchFrame, float initialPercent = Percent)\n")
                text = text.replace("var g = From(in h, st.Frame, action, x, 0f);", "var g = From(in h, st.Frame, action, x, 0f); g.Percent = initialPercent;")
            if name == "SwallowSeamTest" and file.name == "Driver.cs":
                text = text.replace("try { Run(s, baseDll); }", "try { Run(s, baseDll); AnswerChecks(s); }")
            if name == "DeflectSeamTest" and file.name == "Checks.cs":
                text = text.replace("Managed(s, baseDll);", "Managed(s, baseDll); AnswerChecks(s);")
            if file.suffix == ".csproj":
                include = '<Compile Include="' + extra[name] + '" />'
                if name == "GrabSeamTest":
                    for relative in ["Common/Combat/NpcGrabPolicy.cs", "Common/Engine/Native.GrabSeam.cs"]:
                        path = (repo / "source" / relative).as_posix()
                        if path not in text:
                            include += '<Compile Include="' + path + '" />'
                text = text.replace("</ItemGroup>", include + "</ItemGroup>", 1)
            (dest / file.name).write_text(text, encoding="utf-8")
        shutil.copy2(here / extra[name], dest / extra[name])
        hooked = dest / ("Program.cs" if name == "GrabSeamTest" else "Driver.cs" if name == "SwallowSeamTest" else "Checks.cs")
        if "AnswerChecks(s)" not in hooked.read_text(encoding="utf-8"):
            print(name, "could not hook AnswerChecks into", hooked.name, flush=True)
            failed = True
            continue
        with (dest / "run.log").open("w", encoding="utf-8") as log:
            result = subprocess.run(["dotnet", "run", "--project", str(dest / (name + ".csproj")), "-c", "Release", "--",
                                     "--dll", str(out / "native/melee_core.dll"), "--files", files,
                                     "--out", str(out / "harness-results")],
                                    cwd=dest, stdout=log, stderr=subprocess.STDOUT)
        lines = (dest / "run.log").read_text(encoding="utf-8", errors="replace").strip().splitlines()
        print(name, "exit", result.returncode, lines[-1] if lines else "EMPTY", flush=True)
        failed |= result.returncode != 0
    return int(failed)


if __name__ == "__main__":
    raise SystemExit(main())
