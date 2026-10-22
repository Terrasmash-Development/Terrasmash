#requires -Version 5.1
# Builds source\ into MeleeTerraria.tmod with tModLoader's bundled dotnet and the BuildMod target
# (install tMLMod.targets). Does not edit enabled.json. Refuses while tModLoader is running.
# The compile copy is <data>\build\MeleeTerraria so -build names the mod MeleeTerraria. Its tModLoader.targets is <data>\build\tModLoader.targets.
# Generated *.g.cs under <data>\build\generated are copied on top. Nothing is written under ModSources or %TEMP%.

param(
    [switch]$Rebuild,
    [switch]$SkipIfCurrent,
    [string]$Source,
    [string]$DataRoot
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common\TModLoaderInstall.ps1')
. (Join-Path $PSScriptRoot 'common\TerrasmashRoot.ps1')

function Write-Step {
    param([string]$Message)
    Write-Host $Message
}

function Get-BytesOrNull {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    return [System.IO.File]::ReadAllBytes($Path)
}

function Test-SameBytes {
    param($A, $B)
    if ($null -eq $A -and $null -eq $B) { return $true }
    if ($null -eq $A -or $null -eq $B) { return $false }
    if ($A.Length -ne $B.Length) { return $false }
    for ($i = 0; $i -lt $A.Length; $i++) {
        if ($A[$i] -ne $B[$i]) { return $false }
    }
    return $true
}

function Restore-EnabledJson {
    param([string]$Path, $Before)
    $after = Get-BytesOrNull $Path
    if (Test-SameBytes $Before $after) { return }
    if ($null -eq $Before) {
        if ([System.IO.File]::Exists($Path)) { [System.IO.File]::Delete($Path) }
    } else {
        [System.IO.File]::WriteAllBytes($Path, $Before)
    }
    Write-Step 'enabled.json changed during packaging. It was restored to how it was. Enable the mod in the game.'
}

function Test-SkipDirName {
    param([string]$Name)
    switch ($Name.ToLowerInvariant()) {
        'tools' { return $true }
        'docs' { return $true }
        'workflow' { return $true }
        'bin' { return $true }
        'obj' { return $true }
        '.git' { return $true }
        '.vs' { return $true }
        '__pycache__' { return $true }
        default { return $false }
    }
}

function Test-SkipFileName {
    param([string]$Name)
    switch ($Name.ToLowerInvariant()) {
        'modlog.md' { return $true }
        'loop_state.md' { return $true }
        'parity.md' { return $true }
        default { return $false }
    }
}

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

function Test-ModUpToDate {
    # True when the .tmod is there and the code that was packed into it is the code of this checkout.
    param([string]$Tmod, [string]$Fingerprint, [string]$StampFile)
    if (-not (Test-Path -LiteralPath $Tmod)) { return $false }
    if (-not [System.IO.File]::Exists($StampFile)) { return $false }
    return (([System.IO.File]::ReadAllText($StampFile)).Trim() -eq $Fingerprint)
}

function Copy-ModTree {
    param([string]$From, [string]$To)
    $stack = New-Object System.Collections.Stack
    $stack.Push(@($From, $To))
    while ($stack.Count -gt 0) {
        $pair = $stack.Pop()
        $src = $pair[0]
        $dst = $pair[1]
        [System.IO.Directory]::CreateDirectory($dst) | Out-Null
        foreach ($sub in [System.IO.Directory]::GetDirectories($src)) {
            $name = [System.IO.Path]::GetFileName($sub)
            if (Test-SkipDirName $name) { continue }
            $stack.Push(@($sub, (Join-Path $dst $name)))
        }
        foreach ($file in [System.IO.Directory]::GetFiles($src)) {
            $name = [System.IO.Path]::GetFileName($file)
            if (Test-SkipFileName $name) { continue }
            $ext = [System.IO.Path]::GetExtension($file).ToLowerInvariant()
            if ($ext -in @('.dll', '.exe', '.tmod', '.wav', '.hps', '.dat', '.iso', '.bin', '.pdb', '.obj')) { continue }
            $target = Join-Path $dst $name
            [System.IO.File]::Copy($file, $target, $true)
        }
    }
}

function Ensure-PlayerTargets {
    param([string]$TargetsPath, [string]$TmlTargets)
    $write = $true
    if (Test-Path -LiteralPath $TargetsPath) {
        $text = [System.IO.File]::ReadAllText($TargetsPath)
        $m = [regex]::Match($text, 'Import\s+Project="([^"]+)"')
        if ($m.Success -and (Test-Path -LiteralPath $m.Groups[1].Value)) {
            $imported = [System.IO.File]::ReadAllText($m.Groups[1].Value)
            if ($imported -match 'Target\s+Name\s*=\s*"BuildMod"') { $write = $false }
        }
    }
    if (-not $write) { return }
    $dir = [System.IO.Path]::GetDirectoryName($TargetsPath)
    [System.IO.Directory]::CreateDirectory($dir) | Out-Null
    $escaped = $TmlTargets.Replace('&', '&amp;').Replace('<', '&lt;').Replace('"', '&quot;')
    $xml = @"
<Project ToolsVersion="14.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <Import Project="$escaped" />
</Project>
"@
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($TargetsPath, $xml, $utf8)
}

function Get-BuildDataRoot {
    param([string]$Explicit)
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        $full = Get-TerrasmashFullPath $Explicit
        if (-not $full) { throw "Invalid data path: $Explicit" }
    } else {
        $full = Read-TerrasmashPointer
    }
    if (-not (Test-TerrasmashRootAllowed $full)) {
        throw 'That folder cannot be used: it is the tModLoader Mods folder or it is inside ModSources. Choose another one.'
    }
    return $full
}

