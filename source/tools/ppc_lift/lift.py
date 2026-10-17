#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""lift.py -- Gecko code -> C for the melee-pc x64 port, semi-automatic. Own code (agent:ppc-lifter), MeleeTerraria.

usage (Git Bash on Windows, Python 3; run with -I):
  python -I tools/ppc_lift/lift.py --ini <GALE01r2.ini> --dol <main.dol> --src <melee-pc root> \
      --symbols <symbols.txt> [--link <melee.link>] --cache <dir> --out <dir> [--all-required] [addr ...]

Inputs are read only: the lab's Gecko .ini, the user's own main.dol (extracted by tools of earlier agents, never
written here), the port tree (headers and .c for names, prototypes and GameCube offsets), doldecomp's public
symbols.txt (names, sizes, sections) and m-ex's public melee.link (optional, for the m-ex report).
For every C2/04 code requested it writes <out>/<hook>.md: the disassembly, what the registers hold at the hook
(two independent sources), the lifted C, the exits (which retail instructions the block skips), the REVIEW list,
the anchor candidates in the decomp's C and the automatic/review counts; plus <out>/summary.md.
"""
import argparse
import os
import pickle
import re
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ppc_lift import gecko, dol, symbols, layout, lifter, context, anchor  # noqa: E402
from ppc_lift.ppcdec import fmt  # noqa: E402


def load_cached(cache, key, make):
    p = os.path.join(cache, key + ".pkl") if cache else None
    if p and os.path.exists(p):
        return pickle.load(open(p, "rb"))
    obj = make()
    if p:
        os.makedirs(cache, exist_ok=True)
        pickle.dump(obj, open(p, "wb"))
    return obj


def code_name(c):
    n = c.name.split("#")[-1].strip()
    n = n.split("/")[-1].replace(".asm", "").replace(" ", "_")
    return re.sub(r"[^A-Za-z0-9_.-]", "_", n) or "code"


def lift_one(ctx, root, c, out_dir):
    hook = c.addr
    fa = ctx.syms.func_at(hook)
    func = fa[0] if fa else None
    md = []
    md.append("# %s\n" % c.name)
    md.append("- Gecko: `%02X%07X` (%s), ini línea %d, sección `%s`" % (c.type_byte, hook & 0x01FFFFFF, c.kind, c.line, c.section))
    md.append("- Gancho: `0x%08X`" % hook + (" = `%s` + 0x%X (tamaño 0x%X, `%s`)" % (fa[0], fa[3], fa[2], fa[4]) if fa else " (función no resuelta)"))
    retail = ctx.dol.insn(hook)
    md.append("- Instrucción retail sustituida: `%s`" % (fmt(retail) if retail else "?"))
    result = dict(code=c, func=func, hook=hook, stats=None, reviews=[], anchors=None, lifted=None, auto_pct=None, notes=[])
    if c.kind == gecko.WRITE32:
        w = c.words[0]
        from ppc_lift.ppcdec import decode
        ni = decode(w, hook)
        md.append("- Escritura 04: la palabra pasa a `%08X` = `%s`" % (w, fmt(ni)))
        stack = anchor.stack_names(ctx, ctx.syms, fa[0], fa[1], fa[1] + fa[2]) if fa and fa[2] else {}
        hook_ctx, notes, flow, shape = context.hook_context(ctx, hook, {}, stack=stack)
        hook_ctx["__func__"] = context.RegInfo("__func__", func or "", "", "")
        hints = anchor.retail_hints(ctx, hook_ctx, hook, hook + 4, func)
        md.append("\n## Qué hacía la retail\n")
        for addr, txt, hint, pats in hints:
            md.append("- `%08X: %s`  %s" % (addr, txt, hint))
        md.append("\n## Contexto de registros (flujo retail, lineal)\n")
        for r in sorted(hook_ctx, key=lambda x: (x[0], int(x[1:]) if x[1:].isdigit() else 0)):
            if re.match(r"^[rf]\d+$", r):
                i = hook_ctx[r]
                md.append("- `%s` = `%s` : `%s` (%s)" % (r, i.name, i.ctype, i.source))
        src, cands = anchor.anchor_candidates(ctx.syms, func, hints) if func else (None, [])
        result["anchors"] = (src, cands)
        md.append("\n## Ancla en el C del decomp\n")
        if src:
            md.append("- Función `%s` en `%s:%d-%d`; patrones: %s" % (func, src[0], src[1], src[2], ", ".join("`%s`" % p for p in src[3])))
            for sc, own, ln, text in cands:
                md.append("- línea %d (%d patrones): `%s`" % (ln, sc, text))
        else:
            md.append("- no encontrada")
        if ni.op == "nop":
            md.append("\n## C propuesto\n\n`nop` sobre `%s`: quitar la sentencia ancla (o su efecto) de la función; la etiqueta deja el resto intacto.\n" % fmt(retail))
            result["auto_pct"] = 100 if len(cands) == 1 else 50
        else:
            md.append("\n## C propuesto\n\nSustituir la sentencia ancla por el equivalente de `%s` (REVIEW).\n" % fmt(ni))
            result["auto_pct"] = 50
        result["stats"] = dict(insns=1, lifted=1, review=0, prologue=0, data_words=0, nops=0)
        open(os.path.join(out_dir, "%08X_%s.md" % (hook, code_name(c))), "w", encoding="utf-8").write("\n".join(md) + "\n")
        return result
    if c.kind != gecko.C2:
        md.append("- tipo %02X: no es código; no se traduce" % c.type_byte)
        open(os.path.join(out_dir, "%08X_%s.md" % (hook, code_name(c))), "w", encoding="utf-8").write("\n".join(md) + "\n")
        result["stats"] = dict(insns=0, lifted=0, review=0, prologue=0, data_words=0, nops=0)
        return result
    # pass 1: flow-only context, collect the block's accesses and derived registers
    stack = anchor.stack_names(ctx, ctx.syms, fa[0], fa[1], fa[1] + fa[2]) if fa and fa[2] else {}
    hook_ctx, notes, flow, shape = context.hook_context(ctx, hook, {}, stack=stack)
    hook_ctx["__func__"] = context.RegInfo("__func__", func or "", "", "")
    L1 = lifter.lift_block(ctx, c.words, hook, hook_ctx, name=code_name(c))
    # pass 2: merged context (flow + access shape + chains)
    hook_ctx, notes, flow, shape = context.hook_context(ctx, hook, L1.accesses, derived=L1.derived, stack=stack)
    hook_ctx["__func__"] = context.RegInfo("__func__", func or "", "", "")
    L = lifter.lift_block(ctx, c.words, hook, hook_ctx, name=code_name(c))
    result["lifted"] = L
    result["notes"] = notes
    # ---- report
    md.append("- Instrucciones del bloque: %d palabras (%d líneas Gecko), %d de datos incrustados" % (len(c.words), c.nlines, L.stats["data_words"]))
    md.append("\n## Desensamblado\n\n```")
    for k, w in enumerate(c.words):
        off = k * 4
        i = lifter.decode(w, off)
        tag = "data" if any(o == off for o, _ in L.data_words) else ""
        md.append("+%03X: %08X  %-40s %s" % (off, w, fmt(i) if not tag else ".word", tag))
    md.append("```")
    md.append("\n## Contexto de registros en el gancho\n")
    md.append("| reg | nombre | tipo | fuente |\n|---|---|---|---|")
    for r in sorted(hook_ctx, key=lambda x: (x[0], int(x[1:]) if x[1:].isdigit() else 0)):
        if re.match(r"^[rf]\d+$", r) and (r in L.accesses or r in flow or r in L.derived):
            i = hook_ctx[r]
            md.append("| `%s` | `%s` | `%s` | %s%s |" % (r, i.name, i.ctype, i.source, ("; " + i.note) if i.note and i.ctype != "const" else ""))
    for key, i in hook_ctx.items():
        if key.startswith("sp+"):
            md.append("| `%s` | `%s` | pila retail | %s |" % (key, i.name, i.note))
    if shape:
        md.append("\nForma de los accesos del bloque (offset, anchura) por registro base y structs que los explican:\n")
        for r, rows in shape.items():
            md.append("- `%s`: %s -> %s" % (r, ", ".join("+0x%X/%d" % a for a in L.accesses[r][:8]), ", ".join("%s %d/%d" % x for x in rows[:3]) or "ninguno"))
    for n in notes:
        md.append("- %s" % n)
    md.append("\n## C generado\n\n```c")
    md.append("/* %s: Gecko C2 at 0x%08X in %s. Generated by tools/ppc_lift (REVIEW markers: %d). */" % (code_name(c), hook, func or "?", len(L.reviews)))
    if L.data_words:
        md.append("static const u32 lift_data_words[] = { /* block data +0x%X..+0x%X */" % (L.data_words[0][0], L.data_words[-1][0]))
        row = []
        for off, w in L.data_words:
            row.append("0x%08X" % w)
            if len(row) == 8:
                md.append("    " + ", ".join(row) + ",")
                row = []
        if row:
            md.append("    " + ", ".join(row) + ",")
        md.append("};")
        md.append("#define lift_data ((const u8*) lift_data_words - 0x%X)" % L.data_words[0][0])
    for s, L2 in L.subs:
        md.append("static void %s_sub_%X(void) /* REVIEW: live-in registers are its parameters */" % (code_name(c), s))
        md.append("{")
        for d in L2.decls:
            md.append("    " + d)
        for ln in L2.c_lines:
            md.append(("    " + ln) if not ln.endswith(":;") else ln)
        md.append("}")
    md.append("{")
    for d in L.decls:
        md.append("    " + d)
    for ln in L.c_lines:
        md.append(("    " + ln) if not ln.endswith(":;") else ln)
    md.append("}")
    md.append("```")
    # exits
    md.append("\n## Salidas y rango retail sustituido\n")
    md.append("- Fin del bloque: la retail sigue en `0x%08X` (`%s`)" % (hook + 4, fmt(ctx.dol.insn(hook + 4)) if ctx.dol.insn(hook + 4) else "?"))
    resume_max = hook + 4
    for off, kind, target, where in L.exits:
        md.append("- `+0x%X` %s -> `0x%08X` = %s" % (off, kind, target, where))
        if target > hook and target - hook < 0x400:
            resume_max = max(resume_max, target)
    hints = anchor.retail_hints(ctx, hook_ctx, hook, resume_max, func)
    md.append("\nInstrucciones retail de `[0x%08X, 0x%08X)` que el bloque sustituye (la primera siempre; las demás sólo si salta por encima):\n" % (hook, resume_max))
    for addr, txt, hint, pats in hints:
        md.append("- `%08X: %-32s` %s" % (addr, txt, hint))
    resupplied = []
    rw = ctx.dol.word(hook)
    for k, w in enumerate(c.words):
        if w == rw and rw != 0x60000000:
            resupplied.append(k * 4)
    md.append("\n- La instrucción sustituida (`%s`) %s" % (fmt(retail) if retail else "?", ("se repite dentro del bloque en +0x%X: su efecto se conserva" % resupplied[0]) if resupplied else "NO se repite en el bloque: su efecto desaparece (o el bloque lo rehace de otra forma)"))
    # anchor
    src, cands = anchor.anchor_candidates(ctx.syms, func, hints) if func else (None, [])
    result["anchors"] = (src, cands)
    md.append("\n## Ancla en el C del decomp\n")
    if src:
        md.append("- `%s` en `%s:%d-%d`; patrones: %s" % (func, src[0], src[1], src[2], ", ".join("`%s`" % p for p in src[3]) or "ninguno"))
        if cands:
            for sc, own, ln, text in cands:
                md.append("- línea %d (%d patrones en ±2 líneas): `%s`" % (ln, sc, text))
            md.append("- veredicto: %s" % ("**automática** (una candidata)" if len(cands) == 1 else "**REVIEW** (%d candidatas)" % len(cands)))
        else:
            md.append("- sin candidatas: ancla manual")
    else:
        md.append("- función no encontrada en `src/`: ancla manual")
    # reviews and stats
    md.append("\n## REVIEW (%d)\n" % len(L.reviews))
    seen_rev = set()
    for off, t in L.reviews:
        key = (off, t)
        if key in seen_rev:
            continue
        seen_rev.add(key)
        md.append("- `+0x%X`: %s" % (off, t) if off is not None else "- (entrada): %s" % t)
    for n in notes:
        md.append("- %s" % n)
    S = L.stats
    body = S["insns"] - S["prologue"] - S["nops"]
    auto = max(0, body - S["review"])
    pct = (100.0 * auto / body) if body else 0.0
    result["stats"] = S
    result["auto_pct"] = pct
    result["reviews"] = L.reviews
    md.append("\n## Cuenta\n")
    md.append("- instrucciones: %d; prólogo/epílogo de las macros: %d; nop/datos/terminador: %d; traducidas sin marca: %d; con marca REVIEW en la propia instrucción: %d" % (S["insns"], S["prologue"], S["nops"], auto, S["review"]))
    md.append("- automático: **%.0f %%** de las %d instrucciones de cuerpo; marcas REVIEW totales (incluidas elecciones de unión, precisión y llamadas): %d; ancla: %s" % (pct, body, len(L.reviews), "automática" if cands and len(cands) == 1 else ("REVIEW" if cands else "manual")))
    open(os.path.join(out_dir, "%08X_%s.md" % (hook, code_name(c))), "w", encoding="utf-8").write("\n".join(md) + "\n")
    cpath = os.path.join(out_dir, "%08X_%s.c" % (hook, code_name(c)))
    with open(cpath, "w", encoding="utf-8") as f:
        f.write("/* %s: Gecko C2 at 0x%08X in %s. Generated by tools/ppc_lift/lift.py: REVIEW before compiling. */\n" % (code_name(c), hook, func or "?"))
        for d in L.decls:
            f.write(d + "\n")
        for ln in L.c_lines:
            f.write(ln + "\n")
    return result


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ini", required=True)
    ap.add_argument("--dol", required=True)
    ap.add_argument("--src", required=True, help="melee-pc root (src/ and build-win/ inside)")
    ap.add_argument("--symbols", required=True)
    ap.add_argument("--link", default=None)
    ap.add_argument("--cache", default=None)
    ap.add_argument("--out", required=True)
    ap.add_argument("--all-required", action="store_true", help="every C2/04 code of the $Required sections")
    ap.add_argument("addrs", nargs="*")
    args = ap.parse_args()
    t0 = time.time()
    syms = load_cached(args.cache, "syms", lambda: symbols.Symbols(args.src, args.symbols, args.link))
    lays = load_cached(args.cache, "layouts", lambda: layout.Layouts(args.src))
    D = dol.Dol(args.dol)
    ctx = lifter.Ctx(D, syms, lays)
    print("loaded: %d protos, %d symbols, %d structs, sda r2=%08X r13=%08X (%.1fs)" % (len(syms.protos), len(syms.sym), len(lays.structs), ctx.sda2 or 0, ctx.sda13 or 0, time.time() - t0))
    codes = gecko.read_ini(args.ini)
    want = []
    if args.all_required:
        want = [c for c in codes if c.section.startswith("Required") and c.kind in (gecko.C2, gecko.WRITE32)]
    for a in args.addrs:
        hits = gecko.find(codes, int(a, 16))
        if not hits:
            print("no code at %s" % a)
        want += hits
    os.makedirs(args.out, exist_ok=True)
    rows = []
    for c in want:
        try:
            r = lift_one(ctx, args.src, c, args.out)
        except Exception as e:  # keep going: the summary says which failed
            import traceback
            traceback.print_exc()
            rows.append((c, None, "ERROR %s" % e))
            continue
        rows.append((c, r, ""))
        S = r["stats"] or {}
        print("%08X %-48s %s insns=%s review=%s auto=%s%% anchor=%s" % (c.addr, code_name(c)[:48], r["func"], S.get("insns"), len(r["reviews"]), ("%.0f" % r["auto_pct"]) if r["auto_pct"] is not None else "-", (len(r["anchors"][1]) if r["anchors"] and r["anchors"][1] else 0)))
    with open(os.path.join(args.out, "summary.md"), "w", encoding="utf-8") as f:
        f.write("| gancho | código | función | instr. | REVIEW | automático | ancla |\n|---|---|---|---|---|---|---|\n")
        for c, r, err in rows:
            if r is None:
                f.write("| %08X | %s | | | | %s | |\n" % (c.addr, code_name(c), err))
                continue
            S = r["stats"] or {}
            nc = len(r["anchors"][1]) if r["anchors"] and r["anchors"][1] else 0
            f.write("| %08X | %s | %s | %s | %d | %s | %s |\n" % (c.addr, code_name(c), r["func"] or "?", S.get("insns", 0), len(r["reviews"]), ("%.0f %%" % r["auto_pct"]) if r["auto_pct"] is not None else "-", "auto" if nc == 1 else ("%d cand." % nc if nc else "manual")))
    print("wrote %s (%.1fs)" % (args.out, time.time() - t0))


if __name__ == "__main__":
    main()
