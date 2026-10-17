# SPDX-License-Identifier: GPL-3.0-or-later
"""core/autoaim_src.py -- insert our aim calls. The call sites are pins, not copied text.
usage: python3 -I autoaim_src.py [--verify] <root> <outdir>
"""
from pathlib import Path
import shlex, subprocess, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pinloc

verify, (root, out) = pinloc.parse_args(sys.argv, 2)
if not verify:
    Path(out).mkdir(parents=True, exist_ok=True)
cc = None
if not verify:
    cc = pinloc.load_cc(root)

def prefix(m):
    return "mtbaim_launch(gobj); " + m.group(0)

def brace(m):
    return m.group(0) + " if (mtbaim_missile(gobj)) { itSamusmissile_SetRotationX(gobj); return; }"

jobs = [
    ("item", "it/item.c", [("aim_item", prefix, 1)]),
    ("itsamusmissile", "it/kinds/itsamusmissile.c", [("aim_m0", brace, 1), ("aim_m1", brace, 1)]),
]
for name, rel, reps in jobs:
    src = Path(root, "src/melee", rel)
    text = src.read_text()
    for pin, repl, n_exp in reps:
        span = pinloc.need(root, pin)
        rx = __import__("re").compile(r"\s*".join(__import__("re").escape(t) for t in span.tokens))
        found = rx.findall(text)
        if len(found) != n_exp:
            sys.exit("autoaim: %s pin %s expected %d, found %d" % (name, pin, n_exp, len(found)))
        text = rx.sub(repl, text)
    mod = Path(out, name + ".c")
    data = 'extern void mtbaim_launch(void*); extern int mtbaim_missile(void*);\n#line 1 "' + str(src).replace(chr(92), "/") + '"\n' + text
    pinloc.note("autoaim_src.py", name + ".c", data)
    if verify:
        continue
    mod.write_text(data)
    hits = []
    for e in cc:
        a = shlex.split(e["command"]) if "command" in e else e["arguments"][:]
        if os.path.realpath(e["file"]) == os.path.realpath(src) and "-o" in a and "melee_game" in a[a.index("-o") + 1]:
            hits.append((e, a))
    if len(hits) != 1:
        sys.exit("autoaim: %s compile commands %d" % (name, len(hits)))
    e, a = hits[0]
    a[a.index("-o") + 1] = str(Path(out, name + ".c.obj"))
    a = [str(mod) if x == e["file"] else x for x in a] + ["-iquote", str(src.parent)]
    p = subprocess.run(a, cwd=e["directory"], capture_output=True, text=True)
    if p.returncode != 0:
        sys.exit(p.stderr)
    print("autoaim patched and compiled: " + name)
pinloc.finish()
