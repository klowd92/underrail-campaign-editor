# Offline test of the installers' BepInEx setup (tools\UnderrailSetup.ps1 through a packaged campaign's Install.cmd script) on
# fake game folders in <scratch>: nothing touches the real game, Start menu or saves.
#   powershell -ExecutionPolicy Bypass -File tools\setup-test.ps1 <campaign zip from ctool pack/pack-test> <scratch folder>
# Cases: a game without BepInEx; the same again; an older BepInEx (dlls next to the launcher) starting another exe; a config
# without the entrypoint section; -Remove; removing the BepInEx the installer added, and keeping one it didn't.
param([Parameter(Mandatory)][string]$Zip, [Parameter(Mandatory)][string]$Scratch)
$ErrorActionPreference = 'Stop'
$failed = $false
function Check([bool]$ok, [string]$what) { Write-Host ("{0} {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what); if (-not $ok) { $script:failed = $true } }

if (Test-Path $Scratch) { Remove-Item -Recurse -Force $Scratch }
New-Item -ItemType Directory $Scratch | Out-Null
$package = Join-Path $Scratch 'package'
Expand-Archive $Zip $package
# As if unzipped by Explorer from a download: every file marked "from the internet".
Get-ChildItem $package -Recurse -File | ForEach-Object { Set-Content -Path $_.FullName -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3" }
$env:UNDERRAIL_STARTMENU = Join-Path $Scratch 'startmenu'
New-Item -ItemType Directory $env:UNDERRAIL_STARTMENU | Out-Null
$installer = Join-Path $package 'install\install-campaign.ps1'
# A package from before the Start menu could be redirected would put shortcuts on the real Start menu: refuse it.
if (-not (Select-String -Quiet -SimpleMatch 'UNDERRAIL_STARTMENU' (Join-Path $package 'install\UnderrailSetup.ps1'))) { throw "$Zip was packed by an older ctool: pack it again." }
$campaign = (Get-ChildItem (Join-Path $package 'Campaigns') -Directory | Select-Object -First 1).Name
. (Join-Path $package 'install\UnderrailSetup.ps1')

function New-Game([string]$name) { $g = Join-Path $Scratch $name; New-Item -ItemType Directory $g | Out-Null; Set-Content (Join-Path $g 'underrail.exe') 'not the game'; $g }
function Run([string]$game, [string[]]$more = @()) {
    $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $installer -GameDir $game @more 2>&1 | Out-String
    return @{ Code = $LASTEXITCODE; Out = $out }
}
function Entrypoint([string]$game) {
    $cfg = Join-Path $game 'BepInEx\config\BepInEx.cfg'
    $in = $false
    foreach ($l in Get-Content $cfg) {
        $t = $l.Trim()
        if ($t -match '^\[.*\]$') { $in = $t -ieq '[Preloader.Entrypoint]'; continue }
        if ($in -and $t -match '^Assembly\s*=\s*(.*)$') { return $Matches[1].Trim() }
    }
    return $null
}

# 1. A game without BepInEx.
$fresh = New-Game 'fresh'
$r = Run $fresh
Check ($r.Code -eq 0) "fresh: installs ($($r.Out.Trim() -split "`r?`n" | Select-Object -Last 1))"
Check ((Test-Path "$fresh\BepInEx.NET.Framework.Launcher.exe") -and (Test-Path "$fresh\BepInEx\core\BepInEx.Core.dll") -and (Test-Path "$fresh\BepInEx\LICENSE-BepInEx.txt")) 'fresh: BepInEx launcher, core and license in the game folder'
Check ((Entrypoint $fresh) -eq 'underrail.exe') 'fresh: BepInEx.cfg starts underrail.exe'
Check ((Test-Path "$fresh\BepInEx\plugins\UnderrailCampaign\Underrail.Campaign.Plugin.dll") -and (Test-Path "$fresh\Campaigns\$campaign\data")) "fresh: campaign loader and Campaigns\$campaign"
Check ((Test-Path "$fresh\Launch UnderRail (with campaigns).lnk") -and (Test-Path "$env:UNDERRAIL_STARTMENU\Launch UnderRail (with campaigns).lnk")) 'fresh: shortcuts in the game folder and the Start menu'
$lnk = (New-Object -ComObject WScript.Shell).CreateShortcut("$fresh\Launch UnderRail (with campaigns).lnk")
Check ($lnk.TargetPath -eq "$fresh\BepInEx.NET.Framework.Launcher.exe" -and $lnk.WorkingDirectory -eq $fresh) 'fresh: the shortcut starts BepInEx in the game folder'
Check ((Get-Content "$fresh\BepInEx\installed-by-underrail-campaigns.txt").Count -ge 12) 'fresh: the added BepInEx files are listed for removal'
$launcher = [IO.File]::ReadAllBytes("$fresh\BepInEx.NET.Framework.Launcher.exe"); $pe = [BitConverter]::ToInt32($launcher, 0x3C)
Check ((([BitConverter]::ToUInt16($launcher, $pe + 22)) -band 0x20) -and -not (Test-Path "$fresh\BepInEx.NET.Framework.Launcher.exe.before-campaigns")) 'fresh: the launcher may use 4 GB, as the game (no backup of our own copy)'
Check ($r.Out -match "needs the campaign") 'fresh: warns about a required campaign that is missing'
$streams = Get-Item "$fresh\BepInEx\plugins\UnderrailCampaign\Underrail.Campaign.Plugin.dll" -Stream * | Where-Object Stream -eq 'Zone.Identifier'
Check (-not $streams) 'fresh: copied dlls carry no "from the internet" mark'

# 2. The same again: nothing changes, no backup.
$cfgBefore = Get-Content -Raw "$fresh\BepInEx\config\BepInEx.cfg"
$r = Run $fresh
Check ($r.Code -eq 0 -and $r.Out -match 'already installed' -and $r.Out -match 'already starts underrail.exe') 'again: BepInEx kept, config already right'
Check ((Get-Content -Raw "$fresh\BepInEx\config\BepInEx.cfg") -eq $cfgBefore -and -not (Get-ChildItem "$fresh\BepInEx\config" -Filter '*.before-campaigns*')) 'again: config unchanged, no backup'

# 3. An older BepInEx (dlls next to the launcher) set up for another exe, with other settings.
$old = New-Game 'old-layout'
Set-Content "$old\BepInEx.NET.Framework.Launcher.exe" 'old launcher'; Set-Content "$old\BepInEx.Core.dll" 'old core'
New-Item -ItemType Directory "$old\BepInEx\config" | Out-Null
Set-Content "$old\BepInEx\config\BepInEx.cfg" "[Caching]`r`n`r`nEnableAssemblyCache = true`r`n`r`n[Preloader.Entrypoint]`r`n`r`n## The local filename of the assembly to target.`r`nAssembly = underrail_1.3.0.17.exe`r`n`r`n[Logging.Disk]`r`n`r`nEnabled = true`r`n"
$r = Run $old
Check ($r.Code -eq 0 -and (Get-Content -Raw "$old\BepInEx.NET.Framework.Launcher.exe").Trim() -eq 'old launcher' -and -not (Test-Path "$old\BepInEx\core")) 'old layout: its BepInEx is kept, nothing added'
Check ((Entrypoint $old) -eq 'underrail.exe' -and (Get-Content -Raw "$old\BepInEx\config\BepInEx.cfg") -match 'EnableAssemblyCache = true' -and (Get-Content -Raw "$old\BepInEx\config\BepInEx.cfg") -match '\[Logging.Disk\]') 'old layout: entrypoint set to underrail.exe, other settings kept'
Check ((Get-Content -Raw "$old\BepInEx\config\BepInEx.cfg.before-campaigns") -match 'underrail_1.3.0.17.exe' -and $r.Out -match 'was underrail_1.3.0.17.exe') 'old layout: the old config is backed up and named'

# 4. A config without the entrypoint section.
$nosection = New-Game 'no-section'
Copy-Item -Recurse "$fresh\BepInEx" "$nosection\BepInEx"; Copy-Item "$fresh\BepInEx.NET.Framework.Launcher.exe" $nosection
Set-Content "$nosection\BepInEx\config\BepInEx.cfg" "[Logging.Disk]`r`n`r`nEnabled = true`r`n"
$r = Run $nosection
Check ($r.Code -eq 0 -and (Entrypoint $nosection) -eq 'underrail.exe' -and (Get-Content -Raw "$nosection\BepInEx\config\BepInEx.cfg") -match '\[Logging.Disk\]') 'no section: [Preloader.Entrypoint] added, the rest kept'

# 5. -Remove: the campaign goes, BepInEx and the loader stay.
$r = Run $fresh @('-Remove')
Check ($r.Code -eq 0 -and -not (Test-Path "$fresh\Campaigns\$campaign") -and (Test-Path "$fresh\BepInEx\plugins\UnderrailCampaign\Underrail.Campaign.Plugin.dll") -and (Test-Path "$fresh\BepInEx\core\BepInEx.Core.dll")) '-Remove: campaign removed, BepInEx and loader kept'

# 6. Removing BepInEx: only what the installer added.
$msg = Remove-AddedBepInEx $fresh
Check (-not (Test-Path "$fresh\BepInEx.NET.Framework.Launcher.exe") -and -not (Test-Path "$fresh\BepInEx\core") -and -not (Test-Path "$fresh\Launch UnderRail (with campaigns).lnk") -and (Test-Path "$fresh\BepInEx\config\BepInEx.cfg")) 'remove BepInEx: the added files and shortcuts go, its config stays'
$msg = Remove-AddedBepInEx $old
Check ((Test-Path "$old\BepInEx.NET.Framework.Launcher.exe") -and $msg -match 'not installed by these tools') 'remove BepInEx: one the installer did not add is kept'

# 7. UnderRailWorks installed: the campaign becomes a Works mod in Mods\<id>; no BepInEx, loader or shortcut. The package
# here gets a CampaignRuntime (as a zip of a campaign whose items need it carries one).
New-Item -ItemType Directory -Force (Join-Path $package 'Mods\CampaignRuntime') | Out-Null
Set-Content (Join-Path $package 'Mods\CampaignRuntime\CampaignRuntime.dll') 'runtime 1.1.0'
Set-Content (Join-Path $package 'Mods\CampaignRuntime\mod.json') '{ "id": "CampaignRuntime", "version": "1.1.0", "works": "0.0.1-dev" }'
$works = New-Game 'works'      # Works' layout: <game>\UnderRailWorks and the start files beside the original underrail.exe
New-Item -ItemType Directory "$works\UnderRailWorks" | Out-Null
Set-Content "$works\UnderRailWorks\UnderRailWorks.dll" 'works'; Set-Content "$works\UnderRailWorks.Start.dll" 'start file'; Set-Content "$works\underrail.exe.config" 'start file'
$id = Get-CampaignId (Join-Path $package "Campaigns\$campaign")
$r = Run $works
Check ($r.Code -eq 0 -and (Test-Path "$works\Mods\$id\data") -and (Test-Path "$works\Mods\$id\mod.json") -and (Test-Path "$works\Mods\$id\content\quests.json")) "Works: the campaign is the mod Mods\$id (data, content, mod.json)"
Check (-not (Test-Path "$works\BepInEx") -and -not (Test-Path "$works\BepInEx.NET.Framework.Launcher.exe") -and -not (Test-Path "$works\Campaigns") -and -not (Test-Path "$works\Launch UnderRail (with campaigns).lnk")) 'Works: no BepInEx, campaign loader, Campaigns folder or shortcut'
Check ($r.Out -match 'Mods screen' -and $r.Out -match "needs the campaign") 'Works: says to start the game as usual; warns about the required campaign'
$streams = Get-Item "$works\Mods\$id\mod.json" -Stream * | Where-Object Stream -eq 'Zone.Identifier'
Check (-not $streams) 'Works: copied files carry no "from the internet" mark'
# A campaign zip made before campaigns had a mod.json: the installer writes a minimal one.
$older = Join-Path $Scratch 'older-package'
Copy-Item -Recurse $package $older
Remove-Item (Join-Path $older "Campaigns\$campaign\mod.json")
$out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $older 'install\install-campaign.ps1') -GameDir $works 2>&1 | Out-String
$made = Get-Content -Raw "$works\Mods\$campaign\mod.json" -ErrorAction SilentlyContinue | ConvertFrom-Json
Check ($LASTEXITCODE -eq 0 -and $made.id -eq ($campaign -replace '[^A-Za-z0-9._-]', '') -and $made.works -eq '0.0.1-dev' -and $made.version -eq '1.0.0') 'Works: an older zip without mod.json gets a minimal one'
Check ((Get-Content -Raw "$works\Mods\CampaignRuntime\CampaignRuntime.dll").Trim() -eq 'runtime 1.1.0') 'Works: the bundled CampaignRuntime installed into Mods\CampaignRuntime'
Set-Content "$works\Mods\CampaignRuntime\mod.json" '{ "id": "CampaignRuntime", "version": "9.0.0", "works": "0.0.1-dev" }'
Set-Content "$works\Mods\CampaignRuntime\CampaignRuntime.dll" 'runtime 9.0.0'
$r = Run $works
Check ($r.Code -eq 0 -and (Get-Content -Raw "$works\Mods\CampaignRuntime\CampaignRuntime.dll").Trim() -eq 'runtime 9.0.0' -and $r.Out -match 'newer') 'Works: a newer installed CampaignRuntime is kept'
# Earlier layouts count too: Works' files in the game folder itself (as in early Dec 2026) ...
$worksRoot = New-Game 'works-root'
Set-Content "$worksRoot\UnderRailWorks.dll" 'works'; Set-Content "$worksRoot\UnderRailLauncher.exe" 'launcher'
$r = Run $worksRoot
Check ($r.Code -eq 0 -and (Test-Path "$worksRoot\Mods\$id\mod.json") -and -not (Test-Path "$worksRoot\BepInEx")) "Works' files in the game folder itself: also a Works mod in Mods\$id"
# ... and Works 0.0.1's (the launcher as underrail.exe, the original kept as underrail.exe.backup).
$works001 = New-Game 'works-0.0.1'
Set-Content "$works001\underrail.exe.backup" 'the original'; Set-Content "$works001\UnderRailWorks.dll" 'works'; Set-Content "$works001\UnderRailLauncher.exe" 'launcher'
$r = Run $works001
Check ($r.Code -eq 0 -and (Test-Path "$works001\Mods\$id\mod.json") -and -not (Test-Path "$works001\BepInEx")) "Works 0.0.1's layout: also a Works mod in Mods\$id"
$r = Run $works @('-Remove')
Check ($r.Code -eq 0 -and -not (Test-Path "$works\Mods\$id")) 'Works: -Remove deletes Mods\<id>'

# 8. No game.
$r = Run (Join-Path $Scratch 'package')
Check ($r.Code -ne 0 -and $r.Out -match 'No underrail.exe') 'a folder without underrail.exe is refused'

if ($failed) { exit 1 }
