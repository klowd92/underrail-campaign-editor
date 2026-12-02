# Building a campaign from a description (for AI agents)

You turn a person's description ("ten connected zones, a merchant, a quest to clear a den...") into an Underrail campaign.
You never touch the game's files or the editor windows: you write **one JSON description**, run **`ctool build`**, look at
the result, fix, rebuild. The tools do the hard parts (walls joining, ids, locales, the formats the game reads).

Read this file, then `examples/example-campaign.json` (3 zones, a merchant with a quest, creatures, triggers): copy from it.
Art (new floors, walls, objects from pictures) has its own guide: `ART-GUIDE.md`.

## Commands

ctool is `%LOCALAPPDATA%\UnderrailCampaignEditor\ctool.exe` (installed by `install.ps1`: a release's, or the source's `tools\install.ps1`) or the build's
`src/Underrail.Campaign.Tool/bin/Release/net48/ctool.exe`. `ctool where` prints the game folder (Steam or GOG): run ctool **with
the game folder as the current directory** and give **Windows paths** (from WSL: `wslpath -w`).

```
ctool build <campaign folder> <campaign.json> [--requires <folder>]   build, then the package check (exit 0: no errors)
ctool palette [filter] [--kind floor|wall|object|door|container|creature] [--campaign <folder>]   names of things to place
ctool preview <palette path> <out.png>                look at one (then read the PNG)
ctool render <zone.uz> <zone_L1.uzl> <out.png>        look at a built zone (green exits, blue waypoints, red creatures, yellow triggers);
                                                      a campaign's zone shows with that campaign's own art (--campaign <folder> adds more)
ctool cells <zone.uz> [<zone_L1.uzl>]                 the zone as text, by the game's walking rules: free floor (.), things
                                                      walked over (,: rubble, rugs), floor nobody can walk on (x: pits,
                                                      ledges, the dark past a map's edge), walls (#), objects in the way (o),
                                                      doors (d). Options: --story (% = blocked once the game's story layers
                                                      are added), --save <save folder> (the zone as that save has it),
                                                      --tile x,y (each thing on the tile, where it comes from, why it blocks),
                                                      --from x,y|waypoint (- = can't be reached; the walk to each exit)
ctool characters [filter] [--zones]                   people and creatures to make NPCs from (level, faction, body); filters
                                                      match names too ("six"); --zones adds people placed only in a zone
ctool items [filter] [--campaign <folder>]            items: name, code, path (a campaign's own first)
ctool item <path|code|name>                           one item's numbers in words: what a new item "like" it starts with
ctool abilities [filter] [--all]                      abilities items grant (weapons' special attacks, uses); --all: all 321
ctool hit-effects                                     on-hit effect names (with weapons that have them), damage types, impact speeds
ctool effects [filter] [--all]                        what equipping an item does: effect kinds, their numbers, the game's
                                                      items' uses in the game's own words (ctool effects perception)
ctool stores [name]                                   stores, or one in words
ctool dialogs [name|filter]                           the game's dialogs, or one as a tree (to learn the style)
ctool zones [filter] [--light]                        zones (with waypoints when filtered): where to connect into the game;
                                                      --light: each zone's light (minimal, maximal, starting: red green blue)
ctool factions | ctool names                          factions; skills, attributes, genders, facings, comparisons, loot categories
ctool check <campaign folder> [--requires <folder>]   the zone check alone (also notes containers, usable objects and talking NPCs walls
                                                      hide); pass the campaigns it builds on, or exits into their zones show as errors
ctool pack <campaign folder> <out.zip> [--requires <folder>]   the zip for players (with BepInEx and Install.cmd: players run it;
                                                                 under UnderRailWorks Install.cmd puts it in Mods, with CampaignRuntime when needed)
ctool import <campaign folder> <manifest.json>        new art (ART-GUIDE.md)
```

Build into `<game>\Campaigns\<Name>` (the game loads every folder there) or into a scratch folder first. A build rewrites
everything the description names (a `base` zone starts again from the game's or the required campaign's copy); delete
the folder for a clean start, to drop what the description no longer names.

## Workflow

1. **Plan on paper** (write it into `"notes"` keys, which the builder ignores): the zones and how they connect (a sketch:
   `outpost --east--> tunnel --east--> den`), who lives where, the story variables (`ex_met`, `ex_den_found`), the quests and
   which step sets which variable.
2. **Look up names**: `ctool palette cave --kind floor`, `ctool characters guard`, `ctool items medkit`, `ctool zones cc`.
   Never guess a name: the build fails on unknown ones and says where.
3. **Write the description**, a zone or two at a time. Build after each step: `ctool build ...`.
4. **Fix every ERROR** (the message names the place: `zones[2].exits[0].rect: ...`) and every package Error. Read Warnings.
5. **Look**: `ctool render` each zone and read the PNG; walls closed where meant, doorways open, NPCs inside rooms, exits on
   the edge, waypoints on free floor next to the exits.
