# Track Building: snapping, heights, bridges, tunnels

Status: **implemented** (2026-11-28), all ten steps. Not yet tried by hand by the user. Where the build differs from the spec, and the results of the Unity checks, are in §12.

This is the second pass on laying track (rail laying, "base version"). It is meant to be handed to implementing sessions, one step at a time, in the order of §10. Each step lists its files and a check to do in Unity before moving on.

Read first: [Tracks.md](Tracks.md) (pieces, rotation, footprints, fine cells), [RailSystem.md](RailSystem.md) §3-5 (paths, `TrackPiece`, `RailNetwork`, joints) and [VoxelTerrain.md](VoxelTerrain.md) §2 (corner heights), §6 (editing) and §8 (slots, `CanPlace`, occupancy). All code is in the `TerrainEditor` namespace under `Assets/Scripts`, all in Assembly-CSharp (no asmdefs). The project has no Test Framework: automated checks go into *Tools > Voxel Terrain > Rail Self-Test* (`Editor/Placement/RailSelfTest.cs`).

---

## 0. What this pass adds

1. **Snapping and auto-rotation.** With snapping on, the selected piece jumps to the nearest open track end, turned so it joins. A toggle (toolbar button and key **G**) switches it on and off.
2. **Track has its own height** ("level"), instead of always lying on the face. That is what makes bridges and tunnels possible on a heightmap terrain that has no caves or overhangs.
3. **Bridges and embankments**: track above the ground gets supports drawn under it automatically.
4. **Tunnels**: track deep enough under the ground is a tunnel; portals are drawn where it comes out.
5. **Ramps**: a new piece that climbs one voxel over four tiles, so track can change level.
6. **Cuttings**: track laid where the ground is just a little too high digs the ground down (auto-cut).
7. **Terrain edits respect track**: the brush refuses an edit that would leave track inside the ground or floating with no valid shape.
8. A dedicated **Track tool** (replacing the generic Track-category `VoxelObjectPlacer`) to hold all of this. In free placement the piece is **centred on the mouse**, not hung from its entry edge.
9. The **art**: the ramp piece, the bridge parts, the embankment and the tunnel portal, with their textures and icons (§2.4-2.5, §5, §10 step 5).
10. **Electrification**: an Electric toggle lays electrified track with overhead wires and masts; existing track can be electrified or stripped. The network knows which track is electrified, ready for electric trains later (§2.7).

---

## 1. Design decisions

| Topic | Decision |
|---|---|
| Track height | Every placed track piece stores a **level**: the whole-voxel height its bed sits on (the face height for ordinary ground track). Track **keeps its level** when the terrain changes; it no longer follows the face. |
| What decides bridge / tunnel | Nothing is chosen by the player. Each tile under a piece is classified from the terrain and the level (§2): ground, raised (embankment or bridge), tunnel, or cut. |
| Clearance | **2 voxels** everywhere: a tunnel needs at least 2 voxels of ground above the track level; two tracks over the same cells need levels at least 2 apart (overpass). The voxel diesel with its rails is 18 texels (1.125 voxel) high, so 1 voxel is not enough. |
| Tunnel entrances | A piece is either **all tunnel or not tunnel at all**. So a tunnel always starts at a joint between two pieces, and the portal goes on that tile edge. A piece half in the hill is refused: "Tunnel must start at a piece end". |
| Ground slightly too high | **Auto-cut**: tiles where the ground is above the track but by less than the 2-voxel cover are dug down flat to the track level when the piece is placed (a cutting). The preview shows them. |
| Raised track look | Gap up to 1 voxel: an **embankment** (sloped earth bank) under the bed. More than 1 voxel: a **bridge**: steel girder deck on stone piers every 2 tiles, down to the ground or the lake bed. Max pier height 16 voxels ("Too high for a bridge"). |
| Water | **Crossing water is what bridges are mainly for.** Track crosses water only as a Raised tile, with its level at or above the water level, and a water tile is **always a bridge**, never an embankment, however low the deck. The lowest water bridge has its level equal to the water level, so the deck sits just above the surface. The usual way across a lake is a bridge at shore height. Tunnels can pass under lakes. |
| Changing level | New piece **Track_Ramp**: 4 tiles long, rises 1 voxel (25 % grade). `Track_Straight` is no longer tilted on a sloped face: on a slope it is placed at the slope's top level with an embankment under it. |
| Snapping | Snaps the selected piece to the open end (and the side) nearest the mouse, with the rotation and level that join. R flips between the ways the piece can join that end (a curve turning left or right). Without an open end in reach it falls back to free placement. On by default; remembered between sessions. |
| Free placement position | The middle of the piece follows the mouse: the centre of its tile bounding box (at the current rotation) goes to the point under the mouse, and the pivot tile is the nearest that fits. R turns the piece about that centre, so it turns in place. The prefabs' pivots don't change (the joints, footprints and saved placements depend on them); only the tool offsets them. |
| Free placement level | The hovered face's top. **Z / X** lower / raise it by one voxel (a label shows "Level +2"). Snapped pieces ignore it. |
| Terrain edits under track | The brush refuses an edit if any track piece over that column would no longer pass the placement check: "Track in the way". Digging under ground track is allowed (it becomes an embankment or a bridge); raising ground into track, or digging into a tunnel's cover, is refused. |
| Tunnel pieces and face objects | A tunnel piece doesn't take, clear or block anything on the face above it: trees, rocks and stops on the hill above are left alone. |
| Stops | Need a **ground** track tile under them, as today. Stops on bridges, embankments and in tunnels come later. |
| Tool | A new `TrackTool` (button `rail`, key T, same piece row) replaces the Track-category `VoxelObjectPlacer`. Decorations and stops keep using `VoxelObjectPlacer`. The editor's Scene brush (Objects mode) keeps placing track at face level, without snapping. |
| Electrification | A per-piece flag. An **Electric** toggle (button and key **V**, remembered like Snap) makes new pieces electrified; **Shift + left click** electrifies a placed piece, **Shift + right click** takes its wires down. Electrified track gets overhead wires and masts (§2.7), on the ground, on bridges and ramps, and in tunnels. The network marks electrified segments. Electric trains that need it come later (§11). |
| Saving | Unchanged: track laid in Play mode is not saved. |

---

## 2. The level model

### 2.1 Level and rise

