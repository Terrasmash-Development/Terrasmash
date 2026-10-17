#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# run_soak.sh <dll> [--minutes N] [--seed S] [options]       (Git Bash on Windows; see README.md)
#
# Random matches of 2 to 4 fighters among the 26, driven by random-but-purposeful pads (walks, jumps, smashes, specials,
# shields, grabs, recoveries, Kirby swallows...), for N minutes of wall-clock time on all cores. Each match runs twice:
#   P0  plain calls;
#   P1  the same match with 64 KB of junk on the stack, junk in xmm0-15/rax/r10/r11 and another heap layout before EVERY step,
#       and a rollback check every ~600 steps (snapshot, replay with the real pads, restore, replay with other pads,
#       restore, replay the real pads again: memory images and per-step hashes must come out equal).
# The report lists crashes (also processes that died), non-finite values, non-determinism and rollback differences.
# Exit code 0 = SOAK PASS, 1 = SOAK FAIL, 2 = setup problem.
#
# Options:
#   --minutes N   wall-clock budget; no new match starts after it (default 10)
#   --seed S      seed of the match list (default 20261010); the same seed gives the same list
#   --steps N     steps per match (default 36000 = 10 minutes of Melee)
#   --jobs N      parallel matches (default cores - 2)
#   --work DIR    work directory (default MELEE_BENCH_WORK or %TEMP%\melee-bench)
#   --rb N        rollback check every ~N steps in the dirty pass (default 600; 0 = none)
#   --scan N      also scan the rollback statics and the arena for pointers into the process heap every N steps (default 0 = off;
#                 informational, never fails the run)
set -u
. "$(dirname "${BASH_SOURCE[0]}")/common.sh"

DUT_SRC="" MINUTES=10 SEED=20261010 STEPS=36000 RB=600 SCAN=0 WORK=""
while [ $# -gt 0 ]; do
    case "$1" in
        --minutes) MINUTES="$2"; shift 2 ;;
        --seed) SEED="$2"; shift 2 ;;
        --steps) STEPS="$2"; shift 2 ;;
        --jobs) JOBS="$2"; shift 2 ;;
        --work) WORK="$2"; shift 2 ;;
        --rb) RB="$2"; shift 2 ;;
        --scan) SCAN="$2"; shift 2 ;;
        -h|--help) sed -n 2,26p "$0"; exit 0 ;;
        -*) die "unknown option $1" ;;
        *) if [ -z "$DUT_SRC" ]; then DUT_SRC="$1"; else die "only one DLL is taken"; fi; shift ;;
    esac
done
[ -n "$DUT_SRC" ] || die "usage: run_soak.sh <dll> [--minutes N] [--seed S]   (--help for more)"
DUT_SRC=$(U "$DUT_SRC")

bench_setup_common
T0=$(date +%s)
build_host soak_host "$BENCH_DIR/host/soak_host.c"
ensure_world
prepare_dll dut "$DUT_SRC"
say "DLL $DUT_SRC  md5 $DLL_MD5"

# the symbols that delimit the DLL's rollback state; without them the rollback check is skipped
SYMS=$(PYTOOL pe-info "$DLL_WIN" __melee_data_start __melee_data_end __melee_bss_start __melee_bss_end | tr -d '\r')
symval() { echo "$SYMS" | awk -v n="$1" '$1=="sym" && $2==n {print $3}'; }
DS=$(symval __melee_data_start); DE=$(symval __melee_data_end); BS=$(symval __melee_bss_start); BE=$(symval __melee_bss_end)
if [ -z "$DS" ] || [ -z "$DE" ] || [ -z "$BS" ] || [ -z "$BE" ]; then
    say "WARNING the DLL has no __melee_* symbols: the rollback check is disabled"
    DS=0 DE=0 BS=0 BE=0
fi
NOMATCH=""; has_export mtb_set_match || { NOMATCH="--no-match"; say "this DLL has no mtb_set_match: time matches only"; }

SOAK_REL="soak/${DLL_MD5:0:8}-s$SEED"
rm -rf "$WORK/$SOAK_REL"; mkdir -p "$WORK/$SOAK_REL"
DEADLINE=$(( $(date +%s) + MINUTES * 60 ))
export WORK WORK_WIN FILES_WIN BENCH_DIR SOAK_REL DEADLINE RB SCAN DS DE BS BE
export SOAKHOST="$WORK/host/soak_host.exe" DLLW="$DLL_WIN"
COUNT=$(( MINUTES * 60 * JOBS ))
PYSOAK genjobs --seed "$SEED" --count "$COUNT" --steps "$STEPS" $NOMATCH > "$WORK/$SOAK_REL/jobs.txt"
say "soak: $MINUTES min, seed $SEED, $STEPS steps per match, $JOBS parallel matches (each runs twice), rollback check every $RB steps"
# a small job pool: a new match starts only while the time budget lasts, and at most $JOBS run at once
RESULTS="$WORK/$SOAK_REL/results.txt"; : > "$RESULTS"
while read -r JOBLINE; do
    [ "$(date +%s)" -ge "$DEADLINE" ] && break
    while [ "$(jobs -rp | wc -l)" -ge "$JOBS" ]; do wait -n; done
    bash "$BENCH_DIR/soak_job.sh" $JOBLINE >> "$RESULTS" 2>&1 &
done < "$WORK/$SOAK_REL/jobs.txt"
wait
say "matches finished ($(grep -vc SKIPPED "$WORK/$SOAK_REL/results.txt") ran, $(( $(date +%s) - T0 )) s)"
PYSOAK summarize "$(W "$WORK/$SOAK_REL")" --dll "$(basename "$DUT_SRC") md5 ${DLL_MD5:0:8}" --seed "$SEED" --minutes "$MINUTES" --rb "$RB"; rc=$?
say "report: $WORK/$SOAK_REL/report.txt"
exit $rc
