# SPDX-License-Identifier: GPL-3.0-or-later
"""layout.py -- GameCube struct layouts from the decomp headers. Own code (agent:ppc-lifter).

The port's headers annotate fields with their GameCube offsets: `/* +2C */ void* user_data;` inside HSD_GObj,
`/* fp+1830 */ float x1830_percent;` inside Fighter (and inside every `ftXx_MotionVars` union of
ft/kinds/*/types.h, whose offsets are absolute from the Fighter), bitfields as `/* fp+594:1 */`, and unnamed fields
whose NAME carries the offset (`xDA8_short`, `x518`). Nothing here reads the x64 layout: that is the point. The
lifter asks `lookup(type, offset, width)` and gets the field PATHS (`mv.co.unk_deadup.x4C`) that live at that
GameCube offset; several paths mean a union view and need a choice (REVIEW).
"""
import os
import re

__all__ = ["Layouts", "Field"]

ANNOT = re.compile(r"^\s*/\*\s*(fp\+|ip\+|gp\+|\+|0x)?([0-9A-Fa-f]+)(?::(\d+))?\s*\*/\s*")
OPEN = re.compile(r"^\s*(typedef\s+)?(struct|union)(\s+DISC_STRUCT)?(\s+[A-Za-z_]\w*)?\s*\{\s*$")
CLOSE = re.compile(r"^\s*\}\s*([^;]*);\s*$")
FIELD = re.compile(r"^\s*(.+?)\s*;\s*(?://.*|/\*.*)?$")
DECL = re.compile(r"^(.*?)\s*\b([A-Za-z_]\w*)\s*(\[[^\]]*\](?:\[[^\]]*\])?)?\s*(?::\s*(\d+))?$")
SIZES = {"u8": 1, "s8": 1, "char": 1, "bool": 1, "u16": 2, "s16": 2, "short": 2, "u32": 4, "s32": 4, "int": 4,
         "unsigned": 4, "float": 4, "f32": 4, "enum_t": 4, "u64": 8, "s64": 8, "f64": 8, "double": 8,
         "Vec3": 12, "Vec": 12, "Vec2": 8, "DiscVec3": 12, "DiscVec2": 8, "IntVec2": 8, "S32Vec2": 8,
         "U8Vec2": 2, "Quaternion": 16, "Mtx": 48, "Mtx44": 64, "size_t": 4, "long": 4}
COMPONENTS = {"Vec3": ("x", "y", "z"), "Vec": ("x", "y", "z"), "DiscVec3": ("x", "y", "z"), "Vec2": ("x", "y"),
              "DiscVec2": ("x", "y"), "IntVec2": ("x", "y"), "S32Vec2": ("x", "y"), "Quaternion": ("x", "y", "z", "w")}


class Field:
    __slots__ = ("off", "bit", "path", "ctype", "size", "array", "bitw", "file")

    def __init__(self, off, bit, path, ctype, size, array, bitw, file):
        self.off, self.bit, self.path, self.ctype, self.size, self.array, self.bitw, self.file = off, bit, path, ctype, size, array, bitw, file

    def __repr__(self):
        return "%s@+%X %s %s" % (self.path, self.off, self.ctype, self.array or "")


def ctype_size(ct):
    ct = ct.replace("const ", "").replace("volatile ", "").replace("struct ", "").replace("union ", "").replace("enum ", "").strip()
    if "*" in ct or ct.startswith("DISC_PTR") or "(" in ct:
        return 4
    ct = ct.split()[-1] if ct.split() else ct
    return SIZES.get(ct, 4 if ct.endswith(("Kind", "Id", "State", "Flags", "Mode", "_t")) else None)


