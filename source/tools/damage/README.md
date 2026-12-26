Run `python tools/damage/run_private.py --work <private directory outside ModSources>`.
The runner copies the test projects to that directory, links the live source files, and compiles there.
It never imports tModLoader.targets or packs a mod. The old arithmetic control must fail six assertions.

Add `--dll <patched DLL> --old-dll <integration 2 DLL> --files <user extracted files>` to run the native bomb regression.
The new bomb must accept the NPC hit note and expose a separate explosion activation. Integration 2 must fail both checks.
The probe loads the headless DLL; it does not launch Terraria, tModLoader, or Dolphin.

Damage tests compile the actual normalization/profile source with a synthetic NPC and configuration model.
They cover scaled life, move ratios, category boundaries, shared-health worm deduplication, Eater encounter life,
minimum integer damage, disabled hits and final damage independent of defense modifiers. They do not run host NPC AI.
N12 checks (`BossScale`): bosses, minibosses, boss sets, boss worm segments and Eater segments use the boss scale,
other enemies (large and unflagged modded included) the normal scale, once, in `NormalizedDamage` and `Strike`;
0 or NaN in one scale leaves the other group unchanged. A profile whose `DamageScale` always returns the normal
scale (pre-N12 behavior) fails 40 of them.
N12 R2 checks (`BossPartScale`): the 12 listed boss parts use the part scale (default 2), the Martian Probe the normal
scale while staying boss/miniboss for other systems, bosses beat parts, and the guard needs all three scales off. A profile
with the R1 scale selection and two-scale guard fails 68 of them.
N12 R3 checks (`BossPartScaleR3`): The Hungry x2, The Hungry II x2 (R4), Moon Lord head and hands x2 before the boss rule
(still boss for other systems), Moon Lord core x1; without those two rules a profile fails 10 of them.
boss-damage-norm checks (`BossNorm`, run with the option on; the stub keeps it off so the blocks above stay today's numbers): the
time-to-kill curve of every vanilla boss with the real conversion (synthetic NPCs with the decompiled Classic lives, 10 % hits, scales
normal 3 / boss 3 / parts 2; the `CURVE|` lines of damage-new.out) against round 3's target curve H (the hybrid of research G11 + G12):
pre-Hardmode unchanged, factor = min(1, effective / H), H matching every anchor, never falling, flat across the mechanical tier, linear
between anchors, 3.0126 per step past Moon Lord up to 160; every Hardmode boss at its target, never shorter than a single pre-Hardmode
boss nor than an earlier tier's target, the normalized ones never falling, only the Twins and Moon Lord above the curve; G12's factors;
the table's Target column; parts and segments at their boss's factor once; the Off parity with the N12 selection for every listed type;
minibosses / event bosses / normal enemies untouched; generic mod bosses (flier, ground, worm head, progression, life ladder with Expert
life, 2.5M life as a one-pool Moon Lord step, life-1 decoys, Boss Checklist minibosses and its parser); the known Calamity encounters
(`MOD|` lines: every member and part at the encounter's factor, parts at the part scale only while on, Leviathan pair, Exo Mechs, Ravager,
Primordial Wyrm, THE LORDE, the Devourer's shared pool, Boss Checklist over the table); every threshold of the life ladder. The stub's
NPCID placeholders 1-23 became tModLoader's real values. Controls that must fail: `boss-norm-off`, `boss-norm-toggle`,
`boss-norm-no-anchors`, `boss-norm-no-archetype`, `boss-norm-no-cap`, `boss-norm-decoy`, `boss-norm-known-off`.
Round 4 (`BossRushLife`): Boss Rush's boss life per extra fighter, 1-4 fighters x a sample (King Slime, Golem, the Twins, Plantera, Moon Lord,
Skeletron and a hand, a mod boss, a known Ravager part, the Destroyer and a shared-life segment): the bar x m and the hits x m (one hit of
rounding per pool; the `PLAYERS|` lines), the normalization on top, the multiplier once, The Hungry's class from its base life, minions and
normal enemies untouched, a mod boss's ladder step from its base life, Off parity. Controls: `boss-rush-life-no-divide`, `boss-rush-life-no-scale`.
Round 5 (Moon Lord as it is): every type of its fight (396, 397, 398, 400) Fixed: factor exactly 1, the plain boss / part scale, also when the
table would put it far below the curve (reach 5, target 1000); 184 hits and 145000 life with 1-4 fighters, never scaled by them. Controls:
`moon-lord-normalized`, `moon-lord-players`.
g20-pillars-x3 (`Pillars`): the four Lunar towers (517, 422, 507, 493). Toughness 1 is today's hit. Toughness 3, shield down, deals a third
(20000 life, boss scale 3: 600 a hit / 34 hits becomes 200 / 100; boss scale 1 and 30000 life: 100 hits becomes 300). The 22 enemies that lower
a shield, and every other non-tower, keep today's hits at toughness 3. Boss Rush's life divisor and the boss factor stay once, on top; the
toughness is not part of `DamageScale`. Controls: `pillar-toughness-ignored`, `pillar-divisor-one`, `pillar-any-npc`.
# Worm lifecycle regressions

`run_private.py` also runs `worm.csproj`: dead `realLife` roots, root-slot reuse,
two Eaters, nonadjacent/zero slots, reciprocal AI links, splits in both slot orders,
body-to-head conversion, per-chain budgets and activation dedupe. Fixtures use
`ai[0]` for the follower and `ai[1]` for the previous segment, as Terraria worms do.
An unlinked Eater segment is its own chain; slot proximity does not imply membership.
Add `--old-profile <saved pre-fix NpcDamageProfile.cs>` for the worm negative control;
it must fail, while the live profile must pass all 39 checks.

# Melee element -> NPC buff (N04, N09, R26)

`run_private.py` also runs `effects.csproj`: the real `NpcHitEffects.cs` against a synthetic NPC (`EffectsStubs.cs`).
Dark (element 13) puts Shadowflame, Luigi's fireball (item 105, Kirby's copy 132) Cursed Inferno, every other fire On Fire,
Disable (element 12) Confused for 120 ticks, other elements nothing; per-buff immunity, boss/friendly/town exclusions and
worm roots included. Add `--old-effects <saved pre-change NpcHitEffects.cs>` for the negative control; it must fail 10 checks,
while the live file must pass all 89. It is a synthetic test: it does not read the engine's item snapshot.

