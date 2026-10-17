# ans-ui UI tests (no game)

First build with the workspace tools/build.ps1 into product-builds/ans-ui.
Copy UiTests.cs and ui.csproj into product-builds/ans-ui/tests/ui, then run there:

```
dotnet run --project ui.csproj -c Release
dotnet run --project ui.csproj -c Release -- control
```

Expected: 349/349 and exit 0. `-- control` (the whole change set removed: the f73ff0c gate, no menu protection, no arrow filter...) exits 1 with 131 failures;
`-- control2` (only round 3 removed, i.e. the round 2 gate and ForwardStart) exits 1 with 48 failures, all of them round 3; `-- control3` (round 3 as first
written: typing blocks Start -> pause but nothing waits for a release) exits 1 with 18 failures, all of them about the release wait.
Round 2 (row 8) adds: the join gate with the reviewer's neutral-while-unfocused sequence, the real `ControllerJoinGate.Allowed` condition
(each of its 15 flags, the four typing ones included, switches it off on its own) and a wiring check that reads `GamepadCapture.cs` from the
source mirror the private build leaves in `../../MeleeTerraria` (or `-- src=<root>` / env `MELEE_SOURCE_ROOT`) and requires every named
argument of the `Allowed(...)` call to read the flag it stands for. In `control` mode the same sequences run on a copy of the f73ff0c gate and
expression, and the wiring check sees one flag dropped: those checks must fail.
Round 3 (question 114) adds: the inventory (Main.playerInventory), a talking NPC (LocalPlayer.talkNPC >= 0) and the NPC dialogue text
(Main.npcChatText) as three more `Allowed` flags (18 in all), each tested alone, with the pad plugged in before or during the window, with Start
still held when the window closes, and in combination; `ControllerJoinGate.PauseStartForwarded` (Start -> pause menu does nothing while
typing); and the wiring check reads both calls in GamepadCapture.cs with a parenthesis-aware reader (every named argument, no extra one, the
pause condition inside ForwardStart before the MapFull write and followed by `return;`). In `control2` the caller loses the three new
arguments and the pause condition, and `Allowed` ignores the three new flags.
Round 3 edge: `PauseStartGate` (Start -> pause) forwards nothing while typing and, after typing, nothing until a focused frame has shown Start released
(a Start held from while typing never opens the pause menu; unfocused neutral frames are no release; a world change resets it). `PauseRelease()` runs the
real gate through every typing flag, flicker, chained typing states, focus loss and reset; the wiring check requires `PauseGate.Step(forwardable:
PauseStartForwarded(...), startHeld: start != 0, focused: ...)` inside SkipWhileCaptured after the Start mask, `if (!_pauseStartOpen) return;` before the
MapFull write in ForwardStart, and PauseGate.Reset() wherever Join.Reset() is called.
The project references the private build via ../../MeleeTerraria/bin/Debug/net8.0/MeleeTerraria.dll.
Tests use real menu/model code and read IfAll.usd from TERRASMASH_FILES only. No game, graphics or audio device.
Config regression and negative controls: source/tools/damage/run_private.py --work <private-build>/tests.
For copied real configs, isolate config.csproj, ConfigTests.cs and ConfigStubs.cs in tests/config-real after that runner
has replaced project source paths; run from that directory with `-- real <private-build>/tests/user-configs-copy`.
This isolates its bin/obj from the other test projects. Never give the test host the original ModConfigs folder.
