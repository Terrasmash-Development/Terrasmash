#requires -Version 5.1
# SPDX-License-Identifier: GPL-3.0-or-later
# Offline checks of what Setup does before and around its steps. Everything happens in a temporary folder:
# Documents, tModLoader, the .NET SDK and Python are replaced by stand-ins, and the build scripts Setup
# calls are stubs in a fake repository. Nothing under the real tModLoader folder is read or written.
# Run it with the input redirected (< NUL) so that no question can wait for an answer.

$ErrorActionPreference = 'Stop'
$repoScripts = Split-Path -Parent $PSScriptRoot
. (Join-Path $repoScripts 'Setup-Terrasmash.ps1')

$script:sandbox = Join-Path ([System.IO.Path]::GetTempPath()) ('ts-setup-' + [guid]::NewGuid().ToString('n').Substring(0, 8))
$script:passed = 0
$script:failed = 0
$script:TerrasmashMinFreeBytes = 0
$savedHsd = $env:TERRASMASH_HSDRAW
Remove-Item Env:TERRASMASH_HSDRAW -ErrorAction SilentlyContinue

$script:realGetDotNetSdk = (Get-Command Get-DotNetSdk).ScriptBlock
$script:realFindPython = (Get-Command Find-Python).ScriptBlock

# Stand-ins. Defined after the dot-source, so they replace the real functions.
function Get-TerrasmashDocumentsDir { return (Join-Path $script:sandbox 'docs') }
function Test-TerrasmashInteractive { return $script:interactive }
function Get-TModLoaderInstall {
    if (-not $script:hasTml) { throw 'tModLoader was not found (test).' }
    return [pscustomobject]@{ Root = (Join-Path $script:sandbox 'tml'); DotNet = 'no-such-dotnet.exe'; ModsDir = (Join-Path $script:sandbox 'mods') }
}
function Get-DotNetSdk { param([string]$BundledExe) return $script:sdk }
function Get-DotNetSdkReport { param([string]$BundledExe) return 'No .NET SDK was found (test).' }
function Find-Python {
    if (-not $script:hasPython) { throw 'no python (test)' }
    return @{ File = 'python'; Pre = @() }
}
$script:realInstallPython = (Get-Command Install-SetupPython).ScriptBlock
$script:realInstallDotNet = (Get-Command Install-SetupDotNet).ScriptBlock
# The downloads: they only note the call and make the stand-in appear. Nothing here uses the network.
function Install-SetupPython { param([string]$DataRoot) $script:installed.Add('python'); if ($script:offline) { throw 'no network (test)' }; $script:hasPython = $true }
function Install-SetupDotNet { param([string]$DataRoot) $script:installed.Add('dotnet'); if ($script:offline) { throw 'no network (test)' }; $script:sdk = 'dotnet-test' }

if (-not (Get-TerrasmashPointerPath).StartsWith($script:sandbox, [System.StringComparison]::OrdinalIgnoreCase)) {
    Write-Host 'FAIL: the pointer file is not redirected into the temporary folder. Nothing was run.'
    exit 1
}

function Write-TestFile {
    param([string]$Path, [string]$Text = 'x')
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path)) | Out-Null
    [System.IO.File]::WriteAllText($Path, $Text)
}

function Write-StandInAudio {
    # What the English audio extractor leaves.
    $audio = Join-Path $script:data 'audio_us'
    foreach ($rel in 'audio\us\smash2.sem', 'audio\us\mario.ssm') { Write-TestFile (Join-Path $audio $rel) }
    Write-TestFile (Join-Path $audio 'manifest.tsv') "# source image: x`npath`tus_size`naudio/us/smash2.sem`t1`naudio/us/mario.ssm`t1`n"
}

# A fake repository: a one-file mod and build scripts that only note that they ran.
$script:RepoRoot = Join-Path $script:sandbox 'repo'
Write-TestFile (Join-Path $script:RepoRoot 'source\Mod.cs') 'class Mod {}'
Write-TestFile (Join-Path $script:RepoRoot 'Build-MeleeCore.bat')
$stub = @'
param([string]$Root, [string]$DataRoot, [switch]$Rebuild, [switch]$SkipIfCurrent)
$data = $Root
if (-not $data) { $data = $DataRoot }
$lock = 'free'
$file = Join-Path $data '.setup.lock'
if (Test-Path -LiteralPath $file) {
    try { ([System.IO.File]::Open($file, 'Open', 'ReadWrite', 'None')).Dispose() } catch { $lock = 'held' }
}
[System.IO.File]::AppendAllText((Join-Path $data 'children.txt'), "STEP $lock`n")
'@
$native = $stub.Replace('STEP', 'dll') + "`n[System.IO.File]::WriteAllText((Join-Path `$data 'native\melee_core.dll'), 'x')`nexit 0"
Write-TestFile (Join-Path $script:RepoRoot 'scripts\native\Build-MeleeCore.ps1') $native
Write-TestFile (Join-Path $script:RepoRoot 'scripts\Build-Terrasmash.ps1') ($stub.Replace('STEP', 'mod') + "`nexit 0")

function Reset-Setup {
    # A new data folder path (not created) and every argument off.
    $script:data = Join-Path $script:sandbox ('d' + [guid]::NewGuid().ToString('n').Substring(0, 6))
    $script:Root = $script:data
    $script:Iso = ''
    $script:HsdRaw = ''
    foreach ($name in @('ChangeRoot', 'NoDownload', 'Rebuild', 'AllowOddSize', 'SkipDll', 'SkipDisc', 'SkipConvert', 'SkipMod')) {
        Set-Variable -Scope Script -Name $name -Value $false
    }
    $script:Partial = $false
    $script:interactive = $false
    $script:hasTml = $true
    $script:hasPython = $true
    $script:sdk = 'dotnet-test'
    $script:offline = $false
    $script:installed = New-Object System.Collections.Generic.List[string]
    $script:PortableDotNetExe = $null
}

function Set-Extracted {
    Write-TestFile (Join-Path $script:data 'files\PlCo.dat')
    Write-TestFile (Join-Path $script:data 'files\main.dol')
    Write-TestFile (Join-Path $script:data 'build\stamps\extract.txt') 'img|1|2'
}

function Invoke-SetupCapture {
    # Runs Invoke-Setup; returns the exit code, the error text and everything it says through Write-Step.
    $script:screen = New-Object System.Collections.Generic.List[string]
    function Write-Step { param([string]$Message) $script:screen.Add($Message) }
    $code = $null
    $err = ''
    try { $code = Invoke-Setup } catch { $err = $_.Exception.Message }
    return @{ Code = $code; Error = $err; Screen = ($script:screen -join "`n") }
}

function Assert-True {
    param($Condition, [string]$What)
    if (-not $Condition) { throw $What }
}

function Test-Case {
    param([string]$Name, [scriptblock]$Body)
    try {
        Reset-Setup
        & $Body
        $script:passed++
        Write-Host "ok   $Name"
    } catch {
        $script:failed++
        Write-Host "FAIL $Name : $($_.Exception.Message)"
    }
}

# --- the check before the long work ---

Test-Case 'a wrong -HsdRaw path stops before anything is written' {
    $script:HsdRaw = Join-Path $script:sandbox 'nope\HSDRaw.dll'
    $r = Invoke-SetupCapture
    Assert-True ($r.Error -like '*-HsdRaw file does not exist*') "error was [$($r.Error)], code $($r.Code)"
    Assert-True (-not (Test-Path -LiteralPath $script:data)) 'the data folder was created'
}

