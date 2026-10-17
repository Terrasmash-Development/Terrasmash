# SPDX-License-Identifier: GPL-3.0-or-later
# Port of native/build.sh steps 1-7. Produces the same DLL configuration.
# Step 2b runs gen_msl_tables.py before msl_trig.c, same place as build.sh.
# Dot-source this file. It defines Invoke-MeleeBridge and does not build by itself.
# Windows has no nice(1); md5sum is Get-FileHash. Patch CLIs are called unchanged.

function Convert-FwdPath {
    param([string]$Path)
    if (-not $Path) { return $Path }
    return ($Path -replace '\\', '/')
}

function Format-WinArgs {
    param([string[]]$Items)
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($item in $Items) {
        if ($null -eq $item) { continue }
        $s = [string]$item
        if ($s.Length -eq 0 -or $s.IndexOf(' ') -ge 0 -or $s.IndexOf('"') -ge 0 -or $s.IndexOf("`t") -ge 0) {
            $s = '"' + ($s.Replace('"', '\"')) + '"'
        }
        $out.Add($s)
    }
    return ($out -join ' ')
}

function Get-TextTail {
    param([string]$Text, [int]$Lines)
    if (-not $Text) { return "" }
    $parts = @($Text -split '\r?\n')
    $start = 0
    if ($parts.Count -gt $Lines) { $start = $parts.Count - $Lines }
    $slice = @()
    $i = $start
    while ($i -lt $parts.Count) {
        $slice += $parts[$i]
        $i++
    }
    return ($slice -join "`n")
}

if (-not (Get-Command Write-BuildLog -ErrorAction SilentlyContinue)) {
    function Write-BuildLog {
        param([string]$Message)
        Write-Host $Message
    }
}

