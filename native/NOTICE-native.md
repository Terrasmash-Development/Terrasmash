# NOTICE-native

This note covers `native/` only. It is not legal advice. The copyright line
below is the one in the licence report: change it if the author is someone else.

Copyright (C) 2026 Darkame and Terrasmash contributors

## What is ours

The bridge in `src/mtb_*.c`, `src/mtb.h`, `src/pcvalues.c`, `src/pcvalues_mtb.c`,
`src/hwanswers.c`, `src/layout_dump.c`, `src/osalloc.c`, `src/fc_clear.cpp`,
`src/ppc_fma.c`, `src/camera_reference_tail.inc`, the patch scripts
(`*_fma.py`, `*_src.py`), `pinloc.py`, `gen_msl_tables.py`, `gen_stubs.sh` and
`stub_values.txt` are project code.

SPDX-License-Identifier: GPL-3.0-or-later

That licence covers code these contributors wrote. It does not licence
Super Smash Bros. Melee, its decompilation, its disc, or Nintendo / HAL
Laboratory work. Those files are not in this tree. A DLL built by compiling
the decompilation is not "only the mod".

## What is generated at build time

`build.sh` (owned by the build task) runs the patch scripts. Each script
writes a patched *copy* under its output directory. It does not modify the
melee-pc tree. Locators are `pin_e833835.tsv`: path, line range and SHA-256
of commit `e83383539a4fd06e9bd8b28c270b3d1ecc7d3be3`. The located statement
is not copied into the scripts. What a script stores is our fusion, our
call, or a shape check; unchanged source stays in the clone. A hash mismatch
stops the script and does not print the line. `--record-pins` hashes
`git show` of that commit and refuses a dirty working tree.

`it_802A3C98_fma` is built from the pinned function at that moment, then fused.
`gen_msl_tables.py` writes `src/msl_tables.inc` locally. That file is
gitignored. It is not part of the published tree. `katan` is packed from
`lb/lbtrigf.c`'s `atanf_lookup` decimals with `struct.pack('>f')`. That
packing is not proven bit-identical: diff the 46 words against the parent
table before publishing the generator. If a word differs, this generator is
not the one to publish. `BITWISE_THRESHOLD_0`..`3` are read from the pinned
`#define`s in that file. `MTB_SILVER_RATIO` and `MTB_SILVER_CONJ` are packed
from the two pinned decimals, the same way as `katan`; diff those two words
as well. `kquad` and `kpoly` are read from a local disc image (`MELEE_DOL`)
at VA `0x803B9358` (8 words) and `0x803B9378` (10 words). `k4pim1` and the
three r2 constants have no address in the clone; the generator reads them
only from a local file (`MELEE_MSL_R2`) and refuses to invent an address.

`gen_stubs.sh` writes `stubs.c` at build time from `stub_values.txt`. The
values are port policy (zero or trap), not disc bytes. The generated banner
does not cite `docs/CONTRACT.md`. The parent script's banner did, so a hash
of `stubs.c` can differ in that comment only; each stub's object code does
not. The third column of `stub_values.txt` is not emitted.

## Third parties

melee-pc decompilation (`src/melee`, `src/sysdolphin`): no licence. It stays
with its rightsholders and is not relicensed here. The port code in melee-pc
(`src/pc` and the rest of that repo's port) is GPL-3.0-or-later, and the
upstream repo says the whole tree cannot be distributed under the GPL because
the game code cannot be relicensed. See
https://github.com/999sian/melee-pc/blob/master/licenses/LICENSE.md
and https://github.com/999sian/melee-pc/blob/master/README.md.

Aurora is MIT, copyright 2022 Luke Street:
https://github.com/encounter/aurora
and https://raw.githubusercontent.com/encounter/aurora/main/LICENSE.
`src/hwdata.c` (the two NTSC render modes) and `src/gxmath.c`
(`GXGetTexBufferSize`) are copies of Aurora sources, not disc dumps. Keep the
MIT notice with them. `mtx_fma.py` patches a copy of Aurora's `C_MTXConcat`
at build time; the Aurora statement is not stored in the script.

Slippi's ASM is GPL-3.0:
https://api.github.com/repos/project-slippi/slippi-ssbm-asm.
The C in `slippi_src.py` and the Slippi-shaped calls in `game_fma.py` are
transcriptions of that ASM. The FSF treats a translation as a modification:
https://www.gnu.org/licenses/gpl-faq.html#TranslateCode.
Those transcriptions are shipped as GPL-3.0-or-later. Code that only
reproduces retail `main.dol` behaviour is the same problem as the
decompilation: this project does not licence it.

`src/pcvalues.c` and `stub_values.txt` are this project's choices for port
symbols (stock Melee: no netplay, no recording, no UCF, 4:3). They are not
a dump of the disc.
