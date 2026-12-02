# Shared by the installers (tools\install.ps1 for the tools, install\install-campaign.ps1 in every packaged campaign):
# find the game, set up BepInEx in it, point BepInEx at underrail.exe, make the "with campaigns" shortcuts, undo what they added.
# Dot-source it: . "$PSScriptRoot\UnderrailSetup.ps1". Game files are never changed; BepInEx files that are already there are kept.

$script:Manifest = 'BepInEx\installed-by-underrail-campaigns.txt'   # the BepInEx files these installers added (for removal)
$script:ShortcutName = 'Launch UnderRail (with campaigns)'
# The Start menu folder for that shortcut (tools\setup-test.ps1 points it elsewhere).
$script:StartMenu = if ($env:UNDERRAIL_STARTMENU) { $env:UNDERRAIL_STARTMENU } else { Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs' }

function Find-UnderrailGame([string]$GameDir) {
    if ($GameDir) {
        if (-not (Test-Path (Join-Path $GameDir 'underrail.exe'))) { throw "No underrail.exe in $GameDir." }
        return (Resolve-Path $GameDir).ProviderPath
    }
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
    if (-not $found) { throw 'Underrail not found. Run again with -GameDir "<the folder with underrail.exe>".' }
    return $found
}

# UnderRailWorks is installed (Works in <game>\UnderRailWorks with its start files; or, earlier, its runtime and launcher
# in the game folder itself). Then a campaign is a Works mod
# (Mods\<id>, by its mod.json) and BepInEx isn't used: the game starts Works itself (start files since Dec 2026; Works 0.0.1
# replaced underrail.exe with its launcher), and the campaign plugin's BepInEx launcher has no part in that.
function Test-Works([string]$game) {
    (Test-Path (Join-Path $game 'UnderRailWorks\UnderRailWorks.dll')) -or (Test-Path (Join-Path $game 'UnderRailWorks.Start.dll')) -or
        ((Test-Path (Join-Path $game 'UnderRailWorks.dll')) -and (Test-Path (Join-Path $game 'UnderRailLauncher.exe')))
}

# A campaign's UnderRailWorks mod id: its mod.json's "id", else the folder name.
function Get-CampaignId([string]$campaign) {
    $manifest = Join-Path $campaign 'mod.json'
    if (Test-Path $manifest) {
        try { $id = (Get-Content $manifest -Raw | ConvertFrom-Json).id; if ($id) { return [string]$id } } catch { }
    }
    return Split-Path -Leaf $campaign
}

# A minimal mod.json for a campaign packaged before campaigns had one (UnderRailWorks loads a mod folder by it).
function Add-CampaignManifest([string]$campaign) {
    $manifest = Join-Path $campaign 'mod.json'
    if (Test-Path $manifest) { return }
    $name = Split-Path -Leaf $campaign
    $id = ($name -replace '[^A-Za-z0-9._-]', ''); if (-not $id) { $id = 'Campaign' }
    $json = "{`r`n  ""id"": ""$id"",`r`n  ""name"": ""$name"",`r`n  ""version"": ""1.0.0"",`r`n  ""works"": ""0.0.1-dev"",`r`n  ""description"": ""A campaign for UnderRail, made with the UnderRail campaign editor.""`r`n}`r`n"
    [IO.File]::WriteAllText($manifest, $json, (New-Object Text.UTF8Encoding $false))
}

# The CampaignRuntime mod (campaign scripts, weapon-bound abilities, icons, loot under UnderRailWorks) from a folder with
# CampaignRuntime.dll and mod.json into the game's Mods\CampaignRuntime. An installed one with a newer version is kept
# (the same mod serves every campaign). Returns what it did.
function Install-CampaignRuntime([string]$game, [string]$from) {
    if (-not $from -or -not (Test-Path (Join-Path $from 'CampaignRuntime.dll')) -or -not (Test-Path (Join-Path $from 'mod.json'))) { return 'CampaignRuntime: none to install' }
    $to = Join-Path $game 'Mods\CampaignRuntime'
    $ours = [version](Get-Content (Join-Path $from 'mod.json') -Raw | ConvertFrom-Json).version
    if (Test-Path (Join-Path $to 'mod.json')) {
        try { $theirs = [version](Get-Content (Join-Path $to 'mod.json') -Raw | ConvertFrom-Json).version } catch { $theirs = $null }
        if ($theirs -and $theirs -gt $ours) { return "CampaignRuntime: $theirs is installed (newer than $ours), kept" }
    }
    New-Item -ItemType Directory -Force $to | Out-Null
    foreach ($f in 'CampaignRuntime.dll', 'mod.json') { Copy-Item (Join-Path $from $f) $to -Force }
    Unblock-Tree $to
    return "CampaignRuntime: $ours (Mods\CampaignRuntime)"
}

function Assert-GameClosed {
    if (Get-Process -Name 'BepInEx.NET.Framework.Launcher', 'underrail' -ErrorAction SilentlyContinue) { throw 'Underrail is running: close it first.' }
}

# BepInEx is there when its launcher is, with its core either in BepInEx\core (official builds) or next to the launcher (older builds).
function Test-BepInEx([string]$game) {
    (Test-Path (Join-Path $game 'BepInEx.NET.Framework.Launcher.exe')) -and
        ((Test-Path (Join-Path $game 'BepInEx\core\BepInEx.Core.dll')) -or (Test-Path (Join-Path $game 'BepInEx.Core.dll')))
}

# Files downloaded or unzipped on Windows carry a "from the internet" mark; .NET refuses to load such dlls from a plugin folder.
function Unblock-Tree([string]$path) {
    if (Test-Path $path) { Get-ChildItem $path -Recurse -File -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue }
}

# Copies the bundled BepInEx (a folder made by tools\get-bepinex.ps1) into the game when it has none. Returns what it did.
function Install-BepInEx([string]$game, [string]$payload) {
    if (Test-BepInEx $game) { return 'BepInEx: already installed, kept as it is' }
    if (-not (Test-Path (Join-Path $payload 'BepInEx\core\BepInEx.Core.dll'))) { throw "The bundled BepInEx is missing ($payload)." }
    $added = @()
    foreach ($f in Get-ChildItem $payload -Recurse -File | Where-Object { $_.Name -ne 'version.txt' }) {
        $rel = $f.FullName.Substring((Get-Item $payload).FullName.TrimEnd('\').Length + 1)
        $to = Join-Path $game $rel
        if (Test-Path $to) { continue }   # never overwrite
        New-Item -ItemType Directory -Force (Split-Path -Parent $to) | Out-Null
        Copy-Item $f.FullName $to
        Unblock-File $to -ErrorAction SilentlyContinue
        $added += $rel
    }
    New-Item -ItemType Directory -Force (Join-Path $game 'BepInEx\plugins'), (Join-Path $game 'BepInEx\config') | Out-Null
    [IO.File]::WriteAllLines((Join-Path $game $script:Manifest), [string[]]$added)
    $version = if (Test-Path (Join-Path $payload 'version.txt')) { (Get-Content (Join-Path $payload 'version.txt') -Raw).Trim() } else { '6' }
    return "BepInEx: installed $version ($($added.Count) files)"
}

# BepInEx's .NET Framework launcher starts the program named in [Preloader.Entrypoint] Assembly: it must be underrail.exe.
function Set-BepInExEntrypoint([string]$game) {
    $cfg = Join-Path $game 'BepInEx\config\BepInEx.cfg'
    $utf8 = New-Object Text.UTF8Encoding($false)
    if (-not (Test-Path $cfg)) {
        New-Item -ItemType Directory -Force (Split-Path -Parent $cfg) | Out-Null
        [IO.File]::WriteAllText($cfg, "[Preloader.Entrypoint]`r`n`r`nAssembly = underrail.exe`r`n", $utf8)
        return 'BepInEx.cfg: created, starts underrail.exe (BepInEx adds its other settings on the first start)'
    }
    $lines = [Collections.Generic.List[string]]([IO.File]::ReadAllLines($cfg))
    $section = -1; $assembly = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $t = $lines[$i].Trim()
        if ($t -match '^\[.*\]$') {
            if ($section -ge 0) { break }   # left the section without an Assembly line
            if ($t -ieq '[Preloader.Entrypoint]') { $section = $i }
        }
        elseif ($section -ge 0 -and $t -match '^Assembly\s*=\s*(.*)$') { $assembly = $i; $current = $Matches[1].Trim(); break }
    }
    if ($assembly -ge 0 -and $current -ieq 'underrail.exe') { return 'BepInEx.cfg: already starts underrail.exe' }
    $backup = "$cfg.before-campaigns"
    if (Test-Path $backup) { $backup = "$cfg.before-campaigns-$(Get-Date -Format yyyyMMdd-HHmmss)" }
    Copy-Item $cfg $backup
    if ($assembly -ge 0) { $lines[$assembly] = 'Assembly = underrail.exe' }
    elseif ($section -ge 0) { $lines.Insert($section + 1, ''); $lines.Insert($section + 2, 'Assembly = underrail.exe') }
    else { $lines.Add(''); $lines.Add('[Preloader.Entrypoint]'); $lines.Add(''); $lines.Add('Assembly = underrail.exe') }
    [IO.File]::WriteAllLines($cfg, [string[]]$lines, $utf8)
    $was = if ($assembly -ge 0) { "was $current" } else { 'had no entrypoint' }
    return "BepInEx.cfg: set to start underrail.exe ($was; old file kept as $(Split-Path -Leaf $backup))"
}

# The game (underrail.exe) is large-address-aware: on 64-bit Windows it may use 4 GB, and its bigger zones need more than 2 GB.
# BepInEx's launcher hosts it in its own process, whose exe isn't marked so: the game then runs out of memory on zone changes
# ("Zone transition failed", OutOfMemoryException in BepInEx\LogOutput.log). Sets the flag (IMAGE_FILE_LARGE_ADDRESS_AWARE, 0x20
# in the PE file header's Characteristics) on the launcher, keeping the original as .before-campaigns.
function Set-LauncherLargeAddressAware([string]$game) {
    $exe = Join-Path $game 'BepInEx.NET.Framework.Launcher.exe'
    if (-not (Test-Path $exe)) { return 'Launcher memory: no launcher to set' }
    $bytes = [IO.File]::ReadAllBytes($exe)
    if ($bytes.Length -lt 64 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { return 'Launcher memory: not a program file, left as it is' }
    $pe = [BitConverter]::ToInt32($bytes, 0x3C)
    if ($pe -le 0 -or $pe + 24 -gt $bytes.Length -or [BitConverter]::ToUInt32($bytes, $pe) -ne 0x4550) { return 'Launcher memory: not a program file, left as it is' }
    $flags = [BitConverter]::ToUInt16($bytes, $pe + 22)
    if ($flags -band 0x20) { return 'Launcher memory: already up to 4 GB' }
    # Keep the original only when it was there before (a launcher this installer added is removed with -RemoveBepInEx).
    $manifest = Join-Path $game $script:Manifest
    $ours = (Test-Path $manifest) -and ((Get-Content $manifest) -contains 'BepInEx.NET.Framework.Launcher.exe')
    $backup = "$exe.before-campaigns"
    if (-not $ours -and -not (Test-Path $backup)) { Copy-Item $exe $backup }
    $flags = $flags -bor 0x20
    $bytes[$pe + 22] = [byte]($flags -band 0xFF); $bytes[$pe + 23] = [byte](($flags -shr 8) -band 0xFF)
    [IO.File]::WriteAllBytes($exe, $bytes)
    return "Launcher memory: set to up to 4 GB, as the game itself$(if (-not $ours) { ' (original kept as BepInEx.NET.Framework.Launcher.exe.before-campaigns)' })"
}

# "Launch UnderRail (with campaigns)" in the game folder and the Start menu: BepInEx's launcher, with the game's icon.
function New-CampaignShortcuts([string]$game) {
    $shell = New-Object -ComObject WScript.Shell
    foreach ($dir in $game, $script:StartMenu) {
        $s = $shell.CreateShortcut((Join-Path $dir "$script:ShortcutName.lnk"))
        $s.TargetPath = Join-Path $game 'BepInEx.NET.Framework.Launcher.exe'; $s.WorkingDirectory = $game
        $s.IconLocation = (Join-Path $game 'underrail.exe') + ',0'; $s.Description = 'Underrail with the installed campaigns (BepInEx)'
        $s.Save()
    }
    return "Shortcuts: '$script:ShortcutName' in the game folder and the Start menu"
}

# Removes only the BepInEx files these installers added (and the shortcuts); a BepInEx that was there before stays.
function Remove-AddedBepInEx([string]$game) {
    $manifest = Join-Path $game $script:Manifest
    if (-not (Test-Path $manifest)) { return 'BepInEx: not installed by these tools, kept' }
    foreach ($rel in Get-Content $manifest) { if ($rel) { Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $game $rel) } }
    Remove-Item -Force $manifest
    $core = Join-Path $game 'BepInEx\core'
    if ((Test-Path $core) -and -not (Get-ChildItem $core -Force)) { Remove-Item $core }
    Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $game "$script:ShortcutName.lnk"), (Join-Path $script:StartMenu "$script:ShortcutName.lnk")
    return 'BepInEx: removed the files these tools added (its config, logs and other plugins stay in the BepInEx folder)'
}
