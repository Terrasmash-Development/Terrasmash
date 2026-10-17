#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Extract Melee's ENGLISH sound banks from the user's own GameCube disc image, keeping directories.

WHY THIS EXISTS. tools/extract_iso.py writes every file of the disc into ONE flat folder and,
when a name repeats, keeps the first entry in FST order and skips the rest
("if name in seen: ... continue"). The disc has two copies of most sound banks:
/audio/<name>.ssm (Japanese voices) and /audio/us/<name>.ssm (English voices), plus
/audio/smash2.sem and /audio/us/smash2.sem. /audio/ comes first in the FST, so the flat
folder ended up with the Japanese banks. melee_core.dll asks for "/audio/us/<name>"
(lbaudio_ax.c setup_audio_lang, with the saved language set to LANG_US), so this tool writes
<out>/audio/us/<name> and nothing else: the 55 .ssm of /audio/us/ and /audio/us/smash2.sem.

It also writes <out>/manifest.tsv, which answers "are these really different from the
Japanese ones?" without listening: for every name, size and md5 of the /audio/us/ copy, of the
/audio/ copy, and of the file of that name in the old flat folder (--flat), if given.

The image is opened read-only. Nothing here is part of the mod or of any release: the output
is the user's own disc, for the user's own machine (MeleeTerraria buildIgnore has tools\\*).

THE FORMAT (big-endian): 0x0424 FST offset, 0x0428 FST size. FST entry, 12 bytes:
[0] flags (1 = directory), [1:4] name offset in the string table, [4:8] file: disc offset /
directory: parent index, [8:12] file: length / directory: index just past its subtree.
Entry 0 is the root; its length field is the entry count.

Usage:
    python -I extract_audio_us.py --iso <ISO> --out <audio-out>
                                  [--flat <files>] [--dry-run]
