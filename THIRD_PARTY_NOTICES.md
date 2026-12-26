# Terrasmash — third-party notices

*This file is not legal advice.*

## Your code in this repository
Copyright (C) 2026 Darkame and Terrasmash contributors  
SPDX-License-Identifier: GPL-3.0-or-later  
The full license is in COPYING.  
This license covers only code these contributors wrote.  

## melee-pc port
Copyright (C) 2026 the melee-pc contributors  
The port code (src/pc, tools, platforms, cmake, .github) is  
GPL-3.0-or-later.  
https://github.com/999sian/melee-pc  
This repository does not vendor that port. You clone it yourself  
and build against it.  

The decompiled game code in melee-pc src/melee and src/sysdolphin  
is not licensed. Super Smash Bros. Melee is copyright Nintendo /  
HAL Laboratory. Neither doldecomp/melee nor melee-pc nor this  
repository grants permission to copy, modify, or redistribute it.  
https://github.com/doldecomp/melee  
https://github.com/999sian/melee-pc/blob/master/licenses/LICENSE.md  
Do not add those directories, a disc image, or melee_core.dll  
to this repository.  

## aurora
Copyright (c) 2022 Luke Street  
MIT License  
https://github.com/encounter/aurora  
A local build links libaurora_mtx.a. The MIT notice above must  
travel with any copy of aurora source and with any binary that  
contains it.  

## musl (src/pc/libm in melee-pc)
Copyright © 2005-2020 Rich Felker, et al.  
MIT License  
https://git.musl-libc.org/cgit/musl/  
Individual math files also carry Sun Microsystems (1993, 2004)  
or Bruce D. Evans (2003-2009) notices. Those notices stay in  
the files. They are compiled from the user's melee-pc clone.  

## SDL3
Copyright (C) 1997-2026 Sam Lantinga <slouken@libsdl.org>  
zlib License  
https://github.com/libsdl-org/SDL  
Fetched by a melee-pc configure. Not linked into melee_core.dll.  

## Dawn
Apache License 2.0  
https://www.apache.org/licenses/LICENSE-2.0  
Generated WebGPU headers: BSD-3-Clause,  
Copyright (c) 2019, "WebGPU native" developers  
Fetched by a melee-pc configure. Not linked into melee_core.dll.  

## nod
Copyright 2021 Luke Street  
MIT OR Apache-2.0  
https://github.com/encounter/nod  
Fetched by a melee-pc configure. Not linked into melee_core.dll.  

## RmlUi
Copyright (c) 2008-2014 CodePoint Ltd, Shift Technology Ltd, and contributors  
Copyright (c) 2019-2026 The RmlUi Team, and contributors  
MIT License  
https://github.com/mikke89/RmlUi  
Used by the melee-pc launcher. Not linked into melee_core.dll.  

## Liberation Sans
Digitized data copyright (c) 2010 Google Corporation  
with Reserved Font Arimo, Tinos and Cousine.  
Copyright (c) 2012 Red Hat, Inc.  
with Reserved Font Name Liberation.  
SIL Open Font License 1.1  
http://scripts.sil.org/OFL  
Ships with melee-pc (resources/font.ttf). Not in this repository.  

## Project Slippi ASM
https://github.com/project-slippi/slippi-ssbm-asm  
GNU General Public License v3.0 (the repository license file is  
GPL version 3; GitHub reports SPDX GPL-3.0).  
C transcriptions of those codes, when this repository includes them, are modifications  
of that GPL work and stay under GPL-3.0.  
Slippi Dolphin (Ishiiruka) is a separate program, GPL-2.0 / GPLv2+,  
and is not part of this build.  
https://github.com/project-slippi/Ishiiruka  

## libmelee
GNU Lesser General Public License v3.0  
https://github.com/altf4/libmelee  
Used as an installed Python package by development trace tools.  
Action-name strings copied into EngineTrace.cs come from that package.  
This repository does not vendor libmelee.  

