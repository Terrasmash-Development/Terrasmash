#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""bench_tool.py -- the Python half of tools/bench (run it with `python3 -I`).

  world FILES_DIR OUT_DIR              GrNLa.dat -> coll.txt, pts.txt, cam.txt (Final Destination, read-only)
  truth OUT_DIR --truth-dir D [--extra NAME=SLP ...]
                                       the 29 recordings -> OUT_DIR/<REC>/{in.txt,truth.tsv,meta.txt} + OUT_DIR/recs.txt
  pick PROBE.txt REC_DIR               neutral-step count that lines P2 up with the recording (prints it)
  report --work W --recs recs.txt --dut TAG --ref TAG|- [--strict-cam] [--allow-diff] [--expect-truth-all] [--missing N]
                                       compares the host outputs of two DLLs with the truth and with each other
  pe-info DLL [SYMBOL ...]             image base, the exported names and the addresses of the named COFF symbols

Nothing here ships game data: every file is derived on the user's machine from the user's own disc files and
recordings, into the work directory. The .slp reader is independent of any DLL.
"""
import hashlib
import json
import os
import struct
import sys

# --------------------------------------------------------------------------------------------------------------
# .slp reader and truth extraction
# --------------------------------------------------------------------------------------------------------------


def U32(b, o): return int.from_bytes(b[o:o + 4], "big")
def I32(b, o): return int.from_bytes(b[o:o + 4], "big", signed=True)
def U16(b, o): return int.from_bytes(b[o:o + 2], "big")
def H(b, o): return b[o:o + 4].hex().upper()


def read_slp(path):
    d = open(path, "rb").read()
    k = d.index(b"raw[$U#l")
    ln = U32(d, k + 8)
    raw = d[k + 12:k + 12 + ln] if ln else d[k + 12:]
    if raw[0] != 0x35:
        raise SystemExit("%s: no event payloads" % path)
    sizes = {raw[2 + 3 * i]: U16(raw, 3 + 3 * i) for i in range((raw[1] - 1) // 3)}
    p = raw[1] + 1
    out = {"start": None, "pre": {}, "post": {}, "fs": {}}
    while p < len(raw) and raw[p] in sizes:
        c, n = raw[p], sizes[raw[p]]
        e = raw[p:p + 1 + n]
        if len(e) < 1 + n:
            break
        if c == 0x36:
            out["start"] = e
        elif c in (0x37, 0x38) and e[6] == 0:  # pre/post frame update of a main character (not the follower)
            out["pre" if c == 0x37 else "post"][(I32(e, 1), e[5])] = e
        elif c == 0x3A:
            out["fs"][I32(e, 1)] = U32(e, 5)
        p += 1 + n
    return out


# the 14 compared fields (+ action_frame and the pre-frame seed, reported apart): name, extractor over a post-frame event
FIELDS = [("act", lambda e: str(U16(e, 8))), ("facing", lambda e: H(e, 0x12)), ("px", lambda e: H(e, 0x0A)),
          ("py", lambda e: H(e, 0x0E)), ("svx", lambda e: H(e, 0x35)), ("svy", lambda e: H(e, 0x39)),
          ("kbx", lambda e: H(e, 0x3D)), ("kby", lambda e: H(e, 0x41)), ("gv", lambda e: H(e, 0x45)),
          ("pct", lambda e: H(e, 0x16)), ("hitlag", lambda e: H(e, 0x49)), ("shield", lambda e: H(e, 0x1A)),
          ("air", lambda e: str(e[0x2F])), ("jleft", lambda e: str(e[0x32])), ("af", lambda e: H(e, 0x22))]


def prep(slp, d, arm=None):
    """Writes in.txt (inputs by frame), truth.tsv (post-frame fields from the arm frame on) and meta.txt (run line)."""
    os.makedirs(d, exist_ok=True)
    s = read_slp(slp)
    g = s["start"]
    ports = [p for p in range(4) if g[0x66 + 0x24 * p] != 3]  # player type 3 = empty port
    if len(ports) != 2:
        raise SystemExit("%s: expected 2 ports, found %d" % (slp, len(ports)))
    frames = sorted({f for (f, p) in s["post"]})
    frames = [f for f in frames if all((f, p) in s["pre"] and (f, p) in s["post"] for p in ports)]
    if arm is None:  # the recording protocol: first isolated one-frame X press on the first port
        x = {f for f in frames if U32(s["pre"][(f, ports[0])], 0x2D) & 0x400}
        arm = min(f for f in x if f - 1 not in x and f + 1 not in x)
    arm = int(arm)
    with open(os.path.join(d, "in.txt"), "w", newline="\n") as fo:
        for f in frames:
            if f < 0:
                continue
            w = [str(f), "%08X" % s["fs"].get(f, 0)]
            for p in ports:
                e = s["pre"][(f, p)]
                w += [H(e, 0x2D), H(e, 0x19), H(e, 0x1D), H(e, 0x21), H(e, 0x25), H(e, 0x29)]
            fo.write(" ".join(w) + "\n")
    with open(os.path.join(d, "truth.tsv"), "w", newline="\n") as fo:
        for f in frames:
            if f < arm:
                continue
            for k, p in enumerate(ports):
                e = s["post"][(f, p)]
                fo.write("%d\t%d\t%s\t%s\n" % (f, k, "\t".join(fn(e) for _, fn in FIELDS), H(s["pre"][(f, p)], 0x07)))
    b0, b1 = s["post"][(arm - 1, ports[0])], s["post"][(arm - 1, ports[1])]
    ck = [g[0x65 + 0x24 * p] for p in ports]
    meta = [arm, frames[-1], H(b0, 0x0A), H(b0, 0x12), H(b1, 0x0A), H(b1, 0x12), ck[0], ck[1],
            U16(b1, 8), H(b1, 0x22), U16(b0, 8), H(b0, 0x22)]
    open(os.path.join(d, "meta.txt"), "w", newline="\n").write(" ".join(str(m) for m in meta) + "\n")
    return meta


# The 29 recordings: 27 files of the truth directory (arm frame from <NAME>.meta.json) + 2 free-form matches (--extra).
TRUTH_RECS = ("MARIO LUIGI DOC FOX FALCO PEACH CPTFALCON SHEIK BOWSER DK GANONDORF GAMEANDWATCH JIGGLYPUFF KIRBY LINK "
              "YLINK NESS PICHU PIKACHU SAMUS YOSHI ZELDA MARTH ROY MEWTWO POPO LINK_pilot").split()
EXTRA_RECS = ("D726", "D914")


def cmd_truth(out, truth_dir, extras):
    os.makedirs(out, exist_ok=True)
    lines = []
    missing = []
    for name in EXTRA_RECS:
        p = extras.get(name)
        if not p or not os.path.isfile(p):
            missing.append("%s (%s)" % (name, p))
            continue
        lines.append("%s %s" % (name, " ".join(str(m) for m in prep(p, os.path.join(out, name)))))
    for name in TRUTH_RECS:
        slp = os.path.join(truth_dir, name + ".slp")
        mj = os.path.join(truth_dir, name + ".meta.json")
        if not (os.path.isfile(slp) and os.path.isfile(mj)):
            missing.append("%s (%s)" % (name, slp))
            continue
        arm = json.load(open(mj))["arm_frame"]
        lines.append("%s %s" % (name, " ".join(str(m) for m in prep(slp, os.path.join(out, name), arm))))
    open(os.path.join(out, "recs.txt"), "w", newline="\n").write("\n".join(lines) + "\n")
    for m in missing:
        print("WARNING missing recording: " + m, file=sys.stderr)
    print("truth: %d recordings prepared, %d missing" % (len(lines), len(missing)))
    return 0 if lines else 2


# --------------------------------------------------------------------------------------------------------------
# World: Final Destination collision, stage points and camera block, straight from GrNLa.dat (HSD archive)
# --------------------------------------------------------------------------------------------------------------


def hsd_archive(path):
    d = open(path, "rb").read()
    fsize, dsize, nrel, npub, next_ = struct.unpack(">5I", d[:20])
    if fsize != len(d):
        raise SystemExit("%s: header says %d bytes, file has %d" % (path, fsize, len(d)))
    data = d[0x20:0x20 + dsize]
    tab = 0x20 + dsize + nrel * 4
    strs = tab + (npub + next_) * 8
    syms = {}
    for k in range(npub):
        off, so = struct.unpack(">II", d[tab + 8 * k:tab + 8 * k + 8])
        syms[d[strs + so:d.index(b"\0", strs + so)].decode()] = off
    return data, syms


def world_coll(data, syms):
    cd = syms["coll_data"]
    vp, vn, lp, ln = struct.unpack(">IiIi", data[cd:cd + 16])
    ranges = [struct.unpack(">hh", data[cd + 0x10 + 4 * g:cd + 0x14 + 4 * g]) for g in range(5)]
    vbits = [data[vp + 8 * k:vp + 8 * k + 8].hex().upper() for k in range(vn)]
    lines = [struct.unpack(">HHhhhhHH", data[lp + 16 * k:lp + 16 * k + 16]) for k in range(ln)]
    groupbit = [1, 2, 4, 8, 0]  # floor, ceiling, right wall, left wall, dynamic
    out = ["%d %d" % (vn, ln)]
    out += ["%s %s" % (b[:8], b[8:]) for b in vbits]
    for k, (v0, v1, p0, n0, p1, n1, hi, lo) in enumerate(lines):
        g = next((gi for gi, (s, c) in enumerate(ranges) if s <= k < s + c), None)
        kind = groupbit[g] if g is not None else 0
        out.append(" ".join(str(x) for x in (v0, v1, p0, n0, p1, n1, kind | (hi & 0x0300), lo)))
    return "\n".join(out) + "\n"


def world_points(data, syms):
    """The stage points (map_head entries): world position of each slot, summed down the joint chain in single precision."""
    U = lambda o: struct.unpack(">I", data[o:o + 4])[0]
    I = lambda o: struct.unpack(">i", data[o:o + 4])[0]
    F = lambda o: struct.unpack(">f", data[o:o + 4])[0]
    f32 = lambda x: struct.unpack("<f", struct.pack("<f", x))[0]
    mh = syms["map_head"]
    ep, en = U(mh), I(mh + 4)

    def walk(j, parent, out):
        while j:
            out.append((j, parent))
            c = U(j + 8)
            if c:
                walk(c, j, out)
            j = U(j + 0xC)

    pts = {}
    for e in range(en):
        eo = ep + 0xC * e
        root, pairs, npairs = U(eo), U(eo + 4), I(eo + 8)
        nodes = []
        walk(root, 0, nodes)
        par = dict(nodes)
        for k in range(npairs):
            idx, slot = struct.unpack(">hh", data[pairs + 4 * k:pairs + 4 * k + 4])
            j = nodes[idx][0]
            chain = []
            while j:
                chain.append(j)
                j = par.get(j, 0)
            chain.reverse()
            tx = ty = tz = 0.0
            for x in chain:
                tx = f32(tx + F(x + 0x2C))
                ty = f32(ty + F(x + 0x30))
                tz = f32(tz + F(x + 0x34))
            pts[slot] = (tx, ty, tz)
    hexf = lambda v: struct.pack(">f", v).hex().upper()
    return "".join("%d %s %s %s\n" % (s, hexf(x), hexf(y), hexf(z)) for s, (x, y, z) in sorted(pts.items()))


def world_camera(data, syms):
    """grGroundParam -> the 28 words of MtbStageCamera, in mtb.h order (the order of Ground_801C0800 / Ground_EnableMatchCamera)."""
    o = syms["grGroundParam"]
    i16 = lambda k: struct.unpack_from(">h", data, o + k)[0]
    I = lambda v: struct.pack(">i", v)
    raw = lambda k: data[o + k:o + k + 4]
    words = [I(112), raw(0x4C), I(i16(0x8)), raw(0x14), raw(0x1C), raw(0x18), raw(0x10), raw(0xC), raw(0x28), I(i16(0x2E)),
             raw(0x30), raw(0x34), raw(0x38), raw(0x3C), raw(0x40), raw(0x44), raw(0x48), raw(0x50), raw(0x54), raw(0x58),
             raw(0x5C), raw(0x60), raw(0x64), raw(0x20), raw(0x24), I(0), I(0), I(0)]
    return " ".join("%08X" % struct.unpack(">I", w)[0] for w in words) + "\n"


def cmd_world(files_dir, out):
    path = os.path.join(files_dir, "GrNLa.dat")
    data, syms = hsd_archive(path)
    os.makedirs(out, exist_ok=True)
    for name, text in (("coll.txt", world_coll(data, syms)), ("pts.txt", world_points(data, syms)),
                       ("cam.txt", world_camera(data, syms))):
        open(os.path.join(out, name), "w", newline="\n").write(text)
    print("world: %s -> coll.txt (%d lines), pts.txt (%d points), cam.txt (28 words)" % (
        path, open(os.path.join(out, "coll.txt")).read().count("\n"), open(os.path.join(out, "pts.txt")).read().count("\n")))
    return 0


# --------------------------------------------------------------------------------------------------------------
# Calibration and comparison with the truth
# --------------------------------------------------------------------------------------------------------------


def cmd_pick(probe, d):
    """Neutral-step count (nearest 240) at which P2 shows the recording's action and action_frame at FIRST-1.
    P2 idles through the whole recording, so its animation phase must match the real game's when the recording starts."""
    m = open(os.path.join(d, "meta.txt")).read().split()
    act, af = m[8], m[9]
    hits = [int(v[0]) for v in (l.split() for l in open(probe)) if len(v) == 5 and v[3] == act and v[4].upper() == af.upper()]
    best = min(hits, key=lambda n: (abs(n - 240), n)) if hits else 240
    print("pick %s: P2 truth act %s af %s; matching n: %s -> %d" % (os.path.basename(d.rstrip("/")), act, af, hits[:12], best), file=sys.stderr)
    print(best)
    return 0


