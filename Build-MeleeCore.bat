@echo off
rem SPDX-License-Identifier: GPL-3.0-or-later
setlocal
rem Double-click build of melee_core.dll. No administrator rights.
cd /d "%~dp0"
powershell.exe -NoProfile -Sta -ExecutionPolicy Bypass -File "%~dp0scripts\native\Build-MeleeCore.ps1" %*
set "ERR=%ERRORLEVEL%"
if "%~1"=="" pause
exit /b %ERR%
