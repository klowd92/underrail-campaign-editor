using System.Windows;

namespace Underrail.Campaign.Editor
{
    /// <summary>The editor's help: a tutorial and reference pages (markup: see <see cref="UI.HelpWindow"/>).</summary>
    internal static class HelpWindow
    {
        private static readonly (string Icon, string Title, string Text)[] Pages =
        {
            ("", "Tutorial: your first zone", @"
# Build a small zone and walk into it in the game
This makes a cave room, links it to Core City and back, and plays it. About ten minutes.
> Nothing you do here changes the game's own files. Everything is saved into your campaign folder, which the game loads only when started with the **Launch UnderRail (with campaigns)** shortcut.

# 1. Pick a campaign folder
1. Open the **Zones** tab on the left. The **Campaign folder** box at the top is where saving writes.
2. Keep the default (a folder in <game>\Campaigns) or press the folder button to choose another one in <game>\Campaigns.

# 2. Make a blank zone
1. Press **New** in the toolbar.
2. Zone name: a file name without spaces, e.g. my_cave. Display name: what the player sees, e.g. Hidden Cave.
3. Size: 20 × 20 is a good start. Floor: floor\cavelux (cave rock).
4. Copy lighting from: a zone that looks like what you want, e.g. jyt1 (a cave) or cc7 (Core City). Without lighting a zone is pitch black in the game.
5. Press **Create**. The zone appears with a blue waypoint **Start** in the middle.

# 3. Paint walls and objects
1. Open the **Palette** tab. Pick the category **walls**, type cavelux in the search box and click **Cave Lux**. The **Paint** tool switches on.
2. Drag along the edge of the room. With **Join walls** on, corners and ends shape themselves.
3. Pick **objects**, search rock, click a rock and click on the floor to drop it. Rocks block movement; the inspector shows what blocks (tile formation).
4. Click the picked item again (or right-click it, or press Esc) to put it down. Ctrl+Z undoes anything.

# 4. Add an arrival point
1. Choose the **Waypoint** tool and click a free tile near the room's west side.
2. In the inspector on the right, name it **FromCity** and press Enter. Exits from other zones will arrive here.

# 5. Add the way out
1. Choose the **Exit** tool and drag a rectangle of tiles at the room's west edge (1 tile wide, 3 long).
2. In the inspector: Zone **cc10** (Core City's square), Waypoint **FromHideout** (or any waypoint the list offers), then **Apply destination**.
3. Press **Save** (Ctrl+S). The zone, its NPC layer and its locale definition (the game's registry of zones) are written to the campaign.
4. If the check finds something wrong (say, the exit covers only walls), the **Problems** tab opens; click a problem to go to it.

# 6. Add the way in
1. In the **Zones** tab, double-click **cc10**.
2. With the **Exit** tool, drag a rectangle on free floor (not over walls), e.g. next to the caged pit in the middle of the square.
3. Zone: your zone's name, Waypoint: **FromCity**, **Apply destination**, **Save**. This saves a campaign copy of cc10; the game's own file stays as it is.

# 7. Play it
1. Start the game with **Launch UnderRail (with campaigns)** in the game folder.
2. Load a save, go to Core City's square and step into your exit.
3. If something doesn't load, <game>\BepInEx\LogOutput.log lists every campaign file the game read."),

            ("", "Tools", @"
# Select (S)
Click anything to inspect it in the panel on the right. NPCs and creatures are picked by the tile they stand on.
- Drag to move it; arrow keys move one tile; PageUp / PageDown change the height.
- F / Shift+F step through the sprite's frames (rotations and variants of the same object).
- Alt+click picks an exit, script trigger or waypoint on that tile; Alt+click again cycles through overlapping ones.
- Click the same spot again to pick the next thing down: a lamp, then the table under it, then the rug, then the floor (the status bar says how many are there). Dragging still moves what is selected.
- Delete removes the selection.

# Paint (P)
Pick something in the Palette tab, then click or drag on the map.
- Floors replace the floor under them, so you can repaint a room.
- Walls join their neighbours when **Join walls** is on.
- NPCs, containers, doors and usable objects go into the zone's NPC layer (_L1.uzl), the rest into the zone itself (.uz), as in the game's zones.

# NPCs on the map
Select a placed NPC (click its tile). The inspector's **NPC** section changes its **dialog** and its **store** (a merchant) right there: type or pick, then **Set**; empty removes it. The NPC studio still sets what new placements get. A savegame that has been in the zone keeps its NPCs as they were.
**Patrol**: add two or more waypoints of the zone (make them with the Waypoint tool); the NPC walks between them in order, then starts again, waiting at each (the game's usual: 10 seconds) and turning to the waypoint's facing. The route shows on the map, numbered, while the NPC is selected. People made from the game's humans patrol; many animals don't (the inspector says so).

# Doors and containers
Select a door or a container (Paint puts one down: the palette's door and container items; some crates are only scenery). The inspector shows:
- **Owner**: tick **Owned**, then add protector factions (or NPC character ids). Owners and protectors may use it; for anyone else it is theft (the game's red cursor), and the protectors react as you choose: those in the area who see it turn hostile (the game's usual), every protector in the zone, the whole faction, or nobody.
- **Lock**: locked or not, mechanical (Lockpicking) or electronic (Hacking), the skill needed (the game's locks: 0 to about 150), whether it can be picked at all, a key (any item: give it to the player with a dialog, a trigger or another container), and jobs when unlocked.
- **Contents** (containers): items to put in or take out.
- **Random loot** (containers): items the game rolls the first time the container is opened, different in each playthrough: a kind (Medical, Firearms, Ammo, Food, Trash...), how many, their item levels and a chance.
- **When opened / closed, do**: the same jobs as triggers (set variables, start a dialog, give items, quests, travel).
- **Sounds** when opened and closed (MetalDoorOpen, DeskDrawerOpen...).
Pair an owned room with a guarded area (Trigger tool) to make the room itself off limits.

# Clickable objects
Any plain object (crates, a ladder, a door picture, a lever) can become something the player clicks, like cc22's **Climb up** crates: select it and press **Make it usable**. Then:
- **Name** (the field at the top) is the text shown on hover: ""Climb up"".
- **Cursor**: a hand, the zone change cursor or an eye; **Used from**: the sides the player stands on.
- **When used, do**: the same jobs as triggers. To another zone: ""take them to a zone"" with its waypoint.
The object moves into the zone's layer, as the game keeps its usable things.

# Hatches
A hatch in the floor: **Go Down** takes the player to a waypoint, in another zone or in this one (a cellar, a shaft). Paint the palette's **Metal Trap Door** (doors), select it and press **Make it a hatch**; then pick the zone (empty: this zone) and the waypoint in the inspector. Closed hatches are opened first; a hatch can be locked or owned like a door. Keep hatches 3 or more tiles from walls on their south and east (toward the bottom of the screen): a wall right in front hides the flat hatch in the game. The zone check reports hatches that lead nowhere or hide behind a wall.
Every change can be undone. A savegame keeps its own copy of a zone's layer once visited: test with a zone the save hasn't seen.

# Erase (E)
Click or drag: removes the topmost thing under the cursor. Floors go last.

# Exit (X)
Drag a rectangle of tiles. Then choose the destination zone and waypoint in the inspector and press **Apply destination**.
- Shift+arrows resize the selected exit, arrows move it.
- The destination needs a locale definition: zones of the game have one, zones saved with this editor get one.

# Trigger (T)
Drag a rectangle where something should happen. In the inspector:
- **When**: every time, or only the first time; only the player, or anyone walking in.
- **Only if**: requirements, like a dialog's: a yes/no or number variable, the player's skill or attribute, an item. All of them, or any one.
- **When entered / when left, do**: set yes/no or number variables (the same context.<name> variables dialogs use), start a dialog with an NPC placed in this area, start, complete or fail a quest (your own: **Quests** on the toolbar; the zone check reports unknown quest names).
- A trigger that runs only the first time switches itself off as soon as it has done something: with jobs on entering, its jobs on leaving never run. Tick **Every time** for leave jobs (the zone check warns).
- The game's own triggers show their jobs in words where known (roofs hiding, scripts, cutscenes) and keep them.
> Example: a trigger at a door, only the first time, if context.marta_met is no: start dialog <campaign>\marta with Marta. She calls out as the player arrives.
- **Make it a guarded area instead** (for a new, empty trigger): when the player is inside, every NPC of the guard factions you add who sees them turns hostile, like Core City's restricted rooms. Add the guard factions in the inspector; the player is the intruder. Every time, or only the first time; optionally only guards within some tiles.

# Waypoint (W)
Click a tile to add a named spot; name it and set its facing in the inspector. Exits arrive at waypoints by name.

# Check
The zone check runs by itself after each change and after saving; the **Check** button runs it and opens the **Problems** tab.
Click a problem to go to it; the map marks problem tiles with a dashed red (error) or orange (warning) diamond.
- Errors: exits that lead nowhere, to a zone or waypoint that doesn't exist, or to a zone without a locale definition; two waypoints with the same name; exits or waypoints outside the area; exits of your other zones arriving at a waypoint this zone lacks.
- Warnings: exits covering only tiles nobody can walk on, arrival waypoints inside a wall or off the floor, things outside the area, a zone without a locale definition (other zones can't lead to it). Some of the game's own zones have a stray tile just outside their area (cc22 at 50,37): a leftover, harmless there; in your zones, erase them.

# Package (toolbar)
One zip for players: your campaign, the campaign loader, BepInEx and Install.cmd. Players need only their own game: they unzip it, double-click Install.cmd (it finds the game, sets up BepInEx and copies everything in) and start the game with **Launch UnderRail (with campaigns)**.
1. **Built on**: tick the other campaigns yours uses (their zones, locales, quests, dialogs or stores); players install those too.
2. **Check** lists what won't work for players: files the game can't read, paths from your PC, zone check errors, dialogs naming quests or zones that don't exist, NPCs without their dialog, store or definition. Copies of the game's zones are listed too.
3. **Package…** asks where to save the zip. Save the open zone first: the package holds the saved files."),

            ("", "The map: what things are", @"
# Markers
- **Exit** (green): stepping into it takes the player to a waypoint in another zone. The label shows where it leads.
- **Trigger** (yellow): does something when someone is inside. The label shows its name and kind. Script triggers (runs jobs) you can make and edit with the Trigger tool. The game's other kinds were made with its own editor: you can move, resize, rename or delete them, and the inspector says what they do:
  - **guarded area**: when the player is inside, NPCs of the listed factions who see them turn hostile;
  - **random event**: the game can stage a random event there;
  - other kinds: their settings as the game saves them.
- **Waypoint** (blue): a named spot. It never triggers anything. Exits arrive at waypoints, NPCs patrol between them, scripts move people to them. Waypoints named with long codes are the original editor's patrol points and aren't labelled. The inspector lists who uses a waypoint: NPCs whose patrol route passes it, and exits that arrive there.

# Seeing through crowded maps
The game has no drawing layers. It draws the floors, then ground things (rugs, hatches, decals), then everything else from the back of the screen to the front: what stands nearer the bottom of the screen hides what stands behind it. A wall hides the desk north or west of it; the desk hides the rug.
- **Walls** (V): as in the game, **see-through**, or **cut-away** (walls in front of the tile under the mouse open up). See-through and cut-away walls let clicks go through to what lies behind them.
- **Show**: hide floors, ground things, walls, objects or creatures. Hidden things can't be clicked or erased.
- Click the same spot again to pick through the stack (Select). The ON THIS TILE list names everything on a tile.
Only the editor's view changes; the zone is saved as it is, and the game draws it as always. The zone check notes a container, usable object or NPC who talks that walls hide almost completely (90% or more), unless a trigger hides those walls when the player walks in, as the game does with a building's front walls and roof. The game's own zones have containers that far behind walls, so it's a note to check in play, not an error.

# Sprites the game doesn't show
- **Meta tiles** (grey with a red edge, Floor\MetaTiles): the game's editor marks tiles nobody can walk on but you see through, to the building under a bridge or to black at the map's edge. The game doesn't draw them, so the editor hides them too; **View → Hidden** shows them. An erased tile (no floor at all) can't be walked on either; keep the meta tiles in zones copied from the game.
- **Composites**: several sprites placed as one thing (a building's shadow and walls seen from above, things on a desk). They move and erase as one; the inspector lists their sprites.

# Zone and layer
A zone is two files: the zone itself (.uz: floors, walls, scenery, exits, waypoints) and its layer (_L1.uzl: NPCs, doors, containers, lights).
The layer is copied into each savegame the first time the player enters, so later changes to a layer only show in saves that haven't been there yet. Changes to the zone itself show everywhere.

# What blocks movement
Floors and walls are both just pictures. What blocks is the **tile formation**: codes each object brings from its palette item. The inspector shows them.
- Walls: 0, 1, 2, 17. Rocks: 1. Water: 1, 6. Floors and decorations: none.
- A tile can't be walked on if it has code 1 (obstacle; code 7 lifts it), 2 (solid), 5 or 17, or no floor at all. Code 0 blocks sight.

# Areas
Some zones have several areas (floors of a building). Pick one in the toolbar's Area box."),

            ("", "Keyboard and mouse", @"
# Map
Mouse wheel | zoom around the cursor
Shift + wheel | scroll sideways
Right-drag | pan
Left click / drag | use the current tool

# Tools
S | Select
P | Paint
E | Erase
X | Exit
T | Trigger
W | Waypoint
V | walls: as in the game, see-through, cut away around the mouse
Esc | clear the selection and put down the palette item

# Selection
Arrow keys | move one tile (Shift: resize an exit)
PageUp / PageDown | raise / lower
F / Shift+F | next / previous sprite frame
Delete | remove
Click again (same spot) | the next thing down the stack
Alt + click | pick an exit, trigger or waypoint

# Files
Ctrl+O | open a zone
Ctrl+S | save into the campaign (then the zone check runs)
Ctrl+Z / Ctrl+Y | undo / redo (the tool stays on)
F1 | this help

# Toolbar
Undo, Redo, Save, Check... | also end the tool in use: back to Select
Out, In, Fit | zoom; the tool stays on"),

            ("", "Campaigns and files", @"
# Where things go
A campaign is a folder in <game>\Campaigns. Inside, data mirrors the game's data folder:
- data\Maps\Locale\Static\<zone>.uz and <zone>_L1.uzl: your zones, and your changed copies of game zones.
- data\Maps\World\campaign.world: the locale definitions of your new zones (name, ambience, music, level).
- data\Dialogs\...: dialogs.
The campaign plugin (BepInEx) loads these over the game's files when the game starts with the campaigns shortcut. The game's own files are never changed; deleting the campaign folder removes everything.

# Saves
Every file is written to a temporary file, read back with the game's own code, and only then put in place.
> A savegame made inside a campaign zone needs the campaign to load."),
        };

        public static void Show(Window owner) => UI.HelpWindow.Show(owner, "Help — Underrail Campaign Editor", Pages);
    }
}
