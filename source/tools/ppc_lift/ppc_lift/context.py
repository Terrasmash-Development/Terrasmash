# SPDX-License-Identifier: GPL-3.0-or-later
"""context.py -- what the registers hold at a hook address, read from the RETAIL function (main.dol). Own code.

Two independent sources, reported side by side:
  (1) retail flow: the function's prototype types r3.. (and f1..), then a linear scan from the function start to the
      hook follows `mr`/`addi 0` copies, `lwz rX, off(typed ptr)` field loads (user_data of a GObj becomes the
      Fighter*/Item*/Ground* of the subsystem), r13/r2 globals (symbols.txt + the headers' `extern T name;`) and
      `addi rX, r1, off` stack addresses. Linear = the fall-through path only: branches are not followed, so a
      register set on a skipped path can be wrong (the report says "linear").
  (2) access shape: the offsets the Gecko block itself reads through each base register, scored against every
      annotated struct of the headers. Agreement raises confidence; disagreement is a REVIEW line.
"""
import re

__all__ = ["hook_context", "RegInfo", "SUBSYSTEM_USER"]

SUBSYSTEM_USER = {"ft": "Fighter", "it": "Item", "gr": "Ground", "ef": "Effect", "if": "HSD_GObj"}
CANDIDATE_TYPES = ["Fighter", "HSD_GObj", "Item", "ftCommonData", "HSD_JObj", "Ground", "ftCo_DatAttrs", "CollData",
                   "StageInfo", "ItemAttributes", "ftData", "HSD_Pad", "CameraBox", "Camera", "PlayerBlock"]


class RegInfo:
    __slots__ = ("reg", "name", "ctype", "source", "note")

    def __init__(self, reg, name, ctype, source, note=""):
        self.reg, self.name, self.ctype, self.source, self.note = reg, name, ctype, source, note

    def __repr__(self):
        return "%s=%s:%s(%s)" % (self.reg, self.name, self.ctype, self.source)


def _ptr_target(ctype):
    """'Fighter*' -> 'Fighter'; 'DISC_PTR(Item)' -> 'Item'; else None."""
    if ctype is None:
        return None
    m = re.match(r"^\s*(?:const\s+)?(?:struct\s+|union\s+)?([A-Za-z_]\w*)\s*\*\s*$", ctype)
    if m:
        return m.group(1)
    m = re.match(r"^\s*DISC_PTR\(\s*(?:struct\s+)?([A-Za-z_]\w*)\s*\)\s*$", ctype)
    if m:
        return m.group(1)
    return None


def subsystem_of(func_name, proto):
    f = (proto.file if proto else "") or ""
    m = re.search(r"src/melee/(\w\w)/", f)
    if m and m.group(1) in SUBSYSTEM_USER:
        return m.group(1)
    for pfx, sub in (("ft", "ft"), ("Fighter", "ft"), ("it", "it"), ("Item", "it"), ("gr", "gr"), ("Stage", "gr"), ("ef", "ef")):
        if func_name.startswith(pfx):
            return sub
    return None


