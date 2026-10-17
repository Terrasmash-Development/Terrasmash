# Engine bench: check a new `melee_core.dll` with one command

Two commands, run in **Git Bash on Windows** (the hosts are Windows programs; only the C compiler is reached through
WSL). Neither launches Terraria, tModLoader or Dolphin, and nothing is downloaded.

| Command | What it answers | Time |
|---|---|---|
| `run_bench.sh <dll> [--ref <dll>]` | Does the DLL still play the 29 real-Melee recordings frame for frame, and is it byte-identical to the reference DLL? | about 25 s |
| `run_soak.sh <dll> [--minutes N] [--seed S]` | Does it survive random matches of 2 to 4 fighters among the 26 (crashes, NaN, non-determinism, rollback)? | N minutes (default 10) |

Exit code: 0 = PASS, 1 = FAIL (the report names the recording / match), 2 = the tool could not run (missing file, not a DLL,
bad option). A DLL that does not load, has another ABI or lacks a required export is a FAIL (1): the report says which.
(`Bench.cs` / `bench.csproj` in this folder are a different, older tool: the C# movement bench, `dotnet run`.)

```bash
cd "<mod>/tools/bench"
bash run_bench.sh '<melee_core.dll>'                       # the reference against itself: 29/29
bash run_soak.sh  '<melee_core.dll>' --minutes 10
```

Long runs go in ONE background command that does everything and exits by itself (workflow/RULES.md section 4); read the
report afterwards (`<work>/runs/dut-<md5>/report.txt`, `<work>/soak/<md5>-s<seed>/report.txt`).

## run_bench.sh

For each of the 29 recordings (27 in `MELEE_TRUTH_DIR` + the free-form matches D726 and D914) it runs the DLL twice, with the
match camera (`mtb_set_stage_camera`) and without it, and then:

1. **Truth**: both slots against the real game, 14 fields bit for bit on every frame. `ENTERA` = every frame equal;
   otherwise `FALLA <first failing frame>` with the field and the ULP distance. Reported as slots `x/58` and recordings `y/29`.
2. **Reference**: the CSV (both slots, every frame), the item records + seed (`.items`) and the seed after every step
   (`.side`, neutral steps included) must be **byte-identical** to the same run of the reference DLL. The camera readout is
   compared too but only reported (`--strict-cam` makes it a failure).

Verdict `PASS` needs: every run finishes, no step returns `rc != 0`, no DLL exception, no truth slot worse than the reference's
(with `--no-ref`: every slot `ENTERA`), and 29/29 byte-identical (`--allow-diff` accepts differences, e.g. for a DLL that is
meant to change behaviour). Fewer than 29 recordings on disk is a failure (`--allow-missing`).

Details that matter: P2 idles through the whole recording, so the number of neutral steps before it starts is **calibrated per
recording** with the reference DLL (the bench's `ncal`); the stage (Final Destination collision, stage points and camera block)
is read from the user's `GrNLa.dat`; POPO starts at stage point 0. The reference runs are cached per DLL md5.

Other options: `--no-ref`, `--only MARIO,KIRBY`, `--jobs N`, `--work DIR`.

What the modes do NOT check (a PASS in them is not the standard check):

* `--no-ref`: the items, the item seeds and the per-step seed are not compared with anything; only the 14 fields against the
  truth, plus the exports the bench uses (`mtb_read_items`, the camera API).
* `--allow-diff`: every byte difference against the reference is accepted; what still fails is the truth (14 fields), the
  RNG against the truth (the seed at each slot's pre-frame update must match the real game at least as often as the reference's),
  a missing export and a run that does not finish.
* The camera readout (`.camrd`) is informational unless `--strict-cam`; a DUT without the camera API fails anyway (missing export).
* The DUT must export everything the reference exports, so that the bench cannot run silently without a function. An older DLL
  checked against a newer reference therefore FAILS with `the DUT lacks exports that the reference has`; give it a reference of its
  own generation (`--ref <older-melee_core.dll>` for a DLL that predates the lava / audio exports).
* The report's first two lines name the DUT and the reference (path and md5).

## run_soak.sh

Random matches of 2 to 4 fighters (repeats allowed; the first fighter of match *i* walks the roster, so all 26 appear within the
first 26 matches), time / 4-stock / stamina rules (50 / 38 / 12 %; time only if the DLL has no `mtb_set_match`), pads from a
seeded generator (walks, jumps, tilts, smashes, specials, shield, grab, Kirby inhale/swallow, recoveries off stage). Each match
runs twice:

* **P0**: plain calls.
* **P1**: before every step 64 KB of junk below the stack pointer, junk in xmm0-15 / rax / r10 / r11 and another heap layout;
  plus a **rollback check every ~600 steps**: snapshot (the DLL's `__melee_data` / `__melee_bss` statics + the arena), K real
  steps, image A, restore, K steps with *different* pads, restore, the real K steps again, image C; A and C and the K per-step
  hashes must be identical.

P0 and P1 per-step state hashes (all fighters, all items, the seed, the match data) must be equal. If not, P0 runs again to tell
a DLL that is not deterministic at all (P0 != P0B) from one that depends on stack / register / heap garbage or on the rollback.
The report counts **crashes** (`MTB_E_CRASH`/`PANIC`/`FAULTED` with the DLL's message, unhandled exceptions, processes that
died), **non-finite** values (`MTB_E_NONFINITE` and NaN/Inf in the read-back state), **non-determinism**, **rollback
differences** and setup problems, plus coverage (fighters, KOs by kind, Kirby copy abilities, item kinds). `--scan N` adds a
heap-pointer scan of the rollback state (informational). Same seed = same match list.

Options: `--minutes N`, `--seed S`, `--steps N` (36000 = 10 game minutes per match), `--jobs N`, `--rb N`, `--work DIR`.
Each dirty process holds about 400 MB; lower `--jobs` on a small machine, and never run two soaks at once (with 14 jobs each
they can exhaust the Windows commit limit; the matches then fail with setup problems).

The rollback check needs the DLL's COFF symbols `__melee_data_*` / `__melee_bss_*`: do not strip the DLL. Without them the
soak fails with `rollback NOT checked` (`--rb 0` accepts that on purpose). The soak host checks the ABI like the bench host.
Same seed = same match list and the same per-match hashes; the NUMBER of matches depends on the wall clock, so two reports
of the same DLL differ in their counts.

## Configuration

Environment variables, or a `bench.conf` next to the scripts (see `bench.conf.example`). A Windows path or an MSYS path both work. Unset means the bench stops.

| Variable | Default | |
|---|---|---|
| `MELEE_FILES` | empty | the game's extracted files (`GrNLa.dat`, `PlCo.dat`, `Pl*.dat`...) |
| `MELEE_TRUTH_DIR` | empty | `<NAME>.slp` + `<NAME>.meta.json` (`arm_frame`) of the 27 recordings |
| `MELEE_SLP_D726`, `MELEE_SLP_D914` | empty | the two free-form matches |
| `MELEE_REF_DLL` | empty | reference DLL, read only, copied to the work dir |
| `MELEE_BENCH_WORK` | `%TEMP%\melee-bench` | derived data and outputs; never inside the mod |
| `MELEE_BENCH_JOBS` | cores - 2 | parallel host processes |
| `MTB_H_DIR` | `host/` | folder with the `mtb.h` the hosts are built against |
| `MELEE_WSL_DISTRO`, `MELEE_MINGW_CC` | `Ubuntu-24.04`, `x86_64-w64-mingw32-gcc` | where the hosts are compiled |

Requirements: Git Bash, Python 3 (`python`), WSL with `gcc-mingw-w64-x86-64`. Everything derived from the game (inputs, truth,
collision, stage points, camera block) is generated into the work directory from the user's own files; the repository holds
code only.

## Files

* `host/bench_host.c`: recording host. `probe` (calibration) and `run` (CSV, items, seed, camera readout), written from `mtb.h`.
* `host/soak_host.c`: random-match host with the dirty-stack perturbation and the rollback check.
* `host/mtb.h`: the DLL's C API (v2.12). The API is additive; if a newer DLL changes a struct size the host stops with
  `ABI mismatch`: copy the DLL's own `mtb.h` here (or set `MTB_H_DIR`).
* `py/bench_tool.py`: `.slp` reader, truth, `GrNLa.dat` reader, calibration, report, PE exports/symbols.
  `py/soak_tool.py`: job generator and soak report.
* `run_bench.sh`, `run_soak.sh`, `bench_job.sh`, `soak_job.sh`, `common.sh`.

## What a green run does not prove

It is the engine DLL driven by a synthetic host on Final Destination, two fighters for the truth and up to four for the soak. It
says nothing about Terraria, tModLoader, the C# bridge, drawing, input or feel.
