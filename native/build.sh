#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# core/build.sh -- melee_core.dll (MTB v2) for Windows x64 with the mingw-w64 toolchain of
# build-win. Reads build-win/ and src/ of the melee-pc root; writes only inside the directory
# that holds THIS script (so a copy of core/ elsewhere builds into itself and never touches the
# original). The root is $MELEE_PC_ROOT, or ~/melee-pc. One command, then exits.
# v2.4 (agent:kirby-camera): MTB_HSD_FMA, MTB_MSL_TRIG, MTB_GAME_FMA and MTB_MTX_FMA are ON unless set to 0, so a build
# without flags is the one that replays the 29 truth recordings bit for bit (MeleeTerraria docs/ENGINE_RESIDUALS.md 3).
set -u
C=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
ROOT=${MELEE_PC_ROOT:-$HOME/melee-pc}
cd "$ROOT" || { echo "PARADA: no root $ROOT"; exit 1; }
B=${MTB_BUILD_DIR:-$C/build}; O=${MTB_OUT_DIR:-$C/out}; L=$O/logs  # MTB_*_DIR: build elsewhere without touching out/
# v2.3 (agent:engine-residuals-2): with MTB_GAME_FMA=1 and the tag camacc (in the default set), mtb_read_camera reads
# the static game_camera through the accessor that core/game_fma.py appends to a copy of cm/camera.c.
if [ "${MTB_GAME_FMA:-1}" = 1 ] && [[ " ${MTB_GAME_FMA_FILES:-camacc} " == *" camacc "* ]]; then MTB_CORE_CFLAGS="${MTB_CORE_CFLAGS:-} -DMTB_CAMACC=1"; fi
# v2.6 (agent:w1-hit-bridge): with the tag hitacc (in the default set) the hit bridge (src/mtb_hit.c) has its drain and the
# accessor of dmg_log0_idx that core/game_fma.py adds to copies of ft/fighter.c and ft/ftcoll.c.
if [ "${MTB_GAME_FMA:-1}" = 1 ] && [[ " ${MTB_GAME_FMA_FILES:-hitacc} " == *" hitacc "* ]]; then MTB_CORE_CFLAGS="${MTB_CORE_CFLAGS:-} -DMTB_HITACC=1"; fi
# v2.44 (agent:d2b-grabs): with the tag grabacc (in the default set) mtb_grab.c has its two hooks (the phantom grab's drain in
# Fighter_procGrabColl, the body block in ftCommon_8007E0E4); without it mtb_grab_phantom is MTB_E_UNSUPPORTED and no body pushes.
if [ "${MTB_GAME_FMA:-1}" = 1 ] && [[ " ${MTB_GAME_FMA_FILES:-grabacc} " == *" grabacc "* ]]; then MTB_CORE_CFLAGS="${MTB_CORE_CFLAGS:-} -DMTB_GRABACC=1"; fi
# v2.50 (agent:phantoms-unlimited): with the tag lbury (in the default set) a logical bury spawns Melee's mound (efSync 1095) whose
# update core/game_fma.py hands to mtb_grab.c; without it the logical bury runs without a mound.
if [ "${MTB_GAME_FMA:-1}" = 1 ] && [[ " ${MTB_GAME_FMA_FILES:-lbury} " == *" lbury "* ]]; then MTB_CORE_CFLAGS="${MTB_CORE_CFLAGS:-} -DMTB_LBURYACC=1"; fi
# v2.11 (agent:w1-modes): core/game_fma.py tag modesacc (on by default, MTB_GAME_FMA_MODESACC=0 = off) gives
# mtb_set_match the stamina rules (mtb.h "damage modes (v2.11)"); without it stamina is MTB_E_UNSUPPORTED.
if [ "${MTB_GAME_FMA:-1}" = 1 ] && [ "${MTB_GAME_FMA_MODESACC:-1}" != 0 ]; then MTB_CORE_CFLAGS="${MTB_CORE_CFLAGS:-} -DMTB_MODESACC=1"; fi
CC=x86_64-w64-mingw32-gcc
CXX=x86_64-w64-mingw32-g++
OBJCOPY=x86_64-w64-mingw32-objcopy
OBJDUMP=x86_64-w64-mingw32-objdump
NM=x86_64-w64-mingw32-nm
AR=x86_64-w64-mingw32-ar
GAME_SRC=build-win/libmelee_game.a
MTX=build-win/extern/aurora/libaurora_mtx.a
GAME=$B/libmelee_game_core.a
WINDEFS="-D_WIN32_WINNT=0x0A00 -DWINVER=0x0A00 -DNTDDI_VERSION=0x0A000000"
rm -rf $B $O
mkdir -p $B/arx $O $L
fail() { echo "PARADA: $*"; exit 1; }
md5_game_before=$(md5sum $GAME_SRC | cut -d' ' -f1)

