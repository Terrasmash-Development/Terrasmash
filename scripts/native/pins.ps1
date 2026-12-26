# SPDX-License-Identifier: GPL-3.0-or-later
# Pins for Build-MeleeCore. Dot-source from Build-MeleeCore.ps1.
# WinLibs zip size and sha256 are the values recorded for the zip twin of the
# 16.2.0 posix UCRT r2 release. Save-GoodZip and the Aurora check before ninja
# also require a 64-hex SHA-256. An empty pin stops the script there. The
# Python embeddable, the melee-pc archive and the three Aurora prebuilts had
# no digest in the files this task could read; those stay empty until a digest
# is written here or passed in the environment. abseil-cpp is separate: see
# AbseilSha256 below.

$script:WinLibsUrl = "https://github.com/brechtsanders/winlibs_mingw/releases/download/16.2.0posix-14.0.0-ucrt-r2/winlibs-x86_64-posix-seh-gcc-16.2.0-mingw-w64ucrt-14.0.0-r2.zip"
$script:WinLibsSha256 = "d5dbafc4a170e762ca6143151ec918fb9e2c72736fb14cd704abebc6bdd5276a"
$script:WinLibsBytes = 273613326

$script:MeleeCommit = "e83383539a4fd06e9bd8b28c270b3d1ecc7d3be3"
$script:MeleeZipUrl = "https://github.com/999sian/melee-pc/archive/$($script:MeleeCommit).zip"
$script:MeleeZipSha256 = "d34d92d3ff16cbff4e1dc4c4ae6bd37201b77007ad3d71d958d77813f083a5b9"

$script:PythonEmbedVersion = "3.12.7"
$script:PythonEmbedUrl = "https://www.python.org/ftp/python/$($script:PythonEmbedVersion)/python-$($script:PythonEmbedVersion)-embed-amd64.zip"
$script:PythonEmbedSha256 = "0d57bb6cb078b74d23dbfe91f77d6780d45bed328911609f1f7ee2ba1606bf44"

# The one free-space floor of the whole install (Setup and this script), checked once before anything is
# downloaded: 8 GiB on the drive of the player data root. The compiler, its downloads and the build take
# about 1.7 GB (measured); the disc extract 1.46 GB; the converted files are not measured, so this is a
# margin. What the data folder already holds is subtracted. NativeMinFreeBytes is the part for the compiler
# and the build when they live on another drive than the data folder (a data path with spaces).
# Override with TERRASMASH_MIN_FREE_BYTES (integer bytes).
$script:MinFreeBytes = 8GB
$script:NativeMinFreeBytes = 3GB
$script:MtbMinor = 50

# Windows x64, commit e833835, auto provider. melee-windows-native.cmake sets
# CMAKE_SYSTEM_PROCESSOR AMD64. Dawn/SDL3/nod URLs are the ones AuroraDawnProvider,
# AuroraSDL3Provider and AuroraNodProvider build from AuroraDependencyVersions.
$script:AuroraDawnUrl = "https://github.com/encounter/dawn/releases/download/v20260807.225922/dawn-windows-amd64.tar.gz"
$script:AuroraDawnSha256 = "42a7a295c87b2e8a36312e2f84a5823aac63325e8e1d271bc7ced6f83bfb075f"
$script:AuroraSdl3Url = "https://github.com/encounter/sdl3-build/releases/download/v3.4.10/SDL3-windows-amd64.tar.gz"
$script:AuroraSdl3Sha256 = "5a641c2355b4cf3e710662f1b29d1255448ca55d9f34f1c62cd29668eaa3aabb"
$script:AuroraNodUrl = "https://github.com/encounter/nod/releases/download/v2.0.0-alpha.12/libnod-windows-x86_64.tar.gz"
$script:AuroraNodSha256 = "c9dfecf8e52066a5222f3cb1cad18d0740c958ce65bf60cb84e780a3856ed881"