Test-Case 'with -NoDownload, no SDK and a mod to build stops before anything is written' {
    $script:NoDownload = $true
    $script:sdk = $null
    $script:SkipDisc = $true
    $script:SkipConvert = $true
    $r = Invoke-SetupCapture
    Assert-True ($r.Error -like '*dotnet.microsoft.com*') "error was [$($r.Error)], code $($r.Code)"
    Assert-True (-not (Test-Path -LiteralPath $script:data)) 'the data folder was created'
}

Test-Case 'with -NoDownload, everything that is missing is reported together' {
    $script:NoDownload = $true
    $script:sdk = $null
    $script:hasPython = $false
    $script:HsdRaw = Join-Path $script:sandbox 'nope.dll'
    $r = Invoke-SetupCapture
    foreach ($piece in @('*-HsdRaw*', '*Python 3.8*', '*.NET 8 SDK*')) {
        Assert-True ($r.Error -like $piece) "[$piece] is not in [$($r.Error)]"
    }
}

Test-Case 'no tModLoader stops at the start' {
    $script:hasTml = $false
    $script:SkipDisc = $true
    $script:SkipConvert = $true
    $r = Invoke-SetupCapture
    Assert-True ($r.Error -like '*tModLoader was not found*') "error was [$($r.Error)]"
}

Test-Case 'no SDK does not block -SkipMod' {
    $script:sdk = $null
    $script:SkipMod = $true
    $script:SkipDisc = $true
    $script:SkipConvert = $true
    $script:SkipDll = $true
    $r = Invoke-SetupCapture
    Assert-True ($r.Code -eq 0) "code $($r.Code), error [$($r.Error)]"
}

Test-Case 'no SDK does not block when the .tmod is current, but -Rebuild needs it' {
    $script:sdk = $null
    $script:SkipDisc = $true
    $script:SkipConvert = $true
    $script:SkipDll = $true
    $install = Get-TModLoaderInstall
    Write-TestFile (Join-Path $install.ModsDir 'MeleeTerraria.tmod')
    try {
        $fp = Get-ModFingerprint (Join-Path $script:RepoRoot 'source') (Join-Path $script:data 'build\generated') $install
        $stampFile = Join-Path $script:data 'build\mod-fingerprint.txt'
        Write-TestFile $stampFile $fp
        Write-ModStamp $stampFile $fp (Join-Path $install.ModsDir 'MeleeTerraria.tmod')
        $r = Invoke-SetupCapture
        Assert-True ($r.Code -eq 0) "code $($r.Code), error [$($r.Error)]"
        Assert-True ($script:installed.Count -eq 0) 'the SDK was downloaded for nothing'
        $script:Rebuild = $true
        $script:NoDownload = $true
        $r = Invoke-SetupCapture
        Assert-True ($r.Error -like '*.NET 8 SDK*') "-Rebuild: error was [$($r.Error)]"
    } finally { [System.IO.File]::Delete((Join-Path $install.ModsDir 'MeleeTerraria.tmod')) }
}

Test-Case 'no Python does not block when the disc is already extracted' {
    $script:hasPython = $false
    $script:SkipConvert = $true
    $script:SkipDll = $true
    Set-Extracted
    $r = Invoke-SetupCapture
    Assert-True ($r.Code -eq 0) "code $($r.Code), error [$($r.Error)]"
    Assert-True ($script:installed.Count -eq 0) 'Python was downloaded for nothing'
}

# --- a PC without Python or the .NET SDK ---

Test-Case 'a missing Python and SDK are installed before step 1, and what is there is not' {
    $script:hasPython = $false
    $script:sdk = $null
    $script:SkipDll = $true
    $r = Invoke-SetupCapture
    # It goes on to step 1, which stops because this run has no disc image.
    Assert-True (($script:installed -join ',') -eq 'python,dotnet') "installed: $($script:installed -join ','); error [$($r.Error)]"
    Assert-True ($r.Screen -like '*1/4*') "step 1 was not reached: $($r.Screen)"
    Assert-True ($r.Error -notlike '*Python*') "error was [$($r.Error)]"
    Reset-Setup
    $script:sdk = $null
    $null = Invoke-SetupCapture
    Assert-True (($script:installed -join ',') -eq 'dotnet') "with Python there: $($script:installed -join ',')"
}

Test-Case 'nothing is downloaded when something else would stop the run anyway' {
    $script:hasPython = $false
    $script:sdk = $null
    $script:hasTml = $false
    $r = Invoke-SetupCapture
    Assert-True ($r.Error -like '*tModLoader was not found*') "error was [$($r.Error)]"
    Assert-True ($script:installed.Count -eq 0) "installed: $($script:installed -join ',')"
}

Test-Case 'a failed download stops the run before step 1' {
    $script:sdk = $null
    $script:offline = $true
    $r = Invoke-SetupCapture
    Assert-True ($r.Error -like '*no network*') "error was [$($r.Error)]"
    Assert-True ($r.Screen -notlike '*1/4*') 'step 1 started'
}

function New-TestZip {
    # A ZIP with these entries (name -> text); returns its digest (SHA-256, or SHA-512 with -Long).
    param([string]$Path, $Entries, [switch]$Long)
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path)) | Out-Null
    $zip = [System.IO.Compression.ZipFile]::Open($Path, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $Entries.Keys) {
            $writer = New-Object System.IO.StreamWriter ($zip.CreateEntry($name).Open())
            try { $writer.Write($Entries[$name]) } finally { $writer.Dispose() }
        }
    } finally { $zip.Dispose() }
    if ($Long) { return Get-SetupFileDigest $Path ('0' * 128) }
    return Get-SetupFileDigest $Path ('0' * 64)
}

Test-Case 'the downloaded tools are used only when complete, and the parts not needed stay out' {
    $zip = Join-Path $script:data 'x.zip'
    $digest = New-TestZip $zip ([ordered]@{ 'dotnet.exe' = 'x'; 'sdk/8.0.428/a.dll' = 'x'; 'sdk/8.0.428/es/a.resources.dll' = 'x'
        'sdk/8.0.428/FSharp/f.dll' = 'x'; 'templates/t.nupkg' = 'x'; 'shared/Microsoft.NETCore.App/8.0.34/b.dll' = 'x'; 'shared/Microsoft.AspNetCore.App/8.0.34/c.dll' = 'x'; 'packs/Microsoft.AspNetCore.App.Ref/8.0.34/d.dll' = 'x' }) -Long
    $savedDigest = $script:DotNetSdkSha512
    $savedEnv = @($env:DOTNET_GENERATE_ASPNET_CERTIFICATE, $env:DOTNET_NOLOGO, $env:DOTNET_CLI_TELEMETRY_OPTOUT)
    try {
        $script:DotNetSdkSha512 = $digest
        $exe = Get-PortableDotNetExe $script:data
        $dir = Split-Path -Parent $exe
        Write-TestFile (Join-Path $dir 'old.txt')
        Write-TestFile $exe
        Assert-True (-not (Use-PortableDotNet $script:data)) 'an extraction without its marker was used'
        Expand-SetupZip -Zip $zip -Dir $dir -Digest $digest -Skip $script:DotNetSdkSkip
        $files = @(Get-ChildItem -LiteralPath $dir -Recurse -File | ForEach-Object { $_.Name } | Sort-Object)
        Assert-True (($files -join ',') -eq '.terrasmash-extracted,a.dll,b.dll,d.dll,dotnet.exe') "files: $($files -join ',')"
        Assert-True (Use-PortableDotNet $script:data) 'the complete copy was not used'
        $cands = @(Get-DotNetCandidates 'C:\bundled\dotnet.exe')
        Assert-True ($cands[-1] -eq $exe -and $cands[0] -eq 'C:\bundled\dotnet.exe') "candidates: $($cands -join ' | ')"
        Assert-True (-not (Use-PortableDotNet ($script:data + 'b'))) 'a folder without the SDK has one'
        Assert-True (@(Get-DotNetCandidates '') -notcontains $exe) 'the copy of another data folder is still a candidate'
        $script:DotNetSdkSha512 = '0' * 128
        Assert-True (-not (Use-PortableDotNet $script:data)) 'the copy of another version was used'
    } finally {
        $script:DotNetSdkSha512 = $savedDigest
        $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = $savedEnv[0]; $env:DOTNET_NOLOGO = $savedEnv[1]; $env:DOTNET_CLI_TELEMETRY_OPTOUT = $savedEnv[2]
    }
}

