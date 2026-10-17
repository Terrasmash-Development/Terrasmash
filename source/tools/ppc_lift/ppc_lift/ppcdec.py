# SPDX-License-Identifier: GPL-3.0-or-later
"""ppcdec.py -- structured PowerPC (Gekko) decoder for the lifter. Own code (agent:ppc-lifter); no game data.

Insn fields: addr, raw, op (mnemonic without the Rc dot), rc (bool), and a dict `a` with the operands by role:
  rt/rs (target/source GPR), ra, rb, rc_ (A-form C register), d (signed 16), uimm, simm, crf, sh/mb/me, bo/bi,
  target (absolute, for b/bc with the given pc), lk, aa, spr, ft/fa/fb/fc (FPRs).
The `kind` tells the lifter how to treat it: 'load', 'store', 'loadx', 'storex', 'arith', 'cmp', 'branch', 'bc',
'bclr', 'bcctr', 'fp', 'fcmp', 'fpm' (move/convert), 'spr', 'cr', 'nop', 'ps' (paired single), 'word' (data).
"""
import struct

__all__ = ["Insn", "decode", "fmt"]


def s16(x):
    return x - 0x10000 if x & 0x8000 else x


def s26(x):
    return x - 0x4000000 if x & 0x2000000 else x


SPR = {1: "xer", 8: "lr", 9: "ctr", 912: "gqr0", 913: "gqr1", 914: "gqr2", 915: "gqr3", 916: "gqr4", 917: "gqr5",
       918: "gqr6", 919: "gqr7", 920: "hid2", 268: "tbl", 269: "tbu"}

D_LOADS = {32: "lwz", 33: "lwzu", 34: "lbz", 35: "lbzu", 40: "lhz", 41: "lhzu", 42: "lha", 43: "lhau", 46: "lmw",
           48: "lfs", 49: "lfsu", 50: "lfd", 51: "lfdu"}
D_STORES = {36: "stw", 37: "stwu", 38: "stb", 39: "stbu", 44: "sth", 45: "sthu", 47: "stmw", 52: "stfs", 53: "stfsu",
            54: "stfd", 55: "stfdu"}
WIDTH = {"lwz": 4, "lwzu": 4, "lbz": 1, "lbzu": 1, "lhz": 2, "lhzu": 2, "lha": 2, "lhau": 2, "lfs": 4, "lfsu": 4,
         "lfd": 8, "lfdu": 8, "stw": 4, "stwu": 4, "stb": 1, "stbu": 1, "sth": 2, "sthu": 2, "stfs": 4, "stfsu": 4,
         "stfd": 8, "stfdu": 8, "lwzx": 4, "lbzx": 1, "lhzx": 2, "lhax": 2, "stwx": 4, "stbx": 1, "sthx": 2,
         "lfsx": 4, "stfsx": 4, "lfdx": 8, "stfdx": 8, "lwzux": 4, "stwux": 4, "lmw": 4, "stmw": 4}
X_LOADS = {23: "lwzx", 87: "lbzx", 279: "lhzx", 343: "lhax", 535: "lfsx", 599: "lfdx", 55: "lwzux"}
X_STORES = {151: "stwx", 215: "stbx", 407: "sthx", 663: "stfsx", 727: "stfdx", 183: "stwux"}
X_LOGIC = {28: "and", 60: "andc", 124: "nor", 316: "xor", 412: "orc", 476: "nand", 284: "eqv", 24: "slw", 536: "srw",
           792: "sraw", 444: "or"}
XO_ARITH = {266: "add", 40: "subf", 235: "mullw", 491: "divw", 459: "divwu", 75: "mulhw", 11: "mulhwu", 10: "addc",
            8: "subfc", 138: "adde", 136: "subfe", 104: "neg", 202: "addze", 200: "subfze", 234: "addme"}
A_FP = {18: "fdiv", 20: "fsub", 21: "fadd", 22: "fsqrt", 24: "fres", 26: "frsqrte", 25: "fmul", 23: "fsel",
        28: "fmsub", 29: "fmadd", 30: "fnmsub", 31: "fnmadd"}
