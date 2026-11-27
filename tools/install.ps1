# Installs the Underrail campaign tools on Windows (no WSL needed).
#   powershell -ExecutionPolicy Bypass -File tools\install.ps1            build (from source) or copy (from a release), install
#   powershell -ExecutionPolicy Bypass -File tools\install.ps1 -Sample    also regenerate Campaigns\Sample (overwrites what you saved there!)
#   powershell -ExecutionPolicy Bypass -File tools\install.ps1 -Remove    remove the plugin and the tools (BepInEx and campaigns stay)
#   -GameDir <folder>   the game folder, when it isn't found (Steam libraries first, then GOG)
# It puts the campaign loader in <game>\BepInEx\plugins\UnderrailCampaign, the editor, the asset studio, the NPC studio and
# ctool in %LOCALAPPDATA%\UnderrailCampaignEditor with Start menu entries, and creates <game>\Campaigns. Game files are never changed.
# BepInEx: when the game has none, the bundled one (tools\bepinex.txt) goes in; BepInEx.cfg is set to start underrail.exe; the
# shortcut "Launch UnderRail (with campaigns)" goes in the game folder and the Start menu. A BepInEx already there is kept.
#   -RemoveBepInEx (with -Remove)   also remove the BepInEx files this installer added
param([string]$GameDir, [switch]$Sample, [switch]$Remove, [switch]$RemoveBepInEx)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

. (Join-Path $PSScriptRoot 'UnderrailSetup.ps1')
$game = Find-UnderrailGame $GameDir
$tools = Join-Path $env:LOCALAPPDATA 'UnderrailCampaignEditor'
$programs = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$names = @{ 'Underrail Campaign Editor' = 'UnderrailCampaignEditor.exe'; 'Underrail Asset Studio' = 'UnderrailAssetStudio.exe'; 'Underrail NPC Studio' = 'UnderrailNpcStudio.exe' }

if ($Remove) {
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $game 'BepInEx\plugins\UnderrailCampaign'), $tools
    foreach ($n in $names.Keys) { Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $programs "$n.lnk") }
    Write-Host "Removed the plugin and the tools. Campaigns in $game\Campaigns are kept."
    if ($RemoveBepInEx) { Write-Host (Remove-AddedBepInEx $game) } else { Write-Host 'BepInEx stays (-RemoveBepInEx removes what this installer added).' }
    exit 0
}
Assert-GameClosed
if (Get-Process -Name 'UnderrailCampaignEditor', 'UnderrailAssetStudio', 'UnderrailNpcStudio' -ErrorAction SilentlyContinue) { throw 'An editor or studio is running: close it first.' }

# From a release: prebuilt files in app\ and plugin\, BepInEx in bepinex\. From source: fetch BepInEx (checked), build.
$release = Test-Path (Join-Path $root 'app\UnderrailCampaignEditor.exe')
if ($release) {
    $app = Join-Path $root 'app'; $plugin = Join-Path $root 'plugin\Underrail.Campaign.Plugin.dll'; $payload = Join-Path $root 'bepinex'
} else {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Building from source needs the .NET SDK (dotnet), or use a release.' }
    $payload = Join-Path $root 'out\bepinex'
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'get-bepinex.ps1') $payload
    if ($LASTEXITCODE -ne 0) { throw 'Getting BepInEx failed.' }
    & dotnet build (Join-Path $root 'UnderrailCampaign.slnx') -c Release -v q -nologo "-p:GameDir=$game"
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
    $app = $null; $plugin = Join-Path $root 'src\Underrail.Campaign.Plugin\bin\Release\net48\Underrail.Campaign.Plugin.dll'
}

Write-Host (Install-BepInEx $game $payload)
Write-Host (Set-BepInExEntrypoint $game)
New-Item -ItemType Directory -Force (Join-Path $game 'BepInEx\plugins\UnderrailCampaign'), (Join-Path $game 'Campaigns'), $tools | Out-Null
Copy-Item $plugin (Join-Path $game 'BepInEx\plugins\UnderrailCampaign') -Force
Unblock-Tree (Join-Path $game 'BepInEx\plugins\UnderrailCampaign')
if ($release) {
    Copy-Item (Join-Path $app '*') $tools -Recurse -Force
} else {
    foreach ($p in 'Editor', 'Studio', 'Npcs') { Copy-Item (Join-Path $root "src\Underrail.Campaign.$p\bin\Release\net48\*") $tools -Include *.exe, *.dll, *.config -Force }
    Copy-Item (Join-Path $root 'src\Underrail.Campaign.Tool\bin\Release\net48\ctool.exe*') $tools -Force
}
# Packaging puts this BepInEx into every campaign zip: it lives next to the tools.
Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $tools 'bepinex')
Copy-Item $payload (Join-Path $tools 'bepinex') -Recurse
Unblock-Tree $tools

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
Write-Host (New-CampaignShortcuts $game)
Write-Host "Installed for $game"
Write-Host "  campaign loader: BepInEx\plugins\UnderrailCampaign; campaigns: Campaigns\ (Sample made if missing)"
Write-Host "  tools: $tools (Start menu: $($names.Keys -join ', '); ctool.exe for the command line)"
Write-Host "Play campaigns: start the game with 'Launch UnderRail (with campaigns)' (Start menu or the game folder)."
