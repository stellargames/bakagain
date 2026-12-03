# Creature animations

Creatures can be changed in two ways:

1. **The rules file** changes the timing of every creature at once: how long a swing picture stays on
   screen, how fast the idle sways. It cannot change the pictures.
2. **A creature package** gives one creature (or a group of look-alike creatures) its own drawings and
   its own timing: more frames, new frames, other durations. It is an Aseprite sprite sheet export
   plus a small `creature.json`.

A creature with a package is drawn and animated only from the package, in every animation, in combat
and in the world. A creature without one keeps the original pictures and follows the rules file.

Both go in a mod like any other file (see [Making mods](README.md)). While you work, use the dev
folder: it reads your files straight from disk.

## Starting from the original: export-creature

The easiest start is an export of the original creature, from your own copy of the game:

```
dotnet run --project src/ResourceExtractor -- --export-creature "<folder with KRONDOR.001>" GOB <out-dir>
```

The second argument is a drawing set (`GOB`), a creature number (`53`) or `all`. Add `--rgba` for a
full-colour sheet instead of an indexed one. It writes `<out-dir>/Creatures/GOB/` with three files:

- `GOB.png`: every frame of every animation, one row per tag, in the game palette;
- `GOB.json`: the Aseprite sheet data (frames, tags, durations, the `anchor` slice);
- `creature.json`: the size of each frame.

Copy the `Creatures` folder into your mod or dev folder and the game draws the goblin from it. It
looks and moves exactly like the original. Now change what you like.

The export comes from the original game's art. Do not share it as it is: the pictures you share must
be your own work.

## The rules file

The game ships the timing of the original creatures as a table. A mod changes it with
`DAT/CREATANI.json`. The file is merged onto the shipped table, so write only what you change:

```json
{
  "Animations": {
    "Swing": { "Duration": 480 }
  }
}
```

This makes every original creature's swing twice as slow. Names are written as shown here, with a
capital first letter.

| Animation | Shipped `Duration` |
|---|---|
| `Idle` | `{ "First": 420, "Min": 480, "Max": 900 }` |
| `Death` | `240` |
| `Swing` | `240` |
| `Thrust` | `240` |
| `Crossbow` | `240` |
| `Windup` | `240` |
| `Cast` | `240` |

- **`Duration`** is in milliseconds at Normal combat speed; the player's speed setting scales it. It
  is a number (every picture) or `{ "Min": .., "Max": .. }` (picked again at random for each picture),
  with an optional `"First"` for the very first picture only.
- A duration that is not at least 1, or a `Min` above its `Max`, is reset to the shipped value with a
  warning in the log.
- Times are rounded to the game's frame of 60 ms, never below one frame.
- Only `Duration` changes anything. The file also has a `Direction` per animation, but the original
  creatures do not use it yet. The other fields (`Slot`, `Bitmap`, `FramesPerFacing`, `Facings`)
  describe the original pictures; a change to them is reset with a warning in the log. To give a
  creature other pictures, or play its frames in another order, make a package.
- The rules file does not touch creatures that have a package. A package has its own timing.

## Creature packages

### The folder

| Folder | Replaces |
|---|---|
| `Creatures/<SET>/` | every creature drawn from that drawing set, for example `Creatures/GNT/` for all four giants |
| `Creatures/<n>/` | only creature number `n`, for example `Creatures/31/` for the Deep Giant |

