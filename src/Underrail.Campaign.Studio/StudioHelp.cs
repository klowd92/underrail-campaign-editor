namespace Underrail.Campaign.Studio
{
    /// <summary>The studio's help pages (markup: see <see cref="UI.HelpWindow"/>).</summary>
    internal static class StudioHelp
    {
        public static readonly (string Icon, string Title, string Text)[] Pages =
        {
            ("", "Tutorial: your first object", @"
# Put your own picture into the game
This turns a PNG into an object you can place with the map editor and see in the game. About five minutes.

# 1. Draw it
1. Draw your object as the game sees things: from above at the isometric angle, a tile is a diamond 96 pixels wide and 48 high.
2. Save it as a PNG with a transparent background. Several frames (variants, or the object turned) go side by side in one picture, all the same size.
> The tile under a one-tile object fills the bottom 48 rows of a 96-pixel-wide frame. A frame can be taller than that (anything standing up) and wider (anything overhanging).

# 2. Import it
1. Press **Image** in the toolbar and pick your PNG.
2. Check the kind (**Object**), the name and the **Frames** (columns × rows the picture is cut into).
3. The preview shows it standing on a cave floor next to one of the game's barrels.

# 3. Stand it on its tile
1. The amber diamond is the tile it occupies (its **Size** in tiles). **Auto anchor** puts the lowest pixels of the picture on the diamond's bottom corner.
2. Drag the picture, or use the arrow keys, until its base sits right on the diamond.
3. Choose **What it blocks**: walk-through decoration, an obstacle like a rock, something solid, or a wall.

# 4. Save and use it
1. Press **Save** (Ctrl+S). The picture, its sprite definition and its palette item are written into your campaign.
2. In the map editor, the palette lists it under your campaign's name. Paint it into a zone and save the zone.
3. Start the game with **Launch UnderRail (with campaigns)**: the campaign plugin loads your sprites and pictures with the zone."),

            ("\uE8FD", "Recipes", @"
# Basics
- The game's camera looks down at the ground at a fixed angle: a square tile appears as a diamond **96 wide, 48 high** (2:1). Everything is drawn for that angle.
- A person stands about one tile wide and 100 pixels tall. The game's walls are 96×150 frames: the tile's diamond at the bottom, 102 pixels of wall above.
- Pictures: PNG with transparency, at most 2048×2048. Several frames go side by side in one picture, all the same size.

# Pictures from image generators
- They rarely keep the size you ask for, add margins, and draw top-down when asked for ""isometric"". **Trim margins** (offered on import) crops black, white or transparent borders; then judge the picture by what it shows:
- Seen from straight above → a texture (**Make isometric floor tiles**) or an area (**Make an area**): the studio turns it to the game's angle.
- Already diamonds of 2:1 → used as they are, if each is exactly 96×48. Ask for a transparent background.

# Floor variants or a block?
Frames of a floor are **versions of one tile** (painting picks one at random), unless **Place the frames together as a block** is ticked: then one click places them all, frame (column, row) on tile (x, y). On screen a row of tiles runs diagonally ↘.

# Floor from a repeating texture (cobblestone, grass, metal)
1. A square, top-down, seamless picture, 128×128 to 256×256 (bigger works, but shrinks to 96 across).
2. **Image**: it comes in as a Floor. **Make isometric floor tiles**: one 96×48 tile.
3. Variants: squares side by side (4 × 256×256 = 1024×256, Squares 4 × 1). Painting mixes them (Mix floors in the map editor).
> Prompt: a seamless, tileable texture of mossy cobblestone, seen from straight above, even soft lighting, no perspective, no shadows, square, 256×256 pixels, PNG.

# Floor from a picture of a whole area (an island, a path, a courtyard)
1. A top-down picture; empty parts transparent. About 100–150 picture pixels per tile: 1024×1024 over 8 × 8 tiles.
2. **Image**, **Floor**, set the tiles (8 × 8) and how full a tile must be to be kept (50%), optionally fill empty parts with the preview floor, **Make an area**.
3. In the map editor one click places the whole block (top-left corner at the cursor), each tile with its part.
> Prompt: a top-down map of a small grassy island with a dirt path and a few bushes, seen from straight above, no perspective, transparent background around the island, 1024×1024 pixels, PNG with transparency.
> Things drawn from above (plants, rocks) look flat at the game's angle: keep them for the ground, make tall things objects.

# Floor drawn for the game's angle
96×48 diamonds side by side, transparent corners: 960×48 = 10 variants. Imported as a floor, no conversion.

# One-tile object (crate, plant, terminal)
1. 96 wide, as tall as it stands: 96×120 waist-high, 96×160 a tall cabinet. Its tile is the bottom 48 rows.
2. **Image**, **Object**, **Auto anchor**, drag it onto the amber diamond. Blocks: Obstacle.
3. Turned versions side by side (4 × 96×120 = 384×120, Frames 4 × 1): F turns it in the map editor.
> Prompt: a rusty metal crate as a game sprite in isometric 2:1 view (seen from above at an angle, edges at 26.6°), whole object visible, its base on a 96×48 diamond at the bottom, transparent background, 96×120 pixels, PNG with transparency.

# Big object (a car 2 × 4 tiles, a train carriage 2 × 8)
1. One frame of the whole thing. The footprint's width on screen is (x tiles + y tiles) × 48: a 2 × 4 car 288 px, a 2 × 8 carriage 480. Add overhang and height: 300×260, 500×340.
2. **Image**, **Object**, Size 2 × 4 (or 2 × 8), **Auto anchor**, drag onto the amber footprint. Blocks: Solid.
> Size decides what it covers and blocks, not the picture: a picture may overhang its tiles (a tree's crown).

# Animation (fire, smoke, a blinking light)
1. Frames side by side, same size: 8 × 96×128 = 768×128.
2. **Image**, **Object**, Frames 8 × 1, **Animated**, 100–150 ms per frame. Blocks: Nothing.
> Prompt: a sprite sheet of a small campfire flame, 8 animation frames side by side in one row, each 96×128 pixels, isometric 2:1 view, transparent background, total 768×128 pixels, PNG with transparency.

# Wall, drawn yourself
1. A picture of 6 × 2 frames of 96×150 = **576×300** (a third row of variants, 576×450, is optional). Each frame: the tile's diamond in the bottom 48 rows, the wall standing on it, 102 px tall.
2. The frames, by which neighbours the wall has (on screen: ↖ ↗ ↙ ↘ are the four sides of the tile):
- Row 1: **1** alone (a post) · **2** a run ↖↘ (and its ends) · **3** a run ↗↙ (and its ends) · **4** top corner ↙↘ · **5** right corner ↖↙ · **6** left corner ↗↘
- Row 2: **1** bottom corner ↖↗ · **2** T ↗↙↘ · **3** T ↖↗↙ · **4** T ↖↗↘ · **5** T ↖↙↘ · **6** crossing, all four
3. **Image**, **Wall**: frames and anchor (0, 102) are set for you. Blocks: Wall. The preview builds a room to check every join.
> Easier: **Game sprite**, Walls\CaveLux, **Export picture…**: a game wall set to paint over, frames already in place.
> Image generators rarely keep 12 exact frames: generate a wall texture (seen from the front, seamless, 256×256) and paint it over the exported game wall set instead.

# Walk-through rock, bigger crate
**Game sprite**, pick it (Objects\Natural\ClassicRock), set Size and What it blocks. Only the palette item is written.

# Not yet
NPCs and walking creatures (animations in 8 directions) come with the NPC editor."),

            ("", "Kinds of items", @"
# Frames
A frame is one picture of the item. A picture can hold several frames side by side (and in rows), all the same size; the studio cuts it by **Frames** (columns × rows). What the frames mean depends on the kind: variants or orientations of an object, steps of an animation, variants of a floor, the joins of a wall.

# Object
Scenery standing on one tile or more. **Size** is the number of tiles along x (towards the bottom right) and y (towards the bottom left), and the height. Frames are variants or orientations: in the map editor F steps through them.
- **Lies flat on the floor**: rugs, puddles, debris; drawn under people's feet.
- **Draw order**: among things on the same spot, a higher number is drawn on top. Leave it empty for the game's default.

# Floor
A floor tile: every frame is 96×48 pixels, a diamond filling the frame. Each frame is a variant; painting picks among them, so make their edges match. The preview lays them side by side to show the seams.

# Wall
Why not one picture, like a floor? A wall stands up (96×150), and how it looks depends on its neighbours: a straight piece, an end, a corner, a T and a crossing show different faces. So a wall set is 12 frames (6 × 2), one per kind of join, which each placed wall picks by itself; an optional third row holds variants you pick by hand (F). Recipes shows which frame is which.

A single block that stops people (a pillar, a fence post) is simply an **Object** that blocks as a Wall.

# From a game sprite
**Game sprite** makes a palette item that uses one of the game's own sprites with your own name and rules: a rock you can walk through, a wall picture that blocks, a bigger footprint. Nothing is copied; only the palette item is written."),

            ("", "Anchors and frames", @"
# Frames
The picture is cut into **columns × rows** frames of equal size; the picture's width and height must divide evenly. The game's graphics allow pictures up to 2048×2048 pixels.

# Anchor
The anchor says where the tile is inside a frame: the top-left corner of the tile's 96×48 box (the dashed rectangle in the preview), in pixels from the frame's top-left.
- A one-tile object 96×132 pixels whose tile is its bottom 48 rows has the anchor 0, 84. That's the game's classic rock.
- Floors always have 0, 0. The game's walls are 96×150 frames with the anchor 0, 102.
- Dragging the picture right makes the anchor's x smaller: the picture moves, the tile stays.
- Drag the picture in the big preview; the frame strip at the bottom only picks which frame the preview shows.

# Big objects
For an object of 2×2 tiles, the footprint is a larger diamond whose top corner is the anchor tile's top corner. **Auto anchor** centres the picture over the whole footprint."),

            ("", "What blocks", @"
# Tile formation codes
Pictures don't block anything; each item brings codes that the game adds to the tiles it covers.
- **1** obstacle: nobody walks through (rocks). Code 7 on the same tile lifts it.
- **2** solid: blocks walking, and spells aimed at a spot can't land there.
- **0** blocks sight. **17** the pathfinder treats the tile as impassable.
- Walls have 0, 1, 2, 17. Water floors have 1 and 6. Floors and decorations have none.
A tile with no floor at all can't be walked on either."),

            ("", "Files", @"
# Many pictures at once
ART-GUIDE.md (in the editor's source folder) lists every rule on one page, for you or an AI agent, and describes a manifest file that imports a whole set of pictures in one go: ctool import <campaign folder> <manifest.json>.

# Where things go
Everything is written into the campaign folder, never into the game's:
- data\Locale\Custom\<campaign>\<id>.xnb: the picture, as the game's texture format.
- data\Meta\Materialization\Locale\Custom\<campaign>\<id>.mu: the sprite definition (picture, frame size, frames, anchor).
- data\Meta\Playfield\Blueprints\Locale\Custom\<campaign>\<id>.upeb: the palette item (name, kind, size, codes).
The campaign plugin adds the campaign's sprite definitions and pictures to the game's when the game starts with the campaigns shortcut.

# The file id
An item's id is fixed once saved: zones refer to its sprite by this name, so renaming would leave placed copies without a picture. **Copy** makes a new item from it with another id.

# Changing an item later
Zones store a copy of each placed thing with its sprite's name. Changing the picture or the anchor shows everywhere it is placed; changing the size or what it blocks only affects copies placed afterwards.
> Restart the game after changing a picture: the game reads sprite definitions once at start.

# Keys
Ctrl+S | save the item
Arrow keys | move the picture one pixel on its tile
F / Shift+F | next / previous frame
Mouse wheel | zoom the preview
F1 | this help"),

            ("\uE90F", "Inventory items", @"
# New weapons, armor and other things to carry
**Inventory** in the toolbar opens the Items window (also in the NPC studio and the map editor). These are things in the player's inventory, not palette items.

# Make one
1. Find the game item yours should be like: a baseball bat like the Steel Crowbar (club swings), a flamer like a machine gun, goggles like the Nightvision Goggles.
2. Press **New item like this** and give it an id (letters, digits, _): its file is data\Rules\Items\Custom\<campaign>\<id>.item, its code <campaign>_<id>.
3. Change the name, description, level, value and weight; for weapons the damage (one or more types), action points, critical chance and damage, strength, precision, range, bursts, magazine and on-hit effects.
4. **Icon from a picture…**: a PNG about 32×32 with a transparent background; it is fitted into the game's 33×33 icon.
5. **Save**. It is in every item list (★): sell it in a store, put it in an NPC's gear or a container, give it from a dialog or trigger.
> What it is like stays: its kind, how characters swing or fire it, its sounds and its slot.

# Armor and effects
- Armor (vests, helmets, goggles, boots, belts): **resistances** per damage type (a threshold taken off each hit, then a percent of the rest), the **armor penalty** and the **strength** needed.
- **When equipped**: what wearing or holding it does, in the game's own words (Night Vision, Perception increased by 2...). **Add effect** offers the 85 kinds the game's items use; change the numbers after adding. Skill and attribute names are the game's (Guns, Perception).
- **When used**: a buff (a status effect with effects, for some minutes or until switched off) or a vehicle key (the rider takes another look, gets the riding effects, uses up fuel; using it again gets off). Uses that travel, give items or set variables are written in the campaign description. These need the campaign plugin, which players install with the campaign.
- **Abilities**: what the player can use while it is equipped: a weapon's special attack (Chainsaw, cleave), a device's use. Creatures' abilities (the robots' Flamethrower) are offered too: try them in the game.
> Saves keep an item's file path: players need the campaign installed, and renaming the campaign folder breaks its items."),
        };
    }
}
