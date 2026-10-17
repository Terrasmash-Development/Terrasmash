#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# One command for a full comparison pass: run the mod, wait for it to actually finish,
# then diff it against the Melee ground truth.
#
#   bash tools/run_compare.sh [opciones] [TIMEOUT]
#     TIMEOUT        segundos maximos esperando la traza (por defecto 180)
#     -n, --dry-run  en seco: dice que PIDs mataria y por que, pasa la guardia del oraculo y
#                    dice si la corrida real abortaria; no compila, no mata, no lanza
#     --keep         no cerrar al final la instancia del laboratorio que se lanzo
#     --character X  la verdad de ese luchador, $MELEE_TRUTH_DIR/X.jsonl (sin UCF, rival
#                    lejos), cortada en su primer frame sucio segun contamination.json
#     --truth F      otra verdad, que tiene que ser un .jsonl (tambien --truth=F). Se corta con la
#                    entrada de F (su nombre sin .jsonl) del contamination.json que haya junto a F.
#                    Con --character X a la vez, F tiene que ser de X: lo dice el "character" de
#                    F.meta.json (si existe, manda) o, sin .meta.json, el nombre del fichero.
#     --no-cut       comparar la verdad elegida entera, sin cortar
#     --cut-at-edge  cortar ademas en el primer frame en el borde de FD (edge_reached de
#                    contamination.json), al principio de su beat: quita el teeter y las paradas
#                    que impone el borde (BOWSER, CPTFALCON, ROY, MEWTWO), que el mod no tiene
#     -h, --help     esta ayuda
#   Sin --character ni --truth: la verdad de MELEE_TRACE (de Mario, si ese fichero lo es),
#   entera.
#   El luchador: el "character" del .meta.json de la verdad (o su nombre; MARIO para la de siempre).
#   Su ckind sale de $MELEE_TRUTH_DIR/fighter_ids.json (la tabla del decomp). Se lanza
#   con MELEE_FIGHTER=<luchador> MELEE_FIGHTER_CKIND=<ckind>, el laboratorio crea ese luchador con
#   el motor, y antes de compare_trace.py se comprueba que la traza es suya: "ck"/"fk" de cada fila
#   (lo que dice el motor) y la linea fighter= de melee_trace.done. Si no, codigo 8 y no se compara.
#   Con el motor apagado (motor C#: solo Mario), pedir otro luchador es el codigo 8 sin lanzar nada.
#   El corte: contamination.json (junto a la verdad; lo escribe, solo leyendo las grabaciones,
#   `python tools/melee_trace.py --contamination DIR`) da cut_rows, la primera fila del beat que
#   contiene el primer frame sucio (P2 perturbado, P1 pasado el borde de FD o KO). Se comparan solo
#   las filas anteriores, desde una copia temporal: la verdad no se toca. compare_trace.py compara
#   por beat, asi que el corte cae siempre entre dos beats.
#   Las opciones valen en cualquier posicion. Una opcion desconocida (p. ej. --dryrun), una opcion
#   sin su valor, una verdad o un luchador que no existen, un contamination.json viejo o un
#   TIMEOUT que no sea un numero es un error (codigo 64): no se corre NADA.
#
# Salida: 0 ok | 1 fallo de compilacion / lanzamiento / no pude cerrar la instancia vieja /
#         no pude listar los procesos | 2 no entro al mundo | 3 hay un tModLoader del usuario:
#         no se toca nada | 4 hacia falta el respaldo a clics y no era seguro |
#         5 hay una compilacion de tModLoader (tModLoader.dll -build) en marcha |
#         6 los inputs del oraculo no pasan `python tools/gen_script.py --check` |
#         7 la corrida termino pero no pude cerrar la instancia que lance |
#         8 el mod no jugo (o no puede jugar) el luchador de la verdad: no se compara | 64 uso incorrecto
#         (otro codigo: el de compare_trace.py)
# En seco devuelve el codigo con el que la corrida real pasaria (0) o abortaria (1/3/5/6/8).
#
# SEGURIDAD. Este PC lo usa una persona que puede estar jugando, quizas a su propio
# tModLoader, mientras esto corre.
#   - Solo se mata una instancia del LABORATORIO, y nunca aqui: todo kill pasa por
#     `enter.sh --kill-lab PID INICIO`, que vuelve a clasificar ese PID justo antes (con el PID
#     fijado por un handle abierto), exige la misma hora de inicio, mata por PID exacto con
#     `python -m um win kill` y comprueba que desaparece.
#   - Si hay cualquier otro tModLoader en marcha (o uno cuya linea de ordenes no se puede
#     leer), se aborta ANTES de compilar (codigo 3): ni se compila (el .tmod que escribe
#     dotnet build puede ser el que su partida tiene cargado) ni se lanza nada.
#   - La clasificacion la hace `enter.sh --classify`, para que la definicion de "instancia
#     del laboratorio" viva en un solo sitio.
#   - Al terminar (bien, mal o con Ctrl+C) se cierra la instancia que esta corrida lanzo,
#     salvo con --keep.
# Detalles y hallazgos: docs/HARNESS.md
#
# The waiting is the point. Every earlier pass slept a guessed number of seconds and
# then read a trace that was still being written, which reads as "half the moveset
# never ran" and sends you hunting for input bugs that are not there. The mod now
# writes melee_trace.done when the run completes, and this waits for that.
set -u

