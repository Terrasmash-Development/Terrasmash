#requires -Version 5.1
# SPDX-License-Identifier: GPL-3.0-or-later
# Offline checks for the HSDRaw download helpers in Setup-Terrasmash.ps1.
# Builds its own zip (the three names Setup keeps, HSDRawViewer.exe, a '..\evil.dll' entry,
# and a rooted entry). No network: before Install-HsdRawToolchain is called, Receive-HsdRaw and
# Get-HsdRawExpectedSha256 are replaced by fakes that serve that zip.

$ErrorActionPreference = 'Stop'

$setup = Join-Path $PSScriptRoot '..\Setup-Terrasmash.ps1'
. $setup

$savedEnv = $env:TERRASMASH_HSDRAW
Remove-Item Env:TERRASMASH_HSDRAW -ErrorAction SilentlyContinue
$work = $null
$code = 1

function Add-Le16 {
    param($Buf, [int]$Value)
    [void]$Buf.Add([byte]($Value -band 255))
    [void]$Buf.Add([byte](($Value -shr 8) -band 255))
}

function Add-Le32 {
    param($Buf, [uint32]$Value)
    $v = [uint32]$Value
    [void]$Buf.Add([byte]($v -band 255))
    [void]$Buf.Add([byte](($v -shr 8) -band 255))
    [void]$Buf.Add([byte](($v -shr 16) -band 255))
    [void]$Buf.Add([byte](($v -shr 24) -band 255))
}

function Get-TestCrc32 {
    param([byte[]]$Data)
    $crc = [uint32]::MaxValue
    foreach ($b in $Data) {
        $crc = [uint32]($crc -bxor [uint32]$b)
        for ($i = 0; $i -lt 8; $i++) {
            if ([int]($crc -band [uint32]1) -ne 0) {
                $crc = [uint32]((($crc -shr 1) -bxor [uint32]3988292384))
            } else {
                $crc = [uint32]($crc -shr 1)
            }
        }
    }
    return [uint32]($crc -bxor [uint32]::MaxValue)
}

function New-StoredZipFile {
    # Stored (method 0) zip. Entry names are the raw bytes, so '..\evil.dll' is really in the file
    # and not rewritten by ZipArchive.CreateEntry.
    param([string]$Path, $Items)
    $utf8 = New-Object System.Text.UTF8Encoding $false
    $local = New-Object 'System.Collections.Generic.List[byte]'
    $central = New-Object 'System.Collections.Generic.List[byte]'
    $count = 0
    foreach ($item in $Items) {
        $nameBytes = $utf8.GetBytes([string]$item.Name)
        $data = $utf8.GetBytes([string]$item.Text)
        $crc = Get-TestCrc32 $data
        $offset = [uint32]$local.Count
        Add-Le32 $local ([uint32]0x04034b50)
        Add-Le16 $local 20
        Add-Le16 $local 0
        Add-Le16 $local 0
        Add-Le16 $local 0
        Add-Le16 $local 0
        Add-Le32 $local $crc
        Add-Le32 $local ([uint32]$data.Length)
        Add-Le32 $local ([uint32]$data.Length)
        Add-Le16 $local $nameBytes.Length
        Add-Le16 $local 0
        foreach ($nb in $nameBytes) { [void]$local.Add($nb) }
        foreach ($db in $data) { [void]$local.Add($db) }

        Add-Le32 $central ([uint32]0x02014b50)
        Add-Le16 $central 20
        Add-Le16 $central 20
        Add-Le16 $central 0
        Add-Le16 $central 0
        Add-Le16 $central 0
        Add-Le16 $central 0
        Add-Le32 $central $crc
        Add-Le32 $central ([uint32]$data.Length)
        Add-Le32 $central ([uint32]$data.Length)
        Add-Le16 $central $nameBytes.Length
        Add-Le16 $central 0
        Add-Le16 $central 0
        Add-Le16 $central 0
        Add-Le16 $central 0
        Add-Le32 $central ([uint32]0)
        Add-Le32 $central $offset
        foreach ($nb in $nameBytes) { [void]$central.Add($nb) }
        $count++
    }
    $out = New-Object 'System.Collections.Generic.List[byte]'
    foreach ($b in $local) { [void]$out.Add($b) }
    foreach ($b in $central) { [void]$out.Add($b) }
    Add-Le32 $out ([uint32]0x06054b50)
    Add-Le16 $out 0
    Add-Le16 $out 0
    Add-Le16 $out $count
    Add-Le16 $out $count
    Add-Le32 $out ([uint32]$central.Count)
    Add-Le32 $out ([uint32]$local.Count)
    Add-Le16 $out 0
    [System.IO.File]::WriteAllBytes($Path, $out.ToArray())
}

