# SPDX-License-Identifier: GPL-3.0-or-later
"""lifter.py -- Gecko C2 block (or any PowerPC range) -> C, by symbolic execution over a CFG. Own code (agent:ppc-lifter).

What it does, in order:
  1. reachability from the block start (branches inside the block) separates code from embedded data (a `b` over a
     table; `bl +4 ; mflr rX`, or the Slippi idiom `bl X` where X is a `blrl`, to take a table's address);
  2. basic blocks and liveness (registers read before written, per block, backward dataflow);
  3. per block, symbolic evaluation: registers hold C expressions; loads through a typed base become field paths
     (`fp->mv.co.unk_deadup.x4C`) via the header layouts; `lis/ori` constants resolve to functions and globals;
     r13/r2-relative loads to .sdata/.sdata2 symbols (float constants are read from the DOL); stores, calls and
     branches are emitted in program order, and a load whose register is used after a later store or call is
     materialized first (so the C keeps the PowerPC order of memory effects);
  4. floating point keeps the hardware precision: `lfs` is an exact widening, double ops stay double, `fadds`/
     `fsubs`/... round to f32, `fmadds` becomes fmaf (the core's exact ppc_fma.c), `stfs` rounds, `fcmpo`/`bgt`
     keep the NaN direction by writing `!(a > b)` instead of `a <= b`;
  5. calls use the callee's prototype for the argument registers (EABI: ints r3.., floats f1..) and the return
     register; a volatile register read after a call is checked in the callee's own code (does it write it? does it
     call anything?) and reported;
  6. at every exit to retail (block end or `b retail+N`) the registers the block changed are listed for the
     reviewer: the retail code after the hook may read them (NanaDeterminism sets r5/r30 for it);
  7. structuring: forward `if`/`else` regions when they nest cleanly, everything else as labels + goto (REVIEW);
  8. every place where a choice was made without proof carries a REVIEW marker; the report counts them.
"""
import re

from .ppcdec import decode, fmt, float_of_word

__all__ = ["Ctx", "lift_block", "Lifted"]

VOLATILE_GPR = ["r0"] + ["r%d" % i for i in range(3, 13)]
VOLATILE_FPR = ["f%d" % i for i in range(0, 14)]
FLOAT_TYPES = ("float", "f32", "double", "f64")
# HSD_GObj.classifier values the Gecko blocks test before dereferencing user_data -> the user_data type
# (ft/forward.h HSD_GOBJ_CLASS_FIGHTER 4, it/forward.h HSD_GOBJ_CLASS_ITEM 6, gr/forward.h HSD_GOBJ_CLASS_GROUND 13)
GOBJ_CLASS_USER = {4: "Fighter", 6: "Item", 13: "Ground"}  # HSD_GOBJ_CLASS_FIGHTER/ITEM/GROUND
USER_BY_SUBSYSTEM = {"ft": "Fighter", "it": "Item", "gr": "Ground"}
GOBJ_RETURNERS = {"Player_GetEntity": "Fighter", "Player_GetEntityAtIndex": "Fighter", "Player_GetSubEntity": "Fighter"}


def flit(v, single=True):
    """A float literal that is valid C: `0.0F`, `-120.0F`, `1.5e-05F`."""
    s = "%.9g" % v if single else "%.17g" % v
    if not any(ch in s for ch in ".en"):
        s += ".0"
    return s + ("F" if single else "")
MOTION_ENUM = {"FtMotionId": "ftCommon_MotionState", "ftCommon_MotionState": "ftCommon_MotionState"}
VEC_TYPES = {"Vec3": ("x", "y", "z"), "Vec": ("x", "y", "z"), "Vec2": ("x", "y"), "Quaternion": ("x", "y", "z", "w"),
             "IntVec2": ("x", "y"), "S32Vec2": ("x", "y")}


class Ctx:
    def __init__(self, dol, syms, layouts):
        self.dol, self.syms, self.layouts = dol, syms, layouts
        self.sda2, self.sda13 = dol.sda_bases()


class Val:
    """A C expression with a type tag. t: 'u32' 's32' 'u16' 'u8' 'bool' 'f32' 'f64' 'ptr:<T>' 'addr' 'func'
    'blob' (constant offset into the block's data) 'blobptr' (run-time pointer into it)."""
    __slots__ = ("c", "t", "const", "loads", "note", "path", "clob", "ident")

    def __init__(self, c, t="u32", const=None, loads=False, note="", path=None, clob=None, ident=False):
        self.c, self.t, self.const, self.loads, self.note, self.path, self.clob, self.ident = c, t, const, loads, note, path, clob, ident

    def __repr__(self):
        return "Val(%s:%s)" % (self.c, self.t)

    def copy(self):
        return Val(self.c, self.t, self.const, self.loads, self.note, self.path, self.clob, self.ident)

    @property
    def ptr_target(self):
        return self.t[4:] if self.t.startswith("ptr:") else None


class Lifted:
    def __init__(self):
        self.c_lines = []
        self.decls = []
        self.data_words = []
        self.reviews = []        # (offset, text)
        self.exits = []          # (offset, kind, target, where)
        self.calls = []          # (offset, addr, name)
        self.stats = dict(insns=0, lifted=0, review=0, prologue=0, data_words=0, nops=0, handoff=0)
        self.notes = []
        self.accesses = {}       # reg -> [(off, width)]
        self.derived = {}        # reg -> (base_reg, off, width)
        self.subs = []           # (offset, Lifted)
        self.handoff = []        # (offset, [(reg, value)])


def mask_of(mb, me):
    bits = range(mb, me + 1) if mb <= me else list(range(mb, 32)) + list(range(0, me + 1))
    m = 0
    for b in bits:
        m |= 0x80000000 >> b
    return m


def hexc(v):
    v &= 0xFFFFFFFF
    if v < 10:
        return "%d" % v
    if v >= 0xFFFF0000:
        return "%d" % (v - 0x100000000)
    return "0x%X" % v


def ctype_tag(ct):
    ct = (ct or "").replace("const ", "").replace("struct ", "").replace("union ", "").strip()
    if ct in ("float", "f32"):
        return "f32"
    if ct in ("double", "f64"):
        return "f64"
    if "*" in ct or ct.startswith("DISC_PTR"):
        m = re.match(r"^([A-Za-z_]\w*)\s*\*+$", ct) or re.match(r"^DISC_PTR\(([A-Za-z_]\w*)\)$", ct)
        return "ptr:" + m.group(1) if m else "ptr:void"
    if ct in ("u8", "u16", "u32", "s8", "s16", "s32", "bool", "int", "char", "u64", "s64"):
        return {"int": "s32", "char": "s8"}.get(ct, ct)
    if ct in VEC_TYPES:
        return "vec:" + ct
    return "s32"


def rc_cr0(v):
    return ("s", v, Val("0", "s32", 0))


def simplify_not(cond):
    """!(a == b) -> a != b for integer compares (never for floats: NaN)."""
    m = re.match(r"^!\((.+?) (==|!=|<|>|<=|>=) (.+)\)$", cond)
    if m and "FLOAT" not in cond:
        inv = {"==": "!=", "!=": "==", "<": ">=", ">": "<=", "<=": ">", ">=": "<"}
        return "%s %s %s" % (m.group(1), inv[m.group(2)], m.group(3))
    return cond