Test-Case 'a data folder with a long path keeps the SDK in LOCALAPPDATA' {
    Assert-True ((Get-PortableDotNetExe ('C:\' + ('a' * 107))) -like 'C:\a*\toolchain\dotnet\dotnet.exe') 'a path that fits was moved'
    Assert-True ((Get-PortableDotNetExe ('C:\' + ('a' * 120))) -eq (Join-Path $env:LOCALAPPDATA 'Terrasmash\work\dotnet\dotnet.exe')) 'a path that does not fit was kept'
}

Test-Case 'a cut download goes on, a wrong file is never accepted, a good one is not downloaded again' {
    $good = Join-Path $script:data 'good.bin'
    Write-TestFile $good 'the right bytes'
    $digest = Get-SetupFileDigest $good ('0' * 64)
    $dest = Join-Path $script:data 'dl\tool.zip'
    $script:calls = 0
    function Write-Step { param([string]$Message) }
    function Receive-SetupPart {
        param([string]$Url, [string]$Partial)
        $script:calls++
        if ($script:calls -eq 1) { [System.IO.File]::WriteAllText($Partial, 'the right'); throw 'the connection was cut' }
        [System.IO.File]::AppendAllText($Partial, ' bytes')
    }
    Receive-SetupZip -Url 'u' -Dest $dest -Digest $digest
    Assert-True ($script:calls -eq 2 -and [System.IO.File]::Exists($dest)) "calls: $($script:calls)"
    Receive-SetupZip -Url 'u' -Dest $dest -Digest $digest
    Assert-True ($script:calls -eq 2) 'a good file was downloaded again'
    function Receive-SetupPart { param([string]$Url, [string]$Partial) $script:calls++; [System.IO.File]::WriteAllText($Partial, 'other bytes') }
    [System.IO.File]::WriteAllText($dest, 'damaged')
    $err = ''
    try { Receive-SetupZip -Url 'u' -Dest $dest -Digest $digest } catch { $err = $_.Exception.Message }
    Assert-True ($err -like '*official digest*') "error [$err]"
    Assert-True ($script:calls -eq 5) "tries: $($script:calls - 2)"
    Assert-True (-not [System.IO.File]::Exists($dest) -and -not [System.IO.File]::Exists($dest + '.partial')) 'a wrong file stayed'
}

Test-Case 'the message of a failed install says what to do' {
    function Receive-SetupZip { param([string]$Url, [string]$Dest, [string]$Digest) throw 'the remote name could not be resolved' }
    function Write-Step { param([string]$Message) }
    foreach ($case in @(@($script:realInstallPython, '*Python*internet*python.org*'), @($script:realInstallDotNet, '*.NET 8 SDK*internet*dotnet.microsoft.com*'))) {
        $err = ''
        try { & $case[0] $script:data } catch { $err = $_.Exception.Message }
        Assert-True ($err -like $case[1] -and $err -like '*could not be resolved*') "error [$err]"
    }
}

# --- one Setup per data folder ---

function Set-Idle {
    $script:SkipDisc = $true
    $script:SkipConvert = $true
}

Test-Case 'a second Setup on the same folder is refused before any step' {
    Set-Idle
    [System.IO.Directory]::CreateDirectory($script:data) | Out-Null
    $held = [System.IO.File]::Open((Join-Path $script:data '.setup.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    try { $r = Invoke-SetupCapture } finally { $held.Dispose() }
    Assert-True ($r.Error -like 'Another installation is already running*') "error was [$($r.Error)], code $($r.Code)"
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $script:data 'children.txt'))) 'a build script was started'
}

Test-Case 'the lock covers the child build scripts, does not stop them, and is released' {
    Set-Idle
    $r = Invoke-SetupCapture
    Assert-True ($r.Code -eq 0) "code $($r.Code), error [$($r.Error)]"
    $children = [System.IO.File]::ReadAllText((Join-Path $script:data 'children.txt'))
    Assert-True ($children -eq "dll held`nmod held`n") "children saw [$children]"
    ([System.IO.File]::Open((Join-Path $script:data '.setup.lock'), 'Open', 'ReadWrite', 'None')).Dispose()
}

Test-Case 'the lock is released when a step fails' {
    Set-Idle
    $script:SkipDll = $true
    $script:SkipConvert = $false
    $r = Invoke-SetupCapture
    Assert-True ($r.Error -like '*PlCo.dat does not exist*') "error was [$($r.Error)]"
    ([System.IO.File]::Open((Join-Path $script:data '.setup.lock'), 'Open', 'ReadWrite', 'None')).Dispose()
}

Test-Case 'a lock file that cannot be opened is not reported as another installation' {
    Set-Idle
    $file = Join-Path $script:data '.setup.lock'
    Write-TestFile $file
    (Get-Item -LiteralPath $file -Force).IsReadOnly = $true
    try { $r = Invoke-SetupCapture } finally { (Get-Item -LiteralPath $file -Force).IsReadOnly = $false }
    Assert-True ($r.Error -like '*cannot create its lock file*') "error was [$($r.Error)], code $($r.Code)"
    Assert-True ($r.Error -notlike '*Another installation*') $r.Error
}

# --- what the player reads ---

function Set-Step3 {
    # Step 3 with an extracted disc, no HSDRaw and no network; the generator command is a stand-in.
    $script:SkipDll = $true
    $script:SkipMod = $true
    $script:NoDownload = $true
    Set-Extracted
}
function Invoke-GeneratorCommand { param([string]$File, [string[]]$Arguments, [string]$WorkDir) return 0 }
Write-TestFile (Join-Path $script:RepoRoot 'source\Common\Combat\MeleeCommon.cs') '// GENERATED'

Test-Case 'with -SkipMod the ending does not claim the mod' {
    Set-Idle
    $script:SkipDll = $true
    $script:SkipMod = $true
    $r = Invoke-SetupCapture
    Assert-True ($r.Screen -like '*The mod was not built (-SkipMod)*') $r.Screen
    Assert-True ($r.Screen -notlike '*Enable Melee Terraria*' -and $r.Screen -notlike '*the mod and*') $r.Screen
    Assert-True ($r.Screen -like '*Skipped because you asked:*engine DLL (-SkipDll)*') $r.Screen
}

Test-Case 'a full run lists the mod and says to enable it' {
    Set-Idle
    $r = Invoke-SetupCapture
    Assert-True ($r.Code -eq 0) "code $($r.Code), error [$($r.Error)]"
    Assert-True ($r.Screen -like '*Ready: engine DLL, mod (MeleeTerraria.tmod).*') $r.Screen
    Assert-True ($r.Screen -like '*Enable Melee Terraria*' -and $r.Screen -notlike '*Missing:*') $r.Screen
}

Test-Case 'what is missing is named, and the DLL is mentioned only when it is there' {
    Set-Step3
    $r = Invoke-SetupCapture
    Assert-True ($r.Code -eq 3) "code $($r.Code), error [$($r.Error)]"
    Assert-True ($r.Screen -like '*Missing: *screens and fighter models (needs HSDRaw.dll)*') $r.Screen
    Assert-True ($r.Screen -notlike '*DLL, if step 2*' -and $r.Screen -notlike '*engine DLL is already built*') $r.Screen
    Write-TestFile (Join-Path $script:data 'native\melee_core.dll')
    $r = Invoke-SetupCapture
    Assert-True ($r.Screen -like '*engine DLL is already built*') $r.Screen
}

function Set-Converted {
    # What a finished step 3 leaves: every converter's expected files, the lists of what they wrote, the stamps.
    param([string]$Token)
    foreach ($name in @('css', 'hud', 'sss', 'results', 'models')) {
        foreach ($rel in (Get-ExpectedOutputs $name 'poses')) { Write-TestFile (Join-Path $script:data "$name\$rel") }
        Write-OutputList $script:data $name
    }
    foreach ($name in @('css', 'hud', 'sss')) { Write-Stamp $script:data "$name.txt" (Get-ConverterStampValue $name $Token) }
    Write-Stamp $script:data 'models.txt' (Get-ModelLayoutStampValue $Token)
    Write-Stamp $script:data 'results.txt' (Get-ConverterStampValue 'results' $Token 'poses')
}

Test-Case 'a repeat with everything converted does not ask for HSDRaw.dll again' {
    # First run with -HsdRaw, then a plain double click: HSDRaw.dll is not in the data folder.
    Set-Step3
    $token = Read-Stamp $script:data 'extract.txt'
    Set-Converted $token
    $r = Invoke-SetupCapture
    Assert-True ($r.Screen -notlike '*HSDRaw*') $r.Screen
    Assert-True ($r.Screen -like '*Ready: *fighter models, results screen*') $r.Screen
    # Results without the poses still need HSDRaw, to make them.
    Write-Stamp $script:data 'results.txt' (Get-ConverterStampValue 'results' $token 'noposes')
    $r = Invoke-SetupCapture
    Assert-True ($r.Screen -like '*HSDRaw.dll*') $r.Screen
}

Test-Case 'developer notes go to setup.log, not to the screen' {
    Set-Step3
    $doc = Join-Path $script:RepoRoot 'source\tools\GENERATE.md'
    Write-TestFile $doc "python tools/gen_combat_data.py --plco {files}/PlCo.dat"
    try { $r = Invoke-SetupCapture } finally { [System.IO.File]::Delete($doc) }
    foreach ($noise in @('*MeleeCommon*', '*gen_moves*', '*MoveCli*', '*gen_bones*', '*--plco*')) {
        Assert-True ($r.Screen -notlike $noise) "on screen: $noise"
    }
    Assert-True ($r.Screen -like '*Generating data (gen_combat_data.py)*') $r.Screen
    $log = [System.IO.File]::ReadAllText((Join-Path $script:data 'build\logs\setup.log'))
    Assert-True ($log -like '*--plco*' -and $log -like '*MeleeCommon*' -and $log -like '*gen_bones*') $log
    $r = Invoke-SetupCapture
    Assert-True ($r.Screen -notlike '*GENERATE.md*') 'the missing GENERATE.md note is on screen'
}

# --- the data folder ---

Test-Case 'a network share is refused with a message that says to use a local disk' {
    $problem = Get-TerrasmashRootProblem '\\server\share\Terrasmash' $script:RepoRoot
    Assert-True ($problem -like '*network share*local disk*') "problem was [$problem]"
}

Test-Case 'the native script refuses a network share too' {
    $problem = & {
        . (Join-Path $repoScripts 'native\TerrasmashRoot.ps1')
        Get-TerrasmashRootAsciiProblem '\\server\share\Terrasmash'
    }
    Assert-True ($problem -like '*network share*local disk*') "problem was [$problem]"
}

Test-Case 'an invalid path typed at the question is asked again' {
    $script:interactive = $true
    $script:answers = New-Object System.Collections.Generic.Queue[string]
    $script:answers.Enqueue('C:\bad|path')
    $script:answers.Enqueue($script:data)
    function Read-TerrasmashChoice { param([string]$Current) return $script:answers.Dequeue() }
    $got = Resolve-TerrasmashRoot -ChangeRoot -RepoRoot $script:RepoRoot
    Assert-True ($got -eq $script:data) "resolved [$got]"
}

Test-Case 'an invalid -Root is still an error, without asking' {
    $script:interactive = $true
    function Read-TerrasmashChoice { param([string]$Current) throw 'asked' }
    $err = ''
    try { $null = Resolve-TerrasmashRoot -Root 'C:\bad|path' -RepoRoot $script:RepoRoot } catch { $err = $_.Exception.Message }
    Assert-True ($err -like 'Invalid data path*') "error was [$err]"
}

# --- -Clean cut short ---

Test-Case 'a -Clean that cannot delete a busy file leaves no extraction marker' {
    # The functions are read out of Build-MeleeCore.ps1: running the script would build.
    $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $repoScripts 'native\Build-MeleeCore.ps1'), [ref]$null, [ref]$null)
    foreach ($name in @('Remove-NativeBuild', 'Test-ExtractedOk')) {
        $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true)
        . ([scriptblock]::Create($fn.Extent.Text))
    }
    $script:ExtractMarker = '.terrasmash-extracted'
    $winlibs = Join-Path $script:data 'toolchain\winlibs'
    $python = Join-Path $script:data 'toolchain\python'
    foreach ($dir in @($winlibs, $python)) { Write-TestFile (Join-Path $dir '.terrasmash-extracted') 'id' }
    $locked = Join-Path $winlibs 'mingw64\locked.bin'
    Write-TestFile $locked
    $held = [System.IO.File]::Open($locked, 'Open', 'Read', 'None')
    $err = ''
    try { Remove-NativeBuild -WorkRoot $script:data -DataRoot $script:data -Everything } catch { $err = $_.Exception.Message } finally { $held.Dispose() }
    Assert-True ($err -like "STOP:*in use*$winlibs*") "error was [$err]"
    Assert-True (-not (Test-ExtractedOk $winlibs 'id')) 'winlibs still counts as extracted'
    Assert-True (-not (Test-ExtractedOk $python 'id')) 'python still counts as extracted'
    Remove-NativeBuild -WorkRoot $script:data -DataRoot $script:data -Everything
    Assert-True (-not (Test-Path -LiteralPath $winlibs)) 'the second -Clean did not finish'
}

# --- a .tmod changed from outside ---

Test-Case 'step 4 packs again when the .tmod is not the one it made' {
    # The real Build-Terrasmash.ps1 in a copy, with tModLoader and the SDK replaced at the end of the
    # helper it loads. The stand-in "SDK" is a .cmd that writes the .tmod.
    $box = Join-Path $script:data 'repo'
    $mods = Join-Path $script:data 'mods'
    foreach ($rel in @('Build-Terrasmash.ps1', 'common\TModLoaderInstall.ps1', 'common\TerrasmashRoot.ps1', 'common\SetupTools.ps1')) {
        Write-TestFile (Join-Path $box "scripts\$rel") ([System.IO.File]::ReadAllText((Join-Path $repoScripts $rel)))
    }
    Write-TestFile (Join-Path $box 'source\MeleeTerraria.csproj') '<Project />'
    Write-TestFile (Join-Path $script:data 'tml\tMLMod.targets') '<Project><Target Name="BuildMod" /></Project>'
    [System.IO.Directory]::CreateDirectory($mods) | Out-Null
    $tmod = Join-Path $mods 'MeleeTerraria.tmod'
    $sdk = Join-Path $script:data 'sdk.cmd'
    Write-TestFile $sdk "@echo off`r`necho packed> `"$tmod`"`r`nexit /b 0`r`n"
    [System.IO.File]::AppendAllText((Join-Path $box 'scripts\common\TModLoaderInstall.ps1'), @"

function Test-TModLoaderRunning { return @() }
function Get-TModLoaderInstall { return [pscustomobject]@{ Root = '$script:data\tml'; DotNet = '$script:data\tml\dotnet.exe'; Targets = '$script:data\tml\tMLMod.targets'; ModsDir = '$mods' } }
function Get-DotNetSdk { param([string]`$BundledExe) return '$sdk' }
function Get-DotNetSdkNote { param([string]`$Exe) return `$null }
"@)
    function Invoke-Step4 {
        $out = @(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $box 'scripts\Build-Terrasmash.ps1') -SkipIfCurrent -DataRoot $script:data) -join "`n"
        Assert-True ($LASTEXITCODE -eq 0) "Build-Terrasmash exit $LASTEXITCODE : $out"
        return $out
    }
    Assert-True ((Invoke-Step4) -notlike '*Already done*') 'the first run did not build'
    Assert-True ((Invoke-Step4) -like '*Already done*') 'the second run built again'
    [System.IO.File]::WriteAllText($tmod, 'another version copied on top')
    Assert-True ((Invoke-Step4) -notlike '*Already done*') 'a replaced .tmod was accepted'
    [System.IO.File]::WriteAllText($tmod, '')
    Assert-True ((Invoke-Step4) -notlike '*Already done*') 'a truncated .tmod was accepted'
    $stampFile = Join-Path $script:data 'build\mod-fingerprint.txt'
    [System.IO.File]::WriteAllText($stampFile, ([System.IO.File]::ReadAllLines($stampFile))[0] + "`n")
    Assert-True ((Invoke-Step4) -notlike '*Already done*') 'an old stamp without the hash was accepted'
    Assert-True ((Invoke-Step4) -like '*Already done*') 'the rebuilt .tmod was not recorded'
}