6. **Test in the game** (below), only with the person's go-ahead.
7. **Package**: `ctool pack`.

## The description

```json
{
  "campaign": "Example",                 // informational; the folder you build into names the campaign
  "requires": ["Sample"],                // campaigns this one builds on (their zones, locales): next to it or in <game>\Campaigns
  "notes": "anything",                   // allowed on every object; ignored
  "items": [ ... ],  "quests":  [ ... ],  "stores": [ ... ],  "npcs": [ ... ],  "dialogs": [ ... ],  "zones": [ ... ]
}
```
JSON has no comments: the `//` above are explanations only. Backslashes in strings are doubled: `"floor\\cavelux"`.

### zones

A new zone:
```json
{ "name": "ex_tunnel",          // file name: letters, digits, _ -; unique (prefix your campaign: ex_)
  "title": "Rathound Tunnel",   // shown on the map
  "like": "cc7",                // a game zone to copy light, music and ambience from (cc7: dim caves)
  "level": 5,                   // the locale's level
  "width": 30, "height": 12,    // tiles, 3 to 200
  "floor": "floor\\cavelux",    // fills every tile
  "light": { "min": [0, 0, 0], "max": [255, 255, 255], "start": [232, 226, 210] },  // optional: replaces the light "like" copied
  "paint":   [ { "floor": "floor\\concretefloor", "rect": [x, y, w, h], "mix": true },  // mix: each tile a random variant
               { "floor": "my_area_floor", "at": [x, y] } ],                          // an area floor, whole, from its top-left tile
  "walls":   [ { "wall": "walls\\cavelux", "rect": [x, y, w, h], "gaps": [[x, y], ...], "fill": false },
               { "wall": "walls\\cavelux", "line": [[x1, y1], [x2, y2]] } ],          // straight lines only
  "objects": [ { "item": "objects\\containers\\metalcrate-h", "at": [x, y], "facing": "South" },
               { "item": "my_umbrella", "at": [x, y], "frame": [2, 0] } ],             // frame: one of a picture's frames [column, row]
  "creatures": [ { "creature": "creatures\\rathound", "at": [x, y] } ],              // the game's own creature items
  "npcs":    [ { "npc": "marta", "at": [x, y], "facing": "East" } ],                // your NPCs (below)
             // NPCs and creatures may patrol between waypoints of this zone, in order, then from the first again:
             // { "npc": "guard", "at": [x, y], "patrol": { "route": ["wp_a", "wp_b"], "wait": 10, "face": true } }
  "waypoints": [ { "name": "from_outpost", "at": [x, y], "facing": "East" } ],      // where players arrive
  "exits":   [ { "name": "to_den", "rect": [29, 5, 1, 2], "to": "ex_den", "arrive": "from_tunnel" } ],
  "hatches": [ { "at": [x, y], "to": "ex_den", "arrive": "from_tunnel", "open": false, "lock": {...}, "owner": {...} } ],  // "Go Down"
  "triggers": [ { "name": "den_found", "rect": [x, y, w, h], "once": true, "playerOnly": true,
                  "if": <condition or list>, "any": false, "onEnter": <job or list>, "onLeave": <job or list> } ],
  "guarded": [ { "name": "storeroom", "rect": [x, y, w, h], "guards": ["coreCity"],     // factions who watch it
                 "intruders": ["player"], "once": false, "range": 0 } ] }              // defaults shown; range 0: any distance
```
- Coordinates: x grows to the lower right on screen, y to the lower left; [0, 0] is the top corner. Tiles from 0 to width-1.
- **Light**: the game lights each tile with `start` plus the light sources over it, each channel kept between `min` and
  `max`, and multiplies the pictures by it. The game's zones start at 60 to 200 (cc10: 100 100 100; the brightest, the
  Utility Tower: 150 197 191; `ctool zones --light`). Without `light`, a new zone takes the light of `like`.
- **Floors**: `floor` fills the zone with a floor's first variant; `paint` with `"mix": true` gives each tile one of its
  variants. An area floor (ART-GUIDE.md: a picture over many tiles, `convert: area` or `block`) is painted whole with
  `"at"`: its top-left tile; its empty tiles are left alone. Several area floors can cover one zone (a 42 x 40 beach from
  two 21 x 40 land pictures and a sea picture that blocks walking).
- A rect outline of walls makes a room; `gaps` are doorways; `fill: true` a solid block. Walls join by themselves.
- Large objects take more tiles than their picture suggests, and many come in X and Y versions with different footprints
  (`objects\\vehicles\\freightcar` is 3 by 9 tiles along y, `freightcary` 9 by 3 along x; a footprint can run through a wall).
  After placing them, `ctool cells` the zone and trace each route; a scratch zone with just the object answers it quickly.
  Some `effects\\...` objects block their tile too.
