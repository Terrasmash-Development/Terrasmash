# SPDX-License-Identifier: GPL-3.0-or-later
"""dol.py -- read-only GameCube DOL reader (the user's own main.dol). Own code (agent:ppc-lifter).

Dol(path).word(va) / disasm(va, n|end) / sda_bases() (r2 = _SDA2_BASE_, r13 = _SDA_BASE_ read from __init_registers,
reached through the first `bl` of the entry point). Nothing is written.
"""
import struct

from .ppcdec import decode

__all__ = ["Dol"]


class Dol:
    def __init__(self, path):
        d = open(path, "rb").read()
        self.d = d
        offs = struct.unpack(">18I", d[0:0x48])
        addrs = struct.unpack(">18I", d[0x48:0x90])
        sizes = struct.unpack(">18I", d[0x90:0xD8])
        self.bss_addr, self.bss_size = struct.unpack(">II", d[0xD8:0xE0])
        self.entry = struct.unpack(">I", d[0xE0:0xE4])[0]
        self.secs = [(i, a, s, o) for i, (o, a, s) in enumerate(zip(offs, addrs, sizes)) if s]
        self._sda = None

    def off(self, va):
        for i, a, s, o in self.secs:
            if a <= va < a + s:
                return o + (va - a)
        return None

    def has(self, va):
        return self.off(va) is not None

    def is_text(self, va):
        for i, a, s, o in self.secs:
            if a <= va < a + s:
                return i < 7
        return False

    def word(self, va):
        o = self.off(va)
        return None if o is None else struct.unpack(">I", self.d[o:o + 4])[0]

    def f32(self, va):
        o = self.off(va)
        return None if o is None else struct.unpack(">f", self.d[o:o + 4])[0]

    def f64(self, va):
        o = self.off(va)
        return None if o is None else struct.unpack(">d", self.d[o:o + 8])[0]

    def insn(self, va):
        w = self.word(va)
        return None if w is None else decode(w, va)

    def disasm(self, va, n=None, end=None):
        out = []
        pc = va
        while True:
            i = self.insn(pc)
            if i is None:
                break
            out.append(i)
            pc += 4
            if n is not None and len(out) >= n:
                break
            if end is not None and pc >= end:
                break
            if n is None and end is None and i.kind == "bclr" and i.a["bo"] == 20 and not i.a["lk"]:
                break
        return out

    def sda_bases(self):
        """(r2, r13) as __init_registers sets them: lis/addi pairs in the first callee of the entry point."""
        if self._sda is not None:
            return self._sda
        regs, found = {}, {}
        # __start: the first bl is __init_registers (symbols.txt agrees: 0x8000522C -> 0x80005340)
        target = None
        for i in self.disasm(self.entry, n=16):
            if i.kind == "branch" and i.a["lk"]:
                target = i.a["target"]
                break
        for i in self.disasm(target, n=16) if target else []:
            if i.op == "lis":
                regs[i.a["rt"]] = (i.a["uimm"] << 16)
            elif i.op == "addi" and i.a["ra"] == i.a["rt"] and i.a["rt"] in regs:
                found[i.a["rt"]] = (regs[i.a["rt"]] + i.a["simm"]) & 0xFFFFFFFF
            elif i.op == "ori" and i.a["ra"] == i.a["rt"] and i.a["rt"] in regs:
                found[i.a["rt"]] = (regs[i.a["rt"]] | i.a["uimm"]) & 0xFFFFFFFF
        self._sda = (found.get(2), found.get(13))
        return self._sda

    def callers(self, targets):
        """Every `bl` in the text sections whose target is in `targets`."""
        res = []
        for i, a, s, o in self.secs:
            if i >= 7:
                continue
            for k in range(0, s, 4):
                w = struct.unpack(">I", self.d[o + k:o + k + 4])[0]
                if (w >> 26) == 18 and (w & 1):
                    ins = decode(w, a + k)
                    if ins.a["target"] in targets:
                        res.append((a + k, ins.a["target"]))
        return res