U14 (u14-sleep-visual): the same project also compiles the real `NpcStunned.cs` and `Rendering/NpcSleepFx.cs`. It checks Sing's sleep timer
(95 + 2 x percent ticks, x4 for element 7; Confusion and Disable keep 120), that only Sing's stun carries Melee's Zzz (spawn ticks
6,10,14,18, then 81,85,89 every 76), their 60-tick life, and (row 78, round 2) that no Terraria status icon is drawn over a stunned NPC, sleep or Confusion, with or without the Zzz painted, while the Zzz stay alive.
The Zzz model itself is checked against the real engine's particles by the offline host (product-builds/u14-sleep-visual/host, `selftest`).


# N02 / T10 (g10-balance)

`balance-new` compiles the real HitBridgeConfig, NpcDamageProfile, IncomingKnockbackPolicy and SmashKnockbackPolicy
with fake Terraria/ModConfig types. It uses the already installed Newtonsoft.Json DLL (no package download).
It checks Classic invariance, Master precedence, pre-curve incoming scaling, outgoing scaling once in both conversions,
zero/invalid values, category and override precedence, High's explicit Normal fallback, and old-config JSON roundtrips.
The real HitBridge/Dummies adapters are inspected and compiled by the private mod build, not simulated by this test.
g75b (`anchorkb-new`): with full Melee knockback off (the default), the same incoming contact keeps its knockback parameters with and without a stock anchor, pillar enemies included. Legacy stays light (angle 361, growth 100, set 5, base 0). Turning the option on while the anchor is the live stock match uses the normal reaction (base 20, growth 100, set 0), which still scales with percent. A saved `EnableKnockbackWhenSmashMode` is ignored (`balance-new`, `config-new`). Controls `anchor-kb-smash` (drop the promotion) and `anchor-kb-promote` (ignore the option) must fail.
`measure` prints fixed vanilla-stat fixtures through the actual normalization and config curve; one 10% landed move
per second is a synthetic DPS assumption, not a measured fighter animation rate. Journey rows simulate the slider and use the real interpolation helper.
Input provenance, limits, threshold discontinuity and the provisional tuning proposal are in TASK_REPORT.md at worktree root.

