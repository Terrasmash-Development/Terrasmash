#requires -Version 5.1
# SPDX-License-Identifier: GPL-3.0-or-later
# TerrasmashRoot.ps1 — the one helper for the player data root.
# Dot-source it (no param block, so the caller's variables stay intact) or run it:
#   powershell -File scripts\common\TerrasmashRoot.ps1 [-Root <path>] [-ChangeRoot] [-Quiet]
# A direct run prints one line on the success stream: the absolute root. Messages go to the host.
# Rules match the publish contract: pointer file, Enter = default, -Root, -ChangeRoot.

# The one free-space floor of the whole install, checked once, before anything is written: 8 GiB, which
# covers the disc extract (1459978240 bytes), the converted pictures and models, and the compiler with its
# downloads and build (about 1.7 GB measured). It is a margin, not a measurement of a clean machine.
# Setup replaces it with $script:MinFreeBytes of scripts\native\pins.ps1, so TERRASMASH_MIN_FREE_BYTES
# changes it everywhere; what the data folder already holds is subtracted (see Test-TerrasmashFreeSpace).
$script:TerrasmashMinFreeBytes = 8GB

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

# The engine takes the data folder as an ANSI string and the host passes only plain ASCII (code points up to
# 127, under 1024 bytes). With any other character the engine does not start in the game. The length limit
# keeps the longest file Setup writes below the 260 characters that .NET Framework file calls accept.
$script:TerrasmashMaxRootChars = 150

function Test-TerrasmashAscii {
    param([string]$Text)
    if ($null -eq $Text) { return $true }
    foreach ($ch in $Text.ToCharArray()) {
        if ([int]$ch -gt 127) { return $false }
    }
    return $true
}

