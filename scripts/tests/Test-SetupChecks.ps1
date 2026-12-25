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

if (-not (Get-TerrasmashPointerPath).StartsWith($script:sandbox, [System.StringComparison]::OrdinalIgnoreCase)) {
    Write-Host 'FAIL: the pointer file is not redirected into the temporary folder. Nothing was run.'
    exit 1
}

function Write-TestFile {
    param([string]$Path, [string]$Text = 'x')
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Path)) | Out-Null
    [System.IO.File]::WriteAllText($Path, $Text)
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

Test-Case 'no SDK and a mod to build stops before anything is written' {
    $script:sdk = $null
    $script:SkipDisc = $true
    $script:SkipConvert = $true
    $r = Invoke-SetupCapture
    Assert-True ($r.Error -like '*dotnet.microsoft.com*') "error was [$($r.Error)], code $($r.Code)"
    Assert-True (-not (Test-Path -LiteralPath $script:data)) 'the data folder was created'
}

Test-Case 'everything that is missing is reported together' {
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
        $script:Rebuild = $true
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

Test-Case 'a repeat with everything converted does not ask for HSDRaw.dll again' {
    # First run with -HsdRaw, then a plain double click: HSDRaw.dll is not in the data folder.
    Set-Step3
    $token = Read-Stamp $script:data 'extract.txt'
    foreach ($name in @('css', 'hud', 'sss', 'results')) { Write-TestFile (Join-Path $script:data "$name\convert_log.txt") }
    foreach ($rel in @('Mr\PlMrNr.mtbm', 'effects\EfCoData\effects.json')) { Write-TestFile (Join-Path $script:data "models\$rel") }
    foreach ($name in @('css', 'hud', 'sss')) { Write-Stamp $script:data "$name.txt" (Get-ConverterStampValue $name $token) }
    Write-Stamp $script:data 'models.txt' (Get-ModelLayoutStampValue $token)
    Write-Stamp $script:data 'results.txt' (Get-ConverterStampValue 'results' $token 'poses')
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
    foreach ($rel in @('Build-Terrasmash.ps1', 'common\TModLoaderInstall.ps1', 'common\TerrasmashRoot.ps1')) {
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

# --- end ---
if ($null -ne $savedHsd) { $env:TERRASMASH_HSDRAW = $savedHsd }
Remove-Item -LiteralPath $script:sandbox -Recurse -Force -ErrorAction SilentlyContinue
Write-Host ("Test-SetupChecks: {0} passed, {1} failed" -f $script:passed, $script:failed)
if ($script:failed -gt 0) { exit 1 }
exit 0
