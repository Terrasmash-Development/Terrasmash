#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Generate MeleeCommon.cs: the constants every fighter shares, from PlCo.dat.

These are `ftCommonData`, the struct Melee reads global fighter behaviour out of:
input thresholds and windows, the knockback coefficients, the shield, crouch cancel,
wall bounce, SDI, stamina mode. docs/CONSTANTS.md is the companion: the layout, the
round trip, the validation table and the contrast with a trace of real Melee.

FINDING THE STRUCT -- THE GAME'S OWN PATH. Melee loads PlCo.dat as an HSD archive and
asks it for the public symbol `ftLoadCommonData`: an array of 23 pointers whose first
slot is ftCommonData. This script does the same:

    header (0x20 bytes) -> relocation table -> root table -> string table
    root "ftLoadCommonData" -> slot 0 (a relocated pointer, data-relative)
    ftCommonData = 0x20 + slot 0                  (data starts after the header)

and then proves what it found before trusting a single value:
  * slot 0 is listed in the relocation table (it really is a pointer);
  * no relocation falls inside the struct (it holds no pointers, so reading it in
    place is exact);
  * the next table the root points at starts exactly 0x818 bytes later, the size the
    decompilation asserts for the struct;
  * every float word of the struct decodes to a finite, sane value (no game values
    are checked in: a wrong or modified file is caught by the header, the root
    symbol, the relocation shape and the round trip, not by a value checklist);
  * ROUND TRIP: the whole struct is decoded word by word with its typed layout
    (big-endian float / s32 / u32 / GXColor), re-encoded, and compared byte for
    byte with the file, then decoded again and compared value for value;
  * and the output too: every C# literal written must parse back to the same
    float32 bits (the old '%g' printing wrote 0.666667f for 0x3F2AAAAB).

The old version searched for seven known floats instead. It happened to land on the
same offset, so the bad constants were never a wrong base: they were offsets given
the wrong meaning (x288 is not the hold drain, xB0 is not an up-tilt window, x98 is
not a walk threshold). That is what the per-field validation below now refuses.

VALIDATION. Every field declares a kind, and the kind fixes the type (it must match
the struct layout at that offset) and the range:
    frames      s32 > 0                frames_f  float, integral, > 0
    threshold   float in [0, 1]        neg_thr   float in [-1, 0)  (signed)
    fraction    float in [0, 1)        multiplier/coef/speed/per_frame/health  > 0
    divisor     float >= 1             nonneg    float >= 0
    radians     (0, pi/2)              degrees   (0, 90)          count  s32 >= 0
Docs must exist and be unique, names and offsets unique, every `MeleeCommon.X` the
mod's sources use must still be emitted. Any failure exits with code 1 and writes
nothing.

Usage:
    python gen_common.py <PlCo.dat> --out Common/Combat/MeleeCommon.g.cs
    python gen_common.py <PlCo.dat> --truth melee_truth.jsonl --out ...
    python gen_common.py <PlCo.dat> --poke 0x278=0      (test: must fail)

