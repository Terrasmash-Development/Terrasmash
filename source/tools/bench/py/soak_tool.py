#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""soak_tool.py -- the Python half of run_soak.sh (run it with `python -I`).

  genjobs --seed S --count N --steps N [--no-match] [--min-chars 2 --max-chars 4]
        the job list: "ID STEPS SEED STOCKS CK..." lines, reproducible from the seed. Groups of 2 to 4 fighters among
        the 26, repeats allowed; the first fighter of job i walks through the roster so every fighter turns up early.
        STOCKS: 0 time match, 4 stock match, -1 stamina (50 / 38 / 12 %); --no-match: time matches only.
  summarize DIR --dll NAME --seed S --minutes M
        reads DIR/*_P0.log, *_P1.log and DIR/results.txt and prints the soak report; exit 0 = SOAK PASS, 1 = FAIL.
"""
import collections
import glob
import os
import random
import re
import sys

CKN = "Falcon DK Fox G&W Kirby Bowser Link Luigi Mario Marth Mewtwo Ness Peach Pikachu ICs Jigglypuff Samus Yoshi Zelda Sheik Falco YLink Doc Roy Pichu Ganon".split()
DEAD = {0: "down", 1: "left", 2: "right", 3: "up", 4: "star", 5: "starIce", 6: "upFall", 7: "hitCam", 8: "hitCamFlat", 9: "upFallIce", 10: "hitCamIce"}


def genjobs(seed, count, steps, no_match, lo, hi):
    R = random.Random(seed)
    off = seed % 26
    for i in range(count):
        n = R.choice(list(range(lo, hi + 1)) + [hi])   # a little more weight on the biggest groups
        chars = [(i + off) % 26] + [R.randrange(26) for _ in range(n - 1)]
        x = R.random()
        stocks = 0 if (no_match or x < 0.5) else (4 if x < 0.88 else -1)
        print("J%04d %d %d %d %s" % (i, steps, R.randrange(1, 2 ** 31), stocks, " ".join(str(c) for c in chars)))


def summarize(d, dll, seed, minutes, rb="0"):
    out = []
    P = out.append
    jobs = {}   # id -> dict
    res = {}
    rpath = os.path.join(d, "results.txt")
    if os.path.isfile(rpath):
        for l in open(rpath, errors="replace"):
            w = l.split()
            if len(w) >= 2:
                res[w[0]] = w[1:]
    crashes, setup_fail, nonfin, nanf, rbdiff, died = [], [], [], [], [], []
    G = collections.Counter()
    dead = collections.Counter()
    kirby_copy = 0
    items = collections.Counter()
    chars_seen = collections.Counter()
    star = collections.defaultdict(list)
    scan_hits = collections.Counter()
    for log in sorted(glob.glob(os.path.join(d, "*_P[01].log"))):
        base = os.path.basename(log)[:-4]
        jid, run = base.rsplit("_", 1)
        txt = open(log, encoding="utf-8", errors="replace").read()
        m = re.search(r"soak dll=\S+ steps=(\d+) seed=(\d+) perturb=(\d) rb=(-?\d+) stocks=(-?\d+) scan=(\d+) chars=([\d ]+?)fire", txt)
        if not m:
            setup_fail.append((jid, run, (txt.strip().splitlines() or ["empty log"])[-1][:200]))
            continue
        stocks = int(m.group(5))
        cks = [int(x) for x in m.group(7).split()]
        who = "+".join(CKN[c] for c in cks)
        tag = "%s %s (%s, %s)" % (jid, run, who, {0: "time", -1: "stamina"}.get(stocks, "%d stocks" % stocks))
        setups = re.findall(r"^SETUP .*$", txt, re.M)
        for s in setups:
            setup_fail.append((jid, run, s[:200]))
        for u in re.findall(r"^UNHANDLED .*$", txt, re.M):
            crashes.append((tag, u[:300]))
        dm = re.search(r"DONE steps=(\d+) crashed=(\d) nonfinite=(\d+) nanfield_steps=(\d+) rc_pos=(\d+) rb_checks=(\d+) rb_bad_hash=(\d+) rb_bad_img=(\d+) maxarena=(\d+) scanhits=(\d+)", txt)
        for c in re.findall(r"^CRASH .*$", txt, re.M):
            crashes.append((tag, c[:300]))
        if not dm:
            if not setups and not any(t == tag for t, _ in crashes):   # a setup failure is reported as such, not as a crash
                st = next((x.split("=")[1] for x in res.get(jid, []) if x.startswith("steps%s=" % run[1:])), "?")
                died.append((tag, "no DONE line: the process died after step %s (last log line: %s)" % (st, (txt.strip().splitlines() or ["-"])[-1][:160])))
            continue
        st, cr, nf, nfs, rcp, rbc, rbh, rbi, mxa, sh = map(int, dm.groups())
        G[run + " jobs"] += 1
        G[run + " steps"] += st
        G[run + " rollback checks"] += rbc
        G[run + " scan hits"] += sh
        if nf:
            nonfin.append((tag, nf, re.findall(r"NONFINITE f=(\d+)", txt)[:3]))
        if nfs:
            nanf.append((tag, nfs, re.findall(r"NANFIELD step (\d+)", txt)[:3]))
        if rbh or rbi:
            rbdiff.append((tag, rbh, rbi, [l[:140] for l in re.findall(r"^RB(?:DIFF|HASH|IMG) .*$", txt, re.M)[:3]]))
        if run == "P0":
            for c in cks:
                chars_seen[c] += 1
            for sl, ck, rest in re.findall(r"^COV slot (\d) ck (\d+) actions \d+ kind_changes \d+ kinds[\d ]* acts[\d ]* dead([^\n]*)$", txt, re.M):
                for a, k in re.findall(r" (\d+):(\d+)", rest.split("kirby_states")[0].split("stocks_left")[0]):
                    dead[int(a)] += int(k)
                if "kirby_states" in rest and len(rest.split("kirby_states")[1].split("stocks_left")[0].split()) > 0:
                    kirby_copy += 1
            for k, ck, n in re.findall(r" (\d+)\(ck(-?\d+)\):(\d+)", "".join(re.findall(r"^ITEMS.*$", txt, re.M))):
                items[int(k)] += int(n)
            for sdt in re.findall(r"^STAR slot \d ck \d+ stock_dt (\d+) rebirth_dt -1$", txt, re.M):
                star["stock"].append(int(sdt))
        for h in re.findall(r"^SCANSUM .*$", txt, re.M):
            pass
    eq = [j for j, r in res.items() if r and r[0] == "EQUAL"]
    skipped = [j for j, r in res.items() if r and r[0] == "SKIPPED"]
    # a clean/dirty difference in a match where a pass crashed is the crash itself (the passes stop at different steps)
    dead_ids = {t.split()[0] for t, _ in crashes + died}   # passes that stopped early differ in length: that is the crash itself
    diff_stack = [(j, r) for j, r in res.items() if r and r[0] == "DIFF-DIRTY" and j not in dead_ids and not any(x in ("e0=2", "e1=2") for x in r[1:3])]
    nondet = [(j, r) for j, r in res.items() if r and r[0] == "NONDET"]
    ran = [j for j, r in res.items() if r and r[0] != "SKIPPED"]
    nsteps0, nsteps1 = G["P0 steps"], G["P1 steps"]
    P("== soak report: %s, seed %s, budget %s min" % (dll, seed, minutes))
    P("   matches run: %d (%d skipped after the time budget); steps: %d clean + %d dirty/rollback (= %.1f h of Melee at 60 Hz)" % (
        len(ran), len(skipped), nsteps0, nsteps1, (nsteps0 + nsteps1) / 216000.0))
    P("   fighters seen (clean pass): %d of 26 | KOs by kind: %s | Kirby copy-ability runs: %d | item kinds seen: %d" % (
        len(chars_seen), ", ".join("%s %d" % (DEAD.get(k, k), v) for k, v in sorted(dead.items())) or "none", kirby_copy, len(items)))
    P("")
    crashed_jobs = {t.split()[0] for t, _ in crashes + died}
    P("== crashes (a step that returned MTB_E_CRASH/PANIC/FAULTED, an unhandled exception, or a process that died): %d in %d matches of %d" % (
        len(crashes) + len(died), len(crashed_jobs), len(ran)))
    bucket = collections.OrderedDict()
    for t, c in crashes + died:
        k = re.sub(r"f=\d+", "f=N", re.sub(r"0x[0-9a-f]+", "X", re.sub(r"\(rollback pass \w+[^)]*\) ", "", c)))[:120]
        n, ex = bucket.get(k, (0, (t, c)))
        bucket[k] = (n + 1, ex)
    for k, (n, (t, c)) in sorted(bucket.items(), key=lambda kv: -kv[1][0])[:8]:
        P("   %4d x  %s" % (n, k))
        P("          e.g. %s: %s" % (t, c[:200]))
    if len(bucket) > 8:
        P("   ... %d more distinct messages" % (len(bucket) - 8))
    P("== non-finite values: steps returning MTB_E_NONFINITE in %d runs; NaN/Inf in the read-back state of %d runs" % (len(nonfin), len(nanf)))
    for t, n, fr in (nonfin + [(t, n, fr) for t, n, fr in nanf])[:8]:
        P("   %s: %d, first at %s" % (t, n, fr))
    P("== determinism: clean run == dirty run (junk stack, junk registers, other heap layout, rollbacks in between) in %d of %d matches" % (len(eq), len(ran)))
    for j, r in nondet[:10]:
        P("   %s NOT DETERMINISTIC (two identical clean runs differ): %s" % (j, " ".join(r[1:])[:200]))
    for j, r in diff_stack[:10]:
        P("   %s differs only when the stack/registers/heap are dirtied or a rollback happens: %s" % (j, " ".join(r[1:])[:200]))
    P("== rollback: %d checks (restore, replay with other inputs, restore, replay again: images and per-step hashes must match); %d with differences" % (
        G["P1 rollback checks"], len(rbdiff)))
    for t, h, i, ex in rbdiff[:8]:
        P("   %s: %d hash and %d image differences; %s" % (t, h, i, " | ".join(ex)))
    P("== setup problems: %d" % len(setup_fail))
    for j, r, s in setup_fail[:6]:
        P("   %s %s: %s" % (j, r, s))
    bad = len(crashes) + len(died) + len(nonfin) + len(nanf) + len(rbdiff) + len(setup_fail) + len(nondet) + len(diff_stack)
    if int(rb) > 0 and G["P1 jobs"] > 0 and G["P1 rollback checks"] == 0:
        P("== rollback NOT checked: 0 checks although --rb %s (the DLL has no __melee_data/__melee_bss symbols: stripped?). --rb 0 accepts it" % rb)
        bad += 1
    P("")
    if not ran:
        P("SOAK FAIL: no match completed")
        bad = 1
    elif bad:
        P("SOAK FAIL: %d matches ran; crashed matches %d, non-finite %d, NaN fields %d, non-deterministic %d, dirty-run differences %d, rollback differences %d, setup problems %d" % (
            len(ran), len(crashed_jobs), len(nonfin), len(nanf), len(nondet), len(diff_stack), len(rbdiff), len(setup_fail)))
    else:
        P("SOAK PASS: %d matches, %d steps, no crash, no non-finite value, deterministic, %d rollback checks without differences" % (
            len(ran), nsteps0 + nsteps1, G["P1 rollback checks"]))
    text = "\n".join(out) + "\n"
    sys.stdout.write(text)
    open(os.path.join(d, "report.txt"), "w", newline="\n").write(text)
    return 1 if bad else 0


def main():
    sys.stdout.reconfigure(newline="\n")
    a = sys.argv[1:]
    if not a:
        raise SystemExit(__doc__)
    if a[0] == "genjobs":
        o = {"--min-chars": 2, "--max-chars": 4}
        i = 1
        while i < len(a):
            if a[i] == "--no-match":
                i += 1
            else:
                o[a[i]] = int(a[i + 1])
                i += 2
        genjobs(o["--seed"], o["--count"], o["--steps"], "--no-match" in a, o["--min-chars"], o["--max-chars"])
        return 0
    if a[0] == "summarize":
        o = {a[i]: a[i + 1] for i in range(2, len(a) - 1, 2)}
        return summarize(a[1], o.get("--dll", "?"), o.get("--seed", "?"), o.get("--minutes", "?"), o.get("--rb", "0"))
    raise SystemExit(__doc__)


if __name__ == "__main__":
    sys.exit(main())