function Get-Sha256File {
    param([Parameter(Mandatory)][string]$Path)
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

function Get-Md5File {
    param([Parameter(Mandatory)][string]$Path)
    $md5 = [System.Security.Cryptography.MD5]::Create()
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        $hash = $md5.ComputeHash($fs)
        return ([BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
    } finally {
        $fs.Dispose()
        $md5.Dispose()
    }
}

function Invoke-Native {
    param(
        [Parameter(Mandatory)][string]$File,
        [string[]]$ArgList,
        [string]$WorkDir,
        [switch]$AllowFail
    )
    $exe = $File
    if ($exe -match '[\\/]') { $exe = ($exe -replace '/', '\') }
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
        throw "PARADA: no pude ejecutar $exe. Si el antivirus lo puso en cuarentena, restaura el fichero y excluye la carpeta de datos. $($_.Exception.Message)"
    }
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    $proc.WaitForExit()
    $stdout = ""
    $stderr = ""
    try { $stdout = $outTask.Result } catch { $stdout = "" }
    try { $stderr = $errTask.Result } catch { $stderr = "" }
    $proc.WaitForExit()
    $code = $proc.ExitCode
    $proc.Dispose()
    if (-not $AllowFail -and $code -ne 0) {
        $tail = Get-TextTail ($stdout + "`n" + $stderr) 30
        throw "PARADA: $exe salio con codigo $code.`n$tail"
    }
    return [pscustomobject]@{ ExitCode = $code; Stdout = $stdout; Stderr = $stderr }
}

function ConvertTo-ArgList {
    param($Value)
    if ($null -eq $Value) { return @() }
    return @($Value)
}

function Get-EnvOrEmptyDefault {
    param([string]$Name, [string]$Default)
    $v = [Environment]::GetEnvironmentVariable($Name)
    if ([string]::IsNullOrEmpty($v)) { return $Default }
    return $v
}

function Test-BuildTag {
    param([string]$Name, [string]$DefaultSet, [string]$Tag)
    $raw = Get-EnvOrEmptyDefault -Name $Name -Default $DefaultSet
    $pad = " " + $raw + " "
    return $pad.Contains(" " + $Tag + " ")
}

function Get-CoreFlagList {
    $parts = New-Object System.Collections.Generic.List[string]
    $existing = [Environment]::GetEnvironmentVariable("MTB_CORE_CFLAGS")
    if (-not [string]::IsNullOrEmpty($existing)) {
        foreach ($p in ($existing -split '\s+')) {
            if ($p) { $parts.Add($p) }
        }
    }
    if ((Get-EnvOrEmptyDefault -Name "MTB_GAME_FMA" -Default "1") -eq "1") {
        if (Test-BuildTag -Name "MTB_GAME_FMA_FILES" -DefaultSet "camacc" -Tag "camacc") { $parts.Add("-DMTB_CAMACC=1") }
        if (Test-BuildTag -Name "MTB_GAME_FMA_FILES" -DefaultSet "hitacc" -Tag "hitacc") { $parts.Add("-DMTB_HITACC=1") }
        if (Test-BuildTag -Name "MTB_GAME_FMA_FILES" -DefaultSet "grabacc" -Tag "grabacc") { $parts.Add("-DMTB_GRABACC=1") }
        if (Test-BuildTag -Name "MTB_GAME_FMA_FILES" -DefaultSet "lbury" -Tag "lbury") { $parts.Add("-DMTB_LBURYACC=1") }
        if ((Get-EnvOrEmptyDefault -Name "MTB_GAME_FMA_MODESACC" -Default "1") -ne "0") { $parts.Add("-DMTB_MODESACC=1") }
    }
    return @($parts)
}

function Get-ObjdumpSectionNames {
    param([string]$Text)
    $names = New-Object System.Collections.Generic.List[string]
    if (-not $Text) { return @() }
    foreach ($line in ($Text -split '\r?\n')) {
        if ($line -match '^\s+[0-9]+\s+(\S+)') { $names.Add($Matches[1]) }
    }
    return @($names)
}

function Invoke-SnapRename {
    param([Parameter(Mandatory)][string]$Obj)
    $dump = Invoke-Native -File $script:BrObjdump -ArgList @("-h", (Convert-FwdPath $Obj)) -AllowFail
    if ($dump.ExitCode -ne 0) { throw "PARADA: objdump -h fallo en $Obj" }
    $renames = New-Object System.Collections.Generic.List[string]
    foreach ($n in (Get-ObjdumpSectionNames $dump.Stdout)) {
        $spec = $null
        if ($n -eq ".data" -or $n.StartsWith(".data$") -or $n.StartsWith(".data.")) {
            $suffix = $n.Substring(5)
            $spec = $n + "=" + '.mld$M' + $suffix
        } elseif ($n -eq ".bss" -or $n.StartsWith(".bss$") -or $n.StartsWith(".bss.")) {
            $suffix = $n.Substring(4)
            $spec = $n + "=" + '.mlb$M' + $suffix
        }
        if ($spec) {
            $renames.Add("--rename-section")
            $renames.Add($spec)
        }
    }
    if ($renames.Count -gt 0) {
        $argList = @($renames)
        $argList += (Convert-FwdPath $Obj)
        $argList += (Convert-FwdPath ($Obj + ".tmp"))
        $copy = Invoke-Native -File $script:BrObjcopy -ArgList $argList -AllowFail
        if ($copy.ExitCode -ne 0) {
            $tail = Get-TextTail ($copy.Stdout + "`n" + $copy.Stderr) 20
            throw "PARADA: objcopy fallo en $Obj`n$tail"
        }
        Move-Item -LiteralPath ($Obj + ".tmp") -Destination $Obj -Force
    }
    $sym = Invoke-Native -File $script:BrObjdump -ArgList @("-t", (Convert-FwdPath $Obj)) -AllowFail
    if ($sym.ExitCode -ne 0) { throw "PARADA: objdump -t fallo en $Obj" }
    foreach ($line in ($sym.Stdout -split '\r?\n')) {
        if ($line -match '\(sec\s+0\)') {
            $toks = @($line.Trim() -split '\s+')
            if ($toks.Count -ge 2) {
                $val = $toks[$toks.Count - 2]
                if ($val -notmatch '^0x0+$') { throw "PARADA: COMMON symbol in $Obj" }
            }
        }
    }
}

function Invoke-ArMembers {
    param(
        [Parameter(Mandatory)][string]$Op,
        [Parameter(Mandatory)][string]$Archive,
        [Parameter(Mandatory)][string]$WorkDir,
        [string[]]$Members
    )
    if (-not $Members -or $Members.Count -eq 0) { return }
    $batch = New-Object System.Collections.Generic.List[string]
    $budget = 0
    foreach ($m in $Members) {
        if ($batch.Count -gt 0 -and ($budget + $m.Length + 3) -gt 24000) {
            $argList = @($Op, (Convert-FwdPath $Archive)) + @($batch)
            $r = Invoke-Native -File $script:BrAr -ArgList $argList -WorkDir $WorkDir -AllowFail
            if ($r.ExitCode -ne 0) {
                throw "PARADA: ar $Op fallo.`n$(Get-TextTail ($r.Stdout + $r.Stderr) 20)"
            }
            $batch.Clear()
            $budget = 0
        }
        $batch.Add($m)
        $budget += $m.Length + 3
    }
    if ($batch.Count -gt 0) {
        $argList = @($Op, (Convert-FwdPath $Archive)) + @($batch)
        $r = Invoke-Native -File $script:BrAr -ArgList $argList -WorkDir $WorkDir -AllowFail
        if ($r.ExitCode -ne 0) {
            throw "PARADA: ar $Op fallo.`n$(Get-TextTail ($r.Stdout + $r.Stderr) 20)"
        }
    }
}

function Get-PlainMemberNames {
    param([string]$Text)
    $list = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    $member = $null
    foreach ($line in ($Text -split '\r?\n')) {
        if ($line -match '^(\S+):\s+file format') {
            $raw = $Matches[1]
            if ($raw -match '\(([^)]+)\)$') { $member = $Matches[1] } else { $member = $raw }
            continue
        }
        if ($member -and ($line -match '^\s+[0-9]+\s+(\.(?:data|bss)(?:[$.]\S*)?)\s+(\S+)')) {
            if ($Matches[2] -notmatch '^0+$') {
                if (-not $seen.ContainsKey($member)) {
                    $seen[$member] = $true
                    $list.Add($member)
                }
            }
        }
    }
    return @($list)
}

function Get-SortedObjNames {
    param([string]$Dir)
    if (-not (Test-Path -LiteralPath $Dir)) { return @() }
    $names = New-Object System.Collections.Generic.List[string]
    foreach ($f in (Get-ChildItem -LiteralPath $Dir -File)) {
        if ($f.Name.EndsWith(".c.obj")) { $names.Add($f.Name) }
    }
    $arr = @($names)
    [Array]::Sort($arr, [StringComparer]::Ordinal)
    return $arr
}

function Import-PatchedObjects {
    param(
        [Parameter(Mandatory)][string]$Dir,
        [switch]$AllowEmpty,
        [switch]$EachArchive
    )
    $names = @(Get-SortedObjNames $Dir)
    if ($names.Count -eq 0) {
        if ($AllowEmpty) { return }
        throw "PARADA: no hay objetos en $Dir"
    }
    foreach ($name in $names) {
        Invoke-SnapRename (Join-Path $Dir $name)
    }
    if ($EachArchive) {
        foreach ($name in $names) {
            Invoke-ArMembers -Op "r" -Archive $script:BrGame -WorkDir $Dir -Members @($name)
        }
    } else {
        Invoke-ArMembers -Op "r" -Archive $script:BrGame -WorkDir $Dir -Members $names
    }
}

function Invoke-BridgePy {
    param([string[]]$PyArgs)
    $all = @("-I", "-X", "utf8") + $PyArgs
    $r = Invoke-Native -File $script:BrPython -ArgList $all -WorkDir $script:BrMelee -AllowFail
    if ($r.Stdout) { Write-Host $r.Stdout }
    if ($r.ExitCode -ne 0) {
        $blob = $r.Stdout + "`n" + $r.Stderr
        $extra = ""
        if ($blob -match 'PARADA:' -or $blob -match 'upstream changed\?' -or $blob -match 'statement expected') {
            $extra = " El parche no cuadra con el commit pineado. No copio una DLL a medias."
        }
        throw "PARADA: un paso de Python fallo.$extra`n$(Get-TextTail $blob 40)"
    }
    return $r
}

function Invoke-HostCompile {
    param(
        [string[]]$FlagList,
        [string]$OutObj,
        [string]$Source,
        [string]$ErrName,
        [string]$Compiler = "",
        [switch]$Snap,
        [switch]$IntoSnap,
        [switch]$StopNow
    )
    $errPath = Join-Path $script:BrLogs $ErrName
    $cc = $script:BrCc
    if ($Compiler) { $cc = $Compiler }
    $argList = @()
    if ($FlagList) { $argList += $FlagList }
    $argList += @("-o", (Convert-FwdPath $OutObj), "-c", (Convert-FwdPath $Source))
    $r = Invoke-Native -File $cc -ArgList $argList -WorkDir $script:BrMelee -AllowFail
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($errPath, [string]$r.Stderr, $utf8)
    if ($r.ExitCode -ne 0) {
        $hint = ""
        $blob = $r.Stderr
        if ($blob -match 'Access is denied|Acceso denegado|being used by another process') {
            $hint = " El antivirus puede tener el compilador abierto. Excluye la carpeta de datos y vuelve a ejecutar el bat."
        }
        Write-BuildLog "FAILED $Source$hint"
        Write-Host (Get-TextTail $blob 30)
        if ($StopNow) { throw "PARADA: no compilo $Source.$hint" }
        $script:BrFailed = $true
        return
    }
    if ($Snap) {
        try {
            Invoke-SnapRename $OutObj
        } catch {
            Write-BuildLog $_.Exception.Message
            if ($StopNow) { throw }
            $script:BrFailed = $true
            return
        }
    }
    if ($IntoSnap) { $script:BrSnap.Add($OutObj) }
}

function Repair-CameraReference {
    param([string]$Obj)
    $r = Invoke-Native -File $script:BrObjcopy -ArgList @(
        "--rename-section", '.data=.mld$RREFM',
        "--rename-section", '.bss=.mlb$RREFM',
        (Convert-FwdPath $Obj)
    ) -AllowFail
    if ($r.ExitCode -ne 0) {
        $dump = Invoke-Native -File $script:BrObjdump -ArgList @("-h", (Convert-FwdPath $Obj)) -AllowFail
        $names = @(Get-ObjdumpSectionNames $dump.Stdout)
        $hasMld = $false
        $hasMlb = $false
        foreach ($n in $names) {
            if ($n -eq '.mld$M') { $hasMld = $true }
            if ($n -eq '.mlb$M') { $hasMlb = $true }
        }
        if (-not $hasMld -and -not $hasMlb) {
            throw "PARADA: reference rollback. objcopy no pudo renombrar .data/.bss.`n$(Get-TextTail ($r.Stderr) 20)"
        }
        $alt = @()
        if ($hasMld) { $alt += @("--rename-section", '.mld$M=.mld$RREFM') }
        if ($hasMlb) { $alt += @("--rename-section", '.mlb$M=.mlb$RREFM') }
        $alt += (Convert-FwdPath $Obj)
        $r2 = Invoke-Native -File $script:BrObjcopy -ArgList $alt -AllowFail
        if ($r2.ExitCode -ne 0) {
            throw "PARADA: reference rollback (la seccion ya estaba renombrada por el launcher)."
        }
    }
    $r3 = Invoke-Native -File $script:BrObjcopy -ArgList @(
        "--redefine-sym", "mtbref_HSD_GObjFree=mtbref_HSD_GObjFree",
        (Convert-FwdPath $Obj)
    ) -AllowFail
    if ($r3.ExitCode -ne 0) { throw "PARADA: redefine-sym de la camara de referencia." }
}

function Get-DllExportNames {
    param([string]$Text)
    $names = New-Object System.Collections.Generic.List[string]
    $lines = @($Text -split '\r?\n')
    $inTable = $false
    foreach ($line in $lines) {
        if ($line -match '\[Ordinal/Name Pointer\] Table') { $inTable = $true; continue }
        if (-not $inTable) { continue }
        if ($line.Trim() -eq "") { break }
        if ($line -match '^\S') { break }
        # newer binutils print a column header ("Ordinal   Hint Name") before the entries; entries start with "["
        if ($line.Trim() -notmatch '^\[') { continue }
        $toks = @($line.Trim() -split '\s+')
        if ($toks.Count -eq 0) { continue }
        $last = $toks[$toks.Count - 1]
        if ($last -match '^[A-Za-z_][A-Za-z0-9_]*$') { $names.Add($last) }
    }
    if ($names.Count -gt 0) { return @($names) }
    $inOrd = $false
    foreach ($line in $lines) {
        if ($line -match 'Ordinal' -and $line -match 'Name') { $inOrd = $true; continue }
        if (-not $inOrd) { continue }
        if ($line -match '^\s*[0-9]+\s+[0-9A-Fa-fx]+\s+([A-Za-z_][A-Za-z0-9_]*)\s*$') {
            $names.Add($Matches[1])
            continue
        }
        if ($names.Count -gt 0 -and $line.Trim() -eq "") { break }
    }
    return @($names)
}

function Test-ExportSet {
    param([string]$Dll, [string]$ExportsPath, [string]$DumpText)
    $utf8 = New-Object System.Text.UTF8Encoding $false
    $want = New-Object System.Collections.Generic.List[string]
    foreach ($line in [System.IO.File]::ReadAllLines($ExportsPath, $utf8)) {
        $t = $line.Trim()
        if ($t -and -not $t.StartsWith("#")) { $want.Add($t) }
    }
    if ($want.Count -ne 128) {
        throw "PARADA: EXPORTS_v250.txt tiene $($want.Count) nombres; se esperaban 128."
    }
    $got = @(Get-DllExportNames $DumpText)
    if ($got.Count -eq 0) {
        throw "PARADA: no pude leer la tabla de exports con objdump.`n$(Get-TextTail $DumpText 80)"
    }
    $wantSet = @{}
    foreach ($n in $want) { $wantSet[$n] = $true }
    $gotSet = @{}
    foreach ($n in $got) { $gotSet[$n] = $true }
    $missing = @()
    foreach ($n in $want) { if (-not $gotSet.ContainsKey($n)) { $missing += $n } }
    $extra = @()
    foreach ($n in $got) { if (-not $wantSet.ContainsKey($n)) { $extra += $n } }
    if ($missing.Count -gt 0 -or $extra.Count -gt 0 -or $got.Count -ne $want.Count) {
        $ms = ($missing -join " ")
        $xs = ($extra -join " ")
        throw "PARADA: la DLL no exporta exactamente los 128 nombres. Faltan: $ms Sobran: $xs"
    }
    return $got.Count
}

function Test-PeMachine {
    param([string]$Path)
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        $br = New-Object System.IO.BinaryReader $fs
        if ($fs.Length -lt 64) { return $false }
        $mz0 = $br.ReadByte()
        $mz1 = $br.ReadByte()
        if ($mz0 -ne 0x4D -or $mz1 -ne 0x5A) { return $false }
        $fs.Position = 0x3C
        $pe = $br.ReadInt32()
        if ($pe -le 0 -or ($pe + 6) -ge $fs.Length) { return $false }
        $fs.Position = $pe
        $sig = $br.ReadUInt32()
        if ($sig -ne 0x00004550) { return $false }
        $machine = $br.ReadUInt16()
        return ($machine -eq 0x8664)
    } finally {
        $fs.Dispose()
    }
}

function Ensure-PinnedGitHead {
    param([string]$MeleeRoot)
    $git = Join-Path $MeleeRoot ".git"
    $headPath = Join-Path $git "HEAD"
    if (Test-Path -LiteralPath $headPath) { return }
    if (Test-Path -LiteralPath $git -PathType Leaf) { return }
    $pinOk = Join-Path $MeleeRoot ".pin-ok"
    if (-not (Test-Path -LiteralPath $pinOk)) {
        throw "PARADA: el arbol extraido no tiene .git/HEAD ni .pin-ok. gen_msl_tables.py compara HEAD con el pin."
    }
    $commit = ([System.IO.File]::ReadAllText($pinOk)).Trim().ToLowerInvariant()
    if ($commit -notmatch '^[0-9a-f]{40}$') {
        throw "PARADA: .pin-ok no es un commit de 40 hex. No escribo .git/HEAD."
    }
    if (-not (Test-Path -LiteralPath $git)) {
        New-Item -ItemType Directory -Force -Path $git | Out-Null
    }
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($headPath, $commit + "`n", $utf8)
    Write-BuildLog "HEAD del zip escrito para gen_msl_tables.py"
}

function Test-OutsideRepo {
    param([string]$Path)
    $nativeDir = $PSScriptRoot
    if (-not $nativeDir) { return $true }
    $repo = [System.IO.Path]::GetFullPath((Split-Path -Parent (Split-Path -Parent $nativeDir)))
    $full = [System.IO.Path]::GetFullPath($Path)
    $prefix = $repo.TrimEnd('\') + '\'
    if ($full.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { return $false }
    return $true
}

function Resolve-MslDiscInputs {
    param([string]$MeleeRoot)
    $dol = [Environment]::GetEnvironmentVariable("MELEE_DOL")
    if ([string]::IsNullOrWhiteSpace($dol)) {
        $buildDir = Split-Path -Parent $MeleeRoot
        if ((Split-Path -Leaf $buildDir) -eq "build") {
            $dataRoot = Split-Path -Parent $buildDir
            foreach ($rel in @("files\main.dol", "files\sys\main.dol")) {
                $cand = Join-Path $dataRoot $rel
                if (Test-Path -LiteralPath $cand) { $dol = $cand; break }
            }
        }
    }
    if ([string]::IsNullOrWhiteSpace($dol) -or -not (Test-Path -LiteralPath $dol)) {
        throw "PARADA: falta main.dol. Ejecuta Setup-Terrasmash.bat (extrae el disco, incluido main.dol, antes de Build-MeleeCore) o define MELEE_DOL con la ruta de main.dol, fuera del repo."
    }
    $dolFull = [System.IO.Path]::GetFullPath($dol)
    if (-not (Test-OutsideRepo $dolFull)) {
        throw "PARADA: MELEE_DOL esta dentro del codigo fuente. Tiene que ser una imagen local fuera del repo."
    }
    $env:MELEE_DOL = $dolFull
    Write-BuildLog ("MELEE_DOL " + $dolFull)
    $r2 = [Environment]::GetEnvironmentVariable("MELEE_MSL_R2")
    if (-not [string]::IsNullOrWhiteSpace($r2)) {
        if (-not (Test-Path -LiteralPath $r2)) {
            throw "PARADA: MELEE_MSL_R2 esta definido pero el fichero no existe."
        }
        $r2Full = [System.IO.Path]::GetFullPath($r2)
        if (-not (Test-OutsideRepo $r2Full)) {
            throw "PARADA: MELEE_MSL_R2 esta dentro del codigo fuente. Tiene que estar fuera del repo."
        }
        $env:MELEE_MSL_R2 = $r2Full
        Write-BuildLog ("MELEE_MSL_R2 " + $r2Full)
    } else {
        Remove-Item Env:MELEE_MSL_R2 -ErrorAction SilentlyContinue
        Write-BuildLog "MELEE_MSL_R2 no definido: las 7 palabras se derivan."
    }
}

function Invoke-MeleeBridge {
    param(
        [Parameter(Mandatory)][string]$MeleeRoot,
        [Parameter(Mandatory)][string]$Bridge,
        [Parameter(Mandatory)][string]$BuildDir,
        [Parameter(Mandatory)][string]$Python,
        [Parameter(Mandatory)][string]$Cc,
        [Parameter(Mandatory)][string]$Cxx,
        [Parameter(Mandatory)][string]$Objcopy,
        [Parameter(Mandatory)][string]$Objdump,
        [Parameter(Mandatory)][string]$Nm,
        [Parameter(Mandatory)][string]$Ar,
        [Parameter(Mandatory)][string]$ExportsPath,
        [string]$GccVersion = ""
    )
    $ErrorActionPreference = "Stop"
    if ((Split-Path -Leaf $BuildDir) -ne "b") {
        throw "PARADA: directorio de puente inesperado."
    }
    $env:LC_ALL = "C"
    $script:BrPython = $Python
    $script:BrCc = $Cc
    $script:BrCxx = $Cxx
    $script:BrObjcopy = $Objcopy
    $script:BrObjdump = $Objdump
    $script:BrNm = $Nm
    $script:BrAr = $Ar
    $script:BrMelee = $MeleeRoot
    $script:BrBridge = $Bridge
    $script:BrBuild = $BuildDir
    $script:BrLogs = Join-Path $BuildDir "logs"
    $script:BrArx = Join-Path $BuildDir "arx"
    $script:BrSnap = New-Object System.Collections.Generic.List[string]
    $script:BrFailed = $false

    if (Test-Path -LiteralPath $BuildDir) {
        Remove-Item -LiteralPath $BuildDir -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $script:BrLogs | Out-Null
    New-Item -ItemType Directory -Force -Path $script:BrArx | Out-Null
    $stageDir = Join-Path $BuildDir "stage"
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

    $gameSrc = Join-Path $MeleeRoot "build-win\libmelee_game.a"
    $mtxSrc = Join-Path $MeleeRoot "build-win\extern\aurora\libaurora_mtx.a"
    $ccPath = Join-Path $MeleeRoot "build-win\compile_commands.json"
    if (-not (Test-Path -LiteralPath $gameSrc)) { throw "PARADA: no esta build-win\libmelee_game.a" }
    if (-not (Test-Path -LiteralPath $mtxSrc)) { throw "PARADA: no esta libaurora_mtx.a" }
    if (-not (Test-Path -LiteralPath $ccPath)) { throw "PARADA: no esta compile_commands.json" }
    $md5Before = Get-Md5File $gameSrc

    $toolsPy = Join-Path $Bridge "bridge_tools.py"
    $srcDir = Join-Path $Bridge "src"
    Write-BuildLog "=== 1. flags of the project itself"
    Invoke-BridgePy @($toolsPy, "normalize", (Convert-FwdPath $ccPath))
    $flagsPath = Join-Path $BuildDir "flags.json"
    Invoke-BridgePy @($toolsPy, "flags", (Convert-FwdPath $ccPath), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $flagsPath))
    $payload = Get-Content -LiteralPath $flagsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $gameFlags = @(ConvertTo-ArgList $payload.game.flags)
    $audioFlags = @(ConvertTo-ArgList $payload.audio.flags)
    $ports = @(ConvertTo-ArgList $payload.ports)
    $rspWarned = $false
    foreach ($fl in ($gameFlags + $audioFlags)) {
        if ($fl -is [string] -and $fl.StartsWith("@")) { $rspWarned = $true }
    }
    if ($rspWarned) {
        Write-BuildLog "AVISO: compile_commands trae un response file (@). El puente no lo expande."
    }

    $includeBridge = "-I" + (Convert-FwdPath $srcDir)
    $includeMeleeSrc = "-I" + (Convert-FwdPath (Join-Path $MeleeRoot "src"))
    $coreFlags = @(Get-CoreFlagList)
    $winBase = @(
        "-D_WIN32_WINNT=0x0A00", "-DWINVER=0x0A00", "-DNTDDI_VERSION=0x0A000000",
        "-O2", "-g", "-Wall", "-Wextra", "-fno-common", $includeBridge
    )

    Write-BuildLog "=== 2. compile"
    $msl = (Get-EnvOrEmptyDefault -Name "MTB_MSL_TRIG" -Default "1") -eq "1"
    $skipTrig = @{
        "src/pc/libm/pc_sinf.c" = $true
        "src/pc/libm/pc_cosf.c" = $true
        "src/pc/libm/pc_tanf.c" = $true
        "src/pc/libm/pc_atanf.c" = $true
    }
    foreach ($port in $ports) {
        $rel = [string]$port.rel
        $comp = [string]$port.comp
        $flags = @(ConvertTo-ArgList $port.flags)
        if ($msl -and $skipTrig.ContainsKey($rel)) {
            Write-BuildLog "  MTB_MSL_TRIG: $rel replaced by core/src/msl_trig.c"
            continue
        }
        $base = ([System.IO.Path]::GetFileName($rel) -replace '\.', '_')
        if ($rel -eq "src/pc/file_cache.cpp") {
            $obj = Join-Path $BuildDir "fc_clear.o"
            $extra = $flags + @($includeBridge, $includeMeleeSrc, "-g")
            Invoke-HostCompile -FlagList $extra -OutObj $obj -Source (Join-Path $srcDir "fc_clear.cpp") -ErrName "cc_fc_clear.err" -Compiler $comp
        } elseif ($rel -eq "src/pc/melee_state_pe.c") {
            $obj = Join-Path $BuildDir "markers.o"
            Invoke-HostCompile -FlagList $flags -OutObj $obj -Source $rel -ErrName "cc_markers.err" -Compiler $comp
        } else {
            $obj = Join-Path $BuildDir ("port_" + $base + ".o")
            Invoke-HostCompile -FlagList $flags -OutObj $obj -Source $rel -ErrName ("cc_" + $base + ".err") -Snap -IntoSnap -Compiler $comp
        }
    }
    foreach ($needObj in @("fc_clear.o", "markers.o")) {
        if (-not (Test-Path -LiteralPath (Join-Path $BuildDir $needObj))) {
            throw "PARADA: no se compilo $needObj. Falta esa entrada en compile_commands.json."
        }
    }

    if ($msl) {
        Write-BuildLog "=== 2b. msl tables (gen_msl_tables.py)"
        Ensure-PinnedGitHead -MeleeRoot $MeleeRoot
        Resolve-MslDiscInputs -MeleeRoot $MeleeRoot
        Invoke-BridgePy @((Join-Path $Bridge "gen_msl_tables.py"), (Convert-FwdPath $MeleeRoot))
        $mslInc = Join-Path $srcDir "msl_tables.inc"
        if (-not (Test-Path -LiteralPath $mslInc)) {
            throw "PARADA: gen_msl_tables.py no escribio src\msl_tables.inc."
        }
    }

    $coreNames = @(
        "mtb_core", "mtb_hit", "mtb_grab", "pcvalues", "pcvalues_mtb",
        "hwdata", "gxmath", "hwanswers", "ppc_fma"
    )
    if ($msl) { $coreNames += "msl_trig" }
    $coreNames += @("mtb_coll", "mtb_nana", "mtb_audio", "mtb_items", "mtb_stats")
    $coreCompile = @($gameFlags) + @($coreFlags) + @("-g", $includeBridge)
    foreach ($p in $coreNames) {
        $obj = Join-Path $BuildDir ($p + ".o")
        Invoke-HostCompile -FlagList $coreCompile -OutObj $obj -Source (Join-Path $srcDir ($p + ".c")) -ErrName ("cc_" + $p + ".err") -Snap -IntoSnap
    }
    $axFlags = @($audioFlags) + @("-g", $includeBridge, $includeMeleeSrc)
    Invoke-HostCompile -FlagList $axFlags -OutObj (Join-Path $BuildDir "mtb_audio_ax.o") -Source (Join-Path $srcDir "mtb_audio_ax.c") -ErrName "cc_mtb_audio_ax.err" -Snap -IntoSnap
    Invoke-HostCompile -FlagList $winBase -OutObj (Join-Path $BuildDir "mtb_audio_api.o") -Source (Join-Path $srcDir "mtb_audio_api.c") -ErrName "cc_mtb_audio_api.err"
    Invoke-HostCompile -FlagList $winBase -OutObj (Join-Path $BuildDir "mtb_audio_check.o") -Source (Join-Path $srcDir "mtb_audio_check.c") -ErrName "cc_mtb_audio_check.err"
    Invoke-HostCompile -FlagList $winBase -OutObj (Join-Path $BuildDir "osalloc.o") -Source (Join-Path $srcDir "osalloc.c") -ErrName "cc_osalloc.err" -Snap -IntoSnap
    Invoke-HostCompile -FlagList $winBase -OutObj (Join-Path $BuildDir "mtb_guard.o") -Source (Join-Path $srcDir "mtb_guard.c") -ErrName "cc_mtb_guard.err"
    foreach ($e in @("osalloc", "mtb_guard", "mtb_audio_api", "mtb_audio_check", "mtb_audio_ax", "mtb_audio")) {
        $err = Join-Path $script:BrLogs ("cc_" + $e + ".err")
        if ((Test-Path -LiteralPath $err) -and ((Get-Item -LiteralPath $err).Length -gt 0)) {
            Write-BuildLog "warnings in $e.c:"
            Write-Host (Get-Content -LiteralPath $err -Raw)
        }
    }
    if ($script:BrFailed) { throw "PARADA: errores de compilacion. No copio una DLL a medias." }
    Write-BuildLog ("  rollback-section objects: " + $script:BrSnap.Count)

    Write-BuildLog "=== 3. copy of the game library"
    $script:BrGame = Join-Path $BuildDir "libmelee_game_core.a"
    $script:BrMtx = $mtxSrc
    Copy-Item -LiteralPath $gameSrc -Destination $script:BrGame -Force
    $listed = Invoke-Native -File $script:BrAr -ArgList @("t", (Convert-FwdPath $script:BrGame)) -AllowFail
    if ($listed.ExitCode -ne 0) { throw "PARADA: ar t fallo" }
    $seenMember = @{}
    foreach ($line in ($listed.Stdout -split '\r?\n')) {
        $name = $line.Trim()
        if (-not $name) { continue }
        if ($seenMember.ContainsKey($name)) { throw "PARADA: duplicate member names in the archive" }
        $seenMember[$name] = $true
    }
    $secDump = Invoke-Native -File $script:BrObjdump -ArgList @("-h", (Convert-FwdPath $script:BrGame)) -AllowFail
    if ($secDump.ExitCode -ne 0) { throw "PARADA: objdump -h del archivo fallo" }
    $plain = @(Get-PlainMemberNames $secDump.Stdout)
    if ((Get-EnvOrEmptyDefault -Name "MTB_FIRE_FIX" -Default "1") -eq "1") {
        $plain = @($plain | Where-Object { $_ -ne "vtxarray.c.obj" })
    }
    Write-BuildLog ("  members with ordinary .data/.bss: " + ($plain -join " "))
    if ($plain.Count -gt 0) {
        Invoke-ArMembers -Op "x" -Archive $script:BrGame -WorkDir $script:BrArx -Members $plain
        foreach ($m in $plain) { Invoke-SnapRename (Join-Path $script:BrArx $m) }
        Invoke-ArMembers -Op "r" -Archive $script:BrGame -WorkDir $script:BrArx -Members $plain
    }
    $afterDump = Invoke-Native -File $script:BrObjdump -ArgList @("-h", (Convert-FwdPath $script:BrGame))
    $left = 0
    foreach ($line in ($afterDump.Stdout -split '\r?\n')) {
        if ($line -match '^\s+[0-9]+\s+\.(?:data|bss)(?:[$.]\S*)?\s+(\S+)') {
            if ($Matches[1] -notmatch '^0+$') { $left++ }
        }
    }
    Write-BuildLog ("  ordinary .data/.bss left in the copy: " + $left)

    Invoke-ArMembers -Op "x" -Archive $script:BrGame -WorkDir $script:BrArx -Members @("synth.c.obj", "axdriver.c.obj")
    $g1 = Invoke-Native -File $script:BrObjcopy -ArgList @(
        "--globalize-symbol=HSD_Synth_804D772C",
        "--globalize-symbol=sfxGroupDataReaddressCounter",
        (Convert-FwdPath (Join-Path $script:BrArx "synth.c.obj"))
    ) -AllowFail
    if ($g1.ExitCode -ne 0) { throw "PARADA: globalize synth" }
    $g2 = Invoke-Native -File $script:BrObjcopy -ArgList @(
        "--globalize-symbol=AXDriver_804D77B0",
        (Convert-FwdPath (Join-Path $script:BrArx "axdriver.c.obj"))
    ) -AllowFail
    if ($g2.ExitCode -ne 0) { throw "PARADA: globalize axdriver" }
    Invoke-ArMembers -Op "r" -Archive $script:BrGame -WorkDir $script:BrArx -Members @("synth.c.obj", "axdriver.c.obj")
    Invoke-ArMembers -Op "x" -Archive $script:BrGame -WorkDir $script:BrArx -Members @("generator.c.obj")
    $g3 = Invoke-Native -File $script:BrObjcopy -ArgList @(
        "--globalize-symbol=hsd_804D78F8",
        "--globalize-symbol=lbl_804D6368",
        (Convert-FwdPath (Join-Path $script:BrArx "generator.c.obj"))
    ) -AllowFail
    if ($g3.ExitCode -ne 0) { throw "PARADA: globalize generator" }
    Invoke-ArMembers -Op "r" -Archive $script:BrGame -WorkDir $script:BrArx -Members @("generator.c.obj")

    if ((Get-EnvOrEmptyDefault -Name "MTB_HSD_FMA" -Default "1") -eq "1") {
        Write-BuildLog "=== 3b. HSD curve interpolation"
        $out = Join-Path $BuildDir "hsd_fma"
        Invoke-BridgePy @((Join-Path $Bridge "hsd_fma.py"), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $out))
        Import-PatchedObjects -Dir $out
    }
    if ((Get-EnvOrEmptyDefault -Name "MTB_GAME_FMA" -Default "1") -eq "1") {
        $shown = Get-EnvOrEmptyDefault -Name "MTB_GAME_FMA_FILES" -Default "its default tags"
        Write-BuildLog "=== 3c. MWCC fusions in game code ($shown)"
        $out = Join-Path $BuildDir "game_fma"
        Invoke-BridgePy @((Join-Path $Bridge "game_fma.py"), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $out))
        Import-PatchedObjects -Dir $out
    }
    if ((Get-EnvOrEmptyDefault -Name "MTB_COLL_CAP" -Default "1") -eq "1") {
        Write-BuildLog "=== 3c2. collision loop cap"
        $out = Join-Path $BuildDir "coll_src"
        Invoke-BridgePy @((Join-Path $Bridge "coll_src.py"), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $out))
        Import-PatchedObjects -Dir $out
    }
    if ((Get-EnvOrEmptyDefault -Name "MTB_MTX_FMA" -Default "1") -eq "1") {
        Write-BuildLog "=== 3d. aurora C_MTXConcat"
        $out = Join-Path $BuildDir "mtx_fma"
        Invoke-BridgePy @((Join-Path $Bridge "mtx_fma.py"), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $out))
        $mtxObj = Join-Path $out "mtx.c.obj"
        if (-not (Test-Path -LiteralPath $mtxObj)) { throw "PARADA: no esta mtx.c.obj" }
        $script:BrMtx = Join-Path $BuildDir "libaurora_mtx_fma.a"
        Copy-Item -LiteralPath $mtxSrc -Destination $script:BrMtx -Force
        Invoke-ArMembers -Op "r" -Archive $script:BrMtx -WorkDir $out -Members @("mtx.c.obj")
    }
    if ((Get-EnvOrEmptyDefault -Name "MTB_FIRE_FIX" -Default "1") -eq "1") {
        Write-BuildLog "=== 3e. engine fire fixes"
        $out = Join-Path $BuildDir "fire_src"
        Invoke-BridgePy @((Join-Path $Bridge "fire_src.py"), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $out))
        Import-PatchedObjects -Dir $out
        Invoke-HostCompile -FlagList $winBase -OutObj (Join-Path $BuildDir "mtb_fire.o") -Source (Join-Path $srcDir "mtb_fire.c") -ErrName "cc_mtb_fire.err" -Snap -IntoSnap -StopNow
    }

    $r3 = 0
    if ((Get-EnvOrEmptyDefault -Name "MTB_RESID3_FIX" -Default "1") -eq "1") {
        $shown = Get-EnvOrEmptyDefault -Name "MTB_RESID3_FILES" -Default "idkey nanafollow"
        Write-BuildLog "=== 3f. engine residuals ($shown)"
        $out = Join-Path $BuildDir "resid3_src"
        Invoke-BridgePy @((Join-Path $Bridge "resid3_src.py"), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $out))
        Import-PatchedObjects -Dir $out
        if (Test-BuildTag -Name "MTB_RESID3_FILES" -DefaultSet "idkey nanafollow" -Tag "idkey") { $r3 = $r3 -bor 1 }
        if (Test-BuildTag -Name "MTB_RESID3_FILES" -DefaultSet "idkey nanafollow" -Tag "nanafollow") { $r3 = $r3 -bor 2 }
    }
    $r3Flags = @($coreCompile) + @("-DMTB_RESID3_FIXES_BUILT=${r3}u")
    Invoke-HostCompile -FlagList $r3Flags -OutObj (Join-Path $BuildDir "mtb_resid3.o") -Source (Join-Path $srcDir "mtb_resid3.c") -ErrName "cc_mtb_resid3.err" -Snap -IntoSnap -StopNow

    $slippiEnv = [Environment]::GetEnvironmentVariable("MTB_SLIPPI_RULES")
    if ($null -eq $slippiEnv) { $slippiShow = "all its tags" } else { $slippiShow = $slippiEnv }
    Write-BuildLog "=== 3f. Slippi rules ($slippiShow)"
    $out = Join-Path $BuildDir "slippi_src"
    Invoke-BridgePy @((Join-Path $Bridge "slippi_src.py"), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $out))
    Import-PatchedObjects -Dir $out -AllowEmpty -EachArchive
    $slippiFlags = @($coreCompile) + @("-I" + (Convert-FwdPath $out))
    Invoke-HostCompile -FlagList $slippiFlags -OutObj (Join-Path $BuildDir "mtb_slippi.o") -Source (Join-Path $srcDir "mtb_slippi.c") -ErrName "cc_mtb_slippi.err" -Snap -IntoSnap -StopNow

    $dbits = 6
    if ((Get-EnvOrEmptyDefault -Name "MTB_DETAILS_FIX" -Default "1") -eq "1") {
        $shown = Get-EnvOrEmptyDefault -Name "MTB_DETAILS_FILES" -Default "arrowshake"
        Write-BuildLog "=== 3g. engine details ($shown)"
        $out = Join-Path $BuildDir "details_src"
        Invoke-BridgePy @((Join-Path $Bridge "details_src.py"), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $out))
        Import-PatchedObjects -Dir $out
        if (Test-BuildTag -Name "MTB_DETAILS_FILES" -DefaultSet "arrowshake" -Tag "arrowshake") { $dbits = $dbits -bor 1 }
    }
    $detailFlags = @($winBase) + @("-DMTB_DETAILS_FIXES_BUILT=${dbits}u")
    $detailObj = Join-Path $BuildDir "mtb_details.o"
    Invoke-HostCompile -FlagList $detailFlags -OutObj $detailObj -Source (Join-Path $srcDir "mtb_details.c") -ErrName "cc_mtb_details.err" -StopNow
    $renBss = Invoke-Native -File $script:BrObjcopy -ArgList @("--rename-section", '.bss=.mlb$N', (Convert-FwdPath $detailObj)) -AllowFail
    if ($renBss.ExitCode -ne 0) { throw "PARADA: mtb_details.c (.bss -> .mlb`$N)" }
    $script:BrSnap.Add($detailObj)
    $detailErr = Join-Path $script:BrLogs "cc_mtb_details.err"
    if ((Test-Path -LiteralPath $detailErr) -and ((Get-Item -LiteralPath $detailErr).Length -gt 0)) {
        Write-BuildLog "warnings in mtb_details.c:"
        Write-Host (Get-Content -LiteralPath $detailErr -Raw)
    }

    Write-BuildLog "=== 3h. autoaim and camera reference"
    $out = Join-Path $BuildDir "autoaim_src"
    Invoke-BridgePy @((Join-Path $Bridge "autoaim_src.py"), (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $out))
    Import-PatchedObjects -Dir $out
    Invoke-BridgePy @(
        (Join-Path $Bridge "camera_reference_src.py"),
        (Convert-FwdPath $MeleeRoot),
        (Convert-FwdPath $BuildDir),
        (Convert-FwdPath $Bridge)
    )
    $camRef = Join-Path $BuildDir "camera_reference.o"
    Repair-CameraReference $camRef
    Invoke-SnapRename (Join-Path $BuildDir "camera.c.obj")
    $script:BrSnap.Add($camRef)
    Invoke-ArMembers -Op "r" -Archive $script:BrGame -WorkDir $BuildDir -Members @("camera.c.obj")

    $static = @("-static", "-static-libgcc", "-static-libstdc++")
    $low = @("-Wl,--image-base,0x10000000", "-Wl,--disable-dynamicbase", "-Wl,--disable-high-entropy-va")
    $wrap = @(
        "-Wl,--wrap=OSPanic", "-Wl,--wrap=abort", "-Wl,--wrap=OSReport",
        "-Wl,--wrap=DVDConvertPathToEntrynum", "-Wl,--wrap=lb_800195D0",
        "-Wl,--wrap=HSD_SynthSFXWaitForLoadCompletion", "-Wl,--wrap=Stage_80225194",
        "-Wl,--wrap=HSD_AudioSFXStartParam", "-Wl,--wrap=HSD_SynthSFXPlayWithGroup",
        "-Wl,--wrap=HSD_AudioSFXKeyOffTrack", "-Wl,--wrap=HSD_AudioSFXKeyOff",
        "-Wl,--wrap=HSD_SynthSFXLoad", "-Wl,--wrap=HSD_SynthSFXBankDeflagSync"
    )
    $extraLd = @()
    $rawLd = [Environment]::GetEnvironmentVariable("MTB_EXTRA_LDFLAGS")
    if (-not [string]::IsNullOrEmpty($rawLd)) {
        foreach ($p in ($rawLd -split '\s+')) { if ($p) { $extraLd += $p } }
    }
    $script:BrFront = @(
        (Join-Path $BuildDir "mtb_guard.o"),
        (Join-Path $BuildDir "mtb_audio_api.o"),
        (Join-Path $BuildDir "mtb_audio_check.o"),
        (Join-Path $BuildDir "fc_clear.o"),
        (Join-Path $BuildDir "markers.o")
    )
    $script:BrStatic = $static
    $script:BrLow = $low
    $script:BrWrap = $wrap
    $script:BrExtraLd = $extraLd

    function Link-BridgeDll {
        param([string]$OutDll, [string]$StubsObj)
        $map = $OutDll + ".map"
        $argList = @("-shared", "-o", (Convert-FwdPath $OutDll))
        foreach ($f in $script:BrFront) { $argList += (Convert-FwdPath $f) }
        foreach ($f in $script:BrSnap) { $argList += (Convert-FwdPath $f) }
        $argList += (Convert-FwdPath $StubsObj)
        $argList += (Convert-FwdPath $script:BrGame)
        $argList += (Convert-FwdPath $script:BrMtx)
        $argList += $script:BrStatic
        $argList += $script:BrLow
        $argList += $script:BrWrap
        $argList += $script:BrExtraLd
        $argList += ("-Wl,-Map," + (Convert-FwdPath $map))
        return Invoke-Native -File $script:BrCxx -ArgList $argList -WorkDir $script:BrMelee -AllowFail
    }

    Write-BuildLog "=== 4. empty link"
    $stubs0 = Join-Path $BuildDir "stubs0.c"
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($stubs0, "int mtbg_verbose(void);`nvoid mtb_stub_report(void) {}`n", $utf8)
    $c0 = Invoke-Native -File $script:BrCc -ArgList @("-O0", "-c", (Convert-FwdPath $stubs0), "-o", (Convert-FwdPath (Join-Path $BuildDir "stubs0.o"))) -WorkDir $MeleeRoot -AllowFail
    if ($c0.ExitCode -ne 0) { throw "PARADA: stubs0.c no compilo.`n$(Get-TextTail $c0.Stderr 20)" }
    $pass0 = Join-Path $BuildDir "pass0.dll"
    $link0 = Link-BridgeDll -OutDll $pass0 -StubsObj (Join-Path $BuildDir "stubs0.o")
    $linkBlob = $link0.Stdout + "`n" + $link0.Stderr
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText((Join-Path $script:BrLogs "link0.err"), $linkBlob, $utf8)
    $undefRx = [regex]@'