--truth contrasts the shield constants with a libmelee trace of real Melee (the
`shield` beat and the rest after it). --poke overwrites one word of the struct in
memory before validation, to prove that a bad value is refused.
"""
import argparse
import json
import math
import os
import re
import struct
import sys

HSD_HEADER = 0x20
ROOT_SYMBOL = "ftLoadCommonData"
ROOT_SLOTS = 23
STRUCT_SIZE = 0x818

# Type of every 4-byte word of ftCommonData, in order: f = float, i = s32 (int and
# enums), u = u32, c = GXColor (four u8). Transcribed from the field types of
# struct ftCommonData in the decompilation (src/melee/ft/types.h, size asserted
# 0x818), nested FallCommon at +0x520 and the hit descriptor at +0x380 expanded.
LAYOUT = (
    "fffffffiffffffffiffffffffffffifffffifffffffffffffffffffffifffffi"  # +0x000
    "ffffffffffffiifffffffffffffffffffffiffffffffffiffffffffiffffffff"  # +0x100
    "fffffifffifffffifffffffffffffiffffffffffifffffifffffffffffffffff"  # +0x200
    "ffffffifiifffiffffifffffffffffffiuiuuuuiifffffffiffifffffffffiii"  # +0x300
    "ffffiiiiffifffffffffffffffffffffffifffiifffffifffiiiffufffffffuu"  # +0x400
    "iiiiffifiiiiiifffffffffffffffffiiiiffffffifffififiifiiiuuufuuiff"  # +0x500
    "ffffffffifffffffffifffffffffffffffiiiffffffiiiiiifiifiicccccfiii"  # +0x600
    "iffffffffffffffiffffffffiifffifffffffffffffiiifffffiifciifuuifff"  # +0x700
    "fffffi"                                                            # +0x800
)

# Structural check only: no game values are checked in. The header size, the root
# symbol, the relocation shape and the struct size are verified in locate(), and the
# typed layout is verified byte for byte by the round trip in main(). On top of that
# every float word must decode to a finite value of sane magnitude, so a truncated,
# shifted or otherwise wrong file is refused instead of trusted.
ANCHOR_FLOAT_MAX = 1.0e12

INT_KINDS = {"frames", "count"}

# offset, C# name, kind, the decomp's field name, what it is (unique), who reads it
FIELDS = [
    # --- deadzones: applied to the raw input before any threshold below is read ---
    (0x000, "StickDeadzoneX", "threshold", "horizontal_stick_deadzone",
     "Stick X (main and C) at or under this is zeroed before anything reads it, so "
     "every X threshold below 0.2875 (the first stick step past it) is in practice "
     "'stick out of the deadzone'.", "fighter.c input pass"),
    (0x004, "StickDeadzoneY", "threshold", "vertical_stick_deadzone",
     "Stick Y (main and C) at or under this is zeroed before anything reads it.",
     "fighter.c input pass"),
    (0x008, "SmashDeadzoneX", "threshold", "horizontal_stick_smash_deadzone",
     "Stick X must reach this for the frames-since-it-left-the-deadzone timer to run; "
     "it is under the absolute deadzone, so any non-zero X counts.",
     "fighter.c input pass"),
    (0x00C, "SmashDeadzoneY", "threshold", "vertical_stick_smash_deadzone",
     "The same timer gate for stick Y.", "fighter.c input pass"),
    (0x010, "AnalogShoulderDeadzone", "threshold", "analog_shoulder_deadzone",
     "Analog trigger at or under this reads as 0. Any value above it holds L/R, which "
     "is what shields; it is also the bottom of the light-shield scale.",
     "fighter.c, ftCo_Guard.c"),
    (0x014, "ZPressAnalogValue", "fraction", "z_press_analog_value",
     "Z writes this into the trigger (and holds L/R and A), which is why Z "
     "light-shields rather than hard-shields.", "fighter.c input pass"),
    (0x018, "ShieldPressThreshold", "threshold", "shield_press_threshold",
     "Trigger value that runs the trigger timer the powershield window reads. Below "
     "AnalogShoulderDeadzone, so in practice any non-zero trigger.",
     "fighter.c input pass"),

    # --- input thresholds and windows ---
    # A smash input is not a flag in Melee: it is the axis past a move's threshold while
    # the frames-since-it-left-the-deadzone timer is still under that move's window.
    (0x01C, "ButtonAgeLimit", "frames", "x1C",
     "Frame limit several states compare with the per-button u8 press-age counters "
     "(fp+0x67F..0x68B). The exact role at each call site is not pinned down.",
     "ftCo_JumpAerial.c, ftCo_HammerFall.c, ftCo_Attack100.c, ftCo_Damage.c"),
    (0x020, "StickVerticalAngle", "radians", "x20_radians",
     "Stick angle from horizontal (50 degrees) above which an input counts as up or "
     "down rather than sideways: tilts, aerials, getup, ledge climb.",
     "ftCo_AttackS3.c, ftCo_AttackLw3.c, ftCo_AttackAir.c, ftCo_CliffClimb.c"),
    (0x024, "WalkStickThreshold", "threshold", "walk_stick_threshold",
     "Stick X times facing at or past this starts a walk. Under the 0.28 deadzone, so "
     "any stick outside the deadzone walks.", "ftwalkcommon.c, ft_08A1.c"),
    (0x034, "TurnStickThreshold", "neg_thr", "x34",
     "Signed: stick X times facing at or below this (pushed backwards) turns the "
     "fighter around.", "ftCo_Turn.c"),
    (0x03C, "DashSmashStickThreshold", "threshold", "dash_smash_stick_threshold",
     "Stick X for a forward smash, and for a dash: the two share this condition and are "
     "told apart only by whether A was pressed, so the smash must be checked first.",
     "ftCo_Dash.c, ftCo_AttackS4.c, ftCo_Turn.c"),
    (0x040, "DashSmashWindow", "frames", "dash_smash_window",
     "And how recently the stick must have left the deadzone for either.",
     "ftCo_Dash.c, ftCo_AttackS4.c, ftCo_Turn.c"),
    (0x044, "DashSmashFrames", "frames_f", "x44",
     "First dash frames (anim frame <= this) in which a flick-started dash can still "
     "become a forward smash, side special or item throw.", "ftCo_Dash.c IASA"),
    (0x048, "DashRollFrames", "frames_f", "x48",
     "First dash frames (anim frame <= this) in which holding shield rolls forward.",
     "ftCo_Dash.c IASA"),
    (0x04C, "DashCancelFrames", "frames_f", "x4C",
     "Dash frames (anim frame <= this) in which the dash can still become a dash "
     "attack, a dash back or a shield.", "ftCo_Dash.c IASA"),
    (0x088, "FastFallThreshold", "threshold", "x88",
     "Stick Y at or below minus this fast falls.", "ftcommon.c"),
    (0x08C, "FastFallWindow", "frames", "x8C",
     "And only if the stick left the Y deadzone fewer than this many frames ago.",
     "ftcommon.c"),
    (0x090, "CrouchThreshold", "threshold", "x90",
     "Stick Y below minus this crouches (stored positive).",
     "ftCo_Squat.c, ftCo_SquatWait.c"),
    (0x098, "ForwardTiltThresholdX", "threshold", "x98",
     "Stick X times facing at or past this makes A a forward tilt; also the sideways "
     "gate for throws and item throws.", "ftCo_AttackS3.c, ftCo_Throw.c"),
    (0x0AC, "UpTiltThresholdY", "threshold", "attackhi3_stick_threshold_y",
     "Stick Y at or past this makes A an up tilt; also the up-throw gate.",
     "ftCo_AttackHi3.c, ftCo_Throw.c"),
    (0x0B0, "DownTiltThresholdY", "neg_thr", "xB0",
     "Signed: stick Y at or below this makes A a down tilt; also the down-throw gate.",
     "ftCo_AttackLw3.c, ftCo_Throw.c"),
    (0x0CC, "UpSmashThresholdY", "threshold", "xCC",
     "Stick Y at or past this, inside UpSmashWindow, makes A an up smash.",
     "ftCo_AttackHi4.c"),
    (0x0D0, "UpSmashWindow", "frames_f", "xD0",
     "Frames since the stick left the Y deadzone within which an up smash counts "
     "(stored as a float).", "ftCo_AttackHi4.c"),
    (0x0D4, "DownSmashThresholdY", "neg_thr", "xD4",
     "Signed: stick Y at or below this, inside DownSmashWindow, makes A a down smash.",
     "ftCo_AttackLw4.c"),
    (0x0D8, "DownSmashWindow", "frames_f", "xD8",
     "Frames since the stick left the Y deadzone within which a down smash counts "
     "(stored as a float).", "ftCo_AttackLw4.c"),
    (0x0DC, "AerialNeutralGateX", "threshold", "xDC",
     "Air A is a neutral aerial while |stick X| is under this...", "ftCo_AttackAir.c"),
    (0x0E0, "AerialNeutralGateY", "threshold", "xE0",
     "...and |stick Y| is under this.", "ftCo_AttackAir.c"),
    (0x0E4, "LCancelWindow", "frames", "xE4",
     "Landing an aerial fewer than this many frames after an L/R/Z press L-cancels.",
     "ftCo_LandingAir.c"),
    (0x0E8, "LCancelDivisor", "divisor", "xE8",
     "Aerial landing lag is divided by this on an L-cancel (never below 1 frame).",
     "ftCo_LandingAir.c"),

    # --- knockback ---
    (0x0F4, "WeightScale", "coef", "xF4", "Knockback: weight is scaled by this first.",
     "ftcoll.c"),
    (0x0F8, "WeightOne", "coef", "xF8",
     "Knockback: the weight term is this / (1 + weight * WeightScale), i.e. "
     "200 / (weight + 100).", "ftcoll.c"),
    (0x104, "KnockbackMin", "nonneg", "kb_min",
     "Applied knockback is raised to at least this.", "ftCo_Damage.c"),
    (0x108, "KnockbackCap", "coef", "x108", "Knockback is clamped here.", "ftcoll.c"),
    (0x110, "PercentCoef", "coef", "x110", "Knockback: the p/10 term.", "ftcoll.c"),
    (0x114, "ProductCoef", "coef", "x114", "Knockback: the p*d/20 term.", "ftcoll.c"),
    (0x118, "SetKnockbackPercent", "coef", "x118",
     "Stands in for percent in the weight-set-knockback branch.", "ftcoll.c"),
    (0x11C, "WeightCoef", "coef", "x11C", "Knockback: the 1.4 multiplier.", "ftcoll.c"),
    (0x120, "KnockbackBias", "coef", "x120", "Knockback: the +18.", "ftcoll.c"),
    (0x124, "CrouchCancelMultiplier", "multiplier", "kb_squat_mul",
     "Crouch cancelling: knockback taken while crouching is scaled by this.",
     "ftCo_Damage.c"),
    (0x1A8, "MaxDIDegrees", "degrees", "x1A8",
     "The DI cap: the launch angle turns by up to this many degrees, scaled by the "
     "stick's component perpendicular to it.", "ftCo_Damage.c"),
    (0x1AC, "HitlagExitShieldKnockbackScale", "multiplier", "x1AC",
     "Knockback magnitude is scaled by this if L/R is held when hitlag ends "
     "(1.0 in vanilla, so no effect).", "ftCo_Damage.c"),
    (0x1B0, "WallBounceThreshold", "speed", "x1B0",
     "Knockback speed into a wall or ceiling above which a launched fighter bounces "
     "off it instead of stopping.", "ftCo_FlyReflect.c, ftCo_800C7CA0.c"),
    (0x1BC, "WallBounceMultiplier", "multiplier", "x1BC",
     "Velocity kept after bouncing off a wall or ceiling.",
     "ftCo_FlyReflect.c, ftCo_800C7CA0.c"),
    (0x1C8, "ThrownHitboxMinSpeed", "speed", "x1C8",
     "A thrown fighter stops carrying the thrown hitbox once its knockback speed "
     "drops under this.", "ftCo_Damage.c"),

    # --- specials ---
    (0x218, "SpecialSideThreshold", "threshold", "x218",
     "|Stick X| at or past this makes B a side special.",
     "ftCo_SpecialS.c, ftCo_SpecialAir.c"),
    (0x21C, "SpecialUpDownThreshold", "threshold", "x21C",
     "Stick Y at or past this (or at or below minus this) makes B an up (or down) "
     "special.", "ftCo_SpecialAir.c"),
    (0x220, "SpecialSReverseThreshold", "threshold", "x220",
     "A side special turns the fighter around when stick X times facing is below "
     "minus this.", "ftCo_SpecialS.c, ftCo_SpecialAir.c"),
    (0x224, "SpecialNReverseWindow", "frames", "x224",
     "An air neutral special turns the fighter around if the stick changed side fewer "
     "than this many frames ago.", "ftCo_SpecialAir.c"),

    # --- shield ---
    (0x260, "ShieldHealth", "health", "x260_startShieldHealth", "A full shield.",
     "fighter.c, ftCo_Guard.c"),
    (0x278, "ShieldHoldDecay", "per_frame", "x278",
     "Base shield drain per frame while guarding, scaled by the light-shield factor "
     "between ShieldHoldScaleLight and ShieldHoldScaleHard.", "ftCo_Guard.c"),
    (0x27C, "ShieldRegenPerFrame", "per_frame", "x27C",
     "Regained each frame while the shield is not up.", "fighter.c"),
    (0x280, "ShieldHealthOnBreak", "health", "x280_unkShieldHealth",
     "What the shield comes back at after it breaks.",
     "fighter.c, ftCo_Furafura.c"),
    (0x284, "ShieldDamageMultiplier", "multiplier", "x284",
     "A hit on the shield drains (damage + the hitbox's shield damage) times this, "
     "times (1 - the light-shield hit reduction).", "fighter.c"),
    (0x288, "ShieldGuardFlatDrain", "nonneg", "x288",
     "Flat amount added to the shield-damage subtraction on every frame the shield is "
     "up. Zero in vanilla; it is NOT the hold drain, which is ShieldHoldDecay.",
     "fighter.c"),
    (0x2A0, "PowershieldWindow", "frames", "powershield_input_window",
     "A shield press is a powershield while the trigger timer is under this.",
     "ftCo_Guard.c"),
    (0x2DC, "ShieldHitReductionLight", "fraction", "x2DC",
     "Hit-damage reduction on the lightest shield, interpolated toward "
     "ShieldHitReductionHard by how far the trigger is down.", "fighter.c"),
    (0x2E0, "ShieldHitReductionHard", "fraction", "x2E0",
     "Hit-damage reduction on a fully pressed shield.", "fighter.c"),
    (0x2EC, "ShieldHoldScaleLight", "multiplier", "x2EC",
     "ShieldHoldDecay is scaled by this on the lightest shield...", "ftCo_Guard.c"),
    (0x2F0, "ShieldHoldScaleHard", "multiplier", "x2F0",
     "...and by this on a fully pressed shield (interpolated by the light-shield "
     "amount).", "ftCo_Guard.c"),

    # --- roll ---
    (0x31C, "RollThreshold", "threshold", "x31C",
     "|Stick X| at or past this, inside RollWindow, turns shield into a roll.",
     "ftCo_Escape.c"),
    (0x320, "RollWindow", "frames", "x320",
     "And the stick must have left the X deadzone fewer than this many frames ago.",
     "ftCo_Escape.c"),

    # Movement values used by the managed host when native velocity is unavailable.
    (0x338, "AirDodgeSpeed", "speed", "escapeair_force",
     "Initial directional air-dodge speed.", "player archive"),
    (0x618, "BuryHopVelY", "speed", "x618",
     "Upward release velocity after a bury.", "player archive"),

    # --- SDI / ASDI ---
    (0x4B0, "SdiMinStickMagnitude", "threshold", "sdi_min_stick_mag",
     "Stick magnitude needed for a smash DI step, and for ASDI.",
     "ftCo_Damage.c, ftCo_Guard.c"),
    (0x4B4, "SdiStickWindow", "frames", "sdi_stick_window",
     "And the stick must have left the deadzone fewer than this many frames ago.",
     "ftCo_Damage.c, ftCo_Guard.c"),
    (0x4B8, "SdiPositionScale", "coef", "sdi_pos_scale",
     "Each SDI step moves the fighter by stick times this.",
     "ftCo_Damage.c, ftCo_Guard.c"),
    (0x4BC, "AsdiScale", "coef", "x4BC",
     "When hitlag ends, ASDI moves the fighter by stick (or C-stick) times this.",
     "ftCo_Damage.c, ftCo_Guard.c"),

    # --- stamina mode ---
    (0x6D4, "StaminaPercentAlive", "count", "x6D4",
     "Stamina mode replaces your percent with this in the knockback formula, so a hit "
     "throws you the same distance at full health as at one HP.", "ftcoll.c"),
    (0x6D8, "StaminaPercentDead", "count", "x6D8",
     "And with this on the blow that takes you to zero, which is the death launch.",
     "ftcoll.c"),
]

# Constants that are not one field but a fixed combination of fields, emitted as a C#
# expression of the constants above so the derivation stays visible.
# name, kind, C# expression, python function of the field values, doc
DERIVED = [
    ("ShieldDecayPerFrame", "per_frame", "ShieldHoldDecay * ShieldHoldScaleHard",
     lambda v: f32(v["ShieldHoldDecay"] * v["ShieldHoldScaleHard"]),
     "Drain per frame of a fully pressed shield while held: ShieldHoldDecay at the "
     "hard end of the light-shield scale. A lighter press drains less (see "
     "ShieldHoldScaleLight)."),
]

# Old names other files still use, whose old meaning was wrong. Emitted as [Obsolete]
# aliases so the build points at every use; the consumers belong to other files.
# alias, canonical name, why
ALIASES = [
    ("WalkThreshold", "ForwardTiltThresholdX",
     "+0x098 is the forward-tilt X threshold (ftCo_AttackS3), not a walk threshold; "
     "the walk threshold is WalkStickThreshold. See docs/CONSTANTS.md, pending."),
]

# Cross-field invariants: (description, predicate over the value dict)
RELATIONS = [
    ("ShieldHealthOnBreak <= ShieldHealth",
     lambda v: v["ShieldHealthOnBreak"] <= v["ShieldHealth"]),
    ("a held shield must drain: ShieldDecayPerFrame > 0",
     lambda v: v["ShieldDecayPerFrame"] > 0),
    ("a held shield drains faster than it regenerates",
     lambda v: v["ShieldDecayPerFrame"] > v["ShieldRegenPerFrame"]),
    ("a light shield drains no faster than a hard one",
     lambda v: v["ShieldHoldScaleLight"] <= v["ShieldHoldScaleHard"]),
    ("a full shield survives at least one second of holding",
     lambda v: v["ShieldHealth"] / v["ShieldDecayPerFrame"] >= 60),
    ("a smash flick is further than a tilt: DashSmashStickThreshold > "
     "ForwardTiltThresholdX", lambda v: v["DashSmashStickThreshold"] > v["ForwardTiltThresholdX"]),
    ("UpSmashThresholdY > UpTiltThresholdY",
     lambda v: v["UpSmashThresholdY"] > v["UpTiltThresholdY"]),
    ("DownSmashThresholdY < DownTiltThresholdY",
     lambda v: v["DownSmashThresholdY"] < v["DownTiltThresholdY"]),
]


def f32(x):
    return struct.unpack(">f", struct.pack(">f", x))[0]


class Fail(Exception):
    pass


# ---------------------------------------------------------------- HSD archive
def locate(d):
    """Follow the game's path to ftCommonData. Returns (file offset, report lines)."""
    if len(d) < HSD_HEADER:
        raise Fail("file shorter than an HSD header")
    file_size, data_size, n_reloc, n_root, n_ref = struct.unpack_from(">5I", d, 0)
    if file_size != len(d):
        raise Fail("HSD header says %d bytes, file has %d" % (file_size, len(d)))
    reloc_at = HSD_HEADER + data_size
    root_at = reloc_at + 4 * n_reloc
    ref_at = root_at + 8 * n_root
    str_at = ref_at + 8 * n_ref
    if str_at > len(d):
        raise Fail("HSD tables run past the end of the file")
    relocs = set(struct.unpack_from(">%dI" % n_reloc, d, reloc_at))

    def name(off):
        end = d.find(b"\0", str_at + off)
        return d[str_at + off:end].decode("ascii", "replace")

    roots = {}
    for k in range(n_root):
        off, s = struct.unpack_from(">II", d, root_at + 8 * k)
        roots[name(s)] = off
    if ROOT_SYMBOL not in roots:
        raise Fail("root symbol %s not in this archive (roots: %s)"
                   % (ROOT_SYMBOL, ", ".join(sorted(roots))))
    root = roots[ROOT_SYMBOL]
    slots = struct.unpack_from(">%dI" % ROOT_SLOTS, d, HSD_HEADER + root)
    for k in range(ROOT_SLOTS):
        if root + 4 * k not in relocs:
            raise Fail("%s slot %d is not a relocated pointer" % (ROOT_SYMBOL, k))
    base = slots[0]
    inside = sorted(r for r in relocs if base <= r < base + STRUCT_SIZE)
    if inside:
        raise Fail("relocations inside ftCommonData at %s: it should hold no pointers"
                   % ", ".join("+0x%X" % (r - base) for r in inside))
    after = min((s for s in slots if s > base), default=None)
    if after is None or after < base + STRUCT_SIZE:
        raise Fail("next table at data 0x%X overlaps a 0x%X-byte struct at 0x%X"
                   % (after or 0, STRUCT_SIZE, base))
    report = [
        "HSD: file 0x%X bytes, data 0x%X, %d relocations, roots: %s"
        % (file_size, data_size, n_reloc, ", ".join(sorted(roots))),
        "%s at data 0x%X; slot 0 -> data 0x%X -> file 0x%X"
        % (ROOT_SYMBOL, root, base, HSD_HEADER + base),
        "size: next table at data 0x%X = ftCommonData + 0x%X (asserted 0x%X)%s"
        % (after, after - base, STRUCT_SIZE, "" if after == base + STRUCT_SIZE
           else "  [gap, not exact]"),
        "relocations inside the struct: none",
    ]
    return HSD_HEADER + base, report


