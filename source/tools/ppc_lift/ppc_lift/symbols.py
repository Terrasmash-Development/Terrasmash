# SPDX-License-Identifier: GPL-3.0-or-later
"""symbols.py -- address <-> name maps. Own code (agent:ppc-lifter).

Three sources, merged:
  1. the decomp headers in the port tree (`/* 0D4CE8 */ void ftCo_DeadUpFall_Phys(Fighter_GObj*);` and
     `/* 4D6554 */ extern ftCommonData* p_ftCommonData;`): name + prototype/type, address = 0x80000000 | hex;
  2. doldecomp's config/GALE01/symbols.txt (public text): name, section, size, scope (sizes give the containing
     function of any address; .sdata/.sdata2 give the r13/r2 relative data);
  3. m-ex's MexTK/melee.link (public text): the 1.2k names MexTK links fighter code against (for the m-ex plan).
"""
import bisect
import os
import re

__all__ = ["Symbols", "Proto"]

PROTO = re.compile(r"/\*\s*([0-9A-Fa-f]{6})\s*\*/\s*(.*?)\b([A-Za-z_]\w*)\s*\(([^;{]*)\)\s*;")
ANYPROTO = re.compile(r"^((?:static\s+|inline\s+|extern\s+)*[A-Za-z_][\w\s\*]*?)\s*\b([A-Za-z_]\w*)\s*\(([^;{()]*)\)\s*[;{]", re.M)
GLOBAL = re.compile(r"/\*\s*([0-9A-Fa-f]{6})\s*\*/\s*(?:extern\s+|static\s+)?(.*?)\b([A-Za-z_]\w*)\s*(\[[^;]*\])?\s*;")
SYMLINE = re.compile(r"^(\S+) = (\.\w+):0x([0-9A-Fa-f]{8}); // (.*)$")


class Proto:
    __slots__ = ("name", "ret", "params", "file")

    def __init__(self, name, ret, params, file):
        self.name, self.ret, self.params, self.file = name, ret, params, file

    def __repr__(self):
        return "%s %s(%s)" % (self.ret, self.name, ", ".join(t for t, n in self.params))


def _split_params(s):
    s = s.strip()
    if s in ("", "void"):
        return []
    out = []
    depth = 0
    cur = ""
    for ch in s:
        if ch == "(":
            depth += 1
        if ch == ")":
            depth -= 1
        if ch == "," and depth == 0:
            out.append(cur.strip())
            cur = ""
        else:
            cur += ch
    out.append(cur.strip())
    res = []
    for p in out:
        if p == "...":
            res.append(("...", ""))
            continue
        m = re.match(r"^(.*?)\s*\b([A-Za-z_]\w*)\s*(\[[^\]]*\])?$", p)
        if m and not p.endswith("*") and m.group(1).strip() and not m.group(2) in ("struct", "union", "enum", "const", "unsigned", "signed"):
            res.append((m.group(1).strip() + (m.group(3) or ""), m.group(2)))
        else:
            res.append((p, ""))
    return res