# U04 config layout (u04-config-layout)

`config-new` compiles the real HitBridgeConfig, HitBridgeAdvancedConfig, CssConfig, ModesConfig, CameraConfig, EngineConfig, HudConfig,
ResultsConfig, MeleeAudioConfig and ConfigLegacyImport with fake Terraria/ModConfig types and tModLoader's own Newtonsoft.Json (13.0.3) and
Hjson readers. ConfigHost models what tModLoader.dll does with a config (read from its IL): the same serializer settings and reference-defaults
resolver, ConfigManager.Load (a file that fails to parse is deleted), LoadAll (no OnLoaded), the Mod Configuration screen's pending copy
(GeneratePopulatedClone), Save, SaveChanges and Restore defaults (Reset = populate "{}"). It checks: the user's four files and a set of pre-U04 files
with every option away from its default load with every value (also after LoadAll, a save of only one page, Restore defaults, a second launch), no old
file is ever written, every old key has a home (110 keys), the pages list what they should and have labels/tooltips (all .hjson parse with Hjson),
Damage To Enemies above 8 is read as 8, malformed or mistyped old values never throw.
`config-nomigrate` is the negative control (the import is pointed at an empty folder): it must fail (dozens of checks fail, see config-nomigrate.out).
Evidence level: synthetic test, not the game. `dotnet run --project config.csproj -c Release -- real <folder with copies>` also runs the user's own files (copies).

# Stage select map window and name label (sss-mapbox-align)

`stage-new` compiles the real `StageSelectSession.cs` (session + `StageSelectPainter`) and draws it on a recording canvas (`StageTests.cs`, with
verbatim stand-ins of `CssColor`/`ICssCanvas`, checked against `CssPainter.cs`). The frame's edges are the ones measured on the converted `bg.png`
(1920 x 1080 = the whole 16:9 view, mapped to five backbuffer sizes): the map window must keep clear of every line of Melee's frame (the two
notches of the opening included) and fill >= 94 % of the opening, the stage name and the mode word must sit inside / above the frame, a font 2.3x
wider must not push the name or a long verdict over the frame's lines, the stand-in frame (no bg.png) must be Melee's outer rectangle with its two
dividers, and panning / zoom / the pointer must keep the ring inside the new window. Add `--old-stage <saved pre-change StageSelectSession.cs>` for the
negative control (`stage-old`, must fail 45 checks). Each run writes the draw calls of three screens to `stage_draw_<new|old>_<name>.tsv` in the work
folder (the mock-ups are replayed from them). Evidence level: synthetic test; the font is a model (0.62 em per character), not Terraria's.

# Reflect / absorb classification (d2d-reflect, phase 1)

