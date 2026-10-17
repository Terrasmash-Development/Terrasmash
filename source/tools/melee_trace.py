#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Play tools/beats.json in REAL Melee and record what the game does, frame by frame.

This is the ground truth half of the comparison. The mod plays the same beats through
Common/Debug/LabScript and writes melee_trace.jsonl; this writes melee_truth.jsonl from
the actual game; tools/compare_trace.py diffs them.

It is the strongest oracle available for this project -- "trace replay" in Universal
Modder's oracles note -- because it does not ask whether the mod matches a number
someone wrote down. It asks whether the mod does what the game does, with the same
inputs, on the same frame.

WHAT IT NEEDS
  pip install melee          (done: 0.47.3)
  Slippi Dolphin             from slippi.gg. Pass --dolphin (or MELEE_DOLPHIN). The user's own install is not touched.
  the user's own Melee ISO   pass --iso (or MELEE_ISO)

libmelee drives Dolphin through its named pipes and reads frame state over the
Slippstream protocol, so the inputs below are real controller inputs and the state
below is the game's own, not an approximation of either.

Usage (the default mode writes melee_truth.jsonl in the same format run_compare.sh reads):
    python melee_trace.py --dolphin <Slippi Dolphin folder or exe> --iso <ISO> \\
                          [--out melee_truth.jsonl] [--port 1] [--character MARIO]
Batch mode (T-fighters-oracle): one fighter per process, its .slp kept next to its truth:
    python melee_trace.py --dolphin <Slippi Dolphin folder> --iso <ISO> \\
        --character LINK --out <out>/LINK.jsonl \\
        --slp-out <out>/LINK.slp [--beats tools/beats_link.json]
Other modes:
    --ids                                  print the id table (from the decomp enums), exit
    --check-slp F.slp [--truth T.jsonl] [--beats B.json] [--character X]
                                           summarise / cross-check an existing .slp, exit
    --contamination DIR [--contamination-out F.json]
                                           READ-ONLY over the recordings: for every <X>.jsonl with its
                                           <X>.slp in DIR, the first dirty frame and the beat-aligned cut
                                           -> DIR/contamination.json (what run_compare.sh cuts at), exit

Every run also writes <out>.meta.json: ids, where P2 was, the smallest |x1 - x2|, the .slp
check (frames, fighter id, RNG seed, input alignment), the Dolphin PID and the wall time.

Every recorded row also carries "dirty": why that frame is no longer clean truth (rival_near,
p2_disturbed: P2 left STANDING, moved or its % changed; p1_past_edge; p1_ko). The first one goes to
meta["first_dirty"] (and meta["cut_rows"], the beat-aligned cut). The run is NOT aborted: the
recording is never lost.

Exit codes: 0 ok | 1 failure (no game, no .slp, frames missing, timeout) | 3 recorded but
CONTAMINATED by the rival: P2 came within --min-dx of P1, or P2 was disturbed (hit, moved, %
changed: a jab facing back or a bomb reaches it from 20-45 u), on some recorded frame (files still
written). P1 past the edge / KO marks the rows and meta["first_dirty"] too, but it is a property of
the beats, not of the rival, so on its own it does not set code 3.
"""
import argparse
import ctypes
import faulthandler
import glob
import hashlib
import json
import os
import re
import struct
import subprocess
import sys
import tempfile
import threading
import time

try:
    import melee
except ImportError:
    sys.exit("libmelee is not installed:  pip install melee")

HERE = os.path.dirname(os.path.abspath(__file__))
BEATS = os.path.join(HERE, "beats.json")

MENU = None

# Where the fighter ids come from: the decomp's own enums in src/melee/ft/forward.h --
# FighterKind (the internal id: libmelee's Character, the .slp post-frame) and CharacterKind
# (the CSS id: the .slp game start, mtb_create_fighter). Read at run time, never typed in here.
def _forward_candidates():
    raw = os.environ.get("MELEE_FORWARD_H") or ""
    return [p for p in raw.split(os.pathsep) if p]


DECOMP_FORWARD_H = _forward_candidates()


def _wsl_cat():
    script = os.environ.get("MELEE_FORWARD_WSL") or ""
    if not script:
        return None
    distro = os.environ.get("MELEE_WSL_DISTRO") or "Ubuntu-24.04"
    return ["wsl.exe", "-d", distro, "--", "cat", script]


def log(msg):
    print(msg, flush=True)


# ------------------------------------------------------------------ ids from the decomp
def _parse_enum(text, name):
    m = re.search(r"typedef enum %s \{(.*?)\} %s;" % (name, name), text, re.S)
    if not m:
        raise ValueError("enum %s not found" % name)
    vals, cur = {}, -1
    for line in m.group(1).splitlines():
        line = re.sub(r"/\*.*?\*/", "", line).split("//")[0].strip().rstrip(",").strip()
        mm = re.match(r"^(\w+)\s*(?:=\s*(\w+))?$", line)
        if not mm:
            continue
        ident, rhs = mm.groups()
        cur = cur + 1 if rhs is None else (vals[rhs] if rhs in vals else int(rhs, 0))
        vals[ident] = cur
    return vals


def build_ids(text):
    """libmelee name -> ids. Joined with libmelee BY NUMBER (its Character value is the
    internal id) and between the two decomp enums BY NAME (Ft_Kind_X <-> CKind_X)."""
    ft = _parse_enum(text, "FighterKind")
    ck = _parse_enum(text, "CharacterKind")
    n_play = ck["CKind_Playable_Count"]
    ft_name = {}
    for k, v in ft.items():
        if k.startswith("Ft_Kind_") and k != "Ft_Kind_Max" and v not in ft_name:
            ft_name[v] = k[len("Ft_Kind_"):]
    css_by_name = {k[len("CKind_"):]: v for k, v in ck.items()
                   if k.startswith("CKind_") and v < n_play and k != "CKind_Playable_Count"}
    table = {}
    for ch in melee.Character:
        dname = ft_name.get(ch.value)
        if dname is None or dname in ("None", "MasterH", "CrezyH", "Boy", "Girl", "GKoops", "Sandbag"):
            continue
        css, css_from = css_by_name.get(dname), "CKind_" + dname
        if css is None:
            # The CSS has one slot for the Ice Climbers (CKind_PopoNana); Nana has none.
            hit = [(k, v) for k, v in css_by_name.items() if k.startswith(dname)]
            css, css_from = (hit[0][1], "CKind_" + hit[0][0]) if hit else (None, None)
        # libmelee's from_internal() is NOT CharacterKind: it is the portrait's place on the CSS
        # grid (Dr. Mario 0, Mario 1, ...), which is what its cursor walks to. Kept for the record.
        try:
            grid = int(melee.enums.from_internal(ch))
        except Exception:
            grid = None
        table[ch.name] = {"internal": ch.value, "decomp_internal": "Ft_Kind_" + dname,
                          "css": css, "decomp_css": css_from, "libmelee_css_grid": grid}
    return table


def load_ids(cache=None):
    text, src = None, None
    for p in DECOMP_FORWARD_H:
        try:
            text, src = open(p, encoding="utf-8").read(), p
            break
        except OSError:
            pass
    if text is None:
        cat = _wsl_cat()
        if cat:
            try:
                r = subprocess.run(cat, capture_output=True, timeout=60)
                if r.returncode == 0 and b"FighterKind" in r.stdout:
                    text, src = r.stdout.decode("utf-8", "replace"), " ".join(cat)
            except Exception:
                pass
    if text is not None:
        meta = {"source": src, "sha256": hashlib.sha256(text.encode()).hexdigest(), "table": build_ids(text)}
        if cache:
            try:
                os.makedirs(os.path.dirname(os.path.abspath(cache)), exist_ok=True)
                json.dump(meta, open(cache, "w", encoding="utf-8"), indent=1)
            except OSError:
                pass
        return meta
    if cache and os.path.isfile(cache):
        meta = json.load(open(cache, encoding="utf-8"))
        meta["source"] = "cache %s (decomp not reachable now; read from %s)" % (cache, meta.get("source"))
        return meta
    return {"source": None, "table": {}}


# ------------------------------------------------------------------ beats -> pads
def load_beats(path=BEATS):
    data = json.load(open(path, encoding="utf-8"))
    return data["beats"]


def apply_beat(controller, beat):
    """Press what this beat asks for. Melee's own buttons, not a translation."""
    controller.release_all()

    x = float(beat.get("stickX", 0.0))
    y = float(beat.get("stickY", 0.0))
    # libmelee takes 0..1 with 0.5 centred; the beats are -1..1 with +Y up, which is
    # Melee's own orientation, so only the origin shifts.
    controller.tilt_analog(melee.Button.BUTTON_MAIN, 0.5 + x / 2.0, 0.5 + y / 2.0)

    cx = float(beat.get("cStickX", 0.0))
    cy = float(beat.get("cStickY", 0.0))
    controller.tilt_analog(melee.Button.BUTTON_C, 0.5 + cx / 2.0, 0.5 + cy / 2.0)

    if beat.get("a"):
        controller.press_button(melee.Button.BUTTON_A)
    if beat.get("b"):
        controller.press_button(melee.Button.BUTTON_B)
    if beat.get("x"):
        controller.press_button(melee.Button.BUTTON_X)
    if beat.get("z"):
        controller.press_button(melee.Button.BUTTON_Z)
    if beat.get("l"):
        controller.press_shoulder(melee.Button.BUTTON_L, 1.0)

    controller.flush()