class BlockLifter:
    def __init__(self, ctx, words, base_addr, hook_ctx, name="lifted", entry=0):
        self.ctx = ctx
        self.words = list(words)
        self.hook = base_addr
        self.hook_ctx = hook_ctx or {}
        self.name = name
        self.entry = entry
        self.L = Lifted()
        self.insns = {k * 4: decode(w, k * 4) for k, w in enumerate(self.words)}
        self.n = len(self.words) * 4
        # frame slots used only as `stw rN, off(r1)` + `lwz rN, off(r1)` of one register rN >= 14: spills
        slot_regs = {}
        for i in self.insns.values():
            if i.kind in ("load", "store") and i.a["ra"] == 1 and not i.a["fp"]:
                slot_regs.setdefault(i.a["d"], set()).add(i.a.get("rs", i.a.get("rt")))
        self.saved_slots = {off: list(rs)[0] for off, rs in slot_regs.items() if len(rs) == 1 and list(rs)[0] >= 14}
        self.temps = {}
        self.frame = None
        self.locals = {}
        self.code = set()
        self.subs_offs = set()
        self.func_name = self.hook_ctx["__func__"].name if "__func__" in self.hook_ctx else ""
        self.all_defs = set()
        self.real_defs = set()
        self.gotos = set()
        self.var_types = {}
        self.var_paths = {}
        self.class_hints = {}
        self.sub_callsites = {}
        self.local_types = {}

    # ------------------------------------------------------------------ control flow discovery
    def intra_target(self, i):
        if i.kind in ("branch", "bc"):
            t = i.a["target"]
            if 0 <= t < self.n:
                return t
        return None

    def is_blrl_at(self, off):
        i = self.insns.get(off)
        return i is not None and i.kind == "bclr" and i.a["lk"] and i.a["bo"] == 20

    def discover(self, start):
        work = [start]
        seen = set()
        while work:
            pc = work.pop()
            while pc not in seen and 0 <= pc < self.n:
                seen.add(pc)
                i = self.insns[pc]
                if i.kind == "word" and i.raw == 0 and pc == self.n - 4:
                    break
                if i.kind == "branch":
                    t = self.intra_target(i)
                    if i.a["lk"]:
                        if t is not None and t != pc + 4 and not self.is_blrl_at(t):
                            self.subs_offs.add(t)  # lifted as its own function, never inlined here
                        pc += 4
                        continue
                    if t is not None:
                        pc = t
                        continue
                    break
                if i.kind == "bc":
                    t = self.intra_target(i)
                    if t is not None:
                        work.append(t)
                    if (i.a["bo"] & 0x14) == 0x14:
                        break
                    pc += 4
                    continue
                if i.kind in ("bclr", "bcctr") and not i.a["lk"]:
                    break
                pc += 4
        return seen

    def build_cfg(self, entry):
        reach = self.discover(entry)
        self.code |= reach
        leaders = {entry}
        for pc in reach:
            i = self.insns[pc]
            if i.kind in ("branch", "bc") and not (i.kind == "branch" and i.a["lk"]):
                t = self.intra_target(i)
                if t is not None:
                    leaders.add(t)
                if pc + 4 in reach:
                    leaders.add(pc + 4)
            if i.kind in ("bclr", "bcctr") and not i.a["lk"] and pc + 4 in reach:
                leaders.add(pc + 4)
        leaders = sorted(l for l in leaders if l in reach)
        blocks = []
        for k, l in enumerate(leaders):
            end = leaders[k + 1] if k + 1 < len(leaders) else self.n
            body = []
            for pc in range(l, end, 4):
                if pc not in reach:
                    continue
                body.append(pc)
                i = self.insns[pc]
                if i.kind in ("branch", "bc") and not (i.kind == "branch" and i.a["lk"]):
                    break
                if i.kind in ("bclr", "bcctr") and not i.a["lk"]:
                    break
            blocks.append(dict(start=l, pcs=body, succ=[], pred=[], cond=None, exit=None, falls_out=False))
        by_start = {b["start"]: b for b in blocks}
        for b in blocks:
            last = self.insns[b["pcs"][-1]]
            nxt = b["pcs"][-1] + 4
            if last.kind == "branch" and not last.a["lk"]:
                t = self.intra_target(last)
                b["succ"] = [t] if t is not None else []
                b["exit"] = None if t is not None else last.a["target"]
            elif last.kind == "bc" and (last.a["bo"] & 0x14) != 0x14:
                t = self.intra_target(last)
                b["succ"] = ([nxt] if nxt in by_start else []) + ([t] if t is not None else [])
                b["cond"] = t if t is not None else ("exit", last.a["target"])
                if nxt not in by_start:
                    b["falls_out"] = True
            elif last.kind == "bc":
                t = self.intra_target(last)
                b["succ"] = [t] if t is not None else []
                b["exit"] = None if t is not None else last.a["target"]
            elif last.kind in ("bclr", "bcctr") and not last.a["lk"]:
                b["succ"] = []
                b["exit"] = "indirect"
            else:
                b["succ"] = [nxt] if nxt in by_start else []
                if nxt not in by_start:
                    b["falls_out"] = True
        for b in blocks:
            for s in b["succ"]:
                by_start[s]["pred"].append(b["start"])
        return blocks, by_start

    # ------------------------------------------------------------------ liveness
    def call_target(self, pc):
        """Static target of the call at pc: `bl X`, or `bctrl` after `lis/ori rX ; mtctr rX` (backward scan)."""
        i = self.insns.get(pc)
        if i is None:
            return None
        if i.kind == "branch" and i.a["lk"]:
            return i.a["target"]
        if i.kind == "bcctr" and i.a["lk"]:
            reg = None
            for back in range(1, 6):
                j = self.insns.get(pc - 4 * back)
                if j is None:
                    break
                if j.op == "mtspr" and j.a["spr"] == "ctr":
                    reg = j.a["rs"]
                elif reg is not None and j.op == "ori" and j.a["rt"] == reg and j.a["ra"] == reg:
                    lo = j.a["uimm"]
                    jj = self.insns.get(pc - 4 * (back + 1))
                    if jj is not None and jj.op == "lis" and jj.a["rt"] == reg:
                        return ((jj.a["uimm"] << 16) | lo) & 0xFFFFFFFF
                    break
        return None

    _sub_live = {}

    def sub_live_in(self, s):
        """Registers a local subroutine at block offset s reads before writing (its parameters)."""
        key = (self.hook, tuple(self.words[:4]), s)
        if key in BlockLifter._sub_live:
            return BlockLifter._sub_live[key]
        BlockLifter._sub_live[key] = set()  # recursion guard
        sub = BlockLifter(self.ctx, self.words, self.hook, {}, name="probe", entry=s)
        try:
            blocks, _ = sub.build_cfg(s)
            li, lo, d = sub.liveness(blocks)
            res = {r for r in li[s] if re.match(r"^[rf]\d+$", r) and r not in ("r1", "r2", "r13", "r0")}
        except Exception:
            res = {"r%d" % x for x in range(3, 11)}
        BlockLifter._sub_live[key] = res
        return res

    def call_arg_regs(self, target):
        """Registers a call reads, from the callee's prototype (EABI); conservative when unknown."""
        proto = self.ctx.syms.proto_of(target) if target is not None else None
        if proto is None:
            return {"r%d" % x for x in range(3, 11)} | {"f%d" % x for x in range(1, 9)}
        r, gi, fi = set(), 3, 1
        for ptype, pname in proto.params:
            if ptype == "...":
                r |= {"r%d" % x for x in range(gi, 11)} | {"f%d" % x for x in range(fi, 9)}
                break
            if ptype.replace("const ", "") in FLOAT_TYPES:
                r.add("f%d" % fi)
                fi += 1
            else:
                r.add("r%d" % gi)
                gi += 1
        return r

    def regs_rw(self, i):
        a = i.a
        r, w = set(), set()
        k = i.kind
        # the backup/restore macros: no register effect worth tracking (r1 and the saved r20..r31 are restored)
        if i.op in ("stmw", "lmw") and a["ra"] == 1:
            return r, w
        if i.op == "stwu" and a["ra"] == 1 and a["rs"] == 1:
            return r, w
        if i.op == "addi" and a["rt"] == 1 and a["ra"] == 1:
            return r, w
        if i.op in ("stw", "lwz") and a["ra"] == 1 and a.get("rs", a.get("rt", 0)) >= 14 and self.saved_slots.get(a["d"]) == a.get("rs", a.get("rt")):
            return r, w
        if k in ("load", "loadx"):
            if a["ra"]:
                r.add("r%d" % a["ra"])
            if k == "loadx":
                r.add("r%d" % a["rb"])
            if i.op == "lmw":
                w |= {"r%d" % x for x in range(a["rt"], 32)}
            else:
                w.add(("f%d" if a["fp"] else "r%d") % a["rt"])
            if i.op.endswith("u"):
                w.add("r%d" % a["ra"])
        elif k in ("store", "storex"):
            if a["ra"]:
                r.add("r%d" % a["ra"])
            if k == "storex":
                r.add("r%d" % a["rb"])
            if i.op == "stmw":
                r |= {"r%d" % x for x in range(a["rs"], 32)}
            else:
                r.add(("f%d" if a["fp"] else "r%d") % a["rs"])
            if i.op.endswith("u"):
                w.add("r%d" % a["ra"])
        elif k == "arith":
            w.add("r%d" % a["rt"])
            if "ra" in a and a["ra"] is not None and i.op not in ("li", "lis"):
                r.add("r%d" % a["ra"])
            if "rb" in a:
                r.add("r%d" % a["rb"])
            if i.op == "rlwimi":
                r.add("r%d" % a["rt"])
            if i.rc:
                w.add("cr0")
        elif k == "cmp":
            r.add("r%d" % a["ra"])
            if "rb" in a:
                r.add("r%d" % a["rb"])
            w.add("cr%d" % a["crf"])
        elif k == "fcmp":
            r |= {"f%d" % a["fa"], "f%d" % a["fb"]}
            w.add("cr%d" % a["crf"])
        elif k == "fp":
            w.add("f%d" % a["ft"])
            for x in ("fa", "fb", "fc"):
                if x in a:
                    r.add("f%d" % a[x])
        elif k == "fpm":
            w.add("f%d" % a["ft"])
            r.add("f%d" % a["fb"])
        elif k == "spr":
            if i.op == "mfspr":
                w.add("r%d" % a["rt"])
                r.add(a["spr"])
            elif i.op == "mtspr":
                r.add("r%d" % a["rs"])
                w.add(a["spr"])
            elif i.op == "mfcr":
                w.add("r%d" % a["rt"])
        elif k == "bc":
            r.add("cr%d" % (a["bi"] >> 2))
        elif k == "bcctr":
            r.add("ctr")
        elif k == "bclr":
            r.add("lr")
        if (k == "branch" and a["lk"]) or (k == "bcctr" and a["lk"]):
            t = self.intra_target(i) if k == "branch" else None
            if k == "branch" and t is not None and (t == i.addr + 4 or self.is_blrl_at(t)):
                w.add("lr")
            else:
                w |= set(VOLATILE_GPR) | set(VOLATILE_FPR) | {"lr", "ctr", "cr0", "cr1", "cr5", "cr6", "cr7"}
                if k == "branch" and t is not None:
                    r |= self.sub_live_in(t)  # local sub: what it reads before writing
                else:
                    tgt = self.call_target(i.addr)
                    r |= self.call_arg_regs(tgt)
                    if tgt is not None:
                        w -= self.preserved_by(tgt)  # registers the callee provably leaves alone stay live across it
        return r, w

    def liveness(self, blocks, extra_out=None):
        use, defs = {}, {}
        for b in blocks:
            u, d = set(), set()
            for pc in b["pcs"]:
                i = self.insns[pc]
                r, w = self.regs_rw(i)
                u |= (r - d)
                d |= w
                if not ((i.kind == "branch" and i.a["lk"]) or (i.kind == "bcctr" and i.a["lk"])):
                    self.real_defs |= w
            use[b["start"]], defs[b["start"]] = u, d
            self.all_defs |= d
        live_in = {b["start"]: set() for b in blocks}
        live_out = {b["start"]: set() for b in blocks}
        changed = True
        while changed:
            changed = False
            for b in reversed(blocks):
                s = b["start"]
                out = set()
                for t in b["succ"]:
                    out |= live_in[t]
                if extra_out and s in extra_out:
                    out |= extra_out[s]
                inn = use[s] | (out - defs[s])
                if inn != live_in[s] or out != live_out[s]:
                    live_in[s], live_out[s] = inn, out
                    changed = True
        return live_in, live_out, defs

    # ------------------------------------------------------------------ state
    def fresh_state(self):
        st = {}
        for reg, info in self.hook_ctx.items():
            if not re.match(r"^[rf]\d+$", reg):
                continue
            if info.ctype == "const":
                st[reg] = Val(info.name, "s32", const=int(info.note) & 0xFFFFFFFF, note="retail `li` before the hook")
            elif info.ctype == "stack":
                st[reg] = Val(info.name, "addr", note=info.source)
            else:
                st[reg] = Val(info.name, ctype_tag(info.ctype), note=info.source, ident=True)
        return st

    def get(self, st, reg):
        if reg in st:
            v = st[reg]
            if v.clob:
                self.review(v.clob[0], "reads %s after the call to %s: %s" % (reg, v.clob[1], v.clob[2]))
                v.clob = None
            return v
        t = "f64" if reg[0] == "f" else "u32"
        v = Val(reg, t, note="live-in register, not typed", ident=True)
        st[reg] = v
        self.review(None, "%s is read before the block writes it and the retail context does not type it" % reg)
        return v

    def review(self, off, text):
        self.L.reviews.append((off, text))

    # ------------------------------------------------------------------ memory -> C lvalue
    def rawtype(self, width, is_fp):
        if is_fp:
            return "f32" if width == 4 else "f64"
        return {1: "u8", 2: "u16", 4: "u32", 8: "u64"}.get(width, "u32")

    last_bt = None
    last_off = None

    def field_lvalue(self, st, base_reg, off, width, is_fp, pc):
        """(c_lvalue, tag, how, ctype)"""
        self.last_bt, self.last_off = None, None
        if base_reg == 0:
            return self.abs_lvalue(off & 0xFFFFFFFF, width, is_fp, pc)
        if base_reg == 1:
            return self.stack_lvalue(off, width, is_fp, pc)
        base = self.get(st, "r%d" % base_reg)
        if base_reg in (13, 2) and base.c in ("r13", "r2"):
            sda = self.ctx.sda13 if base_reg == 13 else self.ctx.sda2
            if sda:
                return self.abs_lvalue((sda + off) & 0xFFFFFFFF, width, is_fp, pc)
        if base.const is not None and base.t in ("u32", "addr") and base.const >= 0x80000000:
            return self.abs_lvalue((base.const + off) & 0xFFFFFFFF, width, is_fp, pc)
        if base.t == "addr" and base.c.startswith("&"):
            nm = base.c[1:]
            for o, n in self.locals.items():
                if n == nm:
                    return self.stack_lvalue(o + off, width, is_fp, pc)  # `addi rX, r1, off` then `stfs f0, 4(rX)`
            for key, info in self.hook_ctx.items():
                if key.startswith("sp+") and getattr(info, "name", None) == nm:
                    return self.stack_lvalue((self.frame or 0) + int(key[3:], 16) + off, width, is_fp, pc)
        if base.t == "blob":
            boff = base.const + off
            w = self.words[boff // 4] if 0 <= boff // 4 < len(self.words) else None
            if w is not None and is_fp and width == 4:
                return (flit(float_of_word(w)), "f32", "block data +0x%X" % boff, "float")
            if w is not None:
                return (hexc(w), "u32", "block data +0x%X" % boff, "u32")
            return ("*(u32*)(lift_data + 0x%X)" % boff, "u32", "block data (dynamic)", "u32")
        if base.t == "blobptr":
            self.review(pc, "read through a run-time pointer into the block's data table")
            return ("*(%s*)(%s + %s)" % ("const float" if is_fp else "const u32", base.c, hexc(off)), "f32" if is_fp else "u32", "pointer into block data (REVIEW)", "u32")
        bt = base.ptr_target
        if bt and bt != "void":
            rows = self.ctx.layouts.best_field(bt, off, width, is_fp, self.func_name)
            if rows:
                s, path, ct, kind, fld = rows[0]
                self.last_bt, self.last_off = bt, off
                if kind.startswith("bitfield") and width == 1:
                    # the byte holds bitfields only: the mask test that follows names the bit (bitfield_name)
                    return ("%s->%s" % (base.c, path), "u8", "%s @+0x%X (a byte of bitfields)" % (bt, off), ct)
                ties = [r for r in rows[1:] if r[0] == s]
                others = [r[1] for r in rows[1:]]
                tag = ctype_tag(ct)
                if tag.startswith("vec:") and width == 4:
                    path += ".x"
                    ct = "float" if ct not in ("IntVec2", "S32Vec2") else "s32"
                    tag = ctype_tag(ct)
                if path == "user_data":
                    # the GObj's user data: typed by the class the block tested, the function that returned the
                    # GObj, or the subsystem of the hooked function
                    ut = GOBJ_CLASS_USER.get(self.class_hints.get(base.c))
                    how = "classifier %s tested in the block" % self.class_hints.get(base.c)
                    if ut is None:
                        for fn, t in GOBJ_RETURNERS.items():
                            if fn in base.c or fn in (base.note or ""):
                                ut, how = t, "returned by %s" % fn
                                break
                    if ut is None and tag.startswith("ptr:") and tag != "ptr:void":
                        ut, how = tag[4:], "the header types this GObj view's user_data"
                    if ut is None:
                        sub = self.subsystem()
                        ut = USER_BY_SUBSYSTEM.get(sub)
                        how = "the %s subsystem of %s" % (sub, self.func_name)
                    if ut in ("Fighter", "Item", "Ground"):
                        self.review(pc, "%s->user_data typed %s* (%s)" % (base.c, ut, how))
                        return ("GET_%s(%s)" % ({"Fighter": "FIGHTER", "Item": "ITEM", "Ground": "GROUND"}[ut], base.c), "ptr:" + ut, "%s @+0x%X" % (bt, off), ut + "*")
                if path == "hsd_obj" and self.subsystem() in ("ft", "it", "gr"):
                    self.review(pc, "%s->hsd_obj taken as HSD_JObj* (the %s subsystem's models are JObjs)" % (base.c, self.subsystem()))
                    return ("%s->hsd_obj" % base.c, "ptr:HSD_JObj", "%s @+0x%X" % (bt, off), "HSD_JObj*")
                if len(rows) > 1:
                    toks = self.ctx.layouts.name_tokens(self.func_name)
                    own = [r for r in rows if any(p.replace("unk_", "").lower() in toks for p in r[1].split(".") if len(p) > 2)]
                    pad_note = ""
                    if own and own[0][1] != path and ("pad" in own[0][1].lower() or "._" in own[0][1]):
                        pad_note = "; the view named like the function has only padding here (%s): Slippi reuses bytes the state does not name" % own[0][1]
                    self.review(pc, "union view chosen for +0x%X: %s%s (others: %s%s)%s" % (off, path, " (tie)" if ties else "", ", ".join(others[:6]), "..." if len(others) > 6 else "", pad_note))
                if is_fp and tag not in ("f32", "f64"):
                    self.review(pc, "float access to %s->%s typed %s" % (base.c, path, ct))
                if not is_fp and tag in ("f32", "f64"):
                    tag = "fword"
                return ("%s->%s" % (base.c, path), tag, "%s @+0x%X" % (bt, off), ct)
            self.review(pc, "no field of %s at GameCube offset 0x%X (width %d): raw access" % (bt, off, width))
            return ("M2C_FIELD(%s, %s*, 0x%X)" % (base.c, self.rawtype(width, is_fp), off), self.rawtype(width, is_fp), "unresolved", None)
        self.review(pc, "base register %s has no type: raw access at +0x%X" % (base.c, off))
        return ("M2C_FIELD(%s, %s*, 0x%X)" % (base.c, self.rawtype(width, is_fp), off), self.rawtype(width, is_fp), "untyped base", None)

    def subsystem(self):
        f = self.hook_ctx.get("__func__")
        name = f.name if f else ""
        proto = self.ctx.syms.name_protos.get(name)
        fpath = (proto.file if proto else "") or ""
        m = re.search(r"src/melee/(\w\w)/", fpath)
        if m:
            return m.group(1)
        for pfx, sub in (("ft", "ft"), ("Fighter", "ft"), ("it", "it"), ("Item", "it"), ("gr", "gr"), ("Stage", "gr")):
            if name.startswith(pfx):
                return sub
        return None

    def abs_lvalue(self, addr, width, is_fp, pc):
        s = self.ctx.syms
        d = s.data_at(addr)
        if d:
            name, start, off, e = d
            gt = s.global_type(start)
            if e["section"] == ".sdata2" and e.get("data") in ("float", "double") and off == 0:
                v = self.ctx.dol.f32(addr) if e["data"] == "float" else self.ctx.dol.f64(addr)
                return (flit(v, e["data"] == "float"), "f32" if e["data"] == "float" else "f64", "constant %s @%08X" % (name, addr), "float")
            if name.startswith("."):
                self.review(pc, "unnamed static %s (%08X): the port reaches it through an accessor" % (name, start))
                name = "M2C_UNNAMED_%08X" % start
            elif e.get("scope") == "local":
                self.review(pc, "global %s (%08X) is file-local (static) in the decomp: reach it through the port's accessor" % (name, start))
            if off == 0 and gt and "*" not in gt:
                return (name, ctype_tag(gt), "global %s (%s)" % (name, gt), gt)
            if off == 0 and gt:
                return (name, ctype_tag(gt), "global %s (%s)" % (name, gt), gt)
            if off == 0:
                return (name, self.rawtype(width, is_fp), "global %s (no header type: REVIEW)" % name, None)
            if gt and "*" not in gt:
                rows = self.ctx.layouts.best_field(gt, off, width, is_fp, self.func_name)
                if rows:
                    return ("%s.%s" % (name, rows[0][1]), ctype_tag(rows[0][2]), "global %s.%s" % (name, rows[0][1]), rows[0][2])
            self.review(pc, "global %s + 0x%X (%08X): no field name" % (name, off, addr))
            return ("M2C_FIELD(&%s, %s*, 0x%X)" % (name, self.rawtype(width, is_fp), off), self.rawtype(width, is_fp), "global+off", None)
        self.review(pc, "absolute address %08X not in symbols.txt" % addr)
        return ("*(%s*)0x%08X" % (self.rawtype(width, is_fp), addr), self.rawtype(width, is_fp), "absolute", None)

    def stack_lvalue(self, off, width, is_fp, pc):
        if self.frame is not None and off < self.frame:
            for base, (tname, nm) in self.local_types.items():
                sz = self.ctx.layouts.size_of(tname) or 0
                if base <= off < base + sz:
                    rows = self.ctx.layouts.best_field(tname, off - base, width, is_fp, self.func_name)
                    if rows:
                        tg = ctype_tag(rows[0][2])
                        return ("%s.%s" % (nm, rows[0][1]), tg if is_fp or tg not in ("f32", "f64") else "fword", "block local %s" % tname, rows[0][2])
            name = self.locals.setdefault(off, "loc_%X" % off)
            return (name, self.rawtype(width, is_fp), "block local", None)
        roff = off - (self.frame or 0)
        info = self.hook_ctx.get("sp+0x%X" % roff)
        if info is None:
            # inside a typed retail local (a Vec3 passed as &vec): component
            for key, inf in self.hook_ctx.items():
                if key.startswith("sp+") and inf.ctype not in ("stack-local", "", None) and inf.ctype in self.ctx.layouts.structs | self.ctx.layouts.alias.keys():
                    base = int(key[3:], 16)
                    sz = self.ctx.layouts.size_of(inf.ctype) or 0
                    if base <= roff < base + sz:
                        rows = self.ctx.layouts.best_field(inf.ctype, roff - base, width, is_fp, self.func_name)
                        if rows:
                            tg = ctype_tag(rows[0][2])
                            return ("%s.%s" % (inf.name, rows[0][1]), tg if is_fp or tg not in ("f32", "f64") else "fword", "retail local %s (%s)" % (inf.name, inf.ctype), rows[0][2])
        if info:
            if info.ctype not in ("stack-local", "", None) and info.ctype in self.ctx.layouts.structs | self.ctx.layouts.alias.keys():
                rows = self.ctx.layouts.best_field(info.ctype, 0, width, is_fp, self.func_name)
                if rows:
                    tg = ctype_tag(rows[0][2])
                    return ("%s.%s" % (info.name, rows[0][1]), tg if is_fp or tg not in ("f32", "f64") else "fword", "retail local %s (%s)" % (info.name, info.ctype), rows[0][2])
            return (info.name, self.rawtype(width, is_fp), "retail stack slot sp+0x%X = %s" % (roff, info.note), None)
        self.review(pc, "retail stack slot sp+0x%X: name it from the containing function's C" % roff)
        return ("sp_%X" % roff, self.rawtype(width, is_fp), "retail stack slot", None)

    # ------------------------------------------------------------------ expressions
    def enum_const(self, l, r):
        if r.const is None or not l.path:
            return r.c
        ct = (l.path[1] or "").replace("const ", "")
        et = MOTION_ENUM.get(ct) or (ct if ct in self.ctx.layouts.enums else None)
        if et:
            v = r.const if r.const < 0x80000000 else r.const - 0x100000000
            n = self.ctx.layouts.enum_name(et, v)
            if n:
                return n
        return r.c

    def render_cmp(self, cr, bo, bi):
        kind, l, r = cr
        bit = bi & 3
        want_true = (bo & 0x1E) == 12
        if kind == "f":
            op = {0: "<", 1: ">", 2: "=="}.get(bit, "?")
            e = "%s %s %s" % (l.c, op, r.c)
            # never rewritten as <= / >= : with a NaN `!(a > b)` is true and `a <= b` is false (fcmpo + bgt)
            return e if want_true else "!(%s)" % e
        lc = l.c
        rc = self.enum_const(l, r)
        if r.const == 0 and l.c.startswith("(("):
            m = re.match(r"^\(\([^()]*\*\) (\w+)\)$", l.c)
            if m:
                lc = m.group(1)
        if kind == "u" and r.const is None:
            lc, rc = "(u32) %s" % lc, "(u32) %s" % rc
        elif kind == "u" and l.t in ("s32", "u32") and not l.path:
            lc = "(u32) %s" % lc
        ops = {2: ("==", "!="), 0: ("<", ">="), 1: (">", "<=")}
        if bit in ops:
            return "%s %s %s" % (lc, ops[bit][0] if want_true else ops[bit][1], rc)
        return "cr_so%s" % ("" if want_true else " == 0")

    def fp_bin(self, op, a, b, single, pc):
        da, db = a.t == "f64", b.t == "f64"
        if single:
            if da or db:
                self.review(pc, "%s on a double-valued register: the result is rounded with (f32)" % op)
                return Val("(f32) (%s %s %s)" % (a.c, op, b.c), "f32", loads=a.loads or b.loads)
            return Val("(%s %s %s)" % (a.c, op, b.c), "f32", loads=a.loads or b.loads)
        pa = a.c if da else "(double) %s" % a.c
        pb = b.c if db else "(double) %s" % b.c
        return Val("(%s %s %s)" % (pa, op, pb), "f64", loads=a.loads or b.loads)

    # ------------------------------------------------------------------ emission helpers
    def temp_name(self, v):
        m = re.match(r"^GET_(FIGHTER|ITEM|GROUND)\(", v.c)
        base = {"FIGHTER": "fp", "ITEM": "ip", "GROUND": "gp"}[m.group(1)] if m else v.c.split("->")[-1].split(".")[-1]
        base = re.sub(r"[^A-Za-z0-9_]", "", base)[:24] or "t"
        if v.c == base or v.ident:
            base = "v_" + base
        name = base
        k = 0
        while name in self.temps or name in self.var_types or any(getattr(i, "name", None) == name for i in self.hook_ctx.values()):
            k += 1
            name = "%s_%d" % (base, k)
        return name

    def decl_type(self, v):
        if v.t == "f32":
            return "f32"
        if v.t == "f64":
            return "double"
        if v.t.startswith("ptr:"):
            return v.t[4:] + "*"
        if v.t in ("addr", "blobptr", "func"):
            return "void*"
        return {"u32": "u32", "s32": "s32", "u16": "u16", "s16": "s16", "u8": "u8", "s8": "s8", "bool": "bool", "fword": "u32"}.get(v.t, "u32")

    def materialize(self, st, lines, reg, why):
        v = st[reg]
        if not v.loads or v.const is not None:
            return
        name = self.temp_name(v)
        self.temps[name] = self.decl_type(v)
        lines.append("%s = %s; /* kept before %s */" % (name, v.c, why))
        st[reg] = Val(name, v.t, path=v.path, note=v.note)

    def flush_loads(self, st, lines, future_reads, why):
        for reg in list(st):
            if reg in future_reads and isinstance(st[reg], Val) and st[reg].loads and st[reg].const is None:
                self.materialize(st, lines, reg, why)

    def future_reads(self, pcs, k):
        read, written = set(), set()
        for pc in pcs[k:]:
            r, w = self.regs_rw(self.insns[pc])
            read |= (r - written)
            written |= w
        return read

    _preserved_cache = {}

    def preserved_by(self, addr):
        """Volatile registers a callee provably leaves alone: it has no calls (bl/bctrl) and never writes them.
        (A `bl` inside makes everything unproven: conservative.) Cached per callee."""
        if addr in self._preserved_cache:
            return self._preserved_cache[addr]
        fa = self.ctx.syms.func_at(addr)
        res = set()
        if fa and fa[2] and fa[3] == 0:
            name, start, size, _, _ = fa
            written, calls = set(), False
            for i in self.ctx.dol.disasm(start, end=start + size):
                if i.kind in ("branch", "bcctr") and i.a.get("lk"):
                    calls = True
                    break
                r, w = self.regs_rw(i)
                written |= w
            if not calls:
                res = {r for r in VOLATILE_GPR + VOLATILE_FPR if r not in written}
        self._preserved_cache[addr] = res
        return res

    def callee_check(self, addr, reg):
        fa = self.ctx.syms.func_at(addr)
        if not fa or not fa[2]:
            return "callee size unknown: assume clobbered"
        name, start, size, _, _ = fa
        if reg in self.preserved_by(addr):
            return "%s (%d instructions, no calls) never writes %s: the value survives the call" % (name, size // 4, reg)
        calls = any(i.kind in ("branch", "bcctr") and i.a.get("lk") for i in self.ctx.dol.disasm(start, end=start + size))
        if calls:
            return "%s calls other functions: %s unproven" % (name, reg)
        return "%s writes %s: the value is the callee's" % (name, reg)

    def do_call(self, st, lines, target, pc, pcs, k):
        s = self.ctx.syms
        name = s.name(target) or ("fn_%08X" % target)
        proto = s.proto_of(target)
        self.L.calls.append((pc, target, name))
        args = []
        if proto:
            gi, fi = 3, 1
            for ptype, pname in proto.params:
                if ptype == "...":
                    args.append("/* varargs: REVIEW */")
                    self.review(pc, "variadic callee %s: extra arguments not recovered" % name)
                    break
                base_t = ptype.replace("const ", "")
                if base_t in FLOAT_TYPES:
                    v = self.get(st, "f%d" % fi)
                    fi += 1
                    args.append(("(f32) %s" % v.c) if base_t in ("float", "f32") and v.t == "f64" else v.c)
                else:
                    v = self.get(st, "r%d" % gi)
                    gi += 1
                    pt = re.match(r"^(?:const\s+)?([A-Za-z_]\w*)\s*\*$", base_t)
                    if v.t == "addr" and v.note == "block local" and pt and self.ctx.layouts.canon(pt.group(1)) in self.ctx.layouts.structs:
                        off = [o for o, n in self.locals.items() if "&" + n == v.c]
                        if off and off[0] not in self.local_types:
                            self.local_types[off[0]] = (self.ctx.layouts.canon(pt.group(1)), pname or pt.group(1).lower())
                            self.locals[off[0]] = pname or pt.group(1).lower()
                            v = Val("&" + self.locals[off[0]], "addr", note="block local")
                    et = MOTION_ENUM.get(base_t) or (base_t if base_t in self.ctx.layouts.enums else None)
                    if "*" in base_t and v.const == 0:
                        args.append("NULL")
                    elif v.const is not None and et:
                        n = self.ctx.layouts.enum_name(et, v.const if v.const < 0x80000000 else v.const - 0x100000000)
                        args.append(n or v.c)
                    else:
                        args.append(v.c)
            ret = proto.ret.replace("static ", "").replace("inline ", "").strip()
        else:
            self.review(pc, "callee %s has no prototype in the headers: arguments guessed from r3.. written in this block" % name)
            for gi in range(3, 11):
                v = st.get("r%d" % gi)
                if v is None or v.note.startswith("live-in") or v.note == "after call":
                    break
                args.append(v.c)
            ret = "u32"
        call = "%s(%s)" % (name, ", ".join(args))
        preserved = self.preserved_by(target)
        keep = (self.future_reads(pcs, k + 1) | self.live_out_now) - ((set(VOLATILE_GPR) | set(VOLATILE_FPR)) - preserved)
        self.flush_loads(st, lines, keep, "the call to %s" % name)
        if ret == "void":
            lines.append(call + ";")
        else:
            # the call is a statement whether or not its result is used (a lost call would lose its side effects)
            rv = Val(call, ("f32" if ret in ("float", "f32") else "f64") if ret in FLOAT_TYPES else ctype_tag(ret), loads=True)
            reads_later = ("f1" if ret in FLOAT_TYPES else "r3") in (self.future_reads(pcs, k + 1) | self.live_out_now)
            if reads_later:
                tmp = self.temp_name(Val("ret_" + name, rv.t))
                self.temps[tmp] = ret if ("*" in ret or ret in self.ctx.layouts.alias or ret in self.ctx.layouts.structs or ret.endswith("Ptr")) else self.decl_type(rv)
                lines.append("%s = %s;" % (tmp, call))
                rv = Val(tmp, rv.t, note="returned by %s" % name)
            else:
                lines.append("(void) %s;" % call)
                rv = Val("r3" if ret not in FLOAT_TYPES else "f1", rv.t, note="unused return value", ident=True)
            if ret in FLOAT_TYPES:
                st["f1"] = rv
            else:
                st["r3"] = rv
        for r in VOLATILE_GPR + VOLATILE_FPR:
            if (r == "r3" and ret != "void" and ret not in FLOAT_TYPES) or (r == "f1" and ret in FLOAT_TYPES):
                continue
            if r in preserved and r in st:
                if r in keep:
                    self.review(pc, "%s is used after the call to %s: %s" % (r, name, self.callee_check(target, r)))
                continue  # proven preserved: the value stays
            st[r] = Val(r, "f64" if r[0] == "f" else "u32", note="after call", ident=True, clob=(pc, name, self.callee_check(target, r)))
        st.pop("ctr", None)
        for cr in ("cr0", "cr1", "cr5", "cr6", "cr7"):
            st.pop(cr, None)

    def exit_to(self, st, lines, target, pc):
        fa = self.ctx.syms.func_at(target)
        where = "%s+0x%X" % (fa[0], fa[3]) if fa else "%08X" % target
        ri = self.ctx.dol.insn(target)
        self.L.exits.append((pc, "branch", target, where))
        self.handoff_comment(st, lines, pc)
        lines.append("goto retail_%08X; /* continue in retail at %s: `%s` */" % (target, where, fmt(ri) if ri else "?"))

    def handoff_comment(self, st, lines, pc):
        """Registers this block leaves changed for the retail code that follows."""
        changed = []
        for reg in sorted(st, key=lambda x: (x[0], int(x[1:]) if x[1:].isdigit() else 99)):
            if not re.match(r"^[rf]\d+$", reg):
                continue
            v = st[reg]
            if v.c == reg or v.note == "after call" or v.note.startswith("live-in"):
                continue
            if reg in self.hook_ctx and self.hook_ctx[reg].name == v.c:
                continue
            if reg in ("r12", "r0") and v.const is not None and v.const >= 0x80000000:
                continue  # the branch address
            if v.c == "lr" or v.t == "func":
                continue
            if reg in self.written_here:
                changed.append((reg, v.c))
        if changed:
            self.L.handoff.append((pc, changed))
            self.L.stats["handoff"] += len(changed)
            lines.append("/* REVIEW: the block leaves for retail: %s */" % "; ".join("%s = %s" % x for x in changed))

    # ------------------------------------------------------------------ one instruction
    def step(self, st, lines, pc, pcs, k):
        i = self.insns[pc]
        a = i.a
        S = self.L.stats
        S["insns"] += 1
        kind, op = i.kind, i.op
        R = lambda n: self.get(st, "r%d" % n)
        F = lambda n: self.get(st, "f%d" % n)

        def setr(n, v):
            st["r%d" % n] = v
            self.written_here.add("r%d" % n)

        def setf(n, v):
            st["f%d" % n] = v
            self.written_here.add("f%d" % n)

        if kind in ("nop", "word"):
            S["nops"] += 1
            return
        # prologue / epilogue of the Slippi backup/restore macros
        if op == "mfspr" and a["spr"] == "lr":
            lr = st.get("lr")
            if lr is not None and lr.t == "blob":
                setr(a["rt"], lr.copy())
                S["lifted"] += 1
                return
            setr(a["rt"], Val("lr", "u32", note="link register"))
            S["prologue"] += 1
            return
        if op == "mtspr" and a["spr"] == "lr":
            S["prologue"] += 1
            return
        if op == "stwu" and a["ra"] == 1 and a["rs"] == 1:
            self.frame = -a["d"]
            S["prologue"] += 1
            return
        if op == "addi" and a["rt"] == 1 and a["ra"] == 1 and self.frame is not None and a["simm"] == self.frame:
            self.frame = None
            S["prologue"] += 1
            return
        if op in ("stmw", "lmw") and a["ra"] == 1:
            S["prologue"] += 1
            return
        if op in ("stw", "lwz") and a["ra"] == 1 and self.frame is not None and a["d"] < self.frame and a.get("rs", a.get("rt", 0)) >= 14 and self.saved_slots.get(a["d"]) == a.get("rs", a.get("rt")):
            S["prologue"] += 1  # a callee-saved register parked in the frame and restored before blr
            return
        if op == "stw" and a["ra"] == 1 and a["rs"] == 0 and st.get("r0") is not None and st["r0"].c == "lr":
            S["prologue"] += 1
            return
        if op == "lwz" and a["ra"] == 1 and a["rt"] == 0 and self.frame is not None and a["d"] == self.frame + 4:
            setr(0, Val("lr", "u32", note="link register"))
            S["prologue"] += 1
            return
        if op == "mtspr" and a["spr"] == "ctr":
            st["ctr"] = R(a["rs"])
            S["lifted"] += 1
            return
        if op == "mfspr" and a["spr"] == "ctr":
            setr(a["rt"], st.get("ctr", Val("ctr")))
            S["lifted"] += 1
            return
        # constants
        if op == "li":
            setr(a["rt"], Val(hexc(a["simm"]), "s32", const=a["simm"] & 0xFFFFFFFF))
            S["lifted"] += 1
            return
        if op == "lis":
            setr(a["rt"], Val(hexc(a["uimm"] << 16), "u32", const=(a["uimm"] << 16) & 0xFFFFFFFF))
            S["lifted"] += 1
            return
        if op in ("ori", "oris", "addi", "addis", "xori", "xoris", "andi", "andis", "subfic", "mulli", "addic"):
            src = R(a["ra"]) if a["ra"] != 0 or op not in ("addi", "addis") else Val("0", "s32", 0)
            imm = a.get("simm", a.get("uimm"))
            if op in ("oris", "xoris", "andis"):
                imm = (imm & 0xFFFF) << 16
            if op == "addis":
                imm = a["simm"] << 16
            if src.const is not None and op in ("ori", "oris", "addi", "addis", "xori", "xoris"):
                v = {"ori": src.const | imm, "oris": src.const | imm, "addi": src.const + imm, "addis": src.const + imm,
                     "xori": src.const ^ imm, "xoris": src.const ^ imm}[op] & 0xFFFFFFFF
                nv = Val(hexc(v), "u32", const=v)
                self.name_constant(nv, v)
                setr(a["rt"], nv)
                S["lifted"] += 1
                return
            if op == "addi" and a["ra"] == 1:
                if self.frame is not None and imm < self.frame:
                    name = self.locals.setdefault(imm, "loc_%X" % imm)
                    setr(a["rt"], Val("&%s" % name, "addr", note="block local"))
                else:
                    roff = imm - (self.frame or 0)
                    info = self.hook_ctx.get("sp+0x%X" % roff)
                    if info:
                        setr(a["rt"], Val("&%s" % info.name, "addr", note="retail local"))
                    else:
                        self.review(pc, "address of retail stack slot sp+0x%X" % roff)
                        setr(a["rt"], Val("&sp_%X" % roff, "addr"))
                S["lifted"] += 1
                return
            if src.t == "blob" and op == "addi":
                setr(a["rt"], Val("(lift_data + 0x%X)" % (src.const + imm), "blob", const=src.const + imm))
                S["lifted"] += 1
                return
            if src.t == "blobptr" and op == "addi":
                setr(a["rt"], Val("(%s + %s)" % (src.c, hexc(imm)), "blobptr", loads=src.loads))
                S["lifted"] += 1
                return
            cop = {"ori": "|", "oris": "|", "addi": "+", "addis": "+", "xori": "^", "xoris": "^", "andi": "&", "andis": "&", "mulli": "*", "addic": "+"}
            if op == "subfic":
                v = Val("(%s - %s)" % (hexc(imm), src.c), "s32", loads=src.loads)
            elif src.ptr_target and op == "addi":
                rows = self.ctx.layouts.best_field(src.ptr_target, imm, 4, False, self.func_name)
                if rows:
                    v = Val("&%s->%s" % (src.c, rows[0][1]), "addr", loads=src.loads, note="address of a field")
                    self.review(pc, "address of %s->%s taken (+0x%X)" % (src.c, rows[0][1], imm))
                else:
                    v = Val("((u8*) %s + %s)" % (src.c, hexc(imm)), "u32", loads=src.loads)
                    self.review(pc, "pointer arithmetic on %s (+0x%X): no field there" % (src.c, imm))
            else:
                v = Val("(%s %s %s)" % (src.c, cop[op], hexc(imm)), src.t if src.t in ("s32", "u32") else "u32", loads=src.loads)
            setr(a["rt"], v)
            if i.rc:
                st["cr0"] = rc_cr0(v)
            S["lifted"] += 1
            return
        if kind == "arith":
            rt = a["rt"]
            if op == "mr":
                v = R(a["ra"]).copy()
                setr(rt, v)
                if i.rc:
                    st["cr0"] = rc_cr0(v)
                S["lifted"] += 1
                return
            if op in ("rlwinm", "rlwimi"):
                src = R(a["ra"])
                sh, mb, me = a["sh"], a["mb"], a["me"]
                m = mask_of(mb, me)
                if op == "rlwimi":
                    old = R(rt)
                    v = Val("((%s & ~0x%X) | (((%s << %d) | (%s >> %d)) & 0x%X))" % (old.c, m, src.c, sh, src.c, 32 - sh, m), "u32", loads=src.loads or old.loads)
                elif sh == 0:
                    bf = self.bitfield_name(src, m)
                    v = Val(bf if bf else "(%s & 0x%X)" % (src.c, m), "u32", loads=src.loads)
                elif mb == 0 and me == 31 - sh:
                    v = Val("(%s << %d)" % (src.c, sh), "u32", loads=src.loads)
                elif me == 31 and mb == 32 - sh:
                    v = Val("(%s >> %d)" % (src.c, 32 - sh), "u32", loads=src.loads)
                elif m < (1 << sh):
                    bf = None
                    if src.path and (m & (m + 1)) == 0 and 32 - sh < 8:
                        wbits = m.bit_length()
                        bf = self.bitfield_name(src, ((1 << wbits) - 1) << (32 - sh))  # MSB-first bits [8-s-w, 8-s)
                    v = Val(bf if bf else "((%s >> %d) & 0x%X)" % (src.c, 32 - sh, m), "u32", loads=src.loads)  # only rotated-in bits
                elif (m & ((1 << sh) - 1)) == 0:
                    v = Val("((%s << %d) & 0x%X)" % (src.c, sh, m), "u32", loads=src.loads)
                else:
                    v = Val("(((%s << %d) | (%s >> %d)) & 0x%X)" % (src.c, sh, src.c, 32 - sh, m), "u32", loads=src.loads)
                    self.review(pc, "rlwinm rotate by %d with mask 0x%X mixes both halves: `(hi << %d) | lo` form" % (sh, m, sh))
                setr(rt, v)
                if i.rc:
                    st["cr0"] = rc_cr0(v)
                S["lifted"] += 1
                return
            if op in ("extsb", "extsh", "neg", "srawi", "cntlzw", "addze", "subfze", "addme"):
                src = R(a["ra"])
                if op in ("extsb", "extsh"):
                    v = Val("(s32) (%s) %s" % ("s8" if op == "extsb" else "s16", src.c), "s32", loads=src.loads)
                elif op == "neg":
                    v = Val("(-%s)" % src.c, "s32", loads=src.loads)
                elif op == "srawi":
                    v = Val("((s32) %s >> %d)" % (src.c, a["sh"]), "s32", loads=src.loads)
                else:
                    v = Val("%s(%s)" % ({"cntlzw": "__builtin_clz", "addze": "M2C_CARRY + ", "subfze": "M2C_CARRY - 1 + ", "addme": "M2C_CARRY - 1 + "}[op], src.c), "u32", loads=src.loads)
                    self.review(pc, "%s: carry semantics approximated" % op)
                setr(rt, v)
                if i.rc:
                    st["cr0"] = rc_cr0(v)
                S["lifted"] += 1
                return
            x, y = R(a["ra"]), R(a["rb"])
            lo = x.loads or y.loads
            cop = {"add": "+", "mullw": "*", "divw": "/", "and": "&", "or": "|", "xor": "^", "andc": "&~", "slw": "<<", "srw": ">>", "orc": "|~", "addc": "+", "adde": "+"}
            if op == "subf":
                v = Val("(%s - %s)" % (y.c, x.c), "s32", loads=lo)
            elif op == "nor":
                v = Val("(~(%s | %s))" % (x.c, y.c), "u32", loads=lo)
            elif op in ("mulhw", "mulhwu"):
                v = Val("(u32) (((%s) (%s) * (%s)) >> 32)" % ("s64" if op == "mulhw" else "u64", x.c, y.c), "u32", loads=lo)
            elif op in ("nand", "eqv"):
                v = Val("(~(%s %s %s))" % (x.c, "&" if op == "nand" else "^", y.c), "u32", loads=lo)
            elif op in ("subfc", "subfe"):
                v = Val("(%s - %s)" % (y.c, x.c), "s32", loads=lo)
                self.review(pc, "%s: carry ignored" % op)
            elif op == "divwu":
                v = Val("((u32) %s / (u32) %s)" % (x.c, y.c), "u32", loads=lo)
            elif op == "sraw":
                v = Val("((s32) %s >> %s)" % (x.c, y.c), "s32", loads=lo)
            elif op in cop:
                if op == "add" and (x.t == "blob" or y.t == "blob"):
                    p, q = (x, y) if x.t == "blob" else (y, x)
                    v = Val("(lift_data + 0x%X + %s)" % (p.const, q.c), "blobptr", loads=q.loads)
                elif op == "add" and (x.t == "blobptr" or y.t == "blobptr"):
                    p, q = (x, y) if x.t == "blobptr" else (y, x)
                    v = Val("(%s + %s)" % (p.c, q.c), "blobptr", loads=lo)
                elif op == "add" and (x.ptr_target or y.ptr_target or x.t == "addr" or y.t == "addr"):
                    p, q = (x, y) if (x.ptr_target or x.t == "addr") else (y, x)
                    v = Val("((u8*) %s + %s)" % (p.c, q.c), "addr", loads=lo)
                    self.review(pc, "pointer plus register: an indexed field? (%s + %s)" % (p.c, q.c))
                else:
                    t = "s32" if op in ("add", "mullw", "divw") and (x.t == "s32" or y.t == "s32") else "u32"
                    v = Val("(%s %s %s)" % (x.c, cop[op], y.c), t, loads=lo)
                if op in ("addc", "adde"):
                    self.review(pc, "%s: carry ignored" % op)
            else:
                self.review(pc, "unhandled arithmetic %s" % op)
                v = Val("M2C_ERROR(%s)" % fmt(i), "u32")
            setr(rt, v)
            if i.rc:
                st["cr0"] = rc_cr0(v)
            S["lifted"] += 1
            return
        if kind == "cmp":
            x = R(a["ra"])
            if op == "cmpwi" and x.path and x.path[0].endswith("->classifier"):
                self.class_hints[x.path[0][:-len("->classifier")]] = a["simm"]
            if op == "cmpwi":
                st["cr%d" % a["crf"]] = ("s", x, Val(hexc(a["simm"]), "s32", a["simm"] & 0xFFFFFFFF))
            elif op == "cmplwi":
                st["cr%d" % a["crf"]] = ("u", x, Val(hexc(a["uimm"]), "u32", a["uimm"]))
            else:
                st["cr%d" % a["crf"]] = ("s" if op == "cmpw" else "u", x, R(a["rb"]))
            S["lifted"] += 1
            return
        if kind == "fcmp":
            st["cr%d" % a["crf"]] = ("f", F(a["fa"]), F(a["fb"]))
            if op == "fcmpu":
                self.review(pc, "fcmpu (unordered compare)")
            S["lifted"] += 1
            return
        if kind in ("load", "loadx"):
            is_fp = a["fp"]
            rt = a["rt"]
            ct = None
            if kind == "load":
                base, off = a["ra"], a["d"]
                self.note_access(base, off, i.width, rt, is_fp, st)
                lv, tag, how, ct = self.field_lvalue(st, base, off, i.width, is_fp, pc)
            else:
                x, y = R(a["ra"]), R(a["rb"])
                if x.t in ("blob", "blobptr") or y.t in ("blob", "blobptr"):
                    p, q = (x, y) if x.t in ("blob", "blobptr") else (y, x)
                    base_c = ("(lift_data + 0x%X)" % p.const) if p.t == "blob" else p.c
                    lv, tag, how = ("*(%s*)(%s + %s)" % ("const float" if is_fp else "const u32", base_c, q.c), "f32" if is_fp else "u32", "indexed block data (REVIEW)")
                    self.review(pc, "indexed read of the block's data table")
                elif x.ptr_target or y.ptr_target:
                    p, q = (x, y) if x.ptr_target else (y, x)
                    lv, tag, how = ("M2C_FIELD(%s, %s*, %s)" % (p.c, self.rawtype(i.width, is_fp), q.c), self.rawtype(i.width, is_fp), "indexed field (REVIEW)")
                    self.review(pc, "indexed access %s[%s]: name the array" % (p.c, q.c))
                elif x.t == "addr" or y.t == "addr":
                    p, q = (x, y) if x.t == "addr" else (y, x)
                    lv, tag, how = ("((%s*) %s)[%s]" % (self.rawtype(i.width, is_fp), p.c, q.c if i.width == 1 else "(%s) / %d" % (q.c, i.width)), self.rawtype(i.width, is_fp), "indexed local/global")
                    self.review(pc, "indexed access through %s: name the array" % p.c)
                elif x.const is not None and x.const >= 0x80000000:
                    lv, tag, how = ("((%s*) %s)[%s]" % (self.rawtype(i.width, is_fp), self.sym_or_hex(x.const), "(%s) / %d" % (y.c, i.width) if i.width > 1 else y.c), self.rawtype(i.width, is_fp), "indexed global")
                    self.review(pc, "indexed global table at %08X" % x.const)
                else:
                    lv, tag, how = ("M2C_FIELD(%s, %s*, %s)" % (x.c, self.rawtype(i.width, is_fp), y.c), self.rawtype(i.width, is_fp), "indexed (REVIEW)")
                    self.review(pc, "indexed access with untyped base")
            if is_fp:
                v = Val(lv, "f32" if i.width == 4 else "f64", loads=not how.startswith(("constant", "block data +")), note=how)
                if not v.loads:
                    v.const = 0  # a literal: never materialized, never a hand-off worth naming
                setf(rt, v)
            else:
                if tag in ("f32", "f64", "fword"):
                    tag = "u32"
                if op in ("lha", "lhax") and tag != "s16":
                    v = Val("(s32) (s16) %s" % lv, "s32", loads=True, note=how)
                else:
                    v = Val(lv, tag, loads=True, note=how)
                if "->" in lv or ct:
                    v.path = (lv, ct, self.last_bt, self.last_off)
                setr(rt, v)
                if op.endswith("u") and kind == "load":
                    setr(a["ra"], Val("((u8*) %s + %s)" % (R(a["ra"]).c, hexc(a["d"])), "u32"))
            if lv.startswith(("M2C_FIELD", "sp_", "*(")):
                S["review"] += 1
            else:
                S["lifted"] += 1
            if not is_fp and kind == "load" and "rt" in a:
                st["r%d" % rt].note = (st["r%d" % rt].note or "") + ""
            return
        if kind in ("store", "storex"):
            is_fp = a["fp"]
            src = F(a["rs"]) if is_fp else R(a["rs"])
            ct = None
            if kind == "store":
                base, off = a["ra"], a["d"]
                self.note_access(base, off, i.width, None, is_fp, st)
                lv, tag, how, ct = self.field_lvalue(st, base, off, i.width, is_fp, pc)
            else:
                x, y = R(a["ra"]), R(a["rb"])
                if x.ptr_target or y.ptr_target:
                    p, q = (x, y) if x.ptr_target else (y, x)
                    lv, tag, how = ("M2C_FIELD(%s, %s*, %s)" % (p.c, self.rawtype(i.width, is_fp), q.c), self.rawtype(i.width, is_fp), "indexed field (REVIEW)")
                elif x.t == "addr" or y.t == "addr":
                    p, q = (x, y) if x.t == "addr" else (y, x)
                    lv, tag, how = ("((%s*) %s)[%s]" % (self.rawtype(i.width, is_fp), p.c, q.c if i.width == 1 else "(%s) / %d" % (q.c, i.width)), self.rawtype(i.width, is_fp), "indexed local")
                else:
                    lv, tag, how = ("M2C_FIELD(%s, %s*, %s)" % (x.c, self.rawtype(i.width, is_fp), y.c), self.rawtype(i.width, is_fp), "indexed (REVIEW)")
                self.review(pc, "indexed store %s" % lv)
            if is_fp:
                rhs = src.c
                if i.width == 4 and src.t == "f64":
                    rhs = "(f32) %s" % src.c
                    self.review(pc, "stfs rounds a double to f32 (as the hardware does)")
            else:
                rhs = src.c
                if tag == "fword" and src.t in ("f32", "fword", "f64"):
                    rhs = src.c  # a float word copied through an integer register
                elif tag == "fword":
                    if src.const is not None:
                        fs = "%.9g" % float_of_word(src.const)
                        if not any(ch in fs for ch in ".en"):
                            fs += ".0"
                        rhs = fs + "F"
                    else:
                        rhs = "/* REVIEW: integer word into a float field */ %s" % src.c
                    if src.const is not None:
                        self.review(pc, "integer store of 0x%08X into the float field %s: written as %s" % (src.const, lv, rhs))
                elif src.const is not None and src.const == 0 and tag.startswith("ptr:"):
                    rhs = "NULL"
                elif i.width == 1 and src.const is None and src.t not in ("u8", "s8", "bool"):
                    rhs = "(u8) %s" % src.c
                elif i.width == 2 and src.const is None and src.t not in ("u16", "s16"):
                    rhs = "(u16) %s" % src.c
                elif i.width == 2 and src.const is not None and src.const >= 0xFFFF0000:
                    rhs = "0x%X" % (src.const & 0xFFFF)
            self.flush_loads(st, lines, self.future_reads(pcs, k + 1) | self.live_out_now, "the store to %s" % lv)
            cmt = "" if how.startswith(("Fighter", "HSD", "Item", "block local", "global", "ftCommonData", "FallCommon", "Ground")) else " /* %s */" % how
            lines.append("%s = %s;%s" % (lv, rhs, cmt))
            if lv.startswith(("M2C_FIELD", "sp_", "*(")):
                S["review"] += 1
            else:
                S["lifted"] += 1
            if op.endswith("u") and kind == "store":
                setr(a["ra"], Val("((u8*) %s + %s)" % (R(a["ra"]).c, hexc(a["d"])), "u32"))
            return
        if kind == "fp":
            ft = a["ft"]
            single = a.get("single", False)
            if op in ("fadd", "fadds", "fsub", "fsubs", "fmul", "fmuls", "fdiv", "fdivs"):
                x = F(a["fa"])
                y = F(a["fc"] if op.startswith("fmul") else a["fb"])
                v = self.fp_bin({"fadd": "+", "fsub": "-", "fmul": "*", "fdiv": "/"}[op.rstrip("s")], x, y, single, pc)
                setf(ft, v)
                S["lifted"] += 1
                return
            if op.startswith(("fmadd", "fmsub", "fnmadd", "fnmsub")):
                x, c, b = F(a["fa"]), F(a["fc"]), F(a["fb"])
                neg, sub = op.startswith("fn"), "sub" in op
                fn = "fmaf" if single else "fma"
                e = "%s(%s, %s, %s)" % (fn, x.c, c.c, ("-%s" % b.c) if sub else b.c)
                v = Val(("-%s" % e) if neg else e, "f32" if single else "f64", loads=x.loads or c.loads or b.loads)
                self.review(pc, "%s: fused multiply-add -> %s (single: the core's exact fmaf of ppc_fma.c, as core/game_fma.py does)" % (op, fn))
                setf(ft, v)
                S["lifted"] += 1
                return
            if op in ("fres", "frsqrte", "fsqrt", "fsqrts", "fsel"):
                self.review(pc, "%s: hardware estimate/select, needs the port's exact helper" % op)
                xs = ", ".join(F(a[x]).c for x in ("fa", "fc", "fb") if x in a)
                setf(ft, Val("%s_ppc(%s)" % (op, xs), "f64", loads=True))
                S["review"] += 1
                return
        if kind == "fpm":
            ft, fb = a["ft"], F(a["fb"])
            if op == "fmr":
                setf(ft, fb.copy())
            elif op == "fneg":
                setf(ft, Val("(-%s)" % fb.c, fb.t, loads=fb.loads))
            elif op == "fabs":
                setf(ft, Val("fabs(%s)" % fb.c, fb.t, loads=fb.loads))
            elif op == "fnabs":
                setf(ft, Val("(-fabs(%s))" % fb.c, fb.t, loads=fb.loads))
            elif op == "frsp":
                setf(ft, Val("(f32) %s" % fb.c, "f32", loads=fb.loads))
            elif op in ("fctiwz", "fctiw"):
                setf(ft, Val("(s32) %s" % fb.c, "s32", loads=fb.loads))
                self.review(pc, "%s: an integer in a float register (stfd + lwz pattern)" % op)
            S["lifted"] += 1
            return
        if kind == "branch":
            t = a["target"]
            it = self.intra_target(i)
            if a["lk"]:
                if it is not None and (it == pc + 4 or self.is_blrl_at(it)):
                    dp = (it + 4) if self.is_blrl_at(it) else it
                    st["lr"] = Val("(lift_data + 0x%X)" % dp, "blob", const=dp, note="bl trick: address of the block's data")
                    S["lifted"] += 1
                    return
                if it is not None:
                    if it not in self.sub_callsites:
                        self.sub_callsites[it] = {r: st[r].copy() for r in self.sub_live_in(it) if r in st and not st[r].note.startswith("live-in") and st[r].note != "after call"}
                    self.review(pc, "call to a subroutine inside the block (+0x%X): lifted separately; its parameters are the registers it reads" % it)
                    self.flush_loads(st, lines, self.future_reads(pcs, k + 1) | self.live_out_now, "the local call")
                    args = [self.get(st, r).c for r in sorted(self.sub_live_in(it), key=lambda x: (x[0], int(x[1:])))]
                    lines.append("%s_sub_%X(%s); /* local subroutine */" % (self.name.split("_sub_")[0], it, ", ".join(args)))
                    for r in VOLATILE_GPR + VOLATILE_FPR:
                        st[r] = Val(r, "f64" if r[0] == "f" else "u32", note="after call", ident=True, clob=(pc, "%s_sub_%X" % (self.name, it), "local subroutine: unchecked"))
                    S["lifted"] += 1
                    return
                self.do_call(st, lines, t, pc, pcs, k)
                return
            if it is None:
                self.exit_to(st, lines, t, pc)
            else:
                lines.append("goto L_%X;" % it)
                self.gotos.add(it)
            S["lifted"] += 1
            return
        if kind == "bcctr":
            ctr = st.get("ctr")
            if ctr is None or ctr.const is None:
                self.review(pc, "bctr through a non-constant ctr")
                lines.append("/* REVIEW: indirect branch through ctr = %s */" % (ctr.c if ctr else "?"))
                S["review"] += 1
                return
            if a["lk"]:
                self.do_call(st, lines, ctr.const, pc, pcs, k)
            else:
                self.exit_to(st, lines, ctr.const, pc)
                S["lifted"] += 1
            return
        if kind == "bclr":
            if a["lk"]:
                self.review(pc, "blrl")
                lines.append("/* REVIEW: blrl */")
            else:
                self.handoff_comment(st, lines, pc)
                lines.append("return; /* blr */")
            S["lifted"] += 1
            return
        if kind == "bc":
            cr = st.get("cr%d" % (a["bi"] >> 2))
            bo = a["bo"]
            if (bo & 0x14) == 0x14:
                cond = None
            elif cr is None:
                cond = "cr%d_%s /* REVIEW: condition set outside the block */" % (a["bi"] >> 2, "lt gt eq so".split()[a["bi"] & 3])
                self.review(pc, "branch on a condition register not set in the block")
            else:
                cond = self.render_cmp(cr, bo, a["bi"])
                if cr[0] == "f":
                    st["__cond_float__"] = True
            if bo & 0x4 == 0:
                self.review(pc, "ctr-decrement branch (bdnz/bdz): rendered with the condition on ctr")
                cond = (cond + " && " if cond else "") + "--ctr != 0"
            st["__cond__"] = cond
            S["lifted"] += 1
            return
        if kind in ("cr", "spr", "ps"):
            self.review(pc, "%s not modelled" % fmt(i))
            lines.append("/* REVIEW: %s */" % fmt(i))
            S["review"] += 1
            return
        self.review(pc, "unhandled instruction %s" % fmt(i))
        lines.append("/* REVIEW: %s */" % fmt(i))
        S["review"] += 1

    def note_access(self, base, off, width, rt, is_fp, st=None):
        if base in (0, 1, 2, 13):
            return
        if st is not None and "r%d" % base in st and st["r%d" % base].const is not None:
            return  # an absolute address built with lis/ori: not a struct base
        if st is not None and "r%d" % base in st and st["r%d" % base].t in ("blob", "blobptr", "addr"):
            return
        self.L.accesses.setdefault("r%d" % base, []).append((off, width))
        if rt is not None and not is_fp:
            self.L.derived.setdefault("r%d" % rt, ("r%d" % base, off, width))

    def bitfield_name(self, src, mask):
        if src.path and mask < 0x100 and len(src.path) == 4 and src.path[2]:
            lv, ct, bt, off = src.path
            m = re.match(r"^(.*)->([\w.\[\]]+)$", lv)
            if m and off is not None:
                names = self.ctx.layouts.bitfields(bt, off, mask)
                if len(names) == 1:
                    return "%s->%s" % (m.group(1), names[0])
        if src.path and len(src.path) == 4 and src.path[2]:
            lv, ct, bt, off = src.path
            m = re.match(r"^(.*)->([\w.\[\]]+)$", lv)
            if m and m.group(2).endswith("flags"):
                names = self.ctx.layouts.defines_for(bt, mask)
                if names:
                    return "(%s & %s)" % (lv, " | ".join(names))
        return None

    def name_constant(self, v, addr):
        s = self.ctx.syms
        fa = s.func_at(addr)
        if fa and fa[3] == 0:
            v.c, v.t, v.note = fa[0], "func", "function"
            return
        d = s.data_at(addr)
        if d:
            name, start, off, e = d
            v.c = ("(u8*) &%s + 0x%X" % (name, off)) if off else "&%s" % name
            v.t, v.note = "addr", "address of %s" % name
            return
        if 0x80000000 <= addr < 0x81800000:
            v.c, v.note = "0x%08X" % addr, "address not in symbols.txt"

    def sym_or_hex(self, addr):
        n = self.ctx.syms.name(addr)
        return ("&%s" % n) if n else "0x%08X" % addr

    # ------------------------------------------------------------------ driver
    def lift(self):
        entry = self.entry
        blocks, by_start = self.build_cfg(entry)
        live_in, live_out, defs = self.liveness(blocks)
        live_out_real = {k: set(v) for k, v in live_out.items()}
        # hand-off: everything the block writes may be read by the retail code after an exit; make it live there
        # and propagate backward so every assignment on the way is emitted
        handoff_regs = {r for r in self.real_defs if re.match(r"^[rf]\d+$", r) and r not in ("r1", "r12", "r0")}
        extra = {b["start"]: set(handoff_regs) for b in blocks if b["falls_out"] or b["exit"] is not None or not b["succ"]}
        if extra and len(blocks) > 1:
            live_in, live_out, defs = self.liveness(blocks, extra)
        self.live_out_real = live_out_real
        all_code = set(self.code)
        seen_subs = set()
        while self.subs_offs - seen_subs:
            s = sorted(self.subs_offs - seen_subs)[0]
            seen_subs.add(s)
            all_code |= self.discover(s)  # discover may find further subs
        for off in range(0, self.n, 4):
            if off not in all_code and not (off == self.n - 4 and self.words[-1] == 0):
                i = self.insns[off]
                if not (i.kind == "bclr" and i.a["lk"]) and i.raw != 0x60000000:  # blrl of the data trick, padding nops
                    self.L.data_words.append((off, self.words[off // 4]))
        self.L.stats["data_words"] = len(self.L.data_words)
        # cross-block registers: live into some block and written somewhere; plus everything written anywhere at an
        # exit to retail (the retail code after the hook may read it: these assignments are the hand-off)
        cross = set()
        for b in blocks:
            if b["start"] != entry:
                cross |= {r for r in live_in[b["start"]] if r in self.all_defs and not r.startswith("cr") and r not in ("lr", "ctr")}
        cross |= handoff_regs if len(blocks) > 1 else set()
        st0 = self.fresh_state()
        # definitions that can reach each block (transitive predecessors), so a hook register nobody wrote on the
        # way keeps its hook value, and a register every reaching definition sets to the same constant keeps it
        by_start = {b["start"]: b for b in blocks}
        reach_defs = {}
        for b in blocks:
            seen, work, acc = set(), list(b["pred"]), set()
            while work:
                p = work.pop()
                if p in seen:
                    continue
                seen.add(p)
                acc |= defs[p]
                work += by_start[p]["pred"]
            reach_defs[b["start"]] = (acc, seen)
        end_states = {}
        out = {}

        def reaching_vals(s, reg, _seen=None):
            """Vals of `reg` at entry of block s: each predecessor's end value if it defines reg, else its own
            reaching values (cycle-safe)."""
            _seen = _seen or set()
            res = []
            for p in by_start[s]["pred"]:
                if p in _seen:
                    continue
                _seen.add(p)
                if reg in defs[p]:
                    if p in end_states and reg in end_states[p]:
                        res.append(end_states[p][reg])
                else:
                    res += reaching_vals(p, reg, _seen)
            return res

        for pass_no in (0, 1):
            out = {}
            self.L.reviews = []
            self.L.exits = []
            self.L.calls = []
            self.L.handoff = []
            self.temps = {}
            self.locals = {}
            self.gotos = set()
            self.L.stats = dict(insns=0, lifted=0, review=0, prologue=0, data_words=self.L.stats["data_words"], nops=0, handoff=0)
            for b in blocks:
                s = b["start"]
                self.written_here = set()
                if s == entry:
                    st = {r: v.copy() for r, v in st0.items()}
                else:
                    st = {}
                    rd, preds_all = reach_defs[s]
                    for reg in live_in[s]:
                        if reg.startswith("cr") or reg in ("lr", "ctr"):
                            continue
                        if reg not in rd and reg in st0:
                            st[reg] = st0[reg].copy()  # nobody on the way from the hook wrote it
                            continue
                        if reg in ("r1", "r2", "r13"):
                            st[reg] = Val(reg, "u32", note="live-in register", ident=True)
                            continue
                        # second pass: the definitions that reach this block are known
                        vals = reaching_vals(s, reg) if pass_no == 1 else []
                        if vals and all(v.const is not None and v.const == vals[0].const and v.t == vals[0].t for v in vals):
                            st[reg] = vals[0].copy()  # the same constant / data pointer on every path
                            continue
                        v = Val(reg, "f64" if reg[0] == "f" else "u32", note="cross-block variable", ident=True)
                        if vals and all(x.t == vals[0].t for x in vals) and vals[0].t not in ("u32", "s32", "f64"):
                            v.t = vals[0].t  # every reaching definition agrees on the type (a pointer, f32...)
                        elif vals and any(x.t in ("blob", "blobptr") for x in vals):
                            v.t = "blobptr"  # a pointer into the block's data table that the loop advances
                        if vals and all(x.path == vals[0].path for x in vals) and vals[0].path:
                            v.path = vals[0].path
                        if v.t.startswith("ptr:") or v.t in ("addr", "blobptr"):
                            self.var_types[reg] = "uintptr_t"
                            v.c = "((%s*) %s)" % (v.t[4:] if v.t.startswith("ptr:") else ("const u8" if v.t == "blobptr" else "u8"), reg)
                        elif vals and any(x.t.startswith("ptr:") or x.t in ("addr", "blobptr") for x in vals):
                            self.var_types[reg] = "uintptr_t"  # sometimes a pointer: wide enough on x64
                        st[reg] = v
                        self.var_types.setdefault(reg, "double" if reg[0] == "f" else "u32")
                lines = []
                self.live_out_now = self.live_out_real.get(s, set()) & cross
                pcs = b["pcs"]
                for k, pc in enumerate(pcs):
                    self.step(st, lines, pc, pcs, k)
                end_states[s] = {r: v for r, v in st.items() if isinstance(v, Val)}
                self._finish_block(b, st, lines, live_out, cross, out, entry)
        self.L.decls = ["%s %s;" % (t, r) for r, t in sorted(self.var_types.items())] + ["%s %s;" % (t, n) for n, t in self.temps.items()] + ["%s %s;" % (("f32" if n.startswith("locf") else "u32"), n) for n in sorted(self.locals.values())]
        self.L.c_lines = self.structure(blocks, out, entry)
        return self._lift_subs()

    def _finish_block(self, b, st, lines, live_out, cross, out, entry):
        s = b["start"]
        pcs = b["pcs"]
        cond = st.pop("__cond__", None)
        cond_float = st.pop("__cond_float__", False)
        # cross-block registers written here and live out: assign the variable
        assigned = {}
        batch = []
        for reg in sorted(live_out[s] & cross):
            v = st.get(reg)
            if v is None or v.c == reg or reg not in self.written_here:
                continue
            if v.note == "unused return value" or v.c == "lr" or v.t == "func":
                continue
            batch.append(reg)
        fixups = []
        for reg in batch:
            v = st[reg]
            others = [o for o in batch if o != reg and re.search(r"\b%s\b" % o, v.c)]
            if others:
                tmp = "pre_%s" % reg
                self.temps[tmp] = self.var_types.get(reg, "u32") if reg in self.var_types else ("double" if reg[0] == "f" else "uintptr_t")
                ins = len(lines)
                while ins > 0 and lines[ins - 1].startswith(("goto ", "return;", "/* REVIEW: the block leaves")):
                    ins -= 1
                rhs0 = ("(uintptr_t) %s" % v.c) if (v.t.startswith("ptr:") or v.t in ("addr", "blobptr")) else v.c
                lines.insert(ins, "%s = %s; /* parallel assignment */" % (tmp, rhs0))
                fixups.append((reg, tmp))
        for reg in batch:
            v = st.get(reg)
            if any(reg == r for r, _ in fixups):
                tmp = [t_ for r, t_ in fixups if r == reg][0]
                v = Val(tmp, v.t, const=v.const, path=v.path, note=v.note)
            if v.const is not None and all(p in {x for x, _ in [(s, 0)]} for p in []):
                pass
            if v.t.startswith("ptr:") or v.t in ("addr", "blobptr"):
                self.var_types[reg] = "uintptr_t"
            self.var_types.setdefault(reg, "double" if reg[0] == "f" else "u32")
            if reg in self.var_paths and self.var_paths[reg] != v.path:
                self.var_paths[reg] = None
            else:
                self.var_paths.setdefault(reg, v.path)
            ins = len(lines)
            while ins > 0 and lines[ins - 1].startswith(("goto ", "return;", "/* REVIEW: the block leaves")):
                ins -= 1
            rhs = ("(uintptr_t) %s" % v.c) if self.var_types.get(reg) == "uintptr_t" and (v.t.startswith("ptr:") or v.t in ("addr", "blobptr")) else v.c
            lines.insert(ins, "%s = %s;" % (reg, rhs))
            nv = Val(reg, v.t, const=v.const, path=v.path, note="cross-block variable", ident=True)
            if v.t.startswith("ptr:"):
                nv.c = "((%s*) %s)" % (v.t[4:], reg)
            elif v.t in ("addr", "blobptr"):
                nv.c = "((%s*) %s)" % ("const u8" if v.t == "blobptr" else "u8", reg)
            assigned[st[reg].c if st[reg].c != reg else v.c] = nv.c
            st[reg] = nv
        if cond:
            for expr, reg in sorted(assigned.items(), key=lambda x: -len(x[0])):
                if len(expr) > 3:
                    cond = cond.replace(expr, reg)
            if cond_float:
                cond = "FLOATCMP " + cond
        if b["falls_out"] and b["cond"] is None:
            self.handoff_comment(st, lines, pcs[-1])
            lines.append("/* end of the block: retail continues at hook+4 */")
        elif b["falls_out"]:
            self.handoff_comment(st, lines, pcs[-1])
        out[s] = dict(lines=lines, cond=cond, block=b)

    def _lift_subs(self):
        done = self.lifted_subs if self.lifted_subs is not None else set()
        pending = sorted(self.subs_offs - done)
        while pending:
            s = pending.pop(0)
            if s in done:
                continue
            done.add(s)
            hc = {"__func__": self.hook_ctx.get("__func__")} if "__func__" in self.hook_ctx else {}
            names = {"ptr:HSD_JObj": "jobj", "ptr:Fighter": "fp", "ptr:Item": "ip", "ptr:HSD_GObj": "gobj", "ptr:Fighter_GObj": "gobj", "ptr:Ground": "gp"}
            params = []
            from .context import RegInfo
            cs = self.sub_callsites.get(s, {})
            for reg in sorted(self.sub_live_in(s), key=lambda x: (x[0], int(x[1:]))):
                v = cs.get(reg)
                if v is not None and v.t.startswith("ptr:"):
                    hc[reg] = RegInfo(reg, names.get(v.t, reg), v.t[4:] + "*", "typed from the first call site (%s)" % v.c)
                    params.append("%s* %s" % (v.t[4:], names.get(v.t, reg)))
                else:
                    hc[reg] = RegInfo(reg, reg, "u32" if reg[0] == "r" else "double", "parameter (untyped at the call site)")
                    params.append("%s %s" % ("u32" if reg[0] == "r" else "double", reg))
            sub = BlockLifter(self.ctx, self.words, self.hook, hc, name="%s_sub_%X" % (self.name.split("_sub_")[0], s), entry=s)
            sub.lifted_subs = done
            sub.sub_callsites = self.sub_callsites
            sub.is_sub = True
            L2 = sub.lift()
            L2.params = params
            self.L.subs.append((s, L2))
            self.L.reviews.append((s, "local subroutine +0x%X lifted as %s_sub_%X: its live-in registers are the parameters (REVIEW)" % (s, self.name.split("_sub_")[0], s)))
            for s2, L3 in L2.subs:
                if s2 not in {x for x, _ in self.L.subs}:
                    self.L.subs.append((s2, L3))
            pending += sorted(sub.subs_offs - done)
        return self.L

    lifted_subs = None
    is_sub = False

    # ------------------------------------------------------------------ structuring
    def structure(self, blocks, out, entry):
        order = [b["start"] for b in blocks]
        idx = {s: k for k, s in enumerate(order)}
        preds = {b["start"]: set(b["pred"]) for b in blocks}
        res = []

        def closed(lo, hi):
            inside = set(order[max(lo - 1, 0):hi])
            for s in order[lo:hi]:
                for p in preds[s]:
                    if p not in inside:
                        return False
            return True

        def region(lo, hi, depth):
            k = lo
            ind = "    " * depth
            while k < hi:
                s = order[k]
                o = out[s]
                res.append(("label", s))
                for ln in o["lines"]:
                    res.append(ind + ln)
                cond = o["cond"]
                b = o["block"]
                ct = b["cond"]
                is_float = False
                if cond and cond.startswith("FLOATCMP "):
                    cond = cond[9:]
                    is_float = True
                if cond is not None and isinstance(ct, int) and ct in idx and idx[ct] > k + 1 and idx[ct] <= hi and closed(k + 1, idx[ct]):
                    t = idx[ct]
                    last = order[t - 1]
                    lo_lines = out[last]["lines"]
                    e_idx = None
                    if lo_lines and lo_lines[-1].startswith("goto L_"):
                        e = int(lo_lines[-1][7:].rstrip(";"), 16)
                        if e in idx and idx[e] > t and idx[e] <= hi and closed(t, idx[e]):
                            e_idx = idx[e]
                    if cond.startswith("!(") and cond.endswith(")") and cond.count("(") == cond.count(")"):
                        c = cond[2:-1]
                    else:
                        c = "!(%s)" % cond if is_float else simplify_not("!(%s)" % cond)
                    res.append(ind + "if (%s) {" % c)
                    if e_idx is not None:
                        out[last]["lines"] = lo_lines[:-1]
                        self.gotos.discard(e)
                        region(k + 1, t, depth + 1)
                        res.append(ind + "} else {")
                        region(t, e_idx, depth + 1)
                        res.append(ind + "}")
                        k = e_idx
                    else:
                        region(k + 1, t, depth + 1)
                        res.append(ind + "}")
                        k = t
                    continue
                if cond is not None:
                    if isinstance(ct, int):
                        res.append(ind + "if (%s) goto L_%X;" % (cond, ct))
                        self.gotos.add(ct)
                    else:
                        tgt = ct[1]
                        fa = self.ctx.syms.func_at(tgt)
                        where = "%s+0x%X" % (fa[0], fa[3]) if fa else "%08X" % tgt
                        self.L.exits.append((s, "cond", tgt, where))
                        res.append(ind + "if (%s) goto retail_%08X; /* continue in retail at %s */" % (cond, tgt, where))
                    ft = b["succ"][0] if b["succ"] and b["succ"][0] != ct else None
                    if ft is not None and (k + 1 >= len(order) or ft != order[k + 1]):
                        res.append(ind + "goto L_%X;" % ft)
                        self.gotos.add(ft)
                elif b["succ"] and (k + 1 >= len(order) or b["succ"][0] != order[k + 1]) and not (o["lines"] and o["lines"][-1].startswith("goto")):
                    res.append(ind + "goto L_%X;" % b["succ"][0])
                    self.gotos.add(b["succ"][0])
                elif o["lines"] and o["lines"][-1].startswith("goto L_") and k + 1 < len(order) and o["lines"][-1] == "goto L_%X;" % order[k + 1]:
                    res.pop()  # a jump to the next block in order (a `b` over embedded data): fall through
                    self.gotos.discard(order[k + 1])
                k += 1

        region(0, len(order), 0)
        final = []
        for ln in res:
            if isinstance(ln, tuple):
                if ln[1] in self.gotos:
                    final.append("L_%X:;" % ln[1])
                continue
            final.append(ln)
        return final


def lift_block(ctx, words, hook, hook_ctx, name):
    return BlockLifter(ctx, words, hook, hook_ctx, name).lift()
