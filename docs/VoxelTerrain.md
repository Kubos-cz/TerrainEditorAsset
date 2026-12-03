# Voxel Terrain System

This document explains how the voxel terrain in this project works: how terrain data is stored, how it becomes a mesh, how worlds are generated, how the texture atlas is applied, how water and object slots work, how the editor and in-game tools edit it, and the RTS camera and bottom toolbar used to play with it.

All code lives in the `TerrainEditor` namespace. The railroad has its own documents: the track pieces and their geometry in [Tracks.md](Tracks.md), and the rail system (track network, trains, stops, lines, trains tool) in [RailSystem.md](RailSystem.md). The sun, sky, fog and drifting voxel clouds are in [Lighting.md](Lighting.md). How to add engines, rolling stock, placeables, textures and icons is in [ContentPipeline.md](ContentPipeline.md).

| File | Role |
|---|---|
| `Assets/Scripts/Terrain/VoxelTerrain.cs` | One editable terrain grid (a "block"). Stores corner heights, builds the mesh, raycasts, applies edits. |
| `Assets/Scripts/Terrain/VoxelTerrain.Water.cs` | Water levels per column, the water submesh, flood/drain helpers. Same class (partial). |
| `Assets/Scripts/Terrain/VoxelTerrain.Slots.cs` | The 5 object slots of every top face; placing, removing and re-posing objects. Same class (partial). |
| `Assets/Scripts/Terrain/VoxelTerrain.Occupancy.cs` | Footprints and tag rules of placed objects: what a placement would clear or be blocked by (section 8). Same class (partial). |
| `Assets/Scripts/Terrain/VoxelOccupancy.cs` | The column → objects lookup behind the rules (one per world, keyed by world column). Also `VoxelObjectRef`. |
| `Assets/Scripts/Placement/VoxelPlaceable.cs` | Component for prefabs that can go into slots (which slots, slopes, water, tilt, footprint, tag rules). Also `VoxelSlot`, `VoxelSlotMask`, `VoxelWaterRule`. |
| `Assets/Scripts/Placement/VoxelObjectPlacer.cs` | In-game placement of placeables (palette, preview, rotate, place/remove). |
| `Assets/Scripts/Editor/Placement/VoxelSamplePlaceables.cs` | *Tools > Voxel Terrain > Create Sample Placeables*: Tree, Pine, Bush and Rock test prefabs. |
| `Assets/Materials/VoxelWater.mat` | Transparent URP/Lit water material. |
| `Assets/Scripts/World/VoxelWorld.cs` | A grid of `VoxelTerrain` blocks generated from Perlin noise. Owns shared texture/snow/brush settings. |
| `Assets/Scripts/World/VoxelWorld.Vegetation.cs` | Seeded vegetation pass: woods, open fields, trees, pines, bushes and rocks in the slots (section 5). Same class (partial). |
| `Assets/Scripts/World/VoxelClouds.cs` | Blocky clouds drifting above the world, with their shadows ([Lighting.md](Lighting.md)). |
| `Assets/Scripts/Terrain/VoxelTerrainBrush.cs` | In-game (Play mode / build) mouse brush. |
| `Assets/Scripts/Editor/Terrain/VoxelSceneBrush.cs` | Scene view mouse brush, shared by both inspectors. |
| `Assets/Scripts/Editor/Terrain/VoxelTerrainEditor.cs` | Inspector for a `VoxelTerrain`. |
| `Assets/Scripts/Editor/Terrain/VoxelWorldEditor.cs` | Inspector for a `VoxelWorld` (Generate, New Seed, Clear) and the *GameObject > 3D Object > Voxel World* menu item. |
| `Assets/Scripts/Editor/Import/PixelTextureImporter.cs` | Forces pixel-art import settings on textures named `Voxel*`, and imports `Icon_*` textures as crisp sprites. |
| `Assets/Scripts/Camera/VoxelRTSCamera.cs` | RTS camera on the Main Camera: orbit, pan, zoom, edge scroll, follows the terrain (section 10). |
| `Assets/Scripts/UI/RTSToolbar.cs` | Bottom toolbar: icon list, pixel-art frame drawn in code, second-row "sub bar" (section 9). Also `RTSToolbarIcon`. |
| `Assets/Scripts/UI/RTSToolbarButton.cs` | Shows the tooltip while hovering a toolbar button. Added by the toolbar. |
| `Assets/Scripts/UI/RTSToolbarFit.cs` | Keeps a toolbar frame as wide as its button row. Added by the toolbar. |
| `Assets/Scripts/Editor/UI/RTSToolbarMenu.cs` | *GameObject > UI > RTS Toolbar* and *Tools > Voxel Terrain > Reset Toolbar Buttons* menu items. |
| `Assets/Scripts/UI/RTSUISkin.cs` | The shared look: pixel-art sprites, font and widget builders (section 9). |
| `Assets/Scripts/UI/RTSSideBar.cs`, `RTSWindow.cs` | The left side bar and the centred window base, with `RTSHover` and `RTSConfirmButton` (section 9). |
| `Assets/Textures/Icons/Icon_*.png` | Toolbar icons: Excavator (brush), Ground, Water, Box (decorations), Tree, Pine, Bush, Rock, Rail (railroad), Track_Straight, Track_Long, Track_Curve, Track_CurveWide, Stop, Train, Line. |
| `Assets/Prefabs/Placeables/Terrain/` | Sample decoration prefabs (Tree, Pine, Bush, Rock), their materials (`Materials/`) and pixel box meshes (`Meshes/`). |
| `Assets/Prefabs/Placeables/Track/` | Sample railroad pieces (Track_Straight, Track_Long, Track_Curve, Track_CurveWide), their materials and meshes. |
| `Assets/Scripts/Editor/Placement/VoxelSampleTracks.cs` | *Tools > Voxel Terrain > Create Sample Track Pieces*: builds the track prefabs, the bridge materials and tunnel portal, and sets up the Track tool. |
| `Assets/Scripts/UI/RTSTools.cs` | The tool registry: only one tool is on at a time. |
| `Assets/Scripts/Rails/` | The rail system: track paths and piece data, network, trains, stops, lines, trains tool ([RailSystem.md](RailSystem.md) §10). |
| `Assets/Scripts/Editor/Placement/VoxelSampleTrains.cs`, `RailSelfTest.cs` | *Tools > Voxel Terrain > Create Sample Trains* and *Rail Self-Test*. |
| `Assets/Prefabs/Placeables/Trains/`, `Assets/Prefabs/Placeables/Stop/` | Engines (placeholder and voxel diesel), rolling stock and the stop sign. |
| `Assets/Textures/Placeables/VoxelProp_*.png` | Tileable 16 × 16 pixel textures for the placeables: Bark, Leaves, PineNeedles, BushLeaves, Stone, and for tracks Ballast, Sleeper, Rail. |
| `Assets/Scenes/SampleScene.unity` | The scene: `World`, `Main Camera` with the RTS camera, `RTS Toolbar`, `Clouds` and the lighting (section 11). |
| `Assets/Materials/VoxelAtlas.png` | The texture atlas (grass, dirt, snow, rock). |
| `Assets/Materials/Terrain.mat` | Plain URP/Lit material using the atlas as its Base Map. |
| `Assets/Prefabs/Terrain_Block.prefab` | Block template used by the world. |
| `Assets/Prefabs/World.prefab` | The tuned world (settings only, blocks are rebuilt on load; section 11). |

---

## 1. Big picture

```
VoxelWorld  (one per map)
 ├─ noise settings ──Generate()──► corner heights for every block
 ├─ texture / snow / brush / collider settings (read by every block)
 └─ Block_0_0, Block_1_0, ...   ← VoxelTerrain components (children)
        ├─ corners[]            ← the saved data
        ├─ neighbour links      ← so walls and edits cross block borders
        └─ Mesh (+ MeshCollider), rebuilt from corners[] whenever data changes
```

A `VoxelTerrain` also works on its own without a world. In that case it uses its own texture, snow and brush settings.

---

## 2. Terrain data (`VoxelTerrain`)

### Columns and corners

The terrain is a 2D grid of **columns** (`sizeX` × `sizeZ`). It is a heightmap, not a full 3D voxel volume: there are no caves or overhangs.

Each column stores the height of its **4 top corners** (in whole voxels). That allows a column to be either:

- a **flat stack of cubes** (all 4 corners equal), or
- a stack of cubes capped by a **slope / wedge** (corners differ).

Corner and edge numbering, looking down with X to the right and Z up:

```
3 ── 2        Edge 0 = corners 0-1  (-Z side)
│    │        Edge 1 = corners 1-2  (+X side)
0 ── 1        Edge 2 = corners 2-3  (+Z side)
              Edge 3 = corners 3-0  (-X side)
```

Edge `e` always runs from corner `e` to corner `(e + 1) % 4`.

The data is a single serialized `int[] corners` array, 4 entries per column:

```
index = (x + z * sizeX) * 4 + corner
```

A column whose corners are all 0 is empty.

Useful queries:

- `GetHeight(x, z)` is the highest corner (top of the column).
- `GetMinHeight(x, z)` is the lowest corner (top of the solid cubes under any slope).
- `IsFlat(x, z)` is true when both are equal.