def _sg(v):
    return 0 if abs(v) < 0.2 else (1 if v > 0 else -1)


def beat_signature(beat):
    return (_sg(float(beat.get("stickX", 0))), _sg(float(beat.get("stickY", 0))),
            _sg(float(beat.get("cStickX", 0))), _sg(float(beat.get("cStickY", 0))),
            bool(beat.get("a")), bool(beat.get("b")), bool(beat.get("x")),
            bool(beat.get("z")), bool(beat.get("l")))


def attach_beats(rows, beats):
    """Truth rows -> the beat each was played under (a new occurrence starts at bf == 0)."""
    occ, pairs = -1, []
    for r in rows:
        if r["bf"] == 0:
            occ += 1
        pairs.append((r, beats[occ] if 0 <= occ < len(beats) else None))
    return pairs


def _i(v):
    """libmelee hands back numpy scalars, which json refuses. Coerce at the boundary."""
    return int(v)


def _f(v, nd=4):
    return round(float(v), nd)


def record(state, beat_label, beat_frame, port):
    """One line of ground truth. The fields line up with the mod's own trace."""
    p = state.players.get(port)
    if p is None:
        return None
    return {
        "beat": beat_label,
        "f": _i(state.frame),
        "bf": _i(beat_frame),
        # Melee's action state and the frame inside it: the two numbers the mod's
        # MoveState + Attack.Frame are trying to reproduce.
        "action": p.action.name,
        "action_frame": _i(p.action_frame),
        "px": _f(p.position.x),
        "py": _f(p.position.y),
        "vx_ground": _f(p.speed_ground_x_self),
        "vx_air": _f(p.speed_air_x_self),
        "vy": _f(p.speed_y_self),
        "vx_attack": _f(p.speed_x_attack),
        "vy_attack": _f(p.speed_y_attack),
        "grounded": bool(p.on_ground),
        "jumps": _i(p.jumps_left),
        "facing": bool(p.facing),
        "pct": _f(p.percent, 2),
        "stun": _i(p.hitstun_frames_left),
        "lag": _i(p.hitlag_left),
        "iasa": bool(p.iasa),
        "invuln": _i(p.invulnerability_left),
        "shield": _f(p.shield_strength, 3),
    }


# ------------------------------------------------------------------ .slp (raw parse)
# Offsets from the .slp spec, command byte at 0. Post-frame offsets as already verified
# against melee_truth.jsonl by verify_engine_in_tml/slp_rival.py.
def slp_parse(path):
    data = open(path, "rb").read()
    i = data.index(b"raw[$U#l")
    rawlen = struct.unpack(">I", data[i + 8:i + 12])[0]
    if rawlen == 0:
        end = data.find(b"Umetadata", i + 12)
        raw = data[i + 12:end if end > 0 else len(data)]
    else:
        raw = data[i + 12:i + 12 + rawlen]
    psize = raw[1]
    sizes = {raw[j]: struct.unpack(">H", raw[j + 1:j + 3])[0] for j in range(2, 1 + psize, 3)}
    pos = 1 + psize
    res = {"finalized": rawlen != 0, "start": None, "end": None, "pre": {}, "post": {}}
    while pos < len(raw):
        code = raw[pos]
        if code not in sizes or pos + 1 + sizes[code] > len(raw):
            break
        ev = raw[pos:pos + 1 + sizes[code]]
        if code == 0x36:
            res["start"] = ev
        elif code in (0x37, 0x38):
            res["pre" if code == 0x37 else "post"][(struct.unpack(">i", ev[1:5])[0], ev[5], ev[6])] = ev
        elif code == 0x39:
            res["end"] = ev
        pos += 1 + sizes[code]
    return res


