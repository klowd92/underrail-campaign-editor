# Research: how Underrail's content is built

Findings for the campaign editor, from a decompiled copy of the game's code (ILSpy or dnSpy; obfuscated names of build 1.3.1.2)
and the game's data files. Obfuscated class names change every build; tags (`[eiz("TAG")]`) and serialization keys don't.
The [save editor](https://github.com/klowd92/underrail-save-editor)'s `RESEARCH.md` and `DESIGN.md` cover how to host the game's code; read them first.

## Tools

| Tool | Use |
|---|---|
| `tools/model.py` | Builds `tools/model.json` from the decompiled source: tag → class, base types, and per field its key and legacy names. |
| `tools/dump.py <file> [root\|TAG idx\|--hist] [depth]` | Prints any data file as an object tree, tags annotated with class names. |
| `tools/roundtrip.ps1` | Loads files with the game's serializer and writes `<file>.rt`. Diff with the save editor's `tools/savediff.py`. |

**Legacy names decode the model.** Deserializers keep branches for old formats that used the original field names, e.g. the zone
reads `Z:CP` or else `"Zone+_CustomProperties"`. 446 classes have them. `model.json` records them as `legacy`.

## The game had its own editor

The data classes reference WinForms editor forms from assemblies that are not shipped:
`TimelapseVertigo.Playfield.Design.Forms.ContainerAspectEditorForm`, `Ouroboros.Playfield.Design.Forms.CustomDataAspectEditorForm`, ...
The maps are not from Tiled or any other public tool. Their format is the game's own object model serialized with BinaryFormatter.
The editor's palette survives as data: `meta/playfield/blueprints/**/*.upeb` (2,981 entries: name, category such as
`Natural.Caves`, model) and `meta/playfield/prototypes/**/*.ue` (731 ready-made entities: NPCs, doors, containers, devices).

Engine namespaces kept their real names: `Ouroboros.*` (engine: aspects, playfield, data) and `TimelapseVertigo.*` (game rules).

## File formats

All are a 16-byte GUID, 8 bytes, then an MS-NRBF stream, gzipped when bytes 24..25 are `1f 8b`.

| File | Where | Root tag | Contents |
|---|---|---|---|
| `.uz` zone | `data/maps/{locale,events,transports}/static` (1,127) | `Z` | Static geometry: areas, tile grid, floors, walls, static objects. |
| `_L<n>.uzl` zone layer | next to the zone (1,380) | `ZL` | Interactive content: NPCs, doors, containers, lights, triggers. |
| `.uzdm`, `.ap` | next to the zone, optional | | Loaded with the zone if present (not investigated yet). |
| `.world` / `globalmap.uz` | `data/maps/world` | | World map (not investigated yet). |
| `.ue` prototype | `data/meta/playfield/prototypes` (731) | `LE2` | A complete entity, e.g. an NPC. Not gzipped. |
| `.upeb` blueprint | `data/meta/playfield/blueprints` (2,981) | `EB` | Editor palette entry: name, category, type, properties (`Model`). |
| `.mu` / `.mux` sprite model | `data/meta/materialization` (3,305 / 1,268) | `MU` | Texture path, frame size, frame grid. `.mux` = creature models. |
| `.ums` | `data/meta/materialization/timelapse-locale.ums` | `AMS` | Base tile half size 48×24. |
| `.xnb` texture | `data/locale/{floor,walls,objects,creatures,...}` (~71,000, 14 GB) | | XNA textures; the save editor's `Xnb` class decodes them. |
| `.udlg` dialog | `data/dialogs/{characters,support,events,...}` (1,041) | `DM` | Dialog tree; `ctool dialogs <name>` prints it in words. |
| `.char` | `data/rules/characters` (312) | | Character templates (not investigated yet). |

### Round-trip

Zone, layer, prototype, dialog, blueprint and sprite model files load and save through the game's serializer
(`tools/roundtrip.ps1`, Junkyard `jy1`, Broderick, Archie). The diffs contain only the game's own upgrades on load:
new fields with defaults (older files), a skill added since the file was saved, a language added to a dialog. Writing files this way
is safe in the same sense as the save editor's saves.

## Zone model

```
Zone Z (c1a)            name (E2:N) = file name, id, custom properties, action manager, waypoints, areas
├─ Waypoint W           name, area name, location, direction, layer: entry points ("FromNorth")
└─ Area A6 (aud)        size S (30×30 in jy1), lighting (min/max/start colors), soft light areas, divinations
   ├─ Tiles T1[,]       per cell: the entities on it, lighting, occlusion
   ├─ Entities E4/LE2   position (E4:L1 Vector3: x, y, z), size, direction, layer, aspects
   └─ Triggers T (ya)   name, location, size, layer; 64 subclasses
```

**Entities** are component-based. `E4:A1` is a dictionary of aspects keyed by tag; 202 aspect classes.
- Floor `FEA`, wall `WEA`, static object `SEA`, animated sprite `SAEA`: model path (`SEA:M = 'Floor\CaveLux'`) and frame (`SEA:F`).
- An NPC (Broderick) has 11: `CEA` creature (sprite model `cmd2`, the full character: name, level, abilities, skills, feats),
  `LCAEA` dialog (`LCAEA:DM = 'characters\broderick'` → `data/dialogs/characters/broderick.udlg`), `GICEA` generated inventory,
  `MEA` movement, `AEA1` AI, `TEA1`, `IEA`, `SEA1` shield, ...

**Zone transitions** are triggers `ZTT` with a destination `LR`: `LR:LI` zone name (`jyt1`) and `LR:EI` waypoint name
(`FromNorth`). Zones link to each other by name; there is no zone registry to edit.

### Loading (`bl1`)

1. `Maps\Locale\Static\<name>.uz`.
2. Layer 1: `<name>_L1.uzl`. After the first visit the layer's state is kept in the save's packed store (`lmaps\<name>_L1.uzl`).
3. Optional `<name>.uzdm` and `<name>.ap`.
4. Story scripts import more layers (`_L2`...) into the zone with code, e.g. `fo`: `[bmq("1.0.0.2_StationAlpha-Level3", ..., "StationAlpha-Level3")]`
   imports `StationAlpha-Level3_l2.uzl` as layer 99. Most go into layer 1 (`zone.a(layer, 1, null)`): by name in code
   (`cc10_l2`, `cc22_l2`...), `<zone>_l2` (cpi, cod), or the data job `GENILIZ` (`GENILIZ:L` = the suffix: imports
   `<zone>_<suffix>.uzl`). The game has 294 such files. Imported into layer 1, they end up in the save's own copy of the
   layer (`lmaps\<zone>_l1.uzl`) for good. Seen in the game (2026-11-17): cc_FLCave's `cc_flcave_l2` (DestructableRocks,
   codes 0, 1, 2, at x 2-5, rows 0-8; a ClassicRock, code 1, at 3,9) blocked a campaign exit in the tunnel mouth of a save
   past the Faceless story, though the campaign's `_L1` left it open. `ZoneLayers`, `ctool cells --story / --save`, and the
   zone check's story pass cover this.

### The locale registry

A zone transition only works if the destination has a **locale definition** (`LD1`, `bfc`): id (= zone name), display name,
preview, auto-reveal, `LocaleType` (ambience: Cave, Shacks, Metal...), `Music`, `BaseLevel`. All 791 are in
`data\Maps\World\SouthUnderrail.world` (`WM`, its only field a `List<LD1>`). The game reads that file once per process
(a private static, parameterless method returning `WM`, `d6f.q` in 1.3.1.2), not from the save. The built-in console command
`goto <zone>` checks the same list.

### Saves and new zones

The zone file (`.uz`) is read from `Maps\Locale\Static` on every load; only the ferry zone is ever stored in a save.
Layer 1 is kept per save in the bulk store (`lmaps\<zone>_L1.uzl`). When a zone is entered and the store doesn't have its
layer, the game copies `Maps\Locale\Static\<zone>_L1.uzl` in (`d6f.a(bfc)`, through the store facade's
`static void (string name, string path)`). So zones added later work with existing saves, and changes to an existing zone's
`.uz` apply to existing saves, while changes to its `_L1.uzl` only apply to saves that haven't visited it.

**The bulk store** (a save's `bulk.map`, root `BSM`: `BSM:I` name → `BSII` {`N` name, `C` chunk, `S` start, `L` length,
`X`}; `chunkN.dat` the files back to back, each a whole data file with its 24-byte header, gzipped when `X`): `lmaps\<zone>_l1.uzl`,
`.uzdm`, `.ap` per visited zone, `glent\*.ue` global entities. `ZoneLayers.ExtractSaveLayer` copies one out.

