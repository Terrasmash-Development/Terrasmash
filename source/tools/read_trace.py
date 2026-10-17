#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Read melee_trace.jsonl and check it against the extracted frame data.

This is the in-game half of the oracle. The headless bench proves the rules are right;
this proves the rules the RUNNING GAME executed are the same ones, with Terraria's
collision, lighting and update order underneath.

Every check names what it compares against, so a pass means something specific.

Usage:
    python read_trace.py [path-to-melee_trace.jsonl]
"""
import collections
import json
import os
import sys

DEFAULT = os.environ.get("MELEE_TRACE") or ""

# Expected first hitbox frame and first actionable frame, from MarioMoves.cs, which came
# from the subaction scripts. A mismatch means the running game is not doing what the
# extraction says.
EXPECTED = {
    "Jab1":       (2, 17),
    "Jab2":       (2, 19),
    "Jab3":       (4, 23),
    "DashAttack": (6, 39),
    "FTilt":      (5, 34),
    "UTilt":      (4, 31),
    "DTilt":      (5, 36),
    "FSmash":     (12, 43),
    "USmash":     (9, 41),
    "DSmash":     (5, 39),
    "Nair":       (3, 47),
    "Fair":       (18, 61),
    "Bair":       (6, 30),
    "Uair":       (4, 31),
    "Dair":       (10, 39),
    "SideB":      (12, 37),
    "UpB":        (3, 39),
    "DownB":      (8, 81),
}

JUMPSQUAT = 4          # Mario's JumpStartupLag
TERMINAL = 1.7
FASTFALL = 2.3

_pass, _fail = 0, []


def ok(what):
    global _pass
    _pass += 1
    print("  ok    " + what)


def bad(what):
    _fail.append(what)
    print("  FAIL  " + what)


def check(what, got, want):
    if got == want:
        ok(f"{what} = {got}")
    else:
        bad(f"{what}: got {got}, want {want}")


def near(what, got, want, tol):
    if got is not None and abs(got - want) <= tol:
        ok(f"{what} = {got:.3f}")
    else:
        bad(f"{what}: got {got}, want {want} +/- {tol}")


def load(path):
    rows = []
    with open(path, encoding="utf-8") as fh:
        for line in fh:
            line = line.strip()
            if line:
                try:
                    rows.append(json.loads(line))
                except json.JSONDecodeError:
                    pass
    return rows


def main():
    path = sys.argv[1] if len(sys.argv) > 1 else DEFAULT
    if not path or not os.path.exists(path):
        print("SKIP read_trace: melee_trace.jsonl is absent (set MELEE_TRACE or pass the path). TEST SKIP")
        return 0

    rows = load(path)
    print(f"{len(rows)} frames, {len({r['beat'] for r in rows})} beats\n")
    if not rows:
        print("empty trace")
        return 2

    # --- movement -----------------------------------------------------------
    print("== movement, as the game actually ran it")

    # Jumpsquat: grounded frames in JumpSquat before the state turns Airborne.
    squats = []
    run = 0
    for r in rows:
        if r["state"] == "JumpSquat":
            run += 1
        else:
            if run:
                squats.append(run)
            run = 0
    if squats:
        counts = collections.Counter(squats)
        check("jumpsquat length (most common)", counts.most_common(1)[0][0], JUMPSQUAT)
    else:
        bad("no jumpsquat seen in the trace")

    # Short hop vs full hop, measured as how far the player actually rose on screen.
    def rise(beat_prefix):
        seg = [r for r in rows if r["beat"].startswith(beat_prefix)]
        if not seg:
            return None
        # Terraria's +Y points down, so a rise is a decrease.
        return max(seg[0]["py"] - r["py"] for r in seg)

    sh = rise("shorthop")
    fh = rise("fullhop")
    if sh is not None and fh is not None:
        if fh > sh + 8:
            ok(f"full hop rises higher than a short hop ({fh:.0f}px vs {sh:.0f}px)")
        else:
            bad(f"short hop {sh:.0f}px is not clearly below full hop {fh:.0f}px")
    else:
        bad("hop beats missing from the trace")

    # Terminal velocity and fast fall, read off the simulation's own vy.
    # Only frames where the movement system actually owns the fall: a launch and an
    # air dodge both legitimately move faster than terminal velocity.
    falling = [abs(r["vy"]) for r in rows
               if not r["grounded"] and not r["ff"] and r["vy"] < 0
               and not r.get("launched") and r.get("stun", 0) == 0
               and "dodge" not in r["beat"] and "wavedash" not in r["beat"]]
    if falling:
        near("terminal velocity reached in game", max(falling), TERMINAL, 0.05)
    else:
        bad("no normal falling frames in the trace")

    # A frame where the mod is not driving at all should be rare in a clean take.
    idle = [r for r in rows
            if not r["grounded"] and abs(r["vy"]) < 0.001 and r["state"] == "Wait"
            and not r.get("launched") and r.get("stun", 0) == 0 and not r.get("host")]
    if idle:
        bad(f"{len(idle)} frames airborne with no velocity and nothing explaining it "
            f"(e.g. {sorted({r['beat'] for r in idle})[:4]})")
    else:
        ok("no unexplained floating frames")

    ffing = [abs(r["vy"]) for r in rows if r["ff"] and r["vy"] < 0]
    if ffing:
        near("fast fall velocity reached in game", max(ffing), FASTFALL, 0.02)
    else:
        bad("fast fall never engaged in game")

    # Walking tiers: each beat's top speed.
    for beat, want in (("walk-slow", None), ("walk-mid", 0.70), ("walk-fast", 1.10)):
        seg = [abs(r["vx"]) for r in rows if r["beat"] == beat]
        if not seg:
            bad(f"{beat} missing from the trace")
            continue
        top = max(seg)
        if want is None:
            ok(f"{beat} top speed = {top:.3f}")
        else:
            near(f"{beat} top speed", top, want, 0.03)

    runseg = [abs(r["vx"]) for r in rows if r["beat"] == "run"]
    if runseg:
        near("run speed in game", max(runseg), 1.5, 0.02)
        states = {r["state"] for r in rows if r["beat"] == "run"}
        check("the dash really became a run", "Run" in states, True)
    else:
        bad("run beat missing from the trace")

    # Double jump has to actually be used.
    djs = [r["jumps"] for r in rows if r["beat"].startswith("dj-second")]
    if djs:
        check("double jump used", max(djs), 1)
    else:
        bad("double jump beat missing from the trace")

    # Landing lag must appear after an aerial.
    lag = max((r["lag"] for r in rows), default=0)
    if lag > 0:
        ok(f"landing lag charged in game (peak {lag} frames)")
    else:
        bad("landing lag never charged -- aerials are not registering a touchdown")

    # --- moves --------------------------------------------------------------
    print("\n== moves, against the extracted subaction scripts")

    seen = {}
    for r in rows:
        name = r["atk"]
        if name == "-":
            continue
        d = seen.setdefault(name, {"first_hb": None, "max_af": 0, "hb_frames": set()})
        d["max_af"] = max(d["max_af"], r["af"])
        if r["hb"] > 0:
            # hbf is the frame those hitboxes belong to. af has already advanced past
            # it by the time the trace is written, so using af reports every move one
            # frame late -- which looked like a systematic off-by-one in the extraction
            # and was really an off-by-one in the observation.
            f = r.get("hbf", r["af"] - 1)
            d["hb_frames"].add(f)
            if d["first_hb"] is None or f < d["first_hb"]:
                d["first_hb"] = f

    for name, (want_hb, want_faf) in EXPECTED.items():
        if name not in seen:
            bad(f"{name} never ran in the trace")
            continue
        d = seen[name]
        check(f"{name} first hitbox frame", d["first_hb"], want_hb)
        # The attack counter stops one frame short of the FAF, because the move is
        # cancelled on the frame it becomes actionable.
        check(f"{name} runs to its FAF", d["max_af"] + 1 >= want_faf, True)

    if "Dair" in seen:
        hits = sorted(seen["Dair"]["hb_frames"])
        groups = []
        for f in hits:
            if not groups or f - groups[-1][-1] > 1:
                groups.append([f])
            else:
                groups[-1].append(f)
        check("dair lands seven separate hits in game", len(groups), 7)

    # --- animation ----------------------------------------------------------
    print("\n== animation, as drawn")

    clips = collections.Counter(r["clip"] for r in rows)
    print("  clips seen: " + ", ".join(f"{k}({v})" for k, v in clips.most_common()))

    # Only frames where nothing else owns the animation: an attack, a roll, a dodge and
    # a launch all legitimately draw their own clip over the movement state.
    def plain(r):
        return (r["atk"] == "-" and r.get("def", "None") == "None"
                and not r.get("launched") and r.get("stun", 0) == 0)

    for state, clip in (("Wait", "Wait1"), ("Walk", "WalkMiddle"), ("Run", "Run"),
                        ("JumpSquat", "Squat"), ("Landing", "Landing")):
        rowsfor = [r for r in rows if r["state"] == state and plain(r)]
        if not rowsfor:
            bad(f"state {state} never occurred, so its clip was not exercised")
            continue
        wrong = {r["clip"] for r in rowsfor} - {clip}
        if wrong:
            bad(f"state {state} drew {sorted(wrong)} instead of {clip}")
        else:
            ok(f"state {state} always drew {clip}")

    # During an attack the clip must be that move's own action.
    mismatch = set()
    for r in rows:
        if r["atk"] == "-":
            continue
        mismatch.add((r["atk"], r["clip"]))
    bad_pairs = [p for p in mismatch if p[1] in ("Wait1", "Fall", "JumpF")]
    if bad_pairs:
        bad(f"attacks drew a movement clip: {sorted(bad_pairs)}")
    else:
        ok(f"every attack drew its own action's sheet ({len(mismatch)} move/clip pairs)")

    # The cell index must move. A frozen cell means the pacing maths is wrong.
    for clip in ("Wait1", "Run", "Fall"):
        cells = {r["cell"] for r in rows if r["clip"] == clip}
        if len(cells) > 1:
            ok(f"{clip} animates ({len(cells)} distinct cells)")
        elif cells:
            bad(f"{clip} is frozen on cell {cells.pop()}")

    print(f"\n{_pass} passed, {len(_fail)} failed")
    for f in _fail:
        print("  FAIL  " + f)
    return 0 if not _fail else 1


if __name__ == "__main__":
    sys.exit(main())
