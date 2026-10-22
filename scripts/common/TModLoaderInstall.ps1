#requires -Version 5.1
# SPDX-License-Identifier: GPL-3.0-or-later
# Finds the Steam tModLoader install (registry + libraryfolders.vdf) and whether the game is running.
# Functions only: no param block, so a dot-source does not clobber the caller.
# App id 1281930 is the id in steamapps\appmanifest_1281930.acf ("name" "tModLoader").

$script:TModLoaderAppId = '1281930'

function Get-TerrasmashDocumentsDir {
    # The real Documents folder. With OneDrive folder backup (or a relocated Documents) it is not
    # %USERPROFILE%\Documents, and tModLoader saves under [Environment]::GetFolderPath('MyDocuments').
    # Keep this function identical in common\TerrasmashRoot.ps1, common\TModLoaderInstall.ps1 and native\TerrasmashRoot.ps1.
    $docs = $null
    try { $docs = [Environment]::GetFolderPath('MyDocuments') } catch { $docs = $null }
    if ([string]::IsNullOrWhiteSpace($docs)) {
        if ([string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
            throw 'Cannot find the Documents folder: USERPROFILE is empty.'
        }
        $docs = [System.IO.Path]::Combine($env:USERPROFILE, 'Documents')
    }
    return $docs
}

function Get-TerrasmashTmlSaveDir {
    return [System.IO.Path]::Combine((Get-TerrasmashDocumentsDir), 'My Games', 'Terraria', 'tModLoader')
}

function Get-SteamInstallDir {
    $keys = @(
        'HKCU:\Software\Valve\Steam',
        'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam',
        'HKLM:\SOFTWARE\Valve\Steam'
    )
    foreach ($key in $keys) {
        try {
            $item = Get-ItemProperty -Path $key -ErrorAction Stop
        } catch { continue }
        foreach ($name in @('SteamPath', 'InstallPath')) {
            $value = $item.$name
            if ($value -and (Test-Path -LiteralPath $value)) { return $value }
        }
    }
    $candidates = @()
    if (${env:ProgramFiles(x86)}) { $candidates += (Join-Path ${env:ProgramFiles(x86)} 'Steam') }
    if ($env:ProgramFiles) { $candidates += (Join-Path $env:ProgramFiles 'Steam') }
    foreach ($cand in $candidates) {
        if (Test-Path -LiteralPath (Join-Path $cand 'steamapps')) { return $cand }
    }
    return $null
}

function Read-SteamLibraryPaths {
    param([string]$VdfPath)
    $all = New-Object System.Collections.Generic.List[string]
    $preferred = New-Object System.Collections.Generic.List[string]
    if (-not (Test-Path -LiteralPath $VdfPath)) { return @{ All = $all; Preferred = $preferred } }
    $lines = [System.IO.File]::ReadAllLines($VdfPath)
    $current = $null
    $currentHasApp = $false
    foreach ($line in $lines) {
        if ($line -match '"path"\s+"([^"]+)"') {
            if ($current -and $currentHasApp) { $preferred.Add($current) | Out-Null }
            $current = $Matches[1].Replace('\\', '\')
            $currentHasApp = $false
            $all.Add($current) | Out-Null
        } elseif ($current -and $line -match ('"' + $script:TModLoaderAppId + '"')) {
            $currentHasApp = $true
        }
    }
    if ($current -and $currentHasApp) { $preferred.Add($current) | Out-Null }
    return @{ All = $all; Preferred = $preferred }
}

function Test-TModLoaderLayout {
    param([string]$Dir)
    if ([string]::IsNullOrWhiteSpace($Dir)) { return $false }
    $dll = Join-Path $Dir 'tModLoader.dll'
    $dotnet = Join-Path $Dir 'dotnet\dotnet.exe'
    $targets = Join-Path $Dir 'tMLMod.targets'
    return (Test-Path -LiteralPath $dll) -and (Test-Path -LiteralPath $dotnet) -and (Test-Path -LiteralPath $targets)
}

function Get-TModLoaderInstall {
    $steam = Get-SteamInstallDir
    $libraries = New-Object System.Collections.Generic.List[string]
    $preferred = New-Object System.Collections.Generic.List[string]
    if ($steam) {
        $libraries.Add($steam) | Out-Null
        foreach ($vdf in @(
                (Join-Path $steam 'steamapps\libraryfolders.vdf'),
                (Join-Path $steam 'config\libraryfolders.vdf')
            )) {
            $parsed = Read-SteamLibraryPaths $vdf
            foreach ($p in $parsed.All) { if (-not $libraries.Contains($p)) { $libraries.Add($p) | Out-Null } }
            foreach ($p in $parsed.Preferred) { if (-not $preferred.Contains($p)) { $preferred.Add($p) | Out-Null } }
        }
    }
    $ordered = New-Object System.Collections.Generic.List[string]
    foreach ($p in $preferred) { $ordered.Add($p) | Out-Null }
    foreach ($p in $libraries) { if (-not $ordered.Contains($p)) { $ordered.Add($p) | Out-Null } }

    foreach ($lib in $ordered) {
        $dir = Join-Path $lib 'steamapps\common\tModLoader'
        if (Test-TModLoaderLayout $dir) {
            return [pscustomobject]@{
                Root          = $dir
                DotNet        = (Join-Path $dir 'dotnet\dotnet.exe')
                Targets       = (Join-Path $dir 'tMLMod.targets')
                SaveDir       = (Get-TerrasmashTmlSaveDir)
                ModsDir       = (Join-Path (Get-TerrasmashTmlSaveDir) 'Mods')
                ModSourcesDir = (Join-Path (Get-TerrasmashTmlSaveDir) 'ModSources')
                Steam         = $steam
            }
        }
    }
    $where = 'Steam was not found.'
    if ($steam) { $where = "Steam is at $steam, but no library has tModLoader (tModLoader.dll, dotnet\dotnet.exe and tMLMod.targets)." }
    throw ($where + ' Install tModLoader from Steam and run this file again. This script does not download anything.')
}

function Test-DotNetSdk {
    param([string]$Exe)
    if ([string]::IsNullOrWhiteSpace($Exe)) { return $false }
    if (-not (Test-Path -LiteralPath $Exe)) { return $false }
    # Windows PowerShell 5.1 turns native stderr (2>&1) into a terminating error when
    # ErrorActionPreference is Stop. A warning from dotnet must mean "no SDK", not an abort.
    $ErrorActionPreference = 'Continue'
    $out = @()
    $code = 1
    try {
        $out = @(& $Exe --list-sdks 2>&1)
        $code = $LASTEXITCODE
    } catch {
        return $false
    }
    if ($code -ne 0) { return $false }
    foreach ($line in $out) {
        if ([string]$line -match '\d+\.\d+\.\d+') { return $true }
    }
    return $false
}

function Get-DotNetSdk {
    param([string]$BundledExe)
    if ($BundledExe -and (Test-DotNetSdk $BundledExe)) { return $BundledExe }
    $names = @()
    $ErrorActionPreference = 'Continue'
    try { $names = @(& where.exe dotnet 2>&1) } catch { $names = @() }
    foreach ($exe in $names) {
        if ($exe -is [System.Management.Automation.ErrorRecord]) { continue }
        $path = ([string]$exe).Trim().Trim('"')
        if ([string]::IsNullOrWhiteSpace($path)) { continue }
        if ($BundledExe -and $path -eq $BundledExe) { continue }
        if (Test-DotNetSdk $path) { return $path }
    }
    $cmd = $null
    try { $cmd = Get-Command dotnet -ErrorAction SilentlyContinue } catch { $cmd = $null }
    if ($cmd -and (Test-DotNetSdk $cmd.Source)) { return $cmd.Source }
    return $null
}

function Test-TModLoaderRunning {
    $hits = New-Object System.Collections.Generic.List[string]
    try {
        $procs = Get-CimInstance Win32_Process -ErrorAction Stop
        foreach ($proc in $procs) {
            $name = [string]$proc.Name
            $cmd = [string]$proc.CommandLine
            if ($name -eq 'tModLoader.exe') { $hits.Add("$name pid $($proc.ProcessId)") | Out-Null; continue }
            if ($cmd -match 'tModLoader\.dll') { $hits.Add("$name pid $($proc.ProcessId)") | Out-Null }
        }
    } catch {
        foreach ($proc in @(Get-Process -ErrorAction SilentlyContinue)) {
            $title = ''
            try { $title = [string]$proc.MainWindowTitle } catch { $title = '' }
            if ($proc.ProcessName -match 'tModLoader' -or $title -match 'tModLoader') {
                $hits.Add("$($proc.ProcessName) pid $($proc.Id)") | Out-Null
            }
        }
    }
    return @($hits)
}