def sgn(h):
    u = int(h, 16)
    return -(u & 0x7FFFFFFF) if u >> 31 else u


CSV_NAMES = [n for n, _ in FIELDS][:14]


def truth_cmp(csv_path, rec_dir):
    """Per slot: dict(entera, good, total, first_bad=(frame, [(field, ours, truth)...]), rc_bad, af_ok, seed_ok)."""
    T = {}
    for l in open(os.path.join(rec_dir, "truth.tsv")):
        v = l.rstrip("\n").split("\t")
        T[(int(v[0]), int(v[1]))] = v[2:]
    O = {}
    try:
        for l in open(csv_path):
            if l.startswith("frame"):
                continue
            v = l.strip().split(",")
            if len(v) >= 22:
                O[(int(v[0]), int(v[1]))] = v
    except OSError:
        pass
    first_frame = min(f for f, _ in T)
    res = []
    for s in (0, 1):
        fr = sorted(f for (f, k) in T if k == s)
        firstbad = None
        good = afok = seedok = rcbad = 0
        for f in fr:
            t = T[(f, s)]
            o = O.get((f, s))
            if o is None:
                diffs = [("missing", "", "")]
            else:
                rcbad += o[2] != "0"
                mine = [o[4], o[6], o[7], o[8], o[9], o[10], o[11], o[12], o[13], o[18], o[19], o[20], o[14], str(int(o[16]) - int(o[15]))]
                diffs = [(CSV_NAMES[i], mine[i], t[i]) for i in range(14) if mine[i].upper() != t[i].upper()]
                afok += o[5].upper() == t[14].upper()
                seedok += o[21].upper() == t[15].upper()
            if diffs:
                if firstbad is None:
                    firstbad = (f, diffs)
            else:
                good += 1
        res.append(dict(entera=firstbad is None, good=good, total=len(fr), first_bad=firstbad, rc_bad=rcbad, af_ok=afok,
                        seed_ok=seedok, first_frame=first_frame))
    return res


