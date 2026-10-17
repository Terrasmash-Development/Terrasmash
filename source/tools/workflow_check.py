#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Validate the workflow ledger (workflow/ledger.json) against its own rules.

The ledger's `rules` field states the Universal Modder loop rules (skill
`mod-any-game`, phases 0-10) as text; workflow/RULES.md is the authoritative
source. This script turns each of them into an executable check, so the loop
cannot treat as done what is not verified. Every check affects the exit status.

Usage:
    python tools/workflow_check.py [path/to/ledger.json] [--root MOD_ROOT]
    python tools/workflow_check.py --shutdown-gate [path/to/ledger.json]

Exit status:
    0  no rule is violated
    1  at least one rule is violated (every violation is printed)
    2  the ledger cannot be read: missing file, invalid UTF-8, a BOM, invalid
       JSON, NaN/Infinity, or a key repeated inside one object (at any depth;
       a plain JSON parser would silently keep the last value)
With --shutdown-gate the exit status is 0 (gate open) or 1 (closed); an
unreadable ledger or an internal error keeps the gate closed.

Values are checked against whitelists:
  - statuses, verdicts, levels and fighter names must match exactly (no
    trimming, no case folding), so non-ASCII look-alikes and control
    characters are rejected;
  - an agent (implementer, verifier) is null or a printable-ASCII string
    'name' or 'name note', where name is [A-Za-z0-9] then [A-Za-z0-9_.:-]
    ending in a letter or digit. Lists, booleans and objects are rejected.
    For the normal rules, identity ignores the note, case, punctuation and an
    'agent' prefix, so 'Agent:Route [re-ran]', 'agent-route' and 'route' are
    all 'agent:route'. The shutdown gate is stricter (see below);
  - evidence (tasks, components, final verification, loop success) is a list
    of strings, each with at least one ASCII letter or digit [A-Za-z0-9];
    phase evidence is a list of objects with a known level and a ref that has
    one too. Blank-looking characters (Hangul fillers, Braille blank,
    zero-width spaces) therefore never count as evidence;
  - a path names one regular, non-empty file: no glob characters, no '.' or
    '..' segments, no ':' outside a drive letter, no surrounding spaces.
The normal rules still read notes in one place: an agent field whose note says
'running' or 'in progress' is a [verification] violation. That is a word list,
so it only ever adds violations; the shutdown gate does not rely on it.

Rules (violation name in brackets):
  [integrity]      the structure above; phases 0-10 all present; ids unique.
  [start_order]    a phase may be in_progress or done only when its
                   requires_done_to_start phases are done; blocked is allowed
                   and records the unmet prerequisite. failed is held to the
                   same condition, because a phase only fails after work in it.
  [finish_order]   a phase may be done only when every earlier phase (RULES.md
                   2) and every phase in its requires_done_to_finish are done;
                   phase N must keep N-1 in requires_done_to_finish.
  [deliverables]   a done phase names deliverables, each one exists, and at
                   least one of them can be checked here.
  [evidence]       a done phase has real-run or synthetic-test evidence
                   (source-inspection is enough for phases 0-4).
  [required_tasks] a done phase has every required task verified.
  [open_tasks]     a done phase has no task of its own pending, launch_failed,
                   running, reported or rejected.
  [test_failed]    a done phase has no own or required task with last_test fail.
  [verification]   a verified task has a valid verifier distinct from its
                   valid implementer, neither still running, a report file
                   that exists here, evidence and last_test == pass.
  [launches_game]  every task says launches_game: true/false. A task with
                   launches_game: true that is running, reported or verified
                   needs phase 3 (lab) done if it belongs to phases 4-10, and
                   real-run backup evidence in phase 3 (an item whose what or
                   ref mentions 'backup') if it belongs to phases 0-3.
  [retries]        attempts counts launches; max_attempts is 3 (RULES.md 3).
                   A task may be running or reported on its last attempt;
                   attempts > max_attempts is a violation, and so is a task at
                   max_attempts that is pending or rejected (it waits for an
                   attempt it does not have): it must be blocked or failed.
  [launch_failed]  launch_failed at max_attempts must become blocked, and a
                   task blocked or failed at max_attempts that never had an
                   implementer needs a blocker with needs == 'tool'.
  [loops]          max_no_progress is 3 (RULES.md 6); a running loop is below
                   it and not past max_iterations; a success loop has evidence.

Tracks (docs/LEDGER_TRACKS.md). RULES.md 2 makes every new piece of work (each
fighter, each component) start at phase 1. Besides core (ledger.phases, 0-10:
the engine route and Mario), ledger.tracks holds one track per Melee fighter,
'fighter:<exact name>', and per component, 'component:<name>': 32 ids, each
once, each {"id", "phases"} with phases 1-10 once each and keys only id,
status, required_tasks, deliverables and evidence. A task belongs to the tracks
in its 'tracks' list (exact ids, each once; absent means ['core']), and a task
outside core has a phase in 1-10. [finish_order], [deliverables], [evidence],
[required_tasks], [open_tasks] and [test_failed] apply inside each track, over
the tasks that belong to it; a track's phase 1 also needs core's phase 0
(intake is done once). Anything else in tracks is an [integrity] violation.
[launches_game] is always judged against core's phase 3: there is one lab
(one lab, its backups, its harness), so a track cannot declare its own. A
ledger without 'tracks' is checked as core only, as before; the gate then stays
closed.

--shutdown-gate (workflow/RULES.md section 7) decides whether the user's PC may
be shut down. A false open would shut the PC down by mistake, so the gate
never interprets free text: every value it reads must be one of a few exact
forms, and anything else (a note, an alias, an unknown key) keeps it closed.
It exits 0 ONLY when every condition holds:
  rules        no rule violation at all;
  paths        no path that cannot be checked here;
  ledger_keys  the top-level keys are among those the ledger has today
               (schema, project, source_of_truth, rules, iteration, phases,
               tasks, loops, blockers, next_action, goal, ticks, schedulers,
               decisions, budget, queue) or tracks: an unknown section could
               hold work in flight, e.g. a second task list;
  goal         goal is an object whose keys are among deliverable, strategy,
               contrast_rule, fighters, components, final_verification and
               shutdown_gate;
  phases       phases 0-9 are all done;
  fighters     goal.fighters lists the 26 Melee fighters once each, by exact
               name. Every key other than name and files is a column, and the
               six columns kb_search, data_extracted, engine_fighter_create,
               sprites, trace_vs_original and playable_real_run must exist.
               trace_vs_original and playable_real_run must be the object
               {"status": "verified", "level": "real-run", "ref": PATH} with
               exactly those three keys. Any other column is that object
               (level real-run, synthetic-test or source-inspection) or the
               text 'verified', exactly, with no note. In every such object
               the ref has a letter or digit, and when the level is real-run
               it is a path to an existing, non-empty file that resolves
               (links, junctions, case) strictly inside the mod root, is
               not in workflow/ nor the ledger being checked, and holds an
               ASCII letter or digit in its first 64 KiB;
  components   exactly HUD, controls, sounds, local_multiplayer, camera and
               blast_zones (RULES.md 1 with the user's extension of
               2026-10-09), once each by exact name, so a missing,
               duplicated or renamed one closes the gate; each with keys only
               among name, scope, source_of_truth, status, verified and
               evidence (no two of them differing only in case), verified:
               true, status as the real-run object above, and evidence;
  final_verification  keys exactly verdict, verifier and evidence; verdict
               exactly VERIFICADO; the verifier exactly 'agent:<id>' with
               <id> = [a-z0-9](?:[a-z0-9-]*[a-z0-9])? (the one id grammar:
               hyphens only inside), no note; not the coordinator, i.e. its
               key does not start with 'orchestrator' and is not the key of
               the owner in workflow/ORCHESTRATOR.json, of the checked root
               or of the mod this tool sits in (a file that exists but
               names no owner, or repeats a key (O10), closes the gate);
               and the implementer of no task (below); evidence is not empty;
  agents       every implementer and verifier of every task is null or
               exactly 'agent:<id>' as above, with no note, and a verified
               task has both, for two different agents;
  running_tasks  no task is running, reported, launch_failed or rejected, or
               has an unknown status;
  queue        queue is absent or a list whose every item is exactly the id
               of a task in ledger.tasks: 'verify T-x (running)' or any other
               note may be work in flight, which the gate cannot read.
  tracks       ledger.tracks holds the 32 tracks once each by exact id, with
               keys exactly id and phases, phases 1-10 once each, keys only
               among the allowed ones and every status exactly 'done'; and the
               'tracks' of every task, when present, is a non-empty list of
               exact track ids, each once. A missing, extra or duplicated
               track, a missing phase or an unknown track id closes the gate.
Gate identity: 'agent:<id>' is the agent <id> (the prefix is removed once and
the rest compared exactly). Its key is <id> without hyphens and without any
number of leading 'agent'; two agents with equal keys are treated as possibly
the same agent, which only keeps the gate closed: 'agent:agent-route' may be
'agent:route'. The key comes from the same grammar as the id, so every id the
gate accepts has one; an identity check that cannot compute its key closes the
gate instead of being skipped. A final verifier that may be an implementer
closes the gate.
It does not check RULES.md 7.5 (field note written, git commit, MODLOG entry)
or 7.6 (user idle), nor what evidence strings mean, nor that the final
verifier really re-ran the 26 fighters. The free-text sections (decisions,
ticks, next_action...) are not read; queue is read only as above.

Deliverable and report paths are relative to the mod root. Absolute Windows
paths (a drive letter, then a slash) are accepted (a real-run ref of the gate only inside the mod
root). Paths under ~/ and WSL paths (/home/..., and a UNC share whose name starts with the letters
wsl) cannot be checked from Windows: they are listed as NOT CHECKABLE,
they never count as a deliverable or report that exists, and they keep the
shutdown gate closed.

