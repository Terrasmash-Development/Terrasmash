# SPDX-License-Identifier: GPL-3.0-or-later
"""anchor.py -- where does the hook land in the decomp's C? Own code (agent:ppc-lifter).

A C2 code replaces ONE retail instruction (and a block that ends with `b retail+N` skips the instructions in
between). The port has no line table, so the C statement is found by evidence: every retail instruction in the
skipped range [hook, resume) is turned into search patterns (a field name through a typed base register, a callee
name, an immediate, a named stack local), the containing function's body is cut out of its .c file (cached text),
and the lines that match the most patterns are the candidates. One clear winner = automatic; several = REVIEW;
none = manual. A hook on the saved-link-register reload (`lwz r0, frame+4(r1)`) is the epilogue: the anchor is
the end of the function.
"""
import re

from .ppcdec import fmt
from .context import _ptr_target

__all__ = ["find_function_source", "anchor_candidates", "retail_hints", "stack_names"]


def find_function_source(syms, name):
    """(relpath, start_line, end_line, lines) of the definition of `name` in the cached .c texts."""
    rx = re.compile(r"^(?:static\s+|inline\s+)*[A-Za-z_][\w\s\*]*?\b%s\s*\(" % re.escape(name))
    for rel, text in syms.csrc.items():
        if name not in text:
            continue
        lines = text.split("\n")
        for k, ln in enumerate(lines):
            if rx.match(ln) and not ln.rstrip().endswith(";"):
                e = k
                while e < len(lines) and not lines[e].startswith("}"):
                    e += 1
                return rel, k + 1, e + 1, lines[k:e + 1]
    return None


def retail_frame(ctx, start, end):
    """(frame size, saved-lr slot) of the retail function from its prologue, or (None, None)."""
    for i in ctx.dol.disasm(start, end=min(end, start + 0x40)):
        if i.op == "stwu" and i.a["ra"] == 1 and i.a["rs"] == 1:
            return -i.a["d"], -i.a["d"] + 4
    return None, None


def stack_names(ctx, syms, func_name, start, end):
    """{off: (name, how)} for the retail function's stack slots: `addi rX, r1, off` passed to a call becomes the
    `&var` argument of that call in the C source; the saved-lr slot is named."""
    out = {}
    frame, lrslot = retail_frame(ctx, start, end)
    if lrslot is not None:
        out[lrslot] = ("saved_lr", "saved link register (epilogue: `lwz r0, 0x%X(r1); mtlr r0`)" % lrslot, "")
    src = find_function_source(syms, func_name)
    body = "\n".join(src[3]) if src else ""
    insns = ctx.dol.disasm(start, end=end)
    pending = {}  # reg -> off
    for k, i in enumerate(insns):
        a = i.a
        if i.op == "addi" and a["ra"] == 1:
            pending["r%d" % a["rt"]] = a["simm"]
        elif i.kind == "branch" and a["lk"]:
            callee = syms.name(a["target"])
            for reg, off in list(pending.items()):
                if reg[0] == "r" and 3 <= int(reg[1:]) <= 10 and callee and body:
                    idx = int(reg[1:]) - 3
                    m = re.search(r"\b%s\s*\(([^;]*)\)\s*;" % re.escape(callee), body)
                    if m:
                        args = [x.strip() for x in m.group(1).split(",")]
                        if idx < len(args) and args[idx].startswith("&"):
                            proto = syms.proto_of(a["target"])
                            ptype = proto.params[idx][0] if proto and idx < len(proto.params) else ""
                            out.setdefault(off, (args[idx][1:].strip(), "argument %d of %s" % (idx, callee), ptype))
            pending = {}
        elif i.kind == "arith" and "rt" in a and not (i.op == "addi" and a["ra"] == 1):
            pending.pop("r%d" % a["rt"], None)
    return out


