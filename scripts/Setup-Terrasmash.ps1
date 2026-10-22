#requires -Version 5.1
# SPDX-License-Identifier: GPL-3.0-or-later
# Player setup, four steps. Each one is skipped when its output is already there.
#   1. Disc image (GALE01, version byte 0x02) -> <data>\files   via source\tools\extract_iso.py
#      main.dol is included. The DLL build reads <data>\files\main.dol.
#   2. Build-MeleeCore.bat          -> <data>\native\melee_core.dll
#   3. Converters and generators    -> css, hud, models, results, audio_us, sss
#   4. Build-Terrasmash.bat         -> Mods\MeleeTerraria.tmod
# Asks for the data folder once, then passes -Root to Build-MeleeCore.bat.

param(
    [string]$Root,
    [switch]$ChangeRoot,
    [string]$Iso,
    [string]$HsdRaw,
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
# One free-space floor for both: the one of the native step (it needs the most), checked once in Resolve-TerrasmashRoot.
$script:TerrasmashMinFreeBytes = [int64]$script:MinFreeBytes

$script:RawDiscBytes = 1459978240
$script:Partial = $false

function Write-Step {
    param([string]$Message)
    Write-Host $Message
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

function Find-Python {
    $cands = @(
        @{ File = 'py'; Pre = @('-3') },
        @{ File = 'python'; Pre = @() },
        @{ File = 'python3'; Pre = @() }
    )
    foreach ($cand in $cands) {
        $cmd = Get-Command $cand.File -ErrorAction SilentlyContinue
        if (-not $cmd) { continue }
        $ver = & $cand.File @($cand.Pre + @('-c', "import sys; print('%d.%d' % (sys.version_info[0], sys.version_info[1]))"))
        if ($LASTEXITCODE -ne 0) { continue }
        $parts = ([string]$ver).Trim().Split('.')
        if ($parts.Count -lt 2) { continue }
        $maj = 0; $min = 0
        [void][int]::TryParse($parts[0], [ref]$maj)
        [void][int]::TryParse($parts[1], [ref]$min)
        if ($maj -gt 3 -or ($maj -eq 3 -and $min -ge 8)) {
            return @{ File = $cand.File; Pre = $cand.Pre }
        }
    }
    throw 'Python 3.8 or newer is required (the py -3 or python command). It is not downloaded.'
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
    param([string]$Given)
    $path = $Given
    if ([string]::IsNullOrWhiteSpace($path)) {
        $interactive = $true
        try { $interactive = -not [Console]::IsInputRedirected } catch { $interactive = $true }
        if (-not $interactive) {
            throw 'Pass -Iso <path> with the image of your disc (uncompressed ISO or GCM).'
        }
        Write-Step ''
        Write-Step 'Path to YOUR Super Smash Bros. Melee disc, NTSC-U 1.02 (ID GALE01).'
        Write-Step 'It must be an uncompressed ISO or GCM image of your own copy.'
        Write-Step 'A .rvz or .ciso will not work. This script does not convert those formats and does not link to downloads.'
        $path = Read-Host 'Image'
    }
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
    $dir = [System.IO.Path]::GetDirectoryName($HsdRawDll)
    for ($i = 0; $i -lt 8 -and $dir; $i++) {
        $cand = Join-Path $dir 'HSDRawViewer\Scripts'
        $fighter = Join-Path $cand 'command_fighter.yml'
        $controls = Join-Path $cand 'command_controls.yml'
        if ((Test-Path -LiteralPath $fighter) -and (Test-Path -LiteralPath $controls)) { return $cand }
        $parent = [System.IO.Path]::GetDirectoryName($dir)
        if ([string]::IsNullOrEmpty($parent) -or $parent -eq $dir) { break }
        $dir = $parent
    }
    return $null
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
        Write-Step "GENERATE.md: $shown"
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
    return $saved -eq (Get-ConverterStampValue $name $ExtractToken $Variant)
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

function Test-ModelLayoutOutputs {
    param([string]$Models)
    return ((Test-Path -LiteralPath (Join-Path $Models 'Mr\PlMrNr.mtbm') -PathType Leaf) -and
        (Test-Path -LiteralPath (Join-Path $Models 'effects\EfCoData\effects.json') -PathType Leaf))
}

function Test-ModelLayoutCurrent {
    param([string]$DataRoot, [string]$Models, [string]$ExtractToken)
    if ($script:Rebuild) { return $false }
    if (-not (Test-ModelLayoutOutputs $Models)) { return $false }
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

function Invoke-Setup {
    # $imagePath is a copy of the -Iso argument. Do not assign to $Iso in this function:
    # PowerShell would then treat every $Iso read as that local.
    $imagePath = $script:Iso
    $script:ConverterHashCache = @{}
    Write-Step 'Terrasmash: player setup'
    $data = Resolve-TerrasmashRoot -Root $Root -ChangeRoot:$ChangeRoot -RepoRoot $script:RepoRoot
    $files = Join-Path $data 'files'
    $dll = Join-Path $data 'native\melee_core.dll'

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
    } elseif ((Test-Path -LiteralPath $plco) -and (Test-Path -LiteralPath $mainDol) -and $extractToken -and -not $Rebuild -and [string]::IsNullOrWhiteSpace($imagePath)) {
        Write-Step "Already done: $files (stamp $extractToken). Step skipped. Use -Rebuild or -Iso to repeat."
    } else {
        $python = Find-Python
        $header = Resolve-DiscImage $imagePath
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
        $bmCode = Invoke-ChildScript $bmArgs
        if ($bmCode -ne 0) { throw "Build-MeleeCore.bat exited with code $bmCode (its log is in $data\build\logs\build.log)" }
        if (-not (Test-Path -LiteralPath $dll)) { throw "Build-MeleeCore.bat finished but $dll is missing" }
    }

    Write-Step ''
    Write-Step '[3/4] Converters and generators'
    if ($SkipConvert) {
        Write-Step 'Step skipped (-SkipConvert).'
    } elseif (-not (Test-Path -LiteralPath (Join-Path $files 'PlCo.dat'))) {
        throw "$files\PlCo.dat does not exist. Nothing is converted without the extracted disc. Remove -SkipDisc or pass -Iso."
    } else {
        $python = $null
        try { $python = Find-Python } catch {
            Write-Step $_.Exception.Message
            $script:Partial = $true
        }
        $audio = Join-Path $data 'audio_us'
        $sem = Join-Path $audio 'audio\us\smash2.sem'
        if (Test-ConverterCurrent $data 'audio.txt' $sem $extractToken) {
            Write-Step "English audio already present: $sem"
        } elseif (Update-LegacyAudioStamp $data $sem $extractToken) {
            Write-Step "English audio already present: $sem (made from this disc by an earlier version; stamp updated)"
        } elseif (-not $python) {
            Write-Step 'Without Python the English audio is not extracted.'
        } else {
            if ([string]::IsNullOrWhiteSpace($imagePath) -and -not $header) {
                $saved = Read-Stamp $data 'extract.txt'
                if ($saved) { $imagePath = ($saved -split '\|', 2)[0] }
            }
            if ([string]::IsNullOrWhiteSpace($imagePath) -or -not (Test-Path -LiteralPath $imagePath -PathType Leaf)) {
                if ((Test-Path -LiteralPath $sem) -and -not $Rebuild -and -not [string]::IsNullOrWhiteSpace($extractToken)) {
                    # The files are there, they belong to a known disc, and the image is not: keep them, and say how to redo them.
                    # Without the extract stamp nothing proves that, so that case stays "partial".
                    Write-Step "The English audio extractor changed (or its stamp is missing) and the disc image is no longer at its remembered path. The audio already in $audio is kept; pass -Iso <image> to extract it again."
                } else {
                    Write-Step 'The image path for the English audio is not known. Pass -Iso to repeat only that step.'
                    $script:Partial = $true
                }
            } else {
                try {
                    $audioScript = Join-Path $script:RepoRoot 'source\tools\sound_extract\extract_audio_us.py'
                    Write-Step "English audio -> $audio"
                    Remove-Stamp $data 'audio.txt'
                    Invoke-Python $python @($audioScript, '--iso', $imagePath, '--out', $audio, '--flat', $files)
                    Write-Stamp $data 'audio.txt' (Get-ConverterStampValue 'audio' $extractToken)
                } catch {
                    Write-Step $_.Exception.Message
                    $script:Partial = $true
                }
            }
        }

        $hsd = Find-HsdRawDll $HsdRaw $data
        $install = $null
        try { $install = Get-TModLoaderInstall } catch { $install = $null }
        $sdk = $null
        $runner = $null
        if ($install) {
            $sdk = Get-DotNetSdk $install.DotNet
            $runner = $install.DotNet
            if ($sdk) { $runner = $sdk }
        }
        if (-not $hsd -or -not $sdk) {
            Write-Step 'The engine DLL, if step 2 finished, is already built. The screens and models are not: HSDRaw.dll or the dotnet SDK is missing.'
            if ($install -and -not $sdk) { Write-Step (Get-DotNetSdkReport $install.DotNet) }
            Write-Step 'Place HSDRaw.dll at <data>\toolchain\HSDRaw.dll or pass -HsdRaw <path>, install the .NET 8 SDK, and run again.'
            Write-Step 'No installation is attempted.'
            $script:Partial = $true
        } else {
            $sdkNote = Get-DotNetSdkNote $sdk
            if ($sdkNote) { Write-Step $sdkNote }
            $tools = Join-Path $script:RepoRoot 'source\tools'
            $jobs = @(
                @{ Name = 'css'; Csproj = (Join-Path $tools 'css_convert\CssConvert.csproj'); Out = (Join-Path $data 'css'); Marker = 'convert_log.txt'; Args = @('--disc', $files, '--out', (Join-Path $data 'css')) },
                @{ Name = 'hud'; Csproj = (Join-Path $tools 'hud_convert\HudConvert.csproj'); Out = (Join-Path $data 'hud'); Marker = 'convert_log.txt'; Args = @('--disc', $files, '--out', (Join-Path $data 'hud')) },
                @{ Name = 'sss'; Csproj = (Join-Path $tools 'sss_convert\SssConvert.csproj'); Out = (Join-Path $data 'sss'); Marker = 'convert_log.txt'; Args = @('--disc', $files, '--out', (Join-Path $data 'sss')) }
            )
            foreach ($job in $jobs) {
                $marker = Join-Path $job.Out $job.Marker
                if (Test-ConverterCurrent $data ($job.Name + '.txt') $marker $extractToken) {
                    Write-Step ("Already done: {0}. Step skipped." -f $marker)
                    continue
                }
                try {
                    Write-Step ("Converting {0} -> {1}" -f $job.Name, $job.Out)
                    Remove-Stamp $data ($job.Name + '.txt')
                    $dllPath = Build-Converter $sdk $job.Csproj $hsd $data
                    Invoke-Tool $runner $dllPath $job.Args
                    Write-Stamp $data ($job.Name + '.txt') (Get-ConverterStampValue $job.Name $extractToken)
                } catch {
                    Write-Step ("ERROR in {0}: {1}" -f $job.Name, $_.Exception.Message)
                    $script:Partial = $true
                }
            }

            $models = Join-Path $data 'models'
            $modelMarker = Join-Path $models 'Mr\PlMrNr.mtbm'
            if (Test-ModelLayoutCurrent $data $models $extractToken) {
                Write-Step "Models already present: $modelMarker"
            } else {
                try {
                    Write-Step "Models -> $models (all 26 fighters; this takes a while)"
                    Remove-Stamp $data 'models.txt'
                    $modelProj = Join-Path $tools 'model_convert\MeleeModelConvert.csproj'
                    $modelDll = Build-Converter $sdk $modelProj $hsd $data
                    Invoke-Tool $runner $modelDll @($files, $models)
                    Invoke-Tool $runner $modelDll @('--effects', $files, (Join-Path $models 'effects'))
                    Invoke-Tool $runner $modelDll @('--common', $files, $models)
                    Invoke-Tool $runner $modelDll @('--kirby-copies', $files, $models)
                    if (-not (Test-ModelLayoutOutputs $models)) {
                        throw 'Model layout markers are missing (body or common effects). Conversion is incomplete; no layout stamp written.'
                    }
                    Write-Stamp $data 'models.txt' (Get-ModelLayoutStampValue $extractToken)
                } catch {
                    Write-Step ("ERROR in models: " + $_.Exception.Message)
                    $script:Partial = $true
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
            } elseif ($noPosesDone) {
                Write-Step "Results already present: $resultMarker (without the poses: command_fighter.yml and command_controls.yml were not found next to HSDRaw)"
                $script:Partial = $true
            } else {
                try {
                    $resultProj = Join-Path $tools 'result_convert\ResultConvert.csproj'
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
                        $script:Partial = $true
                    }
                    Invoke-Tool $runner $resultDll $resultArgs
                    Write-Stamp $data 'results.txt' (Get-ConverterStampValue 'results' $extractToken $variant)
                } catch {
                    Write-Step ("ERROR in results: " + $_.Exception.Message)
                    $script:Partial = $true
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
                if (-not $ranDoc) { Write-Step 'GENERATE.md has no executable lines (python/dotnet). Continuing with gen_common.py if the source is a stub.' }
            } else {
                Write-Step 'source\tools\GENERATE.md is missing. The output of the move generators is not invented.'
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
                    Write-Step 'MeleeCommon.cs is still the table from the tree. It is not overwritten. Once GENERATE.md names the output, that file takes precedence.'
                }
                Write-Step 'gen_moves.py, gen_actions.py and gen_clips.py read moves_all.json, an animations directory and a GLB (MoveCli, AnimCli, GlbCli). Those tools are not in this tree: that step stays pending.'
                Write-Step 'The same goes for gen_bones.py and gen_hud.py: they need a GLB or the HudCli output.'
            }
        } catch {
            Write-Step ("ERROR in generators: " + $_.Exception.Message)
            $script:Partial = $true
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

    Write-Step ''
    if ($script:Partial) {
        Write-Step 'Finished partially: the mod and, if step 2 ran, the DLL. A conversion or a generator is missing (HSDRaw, the SDK, the audio, the poses or GENERATE.md).'
        Write-Step "Data: $data"
        return 3
    }
    Write-Step "Done. Data: $data"
    Write-Step 'Enable Melee Terraria in the Mods menu of tModLoader. The scripts do not modify enabled.json.'
    return 0
}

try {
    $exitCode = Invoke-Setup
    exit $exitCode
} catch {
    Write-Host ("ERROR: " + $_.Exception.Message)
    exit 1
}