def slp_summary(path, truth_rows=None, port=1, beats=None, expect=None):
    """What the .slp says, and whether it agrees with the truth written from the stream."""
    s = slp_parse(path)
    st = s["start"]
    u32 = lambda ev, o: struct.unpack(">I", ev[o:o + 4])[0]
    f32 = lambda ev, o: struct.unpack(">f", ev[o:o + 4])[0]
    out = {"slp": path, "finalized": s["finalized"], "game_end_event": s["end"] is not None}
    if st is None:
        out["error"] = "no game start event"
        return out
    out["slp_version"] = "%d.%d.%d" % (st[1], st[2], st[3])
    out["ext_char"] = [st[0x65 + 0x24 * p] for p in range(4)]
    out["player_type"] = [st[0x66 + 0x24 * p] for p in range(4)]
    if len(st) >= 0x141:
        out["game_start_rng_seed"] = u32(st, 0x13D)
    if len(st) >= 0x161:
        out["ucf_dashback"] = [u32(st, 0x141 + 8 * p) for p in range(4)]
        out["ucf_shielddrop"] = [u32(st, 0x145 + 8 * p) for p in range(4)]
    P = port - 1
    pf = sorted(k[0] for k in s["post"] if k[1] == P and k[2] == 0)
    out["frames"] = [pf[0], pf[-1]] if pf else None
    out["post_char_ids_p1"] = sorted({s["post"][(f, P, 0)][7] for f in pf})
    out["has_follower_p1"] = any(k[1] == P and k[2] == 1 for k in s["post"])
    if expect:
        out["expected_internal"], out["expected_css"] = expect.get("internal"), expect.get("css")
        out["char_ok_internal"] = out["post_char_ids_p1"] == [expect.get("internal")]
        out["char_ok_css"] = out["ext_char"][P] == expect.get("css")
    if not truth_rows:
        return out
    miss = bad = 0
    seeds = []
    for r in truth_rows:
        ev = s["post"].get((r["f"], P, 0))
        pe = s["pre"].get((r["f"], P, 0))
        if ev is None:
            miss += 1
            continue
        bad += abs(f32(ev, 0x0A) - r["px"]) > 2e-3 or abs(f32(ev, 0x0E) - r["py"]) > 2e-3
        if pe is not None:
            seeds.append(u32(pe, 0x07))
    out["truth_frames"] = len(truth_rows)
    out["truth_frames_missing_in_slp"] = miss
    out["truth_frames_xy_mismatch"] = bad
    out["pre_frame_rng_seed"] = {"present": bool(seeds), "first": seeds[0] if seeds else None,
                                 "first_frame": truth_rows[0]["f"], "distinct": len(set(seeds))}
    # Did each input land on the frame it was meant for? What the beat asked for, against the
    # pre-frame (processed stick, physical buttons, physical L) k frames later.
    if beats:
        want = {r["f"]: beat_signature(b) for r, b in attach_beats(truth_rows, beats) if b is not None}
        best = None
        for k in (0, 1, 2):
            ok = tot = 0
            bad_f = []
            for f, sig in want.items():
                pe = s["pre"].get((f + k, P, 0))
                if pe is None:
                    continue
                btn = struct.unpack(">H", pe[0x31:0x33])[0]
                got = (_sg(f32(pe, 0x19)), _sg(f32(pe, 0x1D)), _sg(f32(pe, 0x21)), _sg(f32(pe, 0x25)),
                       bool(btn & 0x0100), bool(btn & 0x0200), bool(btn & 0x0400), bool(btn & 0x0010),
                       f32(pe, 0x33) > 0.3)
                tot += 1
                if got == sig:
                    ok += 1
                else:
                    bad_f.append(f)
            if best is None or ok > best[1]:
                best = (k, ok, tot, bad_f[:10])
        out["input_alignment"] = {"lag_frames": best[0], "matching": best[1], "of": best[2],
                                  "first_mismatch_frames": best[3]}
    return out


# ------------------------------------------------------------------ dirty frames (contamination)
# A truth row stops being usable for the bench on the first frame where (docs/FIGHTERS_ORACLE.md section 7):
#   p2_disturbed  P2 left its armed state (STANDING), moved, or its % changed (also by a projectile);
#   p1_past_edge  P1 is beyond the stage's ground edge (falls, recoveries, ledges: not modelled);
#   p1_ko         P1 is in a DEAD_* state (action 0..10) or lost a stock.
# FD's ground edge is libmelee's stages.EDGE_GROUND_POSITION; a fighter teetering on it can read a
# hair beyond (Bowser: 85.571), so "past" needs EDGE_MARGIN more -- 85.5757, the threshold
# docs/VERIFY_fighters_oracle.md measured with. y < -5 over the stage is NOT dirty: Bowser, Link and
# Young Link land with it for 1-5 frames, and that is Melee.
FD_EDGE_X = 85.5657
EDGE_MARGIN = 0.01
EDGE_NEAR = 85.07          # |x| >= this: at the edge (teeter). Not dirty, but a bench must model it
DEAD_MAX_ACTION = 10       # action states 0..10 are DEAD_DOWN .. DEAD_UP_FALL_HIT_CAMERA_ICE


def _ko_names():
    names = set()
    for v in range(DEAD_MAX_ACTION + 1):
        try:
            names.add(melee.Action(v).name)
        except Exception:
            pass
    return names


def _beat_tag(rows, i):
    """'<occurrence>:<label>' of row i, the way the docs name beats (a beat starts at bf == 0)."""
    occ = sum(1 for r in rows[:i + 1] if r["bf"] == 0) - 1
    return "%d:%s" % (occ, rows[i]["beat"])


def _beat_start(rows, i):
    """First row of the beat that holds row i. compare_trace.py compares per beat, so a cut falls on
    a beat boundary: everything before the beat that holds the first dirty frame."""
    while i > 0 and rows[i]["bf"] != 0:
        i -= 1
    return i