### Inspector settings (standalone terrain)

| Setting | Meaning |
|---|---|
| Size X / Size Z | Grid size in columns. Resizing keeps overlapping columns; new columns start at *Height*. |
| Max Height | Tallest a column may be. All heights are clamped to `0..Max Height`. |
| Height | Base height. Changing it **shifts the whole terrain** up or down by the difference and keeps your edits (it stores the previous value in `storedHeight`). |
| Voxel Size | World-space size of one cube. |
| Texture Atlas / Snow Height | See section 4. Ignored for world blocks. |
| Edge Select Width | See section 6. Ignored for world blocks. |
| Generate Collider | Adds and updates a `MeshCollider`. Ignored for world blocks. |

`EnsureData()` runs on enable and on every inspector change. It clamps settings, resizes the array when the size changed, applies the Height shift, and upgrades old saves that used one height per column (`heights[]`) into the 4-corner format.

### What is saved

Only the corner data and settings are saved in the scene. The mesh is created with `HideFlags.DontSave` and rebuilt from `corners[]` every time the object is enabled, so the scene file stays small and the mesh can never be out of sync with the data.

When code changes the data (brush, Generate, Height shift, migration), `RecordDataChange()` calls `EditorUtility.SetDirty` and, on prefab instances, `PrefabUtility.RecordPrefabInstancePropertyModifications`. Without that, Unity would rebuild a prefab instance from the prefab asset on entering Play mode and the edits would be lost. Edits made in Play mode are intentionally not recorded, so they are temporary.

---

## 3. Meshing

`Rebuild()` regenerates the mesh. Anything that changes the data sets a `dirty` flag, and `Update()` (which also runs in edit mode thanks to `[ExecuteAlways]`) rebuilds dirty terrains. Brush edits rebuild straight away.

The mesh is built column by column in `BuildMesh()`:

1. **Top face** (`AddTop`): one quad through the 4 corner heights. When the corners form a "3 up, 1 down" shape, the quad is split along the diagonal whose ends are level (`altDiagonal`), so you get one flat and one sloped triangle instead of a twisted fold.
2. **Walls** (`AddWalls`): for each of the 4 sides, a wall goes from the neighbouring column's surface up to this column's surface. If the neighbour is as high or higher on both corners, no wall is built (hidden faces are skipped). Walls are split into **one quad per voxel layer**, so each layer can be textured separately. Under a slope the top wall quad becomes a triangle (4 vertices, two at the same spot).

Rules that give the look:

