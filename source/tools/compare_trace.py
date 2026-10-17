#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Diff the mod's trace against Melee's, beat by beat.

Two files, same inputs:
    melee_truth.jsonl   from real Melee          (tools/melee_trace.py)
    melee_trace.jsonl   from the mod in Terraria (Common/Debug/LabScript)

The comparison is per beat rather than per frame, because the two runs do not start on
the same absolute frame and never will. Within a beat the frame index is the same, so
anything timed -- when a hitbox appears, how long jumpsquat lasts, when the fighter
becomes actionable -- lines up exactly.

UNITS. Melee's positions are world units; the mod's are Terraria pixels. Distances are
converted through MeleeUnits.ToPixels before being compared, and it is a real result if
they disagree: that conversion is the mod's entire spatial contract.

Usage:
    python compare_trace.py [melee_truth.jsonl] [melee_trace.jsonl] [--to-pixels 3.5]
"""
import argparse
import collections
import json
import os
import sys

# Melee action state -> the mod's movement state, for the states the mod models.
# Anything not here is reported rather than silently passed.
ACTION_TO_STATE = {
    "STANDING": "Wait",
    "WALK_SLOW": "Walk", "WALK_MIDDLE": "Walk", "WALK_FAST": "Walk",
    "DASHING": "Dash",
    "RUNNING": "Run", "RUN_DIRECT": "Run",
    "TURNING": "Turn", "TURNING_RUN": "Turn",
    "KNEE_BEND": "JumpSquat",
    "JUMPING_FORWARD": "Airborne", "JUMPING_BACKWARD": "Airborne",
    "JUMPING_ARIAL_FORWARD": "Airborne", "JUMPING_ARIAL_BACKWARD": "Airborne",
    "FALLING": "Airborne", "FALLING_FORWARD": "Airborne", "FALLING_BACKWARD": "Airborne",
    "LANDING": "Landing", "LANDING_SPECIAL": "Landing",
    "CROUCH_START": "Wait", "CROUCHING": "Wait", "CROUCH_END": "Wait",
}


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


def by_beat(rows):
    """Bucket frames per beat OCCURRENCE, not per label.

    Both runners emit the beat's label, and beats.json uses the same label many
    times -- "rest" appears fifteen times, "walkramp-*" twice each. Keying on the
    label alone merged all of those into one bucket, which reported "rest" as
    travelling 440 px: the sum of fifteen unrelated rests, some of them following
    a dash. Comparing that against anything says nothing.

    So the key carries the occurrence index, taken from the order the beats were
    played. That is sound because both sides are generated from beats.json, so
    occurrence n is the same beat on both.
    """
    out = collections.OrderedDict()
    seq = -1
    last = object()
    for r in rows:
        label = r["beat"]
        if label != last:
            seq += 1
            last = label
        out.setdefault("%02d:%s" % (seq, label), []).append(r)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("truth", nargs="?", default="melee_truth.jsonl")
    ap.add_argument("mod", nargs="?", default=os.environ.get("MELEE_TRACE") or "")
    ap.add_argument("--to-pixels", type=float, default=3.5)
    args = ap.parse_args()

    for p in (args.truth, args.mod):
        if not p or not os.path.exists(p):
            print("SKIP compare_trace: " + (p or "(unset)") + " is absent. Set MELEE_TRACE or pass both files. TEST SKIP")
            return 0

    truth = by_beat(load(args.truth))
    mod = by_beat(load(args.mod))

    shared = [b for b in truth if b in mod]
    print(f"{len(truth)} beats in Melee, {len(mod)} in the mod, {len(shared)} shared\n")

    worst = []
    for beat in shared:
        t, m = truth[beat], mod[beat]
        n = min(len(t), len(m))
        if n == 0:
            continue

        # How far each side travelled during the beat, in pixels.
        t_dx = (t[n - 1]["px"] - t[0]["px"]) * args.to_pixels
        t_dy = (t[n - 1]["py"] - t[0]["py"]) * args.to_pixels
        m_dx = m[n - 1]["px"] - m[0]["px"]
        m_dy = -(m[n - 1]["py"] - m[0]["py"])      # Terraria's +Y points down

        # Peak speed.
        #
        # libmelee's speed field is TWICE the distance the fighter actually moves in a
        # frame -- measured directly: a steady WALK_MIDDLE reports 0.962 while moving
        # 0.477 world units per frame, and RUNNING reports 3.0 while moving 1.488.
        # Comparing the raw field against the mod's per-frame velocity would make every
        # fighter look twice as fast as it is.
        t_vx = max(abs(r["vx_ground"]) + abs(r["vx_air"]) for r in t[:n]) / 2.0
        m_vx = max(abs(r["vx"]) for r in m[:n])

        dx_err = abs(t_dx - m_dx)
        vx_err = abs(t_vx - m_vx)

        states_t = collections.Counter(ACTION_TO_STATE.get(r["action"], r["action"])
                                       for r in t[:n])
        states_m = collections.Counter(r["state"] for r in m[:n])
        state_match = set(states_t) & set(states_m)

        worst.append((dx_err, beat, t_dx, m_dx, t_vx, m_vx,
                      states_t.most_common(1)[0][0] if states_t else "-",
                      states_m.most_common(1)[0][0] if states_m else "-",
                      bool(state_match)))

    worst.sort(reverse=True)
    print(f"{'beat':26s} {'melee dx':>9s} {'mod dx':>9s} {'err':>7s} "
          f"{'melee v':>8s} {'mod v':>8s}  states")
    for dx_err, beat, t_dx, m_dx, t_vx, m_vx, st, sm, ok in worst[:30]:
        flag = " " if ok else " !"
        print(f"{beat:26s} {t_dx:9.1f} {m_dx:9.1f} {dx_err:7.1f} "
              f"{t_vx:8.3f} {m_vx:8.3f}  {st}/{sm}{flag}")

    if worst:
        # The median over ALL beats is a number that cannot fail.
        #
        # Most beats in beats.json do not move the fighter: every `rest`, every wait
        # after an attack, every grounded special. Their travel error is 0 by
        # construction, they outnumber the moving beats, and so this reported
        # "median travel error 0.0 px" through the whole project no matter how wrong
        # the movement was. A deliberate frame-shift test made it plain: the median
        # stayed 0.00 px at every shift from -3 to +3 frames while the walk beats
        # went from 4.8 px to 11.5 px.
        #
        # So the summary reports the beats that actually move, split by kind, and
        # says how many were left out for standing still.
        MOVED = 1.0           # px travelled on EITHER side to count as a moving beat
        moving = [w for w in worst if abs(w[2]) >= MOVED or abs(w[3]) >= MOVED]
        still = len(worst) - len(moving)

        print()
        print(f"{len(worst)} beats: {len(moving)} move the fighter, "
              f"{still} stand still and are left out of the summary")

        if moving:
            errs = sorted(w[0] for w in moving)
            mean = sum(errs) / len(errs)
            print(f"  moving beats: median {errs[len(errs) // 2]:.1f} px, "
                  f"mean {mean:.1f} px, worst {errs[-1]:.1f} px")

            def kind_of(label):
                if "walk" in label:
                    return "walk"
                if "turn" in label:
                    return "turn"
                if "run" in label or "dash" in label:
                    return "run/dash"
                if "roll" in label or "dodge" in label:
                    return "roll/dodge"
                if any(k in label for k in ("neutralb", "sideb", "upb", "downb")):
                    return "special"
                if any(k in label for k in ("jab", "tilt", "smash", "air")):
                    return "attack"
                return "other"

            groups = collections.OrderedDict()
            for w in moving:
                groups.setdefault(kind_of(w[1].split(":", 1)[1]), []).append(w[0])
            print("  by kind, worst first:")
            for kind, es in sorted(groups.items(), key=lambda kv: -max(kv[1])):
                es.sort()
                print(f"    {kind:11s} {len(es):3d} beats   "
                      f"median {es[len(es) // 2]:6.1f}   worst {es[-1]:6.1f} px")

        mismatched = [w[1] for w in worst if not w[8]]
        if mismatched:
            print(f"beats whose states never agree: {mismatched}")


if __name__ == "__main__":
    main()