usage() {
  sed -n '/^#   bash tools\/run_compare.sh/,/^#   TIMEOUT que no sea/p' "$0" | sed 's/^# \{0,1\}//'
}

# ---------------------------------------------------------------- argumentos
DRY=0; KEEP=0; TIMEOUT=""; CHAR=""; TRUTH_ARG=""; NOCUT=0; CUTEDGE=0
# Una opcion con valor sin su valor, o con otra opcion en su lugar (--character --dry-run), es un
# error: nunca se traga la opcion siguiente.
take_val() {
  if [ -z "${2-}" ] || [[ "$2" == -* ]]; then
    echo "ERROR: $1 necesita un valor${2:+ (no '$2')}. No corro nada." >&2; usage >&2; exit 64
  fi
  VAL=$2
}
while [ $# -gt 0 ]; do
  a=$1
  case "$a" in
    -n|--dry-run) DRY=1 ;;
    --keep)       KEEP=1 ;;
    --no-cut)     NOCUT=1 ;;
    --cut-at-edge) CUTEDGE=1 ;;
    -h|--help)    usage; exit 0 ;;
    --character|--truth)
      take_val "$a" "${2-}"; shift
      if [ "$a" = --character ]; then CHAR=$VAL; else TRUTH_ARG=$VAL; fi ;;
    --character=*) take_val "${a%%=*}" "${a#*=}"; CHAR=$VAL ;;
    --truth=*)     take_val "${a%%=*}" "${a#*=}"; TRUTH_ARG=$VAL ;;
    -*)           echo "ERROR: opcion desconocida: '$a'. No corro nada." >&2; usage >&2; exit 64 ;;
    *)
      if ! [[ "$a" =~ ^[0-9]+$ ]] || [ "$a" -lt 1 ]; then
        echo "ERROR: TIMEOUT tiene que ser un numero de segundos mayor que 0, no '$a'. No corro nada." >&2; exit 64
      fi
      if [ -n "$TIMEOUT" ]; then
        echo "ERROR: sobra '$a' (TIMEOUT ya es $TIMEOUT). No corro nada." >&2; exit 64
      fi
      TIMEOUT=$a ;;
  esac
  shift
done
TIMEOUT=${TIMEOUT:-180}

ROOT="${MELEE_LAB_ROOT:-}"
[ -n "$ROOT" ] || { echo "ERROR: MELEE_LAB_ROOT is unset. No corro nada." >&2; exit 64; }
SAVE="$ROOT/tmlsave"
TRACE="$SAVE/melee_trace.jsonl"
DONE="$SAVE/melee_trace.done"
TRUTH="${MELEE_TRACE:-}"
MOD="$(cd "$(dirname "$0")/.." && pwd)"
ENTER="${MELEE_ENTER:-$ROOT/enter.sh}"

# ---------------------------------------------------------------- que verdad, y hasta donde
# Se decide ANTES de la puerta: un error aqui sale con 64 (o con 8, si el laboratorio no puede jugar
# ese luchador) sin compilar, matar ni lanzar nada.
NOUCF_DIR="${MELEE_TRUTH_DIR:-}"
[ -n "$NOUCF_DIR" ] || { echo "ERROR: MELEE_TRUTH_DIR is unset. No corro nada." >&2; exit 64; }
if [ -z "$TRUTH" ] && [ -z "${CHAR}${TRUTH_ARG}" ]; then
  echo "ERROR: set MELEE_TRACE or pass --truth / --character. No corro nada." >&2
  exit 64
fi
IDS_FILE="$NOUCF_DIR\\fighter_ids.json"
ENGINE_CFG="$SAVE/ModConfigs/MeleeTerraria_EngineConfig.json"
CUT_ROWS=""; TRUTH_U=""; FIGHTER=""; META_CHAR=""; META_W=""; CUT_FILE=""
TRUTH_DESC="$TRUTH (la verdad de siempre, entera)"
if [ "$NOCUT" -eq 1 ] && [ "$CUTEDGE" -eq 1 ]; then
  echo "ERROR: --no-cut y --cut-at-edge se contradicen. No corro nada." >&2; exit 64