echo "=== 1. flags of the project itself (build-win/compile_commands.json; Python only reads)"
# Paths in the database are absolute. Strip this checkout ($MELEE_PC_ROOT or the
# default). A cmake launcher prefix is removed so field 1 stays the compiler,
# which is already the case when the database has no launcher.
python3 -I - "$ROOT" > $B/cmds.txt <<'PY'
import json, os, shlex, sys
root = sys.argv[1]
cc = json.load(open("build-win/compile_commands.json"))
port = {"src/pc/os.c", "src/pc/region.c", "src/pc/misc.c", "src/pc/melee_state_pe.c",
        "src/pc/file_cache.cpp"}
def unwrap(args):
    for a in args[:8]:
        if a.replace("\\", "/").endswith("pe_snapshot_compile.py") and "--" in args:
            return args[args.index("--") + 1:]
    return args
def rel_of(path):
    p = path.replace("\\", "/")
    root_n = root.replace("\\", "/").rstrip("/")
    if p.startswith(root_n + "/"):
        return p[len(root_n) + 1:]
    try:
        rp = os.path.realpath(path).replace("\\", "/")
        rr = os.path.realpath(root).replace("\\", "/").rstrip("/")
        if rp.startswith(rr + "/"):
            return rp[len(rr) + 1:]
    except OSError:
        pass
    return p
def strip(args):
    out, skip = [], False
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
game = None
seen = set()
for e in cc:
    args = unwrap(shlex.split(e["command"]) if "command" in e else list(e["arguments"]))
    if not args:
        continue
    rel = rel_of(e["file"])
    if rel == "src/melee/ft/fighter.c":
        game = args
    if rel == "src/pc/audio.c":  # v2.9 (agent:w1-sounds): its flags compile core/src/mtb_audio_ax.c
        print("AUDIO\t%s\t%s\t%s" % (args[0], rel, shlex.join(strip(args))))
    if (rel in port or (rel.startswith("src/pc/libm/") and rel.endswith(".c"))) and rel not in seen:
        seen.add(rel)
        print("PORT\t%s\t%s\t%s" % (args[0], rel, shlex.join(strip(args))))
if not game:
    sys.exit("no flags for fighter.c")
print("GAME\t%s\t-\t%s" % (game[0], shlex.join(strip(game))))
PY
awk -F'\t' '{print "  " $1, $3}' $B/cmds.txt
GAMEFLAGS=$(awk -F'\t' '$1=="GAME"{print $4}' $B/cmds.txt)
[ -n "$GAMEFLAGS" ] || fail "no flags for fighter.c"
AUDIOFLAGS=$(awk -F'\t' '$1=="AUDIO"{print $4}' $B/cmds.txt)  # v2.9 (agent:w1-sounds)
[ -n "$AUDIOFLAGS" ] || fail "no flags for src/pc/audio.c"

# Renames an object's writable sections into the port's rollback sections, exactly like
# tools/pe_snapshot_compile.py (.data* -> .mld$M*, .bss* -> .mlb$M*), and refuses COMMON.
snap_rename() {
  local o=$1 n args=()
  for n in $($OBJDUMP -h "$o" | awk '$1 ~ /^[0-9]+$/ {print $2}'); do
    case "$n" in
      .data|.data\$*|.data.*) args+=(--rename-section "$n=.mld\$M${n#.data}") ;;
      .bss|.bss\$*|.bss.*) args+=(--rename-section "$n=.mlb\$M${n#.bss}") ;;
    esac
  done
  if [ ${#args[@]} -gt 0 ]; then
    $OBJCOPY "${args[@]}" "$o" "$o.tmp" && mv "$o.tmp" "$o" || return 1
  fi
  if $OBJDUMP -t "$o" | awk '/\(sec +0\)/ { if ($(NF-1) !~ /^0x0+$/) bad = 1 } END { exit bad ? 0 : 1 }'; then
    echo "COMMON symbol in $o"; return 1
  fi
}

echo "=== 2. compile"
SNAPOBJS=""
FAILED=0
while IFS=$'\t' read -r kind comp src flags; do
  [ "$kind" = "PORT" ] || continue
  if [ "${MTB_MSL_TRIG:-1}" = 1 ]; then  # on by default (0 = musl): the GameCube trig (core/src/msl_trig.c) instead of musl, DLL only
    case "$src" in src/pc/libm/pc_sinf.c|src/pc/libm/pc_cosf.c|src/pc/libm/pc_tanf.c|src/pc/libm/pc_atanf.c)
      echo "  MTB_MSL_TRIG: $src replaced by core/src/msl_trig.c"; continue ;; esac
  fi
  base=$(basename "$src" | tr . _)
  case "$src" in
    src/pc/file_cache.cpp)
      o=$B/fc_clear.o
      eval "nice -n 19 $comp $flags -I$C/src -I$ROOT/src -g -o $o -c $C/src/fc_clear.cpp" 2> $L/cc_fc_clear.err \
        || { echo "FAILED fc_clear.cpp"; head -20 $L/cc_fc_clear.err; FAILED=1; } ;;
    src/pc/melee_state_pe.c)
      eval "nice -n 19 $comp $flags -o $B/markers.o -c $src" 2> $L/cc_markers.err \
        || { echo "FAILED $src"; head $L/cc_markers.err; FAILED=1; } ;;
    *)
      o=$B/port_$base.o
      if eval "nice -n 19 $comp $flags -o $o -c $src" 2> $L/cc_$base.err; then
        snap_rename $o || FAILED=1
        SNAPOBJS="$SNAPOBJS $o"
      else
        echo "FAILED $src"; head -8 $L/cc_$base.err; FAILED=1
      fi ;;
  esac
