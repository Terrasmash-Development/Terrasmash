#requires -Version 5.1
# SPDX-License-Identifier: GPL-3.0-or-later
# TerrasmashRoot.ps1 — the one helper for the player data root.
# Dot-source it (no param block, so the caller's variables stay intact) or run it:
#   powershell -File scripts\common\TerrasmashRoot.ps1 [-Root <path>] [-ChangeRoot] [-Quiet]
# A direct run prints one line on the success stream: the absolute root. Messages go to the host.
# Rules match the publish contract: pointer file, Enter = default, -Root, -ChangeRoot.

$script:TerrasmashMinFreeBytes = 4294967296
# 4 GiB. The raw disc image is 1459978240 bytes and the extract is the same order of size;
# converter pictures sit on top. A measured minimum from a clean machine is not in the design notes yet.

$script:TerrasmashSubdirs = @(
    'native',
    'files',
    'css',
    'hud',
    'models',
    'models\effects',
    'results',
    'audio_us',
    'sss',
    'toolchain',
    'build'
)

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

function Get-TerrasmashSaveDir {
    return [System.IO.Path]::Combine((Get-TerrasmashDocumentsDir), 'My Games', 'Terraria', 'tModLoader')
}

function Get-TerrasmashPointerPath {
    return [System.IO.Path]::Combine((Get-TerrasmashSaveDir), 'Terrasmash.root.txt')
}

function Get-TerrasmashDefaultRoot {
    return [System.IO.Path]::Combine((Get-TerrasmashSaveDir), 'Terrasmash')
}

function Write-TerrasmashHost {
    param([string]$Message)
    if (-not $script:TerrasmashQuiet) { Write-Host $Message }
}