fi
if [ -n "$CHAR$TRUTH_ARG" ]; then
  if [ -n "$CHAR" ] && ! [[ "$CHAR" =~ ^[A-Za-z0-9_]+$ ]]; then
    echo "ERROR: --character '$CHAR' no es un nombre de luchador (letras, numeros y _). No corro nada." >&2; exit 64
  fi
  # Hallazgo D: la verdad es un .jsonl (antes se aceptaba FOX.meta.json como una "verdad" de 172 filas).
  if [ -n "$TRUTH_ARG" ] && [[ "$TRUTH_ARG" != *.jsonl ]]; then
    echo "ERROR: --truth tiene que ser una verdad .jsonl, no '$TRUTH_ARG'. No corro nada." >&2; exit 64
  fi
  if [ -n "$TRUTH_ARG" ]; then TRUTH=$TRUTH_ARG; else TRUTH="$NOUCF_DIR\\$CHAR.jsonl"; fi
  TRUTH_U=$(cygpath -u "$TRUTH" 2>/dev/null)
  if [ -z "$TRUTH_U" ] || [ ! -f "$TRUTH_U" ]; then
    echo "ERROR: no existe la verdad '$TRUTH'. No corro nada." >&2
    [ -z "$TRUTH_ARG" ] && echo "       Luchadores en $NOUCF_DIR: $(ls "$(cygpath -u "$NOUCF_DIR")" 2>/dev/null | sed -n 's/\.jsonl$//p' | tr '\n' ' ')" >&2
    exit 64
  fi
  TRUTH=$(cygpath -w "$TRUTH_U")
  # Hallazgo A: la entrada de contamination.json es SIEMPRE la del propio fichero. Antes era la de
  # --character, y --character MARIO --truth FOX.jsonl comparaba la verdad de FOX entera.
  KEY=$(basename "$TRUTH_U" .jsonl)
  META_U="$(dirname "$TRUTH_U")/$KEY.meta.json"
  if [ -f "$META_U" ]; then
    META_W=$(cygpath -w "$META_U")
    META_CHAR=$(python -c 'import json,sys; print(json.load(open(sys.argv[1], encoding="utf-8")).get("character") or "")' "$META_W" 2>/dev/null | tr -d '\r')
    if ! [[ "$META_CHAR" =~ ^[A-Za-z0-9_]+$ ]]; then
      echo "ERROR: $META_W no dice de que luchador es la verdad (\"character\"). No corro nada." >&2; exit 64
    fi
  fi
  # Hallazgo A: con --character X, la verdad tiene que ser de X. Manda el .meta.json; sin el, el nombre.
  if [ -n "$CHAR" ] && [ -n "$META_CHAR" ] && [ "$META_CHAR" != "$CHAR" ]; then
    echo "ERROR: --character $CHAR, pero la verdad '$TRUTH' es de $META_CHAR (\"character\" de $KEY.meta.json)." >&2
    echo "       Cortarla o compararla como de $CHAR seria falso. No corro nada." >&2; exit 64
  fi
  if [ -n "$CHAR" ] && [ -z "$META_CHAR" ] && [ "$KEY" != "$CHAR" ]; then
    echo "ERROR: --character $CHAR, pero la verdad '$TRUTH' se llama $KEY y no tiene .meta.json:" >&2
    echo "       no puedo comprobar que sea de $CHAR. No corro nada." >&2; exit 64
  fi
  FIGHTER=${META_CHAR:-$KEY}
  CONT_U="$(dirname "$TRUTH_U")/contamination.json"
  NROWS=$(wc -l < "$TRUTH_U" | tr -d ' \r')
  if [ "$NOCUT" -eq 1 ]; then
    TRUTH_DESC="$TRUTH ($NROWS filas, entera: --no-cut)"
  elif [ ! -f "$CONT_U" ]; then
    if [ -n "$CHAR" ] || [ "$CUTEDGE" -eq 1 ]; then
      echo "ERROR: el corte de --character o --cut-at-edge sale de contamination.json, y no hay uno junto a '$TRUTH'." >&2
      echo "       Generalo (solo lee las grabaciones): python tools/melee_trace.py --contamination $(cygpath -w "$(dirname "$TRUTH_U")")" >&2
      echo "       o compara entera con --no-cut. No corro nada." >&2
      exit 64
    fi
    TRUTH_DESC="$TRUTH ($NROWS filas, entera: no hay contamination.json al lado)"
  else
    CUT_LINE=$(python - "$(cygpath -w "$CONT_U")" "$KEY" "$TRUTH" <<'PY' | tr -d '\r'
import json, os, sys
p, key, tp = sys.argv[1], sys.argv[2], sys.argv[3]
c = json.load(open(p, encoding="utf-8"))
d = c.get("fighters", {})
r = d.get(key)
if r is None:
    print("MISSING|" + " ".join(sorted(d)))
    sys.exit(0)
if "error" in r:
    print("ERROR|" + str(r["error"]))
    sys.exit(0)
bf = ""
try:
    m = json.load(open(os.path.join(os.path.dirname(p), key + ".meta.json"), encoding="utf-8"))
    bf = os.path.basename(m.get("beats_file") or "")
except Exception:
    pass
rows = [json.loads(l) for l in open(tp, encoding="utf-8") if l.strip()]
def start(i):                       # = melee_trace._beat_start: primera fila del beat de la fila i
    while i > 0 and rows[i]["bf"] != 0:
        i -= 1
    return i
def tag(i):                         # "indice:etiqueta" del beat que empieza en la fila i
    return "%d:%s" % (sum(1 for j in range(i) if rows[j]["bf"] == 0), rows[i]["beat"]) if i < len(rows) else "-"
fd = r.get("first_dirty")
cut = r["rows"] if fd is None else r["cut_rows"]
near = float(c["edge_near"])        # |x| desde el que P1 esta en el borde de FD
er = r.get("edge_reached")
e = ["", "", "", "", ""]
if er:
    ec = start(er["row"])
    e = [er["row"], er["frame"], er["beat"], ec, tag(ec)]
inside = [i for i in range(min(cut, len(rows))) if abs(float(rows[i]["px"])) >= near]
e += [len(inside), rows[inside[0]]["f"] if inside else "", rows[inside[-1]]["f"] if inside else ""]
if fd is None:
    k = ["CLEAN", r["rows"], r["rows"], "", "", "", "", "", bf]
else:
    k = ["CUT", r["rows"], r["cut_rows"], fd["frame"], fd["row"], fd["beat"], "+".join(fd["causes"]),
         r.get("cut_before_beat"), bf]
print("|".join(map(str, k + e)))
PY
)
    IFS='|' read -r K_KIND K_ROWS K_CUT K_F K_ROW K_BEAT K_WHY K_BEFORE K_BEATS E_ROW E_FRAME E_BEAT E_CUT E_TAG E_IN E_FIRST E_LAST <<< "$CUT_LINE"
    case "$K_KIND" in
      CLEAN|CUT)
        if [ "$K_ROWS" != "$NROWS" ]; then
          echo "ERROR: contamination.json dice $K_ROWS filas para $KEY y la verdad tiene $NROWS: esta viejo." >&2
          echo "       Regeneralo con python tools/melee_trace.py --contamination. No corro nada." >&2
          exit 64
        fi
        if [ "$K_KIND" = CLEAN ]; then
          TRUTH_DESC="$TRUTH ($NROWS filas: limpia de punta a punta segun contamination.json, sin corte)"
        elif [ "$K_CUT" -lt 1 ]; then
          echo "ERROR: $KEY esta sucia desde su primer beat (frame $K_F): no queda nada que comparar. No corro nada." >&2
          exit 64
        else
          CUT_ROWS=$K_CUT
          TRUTH_DESC="$TRUTH cortada: filas 0..$((K_CUT - 1)) ($K_CUT de $NROWS), hasta antes del beat $K_BEFORE; primer frame sucio $K_F (fila $K_ROW, beat $K_BEAT, $K_WHY)"
        fi
        # Hallazgo C: el borde de FD dentro de lo que se compara (teeter, paradas en el borde).
        if [ "$CUTEDGE" -eq 1 ]; then
          if [ -z "$E_ROW" ]; then
            TRUTH_DESC="$TRUTH_DESC; --cut-at-edge: P1 no llega al borde, nada que quitar"
          elif [ "$E_CUT" -lt "${CUT_ROWS:-$NROWS}" ]; then
            if [ "$E_CUT" -lt 1 ]; then
              echo "ERROR: $KEY esta en el borde de FD desde su primer beat: con --cut-at-edge no queda nada. No corro nada." >&2
              exit 64
            fi
            CUT_ROWS=$E_CUT
            TRUTH_DESC="$TRUTH cortada en el borde (--cut-at-edge): filas 0..$((E_CUT - 1)) ($E_CUT de $NROWS), hasta antes del beat $E_TAG; primer frame en el borde $E_FRAME (fila $E_ROW, beat $E_BEAT)"
          else
            TRUTH_DESC="$TRUTH_DESC; --cut-at-edge: el borde (frame $E_FRAME) cae despues del corte, nada que quitar"
          fi
        elif [ "${E_IN:-0}" -gt 0 ]; then
          echo "AVISO: lo que se compara de $KEY tiene $E_IN filas en el borde de FD (|x| >= edge_near, frames $E_FIRST-$E_LAST):"
          echo "       teeter o paradas que impone el borde, y el suelo del mod no tiene borde. --cut-at-edge corta"
          echo "       antes del beat $E_TAG (fila $E_CUT; primer frame en el borde $E_FRAME)."
        fi
        if [ -n "$K_BEATS" ] && [ "$K_BEATS" != beats.json ]; then
          echo "AVISO: la verdad $KEY se grabo con $K_BEATS, y el mod juega tools/beats.json: los beats no casan uno a uno."
        fi ;;
      MISSING)
        if [ -n "$CHAR" ] || [ "$CUTEDGE" -eq 1 ]; then
          echo "ERROR: '$KEY' no esta en $(cygpath -w "$CONT_U"). Hay: ${CUT_LINE#MISSING|}. No corro nada." >&2
          exit 64
        fi
        TRUTH_DESC="$TRUTH ($NROWS filas, entera: '$KEY' no esta en contamination.json)" ;;
      *)
        echo "ERROR: no pude leer el corte de $KEY en contamination.json ($CUT_LINE). No corro nada." >&2
        exit 64 ;;
    esac
  fi
