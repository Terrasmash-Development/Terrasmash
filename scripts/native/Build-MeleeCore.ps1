# SPDX-License-Identifier: GPL-3.0-or-later
# Double-click entry is Build-MeleeCore.bat. PowerShell 5.1. No administrator.
# Downloads, the player data root, cmake/ninja, then Invoke-MeleeBridge.
param(
    [string]$Root = "",
    [switch]$ChangeRoot,
    [switch]$Clean,
    [switch]$Rebuild
)

$ErrorActionPreference = "Stop"
$script:LogPath = $null
$script:SubstLetter = $null
$script:ExitCode = 1

function Write-BuildLog {
    param([string]$Message)
    if ($null -eq $Message) { $Message = "" }
    Write-Host $Message
    if ($script:LogPath) {
        $utf8 = New-Object System.Text.UTF8Encoding $false
        [System.IO.File]::AppendAllText($script:LogPath, $Message + "`r`n", $utf8)
    }
}

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $PSScriptRoot "pins.ps1")

$commonRoot = Join-Path $RepoRoot "scripts\common\TerrasmashRoot.ps1"
$script:HaveCommonRoot = $false
if (Test-Path -LiteralPath $commonRoot) {
    . $commonRoot
    if (Get-Command Get-TerrasmashRoot -ErrorAction SilentlyContinue) {
        $script:HaveCommonRoot = $true
    }
}
. (Join-Path $PSScriptRoot "TerrasmashRoot.ps1")
. (Join-Path $PSScriptRoot "Invoke-MeleeBridge.ps1")

function Invoke-Stream {
    param(
        [Parameter(Mandatory)][string]$File,
        [string[]]$ArgList,
        [string]$WorkDir
    )
    $exe = $File
    if ($exe -match '/') { $exe = ($exe -replace '/', '\') }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    if ($ArgList) { $psi.Arguments = (Format-WinArgs -Items $ArgList) } else { $psi.Arguments = "" }
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    if ($WorkDir) {
        $wd = $WorkDir
        if ($wd -match '/') { $wd = ($wd -replace '/', '\') }
        $psi.WorkingDirectory = $wd
    }
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    try {
        [void]$proc.Start()
    } catch {
        throw "STOP: could not run $exe. If antivirus removed it, restore the file and exclude the data folder."
    }
    $errTask = $proc.StandardError.ReadToEndAsync()
    $sb = New-Object System.Text.StringBuilder
    while (-not $proc.StandardOutput.EndOfStream) {
        $line = $proc.StandardOutput.ReadLine()
        if ($null -eq $line) { break }
        [void]$sb.AppendLine($line)
        Write-BuildLog $line
    }
    $proc.WaitForExit()
    $err = ""
    try { $err = [string]$errTask.Result } catch { $err = "" }
    $proc.WaitForExit()
    $code = $proc.ExitCode
    $proc.Dispose()
    if ($err) { Write-BuildLog $err }
    return [pscustomobject]@{ ExitCode = $code; Stdout = $sb.ToString(); Stderr = $err }
}

function Test-ZipMagic {
    param([string]$Path)
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        if ($fs.Length -lt 4) { return $false }
        $b0 = $fs.ReadByte()
        $b1 = $fs.ReadByte()
        return ($b0 -eq 0x50 -and $b1 -eq 0x4B)
    } finally {
        $fs.Dispose()
    }
}

function Assert-ShaPin {
    param([string]$Sha, [string]$What)
    $t = ""
    if ($Sha) { $t = $Sha.Trim().ToLowerInvariant() }
    if ($t -notmatch '^[0-9a-f]{64}$') {
        throw "STOP: the SHA-256 pin of $What is empty or is not 64 hex digits. Not continuing."
    }
    return $t
}

function Test-PinnedFile {
    param([string]$Path, [string]$Sha, [int64]$Size)
    $len = (Get-Item -LiteralPath $Path).Length
    if ($Size -gt 0 -and $len -ne $Size) { return $false }
    if (-not $Sha) { return $false }
    $have = Get-Sha256File $Path
    if ($have -ne $Sha.ToLowerInvariant()) { return $false }
    return $true
}

function Receive-Url {
    param([string]$Url, [string]$Dest)
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    $client.Timeout = [TimeSpan]::FromMinutes(90)
    [void]$client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "TerrasmashBuild/1.0")
    $resp = $null
    $req = $null
    $fs = $null
    $stream = $null
    $start = [int64]0
    if (Test-Path -LiteralPath $Dest) { $start = (Get-Item -LiteralPath $Dest).Length }
    try {
        $req = New-Object System.Net.Http.HttpRequestMessage -ArgumentList @([System.Net.Http.HttpMethod]::Get, $Url)
        if ($start -gt 0) {
            [void]$req.Headers.TryAddWithoutValidation("Range", ("bytes=" + $start + "-"))
            Write-BuildLog ("resuming from " + $start + " bytes")
        }
        try {
            $resp = $client.SendAsync($req, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).Result
        } catch {
            $inner = $_.Exception.Message
            if ($_.Exception.InnerException) { $inner = $_.Exception.InnerException.Message }
            throw "STOP: no network ($inner). Run the bat again. If the zip was already good, it is reused. If it was cut off midway, the partial file is resumed."
        }
        $code = [int]$resp.StatusCode
        if ($code -eq 416) {
            if ($start -gt 0) {
                Write-BuildLog "the partial file already has the size the server announces"
                return
            }
            throw "STOP: the server answered 416: $Url"
        }
        if (-not $resp.IsSuccessStatusCode) {
            if ($code -eq 404) { throw "STOP: file not found (404): $Url" }
            throw "STOP: the server answered $code. Run the bat again. If the zip was already good, it is reused. If it was cut off midway, the partial file is resumed."
        }
        $append = $false
        if ($code -eq 206) {
            $cr = $resp.Content.Headers.ContentRange
            if ($null -eq $cr -or $null -eq $cr.From -or [int64]$cr.From -ne $start) {
                throw "STOP: the 206 response does not continue at byte $start."
            }
            $append = $true
        } elseif ($start -gt 0) {
            Write-BuildLog "the server does not resume. Starting from zero."
            $start = [int64]0
        }
        $stream = $resp.Content.ReadAsStreamAsync().Result
        if ($append) {
            $fs = [System.IO.File]::Open($Dest, [System.IO.FileMode]::Append, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        } else {
            $fs = [System.IO.File]::Create($Dest)
        }
        $buf = New-Object byte[] 1048576
        $got = $start
        $next = [int64]20MB
        while ($next -le $got) { $next += 20MB }
        try {
            while ($true) {
                $n = $stream.Read($buf, 0, $buf.Length)
                if ($n -le 0) { break }
                $fs.Write($buf, 0, $n)
                $got += $n
                if ($got -ge $next) {
                    Write-BuildLog ("download: " + [int]($got / 1MB) + " MB")
                    $next += 20MB
                }
            }
        } catch {
            $inner = $_.Exception.GetBaseException().Message
            throw "STOP: the download was interrupted ($inner). Run the bat again: the partial file is resumed."
        }
    } finally {
        if ($stream) { $stream.Dispose() }
        if ($fs) { $fs.Dispose() }
        if ($resp) { $resp.Dispose() }
        if ($req) { $req.Dispose() }
        $client.Dispose()
    }
}

function Get-ZipTopNames {
    param([string]$Path)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $tops = @{}
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName -replace '\\', '/'
            $top = ($name -split '/')[0]
            if ($top) { $tops[$top] = $true }
        }
        return @($tops.Keys)
    } finally {
        $zip.Dispose()
    }
}

function Expand-ZipTo {
    param([string]$Zip, [string]$Dest)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $Dest) { Remove-Item -LiteralPath $Dest -Recurse -Force }
    [System.IO.Compression.ZipFile]::ExtractToDirectory($Zip, $Dest)
}

# An extraction is only trusted when the last thing its run wrote is there: a marker with the pinned SHA-256
# of the archive. A cut extraction (Ctrl+C, closed window, antivirus blocking a file) or a changed pin has no
# matching marker and is extracted again. gcc.exe is among the first files of the WinLibs zip, long before
# the headers, so "gcc.exe exists" says nothing about a complete tree.
$script:ExtractMarker = ".terrasmash-extracted"