Standard library only; Python 3.10+.
"""
from __future__ import annotations

import argparse
import json
import os
import re
import sys
import traceback
import unicodedata
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path

MOD_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_LEDGER = MOD_ROOT / "workflow" / "ledger.json"

# The mod-any-game loop has exactly these phases; none may be deleted to skip it.
UM_PHASE_IDS = frozenset(range(11))
LAB_PHASE = 3
# RULES.md 2: tasks of phases 4-10 launch the game only once the lab is done; earlier ones need backups.
LAB_GATED_PHASES = frozenset(range(LAB_PHASE + 1, 11))
LAUNCH_ACTIVE_STATUSES = frozenset({"running", "reported", "verified"})
# RULES.md 3 (at most 3 attempts per task) and 6 (3 ticks without progress).
MAX_ATTEMPTS = 3
MAX_NO_PROGRESS = 3

PHASE_STATUSES = frozenset({"pending", "in_progress", "blocked", "done", "failed"})
# rules.start_order: these statuses need the start prerequisites done; pending and blocked do not.
START_GUARDED = frozenset({"in_progress", "done", "failed"})
TASK_STATUSES = frozenset({
    "pending", "launch_failed", "running", "reported",
    "verified", "rejected", "blocked", "failed",
})
LOOP_STATES = frozenset({"running", "success", "blocked", "failed"})
LAST_TEST_VALUES = frozenset({"pass", "fail", "not_run"})

EVIDENCE_LEVELS = frozenset({
    "real-run", "synthetic-test", "source-inspection",
    "design", "proposal", "creator-report",
})
STRONG_EVIDENCE = frozenset({"real-run", "synthetic-test"})
# Phases 0-4 (intake .. source-of-truth) may close on reading sources.
SOURCE_INSPECTION_PHASES = frozenset(range(5))

# rules.retries: at max_attempts these statuses wait for an attempt the task does not have.
WAITING_FOR_ATTEMPT = frozenset({"pending", "launch_failed", "rejected"})
# Work that is not finished; a done phase may not keep any of its own.
OPEN_TASK_STATUSES = frozenset({"pending", "launch_failed", "running", "reported", "rejected"})
# Work in flight; the shutdown gate stays closed while any task is in one of these.
IN_FLIGHT_STATUSES = frozenset({"running", "reported", "launch_failed", "rejected"})

# Shutdown gate (workflow/RULES.md section 7).
GATE_PHASES = tuple(range(10))
MELEE_ROSTER = frozenset({
    "Dr. Mario", "Mario", "Luigi", "Bowser", "Peach", "Yoshi", "Donkey Kong",
    "Captain Falcon", "Ganondorf", "Falco", "Fox", "Ness", "Ice Climbers", "Kirby",
    "Samus", "Zelda", "Sheik", "Link", "Young Link", "Pichu", "Pikachu", "Jigglypuff",
    "Mewtwo", "Mr. Game & Watch", "Marth", "Roy",
})
FIGHTER_COLUMNS = (
    "kb_search", "data_extracted", "engine_fighter_create",
    "sprites", "trace_vs_original", "playable_real_run",
)
REAL_RUN_COLUMNS = frozenset({"trace_vs_original", "playable_real_run"})
FIGHTER_META_KEYS = frozenset({"name", "files"})
CELL_KEYS = frozenset({"status", "level", "ref"})
CELL_LEVELS = frozenset({"real-run", "synthetic-test", "source-inspection"})
REAL_RUN = "real-run"
# The only text a fighter cell may hold in the gate: no note, because the gate does not read notes.
VERIFIED_TEXT = "verified"
# The deliverable's components: RULES.md 1 and the user's extension of 2026-10-09 (sounds, local
# multiplayer, Smash camera, blast zones). Each needs a real run; a missing one keeps the gate closed.
GOAL_COMPONENTS = ("HUD", "controls", "sounds", "local_multiplayer", "camera", "blast_zones")
# Tracks (docs/LEDGER_TRACKS.md; RULES.md 2: every new piece of work starts at phase 1). Core is
# ledger.phases (0-10); every other track is one fighter or one component, with phases 1-10.
CORE_TRACK = "core"
TRACK_IDS = frozenset({f"fighter:{name}" for name in MELEE_ROSTER}
                      | {f"component:{name}" for name in GOAL_COMPONENTS})
TASK_TRACK_IDS = TRACK_IDS | {CORE_TRACK}
TRACK_PHASE_IDS = frozenset(range(1, 11))
TRACK_KEYS = frozenset({"id", "phases"})
TRACK_PHASE_KEYS = frozenset({"id", "status", "required_tasks", "deliverables", "evidence"})
TRACK_PHASE_REQUIRED = frozenset({"id", "status"})
UM_PHASE_NAMES = ("intake", "recon", "route", "lab", "source-of-truth", "vertical-slice", "assets",
                  "verify-in-real-game", "record", "package", "field-note")
FINAL_VERDICT = "VERIFICADO"
COORDINATOR = "orchestrator"

# Gate key whitelists. LEDGER_KEYS and GOAL_KEYS are the keys workflow/ledger.json has on
# 2026-10-09, plus 'tracks' (docs/LEDGER_TRACKS.md), which the gate reads; a new section keeps the
# gate closed until it is added here on purpose.
LEDGER_KEYS = frozenset({
    "schema", "project", "source_of_truth", "rules", "iteration", "phases", "tasks", "loops",
    "blockers", "next_action", "goal", "ticks", "schedulers", "decisions", "budget", "queue",
    "tracks",
})
GOAL_KEYS = frozenset({
    "deliverable", "strategy", "contrast_rule", "fighters", "components", "final_verification",
    "shutdown_gate",
})
COMPONENT_KEYS = frozenset({"name", "scope", "source_of_truth", "status", "verified", "evidence"})
FINAL_KEYS = frozenset({"verdict", "verifier", "evidence"})

# Whitelists: ASCII only, always applied with fullmatch so a trailing newline cannot slip through.
_RECORD_ID = re.compile(r"[A-Za-z0-9][A-Za-z0-9_.:-]*", re.ASCII)
_AGENT = re.compile(r"(?P<id>[A-Za-z0-9](?:[A-Za-z0-9_.:-]*[A-Za-z0-9])?)(?: (?P<note>[ -~]*))?", re.ASCII)
# The one agent-id grammar of this file: lower-case letters and digits, hyphens only inside, so an id
# starts AND ends with a letter or digit ('agent:lab-' holds no id). Everything the gate does with an
# agent (its form, its identity key, the coordinator and the loop owner) derives from this grammar
# alone; the gate never re-parses an id with another grammar (VALIDATOR_v4: A05, H1, H2).
_AGENT_ID = r"[a-z0-9](?:[a-z0-9-]*[a-z0-9])?"
# The only agent form the shutdown gate accepts: 'agent:<id>', lower-case, no note.
_GATE_AGENT = re.compile(rf"agent:(?P<id>{_AGENT_ID})", re.ASCII)
_AGENT_ID_ONLY = re.compile(_AGENT_ID, re.ASCII)
# The owner in workflow/ORCHESTRATOR.json: its first word, lower-cased, with an optional 'agent:'.
_OWNER_ID = re.compile(rf"(?:agent:)?(?P<id>{_AGENT_ID})", re.ASCII)
ORCHESTRATOR_FILE = ("workflow", "ORCHESTRATOR.json")
# A real-run ref must hold an ASCII letter or digit in its first REF_SCAN_BYTES bytes (R01, R02).
_ALNUM_BYTE = re.compile(rb"[A-Za-z0-9]")
REF_SCAN_BYTES = 64 * 1024
# Evidence and refs must hold at least one of these; blank-looking Unicode never counts.
_ALNUM = re.compile(r"[A-Za-z0-9]", re.ASCII)
# Normal rules only (never the gate): applied to an NFKC-normalised, lower-cased copy.
_ALIVE = re.compile(r"running|in[ _-]?progress")

_WIN_DRIVE = re.compile(r"^[A-Za-z]:[\\/]")
_WSL_UNC = re.compile(r"^(?:\\\\|//)wsl(?:\$|\.localhost)[\\/]", re.IGNORECASE)
_GLOB_CHARS = frozenset("*?[]{}")


# --------------------------------------------------------------------------
# Report
# --------------------------------------------------------------------------

@dataclass
class Violation:
    rule: str
    where: str
    message: str

    def __str__(self) -> str:
        return f"VIOLATION [{self.rule}] {self.where}: {self.message}"


@dataclass
class Uncheckable:
    where: str
    path: str
    reason: str

    def __str__(self) -> str:
        return f"NOT CHECKABLE {self.where}: '{self.path}' ({self.reason})"


@dataclass
class Report:
    violations: list[Violation] = field(default_factory=list)
    uncheckable: list[Uncheckable] = field(default_factory=list)
    summary: list[str] = field(default_factory=list)
    phases: dict = field(default_factory=dict)
    tasks: dict = field(default_factory=dict)
    tracks: dict = field(default_factory=dict)

    def violate(self, rule: str, where: str, message: str) -> None:
        self.violations.append(Violation(rule, where, message))

    @property
    def ok(self) -> bool:
        return not self.violations


# --------------------------------------------------------------------------
# Value whitelists
# --------------------------------------------------------------------------

def _is_int(value: object) -> bool:
    return isinstance(value, int) and not isinstance(value, bool)


def _visible(value: object) -> bool:
    """A string with at least one ASCII letter or digit (a whitelist: blank-looking
    Unicode such as U+3164, U+2800 or U+200B never makes evidence)."""
    return isinstance(value, str) and _ALNUM.search(value) is not None


def _alive_marker(value: object) -> bool:
    """True when an agent field says the agent is still running, e.g. 'agent:x (running)'."""
    if not isinstance(value, str):
        return False
    text = unicodedata.normalize("NFKC", value)
    text = "".join(ch for ch in text if unicodedata.category(ch)[0] not in "CM").lower()
    return bool(_ALIVE.search(text))


def _canonical(token: str) -> str:
    """'Agent:Route' / 'agent-route' / 'route' -> 'route'. Over-matching only adds violations."""
    text = re.sub(r"[^a-z0-9]", "", token.lower())
    return text[len("agent"):] if text.startswith("agent") and len(text) > len("agent") else text


@dataclass(frozen=True)
class Agent:
    raw: str
    token: str | None      # the identifier without its note; None when the value is invalid
    identity: str | None   # canonical identity used for comparisons
    alive: bool
    problem: str | None

    @property
    def valid(self) -> bool:
        return self.problem is None


def parse_agent(value: object) -> Agent | None:
    """None for null; otherwise an Agent, whose `problem` says why the value is not an identifier."""
    if value is None:
        return None
    if not isinstance(value, str):
        return Agent(repr(value), None, None, False,
                     f"must be a string agent identifier, got {type(value).__name__}")
    alive = _alive_marker(value)
    match = _AGENT.fullmatch(value)
    if not match:
        return Agent(value, None, None, alive,
                     "is not an agent identifier ('agent:name' or 'agent:name note', printable ASCII)")
    token = match.group("id")
    return Agent(value, token, _canonical(token), alive, None)


def _gate_identity(value: object) -> str | None:
    """'agent:route' -> 'route'; None for anything that is not exactly 'agent:<id>' (no note)."""
    match = _GATE_AGENT.fullmatch(value) if isinstance(value, str) else None
    return match.group("id") if match else None


def _gate_key(ident: object) -> str | None:
    """A deliberately coarse key of a gate id: two ids with the same key may be the same agent.
    Drops the hyphens and every leading 'agent', so 'agent-route', 'agent-agent-route' and
    'r-o-u-t-e' all give 'route'. It is computed from the id in the one grammar (_AGENT_ID), so
    every id the gate accepts has a key; None otherwise, and then every caller closes the gate."""
    if not isinstance(ident, str) or not _AGENT_ID_ONLY.fullmatch(ident):
        return None
    key = ident.replace("-", "")
    while key.startswith("agent") and len(key) > len("agent"):
        key = key[len("agent"):]
    return key


def _owner_key(root: Path) -> tuple[str | None, str | None]:
    """The key of the session that owns the loop in workflow/ORCHESTRATOR.json: the first word of
    'owner', lower-cased, without an optional 'agent:' prefix, in the one id grammar. Today's
    'main-desktop-session (the conversation started ...)' gives 'main-desktop-session', whose key is
    'maindesktopsession'. Returns (key, None); (None, None) when the file does not exist (no owner is
    registered); (None, why) when it exists but no owner can be derived, which closes the gate. A key
    repeated in one object makes the file unreadable, as in load_ledger: a parser would keep only the
    last one, so the owner would depend on the order of the keys (O10)."""
    path = root.joinpath(*ORCHESTRATOR_FILE)
    name = "/".join(ORCHESTRATOR_FILE)
    if not os.path.lexists(path):
        return None, None
    try:
        data = json.loads(path.read_bytes().decode("utf-8"), object_pairs_hook=_no_duplicate_keys)
    except (OSError, ValueError, RecursionError) as exc:
        return None, f"cannot read {name}: {exc}"
    owner = data.get("owner") if isinstance(data, dict) else None
    words = owner.split() if isinstance(owner, str) else []
    match = _OWNER_ID.fullmatch(words[0].lower()) if words else None
    key = _gate_key(match.group("id")) if match else None
    if key is None:
        return None, f"{name} owner {owner!r} does not start with an agent id ({_AGENT_ID})"
    return key, None


def _valid_phase_evidence(item: object) -> bool:
    return isinstance(item, dict) and item.get("level") in EVIDENCE_LEVELS and _visible(item.get("ref"))


def _is_backup_evidence(item: object) -> bool:
    if not _valid_phase_evidence(item) or item.get("level") != "real-run":
        return False
    text = " ".join(v for v in (item.get("what"), item.get("ref")) if isinstance(v, str))
    return "backup" in text.lower()


# --------------------------------------------------------------------------
# Paths
# --------------------------------------------------------------------------

def path_problem(raw: object) -> str | None:
    """Why `raw` is not a path naming one file, or None when its form is acceptable."""
    if not isinstance(raw, str) or not raw:
        return "must be a non-empty string"
    if raw != raw.strip():
        return "has leading or trailing whitespace"
    if any(unicodedata.category(ch)[0] == "C" for ch in raw):
        return "contains control or invisible characters"
    if any(ch in _GLOB_CHARS for ch in raw):
        return "is a glob pattern; name one file"
    body = raw[2:] if _WIN_DRIVE.match(raw) else raw
    if ":" in body:
        return "uses ':' outside a drive letter"
    if any(seg in (".", "..") for seg in re.split(r"[\\/]", raw)):
        return "has a '.' or '..' segment; name one file"
    if not _visible(raw):
        return "has no letter or digit"
    return None


def resolve_path(raw: str, root: Path) -> tuple[Path | None, str | None]:
    """Return (path, None) when `raw` can be checked here, else (None, reason)."""
    if raw.startswith("~"):
        return None, "home-relative path (~), lives in WSL; cannot be checked from Windows"
    if _WSL_UNC.match(raw):
        return None, "WSL network path; cannot be checked from Windows"
    if os.name == "nt":
        if raw.startswith("/") and not raw.startswith("//"):
            return None, "POSIX absolute path (WSL); cannot be checked from Windows"
        if _WIN_DRIVE.match(raw):
            return Path(raw), None
    elif _WIN_DRIVE.match(raw):
        return None, "Windows absolute path; run the check on Windows"
    if os.path.isabs(raw):
        return Path(raw), None
    return root / raw, None


FILE_OK, FILE_BAD, FILE_UNCHECKABLE = "ok", "bad", "uncheckable"


def check_file(raw: str, root: Path, where: str, report: Report) -> tuple[str, str]:
    """Check a well-formed path: (FILE_OK, ''), (FILE_BAD, why) or (FILE_UNCHECKABLE, why)."""
    state, detail = file_state(raw, root)
    if state == FILE_UNCHECKABLE:
        report.uncheckable.append(Uncheckable(where, raw, detail))
    return state, detail


def file_state(raw: str, root: Path) -> tuple[str, str]:
    """check_file without recording anything."""
    path, reason = resolve_path(raw, root)
    if path is None:
        return FILE_UNCHECKABLE, reason or "not checkable"
    try:
        if not path.is_file():
            return FILE_BAD, "does not exist or is not a regular file"
        if path.stat().st_size == 0:
            return FILE_BAD, "is an empty file"
    except (OSError, ValueError):
        return FILE_BAD, "cannot be read"
    return FILE_OK, ""


# --------------------------------------------------------------------------
# Normalised ledger records
# --------------------------------------------------------------------------

@dataclass
class Phase:
    id: int
    name: str
    status: str | None
    requires_done_to_start: list
    requires_done_to_finish: list
    required_tasks: list
    deliverables: list
    evidence: list
    track: str = CORE_TRACK

    @property
    def where(self) -> str:
        base = f"phase {self.id} ({self.name})" if self.name else f"phase {self.id}"
        return base if self.track == CORE_TRACK else f"track {self.track} {base}"


@dataclass
class Task:
    id: str
    phase: object
    status: str | None
    implementer: Agent | None
    verifier: Agent | None
    attempts: int | None
    max_attempts: int | None
    report: object
    last_test: str | None
    evidence: list
    launches_game: bool | None
    tracks: tuple = (CORE_TRACK,)

    @property
    def where(self) -> str:
        return f"task {self.id}"


@dataclass
class Loop:
    id: str
    state: str | None
    iteration: int | None
    max_iterations: int | None
    no_progress: int | None
    max_no_progress: int | None
    success_evidence: list

    @property
    def where(self) -> str:
        return f"loop {self.id}"


@dataclass
class Blocker:
    id: str
    blocks: list
    needs: object


def _objects(ledger: dict, key: str, report: Report) -> list[dict]:
    value = ledger.get(key)
    if value is None:
        report.violate("integrity", "ledger", f"missing '{key}' list")
        return []
    if not isinstance(value, list):
        report.violate("integrity", "ledger", f"'{key}' must be a list")
        return []
    out = []
    for i, item in enumerate(value):
        if isinstance(item, dict):
            out.append(item)
        else:
            report.violate("integrity", f"{key}[{i}]", "entry must be an object")
    return out


def _int_field(obj: dict, key: str, where: str, report: Report) -> int | None:
    value = obj.get(key)
    if _is_int(value) and value >= 0:
        return value
    report.violate("integrity", where, f"'{key}' must be a non-negative integer, got {value!r}")
    return None


def _list_field(obj: dict, key: str, where: str, report: Report) -> list:
    value = obj.get(key, [])
    if value is None:
        return []
    if isinstance(value, list):
        return value
    report.violate("integrity", where, f"'{key}' must be a list, got {type(value).__name__}")
    return []


def _status_field(obj: dict, key: str, allowed: frozenset, where: str, report: Report) -> str | None:
    value = obj.get(key)
    if isinstance(value, str) and value in allowed:
        return value
    report.violate(
        "integrity", where,
        f"'{key}' is {value!r}; allowed: {', '.join(sorted(allowed))}",
    )
    return None


def _text_items(items: list, key: str, where: str, report: Report) -> None:
    for i, item in enumerate(items):
        if not _visible(item):
            report.violate("integrity", where,
                           f"{key}[{i}] must be a string with a letter or digit, got {item!r}")


def _agent_field(obj: dict, key: str, where: str, report: Report) -> Agent | None:
    agent = parse_agent(obj.get(key))
    if agent is not None and not agent.valid:
        report.violate("integrity", where, f"'{key}' {agent.raw!r} {agent.problem}")
    return agent


def _unique_ids(raw: list[dict], label: str, report: Report, *, want_int: bool) -> list[tuple[object, dict]]:
    """Validate ids and return (id, obj) pairs for entries with a usable, first-seen id."""
    seen: set = set()
    out = []
    for i, obj in enumerate(raw):
        ident = obj.get("id")
        ok = _is_int(ident) if want_int else (isinstance(ident, str) and bool(_RECORD_ID.fullmatch(ident)))
        if not ok:
            kind = "an integer" if want_int else "an ASCII identifier ([A-Za-z0-9][A-Za-z0-9_.:-]*)"
            report.violate("integrity", f"{label}[{i}]", f"'id' must be {kind}, got {ident!r}")
            continue
        if ident in seen:
            report.violate("integrity", f"{label} {ident}", "duplicate id")
            continue
        seen.add(ident)
        out.append((ident, obj))
    return out


# --------------------------------------------------------------------------
# Parsing + integrity
# --------------------------------------------------------------------------

def _parse_phases(ledger: dict, report: Report) -> dict[int, Phase]:
    phases: dict[int, Phase] = {}
    for pid, obj in _unique_ids(_objects(ledger, "phases", report), "phase", report, want_int=True):
        name = obj.get("name") if isinstance(obj.get("name"), str) else ""
        where = f"phase {pid} ({name})" if name else f"phase {pid}"
        phases[pid] = Phase(
            id=pid,
            name=name,
            status=_status_field(obj, "status", PHASE_STATUSES, where, report),
            requires_done_to_start=_list_field(obj, "requires_done_to_start", where, report),
            requires_done_to_finish=_list_field(obj, "requires_done_to_finish", where, report),
            required_tasks=_list_field(obj, "required_tasks", where, report),
            deliverables=_list_field(obj, "deliverables", where, report),
            evidence=_list_field(obj, "evidence", where, report),
        )

    missing = sorted(UM_PHASE_IDS - phases.keys())
    extra = sorted(phases.keys() - UM_PHASE_IDS)
    if missing:
        report.violate("integrity", "ledger",
                       f"mod-any-game phases missing: {missing} (phases 0-10 may not be deleted)")
    if extra:
        report.violate("integrity", "ledger", f"phase ids outside 0-10: {extra}")

    for ph in phases.values():
        for key in ("requires_done_to_start", "requires_done_to_finish"):
            for ref in getattr(ph, key):
                if not _is_int(ref) or ref not in phases:
                    report.violate("integrity", ph.where, f"{key} references unknown phase {ref!r}")
        # RULES.md 2: the order 0 -> 1 -> ... -> 10 is fixed; the list may add phases, never drop it.
        if ph.id >= 1 and (ph.id - 1) not in [r for r in ph.requires_done_to_finish if _is_int(r)]:
            report.violate("finish_order", ph.where,
                           f"requires_done_to_finish {ph.requires_done_to_finish} must keep phase {ph.id - 1} "
                           f"(phases finish in order 0-10, RULES.md 2)")
        _check_phase_items(ph, report)
    return phases


def _check_phase_items(ph: Phase, report: Report) -> None:
    """The form of a phase's required_tasks, evidence and deliverables (core and track phases)."""
    for i, ref in enumerate(ph.required_tasks):
        if not isinstance(ref, str):
            report.violate("integrity", ph.where, f"required_tasks[{i}] must be a task id, got {ref!r}")
    for i, item in enumerate(ph.evidence):
        if not isinstance(item, dict) or item.get("level") not in EVIDENCE_LEVELS:
            level = item.get("level") if isinstance(item, dict) else item
            report.violate("integrity", ph.where,
                           f"evidence[{i}] level {level!r} is not one of {', '.join(sorted(EVIDENCE_LEVELS))}")
        elif not _visible(item.get("ref")):
            report.violate("integrity", ph.where, f"evidence[{i}] needs a non-empty 'ref'")
    for i, item in enumerate(ph.deliverables):
        raw = item.get("path") if isinstance(item, dict) else None
        problem = path_problem(raw)
        if problem:
            report.violate("integrity", ph.where, f"deliverables[{i}] path {raw!r} {problem}")