class Layouts:
    def __init__(self, src_root):
        self.root = src_root
        self.structs = {}      # type name -> [Field]
        self.alias = {}        # typedef alias -> type name
        self.enums = {}        # enum type -> {value: name}
        self.enum_names = {}   # name -> value
        self.fighter = []      # Fighter fields including the kinds' fp+ views (paths from the Fighter)
        self.sizes = {}        # type -> size from ASSERT_SIZE / DISC_ASSERT_SIZE
        self.defines = {}      # file -> [(name, value)] for `#define NAME (1 << n)` / hex constants
        self._mv_member_of = {}  # 'ftCommon_MotionVars' -> 'co'
        for base in ("src/melee", "src/sysdolphin", "src/dolphin", "src/sdk_include"):
            d = os.path.join(src_root, base)
            if os.path.isdir(d):
                for dp, dn, fn in os.walk(d):
                    for f in fn:
                        if f.endswith(".h"):
                            self._parse_file(os.path.join(dp, f))
        self._finish_fighter()
        self._fill_neighbours()
        self.struct_file = {}
        for tname, fs in self.structs.items():
            if fs:
                self.struct_file[tname] = fs[0].file.split("#")[0]

    # ------------------------------------------------------------------ parsing
    def _parse_file(self, path):
        try:
            lines = open(path, encoding="utf-8", errors="replace").read().split("\n")
        except OSError:
            return
        rel = os.path.relpath(path, self.root).replace("\\", "/")
        stack = []  # each: dict(kind, name, fields: [Field], fp: bool)
        in_enum = None
        enum_val = 0
        i = 0
        while i < len(lines):
            ln = lines[i].rstrip()
            i += 1
            s = ln.strip()
            msz = re.match(r"^(?:DISC_)?ASSERT_SIZE\(\s*(?:struct\s+|union\s+)?([A-Za-z_]\w*)\s*,\s*(0x[0-9A-Fa-f]+|\d+)\s*\)", s)
            if msz:
                self.sizes[msz.group(1)] = int(msz.group(2), 0)
                continue
            md = re.match(r"^#define\s+([A-Z][A-Z0-9_]+)\s+\(?\s*(?:(1|1u|1U)\s*<<\s*(\d+)|(0x[0-9A-Fa-f]+))\s*\)?\s*(?://.*|/\*.*)?$", s)
            if md:
                val = (1 << int(md.group(3))) if md.group(3) else int(md.group(4), 16)
                self.defines.setdefault(rel, []).append((md.group(1), val))
                continue
            mt = re.match(r"^typedef\s+(?:struct\s+|union\s+)?([A-Za-z_]\w*)\s+([A-Za-z_]\w*)\s*;", s)
            if mt and not stack:
                self.alias.setdefault(mt.group(2), mt.group(1))  # `typedef struct HSD_GObj Fighter_GObj;`
                continue
            # a declaration split over lines: `/* fp+C */ u8` + `player_idx; ///< ...`
            if stack and in_enum is None and ANNOT.match(ln) and ";" not in ln and "{" not in ln and "}" not in ln:
                k = i
                while k < len(lines) and ";" not in lines[k] and "{" not in lines[k] and "}" not in lines[k] and k < i + 3:
                    k += 1
                if k < len(lines) and ";" in lines[k]:
                    ln = ln + " " + " ".join(x.strip() for x in lines[i:k + 1])
                    i = k + 1
                    s = ln.strip()
            if in_enum is not None:
                if s.startswith("}"):
                    m = re.match(r"^\}\s*([A-Za-z_]\w*)?\s*;", s)
                    if m and m.group(1):
                        self.enums[m.group(1)] = dict(in_enum)
                    in_enum = None
                    continue
                m = re.match(r"^([A-Za-z_]\w*)\s*(?:=\s*(-?0x[0-9A-Fa-f]+|-?\d+))?\s*,?", s)
                if m and not s.startswith(("/", "*", "#")):
                    if m.group(2):
                        enum_val = int(m.group(2), 0)
                    in_enum[enum_val] = m.group(1)
                    self.enum_names[m.group(1)] = enum_val
                    enum_val += 1
                continue
            me = re.match(r"^(typedef\s+)?enum(\s+[A-Za-z_]\w*)?\s*\{\s*$", s)
            if me:
                in_enum = {}
                enum_val = 0
                if me.group(2):
                    self.enums[me.group(2).strip()] = in_enum
                continue
            # a leading `/* +NN */` / `/* fp+NNNN */` annotation, if any
            ma_ = ANNOT.match(ln)
            pref = offs = bit = None
            body = ln
            if ma_:
                pref, offs, bit = ma_.group(1), ma_.group(2), ma_.group(3)
                body = ln[ma_.end():]
            s = body.strip()
            mo = OPEN.match(body)
            if mo:
                stack.append(dict(kind=mo.group(2), name=(mo.group(4) or "").strip() or None, fields=[], typedef=bool(mo.group(1)), off=(int(offs, 16) if offs else None), fp=(pref == "fp+")))
                continue
            mc = CLOSE.match(ln)
            if mc and stack:
                scope = stack.pop()
                tail = mc.group(1).strip()
                names = [t.strip() for t in tail.split(",") if t.strip()] if tail else []
                if scope["name"]:
                    self.structs.setdefault(scope["name"], []).extend(scope["fields"])
                    for n in names:
                        n = n.strip("* ")
                        if scope["typedef"] or not stack:
                            self.alias[n] = scope["name"]
                if stack:
                    parent = stack[-1]
                    if scope["typedef"] and not names:
                        continue
                    members = names if names and not scope["typedef"] else ([] if scope["typedef"] else [""])
                    if not names:
                        members = [""]
                    for mem in members:
                        mem = mem.strip("* ")
                        arr = ""
                        ma = re.match(r"^([A-Za-z_]\w*)(\[.*\])$", mem)
                        if ma:
                            mem, arr = ma.group(1), ma.group(2)
                        for f in scope["fields"]:
                            p = (mem + "." + f.path) if mem else f.path
                            parent["fields"].append(Field(f.off, f.bit, p, f.ctype, f.size, f.array, f.bitw, f.file))
                        if scope["name"] and mem:
                            parent["fields"].append(Field(None, None, mem, scope["name"], None, arr, None, rel))
                elif scope["name"] is None and names:
                    for n in names:
                        self.structs.setdefault(n.strip("* "), []).extend(scope["fields"])
                continue
            if not stack:
                continue
            if not s or s.startswith(("/", "*", "#", "}")):
                continue
            mf = FIELD.match(body)
            if not mf:
                continue
            if "(" in s and ")" in s and "DISC_PTR" not in s and "*" not in s.split("(")[0] and "ASSERT" in s:
                continue
            decl = mf.group(1)
            decl = re.sub(r"///?.*$", "", decl).strip()
            if decl.startswith(("ASSERT_", "DISC_ASSERT")):
                continue
            if not decl or decl.startswith(("return", "if", "else", "for", "while", "typedef", "static", "extern", "#")):
                continue
            # several declarators: `union ftCaptain_MotionVars ca, gn;`
            parts = [p.strip() for p in re.split(r",(?![^\[]*\])", decl)]
            base_type = None
            for k, p in enumerate(parts):
                if k and base_type is None:
                    break
                md = DECL.match(p if k == 0 else (base_type + " " + p))
                if not md:
                    continue
                ct, name, arr, bw = md.group(1).strip(), md.group(2), md.group(3), md.group(4)
                if k == 0:
                    base_type = ct
                if not ct or name in ("struct", "union"):
                    continue
                off = None
                is_fp = (pref == "fp+")
                if offs is not None:
                    off = int(offs, 16)
                else:
                    mx = re.match(r"^x([0-9A-F]{1,4})(?:_|$)", name)
                    if mx:
                        off = int(mx.group(1), 16)
                size = ctype_size(ct)
                fld = Field(off, int(bit) if bit else None, name, ct, size, arr, int(bw) if bw else None, rel)
                fld_fp = is_fp
                stack[-1]["fields"].append(fld)
                if fld_fp:
                    stack[-1].setdefault("fp_fields", []).append(fld)
                    fld.file = rel + "#fp"

    def _finish_fighter(self):
        # Fighter: its own fields (fp+ annotated) plus the kinds' MotionVars unions, prefixed mv.<member>
        fighter = self.structs.get("Fighter", [])
        mv_types = {}
        for f in fighter:
            if f.path.startswith("mv.") and f.path.count(".") == 1 and f.ctype.split()[-1] in self.structs:
                mv_types[f.ctype.split()[-1]] = f.path
        out = []
        for f in fighter:
            if f.off is not None:
                out.append(f)
        for tname, prefix in mv_types.items():
            for f in self.structs.get(tname, []):
                if f.off is not None and f.file.endswith("#fp"):
                    out.append(Field(f.off, f.bit, prefix + "." + f.path, f.ctype, f.size, f.array, f.bitw, f.file))
        # a `fp+` annotation anywhere inside Fighter's own nested members is already absolute
        self.fighter = out

    # ------------------------------------------------------------------ queries
    def canon(self, tname):
        t = tname.replace("struct ", "").replace("union ", "").replace("const ", "").strip(" *")
        seen = set()
        while t in self.alias and t not in seen:
            seen.add(t)
            t = self.alias[t]
        return t

    def fields_of(self, tname):
        t = self.canon(tname)
        if t == "Fighter":
            return self.fighter
        return [f for f in self.structs.get(t, []) if f.off is not None]

    def size_of(self, tname):
        t = self.canon(tname)
        if t in self.sizes:
            return self.sizes[t]
        fs = self.fields_of(t)
        if fs:
            return max((f.off or 0) + (f.size or 4) for f in fs)
        return None

    def lookup(self, tname, off, width=None, _depth=0):
        """Candidates [(path, ctype, exact_or_component, Field)] for the field at GameCube offset off.
        Nested structs are entered (`fall_common.x554`); a struct whose annotations are absolute in its parent
        (FallCommon: +520..+564 although it starts at 0) is rebased by its first offset."""
        res = self._lookup1(tname, off, width)
        if not res and _depth < 3:
            fs = self.fields_of(tname)
            mn = min((f.off for f in fs if f.off is not None), default=0)
            if mn and off + mn <= max((f.off for f in fs if f.off is not None), default=0):
                res = [(p, c, k + "/rebased-0x%X" % mn, f) for p, c, k, f in self._lookup1(tname, off + mn, width)]
            if not res:
                for f in fs:
                    if f.off is None or f.array:
                        continue
                    ct = self.canon(f.ctype)
                    if ct in self.structs and ct != self.canon(tname) and "*" not in f.ctype and "DISC_PTR" not in f.ctype:
                        sz = self.size_of(ct) or 0
                        if f.off <= off < f.off + sz:
                            for p, c, k, g in self.lookup(ct, off - f.off, width, _depth + 1):
                                res.append((f.path + "." + p, c, k, g))
        return res

    def _lookup1(self, tname, off, width=None):
        res = []
        for f in self.fields_of(tname):
            if f.off == off and (f.bit is None):
                res.append((f.path, f.ctype, "exact", f))
            elif f.off is not None and f.off < off and f.size and f.ctype in COMPONENTS and off - f.off < f.size:
                comp = COMPONENTS[f.ctype]
                k = (off - f.off) // 4
                if k < len(comp) and (off - f.off) % 4 == 0:
                    res.append((f.path + "." + comp[k], "float" if f.ctype not in ("IntVec2", "S32Vec2") else "s32", "component", f))
            elif f.off is not None and f.off == off and f.bit is not None:
                res.append((f.path, f.ctype, "bitfield", f))
            elif f.off is not None and f.array and f.off <= off and f.size and f.size <= 2:
                # byte/short arrays (pads): off inside the array
                ma = re.match(r"^\[(.*)\]$", f.array)
                try:
                    n = eval(ma.group(1), {"__builtins__": {}}, {}) if ma else None
                except Exception:
                    n = None
                if n and off < f.off + n * f.size:
                    res.append((f.path + "[%d]" % ((off - f.off) // f.size), f.ctype, "array", f))
        # de-duplicate by path
        seen, uniq = set(), []
        for r in res:
            if r[0] not in seen:
                seen.add(r[0])
                uniq.append(r)
        return uniq

    @staticmethod
    def name_tokens(func_name):
        """'ftCo_DeadUpFall_Phys' -> {'co','dead','up','fall','phys','deadup','upfall','deadupfall',...}"""
        s = re.sub(r"^ft", "", func_name or "")
        toks = [t.lower() for t in re.findall(r"[A-Z][a-z0-9]*|[a-z0-9]+", s.replace("_", " ")) if t]
        out = set()
        for i in range(len(toks)):
            acc = ""
            for j in range(i, min(len(toks), i + 4)):
                acc += toks[j]
                out.add(acc)
        return out

    def best_field(self, tname, off, width, is_fp, func_name=None):
        """Rank the candidates at (tname, off): [(score, path, ctype, kind, Field)], best first, by
        type compatibility with the access (float/width), by the motion-state view named like the function
        (unk_deadup for DeadUpFall), and against pads / the raw byte view."""
        cands = self.lookup(tname, off, width)
        if not cands:
            return []
        toks = self.name_tokens(func_name) if func_name else set()
        rows = []
        for path, ct, kind, f in cands:
            s = 0
            sz = ctype_size(ct)
            fl = ct.replace("const ", "") in ("float", "f32", "double", "f64")
            if is_fp and fl:
                s += 3
            elif not is_fp and not fl and sz == width:
                s += 3
            elif not is_fp and fl and width == 4:
                s += 1  # integer store of 0 to a float word
            if sz and width and sz != width and not ("component" in kind):
                s -= 1
            if "pad" in path.lower() or path.startswith("mv._") or "._" in path:
                s -= 2
            parts = [p.replace("unk_", "").lower() for p in path.split(".")]
            if any(p in toks for p in parts if len(p) > 2):
                s += 4
            if ".co." in "." + path + ".":
                s += 1
            if kind.startswith("exact"):
                s += 1
            rows.append((s, path, ct, kind, f))
        rows.sort(key=lambda r: -r[0])
        return rows

    def defines_for(self, tname, mask):
        """Names of the single-bit #defines of the struct's own header that make up `mask` exactly."""
        f = getattr(self, "struct_file", {}).get(self.canon(tname))
        if not f or f not in self.defines:
            return []
        names, rest = [], mask
        for name, val in self.defines[f]:
            if val & rest == val and val and (val & (val - 1)) == 0:
                names.append(name)
                rest &= ~val
        return names if rest == 0 and names else []

    def _fill_neighbours(self):
        """A field without an offset right before an annotated one, with a known size, sits just before it
        (Item.owner before x51C). Only one step back, only scalars and pointers."""
        for tname, fs in self.structs.items():
            for k in range(len(fs) - 1):
                f, g = fs[k], fs[k + 1]
                if f.off is None and g.off is not None and f.size and not f.array and f.bit is None and g.bit is None:
                    prev = fs[k - 1] if k else None
                    cand = g.off - f.size
                    if cand >= 0 and (prev is None or prev.off is None or prev.off < cand):
                        f.off = cand
                        f.file = (f.file or "") + "#neighbour"

    def bitfields(self, tname, off, mask):
        """Bitfield views at byte `off` whose GameCube bit position matches `mask` (MSB-first within the byte)."""
        res = []
        for f in self.fields_of(tname):
            if f.off == off and f.bit is not None and f.bitw:
                m = 0
                for b in range(f.bit, f.bit + f.bitw):
                    m |= 0x80 >> b
                if m == mask:
                    res.append(f.path)
        return res

    def score(self, tname, accesses):
        """How many (off, width) accesses land on an annotated field of tname."""
        n = 0
        for off, w in accesses:
            c = self.lookup(tname, off, w)
            if c:
                n += 1
        return n

    def enum_name(self, enum_type, value):
        e = self.enums.get(enum_type)
        if e and value in e:
            return e[value]
        return None