**Fine size** (`E4:F8`, a Vector2 or null): creatures have 0.75 × 0.75. The tile keeps such entities' quarter-tile cells
(`f(...)`), and the "can stand here" test (`aw1`, not the movement test `ddi`) also refuses a tile another entity's fine cells
occupy: a creature's tile, not static objects (none of cc_FLCave's have one).

**Autolayers.** On zone entry the game also scans `Maps\Locale\Static` for `<zone>_L*autolayer_<conditions>.uzl` and imports
each one once, if its conditions hold (`d6f`, recorded as variable `autolayerImported_<file>`). That is a data-only way to add
content to an existing zone without replacing its files. The campaign plugin doesn't overlay that directory scan yet.

### Dialog model

Names from the legacy deserializers:

| Tag | Class | Fields |
|---|---|---|
| `DM` | dialog | `_DialogName`, `_DialogDescription`, `_StartElement`, `_LocalizationLanguages` (starts with "English"), `_Actors`, `_IsCancellable`, `DM:C` next element index |
| `CE` | element base | `_CausingCondition` (`CE:CC`), `_Name` (`CE:N`, "text (guid)" label), `_PossibleNextSteps` |
| `SE` | statement | `_ResultingActions`, `_LocalizedTexts` (language → text), `SE:I` element index |
| `J` | start junction | next steps = the NPC lines that may open the dialog |
| `Q` | NPC line | `Questioner` / `Answerer` (actors: NPC, "player"), `PossibleAnswers` |
| `A3` | player answer | `_IsDefault`; no next step ends the dialog |

An NPC line with empty text and answers is a menu; nodes link back to it for loops. NPCs name their dialog in the dialog
aspect: `LCAEA:DM = 'characters\broderick'` → `data\Dialogs\characters\broderick.udlg` (loader: the only instance method
returning `DM` from a string, `bmz.y3`). It reads dialogs **uncompressed only** (`DeserializeFromBinaryFile`; all 1041 game
dialogs are plain): a gzipped one fails with "does not contain a valid BinaryHeader". The editors write them plain; the plugin
unpacks older gzipped campaign dialogs (24-byte header, then gzip of the rest) into %TEMP% and loads that copy.

### Rendering

From the materializer (1.3.1.2: `a7m.vq`, `a7m.a(a2f, Vector2)`, `eg0`, `f6`) and the entity comparer (`cx0`, tag `ES`):

- Tile (x, y, z) → screen ((x − y)·48, (x + y)·24 − z·53). 48×24 is the base tile half size and 53 the height unit
  (`AMS:BTHS`, `AMS:HUV` in `timelapse-locale.ums`).
- A sprite aspect (`SEA` and subclasses: `FEA` floor, `WEA` wall, `SAEA` animated) names a model (`SEA:M`) and a frame (`SEA:F`).
  Models are looked up below `data\Meta\Materialization\Locale` by path without extension; `.mux` files hold several, keyed
  "folder without `\_agg`\name". Source rectangle = `MU:UO` + frame · `MU:S`; frames clamp to `MU:MS`.
  Top-left on screen = screen + (48, 24) − (`MU:TO` + (48, 24)) · scale (`SEA:S`).
- `SEA:CO` tint, `SEA:AO` alpha, `SEA:B` brightness in the lighting formula (0 = unlit), `SEA:T` texture override,
  `SEA:D` editor-only (hidden in the game).
- Order: floors, then ground, then the rest (`IsFloor`, `IsGround`); then `VisualPriority`; then x + sx + y + sy; then x.
  The blueprint properties `IsFloor` / `IsGround` (bools) set them (`c90`). The game's big rug `Floor\xpbl_RigDudeRug` is
  `IsFloor` with size 1×1; water puddles are `IsGround`. In the game a 2×3 `IsGround` carpet was still drawn over the
  player at its far (north) end; as `IsFloor` it is not.
- Tile light (`T1`, `ak1`): `T1:CL` is a cached color and `T1:LIV` says it is valid; the `Lightning` getter computes it
  lazily (`aac.a`: the area's `StartingLightning` plus the tile's light sources `T1:LS`, clamped to min/max) and caches it.
  The game's zones are saved with every tile valid. New zones saved with `LIV = false` showed black in the game except
  near the player, until a light source recomputed them: the editor now computes every tile before saving
  (`Light.Bake`), and again after the builder sets a zone's `light`.
- Dialog text uses `\r\n` line breaks (the game's own dialogs). Text with bare `\n` was laid out wrongly in the dialog window
  (lines starting halfway across); the builder now writes `\r\n` (the likely cause; check it in the game).
- Creatures (`CEA:M`, e.g. `cmd2`) are drawn from `.mux` complexes by animation and direction; not worked out yet.
- Composites: aspect `CEA4` (`alv`) holds a list of sprite aspects (`CEA4:C`), all drawn at the entity's location (`eg0` draws a
  creature, else the composite, else the single sprite). Building shadows (`Floor\BuildingShadowX` ×6, height 1, priority 20 in
  cc22), the walls and windows of a building seen below a bridge, things on a desk. cc22 has 104 such parts; the editor drew
  none of them before 2026-11-01.
- Meta tiles: `Floor\MetaTiles` (texture `Locale\Meta\MetaTiles`, the game editor's marker sheet; frame 0 a grey tile with a red
  edge, `SEA:AO` 0.7, formation code 1). cc22 has 675 of them, on tiles nobody walks on but the player sees through (to the
  building under the bridge, or to black). They aren't `SEA:D`, yet in the game they don't show (seen in play, 2026-11-01; the code
  path that skips them wasn't found). The editor treats every sprite with a `Locale\Meta\` texture as editor-only.
- Some game zones have a stray entity just outside the area (cc22: `Floor\BlackEdgeTile` at 50,37 of a 50×50 area): leftovers.

### Placing entities

Blueprints (`.upeb`, `EB`) name a template (`EB:T`). Templates are classes with a one-string attribute (`[edy("SiObT")]`) deriving from
the template base, whose public method `(blueprint, Guid?, bool)` builds the entity. 12 templates: `SiObT` static object (1,842
blueprints), `EfT` effect, `ChT` creature, `CmpObT` composite (doors...), `TrT` terrain/floor, `WlT` wall, `CntT` container,
`DrT` door, `RmT` remains, `ProtoEn`, `OCUsT`, `ChGrPlT`.

The area's public `void (entity)` method adds an entity and, in a running game, registers it on its tiles (`entity.f(area)`
recomputes the occupied tiles; offline see *Offline tile registration*). The entity's public no-argument method returning its state enum (`E4:S1`) undeploys it. Moving =
undeploy, set `Location`, add. Layer entities are a plain list per area (`AL:E`) and are placed when the layer is imported.

### Creatures

- NPC blueprints (template `ChT`) name no sprite: their parameter `Definition` (`Boar`, `Ezra`) names a character definition,
  and the template builds the creature from it. To preview one, build it (`Blueprints.Create`) and draw it.
- Humanoid models are `.mux` complexes (`creatures\_agg\cmd2.mux` → models `cmd2\st`, `cmd2\st_p`, `cmd2\mv`...): animation
  (`st` stand, `id` idle, `mv` move, `a1`/`a2` attacks, `di` die...) then weapon kind. Frame = (animation step, facing); facing =
  `LE2:AVD`. The game picks the model at run time from the creature aspect's animation map (`amc.e`); the editor draws `st`.
- About 100 animals and monsters use single `.mu` models with an empty texture (`MU:T = ''`): the game appends a texture name
  per animation at run time (`eg0`: texture + suffix). Not worked out yet, so they have no preview.

### Dialog logic

In 1,041 game dialogs: `BC` (bool variable, 14k), `SBFV` (set bool, 6k), `CAC`/`COC` (all of / any of: `CC:EC` list), `CSEC`,
`EJA` (run a job `EJA:J`: `XJL` named script, `GIJ` give items...), `PHIC` (player has item: `PHIC:IC` code, `PHIC:S` count), `ICC`
(number compare: `CIC:P` path, `ICC:V`, `ICC:CT` 1 =, 2 >, 3 <, 4 >=, 5 <=, 6 ≠ from its evaluation code), `MPMSC` / `MPBAC`
(player's skill / attribute at least: `SkillEnum` / `BaseAbilityEnum`, `MV`), `PGC` gender, `SIFV`/`MIFV`/`SSFV` (set / add / set
text; path `SFVA:P`), `SQA` (start quest `SQA:QN`), `RIFPA` (take item), `PIIAC` (player in area), `PCA1` (cutscene). Variable
conditions have `CIC:AD` (unset reads as false/0). Actions carry a name `BA:N` (a Guid). The dialog's name is `DM:DN`.