def describe_bad(r):
    f, df = r["first_bad"]
    dd = "; ".join("%s %s vs %s%s" % (n, a, b, " (%+d ulp)" % (sgn(a) - sgn(b)) if len(a) == 8 and len(b) == 8 else "")
                   for n, a, b in df[:3])
    return "frame %d (streak %d) %s, equal %d/%d" % (f, f - r["first_frame"], dd, r["good"], r["total"])


def first_diff(a, b):
    """None if the files are byte-identical, else a short description of the first differing line."""
    try:
        A = open(a, "rb").read()
        B = open(b, "rb").read()
    except OSError as e:
        return "missing file %s" % os.path.basename(e.filename or "?")
    if A == B:
        return None
    la, lb = A.replace(b"\r", b"").split(b"\n"), B.replace(b"\r", b"").split(b"\n")
    head = la[0].decode("ascii", "replace").split(",") if la and la[0].startswith(b"frame,") else None   # CSV column names
    for i, (x, y) in enumerate(zip(la, lb)):
        if x != y:
            tx, ty = x.decode("ascii", "replace").replace(",", " ").split(), y.decode("ascii", "replace").replace(",", " ").split()
            k = next((j for j in range(min(len(tx), len(ty))) if tx[j] != ty[j]), min(len(tx), len(ty)))
            col = head[k] if head and k < len(head) else "token %d" % k
            who = "frame %s" % tx[0] if tx else "line %d" % (i + 1)
            if head and len(tx) > 1:
                who += " slot %s" % tx[1]
            return "%s, %s: %s vs %s" % (who, col, tx[k] if k < len(tx) else "-", ty[k] if k < len(ty) else "-")
    return "lengths %d vs %d lines" % (len(la), len(lb))