The game looks for `Creatures/<n>/` first, then `Creatures/<SET>/`, then uses the original. The sets
and numbers are in the [creature list](#creature-list) below.

A package folder holds:

- `creature.json` (below);
- exactly one other `.json`: the Aseprite sheet data (any name);
- the sheet PNG that data names in `meta.image`, or else the folder's only PNG.

A broken package logs one error naming its folder, and the creature is drawn as the original.

### Tags

Each animation in each facing is one Aseprite tag, named `<animation>_<octant>`:

- `<animation>` is `idle`, `death`, `swing`, `thrust`, `crossbow`, `windup` or `cast`. Upper or lower
  case does not matter.
- `<octant>` is the direction the creature faces, `0` to `7`, in steps of 45 degrees: `0` faces the
  viewer, `4` faces away, `2` and `6` are the two profiles.

Example: `swing_2` holds the swing seen from the side. The idle tag also serves for walking.

Every package needs at least one `idle` tag. A tag can name any frames of the sheet, so two tags may
share frames.

### Facings, mirroring and fallbacks

You do not need all eight facings. For an animation and an octant `o`, the game takes the first of
these that exists:

1. the tag for `o`;
2. the tag for `8 - o`, mirrored (so `swing_3` serves `5` when there is no `swing_5`);
3. the same two for `o` rounded down to an even octant (`o = 3` tries `2`, then `6` mirrored);
4. the animation's tag with the lowest octant, not mirrored (one warning in the log);
5. the same steps for the `idle` (one warning: the animation has no tag at all).

So five facings (`0` to `4`) mirror like the original creatures, and eight mirror nothing. The export
writes the facings the original has: five for the idle, crossbow and wind-up, three (`0`, `2`, `4`)
for the others.

An animation your creature deliberately plays with fallbacks (the party's art has no wind-up; the original crossbow lacks some facings) is listed in
`creature.json` as `"Fallbacks": ["windup", "crossbow"]` (animation names, any case). The game then plays the idle (no tag) or the lowest
facing unmirrored (missing facings) without the log warning. A name that is no animation is one warning; the export writes this list
for every animation it wrote no tag or fewer facings for.

### Timing

- Each frame's **duration** in Aseprite is its time on screen, in milliseconds at Normal combat speed.
  It is rounded to the game's frame of 60 ms, never below one frame.
- A tag's **direction** (`forward`, `reverse`, `pingpong`) says how its frames play. The idle and the
  walk loop. An attack or a death plays once and holds its last frame.
- A tag's **user data** can override the durations. It is a small JSON text:

  ```json
  {"random":[480,900],"first":420}
  ```

  `random` picks a new time between the two values for each frame; `first` is the time of the very
  first frame only. Either may be left out. The original idle uses both. Other text in the user
  data is ignored with a warning.
- **Walking** ignores durations: it steps with the movement. With more idle frames the steps per map
  cell grow, so the legs still cover the same stride: three frames give three steps, five give six.

### Anchor: where the feet are

The anchor is the point of a frame that stands on the ground. The game takes the first of these:

1. a slice named **`anchor`** in Aseprite. Its pivot is the feet point. A frame without its own slice
   key uses the last key before it. A key without a pivot means the bottom centre of the slice.
2. `"Anchor": [x, y]` in `creature.json`: one point for every frame, in pixels of the untrimmed frame;
3. the bottom centre of the frame.

When a facing is mirrored, the anchor is mirrored with it.

### Colour: indexed or full colour

A sheet can be indexed (256 colours) or full colour.

- **Indexed** with the game palette: the creature is drawn like the original. Its colour set applies
  (the Deep, Cave and Rime Giants are one drawing in three colours), the zone's palette applies, and
  it flashes when hit, in Classic and Enhanced. Index 0 is transparent. The palette must be the one the
  export writes (zone 1's palette, `Z01.PAL`) at every colour the sheet uses. Keep the export's palette
  and you are safe.
  If the PNG's transparency makes another index transparent, or index 0 visible, the sheet is drawn
  in full colour instead, so it looks as you made it.
- **Full colour**, or indexed with another palette: the sheet is drawn as it is, in its own colours.
  There is no colour set. It flashes when hit in Enhanced, not in Classic. The log says so once.

A set package in indexed colour serves all its look-alikes, each in its own colours. In full colour
they all look the same, unless you add a `Creatures/<n>/` package for each.

### creature.json

```json
{
  "Scale": 1,
  "PixelSize": 5.70,
  "FrameSizes": { "GOB 0": 6, "GOB 1": 5.89 },
  "Anchor": [50, 80]
}
```

| Field | Meaning | Needed |
|---|---|---|
| `Scale` | sheet pixels per original pixel: `1` for an original-size drawing, `4` for a redraw at four times the detail. Must be above 0. | yes |
| `PixelSize` | world size of one ORIGINAL pixel. Without it the game uses the middle value of the original creature's frames. | no |
| `FrameSizes` | world size of one original pixel, per frame, by the frame's name in the sheet JSON. A frame without an entry uses `PixelSize`. | no |
| `Anchor` | `[x, y]`, the feet point for frames without an `anchor` slice | no |

On screen, a frame is its size in sheet pixels, times its `FrameSizes` entry or `PixelSize`, divided
by `Scale`.

The original game sizes every frame on its own, so the export writes `FrameSizes` for every frame.
That keeps an exported creature exactly the original size. A drawing of your own usually leaves
`FrameSizes` out and uses one `PixelSize`.

The entries are keyed by frame name (`GOB 12`), not by position, so moving frames around does not
break them. **Renaming a frame drops its size**: the log warns once about names that match no frame,
and those frames fall back to `PixelSize`.

### Padding

Leave at least 2 transparent pixels times `Scale` between frames, and around the sheet's edge: 2 at
`Scale` 1, 8 at `Scale` 4. The game shrinks a sheet with `Scale` above 1 smoothly, and each halving
blurs a frame's edge twice as far, so 2 pixels on a `Scale` 4 sheet are gone two halvings down and a
frame picks up its neighbour's pixels. The export leaves 2 pixels at `Scale` 1; at `Scale` 4 space
your frames 8 apart.

### Soft edges

Partly transparent pixels are fine, in full colour. A sheet with `Scale` above 1 is drawn smoothed: a
pixel at least half opaque is drawn, fully opaque, in its own colour; a fainter one is not drawn. Its
soft edge makes the outline smooth, not see-through. The colour of a fully transparent pixel does not
matter. At `Scale` 1 the sheet is drawn sharp, and every pixel more than about 1% opaque is drawn.

## Aseprite and LibreSprite

The game reads the files Aseprite writes, not the `.aseprite` file. Keep your `.aseprite` file for
editing, and export the sheet into the package folder.

**Editing the export.** The exported PNG and JSON are plain files. You can paint in the PNG with any
editor that keeps indexed colour, and change a frame's `duration` in the JSON by hand. Aseprite's
**File → Import Sprite Sheet** cuts a sheet by a grid but does not read the tags back from the JSON.
Every exported frame has the same size (see `frames` in the JSON), with 2 pixels between frames and
around the edge. Recreate the tags with the names from the JSON's `frameTags`.

**Aseprite: File → Export Sprite Sheet.**

- Layout: any sheet type. By rows is easy to read.
- Borders: Border Padding and Shape Padding (or Spacing) of at least 2 times `Scale`.
- Trim is allowed; the game places a trimmed frame by its `spriteSourceSize`. Not with `FromOriginal`
  frames (see [below](#using-the-original-frames-without-shipping-them)): turn Trim off there.
- Output: tick **JSON Data**, either **Hash** or **Array**. Under Meta, tick **Tags** and **Slices**.
- Colour mode (Sprite → Color Mode): **Indexed** with the exported palette, to keep colour sets and
  Classic's hit flash. RGB gives a full-colour sheet.
- Frame names (Item Filename) are what `FrameSizes` keys on. Keep the same pattern as the export, or
  leave `FrameSizes` out.
- Tag user data (the `random` and `first` text) is set in the tag's properties.

**LibreSprite** exports frames, durations and tags in the same format, but no slices and no user
data. A LibreSprite package still works: set `"Anchor"` in `creature.json` (or leave the feet at the
bottom centre), and set the times as frame durations.

## Using the original frames without shipping them

A package can point at the game's own frames instead of carrying them. You ship your pictures only,
and the game fills in the original frames from the player's copy of the game. That way you can add
frames of your own to a creature without sharing any of the game's art.

In `creature.json`, add `FromOriginal`: one entry per frame you want taken from the game.

```json
{
  "Scale": 1,
  "FromOriginal": {
    "GOB 12": { "Image": "GOB1#12", "At": [0, 0] }
  }
}
```

| Field | Meaning |
|---|---|
| (the key) | the frame's name in the sheet JSON. The frame must exist in your sheet. Leave its pixels transparent. |
| `Image` | `<sprite key>#<index>`: the original image set and the picture in it, for example `GOB1#12`. A key with a colour set, such as `MOR4_CS2#12`, draws the picture in that colour set. |
| `At` | `[x, y]`, where the picture's top left goes inside the frame. Not below 0. |

The game pastes the original picture into the frame, over whatever your sheet holds there. Keep that
frame empty in your sheet, and put your own pictures in the other frames.

The rules:

- The sheet must be indexed with the exported (game) palette, and `Scale` must be 1.
- The frame must be big enough for the picture at `At`.
- Every name and every `Image` must exist.
- Export the sheet with **Trim off** and **Merge Duplicates off**. The `FromOriginal` frames are
  empty, so Trim shrinks them to nothing and Merge Duplicates folds them all into one.

If a rule is broken, the log shows one error naming the package, and the creature is drawn as the
original.

### Export it by reference

`export-creature` can write this for you:

```
dotnet run --project src/ResourceExtractor -- --export-creature "<folder with KRONDOR.001>" GOB <out-dir> --by-reference
```

You get the same package as the normal export, with every frame set to `FromOriginal` and the sheet
transparent. The PNG holds none of the game's art, so you can share it. It always uses plain image
set names such as `GOB1#12`. `--by-reference` cannot be combined with `--rgba`.

Now add your own frames and tags to the sheet. To change a frame, draw it yourself and delete its
`FromOriginal` entry. Ship the package: it holds only your own pictures.

## Creature list

The number is the creature's entry in the game's combat table; the set is the folder name for a set
package. Creatures in one set share their drawings; most differ only by colour set. A twin marked
"own art" also has other crossbow, wind-up or cast pictures, so the export writes a `Creatures/<n>/`
package for it as well.

| Number | Creature | Set |
|---|---|---|
| 15 | Gorath | `GOR` |
| 16 | Owyn | `OWN` |
| 17 | Locklear | `LOK` |
| 18 | moredhel warrior | `MOR` |
| 19 | Brak Nurr | `BRK` |
| 21 | moredhel spellcaster (own art) | `MOR` |
| 22 | Black Slayer | `BSY` |
| 23 | Nighthawk | `NHK` |
| 24 | rogue | `ROG` |
| 25 | Pantathian | `PAN` |
| 26 | Panth Tiandn | `PAI` |
| 27 | Spellweaver | `SPL` |
| 28 | Servitor of Lims-Kragma | `SER` |
| 29 | Tor Giant | `GNT` |
| 30 | Rogue Mage (own art) | `ROG` |
| 31 | Deep Giant | `GNT` |
| 32 | Cave Giant | `GNT` |
| 33 | Rime Giant | `GNT` |
| 34 | Sentinel Ogre | `OGR` |
| 35 | ogre, no name in the game (own art) | `OGR` |
| 36 | ogre, no name in the game | `OGR` |
| 37 | Highland Ogre (own art) | `OGR` |
| 39 | scorpion | `SCP` |
| 41 | Bulldrake Wyvern | `WYV` |
| 42 | Grandsire Wyvern | `WYV` |
| 43 | Hatchling Wyvern | `WYV` |
| 44 | spider | `SPI` |
| 45 | Pug | `PUG` |
| 46 | beasthound | `DOG` |
| 47 | Patrus | `PAT` |
| 48 | troll | `TRO` |
| 49 | Dread | `DRE` |
| 51 | James | `JIM` |
| 52 | Witch Hag | `WIT` |
| 53 | goblin | `GOB` |
| 54 | Wind Elemental | `AIR` |
| 55 | Quegian pirate | `QUE` |
| 56 | Rusalki | `RUS` |
| 57 | Shade | `SHA` |
| 58 | Nethermander | `NTH` |
| 61 | Great One | `MAK` |
| 62 | Nighthawk, no name in the game | `NHK` |
| 63 | moredhel spellcaster (own art) | `MOR` |