- Every quad has **4 unshared vertices** and one flat normal, so all edges are hard and there is no smoothing.
- Winding is clockwise when seen from the front (Unity's front face).
- The index format switches to 32-bit when a mesh has more than 65,535 vertices.
- Tangents and bounds are recalculated, and the `MeshCollider` (if enabled) is reassigned so physics picks up the new shape.

For each column the mesh code also records which quads belong to it (`columnQuadStart` / `columnQuadCount`) and what each quad is (`QuadInfo`: top or wall, which edge, which layer). The raycast uses this to find what you clicked.

### Across block borders

When a block belongs to a world, it knows its 4 neighbours (`neighbourNegX/PosX/NegZ/PosZ`). Walls on the block border read the neighbour's corner heights (`GetCornerAcrossBlocks`), so no hidden walls are built between blocks and the seams are invisible. At the outer edge of the world there is no neighbour, so the wall goes all the way down to 0.

An edit on a border column also rebuilds the neighbouring block (`RebuildAround`), because that neighbour's border wall may have changed.

---

## 4. Texture atlas

### The atlas

`Assets/Materials/VoxelAtlas.png` is a 64 × 16 image holding 4 square 16 × 16 tiles in one row:

| Column | Tile | Used for |
|---|---|---|
| 0 | Grass | Top faces (including slopes) |
| 1 | Dirt | Side faces |
| 2 | Snow | Top faces at or above the snow height |
| 3 | Rock | Side faces at or above the snow height |

Every tile repeats once per voxel, so any row or column that is darker or lighter than the rest shows up as a grid line across the terrain. The grass, dirt and snow tiles are balanced so their rows and columns have about the same brightness; the rock tile's dark rows are its strata.

![Grass from above, before the retouch](screenshots/atlas_grass_before.png)

![Grass from above, after the retouch](screenshots/atlas_grass_after.png)

`Terrain.mat` is a plain **URP/Lit** material with the atlas as its Base Map. There is no custom shader: the tile for each face is chosen entirely in the mesh code by setting that face's UVs.

### How tiles are picked

- `atlasGridFromTexture` (on by default) works out the number of columns from the material's `_BaseMap` (or main texture), assuming square tiles: `columns = texture width / (texture height / rows)`. With the 64 × 16 atlas that is 4 columns. This means you can widen the image with more tiles and it keeps working. If it is off, `atlasGrid` is used as is.
- Each tile setting (`topTile`, `sideTile`, `snowTile`, `rockTile`) is a (column, row) pair, with **rows counted from the top of the image**. `TileRect()` converts it to a UV rectangle and flips the row, because Unity's UV origin is the bottom left.
- Wall UVs are mapped per voxel layer, so each layer shows exactly one tile. Partial layers under slopes show the matching part of the tile.

### Snow and rock

`snowHeight` (0 = off) sets the snow line in voxels:

- A **top face** uses the snow tile when the column's highest corner is at or above the snow height.
- A **wall quad** for layer `y` uses the rock tile when that voxel reaches the snow line (`y + 1 >= snowHeight`), otherwise dirt.

Both rules use the same "voxel reaches height y + 1" idea, so a snowy top always sits on rock cliffs and never on dirt.

### Import settings (`PixelTextureImporter`)

Any texture whose file name starts with `Voxel` is imported with point filtering, no mipmaps, clamp wrapping, no compression and no power-of-two rescaling. Without this Unity would blur the tiny tiles and bleed neighbouring tiles into each other at the tile borders. If you add another atlas, start its file name with `Voxel` to get the same settings.

Textures named `VoxelProp_*` get the same settings except **repeat** wrapping, because they tile across the faces of placeable models (section 8).

Any texture whose file name starts with `Icon_` is imported as a **Sprite** (single) with the same crisp settings (point filter, no mipmaps, uncompressed, no rescaling) plus alpha as transparency. That is how the toolbar icons stay sharp. Name a new toolbar icon `Icon_Something.png` and it imports correctly with no manual setup.

---

## 5. World generation (`VoxelWorld`)

### Why blocks

A world is a grid of `VoxelTerrain` blocks (default 4 × 4 blocks of 32 × 32 columns). Each block is its own small mesh, so:

- an edit only rebuilds one block (plus a neighbour at a border),
- Unity can skip blocks outside the camera view (frustum culling),
- no single mesh gets huge.

### Settings

| Group | Setting | Meaning |
|---|---|---|
| Layout | Block Count | Number of blocks along X and Z. |
| | Block Size | Columns per block side. |
| | Max Height, Voxel Size | Passed to every block. |
| Blocks | Block Prefab | Template for each block (the scene uses `Terrain_Block`). If empty, plain blocks are created. |
| | Material | Material for every block. If empty, the prefab's material is kept. |
| | Generate Colliders | Collider on every block. |
| | Save Blocks | Store generated blocks in the scene or prefab (default on). Off: blocks are not saved and are rebuilt from the seed and settings each time the world loads; hand edits are lost on reload. |
| Texture Atlas | Same as section 4 | Applies to all blocks. |
| Brush | Edge Select Width | Applies to all blocks. |
| Perlin Noise | Seed | Same seed always gives the same map. |
| | Noise Scale | Frequency per voxel. Smaller means wider, smoother hills. |
| | Octaves, Persistence, Lacunarity | Fractal noise layers (see below). |
| | Offset | Shows a different area of the same map. |
| | Base Height | Lowest terrain height, in voxels. |
| | Height Range | Voxels added on top of the base at the noise's highest point. |
| | Height Curve | Reshapes the noise (0..1 in, 0..1 out). For example, a curve that stays low then rises gives flat valleys and steep mountains. |
| | Generate Slopes | Use one-voxel ramps on gentle terrain instead of only flat cube tops. |
| Vegetation | Enabled | Grow trees, bushes and rocks on Generate. |
| | Tree, Pine, Bush, Rock | The placeables to use. In the editor, empty ones are filled with the sample prefabs of the same name. |
| | Density | Multiplies every chance below (0 = nothing). |
| | Woods Scale, Woods Threshold, Woods Edge | Size of the woods noise, the value above which it is forest, and the width of the soft border. |
| | Forest Trees, Forest Bushes, Edge Bushes | Tree chance deep in a wood (0.4), undergrowth chance, extra bush chance along wood borders (0.18). |
| | Field Trees, Field Bushes, Field Rocks | Small chances on open fields, which stay mostly free for building. |
| | Pine Start Height, Pine Full Height | Pines start to replace trees at the first height and replace all of them at the second. |
| | Slope Rocks, Mountain Rocks, Steep Tree Factor | Rock chance on steep ground and on mountains; fewer trees on steep ground. |
| Play Mode | Generate On Start | Build a new world when the game starts instead of using the saved blocks. |
| | Random Seed On Start | With the above, pick a new seed every game. |

**When settings apply:** texture, snow, brush and collider settings apply immediately (every block is marked dirty in `OnValidate`). Layout and noise settings only apply when you press **Generate**, because regenerating wipes your edits.

### The generation steps (`Generate()`)

1. **Clear** the old blocks (see below).
2. **Vertex heights** (`BuildVertexHeights`): sample the noise at every grid *vertex* of the whole world, giving a `(worldX + 1) × (worldZ + 1)` height array. Neighbouring columns share these vertices, so slopes line up across columns and across blocks.
3. **Noise** (`SampleNoise`): fractal Perlin noise (fBm). Each octave is sampled at `lacunarity` times the previous frequency and `persistence` times the previous strength, then the sum is normalised to 0..1. Each octave gets its own random offset from the seed (`OctaveOffsets`, using `System.Random(seed)`), so different seeds show different parts of the noise.
4. **To height** (`NoiseToHeight`): `round(baseHeight + heightCurve(n) * heightRange)`, clamped to `0..maxHeight`.
5. **Block corners** (`BuildBlockCorners`): for each column, read its 4 vertex heights.
   - With **Generate Slopes**, any corner more than 1 above the column's lowest corner is cut down to `lowest + 1`. Every slope is then exactly one voxel high: gentle terrain becomes ramps and steep terrain becomes cube steps.
   - Without it, all 4 corners get the rounded average, giving flat cube tops.
6. **Create blocks** (`CreateBlock`): instantiate the prefab (in the editor via `PrefabUtility.InstantiatePrefab`, so the prefab link is kept), name it `Block_x_z`, place it at `(bx, bz) * blockSize * voxelSize`, disable any `VoxelTerrainBrush` on it (the world handles editing), apply the material, and call `ConfigureAsChunk` to hand over the size and corner data.
6b. **Vegetation** (`GrowVegetation`): between linking and activating the blocks (step 7), trees, pines, bushes and rocks are placed in their slots. See *Vegetation* below.
7. **Link neighbours** (`LinkBlocks`) and only then **activate** the blocks. They are created inactive so that their first mesh build already knows their neighbours.
8. Mark the scene dirty so the result is saved. With Save Blocks off the blocks are plain copies of the prefab with `HideFlags.DontSave` (on them and everything under them), and the scene is not marked dirty.

### Vegetation

Vegetation is a separate pass that runs after the terrain and water are built. It has its own random numbers, so changing a vegetation setting never changes the terrain.

- **Woods and fields:** a low-frequency "woods" noise, seeded from the world seed, decides where forests are. Above *Woods Threshold* the ground is forest; below it is open field with only a few lone trees, bushes and rocks. *Woods Edge* makes the border soft. Open fields leave flat land free for building.
- **Nothing on water or snow.** Columns under water or at or above the snow line get nothing.
- **Trees** go in the centre slot, on grass only. Between *Pine Start Height* and *Pine Full Height* pines take over from broadleaf trees; above it all trees are pines. Steep ground has fewer trees.
- **Rocks** are more common on steep steps (next to a step of 4 or more voxels) and on mountains, up to the snow line. A rock takes the centre slot if it is free, otherwise an edge slot.
- **Bushes** go in edge slots: along the borders of woods, as undergrowth inside them (sometimes a second one under a tree), and a few in the fields. They thin out on mountains.

Every random number is a hash of the seed, the column's world position and a "salt" per kind of choice. So the result is deterministic and does not depend on the block layout: the same seed grows the same forest, also after a rebuild. With *Save Blocks* off the vegetation is not saved; it regrows identically on every load.

Objects are placed with `PlaceObject`, so they are normal placed objects: they follow terrain edits and can be removed with the placer or the Scene view brush. Decorations are drawn by one merged mesh per block (see section 8).

![Overview: woods and open fields](screenshots/vegetation_overview.png)

![Close view: border of a wood](screenshots/vegetation_close.png)

![Mountain: pines, rocks and snow](screenshots/vegetation_mountain.png)

### Clear

`Clear()` destroys every child that is one of this world's blocks: blocks pointing at this world, blocks in the `blocks` list, and unlinked leftovers named `Block_*`. Catching the leftovers is what stops Generate from piling up duplicate blocks. A block that is saved inside the world's own prefab can't be removed from the instance; Clear logs a warning and skips it, and you need to open or unpack that prefab to regenerate. With Save Blocks off this does not apply: the blocks are never part of the scene or prefab, so Clear and Generate always work on the instance.

---

## 6. Editing

### Picking what is under the mouse (`Raycast`)

Editing does not use physics. `VoxelTerrain.Raycast` works directly on the mesh data:

1. Convert the ray to the terrain's local space and clip it to the grid's bounding box.
2. Walk the columns the ray passes over in the XZ plane (a 2D DDA grid traversal).
3. In each column, test the ray against that column's triangles (Möller–Trumbore, front faces only) and keep the nearest hit.
4. If the column is empty, test the grid floor (y = 0) and report a **ground** hit.

`VoxelWorld.Raycast` does this for every active block and returns the nearest hit plus the block it belongs to.

A hit (`VoxelHit`) says which column was hit, whether it was a top, a wall or the ground, the wall's layer, the face normal, and for top faces whether an **edge** was selected: if the hit point is within `Edge Select Width` (a fraction of the face, 0 to 0.5) of a border, the nearest edge is selected, otherwise the whole face. 0 means faces only and 0.5 means always the nearest edge.

### Sculpting (what a drag does)

The brush is a push-pull tool: **press the left button on the terrain, move the mouse up to raise or down to lower, release to finish.** The surface stays under the cursor (one voxel is about 12 to 80 pixels of travel, whatever the zoom), the label beside the cursor shows the steps ("+3", "-2"), and the real terrain changes while you drag, so trees, bridges and water show the true result. A plain click without moving does nothing. A right click or Esc during the drag cancels it (the terrain snaps back); a right drag with no stroke pans the camera.

| Target pressed | What moves |
|---|---|
| Top face, whole face | The area (below) moves by the dragged steps, like the old left / right click repeated: a sloped top is filled up flat first, a flat top gets a cube higher; downwards a slope is cut flat, then each step removes a cube. |
| Top face, edge (brush size 1 only) | That edge goes up or down step by step, making a slope; more steps lift the column with the slope on top. |
| Wall | The column the wall belongs to (the higher one) is grabbed as if its top had been pressed. To build in front of a wall, press the lower column's top. |
| Ground (empty column) | Starts at height 0; pull up to build. |

**The area** is a square of 1 to 9 columns around the hovered one (odd sizes): the minus / plus icons on the toolbar's second row, or **[** and **]**, remembered in `PlayerPrefs`. **Shift + left drag** draws a rectangle of up to 64 x 64 columns (yellow outline) that stays until Esc; pressing inside it works on the whole rectangle, pressing outside clears it. For an area (2 or more columns) every column moves by the same number of steps, so bumps and slopes are kept; only whole faces are used (edges are ignored). **Ctrl held at the press** flattens instead (Level): every column is set to the pressed column's height plus the steps, so the area becomes one plateau (it flattens at once on the press).

Heights never go below 0 or above Max Height; a column that hits the limit stops there and the rest keeps moving. Track: every column is checked on every step (next section); a column the track refuses stays as it was at the press, drawn with a red cross, and the label shows the reason and count ("Track in the way (3)").

Water: during the drag the terrain is recomputed from a snapshot taken at the press, so dragging up and back down returns the water untouched. Only on release does the old rule apply: a column that had water and whose ground was raised loses its water for good.

### Edits and track

Before the brush changes a column (ground or water), `VoxelTerrain` asks the static hook `GroundEditCheck` (block, column, new corners, new water level). The rail network sets it: an edit that would leave a track in the ground, under water, with too little tunnel cover or too high for a bridge is refused, changes nothing and returns false, with the reason in `LastEditRefusal` ("Track in the way"). A flood is all or nothing. Both brushes show the reason after the click. `CutColumnTo(x, z, level)` is the cutting a new track digs. The static event `Rebuilt` fires after every block rebuild (the bridges and portals follow it).

### Scene view brush (`VoxelSceneBrush`)

Used by both inspectors. Select the world (or any block, or a standalone terrain) and the brush is active in the Scene view.

- **Mode bar:** Terrain (described here), Water (section 7) or Objects (section 8).
- **Brush: ON / OFF** toggle in the inspector, saved in `EditorPrefs`. While on, the move/rotate gizmo is hidden and the Scene view's right-click menu is suppressed so clicks reach the brush.
- **Hover** shows a red outline: the whole face, or for an edge a thick red line plus a faint outline of the face and a short tick pointing into it (size 1), or the outline of the whole square with a faint grid (size 2 and up). The tick matters because each edge is shared by two columns, and it tells you which one you are editing.
- **Press and drag** sculpts exactly as described in *Sculpting* above (Ctrl = Level, Shift + drag = rectangle, right click / Esc cancels, **[** / **]** change the *Size* slider in the inspector). **Alt + drag** still orbits the camera. The cursor becomes a vertical resize arrow over the terrain.
- **Undo** works for brush edits: one drag is **one** undo step, recorded at the release (the columns are put back, the touched blocks and their neighbours are recorded, and the result is written again), and undo/redo rebuilds them.

Selecting a single block of a world edits the whole world, not just that block.

### In-game brush (`VoxelTerrainBrush`)

The same editing in Play mode and builds. Add it to the `VoxelWorld` object, or to a standalone terrain. If no target is assigned, it looks for a world or terrain on its own object, then anywhere in the scene.

The brush is **off** until you switch it on (*Brush Active* sets the starting state). It is a toggle: press **B** (*Toggle Key*) or click the **excavator** button (id `brush`) on the RTS toolbar (section 9); the button stays pressed while the brush is on, and the key keeps it in sync. While on, the toolbar's second row shows **Ground** and **Water** (keys **1** / **2**, section 7). Switching the brush on switches the decoration placer off, and the other way round.

It:

- casts from `Camera.main` (or the assigned camera) using the new Input System if enabled, otherwise the old `Input` class,
- ignores clicks over UI when *Blocked By UI* is on (so clicking the toolbar never edits the terrain behind it),
- draws the outline as thin camera-facing quads with `Graphics.RenderMesh` (using `Sprites/Default` unless you assign a material).

Controls: **left press + drag** sculpts (see *Sculpting*), **Ctrl** at the press levels, **Shift + drag** selects a rectangle, **[** / **]** or the minus / plus icons change the size, **right click / Esc** cancels a stroke (Esc with no stroke clears a selection, then switches the brush off), **Ctrl+Z / Ctrl+Y** undo and redo the last 20 strokes (`VoxelBrushHistory`; track laid since then can refuse part of an undo, the label says why). While a stroke runs the cursor is an up/down arrow (`Cursor_UpDown.png`, set through `RTSCursors`), and the camera does not edge-scroll.

Code: `VoxelBrushStroke` holds the stroke, `VoxelBrushFootprint` the column lists and their outlines, `VoxelTerrain.Batch.cs` writes many columns and rebuilds each touched block once.

Edits made in Play mode are not saved when you exit Play mode.

### Inspectors

**VoxelWorld inspector** adds:

- **Generate**: rebuild the world from the current settings.
- **New Seed + Generate**: random seed, then generate.
- **Clear Blocks**: remove all blocks.
- A block count and a reminder of which settings need Generate.

Generate and Clear ask for confirmation when blocks exist, because they **delete all edits and can't be undone**.

**VoxelTerrain inspector** adds:

- For a world block: a note that its settings come from the world, and a **Select World** button.
- **Flatten to Height**: set every column to the Height value (undoable).
- **Rebuild Mesh**: force a mesh rebuild.

**Menu:** *GameObject > 3D Object > Voxel World* creates a world and assigns the first prefab in the project that has a `VoxelTerrain` as its block template.

---

## 7. Water

Water is purely visual: no physics, no flowing. The terrain's collider and the brush raycast ignore the water geometry.

### Data

Each column stores one extra number, its **water level** in voxels (`int[] water`, index `x + z * sizeX`, 0 = none). A column **has water** when its level is above its lowest corner (`HasWater`). Changing the Height setting shifts water with the terrain.

**Ground replaces water.** When a cube is built in a column (any left click of the ground brush, including against a wall), that column's water is removed for good. Digging the cube out again leaves an empty, dry space; the water does not come back. Digging under water without building (right click on a lake bed) keeps the water, which just gets deeper.

API: `GetWater`, `SetWater`, `HasWater`, `WaterSurfaceY`, `ClearWater`, `TryAddWater(hit)`, `TryRemoveWater(hit)`, `FloodWater(x, z, level)`, `DrainWater(x, z)`. Flood and drain work across block borders.

### How it is drawn: one mesh, two materials

A Unity mesh can have several **submeshes**, and a `MeshRenderer` draws submesh *i* with material *i*. The terrain mesh puts all terrain quads in submesh 0 (the atlas material) and all water quads in submesh 1 (the water material). That is how only the chosen faces get the water material, without a custom shader.

For every wet column, `AddWater` adds:

- a flat **surface** quad at `level - Water Surface Offset` (default 0.15 voxels, so the shore shows a small lip),
- a **side** quad on each edge where the water would otherwise end in mid-air: at the edge of the world, next to lower dry ground, or next to a lower body of water. No side is built between two wet columns at the same level.

Water vertices are appended after all terrain vertices, so terrain quad *q* still owns vertices `4q..4q+3` (the raycast and outline rely on that). When a block has water, the `MeshCollider` gets a terrain-only copy of the mesh. `ApplyMaterials` sets the renderer to `[terrain material, water material]` only when the block has water.

Top faces that are completely under water use the **Bed Tile** (default: dirt) instead of grass or snow.

### Settings

| Where | Setting | Meaning |
|---|---|---|
| World (or standalone terrain) | Water Material | Material for submesh 1. The world picks `VoxelWater.mat` automatically in the editor. If none is set, a plain transparent blue URP/Lit material is created at runtime. |
| | Water Surface Offset | How far below the level the surface sits. |
| | Bed Tile | Atlas tile for fully submerged tops. |
| World, Water Generation | Generate Lakes | Fill the hollows of the terrain with lakes. |
| | Min Lake Size / Min Lake Depth | Smaller or shallower lakes are left dry (no puddles). |
| | Sea Level | Every column whose ground is below this is under water up to it. 0 = off. |

### Lakes in the generator

After the corner heights are built, `BuildWater` works on the whole world at once, using each column's lowest corner as its ground:

1. **Priority flood.** Water drains off the edge of the map. Starting from the border columns, columns are visited from the lowest level upward, and each gets `max(own ground, level it was reached from)`. That is exactly how high water rises in a basin before it spills over the lowest point of its rim. Columns whose level ends up above their ground are lakes. Heights are small whole numbers, so a bucket queue (one queue per height) is used instead of a priority queue.
2. **Remove small lakes.** Connected wet columns at the same level form one lake; lakes below Min Lake Size or Min Lake Depth are dried.
3. **Sea level.** If set, every column below it is flooded to it.

Water levels are then cut into blocks and passed to each block with its corner data.

### Editing water

Water is edited one **water voxel** at a time, like ground, and it never flows: it stays exactly where it is put.

| Target under the cursor | Left click (add water) | Right click (remove water) |
|---|---|---|
| Water surface | The water there rises one voxel. | The water drops one voxel; the last voxel removes it. |
| Top face (dry) | One voxel of water on top of it (a slope is filled up to its top). | Nothing. |
| Wall | Water in the neighbouring column, up to the clicked layer. | Nothing. |
| Empty ground | One voxel of water. | Nothing. |

The brush raycast hits water surfaces first, so clicking a lake targets the water (and the column under it).

**In game:** turn the brush on with its toolbar button (or B). A second row of buttons opens above it with **Ground** and **Water** (keys 1 and 2) and the brush size icons. Water mode is the same press-and-drag as Ground, outlined in blue: the drag moves the **water level** of every column in the area (a dry top at 2 dragged +1 gives water at 3; a lake at 5 over ground 2 dragged -3 is dry). Each column moves its own level, so a 5 x 5 stroke on a sloping shore gives a stepped surface; Ctrl sets every column to the pressed column's level plus the steps. A wall pressed in Water mode targets the column in front of the wall. The old click table above describes `TryAddWater` / `TryRemoveWater`, which the batch stroke replaces for the brush.

**In the editor:** the Scene view brush's **Water** mode is the same drag. **F** floods the basin under the last hovered column one voxel higher (every connected column below that level; refused if more than 4,096 columns would fill), **G** drains that body of water (also the inspector buttons "Flood (F)" / "Drain (G)"). All undoable. The terrain inspector also has **Clear Water**.

---

## 8. Object slots

Every top face (flat or sloped) has **5 slots**: one in the centre and one near each edge.

```
  +------3------+      Slot 0 = Center
  |      ^      |      Slot 1 = EdgeNegZ (edge 0, -Z)
  4 <--  0  --> 2      Slot 2 = EdgePosX (edge 1, +X)
  |      v      |      Slot 3 = EdgePosZ (edge 2, +Z)
  +------1------+      Slot 4 = EdgeNegX (edge 3, -X)
```

Edge slot *e + 1* belongs to edge *e*. Edge slots sit **Edge Slot Inset** (default 0.2 of the face) in from the border, so each face owns its own 4 edge slots; neighbouring faces do not share them. Walls and empty ground have no slots.

### Slot pose

`GetSlotPose(x, z, slot, rotation, ...)` returns a world position and rotation:

- **Position:** on the visible face, using the same triangle split as the mesh (`SampleTop`), so a slot on a slope lies exactly on the slope. For objects that go on water it is on the water surface instead.
- **Facing:** forward (+Z) points along +Z of the grid for the centre slot and outward across the edge for an edge slot, then turned by `rotation` quarter turns.
- **Tilt:** with *Align To Surface* the object's up axis follows the face normal (rails and roads on slopes); otherwise it stays upright (trees, signals, buildings).

### Placeable prefabs (`VoxelPlaceable`)

Add `VoxelPlaceable` to a prefab whose pivot is at the base of the model:

| Setting | Meaning |
|---|---|
| Display Name | Name for UIs (defaults to the prefab name). |
| Slots | Center, Edges, or both. |
| Allow Slopes | Whether it can stand on a sloped face. |
| Align To Surface | Tilt with the slope, or stay upright. |
| Water | Land Only, Water Only (sits on the water surface, e.g. a bridge piece) or Land Or Water. |
| Height Offset | Extra lift along the slot's up axis, in voxels. |
| Icon | Sprite for the toolbar's object row. |
| Category | Decoration, Track, Building, Other or Stop. A placer's toolbar row lists only its own category: the box row Decoration, the rail row Track, the stop row Stop. |
| Footprint | Extra tiles the object covers, as offsets from its own tile at rotation 0: x = right (+X), y = forward (+Z). Empty = only its own tile. See *Footprints and tag rules* below. |
| Fine Footprint | Optional quarter-tile cells (4 × 4 per tile) the object covers, counted from its tile's centre. Only used between two objects that both have one (tracks): they then block each other only where these cells meet. |
| Blocked By Tags | Can't be placed where the footprint overlaps an object with one of these tags. |
| Clears Tags | Objects with these tags in the footprint are removed when this is placed. |
| Requires Tags | Only placeable on a tile covered by an object with one of these tags (the stop sign requires Track: *"Needs track"*). |

The object's **Unity tag** (on the prefab root) is what other objects' rules look at.

*Tools > Voxel Terrain > Create Sample Placeables* makes the four sample decorations in `Assets/Prefabs/Placeables/Terrain`: **Tree** and **Pine** (centre, upright), **Bush** (any slot, upright) and **Rock** (any slot, lies on the slope). They get their `Icon_*` sprite and the **Decoration** tag (blocked by Track: no trees on the rails) and are added to every decoration `VoxelObjectPlacer` in the open scene. The menus add the Track and Decoration tags to the Tag Manager if they are missing. It then also runs *Create Sample Track Pieces* (below). There are no samples for the Building or Other categories, which (like the Water Only rule) are part of the API for your own prefabs.

**Pixel style.** The samples match the terrain's look: each material (Wood, Leaves, PineNeedles, BushLeaves, Stone) is a matte URP/Lit material with a 16 × 16 tileable `VoxelProp_*` texture (white Base Color), using the same kind of 7-8 shade ramp as the atlas tiles. Every part is a box mesh saved in `Placeables/Meshes/` instead of a scaled Unity cube: its size is snapped to whole texels (1/16 voxel) and its UVs are measured in voxels from each face corner, so every face shows square pixels exactly as big as the terrain's (16 per voxel) and never a cut-off sliver of a pixel. Side faces have V pointing up so bark grain stays vertical. When you make your own models in this style, keep the same density: 16 texels per voxel, point filtering, sizes in whole 1/16 steps. Re-running the menu item updates the meshes, materials and prefabs in place (same assets, same GUIDs).

**Track pieces.** *Tools > Voxel Terrain > Create Sample Track Pieces* makes four Track placeables in `Assets/Prefabs/Placeables/Track` (centre slot, tilted with the surface, land only), tagged **Track**. They reserve the tiles they cover (their footprint), can't be laid over another track and remove decorations in their way. Pieces carry their connection data (`TrackPiece`), and trains drive on the network they form (there is no snapping: the player lines pieces up). Exact piece geometry and joints: [Tracks.md](Tracks.md); the rail system, stops, trains and lines: [RailSystem.md](RailSystem.md). *Create Sample Trains* (also run by the track menu) builds the stop sign (`Placeables/Stop/Stop_Sign.prefab`, category Stop, edge slots, tag **Stop**, requires Track) and gives the World its `RailNetwork`, `RailLines`, `TrainTool` and a Stop placer (button `stop`, key **U**).

| Prefab | Shape | Footprint (tiles, at rotation 0) |
|---|---|---|
| Track_Straight | One tile. Runs across its tile along the slot's forward (+Z). Allowed on slopes. | its own tile |
| Track_Long | Four tiles. Starts at the near edge of the tile it is placed on and runs 3 more tiles forward. Flat faces only. | (0,0) (0,1) (0,2) (0,3) |
| Track_Curve | Quarter circle, centreline radius 2.5 tiles, over 3 × 3 tiles: enters its tile heading +Z, turns right and leaves through the +X edge of the tile 2 right and 2 ahead, heading +X. Flat faces only. Four curves (R to turn each by 90°) make a circle 5 tiles across; straights between them stretch it into an oval. | (0,0) (1,0) (0,1) (1,1) (2,1) (1,2) (2,2): 7 of the 3 × 3 tiles |
| Track_CurveWide | The same turn with radius 3.5 (one tile more) over 4 × 4 tiles: leaves through the +X edge of the tile 3 right and 3 ahead. Flat faces only. It is the outer track of a double-track turn (below). | 9 of the 4 × 4 tiles |

**Double track.** Two tracks one tile apart turn together with one small and one wide curve, which are concentric, so the tracks stay one tile apart all the way round. Place the small curve on the inner track (the side the turn goes to) and the wide curve on the outer track, both on the same row where the straights end. The inner track leaves 2 tiles ahead and the outer 3 tiles ahead, both through the same column edge, 2.5 tiles to the right of the small curve's tile, so the straights after the turn continue one tile apart. A turn the other way is the same pair turned round (R), since a left turn is a right-turn piece driven backwards, so no third radius is needed. (Two small curves with the outer one a tile further ahead also fit, but their spacing widens to about 1.4 tiles in the middle of the turn.)

The menu works the footprints out from the track bed instead of listing them by hand: it samples the 12-texel bed on a fine grid along the centreline and keeps every tile the bed reaches **at least 1 texel** into. The curve's bed only grazes tile (0, 2) (half a texel), so that tile stays free; it cuts the corners of (1, 0) and (2, 1) by about 1.3 texels, so those count. A full circle of four curves doesn't overlap itself. The fine footprint (quarter tiles) is worked out the same way: Straight 16 cells, Long 64, Curve 56, CurveWide 80.

Scale, from the sample tree (about 15 texels tall): the track bed (ballast) is 12 texels (3/4 voxel) wide and 1 texel high, sleepers are 10 × 2 × 1 texels with 4 per tile, and the 1 × 1 texel rails are 5 texels apart, centre to centre (gauge about 0.3 voxel). Total height 3 texels. A train on it would be roughly as wide as the tree's crown and half its height: bigger than real life against the tree, so it reads well from the RTS camera. Each piece is three meshes (Ballast, Sleepers, Rails) with the `VoxelProp_Ballast`, `VoxelProp_Sleeper` and `VoxelProp_Rail` textures; the bottom 4 rows of the rail texture are the dark rail sides, the rest the bright railhead seen from above. Curves are swept in 32 segments (wide curve 44).

The menu gives every `VoxelWorld` the `TrackTool` (button `rail`, **T**) with the track pieces and the `TrackStructures`; there is no Track placer any more. The fifth piece, **Track_Ramp**, and levels, bridges and tunnels are in [Tracks.md](Tracks.md) and [TrackBuilding.md](TrackBuilding.md).

### Footprints and tag rules

Objects check each other without physics (no colliders, no raycasts): everything is grid data.

- **Footprint.** Every placed object covers its own tile plus the tiles of its *Footprint*, turned with it. A quarter turn is +90° of yaw, the same as the slot pose: forward (+Z) becomes right (+X), so offset (x, y) becomes (y, -x). On an edge slot the slot's own facing is added (+X edge 1 turn, -Z edge 2, -X edge 3). Where an object sits inside a tile doesn't matter: a bush in an edge slot occupies its whole tile for these rules.
- **Occupancy map.** A `VoxelOccupancy` lookup says which objects cover which column. A world has one, keyed by **world column** (block `ColumnOrigin` + the block's column), so footprints cross block borders; a standalone terrain has its own. A check costs one dictionary lookup per footprint tile, however many objects the world has (about 45 ms to rebuild for the sample world's ~52,000 objects; ~4 µs per `CanPlace` of a curve). The map is not saved: it is rebuilt from the blocks' placed-object lists whenever it may be stale (load, script reload, Undo/Redo, a block enabled or disabled, Generate/Clear, objects deleted by hand) and updated in place by `PlaceObject`, `RemoveObject` and `RotateObject` in between.
- **Fine footprints (tracks).** Whole tiles are too coarse for tracks next to each other: two tracks one tile apart, or the beds of a small and a wide curve, share tiles where they run diagonally, although their beds are 4 texels apart. So pieces can also have a *Fine Footprint* in quarter-tile cells (4 texels), kept in a second lookup of the same occupancy map (world fine cell = column × 4 + 2 + offset; the tile centre is a corner of 4 cells; a quarter turn maps cell (x, y) to (y, -x - 1)). When **both** the new object and an object on its tiles have a fine footprint, the *Blocked By* rule compares fine cells instead of tiles. A cell counts only where the bed reaches 1 texel into it, so two beds can't both claim a 4-texel cell unless they are less than 3 texels apart: close tracks fit, crossing or overlapping ones are still *"Track in the way"*. Clearing decorations and decorations blocked by tracks stay whole-tile.
- **Rules** (`CanPlace`, in this order): the own tile's face, slot kind, slope and water rules as before; every other footprint tile must be on the map with a face (*"Off the map"*) that the same slope and water rules accept; no footprint tile may hold an object whose tag is in *Blocked By Tags* (*"Track in the way"*: the reason names the tag); then the slot must be free (*"Slot taken"*), **unless** what is in it has one of the *Clears Tags*; finally, with *Requires Tags*, an object with one of them must cover the own tile (*"Needs track"*). Objects that would be cleared never block. Like the other rules it is checked only when placing: removing the track under a stop leaves the sign standing, unattached.
- **Clearing.** `PlaceObject` removes every object with one of the *Clears Tags* on any footprint tile, then places. The Scene view brush removes them itself first, with Undo, so one Ctrl+Z brings the trees back.
- A tag matches when the placed instance **or** its prefab has it (instances placed before their prefab got a tag keep the old tag on the instance).

The samples: tracks are blocked by Track and clear Decoration; decorations are blocked by Track and clear nothing. So a track over a wood removes the trees and bushes on its tiles, a track crossing or overlapping another track is refused, and a tree can't be planted on a track tile (any slot of it).

### Placing objects (API)

| Call | Does |
|---|---|
| `FindSlot(hit, prefab, out slot)` | Nearest slot under a raycast hit that the prefab fits (any slot if prefab is null). |
| `CanPlace(prefab, x, z, slot, rotation, out reason)` | Checks the face exists, the slot kind, slope and water rules, the footprint and tag rules, and that the slot is free (see above). `reason` is a short text for UI. The overloads without `rotation` use rotation 0. |
| `PlaceObject(prefab, x, z, slot, rotation)` | Removes what it clears, then instantiates the prefab as a child of the block, in the slot. In the editor it keeps its prefab link. |
| `RemoveObject(x, z, slot)` / `RotateObject(...)` / `GetObject(...)` | Remove, turn or look up a slot's object. `RotateObject` turns the footprint too but doesn't re-check the rules. |
| `FindOccupiedSlot(hit, out slot)` | Nearest taken slot under a hit, on that face only. |
| `FindObjectToRemove(hit, out VoxelObjectRef)` | What a remove click takes: the nearest taken slot of the face, or else an object from another tile (maybe another block) whose footprint covers it. |
| `CollectClears(prefab, x, z, slot, rotation, list)` | The objects a placement would remove. |
| `GetObjectsCovering(x, z, list)` / `GetFootprintColumns(...)` / `GetFineFootprintCells(...)` / `ResolveColumn(column, ...)` | Objects covering a tile; the world columns (or fine cells) a placement covers; the block and local column of a world column. |

Placed objects are saved with the scene (the block keeps a list of column, slot, rotation, prefab and instance; the occupancy map is rebuilt from it). After every rebuild each object is moved to its slot's current pose, so **objects follow terrain edits** and stay in their slot when the ground is raised, lowered or sloped. Deleting an object by hand in the Hierarchy frees its slot. Generate and Clear remove all objects together with the blocks.

### Leveled objects (track)

Track pieces don't lie on the face: each has a **level** and is posed at it, upright (`GetTrackPose`), so it doesn't follow terrain edits. Old saved track gets the face's height as its level. `CanPlaceTrack` / `PlaceTrack(prefab, x, z, rotation, level, autoCut)` apply the tile-class rules of [TrackBuilding.md](TrackBuilding.md) §2 instead of the slope and water rules (`CanPlace` and `PlaceObject` use the face's height for track). Two tracks can share a tile and slot at levels 2 apart, so remove a particular one with `RemoveObject(GameObject)`. A tunnel piece is invisible to the face above it: it doesn't take the slot, block or clear anything, and a click on the hill doesn't remove it. A stop only counts track on ground tiles. `SetTrackFlags` / `GetTrackFlags` hold per-piece options (bit 0: electrified).

