# Fetches the BepInEx pinned in tools\bepinex.txt into <dest> (default: out\bepinex), checks its SHA-256 and keeps what the game
# needs: BepInEx.NET.Framework.Launcher.exe, BepInEx\core\*.dll, BepInEx\LICENSE-BepInEx.txt (LGPL-2.1) and version.txt.
# The tools bundle this folder; the installers copy it into the game folder when BepInEx is missing.
#   powershell -ExecutionPolicy Bypass -File tools\get-bepinex.ps1 [<dest>]
param([string]$Dest)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Dest) { $Dest = Join-Path $root 'out\bepinex' }
$pin = @{}
Get-Content (Join-Path $PSScriptRoot 'bepinex.txt') | Where-Object { $_ -match '^(\w+)=(.+)$' } | ForEach-Object { $pin[$Matches[1]] = $Matches[2].Trim() }

$versionFile = Join-Path $Dest 'version.txt'
if ((Test-Path $versionFile) -and (Get-Content $versionFile -Raw).Trim() -eq $pin.version -and (Test-Path (Join-Path $Dest 'BepInEx\core\BepInEx.Core.dll'))) {
    Write-Host "BepInEx $($pin.version): $Dest"; exit 0
}

function Get-Checked([string]$url, [string]$sha, [string]$file) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $file
    $got = (Get-FileHash -Algorithm SHA256 $file).Hash.ToLowerInvariant()
    if ($got -ne $sha) { throw "$url`: SHA-256 is $got, expected $sha. Not used." }
}

$tmp = Join-Path $env:TEMP ('bepinex-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $tmp | Out-Null
try {
    Get-Checked $pin.url $pin.sha256 (Join-Path $tmp 'bepinex.zip')
    Get-Checked $pin.license_url $pin.license_sha256 (Join-Path $tmp 'LICENSE')
    Expand-Archive (Join-Path $tmp 'bepinex.zip') (Join-Path $tmp 'x')
    if (Test-Path $Dest) { Remove-Item -Recurse -Force $Dest }
    New-Item -ItemType Directory -Force (Join-Path $Dest 'BepInEx\core') | Out-Null
    Copy-Item (Join-Path $tmp 'x\BepInEx.NET.Framework.Launcher.exe') $Dest
    Copy-Item (Join-Path $tmp 'x\BepInEx\core\*.dll') (Join-Path $Dest 'BepInEx\core')
    Copy-Item (Join-Path $tmp 'LICENSE') (Join-Path $Dest 'BepInEx\LICENSE-BepInEx.txt')
    Set-Content -NoNewline -Encoding ASCII $versionFile $pin.version
    Write-Host "BepInEx $($pin.version) (SHA-256 checked): $Dest"
} finally { Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $tmp }
