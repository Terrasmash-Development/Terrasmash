#requires -Version 5.1
# SPDX-License-Identifier: GPL-3.0-or-later
# Player setup, four steps. Each one is skipped when its output is already there.
#   1. Disc image (GALE01, version byte 0x02) -> <data>\files   via source\tools\extract_iso.py
#      main.dol is included. The DLL build reads <data>\files\main.dol.
#   2. Build-MeleeCore.bat          -> <data>\native\melee_core.dll
#   3. Converters and generators    -> css, hud, models, results, audio_us, sss
#      A missing HSDRaw.dll is downloaded into <data>\toolchain unless -NoDownload is set.
#   4. Build-Terrasmash.bat         -> Mods\MeleeTerraria.tmod
# Before step 1, a missing Python or .NET SDK is downloaded into <data>\toolchain (common\SetupTools.ps1) unless
# -NoDownload is set.
# Asks for the data folder once, then passes -Root to Build-MeleeCore.bat.

param(
    [string]$Root,
    [switch]$ChangeRoot,
    [string]$Iso,
    [string]$HsdRaw,
    [switch]$NoDownload,
    [switch]$Rebuild,
    [switch]$AllowOddSize,
    [switch]$SkipDll,
    [switch]$SkipDisc,
    [switch]$SkipConvert,
    [switch]$SkipMod
)

$ErrorActionPreference = 'Stop'
$script:RepoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'common\TerrasmashRoot.ps1')
. (Join-Path $PSScriptRoot 'common\TModLoaderInstall.ps1')
. (Join-Path $PSScriptRoot 'native\pins.ps1')
. (Join-Path $PSScriptRoot 'common\SetupTools.ps1')
# One free-space floor for both: the one of the native step (it needs the most), checked once in Resolve-TerrasmashRoot.
$script:TerrasmashMinFreeBytes = [int64]$script:MinFreeBytes

$script:RawDiscBytes = 1459978240
$script:Partial = $false

# HSDLib publishes one rolling release (tag LatestCommit, asset HSDRAW.zip). The digest is read from
# the GitHub API when Setup downloads it. If that call fails, the pin below is the asset this tree was
# checked against (2026-08-25, commit 85567e4, 9757857 bytes). A newer asset is still installed when
# its API digest matches the file; the pin is only the fallback and the "tested" flag.
$script:HsdRawZipUrl = 'https://github.com/Ploaj/HSDLib/releases/download/LatestCommit/HSDRAW.zip'
$script:HsdRawApiUrl = 'https://api.github.com/repos/Ploaj/HSDLib/releases/tags/LatestCommit'
$script:HsdRawAssetName = 'HSDRAW.zip'
$script:HsdRawTestedSha256 = '66926e1b6b578aa1bc0481707f939e0ca49dcc661355cd0efcd22a2daff9e6b9'
$script:HsdRawUserAgent = 'TerrasmashSetup/1.0'
$script:HsdRawNewerWarning = 'newer HSDLib build than the one tested'

function Write-Step {
    param([string]$Message)
    Write-Host $Message
}

function Write-SetupLog {
    # Notes for whoever debugs a run, kept off the player's screen: <data>\build\logs\setup.log.
    param([string]$Message)
    if (-not $script:SetupLog) { return }
    try {
        [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($script:SetupLog)) | Out-Null
        [System.IO.File]::AppendAllText($script:SetupLog, $Message + "`r`n")
    } catch { }
}

function Add-Missing {
    # The run ends as partial (exit code 3) and the final summary names what is missing.
    param([string]$What)
    $script:Partial = $true
    $script:Missing.Add($What)
}

function Get-StampPath {
    param([string]$DataRoot, [string]$Name)
    return [System.IO.Path]::Combine($DataRoot, 'build', 'stamps', $Name)
}

function Read-Stamp {
    param([string]$DataRoot, [string]$Name)
    $path = Get-StampPath $DataRoot $Name
    if (-not [System.IO.File]::Exists($path)) { return $null }
    return ([System.IO.File]::ReadAllText($path)).Trim()
}

function Write-Stamp {
    param([string]$DataRoot, [string]$Name, [string]$Value)
    $path = Get-StampPath $DataRoot $Name
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($path)) | Out-Null
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($path, $Value + "`n", $utf8)
}

function Remove-Stamp {
    # A step that is about to be redone loses its stamp first: if the run is cut off halfway (Ctrl+C, closed
    # window) the next run must not read "Already done" next to half-written output.
    param([string]$DataRoot, [string]$Name)
    $path = Get-StampPath $DataRoot $Name
    if ([System.IO.File]::Exists($path)) { [System.IO.File]::Delete($path) }
}

function Test-PythonCommand {
    # True when this command is Python 3.8 or newer.
    param([string]$File, [string[]]$Pre)
    if (-not (Get-Command $File -ErrorAction SilentlyContinue)) { return $false }
    $ver = & $File @($Pre + @('-c', "import sys; print('%d.%d' % (sys.version_info[0], sys.version_info[1]))"))
    if ($LASTEXITCODE -ne 0) { return $false }
    $parts = ([string]$ver).Trim().Split('.')
    if ($parts.Count -lt 2) { return $false }
    $maj = 0; $min = 0
    [void][int]::TryParse($parts[0], [ref]$maj)
    [void][int]::TryParse($parts[1], [ref]$min)
    return ($maj -gt 3 -or ($maj -eq 3 -and $min -ge 8))
}

function Find-Python {
    # The player's Python first; then the copy that Setup keeps in the data folder.
    param([string]$DataRoot)
    $cands = @(
        @{ File = 'py'; Pre = @('-3') },
        @{ File = 'python'; Pre = @() },
        @{ File = 'python3'; Pre = @() }
    )
    foreach ($cand in $cands) {
        if (Test-PythonCommand $cand.File $cand.Pre) { return @{ File = $cand.File; Pre = $cand.Pre } }
    }
    if ($DataRoot) {
        $exe = Get-PortablePythonExe $DataRoot
        if ((Test-SetupToolReady $exe ([string]$script:PythonEmbedSha256).ToLowerInvariant()) -and (Test-PythonCommand $exe @())) {
            return @{ File = $exe; Pre = @() }
        }
    }
    throw 'Python 3.8 or newer was not found (the py -3 or python command).'
}

function Invoke-Python {
    param($Python, [string[]]$Arguments)
    # Out-Host: show the tool's output (it must not become part of a caller's return value).
    & $Python.File @($Python.Pre + @('-I') + $Arguments) | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Python exited with code $LASTEXITCODE" }
}

function Invoke-PythonText {
    param($Python, [string[]]$Arguments)
    # 2>&1 plus ErrorAction Stop would abort before we can read a "corto" line.
    $ErrorActionPreference = 'Continue'
    $lines = @()
    try {
        $lines = @(& $Python.File @($Python.Pre + @('-I') + $Arguments) 2>&1)
    } catch {
        throw ("Python exited with an error: " + $_.Exception.Message)
    }
    $code = $LASTEXITCODE
    foreach ($line in $lines) { Write-Host ([string]$line) }
    if ($code -ne 0) { throw "Python exited with code $code" }
    # @() keeps a one-line run as an array. A bare string -join would split characters.
    return (@($lines | ForEach-Object { [string]$_ }) -join "`n")
}

function Invoke-ChildScript {
    param([string[]]$Arguments)
    # Run a child PowerShell and echo every line it prints (stdout and stderr), so its own error
    # message is always visible here; return its exit code.
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & powershell.exe @Arguments 2>&1 | ForEach-Object { Write-Host ([string]$_) }
        $code = $LASTEXITCODE
    } finally { $ErrorActionPreference = $prev }
    return $code
}

