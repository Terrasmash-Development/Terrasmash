#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Write combat/combat.json from the player's own archives.

The mod loads that file from the data root. This script does not embed disc
values: combat and effect parameters come from the input archives.
White material and always-pass comparisons are host rendering choices.
A missing or unreadable input writes nothing and exits 1.

    python gen_combat_data.py --plco PlCo.dat --efco EfCoData.dat \
        --fighter PlPr.dat --animations PlPrAJ.dat --out combat/combat.json

PlCo.dat (same walk as gen_common.py):
  * ftLoadCommonData slot 0 is ftCommonData. Seven floats at the bury words
    are copied into "bury".
  * slot 18 is the port-colour table: four entries, four bytes each, the first
    three bytes of each entry are the colour. A pointer that is not relocated,
    or a table shorter than those bytes, is an error.

The sleep recipe is decoded from EfCoData's particle commands and the sleep
scripts and animation in PlPr.dat / PlPrAJ.dat. Unsupported commands fail closed;
no successful setup emits a permanently incomplete recipe.

The particle-bank version word follows the two layouts the engine accepts
(version 0, and versions 0x40 through 0x43). Any other version is an error.
"""
import argparse
import json
import math
import os
import struct
import sys

import gen_common

SYMBOL_EFFECTS = "effCommonDataTable"
HEADER_BYTES = 0x40
PORT_SLOT = 18
PORT_COUNT = 4
PORT_STRIDE = 4
BURY = (
    (0x5F8, "base"),
    (0x5FC, "handicapStep"),
    (0x600, "handicapRef"),
    (0x604, "rankStep"),
    (0x608, "rankRef"),
    (0x60C, "perPercent"),
    (0x610, "decrement"),
)


class Fail(ValueError):
    pass


def die(msg):
    print("gen_combat_data: " + msg, file=sys.stderr)
    sys.exit(1)


def archive(data):
    if len(data) < gen_common.HSD_HEADER:
        raise Fail("file shorter than an HSD header")
    file_size, data_size, n_reloc, n_root, n_ref = struct.unpack_from(">5I", data, 0)
    if file_size != len(data):
        raise Fail("HSD header says %d bytes, file has %d" % (file_size, len(data)))
    reloc_at = gen_common.HSD_HEADER + data_size
    root_at = reloc_at + 4 * n_reloc
    ref_at = root_at + 8 * n_root
    str_at = ref_at + 8 * n_ref
    if str_at > len(data) or reloc_at < 0:
        raise Fail("HSD tables run past the end of the file")
    relocs = set(struct.unpack_from(">%dI" % n_reloc, data, reloc_at))

    def name(off):
        end = data.find(b"\0", str_at + off)
        if end < 0:
            raise Fail("a root name runs past the end of the file")
        return data[str_at + off:end].decode("ascii", "replace")

    roots = {}
    for k in range(n_root):
        off, s = struct.unpack_from(">II", data, root_at + 8 * k)
        roots[name(s)] = off
    return {"data_size": data_size, "relocs": relocs, "roots": roots}


def slots_of(data, arch, symbol, n):
    if symbol not in arch["roots"]:
        raise Fail("root symbol %s is not in this archive" % symbol)
    root = arch["roots"][symbol]
    for k in range(n):
        if root + 4 * k not in arch["relocs"]:
            raise Fail("%s slot %d is not a relocated pointer" % (symbol, k))
    return struct.unpack_from(">%dI" % n, data, gen_common.HSD_HEADER + root)


def f32(data, off):
    return struct.unpack_from(">f", data, off)[0]


def bury_from(data):
    try:
        base, _report = gen_common.locate(data)
    except gen_common.Fail as e:
        raise Fail(str(e))
    out = {}
    for off, key in BURY:
        if off % 4 != 0 or off // 4 >= len(gen_common.LAYOUT):
            raise Fail("bury offset +0x%X is outside the common struct" % off)
        if gen_common.LAYOUT[off // 4] != "f":
            raise Fail("common-struct layout at +0x%X is not a float" % off)
        if base + off + 4 > len(data):
            raise Fail("bury word +0x%X runs past the end of the file" % off)
        value = f32(data, base + off)
        if not math.isfinite(value):
            raise Fail("bury %s is not finite" % key)
        out[key] = value
    if out["decrement"] == 0.0:
        raise Fail("bury decrement is 0")
    return out


def ports_from(data, arch):
    slot = slots_of(data, arch, gen_common.ROOT_SYMBOL, gen_common.ROOT_SLOTS)
    at = slot[PORT_SLOT]
    need = PORT_COUNT * PORT_STRIDE
    if at < 0 or at + need > arch["data_size"]:
        raise Fail("port-colour table does not fit in the data section")
    for rel in arch["relocs"]:
        if at < rel < at + need:
            raise Fail("a relocation falls inside the port-colour bytes")
    raw = data[gen_common.HSD_HEADER + at:gen_common.HSD_HEADER + at + need]
    colours = []
    for i in range(PORT_COUNT):
        r, g, b = raw[i * PORT_STRIDE:i * PORT_STRIDE + 3]
        colours.append([r, g, b])
    return colours


def command_list(data, bank_file, index):
    if bank_file < 0 or bank_file + 12 > len(data):
        raise Fail("particle bank is shorter than its header")
    version = struct.unpack_from(">H", data, bank_file)[0]
    if version == 0:
        count = struct.unpack_from(">I", data, bank_file + 4)[0]
        lists = count
        word = 2 + index
    elif version in (0x40, 0x41, 0x42, 0x43):
        reserved = struct.unpack_from(">I", data, bank_file + 4)[0]
        nreloc = struct.unpack_from(">I", data, bank_file + 8)[0]
        lists = nreloc + reserved
        word = 3 - reserved + index
    else:
        raise Fail("particle bank version 0x%X is not one this script reads" % version)
    if index < 0 or index >= lists:
        raise Fail("command list %d is outside this bank (0..%d)" % (index, lists - 1))
    slot = bank_file + 4 * word
    if slot < 0 or slot + 4 > len(data):
        raise Fail("command-list pointer %d falls outside the file" % index)
    ptr = struct.unpack_from(">I", data, slot)[0]
    if ptr == 0:
        raise Fail("command list %d is null" % index)
    cmd = bank_file + ptr
    if cmd < 0 or cmd + HEADER_BYTES > len(data):
        raise Fail("command list %d header falls outside the file" % index)
    return cmd


def header_from(data, cmd):
    def u16(off):
        return struct.unpack_from(">H", data, cmd + off)[0]

    def u32(off):
        return struct.unpack_from(">I", data, cmd + off)[0]

    floats = {}
    for off, key in (
        (0x0C, "grav"), (0x10, "fric"), (0x14, "vx"), (0x18, "vy"), (0x1C, "vz"),
        (0x20, "radius"), (0x24, "angle"), (0x28, "random"), (0x2C, "size"),
    ):
        value = f32(data, cmd + off)
        if not math.isfinite(value):
            raise Fail("command-list %s is not finite" % key)
        floats[key] = value
    floats.update({
        "type": u16(0),
        "texGroup": u16(2),
        "genLife": u16(4),
        "life": u16(6),
        "kind": u32(8),
    })
    return floats


def sleep_from(data, index, fighter, animations):
    arch = archive(data)
    if SYMBOL_EFFECTS not in arch["roots"]:
        raise Fail("root symbol %s is not in this archive" % SYMBOL_EFFECTS)
    root = arch["roots"][SYMBOL_EFFECTS]
    if root not in arch["relocs"] or root + 4 not in arch["relocs"]:
        raise Fail("%s bank pointers are not both relocated" % SYMBOL_EFFECTS)
    ptcl = struct.unpack_from(">I", data, gen_common.HSD_HEADER + root)[0]
    if ptcl >= arch["data_size"]:
        raise Fail("particle bank pointer is past the data section")
    cmd = command_list(data, gen_common.HSD_HEADER + ptcl, index)
    from combat_sleep import decode
    return decode(data, cmd, header_from(data, cmd), fighter, animations)


def main():
    p = argparse.ArgumentParser(description="Write combat/combat.json from the player's archives.")
    p.add_argument("--plco", required=True, help="PlCo.dat")
    p.add_argument("--out", required=True, help="combat.json to write")
    p.add_argument("--efco", required=True, help="EfCoData.dat")
    p.add_argument("--fighter", required=True, help="PlPr.dat")
    p.add_argument("--animations", required=True, help="PlPrAJ.dat")
    p.add_argument("--sleep-list", type=int, help="optional particle-list override; otherwise read from sleep scripts")
    args = p.parse_args()
    try:
        with open(args.plco, "rb") as f:
            plco = f.read()
        plco_arch = archive(plco)
        doc = {
            "version": 1,
            "bury": bury_from(plco),
            "ports": ports_from(plco, plco_arch),
        }
        with open(args.efco, "rb") as f:
            efco = f.read()
        with open(args.fighter, "rb") as f:
            fighter = f.read()
        with open(args.animations, "rb") as f:
            animations = f.read()
        from combat_sleep import scripts
        _, index = scripts(fighter, animations)
        if args.sleep_list is not None and args.sleep_list != index:
            raise Fail("particle-list override does not match the sleep scripts")
        doc["sleep"] = sleep_from(efco, index, fighter, animations)
    except Fail as e:
        die(str(e))
    except (OSError, ValueError, IndexError, KeyError, struct.error) as e:
        die(str(e))
    folder = os.path.dirname(os.path.abspath(args.out))
    os.makedirs(folder, exist_ok=True)
    tmp = args.out + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        json.dump(doc, f, indent=2, allow_nan=False)
        f.write("\n")
    os.replace(tmp, args.out)
    print("wrote %s" % args.out)


if __name__ == "__main__":
    main()