`deflect-new` compiles the real `DeflectPolicy.cs` (with `VanillaDeflectTable`) and `InteractionPolicy.cs`. `DeflectFixtures.cs` holds the facts of the
164 vanilla projectiles that are hostile by default in tModLoader 1.4.4.9 (aiStyle, friendly, tileCollide, the legacy magic flag, trap, the Explosive set),
read from the decompiled `Projectile.SetDefaults1/2` and `ProjectileID.Sets` (generated; scripts and decompilation in product-builds/d2d-reflect). It checks
the table (every type once, classes disjoint), that every vanilla hostile projectile gets its curated class, invariants against vanilla's own facts
(explosives, falling blocks, boulders and tile-bound traps never; AIs that steer a projectile at a player never reflected; every reflected type on a
non-steering AI; magic absorbable except streams and blasts; trap darts reflected), the rule for modded types, the instance gates (not hostile, no damage,
still, summons), the projectile NPCs, Melee's reflect arithmetic with the user's Pl*.dat multipliers, and R29. `deflect-naive` is the negative control: the
vanilla checks use Terraria's own reflect rule plus the legacy magic flag instead of the table; it must fail (9 checks). Evidence level: synthetic test.
Phase 2 / review R1 add: the host's pure decisions (Choose, probe radius, first look, half-life, the reflected damage), Fate.Countered through the real
HitBridgeLogic.cs / HitBridgeVictims.cs, no reflectable type with an area Damage() in Projectile.Kill (the fixture's KillDamage column, from
scripts/kill_damage.py), and TerrariaLockoutRule (a reflected projectile is not a locked-out tool; the player's own tools still are). 60 checks.

# Camera, aspect, magnifiers, blast-zone explosions and the camera-limit KO (ans-camera)

`camera-new` compiles the real Terraria-free camera files (`ViewportContract.cs`, `CameraRig.cs`, `BlastZoneView.cs`, `CameraLimitArbiter.cs`,
`HostMagnifierMath.cs`, `MagnifierMath.cs`, `CssGeometry.cs`, `StageSelectSession.cs`, ...) and keeps g6-camera-viewport's tests (an exact tie
no longer goes to P1). Rows of PREGUNTAS_CONTESTADAS_20261015.md: 22 (a 4:3 screen plays 4:3 whatever the option; AutoWidescreen16x9 keeps it),
23 (bars only with the anchor; the magnifier rides the edge of what is seen at 20 resolutions x both options x 5 UI scales, the UI scale never
moves it), 24 (the menus are 4:3 only in the 4:3 modes, 16:9 = WidescreenMath.Viewport16x9 unchanged; the converted 16:9 pictures keep their
proportions and units; Melee's CSS / stage select layout fits the 4:3 view), 44 (the cap: the picture never passes FD's blast zones, never zooms
out, leaves an inside picture untouched; the explosion goes to the visible edge and only moves inwards; held once per explosion), 42 (the
camera-limit KO's explosion spot and turn), 43 (fairness with 3-4 players: ties KO'd together, seniority kept across respawns), and the URGENT
phantom fix's host side (its on-screen bit makes CameraRig.FitZoom zoom out; masked, it does not). With the argument `control`
(`camera-control`) the same assertions run against the behaviour before the task (no auto 4:3, bars and bubbles on the game area while exploring,
16:9 menus and stretched pictures, no cap, the explosion on the blast line, ties to P1, a respawn resets seniority, the phantom bit kept) and
must fail (6406 checks fail, every new section). Evidence level: synthetic test.

Round 2 (TASK_ANS_CAMERA_R2.md) adds two sections. Answer 117: a camera-limit KO never takes everybody still standing; a tie of
all of them (2, 3 and 4 players), or the last one standing, is held until one has been out longer (the others came back in) or
somebody stands again (a respawn); a CPU standing (CameraLimitInput.OthersStanding) counts, a fighter whose accepted KO has not shown
does not. Answer 118: Boss Rush plays and shows its character select / stage select in 16:9 on every screen of the matrix (a 4:3 one
gets a 16:9 band with bars above and below, the 4:3 option too), its pictures fill the 16:9 view, the magnifier rides the band's
edge at every UI scale, AutoWidescreen16x9 still leaves a 4:3 resolution alone, and every other mode is unchanged. The argument
`control-r2` (`camera-control-r2`) runs everything against the round-1 rules (a tie always KO'd together, a 4:3 screen 4:3 in every
mode) and must fail (1196 checks fail, only in those two sections and in fairness test 5, whose P1/P4 tie is now held while P2 is down).