- Without `waypoints` a new zone has one, `Start`, in its middle. With them, list every arrival point yourself.
- **Patrols**: `wait` is seconds at each waypoint (default 10), `face` turns to the waypoint's facing meanwhile. People made
  from the game's humans patrol (their behaviour is humanSoldier, as 360 of the game's 540 patrolling NPCs); many animals
  don't (the build notes it). Put patrol waypoints on free floor, away from exits.
- **Connecting zones**: an exit is a rect on the edge (usually 1 tile deep, 2 to 3 wide) in a gap of the outer wall; it
  leads to a zone and a waypoint there (`arrive`). Put that waypoint 1 tile inside the other zone's matching exit, so walking
  back is natural. Every exit needs a way back.
- **Editing an existing zone** (the game's, or a required campaign's): `{ "base": "ce_hideout", "exits": [...], "npcs": [...] }`
  with the same lists (no size, floor). It is copied into your campaign. Use it for the way in from the game world.
  - The game loads each zone from the first campaign folder **by name** that has it: a copy of another campaign's zone
    is ignored when that campaign sorts first (Sample before StaticInTheDeep). Edit game zones, not another campaign's.
  - A save keeps its own copy of a visited zone's layer: exits and waypoints added to a game zone work in every save,
    but objects, NPCs, hatches and ladders appear only in saves that haven't been there. Make the way in an exit.
  - An exit needs walkable tiles. Many game zones have no free walkable edge (pits, the dark past the edge, other
    exits): `ctool cells` shows walkable floor as `.` and the zone check warns "covers only tiles nobody can walk on".
    A tunnel or corridor that runs off the map is the natural place. Then check with `ctool cells <zone> <layer> --from
    <waypoint>` that players can walk from the zone's existing exits to yours: a walkable strip can still be cut off
    (cc_FLCave's north tunnel is closed by a machine). The zone check warns "No path leads to exit ..." from arrival waypoints.
  - **Story layers.** Many game zones (294 files) have more layers besides `_L1`: `<zone>_l2.uzl`, `_l3`, ... that the
    game's scripts add to the zone's layer 1 when the story gets there (rubble, barricades, bodies, guards). A save that got
    there keeps them in its own copy of the zone, whatever your campaign's `_L1` says. cc_FLCave's `cc_flcave_l2` fills the
    north tunnel mouth (x 2-5, rows 0-8) with rocks and puts one on 3,9. Keep exits and arrival waypoints off tiles a story
    layer blocks: `ctool cells ... --story` shows them as `%`, and the zone check warns "In saves the story has taken past
    the point where the game adds ...". To see what a person's save really has: `--save <save folder>`.
- **Hatches** in the floor: "Go Down" takes the player to `arrive` in zone `to` (without `to`: a waypoint of this zone, a
  shaft). For a cellar, make it a small zone of its own: a sealed room inside the same zone leaves unreachable floor
  around it in view. Closed hatches are opened first; `lock` and `owner` as for doors. Walkable. Put them on open floor 3+
  tiles from walls on their south and east sides (higher x or y): a wall 1 or 2 tiles in front hides a flat hatch in the
  game's view (the zone check warns).
- **Ways between zones** (as the game does it): exits (walk onto them); hatches; a dialog answer with `travel` (a ferryman, an
  elevator operator, a terminal you talk to: Core City's docks work this way); a trigger job `travel` (a collapsing floor, a
  scripted ride, a hidden passage). The way into the campaign from the game world is one of these added to an existing zone
  (`"base": "ce_hideout"`). Elevators as objects and the train system: not yet.
- **Doors and containers** (`ctool palette --kind door`, `--kind container`; not everything under `objects\\containers` is
  one, some crates are scenery) take more keys in `objects`:
  ```json
  { "item": "objects\\containers\\footlocker-g-s", "at": [x, y],
    "owner": { "protectors": ["coreCity"], "owners": [], "protectorNpcs": [], "ownerNpcs": [], "react": "seen" },
    "lock": { "skill": 60, "electronic": false, "pickable": true, "locked": true,
              "key": "item", "keyUsedUp": false, "relock": false, "onUnlock": <job or list> },
    "contents": [ { "item": "Health Hypo", "count": 2 } ],                  // containers only
    "loot": [ { "category": "MedicalDrugs", "count": 2, "levels": [1, 15], "chance": 100 } ],   // rolled when first opened
    "onOpen": <job or list>, "onClose": <job or list> }
  ```
  `owner`: protectors are the factions (or character ids) of NPCs who stand nearby; never the player's own faction `player`
  (the player would count as an owner). Owners and protectors may use it; the game shows it to anyone else with a red
  cursor, as theft. `react`, when someone else uses it: `seen` (protectors in the area who see it turn hostile; the game's
  usual), `zone` (every protector in the zone), `faction` (the whole faction), `none`. `lock`: `skill` is the Lockpicking
  (or Hacking, when `electronic`) needed, 0 to about 150; `key` an item (give it to the player somewhere), `pickable: false`
  for key only. `loot`: random items the game rolls the first time it is opened (different each playthrough), of a category
(`ctool names` lists them: Medical, MedicalDrugs, Firearms, Ammo, Food, Component_Electronic, Trash...) and item levels
`[from, to]` (cc22's desks: MedicalDrugs, 1 to 15, 2 items). None of the palette's doors and containers has an owner, a
lock or random loot of its own.
- **Clickable objects** (`use` on any plain object, not doors, containers or NPCs): clicking runs jobs, as cc22's "Climb
  up" crates and its side door to the manor do:
  ```json
  { "item": "objects\\utilities\\ironladder", "at": [7, 1],
    "use": { "name": "Climb up", "cursor": "travel", "sides": ["South"], "do": { "travel": "ex_outpost", "waypoint": "Start" } } }
  ```
  `name` is the text shown on hover; `cursor` `use` (a hand, default), `travel` (the zone-change cursor) or `look`; `sides`
  where the player stands to use it (default all four); `do` one trigger job or a list (travel, startDialog, giveItem, set,
  quests). A ladder, a pipe or crates to climb, a door that is really a way to another zone, a lever, a terminal.
- **Guarded areas** (`guarded`): when an intruder (the player) is inside, every NPC of a guard faction who sees them turns
  hostile, as the game's restricted rooms do (Core City's GuardedBurglar). Pair them with owned doors and containers.
- Triggers: `once: true` runs one time; a trigger that runs once switches off after its jobs on entering, so its `onLeave`
  jobs never run: use `once: false` for leave jobs.

### npcs (people and creatures)

```json
{ "id": "marta",                              // file id; zones place it with "npc": "marta"
  "from": "generichumans\\junkyardcommoner",  // a game character (ctool characters): body, stats, gear to start from;
                                              // also "prototypes\\characters\\azif" (unique NPCs) or "zones\\cc10\\heidi"
  "name": "Marta", "characterId": "ex_marta", // characterId defaults to <campaign>_<id>
  "level": 6, "gender": "Female", "faction": "neutral",   // ctool factions; a hostile faction (rathoundPack...) attacks
  "body": "punk1", "portrait": "...",         // optional: another look: a body name ctool characters shows (checked)
  "attributes": { "Strength": 6, "Intelligence": 8 },  "skills": { "Persuasion": 40, "Guns": 60 },   // ctool names
  "dialog": "example\\marta",                 // what it says when clicked; none: it doesn't talk
  "store": "ex_marta",                        // makes it a merchant (then a dialog answer with "trade")
  "gear": { "randomGear": false,              // false: drop the random gear the game would roll (most NPCs are dressed by it)
            "wear":  [ { "item": "weapons\\glock17" } ],          // equipped into the slot it fits
            "carry": [ { "item": "Health Hypo", "count": 2 } ] } }  // lootable, stealable
```
- **Monsters**: either place the game's creature items (`creatures` in a zone: `creatures\\rathound`, ready to fight), or
  make your own from a creature character (`"from": "rathoundalpha"`, raise `level` and `attributes`, keep its faction,
  no dialog) and place it under `npcs`. Their abilities come from the creature you start from (feats can't be set yet).
- Placed NPCs keep what they had when the zone was built: rebuild the zone after changing an NPC (the builder does both).
- **Pick friendly templates for friendly NPCs.** An NPC keeps the abilities and behaviour of the character it is made
  `from`: one made from a stealthy fighter (`generichumans\\lurkerassassin`, Lurkers) stays unseen until the player is
  right next to it (seen in the game with an NPC made from `lurkerassassin`). Use townsfolk, named prototypes (`prototypes\\characters\\ch_beck`) or merchants, and
  add `"skills": { "Stealth": 0 }` to be sure. A creature made `from` a rathound with a `dialog` and `"faction": "neutral"`
  talks fine (seen in the game).

### dialogs

```json
{ "name": "example\\marta",   // path below data\Dialogs; NPCs name it in "dialog"
  "npc": "marta",              // whose dialog (your NPC's id)
  "start": [ <npc line>, ... ] }   // the FIRST line whose "if" holds is said: put conditional greetings first, a plain one last
```
An NPC line: `{ "id": "menu", "say": "text", "if": ..., "any": false, "do": ..., "answers": [ <answer>, ... ], "then": <npc line>, "goto": "menu" }`
An answer: `{ "say": "text", "if": ..., "do": ..., "then": <npc line or list>, "goto": "an npc line id" }`
- An answer with nothing after it ends the conversation (the game adds "End Dialog." after a line without answers).
- `goto` links back to a line with that `id` (a menu the player returns to). `then` writes the next line in place.
- `::text::` is narration. Write skill checks into the text yourself: `[Persuasion 30] ...` plus `"if": {"skill": ...}`.
- Line breaks: write `\n` (`\n\n` for a new paragraph); the builder stores them as the game does, `\r\n`. (Text with a bare `\n`
  was laid out wrong in the game, lines starting halfway across the window; the likely cause.)
- Write like people talk. Read the game's own dialogs first (`ctool dialogs characters\\rc_dude`): short lines, one joke at
  a time, narration only for what the player can see, each character with their own words. Avoid the tics of generated
  text: three-beat lists ("X. Y. Z."), "And yet.", "It's not X, it's Y", explaining the joke, every line ending on a punchline.
- Look at a game dialog for style: `ctool dialogs characters\\cc_heidi`.
- `npc` may be left out: a dialog nobody speaks, started by a clickable object (`"use": {"do": {"startDialog": ...}}`) or a
  trigger (`startDialog` without `with`). Use it for terminals, narrated scenes, and obstacles with skill checks (a vent,
  a stuck handcar). Such a dialog shows a speaker name: the object's `name`, or the zone's `title` for a trigger;
  `"speaker": "..."` next to `startDialog` sets another. (Without a name the game crashed when a trigger ran it; the
  builder always sets one, and the zone check flags triggers that lack it.) Verified in the game from objects (handcar).
- An answer takes `"any": true` next to a list `if`, like a line (one item of several: any crowbar).

### conditions (`if`)

One object or a list (all must hold; `"any": true` next to `if`: one is enough).
```
{ "var": "ex_met", "is": true }               a yes/no variable (unset counts as no)
{ "var": "ex_count", "op": ">=", "value": 2 } a number variable: = != > < >= <=  (unset counts as 0)
{ "skill": "Persuasion", "min": 30 }          the player's skill
{ "attribute": "Strength", "min": 6 }         the player's attribute
{ "hasItem": "Health Hypo", "count": 1 }      the player carries it
{ "gender": "Female" }
```
Variables are the game's: shared by every dialog and trigger, saved with the game. Name them with your prefix (`ex_`).

### dialog actions (`do`) and trigger jobs (`onEnter`, `onLeave`)

```
{ "set": "ex_met", "to": true }         yes/no or a number                    dialogs, triggers
{ "add": "ex_count", "value": 1 }       add to a number                        dialogs
{ "startQuest": "ex_rathounds" } / { "completeQuest": ... } / { "failQuest": ... }   dialogs, triggers
{ "giveItem": "SGS Credits", "count": 150 }                                    dialogs, triggers
{ "takeItem": "Health Hypo", "count": 1 }                                      dialogs
{ "giveXp": 250 }                       classic experience only                dialogs
{ "trade": true }                       open the NPC's store (it must be a merchant)   dialogs
{ "startDialog": "example\\guard", "with": "guard" }   a placed NPC of this zone starts talking   triggers
{ "travel": "ex_den", "waypoint": "from_tunnel" }  dialogs: takes the player; triggers: takes whoever entered
{ "heal": 50 }                          heals whoever entered (or used the item)        triggers, item uses
{ "setFaction": "hostile_faction", "of": "guard" }  a placed NPC of this zone joins a faction (ctool factions): a
                                        hostile one makes it fight; without "of": whoever entered   triggers
```
To turn an NPC hostile from a dialog: the dialog sets a variable, and a trigger with `"if"` on it runs `setFaction`. (Untried in the game.)

### items (new items)

```json
{ "id": "ex_bat",                                 // letters, digits, _ -; the file is Custom\\<campaign>\\ex_bat
  "like": "weapons\\steelcrowbar",                 // a game item (path, code or name) or an earlier campaign item: the copy keeps
                                                  // its kind, animations, sounds, slot, and every number not given here
  "name": "Baseball Bat", "description": "Ash wood, taped grip.",
  "icon": "art\\bat.png",                          // a picture next to the description (fitted into 33x33), a named icon of the
                                                  // game's ("Helmet.Goggles.M:Nightvision"), or another item
                                                  // (its icon: "weapons\\rollingpin"); none: the icon of the item it's like
  "level": 4, "value": 120, "weight": 2.5, "stack": 1,
  // weapons only (the item it's like must be one):
  "damage": [18, 32],                             // mechanical; or [ { "min": 12, "max": 20, "type": "Heat" }, ... ]
  "actionPoints": 18, "critChance": 0.07, "critDamage": 0.6, "strength": 5, "precision": 0.05,
  "range": 6, "optimalRange": 4, "burstShots": 5, "burstPrecision": -0.1, "magazine": 30, "energyPerShot": 0, "impactSpeed": "Low",
  "onHit": [ { "effect": "daze", "chance": 0.15, "power": 1 } ],     // replaces the copied list; [] removes it
  "specialAttack": "incendiaryBlob", "spreadAngle": 50,   // firing behaviour (ctool hit-effects lists them; null: none) and cone
  // armor only (vests, helmets, goggles, boots, belts): "strength" is then the strength to wear it
  "resistances": [ { "type": "Mechanical", "threshold": 8, "percent": 0.2 } ],   // replaces the copied list
  "armorPenalty": 0.15,
  // anything worn or held: what equipping it does, added to the copied effects ("keepEffects": false drops those first)
  "effects": [ { "effect": "MBAFE", "baseAbilityName": "Perception", "value": 2 },
               { "effect": "MSFE1", "skillName": "Guns", "value": 10 },
               { "effect": "MMSE", "amount": -0.05 } ],
  "abilities": [ "ThreadBotFlamethrowerAttack" ] }   // usable while equipped; "keepAbilities": false drops the copied ones
```
Using an item (`"use"`): what happens when the player uses it from the inventory. One of:
```json
"use": { "title": "Calling", "description": "Call the outpost.", "ap": 5, "seconds": 2, "consumed": false,
         "do": [ { "set": "ex_called", "to": true }, { "giveItem": "SGS Credits", "count": 10 } ] }      // the game's jobs, in order
"use": { "title": "Injecting", "ap": 10, "consumed": true,
         "buff": { "code": "swift", "name": "Swift", "minutes": 10, "toggle": false,                      // 0 minutes: until removed
                   "effects": [ { "effect": "MMSE", "amount": 0.3 } ] } }                                  // a status effect
"use": { "removeBuff": "swift" }
"use": { "title": "Riding", "mount": { "code": "bike", "name": "Riding the Junk Bike", "look": "v_xpbl_aegispatroller_ags",
         "icon": "Sprint", "fuel": "ex_fuel", "minutesPerFuel": 30,
         "effects": [ { "effect": "MMSE", "amount": 0.6 }, { "effect": "MSFE1", "skillName": "Stealth", "value": -50 } ] } }
```
`do` takes the trigger jobs (set, startQuest, giveItem, travel, startDialog without "with", heal...). `buff`, `removeBuff` and `mount` are
the campaign plugin's (players get it with the campaign): a buff is a status effect with the given effects; using the item
again renews it (`"toggle": true`: switches it off). A mount changes the rider's look to a game body (`look`: the NPC
studio's Look list; `power_suit` the Dreadnought, `v_xpbl_aegispatroller_ags` a jet ski rider), applies the effects while
riding, uses up one `fuel` item per `minutesPerFuel` and gets off when the fuel runs out; using the key again gets off.
A borrowed body has sprites only for some weapons (the jet ski rider: pistols, SMGs, assault rifles, shotguns, crossbows,
knives, clubs, swords, spears; not heavy weapons, sniper rifles, sledgehammers): mounting with another weapon in hand is
refused ("Put that weapon away to ride"); switching to one while riding draws the rider as nothing until switched back.
`icon`: one of the game's named status icons (`Sprint`, `Status.DreadnoughtPiloting`) or an item (its icon); none: the item's.
None of it has been tried in the game yet: say so.

Abilities: `ctool abilities` lists those the game's equipment grants (Chainsaw, cleave, Sweep, Boom!...); `--all` adds the
creatures' (ThreadBotFlamethrowerAttack: a flame cone). A creature ability on a campaign **weapon** acts as a weapon attack
(the campaign plugin): usable only while that weapon is in the active hand, with the weapon's AP cost and range, and for the
flamethrower its damage (the first damage range). It is listed under "Gear", as the game's own item abilities. A flamethrower:
`{ "id": "flamer", "like": "weapons\\xphw\\m60", "name": "Flamer", "damage": [ { "min": 25, "max": 40, "type": "Heat" } ],
"actionPoints": 15, "range": 5, "abilities": [ "ThreadBotFlamethrowerAttack" ], "ownAttacks": false }` plus its icon (below).
`"ownAttacks": false` turns off the weapon's own attacks (the M60's Attack, Burst, Aimed Shot, which fire bullets) while it is
in the active hand: only its abilities fire it. The flame leaves from the character's hands (the robots' attack), not a barrel.