# abseil-cpp 20240722.0 is the git archive FetchContent declares when Dawn's
# package does not already provide absl::flat_hash_map and absl::btree.
# GitHub does not promise a stable checksum for that archive. Empty does not
# stop Save-GoodZip: configure refuses the download until a 64-hex digest is
# written here or passed in TERRASMASH_ABSEIL_SHA256. A digest inserts URL_HASH
# and Build-MeleeCore.ps1 downloads the archive itself.
$script:AbseilUrl = "https://github.com/abseil/abseil-cpp/archive/refs/tags/20240722.0.tar.gz"
$script:AbseilSha256 = "f50e5ac311a81382da7fa75b97310e4b9006474f9560ac46f54a9967f07d4ae3"

if ($env:TERRASMASH_MELEE_ZIP_SHA256) { $script:MeleeZipSha256 = $env:TERRASMASH_MELEE_ZIP_SHA256.Trim() }
if ($env:TERRASMASH_PYTHON_SHA256) { $script:PythonEmbedSha256 = $env:TERRASMASH_PYTHON_SHA256.Trim() }
if ($env:TERRASMASH_DAWN_SHA256) { $script:AuroraDawnSha256 = $env:TERRASMASH_DAWN_SHA256.Trim() }
if ($env:TERRASMASH_SDL3_SHA256) { $script:AuroraSdl3Sha256 = $env:TERRASMASH_SDL3_SHA256.Trim() }
if ($env:TERRASMASH_NOD_SHA256) { $script:AuroraNodSha256 = $env:TERRASMASH_NOD_SHA256.Trim() }
if ($env:TERRASMASH_ABSEIL_SHA256) { $script:AbseilSha256 = $env:TERRASMASH_ABSEIL_SHA256.Trim() }
if ($env:TERRASMASH_MIN_FREE_BYTES) {
    $script:MinFreeBytes = [int64]$env:TERRASMASH_MIN_FREE_BYTES
    if ($script:NativeMinFreeBytes -gt $script:MinFreeBytes) { $script:NativeMinFreeBytes = $script:MinFreeBytes }
}

# What decides the content of melee_core.dll: the native sources, these build scripts and the pins above
# (with any environment override). Build-MeleeCore stores it next to the DLL when it finishes, and Setup
# rebuilds the DLL when the stored value differs from the one of the checkout it runs from.
# Needs Get-TerrasmashTreeHash from scripts\common\TerrasmashRoot.ps1.
function Get-TerrasmashNativeFingerprint {
    param([Parameter(Mandatory = $true)][string]$RepoRoot)
    if (-not (Get-Command Get-TerrasmashTreeHash -ErrorAction SilentlyContinue)) {
        throw 'Get-TerrasmashTreeHash is missing: scripts\common\TerrasmashRoot.ps1 was not loaded.'
    }
    $salt = @(
        'native-fingerprint-1',
        $script:WinLibsUrl, $script:WinLibsSha256, [string]$script:WinLibsBytes,
        $script:MeleeCommit, $script:MeleeZipUrl, $script:MeleeZipSha256,
        $script:PythonEmbedVersion, $script:PythonEmbedUrl, $script:PythonEmbedSha256,
        [string]$script:MtbMinor,
        $script:AuroraDawnUrl, $script:AuroraDawnSha256,
        $script:AuroraSdl3Url, $script:AuroraSdl3Sha256,
        $script:AuroraNodUrl, $script:AuroraNodSha256,
        $script:AbseilUrl, $script:AbseilSha256
    ) -join "`n"
    return (Get-TerrasmashTreeHash -BaseDir $RepoRoot -Paths @('native', 'scripts\native') -Salt $salt)
}