def _parse_tracks(ledger: dict, report: Report) -> dict[str, dict[int, Phase]]:
    """ledger.tracks (docs/LEDGER_TRACKS.md): the 32 fighter and component tracks, each once by exact
    id, closed keys. Absent: core only (a ledger from before the tracks), and the gate stays closed."""
    if "tracks" not in ledger:
        return {}
    raw = ledger["tracks"]
    if not isinstance(raw, list):
        report.violate("integrity", "ledger", f"'tracks' must be a list, got {type(raw).__name__}")
        return {}
    tracks: dict[str, dict[int, Phase]] = {}
    for i, obj in enumerate(raw):
        if not isinstance(obj, dict):
            report.violate("integrity", f"tracks[{i}]", "entry must be an object")
            continue
        tid = obj.get("id")
        if not (isinstance(tid, str) and tid in TRACK_IDS):
            report.violate("integrity", f"tracks[{i}]",
                           f"'id' {tid!r} is not a track id: exactly 'fighter:<Melee fighter>' or "
                           f"'component:<{'|'.join(GOAL_COMPONENTS)}>' (core is ledger.phases)")
            continue
        if tid in tracks:
            report.violate("integrity", f"track {tid}", "duplicate track")
            continue
        keys = _key_problem(obj, TRACK_KEYS, TRACK_KEYS)
        if keys:
            report.violate("integrity", f"track {tid}", keys)
        tracks[tid] = _parse_track_phases(tid, obj.get("phases"), report)
    missing = sorted(TRACK_IDS - tracks.keys())
    if missing:
        report.violate("integrity", "ledger", f"tracks missing: {missing} (one per fighter and component)")
    return tracks