### Merged decoration mesh

Tens of thousands of small objects, each with its own renderers, cost one draw call per renderer. So objects whose prefab has the **Decoration** category are drawn by one merged mesh per block:

- Each block has a hidden child, *Decorations (merged)*, with a `MeshFilter` and `MeshRenderer`. It is not saved and not shown in the Hierarchy. Its mesh has one submesh per material, combining every decoration mesh that uses that material. It casts and receives shadows like the originals.
- The placed objects stay (slots, Undo and removal need them), but their renderers are switched off with `forceRenderingOff`. That flag is not saved, so it is set again each time the merged mesh is rebuilt.
- The merged mesh is rebuilt once per frame at most, after any change: placing, removing, turning or clearing objects, a terrain rebuild (objects follow the ground), or a decoration deleted by hand. Outside Play mode the editor does it on its next update.
- Track, Building and Other objects are not merged; they draw themselves. Objects with no prefab, meshes that are not readable, disabled renderers and skinned meshes are left out too.
- A large block uses 32-bit indices when it has more than 65535 vertices.

### In-game placer (`VoxelObjectPlacer`)

Add it to the `VoxelWorld` object and fill its **Palette** with placeable prefabs.

- **Toolbar:** the placer puts a **box button** (`Icon_Box.png`, id `place`) on the `RTSToolbar`, taking the first blank placeholder after the brush if the toolbar has no `place` button. Clicking it opens a second row with one button per palette object of the placer's **Category** (Decoration by default, so track pieces are not offered). The selected object stays pressed.
- **P** toggles it too. Switching it on switches the terrain brush off, and the brush switching on switches it off.
- **Several placers:** add one placer per category to the same object, each with its own button id, icon and toggle key (the railroad one: `rail`, `Icon_Rail.png`, T). Only one is on at a time: switching one on switches the others off, and its row replaces the other's.
- **1-9** pick the 1st to 9th button of the object row (the offered objects, in palette order); `Select(index)` / `Select(placeable)` do the same from your own UI.
- Hovering a top face shows its 5 slots as small diamonds and a **see-through preview** of the object snapped to the nearest slot it fits: a transparent copy of its own materials, tinted green when it can go there and red when it can't (`HoverReason` says why). *Preview Alpha* and *Preview Tint* set how see-through and how tinted it is.
- The preview's colour and `HoverReason` use `CanPlace` with the current rotation, so a track turned into another track shows red ("Track in the way"); one over trees shows green and clears them when placed.
- **Left click** places, **right click** removes the object in the nearest taken slot, or the multi-tile object (e.g. a long track) covering the tile, **R** turns the next placement by 90 degrees.
- `Placed` and `Removed` events let game code react (for example to connect rail pieces).