"""
import argparse
import hashlib
import os
import struct
import sys


def be32(buf, at):
    return struct.unpack_from(">I", buf, at)[0]


def read_fst(fh):
    fh.seek(0x0424)
    fst_offset, fst_size = struct.unpack(">II", fh.read(8))
    if fst_offset == 0 or fst_size == 0 or fst_size > 64 * 1024 * 1024:
        sys.exit("not a GameCube image: FST at %#x, size %d" % (fst_offset, fst_size))
    fh.seek(fst_offset)
    fst = fh.read(fst_size)
    count = be32(fst, 8)
    if count * 12 > fst_size:
        sys.exit("inconsistent FST: %d entries do not fit in %d bytes" % (count, fst_size))
    return fst, count, count * 12


def walk(fst, count, strings_at):
    """Yields (index, full path, is_dir, disc offset, length) for every entry, in FST order."""
    def name_at(off):
        end = fst.index(b"\0", strings_at + off)
        return fst[strings_at + off:end].decode("shift_jis", errors="replace")

    stack = [("", count)]  # (directory path with trailing '/', index just past it)
    for i in range(1, count):
        while stack and i >= stack[-1][1]:
            stack.pop()
        e = i * 12
        flags = fst[e]
        name = name_at(be32(fst, e) & 0x00FFFFFF)
        a = be32(fst, e + 4)
        b = be32(fst, e + 8)
        base = stack[-1][0] if stack else ""
        if flags & 1:
            yield i, base + name + "/", True, 0, 0
            stack.append((base + name + "/", b))
        else:
            yield i, base + name, False, a, b


def md5_of(data):
    return hashlib.md5(data).hexdigest()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--iso", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--flat", default=None, help="old flat extraction to compare against (read only)")
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    out = os.path.abspath(args.out)
    if "ModSources" in out.replace("\\", "/").split("/"):
        sys.exit("refusing to write game files inside a mod folder: %s" % out)

    with open(args.iso, "rb") as fh:
        fst, count, strings_at = read_fst(fh)
        entries = list(walk(fst, count, strings_at))
        files = {p: (off, ln, i) for i, p, d, off, ln in entries if not d}

        # Names that occur more than once on the disc, and which copy a flat dump keeps.
        by_name = {}
        for i, p, d, off, ln in entries:
            if not d:
                by_name.setdefault(p.rsplit("/", 1)[-1], []).append(p)
        dups = {n: ps for n, ps in by_name.items() if len(ps) > 1}

        wanted = sorted(p for p in files
                        if p.startswith("audio/us/") and (p.endswith(".ssm") or p == "audio/us/smash2.sem"))
        if not wanted:
            sys.exit("no audio/us/ files in this image (a PAL or Japanese disc?)")
        print("%d FST entries; %d names occur more than once; %d files to extract from audio/us/"
              % (count, len(dups), len(wanted)))

        rows = []
        written = 0
        for p in wanted:
            off, ln, idx = files[p]
            fh.seek(off)
            data = fh.read(ln)
            if len(data) != ln:
                sys.exit("short read: %s (%d of %d bytes)" % (p, len(data), ln))
            name = p.rsplit("/", 1)[-1]
            jp = "audio/" + name
            jp_md5 = jp_size = "-"
            if jp in files:
                joff, jln, _ = files[jp]
                fh.seek(joff)
                jdata = fh.read(jln)
                jp_md5, jp_size = md5_of(jdata), str(jln)
            flat_md5 = flat_size = "-"
            if args.flat:
                fp = os.path.join(args.flat, name)
                if os.path.isfile(fp):
                    with open(fp, "rb") as ff:
                        fdata = ff.read()
                    flat_md5, flat_size = md5_of(fdata), str(len(fdata))
            us_md5 = md5_of(data)
            kept_by_flat = dups.get(name, [p])[0]
            rows.append((p, str(ln), us_md5, jp_size, jp_md5,
                         "same" if us_md5 == jp_md5 else ("no-jp-copy" if jp_md5 == "-" else "DIFFERENT"),
                         flat_size, flat_md5,
                         "-" if flat_md5 == "-" else ("us" if flat_md5 == us_md5 else ("jp" if flat_md5 == jp_md5 else "other")),
                         kept_by_flat))
            if not args.dry_run:
                dst = os.path.join(out, *p.split("/"))
                os.makedirs(os.path.dirname(dst), exist_ok=True)
                with open(dst, "wb") as fo:
                    fo.write(data)
                written += 1

    if not args.dry_run:
        os.makedirs(out, exist_ok=True)
        with open(os.path.join(out, "manifest.tsv"), "w", newline="\n") as fm:
            fm.write("# source image: %s\n" % os.path.abspath(args.iso))
            fm.write("path\tus_size\tus_md5\tjp_size\tjp_md5\tus_vs_jp\tflat_size\tflat_md5\tflat_is\tflat_extractor_kept\n")
            for r in rows:
                fm.write("\t".join(r) + "\n")

    n_diff = sum(1 for r in rows if r[5] == "DIFFERENT")
    n_same = sum(1 for r in rows if r[5] == "same")
    n_nojp = sum(1 for r in rows if r[5] == "no-jp-copy")
    flat_jp = sum(1 for r in rows if r[8] == "jp")
    flat_us = sum(1 for r in rows if r[8] == "us")
    print("audio/us vs audio: %d DIFFERENT, %d identical, %d with no Japanese copy" % (n_diff, n_same, n_nojp))
    if args.flat:
        print("old flat folder holds: %d Japanese copies, %d English copies (of the %d names)" % (flat_jp, flat_us, len(rows)))
    for r in rows:
        if r[0].endswith(("mario.ssm", "main.ssm", "smash2.sem", "nr_name.ssm", "fox.ssm")):
            print("  %-24s us %8s %s | jp %8s %s | %s | flat=%s" % (r[0], r[1], r[2][:8], r[3], r[4][:8], r[5], r[8]))
    if not args.dry_run:
        print("wrote %d files and manifest.tsv under %s" % (written, out))


if __name__ == "__main__":
    main()
