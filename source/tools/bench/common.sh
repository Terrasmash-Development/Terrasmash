#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# common.sh -- shared setup of run_bench.sh and run_soak.sh (sourced, never run).
#
# Supported shell: Git Bash (MSYS2) on Windows. The hosts are Windows programs that load melee_core.dll, so they run on
# the Windows side; only the C compiler lives in WSL (x86_64-w64-mingw32-gcc), and it is reached through `wsl.exe`.
# Every path in the configuration may be a Windows path or an MSYS path.
#
# Configuration, in this order of precedence: environment > tools/bench/bench.conf > empty.
# Empty is inert: bench_setup_common stops before it looks for a file.
BENCH_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

[ -f "$BENCH_DIR/bench.conf" ] && . "$BENCH_DIR/bench.conf"

: "${MELEE_FILES:=}"          # the game's extracted files (GrNLa.dat, Pl*.dat, ...)
: "${MELEE_TRUTH_DIR:=}"      # the 27 real-Melee recordings: <NAME>.slp + <NAME>.meta.json
: "${MELEE_SLP_D726:=}"       # free-form match
: "${MELEE_SLP_D914:=}"       # free-form match
: "${MELEE_REF_DLL:=}"        # reference DLL, read only
: "${MTB_H_DIR:=$BENCH_DIR/host}"                            # directory holding the mtb.h the hosts are built against
: "${MELEE_WSL_DISTRO:=Ubuntu-24.04}"                        # the WSL distribution that has the mingw cross compiler
: "${MELEE_MINGW_CC:=x86_64-w64-mingw32-gcc}"

export MSYS2_ARG_CONV_EXCL='*'   # no automatic path rewriting: every path handed to a Windows program is converted here

die() { echo "bench: $*" >&2; exit 2; }
say() { echo "[$(date +%H:%M:%S)] $*"; }

U() { case "$1" in '\\'*|//*) printf '%s' "${1//\\//}" ;; *) cygpath -u "$1" ;; esac; }   # any path -> MSYS path (/c/..., //server/share)
W() { cygpath -w "$1"; }         # any path -> Windows path (C:\...)
# WSLP PATH: the /mnt/x/... form of a path, for the arguments of wsl.exe
WSLP() { W "$1" | sed -E 's|^([A-Za-z]):|/mnt/\L\1|; s|\\|/|g'; }

need_tool() { command -v "$1" >/dev/null 2>&1 || die "missing tool: $1 ($2)"; }
need_file() { [ -e "$1" ] || die "missing $2: $1"; }
md5_of() { md5sum "$1" | cut -c1-32; }

# The Python half, always run isolated. Arguments that are paths must already be Windows paths.
PYTOOL() { python -I "$(W "$BENCH_DIR/py/bench_tool.py")" "$@"; }
PYSOAK() { python -I "$(W "$BENCH_DIR/py/soak_tool.py")" "$@"; }

# check the toolchain and resolve the configured paths
bench_setup_common() {
    [ -n "$MELEE_FILES" ] || die "MELEE_FILES is unset"
    [ -n "$MELEE_TRUTH_DIR" ] || die "MELEE_TRUTH_DIR is unset"
    [ -n "$MELEE_SLP_D726" ] || die "MELEE_SLP_D726 is unset"
    [ -n "$MELEE_SLP_D914" ] || die "MELEE_SLP_D914 is unset"
    [ -n "$MELEE_REF_DLL" ] || die "MELEE_REF_DLL is unset"
    need_tool python "Python 3 for Windows"
    need_tool cygpath "run this in Git Bash"
    need_tool wsl.exe "WSL with $MELEE_MINGW_CC is needed to build the hosts"
    FILES_L=$(U "$MELEE_FILES");  FILES_WIN=$(W "$FILES_L")
    TRUTH_L=$(U "$MELEE_TRUTH_DIR")
    D726_L=$(U "$MELEE_SLP_D726");  D914_L=$(U "$MELEE_SLP_D914")
    REF_L=$(U "$MELEE_REF_DLL")
    need_file "$FILES_L/GrNLa.dat" "game files (MELEE_FILES)"
    need_file "$FILES_L/PlCo.dat" "game files (MELEE_FILES)"
    need_file "$MTB_H_DIR/mtb.h" "mtb.h (MTB_H_DIR)"
    [ -n "${WORK:-}" ] || WORK="${MELEE_BENCH_WORK:-$(U "${TEMP:-C:\\Windows\\Temp}")/melee-bench}"
    WORK=$(U "$WORK"); mkdir -p "$WORK" || die "cannot create the work directory $WORK"
    WORK_WIN=$(W "$WORK")
    JOBS="${JOBS:-${MELEE_BENCH_JOBS:-$(( $(nproc) > 3 ? $(nproc) - 2 : 1 ))}}"
}

# win_in_work SUBPATH: Windows path of $WORK/SUBPATH
win_in_work() { local p="${1//\//\\}"; printf '%s\\%s' "$WORK_WIN" "$p"; }

# prepare_dll LABEL SRC: copies the DLL to $WORK/dll/LABEL-<md5>.dll and sets DLL_L (MSYS path), DLL_WIN, DLL_MD5,
# DLL_EXPORTS (space separated names of its exports).
prepare_dll() {
    local label="$1" src="$2"
    need_file "$src" "DLL ($label)"
    DLL_MD5=$(md5_of "$src")
    mkdir -p "$WORK/dll"
    DLL_L="$WORK/dll/$label-${DLL_MD5:0:8}.dll"
    [ -f "$DLL_L" ] && [ "$(md5_of "$DLL_L")" = "$DLL_MD5" ] || cp -f "$src" "$DLL_L"
    DLL_WIN=$(W "$DLL_L")
    DLL_EXPORTS=" $(PYTOOL pe-info "$DLL_WIN" | tr -d '\r' | awk '$1=="export"{printf "%s ", $2}')"
    case "$DLL_EXPORTS" in *" mtb_handshake "*) ;; *) die "$src is not a melee_core.dll (no mtb_handshake export)" ;; esac
}
has_export() { case "$DLL_EXPORTS" in *" $1 "*) return 0 ;; esac; return 1; }