Objects placed in Play mode are not saved.

### Editor (Scene view brush, Objects mode)

Pick **Objects** in the brush's mode bar and choose a prefab. The hovered face shows its slot dots (yellow = taken), and the target slot is green or red with an arrow for its facing. Left click places (removing what it clears), right click removes (also a multi-tile track from any tile it covers), **R** or the *Turn* button rotates. The tag rules apply, and the label shows the reason when it can't place. Both are undoable, including the cleared objects.

---

## 9. RTS toolbar (`RTSToolbar`)

An old-school RTS command bar along the bottom of the screen: a riveted steel frame holding a row of square, bevelled icon buttons, split into groups by dividers, with a tooltip above it.

![Toolbar with the decoration row open](screenshots/toolbar_decorations.png)

The **rail** button belongs to the **Track tool** ([TrackBuilding.md](TrackBuilding.md) §6): its row has the ten pieces (Straight, Long, Curve, Wide curve, Ramp, Switch, Junction, Crossing, Crossover on 1-9, X crossing on 0; F flips the hand, and R also steps through the other hand), then Snap (G) and Electric (V). The default buttons are Rail, Stops, Signals (I), Engines | Decorations | Brush ([RailNetwork.md](RailNetwork.md) §6.3). All tools register with `RTSTools`, which keeps only one on.

