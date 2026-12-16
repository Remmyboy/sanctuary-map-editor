# Using the Sanctuary Map Editor

> **Unofficial.** A personal project, not affiliated with or endorsed by the
> developers or publishers of Sanctuary: Shattered Sun.

**The full guide is [docs/guide/index.html](guide/index.html)**: screenshots
of every panel, every setting explained, a searchable hotkey list. Open it in a
browser. This page is the short text version.

## Getting started

Unzip the whole folder, then run `SanctuaryMapEditor.exe`. It finds the game
through Steam. If it can't, set the game folder in **Edit > Preferences**.

- **Open a map:** **File > Open** and pick a `.sanmap`. The game's own maps
  are in `Sanctuary_Data\Maps` in the game folder.
- **Start fresh:** **File > New Map** for a blank map, or **Generate** for a
  finished one (see below).
- **Save:** **File > Save**. The editor backs up whatever it overwrites to
  `%LOCALAPPDATA%\SanctuaryMapEditor\Backups` first. **Save As** asks where
  and for a name, and copies the map into a new folder of that name there.
- **Your maps folder:** new maps, kept generated maps and Save As go to the
  game's Maps folder unless you pick another with **Change...** in the
  Generate window. The game only lists maps in its own Maps folder, so copy
  a map there to play it.
- **Play it:** restart the game. It only looks for maps when it starts.
- **Updates:** when a new version is out, a card in the bottom-right corner
  offers to update. **Update now** downloads it, closes the editor and
  reopens it on the new version. Your maps, backups and settings stay as they
  are. Save your map first: if it has unsaved changes, the card asks before
  going ahead.

**Ctrl+Z** undoes and **Ctrl+Y** redoes, for everything.

## Moving around

| | |
|---|---|
| Zoom | Mouse wheel (zooms towards the cursor) |
| Pan | Drag with the middle mouse button |
| Rotate | Hold **Space** and move the mouse |
| Reset the view | **Home** |
| Grid on/off | **G** |
| Slope view | **Ctrl+G** |

## The left rail

Each icon opens a tool. Map, Terrain, Textures and Markers open in the panel
beside the rail; Props, Sculpt and Generate open as windows.

### Map

The map's name, description and author. The lobby reads the description,
and the author is saved in the map for the game to show later. Whatever you
type as author is also filled in for your new and kept maps. **Areas** sets
the playable area: type the
edges, or drag a rectangle on the map.

### Terrain

Sculpt the ground with a brush. Pick a brush shape, then a mode:
**Standard** moves the ground towards the target height and stops there,
**Flatten** levels it to the average under the brush, **Blur** softens it
and **Sharpen** does the opposite.

- **Lower instead of raise:** hold **Alt**.
- **Smooth as you go:** hold **Shift**.
- **Brush size:** hold **B** and drag.
- **Strength:** hold **V** and drag.
- **Rotate the brush shape:** hold **E** and drag.
- **Switch mode:** keys **1** to **4**, or **Tab** for the next one.

**Picking heights from the map.** Hold **Ctrl** and click the ground:

- **Ctrl+left-click** sets the target height.
- **Ctrl+right-click** sets the lowest height the brush will go to.
- **Ctrl+middle-click** sets the highest.

**Q** and **A** (or **+** and **−**) nudge the target up or down a step.
You can also type all three in the Terrain panel.

Min and max are limits: nothing the brush does goes outside them. The
three always stay in order. A new target widens the range to include it,
and a min or max that shuts the target out pulls the target inside the
range, so you can see it in the panel. If Standard seems to do nothing,
look at the target box: the ground is probably already at that height.

**Making a plateau, or raising a sea bed.** Set the target to the height
you want, by typing it or Ctrl+clicking a spot that's already there. Then
paint with **Standard**: the ground rises to that height and stops, so
it comes out flat instead of piling into hills. Ground that's higher
than the target gets cut down to it, so keep the brush off it. Finish with
**Blur** around the edges so the slopes look natural.