def retail_flow(ctx, func_start, hook, proto, func_name):
    """Linear scan of the retail function from its start to `hook` (exclusive). Returns {reg: RegInfo}."""
    regs = {}
    sub = subsystem_of(func_name, proto)
    user_t = SUBSYSTEM_USER.get(sub, "HSD_GObj")
    if proto:
        gi, fi = 3, 1
        for ptype, pname in proto.params:
            if ptype == "...":
                break
            if ptype.replace("const ", "") in ("float", "f32", "double", "f64"):
                regs["f%d" % fi] = RegInfo("f%d" % fi, pname or "arg%d" % (gi + fi), ptype, "proto")
                fi += 1
            else:
                regs["r%d" % gi] = RegInfo("r%d" % gi, pname or "arg%d" % gi, ptype, "proto")
                gi += 1
    sda2, sda13 = ctx.dol.sda_bases()
    # loop heads in [func_start, hook]: targets of backward branches; a `li` before one of them may be re-run
    # with another value by the time the hook is reached (NeutralSpawn's slot counter), so it is no constant
    loop_heads = set()
    fa_end = func_start + 0x4000
    fe = ctx.syms.func_at(func_start)
    if fe and fe[2]:
        fa_end = func_start + fe[2]
    for i in ctx.dol.disasm(func_start, end=fa_end):
        if i.kind in ("branch", "bc") and not i.a.get("lk"):
            tgt = i.a["target"]
            if i.addr > tgt and func_start <= tgt <= hook:
                loop_heads.add(tgt)
    pc = func_start
    copies = {}  # argument register -> source register (for typing a register from the callee's prototype)
    while pc < hook:
        i = ctx.dol.insn(pc)
        pc += 4
        if i is None:
            break
        a = i.a
        if i.op in ("mr",) or (i.op == "addi" and a["simm"] == 0):
            src = regs.get("r%d" % a["ra"])
            if 3 <= a["rt"] <= 10:
                copies["r%d" % a["rt"]] = "r%d" % a["ra"]
            if src:
                regs["r%d" % a["rt"]] = RegInfo("r%d" % a["rt"], src.name, src.ctype, "retail-flow copy of r%d" % a["ra"], note=src.note)
            else:
                regs.pop("r%d" % a["rt"], None)
        elif i.kind == "branch" and a["lk"] and copies:
            # `mr r3, rX ; bl callee(T*)` types rX as T* when nothing else did
            proto = ctx.syms.proto_of(a["target"])
            if proto:
                gi = 3
                for ptype, pname in proto.params:
                    if ptype == "...":
                        break
                    if ptype.replace("const ", "") in ("float", "f32", "double", "f64"):
                        continue
                    argr = "r%d" % gi
                    gi += 1
                    srcr = copies.get(argr)
                    if srcr and srcr not in regs and _ptr_target(ptype) and int(srcr[1:]) >= 14:
                        regs[srcr] = RegInfo(srcr, pname or srcr, ptype, "retail-flow: passed as argument %d of %s" % (gi - 4, proto.name))
            copies = {}
            for r in list(regs):
                if (r[0] == "r" and (3 <= int(r[1:]) <= 12 or r == "r0")) or (r[0] == "f" and int(r[1:]) <= 13):
                    regs.pop(r, None)
            continue
        elif i.op == "li":
            if any(pc - 4 < h <= hook for h in loop_heads):
                regs["r%d" % a["rt"]] = RegInfo("r%d" % a["rt"], "r%d" % a["rt"], "u32", "retail-flow `li r%d, %d` before the hook, but a loop re-enters after it: a counter, not a constant" % (a["rt"], a["simm"]))
            else:
                regs["r%d" % a["rt"]] = RegInfo("r%d" % a["rt"], "%d" % a["simm"], "const", "retail-flow `li r%d, %d` before the hook" % (a["rt"], a["simm"]), note=str(a["simm"]))
        elif i.op == "addi" and a["ra"] not in (0, 1) and regs.get("r%d" % a["ra"]) and _ptr_target(regs["r%d" % a["ra"]].ctype):
            base = regs["r%d" % a["ra"]]
            bt = _ptr_target(base.ctype)
            rows = ctx.layouts.best_field(bt, a["simm"], 4, False, func_name)
            rt = "r%d" % a["rt"]
            if rows and rows[0][2].replace("struct ", "") in ctx.layouts.structs and "*" not in rows[0][2]:
                path, ct = rows[0][1], rows[0][2].replace("struct ", "")
                regs[rt] = RegInfo(rt, path.split(".")[-1], ct + "*", "retail-flow &%s->%s" % (base.name, path))
            elif rows:
                regs[rt] = RegInfo(rt, "&%s->%s" % (base.name, rows[0][1]), rows[0][2] + "*", "retail-flow address of %s->%s" % (base.name, rows[0][1]))
            else:
                regs.pop(rt, None)
        elif i.kind == "load" and not a["fp"]:
            base = regs.get("r%d" % a["ra"])
            rt = "r%d" % a["rt"]
            if a["ra"] in (13, 2) and (sda13 or sda2):
                addr = ((sda13 if a["ra"] == 13 else sda2) + a["d"]) & 0xFFFFFFFF
                gt = ctx.syms.global_type(addr)
                nm = ctx.syms.name(addr)
                t = _ptr_target(gt)
                if nm and t:
                    regs[rt] = RegInfo(rt, nm, gt, "retail-flow global r%d%+d" % (a["ra"], a["d"]))
                elif nm:
                    regs[rt] = RegInfo(rt, nm, gt or "u32", "retail-flow global r%d%+d (not a pointer)" % (a["ra"], a["d"]))
                else:
                    regs.pop(rt, None)
            elif base and base.ctype:
                bt = _ptr_target(base.ctype)
                rows = ctx.layouts.best_field(bt, a["d"], i.width, False, func_name) if bt else []
                cands = [(r[1], r[2]) for r in rows]
                if bt in ("HSD_GObj", "Fighter_GObj", "Item_GObj", "Ground_GObj") and a["d"] == 0x2C:
                    regs[rt] = RegInfo(rt, {"Fighter": "fp", "Item": "ip", "Ground": "gp"}.get(user_t, "user"), user_t + "*", "retail-flow %s->user_data (%s subsystem)" % (base.name, sub))
                elif bt in ("HSD_GObj", "Fighter_GObj", "Item_GObj", "Ground_GObj") and a["d"] == 0x28 and sub in ("ft", "it", "gr"):
                    regs[rt] = RegInfo(rt, "jobj", "HSD_JObj*", "retail-flow %s->hsd_obj (a JObj for %s objects)" % (base.name, sub))
                elif cands and _ptr_target(cands[0][1]):
                    regs[rt] = RegInfo(rt, cands[0][0].split(".")[-1], cands[0][1], "retail-flow %s->%s" % (base.name, cands[0][0]))
                elif cands:
                    regs[rt] = RegInfo(rt, cands[0][0].split(".")[-1], cands[0][1], "retail-flow %s->%s (value)" % (base.name, cands[0][0]))
                else:
                    regs.pop(rt, None)
            else:
                regs.pop(rt, None)
        elif i.op == "addi" and a["ra"] == 1:
            regs["r%d" % a["rt"]] = RegInfo("r%d" % a["rt"], "&sp_%X" % a["simm"], "stack", "retail-flow addi r1")
        elif i.kind in ("arith", "loadx", "spr") and "rt" in a:
            if not (i.op == "addi" and a["ra"] == 1):
                regs.pop("r%d" % a["rt"], None)
        elif i.kind == "branch" and a["lk"]:
            # a call clobbers the volatile GPRs; what the callee returns in r3 is unknown here
            for r in list(regs):
                if r[0] == "r" and 3 <= int(r[1:]) <= 12 or r == "r0":
                    regs.pop(r, None)
            for r in list(regs):
                if r[0] == "f" and int(r[1:]) <= 13:
                    regs.pop(r, None)
    return regs