### Setup

The scene has one on the **RTS Toolbar** object. Add another with *GameObject > UI > RTS Toolbar*. Nothing else is needed: when the game starts (`Awake`) the toolbar builds its whole UI in code:

- its own **Screen Space Overlay** canvas (*Sorting Order* 100), scaled with the screen height (*Reference Height* 720) so the bar keeps its chunky proportions at any resolution,
- an **EventSystem** if the scene has none (with the Input System UI module when the new Input System is active),
- the frame, the buttons, the dividers and the tooltip.

### The Icons list

Each entry (`RTSToolbarIcon`) is one button:

| Field | Meaning |
|---|---|
| Id | Name other scripts use to find the button (`brush`, `place`, ...). |
| Icon | Sprite on the button. Empty = a **blank placeholder** button (just the empty well). |
| Tooltip | Text shown above the bar while hovering. Empty = no tooltip. |
| Separator Before | Draw a divider before this button, to start a new group. |
| Interactable | Whether it can be clicked. |
| Toggle / Is On | On/off button. A toggle that is on **stays pressed in**. |
| On Click | UnityEvent called on click. |

The default list (used when the component is added or reset) is **`rail`** ("Railroad (T)"), **`stop`** ("Stops (U)") and **`train`** ("Engines (Y)"), then a divider and **`place`** (`Icon_Box.png`, "Decorations (P)"), then a divider and **`brush`** (`Icon_Excavator.png`, "Terrain Brush (B)"). All are toggles; each tool finds its button by id and fills in a missing icon. *Tools > Voxel Terrain > Reset Toolbar Buttons* (also run by *Create Sample Trains*) puts the toolbars of the open scenes back to this list, undoably. There are no blank placeholders any more (a tool whose button is missing still takes one, or adds its own).

