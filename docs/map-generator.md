# Map generator

Generates playable Sanctuary: Shattered Sun maps (`.sanmap` folders) from a
seed. The code is in `Assets/Scripts/Sanctuary/MapGen/` (plain C#, no Unity
dependency) with a command-line front end in `Tools~/SanMapGen`.

```
dotnet run -c Release --project Tools~/SanMapGen -- --seed 42 --size 512 --players 2
```

Options: `--size 256|512|1024|2048|4096`, `--players 2-16` (at most 4 on 256 m,
8 on 512 m, 16 on 1024 m and up), `--teams N` (players split evenly; default
two teams for an even count, free for all for an odd one) or `--ffa`,
`--style Highlands|Canyons|Rift|Crater|Lakes|Coast`, `--biome Highlands|Desert|Winter`,
`--symmetry Point2|MirrorX|MirrorZ|Diagonal` (two teams) or `Quad|Rotate`
(four teams), `--resources/--props/--relief` multipliers, `--no-erosion`, `--count N`, `--out DIR`, `--debug` (also writes
`debug_walk.png` and `debug_lanes.png`). By default it writes to the game's Maps folder (or
`SANCTUARY_MAPS`) and will not overwrite a folder it did not make (one without a `.mapgen` file).

## In the editor

The **Generate** button in the menu bar opens the generator window, on the
start screen too. **Generate** makes the seed and opens it at once (about
3 s for a 512 m map). The editor runs the generator in `SanMapGen\SanMapGen.exe`,
the command-line tool published next to it (self-contained and trimmed,
about 14 MB), because Unity's Mono runtime runs it several times slower than
.NET; the tool reports back with a `--result` line. Without the tool (or with
`-gen-inprocess`), the editor generates on a worker thread itself; **Reroll** does the same with a new
seed; **Roll 4 previews** makes four seeds' previews to pick from. Each roll
is kept in a history strip; **Open** reopens one. Rolls live in a scratch
folder (`Application.temporaryCachePath/MapGen`) until **Keep in Maps**
copies the shown roll into the game's Maps folder under a name and opens
that copy. A kept map has no `.mapgen` marker, so the generator never
overwrites it. For screenshots: `-generate <seed> [-gen-style X] [-gen-biome X]
[-gen-players N] [-gen-teams N] [-gen-size N] [-gen-roll4] [-gen-closed]
[-gen-cam x,z,zoom,pitch,yaw] -screenshot out.png -quit`.

## Sizes, players and teams

Every team gets one image of the map under its symmetry, so all teams start
alike. Two teams use a half-turn or a mirror; four teams a quarter turn (on
the square) or a round map; any other number of teams (3, 5, 6, 7, 8 ... 16,
free for all included) a turn by 360/teams degrees on a round playing area,
with scenery or sea filling the square's corners. Turns other than quarter
turns land between heightmap vertices, so those maps are made symmetric by
sampling: the checks allow 0.35 m between images on walkable ground and,
because grid walking distances favour some headings, 6.5% instead of 3%
between opposing players' resource distances. Teammates' starts are spread
across their team's part of the map as far from every other start as they
can be; front and back seats may differ (reported, not an error).

2048 m and 4096 m maps play on their whole terrain (no scenery rim; an
8192 m terrain is past anything the game ships). Alloys follow the player
count, as on the shipped maps: about 20 a player on a 1v1, ~12-15 on
crowded team maps, a little more where each player has more room (a
16-player 2048 m map gets ~230).

## Styles

- **Highlands**: low ground with plateaus (42%) and high plateaus (13%).
- **Canyons**: the reverse: mostly high ground, cut by low valleys.
- **Rift**: a canyon river between the sides with fords and a central crossing; some plateaus.
- **Crater**: a lake (frozen in winter) in a walled crater with passes; some plateaus.
  On round maps the river becomes one spoke per team, meeting at a central
  crossing.
- **Lakes**: lowland lakes (16-24% of the low ground) between the plateaus,
  usually with water behind each base.
- **Coast**: the sea comes in from every edge (or two opposite flanks),
  leaving a coastline of bays, headlands and islands.