done < $B/cmds.txt
# ppc_fma: correctly rounded fmaf, linked before libmingwex (whose fmaf rounds several times); see src/ppc_fma.c
# msl_trig.c includes src/msl_tables.inc (gitignored). The generator reads MELEE_DOL.
# MELEE_MSL_R2 is an optional override of the seven math words; unset, it derives them.
if [ "${MTB_MSL_TRIG:-1}" = 1 ]; then
  echo "=== 2b. msl tables (gen_msl_tables.py)"
  python3 -I $C/gen_msl_tables.py "$ROOT" || fail "gen_msl_tables"
fi
CORE_EXTRA=""; [ "${MTB_MSL_TRIG:-1}" = 1 ] && CORE_EXTRA="msl_trig"
for p in mtb_core mtb_hit mtb_grab pcvalues pcvalues_mtb hwdata gxmath hwanswers ppc_fma $CORE_EXTRA mtb_coll mtb_nana mtb_audio mtb_items mtb_stats; do  # mtb_hit: v2.6 hit bridge; mtb_grab: v2.44 (agent:d2b-grabs); mtb_coll: v2.7; mtb_nana: v2.8 (agent:w1-nana); v2.9: + mtb_audio
  if eval "nice -n 19 $CC $GAMEFLAGS ${MTB_CORE_CFLAGS:-} -g -I$C/src -o $B/$p.o -c $C/src/$p.c" 2> $L/cc_$p.err; then
    snap_rename $B/$p.o || FAILED=1
    SNAPOBJS="$SNAPOBJS $B/$p.o"
  else
    echo "FAILED $p.c"; head -30 $L/cc_$p.err; FAILED=1
  fi
done
# v2.9 (agent:w1-sounds): the port's software AX mixer, src/pc/audio.c, unchanged (core/src/mtb_audio_ax.c includes it)
if eval "nice -n 19 $CC $AUDIOFLAGS -g -I$C/src -I$ROOT/src -o $B/mtb_audio_ax.o -c $C/src/mtb_audio_ax.c" 2> $L/cc_mtb_audio_ax.err; then
  snap_rename $B/mtb_audio_ax.o || FAILED=1
  SNAPOBJS="$SNAPOBJS $B/mtb_audio_ax.o"
else
  echo "FAILED mtb_audio_ax.c"; head -30 $L/cc_mtb_audio_ax.err; FAILED=1
fi
nice -n 19 $CC $WINDEFS -O2 -g -Wall -Wextra -fno-common -I$C/src -o $B/mtb_audio_api.o -c $C/src/mtb_audio_api.c 2> $L/cc_mtb_audio_api.err \
  || { echo "FAILED mtb_audio_api.c"; cat $L/cc_mtb_audio_api.err; FAILED=1; }
# v2.9 attempt 2 (agent:snd-harden): the checks of the sound files, compiled like mtb_audio_api.c (host C, not renamed)
nice -n 19 $CC $WINDEFS -O2 -g -Wall -Wextra -fno-common -I$C/src -o $B/mtb_audio_check.o -c $C/src/mtb_audio_check.c 2> $L/cc_mtb_audio_check.err \
  || { echo "FAILED mtb_audio_check.c"; cat $L/cc_mtb_audio_check.err; FAILED=1; }