Test-Case 'the pose files are found in the Scripts folder next to HSDRaw.dll' {
    # The layout of HSDLib's release zip, unpacked by hand and passed with -HsdRaw.
    $unpacked = Join-Path $script:sandbox 'unpacked zip'
    $dll = Join-Path $unpacked 'HSDRaw.dll'
    Write-TestFile $dll
    Assert-True ($null -eq (Find-HsdScripts $dll)) 'found pose files that are not there'
    Write-TestFile (Join-Path $unpacked 'Scripts\command_fighter.yml')
    Assert-True ($null -eq (Find-HsdScripts $dll)) 'half of the pose files was accepted'
    Write-TestFile (Join-Path $unpacked 'Scripts\command_controls.yml')
    Assert-True ((Find-HsdScripts $dll) -eq (Join-Path $unpacked 'Scripts')) 'the Scripts folder next to HSDRaw.dll was not found'
}

# --- the disc path typed at the question ---

function New-TestImage {
    # Eight bytes are all Setup reads of an image: the id GALE01 and the version byte 2.
    param([string]$Path)
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path)) | Out-Null
    [System.IO.File]::WriteAllBytes($Path, [byte[]]([System.Text.Encoding]::ASCII.GetBytes('GALE01') + @(0, 2)))
}

Test-Case 'a first run without -Iso extracts the English audio from the image typed at the question' {
    $image = Join-Path $script:sandbox 'typed disc\melee.iso'
    New-TestImage $image
    Write-TestFile (Join-Path $script:RepoRoot 'source\tools\extract_iso.py')
    $script:interactive = $true
    $script:AllowOddSize = $true
    $script:SkipDll = $true
    $script:SkipMod = $true
    $script:NoDownload = $true
    $script:asked = 0
    $script:audioImage = $null
    function Read-Host { param($Prompt) $script:asked++; return ('"' + $image + '"') }
    function Invoke-PythonText {
        param($Python, $Arguments)
        Write-TestFile (Join-Path $Arguments[2] 'PlCo.dat')
        Write-TestFile (Join-Path $Arguments[2] 'main.dol')
        return 'ok'
    }
    function Invoke-Python {
        param($Python, $Arguments)
        if ($Arguments[0] -like '*extract_audio_us.py') {
            $script:audioImage = $Arguments[[array]::IndexOf($Arguments, '--iso') + 1]
            Write-StandInAudio
        }
    }
    $r = Invoke-SetupCapture
    Assert-True ($script:asked -eq 1) "asked $($script:asked) times; code $($r.Code), error [$($r.Error)]"
    Assert-True ($script:audioImage -eq $image) "audio extracted from [$($script:audioImage)]; error [$($r.Error)]; screen: $($r.Screen)"
    Assert-True (@($r.Screen -split "`n" | Where-Object { $_ -like 'Ready: *English audio*' }).Count -eq 1) $r.Screen
}