### Script triggers

`JTR` (the game's job trigger, class `a7c`): `JTR:C` a condition (the dialogs' kinds), jobs `JTR:EJ` on entering, `JTR:XJ` on
leaving (`MJ`, `TJ`: other events), `JTR:R` repeat (off: runs once, then switches itself off), `JTR:U` switch off when the condition
fails, `JTR:PO` player only, `JTR:CP` a counter property (party members inside), `JTR:A` allowed entity ids. Jobs (`J1`, 597 kinds):
`SGPJ` sets global properties (`SGPJ:P`, a PropertyCollection): the dialogs' `context.<name>` is property `<name>` (cc1's trigger
sets `loc_cc_knowGauntlet`, cc_andrea's dialog tests `context.loc_cc_knowGauntlet`); `SIJ` StartInterfacingJob (`SIJ:D` dialog,
`SIJ:O` entity id to talk with; without it `SIJ:OIAN`, the speaker's name, is required: the job (`a72.ym` in 1.3.1.2) takes the
speaker from its second argument, which a script trigger passes as null (`a7c`: `ym(entered, null, ...)`), and calls a method on
it unless `OIAN` is set: a crash. A usable object (`UEA`, `bim`) passes itself, a layer entity (`LE2`, class `c5x`), which
works. The dialog controller (`amv`) accepts no partner); `SQJ0` / `CQJ0` / `FQJ0` start / complete / fail quest (`QN`); `SGV`/`SGV2`
show or hide entities (roofs: `V`, `E` ids); `XJL` named script; `PCJ` cutscene; `SEJ` spawn from a blueprint. No job runs dialog
actions, so triggers use jobs.

Other trigger kinds seen in cc22 (from the code, `a1w`, `bop`):
- `GTR` guarded area: when a character of a faction in `GTR:T` (e.g. `player`) is inside, every non-passive NPC of a faction in
  `GTR:G` (or with an entity id in `GTR:E`) who sees them, within `GTR:D` tiles if > 0, turns hostile. `GTR:R` repeat, `GTR:C`
  a condition, `GTR:U` switch off when it fails. cc22: `GuardedBurglar1/2` (coretech, praetorianSecurity, JKK), `ManorBackEntrance`
  (taloski_manor).
- `RLET` random locale event spot: `RLET:C` event categories (cc22: `coreCity_publicAssembly`); `RLET:D`, `RLET:WS/WN/WE/WW`, `RLET:S`
  not worked out.

### Doors, containers, owners, patrols (cc22, 2026-11-01)

- Entities' `Layer` (`E4:L`): the game's `_L1` files hold 1, the editor's layer entities 0. Harmless: importing a layer sets each
  entity's layer number (`nf`: `bvq.m5(index)`), and writing the layer back into the save takes the entities with that number
  (`doq.a(zone, index, ...)` → `cpe.a`: `Layer == index`).
- Hatches (`TDEA`, `c2r`; "Go Down"): `TDEA:D` the destination waypoint, `TDEA:L` the zone (empty: a waypoint of this zone),
  `TDEA:O` open. Only 3 in the game's zones (cc_rf1_l2, cc_utility2_l1 locked, xphw_cc_rag_l1), each a `FOSEA` sprite
  `Objects\Utilities\Steeltrapdoor` + `TASEA` + the hatch keyed `UEA`; 0.7 × 0.7, 0.15 into the tile, no tile formation, ground.
  A game script (`bgi`) makes them from `Doors\MetalTrapDoor` entities: sprite, hatch, 4 approach sides (`UEA:AD`), `UEA:FO`,
  facing North. The palette's `doors\metaltrapdoor` goes into the zone itself (its template isn't a layer one).

- Door aspect `DEA` (`cnb`) and container aspect `CEA3` (`c7j`) share the open/close base (`OCUEA:`): `OCUEA:OS` / `OCUEA:CS` open
  and close sounds (`MetalDoorOpen`, `DeskDrawerOpen`), `OCUEA:OOJ` / `OCUEA:OCJ` jobs on opening / closing (trigger jobs). Doors:
  `DEA:CTFM` the closed tile formation (0, 1, 2, 9: blocks walking and sight while closed), `DEA:L` the other half of a double door.
  No lighting job on cc22's doors: the room "lighting up" is most likely sight and light passing once the closed formation goes.
- Owner aspect `PEA` (`c3g`): `PEA:O` owner ids, `PEA:OF` owner factions, `PEA:P` protector ids, `PEA:PF` protector factions,
  `PEA:PBM` what happens when someone else uses it (`eFBCM`: 0 nothing, 1 protectors in the area who see it turn hostile,
  2 every protector in the zone, 3 faction-wide). cc22's door: protectors coreCity, coretech, praetorianSecurity, JKK; desk:
  coreCity. Probably what makes the game's red cursor. None of the 731 prototypes has one: the game's designers added it by hand.
- Lock aspect `LEA` (`d2b`): `LEA:L` locked, `LEA:LT` `LockType` (Mechanical: Lockpicking, Electronic: Hacking, which also needs
  power), `LEA:L1` can be picked (off: key only), `LEA:RLS` the skill needed (picking compares skill + bonus to it), `LEA:KC` the
  key's item code (looked up in the opener's bag), `LEA:CK` key used up, `LEA:R` the key locks it again, `LEA:EM` experience
  factor (zeroed when locked), `LEA:OUJ` / `LEA:OLJ` jobs on unlocking / locking, `LEA:LPM` (`eLOPMO`: with value 2 and an owner,
  NPCs who aren't owners don't path through; cc22 uses 2; new locks keep the default 0). Sounds LockMech / UnlockMech, LockDigi /
  UnlockDigi are played by the code. cc22 has 3 locks.
