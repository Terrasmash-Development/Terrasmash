#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Measure a Melee action's duration and per-frame speed straight off the truth trace.

The roll was fixed this way and nothing else worked: its shape is not a decaying dash,
it is a measured 30-frame profile. Turn and RunBrake are the same kind of thing -- they
are states with their own curve, and deriving them from an attribute name guesses wrong.

Usage:  python measure_action.py melee_truth.jsonl TURNING RUN_BRAKE ...
"""
import collections
import json
import sys


def runs_of(rows, action):
    """Every contiguous stretch the fighter spent in this action."""
    out, cur = [], []
    for r in rows:
        if r["action"] == action:
            cur.append(r)
        elif cur:
            out.append(cur)
            cur = []
    if cur:
        out.append(cur)
    return out


def main():
    path = sys.argv[1]
    wanted = sys.argv[2:]
    rows = [json.loads(l) for l in open(path, encoding="utf-8") if l.strip()]

    if not wanted:
        counts = collections.Counter(r["action"] for r in rows)
        print("acciones presentes en la traza:")
        for a, n in counts.most_common():
            print("  %-34s %4d frames" % (a, n))
        return

    for action in wanted:
        stretches = runs_of(rows, action)
        print("\n=== %s: %d apariciones" % (action, len(stretches)))
        if not stretches:
            continue
        lens = [len(s) for s in stretches]
        print("    duracion: min %d, max %d, moda %d"
              % (min(lens), max(lens), collections.Counter(lens).most_common(1)[0][0]))

        # El perfil por frame de la aparicion mas larga, en unidades de mundo.
        best = max(stretches, key=len)
        prof = []
        for i in range(1, len(best)):
            prof.append(best[i]["px"] - best[i - 1]["px"])
        total = best[-1]["px"] - best[0]["px"]
        print("    beat: %s" % best[0]["beat"])
        print("    recorrido total: %.3f unidades en %d frames" % (total, len(best)))
        print("    perfil por frame: %s"
              % ", ".join("%.3f" % abs(v) for v in prof))
        print("    pico: %.3f" % (max(abs(v) for v in prof) if prof else 0.0))


if __name__ == "__main__":
    main()
