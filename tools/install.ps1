# Installs the Underrail campaign tools (Windows; from WSL: tools/install.sh).
# In a release this file is install.ps1 at the top (right-click > Run with PowerShell; README.txt); in the source it's
# tools\install.ps1 and builds first (needs the .NET SDK).
#   install.ps1                  install, or update an installed copy
#   install.ps1 -Remove          remove the tools and the campaign loader (campaigns and BepInEx stay)
#   install.ps1 -Remove -RemoveBepInEx   also remove the BepInEx files this installer added (never one that was there before)
#   install.ps1 -Sample          also regenerate Campaigns\Sample (overwrites what you saved there!)
#   install.ps1 -GameDir "<folder with underrail.exe>"   when the game isn't found (Steam libraries first, then GOG)
#   -NoPause                     don't wait for Enter at the end (for scripts)
# What goes where: BepInEx (if missing) and BepInEx\config\BepInEx.cfg in the game folder; the campaign loader in
# <game>\BepInEx\plugins\UnderrailCampaign; <game>\Campaigns (with Sample); the editor, the studios and ctool in
# %LOCALAPPDATA%\UnderrailCampaignEditor; Start menu entries; "Launch UnderRail (with campaigns)". Game files are never changed.
# With UnderRailWorks installed in the game, campaigns are Works mods: no BepInEx, loader or shortcut; Sample goes to Mods\Sample.
param([string]$GameDir, [switch]$Sample, [switch]$Remove, [switch]$RemoveBepInEx, [switch]$NoPause)
$ErrorActionPreference = 'Stop'

# A release: files\app, files\plugin, files\bepinex, files\UnderrailSetup.ps1 next to this script. The source: this script in
# tools\, built output under src\, BepInEx fetched into out\bepinex.
$files = Join-Path $PSScriptRoot 'files'
$release = Test-Path (Join-Path $files 'app\UnderrailCampaignEditor.exe')
$root = if ($release) { $PSScriptRoot } else { Split-Path -Parent $PSScriptRoot }
. (Join-Path $(if ($release) { $files } else { $PSScriptRoot }) 'UnderrailSetup.ps1')

$tools = Join-Path $env:LOCALAPPDATA 'UnderrailCampaignEditor'
$programs = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$names = [ordered]@{ 'Underrail Campaign Editor' = 'UnderrailCampaignEditor.exe'; 'Underrail NPC Studio' = 'UnderrailNpcStudio.exe'; 'Underrail Asset Studio' = 'UnderrailAssetStudio.exe' }