def done_info(log):
    """The host's DONE line: (ok, step_rc_nonzero, exceptions, item_records)."""
    try:
        t = open(log, errors="replace").read()
    except OSError:
        return (False, -1, -1, 0, "no log")
    line = next((l for l in t.splitlines() if l.startswith("DONE")), None)
    if not line:
        return (False, -1, -1, 0, (t.strip().splitlines() or ["empty log"])[-1][:100])
    kv = dict(p.split("=", 1) for p in line.split() if "=" in p)
    return (True, int(kv.get("step_rc_nonzero", 0)), int(kv.get("dll_exceptions", 0)), int(kv.get("item_records", 0)), "")


def cmd_report(a):
    work = a["work"]
    recs = [l.split()[0] for l in open(a["recs"]) if l.strip()]
    dut, ref = a["dut"], a["ref"]
    modes = ("cam", "nc")
    out = []
    P = out.append
    fails = []

    def run(tag, rec, mode, ext):
        return os.path.join(work, "runs", tag, "%s.%s.%s" % (rec, mode, ext))

    tags = [dut] + ([ref] if ref != "-" else [])
    DN = {t: {(r, m): done_info(run(t, r, m, "log")) for r in recs for m in modes} for t in tags}
    TR = {t: {(r, m): (truth_cmp(run(t, r, m, "csv"), os.path.join(work, "truth", r))
                       if DN[t][(r, m)][0] and os.path.isfile(run(t, r, m, "csv")) else None)
              for r in recs for m in modes} for t in tags}

    def counts(t, m):
        slots = sum(1 for r in recs if TR[t][(r, m)] for s in TR[t][(r, m)] if s["entera"])
        full = sum(1 for r in recs if TR[t][(r, m)] and all(s["entera"] for s in TR[t][(r, m)]))
        return slots, full

    ok_run = {(r, m): DN[dut][(r, m)][0] and (ref == "-" or DN[ref][(r, m)][0]) for r in recs for m in modes}
    P("DUT %s" % a.get("dut_name", dut))
    P("REF %s" % (a.get("ref_name", ref) if ref != "-" else "none (--no-ref: items, item seeds and the per-step seed are NOT compared)"))
    P("")
    for r in recs:
        for m in modes:
            for t in tags:
                who = "DUT" if t == dut else "REF"
                if not DN[t][(r, m)][0]:
                    fails.append("%s %s: the %s host run did not finish: %s" % (r, m, who, DN[t][(r, m)][4]))
                elif TR[t][(r, m)] is None:
                    fails.append("%s %s: the %s host run finished but wrote no CSV" % (r, m, who))
    if a.get("lost"):
        fails.append("the DUT lacks exports that %s: %s (the bench would silently run without them)" % (
            "the reference has" if ref != "-" else "the bench uses", a["lost"]))

    P("== per recording: truth (ENTERA = all 14 fields bit-for-bit on every frame; else FALLA <first failing frame>)")
    P("%-13s %-12s %-12s %-12s %-12s %s" % ("recording", "dut cam P1", "dut cam P2", "dut nc P1", "dut nc P2",
                                            "vs ref: cam/nc  C=csv I=items S=seed (= identical)  | camera readout"))
    ident = {k: 0 for k in ("csv_cam", "csv_nc", "items_cam", "items_nc", "seed_cam", "seed_nc", "camrd")}
    ncomp = 0
    nitems = 0
    cam_diffs = []
    for r in recs:
        cells = []
        for m in modes:
            tr = TR[dut][(r, m)]
            for s in (0, 1):
                cells.append("NO RUN" if tr is None else ("ENTERA" if tr[s]["entera"] else "FALLA %d" % tr[s]["first_bad"][0]))
        extra = ""
        if ref != "-":
            ncomp += 1
            bits = []
            for m in modes:
                if not ok_run[(r, m)]:
                    bits.append("%s ---" % m)
                    continue
                d = {w: first_diff(run(dut, r, m, e), run(ref, r, m, e)) for w, e in (("csv", "csv"), ("items", "items"), ("seed", "side"))}
                for w in d:
                    ident["%s_%s" % (w, m)] += d[w] is None
                    if d[w]:
                        fails.append("%s %s %s differs from the reference: %s" % (r, m, w, d[w]))
                bits.append("%s %s%s%s" % (m, "=" if d["csv"] is None else "C", "=" if d["items"] is None else "I", "=" if d["seed"] is None else "S"))
            dc = first_diff(run(dut, r, "cam", "camrd"), run(ref, r, "cam", "camrd")) if ok_run[(r, "cam")] else "no run"
            ident["camrd"] += dc is None
            if dc:
                cam_diffs.append("%s camera readout differs from the reference: %s" % (r, dc))
            extra = "  ".join(bits) + " | " + ("=" if dc is None else "CAM-DIFF")
        P("%-13s %-12s %-12s %-12s %-12s %s" % ((r,) + tuple(cells) + (extra,)))
        nitems += DN[dut][(r, "cam")][3]
        for m in modes:
            tr = TR[dut][(r, m)]
            if tr is None:
                continue
            for s in (0, 1):
                if tr[s]["entera"]:
                    continue
                # a truth failure counts when the reference does better (or there is no reference: then everything must be ENTERA)
                rt = TR[ref][(r, m)] if ref != "-" else None
                if rt is None:
                    worse = True
                    note = ""
                elif rt[s]["entera"]:
                    worse, note = True, "  [the reference is ENTERA here]"
                else:
                    worse, note = tr[s]["first_bad"][0] < rt[s]["first_bad"][0], "  [the reference fails at frame %d]" % rt[s]["first_bad"][0]
                if worse:
                    fails.append("%s %s P%d FALLA: %s%s" % (r, m, s + 1, describe_bad(tr[s]), note))
            # the RNG against the real game: the seed at each slot's pre-frame update; must not be worse than the reference's
            rt = TR[ref][(r, m)] if ref != "-" else None
            for s in (0, 1):
                if rt is not None and tr[s]["seed_ok"] < rt[s]["seed_ok"]:
                    fails.append("%s %s P%d RNG: the pre-frame seed equals the real game's on %d of %d frames, the reference's on %d" % (
                        r, m, s + 1, tr[s]["seed_ok"], tr[s]["total"], rt[s]["seed_ok"]))
            ok, rcb, exc, _, why = DN[dut][(r, m)]
            if rcb or exc:
                fails.append("%s %s: step rc != 0 in %d steps, %d DLL exceptions" % (r, m, rcb, exc))

    P("")
    P("== truth totals (slots ENTERA of %d, recordings with both slots ENTERA of %d)" % (2 * len(recs), len(recs)))
    for t in tags:
        for m in modes:
            s, f = counts(t, m)
            P("   %-4s %-10s slots %d/%d, recordings %d/%d" % ("DUT" if t == dut else "REF", "with cam" if m == "cam" else "no camera", s, 2 * len(recs), f, len(recs)))
    for t in tags:
        tot = sum(s["total"] for r in recs for m in modes if TR[t][(r, m)] for s in TR[t][(r, m)])
        sok = sum(s["seed_ok"] for r in recs for m in modes if TR[t][(r, m)] for s in TR[t][(r, m)])
        P("   %-4s pre-frame seed equal to the real game's on %d of %d slot-frames" % ("DUT" if t == dut else "REF", sok, tot))
    if ref != "-":
        P("")
        P("== byte-for-byte against the reference (recordings identical, of %d)" % ncomp)
        P("   CSV            with camera %d/%d, no camera %d/%d" % (ident["csv_cam"], ncomp, ident["csv_nc"], ncomp))
        P("   items+seed     with camera %d/%d, no camera %d/%d   (%d item records in the DUT bench)" % (ident["items_cam"], ncomp, ident["items_nc"], ncomp, nitems))
        P("   seed per step  with camera %d/%d, no camera %d/%d" % (ident["seed_cam"], ncomp, ident["seed_nc"], ncomp))
        P("   camera readout %d/%d (%s)" % (ident["camrd"], ncomp, "counted as a failure" if a.get("strict_cam") else "informational; --strict-cam makes it a failure"))
        if a.get("strict_cam"):
            fails += cam_diffs
        elif cam_diffs:
            P("   note: %d camera-readout differences; first: %s" % (len(cam_diffs), cam_diffs[0]))
    if a.get("allow_diff"):
        fails = [f for f in fails if "differs from the reference" not in f]
    if a.get("missing"):
        fails.append("%d of the 29 recordings are missing, so 29/29 cannot be claimed (--allow-missing to accept)" % a["missing"])
    P("")
    if fails:
        P("== FAILURES (%d)" % len(fails))
        for f in fails[:40]:
            P("   " + f)
        if len(fails) > 40:
            P("   ... %d more" % (len(fails) - 40))
    verdict = "PASS" if not fails else "FAIL"
    s_cam, f_cam = counts(dut, "cam")
    s_nc, f_nc = counts(dut, "nc")
    n = len(recs)
    if ref != "-":
        same = min(ident["csv_cam"], ident["csv_nc"], ident["items_cam"], ident["items_nc"], ident["seed_cam"], ident["seed_nc"])
        P("BENCH %s: %d/%d recordings identical to the reference (CSV, items+seed, seed; with and without camera); truth: %d/%d ENTERA with camera, %d/%d without" % (
            verdict, same, n, f_cam, n, f_nc, n))
    else:
        P("BENCH %s: truth %d/%d recordings ENTERA with camera, %d/%d without (no reference compared)" % (verdict, f_cam, n, f_nc, n))
    text = "\n".join(out) + "\n"
    sys.stdout.write(text)
    open(os.path.join(work, "runs", dut, "report.txt"), "w", newline="\n").write(text)
    return 0 if verdict == "PASS" else 1