else
  FIGHTER=MARIO   # la verdad de siempre (melee_truth.jsonl) es de Mario
  if [ "$CUTEDGE" -eq 1 ]; then
    echo "ERROR: --cut-at-edge corta segun contamination.json, y la verdad de siempre no tiene. Usa --character. No corro nada." >&2
    exit 64
  fi
fi

# ---------------------------------------------------------------- que luchador (intento 3, hallazgo B)
# Su ckind del CSS (lo que crea mtb_set_slot) y su id interno, de la tabla del decomp. Si la verdad
# trae ids en su .meta.json, tienen que ser los mismos.
IDS_LINE=$(python - "$IDS_FILE" "$FIGHTER" "$META_W" <<'PY' | tr -d '\r'
import json, sys
try:
    t = json.load(open(sys.argv[1], encoding="utf-8"))["table"]
except Exception as e:
    print("ERR|no pude leer %s: %s" % (sys.argv[1], e)); sys.exit(0)
r = t.get(sys.argv[2])
if not isinstance(r, dict) or not isinstance(r.get("css"), int) or not isinstance(r.get("internal"), int):
    print("ERR|'%s' no esta en la tabla con un ckind del CSS; estan: %s"
          % (sys.argv[2], " ".join(k for k in sorted(t) if isinstance(t[k].get("css"), int)))); sys.exit(0)
if sys.argv[3]:
    try:
        m = json.load(open(sys.argv[3], encoding="utf-8")).get("ids") or {}
    except Exception as e:
        print("ERR|no pude leer %s: %s" % (sys.argv[3], e)); sys.exit(0)
    if m and (m.get("css") != r["css"] or m.get("internal") != r["internal"]):
        print("ERR|el .meta.json dice css %s / interno %s y la tabla %s / %s"
              % (m.get("css"), m.get("internal"), r["css"], r["internal"])); sys.exit(0)
print("OK|%d|%d" % (r["css"], r["internal"]))
PY
)
IFS='|' read -r IDS_OK FIGHTER_CK FIGHTER_FK <<< "$IDS_LINE"
if [ "$IDS_OK" != OK ]; then
  echo "ERROR: no se que luchador crear para $FIGHTER: ${IDS_LINE#ERR|}. No corro nada." >&2; exit 64