function Get-TerrasmashAsciiSuggestion {
    # A folder at the root of the system drive: short and plain ASCII on every Windows. It is not the
    # repository itself (a clone at C:\Terrasmash): then the next name is used.
    $drive = [string]$env:SystemDrive
    if ($drive.Length -lt 2) { $drive = 'C:' }
    $repo = $script:TerrasmashRepoRoot
    if ([string]::IsNullOrWhiteSpace($repo)) { $repo = $script:RepoRoot }
    $cand = $null
    foreach ($leaf in @('Terrasmash', 'TerrasmashData', 'TerrasmashFiles')) {
        $cand = $drive.TrimEnd('\') + '\' + $leaf
        if (-not (Test-TerrasmashInsideRepo -Path $cand -RepoRoot $repo)) { return $cand }
    }
    return $cand
}

function Test-TerrasmashUnderOneDrive {
    # With OneDrive folder backup the Documents folder, and everything below it, is uploaded to the cloud.
    param([string]$Path)
    foreach ($name in @('OneDrive', 'OneDriveConsumer', 'OneDriveCommercial')) {
        $base = [Environment]::GetEnvironmentVariable($name)
        if ([string]::IsNullOrWhiteSpace($base)) { continue }
        if ($Path.StartsWith($base.TrimEnd('\') + '\', [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

function Get-TerrasmashStandardRootProblem {
    # Why the usual default (under the tModLoader save folder) should not be offered, or $null when it is fine.
    param([string]$Standard)
    if (-not (Test-TerrasmashAscii $Standard)) { return 'the engine cannot open a path with accents or other non-ASCII characters' }
    if ($Standard.Length -gt $script:TerrasmashMaxRootChars) { return 'the path is too long' }
    if ($Standard.StartsWith('\\')) { return 'it is on a network share' }
    if (Test-TerrasmashUnderOneDrive $Standard) { return 'it is inside OneDrive, which would upload several GB of game data' }
    return $null
}

function Get-TerrasmashStandardRoot {
    return [System.IO.Path]::Combine((Get-TerrasmashSaveDir), 'Terrasmash')
}

function Get-TerrasmashDefaultRoot {
    # The usual default sits under the tModLoader save folder. A plain local folder is offered instead when
    # that path has a non-ASCII character (the engine could not read it), is too long, is on a network share
    # (no free-space check, no drive letter) or is inside OneDrive (several GB of game data would be uploaded).
    # The pointer file stays in the tModLoader folder either way, so the mod finds the data.
    $standard = Get-TerrasmashStandardRoot
    if (Get-TerrasmashStandardRootProblem $standard) { return (Get-TerrasmashAsciiSuggestion) }
    return $standard
}

function Test-TerrasmashInteractive {
    $interactive = $true
    try { $interactive = -not [Console]::IsInputRedirected } catch { $interactive = $true }
    return $interactive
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

function Test-TerrasmashInsideRepo {
    # Same rule as native\TerrasmashRoot.ps1: the data folder must not be the source code or inside it.
    param([string]$Path, [string]$RepoRoot)
    if ([string]::IsNullOrWhiteSpace($RepoRoot) -or [string]::IsNullOrWhiteSpace($Path)) { return $false }
    $p = [System.IO.Path]::GetFullPath($Path).TrimEnd('\')
    $r = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd('\')
    if ($p.Equals($r, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    return $p.StartsWith($r + '\', [System.StringComparison]::OrdinalIgnoreCase)
}

function Get-TerrasmashRootProblem {
    # $null when the folder can be used; otherwise the sentence that says why not (and what to do).
    param([string]$Full, [string]$RepoRoot)
    if (-not (Test-TerrasmashRootAllowed $Full)) {
        return 'That folder cannot be used: it is the tModLoader Mods folder or it is inside ModSources. Choose another one.'
    }
    if ($Full.StartsWith('\\')) {
        return ("The data folder cannot be on a network share:`n  {0}`nChoose a folder on a local disk, for example {1}") -f $Full, (Get-TerrasmashAsciiSuggestion)
    }
    if (-not (Test-TerrasmashAscii $Full)) {
        return ("The data folder path has characters outside plain ASCII (accents, symbols or letters of another alphabet):`n  {0}`n" +
            "The game engine reads the data folder as plain text and cannot open such a path, so the engine would not start in the game.`n" +
            "Choose a folder whose full path uses only the letters A-Z, digits, spaces and common punctuation, for example {1}") -f $Full, (Get-TerrasmashAsciiSuggestion)
    }
    if ($Full.Length -gt $script:TerrasmashMaxRootChars) {
        return ("The data folder path is too long ({0} characters; the limit is {1}):`n  {2}`nChoose a shorter one, for example {3}") -f $Full.Length, $script:TerrasmashMaxRootChars, $Full, (Get-TerrasmashAsciiSuggestion)
    }
    if (Test-TerrasmashInsideRepo -Path $Full -RepoRoot $RepoRoot) {
        return ("The data folder must be outside the Terrasmash source code folder, and this one is inside it:`n  {0}`n" +
            "Choose another folder, for example {1}") -f $Full, (Get-TerrasmashAsciiSuggestion)
    }
    return $null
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

function Get-TerrasmashTreeBytes {
    # Bytes in the files under a folder (0 when it does not exist). Junctions and symlinks are not followed.
    param([string]$Path)
    $total = [int64]0
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [System.IO.Directory]::Exists($Path)) { return $total }
    $stack = New-Object System.Collections.Stack
    $stack.Push($Path)
    while ($stack.Count -gt 0) {
        $dir = [string]$stack.Pop()
        try {
            foreach ($file in [System.IO.Directory]::GetFiles($dir)) {
                try { $total += (New-Object System.IO.FileInfo $file).Length } catch { }
            }
            foreach ($sub in [System.IO.Directory]::GetDirectories($dir)) {
                $attr = [System.IO.File]::GetAttributes($sub)
                if (($attr -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
                $stack.Push($sub)
            }
        } catch { }
    }
    return $total
}

function Get-TerrasmashOwnBytes {
    # Bytes under the folders that Terrasmash itself creates in a data or work folder, not under whatever else
    # the player keeps in the folder they picked (D:\Games, D:\).
    param([string]$Root)
    $total = [int64]0
    $names = @($script:TerrasmashSubdirs | ForEach-Object { ([string]$_).Split('\')[0] } | Select-Object -Unique)
    foreach ($name in $names) { $total += Get-TerrasmashTreeBytes (Join-Path $Root $name) }
    return $total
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
    # What the data folder already holds is on the disk already: an update does not need the whole floor again.
    $floor = [int64]$script:TerrasmashMinFreeBytes
    $existing = Get-TerrasmashOwnBytes $Full
    # With spaces in the data path Build-MeleeCore keeps the compiler and the build in %LOCALAPPDATA%\Terrasmash\work;
    # on this drive they are on the disk already too.
    if ($Full -match '\s' -and -not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $work = Join-Path $env:LOCALAPPDATA 'Terrasmash\work'
        if ([System.IO.Path]::GetPathRoot($work).Equals($root, [System.StringComparison]::OrdinalIgnoreCase)) { $existing += Get-TerrasmashOwnBytes $work }
    }
    $need = [Math]::Max($floor - $existing, [int64]($floor / 8))
    if ($drive.AvailableFreeSpace -lt $need) {
        throw ("Not enough free space on {0}: {1:N1} GiB free and about {2:N1} GiB are needed there.`n" +
            "A complete install needs about {3:N0} GiB free at the start: the extracted disc (1.5 GB), the converted pictures and models, " +
            "and the compiler with its downloads and build (about 1.7 GB); what the data folder already holds counts.`n" +
            "Free some space, or choose a folder on another drive with -ChangeRoot. TERRASMASH_MIN_FREE_BYTES changes the limit.") -f $root, ($drive.AvailableFreeSpace / 1GB), ($need / 1GB), ($floor / 1GB)
    }
}

function Initialize-TerrasmashRoot {
    param([Parameter(Mandatory = $true)][string]$Full, [string]$RepoRoot)
    $problem = Get-TerrasmashRootProblem $Full $RepoRoot
    if ($problem) { throw $problem }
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
    $standard = Get-TerrasmashStandardRoot
    $why = Get-TerrasmashStandardRootProblem $standard
    if ($why) {
        Write-TerrasmashHost "  (Not ${standard}: $why, so this plain local folder is suggested.)"
    }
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
        [switch]$Quiet,
        [string]$RepoRoot
    )
    if ($Quiet) { $script:TerrasmashQuiet = $true }
    if (-not [string]::IsNullOrWhiteSpace($RepoRoot)) { $script:TerrasmashRepoRoot = $RepoRoot }
    $chosen = $null
    $explicit = $false
    if (-not [string]::IsNullOrWhiteSpace($Root)) {
        $chosen = $Root
        $explicit = $true
    } elseif ($ChangeRoot) {
        if (-not (Test-TerrasmashInteractive)) {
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
        } elseif (Test-TerrasmashInteractive) {
            $chosen = Read-TerrasmashChoice $default
        } else {
            $chosen = $default
        }
    }
    $full = Get-TerrasmashFullPath $chosen
    # Refuse a folder the engine cannot use before anything is extracted or downloaded. A typed or saved
    # folder is asked for again (up to 5 times) when there is a console; -Root is never replaced silently.
    if ($full) { $problem = Get-TerrasmashRootProblem $full $RepoRoot } else { $problem = "Invalid data path: $chosen" }
    $attempts = 0
    while ($problem -and -not $explicit -and $attempts -lt 5 -and (Test-TerrasmashInteractive)) {
        $attempts++
        Write-TerrasmashHost ''
        Write-TerrasmashHost $problem
        $chosen = Read-TerrasmashChoice (Get-TerrasmashDefaultRoot)
        $again = Get-TerrasmashFullPath $chosen
        if (-not $again) {
            $problem = "Invalid data path: $chosen"
            continue
        }
        $full = $again
        $problem = Get-TerrasmashRootProblem $full $RepoRoot
    }
    if ($problem) { throw ($problem + "`nRun again with -Root <folder> or with -ChangeRoot.") }
    # A folder that cannot be written to, or on a drive without room, is asked for again too.
    while ($true) {
        try {
            Initialize-TerrasmashRoot $full $RepoRoot
            break
        } catch {
            if ($explicit -or $attempts -ge 5 -or -not (Test-TerrasmashInteractive)) { throw }
            $why = $_.Exception.Message
            # An answer that is not a path is said and asked again; the failed folder is not tried twice.
            do {
                $attempts++
                Write-TerrasmashHost ''
                Write-TerrasmashHost $why
                $chosen = Read-TerrasmashChoice (Get-TerrasmashDefaultRoot)
                $again = Get-TerrasmashFullPath $chosen
                $why = "Invalid data path: $chosen"
            } while (-not $again -and $attempts -lt 5)
            if (-not $again) { throw ($why + "`nRun again with -Root <folder> or with -ChangeRoot.") }
            $full = $again
        }
    }
    if (Test-TerrasmashUnderOneDrive $full) {
        Write-TerrasmashHost "Note: that folder is inside OneDrive, which would upload several GB of game data. -ChangeRoot picks another one."
    }
    Set-TerrasmashPointer $full
    Write-TerrasmashHost "Data folder: $full"
    return $full
}

function Get-TerrasmashTreeHash {
    # SHA-256 (hex) over the relative names and the contents of the files under the given folders or files.
    # Line endings are normalised in text files, so a ZIP and a git checkout of the same version agree.
    # Used to tell whether sources changed since something was built from them.
    param(
        [Parameter(Mandatory = $true)][string]$BaseDir,
        [Parameter(Mandatory = $true)][string[]]$Paths,
        [string[]]$SkipDirNames = @('.git', '.vs', 'bin', 'obj', '__pycache__'),
        [string[]]$SkipExtensions = @('.md'),
        [string]$Salt = ''
    )
    $skipDirs = @{}
    foreach ($n in $SkipDirNames) { $skipDirs[$n.ToLowerInvariant()] = $true }
    $skipExt = @{}
    foreach ($n in $SkipExtensions) { $skipExt[$n.ToLowerInvariant()] = $true }
    $binaryExt = @{}
    foreach ($n in @('.dll', '.exe', '.a', '.o', '.obj', '.png', '.bin', '.dat', '.zip', '.gz', '.pyc', '.pdb')) { $binaryExt[$n] = $true }
    $base = [System.IO.Path]::GetFullPath($BaseDir).TrimEnd('\') + '\'
    $names = New-Object System.Collections.Generic.List[string]
    $fulls = New-Object System.Collections.Generic.List[string]
    foreach ($rel in $Paths) {
        $start = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($base, $rel))
        $files = New-Object System.Collections.Generic.List[string]
        if ([System.IO.File]::Exists($start)) {
            $files.Add($start)
        } elseif ([System.IO.Directory]::Exists($start)) {
            $stack = New-Object System.Collections.Stack
            $stack.Push($start)
            while ($stack.Count -gt 0) {
                $dir = [string]$stack.Pop()
                foreach ($sub in [System.IO.Directory]::GetDirectories($dir)) {
                    if ($skipDirs.ContainsKey([System.IO.Path]::GetFileName($sub).ToLowerInvariant())) { continue }
                    $stack.Push($sub)
                }
                foreach ($file in [System.IO.Directory]::GetFiles($dir)) {
                    if ($skipExt.ContainsKey([System.IO.Path]::GetExtension($file).ToLowerInvariant())) { continue }
                    $files.Add($file)
                }
            }
        }
        foreach ($file in $files) {
            $name = $file
            if ($file.StartsWith($base, [System.StringComparison]::OrdinalIgnoreCase)) { $name = $file.Substring($base.Length) }
            $names.Add($name.Replace('\', '/'))
            $fulls.Add($file)
        }
    }
    $keys = $names.ToArray()
    $paths2 = $fulls.ToArray()
    [System.Array]::Sort($keys, $paths2, [System.StringComparer]::Ordinal)
    $utf8 = New-Object System.Text.UTF8Encoding $false
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $head = $utf8.GetBytes('tree-hash-v1' + "`n" + $Salt + "`n")
        [void]$sha.TransformBlock($head, 0, $head.Length, $null, 0)
        for ($i = 0; $i -lt $keys.Length; $i++) {
            $bytes = [System.IO.File]::ReadAllBytes($paths2[$i])
            if (-not $binaryExt.ContainsKey([System.IO.Path]::GetExtension($paths2[$i]).ToLowerInvariant())) {
                $bytes = $utf8.GetBytes($utf8.GetString($bytes).Replace("`r`n", "`n"))
            }
            $label = $utf8.GetBytes($keys[$i] + "`n" + $bytes.Length + "`n")
            [void]$sha.TransformBlock($label, 0, $label.Length, $null, 0)
            [void]$sha.TransformBlock($bytes, 0, $bytes.Length, $null, 0)
        }
        [void]$sha.TransformFinalBlock((New-Object byte[] 0), 0, 0)
        return ([System.BitConverter]::ToString($sha.Hash) -replace '-', '').ToLowerInvariant()
    } finally {
        $sha.Dispose()
    }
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
