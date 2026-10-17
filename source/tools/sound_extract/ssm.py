#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Read Melee's sound banks (.ssm) and sound scripts (.sem) from the user's own extraction, in Python,
independently of melee_core.dll. Used to tell the English banks from the Japanese ones without
listening, and as the reference of the sound oracle (docs/SOUNDS.md, "Implementacion").

SSM (sysdolphin synth.c HSD_SynthSFXHeaderLoadCallback / HSD_SynthSFXSampleLoadCallback):
    0x00 u32 header_size   bytes of the entry stream, which starts at 0x10
    0x04 u32 data_size     bytes of sample data, copied to ARAM
    0x08 u32 count         entries
    0x0C u32 base_id       sample id of entry 0 (entry i is sample id base_id + i)
    0x10 entry stream: per entry u32 voice_count, u32 sample_rate, then voice_count blocks of 0x40:
         u16 loopFlag, u16 format, u32 loopAddress, u32 endAddress, u32 currentAddress (nibbles,
         relative to the sample data), AXPBADPCM (16 x s16 coefficients, gain, pred_scale, yn1,
         yn2), AXPBADPCMLOOP (loop_pred_scale, loop_yn1, loop_yn2), 2 bytes of padding
    sample data at roundup32(header_size + 0x10), data_size bytes.
DSP-ADPCM (public format, e.g. vgmstream ngc_dsp_decoder.c): frames of 8 bytes = 1 header byte
(scale = 1 << (h & 0xF), coefficient pair = h >> 4) and 14 4-bit samples;
sample = clamp16((nibble * scale * 2048 + 1024 + c0 * hist1 + c1 * hist2) >> 11).
Addresses count nibbles; the end address is the last sample nibble (inclusive).

SEM (axdriver.c AXDriver_8038DA70): five counted tables of big-endian u32 words; the 3rd is the
first script index of each bank, the 4th the file offset of each script. A sound id is
bank = id / 10000, script = table3[bank] + id % 10000. A script is a stream of u32 commands,
opcode in the top byte (AXDriverInterp); opcode 1 names the sample id (low 16 bits); the wait of
a command (parseWait) makes AXDriverExec start the pending sample before the wait elapses.

    python -I ssm.py info  <bank.ssm>
    python -I ssm.py compare <a.ssm> <b.ssm>          per entry: same samples? waveform correlation
    python -I ssm.py wav <bank.ssm> <entry> <out.wav>  decode one entry (first voice) at its own rate
    python -I ssm.py sem <smash2.sem> <sound_id> [...] the script of a sound id
