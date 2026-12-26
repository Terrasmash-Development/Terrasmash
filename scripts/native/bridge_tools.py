# SPDX-License-Identifier: GPL-3.0-or-later
"""Windows helpers for the melee_core.dll bridge. Python 3.8+.

Subcommands (same rules as native/build.sh and native/gen_stubs.sh):
  normalize  <compile_commands.json>
  flags      <compile_commands.json> <melee-root> <out.json>
  scan-data  <melee-root> <need.txt>
  gen-stubs  <melee-root> <need.txt> <out.c> <stub_values.txt>
  rollback   <nm.txt> <mapfile>
"""
from __future__ import print_function

import json
import os
import re
import shlex
import sys
import time


def win_split(command):
    """Split a CMake/Windows command line. Backslash is a path separator."""
    args = []
    i = 0
    n = len(command)
    while i < n:
        while i < n and command[i] in " \t\r\n":
            i += 1
        if i >= n:
            break
        buf = []
        if command[i] == '"':
            i += 1
            while i < n:
                if command[i] == '"':
                    i += 1
                    break
                buf.append(command[i])
                i += 1
            args.append("".join(buf))
            continue
        while i < n and command[i] not in " \t\r\n":
            if command[i] == '"':
                i += 1
                while i < n and command[i] != '"':
                    buf.append(command[i])
                    i += 1
                if i < n and command[i] == '"':
                    i += 1
            else:
                buf.append(command[i])
                i += 1
        args.append("".join(buf))
    return args


def split_command(command):
    # A backslash means the database is still in Windows form. After normalize
    # the text is POSIX-quoted and shlex can read it again.
    if "\\" in command:
        return win_split(command)
    return shlex.split(command)


def unwrap(args):
    """Drop the pe_snapshot launcher so the compiler is args[0], as build.sh expects."""
    for a in args[:8]:
        if a.replace("\\", "/").endswith("pe_snapshot_compile.py") and "--" in args:
            return args[args.index("--") + 1:]
    return args


def fwd(text):
    return text.replace("\\", "/")


def is_pathish(arg):
    if not arg:
        return False
    if "\\" in arg or "/" in arg:
        return True
    if len(arg) >= 3 and arg[1] == ":" and arg[0].isalpha():
        return True
    return False


def slash_arg(arg):
    if is_pathish(arg):
        return fwd(arg)
    return arg


def rel_of(path, root):
    p = fwd(path)
    root_n = fwd(root).rstrip("/")
    if p.startswith(root_n + "/"):
        return p[len(root_n) + 1:]
    try:
        rp = fwd(os.path.realpath(path))
        rr = fwd(os.path.realpath(root)).rstrip("/")
        if rp.startswith(rr + "/"):
            return rp[len(rr) + 1:]
    except OSError:
        pass
    return p


def strip_flags(args):
    out = []
    skip = False
    for a in args[1:]:
        if skip:
            skip = False
            continue
        if a in ("-o", "-c"):
            skip = True
            continue
        if a.startswith("-fdiagnostics-color") or a.endswith((".c", ".cpp")):
            continue
        out.append(a)
    return out


def entry_args(entry):
    if entry.get("command"):
        return split_command(entry["command"])
    if entry.get("arguments"):
        return list(entry["arguments"])
    return []


def cmd_normalize(path):
    raw = open(path, "r", encoding="utf-8").read()
    data = json.loads(raw)
    out = []
    for entry in data:
        args = unwrap(entry_args(entry))
        if not args:
            out.append(entry)
            continue
        file_f = fwd(entry.get("file", ""))
        args = [slash_arg(a) for a in args]
        fixed = []
        for a in args:
            if file_f and os.path.normcase(fwd(a)) == os.path.normcase(file_f):
                fixed.append(file_f)
            else:
                fixed.append(a)
        entry = dict(entry)
        entry["file"] = file_f
        if entry.get("directory"):
            entry["directory"] = fwd(entry["directory"])
        entry["command"] = shlex.join(fixed)
        if "arguments" in entry:
            entry["arguments"] = fixed
        out.append(entry)
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(out, fh, ensure_ascii=True)
        fh.write("\n")
    replace_when_free(tmp, path)
    print("normalized %d compile commands" % len(out))
    return 0


PORT = {
    "src/pc/os.c",
    "src/pc/region.c",
    "src/pc/misc.c",
    "src/pc/melee_state_pe.c",
    "src/pc/file_cache.cpp",
}