# Configure-time FetchContent on the Windows package path (auto provider).
# AllowVar: the declare stores ${AURORA_*_PACKAGE_URL}; VersionText must still
# be the current argument in AuroraDependencyVersions.cmake. Other hashes are
# the URL_HASH lines in extern/aurora/extern/CMakeLists.txt at this melee pin
# (libpng's hash is lowercased here; CMake compares hashes in lowercase).
$script:AuroraLocalFetch = @(
    @{
        Name = "dawn_prebuilt"; Rel = "extern\aurora\cmake\AuroraDawnProvider.cmake"
        Url = $script:AuroraDawnUrl; Sha = $script:AuroraDawnSha256; Label = "Dawn"; AllowVar = $true
        VersionText = 'AURORA_DAWN_VERSION "v20260807.225922"'
    },
    @{
        Name = "sdl3_prebuilt"; Rel = "extern\aurora\cmake\AuroraSDL3Provider.cmake"
        Url = $script:AuroraSdl3Url; Sha = $script:AuroraSdl3Sha256; Label = "SDL3"; AllowVar = $true
        VersionText = 'AURORA_SDL3_VERSION "3.4.10"'
    },
    @{
        Name = "nod_prebuilt"; Rel = "extern\aurora\cmake\AuroraNodProvider.cmake"
        Url = $script:AuroraNodUrl; Sha = $script:AuroraNodSha256; Label = "nod"; AllowVar = $true
        VersionText = 'AURORA_NOD_VERSION "v2.0.0-alpha.12"'
    },
    @{
        Name = "abseil-cpp"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = $script:AbseilUrl; Sha = $script:AbseilSha256; Label = "abseil-cpp"; AllowVar = $false
    },
    @{
        Name = "xxhash"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://github.com/Cyan4973/xxHash/archive/refs/tags/v0.8.3.tar.gz"
        Sha = "aae608dfe8213dfd05d909a57718ef82f30722c392344583d3f39050c7f29a80"
        Label = "xxhash"; AllowVar = $false
    },
    @{
        Name = "fmt"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://github.com/fmtlib/fmt/archive/refs/tags/12.1.0.tar.gz"
        Sha = "ea7de4299689e12b6dddd392f9896f08fb0777ac7168897a244a6d6085043fea"
        Label = "fmt"; AllowVar = $false
    },
    @{
        Name = "ZLIB"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://github.com/zlib-ng/zlib-ng/archive/refs/tags/2.3.3.tar.gz"
        Sha = "f9c65aa9c852eb8255b636fd9f07ce1c406f061ec19a2e7d508b318ca0c907d1"
        Label = "zlib"; AllowVar = $false
    },
    @{
        Name = "PNG"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://github.com/pnggroup/libpng/archive/refs/tags/v1.6.58.tar.gz"
        Sha = "a9d4df463d36a6e5f9c29bd6f4967312d17e996c1854f3511f833924eb1993cf"
        Label = "libpng"; AllowVar = $false
    },
    @{
        Name = "Freetype"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://files.twilitrealm.dev/freetype-2.14.3.tar.gz"
        Sha = "e61b31ab26358b946e767ed7eb7f4bb2e507da1cfefeb7a8861ace7fd5c899a1"
        Label = "Freetype"; AllowVar = $false
    },
    @{
        Name = "imgui"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://github.com/ocornut/imgui/archive/refs/tags/v1.91.9b-docking.tar.gz"
        Sha = "466fdef9b18de15f0bb6e288e3d00ffa3d82200ec458ce5e4f724a161d9528a5"
        Label = "imgui"; AllowVar = $false
    },
    @{
        Name = "sqlite3"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://sqlite.org/2026/sqlite-amalgamation-3510300.zip"
        Sha = "acb1e6f5d832484bf6d32b681e858c38add8b2acdfd42ac5df24b8afb46552b4"
        Label = "sqlite3"; AllowVar = $false
    },
    @{
        Name = "zstd"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://github.com/facebook/zstd/releases/download/v1.5.7/zstd-1.5.7.tar.gz"
        Sha = "eb33e51f49a15e023950cd7825ca74a4a2b43db8354825ac24fc1b7ee09e6fa3"
        Label = "zstd"; AllowVar = $false
    },
    @{
        Name = "rmlui"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://github.com/encounter/RmlUi/archive/215513c51ee1b3b75fc794518dda0576c462279f.tar.gz"
        Sha = "1df201ef7bade930cc825deeefc4361dc3681d0808806ff5cc746f1ffa272fcf"
        Label = "RmlUi"; AllowVar = $false
    },
    @{
        Name = "tracy"; Rel = "extern\aurora\extern\CMakeLists.txt"
        Url = "https://github.com/wolfpld/tracy/archive/refs/tags/v0.14.1.zip"
        Sha = "908f3a2917fa86a247abfcf85dcf04bad1db6986a4d40f94b70512f3e9e98d5b"
        Label = "Tracy"; AllowVar = $false
    }
)
