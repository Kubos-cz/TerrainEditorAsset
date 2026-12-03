# Railroad Track Pieces

This document describes the track pieces: what they are, their exact geometry, how they join, the placement code underneath them, and the open questions. The rail system built on them (track graph, trains, stops, lines) is described in [RailSystem.md](RailSystem.md). Levels, bridges, tunnels, ramps, snapping and electrification are specified in [TrackBuilding.md](TrackBuilding.md). The terrain, slots and placement system they sit on are explained in [VoxelTerrain.md](VoxelTerrain.md) (section 8, *Object slots*).

All code lives in the `TerrainEditor` namespace.

---

## 1. Current state

What works:

- Five track pieces (`Track_Straight`, `Track_Long`, `Track_Curve`, `Track_CurveWide`, `Track_Ramp`) are `VoxelPlaceable` prefabs of the **Track** category, tagged **Track**, placed in the **centre slot** of a column at a **level** (§4a).
- In Play mode the **rail button** (or **T**) opens the **Track tool** (`Rails/TrackTool.cs`, [TrackBuilding.md](TrackBuilding.md) §6): pick a piece in the second toolbar row (or 1-5). With **snapping** (G, on by default) the piece jumps onto the nearest open end, turned and levelled to join it, and R picks the other way it can join. Without it the piece is centred on the mouse, R turns it and Z / X lower or raise it. Left click places, right click removes (tunnels included). In the editor the Scene view brush's Objects mode places track at face level, with Undo.
- **Footprints without physics.** Each piece covers a set of tiles plus a finer set of quarter-tile cells. A track can't be placed over another track (*"Track in the way"*), placing a track removes the decorations (trees, bushes, rocks) on its tiles, and decorations can't be placed on track tiles.
- Pieces line up on the grid: every piece starts and ends in the middle of a tile edge, so they join end to end. Ovals, loops and double track (two tracks one tile apart, turning together) can be built.

- **Rails and trains** (see [RailSystem.md](RailSystem.md)). Every piece carries its ends and route (`TrackPiece`), the World builds a track graph from the placed pieces (`RailNetwork`), and engines drive on it by themselves, shuttling or serving lines of stops.

What is deliberately **not** there yet:

- **No** signals, switches (points), crossings, stations or curved ramps, and trains don't see each other. Stops only go on ground track.
- **Terrain edits respect track:** the brushes refuse an edit that would leave a track in the ground, under water or without its tunnel cover ("Track in the way"). `RotateObject` and script edits don't check anything.
- **Play-mode placements are not saved.** The sample world (`World.prefab`, *Save Blocks* off) is rebuilt from its seed when the scene opens, so hand-placed tracks in the editor are lost on reload too unless *Save Blocks* is on.

---

## 2. Coordinates and rotation

- One **tile** = one voxel column = 1 world unit at the default voxel size. Blocks are 32 × 32 tiles; a `VoxelWorld` is a grid of blocks.
- A piece is placed on a **pivot tile** (x, z) of a block. Its pivot is the centre of that tile's top face. Below, piece geometry is given in **tile units from the pivot**: x = right (+X), y (or z) = forward (+Z), at rotation 0.
- The tile at offset (i, j) spans i - 0.5 .. i + 0.5 across and j - 0.5 .. j + 0.5 ahead. So a tile edge midpoint is a point like (0, -0.5) or (2.5, 2).
- **Rotation** is in quarter turns, 0-3 (`PlaceObject(..., rotation)`, R in the placer). `VoxelTerrain.GetSlotPose` turns the centre slot by `Quaternion.Euler(0, rotation * 90, 0)`: +90° of yaw per turn, clockwise seen from above. Forward (+Z) becomes right (+X):

  | Turn | Heading +Z becomes | Offset (x, y) becomes |
  |---|---|---|
  | 0 | +Z | (x, y) |
  | 1 | +X | (y, -x) |
  | 2 | -Z | (-x, -y) |
  | 3 | -X | (-y, x) |

  `VoxelPlaceable.RotateCell(cell, turns)` does exactly this for tile offsets.
