#requires -Version 5.1
# SPDX-License-Identifier: GPL-3.0-or-later
# Player setup, four steps. Each one is skipped when its output is already there.
#   1. Disc image (GALE01, version byte 0x02) -> <data>\files   via source\tools\extract_iso.py
#      main.dol is included. The DLL build reads <data>\files\main.dol.
#   2. Build-MeleeCore.bat          -> <data>\native\melee_core.dll
#   3. Converters and generators    -> css, hud, models\mtbm, results, audio_us, sss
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
    throw 'Hace falta Python 3.8 o mas nuevo (el comando py -3 o python). No lo descargo.'
}

function Invoke-Python {
    param($Python, [string[]]$Arguments)
    & $Python.File @($Python.Pre + @('-I') + $Arguments)
    if ($LASTEXITCODE -ne 0) { throw "Python salio con codigo $LASTEXITCODE" }
}

function Invoke-PythonText {
    param($Python, [string[]]$Arguments)
    # 2>&1 plus ErrorAction Stop would abort before we can read a "corto" line.
    $ErrorActionPreference = 'Continue'
    $lines = @()
    try {
        $lines = @(& $Python.File @($Python.Pre + @('-I') + $Arguments) 2>&1)
    } catch {
        throw ("Python salio con error: " + $_.Exception.Message)
    }
    $code = $LASTEXITCODE
    foreach ($line in $lines) { Write-Host ([string]$line) }
    if ($code -ne 0) { throw "Python salio con codigo $code" }
    # @() keeps a one-line run as an array. A bare string -join would split characters.
    return (@($lines | ForEach-Object { [string]$_ }) -join "`n")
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
        if ($n -lt 8) { throw 'La imagen es demasiado corta para tener cabecera de GameCube.' }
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
            throw 'Pasa -Iso <ruta> con la imagen de tu disco (ISO o GCM sin comprimir).'
        }
        Write-Step ''
        Write-Step 'Ruta de TU disco de Super Smash Bros. Melee, NTSC-U 1.02 (identificador GALE01).'
        Write-Step 'Tiene que ser una imagen ISO o GCM sin comprimir, de tu propia copia.'
        Write-Step 'Un .rvz o un .ciso no sirve. Este script no convierte esos formatos y no enlaza descargas.'
        $path = Read-Host 'Imagen'
    }
    if ($null -eq $path) { $path = '' }
    $path = $path.Trim().Trim('"').Trim("'")
    if ([string]::IsNullOrWhiteSpace($path)) { throw 'No indicaste la imagen del disco.' }
    if (-not [System.IO.Path]::IsPathRooted($path)) {
        $path = [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $path))
    }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "No encuentro la imagen: $path" }
    $ext = [System.IO.Path]::GetExtension($path).ToLowerInvariant()
    if ($ext -in @('.rvz', '.ciso', '.gcz', '.wia', '.wbfs', '.nkit')) {
        throw ("{0} esta comprimida ({1}). Hace falta una imagen ISO o GCM sin comprimir, de tu disco, de {2} bytes. Este script no convierte RVZ y no enlaza sitios de descarga." -f $path, $ext, $script:RawDiscBytes)
    }
    $header = Read-DiscHeader $path
    if ($header.Id -ne 'GALE01') {
        throw ("La cabecera dice '{0}', no GALE01. Hace falta tu disco de Melee NTSC-U 1.02. No comparo hashes." -f $header.Id)
    }
    if ($header.Version -ne 2) {
        throw ("GALE01 con byte de version 0x{0:X2}. Hace falta 0x02 (NTSC 1.02). No comparo hashes." -f $header.Version)
    }
    if ($header.Size -ne $script:RawDiscBytes -and -not $AllowOddSize) {
        throw ("El tamano es {0} bytes y una imagen cruda NTSC 1.02 mide {1}. Si estas seguro de que es tu volcado sin comprimir, repite con -AllowOddSize." -f $header.Size, $script:RawDiscBytes)
    }
    $header.Path = $path
    return $header
}

