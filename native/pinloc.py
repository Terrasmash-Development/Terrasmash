# SPDX-License-Identifier: GPL-3.0-or-later
"""pinloc.py -- locate pinned melee-pc regions without storing their text.

Pin file pin_e833835.tsv (this directory): id, rel, start, end, skip_s, skip_e,
kind, sha. Lines are 1-based and inclusive. end=0 is the whole file. kind is
token (C tokens, \\s* between them), ws (whitespace-split tokens, \\s+ between
them), exact (the line bytes, final newline removed) or file (whole-file hash).
sha is "-" until the coordinator runs --record-pins on the pinned clone.
That mode hashes git show of PIN_COMMIT and refuses a dirty working tree.
A mismatch stops with the pin id, the path and the line range. The line is not
printed.

usage:
  python3 -I pinloc.py --record-pins <melee-pc-root>
  python3 -I pinloc.py --check-pins <melee-pc-root>
"""
import hashlib, json, os, re, subprocess, sys

PIN_COMMIT = "e83383539a4fd06e9bd8b28c270b3d1ecc7d3be3"
HERE = os.path.dirname(os.path.abspath(__file__))
PIN_PATH = os.path.join(HERE, "pin_e833835.tsv")
REF_PATH = os.path.join(HERE, "reference_sha256.txt")
_CACHE = None
_VERIFY = False
_NOTES = []


class Span(object):
    def __init__(self, pin, blob, tokens, raw):
        self.id = pin["id"]
        self.rel = pin["rel"]
        self.start = pin["start"]
        self.end = pin["end"]
        self.kind = pin["kind"]
        self.blob = blob
        self.tokens = tokens
        self.raw = raw


def _die(msg):
    sys.exit(msg)


def git_dir(root):
    g = os.path.join(root, ".git")
    if os.path.isfile(g):
        line = open(g).read().strip()
        if line.startswith("gitdir:"):
            path = line.split(":", 1)[1].strip()
            if not os.path.isabs(path):
                path = os.path.normpath(os.path.join(root, path))
            return path
    return g


def git_head(root):
    gd = git_dir(root)
    head = open(os.path.join(gd, "HEAD")).read().strip()
    if not head.startswith("ref:"):
        return head
    ref = head.split(" ", 1)[1].strip()
    path = os.path.join(gd, ref)
    if os.path.isfile(path):
        return open(path).read().strip()
    packed = os.path.join(gd, "packed-refs")
    if os.path.isfile(packed):
        for line in open(packed):
            if not line or line[0] in "#^":
                continue
            bits = line.split()
            if len(bits) == 2 and bits[1] == ref:
                return bits[0]
    _die("PARADA: cannot read HEAD ref")


_BLOBS = {}


