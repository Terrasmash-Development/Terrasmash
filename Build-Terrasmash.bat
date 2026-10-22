@echo off
rem SPDX-License-Identifier: GPL-3.0-or-later
rem Build the Melee Terraria mod with tModLoader's own toolchain and pack MeleeTerraria.tmod.
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Build-Terrasmash.ps1" %*
set "ERR=%ERRORLEVEL%"
rem A double-click window closes when the script ends. Wait for a key after a failure (exit code
rem other than 0) and after a run without arguments, so the result can be read. A script that
rem calls this file can set TERRASMASH_NO_PAUSE=1 to never wait.
set "WAIT="
if not "%ERR%"=="0" set "WAIT=1"
if "%~1"=="" set "WAIT=1"
if defined TERRASMASH_NO_PAUSE set "WAIT="
if defined WAIT (
    echo.
    if not "%ERR%"=="0" echo Build-Terrasmash did not finish cleanly - exit code %ERR%. Read the messages above.
    pause
)
exit /b %ERR%