# ---------------------------------------------------------------- typed layout
def decode(raw):
    out = []
    for k, t in enumerate(LAYOUT):
        o = 4 * k
        if t == "f":
            out.append(struct.unpack_from(">f", raw, o)[0])
        elif t == "i":
            out.append(struct.unpack_from(">i", raw, o)[0])
        elif t == "u":
            out.append(struct.unpack_from(">I", raw, o)[0])
        elif t == "c":
            out.append(struct.unpack_from(">4B", raw, o))
        else:
            raise Fail("bad layout char %r" % t)
    return out


def encode(values):
    parts = []
    for t, v in zip(LAYOUT, values):
        if t == "f":
            parts.append(struct.pack(">f", v))
        elif t == "i":
            parts.append(struct.pack(">i", v))
        elif t == "u":
            parts.append(struct.pack(">I", v))
        else:
            parts.append(struct.pack(">4B", *v))
    return b"".join(parts)


def round_trip(raw):
    """decode -> encode -> decode. Returns the decoded words; raises on any drift."""
    values = decode(raw)
    again = encode(values)
    if again != raw:
        bad = [k for k in range(len(LAYOUT)) if again[4*k:4*k+4] != raw[4*k:4*k+4]]
        raise Fail("round trip changed %d words, first at +0x%X"
                   % (len(bad), 4 * bad[0]))
    if encode(decode(again)) != again:
        raise Fail("second decode/encode pass is not stable")
    return values


