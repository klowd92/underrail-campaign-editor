---
name: build-campaign
description: Build an Underrail campaign (zones connected by exits, NPCs, creatures, dialogs, triggers, quests, merchants, art) from a person's description, using one JSON description and `ctool build`; then check, look at renders, test in the game with permission, and package. Use when asked to make, extend or fix a campaign, zones, NPCs, dialogs, quests or stores for Underrail.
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

Never modify files under the game's `data` folder. Campaigns live in `<game>\Campaigns\<Name>`; existing campaigns (such as
`Campaigns\Sample`) hold the person's own work: don't build into them or delete them unless asked.