"""
import struct
import sys
import wave

import numpy as np


def _u32(b, o):
    return struct.unpack_from(">I", b, o)[0]


def parse_ssm(blob):
    hsize, dsize, count, base = struct.unpack_from(">IIII", blob, 0)
    entries = []
    o = 0x10
    end = 0x10 + hsize
    for i in range(count):
        if o + 8 > end:
            raise ValueError("entry %d runs past the entry stream" % i)
        nv, rate = struct.unpack_from(">II", blob, o)
        if nv not in (1, 2):
            raise ValueError("entry %d: %d voices" % (i, nv))
        voices = []
        for k in range(nv):
            v = o + 8 + k * 0x40
            loop, fmt, la, ea, ca = struct.unpack_from(">HHIII", blob, v)
            coefs = struct.unpack_from(">16h", blob, v + 0x10)
            gain, ps, yn1, yn2 = struct.unpack_from(">Hhhh", blob, v + 0x30)
            lps, lyn1, lyn2 = struct.unpack_from(">hhh", blob, v + 0x38)
            voices.append(dict(loop=loop, fmt=fmt, loop_addr=la, end_addr=ea, cur_addr=ca,
                               coefs=coefs, ps=ps & 0xFF, yn1=yn1, yn2=yn2, lps=lps & 0xFF, lyn1=lyn1, lyn2=lyn2))
        entries.append(dict(index=i, id=base + i, rate=rate, voices=voices))
        o += 8 + nv * 0x40
    data_at = (hsize + 0x10 + 31) & ~31
    data = blob[data_at:data_at + dsize]
    if len(data) != dsize:
        raise ValueError("sample data short: %d of %d bytes" % (len(data), dsize))
    return dict(header_size=hsize, data_size=dsize, count=count, base=base, entries=entries, data=data)


def decode_voice(bank, voice, max_samples=None, loops=0):
    """DSP-ADPCM nibble walk from currentAddress to endAddress (inclusive); `loops` extra passes from
    loopAddress when the voice loops. Returns int16 samples."""
    if voice["fmt"] != 0:
        raise ValueError("format %d is not DSP-ADPCM" % voice["fmt"])
    data = bank["data"]
    c = voice["coefs"]
    out = []
    a = voice["cur_addr"]
    ps = voice["ps"]
    h1, h2 = voice["yn1"], voice["yn2"]
    passes = 0
    limit = max_samples if max_samples is not None else 1 << 30
    while len(out) < limit:
        if a % 16 == 0:  # a frame header: two nibbles
            ps = data[a >> 1]
            a += 2
        byte = data[a >> 1]
        nib = (byte >> 4) if (a % 2 == 0) else (byte & 0xF)
        if nib >= 8:
            nib -= 16
        scale = 1 << (ps & 0xF)
        ci = (ps >> 4) & 7
        s = (nib * scale * 2048 + 1024 + c[2 * ci] * h1 + c[2 * ci + 1] * h2) >> 11
        s = max(-32768, min(32767, s))
        h2, h1 = h1, s
        out.append(s)
        if a == voice["end_addr"]:
            if voice["loop"] and passes < loops:
                passes += 1
                a = voice["loop_addr"]
                ps, h1, h2 = voice["lps"], voice["lyn1"], voice["lyn2"]
                continue
            break
        a += 1
    return np.asarray(out, dtype=np.int16)


def entry_by_id(bank, sample_id):
    i = sample_id - bank["base"]
    if 0 <= i < bank["count"]:
        return bank["entries"][i]
    return None


def write_wav(path, samples, rate):
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(int(rate))
        w.writeframes(samples.astype("<i2").tobytes())


def ncc(a, b):
    """Normalised correlation at lag 0 over the common length (0 when either is silent)."""
    n = min(len(a), len(b))
    if n == 0:
        return 0.0
    x = a[:n].astype(np.float64)
    y = b[:n].astype(np.float64)
    d = np.sqrt((x * x).sum() * (y * y).sum())
    return float((x * y).sum() / d) if d > 0 else 0.0


# ---------------------------------------------------------------------------------------- SEM

def parse_sem(blob):
    o = 0
    tables = []
    for _ in range(5):
        n = _u32(blob, o)
        o += 4
        tables.append([_u32(blob, o + 4 * k) for k in range(n)])
        o += 4 * n
    return dict(blob=blob, bank_first=tables[2], scripts=tables[3])


def parse_wait(t, w):
    if t == 0:
        return w & 0xFFFFFF
    if t in (6, 7, 8, 9, 10, 11, 16, 17, 18, 19):
        return (w >> 8) & 0xFFFF
    if t in (12, 13):
        return (w >> 16) & 0xFF
    return 0


def sem_script(sem, sound_id, max_cmds=256):
    bank, idx = divmod(sound_id, 10000)
    if bank >= len(sem["bank_first"]):
        return None
    s = sem["bank_first"][bank] + idx
    if s >= len(sem["scripts"]) or (bank + 1 < len(sem["bank_first"]) and s >= sem["bank_first"][bank + 1]):
        return None
    off = sem["scripts"][s]
    cmds = []
    for k in range(max_cmds):
        w = _u32(sem["blob"], off + 4 * k)
        cmds.append((w >> 24, w))
        if (w >> 24) in (14, 15):
            break
    return cmds


def sem_first_play(sem, sound_id):
    """What AXDriverInterp does with a fresh sound machine until its first AXDriverExec that starts
    the sample: the sample id, the 5 ms ticks waited before that start, and the volume (x1A,
    starts at 0xFF), pan (x1C, starts at 0x80) and pitch (x20 cents, starts at 0) at that point."""
    cmds = sem_script(sem, sound_id)
    if cmds is None:
        return None
    ticks = 0
    fid = None
    vol, pan, cents = 0xFF, 0x80, 0
    for t, w in cmds:
        wait = parse_wait(t, w)
        if wait and fid is not None:
            return dict(fid=fid, ticks=ticks, vol=vol, pan=pan, cents=cents, script=cmds)
        ticks += wait
        if t == 1:
            fid = w & 0xFFFF
        elif t == 6:
            vol = w & 0xFF
        elif t == 7:
            vol = max(0, min(0xFF, vol + struct.unpack("b", bytes([w & 0xFF]))[0]))
        elif t == 8:
            pan = w & 0xFF
        elif t == 12:
            cents = struct.unpack("h", struct.pack("H", w & 0xFFFF))[0]
        elif t == 13:
            cents = max(-0x2A30, min(0x960, cents + struct.unpack("h", struct.pack("H", w & 0xFFFF))[0]))
        elif t in (14, 15):
            if fid is not None and t == 14:
                return dict(fid=fid, ticks=ticks, vol=vol, pan=pan, cents=cents, script=cmds)
            break
    return dict(fid=fid, ticks=ticks, vol=vol, pan=pan, cents=cents, script=cmds, never_started=True)


# ---------------------------------------------------------------------------------------- CLI

def _load(p):
    with open(p, "rb") as f:
        return f.read()


def main(argv):
    if len(argv) >= 2 and argv[0] == "info":
        b = parse_ssm(_load(argv[1]))
        print("header %d B, data %d B, %d entries, ids %d..%d" % (b["header_size"], b["data_size"], b["count"],
                                                                 b["base"], b["base"] + b["count"] - 1))
        for e in b["entries"][:400]:
            v = e["voices"][0]
            print("  #%-3d id %-5d %5d Hz %d voice(s) loop %d nibbles %d" % (e["index"], e["id"], e["rate"],
                                                                         len(e["voices"]), v["loop"], v["end_addr"] - v["cur_addr"] + 1))
        return 0
    if len(argv) >= 3 and argv[0] == "compare":
        a, b = parse_ssm(_load(argv[1])), parse_ssm(_load(argv[2]))
        print("A: %d entries ids %d.. data %d B | B: %d entries ids %d.. data %d B" % (a["count"], a["base"], a["data_size"],
                                                                                      b["count"], b["base"], b["data_size"]))
        same = diff = 0
        for ea, eb in zip(a["entries"], b["entries"]):
            xa = decode_voice(a, ea["voices"][0])
            xb = decode_voice(b, eb["voices"][0])
            ident = len(xa) == len(xb) and bool(np.array_equal(xa, xb))
            same += ident
            diff += not ident
            if not ident:
                print("  #%-3d id %-5d A %6d samples %5d Hz | B %6d samples %5d Hz | ncc %.3f" % (
                    ea["index"], ea["id"], len(xa), ea["rate"], len(xb), eb["rate"], ncc(xa, xb)))
        print("entries with identical decoded samples: %d; different: %d" % (same, diff))
        return 0
    if len(argv) >= 4 and argv[0] == "wav":
        b = parse_ssm(_load(argv[1]))
        e = b["entries"][int(argv[2])]
        x = decode_voice(b, e["voices"][0])
        write_wav(argv[3], x, e["rate"])
        print("entry %d (id %d): %d samples at %d Hz -> %s" % (e["index"], e["id"], len(x), e["rate"], argv[3]))
        return 0
    if len(argv) >= 3 and argv[0] == "sem":
        s = parse_sem(_load(argv[1]))
        for sid in argv[2:]:
            r = sem_first_play(s, int(sid, 0))
            print(sid, {k: v for k, v in (r or {}).items() if k != "script"},
                  [("%d" % t, "%08X" % w) for t, w in (r or {}).get("script", [])[:12]])
        return 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