- On a sloped face a piece with *Align To Surface* (all tracks) is tilted to the face normal; the turn above is applied around that normal.
- Converting to world space: a point (px, pz) in piece units, placed on tile (x, z) of block B, is at block-grid position (x + 0.5 + px', z + 0.5 + pz'), where (px', pz') is the point turned as above; `B.GridToWorld` / `B.transform.TransformPoint(gridPos * voxelSize)` gives the world position. World column = `B.ColumnOrigin + (x, z)`.

---

## 3. The pieces

All four are built by `VoxelSampleTracks` from a centreline path (straight line or quarter circle) that starts at the near (-Z) edge of the pivot tile, heading +Z.

| Prefab | Path | Length | Entry (rot 0) | Exit (rot 0) | Rise |
|---|---|---|---|---|---|
| Track_Straight | straight | 1 | (0, -0.5) heading +Z | (0, 0.5) heading +Z | 0 |
| Track_Long | straight | 4 | (0, -0.5) heading +Z | (0, 3.5) heading +Z | 0 |
| Track_Curve | quarter circle, radius 2.5, centre (2.5, -0.5), turns right | 2.5π/2 ≈ 3.93 | (0, -0.5) heading +Z | (2.5, 2) heading +X | 0 |
| Track_CurveWide | quarter circle, radius 3.5, centre (3.5, -0.5), turns right | 3.5π/2 ≈ 5.50 | (0, -0.5) heading +Z | (3.5, 3) heading +X | 0 |
| Track_Ramp | straight, climbing evenly (`RampPath`) | 4 (on the ground) | (0, -0.5) heading +Z | (0, 3.5) heading +Z, 1 voxel up | 1 |

Track_Ramp has Track_Long's footprint and fine footprint. Turned round (R, or snapped by its far end) it goes down.

**Pieces with several routes** ([RailNetwork.md](RailNetwork.md) §3, built by `VoxelSampleTracks.Switches.cs`), ground and cut tiles only ("Switches go on the ground"), left and right handed (`_L`, `_R`; F flips the hand in the Track tool):

| Prefab | Ends (rot 0) | Routes | Speed limits |
|---|---|---|---|
| Track_Switch_R / _L | toe (0, -0.5); heels (0, 3.5) and (±1, 3.5) | straight 4 (normal), S-curve 4 shifting ±1 (reverse) | 1.5 on the S-curve |
| Track_Junction_R / _L | toe (0, -0.5); (0, 2.5); (±2.5, 2) | straight 3 (normal), small curve right / left (reverse) | 1.5 on the curve |
| Track_Crossing | (0, ±0.5), (±0.5, 0) | two straights 1, crossing, no points | none |
| Track_Crossover_R / _L | (0, -0.5), (0, 3.5), (±1, -0.5), (±1, 3.5) | two straights 4 (normal), S-curve from the first to the second track (reverse) | 1.5 on the S-curve |
| Track_Scissors (X crossing) | (0, -0.5), (0, 3.5), (1, -0.5), (1, 3.5) | two straights 4 (normal), both S-curves, crossing in the middle (reverse) | 1.5 on the S-curves |

A single crossover has **one diagonal**: Crossover_R takes trains from the left track to the right heading up (+Z), and from the right to the left heading down. The other diagonal is Crossover_L; R in the Track tool steps through both (a crossover turned 180° is itself, so its R cycle is right r0, r1, then left r0, r1). The X crossing has both diagonals.

Their points are a track flag (`VoxelTerrain.PointsFlag`); `TrackSwitchView` shows the points rails and the stand's target (green normal, yellow reverse). The small curve is limited to 2 tiles/s and the wide curve to 2.5.

The curve's path in piece units, for t = s / R from 0 to π/2 (s = distance along it):

```
position = (R - R cos t, -0.5 + R sin t)      forward = (sin t, cos t)
```