undefined reference to [`']([^`']+)['`]
'@
    $needSet = New-Object 'System.Collections.Generic.HashSet[string]'
    foreach ($m in $undefRx.Matches($linkBlob)) { [void]$needSet.Add($m.Groups[1].Value) }
    if ($link0.ExitCode -ne 0 -and $needSet.Count -eq 0) {
        throw "PARADA: el enlace vacio fallo sin referencias indefinidas.`n$(Get-TextTail $linkBlob 30)"
    }
    $need = New-Object System.Collections.Generic.List[string]
    foreach ($s in $needSet) { $need.Add($s) }
    $need.Sort([StringComparer]::Ordinal)
    $needPath = Join-Path $BuildDir "need.txt"
    [System.IO.File]::WriteAllLines($needPath, $need.ToArray(), $utf8)
    $shownMd = 0
    foreach ($line in ($linkBlob -split '\r?\n')) {
        if ($line -match 'multiple definition') {
            Write-Host $line
            $shownMd++
            if ($shownMd -ge 5) { break }
        }
    }
    $imp = 0
    foreach ($s in $need) { if ($s.StartsWith("__imp_")) { $imp++ } }
    Write-BuildLog ("  undefined: " + $need.Count + "; __imp_: " + $imp)
    $scan = Invoke-BridgePy @($toolsPy, "scan-data", (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $needPath))
    if ($scan.ExitCode -ne 0) { throw "PARADA: missing symbols declared as DATA" }

    Write-BuildLog "=== 5. stubs and the real link"
    $stubsC = Join-Path $BuildDir "stubs.c"
    Invoke-BridgePy @($toolsPy, "gen-stubs", (Convert-FwdPath $MeleeRoot), (Convert-FwdPath $needPath), (Convert-FwdPath $stubsC), (Convert-FwdPath (Join-Path $Bridge "stub_values.txt")))
    $stubsObj = Join-Path $BuildDir "stubs.o"
    $cs = Invoke-Native -File $script:BrCc -ArgList @("-O0", "-g", "-c", (Convert-FwdPath $stubsC), "-o", (Convert-FwdPath $stubsObj)) -WorkDir $MeleeRoot -AllowFail
    if ($cs.ExitCode -ne 0) { throw "PARADA: stubs.c no compilo.`n$(Get-TextTail $cs.Stderr 30)" }
    Invoke-SnapRename $stubsObj
    $staged = Join-Path $stageDir "melee_core.dll"
    $link = Link-BridgeDll -OutDll $staged -StubsObj $stubsObj
    $linkText = $link.Stdout + "`n" + $link.Stderr
    [System.IO.File]::WriteAllText((Join-Path $script:BrLogs "link.err"), $linkText, $utf8)
    $warns = 0
    foreach ($line in ($link.Stderr -split '\r?\n')) {
        if ($line.Trim() -eq "") { continue }
        Write-Host $line
        $warns++
        if ($warns -ge 5) { break }
    }
    if ($link.ExitCode -ne 0) { throw "PARADA: el enlace fallo.`n$(Get-TextTail $linkText 30)" }

    Write-BuildLog "=== 6. checks on the DLL"
    if (-not (Test-PeMachine $staged)) { throw "PARADA: el fichero no es un PE x64 (MZ / machine 0x8664)." }
    $len = (Get-Item -LiteralPath $staged).Length
    if ($len -lt 1MB -or $len -gt 800MB) {
        throw "PARADA: la DLL ocupa $len bytes. Se esperaba entre 1 MB y 800 MB."
    }
    $od = Invoke-Native -File $script:BrObjdump -ArgList @("-p", (Convert-FwdPath $staged)) -AllowFail
    if ($od.ExitCode -ne 0) { throw "PARADA: objdump -p fallo.`n$(Get-TextTail $od.Stderr 20)" }
    $dump = $od.Stdout
    if ($dump -notmatch '(?m)^ImageBase\s+([0-9A-Fa-fx]+)') { throw "PARADA: objdump no mostro ImageBase." }
    $ibHex = $Matches[1] -replace '^0x', ''
    $ib = [Convert]::ToUInt64($ibHex, 16)
    if ($ib -ne [uint64]0x10000000) {
        throw ("PARADA: ImageBase es 0x" + $ib.ToString("X") + " y tiene que ser 0x10000000.")
    }
    Write-BuildLog "  ImageBase 0x10000000"
    $charParsed = $false
    $charVal = [uint32]0
    if ($dump -match '(?m)^DllCharacteristics\s+([0-9A-Fa-fx]+)') {
        $chHex = $Matches[1] -replace '^0x', ''
        $charVal = [Convert]::ToUInt32($chHex, 16)
        $charParsed = $true
    }
    if ($charParsed) {
        Write-BuildLog ("  DllCharacteristics 0x{0:X}" -f $charVal)
        if ((($charVal -band 0x0040) -ne 0) -or (($charVal -band 0x0020) -ne 0)) {
            throw "PARADA: la DLL tiene DYNAMIC_BASE o HIGH_ENTROPY_VA. La base fija no quedo aplicada."
        }
    } else {
        Write-BuildLog "  DllCharacteristics: no pude leer el numero. No paro por eso."
        if ($dump -match 'DYNAMIC_BASE' -or $dump -match 'HIGH_ENTROPY_VA') {
            throw "PARADA: objdump menciona DYNAMIC_BASE o HIGH_ENTROPY_VA."
        }
    }
    $exportCount = Test-ExportSet -Dll $staged -ExportsPath $ExportsPath -DumpText $dump
    Write-BuildLog ("  exports " + $exportCount)
    $nmText = Invoke-Native -File $script:BrNm -ArgList @("-n", "--defined-only", (Convert-FwdPath $staged)) -AllowFail
    if ($nmText.ExitCode -ne 0) { throw "PARADA: nm fallo.`n$(Get-TextTail $nmText.Stderr 20)" }
    $nmPath = Join-Path $BuildDir "nm.txt"
    [System.IO.File]::WriteAllText($nmPath, $nmText.Stdout, $utf8)
    $mapPath = $staged + ".map"
    $rb = Invoke-BridgePy @($toolsPy, "rollback", (Convert-FwdPath $nmPath), (Convert-FwdPath $mapPath))
    if ($rb.ExitCode -ne 0) { throw "PARADA: rollback ranges do not hold what they must" }

    Write-BuildLog "=== 7. layout dump"
    $layout = Join-Path $BuildDir "layout_dump.exe"
    $ldc = Invoke-Native -File $script:BrCc -ArgList @(
        "-O0", $includeBridge, "-o", (Convert-FwdPath $layout),
        (Convert-FwdPath (Join-Path $srcDir "layout_dump.c")), "-static"
    ) -WorkDir $MeleeRoot -AllowFail
    if ($ldc.ExitCode -ne 0) { throw "PARADA: layout_dump no compilo.`n$(Get-TextTail $ldc.Stderr 30)" }
    $md5After = Get-Md5File $gameSrc
    if ($md5Before -ne $md5After) {
        throw "PARADA: build-win\libmelee_game.a cambio durante el puente."
    }
    Write-BuildLog ("build-win/libmelee_game.a untouched (md5 " + $md5After + ")")
    $sha = Get-Sha256File $staged
    return [pscustomobject]@{
        StagedDll = $staged
        Sha256 = $sha
        Bytes = $len
        ImageBase = "0x10000000"
        ExportCount = $exportCount
        GccVersion = $GccVersion
    }
}
