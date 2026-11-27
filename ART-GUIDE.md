# Art guide: pictures for Underrail campaigns

For artists and for AI agents making pictures for an Underrail campaign. It says what the game needs, exactly, and how pictures
become palette items, by hand in the **Underrail Asset Studio** or in one batch with `ctool import` and a manifest. Read it
whole before generating anything: most failures come from a wrong size, a wrong angle or a margin. How to word the requests
to an image AI (ChatGPT and the like): section 8.

## 1. The game's view

- The camera looks down at the ground at a fixed angle: **2:1 isometric** ("dimetric"). A square tile of ground appears as a
  diamond **96 pixels wide and 48 high**. Lines along the ground run at about 26.6° (2 pixels across for 1 down).
- Tile axes on screen: **x** runs down-right (↘), **y** runs down-left (↙). A row of tiles is a diagonal on screen.
- Scale: a person is about one tile wide and 100 pixels tall. A door is about 1 tile wide; a car about 2 × 4 tiles.
- Light comes from the scene, not the picture: draw neutral, even light, soft or no cast shadows (a small contact shadow is fine).
- Pictures: **PNG with transparency**, at most **2048 × 2048** (the game's graphics limit). Nothing outside the drawn thing:
  transparent background, no margins, no text, no frames or borders.

## 2. Frames

A picture can hold several **frames** (pictures of the same item) side by side and in rows, **all exactly the same size**,
with no gaps. The picture's width and height must divide evenly by the frame size. What frames mean depends on the kind:

| Kind | Frame size | Frames mean |
|---|---|---|
| Floor | exactly 96 × 48 (a diamond, transparent corners) | variants of one tile, or the tiles of a block |
| Wall | 96 × 150 | the 12 ways a wall joins its neighbours (map below) |
| Object | any (one tile: 96 wide) | variants, turned versions (F in the map editor), or animation steps |

## 3. Kinds and recipes

### Floor from a repeating texture
Draw a **square, top-down, seamless** texture (seen from straight above, no perspective). The studio turns each square 45°
and squashes it into **one** 96 × 48 diamond ("Make isometric floor tiles"; manifest `"convert": "texture"`). A diamond is a
ground square of only about 68 pixels a side, so **one square = one tile**: a big, detailed texture made into a single tile
becomes a flat smear (seen with a 1254 × 1254 sand picture). Aim for about **128 picture pixels per tile**:

- A large texture covering several tiles (best: it repeats every 8 tiles, not every tile): 1024 × 1024 = an 8 × 8 patch,
  cut into squares and placed together: `"squares": [8, 8], "block": true`. Say the patch's real size in the prompt
  (8 × 8 tiles, 8 × 8 meters, a person one tile wide) so ripples, pebbles and planks come out at their real size.
- Variants of one tile: 128 × 128 squares side by side, e.g. 4 × 128 = 512 × 128 (`"squares": [4, 1]`); painting mixes them.
  Each must tile with every other one, which generators rarely manage: prefer the patch.

> Prompt: a seamless, tileable texture of mossy cobblestone, seen from straight above, a patch of ground 8 × 8 meters
> (a person is 1 meter wide; draw the stones at that real size), even soft lighting, no perspective, no shadows,
> exactly 1024×1024 pixels, PNG.

### Floor from a picture of a whole area
A **top-down** picture of an area (an island, a courtyard, a road), empty parts transparent. It is spread over N × M tiles
(`"convert": "area"`, `"tiles": [8, 8]`); keep about **100–150 picture pixels per tile** (1024 × 1024 over 8 × 8 tiles).
Tiles less than half covered are left out (`"keep": 50`); `"fillWith": "floor\\cavelux"` paints a game floor under the empty
parts. The map editor places the whole block with one click. Things drawn from above (bushes, rocks) look flat: keep the
picture to ground; make standing things objects.

> Prompt: a top-down map of a small grassy island with a dirt path, seen from straight above, no perspective, transparent
> background around the island, 1024×1024 pixels, PNG with transparency.

### Floor already in the game's shape
96 × 48 diamonds with transparent corners, side by side: 960 × 48 = 10 variants. Used as they are (`"convert": "none"`).
The game's diamond, exactly (hard alpha): in row y (0..47) columns 48−h to 47+h inclusive are opaque, h = 2·(y+1) for
y < 24 and 2·(48−y) after. That is 2,400 pixels, a little more than half the frame: neighbouring tiles overlap by about a
pixel along their edges, so tiles that meet must be cut from **one** picture (painted separately, the overlap shows as lines).
Tile (x, y) of a block sits at ((x−y)·48, (x+y)·24) from tile (0, 0); an 8 × 8 patch assembled is one diamond 768 × 384,
and cutting it at those offsets gives the 768 × 384 sheet (frame column x, row y = tile (x, y)) for
`"frames": [8, 8], "block": true` (give `frames`, or a sheet whose edge frames are empty gets trimmed).
`"block": true` places them together (frame column/row = tile x/y) instead of as variants; fully transparent frames are
left out, so one painting can be split into two items that block differently (land with `"blocks": "nothing"`, sea with
`"blocks": [1, 6]`, the game's deep water codes). Up to 21 × 42 tiles per picture (2048 pixels).

### Object (one tile)
A frame **96 wide**, as tall as the thing stands (96 × 120 waist-high, 96 × 160 a cabinet). The tile under it is the bottom 48
rows: the object's base sits on a 96 × 48 diamond whose bottom corner is the frame's bottom centre. Turned versions side by
side (4 × 96 = 384 × 120, `"frames": [4, 1]`).

> Prompt: a rusty metal crate as a game sprite in isometric 2:1 view (seen from above at an angle), the whole object visible,
> its base on a 96×48 diamond at the bottom, transparent background, 96×120 pixels, PNG with transparency.

### Big object (several tiles)
Its footprint of X × Y tiles is a diamond (X + Y) × 48 pixels wide on screen: a 2 × 4 car is 288 wide, a 2 × 8 carriage 480.
Make the picture that wide plus overhang, as tall as it stands (300 × 260 for the car). Set `"size": [2, 4, 1]`. The size,
not the picture, decides what it covers and blocks: a picture may overhang (a tree's crown).

### Animation (fire, smoke, lights, a fan)
The steps side by side, same size: 8 × 96 × 128 = 768 × 128 (`"frames": [8, 1]`, `"animated": {"ms": 120}`). The game plays
them in a loop, row by row; 100–150 ms per step is what the game's own effects use.

> Prompt: a sprite sheet of a small fire burning in a metal barrel, 8 animation frames side by side in one row, each
> 96×128 pixels, isometric 2:1 view, transparent background, total 768×128 pixels, PNG with transparency.

### Wall set
**6 × 2 frames of 96 × 150 = 576 × 300** (an optional third row, 576 × 450, holds variants placed by hand). Each frame: the
tile's diamond in the bottom 48 rows, the wall standing on it, 102 pixels tall above the diamond's top. Each placed wall picks
its frame from its neighbours (↖ ↗ ↙ ↘ = the four sides of the tile on screen):

| | col 1 | col 2 | col 3 | col 4 | col 5 | col 6 |
|---|---|---|---|---|---|---|
| **row 1** | alone (a post) | run ↖↘ (and its ends) | run ↗↙ (and its ends) | top corner (↙↘) | right corner (↖↙) | left corner (↗↘) |
| **row 2** | bottom corner (↖↗) | T ↗↙↘ | T ↖↗↙ | T ↖↗↘ | T ↖↙↘ | crossing (all four) |

Image generators don't keep 12 exact frames: generate a seamless wall **texture** (seen from the front, 256 × 256) and paint
it over a game wall set exported by the studio (Game sprite → `Walls\CaveLux` → Export picture…), which has every frame in place.

### A game sprite with other rules
No picture: `"gameSprite": "Objects\\Natural\\ClassicRock"` with your own name, size and blocking.

## 4. What blocks

| `blocks` | Codes | Like |
|---|---|---|
| `nothing` | — | floors, rugs, decorations |
| `obstacle` | 1 | rocks: nobody walks through, you see and shoot past |
| `solid` | 1, 2 | machines: also stops spells aimed at a spot |
| `wall` | 0, 1, 2, 17 | walls: blocks walking and sight |

## 5. Checking a picture before import

- Its size is what you asked for (generators sometimes return another size, e.g. 1774 × 887 for "960 × 48", 1254 × 1254 for
  "1024 × 1024"): measure it. Off by a scale factor is fine to resize; a wrong shape or grid is not: ask again.
- Floors in the game's shape: every frame's alpha exactly the diamond above, only 0 or 255.
- Seamless: repeat it (2 × 2 squares, or patches at the block offsets) and look at the joins up close.
- Transparent background, no margins (single pictures are trimmed automatically; sheets of frames are not).
- Width and height divide exactly by the frame size; every frame the same size, the thing in the same place in each.
- Seen at the right angle: "from straight above" for floor textures and areas, 2:1 isometric for objects and walls.

## 6. Batch import (`ctool import`)

A **manifest** (JSON) lists the items; picture paths are relative to it. Run, from the game folder:

```
cd "<game folder>"          # ctool where prints it (Steam or GOG)
"%LOCALAPPDATA%\UnderrailCampaignEditor\ctool.exe" import "<game>\Campaigns\<campaign>" "C:\art\street\manifest.json"
```

It prints one line per item (`ok` with what it made, or `FAIL` with why) and writes a preview of each item, drawn as the game
would, to `previews\<id>.png` next to the manifest: **look at them** and fix what's wrong. Importing an id again replaces it.

```json
{ "items": [
  { "id": "cobble",     "name": "Cobblestone",  "kind": "floor",  "picture": "cobble.png", "convert": "texture" },
  { "id": "plaza",      "name": "Plaza",        "kind": "floor",  "picture": "plaza.png",  "convert": "area", "tiles": [8, 8], "keep": 50, "fillWith": "floor\\cavelux" },
  { "id": "crate",      "name": "Crate",        "kind": "object", "picture": "crate.png",  "blocks": "obstacle" },
  { "id": "car",        "name": "Parked car",   "kind": "object", "picture": "car.png",    "size": [2, 4, 1], "blocks": "solid" },
  { "id": "barrel_fire","name": "Burning barrel","kind": "object","picture": "fire.png",   "frames": [8, 1], "animated": { "ms": 120 }, "blocks": "obstacle" },
  { "id": "brick",      "name": "Brick wall",   "kind": "wall",   "picture": "brick.png" },
  { "id": "soft_rock",  "name": "Rock (walk-through)", "kind": "object", "gameSprite": "Objects\\Natural\\ClassicRock", "blocks": "nothing" }
] }
```

| Field | Meaning |
|---|---|
| `id` | file name: letters, digits, `_`, `-`; fixed once placed in zones |
| `name`, `group` | shown in the map editor's palette (group: a subcategory, default `Custom`) |
| `kind` | `object`, `floor` or `wall` |
| `picture` / `gameSprite` | the PNG, or one of the game's sprite models instead |
| `frames` | `[columns, rows]`; default 1 × 1 for objects, set for floors and walls |
| `convert` (floors) | `texture` (square top-down → diamonds), `area` (picture over `tiles`), `none` (already 96 × 48 diamonds) |
| `squares`, `tiles`, `keep`, `fillWith`, `block` | see Floors above |
| `size` | `[x, y, height]` in tiles (objects) |
| `anchor` | `"auto"` (default: lowest pixels on the footprint's bottom corner, centred) or `[x, y]`: the tile box's top-left inside a frame. Give it whenever a picture has a drawn shadow or anything else below the footprint, and set `"trim": false` |
| `blocks` | `nothing`, `obstacle`, `solid`, `wall`, or a list of codes |
| `animated` | `{ "ms": 120, "randomStart": true }` (objects) |
| `flat`, `drawOrder` | lies on the floor (drawn under people; `IsGround`); visual priority |
| `floor` | objects: drawn as part of the floor, under everything (`IsFloor`, like the game's large rugs and water). Use it for anything flat bigger than one tile (carpets, towels, a dance floor): a merely `flat` one can be drawn over a character standing at its far end (seen in the game) |
| `trim` | crop blank margins (default: single pictures only) |
| `previewFloor` | the floor the preview stands on (default `floor\cavelux`) |

## 7. For an AI agent building a map

1. List what the map needs: floors (textures or areas), walls, objects (static, big, animated). Reuse the game's palette where it
   fits: the map editor has 2,981 items; only make what's missing.
2. Generate pictures with the sizes and angles above; check them (section 5).
3. Write the manifest, run `ctool import`, look at every preview, fix and re-run.
4. In the map editor (Underrail Campaign Editor), the items are in the palette under the campaign's name: paint floors, walls and
   objects, add exits and waypoints, Save; the Problems tab lists what won't work. The tutorial (F1) shows the steps.
5. Start the game with "Launch UnderRail (with campaigns)"; restart it after changing pictures.

## 8. Prompting an image AI

Capable generators (ChatGPT, Ludo and the like on a paid plan) can follow an exact pixel specification, especially when they
use their own Python tool to cut and check the result. So:

1. **First ask for exactly what the game needs**, in its final format: the sizes, the diamond rule, the frame layout, as in
   the recipes above. Tell it to make the picture, then cut and check it with Python and report the checks. Tested: an 8 × 8
   sand patch came back pixel-exact (768 × 384 sheet and assembled patch, every diamond exact, seamless), ready to import.
2. **If that fails, ask for a general picture and reshape it here**: a top-down texture or area map for floors (resized,
   cut, `convert: texture` / `area`), an oversized sprite for objects (resized, trimmed, mirrored for the other facing).

Either way:

- **Give sizes in tiles and meters, not only pixels**: "a patch of 8 × 8 tiles (8 × 8 meters), a person is one tile wide and
  1.8 m tall"; for objects the footprint in tiles and the real height. Pixels alone leave the model to guess the scale of
  the details.
- Start with one message of rules (style, lighting, the kinds of pictures, the scale), then **one picture per message**,
  naming the file it should be saved as. Ask for a ZIP when there is more than one file.
- Ask for what the game draws itself to be left out: no cast shadows, no lighting gradient or vignette, no ground under
  objects, transparent background (or flat #FF00FF when it can't), no text or borders.
- Check every result (section 5) before importing, and keep the prompt that worked next to the pictures.

The prompt that produced the sand patch (change LOOK and the file names for other floors):

```
Make a ready-to-use isometric floor tile sheet of dry beach sand for a 2D isometric game. Use your image generation and
then your Python tool to cut and check it. Deliver a ZIP with both files below.

THE TILES (exact, the game reads them by pixel position)
- Each tile is a flat ground diamond exactly 96 pixels wide and 48 pixels tall: true 2:1 isometric (dimetric), orthographic,
  edges 2 pixels across for 1 down. Corners: left (0, 24), top (48, 0), right (96, 24), bottom (48, 48).
- Exact diamond shape, hard alpha (no anti-aliasing): in pixel row y (0..47) the opaque pixels are columns 48−h to 47+h
  inclusive, where h = 2·(y+1) for y < 24 and h = 2·(48−y) for y ≥ 24. Every other pixel is fully transparent (alpha 0).
- The 64 tiles together form one 8 × 8 patch of ground (8 × 8 meters; a person is about one tile wide). Tile (x, y) of the
  patch: x runs down-right on screen, y runs down-left. Neighbouring tiles continue into each other with no seam.
- Cut all 64 tiles from one continuous painted picture of the whole patch, placing tile (x, y) at offset
  ((x−y)·48, (x+y)·24) from tile (0, 0). Neighbouring diamonds share about a pixel along their edges, so those
  pixels must come from the same picture and agree.
- The patch repeats in the game: tile x=7 continues into tile x=0, and y=7 into y=0, with no visible seam.

FILE 1: sand_dry_tiles.png
- Exactly 768×384 pixels, PNG with transparency: a grid of 8 columns × 8 rows of 96×48 frames, no gaps, no borders.
  The frame in column x, row y holds tile (x, y).

FILE 2: sand_dry_patch.png
- The whole 8 × 8 patch assembled as the game shows it: one big diamond 768 pixels wide and 384 pixels tall, on a
  768×384 transparent canvas (so I can see it in one piece).

LOOK
- Dry pale beach sand, fine grain, a few small pebbles and shell bits, gentle wind ripples, at the real size for an
  8-meter patch. Uniform: no single big feature that would repeat visibly.
- Semi-realistic hand-painted look like classic late-1990s/2000s isometric RPGs, slightly muted earthy colors.
- Flat ground only: nothing standing up, no sides or thickness. Even, neutral, soft light: no shadows, no vignette,
  no lighting gradient. No grid lines, text, logo, watermark or border.

Before delivering, check with Python: both sizes exact, every tile's alpha exactly matches the diamond rule above, and
report the checks.
```

Its manifest entry: `{ "id": "sand_dry", "name": "Dry sand", "kind": "floor", "picture": "sand_dry_tiles.png",
"convert": "none", "frames": [8, 8], "block": true }`. Not yet tried this way: sprites at an exact scale (one tile drawn as
a 384 × 192 diamond, 4× the game's, then shrunk) and wall sets.