There is only a right-turning curve piece (the junction's left hand uses `CurveLeftPath`). A **left turn** is the same piece driven the other way: a right curve, turned with R, whose exit you enter. Because pieces have no direction, that's all a left turn needs.

### Ends for every rotation

Entry is always the near edge of the pivot tile, turned. Exits:

| Prefab | Rot 0 | Rot 1 | Rot 2 | Rot 3 |
|---|---|---|---|---|
| Entry (all pieces) | (0, -0.5) +Z | (-0.5, 0) +X | (0, 0.5) -Z | (0.5, 0) -X |
| Track_Straight | (0, 0.5) +Z | (0.5, 0) +X | (0, -0.5) -Z | (-0.5, 0) -X |
| Track_Long | (0, 3.5) +Z | (3.5, 0) +X | (0, -3.5) -Z | (-3.5, 0) -X |
| Track_Curve | (2.5, 2) +X | (2, -2.5) -Z | (-2.5, -2) -X | (-2, 2.5) +Z |
| Track_CurveWide | (3.5, 3) +X | (3, -3.5) -Z | (-3.5, -3) -X | (-3, 3.5) +Z |

Curve centres: Track_Curve (2.5, -0.5), (-0.5, -2.5), (-2.5, 0.5), (0.5, 2.5); Track_CurveWide (3.5, -0.5), (-0.5, -3.5), (-3.5, 0.5), (0.5, 3.5) for rotations 0-3.

### Footprints

Each piece covers whole **tiles** (`VoxelPlaceable.Footprint`, plus the pivot tile) and quarter-tile **fine cells** (`FineFootprint`). Both are computed by the menu from the bed shape, not typed in: the 12-texel bed is sampled on a 1/64-voxel grid along the centreline, and a cell counts when the bed reaches **at least 1 texel** into it.

| Prefab | Tiles (rot 0, offsets from pivot) | Fine cells |
|---|---|---|
| Track_Straight | (0,0) | 16 |
| Track_Long | (0,0) (0,1) (0,2) (0,3) | 64 |
| Track_Curve | (0,0) (1,0) (0,1) (1,1) (2,1) (1,2) (2,2) | 56 |
| Track_CurveWide | (0,0) (0,1) (1,1) (0,2) (1,2) (2,2) (1,3) (2,3) (3,3) | 80 |

```
Track_Curve tiles (rot 0)        Track_CurveWide tiles (rot 0)
 y                                y
 2  . # #  -> exit (2.5, 2)       3  . # # #  -> exit (3.5, 3)
 1  # # #                         2  # # # .
 0  P #                           1  # # . .
    0 1 2  x                      0  P . . .
    ^ entry (0, -0.5)                0 1 2 3  x
                                     ^ entry (0, -0.5)
```

The small curve's bed grazes tile (0, 2) by only half a texel, so that tile stays free; it cuts the corners of (1, 0) and (2, 1) by about 1.3 texels, so those count.

**Fine cells** are 1/4 tile (4 texels) and counted from the pivot tile's **centre**: cell (i, j) spans i/4 .. (i+1)/4 across and j/4 .. (j+1)/4 ahead, so the tile centre is the corner of 4 cells. A quarter turn maps cell (x, y) to (y, -x - 1). In the world map a fine cell is `column * 4 + (2, 2) + offset`.

### Rules on the prefabs

| | Tag | Blocked By Tags | Clears Tags |
|---|---|---|---|
| Track pieces | Track | Track | Decoration |
| Tree, Pine, Bush, Rock | Decoration | Track | (none) |

- Track vs track: blocked only where their **fine cells** meet (both have a fine footprint).
- Everything else (clearing decorations, decorations vs track): **whole tiles**, any slot of the tile.

### Cross-section and scale

Sizes in texels (16 texels = 1 voxel), measured from the centreline and the face:

| Part | Size | Notes |
|---|---|---|
| Ballast (bed) | 12 wide × 1 high | 3/4 of a tile, so neighbouring tracks one tile apart have a 4-texel gap. |
| Sleepers | 10 long × 2 wide × 1 high | 4 per tile (pitch 1/4), half a pitch from each end so pieces join with even spacing. |
| Rails | 1 × 1, 5 texels apart centre to centre | inner edges 2 texels and outer edges 3 texels from the centreline; gauge about 0.3 voxel. |
| Total height | 3 | on top of the face |

Scale: the sample tree is about 15 texels tall. A train on this track would be about as wide as the tree's crown and half its height: bigger than real life against the tree, so it reads well from the RTS camera.

Each prefab is a root with `VoxelPlaceable` and three children, *Ballast*, *Sleepers* and *Rails*, each a `MeshFilter` + `MeshRenderer`. Track pieces are **not** merged into the decoration mesh; they draw themselves.

---

## 4. How pieces join

Every end is the midpoint of a tile edge, heading straight across that edge. Two pieces join when one's exit is the other's entry (or exit) at the same point with the same or opposite heading. Examples, with the first piece at rotation 0 on tile (0, 0):

- **Straight line:** `Track_Long` on (0, 0) ends at (0, 3.5) → next piece on tile (0, 4), rotation 0.
- **Right turn:** `Track_Curve` on (0, 0) ends at (2.5, 2) heading +X → next piece on tile (3, 2), **rotation 1**.
- **Wide right turn:** `Track_CurveWide` on (0, 0) ends at (3.5, 3) → next piece on tile (4, 3), rotation 1.
- **Loop:** four `Track_Curve`s, each turned one step more than the last, make a circle 5 tiles across. Straights between them stretch it into an oval.

```
Circle from four small curves, driven clockwise (seen from above, +Z up):

      rot 0 ─→─→─ rot 1        rot 0: up the left side, turning right along the top
        ↑            ↓          rot 1: along the top, turning down the right side
        ↑            ↓          rot 2: down the right side, turning along the bottom
      rot 3 ─←─←─ rot 2        rot 3: along the bottom, turning up the left side
```

### Double track

Two tracks one tile apart turn together with one **small** and one **wide** curve. They are concentric (both centres at the same point), so the tracks stay one tile apart all the way round.

```
Right turn, rotation 0, tiles relative to the small curve's tile (schematic).
I = inner track, O = outer track; S = straight, C = small curve, W = wide curve.

  y  3    .  .  .  .  S(O)     outer leaves the wide curve at (2.5, 3)* → straight on (3, 3)
     2    .  .  .  .  S(I)     inner leaves the small curve at (2.5, 2) → straight on (3, 2)
     1    .  .  .  .
     0    W  C                 curves start on the same row, at the near edge y = -0.5
    -1    S  S                 straights before the turn
         -1  0  1  2  3   x
```
\* The wide curve sits one tile to the left (x = -1), so its exit (3.5, 3) in its own frame is (2.5, 3) in the small curve's frame: both tracks leave through the same column edge, x = 2.5.

- Small curve on the **inner** track (the side the turn goes to) at (0, 0); wide curve on the outer track at (-1, 0); same rotation.
- Both start on row 0 at the near edge (y = -0.5), and both end on the same column edge x = 2.5 (relative to the small curve's tile): the inner one 2 tiles ahead (row 2), the outer one 3 ahead (row 3). The straights after the turn go on tiles (3, 2) and (3, 3) with rotation 1, still one tile apart.
- Turning the other way is the same pair turned round (R): no third radius is needed.
- Two **small** curves also fit side by side if the outer one is one tile further ahead, at (-1, 1). They leave one row apart as well (the outer one at (1.5, 3), a tile further back than the inner one's (2.5, 2)), but the gap widens to about 1.4 tiles in the middle of the turn.

Why the fine cells matter: the two concentric beds are 4 texels apart and share tiles where they run diagonally. Whole-tile footprints would refuse the second curve. With 4-texel cells and the 1-texel rule, two beds can only claim the same cell if they come within about 3 texels of each other, so close parallel tracks fit and crossing or overlapping ones are still refused. Tested: double turns in all 4 rotations place cleanly; a curve shifted one tile, a straight across a curve and a curve on the other curve's tile are all refused.

---

## 4a. Levels, tile classes and what is drawn

A placed piece stores a **level**: the whole-voxel height its bed sits on at the pivot. It keeps it when the terrain changes. Each end has a **rise** above it (`TrackEnd.rise`, 1 on the ramp's far end), and joints need the same tile edge **and level**.

Each footprint tile is classified from the ground and the deck height over it (`TrackPlacement`): **Ground** (flat dry ground at the level), **Raised** (an embankment up to 1 voxel, else a bridge; always a bridge on water), **Tunnel** (2 voxels of ground or more above), **Cut** (a little too high: dug flat when placed) or **Blocked**. A piece is all tunnel or not tunnel at all, a bridge pier is at most 16 voxels, and two tracks can cross when their levels are 2 or more apart.

`TrackStructures` (on the World) builds the bridge decks, piers, abutments, embankments, tunnel portals and, on electrified pieces, the overhead wires and masts, along each piece's own path. Sizes: [TrackBuilding.md](TrackBuilding.md) §2.4, §2.5 and §2.7.

---

## 5. Code you can build on

### `VoxelPlaceable` (on every piece)

| Member | Meaning |
|---|---|
| `Category` (`VoxelPlaceableCategory.Track`) | Which placer offers it (the rail row). |
| `Slots` (`VoxelSlotMask.Center`) | Tracks use the centre slot only. |
| `AllowSlopes`, `AlignToSurface`, `Water`, `HeightOffset` | Placement rules and pose (see VoxelTerrain.md). |
| `List<Vector2Int> Footprint` | Extra tiles at rotation 0 (pivot implied). |
| `List<Vector2Int> FineFootprint`, `HasFineFootprint`, `const int FineCellsPerTile = 4` | Quarter-tile cells at rotation 0, from the tile centre. |
| `string[] BlockedByTags`, `string[] ClearsTags` | Tag rules. |
| `void GetFootprintCells(int quarterTurns, List<Vector2Int> cells)` | Turned tile offsets, (0, 0) first. |
| `void GetFineFootprintCells(int quarterTurns, List<Vector2Int> cells)` | Turned fine cells. |
| `static Vector2Int RotateCell(Vector2Int c, int quarterTurns)` | The turn used everywhere. |
| `static bool HasAnyTag(GameObject target, string[] tags)` | Tag test by name (safe for undefined tags). |

### `VoxelTerrain` (one block)

| Call | Does |
|---|---|
| `bool CanPlace(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int rotation, out string reason)` | All rules: face, slot kind, slope/water, footprint on the map, blocked-by tags (fine cells between tracks), slot free unless cleared. |
| `GameObject PlaceObject(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int rotation = 0)` | Removes what the piece clears, then places it. Null if not allowed. |
| `GameObject RemoveObject(int x, int z, VoxelSlot slot, bool destroy = true)` | Removes the object placed on that tile and slot (its pivot). |
| `bool RotateObject(int x, int z, VoxelSlot slot, int quarterTurns)` | Turns a placed object (no rule check). |
| `GameObject GetObject(int x, int z, VoxelSlot slot)`, `int GetObjectRotation(...)` | Look up by pivot. |
| `Pose GetSlotPose(int x, int z, VoxelSlot slot, int rotation, VoxelPlaceable placeable)` | World pose of a piece's pivot (position on the face, tilt, turn). |
| `bool FindSlot(VoxelHit hit, VoxelPlaceable filter, out VoxelSlot slot)`, `bool FindOccupiedSlot(VoxelHit hit, out VoxelSlot slot)` | Slot under a raycast hit. |
| `bool FindObjectToRemove(VoxelHit hit, out VoxelObjectRef target)` | The object a remove click takes, including a multi-tile piece covering the tile. |
| `void GetObjectsCovering(int x, int z, List<VoxelObjectRef> result)` | Every object whose footprint covers a tile (from any tile or block). |
| `void CollectClears(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int rotation, List<VoxelObjectRef> result)` | What a placement would remove. |
| `void GetFootprintColumns(...)`, `void GetFineFootprintCells(...)` | World columns / world fine cells a placement covers. |
| `Vector2Int ColumnOrigin` | The block's first world column. |
| `VoxelTerrain ResolveColumn(Vector2Int worldColumn, out int lx, out int lz)` | Block and local column of a world column. |
| `void MarkOccupancyDirty()` | Forces a rebuild of the occupancy map before the next query. |

`VoxelObjectRef` is `{ VoxelTerrain terrain; Vector2Int column; VoxelSlot slot; GameObject instance; }`: where the object is placed (its pivot), in its own block.

### `VoxelWorld`

- `VoxelTerrain BlockAtColumn(Vector2Int column, out int lx, out int lz)`: block and local column of a world column.
- `IReadOnlyList<VoxelTerrain> Blocks`, `bool Raycast(Ray ray, out VoxelHit hit, out VoxelTerrain block)`.
- The occupancy map (`VoxelOccupancy`, internal) lives on the world: one dictionary from world column to the objects covering it, and one from world fine cell to objects with a fine footprint. It isn't saved; it is rebuilt from the blocks' placed-object lists when stale (load, script reload, Undo/Redo, Generate/Clear, a block enabled or disabled, objects deleted by hand) and updated by `PlaceObject`, `RemoveObject` and `RotateObject`.

### `VoxelObjectPlacer` (the railroad placer on `World.prefab`)

- `event Action<GameObject, VoxelTerrain, Vector2Int, VoxelSlot> Placed` (instance, block, column, slot) and `event Action<VoxelTerrain, Vector2Int, VoxelSlot> Removed`: for game code that reacts to the player's placements.
- `Select(VoxelPlaceable)`, `Rotation`, `Selected`, `HoverReason`, `PlacerActive`, `Category`.
- Its ghost preview is tinted with `CanPlace(..., rotation, ...)`, so new rules show up in the preview automatically.

Note: the scene brush and `VoxelWorld` generation place and remove objects without these events. So the `RailNetwork` doesn't use them: it is rebuilt from the placed objects whenever the occupancy map changes ([RailSystem.md](RailSystem.md) §5.1).

---

## 6. Assets and menus

| Path | What |
|---|---|
| `Assets/Prefabs/Placeables/Track/Track_*.prefab` | The five pieces. |
| `Assets/Prefabs/Placeables/Track/Structures/` | `Track_Portal.prefab`, its meshes, and the Steel, Masonry, MasonryDark, Earth, Mast, Wire and VoxelTunnelDark materials. |
| `Assets/Textures/Placeables/VoxelProp_Steel/Masonry/Earth/Mast.png` | Textures of the structures. |
| `Tools/ArtGen/railroad_tracks.py` | Generator of the track and structure textures and the rail icons. |
| `Assets/Prefabs/Placeables/Track/Meshes/` | `<Piece>_Ballast/_Sleepers/_Rails.asset`, generated. |
| `Assets/Prefabs/Placeables/Track/Materials/` | Ballast, Sleeper, Rail (URP/Lit, matte, white base colour). |
| `Assets/Textures/Placeables/VoxelProp_Ballast/Sleeper/Rail.png` | 16 × 16 tileable pixel textures, generated procedurally (the bottom 4 rows of the rail texture are the dark sides, the rest the bright railhead). |
| `Assets/Textures/Icons/Icon_Rail.png`, `Icon_Track_Straight/Long/Curve/CurveWide.png` | 24 × 24 toolbar icons (1-pixel dark outline, same palette as the textures). |
| `Assets/Scripts/Editor/Placement/VoxelSampleTracks.cs` | Builds everything above. |

Menus (run them with **Play mode stopped**):

- *Tools > Voxel Terrain > Create Sample Track Pieces*: (re)builds the materials, meshes and prefabs in place (same assets, same GUIDs), computes the footprints, builds the structure materials and the portal, makes sure the Track and Decoration tags exist, and gives every `VoxelWorld` (in its prefab when it is a prefab instance, e.g. `World.prefab`) the `TrackTool` with the pieces and the `TrackStructures`, removing the old Track placer.
- *Tools > Voxel Terrain > Create Sample Placeables*: the decorations, then the above.

*Create Sample Track Pieces* also runs *Create Sample Trains* (stop sign, engine controller, rail components on the World; see [RailSystem.md](RailSystem.md) §7.3).

**Adding a piece:** the paths are in `Scripts/Rails/TrackPath.cs` (`ITrackPath`: `Length`, `Sample(s, out position, out forward)`, `LengthScale(across)`). For a new shape add a class there and a `TrackPathKind` (at the end) for it in `TrackPaths.Create`; then add a `Save(...)` line (kind, size and rise) in `VoxelSampleTracks.Create`, add `Icon_Track_<Name>.png`, and run the menu, which also puts it in the Track tool's row. Mesh, sleepers, footprint, fine footprint and the `TrackPiece` ends all come from the path (the menu assumes two ends: the entry at (0, -0.5) and the path's end). A climbing path that isn't straight also needs `TrackPlacement.DeckSpan` extended.

---

## 7. Gotchas

- **Tags:** the rules compare Unity tags. Add tags (or run the menus) only with Play mode stopped: tags added during Play mode are not saved to `ProjectSettings/TagManager.asset`, and after Play mode the Track tag was then missing, so tracks overlapped each other. A rule tag that isn't defined matches nothing, and the editor warns once.
- **Fine cells and the 1-texel rule:** two beds less than about 3 texels apart can clash, and two that overlap by less than a texel may not. Tracks one tile apart (4-texel gap) are safe. A new piece whose bed comes closer to tile edges than the samples needs the same check.
- **Only centre-slot pieces have exact footprints.** Footprints are counted from the tile centre; on an edge slot they are turned with the slot but still counted from its tile.
- **Removal by footprint:** right click on any tile a piece covers removes the whole piece. `RemoveObject` itself wants the pivot tile and slot.
- **Performance** (sample world, 400 blocks, ~52,000 objects): rebuilding the occupancy map ~45 ms; one `CanPlace` of a curve ~4 µs (one dictionary lookup per tile and per fine cell).
- Test placements made in Play mode disappear when Play mode stops; edits to the sample world in the editor disappear when the scene reloads (*Save Blocks* off).

---

## 8. Next steps (open questions, not decisions)

Done in rail step 1: connection data (`TrackPiece`), the track graph (`RailNetwork`, rebuilt whenever the occupancy map changes) and automatic trains with stops and lines. The agreed later steps (switches and routing, signals, line management and wagons, stations and saving) are in [RailSystem.md](RailSystem.md) §12. Still open:

- **Snapping:** done (TrackBuilding.md §4). Drag-to-lay was left out by the user's choice.
- **Switches and crossings.** New pieces with three or four ends (the graph already allows any number of ends and routes). A crossing needs an exception to "track blocked by track" (e.g. a Crossing tag, or rules per end).
- **Levels, ramps, bridges, tunnels:** done (TrackBuilding.md). Curved ramps are still open.
- **Electric trains:** the network knows which track is electrified; the trains don't care yet (TrackBuilding.md §11).
- **Signals and blocks.** Divide the graph into blocks between signals; signals could use the edge slots next to the track.
- **Tracks across saves.** With *Save Blocks* off, hand-placed tracks are lost on reload. Decide how player-built track is saved (its own save data?) before building much on top.
