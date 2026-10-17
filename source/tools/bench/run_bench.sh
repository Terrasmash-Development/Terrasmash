#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# run_bench.sh <dll> [--ref <dll> | --no-ref] [options]      (Git Bash on Windows; see README.md)
#
# Runs the 29 recordings (27 of the truth directory + the two free-form matches D726 and D914) on <dll>, twice each
# (with the match camera and without it), and
#   1. compares both slots frame by frame with the real-Melee recordings (ENTERA = all 14 fields bit-for-bit), and
#   2. compares, byte for byte, the CSV, the item records + seed and the per-step seed with the same runs of the reference DLL.
# Exit code 0 = PASS, 1 = FAIL (the report says where), 2 = setup problem.
#
# Options:
#   --ref DLL        reference DLL (default MELEE_REF_DLL; unset means the bench stops)
#   --no-ref         only compare with the truth; then every recording must be ENTERA
#   --work DIR       work directory (default MELEE_BENCH_WORK or %TEMP%\melee-bench); derived data and outputs only
#   --jobs N         parallel host processes (default cores - 2)
#   --only A,B,...   restrict to these recordings (debugging; the verdict then counts only them)
#   --strict-cam     a camera-readout difference against the reference is a failure (default: reported only)
#   --allow-diff     byte differences against the reference are reported but do not fail (truth must still not get worse)
#   --allow-missing  do not fail when a recording file is missing
set -u
. "$(dirname "${BASH_SOURCE[0]}")/common.sh"

DUT_SRC="" REF_SRC="" NOREF=0 ONLY="" STRICT_CAM=0 ALLOW_DIFF=0 ALLOW_MISSING=0 WORK=""
while [ $# -gt 0 ]; do
    case "$1" in
        --ref) REF_SRC="$2"; shift 2 ;;
        --no-ref) NOREF=1; shift ;;
        --work) WORK="$2"; shift 2 ;;
        --jobs) JOBS="$2"; shift 2 ;;
        --only) ONLY="$2"; shift 2 ;;
        --strict-cam) STRICT_CAM=1; shift ;;
        --allow-diff) ALLOW_DIFF=1; shift ;;
        --allow-missing) ALLOW_MISSING=1; shift ;;
        -h|--help) sed -n 2,21p "$0"; exit 0 ;;
        -*) die "unknown option $1" ;;
        *) if [ -z "$DUT_SRC" ]; then DUT_SRC="$1"; else die "two DLLs given; the second one goes after --ref"; fi; shift ;;
    esac
done
[ -n "$DUT_SRC" ] || die "usage: run_bench.sh <dll> [--ref <dll> | --no-ref] [--work DIR] [--jobs N]   (--help for more)"
DUT_SRC=$(U "$DUT_SRC")
if [ -n "$REF_SRC" ]; then REF_SRC=$(U "$REF_SRC"); fi

bench_setup_common
if [ "$NOREF" = 0 ] && [ -z "$REF_SRC" ]; then REF_SRC="$REF_L"; fi
T0=$(date +%s)
say "work directory: $WORK  (jobs $JOBS)"
build_host bench_host "$BENCH_DIR/host/bench_host.c"
export WORK WORK_WIN FILES_WIN BENCH_DIR HOST="$WORK/host/bench_host.exe"

# ---- world (Final Destination collision, stage points, camera block) and truth, derived from the user's files ----
ensure_world
ensure_truth
RECS="$WORK/truth/recs.txt"
if [ -n "$ONLY" ]; then
    RECS="$WORK/truth/recs.only"
    : > "$RECS"
    for r in $(echo "$ONLY" | tr ',' ' '); do grep -E "^$r " "$WORK/truth/recs.txt" >> "$RECS"; done
    [ -s "$RECS" ] || die "--only matches no recording"
fi
NREC=$(wc -l < "$RECS")
MISSING=0
if [ -z "$ONLY" ] && [ "$NREC" -lt 29 ]; then
    MISSING=$((29 - NREC))
    say "WARNING only $NREC of 29 recordings are available (check MELEE_TRUTH_DIR, MELEE_SLP_D726, MELEE_SLP_D914)"
fi

# ---- DLLs ----
prepare_dll dut "$DUT_SRC"; DUT_WIN="$DLL_WIN"; DUT_MD5="$DLL_MD5"; DUT_EXPORTS="$DLL_EXPORTS"
DUT_CAM=0; if has_export mtb_set_stage_camera && has_export mtb_read_camera; then DUT_CAM=1; fi
say "DUT $DUT_SRC  md5 $DUT_MD5  camera API: $DUT_CAM"
REF_TAG="-"
if [ "$NOREF" = 0 ]; then
    prepare_dll ref "$REF_SRC"; REF_WIN="$DLL_WIN"; REF_MD5="$DLL_MD5"
    REF_CAM=0; if has_export mtb_set_stage_camera && has_export mtb_read_camera; then REF_CAM=1; fi
    say "REF $REF_SRC  md5 $REF_MD5  camera API: $REF_CAM"
    REF_TAG="ref-${REF_MD5:0:8}"
    export DLLW_ref="$REF_WIN" HASCAM_ref="$REF_CAM"