fi
ENGINE_ON=$(python -c 'import json,sys
try:
    print(1 if json.load(open(sys.argv[1], encoding="utf-8")).get("UseMeleeEngine") is True else 0)
except Exception:
    print(0)' "$(cygpath -w "$ENGINE_CFG")" 2>/dev/null | tr -d '\r')
if [ "$FIGHTER" != MARIO ] && [ "$ENGINE_ON" != 1 ]; then
  echo "ERROR (codigo 8): la verdad es de $FIGHTER y el motor esta apagado (UseMeleeEngine no es true en" >&2
  echo "       $(cygpath -w "$ENGINE_CFG")): el motor C# solo juega a Mario. No corro nada." >&2
  exit 8
fi
echo "luchador: $FIGHTER (ckind $FIGHTER_CK del CSS, interno $FIGHTER_FK, de fighter_ids.json) -> MELEE_FIGHTER=$FIGHTER; motor $([ "$ENGINE_ON" = 1 ] && echo encendido || echo 'apagado (motor C#: Mario)')"
echo "verdad: $TRUTH_DESC"

# ---------------------------------------------------------------- la puerta de seguridad
# Deja en LAB_LIST las parejas "PID INICIO" de laboratorio. Devuelve 0 si se puede seguir, 3 si
# hay un tModLoader del usuario, 5 si hay una compilacion ajena, 1 si no se pudo listar (nunca
# se sigue a ciegas).
gate() {
  local list kind p t why cl n_user=0 n_build=0
  LAB_LIST=""
  list=$(bash "$ENTER" --classify)
  if ! printf '%s\n' "$list" | grep -qx END; then
    printf '%s\n' "$list" | grep '^ERROR|' | sed 's/^/  /'
    echo "FALLO: no pude listar los procesos (enter.sh --classify no termino). No sigo a ciegas."
    return 1
  fi
  echo "tModLoader en marcha (argv exacto de la linea de ordenes, no titulo ni nombre):"
  while IFS='|' read -r kind p t why cl; do
    case "$kind" in
      LAB)
        echo "  PID $p (inicio $t) LABORATORIO -> se cerraria, re-clasificandolo justo antes: $why"
        echo "      $cl"
        LAB_LIST="$LAB_LIST$p $t"$'\n' ;;
      USER)
        echo "  PID $p (inicio $t) DEL USUARIO -> NO se toca: $why"
        echo "      $cl"
        n_user=$((n_user + 1)) ;;
      BUILD)
        echo "  PID $p (inicio $t) COMPILACION (tModLoader.dll -build) -> NO se toca"
        echo "      ${cl:0:160}..."
        n_build=$((n_build + 1)) ;;
    esac
  done <<< "$list"
  [ -z "$LAB_LIST" ] && [ "$n_user" -eq 0 ] && [ "$n_build" -eq 0 ] && echo "  (ninguno)"
  if [ "$n_user" -gt 0 ]; then
    echo "ABORTO: hay $n_user tModLoader del usuario en marcha. No compilo, no mato y no lanzo nada."
    echo "        Cuando termine esa partida, vuelve a lanzar."
    return 3
  fi
  if [ "$n_build" -gt 0 ]; then
    echo "ABORTO: hay una compilacion de tModLoader en marcha (el .tmod se esta reescribiendo)."
    echo "        No compilo encima ni lanzo nada. Reintenta cuando termine (suele tardar segundos)."
    return 5
  fi
  return 0
}