function Invoke-BuildTerrasmash {
    $repo = Split-Path -Parent $PSScriptRoot
    # $Source is the script parameter. Do not assign $source here: PowerShell names are
    # case-insensitive, so that assignment would hide the parameter for the whole function.
    $tree = $script:Source
    if ([string]::IsNullOrWhiteSpace($tree)) { $tree = Join-Path $repo 'source' }
    $tree = [System.IO.Path]::GetFullPath($tree)
    $csprojName = Join-Path $tree 'MeleeTerraria.csproj'
    if (-not (Test-Path -LiteralPath $csprojName)) {
        throw "MeleeTerraria.csproj is not in $tree"
    }

    $running = @(Test-TModLoaderRunning)
    if ($running.Count -gt 0) {
        throw ("tModLoader is running ({0}). Close it completely, the server too, and run this file again. enabled.json was not touched." -f ($running -join ', '))
    }

    $install = Get-TModLoaderInstall
    $targetsText = [System.IO.File]::ReadAllText($install.Targets)
    if ($targetsText -notmatch 'Target\s+Name\s*=\s*"BuildMod"') {
        throw 'This tModLoader installation does not have the BuildMod target in tMLMod.targets. The mod is not packaged any other way.'
    }

    $data = Get-BuildDataRoot $script:DataRoot
    $dest = [System.IO.Path]::Combine($data, 'build', 'MeleeTerraria')
    $targets = [System.IO.Path]::Combine($data, 'build', 'tModLoader.targets')
    $stamp = [System.IO.Path]::Combine($data, 'build', '.terrasmash-compile-copy.txt')
    $generated = [System.IO.Path]::Combine($data, 'build', 'generated')

    $tmod = Join-Path $install.ModsDir 'MeleeTerraria.tmod'
    $fingerprintFile = [System.IO.Path]::Combine($data, 'build', 'mod-fingerprint.txt')
    $fingerprint = Get-ModFingerprint $tree $generated $install
    if ($SkipIfCurrent -and -not $Rebuild -and (Test-ModUpToDate $tmod $fingerprint $fingerprintFile)) {
        Write-Step "Already done: $tmod was packed from this same code. Step skipped. Use -Rebuild to repeat."
        Write-Step 'Open tModLoader, go to Mods and enable Melee Terraria. This script does not modify enabled.json.'
        return 0
    }

    # The record is deleted before the build and written after it: a build cut off after it wrote the .tmod must not leave a record that matches.
    if ([System.IO.File]::Exists($fingerprintFile)) { [System.IO.File]::Delete($fingerprintFile) }

    if (Test-Path -LiteralPath $tmod) {
        $item = Get-Item -LiteralPath $tmod
        if ($item.IsReadOnly) {
            throw ("{0} is marked read-only. That mark is not removed and the file is not overwritten. Close tModLoader. To replace the mod, remove the mark and run again. enabled.json was not touched." -f $tmod)
        }
    }

    $sdk = Get-DotNetSdk $install.DotNet
    if (-not $sdk) {
        throw ((Get-DotNetSdkReport $install.DotNet) + ' Without the SDK the mod is not packaged: the BuildMod target needs dotnet build and then -eac and -define. Install the .NET 8 SDK (the same net8.0 TargetFramework as tMLMod.targets) and run again.')
    }
    $sdkNote = Get-DotNetSdkNote $sdk
    if ($sdkNote) { Write-Step $sdkNote }

    if (Test-Path -LiteralPath $dest) {
        Remove-Item -LiteralPath $dest -Recurse -Force
    }
    Write-Step "Copying the code to $dest"
    Copy-ModTree $tree $dest
    if (Test-Path -LiteralPath $generated) {
        Write-Step "Adding the generated files from $generated"
        Copy-ModTree $generated $dest
    }
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($stamp)) | Out-Null
    [System.IO.File]::WriteAllText($stamp, "copy of $tree`n", $utf8)
    Ensure-PlayerTargets $targets $install.Targets

    $project = Join-Path $dest 'MeleeTerraria.csproj'
    $enabledPath = Join-Path $install.ModsDir 'enabled.json'
    $enabledBefore = Get-BytesOrNull $enabledPath
    $code = 1
    $dotnetDir = Split-Path -Parent $install.DotNet
    $oldPath = $env:PATH
    try {
        $env:PATH = $dotnetDir + ';' + $env:PATH
        Write-Step "Building with $sdk and tModLoader's BuildMod target."
        Write-Step 'The tModLoader dotnet goes first in PATH so that BuildMod packages with that runtime.'
        # Out-Host: show the build output; it must not become part of this function's return value.
        & $sdk build $project -c Debug --nologo -v m | Out-Host
        $code = $LASTEXITCODE
    } finally {
        $env:PATH = $oldPath
        Restore-EnabledJson $enabledPath $enabledBefore
    }
    if ($code -ne 0) {
        throw "The build exited with code $code."
    }
    if (-not (Test-Path -LiteralPath $tmod)) {
        throw "The build finished but $tmod is missing. Check the tModLoader message above."
    }
    [System.IO.File]::WriteAllText($fingerprintFile, $fingerprint + "`n", $utf8)
    Write-Step ''
    Write-Step "Done: $tmod"
    Write-Step 'Open tModLoader, go to Mods and enable Melee Terraria (the internal name is MeleeTerraria).'
    Write-Step 'This script does not modify enabled.json.'
    return 0
}

try {
    # Keep only the numeric result: any stray output of the function must not decide the exit code.
    $result = @(Invoke-BuildTerrasmash)
    $exitCode = 0
    if ($result.Count -gt 0 -and $result[-1] -is [int]) { $exitCode = $result[-1] }
    exit $exitCode
} catch {
    Write-Host ("ERROR: " + $_.Exception.Message)
    exit 1
}