- Containers: `CEA3:IC` the items (an `IC`, the same container as a give-items job), `CEA3:CPM` (`eCONPM`, not worked out);
  random loot `GICEA` (`ery`): `GICEA:OS` an opportunity set (`IOS:O` of `IO` generators, as NPCs' random gear), `GICEA:G`
  generated yet, `GICEA:S` seed. Of cc22's 8 containers 7 roll random loot; one desk holds 40 Stygian Coins.
  An entry `IO` (`xs`; real property names `Generator`, `Chance`, `AutoEquipMode`, `Lootable`): `IO:G` generator, `IO:C` chance,
  `IO:A` count, `IO:L` lootable, `IO:SG` sub group. The item range generator `IRG` (`df8`, constructor `(ItemRange)`) rolls items
  of a category: `IRG:IR` the real enum `ItemRange` (Tech, Medical, MedicalDrugs, Firearms, Ammo, Food, Component_..., Trash...;
  `ctool names`), `IGB:ML` / `IGB:ML1` minimum and maximum item level (cc22's desks: MedicalDrugs, 1 to 15, 2). Other generators
  carry a display name as a constant (`LG`: "Lockpick Generator"); the editor shows it. Rolled once on first use (`ery.mx`).
- The palette: templates `DrT` (doors) and `CntT` (containers: footlockers, lockers, desks; many crates are `SiObT` scenery)
  come with no owner, lock or random loot. Added aspects are keyed by their own type (`SetAspect<T>`), as the game looks them up
  (`GetAspect<c3g>`, `GetAspect<d2b>`). Verified offline (save, read back: `ctool object-test`); not yet in the game.
- Usable objects: the plain usable aspect `UEA` (class `bim` itself; doors and containers are subclasses) on any entity makes
  it clickable; using it runs `UEA:OUJ` (trigger jobs). cc22: the "Climb up" crates (`Objects\\Containers\\MetalCrate-V`, the
  entity's name `E2:N` is the hover text, sides `UEA:AD` East and South, one game script job `CCCITM`) and the manor's side
  door (a door sprite, owned and locked, jobs: play MetalDoorOpen, `ZTJ` to cc_tm FromSideEntrance; cursor `UEA:I` 4 = zone
  change, 1 = look, 0 = hand). `UEA:I` is read and written through a getter and setter, not a field (found by signature:
  the only methods returning / taking the enum tagged `eI`). Defaults: `UEA:PA` and `UEA:E` true; `UEA:AD` empty (set it).
  cc22 has 5 usable objects. `TEA1` on the crate is the floating-text (barks) aspect.
- Patrols: the AI aspect `IEA` keeps custom properties (`IEA:C`, the real class `PropertyCollection`: GetPropertyValue,
  SetPropertyValue, RemoveProperty); `PatrolRoute` is a list of waypoint names (cc22's Manor Guards: r1, r2 and pb1, pb2),
  `PatrolWaypointDelayTime` milliseconds at each, `FacePatrolWaypointDirectionOnDelay`. The property names are the game's own
  list (`ddq`: also GuardLoc, AttackArmedPlayer, AlarmSwitchEntityId, Dispatcher..., AnimationOnWaypointDelay...); the patrol
  behaviour is `am2`. `IEA:B` / `IEA:T` the behaviour (humanSoldier...), `IEA:CS` a combat setting. Across the game's 1,083 layers
  540 NPCs patrol: humanSoldier 360, soldierPatrol 78, plasmaSentry 33, xpbl_wumb_greySolider 22, coilSpider 19...; next to the
  route: delay (371), facing (369), waypoint animations (78), GuardLoc (54). Campaign NPCs made from the game's humans are
  humanSoldier. Rathounds' behaviour is "Rathound" (none of the game's patrol). Set offline, read back; not yet seen walking.

### Items and experience

- Items: `data\Rules\Items\**\*.item` (root tags vary; base tag `I`: `I:C` code, `I:N` name). Two names: the **code**
  (`currency.sgs`, what "has item" `PHIC:IC` and "take item" `RIFPA:IC` match) and the **library path** (`currency\sgscredits`,
  the file, what makes one: a static `(string path) → item`; `Stacks` is the count).
- Giving items (the game's 119 dialogs that do it): action `EJA` (run a job) with `EJA:J` = job `GIJ`: `GIJ:SI` an item
  container (`IC`) holding the items, `GIJ:GT` 3 (the player's party), `GIJ:PEFP` true ("Item acquired" message). Trigger
  jobs use `GIJ` directly. Verified in the game.
- Experience: action `AE1` (`AE1:XP`), classic experience only (does nothing with oddity), scaled like quests (+1% per
  Intelligence above 4). Verified in the game. No trigger job gives experience (complete a quest instead).
- `T13`/`T132` move an existing item between an NPC (`N` entity id) and the player (`I` direction): the NPC must carry it.

### New items (2026-11-28; offline only, not yet seen in the game)

- Loading: every definition goes through the item library's public static `(string path, bool log) → definition` (the class
  with the real name `GetItemDefinition<T>`; its private cache `(string, bool)` and the factory `(string) → item` call it),
  which reads `Path.Combine(<data>, Path.Combine("Rules\Items", path + ".item"))` with `LoadFromBinaryFile` (gzipped only).
  The cache is a private static `Dictionary<string, definition>` keyed by the path. At start-up the game preloads only its
  own folder; anything else loads on first use. The plugin redirects the loader (`item loader`); the tools put campaign
  definitions into the cache and make instances as the factory does: `LibraryItemDefinitionProvider<definition type>(path)`,
  then the instance type the definition base's static `(Type) → Type` names (an attribute on the definition type).
- Saves and everything else keep only the library path (`LIDP:P`); a missing definition logs "Library item definition not
  found" and the game uses a blank default item (no crash). So a campaign item needs its campaign installed, and renaming the
  campaign folder breaks its items (their path is `Custom\<campaign>\<id>`, as character definitions).
- Base fields (`bk3`): `I:C` code, `I:N` name, `I:D` description, `I:VM` icon, `I:L` level, `I:CV` value (double?), `I:W`
  weight, `I:MS` stack size, `I:Q` quality, `I:CP` properties, `I:R` repair category (`ItemRepairCategory`), `I:S` stealing
  category, `I:T` type filter, `I:CR`, `I:UR`, `I:QQ`, `I:MB`, `I:I`, `I:C2`, `I:IVF` (not worked out). Equippable (`EI`): `EI:SE`
  static effects (`List<d3e>`, legacy `_StaticEffects`: 57 effect classes, e.g. `DE1` night vision sets `Darkvision`).
- Weapons (`WI`), fields matched to the tooltip's labels (`Item_Weapon_*`): `WI:D` damage (`List<DR>`, struct with the real
  names `LowerBoundary`, `UpperBoundary`, `DamageType`: Mechanical, Heat, Cold, Electricity, Acid, Energy, Bio), `WI:AP` base
  action points, `WI:CSC` crit chance, `WI:CDB` crit damage bonus (1.0 shows +100%), `WI:MS` minimal strength, `WI:MR`
  range, `WI:OR` optimal range, `WI:MRB` extended melee range, `WI:PB` precision, `WI:PP` close-quarters precision, `WI:FP`
  move-and-shoot precision, `WI:BP` burst precision, `WI:EB` extra burst shots, `WI:M` magazine, `WI:AU` energy per shot,
  `WI:RAC` reloading cost, `WI:ASA` spread angle (int?), `WI:SB` shield bypass (double?), `WI:A` ammo type (`AmmoType`),
  `WI:IS` impact speed (`ImpactSpeed`), `WI:OHE` on-hit effects (`List<HER>`: real names `Name`, `Chance`, `Power`,
  `Visible`; the names are looked up in code: 32 on the game's weapons, `ctool hit-effects`), `WI:WT` weapon type (an
  obfuscated enum: 0 pistol, 1 SMG, 2 assault rifle, 3 sniper, 4 shotgun, 5 crossbow, 6 melee, 7 grenade launcher, 9 machine
  gun), `WI:WVM` the animation set characters use (`p`, `sm`, `ra`, `rs`, `ak`, `c` club, `s` sledgehammer, `k` knife,
  `xpblm` sword, `xpbls` spear, `xphwmg`...; empty for fists), `WI:WST` `WeaponSubtype`, `WI:T` flags (two-handed),
  `WI:SWM`, `WI:CSA`, `WI:CAA`, `WI:CTBD`, `WI:CSD`, `WI:OHV`, `WI:WUE`, `WI:P`, `WI:ISNDM` (sounds and special attacks; not
  worked out). The minimal weapon skill is computed from the item's level. A new item copies all of these from a game item.
- Icons: `I:VM` "sheet.index" → `data\icons\<sheet>.xnb` (through the content manager, so the texture overlay serves a
  campaign's), picture `index`: 10 per row, 33×33 at `(i % 10 · 34 + 1, i / 10 · 34 + 1)`. A leading `&` means `gui\icons\`.
  Campaign icons: one sheet per item, `icons\Custom\<campaign>\<id>.xnb` (35×35), icon `Custom\<campaign>\<id>.0`.
- Static effects (`EI:SE`): 132 tagged classes of the effect base (an abstract class; its own fields `SE2:P` priority, `SE2:C`
  condition, `SE2:V` conditional visibility), 85 used by the game's items (`ctool effects`). Each has a public constructor
  without arguments; its numbers are the fields its GetObjectData writes (`Il.KeyedFields`), some with real-named
  properties (`WeaponSpeedModification`, `SkillName`, `BaseAbilityName`). The base class's sealed `ToString` (a real name)
  is the tooltip line ("Perception increased by 2", "+ condition"), so the tools describe effects in the game's words.
  Skill and attribute effects (`MSFE1:SN`, `MBAFE:BAN`) name them as text: the enum names `ctool names` prints. New effects
  start as a clone of a game item's (its condition cleared) so lists and defaults are the game's.
- Armor (`AI1`, base of `ASI` suits, `HI` helmets, belts, boots): `AI1:DR` resistances (`DR2`: `T` damage type, `V`
  threshold, `R` percent 0..1; constructor (DamageType, int, double)), `AI1:E` armor penalty (0.15 shows 15%), `AT1:S`
  strength to wear, `AT1:M` modifiers (not worked out), `ASI:ASVM` the suit's look on characters (`jkk`), `ASI:BC`/`ASI:BA`
  block chance and amount.
- Abilities (capabilities) items grant: `EI:QC`, a list of capability references (`CR`, real property `Value`; `CR:CFTN` the
  name, looked up lower-case). The registry (a static Dictionary<string, capability> built from every capability class
  with a one-string name attribute, `[ayj("Chainsaw")]`, through a type-provider service the tools don't run, so they
  rebuild it the same way) holds 321; game equipment grants 36 (Chainsaw on the Chainsword, cleave, Sweep, Branding,
  Boom! on the demolitionist belt, the Dreadnought's ShootDreadnoughtRocket on a token). Ammo and consumables carry
  theirs elsewhere (`rwep`, `uwep` reload/unload, `blueprintconsumation`, `FoodConsumation`).
- Weapons' firing behaviour: `WI:CSA` names an entry of a code table of special attacks (`shotgun` with `WI:ASA` spread
  angle 45-60, `machineGun`, `minigun`, `rocketLauncher`, `grenadeLauncher`, `soundGun`, `blackArrow`, `xal-001`, and
  `incendiaryBlob`: what the incendiary blob traps fire, a projectile leaving burning ground; `iceProjectile`,
  `sporeProjectile`, `bostonBotCold` for creatures). Called on every attack with the weapon. `WI:CAA` names the
  attacker's animation for creature weapons (`Attack1`).
- Vehicles: `data\rules\vehicles\definitions\*.vd` (`VHCD`: a frame item and parts: engine, battery, suspension; name,
  light), frame items `VFI` (`VFI:V` vehicle type: two values, `VFI:M` model, resistances).

### Phase 3 research: a flamethrower, ammo, a motorcycle (2026-11-28; code reading only, nothing tried in the game)

- **Flame cone.** The ThreadBot's flamethrower is the capability `ThreadBotFlamethrowerAttack` ("Flamethrower"), of the
  same family as `ShootDreadnoughtRocket`, which the player uses while piloting through a token item's `EI:QC`. So a
  weapon or worn item naming it in `EI:QC` should give the player the robot's flame cone: data only (`"abilities"`).
  Unknowns: whether it needs a creature's animation (the player may play none), its damage for a player, AI use.
  Second data route: a weapon with `WI:CSA` `incendiaryBlob` (shoots the traps' burning blob) or `shotgun` with a spread
  angle, Heat damage, short range. A test zone should try all three.
- **Ammo.** `AmmoType` is a real enum (calibers, bolts, energy...): new ammo items of an existing type are data (a copy of
  `ammo\caliber_86_inc`); a new ammo type (fuel canisters) needs code. A flamer can use an existing type (energy:
  `WI:AU` energy per shot, like the sound gun).
- **Motorcycle.** The jet ski is a sea-travel system (87 classes test `Vehicle`; per-type stats in static tables; the Black
  Sea zones), not reusable on land. The land model is the **Dreadnought** (Heavy Duty): the job `SPS` (the use job of the
  mountable object `object\vehicles\Dreadnought-Mountable`) stores the player's health and portrait, copies the armor and
  both weapons of the prototype `creatures\machines\Dreadnought` onto the player, puts token items in utility slots 0 and 5
  (`Tokens\ShootDreadnoughtRocketToken`, `Tokens\DismountDreadnoughtToken`, abilities through `EI:QC`), sets the body (a
  fixed enum value), portrait `power_suit`, size 1x1x2.25, sounds, and the status effect `DPSE` "Dreadnought Piloting"
  (+25 Strength, +20 Constitution, -40% movement speed, -1000 Stealth...: fixed in its constructor). `DDA` dismounts:
  places the mountable object back, removes the status, restores the portrait. All hard-wired to the Dreadnought, so a
  motorcycle needs code: a parameterized copy of `SPS`/`DDA`/`DPSE` (body, gear, tokens, status effects, mountable
  object) in the campaign plugin, plus a bike look for each animation and facing (a body, `.mux`). Fuel: a token ability
  that uses up an item, or a trigger/variable scheme.
- **Item uses (built 2026-11-28).** Any item can be used through the capability `genericUseJobItem` (I:CS) and a usage job
  (`IJD0`) in the definition's properties (I:CP, "UsageJob"): `I` the action's name, `T` description, `G` the animation,
  `J` a job (any; `QDJJ` runs a list in order, `QDJJ:D` a delay), `L` a named script, `C` its parameters (a property
  collection: the script's Dictionary), `A` milliseconds, `P` action points, `Y` used up, `B`/`E` sounds, `D`/`X` when it can
  be used. The usage job serializes through methods: the tools find each key's getter and setter in GetObjectData and the
  loading constructor (`Il.AccessorsForKey`). The mushroom wreath runs the script `LIJUMW`.
- **Named scripts.** A static Dictionary<string, delegate (entity, entity, Dictionary<string, object>)> filled from methods
  with a name attribute; its static (string) lookup serves XJL jobs, usage jobs and, as a fallback, status effects' actions
  (the job lookup for `ExpiredAction`/`RemovedAction`/`AppliedAction` tries a job type of that name, then the script table;
  the action gets "StatusEffect" in its arguments). The plugin adds `Campaign.*` scripts before the first lookup (delegates
  of the game's type built with expressions). Usage jobs pass (performer, user, arguments); status actions (null, owner).
- **Buffs.** The food effect `F09` is generic: constructor (code, name, icon, effects[], dynamic effects[], description,
  minutes); `Code` (a field behind a getter) decides which effects replace each other (food replaces food), so campaign
  buffs get `campaign.<code>`; `Duration` 0 lasts until removed. A character's `StatusEffects` adds (effect, bool, bool,
  bool), removes void (effect), lists `Get<T>`. The creature aspect's public void (string) sets the look (CEA:M) and
  refreshes the sprites. The rider's previous look and ride (plain text) live in the character's `CustomProperties`, which
  saves keep.
- **Status actions (corrected 2026-11-29, in the game).** A status effect's Expired/Removed/Applied/Tick actions run through
  the creature aspect's private void (string, status effect, context), which looks up *action types* (classes with a name
  attribute), not the script table ("Failed to retrieve action type for status effect component action"). The plugin
  patches it: names starting with `Campaign.` run the campaign scripts. A creature's character at run time sits behind a
  live `IProvider<character>` (`dsx`), not the files' `SAP` wrapper: reach it through the interface's one method.
- **Weapon attacks vs. creature abilities (2026-11-29, code reading; the in-game flamer A confirmed the symptoms).**
  Weapon attacks (Aimed Shot, Chainsaw, Sweep, Attack Ground) derive from one base (`bon`) whose usable-check `hm(context)`
  requires an active weapon (`Offense` real property) and, for weapon-specific ones, that the active weapon's item grants
  the ability (`EI:QC`); AP (`hi`) and range (`f0`) are the weapon's. Creature abilities (`c0z`: the ThreadBot's
  Flamethrower `dw7`) have fixed numbers: damage a static (context) → DamageRange (Heat 18–33), range 6, 20 AP, and no
  weapon check, so a weapon granting one gives it from either hand. The abilities window groups by source: abilities
  granted by equipped items under "Gear" (the grenade launcher's Attack Ground too), a weapon type's own under "Attacks";
  every ability's category (`bg()`) is the same. Ability icons are the icon set's named icons keyed by the technical name
  (`AimedShot`, `Burst`, `ChainsawAttack`); `ThreadBotFlamethrowerAttack` has none. The flame itself is the action type
  `ThreadBotFlamethrowerAttack` (`cd3`) running `cov`: a stream of `pyroStream` particles from the attacker at 0.9 of its
  height (es2) to the target point; every fourth particle hits tiles within 1.5 for the ability's damage, burning with
  chance 0.2 (`dw7.f`), damage type Heat, "PsionicSource" Metathermics.
- **A proper flamethrower, as plugin building blocks (built 2026-11-29, offline; `WeaponAbilities.cs`, campaign icon sets):** (1) weapon-bound creature abilities: when an ability is
  granted by a weapon (EI:QC of an item in a weapon slot), the plugin's patch of the shared usable-check refuses it unless
  that weapon is the active one (red, as Attack Ground); (2) the weapon's numbers: patches of the flamethrower's damage,
  range and AP overrides (found through the weapon-attack base's overrides of the same base methods) return the active
  weapon's damage (WI:D), range (WI:MR) and AP (WI:AP), burning chance from its on-hit; (3) campaign named icons: the plugin
  merges a campaign's `data\icons\campaign.iconset` (the game's own format) into the icon set, so an ability's technical
  name gets an icon; (4) the stream's start (0.9 of the height) could be raised to a weapon's muzzle later.
- **Random loot (2026-11-29).** The item range generator (IRG, category = the real enum ItemRange) rolls from a code table:
  a static (ItemRange) → new List<entry> per call, entries (generator, weight, count, min level, max level, dlc, condition)
  built from named factories (`"haxxor"` → an IR generator around an item made from a library path). The plugin appends
  campaign items (their "CampaignLoot" property) to the list. Crafting blueprints (slots, filters, quality) are code
  (the item crafter project extracts them from the decompiled C#): new recipes need a plugin building block of their own.
- **Code in the plugin, not in campaigns.** New behaviour belongs in the one campaign plugin as general, data-driven
  building blocks (a "mount" job and status, a "flame cone" capability with numbers), registered with the game's
  serializer (patch the binder's tag lookup) so campaigns stay data. Saves that hold the new types then need the plugin.

### Doors, containers, guarded areas, patrols, hatches (verified in the game, 2026-11-01)

A lit test room built by `ctool build`, played by the person (the theft and storeroom checks with a real save, faction
`player`):
- The red hand: an owned (`PEA`) thing shows `ForbiddenUse` when the player is neither owner nor protector (`cho.a`; a
  faction match counts, so protectors must not include the player's faction).
- Theft: taking from an owned container turns the protectors who see it hostile, with "Your actions have provoked
  hostilities." Only with the container's protection mode `CEA3:CPM` (`eCONPM`) above 0: 1 opening, putting and taking
  provoke, 2 taking, 3 putting and taking (`c7j`: `m0`, `kk`, `kl`). The palette's containers have 0 (taking provoked nobody,
  seen); the editor sets 3, as cc22's. `PEA:SPE` only shows the message.
- Locks: a locked container doesn't open on a click (no text; `cww`-style scripts play LockedMech); a lockpick opens it.
- Contents and random loot (rolled on first opening) appear as set.
- Guarded areas: the guard inside turned hostile when the player walked in. (A first try in a dark cc7-like cave with a
  `neutral`-faction test character got no reaction.)
- Patrols: the guard walked between his two waypoints, waiting at each.
- Hatches: "Go Down" went to the cellar once the hatch had the sound aspect `TASEA` (`c2r` plays its sounds through it
  with no null check) and stood in the open: at 2 tiles in front of the room's south wall the wall hid the flat hatch, also in
  the editor's render. Frames: column open/closed, row the facing (`FOSEA` sets it from `VisualDirection`).
- Clickable objects (a palette crate or ladder made usable, `UEA`): the hover name, the zone-change cursor, walking up to it,
  then its jobs: travel (`ZTJ`, so travel jobs work in the game) and give-item, every time it is used.
- The player's faction is `player` (`C1:FI`); the test save's character is `neutral` (edited). New campaign zones are
  registered at the first save load: "Locale with id ... not found" until the game restarts.

### Travel, item transfers, autosaves (verified in the game, 2026-10-31)

- Ways the game changes zones (all through one static function `(character, LR destination, int, Point?)`):
  - exits, trigger `ZTT` with `ZTT:D` an `LR` (`LR:LI` zone, `LR:EI` waypoint);
  - dialog action `ZTA` (`ZTA:D` an `LR`): 49 game dialogs (Mykola → cc16 `player_tunneler`; ferrymen, docks, terminals);
    verified in the game;
  - trigger job `ZTJ` (`ZTJ:D` an `LR`, `ZTJ:S` an int): moves whoever entered; for scripted events (offline only so far);
  - usable objects: the hatch aspect `TDEA` (`TDEA:D` waypoint, `TDEA:L` zone, `TDEA:O` open; "Go Down"; see Hatches below), and a "transition
    device" aspect `TDCEA` (timers, costs: elevators/rides, not researched);
  - about 100 of the game's scripted classes (trains, story events) call it directly: not available to campaigns.
- `T13` moves an item the NPC (`T13:N` its entity id) has, worn or carried, to the player (`T13:IC` code, `T13:S` count,
  `T13:P` message; `T13:I` the other way). It is how the in-game test proves an NPC's gear: "Item acquired: Glöck 17".
- The game **autosaves on every zone change** into `Saves\autosave` (the old one moves to `autosave (previous)`). In-game
  tests change zones, so they overwrite the user's two autosaves: back both up first and restore them after.
- Placed campaign NPCs are not refreshed from their definition on zone load (no "Loading character" in the log): a placed
  copy keeps what it had when placed.
- Characters out of the player's line of sight aren't drawn (an NPC behind a room's wall "disappears" until seen); the camera
  doesn't follow the player when it walks (zoom out with the bottom-left button). This explains an NPC once thought missing.
- Campaign creatures placed from the palette (`creatures\rathound`) wander and fight like the game's: attacking one in the
  example campaign's tunnel killed it ("Rathound dies"). In a dark zone they may not notice the player at once.
- Merchants trade in the game: Marta's "Let's trade." opened "Trading with Marta" with her campaign store's stock; the
  plugin logs `Loading store ...\Campaigns\Example\...\ex_marta.store`; she buys what the store she was made from buys.

### Merchants and stores

- A merchant is three things: a store file, the merchant aspect on the placed NPC, and a dialog action.
- Store: `data\rules\stores\<name>.store` (73 in the game), tag `S1`, read **gzipped only** (`DeserializeFromBinaryFileCompressed`)
  by a static `(string name) → S1` that joins the folder with the name (the plugin redirects it like character definitions).
  `S1:S` shipments (`MS1`, the old field names say MerchandiseShipment: `MS1:N` name, `MS1:SI` static items (an `IC`),
  `MS1:DI` dynamic items (generators, `IOS`), `MS1:C` condition (when it arrives), `MS1:ROM` remove old merchandise),
  `S1:C` currencies (item codes: `currency.sc` Stygian Coins, `currency.sgs`), `S1:RP` restock period in game minutes,
  `S1:TD` trade demand (`TDY`, real names `Category`, `AlwaysInclude`, `UnlimitedDemand`, `RarityFactor`, `MinDemand`;
  the category enum's names are obfuscated), `S1:FS`/`S1:FM` filters.
- Merchant aspect `MEA1` on the placed NPC (zone layer, not the character file), keyed by its own type: `MEA1:S` store name,
  `MEA1:IC` current stock (filled by the game), `MEA1:RS` received shipments, `MEA1:R` next restock, `MEA1:FS` a random seed.
  61 game layers hold merchants (e.g. Heidi in cc10, store cc_heidi). Palette items (template `ChT`) have no merchant setting.
- Dialog action `SBA` (no fields): start bartering between the dialog's two actors, the merchant being the one with `MEA1`.
- Verified in the game (2026-10-31): a campaign merchant trades from its campaign store (Travel, item transfers, autosaves).

### Quests

- Quests are not data files: the game's code registers all 279 at start-up (`b4m` calls the static `ao5.a(group, name,
  classicXp, oddityXp, text)` per quest into a Dictionary keyed by lower-case name; `eei` has real names `Name`, `Group`,
  `DisplayText`, `ClassicExperience`, `OddityExperience`). `data\Knowledge\quests.k` (`KI`: key → text) holds journal texts.
- Starting (`SQA` action, `QN` name) adds the quest to the journal (`ek2.atb`); `atc` / `atd` complete or fail it.
- The journal shows the text of `quests/<name>` (the knowledge lookup: `data\Knowledge\quests.k`, loaded once by a static
  `(string name) → KI` in the class that also has `(string path, string separator) → KI`); `DisplayText` only has to be
  non-empty (else "????"). Group is the journal heading (the game's are places, from a class of static strings).
- Experience on completion (when the action's `PE` flag, default true, is set): `ClassicExperience` if > 0; with the oddity
  system `OddityExperience` instead (if > 0). Range in the game: 50–10000 classic, 0–10 oddity. Classic experience is
  multiplied by 1 + 1% per Intelligence point above 4 (seen in the game: 750 gave 38220 to a character with ~5000 Intelligence).
- Verified in the game (2026-10-30): campaign quests start, complete (tick, experience) and fail (red cross) from trigger jobs,
  listed in the journal under their own heading with their text.
- Script triggers that run once (`JTR:R` off) switch themselves off after the first job list they run: with jobs on entering,
  the jobs on leaving never run (verified in the game; the zone check warns).
- Saves keep only the quest's name and state (`QRF:N`, `QRF:S`, `QRF:R` read); the quest is looked up again on load, so a
  campaign quest must still be registered when a save is loaded.
- Actions: dialogs `SQA` start, `C33` complete, `C34` fail (`QN` name, `PE` post event); trigger jobs `SQJ0` / `CQJ0` / `FQJ0`.
  No condition tests a quest's state: the game's dialogs use variables for that.
- New quests (done): the plugin prefixes the quest lookup (static `(string) → quest`, the quest type found by its real
  property names): the first time after start-up it adds the campaigns' `data\Quests\*.json` quests to the static
  `Dictionary<string, quest>` through the quest constructor `(group, name, classicXp, oddityXp, text)`; and postfixes the
  knowledge loader to add their journal texts to `quests`.
- The game has no quest markers on its maps.

### Character definitions

- `data\Rules\Characters\**\*.char` (tag `CD`, gzipped; 312 in 1.3.1.2): `CD:E` an entity template, `CD:C` the creature
  aspect (`CEA:M` the body, `CEA:C → SAP:V` the character `C1`).
- **Bodies are names, not sprite folders.** `CEA:M` names a body in a table the game fills in code (no data file; 513 in
  1.3.1.2): a static `Dictionary<string, T>` whose `T` holds per-state animation speeds (`Dictionary<CharacterState, float?>`)
  and the sprite complex (`Creatures\_agg\<complex>.mux`). Most bodies use the complex of their own name (`scavle3`); people
  in armor use the player's layered sprites (`rb` → `pl_rb`, `mt` → `pl_mt`), some creatures other names (`latcher` → `shl`,
  whose frames are set in code: no model file). `CharacterBodies` reads the table (found by that signature; the complex field
  is the string field equal to the key for most bodies). Some models' textures name the animation without its weapon suffix
  (`st_xpbls` → `...\st`): the file is named like the model. Characters with no body (barrels, cameras, destructible walls)
  are characters only so they can be destroyed.
- The character class kept real property names: `Id`, `Name`, `Gender`, `Level`, `Portrait` (a name: `Portraits\**\<name>_l.xnb`),
  `FactionId`, `Skills`, `Bag`, `Gear`, `CustomProperties`. Attributes: `C1:BA → BA3:BA` (`BA2:N`), skills `S3:S` (`S5:N`, an old
  name: "Pistols" for Guns; the display name is the stat class's one-string attribute, e.g. `[a1("Guns")]`). Stats: `S4:V`
  base (`_Value`), `S4:MV` after modifiers (`_ModifiedValue`).
- The NPC template (`ChT`, class `ceo`) reads `Definition`, `Immobile`, `Intelligent`, `LightTraverser`, `SimpleModel`,
  `SimpleFrame`; the game's NPC items also set `AutoUpdate` (flags `full`), `FineSize`, `ForwardOverlapping`. The loader
  (`hu.a`, static, string → `CD`) reads `Path.Combine(<data>\Rules\Characters, name) + ".char"`: an absolute name loads any
  file (the editor's and the plugin's redirect).
- Dialogs aren't part of a character: placed NPCs carry a dialog aspect (`LCAEA`, `LCAEA:DM` = path below `data\Dialogs`),
  added with the entity's `SetAspect<T>` where T is the actor aspects' base type (tag `AEA3`): the game looks it up with
  `GetAspect<AEA3>()`, so one keyed `LCAEA` is never found and the NPC can't be talked to (found in the game, 2026-10-31).
  `LCAEA:ACBQA` on = clicking starts the talk (the game's code sets it with `LCAEA:F` when it makes a character talk; a
  1.1.0.5 patch turned it on for every NPC). Verified in the game: a campaign NPC in a new zone talks, its dialog's
  greeting follows a variable, and its answers start, complete (experience) and fail campaign quests.

### Hiding walls; things behind walls (2026-11-02)

- `SGV` (class `dhd`, private constructor) and `SGV2` (`an6`, public): trigger jobs that show (`:V` true) or hide a list of
  entities, `:E` = their ids (`E2:I` as text); `SGV2:A` a fade, `SGV2:R` (528+) a name. cc10 hides a shop's front walls and
  roof with 21 ids. With these, the check leaves out walls the player walks behind.
- Drawn as the game draws, containers 60–100% behind walls are common in the game's zones (cc_tm 8, cc10, cc1, cc14, jy2), so
  the game lets players reach some of them, maybe by highlighting things under the cursor. A hatch so placed was invisible in
  play. Still open: how the game shows them.

### Characters from prototypes and zones (2026-11-02)

- The 312 definitions are only part of the cast. Most unique NPCs are **prototypes** (`data\Meta\Playfield\Prototypes\
  Locale\Creature\**\*.ue`, tag `LE2`, a complete entity): Azif (`characters\azif`), Six (`characters\rahmumbra`, named
  "Six"), Chief Briggs, Todd; 246 of the 256 there are characters. Others exist only where they stand in a zone's layer
  (306 character ids found in no definition or prototype: Heidi in cc10, Lenny the Cook in jy2): the game copied them in.
- A definition is made from such an entity as the class `CD` lays itself out (its parameterless constructor makes a fresh
  entity and its aspects): `CD:E` the entity, `CD:C` its creature aspect (`CEA`), `CD:I` its AI (`IEA`), `CD:T` its
  movement aspect (`TEA`), `CD:DL` its random gear (the `IOS` in `GICEA:OS`). The NPC template copies those onto each NPC
  (`ceo`: look, character, inventory, jobs, AI; `GICEA` from `CD:DL`). The prototype's dialog is its `LCAEA:DM`.
- Reading every zone layer for its NPCs takes ~27 s (1380 layers, in parallel).
- Items name their definition through a provider: `LIDP` (library: `LIDP:P` is the item's path) or `IIDP` (independent:
  the definition itself in `IIDP:D`, no path). Carnifex's armor and gear are independent items.

### Character gear

- A character definition's character (`CD:C` → `CEA:C` → `SAP:V`) is the same class as the player's in a save, with the real
  names `Bag` (item container `IC`) and `Gear` (`CGS`): the save editor's Inventory code applies. Ezra carries 3 Health
  Hypos, an Adrenaline Shot and 167 SGS Credits.
- Bag: `List<item> X()` lists, `void X(item, bool)` adds (stacks merge), `bool X(item)` that checks the string "item" removes.
- Gear: `Dictionary<string slot, item> X(bool)` lists the slots (`false`; `true` also takes everything off); `void
  X(Dictionary<string, item>)` sets every slot from such a map, casting each to the slot's type (`as`): an item of the wrong
  kind leaves the slot empty, which is how the studio finds the slot an item fits. Slots: Armor, Helmet, Belt, Boots,
  ShieldEmitter, Weapon1, Weapon2, Quick0..n (quick slots take any item).
- Random gear: `CD:DL` (`IOS`, list `IOS:O` of `IO`), real names `Generator`, `Chance`, `SubGroup`, `AutoEquipMode`
  (None / Primary / Secondary), `Lootable`. Generators are tagged types without real names (`PG` pistol, `SG` shotgun, `L50`,
  `HG`, `G0X`...), with enums such as `Caliber_5` and level ranges. Most game NPCs are dressed by these, not by fixed gear.
- A placed NPC stores its built character (with gear) in the zone layer; `GICEA` (generated inventory) records the roll.

### Pitfalls found in the game (2026-10-31)

- **2 GB with the launcher (2026-11-28).** underrail.exe is large-address-aware (up to 4 GB on 64-bit Windows); BepInEx's
  .NET Framework launcher, whose process hosts the game, is not, so the game had 2 GB: big zones (Core City, a campaign
  with large art) failed with OutOfMemoryException ("Zone transition failed", the game exits). The installers set the
  flag on the launcher (`Set-LauncherLargeAddressAware`, original kept as `.before-campaigns`).

- A placed NPC's dialog aspect must be keyed by its base type `AEA3` (see Character definitions), with `LCAEA:ACBQA` on.
- Dialog files must be uncompressed (see Dialog model). Zones, layers and most other files may be gzipped.
- A script trigger that runs once switches off after its first job list: its leave jobs never run (see Script triggers).
- Quest and dialog experience grow 1% per Intelligence point above 4 (classic); dialog experience is classic only.
- A savegame keeps its own copy of every visited zone's layer: NPCs and objects placed later appear only in zones the save
  hasn't visited (test with a new zone or an older save).
- `window.ps1 title:Underrail` also matches a terminal whose title contains "Underrail": target the game by its process,
  `BepInEx.NET.Framework.Launcher`. The game can't start while the screen is locked or asleep ("Unable to create the
  graphics device").

### Offline tile registration

An area's add method registers the entity on its tiles only in a running game: the entity computes its tiles through
`Zone.Playfield.Schema` (`bnx`), which is null offline. `Entities.Add` therefore registers placed entities itself: tiles from
`(int)(L + 0.05)` to `(int)(L + S − 0.05 − 1e-5)` on each axis (0.05 = the schema's collision padding, `CS1:P`), applied through the
entity's private `(CollectionDelta<tile>, bool)` update with the game's `GetDelta`. Without it, placed walls and rocks wouldn't block.

### Rotation

Sprites are pre-rendered isometric pictures, so nothing can be rotated freely. What exists:
- Walls choose their frame from their neighbours, so rotating a group of walls means moving them and letting them reconnect.
- Many objects have their orientations as frames of one model (the frame grid `MU:MS`), stepped with F in the editor; others
  have separate models per orientation (`DoorH` / `DoorV`). Which frame is which orientation is not recorded anywhere.
- The game's sprite drawing passes `SpriteEffects.None`; there is no mirror flag in the data.

### Custom art

What the game needs for a new sprite, and where it comes from:
- a texture: `.xnb` (XNA 4.0 Texture2D; uncompressed Color format is enough), loaded by the content manager (`ewl`) by path
  below `data`;
- a sprite model `.mu` (texture path, frame size, origin, anchor, frame grid) in `data\Meta\Materialization\Locale`; the model
  library (`dbn`) scans that folder once at start-up;
- a blueprint `.upeb` for the editor's palette; the game never reads blueprints at run time (placed entities are saved whole).
Built (asset studio, `CampaignAssets`), with two more plugin patches:
- The model library (`dbn`) is a sealed class with a constructor `(string folder)` that scans `*.mu` and `*.mux` into a private
  `Dictionary<string, MU>` keyed by the lower-case path below the folder without extension. A constructor postfix adds the
  campaigns' `.mu` files (`.mux` complexes not yet).
- Textures: models name them by path below `data` (`MU:T`); the resource manager (`a4q.GetResource`, cached) calls
  `ContentManager.Load` → `ReadAsset` → the virtual `OpenStream(assetName)`, which opens `<content root>\<asset>.xnb`. The content
  root is `Data` (or the master config's). A prefix on XNA's `ContentManager.OpenStream` serves a campaign's `data\<asset>.xnb`.
- The game's `.xnb` files are XNA 4.0, Reach profile (so at most 2048 px a side), LZX-compressed. Writing uncompressed
  `SurfaceFormat.Color` works for the reader; the game draws with `BlendState.AlphaBlend`, so pixels are premultiplied.
- `MU`: `N` name (null in single files), `T` texture, `S` frame size, `P` 1-px padding around frames (source = `UO + p +
  frame·(S + 2p)`; no game model uses it), `UO` origin in the texture, `TO` anchor, `MS` last frame index. Many models share a
  sheet texture with different `UO` (ClassicRock: `Locale\Objects\Natural\Cave` at 96, 282).
- `TO` is where the anchor tile's 96×48 box sits inside a frame: the sprite's top-left = the box's top-left − `TO`. ClassicRock
  (96×132) has 0, 84; floors (96×48, 10×2 variants) 0, 0; walls (96×150, 6×3 frames) 0, 102.
- Blueprints (`EB`, gzipped): `EB:N` name, `EB:GC` GeneralEntityCategory (Terrain, Wall, Door, Object, Creature, Miscellaneous),
  `EB:SC` subcategory, `EB:T` template, `EB:P1` a `PropertyCollection` (real name). The templates (`c90`) read text properties
  as strings (`Model`, `Size` "x,y,z", `TileFormationModifiers` "0, 1, 2, 17", `FineSize`, `Color`, `Frame`...) and others only
  as typed values (`IsGround`, `IsFloor` bool; `VisualPriority` int): `GetPrimitivePropertyValue<T>` is `value is T`.
- Verified in the game (2026-10-30): a campaign's `.mu` and `.xnb` load through the two patches ("Added N campaign sprite
  models", "Loading …\Custom\…\pillar.xnb"); the sprites are lit, shadowed and ordered like the game's own.
- Animation (241 game blueprints, e.g. effects\citysmokex, caustics_floor): `SimpleType` = `SimpleAnimation` makes the sprite
  aspect an animated one (`SAEA`, class `etz`). Frame index = `AnimationStart` + ((zone time [+ random offset if
  `OffsetAnimation`]) mod (`TotalSteps` × `StepDuration` ms)) / `StepDuration` × `StepChange`, along the row of `Frame`'s y;
  with `FrameWrap` = n it continues on the next row every n frames. Typical: 7–25 steps of 150 ms.
- Wall joining (`a9g`, the `WEA` aspect, public `void(bool)`): neighbours N (y−1, screen ↗), S (y+1, ↙), W (x−1, ↖), E (x+1, ↘)
  that are walls of the same `AutoWallCategory` (the model name) pick the frame: none (0,0); W/E/W+E (1,0); N/S/N+S (2,0);
  E+S (3,0); W+S (4,0); E+N (5,0); W+N (0,1); E+N+S (1,1); W+N+S (2,1); W+E+N (3,1); W+E+S (4,1); all (5,1). Row 2 is never
  picked automatically: 6 × 2 frames are enough.
- Floors don't vary by themselves: each placed floor keeps its frame (`SEA:F`); the game's editor stepped through variants by
  hand (the floor aspect `FEA` cycles a 9 × 3 grid). Floor tile edges: hard alpha, row y of the top half 4(y + 1) px wide,
  mirrored below (CaveLux has two hand-drawn exceptions).

### Blocking: tile formation

Sprites don't block; data does. Every entity has `TileFormationModifiers` (`E4:TFM`, a capability set `CS`: a list of byte
codes kept as a bitmask, bit = 1 << code). A tile's `Formation` is the union of the modifiers of the entities on it. Blueprints set
the modifiers through the parameter `TileFormationModifiers` (e.g. ClassicRock: `"1"`), applied by the templates (`c90`).

| Codes on Junkyard's entities | |
|---|---|
| none | floors, decorations, creatures |
| 0, 1, 2, 17 | walls |
| 1 | rocks |
| 1, 6 | water floor |
| 0, 1, 2 / 1, 2 | some objects |

What the code tests (names were obfuscated away, so the meanings come from the uses):
- `4L` (code 2): "not penetrable": spot-targeting spells skip such tiles, a script only drops rock piles on tiles without it.
- `131072L` (code 17) or a tile with no entity at all: the pathfinder's worst cost (`cn9`), i.e. not walkable.
- `1L` (code 0): checked in a ray pass (`e37`); on walls but not rocks, so most likely blocks sight.
- Movement (`mv`, `ddi`): a tile stops a walker if it has `4L` (code 2), `32L` (code 5), or `2L` (code 1, an obstacle) without
  `128L` (code 7). So rocks (code 1) block walking though not the pathfinder's worst cost. `ZoneCheck.BlocksWalking` has the rule.
- Waypoints off the floor exist in the game's zones (cc10's `guard_gene`, cc1's `test1`): scripts walk people in from there,
  so only waypoints that exits arrive at are worth a warning.
- `16384L` (14) hurts unless bio-resistant; `1024L`, `2048L`, `8192L`, `512L`, `4194304L` are other tile effects (`ale`, the creature's tile reactions).

Walls pick their frame from their neighbours: the wall aspect (`WEA`) has a public `void (bool)` that looks at the four
neighbour tiles for walls of the same model and sets the frame (18 frames, 6×3).

### Logic without code

| Kind | Root class | Count | Examples |
|---|---|---|---|
| Triggers | `T` (`ya`) | 64 | `ZTT` zone transition, `JTR` (conditions + jobs), `SQT` quest |
| Conditions | `C` (`dnh`) | 99 | `BC` bool variable, `ICC` int compare, `PHF` has feat |
| Actions | `BA` (`esc`) | 54 | `SBFV` set bool, `EJA` run job |
| Jobs | `J1` (`cze`) | 597 | `XJL` named script hook `[ayh("NAME")]` |

Dialogs and triggers share these. Game variables are `context.<name>`, saved globally.

## Adding code

The type resolver (`e6e`, "RootPathAssemblyResolver") can scan a folder for `*.dll` and register their tagged types.
The game turns that off: `enu : tb` calls `base(true)`, which only scans `underrail.exe`. So the game loads no plugins, and data
files can only name types from `underrail.exe`.

What code would hook into:
- Script hooks: `ea5` collects public methods with `[ayh("NAME")]` on `[euj]` classes, from the resolver's type list. Dialogs and
  triggers call them by name (job `XJL`).
- Zone patches: `ars` collects `fg` subclasses with `[bmq(version, maxVersion, zoneName, ...)]`, run when a zone loads.
- Data types: any class with `[eiz("TAG")]` in the resolver's list can appear in data files.

All three read the resolver's type list. A launcher that loads `underrail.exe`, adds a mod assembly's types to that list
(or switches the resolver to folder scan), then runs the game, would make mod hooks, zone patches and new data types work
without editing `underrail.exe`. Not tried yet.

**The campaign plugin** (`src/Underrail.Campaign.Plugin`) runs on the installed `underrail.exe` under BepInEx and patches,
by signature: the zone loader (static `Z (string)` on `Z`), the layer loader (static `ZL (string)` on `ZL`), the save store import,
the dialog loader and the world loader. Verified on 1.3.1.2: all five resolve to exactly one method, and in the game a campaign zone, its layer (imported into the
save's store on first entry), its locale definition, a changed game zone and a new dialog all load from the campaign folder.

**BepInEx.** The author's [developer-console mod](https://github.com/klowd92/underrail_developers_console) already runs Underrail
under the BepInEx 6.0.0 .NET Framework launcher with Harmony, so that launcher does the loading. That mod's entrypoint
(`BepInEx.cfg`, `[Preloader.Entrypoint]`) is a bundled de4dot-renamed copy of 1.3.0.17, and its patches use de4dot names (`GClass3289`).
The campaign plugin should instead run the installed `underrail.exe` and find patch targets through stable handles (tags,
serialization keys, real names, IL patterns, as the save editor's Core does), so it works on the current build and survives updates.
