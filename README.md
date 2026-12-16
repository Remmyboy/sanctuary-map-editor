# Sanctuary Map Editor

> **Unofficial.** A personal project, not affiliated with or endorsed by the
> developers or publishers of Sanctuary: Shattered Sun.

A map editor for **Sanctuary: Shattered Sun**. It opens, edits, creates and
saves the game's own `.sanmap` maps, and needs only the game installed.

It began as a fork of the
[FA Forever Map Editor](https://github.com/FAForever/FAForeverMapEditor)
(MIT, by ozonexo3 and the FAForever contributors), whose terrain tools,
brushes, marker tools and undo it keeps. The Supreme Commander side is gone:
the editor no longer reads or writes SupCom maps or needs a Forged Alliance
install, and FAF's vault upload, map generator and links are removed. The
upstream licence in `LICENSE.md` still applies; upstream is the `upstream`
remote.

## Install

You need Windows (64-bit) and Sanctuary: Shattered Sun installed through
Steam. The Playtest works.

1. Download `SanctuaryMapEditor-<version>-win64.zip` from the
   [latest release](https://github.com/Remmyboy/sanctuary-map-editor/releases/latest).
2. Unzip it into a folder of its own (for example
   `Documents\SanctuaryMapEditor`): right-click the zip, **Extract All**.
   Keep everything in that folder together, because the exe needs the files
   beside it. Double-clicking the exe while it's still inside the zip gives
   "UnityPlayer.dll was not found".
3. Run `SanctuaryMapEditor.exe`. The exe isn't signed, so Windows may show
   "Windows protected your PC" the first time. Click **More info**, then
   **Run anyway**.

The editor finds the game through Steam. If it can't, open
**Edit > Preferences** and set the game's install folder there.

From v0.3.8 the editor updates itself: when a new release is out, a card
offers to update, and **Update now** downloads it, swaps the files and
reopens the editor (`SanctuaryUpdater.cs`; `-no-update-check` turns it off).
For older versions, download the new zip and replace the old folder; your
settings are kept. To uninstall, delete the folder.

## Using it

The full guide, with screenshots of every panel, every setting and all the
hotkeys, is online at
[remmyboy.github.io/sanctuary-map-editor](https://remmyboy.github.io/sanctuary-map-editor/guide/)
(the same page is [docs/guide/index.html](docs/guide/index.html); GitHub Pages
serves the `docs` folder of the `sanctuary` branch, and a text version is
[docs/user-guide.md](docs/user-guide.md)). In short:

- **Open a map:** **File > Open**, then pick a map's `.sanmap` file. The
  game's maps are in its install folder under `engine\Sanctuary_Data\Maps`.
- **Make a map:** **File > New Map** makes a blank map in your maps folder
  (the game's Maps folder unless you pick another in the Generate window).
  **File > Save As** copies the open map to a new folder there.
- **Save:** **File > Save** writes the map back. Before it overwrites
  anything, it copies the files it rewrites to
  `%LOCALAPPDATA%\SanctuaryMapEditor\Backups`.
- **Play it:** restart the game after saving. The game reads maps when it
  starts.

What you can edit:

- **Height:** Terrain tab, with brushes.
- **Water:** Terrain tab > Water.
- **Texture layers:** Textures tab. Paint a layer, or click a layer's texture
  to pick another.
- **Spawns and alloy spots:** Markers tab > Markers.
  - Click **Spawn** or **Alloy**, then click on the map.
  - Click the button again to go back to selecting markers.
  - **Delete** removes the selected markers.
- **Playable area:** Map tab > Areas. Type the edges, or drag a rectangle on
  the map.
- **Props:** the **Props** icon on the left rail.
  - **Paint** and **Erase** work inside the brush circle. `[` and `]` resize
    it.
  - **Select** picks one prop to move, turn, scale, drop to the ground or
    delete.
- **Heightmap import and export:** Terrain tab. 16-bit PNG (the same layout
  as the game's own editor uses), raw or r16.

The buttons at the top right of the window:

- **Pathing:** shows in red where ground units can't go: anywhere steeper
  than 30 degrees, by the game's own rule. It updates when a terrain brush
  stroke ends.
- **Light/water:** the sun's direction, strength and colour, sky light,
  exposure, fog, and the water's depth, wind and shore settings. The editor
  shows the sun's direction and colour; the game draws the rest.
- **Tint:** paints the map's colour tint over the terrain, which can warm,
  cool, darken or lighten the ground under any texture layer.
- **Masks:** a texture layer's mask (where it shows) to or from a greyscale
  PNG.
- **Decals:** lists the map's decals (the editor can't draw them, so each
  shows as a ring), adds and erases them. On maps that draw alloy spots with
  decals, the decals follow their alloy spots when you save.
- **Presets:** swaps all nine texture layers at once (textures, tints,
  tiling) for one of the four basic map types: Highlands (The Forge),
  Highlands green (Two Step Shuffle), Winter (There Is Time) or Desert
  (White Desert). Where each layer is painted stays as it is, so the map
  keeps its layout and changes its look. **Save preset** keeps the open
  map's layers under a name of your own; saving under the same name
  replaces it. Your presets are in
  `%LOCALAPPDATA%\SanctuaryMapEditor\TexturePresets`, one `.json` each,
  so you can copy them to another PC or share them.
- **Detail:** the fine ridges and erosion the game draws over the terrain.
  They're baked for the map's original shape, and the editor doesn't draw
  them. If you reshape the ground, the old ridges stay where they were and
  show in game as phantom lines and shading. By default a save clears the
  detail wherever the height changed. **Clear all terrain detail** removes
  it from the whole map.

To change the order of texture layers, use the arrows on the Textures tab;
each layer's painted mask moves with it.

**Ctrl+Z** undoes and **Ctrl+Y** redoes.

The sky is kept as it is. Terrain colours are close to the game's, but not
exact.

## Status

| Phase | What | State |
|---|---|---|
| 1 | `.sanmap` format layer, no Unity dependency | **done**, tested on 150 maps |
| 1b | Project on Unity 6000.3 LTS, headless build | **done**: compiles clean, builds, launches |
| 2 | Open a `.sanmap` in the editor: terrain, water, markers, playable area | **done** (see below) |
| 3 | Save back: heightmap, stratum masks, markers, unedited fields kept | **done**: verified in game |
| 3b | Save As, regenerated `preview.png`, New Map for Sanctuary | **done**: a new map plays in game |
| 4 | Terrain rendering close to the game's `RTS/TerrainLit` | partly: layer colours calibrated against the game's previews; the game's shader source would make it exact |
| 5 | Sanctuary prop library (`.santp`, `.sanmodel`): show and edit props | **done**: show, paint, erase, select/move/turn/scale/delete, undo; the saved map plays in game |
| 5c | Playable area editor (type or drag), undo for the Sanctuary tools | **done**: the game reads the drawn area |
| 5b | Markers tool, texture layer picker | **done**: the saved map plays in game |
| 7 | Release zip (`Tools~/package.ps1`) | **done**: published as GitHub releases |
| 6a | Sanctuary-only: SupCom formats, FA install, FAF services and links removed from the product | **done** |
| 6b | Delete the FA internals left behind (units, FA props/decals/lighting code, Lua libraries, HazardX scmap reader) | **done**: verified in game |

## FA internals deleted (6b)

- **Gone:**
  - **Systems:** units (tool, browser, controller, blueprints, strategic
    icons), FA props and decals (with the decal renderer on both cameras), the
    resource browser, the Lighting tab, wave generators and FAF adaptive
    markers.
  - **File formats:** the `.scmap` reader and writer and the SupCom model
    reader.
  - **Lua:** NLua, KopiLua and KeraLua, the Lua parser and writer, and every
    Lua load/save in the scenario model.
  - **FA game data:** the `.scd` reader, cubemaps, install paths and FAF
    vault versioning.
- **What remains of the FA design** is the editor's in-memory model:
  `ScenarioLua` / `SaveLua` (armies, markers, areas, now plain data with no
  Lua in them) and the HazardX `Map` (terrain, water, layers). Sanctuary maps
  are loaded into it and saved out of it. Renaming and slimming it is
  cosmetic now.
- **Kept or moved:** the spawn rings' drawing helper moved into
  `RenderSpawnRanges`. Text-field number parsing moved to `TextNumbers`, with
  identical behaviour. `EnvPaths` is now only "which folder does this dialog
  open in".
- **Scene:** `StandaloneCleanup.RemoveFaSystems` and `RemoveMissingScripts`
  removed the FA objects and dead components. The build has no
  missing-script warnings.
- **Dev tools:**
  - `Tools~/fastcheck.mjs` compiles the Unity-generated project with dotnet
    in seconds; regenerate it with
    `-executeMethod Packages.Rider.Editor.RiderScriptEditor.SyncSolution`.
  - `dropmember.mjs` and `dropenclosing.mjs` delete C# members by signature
    or by the compiler's error lines.
- **Size:** 180 scripts and about 31,000 lines, down from 240 scripts. This
  is the plugin and library list after the deletions.
- **Checked (2026-11-09):**
  - **Opening:** Two Step Shuffle, The Forge, White Desert, Alpha 7 Quarantine
    and a generated map open with no exceptions.
  - **Saving:** unedited saves of Two Step Shuffle and The Forge are
    identical to the originals, and the test edit diffs exactly.
  - **Save As and New Map:** both work.
  - **In game:** the test map, re-edited in place through File > Save, loads
    in a skirmish. `Engine.SampleTerrainHeight` reads the file's 22.234 m in
    the twice-raised square and the untouched 25.337 m outside it.
- **Known gap:** undoing a stratum texture change reloads the layer without
  the display colour bake (`diffuseRemap`), so it draws brighter until the map
  is reopened. Display only; files are unaffected.

## Sanctuary-only (6a)

What changed, so it can be reviewed:

- **Scene:** `Assets/Editor/Scripts/StandaloneCleanup.cs` made the scene
  changes, and it can be run again (`-executeMethod StandaloneCleanup.Run`).
  - **Hidden:** the Lighting, Props, Decals and Units tabs; File > Save as new
    version, Play map and Render; Tools > Resource browser, Unit browser and
    Map uploader; the AI intel grid; FAF's Discord, forum, wiki and Gaea help
    links; the map page's vault version, FA slot advice and scmap
    version/shader; FA wave generators; the FA terrain-shader texture tools;
    the FAF and FA folders and play-in-FA options in Preferences.
  - **Destroyed:** the vault-upload and Neroxis objects.
  - **Splash:** retitled, still crediting the original editor.
  - Objects that scripts still reference are deactivated rather than
    destroyed. `SceneTools.Dump` lists the scene, with each button's call.
- **Deleted:** FAF vault upload (`UploadMapPopUp`, DotNetOpenAuth, log4net),
  the Neroxis map generator and toolsuite runner, the stray Neroxis snapshot
  map at the repo root.
- **Code:**
  - **Opening and saving:** File > Open, recent maps and drag-and-drop take
    only `.sanmap`. The SupCom scenario/scmap loader and writer in
    `MapLuaParser` are gone, and Save only writes Sanctuary maps.
  - **Startup:** no longer scans for a Forged Alliance install. It indexes the
    game's `.sanpack` files instead.
  - **New Map:** always makes a Sanctuary map.
  - **Preferences:** set the Sanctuary install folder and the backup folder.
  - **Update check and Help:** both point at this repository.
  - **Version:** v0.1.
- **Checked after the change:**
  - **Startup:** no exceptions; the splash is retitled.
  - **Unedited saves:** Two Step Shuffle and The Forge come back identical
    (JSON and every binary).
  - **Test edit:** exactly the intended diff.
  - **Save As and New Map:** both still work.
  - **Not tested:** the game wasn't launched again for this change, which
    doesn't touch what gets written.

## Phase 1: the format layer

`Assets/Scripts/Sanctuary/Format/` - plain C#, Newtonsoft only, compiles in
Unity and outside it.

- `SanMapDocument` - the JSON. Keeps the whole object, so the ~80 lighting,
  fog, water and sky fields with no UI here survive a load/save untouched;
  typed accessors for size, water, `PlayableArea`, armies, markers, props and
  stratum layers.
- `SanHeightmap` - `Textures/heightmap.raw`, uint16 little-endian. Converts
  to and from the array `TerrainData.SetHeights` takes, flipping rows and
  scaling by 1/65536 exactly as the game does.
- `SanTga` - the four 32-bit TGAs. Both header variants the game ships
  (bottom-left `0x08` on the developers' maps, top-left `0x28` on converted
  ones) and the TGA 2.0 footer are kept verbatim.
- `SanMapFolder` - the folder as a whole: lazy loading (a stratum TGA can be
  64 MB), save in place or to a new folder, and `Validate()` for the faults
  the game accepts silently.

`Tools~/SanFormatTests` round-trips every map in the game folder (Unity ignores
`~` folders):

```
dotnet run -c Release --project Tools~/SanFormatTests -- [mapsDir] [--textures N|all] [--map Name]
```

It checks that the JSON survives load and save, that the heightmap and every
TGA rewrite byte for byte, and that saving a folder somewhere new reproduces
every file. It also checks that spawn markers sit on the terrain. That check
is what pins down the z orientation: the developers' maps agree within
0.67 m, and maps from the SCFA converter agree to 0.00 m.

### Format facts the code relies on

- Map folder `Maps/<Folder>/` holds `<Folder>.sanmap`, `preview.png` and
  `Textures/{heightmap.raw, stratums_1_4.tga, stratums_5_8.tga,
  tint_colors.tga, tint_geometry.tga}`. The game refuses the map if any of
  the four TGAs is missing.
- `heightmapResolution` must be 2^n+1 (the game falls back to `width + 1`
  when absent). Heights in metres = raw / 65536 × `height`. File row 0 is
  Unity heightmap row `res-1`, the +z edge.
- Stratum masks can be a different resolution from the heightmap (2048 or
  4096 on the developers' maps; equal to the heightmap on converted ones).
  `stratums_1_4` RGBA = layers 1-4, `stratums_5_8` RGBA = layers 5-8, layer 0
  is the base.
- `tint_geometry.tga` red and green are a normal offset (127 = none) baked
  against the terrain as made: The Forge, Two Step Shuffle and There Is Time
  carry one; White Desert's is flat. The game's own editor erases it by
  setting red and green to 0.5. Blue and alpha are a separate painted
  channel, which the editor leaves alone. Saving fades red and green to 127
  wherever heights changed (`SanctuaryTerrainDetail`; full at 0.5 m of
  change, feathered 3 cells beyond).
- `areas` must use the key `PlayableArea`; the engine ignores other names.
- The player count is the `armies` dictionary, not the spawn markers. Spawn
  markers are type `Spawn`, named `Army_N` (developers) or `ARMY_N`
  (converted); match case-insensitively. Resource markers are any type with
  `"resource": true` (`Alloys` in practice).
- Texture paths starting `map/` are relative to the map folder.
- One shipped map, Two Step Shuffle, has `width` 1023 on a 1025 heightmap and
  still plays, so `Validate()` reports that only as a warning.

The game's own map code (`EM.Map.SanMap`, `EM.Map.MapManager` in
`Trebuchet.dll`) was read to establish these facts. None of it is copied
here, and none may be: it is not MIT.

## Phase 2: opening Sanctuary maps

**File > Open** now offers `.sanmap` and starts in the game's Maps folder. To
open a map without the UI:

```
Build\SanctuaryMapEditor.exe -sanmap <map folder or .sanmap> [-screenshot out.png] [-quit]
powershell -File Tools~/open-map.ps1 -Map The_Forge      # same, then prints the loader's log lines
```

`Assets/Scripts/Sanctuary/Runtime/`:

- `SanctuaryPaths` - finds the game through Steam's library folders.
- `SanGamedata` - indexes the game's `*.sanpack` files (plain zips) and
  loads textures the way the game does (the extension a map names is ignored,
  `.dds` is tried first, `map/` paths resolve in the map folder). It decodes
  BC7/DX10 DDS, which most Sanctuary strata use and the FA loader can't read.
- `SanctuaryMapLoader` - fills the editor's FA-shaped state (scenario, markers,
  HazardX `Map`) from the `.sanmap`, the same way `NewMap` fills it for a blank
  map, and keeps the `SanMapFolder` open for saving.

What loads:

- **Terrain:** heights come in at full 16-bit precision. The terrain's height is
  the map's own `height` (128 to 1600 m across the shipped maps) instead of
  FA's fixed 512 m.
- **Strata:** all nine layers with the map's tiling, plus both splat masks.
- **Water:** level and depth.
- **Playable area:** `PlayableArea`.
- **Markers:** spawns become FA army markers named after their army; resource
  markers become mass markers.
- **Sun direction:** from `sunRA` and `sunDA`.

Checked on 8 maps (developer maps, SCFA conversions, a generated map, 513 to
4097 resolution, with and without water), with no exceptions. Every marker sits
within 0.08 m of the terrain on the developer maps and conversions. The Forge's
one 6.35 m outlier is in the map file itself (`AlloyMarker_3`).

Not yet:

- **Saving** is phase 3.
- **Props and decals** don't load.
- **Look:** terrain colours skip the game's per-layer `diffuseRemap`, so they
  run bright and saturated, and lighting is FA's model (phase 4).
- **Generated sea:** the water colour is a generated stand-in.
- **Units:** the FA unit browser stays empty and no longer forces the
  Preferences dialog open at startup.

Two upstream bugs fixed along the way:

- **Stratum texture array:** building it no longer fails when the layers have
  different sizes or mip counts.
- **Loading popup:** it no longer throws a null reference when infos are queued.

### Colours

The game draws each stratum as albedo × `diffuseRemap`, and the remap carries
most of the colour (The Forge's sand texture is nearly white; its remap is a
dark tan). `SanctuaryMapLoader.BakeDiffuseRemap` bakes that product into the
copy of each layer shown on screen, under neutral light built from the map's
sun temperature and tint. Ambient is a 10000 K daylight sky, because every
shipped map has `skylightIntensity` 0, so the game takes ambient from the
skybox. A fixed share of sky haze is added on top. This was calibrated against
the game's own `preview.png` with `Tools~/compare-preview.ps1`. Mean colour,
editor/preview, red/green/blue:

| Map | Red | Green | Blue |
|---|---|---|---|
| The Forge | 0.88 | 0.94 | 0.96 |
| Two Step Shuffle | 1.14 | 1.15 | 0.97 |
| There Is Time (not tuned on) | 0.82 | 0.79 | 0.82 |
| White Desert | 0.86 | 0.98 | 1.05 |

White Desert's hue still leans grey where the game is pinkish tan.
Overrides: `-remapgain -ambient -sunlevel -haze -hazebright`.

## Phase 3: saving

**File > Save** on a Sanctuary map runs `SanctuaryMapSaver` instead of the FA
writer. It first copies the files it rewrites to
`%LOCALAPPDATA%\SanctuaryMapEditor\Backups\<map>\<time>\`. It writes the
heightmap, both stratum masks, markers (spawns, resource markers), armies,
`PlayableArea`, water level, name and description. Everything else in the
`.sanmap` passes through. FA-only marker types (AI, camera, ...) are not
saved, and the report names them.

Nothing the editor didn't change gets rewritten:

- **Heightmap:** cells still equal to the terrain as loaded keep their
  original 16-bit value, so Unity's internal height precision never leaks in.
- **Masks:** unpainted pixels keep their bytes.
- **Markers, area and water:** an axis the editor didn't move keeps its
  original double.

Checks, with `-testedit` (a fixed edit: 40×40 cells raised 5 m, a 16×16
mask square set to layer 1, the first spawn moved 8 m east), `-saveto <dir>`
and `dotnet run --project Tools~/SanFormatTests -- --diff <original> <saved>`:

- **Unedited save** (Two Step Shuffle, Alpha 7 Quarantine, The Forge):
  the JSON is identical and the heightmap and all four TGAs are
  byte-identical.
- **Edited save** (the same three maps): the diff shows exactly the 1600
  raised cells (5.00 m; 4.98 m on The Forge, whose 1600 m height scale makes
  Unity's step about 0.05 m), the mask square, and the one marker `x`. Nothing
  else changed.
- **In game** (2026-11-09): the edited Two Step Shuffle, saved into the
  game's Maps folder, shows in the map list and starts a skirmish against
  the AI. `Engine.SampleTerrainHeight` reads 17.229 m inside the raised square
  (12.224 m on the original map) and 25.337 m outside it (unchanged), matching
  the file. The raised square shows in the central crater.

Not yet: saving through the menu by hand is untested. Every check above ran
from the command line, through the same functions the menu calls.

## Save As, previews, new maps

- **Save As** (and *Save as new version*, which means nothing to Sanctuary)
  is a save-file dialog starting in the maps folder: the name typed becomes
  the map's folder there (picking a map's own `.sanmap` saves into its
  folder). The folder name is the map's key, so it is made safe (`My Test Map` becomes `My_Test_Map`). An
  existing non-empty folder is never overwritten. The map is written there
  with all its textures, and if its name wasn't edited it takes the folder's
  name, so two copies don't share a name in the lobby.
- **`preview.png`** is redrawn on every save. The lobby reads only that file
  (`LobbyManager`). It is a top-down view of the playable area, north up, with
  numbered slot badges in the developers' colours, which were read off their
  previews with `Tools~/sample-badges.ps1`. It is a 5° telephoto from far above
  (a true orthographic camera draws some of this terrain wrong). Since 0.3.16
  that render has the fog off and the shadows reaching the camera
  (`SanctuaryHdrpLighting.BeginPreview`), and includes props: before, it
  looked through kilometres of the map's fog and past its shadow range, so
  previews came out flat and washed out.
- **The `.config`** beside each `.sanmap` (name, description, maxPlayers; the
  game's `MapConfig`, of which the lobby uses maxPlayers) is written on every
  save. The description lives there; the author goes in the `.sanmap`'s
  `credits`, the field the game's own map editor edits (no game UI shows it
  yet). Up to 0.3.15 the editor wrote the description into `credits`; such
  maps are read the old way once and saved the new way.
- **`SanctuaryEditor.json`** beside the `.sanmap` keeps the editor's
  symmetry for the map (the game ignores it). The generator writes it, so a
  generated map opens with its symmetry set.
- **New Map**, when a Sanctuary install is found, makes a Sanctuary map
  (`SanMapFactory`):
  - **Look:** texture layers, lighting, fog, sky and water style come from the
    open Sanctuary map (else Two Step Shuffle).
  - **Size:** the window's width and height are the playable area. The terrain
    is twice that, capped at 4096 m, with the area centred, as on the
    developers' maps.
  - **Contents:** flat ground at the chosen height, optional water, a ring of
    spawns, empty masks and neutral tint maps (values measured on the shipped
    maps).
  - **Finish:** the new map is then opened and saved once, which draws its
    preview.

Command line, through the same functions:

```
SanctuaryMapEditor.exe -newmap <maps dir> <name> <playable m> <armies> <ground m> <water m or -1>
SanctuaryMapEditor.exe -sanmap <map> -saveas <folder>     # Save As minus the dialog
SanctuaryMapEditor.exe -sanmap <map> -menusave            # File > Save
```

Checked:

- **Save As:** Two Step Shuffle saved as "My Test Map". The only JSON change is
  the name; the heightmap and TGAs are byte-identical, and the preview is
  redrawn.
- **Previews:** for The Forge, Two Step Shuffle and White Desert the framing
  and badge positions match the game's own previews.
- **New map in game:** made into the game's Maps folder, it starts a skirmish
  against the AI. `Engine.SampleTerrainHeight` reads the chosen 30 m, the
  simulation ticks, and the commander and the AI start on their spawns
  (2026-11-09).

## Markers, texture layers, props

- **Markers:** the Markers tab adds and deletes spawns and alloy spots. New
  ones take the map's own naming (`Army_5` on a map that uses `Army_`,
  `ARMY_9` on one that uses `ARMY_`), the lowest free number, compared without
  case. Saving keeps the scenario's army list in step with the spawns.
- **Texture layers:** clicking a layer's albedo or normal on the Textures tab
  opens the picker: the game's stratum textures by biome, with thumbnails. A
  pick sets the albedo with its sibling normal and mask, and the tint the
  shipped maps use with it (or white). A texture with no normal or mask of
  its own clears that slot rather than keeping the old texture's, and the
  mask remap goes back to identity. Paths are written `.tga`, as every
  shipped map names them: the pack stores `.dds`, but a layer that names
  `.dds` renders like chrome in game (a player found that `.tga` fixes it).
  Saving renames `.dds` paths left by editor 0.3.x to `.tga`. The sliders set the layer's tint
  (`diffuseRemap`, linear). Scale is the layer's usual field.
- **Props:** the **Props** button (middle of the menu bar) opens the panel.
  All props draw instanced with their albedo, lit like the terrain (no normal
  maps or wind). A circle on the ground shows the brush; `[` and `]` resize it.
  *Paint* scatters the chosen prop over the circle, on the ground, with random
  turn; *Erase* removes every prop in it. *Select* picks the prop clicked
  (ringed): drag it to move it along the ground, turn it 15° or 90°, make it
  smaller or bigger, drop it to the ground, or delete it (Delete key). Props
  are replaced, never changed in place, and the list is rewritten only when it
  differs from the last load or save, so an unedited map keeps its props byte
  for byte.
- **Playable area:** Map > Areas edits the map's one playable area (FA maps had
  a list of script areas; the extra ones were never saved). Type the edges, or
  drag a rectangle on the map; it snaps to 4 m with rounding on.
- **Undo:** Ctrl+Z / Ctrl+Y undo and redo each brush stroke, prop drag, prop
  button, texture pick, tint and playable-area drag, through the editor's own
  undo list. An undone prop edit counts as unsaved only if it differs from the
  last save.

Command line checks, each followed by `-menusave` or `-saveto`:
`-testmarkers` (a spawn and an alloy spot added at the centre, one alloy spot
removed), `-testlayers` (layer 2 to Winter `dirty_ground`, layer 1 scale
doubled, the texture picker opened then closed, logging how many of the
terrain's layer textures went missing each time; it should be 0), `-testprops` (25 Highlands trees painted at the centre, every prop
within 40 m of a point 120 m east erased), `-testtools` (19 PASS/FAIL checks
of the Select tool, a paint stroke, a texture pick, a tint and a drawn
playable area, each undone and redone through the editor's undo; leaves the
playable area at 200-824 m, one prop moved 20 m east and one deleted). `-teststamps` (the 17 built-in stamps
made, a preview shown and cleared, Peak raised by 80 m, Plateau levelled and
Crater placed through the symmetry, all undone and redone, and a made stamp
saved and deleted) and `-testregen <seed>` (a 320 m box at the centre
regenerated in Highlands style; checks the ground outside the box is
unchanged and undo restores it; add `-testregen-before` to leave it undone,
for a before-and-after screenshot pair).

`-newmapui <name> <before.png> <after.png>` opens New map the way the start
screen does, screenshots it, fills it in and runs its Create button's code;
`-mymaps <dir>` uses another maps folder for one run without saving the
setting. `-view` also takes `untextured`, `normals` and `layermask`.

`-teststamps` and `-testregen 5` on Two Step Shuffle: all pass (2026-12-15).
A Peak at 80 m raises the ground by 79.9 m, and the area takes 4.5 s.

Sculpt's Splines, Paint and Erosion tabs have their own checks. Each one
waits for the map, sets mirror symmetry, runs, saves a screenshot, puts the
symmetry back and quits, printing `Sanctuary test <name>: PASS|FAIL ...` lines:

- `-testsplines [shot.png]`: a cliff (height, face angle, low side
  untouched, the mirror copy matching to the millimetre, ground outside the
  reach unchanged, regions painted), a ridge, riverbed and path, then undo/redo.
- `-testerosion [shot.png]`: weathers a box and checks that the volume is
  unchanged, the mirror copy matches, ground outside is untouched, spawns and
  alloy spots in reach keep their ground, the brush with scree, and undo/redo.
- `-testpaint [shot.png]`: the guessed rules put rock on steep ground and keep
  it off flat ground, then the generated tint (changed, symmetric, undoable).

On Two Step Shuffle (2026-12-15): splines 11 of 11, erosion 9 of 9 (13 of 13
protected spots kept), paint 6 of 6.

`-guideshots <dir>` takes the screenshots for `docs/guide`: with `-sanmap` it
opens each panel, tab, toolbar window and view in turn; without a map it takes
the start screen and New map.

`-testtools` on Two Step Shuffle: 19 of 19 pass, and the saved map differs from
the original in exactly the area and the two props. Saved into the game, a
skirmish's playable area reads 200-824 m: points at 210 and 815 m are inside,
190 and 830 m outside (2026-11-09). The mouse handling itself (the drags, the
circle following the cursor) has not been run: the scripts call the same
edit functions the mouse does, and nobody has used it by hand yet.

Checked: on Forge and Alpha 7 the marker files diff exactly as intended;
the layer edit diffs exactly; Forge's 63,538 props load, and paint, erase and
save diff exactly. All three edits saved together onto a copy of Two Step
Shuffle start a skirmish against the AI with nothing in the game's log, and
the new alloy spot is where it was put (2026-11-09). The new trees and the
erased circle weren't found in the game's camera view; only the alloy spot was
seen.

## Clicking through the UI

`SanctuaryMapEditor.exe -sanmap <map> -uitour <out dir> -quit` opens each
tab and menu, presses every button and toggle that doesn't open a file
dialog, a browser or quit, and writes `tour.txt` (each press, and any
exception or error it caused), a screenshot of every page, and `texts.txt`
(every UI text in the scene, shown or hidden). Nothing is saved. Its first
run found the Markers tab broken (a page deleted with the FA code) and the
Props button covering File > Open; it now passes with no problems.

FA-only controls still shown after 6a/6b were hidden by
`StandaloneCleanup.SanctuaryUiPass` and `ToolPage`: Map > Armies (FA teams,
factions, colours, AI plans), Markers > Chains and the AI marker layers,
FAF marker import/export, Terrain > Type (FA terrain types), FA water
shader inputs, and Textures > Tools (FA stratum templates).

## From the game's own map editor

The game ships its map editor's code (`Trebuchet.dll`, `EM.MapEditor.*`) but
not its UI: the build's only scene is Main, and `MapManager.mapEditor` is a
scene setting. It can't be switched on, but it shows what the game's terrain
gets and what its editor edits. Taken from it (2026-11-10):

- **Texture orientation:** the game's `TGALoader` skips the TGA descriptor
  byte, so every map's rows run bottom-up whatever the header says. The
  editor used to honour the 0x28 "top-left" flag that ~120 shipped and
  converted maps carry, and showed them mirrored north-south. Measured:
  stratum layers line up with slope and height only read bottom-up, on dev,
  converted and generated maps alike.
- **Tint:** `tint_colors.tga` is the terrain's `_TerrainTintTexture`;
  generator maps are a flat 127 (neutral). How it applies is in the shader
  (below).
- **Masks:** stratum masks blend over their whole 0-1 range; FA's XP terrain
  path showed only values over 0.5. Full range raised the match with White
  Desert's preview (brightness pattern correlation 0.45 -> 0.56).
- **Pathability:** `MapUtils.IsValidTerrain`: blocked if any cell in the 3x3
  around has a normal over 30 degrees (normal from heights one cell either
  side), or within 2 cells of the edge.
- **Lighting and water fields:** `MapEditorLighting.ApplyValuesToMap` and
  `MapEditorWater.OnValueChange`, with the same clamps.
- **Heightmap PNG:** `MapEditorTerrain.ExportPngHeightmap`: 16-bit, north up,
  0-1 = the map's height range. Unity's `LoadImage` reads 16-bit PNGs as 8
  bits (a round trip lost up to 2 m), so `SanPng` reads them.
- **Decals:** `{blueprintPath, transforms}` per type; There Is Time draws its
  alloy spots as `alloy_spot.sandecal` decals, separate from the markers.

### The game's terrain shader

First read on 2026-11-10 from the compiled shader (D3D11 bytecode in
`sharedassets0.assets`). In December 2026 the game's team OK'd reading their
source to make the editor match, so it was checked against the source in
their art repository (`SanAssets`, `Content/Sanctuary/Shaders/Terrain/`)
and the game's map loader. (Until the HDRP move, no game code was copied;
see "HDRP and the game's own rendering" below for what is now.) The maths
below was reimplemented in `SanctuaryTerrain`
(`TerrainAlbedoXP`, `SanBlend`), `SanctuaryTerrainLook` and
`SanctuaryMapLoader.BakeLayer`. The game renders with HDRP; per pixel, in
linear light:

- **Layer colour (near):** albedo x 2 x `diffuseRemap.rgb`.
- **Masks:** remapped per channel, saturate((m - maskRemapMin) /
  (maskRemapMax - maskRemapMin)); R metallic, G occlusion, B height,
  A smoothness.
- **Blend:** base layer, then layers 1-8 in order. A layer with weight w and
  height H over the running height A: t = saturate(saturate(H - A) - 1 + 2w),
  t = saturate((t - 0.217637) x max(HT, 0.5) + 0.217637),
  b = w + saturate(HT) x (t - w), with HT = max(`heightTransition`², 0.0001)
  (default `heightTransition` 0.5). w >= 0.99 replaces outright.
- **Far pass:** the same blend again with each layer's `tileSizeFar`, colour
  albedo x lerp(1, 2 x remap, remap.a) (so a layer whose remap alpha is under
  1 is paler far away), and height lerp(far-tiled mask, near height,
  `heightFarNearBlend`). It fades in from `fadeStartDistance` over
  `fadeDistance` metres from the camera (defaults 1 and 128; the shipped maps
  use 30/50 to 80/250). At the usual camera distance only the far pass shows.
- **Tint:** colour x 2 x `tint.rgb`, per channel, in linear light (the TGA is
  loaded as linear). 0.5 leaves a channel as it is; unequal channels tint the
  ground that colour, up to x2. Shipped maps use it as a colour wash (White
  Desert brown, There Is Time near white).
- **Tint alpha:** only smoothness, + (2a - 1): 0 is fully matte, 128 keeps
  each layer's own smoothness, 255 is glossy (with screen-space
  reflections). The newer shipped maps use 0, and the game's team recommends
  0; the generator and New Map write 0.
- **Wet ground:** with S = saturate(saturate(H - 0.5) - 1 + 2 x
  saturate(4 x (waterLevel - y) + 0.8)), colour x lerp(1, 0.6, S): x0.6 under
  water, fading out by 0.2 m above it. A map without water counts as level 0.
- **Under water:** the colour lerps to a depth gradient texture, smoothness
  towards 0.3; the editor's water draws its own colour instead.
- **Lighting:** HDRP lights with the map's sun (tint x lux x colour
  temperature), the light of its sky image at `skyboxExposure` turned by
  `skyboxRotation`, and a fixed camera exposure, 1 / (1.2 x 2^(`exposure` -
  `exposureCompensation`)). HDRP bakes the sky's ambient light from the sky
  drawn at its intensity and clamped per pixel to the half-float maximum,
  which cuts off the sun baked into the kloofendal sky. The sky's light is
  darkened by the ground's ambient occlusion: each layer's mask green
  through `maskRemapMin/Max.y`, height-blended like the colours (most
  layers average 0.55-0.75, so this matters most on low-sun maps, where the
  sky does most of the lighting). The sun's angles are used as they are,
  however low. Then the game's own
  `PlayableAreaFog` pass blends towards the sky's colour by distance
  (`linearFog*`) and height (`heightFog*`), and its fixed grading (gain
  1.124, a tiny lift) and HDRP's ACES tone mapping finish it. Under fog of
  war, ground nobody sees is blended 80% towards a desaturated blue-grey
  copy of itself.

Since v0.3.13 the editor draws all of this with the game's own terrain
material and HDRP (see "HDRP and the game's own rendering" below); the
editor's earlier re-implementation of it in a built-in pipeline shader is
gone. The **FoW** button on the toolbar (or `-fow`) shows the fog-of-war
look.

What came from where in the game's code:

| Fact | Source (game's repositories) |
|---|---|
| HDRP Lit terrain, alpha clip 0.5 | `TerrainLit.shadergraph` |
| Near colour, mask remap, height blend and its 0.217637 midpoint | `TerrainSG_Splatmap.hlsl` (`TerrainSplatBlend_float`, `RemapMasksCustom`, `heightlerpUnreal`) |
| Far tiling, far colour, far height blend | `TerrainSG_Splatmap.hlsl` (`TerrainSplatBlendFar_float`) |
| Near/far fade by camera distance | `TerrainLit.shadergraph` |
| HT = max(heightTransition², 0.0001); far tile and remap uniforms | `MapManager.cs` (stratum material setup) |
| Defaults: heightTransition 0.5, fade 1 / 128, heightFarNearBlend 0.5, tileSizeFar 1 | `SanMap.cs`, `SanMap.Components.cs` |
| Layer ambient occlusion = blended mask green (remapped), applied to the sky light | `TerrainLit_ApplyTints.shadersubgraph` (Ambient = Mask.G), `TerrainLit.shadergraph` (Occlusion), `TerrainSG_Splatmap.hlsl` (`RemapMasksCustom`) |
| Sun direction = Euler(`sunDA`, `sunRA`, 0), unclamped | `MapManager.cs` (`SetLightToMap`) |
| Tint x 2 per channel; alpha as 2a - 1 smoothness | `SampleTintMap.shadersubgraph`, `TerrainLit_ApplyTints.shadersubgraph` |
| Map TGAs load as linear | `TGALoader.cs` |
| Wet-ground darkening | `TerrainSG_Background.hlsl` (`WaterTintStrength_float`), `SampleTintMap.shadersubgraph` |
| Underwater colour (not modelled) | `TerrainLit_WaterColor.shadersubgraph` |
| Normal tint and holes (`tint_geometry`) | `SampleNormalTintMap.shadersubgraph` |
| Sun, sky and exposure taken from the map | `MapManager.cs` (`SetLightToMap`, `SetMapVolume`) |
| Sun colour = tint x lux x colour temperature | HDRP `HDAdditionalLightData` (`EvaluateLightColor`) |
| Sky intensity 2^EV / 1.2, rotation, per-pixel half-float clamp when baking the ambient light | HDRP `SkySettings`, `HDRISky.shader` (`FragBaking`, `ClampToFloat16Max`) |
| Camera exposure 1 / (1.2 x 2^EV) | HDRP `ColorUtils.ConvertEV100ToExposure` |
| Gain, lift, tone mapping (ACES), bloom, vignette, fixed for every map | `HDRPDefaultSettings.asset`, HDRP `LutBuilder3D.compute`, core `Color.hlsl` (`AcesTonemap`) |
| Linear and height fog towards the sky's colour | `PlayableAreaFog.cs`, `PlayableAreaFog.shader` |
| Fog of war: saturation 0.7, colour (0.4, 0.416, 0.502) at 0.8 | `FogOfWar.shader`, `MapProfile.asset`, `FowRenderer.cs` |
| Layer remap passed as a plain vector (not converted to linear) | `MapManager.cs` (`SetVector(_DiffuseRemapScale, ...)`) |
| Sky light per sky image | integrated from the sky images in `SanAssets` `Environment/Skybox`; only the numbers are in the editor |

`-testfeatures <dir>` checks each tool (pathability, tint paint and undo,
mask export and import, layer reorder, heightmap PNG round trip, decals,
lighting) and logs PASS/FAIL. `Tools~/preview-error.ps1` scores an editor
render (`-previewdebug`) against the game's `preview.png`.
`-layercolours <file>` writes each layer's mean colour as the game draws it
(albedo x 2 x diffuseRemap, sRGB). The generator's preview takes its layer
colours from these, and its light (`Biome.PreviewAmbient`/`Sun`/`Haze`) from a
fit to `-previewdebug` renders of each biome's template map.

The editor caps its frame rate (`SanctuaryFrameCap`): vsync off, 60 fps while
you work, 15 fps in the background, and every 4th frame drawn after 2 s
without input (not in scripted runs). `-fpslog` logs the rates every 5 s.

## HDRP and the game's own rendering

The editor renders with HDRP (Unity 6000.3.27f2, HDRP 17.3.0, Linear
colour space), the same versions as the game. The game's team OK'd copying
its shaders, settings and rendering code into this editor on 2026-12-14
("go for it. we are about to release it all anyway").

**Loaded from the installed game at runtime** (its AssetBundles, by asset
path, through `SanGamedata.LoadGameAsset`): the terrain material
(`RTS_TerrainLit.mat`) and the layer textures, prop materials, the HDRI sky
cubemaps, the FFT water material, mesh and simulation compute shader, and
the marker visuals below.

**Markers and decals from the game's own data** (`SanctuaryGameTemplates`,
`SanctuaryGameMarkers`). The editor reads the installed game's Lua data
(`engine/lua`, the plain-text tables the game itself loads) for the names
of what to draw, and loads those assets from the bundles, so it follows the
game when the game changes them:
- alloy spots: `common/resourceSpot.lua` (`ResourcesInfo.alloys`) names the
  strategic icon (`alloy_spot`), the decal (`alloy_spot.sandecal`) and the
  marker template (`alloyMarker.santp`); each alloy marker is drawn as the
  game builds a resource spot (`resourceSpotTemplateLoader.lua`: the
  template's meshes and materials, and the decal projected straight down,
  at the game's spot scale 2 from `mapUtils.lua`);
- spawns: the commander's strategic icon, named by the unit template whose
  `displayName` is "Commander" (`icon = {shape, tech, symbol}` gives
  `Gameplay/StrategicIcons/<shape>_<tech>_<symbol>_normal.png`, as
  `unitTemplateLoader.lua` does), its team colour an editor red (the game's
  colours come from the lobby, not the map);
- the map's `decals` list: each as an HDRP decal projector with the
  `.sandecal`'s material, size x |scale|, fade and draw distance, as the
  game's `TxRenderSystem_UpdateDecals` sets them up.
The icons replace the editor's old marker meshes (still the click target,
kept the same size on screen), and the Markers panel's Spawn and Alloy
buttons and marker lists show the same icons. Anything missing from the
install leaves the editor's own marker. `-view nomarkers` hides the icons for screenshots.

**Copied from the game's source** (`trebuchet` and `SanAssets` repositories):

| In the editor | From |
|---|---|
| `Assets/Scripts/GameRendering/DeformableTerrain.cs`, `DeformableTerrainQuadtree.cs` | `trebuchet/Assets/Scripts/EM/Map/DeformableTerrain/` |
| `Assets/Resources/Shaders/Terrain/DeformableTerrain.compute` | `trebuchet/Assets/Resources/Shaders/Terrain/` |
| `Assets/Scripts/GameRendering/TerrainBatchRenderer.cs` | written after the game's `TxRenderSystem_TerrainRenderingSystem` and `EM/Rendering/BatchRenderer.cs` |
| `Assets/Scripts/GameRendering/InstancedBatchRenderer.cs` (props) | written after `trebuchet/Assets/Scripts/EM/Rendering/BatchRenderer.cs` |
| `Assets/Scripts/GameRendering/FogOfWar.cs`, `PlayableAreaFog.cs` | `trebuchet/Assets/Scripts/EM/Shaders/` |
| `Assets/Resources/GameShaders/FoW/FogOfWar.shader`, `FowSampleUtils.hlsl` | `SanAssets/Assets/Content/Sanctuary/Shaders/FoW/Shaders/` |
| `Assets/Resources/GameShaders/FoW/RangeRingsSampleUtils.hlsl` | `SanAssets/Assets/Content/Sanctuary/Shaders/Ranges/` |
| `Assets/Scripts/GameRendering/WaterFFT.cs`, `WaterFFTSettings.cs`, `WaterFFTSimulation.cs`, `WaterTerrainValues.cs` | `trebuchet/Assets/Scripts/EM/Map/Water/` |
| `Assets/Scripts/GameRendering/WaterPass.cs` | `trebuchet/Assets/Scripts/EM/Map/WaterPass/` |
| `Assets/Settings/HDRenderPipelineAsset.asset`, `HDRenderPipelineGlobalSettings.asset` | `trebuchet/Assets/Settings/` |
| `Assets/Resources/Volumes/MapProfile.asset`, `ShadowVolume.asset`, `HDRPDefaultSettings.asset` | `trebuchet/Assets/Settings/Volumes/` |
| `Assets/Resources/Shaders/Markers/StrategicIcon.shader` (icon decoding only: magenta team colour key; resource icons' red outline and pulsing green glow) | written after `SanAssets/.../Shaders/StrategicIcons/StrategicIconUtils.hlsl` and `StrategicIcon_Resource.shadergraph`; the game's own icon shaders need its icon renderer's data, so they can't be used as they are |

Each copied file says at its top what, if anything, was changed. How the
editor drives them (`SanctuaryHdrpTerrain`, `SanctuaryHdrpLighting`,
`SanctuaryHdrpWater`, `SanctuaryProps`) follows the game's `MapManager`
(`SetLightToMap`, `SetMapVolume`, `UpdateSceneWater`) and `MapShadows`.

**Scale.** The editor's world is the game's at 1/10 (FA heritage), with the
map spanning z = -length..0. Distances and tilings the game sets in metres
are scaled by 0.1 (or tilings by 10) where they are applied.

**Editor visuals under HDRP.** HDRP has no camera stacking and no
`OnRenderObject`, and the old terrain shader that drew the editor's overlays
is gone. So:
- the editor's GL line drawing (areas, marker connections, spawn ranges,
  chains, ruler) goes through `OverlayGL`, drawn by `OverlayPass` after
  post-processing on the main camera (the old LinesCamera is gone);
- the terrain overlays (brush, grid, centre lines, slope, terrain types,
  mask view, pathing/build) are `TerrainOverlayPass`, a screen-space pass
  that rebuilds each pixel's world position from depth and touches only
  the terrain surface;
- "hide stratum" zeroes the hidden layers' mask channels as the masks are
  copied to the game material;
- the editor's own simple shaders (markers, selection, unlit colour, lines,
  the fallback prop shader) are rewritten on HDRP's shader library
  (`Assets/GFX/Shaders/HdrpLegacy.hlsl`) under their old names.

Debug flags: `-hdrpdebug` (logs the resolved lighting, volumes, cameras and
terrain material), `-hdrpdepth` (shows the depth buffer), `-disable
fog,paf,ao,contact,bloom,vignette,sky,sun,shadows`, `-cam x,z,zoom,pitch,yaw`
and `-view grid,build,ai,lines,slope,maskN,hideN,nomarkers` (for screenshots).

**Removed with the move.** The built-in pipeline's leftovers are deleted:
the deferred shading override and `SanctuaryPhysical.cginc`, the image
effects (`Standard Assets`), the planar water reflection cameras, the glow
and LOD test components, the layer occlusion array, the old terrain look
globals and their comparison flags (`-nofar`, `-notint`, ...), and unused
FA shaders, materials and prefabs (decal, prop, unit, icon and wave
shaders).

## Release zip

`Tools~/package.ps1 [-Version v0.1] [-NoBuild]` builds and writes
`release\SanctuaryMapEditor-<version>-win64.zip` (about 93 MB): the exe, Unity's
runtime, LICENSE.md and a short README.txt. Publishing it as a GitHub release
is a separate step.

## What's next

- **Rendering:** the editor now draws with the game's own HDRP terrain,
  lighting, volumes, props, water and fog of war. Not yet: the water's
  shore-wave VFX, shadows on props whose mesh isn't in the game's bundles,
  and the old terrain debug views (textures off, normals, roughness, AO),
  which lived in the old terrain shader.
- **Unity version:** 6000.3.27f2 with HDRP 17.3.0, the game's own
  versions, so its compiled shaders and assets load.

## Building

Needs Unity 6000.3.27f2 (install it through Unity Hub) and a signed-in Unity
licence (the free Personal licence will do).

```
"C:\Program Files\Unity\Hub\Editor\6000.3.27f2\Editor\Unity.exe" -batchmode -quit ^
  -projectPath . -executeMethod SanctuaryBuild.Build -buildPath Build -logFile build.log
```

This writes `Build\SanctuaryMapEditor.exe`. The same build is on the
**Build > Sanctuary Map Editor (64bit)** menu in the Unity editor.