Random loot: `"loot": [ { "category": "Tech", "weight": 3, "levels": [1, 30] } ]` adds the item to the game's random loot of that
category (`ctool names` lists them: Tech, Firearms, MedicalDrugs, Food...) for loot of those levels; weights are relative to
the category's other items (the game's mostly 1 to 10). Untried in the game. New crafting recipes: not possible (the game's
blueprints are code).

Named icons (top level, before items): `"icons": [ { "name": "ThreadBotFlamethrowerAttack", "picture": "flame.png" } ]`. An
ability's icon is the named icon of its technical name (the robots' flamethrower has none in the game); status icons and items'
`icon` may name them too.
Effects: `ctool effects <word>` finds a kind by what it does (`ctool effects perception`, `night`, `movement`) and prints
its numbers' names and the game's uses: `MBAFE` attribute (+/-), `MSFE1` skill, `DE1` night vision, `MMSE` movement speed
(a fraction), `MMPE` movement points, `MAPE` action points, `MHF` health, `MDTM` damage taken by type, `I01` immunity,
`MQSNE` utility slots, `MCC` carry capacity, ... (85 kinds). `"value"` names a kind's `V`. Skill and attribute names are
the game's (`ctool names`). The build log prints each effect in the game's words ("Perception increased by 2"): read it.
Then name it anywhere items go, by its id (`"item": "ex_bat"`), name or path. Chances are 0 to 1 (0.07 = 7%); `critDamage`
0.6 shows as +60%. The item's level sets the weapon skill it asks for. `ctool item <like>` prints the numbers you start
from; pick a `like` of the same kind (a bat like a crowbar: club animations; a flamer like a machine gun). Damage types,
impact speeds and on-hit effect names: `ctool hit-effects`. Items have codes `<campaign>_<id>` (what `hasItem` matches).