# --------------------------------------------------------------------------------------------------------------
# PE reader (exports and COFF symbols), so that no Linux tool is needed to inspect a DLL
# --------------------------------------------------------------------------------------------------------------


def pe_info(path, want=()):
    d = open(path, "rb").read()
    e = struct.unpack_from("<I", d, 0x3C)[0]
    if d[e:e + 4] != b"PE\0\0":
        raise SystemExit("%s: not a PE file" % path)
    nsec, _, symptr, nsyms, optsz = struct.unpack_from("<HIIIH", d, e + 6)
    opt = e + 24
    plus = struct.unpack_from("<H", d, opt)[0] == 0x20B
    base = struct.unpack_from("<Q", d, opt + 24)[0] if plus else struct.unpack_from("<I", d, opt + 28)[0]
    exp_rva = struct.unpack_from("<I", d, opt + (112 if plus else 96))[0]
    secs = []
    for i in range(nsec):
        s = opt + optsz + 40 * i
        vsz, va, rsz, rptr = struct.unpack_from("<IIII", d, s + 8)
        secs.append((va, max(vsz, rsz), rptr))

    def off(rva):
        for va, sz, rptr in secs:
            if va <= rva < va + sz:
                return rptr + rva - va
        return None

    out = ["base %x" % base]
    if exp_rva and off(exp_rva) is not None:
        x = off(exp_rva)
        nnames, _, names_rva = struct.unpack_from("<III", d, x + 24)
        for i in range(nnames):
            n = struct.unpack_from("<I", d, off(names_rva) + 4 * i)[0]
            o = off(n)
            out.append("export " + d[o:d.index(b"\0", o)].decode("ascii", "replace"))
    if want and symptr and nsyms:
        strtab = symptr + 18 * nsyms
        i = 0
        while i < nsyms:
            q = symptr + 18 * i
            raw, value, secno, _, _, naux = struct.unpack_from("<8sIhHBB", d, q)
            if raw[:4] == b"\0\0\0\0":
                so = struct.unpack_from("<I", raw, 4)[0]
                nm = d[strtab + so:d.index(b"\0", strtab + so)].decode("ascii", "replace")
            else:
                nm = raw.rstrip(b"\0").decode("ascii", "replace")
            if nm in want and 0 < secno <= len(secs):
                out.append("sym %s %x" % (nm, base + secs[secno - 1][0] + value))
            i += 1 + naux
    print("\n".join(out))
    return 0


