UNDERRAIL CAMPAIGN EDITOR
=========================

Fan-made tools for making your own Underrail content: zones (maps), NPCs, dialogs, quests, merchants and art,
packaged as campaigns other players can install.

Needs: Windows, and Underrail 1.3.x from Steam or GOG.

Campaigns run with one of two loaders:
  - BepInEx (brought and set up by the installer): the default.
  - UnderRailWorks (github.com/Rhiyo/UnderRailWorks: the game on 64-bit .NET 10 with a mod framework), when it is
    installed in the game. Then campaigns are Works mods in the game's Mods folder, and no BepInEx is set up.


1. INSTALL
----------

Right-click install.ps1 > "Run with PowerShell".
(Double-clicking it only opens it in Notepad.)

It finds the game (Steam first, then GOG) and installs:

  In the game folder:
  - BepInEx, the mod loader that loads campaigns. Only if the game doesn't have it yet; an existing one is kept.
  - BepInEx\config\BepInEx.cfg, set to start underrail.exe. A different setting is backed up first.
  - The campaign loader: BepInEx\plugins\UnderrailCampaign
  - A Campaigns folder, with a small Sample campaign made from your game files.
  - A shortcut: "Launch UnderRail (with campaigns)"

  On your PC:
  - The tools, in %LOCALAPPDATA%\UnderrailCampaignEditor
  - Start menu entries for the three tools and for "Launch UnderRail (with campaigns)"

  The game's own files are never changed. The game started from Steam, GOG Galaxy or underrail.exe runs as before,
  without campaigns.

  With UnderRailWorks installed in the game, instead of the game-folder part above:
  - No BepInEx, campaign loader or shortcut: Works loads campaigns itself.
  - The campaigns folder is the game's Mods folder (the Sample campaign in Mods\Sample), and CampaignRuntime goes
    into Mods\CampaignRuntime: the Works mod that runs campaign items' scripts (buffs, mounts), weapon-bound abilities,
    campaign icons and loot. It needs an UnderRailWorks build with named scripts (December 2026 or later); an older
    Works says so on its Mods screen and doesn't load it.
  - Start the game as usual; the main menu's Mods screen lists the campaigns.

Game not found? Open PowerShell in this folder and run:
  powershell -ExecutionPolicy Bypass -File .\install.ps1 -GameDir "D:\Games\Underrail"
(the folder that holds underrail.exe)

Updating: unzip the new version and run its install.ps1. Your campaigns are kept.


2. MAKE CONTENT YOURSELF
------------------------

Open the tools from the Start menu. Each has help (press F1); the map editor's help starts with a tutorial.

  - Underrail Campaign Editor: the map editor. Make new zones or open any of the game's zones; paint floors, place
    objects, creatures and NPCs, draw exits between zones, add triggers. Also: Quests and Package.
  - Underrail NPC Studio: make NPCs from the game's characters. Change their name, stats, faction and gear, and
    write their dialogs (conditions, quests, items, experience, trading, travel). Stores: what merchants sell.
    Items: new weapons, armor and other things, each made like a game item, with your own icon and numbers.
  - Underrail Asset Studio: bring your own pictures (PNG) into the game as objects, floors, walls and animated effects.
    ART-GUIDE.md explains how to make them, including with an image AI.

Everything you save goes into <game>\Campaigns\<your campaign>.


3. MAKE CONTENT WITH AN AI ASSISTANT
------------------------------------

An AI coding assistant can build a whole campaign from a written description ("three connected zones, a merchant,
a quest to clear a rat den..."). It writes one description file and runs ctool, which builds and checks it.

  - Claude Code: start it in THIS folder, then describe the campaign you want. It uses the build-campaign skill
    (in .claude\skills) on its own; you can also ask for it by name.
  - Other AI assistants: start them in this folder and tell them to read AGENT-GUIDE.md first.

  Files the AI uses: AGENT-GUIDE.md (how to build), examples\example-campaign.json (a working example),
  ART-GUIDE.md (new pictures). ctool.exe is installed with the tools.


4. PLAY
-------

Start the game with "Launch UnderRail (with campaigns)" (Start menu or the game folder), then load a save.
Campaign zones are reached through the exits their makers placed in the world (the Sample campaign: an exit on
Core City's main square). After adding new zones, restart the game once.

The game autosaves on every zone change: keep a copy of your saves while trying new campaigns.


5. SHARE A CAMPAIGN
-------------------

In the editor, click Package (or run: ctool pack <campaign folder> <zip>). It checks the campaign and writes one zip.
Players unzip it and double-click Install.cmd inside: it sets up BepInEx and copies the campaign in, or, when the
game has UnderRailWorks, copies it into the Mods folder (with CampaignRuntime, when the campaign's items need it).
They need only the game, not these tools.


UNINSTALL
---------

In PowerShell, in this folder:
  powershell -ExecutionPolicy Bypass -File .\install.ps1 -Remove
This removes the tools and the campaign loader. Your campaigns and BepInEx stay. Add -RemoveBepInEx to also remove the
BepInEx files this installer added (never a BepInEx that was there before).


TROUBLE?
--------

  - <game>\BepInEx\LogOutput.log shows what the campaign loader did ("Patched ..." lines, each campaign file loaded).
  - With UnderRailWorks: its log in <game>\UnderRailWorks (CampaignRuntime's lines start "mods: CampaignRuntime:"),
    and the Mods screen shows each campaign's problems.
  - docs\Manual.md is the full manual. Source code, issues and new versions:
    https://github.com/klowd92/underrail-campaign-editor


Unofficial and fan-made; not affiliated with or endorsed by Stygian Software. Underrail and its content are
(c) Stygian Software. This package holds no game files. BepInEx is LGPL-2.1 (files\bepinex). The tools: MIT (LICENSE.txt).
