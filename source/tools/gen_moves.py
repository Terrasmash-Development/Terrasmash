#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Generate <Fighter>Moves.cs from a fighter's own subaction scripts.

Inputs, all produced from the user's own disc dump:
  moves_all.json   every subaction event of every action (MoveCli)
  anims dir        FigaTree dumps, for animation lengths (AnimCli)
  <Fighter>.glb    the model, for rest-pose bone frames (GlbCli)

Three things here are easy to get wrong, and each one silently shifts the whole
moveset, so they are spelled out:

1. THE TWO TIMERS MEAN DIFFERENT THINGS.
       Asynchronous Timer { Frame: N }  ->  set the action timer to frame N (ABSOLUTE)
       Synchronous  Timer { Frame: N }  ->  wait N more frames             (RELATIVE)
   Treating both as relative was the original bug here: it put Mario's up smash
   on frame 19 instead of 9 and his down smash on 8/24 instead of 5/14.
   With the reading above the extracted frames match the published frame data:
       jab1 2 | up smash 9 | down smash 5 and 14 | nair 3 then 7 | dash attack 6 then 10

2. LOOPS. "Set Loop { Count: N }" ... "Execute Loop" repeats the body N times.
   Mario's dair is one 3-frame body looped 7 times -- hits on 10, 13, 16, 19,
   22, 25, 28 -- and the next Asynchronous Timer sits at 30, which is exactly
   where the expansion lands. Without expanding the loop the move has one hit.