function Assert-NoNamedFile {
    param([string]$Root, [string]$Filter)
    $hits = @(Get-ChildItem -LiteralPath $Root -Recurse -Filter $Filter -File -Force -ErrorAction SilentlyContinue)
    if ($hits.Count -gt 0) { throw ("{0} was written at {1}" -f $Filter, $hits[0].FullName) }
}

function Assert-NoMarker {
    param([string]$Root, [string]$Marker)
    $utf8 = New-Object System.Text.UTF8Encoding $false
    $files = @(Get-ChildItem -LiteralPath $Root -Recurse -File -Force -ErrorAction SilentlyContinue)
    foreach ($file in $files) {
        # The fixture zip stores those bytes on purpose. Only files written beside it count.
        if ($file.Extension -eq '.zip') { continue }
        $text = [System.IO.File]::ReadAllText($file.FullName, $utf8)
        if ($text.Contains($Marker)) { throw ("{0} landed in {1}" -f $Marker, $file.FullName) }
    }
}

try {
    if ($script:HsdRawZipUrl -ne 'https://github.com/Ploaj/HSDLib/releases/download/LatestCommit/HSDRAW.zip') {
        throw 'HSDRaw zip URL changed'
    }
    if ($script:HsdRawApiUrl -ne 'https://api.github.com/repos/Ploaj/HSDLib/releases/tags/LatestCommit') {
        throw 'HSDRaw API URL changed'
    }
    if ($script:HsdRawTestedSha256 -ne '66926e1b6b578aa1bc0481707f939e0ca49dcc661355cd0efcd22a2daff9e6b9') {
        throw 'tested HSDRaw sha256 changed'
    }
    if ($script:HsdRawNewerWarning -ne 'newer HSDLib build than the one tested') {
        throw 'newer-build warning text changed'
    }
    if ($NoDownload) { throw '-NoDownload defaulted to on' }

    # Little-endian store of a value with the high bit set (the CRC self-check constant).
    $le = New-Object 'System.Collections.Generic.List[byte]'
    Add-Le32 $le ([uint32]3421780262)
    if ($le[0] -ne 0x26 -or $le[1] -ne 0x39 -or $le[2] -ne 0xF4 -or $le[3] -ne 0xCB) {
        throw 'Add-Le32 did not write 0xCBF43926 little-endian'
    }
    $crcCheck = Get-TestCrc32 ([System.Text.Encoding]::ASCII.GetBytes('123456789'))
    if ($crcCheck -ne ([uint32]3421780262)) { throw ("CRC32 self-check got {0}" -f $crcCheck) }

    foreach ($pair in @(
        @{ N = '..\evil.dll'; R = $true },
        @{ N = '../evil.dll'; R = $true },
        @{ N = 'Scripts/../../evil.dll'; R = $true },
        @{ N = '\evil.dll'; R = $true },
        @{ N = '/evil.dll'; R = $true },
        @{ N = 'C:\evil.dll'; R = $true },
        @{ N = 'C:/evil.dll'; R = $true },
        @{ N = '\\server\evil.dll'; R = $true },
        @{ N = 'HSDRaw.dll'; R = $false },
        @{ N = 'Scripts/command_fighter.yml'; R = $false },
        @{ N = 'Scripts\command_controls.yml'; R = $false },
        @{ N = 'HSDRawViewer.exe'; R = $false }
    )) {
        $got = Test-HsdZipEntryRejected $pair.N
        if ($got -ne $pair.R) { throw ("entry [{0}] rejected={1}, expected {2}" -f $pair.N, $got, $pair.R) }
    }

    $work = Join-Path ([System.IO.Path]::GetTempPath()) ('terrasmash-hsdraw-test-' + [guid]::NewGuid().ToString('n'))
    [System.IO.Directory]::CreateDirectory($work) | Out-Null
    $data = Join-Path $work 'data'
    [System.IO.Directory]::CreateDirectory($data) | Out-Null

    $zipPath = Join-Path $work 'fixture.zip'
    New-StoredZipFile $zipPath @(
        @{ Name = 'HSDRaw.dll'; Text = 'DLL-OK' },
        @{ Name = 'Scripts/command_fighter.yml'; Text = 'fighter-ok' },
        @{ Name = 'Scripts/command_controls.yml'; Text = 'controls-ok' },
        @{ Name = 'HSDRawViewer.exe'; Text = 'EXE-NO' },
        @{ Name = '..\evil.dll'; Text = 'EVIL-BYTES-SHOULD-NOT-LAND' },
        @{ Name = '/rooted/evil.dll'; Text = 'ROOTED-NO' }
    )
    $magic = [System.IO.File]::ReadAllBytes($zipPath)
    if ($magic.Length -lt 4 -or $magic[0] -ne 0x50 -or $magic[1] -ne 0x4B -or $magic[2] -ne 3 -or $magic[3] -ne 4) {
        throw 'fixture zip is missing the local header magic'
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $opened = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $names = @($opened.Entries | ForEach-Object { [string]$_.FullName })
    } finally { $opened.Dispose() }
    $dotDot = @($names | Where-Object { $_.Contains('..') })
    if ($dotDot.Count -lt 1) { throw ("fixture lost the .. entry. Names: {0}" -f ($names -join ' | ')) }
    $rejected = @($names | Where-Object { Test-HsdZipEntryRejected $_ })
    if ($rejected.Count -lt 1) { throw ("no zip entry was rejected. Names: {0}" -f ($names -join ' | ')) }
    if (@($names | Where-Object { $_ -eq 'HSDRawViewer.exe' }).Count -lt 1) { throw 'fixture is missing HSDRawViewer.exe' }

    Expand-HsdRawRelease -ZipPath $zipPath -DataRoot $data
    $utf8 = New-Object System.Text.UTF8Encoding $false
    $dllFinal = Join-Path $data 'toolchain\HSDRaw.dll'
    $dllPartial = $dllFinal + '.partial'
    $fighter = Join-Path $data 'toolchain\HSDRawViewer\Scripts\command_fighter.yml'
    $controls = Join-Path $data 'toolchain\HSDRawViewer\Scripts\command_controls.yml'
    # Expand leaves the dll as .partial; only Install renames it, so a cut run does not look "found".
    if (Test-Path -LiteralPath $dllFinal) { throw 'Expand wrote HSDRaw.dll under its final name, not as .partial' }
    if (-not (Test-Path -LiteralPath $dllPartial)) { throw 'HSDRaw.dll was not extracted' }
    if ([System.IO.File]::ReadAllText($dllPartial, $utf8) -ne 'DLL-OK') { throw 'extracted dll bytes are wrong' }
    if ([System.IO.File]::ReadAllText($fighter, $utf8) -ne 'fighter-ok') { throw 'command_fighter.yml bytes are wrong' }
    if ([System.IO.File]::ReadAllText($controls, $utf8) -ne 'controls-ok') { throw 'command_controls.yml bytes are wrong' }
    Assert-NoNamedFile $work 'evil.dll'
    Assert-NoNamedFile $work 'HSDRawViewer.exe'
    Assert-NoMarker $work 'EVIL-BYTES-SHOULD-NOT-LAND'
    Assert-NoMarker $work 'EXE-NO'
    Assert-NoMarker $work 'ROOTED-NO'
    if (Test-Path -LiteralPath (Join-Path $work 'HSDRAW.zip.download')) { throw 'a download was started' }

    $seen = Find-HsdRawDll '' $data
    if ($seen) { throw ("a partial dll was treated as found: {0}" -f $seen) }
    [System.IO.File]::Move($dllPartial, $dllFinal)
    $scripts = Find-HsdScripts $dllFinal
    $scriptsWant = [System.IO.Path]::GetFullPath((Join-Path $data 'toolchain\HSDRawViewer\Scripts'))
    if ([System.IO.Path]::GetFullPath([string]$scripts) -ne $scriptsWant) {
        throw ("Find-HsdScripts returned [{0}]" -f $scripts)
    }

    $bsRoot = Join-Path $work 'data-bs'
    [System.IO.Directory]::CreateDirectory($bsRoot) | Out-Null
    $bsZip = Join-Path $work 'backslash.zip'
    New-StoredZipFile $bsZip @(
        @{ Name = 'HSDRaw.dll'; Text = 'DLL-BS' },
        @{ Name = 'Scripts\command_fighter.yml'; Text = 'fighter-bs' },
        @{ Name = 'Scripts\command_controls.yml'; Text = 'controls-bs' }
    )
    Expand-HsdRawRelease -ZipPath $bsZip -DataRoot $bsRoot
    $bsDll = Join-Path $bsRoot 'toolchain\HSDRaw.dll'
    $bsPartial = $bsDll + '.partial'
    if (Test-Path -LiteralPath $bsDll) { throw 'backslash zip: HSDRaw.dll was not left as .partial' }
    if ([System.IO.File]::ReadAllText($bsPartial, $utf8) -ne 'DLL-BS') { throw 'backslash zip did not yield HSDRaw.dll' }
    $bsFighter = Join-Path $bsRoot 'toolchain\HSDRawViewer\Scripts\command_fighter.yml'
    $bsControls = Join-Path $bsRoot 'toolchain\HSDRawViewer\Scripts\command_controls.yml'
    if ([System.IO.File]::ReadAllText($bsFighter, $utf8) -ne 'fighter-bs') { throw 'backslash fighter name was not extracted' }
    if ([System.IO.File]::ReadAllText($bsControls, $utf8) -ne 'controls-bs') { throw 'backslash controls name was not extracted' }

    $abc = Join-Path $work 'abc.bin'
    [System.IO.File]::WriteAllBytes($abc, [byte[]](97, 98, 99))
    $abcHash = 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad'
    $gotHash = Get-HsdRawFileSha256 $abc
    if ($gotHash -ne $abcHash) { throw ("sha256('abc') got {0}" -f $gotHash) }

    $match = Resolve-HsdRawHash -ActualSha256 $gotHash.ToUpperInvariant() -ExpectedSha256 $abcHash.ToUpperInvariant() -TestedSha256 $abcHash
    if (-not $match.Ok -or -not $match.Tested -or $match.Newer -or $match.Warning) {
        throw 'hash match against the tested pin was not accepted'
    }
    $matchFile = Test-HsdRawDownloadHash -Path $abc -ExpectedSha256 $abcHash.ToUpperInvariant() -TestedSha256 $abcHash
    if (-not $matchFile.Ok -or -not $matchFile.Tested -or $matchFile.Newer) { throw 'file hash match failed' }
    if (-not (Test-Path -LiteralPath $abc)) { throw 'a matching file was deleted' }

    $newer = Resolve-HsdRawHash -ActualSha256 $abcHash -ExpectedSha256 $abcHash -TestedSha256 $script:HsdRawTestedSha256
    if (-not $newer.Ok -or $newer.Tested -or -not $newer.Newer) { throw 'newer hash was not kept' }
    if ($newer.Warning -ne 'newer HSDLib build than the one tested') { throw ("warning was [{0}]" -f $newer.Warning) }
    $newerFile = Test-HsdRawDownloadHash -Path $abc -ExpectedSha256 $abcHash -TestedSha256 $script:HsdRawTestedSha256
    if (-not $newerFile.Ok -or -not $newerFile.Newer) { throw 'newer file hash was not kept' }
    if ($newerFile.Warning -ne $script:HsdRawNewerWarning) { throw 'newer file warning mismatch' }
    if (-not (Test-Path -LiteralPath $abc)) { throw 'a newer file was deleted' }

    $bad = Join-Path $work 'mismatch.bin'
    [System.IO.File]::Copy($abc, $bad)
    $miss = Resolve-HsdRawHash -ActualSha256 $abcHash -ExpectedSha256 $script:HsdRawTestedSha256 -TestedSha256 $script:HsdRawTestedSha256
    if ($miss.Ok -or $miss.Newer -or $miss.Warning) { throw 'a hash mismatch was accepted' }
    if (-not (Test-Path -LiteralPath $bad)) { throw 'Resolve-HsdRawHash deleted the file; only the download check should' }
    $missFile = Test-HsdRawDownloadHash -Path $bad -ExpectedSha256 $script:HsdRawTestedSha256 -TestedSha256 $script:HsdRawTestedSha256
    if ($missFile.Ok) { throw 'mismatch file was accepted' }
    if (Test-Path -LiteralPath $bad) { throw 'mismatched download was not deleted' }

    $one = '{"assets":[{"name":"HSDRAW.zip","digest":"sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"}]}'
    $oneHash = Get-HsdRawApiSha256 $one
    if ($oneHash -ne ('a' * 64)) { throw ("single-asset digest got [{0}]" -f $oneHash) }
    $two = '{"assets":[{"name":"OTHER.zip","digest":"sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"},{"name":"HSDRAW.zip","digest":"sha256:CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC"}]}'
    $twoHash = Get-HsdRawApiSha256 $two
    if ($twoHash -ne ('c' * 64)) { throw ("multi-asset digest got [{0}]" -f $twoHash) }
    if (Get-HsdRawApiSha256 '{"assets":[{"name":"HSDRAW.zip","digest":"md5:nope"}]}') { throw 'non-sha256 digest was accepted' }
    if (Get-HsdRawApiSha256 '{"assets":[]}') { throw 'missing asset returned a digest' }
    if (Get-HsdRawApiSha256 'not-json') { throw 'invalid JSON returned a digest' }

    $jsonRoot = Join-Path $work 'json'
    Write-HsdRawSourceJson -DataRoot $jsonRoot -Sha256 $script:HsdRawTestedSha256 -Size 9757857 -Tested $true
    $jsonPath = Join-Path $jsonRoot 'toolchain\HSDRaw.source.json'
    $meta = ConvertFrom-Json ([System.IO.File]::ReadAllText($jsonPath, $utf8))
    if ($meta.url -ne $script:HsdRawZipUrl) { throw 'source.json url' }
    if ($meta.sha256 -ne $script:HsdRawTestedSha256) { throw 'source.json sha256' }
    if ([int64]$meta.size -ne 9757857) { throw 'source.json size' }
    if ($meta.tested -ne $true) { throw 'source.json tested was not true' }
    if ([string]$meta.downloaded -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$') {
        throw ("source.json downloaded was [{0}]" -f $meta.downloaded)
    }
    $newerSha = 'ab' * 32
    Write-HsdRawSourceJson -DataRoot $jsonRoot -Sha256 $newerSha -Size 10 -Tested $false
    $meta2 = ConvertFrom-Json ([System.IO.File]::ReadAllText($jsonPath, $utf8))
    if ($meta2.tested -ne $false) { throw 'source.json tested was not false' }
    if ($meta2.sha256 -ne $newerSha) { throw 'source.json newer sha' }
    if ([int64]$meta2.size -ne 10) { throw 'source.json newer size' }
    $badSha = $false
    try { Write-HsdRawSourceJson -DataRoot $jsonRoot -Sha256 'zz' -Size 1 -Tested $true } catch { $badSha = $true }
    if (-not $badSha) { throw 'a short sha256 was written into source.json' }

    if (Test-HsdRawDownloadWanted $dllFinal $false) { throw 'download wanted when a dll was found' }
    if (Test-HsdRawDownloadWanted $dllFinal $true) { throw 'download wanted when -NoDownload and a dll' }
    if (Test-HsdRawDownloadWanted '' $true) { throw 'download wanted with -NoDownload' }
    if (Test-HsdRawDownloadWanted $null $true) { throw 'download wanted with -NoDownload and no dll' }
    if (-not (Test-HsdRawDownloadWanted '' $false)) { throw 'download not wanted when nothing was found' }
    if (-not (Test-HsdRawDownloadWanted $null $false)) { throw 'download not wanted when the search returned null' }

    $other = Join-Path $work 'other.dll'
    [System.IO.File]::WriteAllText($other, 'other', $utf8)
    $explicit = Join-Path $work 'explicit.dll'
    [System.IO.File]::WriteAllText($explicit, 'explicit', $utf8)
    $env:TERRASMASH_HSDRAW = $other
    $byEnv = Find-HsdRawDll '' $data
    if ([System.IO.Path]::GetFullPath($byEnv) -ne [System.IO.Path]::GetFullPath($other)) {
        throw ("TERRASMASH_HSDRAW lost to the toolchain dll: {0}" -f $byEnv)
    }
    $byExplicit = Find-HsdRawDll $explicit $data
    if ([System.IO.Path]::GetFullPath($byExplicit) -ne [System.IO.Path]::GetFullPath($explicit)) {
        throw ("-HsdRaw lost: {0}" -f $byExplicit)
    }
    Remove-Item Env:TERRASMASH_HSDRAW -ErrorAction SilentlyContinue
    $byLocal = Find-HsdRawDll '' $data
    if ([System.IO.Path]::GetFullPath($byLocal) -ne [System.IO.Path]::GetFullPath($dllFinal)) {
        throw ("toolchain dll was not found: {0}" -f $byLocal)
    }
    $missingThrew = $false
    try { Find-HsdRawDll (Join-Path $work 'missing.dll') $data | Out-Null } catch { $missingThrew = $true }
    if (-not $missingThrew) { throw 'a missing -HsdRaw path did not throw' }
    Remove-Item -LiteralPath $dllFinal -Force
    $none = Find-HsdRawDll '' $data
    if ($none) { throw ("search found a dll after it was removed: {0}" -f $none) }
    if (-not (Test-HsdRawDownloadWanted $none $false)) { throw 'a missing dll did not ask for a download' }
    if (Test-Path -LiteralPath (Join-Path $data 'toolchain\HSDRAW.zip.download')) { throw 'removing the dll started a download' }

    $fail = Get-HsdRawFailureMessage 'offline'
    if ($fail -notmatch 'Pass -HsdRaw') { throw "failure message missing -HsdRaw: $fail" }
    if ($fail -notmatch 'toolchain\\HSDRaw\.dll') { throw "failure message missing the copy path: $fail" }
    if ($fail -match '[\r\n]') { throw 'failure message is more than one line' }

    # Install-HsdRawToolchain from here on. The two network functions are replaced for the rest of the run.
    $script:fakeZip = $zipPath
    $script:fakeDownloads = 0
    function Get-HsdRawExpectedSha256 { return @{ Sha256 = (Get-HsdRawFileSha256 $script:fakeZip); FromApi = $true } }
    function Receive-HsdRaw {
        param([string]$Url, [string]$DestFile)
        $script:fakeDownloads++
        [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($DestFile)) | Out-Null
        [System.IO.File]::Copy($script:fakeZip, $DestFile, $true)
        return $DestFile
    }

    # A second window while the first one holds the lock: refuse, and touch none of its files.
    $busy = Join-Path $work 'data-busy'
    $theirs = @(
        'toolchain\HSDRAW.zip.download',
        'toolchain\HSDRAW.zip.download.partial',
        'toolchain\HSDRaw.dll.partial',
        'toolchain\HSDRawViewer\Scripts\command_fighter.yml',
        'toolchain\HSDRawViewer\Scripts\command_controls.yml'
    ) | ForEach-Object { Join-Path $busy $_ }
    [System.IO.Directory]::CreateDirectory((Join-Path $busy 'toolchain\HSDRawViewer\Scripts')) | Out-Null
    foreach ($f in $theirs) { [System.IO.File]::WriteAllText($f, 'theirs', $utf8) }
    $held = [System.IO.File]::Open((Join-Path $busy 'toolchain\.hsdraw.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    $refusal = $null
    try {
        try { Install-HsdRawToolchain $busy | Out-Null } catch { $refusal = $_.Exception.Message }
    } finally { $held.Dispose() }
    if ($refusal -notlike 'Another installation is already running*') { throw ("a second install was not refused: [{0}]" -f $refusal) }
    if ($script:fakeDownloads -ne 0) { throw 'the refused install downloaded anyway' }
    foreach ($f in $theirs) {
        if (-not (Test-Path -LiteralPath $f) -or [System.IO.File]::ReadAllText($f, $utf8) -ne 'theirs') {
            throw ("the refused install touched {0}" -f $f)
        }
    }

    # With the lock released the install works, and a late caller does not download over the finished dll.
    $okRoot = Join-Path $work 'data-ok'
    $okDll = Join-Path $okRoot 'toolchain\HSDRaw.dll'
    $got = Install-HsdRawToolchain $okRoot
    if ([string]$got -ne [System.IO.Path]::GetFullPath($okDll)) { throw ("install returned [{0}]" -f $got) }
    $again = Install-HsdRawToolchain $okRoot
    if ([string]$again -ne [System.IO.Path]::GetFullPath($okDll)) { throw ("second install returned [{0}]" -f $again) }
    if ($script:fakeDownloads -ne 1) { throw ("downloads: {0}, expected 1" -f $script:fakeDownloads) }

    # The dll vanishes right after the rename (antivirus): a failure with cleanup, not a path to nothing.
    # A breakpoint on the line after the Move deletes it there.
    $setupFull = (Resolve-Path -LiteralPath $setup).Path
    $move = @(Select-String -LiteralPath $setupFull -SimpleMatch '[System.IO.File]::Move($dllPartial, $dllFinal)')
    if ($move.Count -ne 1) { throw 'the dll rename line was not found in Setup' }
    $goneRoot = Join-Path $work 'data-gone'
    $script:goneDll = Join-Path $goneRoot 'toolchain\HSDRaw.dll'
    $script:goneFired = $false
    $bp = Set-PSBreakpoint -Script $setupFull -Line ($move[0].LineNumber + 1) -Action {
        [System.IO.File]::Delete($script:goneDll)
        $script:goneFired = $true
    }
    try { $gone = Install-HsdRawToolchain $goneRoot } finally { Remove-PSBreakpoint -Breakpoint $bp }
    if (-not $script:goneFired) { throw 'the antivirus stand-in did not run' }
    if ($gone) { throw ("install returned a path to a missing dll: {0}" -f $gone) }
    foreach ($rel in @('toolchain\HSDRawViewer\Scripts\command_fighter.yml', 'toolchain\HSDRawViewer\Scripts\command_controls.yml', 'toolchain\HSDRaw.source.json')) {
        if (Test-Path -LiteralPath (Join-Path $goneRoot $rel)) { throw ("left behind after a failed install: {0}" -f $rel) }
    }
    # The failure released the lock.
    ([System.IO.File]::Open((Join-Path $goneRoot 'toolchain\.hsdraw.lock'), 'Open', 'ReadWrite', 'None')).Dispose()

    Write-Host 'Test-HsdRawDownload: OK'
    $code = 0
} catch {
    Write-Host ("FAIL: " + $_.Exception.Message)
    $code = 1
} finally {
    if ($null -eq $savedEnv) {
        Remove-Item Env:TERRASMASH_HSDRAW -ErrorAction SilentlyContinue
    } else {
        $env:TERRASMASH_HSDRAW = $savedEnv
    }
    if ($work -and (Test-Path -LiteralPath $work)) {
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}

exit $code