def git_blob(root, rel):
    """UTF-8 text of PIN_COMMIT:rel, newlines normalised the way open() does."""
    key = (os.path.abspath(root), rel)
    if key in _BLOBS:
        return _BLOBS[key]
    try:
        r = subprocess.run(
            ["git", "--no-pager", "-C", root, "show", "%s:%s" % (PIN_COMMIT, rel)],
            stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    except OSError:
        _die("PARADA: git is not runnable")
    if r.returncode != 0:
        _die("PARADA: git show %s:%s failed" % (PIN_COMMIT[:12], rel))
    try:
        text = r.stdout.decode("utf-8")
    except UnicodeError:
        _die("PARADA: git show %s:%s is not utf-8" % (PIN_COMMIT[:12], rel))
    text = text.replace("\r\n", "\n").replace("\r", "\n")
    _BLOBS[key] = text
    return text


def load_cc(root):
    path = os.path.join(root, "build-win", "compile_commands.json")
    if not os.path.isfile(path):
        _die("PARADA: compile_commands.json missing (build the port before compiling)")
    try:
        return json.load(open(path))
    except ValueError:
        _die("PARADA: compile_commands.json is not JSON")


def load_pins():
    global _CACHE
    if _CACHE is not None:
        return _CACHE
    pins = {}
    order = []
    for lineno, line in enumerate(open(PIN_PATH), 1):
        raw = line.rstrip("\n")
        if not raw.strip() or raw.startswith("#"):
            continue
        parts = raw.split("\t")
        if len(parts) != 8:
            _die("pinloc: %s:%d: want 8 tab fields" % (PIN_PATH, lineno))
        pid, rel, start, end, skip_s, skip_e, kind, sha = parts
        if kind not in ("token", "ws", "exact", "file"):
            _die("pinloc: %s: bad kind" % pid)
        if pid in pins:
            _die("pinloc: duplicate pin %s" % pid)
        if sha != "-" and (len(sha) != 64 or any(c not in "0123456789abcdef" for c in sha)):
            _die("pinloc: %s: sha must be '-' or 64 hex digits" % pid)
        pins[pid] = {
            "id": pid, "rel": rel, "start": int(start), "end": int(end),
            "skip_s": int(skip_s), "skip_e": int(skip_e), "kind": kind, "sha": sha,
        }
        order.append(pid)
    _CACHE = (pins, order)
    return _CACHE


def read_text(root, rel):
    path = os.path.join(root, *rel.split("/"))
    return open(path).read()


def line_blob(text, start, end):
    lines = text.splitlines(keepends=True)
    if start < 1 or start > len(lines):
        _die("pinloc: line %d outside 1..%d" % (start, len(lines)))
    if end == 0:
        end = len(lines)
    if end < start or end > len(lines):
        _die("pinloc: line range %d-%d outside 1..%d" % (start, end, len(lines)))
    return "".join(lines[start - 1:end]), end


def _tokens(blob, kind, skip_s, skip_e):
    if kind == "ws":
        toks = blob.split()
    elif kind == "token":
        toks = re.findall(r"\w+|[^\w\s]", blob)
    else:
        return []
    if skip_s < 0 or skip_e < 0 or skip_s + skip_e > len(toks):
        _die("pinloc: skip %d+%d outside %d tokens" % (skip_s, skip_e, len(toks)))
    end = len(toks) - skip_e
    return toks[skip_s:end]


def _hash(blob):
    return hashlib.sha256(blob.encode("utf-8")).hexdigest()


def materialise(root, pin):
    text = read_text(root, pin["rel"])
    if pin["kind"] == "file":
        blob, end = text, 0
    else:
        blob, end = line_blob(text, pin["start"], pin["end"])
    digest = _hash(blob)
    if pin["sha"] == "-":
        _die("PARADA pin %s: hash sin grabar (%s lines %d-%d). "
             "python3 -I pinloc.py --record-pins <raiz-melee-pc>"
             % (pin["id"], pin["rel"], pin["start"], pin["end"]))
    if digest != pin["sha"]:
        _die("PARADA pin %s: %s lines %d-%d sha256 %s != %s"
             % (pin["id"], pin["rel"], pin["start"], pin["end"], digest[:12], pin["sha"][:12]))
    raw = blob
    if pin["kind"] == "exact" and raw.endswith("\n"):
        raw = raw[:-1]
    tokens = _tokens(blob, pin["kind"], pin["skip_s"], pin["skip_e"])
    if pin["kind"] in ("token", "ws") and not tokens:
        _die("PARADA pin %s: empty token span" % pin["id"])
    seen = dict(pin)
    seen["end"] = end if pin["kind"] != "file" else 0
    return Span(seen, blob, tokens, raw)


def need(root, pin_id):
    pins, _ = load_pins()
    if pin_id not in pins:
        _die("PARADA pin %s: not in pin_e833835.tsv" % pin_id)
    return materialise(root, pins[pin_id])


def sub(text, span, new, n_exp, how, label):
    if span.kind == "ws":
        rx = re.compile(r"\s+".join(re.escape(t) for t in span.tokens))
    elif span.kind == "token":
        rx = re.compile(r"\s*".join(re.escape(t) for t in span.tokens))
    else:
        _die("PARADA %s: pin %s kind %s is not searched" % (label, span.id, span.kind))
    found = rx.findall(text)
    if len(found) != n_exp:
        _die("%s: pin %s expected %d, found %d" % (label, span.id, n_exp, len(found)))

    def repl(m, new=new, how=how, label=label, pin=span.id):
        # A callable receives the clone's match and returns only our edit.
        body = new(m.group(0)) if callable(new) else new
        if not isinstance(body, str):
            _die("PARADA %s: pin %s replacement is not text" % (label, pin))
        if how == "game":
            return body + "\n" * m.group(0).count("\n")
        if how == "coll":
            return body + "\n" * max(0, m.group(0).count("\n") - body.count("\n"))
        if how == "plain":
            return body
        if how == "strip":
            body = body.strip()
            if body.count("\n") != m.group(0).count("\n"):
                _die("%s: pin %s replacement line count differs" % (label, pin))
            return body
        if how == "insemi":
            g = m.group(0)
            i = g.find(";")
            if i < 0:
                _die("PARADA %s: pin %s has no semicolon" % (label, pin))
            return g[:i + 1] + body + g[i + 1:]
        if how == "inbrace":
            g = m.group(0)
            i = g.rfind("}")
            if i < 0:
                _die("PARADA %s: pin %s has no brace" % (label, pin))
            return g[:i] + body + g[i:]
        _die("PARADA %s: bad pad %s" % (label, how))

    return rx.sub(repl, text)


def parse_args(argv, npos):
    args = argv[1:]
    verify = False
    if args and args[0] == "--verify":
        verify = True
        args = args[1:]
    if len(args) != npos:
        _die("usage: python3 -I <script>.py [--verify] <%d positional args>" % npos)
    global _VERIFY
    _VERIFY = verify
    return verify, args


def note(script, name, data):
    if _VERIFY:
        _NOTES.append((script + ":" + name, hashlib.sha256(data.encode("utf-8")).hexdigest()))


def finish():
    if not _VERIFY:
        return
    refs = {}
    if os.path.exists(REF_PATH):
        for line in open(REF_PATH):
            line = line.strip()
            if not line or line.startswith("#"):
                continue
            parts = line.split()
            if len(parts) != 2:
                _die("reference_sha256.txt: each data line is KEY HEX")
            refs[parts[0]] = parts[1].lower()
    missing = bad = 0
    for key, digest in _NOTES:
        exp = refs.get(key)
        if exp is None:
            print("MISSING %s" % key)
            print("NEWSHA %s %s" % (key, digest))
            missing += 1
        elif exp != digest:
            print("MISMATCH %s expected %s got %s" % (key, exp[:16], digest[:16]))
            bad += 1
        else:
            print("OK %s" % key)
    if bad:
        sys.exit(1)
    if missing:
        sys.exit(2)


def _rewrite(pins, order):
    lines = ["# id rel start end skip_s skip_e kind sha",
             "# kind: token | ws | exact | file. sha '-' means not recorded.",
             "# commit %s. Do not put source text in this file." % PIN_COMMIT]
    for pid in order:
        p = pins[pid]
        lines.append("\t".join([p["id"], p["rel"], str(p["start"]), str(p["end"]),
                                 str(p["skip_s"]), str(p["skip_e"]), p["kind"], p["sha"]]))
    open(PIN_PATH, "w", newline="\n").write("\n".join(lines) + "\n")


def record(root, check_only):
    head = git_head(root)
    if head != PIN_COMMIT:
        _die("PARADA: HEAD %s != pin %s" % (head[:12], PIN_COMMIT[:12]))
    pins, order = load_pins()
    changed = False
    for pid in order:
        p = pins[pid]
        disk = read_text(root, p["rel"])
        blob = git_blob(root, p["rel"])
        if disk != blob:
            _die("PARADA pin %s: working tree differs from %s:%s (not recorded)"
                 % (pid, PIN_COMMIT[:12], p["rel"]))
        text = disk
        if p["kind"] == "file":
            blob = text
        else:
            blob, _ = line_blob(text, p["start"], p["end"])
        digest = _hash(blob)
        if p["sha"] == "-":
            if check_only:
                print("UNRECORDED %s %s" % (pid, digest))
            else:
                p["sha"] = digest
                changed = True
                print("RECORDED %s %s" % (pid, digest))
        elif p["sha"] != digest:
            _die("PARADA pin %s: recorded %s != tree %s (not overwritten)"
                 % (pid, p["sha"][:12], digest[:12]))
        else:
            print("UNCHANGED %s %s" % (pid, digest[:12]))
    if changed and not check_only:
        global _CACHE
        _CACHE = (pins, order)
        _rewrite(pins, order)
        print("pinloc: wrote %s" % PIN_PATH)


def main(argv):
    if len(argv) == 3 and argv[1] in ("--record-pins", "--check-pins"):
        record(argv[2], argv[1] == "--check-pins")
        return
    _die("usage: python3 -I pinloc.py --record-pins <melee-pc-root>")


if __name__ == "__main__":
    main(sys.argv)
