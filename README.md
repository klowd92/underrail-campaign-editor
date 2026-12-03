# Underrail Campaign Editor

Unofficial, fan-made tools for making campaigns for [Underrail](https://www.underrail.com/) by Stygian Software: zones, art,
NPCs with gear, dialogs, triggers, quests, merchants, packaged for players. An AI agent can build a whole campaign from a
written description (AGENT-GUIDE.md).

Like the [save editor](https://github.com/klowd92/underrail-save-editor), it doesn't reimplement the game's formats. It loads `underrail.exe` as a
library and reads and writes every file with the game's own serializer. In the game, a BepInEx plugin loads the content from a
separate folder; no game file is modified.

**Status:** maps, art, NPCs (with gear), dialogs, triggers, quests, items and merchants are ready to build with and verified
in the game; campaigns can be packaged for players. ROADMAP.md has what a campaign needs, where each part stands, and the TODO.

## How it fits together

| Part | What it does |
|---|---|
| `src/Underrail.Campaign.Core` | Loads the game's code; reads and writes zones, layers, dialogs, characters, quests, stores and locale definitions; the zone and package checks; the campaign builder (`CampaignBuilder`). |
| `src/Underrail.Campaign.Editor` | The map editor (WPF). |
| `src/Underrail.Campaign.Studio` | The asset studio (WPF): the campaign's own palette items, from PNG images or the game's sprites. |
| `src/Underrail.Campaign.Npcs` | The NPC studio (WPF): the campaign's own NPCs, made from the game's characters. |
| `src/Underrail.Campaign.UI` | What the tools share on screen: the theme, the window frame (with the ? About button), help, the Quests, Stores and Package windows. |
| `src/Underrail.Campaign.Tool` (`ctool.exe`) | Command line: build a campaign from a description, look things up, render and check zones, package, self-tests. |
| `src/Underrail.Campaign.Plugin` | BepInEx plugin (the "campaign loader"). Lays each `<game>\Campaigns\<name>\data` folder over the game's `data` folder (zones, layers, dialogs, characters, stores, sprite models, textures, locale definitions) and adds campaign quests to the game's list. |
| `tools/` | Installers (`install.ps1` Windows, `install.sh` WSL; `UnderrailSetup.ps1` finds the game and sets up BepInEx for them and for players' `install-campaign.ps1`; `get-bepinex.ps1` fetches the BepInEx pinned in `bepinex.txt`; `setup-test.ps1` tests them), the release zip (`release.sh`), UI automation for tests (`uia.ps1`, `window.ps1`), data inspection (`dump.py`, `model.py`, `roundtrip.ps1`), app icons. |
| `examples/`, `AGENT-GUIDE.md`, `.claude/skills/` | A complete example campaign description, the manual for building from descriptions, the Claude Code skill. |
| `RESEARCH.md`, `ROADMAP.md`, `CLAUDE.md` | How the game's content works; plan, status and TODO; notes for AI agents working on this code (tests, rules). |

A campaign folder mirrors the game's data folder:

```
<game>\Campaigns\Sample\data\
  Maps\Locale\Static\ce_hideout.uz        new zone
  Maps\Locale\Static\ce_hideout_L1.uzl    its NPCs, doors, containers
  Maps\Locale\Static\cc10.uz              an existing zone, changed (a new exit)
  Maps\World\campaign.world               locale definitions for new zones
  Dialogs\campaign\ce_hollis.udlg         a new dialog
  Locale\Custom\Sample\pillar.xnb         a picture made in the asset studio
  Meta\Materialization\Locale\Custom\Sample\pillar.mu            its sprite model
  Meta\Playfield\Blueprints\Locale\Custom\Sample\pillar.upeb    its palette item
```

## Setup

**With UnderRailWorks** ([github.com/Rhiyo/UnderRailWorks](https://github.com/Rhiyo/UnderRailWorks): the game on 64-bit
.NET 10 with a mod framework) a campaign is a Works mod instead: `<game>\Mods\<id>`, with a `mod.json` beside its `data`
folder, loaded without BepInEx and switched on and off in the main menu's Mods screen. The installers notice Works and do
that (no BepInEx, campaign loader or shortcut; Sample goes to `Mods\Sample`), and the tools default to campaigns in `Mods`.
Works leaves `underrail.exe` as it is (it lives in `<game>\UnderRailWorks` and starts from start files beside the exe);
with Works 0.0.1, which replaced the exe, the tools load the original it kept as `underrail.exe.backup`. `ctool pack` and `ctool build` write the `mod.json` (`ctool
manifest <campaign>` on its own); quests are `content\quests.json` in Works' content-pack format, which both loaders read.
The campaign scripts (items' buffs and mounts), weapon-bound abilities, campaign icons and campaign loot come from the
**CampaignRuntime** Works mod (`src/Underrail.Campaign.Works`): the same code the BepInEx plugin runs
(`src/Underrail.Campaign.Runtime`), with the scripts' names added through Works' named-script API. A campaign whose items
use them requires it in its `mod.json` (`ctool pack`, `build` and `manifest` add it, and take it out when no longer
needed); its zip carries it (`Mods\CampaignRuntime`), and `Install.cmd` installs it on a Works game unless a newer one is
there. The tools' installer keeps a copy for packaging (`works\CampaignRuntime`). Build it against a Works build:
`dotnet build src/Underrail.Campaign.Works -c Release -p:WorksDir=<folder with UnderRailWorks.dll and FNA.dll>` (an installed game's `UnderRailWorks` folder, or Works' `dist/UnderRailWorks/UnderRailWorks`); the
output folder `bin/Release/CampaignRuntime` goes into the game's `Mods` folder. `ctool works-test <that Works folder>
<CampaignRuntime.dll>` runs it on the game's code without starting the game. It needs an UnderRailWorks with named
scripts (`Scripts`, `Character.GameObject`: Works' main since December 2026; Works has no release with them yet). On an
older Works it isn't loaded, and the Mods screen names the missing member (Works checks every member a mod uses before
loading it). Tried in the game (Dec 2026, Windows, GOG): a stim's buff, a bike's mount, a flamer's weapon-bound flame,
quests from `content\quests.json`; on Works 0.0.1-dev.23 with the new names (`CampaignRuntime.Buff`,
`workslab.wl_quest`): the buff, the quest, and the flamer fired with the gun's animation (the weapon in hand, not the
hands). Not yet seen in the game: the flamer's icon in the Gear list, refuelling and running out of fuel.

Names, as Works' maintainer asks (Dec 2026):
- **Quests:** a campaign's quest is `<mod id lower-cased>.<name>` in the game (`example.ex_rathounds`), under Works and
  the campaign plugin alike, and the editor writes that in dialogs, triggers and item uses (the pickers and `ctool build`
  do). The case matters: the game completes and fails a quest by its exact name. Campaigns made before keep working with
  plain names (both loaders also know a quest by its plain name, unless a game quest has it); the zone and package
  checks note them. The mod id is mod.json's `"id"`, else the folder's name: renaming either after writing dialogs
  changes the names (the checks then report unknown quests; rebuild or pick them again).
- **Scripts:** `CampaignRuntime.Buff`, `.RemoveBuff`, `.Mount` (named after the mod, as Works asks); the old
  `Campaign.Buff`... still run the same scripts.
- **`"works"` in mod.json:** `0.0.1-dev`, the lowest Works a campaign needs (an older `"0.9"`, the API number the editor
  wrote before, is replaced on the next pack or build).

Requires Windows and Underrail 1.3.x (Steam or GOG). The campaigns run under BepInEx 6 for .NET Framework (x86), the mod
loader, or under UnderRailWorks when it is installed in the game (below, "With UnderRailWorks"). BepInEx: the installer brings it (the official
[6.0.0-pre.2](https://github.com/BepInEx/BepInEx/releases/tag/v6.0.0-pre.2) build, LGPL-2.1, pinned with its SHA-256 in
`tools/bepinex.txt`) and sets it up, so there is nothing to install by hand.

Install from a release (no build tools needed): download `UnderrailCampaignEditor-<version>.zip` from the
[Releases](https://github.com/klowd92/underrail-campaign-editor/releases) page, unzip it anywhere, and right-click
`install.ps1` > **Run with PowerShell**. The release's `README.txt` says what gets installed where and how to start; the
release holds:

```
README.txt, install.ps1, LICENSE.txt     start here; the one thing to run
AGENT-GUIDE.md, ART-GUIDE.md, examples\, .claude\skills\   for an AI assistant started in this folder
docs\Manual.md                           this manual
files\                                   what install.ps1 installs: app\, plugin\, bepinex\, UnderrailSetup.ps1
```

The release is one set of Windows programs. From WSL, run the same programs: `tools/install.sh` builds from source, or call
the release's `install.ps1` through `powershell.exe`. There is no native Linux build, because the tools host the game's own
Windows code.

Install from source (needs the .NET SDK, any version from 6, on Windows):

```
powershell -ExecutionPolicy Bypass -File tools\install.ps1            # or tools/install.sh from WSL
```
It finds the game (Steam libraries first, then GOG; `-GameDir <folder>` otherwise), then:
- installs BepInEx into the game folder if it has none (a BepInEx already there, in either layout, is kept as it is);
- makes `BepInEx\config\BepInEx.cfg` start the game: `[Preloader.Entrypoint]` `Assembly = underrail.exe` (a different value
  is replaced and the old file kept as `BepInEx.cfg.before-campaigns`);
- installs the campaign loader into `BepInEx\plugins\UnderrailCampaign`, and the editor, the asset studio, the NPC studio and
  `ctool.exe` into `%LOCALAPPDATA%\UnderrailCampaignEditor` with Start menu entries;
- makes the shortcut **Launch UnderRail (with campaigns)** in the game folder and the Start menu;
- makes a sample campaign from your game files if `Campaigns\Sample` doesn't exist (`-Sample` regenerates it, overwriting what
  you saved there).

`-Remove` removes the loader and the tools; campaigns and BepInEx stay (`-Remove -RemoveBepInEx` also removes the BepInEx files
the installer added, never one that was there before). Game files are never changed.

Start the game with **Launch UnderRail (with campaigns)** (`BepInEx.NET.Framework.Launcher.exe`) to play campaigns (Steam,
GOG Galaxy and `underrail.exe` start it without them). `BepInEx\LogOutput.log` lists the campaigns found, the patched game methods and every campaign file loaded.

## For developers

- **Build**: `dotnet build UnderrailCampaign.slnx -c Release "-p:GameDir=<game folder>"` (the plugin compiles against
  BepInEx's dlls there). Everything targets .NET Framework 4.8 x86: the tools load the game's own code (32-bit .NET Framework on
  XNA 4.0) and call it, which is why every file they write loads in the game. Newer .NET can't host it.
- **Never** hard-code the game's obfuscated names (they change with each build): find types by serialization tag, fields by
  serialization key or surviving real names, methods by signature (CLAUDE.md: Rules). `ctool bindings` checks every link.
- **Tests**: `ctool` has an offline test per feature (CLAUDE.md: Offline tests): they build content in a scratch folder with
  the game's code and read it back. In-game tests need the person at the PC and back up the autosaves first.
- **Finding out how the game works**: a decompiled copy of its code (ILSpy, dnSpy; never committed) plus `ctool tree` and
  `tools/dump.py` on its data files; RESEARCH.md records what was found.
- **Release**: `tools/release.sh <version>` (WSL) builds `out/UnderrailCampaignEditor-<version>.zip`: the programs, the plugin,
  BepInEx, `install.ps1` at the top, `release/README.txt` (the people's readme: keep it in step with the tools), the guides,
  the example and the build-campaign skill; it refuses binaries that name local folders and a version not set in
  `Directory.Build.props` and the plugin's `[BepInPlugin]`.
- **BepInEx**: the version is pinned in `tools/bepinex.txt` (URL and SHA-256); `tools/get-bepinex.ps1` puts it in
  `out\bepinex`, which the plugin compiles against and packaging bundles. To move to a newer BepInEx, change the pin, run
  `tools/setup-test.ps1`, and check `Patched ...` in the game.
- Contributions: keep the rules above, add a test, and update the docs (README, RESEARCH, ROADMAP, AGENT-GUIDE when the
  description format changes).

## The map editor

Start menu: **Underrail Campaign Editor** (installed by `tools/install.sh` to `%LOCALAPPDATA%\UnderrailCampaignEditor`;
started from the WSL folder, Windows asks for confirmation every time because it treats `\\wsl.localhost` as a network location).
F1 opens the help, with a tutorial that builds a zone and links it into the game.

- **New zone**: a blank zone of any size, filled with a floor, lit like an existing zone (whose ambience, music and level it also
  copies into its locale definition), with a waypoint `Start` in the middle.
- **Open zone** (Ctrl+O): any of the game's 789 locale zones or a campaign's (tagged with the campaign). A campaign's copy of a
  game zone opens instead of the game's.
- The map is drawn from the game's own sprites with its projection and draw order; NPCs and creatures in their standing pose.
  Exits (green, with their destination), other triggers (yellow), waypoints (blue) and creature names are overlays.
  The mouse wheel zooms around the cursor (or −, +, Fit), Shift+wheel scrolls sideways, right-drag pans.
- **Select** (S): click a sprite (creatures by their tile), drag to move; Alt+click picks a trigger or waypoint (again to cycle).
  Arrow keys move one tile, PageUp/PageDown change height, F / Shift+F step the frame, Delete removes. The inspector edits
  name, location and frame and shows the tile formation (what blocks movement); it lists everything on the tile, and all
  triggers and waypoints.
- **Place** (P): pick a blueprint in the palette (the game's 2,981, filterable, with a preview), click or drag. Floors replace
  the floor on the tile. With *Connect walls*, walls pick their frames from their neighbours, as in the game's editor.
  Creatures, containers, doors and usable objects go into the layer, as in the game's zones.
- **Erase** (E): click or drag.
- **Exit** (X): drag a rectangle, then pick the destination zone and its arrival waypoint (listed from that zone) and Apply.
  Shift+arrows resize. **Waypoint** (W): click to add; name, location and facing in the inspector.
- **Trigger** (T): drag a rectangle; in the inspector: every time or once, player only, **only if** (the dialogs' requirements,
  all or any) and what it does **when entered / left**: set yes/no or number variables (the dialogs' `context.<name>`), start a
  dialog with an NPC in the area, start / complete / fail a quest. The game's own triggers show their jobs in words and keep them.
- **Undo / Redo** (Ctrl+Z / Ctrl+Y): every edit; a paint stroke or a drag is one step.
- **Save** (Ctrl+S) writes into the campaign folder (the "Campaign" box): the zone if its static part changed, the layer if it
  changed, and a new zone's locale definition. Every file is read back with the game's serializer before it replaces the old one.
- **Save as new zone** saves a copy under a new name with new ids, and adds its locale definition to the campaign's `campaign.world`.
- **Check** (also after each change and each save; Problems tab, markers on the map): exits that lead nowhere, to missing zones
  or waypoints, or to zones without a locale definition; exits covering only unwalkable tiles; arrival waypoints in walls;
  duplicate waypoint names; things outside the area; exits of the campaign's other zones that arrive at missing waypoints.
  `ctool check <campaign> [zone...] [--requires <folder>]` runs the same check from the command line.

`UnderrailCampaignEditor.exe <zone>` opens that zone. Not yet: lighting, armour and weapons on NPC sprites.

**Mix floors** (on by default): painted floors get one of their variants at random. Area floors from the studio go down as a
block at the cursor (top-left), one undo step.

The palette lists the campaign's own items (from the asset studio) first, under the campaign's name; coming back to the editor
after saving in the studio updates the palette and the map.

## The asset studio

**ART-GUIDE.md** says exactly what pictures the game needs (angle, sizes, frames, the wall frame map), with prompts for image
generators, and how an agent imports a batch of pictures with a manifest (`ctool import`, installed next to the tools).


Start menu: **Underrail Asset Studio** (same folder as the editor; both use the campaign chosen in either). F1 has a tutorial.

- **Image**: a palette item from a PNG (with transparency): an **object** (any frame size, one tile or more), a **floor** (96×48
  frames, each a variant) or a **wall** (18 frames, 6×3, picked by the game's joining rule). The picture is cut into columns × rows
  frames; pictures up to 2048×2048 (the game's graphics profile).
- **Game sprite**: a palette item using one of the game's sprites with its own name, size and blocking (a rock you can walk through).
  **Export picture…** saves a game sprite's frames as a PNG to draw over (e.g. a wall set, to keep the frame order).
- Square, top-down textures (a 64×64 cobblestone) become floor tiles with **Make isometric floor tiles**: each square is turned
  and squashed into the game's 96×48 diamond, with the game floors' own edge, sampled with wrap-around so seamless stays seamless.
- **Make an area**: a top-down picture of a whole area (an island, a path) spread over N × M tiles, each tile's part turned into
  a floor frame with neighbours continuing into each other; mostly empty tiles are left out, empty parts can be filled with a
  game floor. The map editor places it as one block. (`ctool floor-map` is the command-line prototype.)
- **Trim margins** crops blank borders (transparent or one solid colour, as image generators add); floors in the game's shape
  can be **placed as a block** (frame column/row = tile x/y) instead of being variants of one tile.
- Walls need 6 × 2 frames (the game's joining rule uses 12; a third row holds hand-picked variants); Help, Recipes maps them.
- **Animated** objects (fire, smoke, lights) play their frames in a loop, as the game's effects do; the preview plays them.
- PNG files dropped on the window are imported (several at once: all but the last are saved as they come);
  `UnderrailAssetStudio.exe picture.png` starts with a picture. Switching an item's kind remembers each kind's settings.
- An item's file id is fixed once saved (zones refer to its sprite by it); **Copy** makes a new item with another id.
- Help (F1) has recipes with sizes for floors, objects, big objects, animations and wall sets.
- The preview is a small zone drawn by the editor's renderer: the item on a floor of your choice next to a barrel for scale, a floor
  laid out to show its seams, a wall set built into a room and joined. Drag the picture (or arrow keys) to stand it on its tiles;
  **Auto anchor** puts its lowest pixels on the footprint's bottom corner.
- What it blocks: nothing, an obstacle (code 1, like rocks), solid (1, 2), a wall (0, 1, 2, 17), or custom codes.
- **Save** writes the texture (`.xnb`, uncompressed, premultiplied), the sprite model (`.mu`) and the palette item (`.upeb`) into
  the campaign; each is read back before it replaces the old one. `ctool asset-test <dir>` runs the whole chain without a window.

## The NPC studio

Start menu: **Underrail NPC Studio**. F1 has a tutorial.

- **Game characters** tab: the game's 312 character definitions (`data\Rules\Characters`), each shown with its body, portrait,
  faction and stats. **New NPC** makes your own from one.
- Edit the name, character id (how dialogs and scripts refer to the person), gender, level, faction, body (the game's body
  names, as character definitions use them: `rb` is drawn with the armored sprites `pl_rb`),
  portrait, default dialog, the 7 attributes and 24 skills (named as the game shows them). The preview is the NPC as the
  template builds it, standing.
- **Save** writes the definition (`data\Rules\Characters\Custom\<campaign>\<id>.char`) and a palette item (template `ChT`,
  like the game's NPC items, with the default dialog). The map editor places it into the zone's layer with the game's dialog
  aspect. The plugin loads campaign definitions in place of the game's.
- **Dialogs** (toolbar) or **Edit dialog…** (Talk) opens the dialog editor: any dialog (the campaign's, or the game's: saving
  puts your version into the campaign, which replaces the game's) as a tree: the start, NPC lines, player answers, links back
  ("back to: …"). Each step: its text, **Shown when** (a yes/no or number variable, the player's skill or attribute at least N,
  has an item, gender; all of them or any one), **Then** (set or add to variables, start / complete / fail a quest, take or give items, give experience, take the player
  to a zone: a dialog can lead into the campaign without an exit on the map), **Leads to** and
  Link. Logic the editor doesn't make (scripted jobs, cutscenes...) is described in words where known and kept as it is.
- **Gear**: what the NPC wears (by slot: Weapon1/2, Armor, Helmet, Belt, Boots, ShieldEmitter, Quick0…), carries (any of the
  game's items, by name, with counts) and its **random gear**: the game's generators rolled when the game first creates the
  NPC (e.g. Ezra rolls a 5 mm pistol and a level 15–20 primary weapon). **Equip** finds the slot an item fits; **Remove**
  on a random entry stops it being rolled. Carried items can be looted or stolen. The same objects as the player's in a save
  (the save editor's Inventory tab). `ctool gear-test <dir>` runs it without a window.
- **Merchants**: **Stores** (toolbar) edits what merchants sell: start from one of the game's 73 stores (currencies, restock
  time, what it buys), then shipments of items (one can wait for a yes/no variable, so stock grows with the story) and the
  restock time in game minutes. Saved as `data\Rules\stores\<name>.store` (gzipped, as the game reads stores); the plugin
  loads campaign stores in place of the game's. The NPC's **Merchant** field names its store; the map editor places it with
  the game's merchant aspect; a dialog answer with **start trading** opens the trade window. `ctool store-test <dir>`.
- **Items** (toolbar, also in the map editor and the asset studio as **Inventory**): new inventory items, each made like a
  game item (a bat like the Steel Crowbar keeps its club swings, sounds and slot): name, description, icon from a PNG (fitted
  into the game's 33×33), level, value, weight, stack; weapons' damage (types), action points, critical chance and damage,
  strength, precision, range, bursts, magazine, energy and on-hit effects; armor's resistances, penalty and strength; and
  what equipping it does, from the 85 kinds of effect the game's items use (night vision, attributes, skills, movement,
  action points, immunities...), each shown in the game's own tooltip words (`ctool effects`); and abilities it grants, from
  the game's 321 (weapons' special attacks; creatures' such as the robots' flamethrower, untried for players: `ctool
  abilities`). Saved as
  `data\Rules\Items\Custom\<campaign>\<id>.item` (gzipped) and `data\icons\Custom\<campaign>\<id>.xnb`; the plugin's item
  loader reads them, and every item list shows them first (★). Saves keep an item's path: players need the campaign.
  **When used**: an item can run the game's jobs (travel, give items, set a variable, start a dialog), or the campaign
  plugin's scripts: a buff (a status effect with any of the effects, for minutes or until switched off) or a vehicle (a
  key: the rider takes another body's look, gets the riding effects, uses up fuel; using it again gets off).
  `ctool item-test <dir>` (offline; not yet seen in the game).
- **Package** (toolbar, also in the map editor): the same checks and zip as `ctool pack` (below).
- Not yet: feats, a dialog test player.
- **Quests** (toolbar, also in the dialog editor and the map editor): the campaign's quests, each a name, a journal heading,
  a journal text and the experience it gives (classic and oddity). Saved as `content\quests.json`, UnderRailWorks' content-pack
  format (`{ "quests": [ { "id", "group", "xp", "oddityXp", "text" } ] }`, one quest per line, agents can write it too), which
  both the campaign plugin and UnderRailWorks read; campaigns from before keep `data\Quests\quests.json` until the next save.
  The loader adds them to the game's quest list when the game starts (a campaign quest named like a game quest replaces it
  under the plugin; under UnderRailWorks dialogs and triggers naming it act on the game's quest; the package check warns). Dialog actions and trigger jobs start, complete (gives the experience) and fail them; quest
  pickers list the campaign's quests first, then the game's 279. Progress within a quest: variables.

## Building a campaign from a description (AI agents)

An agent (or a person who prefers text) writes one JSON file describing the campaign (zones with floors, walls, objects,
creatures, NPCs, waypoints, exits and triggers; NPCs with gear, dialogs, stores; dialogs as trees with conditions and
actions; quests; stores) and runs `ctool build <campaign folder> <campaign.json>`, which makes everything with the editors'
own code and ends with the package check. **AGENT-GUIDE.md** is the manual (format, commands, numbers, limits, testing);
`examples/example-campaign.json` a complete small campaign (3 zones, a merchant with a quest, creatures, triggers, the way
in from Sample's ce_hideout). Lookups: `ctool palette | preview | characters | items | stores | zones | dialogs | factions |
names`. Claude Code picks up the workflow from `.claude/skills/build-campaign`. `ctool build-test` builds the example and
feeds broken descriptions.

## Packaging a campaign for players

```
ctool pack <campaign folder> <out.zip> [--requires <campaign folder>]... [--force] [--plugin <dll>]
```
Checks the campaign, then writes one zip: `Campaigns\<name>\...`, the plugin (`BepInEx\plugins\UnderrailCampaign`),
`INSTALL.txt`, and `Install.cmd` with `install\` (the installer scripts and the bundled BepInEx). Players need only their own
game: they unzip, double-click `Install.cmd` (it finds the game, sets up BepInEx and its config if needed, copies the loader and
the campaign, warns about missing required campaigns, makes the **Launch UnderRail (with campaigns)** shortcut;
`Install.cmd -Remove` removes the campaign) and play. No game source, no code per campaign. The checks (errors stop the packaging):
- every data file reads with the game's serializer; no file holds a path from this machine (`C:\Users\...`);
- the zone check on every campaign zone; placed NPCs' dialogs exist; NPC palette items have their definitions;
- dialogs: quests they start / complete / fail exist, zones they take the player to exist; old compressed dialogs go in
  uncompressed;
- quests are valid; copies of the game's zones are listed (the package ships modified game content);
- items that stores, NPCs, containers and give jobs name exist (in the game or the campaigns); campaign items' icons exist
  and their codes aren't a game item's.
`--requires` names campaigns this one is built on (players install those too; INSTALL.txt says so): e.g. a campaign whose
copy of my_zone relies on Sample's locale. Sample itself packs with 0 errors (3.7 MB). `ctool pack-test` seeds each mistake.

## After a game update

The tools never use the game's obfuscated names (they change with every build). They find types by serialization tag (stable:
saves depend on them), fields by serialization key or by real names that survived (`Areas`, `Name`, `Skills`), and methods by
signature. After an update:

1. `ctool bindings` (installed next to the tools; run it from the game folder) checks every link into the game's code and says,
   for each that broke, where its lookup lives.
2. Start the game with the campaigns launcher: `BepInEx\LogOutput.log` lists each plugin patch ("Patched ..." or "Could not patch").
3. Fix a broken link by adjusting its signature or key in the one place named; the test commands (`ctool doc-test`, `asset-test`,
   `npc-test`) then show whether everything works again.

What breaks after an update, and where to look:

- **Obfuscated names** (`esl`, `amc.m`) change every build: nothing uses them, so nothing breaks there.
- **Serialization tags and keys** (`CD`, `CD:C`, `LIDP:P`) only change when the game changes its file layout, since old saves
  must still load. `ctool bindings` lists each key the tools use, by data kind, and reads every game character and its gear.
- **Method signatures** (the plugin's patches, the gear's slot methods, the usable aspect's cursor) are the fragile links:
  each is a "the one method that takes X and returns Y" lookup, checked by `ctool bindings` (the tools) or logged at start-up
  (the plugin). When one matches nothing or two, the message names the signature; find the new method in a decompiled copy
  of the game (search for the serialization key it works with) and adjust the lookup.
- **Data layouts** (a new kind of item provider, as Carnifex's independent items were for the NPC Studio) show as "no field
  is serialized under '...'" on one file: `ctool characters` lists every unreadable character, `ctool tree <file> <tag>
  <tag>` shows the object in depth.

## The sample campaign

`ctool sample <outDir>` builds the first test of the whole chain:

- **Hollis's Hideout** (`ce_hideout`): a new zone made from Core City's `cc7`, with new ids for everything copied.
- **Hollis**: Mac from `cc7`, renamed, with a new character id and a new dialog that remembers whether you have met.
- **The way in**: an exit on Core City's main square (`cc10`, tiles 12–14 × 11–12, 3 × 2, invisible) and a waypoint to come back to.

### Testing it in the game

Verified on 1.3.1.2 (2026-10-29): the exit leads to the hideout, Hollis's dialog opens, and the log lists every campaign file loaded.

1. Start the game with **Launch UnderRail (with campaigns)** in the game folder (`BepInEx.NET.Framework.Launcher.exe`).
   The normal launcher, GOG Galaxy or `underrail.exe` start the game without the plugin.
2. Load a save in Core City's main square (`cc10`), e.g. the `crafting` save. Don't save over it: use a new save name if you save.
3. Walk into the middle of the square (tiles 12–14, 11–12; the bar door is at 3, 1). The exit is invisible.
4. You arrive in Hollis's Hideout. Talk to Hollis: the first greeting, then "Back again?" on the next talk. The west exit leads back to the square.

If a save made inside the hideout is loaded without the plugin, the game can't find the zone.

## Disclaimer

This is an unofficial, fan-made tool. It is not affiliated with, endorsed by or supported by Stygian Software.
Underrail and all of its icons, portraits, artwork, text, game data, code and other resources and intellectual property
are © Stygian Software. This repository contains none of them: the tools read them from the user's own installation at run
time, and campaigns made with them need the game to be played. The tools never change the game's own files.

Back up your saves and your campaigns. Use at your own risk. Every window's **?** button shows this notice.

## License

MIT (LICENSE), for this repository's own code and documents. Underrail and its content are © Stygian Software.

## Author

klowd92 (github.com/klowd92 · reddit.com/u/klowd92)