X_FP = {0: "fcmpu", 32: "fcmpo", 12: "frsp", 14: "fctiw", 15: "fctiwz", 40: "fneg", 72: "fmr", 136: "fnabs",
        264: "fabs", 583: "mffs", 711: "mtfsf", 38: "mtfsb1", 70: "mtfsb0", 64: "mcrfs"}
CR_OPS = {257: "crand", 449: "cror", 193: "crxor", 225: "crnand", 33: "crnor", 289: "creqv", 129: "crandc",
          417: "crorc", 0: "mcrf"}


class Insn:
    __slots__ = ("addr", "raw", "op", "rc", "kind", "a")

    def __init__(self, addr, raw, op, kind, rc=False, **a):
        self.addr, self.raw, self.op, self.kind, self.rc, self.a = addr, raw, op, kind, rc, a

    def __repr__(self):
        return "%08x %08x %s" % (self.addr, self.raw, fmt(self))

    @property
    def width(self):
        return WIDTH.get(self.op, 0)

    @property
    def is_float_mem(self):
        return self.op.startswith(("lf", "stf"))


def decode(w, pc):
    """Decode the 32-bit word w located at address pc."""
    op = w >> 26
    rD = (w >> 21) & 31
    rA = (w >> 16) & 31
    rB = (w >> 11) & 31
    rC = (w >> 6) & 31
    d = s16(w & 0xFFFF)
    u = w & 0xFFFF
    rc = bool(w & 1)
    if w == 0x60000000:
        return Insn(pc, w, "nop", "nop")
    if op == 18:
        t = s26(w & 0x3FFFFFC)
        aa = bool(w & 2)
        return Insn(pc, w, "bl" if w & 1 else "b", "branch", target=(t if aa else pc + t) & 0xFFFFFFFF, lk=bool(w & 1), aa=aa)
    if op == 16:
        t = s16(w & 0xFFFC)
        aa = bool(w & 2)
        return Insn(pc, w, "bc", "bc", bo=rD, bi=rA, target=(t if aa else pc + t) & 0xFFFFFFFF, lk=bool(w & 1), aa=aa)
    if op == 19:
        xo = (w >> 1) & 0x3FF
        if xo == 16:
            return Insn(pc, w, "bclr", "bclr", bo=rD, bi=rA, lk=bool(w & 1))
        if xo == 528:
            return Insn(pc, w, "bcctr", "bcctr", bo=rD, bi=rA, lk=bool(w & 1))
        if xo == 150:
            return Insn(pc, w, "isync", "nop")
        if xo in CR_OPS:
            return Insn(pc, w, CR_OPS[xo], "cr", crbd=rD, crba=rA, crbb=rB)
        return Insn(pc, w, "op19.%d" % xo, "unknown")
    if op in D_LOADS:
        nm = D_LOADS[op]
        return Insn(pc, w, nm, "load", rt=rD, ra=rA, d=d, fp=nm.startswith("lf"))
    if op in D_STORES:
        nm = D_STORES[op]
        return Insn(pc, w, nm, "store", rs=rD, ra=rA, d=d, fp=nm.startswith("stf"))
    if op in (56, 57, 60, 61):
        nm = {56: "psq_l", 57: "psq_lu", 60: "psq_st", 61: "psq_stu"}[op]
        return Insn(pc, w, nm, "ps", ft=rD, ra=rA, d=s16((w & 0xFFF) | (0xF000 if w & 0x800 else 0)), wbit=(w >> 15) & 1, gqr=(w >> 12) & 7)
    if op == 14:
        return Insn(pc, w, "li" if rA == 0 else "addi", "arith", rt=rD, ra=rA, simm=d)
    if op == 15:
        return Insn(pc, w, "lis" if rA == 0 else "addis", "arith", rt=rD, ra=rA, simm=d, uimm=u)
    if op in (12, 13):
        return Insn(pc, w, "addic", "arith", rc=(op == 13), rt=rD, ra=rA, simm=d)
    if op == 7:
        return Insn(pc, w, "mulli", "arith", rt=rD, ra=rA, simm=d)
    if op == 8:
        return Insn(pc, w, "subfic", "arith", rt=rD, ra=rA, simm=d)
    if op in (24, 25, 26, 27, 28, 29):
        nm = {24: "ori", 25: "oris", 26: "xori", 27: "xoris", 28: "andi", 29: "andis"}[op]
        return Insn(pc, w, nm, "arith", rc=(op in (28, 29)), rt=rA, ra=rD, uimm=u)  # rA is the target for logic imm
    if op == 10:
        return Insn(pc, w, "cmplwi", "cmp", crf=rD >> 2, ra=rA, uimm=u)
    if op == 11:
        return Insn(pc, w, "cmpwi", "cmp", crf=rD >> 2, ra=rA, simm=d)
    if op == 20:
        return Insn(pc, w, "rlwimi", "arith", rc=rc, rt=rA, ra=rD, sh=rB, mb=rC, me=(w >> 1) & 31)
    if op == 21:
        return Insn(pc, w, "rlwinm", "arith", rc=rc, rt=rA, ra=rD, sh=rB, mb=rC, me=(w >> 1) & 31)
    if op == 23:
        return Insn(pc, w, "rlwnm", "arith", rc=rc, rt=rA, ra=rD, rb=rB, mb=rC, me=(w >> 1) & 31)
    if op == 31:
        xo = (w >> 1) & 0x3FF
        xo9 = (w >> 1) & 0x1FF
        if xo == 0:
            return Insn(pc, w, "cmpw", "cmp", crf=rD >> 2, ra=rA, rb=rB)
        if xo == 32:
            return Insn(pc, w, "cmplw", "cmp", crf=rD >> 2, ra=rA, rb=rB)
        if xo == 339:
            spr = ((w >> 16) & 31) | (((w >> 11) & 31) << 5)
            return Insn(pc, w, "mfspr", "spr", rt=rD, spr=SPR.get(spr, str(spr)))
        if xo == 467:
            spr = ((w >> 16) & 31) | (((w >> 11) & 31) << 5)
            return Insn(pc, w, "mtspr", "spr", rs=rD, spr=SPR.get(spr, str(spr)))
        if xo == 19:
            return Insn(pc, w, "mfcr", "spr", rt=rD, spr="cr")
        if xo == 144:
            return Insn(pc, w, "mtcrf", "spr", rs=rD, spr="cr", crm=(w >> 12) & 0xFF)
        if xo == 824:
            return Insn(pc, w, "srawi", "arith", rc=rc, rt=rA, ra=rD, sh=rB)
        if xo in (954, 922):
            return Insn(pc, w, "extsb" if xo == 954 else "extsh", "arith", rc=rc, rt=rA, ra=rD)
        if xo == 26:
            return Insn(pc, w, "cntlzw", "arith", rc=rc, rt=rA, ra=rD)
        if xo in X_LOADS:
            nm = X_LOADS[xo]
            return Insn(pc, w, nm, "loadx", rt=rD, ra=rA, rb=rB, fp=nm.startswith("lf"))
        if xo in X_STORES:
            nm = X_STORES[xo]
            return Insn(pc, w, nm, "storex", rs=rD, ra=rA, rb=rB, fp=nm.startswith("stf"))
        if xo in (86, 54, 982, 1014, 598, 278, 246):
            nm = {86: "dcbf", 54: "dcbst", 982: "icbi", 1014: "dcbz", 598: "sync", 278: "dcbt", 246: "dcbtst"}[xo]
            return Insn(pc, w, nm, "nop", ra=rA, rb=rB)
        if xo in X_LOGIC:
            nm = X_LOGIC[xo]
            if nm == "or" and rD == rB:
                return Insn(pc, w, "mr", "arith", rc=rc, rt=rA, ra=rD)
            return Insn(pc, w, nm, "arith", rc=rc, rt=rA, ra=rD, rb=rB)  # logic: target rA, sources rS(rD), rB
        if xo9 in XO_ARITH:
            nm = XO_ARITH[xo9]
            oe = bool(w & 0x400)
            if xo9 in (104, 202, 200, 234):
                return Insn(pc, w, nm, "arith", rc=rc, rt=rD, ra=rA, oe=oe)
            return Insn(pc, w, nm, "arith", rc=rc, rt=rD, ra=rA, rb=rB, oe=oe)
        return Insn(pc, w, "op31.%d" % xo, "unknown")
    if op in (59, 63):
        xo5 = (w >> 1) & 31
        single = (op == 59)
        if xo5 in A_FP and (op == 59 or xo5 in (18, 20, 21, 22, 23, 24, 25, 26, 28, 29, 30, 31)):
            nm = A_FP[xo5] + ("s" if single else "")
            if xo5 == 25:
                return Insn(pc, w, nm, "fp", rc=rc, ft=rD, fa=rA, fc=rC, single=single)
            if xo5 in (28, 29, 30, 31, 23):
                return Insn(pc, w, nm, "fp", rc=rc, ft=rD, fa=rA, fc=rC, fb=rB, single=single)
            if xo5 in (22, 24, 26):
                return Insn(pc, w, nm, "fp", rc=rc, ft=rD, fb=rB, single=single)
            return Insn(pc, w, nm, "fp", rc=rc, ft=rD, fa=rA, fb=rB, single=single)
        if op == 63:
            xo = (w >> 1) & 0x3FF
            nm = X_FP.get(xo)
            if nm in ("fcmpu", "fcmpo"):
                return Insn(pc, w, nm, "fcmp", crf=rD >> 2, fa=rA, fb=rB)
            if nm == "mcrfs":
                return Insn(pc, w, nm, "cr", crf=rD >> 2, crfs=rA >> 2)
            if nm in ("mffs", "mtfsf", "mtfsb1", "mtfsb0"):
                return Insn(pc, w, nm, "spr", rc=rc, ft=rD, fb=rB, raw=w)
            if nm:
                return Insn(pc, w, nm, "fpm", rc=rc, ft=rD, fb=rB)
        return Insn(pc, w, "fp%d.%d" % (op, xo5), "unknown")
    if op == 4:
        xo5 = (w >> 1) & 31
        xo = (w >> 1) & 0x3FF
        ps = {18: "ps_div", 20: "ps_sub", 21: "ps_add", 25: "ps_mul", 28: "ps_msub", 29: "ps_madd", 30: "ps_nmsub",
              31: "ps_nmadd", 10: "ps_sum0", 11: "ps_sum1", 12: "ps_muls0", 13: "ps_muls1", 14: "ps_madds0",
              15: "ps_madds1", 23: "ps_sel", 24: "ps_res", 26: "ps_rsqrte"}
        nm2 = {72: "ps_mr", 40: "ps_neg", 264: "ps_abs", 136: "ps_nabs", 528: "ps_merge00", 560: "ps_merge01",
               592: "ps_merge10", 624: "ps_merge11", 0: "ps_cmpu0", 32: "ps_cmpo0", 64: "ps_cmpu1", 96: "ps_cmpo1"}
        if xo in nm2:
            return Insn(pc, w, nm2[xo], "ps", ft=rD, fa=rA, fb=rB)
        if xo5 in ps:
            return Insn(pc, w, ps[xo5], "ps", ft=rD, fa=rA, fc=rC, fb=rB)
        return Insn(pc, w, "ps.%d" % xo, "unknown")
    if op == 17:
        return Insn(pc, w, "sc", "unknown")
    return Insn(pc, w, ".word", "word")