def _parse_track_phases(tid: str, raw: object, report: Report) -> dict[int, Phase]:
    phases: dict[int, Phase] = {}
    if not isinstance(raw, list):
        report.violate("integrity", f"track {tid}", f"'phases' must be a list, got {type(raw).__name__}")
        return phases
    for i, obj in enumerate(raw):
        if not isinstance(obj, dict):
            report.violate("integrity", f"track {tid} phases[{i}]", "entry must be an object")
            continue
        pid = obj.get("id")
        if not (_is_int(pid) and pid in TRACK_PHASE_IDS):
            report.violate("integrity", f"track {tid} phases[{i}]",
                           f"'id' must be an integer 1-10 (phase 0, intake, is core's), got {pid!r}")
            continue
        if pid in phases:
            report.violate("integrity", f"track {tid} phase {pid}", "duplicate phase")
            continue
        ph = Phase(id=pid, name=UM_PHASE_NAMES[pid], status=None, requires_done_to_start=[],
                   requires_done_to_finish=[pid - 1], required_tasks=[], deliverables=[], evidence=[],
                   track=tid)
        keys = _key_problem(obj, TRACK_PHASE_KEYS, TRACK_PHASE_REQUIRED)
        if keys:
            report.violate("integrity", ph.where, keys)
        ph.status = _status_field(obj, "status", PHASE_STATUSES, ph.where, report)
        ph.required_tasks = _list_field(obj, "required_tasks", ph.where, report)
        ph.deliverables = _list_field(obj, "deliverables", ph.where, report)
        ph.evidence = _list_field(obj, "evidence", ph.where, report)
        _check_phase_items(ph, report)
        phases[pid] = ph
    missing = sorted(TRACK_PHASE_IDS - phases.keys())
    if missing:
        report.violate("integrity", f"track {tid}", f"phases missing: {missing} (each track has phases 1-10)")
    return phases


def _task_tracks(obj: dict, tracks: dict, where: str, report: Report) -> tuple:
    """The tracks a task belongs to: its 'tracks', a list of exact ids, each once; absent means core.
    A bad value is an integrity violation, and a task left with no valid track counts in core, so
    open work never drops out of every phase check."""
    if "tracks" not in obj:
        return (CORE_TRACK,)
    value = obj["tracks"]
    if not isinstance(value, list) or not value:
        report.violate("integrity", where, f"'tracks' must be a non-empty list of track ids, got {value!r}")
        return (CORE_TRACK,)
    out: list[str] = []
    for i, ref in enumerate(value):
        if not (isinstance(ref, str) and ref in TASK_TRACK_IDS):
            report.violate("integrity", where,
                           f"tracks[{i}] {ref!r} is not a track id (exactly 'core', 'fighter:<Melee fighter>' "
                           f"or 'component:<component>')")
        elif ref in out:
            report.violate("integrity", where, f"tracks[{i}] {ref!r} is repeated")
        elif ref != CORE_TRACK and ref not in tracks:
            report.violate("integrity", where, f"tracks[{i}] {ref!r} is not in ledger.tracks")
        else:
            out.append(ref)
    return tuple(out) or (CORE_TRACK,)