def cmd_flags(cc_path, root, out_path):
    cc = json.load(open(cc_path, "r", encoding="utf-8"))
    game = None
    audio = None
    ports = []
    seen = set()
    for entry in cc:
        args = unwrap(entry_args(entry))
        if not args:
            continue
        rel = rel_of(entry.get("file", ""), root)
        flags = strip_flags(args)
        comp = slash_arg(args[0])
        if rel == "src/melee/ft/fighter.c":
            game = {"comp": comp, "flags": flags}
        if rel == "src/pc/audio.c":
            audio = {"comp": comp, "flags": flags}
        if rel in seen:
            continue
        if rel in PORT or (rel.startswith("src/pc/libm/") and rel.endswith(".c")):
            seen.add(rel)
            ports.append({"comp": comp, "rel": rel, "flags": flags})
    if not game:
        sys.stderr.write("no flags for fighter.c\n")
        return 2
    if not audio:
        sys.stderr.write("no flags for src/pc/audio.c\n")
        return 2
    payload = {"game": game, "audio": audio, "ports": ports}
    with open(out_path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(payload, fh)
        fh.write("\n")
    print("flags: %d port files" % len(ports))
    return 0


def iter_files(root, rels):
    for rel in rels:
        base = os.path.join(root, rel.replace("/", os.sep))
        if not os.path.isdir(base):
            continue
        for dirpath, _dirs, files in os.walk(base):
            for name in files:
                low = name.lower()
                if low.endswith((
                    ".o", ".obj", ".a", ".lib", ".png", ".jpg", ".bin", ".dat",
                    ".exe", ".dll", ".pdb", ".zip", ".7z", ".ttf", ".otf",
                    ".wav", ".ogg",
                )):
                    continue
                yield os.path.join(dirpath, name)


def read_text(path):
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as fh:
            chunk = fh.read(512)
            if "\x00" in chunk:
                return ""
            return chunk + fh.read()
    except OSError:
        return ""


DATA_DIRS = (
    "src/sdk_include",
    "extern/aurora/include",
    "src/pc",
    "src/melee",
    "src/sysdolphin",
    "src/Runtime",
)

DECL_DIRS = (
    "src/sdk_include",
    "src/pc",
    "src/melee",
    "src/sysdolphin",
    "extern/aurora/include",
)


def load_lines(root, rels, headers_only):
    lines = []
    for path in iter_files(root, rels):
        if headers_only and not path.lower().endswith((".h", ".hpp")):
            continue
        text = read_text(path)
        if not text:
            continue
        for line in text.splitlines():
            lines.append(line)
    return lines


def cmd_scan_data(root, need_path):
    symbols = []
    for line in open(need_path, "r", encoding="utf-8", errors="replace"):
        s = line.strip()
        if s:
            symbols.append(s)
    patterns = {}
    for s in symbols:
        patterns[s] = re.compile(
            r"^[ \t]*extern[^(;]*[^A-Za-z0-9_]"
            + re.escape(s)
            + r"[ \t]*(\[[^]]*\])*[ \t]*;"
        )
    found = {s: [] for s in symbols}
    if symbols:
        for line in load_lines(root, DATA_DIRS, False):
            if "extern" not in line:
                continue
            for s in symbols:
                if len(found[s]) >= 2:
                    continue
                if s in line and patterns[s].search(line):
                    found[s].append(line.strip())
    bad = False
    for s in symbols:
        for line in found[s]:
            bad = True
            print("%s: %s" % (s, line))
    if bad:
        return 3
    print("none of them is declared as data")
    return 0


def replace_when_free(tmp, path, attempts=20, pause=0.25):
    """os.replace, waiting while another program (an antivirus scan) holds one of the two files."""
    for left in range(attempts - 1, -1, -1):
        try:
            os.replace(tmp, path)
            return
        except PermissionError:
            if not left:
                try:
                    os.remove(tmp)
                except OSError:
                    pass  # tmp is the held one; the replace error is the one to show
                raise
            time.sleep(pause)


def load_stub_values(path):
    table = {}
    for line in open(path, "r", encoding="utf-8", errors="replace"):
        if not line.strip() or line.startswith("#"):
            continue
        parts = line.rstrip("\n").split("\t")
        if len(parts) >= 2 and parts[0]:
            table.setdefault(parts[0], parts[1])
    return table


def iter_sorted_headers(root, rel):
    # Same directory order as native/gen_stubs.sh (grep -rh on these trees).
    # Paths inside one tree are sorted so the first declaration is stable.
    base = os.path.join(root, rel.replace("/", os.sep))
    if not os.path.isdir(base):
        return []
    paths = []
    for dirpath, dirnames, files in os.walk(base):
        dirnames.sort()
        for name in files:
            low = name.lower()
            if low.endswith(".h") or low.endswith(".hpp"):
                paths.append(os.path.join(dirpath, name))
    paths.sort()
    return paths


def declaration_lines(root):
    lines = []
    for rel in DECL_DIRS:
        for path in iter_sorted_headers(root, rel):
            text = read_text(path)
            if not text:
                continue
            for line in text.splitlines():
                lines.append(line)
    return lines


def ret_of(symbol, lines):
    rx = re.compile(
        r"^[ \t]*[A-Za-z_][^#(;]*[ *]" + re.escape(symbol) + r"[ \t]*\("
    )
    decl = ""
    for line in lines:
        if rx.search(line):
            decl = line
            break
    if not decl:
        return "unknown"
    if ("f32 " + symbol) in decl or ("float " + symbol) in decl:
        return "float"
    if ("f64 " + symbol) in decl or ("double " + symbol) in decl:
        return "double"
    if re.search(
        r"(^|[^A-Za-z0-9_*])void[ \t]+" + re.escape(symbol) + r"[ \t]*\(",
        decl,
    ):
        return "void"
    return "int"


def cmd_gen_stubs(root, need_path, out_c, values_path):
    symbols = []
    seen = set()
    for line in open(need_path, "r", encoding="utf-8", errors="replace"):
        s = line.strip()
        if s and s not in seen:
            seen.add(s)
            symbols.append(s)
    symbols = sorted(symbols, key=lambda s: s.encode("utf-8", "replace"))
    values = load_stub_values(values_path)
    lines = declaration_lines(root)
    rows = []
    bad = []
    ntrap = 0
    for s in symbols:
        t = ret_of(s, lines)
        k = "plain"
        if s.startswith(("pc_", "net_", "aurora_")) and t != "void":
            k = values.get(s, "")
            if k not in ("zero", "trap"):
                bad.append("%s(%s)" % (s, t))
                k = "plain"
        if k == "trap":
            ntrap += 1
        rows.append((s, t, k))
    if bad:
        sys.stderr.write(
            "gen_stubs: value-returning port symbols without a documented value:%s\n"
            % "".join(" " + b for b in bad)
        )
        return 3
    n = len(rows)
    parts = []
    parts.append(
        "/* Console hardware left blank, GENERATED by core/gen_stubs.sh. Do not edit.\n"
        " * Every stub counts its calls, reports the first one (when verbose) and returns a typed\n"
        " * zero. Value-returning port symbols are only here if core/stub_values.txt says that zero is\n"
        " * their real value without netplay. */\n"
        "#include <stdio.h>\n"
        "\n"
        "int mtbg_verbose(void);\n"
        "void OSPanic(const char* file, int line, const char* msg, ...);\n"
        "#define MTB_NSTUBS %d\n"
        "static unsigned long s_calls[MTB_NSTUBS];\n"
        "static const char* const s_names[MTB_NSTUBS] = {\n" % n
    )
    for s, _t, _k in rows:
        parts.append('    "%s",\n' % s)
    parts.append(
        "};\n"
        "\n"
        "static void stub_hit(int i)\n"
        "{\n"
        "    if (s_calls[i]++ == 0 && mtbg_verbose()) {\n"
        '        fprintf(stderr, "[stub] first call: %s\\n", s_names[i]);\n'
        "    }\n"
        "}\n"
        "\n"
        "void mtb_stub_report(void)\n"
        "{\n"
        "    int i;\n"
        "    int n = 0;\n"
        "    for (i = 0; i < MTB_NSTUBS; i++) {\n"
        "        if (s_calls[i] != 0) {\n"
        '            fprintf(stderr, "[stub] %-36s %8lu calls\\n", s_names[i], s_calls[i]);\n'
        "            n++;\n"
        "        }\n"
        "    }\n"
        '    fprintf(stderr, "[stub] %d of %d stubs called in this session\\n", n, MTB_NSTUBS);\n'
        "}\n"
        "\n"
    )
    nfloat = 0
    nvoid = 0
    nunknown = 0
    for i, (s, t, k) in enumerate(rows):
        if t == "void":
            nvoid += 1
        if t == "unknown":
            nunknown += 1
        if k == "trap":
            parts.append(
                'long long %s(void) { stub_hit(%d); OSPanic("stubs.c", %d, '
                '"port stub %s reached: zero is not its real value (core/stub_values.txt, trap)"); '
                "return 0; }\n" % (s, i, i, s)
            )
        elif t == "float":
            nfloat += 1
            parts.append("float %s(void) { stub_hit(%d); return 0.0f; }\n" % (s, i))
        elif t == "double":
            nfloat += 1
            parts.append("double %s(void) { stub_hit(%d); return 0.0; }\n" % (s, i))
        else:
            parts.append("long long %s(void) { stub_hit(%d); return 0; }\n" % (s, i))
    with open(out_c, "w", encoding="utf-8", newline="\n") as fh:
        fh.write("".join(parts))
    print(
        "stubs: %d symbols (%d floating point, %d void, %d without declaration, %d traps)"
        % (n, nfloat, nvoid, nunknown, ntrap)
    )
    return 0


def cmd_rollback(nm_path, map_path):
    addr = {}
    for line in open(nm_path, "r", encoding="utf-8", errors="replace"):
        w = line.split()
        if len(w) == 3:
            try:
                addr.setdefault(w[2], int(w[0], 16))
            except ValueError:
                pass
    keys = (
        "__melee_data_start",
        "__melee_data_end",
        "__melee_bss_start",
        "__melee_bss_end",
    )
    try:
        m = {k: addr[k] for k in keys}
    except KeyError as ex:
        print("  FAIL   missing marker %s" % ex)
        return 1
    for k in keys:
        print("  marker %-20s %#x" % (k, m[k]))
    ranges = [
        (m["__melee_data_start"], m["__melee_data_end"]),
        (m["__melee_bss_start"], m["__melee_bss_end"]),
    ]

    def inside(address):
        return any(s <= address < e for s, e in ranges)

    bad = 0
    # Same pairs as native/build.sh step 6.
    pairs = (
        ("^OSBaseAddress$", True),
        ("^HSD_PadGameStatus$", True),
        ("^HSD_PadLibData$", True),
        ("^HSD_Synth_804D6018$", True),
        ("^gmVsMelee_StartData$", True),
        ("^stage_info$", True),
        ("^__emutls_v\\.s_intr_depth$", True),
        ("^mtbg_keep$", False),
        ("^mtbg_host_version$", False),
        ("^s_voices$", True),
        ("^s_mtba$", True),
        ("^AXDriver_804C45A0$", True),
        ("s_fileCache", False),
        ("^HSD_RandSeedPtr$", True),
        ("^mtbx_audio_pool$", True),
        ("^mtbg_aram$", False),
        ("^AXDriver_804C61E0$", True),
        ("^s_revstd_work$", True),
    )
    for pat, want in pairs:
        hits = [s for s in addr if re.search(pat, s)]
        if not hits:
            print("  FAIL   no symbol matches %s" % pat)
            bad = 1
        for s in hits:
            ok = inside(addr[s]) == want
            bad |= not ok
            print(
                "  %-6s %-44s %s (expected %s)"
                % (
                    "OK" if ok else "FAIL",
                    s,
                    "inside" if inside(addr[s]) else "outside",
                    "inside" if want else "outside",
                )
            )
    sec = None
    tot = {}
    for line in open(map_path, "r", encoding="utf-8", errors="replace"):
        if re.match(r"^\.(data|bss)\s", line):
            sec = line.split()[0]
            continue
        if re.match(r"^\.[A-Za-z]", line) or line.startswith("/DISCARD/"):
            sec = None
            continue
        w = line.split()
        if sec and len(w) >= 4 and w[0].startswith((".data", ".bss", "COMMON")) and w[2].startswith("0x"):
            size = int(w[2], 16)
            if size:
                f = re.sub(r".*/", "", " ".join(w[3:]))
                tot[(sec, f)] = tot.get((sec, f), 0) + size
    print(
        "  objects with bytes in the ordinary .data/.bss "
        "(expected: the guard, the file cache, the toolchain runtime):"
    )
    for (s, f), n in sorted(tot.items()):
        print("    %-5s %7d %s" % (s, n, f))
    return bad


def main(argv):
    if len(argv) < 2:
        sys.stderr.write("usage: bridge_tools.py <normalize|flags|scan-data|gen-stubs|rollback> ...\n")
        return 2
    cmd = argv[1]
    if cmd == "normalize" and len(argv) == 3:
        return cmd_normalize(argv[2])
    if cmd == "flags" and len(argv) == 5:
        return cmd_flags(argv[2], argv[3], argv[4])
    if cmd == "scan-data" and len(argv) == 4:
        return cmd_scan_data(argv[2], argv[3])
    if cmd == "gen-stubs" and len(argv) == 6:
        return cmd_gen_stubs(argv[2], argv[3], argv[4], argv[5])
    if cmd == "rollback" and len(argv) == 4:
        return cmd_rollback(argv[2], argv[3])
    sys.stderr.write("bridge_tools.py: bad arguments for %s\n" % cmd)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