### quests

```json
{ "name": "ex_rathounds", "group": "The Outpost", "journal": "What to do and where, in one or two sentences.",
  "classicXp": 800, "oddityXp": 2 }
```
Start, complete and fail them with actions. A quest has no steps: track progress with variables, and say what changed in
dialogs. The journal heading (`group`) is usually the place.
Names: prefix them with your campaign (`ex_`), and never reuse a game quest's name (`ctool` and the package check list
the game's) or one of a campaign you require. In the description name quests plainly (`"startQuest": "ex_rathounds"`):
`ctool build` writes them into dialogs, triggers and items as the game knows them, `<campaign id lower-cased>.<name>`
(`example.ex_rathounds`), which both loaders register. Don't rename the campaign folder (or mod.json's `id`) after
building: the names would no longer match (rebuild).

### stores

```json
{ "name": "ex_marta", "from": "cc_heidi",       // a game store: its money (Stygian Coins...) and what it buys
  "restockMinutes": 1440,                         // game minutes (a day: 1440); none: what is sold stays sold
  "shipments": [ { "name": "Stock", "items": [ { "item": "Health Hypo", "count": 6 } ] },
                 { "name": "Later", "when": { "var": "ex_den_found", "is": true }, "replacesOld": false, "items": [ ... ] } ] }
```
`ctool stores` lists the game's (cc_heidi: medicine; quartermasters: weapons); `ctool stores cc_heidi` shows one.