# ---------------------------------------------------------------- guardia del oraculo
# Los beats que juega el mod y los que pulsa melee_trace.py tienen que ser los mismos; si no,
# la comparacion mide un guion distinto en cada lado. gen_script.py --check no escribe nada.
oracle_check() {
  local out rc
  echo "guardia del oraculo: python tools/gen_script.py --check"
  out=$(cd "$MOD" && python tools/gen_script.py --check 2>&1); rc=$?
  printf '%s\n' "$out" | tr -d '\r' | sed 's/^/  gen_script: /'
  if [ "$rc" -ne 0 ]; then
    echo "ABORTO: gen_script.py --check fallo (codigo $rc): los inputs del oraculo no cuadran."
    echo "        No compilo ni lanzo nada."
    return 6
  fi
  return 0
}

if [ "$DRY" -eq 1 ]; then
  echo "== MODO EN SECO: no compilo, no mato, no lanzo nada (TIMEOUT=${TIMEOUT}s, keep=$KEEP) =="
  gate; RC=$?
  [ "$RC" -eq 0 ] && { oracle_check; RC=$?; }
  if [ "$RC" -eq 0 ]; then
    if [ -n "$LAB_LIST" ]; then
      echo "decision: la corrida real cerraria por PID exacto, re-clasificando cada uno justo antes:"
      printf '%s' "$LAB_LIST" | while read -r p t; do echo "            enter.sh --kill-lab $p $t"; done
    else
      echo "decision: la corrida real no tendria que cerrar nada antes de lanzar,"
    fi
    echo "          compilaria, borraria la traza vieja, lanzaria enter.sh (MELEE_SCRIPT=1"
    echo "          MELEE_FIGHTER=$FIGHTER MELEE_FIGHTER_CKIND=$FIGHTER_CK), esperaria la traza hasta ${TIMEOUT}s,"
    echo "          comprobaria que es de $FIGHTER (ckind $FIGHTER_CK / fkind $FIGHTER_FK; si no, codigo 8)"
    echo "          y la compararia con compare_trace.py contra"
    echo "          $TRUTH_DESC"
    if [ "$KEEP" -eq 1 ]; then
      echo "          Con --keep dejaria abierta la instancia lanzada."
    else
      echo "          Al final cerraria la instancia lanzada (enter.sh --kill-lab, re-clasificandola)."
    fi
  else
    echo "decision: la corrida real abortaria aqui con codigo $RC."
  fi
  exit "$RC"
fi

gate || exit $?
oracle_check || exit $?

