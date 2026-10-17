@echo off
rem SPDX-License-Identifier: GPL-3.0-or-later
rem Build the Melee Terraria mod with tModLoader's own toolchain and pack MeleeTerraria.tmod.
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Build-Terrasmash.ps1" %*
exit /b %ERRORLEVEL%