- **Level** `L` (int, voxels): the height of the track bed's base at the piece's pivot. The ballast, sleepers and rails sit on top of it, exactly as they sit on a face today. World height = `L * voxelSize` in the block's space.
- Every `TrackEnd` gets a **rise** (int, voxels, relative to the pivot level). All existing pieces have rise 0 at both ends; `Track_Ramp` has rise 0 at end 0 and 1 at end 1.
- The deck height along a piece is `L + y(s)`, where the path's `y(s)` goes linearly from the start end's rise to the end end's rise. Over one tile the deck spans `Dlo .. Dhi` (equal for flat pieces).

### 2.2 Tile classes

For each footprint tile of a piece, with the tile's lowest corner `m`, highest corner `M` (ground, `GetMinHeight` / `GetHeight`), water level `W` (0 = dry) and the deck span `Dlo .. Dhi` over that tile:

| Class | Condition | What is drawn | Notes |
|---|---|---|---|
| **Ground** | flat piece, `m == M == L`, dry | the track only | the only class a stop counts as track |
| **Raised** | `M <= Dlo`, not Ground, and `W <= Dlo` | on a wet tile always a bridge; on a dry tile an embankment if `Dlo - m <= 1`, else a bridge (deck, and maybe a pier) | covers lakes, valleys, sloped tiles under a straight and ramps over flat ground |
| **Tunnel** | `m >= Dhi + 2` | nothing on this tile (the hill hides the track) | water above (a lake on the hill) doesn't matter |
| **Cut** | otherwise: the ground is above the deck, but by less than the 2-voxel cover | the column is lowered flat to `floor(Dlo)` when the piece is placed, then it is Ground or Raised | the cut is at most 2 voxels deep, since slopes are 1 voxel high |
| **Blocked** | a Cut tile while auto-cut is off (the tool's *Auto Cut* setting, on by default; always off for the terrain edit check in §7) | | "Ground in the way" |

```
side view, track level L (=), ground (#), one tile per column

  Ground        Raised (embankment)   Raised (bridge)    Tunnel           Cut (before → after)
                                                           ######
  ====          ====                  ====               ##====##          ###      →   ====
  ####          /##\                   ||                 ######          ====         ####
  ####          ####                   ||                 ######          ####         ####
                                     ####
```

### 2.3 Piece rules (on top of today's footprint and tag rules)

A piece at level `L` can be placed when:

1. every footprint tile is on the map ("Off the map");
2. no tile is Blocked ("Ground in the way");
3. its tiles are **all Tunnel or none Tunnel** ("Tunnel must start at a piece end");
4. no Raised tile has a gap (`Dlo - m`) over the max pier height, 16 ("Too high for a bridge");
5. it doesn't meet another track: fine cells overlap **and** their level ranges are less than 2 apart, i.e. `a.min < b.max + 2 && b.min < a.max + 2`, where a piece's range is `L + min rise .. L + max rise` ("Track in the way");
6. the centre slot rule ("Slot taken") only compares tracks whose levels are less than 2 apart, and never a tunnel piece with a face object;
7. clears tags (decorations) are applied to non-tunnel tiles only; tunnel tiles neither clear decorations nor are blocked by them, and decorations are not blocked by tunnel track.

The water rule (`LandOnly`) and the slope rule (`AllowSlopes`) of `VoxelPlaceable` are **not** used for track pieces any more: the classes replace them.

### 2.4 Portals

After every network rebuild, each joint where one side is a **tunnel** piece and the other side is a non-tunnel piece (or open) gets a portal, **unless** the tile on the far side is itself Tunnel for that level (an open end deep inside a hill has no portal). The portal stands on the joint's tile edge, facing out of the hill.

**The portal model** (`Track_Portal.prefab`, built in code by the track menu from texel boxes with the masonry texture, like the sample decorations). Pivot on the joint at track level, +Z pointing out of the hill, the wall plane at z = 0. Sizes in texels (16 = 1 tile = 1 voxel), x across the track, y up from the track level:

- Face: 16 wide (x ±8), 32 high (y 0..32, the 2-voxel minimum cover), 3 deep (z 0..3, standing out of the wall).
- Opening: 12 wide (x ±6), straight sides up to y 16, then a semicircular arch of radius 6 stepped in whole texels, crown at y 22. The diesel (10 wide, 18 high with the rails) fits, and so does the contact wire of electrified track at y 20 (§2.7).
- Arch ring: a 1-texel band of darker stone round the opening, 1 texel proud (z 3..4), with a 2 × 3 keystone at the crown.
- Cornice: the top 2 texels (y 30..32) are 18 wide (x ±9) and stand 1 texel further out.
- Darkness: an unlit black quad fills the opening at z = 0.5 (material `VoxelTunnelDark.mat`, URP Unlit, black). The terrain wall is opaque, so whatever passes behind the quad (track, trains) vanishes into the dark. The track's own meshes run on through the opening unchanged.

A portal only has to look right at the 2-voxel minimum: above it the hill's own wall carries on.

### 2.5 Bridges and embankments: what is built and where

Bridges and embankments are **not separate pieces**. Any track piece (straight, long, curve, wide curve or ramp) becomes a bridge where its tiles are Raised, because every part below is **swept along the piece's own centreline** (the same `ITrackPath` the ballast is swept along) or placed at points on it and turned to its direction. Curves and ramps get curved and sloping decks; concentric double-track curves get two decks that touch.

The parts belong to a piece and are rebuilt when its tiles' ground or water changes. Along the path, every sweep step (4 per tile on straights and ramps, 32 on the curve and 44 on the wide curve, as for the ballast) is classed by the tile under it:

- **bridge**: a wet tile, or a dry tile with a gap (deck level minus the ground's lowest corner under that point) of more than 1 voxel;
- **embankment**: a dry tile with a gap of more than 1 texel and at most 1 voxel;
- **nothing**: a gap of 1 texel or less (Ground), or a Tunnel tile.

*Revised after the user's first art notes (2026-11-28): the deck is slimmer, and the piers are as wide as it.*

Cross-sections in texels, x across from the centreline, y up from the track level (the bed's base is y = 0; ballast, sleepers and rails sit on top as on the ground, from the piece's own meshes):

| Part | Where | Size | Texture |
|---|---|---|---|
| Deck plate | bridge steps | x ±7.5, y -2..0 | `VoxelProp_Steel` |
| Parapets | bridge steps, both sides | x ±6.75..±7.5, y 0..1.5 | `VoxelProp_Steel` |
| Main girders | bridge steps | two, at x ±3.5..±5.5, y -4..-2 | `VoxelProp_Steel` |
| Pier | see below | cap x ±7.5, 8 along, y -5.5..-4; shaft x ±5.5, 6 along, from y -5.5 down to 1 texel into the ground (or the lake bed); footing x ±6.5, 8 along, the bottom 2 texels | `VoxelProp_Masonry` |
| Abutment | where a bridge stretch meets a non-bridge stretch | x ±7.5, 4 along (on the bridge side), from y 0 down to 1 texel into the ground | `VoxelProp_Masonry` |
| Embankment | embankment steps | top x ±6 at y 0, sides falling 2 texels down per texel out (so 28 wide at 1 voxel deep), down to 1 texel into the ground under that step; ends closed | `VoxelProp_Earth` |

**Where the piers stand.** One pier on every bridge tile whose column has an even `x + z` in world coordinates (a checkerboard), at the point of the path nearest that tile's centre, if the path passes within 0.35 tile of it. On a straight run that is every second tile, whatever pieces it is made of, so short and long pieces get the same spacing, and curves get roughly the same. No pier on a tile covered by another track at a lower level (the deck spans over it), and none where the gap is under 1 voxel.

All parts are runtime meshes (one mesh per piece with a submesh per material, `HideFlags.DontSave`), with UVs in texels like the other placeables, so the pixels line up with the terrain's. They are shadow casters and receivers like the track.

### 2.6 How the player builds them

**A bridge over water.** Lay track to the shore, then keep going with snapping on: the next pieces snap at the shore's level and run out over the water. Every wet tile shows blue in the preview and becomes a bridge, with stone piers standing in the lake down to its bed. On the far shore, the track meets ground at the same level and is ordinary track again. If the far shore is higher or lower, put ramps on the bridge or on the land before it. Lake levels come from the lowest point of their rim, so most shores are at or a little above the water. A bridge at shore height clears the water, and one at the water's own level sits right on the surface.

**A bridge over a valley** works the same way: snap out from the high side and keep the level. Tiles with a gap of more than 1 voxel get piers, and small dips get an embankment.

**A tunnel through a mountain.** Lay track up to the foot of the mountain at ground level, then keep snapping straight ahead into it:

1. Where the slope starts, the ground is above the track by less than 2 voxels. Those tiles show orange and are dug flat when placed, so a short cutting leads up to the mountain.
2. Once a tile has 2 or more voxels of ground above the track, it shows purple: that piece is a tunnel. The mountain's slope (1 voxel per tile) usually gets there 2 tiles in, and a cliff gets there at once. Since a piece must be all tunnel or not tunnel at all, use 1-tile straights at the entrance. A long piece that would stick half out shows red: "Tunnel must start at a piece end".
3. Inside, you aim through the mountain. The mouse ray is measured against a flat plane at the track's level, not against the ground, so the preview follows the mouse as if the mountain were see-through. While the Track tool is on, the tunnel's centreline, the preview and the open end are drawn on top of the terrain. Curves and ramps work inside as well.
4. Where the ground above drops below 2 voxels again, the next tiles are cut or ordinary ground, and a portal appears on that edge. A portal also appears at the first entrance.

Without snapping, a tunnel can also be started from the mountain's top: the free level starts at the hovered face, and **Z** lowers it until the preview turns purple.

### 2.7 Electrification: overhead wires

A placed piece is either electrified or not (a flag on its placement, §8). Electrified pieces get overhead line equipment, built by `TrackStructures` along the piece's own path like the bridge parts (§2.5), so it works on every piece and on ramps, curves, bridges and in tunnels. Sizes in texels, x across the track (+x = right of the path's direction), y up from the track level:

| Part | Where | Size | Look |
|---|---|---|---|
| Contact wire | the whole piece | 0.4 square at x 0, centred at y 20.2, swept along the path (it follows ramps) | `Wire.mat`, dark grey #34373b |
| Messenger wire | the whole piece, outside tunnels | 0.4 square. A parabola from mast to mast: y 24.1 on the cantilevers, sagging up to 3 texels (0.75 × span², span in tiles). Spans run on across joints. Where the overhead line ends (open end, plain track, tunnel) it comes down to the contact wire | `Wire.mat` |
| Droppers | at the quarter points of each span, outside tunnels | 0.25 square, from the contact wire up to the messenger (none where they are less than 0.6 apart) | `Wire.mat` |
| Mast | outside tunnels: every 4th tile on straights and ramps (world `x + z` divisible by 4), every checkerboard tile (even `x + z`) on curves, plus one near an end of the overhead line when none is within 2 tiles | 1.2 square, at x 7.9 (just off the ballast), from y 25 down to 1 texel into the ground under it (on a bridge: to the deck\'s underside) | `VoxelProp_Mast`, light galvanised grey |
| Cantilever | at each mast | a 0.7 top arm at y 23.5 across to x -1 under the messenger, a 0.5 diagonal stay down to the mast at y 21.2, and a 0.35 registration arm to the contact wire | `VoxelProp_Mast` |

- **Which side the masts stand on:** the right side of a straight or ramp, the outside of a curve (the left side of `CurveRight`, so they don't stand inside the turn). On double track one tile apart, a mast at x +7..+9 lands in the 4-texel gap between the two beds.
- **In tunnels** only the contact wire runs, hung from the roof (it fits under the portal's arch, §2.4).
- **Clearance:** the masts top out at y 25 and the wires at 24.3. A bridge 2 levels up has its girders down to y 32 - 4 = 28, so an electrified track fits under an overpass.
- At a joint between an electrified and a plain piece, the wire simply ends at the joint.
- **Preview:** with Electric on, the overlay draws the contact wire's line (yellow) along the preview piece. While Shift is held, the piece under the mouse (picked as in §6.2) is outlined yellow, and the label reads "Electrify" or "Remove wires".

---

## 3. Joints with height

- A joint is identified by its tile edge **and its level**: the key becomes `Vector3Int(2x, 2z, level)` (`RailNetwork.JointKey`). The level of an end is the piece's level plus the end's rise.
- `Joint` gets `Level` and its `Position` uses it.
- Two ends on the same edge at different levels no longer join (this removes the "cliff" limit in RailSystem.md §2).
- `JointAxis` still comes from the x/y parity of the key.

---

## 4. Snapping and auto-rotation

### 4.1 Open ends

`RailNetwork.OpenEnds` lists every joint with an open side: `OpenEnd { Joint joint; SegmentEnd end; Vector2 point (grid units); int level; Vector2Int dir; Vector3 worldPosition; }`. `dir` points **away from the existing piece**, into free space: if the existing end is on the joint's `Plus` side, `dir = -Axis`, else `+Axis`. It is rebuilt with the network.

### 4.2 Candidates

For an open end `O` and the selected piece, every end `k` of the piece gives one candidate:

- rotation `r`: the one quarter turn for which `Rotate(ends[k].outward, r) == -O.dir`;
- pivot tile centre (grid units) `= O.point - Rotate(ends[k].point, r)`; pivot column = that minus (0.5, 0.5), a whole number for every sample piece;
- level `= O.level - ends[k].rise`.

Candidates that cover the same tiles with the same joints (a straight joined by its end 0 or end 1) are the same: keep one.

### 4.3 Picking one

Each frame while snapping is on:

1. For each open end within **8 tiles** (XZ) of the mouse, intersect the mouse ray with the horizontal plane at that end's level (so building a bridge over a valley or a tunnel into a hill aims at the track's height, not the ground). Skip it if the ray doesn't reach the plane.
2. For each candidate of that end, measure the XZ distance from the plane point to the candidate's centreline (sampled every 1/8 tile).
3. Take the nearest candidate within **1.5 tiles**. A candidate whose other end also lands on an open end (same level, facing) gets 0.5 tile taken off its distance, so closing a loop is easy.
4. **R** while snapped steps to the next candidate of the same open end (a curve's other direction). That choice holds until the snap moves to another open end.
5. No candidate in reach: free placement (§1).

The preview is green or red from the same placement check as clicking. A snapped preview shows a ring at the joined joint (and at the second joint, when it closes a loop).

### 4.4 Markers and toggle

- While the Track tool is on, every open end within 24 tiles of the mouse has a small arrow on the track bed pointing out of the track. The snapped end's arrow is bright. Markers are drawn **on top** (also inside hills) with the overlay material (§6.3).
- Toggle: a **Snap** button in the rail row after a divider (id `rail_snap`, `Icon_Snap.png`, "Snap to track ends (G)"), and key **G**. Stored in `PlayerPrefs` (`TrackTool.Snap`), on by default.

---

## 5. Ramps

`Track_Ramp`: a straight 4 tiles long (footprint and fine footprint like `Track_Long`) whose path rises 1 voxel from end 0 to end 1. New path kind `TrackPathKind.Ramp` (added at the end: kinds are saved as numbers), class `RampPath(length, rise)`: `position = (0, rise * s / length, -0.5 + s)`, forward normalised along the slope. The rise comes from the ends (`ends[to].rise - ends[from].rise`), so `TrackRoute.size` stays the length. Turning a ramp round (R) or snapping its end 1 to an open end makes it go down. Over flat ground the low tiles are Ground and the rest Raised (embankment); into a hill the high ground is cut.

**The ramp model.** The same cross-section as the straights (12-texel ballast, 4 sleepers per tile, two rails), swept along `RampPath` by the existing `VoxelSampleTracks` code: the sleepers lie across the slope (tilted with it), the ballast's underside follows the slope, and both ends are closed with a vertical ballast face. Nothing is modelled under it: the embankment or bridge under a ramp comes from §2.5. Icon `Icon_Track_Ramp.png`.

Trains: vehicles already sit between their bogies, so they pitch on a ramp. Check that the model's up vector stays sensible (`ModelPose`), and that `TryGetNearest` (XZ only) still finds the right track where a ramp runs over another track (it should prefer the nearest in 3D when two segments overlap in XZ).

---

## 6. The Track tool

### 6.1 Behaviour

`Rails/TrackTool.cs`, on the World, replaces the Track-category `VoxelObjectPlacer` (button `rail`, key T, tooltip "Railroad (T)", the same piece row with 1-5).

| Input | Does |
|---|---|
| Hover | Snapped or free preview: the see-through piece, tinted green / red, the reason under the mouse when red (same text as today), the tile classes as coloured tile outlines (§6.3). In free placement the piece is centred on the mouse point on the plane at the free level (§1, `VoxelPlaceable` footprint bounding box: Straight (0, 0), Long and Ramp (0, 1.5), Curve (1, 1), Wide curve (1.5, 1.5) at rotation 0, turned with the piece). |
| Left click | Places the piece: cuts the Cut tiles, clears decorations, places it at its level. |
| Right click | Removes the track piece nearest the mouse ray (§6.2), tunnels included. |
| R | Free: turns the piece. Snapped: next candidate of that end. |
| Z / X | Free: lower / raise the level by one voxel. |
| G | Snapping on / off. |
| 1-5 | Pick a piece. |
| V | Electric on / off: whether new pieces are laid electrified. |
| Shift + left / right click | Electrify the placed piece under the mouse / take its wires down. |

`Placed` and `Removed` events like the placer's. Only one tool at a time, as today.

### 6.2 Picking track under the mouse

Collect the segments listed under the columns the mouse ray passes over in XZ (from the camera to 64 tiles past the terrain hit, so tracks inside hills are reached), measure the closest distance between the ray and each segment's centreline (sampled every 1/8 tile), and take the first one along the ray within 0.5 tile. While hovering a tunnel piece, its centreline is drawn on top in purple.

### 6.3 Overlay

A small helper (`Rails/TrackOverlay.cs`) draws lines and flat quads **on top of everything** with an unlit vertex-colour shader using `ZTest Always` (`Assets/Shaders/TrackOverlay.shader`), through `Graphics.RenderMesh` like the placer's slot markers. Colours: Ground white, Raised blue, Tunnel purple, Cut orange, Blocked red. Used for the tile outlines of the preview, the open-end arrows, the snap ring, the hovered tunnel, and, while the tool is on, a faint purple centreline for every tunnel piece within 24 tiles of the mouse, so tunnels can be seen and extended through a mountain.

---

## 7. Terrain edits

- `VoxelTerrain` gets a static hook, `Func<VoxelTerrain, int, int, int[], string> GroundEditCheck` (block, column, the 4 new corner heights; returns a reason or null). `TryAddVoxel`, `TryRemoveVoxel` and water edits compute the new corners first and ask the hook before changing anything; a refused edit changes nothing and returns false.
- `RailNetwork` sets the hook: for every track piece covering that column, it runs the piece rules (§2.3, without auto-cut) with the new ground. If any fails, the reason is "Track in the way".
- Both brushes show the reason: the in-game brush outlines in red with the text, the Scene view brush shows it in its label.
- Adding water on a column under ground track is refused the same way (the track is not Raised there).
- After an allowed edit, the supports of the pieces over that column are rebuilt (`VoxelTerrain.Rebuilt` event, §10 step 6).

---

## 8. Data changes

| Where | Change |
|---|---|
| `VoxelTerrain.PlacedObject` | `int trackFlags` (bit 0 = electrified; room for later track options), set by a new `SetTrackFlags(instance, flags)`, which records the change and bumps the occupancy `Version` so the network and the structures pick it up. Also `int level; bool hasLevel;`. A track piece always has a level. Old saved track (no level) gets `level = GetHeight(x, z)` and `hasLevel = true` on load (upgrade in `PrunePlacedObjects` or the network's rebuild). |
| `VoxelTerrain.GetSlotPose` | For an object with a level: position `(x + 0.5, level, z + 0.5)` in grid units, yaw only (no tilt). `UpdatePlacedObject` uses that, so leveled track doesn't follow terrain edits. |
| `VoxelTerrain` | `PlaceTrack(prefab, x, z, rotation, level)`, `CanPlaceTrack(prefab, x, z, rotation, level, out reason)`, `RemoveObject(GameObject instance)`, `CutColumnTo(x, z, level)` (lowers every corner above `level` to it, removes water, `RebuildAround`), `event Action<VoxelTerrain> Rebuilt`. |
| `VoxelOccupancy` | Entries already point at the `PlacedObject`, so the level and the tunnel flag are reachable. Add a cached per-piece `TrackClass` summary (tunnel or not, level range), refreshed on `Add` and by the network. |
| `TrackEnd` | `int rise`. |
| `TrackPathKind` | `Ramp` (at the end). |
| `RailNetwork` | Joint key with level, `Joint.Level`, `OpenEnds`, `IsTunnel(Segment)`, `Segment.Electrified`, the terrain edit hook. Gizmos draw electrified segments yellow instead of cyan. |
| `VoxelPlaceable` | Nothing new. Track prefabs' `AllowSlopes` and `Water` become unused. |

---

## 9. Files

New:

| File | What |
|---|---|
| `Scripts/Rails/TrackTool.cs` | The Track tool (§6). |
| `Scripts/Rails/TrackPlacement.cs` | Static: tile classes and piece rules (§2.2-2.3), `Evaluate(world, prefab, column, rotation, level, results)` returning a verdict, the reason and per-tile classes. Used by the tool, `CanPlaceTrack`, the terrain edit hook and the self-test. |
| `Scripts/Rails/TrackSnap.cs` | Static: candidates and picking (§4.2-4.3). Pure maths over `TrackPiece` data and open ends, so it can be self-tested. |
| `Scripts/Rails/TrackStructures.cs` | On the World: builds supports and portals (§2.4-2.5) as unsaved children of the piece instances. |
| `Scripts/Rails/TrackOverlay.cs`, `Shaders/TrackOverlay.shader` | On-top lines and quads (§6.3). |
| `Scripts/UI/RTSTools.cs` | Small registry so tools switch each other off without knowing each other: `Register`, `Activate(tool)`, `AnyActive`, `DeactivateAll`. The brush, the placers, `TrainTool`, `TrackTool` and `RailScreens` use it instead of their own lists. |
| `Prefabs/Placeables/Track/Track_Ramp.prefab` (+ meshes) | Built by the track menu. |
| `Scripts/Rails/TrackMeshBuilder.cs` | The mesh helpers now in the editor-only `VoxelSampleTracks` (`MeshData`, `Quad`, `Box`, `Sweep`), moved to runtime code so `TrackStructures` can build bridges in Play mode. `VoxelSampleTracks` uses it from here. |
| `Prefabs/Placeables/Track/Structures/` | `Track_Portal.prefab` and its mesh; materials `Steel.mat`, `Masonry.mat`, `Earth.mat` (matte URP/Lit, white base colour, like the track materials), `Wire.mat` (matte URP/Lit, plain dark copper #3a2a22, no texture) and `VoxelTunnelDark.mat` (URP Unlit, black). |
| `Textures/Placeables/VoxelProp_Steel.png`, `VoxelProp_Masonry.png`, `VoxelProp_Earth.png` | 16 × 16 tileable pixel textures (below). |
| `Textures/Icons/Icon_Track_Ramp.png`, `Icon_Snap.png`, `Icon_Electric.png` | 24 × 24 icons in the toolbar style (below). |

**Textures and icons** are made like the track ones: add functions to `railroad-tracks/gen.py` in the project files (Python with numpy and Pillow; it already has the palette, blur, quantize and icon outline helpers), run it, copy the PNGs into `Assets/Textures/Placeables` and `Assets/Textures/Icons`, and regenerate its `preview_sheet.png`. `PixelTextureImporter` imports them point-filtered (names start with `Voxel` / `Icon_`). Each uses a 7-8 step colour ramp like the others:

- `VoxelProp_Steel`: blue-grey plate steel (dark #2f3a45 to light #8a9aa8) with a horizontal plate seam every 8 rows and a row of rivets along each seam every 4 texels (a light pixel with a dark one below it).
- `VoxelProp_Masonry`: cut stone blocks 8 × 4 texels in running bond (each row offset by 4), 1-texel darker mortar, a slightly different shade per block, in the `VoxelProp_Stone` palette.
- `VoxelProp_Earth`: packed brown earth like the atlas dirt, with a few lighter pebbles, tileable both ways.
- `Icon_Track_Ramp`: a short track seen from the side, rising from bottom left to top right over an earth wedge.
- `Icon_Snap`: a red horseshoe magnet with steel tips next to a track end.
- `Icon_Electric`: a yellow lightning bolt beside a small mast with its arm.

Changed: `Terrain/VoxelTerrain.Slots.cs`, `Terrain/VoxelTerrain.Occupancy.cs`, `Terrain/VoxelTerrain.cs` (edit hook, `CutColumnTo`, `Rebuilt`), `Terrain/VoxelOccupancy.cs`, `Terrain/VoxelTerrainBrush.cs`, `Editor/Terrain/VoxelSceneBrush.cs`, `Placement/VoxelObjectPlacer.cs` (tool registry; it no longer handles track), `Rails/TrackPiece.cs`, `Rails/TrackPath.cs`, `Rails/RailNetwork.cs`, `Rails/TrainController.cs` (ramp pose check), `Rails/TrainTool.cs`, `Rails/UI/RailScreens.cs`, `Editor/Placement/VoxelSampleTracks.cs` (ramp, structures, textures, icons, Track tool set-up), `Editor/Placement/RailSelfTest.cs`, and the docs.

---

## 10. Steps

Run the self-test after every step: all old checks must still pass. Use *Create Sample Track Pieces* with Play mode stopped after any step that changes the menu. The sample world (`World.prefab`) rebuilds from its seed, so it has hills, valleys and lakes to test on.

### Step 1. Levels on placed track, joints with height

- `PlacedObject.level` / `hasLevel`, the leveled pose in `GetSlotPose` / `UpdatePlacedObject`, the upgrade of old track, `PlaceTrack` and `CanPlaceTrack` (for now: today's rules plus the level, the slope and water rules skipped for track), `RemoveObject(GameObject)`.
- `TrackEnd.rise` (0 for all sample pieces; the menu writes it).
- `RailNetwork`: joint key `Vector3Int(2x, 2z, level + rise)`, `Joint.Level`, `Position` at that height.
- `VoxelObjectPlacer` and the Scene brush's Objects mode place Track-category pieces through `PlaceTrack` at `level = GetHeight(x, z)`.
- Files: `VoxelTerrain.Slots.cs`, `VoxelTerrain.Occupancy.cs`, `TrackPiece.cs`, `RailNetwork.cs`, `VoxelObjectPlacer.cs`, `VoxelSceneBrush.cs`, `VoxelSampleTracks.cs`, `RailSelfTest.cs`.
- Self-test: new check "joints need the same level": two straights end to end on columns of heights 3 and 4 leave both joints open; at equal heights they join.
- **Unity check:** in Play mode lay an oval on flat ground: green gizmos, a train runs round as before. Lay a straight on a sloped face: it sits flat at the slope's top (floating a little, no supports yet). Build two straights meeting at a 1-voxel cliff: the joint is red (not joined). Raise the ground next to a track with the brush: the track stays where it is.

### Step 2. The Track tool, free placement with levels

- `RTSTools` registry; brush, placers, `TrainTool` and `RailScreens` moved onto it (same behaviour: one tool at a time, a tool closes the windows).
- `TrackTool` with the piece row, free placement (centred on the mouse, R turning it in place, Z / X level, "Level +n" label), the see-through preview, left click place, right click remove by ray (§6.2), `TrackOverlay` with the tile outlines (just Ground / not ground for now).
- `VoxelSampleTracks`: sets up a `TrackTool` on every World (in `World.prefab`) with the pieces, and removes the Track-category `VoxelObjectPlacer` it used to add. *Reset Toolbar Buttons* unchanged (the `rail` id stays).
- Files: `UI/RTSTools.cs`, `Rails/TrackTool.cs`, `Rails/TrackOverlay.cs`, `Shaders/TrackOverlay.shader`, `VoxelTerrainBrush.cs`, `VoxelObjectPlacer.cs`, `TrainTool.cs`, `RailScreens.cs`, `VoxelSampleTracks.cs`.
- **Unity check:** with T, a long straight and a curve hang centred under the mouse, not from their entry edge, and R turns them in place. T, U, Y, P, B each switch on only their tool, and windows close when a tool comes on (as in RailSystem.md §11). With T: pieces 1-4 place and remove as before; X twice then click places a piece 2 voxels above the ground (floating); right click on it removes it. Laying track still removes trees and refuses track over track.

### Step 3. Snapping and auto-rotation

- `RailNetwork.OpenEnds`; `TrackSnap` (§4.2-4.3); in `TrackTool`: snapped preview, R cycling, the loop bonus, open-end arrows, the snap ring, the G key and the Snap button (its `Icon_Snap.png` comes in step 5; until then it borrows `Icon_Rail.png`), `PlayerPrefs`.
- Files: `RailNetwork.cs`, `TrackSnap.cs`, `TrackTool.cs`, `TrackOverlay.cs`, `VoxelSampleTracks.cs` (the Snap button), `RailSelfTest.cs`.
- Self-test: for every sample piece, each of its ends, and each of the 4 directions of an open end at levels 0 and 3, the candidate placed in a scratch world closes that joint (it has both sides). A curve has 2 distinct candidates per open end, a straight 1.
- **Unity check:** with snapping on, place one straight, then move the mouse ahead of it: the next straight, long or curve appears joined; moving to the left or right side of the end picks a left or right curve; R flips it. Lay a whole oval by clicking only (no R): the last curve closes the loop and the joints are all green. G (or the button) turns snapping off and free placement is back; the setting survives leaving and re-entering Play mode.

### Step 4. Tile classes, piece rules, auto-cut

- `TrackPlacement.Evaluate` with §2.2 and §2.3; `CanPlaceTrack` / `PlaceTrack` use it; `CutColumnTo`; level-aware track-vs-track and slot rules; tunnel pieces ignored by face objects (slot taken, `FindObjectToRemove`, clears, blocked-by, `CheckRequires` counts Ground tiles only).
- Overlay colours for all classes; the reason text from the verdict.
- Files: `TrackPlacement.cs`, `VoxelTerrain.Slots.cs`, `VoxelTerrain.Occupancy.cs`, `VoxelTerrain.cs`, `VoxelOccupancy.cs`, `TrackTool.cs`, `RailSelfTest.cs`.
- Self-test: a scratch terrain with a flat area, a 4-voxel hill, a valley and a lake; checks that a straight is Ground on the flat, Raised over the valley and over the lake (at the water level too, but not one below it), Tunnel deep in the hill, Cut on a 1-voxel hump and Blocked there with auto-cut off; that a long piece half in the hill is refused with "Tunnel must start at a piece end"; that a track 2 levels above another may cross it and 1 level above may not; that a tree can be planted above a tunnel piece.
- **Unity check:** lay track snapped from a lake shore across the lake at shore height, and once more at the water's own level: every wet tile is blue, and one level below the water is refused. Lay track snapped from a hilltop out over a valley: blue tiles, floating track (no supports yet). Lay track into a hill: the first tile with a thin cover shows orange and is dug flat when placed; deeper tiles show purple; the train drives through and is hidden by the hill. A stop can't go on a blue tile ("Needs track").

### Step 5. Art: textures, icons, mesh builder, portal

- The three textures and three icons (§9), made with `gen.py` and copied into `Assets`.
- `TrackMeshBuilder` moved out of `VoxelSampleTracks` (no change to the piece meshes).
- The five structure materials and `Track_Portal.prefab` (§2.4), built by *Create Sample Track Pieces*.
- `Icon_Snap` on the Snap button (step 3 used a placeholder if this wasn't there yet).
- Files: project files `railroad-tracks/gen.py`, `Textures/Placeables/`, `Textures/Icons/`, `Rails/TrackMeshBuilder.cs`, `Editor/Placement/VoxelSampleTracks.cs`, `Prefabs/Placeables/Track/Structures/`.
- **Unity check:** re-running the menu leaves the four existing pieces' meshes unchanged (same vertex counts and bounds as before). The new textures show crisp square pixels at the terrain's density on a test cube. Drop `Track_Portal.prefab` against a 2-voxel wall by hand: the opening is black, the frame lines up with the wall, and the diesel placed on track through it fits inside the arch.

### Step 6. Bridges, embankments and portals

- `VoxelTerrain.Rebuilt`; `TrackStructures`: deck, parapets, girders, piers, abutments and embankments (§2.5) and portals (§2.4), rebuilt for the pieces of a block when it is rebuilt and for all pieces when the network changes. Meshes are runtime-only (`HideFlags.DontSave`), built with 1/16-tile pixel UVs like the other placeables; materials matte URP/Lit with the new textures.
- Portals are instances of `Track_Portal.prefab` (step 5), placed and removed with the network.
- Files: `TrackStructures.cs`, `TrackMeshBuilder.cs`, `VoxelTerrain.cs`, `RailNetwork.cs` (`IsTunnel`), `VoxelSampleTracks.cs` (gives the World its `TrackStructures` with the materials and the portal).
- **Unity check:** a bridge 5 voxels over a valley shows a girder deck and stone piers every 2 tiles down to the valley floor; a bridge across a lake at shore height has piers standing in the water down to the lake bed, and one at the water's own level has its deck just above the surface and no embankment; a straight on a sloped tile and a short drop show an earth bank. A tunnel through a hill has a portal at both ends; a train enters one, disappears and comes out of the other. A bridge made of a long straight, a curve and a wide curve over a lake has one continuous curved deck with parapets, and piers every second tile; a run of 1-tile straights gets the same pier spacing as one long piece; a double-track curve over water shows two decks that touch. A bridge over another track (2 levels up) has no pier on the lower track. Frame time with 200 tiles of bridge is about the same as without (check the Profiler: supports are not rebuilt every frame).

### Step 7. Ramps

- `TrackPathKind.Ramp`, `RampPath`, rise from the ends; `Track_Ramp` prefab and its meshes (§5: the sweep follows the path's y), footprints, with `Icon_Track_Ramp.png` from step 5; in the piece row as the 5th piece. The bridge parts follow the ramp's slope.
- Train pose on the slope; `TryGetNearest` preferring the 3D-nearest segment where two overlap in XZ.
- Files: `TrackPath.cs`, `TrackPiece.cs`, `VoxelSampleTracks.cs`, `TrainController.cs`, `RailNetwork.cs`, `RailSelfTest.cs`.
- Self-test: ramp joints at levels L and L+1; a train advanced over a ramp changes height by exactly 1 voxel.
- **Unity check:** from flat ground build ramp, ramp, ramp (3 voxels up), then straights out over lower ground: an embankment under the first ramps, a bridge after. A train climbs and descends with its body tilted along the ramp and the bogies on the rails. Snapped, a ramp can go down as well as up (R).

### Step 8. Electrification

- `PlacedObject.trackFlags` and `SetTrackFlags`; `Segment.Electrified` and the yellow gizmo; in `TrackTool` the Electric toggle (id `rail_electric`, `Icon_Electric.png`, "Electrified track (V)", after Snap in the row, `PlayerPrefs` `TrackTool.Electric`, off by default), key V, Shift + click to electrify or strip a placed piece, the yellow wire line in the preview and the Shift hover outline; in `TrackStructures` the overhead wires, masts and cantilevers (§2.7).
- Files: `VoxelTerrain.Slots.cs`, `RailNetwork.cs`, `TrackTool.cs`, `TrackOverlay.cs`, `TrackStructures.cs`, `VoxelSampleTracks.cs` (the button), `RailSelfTest.cs`.
- Self-test: an electrified piece keeps its flag through a network rebuild and its segment reports `Electrified`; stripping it clears both; a placement without the flag isn't electrified.
- **Unity check:** with V on, lay an oval: wires and masts appear on every piece, masts every second tile on the right of the straights and the outside of the curves, and the diesel runs round under the wire without touching it. Shift + right click one piece: its wires go and the neighbours' wires end at the joints. Shift + left click it again: they come back. Electrified track over a bridge has its masts on the parapet; through a tunnel only the contact wire shows at the portals; under an overpass 2 levels up nothing clips.

### Step 9. Terrain edits respect track

- `VoxelTerrain.GroundEditCheck` hook used by `TryAddVoxel`, `TryRemoveVoxel` and water edits; set by `RailNetwork`; both brushes show the reason.
- Files: `VoxelTerrain.cs`, `VoxelTerrain.Water.cs`, `VoxelTerrainBrush.cs`, `VoxelSceneBrush.cs`, `RailNetwork.cs`.
- **Unity check:** with the brush, raising a tile under ground track or under a bridge deck up into it is refused (red, "Track in the way"); digging under ground track works and an embankment, then a bridge, appears; lowering the hill over a tunnel to 1 voxel of cover is refused; ground away from track edits as before.

### Step 10. Docs

- Update [Tracks.md](Tracks.md) (levels, classes, ramp, tool, electrification), [RailSystem.md](RailSystem.md) (joints with level, the cliff limit gone, open ends, §12 later steps), [VoxelTerrain.md](VoxelTerrain.md) (§6 the edit hook, §8 leveled objects, the Track tool replacing the Track placer, §9 the tool registry) and this document's status, with the results of the Unity checks.

---

## 11. Known limits and later

- Tunnels and bridges are only as wide as a single track; double track gets two portals and two decks side by side (they should look fine, but haven't been designed as one wide structure).
- No curved ramps, no level crossings or switches (switches come with routing).
- Stops only on Ground tiles.
- A tunnel's track and trains are hidden by the terrain, not switched off: a camera inside a hill would see them (the RTS camera stays above the terrain).
- Auto-cut and the support rules use whole tiles: a curve that only grazes a tile still cuts it or gets a support there.
- Undo in Play mode, costs, and saving player-built track are not part of this pass.
- Drag-to-lay a run of pieces: left out by the user's choice (2026-11-28).
- **Electric trains** (built 2026-11-29, [RailSystem.md](RailSystem.md) §6.8): `RollingStock` gets a `Traction` (Diesel, Electric; saved as numbers). An electric engine treats non-electrified segments like an open end: planning won't route it onto them, and the Engines tool won't place it on plain track ("Needs electric track"). If the wires are taken down under it, it coasts to a stop, shows the red **!** and waits, like a derailed train re-attaching. A pantograph on the engine's roof would reach the contact wire at y 20.

---

## 12. As built

### 12.1 Where the build differs from the spec

| Topic | What was built, and why |
|---|---|
| Art (§2.5, §2.7) | After the user's first art notes the deck went from 10 texels deep to 5.5 with piers as wide as it (double-track decks now have a 1-texel slit between them), and the overhead line got thin wires, a hanging messenger and light slim masts. The tables above show the new sizes. Everything is still one static mesh per piece: no physics, rebuilt only when the track or ground changes. |
| Pole spacing (§2.7) | At the user's request, straights and ramps have poles every 4 tiles instead of every 2. Curves keep the closer spacing, so the wire follows the turn. |
| Pier reach (§2.5) | A pier stands where the path passes within **0.5** tile of a checkerboard tile's centre, not 0.35. With 0.35 a small curve had two piers or none, depending on which tile it started on. Straights are unchanged. |
| Picking track (§6.2) | Among the segments within 0.5 tile of the ray, those up to 1 tile further along it than the first compete, and the centreline nearest the ray wins. Taking the first outright picked the neighbouring piece (its end is within 0.5 tile) when pointing at a 1-tile straight. A track well behind another still loses. |
| Engines tool on bridges | It picks the track under the mouse ray first (§6.2) and falls back to the clicked ground. With only the ground point, a train couldn't be put on a high bridge or in a tunnel. |
| Re-attaching trains | A derailed train only re-attaches to track within 0.6 voxel of its old height, so it doesn't jump to the track under an overpass. |
| Tunnel flag (§8) | Not cached in `VoxelOccupancy`: `TrackPlacement.IsTunnel` works it out from the ground when asked, so it is never stale. |
| `GroundEditCheck` (§7) | The hook also gets the column's new water level (`Func<VoxelTerrain, int, int, int[], int, string>`), or water edits couldn't be checked. The reason of the last refused edit is `VoxelTerrain.LastEditRefusal`. A track that already breaks the rules (changed by a script) doesn't lock its columns. |
| Brush messages | Both brushes show the reason after a refused click (the in-game one for 2 s, with a red outline), not already on hover. |
| Cuttings and other tracks | A cutting that would break another track on the same column (e.g. take away a tunnel's cover) is refused with "Track in the way". |
| Water reason | A tile under water that isn't a tunnel is refused with "Below the water". |
| Free placement over water | The hovered face's top is the water level there, so a bridge can be started on a lake. |
| `TrackPlacement.Evaluate` (§9) | It takes the pivot block and tile instead of the world, so standalone terrains work too. |
| Portal | The arch ring and keystone use `MasonryDark.mat` (the masonry texture, darkened): a sixth structure material. |
| Structures outside Play mode | `TrackStructures` only runs in Play mode (and when called by the self-test). Track laid with the Scene view brush shows its bridges and portals in Play mode. |
| Art generators | Moved into the repository, `Tools/ArtGen/` (ContentPipeline.md P3). The track script reproduced the existing PNGs pixel for pixel before the new ones were added. |

### 12.2 Checks (2026-11-28, sample world)

After widening the pole spacing the self-test has 23 checks, all passing; the wire still meets at every wired joint checked.

The user then tested everything in Play mode and found no functional issues. After the art revision: self-test 22 / 22; the messenger wire has the same height on both sides of every wired joint checked (10, 7 and 13 joints: ramps, ovals, curved bridges); 200 tiles of electrified bridge give a median frame of 10.3 ms against 8.9 ms empty and 10.2 ms unwired.

![Curved bridges over a dug lake](screenshots/track_bridges.png)

![Three ramps: embankment, then bridge](screenshots/track_ramp.png)

![Electrified oval, bridge and overpass](screenshots/track_electrified.png)

![The portal against a 2-voxel wall (placed by hand)](screenshots/track_portal.png)

*Rail Self-Test*: 22 passed, 0 failed. Play-mode checks were run by script through the tools' own entry points; the keys, clicks and Shift clicks were also run once with simulated Input System events. Nobody has played it by hand yet.

| Step | Result |
|---|---|
| 1 | An oval joins everywhere and a train runs 30 s without a jump. A straight on a slope sits flat at the slope's top. Lowering the ground under a piece doesn't move it. |
| 2 | Long, curve and wide curve stay within half a tile of the mouse in all rotations. Pieces place and remove; one 2 voxels up is removed by clicking it. Trees make way. T, U, Y, P, B switch on only their tool; opening a window switches tools off. |
| 3 | Straight, long and curve snap ahead of an end; left and right of it pick the curve's direction; R flips it. An oval was closed by clicks only. G works and the setting survives leaving Play mode. |
| 4 | Across a lake at shore height and at the water level every wet tile is raised; one voxel lower is refused. A stop on a raised tile says "Needs track". Into a mountain: cut tiles are dug flat, then tunnel, and a train drives in. |
| 5 | The four old pieces' meshes are unchanged (vertex counts, bounds, UV sums). The portal lines up with a 2-voxel wall and the diesel fits its arch. |
| 6 | A curved bridge (long, curve, wide curve) over a dug lake is continuous with piers about every second tile; 1-tile straights and long pieces get the same piers; double-track decks touch; no pier on a lower track; a sloped tile gets an earth bank. A tunnel has two portals. 200 tiles of bridge: median frame 9.0 ms before, 10.0 ms after, with no rebuilds while nothing changed. |
| 7 | Three ramps climb 3 voxels (bank, then bridge). R makes a snapped ramp go down. The train pitches 14°, with no roll, bogies within 0.0001 tile of the track. |
| 8 | An electrified oval has wires and masts on every piece; Shift clicks strip and restore one. The diesel is 15 texels high, under the wire at 20. In tunnels only the contact wire. Under an overpass 2 up the masts end at 24, the girders start at 25. |
| 9 | With real clicks, raising ground under track is refused with "Track in the way"; digging under it leaves an embankment. Bridges, tunnels and water are covered by the self-test. |