Round 3 (FIX_ANS_CAMERA_R3.md, review R1): a hold lasts at most CameraLimitRules.MaxHoldFrames = 120 frames (2 s), then the held
candidates fall together (2, 3 and 4 players, the lone last one standing, a refused KO asked again every sample after the cap); a held
sample allocates nothing (GC.GetAllocatedBytesForCurrentThread over the samples of a hold, the log text built once, on HoldBegan); and no
phantom victim is ever created on an engine before v2.48 (PhantomCameraPolicy: unread / v2.46 / v2.47 refused and v2.48 / v2.49 allowed
in every camera situation, the anchor / arena included). `control-r3` (`camera-control-r3`) runs the round-2 rules (an endless hold, the
text built every held sample, the phantom refused only for the follow mean) and must fail (76 checks). Counts now: camera-new 46209,
camera-control 6735 failures, camera-control-r2 1266.

Round 4 (review R2): when an expired hold's group falls and the seam accepts some slots but refuses others, the refused ones are asked
again right after the usual cooldown (219), never after a new 120-frame hold (339): the reviewer's repro is ported (section `round 4`,
2 and 3 players, and a new run out of the picture still gets its own full hold). `control-r4` (`camera-control-r4`) runs the round-3
rules and must fail (2 checks). Counts now: camera-new 46214; failures camera-control 6740, -r2 1270, -r3 81, -r4 2.

camera-dead-focus ("cuando muere un jugador no pierde el foco del jugador muerto"): section `camera-dead-focus` of `camera-new` compiles the real
`CameraSubjectPolicy.cs` and drives it like `CameraSubjects.Refresh` does, once per engine step: a fighter KO'd by the stamina rules stays a camera
subject for Melee's death time (60 steps, measured on the real engine) and is then out of the camera (mask bit s / 4 + s) until it stands again;
alive, KO, respawn, a second KO, out for 20000 steps, 2 and 3 down with one standing, a single player left, everybody down (nobody is taken out),
a round's re-creation (a new spawn id: clean, a carried KO out at once with no second hold, the host's respawn brings it back), Nana's own bit,
absent fighters. `control-r5` (`camera-control-r5`) runs the engine's behaviour before (`CameraSubjectRules.Never`) and must fail (16 checks).
Counts now: camera-new 46244; failures camera-control 6741, -r2 1270, -r3 81, -r4 2, -r5 16. The four `subjects-*` mutations in run_private.py each
break one rule of the policy and must fail the same section. The engine side (MTB v2.50 `mtb_set_camera_subjects`) is proved on the real DLL by the
DeadFocus harness (product-builds\camera-dead-focus\harness, `native-patch/README.md`), not by this suite.

# Swallow rules and the events (d2c-swallow; ans-grab round 2, row 128)