def access_shape(accesses, layouts):
    """accesses: {reg: [(off, width)]} -> {reg: [(type, score, n)]} sorted best first."""
    out = {}
    for reg, acc in accesses.items():
        if not acc:
            continue
        rows = []
        for t in CANDIDATE_TYPES:
            if not layouts.fields_of(t):
                continue
            s = layouts.score(t, acc)
            if s:
                rows.append((t, s, len(acc)))
        rows.sort(key=lambda r: (-r[1], r[0]))
        out[reg] = rows
    return out


def hook_context(ctx, hook, block_accesses, derived=None, stack=None):
    """Merge both sources into {reg: RegInfo} plus review notes. derived: {reg: (base_reg, off, width)} for
    registers the block loaded from another base register and then used as a base (a chain like
    `lwz r12, 0x2C(r29); lwz r3, 0x10(r12)`); stack: {off: (name, how)} of the retail function's locals."""
    fa = ctx.syms.func_at(hook)
    notes = []
    flow = {}
    fname = None
    if fa:
        fname, start, size, off, proto = fa
        flow = retail_flow(ctx, start, hook, proto, fname)
    shape = access_shape(block_accesses, ctx.layouts)
    sub = subsystem_of(fname or "", fa[4] if fa else None)
    user_t = SUBSYSTEM_USER.get(sub, "HSD_GObj")
    merged = dict(flow)
    derived = derived or {}
    names = {"Fighter": "fp", "Item": "ip", "Ground": "gp", "HSD_GObj": "gobj", "HSD_JObj": "jobj", "ftCommonData": "ca"}

    def chain_ok(t, reg):
        """Does typing base `reg` as t explain the registers derived from it?"""
        ok = 0
        for r2, (b, off, w) in derived.items():
            if b != reg:
                continue
            if t in ("HSD_GObj", "Fighter_GObj") and off == 0x2C:
                t2 = user_t
            else:
                rows = ctx.layouts.best_field(t, off, w, False, fname)
                t2 = _ptr_target(rows[0][2]) if rows else None
            if t2 and r2 in block_accesses and ctx.layouts.score(t2, block_accesses[r2]) == len(block_accesses[r2]):
                ok += 1
        return ok

    for reg, rows in shape.items():
        full = [r for r in rows if r[1] == r[2]]
        f = flow.get(reg)
        if f:
            ft = _ptr_target(f.ctype)
            acc = block_accesses.get(reg, [])
            if ft and ctx.layouts.fields_of(ft) and ctx.layouts.score(ft, acc) == len(acc):
                f.note = "shape agrees (%d/%d offsets land on %s)" % (len(acc), len(acc), ft)
            elif ft:
                notes.append("REVIEW %s: retail flow says %s but only %d/%d of the block's offsets are fields of it (full fits: %s)" % (reg, f.ctype, ctx.layouts.score(ft, acc) if ctx.layouts.fields_of(ft) else 0, len(acc), [r[0] for r in full[:3]]))
            continue
        if not full:
            notes.append("REVIEW %s: no retail type; no struct explains all its offsets (best %s)" % (reg, ["%s %d/%d" % x for x in rows[:3]]))
            continue
        pref = {"HSD_GObj": 0, user_t: 1, "HSD_JObj": 2}
        ranked = sorted(full, key=lambda r: (-chain_ok(r[0], reg), pref.get(r[0], 9)))
        if len(full) == 1 or chain_ok(ranked[0][0], reg) > chain_ok(ranked[1][0], reg):
            t = ranked[0][0]
            why = "shape only: %d/%d offsets land on %s" % (ranked[0][1], ranked[0][2], t) + ("; the registers loaded from it fit too" if chain_ok(t, reg) else "")
            merged[reg] = RegInfo(reg, names.get(t, t.lower()), t + "*", why + " (REVIEW)")
            notes.append("REVIEW %s: typed %s* from the access shape only (%s)" % (reg, t, why))
        else:
            notes.append("REVIEW %s: untyped; several structs explain its offsets equally: %s" % (reg, ", ".join(r[0] for r in full[:5])))
    # second pass: registers derived from a typed base
    for r2, (b, off, w) in derived.items():
        if r2 in merged or b not in merged:
            continue
        bt = _ptr_target(merged[b].ctype)
        if bt in ("HSD_GObj", "Fighter_GObj", "Item_GObj", "Ground_GObj") and off == 0x2C:
            merged[r2] = RegInfo(r2, names.get(user_t, "user"), user_t + "*", "loaded in the block from %s->user_data (%s subsystem)" % (merged[b].name, sub))
        elif bt:
            rows = ctx.layouts.best_field(bt, off, w, False, fname)
            if rows and _ptr_target(rows[0][2]):
                merged[r2] = RegInfo(r2, rows[0][1].split(".")[-1], rows[0][2], "loaded in the block from %s->%s" % (merged[b].name, rows[0][1]))
    for off, item in (stack or {}).items():
        nm, how = item[0], item[1]
        pt = item[2] if len(item) > 2 else ""
        merged["sp+0x%X" % off] = RegInfo("sp+0x%X" % off, nm, (pt.replace("const ", "").rstrip("* ") if pt and "*" in pt else "stack-local"), how, note=how)
    return merged, notes, flow, shape
