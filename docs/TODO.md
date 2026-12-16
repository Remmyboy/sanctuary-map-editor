# To do

## Unit wrecks (and placed units)

Maps can't place wrecks yet: the game has nowhere in a map to read them from.

- `RunMapSetup` (`common/mapUtils.lua`) only spawns `props`, each through
  `ReadPropBlueprint(path)`. That reads a file from disk, and the game only
  caches files from `engine/lua`, `.sanmap` files and its own bundles
  (`FilesCache.cs`), so a map can't ship its own prop blueprint.
- Wreck templates (`<unitId>_Wreckage`) are built in memory by
  `templateLoader.lua` from `defaultWreckage.santp`, not read from files.
- The map's `groups` are only spawned by scenario scripts, as live units
  (`scenarioBuilder.lua` has `ReplaceGroupWithWrecks`).
- Suggested game-side change: a `wrecks` list in the sanmap and a loop in
  `RunMapSetup` calling `CreateWreckage(unitId .. "_Wreckage", pos, rot)`.
  The game ignores sanmap keys it doesn't know, so the editor could write
  the list before the game reads it.
- Editor side once that exists: a Wrecks tool like Props (pick a unit, place,
  rotate), drawn with the unit's `LOD0` mesh and material from the bundles.

## Match the game exactly (parked)

- Shore waves.
- Shadows for props without game materials.
- The Roughness and AO debug views: the game's terrain shader doesn't hand
  either out, so the View menu hides them. Untextured, Normals and Layer
  Mask work (2026-12-15).

## Climate per area (later)

Mark an area's temperature (or wetness), and textures, tint and props
follow it: snow and bare rock up high or in the cold, lusher ground in the
warm and wet. It would drive the Paint tab's rules and the prop scatter from
one setting instead of per layer.

## Done

- Terrain stamps, a stamp maker and regenerating an area: the Sculpt tool
  (2026-12-15). Stamps from the game's own maps aren't in yet; **Capture**
  takes any piece of a loaded map as a stamp.
- Spline cliffs, ridges, ramps, riverbeds and paths with painted regions;
  texture rules and a generated tint; erosion that keeps the ground's
  volume: the Sculpt tool's Splines, Paint and Erosion tabs (2026-12-15).
  Splines aren't saved with the map yet.

## Ask for changes in plain words (idea)

A text box ("add a ridge between the north bases", "make the middle
snowier", "scatter rocks around the alloys"). An LLM would turn the request
into the editor's own operations (stamp, paint a layer, place props,
regenerate an area), each one undoable. Needs the operations above as
callable commands first, and an API key from the user.