def _cond(bo, bi, target_s, lk=""):
    cond = {12: "t", 4: "f", 16: "dnz", 18: "dz"}.get(bo & 0x1E, "bo%d" % bo)
    return "bc%s %s cr%d.%s, %s" % (lk, cond, bi >> 2, "lt gt eq so".split()[bi & 3], target_s)


def fmt(i):
    """Text in the style of the lab's earlier disassembler (verify-engine-fire ppc.py), used as a decoder oracle."""
    a = i.a
    o = i.op
    rcs = "." if i.rc else ""
    if i.kind == "nop" and o == "nop":
        return "nop"
    if i.kind == "branch":
        return "%s%s 0x%08x" % (o, "a" if a["aa"] else "", a["target"])
    if i.kind == "bc":
        return _cond(a["bo"], a["bi"], "0x%08x" % a["target"], "l" if a["lk"] else "")
    if i.kind == "bclr":
        return ("blr%s" % ("l" if a["lk"] else "")) if a["bo"] == 20 else "bclr bo=%d bi=%d" % (a["bo"], a["bi"])
    if i.kind == "bcctr":
        return ("bctr%s" % ("l" if a["lk"] else "")) if a["bo"] == 20 else "bcctr bo=%d bi=%d" % (a["bo"], a["bi"])
    if i.kind in ("load", "store"):
        r = a.get("rt", a.get("rs"))
        return "%s %s%d, %d(r%d)" % (o, "f" if a["fp"] else "r", r, a["d"], a["ra"])
    if i.kind in ("loadx", "storex"):
        r = a.get("rt", a.get("rs"))
        return "%s %s%d, r%d, r%d" % (o, "f" if a["fp"] else "r", r, a["ra"], a["rb"])
    if i.kind == "cmp":
        if o == "cmpwi":
            return "cmpwi cr%d, r%d, %d" % (a["crf"], a["ra"], a["simm"])
        if o == "cmplwi":
            return "cmplwi cr%d, r%d, %d" % (a["crf"], a["ra"], a["uimm"])
        return "%s cr%d, r%d, r%d" % (o, a["crf"], a["ra"], a["rb"])
    if i.kind == "arith":
        if o == "li":
            return "li r%d, %d" % (a["rt"], a["simm"])
        if o == "lis":
            return "lis r%d, 0x%x" % (a["rt"], a["uimm"])
        if o in ("addi", "addis", "mulli", "subfic", "addic"):
            return "%s%s r%d, r%d, %d" % (o, rcs if o == "addic" else "", a["rt"], a["ra"], a["simm"]) if o != "addis" \
                else "addis r%d, r%d, 0x%x" % (a["rt"], a["ra"], a["uimm"])
        if o in ("ori", "oris", "xori", "xoris", "andi", "andis"):
            return "%s%s r%d, r%d, 0x%x" % (o, "." if o in ("andi", "andis") else "", a["rt"], a["ra"], a["uimm"])
        if o in ("rlwinm", "rlwimi"):
            return "%s%s r%d, r%d, %d, %d, %d" % (o, rcs, a["rt"], a["ra"], a["sh"], a["mb"], a["me"])
        if o == "rlwnm":
            return "rlwnm%s r%d, r%d, r%d, %d, %d" % (rcs, a["rt"], a["ra"], a["rb"], a["mb"], a["me"])
        if o == "srawi":
            return "srawi%s r%d, r%d, %d" % (rcs, a["rt"], a["ra"], a["sh"])
        if o in ("extsb", "extsh", "cntlzw", "mr", "neg", "addze", "subfze", "addme"):
            return "%s%s r%d, r%d" % (o, rcs, a["rt"], a["ra"])
        return "%s%s r%d, r%d, r%d" % (o, rcs, a["rt"], a["ra"], a["rb"])
    if i.kind == "spr":
        if o == "mfspr":
            return "mfspr r%d, %s" % (a["rt"], a["spr"])
        if o == "mtspr":
            return "mtspr %s, r%d" % (a["spr"], a["rs"])
        if o == "mfcr":
            return "mfcr r%d" % a["rt"]
        return o
    if i.kind == "fp":
        if o in ("fmul", "fmuls"):
            return "%s%s f%d, f%d, f%d" % (o, rcs, a["ft"], a["fa"], a["fc"])
        if o.startswith(("fmadd", "fmsub", "fnmadd", "fnmsub")):
            return "%s%s f%d, f%d, f%d, f%d   ; f%d = f%d*f%d %s f%d" % (o, rcs, a["ft"], a["fa"], a["fc"], a["fb"], a["ft"], a["fa"], a["fc"], "-" if "sub" in o else "+", a["fb"])
        if o.startswith("fsel"):
            return "%s%s f%d, f%d, f%d, f%d" % (o, rcs, a["ft"], a["fa"], a["fc"], a["fb"])
        if "fa" not in a:
            return "%s%s f%d, f%d, f%d" % (o, rcs, a["ft"], a["ft"], a["fb"])  # ppc.py prints rA for fsqrt/fres too
        return "%s%s f%d, f%d, f%d" % (o, rcs, a["ft"], a["fa"], a["fb"])
    if i.kind == "fcmp":
        return "%s cr%d, f%d, f%d" % (o, a["crf"], a["fa"], a["fb"])
    if i.kind == "fpm":
        return "%s%s f%d, f%d" % (o, rcs, a["ft"], a["fb"])
    if i.kind == "word":
        return ".word 0x%08x" % i.raw
    return "%s 0x%08x" % (o, i.raw)


def float_of_word(w):
    return struct.unpack(">f", struct.pack(">I", w))[0]
