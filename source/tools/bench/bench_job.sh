#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# bench_job.sh -- one bench_host run (called by run_bench.sh through xargs; not meant to be run by hand).
#   bench_job.sh probe NCAL_REL REC TAG            calibration probe of REC with the DLL of TAG -> $WORK/NCAL_REL/REC (+ .probe, .why)
#   bench_job.sh run   RUN_REL MODE REC TAG        one recording, MODE cam|nc -> $WORK/RUN_REL/REC.MODE.{csv,items,side,camrd,log}
# Environment from run_bench.sh: WORK, WORK_WIN, FILES_WIN, HOST (MSYS path of bench_host.exe), BENCH_DIR, and per TAG
# (dut, ref): DLLW_<tag> (Windows path of the DLL copy), HASCAM_<tag> (1 if it exports the camera API).
set -u
export MSYS2_ARG_CONV_EXCL='*'
win() { local p="${1//\//\\}"; printf '%s\\%s' "$WORK_WIN" "$p"; }
what="$1"; shift

# The recording's run line: meta.txt = FIRST LAST X0 F0 X1 F1 CK0 CK1 ...
rec_args() { # REC -> sets ST LA X0 F0 X1 F1 C0 C1
    read -r ST LA X0 F0 X1 F1 C0 C1 _ < "$WORK/truth/$1/meta.txt"
    # POPO: the Ice Climbers leader is mid-motion at the arm frame; the verified bench starts it at stage point 0 instead.
    if [ "$1" = POPO ]; then X0=$(awk '$1==0{print $2}' "$WORK/world/pts.txt"); fi
    return 0
}
dll_of() { local v="DLLW_$1"; printf '%s' "${!v}"; }
hascam() { local v="HASCAM_$1"; printf '%s' "${!v}"; }

if [ "$what" = probe ]; then
    NCAL="$1" REC="$2" TAG="$3"
    rec_args "$REC"
    CAMW=-; if [ "$(hascam "$TAG")" = 1 ]; then CAMW=$(win world/cam.txt); fi
    "$HOST" probe dll="$(dll_of "$TAG")" files="$FILES_WIN" coll="$(win world/coll.txt)" pts="$(win world/pts.txt)" cam="$CAMW" \
        x0=$X0 f0=$F0 x1=$X1 f1=$F1 ck0=$C0 ck1=$C1 maxn=400 > "$WORK/$NCAL/$REC.probe" 2> "$WORK/$NCAL/$REC.err"
    python -I "$(cygpath -w "$BENCH_DIR/py/bench_tool.py")" pick "$(cygpath -w "$WORK/$NCAL/$REC.probe")" "$(cygpath -w "$WORK/truth/$REC")" \
        > "$WORK/$NCAL/$REC" 2> "$WORK/$NCAL/$REC.why"
    exit 0
fi

RUN="$1" MODE="$2" REC="$3" TAG="$4"
rec_args "$REC"
CAMW=-; if [ "$MODE" = cam ] && [ "$(hascam "$TAG")" = 1 ]; then CAMW=$(win world/cam.txt); fi
N=$(cat "$WORK/ncal/$REC")
timeout 900 "$HOST" run dll="$(dll_of "$TAG")" files="$FILES_WIN" coll="$(win world/coll.txt)" pts="$(win world/pts.txt)" cam="$CAMW" \
    inputs="$(win truth/$REC/in.txt)" neutral=$N first=$ST last=$LA x0=$X0 f0=$F0 x1=$X1 f1=$F1 ck0=$C0 ck1=$C1 \
    out="$(win $RUN/$REC.$MODE)" > "$WORK/$RUN/$REC.$MODE.log" 2>&1
echo "$REC $MODE exit $? N=$N $(grep -h 'DONE\|FAIL' "$WORK/$RUN/$REC.$MODE.log" | head -1 | cut -c1-110)"
