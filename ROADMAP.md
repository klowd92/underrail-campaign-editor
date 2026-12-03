# Roadmap

Decisions and next steps, newest first. RESEARCH.md has the findings, README.md how to use what exists.

## Campaign readiness (2026-10-31)

What a campaign needs, and where the tools stand. ✅ works (tested in the game), 🟡 partly, ❌ missing.

| Need | State | What exists / what's missing |
|---|---|---|
| Maps: zones, areas, floors, walls, objects | ✅ | Map editor and `ctool build`: new and copied zones, paint, erase, walls join, floor variants, area floors, zone check. Missing: copy/paste, lighting, several areas in a new zone. |
| Getting there: exits, waypoints, travel | ✅ | Exits and waypoints; locale definitions; an exit added to a game zone; dialog travel (`ZTA`, verified); travel jobs (`ZTJ`, verified from clickable objects); hatches and clickable objects (verified). Missing: elevators, the world map and trains. |
| Palette and art | ✅ | Asset studio: objects, floors, walls, animations from PNGs or game sprites, area pictures, batch import (ART-GUIDE.md). Missing: lights, new NPC looks. |
| Characters and creatures | ✅ | NPC studio and `ctool build`: from the game's 312 characters; identity, faction, body, portrait, stats, dialog, gear (worn, carried, random). Verified: talking, gear, campaign creatures placed and fought. Missing: feats, schedules, standing guard. Patrols: see below. |
| Merchants | ✅ | Stores (shipments, restocking, a shipment that waits for a variable), Merchant field, start trading in dialogs; verified trading in the game. The waiting shipment not yet seen arriving in the game. |
| Dialogs | ✅ | Dialog editor and `ctool build`: trees, conditions (all/any), actions (variables, quests, items, experience, trading, travel), links; game logic kept; verified. Missing: a test player. |
| Game state variables | ✅ | Yes/no and number variables shared by dialogs, triggers and stores. Missing: a campaign-wide list. |
| Clickable objects | ✅ | Map editor (Make it usable) and `ctool build` ("use"): hover name, cursor, sides, jobs when used (travel, dialogs, items...). Verified in the game. |
| Patrols | ✅ | Map editor (route on the map) and `ctool build`: waypoints in order, wait, facing; zone check. Verified in the game. |
| Doors and containers | ✅ | Map editor and `ctool build`: owner and protectors (theft, who turns hostile), locks (skill, key), contents, random loot by item category, jobs on opening, sounds; guarded areas. Verified in the game (2026-11-01): red theft cursor, the owner turning hostile, lockpicking, contents, random loot, guards attacking in a guarded area. Owned doors and keys: offline only. |
| Triggers | ✅ | Once / every time, player only, requirements; on enter / leave: variables, dialogs, quests, items, travel. Missing: random encounters, spawning. |
| Quests | ✅ | Quests window and `ctool build`; registered by the plugin; start / complete / fail; verified (journal, experience, failing). Quest steps: variables. |
| Items | 🟡 | The game's 1,463 items: required, taken, given, sold, worn. New items made like a game item: name, description, icon from a picture, level, value, weight, weapon numbers, on-hit effects (`ctool build` items, `ctool item-test`; offline only). Missing: an item editor window, effects in words, seen in the game. |
| Building from a description (agents) | ✅ | `ctool build` + AGENT-GUIDE.md + the example + the build-campaign skill; the example verified in the game up to the tunnel fight. |
| Playing it, sharing it | ✅ | Plugin; `ctool pack` and the Package button (checks, zip, INSTALL.txt, required campaigns); verified from a zip install. Installers for Windows (`install.ps1`) and WSL; BepInEx bundled and set up by them and by each campaign zip's `Install.cmd`. |
| Game updates | ✅ | `ctool bindings` (17 links; every game character read), the plugin's patch log, the test suite (CLAUDE.md). |

## TODO

In the game, still to see (with the person at the PC; CLAUDE.md: In-game tests):
- The example campaign to the end: the den trigger, reporting back to Marta (quest complete, reward), her second shipment.
- Owned and locked doors; a lock opened with its key; electronic locks; an opening job's variable read back in a dialog.
  (Verified 2026-11-01: theft, lockpicking, contents, random loot, guarded areas, patrols, hatches, clickable objects with
  travel (`ZTJ`) and give-item jobs.)
