# SPDX-License-Identifier: GPL-3.0-or-later
# Player data root. Same rules as the publish contract.
# If scripts\common\TerrasmashRoot.ps1 was dot-sourced first and defined
# Get-TerrasmashRoot, that function is the one Build-MeleeCore calls.
# This file supplies the inline copy used when the shared helper is absent.

function Get-TerrasmashDefaultRoot {
    return (Join-Path $env:USERPROFILE "Documents\My Games\Terraria\tModLoader\Terrasmash")
}

function Get-TerrasmashPointerPath {
    return (Join-Path $env:USERPROFILE "Documents\My Games\Terraria\tModLoader\Terrasmash.root.txt")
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
    $dlg.Description = "Carpeta de datos de Terrasmash"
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
        Write-Host "Carpeta de datos de Terrasmash."
        Write-Host "  Enter = la predeterminada:"
        Write-Host "  $DefaultRoot"
        Write-Host "  Escribe una ruta absoluta, o * para abrir el selector de carpetas."
        $answer = Read-Host "Ruta"
        if ([string]::IsNullOrWhiteSpace($answer)) { return $DefaultRoot }
        $answer = $answer.Trim().Trim('"')
        if ($answer -eq "*") {
            try {
                $picked = Show-TerrasmashFolderPicker -Initial $DefaultRoot
            } catch {
                Write-Host "No se pudo abrir el selector. Escribe la ruta."
                continue
            }
            if ($picked) { return $picked }
            Write-Host "Selector cancelado."
            continue
        }
        try {
            if (-not [System.IO.Path]::IsPathRooted($answer)) {
                Write-Host "Usa una ruta absoluta, por ejemplo D:\Terrasmash."
                continue
            }
            return [System.IO.Path]::GetFullPath($answer)
        } catch {
            Write-Host "Esa ruta no es valida."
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
            throw "PARADA: -Root no es una ruta valida."
        }
    } elseif (-not $ChangeRoot) {
        $chosen = Read-TerrasmashPointer
    }
    if (-not $chosen) {
        $redirected = $false
        try { $redirected = [Console]::IsInputRedirected } catch { $redirected = $false }
        if ($redirected -and -not $ChangeRoot) {
            $chosen = $defaultRoot
            Write-Host "Sin consola interactiva: uso la carpeta predeterminada."
            Write-Host $chosen
        } else {
            $chosen = Read-TerrasmashChoice -DefaultRoot $defaultRoot
        }
    }
    if (Test-TerrasmashInsideRepo -Path $chosen -RepoRoot $RepoRoot) {
        throw "PARADA: la carpeta de datos tiene que estar fuera del codigo fuente. Elige otra con -ChangeRoot."
    }
    return $chosen
}

function Ensure-TerrasmashWritable {
    param(
        [Parameter(Mandatory)][string]$Path,
        [string[]]$Subdirs,
        [int64]$MinFreeBytes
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
            throw "PARADA: no puedo escribir en $dir. Elige otra carpeta con -ChangeRoot."
        }
    }
    try {
        $rootPath = [System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($Path))
        $drive = New-Object System.IO.DriveInfo $rootPath
        $free = [int64]$drive.AvailableFreeSpace
    } catch {
        throw "PARADA: no pude medir el espacio libre en esa carpeta. Elige una unidad local con -ChangeRoot."
    }
    if ($free -lt $MinFreeBytes) {
        $needGb = "{0:N1}" -f ($MinFreeBytes / 1GB)
        $haveGb = "{0:N1}" -f ($free / 1GB)
        throw "PARADA: no hay espacio libre suficiente. Hacen falta unos $needGb GB y hay $haveGb GB. Esa cifra no esta medida en una build limpia; es un margen. Libera espacio o elige otro disco con -ChangeRoot."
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