Items everywhere accept a path (`weapons\\glock17`), a code (`med.healthHypo`) or an exact name (`Health Hypo`); when a
name is ambiguous the build says so and lists paths.

## Patterns

Ways to build things the building blocks don't do directly (learned building StaticInTheDeep; none of them
verified in the game yet):
- **A clickable object with conditions** (`use` jobs have no `if`): `use` starts a dialog with no speaker; its answers carry
  the `if` (skill, item) and the jobs (`travel`, `set`). Terminals, levers that need a key, a vent you squeeze through.
- **Arrival that depends on the story**: two triggers on the same rect with opposite `if`s, each a `travel` to a different
  waypoint (stairs that drop the player into a turret gallery, or into a side passage once the turrets are off). Keep
  the arrival waypoints outside every trigger rect.
- **"Is this NPC dead?"**: there is no such condition. Give the NPC a worn unique item (the game doesn't let worn items be pickpocketed)
  and test `hasItem` where it matters; the player gets it only from the body.
- **Making an NPC fight**: a trigger's `setFaction` (with `of`) puts the NPC in a hostile faction (untried in the game);
  or put a `guarded` area with the NPC's faction where the player must not go (a console), so stepping in starts the fight.
- **Progress in the journal**: quests have no steps. To show progress, start and complete small quests for each step,
  or say it in dialogs.
- **Endings**: one number variable (`ex_end`: 0 open, 1, 2, 3...) that every later dialog reads. Make sure no ending
  needs two separate actions where a player might stop after the first (killing someone and then pulling a lever).

## Numbers that work

- Zones: a room 6x6 to 12x10; a building 15x15 to 30x25; a cave or street 30x12 to 60x40 (the game's go up to ~100).
  The example's outpost is 22x18, its tunnel 30x12, its den 16x16.
- Doorways 2 tiles wide; corridors 3 to 5 wide; leave 1 free tile around NPCs and next to waypoints.
- NPC levels: townsfolk 1 to 8; guards 8 to 16; bosses up to 30. Creatures: rathound 1, alpha 5, ancient 20 (ctool characters).
- Quest experience (classic): 50 to 150 errands, 500 to 1500 ordinary, 3000 to 10000 big (the game grows it 1% per
  Intelligence point above 4). Oddity: 0 to 1, 1 to 3, 5 to 10.
- Rewards: SGS Credits 50 to 500 early; 1 to 3 Health Hypos; restock 1440 to 4320 minutes.
- Money: `SGS Credits`, `Stygian Coin` (Core City), `United Stations Dollar`, `Zlatortiya`; there are no "charons". A
  store takes the currency of the game store it is made `from` (`ctool stores <name>` shows it: cc_heidi, cc_moe, cc_dirtytom take Stygian Coin).

## Limits (say so to the person; don't promise these)

- Logic is the game's building blocks above; no new kinds of behaviour, no new scripts. In particular: no condition on
  an NPC being alive, on what the player wears, or on an item being absent (`hasItem` only tests presence); no
  dialog action that turns an NPC hostile (use a trigger's `setFaction`); no moving, adding or removing NPCs and objects during play (someone who "leaves" or
  "comes back" in the story stays where they were placed: say it in dialogs); no timers; triggers and objects deal no
  damage (hazards such as gas are scenery and text).
- New looks for NPCs and creatures: not yet (pick a game body). New floors, walls and objects: yes (ART-GUIDE.md).
- Feats (special abilities) of NPCs: kept from the character you start from; not editable yet. Patrols and schedules: no.
- New items: made "like" a game item, with new names, icons, numbers, armor and effects from the game's 85 kinds (`items`).
  Abilities from the game's 321 (a flamer can grant the robots' flame cone: untried in the game). Uses: game jobs, buffs,
  vehicles (a borrowed look; untried in the game). Not yet: effects and
  abilities the game doesn't have, new animations, new ammo types (new ammo items of existing types are fine), vehicles, crafting
  recipes for new items; random loot and the game's own stores never roll them.
  Objects are scenery (no new interactive objects).
- Starting a new game inside the campaign: no; the player walks or is taken in from the game world.

## Testing in the game

Only with the person's go-ahead: it starts the game and drives the real mouse and keyboard.
1. Install the campaign: build into `<game>\Campaigns\<Name>` (or unzip the package anywhere and run its `Install.cmd`).
   With UnderRailWorks in the game (`ctool where` says so): `<game>\Mods\<Name>`, start the game as usual (no BepInEx
   launcher), and read Works' log in `<game>\UnderRailWorks` instead of BepInEx's (CampaignRuntime's lines start
   `mods: CampaignRuntime:`; it must be in `Mods\CampaignRuntime` when the campaign's items use buffs or mounts).
2. **Back up** `Documents\My Games\Underrail\Saves\autosave` and `autosave (previous)`: the game autosaves on every zone change.
3. Start `<game>\BepInEx.NET.Framework.Launcher.exe`. The screen must be awake ("Unable to create the graphics device" in
   `BepInEx\LogOutput.log` means it isn't). The log lists `Patched ...` (11 lines) and `Loading ...` for your files.
4. Play through: walk the exits, talk to each NPC, take each answer, trade, fight; open Notes (N) for quests.
   `tools/window.ps1 BepInEx.NET.Framework.Launcher shot <png>` / `click <x> <y>` capture and click; batch clicks, wait for
   the log (`Loading ...<zone>.uz`) before the next step.
5. Restore both autosaves; remove test-only campaigns.
NPCs and objects of a zone the save has already visited come from the save: test with zones it hasn't seen (or rename them).

## When something is off

- `ERROR in the description: <where>: <what>`: fix that spot; names come from the lookup commands.
- Package `Error`s (exit code 2): broken links between things (an exit to a missing waypoint, a quest nobody defined...).
- A wall where a doorway should be: check `gaps` against the wall's rect edge. Something invisible in a render: creatures and
  some objects choose their look in the game (red marker); light sources have no picture.
- An NPC that doesn't talk: its `dialog` must name a dialog you defined (or a game dialog), spelled the same.
- An NPC that only shows up when the player is next to it: it came from a stealthy character (see npcs).
- A new zone that is black except around the player: its tiles were saved without their light. The editor now stores
  each tile's light when it saves a zone (as the game's zones are saved); rebuild zones built before 2026-11-19.
- Something flat (a carpet, towels) drawn over a character at its far end: make it a floor object (`"floor": true` in
  the art manifest, ART-GUIDE.md), as the game's own large rugs are.