def main():
    sys.stdout.reconfigure(newline="\n")   # the shell scripts read this output: no CR
    sys.stderr.reconfigure(newline="\n")
    c, v = sys.argv[1], sys.argv[2:]
    if c == "pe-info":
        return pe_info(v[0], tuple(v[1:]))
    if c == "world":
        return cmd_world(*v)
    if c == "truth":
        out = v[0]
        truth_dir = v[v.index("--truth-dir") + 1]
        extras = {}
        for i, x in enumerate(v):
            if x == "--extra":
                n, p = v[i + 1].split("=", 1)
                extras[n] = p
        return cmd_truth(out, truth_dir, extras)
    if c == "pick":
        return cmd_pick(*v)
    if c == "report":
        a = {"strict_cam": "--strict-cam" in v, "allow_diff": "--allow-diff" in v, "expect_truth_all": "--expect-truth-all" in v,
             "missing": int(v[v.index("--missing") + 1]) if "--missing" in v else 0}
        for k in ("dut-name", "ref-name", "lost-exports"):
            if "--" + k in v:
                a[{"dut-name": "dut_name", "ref-name": "ref_name", "lost-exports": "lost"}[k]] = v[v.index("--" + k) + 1]
        for k in ("work", "recs", "dut", "ref"):
            a[k] = v[v.index("--" + k) + 1]
        return cmd_report(a)
    raise SystemExit(__doc__)


if __name__ == "__main__":
    sys.exit(main())