def dirty_scan(slp_path, rows, port=1, rival_port=2):
    """First dirty frame of an EXISTING recording, from its .slp post-frames, with the .jsonl's own
    columns as a second opinion. Reads only."""
    s = slp_parse(slp_path)
    P, R = port - 1, rival_port - 1
    u16 = lambda ev, o: struct.unpack(">H", ev[o:o + 2])[0]
    f32 = lambda ev, o: struct.unpack(">f", ev[o:o + 4])[0]
    f0 = rows[0]["f"]
    a0, b0 = s["post"].get((f0, P, 0)), s["post"].get((f0, R, 0))
    if a0 is None or b0 is None:
        return {"error": "no P1/P2 post-frame in the .slp at the first truth frame %d" % f0}
    first, near = {}, None
    for i, r in enumerate(rows):
        a, b = s["post"].get((r["f"], P, 0)), s["post"].get((r["f"], R, 0))
        if a is None or b is None:
            first.setdefault("slp_frame_missing", i)
            continue
        x1 = f32(a, 0x0A)
        cond = {
            "p2_pct": f32(b, 0x16) != f32(b0, 0x16),
            "p2_action": u16(b, 0x08) != u16(b0, 0x08),
            "p2_moved": abs(f32(b, 0x0A) - f32(b0, 0x0A)) > 1e-3 or abs(f32(b, 0x0E) - f32(b0, 0x0E)) > 1e-3,
            "p1_past_edge": abs(x1) > FD_EDGE_X + EDGE_MARGIN,
            "p1_dead": u16(a, 0x08) <= DEAD_MAX_ACTION,
            "p1_stock_lost": a[0x21] != a0[0x21],
        }
        for c, v in cond.items():
            if v and c not in first:
                first[c] = i
        if near is None and abs(x1) >= EDGE_NEAR:
            near = i
    # Second opinion from the .jsonl alone (its p2_* columns and P1's action name).
    ko_names, j = _ko_names(), {}
    for i, r in enumerate(rows):
        if "p2_disturbed" not in j and "p2_action" in r and (
                r["p2_action"] != rows[0]["p2_action"] or r["p2_pct"] != rows[0]["p2_pct"]
                or abs(r["p2_x"] - rows[0]["p2_x"]) > 1e-3 or abs(r["p2_y"] - rows[0]["p2_y"]) > 1e-3):
            j["p2_disturbed"] = i
        if "p1_dead" not in j and r["action"] in ko_names:
            j["p1_dead"] = i
    at = lambda i: None if i is None else {"frame": rows[i]["f"], "row": i, "beat": _beat_tag(rows, i)}
    p2 = [first[c] for c in ("p2_pct", "p2_action", "p2_moved") if c in first]
    ko = [first[c] for c in ("p1_dead", "p1_stock_lost") if c in first]
    cause = {"p2_disturbed": min(p2) if p2 else None, "p1_past_edge": first.get("p1_past_edge"),
             "p1_ko": min(ko) if ko else None}
    if "slp_frame_missing" in first:
        cause["slp_frame_missing"] = first["slp_frame_missing"]
    out = {"slp": os.path.abspath(slp_path), "rows": len(rows), "first_frame": f0, "last_frame": rows[-1]["f"],
           "first_by_cause": {c: at(i) for c, i in cause.items()},
           "p2_detail": {c: at(first.get(c)) for c in ("p2_pct", "p2_action", "p2_moved")},
           "edge_reached": at(near), "ko": at(cause["p1_ko"])}
    hit = [i for i in cause.values() if i is not None]
    if hit:
        d = min(hit)
        cut = _beat_start(rows, d)
        out.update(clean=False, first_dirty=dict(at(d), causes=sorted(c for c, i in cause.items() if i == d)),
                   cut_rows=cut, cut_before_beat=_beat_tag(rows, cut))
    else:
        out.update(clean=True, first_dirty=None, cut_rows=len(rows), cut_before_beat=None)
    out["jsonl_check"] = {"p2_disturbed": at(j.get("p2_disturbed")), "p1_dead": at(j.get("p1_dead")),
                          "agrees": j.get("p2_disturbed") == cause["p2_disturbed"]
                          and j.get("p1_dead") == first.get("p1_dead")}
    return out


def contamination_report(d, out_path=None, port=1):
    """--contamination DIR: dirty_scan() over every <X>.jsonl that has its <X>.slp next to it.
    Reads the recordings; the only file written is the report."""
    res = {"generated": time.strftime("%Y-%m-%dT%H:%M:%S"),
           "tool": "melee_trace.py --contamination (read-only over the .slp/.jsonl)",
           "dir": os.path.abspath(d), "edge_x": FD_EDGE_X, "edge_margin": EDGE_MARGIN, "edge_near": EDGE_NEAR,
           "criteria": "first frame with P2 disturbed (action != armed action, moved > 1e-3 or % changed), "
                       "P1 |x| > edge_x + edge_margin, or P1 KO (action <= 10 or a stock lost); "
                       "cut_rows = first row of the beat holding that frame (compare_trace compares per beat)",
           "fighters": {}}
    for tp in sorted(glob.glob(os.path.join(d, "*.jsonl"))):
        stem = os.path.splitext(os.path.basename(tp))[0]
        sp = os.path.join(d, stem + ".slp")
        if not os.path.isfile(sp):
            continue
        with open(tp, encoding="utf-8") as fh:
            rows = [json.loads(l) for l in fh if l.strip()]
        r = dirty_scan(sp, rows, port)
        r["truth"] = os.path.abspath(tp)
        res["fighters"][stem] = r
    out_path = out_path or os.path.join(d, "contamination.json")
    with open(out_path, "w", encoding="utf-8") as fh:
        json.dump(res, fh, indent=1)
    for k, r in res["fighters"].items():
        fd = r.get("first_dirty")
        log("%-13s %s" % (k, "error: " + r["error"] if "error" in r else
                          "limpia (%d filas)" % r["rows"] if fd is None else
                          "sucia desde el frame %d (fila %d, %s, %s); se comparan %d filas" % (
                              fd["frame"], fd["row"], fd["beat"], "+".join(fd["causes"]), r["cut_rows"])))
    log("escrito %s (%d luchadores)" % (out_path, len(res["fighters"])))
    return 0


# ------------------------------------------------------------------ process / window helpers
def resolve_exe(path):
    """libmelee only recognises a Dolphin FOLDER whose path says 'netplay'; the lab copy's
    does not, so hand it the exe itself."""
    if os.path.isfile(path):
        return path
    for n in ("Slippi Dolphin.exe", "Slippi_Dolphin.exe", "Dolphin.exe"):
        p = os.path.join(path, n)
        if os.path.isfile(p):
            return p
    return path


def sha256(path):
    try:
        return hashlib.sha256(open(path, "rb").read()).hexdigest()
    except OSError:
        return None


def foreground_pid():
    try:
        u = ctypes.windll.user32
        pid = ctypes.c_ulong()
        u.GetWindowThreadProcessId(u.GetForegroundWindow(), ctypes.byref(pid))
        return pid.value
    except Exception:
        return None


def pid_alive(pid):
    try:
        k = ctypes.windll.kernel32
    except Exception:
        return None
    h = k.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not h:
        return False
    code = ctypes.c_ulong()
    k.GetExitCodeProcess(h, ctypes.byref(code))
    k.CloseHandle(h)
    return code.value == 259  # STILL_ACTIVE


