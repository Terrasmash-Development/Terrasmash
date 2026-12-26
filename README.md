# Terrasmash — Super Smash Bros. Melee's engine inside Terraria

**Terrasmash** (mod name in tModLoader: *Melee Terraria*) is an unofficial, free tModLoader mod that runs the
decompiled engine of *Super Smash Bros. Melee* inside Terraria. You play as a real Melee fighter — Melee's own
physics, attacks, hitboxes, knockback and percent — and fight Terraria's enemies and bosses, or your friends,
in your Terraria world.

> 🇪🇸 [Leer en español](README.es.md)

---

> [!IMPORTANT]
> ## You must own a legitimate copy of the game
> To play, you need **your own legitimate copy of *Super Smash Bros. Melee*** for the Nintendo GameCube
> (**NTSC-U, version 1.02**) and you must **dump the disc yourself** from hardware you own.
>
> - This project **does not include, share or link to** any disc image, ROM, ISO or game file — and never will.
> - **Do not ask** for them in issues, discussions or chats, and do not post links to them. Such posts will be removed.
> - No support is given to anyone using a copy they do not legitimately own. We do not condone piracy.
>
> You also need *Terraria* and *tModLoader* (Steam).

> [!WARNING]
> ## Play in a separate world — not your main world
> **We strongly recommend playing Terrasmash in a new or copied world, or on a custom map made for it — never in
> the world where your real progress is.** Terrasmash mode leaves the world clock alone. Stock, Time, Stamina and
> Boss Rush, once the arena anchor is placed, can build and remove arenas, move your spawn point, pause the clock,
> despawn hostile enemies inside the arena and, in Boss Rush, summon bosses. Arena tiles are written back when the
> fight ends, on *Save & Exit*, or on the next load after a crash — but a power cut during a save, or flags that
> belong to another mod, can still leave changes behind.
> See [Why a separate world?](#why-a-separate-world) below. **Back up your worlds.**

---

## Status

**Early-access beta** (mod version 0.1.0, *beta v2.2*). One Terraria session on one PC, with up to four local players
on their own controllers. Expect bugs. Online play does not work yet.

## Known bugs

- **Bowser's running animation** is glitched.
- **Clothes and hair with physics** can sometimes move erratically.
- **Nana** (the Ice Climbers' partner) disappears in Terrasmash mode if she goes off screen.

## How it works

- Melee's game code (from the community decompilation, built with [melee-pc](https://github.com/999sian/melee-pc))
  runs as a native library, `melee_core.dll`, loaded by the mod. Each Terraria tick runs one Melee frame
  (both games run at 60 fps).
- Your Terraria character becomes a Melee fighter (all **26** Melee fighters), drawn with Melee's 3D model and
  controlled with Melee's rules: percent, knockback, hitstun, shields, grabs, recovery, stocks or stamina.
- Your attacks hit Terraria enemies and bosses through a **hit bridge**; their attacks hurt your fighter.
- The engine and all game data come from **your own disc**, on your own PC: the mod never contains Nintendo's code,
  models, sounds or music. You build `melee_core.dll` yourself (see [Installation](#installation)).
- When you enter a world (single player), Melee's mode menu opens. Pick the mode and the rules, then your fighter.

> [!IMPORTANT]
> **ATTENTION — the mouse cursor:** while you play as a Melee fighter, the Melee engine takes the mouse cursor.
> Press **F8** (*Melee UI cursor*, rebindable in Terraria's Controls) to get the cursor back for menus, the inventory
> or the map, and press it again to return control to your fighter.

> [!TIP]
> **Recommended for Terrasmash mode:** use a cheat mod such as *Cheat Sheet* or *HERO's Mod* to spawn enemies and
> bosses wherever you want to fight.

## Game modes

| Mode | Where | Rules |
|---|---|---|
| **Terrasmash** | Your open Terraria world | An endless battle in your world. 150 HP, no stocks, no time limit, no match end: when a fighter is KO'd they come back 3 seconds later next to the nearest player still standing, or near the world spawn when nobody is (never Terraria's death screen). With two or more players, leaving the shared camera view can also KO a fighter (on by default). Optional: KO by percent, and *Cheats* (infinite air jumps, immunity to Terraria). |
| **Melee — Stock** | Arena (anchor) | Classic Smash: *N* stocks (default 4), KO by flying past the blast zones. |
| **Melee — Time** | Arena (anchor) | Score KOs until the clock ends (default 2 minutes). The same stock count still applies (default 4): losing every stock also puts that fighter out. |
| **Special Melee — Stamina** | Arena (anchor) | 150 HP, one life: the match ends when one fighter is left. |
| **Special Melee — Boss Rush** | Arena (anchor) | Bosses you pick, from King Slime through the Moon Lord, plus mod bosses (the Wall of Flesh and event bosses are not in the list). Stock or Stamina rules, 1–9 lives (default 3; by default all lives come back after each boss), rounds with *Ready… GO!*, your choice of Smash songs, a results screen at the end. |

- **Stages:** the stage select (every mode except Terrasmash) offers **Big Battlefield** (Smash Ultimate's 8-player layout: a
  longer deck with six pass-through platforms; this mod still has four players), **Final Destination**, built in empty
  sky, or **the terrain under your feet**. Zoom the map with the right stick, move one tile at a time with the D-pad and
  pick the **time of day** (day / night) with Xbox **X**. On keyboard and mouse: arrows or WASD move, the mouse wheel or
  Page Up / Page Down zoom, **V** is the time of day, **F** switches between the two stages and the terrain (on a controller, the button the screen's hint names), X / Space / Enter or a click confirm, Z / Backspace go back. While a boss fight is on, a blinking red warning over the map
  says so and no stage can be placed until it ends. The fast anchor never builds a stage (see below).
- **CPUs:** in Stock, Time and Stamina, CPU players use **Melee's own AI**, with a **level slider (1–9)** in the
  character select, just like Melee. Terrasmash and Boss Rush have no CPU players
  by default (see the next point and *3. Experimental* in the options).
- **Play as your own Terrarian (experimental):** P1 can pick the Terrarian on the character select and keep their real
  character, weapons and armor. To fight Melee fighters with it, press **X** (or click) on the *PvP OFF* notice (in Terrasmash, **X** again turns it off), or turn
  on *3. Experimental → PvP with the Terrarian*. Then your weapons hit the fighters and their attacks, grabs and throws
  hit you, in **Terrasmash** and **Stock**, against people on the same PC or CPUs (level 1–9). Reflectors (Fox, Falco, Zelda) send your shots back at you, and Ness and Mr. Game & Watch absorb them (not every shot: explosives and summons are left alone, homing shots are not reflected, and modded shots are only absorbed if they are magic). These CPUs use a simpler
  AI made for this mod, not Melee's. After one of your hits a fighter blinks and can't be hit by Terraria attacks for 2
  seconds, the same rule as with enemies; people and CPUs can also block you with their shield. While a fighter holds you, you
  can only struggle free by tapping jump. Off by default, single player worlds only. After a Stock match you get back the
  health, mana and position you had; ammo and consumables you used are spent.
- **Teams:** team battle is available in every mode. Boss Rush opens with everyone on the same team, against the bosses.
- **Results:** Stock, Time, Stamina and Boss Rush end with *GAME!* / *TIME!*, a victory pose and Melee's results
  panels. Terrasmash never ends.
- **Custom Rules:** stocks, time limit, friendly fire and more.

## The arena anchor (G / Select / Insert)

| Input | What it does |
|---|---|
| **Insert** (keyboard, rebindable: *Fast anchor*) | In Terrasmash mode, places or removes the arena anchor at once (**fast anchor**). |
| **Hold Select** for half a second (controller) | In Terrasmash mode, places or removes the arena anchor at once (fast anchor). |
| **Tap Select** or press **G** | Does what *Main menu button behavior* says (below); by default, opens the Terrasmash pause menu. |

- **Fast anchor** (Terrasmash mode only): a Stock fight starts at once, **right where your character is standing**, together with the other
  participants: Final Destination's blast zones, camera limits and respawn points are centred on that spot and the other
  fighters appear on its spawn points. No tiles are built.
- **Main menu button behavior** (*Options → 1. General – Controls*): **Pause menu** (default) — G / Select pause the game
  and open the Terrasmash pause menu (*Main screen*, *Back to character selection*, *Fast anchor*, *Start boss fight here*,
  *Melee settings*, *Cheats*, *Save and exit*; *Fast anchor* and *Cheats* only in Terrasmash mode). **Main menu** — G /
  Select ask *"Are you sure you want to go back to main menu?"*; **Yes** opens the Terrasmash Main Menu (Terrasmash, Melee,
  Special Melee, Custom Rules, Controllers), where you pick the mode again. **Fast anchor** — G / Select place or remove
  the anchor at once, like Insert (Terrasmash mode only).
- With no controller connected and *Enable keyboard controls for Melee fighter* turned off, an on-screen notice tells you
  how to control your fighter.
- Placing the anchor again removes it. When an arena is removed, every tile is written back exactly as it was and your
  spawn point is restored. Arenas are also removed before the world is saved on *Save & Exit*.
- *Go back to Terrasmash Main Menu*, in Terraria's in-game settings window, opens that menu without asking.

## Aim assist

Characters that throw projectiles (Mario's fireball, Fox's and Falco's lasers, Link's arrows and boomerang, Samus's
missiles and charge shot, Pikachu's jolts, Ness's PK Fire, Sheik's needles, Peach's turnips, Kirby's copies of them, and
more) can fire **toward a marked target**.

| Controller (D-pad) | Keyboard | Action |
|---|---|---|
| **Down** (tap) | **O** | Turn Auto Aim on (marks the best enemy on screen) / off |
| **Left / Right** | **U / P** | Move the mark to the next enemy to the left / right |
| **Down** (hold 1 s) | **O** (hold 1 s, keyboard player) | Turn **Auto Aim Assist Mode** on/off for that player |

- **Auto Aim is off in every new world:** tap D-pad Down (or O) to turn it on. Your projectiles fly toward the marked
  enemy when launched, and you can move the mark with D-pad Left / Right (U / P on the keyboard).
- **Auto Aim Assist Mode — ON by default:** while Auto Aim is on, it keeps an enemy marked by itself, switching to another
  when the marked one dies or leaves the screen. Hold D-pad Down for one second to turn this mode off or on (per player;
  remembered with your character). The mode never changes by itself.
- *Turn toward target when firing* (on by default) makes your fighter face the target when a special move fires — only
  while that player's Auto Aim Assist Mode is on. Hiding the marker does not disable aiming. Options: *1. General – Aim*.

## Controls

**Controller (recommended, up to 4):** left stick move, right stick C-stick, LT/RT shield (L/R), Start pause, Select =
pause menu / arena anchor (see above). Default face-button layout is Nintendo/Switch style: Xbox **B** = A (attack), Xbox
**A** = B (special), **X/Y** jump, **LB/RB** grab (Z). Switch between the Nintendo and Xbox layouts in
*Options → 1. General – Controls*; menu button hints follow the layout you pick.

Open **Controllers** in the Melee mode menu and press **A** (or **LB + RB**) on each controller to take a player slot. If a
controller does nothing, click **Configure controllers** with the mouse, pick it and follow the steps.

| Controller | How to connect | What to expect |
|---|---|---|
| Xbox 360 / One / Series, and PC pads with an "X" (XInput) mode | USB, wireless receiver or Bluetooth | Works without setup |
| PlayStation 4 / 5 | USB or Bluetooth; Steam Input also works | Works without setup |
| Switch Pro Controller | USB or Bluetooth; Steam Input also works | Works without setup; keeps Nintendo's button letters |
| GameCube, official Nintendo adapter | Needs the WinUSB driver (installed with Zadig, as for Dolphin). Close Dolphin first; while Terraria is open with the mod, Dolphin cannot use the adapter | Four ports. The game does not install the driver; it shows a message if it is missing |
| GameCube, Mayflash adapter | Switch on the adapter in **PC** position | Press a button on the controller so its port appears |
| Other USB pads (8BitDo, GameSir, generic, retro) | USB, or the maker's own wireless | Many work at once. If not, use **Configure controllers** (you need a mouse). Saved for next time |

These were checked with simulated controllers, and in the game only with a virtual Xbox 360 one. If yours does not work, please
report its exact model.

**Keyboard:** the keyboard does **not** move your fighter unless you turn on *Enable keyboard controls for Melee fighter*
(*1. General – Controls*, off by default; see [Options](#options)). When it is on, you move with Terraria's own movement keys
(W A S D by default). The other keys (menus, anchor, aim, fighter select) always work: in menus, arrows or WASD move,
X / Space / Enter confirm and Z / Backspace go back.
Default binds, all rebindable in Terraria's Controls:

| Action | Key | Action | Key |
|---|---|---|---|
| Attack (A) | X | C-stick up / down / left / right | I / K / J / L |
| Special (B) | Z | Open fighter select | Y |
| Jump | Space | Pause menu / arena anchor | G |
| Shield | Left Ctrl | Fast anchor | Insert |
| Grab | Tab | Aim: mark / left / right | O / U / P |
| Tilt (half stick) | Left Shift | Melee UI cursor | F8 |
| | | Boss Rush: next round | N |

The chat stays quiet during play: only errors and problems are written there.

## Options

Open them from Terraria's **Settings → Mod Configuration → Melee Terraria**, or from **Melee settings** in the Terrasmash
pause menu.

*1. General:* Aim · Camera · Character Select Screen · **Cheats** (Terrasmash mode only: infinite air jumps, immunity, boss enrage, no enemy loot) · **Controls** (controller layout,
main menu button behavior, keyboard controls for the fighter) · Hit Bridge · **Volume** (one global volume for every Smash
song, 0.7 by default; stage songs are levelled to the menu song's loudness).
*2. Advanced:* Assets (paths to your files) · Damage Modes · Engine Config · Hit Bridge · Match End · Melee HUD
(can be hidden) · Melee Sound · Terrasmash.
*3. Experimental:* CPUs and enemies attacking each other, extra fighter targeting, PvP with the Terrarian.

## Why a separate world?

While its modes run, the mod really changes the world:

- **Arenas are real tiles.** Final Destination / Big Battlefield are built in empty sky; Boss Rush adds a long floor for
  ground bosses. They are removed and every cell is restored when the fight ends, on *Save & Exit*, or on the next load
  after a crash.
- **Your spawn point** is recorded and restored; you may be teleported back to it when an arena is removed.
- **Arena modes pause the world:** the clock stops, enemy spawns and invasions are held, boss/event items are blocked and
  hostile enemies inside the arena are despawned.
- **Boss Rush** summons bosses, forces midnight and shows vanilla bosses their home biome for each AI call (some mod
  bosses read a biome the mod cannot fake, so they can enrage or leave). Loot, banners,
  bestiary entries and progression flags (Hardmode, defeated bosses…) are blocked and restored — but flags private to
  other mods (e.g. Calamity's) are not all covered.
- The camera may switch your resolution to 16:9 while you play (your setting is restored on exit).

A fresh world, a copy of a world, or a custom map is the safe way to play.

## Requirements

- Windows, 64-bit. *Terraria* + *tModLoader* (built for tModLoader 2026.08).
- **Your own legitimate *Super Smash Bros. Melee* disc (NTSC-U 1.02, game ID GALE01)**, dumped by you.
- The .NET 8 SDK and Python: **Setup downloads them if your PC does not have them.** You do not need to install anything.
- A gamepad is recommended (keyboard works).
- Optional: [Boss Checklist](https://steamcommunity.com/sharedfiles/filedetails/?id=2669644269) so mod bosses follow their
  progression order in Boss Rush. Other content mods (e.g. Calamity) work in Boss Rush but some may misbehave.

## Installation

1. Install Terraria and tModLoader, and open tModLoader once. Create a **new world** for Terrasmash.
2. Dump **your own** Melee disc (NTSC-U 1.02) with your own hardware, as an uncompressed ISO or GCM (`.rvz`, `.ciso` and other compressed images do not work).
3. Download the ZIP of the latest version from **Releases** on this page (or clone the repository) and extract it to a short folder of your own. Close tModLoader and run **`Setup-Terrasmash.bat`** from that folder (below).
4. Reopen tModLoader, enable **Melee Terraria** in its Mods menu and enter your Terrasmash world: Melee's mode menu opens.

`melee_core.dll` is **never** distributed by this project, in any form — each player builds their own.

## Build it yourself

`Setup-Terrasmash.bat` prepares a private copy on your PC: the native engine, your own disc, the converted pictures, and the tModLoader mod. Nothing from the game is downloaded, and this repository does not contain a disc image, game audio, or `melee_core.dll`.

Run it from the folder you extracted or cloned, in a normal command prompt:

```
Setup-Terrasmash.bat
```

That asks where the generated files should live and, unless you pass `-Iso`, where your disc image is. Then it does everything: it extracts the disc, builds the native DLL, converts the pictures, models and sound, and creates the mod. If the image you type at that question cannot be used (not found, compressed, not NTSC-U 1.02 or the wrong size), Setup says why and asks again, up to 5 more times. A path given with `-Iso`, or one remembered from an earlier run, is not asked again: Setup stops with the reason, and you pass the right one with `-Iso`. Once that has worked, you can also repeat single pieces: `Build-MeleeCore.bat` builds only the native DLL, and `Build-Terrasmash.bat` packs only the mod.

### Requirements

- Windows, 64-bit. Administrator rights are not needed.
- An internet connection for the first run: the compiler, the engine's source code, `HSDRaw.dll` and, if you do not have them, Python and the .NET SDK are downloaded. Nothing from the game is.
- Terraria and tModLoader from Steam, on the 2026.08 line (the mod is built with `TML_2026_08`). The script finds the Steam library from the registry and `libraryfolders.vdf`, including a library on another drive. It does not download tModLoader.
- The .NET 8 SDK (version 8 or newer). It builds the mod and the converters. If you do not have it, Setup downloads version 8.0.428 from Microsoft (272 MB), checks its SHA-512 and extracts the part it uses to `<data>\toolchain\dotnet` (or to `%LOCALAPPDATA%\Terrasmash\work\dotnet` when the data folder has a very long path). Nothing is installed in Windows, and a .NET you already have is not touched. The `dotnet` folder inside tModLoader and the .NET "Runtime" are not enough: they run programs but cannot build them. Versions 6 and 7 do not work. If you only have version 9 or 10, .NET also downloads a package the first time.
- Python 3.8 or newer, available as `py -3` or `python`. Used to read your disc image. If you do not have it, Setup downloads version 3.12.7 from python.org (11 MB), checks its SHA-256 and extracts it to `<data>\toolchain\python-setup`.
- Your own legitimate *Super Smash Bros. Melee* disc, NTSC-U 1.02. The image must be an uncompressed ISO or GCM whose header says `GALE01` and whose version byte is `0x02`, and the file must be 1,459,978,240 bytes. Compressed images (`.rvz`, `.ciso`, `.gcz`, `.wia`, `.wbfs`, `.nkit`) are refused. There is no download link.
- `HSDRaw.dll` from [HSDLib](https://github.com/Ploaj/HSDLib) (Ploaj, MIT), for the character-select screen, HUD, stage select, results, and models. When that DLL is not already available, Setup downloads the upstream `HSDRAW.zip` release, checks its SHA256, and keeps only `HSDRaw.dll` plus `HSDRawViewer\Scripts\command_fighter.yml` and `command_controls.yml` (the pose descriptors). Pass `-NoDownload` to skip that download. `-HsdRaw <path>` or `TERRASMASH_HSDRAW`, when either points at a DLL, is used instead and nothing is downloaded. If the download fails, pass `-HsdRaw` or copy `HSDRaw.dll` to `<data>\toolchain\HSDRaw.dll`. Without the two descriptor files the result signs are still converted and the poses are skipped; Setup says so (exit code 3) and converts the poses on the first run that finds both files.

### Data folder

The first run asks where to put the DLL, the extracted disc, and the converted files. Press Enter to keep the default, which is a `Terrasmash` folder under your tModLoader save directory (`Documents\My Games\Terraria\tModLoader\Terrasmash`; "Documents" is your real Documents folder; when it is inside OneDrive, Setup offers `C:\Terrasmash` instead, see below). Type a path, or type `browse` (or `*`) to open a folder window. Cancelling the window asks you to type the path; press Enter on that question to keep the default.

The choice is saved in `Terrasmash.root.txt` in that same tModLoader save directory (one line, the absolute path). Later runs reuse it. Pass `-ChangeRoot` to be asked again. Pass `-Root <path>` when you do not want a question (a build script, for example).

These subfolders are created for you: `native` (the DLL), `files` (the extracted disc), `css`, `hud`, `models` (with `models\effects` inside it), `results`, `audio_us`, `sss`, `toolchain`, and `build`. The mod finds all of them by itself, so leave its asset options empty. A path saved in one of those options wins over these folders, so if the pictures or the models do not show up, clear those options (or point each one at the matching subfolder above: the models option at `models` itself, not at a folder inside it). The same goes for the engine: if you typed the path of another `melee_core.dll` in *Engine DLL path* (*2. Advanced - Assets*), the mod loads that one, not the one Setup installs.

The folder path has to be plain ASCII (no accents or other letters outside A-Z) and at most 150 characters, because the engine reads it as plain text and cannot open anything else; with a Windows user name that has an accent, or when your Documents folder is inside OneDrive (several GB of game data would be uploaded) or on a network share, the default offered on Enter becomes `C:\Terrasmash` and you confirm it (the small `Terrasmash.root.txt` pointer stays in the tModLoader folder either way, so the mod still finds the data); if this repository itself is cloned at `C:\Terrasmash`, the suggestion is `C:\TerrasmashData`. The script also refuses tModLoader's `Mods` folder, anything inside `ModSources`, and any folder inside this repository, checks that it can write there, and stops before anything is written if the drive does not have enough free space (see "Time and disk").

### What the scripts do

1. The disc step checks the header (`GALE01`, version byte `0x02`). It does not compare a hash list. It extracts a flat file tree into `<data>\files` with `source\tools\extract_iso.py`, including `main.dol`.
2. `Build-MeleeCore.bat -Root <data>` builds `native\melee_core.dll`. It needs `<data>\files\main.dol` from step 1 (a few math tables are verified against your own executable). It runs on plain Windows: no WSL, no Git and no compiler installed; it downloads its own pinned, hash-checked toolchain into the data folder (or into `%LOCALAPPDATA%\Terrasmash\work` when the data path has spaces). A DLL that is already there is left as it is only when it was built from the same native sources and pinned versions as this copy of the repository (a record of that sits next to it, `native\melee_core.build-id`); otherwise it is built again, reusing the compiler that was downloaded.
3. The converters write CSS, HUD, stage select, results, models, and the English sound (`<data>\audio_us\audio\us`) under the data folder. If `HSDRaw.dll` is not already available (`-HsdRaw`, `TERRASMASH_HSDRAW`, or `<data>\toolchain\HSDRaw.dll`), this step downloads the HSDLib release over HTTPS and keeps only that DLL and the two pose scripts. `-NoDownload` skips the download; a failed download does not stop the rest of setup. Each converter is built under `<data>\build\converters`. Each one is skipped when its output is already there for this same disc and was made by this same converter code (a converter that changes in an update runs again). Without the disc stamp (for example with `-SkipDisc` on a folder you extracted yourself) nothing proves the output belongs to those files, so the converters run every time. `source\tools\GENERATE.md`, when it exists, is the list of table generators. This script does not invent command lines for tools that are not in the repository.
4. `Build-Terrasmash.bat` copies `source\` to `<data>\build\MeleeTerraria` (that folder name is the internal mod name) and packs `MeleeTerraria.tmod` into your tModLoader `Mods` folder, using tModLoader's own `BuildMod` target. This step needs the .NET 8 SDK. Setup checks for it before it starts and downloads it if it is missing. Close tModLoader first, including a server. The script never edits `enabled.json`. After it finishes, open tModLoader, go to Mods, and enable **Melee Terraria**.

A second run skips a step that is already done. `-Rebuild` runs all four steps again.

### Updating

**If you installed an earlier version:** after downloading this one, close tModLoader and run `Setup-Terrasmash.bat -Rebuild` once (it runs `scripts\Setup-Terrasmash.ps1 -Rebuild`). It redoes all four steps: it extracts your disc again, builds the engine DLL again (with the compiler already downloaded), converts everything again and packs the mod, so it takes a while. It needs your disc image: if you moved it, add `-Iso <image>`. Older versions wrote the models to `models\mtbm`; if you saved that folder in the mod's asset options, clear the option.

To move to a newer version, download the new version of this repository again (or `git pull`) and run `Setup-Terrasmash.bat` again. Close tModLoader first. It finds your data folder (`Terrasmash.root.txt`) on its own and does not ask for it again. It needs the disc image only to extract the disc or the English audio again, and it uses the path it remembers if the image is still there; if you moved or deleted the image, the files already extracted and the English audio already made from that disc are kept, and `-Iso <image>` is only needed to redo them. What it keeps and what it redoes:

- The extracted disc (`<data>\files`) and the downloaded compiler files are kept: the zips in `toolchain\downloads`, under `<data>` or, when the data path has spaces, under `%LOCALAPPDATA%\Terrasmash\work`. The first time after this update the compiler is extracted again from the saved download (nothing is downloaded again).
- `melee_core.dll` is built again when the native sources, the build scripts or their pinned versions are not the ones it was built from. A `melee_core.dll` made by an older version of these scripts has no such record and is built again once. That build reuses the compiler, so it is shorter than the first one. If nothing native changed, the DLL is left alone.
- The mod is packed again when its code (or your tModLoader version) is not the one the installed `MeleeTerraria.tmod` was packed from; a record of that is kept in `<data>\build\mod-fingerprint.txt`. File dates are not used: a ZIP gives every file the date of its commit.
- Each converter runs again when its own code changed or the disc image changed; otherwise it is skipped.
- `-Rebuild` repeats the four steps from the start, including the DLL. It reuses the disc image path it remembers while the image is still there.

**Paths saved by an older version win over the data folder, including the engine DLL.** After updating, open Settings → Mod Configuration → Melee Terraria → *Assets* and clear every path you did not choose on purpose, then restart tModLoader. Your fighter, rules, characters and worlds are kept.

### Uninstalling

1. If the game closed or crashed during a fight, first open that world once **with the mod enabled**, then use *Save & Exit*. This removes any arena left in the world. Without the mod, arena blocks stay as unloaded tiles.
2. In tModLoader, open Mods, disable **Melee Terraria** and reload. You can then delete `Mods\MeleeTerraria.tmod`.
3. Your characters keep their vanilla life and items: the mod adds no items. tModLoader keeps the mod's saved choices (fighter, rules) in the character and world files, so they come back if you enable it again.
4. Optional cleanup, none of it needed by Terraria: the data folder (the path inside `Terrasmash.root.txt`, several GB, includes files extracted from your disc), `Terrasmash.root.txt` and the `Terrasmash` folder in your tModLoader save directory, `%LOCALAPPDATA%\Terrasmash` if it exists, and `ModConfigs\MeleeTerraria_*.json` (your settings).

### Time and disk

There is no measured duration for a clean machine. The first native compile is the long step. Reading the disc moves about 1.46 GB, and the converted pictures and models add more. Later runs skip finished steps and are much shorter.

Allow about 8 GiB free on the data drive. Setup checks that once, at the start, before anything is written, and `Build-MeleeCore.bat` uses the same number (8,589,934,592 bytes; the `TERRASMASH_MIN_FREE_BYTES` environment variable changes it). What the data folder already holds counts, so an update needs much less. It is a margin, not a measurement of a clean machine: the extracted disc takes 1.46 GB, the compiler with its downloads and its build about 1.7 GB (measured), and the converted pictures and models are not measured. If the data path has spaces, the compiler and the build live in `%LOCALAPPDATA%\Terrasmash\work` instead; when that is another drive it needs about 3 GiB free.

### Troubleshooting

- **"Steam was not found" or tModLoader was not found.** Install tModLoader from Steam and start it once. The script looks for `tModLoader.dll`, `dotnet\dotnet.exe`, and `tMLMod.targets`.
- **tModLoader is running.** Close the game and any `-server` process, then run the script again. It will not pack the mod while the game is open.
- **The window waits for a key at the end.** The three `.bat` files wait after an error, and after a run without arguments (a double-click), so that you can read the message before the window closes. A script that calls them can set `TERRASMASH_NO_PAUSE=1` to never wait.
- **"The data folder path has characters outside plain ASCII".** The engine cannot open a folder with accents in its path. Choose another folder (the message suggests `C:\Terrasmash`) with `-Root <folder>` or `-ChangeRoot`.
- **The .tmod is read-only.** The script does not clear that flag and does not overwrite the file. Clear the flag yourself if you mean to replace the installed mod.
- **The header is not GALE01, or the version byte is not 0x02.** That image is not NTSC-U 1.02. The script will not convert a compressed image; produce an uncompressed ISO or GCM from your own disc.
- **The size is not 1,459,978,240 bytes.** The default is to stop. If you are sure the file is your own uncompressed dump, run again with `-AllowOddSize`.
- **Python could not be downloaded.** Check your internet connection and run setup again, or install Python 3.8 or newer yourself. Without it your disc cannot be read, so setup stops before it extracts or builds anything (exit code 1). If your disc was already extracted, setup goes on, but the English audio and some generated files are skipped.
- **The extract is short.** If `extract_iso.py` prints `short`, a file was shorter than the disc header said. Setup does not write the extract stamp and stops. Check the image and run again.
- **The .NET 8 SDK could not be downloaded.** Setup stops before doing any work (exit code 1). Check your internet connection and run setup again, or install the SDK yourself. With `-NoDownload` setup does not download it and says what to install. It does not stop with `-SkipMod`, or when the mod already built is up to date.
- **"Another installation is already running in this folder."** Only one setup window can work on a data folder. Wait for the other one to finish or close it, then run setup again.
- **The data folder is on a network share (`\\server\share`).** That is not accepted. Choose a folder on a local disk.
- **HSDRaw.dll is missing.** Setup downloads it by itself (`-NoDownload` turns that off). If the download fails or you used `-NoDownload`, the pictures and models are not converted. The mod can still be created if you have the SDK (exit code 3). Pass `-HsdRaw <HSDRaw.dll>` or copy `HSDRaw.dll` to `<data>\toolchain\HSDRaw.dll` and run setup again.
- **Build-MeleeCore.bat is missing.** Setup cannot build the DLL. Do not treat that as success.
- **The mod does not appear enabled.** `enabled.json` is left untouched on purpose. Enable **Melee Terraria** in the Mods menu. The internal name is `MeleeTerraria`.
- **Antivirus or a path with spaces.** The scripts use the full path. If a scanner locks `melee_core.dll` or the `.tmod`, allow the data folder and run the script again.

Exit codes from setup: 0 finished. 3 the mod was created, but something extra is missing (pictures, models, poses, English audio or a generated file). 1 something required failed and setup stopped: no tModLoader, no Python to read the disc, bad disc, the engine did not build, the mod was not created (for example, without the .NET SDK), the `-HsdRaw` file does not exist, or another setup is already running in the same folder. With `-SkipMod` the mod is not created, even when the code is 0 or 3.

### Switches

`Setup-Terrasmash.bat` accepts `-Root <path>`, `-ChangeRoot`, `-Iso <image>`, `-HsdRaw <HSDRaw.dll>`, `-NoDownload`, `-Rebuild`, `-AllowOddSize`, `-SkipDll`, `-SkipDisc`, `-SkipConvert`, and `-SkipMod`.

`Build-Terrasmash.bat` accepts `-Rebuild`, `-SkipIfCurrent` (setup passes this unless you used `-Rebuild`), `-DataRoot <folder>` (setup passes the chosen data folder; the compile copy is `<data>\build\MeleeTerraria`), and `-Source <folder>` when the mod sources are not the `source` folder next to the script.

## Credits

- **Terrasmash / Melee Terraria** — by **Darkame**.
- **[doldecomp/melee](https://github.com/doldecomp/melee)** — the community decompilation of Super Smash Bros. Melee.
- **[melee-pc](https://github.com/999sian/melee-pc)** — the native PC port this mod builds on (port code GPL-3.0-or-later).
- **[aurora](https://github.com/encounter/aurora)** (Luke Street, MIT) — GameCube API layer used by melee-pc.
- **[musl](https://musl.libc.org/)** (MIT) — math functions in melee-pc.
- **[Project Slippi](https://github.com/project-slippi)** — Slippi ASM codes (GPL-3.0) transcribed for the engine; Slippi
  Dolphin used as a reference.
- **[HSDLib / HSDRaw](https://github.com/Ploaj/HSDLib)** (Ploaj, MIT) — reading Melee's `.dat` files in the converters. Setup downloads it from the upstream release; it is not shipped in this repository.
- **[hps_decode](https://github.com/DarylPinto/hps_decode)** (Daryl Pinto, MIT) — the `.hps` music format documentation.
- **[libmelee](https://github.com/altf4/libmelee)** (LGPL-3.0) — development trace tools.
- **[tModLoader](https://github.com/tModLoader/tModLoader)** (MIT) and **[FNA](https://github.com/FNA-XNA/FNA)** (Ms-PL) — the modding platform.
- **[Boss Checklist](https://github.com/JavidPack/BossChecklist)** by JavidPack — optional boss ordering.
- **SmashWiki** — reference for Melee's data and sound names.
- Build tools: GCC / MinGW-w64 (WinLibs), CMake, Ninja, Python, Git.
- Developed with the help of AI coding assistants (Claude, Grok, ChatGPT/Codex, Kimi) and the *Universal Modder* toolkit.
- Input prompts by Kenney (www.kenney.nl), CC0: [Input Prompts Pixel](https://kenney.nl/assets/input-prompts-pixel) 1.0.
- Controller pictures: pixel art made for Terrasmash by the project author: the Xbox, PlayStation, Switch and GameCube controllers, plus a generic one and the keyboard (`source/Assets/UI/Controllers/*.png`, the Controllers screen's cards).

Full list, licenses and required notices: **[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)**.

## License

The code written for this project is licensed under the **GNU General Public License v3.0 or later**
([COPYING](COPYING)). That license covers **only** our own code. It does not apply to *Super Smash Bros. Melee* or its
decompiled code, which are not included here and are not relicensed. See [LICENSING.md](LICENSING.md).

This project is offered free. The GPL itself allows charging for copies and we add no further restriction to it, but
we ask you **not to sell the mod or put it behind a paywall** — the tModLoader community also forbids monetizing mods.

## Legal

Terrasmash is an unofficial fan project. It is not made, endorsed or supported by Nintendo, HAL Laboratory, Re-Logic,
the tModLoader team, Project Slippi or the authors of melee-pc.

*Super Smash Bros.*, *Melee*, *Kirby* and the character and stage names are trademarks of Nintendo and/or HAL
Laboratory. *Terraria* is a trademark of Re-Logic. Names are used only to describe what the mod is compatible with.

This repository contains no part of *Super Smash Bros. Melee*: no disc image, no extracted game files, no music, no
models and no compiled copy of the Melee engine.