function Install {
    $game = Find-UnderrailGame $GameDir
    Write-Host "Underrail: $game"

    $works = Test-Works $game
    $campaignsDir = Join-Path $game $(if ($works) { 'Mods' } else { 'Campaigns' })

    if ($Remove) {
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $game 'BepInEx\plugins\UnderrailCampaign'), $tools
        foreach ($n in $names.Keys) { Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $programs "$n.lnk") }
        Write-Host "Removed the tools and the campaign loader. Your campaigns in $campaignsDir are kept."
        if ($RemoveBepInEx) { Write-Host (Remove-AddedBepInEx $game) } else { Write-Host 'BepInEx stays (add -RemoveBepInEx to remove what this installer added).' }
        return
    }
    Assert-GameClosed
    if (Get-Process -Name 'UnderrailCampaignEditor', 'UnderrailAssetStudio', 'UnderrailNpcStudio' -ErrorAction SilentlyContinue) { throw 'The editor or a studio is running: close it first.' }

    if ($release) {
        $app = Join-Path $files 'app'; $plugin = Join-Path $files 'plugin\Underrail.Campaign.Plugin.dll'; $payload = Join-Path $files 'bepinex'
    } else {
        if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Building from source needs the .NET SDK (dotnet). Or download a release.' }
        $payload = Join-Path $root 'out\bepinex'
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'get-bepinex.ps1') $payload
        if ($LASTEXITCODE -ne 0) { throw 'Getting BepInEx failed.' }
        & dotnet build (Join-Path $root 'UnderrailCampaign.slnx') -c Release -v q -nologo "-p:GameDir=$game"
        if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
        $plugin = Join-Path $root 'src\Underrail.Campaign.Plugin\bin\Release\net48\Underrail.Campaign.Plugin.dll'
    }

    New-Item -ItemType Directory -Force $campaignsDir, $tools | Out-Null
    if (-not $works) {
        # 1. BepInEx and its config, in the game folder.
        $bepinex = Install-BepInEx $game $payload
        $cfg = Set-BepInExEntrypoint $game
        $memory = Set-LauncherLargeAddressAware $game

        # 2. The campaign loader (BepInEx plugin).
        New-Item -ItemType Directory -Force (Join-Path $game 'BepInEx\plugins\UnderrailCampaign') | Out-Null
        Copy-Item $plugin (Join-Path $game 'BepInEx\plugins\UnderrailCampaign') -Force
        Unblock-Tree (Join-Path $game 'BepInEx\plugins\UnderrailCampaign')
    }

    # 3. The tools. Packaging puts the BepInEx copy next to them into every campaign zip.
    if ($release) {
        Copy-Item (Join-Path $app '*') $tools -Recurse -Force
    } else {
        foreach ($p in 'Editor', 'Studio', 'Npcs') { Copy-Item (Join-Path $root "src\Underrail.Campaign.$p\bin\Release\net48\*") $tools -Include *.exe, *.dll, *.config -Force }
        Copy-Item (Join-Path $root 'src\Underrail.Campaign.Tool\bin\Release\net48\ctool.exe*') $tools -Force
    }
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $tools 'bepinex')
    Copy-Item $payload (Join-Path $tools 'bepinex') -Recurse
    # CampaignRuntime (the UnderRailWorks mod): packaging bundles it from works\CampaignRuntime; a release has it in files\works,
    # a source copy only when built (src\Underrail.Campaign.Works, -p:WorksDir=...).
    $runtime = if ($release) { Join-Path $files 'works\CampaignRuntime' } else { Join-Path $root 'src\Underrail.Campaign.Works\bin\Release\CampaignRuntime' }
    $runtimeNote = 'not built (src\Underrail.Campaign.Works): campaigns made here need it under UnderRailWorks'
    if (Test-Path (Join-Path $runtime 'CampaignRuntime.dll')) {
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $tools 'works')
        New-Item -ItemType Directory -Force (Join-Path $tools 'works\CampaignRuntime') | Out-Null
        foreach ($f in 'CampaignRuntime.dll', 'mod.json') { Copy-Item (Join-Path $runtime $f) (Join-Path $tools 'works\CampaignRuntime') -Force }
        $runtimeNote = if ($works) { Install-CampaignRuntime $game $runtime } else { 'CampaignRuntime: with the tools, for campaign zips' }
    }
    Unblock-Tree $tools

    # 4. The sample campaign, made from your game files. Never overwritten silently: the editors save into it.
    $sampleDir = Join-Path $campaignsDir 'Sample'
    $sampleNote = 'kept as it is'
    if (-not (Test-Path $sampleDir) -or $Sample) {
        $out = Join-Path $env:TEMP 'UnderrailCampaignSample'
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $out
        Push-Location $game
        try { & (Join-Path $tools 'ctool.exe') sample $out | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'Making the sample campaign failed.' } } finally { Pop-Location }
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $sampleDir
        Copy-Item $out $sampleDir -Recurse
        $sampleNote = 'made from your game files'
    }
    # Its mod.json (UnderRailWorks loads campaigns by it; the campaign plugin ignores it).
    & (Join-Path $tools 'ctool.exe') manifest $sampleDir | Out-Null

    # 5. Shortcuts.
    $shell = New-Object -ComObject WScript.Shell
    foreach ($n in $names.Keys) {
        $s = $shell.CreateShortcut((Join-Path $programs "$n.lnk")); $s.TargetPath = Join-Path $tools $names[$n]; $s.WorkingDirectory = $tools; $s.Description = $n; $s.Save()
    }
    if (-not $works) { New-CampaignShortcuts $game | Out-Null }

    Write-Host ''
    Write-Host 'Installed:' -ForegroundColor Green
    Write-Host "  In the game folder ($game):"
    if ($works) {
        Write-Host '    UnderRailWorks is installed: campaigns are Works mods (no BepInEx, campaign loader or extra shortcut)'
        Write-Host "    $runtimeNote"
        Write-Host "    Campaigns folder: Mods (Sample campaign $sampleNote)"
    } else {
        Write-Host "    $bepinex"
        Write-Host "    $cfg"
        Write-Host "    $memory"
        Write-Host '    Campaign loader: BepInEx\plugins\UnderrailCampaign'
        Write-Host "    Campaigns folder: Campaigns (Sample campaign $sampleNote)"
        Write-Host '    Shortcut: Launch UnderRail (with campaigns)'
    }
    Write-Host "  Tools: $tools"
    Write-Host "    $($names.Keys -join ', '), and ctool.exe (command line, used by AI assistants)"
    Write-Host "  Start menu: the three tools$(if (-not $works) { ' and "Launch UnderRail (with campaigns)"' })"
    Write-Host ''
    Write-Host 'Next: open "Underrail Campaign Editor" from the Start menu (F1 = help and tutorial).'
    if ($works) { Write-Host 'Play campaigns by starting the game as usual: the main menu''s Mods screen lists them.' }
    else { Write-Host 'Play campaigns with "Launch UnderRail (with campaigns)". Steam, GOG Galaxy and underrail.exe start the game without them.' }
}

$failed = $false
try { Install }
catch { $failed = $true; Write-Host ''; Write-Host "Not installed: $($_.Exception.Message)" -ForegroundColor Red }
if (-not $NoPause) { Write-Host ''; Read-Host 'Press Enter to close' | Out-Null }
if ($failed) { exit 1 }
