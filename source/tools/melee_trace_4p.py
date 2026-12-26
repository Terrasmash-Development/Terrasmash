#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Record REAL Melee with up to four ports at once, driven in CLOSED LOOP (T-beats-recenter).

Decision D-user-4p-batch-tests: moveset tests run 4 fighters per match, so the 26 fit in 7 runs and every
run also exercises 4-player play. This is the oracle half: Slippi Dolphin (MELEE_DOLPHIN) + libmelee 0.47.3 drive ports 1-4 through Dolphin's pipes, and every
step of tools/beats_4p.json waits until the fighter is actionable before it presses anything.

The loop only runs here. The engine bench and Terraria never re-run it: they replay the exact
inputs Slippi stored in the .slp pre-frames (docs/FIGHTERS_ORACLE_4P.md).

Per group it writes, in --out-dir (default MELEE_TRACE_OUT):
    <G>.slp                      the Slippi replay of the run
    <G>_P<port>_<FIGHTER>.jsonl  one row per frame per port (state, step, planned flags, dirty causes,
                                 the pad sent on that frame)
    <G>.meta.json                ids, roles, steps and failures per port, contamination per port,
                                 .slp checks, foreground / user guard events, Dolphin PID, timings
    <G>.log                      (written by --batch) the run's stdout

Usage:
    python melee_trace_4p.py --group G1                 one run (needs the user idle, no other Dolphin)
    python melee_trace_4p.py --batch G1,G2,...|all      every group, one process each, with retries
    python melee_trace_4p.py --check-slp G.slp          re-run the .slp checks of a recording, exit
    python melee_trace_4p.py --plan                     print the step plan per group, launch nothing

Exit codes: 0 ok | 1 failure | 3 recorded, some port has unplanned contamination | 4 stopped by the user
guard (the user came back) | 5 refused before launch (another Dolphin running, user active, bad ini).

