#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Generate the lab script's beat list in C# from tools/beats.json -- after proving the
mod will be given exactly the inputs real Melee is given.

Both sides of the comparison have to be given the same inputs or the comparison proves
nothing, and two hand-maintained copies of the same sequence drift the first time one
of them is edited. So beats.json is the single source: this emits the C# the mod plays,
and tools/melee_trace.py reads the same file to drive real Melee.

A single source turned out not to be enough. This script used to forward only some of
the keys, so the grab beat pressed Z in Melee and nothing at all in the mod, and Melee
sat in GRAB_WAIT through the specials that followed. So before writing anything it
checks, and exits 1 on any failure:

  1. every key of every beat is one BOTH runners consume;
  2. the keys tools/melee_trace.py's apply_beat presses -- read from that file's own
     source, so the two cannot drift apart again -- are exactly the keys the mod takes;
  3. the mod really takes them: LabScript.Beat has a parameter for each, LabScript
     copies each into the property MeleeControls reads, and the lab branch of
     MeleeControls.Read puts each one on the pad;
  4. every stick value lands on the same -80..80 integer through libmelee as through
     MeleePad.Quantise.

The key-by-key table is docs/ORACLE_INPUTS.md.

Usage (from any directory):
    python tools/gen_script.py              check, then write Common/Debug/LabBeats.cs
    python tools/gen_script.py --check      check only, write nothing
    python tools/gen_script.py --beats F    check (and generate from) another beats file
    python tools/gen_script.py --stdout     print the C# instead of writing the file