def _parse_tasks(ledger: dict, phases: dict[int, Phase], report: Report,
                 tracks: dict[str, dict[int, Phase]] | None = None) -> dict[str, Task]:
    tracks = tracks or {}
    tasks: dict[str, Task] = {}
    for tid, obj in _unique_ids(_objects(ledger, "tasks", report), "task", report, want_int=False):
        where = f"task {tid}"
        launches = obj.get("launches_game")
        if not isinstance(launches, bool):
            report.violate("integrity", where,
                           f"'launches_game' must be true or false (RULES.md 2), got {launches!r}")
            launches = None
        task = Task(
            id=tid,
            phase=obj.get("phase"),
            status=_status_field(obj, "status", TASK_STATUSES, where, report),
            implementer=_agent_field(obj, "implementer", where, report),
            verifier=_agent_field(obj, "verifier", where, report),
            attempts=_int_field(obj, "attempts", where, report),
            max_attempts=_int_field(obj, "max_attempts", where, report),
            report=obj.get("report"),
            last_test=_status_field(obj, "last_test", LAST_TEST_VALUES, where, report),
            evidence=_list_field(obj, "evidence", where, report),
            launches_game=launches,
            tracks=_task_tracks(obj, tracks, where, report),
        )
        _text_items(task.evidence, "evidence", where, report)
        if task.report is not None:
            problem = path_problem(task.report)
            if problem:
                report.violate("integrity", where, f"'report' {task.report!r} {problem}")
        if not _is_int(task.phase) or task.phase not in phases:
            report.violate("integrity", where, f"'phase' {task.phase!r} is not a phase in this ledger")
        elif task.phase not in TRACK_PHASE_IDS and task.tracks != (CORE_TRACK,):
            report.violate("integrity", where,
                           f"'phase' {task.phase!r} is core's (intake); a task in {list(task.tracks)} "
                           f"needs a phase in 1-10")
        tasks[tid] = task

    track_phases = [ph for track in tracks.values() for ph in track.values()]
    for ph in list(phases.values()) + track_phases:
        for ref in ph.required_tasks:
            if isinstance(ref, str) and ref not in tasks:
                report.violate("integrity", ph.where, f"required_tasks references unknown task {ref!r}")
    return tasks


def _parse_loops(ledger: dict, report: Report) -> list[Loop]:
    loops = []
    for lid, obj in _unique_ids(_objects(ledger, "loops", report), "loop", report, want_int=False):
        where = f"loop {lid}"
        loop = Loop(
            id=lid,
            state=_status_field(obj, "state", LOOP_STATES, where, report),
            iteration=_int_field(obj, "iteration", where, report),
            max_iterations=_int_field(obj, "max_iterations", where, report),
            no_progress=_int_field(obj, "no_progress", where, report),
            max_no_progress=_int_field(obj, "max_no_progress", where, report),
            success_evidence=_list_field(obj, "success_evidence", where, report),
        )
        _text_items(loop.success_evidence, "success_evidence", where, report)
        loops.append(loop)
    return loops


def _parse_blockers(ledger: dict, phases: dict[int, Phase], report: Report) -> list[Blocker]:
    blockers = []
    for bid, obj in _unique_ids(_objects(ledger, "blockers", report), "blocker", report, want_int=False):
        where = f"blocker {bid}"
        blocker = Blocker(id=bid, blocks=_list_field(obj, "blocks", where, report), needs=obj.get("needs"))
        for ref in blocker.blocks:
            if not _is_int(ref) or ref not in phases:
                report.violate("integrity", where, f"'blocks' references unknown phase {ref!r}")
        if not _visible(blocker.needs):
            report.violate("integrity", where, "'needs' must be a string saying who or what unblocks it")
        blockers.append(blocker)
    return blockers


# --------------------------------------------------------------------------
# Rules
# --------------------------------------------------------------------------

def _check_phase_rules(phases: dict[int, Phase], tasks: dict[str, Task], root: Path, report: Report,
                       deps: dict[int, Phase] | None = None, members: dict[str, Task] | None = None) -> None:
    """The phase rules over `phases`. Order prerequisites are looked up in `deps` (a track's own
    phases plus core's phase 0); open_tasks and test_failed read the tasks in `members` (those of the
    track); required_tasks may name any task."""
    deps = phases if deps is None else deps
    members = tasks if members is None else members
    for ph in sorted(phases.values(), key=lambda p: p.id):
        if ph.status is None:
            continue

        # start_order: in_progress, done (and failed) need the start prerequisites; blocked records them.
        if ph.status in START_GUARDED:
            for ref in ph.requires_done_to_start:
                dep = deps.get(ref) if _is_int(ref) else None
                if dep is None or dep.status != "done":
                    report.violate(
                        "start_order", ph.where,
                        f"status {ph.status} but start prerequisite phase {ref} is "
                        f"{dep.status if dep else 'missing'}; requires_done_to_start = {ph.requires_done_to_start}",
                    )

        if ph.status != "done":
            continue

        # finish_order: every earlier phase (RULES.md 2) plus whatever the list adds.
        needed = set(range(ph.id)) | {r for r in ph.requires_done_to_finish if _is_int(r)}
        for ref in sorted(needed):
            dep = deps.get(ref)
            if dep is None or dep.status != "done":
                report.violate(
                    "finish_order", ph.where,
                    f"done but phase {ref} is {dep.status if dep else 'missing'}; "
                    f"every earlier phase and requires_done_to_finish = {ph.requires_done_to_finish} must be done",
                )

        # deliverables: each one exists, and at least one could be checked here.
        if not ph.deliverables:
            report.violate("deliverables", ph.where, "done with no deliverable")
        else:
            found, failed = 0, False
            for i, item in enumerate(ph.deliverables):
                raw = item.get("path") if isinstance(item, dict) else None
                if path_problem(raw):
                    continue  # reported as integrity; it never counts as a deliverable
                state, detail = check_file(raw, root, f"{ph.where} deliverable", report)
                if state == FILE_OK:
                    found += 1
                elif state == FILE_BAD:
                    failed = True
                    report.violate("deliverables", ph.where, f"deliverables[{i}] path {raw!r} {detail}")
            if not found and not failed:
                report.violate("deliverables", ph.where,
                               "done but no deliverable is a file that exists and can be checked here")

        # evidence
        accepted = STRONG_EVIDENCE | ({"source-inspection"} if ph.id in SOURCE_INSPECTION_PHASES else set())
        levels = [item["level"] for item in ph.evidence if _valid_phase_evidence(item)]
        if not any(level in accepted for level in levels):
            report.violate(
                "evidence", ph.where,
                f"done without sufficient evidence: levels {levels or 'none'}; needs one of "
                f"{', '.join(sorted(accepted))} with a non-empty ref",
            )

        # required_tasks
        for ref in ph.required_tasks:
            task = tasks.get(ref) if isinstance(ref, str) else None
            if task is None:
                report.violate("required_tasks", ph.where, f"required task {ref!r} does not exist")
            elif task.status != "verified":
                report.violate("required_tasks", ph.where,
                               f"required task {ref} is {task.status or 'invalid'}, not verified")

        # open_tasks: no work of its own still open.
        for task in sorted(members.values(), key=lambda t: t.id):
            if task.phase == ph.id and task.status in OPEN_TASK_STATUSES:
                report.violate("open_tasks", ph.where, f"done while its task {task.id} is {task.status}")

        # test_failed: no done phase over a failing test of its own or required tasks.
        own = {t.id for t in members.values() if t.phase == ph.id} | \
              {r for r in ph.required_tasks if isinstance(r, str) and r in tasks}
        for tid in sorted(own):
            if tasks[tid].last_test == "fail":
                report.violate("test_failed", ph.where, f"done while task {tid} has last_test == fail")


def _check_verified_task(task: Task, root: Path, report: Report) -> None:
    where = task.where
    if task.verifier is None:
        report.violate("verification", where, "verified with no verifier")
    elif not task.verifier.valid:
        report.violate("verification", where, f"verifier {task.verifier.raw} {task.verifier.problem}")
    if task.implementer is None:
        report.violate("verification", where,
                       "verified with no implementer recorded; independence cannot be shown")
    elif not task.implementer.valid:
        report.violate("verification", where,
                       f"implementer {task.implementer.raw} {task.implementer.problem}")
    if (task.verifier is not None and task.implementer is not None
            and task.verifier.valid and task.implementer.valid
            and task.verifier.identity == task.implementer.identity):
        report.violate("verification", where,
                       f"verifier {task.verifier.raw!r} is the implementer {task.implementer.raw!r}")
    for role, agent in (("verifier", task.verifier), ("implementer", task.implementer)):
        if agent is not None and agent.alive:
            report.violate("verification", where, f"verified while its {role} {agent.raw!r} is still running")

    if task.report is None:
        report.violate("verification", where, "verified with no report")
    elif path_problem(task.report):
        report.violate("verification", where, f"report {task.report!r} {path_problem(task.report)}")
    else:
        state, detail = check_file(task.report, root, f"{where} report", report)
        if state != FILE_OK:
            report.violate("verification", where, f"report {task.report!r} {detail}")
    if not any(_visible(item) for item in task.evidence):
        report.violate("verification", where, "verified with no evidence")
    if task.last_test != "pass":
        report.violate("verification", where, f"verified but last_test is {task.last_test!r}, not 'pass'")


