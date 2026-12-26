# SPDX-License-Identifier: GPL-3.0-or-later
# Python and the .NET SDK for a PC that lacks them. Dot-sourced by Setup-Terrasmash.ps1 and Build-Terrasmash.ps1.
# Both are the official ZIP builds, checked against the digests below and extracted inside the player's data
# folder: no administrator rights, no installer window, nothing in PATH or the registry. Deleting the data folder
# removes them. A Python or SDK that the PC already has is always used first.
# The Python version, address and SHA-256 are the ones of native\pins.ps1 (only Setup needs them).

# The last .NET 8 SDK. Address and SHA-512 from Microsoft's release-metadata/8.0/releases.json.
$script:DotNetSdkVersion = '8.0.428'
$script:DotNetSdkUrl = "https://builds.dotnet.microsoft.com/dotnet/Sdk/$($script:DotNetSdkVersion)/dotnet-sdk-$($script:DotNetSdkVersion)-win-x64.zip"
$script:DotNetSdkSha512 = 'cce1dc5cfb2c5b73ddd9d3658f6009deb85be3a58dbec44a6dfe3910bb32b044ad2fc6bb28c77aded70c73270a204d207fe790dcb82ffca6c7b42c1335b51c21'
# Not extracted: web, F#, project templates, extra tools and translated messages. The converters and the mod use none of
# them, they are more than half of the files, and their long paths would not fit in Windows' 260 characters.
# packs/Microsoft.AspNetCore.App.Ref stays: every build asks for it, and without it NuGet would download it.
$script:DotNetSdkSkip = '(?i)^(sdk/[^/]+/(DotnetTools|FSharp|Containers)/|sdk/[^/]+/Sdks/Microsoft\.NET\.Sdk\.BlazorWebAssembly/|shared/Microsoft\.AspNetCore|templates/)|\.resources\.dll$'
# The longest path that is left has 126 characters. A longer data folder keeps the SDK under %LOCALAPPDATA%.
$script:DotNetMaxRootChars = 110
$script:SetupToolMarker = '.terrasmash-extracted'
$script:SetupToolTries = 3
$script:PortableDotNetExe = $null

function Get-PortablePythonExe { param([string]$DataRoot) return [System.IO.Path]::Combine($DataRoot, 'toolchain', 'python-setup', 'python.exe') }
function Get-PortableDotNetExe {
    param([string]$DataRoot)
    if ($DataRoot.Length -gt $script:DotNetMaxRootChars -and -not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        return [System.IO.Path]::Combine($env:LOCALAPPDATA, 'Terrasmash', 'work', 'dotnet', 'dotnet.exe')
    }
    return [System.IO.Path]::Combine($DataRoot, 'toolchain', 'dotnet', 'dotnet.exe')
}

function Test-SetupToolReady {
    # The marker is written last, with the digest of the ZIP: a cut extraction or another version does not match.
    param([string]$Exe, [string]$Digest)
    $marker = Join-Path (Split-Path -Parent $Exe) $script:SetupToolMarker
    if (-not [System.IO.File]::Exists($Exe) -or -not [System.IO.File]::Exists($marker)) { return $false }
    return ([System.IO.File]::ReadAllText($marker).Trim() -eq $Digest)
}

function Use-PortableDotNet {
    # Makes the copy in the data folder, when it is complete, one more candidate of Get-DotNetSdk.
    param([string]$DataRoot)
    $script:PortableDotNetExe = $null
    $exe = Get-PortableDotNetExe $DataRoot
    if (-not (Test-SetupToolReady $exe $script:DotNetSdkSha512)) { return $false }
    $script:PortableDotNetExe = $exe
    # Only this process and the ones it starts: the first run must not add a developer certificate to the player's
    # Windows, print a welcome text or send telemetry.
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    return $true
}