- Under UnderRailWorks (`examples/works-lab-campaign.json`, `go wl_lab` in the console; Works 0.0.1-dev.23, Windows,
  GOG, 2026-12-03). Verified: the campaign and CampaignRuntime load (Mods screen), the quest by its full name
  (`workslab.wl_quest`), the stim's `CampaignRuntime.Buff`, the flamer fired with the gun's animation. Still to see: the
  bike key (`CampaignRuntime.Mount`: the borrowed look, refuelling every 2 minutes, getting off when the fuel runs out),
  the flamer's icon in the Gear list, a campaign from before Dec 2026 (plain quest names, `Campaign.*` scripts) under
  Works, and a save made in a campaign zone loading back with Works.

Features, roughly by value (for building proper maps first):
1. ✅ **Seeing through crowded maps** (2026-11-02): Show (floors, ground things, walls, objects, creatures), Walls (V: solid,
   see-through, cut-away around the mouse; clicks go through), click again to pick down the stack, a zone check note for
   containers, usable objects and talking NPCs 90%+ behind walls (walls a trigger hides don't count). Not yet: a cut-away
   around the selection; to see in the game whether players can click a container the check notes (the game's own zones
   have some: cc_tm, cc1, jy2).
2. **Roofs and interiors**: the game hides roofs and upper walls when the player walks in (trigger jobs `SGV`/`SGV2`: show or
   hide parts); make and edit them in the Trigger tool.
3. **Lights** (placing light sources, the zone's ambient light and music; a lighting preview in the editor).
4. **Several areas and heights**: several areas in a new zone (floors of a building), stairs and raised floors (`Z`).
5. **Copy, paste and box-select** in the map editor (postponed by the person, 2026-10-31), and moving a whole room.
6. **Random encounters and spawning** (trigger jobs `SEJ` and the game's encounter triggers `RLET`).
7. **NPC behaviour per placement**: schedules, standing guard (`GuardLoc`), alarms (patrols are done).
8. **Elevators and rides** (`TDCEA`: timers, costs); the world map / train system (research first).
9. **Doors and containers, the rest**: a lock's NPC passage mode (`LEA:LPM`); a list of the game's sounds to pick from;
   random loot from other generators (lockpicks, ammo by caliber); usable objects' sides shown on the map.
10. **NPC feats** (special abilities) in the NPC studio and the description format; "take an item from an NPC" dialog action
    (`T13`, works, used only in tests).
11. New NPC and creature looks (`.mux` model complexes).
12. A campaign-wide variable list; a dialog test player; a play-test button (postponed).
13. Asset studio: several models on one picture, translucency (`Alpha`), edge walls around an area (prototype: `ctool floor-map`).
14. **New items** (started 2026-11-28; plan agreed with the person):
    - Phase 1, items from data: done offline (plugin item loader, `ItemDefinition`/`CampaignItems`, the description's `items`,
      `ctool item`, `ctool hit-effects`, `ctool item-test`, package check). Next: an Items tab in the asset studio; an
      in-game check (bat and goggles bought from a test merchant, icon, tooltip, swing, save and reload).
    - Phase 2, effects in words: done offline (2026-11-28): the 85 kinds of static effect the game's items use, in the game's
      own tooltip words (`ctool effects`), added and edited on items (description `effects`, Items window), armor
      resistances, penalty and strength.
    - Phase 3, research: done (RESEARCH.md, Phase 3 research). Items can grant any of the game's 321 abilities (`abilities`,
      `ctool abilities`): a flamer granting `ThreadBotFlamethrowerAttack` is data only, to try in the game. New ammo items:
      data; new ammo types: code. Motorcycle: the Dreadnought's mount (hard-wired) shows the recipe; needs code.
    - Phase 4 (only if the person wants it): new behaviour as general building blocks in the campaign plugin (not per-campaign
      DLLs): a parameterized mount job and status (motorcycle), registered with the game's serializer; a bike body.
    - Phase 5 (2026-11-28, offline): item uses: game jobs (`do`), and the plugin's scripts (`Campaign.Buff`, `RemoveBuff`,
      `Mount` with a borrowed look, fuel and riding effects); ScriptLinks shared by the plugin and `ctool bindings`.
    - Next: the in-game test zone (bat, flamers, goggles, a stim, a bike key with fuel, a radio; save and reload while
      riding); then real bike art (`.mux` import) and more scripts (heal, teleport, summon) as campaigns need them.
    - Flamer ammo (the person, Dec 2026, after the in-game test): a flamer made `like` the M60 takes the M60's 7.62 mm
      rounds. Give it its own fuel: a fuel item of the base weapon's caliber is data (but 7.62 rounds still fit), a new
      ammo type only flamers take is code (a CampaignRuntime building block, research first: how the game ties a
      weapon to its ammo).

For sharing: a release zip (`README.txt` for people, `install.ps1` at the top, the guides, the example, the skill;
`files\` holds the tools, the plugin and BepInEx: `tools/release.sh`); published on GitHub (klowd92/underrail-campaign-editor). Not starting a new game inside a campaign: not needed (the person, 2026-10-31).

## Status and insights (2026-10-31)

- **Plug-and-play for players.** Everything the tools make is game data the game's own engine runs. A player needs the game,
  BepInEx, the plugin (the same for every campaign) and the campaign folder, all in the campaign zip with `Install.cmd`; no
  game source, no code per campaign.
- **Portable.** Campaign files hold no machine paths; the tools and installers find the game in any Steam library or GOG.
- **Why .NET Framework 4.8.** The tools load the game's own code (32-bit .NET Framework on XNA) and use its serializer, item
  factory and logic; that is what makes every file load in the game and survive updates. Newer .NET can't host it.
- **Limits.** Logic is the game's vocabulary (conditions, actions, jobs); new kinds of behaviour would be plugin features.
  Saves made in a campaign need it installed.
- **Found only in the game** (RESEARCH.md, *Pitfalls*): the dialog aspect key, uncompressed dialogs, gzipped stores,
  once-triggers' leave jobs, experience scaling, autosaves on every zone change, characters hidden out of sight.

## Done
- Public release (2026-11-27): GitHub repo and releases (`tools/release.sh`), builds free of local paths (`Directory.Build.props`);
  BepInEx 6.0.0-pre.2 pinned (`tools/bepinex.txt`) and bundled; installers (`UnderrailSetup.ps1`: game finding, BepInEx added or
  kept, `BepInEx.cfg` entrypoint, "Launch UnderRail (with campaigns)" shortcuts, removal of only what was added); campaign zips
  carry `Install.cmd`; `tools/setup-test.ps1`.
- Sharing and polish (2026-10-31): Steam-first game finding (`GameLocator`, `ctool where`), the ? About button and disclaimers, `tools/install.ps1`, MIT license, docs for developers; trigger travel job (`ZTJ`); merchants and creatures verified in the game with the example campaign.
- Campaign builder for agents (2026-10-31): `ctool build` from one JSON description (zones, walls, objects, creatures, NPCs with gear, dialogs, triggers, quests, stores, edits of existing zones), lookup commands, AGENT-GUIDE.md, examples/example-campaign.json, the build-campaign skill, `ctool build-test`.
- Merchants and the Package button (2026-10-31): stores (Stores window, `StoreDocument`), Merchant field, merchant aspect on placement, start-trading action, store loader in the plugin, package checks for stores; Package window in the map editor and NPC studio; `ctool store-test`.
- Packaging (2026-10-31): `ctool pack` (checks, zip, INSTALL.txt, required campaigns), `ctool pack-test`; dialog travel action (`ZTA`); NPC gear verified in the game from a packaged, zip-installed campaign.
- NPC gear (2026-10-31): worn, carried and random gear in the NPC studio, from the save editor's approach; `ctool gear-test`.
- Items and experience: item picker, give items (dialogs, triggers), experience (dialogs); verified in the game.
- NPCs talk in the game (dialog aspect key, uncompressed dialogs); quests (Quests window, plugin registration, journal); all verified in the game.
- Research, the BepInEx content overlay plugin, the sample campaign (verified in the game).
- Map editor: render zones like the game, place/move/erase with the game's templates, walls join, exits and waypoints, blank zones,
  undo/redo, NPC sprites, palette with thumbnails, zones browser, help and tutorial, local install with a Start menu entry.
- Zone check (after each change and save, Problems tab, `ctool check`).
- Asset studio, first version: objects, floors and walls from PNGs, palette items from game sprites, previews drawn by the
  renderer, the editor's palette lists campaign items, plugin overlays for models and textures (verified in the game),
  square textures → isometric floors, animated objects, export of game sprites as templates, drop to import, recipes in help.
- Triggers in the map editor (JTR): requirements, jobs on enter / leave, undo, zone check.
- Dialog editor (in the NPC studio): any dialog as a tree, text, conditions (all/any), actions, links, order; game logic kept.
- NPC studio, first version: NPCs from the game's characters (identity, faction, body, portrait, dialog, attributes, skills),
  palette items placed with their dialog, plugin redirect for character definitions; `ctool bindings` for game updates;
  ART-GUIDE.md and `ctool import` for batches of pictures.
- Area floors from top-down pictures (studio Make an area; the editor places the block), Mix floors (random variants when
  painting), walls from 6 × 2 frames with the frame map in help.
