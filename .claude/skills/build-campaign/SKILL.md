---
name: build-campaign
description: Build an Underrail campaign (zones connected by exits, NPCs, creatures, dialogs, triggers, quests, merchants, art, new items: weapons, armor, gear, usable items, buffs, vehicles) from a person's description, using one JSON description and `ctool build`; then check, look at renders, test in the game with permission, and package. Use when asked to make, extend or fix a campaign, zones, NPCs, dialogs, quests, stores or items for Underrail.
---

# Build a campaign from a description

1. Read `AGENT-GUIDE.md` (the description format, commands, numbers, limits) and `examples/example-campaign.json`.
   For new pictures (floors, walls, objects) also read `ART-GUIDE.md`.
2. Get ctool: the installed `%LOCALAPPDATA%\UnderrailCampaignEditor\ctool.exe` (installed by `install.ps1`), or, in the source, build it
   (`dotnet build UnderrailCampaign.slnx -c Release`; from WSL `"/mnt/c/Program Files/dotnet/dotnet.exe" build "$(wslpath -w
   UnderrailCampaign.slnx)" -c Release` and `chmod +x` the exe): `src/Underrail.Campaign.Tool/bin/Release/net48/ctool.exe`.
   `ctool where` prints the game folder: run ctool from that folder with Windows paths (from WSL: `wslpath -w`).
3. Plan before writing: the zone map (which zone connects to which, by which edge), people and creatures per zone, story
   variables (one prefix for the campaign), quests and which step sets what. Keep the plan in `"notes"` in the JSON.
   Ask the person only about real choices (tone, names, difficulty); fill in details yourself.
4. Look up every name you use (`ctool palette`, `characters`, `items`, `stores`, `zones`, `names`, `factions`); never guess.
   Save long lists to a file and search that (`ctool palette > palette.txt`); use `grep -a`, because names like "Glöck"
   aren't UTF-8 and plain grep then treats the file as binary and prints nothing. When the description names something the
   game doesn't have (an item, a currency, a behaviour), pick the closest real one and list it for the report.
4b. New items (`"items"`, AGENT-GUIDE "items"): every item is a copy of a game item (`"like"`), so pick the closest one of
   the same kind first (`ctool item <path>` prints what it starts with), then change what the person asked for. Recipes:
   | Asked for | Like | Then |
   |---|---|---|
   | a melee weapon (bat, pipe, axe) | `weapons\\steelcrowbar` (club), a sledgehammer, a knife, `xpbl` swords/spears | `damage`, `actionPoints`, `onHit` (`ctool hit-effects`) |
   | a gun | a game gun of that kind (`ctool items` pistol/smg/rifle...) | `damage`, `range`, `magazine`, `burstShots`, `precision` |
   | a flamethrower | `weapons\\xphw\\m60` | Heat `damage`, `range` 5, `actionPoints` ~15, `"abilities": ["ThreadBotFlamethrowerAttack"]`, `"ownAttacks": false`, an icon for it in `"icons"` |
   | armor, a helmet, goggles, boots, a belt | the game piece of that slot (`armor\\...`) | `resistances`, `armorPenalty`, `strength`, `effects` |
   | gear with bonuses (night vision, +skills, speed) | any wearable | `effects` (`ctool effects <word>`: MBAFE attribute, MSFE1 skill, DE1 night vision, MMSE speed) |
   | a consumable (stim, drug, food) | `Health Hypo` / a food | `"use": { "consumed": true, "buff": {...} }` |
   | a usable gadget (radio, map, keycard, teleporter) | `devices\\compass` | `"use": { "do": [ set / giveItem / travel / startQuest / startDialog ] }` |
   | a vehicle (bike, cart, mech) | `devices\\compass` (the key) + a fuel item like `Fusion Cell` | `"use": { "mount": { look, fuel, minutesPerFuel, effects } }`; the look is a game body |
   Give every item its own `icon` when the person provides pictures (or one of the game's: an item path, a named icon).
   Say what's experimental (vehicles, creature abilities on weapons) and what can't be done: new attack kinds or
   animations, new kinds of effect, a new body look (the vehicle borrows one).
5. Write the description in `campaigns/<Name>.json` in the current folder (or where the person says), a few zones at a time,
   and run `ctool build <campaign folder> <json>` after each step. Fix every `ERROR` and package `Error` it prints.
6. Render every zone (`ctool render <zone.uz> <zone_L1.uzl> <png>`) and read the PNG: closed walls, open doorways, exits
   on edges with a way back, waypoints on free floor, NPCs where described. Then `ctool cells` each zone and trace every
   route through the text map: large objects (railcars, machines) take more tiles than they seem to, sometimes across a
   wall. The picture alone hides a lane they block.
7. Before reporting, walk through the story as the player, step by step, for every ending: is each step reachable, can it
   get stuck (an ending that needs two actions when the player does one), and does the journal or a dialog say what
   changed? Then compare the person's description with what you built, point by point, and list what is missing.
8. Report to the person: what was built (zones and connections, NPCs, quests, merchants), what the build checks found,
   pictures of the zones, and anything of their description you couldn't do (the guide's Limits) and what you did instead.
9. In-game testing only when the person agrees, following the guide's "Testing in the game" (back up and restore the
   autosaves; never touch the game's own files; ask before driving the game window).
10. When they're happy: `ctool pack <campaign folder> <zip> [--requires ...]` and tell them where the zip is. Players unzip it
    and double-click `Install.cmd`: it finds the game (Steam or GOG), installs the bundled BepInEx if needed, sets
    `BepInEx.cfg` to start underrail.exe and copies the campaign in; they play with "Launch UnderRail (with campaigns)".
    When the game has UnderRailWorks, `Install.cmd` copies the campaign into `Mods` instead (and CampaignRuntime, when its
    items use buffs or mounts) and they start the game as usual.

Never modify files under the game's `data` folder. Campaigns live in `<game>\Campaigns\<Name>` (`<game>\Mods\<Name>` when the
game has UnderRailWorks: `ctool where` says so); existing campaigns (such as
`Campaigns\Sample`) hold the person's own work: don't build into them or delete them unless asked.
