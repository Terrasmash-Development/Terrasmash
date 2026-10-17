@echo off
rem SPDX-License-Identifier: GPL-3.0-or-later
rem Player setup: native DLL, disc extract, converters, then the mod.
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Setup-Terrasmash.ps1" %*
exit /b %ERRORLEVEL%