function Get-SetupFileDigest {
    # Lowercase hex; the length of the expected digest says which algorithm it is.
    param([string]$Path, [string]$Expected)
    if ($Expected.Length -eq 128) { $algo = [System.Security.Cryptography.SHA512]::Create() } else { $algo = [System.Security.Cryptography.SHA256]::Create() }
    $stream = [System.IO.File]::OpenRead($Path)
    try { return ([BitConverter]::ToString($algo.ComputeHash($stream)) -replace '-', '').ToLowerInvariant() }
    finally { $stream.Dispose(); $algo.Dispose() }
}

function Receive-SetupPart {
    # One HTTPS GET into $Partial. What an earlier try left there is continued when the server allows it.
    param([string]$Url, [string]$Partial)
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $have = [int64]0
    if ([System.IO.File]::Exists($Partial)) { $have = (New-Object System.IO.FileInfo $Partial).Length }
    $request = [System.Net.HttpWebRequest][System.Net.WebRequest]::Create($Url)
    $request.UserAgent = 'TerrasmashSetup/1.0'
    $request.Timeout = 60000
    $request.ReadWriteTimeout = 60000
    if ($have -gt 0) { $request.AddRange($have) }
    $response = $null; $stream = $null; $file = $null
    try {
        $response = [System.Net.HttpWebResponse]$request.GetResponse()
        $mode = [System.IO.FileMode]::Append
        if ([int]$response.StatusCode -ne 206) { $have = [int64]0; $mode = [System.IO.FileMode]::Create }
        $total = $have + [int64]$response.ContentLength
        $stream = $response.GetResponseStream()
        $file = [System.IO.File]::Open($Partial, $mode, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        $buffer = New-Object byte[] 1048576
        $next = [int64]([math]::Floor($have / 50MB) + 1) * 50MB
        while (($n = $stream.Read($buffer, 0, $buffer.Length)) -gt 0) {
            $file.Write($buffer, 0, $n)
            $have += $n
            if ($have -ge $next -and $total -gt $have) {
                Write-Step ('  {0} of {1} MB' -f [int]($have / 1MB), [int]($total / 1MB))
                $next += 50MB
            }
        }
        # A connection that closes early ends the loop without an error.
        if ($response.ContentLength -ge 0 -and $have -ne $total) { throw 'the connection was cut' }
    } finally {
        if ($file) { $file.Dispose() }
        if ($stream) { $stream.Dispose() }
        if ($response) { $response.Dispose() }
    }
}

function Receive-SetupZip {
    # Leaves $Dest with the expected digest, or throws. A good file from an earlier run is not downloaded again.
    param([string]$Url, [string]$Dest, [string]$Digest)
    if ([System.IO.File]::Exists($Dest)) {
        if ((Get-SetupFileDigest $Dest $Digest) -eq $Digest) { return }
        [System.IO.File]::Delete($Dest)
    }
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Dest)) | Out-Null
    $partial = $Dest + '.partial'
    $why = ''
    for ($try = 1; $try -le $script:SetupToolTries; $try++) {
        try {
            Receive-SetupPart -Url $Url -Partial $partial
        } catch {
            $base = $_.Exception.GetBaseException()
            $why = $base.Message
            # 416: the partial file is already as long as the real one (or longer). The digest below decides.
            $status = 0
            if ($base -is [System.Net.WebException] -and $base.Response) { $status = [int]([System.Net.HttpWebResponse]$base.Response).StatusCode }
            if ($status -ne 416) {
                if ($try -lt $script:SetupToolTries) { Write-Step "  The download was interrupted ($why). Trying again." }
                continue
            }
        }
        if ((Get-SetupFileDigest $partial $Digest) -eq $Digest) {
            [System.IO.File]::Move($partial, $Dest)
            return
        }
        [System.IO.File]::Delete($partial)
        $why = 'the downloaded file does not match its official digest'
    }
    throw $why
}

