# SPDX-License-Identifier: GPL-3.0-or-later
"""core/camera_reference_src.py -- copy camera.c from this build and add two callbacks.
Anchors are pins cam_sig and cam_aft. The camera text is read from the clone and
from game_fma's patched copy. usage: python3 -I camera_reference_src.py [--verify] <root> <build> <core>
"""
import os, sys, re, subprocess, shlex
from pathlib import Path
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pinloc

verify, args = pinloc.parse_args(sys.argv, 3)
root, b, c = map(Path, args)
sig = pinloc.need(str(root), "cam_sig").raw
aft = pinloc.need(str(root), "cam_aft").raw
s = (b / "game_fma/camera.c").read_text()
names = set(re.findall(r"\b((?:Camera_|fn_8002F360|fn_800301D0|mtbx_game_camera)\w*)\s*\(", s))
names.update(re.findall(r"\b(?:fn_800\w+|cm_\w+|gap_\w+)", s))
names.update(["cm_80453004", "cm_804D6468", "cm_804D6464", "cm_804D6460", "cm_804D645C", "cm_804D6458"])
pre = "\n".join("#define " + n + " mtbref_" + n for n in sorted(names))
pre += "\n#define ftLib_GetCameraSubject mtbref_ftLib_GetCameraSubject\n#define HSD_GObjFree mtbref_HSD_GObjFree\n"
tail = (c / "src/camera_reference_tail.inc").read_text()
ref = pre + "\n" + s + "\n" + tail
pinloc.note("camera_reference_src.py", "camera_reference.c", ref)
live = s
if live.count(sig) != 1:
    sys.exit("camera_reference: pin cam_sig count %d" % live.count(sig))
live = live.replace(sig, "void mtbx_external_camera_before(void*);\nvoid mtbx_external_camera_after(void);\n" + sig + "\n    mtbx_external_camera_before(arg0);")
if live.count(aft) < 1:
    sys.exit("camera_reference: pin cam_aft count %d" % live.count(aft))
pos = live.index(sig)
end = live.index(aft, pos)
head, nl, brace = aft.rpartition("\n")
live = live[:end] + live[end:].replace(aft, head + "\n    mtbx_external_camera_after();\n" + brace, 1)
pinloc.note("camera_reference_src.py", "camera_external.c", live)
if not verify:
    (b / "camera_reference.c").write_text(ref)
    (b / "camera_external.c").write_text(live)
    cmds = pinloc.load_cc(str(root))
    cmd = next(x for x in cmds if x["file"].endswith("/melee/cm/camera.c"))
    a = shlex.split(cmd["command"])
    a.insert(1, "-I" + str(root / "src/melee/cm"))
    a.insert(1, "-I" + str(c / "src"))
    ai = a.index("-o")
    a[ai + 1] = str(b / "camera_reference.o")
    a[-1] = str(b / "camera_reference.c")
    subprocess.run(a, cwd=root, check=True)
    a[ai + 1] = str(b / "camera.c.obj")
    a[-1] = str(b / "camera_external.c")
    subprocess.run(a, cwd=root, check=True)
pinloc.finish()
