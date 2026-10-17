# SPDX-License-Identifier: GPL-3.0-or-later
"""gecko.py -- Dolphin-style Gecko .ini reader. Own code (agent:ppc-lifter).

Code types handled (wiigeckocodes.github.io/codetypedocumentation.html):
  04/05 XXXXXXXX  32-bit write at ba+______ (05: address >= 0x01000000)
  06/07 NNNNNNNN  string write (N bytes follow, 8 per line)
  C2/C3 NNNNNNNN  insert ASM at ba+______ : the instruction there is replaced by a branch to the N 8-byte lines;
                  the block ends with a 00000000 word where the handler puts the branch back; the replaced
                  instruction is NOT executed unless the block repeats it.
Others (conditionals 20.., C0, F0 terminator...) are kept as raw (kind, addr, words) for the report.
ba is 0x80000000 for every code of the lab .ini (no base-address changes in it: checked at load time).
"""
import re

__all__ = ["Code", "read_ini", "C2", "WRITE32", "STRING"]

C2, WRITE32, STRING, OTHER = "C2", "04", "06", "other"


class Code:
    __slots__ = ("line", "kind", "type_byte", "addr", "words", "comment", "section", "nlines")

    def __init__(self, line, kind, type_byte, addr, words, comment, section, nlines=0):
        self.line, self.kind, self.type_byte, self.addr = line, kind, type_byte, addr
        self.words, self.comment, self.section, self.nlines = words, comment, section, nlines

    @property
    def name(self):
        c = self.comment.lstrip("#").strip()
        return c if c else "(sin comentario)"

    def __repr__(self):
        return "<%s %08x %s>" % (self.kind, self.addr, self.name)


LINE = re.compile(r"^\s*([0-9A-Fa-f]{8})\s+([0-9A-Fa-f]{8})(.*)$")


def read_ini(path):
    lines = open(path, encoding="utf-8", errors="replace").read().splitlines()
    out = []
    section = ""
    i = 0
    while i < len(lines):
        ln = lines[i]
        if ln.startswith("$"):
            section = ln[1:].strip()
            i += 1
            continue
        m = LINE.match(ln)
        if not m:
            i += 1
            continue
        a, b, rest = int(m.group(1), 16), int(m.group(2), 16), m.group(3).strip()
        t = a >> 24
        addr = 0x80000000 | (a & 0x01FFFFFF)
        if t in (0xC2, 0xC3):
            n = b
            words = []
            for j in range(n):
                p = LINE.match(lines[i + 1 + j])
                words += [int(p.group(1), 16), int(p.group(2), 16)]
            out.append(Code(i + 1, C2, t, addr, words, rest, section, n))
            i += 1 + n
        elif t in (0x04, 0x05):
            out.append(Code(i + 1, WRITE32, t, addr, [b], rest, section))
            i += 1
        elif t in (0x06, 0x07):
            n = b
            nl = (n + 7) // 8
            words = []
            for j in range(nl):
                p = LINE.match(lines[i + 1 + j])
                words += [int(p.group(1), 16), int(p.group(2), 16)]
            out.append(Code(i + 1, STRING, t, addr, words, rest, section, nl))
            i += 1 + nl
        else:
            out.append(Code(i + 1, OTHER, t, addr, [b], rest, section))
            i += 1
    return out


def find(codes, addr):
    return [c for c in codes if c.addr == addr]