function Get-TerrasmashFullPath {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $null }
    $trim = $Path.Trim().Trim('"').Trim("'")
    if ([string]::IsNullOrWhiteSpace($trim)) { return $null }
    try {
        if (-not [System.IO.Path]::IsPathRooted($trim)) {
            $trim = [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $trim))
        } else {
            $trim = [System.IO.Path]::GetFullPath($trim)
        }
    } catch {
        return $null
    }
    # Keep a drive root intact. TrimEnd would turn D:\ into D:.
    if ($trim.Length -gt 3) { $trim = $trim.TrimEnd('\') }
    return $trim
}

function Test-TerrasmashRootAllowed {
    param([string]$Full)
    if ([string]::IsNullOrWhiteSpace($Full)) { return $false }
    $mods = [System.IO.Path]::Combine((Get-TerrasmashSaveDir), 'Mods')
    if ([string]::Equals($Full, $mods.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase)) { return $false }
    if ($Full -match '(?i)\\ModSources(\\|$)') { return $false }
    return $true
}

function Read-TerrasmashPointer {
    # Missing, empty, or not an existing directory -> the default root. Does not create anything.
    $pointer = Get-TerrasmashPointerPath
    $fallback = Get-TerrasmashDefaultRoot
    if (-not [System.IO.File]::Exists($pointer)) { return $fallback }
    $text = [System.IO.File]::ReadAllText($pointer)
    $line = ($text -split "`r`n|`n|`r", 2)[0]
    $full = Get-TerrasmashFullPath $line
    if (-not $full -or -not (Test-TerrasmashRootAllowed $full) -or -not [System.IO.Directory]::Exists($full)) {
        Write-TerrasmashHost "The pointer is not a valid folder. Using the default."
        return $fallback
    }
    return $full
}

function Set-TerrasmashPointer {
    param([Parameter(Mandatory = $true)][string]$Full)
    $pointer = Get-TerrasmashPointerPath
    $dir = [System.IO.Path]::GetDirectoryName($pointer)
    [System.IO.Directory]::CreateDirectory($dir) | Out-Null
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($pointer, $Full + "`n", $utf8)
}

function Test-TerrasmashFreeSpace {
    param([Parameter(Mandatory = $true)][string]$Full)
    $root = [System.IO.Path]::GetPathRoot($Full)
    if ([string]::IsNullOrWhiteSpace($root)) {
        throw 'Cannot determine the drive of the data folder.'
    }
    try {
        $drive = New-Object System.IO.DriveInfo ($root)
    } catch {
        throw "Cannot measure the free space on $root."
    }
    if (-not $drive.IsReady) { throw "Drive $root is not ready." }
    if ($drive.AvailableFreeSpace -lt $script:TerrasmashMinFreeBytes) {
        throw ("Not enough free space on {0}: there are {1} bytes and at least {2} (4 GiB) are required. " +
            "The disc extract takes about 1459978240 bytes, plus the converted images.") -f $root, $drive.AvailableFreeSpace, $script:TerrasmashMinFreeBytes
    }
}

function Initialize-TerrasmashRoot {
    param([Parameter(Mandatory = $true)][string]$Full)
    if (-not (Test-TerrasmashRootAllowed $Full)) {
        throw 'That folder cannot be used: it is the tModLoader Mods folder or it is inside ModSources. Choose another one.'
    }
    try {
        [System.IO.Directory]::CreateDirectory($Full) | Out-Null
    } catch {
        throw "Cannot create the data folder: $Full"
    }
    $probe = [System.IO.Path]::Combine($Full, '.__terrasmash_write_test')
    try {
        $utf8 = New-Object System.Text.UTF8Encoding $false
        [System.IO.File]::WriteAllText($probe, 'ok', $utf8)
    } catch {
        throw "Cannot write to the data folder: $Full"
    } finally {
        if ([System.IO.File]::Exists($probe)) {
            try { [System.IO.File]::Delete($probe) } catch { }
        }
    }
    Test-TerrasmashFreeSpace $Full
    foreach ($sub in $script:TerrasmashSubdirs) {
        [System.IO.Directory]::CreateDirectory([System.IO.Path]::Combine($Full, $sub)) | Out-Null
    }
}

function Read-TerrasmashFolderDialog {
    param([string]$Start)
    try {
        if ([System.Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {
            Write-TerrasmashHost 'The folder window cannot be opened. Type the path.'
            return $null
        }
        Add-Type -AssemblyName System.Windows.Forms
        $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
        $dlg.Description = 'Terrasmash data folder. If you cancel, type the path; Enter keeps the default.'
        $dlg.ShowNewFolderButton = $true
        if ($Start -and [System.IO.Directory]::Exists($Start)) { $dlg.SelectedPath = $Start }
        $result = $dlg.ShowDialog()
        if ($result -eq [System.Windows.Forms.DialogResult]::OK -and $dlg.SelectedPath) {
            return $dlg.SelectedPath
        }
    } catch {
        Write-TerrasmashHost 'The folder window did not open. Type the path.'
    }
    return $null
}

function Read-TerrasmashChoice {
    param([string]$Current)
    $default = Get-TerrasmashDefaultRoot
    Write-TerrasmashHost ''
    Write-TerrasmashHost 'Terrasmash data folder (DLL, extracted disc, converted images).'
    Write-TerrasmashHost "Default (Enter): $default"
    if ($Current -and $Current -ne $default) {
        Write-TerrasmashHost "Current: $Current  (type current to keep it)"
    }
    Write-TerrasmashHost 'Type a path, or type browse to open the window. If you cancel the window, type the path; Enter keeps the default.'
    $answer = Read-Host 'Folder'
    if ($null -eq $answer) { $answer = '' }
    $answer = $answer.Trim().Trim('"')
    if ($answer -eq '') { return $default }
    if (($answer -eq 'current' -or $answer -eq 'actual') -and $Current) { return $Current }
    if ($answer -eq 'browse' -or $answer -eq '*') {
        $picked = Read-TerrasmashFolderDialog $default
        if ($picked) { return $picked }
        Write-TerrasmashHost 'Type the full path. Enter keeps the default.'
        $typed = Read-Host 'Folder'
        if ($null -eq $typed) { $typed = '' }
        $typed = $typed.Trim().Trim('"')
        if ($typed -eq '') { return $default }
        return $typed
    }
    return $answer
}

function Resolve-TerrasmashRoot {
    param(
        [string]$Root,
        [switch]$ChangeRoot,
        [switch]$Quiet
    )
    if ($Quiet) { $script:TerrasmashQuiet = $true }
    $chosen = $null
    if (-not [string]::IsNullOrWhiteSpace($Root)) {
        $chosen = $Root
    } elseif ($ChangeRoot) {
        $interactive = $true
        try { $interactive = -not [Console]::IsInputRedirected } catch { $interactive = $true }
        if (-not $interactive) {
            throw '-Root <path> is required when there is no console. -ChangeRoot only asks if you can type.'
        }
        $chosen = Read-TerrasmashChoice (Read-TerrasmashPointer)
    } else {
        $pointerPath = Get-TerrasmashPointerPath
        $havePointer = [System.IO.File]::Exists($pointerPath)
        $fromPointer = Read-TerrasmashPointer
        $default = Get-TerrasmashDefaultRoot
        # A missing pointer on a first run should ask. A pointer that fell back to the default
        # because it was invalid already printed a line; do not ask again.
        if ($havePointer) {
            $chosen = $fromPointer
        } else {
            $interactive = $true
            try { $interactive = -not [Console]::IsInputRedirected } catch { $interactive = $true }
            if ($interactive) {
                $chosen = Read-TerrasmashChoice $default
            } else {
                $chosen = $default
            }
        }
    }
    $full = Get-TerrasmashFullPath $chosen
    if (-not $full) { throw "Invalid data path: $chosen" }
    Initialize-TerrasmashRoot $full
    Set-TerrasmashPointer $full
    Write-TerrasmashHost "Data folder: $full"
    return $full
}

if ($MyInvocation.InvocationName -ne '.') {
    $script:TerrasmashQuiet = $false
    $rootArg = $null
    $change = $false
    try {
        for ($i = 0; $i -lt $args.Count; $i++) {
            $tok = [string]$args[$i]
            if ($tok -eq '-Root') {
                $i++
                if ($i -ge $args.Count) { throw 'The path after -Root is missing.' }
                $rootArg = [string]$args[$i]
            } elseif ($tok -eq '-ChangeRoot') {
                $change = $true
            } elseif ($tok -eq '-Quiet') {
                $script:TerrasmashQuiet = $true
            } else {
                throw "Unknown argument: $tok"
            }
        }
        $resolved = Resolve-TerrasmashRoot -Root $rootArg -ChangeRoot:$change -Quiet:$script:TerrasmashQuiet
        Write-Output $resolved
        exit 0
    } catch {
        Write-Host ("ERROR: " + $_.Exception.Message)
        exit 1
    }
}
