#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# soak_job.sh -- one random match, two passes (called by run_soak.sh through xargs; not meant to be run by hand).
#   soak_job.sh ID STEPS SEED STOCKS CK...
#
# P0 = plain calls. P1 = the same match with a dirty stack and dirty registers before every step, another heap layout and a
# rollback check every RB steps. Their per-step state hashes must be identical. When they are not, P0 is run a second time
# (P0B) to tell a DLL that is not deterministic at all (P0 != P0B) from one that depends on stack/register/heap garbage or
# on the rollback (P0 == P0B != P1).
# Environment from run_soak.sh: WORK, WORK_WIN, FILES_WIN, SOAKHOST, DLLW, DS DE BS BE, DEADLINE, SOAK_REL, RB, SCAN.
# Prints one line: ID STATUS ...   (STATUS: EQUAL, DIFF-DIRTY, NONDET or SKIPPED)
set -u
export MSYS2_ARG_CONV_EXCL='*'
ID="$1" STEPS="$2" SEED="$3" STOCKS="$4"; shift 4
CHARS=$(IFS=,; echo "$*")
if [ "$(date +%s)" -ge "$DEADLINE" ]; then echo "$ID SKIPPED"; exit 0; fi
win() { local p="${1//\//\\}"; printf '%s\\%s' "$WORK_WIN" "$p"; }
D="$WORK/$SOAK_REL"

run() { # LABEL PERTURB RB SCAN
    timeout 1800 "$SOAKHOST" dll="$DLLW" files="$FILES_WIN" coll="$(win world/coll.txt)" pts="$(win world/pts.txt)" out="$(win $SOAK_REL/${ID}_$1)" \
        steps=$STEPS seed=$SEED perturb=$2 rb=$3 stocks=$STOCKS scan=$4 ds=$DS de=$DE bs=$BS be=$BE chars=$CHARS > "$D/${ID}_$1.out" 2>&1
}
run P0 0 0 0; e0=$?
run P1 1 "$RB" "$SCAN"; e1=$?
n0=$(( $(stat -c %s "$D/${ID}_P0.sh" 2>/dev/null || echo 0) / 8 )); n1=$(( $(stat -c %s "$D/${ID}_P1.sh" 2>/dev/null || echo 0) / 8 ))
if cmp -s "$D/${ID}_P0.sh" "$D/${ID}_P1.sh"; then
    status=EQUAL; extra=""
    md5sum "$D/${ID}_P0.sh" | cut -c1-32 > "$D/${ID}.md5"
    rm -f "$D/${ID}_P0.sh" "$D/${ID}_P1.sh" "$D/${ID}_P0.out" "$D/${ID}_P1.out"
else
    run P0B 0 0 0
    pos=$(cmp "$D/${ID}_P0.sh" "$D/${ID}_P1.sh" 2>/dev/null | grep -oE '(byte|char) [0-9]+' | head -1 | grep -oE '[0-9]+')   # GNU cmp 3.x says "char"
    s0=$(stat -c %s "$D/${ID}_P0.sh"); s1=$(stat -c %s "$D/${ID}_P1.sh")
    if [ -n "$pos" ]; then extra="first differing step $(( (pos - 1) / 8 )) (P0 $((s0 / 8)) steps, P1 $((s1 / 8)) steps)"; else extra="stream lengths: P0 $((s0 / 8)) steps, P1 $((s1 / 8)) steps"; fi
    if cmp -s "$D/${ID}_P0.sh" "$D/${ID}_P0B.sh"; then status=DIFF-DIRTY; else status=NONDET; fi
    rm -f "$D/${ID}_P0B.sh"
fi
echo "$ID $status e0=$e0 e1=$e1 steps0=$n0 steps1=$n1 $extra"