# ---------------------------------------------------------------- validation
def check_kind(name, kind, v):
    """Returns an error string, or None."""
    if kind in INT_KINDS:
        if not isinstance(v, int):
            return "must be an int"
        if kind == "frames" and v <= 0:
            return "a window in frames must be > 0, got %d" % v
        if kind == "count" and v < 0:
            return "a count must be >= 0, got %d" % v
        return None
    if not isinstance(v, float) or math.isnan(v) or math.isinf(v):
        return "must be a finite float, got %r" % (v,)
    rules = {
        "threshold": (lambda x: 0.0 <= x <= 1.0, "a threshold must be in [0, 1]"),
        "neg_thr": (lambda x: -1.0 <= x < 0.0, "a signed threshold must be in [-1, 0)"),
        "fraction": (lambda x: 0.0 <= x < 1.0, "a fraction must be in [0, 1)"),
        "frames_f": (lambda x: x > 0 and x == int(x),
                     "a window in frames must be a whole number > 0"),
        "multiplier": (lambda x: x > 0, "a multiplier must be > 0"),
        "coef": (lambda x: x > 0, "a coefficient must be > 0"),
        "speed": (lambda x: x > 0, "a speed must be > 0"),
        "per_frame": (lambda x: x > 0, "a per-frame rate must be > 0"),
        "health": (lambda x: x > 0, "a health must be > 0"),
        "divisor": (lambda x: x >= 1, "a divisor must be >= 1"),
        "nonneg": (lambda x: x >= 0, "must be >= 0"),
        "radians": (lambda x: 0 < x < math.pi / 2, "an angle must be in (0, pi/2)"),
        "degrees": (lambda x: 0 < x < 90, "an angle must be in (0, 90) degrees"),
    }
    if kind not in rules:
        return "unknown kind %r" % kind
    ok, msg = rules[kind]
    return None if ok(v) else "%s, got %r" % (msg, v)


