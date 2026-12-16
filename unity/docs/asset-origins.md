# Asset origins

Where every committed binary asset comes from, so the public release carries nothing from
*Betrayal at Krondor* and nothing under a non-free license. Audited 2026-09-26 (TASK-663).
**Adding a binary asset? Add its row here.**

## Shipped in the public repo

| Asset | Origin | License |
|---|---|---|
| `Assets/BuiltIn/Audio/GeneralUser-GS.bytes` (+ `-LICENSE.txt`) | GeneralUser GS 2.0.3 soundfont, S. Christian Collins | GeneralUser GS License v2.0 |
| `Assets/Plugins/MeltySynth/MeltySynth.dll` | MeltySynth 2.4.1 built from source (tag v2.4.1) with `docs/meltysynth-2.4.1-plain-loop.patch`: a plain loop in `ArrayMath.MultiplyAdd`, as `Vector<T>` under IL2CPP cost ~2/3 of the audio thread | MIT |
| `Assets/Plugins/SimpleFileBrowser/**` (sprites, prefab) | yasirkula/UnitySimpleFileBrowser 1.7.8 | MIT |
| `Assets/Resources/SimpleFileBrowserCanvas.prefab` | copy of the Simple File Browser prefab | MIT |
| `Assets/Plugins/netstandard2.1/*` | built from `src/` (GameData, ResourceExtraction) | MIT |
| `Assets/Custom/Fonts/Victor_Mono/**`, `VictorMono-Regular.ttf` | Victor Mono | SIL OFL 1.1 (`OFL.txt` alongside) |
| `Assets/BuiltIn/Fonts/Alegreya/Alegreya-Medium.ttf`, `Alegreya-MediumItalic.ttf` | Alegreya (Huerta Tipográfica), google/fonts `ofl/alegreya` variable fonts instanced at wght=500 with fontTools `varLib.instancer` (2026-10-09) | SIL OFL 1.1 (`OFL.txt` alongside) |
| `Assets/BuiltIn/Fonts/BookHand/BookHand-Regular.ttf` | Book Hand: an original font for the project, drawn as broad-nib pen strokes in `tools/bookhand/glyphs.py` and built by `tools/bookhand/build.py` (2026-10-16); only its advance widths match BOOK.FNT's, no letterform is traced or copied | SIL OFL 1.1 (`OFL.txt` alongside) |
| `Assets/BuiltIn/BookSpread/table.jpg`, `crease.png` | original artwork generated for the project with Google Gemini (gemini-3-pro-image-preview, 2026-10-11): a top-down dark oak table, and the crease of an open book seen from above (no text, no game art); resized, the crease cropped to its centre strip and turned into a darkening mask; the table flat-fielded on 2026-10-22 (its spotlight's side fall-off divided out, each row's mean light kept, so mirrored repeats meet without a dark band; `scripts/flatten-book-table.py` in the private workspace) | project (MIT) |
| `Assets/BuiltIn/Enhanced/Sky/clouds_cumulus.png`, `clouds_cirrus.png`, `moon_large.png`, `moon_middle.png`, `moon_small.png` | original artwork generated for the project with Google Gemini (gemini-3-pro-image-preview, 2026-10-15) for the Enhanced sky: cumulus and cirrus cloud fields on black, and three moon discs (no text, no game art); clouds made tileable by a half-offset cross-fade and packed as density (R) and blurred thickness (G), moons cut to an alpha disc — the packing script is kept with the masters, outside this repository | project (MIT) |
| `Assets/BuiltIn/Enhanced/Stone/ring.png`, `gem-*.png` | original artwork generated for the project with Seedream 5.5 on fal.ai (`bytedance/seedream/v5.5/edit`, 2026-12-14, TASK-1293) for the Enhanced cast screen: a photograph of a weathered granite ring with an empty groove, and a faceted blue crystal in a bronze collar (no text, no game art; the example pictures were the project's own earlier ring and gem, generated with Google Gemini on 2026-10-15); cut out, given a soft shadow, and the crystal re-tinted for the ring's states by `scripts/icongen/cast_ring.py`, kept with the masters outside this repository | project (MIT) |
| `Assets/BuiltIn/Enhanced/Stone/slab.jpg`, `marble.jpg`, `parchment.jpg`, `socket.png`, `glow.png` | generated procedurally for the project (`scripts/gen-ui-materials.py` in the private workspace: spectral noise, marble veins, paper fibres, height-map lighting); only the colour ramps are taken from the original's inventory and book screens, sorted colour lists with no pixel of its art | project (MIT) |
| `Assets/BuiltIn/Enhanced/Stone/disc.png`, `strap-h.png`, `strap-v.png`, `bookmark.png` | original artwork generated for the project with Seedream 5.5 on fal.ai (`bytedance/seedream/v5.5/edit`, 2026-12-14, TASK-1296): a worn stone disc, a riveted copper strap and a stitched linen ribbon, light grey so the theme tints it (no text, no game art; the example pictures were the project's own earlier, procedurally drawn versions); cut to those versions' outline, size and mean colour by `scripts/icongen/stone_make.py`, kept with the masters outside this repository | project (MIT) |
| `Assets/BuiltIn/Enhanced/Stone/sword-cursor.png` | drawn for the project (2026-11-01, TASK-972) as vector shapes by `tools/sword-cursor/sword.py`: a sword laid out after the original pointer (tip as hotspot, blade, guard, grip and pommel where its pixels stand) at 3x its size; no pixel of the original is copied | project (MIT) |
| `Assets/BuiltIn/Enhanced/Stone/compass-band.png`, `compass-rod.png`, `compass-scroll.png` | drawn for the project (2026-12-12, TASK-1277) as vector shapes over its own `slab.jpg`, `marble.jpg`, `parchment.jpg` and `strap-v.png` above (`scripts/compass-art/` in the private workspace); no pixel of the original's art | project (MIT) |
| `Assets/TextMesh Pro/**` (LiberationSans, EmojiOne, shaders) | TextMesh Pro essential resources (Unity) | Unity Companion License; Liberation Sans OFL 1.1 |
| `Assets/Custom/Icons/Icon.png` | app icon, owner-supplied illustration, not game art | **owner to confirm the source** |
| `Assets/Localization/*.asset` | the port's own UI strings (loading screen, game-folder prompt), English and Dutch | project (MIT) |
| `Assets/Tests/Editor/World/Fixtures/cube.glb` | hand-made 684-byte test cube (8c2bb6b8) | project (MIT) |
| `Assets/Tests/Fixtures~/GameArt/**` | placeholders the test run serves through the override system when the game data is absent (CI): flat boxes drawn by script at the original images' sizes (a cross, or a rim: `scripts/test-placeholder-art.py` in the private workspace), made-up keyword labels and inventory messages, an empty teleport table, a box-glyph font; no game art or text (TASK-1027) | project (MIT) |
| `src/ResourceExtraction.Tests/Imaging/Fixtures/*.png` (monorepo, not the Unity project) | synthetic PNGs for the indexed-PNG reader tests, a few pixels each with made-up palettes, plus deliberately broken ones (bad PLTE, bad zlib, huge header, truncated); generated by `make_fixtures.py` beside them (TASK-1166); no game data | project (MIT) |
| `website/img/hero.jpg`, `website/img/og.jpg` (monorepo, not the Unity project) | original artwork generated for the project with Google Gemini (2026-09-27, prompt: dusk road to a walled port city, no text/logos/game art); title text set in Liberation Serif | project (CC-BY-4.0, as docs/) |
| `website/img/setup/*.jpg` | screenshots of the port's own setup cards (Alegreya text on the parchment card over the BuiltIn table texture), taken 2026-10-27; no original game art | project (CC-BY-4.0, as docs/) |
| `website/favicon.ico`, `website/img/apple-touch-icon.png` (monorepo) | scaled down from `Assets/Custom/Icons/Icon.png` (2026-10-07) | as `Icon.png` |

## Removed: derived from the original game

| Asset | Was | Now |
|---|---|---|
| `Assets/Resources/Terrain/*.png` (9) | baked from `Z01L.SCX` + `Z01.PAL` by an Editor tool | baked at runtime from the player's copy, `TerrainPenTextures.LoadAll` → `ScxTileBaker`; pixel-identical to the old PNGs (one pixel off by 1) |
| `Assets/Resources/UI/DialogPanel.png` | baked from `OPTIONS0.SCX` + `OPTIONS.PAL` by an Editor tool | baked at runtime, `DialogPanelBuilder.GetPanelTile` → `ScxTileBaker`; pixel-identical |
| `Assets/Custom/Fonts/Game.ttf`, `Book.ttf`, `Puzzle.ttf`, `Book SDF`, `Book Bitmap`, `Puzzle Bitmap`, `UI Toolkit/.../Game SDF` | rebuilt from the Dynamix `.FNT` fonts ("Copyright Dynamix" in the metadata) | built at runtime from the player's GAME.FNT / BOOK.FNT: `FntTrueType` → `GameFonts` (TASK-662). PUZZLE and the two Bitmap assets had no consumer |
| Maestro MIDI Player Toolkit (`Assets/Plugins/MidiPlayer`) | Asset Store EULA | MeltySynth (TASK-661) |

## Kept in the private workspace only (excluded from the export, TASK-669)

These are either development tooling or screenshots that show original game art.

- `com.coplaydev.unity-mcp` (Packages/manifest.json) and `Assets/Resources/Unity-MCP-ConnectionConfig.json`: the Editor MCP bridge.
- `Assets/Plugins/Roslyn/`: used only by the Editor's code-eval tooling.
- `UIElementsSchema/`, `.idea/`, `.windsurfrules`, `App.config`, `packages.config`: generated or editor-local files.
- `Assets/_Recovery/`, `Assets/InitTestScene*.unity`: Editor crash and test-runner leftovers.
- `.probe-shot.png`, `book-c11-page*-target.png`, `ours_puzzle13*.png`: screenshots of game art from verification sessions.
- `docs/modding/images/inn-replaced-with-cube.png`: a screenshot of the port rendering game art. Screenshots are a website question, not a repo one.
- **The website's screenshots** (`https://bakagain.org/shots/*.jpg`, 2026-10-02): six captures of the port running on a copy of the original, which show its art. They live on the VPS in `/srv/bakagain-static/shots/`, served by a Caddy `handle /shots/*` block, and are never committed; `website/index.html` only links to them.
- Odin Inspector (`Assets/Plugins/Sirenix`, gitignored): commercial, unused by any script. Moved out of the project on 2026-09-26 to `~/unity-asset-backups/`.