function Expand-SetupZip {
    # Extracts into an empty $Dir, without the entries that match $Skip. The marker goes last.
    param([string]$Zip, [string]$Dir, [string]$Digest, [string]$Skip)
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    # The marker first: a delete that stops halfway must not leave it vouching for the rest.
    $marker = Join-Path $Dir $script:SetupToolMarker
    if ([System.IO.File]::Exists($marker)) { [System.IO.File]::Delete($marker) }
    if ([System.IO.Directory]::Exists($Dir)) { [System.IO.Directory]::Delete($Dir, $true) }
    $base = [System.IO.Path]::GetFullPath($Dir).TrimEnd('\') + '\'
    $archive = [System.IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName.Replace('\', '/')
            if ($name.EndsWith('/') -or ($Skip -and $name -match $Skip)) { continue }
            $dest = [System.IO.Path]::GetFullPath((Join-Path $base $name))
            if (-not $dest.StartsWith($base, [System.StringComparison]::OrdinalIgnoreCase)) { throw "unexpected path in the ZIP: $name" }
            [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($dest)) | Out-Null
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dest)
        }
    } finally { $archive.Dispose() }
    [System.IO.File]::WriteAllText($marker, $Digest + "`n")
}

function Install-SetupPython {
    param([string]$DataRoot)
    $exe = Get-PortablePythonExe $DataRoot
    $digest = ([string]$script:PythonEmbedSha256).ToLowerInvariant()
    if (Test-SetupToolReady $exe $digest) { return }
    try {
        Write-Step "Python was not found. Downloading Python $($script:PythonEmbedVersion) from python.org (11 MB)."
        $zip = [System.IO.Path]::Combine($DataRoot, 'toolchain', 'downloads', 'python-embed.zip')
        Receive-SetupZip -Url $script:PythonEmbedUrl -Dest $zip -Digest $digest
        # Without its ._pth file this build looks for modules next to a script, like an installed Python. The generators need that.
        Expand-SetupZip -Zip $zip -Dir (Split-Path -Parent $exe) -Digest $digest -Skip '\._pth$'
        if (-not (Test-PythonCommand $exe @())) { throw 'the downloaded Python does not start' }
        Write-Step "Python $($script:PythonEmbedVersion) is ready in $(Split-Path -Parent $exe) (only for Terrasmash)."
    } catch {
        throw ("Python could not be installed ($($_.Exception.GetBaseException().Message)). Check your internet connection and run Setup again, or install Python 3.8 or newer yourself from https://www.python.org/downloads/windows/")
    }
}

function Install-SetupDotNet {
    param([string]$DataRoot)
    $exe = Get-PortableDotNetExe $DataRoot
    if (Use-PortableDotNet $DataRoot) { return }
    try {
        Write-Step "The .NET 8 SDK was not found. Downloading version $($script:DotNetSdkVersion) from Microsoft (272 MB). This can take several minutes."
        $zip = [System.IO.Path]::Combine($DataRoot, 'toolchain', 'downloads', 'dotnet-sdk.zip')
        Receive-SetupZip -Url $script:DotNetSdkUrl -Dest $zip -Digest $script:DotNetSdkSha512
        Write-Step 'Extracting the .NET SDK.'
        Expand-SetupZip -Zip $zip -Dir (Split-Path -Parent $exe) -Digest $script:DotNetSdkSha512 -Skip $script:DotNetSdkSkip
        if (-not (Use-PortableDotNet $DataRoot) -or -not (Test-DotNetSdk $exe)) { throw 'the downloaded .NET SDK does not start' }
        [System.IO.File]::Delete($zip)
        Write-Step "The .NET SDK $($script:DotNetSdkVersion) is ready in $(Split-Path -Parent $exe) (only for Terrasmash). Microsoft's license is in LICENSE.txt there."
    } catch {
        throw ("The .NET 8 SDK could not be installed ($($_.Exception.GetBaseException().Message)). Check your internet connection and run Setup again, or install the SDK (x64) yourself from https://dotnet.microsoft.com/download/dotnet/8.0")
    }
}