nice -n 19 $CC $WINDEFS -O2 -g -Wall -Wextra -fno-common -I$C/src -o $B/osalloc.o -c $C/src/osalloc.c 2> $L/cc_osalloc.err \
  && snap_rename $B/osalloc.o && SNAPOBJS="$SNAPOBJS $B/osalloc.o" || { echo "FAILED osalloc.c"; cat $L/cc_osalloc.err; FAILED=1; }
nice -n 19 $CC $WINDEFS -O2 -g -Wall -Wextra -fno-common -I$C/src -o $B/mtb_guard.o -c $C/src/mtb_guard.c 2> $L/cc_mtb_guard.err \
  || { echo "FAILED mtb_guard.c"; cat $L/cc_mtb_guard.err; FAILED=1; }
for e in osalloc mtb_guard mtb_audio_api mtb_audio_check mtb_audio_ax mtb_audio; do [ -s $L/cc_$e.err ] && { echo "warnings in $e.c:"; cat $L/cc_$e.err; }; done
[ $FAILED = 0 ] || fail "compile errors"
echo "  rollback-section objects: $(echo $SNAPOBJS | wc -w)"

echo "=== 3. copy of the game library with the objects the port leaves out of its rollback renamed too"
cp $GAME_SRC $GAME
[ -z "$($AR t $GAME | sort | uniq -d)" ] || fail "duplicate member names in the archive"
$OBJDUMP -h $GAME > $B/ar_sections.txt
awk '/:     file format/ { m = $1; sub(/:$/, "", m) }
     $1 ~ /^[0-9]+$/ && $2 ~ /^\.(data|bss)([$.].*)?$/ && $3 !~ /^0+$/ { print m }' $B/ar_sections.txt | sort -u > $B/plain_members.txt
# v2.12 (agent:engine-fire-bugs): src/pc/vtxarray.c stays out of the rollback, as the port leaves it: its table is
# calloc'd on the PROCESS heap (a render-only cache of GX array sizes) and only its pointer/count lived in the snapshot,
# so a restore across a grow() left s_table pointing at freed memory (ENGINE_FIRE_BUGS.md, rollback check).
[ "${MTB_FIRE_FIX:-1}" = 1 ] && sed -i '/^vtxarray\.c\.obj$/d' $B/plain_members.txt
echo "  members with ordinary .data/.bss: $(tr '\n' ' ' < $B/plain_members.txt)"
echo "  members already in .mld/.mlb: $(awk '/:     file format/ { m = $1 } $2 ~ /^\.ml[db]\$M/ { print m }' $B/ar_sections.txt | sort -u | wc -l)"
if [ -s $B/plain_members.txt ]; then
  ( cd $B/arx && $AR x ../libmelee_game_core.a $(cat ../plain_members.txt) ) || fail "ar x"
  for m in $(cat $B/plain_members.txt); do snap_rename $B/arx/$m || fail "rename $m"; done
  ( cd $B/arx && $AR r ../libmelee_game_core.a $(cat ../plain_members.txt) ) || fail "ar r"
fi
$OBJDUMP -h $GAME | awk '$1 ~ /^[0-9]+$/ && $2 ~ /^\.(data|bss)([$.].*)?$/ && $3 !~ /^0+$/' | wc -l | xargs echo "  ordinary .data/.bss left in the copy:"
# v2.9 attempt 2 (agent:snd-harden, core/src/mtb_audio.c): three statics of the game's sound code become global symbols in
# the copy, so the wrappers can test what synth.c:251/471 and axdriver.c wait on. Only the symbol binding changes (the
# code bytes of both members stay identical).
( cd $B/arx && $AR x ../libmelee_game_core.a synth.c.obj axdriver.c.obj ) || fail "ar x synth/axdriver"
$OBJCOPY --globalize-symbol=HSD_Synth_804D772C --globalize-symbol=sfxGroupDataReaddressCounter $B/arx/synth.c.obj || fail "globalize synth"
$OBJCOPY --globalize-symbol=AXDriver_804D77B0 $B/arx/axdriver.c.obj || fail "globalize axdriver"
( cd $B/arx && $AR r ../libmelee_game_core.a synth.c.obj axdriver.c.obj ) || fail "ar r synth/axdriver"
# v2.49 (agent:native-v249, MeleeTerraria row 115; core/src/mtb_korng.c): two statics of the particle generators become global
# symbols in the copy (the generator loop's cursor and the generators' id counter), so the KO explosion's private world can swap
# them around its own updates. Only the symbol binding changes (the code bytes of the member stay identical).
( cd $B/arx && $AR x ../libmelee_game_core.a generator.c.obj ) || fail "ar x generator"
$OBJCOPY --globalize-symbol=hsd_804D78F8 --globalize-symbol=lbl_804D6368 $B/arx/generator.c.obj || fail "globalize generator"
( cd $B/arx && $AR r ../libmelee_game_core.a generator.c.obj ) || fail "ar r generator"