# build_host NAME SRC: builds $WORK/host/NAME.exe when the source or mtb.h changed (stamp = md5 of both)
build_host() {
    local name="$1" src="$2"
    mkdir -p "$WORK/host"
    local stamp; stamp=$(cat "$src" "$MTB_H_DIR/mtb.h" | md5sum | cut -c1-32)
    if [ ! -f "$WORK/host/$name.exe" ] || [ "$(cat "$WORK/host/$name.stamp" 2>/dev/null)" != "$stamp" ]; then
        say "building $name.exe (WSL $MELEE_WSL_DISTRO, $MELEE_MINGW_CC)"
        wsl.exe -d "$MELEE_WSL_DISTRO" -e "$MELEE_MINGW_CC" -O2 -Wall -Wno-unused-function -Wno-misleading-indentation -I "$(WSLP "$MTB_H_DIR")" "$(WSLP "$src")" \
            -o "$(WSLP "$WORK/host/$name.exe")" || die "the host $name did not compile (is $MELEE_MINGW_CC installed in $MELEE_WSL_DISTRO?)"
        echo "$stamp" > "$WORK/host/$name.stamp"
    fi
    HOST_STAMP="$stamp"
}

# ensure_world: Final Destination collision, stage points and camera block derived from GrNLa.dat into $WORK/world (sets wkey)
ensure_world() {
    wkey="$(md5_of "$FILES_L/GrNLa.dat")-$(md5_of "$BENCH_DIR/py/bench_tool.py")"
    if [ "$(cat "$WORK/world/.key" 2>/dev/null)" != "$wkey" ]; then
        PYTOOL world "$(W "$FILES_L")" "$(W "$WORK/world")" || die "could not read GrNLa.dat"
        echo "$wkey" > "$WORK/world/.key"
    fi
}

# ensure_truth: the 29 recordings (inputs, truth, run line) into $WORK/truth (sets tkey)
ensure_truth() {
    tkey="$(md5_of "$BENCH_DIR/py/bench_tool.py")"
    local f
    for f in "$TRUTH_L"/*.slp "$D726_L" "$D914_L"; do [ -f "$f" ] && tkey="$tkey $(stat -c '%n %s %Y' "$f")"; done
    tkey=$(echo "$tkey" | md5sum | cut -c1-32)
    if [ "$(cat "$WORK/truth/.key" 2>/dev/null)" != "$tkey" ]; then
        rm -rf "$WORK/truth"
        PYTOOL truth "$(W "$WORK/truth")" --truth-dir "$(W "$TRUTH_L")" --extra "D726=$(W "$D726_L")" --extra "D914=$(W "$D914_L")" || die "no recording could be read"
        echo "$tkey" > "$WORK/truth/.key"
    fi
}