Diagnostics go to stderr and stdout stays empty unless --stdout. Nothing is written when
the check fails, so a bad beats.json can never leave the mod playing half a script.
"""
import argparse
import ast
import json
import math
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
MOD = os.path.dirname(HERE)
BEATS = os.path.join(HERE, "beats.json")
TRACE = os.path.join(HERE, "melee_trace.py")
LAB_SCRIPT = os.path.join(MOD, "Common", "Debug", "LabScript.cs")
CONTROLS = os.path.join(MOD, "Common", "Input", "MeleeControls.cs")
OUT = os.path.join(MOD, "Common", "Debug", "LabBeats.cs")

# Keys both runners use to walk the sequence rather than to press anything.
STRUCTURAL = ("label", "frames")

# Every input key the mod consumes, in LabScript.Beat's parameter order:
#   (beats.json key, Beat constructor parameter, LabScript field/property, kind)
# An "axis" is -1..1 with +Y up; a "button" is a bool. The Beat field and the static
# property LabScript exposes share one name, and MeleeControls.Read reads the property.
FIELDS = (
    ("stickX", "stickX", "StickX", "axis"),
    ("stickY", "stickY", "StickY", "axis"),
    ("cStickX", "cStickX", "CStickX", "axis"),
    ("cStickY", "cStickY", "CStickY", "axis"),
    ("x", "jump", "Jump", "button"),
    ("a", "attack", "Attack", "button"),
    ("b", "special", "Special", "button"),
    ("z", "grab", "Grab", "button"),
    ("l", "shield", "Shield", "button"),
)

# Keys that were once in beats.json and must not come back, with the reason.
RETIRED = {
    "smash": "no runner reads it. Melee has no smash flag and neither does the mod: both "
             "derive a smash or a dash from the stick timers, so a beat is a smash when its "
             "stick goes past the threshold from a centred stick on the beat before",
}

STICK_MAX = 80        # MeleePad.StickMax


def rel(path):
    return os.path.relpath(path, MOD).replace(os.sep, "/")


# ------------------------------------------------------------------ melee_trace.py side

def _const_str(node):
    if type(node).__name__ == "Index":        # Python < 3.9 wraps subscripts
        node = node.value
    if isinstance(node, ast.Constant) and isinstance(node.value, str):
        return node.value
    return None


def trace_keys(problems):
    """The beat keys tools/melee_trace.py reads, from its own source.

    Returns (input keys apply_beat presses, structural keys read anywhere in the file).
    Strict on purpose: if apply_beat touches the beat in any way this cannot read -- a
    computed key, a loop over the beat, handing it to a helper -- that is a failure,
    because a check that silently sees fewer keys than the runner presses is the bug
    this script exists to prevent.
    """
    try:
        tree = ast.parse(open(TRACE, encoding="utf-8").read(), TRACE)
    except (OSError, SyntaxError) as e:
        problems.append("cannot read %s: %s" % (rel(TRACE), e))
        return set(), set()

    structural = set()
    for node in ast.walk(tree):
        if isinstance(node, ast.Subscript):
            k = _const_str(node.slice)
            if k in STRUCTURAL:
                structural.add(k)

    fn = next((n for n in ast.walk(tree)
               if isinstance(n, ast.FunctionDef) and n.name == "apply_beat"), None)
    if fn is None:
        problems.append("%s has no apply_beat(); cannot tell which keys Melee is given"
                        % rel(TRACE))
        return set(), structural
    params = [a.arg for a in fn.args.args]
    if "beat" not in params:
        problems.append("%s: apply_beat%s has no `beat` parameter" % (rel(TRACE), tuple(params)))
        return set(), structural

    keys, understood = set(), set()

    def is_beat(n):
        return isinstance(n, ast.Name) and n.id == "beat"

    for node in ast.walk(fn):
        if (isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute)
                and node.func.attr == "get" and is_beat(node.func.value)):
            k = _const_str(node.args[0]) if node.args else None
            if k is None:
                problems.append("%s:%d apply_beat reads beat.get() with a key that is not a "
                                "literal" % (rel(TRACE), node.lineno))
            else:
                keys.add(k)
            understood.add(id(node.func.value))
        elif isinstance(node, ast.Subscript) and is_beat(node.value):
            k = _const_str(node.slice)
            if k is None:
                problems.append("%s:%d apply_beat indexes the beat with a key that is not a "
                                "literal" % (rel(TRACE), node.lineno))
            else:
                keys.add(k)
            understood.add(id(node.value))
        elif (isinstance(node, ast.Compare) and len(node.ops) == 1
              and isinstance(node.ops[0], (ast.In, ast.NotIn)) and is_beat(node.comparators[0])):
            k = _const_str(node.left)
            if k is not None:
                keys.add(k)
                understood.add(id(node.comparators[0]))

    for node in ast.walk(fn):
        if is_beat(node) and isinstance(node.ctx, ast.Load) and id(node) not in understood:
            problems.append("%s:%d apply_beat uses `beat` in a way this check cannot read; "
                            "read keys as beat.get(\"key\") or beat[\"key\"]"
                            % (rel(TRACE), node.lineno))

    if not keys:
        problems.append("found no keys in %s apply_beat(); the check would be blind" % rel(TRACE))
    return keys, structural


# ------------------------------------------------------------------ mod side

def _strip_comments(src):
    src = re.sub(r"/\*.*?\*/", "", src, flags=re.S)
    return re.sub(r"//[^\n]*", "", src)


def check_mod_side(problems):
    """LabScript.Beat -> LabScript property -> pad, for every key in FIELDS."""
    try:
        lab = _strip_comments(open(LAB_SCRIPT, encoding="utf-8").read())
        controls = _strip_comments(open(CONTROLS, encoding="utf-8").read())
    except OSError as e:
        problems.append("cannot read the mod side: %s" % e)
        return

    m = re.search(r"\bpublic\s+Beat\s*\(([^)]*)\)", lab)
    if m is None:
        problems.append("%s: no LabScript.Beat constructor found" % rel(LAB_SCRIPT))
    else:
        params = [p.split("=")[0].split()[-1] for p in m.group(1).split(",") if p.strip()]
        want = list(STRUCTURAL) + [f[1] for f in FIELDS]
        if params != want:
            problems.append("%s: Beat(%s) does not match gen_script's FIELDS (%s)"
                            % (rel(LAB_SCRIPT), ", ".join(params), ", ".join(want)))

    m = re.search(r"if\s*\(\s*LabScript\.Driving\s*\)\s*\{(.*?)\breturn\s+pad\s*;", controls, re.S)
    branch = m.group(1) if m else None
    if branch is None:
        problems.append("%s: no `if (LabScript.Driving) { ... return pad; }` branch found"
                        % rel(CONTROLS))

    for key, param, prop, kind in FIELDS:
        if not re.search(r"\b%s\s*=\s*b\.%s\b" % (prop, prop), lab):
            problems.append("%s never copies Beat.%s into LabScript.%s, so key '%s' stops there"
                            % (rel(LAB_SCRIPT), prop, prop, key))
        if branch is not None and not re.search(r"\bLabScript\.%s\b" % prop, branch):
            problems.append("%s: the lab branch of Read never reads LabScript.%s, so key '%s' "
                            "never reaches the pad" % (rel(CONTROLS), prop, key))


# ------------------------------------------------------------------ stick quantisation

def _f32(v):
    return struct.unpack("<f", struct.pack("<f", v))[0]


def melee_raw(v):
    """The integer real Melee reads for a beat stick value.

    melee_trace.py tilts to 0.5 + v / 2; libmelee's fix_analog_stick (fix_analog_inputs,
    which melee_trace.py leaves at its default True) aims that at round((x - 0.5) * 160)
    and nudges it so that Dolphin's floor lands on that integer. Same float operations
    as libmelee, so the same integer.
    """
    x = 0.5 + v / 2.0
    return round((x - 0.5) * 160)


def mod_raw(v):
    """MeleePad.Quantise on the float literal LabBeats.cs carries.

    Math.Clamp((int)MathF.Round(v * 80), -80, 80), in float32. Python's round() and
    MathF.Round both round half to even.
    """
    return max(-STICK_MAX, min(STICK_MAX, int(round(_f32(_f32(v) * STICK_MAX)))))


# ------------------------------------------------------------------ beats.json

def check_beats(beats, trace_input, problems):
    shared = {f[0] for f in FIELDS} & trace_input
    kinds = {f[0]: f[3] for f in FIELDS}
    axis_values = set()
    for i, b in enumerate(beats):
        where = "beat %d %r" % (i, b.get("label") if isinstance(b, dict) else b)
        if not isinstance(b, dict):
            problems.append("%s is not an object" % where)
            continue
        if not isinstance(b.get("label"), str) or not b["label"]:
            problems.append("%s: needs a non-empty string label" % where)
        fr = b.get("frames")
        if not isinstance(fr, int) or isinstance(fr, bool) or fr < 1:
            problems.append("%s: frames must be an integer >= 1, got %r" % (where, fr))

        for key, v in b.items():
            if key in STRUCTURAL:
                continue
            if key in RETIRED:
                problems.append("%s: key '%s' -- %s" % (where, key, RETIRED[key]))
                continue
            if not trace_input:
                continue        # melee_trace.py unreadable: already a failure, once
            if key not in shared:
                who = []
                if key not in trace_input:
                    who.append("melee_trace.py never presses it")
                if key not in kinds:
                    who.append("the mod never receives it")
                problems.append("%s: key '%s' is not consumed by both runners (%s)"
                                % (where, key, "; ".join(who)))
                continue
            if kinds[key] == "button":
                if not isinstance(v, bool):
                    problems.append("%s: '%s' must be true or false, got %r" % (where, key, v))
            else:
                if (isinstance(v, bool) or not isinstance(v, (int, float))
                        or not math.isfinite(v) or not -1.0 <= v <= 1.0):
                    problems.append("%s: '%s' must be a number in -1..1, got %r" % (where, key, v))
                else:
                    axis_values.add(float(v))

    for v in sorted(axis_values):
        if melee_raw(v) != mod_raw(v):
            problems.append("stick value %r lands on %d in Melee (libmelee) but %d in the mod "
                            "(MeleePad.Quantise)" % (v, melee_raw(v), mod_raw(v)))
    return axis_values


# ------------------------------------------------------------------ C#

def _literal(v):
    return "%sf" % repr(float(v))


def emit(beats):
    out = []
    w = out.append
    w("// GENERATED by tools/gen_script.py from tools/beats.json -- do not edit.\n")
    w("//\n")
    w("// The same sequence tools/melee_trace.py plays in real Melee. Editing this file\n")
    w("// instead of beats.json would make the two runs diverge, and a comparison\n")
    w("// between runs that were not given identical inputs says nothing.\n")
    w("//\n")
    w("// Arguments are named and only the ones a beat sets are written, so a key with no\n")
    w("// LabScript.Beat parameter is a compile error rather than a silent rest. Keys:\n")
    w("//   %s\n" % ", ".join("%s -> %s" % (f[0], f[1]) for f in FIELDS))
    w("// docs/ORACLE_INPUTS.md says how each one reaches the pad on both sides.\n")
    w("\nusing System.Collections.Generic;\n")
    w("\nnamespace MeleeTerraria.Common.Debug\n{\n")
    w("\tpublic static class LabBeats\n\t{\n")
    w("\t\tpublic static readonly List<LabScript.Beat> All = new()\n\t\t{\n")
    for b in beats:
        args = [json.dumps(b["label"]), str(b["frames"])]
        for key, param, prop, kind in FIELDS:
            v = b.get(key)
            if kind == "axis" and v:
                args.append("%s: %s" % (param, _literal(v)))
            elif kind == "button" and v:
                args.append("%s: true" % param)
        w("\t\t\tnew LabScript.Beat(%s),\n" % ", ".join(args))
    w("\t\t};\n\t}\n}\n")
    return "".join(out)


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--beats", default=BEATS, help="beats file to check (default tools/beats.json)")
    ap.add_argument("--check", action="store_true", help="check only, write nothing")
    ap.add_argument("--stdout", action="store_true", help="print the C# instead of writing it")
    args = ap.parse_args()
    err = sys.stderr.write

    problems = []
    try:
        data = json.load(open(args.beats, encoding="utf-8"))
        beats = data["beats"]
        if not isinstance(beats, list) or not beats:
            raise ValueError("'beats' must be a non-empty list")
    except (OSError, ValueError, KeyError, TypeError) as e:
        err("FAIL: cannot read %s: %s\n" % (args.beats, e))
        return 1

    trace_input, trace_structural = trace_keys(problems)
    for k in STRUCTURAL:
        if k not in trace_structural:
            problems.append("%s no longer reads beat[%r]" % (rel(TRACE), k))

    mod_input = {f[0] for f in FIELDS}
    if trace_input:
        for k in sorted(trace_input - mod_input):
            problems.append("Melee is given '%s' (melee_trace.py apply_beat) but the mod never "
                            "is: add it to FIELDS, LabScript.Beat and MeleeControls.Read" % k)
        for k in sorted(mod_input - trace_input):
            problems.append("the mod is given '%s' but melee_trace.py apply_beat never presses it"
                            % k)
    check_mod_side(problems)
    axis_values = check_beats(beats, trace_input, problems)

    err("melee_trace.py presses: %s\n" % ", ".join(sorted(trace_input)))
    err("the mod receives:       %s\n" % ", ".join(sorted(mod_input)))

    if problems:
        for p in problems:
            err("FAIL: %s\n" % p)
        err("gen_script: %d problem(s); nothing written.\n" % len(problems))
        return 1

    used = {k: sum(1 for b in beats if b.get(k)) for k in sorted(mod_input)}
    total = sum(b["frames"] for b in beats)
    err("OK: same %d input keys on both runners; every beat key consumed by both; "
        "%d stick values quantise identically\n" % (len(mod_input), len(axis_values)))
    err("    beats using each key: %s\n" % ", ".join("%s=%d" % kv for kv in used.items()))
    err("%d beats, %d frames (%.1f s)\n" % (len(beats), total, total / 60.0))

    text = emit(beats)
    if args.stdout:
        sys.stdout.write(text)
    elif args.check:
        err("--check: nothing written\n")
    else:
        try:
            old = open(OUT, encoding="utf-8").read()
        except OSError:
            old = None
        if old == text:
            err("%s unchanged\n" % rel(OUT))
        else:
            with open(OUT, "w", encoding="utf-8") as f:
                f.write(text)
            err("wrote %s\n" % rel(OUT))
    return 0


if __name__ == "__main__":
    sys.exit(main())