# --- -SkipMod without tModLoader ---

Test-Case 'with -SkipMod and no tModLoader, step 3 still finds the .NET SDK' {
    $script:hasTml = $false
    $script:SkipMod = $true
    $script:SkipDll = $true
    Set-Extracted
    $script:HsdRaw = Join-Path $script:sandbox 'hsd\HSDRaw.dll'
    Write-TestFile $script:HsdRaw
    $script:built = 0
    function Get-DotNetSdkNote { param([string]$Exe) return $null }
    function Build-Converter { param($Sdk, $Csproj, $Hsd, $DataRoot) $script:built++; return 'converter.dll' }
    function Invoke-Tool { param($Runner, $Dll, $Arguments) }
    $r = Invoke-SetupCapture
    Assert-True ($r.Screen -notlike '*the .NET SDK*') $r.Screen
    Assert-True ($script:built -gt 0) "no converter was built: $($r.Screen)"
}

# --- the item, Kirby copy and chain link models ---

Test-Case 'models without the item, Kirby copy and link files are not done, and the models step makes them' {
    $models = Join-Path $script:data 'models'
    foreach ($rel in @('Mr\PlMrNr.mtbm', 'effects\EfCoData\effects.json')) { Write-TestFile (Join-Path $models $rel) }
    Assert-True ((Get-MissingOutputs $script:data 'models' @(Get-ExpectedOutputs 'models')).Count -gt 0) 'a fighter and the common effects were taken for the whole conversion'

    $script:SkipDll = $true
    $script:SkipMod = $true
    $script:NoDownload = $true
    Set-Extracted
    $script:HsdRaw = Join-Path $script:sandbox 'hsd\HSDRaw.dll'
    Write-TestFile $script:HsdRaw
    $script:modes = New-Object System.Collections.Generic.List[string]
    $script:makeArticles = $false
    function Get-DotNetSdkNote { param([string]$Exe) return $null }
    function Build-Converter { param($Sdk, $Csproj, $Hsd, $DataRoot) return [System.IO.Path]::GetFileNameWithoutExtension($Csproj) }
    function Invoke-Tool {
        # The stand-in converter: the fighter, effect, platform and hat files, and with --articles the rest.
        param($Runner, $Dll, $Arguments)
        if ($Dll -ne 'MeleeModelConvert') { return }
        $script:modes.Add([string]$Arguments[0])
        $articles = '^(ItCo\\|Pe\\PlPe_art1_face|Kb\\PlKbCp.._art|Ss\\PlSs_art4|convert_report_articles)|_spec'
        foreach ($rel in (Get-ModelLayoutExpected)) {
            $isArticle = $rel -match $articles
            if (($Arguments[0] -eq '--articles' -and $isArticle -and $script:makeArticles) -or ($Arguments[0] -ne '--articles' -and -not $isArticle)) {
                Write-TestFile (Join-Path $models $rel)
            }
        }
    }
    # A converter run that leaves them out is named, and not stamped as done.
    Remove-Item -LiteralPath $models -Recurse -Force
    $r = Invoke-SetupCapture
    Assert-True ($script:modes -contains '--articles') "converter modes run: $($script:modes -join ' ')"
    Assert-True ($r.Screen -like '*expected models files are missing*ItCo_art6*') $r.Screen
    Assert-True (-not (Read-Stamp $script:data 'models.txt')) 'the models were stamped as done'
    $script:makeArticles = $true
    $r = Invoke-SetupCapture
    Assert-True ([bool](Read-Stamp $script:data 'models.txt')) "not stamped: $($r.Screen)"
}