def norm(s):
    return " ".join(s.lower().split())


def check_table():
    """Static checks on FIELDS / DERIVED / ALIASES themselves."""
    errs = []
    if len(LAYOUT) * 4 != STRUCT_SIZE:
        errs.append("LAYOUT covers 0x%X bytes, struct is 0x%X" % (len(LAYOUT) * 4, STRUCT_SIZE))
    seen_off, seen_name, seen_doc = {}, {}, {}
    entries = [(n, doc) for _, n, _, _, doc, _ in FIELDS] + \
              [(n, doc) for n, _, _, _, doc in DERIVED] + \
              [(a, "alias of %s: %s" % (c, why)) for a, c, why in ALIASES]
    for off, n, kind, field, doc, where in FIELDS:
        if off % 4 or not 0 <= off < STRUCT_SIZE:
            errs.append("%s: offset 0x%X not an aligned word of the struct" % (n, off))
            continue
        if off in seen_off:
            errs.append("%s and %s both read +0x%03X" % (seen_off[off], n, off))
        seen_off[off] = n
        t = LAYOUT[off // 4]
        want = "iu" if kind in INT_KINDS else "f"
        if t not in want:
            errs.append("%s: kind %s needs %s but the struct has '%s' at +0x%03X"
                        % (n, kind, "an int" if want == "iu" else "a float", t, off))
        if not where:
            errs.append("%s: no decomp reader recorded" % n)
    for n, doc in entries:
        if n in seen_name:
            errs.append("name %s emitted twice" % n)
        seen_name[n] = True
        if not doc or not doc.strip():
            errs.append("%s: no doc comment" % n)
        elif norm(doc) in seen_doc:
            errs.append("%s and %s have the same doc comment: %r"
                        % (seen_doc[norm(doc)], n, doc))
        else:
            seen_doc[norm(doc)] = n
    names = {n for _, n, *_ in FIELDS} | {n for n, *_ in DERIVED}
    for a, c, _ in ALIASES:
        if c not in names:
            errs.append("alias %s points at unknown %s" % (a, c))
    return errs


def consumers(src_root, skip_file):
    """Every MeleeCommon.X referenced by the mod's C# sources: {name: [file:line]}."""
    use = {}
    pat = re.compile(r"\bMeleeCommon\.([A-Za-z_][A-Za-z0-9_]*)")
    for dirpath, dirnames, filenames in os.walk(src_root):
        dirnames[:] = [x for x in dirnames if x not in ("bin", "obj", ".git", ".vs")]
        for fn in filenames:
            if not fn.endswith(".cs"):
                continue
            p = os.path.join(dirpath, fn)
            if skip_file and os.path.abspath(p) == os.path.abspath(skip_file):
                continue
            with open(p, encoding="utf-8", errors="replace") as fh:
                for ln, line in enumerate(fh, 1):
                    for m in pat.finditer(line):
                        use.setdefault(m.group(1), []).append(
                            "%s:%d" % (os.path.relpath(p, src_root), ln))
    return use


# ---------------------------------------------------------------- real-Melee trace
def check_truth(path, v):
    """Measure the shield from a libmelee trace and compare. Returns (rows, errors)."""
    rows = []
    with open(path, encoding="utf-8") as fh:
        for line in fh:
            if line.strip():
                rows.append(json.loads(line))
    out, errs = [], []
    TOL_SLOPE, TOL_STEP = 0.0005, 0.0011   # the trace rounds shield to 3 decimals

    def row(label, dat, measured, tol, how):
        ok = abs(dat - measured) <= tol
        out.append((label, dat, measured, ok, how))
        if not ok:
            errs.append("%s: .dat %.6g vs Melee %.6g (tol %g)" % (label, dat, measured, tol))

    row("ShieldHealth", v["ShieldHealth"], rows[0]["shield"], TOL_SLOPE,
        "shield on the first traced frame")

    idx = [k for k, r in enumerate(rows) if r["beat"] == "shield"]
    if not idx:
        errs.append("trace has no 'shield' beat")
        return out, errs
    held = [rows[k] for k in idx if rows[k]["action"] in ("SHIELD_START", "SHIELD")]
    steps = [b["shield"] - a["shield"] for a, b in zip(held, held[1:])
             if b["f"] == a["f"] + 1]
    span = held[-1]["f"] - held[0]["f"]
    decay = (held[0]["shield"] - held[-1]["shield"]) / span
    row("ShieldDecayPerFrame (hold, full press)", v["ShieldDecayPerFrame"], decay,
        TOL_SLOPE, "slope over %d held frames of the shield beat" % span)
    worst = max(abs(-s - decay) for s in steps)
    if worst > TOL_STEP:
        errs.append("hold drain is not constant: a step is %.4f off the slope" % worst)

    # The rest beat after the shield: one transition frame, then pure regeneration.
    k = idx[-1] + 1
    rest = []
    while k < len(rows) and rows[k]["beat"] == "rest":
        rest.append(rows[k])
        k += 1
    t = next((j for j, r in enumerate(rest) if r["action"] != "SHIELD"), None)
    if t is None or t == 0 or t + 2 >= len(rest):
        errs.append("no shield release after the shield beat")
        return out, errs
    trans = rest[t]["shield"] - rest[t - 1]["shield"]
    regen_rows = rest[t:]
    rspan = regen_rows[-1]["f"] - regen_rows[0]["f"]
    regen = (regen_rows[-1]["shield"] - regen_rows[0]["shield"]) / rspan
    row("ShieldRegenPerFrame", v["ShieldRegenPerFrame"], regen, TOL_SLOPE,
        "slope over %d frames after the release" % rspan)
    row("release frame = -decay + regen", -v["ShieldDecayPerFrame"] + v["ShieldRegenPerFrame"],
        trans, TOL_STEP, "the frame the guard flag clears runs both")
    # Holding drains x278 * scale + x288 per frame: the hold slope pins x288 too.
    row("ShieldGuardFlatDrain", v["ShieldGuardFlatDrain"],
        decay - v["ShieldHoldDecay"] * v["ShieldHoldScaleHard"], TOL_SLOPE,
        "hold slope minus ShieldHoldDecay * ShieldHoldScaleHard")
    return out, errs


# ---------------------------------------------------------------- C# output
def cs_float(x):
    """Shortest decimal that parses back to the same float32, as a C# literal."""
    want = struct.pack(">f", x)
    for p in range(1, 10):          # 9 significant digits always round-trip a float32
        s = "%.*g" % (p, x)
        if struct.pack(">f", float(s)) == want:
            if "e" in s:                      # 6e+01 -> 60, keep 1e-05 as it is
                s = repr(float(s))
                s = s[:-2] if s.endswith(".0") else s
            return s + "f"
    raise Fail("cannot print %r as a float32 literal" % x)


def emit(values, prov):
    o = []
    w = o.append
    w("// GENERATED by tools/gen_common.py -- do not edit by hand.\n")
    w("// ftCommonData from the player's own PlCo.dat: the constants every fighter\n")
    w("// shares. Located the way the game does it -- the HSD root symbol\n")
    w("// %s, slot 0 -- and round-tripped before use; layout, validation\n" % ROOT_SYMBOL)
    w("// and the contrast with real Melee are in docs/CONSTANTS.md.\n")
    for line in prov:
        w("// %s\n" % line)
    w("\nnamespace MeleeTerraria.Common.Combat\n{\n")
    w("\tpublic static class MeleeCommonData\n\t{\n")
    first = True
    for off, n, kind, field, doc, where in FIELDS:
        if not first:
            w("\n")
        first = False
        v = values[n]
        w("\t\t/// <summary>%s</summary>\n" % doc)
        w("\t\t/// <remarks>ftCommonData +0x%03X (%s), read by %s.</remarks>\n"
          % (off, field, where))
        if kind in INT_KINDS:
            w("\t\tpublic const int %s = %d;\n" % (n, v))
        else:
            w("\t\tpublic const float %s = %s;\n" % (n, cs_float(v)))
    for n, kind, expr, _, doc in DERIVED:
        w("\n\t\t/// <summary>%s</summary>\n" % doc)
        w("\t\t/// <remarks>Derived: %s = %s.</remarks>\n" % (expr, cs_float(values[n])))
        w("\t\tpublic const float %s = %s;\n" % (n, expr))
    for a, c, why in ALIASES:
        w("\n\t\t/// <summary>Legacy alias of %s, kept so existing callers build.</summary>\n" % c)
        w("\t\t[System.Obsolete(\"%s\")]\n" % why.replace('"', "'"))
        w("\t\tpublic const float %s = %s;\n" % (a, c))
    w("\t}\n}\n")
    return "".join(o)


def check_emitted(text, values):
    """Second round trip, on the output: every literal must parse back to the exact
    float32 (or int) that was read. '%g' printing lost bits here before: 0.666667f
    is 0x3F2AAAB0, the .dat holds 0x3F2AAAAB."""
    seen = 0
    for m in re.finditer(r"public const (float|int) (\w+) = (-?[0-9][0-9.e+-]*)f?;", text):
        kind, n, lit = m.groups()
        v = values[n]
        same = (struct.pack(">f", float(lit)) == struct.pack(">f", v) if kind == "float"
                else int(lit) == v)
        if not same:
            raise Fail("emitted %s = %s does not round-trip to %r" % (n, lit, v))
        seen += 1
    if seen != len(FIELDS):
        raise Fail("parsed %d literal constants back, expected %d" % (seen, len(FIELDS)))


# ---------------------------------------------------------------- main
def parse_poke(s):
    m = re.fullmatch(r"\s*(0x[0-9A-Fa-f]+|\d+)\s*=\s*(\S+)\s*", s)
    if not m:
        raise Fail("--poke wants OFFSET=VALUE, got %r" % s)
    return int(m.group(1), 0), m.group(2)


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("plco", help="PlCo.dat from the player's own disc")
    ap.add_argument("--out", help="write MeleeCommon.g.cs here (class MeleeCommonData; only if every check passes)")
    ap.add_argument("--truth", help="melee_truth.jsonl from tools/melee_trace.py")
    ap.add_argument("--src", default=os.path.dirname(here),
                    help="mod source root scanned for MeleeCommon.X uses")
    ap.add_argument("--poke", action="append", default=[],
                    help="test only: overwrite struct word OFFSET with VALUE")
    args = ap.parse_args()
    log = lambda s="": sys.stderr.write(s + "\n")

    try:
        errs = check_table()
        if errs:
            raise Fail("field table is inconsistent:\n  " + "\n  ".join(errs))

        d = open(args.plco, "rb").read()
        base, report = locate(d)
        for line in report:
            log(line)
        raw = d[base:base + STRUCT_SIZE]
        words = round_trip(raw)
        log("round trip: 0x%X bytes, %d typed words decoded, re-encoded and compared: "
            "identical" % (STRUCT_SIZE, len(words)))

        for spec in args.poke:
            off, txt = parse_poke(spec)
            if off % 4 or not 0 <= off < STRUCT_SIZE:
                raise Fail("--poke offset 0x%X is not a word of the struct" % off)
            t = LAYOUT[off // 4]
            words[off // 4] = f32(float(txt)) if t == "f" else int(txt, 0)
            log("POKE +0x%03X = %s  (test: the checks below must refuse it)" % (off, txt))

        errs = []
        for i, ch in enumerate(LAYOUT):
            if ch != "f":
                continue
            v = words[i]
            if (not isinstance(v, float) or math.isnan(v) or math.isinf(v)
                    or abs(v) > ANCHOR_FLOAT_MAX):
                errs.append("struct word +0x%03X: not a finite float of sane magnitude (%r)"
                            % (4 * i, v))

        values = {}
        for off, n, kind, field, doc, where in FIELDS:
            values[n] = words[off // 4]
            e = check_kind(n, kind, values[n])
            if e:
                errs.append("%s (+0x%03X %s, %s): %s" % (n, off, field, kind, e))
        for n, kind, expr, fn, doc in DERIVED:
            values[n] = fn(values)
            e = check_kind(n, kind, values[n])
            if e:
                errs.append("%s (= %s, %s): %s" % (n, expr, kind, e))
        if not errs:
            for desc, pred in RELATIONS:
                if not pred(values):
                    errs.append("relation broken: " + desc)

        out_path = os.path.abspath(args.out) if args.out else None
        used = consumers(args.src, out_path)
        emitted = set(values) | {a for a, _, _ in ALIASES}
        for n in sorted(used):
            if n not in emitted:
                errs.append("MeleeCommon.%s is used at %s but would not be emitted"
                            % (n, ", ".join(used[n][:3])))
        for a, c, _ in ALIASES:
            for site in used.get(a, []):
                log("pending: %s uses legacy alias %s (= %s)" % (site, a, c))

        if args.truth:
            table, terrs = check_truth(args.truth, values)
            log("contrast with real Melee (%s):" % os.path.basename(args.truth))
            for label, dat, meas, ok, how in table:
                log("  %-40s .dat %-9.6g Melee %-8.4f %-8s [%s]"
                    % (label, dat, meas, "OK" if ok else "MISMATCH", how))
            errs += terrs

        if errs:
            raise Fail("%d check(s) failed:\n  %s" % (len(errs), "\n  ".join(errs)))

        prov = ["PlCo.dat: %d bytes; ftCommonData at file 0x%X (data 0x%X), 0x%X bytes"
                % (len(d), base, base - HSD_HEADER, STRUCT_SIZE),
                "round trip: identical; %d fields, %d derived, %d legacy alias(es); "
                "all checks passed" % (len(FIELDS), len(DERIVED), len(ALIASES))]
        text = emit(values, prov)
        check_emitted(text, values)
        log("emitted literals: every float parses back to the .dat's float32 bits")
        if out_path:
            tmp = out_path + ".tmp"
            with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
            os.replace(tmp, out_path)
            log("wrote %s" % out_path)
        else:
            sys.stdout.write(text)
        log("OK: %d fields, %d derived, %d alias(es), %d names used by the mod"
            % (len(FIELDS), len(DERIVED), len(ALIASES), len(used)))
        return 0
    except Fail as e:
        log("FAIL: %s" % e)
        log("nothing written.")
        return 1


if __name__ == "__main__":
    sys.exit(main())
