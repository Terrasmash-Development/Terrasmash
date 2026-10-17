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
    Write-Step 'enabled.json cambio durante el empaquetado. Lo deje como estaba. Activa el mod en el juego.'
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

function Get-NewestSourceTime {
    param([string]$From)
    $newest = [datetime]::MinValue
    $stack = New-Object System.Collections.Stack
    $stack.Push($From)
    while ($stack.Count -gt 0) {
        $dir = $stack.Pop()
        foreach ($sub in [System.IO.Directory]::GetDirectories($dir)) {
            $name = [System.IO.Path]::GetFileName($sub)
            if (Test-SkipDirName $name) { continue }
            $stack.Push($sub)
        }
        foreach ($file in [System.IO.Directory]::GetFiles($dir)) {
            $name = [System.IO.Path]::GetFileName($file)
            if (Test-SkipFileName $name) { continue }
            $ext = [System.IO.Path]::GetExtension($file).ToLowerInvariant()
            if ($ext -in @('.dll', '.exe', '.tmod', '.wav', '.hps', '.dat', '.iso', '.bin', '.pdb', '.obj')) { continue }
            $when = [System.IO.File]::GetLastWriteTimeUtc($file)
            if ($when -gt $newest) { $newest = $when }
        }
    }
    return $newest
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
        if (-not $full) { throw "Ruta de datos no valida: $Explicit" }
    } else {
        $full = Read-TerrasmashPointer
    }
    if (-not (Test-TerrasmashRootAllowed $full)) {
        throw 'Esa carpeta no sirve: es la carpeta Mods de tModLoader o esta dentro de ModSources. Elige otra.'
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
        throw "No esta MeleeTerraria.csproj en $tree"
    }

    $running = @(Test-TModLoaderRunning)
    if ($running.Count -gt 0) {
        throw ("tModLoader esta en ejecucion ({0}). Cierralo por completo, tambien el servidor, y vuelve a lanzar este archivo. No he tocado enabled.json." -f ($running -join ', '))
    }

    $install = Get-TModLoaderInstall
    $targetsText = [System.IO.File]::ReadAllText($install.Targets)
    if ($targetsText -notmatch 'Target\s+Name\s*=\s*"BuildMod"') {
        throw 'Esta instalacion de tModLoader no tiene el target BuildMod en tMLMod.targets. No empaqueto el mod de otra forma.'
    }

    $data = Get-BuildDataRoot $script:DataRoot
    $dest = [System.IO.Path]::Combine($data, 'build', 'MeleeTerraria')
    $targets = [System.IO.Path]::Combine($data, 'build', 'tModLoader.targets')
    $stamp = [System.IO.Path]::Combine($data, 'build', '.terrasmash-compile-copy.txt')
    $generated = [System.IO.Path]::Combine($data, 'build', 'generated')

    $tmod = Join-Path $install.ModsDir 'MeleeTerraria.tmod'
    if ((Test-Path -LiteralPath $tmod) -and $SkipIfCurrent -and -not $Rebuild) {
        $newest = Get-NewestSourceTime $tree
        if (Test-Path -LiteralPath $generated) {
            $genNewest = Get-NewestSourceTime $generated
            if ($genNewest -gt $newest) { $newest = $genNewest }
        }
        $built = [System.IO.File]::GetLastWriteTimeUtc($tmod)
        if ($built -ge $newest) {
            Write-Step "Ya esta: $tmod es mas reciente que el codigo. Paso omitido. -Rebuild para repetir."
            Write-Step 'Abre tModLoader, entra en Mods y activa Melee Terraria. Este script no modifica enabled.json.'
            return 0
        }
    }

    if (Test-Path -LiteralPath $tmod) {
        $item = Get-Item -LiteralPath $tmod
        if ($item.IsReadOnly) {
            throw ("{0} esta marcado como solo lectura. No le quito esa marca y no lo sobrescribo. Cierra tModLoader. Si quieres reemplazar el mod, quita la marca y vuelve a ejecutar. enabled.json no se ha tocado." -f $tmod)
        }
    }

    $sdk = Get-DotNetSdk $install.DotNet
    if (-not $sdk) {
        throw 'No hay un SDK de .NET 8. El dotnet de tModLoader es solo el runtime. Sin el SDK no empaqueto: el target BuildMod necesita dotnet build y despues -eac y -define. Instala el SDK de .NET 8 (el mismo TargetFramework net8.0 de tMLMod.targets) y vuelve a ejecutar.'
    }

    if (Test-Path -LiteralPath $dest) {
        Remove-Item -LiteralPath $dest -Recurse -Force
    }
    Write-Step "Copio el codigo a $dest"
    Copy-ModTree $tree $dest
    if (Test-Path -LiteralPath $generated) {
        Write-Step "Anado los ficheros generados desde $generated"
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
        Write-Step "Compilo con $sdk y el target BuildMod de tModLoader."
        Write-Step 'El dotnet de tModLoader queda el primero en PATH para que BuildMod empaquete con ese runtime.'
        & $sdk build $project -c Debug --nologo -v m
        $code = $LASTEXITCODE
    } finally {
        $env:PATH = $oldPath
        Restore-EnabledJson $enabledPath $enabledBefore
    }
    if ($code -ne 0) {
        throw "La compilacion salio con codigo $code."
    }
    if (-not (Test-Path -LiteralPath $tmod)) {
        throw "La compilacion termino pero no esta $tmod. Revisa el mensaje de tModLoader encima."
    }
    Write-Step ''
    Write-Step "Listo: $tmod"
    Write-Step 'Abre tModLoader, entra en Mods y activa Melee Terraria (el nombre interno es MeleeTerraria).'
    Write-Step 'Este script no modifica enabled.json.'
    return 0
}

try {
    $exitCode = Invoke-BuildTerrasmash
    exit $exitCode
} catch {
    Write-Host ("ERROR: " + $_.Exception.Message)
    exit 1
}