function Find-HsdRawDll {
    param([string]$Explicit, [string]$DataRoot)
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        if (-not (Test-Path -LiteralPath $Explicit -PathType Leaf)) { throw "No esta el archivo de -HsdRaw: $Explicit" }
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
    & $DotNet $Dll @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$([System.IO.Path]::GetFileName($Dll)) salio con codigo $LASTEXITCODE" }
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
    & $Sdk build $Csproj -c Release "-p:HsdRaw=$Hsd" -o $outProp "-p:BaseIntermediateOutputPath=$objProp" "-p:IntermediateOutputPath=$objProp" "-p:MSBuildProjectExtensionsPath=$objProp" --nologo -v m
    if ($LASTEXITCODE -ne 0) { throw "No compilo $Csproj" }
    $dll = Join-Path $outDir "$name.dll"
    if (-not (Test-Path -LiteralPath $dll)) { throw "No aparecio $dll" }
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

function Invoke-GenerateMd {
    param([string]$Doc, [hashtable]$Tokens)
    if (-not (Test-Path -LiteralPath $Doc)) { return $false }
    $text = [System.IO.File]::ReadAllText($Doc)
    $ran = $false
    foreach ($raw in ($text -split "`r`n|`n|`r")) {
        $line = $raw.Trim()
        if ($line -match '^```') { continue }
        if ($line -notmatch '^(python|py|dotnet)\b') { continue }
        $cmd = $line
        foreach ($key in @($Tokens.Keys)) {
            $val = [string]$Tokens[$key]
            if ($val -match '[\s&]') { $val = '"' + ($val -replace '"', '') + '"' }
            $cmd = $cmd.Replace('{' + $key + '}', $val)
        }
        if ($cmd -match '[<>]') { continue }
        Write-Step "GENERATE.md: $cmd"
        & cmd.exe /c $cmd
        if ($LASTEXITCODE -ne 0) { throw "GENERATE.md salio con codigo $LASTEXITCODE ($cmd)" }
        $ran = $true
    }
    return $ran
}

function Test-ConverterCurrent {
    # Skip only when the marker exists and it was produced from this same extract.
    # A new disc image (different stamp) forces the converter to run again.
    param([string]$DataRoot, [string]$StampName, [string]$Marker, [string]$ExtractToken)
    if ($script:Rebuild) { return $false }
    if (-not (Test-Path -LiteralPath $Marker)) { return $false }
    $saved = Read-Stamp $DataRoot $StampName
    if ([string]::IsNullOrWhiteSpace($saved)) { return $false }
    if ([string]::IsNullOrWhiteSpace($ExtractToken)) { return $true }
    return $saved -eq $ExtractToken
}

function Get-ConverterStampValue {
    param([string]$ExtractToken)
    if ([string]::IsNullOrWhiteSpace($ExtractToken)) { return 'sin-marca' }
    return $ExtractToken
}

function Invoke-Setup {
    # $imagePath is a copy of the -Iso argument. Do not assign to $Iso in this function:
    # PowerShell would then treat every $Iso read as that local.
    $imagePath = $script:Iso
    Write-Step 'Terrasmash: preparacion del jugador'
    $data = Resolve-TerrasmashRoot -Root $Root -ChangeRoot:$ChangeRoot
    $files = Join-Path $data 'files'
    $dll = Join-Path $data 'native\melee_core.dll'

    Write-Step ''
    Write-Step '[1/4] Imagen del disco -> files'
    $extractToken = Read-Stamp $data 'extract.txt'
    $header = $null
    $plco = Join-Path $files 'PlCo.dat'
    $mainDol = Join-Path $files 'main.dol'
    if ([string]::IsNullOrWhiteSpace($imagePath) -and -not (Test-Path -LiteralPath $mainDol) -and $extractToken) {
        $savedPath = ($extractToken -split '\|', 2)[0]
        if (Test-Path -LiteralPath $savedPath -PathType Leaf) { $imagePath = $savedPath }
    }
    if ($SkipDisc) {
        Write-Step 'Paso omitido (-SkipDisc).'
    } elseif ((Test-Path -LiteralPath $plco) -and (Test-Path -LiteralPath $mainDol) -and $extractToken -and -not $Rebuild -and [string]::IsNullOrWhiteSpace($imagePath)) {
        Write-Step "Ya esta: $files (marca $extractToken). Paso omitido. -Rebuild o -Iso para repetir."
    } else {
        $python = Find-Python
        $header = Resolve-DiscImage $imagePath
        $token = '{0}|{1}|{2}' -f $header.Path, $header.Size, ([System.IO.File]::GetLastWriteTimeUtc($header.Path).Ticks)
        $have = (Test-Path -LiteralPath $plco) -and (Test-Path -LiteralPath $mainDol) -and ($extractToken -eq $token) -and -not $Rebuild
        if ($have) {
            Write-Step 'La misma imagen ya esta extraida. Paso omitido.'
        } else {
            $extractor = Join-Path $script:RepoRoot 'source\tools\extract_iso.py'
            if (-not (Test-Path -LiteralPath $extractor)) { throw "No esta nuestro lector: $extractor" }
            Write-Step "Extraigo con extract_iso.py hacia $files"
            $extractLog = ''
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
                throw "La extraccion termino pero no esta $files\PlCo.dat"
            }
            if (-not (Test-Path -LiteralPath $mainDol)) {
                $badStamp = Get-StampPath $data 'extract.txt'
                if ([System.IO.File]::Exists($badStamp)) { [System.IO.File]::Delete($badStamp) }
                throw "La extraccion termino pero no esta $files\main.dol"
            }
            Write-Stamp $data 'extract.txt' $token
            $extractToken = $token
        }
    }

    Write-Step ''
    Write-Step '[2/4] Motor nativo (Build-MeleeCore.bat)'
    if ($SkipDll) {
        Write-Step 'Paso omitido (-SkipDll).'
    } elseif ((Test-Path -LiteralPath $dll) -and -not $Rebuild) {
        Write-Step "Ya esta: $dll. Paso omitido. -Rebuild para repetir."
    } else {
        $bat = Join-Path $script:RepoRoot 'Build-MeleeCore.bat'
        if (-not (Test-Path -LiteralPath $bat)) {
            throw 'No esta Build-MeleeCore.bat junto a este archivo. Ese paso construye melee_core.dll. No puedo continuar el paso 2.'
        }
        Write-Step "Llamo a Build-MeleeCore.bat -Root (la carpeta ya esta elegida)."
        $rootForCmd = Get-CmdSafePath $data
        if ($Rebuild) {
            & cmd.exe /c "call `"$bat`" -Root `"$rootForCmd`" -Rebuild"
        } else {
            & cmd.exe /c "call `"$bat`" -Root `"$rootForCmd`""
        }
        if ($LASTEXITCODE -ne 0) { throw "Build-MeleeCore.bat salio con codigo $LASTEXITCODE" }
        if (-not (Test-Path -LiteralPath $dll)) { throw "Build-MeleeCore.bat termino pero no esta $dll" }
    }

    Write-Step ''
    Write-Step '[3/4] Conversores y generadores'
    if ($SkipConvert) {
        Write-Step 'Paso omitido (-SkipConvert).'
    } elseif (-not (Test-Path -LiteralPath (Join-Path $files 'PlCo.dat'))) {
        throw "No hay $files\PlCo.dat. Sin el disco extraido no convierto. Quita -SkipDisc o pasa -Iso."
    } else {
        $python = $null
        try { $python = Find-Python } catch {
            Write-Step $_.Exception.Message
            $script:Partial = $true
        }
        $audio = Join-Path $data 'audio_us'
        $sem = Join-Path $audio 'audio\us\smash2.sem'
        if (Test-ConverterCurrent $data 'audio.txt' $sem $extractToken) {
            Write-Step "Audio en ingles ya esta: $sem"
        } elseif (-not $python) {
            Write-Step 'Sin Python no extraigo el audio en ingles.'
        } else {
            if ([string]::IsNullOrWhiteSpace($imagePath) -and -not $header) {
                $saved = Read-Stamp $data 'extract.txt'
                if ($saved) { $imagePath = ($saved -split '\|', 2)[0] }
            }
            if ([string]::IsNullOrWhiteSpace($imagePath) -or -not (Test-Path -LiteralPath $imagePath -PathType Leaf)) {
                Write-Step 'No tengo la ruta de la imagen para el audio en ingles. Pasa -Iso para repetir solo ese paso.'
                $script:Partial = $true
            } else {
                try {
                    $audioScript = Join-Path $script:RepoRoot 'source\tools\sound_extract\extract_audio_us.py'
                    Write-Step "Audio en ingles -> $audio"
                    Invoke-Python $python @($audioScript, '--iso', $imagePath, '--out', $audio, '--flat', $files)
                    Write-Stamp $data 'audio.txt' (Get-ConverterStampValue $extractToken)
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
            Write-Step 'La DLL del motor, si el paso 2 termino, ya esta. Las pantallas y los modelos no: faltan HSDRaw.dll o el SDK de dotnet.'
            Write-Step 'Coloca HSDRaw.dll en <datos>\toolchain\HSDRaw.dll o pasa -HsdRaw <ruta>, instala el SDK de .NET 8, y vuelve a ejecutar.'
            Write-Step 'No intento instalar nada.'
            $script:Partial = $true
        } else {
            $tools = Join-Path $script:RepoRoot 'source\tools'
            $jobs = @(
                @{ Name = 'css'; Csproj = (Join-Path $tools 'css_convert\CssConvert.csproj'); Out = (Join-Path $data 'css'); Marker = 'convert_log.txt'; Args = @('--disc', $files, '--out', (Join-Path $data 'css')) },
                @{ Name = 'hud'; Csproj = (Join-Path $tools 'hud_convert\HudConvert.csproj'); Out = (Join-Path $data 'hud'); Marker = 'convert_log.txt'; Args = @('--disc', $files, '--out', (Join-Path $data 'hud')) },
                @{ Name = 'sss'; Csproj = (Join-Path $tools 'sss_convert\SssConvert.csproj'); Out = (Join-Path $data 'sss'); Marker = 'convert_log.txt'; Args = @('--disc', $files, '--out', (Join-Path $data 'sss')) }
            )
            foreach ($job in $jobs) {
                $marker = Join-Path $job.Out $job.Marker
                if (Test-ConverterCurrent $data ($job.Name + '.txt') $marker $extractToken) {
                    Write-Step ("Ya esta: {0}. Paso omitido." -f $marker)
                    continue
                }
                try {
                    Write-Step ("Convierto {0} -> {1}" -f $job.Name, $job.Out)
                    $dllPath = Build-Converter $sdk $job.Csproj $hsd $data
                    Invoke-Tool $runner $dllPath $job.Args
                    Write-Stamp $data ($job.Name + '.txt') (Get-ConverterStampValue $extractToken)
                } catch {
                    Write-Step ("ERROR en {0}: {1}" -f $job.Name, $_.Exception.Message)
                    $script:Partial = $true
                }
            }

            $models = Join-Path $data 'models\mtbm'
            $modelMarker = Join-Path $models 'Mr\PlMrNr.mtbm'
            if (Test-ConverterCurrent $data 'models.txt' $modelMarker $extractToken) {
                Write-Step "Modelos ya estan: $modelMarker"
            } else {
                try {
                    Write-Step "Modelos -> $models (los 26 luchadores; tarda)"
                    $modelProj = Join-Path $tools 'model_convert\MeleeModelConvert.csproj'
                    $modelDll = Build-Converter $sdk $modelProj $hsd $data
                    Invoke-Tool $runner $modelDll @($files, $models)
                    Invoke-Tool $runner $modelDll @('--effects', $files, $models)
                    Invoke-Tool $runner $modelDll @('--common', $files, $models)
                    Invoke-Tool $runner $modelDll @('--kirby-copies', $files, $models)
                    Write-Stamp $data 'models.txt' (Get-ConverterStampValue $extractToken)
                } catch {
                    Write-Step ("ERROR en modelos: " + $_.Exception.Message)
                    $script:Partial = $true
                }
            }

            $results = Join-Path $data 'results'
            $resultMarker = Join-Path $results 'convert_log.txt'
            if (Test-ConverterCurrent $data 'results.txt' $resultMarker $extractToken) {
                Write-Step "Resultados ya estan: $resultMarker"
            } else {
                try {
                    $scripts = Find-HsdScripts $hsd
                    $resultProj = Join-Path $tools 'result_convert\ResultConvert.csproj'
                    $resultDll = Build-Converter $sdk $resultProj $hsd $data
                    $resultArgs = @('--disc', $files, '--out', $results)
                    if ($scripts) {
                        Write-Step "Resultados -> $results (con los descriptores de HSDLib)"
                        $resultArgs += @('--scripts', $scripts)
                    } else {
                        Write-Step 'No estan command_fighter.yml / command_controls.yml junto a HSDRaw. Convierto los letreros y omito las poses.'
                        $resultArgs += '--no-poses'
                        $script:Partial = $true
                    }
                    Invoke-Tool $runner $resultDll $resultArgs
                    Write-Stamp $data 'results.txt' (Get-ConverterStampValue $extractToken)
                } catch {
                    Write-Step ("ERROR en resultados: " + $_.Exception.Message)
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
            models  = (Join-Path $data 'models\mtbm')
            results = (Join-Path $data 'results')
            audio   = (Join-Path $data 'audio_us')
            sss     = (Join-Path $data 'sss')
            hsdraw  = $(if ($hsd) { $hsd } else { '' })
        }
        $ranDoc = $false
        try {
            if (-not $python) {
                Write-Step 'Sin Python no corro GENERATE.md ni gen_common.py.'
            } elseif (Test-Path -LiteralPath $genDoc) {
                $ranDoc = Invoke-GenerateMd $genDoc $tokens
                if (-not $ranDoc) { Write-Step 'GENERATE.md no tiene lineas ejecutables (python/dotnet). Sigo con gen_common.py si el fuente es un stub.' }
            } else {
                Write-Step 'No esta source\tools\GENERATE.md. No invento la salida de los generadores de movimientos.'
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
                    Write-Step 'MeleeCommon.cs sigue siendo la tabla del arbol. No la sobrescribo. Cuando GENERATE.md diga la salida, ese archivo manda.'
                }
                Write-Step 'gen_moves.py, gen_actions.py y gen_clips.py leen moves_all.json, un directorio de animaciones y un GLB (MoveCli, AnimCli, GlbCli). Esas herramientas no estan en este arbol: ese paso queda pendiente.'
                Write-Step 'gen_bones.py y gen_hud.py tampoco: piden un GLB o la salida de HudCli.'
            }
        } catch {
            Write-Step ("ERROR en generadores: " + $_.Exception.Message)
            $script:Partial = $true
        }
    }

    Write-Step ''
    Write-Step '[4/4] Mod (Build-Terrasmash.bat)'
    if ($SkipMod) {
        Write-Step 'Paso omitido (-SkipMod).'
    } else {
        $buildBat = Join-Path $script:RepoRoot 'Build-Terrasmash.bat'
        $rootForCmd = Get-CmdSafePath $data
        if ($Rebuild) {
            & cmd.exe /c "call `"$buildBat`" -Rebuild -DataRoot `"$rootForCmd`""
        } else {
            & cmd.exe /c "call `"$buildBat`" -SkipIfCurrent -DataRoot `"$rootForCmd`""
        }
        if ($LASTEXITCODE -ne 0) { throw "Build-Terrasmash.bat salio con codigo $LASTEXITCODE" }
    }

    Write-Step ''
    if ($script:Partial) {
        Write-Step 'Termino a medias: el mod y, si el paso 2 corrio, la DLL. Falta alguna conversion o un generador (HSDRaw, el SDK, el audio, las poses o GENERATE.md).'
        Write-Step "Datos: $data"
        return 3
    }
    Write-Step "Listo. Datos: $data"
    Write-Step 'Activa Melee Terraria en el menu Mods de tModLoader. Los scripts no modifican enabled.json.'
    return 0
}

try {
    $exitCode = Invoke-Setup
    exit $exitCode
} catch {
    Write-Host ("ERROR: " + $_.Exception.Message)
    exit 1
}