function Test-ExtractedOk {
    param([string]$Dest, [string]$Id)
    $marker = Join-Path $Dest $script:ExtractMarker
    if (-not (Test-Path -LiteralPath $marker)) { return $false }
    return (([System.IO.File]::ReadAllText($marker)).Trim() -eq $Id)
}

function Ensure-Extracted {
    param([string]$Zip, [string]$Dest, [string]$Id, [string]$Label)
    if (Test-ExtractedOk $Dest $Id) { return }
    if (Test-Path -LiteralPath $Dest) {
        Write-BuildLog ($Label + " is not fully extracted (an earlier run was cut off, or the pinned version changed). Extracting it again.")
    } else {
        Write-BuildLog ("extracting " + $Label)
    }
    Expand-ZipTo -Zip $Zip -Dest $Dest
    $utf8m = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText((Join-Path $Dest $script:ExtractMarker), $Id + "`n", $utf8m)
}

# build.ninja is written near the end of the CMake configure; a cut run can leave it half-written.
# The marker is written only after cmake exited with 0.
function Test-ConfigureDone {
    param([string]$BuildDir)
    return ((Test-Path -LiteralPath (Join-Path $BuildDir "build.ninja")) -and (Test-Path -LiteralPath (Join-Path $BuildDir ".terrasmash-configured")))
}

function Remove-NativeBuild {
    # -Rebuild: compile everything again from the sources and the compiler that are already extracted
    # (the upstream build and the bridge build go). The DLL that is there stays until the new one replaces it.
    # -Clean (Everything): start the native build over: also the extracted melee-pc tree, the extracted
    # compiler and the DLL with its files. The downloads (zips and Aurora archives) stay, and so does
    # everything of Setup (stamps, converters, converted files) and the player's own HSDRaw.dll.
    param([string]$WorkRoot, [string]$DataRoot, [switch]$Everything)
    $targets = New-Object System.Collections.Generic.List[string]
    foreach ($rel in @("build\b", "build\bridge-src", "build\melee-pc\build-win")) { $targets.Add((Join-Path $WorkRoot $rel)) }
    if ($Everything) {
        foreach ($rel in @("build\melee-pc", "build\melee-unpack", "build\melee-windows-native.cmake",
                "toolchain\winlibs", "toolchain\python", "toolchain\pins.state")) {
            $targets.Add((Join-Path $WorkRoot $rel))
        }
    }
    # The "fully extracted" markers go first: a delete that stops halfway (antivirus, a program with a file
    # open) must not leave a marker that vouches for the half that stayed.
    $markers = @($targets | ForEach-Object { Join-Path $_ $script:ExtractMarker })
    foreach ($t in @($markers) + @($targets)) {
        try {
            if (Test-Path -LiteralPath $t) { Remove-Item -LiteralPath $t -Recurse -Force -ErrorAction Stop }
        } catch {
            $busy = $t
            if ((Split-Path -Leaf $t) -eq $script:ExtractMarker) { $busy = Split-Path -Parent $t }
            throw "STOP: this folder is in use and could not be deleted: $busy. Close the programs that have a file open there, check that the antivirus is not holding one, and run again."
        }
    }
    if ($Everything) {
        $nativeReal = Join-Path $DataRoot "native"
        foreach ($name in @("melee_core.dll", "melee_core.dll.bak", "melee_core.dll.tmp", "melee_core.sha256", "melee_core.build.log", "melee_core.build-id")) {
            $f = Join-Path $nativeReal $name
            if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force }
        }
    }
}

function Find-GccExe {
    param([string]$Root)
    if (-not (Test-Path -LiteralPath $Root)) { return $null }
    $hits = @(Get-ChildItem -LiteralPath $Root -Recurse -Filter gcc.exe -File -ErrorAction SilentlyContinue)
    $fallback = $null
    foreach ($h in $hits) {
        if ($h.Directory.Name -ne "bin") { continue }
        if ($h.FullName -match '\\mingw64\\bin\\gcc\.exe$') { return $h.FullName }
        if (-not $fallback) { $fallback = $h.FullName }
    }
    return $fallback
}

function Find-ToolExe {
    param([string]$Root, [string]$Name)
    $hit = @(Get-ChildItem -LiteralPath $Root -Recurse -Filter $Name -File -ErrorAction SilentlyContinue) | Select-Object -First 1
    if ($hit) { return $hit.FullName }
    return $null
}

function Test-PythonExe {
    param([string]$Exe)
    if (-not $Exe) { return $null }
    if ($Exe -match 'WindowsApps') { return $null }
    if (-not (Test-Path -LiteralPath $Exe)) { return $null }
    $r = Invoke-Native -File $Exe -ArgList @("-c", "import sys,struct; print('%d.%d.%d' % sys.version_info[:3]); print(struct.calcsize('P')*8)") -AllowFail
    if ($r.ExitCode -ne 0) { return $null }
    $lines = @($r.Stdout.Trim() -split '\r?\n' | Where-Object { $_.Trim() -ne "" })
    if ($lines.Count -lt 2) { return $null }
    $ver = $lines[0].Trim()
    $bits = $lines[1].Trim()
    if ($bits -ne "64") { return $null }
    $parts = $ver.Split('.')
    if ($parts.Count -lt 2) { return $null }
    $maj = [int]$parts[0]
    $min = [int]$parts[1]
    if ($maj -lt 3) { return $null }
    if ($maj -eq 3 -and $min -lt 8) { return $null }
    return $ver
}

function Find-SystemPython {
    $seen = @{}
    foreach ($name in @("python.exe", "python3.exe", "python", "python3")) {
        $cmd = Get-Command $name -ErrorAction SilentlyContinue
        if (-not $cmd) { continue }
        $exe = [string]$cmd.Source
        if (-not $exe) { $exe = [string]$cmd.Path }
        if (-not $exe) { continue }
        if ($seen.ContainsKey($exe)) { continue }
        $seen[$exe] = $true
        $ver = Test-PythonExe $exe
        if ($ver) { return [pscustomobject]@{ Exe = $exe; Version = $ver } }
    }
    return $null
}

function Read-PinsState {
    param([string]$Path)
    $row = @{ commit = ""; winlibs = ""; minor = ""; drive = ""; dawn = ""; sdl3 = ""; nod = ""; abseil = ""; extra = "" }
    if (-not (Test-Path -LiteralPath $Path)) { return $row }
    foreach ($line in [System.IO.File]::ReadAllLines($Path)) {
        $i = $line.IndexOf("=")
        if ($i -lt 1) { continue }
        $k = $line.Substring(0, $i).Trim()
        $v = $line.Substring($i + 1).Trim()
        if ($row.ContainsKey($k)) { $row[$k] = $v }
    }
    return $row
}