## HSDLib / HSDRaw
Copyright (c) 2021 Ploaj  
MIT License  
https://github.com/Ploaj/HSDLib  
Downloaded at setup time from the upstream release  
https://github.com/Ploaj/HSDLib/releases/download/LatestCommit/HSDRAW.zip  
Not shipped in this repository.  
Build-time reference for the converters. Do not ship HSDRaw.dll  
without this notice. Do not ship files converted from a disc.  

## hps_decode
Copyright (c) 2023 Daryl Pinto  
MIT License  
https://github.com/DarylPinto/hps_decode  
The .hps layout comment in HpsStream.cs cites HPS-LAYOUT.md.  
The decoder itself is not included.  

## tModLoader
Copyright 2019 tModLoader Team  
MIT License  
https://github.com/tModLoader/tModLoader  
This mod runs on tModLoader. It does not relicense tModLoader.  
Any published tModLoader.targets must keep the MIT notice above.  

## FNA
FNA - Copyright 2009-2024 Ethan Lee and the MonoGame Team  
Microsoft Public License (Ms-PL)  
https://github.com/FNA-XNA/FNA  
Supplied by the user's tModLoader install. Not vendored here.  

## Newtonsoft.Json
Copyright (c) 2007 James Newton-King  
MIT License  
https://github.com/JamesNK/Newtonsoft.Json  
Supplied by the user's tModLoader install. Not vendored here.  

## Boss Checklist
A separate tModLoader mod. This project calls it when it is loaded  
and does not vendor it.  
https://github.com/JavidPack/BossChecklist  
GitHub reports no detected license (license: null).  

## Calamity Mod
Proprietary to Azafure, LLC. All rights reserved.  
https://github.com/CalamityTeam/CalamityModPublic/blob/master/LICENSE.md  
This repository does not include Calamity source, assets, or music.  
Class names in the boss table are identifiers only.  

## GCC runtime
libgcc and libstdc++ are covered by GPL-3.0-or-later with the  
GCC Runtime Library Exception 3.1.  
Copyright © 2009 Free Software Foundation, Inc.  
https://www.gnu.org/licenses/gcc-exception-3.1.en.html  
A local DLL link uses -static-libgcc -static-libstdc++.  
Do not distribute that DLL.  

## Python
Copyright © 2001 Python Software Foundation; All Rights Reserved  
Python Software Foundation License Version 2  
https://docs.python.org/3/license.html  
Build-time tool. Not vendored.  

## Ninja
Apache License 2.0  
https://github.com/ninja-build/ninja  
Build-time tool. Not vendored.  

## Input Prompts Pixel (button pictures)
Version 1.0, created and distributed by Kenney (www.kenney.nl)  
Creative Commons Zero (CC0 1.0)  
https://kenney.nl/assets/input-prompts-pixel  
http://creativecommons.org/publicdomain/zero/1.0/  
source/Assets/UI/InputPrompts/tilemap_packed.png (unchanged) and its License.txt.  

## Controller pictures
source/Assets/UI/Controllers/*.png (xbox, playstation, switch, gamecube, generic, keyboard): pixel art made for Terrasmash by the project author.  
source/icon.png, source/icon_small.png: the Terrasmash logo by the project author, over background art from *Terraria* (Re-Logic; not covered by this project's license).  
source/Common/UI/Css/CssTerrarianCell.cs: the Terrarian drawn on the character select screen follows the classic character sprite of *Terraria* (Re-Logic; not covered by this project's license).  

## Images and fonts in this repository
Assets/Blank_Head.png, Blank_Body.png, Blank_Legs.png are handmade  
transparent equipment placeholders.  
Assets/Terrasmash/FinalDestinationTile.png is an original tile sheet.  
No third-party font file is included. HUD lettering is read from  
the user's own disc at convert time.  

## Not included
melee_core.dll, main.dol, disc images, .dat/.usd/.ssm/.hps extracts,  
character models, music, any sound effects (including se_common_lifeup.wav), Nintendo logos,  
Super Smash Bros. wordmarks, Kirby artwork from other games,  
HSDRaw.dll (downloaded at setup, not shipped in this repository), Calamity, and Boss Checklist.  