# COMPILE FIRST. This was missing, and it mattered more than anything else here.
#
# Neither this script nor enter.sh built the mod: enter.sh only copies the .tmod into
# the lab save. So every pass after a source edit compared the NEW ground truth against
# the OLD mod binary, and a fix that worked looked like a fix that did nothing -- the
# turn fix came back byte-identical to the run before it, which is what gave this away.
#
# tMLMod.targets runs its BuildMod target AfterTargets="Build", so a plain dotnet build
# both compiles and packages the .tmod. Nothing else is needed.
echo "compilando el mod..."
OUT=$(cd "$MOD" && dotnet build -v q --nologo 2>&1)
if [ $? -ne 0 ]; then
  echo "FALLO al compilar:"
  printf '%s\n' "$OUT" | grep -iE "error" | head -20
  exit 1
fi

# And prove it: the .tmod has to be newer than the newest source file, or the build
# silently did nothing and the comparison would lie again.
TMOD="${MELEE_TMOD:-$HOME/Documents/My Games/Terraria/tModLoader/Mods/MeleeTerraria.tmod}"
[ -f "$TMOD" ] || { echo "FALLO: no esta el .tmod ($TMOD). Set MELEE_TMOD."; exit 1; }
NEWEST=$(find "$MOD" -name '*.cs' -newer "$TMOD" 2>/dev/null | head -1)
if [ -n "$NEWEST" ]; then
  echo "FALLO: el .tmod es mas viejo que $NEWEST -- la compilacion no produjo nada"
  exit 1
fi
echo "compilado: $(stat -c%y "$TMOD" 2>/dev/null | cut -d. -f1)"

# The gate runs again because the build took a while and the person may have started their
# own game in the meantime. Stale LAB instances are closed by enter.sh itself, each one
# re-classified right before its kill.
gate || exit $?

# ---------------------------------------------------------------- cerrar lo que se lanzo
LAUNCHED=0; LAB_P=""; LAB_S=""; LAUNCH_T=""
close_launched() {
  local rc=$? list kind p t why cl out krc
  trap - EXIT
  # La copia cortada de la verdad, tambien con Ctrl-C (intento 3, hallazgo D). Solo la de mktemp.
  if [ -n "${CUT_FILE-}" ]; then rm -f "$CUT_FILE"; CUT_FILE=""; fi
  [ "$LAUNCHED" -eq 1 ] || exit "$rc"
  if [ -z "$LAB_P" ]; then
    # enter.sh no llego a decir que PID lanzo: se buscan laboratorios arrancados despues de
    # lanzar (antes de lanzar enter.sh ya habia cerrado todos los demas).
    list=$(bash "$ENTER" --classify)
    while IFS='|' read -r kind p t why cl; do
      [ "$kind" = LAB ] || continue
      if [ "$(LC_ALL=C; [[ "$t" > "$LAUNCH_T" ]] && echo y)" = y ]; then LAB_P=$p; LAB_S=$t; fi
    done <<< "$list"
  fi
  if [ -z "$LAB_P" ]; then
    echo "cierre: no hay ninguna instancia del laboratorio lanzada por esta corrida"
    exit "$rc"
  fi
  if [ "$KEEP" -eq 1 ]; then
    echo "--keep: dejo abierto el laboratorio PID $LAB_P (inicio $LAB_S). Para cerrarlo:"
    echo "        bash \"$ENTER\" --kill-lab $LAB_P $LAB_S"
    exit "$rc"
  fi
  echo "cerrando el laboratorio que lance (PID $LAB_P, inicio $LAB_S), re-clasificandolo antes:"
  out=$(bash "$ENTER" --kill-lab "$LAB_P" "$LAB_S"); krc=$?
  printf '%s\n' "$out" | grep -v '^END$' | sed 's/^/  /'
  if [ "$krc" -ne 0 ]; then
    echo "AVISO: no pude cerrar el laboratorio (enter.sh --kill-lab salio con $krc)."
    [ "$rc" -eq 0 ] && rc=7
  fi
  exit "$rc"
}
trap close_launched EXIT
trap 'exit 130' INT TERM HUP