class Symbols:
    def __init__(self, src_root=None, symbols_txt=None, melee_link=None):
        self.protos = {}      # addr -> Proto
        self.name_protos = {}  # name -> Proto (any prototype or definition, header or .c, with or without address)
        self.globals = {}     # addr -> (ctype, name)
        self.by_name = {}     # name -> addr
        self.sym = {}         # addr -> dict(name, section, size, kind, scope)
        self._starts = []
        self.link = {}        # addr -> name (melee.link)
        self.csrc = {}        # relpath -> text of every .c under src/melee and src/sysdolphin (for the anchor)
        if src_root:
            self._load_headers(src_root)
        if symbols_txt and os.path.exists(symbols_txt):
            self._load_symbols_txt(symbols_txt)
        if melee_link and os.path.exists(melee_link):
            for ln in open(melee_link, encoding="utf-8", errors="replace"):
                m = re.match(r"^([0-9A-Fa-f]{8}):(\S+)", ln.strip())
                if m:
                    self.link[int(m.group(1), 16)] = m.group(2)

    def _load_headers(self, root):
        for base in ("src/melee", "src/sysdolphin", "src/dolphin", "src/sdk_include", "src/MSL", "src/Runtime"):
            d = os.path.join(root, base)
            if not os.path.isdir(d):
                continue
            for dp, dn, fn in os.walk(d):
                for f in fn:
                    if not f.endswith((".h", ".c")):
                        continue
                    p = os.path.join(dp, f)
                    try:
                        text = open(p, encoding="utf-8", errors="replace").read()
                    except OSError:
                        continue
                    rel = os.path.relpath(p, root).replace("\\", "/")
                    if f.endswith(".c") and base in ("src/melee", "src/sysdolphin"):
                        self.csrc[rel] = text
                    for m in ANYPROTO.finditer(text):
                        name = m.group(2)
                        if name in ("if", "while", "for", "switch", "return", "sizeof", "defined") or "=" in m.group(1):
                            continue
                        ret = m.group(1).replace("static ", "").replace("inline ", "").replace("extern ", "").strip()
                        if not ret or ret.endswith(("else", "return")):
                            continue
                        np = Proto(name, ret, _split_params(m.group(3)), rel)
                        old = self.name_protos.get(name)
                        if old is None or sum(1 for t, n in np.params if n) > sum(1 for t, n in old.params if n):
                            self.name_protos[name] = np  # prefer the definition: it names the parameters
                    for m in PROTO.finditer(text):
                        addr = 0x80000000 | int(m.group(1), 16)
                        name = m.group(3)
                        ret = m.group(2).strip()
                        if name in ("if", "while", "for", "switch", "return", "sizeof"):
                            continue
                        self.protos.setdefault(addr, Proto(name, ret, _split_params(m.group(4)), rel))
                        self.by_name.setdefault(name, addr)
                    for m in GLOBAL.finditer(text):
                        if "(" in m.group(0):
                            continue
                        addr = 0x80000000 | int(m.group(1), 16)
                        self.globals.setdefault(addr, (m.group(2).strip() + (m.group(4) or ""), m.group(3)))
                        self.by_name.setdefault(m.group(3), addr)

    def _load_symbols_txt(self, path):
        for ln in open(path, encoding="utf-8", errors="replace"):
            m = SYMLINE.match(ln.strip())
            if not m:
                continue
            name, sec, addr, attrs = m.group(1), m.group(2), int(m.group(3), 16), m.group(4)
            a = dict(kv.split(":", 1) for kv in attrs.split() if ":" in kv)
            size = int(a.get("size", "0"), 16)
            self.sym[addr] = dict(name=name, section=sec, size=size, kind=a.get("type", ""), scope=a.get("scope", ""), data=a.get("data", ""))
            self.by_name.setdefault(name, addr)
        self._starts = sorted(self.sym)

    # ---- queries
    def name(self, addr):
        if addr in self.protos:
            return self.protos[addr].name
        if addr in self.globals:
            return self.globals[addr][1]
        if addr in self.sym:
            return self.sym[addr]["name"]
        return None

    def containing(self, addr):
        """(start, entry) of the symbols.txt symbol whose [start, start+size) holds addr, else None."""
        if not self._starts:
            return None
        i = bisect.bisect_right(self._starts, addr) - 1
        while i >= 0:
            s = self._starts[i]
            e = self.sym[s]
            if e["size"] and s <= addr < s + e["size"]:
                return s, e
            if s + max(e["size"], 4) < addr - 0x10000:
                break
            i -= 1
        return None

    def proto_of(self, addr):
        p = self.protos.get(addr)
        n = self.name(addr)
        q = self.name_protos.get(n) if n else None
        if p and q and sum(1 for t, nm in q.params if nm) > sum(1 for t, nm in p.params if nm) and len(q.params) == len(p.params):
            return q
        return p or q

    def func_at(self, addr):
        """(name, start, size, offset, proto|None) for the function containing addr."""
        c = self.containing(addr)
        if c and c[1]["kind"] == "function":
            s, e = c
            return e["name"], s, e["size"], addr - s, self.proto_of(s)
        if addr in self.protos:
            return self.protos[addr].name, addr, 0, 0, self.protos[addr]
        return None

    def data_at(self, addr):
        """(name, start, offset, entry) for data at addr (symbols.txt), else None."""
        c = self.containing(addr)
        if c and c[1]["kind"] == "object":
            return c[1]["name"], c[0], addr - c[0], c[1]
        if addr in self.sym and self.sym[addr]["kind"] != "function":
            return self.sym[addr]["name"], addr, 0, self.sym[addr]
        return None

    def global_type(self, addr):
        if addr in self.globals:
            return self.globals[addr][0]
        return None