### Look

| Setting | Meaning |
|---|---|
| Alignment | Left, Center, Right or Stretch (full width). Except for Stretch, the frame grows to fit the buttons (`RTSToolbarFit`). |
| Screen Margin | Gap to the screen edges. |
| Button Size / Button Spacing / Frame Padding | Sizes in reference pixels. |
| Pixel Scale | Size of one "art pixel" of the frame and buttons (1-4). |
| Frame / Button / Icon Back / Tooltip Color | Colours. The art is drawn in shades of these. |

There are no image assets for the bar itself. `CreateSprites` draws tiny pixel-art textures in code (frame with black outline, bevel, inner groove and corner rivets; raised and pressed button bevels; the sunken icon well; the divider groove) and uses them as 9-sliced sprites with point filtering, so they stretch to any size without blurring. Only the icons are image files (`Assets/Textures/Icons/Icon_*.png`, imported as crisp sprites, section 4).

Settings are read when the UI is built, so changing them in Play mode has no effect until the next run.

### Code API

| Member | Does |
|---|---|
| `Icons`, `Count`, `IndexOf(id)`, `Get(id)` | Read the list. After editing `Icons` directly, call `Rebuild()`. |
| `AddIcon(id, sprite, tooltip, onClick, separatorBefore)` / `RemoveIcon(id)` | Add or remove a button (rebuilds). |
| `SetToggled(id, on)` / `IsToggled(id)` | Set or read a toggle without firing click events. |
| `SetInteractable(id, value)` | Enable or disable a button. |
| `IconClicked` | Event `(index, icon)`, fired after the icon's own On Click. |
| `BarRect` | The frame's `RectTransform`, for placing other UI relative to the bar. |

### Second row (sub bar)

`ShowSubBar(ownerId, icons)` opens a smaller frame of buttons centred above the button `ownerId`, overlapping the main frame slightly and kept on screen. Only one sub bar is open at a time; opening another replaces it. `HideSubBar()` closes it and `SubBarOwner` tells whose it is. Clicks fire `SubIconClicked(ownerId, icon)`. Sub toggles flip on click, but radio-button behaviour is up to the caller, using `SetSubToggled(id, on)`. The tooltip moves above the sub bar while it is open.

Two scripts use it:

- **`VoxelTerrainBrush`**: while the brush is on, **Ground** and **Water** (`Icon_Ground.png`, `Icon_Water.png`, found automatically in the editor; keys 1 / 2), then after a divider the brush size **minus** and **plus** (`Icon_Minus.png`, `Icon_Plus.png`; not toggles, greyed at 1 x 1 and 9 x 9, tooltips show the size).
- **`VoxelObjectPlacer`**: while the placer is on, one button per decoration in its palette (Tree, Pine, Bush, Rock in the scene; keys 1-9). See section 8.

### Shared look, side bar and windows

`RTSUISkin` draws the sprites (window frame, bar frame without the inner groove, button, pressed button, well, separator) and builds icon buttons, text buttons, labels and colour swatches, so every bar and window matches. Whatever creates one disposes it.

`RTSSideBar` is a separate component (the tools find "the" toolbar by type): a vertical bar in the top left corner, the same button size, spacing and frame padding as the toolbar's defaults, with `AddButton(id, icon, tooltip, toggle)`, `SetToggled` and the `Clicked` event. Its tooltips show to the right. Canvas sorting order 100.

`RTSWindow` is the base of a centred window (640 × 440 reference pixels by default, sorting order 110): a title bar with an optional Back button and a close button, `ScrollList` for rows 32 high, and `ConfirmButton` (a second click within 3 seconds on "Sure?"). `Refresh` runs 4 times a second while open. The IMGUI labels of the rail system are not drawn where a window covers them.

The rail screens (`RailScreens` on the World, [RailUI.md](RailUI.md) §8, [RailNetwork.md](RailNetwork.md) §8-10) add the side bar's **Trains**, **Lines** and **Map** (M) buttons, the two lists and the train, line and stop windows, one window at a time. `RTSUISkin.InputField` is a one-line text field in the well style; while one has focus, `RTSTools.TypingInUI` is true and no tool or camera key acts.

### Clicks over the bar

The brush and the placer ignore clicks while the pointer is over UI (*Blocked By UI*), and the camera ignores the scroll wheel over UI, so using the bar never edits the terrain or zooms the map behind it. Toolbar buttons don't keep keyboard focus after a click.

---

## 10. RTS camera (`VoxelRTSCamera`)

Put it on the camera (it is on **Main Camera** in the scene). It finds the first `VoxelWorld` and `VoxelTerrainBrush` in the scene if none are assigned.

### Controls

| Input | Does |
|---|---|
| Middle drag | Rotate: left/right turns, up/down tilts. |
| Shift + middle drag | Pan (the ground follows the mouse). |
| Right drag | Pan (also with the brush on, except during a brush stroke or right after cancelling one). |
| Scroll wheel | Zoom toward the point under the cursor (the only zoom control). Ignored over UI. |
| WASD / arrow keys | Pan. |
| Q / E | Rotate left / right. |
| Shift (held) | Faster keyboard and edge panning. |
| Cursor near a screen edge | Edge scroll (see below). |

### Settings

| Group | Setting | Default | Meaning |
|---|---|---|---|
| Pan | Pan Speed | 12 | Keyboard / edge pan speed at a zoom distance of 10 units. Scales with zoom, so panning feels the same at any height. |
| | Fast Pan Multiplier | 2.5 | Speed-up while Shift is held. |
| | Edge Scroll | on | Pan when the cursor is near a screen edge. |
| | Edge Zone | 0.035 | Width of the edge border as a fraction of the **screen height** (3.5%), so it scales with resolution. |
| | Edge Ramp | 1.5 | How the speed builds up inside the border: 0 at the inner border, full at the screen edge. 1 = linear, higher = slow at first and fast only right at the edge. |
| | Bounds Padding | 4 | How far the view centre may go past the edge of the world. |
| Rotate | Mouse Rotate Speed | 0.25 | Degrees per pixel of drag. |
| | Key Rotate Speed | 90 | Degrees per second for Q / E. |
| | Min / Max Pitch | 20 / 85 | Tilt limits in degrees. |
| Zoom | Min / Max Distance | 4 / 120 | Zoom limits (distance from the view centre). |
| | Zoom Step | 0.15 | Fraction of the distance changed per scroll notch. |
| | Zoom To Cursor | on | Keep the point under the cursor in place while zooming. |
| Terrain | Min Clearance | 1.5 | Lowest the camera may get above the terrain under it. |
| Smoothing | Smoothing | 12 | How fast the camera eases to its target. Higher = snappier, 0 = none. |

### How it works

- The camera **orbits a focus point** on the ground at a yaw, pitch and distance. Input changes target values; every frame the real values ease toward them (exponential smoothing), which gives the soft glide.
- At start it takes its yaw and pitch from where the camera is pointing in the scene, and its focus from the terrain point it is looking at.
- **Follows the terrain:** the focus height is taken from a straight-down ray at its XZ position, so the view rises over hills and drops into valleys. If a hill sits between the focus and the camera, the camera is lifted to *Min Clearance* above it and keeps looking at the focus. These rays use `VoxelWorld.Raycast` (the mesh data, section 6), not physics.
- **Stays over the map:** the focus is clamped to the world's bounds (from the block renderers) plus *Bounds Padding*. If the world is generated at Start, the bounds are picked up once the blocks have meshes.
- Panning moves along the ground in the direction the camera faces, ignoring tilt, so it stays level.
- **Zoom to cursor** moves the focus toward the point under the cursor by the same fraction the distance shrinks, so that point stays put.
- **Edge scroll** only runs when the game window has focus, the cursor is inside it and no mouse drag is going on.
- It uses unscaled time, so it still works while the game is paused. Both the new Input System and the old `Input` class are supported. One scroll notch is normalised to 1 (Windows reports 120).

---

## 11. Sample scene and project setup

### What is in `SampleScene`

| Object | Components |
|---|---|
| World | Instance of `Assets/Prefabs/World.prefab`: `VoxelWorld` (20 × 20 blocks of 32 columns, `Block_x_z` children rebuilt on load, not saved), `VoxelTerrainBrush`, two `VoxelObjectPlacer`s: decorations (palette: Tree, Pine, Bush, Rock) and stops (category Stop, palette: Stop_Sign); `TrackTool` (the nine track pieces and their left-hand versions), `TrackStructures`, `RailNetwork`, `RailLines`, `TrainTool`, `SignalTool` and `RailScreens` (which adds `LineOverlay` and `LineStopPicker` when the game starts). |
| Main Camera | `VoxelRTSCamera`. |
| RTS Toolbar | `RTSToolbar` (railroad, stops, signals, engines, decorations and brush buttons). The side bar "RTS Side Bar" is made when the game starts. |
| Clouds | `VoxelClouds`: 70 blocky clouds drifting at 80 to 100 units, rebuilt from a seed on load ([Lighting.md](Lighting.md)). |
| Directional Light, Global Volume | Sun (warm, hard shadows) and post-processing. The scene also sets gradient ambient light, linear fog and the `VoxelSky` skybox ([Lighting.md](Lighting.md)). |