if [ "${MTB_HSD_FMA:-1}" = 1 ]; then  # on by default (0 = off): Gekko fmadds in the HSD curve code (core/hsd_fma.py), DLL only
  echo "=== 3b. HSD curve interpolation with fused multiply-add (patched copies of fobj.c and spline.c)"
  python3 -I $C/hsd_fma.py "$ROOT" $B/hsd_fma || fail "hsd_fma"
  for m in fobj spline; do snap_rename $B/hsd_fma/$m.c.obj || fail "rename hsd_fma $m"; done
  $AR r $GAME $B/hsd_fma/fobj.c.obj $B/hsd_fma/spline.c.obj || fail "ar r hsd_fma"
fi
if [ "${MTB_GAME_FMA:-1}" = 1 ]; then  # on by default (0 = off): game statements MWCC fused (core/game_fma.py, read in main.dol), DLL only
  echo "=== 3c. MWCC fusions in game code (core/game_fma.py: ${MTB_GAME_FMA_FILES:-its default tags})"
  python3 -I $C/game_fma.py "$ROOT" $B/game_fma || fail "game_fma"
  for o in $B/game_fma/*.c.obj; do snap_rename $o || fail "rename $o"; done
  $AR r $GAME $B/game_fma/*.c.obj || fail "ar r game_fma"
fi
# v2.7 attempt 3 (agent:w1-collision): MTB_COLL_CAP on by default (0 = the uncapped loops of v2.5), DLL only
if [ "${MTB_COLL_CAP:-1}" = 1 ]; then
  echo "=== 3c2. collision loop cap (core/coll_src.py: patched copy of mp/mpcoll.c; COLLISION_MELEE.md Intento 3)"
  python3 -I $C/coll_src.py "$ROOT" $B/coll_src || fail "coll_src"
  for o in $B/coll_src/*.c.obj; do snap_rename $o || fail "rename $o"; done
  $AR r $GAME $B/coll_src/*.c.obj || fail "ar r coll_src"
fi
if [ "${MTB_MTX_FMA:-1}" = 1 ]; then  # PSMTXConcat's fused rounding in aurora's C_MTXConcat (core/mtx_fma.py), DLL only
  echo "=== 3d. aurora C_MTXConcat with the Gekko's PSMTXConcat rounding (patched copy of mtx.c, copy of libaurora_mtx.a)"
  python3 -I $C/mtx_fma.py "$ROOT" $B/mtx_fma || fail "mtx_fma"
  cp $MTX $B/libaurora_mtx_fma.a && $AR r $B/libaurora_mtx_fma.a $B/mtx_fma/mtx.c.obj || fail "ar r mtx_fma"
  MTX=$B/libaurora_mtx_fma.a
fi
if [ "${MTB_FIRE_FIX:-1}" = 1 ]; then  # v2.12 (agent:engine-fire-bugs): on by default (0 = v2.5's game code), DLL only
  echo "=== 3e. engine fire fixes (core/fire_src.py: patched copies of ft_0D31.c, ftkirby.c and ftpikachuspeciallw.c; ENGINE_FIRE_BUGS.md)"
  python3 -I $C/fire_src.py "$ROOT" $B/fire_src || fail "fire_src"
  for o in $B/fire_src/*.c.obj; do snap_rename $o || fail "rename $o"; done
  $AR r $GAME $B/fire_src/*.c.obj || fail "ar r fire_src"
  nice -n 19 $CC $WINDEFS -O2 -g -Wall -Wextra -fno-common -I$C/src -o $B/mtb_fire.o -c $C/src/mtb_fire.c 2> $L/cc_mtb_fire.err \
    && snap_rename $B/mtb_fire.o && SNAPOBJS="$SNAPOBJS $B/mtb_fire.o" || { cat $L/cc_mtb_fire.err; fail "mtb_fire.c"; }
fi
# v2.16 (agent:engine-resid3): the residual fixes of core/resid3_src.py (patched copies of ftparts.c, ground.c and
# ftCo_0A01.c; MeleeTerraria docs/ENGINE_RESIDUALS_3.md), on by default (MTB_RESID3_FIX=0 = v2.5's game code), and
# src/mtb_resid3.c (mtbr3_fmad, the start lock, the lava device, mtb_resid3_fixes), always linked.
R3BITS=0
if [ "${MTB_RESID3_FIX:-1}" = 1 ]; then
  echo "=== 3f. engine residuals (core/resid3_src.py: ${MTB_RESID3_FILES:-idkey nanafollow})"
  python3 -I $C/resid3_src.py "$ROOT" $B/resid3_src || fail "resid3_src"
  for o in $B/resid3_src/*.c.obj; do snap_rename $o || fail "rename $o"; done
  $AR r $GAME $B/resid3_src/*.c.obj || fail "ar r resid3_src"
  [[ " ${MTB_RESID3_FILES:-idkey nanafollow} " == *" idkey "* ]] && R3BITS=$((R3BITS | 1))
  [[ " ${MTB_RESID3_FILES:-idkey nanafollow} " == *" nanafollow "* ]] && R3BITS=$((R3BITS | 2))
fi
eval "nice -n 19 $CC $GAMEFLAGS ${MTB_CORE_CFLAGS:-} -DMTB_RESID3_FIXES_BUILT=${R3BITS}u -g -I$C/src -o $B/mtb_resid3.o -c $C/src/mtb_resid3.c" 2> $L/cc_mtb_resid3.err \
  && snap_rename $B/mtb_resid3.o && SNAPOBJS="$SNAPOBJS $B/mtb_resid3.o" || { cat $L/cc_mtb_resid3.err; fail "mtb_resid3.c"; }
# v2.14 (agent:slippi-rules): Slippi's $Required rules as build tags (core/slippi_src.py; MTB_SLIPPI_RULES lists them,
# unset = all, empty = none). After every other patched copy, so a file another step patched carries both patches.
echo "=== 3f. Slippi \$Required rules (core/slippi_src.py: ${MTB_SLIPPI_RULES-all its tags}; ENGINE_SLIPPI.md)"
python3 -I $C/slippi_src.py "$ROOT" $B/slippi_src || fail "slippi_src"
for o in $B/slippi_src/*.c.obj; do [ -e "$o" ] || continue; snap_rename $o || fail "rename $o"; $AR r $GAME $o || fail "ar r $o"; done
eval "nice -n 19 $CC $GAMEFLAGS ${MTB_CORE_CFLAGS:-} -g -I$C/src -I$B/slippi_src -o $B/mtb_slippi.o -c $C/src/mtb_slippi.c" 2> $L/cc_mtb_slippi.err \
  && snap_rename $B/mtb_slippi.o && SNAPOBJS="$SNAPOBJS $B/mtb_slippi.o" || { cat $L/cc_mtb_slippi.err; fail "mtb_slippi.c"; }
# v2.23 (agent:engine-details, MeleeTerraria docs/ENGINE_RESIDUALS_3.md "Detalles del motor antes de la integracion 2"):
# the game fix of core/details_src.py (tag arrowshake, on by default; MTB_DETAILS_FIX=0 = the port's code) and
# src/mtb_details.c, always linked: the sound channel's delay-line pool (its .bss renamed to .mlb$N, which sorts after every
# .mlb$M input section and before the .mlb$Z end marker: rollback state, and no static of the game moves) and
# mtb_details_fixes. Bits 2 and 4 (pool, image) are always built; bit 1 with the tag.
DBITS=6
if [ "${MTB_DETAILS_FIX:-1}" = 1 ]; then
  echo "=== 3g. engine details (core/details_src.py: ${MTB_DETAILS_FILES:-arrowshake})"
  python3 -I $C/details_src.py "$ROOT" $B/details_src || fail "details_src"
  for o in $B/details_src/*.c.obj; do snap_rename $o || fail "rename $o"; done
  $AR r $GAME $B/details_src/*.c.obj || fail "ar r details_src"
  [[ " ${MTB_DETAILS_FILES:-arrowshake} " == *" arrowshake "* ]] && DBITS=$((DBITS | 1))
fi
nice -n 19 $CC $WINDEFS -O2 -g -Wall -Wextra -fno-common -DMTB_DETAILS_FIXES_BUILT=${DBITS}u -I$C/src -o $B/mtb_details.o -c $C/src/mtb_details.c 2> $L/cc_mtb_details.err \
  && $OBJCOPY --rename-section .bss=.mlb\$N $B/mtb_details.o && SNAPOBJS="$SNAPOBJS $B/mtb_details.o" || { cat $L/cc_mtb_details.err; fail "mtb_details.c"; }
[ -s $L/cc_mtb_details.err ] && { echo "warnings in mtb_details.c:"; cat $L/cc_mtb_details.err; }
# v2.30: only private generated item/missile copies; original game tree is read-only.
python3 -I $C/autoaim_src.py "$ROOT" $B/autoaim_src || fail "autoaim_src"
for o in $B/autoaim_src/*.c.obj; do snap_rename "$o" || fail "rename autoaim"; done
$AR r $GAME $B/autoaim_src/*.c.obj || fail "ar autoaim"
# External camera: source copies only; both contexts use the original STANDARD arithmetic.
python3 -I $C/camera_reference_src.py "$ROOT" "$B" "$C" || fail "camera_reference"
$OBJCOPY --rename-section .data=.mld\$RREFM --rename-section .bss=.mlb\$RREFM $B/camera_reference.o || fail "reference rollback"
$OBJCOPY --redefine-sym mtbref_HSD_GObjFree=mtbref_HSD_GObjFree $B/camera_reference.o

snap_rename $B/camera.c.obj || fail "camera external rollback"
SNAPOBJS="$SNAPOBJS $B/camera_reference.o"
$AR r $GAME $B/camera.c.obj || fail "camera external archive"
STATIC="-static -static-libgcc -static-libstdc++"
LOWBASE="-Wl,--image-base,0x10000000 -Wl,--disable-dynamicbase -Wl,--disable-high-entropy-va"
WRAP="-Wl,--wrap=OSPanic -Wl,--wrap=abort -Wl,--wrap=OSReport"
# v2.9 (agent:w1-sounds, core/src/mtb_audio.c): pass-through unless the sound channel is loading or on
WRAP="$WRAP -Wl,--wrap=DVDConvertPathToEntrynum -Wl,--wrap=lb_800195D0 -Wl,--wrap=HSD_SynthSFXWaitForLoadCompletion"
WRAP="$WRAP -Wl,--wrap=Stage_80225194 -Wl,--wrap=HSD_AudioSFXStartParam -Wl,--wrap=HSD_SynthSFXPlayWithGroup"
WRAP="$WRAP -Wl,--wrap=HSD_AudioSFXKeyOffTrack -Wl,--wrap=HSD_AudioSFXKeyOff"
WRAP="$WRAP -Wl,--wrap=HSD_SynthSFXLoad -Wl,--wrap=HSD_SynthSFXBankDeflagSync"  # v2.9 attempt 2 (agent:snd-harden): R3
link() { # $1 output, $2 stubs object
  nice -n 19 $CXX -shared -o $1 $B/mtb_guard.o $B/mtb_audio_api.o $B/mtb_audio_check.o $B/fc_clear.o $B/markers.o $SNAPOBJS $2 \
    $GAME $MTX $STATIC $LOWBASE $WRAP ${MTB_EXTRA_LDFLAGS:-} -Wl,-Map,$1.map
}

echo "=== 4. empty link: what is missing"
printf 'int mtbg_verbose(void);\nvoid mtb_stub_report(void) {}\n' > $B/stubs0.c
nice -n 19 $CC -O0 -c $B/stubs0.c -o $B/stubs0.o
link $B/pass0.dll $B/stubs0.o 2> $L/link0.err
grep -oE "undefined reference to \`[^']+'" $L/link0.err | sed "s/.*\`//;s/'\$//" | sort -u > $B/need.txt
grep -E "multiple definition" $L/link0.err | head -5
echo "  undefined: $(wc -l < $B/need.txt); __imp_: $(grep -c '^__imp_' $B/need.txt)"
: > $B/data_hits.txt
while read -r s; do
  [ -n "$s" ] || continue
  grep -rhnE "^[[:space:]]*extern[^(;]*[^A-Za-z0-9_]${s}[[:space:]]*(\[[^]]*\])*[[:space:]]*;" \
      src/sdk_include extern/aurora/include src/pc src/melee src/sysdolphin src/Runtime 2>/dev/null \
      | head -2 | sed "s/^/$s: /" >> $B/data_hits.txt
done < $B/need.txt
[ -s $B/data_hits.txt ] && { cat $B/data_hits.txt; fail "missing symbols declared as DATA: not stubbed as functions"; }
echo "  none of them is declared as data"

echo "=== 5. stubs and the real link"
bash $C/gen_stubs.sh $B/need.txt $B/stubs.c || fail "gen_stubs.sh"
nice -n 19 $CC -O0 -g -c $B/stubs.c -o $B/stubs.o && snap_rename $B/stubs.o || fail "stubs.c"
link $O/melee_core.dll $B/stubs.o 2> $L/link.err || { head -30 $L/link.err; fail "link"; }
grep -v "^$" $L/link.err | head -5
ls -la $O/melee_core.dll

echo "=== 6. checks on the DLL"
$OBJDUMP -p $O/melee_core.dll | awk '/^ImageBase/ {print "  ImageBase " $2} /^DllCharacteristics/ {print "  DllCharacteristics " $2} /DLL Name:/ {print "  imports " $3}'
echo "  exports:"; $OBJDUMP -p $O/melee_core.dll | sed -n '/\[Ordinal\/Name Pointer\] Table/,/^$/p' | grep -oE 'mtb_[a-z_]+' | sed 's/^/    /'
$OBJDUMP -h $O/melee_core.dll | awk '$1 ~ /^[0-9]+$/ && $2 ~ /^\.(data|bss|mld|mlb)$/ {printf "  section %-5s VMA %s size %s\n", $2, $4, $3}'
$NM -n --defined-only $O/melee_core.dll > $B/nm.txt
# Python only READS nm's output and the link map here.
python3 -I - $B/nm.txt $O/melee_core.dll.map <<'PY' || fail "rollback ranges do not hold what they must"
import re, sys
addr = {}
for line in open(sys.argv[1]):
    w = line.split()
    if len(w) == 3:
        addr.setdefault(w[2], int(w[0], 16))
m = {k: addr[k] for k in ("__melee_data_start", "__melee_data_end", "__melee_bss_start", "__melee_bss_end")}
for k, v in m.items():
    print("  marker %-20s %#x" % (k, v))
ranges = [(m["__melee_data_start"], m["__melee_data_end"]), (m["__melee_bss_start"], m["__melee_bss_end"])]
inside = lambda a: any(s <= a < e for s, e in ranges)
bad = 0
for pat, want in (("^OSBaseAddress$", True), ("^HSD_PadGameStatus$", True), ("^HSD_PadLibData$", True),
                  ("^HSD_Synth_804D6018$", True), ("^gmVsMelee_StartData$", True), ("^stage_info$", True),
                  ("^__emutls_v\\.s_intr_depth$", True), ("^mtbg_keep$", False), ("^mtbg_host_version$", False), ("^s_voices$", True), ("^s_mtba$", True), ("^AXDriver_804C45A0$", True), ("s_fileCache", False), ("^HSD_RandSeedPtr$", True),
                  ("^mtbx_audio_pool$", True), ("^mtbg_aram$", False), ("^AXDriver_804C61E0$", True), ("^s_revstd_work$", True)):  # v2.23
    hits = [s for s in addr if re.search(pat, s)]
    if not hits:
        print("  FALLO  no symbol matches %s" % pat); bad = 1
    for s in hits:
        ok = inside(addr[s]) == want
        bad |= not ok
        print("  %-6s %-44s %s (expected %s)" % ("OK" if ok else "FALLO", s,
              "inside" if inside(addr[s]) else "outside", "inside" if want else "outside"))
# Which objects still put bytes in the ordinary .data/.bss output sections.
sec = None
tot = {}
for line in open(sys.argv[2]):
    if re.match(r"^\.(data|bss)\s", line):
        sec = line.split()[0]; continue
    if re.match(r"^\.[A-Za-z]", line) or line.startswith("/DISCARD/"):
        sec = None; continue
    w = line.split()
    if sec and len(w) >= 4 and w[0].startswith((".data", ".bss", "COMMON")) and w[2].startswith("0x"):
        size = int(w[2], 16)
        if size:
            f = re.sub(r".*/", "", " ".join(w[3:]))
            tot[(sec, f)] = tot.get((sec, f), 0) + size
print("  objects with bytes in the ordinary .data/.bss (expected: the guard, the file cache, the toolchain runtime):")
for (s, f), n in sorted(tot.items()):
    print("    %-5s %7d %s" % (s, n, f))
sys.exit(bad)
PY
echo "=== 7. layout dump (the C side of the cross-language layout test)"
nice -n 19 $CC -O0 -I$C/src -o $O/layout_dump.exe $C/src/layout_dump.c -static || fail "layout_dump"
md5_game_after=$(md5sum $GAME_SRC | cut -d' ' -f1)
[ "$md5_game_before" = "$md5_game_after" ] && echo "build-win/libmelee_game.a untouched (md5 $md5_game_after)" || echo "AVISO: build-win/libmelee_game.a changed"
echo "BUILD OK"