function Get-CmdSafePath {
    param([string]$Path)
    # cmd.exe treats a backslash before the closing quote as an escape. A drive root is
    # the only path we keep ending in \ (D:\). D:\. is the same folder.
    if ($Path.Length -le 3 -and $Path.EndsWith('\')) { return ($Path + '.') }
    return $Path
}

function Read-DiscHeader {
    param([string]$Path)
    $stream = $null
    try {
        $stream = New-Object System.IO.FileStream ($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
        $buf = New-Object byte[] 8
        $n = $stream.Read($buf, 0, 8)
        if ($n -lt 8) { throw 'The image is too small to hold a GameCube header.' }
        $id = [System.Text.Encoding]::ASCII.GetString($buf, 0, 6)
        return @{ Id = $id; Version = [int]$buf[7]; Size = $stream.Length }
    } finally {
        if ($stream) { $stream.Dispose() }
    }
}

function Resolve-DiscImage {
    # An image typed at the question that cannot be used is asked for again (up to 5 times), like the data
    # folder. A path given with -Iso is never replaced: its problem is an error at once.
    param([string]$Given)
    $path = $Given
    $typed = [string]::IsNullOrWhiteSpace($path)
    if ($typed) {
        if (-not (Test-TerrasmashInteractive)) {
            throw 'Pass -Iso <path> with the image of your disc (uncompressed ISO or GCM).'
        }
        Write-Step ''
        Write-Step 'Path to YOUR Super Smash Bros. Melee disc, NTSC-U 1.02 (ID GALE01).'
        Write-Step 'It must be an uncompressed ISO or GCM image of your own copy.'
        Write-Step 'A .rvz or .ciso will not work. This script does not convert those formats and does not link to downloads.'
        $path = Read-Host 'Image'
    }
    $attempts = 0
    while ($true) {
        try {
            return (Test-DiscImage $path)
        } catch {
            if (-not $typed -or $attempts -ge 5) { throw }
            $attempts++
            Write-Step ''
            Write-Step $_.Exception.Message
            $path = Read-Host 'Image'
        }
    }
}

function Test-DiscImage {
    # The header of a usable image, with its full path; throws the sentence that says why it is not one.
    param([string]$Path)
    if ($null -eq $path) { $path = '' }
    $path = $path.Trim().Trim('"').Trim("'")
    if ([string]::IsNullOrWhiteSpace($path)) { throw 'No disc image was given.' }
    if (-not [System.IO.Path]::IsPathRooted($path)) {
        $path = [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $path))
    }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Cannot find the image: $path" }
    $ext = [System.IO.Path]::GetExtension($path).ToLowerInvariant()
    if ($ext -in @('.rvz', '.ciso', '.gcz', '.wia', '.wbfs', '.nkit')) {
        throw ("{0} is compressed ({1}). An uncompressed ISO or GCM image of your own disc, {2} bytes, is required. This script does not convert RVZ and does not link to download sites." -f $path, $ext, $script:RawDiscBytes)
    }
    $header = Read-DiscHeader $path
    if ($header.Id -ne 'GALE01') {
        throw ("The header says '{0}', not GALE01. Your Melee NTSC-U 1.02 disc is required. Hashes are not compared." -f $header.Id)
    }
    if ($header.Version -ne 2) {
        throw ("GALE01 with version byte 0x{0:X2}. 0x02 (NTSC 1.02) is required. Hashes are not compared." -f $header.Version)
    }
    if ($header.Size -ne $script:RawDiscBytes -and -not $AllowOddSize) {
        throw ("The size is {0} bytes and a raw NTSC 1.02 image is {1}. If you are sure this is your uncompressed dump, run again with -AllowOddSize." -f $header.Size, $script:RawDiscBytes)
    }
    $header.Path = $path
    return $header
}

function Find-HsdRawDll {
    param([string]$Explicit, [string]$DataRoot)
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        if (-not (Test-Path -LiteralPath $Explicit -PathType Leaf)) { throw "The -HsdRaw file does not exist: $Explicit" }
        return [System.IO.Path]::GetFullPath($Explicit)
    }
    if ($env:TERRASMASH_HSDRAW -and (Test-Path -LiteralPath $env:TERRASMASH_HSDRAW -PathType Leaf)) {
        return [System.IO.Path]::GetFullPath($env:TERRASMASH_HSDRAW)
    }
    $local = Join-Path $DataRoot 'toolchain\HSDRaw.dll'
    if (Test-Path -LiteralPath $local -PathType Leaf) { return $local }
    return $null
}

function Find-HsdScripts {
    param([string]$HsdRawDll)
    # HSDLib's release zip has Scripts\ next to HSDRaw.dll; its source tree and <data>\toolchain have HSDRawViewer\Scripts.
    $dir = [System.IO.Path]::GetDirectoryName($HsdRawDll)
    $cands = @((Join-Path $dir 'Scripts'))
    for ($i = 0; $i -lt 8 -and $dir; $i++) {
        $cands += (Join-Path $dir 'HSDRawViewer\Scripts')
        $parent = [System.IO.Path]::GetDirectoryName($dir)
        if ([string]::IsNullOrEmpty($parent) -or $parent -eq $dir) { break }
        $dir = $parent
    }
    foreach ($cand in $cands) {
        $fighter = Join-Path $cand 'command_fighter.yml'
        $controls = Join-Path $cand 'command_controls.yml'
        if ((Test-Path -LiteralPath $fighter) -and (Test-Path -LiteralPath $controls)) { return $cand }
    }
    return $null
}

function Remove-HsdRawFile {
    param([string]$Path)
    # A failed delete must not hide the download error that got us here.
    if ([string]::IsNullOrWhiteSpace($Path)) { return }
    try {
        if ([System.IO.File]::Exists($Path)) { [System.IO.File]::Delete($Path) }
    } catch { }
}

function Test-HsdZipEntryRejected {
    # Zip-slip guard. The destination paths are fixed; this still refuses to open an entry whose
    # name contains '..' or is rooted (drive, UNC, or a leading slash).
    param([string]$FullName)
    if ([string]::IsNullOrWhiteSpace($FullName)) { return $true }
    if ($FullName.Contains('..')) { return $true }
    if ($FullName.StartsWith('/') -or $FullName.StartsWith('\')) { return $true }
    if ($FullName.Length -ge 2 -and $FullName[1] -eq ':') { return $true }
    return $false
}

function Get-HsdRawFileSha256 {
    param([string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        $hash = $sha.ComputeHash($fs)
        return ([BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
    } finally {
        $fs.Dispose()
        $sha.Dispose()
    }
}

function Resolve-HsdRawHash {
    # Ok only when the file hash equals the digest we decided to trust (API, or the tested pin).
    # Tested is that pin. Newer means the file matched a different digest, so it is kept.
    param([string]$ActualSha256, [string]$ExpectedSha256, [string]$TestedSha256)
    $actual = ([string]$ActualSha256).Trim().ToLowerInvariant()
    $expected = ([string]$ExpectedSha256).Trim().ToLowerInvariant()
    $tested = ([string]$TestedSha256).Trim().ToLowerInvariant()
    $plan = @{
        Ok      = $false
        Tested  = $false
        Newer   = $false
        Sha256  = $actual
        Warning = $null
    }
    if ($actual -notmatch '^[0-9a-f]{64}$' -or $actual -ne $expected) { return $plan }
    $plan.Ok = $true
    $plan.Tested = ($actual -eq $tested)
    $plan.Newer = -not $plan.Tested
    if ($plan.Newer) { $plan.Warning = $script:HsdRawNewerWarning }
    return $plan
}

function Test-HsdRawDownloadHash {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$ExpectedSha256,
        [string]$TestedSha256
    )
    if ([string]::IsNullOrWhiteSpace($TestedSha256)) { $TestedSha256 = $script:HsdRawTestedSha256 }
    $actual = Get-HsdRawFileSha256 $Path
    $plan = Resolve-HsdRawHash -ActualSha256 $actual -ExpectedSha256 $ExpectedSha256 -TestedSha256 $TestedSha256
    if (-not $plan.Ok) { Remove-HsdRawFile $Path }
    return $plan
}

function Get-HsdRawApiSha256 {
    # Pulls the sha256 out of a GitHub release JSON body. $null when the asset or its digest is missing.
    param([string]$Json, [string]$AssetName)
    if ([string]::IsNullOrWhiteSpace($AssetName)) { $AssetName = $script:HsdRawAssetName }
    if ([string]::IsNullOrWhiteSpace($Json)) { return $null }
    try { $parsed = ConvertFrom-Json $Json } catch { return $null }
    if (-not $parsed -or -not $parsed.assets) { return $null }
    foreach ($asset in @($parsed.assets)) {
        if ([string]$asset.name -ne $AssetName) { continue }
        $digest = ([string]$asset.digest).Trim()
        if ($digest -match '(?i)^sha256:([0-9a-f]{64})$') { return $Matches[1].ToLowerInvariant() }
        return $null
    }
    return $null
}

function Receive-HsdRaw {
    # HTTPS GET. TLS 1.2 is forced: Windows PowerShell 5.1 still defaults to TLS 1.0 on some machines,
    # and GitHub refuses that. User-Agent is required by the GitHub API. With -DestFile the body is
    # stored there; without it the body is returned as text (the release JSON).
    param([string]$Url, [string]$DestFile)
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $request = [System.Net.HttpWebRequest][System.Net.WebRequest]::Create($Url)
    $request.Method = 'GET'
    $request.UserAgent = $script:HsdRawUserAgent
    $request.AllowAutoRedirect = $true
    $request.Timeout = 180000
    $request.ReadWriteTimeout = 180000
    $response = $null
    $stream = $null
    try {
        $response = $request.GetResponse()
        $stream = $response.GetResponseStream()
        if ([string]::IsNullOrWhiteSpace($DestFile)) {
            $mem = New-Object System.IO.MemoryStream
            try {
                $stream.CopyTo($mem)
                return [System.Text.Encoding]::UTF8.GetString($mem.ToArray())
            } finally { $mem.Dispose() }
        }
        $dir = [System.IO.Path]::GetDirectoryName($DestFile)
        if (-not [string]::IsNullOrWhiteSpace($dir)) {
            [System.IO.Directory]::CreateDirectory($dir) | Out-Null
        }
        $partial = $DestFile + '.partial'
        Remove-HsdRawFile $partial
        $file = [System.IO.File]::Create($partial)
        try { $stream.CopyTo($file) } finally { $file.Dispose() }
        if ([System.IO.File]::Exists($DestFile)) { [System.IO.File]::Delete($DestFile) }
        [System.IO.File]::Move($partial, $DestFile)
        return $DestFile
    } catch {
        if (-not [string]::IsNullOrWhiteSpace($DestFile)) { Remove-HsdRawFile ($DestFile + '.partial') }
        throw
    } finally {
        if ($stream) { $stream.Dispose() }
        if ($response) { $response.Dispose() }
    }
}

function Get-HsdRawExpectedSha256 {
    $fromApi = $null
    try {
        $json = Receive-HsdRaw -Url $script:HsdRawApiUrl
        $fromApi = Get-HsdRawApiSha256 $json
    } catch {
        $fromApi = $null
    }
    if ($fromApi) { return @{ Sha256 = $fromApi; FromApi = $true } }
    return @{ Sha256 = $script:HsdRawTestedSha256; FromApi = $false }
}

function Expand-HsdRawRelease {
    # Writes only HSDRaw.dll (as a .partial, so a cut run does not look "found") and the two pose
    # scripts. Every other entry, including HSDRawViewer.exe, stays in the zip. Destinations are
    # fixed paths, never the entry name.
    param([string]$ZipPath, [string]$DataRoot)
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $dllPartial = (Join-Path $DataRoot 'toolchain\HSDRaw.dll') + '.partial'
    $fighter = Join-Path $DataRoot 'toolchain\HSDRawViewer\Scripts\command_fighter.yml'
    $controls = Join-Path $DataRoot 'toolchain\HSDRawViewer\Scripts\command_controls.yml'
    $map = @{
        'HSDRaw.dll' = $dllPartial
        'Scripts/command_fighter.yml' = $fighter
        'Scripts/command_controls.yml' = $controls
    }
    $zip = $null
    try {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
        $found = @{}
        foreach ($entry in $zip.Entries) {
            $raw = [string]$entry.FullName
            if (Test-HsdZipEntryRejected $raw) { continue }
            if ([string]::IsNullOrEmpty($entry.Name)) { continue }
            $key = $raw.Replace('\', '/')
            if (-not $map.ContainsKey($key)) { continue }
            if (-not $found.ContainsKey($key)) { $found[$key] = $entry }
        }
        foreach ($key in @('HSDRaw.dll', 'Scripts/command_fighter.yml', 'Scripts/command_controls.yml')) {
            if (-not $found.ContainsKey($key)) { throw "HSDRAW.zip does not contain $key" }
        }
        foreach ($key in @('HSDRaw.dll', 'Scripts/command_fighter.yml', 'Scripts/command_controls.yml')) {
            $dest = $map[$key]
            [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($dest)) | Out-Null
            $inStream = $found[$key].Open()
            try {
                $outStream = [System.IO.File]::Create($dest)
                try { $inStream.CopyTo($outStream) } finally { $outStream.Dispose() }
            } finally { $inStream.Dispose() }
        }
    } finally {
        if ($zip) { $zip.Dispose() }
    }
}

function Write-HsdRawSourceJson {
    param([string]$DataRoot, [string]$Sha256, [int64]$Size, [bool]$Tested)
    $sha = ([string]$Sha256).Trim().ToLowerInvariant()
    if ($sha -notmatch '^[0-9a-f]{64}$') { throw 'HSDRaw sha256 is not 64 hex digits' }
    $testedText = 'false'
    if ($Tested) { $testedText = 'true' }
    # InvariantCulture and quoted separators: a Spanish Windows locale must not rewrite ':' or the Z.
    $utc = [DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH':'mm':'ss'Z'", [System.Globalization.CultureInfo]::InvariantCulture)
    $json = "{`n  `"url`": `"$($script:HsdRawZipUrl)`",`n  `"sha256`": `"$sha`",`n  `"size`": $Size,`n  `"tested`": $testedText,`n  `"downloaded`": `"$utc`"`n}`n"
    $path = Join-Path $DataRoot 'toolchain\HSDRaw.source.json'
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($path)) | Out-Null
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($path, $json, $utf8)
}

function Remove-HsdRawExtract {
    param([string]$DataRoot)
    foreach ($rel in @(
        'toolchain\HSDRaw.dll',
        'toolchain\HSDRaw.dll.partial',
        'toolchain\HSDRawViewer\Scripts\command_fighter.yml',
        'toolchain\HSDRawViewer\Scripts\command_controls.yml',
        'toolchain\HSDRaw.source.json'
    )) {
        Remove-HsdRawFile (Join-Path $DataRoot $rel)
    }
}

function Get-HsdRawFailureMessage {
    param([string]$Why)
    if ([string]::IsNullOrWhiteSpace($Why)) { $Why = 'the download failed' }
    return ("HSDRaw.dll was not downloaded ({0}). Pass -HsdRaw <path> or copy HSDRaw.dll to <data>\toolchain\HSDRaw.dll." -f $Why)
}

function Get-HsdRawErrorText {
    param($Caught)
    $msg = ''
    if ($Caught -and $Caught.Exception) {
        $msg = [string]$Caught.Exception.Message
        $ex = $Caught.Exception
        while ($ex.InnerException) {
            $ex = $ex.InnerException
            if (-not [string]::IsNullOrWhiteSpace($ex.Message)) { $msg = $ex.Message }
        }
    }
    if ([string]::IsNullOrWhiteSpace($msg)) { $msg = 'the download failed' }
    return ($msg -replace '[\r\n]+', ' ')
}

function Test-HsdRawDownloadWanted {
    # -HsdRaw and TERRASMASH_HSDRAW already won inside Find-HsdRawDll. Download only when that
    # search found nothing and the user did not pass -NoDownload.
    param([string]$FoundDll, [bool]$NoDownload)
    if (-not [string]::IsNullOrWhiteSpace($FoundDll)) { return $false }
    if ($NoDownload) { return $false }
    return $true
}

function Install-HsdRawToolchain {
    param([string]$DataRoot)
    $zip = Join-Path $DataRoot 'toolchain\HSDRAW.zip.download'
    $dllFinal = Join-Path $DataRoot 'toolchain\HSDRaw.dll'
    $dllPartial = $dllFinal + '.partial'
    $extracted = $false
    try {
        Write-Step 'HSDRaw.dll was not found. Downloading HSDLib HSDRAW.zip.'
        $expected = Get-HsdRawExpectedSha256
        Receive-HsdRaw -Url $script:HsdRawZipUrl -DestFile $zip | Out-Null
        $plan = Test-HsdRawDownloadHash -Path $zip -ExpectedSha256 $expected.Sha256 -TestedSha256 $script:HsdRawTestedSha256
        if (-not $plan.Ok) { throw 'the file SHA256 does not match the HSDLib release digest' }
        if ($plan.Newer) { Write-Step $plan.Warning }
        $size = [int64](Get-Item -LiteralPath $zip).Length
        $extracted = $true
        Expand-HsdRawRelease -ZipPath $zip -DataRoot $DataRoot
        Write-HsdRawSourceJson -DataRoot $DataRoot -Sha256 $plan.Sha256 -Size $size -Tested $plan.Tested
        if ([System.IO.File]::Exists($dllFinal)) { [System.IO.File]::Delete($dllFinal) }
        [System.IO.File]::Move($dllPartial, $dllFinal)
        if (-not [System.IO.File]::Exists($dllFinal)) { throw 'HSDRaw.dll disappeared right after it was written (antivirus?)' }
        Write-Step "HSDRaw.dll installed: $dllFinal"
        return [System.IO.Path]::GetFullPath($dllFinal)
    } catch {
        if ($extracted) { Remove-HsdRawExtract -DataRoot $DataRoot }
        Remove-HsdRawFile $dllPartial
        $why = Get-HsdRawErrorText $_
        Write-Step (Get-HsdRawFailureMessage $why)
        return $null
    } finally {
        Remove-HsdRawFile $zip
        Remove-HsdRawFile ($zip + '.partial')
    }
}

function Invoke-Tool {
    param([string]$DotNet, [string]$Dll, [string[]]$Arguments)
    # The converters target .NET 8; Major lets them run on a newer runtime when only .NET 9/10 is installed.
    # Only for this call: the variable must not stay in the environment of the later steps.
    $oldRoll = $env:DOTNET_ROLL_FORWARD
    $env:DOTNET_ROLL_FORWARD = 'Major'
    try {
        # Out-Host: show the converter's own output and errors (they were swallowed before).
        & $DotNet $Dll @Arguments | Out-Host
        $code = $LASTEXITCODE
    } finally {
        $env:DOTNET_ROLL_FORWARD = $oldRoll
    }
    if ($code -ne 0) { throw "$([System.IO.Path]::GetFileName($Dll)) exited with code $code" }
}

function Build-Converter {
    param([string]$Sdk, [string]$Csproj, [string]$Hsd, [string]$DataRoot)
    $name = [System.IO.Path]::GetFileNameWithoutExtension($Csproj)
    $outDir = [System.IO.Path]::Combine($DataRoot, 'build', 'converters', $name)
    $objDir = [System.IO.Path]::Combine($outDir, 'obj')
    [System.IO.Directory]::CreateDirectory($objDir) | Out-Null
    # Forward slashes: a trailing backslash would escape the quote that PowerShell adds.
    $outProp = ($outDir -replace '\\', '/')
    $objProp = ($objDir -replace '\\', '/') + '/'
    # Out-Host: show dotnet's output without it becoming part of this function's return value.
    & $Sdk build $Csproj -c Release "-p:HsdRaw=$Hsd" -o $outProp "-p:BaseIntermediateOutputPath=$objProp" "-p:IntermediateOutputPath=$objProp" "-p:MSBuildProjectExtensionsPath=$objProp" --nologo -v m | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $Csproj" }
    $dll = Join-Path $outDir "$name.dll"
    if (-not (Test-Path -LiteralPath $dll)) { throw "Not found after build: $dll" }
    return $dll
}

function Test-StubSource {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return $true }
    $lines = @(Get-Content -LiteralPath $Path -TotalCount 40 -ErrorAction SilentlyContinue)
    $text = $lines -join "`n"
    if ($text -match '(?i)GENERATED') { return $false }
    if ($text -match '(?i)stub|fallback disabled|\.g\.cs') { return $true }
    return $false
}

function Split-GenerateLine {
    # "program arg arg ..." -> the words. A word between double quotes stays one word. The line is split
    # before the {tokens} are filled in, so a value with spaces stays one argument.
    # The caller must not wrap the call in @(): the comma keeps a one-word line an array.
    param([string]$Line)
    $words = New-Object System.Collections.Generic.List[string]
    foreach ($m in [regex]::Matches($Line, '"([^"]*)"|\S+')) {
        if ($m.Groups[1].Success) { $words.Add($m.Groups[1].Value) } else { $words.Add($m.Value) }
    }
    return ,($words.ToArray())
}

function Invoke-GeneratorCommand {
    # Runs one program with its arguments (no cmd.exe, no batch file), from $WorkDir, and shows its output
    # and errors. Python is told to use UTF-8 for its output, and the console is read as UTF-8 meanwhile, so
    # accents in the paths neither break the call nor garble the text. Returns the exit code.
    param([string]$File, [string[]]$Arguments, [string]$WorkDir)
    # 2>&1 together with ErrorAction Stop would abort on the first line the tool writes to stderr.
    $ErrorActionPreference = 'Continue'
    $oldEncoding = $null
    try {
        $oldEncoding = [Console]::OutputEncoding
        [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
    } catch { $oldEncoding = $null }
    $oldUtf8 = $env:PYTHONUTF8
    $oldIo = $env:PYTHONIOENCODING
    $env:PYTHONUTF8 = '1'
    $env:PYTHONIOENCODING = 'utf-8'
    Push-Location -LiteralPath $WorkDir
    try {
        # The empty pipeline closes the tool's stdin, so a tool that waits for input cannot hang Setup.
        @() | & $File @Arguments 2>&1 | ForEach-Object { Write-Host ([string]$_) }
        return $LASTEXITCODE
    } finally {
        Pop-Location
        $env:PYTHONUTF8 = $oldUtf8
        $env:PYTHONIOENCODING = $oldIo
        if ($oldEncoding) { try { [Console]::OutputEncoding = $oldEncoding } catch { } }
    }
}

function Invoke-GenerateMd {
    # Runs the commands of GENERATE.md that are complete (no <placeholders>). A line that starts with
    # python (or py) runs with the interpreter Setup already found, the same one as the other steps, not a
    # literal "python" that may be the Microsoft Store shortcut. Not isolated (-I): the generators import their
    # neighbours (gen_combat_data.py imports gen_common).
    param([string]$Doc, [hashtable]$Tokens, $Python)
    if (-not (Test-Path -LiteralPath $Doc)) { return $false }
    $text = [System.IO.File]::ReadAllText($Doc)
    $ran = $false
    # GENERATE.md lines with relative paths are written from source\ (tools/..., Common/...).
    $srcDir = Join-Path $script:RepoRoot 'source'
    foreach ($raw in ($text -split "`r`n|`n|`r")) {
        $line = $raw.Trim()
        if ($line -match '^```') { continue }
        if ($line -notmatch '^(python|py|dotnet)\b') { continue }
        if ($line -match '[<>]') { continue }
        $words = Split-GenerateLine $line
        $args2 = New-Object System.Collections.Generic.List[string]
        for ($k = 1; $k -lt $words.Count; $k++) {
            $w = $words[$k]
            foreach ($key in @($Tokens.Keys)) { $w = $w.Replace('{' + $key + '}', [string]$Tokens[$key]) }
            $args2.Add($w)
        }
        $program = $words[0]
        $shown = $program + ' ' + ($args2 -join ' ')
        Write-SetupLog "GENERATE.md: $shown"
        $label = @($args2 | Where-Object { $_ -like '*.py' } | Select-Object -First 1)
        if ($label.Count -gt 0) { $label = [System.IO.Path]::GetFileName($label[0]) } else { $label = $program }
        Write-Step "Generating data ($label)"
        if ($program -match '^(python|py)$') {
            if (-not $Python) { throw 'GENERATE.md needs Python and none was found.' }
            # "py -3 script.py": the -3 is already in the interpreter Setup chose.
            if ($program -eq 'py' -and $args2.Count -gt 0 -and $args2[0] -match '^-3(\.\d+)?$') { $args2.RemoveAt(0) }
            $file = $Python.File
            $all = @($Python.Pre) + @('-X', 'utf8', '-B') + $args2.ToArray()
        } else {
            $file = $program
            $all = $args2.ToArray()
        }
        $code = Invoke-GeneratorCommand -File $file -Arguments $all -WorkDir $srcDir
        if ($code -ne 0) { throw "GENERATE.md step failed with exit code $code ($shown). Its own messages are above." }
        $ran = $true
    }
    return $ran
}

function Get-ExpectedOutputs {
    # What a finished run of a converter must have left, relative to its output folder. Not every file: the rest is
    # covered by the list of files written (Write-OutputList). Some converters leave a picture or a table out and
    # still exit with 0, so these are checked after every conversion.
    param([string]$Name, [string]$Variant = '')
    switch ($Name) {
        'css' {
            'convert_log.txt'; 'css_layout.json'; 'screen\bg.png'; 'screen\ready.png'
            # The mode box (TERRASMASH is composed from Melee's letters) and the mode menu.
            'css_geometry.json'; 'screen\mode\terrasmash.png'; 'screen\mode\1.png'; 'screen\mode\teams.png'
            'screen\menu\bg.png'; 'screen\menu\bar\on.png'; 'screen\menu\bar\off.png'; 'screen\menu\label\melee.png'
            foreach ($i in 0..24) { "screen\portrait\$i.png" }
            foreach ($i in 0..2) { "screen\hand\$i.png" }
            foreach ($i in 0..3) {
                "screen\token\$i.png"
                foreach ($state in 'human', 'cpu', 'closed') { "screen\panel\$i\$state.png" }
            }
            'screen\token\cpu.png'
        }
        'hud' { 'convert_log.txt'; 'hud_layout.json'; 'player_tag.json'; 'magnifier_math.json' }
        'sss' { 'convert_log.txt'; 'css_layout.json'; 'stage_select.json'; 'final_destination.json'; 'screen\bg.png'; 'screen\cursor.png' }
        'results' {
            'convert_log.txt'; 'css_layout.json'; 'results_camera.json'; 'screen\game\0.png'; 'screen\time\0.png'
            if ($Variant -ne 'noposes') {
                foreach ($code in 'Ca', 'Cl', 'Dk', 'Dr', 'Fc', 'Fe', 'Fx', 'Gn', 'Gw', 'Kb', 'Kp', 'Lg', 'Lk', 'Mr', 'Ms',
                        'Mt', 'Ns', 'Pc', 'Pe', 'Pk', 'Pp', 'Pr', 'Sk', 'Ss', 'Ys', 'Zd') { "poses\$code.mtra" }
            }
        }
        'models' { Get-ModelLayoutExpected }
        'audio' { 'manifest.tsv'; 'audio\us\smash2.sem' }
    }
}

function Get-OutputDir {
    param([string]$DataRoot, [string]$Name)
    if ($Name -eq 'audio') { return (Join-Path $DataRoot 'audio_us') }
    return (Join-Path $DataRoot $Name)
}

function Write-OutputList {
    # Records every file in a converter's folder after a run that succeeded, so that one that disappears later is
    # noticed. The audio extractor writes its own list (audio_us\manifest.tsv).
    param([string]$DataRoot, [string]$Name)
    $dir = [System.IO.Path]::GetFullPath((Get-OutputDir $DataRoot $Name)).TrimEnd('\')
    $names = New-Object System.Collections.Generic.List[string]
    foreach ($file in [System.IO.Directory]::GetFiles($dir, '*', [System.IO.SearchOption]::AllDirectories)) {
        $names.Add($file.Substring($dir.Length + 1))
    }
    $path = Get-StampPath $DataRoot "$Name.files"
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($path)) | Out-Null
    [System.IO.File]::WriteAllLines($path, $names.ToArray(), (New-Object System.Text.UTF8Encoding $false))
}

function Get-ListedOutputs {
    # The files the last successful run left, or $null when there is no such record (a data folder from an older
    # version of these scripts: its conversions are redone once).
    param([string]$DataRoot, [string]$Name)
    if ($Name -eq 'audio') {
        $manifest = Join-Path (Get-OutputDir $DataRoot $Name) 'manifest.tsv'
        if (-not [System.IO.File]::Exists($manifest)) { return $null }
        $listed = New-Object System.Collections.Generic.List[string]
        foreach ($line in [System.IO.File]::ReadAllLines($manifest)) {
            if ($line.StartsWith('#') -or $line.StartsWith("path`t") -or -not $line) { continue }
            $listed.Add($line.Split("`t")[0].Replace('/', '\'))
        }
        return ,($listed.ToArray())
    }
    $path = Get-StampPath $DataRoot "$Name.files"
    if (-not [System.IO.File]::Exists($path)) { return $null }
    return ,([System.IO.File]::ReadAllLines($path))
}

function Get-MissingOutputs {
    # Of the names given (relative to the converter's folder), those that are not there.
    param([string]$DataRoot, [string]$Name, [string[]]$Names)
    $dir = Get-OutputDir $DataRoot $Name
    $missing = New-Object System.Collections.Generic.List[string]
    foreach ($rel in $Names) {
        if ($rel -and -not [System.IO.File]::Exists([System.IO.Path]::Combine($dir, $rel))) { $missing.Add($rel) }
    }
    return ,($missing.ToArray())
}

function Test-OutputsComplete {
    # True when the converter's files are all still there: the expected ones and every one its last run wrote.
    param([string]$DataRoot, [string]$Name, [string]$Variant = '')
    $listed = Get-ListedOutputs $DataRoot $Name
    if ($null -eq $listed) { return $false }
    if ((Get-MissingOutputs $DataRoot $Name @(Get-ExpectedOutputs $Name $Variant)).Count -gt 0) { return $false }
    return ((Get-MissingOutputs $DataRoot $Name $listed).Count -eq 0)
}

function Complete-Conversion {
    # After a converter run that exited with 0: fails when expected files are missing, else records what it wrote.
    param([string]$DataRoot, [string]$Name, [string]$Variant = '')
    $lost = Get-MissingOutputs $DataRoot $Name @(Get-ExpectedOutputs $Name $Variant)
    if ($lost.Count -gt 0) {
        $first = ($lost | Select-Object -First 5) -join ', '
        throw ("{0} expected {1} files are missing (for example: {2}). Conversion is incomplete; no stamp written." -f $lost.Count, $Name, $first)
    }
    if ($Name -ne 'audio') { Write-OutputList $DataRoot $Name }
}

function Write-LostNote {
    # Said before a conversion that runs again because files of the last one are gone.
    param([string]$DataRoot, [string]$Name)
    $listed = Get-ListedOutputs $DataRoot $Name
    if ($null -eq $listed -or -not (Read-Stamp $DataRoot "$Name.txt")) { return }
    $lost = Get-MissingOutputs $DataRoot $Name $listed
    if ($lost.Count -gt 0) {
        Write-Step ("{0} files of the {1} conversion are missing (for example {2}). It is made again." -f $lost.Count, $Name, $lost[0])
    }
}

function Get-ConverterSourceHash {
    # Twelve hex digits of a hash of the sources a converter is built from (its own folder and the shared files
    # it compiles), so a converter that changed in an update redoes its output instead of "Already done".
    param([string]$Name)
    if ($null -eq $script:ConverterHashCache) { $script:ConverterHashCache = @{} }
    if ($script:ConverterHashCache.ContainsKey($Name)) { return $script:ConverterHashCache[$Name] }
    $paths = @()
    switch ($Name) {
        'css'     { $paths = @('tools\css_convert') }
        'hud'     { $paths = @('tools\hud_convert', 'tools\css_convert\HsdRender.cs', 'tools\css_convert\Png.cs', 'tools\css_convert\DolLayout.cs') }
        'sss'     { $paths = @('tools\sss_convert', 'tools\css_convert\HsdRender.cs', 'tools\css_convert\Png.cs', 'Common\Configs\StageDiscArchive.cs') }
        'results' { $paths = @('tools\result_convert', 'tools\css_convert\HsdRender.cs', 'tools\css_convert\Png.cs', 'tools\css_convert\DolLayout.cs') }
        'models'  { $paths = @('tools\model_convert') }
        'audio'   { $paths = @('tools\sound_extract') }
    }
    $hash = (Get-TerrasmashTreeHash -BaseDir (Join-Path $script:RepoRoot 'source') -Paths $paths).Substring(0, 12)
    $script:ConverterHashCache[$Name] = $hash
    return $hash
}

function Test-ConverterCurrent {
    # Skip only when the marker exists and the stamp says this same converter code ran on this same extract.
    # A new disc image or an updated converter (different stamp) forces the converter to run again. Without an
    # extract stamp (-SkipDisc on a hand-made files folder) nothing proves the output belongs to these files,
    # so the converter always runs.
    param([string]$DataRoot, [string]$StampName, [string]$Marker, [string]$ExtractToken, [string]$Variant = '')
    if ($script:Rebuild) { return $false }
    if (-not (Test-Path -LiteralPath $Marker)) { return $false }
    if ([string]::IsNullOrWhiteSpace($ExtractToken)) { return $false }
    $saved = Read-Stamp $DataRoot $StampName
    if ([string]::IsNullOrWhiteSpace($saved)) { return $false }
    $name = [System.IO.Path]::GetFileNameWithoutExtension($StampName)
    if ($saved -ne (Get-ConverterStampValue $name $ExtractToken $Variant)) { return $false }
    return (Test-OutputsComplete $DataRoot $name $Variant)
}

function Update-LegacyAudioStamp {
    # The audio banks come from the disc image, not from files\, so redoing them needs the image, which the
    # player may have moved or deleted since. A stamp from before the converter hash existed holds just the
    # extract token: when it matches, the audio was made from this disc and is kept, and the stamp is rewritten
    # in the new format. (The other converters read files\ and are redone after an update, on purpose.)
    param([string]$DataRoot, [string]$Marker, [string]$ExtractToken)
    if ($script:Rebuild) { return $false }
    if ([string]::IsNullOrWhiteSpace($ExtractToken)) { return $false }
    if (-not (Test-Path -LiteralPath $Marker)) { return $false }
    if ((Read-Stamp $DataRoot 'audio.txt') -ne $ExtractToken) { return $false }
    if (-not (Test-OutputsComplete $DataRoot 'audio')) { return $false }
    Write-Stamp $DataRoot 'audio.txt' (Get-ConverterStampValue 'audio' $ExtractToken)
    return $true
}

function Get-ConverterStampValue {
    # "conv-<hash of the converter sources>[|variant]|<extract token>"
    param([string]$Name, [string]$ExtractToken, [string]$Variant = '')
    $value = 'conv-' + (Get-ConverterSourceHash $Name)
    if ($Variant) { $value += '|' + $Variant }
    return ($value + '|' + $ExtractToken)
}

# This version certifies only the automatic layout, not exhaustive asset integrity.
function Get-ModelLayoutStampValue {
    param([string]$ExtractToken)
    return ('models-layout-v2|' + (Get-ConverterSourceHash 'models') + '|' + $ExtractToken)
}

function Get-ModelLayoutExpected {
    # Files (relative to <data>\models) that a finished conversion leaves: a fighter body, the common effects, and
    # everything the mod loads by name from the --articles pass (Common\Rendering: ItemsArticles.cs,
    # KirbyCopyArticles.cs, FighterRenderer.cs).
    $files = @('effects\EfCoData\effects.json', 'Co\PlCo_rebirth.mtbm')
    foreach ($code in 'Ca', 'Cl', 'Dk', 'Dr', 'Fc', 'Fe', 'Fx', 'Gn', 'Gw', 'Kb', 'Kp', 'Lg', 'Lk', 'Mr', 'Ms', 'Mt',
            'Nn', 'Ns', 'Pc', 'Pe', 'Pk', 'Pp', 'Pr', 'Sk', 'Ss', 'Ys', 'Zd') { $files += "$code\Pl${code}Nr.mtbm" }
    # --kirby-copies: the hats, the body parts of the copies without one, and Game & Watch's (Nr only).
    foreach ($code in 'Ca', 'Cl', 'Dr', 'Fe', 'Fx', 'Gn', 'Kp', 'Lg', 'Lk', 'Mr', 'Ms', 'Ns', 'Pc', 'Pe', 'Pk', 'Pp',
            'Sk', 'Ss', 'Ys', 'Zd') { $files += "Kb\PlKbCp${code}_hat.mtbm" }
    foreach ($code in 'Dk', 'Fc', 'Mt', 'Pr') {
        $files += "Kb\PlKbCp${code}_metal.mtbm"
        foreach ($costume in 'Nr', 'Bu', 'Gr', 'Re', 'Wh', 'Ye') { $files += "Kb\PlKb${costume}Cp$code.mtbm" }
    }
    $files += 'Kb\PlKbNrCpGw.mtbm'
    foreach ($kind in 6, 7, 12) { $files += "ItCo\ItCo_art$kind.mtbm" }
    foreach ($face in 0..7) { $files += "Pe\PlPe_art1_face$face.mtbm" }
    foreach ($copy in @('Cl_art0', 'Cl_art1', 'Dr_art0', 'Fc_art3', 'Fc_art4', 'Fx_art0', 'Fx_art1', 'Gw_art5',
            'Gw_art6', 'Lg_art0', 'Lk_art0', 'Lk_art1', 'Mr_art0', 'Mt_art3', 'Ns_art0', 'Ns_art1', 'Pc_art1',
            'Pe_art0', 'Pk_art1', 'Pp_art0', 'Sk_art0', 'Sk_art1', 'Ss_art0', 'Ys_art5')) {
        $files += "Kb\PlKbCp$copy.mtbm"
    }
    foreach ($link in @('Cl\PlCl_art2_spec54', 'Cl\PlCl_art2_spec58', 'Cl\PlCl_art2_spec5C', 'Lk\PlLk_art2_spec54',
            'Lk\PlLk_art2_spec58', 'Lk\PlLk_art2_spec5C', 'Ns\PlNs_art10_spec54', 'Pp\PlPp_art2_spec24',
            'Ss\PlSs_art3_spec64', 'Ss\PlSs_art3_spec68', 'Ss\PlSs_art3_spec6C', 'Ss\PlSs_art3_spec70', 'Ss\PlSs_art4')) {
        $files += "$link.mtbm"
    }
    # Written last by that pass, after the texture-animation images (<Xx>\tex\fnv).
    $files += 'convert_report_articles.json'
    return $files
}


function Test-ModelLayoutCurrent {
    param([string]$DataRoot, [string]$ExtractToken)
    if ($script:Rebuild) { return $false }
    if (-not (Test-OutputsComplete $DataRoot 'models')) { return $false }
    if ([string]::IsNullOrWhiteSpace($ExtractToken)) { return $false }
    return (Read-Stamp $DataRoot 'models.txt') -eq (Get-ModelLayoutStampValue $ExtractToken)
}

function Get-NativeRebuildReason {
    # $null when melee_core.dll exists and was built from the native sources and pins of this checkout.
    # Otherwise the sentence that says why step 2 runs. A DLL from an older version of these scripts has
    # no record and is rebuilt once: nothing says what it was built from.
    param([string]$DataRoot, [string]$Dll)
    if (-not (Test-Path -LiteralPath $Dll)) { return 'melee_core.dll is not built yet.' }
    $idFile = Join-Path $DataRoot 'native\melee_core.build-id'
    $have = ''
    if ([System.IO.File]::Exists($idFile)) { $have = ([System.IO.File]::ReadAllText($idFile)).Trim() }
    if ([string]::IsNullOrWhiteSpace($have)) {
        return 'melee_core.dll has no build record (it comes from an older version of these scripts). It is rebuilt once so that it matches this version.'
    }
    if ($have -ne (Get-TerrasmashNativeFingerprint -RepoRoot $script:RepoRoot)) {
        return 'The native sources or their pinned versions changed since melee_core.dll was built. It is rebuilt (the downloaded compiler is reused).'
    }
    return $null
}

function Test-ExtractPresent {
    # True when step 1 has nothing to do: no disc image is read and Python is not needed for it.
    param([string]$DataRoot, [string]$ImagePath)
    $files = Join-Path $DataRoot 'files'
    return [bool]((Test-Path -LiteralPath (Join-Path $files 'PlCo.dat')) -and (Test-Path -LiteralPath (Join-Path $files 'main.dol')) -and
        (Read-Stamp $DataRoot 'extract.txt') -and -not $script:Rebuild -and [string]::IsNullOrWhiteSpace($ImagePath))
}

function Test-ConversionsDone {
    # True when no screen, model or result is left to convert from this disc, so HSDRaw.dll is not needed.
    # Results without the poses do not count: HSDRaw's folder may bring what they lack.
    param([string]$DataRoot, [string]$ExtractToken)
    foreach ($name in @('css', 'hud', 'sss')) {
        if (-not (Test-ConverterCurrent $DataRoot "$name.txt" (Join-Path $DataRoot "$name\convert_log.txt") $ExtractToken)) { return $false }
    }
    if (-not (Test-ModelLayoutCurrent $DataRoot $ExtractToken)) { return $false }
    return (Test-ConverterCurrent $DataRoot 'results.txt' (Join-Path $DataRoot 'results\convert_log.txt') $ExtractToken 'poses')
}

function Get-SetupPeekRoot {
    # The data folder, when it is known without asking and without writing anything; $null otherwise.
    if (-not [string]::IsNullOrWhiteSpace($script:Root)) {
        $full = Get-TerrasmashFullPath $script:Root
    } elseif (-not $script:ChangeRoot -and ([System.IO.File]::Exists((Get-TerrasmashPointerPath)) -or -not (Test-TerrasmashInteractive))) {
        $full = Read-TerrasmashPointer
    } else {
        return $null
    }
    # A folder that cannot be used is left to Resolve-TerrasmashRoot, which says why.
    if (-not $full -or (Get-TerrasmashRootProblem $full $script:RepoRoot)) { return $null }
    return $full
}

function Assert-SetupReady {
    # What would stop the run later, after the extraction and the DLL build, reported all at once.
    # Writes nothing. Python and the .NET SDK are not reported when Setup can download them: their names are
    # returned, for Install-SetupTools.
    param([string]$DataRoot)
    $download = New-Object System.Collections.Generic.List[string]
    $missing = New-Object System.Collections.Generic.List[string]
    if (-not $script:SkipConvert -and -not [string]::IsNullOrWhiteSpace($script:HsdRaw) -and -not (Test-Path -LiteralPath $script:HsdRaw -PathType Leaf)) {
        $missing.Add("The -HsdRaw file does not exist: $($script:HsdRaw). Correct the path or leave -HsdRaw out.")
    }
    if (-not $script:SkipDisc -and -not (Test-ExtractPresent $DataRoot $script:Iso)) {
        try { $null = Find-Python $DataRoot } catch {
            if (-not $script:NoDownload) { $download.Add('python') } else { $missing.Add('Python 3.8 or newer (the py -3 or python command). Install it from https://www.python.org/downloads/windows/ or run Setup without -NoDownload.') }
        }
    }
    if (-not $script:SkipMod) {
        # The same order as Build-Terrasmash: tModLoader, then "is the .tmod current", then the SDK.
        $install = $null
        try { $install = Get-TModLoaderInstall } catch { $missing.Add($_.Exception.Message) }
        $current = $false
        if ($install -and -not $script:Rebuild) {
            $fingerprint = Get-ModFingerprint (Join-Path $script:RepoRoot 'source') (Join-Path $DataRoot 'build\generated') $install
            $current = Test-ModUpToDate (Join-Path $install.ModsDir 'MeleeTerraria.tmod') $fingerprint (Join-Path $DataRoot 'build\mod-fingerprint.txt')
        }
        if (-not $current) {
            $bundled = ''
            if ($install) { $bundled = $install.DotNet }
            $null = Use-PortableDotNet $DataRoot
            if (-not (Get-DotNetSdk $bundled)) {
                if (-not $script:NoDownload) { $download.Add('dotnet') }
                else { $missing.Add((Get-DotNetSdkReport $bundled) + ' Install the .NET 8 SDK (x64) from Microsoft: https://dotnet.microsoft.com/download/dotnet/8.0 or run Setup without -NoDownload.') }
            }
        }
    }
    if ($missing.Count -gt 0) {
        throw ("Setup cannot start yet. Missing:`n - " + ($missing -join "`n - ") + "`nFix what is listed and run Setup again.")
    }
    return ,($download.ToArray())
}

function Install-SetupTools {
    # Before the long steps: a download that fails stops the run while nothing else has been done.
    param([string]$DataRoot, [string[]]$Names)
    if ($Names -contains 'python') { Install-SetupPython $DataRoot }
    if ($Names -contains 'dotnet') { Install-SetupDotNet $DataRoot }
}

function Lock-TerrasmashData {
    # One Setup per data folder: the steps use fixed file names. The lock is the open handle (no sharing),
    # so Windows drops it even if this process is killed; the file itself stays. The scripts Setup calls do
    # not take it.
    param([string]$DataRoot)
    try {
        return [System.IO.File]::Open((Join-Path $DataRoot '.setup.lock'), [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
    } catch {
        $base = $_.Exception.GetBaseException()
        $code = $base.HResult -band 0xFFFF
        if ($code -eq 32 -or $code -eq 33) {
            throw ("Another installation is already running in this folder ($DataRoot). Wait for it to finish or close the other window, then run Setup again.")
        }
        throw ("Setup cannot create its lock file in $DataRoot ($($base.Message)) Check that you can write to that folder.")
    }
}

function Invoke-Setup {
    Write-Step 'Terrasmash: player setup'
    $peek = Get-SetupPeekRoot
    $tools = @()
    if ($peek) { $tools = Assert-SetupReady $peek }
    $data = Resolve-TerrasmashRoot -Root $Root -ChangeRoot:$ChangeRoot -RepoRoot $script:RepoRoot
    $lock = Lock-TerrasmashData $data
    try {
        # The folder was only known after asking for it.
        if (-not $peek) { $tools = Assert-SetupReady $data }
        Install-SetupTools $data $tools
        return (Invoke-SetupSteps $data)
    } finally {
        $lock.Dispose()
    }
}

function Invoke-SetupSteps {
    param([string]$data)
    # $imagePath is a copy of the -Iso argument. Do not assign to $Iso in this function:
    # PowerShell would then treat every $Iso read as that local.
    $imagePath = $script:Iso
    $script:ConverterHashCache = @{}
    $files = Join-Path $data 'files'
    $dll = Join-Path $data 'native\melee_core.dll'
    $script:SetupLog = Join-Path $data 'build\logs\setup.log'
    $script:Partial = $false
    $script:Missing = New-Object System.Collections.Generic.List[string]
    $ready = New-Object System.Collections.Generic.List[string]
    $skipped = New-Object System.Collections.Generic.List[string]
    if ($SkipDisc) { $skipped.Add('disc extraction (-SkipDisc)') }
    if ($SkipDll) { $skipped.Add('engine DLL (-SkipDll)') }
    if ($SkipConvert) { $skipped.Add('conversions and generators (-SkipConvert)') }
    if ($SkipMod) { $skipped.Add('mod (-SkipMod)') }

    Write-Step ''
    Write-Step '[1/4] Disc image -> files'
    $extractToken = Read-Stamp $data 'extract.txt'
    $header = $null
    $plco = Join-Path $files 'PlCo.dat'
    $mainDol = Join-Path $files 'main.dol'
    # The image path is remembered in the stamp. It is read back when the extract is missing, and for -Rebuild,
    # which redoes the extract and must not ask for the image again.
    if ([string]::IsNullOrWhiteSpace($imagePath) -and ($Rebuild -or -not (Test-Path -LiteralPath $mainDol)) -and $extractToken) {
        $savedPath = ($extractToken -split '\|', 2)[0]
        if (Test-Path -LiteralPath $savedPath -PathType Leaf) { $imagePath = $savedPath }
    }
    if ($SkipDisc) {
        Write-Step 'Step skipped (-SkipDisc).'
    } elseif (Test-ExtractPresent $data $imagePath) {
        Write-Step "Already done: $files (stamp $extractToken). Step skipped. Use -Rebuild or -Iso to repeat."
    } else {
        $python = Find-Python $data
        $header = Resolve-DiscImage $imagePath
        # The path may just have been typed at the question; step 3 (English audio) needs it too.
        $imagePath = $header.Path
        $token = '{0}|{1}|{2}' -f $header.Path, $header.Size, ([System.IO.File]::GetLastWriteTimeUtc($header.Path).Ticks)
        $have = (Test-Path -LiteralPath $plco) -and (Test-Path -LiteralPath $mainDol) -and ($extractToken -eq $token) -and -not $Rebuild
        if ($have) {
            Write-Step 'The same image is already extracted. Step skipped.'
        } else {
            $extractor = Join-Path $script:RepoRoot 'source\tools\extract_iso.py'
            if (-not (Test-Path -LiteralPath $extractor)) { throw "The extractor is missing: $extractor" }
            Write-Step "Extracting with extract_iso.py into $files"
            $extractLog = ''
            Remove-Stamp $data 'extract.txt'
            try {
                $extractLog = Invoke-PythonText $python @($extractor, $header.Path, $files)
            } catch {
                $badStamp = Get-StampPath $data 'extract.txt'
                if ([System.IO.File]::Exists($badStamp)) { [System.IO.File]::Delete($badStamp) }
                throw
            }
            if ($extractLog -match '(?i)\b(short|corto)\b') {
                $badStamp = Get-StampPath $data 'extract.txt'
                if ([System.IO.File]::Exists($badStamp)) { [System.IO.File]::Delete($badStamp) }
                throw 'extract_iso.py wrote a short file. The extract stamp was not written. Check the disc image and run again.'
            }
            if (-not (Test-Path -LiteralPath $plco)) {
                $badStamp = Get-StampPath $data 'extract.txt'
                if ([System.IO.File]::Exists($badStamp)) { [System.IO.File]::Delete($badStamp) }
                throw "Extraction finished but $files\PlCo.dat is missing"
            }
            if (-not (Test-Path -LiteralPath $mainDol)) {
                $badStamp = Get-StampPath $data 'extract.txt'
                if ([System.IO.File]::Exists($badStamp)) { [System.IO.File]::Delete($badStamp) }
                throw "Extraction finished but $files\main.dol is missing"
            }
            Write-Stamp $data 'extract.txt' $token
            $extractToken = $token
        }
    }

    if (-not $SkipDisc) { $ready.Add('game files from your disc') }

    Write-Step ''
    Write-Step '[2/4] Native engine (Build-MeleeCore.bat)'
    $nativeWhy = $null
    if (-not $SkipDll -and -not $Rebuild) { $nativeWhy = Get-NativeRebuildReason $data $dll }
    if ($SkipDll) {
        Write-Step 'Step skipped (-SkipDll).'
    } elseif (-not $Rebuild -and -not $nativeWhy) {
        Write-Step "Already done: $dll (built from these native sources). Step skipped. Use -Rebuild to repeat."
    } else {
        if ($nativeWhy -and (Test-Path -LiteralPath $dll)) { Write-Step $nativeWhy }
        $bat = Join-Path $script:RepoRoot 'Build-MeleeCore.bat'
        if (-not (Test-Path -LiteralPath $bat)) {
            throw 'Build-MeleeCore.bat was not found next to this file. That step builds melee_core.dll. Cannot continue step 2.'
        }
        Write-Step "Calling Build-MeleeCore.bat -Root (the folder is already chosen)."
        $rootForCmd = Get-CmdSafePath $data
        # Run the PowerShell script behind the .bat directly. A "cmd.exe /c call ""..."" -Root ""..."""
        # line breaks on paths with spaces (Documents\My Games) under PowerShell 5.1's argument quoting.
        $bmScript = Join-Path $script:RepoRoot 'scripts\native\Build-MeleeCore.ps1'
        $bmArgs = @('-NoProfile', '-Sta', '-ExecutionPolicy', 'Bypass', '-File', $bmScript, '-Root', $rootForCmd)
        if ($Rebuild) { $bmArgs += '-Rebuild' }
        # When Setup brought its own Python, the DLL build uses it and does not download a second one. First in PATH:
        # a clean Windows has a python.exe there that only opens the Microsoft Store.
        $oldPath = $env:PATH
        $ownPython = Get-PortablePythonExe $data
        if (Test-SetupToolReady $ownPython ([string]$script:PythonEmbedSha256).ToLowerInvariant()) { $env:PATH = (Split-Path -Parent $ownPython) + ';' + $env:PATH }
        try { $bmCode = Invoke-ChildScript $bmArgs } finally { $env:PATH = $oldPath }
        if ($bmCode -ne 0) { throw "Build-MeleeCore.bat exited with code $bmCode (its log is in $data\build\logs\build.log)" }
        if (-not (Test-Path -LiteralPath $dll)) { throw "Build-MeleeCore.bat finished but $dll is missing" }
    }

    if (-not $SkipDll) { $ready.Add('engine DLL') }

    Write-Step ''
    Write-Step '[3/4] Converters and generators'
    if ($SkipConvert) {
        Write-Step 'Step skipped (-SkipConvert).'
    } elseif (-not (Test-Path -LiteralPath (Join-Path $files 'PlCo.dat'))) {
        throw "$files\PlCo.dat does not exist. Nothing is converted without the extracted disc. Remove -SkipDisc or pass -Iso."
    } else {
        $python = $null
        try {
            try { $python = Find-Python $data } catch {
                if ($NoDownload) { throw }
                Install-SetupPython $data
                $python = Find-Python $data
            }
        } catch {
            Write-Step $_.Exception.Message
            Add-Missing 'generated move data (Python 3.8 or newer was not found)'
        }
        $audio = Join-Path $data 'audio_us'
        $sem = Join-Path $audio 'audio\us\smash2.sem'
        if (Test-ConverterCurrent $data 'audio.txt' $sem $extractToken) {
            Write-Step "English audio already present: $sem"
            $ready.Add('English audio')
        } elseif (Update-LegacyAudioStamp $data $sem $extractToken) {
            Write-Step "English audio already present: $sem (made from this disc by an earlier version; stamp updated)"
            $ready.Add('English audio')
        } elseif (-not $python) {
            Write-Step 'Without Python the English audio is not extracted.'
            Add-Missing 'English audio (needs Python)'
        } else {
            if ([string]::IsNullOrWhiteSpace($imagePath)) {
                $saved = Read-Stamp $data 'extract.txt'
                if ($saved) { $imagePath = ($saved -split '\|', 2)[0] }
            }
            if ([string]::IsNullOrWhiteSpace($imagePath) -or -not (Test-Path -LiteralPath $imagePath -PathType Leaf)) {
                if ((Test-Path -LiteralPath $sem) -and -not $Rebuild -and -not [string]::IsNullOrWhiteSpace($extractToken) -and (Test-OutputsComplete $data 'audio')) {
                    # The files are there, they belong to a known disc, and the image is not: keep them, and say how to redo them.
                    # Without the extract stamp nothing proves that, so that case stays "partial".
                    Write-Step "The English audio extractor changed (or its stamp is missing) and the disc image is no longer at its remembered path. The audio already in $audio is kept; pass -Iso <image> to extract it again."
                    $ready.Add('English audio')
                } else {
                    Write-Step 'The image path for the English audio is not known. Pass -Iso to repeat only that step.'
                    Add-Missing 'English audio (pass -Iso <image>)'
                }
            } else {
                try {
                    $audioScript = Join-Path $script:RepoRoot 'source\tools\sound_extract\extract_audio_us.py'
                    Write-Step "English audio -> $audio"
                    Remove-Stamp $data 'audio.txt'
                    Invoke-Python $python @($audioScript, '--iso', $imagePath, '--out', $audio, '--flat', $files)
                    Complete-Conversion $data 'audio'
                    $lost = Get-MissingOutputs $data 'audio' (Get-ListedOutputs $data 'audio')
                    if ($lost.Count -gt 0) { throw ("{0} audio files of the extractor's list are missing (for example: {1})." -f $lost.Count, $lost[0]) }
                    Write-Stamp $data 'audio.txt' (Get-ConverterStampValue 'audio' $extractToken)
                    $ready.Add('English audio')
                } catch {
                    Write-Step $_.Exception.Message
                    Add-Missing 'English audio (the extraction failed, see above)'
                }
            }
        }

        # Find-HsdRawDll already prefers -HsdRaw, then TERRASMASH_HSDRAW, then <data>\toolchain\HSDRaw.dll.
        # Nothing is downloaded when one of those is a real file, or when -NoDownload was passed.
        $hsd = Find-HsdRawDll $HsdRaw $data
        $conversionsDone = Test-ConversionsDone $data $extractToken
        if (-not $conversionsDone -and (Test-HsdRawDownloadWanted $hsd ([bool]$NoDownload))) {
            $hsd = Install-HsdRawToolchain $data
        }
        $install = $null
        try { $install = Get-TModLoaderInstall } catch { $install = $null }
        # As in Assert-SetupReady: without tModLoader (allowed with -SkipMod) the SDK of the system still counts.
        $bundled = ''
        if ($install) { $bundled = $install.DotNet }
        $null = Use-PortableDotNet $data
        $sdk = Get-DotNetSdk $bundled
        if (-not $sdk -and -not $conversionsDone -and -not $NoDownload) {
            try {
                Install-SetupDotNet $data
                $sdk = Get-DotNetSdk $bundled
            } catch { Write-Step $_.Exception.Message }
        }
        $runner = $bundled
        if ($sdk) { $runner = $sdk }
        if ($conversionsDone) {
            Write-Step 'The screens, fighter models and results were already converted from this disc. Step skipped. Use -Rebuild to repeat.'
            foreach ($what in @('character select screen', 'HUD', 'stage select screen', 'fighter models', 'results screen')) { $ready.Add($what) }
        } elseif (-not $hsd -or -not $sdk) {
            $lacks = @()
            if (-not $hsd) { $lacks += 'HSDRaw.dll' }
            if (-not $sdk) { $lacks += 'the .NET SDK' }
            $lacks = $lacks -join ' and '
            Write-Step "The screens and fighter models were not converted in this run. Missing: $lacks."
            if (Test-Path -LiteralPath $dll) { Write-Step 'The engine DLL is already built.' }
            if (-not $sdk) { Write-Step (Get-DotNetSdkReport $bundled) }
            if (-not $hsd) { Write-Step ("Place HSDRaw.dll at {0} or pass -HsdRaw <path>, and run again." -f (Join-Path $data 'toolchain\HSDRaw.dll')) }
            if (-not $sdk) { Write-Step 'Install the .NET 8 SDK, or run Setup again without -NoDownload and with internet.' }
            Add-Missing "screens and fighter models (needs $lacks)"
        } else {
            $sdkNote = Get-DotNetSdkNote $sdk
            if ($sdkNote) { Write-Step $sdkNote }
            $tools = Join-Path $script:RepoRoot 'source\tools'
            $jobs = @(
                @{ Name = 'css'; Csproj = (Join-Path $tools 'css_convert\CssConvert.csproj'); Out = (Join-Path $data 'css'); Marker = 'convert_log.txt'; Args = @('--disc', $files, '--out', (Join-Path $data 'css')) },
                @{ Name = 'hud'; Csproj = (Join-Path $tools 'hud_convert\HudConvert.csproj'); Out = (Join-Path $data 'hud'); Marker = 'convert_log.txt'; Args = @('--disc', $files, '--out', (Join-Path $data 'hud')) },
                @{ Name = 'sss'; Csproj = (Join-Path $tools 'sss_convert\SssConvert.csproj'); Out = (Join-Path $data 'sss'); Marker = 'convert_log.txt'; Args = @('--disc', $files, '--out', (Join-Path $data 'sss')) }
            )
            $titles = @{ css = 'character select screen'; hud = 'HUD'; sss = 'stage select screen' }
            foreach ($job in $jobs) {
                $marker = Join-Path $job.Out $job.Marker
                if (Test-ConverterCurrent $data ($job.Name + '.txt') $marker $extractToken) {
                    Write-Step ("Already done: {0}. Step skipped." -f $marker)
                    $ready.Add($titles[$job.Name])
                    continue
                }
                try {
                    Write-LostNote $data $job.Name
                    Write-Step ("Converting {0} -> {1}" -f $job.Name, $job.Out)
                    Remove-Stamp $data ($job.Name + '.txt')
                    $dllPath = Build-Converter $sdk $job.Csproj $hsd $data
                    Invoke-Tool $runner $dllPath $job.Args
                    Complete-Conversion $data $job.Name
                    Write-Stamp $data ($job.Name + '.txt') (Get-ConverterStampValue $job.Name $extractToken)
                    $ready.Add($titles[$job.Name])
                } catch {
                    Write-Step ("ERROR in {0}: {1}" -f $job.Name, $_.Exception.Message)
                    Add-Missing ($titles[$job.Name] + ' (conversion failed, see above)')
                }
            }

            $models = Join-Path $data 'models'
            $modelMarker = Join-Path $models 'Mr\PlMrNr.mtbm'
            if (Test-ModelLayoutCurrent $data $extractToken) {
                Write-Step "Models already present: $modelMarker"
                $ready.Add('fighter models')
            } else {
                try {
                    Write-LostNote $data 'models'
                    Write-Step "Models -> $models (all 26 fighters; this takes a while)"
                    Remove-Stamp $data 'models.txt'
                    $modelProj = Join-Path $tools 'model_convert\MeleeModelConvert.csproj'
                    $modelDll = Build-Converter $sdk $modelProj $hsd $data
                    Invoke-Tool $runner $modelDll @($files, $models)
                    Invoke-Tool $runner $modelDll @('--effects', $files, (Join-Path $models 'effects'))
                    Invoke-Tool $runner $modelDll @('--common', $files, $models)
                    Invoke-Tool $runner $modelDll @('--kirby-copies', $files, $models)
                    Invoke-Tool $runner $modelDll @('--articles', $files, $models)
                    Complete-Conversion $data 'models'
                    Write-Stamp $data 'models.txt' (Get-ModelLayoutStampValue $extractToken)
                    $ready.Add('fighter models')
                } catch {
                    Write-Step ("ERROR in models: " + $_.Exception.Message)
                    Add-Missing 'fighter models (conversion failed, see above)'
                }
            }

            $results = Join-Path $data 'results'
            $resultMarker = Join-Path $results 'convert_log.txt'
            $scripts = Find-HsdScripts $hsd
            # The stamp says whether the poses were made, so that adding the HSDLib descriptors later makes
            # the next run convert them, and so that a run that skipped them is not reported as complete.
            $posesDone = Test-ConverterCurrent $data 'results.txt' $resultMarker $extractToken 'poses'
            $noPosesDone = (-not $scripts) -and (Test-ConverterCurrent $data 'results.txt' $resultMarker $extractToken 'noposes')
            if ($posesDone) {
                Write-Step "Results already present: $resultMarker"
                $ready.Add('results screen')
            } elseif ($noPosesDone) {
                Write-Step "Results already present: $resultMarker (without the poses: command_fighter.yml and command_controls.yml were not found next to HSDRaw)"
                $ready.Add('results screen (without poses)')
                Add-Missing 'results screen poses'
            } else {
                try {
                    $resultProj = Join-Path $tools 'result_convert\ResultConvert.csproj'
                    Write-LostNote $data 'results'
                    Remove-Stamp $data 'results.txt'
                    $resultDll = Build-Converter $sdk $resultProj $hsd $data
                    $resultArgs = @('--disc', $files, '--out', $results)
                    $variant = 'poses'
                    if ($scripts) {
                        Write-Step "Results -> $results (with the HSDLib descriptors)"
                        $resultArgs += @('--scripts', $scripts)
                    } else {
                        Write-Step 'command_fighter.yml / command_controls.yml were not found next to HSDRaw. Converting the banners and skipping the poses.'
                        $resultArgs += '--no-poses'
                        $variant = 'noposes'
                    }
                    Invoke-Tool $runner $resultDll $resultArgs
                    Complete-Conversion $data 'results' $variant
                    Write-Stamp $data 'results.txt' (Get-ConverterStampValue 'results' $extractToken $variant)
                    if ($variant -eq 'noposes') {
                        $ready.Add('results screen (without poses)')
                        Add-Missing 'results screen poses'
                    } else {
                        $ready.Add('results screen')
                    }
                } catch {
                    Write-Step ("ERROR in results: " + $_.Exception.Message)
                    Add-Missing 'results screen (conversion failed, see above)'
                }
            }
        }

        $genDoc = Join-Path $script:RepoRoot 'source\tools\GENERATE.md'
        $tokens = @{
            files   = $files
            root    = $data
            iso     = $(if ($header) { $header.Path } elseif ($imagePath) { $imagePath } else { '' })
            source  = (Join-Path $script:RepoRoot 'source')
            css     = (Join-Path $data 'css')
            hud     = (Join-Path $data 'hud')
            models  = (Join-Path $data 'models')
            results = (Join-Path $data 'results')
            audio   = (Join-Path $data 'audio_us')
            sss     = (Join-Path $data 'sss')
            hsdraw  = $(if ($hsd) { $hsd } else { '' })
        }
        $ranDoc = $false
        try {
            if (-not $python) {
                Write-Step 'Without Python, GENERATE.md and gen_common.py are not run.'
            } elseif (Test-Path -LiteralPath $genDoc) {
                $ranDoc = Invoke-GenerateMd $genDoc $tokens $python
                if (-not $ranDoc) { Write-SetupLog 'GENERATE.md has no executable lines (python/dotnet). Continuing with gen_common.py if the source is a stub.' }
            } else {
                Write-SetupLog 'source\tools\GENERATE.md is missing. The output of the move generators is not invented.'
            }
            if ($python) {
                $commonCs = Join-Path $script:RepoRoot 'source\Common\Combat\MeleeCommon.cs'
                $commonOut = [System.IO.Path]::Combine($data, 'build', 'generated', 'Common', 'Combat', 'MeleeCommon.g.cs')
                if (Test-StubSource $commonCs) {
                    $gen = Join-Path $script:RepoRoot 'source\tools\gen_common.py'
                    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($commonOut)) | Out-Null
                    Write-Step "gen_common.py -> $commonOut"
                    Invoke-Python $python @($gen, (Join-Path $files 'PlCo.dat'), '--out', $commonOut, '--src', (Join-Path $script:RepoRoot 'source'))
                } else {
                    Write-SetupLog 'MeleeCommon.cs is still the table from the tree. It is not overwritten. Once GENERATE.md names the output, that file takes precedence.'
                }
                Write-SetupLog 'gen_moves.py, gen_actions.py and gen_clips.py read moves_all.json, an animations directory and a GLB (MoveCli, AnimCli, GlbCli). Those tools are not in this tree: that step stays pending.'
                Write-SetupLog 'The same goes for gen_bones.py and gen_hud.py: they need a GLB or the HudCli output.'
            }
        } catch {
            Write-Step ("ERROR in generators: " + $_.Exception.Message)
            Add-Missing 'generated move data (a generator failed, see above)'
        }
    }

    Write-Step ''
    Write-Step '[4/4] Mod (Build-Terrasmash.bat)'
    if ($SkipMod) {
        Write-Step 'Step skipped (-SkipMod).'
    } else {
        # Call the script behind Build-Terrasmash.bat directly: cmd.exe /c "call ""..."" ..." breaks on
        # paths with spaces (Documents\My Games) under PowerShell 5.1's argument quoting.
        $btScript = Join-Path $script:RepoRoot 'scripts\Build-Terrasmash.ps1'
        $rootForCmd = Get-CmdSafePath $data
        $btArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $btScript)
        if ($Rebuild) { $btArgs += '-Rebuild' } else { $btArgs += '-SkipIfCurrent' }
        $btArgs += @('-DataRoot', $rootForCmd)
        $btCode = Invoke-ChildScript $btArgs
        if ($btCode -ne 0) { throw "Build-Terrasmash.bat exited with code $btCode (see the lines above)" }
    }

    if (-not $SkipMod) { $ready.Add('mod (MeleeTerraria.tmod)') }

    Write-Step ''
    if ($script:Partial) { Write-Step 'Finished partially.' } else { Write-Step 'Done.' }
    if ($ready.Count -gt 0) { Write-Step ('Ready: ' + ($ready -join ', ') + '.') }
    if ($skipped.Count -gt 0) { Write-Step ('Skipped because you asked: ' + ($skipped -join ', ') + '.') }
    if ($script:Missing.Count -gt 0) { Write-Step ('Missing: ' + ($script:Missing -join '; ') + '.') }
    Write-Step "Data: $data"
    if ($SkipMod) {
        Write-Step 'The mod was not built (-SkipMod). Run Setup again without it before playing.'
    } else {
        Write-Step 'Enable Melee Terraria in the Mods menu of tModLoader. The scripts do not modify enabled.json.'
    }
    if ($script:Partial) { return 3 }
    return 0
}

# A direct run is the player setup. Dot-sourcing (the HSDRaw self-test) stops here so the functions
# above can be called without starting the four steps.
if ($MyInvocation.InvocationName -ne '.') {
    try {
        $exitCode = Invoke-Setup
        exit $exitCode
    } catch {
        Write-Host ("ERROR: " + $_.Exception.Message)
        exit 1
    }
}
