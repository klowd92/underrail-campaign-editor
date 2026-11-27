# Installs the Underrail campaign tools on Windows (no WSL needed).
#   powershell -ExecutionPolicy Bypass -File tools\install.ps1            build (from source) or copy (from a release), install
#   powershell -ExecutionPolicy Bypass -File tools\install.ps1 -Sample    also regenerate Campaigns\Sample (overwrites what you saved there!)
#   powershell -ExecutionPolicy Bypass -File tools\install.ps1 -Remove    remove the plugin and the tools (BepInEx and campaigns stay)
#   -GameDir <folder>   the game folder, when it isn't found (Steam libraries first, then GOG)
# It puts the campaign loader in <game>\BepInEx\plugins\UnderrailCampaign, the editor, the asset studio, the NPC studio and
# ctool in %LOCALAPPDATA%\UnderrailCampaignEditor with Start menu entries, and creates <game>\Campaigns. Game files are never changed.
# BepInEx 6 for .NET Framework must already be in the game folder (README: Setup).
param([string]$GameDir, [switch]$Sample, [switch]$Remove)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Find-Game {
    if ($GameDir) { return $GameDir }
    if ($env:UNDERRAIL_DIR) { return $env:UNDERRAIL_DIR }
    $candidates = @()
    foreach ($hive in 'HKCU:', 'HKLM:') {
        foreach ($key in "$hive\Software\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 250520", "$hive\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 250520") {
            $v = (Get-ItemProperty $key -ErrorAction SilentlyContinue).InstallLocation; if ($v) { $candidates += $v }
        }
    }
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if ($steam) {
        $steam = $steam -replace '/', '\'
        $libraries = @($steam)
        $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
        if (Test-Path $vdf) { $libraries += [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' } }
        $candidates += $libraries | ForEach-Object { Join-Path $_ 'steamapps\common\Underrail' }
    }
    $pf86 = ${env:ProgramFiles(x86)}
    $candidates += Join-Path $pf86 'Steam\steamapps\common\Underrail'
    foreach ($key in 'HKLM:\Software\WOW6432Node\GOG.com\Games\1447688349', 'HKLM:\Software\GOG.com\Games\1447688349') {
        $v = (Get-ItemProperty $key -ErrorAction SilentlyContinue).path; if ($v) { $candidates += $v }
    }
    $candidates += (Join-Path $pf86 'GOG Galaxy\Games\UnderRail'), 'C:\GOG Games\Underrail'
    $found = $candidates | Where-Object { $_ -and (Test-Path (Join-Path $_ 'underrail.exe')) } | Select-Object -First 1
    if (-not $found) { throw "Underrail not found. Run again with -GameDir <the folder with underrail.exe>." }
    return $found
}

$game = Find-Game
$tools = Join-Path $env:LOCALAPPDATA 'UnderrailCampaignEditor'
$programs = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$names = @{ 'Underrail Campaign Editor' = 'UnderrailCampaignEditor.exe'; 'Underrail Asset Studio' = 'UnderrailAssetStudio.exe'; 'Underrail NPC Studio' = 'UnderrailNpcStudio.exe' }

if ($Remove) {
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $game 'BepInEx\plugins\UnderrailCampaign'), $tools
    foreach ($n in $names.Keys) { Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $programs "$n.lnk") }
    Write-Host "Removed the plugin and the tools. Campaigns in $game\Campaigns are kept."
    exit 0
}
if (Get-Process -Name 'BepInEx.NET.Framework.Launcher' -ErrorAction SilentlyContinue) { throw 'The game is running under BepInEx: close it first.' }
if (Get-Process -Name 'UnderrailCampaignEditor', 'UnderrailAssetStudio', 'UnderrailNpcStudio' -ErrorAction SilentlyContinue) { throw 'An editor or studio is running: close it first.' }
if (-not (Test-Path (Join-Path $game 'BepInEx.Core.dll'))) { throw "BepInEx isn't installed in $game (README: Setup)." }

# From a release: prebuilt files in app\ and plugin\. From source: build them.
$release = Test-Path (Join-Path $root 'app\UnderrailCampaignEditor.exe')
if ($release) {
    $app = Join-Path $root 'app'; $plugin = Join-Path $root 'plugin\Underrail.Campaign.Plugin.dll'
} else {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Building from source needs the .NET SDK (dotnet), or use a release.' }
    & dotnet build (Join-Path $root 'UnderrailCampaign.slnx') -c Release -v q -nologo "-p:GameDir=$game"
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
    $app = $null; $plugin = Join-Path $root 'src\Underrail.Campaign.Plugin\bin\Release\net48\Underrail.Campaign.Plugin.dll'
}

New-Item -ItemType Directory -Force (Join-Path $game 'BepInEx\plugins\UnderrailCampaign'), (Join-Path $game 'Campaigns'), $tools | Out-Null
Copy-Item $plugin (Join-Path $game 'BepInEx\plugins\UnderrailCampaign') -Force
if ($release) {
    Copy-Item (Join-Path $app '*') $tools -Recurse -Force
} else {
    foreach ($p in 'Editor', 'Studio', 'Npcs') { Copy-Item (Join-Path $root "src\Underrail.Campaign.$p\bin\Release\net48\*") $tools -Include *.exe, *.dll, *.config -Force }
    Copy-Item (Join-Path $root 'src\Underrail.Campaign.Tool\bin\Release\net48\ctool.exe*') $tools -Force
}

# The sample campaign is made from your game files. Never overwrite it silently: the editors save into it.
$sampleDir = Join-Path $game 'Campaigns\Sample'
if (-not (Test-Path $sampleDir) -or $Sample) {
    $out = Join-Path $env:TEMP 'UnderrailCampaignSample'
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $out
    Push-Location $game
    try { & (Join-Path $tools 'ctool.exe') sample $out; if ($LASTEXITCODE -ne 0) { throw 'Making the sample campaign failed.' } } finally { Pop-Location }
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $sampleDir
    Copy-Item $out $sampleDir -Recurse
}

$shell = New-Object -ComObject WScript.Shell
foreach ($n in $names.Keys) {
    $s = $shell.CreateShortcut((Join-Path $programs "$n.lnk")); $s.TargetPath = Join-Path $tools $names[$n]; $s.WorkingDirectory = $tools; $s.Description = $n; $s.Save()
}
Write-Host "Installed for $game"
Write-Host "  campaign loader: BepInEx\plugins\UnderrailCampaign; campaigns: Campaigns\ (Sample made if missing)"
Write-Host "  tools: $tools (Start menu: $($names.Keys -join ', '); ctool.exe for the command line)"
Write-Host "Start the game with BepInEx.NET.Framework.Launcher.exe to play campaigns."
