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

# The converters and the mod target net8.0, so the SDK has to be 8 or newer (6 and 7 stop with NETSDK1045).
$script:MinDotNetSdkMajor = 8

function Get-DotNetSdkVersions {
    # The versions that `dotnet --list-sdks` reports for this dotnet.exe; empty when it has no SDK.
    param([string]$Exe)
    $found = New-Object System.Collections.Generic.List[version]
    if ([string]::IsNullOrWhiteSpace($Exe)) { return @() }
    if (-not (Test-Path -LiteralPath $Exe)) { return @() }
    # Windows PowerShell 5.1 turns native stderr (2>&1) into a terminating error when
    # ErrorActionPreference is Stop. A warning from dotnet must mean "no SDK", not an abort.
    $ErrorActionPreference = 'Continue'
    $out = @()
    $code = 1
    try {
        $out = @(& $Exe --list-sdks 2>&1)
        $code = $LASTEXITCODE
    } catch {
        return @()
    }
    if ($code -ne 0) { return @() }
    foreach ($line in $out) {
        $m = [regex]::Match([string]$line, '^\s*(\d+)\.(\d+)\.(\d+)')
        if ($m.Success) { $found.Add([version]($m.Groups[1].Value + '.' + $m.Groups[2].Value + '.' + $m.Groups[3].Value)) }
    }
    return $found.ToArray()
}

function Test-DotNetSdk {
    param([string]$Exe)
    foreach ($v in @(Get-DotNetSdkVersions $Exe)) {
        if ($v.Major -ge $script:MinDotNetSdkMajor) { return $true }
    }
    return $false
}

function Get-DotNetCandidates {
    # Every dotnet.exe worth asking: the one bundled with tModLoader first, then the ones on the PATH, then Setup's.
    param([string]$BundledExe)
    $list = New-Object System.Collections.Generic.List[string]
    if ($BundledExe) { $list.Add($BundledExe) }
    $names = @()
    $ErrorActionPreference = 'Continue'
    try { $names = @(& where.exe dotnet 2>&1) } catch { $names = @() }
    foreach ($exe in $names) {
        if ($exe -is [System.Management.Automation.ErrorRecord]) { continue }
        $path = ([string]$exe).Trim().Trim('"')
        if ([string]::IsNullOrWhiteSpace($path)) { continue }
        if (-not $list.Contains($path)) { $list.Add($path) }
    }
    $cmd = $null
    try { $cmd = Get-Command dotnet -ErrorAction SilentlyContinue } catch { $cmd = $null }
    if ($cmd -and $cmd.Source -and -not $list.Contains([string]$cmd.Source)) { $list.Add([string]$cmd.Source) }
    # Last, the copy that Setup keeps in the data folder (Use-PortableDotNet of SetupTools.ps1).
    if ($script:PortableDotNetExe -and -not $list.Contains([string]$script:PortableDotNetExe)) { $list.Add([string]$script:PortableDotNetExe) }
    return $list.ToArray()
}

