# Licensing

*This file is not legal advice.*

## What is GPL-3.0-or-later

Every file in this repository that was written for Terrasmash — the tModLoader mod (C#), the native bridge, the
patch scripts, the build script and the converter tools — is:

```
Copyright (C) 2026 Darkame and Terrasmash contributors
SPDX-License-Identifier: GPL-3.0-or-later
```

The full license text is in [COPYING](COPYING).

C transcriptions of Project Slippi's ASM, when this repository includes them, stay under **GPL-3.0 only** (the license
of the original). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## What is NOT covered, and NOT included

- **Super Smash Bros. Melee** (disc, `main.dol`, `.dat`/`.usd`/`.ssm`/`.hps` files, models, music, sounds) is copyright
  Nintendo / HAL Laboratory. None of it is in this repository. You supply it from **your own legitimate copy**, on your
  own PC.
- **The decompiled game code** (doldecomp/melee, and `src/melee` / `src/sysdolphin` in melee-pc) publishes no license.
  This project does not include it and cannot license it. You clone melee-pc yourself and build against it.
- **`melee_core.dll`** — the compiled engine — combines that decompiled code with GPL code. It is therefore **never
  distributed** by this project: not in the repository, not in a release, not by link, not privately. Each player builds
  their own copy with the build script and keeps it.

## Why that matters for the GPL

The GPL's source-offer duties apply when someone *conveys* a binary. Publishing this source with [COPYING](COPYING)
satisfies the license for our code. A player who builds `melee_core.dll` for their own use does not convey it.
**Do not share your `melee_core.dll`** with anyone.

## Third parties

Third-party projects, their licenses and the notices they require are listed in
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Selling

The GPL allows a fee for conveying a copy, and this file adds no further restriction. This project is offered free,
and we ask you not to sell the mod or put it behind a paywall. The tModLoader community also forbids monetizing mods.