3. THE FIRST ACTIONABLE FRAME is the "Allow Interrupt" event, plus one. Where a
   script has none (Mario's ftilt and his specials), the action simply runs to
   the end of its animation, so FAF falls back to the FigaTree length plus one.

Hitbox placement: Melee gives each hitbox a bone and an offset in that bone's
local space. A 2D fighter has no live skeleton, so the offset is resolved against
the model's REST pose here and flattened to (forward, height) in Melee world
units. That is exact for hitboxes anchored to bone 0 -- the smashes, where the
offset is already in facing space -- and an approximation for limb-anchored ones,
because the limb has moved by the time the hitbox appears. The approximation is
listed in PARITY.md.

Usage:
    python gen_moves.py <moves_all.json> <anims-dir> <Fighter.glb> <Fighter> > <Fighter>Moves.g.cs
"""
import glob
import json
import math
import os
import re
import struct
import sys

# Melee action name -> move name in the mod. These are the engine's own action
# names, so this table is identical for all 26 fighters.
ACTION_TO_MOVE = {
    "Attack11": "Jab1", "Attack12": "Jab2", "Attack13": "Jab3",
    "AttackDash": "DashAttack",
    "AttackS3S": "FTilt", "AttackHi3": "UTilt", "AttackLw3": "DTilt",
    "AttackS4S": "FSmash", "AttackHi4": "USmash", "AttackLw4": "DSmash",
    "AttackAirN": "Nair", "AttackAirF": "Fair", "AttackAirB": "Bair",
    "AttackAirHi": "Uair", "AttackAirLw": "Dair",
    "SpecialN": "NeutralB", "SpecialS": "SideB",
    "SpecialHi": "UpB", "SpecialLw": "DownB",
}
ORDER = list(ACTION_TO_MOVE.values())

FIXED = 256.0   # hitbox size and offsets are world units * 256


# ---------------------------------------------------------------- model bones

def quat_matrix(q):
    x, y, z, w = q
    return [
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ]


def mul(a, b):
    return [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]


def apply(m, v):
    return [sum(m[i][k] * v[k] for k in range(3)) for i in range(3)]


def rest_pose(glb_path):
    d = open(glb_path, "rb").read()
    n = struct.unpack("<I", d[12:16])[0]
    g = json.loads(d[20:20 + n])
    nodes = g["nodes"]
    pos, rot = {}, {}

    def walk(i, pp, pr):
        nd = nodes[i]
        t = nd.get("translation", [0.0, 0.0, 0.0])
        q = nd.get("rotation", [0.0, 0.0, 0.0, 1.0])
        wp = [pp[k] + apply(pr, t)[k] for k in range(3)]
        wr = mul(pr, quat_matrix(q))
        pos[i], rot[i] = wp, wr
        for c in nd.get("children", []):
            walk(c, wp, wr)

    roots = set(range(len(nodes))) - {c for nd in nodes for c in nd.get("children", [])}
    ident = [[1, 0, 0], [0, 1, 0], [0, 0, 1]]
    for r in sorted(roots):
        walk(r, [0.0, 0.0, 0.0], ident)

    bones = {}
    for i, nd in enumerate(nodes):
        name = nd.get("name", "")
        if name.startswith("JOBJ_"):
            bones[int(name.split("_")[1])] = (pos[i], rot[i])
    height = max(p[0][1] for p in bones.values())
    return bones, height


def place(bones, bone, ox, oy, oz):
    """(bone, local offset) -> (forward, height) in Melee world units."""
    off = [ox / FIXED, oy / FIXED, oz / FIXED]
    if bone == 0 or bone not in bones:
        # root-anchored: the offset already is (forward, up, depth)
        return off[0], off[1]
    p, m = bones[bone]
    w = [p[k] + apply(m, off)[k] for k in range(3)]
    fwd = math.hypot(w[0], w[2])
    return fwd, w[1]


# ------------------------------------------------------------------ timeline

def action_name(raw):
    m = re.search(r"ACTION_(.+?)_figatree", raw)
    return m.group(1) if m else raw


def replay(events):
    """Walk the script, expanding loops, returning [(frame, evt, prm)] and the end frame."""
    out = []
    t = 0
    i = 0
    loop_start = None
    loop_left = 0
    guard = 0
    while i < len(events) and guard < 20000:
        guard += 1
        e = events[i]
        evt, prm = e["evt"], e["prm"]
        if evt == "Asynchronous Timer":
            t = int(prm.get("Frame", t))
        elif evt == "Synchronous Timer":
            t += int(prm.get("Frame", 0))
        elif evt == "Set Loop":
            loop_start = i + 1
            loop_left = int(prm.get("Count", 1)) - 1
        elif evt == "Execute Loop":
            if loop_start is not None and loop_left > 0:
                loop_left -= 1
                i = loop_start
                continue
            loop_start, loop_left = None, 0
        else:
            out.append((t, evt, prm))
        i += 1
    return out, t


def hitboxes(timeline, end_frame, bones):
    live, result = {}, []
    for t, evt, prm in timeline:
        if evt == "Create Hitbox":
            hid = int(prm.get("ID", 0))
            if hid in live and result[live[hid]]["end"] is None:
                result[live[hid]]["end"] = t - 1
            fwd, up = place(bones, int(prm.get("Bone", 0)),
                            float(prm.get("X-Offset", 0)),
                            float(prm.get("Y-Offset", 0)),
                            float(prm.get("Z-Offset", 0)))
            live[hid] = len(result)
            result.append({
                "id": hid, "start": t, "end": None,
                "damage": float(prm.get("Damage", 0)),
                "angle": int(prm.get("Angle", 0)),
                "bkb": float(prm.get("Base Knockback", 0)),
                "kbg": float(prm.get("Knockback Growth", 0)),
                "wsk": float(prm.get("Weight Set Knockback", 0)),
                "size": float(prm.get("Size", 0)) / FIXED,
                "bone": int(prm.get("Bone", 0)),
                "fwd": fwd, "up": up,
                "shield": float(prm.get("Shield Damage", 0)),
                "ground": int(prm.get("Hit Grounded Fighters", 1)) != 0,
                "air": int(prm.get("Hit Aerial Fighters", 1)) != 0,
            })
        elif evt == "Clear Hitboxes":
            for idx in live.values():
                if result[idx]["end"] is None:
                    result[idx]["end"] = t - 1
            live.clear()
    for h in result:
        if h["end"] is None:
            h["end"] = end_frame
        if h["end"] < h["start"]:
            h["end"] = h["start"]
    return result


def anim_lengths(anims_dir):
    out = {}
    for f in glob.glob(os.path.join(anims_dir, "*_figatree.json")):
        try:
            j = json.load(open(f))
        except Exception:
            continue
        out[action_name(j.get("Name", ""))] = int(j.get("FrameCount", 0))
    return out


def main():
    moves_json, anims_dir, glb, fighter = sys.argv[1:5]
    data = json.load(open(moves_json))
    lengths = anim_lengths(anims_dir)
    bones, height = rest_pose(glb)

    rows = []
    for act in data["actions"]:
        name = action_name(act["action"])
        move = ACTION_TO_MOVE.get(name)
        if not move:
            continue
        tl, end = replay(act["events"])
        hbs = hitboxes(tl, end, bones)
        if not hbs:
            continue
        iasa = next((t for t, e, _ in tl if e == "Allow Interrupt"), None)
        alen = lengths.get(name, end)
        faf = (iasa + 1) if iasa is not None else (alen + 1)
        charge = next(((t, p) for t, e, p in tl if e == "Start Smash Charge"), None)
        followups = [t for t, e, _ in tl if e == "Enable Jab Followup"]
        rows.append(dict(move=move, action=name, faf=faf, anim=alen,
                         iasa=iasa, charge=charge, followups=followups, hbs=hbs))

    rows.sort(key=lambda r: ORDER.index(r["move"]) if r["move"] in ORDER else 99)

    w = sys.stdout.write
    w("// GENERATED by tools/gen_moves.py -- do not edit by hand.\n")
    w("// Source: the subaction scripts in the user's own fighter file.\n")
    w("//\n")
    w("// Timers: Asynchronous sets an ABSOLUTE action frame, Synchronous waits a\n")
    w("// RELATIVE number of frames, and Set Loop/Execute Loop repeats a body.\n")
    w("// Faf is the \"Allow Interrupt\" event plus one, or the animation length plus\n")
    w("// one where the script has no Allow Interrupt (marked per move below).\n")
    w("//\n")
    w("// Angle 361 is Melee's Sakurai-angle sentinel, not an angle.\n")
    w("// Size, Reach and Height are Melee world units. Model height: %.2f\n" % height)
    w("\nnamespace MeleeTerraria.Common.Moves\n{\n")
    w("\tpublic static class %sMovesData\n\t{\n" % fighter)
    w("\t\t/// <summary>Model height in Melee world units, from the rest pose.</summary>\n")
    w("\t\tpublic const float ModelHeight = %.3ff;\n\n" % height)
    w("\t\tpublic static readonly MeleeMove[] All =\n\t\t{\n")
    for r in rows:
        note = ("iasa %d" % r["iasa"]) if r["iasa"] is not None else \
               ("no Allow Interrupt, faf from animation length %d" % r["anim"])
        w("\t\t\t// %s -- %s\n" % (r["action"], note))
        if r["charge"]:
            w("\t\t\t// charge starts frame %d, %d chargeable frames\n"
              % (r["charge"][0], int(r["charge"][1].get("Charge Frames", 0))))
        if r["followups"]:
            w("\t\t\t// jab followup allowed from frame %s\n"
              % ", ".join(str(f) for f in r["followups"]))
        cf = r["charge"][0] if r["charge"] else -1
        cn = int(r["charge"][1].get("Charge Frames", 0)) if r["charge"] else 0
        w('\t\t\tnew MeleeMove("%s", "%s", faf: %d, animFrames: %d,'
          ' chargeFrame: %d, chargeFrames: %d, hitboxes: new[] {\n'
          % (r["move"], r["action"], r["faf"], r["anim"], cf, cn))
        for h in r["hbs"]:
            w("\t\t\t\tnew Hitbox(%d, %d, %d, %gf, %d, %gf, %gf, %gf, %gf, %d, %gf, %gf, %gf, %s, %s),\n"
              % (h["id"], h["start"], h["end"], h["damage"], h["angle"],
                 h["bkb"], h["kbg"], h["wsk"], h["size"], h["bone"],
                 round(h["fwd"], 3), round(h["up"], 3), h["shield"],
                 "true" if h["ground"] else "false",
                 "true" if h["air"] else "false"))
        w("\t\t\t}),\n")
    w("\t\t};\n\t}\n}\n")

    sys.stderr.write("%d moves, %d hitboxes, model height %.2f\n"
                     % (len(rows), sum(len(r["hbs"]) for r in rows), height))


if __name__ == "__main__":
    main()