function Get-DotNetSdk {
    # Of the usable SDKs: a 64-bit one before a 32-bit one, and one with 8.x (what the converters and the mod
    # target) before one that only has newer versions; otherwise in the order of the candidates.
    param([string]$BundledExe)
    $usable = @(Get-DotNetCandidates $BundledExe | Where-Object { Test-DotNetSdk $_ })
    if ($usable.Count -eq 0) { return $null }
    $x86 = ${env:ProgramFiles(x86)}
    $wide = @($usable | Where-Object { -not $x86 -or -not $_.StartsWith($x86 + '\', [System.StringComparison]::OrdinalIgnoreCase) })
    if ($wide.Count -eq 0) { $wide = $usable }
    foreach ($exe in $wide) {
        if (@(Get-DotNetSdkVersions $exe | Where-Object { $_.Major -eq $script:MinDotNetSdkMajor }).Count -gt 0) { return $exe }
    }
    return $wide[0]
}

function Get-DotNetSdkReport {
    # For the message when there is no usable SDK: which SDKs were found, if any.
    param([string]$BundledExe)
    $parts = New-Object System.Collections.Generic.List[string]
    foreach ($exe in @(Get-DotNetCandidates $BundledExe)) {
        $versions = @(Get-DotNetSdkVersions $exe)
        if ($versions.Count -gt 0) { $parts.Add(('{0} ({1})' -f ($versions -join ', '), (Split-Path -Parent $exe))) }
    }
    if ($parts.Count -eq 0) {
        return 'No .NET SDK was found on this PC. The dotnet folder inside tModLoader is only the runtime.'
    }
    return ('Only older .NET SDKs were found: ' + ($parts -join '; ') + '. The converters and the mod need version ' + $script:MinDotNetSdkMajor + ' or newer.')
}

function Get-DotNetSdkNote {
    # A reminder, not an error. A newer SDK does not carry the .NET 8 targeting pack, so with only SDK 9 or 10
    # the first build downloads it from NuGet (internet needed once). $null when an 8.x SDK or the pack is there.
    param([string]$Exe)
    $versions = @(Get-DotNetSdkVersions $Exe)
    foreach ($v in $versions) { if ($v.Major -eq 8) { return $null } }
    $packs = Join-Path (Split-Path -Parent $Exe) 'packs\Microsoft.NETCore.App.Ref'
    if ((Test-Path -LiteralPath $packs) -and @(Get-ChildItem -LiteralPath $packs -Directory -Filter '8.*' -ErrorAction SilentlyContinue).Count -gt 0) { return $null }
    return ('Only .NET SDK ' + ($versions -join ', ') + ' was found. The converters and the mod target net8.0, so the first build downloads the .NET 8 targeting pack from NuGet and needs an internet connection once. Installing the .NET 8 SDK avoids that.')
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

# Used by Build-Terrasmash (to skip step 4) and by Setup's check before the long work. They need
# Get-TerrasmashTreeHash of TerrasmashRoot.ps1.
function Get-ModFingerprint {
    # A hash of what goes into MeleeTerraria.tmod: the source files that Copy-ModTree copies, the generated files and the
    # tModLoader version. Dates are no help: a ZIP of the repository gives every file the date of its commit, which can be
    # older than a .tmod the player built from the previous version.
    param([string]$Tree, [string]$Generated, $Install)
    $skipDirs = @('tools', 'docs', 'workflow', 'bin', 'obj', '.git', '.vs', '__pycache__')
    $skipExt = @('.md', '.dll', '.exe', '.tmod', '.wav', '.hps', '.dat', '.iso', '.bin', '.pdb', '.obj')
    $tmlVersion = ''
    try { $tmlVersion = [string](Get-Item -LiteralPath (Join-Path $Install.Root 'tModLoader.dll')).VersionInfo.FileVersion } catch { $tmlVersion = '' }
    $mod = Get-TerrasmashTreeHash -BaseDir $Tree -Paths @('.') -SkipDirNames $skipDirs -SkipExtensions $skipExt -Salt ('mod-fingerprint-1' + "`n" + 'tml=' + $tmlVersion)
    $gen = ''
    if (Test-Path -LiteralPath $Generated) {
        $gen = Get-TerrasmashTreeHash -BaseDir $Generated -Paths @('.') -SkipDirNames $skipDirs -SkipExtensions $skipExt -Salt 'generated'
    }
    return ($mod + ':' + $gen)
}

function Get-ModFileSha256 {
    param([string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($stream)) -replace '-', '').ToLowerInvariant()
    } finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}

function Write-ModStamp {
    # Two lines: what was packed (the fingerprint of the code) and the SHA-256 of the .tmod that came out.
    param([string]$StampFile, [string]$Fingerprint, [string]$Tmod)
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($StampFile, $Fingerprint + "`n" + (Get-ModFileSha256 $Tmod) + "`n", $utf8)
}

function Test-ModUpToDate {
    # True when the .tmod is the very file that was packed here, and from the code of this checkout. A stamp
    # without the file hash (older scripts) is not current: the mod is packed once again.
    param([string]$Tmod, [string]$Fingerprint, [string]$StampFile)
    if (-not (Test-Path -LiteralPath $Tmod)) { return $false }
    if (-not [System.IO.File]::Exists($StampFile)) { return $false }
    $lines = @(([System.IO.File]::ReadAllText($StampFile)).Trim() -split "`r?`n")
    if ($lines.Count -ne 2 -or $lines[0] -ne $Fingerprint) { return $false }
    try { return ($lines[1] -eq (Get-ModFileSha256 $Tmod)) } catch { return $false }
}