def _check_task_rules(tasks: dict[str, Task], phases: dict[int, Phase], blockers: list[Blocker],
                      root: Path, report: Report) -> None:
    has_tool_blocker = any(b.needs == "tool" for b in blockers)
    # Always core's phase 3, whatever the task's tracks: there is one lab (its backups and
    # harness) for the whole project, so no fighter or component track can open it on its own.
    lab = phases.get(LAB_PHASE)
    lab_done = lab is not None and lab.status == "done"
    backups = lab is not None and any(_is_backup_evidence(item) for item in lab.evidence)

    for task in tasks.values():
        where = task.where

        if task.status == "verified":
            _check_verified_task(task, root, report)

        # launches_game (RULES.md 2): nothing touches the real game without a safe lab.
        if task.launches_game is True and task.status in LAUNCH_ACTIVE_STATUSES and _is_int(task.phase):
            if task.phase in LAB_GATED_PHASES and not lab_done:
                report.violate("launches_game", where,
                               f"phase {task.phase} task launches the game while {task.status}, "
                               f"but phase {LAB_PHASE} (lab) is {lab.status if lab else 'missing'}, not done")
            elif task.phase not in LAB_GATED_PHASES and not backups:
                report.violate("launches_game", where,
                               f"launches the game while {task.status}, but phase {LAB_PHASE} has no real-run "
                               f"evidence of a backup (an item whose what or ref mentions 'backup')")

        # retries (rules.retries, RULES.md 3): attempts counts launches, at most 3.
        if task.max_attempts is not None and task.max_attempts != MAX_ATTEMPTS:
            report.violate("retries", where,
                           f"max_attempts is {task.max_attempts}; RULES.md 3 fixes it at {MAX_ATTEMPTS}")
        limit = min(task.max_attempts, MAX_ATTEMPTS) if task.max_attempts is not None else MAX_ATTEMPTS
        if task.attempts is not None and task.attempts > limit:
            report.violate("retries", where, f"{task.attempts} attempts exceed max_attempts {limit}")
        at_max = task.attempts is not None and task.attempts >= limit
        if not at_max:
            continue
        count = f"{task.attempts}/{limit} attempts"

        # launch_failed: at max it must become blocked, with a tool blocker on record.
        if task.status == "launch_failed":
            msg = f"still launch_failed at {count}; must become blocked"
            if not has_tool_blocker:
                msg += ", and no blocker with needs == 'tool' exists"
            report.violate("launch_failed", where, msg)
            continue  # the retries rule would report the same cause again
        if task.status in ("blocked", "failed") and task.implementer is None and not has_tool_blocker:
            # No agent ever existed, so every attempt was a launch attempt.
            report.violate("launch_failed", where,
                           f"{task.status} after {count} with no implementer (launch never succeeded) "
                           f"but no blocker with needs == 'tool' exists")

        # retries: running or reported on the last attempt is fine; waiting for another one is not.
        if task.status in WAITING_FOR_ATTEMPT:
            report.violate("retries", where,
                           f"{task.status} at {count}: it waits for an attempt it does not have; "
                           f"must be blocked or failed")


def _check_loop_rules(loops: list[Loop], report: Report) -> None:
    for loop in loops:
        if loop.max_no_progress is not None and loop.max_no_progress != MAX_NO_PROGRESS:
            report.violate("loops", loop.where,
                           f"max_no_progress is {loop.max_no_progress}; RULES.md 6 fixes it at {MAX_NO_PROGRESS}")
        limit = min(loop.max_no_progress, MAX_NO_PROGRESS) if loop.max_no_progress is not None else MAX_NO_PROGRESS
        if loop.state == "running":
            if loop.no_progress is not None and loop.no_progress >= limit:
                report.violate("loops", loop.where,
                               f"running with no_progress {loop.no_progress} >= {limit}; must be blocked or failed")
            if (loop.iteration is not None and loop.max_iterations is not None
                    and loop.iteration > loop.max_iterations):
                report.violate("loops", loop.where,
                               f"running at iteration {loop.iteration} > max_iterations "
                               f"{loop.max_iterations}; must be blocked or failed")
        elif loop.state == "success" and not any(_visible(item) for item in loop.success_evidence):
            report.violate("loops", loop.where, "success with empty success_evidence")


def _summarise(phases: dict[int, Phase], tasks: dict[str, Task], loops: list[Loop],
               tracks: dict[str, dict[int, Phase]] | None = None) -> list[str]:
    def fmt(counter: Counter) -> str:
        return ", ".join(f"{n} {s}" for s, n in sorted(counter.items(), key=lambda kv: str(kv[0]))) or "none"
    track_phases = [p for track in (tracks or {}).values() for p in track.values()]
    return [
        f"phases: {fmt(Counter(p.status or 'invalid' for p in phases.values()))}",
        f"tracks: {len(tracks or {})} besides core; their phases: "
        f"{fmt(Counter(p.status or 'invalid' for p in track_phases))}",
        f"tasks:  {fmt(Counter(t.status or 'invalid' for t in tasks.values()))}",
        f"loops:  {fmt(Counter(l.state or 'invalid' for l in loops))}",
    ]


def check_ledger(ledger: object, root: Path) -> Report:
    """Run every rule over a parsed ledger. Deliverable paths resolve against `root`."""
    report = Report()
    if not isinstance(ledger, dict):
        report.violate("integrity", "ledger", "top level must be a JSON object")
        return report
    phases = _parse_phases(ledger, report)
    tracks = _parse_tracks(ledger, report)
    tasks = _parse_tasks(ledger, phases, report, tracks)
    loops = _parse_loops(ledger, report)
    blockers = _parse_blockers(ledger, phases, report)

    _check_phase_rules(phases, tasks, root, report,
                       members={k: t for k, t in tasks.items() if CORE_TRACK in t.tracks})
    for tid in sorted(tracks):
        # Inside the track: its phases 1-10, after core's phase 0 (intake is done once).
        deps = dict(tracks[tid])
        if 0 in phases:
            deps[0] = phases[0]
        _check_phase_rules(tracks[tid], tasks, root, report, deps=deps,
                           members={k: t for k, t in tasks.items() if tid in t.tracks})
    _check_task_rules(tasks, phases, blockers, root, report)
    _check_loop_rules(loops, report)
    report.summary = _summarise(phases, tasks, loops, tracks)
    report.phases, report.tasks, report.tracks = phases, tasks, tracks
    return report


# --------------------------------------------------------------------------
# Shutdown gate
# --------------------------------------------------------------------------

@dataclass
class GateFailure:
    condition: str
    message: str

    def __str__(self) -> str:
        return f"GATE CLOSED [{self.condition}] {self.message}"


def _key_problem(obj: dict, allowed: frozenset, required: frozenset = frozenset()) -> str | None:
    """Unknown keys, keys that differ only in case, and missing required keys, or None."""
    problems = []
    unknown = sorted(str(k) for k in obj if k not in allowed)
    if unknown:
        problems.append(f"unknown keys {unknown} (allowed: {sorted(allowed)})")
    folded = Counter(str(k).casefold() for k in obj)
    clashes = sorted(k for k, n in folded.items() if n > 1)
    if clashes:
        problems.append(f"keys that differ only in case: {clashes}")
    missing = sorted(required - obj.keys())
    if missing:
        problems.append(f"missing keys {missing}")
    return "; ".join(problems) or None


def _inside(path: str, folder: str) -> bool:
    """`path` is `folder` or below it; both resolved and normcased. Different drives: False."""
    try:
        return os.path.commonpath([path, folder]) == folder
    except ValueError:
        return False


def _real_run_file_problem(ref: str, root: Path, ledger_path: Path | None) -> str | None:
    """Where an existing real-run file must be and what it must hold (whitelists, fail closed):
    after resolve() (links, junctions, 8.3 names, case) it lies strictly inside the mod root (R05),
    outside workflow/ and is not the ledger being checked (R06: the ledger cannot prove its own run),
    and its first REF_SCAN_BYTES bytes hold an ASCII letter or digit (R01, R02)."""
    path, _ = resolve_path(ref, root)
    try:
        real = os.path.normcase(str(path.resolve(strict=True)))
        base = os.path.normcase(str(root.resolve(strict=True)))
        workflow = os.path.normcase(str(root.joinpath("workflow").resolve()))
        ledger = os.path.normcase(str(ledger_path.resolve())) if ledger_path is not None else None
        with path.open("rb") as handle:
            head = handle.read(REF_SCAN_BYTES)
    except (OSError, ValueError, RuntimeError) as exc:
        return f"cannot be resolved or read ({exc.__class__.__name__})"
    if real == base or not _inside(real, base):
        return f"resolves to {real!r}, outside the mod root {base!r}"
    if _inside(real, workflow) or real == ledger:
        return "is in workflow/ or is the ledger itself, which cannot be the evidence of its own run"
    if not _ALNUM_BYTE.search(head):
        return (f"has no ASCII letter or digit in its first {REF_SCAN_BYTES} bytes "
                f"(only blanks, NUL or other bytes), so it shows no run")
    return None


def _real_run_ref_problem(ref: str, root: Path, ledger_path: Path | None = None) -> str | None:
    """A real-run ref names the file that shows the run: an existing, non-empty file in the mod
    root, outside workflow/, holding at least one ASCII letter or digit."""
    problem = path_problem(ref)
    if problem is None:
        state, problem = file_state(ref, root)
        if state == FILE_OK:
            problem = _real_run_file_problem(ref, root, ledger_path)
            if problem is None:
                return None
    return f"ref {ref!r} {problem}; a real-run ref is the path of the file that shows the run"


