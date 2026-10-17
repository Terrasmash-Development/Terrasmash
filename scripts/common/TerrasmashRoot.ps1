#requires -Version 5.1
# SPDX-License-Identifier: GPL-3.0-or-later
# TerrasmashRoot.ps1 — the one helper for the player data root.
# Dot-source it (no param block, so the caller's variables stay intact) or run it:
#   powershell -File scripts\common\TerrasmashRoot.ps1 [-Root <path>] [-ChangeRoot] [-Quiet]
# A direct run prints one line on the success stream: the absolute root. Messages go to the host.
# Rules match the publish contract: pointer file, Enter = default, -Root, -ChangeRoot.

$script:TerrasmashMinFreeBytes = 4294967296
# 4 GiB. The raw disc image is 1459978240 bytes and the extract is the same order of size;
# converter pictures sit on top. A measured minimum from a clean machine is not in the design notes yet.

$script:TerrasmashSubdirs = @(
    'native',
    'files',
    'css',
    'hud',
    'models\mtbm',
    'results',
    'audio_us',
    'sss',
    'toolchain',
    'build'
)

function Get-TerrasmashSaveDir {
    if ([string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
        throw 'USERPROFILE is empty. The pointer file has nowhere fixed to live.'
    }
    return [System.IO.Path]::Combine($env:USERPROFILE, 'Documents', 'My Games', 'Terraria', 'tModLoader')
}

function Get-TerrasmashPointerPath {
    return [System.IO.Path]::Combine((Get-TerrasmashSaveDir), 'Terrasmash.root.txt')
}

function Get-TerrasmashDefaultRoot {
    return [System.IO.Path]::Combine((Get-TerrasmashSaveDir), 'Terrasmash')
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

function Read-TerrasmashPointer {
    # Missing, empty, or not an existing directory -> the default root. Does not create anything.
    $pointer = Get-TerrasmashPointerPath
    $fallback = Get-TerrasmashDefaultRoot
    if (-not [System.IO.File]::Exists($pointer)) { return $fallback }
    $text = [System.IO.File]::ReadAllText($pointer)
    $line = ($text -split "`r`n|`n|`r", 2)[0]
    $full = Get-TerrasmashFullPath $line
    if (-not $full -or -not (Test-TerrasmashRootAllowed $full) -or -not [System.IO.Directory]::Exists($full)) {
        Write-TerrasmashHost "El puntero no es una carpeta valida. Uso la predeterminada."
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

function Test-TerrasmashFreeSpace {
    param([Parameter(Mandatory = $true)][string]$Full)
    $root = [System.IO.Path]::GetPathRoot($Full)
    if ([string]::IsNullOrWhiteSpace($root)) {
        throw 'No puedo ver la unidad de la carpeta de datos.'
    }
    try {
        $drive = New-Object System.IO.DriveInfo ($root)
    } catch {
        throw "No puedo medir el espacio libre en $root."
    }
    if (-not $drive.IsReady) { throw "La unidad $root no esta lista." }
    if ($drive.AvailableFreeSpace -lt $script:TerrasmashMinFreeBytes) {
        throw ("Espacio libre insuficiente en {0}: hay {1} bytes y hacen falta al menos {2} (4 GiB). " +
            "La extraccion del disco ocupa unos 1459978240 bytes, mas las imagenes convertidas.") -f $root, $drive.AvailableFreeSpace, $script:TerrasmashMinFreeBytes
    }
}

function Initialize-TerrasmashRoot {
    param([Parameter(Mandatory = $true)][string]$Full)
    if (-not (Test-TerrasmashRootAllowed $Full)) {
        throw 'Esa carpeta no sirve: es la carpeta Mods de tModLoader o esta dentro de ModSources. Elige otra.'
    }
    try {
        [System.IO.Directory]::CreateDirectory($Full) | Out-Null
    } catch {
        throw "No puedo crear la carpeta de datos: $Full"
    }
    $probe = [System.IO.Path]::Combine($Full, '.__terrasmash_write_test')
    try {
        $utf8 = New-Object System.Text.UTF8Encoding $false
        [System.IO.File]::WriteAllText($probe, 'ok', $utf8)
    } catch {
        throw "No puedo escribir en la carpeta de datos: $Full"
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
            Write-TerrasmashHost 'No se puede abrir la ventana de carpetas. Escribe la ruta.'
            return $null
        }
        Add-Type -AssemblyName System.Windows.Forms
        $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
        $dlg.Description = 'Carpeta de datos de Terrasmash. Si cancelas, escribe la ruta; Enter deja la predeterminada.'
        $dlg.ShowNewFolderButton = $true
        if ($Start -and [System.IO.Directory]::Exists($Start)) { $dlg.SelectedPath = $Start }
        $result = $dlg.ShowDialog()
        if ($result -eq [System.Windows.Forms.DialogResult]::OK -and $dlg.SelectedPath) {
            return $dlg.SelectedPath
        }
    } catch {
        Write-TerrasmashHost 'No se abrio la ventana de carpetas. Escribe la ruta.'
    }
    return $null
}

function Read-TerrasmashChoice {
    param([string]$Current)
    $default = Get-TerrasmashDefaultRoot
    Write-TerrasmashHost ''
    Write-TerrasmashHost 'Carpeta de datos de Terrasmash (DLL, disco extraido, imagenes convertidas).'
    Write-TerrasmashHost "Predeterminada (Enter): $default"
    if ($Current -and $Current -ne $default) {
        Write-TerrasmashHost "Actual: $Current  (escribe actual para conservarla)"
    }
    Write-TerrasmashHost 'Escribe una ruta, o escribe browse para abrir la ventana. Si cancelas la ventana, escribe la ruta; Enter deja la predeterminada.'
    $answer = Read-Host 'Carpeta'
    if ($null -eq $answer) { $answer = '' }
    $answer = $answer.Trim().Trim('"')
    if ($answer -eq '') { return $default }
    if ($answer -eq 'actual' -and $Current) { return $Current }
    if ($answer -eq 'browse' -or $answer -eq '*') {
        $picked = Read-TerrasmashFolderDialog $default
        if ($picked) { return $picked }
        Write-TerrasmashHost 'Escribe la ruta completa. Enter deja la predeterminada.'
        $typed = Read-Host 'Carpeta'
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
        [switch]$Quiet
    )
    if ($Quiet) { $script:TerrasmashQuiet = $true }
    $chosen = $null
    if (-not [string]::IsNullOrWhiteSpace($Root)) {
        $chosen = $Root
    } elseif ($ChangeRoot) {
        $interactive = $true
        try { $interactive = -not [Console]::IsInputRedirected } catch { $interactive = $true }
        if (-not $interactive) {
            throw 'Hace falta -Root <ruta> cuando no hay consola. -ChangeRoot solo pregunta si puedes escribir.'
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
        } else {
            $interactive = $true
            try { $interactive = -not [Console]::IsInputRedirected } catch { $interactive = $true }
            if ($interactive) {
                $chosen = Read-TerrasmashChoice $default
            } else {
                $chosen = $default
            }
        }
    }
    $full = Get-TerrasmashFullPath $chosen
    if (-not $full) { throw "Ruta de datos no valida: $chosen" }
    Initialize-TerrasmashRoot $full
    Set-TerrasmashPointer $full
    Write-TerrasmashHost "Carpeta de datos: $full"
    return $full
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
                if ($i -ge $args.Count) { throw 'Falta la ruta despues de -Root.' }
                $rootArg = [string]$args[$i]
            } elseif ($tok -eq '-ChangeRoot') {
                $change = $true
            } elseif ($tok -eq '-Quiet') {
                $script:TerrasmashQuiet = $true
            } else {
                throw "Argumento desconocido: $tok"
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