# --- a converted file that disappears ---

function Set-StandInConverters {
    # Step 3 with stand-in converters that write the expected files of their group, one more file that is in no
    # list but theirs, and note that they ran. $script:leftOut names one file a converter "forgets".
    $script:ran = New-Object System.Collections.Generic.List[string]
    $script:leftOut = ''
    $script:interactive = $false
    $script:SkipDll = $true
    $script:SkipMod = $true
    $script:NoDownload = $true
    $image = Join-Path $script:sandbox 'img\melee.iso'
    Write-TestFile $image
    Set-Extracted
    Write-TestFile (Join-Path $script:data 'build\stamps\extract.txt') "$image|1|2"
    $script:HsdRaw = Join-Path $script:sandbox 'hsd2\HSDRaw.dll'
    Write-TestFile $script:HsdRaw
    foreach ($yml in 'command_fighter.yml', 'command_controls.yml') { Write-TestFile (Join-Path $script:sandbox "hsd2\Scripts\$yml") }
}

function Write-StandInOutputs {
    param([string]$Name)
    foreach ($rel in @(Get-ExpectedOutputs $Name 'poses') + @("tex\fnv\extra_$Name.png")) {
        if ("$Name\$rel" -ne $script:leftOut) { Write-TestFile (Join-Path $script:data "$Name\$rel") }
    }
}

function Invoke-WithStandIns {
    function Get-DotNetSdkNote { param([string]$Exe) return $null }
    function Build-Converter { param($Sdk, $Csproj, $Hsd, $DataRoot) return [System.IO.Path]::GetFileNameWithoutExtension($Csproj) }
    function Invoke-Tool {
        param($Runner, $Dll, $Arguments)
        $group = @{ CssConvert = 'css'; HudConvert = 'hud'; SssConvert = 'sss'; ResultConvert = 'results'; MeleeModelConvert = 'models' }[$Dll]
        if (-not $script:ran.Contains($group)) { $script:ran.Add($group) }
        Write-StandInOutputs $group
    }
    function Invoke-Python {
        param($Python, $Arguments)
        if ($Arguments[0] -like '*extract_audio_us.py') { $script:ran.Add('audio'); Write-StandInAudio }
    }
    $script:ran.Clear()
    return (Invoke-SetupCapture)
}

Test-Case 'a deleted output of each converter is made again, and only that converter runs' {
    Set-StandInConverters
    $r = Invoke-WithStandIns
    Assert-True (($script:ran -join ' ') -eq 'audio css hud sss models results') "first run: $($script:ran -join ' '); $($r.Screen)"
    $r = Invoke-WithStandIns
    Assert-True ($script:ran.Count -eq 0) "second run converted again: $($script:ran -join ' '); $($r.Screen)"
    $cases = @(
        @{ Group = 'css'; File = 'css\screen\portrait\5.png' }
        @{ Group = 'css'; File = 'css\tex\fnv\extra_css.png' }
        @{ Group = 'hud'; File = 'hud\hud_layout.json' }
        @{ Group = 'sss'; File = 'sss\stage_select.json' }
        @{ Group = 'results'; File = 'results\poses\Mr.mtra' }
        @{ Group = 'models'; File = 'models\Zd\PlZdNr.mtbm' }
        @{ Group = 'models'; File = 'models\Co\PlCo_rebirth.mtbm' }
        @{ Group = 'models'; File = 'models\Kb\PlKbCpMr_hat.mtbm' }
        @{ Group = 'models'; File = 'models\Kb\PlKbCpSs_art0.mtbm' }
        @{ Group = 'models'; File = 'models\tex\fnv\extra_models.png' }
        @{ Group = 'audio'; File = 'audio_us\audio\us\mario.ssm' }
    )
    foreach ($case in $cases) {
        $path = Join-Path $script:data $case.File
        Assert-True (Test-Path -LiteralPath $path) "$($case.File) was never there"
        [System.IO.File]::Delete($path)
        $r = Invoke-WithStandIns
        Assert-True (($script:ran -join ' ') -eq $case.Group) "$($case.File): ran [$($script:ran -join ' ')]; $($r.Screen)"
        Assert-True (Test-Path -LiteralPath $path) "$($case.File) was not made again"
        Assert-True ($r.Screen -like "*files of the $($case.Group) conversion are missing*" -or $case.Group -eq 'audio') "no note for $($case.File): $($r.Screen)"
    }
}

Test-Case 'a converter that leaves an expected file out is not reported as ready' {
    Set-StandInConverters
    $script:leftOut = 'css\screen\portrait\5.png'
    $r = Invoke-WithStandIns
    Assert-True ($r.Code -eq 3) "code $($r.Code), error [$($r.Error)]"
    Assert-True ($r.Screen -like '*expected css files are missing*portrait\5.png*') $r.Screen
    Assert-True (-not (Read-Stamp $script:data 'css.txt')) 'css was stamped as done'
    Assert-True (@($r.Screen -split "`n" | Where-Object { $_ -like 'Ready: *character select screen*' }).Count -eq 0) $r.Screen
}

# --- the smaller findings of the review ---