Safety (workflow/RULES.md section 5): Dolphin is launched with SW_SHOWNOACTIVATE, no input ever goes to
the desktop (the pads are Slippi's named pipes), a guard thread watches GetLastInputInfo and the
foreground window and stops the run (killing ONLY the Dolphin PID this process launched) if the user
comes back; every foreground change to Dolphin is counted and timestamped in the meta.
"""
import argparse
import ctypes
import faulthandler
import glob
import json
import os
import re
import struct
import subprocess
import sys
import tempfile
import threading
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
try:
    import melee
except ImportError:
    sys.exit("libmelee is not installed:  pip install melee")
import melee_trace as mt  # the 1v1 recorder (unchanged): decomp ids, .slp parser, process helpers

BEATS4 = os.path.join(HERE, "beats_4p.json")
LAB_DOLPHIN = os.environ.get("MELEE_DOLPHIN") or ""
ISO = os.environ.get("MELEE_ISO") or ""
OUT_DIR = os.environ.get("MELEE_TRACE_OUT") or ""
NOUCF_INI_SHA = "60ed5fc28d3f3c599ed1548c9320f68e1888960784afe36234512ba44f9a01f8"
EDGE = mt.FD_EDGE_X

# Melee action state ids (the .slp post-frame field; libmelee's Action values).
WAIT, TURN, KNEE_BEND, LANDING_SPECIAL = 14, 18, 24, 43
WALKS = {15, 16, 17}
TEETER = {245, 246}
SETTLED = {WAIT} | TEETER
HALO = {12, 13}
SPECIAL_FALL = {35, 36, 37}
DOWN_WAIT = {184, 192}
CLIFF_CATCH, CLIFF_WAIT = 252, 253
CLIFF = {CLIFF_CATCH, CLIFF_WAIT}
CATCH, CATCH_PULL, CATCH_WAIT, CATCH_ATTACK = 212, 213, 216, 217
THROWS = {219, 220, 221, 222}
CAPTURED = set(range(223, 233)) | set(range(239, 244))
HELD_ITEMS = {"TURNIP", "LINK_BOMB", "YLINK_BOMB"}


def log(msg):
    print(msg, flush=True)


def sgn(v):
    return 1 if v > 0 else (-1 if v < 0 else 0)


def aid(st):
    try:
        return int(st.action.value)
    except Exception:
        return -1


# ------------------------------------------------------------------ pads
class Pad:
    __slots__ = ("sx", "sy", "cx", "cy", "a", "b", "x", "z", "l", "start")

    def __init__(self, sx=0.0, sy=0.0, cx=0.0, cy=0.0, a=0, b=0, x=0, z=0, l=0, start=0):
        self.sx, self.sy, self.cx, self.cy = float(sx), float(sy), float(cx), float(cy)
        self.a, self.b, self.x, self.z, self.l, self.start = int(a), int(b), int(x), int(z), int(l), int(start)

    def short(self):
        s = []
        for k in ("sx", "sy", "cx", "cy"):
            v = getattr(self, k)
            if v:
                s.append("%s%+.2f" % (k, v))
        s += [k for k in ("a", "b", "x", "z", "l", "start") if getattr(self, k)]
        return " ".join(s) or "-"

    def sig(self):
        g = mt._sg
        return (g(self.sx), g(self.sy), g(self.cx), g(self.cy), bool(self.a), bool(self.b), bool(self.x),
                bool(self.z), bool(self.l))


NEUTRAL = Pad()


_RELEASE = "".join("RELEASE %s\n" % b for b in ("A", "B", "X", "Y", "Z", "L", "R", "START", "D_UP", "D_DOWN",
                                                    "D_LEFT", "D_RIGHT"))


def apply_pad(ctrl, pad):
    """The whole pad of this frame in ONE pipe write, FLUSH included, in libmelee's own command format.
    The pilot showed why: written command by command (libmelee's calls) and flushed later, the last port
    sometimes missed the frame Dolphin was polling (lag 2) or was overwritten by the next one.
    'l' presses the DIGITAL L as well as the analog: Melee's air dodge only reads the digital button
    (ftCo_EscapeAir.c, ftCo_80099A58: pressed_buttons & (L|R)); the shield reads either."""
    fs, ft = melee.controller.fix_analog_stick, melee.controller.fix_analog_trigger
    cmd = _RELEASE
    cmd += "SET MAIN %s %s\n" % (fs(0.5 + pad.sx / 2.0), fs(0.5 + pad.sy / 2.0))
    cmd += "SET C %s %s\n" % (fs(0.5 + pad.cx / 2.0), fs(0.5 + pad.cy / 2.0))
    cmd += "SET L %s\nSET R 0\n" % (ft(1.0) if pad.l else 0)
    for flag, name in ((pad.a, "A"), (pad.b, "B"), (pad.x, "X"), (pad.z, "Z"), (pad.l, "L"), (pad.start, "START")):
        if flag:
            cmd += "PRESS %s\n" % name
    ctrl._write(cmd + "FLUSH\n")


# ------------------------------------------------------------------ one port
class Port:
    def __init__(self, port, name, fcfg, beats):
        self.port, self.name, self.fcfg, self.beats = port, name, fcfg, beats
        self.st = self.nana = None
        self.tick = 0
        self.label, self.phase, self.sf = "pre-arm", "pre-arm", 0
        self.planned = set()
        self.role = None
        self.spot = None          # where it idles when no program drives it
        self.dir = None           # facing for the stationary block
        self.home = None          # solo turn
        self.void = None          # solo turn: side of the void (-1 left / +1 right)
        self.rec_cool = 0
        self.upb_used = False
        self.steps = []           # [label, phase, start_frame, end_frame, ok, note]
        self.fails = []
        self.frame = 0
        self.items = []
        self.last_pad = NEUTRAL
        self.seen = set()

    # ---- state
    @property
    def x(self):
        return float(self.st.position.x)

    @property
    def y(self):
        return float(self.st.position.y)

    @property
    def facing(self):
        return 1 if self.st.facing else -1

    @property
    def act(self):
        return aid(self.st)

    def nana_ok(self):
        n = self.nana
        if n is None:
            return True
        a = aid(n)
        if a <= 10 or a in HALO:
            return True        # Nana dead: nothing to wait for
        return bool(n.on_ground) and (a in SETTLED or a in WALKS or a == TURN)

    def settled(self):
        return bool(self.st.on_ground) and self.act in SETTLED and self.nana_ok()

    def special(self, slot):
        d = dict(self.beats["special_defaults"].get(slot, {}))
        d.update(self.fcfg.get(slot, {}))
        return d

    # ---- bookkeeping
    def begin(self, label, phase=None):
        if self.steps and self.steps[-1][3] is None:
            self.steps[-1][3] = self.frame
        self.label = label
        if phase:
            self.phase = phase
        self.sf = 0
        self.seen = set()
        self.steps.append([label, self.phase, self.frame, None, True, ""])

    def fail(self, note):
        self.fails.append({"frame": self.frame, "step": self.label, "note": note})
        if self.steps:
            self.steps[-1][4] = False
            self.steps[-1][5] = (self.steps[-1][5] + "; " if self.steps[-1][5] else "") + note
        log("  P%d %s: FALLO en %s (%s), frame %d" % (self.port, self.name, self.label, note, self.frame))

    def resolve(self, v):
        """'F<k>' toward the facing side, 'B<k>' away, 'V<k>' toward the void, 'H<k>' toward home."""
        if isinstance(v, str):
            k = float(v[1:])
            side = {"F": self.facing, "B": -self.facing, "V": self.void or self.facing,
                    "H": -(self.void or self.facing)}[v[0]]
            return side * k
        return float(v)

    def pad_from(self, spec):
        s = dict(spec)
        return Pad(sx=self.resolve(s.get("sx", 0.0)), sy=self.resolve(s.get("sy", 0.0)),
                   cx=self.resolve(s.get("cx", 0.0)), cy=self.resolve(s.get("cy", 0.0)),
                   a=s.get("a", 0), b=s.get("b", 0), x=s.get("x", 0), z=s.get("z", 0), l=s.get("l", 0))

    def holding_item(self):
        for pr in self.items:
            if (getattr(pr, "owner", 0) == self.port and getattr(pr.type, "name", "") in HELD_ITEMS
                    and abs(float(pr.position.x) - self.x) < 20 and abs(float(pr.position.y) - self.y) < 30):
                return True
        return False


# ------------------------------------------------------------------ reflexes (no program needed)
def recovery_pad(p):
    """Off the stage: back to it (stick toward the stage, jump, then up-B). FD only."""
    toward = -sgn(p.x) or 1
    st = p.st
    if p.rec_cool > 0:
        p.rec_cool -= 1
        return Pad(sx=toward)
    if p.act in SPECIAL_FALL or int(getattr(st, "hitstun_frames_left", 0) or 0) > 0:
        return Pad(sx=toward)
    vy = float(st.speed_y_self)
    if p.y < -10 and int(st.jumps_left) > 0 and vy <= 0:
        p.rec_cool = 12
        return Pad(sx=toward, x=1)
    if p.y < -30 and int(st.jumps_left) == 0 and not p.upb_used:
        p.upb_used, p.rec_cool = True, 30
        return Pad(sx=toward * 0.7, sy=0.7, b=1)
    return Pad(sx=toward)


def recover_pad(p):
    """Whatever brings the fighter back to actionable: halo, lying down, ledge, off stage."""
    st, a = p.st, p.act
    if st.on_ground:
        p.upb_used = False
    if a in HALO:
        return Pad(sy=-1.0) if p.tick % 4 == 0 else NEUTRAL
    if a in DOWN_WAIT:
        return Pad(sy=1.0) if p.tick % 6 == 0 else NEUTRAL
    if a in CLIFF and "offstage" not in p.planned:
        return Pad(sx=-sgn(p.x)) if p.tick % 6 == 0 else NEUTRAL
    if not st.on_ground and (abs(p.x) > EDGE + 0.5 or p.y < -3):
        return recovery_pad(p)
    return NEUTRAL


def others(p, D):
    for q in D.ports:
        if q is not p and q.st is not None:
            yield q
            if q.nana is not None and aid(q.nana) > 10:
                yield q.nana


def blocked(p, D, s, gap=10.0):
    """Someone stands within gap u ahead in direction s: wait instead of walking into them."""
    for q in others(p, D):
        qx = float(q.position.x) if hasattr(q, "position") else q.x
        qy = float(q.position.y) if hasattr(q, "position") else q.y
        d = s * (qx - p.x)
        if 0 < d < gap and abs(qy - p.y) < 15:
            return True
    return False


def idle_pad(p, D):
    if not (p.settled() or (p.st.on_ground and (p.act in WALKS or p.act == TURN))):
        return recover_pad(p)
    if p.spot is not None and abs(p.x - p.spot) > 4.0:
        s = sgn(p.spot - p.x)
        return NEUTRAL if blocked(p, D, s) else Pad(sx=0.5 * s)
    return NEUTRAL


# ------------------------------------------------------------------ single-port step generators (yield Pad)
def g_settle(p, need=2, timeout=900):
    k = t = 0
    while True:
        k = k + 1 if p.settled() else 0
        if k >= need:
            return True
        if t >= timeout:
            p.fail("no vuelve a ser accionable en %d frames (accion %d)" % (timeout, p.act))
            return False
        t += 1
        yield recover_pad(p)


def g_walk_to(p, D, tx, tol=2.5, timeout=600, avoid=True):
    t = 0
    while True:
        if not (p.st.on_ground and (p.act in SETTLED or p.act in WALKS or p.act == TURN)):
            ok = yield from g_settle(p)
            if not ok:
                return False
        dx = tx - p.x
        if abs(dx) <= tol:
            yield NEUTRAL
            return (yield from g_settle(p))
        if t >= timeout:
            p.fail("no llega a x=%.1f (x=%.1f)" % (tx, p.x))
            yield NEUTRAL
            return False
        t += 1
        s = sgn(dx)
        if avoid and blocked(p, D, s):
            yield NEUTRAL
            continue
        yield Pad(sx=s * (0.6 if abs(dx) > 10 else 0.38))


def g_face(p, d):
    for _ in range(3):
        if p.facing == d:
            return True
        ok = yield from g_settle(p)
        if not ok:
            return False
        t = 0
        while p.facing != d and t < 8:
            yield Pad(sx=0.4 * d)
            t += 1
        yield NEUTRAL
        ok = yield from g_settle(p)
    if p.facing != d:
        p.fail("no se gira")
        return False
    return True


def g_goto(p, D, x, d=None, tol=2.5, avoid=True):
    if x is not None:
        p.spot = x
        yield from g_walk_to(p, D, x, tol=tol, avoid=avoid)
    if d:
        yield from g_face(p, d)
    return (yield from g_settle(p))


def g_hold(p, until, timeout=2400):
    t = 0
    while not until() and t < timeout:
        t += 1
        yield recover_pad(p) if not p.settled() else NEUTRAL


def g_full_hop(p, timeout=20):
    """Jump button held through the jumpsquat (full hop), released on the first airborne frame
    (so Peach does not float). Returns once airborne."""
    yield Pad(x=1)
    t = 0
    while (p.st.on_ground or p.act == KNEE_BEND) and t < timeout:
        yield Pad(x=1)
        t += 1
    return not p.st.on_ground


def g_wait_air(p, frames, timeout=30):
    t = n = 0
    while n < frames and t < timeout:
        n = n + 1 if not p.st.on_ground else 0
        t += 1
        yield NEUTRAL


def g_seq(p, seq):
    for n, spec in seq:
        pad = p.pad_from(spec)
        for _ in range(int(n)):
            yield pad


# ---- stationary / solo step kinds
# What each step must show at least once (Melee action ids) to count as done; otherwise it is retried once.
# Attack steps also accept a fighter-specific state (>= 341): G&W's jab, Link's second fsmash, Ness's fsmash...
EXPECT = {"sync-crouch": {39, 40}, "crouch": {39, 40}, "jab": {44}, "jab-rapid": {44}, "ftilt": set(range(51, 56)),
          "utilt": {56}, "dtilt": {57}, "fsmash": set(range(58, 63)), "usmash": {63}, "dsmash": {64},
          "fsmash-charged": set(range(58, 63)), "shield": {178, 179}, "spotdodge": {235}, "shorthop": {25, 26},
          "fullhop": {25, 26}, "doublejump": {27, 28}, "fastfall": {25, 26}, "nair": {65}, "fair": {66}, "bair": {67},
          "uair": {68}, "dair": {69}, "airdodge": {236}, "walk-slow": WALKS, "walk-fast": WALKS, "dash": {20},
          "run": {21}, "dash-back": {18, 20}, "dash-attack": {50}, "wavedash-fwd": {236}, "wavedash-back": {236},
          "roll-fwd": {233}, "roll-back": {234}}
ATTACKS = {"jab", "jab-rapid", "ftilt", "utilt", "dtilt", "fsmash", "usmash", "dsmash", "fsmash-charged", "nair", "fair",
           "bair", "uair", "dair", "dash-attack", "doublejump"}


def g_step(p, D, st):
    exp = EXPECT.get(st["label"])
    for attempt in range(2):
        yield from g_step_body(p, D, st, attempt)
        if exp is None or (p.seen & exp) or (st["label"] in ATTACKS and any(a >= 341 for a in p.seen)):
            return True
        p.fail("no aparece %s (vistas %s)" % (sorted(exp)[:6], sorted(p.seen)[:14]))
    return False


def g_step_body(p, D, st, attempt=0):
    k = st["k"]
    p.begin(st["label"] + ("#2" if attempt else ""))
    lane = -(p.void or 0)
    if k == "press":
        if not st.get("no_prewait"):
            yield from g_goto(p, D, p.spot, p.dir)
        yield from g_seq(p, st["seq"])
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "jab":
        yield from g_goto(p, D, p.spot, p.dir)
        for _ in range(st["presses"]):
            yield Pad(a=1)
            for _ in range(st["gap"] - 1):
                yield NEUTRAL
        yield from g_settle(p)
    elif k == "jump":
        yield from g_goto(p, D, p.spot, p.dir)
        if st["hop"] == "full":
            yield from g_full_hop(p)
        else:
            yield Pad(x=1)
            yield from g_wait_air(p, 1, timeout=20)
        t = 0
        if st.get("dj") or st.get("ff"):
            while float(p.st.speed_y_self) > 0 and t < 80:
                t += 1
                yield NEUTRAL
            if st.get("dj"):
                yield Pad(x=1)
            else:
                for _ in range(3):
                    yield Pad(sy=-1.0)
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "aerial":
        yield from g_goto(p, D, p.spot, p.dir)
        yield from g_full_hop(p)
        yield from g_wait_air(p, 3)
        pad = p.pad_from(st["pad"])
        yield pad
        yield pad
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "airdodge":
        yield from g_goto(p, D, p.spot, p.dir)
        yield from g_full_hop(p)
        yield from g_wait_air(p, 6)
        yield Pad(l=1)
        yield Pad(l=1)
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "walk":
        yield from g_goto(p, D, p.home, lane)
        x0, t = p.x, 0
        while abs(p.x - x0) < st["dist"] and t < 120:
            t += 1
            yield Pad(sx=lane * st["stick"])
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "dash":
        yield from g_goto(p, D, p.home, lane)
        for _ in range(st["frames"]):
            yield Pad(sx=lane)
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "run":
        yield from g_goto(p, D, p.home, lane)
        x0, t = p.x, 0
        while abs(p.x - x0) < st["dist"] and t < 90:
            t += 1
            yield Pad(sx=lane)
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "dashback":
        yield from g_goto(p, D, p.home + lane * st["from"], lane)
        for _ in range(st["frames"]):
            yield Pad(sx=-lane)
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "dashattack":
        yield from g_goto(p, D, p.home, lane)
        for _ in range(st["dash_frames"]):
            yield Pad(sx=lane)
        yield Pad(sx=lane, a=1)
        yield Pad(sx=lane, a=1)
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "wavedash":
        start = p.home + lane * st.get("from", 0.0)
        yield from g_goto(p, D, start, lane)
        d = lane if st["dir"] == "lane" else -lane
        yield Pad(x=1)
        t = 0
        while p.st.on_ground and t < 12:
            t += 1
            yield NEUTRAL
        yield Pad(l=1, sx=0.7 * d, sy=-0.7)
        yield Pad(l=1, sx=0.7 * d, sy=-0.7)
        yield NEUTRAL
        yield from g_settle(p)
    elif k == "roll":
        start = p.home + lane * st.get("from", 0.0)
        yield from g_goto(p, D, start, lane)
        d = lane if st["dir"] == "lane" else -lane
        for _ in range(3):
            yield Pad(l=1, sx=d)
        yield NEUTRAL
        yield from g_settle(p)
    else:
        raise ValueError("unknown step kind %s" % k)


def g_special(p, D, slot, air):
    for attempt in range(2):
        ok = yield from g_special_once(p, D, slot, air, attempt)
        if ok:
            return True
    return False


def g_special_once(p, D, slot, air, attempt):
    cfg = p.special(slot)
    lane = -p.void
    p.begin("%s-%s%s" % (slot, "air" if air else "ground", "#2" if attempt else ""))
    face = p.void if cfg.get("face") == "void" else lane
    yield from g_goto(p, D, p.home, face)
    if p.fcfg.get("selfdmg"):
        p.planned.add("selfdmg")
    if air:
        ok = yield from g_full_hop(p)
        yield from g_wait_air(p, 4)
        if not ok or p.st.on_ground:
            p.fail("no despega")
    sx, sy = p.resolve(cfg["stick"][0]), p.resolve(cfg["stick"][1])
    hb, hs = int(cfg.get("hold_b", 2)), int(cfg.get("hold_stick", 2))
    a0 = p.act
    for i in range(max(hb, hs)):
        yield Pad(sx=sx if i < hs else 0.0, sy=sy if i < hs else 0.0, b=1 if i < hb else 0)
    if cfg.get("repress_b"):
        for _ in range(int(cfg["repress_b"])):
            yield NEUTRAL
        yield Pad(b=1)
        yield Pad(b=1)
    # Finish: wait until actionable again; a travelling or steerable move is held inside the lane.
    k = t = 0
    lane_max = D.beats["solo"]["lane_max"]
    seen_special = p.act >= 341 or p.act != a0
    while k < 2 and t < 900:
        k = k + 1 if p.settled() else 0
        seen_special = seen_special or p.act >= 341
        pad = recover_pad(p)
        if not p.settled() and pad is NEUTRAL and lane * (p.x - p.home) > lane_max:
            pad = Pad(sx=-lane)
        t += 1
        yield pad
    if t >= 900:
        p.fail("el especial no termina")
    if not seen_special:
        p.fail("sin estado propio del luchador (>= 341); vistas %s" % sorted(p.seen)[:14])
    if cfg.get("after") == "throw_item":
        yield from g_settle(p)
        if p.holding_item():
            p.begin("%s-%s-throw-item" % (slot, "air" if air else "ground"))
            yield from g_face(p, p.void)
            yield Pad(sx=p.void, a=1)
            yield NEUTRAL
            yield from g_settle(p)
    p.planned.discard("selfdmg")
    return seen_special


def g_ledge(p, D, getup):
    side = p.void
    p.begin("ledge-" + getup)
    yield from g_walk_to(p, D, side * (EDGE - 9.0), tol=3.0)
    yield from g_face(p, side)
    t = 0
    while p.act not in TEETER and abs(p.x) < EDGE - 1.0 and t < 150:
        t += 1
        yield Pad(sx=0.45 * side)
    yield NEUTRAL
    yield from g_settle(p)
    yield from g_face(p, -side)
    p.planned.add("offstage")
    caught = False
    for attempt in range(2):
        if attempt == 0:      # backward wavedash off the edge, facing the stage: falls onto the ledge
            yield Pad(x=1)
            t = 0
            while p.st.on_ground and t < 12:
                t += 1
                yield NEUTRAL
            yield Pad(l=1, sx=0.7 * side, sy=-0.7)
            yield Pad(l=1, sx=0.7 * side, sy=-0.7)
        else:                 # fallback: back jump, then steer to just outside the ledge
            yield from g_settle(p)
            yield from g_face(p, -side)
            yield Pad(x=1, sx=0.5 * side)
            t = 0
            while (p.st.on_ground or p.act == KNEE_BEND) and t < 15:
                t += 1
                yield Pad(x=1, sx=0.5 * side)
        t = 0
        while t < 180:
            if p.act in CLIFF:
                caught = True
                break
            if p.st.on_ground and t > 30 and p.settled():
                break                     # still on the stage: try the other way
            if not p.st.on_ground:
                if p.y < -12:
                    pad = recovery_pad(p)
                elif attempt == 1 and p.y > -2:
                    e = side * (side * (EDGE + 4.0) - p.x)
                    pad = Pad(sx=side * max(-1.0, min(1.0, e / 6.0)))
                else:
                    pad = NEUTRAL
            else:
                pad = NEUTRAL
            t += 1
            yield pad
        if caught:
            break
    if not caught:
        p.fail("no agarra el borde")
        p.planned.discard("offstage")
        yield from g_settle(p)
        return False
    t = 0
    while p.act != CLIFF_WAIT and t < 60:
        t += 1
        yield NEUTRAL
    for _ in range(12):
        yield NEUTRAL
    toward = -side
    if getup == "climb":
        seq = [Pad(sx=toward)] * 2
    elif getup == "roll":
        seq = [Pad(l=1)] * 2
    elif getup == "attack":
        seq = [Pad(a=1)] * 2
    else:
        seq = [Pad(x=1, sx=0.8 * toward)] * 2 + [Pad(sx=0.8 * toward)] * 25
    for pad in seq:
        yield pad
    yield NEUTRAL
    ok = yield from g_settle(p, timeout=400)
    p.planned.discard("offstage")
    return ok


def g_solo_program(p, D):
    for st in D.beats["blocks"]["solo_move"]:
        yield from g_step(p, D, st)
    for slot in ("N",) if D.beats.get("pilot") else "NSUD":
        order = [True, False] if (slot == "D" and p.special("D").get("transform")) else [False, True]
        for air in order:
            yield from g_special(p, D, slot, air)
    cycles = int(p.fcfg.get("ledge_cycles", len(D.beats["blocks"]["ledge_getups"])))
    for getup in D.beats["blocks"]["ledge_getups"][:cycles]:
        yield from g_ledge(p, D, getup)
    p.begin("solo-done")
    yield from g_goto(p, D, p.home, -p.void)


def g_block(p, D, name):
    for st in D.beats["blocks"][name]:
        yield from g_step(p, D, st)
    p.begin(name + "-done")


# ------------------------------------------------------------------ joint (multi-port) generators (yield {port: Pad})
def par(D, items):
    """Run several single-port generators in lockstep. items: [(Port, generator)]."""
    alive = list(items)
    while alive:
        out, nxt = {}, []
        for p, g in alive:
            try:
                out[p.port] = next(g)
                nxt.append((p, g))
            except StopIteration:
                out[p.port] = idle_pad(p, D)
        alive = nxt
        if alive:
            yield out


def g_grab_throw(G, V, D, throw, pummel):
    """G grabs V (who stands still), pummels once if asked, throws in direction throw (F/B/U/D)."""
    G.begin("grab-" + throw)
    grabbed = False
    for attempt in range(3):
        d = sgn(V.x - G.x) or 1
        yield from g_face(G, d)
        best, stall, t = None, 0, 0
        lim = float(G.fcfg.get("grab_dist", 11)) - 2.0 * attempt
        while t < 120:
            dist = abs(V.x - G.x)
            if dist <= lim:
                break
            stall = stall + 1 if (best is not None and dist > best - 0.05) else 0
            best = dist if best is None else min(best, dist)
            if stall >= 8:
                break
            t += 1
            yield Pad(sx=0.45 * d)
        yield NEUTRAL
        yield from g_settle(G)
        yield from g_face(G, sgn(V.x - G.x) or d)
        yield Pad(z=1)
        t = 0
        while t < 45:
            if G.act == CATCH_WAIT or V.act in CAPTURED:
                grabbed = True
            if grabbed and G.act == CATCH_WAIT:
                break
            if t > 8 and G.settled():
                break
            t += 1
            yield NEUTRAL
        if grabbed:
            break
        yield from g_settle(G)
    if not grabbed:
        G.fail("no agarra (%s)" % throw)
        return False
    if pummel:
        G.begin("pummel")
        yield Pad(a=1)
        t = 0
        while t < 6 or (G.act != CATCH_WAIT and t < 60):
            t += 1
            yield NEUTRAL
        G.begin("throw-" + throw)
    else:
        G.label = "throw-" + throw
        G.steps[-1][0] = G.label
    f = G.facing
    stick = {"F": (f, 0.0), "B": (-f, 0.0), "U": (0.0, 1.0), "D": (0.0, -1.0)}[throw]
    for _ in range(2):
        yield Pad(sx=stick[0], sy=stick[1])
    t = presses = 0
    while not G.settled() and t < 600:
        t += 1
        # still holding the victim after the throw input (DK's cargo, a dropped input): press again
        if t % 30 == 0 and V.act in CAPTURED and G.act not in THROWS and presses < 3:
            presses += 1
            yield Pad(sx=stick[0], sy=stick[1])
            continue
        yield recover_pad(G)
    return True


def g_throw_session(D, G, V, gx, throws):
    for i, throw in enumerate(throws):
        # Meet around gx without crossing: G stays on its side of V, V on its own (a back throw flips them).
        side = sgn(V.x - G.x) or 1
        G.phase = V.phase = "throws"
        V.begin("victim-" + throw)
        yield from par(D, [(G, g_goto(G, D, gx - side * 8.0, side, avoid=False)),
                           (V, g_goto(V, D, gx + side * 8.0, avoid=False))])
        done = [False]

        def grabber():
            ok = yield from g_grab_throw(G, V, D, throw, pummel=(i == 0))
            done[0] = True
            return ok
        yield from par(D, [(G, grabber()), (V, g_hold(V, lambda: done[0]))])
        yield from par(D, [(G, g_settle(G)), (V, g_settle(V, timeout=900))])


def g_swap(D, r, nb):
    """r (still to do its solo turn) rolls THROUGH nb (done), so r becomes the extreme one."""
    d = sgn(nb.x - r.x) or 1
    r.begin("swap-roll", "swap")
    for attempt in range(3):
        stop = 15.0 - 3.0 * attempt

        def approach():
            t = 0
            while abs(nb.x - r.x) > stop and t < 600:
                t += 1
                yield Pad(sx=0.5 * d)
            yield NEUTRAL
            yield from g_settle(r)
            yield from g_face(r, d)
            for _ in range(3):
                yield Pad(l=1, sx=d)
            yield NEUTRAL
            yield from g_settle(r)
        yield from par(D, [(r, approach())])
        if sgn(nb.x - r.x) != d:
            return True
    r.fail("no cruza rodando a P%d" % nb.port)
    return False


class Director:
    def __init__(self, beats, ports, n_ports):
        self.beats, self.ports, self.n = beats, ports, n_ports
        self.by_role = {}
        self.notes = []

    def phase(self, name, gens):
        for p in self.ports:
            p.phase = name
        yield from par(self, gens)

    def run(self):
        B = self.beats
        order = sorted(self.ports, key=lambda q: q.x)
        roles = ["L1", "L2", "R2", "R1"] if self.n == 4 else ["L1", "L2", "R1"]
        for p, r in zip(order, roles):
            p.role, p.spot = r, p.x
            self.by_role[r] = p
        n = len(order)
        for i, p in enumerate(order):     # stationary facing: the outer ones face the void, the inner the middle
            p.dir = -1 if i == 0 else (1 if i == n - 1 else (1 if p.x < 0 else -1))
        log("  roles: " + ", ".join("%s=P%d %s (x=%.1f)" % (q.role, q.port, q.name, q.x) for q in order))
        yield from self.phase("sync", [(p, g_block(p, self, "sync")) for p in self.ports])
        yield from self.phase("stationary", [(p, g_block(p, self, "stationary")) for p in self.ports])
        sessions = B["throw_sessions_4p"] if self.n == 4 else B["throw_sessions_3p"]
        for s in sessions:
            G, V = self.by_role[s["pair"][0]], self.by_role[s["pair"][1]]
            for role, x in s["park"].items():
                self.by_role[role].spot = x
            for q in (G, V):
                q.planned.add("contact")
            parked = [self.by_role[r] for r in s["park"]]
            yield from self.phase("park", [(q, g_goto(q, self, q.spot)) for q in sorted(
                parked, key=lambda q: -abs(q.spot - q.x))])
            yield from g_throw_session(self, G, V, s["gx"], B["throws"])
            if s.get("both_ways"):
                yield from g_throw_session(self, V, G, s["gx"], B["throws"])
            for q in (G, V):
                q.planned.discard("contact")
                q.spot = q.x
            for q in parked:
                q.spot = q.x
        yield from self.solo_turns()
        for p in self.ports:
            p.begin("end", "end")
        for _ in range(60):
            yield {}

    def solo_turns(self):
        S = self.beats["solo"]
        remaining = list(self.ports)
        guard = 0
        while remaining and guard < 12:
            guard += 1
            order = sorted(self.ports, key=lambda q: q.x)
            if order[0] in remaining:
                a, side = order[0], -1
            elif order[-1] in remaining:
                a, side = order[-1], 1
            else:
                idx = sorted((min(order.index(r), len(order) - 1 - order.index(r)), order.index(r)) for r in remaining)
                i = idx[0][1]
                nb = order[i - 1] if i <= len(order) - 1 - i else order[i + 1]
                yield from g_swap(self, order[i], nb)
                continue
            rest = [q for q in order if q is not a]
            spots = S["park_4p"] if len(rest) == 3 else S["park_3p"]
            spots = sorted((-side) * s for s in spots)
            for q, s in zip(rest, spots):
                q.spot = s
            a.home, a.void, a.spot = side * S["home_x"], side, side * S["home_x"]
            log("  turno en solitario: P%d %s (vacio a la %s); aparcados %s" % (
                a.port, a.name, "izquierda" if side < 0 else "derecha",
                ", ".join("P%d->%.0f" % (q.port, q.spot) for q in rest)))
            yield from self.phase("park", [(q, g_goto(q, self, q.spot)) for q in rest]
                                  + [(a, g_goto(a, self, a.home, -side))])
            for q in self.ports:
                q.phase = "solo-P%d" % a.port
            yield from par(self, [(a, g_solo_program(a, self))])
            remaining.remove(a)
            if self.beats.get("pilot"):
                break


# ------------------------------------------------------------------ guard: the user and the foreground
def idle_seconds():
    class LII(ctypes.Structure):
        _fields_ = [("cbSize", ctypes.c_uint), ("dwTime", ctypes.c_uint)]
    lii = LII()
    lii.cbSize = ctypes.sizeof(LII)
    if not ctypes.windll.user32.GetLastInputInfo(ctypes.byref(lii)):
        return None
    return ((ctypes.windll.kernel32.GetTickCount() - lii.dwTime) & 0xFFFFFFFF) / 1000.0


class Guard(threading.Thread):
    """Every 0.25 s: who owns the foreground, and has the user touched the PC since the run began?
    The first user input after the start stops the run (kill of this run's Dolphin PID only)."""

    def __init__(self, pid, on_abort):
        super().__init__(daemon=True)
        self.pid, self.on_abort = pid, on_abort
        self.t0 = time.time()
        self.idle0 = idle_seconds()
        self.samples = self.fg_dolphin = 0
        self.fg_events = []
        self.user_returned = None
        self.stop = False
        self._was_fg = False

    def run(self):
        while not self.stop:
            fg = mt.foreground_pid()
            idle = idle_seconds()
            el = time.time() - self.t0
            self.samples += 1
            is_fg = fg == self.pid
            if is_fg:
                self.fg_dolphin += 1
            if is_fg != self._was_fg:
                self.fg_events.append({"t": round(el, 2), "dolphin_foreground": is_fg, "idle_s": idle})
                self._was_fg = is_fg
            if idle is not None and idle + 0.5 < el and idle < 3.0 and self.user_returned is None:
                self.user_returned = {"t": round(el, 2), "idle_s": idle, "dolphin_foreground": is_fg}
                self.on_abort("user_returned")
            time.sleep(0.25)


def lab_processes():
    """Running Dolphin (any) and tModLoader instances of the lab: we never launch next to them."""
    out = []
    # the lab's save folder is <MELEE_LAB_ROOT>\\tmlsave; without the variable any folder named tmlsave counts (refusing is the safe side)
    root = os.environ.get("MELEE_LAB_ROOT", "").rstrip("\\/")
    lab_save = re.escape(os.path.basename(root) + "\\tmlsave" if root else "tmlsave").replace("'", "''")
    try:
        r = subprocess.run(["powershell", "-NoProfile", "-Command",
                            "Get-CimInstance Win32_Process | Where-Object { $_.Name -match 'Dolphin' -or "
                            "$_.CommandLine -match '" + lab_save + "' } | ForEach-Object { \"$($_.ProcessId)|$($_.Name)|$($_.CommandLine)\" }"],
                           capture_output=True, text=True, timeout=60)
        for line in r.stdout.splitlines():
            if line.strip():
                out.append(line.strip())
    except Exception as e:
        out.append("error: %r" % e)
    return out


# ------------------------------------------------------------------ one group
def run_group(args, beats, gcfg):
    t_start = time.time()
    gid = gcfg["id"]
    ports_cfg = {int(k): v.upper() for k, v in gcfg["ports"].items()}
    n_ports = len(ports_cfg)
    os.makedirs(args.out_dir, exist_ok=True)
    meta_path = os.path.join(args.out_dir, gid + ".meta.json")
    meta = {"group": gid, "ports": {str(k): v for k, v in ports_cfg.items()}, "beats_file": os.path.abspath(args.beats),
            "tool": "tools/melee_trace_4p.py", "started": time.strftime("%Y-%m-%dT%H:%M:%S")}

    def write_meta():
        json.dump(meta, open(meta_path, "w", encoding="utf-8"), indent=1, default=str)

    # ---- preconditions (refuse = exit 5, nothing launched)
    procs = lab_processes()
    idle0 = idle_seconds()
    exe = mt.resolve_exe(args.dolphin)
    sys_ini = os.path.join(os.path.dirname(exe), "Sys", "GameSettings", "GALE01r2.ini")
    ini_before = mt.sha256(sys_ini)
    meta.update(precheck_processes=procs, precheck_idle_s=idle0, dolphin_exe=exe, sys_ini_sha256_before=ini_before)
    why = []
    if procs:
        why.append("otra Dolphin / tModLoader del laboratorio en marcha: %s" % procs)
    if idle0 is not None and idle0 < args.min_idle:
        why.append("el usuario estuvo activo hace %.0f s (< %.0f s)" % (idle0, args.min_idle))
    if ini_before != NOUCF_INI_SHA and not args.allow_other_ini:
        why.append("el GALE01r2.ini del laboratorio no es el sin UCF (%s)" % ini_before)
    if why:
        meta.update(exit_code=5, refused=why)
        write_meta()
        log("RECHAZADO: " + " | ".join(why))
        return 5

    ids = mt.load_ids(os.path.join(args.out_dir, "fighter_ids.json"))
    expect = {p: ids["table"].get(n) for p, n in ports_cfg.items()}
    meta["ids"] = {str(p): e for p, e in expect.items()}
    meta["ids_source"] = ids.get("source")
    fighters = beats["fighters"]
    ports = []
    for pn in sorted(ports_cfg):
        name = ports_cfg[pn]
        ports.append(Port(pn, name, fighters.get(name, {}), beats))
    by_port = {p.port: p for p in ports}

    stage = getattr(melee.Stage, beats.get("stage", "FINAL_DESTINATION"))
    menu = melee.MenuHelper() if callable(melee.MenuHelper) else melee.MenuHelper
    replay_tmp = tempfile.mkdtemp(prefix="_slp_%s_" % gid, dir=args.out_dir)
    console = melee.Console(path=exe, fullscreen=False, save_replays=True, replay_dir=replay_tmp + os.sep,
                            replay_monthly_folders=False)
    user_ini = os.path.join(console._get_dolphin_home_path(), "GameSettings", "GALE01r2.ini")
    meta["ucf_in_user_ini"] = (b"UCF" in open(user_ini, "rb").read()) if os.path.isfile(user_ini) else None
    ctrls = {pn: melee.Controller(console=console, port=pn, type=melee.ControllerType.STANDARD) for pn in ports_cfg}
    proc = mt.launch_no_focus(console, args.iso)
    dpid = proc.pid
    meta["dolphin_pid"] = dpid
    log("[%s] Dolphin lanzado sin activar, PID %d; puertos %s" % (gid, dpid, ports_cfg))

    abort = {"why": None}

    def on_abort(why):
        if abort["why"] is None:
            abort["why"] = why
            log("PARADA (%s): mato el Dolphin PID %d" % (why, dpid))
            try:
                proc.kill()
            except Exception:
                pass
    guard = Guard(dpid, on_abort)
    guard.start()

    last = [time.time(), False]

    def watchdog():
        while not last[1]:
            time.sleep(5)
            now = time.time()
            if last[1]:
                return
            if now - last[0] > 90 or now - t_start > args.timeout:
                log("FALLO (perro guardian): %s" % ("90 s sin frames" if now - last[0] > 90 else "tiempo total"))
                faulthandler.dump_traceback(file=sys.stdout, all_threads=True)
                on_abort("watchdog")
                return
    threading.Thread(target=watchdog, daemon=True).start()

    rc = 0
    if not console.connect():
        log("FALLO: no conecta con Dolphin")
        rc = 1
    elif not all(c.connect() for c in ctrls.values()):
        log("FALLO: no conectan los mandos virtuales")
        rc = 1

    files = {p.port: open(os.path.join(args.out_dir, "%s_P%d_%s.jsonl" % (gid, p.port, p.name)), "w", encoding="utf-8")
             for p in ports}
    D = Director(beats, ports, n_ports)
    director = None
    phase = "menus"
    stable = 0
    arm_frame = None
    written = 0
    dirty = {p.port: {"frames": 0, "first": None, "episodes": [], "by_cause": {}} for p in ports}
    stock0 = {}
    prev = {}
    fg_frame = []
    try:
        while rc == 0 and abort["why"] is None:
            if time.time() - t_start > args.timeout:
                rc = 1
                log("FALLO: tiempo total agotado")
                break
            state = console.step()
            if state is None:
                continue
            last[0] = time.time()
            if state.menu_state not in (melee.Menu.IN_GAME, melee.Menu.SUDDEN_DEATH):
                if phase not in ("menus",):
                    log("FALLO: la partida termino en la fase %s" % phase)
                    rc = 1
                    break
                for pn in sorted(ports_cfg, reverse=True):     # port 1 last: it picks FD and starts
                    menu.menu_helper_simple(state, ctrls[pn], character_selected=getattr(melee.Character, ports_cfg[pn]),
                                            stage_selected=stage, costume=0 if pn == 1 else pn,
                                            autostart=(pn == 1), swag=False)
                continue
            if phase == "menus":
                phase = "entry"
                log("  en partida (frame %d)" % state.frame)
            for p in ports:
                p.st = state.players.get(p.port)
                p.nana = getattr(p.st, "nana", None) if p.st is not None else None
                p.items = state.projectiles
                p.frame = int(state.frame)
                p.tick += 1
            if any(p.st is None for p in ports):
                for c in ctrls.values():
                    c.release_all()
                continue

            if phase == "entry":
                for c in ctrls.values():
                    c.release_all()
                stable = stable + 1 if all(p.settled() and p.act == WAIT and (p.nana is None or aid(p.nana) == WAIT)
                                           for p in ports) else 0
                if stable >= 2:
                    phase = "run"
                    arm_frame = int(state.frame)
                    for p in ports:
                        stock0[p.port] = int(p.st.stock)
                    meta["arm_frame"] = arm_frame
                    meta["arm"] = {str(p.port): {"x": mt._f(p.x), "y": mt._f(p.y), "facing": p.facing,
                                                 "nana_x": mt._f(p.nana.position.x) if p.nana is not None else None}
                                   for p in ports}
                    log("  armado en el frame %d: %s" % (arm_frame, ", ".join("P%d %s x=%.2f" % (p.port, p.name, p.x)
                                                                               for p in ports)))
                    director = D.run()
                elif state.frame > 600:
                    log("FALLO: los luchadores no quedan quietos tras la entrada")
                    rc = 1
                    break
                else:
                    continue

            # ---- inputs FIRST: the four pads leave right after the frame arrives (one pipe write each)
            planned_obs = {p.port: set(p.planned) for p in ports}   # flags under which this frame was produced
            for p in ports:
                p.seen.add(p.act)
            try:
                pads = next(director)
            except StopIteration:
                pads = None
            sent = {}
            if pads is not None:
                for p in ports:
                    pad = pads.get(p.port)
                    if pad is None:
                        pad = idle_pad(p, D)
                    apply_pad(ctrls[p.port], pad)
                    p.last_pad = sent[p.port] = pad

            # ---- then record this frame; its step is the one whose inputs just went out
            for p in ports:
                st = p.st
                a = p.act
                pct = float(st.percent)
                lag = float(getattr(st, "hitlag_left", 0) or 0)
                pv = prev.get(p.port)
                why = []
                pl = planned_obs[p.port]
                contact = "contact" in pl
                if pv is not None:
                    hit = pct > pv["pct"] + 1e-6
                    if (hit or a in CAPTURED) and not contact and not ("selfdmg" in pl and hit and a not in CAPTURED):
                        why.append("hit_unplanned")
                    if lag > 0 and pv["lag"] <= 0 and not contact and "selfdmg" not in pl:
                        why.append("hitlag_unplanned")
                if a <= mt.DEAD_MAX_ACTION or int(st.stock) < stock0[p.port]:
                    why.append("ko")
                if abs(p.x) > EDGE + mt.EDGE_MARGIN and not st.on_ground and "offstage" not in pl:
                    why.append("offstage_unplanned")
                nrow = None
                if p.nana is not None:
                    n = p.nana
                    na = aid(n)
                    npct = float(n.percent)
                    nrow = {"x": mt._f(n.position.x), "y": mt._f(n.position.y),
                            "action": n.action.name if hasattr(n.action, "name") else str(na), "action_id": na,
                            "pct": mt._f(npct, 2)}
                    if pv is not None and pv.get("npct") is not None:
                        if npct > pv["npct"] + 1e-6 and not contact:
                            why.append("nana_hit_unplanned")
                        if na <= mt.DEAD_MAX_ACTION and pv["na"] > mt.DEAD_MAX_ACTION:
                            why.append("nana_ko")
                prev[p.port] = {"pct": pct, "lag": lag, "npct": float(p.nana.percent) if p.nana is not None else None,
                                "na": aid(p.nana) if p.nana is not None else 99}
                row = {"f": int(state.frame), "port": p.port, "char": p.name, "phase": p.phase, "step": p.label,
                       "sf": p.sf, "action": st.action.name if hasattr(st.action, "name") else str(a), "action_id": a,
                       "action_frame": mt._i(st.action_frame), "px": mt._f(st.position.x), "py": mt._f(st.position.y),
                       "vx_ground": mt._f(st.speed_ground_x_self), "vx_air": mt._f(st.speed_air_x_self),
                       "vy": mt._f(st.speed_y_self), "vx_attack": mt._f(st.speed_x_attack),
                       "vy_attack": mt._f(st.speed_y_attack), "grounded": bool(st.on_ground), "jumps": mt._i(st.jumps_left),
                       "facing": bool(st.facing), "pct": mt._f(pct, 2), "stun": mt._i(st.hitstun_frames_left),
                       "lag": mt._i(lag), "invuln": mt._i(st.invulnerability_left), "shield": mt._f(st.shield_strength, 3),
                       "stock": mt._i(st.stock), "planned": sorted(pl), "dirty": why,
                       "in": sent[p.port].short() if p.port in sent else "-"}
                if nrow is not None:
                    row["nana"] = nrow
                p.sf += 1
                files[p.port].write(json.dumps(row) + "\n")
                dd = dirty[p.port]
                if why:
                    dd["frames"] += 1
                    for c in why:
                        dd["by_cause"].setdefault(c, {"frame": row["f"], "step": row["step"], "phase": row["phase"]})
                    if dd["first"] is None:
                        dd["first"] = {"frame": row["f"], "step": row["step"], "phase": row["phase"], "causes": why}
                        log("  P%d %s: frame sucio %d (%s/%s): %s" % (p.port, p.name, row["f"], row["phase"], row["step"],
                                                                     "+".join(why)))
                    ep = dd["episodes"]
                    if ep and ep[-1]["end"] == row["f"] - 1 and ep[-1]["causes"] == why:
                        ep[-1]["end"] = row["f"]
                    else:
                        ep.append({"start": row["f"], "end": row["f"], "causes": why, "step": row["step"],
                                   "phase": row["phase"]})
            written += 1
            if pads is None:
                phase = "tail"
                break
            if written % 600 == 0:
                for fh in files.values():
                    fh.flush()
                log("  %d frames; %s" % (written, " | ".join("P%d %s/%s" % (p.port, p.phase, p.label) for p in ports)))
            if written > args.max_frames:
                log("FALLO: mas de %d frames sin acabar el guion" % args.max_frames)
                rc = 1
                break

        # ---- tail: let Slippi write every frame, then pause and L+R+A+Start by the clock (as the 1v1)
        if rc == 0 and abort["why"] is None and phase == "tail":
            n = 0
            while n < 60:
                state = console.step()
                if state is None:
                    continue
                last[0] = time.time()
                for c in ctrls.values():
                    c.release_all()
                n += 1
            c1 = ctrls[1]
            c1.press_button(melee.Button.BUTTON_START)
            c1.flush()
            time.sleep(0.15)
            c1.release_all()
            c1.flush()
            time.sleep(0.6)
            for b in (melee.Button.BUTTON_L, melee.Button.BUTTON_R, melee.Button.BUTTON_A, melee.Button.BUTTON_START):
                c1.press_button(b)
            c1.flush()
            time.sleep(1.0)
            c1.release_all()
            c1.flush()
            time.sleep(3.0)
            meta["quit"] = "pause + L+R+A+Start sent by the clock"
    finally:
        for fh in files.values():
            fh.close()
        guard.stop = True
        last[1] = True
        mt.shutdown_console(console, proc)

    # ---- after Dolphin
    meta["dolphin_pid_alive_after_stop"] = mt.pid_alive(dpid)
    meta["sys_ini_sha256_after"] = mt.sha256(sys_ini)
    meta["sys_ini_changed_by_run"] = meta["sys_ini_sha256_after"] != ini_before
    meta["guard"] = {"samples": guard.samples, "dolphin_foreground_samples": guard.fg_dolphin,
                     "foreground_events": guard.fg_events, "user_returned": guard.user_returned,
                     "idle_at_launch_s": guard.idle0}
    meta["abort"] = abort["why"]
    meta["frames_written"] = written
    meta["roles"] = {str(p.port): p.role for p in ports}
    meta["steps"] = {str(p.port): [{"label": s[0], "phase": s[1], "start": s[2], "end": s[3], "ok": s[4], "note": s[5]}
                                   for s in p.steps] for p in ports}
    meta["failures"] = {str(p.port): p.fails for p in ports}
    meta["contamination"] = {str(pn): d for pn, d in dirty.items()}
    unplanned = {pn for pn, d in dirty.items() if d["by_cause"]}
    slps = sorted(glob.glob(os.path.join(replay_tmp, "**", "*.slp"), recursive=True), key=os.path.getmtime)
    meta["slp_found"] = len(slps)
    slp_out = os.path.join(args.out_dir, gid + ".slp")
    if slps:
        os.replace(slps[-1], slp_out)
        meta["slp"] = slp_out
        try:
            meta["slp_check"] = slp_check(slp_out, args.out_dir, gid, ports_cfg, expect)
        except Exception as e:
            meta["slp_check"] = {"error": repr(e)}
    else:
        log("FALLO: Slippi no dejo ninguna .slp")
        rc = rc or 1
    try:
        if not os.listdir(replay_tmp):
            os.rmdir(replay_tmp)
    except OSError:
        pass
    if abort["why"] == "user_returned":
        rc = 4
    elif abort["why"]:
        rc = 1
    meta["wall_seconds"] = round(time.time() - t_start, 1)
    meta["exit_code"] = 3 if (rc == 0 and unplanned) else rc
    write_meta()
    log("[%s] fin: rc %s, %d frames, fallos %s, contaminacion %s, foreground Dolphin %d/%d muestras (%.0f s)" % (
        gid, meta["exit_code"], written, {k: len(v) for k, v in meta["failures"].items()},
        {k: (v["first"] or {}).get("frame") for k, v in meta["contamination"].items()},
        guard.fg_dolphin, guard.samples, meta["wall_seconds"]))
    return meta["exit_code"]


# ------------------------------------------------------------------ .slp checks (4 ports)
def slp_check(slp, out_dir, gid, ports_cfg, expect):
    s = mt.slp_parse(slp)
    st = s["start"]
    f32 = lambda ev, o: struct.unpack(">f", ev[o:o + 4])[0]
    u32 = lambda ev, o: struct.unpack(">I", ev[o:o + 4])[0]
    out = {"slp": slp, "finalized": s["finalized"], "game_end_event": s["end"] is not None,
           "slp_version": "%d.%d.%d" % (st[1], st[2], st[3]), "ext_char": [st[0x65 + 0x24 * p] for p in range(4)],
           "player_type": [st[0x66 + 0x24 * p] for p in range(4)], "game_start_rng_seed": u32(st, 0x13D), "ports": {}}
    for pn, name in ports_cfg.items():
        P = pn - 1
        rows = [json.loads(l) for l in open(os.path.join(out_dir, "%s_P%d_%s.jsonl" % (gid, pn, name)), encoding="utf-8")]
        pf = sorted(k[0] for k in s["post"] if k[1] == P and k[2] == 0)
        miss = bad = 0
        seeds = 0
        for r in rows:
            ev = s["post"].get((r["f"], P, 0))
            if ev is None:
                miss += 1
                continue
            bad += abs(f32(ev, 0x0A) - r["px"]) > 2e-3 or abs(f32(ev, 0x0E) - r["py"]) > 2e-3
            seeds += s["pre"].get((r["f"], P, 0)) is not None
        ok = tot = 0
        first_bad = []
        for r in rows:
            if r.get("in") in (None, "-"):
                continue
            want = sig_from_short(r["in"])
            pe = s["pre"].get((r["f"] + 1, P, 0))
            if pe is None:
                continue
            btn = struct.unpack(">H", pe[0x31:0x33])[0]
            got = (mt._sg(f32(pe, 0x19)), mt._sg(f32(pe, 0x1D)), mt._sg(f32(pe, 0x21)), mt._sg(f32(pe, 0x25)),
                   bool(btn & 0x0100), bool(btn & 0x0200), bool(btn & 0x0400), bool(btn & 0x0010), f32(pe, 0x33) > 0.3)
            tot += 1
            if got == want:
                ok += 1
            elif len(first_bad) < 10:
                first_bad.append(r["f"])
        e = expect.get(pn) or {}
        out["ports"][str(pn)] = {
            "character": name, "frames": [pf[0], pf[-1]] if pf else None,
            "post_char_ids": sorted({s["post"][(f, P, 0)][7] for f in pf}),
            "expected_internal": e.get("internal"), "expected_css": e.get("css"),
            "css_ok": out["ext_char"][P] == e.get("css"),
            "has_follower": any(k[1] == P and k[2] == 1 for k in s["post"]),
            "truth_rows": len(rows), "rows_missing_in_slp": miss, "rows_xy_mismatch": bad, "pre_frames_with_seed": seeds,
            "inputs_matching_lag1": ok, "inputs_checked": tot, "first_input_mismatch_frames": first_bad}
    return out


def sig_from_short(s):
    v = {"sx": 0.0, "sy": 0.0, "cx": 0.0, "cy": 0.0}
    b = set()
    if s and s != "-":
        for tok in s.split():
            if tok[:2] in v and len(tok) > 2:
                v[tok[:2]] = float(tok[2:])
            else:
                b.add(tok)
    g = mt._sg
    return (g(v["sx"]), g(v["sy"]), g(v["cx"]), g(v["cy"]), "a" in b, "b" in b, "x" in b, "z" in b, "l" in b)


# ------------------------------------------------------------------ batch: one process per group, with the guard
def batch(args, beats):
    gids = [g["id"] for g in beats["groups"]] if args.batch == "all" else args.batch.split(",")
    summary = {"started": time.strftime("%Y-%m-%dT%H:%M:%S"), "groups": {}}
    deadline = time.time() + args.batch_hours * 3600
    for gid in gids:
        tries = []
        while len(tries) < 3 and time.time() < deadline:
            # wait for: no lab Dolphin / tModLoader, and the user idle >= min_idle
            while time.time() < deadline:
                procs = lab_processes()
                idle = idle_seconds() or 0
                if not procs and idle >= args.min_idle:
                    break
                log("[batch] %s espera: procesos %s, inactividad %.0f s" % (gid, procs, idle))
                time.sleep(30)
            logp = os.path.join(args.out_dir, gid + ".log")
            cmd = [sys.executable, "-u", os.path.abspath(__file__), "--group", gid, "--beats", args.beats,
                   "--out-dir", args.out_dir, "--dolphin", args.dolphin, "--iso", args.iso,
                   "--min-idle", str(args.min_idle), "--timeout", str(args.timeout)]
            t0 = time.time()
            with open(logp, "w", encoding="utf-8") as fh:
                rc = subprocess.run(cmd, stdout=fh, stderr=subprocess.STDOUT).returncode
            tries.append({"rc": rc, "seconds": round(time.time() - t0, 1), "log": logp})
            log("[batch] %s intento %d: rc %d (%.0f s)" % (gid, len(tries), rc, time.time() - t0))
            if rc in (0, 3):
                break
            if rc == 4:
                log("[batch] el usuario volvio: espero a que vuelva a estar inactivo")
            time.sleep(10)
        summary["groups"][gid] = tries
        json.dump(summary, open(os.path.join(args.out_dir, "batch_summary.json"), "w", encoding="utf-8"), indent=1)
    summary["finished"] = time.strftime("%Y-%m-%dT%H:%M:%S")
    json.dump(summary, open(os.path.join(args.out_dir, "batch_summary.json"), "w", encoding="utf-8"), indent=1)
    log("[batch] fin: %s" % {k: [t["rc"] for t in v] for k, v in summary["groups"].items()})
    return 0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--beats", default=BEATS4)
    ap.add_argument("--group", default=None)
    ap.add_argument("--batch", default=None, help="G1,G2,... or all")
    ap.add_argument("--plan", action="store_true")
    ap.add_argument("--check-slp", default=None)
    ap.add_argument("--dolphin", default=LAB_DOLPHIN)
    ap.add_argument("--iso", default=ISO)
    ap.add_argument("--out-dir", default=OUT_DIR)
    ap.add_argument("--min-idle", type=float, default=120.0, help="seconds the user must have been idle before a launch")
    ap.add_argument("--timeout", type=float, default=1200.0)
    ap.add_argument("--max-frames", type=int, default=36000)
    ap.add_argument("--batch-hours", type=float, default=4.0)
    ap.add_argument("--allow-other-ini", action="store_true")
    ap.add_argument("--pilot", action="store_true", help="short plan: checks menus, spawns, arm and the loop")
    args = ap.parse_args()
    beats = json.load(open(args.beats, encoding="utf-8"))
    if args.pilot:   # a cut-down plan, written to <G>_pilot.* so it never mixes with the real truth
        B = beats["blocks"]
        B["stationary"] = B["stationary"][:3] + [s for s in B["stationary"] if s["label"] in ("fair", "airdodge")]
        B["solo_move"] = B["solo_move"][:2]
        B["ledge_getups"] = B["ledge_getups"][:1]
        beats["throws"] = ["F"]
        beats["pilot"] = True
        for g in beats["groups"]:
            g["id"] = g["id"] + "_pilot"
        groups_p = {g["id"][:-6]: g for g in beats["groups"]}
    groups = {g["id"]: g for g in beats["groups"]}
    if args.pilot:
        groups = groups_p
    if args.plan:
        for g in beats["groups"]:
            print(g["id"], g["ports"], "-", g["why"])
        print("blocks:", {k: [s.get("label", s) if isinstance(s, dict) else s for s in v] for k, v in beats["blocks"].items()})
        return 0
    if args.check_slp:
        gid = os.path.splitext(os.path.basename(args.check_slp))[0]
        g = groups[gid]
        pc = {int(k): v.upper() for k, v in g["ports"].items()}
        ids = mt.load_ids(os.path.join(os.path.dirname(args.check_slp), "fighter_ids.json"))
        print(json.dumps(slp_check(args.check_slp, os.path.dirname(args.check_slp), gid, pc,
                                   {p: ids["table"].get(n) for p, n in pc.items()}), indent=1))
        return 0
    if args.batch:
        return batch(args, beats)
    if not args.group or args.group not in groups:
        ap.error("--group G1..G7 (or --batch / --plan / --check-slp)")
    return run_group(args, beats, groups[args.group])


if __name__ == "__main__":
    sys.exit(main())