function Mount-DataDrive {
    param([string]$Target)
    $subst = Join-Path $env:SystemRoot "System32\subst.exe"
    $want = [System.IO.Path]::GetFullPath($Target).TrimEnd('\')
    $listing = @(& $subst)
    foreach ($line in $listing) {
        if ($line -match '^([A-Z]):\\: => (.*)$') {
            $dest = $Matches[2].Trim().TrimEnd('\')
            try { $dest = [System.IO.Path]::GetFullPath($dest).TrimEnd('\') } catch { }
            if ($dest.Equals($want, [System.StringComparison]::OrdinalIgnoreCase)) {
                return $Matches[1]
            }
        }
    }
    $c = [int][char]'Z'
    while ($c -ge [int][char]'D') {
        $letter = [string][char]$c
        if (Test-Path -LiteralPath ($letter + ":\")) { $c--; continue }
        & $subst ($letter + ":") $Target
        if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath ($letter + ":\"))) { return $letter }
        $c--
    }
    return $null
}

function Dismount-DataDrive {
    param([string]$Letter)
    if (-not $Letter) { return }
    $subst = Join-Path $env:SystemRoot "System32\subst.exe"
    & $subst ($Letter + ":") "/d" | Out-Null
}

function Copy-BridgeSource {
    param([string]$Repo, [string]$Dest)
    if (Test-Path -LiteralPath $Dest) { Remove-Item -LiteralPath $Dest -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $Dest | Out-Null
    $native = Join-Path $Repo "native"
    foreach ($f in @(Get-ChildItem -LiteralPath $native -File)) {
        Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $Dest $f.Name) -Force
    }
    Copy-Item -LiteralPath (Join-Path $native "src") -Destination (Join-Path $Dest "src") -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "bridge_tools.py") -Destination (Join-Path $Dest "bridge_tools.py") -Force
}

function Save-GoodZip {
    param(
        [string]$Url,
        [string]$Dest,
        [string]$Sha,
        [int64]$Size,
        [string]$ReuseLog,
        [string]$BadPinMessage
    )
    $Sha = Assert-ShaPin $Sha $Url
    if (Test-Path -LiteralPath $Dest) {
        $magic = Test-ZipMagic $Dest
        $pinOk = Test-PinnedFile -Path $Dest -Sha $Sha -Size $Size
        if ($magic -and $pinOk) {
            Write-BuildLog $ReuseLog
            Write-BuildLog ("sha256 " + (Split-Path -Leaf $Dest) + " " + (Get-Sha256File $Dest))
            return
        }
        # A damaged or outdated saved copy: fetch it again; the download is checked below.
        Remove-Item -LiteralPath $Dest -Force
        Write-BuildLog ((Split-Path -Leaf $Dest) + " does not match the pin. Downloading it again.")
    }
    $partial = $Dest + ".partial"
    Write-BuildLog ("downloading " + $Url)
    Receive-Url -Url $Url -Dest $partial
    if (-not (Test-Path -LiteralPath $partial)) {
        throw ("STOP: the download left no file. " + $BadPinMessage)
    }
    if (-not (Test-ZipMagic $partial)) {
        Remove-Item -LiteralPath $partial -Force
        throw ("STOP: the download is not a zip. " + $BadPinMessage)
    }
    if (-not (Test-PinnedFile -Path $partial -Sha $Sha -Size $Size)) {
        Remove-Item -LiteralPath $partial -Force
        throw ("STOP: " + $BadPinMessage + " Run the bat again to download it again; if it repeats, check the connection and the antivirus.")
    }
    Move-Item -LiteralPath $partial -Destination $Dest -Force
    Write-BuildLog ("sha256 " + (Split-Path -Leaf $Dest) + " " + (Get-Sha256File $Dest))
}

function Set-FetchUrlHash {
    param([string]$Path, [string]$DeclareName, [string]$Sha)
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "STOP: $Path is missing. Cannot pin $DeclareName."
    }
    $text = [System.IO.File]::ReadAllText($Path)
    $marker = "FetchContent_Declare($DeclareName"
    $i = $text.IndexOf($marker)
    if ($i -lt 0) { throw "STOP: $marker not found in $Path" }
    $end = $text.IndexOf("FetchContent_MakeAvailable", $i)
    if ($end -lt 0) { throw "STOP: $DeclareName does not reach FetchContent_MakeAvailable." }
    $block = $text.Substring($i, $end - $i)
    $want = "URL_HASH SHA256=$Sha"
    if ($block.Contains($want)) { return }
    $rx = [regex]'URL_HASH SHA256=[0-9A-Fa-f]{64}'
    if ($rx.IsMatch($block)) {
        $newBlock = $rx.Replace($block, $want, 1)
    } else {
        $u = $block.IndexOf('URL "')
        if ($u -lt 0) { throw "STOP: $DeclareName has no URL." }
        $nl = $block.IndexOf("`n", $u)
        if ($nl -lt 0) { throw "STOP: could not insert URL_HASH in $DeclareName." }
        $newBlock = $block.Substring(0, $nl) + "`n    " + $want + $block.Substring($nl)
    }
    $text = $text.Substring(0, $i) + $newBlock + $text.Substring($end)
    $utf8h = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($Path, $text, $utf8h)
    Write-BuildLog ("URL_HASH in " + $DeclareName)
}

function Set-AbseilFetchGuard {
    param([string]$Path, [string]$Sha)
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "STOP: $Path is missing. Cannot pin abseil-cpp."
    }
    $original = [System.IO.File]::ReadAllText($Path)
    $text = $original
    $fatalRx = [regex]'[ \t]*message\(FATAL_ERROR "(?:PARADA: abseil-cpp se bajaria sin URL_HASH\. No sigo\.|STOP: abseil-cpp would be downloaded without URL_HASH\. Not continuing\.)"\)\r?\n'
    if ($fatalRx.IsMatch($text)) { $text = $fatalRx.Replace($text, "", 1) }
    $marker = "FetchContent_Declare(abseil-cpp"
    $i = $text.IndexOf($marker)
    if ($i -lt 0) { throw "STOP: FetchContent_Declare(abseil-cpp) not found." }
    $endName = "FetchContent_MakeAvailable(abseil-cpp)"
    $end = $text.IndexOf($endName, $i)
    if ($end -lt 0) { throw "STOP: abseil-cpp does not reach FetchContent_MakeAvailable." }
    $block = $text.Substring($i, $end - $i)
    $fileRx = [regex]'(?m)^([ \t]*)URL(?!_)[ \t]+"file://[^"]*"'
    $fileHit = $fileRx.Match($block)
    if ($fileHit.Success) {
        $restored = $fileHit.Groups[1].Value + "URL " + $script:AbseilUrl
        $block = $block.Remove($fileHit.Index, $fileHit.Length).Insert($fileHit.Index, $restored)
        $text = $text.Substring(0, $i) + $block + $text.Substring($end)
        $end = $text.IndexOf($endName, $i)
        if ($end -lt 0) { throw "STOP: abseil-cpp does not reach FetchContent_MakeAvailable." }
        $block = $text.Substring($i, $end - $i)
    }
    $urlNeedle = "URL " + $script:AbseilUrl
    if ($block.IndexOf($urlNeedle) -lt 0) {
        throw "STOP: the abseil-cpp URL is not the pinned one. Not continuing."
    }
    $hashRx = [regex]'URL_HASH SHA256=[0-9A-Fa-f]{64}'
    if ($Sha) {
        $want = "URL_HASH SHA256=$Sha"
        if (-not $block.Contains($want)) {
            if ($hashRx.IsMatch($block)) {
                $newBlock = $hashRx.Replace($block, $want, 1)
            } else {
                $u = $block.IndexOf($urlNeedle)
                $nl = $block.IndexOf("`n", $u)
                if ($nl -lt 0) { throw "STOP: could not insert URL_HASH in abseil-cpp." }
                $newBlock = $block.Substring(0, $nl) + "`n    " + $want + $block.Substring($nl)
            }
            $text = $text.Substring(0, $i) + $newBlock + $text.Substring($end)
        }
        Write-BuildLog "URL_HASH in abseil-cpp"
    } else {
        if ($hashRx.IsMatch($block)) {
            $lineRx = [regex]'\r?\n[ \t]*URL_HASH SHA256=[0-9A-Fa-f]{64}'
            if ($lineRx.IsMatch($block)) {
                $newBlock = $lineRx.Replace($block, "")
            } else {
                $newBlock = $hashRx.Replace($block, "")
            }
            $text = $text.Substring(0, $i) + $newBlock + $text.Substring($end)
            $end = $text.IndexOf($endName, $i)
            if ($end -lt 0) { throw "STOP: abseil-cpp does not reach FetchContent_MakeAvailable." }
        }
        $fatal = "  message(FATAL_ERROR `"STOP: abseil-cpp would be downloaded without URL_HASH. Not continuing.`")`n"
        $text = $text.Substring(0, $end) + $fatal + $text.Substring($end)
        Write-BuildLog "abseil has no digest: configure does not download it"
    }
    if ($text -ne $original) {
        $utf8h = New-Object System.Text.UTF8Encoding $false
        [System.IO.File]::WriteAllText($Path, $text, $utf8h)
    }
}

function Get-CMakeFileUrl {
    param([string]$Path)
    $full = [System.IO.Path]::GetFullPath($Path)
    $fwd = Convert-FwdPath $full
    if ($fwd -notmatch '^[A-Za-z]:/.+') {
        throw "STOP: the local path is not on a Windows drive: $fwd"
    }
    $bad = ($fwd -match '\s') -or ($fwd.IndexOf(';') -ge 0) -or ($fwd.IndexOf('@') -ge 0) -or ($fwd.IndexOf('"') -ge 0) -or ($fwd.IndexOf('$') -ge 0)
    if ($bad) {
        throw "STOP: the local file path has spaces or a character that CMake 4.4 splits when extracting. Choose a short folder without spaces with -ChangeRoot, for example D:\Terrasmash."
    }
    # CMake 4.4 strips the literal "file://" and then, if the rest does not
    # match ^[a-z]+://, verifies and extracts that path. It does not call
    # file(DOWNLOAD). "file:///Z:/" would leave "/Z:/" and miss the drive.
    return "file://" + $fwd
}

function Save-PinnedArchive {
    param([string]$Url, [string]$Dest, [string]$Sha, [string]$Label)
    # HttpClient on PowerShell 5.1 uses Schannel and the Windows certificate store.
    # No custom certificate callback, so TLS verification stays on.
    $Sha = Assert-ShaPin $Sha $Label
    $dir = Split-Path -Parent $Dest
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    if (Test-Path -LiteralPath $Dest) {
        if (Test-PinnedFile -Path $Dest -Sha $Sha -Size 0) {
            Write-BuildLog ($Label + " reused (hash ok).")
            Write-BuildLog ("sha256 " + (Split-Path -Leaf $Dest) + " " + (Get-Sha256File $Dest))
            return
        }
        Remove-Item -LiteralPath $Dest -Force
        Write-BuildLog ($Label + ": the saved copy does not match the pin. Downloading it again.")
    }
    $partial = $Dest + ".partial"
    Write-BuildLog ("downloading " + $Url)
    Receive-Url -Url $Url -Dest $partial
    if (-not (Test-Path -LiteralPath $partial)) {
        throw "STOP: the download left no file ($Label)."
    }
    if (-not (Test-PinnedFile -Path $partial -Sha $Sha -Size 0)) {
        Remove-Item -LiteralPath $partial -Force
        throw "STOP: $Label does not match the pin. Not continuing. Run the bat again to download it again; if it repeats, check the connection and the antivirus."
    }
    Move-Item -LiteralPath $partial -Destination $Dest -Force
    Write-BuildLog ("sha256 " + (Split-Path -Leaf $Dest) + " " + (Get-Sha256File $Dest))
}

function Assert-AuroraVersionPins {
    param([string]$Melee)
    $p = Join-Path $Melee "extern\aurora\cmake\AuroraDependencyVersions.cmake"
    if (-not (Test-Path -LiteralPath $p)) { throw "STOP: AuroraDependencyVersions.cmake is missing." }
    $t = [System.IO.File]::ReadAllText($p)
    foreach ($row in $script:AuroraLocalFetch) {
        $needle = [string]$row.VersionText
        if (-not $needle) { continue }
        if ($t.IndexOf($needle) -lt 0) {
            throw ("STOP: " + $row.Label + " does not match AuroraDependencyVersions.cmake. Not continuing.")
        }
    }
}

function Update-AuroraFetchUrls {
    param([string]$Melee, [object[]]$Rows, [switch]$Apply)
    $byFile = @{}
    foreach ($row in $Rows) {
        $rel = [string]$row.Rel
        if (-not $byFile.ContainsKey($rel)) { $byFile[$rel] = New-Object System.Collections.Generic.List[object] }
        $byFile[$rel].Add($row)
    }
    foreach ($rel in @($byFile.Keys)) {
        $path = Join-Path $Melee $rel
        if (-not (Test-Path -LiteralPath $path)) { throw "STOP: $path is missing." }
        $text = [System.IO.File]::ReadAllText($path)
        $orig = $text
        $dropFatal = $false
        foreach ($row in $byFile[$rel]) {
            if ($row.Name -eq "abseil-cpp") { $dropFatal = $true }
        }
        if ($Apply -and $dropFatal) {
            $fatalRx = [regex]'[ \t]*message\(FATAL_ERROR "(?:PARADA: abseil-cpp se bajaria sin URL_HASH\. No sigo\.|STOP: abseil-cpp would be downloaded without URL_HASH\. Not continuing\.)"\)\r?\n'
            if ($fatalRx.IsMatch($text)) { $text = $fatalRx.Replace($text, "", 1) }
        }
        foreach ($row in $byFile[$rel]) {
            $name = [string]$row.Name
            $startRx = [regex]("FetchContent_Declare\(\s*" + [regex]::Escape($name) + "(?=[\s\)])")
            $sm = $startRx.Match($text)
            if (-not $sm.Success) { throw "STOP: FetchContent_Declare($name) not found." }
            $endRx = [regex]("FetchContent_MakeAvailable\(\s*" + [regex]::Escape($name) + "\s*\)")
            $em = $endRx.Match($text, $sm.Index)
            if (-not $em.Success) { throw "STOP: $name does not reach FetchContent_MakeAvailable." }
            $block = $text.Substring($sm.Index, $em.Index - $sm.Index)
            $urlRx = [regex]'(?m)^([ \t]*)URL(?!_)[ \t]+(.+?)[ \t]*\r?$'
            $hits = $urlRx.Matches($block)
            if ($hits.Count -ne 1) { throw "STOP: $name does not have exactly one URL." }
            $um = $hits[0]
            $indent = $um.Groups[1].Value
            $shown = $um.Groups[2].Value.Trim().Trim('"')
            $pinUrl = [string]$row.Url
            $allowVar = [bool]$row.AllowVar
            $known = ($shown -eq $pinUrl) -or $shown.StartsWith("file://") -or ($allowVar -and $shown.StartsWith('$'))
            if (-not $known) { throw "STOP: the URL of $name is not the pinned one. Not continuing." }
            $sha = [string]$row.Sha
            $hashRx = [regex]'URL_HASH[ \t]+SHA256=([0-9A-Fa-f]{64})'
            $hm = $hashRx.Match($block)
            if ($hm.Success) {
                $have = $hm.Groups[1].Value.ToLowerInvariant()
                if ($have -ne $sha -and -not $shown.StartsWith("file://")) {
                    throw "STOP: the SHA-256 pin of $name does not match the CMake file. Not continuing."
                }
            }
            if (-not $Apply) { continue }
            $local = [string]$row.LocalUrl
            $newUrl = $indent + 'URL "' + $local + '"'
            $newBlock = $block.Remove($um.Index, $um.Length).Insert($um.Index, $newUrl)
            $hm2 = $hashRx.Match($newBlock)
            if ($hm2.Success) {
                if ($hm2.Groups[1].Value.ToLowerInvariant() -ne $sha) {
                    $newBlock = $hashRx.Replace($newBlock, ("URL_HASH SHA256=" + $sha), 1)
                }
            } else {
                $at = $newBlock.IndexOf($newUrl)
                $nl = $newBlock.IndexOf("`n", $at)
                if ($nl -lt 0) { throw "STOP: could not insert URL_HASH in $name." }
                $newBlock = $newBlock.Substring(0, $nl) + "`n" + $indent + "URL_HASH SHA256=$sha" + $newBlock.Substring($nl)
                Write-BuildLog ("URL_HASH in " + $name)
            }
            $text = $text.Substring(0, $sm.Index) + $newBlock + $text.Substring($em.Index)
            Write-BuildLog ("local file " + $name + " " + $local)
        }
        if ($Apply -and $text -ne $orig) {
            $utf8h = New-Object System.Text.UTF8Encoding $false
            $tmp = $path + ".tmp"
            [System.IO.File]::WriteAllText($tmp, $text, $utf8h)
            Move-Item -LiteralPath $tmp -Destination $path -Force
        }
    }
}

function Test-AuroraArchives {
    param([string]$Root, [string]$FileName, [string]$Sha, [string]$Label, [string]$CacheFile)
    $Sha = $Sha.ToLowerInvariant()
    $checked = 0
    if ($CacheFile) {
        if (-not (Test-Path -LiteralPath $CacheFile)) {
            throw "STOP: the local file of $Label is missing. Not running ninja."
        }
        $have = Get-Sha256File $CacheFile
        if ($have -ne $Sha) {
            throw "STOP: $Label does not match the pin ($FileName). Not running ninja."
        }
        Write-BuildLog ("sha256 " + $FileName + " " + $have)
        $checked++
    }
    if (-not (Test-Path -LiteralPath $Root)) {
        throw "STOP: configure did not leave $FileName ($Label). Not running ninja."
    }
    $hits = @(Get-ChildItem -LiteralPath $Root -Recurse -Filter $FileName -File -ErrorAction SilentlyContinue)
    foreach ($h in $hits) {
        $have = Get-Sha256File $h.FullName
        if ($have -ne $Sha) {
            throw "STOP: $Label does not match the pin ($FileName). Not running ninja."
        }
        Write-BuildLog ("sha256 " + $FileName + " " + $have)
        $checked++
    }
    if ($checked -lt 1) {
        throw "STOP: configure did not leave $FileName ($Label). Not running ninja."
    }
}

try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $arch = [string]$env:PROCESSOR_ARCHITECTURE
    if ($arch -ne "AMD64") {
        if ($arch -eq "x86" -and $env:PROCESSOR_ARCHITEW6432 -eq "AMD64") {
            throw "STOP: this PowerShell window is 32-bit. Open a 64-bit PowerShell and run the bat again."
        }
        throw "STOP: the DLL is only built on Windows x64. This machine is $arch."
    }

    $dataRoot = $null
    if ($script:HaveCommonRoot) {
        try {
            $dataRoot = Get-TerrasmashRoot -Root $Root -ChangeRoot:$ChangeRoot -RepoRoot $RepoRoot -Subdirs @("native", "toolchain", "build") -MinFreeBytes $script:MinFreeBytes
        } catch {
            $msg = [string]$_.Exception.Message
            if ($msg -match 'parameter|Parameter|named argument|positional parameter|Cannot find a matching') {
                $dataRoot = $null
            } else {
                throw
            }
        }
    }
    if (-not $dataRoot) {
        $dataRoot = Get-TerrasmashRootInline -Root $Root -ChangeRoot:$ChangeRoot -RepoRoot $RepoRoot
    }
    $dataRoot = [System.IO.Path]::GetFullPath($dataRoot)
    if (Test-TerrasmashInsideRepo -Path $dataRoot -RepoRoot $RepoRoot) {
        throw "STOP: the data folder must be outside the source code. Choose another one with -ChangeRoot."
    }
    $asciiProblem = Get-TerrasmashRootAsciiProblem $dataRoot
    if ($asciiProblem) {
        throw ("STOP: " + $asciiProblem + ". Run again with -Root <folder> or with -ChangeRoot.")
    }
    # Only the write probe here; the free space is checked once, below, after -Clean/-Rebuild.
    Ensure-TerrasmashWritable -Path $dataRoot -Subdirs @("native", "toolchain", "build") -MinFreeBytes 0
    Save-TerrasmashPointer -Path $dataRoot

    # Taken before anything is built: it describes the sources this run builds from.
    $buildId = Get-TerrasmashNativeFingerprint -RepoRoot $RepoRoot

    $logDir = Join-Path $dataRoot "build\logs"
    if (-not (Test-Path -LiteralPath $logDir)) { New-Item -ItemType Directory -Force -Path $logDir | Out-Null }
    $script:LogPath = Join-Path $logDir "build.log"
    Write-BuildLog "Data folder:"
    Write-BuildLog $dataRoot
    Write-BuildLog ("commit " + $script:MeleeCommit)

    # MinGW's linker splits its own install path at spaces (ld: cannot find <path up to the first space>), so the toolchain
    # and the build must live under a path WITHOUT spaces. The DLL still goes to <data>\native.
    $workRoot = $dataRoot
    if ($dataRoot -match '\s') {
        $workRoot = $null
        if ($env:LOCALAPPDATA) {
            $cand = Join-Path $env:LOCALAPPDATA "Terrasmash\work"
            if ($cand -notmatch '\s') { $workRoot = $cand }
        }
        if (-not $workRoot) {
            try {
                $fso = New-Object -ComObject Scripting.FileSystemObject
                $sp = $fso.GetFolder($dataRoot).ShortPath
                if ($sp -and $sp -notmatch '\s') { $workRoot = $sp }
            } catch { $workRoot = $null }
        }
        if (-not $workRoot) {
            throw "STOP: the compiler cannot work from a folder whose path has spaces ($dataRoot) and no space-free work folder was found. Run again with -ChangeRoot and choose a folder without spaces, for example D:\Terrasmash."
        }
        Ensure-TerrasmashWritable -Path $workRoot -Subdirs @("toolchain", "build") -MinFreeBytes 0
        Write-BuildLog ("The data folder has spaces; the compiler and the build use " + $workRoot)
        Write-Host ("The data folder has spaces; the compiler and the build use " + $workRoot)
    }

    # The bridge checks some tables against the player's own main.dol (Setup extracts it in step 1).
    # Say so now, before -Clean/-Rebuild delete anything that works, and before the downloads and the compile.
    $dolFound = $false
    if (-not [string]::IsNullOrWhiteSpace($env:MELEE_DOL) -and (Test-Path -LiteralPath $env:MELEE_DOL)) { $dolFound = $true }
    foreach ($rel in @("files\main.dol", "files\sys\main.dol")) {
        if (Test-Path -LiteralPath (Join-Path $dataRoot $rel)) { $dolFound = $true }
    }
    if (-not $dolFound) {
        throw ("STOP: main.dol was not found in " + (Join-Path $dataRoot "files") + ". This build checks some tables against the executable of your own disc, so the disc has to be extracted first. Run Setup-Terrasmash.bat (it extracts the disc, then builds), or set MELEE_DOL to the path of main.dol. Nothing was deleted.")
    }

    if ($Clean) {
        Write-BuildLog "Cleaning: the DLL, the native build and the extracted compiler. Downloads, Setup's own files and HSDRaw.dll stay."
        Remove-NativeBuild -WorkRoot $workRoot -DataRoot $dataRoot -Everything
    } elseif ($Rebuild) {
        Write-BuildLog "Rebuild: compiling everything again. The extracted compiler and sources and the downloads are reused; the current DLL stays until the new one is ready."
        Remove-NativeBuild -WorkRoot $workRoot -DataRoot $dataRoot
    }

    # The one free-space check of this run, before the first download. The data folder counts what it holds;
    # the work folder (compiler and build) is on the same drive unless the data path has spaces.
    $dataBytes = Get-TerrasmashOwnBytes $dataRoot
    $workBytes = [int64]0
    if ($workRoot -ne $dataRoot) { $workBytes = Get-TerrasmashOwnBytes $workRoot }
    $sameDrive = [System.IO.Path]::GetPathRoot($workRoot).Equals([System.IO.Path]::GetPathRoot($dataRoot), [System.StringComparison]::OrdinalIgnoreCase)
    $existingOnDataDrive = $dataBytes
    if ($sameDrive) { $existingOnDataDrive += $workBytes }
    Ensure-TerrasmashWritable -Path $dataRoot -Subdirs @("native", "toolchain", "build") -MinFreeBytes $script:MinFreeBytes -ExistingBytes $existingOnDataDrive
    if ($workRoot -ne $dataRoot -and -not $sameDrive) {
        Ensure-TerrasmashWritable -Path $workRoot -Subdirs @("toolchain", "build") -MinFreeBytes $script:NativeMinFreeBytes -ExistingBytes $workBytes
    }

    $letter = Mount-DataDrive -Target $workRoot
    if ($letter) {
        $script:SubstLetter = $letter
        $useRoot = $letter + ":"
        Write-BuildLog ("working drive " + $useRoot)
    } else {
        $useRoot = $workRoot
        Write-BuildLog "WARNING: could not assign a drive letter. Continuing with the real path. If the compiler fails because of the path, choose a short folder with -ChangeRoot, for example D:\Terrasmash."
    }

    $tc = Join-Path $useRoot "toolchain"
    $build = Join-Path $useRoot "build"
    $dl = Join-Path $tc "downloads"
    if (-not (Test-Path -LiteralPath $dl)) { New-Item -ItemType Directory -Force -Path $dl | Out-Null }

    $winZip = Join-Path $dl "winlibs.zip"
    Save-GoodZip -Url $script:WinLibsUrl -Dest $winZip -Sha $script:WinLibsSha256 -Size ([int64]$script:WinLibsBytes) -ReuseLog "WinLibs zip reused (hash ok)." -BadPinMessage "the toolchain does not match the pin; not continuing."
    $winRoot = Join-Path $tc "winlibs"
    Ensure-Extracted -Zip $winZip -Dest $winRoot -Id (Assert-ShaPin $script:WinLibsSha256 "WinLibs") -Label "WinLibs"
    $gcc = Find-GccExe $winRoot
    if (-not $gcc -or -not (Test-Path -LiteralPath $gcc)) {
        throw "STOP: gcc not found. Antivirus may have quarantined the compiler. Restore the file and exclude the data folder, or run Build-MeleeCore.bat -Clean to extract the compiler again. Not retrying."
    }
    $bin = Split-Path -Parent $gcc
    $gxx = Join-Path $bin "g++.exe"
    $objcopy = Join-Path $bin "objcopy.exe"
    $objdump = Join-Path $bin "objdump.exe"
    $nm = Join-Path $bin "nm.exe"
    $ar = Join-Path $bin "ar.exe"
    $windres = Join-Path $bin "windres.exe"
    $cmake = Join-Path $bin "cmake.exe"
    $ninja = Join-Path $bin "ninja.exe"
    foreach ($pair in @(
        @("g++.exe", $gxx), @("objcopy.exe", $objcopy), @("objdump.exe", $objdump),
        @("nm.exe", $nm), @("ar.exe", $ar), @("windres.exe", $windres)
    )) {
        if (-not (Test-Path -LiteralPath $pair[1])) { throw "STOP: $($pair[0]) is missing next to gcc. Restore the file (antivirus?) or run Build-MeleeCore.bat -Clean to extract the compiler again." }
    }
    if (-not (Test-Path -LiteralPath $cmake)) { $cmake = Find-ToolExe $winRoot "cmake.exe" }
    if (-not (Test-Path -LiteralPath $ninja)) { $ninja = Find-ToolExe $winRoot "ninja.exe" }
    if (-not $cmake -or -not (Test-Path -LiteralPath $cmake)) { throw "STOP: the toolchain does not include cmake. Run Build-MeleeCore.bat -Clean to extract the compiler again." }
    if (-not $ninja -or -not (Test-Path -LiteralPath $ninja)) { throw "STOP: the toolchain does not include ninja. Run Build-MeleeCore.bat -Clean to extract the compiler again." }

    $ver = Invoke-Native -File $gcc -ArgList @("-v") -AllowFail
    $verText = $ver.Stdout + "`n" + $ver.Stderr
    if ($verText -notmatch 'gcc version (\d+)\.') { throw "STOP: the compiler is not GCC." }
    if ([int]$Matches[1] -lt 12) { throw "STOP: GCC 12 or newer is required." }
    if ($verText -notmatch 'Thread model: posix') {
        throw "STOP: the compiler is not POSIX-threads GCC. gcc -v must say Thread model: posix."
    }
    $gccLine = ""
    foreach ($line in ($verText -split '\r?\n')) {
        if ($line -match 'gcc version') { $gccLine = $line.Trim(); break }
    }
    Write-BuildLog $gccLine
    $cmakeVer = Invoke-Native -File $cmake -ArgList @("--version") -AllowFail
    $cmakeText = $cmakeVer.Stdout + "`n" + $cmakeVer.Stderr
    if ($cmakeText -notmatch 'cmake version (\d+)\.(\d+)') { throw "STOP: could not read the cmake version." }
    $cmaj = [int]$Matches[1]
    $cmin = [int]$Matches[2]
    if ($cmaj -lt 3 -or ($cmaj -eq 3 -and $cmin -lt 25)) { throw "STOP: CMake 3.25 or newer is required." }

    $pyDir = Join-Path $tc "python"
    $sysPy = Find-SystemPython
    if ($sysPy) {
        $pythonExe = $sysPy.Exe
        Write-BuildLog ("System Python " + $sysPy.Version + " " + $pythonExe)
    } else {
        Write-BuildLog "No 64-bit Python 3.8 or newer on PATH. Downloading the embeddable one."
        $pyZip = Join-Path $dl "python-embed.zip"
        $pySha = [string]$script:PythonEmbedSha256
        Save-GoodZip -Url $script:PythonEmbedUrl -Dest $pyZip -Sha $pySha -Size 0 -ReuseLog "Python embed zip reused." -BadPinMessage "the Python zip does not match the pin; not continuing."
        $pythonExe = Join-Path $pyDir "python.exe"
        Ensure-Extracted -Zip $pyZip -Dest $pyDir -Id (Assert-ShaPin $pySha "Python") -Label "Python"
        $pyVer = Test-PythonExe $pythonExe
        if (-not $pyVer) { throw "STOP: the embedded Python does not start or is not 64-bit." }
        if ($pyVer -ne $script:PythonEmbedVersion) {
            throw "STOP: the embedded Python is not $($script:PythonEmbedVersion) (it is $pyVer)."
        }
        Copy-Item -LiteralPath $pythonExe -Destination (Join-Path $pyDir "python3.exe") -Force
        $cmdText = "@echo off`r`n`"%~dp0python.exe`" %*`r`n"
        $utf8 = New-Object System.Text.UTF8Encoding $false
        [System.IO.File]::WriteAllText((Join-Path $pyDir "python3.cmd"), $cmdText, $utf8)
        Write-BuildLog ("Python embeddable " + $pyVer)
    }

    $meleeZip = Join-Path $dl "melee-pc.zip"
    $meleeSha = [string]$script:MeleeZipSha256
    $wantTop = "melee-pc-" + $script:MeleeCommit
    Save-GoodZip -Url $script:MeleeZipUrl -Dest $meleeZip -Sha $meleeSha -Size 0 -ReuseLog "melee-pc zip reused." -BadPinMessage "the file is not the pinned commit."
    $tops = @(Get-ZipTopNames $meleeZip)
    if ($tops.Count -ne 1 -or $tops[0] -ne $wantTop) {
        Remove-Item -LiteralPath $meleeZip -Force
        if ($meleeSha) { throw "STOP: the file is not the pinned commit." }
        Write-BuildLog "The melee-pc zip does not have the pinned commit. Downloading it again."
        Save-GoodZip -Url $script:MeleeZipUrl -Dest $meleeZip -Sha $meleeSha -Size 0 -ReuseLog "melee-pc zip reused." -BadPinMessage "the file is not the pinned commit."
        $tops = @(Get-ZipTopNames $meleeZip)
        if ($tops.Count -ne 1 -or $tops[0] -ne $wantTop) {
            Remove-Item -LiteralPath $meleeZip -Force
            throw "STOP: the file is not the pinned commit."
        }
    }
    $melee = Join-Path $build "melee-pc"
    $pinOk = Join-Path $melee ".pin-ok"
    $haveTree = $false
    if (Test-Path -LiteralPath $pinOk) {
        $pinText = ([System.IO.File]::ReadAllText($pinOk)).Trim()
        if ($pinText -eq $script:MeleeCommit -and (Test-Path -LiteralPath (Join-Path $melee "CMakeLists.txt"))) {
            $haveTree = $true
            Write-BuildLog "melee-pc tree reused"
        }
    }
    if (-not $haveTree) {
        Write-BuildLog "extracting melee-pc"
        $unpack = Join-Path $build "melee-unpack"
        Expand-ZipTo -Zip $meleeZip -Dest $unpack
        $inner = Join-Path $unpack $wantTop
        if (-not (Test-Path -LiteralPath $inner)) {
            throw "STOP: the file is not the pinned commit."
        }
        if (Test-Path -LiteralPath $melee) { Remove-Item -LiteralPath $melee -Recurse -Force }
        Move-Item -LiteralPath $inner -Destination $melee
        if (Test-Path -LiteralPath $unpack) { Remove-Item -LiteralPath $unpack -Recurse -Force }
    }
    $cmakeLists = Join-Path $melee "CMakeLists.txt"
    $lines = @()
    if (Test-Path -LiteralPath $cmakeLists) { $lines = [System.IO.File]::ReadAllLines($cmakeLists) }
    $upstreamTc = Join-Path $melee "cmake\x86_64-w64-mingw32.cmake"
    $tcText = ""
    if (Test-Path -LiteralPath $upstreamTc) { $tcText = [System.IO.File]::ReadAllText($upstreamTc) }
    $fingerOk = ($lines.Count -ge 1 -and $lines[0].Trim() -eq "cmake_minimum_required(VERSION 3.25)" -and $tcText.IndexOf("set(CMAKE_FIND_ROOT_PATH /usr/x86_64-w64-mingw32)") -ge 0)
    if (-not $fingerOk) {
        if (Test-Path -LiteralPath $melee) { Remove-Item -LiteralPath $melee -Recurse -Force }
        if (Test-Path -LiteralPath $meleeZip) { Remove-Item -LiteralPath $meleeZip -Force }
        throw "STOP: the file is not the pinned commit."
    }
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($pinOk, $script:MeleeCommit + "`n", $utf8)

    $mtbPath = Join-Path $RepoRoot "native\src\mtb.h"
    $mtbText = [System.IO.File]::ReadAllText($mtbPath)
    if ($mtbText -notmatch '(?m)^#define MTB_VERSION_MINOR 50u\s*$') {
        throw "STOP: native\src\mtb.h does not define MTB_VERSION_MINOR 50u."
    }

    $dawnSha = Assert-ShaPin $script:AuroraDawnSha256 "Dawn"
    $sdlSha = Assert-ShaPin $script:AuroraSdl3Sha256 "SDL3"
    $nodSha = Assert-ShaPin $script:AuroraNodSha256 "nod"
    $abseilSha = ""
    if ($script:AbseilSha256) { $abseilSha = $script:AbseilSha256.Trim().ToLowerInvariant() }
    if ($abseilSha -and ($abseilSha -notmatch '^[0-9a-f]{64}$')) {
        throw "STOP: the SHA-256 pin of abseil-cpp is not 64 hex digits. Not continuing."
    }
    Assert-AuroraVersionPins -Melee $melee
    $extraFp = ""
    foreach ($src in $script:AuroraLocalFetch) {
        $s = ""
        if ($src.Sha) { $s = ([string]$src.Sha).Trim().ToLowerInvariant() }
        $extraFp += [string]$src.Name + "=" + $s + ";"
    }
    $driveId = "none"
    if ($script:SubstLetter) { $driveId = $script:SubstLetter }
    $statePath = Join-Path $tc "pins.state"
    $prev = Read-PinsState $statePath
    $buildWin = Join-Path $melee "build-win"
    $pinChanged = $false
    if ($prev.commit -ne $script:MeleeCommit) { $pinChanged = $true }
    if ($prev.winlibs -ne $script:WinLibsSha256) { $pinChanged = $true }
    if ($prev.minor -ne ([string]$script:MtbMinor)) { $pinChanged = $true }
    if ($prev.drive -ne $driveId) { $pinChanged = $true }
    if ($prev.dawn -ne $dawnSha) { $pinChanged = $true }
    if ($prev.sdl3 -ne $sdlSha) { $pinChanged = $true }
    if ($prev.nod -ne $nodSha) { $pinChanged = $true }
    if ($prev.abseil -ne $abseilSha) { $pinChanged = $true }
    if ($prev.extra -ne $extraFp) { $pinChanged = $true }
    if ($pinChanged -and (Test-Path -LiteralPath $buildWin)) {
        Write-BuildLog "The pin or the drive letter changed. Reconfiguring."
        Remove-Item -LiteralPath $buildWin -Recurse -Force
    }
    $stateBody = "commit=$($script:MeleeCommit)`r`nwinlibs=$($script:WinLibsSha256)`r`nminor=$($script:MtbMinor)`r`ndrive=$driveId`r`ndawn=$dawnSha`r`nsdl3=$sdlSha`r`nnod=$nodSha`r`nabseil=$abseilSha`r`nextra=$extraFp`r`n"
    [System.IO.File]::WriteAllText($statePath, $stateBody, $utf8)

    $pyDirOnPath = Split-Path -Parent $pythonExe
    # The pinned compiler first: the folder of the player's Python may hold another gcc or its libraries.
    $env:PATH = $bin + ";" + $pyDirOnPath + ";" + $env:PATH
    $env:PYTHONUTF8 = "1"
    # CMake reads these from the environment. Forward slashes only.
    $env:TERRASMASH_CC = Convert-FwdPath $gcc
    $env:TERRASMASH_CXX = Convert-FwdPath $gxx
    $env:TERRASMASH_WINDRES = Convert-FwdPath $windres

    $toolFile = Join-Path $build "melee-windows-native.cmake"
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "melee-windows-native.cmake") -Destination $toolFile -Force
    $prepared = New-Object System.Collections.Generic.List[object]
    $localUrlOf = @{}
    $cacheOf = @{}
    foreach ($src in $script:AuroraLocalFetch) {
        $sha = ""
        if ($src.Sha) { $sha = ([string]$src.Sha).Trim().ToLowerInvariant() }
        if (-not $sha) { continue }
        if ($sha -notmatch '^[0-9a-f]{64}$') {
            throw ("STOP: the SHA-256 pin of " + $src.Label + " is not 64 hex digits. Not continuing.")
        }
        $url = [string]$src.Url
        $slash = $url.LastIndexOf("/")
        if ($slash -lt 0 -or $slash -ge ($url.Length - 1)) {
            throw ("STOP: the URL of " + $src.Label + " has no file name.")
        }
        $leaf = $url.Substring($slash + 1)
        $dest = Join-Path $dl ("aurora\" + [string]$src.Name + "\" + $leaf)
        $local = Get-CMakeFileUrl $dest
        $item = [pscustomobject]@{
            Name = [string]$src.Name
            Rel = [string]$src.Rel
            Url = $url
            Sha = $sha
            Label = [string]$src.Label
            AllowVar = [bool]$src.AllowVar
            Dest = $dest
            Leaf = $leaf
            LocalUrl = $local
        }
        $prepared.Add($item)
        $localUrlOf[$item.Name] = $local
        $cacheOf[$item.Name] = $dest
    }
    Update-AuroraFetchUrls -Melee $melee -Rows @($prepared.ToArray()) 
    foreach ($item in $prepared) {
        Save-PinnedArchive -Url $item.Url -Dest $item.Dest -Sha $item.Sha -Label $item.Label
    }
    Set-FetchUrlHash (Join-Path $melee "extern\aurora\cmake\AuroraDawnProvider.cmake") "dawn_prebuilt" $dawnSha
    Set-FetchUrlHash (Join-Path $melee "extern\aurora\cmake\AuroraSDL3Provider.cmake") "sdl3_prebuilt" $sdlSha
    Set-FetchUrlHash (Join-Path $melee "extern\aurora\cmake\AuroraNodProvider.cmake") "nod_prebuilt" $nodSha
    if (-not $abseilSha) {
        Set-AbseilFetchGuard (Join-Path $melee "extern\aurora\extern\CMakeLists.txt") $abseilSha
    }
    Update-AuroraFetchUrls -Melee $melee -Rows @($prepared.ToArray()) -Apply
    Write-BuildLog ("prebuilt Dawn " + $script:AuroraDawnUrl)
    Write-BuildLog ("prebuilt SDL3 " + $script:AuroraSdl3Url)
    Write-BuildLog ("prebuilt nod " + $script:AuroraNodUrl)

    $ninjaFile = Join-Path $buildWin "build.ninja"
    if (-not (Test-ConfigureDone $buildWin)) {
        if (Test-Path -LiteralPath $ninjaFile) { Write-BuildLog "The CMake configure of an earlier run was not confirmed complete. Configuring again." }
        Write-BuildLog "=== cmake"
        $cmakeArgs = @(
            "-S", (Convert-FwdPath $melee),
            "-B", (Convert-FwdPath $buildWin),
            "-G", "Ninja",
            "-DCMAKE_BUILD_TYPE=Release",
            ("-DCMAKE_TOOLCHAIN_FILE=" + (Convert-FwdPath $toolFile)),
            ("-DCMAKE_MAKE_PROGRAM=" + (Convert-FwdPath $ninja)),
            "-DCMAKE_EXPORT_COMPILE_COMMANDS=ON",
            ("-DPython3_EXECUTABLE=" + (Convert-FwdPath $pythonExe)),
            ("-DAURORA_DAWN_PACKAGE_URL=" + $localUrlOf["dawn_prebuilt"]),
            ("-DAURORA_SDL3_PACKAGE_URL=" + $localUrlOf["sdl3_prebuilt"]),
            ("-DAURORA_NOD_PACKAGE_URL=" + $localUrlOf["nod_prebuilt"])
        )
        $cmakeRun = Invoke-Stream -File $cmake -ArgList $cmakeArgs -WorkDir $melee
        $cmakeBlob = $cmakeRun.Stdout + "`n" + $cmakeRun.Stderr
        if ($cmakeRun.ExitCode -ne 0) {
            if (Test-Path -LiteralPath $buildWin) { Remove-Item -LiteralPath $buildWin -Recurse -Force }
            if ($cmakeBlob -match 'requires GCC') {
                throw "STOP: CMake says GCC is required (requires GCC). This compiler does not work for this code."
            }
            throw "STOP: cmake failed.`n$(Get-TextTail $cmakeBlob 40)"
        }
        [System.IO.File]::WriteAllText((Join-Path $buildWin ".terrasmash-configured"), $script:MeleeCommit + "`n", $utf8)
    } else {
        Write-BuildLog "cmake reused (the configure of an earlier run finished)"
    }

    Test-AuroraArchives -Root $buildWin -FileName "dawn-windows-amd64.tar.gz" -Sha $dawnSha -Label "Dawn" -CacheFile $cacheOf["dawn_prebuilt"]
    Test-AuroraArchives -Root $buildWin -FileName "SDL3-windows-amd64.tar.gz" -Sha $sdlSha -Label "SDL3" -CacheFile $cacheOf["sdl3_prebuilt"]
    Test-AuroraArchives -Root $buildWin -FileName "libnod-windows-x86_64.tar.gz" -Sha $nodSha -Label "nod" -CacheFile $cacheOf["nod_prebuilt"]

    Write-BuildLog "=== ninja melee_game aurora_mtx"
    $ninjaRun = Invoke-Stream -File $ninja -ArgList @("-C", (Convert-FwdPath $buildWin), "melee_game", "aurora_mtx") -WorkDir $melee
    if ($ninjaRun.ExitCode -ne 0) {
        $blob = $ninjaRun.Stdout + "`n" + $ninjaRun.Stderr
        $hint = ""
        if ($blob -match 'Access is denied|Acceso denegado|being used by another process') {
            $hint = " Antivirus may have the compiler open. Exclude the data folder and run the bat again."
        }
        throw "STOP: ninja failed.$hint`n$(Get-TextTail $blob 40)"
    }
    $gameLib = Join-Path $buildWin "libmelee_game.a"
    $mtxLib = Join-Path $buildWin "extern\aurora\libaurora_mtx.a"
    if (-not (Test-Path -LiteralPath $gameLib)) { throw "STOP: ninja did not produce libmelee_game.a" }
    if (-not (Test-Path -LiteralPath $mtxLib)) {
        $foundMtx = @(Get-ChildItem -LiteralPath $buildWin -Recurse -Filter libaurora_mtx.a -File -ErrorAction SilentlyContinue) | Select-Object -First 1
        if (-not $foundMtx) { throw "STOP: ninja did not produce libaurora_mtx.a" }
        $mtxDir = Split-Path -Parent $mtxLib
        if (-not (Test-Path -LiteralPath $mtxDir)) { New-Item -ItemType Directory -Force -Path $mtxDir | Out-Null }
        Copy-Item -LiteralPath $foundMtx.FullName -Destination $mtxLib -Force
        Write-BuildLog "libaurora_mtx.a copied to extern\aurora"
    }

    $bridge = Join-Path $build "bridge-src"
    Copy-BridgeSource -Repo $RepoRoot -Dest $bridge
    $bdir = Join-Path $build "b"
    Write-BuildLog "=== bridge"
    # The extracted disc lives in the DATA folder, which is not the work folder when the data path has spaces.
    if ([string]::IsNullOrWhiteSpace($env:MELEE_DOL)) {
        foreach ($rel in @("files\main.dol", "files\sys\main.dol")) {
            $cand = Join-Path $dataRoot $rel
            if (Test-Path -LiteralPath $cand) { $env:MELEE_DOL = $cand; break }
        }
    }
    $bridgeOut = Invoke-MeleeBridge -MeleeRoot $melee -Bridge $bridge -BuildDir $bdir -Python $pythonExe -Cc $gcc -Cxx $gxx -Objcopy $objcopy -Objdump $objdump -Nm $nm -Ar $ar -ExportsPath (Join-Path $bridge "EXPORTS_v250.txt") -GccVersion $gccLine
    # PowerShell returns every uncaptured value of the function; keep only the result object (the one with StagedDll)
    $result = @($bridgeOut) | Where-Object { $_ -ne $null -and $_.PSObject.Properties['StagedDll'] } | Select-Object -Last 1
    if ($null -eq $result -or -not $result.StagedDll -or -not (Test-Path -LiteralPath $result.StagedDll)) {
        throw "STOP: the bridge did not return the compiled DLL."
    }

    $nativeDir = Join-Path $dataRoot "native"
    $finalDll = Join-Path $nativeDir "melee_core.dll"
    $tmpDll = $finalDll + ".tmp"
    $bak = Join-Path $nativeDir "melee_core.dll.bak"
    Copy-Item -LiteralPath $result.StagedDll -Destination $tmpDll -Force
    $hadOld = $false
    try {
        if (Test-Path -LiteralPath $finalDll) {
            if (Test-Path -LiteralPath $bak) { Remove-Item -LiteralPath $bak -Force }
            Move-Item -LiteralPath $finalDll -Destination $bak
            $hadOld = $true
        }
        Move-Item -LiteralPath $tmpDll -Destination $finalDll
    } catch {
        $restoreNote = ""
        if ($hadOld -and (Test-Path -LiteralPath $bak)) {
            if (Test-Path -LiteralPath $finalDll) {
                try { Remove-Item -LiteralPath $finalDll -Force } catch { }
            }
            try {
                Move-Item -LiteralPath $bak -Destination $finalDll
            } catch {
                $restoreNote = " The previous copy is still at " + $bak + "."
            }
        }
        throw ("STOP: could not write melee_core.dll. Close the game and run the bat again." + $restoreNote)
    }
    $shaLine = $result.Sha256 + "  melee_core.dll`n"
    [System.IO.File]::WriteAllText((Join-Path $nativeDir "melee_core.sha256"), $shaLine, $utf8)
    # Setup compares this with the fingerprint of the checkout it runs from and rebuilds when they differ.
    [System.IO.File]::WriteAllText((Join-Path $nativeDir "melee_core.build-id"), $buildId + "`n", $utf8)
    $short = "BUILD OK`r`n" +
        "commit " + $script:MeleeCommit + "`r`n" +
        "gcc: " + $gccLine + "`r`n" +
        "image base " + $result.ImageBase + "`r`n" +
        "exports " + $result.ExportCount + "`r`n" +
        "bytes " + $result.Bytes + "`r`n" +
        "sha256 " + $result.Sha256 + "`r`n" +
        "To uninstall, delete toolchain, build and native\melee_core.dll (plus melee_core.dll.bak, melee_core.sha256, melee_core.build-id and melee_core.build.log) inside the data folder. Do not delete files. Do not uninstall WSL. There is no entry in Add or remove programs.`r`n"
    [System.IO.File]::WriteAllText((Join-Path $nativeDir "melee_core.build.log"), $short, $utf8)
    Write-BuildLog "BUILD OK"
    Write-BuildLog ("DLL " + $finalDll)
    Write-BuildLog ("sha256 " + $result.Sha256)
    $script:ExitCode = 0
} catch {
    $m = [string]$_.Exception.Message
    if (-not $m) { $m = [string]$_ }
    if ($m -notmatch 'STOP:') { $m = "STOP: " + $m }
    # The advice about the folder only when the folder is one that tools can stumble on (long, spaces, symbols).
    $oddPath = $dataRoot -and ($dataRoot.Length -gt 60 -or $dataRoot -match '[^A-Za-z0-9:\\_.\-]')
    if (-not $script:SubstLetter -and $oddPath -and $m -notmatch 'short folder') {
        $m = $m + "`nIf the path is long or has unusual characters, choose a short folder with -ChangeRoot, for example D:\Terrasmash."
    }
    Write-Host $m
    if ($script:LogPath) {
        $utf8e = New-Object System.Text.UTF8Encoding $false
        $stack = ""
        try { $stack = [string]$_.ScriptStackTrace } catch { $stack = "" }
        [System.IO.File]::AppendAllText($script:LogPath, $m + "`r`n" + $stack + "`r`n", $utf8e)
    }
    $script:ExitCode = 1
} finally {
    if ($script:SubstLetter) {
        try { Dismount-DataDrive -Letter $script:SubstLetter } catch { }
        $script:SubstLetter = $null
    }
}

exit $script:ExitCode