`swallow-new` compiles the real `SwallowPolicy.cs`, `SwallowTables.cs` and `NpcEventCreditPolicy.cs` (stubs: `SwallowStubs.cs` = Terraria.ID.NPCID constants and each
vanilla NPC's hitbox, from tModLoader.dll's metadata and `NPC.SetDefaults`). Row 128 (Kirby's swallow counts for events as a kill would, without loot) is checked against
`EventCreditFixtures.cs`, GENERATED from the decompiled tModLoader 1.4.4.9 (`NPC.checkDead`, `NPC.DoDeathEvents`, `CheckProgressFrostMoon / PumpkinMoon`,
`NPCID.Sets`; script `product-builds/ans-grab/scripts/gen_event_fixture.py`, which also asserts the structure `NpcEventCredit` relies on): the pillar shield
bolts' 22 enemies, the Etherian goblin spots, the statue gate, the invasion groups / slots / size clamp, a client never advancing an event, and the new event rows of the
copy table (each belongs to the event it names, fits R15's size, every event but the Stardust Pillar has a swallowable copy enemy). `swallow-control` swaps in naive event
rules (a pillar's whole id range, every client advances, unclamped sizes...) and must fail. Evidence level: synthetic test. The game-bound `NpcEventCredit.cs` is run
against the real tModLoader.dll headless by `product-builds/ans-grab/eventrun` (see the task report).

# Boss hits, boss burns and Boss Rush teams (boss-hits-debuffs-team)

`streams-new` compiles the real `HitBridgeLogic.cs` (`StreamTests.cs`): which projectiles are streams or continuous beams (`IsContinuous`: penetrate -1
and Terraria's flamethrower AI 23, or a hit outside the projectile's own damage hitbox), and the arbiter's rules for them (`HitTickBrain.ContinuousRehitFrames`
= 10): never spent, outside the 120-frame recovery window (the Twins' fire lands more than once in 2 s, also between the body's hits), one stream / beam hit
per 10 frames however many flames overlap, a ball or a body that lost its tick to a flame is not swallowed, the shield window refuses flames, balls and
bodies keep their rules; a minute in the fire is printed as `STREAM|`. Controls: `streams-window`, `streams-losers`, `streams-cadence`, `streams-shield`.
`effects-new` adds the boss burns (`BossBurn.cs` + `NpcHitEffects.BossBurnNpc`): On Fire 1 / Shadowflame 2 / Cursed Inferno 3 Melee points a second for the
buff's 180 ticks on a boss or miniboss, a direct life subtraction through the conversion (a stand-in here), refreshed never stacked, the icon only when not
immune, Terraria's flat damage of the same flame taken back (never a heal), the instant-kill strike only at 0 life, slimes unchanged, stuns and confusion never
on a boss. Controls: `burn-boss-skip`, `burn-stack`, `burn-heal`, `burn-immune`. `damage-new`'s `BossBurn` block runs the burn through the REAL
NpcDamageProfile (King Slime, Spazmatism, Moon Lord core and hand, a mod boss; 1-4 fighters): 1 : 2 : 3, the same life a second as alone in a Boss Rush,
Moon Lord's factor (`BURN|` lines). `css-new` compiles the real `CssSession.cs` and `CpuDummyRules.cs` (`CssTeamTests.cs`; `CssTestStubs.cs` = the plan's
fields and TerrariaGuyRule): a Boss Rush screen opens in team battle, all red, and is ready with one team; every other mode opens and gates as before; the
plan's teams come back from the stage select; the referee judges a Boss Rush without teams (no "Red team wins" at frame 1). Controls: `css-teams-win`,
`css-default`, `css-restore`. Evidence level: synthetic test. The Terraria-bound parts (HitBridgeDummies' hitbox / sweep / CanHitPlayer stand-in, the
GlobalNPC hooks' order) are source inspection against the decompiled tModLoader.dll plus the private build.
# Kirby swallows a fighter (kirby-dk-copy, u09c)

`run_private.py` also runs `kbcopy.csproj`: the real `Common/Rendering/KirbyCopyModels.cs` (Terraria-free) and `MtbmModel.cs` against Kirby's pose snapshots.
Cause it covers: `FighterRenderer.RenderFighter` asked the visible BASE meshes of Kirby for a bounding box and gave up with "no visible mesh" (the Terraria
player after 20 frames) on the five parts copies (Donkey Kong, Jigglypuff, Mewtwo, Falco, Mr. Game & Watch), where Melee hides every base mesh and the copy's own
`PlKb<costume>Cp??` model is Kirby's body. `KirbyCopyModels.ChooseBody` now draws that model, falls back to Kirby's last plain meshes (`PlainBody`) when it cannot be drawn.
Synthetic part (no engine): all 26 fighters as the swallowed one, on a fabricated converted folder (written to a temp dir) and on the real one
(the data-root models folder, skipped with a visible note when unreadable), the five real engine snapshots in `fixtures/` (captured from the installed
melee_core.dll, Kirby slot 0, swallowed fighter slot 1, frame 200), the missing-model fallback, Stone Kirby, and zero allocations once warm.
Add `--engine-dll <melee_core.dll> --files <extracted files>` for the engine part: Kirby inhales and swallows each of the 26 fighters in the real engine
(300 frames each); the view must be valid on every frame and the base meshes alone must give up exactly on the copy frames of the five.
Controls that must fail: `kbcopy-no-parts` (the rule before), `kbcopy-no-plain`, `kbcopy-remember-metal`, and with `--engine-dll` `kbcopy-no-parts-engine-control`.
Evidence level: synthetic / real engine snapshots, never "works in game".

# Bug review 2026-10-22 (findings 3 and 6)

`python tools/damage/run_private.py --work <private directory> --only bugfix1022,nativepath,css-new,directinput` runs only these jobs (`--only` takes comma-separated name parts).
`bugfix1022` (finding 3, `NativePath` in MeleeCore.cs): melee_core.dll takes ANSI folder paths, so an accented data folder (a Windows user "Jose" with the accent)
used to be refused with E_ARG and the engine never started. `NativePath.Prepare` hands the DLL the plain path, else the folder's 8.3 short name, else its ANSI bytes
when every character survives the round trip, else refuses with the sentence the chat shows ("move it to a plain path such as C:\Terrasmash"). Every branch runs with
fake Windows calls, then once with the real ones on a real accented folder and a Japanese one. Controls that must fail: `nativepath-no-short`, `nativepath-short-nonascii`,
`nativepath-old-rule`, `nativepath-missing-folder`, `nativepath-generic-notice`, `nativepath-no-limit`.
`nonascii-native` (with `--dll` and `--files`): the real DLL started from junctions named with an accent and in Japanese (short name, forced ANSI bytes, refusal, missing folder);
the fighter must exist after 30 steps through each form.
Finding 6 (css suite, `CssTeamTests.DirectInputOff`): with "Direct Controller Input" off the local fighter (P1) reads Terraria's own gamepad input, and Terraria takes the FIRST connected
controller whatever door the select screen gave it (`PlayerInput.GamePadInput` asks `GamePad.GetState` for index 0..3 and stops at the first connected one; read from the IL of tModLoader.dll),
so a controller that joined as P2-P4 could also drive P1, and P2-P4 have no input path anyway. The screen (`CssSession.HumanPads`, set by `CssHost` from `MeleeControls.DirectOption`)
therefore lets no door but P1's become a player: P2-P4 close when the screen opens, a free controller cannot join, the NA tab skips HMN, and the rules line says "Turn on Direct Controller
Input for local multiplayer". CPU and NA doors are untouched, and with the option on nothing changes. Controls that must fail: `directinput-no-rule`, `directinput-closes-cpu`,
`directinput-join`, `directinput-tab`, `directinput-no-notice` (run `--only css-new,directinput`).

# Integration 2026-10-22 (integration1022_jobs.py)

`python tools/damage/run_private.py --work <private directory> --only pausemenu-new,terrasmash-only,tonly-,dci-` runs these jobs (the jobs and controls live in `integration1022_jobs.py`).
User rule: the cheats (Infinite Air Jumps, Immune To Everything) and the fast anchor (the Fast anchor key, holding Select, the pause menu's Fast anchor, the Fast anchor value of Main menu
button behavior, and the toggle a Main menu press falls back to when the menus cannot open) work only in Terrasmash mode (`TerrasmashModes.TerrasmashOnlyAllowed`); the pause menu refuses
its Fast anchor and Cheats rows elsewhere ("Not now: only in Terrasmash mode."). `pausemenu-new` (`PauseMenuTests.TerrasmashOnly`) runs the rule, the rows and `AnchorFlow.KeyG(..., fastAllowed)`
for all five modes. `terrasmash-only-glue` (`PauseMenuTests <glue> <Common dir>`) reads the Terraria-bound host files as text (HitBridge, InfiniteAirJumps, AnchorFlowSystem, PauseMenuSystem, CssHost,
MeleeControls, TerrasmashMatch, Native.Audio) and checks each still asks the rule, and that the anchor is toggled in one place, behind `OnKeyG`; `terrasmash-only-glue-<check>-control` cuts that
check's text out and must fail. Controls that must fail: `tonly-rule-open`, `tonly-rule-bossrush`, `tonly-reason`, `tonly-row-fast`, `tonly-row-cheats`, `tonly-row-wide`, `tonly-flow-toggle`, `tonly-flow-ask`.
Low items of the bug review (finding 6): Direct Controller Input is read once per match plan (`TerrasmashMatchPlan.LatchDirectInput`, `DirectInputNow`; `PauseMenuTests.DirectInputLatch`; controls
`dci-latch-never`, `dci-latch-overwrite`, `dci-live`, `dci-always`, `dci-guest-cpu`, `dci-here-drop`), and a controller on a door the rule closed keeps no hand there
(`CssInput.HandStaysWithController`; `CssTeamTests.DirectInputOffFreePad`; control `dci-sticky`). Finding 3: `NativeAudio.Init` clears `InitPath` first (glue check `audio`).

Data from a disc is never in the repo. Two optional environment variables let the suites use the player's own
conversions; without them the checks that need them print `TEST SKIP` and the runner counts those jobs:

- `TERRASMASH_TEST_DATA`: the converted data root (the folder with `css/`, `hud/`, `sss/`, `results/`, `files/`).
- `TERRASMASH_TEST_TABLES`: a generated `MeleeCommon.g.cs` (`tools/gen_common.py --out`) kept outside the tree.

# Boss Rush comeback (fix-1225-e, stockreturn.csproj)

`--only stockreturn` runs these jobs. Stamina rules give a slot one stock and a blast-zone KO takes it, so `mtb_respawn_percent` refused the slot and the
player lost every life; `BossRushComeback` gives it a new fighter first (`mtb_replace_slot`). `CpuDummyRules.HumanInRun` keeps a partner with no life left
(not created again after a skipped round) among those who regain lives. With `--engine-dll` and `--files` the real DLL plays three falls per case
(1 and 2 players, Ice Climbers, Sheik), a later KO at 0 HP and Stock rules; `stockreturn-engine-before-control` (the old comeback) must fail.
Controls that must fail: `stockreturn-none`, `stockreturn-stock-rules`, `stockreturn-live-only`, `stockreturn-unwired`.

# Boss Rush stand-in (fix-1225-x, standin.csproj)

`--only standin` runs these jobs. With P1 out of lives and a partner still fighting, the bosses went for the place where P1's fighter was last KO'd: their
target is always Terraria's local player. `BossRushStandIn` says whose feet they go for and `BodyLoan` shows them the player there inside each of their own
calls (AI, fall through platforms, their projectiles' AI, the summon), ended in that call's `finally` (fix-1225-bb: before, it lasted the whole NPC and
projectile phases). Rules, the loan with exceptions, nested calls and a player object that changes, and the wiring (BossRushSystem, EngineDriver,
HitBridgePlayer, by text). Controls that must fail: `standin-temporary-ko`, `standin-jumpy`, `standin-stuck`, `standin-unwired`, `standin-no-finally`,
`standin-phase`, `standin-everyone`, `standin-nested`, `standin-resync`, `standin-hit`.

# Boss Rush shots (fix-1225-x, runshots.csproj)

`--only runshots` runs these jobs. A run that was lost, or left from the pause menu, left its bosses' projectiles in the air. `BossRushShots` marks the ones
the run's NPCs make (and theirs) and `RunEnded` removes them; a trap's, another enemy's or a reflected one stays,
also when it appears inside a boss's AI or the last round is skipped with the "next round" key (fix-1225-bb). Between two rounds every hostile one still
goes. Controls that must fail: `runshots-left`, `runshots-all`, `runshots-context`, `runshots-last-skip`.

# Effects render targets (fix-1225-r and bb, effectstarget.csproj)

`--only effectstarget` runs these jobs: the size of the targets on every screen (`EffectsTargetSize`) and their life (`EffectsTarget`), with a card that has
so much memory: released when nothing is drawn for a while, made smaller when the size is no longer needed, coarser instead of an error when the card refuses
one, and the full size tried again later. Controls that must fail: `effectstarget-control` (the old 2048 limit), `effectstarget-kept`, `effectstarget-biggest`,
`effectstarget-refused`, `effectstarget-every-frame`, `effectstarget-no-tick`.
