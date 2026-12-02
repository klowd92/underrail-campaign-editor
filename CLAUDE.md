# Underrail Campaign Editor

Content tools for Underrail. Read README.md (layout, usage) and RESEARCH.md (how the game's content works) first.
Building a campaign from a description: AGENT-GUIDE.md and the build-campaign skill. Plan and TODO: ROADMAP.md.

## Build and install

Windows (PowerShell):
```
powershell -ExecutionPolicy Bypass -File tools\install.ps1            # build; BepInEx if missing + its cfg; plugin + tools; shortcuts; Campaigns\Sample only if missing
powershell -ExecutionPolicy Bypass -File tools\install.ps1 -Sample    # regenerate Campaigns\Sample: it holds the person's own edits, ask first
powershell -ExecutionPolicy Bypass -File tools\install.ps1 -Remove   # [-RemoveBepInEx]: only the BepInEx files it added
dotnet build UnderrailCampaign.slnx -c Release -v q -nologo "-p:GameDir=<game folder>"   # build only
```
WSL: `tools/install.sh [--sample|--remove]` (runs install.ps1); build only with `"/mnt/c/Program Files/dotnet/dotnet.exe" build "$(wslpath -w
UnderrailCampaign.slnx)" -c Release -v q -nologo`; built .exe files need `chmod +x` before running from WSL.

The game folder is found by `GameLocator` (UNDERRAIL_DIR, then every Steam library, then GOG); `ctool where` shows it; the
installers use the same order (`tools/UnderrailSetup.ps1`). BepInEx is pinned in `tools/bepinex.txt` (official 6.0.0-pre.2,
net40 x86, SHA-256); `tools/get-bepinex.ps1` puts it in `out\bepinex`: the plugin compiles against it (else the game folder's,
`-p:GameDir=`), the installers and every packaged campaign carry it. Release zip: `WORKS_DIR=<Windows folder with UnderRailWorks.dll and FNA.dll> tools/release.sh <version>` (WORKS_DIR builds the
CampaignRuntime mod into `files\works`) (bump
`Directory.Build.props`, the plugin's `[BepInPlugin]` and `src/Underrail.Campaign.Works/mod.json` version first; `release/README.txt` is the people's readme in it); builds map source paths to `/_/` (no local folders in
the binaries). Everything targets .NET Framework 4.8 x86
on purpose: the tools load the game's own code (a 32-bit .NET Framework program on XNA 4.0) and use it.

The campaign runtime (scripts, weapon-bound abilities, campaign icons and loot) is `src/Underrail.Campaign.Runtime`: shared
source compiled into the BepInEx plugin and into the UnderRailWorks mod `src/Underrail.Campaign.Works` (CampaignRuntime; not
in the solution, built with `-p:WorksDir=<folder with UnderRailWorks.dll and FNA.dll>`, AnyCPU: it runs in Works' 64-bit
game). Each loader implements `ICampaignHost` (log, campaign folders, the game's code).

## Rules

- Never hard-code obfuscated names (`c1a`, `bmz.y3`); they change every game build. Use serialization tags (`TypeForTag("Z")`),
  serialization keys (`obj.Get("E2:N")`), real names that survived (`Areas`, `Triggers`, `PossibleAnswers`), or unique signatures.
  The plugin's patch targets are found by signature and must match exactly one method; it logs each one. Add every new link to
  `GameBindings` (`ctool bindings`).
- Read and write data files only with the game's serializer (`GameRuntime.Read/Write`). Check new file kinds with `tools/roundtrip.ps1`.
  Dialogs must be written uncompressed, stores gzipped (the game's loaders read only those).
- Never modify the game's own files. Content goes to `<game>\Campaigns\<name>\data`, which the plugin overlays.
- ctool runs with the game folder as its current directory: pass absolute Windows paths (from WSL: `wslpath -w "$PWD/..."`;
  `wslpath -w` only returns an absolute path for paths that already exist).
- Content copied from the game gets new ids (`Ids.Collect` / `Ids.RemapFile`), then is re-read to verify no old id remains.
- After changing the builder or its format, update AGENT-GUIDE.md and examples/example-campaign.json together (`ctool build-test`).

## Offline tests (no game window; run after changes)

Each takes a scratch folder (created, wiped); `<Sample>` is `<game>\Campaigns\Sample`. All print `ok`/`FAIL` lines.

| Command | Covers |
|---|---|
| `ctool bindings` | every link into the game's code; first thing after a game update |
| `ctool doc-test <dir>` | map editor document: place, move, delete, save, save as new zone, locale; seeds each zone-check mistake |
| `ctool edit-test <dir>`, `ctool render <zone.uz> [<layer.uzl>] <out.png>` | entity API, renderer (look at the PNG) |
| `ctool asset-test <dir>` | campaign art: PNG → .xnb/.mu/.upeb, placed, rendered, studio previews (look at the PNGs) |
| `ctool npc-test <dir>` | character → edited → saved → built from its palette item → placed with a dialog; prototypes (Azif) and zone-only NPCs (Heidi); the body list and every game character's preview (Carnifex: body rb, sprites pl_rb) |
| `ctool gear-test <dir>` | NPC gear: worn, carried, random gear; equip, take off, remove; saved and read back |
| `ctool dialog-test <dir>` | 300 game dialogs read in words; one saves unchanged; a new dialog with each kind of logic |
| `ctool trigger-test <dir>` | a script trigger with a condition and each kind of job, saved and read back |
| `ctool quest-test <dir>` | quest file, the plugin's registration through the game's lookup, quest actions, zone check |
| `ctool give-test <dir>` | item catalog, items made from paths, give-item and experience actions, travel |
| `ctool item-test <dir>` | new items: a weapon like a game one, numbers, icon from a picture (look at `icons.png`), read back; every game icon; effects (every kind the game uses made and described; goggles with +Perception) and armor; abilities (the registry; a flamer granting the robots' flamethrower); icons; loot; heal and faction jobs; uses (the wreath's read; a radio running jobs; a stim buff and a bike key mount from a description; the riding buff the plugin would make); made as the game makes items; in a store, an NPC's hands, a give job; package check of a missing item/icon; the description's `items` and its refusals |
| `ctool store-test <dir>` | stores, merchants, start trading, package check of a missing store |
| `ctool object-test <dir>` | doors and containers (owner, lock with key, contents, random loot, opening job), guarded areas, patrols, hatches: cc22's read in words; new ones saved and read back; zone check; seeing through (view filters, things behind walls) |
| `ctool pack-test <dir> <Sample>` | packaging: required campaigns, each seeded mistake found, the zip (with Install.cmd, the scripts, BepInEx) |
| `tools/setup-test.ps1 <dir>.zip <Windows temp dir>` | the installers on fake game folders (after pack-test; 32/64-bit PowerShell both fine): BepInEx added or kept (either layout), BepInEx.cfg entrypoint set/backed up/added, the launcher made large-address-aware, shortcuts (Start menu redirected), -Remove, removing only what was added |
| `ctool build-test <dir> <examples\example-campaign.json> <Sample>` | the campaign builder: the example builds; broken descriptions are refused at the right spot |
| `ctool works-test <Works folder> <CampaignRuntime.dll>` | the CampaignRuntime mod (src/Underrail.Campaign.Works) on UnderRailWorks' real build, over the game's code without running it: its Load, the campaign scripts in the game's own script table, Buff / toggle / RemoveBuff / Mount / dismount on an NPC in a scratch zone. The Works folder: UnderRailWorks.dll and FNA.dll (Works' dist/UnderRailWorks), copied to a Windows folder (.NET Framework won't load from \\wsl.localhost) |

Helpers: `ctool check <campaign> [zone...] [--requires <folder>]` (zone check), `ctool cells <zone.uz> [<layer.uzl>] [--story] [--save <save>] [--tile x,y] [--from x,y|waypoint]` (free tiles as text;
the game's story layers, a save's own copy, one tile explained, paths), `ctool tree
<file> <rootTag> <tag>` (any object of a data file in depth, to copy the game's own use), `ctool aspects <layer.uzl> [name]`
(an entity's aspects), `ctool export-texture <xnb> <png>`, `ctool floor-map ...` (area prototype).

## In-game tests (only with the person's go-ahead: they start the game and drive the real mouse and keyboard)

- **The game autosaves on every zone change**: back up `%USERPROFILE%\Documents\My Games\Underrail\Saves\autosave` and
  `autosave (previous)` (copy + md5) first and restore both after, unless the person says the saves are for testing.
- **Fastest: the person plays the checks.** Build one lit test zone (`"like": "cc10"`) with every check, an exit to it from
  where their save stands (a `"base"` zone edit), and exact directions; they report back. Driving the game by screenshots
  takes hours.
- **New campaign zones are registered on the first save load**: after adding or renaming zones, restart the game ("Zone
  transition failed" / "Locale with id ... not found" otherwise).
- Test campaigns sort before the person's own (`Campaigns\AAQuestTest`), are packaged or built there, and are deleted after;
  `Campaigns\Sample` is never touched (compare an md5 list or file dates).
- Start `<game>\BepInEx.NET.Framework.Launcher.exe`; `BepInEx\LogOutput.log` lists `Patched ...` (17 at start-up; more for weapon-bound abilities on first use) and `Campaign scripts: ...` and every campaign file
  loaded. "Unable to create the graphics device" means the screen is locked or asleep; OutOfMemoryException on zone changes means the
  launcher lost its large-address-aware flag (the installers set it). Drive it with `tools/window.ps1
  BepInEx.NET.Framework.Launcher shot|click|move|key ...` (the process name: `title:Underrail` can match a terminal tab);
  batch clicks and wait for log lines (`Loading ...<zone>.uz`); the person may play along. Clicks on tiles: calibrate the
  view from two known tiles (tile center = origin + zoom·((x−y)·48, (x+y+1)·24)); clicks under the hotbar hit the UI; the
  mouse at a screen edge scrolls the view. The test character in the autosave is faction `neutral` (edited); real saves are
  `player`.
- A save keeps its own copy of every visited zone's NPCs and objects: test with zones it hasn't seen (new names). Characters
  out of the player's line of sight aren't drawn. The camera doesn't follow the player: zoom out (bottom-left button).
- Prepared runs: `ctool quest-ingame <Campaigns\AAQuestTest> <Sample> my_zone` (trigger quests: walk east, west, back east);
  `ctool npc-ingame <Campaigns\AAQuestTest> <Sample> my_zone 14 9 [room]` (Marta in a new room: dialog by variable, quests,
  items, experience, travel, trading from qt_store, "Hand me your things." proves her gear); `ctool ingame-test <dir> <Sample>
  my_zone` (campaign art pillars); `ctool build <Campaigns\Example> examples\example-campaign.json` (the example: walk in from
  ce_hideout's exit at 12,6, the east wall of the Sample's hideout).

## The editor windows

WPF; src/Underrail.Campaign.UI holds the theme (Theme.xaml: colors, templates, the ChromeWindow frame with the ? About button),
HelpWindow (pages in a tiny markup), LogicMaker, and the shared windows (Quests, Stores, Package). Icons are Segoe MDL2 glyphs;
`python3 tools/make_icon.py <out.ico> [editor|studio|npc]` draws the app icons. Don't open windows on the person's desktop unasked;
when testing them prefer `tools/uia.ps1 <process> invoke|set|list` (UI Automation: no mouse, keyboard or focus; it searches all the process's windows, `list` shows `#AutomationId`s) and launch the
installed copy (`%LOCALAPPDATA%\UnderrailCampaignEditor\`), not a `\\wsl.localhost` build (Windows asks for confirmation). `UnderrailCampaignEditor.exe <zone> --tile x,y`
opens a zone with what's on that tile selected (`list` then reads the inspector; `invoke` picks list items by their text). New
check boxes react to Checked/Unchecked, not Click: UI Automation's toggle raises no Click.

## Research tools

`tools/dump.py` prints any data file; it needs `tools/model.json` (`python3 tools/model.py <decompiled game source> tools/model.json`)
and `nrbf.py` (`NRBF_PATH`). A decompiled copy of the game's code (ILSpy or dnSpy, never committed) is how new file kinds and
patch targets were found; RESEARCH.md records the findings.
