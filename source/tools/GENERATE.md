# Generated tables (for Setup-Terrasmash.bat)

Run these from the mod `source` directory, after the player's disc has been extracted into the data root `files\` folder. The C# table generators emit `*.g.cs` files next to their committed stubs; combat data is runtime JSON under the data root. `.gitignore` already ignores `*.g.cs`. A tree without those files still compiles: the stubs find nothing, the C# fallback stays off, and one log line says to run Setup-Terrasmash.bat.

The generators below are the ones in this tree. Do not commit their output. Do not paste the generated numbers into a committed file.

## Shared fighter constants

`tools/gen_common.py` writes class `MeleeCommonData` (the stub looks up `MeleeTerraria.Common.Combat.MeleeCommonData`):

```
python tools/gen_common.py <PlCo.dat> --out Common/Combat/MeleeCommon.g.cs
```

Optional checks from the same usage comment: `--truth melee_truth.jsonl` and `--poke 0x278=0` (the poke is a test that must fail).

## Mario moves, actions, clips

The stubs are Mario-only. The generators take a fighter name and stay generic. Land the redirect next to the stub.

```
python tools/gen_moves.py <moves_all.json> <anims-dir> <Fighter.glb> Mario > Common/Moves/MarioMoves.g.cs
python tools/gen_actions.py <moves_all.json> <anims-dir> <Fighter.glb> Mario > Common/Moves/MarioActions.g.cs
python tools/gen_clips.py <frames.json> <anims-dir> Mario > Common/Fighters/MarioClips.g.cs
```

Emitted classes: `MarioMovesData`, `MarioActionsData`, `MarioClipsData`. Each exposes `public static readonly ... All`. `MarioMovesData` also exposes `public const float ModelHeight`.

## Mario attributes

There is no AttrCli in this source tree. The only invocation written down is in MODLOG.md (excluded from the publish scan): `AttrCli Pl<XX>.dat attrs.json`, then the old note said to paste the result into a Fighter subclass. Do not paste. The committed stub expects a generated file:

- path: `Common/Fighters/Mario.g.cs`
- namespace: `MeleeTerraria.Common.Fighters`
- class: `MarioData`
- method: `public static FighterAttributes Create()` with no arguments

The exact AttrCli flags beyond that MODLOG line are unknown. Setup should produce that `.g.cs` from the player's `PlPr.dat` and must not commit the json or the numbers.

## Combat data root (bury, port colours, NPC sleep)

Setup executes this command from the `source` directory. A line that starts with
`python` runs with the Python that Setup found (`py -3` or `python`), not through
`cmd.exe`, so paths with accents or spaces and a `python` that is only the Microsoft
Store shortcut are not a problem. Setup shows the output of the line and stops that
step, with the exit code, when it fails. It reads common combat
values, particle commands, sleep scripts and the start animation from the player's
archives. It writes a complete recipe matching CombatDiscData's sleep keys.
Unsupported or corrupt archives fail without replacing the previous output.

```
python {source}/tools/gen_combat_data.py --plco {files}/PlCo.dat --efco {files}/EfCoData.dat --fighter {files}/PlPr.dat --animations {files}/PlPrAJ.dat --out {root}/combat/combat.json
```

Missing combat data shows the setup notice and disables the affected feature.
Guard shields use the converted effect bank; counter collision bubbles are not
used as Guard visuals.

## Lab action names

Not a disc table. `tools/gen_libmelee_names.py` asks the installed libmelee (`pip install melee`, the same package `tools/melee_trace.py` documents) for `melee.Action(id).name`, ids 0..397, and writes null where the enum has no name. The C# fallback does not read this file. If it is missing, the lab trace says `UNKNOWN_ANIMATION` and logs once.

```
python tools/gen_libmelee_names.py --out Common/Debug/EngineTrace.Names.g.cs <developer only: needs pip install melee>
```

Class `EngineTraceNames`, field `LibmeleeNames`.

## UI and stage layout

Re-run these into the folder the config already points at (the same `--disc` and `--out` as the existing pngs). Each converter writes its new JSON beside those pngs. A measurement that fails is omitted; the converter does not write a backup number. `--out` must stay outside the mod source.

`TERRASMASH_HSDRAW` must point at `HSDRaw.dll`, or pass `-p:HsdRaw=<HSDRaw.dll>`. Pass `--dol <dol>` when `main.dol` is not `<disc>/main.dol`, `<disc>/sys/main.dol`, or `<disc>/../sys/main.dol`. `TERRASMASH_DOL` is the same override.

```
dotnet run --project tools/css_convert/CssConvert.csproj -p:HsdRaw=<HSDRaw.dll> -- --disc <disc> --out <out> --dol <dol>
dotnet run --project tools/hud_convert/HudConvert.csproj -p:HsdRaw=<HSDRaw.dll> -- --disc <disc> --out <out> --dol <dol>
dotnet run --project tools/sss_convert/SssConvert.csproj -p:HsdRaw=<HSDRaw.dll> -- --disc <disc> --out <out>
dotnet run --project tools/result_convert/ResultConvert.csproj -p:HsdRaw=<HSDRaw.dll> -- --disc <disc> --out <out> --dol <dol>
```

`CssConvert` writes `css_geometry.json`. `HudConvert` writes `player_tag.json` and `magnifier_math.json`. `SssConvert` writes `stage_select.json` and `final_destination.json` (from GrNLa.dat's coll_data and map_head; no `--dol` needed). `ResultConvert` writes `results_camera.json` and fills each pose bake from that same DOL walk. Omit `--dol` when one of the three paths above already finds `main.dol`.