The **Water** tab turns water on and sets its height. You can import and
export the heightmap here as a 16-bit PNG, `.raw` or `.r16`.

### Textures

A map has nine texture layers. Each one paints over the layers before it.

- Pick a layer and paint it on with the brush.
- Click a layer's texture to swap it for another one.
- Use the arrows to reorder layers. What you've painted moves with them.

### Markers

Spawns and alloy spots. Click **Spawn** or **Alloy**, then click on the map
to place one. Click the button again to go back to selecting. **Delete**
removes what's selected.

### Props

Trees, rocks and so on.

- **Paint:** pick a prop from the list, then click or drag on the map.
- **Erase:** removes props under the brush. You can limit it to the prop
  type you've picked.
- **Select:** click a prop to pick it, drag to move it, or use the buttons to
  turn, scale, drop it to the ground or delete it.
- **[** and **]** resize the brush.

While a props tool is on, the terrain and texture brushes stay out of the
way. Picking another tool on the rail turns the props tool off.

### Sculpt

Shapes the ground a piece at a time. It has six tabs.

**Stamps:** ready-made hills, mountains, ridges, plateaus, cliffs, ramps,
craters, valleys, canyons and volcanoes.

1. Pick a stamp, then **Raise**, **Lower** or **Level**. Level flattens the
   ground around the stamp to its rim first, which suits plateaus and
   cliffs on a slope.
2. Set the size, height, turn and edge fade. A preview follows the cursor
   and a ring shows where each symmetric copy will land.
3. Turn on **Place on the map** and click. **[** and **]** change the size,
   comma and full stop turn it, and holding **Alt** swaps Raise and Lower.
   **Esc** stops placing. Ctrl+Z undoes a stamp.

**Capture** takes the ground inside the circle as a new stamp, saved under
**My stamps**.

**New stamp:** makes a new stamp from a kind (hill, mesa, cliff, dunes,
rocks and so on) and a seed. Roughness, erosion, terraces, sharpness and
stretch change its look, and the preview updates as you move them. Try it
on the map, or save it to **My stamps**. New seed gives a different stamp of
the same kind.

**Regenerate area:** reruns the map generator inside a box.

1. Click **Draw a new box** and drag it out on the map.
2. Pick a style, a biome, the relief and a seed.
3. Choose what to replace: ground, textures, props, or any mix. **Edge
   blend** is how wide the fade into the old ground is. "Raise or lower the
   new ground to meet the old" keeps the new ground at the old height at the
   edge.
4. Click **Generate**. **Try another seed** swaps the last result for a new
   one, and Ctrl+Z undoes the whole area.

Ground outside the box (and its symmetric copies) stays as it was. Textures
only change on layers that use the same textures as the chosen biome.

**Splines:** lay a curve on the map and the ground along it takes a shape.

- **Cliff:** a steep step. The high side (left or right of the way you
  drew it) is raised by **Height** out to **Width**, then eases back down.
- **Ridge:** a crest **Height** tall and **Width** across.
- **Ramp:** levels a band **Width** across, rising evenly from the ground
  at the first point to the ground at the last: the way up a cliff.
- **Riverbed:** a channel **Height** deep with a flat bed and sloping banks.
- **Path:** levels a band to the ground along the curve, smoothed out.

1. Pick a kind and turn on **Draw on the map**. Click to add points; the
   curve runs through them in order. Drag a point to move it, right-click
   it or press **Delete** to remove it. The shape shows on the map as you go.
2. **Edge softness** rounds the foot and lip, **Roughness** makes the edge
   wander. Selecting a point gives it its own height (2x is twice as tall
   there, 0 fades the shape out).
3. **Paint the face, top and foot** puts a texture layer on each part of a
   cliff (banks and bed of a riverbed, slopes and crest of a ridge).
