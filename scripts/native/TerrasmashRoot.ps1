# SPDX-License-Identifier: GPL-3.0-or-later
# Player data root. Same rules as the publish contract.
# If scripts\common\TerrasmashRoot.ps1 was dot-sourced first and defined
# Get-TerrasmashRoot, that function is the one Build-MeleeCore calls.
# This file supplies the inline copy used when the shared helper is absent.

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

# The engine takes the data folder as an ANSI string and the host passes only plain ASCII (code points up to
# 127, under 1024 bytes). With any other character the engine does not start in the game.
# Keep these functions identical to the ones in common\TerrasmashRoot.ps1.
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
    # Not the repository itself (a clone at C:\Terrasmash): then the next name is used.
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
    param([string]$Path)
    foreach ($name in @('OneDrive', 'OneDriveConsumer', 'OneDriveCommercial')) {
        $base = [Environment]::GetEnvironmentVariable($name)
        if ([string]::IsNullOrWhiteSpace($base)) { continue }
        if ($Path.StartsWith($base.TrimEnd('\') + '\', [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

function Get-TerrasmashStandardRootProblem {
    param([string]$Standard)
    if (-not (Test-TerrasmashAscii $Standard)) { return 'the engine cannot open a path with accents or other non-ASCII characters' }
    if ($Standard.Length -gt $script:TerrasmashMaxRootChars) { return 'the path is too long' }
    if ($Standard.StartsWith('\\')) { return 'it is on a network share' }
    if (Test-TerrasmashUnderOneDrive $Standard) { return 'it is inside OneDrive, which would upload several GB of game data' }
    return $null
}

function Get-TerrasmashDefaultRoot {
    # Under the tModLoader save folder, unless a plain local folder is better (see common\TerrasmashRoot.ps1).
    $standard = Join-Path (Get-TerrasmashSaveDir) "Terrasmash"
    if (Get-TerrasmashStandardRootProblem $standard) { return (Get-TerrasmashAsciiSuggestion) }
    return $standard
}

function Get-TerrasmashRootAsciiProblem {
    # $null when the folder name is fine for the engine; otherwise the reason, in one sentence.
    param([string]$Path)
    if ($Path.StartsWith('\\')) {
        return ("the data folder cannot be on a network share: " + $Path + ". Choose a folder on a local disk, for example " + (Get-TerrasmashAsciiSuggestion))
    }
    if (-not (Test-TerrasmashAscii $Path)) {
        return ("the data folder path has characters outside plain ASCII (accents, symbols or letters of another alphabet): " + $Path +
            ". The game engine cannot open such a path. Choose a short folder with only the letters A-Z, digits and common punctuation, for example " +
            (Get-TerrasmashAsciiSuggestion))
    }
    if ($Path.Length -gt $script:TerrasmashMaxRootChars) {
        return ("the data folder path is too long (" + $Path.Length + " characters; the limit is " + $script:TerrasmashMaxRootChars + "): " + $Path +
            ". Choose a short folder, for example " + (Get-TerrasmashAsciiSuggestion))
    }
    return $null
}

function Get-TerrasmashPointerPath {
    return (Join-Path (Get-TerrasmashSaveDir) "Terrasmash.root.txt")
}

function Read-TerrasmashPointer {
    $pointer = Get-TerrasmashPointerPath
    if (-not (Test-Path -LiteralPath $pointer)) { return $null }
    try {
        $utf8 = New-Object System.Text.UTF8Encoding $false
        $text = [System.IO.File]::ReadAllText($pointer, $utf8)
    } catch {
        return $null
    }
    $line = ($text -split "\r?\n", 2)[0]
    if ($null -eq $line) { return $null }
    $line = $line.Trim()
    if (-not $line) { return $null }
    try {
        if (-not [System.IO.Path]::IsPathRooted($line)) { return $null }
        $full = [System.IO.Path]::GetFullPath($line)
    } catch {
        return $null
    }
    if ([System.IO.File]::Exists($full)) { return $null }
    return $full
}

function Save-TerrasmashPointer {
    param([Parameter(Mandatory)][string]$Path)
    $pointer = Get-TerrasmashPointerPath
    $dir = Split-Path -Parent $pointer
    if (-not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    $full = [System.IO.Path]::GetFullPath($Path)
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($pointer, $full + "`n", $utf8)
}

function Show-TerrasmashFolderPicker {
    param([string]$Initial)
    Add-Type -AssemblyName System.Windows.Forms
    $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
    $dlg.Description = "Terrasmash data folder"
    $dlg.ShowNewFolderButton = $true
    if ($Initial -and (Test-Path -LiteralPath $Initial)) {
        $dlg.SelectedPath = $Initial
    }
    $result = $dlg.ShowDialog()
    if ($result -eq [System.Windows.Forms.DialogResult]::OK -and $dlg.SelectedPath) {
        return [System.IO.Path]::GetFullPath($dlg.SelectedPath)
    }
    return $null
}

function Test-TerrasmashInsideRepo {
    param([string]$Path, [string]$RepoRoot)
    if (-not $RepoRoot) { return $false }
    $p = [System.IO.Path]::GetFullPath($Path).TrimEnd('\')
    $r = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd('\')
    if ($p.Equals($r, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    return $p.StartsWith($r + "\", [StringComparison]::OrdinalIgnoreCase)
}

function Read-TerrasmashChoice {
    param([string]$DefaultRoot)
    while ($true) {
        Write-Host ""
        Write-Host "Terrasmash data folder."
        Write-Host "  Enter = the default:"
        Write-Host "  $DefaultRoot"
        $standardRoot = Join-Path (Get-TerrasmashSaveDir) "Terrasmash"
        $why = Get-TerrasmashStandardRootProblem $standardRoot
        if ($why) {
            Write-Host "  (Not ${standardRoot}: $why, so this plain local folder is suggested.)"
        }
        Write-Host "  Type an absolute path, or * to open the folder picker."
        $answer = Read-Host "Path"
        if ([string]::IsNullOrWhiteSpace($answer)) { return $DefaultRoot }
        $answer = $answer.Trim().Trim('"')
        if ($answer -eq "*") {
            try {
                $picked = Show-TerrasmashFolderPicker -Initial $DefaultRoot
            } catch {
                Write-Host "The picker could not be opened. Type the path."
                continue
            }
            if ($picked) {
                $pickedProblem = Get-TerrasmashRootAsciiProblem $picked
                if ($pickedProblem) {
                    Write-Host ("Cannot use it: " + $pickedProblem)
                    continue
                }
                return $picked
            }
            Write-Host "Picker cancelled."
            continue
        }
        try {
            if (-not [System.IO.Path]::IsPathRooted($answer)) {
                Write-Host "Use an absolute path, for example D:\Terrasmash."
                continue
            }
            $typedFull = [System.IO.Path]::GetFullPath($answer)
            $asciiProblem = Get-TerrasmashRootAsciiProblem $typedFull
            if ($asciiProblem) {
                Write-Host ("Cannot use it: " + $asciiProblem)
                continue
            }
            return $typedFull
        } catch {
            Write-Host "That path is not valid."
        }
    }
}

function Get-TerrasmashRootInline {
    param(
        [string]$Root = "",
        [switch]$ChangeRoot,
        [string]$RepoRoot = ""
    )
    $defaultRoot = Get-TerrasmashDefaultRoot
    $chosen = $null
    if ($Root) {
        try {
            if (-not [System.IO.Path]::IsPathRooted($Root)) {
                $Root = Join-Path (Get-Location) $Root
            }
            $chosen = [System.IO.Path]::GetFullPath($Root)
        } catch {
            throw "STOP: -Root is not a valid path."
        }
    } elseif (-not $ChangeRoot) {
        $chosen = Read-TerrasmashPointer
    }
    if (-not $chosen) {
        $redirected = $false
        try { $redirected = [Console]::IsInputRedirected } catch { $redirected = $false }
        if ($redirected -and -not $ChangeRoot) {
            $chosen = $defaultRoot
            Write-Host "No interactive console: using the default folder."
            Write-Host $chosen
        } else {
            $chosen = Read-TerrasmashChoice -DefaultRoot $defaultRoot
        }
    }
    if (Test-TerrasmashInsideRepo -Path $chosen -RepoRoot $RepoRoot) {
        throw "STOP: the data folder must be outside the source code. Choose another one with -ChangeRoot."
    }
    return $chosen
}

function Get-TerrasmashTreeBytes {
    # Bytes in the files under a folder (0 when it does not exist). Junctions and symlinks are not followed.
    # Keep identical to the one in common\TerrasmashRoot.ps1.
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
    # the player keeps in the folder they picked. Keep the list in step with $script:TerrasmashSubdirs of
    # common\TerrasmashRoot.ps1.
    param([string]$Root)
    $total = [int64]0
    foreach ($name in @('native', 'files', 'css', 'hud', 'models', 'results', 'audio_us', 'sss', 'toolchain', 'build')) {
        $total += Get-TerrasmashTreeBytes (Join-Path $Root $name)
    }
    return $total
}

function Ensure-TerrasmashWritable {
    # Creates the folders, proves it can write in each, and (when MinFreeBytes is not 0) checks the free space
    # of the drive once: MinFreeBytes minus ExistingBytes (what is already on the disk and would not be written
    # again), but never less than an eighth of MinFreeBytes.
    param(
        [Parameter(Mandatory)][string]$Path,
        [string[]]$Subdirs,
        [int64]$MinFreeBytes,
        [int64]$ExistingBytes = 0
    )
    if (-not (Test-Path -LiteralPath $Path)) {
        New-Item -ItemType Directory -Force -Path $Path | Out-Null
    }
    foreach ($sub in $Subdirs) {
        $dir = Join-Path $Path $sub
        if (-not (Test-Path -LiteralPath $dir)) {
            New-Item -ItemType Directory -Force -Path $dir | Out-Null
        }
        $probe = Join-Path $dir ".write-probe"
        try {
            [System.IO.File]::WriteAllText($probe, "ok")
            Remove-Item -LiteralPath $probe -Force
        } catch {
            throw "STOP: cannot write to $dir. Choose another folder with -ChangeRoot."
        }
    }
    try {
        $rootPath = [System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($Path))
        $drive = New-Object System.IO.DriveInfo $rootPath
        $free = [int64]$drive.AvailableFreeSpace
    } catch {
        throw "STOP: could not measure the free space in that folder. Choose a local drive with -ChangeRoot."
    }
    if ($MinFreeBytes -gt 0) {
        $need = [Math]::Max($MinFreeBytes - $ExistingBytes, [int64]($MinFreeBytes / 8))
        if ($free -lt $need) {
            $needGb = "{0:N1}" -f ($need / 1GB)
            $haveGb = "{0:N1}" -f ($free / 1GB)
            $driveName = [System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($Path))
            throw "STOP: not enough free space on ${driveName}: $haveGb GiB free and about $needGb GiB are needed there (what is already in the folder counts). The figure is a margin, not a measurement. Free some space, or choose a folder on another drive with -ChangeRoot. TERRASMASH_MIN_FREE_BYTES changes the limit."
        }
    }
}

if (-not (Get-Command Get-TerrasmashRoot -ErrorAction SilentlyContinue)) {
    function Get-TerrasmashRoot {
        param(
            [string]$Root = "",
            [switch]$ChangeRoot,
            [string]$RepoRoot = "",
            [string[]]$Subdirs,
            [int64]$MinFreeBytes = 0
        )
        return (Get-TerrasmashRootInline -Root $Root -ChangeRoot:$ChangeRoot -RepoRoot $RepoRoot)
    }
}
