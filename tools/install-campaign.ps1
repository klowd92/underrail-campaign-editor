# Installs a packaged campaign (ctool pack / the Package button put this script in every campaign zip as install\install-campaign.ps1;
# players double-click Install.cmd next to it). It finds the game (Steam or GOG), sets up BepInEx if it's missing, points BepInEx
# at underrail.exe, copies the campaign loader and the campaign, and makes the "Launch UnderRail (with campaigns)" shortcuts.
# With UnderRailWorks installed in the game, the campaign goes into Mods\<id> instead (Works loads it; no BepInEx).
#   Install.cmd                       install
#   Install.cmd -GameDir "D:\Games\Underrail"   when the game isn't found
#   Install.cmd -Remove               remove this zip's campaigns (BepInEx and the loader stay for other campaigns)
param([string]$GameDir, [switch]$Remove)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'UnderrailSetup.ps1')
$package = Split-Path -Parent $PSScriptRoot

try {
    $game = Find-UnderrailGame $GameDir
    Write-Host "Underrail: $game"
    Assert-GameClosed
    $campaigns = @(Get-ChildItem (Join-Path $package 'Campaigns') -Directory)
    if ($campaigns.Count -eq 0) { throw "No campaign in $package\Campaigns: unzip the whole package first." }

    if (Test-Works $game) {
        # UnderRailWorks: each campaign is a mod in Mods\<id>; the game starts as usual and Works' Mods screen lists it.
        foreach ($c in $campaigns) {
            $id = Get-CampaignId $c.FullName
            $to = Join-Path $game "Mods\$id"
            if ($Remove) {
                Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $to
                Write-Host "Removed the campaign $id. Saves made while playing it need it installed."
                continue
            }
            if (Test-Path $to) { Remove-Item -Recurse -Force $to }
            New-Item -ItemType Directory -Force (Join-Path $game 'Mods') | Out-Null
            Copy-Item $c.FullName $to -Recurse
            Add-CampaignManifest $to
            Unblock-Tree $to
            Write-Host "Campaign: $id (an UnderRailWorks mod, in Mods\$id)"
        }
        if ($Remove) { exit 0 }
        # The campaign scripts' mod, when the zip has it (its items use them): kept if a newer one is installed.
        Write-Host (Install-CampaignRuntime $game (Join-Path $package 'Mods\CampaignRuntime'))
        $requires = Join-Path $PSScriptRoot 'requires.txt'
        if (Test-Path $requires) {
            foreach ($r in Get-Content $requires | Where-Object { $_ }) {
                if (-not (Test-Path (Join-Path $game "Mods\$r"))) { Write-Warning "This campaign needs the campaign '$r' too: install it as well." }
            }
        }
        Write-Host ''
        Write-Host 'Done. UnderRailWorks is installed in this game, so the campaign is a mod: start the game as usual (Steam, GOG'
        Write-Host 'Galaxy or underrail.exe); the main menu''s Mods screen lists it and switches it on and off. No BepInEx needed.'
        exit 0
    }

    if ($Remove) {
        foreach ($c in $campaigns) {
            Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $game "Campaigns\$($c.Name)")
            Write-Host "Removed the campaign $($c.Name). Saves made while playing it need it installed."
        }
        Write-Host 'BepInEx and the campaign loader stay (other campaigns use them).'
        exit 0
    }

    Write-Host (Install-BepInEx $game (Join-Path $PSScriptRoot 'bepinex'))
    Write-Host (Set-BepInExEntrypoint $game)
    Write-Host (Set-LauncherLargeAddressAware $game)

    # The campaign loader is the same for every campaign: keep an installed one when it's newer.
    $plugin = Get-ChildItem (Join-Path $package 'BepInEx\plugins\UnderrailCampaign') -Filter *.dll | Select-Object -First 1
    $pluginDir = Join-Path $game 'BepInEx\plugins\UnderrailCampaign'
    $installed = Join-Path $pluginDir $plugin.Name
    $ours = [Reflection.AssemblyName]::GetAssemblyName($plugin.FullName).Version
    if ((Test-Path $installed) -and [Reflection.AssemblyName]::GetAssemblyName($installed).Version -gt $ours) {
        Write-Host "Campaign loader: a newer one is installed, kept"
    } else {
        New-Item -ItemType Directory -Force $pluginDir | Out-Null
        Copy-Item $plugin.FullName $pluginDir -Force
        Unblock-Tree $pluginDir
        Write-Host "Campaign loader: $ours"
    }

    # The campaign: an update replaces the old copy whole, so no stale file stays behind.
    foreach ($c in $campaigns) {
        $to = Join-Path $game "Campaigns\$($c.Name)"
        if (Test-Path $to) { Remove-Item -Recurse -Force $to }
        New-Item -ItemType Directory -Force (Join-Path $game 'Campaigns') | Out-Null
        Copy-Item $c.FullName $to -Recurse
        Unblock-Tree $to
        Write-Host "Campaign: $($c.Name)"
    }
    $requires = Join-Path $PSScriptRoot 'requires.txt'
    if (Test-Path $requires) {
        foreach ($r in Get-Content $requires | Where-Object { $_ }) {
            if (-not (Test-Path (Join-Path $game "Campaigns\$r"))) { Write-Warning "This campaign needs the campaign '$r' too: install it as well." }
        }
    }

    Write-Host (New-CampaignShortcuts $game)
    Write-Host ''
    Write-Host 'Done. Start the game with "Launch UnderRail (with campaigns)" (Start menu or the game folder).'
    Write-Host 'Steam, GOG Galaxy and underrail.exe start the game without campaigns.'
} catch {
    Write-Host ''
    Write-Host "Not installed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