def _cell_problem(value: object, root: Path, *, real_run: bool, ledger_path: Path | None = None) -> str | None:
    """Why a status cell does not prove 'verified', or None when it does (whitelist only)."""
    if isinstance(value, str):
        if real_run:
            return (f"{value!r} is text, which cannot show the evidence level; record "
                    f'{{"status": "verified", "level": "real-run", "ref": PATH}} (RULES.md 7.1)')
        if value != VERIFIED_TEXT:
            return f"{value!r} is not exactly 'verified' (the gate reads no notes)"
        return None
    if not isinstance(value, dict):
        return f"{value!r} is neither 'verified' text nor a verification object"
    keys = _key_problem(value, CELL_KEYS, CELL_KEYS)
    if keys:
        return f"{keys}; a verification object has exactly {sorted(CELL_KEYS)}"
    if value["status"] != "verified":
        return f"status is {value['status']!r}, not 'verified'"
    level = value["level"]
    allowed = {REAL_RUN} if real_run else CELL_LEVELS
    if not isinstance(level, str) or level not in allowed:
        return f"level is {level!r}; needs {' or '.join(sorted(allowed))}"
    ref = value["ref"]
    if not _visible(ref):
        return f"ref {ref!r} has no letter or digit; name the run, trace or file that shows it"
    if level == REAL_RUN:
        return _real_run_ref_problem(ref, root, ledger_path)
    return None


def _gate_phases(phases: dict, fail) -> None:
    open_phases = [f"{pid} ({phases[pid].status or 'invalid'})" if pid in phases else f"{pid} (missing)"
                   for pid in GATE_PHASES if pid not in phases or phases[pid].status != "done"]
    if open_phases:
        fail("phases", f"phases 0-9 must all be done; not done: {', '.join(open_phases)}")


def _gate_fighters(goal: dict, root: Path, fail, ledger_path: Path | None = None) -> None:
    fighters = goal.get("fighters")
    if not isinstance(fighters, list):
        fail("fighters", "goal.fighters is missing or not a list")
        return
    if len(fighters) != len(MELEE_ROSTER):
        fail("fighters", f"goal.fighters has {len(fighters)} entries; needs exactly {len(MELEE_ROSTER)}")
    names = []
    for i, fighter in enumerate(fighters):
        if not isinstance(fighter, dict):
            fail("fighters", f"fighters[{i}] is not an object")
            continue
        name = fighter.get("name")
        if isinstance(name, str) and name in MELEE_ROSTER:
            names.append(name)
            label = name
        else:
            fail("fighters", f"fighters[{i}] name {name!r} is not a Melee fighter (exact spelling, RULES.md 1)")
            label = f"fighters[{i}]"
        problems = [f"{col}: missing" for col in FIGHTER_COLUMNS if col not in fighter]
        for col, value in fighter.items():
            if col in FIGHTER_META_KEYS:
                continue
            problem = _cell_problem(value, root, real_run=col in REAL_RUN_COLUMNS, ledger_path=ledger_path)
            if problem:
                problems.append(f"{col}: {problem}")
        if problems:
            fail("fighters", f"{label}: not verified: {'; '.join(problems)}")
    dupes = sorted(n for n, c in Counter(names).items() if c > 1)
    if dupes:
        fail("fighters", f"duplicate fighter names: {dupes}")
    missing = sorted(MELEE_ROSTER - set(names))
    if missing:
        fail("fighters", f"Melee fighters missing from goal.fighters: {missing}")


def _gate_evidence(evidence: object, label: str, condition: str, fail) -> None:
    if not isinstance(evidence, list) or not evidence:
        fail(condition, f"{label}evidence is empty")
    elif not all(_visible(item) for item in evidence):
        fail(condition, f"{label}every evidence item must be a string with a letter or digit, got {evidence!r}")


def _gate_components(goal: dict, root: Path, fail, ledger_path: Path | None = None) -> None:
    components = goal.get("components")
    if not isinstance(components, list):
        fail("components", "goal.components is missing or not a list")
        return
    named = [c for c in components if isinstance(c, dict)]
    if len(named) != len(components):
        fail("components", "every goal.components entry must be an object")
    counts = Counter(c.get("name") if isinstance(c.get("name"), str) else repr(c.get("name")) for c in named)
    for expected in GOAL_COMPONENTS:
        if counts[expected] == 0:
            fail("components", f"component {expected!r} is missing")
        elif counts[expected] > 1:
            fail("components", f"component {expected!r} appears {counts[expected]} times")
    extra = sorted(n for n in counts if n not in GOAL_COMPONENTS)
    if extra:
        fail("components", f"unexpected components {extra}; exactly {list(GOAL_COMPONENTS)} are allowed")
    for comp in named:
        name = comp.get("name")
        if name not in GOAL_COMPONENTS:
            continue
        keys = _key_problem(comp, COMPONENT_KEYS)
        if keys:
            fail("components", f"{name}: {keys}")
        if comp.get("verified") is not True:
            fail("components", f"{name}: verified is {comp.get('verified')!r}, not true")
        problem = _cell_problem(comp.get("status"), root, real_run=True, ledger_path=ledger_path)
        if problem:
            fail("components", f"{name}: status {problem}")
        _gate_evidence(comp.get("evidence"), f"{name}: ", "components", fail)


def _task_dicts(ledger: dict) -> list:
    tasks = ledger.get("tasks")
    return tasks if isinstance(tasks, list) else []


def _gate_final_verification(goal: dict, ledger: dict, root: Path, fail) -> None:
    final = goal.get("final_verification")
    if not isinstance(final, dict):
        fail("final_verification", f"goal.final_verification is missing (got {final!r})")
        return
    keys = _key_problem(final, FINAL_KEYS, FINAL_KEYS)
    if keys:
        fail("final_verification", keys)
    if final.get("verdict") != FINAL_VERDICT:
        fail("final_verification", f"verdict is {final.get('verdict')!r}, not {FINAL_VERDICT!r}")
    raw = final.get("verifier")
    ident = _gate_identity(raw)
    if raw is None:
        fail("final_verification", "no verifier")
    elif ident is None:
        fail("final_verification",
             f"verifier {raw!r} is not exactly 'agent:<id>' (<id> = {_AGENT_ID}, no note; RULES.md 7.2)")
    elif (key := _gate_key(ident)) is None:
        # Fail closed: an identity check that cannot compute its key closes the gate, never skips.
        fail("final_verification", f"cannot compute the identity key of verifier {raw!r}; "
                                   f"the identity checks cannot run")
    else:
        # The coordinator under any name the gate can see: every id whose key starts with
        # 'orchestrator' (orchestrator, orchestrator-2, agent-orchestrator...), and the session that
        # owns the loop in workflow/ORCHESTRATOR.json (A08, A09).
        if key.startswith(COORDINATOR):
            fail("final_verification", f"verifier {raw!r} is the coordinator, not an independent agent")
        # The owner file of the checked root and that of the mod this tool belongs to (a copy of the
        # ledger checked elsewhere is still this project's): either one names the coordinator.
        for base in dict.fromkeys((root.resolve(), MOD_ROOT)):
            owner, why = _owner_key(base)
            if why is not None:
                fail("final_verification", f"cannot tell whether verifier {raw!r} is the coordinator: {why}")
            elif owner is not None and key == owner:
                fail("final_verification", f"verifier {raw!r} is the coordinator: the session that owns the "
                                           f"loop in {base.joinpath(*ORCHESTRATOR_FILE)}")
        # RULES.md 7.2: the final verifier must not have implemented anything, in any task status.
        implemented, maybe, unknown = [], [], []
        for i, t in enumerate(_task_dicts(ledger)):
            if not isinstance(t, dict):
                unknown.append(f"tasks[{i}]")
                continue
            value = t.get("implementer")
            if value is None:
                continue
            other = _gate_identity(value)
            other_key = _gate_key(other)
            if other is None or other_key is None:
                unknown.append(str(t.get("id")))
            elif other == ident:
                implemented.append(str(t.get("id")))
            elif other_key == key:
                maybe.append(str(t.get("id")))
        if implemented:
            fail("final_verification", f"verifier {raw!r} implemented {sorted(implemented)}")
        if maybe:
            fail("final_verification",
                 f"verifier {raw!r} may be the implementer of {sorted(maybe)}: the ids match once case, "
                 f"punctuation and leading 'agent' are dropped")
        if unknown:
            fail("final_verification",
                 f"cannot rule out that the verifier implemented {sorted(unknown)}: "
                 f"their implementer is not exactly 'agent:<id>'")
    _gate_evidence(final.get("evidence"), "", "final_verification", fail)


def _gate_tasks(ledger: dict, fail) -> None:
    """RULES.md 7.4: no work in flight, and every agent field in the one exact form."""
    tasks = ledger.get("tasks")
    if not isinstance(tasks, list):
        fail("running_tasks", "ledger.tasks is not a list; cannot tell whether an agent is running")
        return
    busy, agents = [], []
    for i, t in enumerate(tasks):
        if not isinstance(t, dict):
            busy.append(f"tasks[{i}] (not an object)")
            continue
        label = str(t.get("id"))
        status = t.get("status")
        if not (isinstance(status, str) and status in TASK_STATUSES):
            busy.append(f"{label} (status {status!r} unknown)")
        elif status in IN_FLIGHT_STATUSES:
            busy.append(f"{label} ({status})")
        values = {role: t.get(role) for role in ("implementer", "verifier")}
        for role, value in values.items():
            if value is None:
                if status == "verified":
                    agents.append(f"{label}: verified with no {role}")
            elif _gate_identity(value) is None:
                agents.append(f"{label}: {role} {value!r} is not exactly 'agent:<id>' (no note)")
        impl, ver = values["implementer"], values["verifier"]
        if status == "verified" and _gate_identity(impl) is not None and _gate_identity(ver) is not None:
            impl_key, ver_key = _gate_key(_gate_identity(impl)), _gate_key(_gate_identity(ver))
            if impl_key is None or ver_key is None:  # fail closed: never skip the check
                agents.append(f"{label}: cannot compute the identity keys of {impl!r} and {ver!r}")
            elif impl_key == ver_key:
                agents.append(f"{label}: verifier {ver!r} may be its implementer {impl!r}")
    if busy:
        fail("running_tasks", f"agents may still be running or work is in flight: {'; '.join(busy)}")
    if agents:
        fail("agents", f"agent fields not in the one accepted form: {'; '.join(agents)}")