Test-Case 'a 64-bit 8.x SDK is chosen over a 32-bit or a newer-only one found earlier' {
    $x86 = Join-Path ${env:ProgramFiles(x86)} 'dotnet\dotnet.exe'
    $script:sdks = @{ $x86 = '8.0.100'; 'C:\nine\dotnet.exe' = '9.0.100'; 'C:\eight\dotnet.exe' = '8.0.200' }
    function Get-DotNetCandidates { param([string]$BundledExe) return @($x86, 'C:\nine\dotnet.exe', 'C:\eight\dotnet.exe') }
    function Get-DotNetSdkVersions { param([string]$Exe) return @([version]$script:sdks[$Exe]) }
    $got = & $script:realGetDotNetSdk ''
    Assert-True ($got -eq 'C:\eight\dotnet.exe') "chosen: $got"
}

Test-Case 'tModLoader.targets of another install is rewritten' {
    $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $repoScripts 'Build-Terrasmash.ps1'), [ref]$null, [ref]$null)
    $fn = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Ensure-PlayerTargets' }, $true)
    . ([scriptblock]::Create($fn.Extent.Text))
    $old = Join-Path $script:sandbox 'old\tMLMod.targets'
    $new = Join-Path $script:sandbox 'new & two\tMLMod.targets'
    foreach ($path in $old, $new) { Write-TestFile $path '<Target Name="BuildMod" />' }
    $file = Join-Path $script:sandbox 'targets\tModLoader.targets'
    Ensure-PlayerTargets $file $old
    Ensure-PlayerTargets $file $new
    $text = [System.IO.File]::ReadAllText($file)
    Assert-True ($text.Contains("Project=`"$($new.Replace('&', '&amp;'))`"")) $text
}

Test-Case 'a chosen folder without room is asked for again' {
    $script:interactive = $true
    $full = Join-Path $script:sandbox 'full-drive'
    $good = Join-Path $script:sandbox 'good-drive'
    $script:answers = New-Object System.Collections.Generic.Queue[string]
    $script:answers.Enqueue($full)
    $script:answers.Enqueue($good)
    function Read-TerrasmashChoice { param([string]$Current) return $script:answers.Dequeue() }
    function Initialize-TerrasmashRoot { param($Full, $RepoRoot) if ($Full -like '*full-drive') { throw 'Not enough free space' } }
    $got = Resolve-TerrasmashRoot -ChangeRoot -RepoRoot $script:RepoRoot
    Assert-True ($got -eq $good) "got: $got"
}

# --- the engine build script (its functions and lines, without running it) ---

$script:nativeAst = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $repoScripts 'native\Build-MeleeCore.ps1'), [ref]$null, [ref]$null)

Test-Case 'on PATH the pinned compiler wins over the folder of the player''s Python, which keeps its python' {
    $line = $script:nativeAst.Find({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
            $n.Left.Extent.Text -eq '$env:PATH' -and $n.Right.Extent.Text -like '*$pyDirOnPath*' }, $true)
    Assert-True ($line) 'the PATH line of the build was not found'
    $bin = Join-Path $script:sandbox 'winlibs\bin'
    $pyDirOnPath = Join-Path $script:sandbox 'msys\bin'
    foreach ($file in "$bin\ts-probe-tool.cmd", "$pyDirOnPath\ts-probe-tool.cmd", "$pyDirOnPath\ts-probe-python.cmd") { Write-TestFile $file }
    $saved = $env:PATH
    try {
        . ([scriptblock]::Create($line.Extent.Text))
        $tool = (Get-Command ts-probe-tool.cmd).Source
        $python = (Get-Command ts-probe-python.cmd).Source
    } finally { $env:PATH = $saved }
    Assert-True ($tool -eq "$bin\ts-probe-tool.cmd") "tool: $tool"
    Assert-True ($python -eq "$pyDirOnPath\ts-probe-python.cmd") "python: $python"
}

Test-Case 'a damaged saved download of the engine build is fetched again' {
    foreach ($name in 'Save-GoodZip', 'Save-PinnedArchive') {
        $fn = $script:nativeAst.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true)
        . ([scriptblock]::Create($fn.Extent.Text))
    }
    function Assert-ShaPin { param($Sha, $Label) return $Sha }
    function Test-ZipMagic { param($Path) return $true }
    function Test-PinnedFile { param($Path, $Sha, $Size) return ([System.IO.File]::ReadAllText($Path) -eq 'good') }
    function Get-Sha256File { param($Path) return 'hash' }
    function Write-BuildLog { param($Message) }
    function Receive-Url { param($Url, $Dest) [System.IO.File]::WriteAllText($Dest, 'good') }
    foreach ($case in 'zip', 'archive') {
        $dest = Join-Path $script:sandbox "downloads\$case.zip"
        Write-TestFile $dest 'damaged'
        if ($case -eq 'zip') { Save-GoodZip -Url 'u' -Dest $dest -Sha 's' -Size 4 -ReuseLog 'r' -BadPinMessage 'bad' }
        else { Save-PinnedArchive -Url 'u' -Dest $dest -Sha 's' -Label 'l' }
        Assert-True ([System.IO.File]::ReadAllText($dest) -eq 'good') "$case was not replaced"
    }
}

# --- a wrong image typed at the question ---

function Invoke-DiscQuestion {
    # Resolve-DiscImage with the answers given in order (the last one repeats).
    param([string[]]$Answers, [string]$Given = '')
    $script:answers = $Answers
    $script:asked = 0
    $script:screen = New-Object System.Collections.Generic.List[string]
    function Write-Step { param([string]$Message) $script:screen.Add($Message) }
    function Read-Host { param($Prompt) $script:asked++; return $script:answers[[Math]::Min($script:asked, $script:answers.Count) - 1] }
    $path = $null
    $err = ''
    try { $path = (Resolve-DiscImage $Given).Path } catch { $err = $_.Exception.Message }
    return @{ Path = $path; Error = $err; Asked = $script:asked; Screen = ($script:screen -join "`n") }
}

Test-Case 'a wrong image typed at the question shows why and is asked again' {
    $dir = Join-Path $script:sandbox 'typed wrong'
    $good = Join-Path $dir 'good.iso'
    New-TestImage $good
    $packed = Join-Path $dir 'melee.rvz'
    Write-TestFile $packed
    $other = Join-Path $dir 'other.iso'
    Write-TestFile $other 'GZLE01xx'
    $script:interactive = $true
    $script:AllowOddSize = $true
    $r = Invoke-DiscQuestion @((Join-Path $dir 'no-such.iso'), $packed, $other, 'C:\bad|path.iso', $good)
    Assert-True ($r.Path -eq $good) "got [$($r.Path)] after $($r.Asked), error [$($r.Error)]"
    Assert-True ($r.Asked -eq 5) "asked $($r.Asked) times"
    foreach ($why in 'Cannot find the image', 'is compressed', 'not GALE01') { Assert-True ($r.Screen.Contains($why)) "[$why] not shown: $($r.Screen)" }
}

Test-Case 'the image question gives up after 5 more tries with the last reason' {
    $script:interactive = $true
    $r = Invoke-DiscQuestion @((Join-Path $script:sandbox 'no-such.iso'))
    Assert-True ($r.Asked -eq 6) "asked $($r.Asked) times"
    Assert-True ($r.Error -like 'Cannot find the image*') $r.Error
}

Test-Case 'a wrong -Iso, or no console, is still an error at once' {
    $script:interactive = $true
    $r = Invoke-DiscQuestion @('x') -Given (Join-Path $script:sandbox 'no-such.iso')
    Assert-True ($r.Asked -eq 0 -and $r.Error -like 'Cannot find the image*') "asked $($r.Asked), error [$($r.Error)]"
    $script:interactive = $false
    $r = Invoke-DiscQuestion @('x')
    Assert-True ($r.Asked -eq 0 -and $r.Error -like 'Pass -Iso*') "asked $($r.Asked), error [$($r.Error)]"
}

Test-Case 'an invalid answer after a folder without room does not try that folder again' {
    $script:interactive = $true
    $full = Join-Path $script:sandbox 'full-drive'
    $good = Join-Path $script:sandbox 'good-drive'
    $script:answers = New-Object System.Collections.Generic.Queue[string]
    foreach ($a in $full, 'C:\bad|path', $good) { $script:answers.Enqueue($a) }
    $script:tried = New-Object System.Collections.Generic.List[string]
    $script:screen = New-Object System.Collections.Generic.List[string]
    function Read-TerrasmashChoice { param([string]$Current) return $script:answers.Dequeue() }
    function Write-TerrasmashHost { param([string]$Message) $script:screen.Add($Message) }
    function Initialize-TerrasmashRoot { param($Full, $RepoRoot) $script:tried.Add($Full); if ($Full -like '*full-drive') { throw 'Not enough free space' } }
    $got = Resolve-TerrasmashRoot -ChangeRoot -RepoRoot $script:RepoRoot
    Assert-True ($got -eq $good) "got: $got"
    Assert-True ($script:tried.Count -eq 2) "tried: $($script:tried -join ', ')"
    Assert-True (($script:screen -join "`n").Contains('Invalid data path: C:\bad|path')) ($script:screen -join "`n")
    # Only invalid answers: it gives up.
    $script:answers.Enqueue($full)
    foreach ($i in 1..5) { $script:answers.Enqueue('C:\bad|path') }
    $script:tried.Clear()
    $err = ''
    try { $null = Resolve-TerrasmashRoot -ChangeRoot -RepoRoot $script:RepoRoot } catch { $err = $_.Exception.Message }
    Assert-True ($err -like 'Invalid data path*' -and $script:tried.Count -eq 1 -and $script:answers.Count -eq 0) "error [$err], tried $($script:tried.Count), left $($script:answers.Count)"
}

Test-Case 'a temporary file that stays held does not hide why the replace failed' {
    $probe = Join-Path $script:sandbox 'probe\held.py'
    Write-TestFile $probe @'
import sys
sys.path.insert(0, sys.argv[1])
import bridge_tools

def held(what):
    def fail(*args):
        raise PermissionError(what)
    return fail

bridge_tools.os.replace = held("replace held")
bridge_tools.os.remove = held("remove held")
try:
    bridge_tools.replace_when_free("t", "p", attempts=2, pause=0)
except PermissionError as error:
    print(error)
'@
    $python = & $script:realFindPython
    $out = [string](& $python.File @($python.Pre + @('-I', '-B', $probe, (Join-Path $repoScripts 'native'))))
    Assert-True ($out -eq 'replace held') "got [$out]"
}

Test-Case 'the article models read PlPe.dat once for the eight turnip faces' {
    # A source check: the conversion itself needs the player's disc.
    $code = [System.IO.File]::ReadAllText((Join-Path (Split-Path -Parent $repoScripts) 'source\tools\model_convert\Articles.cs'))
    $face = [regex]::Match($code, '(?s)static void TurnipFace\(.*?\n  \}').Value
    Assert-True ($face -and $face -notmatch 'new HSDRawFile') 'TurnipFace opens the file again for every face'
    Assert-True ($code -notmatch 'joint\.Length == 0x14') 'the dead test joint.Length == 0x14 is still there'
}

Test-Case 'a download cut off in the middle says to run the bat again, and keeps the partial file' {
    $fn = $script:nativeAst.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Receive-Url' }, $true)
    . ([scriptblock]::Create($fn.Extent.Text))
    function Write-BuildLog { param($Message) }
    # A local server that announces 1000000 bytes, sends a few and drops the connection.
    $listener = New-Object System.Net.Sockets.TcpListener ([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $server = [powershell]::Create().AddScript({
        param($listener)
        $client = $listener.AcceptTcpClient()
        $stream = $client.GetStream()
        $null = $stream.Read((New-Object byte[] 4096), 0, 4096)
        $head = [System.Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK`r`nContent-Length: 1000000`r`n`r`n" + ('x' * 1000))
        $stream.Write($head, 0, $head.Length)
        $stream.Flush()
        Start-Sleep -Milliseconds 300
        $client.Client.LingerState = New-Object System.Net.Sockets.LingerOption ($true, 0)
        $client.Client.Close()
    }).AddArgument($listener)
    $run = $server.BeginInvoke()
    $dest = Join-Path $script:sandbox 'downloads\cut.partial'
    [System.IO.Directory]::CreateDirectory((Split-Path -Parent $dest)) | Out-Null
    $err = ''
    try { Receive-Url -Url ("http://127.0.0.1:{0}/a.zip" -f $listener.LocalEndpoint.Port) -Dest $dest }
    catch { $err = $_.Exception.Message }
    finally { $null = $server.EndInvoke($run); $server.Dispose(); $listener.Stop() }
    Assert-True ($err -like 'STOP: the download was interrupted*Run the bat again*') "error [$err]"
    Assert-True (Test-Path -LiteralPath $dest) 'the partial file is gone'
}

Test-Case 'a fresh download that does not match the pin says that running again downloads it again' {
    foreach ($name in 'Save-GoodZip', 'Save-PinnedArchive') {
        $fn = $script:nativeAst.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true)
        . ([scriptblock]::Create($fn.Extent.Text))
    }
    function Assert-ShaPin { param($Sha, $Label) return $Sha }
    function Test-ZipMagic { param($Path) return $true }
    function Test-PinnedFile { param($Path, $Sha, $Size) return $false }
    function Write-BuildLog { param($Message) }
    function Receive-Url { param($Url, $Dest) [System.IO.File]::WriteAllText($Dest, 'wrong') }
    $dest = Join-Path $script:sandbox 'downloads\wrong.zip'
    [System.IO.Directory]::CreateDirectory((Split-Path -Parent $dest)) | Out-Null
    foreach ($case in 'zip', 'archive') {
        $err = ''
        try {
            if ($case -eq 'zip') { Save-GoodZip -Url 'u' -Dest $dest -Sha 's' -Size 4 -ReuseLog 'r' -BadPinMessage 'bad.' }
            else { Save-PinnedArchive -Url 'u' -Dest $dest -Sha 's' -Label 'l' }
        } catch { $err = $_.Exception.Message }
        Assert-True ($err -like 'STOP: *Run the bat again to download it again*') "$case error [$err]"
    }
}

# --- end ---
if ($null -ne $savedHsd) { $env:TERRASMASH_HSDRAW = $savedHsd }
Remove-Item -LiteralPath $script:sandbox -Recurse -Force -ErrorAction SilentlyContinue
Write-Host ("Test-SetupChecks: {0} passed, {1} failed" -f $script:passed, $script:failed)
if ($script:failed -gt 0) { exit 1 }
exit 0