Press Play: switch the brush on with the excavator button or B, the decorations with the box button or P, the railroad pieces with the rail button or T, stops with the sign button or U, and trains and lines with the engine button or Y ([RailSystem.md](RailSystem.md) §9).

### Map tuning: large flat valleys, lakes and a few snowy mountains

The World is saved as `Assets/Prefabs/World.prefab` and the scene holds an instance of it. The prefab stores only the settings: *Save Blocks* is off, so the 400 blocks are not saved anywhere and are rebuilt from the seed when the scene opens or the game starts (about 5 to 7 seconds with vegetation). Hand edits made with the brush are lost on reload; turn *Save Blocks* on to keep them (the files then grow to hundreds of MB at this size).

| Setting | Value |
|---|---|
| Block Count / Block Size | 20 x 20 / 32 (640 x 640 columns) |
| Max Height | 60 |
| Seed | 169960 |
| Noise Scale | 0.005 |
| Octaves / Persistence / Lacunarity | 5 / 0.5 / 2 |
| Base Height / Height Range | 0 / 58 |
| Snow Height | 34 |
| Lakes | on, Min Lake Size 400, Min Lake Depth 2, Sea Level 0 |
| Height Curve keys | (0, 0.017) (0.28, 0.025) (0.36, 0.1034) (0.60, 0.124) (0.65, 0.182) (0.68, 0.38) (0.72, 0.65) (0.76, 0.83) (0.82, 1.0) |

The curve has three parts. The lowest tenth or so of the noise range stays near 1 voxel, giving low basins that fill up as lakes. The wide middle (about 80% of the map) rises only from about 6 to 7 voxels, so it becomes large flat valleys. The top few percent climbs steeply to full height, which makes the mountains.

Result: about 76% of the columns are flat land at height 6 to 7, 9% is water in 6 lakes, there are 4 mountains, and about 2% of the map is above the snow line.

![Whole map](screenshots/terrain_20x20_whole.png)

![Close view](screenshots/terrain_20x20_close.png)

### Vegetation numbers

Measured in the editor on the sample map (Windows, GeForce GTX 1080, Game view 1600 x 900):

| | Value |
|---|---|
| Objects | 52,187: 31,157 trees, 1,309 pines, 17,442 bushes, 2,279 rocks |
| Generate (terrain, water, vegetation, merged meshes) | 5.4 to 7.4 s |
| Merged meshes | 400 (one per block), 2.57 million vertices, 1,555 submeshes in all |
| Play mode, merged | about 90 FPS, 3,800 draw calls |
| Play mode, one renderer per object (same objects) | 4.5 FPS, 196,000 draw calls |
| Play mode, before (one renderer per object, old density, 68,700 objects) | 2.5 FPS, 283,000 draw calls |

The merged version looks the same: rendered from the same camera, the two versions differ in fewer than 20 pixels.

With the World selected and the Move tool's handle set to *Center*, the Scene view works out the centre of every child each frame. With 52,000 objects that takes about 50 ms per frame, so Play mode drops to about 13 FPS. Deselect the World or switch the handle to *Pivot* when measuring.

### Project cleanup

The Unity template's tutorial and default files were removed: `Assets/TutorialInfo/`, `Assets/Readme.asset`, `Assets/InputSystem_Actions.inputactions` (the build settings no longer reference it) and `Assets/Editor/HubForceResolve.cs`. The project's own content lives in `Assets/Scripts`, `Assets/Materials`, `Assets/Prefabs`, `Assets/Textures` and `Assets/Scenes`; `Assets/Settings` holds the URP pipeline, renderer and volume assets.

The scripts are sorted by area: `Assets/Scripts/Rails` (track network, trains, stops, lines, trains tool), `Assets/Scripts/Terrain` (terrain block, water, slots, in-game brush), `World` (world generator and vegetation), `Placement` (placeables and the placer), `Camera` (RTS camera) and `UI` (toolbar), and under `Assets/Scripts/Editor` the editor-only `Terrain` (inspectors, Scene view brush), `Placement` (sample placeables), `UI` (toolbar menu) and `Import` (texture importer). There is no assembly definition, so everything compiles into the default `Assembly-CSharp` / `Assembly-CSharp-Editor` assemblies. The sample placeables were reduced to the four decorations (the old Rail, Signal and Bridge test prefabs and their Steel and SignalRed materials were removed).

### Driving the Editor from the command line

The project includes the `com.unity.pipeline` package, which lets the `unity` command-line tool talk to the running Editor over a local HTTP API (for example `unity command scene save`, script evaluation, or capturing the Scene view). It is how automated tools compile, run Play mode and take screenshots while the Editor is open. The full command list is in `Library/PackageCache/com.unity.pipeline@*/Documentation~/index.md`. The Editor's access token is stored in `Library/Pipeline/`; don't share or commit it (`Library` is not in version control).

---

## 12. Common tasks

- **New map:** add a Voxel World from the GameObject menu (or use the `World` object in `SampleScene`), set the layout and noise, press Generate.
- **Try different shapes:** change noise settings, then Generate. Use *New Seed + Generate* for a fresh map, or change Offset to look at another part of the same one.
- **Flat valleys and steep peaks:** bend the Height Curve so it stays low and rises late.
- **Move the snow line:** change Snow Height on the world; it updates immediately.
- **Add a tile:** widen `VoxelAtlas.png` by one 16-pixel tile and point a tile setting at the new column. With *Atlas Grid From Texture* on, nothing else needs changing.
- **Change the look of all blocks:** edit `Terrain_Block.prefab` (blocks keep their prefab link in the editor) or set the world's Material.

- **Add a lake by hand:** brush Water mode, left click to add water voxels; in the editor Shift + left click fills a whole hollow.
- **Make something placeable:** add `VoxelPlaceable` to its prefab and set its slots and rules; add it to the placer's palette.
- **Add a track piece:** add a path class in `Rails/TrackPath.cs` (and its `TrackPathKind`) and a `Save(...)` line in `VoxelSampleTracks.Create` (footprints are computed from the bed), put an `Icon_Track_<Name>.png` in `Assets/Textures/Icons`, and run the menu with Play mode stopped. See [Tracks.md](Tracks.md).
- **Add a decoration to the toolbar row:** give its `VoxelPlaceable` the Decoration category and an Icon (an `Icon_*.png` imports as a sprite automatically), then add it to the placer's palette.
- **Add a toolbar button:** replace a blank `empty*` placeholder in the RTS Toolbar's Icons list (set an id, icon, tooltip and On Click), or call `AddIcon` from code. Tick *Toggle* for an on/off tool.
- **Make edge scrolling less touchy:** lower *Edge Zone* on the camera, or raise *Edge Ramp* so it only gets fast right at the edge.

## 13. Limits and gotchas

- It is a heightmap: one surface per column, no caves or overhangs.
- **Shared keys:** the camera always reads WASD, arrows and Q/E. It has no zoom keys (R used to zoom and clashed with the placers' rotate key), so **R** only turns the next placement. Digits 1-9 go to whichever of brush, placer or trains tool is on (only one can be). Tool keys: B brush, P decorations, T railroad, U stops, Y trains.
- Fine footprints only matter between two objects that both have one. A track next to an object without one (a decoration, your own building) is checked by whole tiles.
- **Tags must exist.** Blocked By / Clears tags are Unity tags; add them in *Project Settings > Tags and Layers* (the sample menus add Track, Decoration and Stop). Add tags and run the sample menus with **Play mode stopped**: tags added during Play mode are not written to `ProjectSettings/TagManager.asset`. A rule tag that isn't defined matches nothing, and the editor warns once. Footprints are whole tiles: a bush in an edge slot counts for its whole tile.
- Rules are checked when placing only: `RotateObject`, terrain edits under an object, or editing a prefab's footprint after placing don't re-check or move anything. The occupancy map keeps the tiles an object was entered under until it is rebuilt.
- Footprints assume the centre slot's pivot at the tile centre; on an edge slot they are turned with the slot but still counted from the slot's own tile.
- Right drag pans the camera whenever the *brush* is off, including while a placer or the trains tool is on, where right click also removes something (an object, a train or the last picked stop). A right click that becomes a drag can do both.
- The toolbar's layout and colour settings are read once when the UI is built, at the start of Play mode.
- Water is one flat level per column, with no flow. Digging next to a lake does not make the water spread, and water voxels can float; this is by design (visual only).
- Decoration objects don't draw themselves (see *Merged decoration mesh*). Changing a decoration's renderer at runtime does not show until the merged mesh is rebuilt.
- Only top faces have slots. Each face has its own edge slots; two neighbouring faces don't share one.
- Slopes are always one voxel high.
- Generate and Clear wipe hand edits and can't be undone.
- Every edit rebuilds the whole block mesh (and its collider). With 32 × 32 blocks that is fast; very large standalone terrains will be slower to edit.
- Default atlas settings in code (`atlasGrid = (3, 1)`) only matter if *Atlas Grid From Texture* is turned off; with the current 4-tile atlas you would then need to set it to `(4, 1)`.
- The comment in `PixelTextureImporter.cs` still says the atlas is 32 × 16; it is now 64 × 16. The setting itself (no rescaling) is correct either way.