def shutdown_console(console, proc):
    """console.stop() joins libmelee's Slippstream worker process, and that worker can be stuck
    writing frames nobody reads any more (after the clock-driven quit, Dolphin keeps sending
    menu frames): the third no-UCF run hung there for minutes. So: kill THIS run's Dolphin first
    (its Popen, exact PID), then stop the worker with a deadline, then let libmelee clean up."""
    if proc is not None:
        try:
            proc.kill()
            proc.wait(timeout=20)
        except Exception:
            pass
    ss = getattr(console, "_slippstream", None)
    w = getattr(ss, "_worker", None)
    if w is not None:
        try:
            ss._shutdown.set()
        except Exception:
            pass
        w.join(timeout=5)
        if w.is_alive():
            w.terminate()  # our own child process, by its handle
            w.join(timeout=5)
        ss._worker = None
    console._process = None
    console.stop()  # now only removes the throwaway User folder


def launch_no_focus(console, iso):
    """console.run(), but the window is shown WITHOUT being activated (SW_SHOWNOACTIVATE), so
    Dolphin does not take the keyboard from whoever is at the PC. The Popen object goes into
    console._process, so console.stop() still kills exactly this PID and nothing else."""
    cmd = [console.exe_path, "-e", iso, "-u", console._get_dolphin_home_path()]
    si = subprocess.STARTUPINFO()
    si.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    si.wShowWindow = 4  # SW_SHOWNOACTIVATE
    proc = subprocess.Popen(cmd, startupinfo=si)
    console._process = proc
    return proc


