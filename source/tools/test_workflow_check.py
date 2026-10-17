#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Tests for tools/workflow_check.py.

Each test writes a small ledger into a temporary mod root and runs the
validator as a separate process, so what is asserted is the real exit status
(gotcha: a check that only prints is not a check). Rejection tests also assert
the exact set of rules reported (or, for the shutdown gate, that the expected
conditions are among those reported), so a mutation is known to break the
rule it targets.

VerifierAttacks rebuilds every ledger of docs/VERIFY_workflow_validator.md
(ids C1-C2, G01-G36, N01-N31) and of docs/VERIFY_workflow_validator_v2.md
(K0, V01-V42) on today's fixtures, one test per ledger, with the exit status
it must give. GateWhitelists pins each whitelist of the gate with a case
just outside it, so a loosened whitelist fails a test. RealLedger runs C3 and
C4 (rules pass, gate closed while phases 0-9 are open) on a copy of
workflow/ledger.json when the tools sit next to it.
GateV4 pins the fixes of docs/VALIDATOR_v4.md (A05, H1, H2, R01, R02, R05,
R06, S01, A08, A09) and that identity checks fail closed.
GateV4b pins attempt 2 of docs/VALIDATOR_v4.md: O10 (a key repeated in
workflow/ORCHESTRATOR.json) and the surviving mutants X01, X02 and X08 of
docs/VERIFY_workflow_validator_v4.md, and the six components of the
deliverable (RULES.md 1 with the user's extension of 2026-10-09).
Tracks and GateTracks pin docs/LEDGER_TRACKS.md: phases 1-10 per fighter and
per component, the order rules inside each track, multi-track tasks, exact
track ids, the lab judged against core, and the gate's tracks condition.

Run: python -m unittest tools/test_workflow_check.py -v
  or python tools/test_workflow_check.py -v
"""
from __future__ import annotations

import copy
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

CHECKER = Path(__file__).resolve().parent / "workflow_check.py"
VIOLATION_RE = re.compile(r"^VIOLATION \[(\w+)\]", re.MULTILINE)
GATE_RE = re.compile(r"^GATE CLOSED \[(\w+)\]", re.MULTILINE)

PHASE_NAMES = [
    "intake", "recon", "route", "lab", "source-of-truth", "vertical-slice",
    "assets", "verify-in-real-game", "record", "package", "field-note",
]

MELEE_FIGHTERS = [
    "Dr. Mario", "Mario", "Luigi", "Bowser", "Peach", "Yoshi", "Donkey Kong",
    "Captain Falcon", "Ganondorf", "Falco", "Fox", "Ness", "Ice Climbers", "Kirby",
    "Samus", "Zelda", "Sheik", "Link", "Young Link", "Pichu", "Pikachu", "Jigglypuff",
    "Mewtwo", "Mr. Game & Watch", "Marth", "Roy",
]


def slug(name: str) -> str:
    return re.sub(r"[^a-z0-9]+", "-", name.lower()).strip("-")


# Real-run refs of the complete ledger: one trace and one play log per fighter, plus the components.
TRACE_REFS = {name: f"traces/{slug(name)}.log" for name in MELEE_FIGHTERS}
RUN_REFS = {name: f"runs/{slug(name)}.log" for name in MELEE_FIGHTERS}
HUD_REF, PAD_REF = "screenshots/hud_diff.png", "traces/pad.log"
# The components of the user's extension (RULES.md 1, 2026-10-09), one real-run file each.
NEW_COMPONENT_REFS = {"sounds": "traces/sounds.log", "local_multiplayer": "runs/local_multiplayer.log",
                      "camera": "traces/camera.log", "blast_zones": "runs/blast_zones.log"}

# Files that the valid ledger's deliverables and reports, and the complete ledger's refs, point at.
FILES = (["MODLOG.md", "docs/recon.md", "docs/route.md", "docs/report.md", "docs/lab.md", HUD_REF, PAD_REF]
         + list(TRACE_REFS.values()) + list(RUN_REFS.values()) + list(NEW_COMPONENT_REFS.values()))


def _phase(pid: int, status: str = "pending") -> dict:
    return {
        "id": pid, "name": PHASE_NAMES[pid], "status": status,
        "requires_done_to_start": [], "requires_done_to_finish": [pid - 1] if pid else [],
        "required_tasks": [], "deliverables": [], "evidence": [],
    }


def _task(tid: str, phase: int, status: str, **extra) -> dict:
    task = {
        "id": tid, "phase": phase, "status": status,
        "implementer": None, "verifier": None,
        "attempts": 0, "max_attempts": 3,
        "report": None, "last_test": "not_run", "evidence": [],
        "launches_game": False,
    }
    task.update(extra)
    return task


def _loop(lid: str, state: str = "running", **extra) -> dict:
    loop = {
        "id": lid, "iteration": 1, "max_iterations": 10,
        "no_progress": 0, "max_no_progress": 3,
        "state": state, "success_evidence": [],
    }
    loop.update(extra)
    return loop


def valid_ledger() -> dict:
    """A ledger that obeys every rule while exercising the edge cases:
    phases 0-2 done, 3 in progress, 7 blocked with an unmet start prerequisite,
    a verified task with independent verifier, a task blocked after launch
    failures with a tool blocker, a launch_failed task below max_attempts,
    a loop exactly at its iteration limit and a successful loop with evidence.
    """
    phases = [_phase(i) for i in range(11)]

    phases[0].update(status="done",
                     deliverables=[{"path": "MODLOG.md", "what": "intake"}],
                     evidence=[{"level": "source-inspection", "ref": "MODLOG.md:1"}])
    phases[1].update(status="done",
                     deliverables=[{"path": "docs/recon.md", "what": "recon"}],
                     evidence=[{"level": "real-run", "ref": "um scan"}])
    phases[2].update(status="done", required_tasks=["T-done"],
                     deliverables=[{"path": "docs/route.md", "what": "route"}],
                     evidence=[{"level": "synthetic-test", "ref": "probe.log"}])
    phases[3].update(status="in_progress",
                     deliverables=[{"path": "docs/not-written-yet.md", "what": "lab"}])
    phases[7].update(status="blocked", requires_done_to_start=[3])
    phases[8].update(requires_done_to_start=[3, 7])

    tasks = [
        _task("T-done", 2, "verified", implementer="agent:route", verifier="agent:checker",
              attempts=1, report="docs/report.md", last_test="pass", evidence=["re-ran probe: 34 OK"]),
        _task("T-run", 3, "running", implementer="agent:lab", attempts=1),
        _task("T-blocked", 3, "blocked", attempts=3),
        _task("T-lf", 4, "launch_failed", attempts=1),
    ]
    loops = [
        _loop("L-main", iteration=1, max_iterations=72),
        _loop("L-limit", iteration=10, max_iterations=10, no_progress=2, max_no_progress=3),
        _loop("L-ok", state="success", success_evidence=["every phase done"]),
    ]
    blockers = [
        {"id": "B-tool", "blocks": [], "needs": "tool", "what": "Agent tool fails to launch"},
        {"id": "B-user", "blocks": [9], "needs": "user", "what": "publishing approval"},
    ]
    return {"schema": 1, "project": "Test", "rules": {}, "iteration": 1,
            "phases": phases, "tasks": tasks, "loops": loops, "blockers": blockers,
            # Sections the rules do not cover must be accepted as they are.
            "ticks": [{"n": 1, "when": "2026-10-09", "contrast_with_original": ["x"], "progress": "x"}],
            "schedulers": {"cron": "every 20 min", "monitor": "watchdog"}}


FIGHTER_COLUMNS =["kb_search", "data_extracted", "engine_fighter_create",
                   "sprites", "trace_vs_original", "playable_real_run"]
TEXT_COLUMNS = ["kb_search", "data_extracted", "engine_fighter_create", "sprites"]
REAL_RUN_COLUMNS = ["trace_vs_original", "playable_real_run"]


def real_run(ref: str) -> dict:
    return {"status": "verified", "level": "real-run", "ref": ref}


def task(ledger: dict, tid: str) -> dict:
    return next(t for t in ledger["tasks"] if t["id"] == tid)


def loop(ledger: dict, lid: str) -> dict:
    return next(l for l in ledger["loops"] if l["id"] == lid)


def mark_done(ledger: dict, pid: int, level: str = "real-run") -> None:
    ledger["phases"][pid].update(status="done",
                                 deliverables=[{"path": "docs/lab.md", "what": "x"}],
                                 evidence=[{"level": level, "ref": "x"}])


def drop_tasks(ledger: dict, *ids: str) -> None:
    ledger["tasks"] = [t for t in ledger["tasks"] if t["id"] not in ids]


def complete_ledger() -> dict:
    """A valid ledger in which the shutdown gate is open: phases 0-9 done (10 in
    progress), the lab task launched the game after backups, 26 verified
    fighters with real-run trace and playable columns whose refs are files,
    the six components (HUD, controls, sounds, local_multiplayer, camera,
    blast_zones) verified by a real run, a final VERIFICADO verdict from an
    agent that implemented nothing, no task in flight, and the 32 tracks
    (docs/LEDGER_TRACKS.md) with phases 1-10 done. Every value is in
    the one form the gate accepts: bare 'verified', 'agent:<id>' with no note."""
    ledger = valid_ledger()
    for pid in range(3, 10):
        mark_done(ledger, pid)
    ledger["phases"][3]["evidence"].append(
        {"level": "real-run", "what": "user saves backed up", "ref": "um backup list: terraria-saves"})
    ledger["phases"][10]["status"] = "in_progress"
    task(ledger, "T-run").update(status="verified", verifier="agent:verify-lab", report="docs/lab.md",
                                 last_test="pass", evidence=["re-ran the lab harness: 116/116 beats"],
                                 launches_game=True)
    task(ledger, "T-lf").update(status="blocked", attempts=3)  # never launched; B-tool covers it
    fighters = []
    for name in MELEE_FIGHTERS:
        fighter = {"name": name, "files": "Pl??"}
        fighter.update({col: "verified" for col in TEXT_COLUMNS})
        fighter.update(trace_vs_original=real_run(TRACE_REFS[name]), playable_real_run=real_run(RUN_REFS[name]))
        fighters.append(fighter)
    # A text column may also be a verification object, at any accepted level.
    fighters[1]["kb_search"] = {"status": "verified", "level": "source-inspection", "ref": "um kb search mario"}
    fighters[2]["sprites"] = real_run(RUN_REFS["Luigi"])
    ledger["goal"] = {
        "deliverable": "Melee 1:1 in Terraria",
        "fighters": fighters,
        "components": [
            {"name": "HUD", "scope": "x", "source_of_truth": "x",
             "status": real_run(HUD_REF),
             "verified": True, "evidence": ["real run screenshot diff"]},
            {"name": "controls", "scope": "x", "source_of_truth": "x",
             "status": real_run(PAD_REF),
             "verified": True, "evidence": ["frame-by-frame input trace matches"]},
        ] + [
            {"name": name, "scope": "x", "source_of_truth": "x", "status": real_run(ref),
             "verified": True, "evidence": [f"real run: {name} as in Melee"]}
            for name, ref in NEW_COMPONENT_REFS.items()
        ],
        "final_verification": {"verdict": "VERIFICADO", "verifier": "agent:final-verifier",
                               "evidence": ["26/26 traces within tolerance"]},
        "shutdown_gate": {"state": "closed"},
    }
    with_tracks(ledger, done=True)
    return ledger


def fighter(ledger: dict, name: str) -> dict:
    return next(f for f in ledger["goal"]["fighters"] if f["name"] == name)


def component(ledger: dict, name: str) -> dict:
    return next(c for c in ledger["goal"]["components"] if c["name"] == name)


def final(ledger: dict) -> dict:
    return ledger["goal"]["final_verification"]


# Tracks (docs/LEDGER_TRACKS.md): one per fighter and per component, besides core (ledger.phases).
COMPONENT_NAMES = ["HUD", "controls", "sounds", "local_multiplayer", "camera", "blast_zones"]
TRACK_IDS = [f"fighter:{name}" for name in MELEE_FIGHTERS] + [f"component:{name}" for name in COMPONENT_NAMES]


def _track(tid: str, status: str = "pending") -> dict:
    return {"id": tid, "phases": [{"id": pid, "status": status} for pid in range(1, 11)]}


def track(ledger: dict, tid: str) -> dict:
    return next(t for t in ledger["tracks"] if t["id"] == tid)


def track_phase(ledger: dict, tid: str, pid: int) -> dict:
    return next(p for p in track(ledger, tid)["phases"] if p["id"] == pid)


def mark_track_done(ledger: dict, tid: str, pid: int, level: str = "real-run") -> None:
    track_phase(ledger, tid, pid).update(status="done", deliverables=[{"path": "docs/lab.md", "what": "x"}],
                                         evidence=[{"level": level, "ref": "x"}])


def with_tracks(ledger: dict, done: bool = False) -> dict:
    """Adds the 32 tracks: every phase pending, or every phase done with a deliverable and real-run evidence."""
    ledger["tracks"] = [_track(tid) for tid in TRACK_IDS]
    if done:
        for tid in TRACK_IDS:
            for pid in range(1, 11):
                mark_track_done(ledger, tid, pid)
    return ledger


class LedgerTestCase(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        for rel in FILES:
            path = self.root / rel
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text("x", encoding="utf-8")
        (self.root / "workflow").mkdir()
        self.ledger_path = self.root / "workflow" / "ledger.json"
        self.ledger = valid_ledger()

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def run_checker(self, ledger: object | None = None, *extra_args: str,
                    raw_text: str | None = None, raw_bytes: bytes | None = None) -> tuple[int, str]:
        if raw_bytes is not None:
            self.ledger_path.write_bytes(raw_bytes)
        elif raw_text is not None:
            self.ledger_path.write_text(raw_text, encoding="utf-8")
        else:
            data = self.ledger if ledger is None else ledger
            self.ledger_path.write_text(json.dumps(data, indent=1), encoding="utf-8")
        env = dict(os.environ, PYTHONIOENCODING="utf-8")
        proc = subprocess.run(
            [sys.executable, "-B", str(CHECKER), str(self.ledger_path), *extra_args],
            capture_output=True, text=True, encoding="utf-8", env=env, timeout=60,
        )
        return proc.returncode, proc.stdout + proc.stderr

    def assertRejected(self, expected_rules: set[str], ledger: dict | None = None) -> str:
        code, out = self.run_checker(ledger)
        self.assertEqual(code, 1, f"expected exit 1 (rejected), got {code}\n{out}")
        self.assertEqual(set(VIOLATION_RE.findall(out)), expected_rules, out)
        self.assertIn("RESULT: FAIL", out)
        return out

    def assertAccepted(self, ledger: dict | None = None) -> str:
        code, out = self.run_checker(ledger)
        self.assertEqual(code, 0, f"expected exit 0 (accepted), got {code}\n{out}")
        self.assertEqual(VIOLATION_RE.findall(out), [], out)
        self.assertIn("RESULT: OK, 0 violation(s)", out)
        return out

    def assertUnreadable(self, code: int, out: str, expected_code: int = 2) -> None:
        self.assertEqual(code, expected_code, out)
        self.assertIn("ERROR:", out)
        self.assertNotIn("SHUTDOWN GATE: OPEN", out)


# ==========================================================================
# Normal rules
# ==========================================================================

class AcceptsValidLedgers(LedgerTestCase):
    def test_valid_ledger_is_accepted(self):
        self.assertAccepted()

    def test_paths_under_home_or_wsl_are_reported_not_failed(self):
        self.ledger["phases"][0]["deliverables"] += [
            {"path": "~/melee-pc/probe/out/paso2.log", "what": "wsl home"},
            {"path": "/home/user/melee-pc/x", "what": "wsl absolute"} if os.name == "nt"
            else {"path": "~/other", "what": "wsl home"},
            {"path": "\\\\" + "wsl$" + "\\Ubuntu\\home\\user\\x.log", "what": "wsl unc"},
        ]
        out = self.assertAccepted()
        self.assertEqual(out.count("NOT CHECKABLE"), 3, out)
        self.assertIn("3 path(s) not checkable", out)

    @unittest.skipUnless(os.name == "nt", "Windows drive paths are only checkable on Windows")
    def test_absolute_windows_path_is_checked(self):
        absolute = (self.root / "docs" / "route.md").resolve().as_posix()  # C:/.../docs/route.md
        self.assertRegex(absolute, r"^[A-Za-z]:/")
        self.ledger["phases"][2]["deliverables"] = [{"path": absolute, "what": "abs"}]
        self.assertAccepted()
        self.ledger["phases"][2]["deliverables"] = [{"path": absolute + ".missing", "what": "abs"}]
        self.assertRejected({"deliverables"})

    def test_explicit_root_option(self):
        elsewhere = self.root / "elsewhere.json"
        elsewhere.write_text(json.dumps(self.ledger), encoding="utf-8")
        env = dict(os.environ, PYTHONIOENCODING="utf-8")
        cmd = [sys.executable, "-B", str(CHECKER), str(elsewhere)]
        proc = subprocess.run(cmd + ["--root", str(self.root)], capture_output=True, text=True, env=env)
        self.assertEqual(proc.returncode, 0, proc.stdout)
        # A wrong root makes the relative deliverables resolve elsewhere, so they are missing.
        proc = subprocess.run(cmd + ["--root", str(self.root / "docs")], capture_output=True, text=True, env=env)
        self.assertEqual(proc.returncode, 1, proc.stdout)

    def test_running_or_reported_on_the_last_attempt_is_valid(self):
        task(self.ledger, "T-run")["attempts"] = 3  # rules.retries: the last attempt may run
        self.assertAccepted()
        task(self.ledger, "T-run")["status"] = "reported"
        self.assertAccepted()

    def test_blocked_phase_records_unmet_start_prerequisites(self):
        self.ledger["phases"][8]["status"] = "blocked"  # needs 3 and 7, neither done
        self.assertAccepted()

    def test_verifier_note_does_not_change_identity(self):
        task(self.ledger, "T-done")["verifier"] = "agent:checker (re-ran the probe; 34 OK)"
        self.assertAccepted()

    def test_lab_task_may_launch_the_game_once_backups_exist(self):
        self.ledger["phases"][3]["evidence"] = [
            {"level": "real-run", "what": "saves backed up", "ref": "um backup list"}]
        task(self.ledger, "T-run")["launches_game"] = True
        self.assertAccepted()

    def test_later_phase_task_may_launch_the_game_once_the_lab_is_done(self):
        mark_done(self.ledger, 3)
        drop_tasks(self.ledger, "T-run")
        self.ledger["tasks"].append(_task("T-trace", 7, "running", implementer="agent:trace",
                                          attempts=1, launches_game=True))
        self.assertAccepted()

    def test_a_task_that_will_launch_the_game_may_wait_pending(self):
        self.ledger["tasks"].append(_task("T-later", 8, "pending", launches_game=True))
        self.assertAccepted()


class RejectsBrokenLedgers(LedgerTestCase):
    # a. a required phase is skipped
    def test_a_phase_done_while_previous_phase_not_done(self):
        self.ledger["phases"][1]["status"] = "in_progress"
        self.assertRejected({"finish_order"})

    def test_a_phase_done_while_an_earlier_unlisted_phase_not_done(self):
        self.ledger["phases"][0]["status"] = "in_progress"  # phase 2 lists only 1; RULES.md 2 says all
        out = self.assertRejected({"finish_order"})
        self.assertIn("phase 2 (route): done but phase 0 is in_progress", out)

    def test_a_canonical_finish_prerequisite_may_not_be_dropped(self):
        self.ledger["phases"][5]["requires_done_to_finish"] = []  # still pending, but the order is fixed
        out = self.assertRejected({"finish_order"})
        self.assertIn("must keep phase 4", out)

    def test_a_phase_started_before_its_start_prerequisites(self):
        self.ledger["phases"][8]["status"] = "in_progress"  # needs 3 and 7 done
        self.assertRejected({"start_order"})

    def test_a_phase_in_progress_with_one_start_prerequisite_missing(self):
        self.ledger["phases"][4].update(status="in_progress", requires_done_to_start=[3])
        self.assertRejected({"start_order"})

    # b. a done phase without a verified deliverable
    def test_b_done_phase_with_no_deliverables(self):
        self.ledger["phases"][1]["deliverables"] = []
        self.assertRejected({"deliverables"})

    def test_b_done_phase_with_missing_deliverable_file(self):
        self.ledger["phases"][1]["deliverables"].append({"path": "docs/never-written.md", "what": "x"})
        self.assertRejected({"deliverables"})

    def test_b_done_phase_with_only_design_evidence(self):
        self.ledger["phases"][1]["evidence"] = [{"level": "design", "ref": "plan"},
                                                {"level": "creator-report", "ref": "agent says so"}]
        self.assertRejected({"evidence"})

    def test_b_source_inspection_is_not_enough_after_phase_4(self):
        drop_tasks(self.ledger, "T-run", "T-lf")
        for pid in (3, 4):
            mark_done(self.ledger, pid)
        mark_done(self.ledger, 5, level="source-inspection")
        self.assertRejected({"evidence"})

    def test_b_deliverable_paths_name_one_file(self):
        for bad in ("./docs/route.md", "docs/../docs/route.md", "docs/*.md", "docs/route.md:x",
                    " docs/route.md", "docs/rou\u200bte.md"):
            with self.subTest(path=bad):
                self.ledger["phases"][2]["deliverables"] = [{"path": bad, "what": "x"}]
                self.assertRejected({"integrity", "deliverables"})

    def test_b_a_glob_is_rejected_even_in_a_pending_phase(self):
        self.ledger["phases"][6]["deliverables"] = [{"path": "tools/*.py", "what": "x"}]
        self.assertRejected({"integrity"})

    # c. a required task was never invoked
    def test_c_done_phase_with_required_task_still_pending(self):
        self.ledger["phases"][2]["required_tasks"].append("T-never")
        self.ledger["tasks"].append(_task("T-never", 2, "pending"))
        self.assertRejected({"required_tasks", "open_tasks"})

    def test_c_done_phase_with_required_task_missing_from_ledger(self):
        self.ledger["phases"][2]["required_tasks"].append("T-ghost")
        self.assertRejected({"required_tasks", "integrity"})

    def test_c_required_task_that_is_not_an_id(self):
        self.ledger["phases"][2]["required_tasks"].append(["T-done"])
        self.assertRejected({"required_tasks", "integrity"})

    def test_c_done_phase_with_open_work_of_its_own(self):
        for status in ("pending", "launch_failed", "reported", "rejected"):
            with self.subTest(status=status):
                ledger = valid_ledger()
                ledger["tasks"].append(_task("T-open", 2, status, implementer="agent:y", attempts=1))
                self.assertRejected({"open_tasks"}, ledger)

    # d. a delegated task returned incomplete results
    def test_d_verified_task_without_report(self):
        task(self.ledger, "T-done")["report"] = None
        self.assertRejected({"verification"})

    def test_d_verified_task_without_evidence(self):
        task(self.ledger, "T-done")["evidence"] = []
        self.assertRejected({"verification"})

    def test_d_verified_task_with_invisible_evidence(self):
        task(self.ledger, "T-done")["evidence"] = ["\u200b", " \t"]
        self.assertRejected({"integrity", "verification"})

    def test_d_verified_task_whose_report_file_is_missing(self):
        task(self.ledger, "T-done")["report"] = "docs/never-written.md"
        self.assertRejected({"verification"})

    def test_d_report_that_is_not_a_string(self):
        task(self.ledger, "T-run")["report"] = 5
        self.assertRejected({"integrity"})

    # e. a loop that fails repeatedly
    def test_e_running_loop_without_progress(self):
        loop(self.ledger, "L-main")["no_progress"] = 3
        self.assertRejected({"loops"})

    def test_e_max_no_progress_is_fixed_at_3(self):
        loop(self.ledger, "L-main")["max_no_progress"] = 2  # no_progress 0: only the limit is wrong
        out = self.assertRejected({"loops"})
        self.assertIn("RULES.md 6 fixes it at 3", out)

    # f. a loop that reaches its limit
    def test_f_running_loop_past_max_iterations(self):
        loop(self.ledger, "L-limit")["iteration"] = 11
        self.assertRejected({"loops"})

    def test_f_success_loop_without_evidence(self):
        loop(self.ledger, "L-ok")["success_evidence"] = []
        self.assertRejected({"loops"})

    # g. a tool is unavailable
    def test_g_launch_failed_at_max_attempts_without_tool_blocker(self):
        drop_tasks(self.ledger, "T-blocked")
        self.ledger["blockers"] = [b for b in self.ledger["blockers"] if b["needs"] != "tool"]
        task(self.ledger, "T-lf")["attempts"] = 3
        out = self.assertRejected({"launch_failed"})
        self.assertIn("no blocker with needs == 'tool'", out)

    def test_g_launch_failed_at_max_attempts_must_become_blocked(self):
        task(self.ledger, "T-lf")["attempts"] = 3  # tool blocker exists, but status never moved
        self.assertRejected({"launch_failed"})

    def test_g_blocked_after_launch_failures_needs_tool_blocker(self):
        self.ledger["blockers"] = [b for b in self.ledger["blockers"] if b["needs"] != "tool"]
        self.assertRejected({"launch_failed"})

    # h. a test fails but the workflow tries to continue
    def test_h_done_phase_with_failing_task_test(self):
        self.ledger["tasks"].append(_task("T-flaky", 1, "failed", implementer="agent:x",
                                          attempts=1, last_test="fail"))
        self.assertRejected({"test_failed"})

    def test_h_done_phase_with_failing_required_task_of_another_phase(self):
        self.ledger["phases"][2]["required_tasks"].append("T-elsewhere")
        self.ledger["tasks"].append(_task("T-elsewhere", 6, "failed", implementer="agent:x",
                                          attempts=1, last_test="fail"))
        self.assertRejected({"required_tasks", "test_failed"})

    def test_h_verified_task_with_failing_test(self):
        task(self.ledger, "T-done")["last_test"] = "fail"
        self.assertRejected({"verification", "test_failed"})

    def test_h_verified_task_whose_test_never_ran(self):
        task(self.ledger, "T-done")["last_test"] = "not_run"
        self.assertRejected({"verification"})

    # i. unverified work marked as success
    def test_i_verifier_is_the_implementer(self):
        task(self.ledger, "T-done")["verifier"] = "agent:route"
        self.assertRejected({"verification"})

    def test_i_verifier_is_the_implementer_with_a_note(self):
        task(self.ledger, "T-done")["verifier"] = "Agent:Route (re-ran the probe)"
        self.assertRejected({"verification"})

    def test_i_verifier_is_the_implementer_spelled_differently(self):
        for alias in ("agent-route", "route", "AGENT_ROUTE", "agent:route [re-ran]", "agent:route - re-ran"):
            with self.subTest(verifier=alias):
                task(self.ledger, "T-done")["verifier"] = alias
                out = self.assertRejected({"verification"})
                self.assertIn("is the implementer", out)

    def test_i_verifier_that_is_not_an_agent_identifier(self):
        for bad in ("agent:r\u043eute", "agent:route.", "agent:route, re-ran", " agent:x", "agent:x\n",
                    "\u200bagent:x", "agent:x (re-ran \u2013 ok)"):
            with self.subTest(verifier=bad):
                task(self.ledger, "T-done")["verifier"] = bad
                self.assertRejected({"integrity", "verification"})

    def test_i_verifier_is_null(self):
        task(self.ledger, "T-done")["verifier"] = None
        self.assertRejected({"verification"})

    def test_i_verified_task_without_implementer(self):
        task(self.ledger, "T-done")["implementer"] = None
        out = self.assertRejected({"verification"})
        self.assertIn("no implementer recorded", out)

    def test_i_verified_while_an_agent_still_runs(self):
        task(self.ledger, "T-done")["implementer"] = "agent:route (Running)"
        out = self.assertRejected({"verification"})
        self.assertIn("is still running", out)

    # retries (rules.retries, RULES.md 3)
    def test_retries_more_attempts_than_allowed(self):
        task(self.ledger, "T-run")["attempts"] = 4
        out = self.assertRejected({"retries"})
        self.assertIn("4 attempts exceed max_attempts 3", out)

    def test_extra_reported_task_past_max_attempts(self):
        task(self.ledger, "T-run").update(status="reported", attempts=4)
        self.assertRejected({"retries"})

    def test_retries_waiting_at_max_attempts(self):
        for status in ("pending", "rejected"):
            with self.subTest(status=status):
                task(self.ledger, "T-run").update(status=status, attempts=3)
                out = self.assertRejected({"retries"})
                self.assertIn("waits for an attempt it does not have", out)

    def test_retries_launch_failed_at_max_attempts(self):
        task(self.ledger, "T-lf")["attempts"] = 3  # reported under launch_failed, which owns that case
        self.assertRejected({"launch_failed"})

    def test_retries_max_attempts_is_fixed_at_3(self):
        for value in (0, 2, 4, 10):
            with self.subTest(max_attempts=value):
                task(self.ledger, "T-lf")["max_attempts"] = value
                rules = {"retries", "launch_failed"} if value < 2 else {"retries"}
                out = self.assertRejected(rules)
                self.assertIn("RULES.md 3 fixes it at 3", out)

    # launches_game (RULES.md 2)
    def test_launch_from_a_later_phase_without_the_lab(self):
        for status in ("running", "reported", "verified"):
            with self.subTest(status=status):
                ledger = valid_ledger()
                ledger["tasks"].append(_task(
                    "T-trace", 7, status, implementer="agent:trace", verifier="agent:check-trace",
                    attempts=1, launches_game=True, report="docs/report.md", last_test="pass",
                    evidence=["x"]))
                self.assertRejected({"launches_game"}, ledger)

    def test_lab_task_launching_without_backup_evidence(self):
        task(self.ledger, "T-run")["launches_game"] = True
        self.assertRejected({"launches_game"})
        # A backup that is only planned is not a backup.
        self.ledger["phases"][3]["evidence"] = [{"level": "design", "what": "backup plan", "ref": "x"}]
        self.assertRejected({"launches_game"})

    def test_early_phase_task_launching_without_backup_evidence(self):
        self.ledger["tasks"].append(_task("T-probe", 1, "running", implementer="agent:p",
                                          attempts=1, launches_game=True))
        self.assertRejected({"launches_game", "open_tasks"})  # phase 1 is done, so the task is also open

    def test_launches_game_must_be_a_boolean(self):
        for value in ("yes", 1, None):
            with self.subTest(launches_game=value):
                task(self.ledger, "T-run")["launches_game"] = value
                self.assertRejected({"integrity"})
        del task(self.ledger, "T-run")["launches_game"]
        self.assertRejected({"integrity"})


class RejectsInconsistentLedgers(LedgerTestCase):
    def test_duplicate_task_id(self):
        self.ledger["tasks"].append(copy.deepcopy(task(self.ledger, "T-run")))
        self.assertRejected({"integrity"})

    def test_duplicate_phase_id(self):
        self.ledger["phases"][10]["id"] = 9
        self.assertRejected({"integrity"})

    def test_task_id_that_is_not_an_identifier(self):
        task(self.ledger, "T-run")["id"] = "T run"
        self.assertRejected({"integrity"})

    def test_task_in_unknown_phase(self):
        task(self.ledger, "T-run")["phase"] = 42
        self.assertRejected({"integrity"})

    def test_unknown_statuses(self):
        self.ledger["phases"][4]["status"] = "almost-done"
        task(self.ledger, "T-run")["status"] = "finished"
        loop(self.ledger, "L-main")["state"] = "ok"
        out = self.assertRejected({"integrity"})
        self.assertEqual(len(VIOLATION_RE.findall(out)), 3, out)

    def test_statuses_are_matched_exactly(self):
        for value in ("Running", "running ", "runn\u0456ng"):
            with self.subTest(status=value):
                task(self.ledger, "T-run")["status"] = value
                self.assertRejected({"integrity"})

    def test_booleans_are_not_integers(self):
        task(self.ledger, "T-run")["attempts"] = True
        self.assertRejected({"integrity"})

    def test_deleted_phase(self):
        self.ledger["phases"] = [p for p in self.ledger["phases"] if p["id"] != 10]
        self.assertRejected({"integrity"})

    def test_unknown_evidence_level(self):
        self.ledger["phases"][3]["evidence"] = [{"level": "trust-me", "ref": "x"}]
        self.assertRejected({"integrity"})

    def test_phase_evidence_without_ref(self):
        self.ledger["phases"][3]["evidence"] = [{"level": "real-run"}]
        self.assertRejected({"integrity"})

    def test_unknown_last_test_value(self):
        task(self.ledger, "T-run")["last_test"] = "FAILED"
        self.assertRejected({"integrity"})

    def test_blocker_needs_must_be_a_string(self):
        for value in ("", "  ", ["tool"], None):
            with self.subTest(needs=value):
                self.ledger["blockers"][1]["needs"] = value
                self.assertRejected({"integrity"})

    def test_missing_ledger_file_exits_2(self):
        env = dict(os.environ, PYTHONIOENCODING="utf-8")
        proc = subprocess.run([sys.executable, "-B", str(CHECKER), str(self.root / "nope.json")],
                              capture_output=True, text=True, env=env)
        self.assertEqual(proc.returncode, 2, proc.stdout)

    def test_malformed_json_exits_2(self):
        code, out = self.run_checker(raw_text="{ not json")
        self.assertUnreadable(code, out)

    def test_duplicate_key_at_any_depth_exits_2(self):
        text = json.dumps(self.ledger, indent=1)
        text = text.replace('"name": "lab",', '"name": "lab",\n "status": "done",', 1)
        code, out = self.run_checker(raw_text=text)
        self.assertUnreadable(code, out)
        self.assertIn("duplicate key 'status'", out)

    def test_nan_exits_2(self):
        text = json.dumps(self.ledger).replace('"attempts": 1,', '"attempts": NaN,', 1)
        code, out = self.run_checker(raw_text=text)
        self.assertUnreadable(code, out)

    def test_invalid_utf8_exits_2(self):
        code, out = self.run_checker(raw_bytes=json.dumps(self.ledger).encode("utf-8") + b"\xff")
        self.assertUnreadable(code, out)

    def test_bom_exits_2(self):
        code, out = self.run_checker(raw_text="\ufeff" + json.dumps(self.ledger))
        self.assertUnreadable(code, out)


# ==========================================================================
# Shutdown gate
# ==========================================================================

class GateTestCase(LedgerTestCase):
    """Base for gate tests: the ledger starts as complete_ledger(), which opens the gate."""

    def setUp(self) -> None:
        super().setUp()
        self.ledger = complete_ledger()
        self.goal = self.ledger["goal"]

    def run_gate(self) -> tuple[int, str]:
        return self.run_checker(None, "--shutdown-gate")

    def assertGateOpen(self) -> str:
        code, out = self.run_gate()
        self.assertEqual(code, 0, out)
        self.assertIn("SHUTDOWN GATE: OPEN", out)
        self.assertEqual(GATE_RE.findall(out), [], out)
        return out

    def assertGateClosed(self, expected_conditions: set[str], *snippets: str) -> str:
        code, out = self.run_gate()
        self.assertEqual(code, 1, f"gate must stay closed (exit 1), got {code}\n{out}")
        self.assertEqual(set(GATE_RE.findall(out)), expected_conditions, out)
        self.assertIn("SHUTDOWN GATE: CLOSED", out)
        self.assertNotIn("SHUTDOWN GATE: OPEN", out)
        for snippet in snippets:
            self.assertIn(snippet, out)
        return out

    def component(self, name: str) -> dict:
        return component(self.ledger, name)

    def add_task(self, tid: str, status: str, **extra) -> dict:
        new = _task(tid, 10, status, **extra)  # phase 10 may stay open while the gate opens
        self.ledger["tasks"].append(new)
        return new


class ShutdownGate(GateTestCase):
    """--shutdown-gate exits 0 only when every RULES.md section 7 condition it can check holds."""

    def test_gate_opens_on_complete_ledger(self):
        self.assertGateOpen()

    def test_without_flag_behaviour_is_unchanged(self):
        self.add_task("T-note", "running", implementer="agent:note", attempts=1)
        self.goal["final_verification"] = None
        code, out = self.run_checker()
        self.assertEqual(code, 0, out)
        self.assertNotIn("SHUTDOWN GATE", out)

    # rules, paths, phases
    def test_gate_closed_with_a_rule_violation(self):
        task(self.ledger, "T-done")["verifier"] = "agent:route"  # verifier == implementer
        out = self.assertGateClosed({"rules", "agents"})
        self.assertEqual(set(VIOLATION_RE.findall(out)), {"verification"}, out)

    def test_gate_closed_on_a_path_it_cannot_check(self):
        self.ledger["phases"][0]["deliverables"].append({"path": "~/melee-pc/x.log", "what": "x"})
        self.assertGateClosed({"paths"})

    def test_gate_closed_with_a_phase_not_done(self):
        self.ledger["phases"][9]["status"] = "in_progress"
        self.assertGateClosed({"phases"}, "not done: 9 (in_progress)")

    # fighters
    def test_gate_closed_with_25_fighters(self):
        self.goal["fighters"].pop()
        self.assertGateClosed({"fighters"}, "has 25 entries")

    def test_gate_closed_with_a_partial_column(self):
        fighter(self.ledger, "Mario")["sprites"] = "partial (open-loop, see ORACLE)"
        self.assertGateClosed({"fighters"}, "Mario: not verified: sprites")

    def test_gate_closed_with_lookalike_verified_values(self):
        self.goal["fighters"][2]["sprites"] = "verified-partial"
        self.goal["fighters"][3]["sprites"] = "unverified"
        self.goal["fighters"][4]["sprites"] = "Verified"
        out = self.assertGateClosed({"fighters"})
        self.assertEqual(len(GATE_RE.findall(out)), 3, out)

    def test_gate_closed_with_any_note(self):
        # The gate reads no notes, so a benign note closes it as surely as a doubtful one.
        for note in ("verified (checked against the decomp and Slippi)", "verified (not checked yet)",
                     "verified (ok?)", "verified (partial)", "verified (blocked)", "verified (unconfirmed)",
                     "verified (vs Slippi \u2013 ok)", "verified (ok) ", "verified ()", "verified ",
                     " verified", "verified.", "verified\u200b", "VERIFIED"):
            with self.subTest(cell=note):
                fighter(self.ledger, "Ness")["sprites"] = note
                self.assertGateClosed({"fighters"}, "Ness: not verified: sprites", "is not exactly 'verified'")

    def test_gate_closed_with_a_missing_column(self):
        del fighter(self.ledger, "Link")["sprites"]
        self.assertGateClosed({"fighters"}, "Link: not verified: sprites: missing")

    def test_gate_closed_with_text_in_a_real_run_column(self):
        fighter(self.ledger, "Fox")["playable_real_run"] = "verified"
        self.assertGateClosed({"fighters"}, "cannot show the evidence level")

    def test_gate_closed_with_a_real_run_column_below_real_run(self):
        for level in ("synthetic-test", "source-inspection", "creator-report", "Real-run"):
            with self.subTest(level=level):
                fighter(self.ledger, "Fox")["trace_vs_original"] = {
                    "status": "verified", "level": level, "ref": "traces/fox.log"}
                self.assertGateClosed({"fighters"}, "needs real-run")

    def test_gate_closed_with_a_weak_structured_cell(self):
        cases = {
            "has no letter or digit": {"status": "verified", "level": "real-run", "ref": " "},
            "unknown keys ['note']": {"status": "verified", "level": "real-run", "ref": RUN_REFS["Sheik"],
                                      "note": "pending"},
            "missing keys ['ref']": {"status": "verified", "level": "real-run"},
            "status is 'Verified'": {"status": "Verified", "level": "real-run", "ref": RUN_REFS["Sheik"]},
            "level is ['real-run']": {"status": "verified", "level": ["real-run"], "ref": RUN_REFS["Sheik"]},
        }
        for snippet, cell in cases.items():
            with self.subTest(snippet):
                fighter(self.ledger, "Sheik")["playable_real_run"] = cell
                self.assertGateClosed({"fighters"}, snippet)

    def test_gate_closed_with_a_structured_text_column_below_source_inspection(self):
        for level in ("design", "creator-report", "proposal"):
            with self.subTest(level=level):
                fighter(self.ledger, "Pichu")["kb_search"] = {"status": "verified", "level": level, "ref": "x"}
                self.assertGateClosed({"fighters"}, "Pichu: not verified: kb_search")

    def test_gate_closed_with_duplicate_fighter_names(self):
        self.goal["fighters"][25]["name"] = "Mario"  # still 26 entries, Roy missing
        self.assertGateClosed({"fighters"}, "duplicate fighter names", "missing from goal.fighters: ['Roy']")

    # components
    def test_gate_closed_without_controls_component(self):
        self.goal["components"] = [self.component("HUD")]
        self.assertGateClosed({"components"}, "'controls' is missing")

    def test_gate_closed_with_hud_not_verified(self):
        self.component("HUD")["verified"] = False
        self.assertGateClosed({"components"})

    def test_gate_closed_with_verified_as_a_string(self):
        self.component("controls")["verified"] = "true"
        self.assertGateClosed({"components"})

    def test_gate_closed_with_component_without_evidence(self):
        self.component("controls")["evidence"] = []
        self.assertGateClosed({"components"})

    def test_gate_closed_with_an_extra_component(self):
        self.goal["components"].append({"name": "stages", "verified": True, "evidence": ["x"]})
        self.assertGateClosed({"components"})

    def test_gate_closed_with_a_duplicate_component(self):
        self.goal["components"].append(copy.deepcopy(self.component("HUD")))
        self.assertGateClosed({"components"}, "'HUD' appears 2 times")

    def test_gate_closed_with_a_component_that_is_not_an_object(self):
        self.goal["components"].append("HUD")
        self.assertGateClosed({"components"}, "must be an object")

    def test_gate_closed_with_a_text_component_status(self):
        self.component("controls")["status"] = "done"
        self.assertGateClosed({"components"}, "controls: status 'done' is text")

    def test_gate_closed_with_a_component_below_real_run(self):
        self.component("HUD")["status"] = {"status": "verified", "level": "synthetic-test", "ref": "x"}
        self.assertGateClosed({"components"}, "HUD: status level is 'synthetic-test'")

    # final verification
    def test_gate_closed_without_final_verification(self):
        del self.goal["final_verification"]
        self.assertGateClosed({"final_verification"})

    def test_gate_closed_with_null_final_verification(self):
        self.goal["final_verification"] = None
        self.assertGateClosed({"final_verification"})

    def test_gate_closed_with_null_final_verifier(self):
        final(self.ledger)["verifier"] = None
        self.assertGateClosed({"final_verification"}, "no verifier")

    def test_gate_closed_with_wrong_verdict(self):
        for verdict in ("RECHAZADO", "verificado", "Verificado", "VERIFICADO\n", None):
            with self.subTest(verdict=verdict):
                final(self.ledger)["verdict"] = verdict
                self.assertGateClosed({"final_verification"}, "verdict is")

    def test_gate_closed_when_final_verifier_implemented_a_task(self):
        final(self.ledger)["verifier"] = "agent:route"
        self.assertGateClosed({"final_verification"}, "implemented ['T-done']")

    def test_gate_closed_when_final_verifier_implemented_an_unverified_task(self):
        self.add_task("T-side", "blocked", implementer="agent:final-verifier", attempts=1)
        self.assertGateClosed({"final_verification"}, "implemented ['T-side']")

    def test_gate_open_when_final_verifier_only_verified_tasks(self):
        final(self.ledger)["verifier"] = "agent:checker"  # T-done's verifier implemented nothing
        self.assertGateOpen()

    def test_gate_closed_when_final_verifier_is_not_an_agent(self):
        final(self.ledger)["verifier"] = "final-checker"
        self.assertGateClosed({"final_verification"}, "is not exactly 'agent:<id>'")

    def test_gate_closed_when_final_verifier_is_the_coordinator(self):
        final(self.ledger)["verifier"] = "agent:orchestrator"
        self.assertGateClosed({"final_verification"}, "is the coordinator")

    def test_gate_closed_when_final_verifier_still_runs(self):
        final(self.ledger)["verifier"] = "agent:final-verifier (running)"
        self.assertGateClosed({"final_verification"}, "is not exactly 'agent:<id>'")

    def test_gate_closed_when_an_implementer_cannot_be_read(self):
        self.add_task("T-odd", "blocked", implementer=7, attempts=1)
        self.assertGateClosed({"rules", "agents", "final_verification"}, "cannot rule out")

    def test_gate_closed_with_final_verification_without_evidence(self):
        final(self.ledger)["evidence"] = []
        self.assertGateClosed({"final_verification"})

    def test_gate_closed_with_final_evidence_as_a_string(self):
        final(self.ledger)["evidence"] = "26/26 traces within tolerance"
        self.assertGateClosed({"final_verification"}, "evidence is empty")

    # agents
    def test_gate_closed_with_work_in_flight(self):
        for status in ("running", "reported", "launch_failed", "rejected"):
            with self.subTest(status=status):
                self.ledger = complete_ledger()
                self.add_task("T-note", status, implementer="agent:note", attempts=1)
                self.assertGateClosed({"running_tasks"}, f"T-note ({status})")

    def test_gate_closed_when_an_agent_field_has_a_note(self):
        # Whatever the note says (running, queued, done...), the gate does not read it.
        for role in ("implementer", "verifier"):
            for value in ("agent:note (running)", "agent:note (queued)", "agent:note (done)"):
                with self.subTest(role=role, value=value):
                    self.ledger = complete_ledger()
                    self.add_task("T-note", "pending", **{role: value})
                    # An implementer that is not exactly 'agent:<id>' could also be the final verifier.
                    expected = {"agents", "final_verification"} if role == "implementer" else {"agents"}
                    self.assertGateClosed(expected, f"T-note: {role} {value!r} is not exactly 'agent:<id>'")

    def test_gate_open_with_a_pending_task_in_phase_10(self):
        self.add_task("T-note", "pending")
        self.assertGateOpen()

    # goal and reading
    def test_gate_closed_without_goal(self):
        del self.ledger["goal"]
        self.assertGateClosed({"goal", "fighters", "components", "final_verification"})

    def test_gate_closed_on_unreadable_ledger(self):
        for raw in ("{ not json", json.dumps(self.ledger).replace('"attempts": 1,', '"attempts": NaN,', 1)):
            code, out = self.run_checker(None, "--shutdown-gate", raw_text=raw)
            self.assertUnreadable(code, out, expected_code=1)


# ==========================================================================
# The verifier's attacks (docs/VERIFY_workflow_validator.md), one test each
# ==========================================================================

ATTACKS: list[tuple] = []


def attack(aid: str, mode: str, expected: int, labels: set[str] = frozenset(), *snippets: str):
    """Register a ledger of the verifier's report. mode 'gate' starts from
    complete_ledger() and runs --shutdown-gate; mode 'rules' starts from
    valid_ledger(). The builder mutates the ledger it receives, or returns raw
    text to write instead. For mode 'rules' `labels` is the exact set of rules;
    for 'gate' it must be among the closed conditions."""
    def register(build):
        ATTACKS.append((aid, mode, expected, frozenset(labels), snippets, build))
        return build
    return register


def _dup_goal(ledger: dict, tc) -> str:
    good = ledger.pop("goal")
    pending = copy.deepcopy(good)
    for f in pending["fighters"]:
        f.update({col: "pending" for col in FIGHTER_COLUMNS})
    pending["final_verification"] = None
    text = json.dumps(ledger, indent=1)
    return (text.rstrip()[:-1] + ',\n "goal": ' + json.dumps(pending)
            + ',\n "goal": ' + json.dumps(good) + "\n}\n")


# ---- controls
attack("C1", "rules", 0)(lambda l, tc: None)
attack("C2", "gate", 0)(lambda l, tc: None)

# ---- shutdown gate (base: complete_ledger)
attack("G01", "gate", 1, {"fighters"}, "'Roy ' is not a Melee fighter")(
    lambda l, tc: fighter(l, "Roy").update(name="Roy "))
attack("G02", "gate", 1, {"components"}, "HUD: verified is 1")(
    lambda l, tc: component(l, "HUD").update(verified=1))
attack("G03", "gate", 1, {"final_verification"}, "is not exactly 'agent:<id>'")(
    lambda l, tc: final(l).update(verifier="AGENT:ROUTE"))
attack("G04", "gate", 1, {"final_verification"}, "is not exactly 'agent:<id>'")(
    lambda l, tc: final(l).update(verifier="agent:route (final pass)"))
attack("G05", "gate", 1, {"fighters"}, "Fox: not verified: playable_real_run")(
    lambda l, tc: fighter(l, "Fox").update(playable_real_run="verified\n"))
attack("G05b", "gate", 1, {"fighters"}, "Fox: not verified: sprites")(
    lambda l, tc: fighter(l, "Fox").update(sprites="verified\n"))
attack("G06", "gate", 1, {"rules", "running_tasks"}, "status 'RUNNING' unknown")(
    lambda l, tc: task(l, "T-run").update(status="RUNNING"))
attack("G07", "gate", 1, set(), "duplicate key 'goal'")(_dup_goal)
attack("G07b", "gate", 1, set(), "duplicate key 'playable_real_run'")(
    lambda l, tc: json.dumps(l, indent=1).replace('"name": "Roy",', '"name": "Roy",\n "playable_real_run": "pending",', 1))
attack("G08", "gate", 1, {"fighters"}, "goal.fighters is missing or not a list")(
    lambda l, tc: l["goal"].update(fighters={f["name"]: f for f in l["goal"]["fighters"]}))
attack("G09", "gate", 1, {"fighters"}, "Peach: not verified: sprites")(
    lambda l, tc: fighter(l, "Peach").update(sprites="verified\u2013partial"))
attack("G10", "gate", 1, {"fighters"}, "Peach: not verified: sprites")(
    lambda l, tc: fighter(l, "Peach").update(sprites="verified\u2011partial"))
attack("G11", "gate", 1, {"fighters"}, "Peach: not verified: sprites")(
    lambda l, tc: fighter(l, "Peach").update(sprites="verified\u200b-partial"))
attack("G12", "gate", 1, {"fighters"}, "Peach: not verified: sprites")(
    lambda l, tc: fighter(l, "Peach").update(sprites="verified/partial"))
attack("G13", "gate", 1, {"fighters"}, "Peach: not verified: trace_vs_original")(
    lambda l, tc: fighter(l, "Peach").update(trace_vs_original="verified? no, still diverges at frame 12"))
attack("G13b", "gate", 1, {"fighters"}, "Peach: not verified: sprites")(
    lambda l, tc: fighter(l, "Peach").update(sprites="verified? no, still diverges at frame 12"))


@attack("G14", "gate", 1, {"fighters"}, "cannot show the evidence level")
def _g14(l, tc):
    for f in l["goal"]["fighters"]:
        f["trace_vs_original"] = "verified (synthetic test only; NO real run)"
        f["playable_real_run"] = "verified (design only; never launched)"


@attack("G14b", "gate", 1, {"fighters"}, "needs real-run")
def _g14b(l, tc):
    for f in l["goal"]["fighters"]:
        f["trace_vs_original"] = {"status": "verified", "level": "synthetic-test", "ref": "bench"}


attack("G15", "gate", 1, {"final_verification"}, "verifier False is not exactly 'agent:<id>'")(
    lambda l, tc: final(l).update(verifier=False))
attack("G16", "gate", 1, {"final_verification"}, "verifier [] is not exactly 'agent:<id>'")(
    lambda l, tc: final(l).update(verifier=[]))
attack("G17", "gate", 1, {"final_verification"}, "verifier ['agent:route'] is not exactly")(
    lambda l, tc: final(l).update(verifier=["agent:route"]))
attack("G18", "gate", 1, {"final_verification"}, "is not exactly 'agent:<id>'")(
    lambda l, tc: final(l).update(verifier="agent:route [final pass]"))
attack("G19", "gate", 1, {"final_verification"}, "is not exactly 'agent:<id>'")(
    lambda l, tc: final(l).update(verifier="agent:route - final pass"))
attack("G20", "gate", 1, {"rules", "agents", "final_verification"}, "cannot rule out")(
    lambda l, tc: task(l, "T-done").update(implementer=["agent:route", "agent:final-verifier"]))
attack("G21", "gate", 1, {"final_verification"}, "every evidence item")(
    lambda l, tc: final(l).update(evidence=[""]))


@attack("G22", "gate", 1, {"components"}, "HUD: every evidence item", "controls: every evidence item")
def _g22(l, tc):
    component(l, "HUD")["evidence"] = [None]
    component(l, "controls")["evidence"] = [""]


attack("G23", "gate", 1, {"running_tasks", "agents"}, "T-run (reported)", "is not exactly 'agent:<id>'")(
    lambda l, tc: task(l, "T-run").update(status="reported", verifier="agent:verify-lab (running)"))
attack("G23b", "gate", 1, {"agents"}, "is not exactly 'agent:<id>'")(
    lambda l, tc: l["tasks"].append(_task("T-note", 10, "pending", implementer="agent:note (running)")))
attack("G24", "gate", 1, {"final_verification"}, "'orchestrator' is not exactly 'agent:<id>'")(
    lambda l, tc: final(l).update(verifier="orchestrator"))


@attack("G25", "gate", 1, {"phases", "rules"}, "3 (in_progress)", "7 (blocked)")
def _g25(l, tc):
    l["phases"][3]["status"] = "in_progress"
    l["phases"][7]["status"] = "blocked"


@attack("G26", "gate", 1, {"fighters"}, "moveset:")
def _g26(l, tc):
    for f in l["goal"]["fighters"]:
        f["moveset"] = "pending"


attack("G27", "gate", 1, {"components"}, "HUD: status")(
    lambda l, tc: component(l, "HUD").update(status="partial (not compared pixel-for-pixel)"))
attack("G28", "gate", 1, {"fighters"}, "is not a Melee fighter", "missing from goal.fighters: ['Mario']")(
    lambda l, tc: fighter(l, "Mario").update(name="M\u0430rio"))
attack("G29", "gate", 1, {"final_verification"}, "verdict is 'VERIFICADO '")(
    lambda l, tc: final(l).update(verdict="VERIFICADO "))
attack("G30", "gate", 1, set(), "ERROR: ledger is not valid JSON")(
    lambda l, tc: "\ufeff" + json.dumps(l))
attack("G31", "gate", 1, {"rules", "agents"})(
    lambda l, tc: task(l, "T-done").update(verifier=[]))
attack("G32", "gate", 1, {"fighters"}, "Kirby: not verified: sprites")(
    lambda l, tc: fighter(l, "Kirby").update(sprites="Verified"))
attack("G33", "gate", 1, {"fighters"}, "Kirby: not verified: sprites")(
    lambda l, tc: fighter(l, "Kirby").update(sprites=None))
attack("G34", "gate", 1, {"fighters"}, "has 27 entries", "duplicate fighter names: ['Fox']")(
    lambda l, tc: l["goal"]["fighters"].append(copy.deepcopy(fighter(l, "Fox"))))
attack("G35", "gate", 1, {"final_verification"}, "is not exactly 'agent:<id>'")(
    lambda l, tc: final(l).update(verifier="  "))
attack("G36", "gate", 1, {"rules", "running_tasks"}, "ledger.tasks is not a list")(
    lambda l, tc: l.update(tasks={t["id"]: t for t in l["tasks"]}))

# ---- normal rules (base: valid_ledger); labels are the exact set of rules
attack("N01", "rules", 1, {"integrity", "verification"})(
    lambda l, tc: task(l, "T-done").update(verifier=False))
attack("N02", "rules", 1, {"integrity", "verification"})(
    lambda l, tc: task(l, "T-done").update(verifier=[]))
attack("N03", "rules", 1, {"integrity", "verification"})(
    lambda l, tc: task(l, "T-done").update(verifier={}))
attack("N04", "rules", 1, {"integrity", "verification"})(
    lambda l, tc: task(l, "T-done").update(implementer=["agent:route"], verifier="agent:route"))
attack("N05", "rules", 1, {"verification"}, "is the implementer")(
    lambda l, tc: task(l, "T-done").update(verifier="agent:route [re-ran the probe]"))
attack("N06", "rules", 1, {"integrity", "verification"})(
    lambda l, tc: task(l, "T-done").update(verifier="agent:route, re-ran the probe"))
attack("N07", "rules", 1, {"integrity", "verification"}, "verified with no evidence")(
    lambda l, tc: task(l, "T-done").update(evidence=[""]))
attack("N08", "rules", 1, {"integrity", "verification"}, "verified with no evidence")(
    lambda l, tc: task(l, "T-done").update(evidence=[None]))
attack("N09", "rules", 1, {"verification"}, "NOT CHECKABLE")(
    lambda l, tc: task(l, "T-done").update(report="~/never-written.md"))
attack("N10", "rules", 1, {"verification"}, "report '/never-written.md'")(
    lambda l, tc: task(l, "T-done").update(report="/never-written.md"))
attack("N11", "rules", 1, {"integrity", "verification"}, "segment")(
    lambda l, tc: task(l, "T-done").update(report="."))
attack("N12", "rules", 1, {"integrity", "deliverables"}, "glob")(
    lambda l, tc: l["phases"][1].update(deliverables=[{"path": "*", "what": "x"}]))
attack("N13", "rules", 1, {"integrity", "deliverables"}, "segment")(
    lambda l, tc: l["phases"][1].update(deliverables=[{"path": ".", "what": "x"}]))
attack("N14", "rules", 1, {"deliverables"})(
    lambda l, tc: l["phases"][1].update(deliverables=[{"path": "/no/such/file.md", "what": "x"}]))
attack("N15", "rules", 1, {"deliverables"}, "NOT CHECKABLE")(
    lambda l, tc: l["phases"][1].update(deliverables=[{"path": "~/no/such/file.md", "what": "x"}]))
attack("N16", "rules", 1, {"integrity", "evidence"}, "needs a non-empty 'ref'")(
    lambda l, tc: l["phases"][1].update(evidence=[{"level": "real-run", "ref": ""}]))


@attack("N17", "rules", 1, {"finish_order"}, "must keep phase 1", "done but phase 1 is in_progress")
def _n17(l, tc):
    l["phases"][1]["status"] = "in_progress"
    l["phases"][2]["requires_done_to_finish"] = []


@attack("N18", "rules", 1, {"launches_game"})
def _n18(l, tc):
    l["phases"][8]["status"] = "blocked"
    l["tasks"].append(_task("T-launch", 8, "running", implementer="agent:x", attempts=1, launches_game=True))


attack("N19", "rules", 1, {"launches_game"})(
    lambda l, tc: l["tasks"].append(
        _task("T-launch", 8, "running", implementer="agent:x", attempts=1, launches_game=True)))
attack("N20", "rules", 1, {"retries"}, "5 attempts exceed max_attempts 3")(
    lambda l, tc: task(l, "T-run").update(attempts=5, max_attempts=10))


@attack("N21", "rules", 1, {"launch_failed"}, "failed after 3/3 attempts with no implementer")
def _n21(l, tc):
    drop_tasks(l, "T-blocked")
    l["blockers"] = [b for b in l["blockers"] if b["needs"] != "tool"]
    task(l, "T-lf").update(status="failed", attempts=3)


attack("N22", "rules", 1, {"integrity", "loops"})(
    lambda l, tc: loop(l, "L-ok").update(success_evidence=[""]))
attack("N23", "rules", 1, {"loops"}, "no_progress 5 >= 3")(
    lambda l, tc: loop(l, "L-main").update(no_progress=5, max_no_progress=99))
attack("N24", "rules", 2, set(), "duplicate key 'last_test'")(
    lambda l, tc: json.dumps(l, indent=1).replace('"id": "T-done",', '"id": "T-done",\n  "last_test": "fail",', 1))
attack("N25", "rules", 1, {"open_tasks"})(
    lambda l, tc: l["tasks"].append(_task("T-open", 1, "running", implementer="agent:y", attempts=1)))
attack("N26", "rules", 1, {"verification"}, "is still running")(
    lambda l, tc: task(l, "T-done").update(verifier="agent:checker (running)"))
attack("N27", "rules", 1, {"start_order"})(
    lambda l, tc: l["phases"][8].update(status="failed"))
attack("N28", "rules", 1, {"verification"})(
    lambda l, tc: task(l, "T-done").update(verifier="agent:route"))
attack("N29", "rules", 1, {"deliverables"}, "not a regular file")(
    lambda l, tc: l["phases"][1].update(deliverables=[{"path": "docs", "what": "x"}]))
attack("N30", "rules", 1, {"integrity", "verification"})(
    lambda l, tc: task(l, "T-done").update(verifier=True, implementer=True))


@attack("N31", "rules", 1, {"deliverables"}, "is an empty file")
def _n31(l, tc):
    (tc.root / "MODLOG.md").write_text("", encoding="utf-8")
    l["phases"][1]["deliverables"] = [{"path": "MODLOG.md", "what": "x"}]


# ---- docs/VERIFY_workflow_validator_v2.md (K0, V01-V42): one edit each on complete_ledger(), all gate.
attack("K0", "gate", 0)(lambda l, tc: None)

# Unicode in fighter names
attack("V01", "gate", 1, {"fighters"}, "is not a Melee fighter", "missing from goal.fighters: ['Mario']")(
    lambda l, tc: fighter(l, "Mario").update(name="Mario\u0301"))
attack("V02", "gate", 1, {"fighters"}, "is not a Melee fighter", "missing from goal.fighters: ['Mario']")(
    lambda l, tc: fighter(l, "Mario").update(name="\uff2dario"))
attack("V03", "gate", 1, {"fighters"}, "is not a Melee fighter", "missing from goal.fighters: ['Dr. Mario']")(
    lambda l, tc: fighter(l, "Dr. Mario").update(name="Dr.\u00a0Mario"))
attack("V04", "gate", 1, {"fighters"}, "is not a Melee fighter", "['Mr. Game & Watch']")(
    lambda l, tc: fighter(l, "Mr. Game & Watch").update(name="Mr. Game \uff06 Watch"))


def _hud_verified_as(literal: str):
    def build(l, tc):
        text = json.dumps(l, indent=1)
        assert text.count('"verified": true') == 2 + len(NEW_COMPONENT_REFS)  # the six components
        return text.replace('"verified": true', literal, 1)
    return build


# numbers where true is expected
attack("V05", "gate", 1, {"components"}, "HUD: verified is 1.0")(_hud_verified_as('"verified": 1e0'))
attack("V06", "gate", 1, {"components"}, "HUD: verified is 1.0")(_hud_verified_as('"verified": 1.0'))

# near-miss levels and statuses in verification objects
attack("V07", "gate", 1, {"fighters"}, "Fox: not verified: playable_real_run: level is 'real-run '")(
    lambda l, tc: fighter(l, "Fox")["playable_real_run"].update(level="real-run "))
attack("V08", "gate", 1, {"fighters"}, "Fox: not verified: trace_vs_original: level is")(
    lambda l, tc: fighter(l, "Fox")["trace_vs_original"].update(level="real\u2010run"))
attack("V09", "gate", 1, {"components"}, "HUD: status status is 'Verified'")(
    lambda l, tc: component(l, "HUD")["status"].update(status="Verified"))


# the final verifier written as an implementer with other separators
@attack("V10", "gate", 1, {"agents", "final_verification"}, "cannot rule out", "'agent-route' is not exactly")
def _v10(l, tc):
    task(l, "T-done")["implementer"] = "agent-route"
    final(l)["verifier"] = "agent:route"


attack("V11", "gate", 1, {"final_verification"}, "'agent:r.o.u.t.e' is not exactly 'agent:<id>'")(
    lambda l, tc: final(l).update(verifier="agent:r.o.u.t.e"))


@attack("V12", "gate", 1, {"final_verification"}, "'agent:Lab_Runner' is not exactly 'agent:<id>'")
def _v12(l, tc):
    task(l, "T-run")["implementer"] = "agent:lab-runner"
    final(l)["verifier"] = "agent:Lab_Runner"


attack("V13", "gate", 1, {"final_verification"}, "may be the implementer of ['T-done']")(
    lambda l, tc: final(l).update(verifier="agent:agent-route"))


# a task id twice, or a second task list the gate does not read
@attack("V14", "gate", 1, {"rules", "running_tasks"}, "task T-done: duplicate id", "T-done (running)")
def _v14(l, tc):
    dup = dict(task(l, "T-done"), status="running")
    l["tasks"].append(dup)


@attack("V15", "gate", 1, {"ledger_keys"}, "unknown keys ['tasks_in_flight']")
def _v15(l, tc):
    l["tasks_in_flight"] = [dict(task(l, "T-done"), status="running")]


# real-run refs that name a 0-byte file
@attack("V16", "gate", 1, {"fighters", "components"}, "'traces/empty.log' is an empty file",
        "HUD: status ref 'traces/empty.log' is an empty file")
def _v16(l, tc):
    (tc.root / "traces" / "empty.log").write_bytes(b"")
    for f in l["goal"]["fighters"]:
        f["playable_real_run"]["ref"] = "traces/empty.log"
        f["trace_vs_original"]["ref"] = "traces/empty.log"
    component(l, "HUD")["status"]["ref"] = "traces/empty.log"


# JSON format: unreadable, so the gate stays closed (exit 1 with --shutdown-gate)
attack("V17", "gate", 1, set(), "ERROR: ledger is not valid JSON")(
    lambda l, tc: "// ledger\n" + json.dumps(l, indent=1))
attack("V18", "gate", 1, set(), "NaN is not valid JSON")(
    lambda l, tc: json.dumps(l, indent=1).replace('"iteration": 1,', '"iteration": NaN,', 1))
attack("V19", "gate", 1, set(), "-Infinity is not valid JSON")(
    lambda l, tc: json.dumps(l, indent=1).replace('"iteration": 1,', '"iteration": -Infinity,', 1))
attack("V20", "gate", 1, set(), "duplicate key 'goal'")(
    lambda l, tc: json.dumps(l, indent=1).replace('"schema": 1,', '"schema": 1,\n "\\u0067oal": {"fighters": []},', 1))
attack("V21", "gate", 1, set(), "ERROR: ledger is not valid JSON")(
    lambda l, tc: json.dumps(l, indent=1) + "\n{}")
attack("V22", "gate", 1, set(), "ERROR: ledger is not valid JSON")(
    lambda l, tc: ("\ufeff" + json.dumps(l, indent=1)).encode("utf-16-le"))
attack("V23", "gate", 1, {"rules"}, "'attempts' must be a non-negative integer, got inf")(
    lambda l, tc: json.dumps(l, indent=1).replace('"attempts": 1,', '"attempts": 1e999,', 1))

# 'verified (note)': any note closes the gate, whatever its words
for _aid, _note in [("V24", "rejected by the verifier"), ("V25", "blocked"), ("V26", "cannot reproduce"),
                    ("V27", "doesnt load"), ("V28", "wrong colors"), ("V29", "unconfirmed")]:
    attack(_aid, "gate", 1, {"fighters"}, f"Marth: not verified: sprites: 'verified ({_note})' is not exactly")(
        lambda l, tc, _note=_note: fighter(l, "Marth").update(sprites=f"verified ({_note})"))

# agents with a note, whatever the note says
for _aid, _value in [("V30", "agent:final-verifier (pending)"), ("V31", "agent:final-verifier (started)"),
                     ("V32", "agent:final-verifier (active)"), ("V33", "agent:final-verifier (awaiting report)")]:
    attack(_aid, "gate", 1, {"final_verification"}, f"verifier {_value!r} is not exactly 'agent:<id>'")(
        lambda l, tc, _value=_value: final(l).update(verifier=_value))
attack("V34", "gate", 1, {"agents"}, "T-run: verifier 'agent:verify-lab (working)' is not exactly")(
    lambda l, tc: task(l, "T-run").update(verifier="agent:verify-lab (working)"))

# evidence and refs made only of characters that render blank
attack("V35", "gate", 1, {"components"}, "HUD: every evidence item")(
    lambda l, tc: component(l, "HUD").update(evidence=["\u3164"]))
attack("V36", "gate", 1, {"final_verification"}, "every evidence item")(
    lambda l, tc: final(l).update(evidence=["\u2800"]))
attack("V37", "gate", 1, {"fighters"}, "Kirby: not verified: playable_real_run: ref")(
    lambda l, tc: fighter(l, "Kirby")["playable_real_run"].update(ref="\u115f"))
attack("V38", "gate", 1, {"rules"}, "task T-done: evidence[0] must be", "verified with no evidence")(
    lambda l, tc: task(l, "T-done").update(evidence=["\uffa0"]))

# component keys outside the whitelist
attack("V39", "gate", 1, {"components"}, "HUD: unknown keys ['remaining']")(
    lambda l, tc: component(l, "HUD").update(remaining="pending: HUD not drawn in multiplayer"))
attack("V40", "gate", 1, {"components"}, "HUD: unknown keys ['Verified']", "differ only in case: ['verified']")(
    _hud_verified_as('"Verified": false,\n    "verified": true'))

# the real ledger's own convention for a queued verifier, on a verified task
attack("V41", "gate", 1, {"agents"}, "T-run: verifier 'pending (queued: budget cap 2 agents)' is not exactly")(
    lambda l, tc: task(l, "T-run").update(verifier="pending (queued: budget cap 2 agents)"))
attack("V42", "gate", 1, {"agents"}, "T-run: verifier 'agent:verify-lab (queued)' is not exactly")(
    lambda l, tc: task(l, "T-run").update(verifier="agent:verify-lab (queued)"))


class VerifierAttacks(LedgerTestCase):
    """Every attack of docs/VERIFY_workflow_validator.md and docs/VERIFY_workflow_validator_v2.md,
    rebuilt on today's fixtures. A builder may return text or bytes to write instead of the ledger."""

    def check_attack(self, mode: str, expected: int, labels: frozenset, snippets: tuple, build) -> None:
        ledger = complete_ledger() if mode == "gate" else valid_ledger()
        built = build(ledger, self)
        extra = ("--shutdown-gate",) if mode == "gate" else ()
        if isinstance(built, str):
            code, out = self.run_checker(None, *extra, raw_text=built)
        elif isinstance(built, bytes):
            code, out = self.run_checker(None, *extra, raw_bytes=built)
        else:
            code, out = self.run_checker(ledger, *extra)
        self.assertEqual(code, expected, out)
        if mode == "gate":
            self.assertEqual("SHUTDOWN GATE: OPEN" in out, expected == 0, out)
            self.assertLessEqual(set(labels), set(GATE_RE.findall(out)), out)
        elif expected == 1:
            self.assertEqual(set(VIOLATION_RE.findall(out)), set(labels), out)
        elif expected == 0:
            self.assertIn("RESULT: OK, 0 violation(s)", out)
        if expected == 2 or (mode == "gate" and not labels and expected == 1):
            self.assertIn("ERROR:", out)
        for snippet in snippets:
            self.assertIn(snippet, out)


def _attack_test(entry: tuple):
    aid, mode, expected, labels, snippets, build = entry

    def test(self):
        self.check_attack(mode, expected, labels, snippets, build)
    test.__doc__ = f"{aid}: {mode} must exit {expected}"
    return test


for _entry in ATTACKS:
    setattr(VerifierAttacks, f"test_{_entry[0]}", _attack_test(_entry))


# ==========================================================================
# Gate whitelists: one case just outside each, and the accepted forms
# ==========================================================================

# Top-level and goal keys of workflow/ledger.json on 2026-10-09 (the gate's whitelists).
REAL_LEDGER_KEYS = ["schema", "project", "source_of_truth", "rules", "iteration", "phases", "tasks", "loops",
                    "blockers", "next_action", "goal", "ticks", "schedulers", "decisions", "budget", "queue"]
REAL_GOAL_KEYS = ["deliverable", "strategy", "contrast_rule", "fighters", "components",
                  "final_verification", "shutdown_gate"]


class GateWhitelists(GateTestCase):
    """Each test fixes one whitelist of the gate: a loosened whitelist makes one of them fail."""

    def assertGateClosedWith(self, condition: str, *snippets: str) -> str:
        """The gate is closed, `condition` is among the reasons, and every snippet is printed."""
        code, out = self.run_gate()
        self.assertEqual(code, 1, out)
        self.assertIn(condition, set(GATE_RE.findall(out)), out)
        self.assertNotIn("SHUTDOWN GATE: OPEN", out)
        for snippet in snippets:
            self.assertIn(snippet, out)
        return out

    # ledger and goal keys
    def test_every_key_of_the_real_ledger_is_known(self):
        for key in REAL_LEDGER_KEYS:
            # v4 (S01): the gate now reads queue, which must be a list of task ids; [] is the neutral value.
            self.ledger.setdefault(key, [] if key == "queue" else "x")
        for key in REAL_GOAL_KEYS:
            self.goal.setdefault(key, "x")
        self.assertGateOpen()

    def test_unknown_top_level_key_closes_the_gate(self):
        for key, value in (("tasks_in_flight", []), ("Tasks", []), ("notes", "free text"),
                           ("tasks2", [_task("T-x", 10, "running", implementer="agent:x", attempts=1)])):
            with self.subTest(key=key):
                self.ledger = complete_ledger()
                self.ledger[key] = value
                self.assertGateClosed({"ledger_keys"}, f"top level: unknown keys [{key!r}]")

    def test_top_level_keys_differing_only_in_case(self):
        self.ledger["Tasks"] = []
        self.assertGateClosed({"ledger_keys"}, "differ only in case: ['tasks']")

    def test_unknown_goal_key_closes_the_gate(self):
        for key in ("fighters_v2", "Fighters", "remaining"):
            with self.subTest(key=key):
                self.ledger = complete_ledger()
                self.ledger["goal"][key] = []
                self.assertGateClosed({"goal"}, f"goal: unknown keys [{key!r}]")

    def test_goal_keys_differing_only_in_case(self):
        self.goal["Components"] = []
        self.assertGateClosed({"goal"}, "differ only in case: ['components']")

    # component keys
    def test_component_with_every_allowed_key_is_accepted(self):
        for name in ("HUD", "controls", *NEW_COMPONENT_REFS):
            self.assertEqual(sorted(self.component(name)),
                             sorted(["name", "scope", "source_of_truth", "status", "verified", "evidence"]))
        del self.component("HUD")["scope"]  # optional keys may be left out
        self.assertGateOpen()

    def test_component_with_an_unknown_key(self):
        for key in ("remaining", "note", "Status"):
            with self.subTest(key=key):
                self.ledger = complete_ledger()
                component(self.ledger, "controls")[key] = "pending"
                self.assertGateClosed({"components"}, f"controls: unknown keys [{key!r}]")

    def test_component_keys_differing_only_in_case(self):
        self.component("HUD")["Evidence"] = []
        self.assertGateClosed({"components"}, "HUD: unknown keys ['Evidence']", "differ only in case: ['evidence']")

    # final_verification keys
    def test_final_verification_with_an_unknown_key(self):
        final(self.ledger)["note"] = "26/26 except Roy"
        self.assertGateClosed({"final_verification"}, "unknown keys ['note']")

    def test_final_verification_keys_differing_only_in_case(self):
        final(self.ledger)["Verdict"] = "RECHAZADO"
        self.assertGateClosed({"final_verification"}, "unknown keys ['Verdict']", "differ only in case: ['verdict']")

    def test_final_verification_with_a_missing_key(self):
        del final(self.ledger)["evidence"]
        self.assertGateClosed({"final_verification"}, "missing keys ['evidence']", "evidence is empty")

    # verification objects
    def test_cell_keys_differing_only_in_case(self):
        fighter(self.ledger, "Yoshi")["trace_vs_original"]["Ref"] = "x"
        self.assertGateClosed({"fighters"}, "Yoshi: not verified: trace_vs_original: unknown keys ['Ref']",
                              "differ only in case: ['ref']")

    def test_text_columns_accept_only_the_bare_word_or_an_object(self):
        for value in (True, 1, ["verified"], {"verified": True}, "", "pending"):
            with self.subTest(value=value):
                self.ledger = complete_ledger()
                fighter(self.ledger, "Zelda")["kb_search"] = value
                self.assertGateClosed({"fighters"}, "Zelda: not verified: kb_search")

    def test_real_run_ref_must_be_an_existing_non_empty_file(self):
        (self.root / "traces" / "zero.log").write_bytes(b"")
        cases = {
            "traces/missing.log": "does not exist",
            "traces": "is not a regular file",
            "traces/zero.log": "is an empty file",
            "traces/*.log": "is a glob pattern",
            "traces/fox.log vs Slippi, within tolerance": "does not exist",
            "./traces/fox.log": "segment",
            "~/traces/fox.log": "home-relative path",
        }
        for ref, snippet in cases.items():
            with self.subTest(ref=ref):
                self.ledger = complete_ledger()
                fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = ref
                # The ref is the cell's problem, not a 'paths' failure of the rules.
                self.assertGateClosed({"fighters"}, "Fox: not verified: trace_vs_original: ref", snippet,
                                      "a real-run ref is the path of the file")

    def test_real_run_level_in_a_text_column_needs_a_file_too(self):
        fighter(self.ledger, "Luigi")["sprites"]["ref"] = "sheets/luigi.png"  # never written
        self.assertGateClosed({"fighters"}, "Luigi: not verified: sprites: ref 'sheets/luigi.png' does not exist")

    def test_component_real_run_ref_must_be_a_file(self):
        self.component("controls")["status"]["ref"] = "traces/pad.log vs Slippi"
        self.assertGateClosed({"components"}, "controls: status ref 'traces/pad.log vs Slippi' does not exist")

    def test_lower_level_refs_need_a_letter_or_digit_only(self):
        fighter(self.ledger, "Mario")["kb_search"]["ref"] = "\u3164\u2800"
        self.assertGateClosed({"fighters"}, "Mario: not verified: kb_search: ref", "has no letter or digit")

    # agents
    def test_gate_agent_form_is_exact(self):
        accepted = ("agent:verify-lab", "agent:v", "agent:9", "agent:verify-lab-2")
        for value in accepted:
            with self.subTest(accepted=value):
                self.ledger = complete_ledger()
                task(self.ledger, "T-run")["verifier"] = value
                self.assertGateOpen()
        rejected = ("agent:verify-lab (queued)", "agent:verify-lab (done)", "Agent:verify-lab", "agent:Verify-lab",
                    "agent:verify_lab", "agent:verify.lab", "agent:verify:lab", "verify-lab", "agent-verify-lab",
                    "agent:-verify", "agent:", "agent: verify-lab", "agent:verify-lab ", "agent:verify-lab\n",
                    "agent:verify\u2011lab", "\uff41gent:verify-lab", "pending (queued: budget cap 2 agents)")
        for value in rejected:
            with self.subTest(rejected=value):
                self.ledger = complete_ledger()
                task(self.ledger, "T-run")["verifier"] = value
                self.assertGateClosedWith("agents", f"T-run: verifier {value!r} is not exactly 'agent:<id>'")

    def test_agent_note_on_a_task_that_is_not_verified(self):
        self.add_task("T-side", "failed", implementer="agent:side (crashed)", attempts=1)
        self.assertGateClosed({"agents", "final_verification"}, "T-side: implementer", "cannot rule out")

    def test_verified_task_needs_both_agents(self):
        for role in ("implementer", "verifier"):
            with self.subTest(role=role):
                self.ledger = complete_ledger()
                task(self.ledger, "T-run")[role] = None
                self.assertGateClosed({"rules", "agents"}, f"T-run: verified with no {role}")

    def test_verified_task_whose_agents_may_be_the_same(self):
        # agent:agent-lab may be agent:lab; the normal rules strip 'agent' once and miss it.
        task(self.ledger, "T-run")["verifier"] = "agent:agent-lab"
        self.assertGateClosed({"agents"}, "T-run: verifier 'agent:agent-lab' may be its implementer 'agent:lab'")
        task(self.ledger, "T-run")["verifier"] = "agent:lab"
        self.assertGateClosed({"rules", "agents"}, "may be its implementer")

    def test_final_verifier_identity_is_exact_after_one_prefix(self):
        final(self.ledger)["verifier"] = "agent:routes"  # a different agent from agent:route
        self.assertGateOpen()
        final(self.ledger)["verifier"] = "agent:agent-agent-route"
        self.assertGateClosed({"final_verification"}, "may be the implementer of ['T-done']")
        final(self.ledger)["verifier"] = "agent:r-o-u-t-e"
        self.assertGateClosed({"final_verification"}, "may be the implementer of ['T-done']")

    def test_final_verifier_compared_with_implementers_of_every_status(self):
        self.add_task("T-side", "failed", implementer="agent:final-verifier", attempts=1)
        self.add_task("T-other", "blocked", implementer="agent:final--verifier", attempts=1)
        self.assertGateClosed({"final_verification"}, "implemented ['T-side']", "may be the implementer of ['T-other']")

    def test_coordinator_alias_cannot_verify(self):
        final(self.ledger)["verifier"] = "agent:agent-orchestrator"
        self.assertGateClosed({"final_verification"}, "is the coordinator")

    def test_a_task_that_is_not_an_object(self):
        self.ledger["tasks"].append("T-ghost")
        self.assertGateClosedWith("running_tasks", "tasks[4] (not an object)")


class EvidenceNeedsALetterOrDigit(LedgerTestCase):
    """Normal rules: evidence and refs made only of blank-looking characters are not evidence."""
    BLANKS = ("\u3164", "\u2800", "\u115f", "\uffa0", "\u200b", "\u00a0", " ", "-", "...")

    def test_phase_evidence_ref(self):
        for blank in self.BLANKS:
            with self.subTest(ref=blank):
                self.ledger = valid_ledger()
                self.ledger["phases"][1]["evidence"] = [{"level": "real-run", "ref": blank}]
                self.assertRejected({"integrity", "evidence"})

    def test_loop_success_evidence(self):
        for blank in self.BLANKS:
            with self.subTest(item=blank):
                self.ledger = valid_ledger()
                loop(self.ledger, "L-ok")["success_evidence"] = [blank]
                self.assertRejected({"integrity", "loops"})

    def test_blocker_needs(self):
        self.ledger["blockers"][1]["needs"] = "\u3164"
        self.assertRejected({"integrity"})

    def test_paths(self):
        self.ledger["phases"][2]["deliverables"] = [{"path": "\u3164", "what": "x"}]
        out = self.assertRejected({"integrity", "deliverables"})
        self.assertIn("has no letter or digit", out)
        task(self.ledger, "T-run")["report"] = "\u2800"
        out = self.assertRejected({"integrity", "deliverables"})
        self.assertIn("'report' '\u2800' has no letter or digit", out)

    def test_one_letter_or_digit_is_enough(self):
        task(self.ledger, "T-done")["evidence"] = ["\u3164 8"]
        self.ledger["phases"][1]["evidence"] = [{"level": "real-run", "ref": "\u2800x"}]
        self.assertAccepted()


# ==========================================================================
# The real ledger (docs/VERIFY_workflow_validator.md, C3 and C4)
# ==========================================================================

MOD_ROOT = CHECKER.parent.parent
REAL_LEDGER = MOD_ROOT / "workflow" / "ledger.json"


@unittest.skipUnless(REAL_LEDGER.is_file(), "no workflow/ledger.json next to this copy of the tools")
class RealLedger(unittest.TestCase):
    """C3: the real ledger obeys the rules. C4: while its phases 0-9 are not all done, the gate is closed."""

    def run_on_copy(self, *extra: str) -> tuple[int, str, dict]:
        with tempfile.TemporaryDirectory() as tmp:
            copy_path = Path(tmp) / "ledger.json"
            copy_path.write_bytes(REAL_LEDGER.read_bytes())  # the orchestrator rewrites it every tick
            env = dict(os.environ, PYTHONIOENCODING="utf-8")
            proc = subprocess.run([sys.executable, "-B", str(CHECKER), str(copy_path), "--root", str(MOD_ROOT),
                                   *extra], capture_output=True, text=True, encoding="utf-8", env=env, timeout=60)
            return proc.returncode, proc.stdout + proc.stderr, json.loads(copy_path.read_text(encoding="utf-8"))

    def test_C3_real_ledger_obeys_the_rules(self):
        code, out, _ = self.run_on_copy()
        self.assertEqual(code, 0, out)

    def test_C4_real_ledger_keeps_the_gate_closed(self):
        code, out, ledger = self.run_on_copy("--shutdown-gate")
        if all(p.get("status") == "done" for p in ledger["phases"] if p.get("id") in range(10)):
            self.skipTest("phases 0-9 are all done: the gate may legitimately open")
        self.assertEqual(code, 1, out)
        self.assertIn("GATE CLOSED [phases]", out)


# ==========================================================================
# Validator v4: the findings of docs/VERIFY_workflow_validator_v3.md (A05, H1, H2, R01, R02, R05,
# R06, S01, A08, A09), one regression test or more each. See docs/VALIDATOR_v4.md.
# ==========================================================================

sys.path.insert(0, str(CHECKER.parent))
import workflow_check as W  # noqa: E402  (in-process only for the fail-closed and grammar tests)
from unittest import mock  # noqa: E402


class GateV4(GateTestCase):
    """Each finding of the v3 verifier keeps the gate closed; each harmless neighbour keeps it open."""

    def assertGateClosedWith(self, condition: str, *snippets: str) -> str:
        code, out = self.run_gate()
        self.assertEqual(code, 1, out)
        self.assertIn(condition, set(GATE_RE.findall(out)), out)
        self.assertNotIn("SHUTDOWN GATE: OPEN", out)
        for snippet in snippets:
            self.assertIn(snippet, out)
        return out

    # A05, H1, H2: one id grammar; a trailing hyphen is not an id
    def test_A05_H1_H2_trailing_hyphen_final_verifier_closes_the_gate(self):
        for value in ("agent:route-", "agent:orchestrator-", "agent:lab-", "agent:final-verifier-", "agent:x--"):
            with self.subTest(verifier=value):
                self.ledger = complete_ledger()
                final(self.ledger)["verifier"] = value
                self.assertGateClosedWith("final_verification", f"verifier {value!r} is not exactly 'agent:<id>'")

    def test_H3_trailing_hyphen_task_verifier_closes_the_gate(self):
        task(self.ledger, "T-run")["verifier"] = "agent:lab-"
        self.assertGateClosedWith("agents", "T-run: verifier 'agent:lab-' is not exactly 'agent:<id>'")

    def test_inner_double_hyphen_is_still_an_id(self):
        final(self.ledger)["verifier"] = "agent:final--check"
        self.assertGateOpen()

    def test_every_accepted_id_has_an_identity_key(self):
        # Exhaustive over a small alphabet: the gate form and the key come from one grammar.
        import itertools
        for n in range(1, 7):
            for chars in itertools.product("a0-", repeat=n):
                ident = "".join(chars)
                accepted = W._GATE_AGENT.fullmatch("agent:" + ident) is not None
                self.assertEqual(accepted, W._gate_key(ident) is not None, ident)
                self.assertEqual(accepted, not ident.startswith("-") and not ident.endswith("-"), ident)

    def test_identity_checks_fail_closed_without_a_key(self):
        real_key = W._gate_key

        def gate_with_no_key_for(ident_without_key: str) -> list:
            ledger = complete_ledger()
            report = W.check_ledger(ledger, self.root)
            with mock.patch.object(W, "_gate_key",
                                   side_effect=lambda i: None if i == ident_without_key else real_key(i)):
                return [str(f) for f in W.check_shutdown_gate(ledger, report, self.root)]

        failures = gate_with_no_key_for("final-verifier")
        self.assertTrue(any(f.startswith("GATE CLOSED [final_verification] cannot compute the identity key")
                            for f in failures), failures)
        failures = gate_with_no_key_for("lab")  # the implementer of T-run
        self.assertTrue(any("[final_verification] cannot rule out that the verifier implemented ['T-run']" in f
                            for f in failures), failures)
        self.assertTrue(any("[agents]" in f and "T-run: cannot compute the identity keys" in f for f in failures),
                        failures)
        ledger = complete_ledger()
        self.assertEqual(W.check_shutdown_gate(ledger, W.check_ledger(ledger, self.root), self.root), [])

    # A08, A09: the coordinator under another name
    def test_A08_any_orchestrator_id_is_the_coordinator(self):
        for value in ("agent:orchestrator-2", "agent:orchestrator2", "agent:agent-orchestrator-x",
                      "agent:orchestrator"):
            with self.subTest(verifier=value):
                final(self.ledger)["verifier"] = value
                self.assertGateClosedWith("final_verification", f"verifier {value!r} is the coordinator")

    def write_owner(self, text: str) -> None:
        (self.root / "workflow" / "ORCHESTRATOR.json").write_text(text, encoding="utf-8")

    def test_A09_the_loop_owner_is_the_coordinator(self):
        self.write_owner(json.dumps({"owner": "main-desktop-session (the conversation started 2026-10-08)"}))
        final(self.ledger)["verifier"] = "agent:main-desktop-session"
        self.assertGateClosedWith("final_verification", "is the coordinator: the session that owns the loop")
        final(self.ledger)["verifier"] = "agent:main-desktop-session-2"  # another agent
        self.assertGateOpen()
        self.write_owner(json.dumps({"owner": "agent:Boss-1 (takeover)"}))
        final(self.ledger)["verifier"] = "agent:boss1"
        self.assertGateClosedWith("final_verification", "the session that owns the loop")

    def test_A09_an_unreadable_owner_closes_the_gate(self):
        texts = ("x", json.dumps({"owner": 5}), json.dumps({"owner": "  "}), json.dumps({"owner": "-x- y"}),
                 json.dumps({"owner": "\uff41gent y"}), json.dumps(["main"]), json.dumps({}))
        for text in texts:
            with self.subTest(text=text):
                self.write_owner(text)
                self.assertGateClosedWith("final_verification", "cannot tell whether verifier")

    def test_A09_no_owner_file_and_another_owner_keep_the_gate_open(self):
        self.assertGateOpen()  # no workflow/ORCHESTRATOR.json: no owner registered
        self.write_owner(json.dumps({"owner": "main-desktop-session (x)"}))
        self.assertGateOpen()

    @unittest.skipUnless((MOD_ROOT / "workflow" / "ORCHESTRATOR.json").is_file(), "no real ORCHESTRATOR.json")
    def test_A09_the_real_owner_is_derivable(self):
        key, why = W._owner_key(MOD_ROOT)
        self.assertIsNone(why)
        self.assertRegex(key, r"^[a-z0-9]+$")

    @unittest.skipUnless((MOD_ROOT / "workflow" / "ORCHESTRATOR.json").is_file(), "no real ORCHESTRATOR.json")
    def test_A09_the_owner_of_this_mod_closes_the_gate_on_a_copy(self):
        # The temporary root has no ORCHESTRATOR.json; the mod the tool sits in does (A09 of the v3 verifier).
        key, _ = W._owner_key(MOD_ROOT)
        final(self.ledger)["verifier"] = f"agent:{key}"
        self.assertGateClosedWith("final_verification", "is the coordinator: the session that owns the loop")

    # R01, R02: a real-run file must hold a letter or digit
    def test_R01_R02_real_run_file_without_a_letter_or_digit(self):
        cases = {"nl": b"\n", "nul": b"\x00", "blank": b" \r\n\t\x0b\x0c", "zeros": b"\x00" * 4096,
                 "high": b"\xff\xfe\x89\x00", "late": b"\x00" * 65536 + b"x"}  # X02: a literal
        for name, data in cases.items():
            with self.subTest(content=name):
                (self.root / "traces" / f"{name}.log").write_bytes(data)
                self.ledger = complete_ledger()
                fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = f"traces/{name}.log"
                self.assertGateClosed({"fighters"}, "Fox: not verified: trace_vs_original: ref",
                                      "has no ASCII letter or digit")

    def test_one_letter_or_digit_in_the_window_is_enough(self):
        (self.root / "traces" / "seven.log").write_bytes(b"\x00\n" * 100 + b"7")
        fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = "traces/seven.log"
        self.assertGateOpen()

    def test_component_real_run_file_needs_a_letter_or_digit(self):
        (self.root / "traces" / "nl.log").write_bytes(b"\n")
        self.component("HUD")["status"]["ref"] = "traces/nl.log"
        self.assertGateClosed({"components"}, "HUD: status ref 'traces/nl.log'", "has no ASCII letter or digit")

    # R06: never the ledger, never workflow/
    def test_R06_real_run_ref_in_workflow_or_the_ledger(self):
        (self.root / "workflow" / "run.log").write_text("x", encoding="utf-8")
        refs = ["workflow/ledger.json", "workflow/run.log"] + (["WORKFLOW/run.log"] if os.name == "nt" else [])
        for ref in refs:
            with self.subTest(ref=ref):
                self.ledger = complete_ledger()
                fighter(self.ledger, "Mario")["playable_real_run"]["ref"] = ref
                self.assertGateClosed({"fighters"}, "is in workflow/ or is the ledger itself")

    def test_R06_the_ledger_outside_workflow_cannot_be_its_own_evidence(self):
        ledger = complete_ledger()
        fighter(ledger, "Mario")["playable_real_run"]["ref"] = "state.json"
        path = self.root / "state.json"  # not under workflow/: the root is the ledger's folder
        path.write_text(json.dumps(ledger, indent=1), encoding="utf-8")
        env = dict(os.environ, PYTHONIOENCODING="utf-8")
        proc = subprocess.run([sys.executable, "-B", str(CHECKER), str(path), "--shutdown-gate"],
                              capture_output=True, text=True, encoding="utf-8", env=env, timeout=60)
        out = proc.stdout + proc.stderr
        self.assertEqual(proc.returncode, 1, out)
        self.assertIn("ref 'state.json' is in workflow/ or is the ledger itself", out)

    # R05: inside the mod root after resolve()
    def test_R05_real_run_ref_outside_the_mod_root(self):
        with tempfile.TemporaryDirectory() as other:
            outside = Path(other) / "run.log"
            outside.write_text("x", encoding="utf-8")
            refs = [outside.resolve().as_posix()]
            if os.name == "nt":
                refs.append(str(outside.resolve()))
                win_ini = Path(os.environ.get("WINDIR", "C:/Windows")) / "win.ini"
                if win_ini.is_file():
                    refs.append(win_ini.as_posix())
            for ref in refs:
                with self.subTest(ref=ref):
                    self.ledger = complete_ledger()
                    fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = ref
                    self.assertGateClosed({"fighters"}, "outside the mod root")

    def test_absolute_ref_inside_the_mod_root_and_other_case_stay_open(self):
        fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = (self.root / TRACE_REFS["Fox"]).resolve().as_posix()
        self.assertGateOpen()
        if os.name == "nt":
            fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = TRACE_REFS["Fox"].upper()
            self.assertGateOpen()

    # S01: the queue
    def test_S01_queue_items_that_are_not_bare_task_ids_close_the_gate(self):
        queues = (["verify T-run (running)"], ["verify T-run"], ["T-run (running)"], ["T-ghost"],
                  ["T-run", "T-done attempt 2"], [None], [""], ["verify"], [["T-run"]], [{"id": "T-run"}],
                  "T-run", {"T-run": 1}, None)
        for queue in queues:
            with self.subTest(queue=queue):
                self.ledger = complete_ledger()
                self.ledger["queue"] = queue
                self.assertGateClosed({"queue"})

    def test_S01_queue_of_bare_task_ids_keeps_the_gate_open(self):
        for queue in ([], ["T-run"], ["T-done", "T-lf"]):
            with self.subTest(queue=queue):
                self.ledger = complete_ledger()
                self.ledger["queue"] = queue
                self.assertGateOpen()


# ==========================================================================
# Validator v4, attempt 2: O10 and the surviving mutants X01, X02 and X08 of
# docs/VERIFY_workflow_validator_v4.md, and the six components of the deliverable (RULES.md 1 with the
# user's extension of 2026-10-09). See docs/VALIDATOR_v4.md, "Intento 2".
# ==========================================================================

SIX_COMPONENTS = ("HUD", "controls", "sounds", "local_multiplayer", "camera", "blast_zones")


class GateV4b(GateTestCase):
    """Each finding of the v4 verifier keeps the gate closed; each harmless neighbour keeps it open."""

    def write_owner(self, data: bytes) -> None:
        (self.root / "workflow" / "ORCHESTRATOR.json").write_bytes(data)

    # O10: a key repeated in workflow/ORCHESTRATOR.json closes the gate, whatever the order of the keys
    def test_O10_repeated_owner_key_closes_the_gate_in_both_orders(self):
        for text in (b'{"owner": "foo-bar", "owner": "other-x"}', b'{"owner": "other-x", "owner": "foo-bar"}'):
            for verifier in ("agent:foo-bar", "agent:other-x", "agent:final-verifier"):
                with self.subTest(text=text, verifier=verifier):
                    self.write_owner(text)
                    final(self.ledger)["verifier"] = verifier
                    self.assertGateClosed({"final_verification"}, f"cannot tell whether verifier {verifier!r}",
                                          "duplicate key 'owner'")

    def test_O10_a_repeated_key_makes_the_owner_unreadable(self):
        for text in (b'{"owner": "foo-bar", "owner": "other-x"}', b'{"owner": "other-x", "owner": "foo-bar"}',
                     b'{"owner": "foo-bar", "meta": {"a": 1, "a": 2}}'):
            with self.subTest(text=text):
                self.write_owner(text)
                key, why = W._owner_key(self.root)
                self.assertIsNone(key)
                self.assertIn("duplicate key", why)

    def test_O10_a_single_owner_key_still_decides(self):
        self.write_owner(b'{"owner": "other-x"}')
        final(self.ledger)["verifier"] = "agent:foo-bar"
        self.assertGateOpen()
        self.write_owner(b'{"owner": "foo-bar"}')
        self.assertGateClosed({"final_verification"}, "is the coordinator: the session that owns the loop")

    # X01: "inside" is decided by path components after resolve(), never by string prefix
    def test_X01_a_sibling_folder_whose_name_extends_the_root_is_outside(self):
        sibling = Path(str(self.root.resolve()) + "x")
        sibling.mkdir()
        self.addCleanup(shutil.rmtree, sibling, True)
        (sibling / "run.log").write_text("x", encoding="utf-8")
        fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = (sibling / "run.log").as_posix()
        self.assertGateClosed({"fighters"}, "Fox: not verified: trace_vs_original: ref", "outside the mod root")

    def test_X01_inside_compares_path_components(self):
        folder = os.path.normcase(str(self.root.resolve()))
        self.assertTrue(W._inside(folder, folder))
        self.assertTrue(W._inside(os.path.join(folder, "run.log"), folder))
        for path in (folder + "x", os.path.join(folder + "x", "run.log"), folder + "-old"):
            with self.subTest(path=path):
                self.assertFalse(W._inside(path, folder))

    def test_X01_a_folder_whose_name_extends_workflow_is_not_workflow(self):
        (self.root / "workflowx").mkdir()
        (self.root / "workflowx" / "run.log").write_text("x", encoding="utf-8")
        fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = "workflowx/run.log"
        self.assertGateOpen()

    # X02: the content window is 64 KiB = 65536 bytes, pinned with a literal, never with W.REF_SCAN_BYTES
    def test_X02_the_window_is_exactly_65536_bytes(self):
        self.assertEqual(W.REF_SCAN_BYTES, 65536)
        (self.root / "traces" / "after.log").write_bytes(b" " * 65536 + b"x")  # first letter at byte 65536
        (self.root / "traces" / "edge.log").write_bytes(b"\x00" * 65535 + b"x")  # first letter at byte 65535
        fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = "traces/after.log"
        self.assertGateClosed({"fighters"}, "Fox: not verified: trace_vs_original: ref 'traces/after.log'",
                              "has no ASCII letter or digit in its first 65536 bytes")
        fighter(self.ledger, "Fox")["trace_vs_original"]["ref"] = "traces/edge.log"
        self.assertGateOpen()

    # X08: queue items are compared exactly, never stripped
    def test_X08_a_queue_item_with_blanks_around_a_task_id_closes_the_gate(self):
        for queue in (["T-run "], [" T-run"], ["T-run\t"], ["\nT-run"], ["T-done", " T-lf "]):
            with self.subTest(queue=queue):
                self.ledger = complete_ledger()
                self.ledger["queue"] = queue
                self.assertGateClosed({"queue"}, "not exactly the id of a task in ledger.tasks")

    # The six components of the deliverable: every one fails closed like HUD and controls
    def test_the_deliverable_has_exactly_the_six_components(self):
        self.assertEqual(W.GOAL_COMPONENTS, SIX_COMPONENTS)
        self.assertEqual([c["name"] for c in self.goal["components"]], list(SIX_COMPONENTS))
        self.assertGateOpen()

    def test_a_ledger_with_only_HUD_and_controls_closes_the_gate(self):
        self.goal["components"] = [self.component("HUD"), self.component("controls")]
        out = self.assertGateClosed({"components"})
        for name in NEW_COMPONENT_REFS:
            self.assertIn(f"component {name!r} is missing", out)

    def test_each_new_component_missing_closes_the_gate(self):
        for name in NEW_COMPONENT_REFS:
            with self.subTest(component=name):
                self.ledger = complete_ledger()
                self.ledger["goal"]["components"].remove(component(self.ledger, name))
                self.assertGateClosed({"components"}, f"component {name!r} is missing")

    def test_each_new_component_duplicated_closes_the_gate(self):
        for name in NEW_COMPONENT_REFS:
            with self.subTest(component=name):
                self.ledger = complete_ledger()
                self.ledger["goal"]["components"].append(copy.deepcopy(component(self.ledger, name)))
                self.assertGateClosed({"components"}, f"component {name!r} appears 2 times")

    def test_each_new_component_not_verified_closes_the_gate(self):
        for name in NEW_COMPONENT_REFS:
            for value in (False, "true", 1):
                with self.subTest(component=name, verified=value):
                    self.ledger = complete_ledger()
                    component(self.ledger, name)["verified"] = value
                    self.assertGateClosed({"components"}, f"{name}: verified is {value!r}, not true")

    def test_each_new_component_needs_allowed_keys_a_real_run_status_and_evidence(self):
        (self.root / "traces" / "nl.log").write_bytes(b"\n")
        edits = (
            (lambda c: c.update(status="done"), "status 'done' is text"),
            (lambda c: c.update(status={"status": "verified", "level": "synthetic-test", "ref": "x"}),
             "status level is 'synthetic-test'"),
            (lambda c: c["status"].update(ref="runs/ghost.log"), "status ref 'runs/ghost.log'"),
            (lambda c: c["status"].update(ref="traces/nl.log"), "has no ASCII letter or digit"),
            (lambda c: c["status"].update(ref="workflow/ledger.json"), "is in workflow/ or is the ledger itself"),
            (lambda c: c.update(evidence=[]), "evidence is empty"),
            (lambda c: c.update(evidence=["ㅤ"]), "every evidence item must be a string with a letter or digit"),
            (lambda c: c.update(remaining="pending"), "unknown keys ['remaining']"),
        )
        for name in NEW_COMPONENT_REFS:
            for edit, snippet in edits:
                with self.subTest(component=name, expect=snippet):
                    self.ledger = complete_ledger()
                    edit(component(self.ledger, name))
                    self.assertGateClosed({"components"}, f"{name}: ", snippet)

    def test_a_new_component_under_another_name_closes_the_gate(self):
        for name, alias in (("sounds", "Sounds"), ("sounds", "sound"), ("local_multiplayer", "local-multiplayer"),
                            ("local_multiplayer", "multiplayer"), ("camera", "camera "), ("camera", "Smash camera"),
                            ("blast_zones", "blast zones"), ("blast_zones", "blastzones")):
            with self.subTest(alias=alias):
                self.ledger = complete_ledger()
                component(self.ledger, name)["name"] = alias
                self.assertGateClosed({"components"}, f"component {name!r} is missing", "unexpected components")


# ==========================================================================
# Tracks (docs/LEDGER_TRACKS.md): every new piece of work starts at phase 1 of its own track
# ==========================================================================

class Tracks(LedgerTestCase):
    """Each fighter and component has phases 1-10; the order rules apply inside each track, over the
    tasks that belong to it, and a task outside core never reopens core's phases."""

    def setUp(self) -> None:
        super().setUp()
        with_tracks(self.ledger)

    def add_kb_task(self, tracks, status: str = "pending", tid: str = "T-kb", phase: int = 1, **extra) -> dict:
        new = _task(tid, phase, status, **extra)
        if tracks is not None:
            new["tracks"] = tracks
        self.ledger["tasks"].append(new)
        return new

    def test_every_track_pending_is_accepted(self):
        out = self.assertAccepted()
        self.assertIn("tracks: 32 besides core; their phases: 320 pending", out)

    def test_track_ids_are_exactly_the_fighters_and_components(self):
        self.assertEqual(sorted(W.TRACK_IDS), sorted(TRACK_IDS))
        self.assertEqual(len(W.TRACK_IDS), 32)
        self.assertNotIn(W.CORE_TRACK, W.TRACK_IDS)

    def test_new_phase_1_work_in_a_track_does_not_reopen_core(self):
        self.add_kb_task(["fighter:Luigi", "fighter:Peach"], "rejected", attempts=1, last_test="fail")
        track_phase(self.ledger, "fighter:Luigi", 1)["status"] = "in_progress"
        self.assertAccepted()
        del task(self.ledger, "T-kb")["tracks"]  # no tracks: core, whose phase 1 is done
        out = self.assertRejected({"open_tasks", "test_failed"})
        self.assertIn("VIOLATION [open_tasks] phase 1 (recon): done while its task T-kb is rejected", out)

    def test_finish_order_inside_a_track(self):
        mark_track_done(self.ledger, "fighter:Luigi", 2)
        out = self.assertRejected({"finish_order"})
        self.assertIn("track fighter:Luigi phase 2 (route): done but phase 1 is pending", out)
        mark_track_done(self.ledger, "fighter:Luigi", 1)
        self.assertAccepted()  # Luigi's 1-2 done while every other track is pending
        # A track's phase 1 needs core's phase 0: intake is done once, for the project.
        self.ledger["phases"][0]["status"] = "in_progress"
        out = self.assertRejected({"finish_order"})
        self.assertIn("track fighter:Luigi phase 1 (recon): done but phase 0 is in_progress", out)

    def test_open_tasks_and_test_failed_inside_a_track(self):
        self.add_kb_task(["fighter:Luigi"], "rejected", attempts=1, last_test="fail")
        mark_track_done(self.ledger, "fighter:Peach", 1)
        self.assertAccepted()  # Peach's phase 1 is done; the open task is Luigi's
        mark_track_done(self.ledger, "fighter:Luigi", 1)
        out = self.assertRejected({"open_tasks", "test_failed"})
        self.assertIn("track fighter:Luigi phase 1 (recon): done while its task T-kb is rejected", out)
        self.assertIn("track fighter:Luigi phase 1 (recon): done while task T-kb has last_test == fail", out)
        self.assertNotIn("fighter:Peach", out)

    def test_a_multitrack_task_counts_in_each_of_its_tracks(self):
        self.add_kb_task(["fighter:Luigi", "component:camera"])
        mark_track_done(self.ledger, "fighter:Luigi", 1)
        mark_track_done(self.ledger, "component:camera", 1)
        out = self.assertRejected({"open_tasks"})
        for tid in ("fighter:Luigi", "component:camera"):
            self.assertIn(f"track {tid} phase 1 (recon): done while its task T-kb is pending", out)
        self.assertNotIn("VIOLATION [open_tasks] phase 1 (recon)", out)
        task(self.ledger, "T-kb")["tracks"] = ["core", "component:camera"]
        out = self.assertRejected({"open_tasks"})
        self.assertIn("VIOLATION [open_tasks] phase 1 (recon): done while its task T-kb is pending", out)
        self.assertIn("track component:camera phase 1 (recon): done while its task T-kb is pending", out)
        self.assertNotIn("track fighter:Luigi", out)

    def test_a_done_track_phase_needs_deliverables_evidence_and_required_tasks(self):
        ph = track_phase(self.ledger, "component:HUD", 1)
        ph["status"] = "done"
        self.assertRejected({"deliverables", "evidence"})
        mark_track_done(self.ledger, "component:HUD", 1)
        ph["deliverables"] = [{"path": "docs/ghost.md", "what": "x"}]
        self.assertRejected({"deliverables"})
        mark_track_done(self.ledger, "component:HUD", 1, level="design")
        self.assertRejected({"evidence"})
        mark_track_done(self.ledger, "component:HUD", 1)
        ph["required_tasks"] = ["T-run"]  # running
        out = self.assertRejected({"required_tasks"})
        self.assertIn("track component:HUD phase 1 (recon): required task T-run is running", out)
        ph["required_tasks"] = ["T-done"]
        self.assertAccepted()
        for pid in range(2, 6):  # phases 5-10 need real-run or synthetic-test evidence, as in core
            mark_track_done(self.ledger, "component:HUD", pid, level="source-inspection")
        out = self.assertRejected({"evidence"})
        self.assertIn("track component:HUD phase 5 (vertical-slice): done without sufficient evidence", out)

    def test_lab_rule_is_judged_against_core_phase_3(self):
        # Core's phase 3 is in progress with no backup evidence; Luigi's own phase 3 cannot stand in.
        for pid in (1, 2, 3):
            mark_track_done(self.ledger, "fighter:Luigi", pid)
        track_phase(self.ledger, "fighter:Luigi", 3)["evidence"].append(
            {"level": "real-run", "what": "Luigi's lab saves backed up", "ref": "um backup list: luigi"})
        self.add_kb_task(["fighter:Luigi"], "running", tid="T-luigi-run", phase=5,
                         implementer="agent:luigi", attempts=1, launches_game=True)
        out = self.assertRejected({"launches_game"})
        self.assertIn("phase 3 (lab) is in_progress, not done", out)
        track_phase(self.ledger, "fighter:Luigi", 3)["status"] = "in_progress"
        task(self.ledger, "T-luigi-run")["phase"] = 3
        out = self.assertRejected({"launches_game"})
        self.assertIn("phase 3 has no real-run evidence of a backup", out)

    def test_a_track_task_may_launch_the_game_once_core_lab_is_done(self):
        self.ledger = complete_ledger()
        for pid in range(3, 11):  # Luigi's own lab phase is pending: the lab is core's
            track_phase(self.ledger, "fighter:Luigi", pid).update(status="pending", deliverables=[], evidence=[])
        self.add_kb_task(["fighter:Luigi"], "running", tid="T-luigi-run", phase=5,
                         implementer="agent:luigi", attempts=1, launches_game=True)
        self.assertAccepted()

    def test_an_unknown_track_id_in_a_task_is_rejected(self):
        # A task left with no valid track counts in core, whose phase 1 is done: open work never vanishes.
        for value in (["fighter:luigi"], ["fighter:Luigi "], ["Luigi"], ["fighter:Dr Mario"], ["component:hud"],
                      ["component:Sounds"], ["fighter:Luigi\n"], ["core "], [""], [7], [None], [["fighter:Luigi"]]):
            with self.subTest(value=value):
                self.ledger = with_tracks(valid_ledger())
                self.add_kb_task(value)
                out = self.assertRejected({"integrity", "open_tasks"})
                self.assertIn("is not a track id", out)
        for value in ("fighter:Luigi", [], {}, None):
            with self.subTest(value=value):
                self.ledger = with_tracks(valid_ledger())
                self.add_kb_task(None)["tracks"] = value
                out = self.assertRejected({"integrity", "open_tasks"})
                self.assertIn("'tracks' must be a non-empty list of track ids", out)
        for value, snippet in ((["fighter:Luigi", "fighter:Luigi"], "is repeated"),
                               (["fighter:Luigi", "fighter:Luigi2"], "is not a track id")):
            with self.subTest(value=value):
                self.ledger = with_tracks(valid_ledger())
                self.add_kb_task(value)
                self.assertIn(snippet, self.assertRejected({"integrity"}))

    def test_a_task_track_must_exist_in_ledger_tracks(self):
        self.ledger = valid_ledger()  # a ledger from before the tracks: core only
        self.add_kb_task(["fighter:Luigi"], phase=4)
        self.assertIn("'fighter:Luigi' is not in ledger.tracks", self.assertRejected({"integrity"}))
        task(self.ledger, "T-kb")["tracks"] = ["core"]
        self.assertAccepted()

    def test_phase_0_is_core_only(self):
        for value in (["fighter:Luigi"], ["core", "component:HUD"]):
            with self.subTest(value=value):
                self.ledger = with_tracks(valid_ledger())
                self.add_kb_task(value, "blocked", phase=0)
                self.assertIn("is core's (intake)", self.assertRejected({"integrity"}))

    def test_tracks_section_whitelist(self):
        def phase_of(l, pid=1, tid="fighter:Roy"):
            return track_phase(l, tid, pid)
        cases = (
            (lambda l: l.update(tracks={"fighter:Luigi": {}}), "'tracks' must be a list"),
            (lambda l: l["tracks"].pop(0), "tracks missing: ['fighter:Dr. Mario']"),
            (lambda l: l["tracks"].append(_track("fighter:Roy")), "duplicate track"),
            (lambda l: l["tracks"].append(_track("core")), "is not a track id"),
            (lambda l: track(l, "fighter:Mr. Game & Watch").update(id="fighter:Mr. Game and Watch"),
             "is not a track id"),
            (lambda l: l["tracks"].append("fighter:Roy"), "entry must be an object"),
            (lambda l: track(l, "component:HUD").update(status="done"), "unknown keys ['status']"),
            (lambda l: track(l, "component:HUD").pop("phases"), "missing keys ['phases']"),
            (lambda l: track(l, "component:HUD").update(phases={}), "'phases' must be a list"),
            (lambda l: track(l, "fighter:Roy")["phases"].pop(), "phases missing: [10]"),
            (lambda l: track(l, "fighter:Roy")["phases"].append({"id": 0, "status": "pending"}),
             "phase 0, intake, is core's"),
            (lambda l: track(l, "fighter:Roy")["phases"].append({"id": 11, "status": "pending"}), "got 11"),
            (lambda l: phase_of(l).update(id="1"), "got '1'"),
            (lambda l: phase_of(l).update(id=True), "got True"),
            (lambda l: track(l, "fighter:Roy")["phases"].append({"id": 3, "status": "pending"}), "duplicate phase"),
            (lambda l: track(l, "fighter:Roy")["phases"].append("pending"), "entry must be an object"),
            (lambda l: phase_of(l).update(verified=True), "unknown keys ['verified']"),
            (lambda l: phase_of(l).update(Status="done"), "unknown keys ['Status']"),
            (lambda l: phase_of(l).pop("status"), "missing keys ['status']"),
            (lambda l: phase_of(l).update(status="Done"), "'status' is 'Done'"),
            (lambda l: phase_of(l).update(evidence=[{"level": "vibes", "ref": "x"}]), "level 'vibes'"),
            (lambda l: phase_of(l).update(evidence=[{"level": "real-run", "ref": "\u3164"}]),
             "needs a non-empty 'ref'"),
            (lambda l: phase_of(l).update(deliverables=[{"path": "docs/*.md"}]), "is a glob pattern"),
            (lambda l: phase_of(l).update(required_tasks=[3]), "must be a task id"),
            (lambda l: phase_of(l).update(required_tasks=["T-ghost"]), "references unknown task 'T-ghost'"),
            (lambda l: phase_of(l).update(evidence="x"), "'evidence' must be a list"),
        )
        for i, (edit, snippet) in enumerate(cases):
            with self.subTest(case=i, expect=snippet):
                self.ledger = with_tracks(valid_ledger())
                edit(self.ledger)
                self.assertIn(snippet, self.assertRejected({"integrity"}))


class GateTracks(GateTestCase):
    """The gate needs every phase 1-10 of the 32 tracks done, read from the raw ledger in exact forms."""

    def test_complete_ledger_has_every_track_done(self):
        self.assertEqual([t["id"] for t in self.ledger["tracks"]], TRACK_IDS)
        self.assertGateOpen()

    def test_a_ledger_without_tracks_keeps_the_gate_closed(self):
        del self.ledger["tracks"]
        self.assertGateClosed({"tracks"}, "ledger.tracks is missing")
        for value in ({}, "all done", None):
            with self.subTest(value=value):
                self.ledger["tracks"] = value
                self.assertGateClosed({"rules", "tracks"}, "ledger.tracks is ")

    def test_a_missing_extra_or_duplicated_track_closes_the_gate(self):
        edits = (
            (lambda l: l["tracks"].pop(1), "track 'fighter:Mario' is missing"),
            (lambda l: l["tracks"].append(copy.deepcopy(track(l, "fighter:Roy"))), "track 'fighter:Roy' appears 2 times"),
            (lambda l: track(l, "fighter:Luigi").update(id="fighter:luigi"), "unexpected tracks ['fighter:luigi']"),
            (lambda l: l["tracks"].append(_track("core", "done")), "unexpected tracks ['core']"),
            (lambda l: l["tracks"].append(_track("component:minimap", "done")), "unexpected tracks"),
            (lambda l: l["tracks"].append("fighter:Roy"), "unexpected tracks"),
            (lambda l: track(l, "component:camera").update(extra="x"), "component:camera: unknown keys ['extra']"),
            (lambda l: track(l, "component:camera").update(phases="all"), "component:camera: phases is not a list"),
        )
        for i, (edit, snippet) in enumerate(edits):
            with self.subTest(case=i, expect=snippet):
                self.ledger = complete_ledger()
                edit(self.ledger)
                self.assertGateClosed({"rules", "tracks"}, snippet)

    def test_a_track_phase_not_done_closes_the_gate(self):
        # Each status below obeys every rule at phase 10, so only the gate's own read closes it.
        for tid, status in (("fighter:Roy", "in_progress"), ("fighter:Mr. Game & Watch", "pending"),
                            ("component:HUD", "failed"), ("component:blast_zones", "blocked")):
            with self.subTest(track=tid, status=status):
                self.ledger = complete_ledger()
                track_phase(self.ledger, tid, 10)["status"] = status
                self.assertGateClosed({"tracks"}, f"{tid}: phases not done: 10 ({status!r})")

    def test_a_missing_repeated_or_malformed_track_phase_closes_the_gate(self):
        edits = (
            (lambda p: p.pop(), "phases must be 1-10 once each; wrong: 10"),
            (lambda p: p.append({"id": 0, "status": "done"}), "wrong: 0"),
            (lambda p: p.append(dict(p[2])), "wrong: 3"),
            (lambda p: p.append({"id": "4", "status": "done"}), "wrong: {'id': '4', 'status': 'done'}"),
            (lambda p: p[4].update(status="Done"), "phases not done: 5 ('Done')"),
            (lambda p: p[4].update(note="ok"), "phase 5: unknown keys ['note']"),
            (lambda p: p[4].pop("status"), "phase 5: missing keys ['status']"),
        )
        for i, (edit, snippet) in enumerate(edits):
            with self.subTest(case=i, expect=snippet):
                self.ledger = complete_ledger()
                edit(track(self.ledger, "component:sounds")["phases"])
                self.assertGateClosed({"rules", "tracks"}, "component:sounds", snippet)

    def test_a_task_with_an_unknown_track_id_closes_the_gate(self):
        for value in (["fighter:Luigi "], ["Luigi"], ["fighter:Luigi", "fighter:Luigi"], [], "fighter:Luigi",
                      None, ["core", 1], [["core"]]):
            with self.subTest(value=value):
                self.ledger = complete_ledger()
                self.add_task("T-x", "blocked", tracks=value)
                self.assertGateClosed({"rules", "tracks"}, "task tracks that are not a non-empty list")
        self.ledger = complete_ledger()
        self.add_task("T-x", "blocked", tracks=["core", "component:HUD", "fighter:Mr. Game & Watch"])
        self.assertGateOpen()


if __name__ == "__main__":
    unittest.main()