def _gate_queue(ledger: dict, fail) -> None:
    """RULES.md 7.4 (S01): the queue is read only as far as the gate can certify it. Absent, or a
    list whose every item is exactly the id of a task in ledger.tasks (that task's status is what
    running_tasks checks). Anything else, e.g. 'verify T-x (running)' or 'T-x attempt 2', may be
    work in flight that the gate cannot read, so it keeps the gate closed."""
    if "queue" not in ledger:
        return
    queue = ledger["queue"]
    if not isinstance(queue, list):
        fail("queue", f"ledger.queue is {type(queue).__name__}, not a list of task ids")
        return
    task_ids = {t.get("id") for t in _task_dicts(ledger) if isinstance(t, dict) and isinstance(t.get("id"), str)}
    unread = [item for item in queue if not (isinstance(item, str) and item in task_ids)]
    if unread:
        fail("queue", f"queue items that are not exactly the id of a task in ledger.tasks: {unread!r}; "
                      f"an item such as 'verify T-x (running)' may be work in flight, and the gate reads no notes")


def _gate_tracks(ledger: dict, fail) -> None:
    """RULES.md 2 and 7 (docs/LEDGER_TRACKS.md): every phase 1-10 of the 32 fighter and component
    tracks is done, read from the raw ledger in the exact forms only. A missing, extra or duplicated
    track, a missing, repeated or extra phase, an unknown key, or a task naming a track that is not
    an exact track id keeps the gate closed."""
    raw = ledger.get("tracks")
    if not isinstance(raw, list):
        fail("tracks", f"ledger.tracks is {'missing' if 'tracks' not in ledger else type(raw).__name__}; "
                       f"the gate needs the {len(TRACK_IDS)} fighter and component tracks with phases 1-10 done")
    else:
        ids = Counter(t["id"] if isinstance(t, dict) and isinstance(t.get("id"), str) else repr(t) for t in raw)
        for tid in sorted(TRACK_IDS):
            if ids[tid] != 1:
                fail("tracks", f"track {tid!r} is missing" if ids[tid] == 0 else f"track {tid!r} appears {ids[tid]} times")
        extra = sorted(k for k in ids if k not in TRACK_IDS)
        if extra:
            fail("tracks", f"unexpected tracks {extra}; exactly the {len(TRACK_IDS)} fighter and component ids")
        for t in raw:
            if not isinstance(t, dict) or t.get("id") not in TRACK_IDS:
                continue
            tid = t["id"]
            keys = _key_problem(t, TRACK_KEYS, TRACK_KEYS)
            if keys:
                fail("tracks", f"{tid}: {keys}")
            phases = t.get("phases")
            if not isinstance(phases, list):
                fail("tracks", f"{tid}: phases is not a list")
                continue
            pids = Counter(p["id"] if isinstance(p, dict) and _is_int(p.get("id")) else repr(p) for p in phases)
            wrong = sorted(str(p) for p in TRACK_PHASE_IDS if pids[p] != 1) + \
                sorted(str(p) for p in pids if p not in TRACK_PHASE_IDS)
            if wrong:
                fail("tracks", f"{tid}: phases must be 1-10 once each; wrong: {', '.join(wrong)}")
            not_done = []
            for p in phases:
                if not isinstance(p, dict):
                    continue
                keys = _key_problem(p, TRACK_PHASE_KEYS, TRACK_PHASE_REQUIRED)
                if keys:
                    fail("tracks", f"{tid} phase {p.get('id')!r}: {keys}")
                if p.get("status") != "done":
                    not_done.append(f"{p.get('id')!r} ({p.get('status')!r})")
            if not_done:
                fail("tracks", f"{tid}: phases not done: {', '.join(not_done)}")
    bad = []
    for t in _task_dicts(ledger):
        if not isinstance(t, dict) or "tracks" not in t:
            continue
        value = t["tracks"]
        if not (isinstance(value, list) and value and len(set(map(repr, value))) == len(value)
                and all(isinstance(v, str) and v in TASK_TRACK_IDS for v in value)):
            bad.append(f"{t.get('id')}: {value!r}")
    if bad:
        fail("tracks", f"task tracks that are not a non-empty list of exact track ids, each once: {'; '.join(bad)}")


def check_shutdown_gate(ledger: object, report: Report, root: Path,
                        ledger_path: Path | None = None) -> list[GateFailure]:
    """Every condition of RULES.md section 7 that this tool can check. Empty list = gate open."""
    failures: list[GateFailure] = []

    def fail(condition: str, message: str) -> None:
        failures.append(GateFailure(condition, message))

    if report.violations:
        fail("rules", f"the ledger has {len(report.violations)} rule violation(s), listed above")
    if report.uncheckable:
        fail("paths", f"{len(report.uncheckable)} path(s) cannot be checked here (listed above); "
                      f"the gate accepts only paths it can open")
    if not isinstance(ledger, dict):
        fail("goal", "ledger is not a JSON object")
        return failures
    keys = _key_problem(ledger, LEDGER_KEYS)
    if keys:
        fail("ledger_keys", f"top level: {keys}; a section the gate does not read could hold work in flight")
    _gate_phases(report.phases, fail)
    _gate_tracks(ledger, fail)
    goal = ledger.get("goal")
    if not isinstance(goal, dict):
        fail("goal", "ledger has no 'goal' object")
        goal = {}
    else:
        keys = _key_problem(goal, GOAL_KEYS)
        if keys:
            fail("goal", f"goal: {keys}")
    _gate_fighters(goal, root, fail, ledger_path)
    _gate_components(goal, root, fail, ledger_path)
    _gate_final_verification(goal, ledger, root, fail)
    _gate_tasks(ledger, fail)
    _gate_queue(ledger, fail)
    return failures


# --------------------------------------------------------------------------
# Reading
# --------------------------------------------------------------------------

class LedgerFormatError(ValueError):
    """JSON that a plain parser would accept but that cannot be trusted."""


def _no_duplicate_keys(pairs: list[tuple[str, object]]) -> dict:
    obj: dict = {}
    for key, value in pairs:
        if key in obj:
            raise LedgerFormatError(f"duplicate key {key!r} in one object (a parser would keep only the last)")
        obj[key] = value
    return obj


def _reject_constant(name: str) -> object:
    raise LedgerFormatError(f"{name} is not valid JSON")


def load_ledger(path: Path) -> object:
    text = path.read_bytes().decode("utf-8")  # strict; a BOM stays in and json rejects it
    return json.loads(text, object_pairs_hook=_no_duplicate_keys, parse_constant=_reject_constant)


# --------------------------------------------------------------------------
# CLI
# --------------------------------------------------------------------------

def default_root_for(ledger_path: Path) -> Path:
    """<root>/workflow/ledger.json -> <root>; any other location -> the ledger's folder."""
    parent = ledger_path.resolve().parent
    return parent.parent if parent.name == "workflow" else parent


def _main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description="Validate the workflow ledger against its rules.",
                                     allow_abbrev=False)
    parser.add_argument("ledger", nargs="?", default=str(DEFAULT_LEDGER),
                        help="ledger path (default: workflow/ledger.json under the mod root)")
    parser.add_argument("--root", default=None,
                        help="mod root that relative paths resolve against "
                             "(default: the folder that contains workflow/)")
    parser.add_argument("--shutdown-gate", action="store_true",
                        help="exit 0 only if the PC may be shut down (workflow/RULES.md section 7)")
    args = parser.parse_args(argv)

    ledger_path = Path(args.ledger)
    root = Path(args.root).resolve() if args.root else default_root_for(ledger_path)
    print(f"ledger:   {ledger_path.resolve()}")
    print(f"mod root: {root}")
    unreadable = 1 if args.shutdown_gate else 2  # the gate never opens on an unreadable ledger
    try:
        ledger = load_ledger(ledger_path)
    except OSError as exc:
        print(f"ERROR: cannot read ledger: {exc}")
        return unreadable
    except (ValueError, RecursionError) as exc:  # JSON, UTF-8, duplicate keys, NaN
        print(f"ERROR: ledger is not valid JSON: {exc}")
        return unreadable

    report = check_ledger(ledger, root)
    for line in report.summary:
        print(line)
    for item in report.uncheckable:
        print(item)
    for violation in report.violations:
        print(violation)
    status = "OK" if report.ok else "FAIL"
    print(f"RESULT: {status}, {len(report.violations)} violation(s), "
          f"{len(report.uncheckable)} path(s) not checkable")

    if not args.shutdown_gate:
        return 0 if report.ok else 1

    failures = check_shutdown_gate(ledger, report, root, ledger_path)
    for failure in failures:
        print(failure)
    if failures:
        print(f"SHUTDOWN GATE: CLOSED, {len(failures)} condition(s) failing; do NOT shut down")
        return 1
    print("SHUTDOWN GATE: OPEN (RULES.md 7.5 and 7.6 are not checked here)")
    return 0


def main(argv: list[str] | None = None) -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(errors="backslashreplace")
    argv = sys.argv[1:] if argv is None else list(argv)
    try:
        return _main(argv)
    except Exception:  # a crash must never read as success, least of all as an open gate
        traceback.print_exc()
        print("ERROR: internal error while checking the ledger")
        return 1 if "--shutdown-gate" in argv else 2


if __name__ == "__main__":
    sys.exit(main())