4. **Apply** (or **Enter**) makes it real. Change the spline afterwards and
   the applied one comes back off, so you can adjust and apply again.
   **New spline** starts another. Ctrl+Z undoes an applied spline.

**Paint:** texture rules by the shape of the ground. Each rule shows one
layer where the slope and height are in its ranges, optionally only in
hollows or on ridges, with a blend width. Rules run top to bottom, so later
ones paint over earlier ones. **Start from the map's layers** guesses
rules from the layers' texture names (grass on the flat, rock on steep
ground, sand by the water). **Paint the rules** applies them to the whole
map or to a box. **Generate tint** builds the map's tint from the ground:
darker in hollows and under higher ground, lighter on ridges, warmer on
slopes facing the sun. **Blend joins** evens out the colour where layers
with different-coloured textures meet.

**Erosion:** rain wears the ground: gullies on slopes, and what they carry
laid down further on. Ground is moved, never lost: the total volume stays
the same, and the status line reports it. Use the **Brush** (hold the mouse
on the map) or **Weather a box** with a **Time** slider. **Scree** also lets
ground steeper than the talus angle slide down, for loose slopes at the
foot of cliffs. Ground around spawns and alloy spots (**Keep around**)
doesn't move.

Splines, painting and erosion all follow the Symmetry menu. Where a shape
crosses a mirror line it meets its own copy, and the two add together.

### Generate

Makes a complete, playable map from a seed.

1. Pick a size, a match (1v1, 2v2v2, FFA 4 and so on), a style, a biome and
   a symmetry. You can pick more than one of each, and each map gets a
   random mix of what you picked.
2. Click **Generate** for one map, **Reroll** for a new seed, or
   **Roll N random maps** for a batch of previews to choose from.
3. Click a thumbnail in the history to see that map. **Open** loads it in
   the editor.
4. **Keep** saves it into your maps folder under the name you type, and
   opens that copy.

Generated maps live in a temporary folder until you keep them. Old rolls are
cleared the next time the editor starts, except ones you've saved. To be
safe, always use **Keep** for anything you like, or tick **Save every map I
generate there** to have each roll copied into your maps folder as it's
made. **Change...** picks the maps folder.

A generated map remembers its symmetry: opening it (or a kept copy) sets
the Symmetry menu to match. Every map you save remembers its symmetry the
same way.

**Fine-tune** adjusts how many resources, props and how much height
variation a map gets.

## The View menu

Centre lines, the grids and slope draw over the terrain. **Untextured**
shows the bare ground shape lit from the north-west, **Normals** colours it
by which way it faces, and **Layer Mask** shows where the texture layer
picked in Textures is painted (layer 1 if none is picked).

## The top bar

These buttons are along the top right once a map is open.

- **Pathing:** click to cycle the overlays. Red shows where ground units
  can't go (slopes over 30°), green shows where buildings fit, then off.
- **Points:** puts beams on spawns and alloy spots so they're easy to see.
- **Icons:** shows or hides the triangle icons over alloy spots. Hidden ones
  can still be clicked.
- **Light/water:** sun direction, colour and strength, fog, and water
  settings. The editor previews the sun; the game draws the rest.
- **Tint:** paints a colour wash over the ground, to warm, cool, darken or
  lighten it.
- **Masks:** imports or exports where a texture layer shows, as a greyscale
  PNG.
- **Decals:** adds and removes decals. The editor can't draw them, so each
  shows as a ring.
- **Presets:** swaps all nine texture layers at once for a ready-made look
  (Highlands, green Highlands, Winter, Desert) without changing where
  they're painted. **Save preset** keeps your own.
- **Detail:** the fine ridges the game draws over the terrain. They don't
  follow terrain edits, so saving clears them wherever you've changed the
  height. **Clear all terrain detail** wipes the lot if reshaped areas look
  odd in game.

## Good to know

- Colours are close to the game's, but not exact. Check in game before
  calling a map finished.
- If something goes wrong after a save, the previous files are in the
  backups folder above.