Water anywhere (lakes, sea, the ponds in Highlands and some Canyons maps)
comes from the same tier field: the lowest low ground, pulled down near the
coast and behind bases, opened and closed into smooth outlines, small
lakes dried and tiny islands flooded. Resource sites are placed knowing
where the water will be. If water would cut any start or site off, a land
bridge is raised over the shortest crossing: a causeway that swells and
narrows and flares at the shores. Beds shelve from a shallow strand to
about 10 m deep; shores rise over 40-100 m (gentle sandy strands, a few
short rocky banks), and where a plateau meets the water its cliff drops
straight in. In Winter the water is ice: flat, walkable, a few metres down.

## Pipeline

1. **Layout** (`Layout.cs`, `Tiers.cs`). The gameplay plan, made before any terrain:
   - spawns, and each base pinned to a plateau;
   - the ground tiers: a smooth noise field cut at quantiles, so every map
     has the same share of high ground, with anchors pinning bases and
     resource sites to a tier;
   - resource sites (base, natural, outposts, raised plateau sites, a contested centre);
   - the river and its fords, or the crater and its passes;
   - the lane graph: a relative neighbourhood graph over spawns, sites, fords
     and the centre (plus each spawn's two nearest neighbours), minus lanes
     that would cross water away from a ford;
   - a few rock outcrops off the lanes.

   Everything is planned in one symmetry domain and copied to the others.
2. **Terrain** (`Terrain.cs`). Noise relief and a scenic rim outside the
   playable area. The tier map is baked (anchors applied, opened and closed
   so there are no slivers, specks merged), the water is planned on it (and
   land bridges raised), and each tier rises behind a
   cliff of even width, from the exact distance to its edge, with terraced
   strata and a talus apron. Each lane is then routed across the tiers
   (Dijkstra on a 4 m grid, where climbing a cliff costs as much as a long
   detour unless a ramp is already there) and a ramp is cut wherever a route
   changes tier: square to the cliff, sized to the height, placed where it
   fits, fanning out at the bottom. Main lanes go first so the others reuse
   their ramps (routes keep out of the water). Then outcrops, lake and sea
   beds with their shores, the river canyon (width varying along it), the
   crater.
3. **Erosion** (`Erosion.cs`). Droplet hydraulic erosion: each droplet's edits are
   applied at all symmetry images, so the map stays exactly fair. Droplets
   run in parallel in tiles; tiles whose droplets could touch the same cells
   (at any image) never run at once, and the schedule is fixed, so a seed
   gives the same map on any number of cores. A thermal pass follows.
   Ramps, base tops and pads are protected.
4. **Pads**. Base tops, spawns and alloy spots are flattened.
5. **Repair** (`Repair.cs`). On the finished heightmap, anything a ground unit
   can't reach from the first spawn gets a ramp along the cheapest route
   from the reachable ground to it, at every symmetry image. Most maps need
   none.
6. **Paint** (`Paint.cs`). Stratum masks by role (cliff, slope, shore, wet,
   patches, strata), from slope, curvature, flow accumulation, erosion
   deposits and the tiers (plateau tops get their own cover, cliff tops a
   weathered lip). Tint colours add ambient occlusion and broad colour variation.
7. **Props** (`Props.cs`). Forests on gentle wet ground, rocks on scree and
   riverbanks. Spawns, alloys and the running surface of ramps stay clear.
8. **Validate** (`Validate.cs`). Walking routes between spawns and to every
   alloy, flat and dry alloys, exact symmetry, and the walking-distance spread to
   each player's nearest 12 alloys, compared between players in the same
   seat on each team (under 3%; 6.5% on round maps).
9. **Write** (`Generator.cs`). The lighting, water and stratum textures come from
   the biome's template map in the player's own Maps folder, read at
   generation time, so no game data is copied into this repo. Then the
   heightmap, the four TGAs, markers, the alloy decals, props,
   `.config` and `preview.png` are written.

On a 16-core PC a 512 m 1v1 map takes about 2.5 s, a 1024 m map about 5 s,
a 2048 m map about 8 s, and a 4096 m map 11-21 s (more where many ramps
need cutting); 1024 and 2048 use about 2 GB of memory, 4096 about 4 GB and
a ~400 MB folder with around 300 000 props. The editor takes the same time,
plus loading the map, since it runs the same tool.

## Provenance: what was taken from the game

The generator contains **no game source code and no game assets**. The look
of each biome comes from the shipped maps on the player's machine at
generation time.

The facts below were learned by reading the game's code (the TrebuchetTeam
repository, not public) and are used as **numbers and rules only**. The
game's team OK'd reading their code for this and sharing the result
(December 2026); this table records what came from where:

| Fact used | Where in the generator | Learned from (game repo) |
|---|---|---|
| Land units walk on slopes up to 30°. The check uses central differences over a 3×3 area. Land needs height ≥ water level. | `Validate.WalkableSlope` (kept at 22° for margin); the water test | `NavmapUtils.cs`, `lua/common/navigationLayers.lua` |
| The navmap is `(res-1)/16` chunks of 16 cells, one cell per metre | terrain sizes are powers of two | `Navmap.cs`, `NavmapConstants` |
| Building placement needs slopes under 9° and corners above water. Alloy spots are 2×2, rounded to whole metres, and clear the slope rule. | alloys planned on whole metres; pads flattened | `lua/script.lua` / `placementUtils.lua`, `resourceSpotTemplateLoader.lua`, `mapUtils.lua` |
| Alloys are the only resource type | only `Alloys` markers are written | `lua/common/resourceSpot.lua` |
| Map props do not block movement or building and cannot be reclaimed | props are scenery and may sit near lanes | `propTemplateLoader.lua` |
| Layer blending: the masks are per-layer opacities applied 1→8 over layer 0, not normalised | `Paint.cs` writes independent opacities | `TerrainSG_Splatmap.hlsl` |
| `tint_colors` RGB is a ×2 albedo multiplier per channel (128 neutral; unequal channels tint the colour). A adds 2a − 1 to smoothness: 0 is matte, 128 neutral, 255 glossy | tint written around 128; A = 0 (matte), as on the newer shipped maps and as the game's team recommends | `SampleTintMap` / `TerrainLit_ApplyTints` subgraphs |
| `tint_geometry` R and G form a normal tint, with (128,128) flat. **B is terrain alpha: under ~128 cuts a hole.** | written as 127,127,255,255 | `SampleNormalTintMap` subgraph |
| Map decals render; their projectors point down | alloy-spot decals written with the stock rotation | `mapUtils.lua`, `decalTemplateLoader.lua` |
| Required JSON: 9 stratum layers; `props`, `decals`, `markers`, `armies` and `areas` present even when empty; `PlayableArea` as `{x,y,width,height}` | `Generator.Write` | `SanMap.Load.cs`, `mapUtils.lua`, `area.lua` |
| Heightmap file rows run north-first; TGA rows south-first whatever the header says | writer | `MapManager.cs`, `TGALoader.cs` |
| There is no built-in map generator or lobby hook | (none; this is standalone) | whole-repo search |

The editor's terrain overlays (`SanctuaryPathability.cs`, toolbar button
cycling Off → Pathing → Build) use the same pathing and placement rows:
Pathing now also blocks water and ground outside `PlayableArea`, and Build
shows where structures fit (9°, dry, inside the playable area).

The editor also draws `tint_geometry` now (`SanctuaryTerrainLook.cs`,
`SanctuaryTerrain.shader`, `-nogeometry` to turn it off): its red/green normal
tint over the terrain normal, and holes where blue is under 0.5. On the
installed maps, only The_Forge, There_Is_Time, Two_Step_Shuffle and the old
generator's `~TEAM`/`~FFA` maps carry any detail in it. Comparing it with the
heightmap shows red tilts east, green north. It is mostly a finer bake of the
terrain's own normals.

Most of the file-format facts were already known from reading shipped map
files when the editor was built. The game code confirmed them. The shader
and pathing facts are new.

## Limits and next steps

- The maps have not yet been played in the game. They load in the editor
  (`-sanmap <folder>`).
- Biome looks need the template maps (The_Forge, White_Desert,
  There_Is_Time) to be installed.
- Possible next steps:
  - an editor window ("Generate…") with live preview;
  - more styles (islands, canyons, team maps with shared bases);
  - setting the AI marker layer.