rm -f "$TRACE" "$DONE"
LAUNCH_T=$(date +%Y-%m-%dT%H:%M:%S.%6N)
LAUNCHED=1
EOUT=$(MELEE_SCRIPT=1 MELEE_FIGHTER="$FIGHTER" MELEE_FIGHTER_CKIND="$FIGHTER_CK" bash "$ENTER" 2>&1); ERC=$?
STARTED=$(printf '%s\n' "$EOUT" | sed -n 's/^LAB_STARTED|//p' | tail -1)
if [ -n "$STARTED" ]; then LAB_P=${STARTED%%|*}; LAB_S=${STARTED#*|}; fi
printf '%s\n' "$EOUT" | grep -v '^LAB_STARTED|' | sed 's/^/  enter.sh: /'
if [ "$ERC" -ne 0 ]; then
  echo "FALLO: no entro al mundo (enter.sh salio con $ERC)"
  exit "$ERC"
fi

echo "esperando a que termine la corrida (max ${TIMEOUT}s)..."
for i in $(seq 1 "$TIMEOUT"); do
  [ -f "$DONE" ] && { echo "corrida completa en ~${i}s: $(wc -l < "$TRACE") frames"; break; }
  sleep 1
done
[ -f "$DONE" ] || { echo "AVISO: no termino; comparando lo que haya ($(wc -l < "$TRACE" 2>/dev/null || echo 0) frames)"; }

# ---------------------------------------------------------------- el luchador de la traza (hallazgo B)
# Antes de comparar: la traza tiene que ser del luchador de la verdad. Cada fila del motor lleva "ck"
# y "fk" (lo que dice mtb_read_state_slot) y melee_trace.done la linea fighter= ckind= fkind= engine=.
# Las filas sin "ck" son del motor C#, que solo juega a Mario. Si algo no cuadra: codigo 8, sin comparar.
FCHECK=$(python - "$(cygpath -w "$TRACE")" "$(cygpath -w "$DONE")" "$FIGHTER" "$FIGHTER_CK" "$FIGHTER_FK" <<'PY' | tr -d '\r'
import json, sys
tr, dn, name, css, fk = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]), int(sys.argv[5])
done, have_done = {}, False
try:
    for line in open(dn, encoding="utf-8"):
        for tok in line.split():
            if "=" in tok:
                k, v = tok.split("=", 1)
                done[k] = v
    have_done = True
except OSError:
    pass
n = ok = nock = 0
bad = {}
try:
    for line in open(tr, encoding="utf-8"):
        if not line.strip():
            continue
        try:
            r = json.loads(line)
        except ValueError:
            bad["json roto"] = bad.get("json roto", 0) + 1
            continue
        n += 1
        if "ck" not in r:
            nock += 1
        elif r.get("ck") == css and r.get("fk") == fk:
            ok += 1
        else:
            k = "ck %s/fk %s" % (r.get("ck"), r.get("fk"))
            bad[k] = bad.get(k, 0) + 1
except OSError:
    pass
why = []
if have_done:
    if done.get("refused"):
        why.append("el mod se nego a jugar %s (motivo en client.log)" % done["refused"])
    if done.get("fighter") != name:
        why.append("melee_trace.done dice fighter=%s" % done.get("fighter", "(nada)"))
    if done.get("engine") == "1" and (done.get("ckind") != str(css) or done.get("fkind") != str(fk)):
        why.append("el motor dice que creo ckind %s / fkind %s" % (done.get("ckind"), done.get("fkind")))
if n == 0:
    why.append("la traza esta vacia")
if bad:
    why.append("filas de otro luchador: " + ", ".join("%s x%d" % kv for kv in sorted(bad.items())))
if nock and name != "MARIO":
    why.append("%d filas sin ck (motor C#: solo Mario)" % nock)
summ = "%d filas: %d con ckind %d/fkind %d, %d sin ck (motor C#); done: %s" % (
    n, ok, css, fk, nock, " ".join("%s=%s" % kv for kv in sorted(done.items())) if have_done else "no existe")
print(("FAIL|" + "; ".join(why) + " || " + summ) if why else ("OK|" + summ))
PY
)
case "$FCHECK" in
  OK\|*) echo "luchador comprobado: $FIGHTER (${FCHECK#OK|})" ;;
  *)
    echo "ABORTO (codigo 8): la traza no es del luchador de la verdad ($FIGHTER, ckind $FIGHTER_CK / fkind $FIGHTER_FK):"
    echo "        ${FCHECK#FAIL|}"
    echo "        No comparo nada."
    exit 8 ;;
esac

# El corte: una copia temporal con las primeras CUT_ROWS filas (la verdad no se toca).
CMP_TRUTH="$TRUTH"; CUT_FILE=""
if [ -n "$CUT_ROWS" ]; then
  CUT_FILE=$(mktemp --suffix=.jsonl "${TMPDIR:-/tmp}/truth_cut_XXXXXX")
  head -n "$CUT_ROWS" "$TRUTH_U" > "$CUT_FILE"
  CMP_TRUTH=$(cygpath -w "$CUT_FILE")
  echo "verdad cortada a $CUT_ROWS filas (copia temporal $CMP_TRUTH)"
fi
python "$MOD/tools/compare_trace.py" "$CMP_TRUTH" "$(cygpath -w "$TRACE")" --to-pixels 3.5
RC=$?
[ -n "$CUT_FILE" ] && rm -f "$CUT_FILE"
exit $RC