# ------------------------------------------------------------------ main
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dolphin", help="Slippi Dolphin folder (or its exe)")
    ap.add_argument("--iso")
    ap.add_argument("--out", default="melee_truth.jsonl")
    ap.add_argument("--port", type=int, default=1)
    ap.add_argument("--character", default="MARIO", help="libmelee name: MARIO, DOC, SHEIK, POPO, ...")
    ap.add_argument("--rival-character", default="MARIO",
                    help="P2's fighter. Fixed (Mario) so its walk and roll across P1 are always the same")
    ap.add_argument("--stage", default="FINAL_DESTINATION")
    ap.add_argument("--beats", default=BEATS, help="beats file (default tools/beats.json)")
    ap.add_argument("--slp-out", default=None, help="keep this run's .slp at this path")
    ap.add_argument("--rival-x", type=float, default=78.0,
                    help="P2 ends at |x| >= this, beyond P1 on the side of P1's nearer edge (FD's ledge: 85.57)")
    ap.add_argument("--rival-walk", type=float, default=0.6, help="P2's stick while walking (below dash)")
    ap.add_argument("--min-dx", type=float, default=7.0, help="|x1 - x2| <= this on a recorded frame = contaminated")
    ap.add_argument("--fullscreen", action="store_true", help="libmelee's default; without it: windowed, not activated")
    ap.add_argument("--timeout", type=float, default=420.0, help="wall-clock seconds before giving up")
    ap.add_argument("--ids-cache", default=None, help="json cache of the decomp id table")
    ap.add_argument("--ids", action="store_true", help="print the id table and exit")
    ap.add_argument("--check-slp", default=None, help="summarise this .slp and exit")
    ap.add_argument("--truth", default=None, help="with --check-slp: the truth jsonl to cross-check")
    ap.add_argument("--contamination", default=None, metavar="DIR",
                    help="read-only: first dirty frame of every <X>.jsonl + <X>.slp in DIR -> DIR/contamination.json")
    ap.add_argument("--contamination-out", default=None, help="with --contamination: write the report here")
    args = ap.parse_args()

    if args.contamination:  # before load_ids: needs neither the decomp nor Dolphin
        return contamination_report(args.contamination, args.contamination_out, args.port)

    ids = load_ids(args.ids_cache)
    name = args.character.upper()
    if args.ids:
        print(json.dumps(ids, indent=1))
        return 0
    if args.check_slp:
        rows = [json.loads(l) for l in open(args.truth, encoding="utf-8")] if args.truth else None
        print(json.dumps(slp_summary(args.check_slp, rows, args.port, load_beats(args.beats),
                                     ids["table"].get(name)), indent=1))
        return 0
    if not args.dolphin or not args.iso:
        ap.error("--dolphin and --iso are required")

    t_start = time.time()
    beats = load_beats(args.beats)
    total = sum(b["frames"] for b in beats)
    log(f"{len(beats)} beats, {total} frames ({os.path.basename(args.beats)})")

    character = getattr(melee.Character, name)
    rival_name = args.rival_character.upper()
    rival_char = getattr(melee.Character, rival_name)
    stage = getattr(melee.Stage, args.stage)
    try:  # the dirty-frame rule needs this stage's ground edge (FD: 85.5657)
        edge_x = float(melee.stages.EDGE_GROUND_POSITION[stage])
    except Exception:
        edge_x = FD_EDGE_X
    expect = ids["table"].get(name)
    log("ids (%s): %s -> %s" % (ids.get("source"), name, expect))
    if ids["table"] and expect is None:
        log("AVISO: %s no esta en la tabla de ids" % name)

    exe = resolve_exe(args.dolphin)
    sys_ini = os.path.join(os.path.dirname(exe), "Sys", "GameSettings", "GALE01r2.ini")
    ini_before = sha256(sys_ini)
    ucf_in_sys = (b"UCF" in open(sys_ini, "rb").read()) if os.path.isfile(sys_ini) else None
    log("Dolphin %s; Sys GALE01r2.ini sha256 %s; contiene 'UCF': %s" % (exe, ini_before, ucf_in_sys))

    # MenuHelper is an instance in this version of libmelee, not a class of statics.
    global MENU
    MENU = melee.MenuHelper() if callable(melee.MenuHelper) else melee.MenuHelper

    # Slippi names replays by date (Game_YYYYMMDDTHHMMSS.slp). Each run gets a private replay
    # folder, so the one .slp in it is this run's, and it is then moved to --slp-out.
    replay_tmp = None
    if args.slp_out:
        d = os.path.dirname(os.path.abspath(args.slp_out))
        os.makedirs(d, exist_ok=True)
        replay_tmp = tempfile.mkdtemp(prefix="_slp_%s_" % name, dir=d)
    console = melee.Console(path=exe, fullscreen=args.fullscreen, save_replays=True,
                            replay_dir=(replay_tmp + os.sep) if replay_tmp else None,
                            replay_monthly_folders=False if replay_tmp else None)
    # libmelee writes its own GALE01r2.ini into the throwaway User folder; it only adds codes
    # (menu info), so the Sys ini of the lab copy decides whether UCF is in.
    user_ini = os.path.join(console._get_dolphin_home_path(), "GameSettings", "GALE01r2.ini")
    ucf_in_user = (b"UCF" in open(user_ini, "rb").read()) if os.path.isfile(user_ini) else None
    controller = melee.Controller(console=console, port=args.port,
                                  type=melee.ControllerType.STANDARD)
    # Melee will not start a Vs match with one player, so port 2 gets a controller that picks
    # a character, WALKS AWAY to the far end of FD before the beats start, and then never
    # presses anything again. Not a CPU (a CPU walks over and hits you), and not a dummy left
    # at its spawn either: in the first Mario truth it stood at x = 60, Mario drifted into it,
    # pushed it and grabbed it (docs/VERIFY_engine_in_tml.md), so ten beats measured a fight
    # instead of the movement they were meant to measure.
    dummy_port = 2 if args.port != 2 else 1
    dummy = melee.Controller(console=console, port=dummy_port,
                             type=melee.ControllerType.STANDARD)

    if args.fullscreen:
        console.run(iso_path=args.iso)
        proc = console._process
    else:
        # (RenderToMain=True was tried to get a single window: the render area stayed blank and
        # Slippstream sent no frames, so it is left at Dolphin's default.)
        proc = launch_no_focus(console, args.iso)
    dolphin_pid = proc.pid if proc else None
    log("Dolphin lanzado, PID %s" % dolphin_pid)

    meta = {"character": name, "rival_character": rival_name, "ids": expect, "ids_source": ids.get("source"),
            "beats_file": os.path.abspath(args.beats), "beats": len(beats), "beat_frames": total,
            "dolphin_exe": exe, "dolphin_pid": dolphin_pid, "sys_ini_sha256_before": ini_before,
            "ucf_in_sys_ini": ucf_in_sys, "ucf_in_user_ini": ucf_in_user, "fullscreen": args.fullscreen,
            "rival_x_target": args.rival_x, "min_dx_rule": args.min_dx, "edge_x": edge_x,
            "first_dirty": None}

    # console.step() blocks for as long as Dolphin sends nothing, so the timeout cannot live in
    # the loop alone. The watchdog kills THIS run's Dolphin (the Popen it launched, exact PID)
    # and exits, so a batch never hangs on one fighter.
    last_state = [time.time(), False]  # [last frame seen, run over]

    def watchdog():
        while True:
            time.sleep(5)
            if last_state[1]:
                return
            now = time.time()
            stalled = now - last_state[0] > 90
            if now - t_start > args.timeout or stalled:
                log("FALLO (perro guardian): %s; mato el Dolphin PID %s. Donde estaba cada hilo:" % (
                    "90 s sin frames" if stalled else "%.0f s en total" % args.timeout, dolphin_pid))
                faulthandler.dump_traceback(file=sys.stdout, all_threads=True)
                sys.stdout.flush()
                try:
                    out.flush()
                except Exception:
                    pass
                try:
                    proc.kill()
                    proc.wait(timeout=20)
                except Exception:
                    pass
                meta.update(exit_code=1, watchdog=True, wall_seconds=round(now - t_start, 1),
                            dolphin_pid_alive_after_stop=pid_alive(dolphin_pid) if dolphin_pid else None)
                try:
                    json.dump(meta, open(os.path.splitext(args.out)[0] + ".meta.json", "w", encoding="utf-8"), indent=1)
                finally:
                    os._exit(1)
    threading.Thread(target=watchdog, daemon=True).start()

    rc = 0
    if not console.connect():
        log("FALLO: could not connect to Dolphin")
        rc = 1
    elif not controller.connect() or not dummy.connect():
        log("FALLO: could not connect the virtual controllers")
        rc = 1

    out = open(args.out, "w", encoding="utf-8")
    beat_i = 0
    beat_frame = 0
    written = 0
    rows = []

    # Melee is IN_GAME well before the fighter can be controlled: it spends about a
    # hundred frames in ENTRY / ENTRY_END dropping onto the stage, and ignores the
    # controller throughout. Playing beat 0 on the first IN_GAME frame therefore fed
    # the first beats into a fighter that could not act, which shifted the WHOLE
    # ground truth against the mod's run. So the beats do not start until the fighter is
    # STANDING, which is unambiguous: actionable, on the ground, at rest. The first beat is
    # "rest", so starting there costs nothing. Before that, P2 walks to the far end and
    # stops (phases rival_walk / settle) while P1 stands still.
    phase, n_phase, still, direction = "menus", 0, 0, 0
    p2 = {"x_at_arm": None, "pct0": None, "min_dx": None, "min_dx_beat": None, "near_frames": 0,
          "near_beats": [], "disturbed_frames": 0, "disturbed_beats": []}
    p1_x = [None, None]
    p1_offstage = 0
    dirty = {"frames": 0, "by_cause": {}}
    fg = {"samples": 0, "dolphin_foreground": 0}

    try:
        while rc == 0:
            if time.time() - t_start > args.timeout:
                log("FALLO: %.0f s sin terminar (fase %s)" % (args.timeout, phase))
                rc = 1
                break
            state = console.step()
            if state is None:
                continue
            last_state[0] = time.time()
            if state.frame % 60 == 0:
                fpid = foreground_pid()
                if fpid is not None:
                    fg["samples"] += 1
                    fg["dolphin_foreground"] += int(fpid == dolphin_pid)

            if state.menu_state in (melee.Menu.IN_GAME, melee.Menu.SUDDEN_DEATH):
                me = state.players.get(args.port)
                riv = state.players.get(dummy_port)
                if phase == "menus":
                    phase, n_phase = "entry", 0
                    log("  en partida (frame %s)" % state.frame)
                n_phase += 1

                # Where P2 goes. P1 spawns at x = -60 and the beats carry it RIGHTWARD (Mario
                # ends at +79 with nobody in the way), so a P2 parked at the right end is run
                # into, pushed and hit -- measured on the first no-UCF Mario run. P2 belongs on
                # the side of the edge P1 starts next to (side = sign(P1.x)), beyond P1. It gets
                # there by ROLLING THROUGH P1: a roll passes through a fighter without pushing
                # it (docs/VERIFY_engine_in_tml.md), and P1 is checked not to have moved.
                if phase in ("entry", "r_walk", "r_stop", "r_roll", "r_walk2", "settle"):
                    controller.release_all()
                    controller.flush()
                    dummy.release_all()
                    if me is None or riv is None:
                        dummy.flush()
                        continue
                    mx, rx = float(me.position.x), float(riv.position.x)
                    standing = riv.action == melee.Action.STANDING and abs(float(riv.speed_ground_x_self)) < 1e-6
                    if n_phase > 900:
                        log("FALLO: P2 atascado en la fase %s (x=%.2f, accion %s)" % (phase, rx, riv.action.name))
                        rc = 1
                        break
                    if phase == "entry":
                        dummy.flush()
                        if me.action == melee.Action.STANDING and riv.action == melee.Action.STANDING:
                            direction = -1 if mx < 0 else 1
                            meta["p1_x_entry"] = _f(mx)
                            beyond = direction * (rx - mx) > 0
                            phase, n_phase = ("r_walk2" if beyond else "r_walk"), 0
                            log("  P1 x=%.2f, P2 x=%.2f: P2 va al lado %sx de P1%s" % (
                                mx, rx, "+" if direction > 0 else "-", "" if beyond else ", rodando a traves de P1"))
                        continue
                    if phase == "r_walk":      # walk up to 16 u from P1, then stop
                        if abs(rx - mx) <= 16.0:
                            dummy.flush()
                            phase, n_phase = "r_stop", 0
                        else:
                            dummy.tilt_analog(melee.Button.BUTTON_MAIN, 0.5 + direction * args.rival_walk / 2, 0.5)
                            dummy.flush()
                        continue
                    if phase == "r_stop":
                        dummy.flush()
                        still = still + 1 if standing else 0
                        if still >= 2:
                            phase, n_phase, still = "r_roll", 0, 0
                            meta["p2_dx_before_roll"] = _f(abs(rx - mx))
                        continue
                    if phase == "r_roll":      # shield, then shield + stick toward P1 = roll
                        if n_phase <= 4:
                            dummy.press_shoulder(melee.Button.BUTTON_L, 1.0)
                        elif n_phase <= 7:
                            dummy.press_shoulder(melee.Button.BUTTON_L, 1.0)
                            dummy.tilt_analog(melee.Button.BUTTON_MAIN, 0.5 + direction / 2.0, 0.5)
                        dummy.flush()
                        if n_phase > 8:
                            meta.setdefault("p2_roll_actions", [])
                            if riv.action.name not in meta["p2_roll_actions"]:
                                meta["p2_roll_actions"].append(riv.action.name)
                            still = still + 1 if standing else 0
                            if still >= 2:
                                still = 0
                                if direction * (rx - mx) > args.min_dx:
                                    phase, n_phase = "r_walk2", 0
                                    log("  P2 cruzo: x=%.2f (P1 x=%.2f)" % (rx, mx))
                                else:
                                    meta["p2_roll_tries"] = meta.get("p2_roll_tries", 1) + 1
                                    if meta["p2_roll_tries"] > 3:
                                        log("FALLO: P2 no consigue cruzar rodando (x=%.2f, P1 x=%.2f)" % (rx, mx))
                                        rc = 1
                                        break
                                    phase, n_phase = "r_roll", 0
                        continue
                    if phase == "r_walk2":     # on the far side: walk to the end, then stop
                        if direction * rx >= args.rival_x:
                            dummy.flush()
                            phase, n_phase = "settle", 0
                        else:
                            dummy.tilt_analog(melee.Button.BUTTON_MAIN, 0.5 + direction * args.rival_walk / 2, 0.5)
                            dummy.flush()
                        continue
                    # settle: both STANDING and P2 at rest, two frames in a row
                    dummy.flush()
                    ok = me.action == melee.Action.STANDING and standing
                    still = still + 1 if ok else 0
                    if still < 2:
                        continue
                    phase, n_phase = "beats", 0
                    meta["p1_moved_before_arm"] = abs(mx - meta.get("p1_x_entry", mx)) > 1e-4
                    p2["x_at_arm"], p2["pct0"] = _f(riv.position.x), float(riv.percent)
                    p2["y_at_arm"], meta["p1_stock_at_arm"] = _f(riv.position.y), _i(me.stock)
                    meta["arm_frame"], meta["p1_x_at_arm"] = _i(state.frame), _f(me.position.x)
                    log("  accionable (STANDING) en el frame %s; P1 x=%.2f, P2 x=%.2f; empiezan los beats"
                        % (state.frame, me.position.x, riv.position.x))

                if phase == "beats" and beat_i < len(beats):
                    beat = beats[beat_i]
                    apply_beat(controller, beat)
                    dummy.release_all()
                    dummy.flush()

                    row = record(state, beat["label"], beat_frame, args.port)
                    if row:
                        label = "%d:%s" % (beat_i, beat["label"])
                        # The rival, every frame. Extra keys: compare_trace reads rows by name.
                        bodies = [riv] + ([riv.nana] if getattr(riv, "nana", None) is not None else [])
                        dmin = min(abs(float(me.position.x) - float(b.position.x)) for b in bodies)
                        row["p2_x"] = _f(riv.position.x)
                        row["p2_y"] = _f(riv.position.y)
                        row["p2_action"] = riv.action.name
                        row["p2_pct"] = _f(riv.percent, 2)
                        row["dx"] = _f(abs(float(me.position.x) - float(riv.position.x)))
                        if p2["min_dx"] is None or dmin < p2["min_dx"]:
                            p2["min_dx"], p2["min_dx_beat"] = _f(dmin), label
                        if dmin <= args.min_dx:
                            p2["near_frames"] += 1
                            if label not in p2["near_beats"]:
                                p2["near_beats"].append(label)
                        # "P2 perturbado": not STANDING, MOVED, or its % changed. A jab facing back
                        # or a bomb hits it from 20-45 u, well outside --min-dx (intento 2).
                        moved = (abs(float(riv.position.x) - p2["x_at_arm"]) > 1e-3
                                 or abs(float(riv.position.y) - p2["y_at_arm"]) > 1e-3)
                        p2_dist = riv.action != melee.Action.STANDING or float(riv.percent) != p2["pct0"] or moved
                        if p2_dist:
                            p2["disturbed_frames"] += 1
                            if label not in p2["disturbed_beats"]:
                                p2["disturbed_beats"].append(label)
                        # Dirty frame: mark the row and KEEP RECORDING (never abort: the run is not lost).
                        why = ((["rival_near"] if dmin <= args.min_dx else [])
                               + (["p2_disturbed"] if p2_dist else [])
                               + (["p1_past_edge"] if abs(float(me.position.x)) > edge_x + EDGE_MARGIN else [])
                               + (["p1_ko"] if (int(me.action.value) <= DEAD_MAX_ACTION
                                                or _i(me.stock) != meta["p1_stock_at_arm"]) else []))
                        row["dirty"] = why
                        if why:
                            dirty["frames"] += 1
                            for c in why:
                                dirty["by_cause"].setdefault(c, {"frame": row["f"], "row": written, "beat": label})
                            if meta["first_dirty"] is None:
                                meta["first_dirty"] = {"frame": row["f"], "row": written, "beat": label, "causes": why}
                                log("  frame sucio %d (fila %d, %s): %s; sigo grabando" % (
                                    row["f"], written, label, "+".join(why)))
                        x = float(me.position.x)
                        p1_x = [x if p1_x[0] is None else min(p1_x[0], x), x if p1_x[1] is None else max(p1_x[1], x)]
                        p1_offstage += int(bool(me.off_stage))
                        out.write(json.dumps(row) + "\n")
                        written += 1
                        rows.append(row)
                        if written % 300 == 0:
                            out.flush()
                            log(f"  {written} frames, beat {beat['label']}")

                    beat_frame += 1
                    if beat_frame >= beat["frames"]:
                        beat_frame = 0
                        beat_i += 1
                        if beat_i >= len(beats):
                            phase, n_phase = "tail", 0
                    continue

                # After the beats: a short tail so Slippi has written every recorded frame (the
                # first Mario .slp lost its last 9: Dolphin was killed mid-game), then pause and
                # L+R+A+Start, so the .slp gets its Game End event and Slippi closes it. This part
                # is driven by the CLOCK, not by frames: while Melee is paused Slippi sends no
                # frames at all, so a console.step() after Start blocks forever (that is what
                # stalled the first two no-UCF runs right after their last beat).
                controller.release_all()
                dummy.release_all()
                dummy.flush()
                controller.flush()
                if n_phase < 60:
                    continue
                controller.press_button(melee.Button.BUTTON_START)
                controller.flush()
                time.sleep(0.15)
                controller.release_all()
                controller.flush()
                time.sleep(0.6)
                for b in (melee.Button.BUTTON_L, melee.Button.BUTTON_R,
                          melee.Button.BUTTON_A, melee.Button.BUTTON_START):
                    controller.press_button(b)
                controller.flush()
                time.sleep(1.0)
                controller.release_all()
                controller.flush()
                time.sleep(3.0)
                meta["quit"] = "pause + L+R+A+Start sent by the clock"
                break

            if phase == "tail":
                break
            if phase != "menus":
                log("FALLO: la partida termino en la fase %s" % phase)
                rc = 1
                break
            # Melee's own menus: libmelee can drive them, so the run needs no hands.
            # Port 2 picks first and then sits still; port 1 starts the match.
            MENU.menu_helper_simple(
                state, dummy,
                character_selected=rival_char,
                stage_selected=stage,
                costume=3, autostart=False, swag=False)
            MENU.menu_helper_simple(
                state, controller,
                character_selected=character,
                stage_selected=stage,
                costume=0, autostart=True, swag=False)
    finally:
        out.close()
        shutdown_console(console, proc)
        last_state[1] = True

    # ---- after Dolphin: was it really closed, where is the .slp, what does it say
    meta["dolphin_pid_alive_after_stop"] = pid_alive(dolphin_pid) if dolphin_pid else None
    meta["sys_ini_sha256_after"] = sha256(sys_ini)
    meta["sys_ini_changed_by_run"] = meta["sys_ini_sha256_after"] != ini_before
    meta["frames_written"], meta["frames_expected"] = written, total
    meta["p2"] = p2
    meta["p1_x_range"] = p1_x
    meta["p1_offstage_frames"] = p1_offstage
    meta["foreground"] = fg
    near = p2["min_dx"] is not None and p2["min_dx"] <= args.min_dx
    # "P2 perturbado" counts as contamination too (intento 2). The rows are kept either way.
    contaminated = near or p2["disturbed_frames"] > 0
    meta["contaminated"] = contaminated
    meta["contamination_causes"] = ((["rival_within_min_dx"] if near else [])
                                    + (["p2_disturbed"] if p2["disturbed_frames"] else []))
    meta["dirty_frames"], meta["first_dirty_by_cause"] = dirty["frames"], dirty["by_cause"]
    meta["cut_rows"] = _beat_start(rows, meta["first_dirty"]["row"]) if meta["first_dirty"] else written
    if written != total and rc == 0:
        rc = 1
        log("FALLO: %d frames escritos, se esperaban %d" % (written, total))

    if replay_tmp:
        slps = sorted(glob.glob(os.path.join(replay_tmp, "**", "*.slp"), recursive=True), key=os.path.getmtime)
        meta["slp_found"] = len(slps)
        if slps:
            os.replace(slps[-1], args.slp_out)
            meta["slp"] = os.path.abspath(args.slp_out)
            try:
                meta["slp_check"] = slp_summary(args.slp_out, rows, args.port, beats, expect)
            except Exception as e:  # the .slp is kept either way
                meta["slp_check"] = {"error": repr(e)}
        else:
            log("FALLO: Slippi no dejo ninguna .slp en %s" % replay_tmp)
            rc = rc or 1
        try:
            if not os.listdir(replay_tmp):
                os.rmdir(replay_tmp)
        except OSError:
            pass
    meta["wall_seconds"] = round(time.time() - t_start, 1)
    meta["exit_code"] = 3 if (rc == 0 and contaminated) else rc
    meta_path = os.path.splitext(args.out)[0] + ".meta.json"
    json.dump(meta, open(meta_path, "w", encoding="utf-8"), indent=1)

    log(f"wrote {written} frames to {args.out}")
    log("P2: min |dx| %s en %s; frames con |dx| <= %.1f: %d; P2 perturbado en %d frames %s" % (
        p2["min_dx"], p2["min_dx_beat"], args.min_dx, p2["near_frames"], p2["disturbed_frames"],
        p2["disturbed_beats"][:8]))
    log("meta: %s (%.0f s)" % (meta_path, meta["wall_seconds"]))
    if contaminated:
        log("CONTAMINADA (%s): primer frame sucio %s; usar sus primeras %d filas" % (
            "+".join(meta["contamination_causes"]), meta["first_dirty"], meta["cut_rows"]))
    elif meta["first_dirty"]:
        log("Sin contaminacion del rival, pero sucia desde %s (P1 fuera del borde o KO): usar sus primeras %d filas"
            % (meta["first_dirty"], meta["cut_rows"]))
    return meta["exit_code"]


if __name__ == "__main__":
    sys.exit(main())