fi
# exports the bench would silently do without (no items, no match camera): against the reference, every export it has;
# without a reference, the optional ones the bench uses
LOST=""
if [ "$NOREF" = 0 ]; then WANT="$DLL_EXPORTS"; else WANT=" mtb_read_items mtb_set_stage_camera mtb_read_camera "; fi
for e in $WANT; do case "$DUT_EXPORTS" in *" $e "*) ;; *) LOST="$LOST $e" ;; esac; done
LOST="${LOST# }"
if [ -n "$LOST" ]; then say "WARNING the DUT lacks exports: $LOST"; fi
export DLLW_dut="$DUT_WIN" HASCAM_dut="$DUT_CAM"
DUT_TAG="dut-${DUT_MD5:0:8}"

# ---- calibration: P2 idles through the whole recording, so its animation phase when the recording starts depends on how
#      many neutral steps preceded it; the count is picked per recording (with the reference DLL, or with the DLL under
#      test when there is no reference) so that P2 shows the real game's action and action frame at the first frame ----
CAL_TAG=ref; CAL_MD5=${REF_MD5:-}
if [ "$NOREF" = 1 ]; then CAL_TAG=dut; CAL_MD5=$DUT_MD5; fi
ckey="$CAL_MD5 $HOST_STAMP $wkey $tkey"
if [ "$(cat "$WORK/ncal/.key" 2>/dev/null)" != "$ckey" ] || [ -n "$ONLY" ]; then
    mkdir -p "$WORK/ncal"; if [ -n "$ONLY" ]; then rm -f "$WORK/ncal/.key"; else rm -f "$WORK/ncal"/*; fi
    say "calibrating the neutral-step count of $NREC recordings with the $CAL_TAG DLL"
    awk -v t="$CAL_TAG" '{print "probe ncal " $1 " " t}' "$RECS" | xargs -P "$JOBS" -L 1 bash "$BENCH_DIR/bench_job.sh"
    [ -n "$ONLY" ] || echo "$ckey" > "$WORK/ncal/.key"
fi
for r in $(awk '{print $1}' "$RECS"); do
    [ -s "$WORK/ncal/$r" ] || die "calibration failed for $r: $(head -c 300 "$WORK/ncal/$r.probe" 2>/dev/null) $(head -c 300 "$WORK/ncal/$r.err" 2>/dev/null)"
done

# ---- runs ----
JOBLIST="$WORK/jobs.$$.txt"; : > "$JOBLIST"
mkdir -p "$WORK/runs/$DUT_TAG"; rm -f "$WORK/runs/$DUT_TAG"/*
for r in $(awk '{print $1}' "$RECS"); do for m in cam nc; do echo "run runs/$DUT_TAG $m $r dut" >> "$JOBLIST"; done; done
if [ "$NOREF" = 0 ]; then
    rkey="$REF_MD5 $HOST_STAMP $wkey $tkey $ckey"
    if [ "$(cat "$WORK/runs/$REF_TAG/.key" 2>/dev/null)" != "$rkey" ] || [ -n "$ONLY" ]; then
        mkdir -p "$WORK/runs/$REF_TAG"; rm -f "$WORK/runs/$REF_TAG"/* "$WORK/runs/$REF_TAG/.key"
        for r in $(awk '{print $1}' "$RECS"); do for m in cam nc; do echo "run runs/$REF_TAG $m $r ref" >> "$JOBLIST"; done; done
        [ -n "$ONLY" ] || REF_KEY_NEW="$rkey"   # written below, once every reference run has its DONE line
    else
        say "reference runs are up to date ($REF_TAG)"
    fi
fi
say "running $(wc -l < "$JOBLIST") host processes"
xargs -P "$JOBS" -L 1 bash "$BENCH_DIR/bench_job.sh" < "$JOBLIST" > "$WORK/runs/$DUT_TAG/jobs.log" 2>&1
rm -f "$JOBLIST"
if [ -n "${REF_KEY_NEW:-}" ] && [ "$(grep -l '^DONE' "$WORK/runs/$REF_TAG"/*.log 2>/dev/null | wc -l)" -eq $((2 * NREC)) ]; then
    echo "$REF_KEY_NEW" > "$WORK/runs/$REF_TAG/.key"
fi
bad=$(grep -vc ' exit 0 ' "$WORK/runs/$DUT_TAG/jobs.log")
if [ "$bad" != 0 ]; then say "WARNING $bad host process(es) exited non-zero (see $WORK/runs/*/*.log)"; fi

# ---- report ----
say "comparing"
ARGS=(--work "$WORK_WIN" --recs "$(W "$RECS")" --dut "$DUT_TAG" --ref "$REF_TAG" --dut-name "$DUT_SRC md5 $DUT_MD5")
if [ "$NOREF" = 0 ]; then ARGS+=(--ref-name "$REF_SRC md5 $REF_MD5"); fi
if [ -n "$LOST" ]; then ARGS+=(--lost-exports "$LOST"); fi
if [ "$STRICT_CAM" = 1 ]; then ARGS+=(--strict-cam); fi
if [ "$ALLOW_DIFF" = 1 ]; then ARGS+=(--allow-diff); fi
if [ "$NOREF" = 1 ]; then ARGS+=(--expect-truth-all); fi
if [ "$MISSING" -gt 0 ] && [ "$ALLOW_MISSING" = 0 ]; then ARGS+=(--missing "$MISSING"); fi
PYTOOL report "${ARGS[@]}"; rc=$?
say "done in $(( $(date +%s) - T0 )) s; report: $WORK/runs/$DUT_TAG/report.txt"
exit $rc