def retail_hints(ctx, hook_ctx, start, end, func_name=None):
    """[(addr, insn text, hint, patterns)] for the retail instructions in [start, end)."""
    out = []
    for i in ctx.dol.disasm(start, end=end):
        a = i.a
        hint = ""
        pats = []
        if i.kind in ("load", "store"):
            base = hook_ctx.get("r%d" % a["ra"])
            bt = _ptr_target(base.ctype) if base else None
            if a["ra"] == 1:
                info = hook_ctx.get("sp+0x%X" % a["d"])
                hint = ("local %s (%s)" % (info.name, info.note)) if info else "stack slot sp+0x%X" % a["d"]
                if info and info.name != "saved_lr":
                    pats.append(info.name.lstrip("&"))
                elif info:
                    pats.append("return")
            elif bt:
                rows = ctx.layouts.best_field(bt, a["d"], i.width, a["fp"], func_name)
                if rows:
                    s, path, ct, kind, f = rows[0]
                    hint = "%s->%s" % (base.name, path) + (" (store)" if i.kind == "store" else "")
                    last = path.split(".")[-1].split("[")[0]
                    src = hook_ctx.get("r%d" % a["rs"]) if i.kind == "store" else None
                    if src is not None and src.ctype == "const":
                        pats.append("%s = %s" % (last, src.name))  # `x44 = 3`: the stored constant pins the line
                        hint += " = %s" % src.name
                    pats.append(last)
                    if "." in path:
                        pats.append(".".join(path.split(".")[-2:]).split("[")[0])
                else:
                    hint = "%s+0x%X (no field)" % (base.name, a["d"])
            elif a["ra"] in (13, 2):
                sda = ctx.sda13 if a["ra"] == 13 else ctx.sda2
                if sda:
                    d = ctx.syms.data_at((sda + a["d"]) & 0xFFFFFFFF)
                    if d:
                        hint = "global %s%s" % (d[0], "+0x%X" % d[2] if d[2] else "")
                        if not d[0].startswith("@"):
                            pats.append(d[0])
        elif i.kind == "branch" and a["lk"]:
            n = ctx.syms.name(a["target"])
            if n:
                hint = "call %s" % n
                pats.append(n)
        elif i.kind == "cmp" and "simm" in a and abs(a["simm"]) > 1:
            pats.append(str(a["simm"]))
        elif i.op == "li" and abs(a["simm"]) > 1:
            pats.append(str(a["simm"]))
        out.append((i.addr, fmt(i), hint, pats))
    return out


def anchor_candidates(syms, func_name, hints, window=2):
    src = find_function_source(syms, func_name)
    if not src:
        return None, []
    rel, s0, e0, lines = src
    pats = []
    for addr, txt, hint, p in hints:
        for x in p:
            if x not in pats:
                pats.append(x)
    if pats == ["return"]:
        return (rel, s0, e0, pats), [(1, 1, e0, "} /* end of %s: the hook is its epilogue */" % func_name)]
    scored = []
    for k, ln in enumerate(lines):
        own = {x for x in pats if re.search(r"(?<!\w)%s\b" % re.escape(x), ln)}
        if not own:
            continue
        hit = set()
        for j in range(max(0, k - window), min(len(lines), k + window + 1)):
            for x in pats:
                if re.search(r"(?<!\w)%s\b" % re.escape(x), lines[j]):
                    hit.add(x)
        scored.append((len(hit), len(own), s0 + k, ln.strip()))
    scored.sort(key=lambda r: (-r[0], -r[1], r[2]))
    best = scored[0][0] if scored else 0
    top = [r for r in scored if r[0] == best][:6]
    # a span: every call of the replaced range found exactly once -> the statements from the first to the last
    calls = [x for addr, txt, hint, p in hints if hint.startswith("call ") for x in p]
    if len(calls) >= 2:
        where = {}
        for c in calls:
            ls = [s0 + k for k, ln in enumerate(lines) if re.search(r"(?<!\w)%s\s*\(" % re.escape(c), ln)]
            if len(ls) != 1:
                where = None
                break
            where[c] = ls[0]
        if where:
            lo, hi = min(where.values()), max(where.values())
            return (rel, s0, e0, pats), [(len(calls), 1, lo, "%s .. %s (span %d-%d: every call of the replaced range found once)" % (lines[lo - s0].strip(), lines[hi - s0].strip(), lo, hi))]
    return (rel, s0, e0, pats), top
