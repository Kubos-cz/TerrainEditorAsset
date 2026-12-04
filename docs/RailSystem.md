# Rail System

Status: **the base system is complete** (2026-11-27): implemented, tested in the Editor and accepted. This document describes it as built. Later steps are in §12.

**Extended by [RailNetwork.md](RailNetwork.md) (2026-11-29/30, built, awaiting Kubos's hand test):** switches, junctions, crossings and crossovers; routing (A*); semaphore signals with signalled blocks; lines as first-class objects with the Line window, back-and-forth service, pass stops and dwell overrides; the line map; stations; speed limits. Where this document and RailNetwork.md disagree about those, RailNetwork.md (§15 "As built") is right; the sections below note the main changes.

Cars and the train and line screens were added by [RailUI.md](RailUI.md) (UI pass 1); this document includes the rail-system side of them.

Base context: [Tracks.md](Tracks.md) (pieces, rotation, footprints) and [VoxelTerrain.md](VoxelTerrain.md) §8 (slots, placement). New engines and wagons are added with [ContentPipeline.md](ContentPipeline.md).
All code is in the `TerrainEditor` namespace, in `Assets/Scripts` (no asmdefs: everything is Assembly-CSharp, so `internal` members of `VoxelTerrain` are reachable).

The game is a **sim**: trains drive themselves. The base system is a track network that always matches the placed pieces, engines that follow it automatically, stops, and simple lines. Trains are an engine with up to 10 cars. Manual driving, switches, signals, stations, depots, cargo and saving come later.

---

## 1. Design decisions

| Topic | Decision |
|---|---|
| Who drives | Automatic, once the player starts the engine (new trains stand still; the train window starts and stops them). A train with a line drives stop to stop along routes found by `RailRouter`; without a line it follows the points as set, round loops and shuttling on dead ends. Manual control is a later, optional mode. |
| Where a train halts at a stop | Its **front bogie** (the leading bogie in the direction of travel) halts on the stop point. |
| Placing trains | In Play mode, with the **Trains** toolbar button. Not in the editor. |
| End of track | Brake and stop with the front bogie 0.25 tile before the open end. Without a line, wait, then reverse. |
| Track removed under a train | The train freezes in place with a warning and re-attaches by itself when track is back under it. |
| Rolling stock | A train is one engine plus up to 10 cars, added and removed anywhere, any time (sandbox, [RailUI.md](RailUI.md)). Depots, buying and managing fleets come later, with line management. |
| Reversing with cars | Push-pull: the vehicles keep their places and the engine pushes the cars back. |
| Stop placement | A stop is a placeable (category **Stop**) in an **edge slot of a tile covered by track**. |

---

## 2. Using it

### In Play mode

| Key | Tool | Does |
|---|---|---|
| T | Track tool | Lays track (1-5 pick the piece). G snaps onto open ends (R: the other way round that end); free placement is centred on the mouse, R turns, Z / X change the level. V lays electrified track, Shift + left / right click adds or removes wires. Right click removes. ([TrackBuilding.md](TrackBuilding.md) §6) |
| U | Stops | Places a stop sign in an edge slot of a track tile ("Needs track" elsewhere), right click removes. |
| Y, then 1-4 | Engines (BNSF, RS-1, E9, E60) | A green preview, centred on the track under the mouse, keeps its heading as it slides along (the camera doesn't turn it); **R** turns it round. Left click places an engine, which stands still until started in its window. Right click removes the train under the mouse (its engine or any car). The E60 only goes on electrified track. |
| I, then 1-2 | Signals | Signal or one-way signal beside the track; R governs the other direction; right click removes ([RailNetwork.md](RailNetwork.md) §6.3). |

The other tool keys are B (terrain brush) and P (decorations). Only one tool is on at a time.

Lines are made and edited in the **Line window** (Lines, then New line or Open), not with the Engines tool: its old Line mode was removed in [RailNetwork.md](RailNetwork.md) phase 8 (§8).

**Screens.** The bar on the left edge has **Trains**, **Lines** and **Map** (M), which open a list of the active trains or lines; each row has **Delete** (it asks **Sure?** for 3 seconds). A train's window opens from the list's **Open** button, or by left-clicking its engine or a car **with no tool on**. It shows a side view, adds and removes cars, shows the figures and has **Start engine** / **Stop engine**. The game keeps running behind a window. Windows and tools exclude each other: opening a window switches the tool off, and switching a tool on (button or key) closes the window.

Put stop signs on the **side** edges of the track. On a straight piece, the front and back edge slots lie on the rails.

A red **!** over a train means it needs attention: its track is gone, it can't reach its next stop, or none of its line's stops has track, or an electric engine has no wires over it.

Trains, lines and track built in Play mode are **not saved**.

### Setup

*Tools > Voxel Terrain > Create Sample Trains* (also run by *Create Sample Track Pieces*) sets everything up: see §7.3. Run it with **Play mode stopped**. `World.prefab` already has it.

### Known limits

- On a dead-end line, two stops **closer than the train's span** along the track (first bogie to last: 1 tile for a lone engine, 2.25 more per car) can end in `NoRoute`: the second one is under the train, so neither end can be driven to it. With 10 cars the span is 23.5 tiles, so long trains on short dead-end lines will often show the red **!**.
- Adding a car to a **pushing** train puts the car ahead and moves the front 2.25 tiles at once. At a stop, the train is then no longer on it; if the front jumps past its target stop, it goes round again on a loop or ends in `NoRoute` on a dead end. Depots will fix this properly.
- Cars can't be added or removed while a train is derailed: delete it instead.
- Two track ends join only on the same tile edge **at the same level**.
- Track never tilts with the ground: height changes need `Track_Ramp` (25 %). Distances along a ramp are measured on the ground, so a train is about 3 % faster along the slope.
- Trains see each other only at signals ([RailNetwork.md](RailNetwork.md) §6): away from signals they still pass through one another.
- A dead-end line A-B-C as a Loop is served A, B, C, then back to A without stopping at B; make it **Back and forth** to stop at B both ways (§8).

---

## 3. Track paths

`Rails/TrackPath.cs`. A path is a centreline in piece units on the face plane (y = 0), starting at the near edge of the pivot tile. The meshes, the footprints and the trains all use the same paths.

| Type | What |
|---|---|
| `ITrackPath` | `Length`, `Sample(s, out position, out forward)`, `LengthScale(across)` (used by the mesh builder). |
| `StraightPath(length)` | A straight line along +Z. |
| `CurvePath(radius)` | A quarter circle turning right. |
| `RampPath(length, rise)` | A straight along +Z climbing `rise` voxels evenly; `Length` is the horizontal length. |
| `TrackPathKind` | `Straight`, `CurveRight`, `Ramp`. Saved as numbers: add new ones at the end. |
| `TrackPaths` | `Create(kind, size, rise)` (size = length or radius); `Rotate(point, quarterTurns)`, the same turn as `VoxelPlaceable.RotateCell`: (x, y) becomes (y, -x) per turn. |

---

## 4. Piece data: `TrackPiece`

`Rails/TrackPiece.cs`, next to `VoxelPlaceable` on every track prefab. The sample pieces menu fills it from each piece's path.

- `TrackEnd`: `point` (piece units at rotation 0, from the pivot tile centre), `outward` (the unit axis leaving the piece across the tile edge) and `rise` (voxels above the piece's level: 1 on the ramp's far end).
- `TrackRoute`: `from` and `to` (indices into the ends; the path runs from `from` at s = 0 to `to` at s = Length), `kind` and `size`.
- `TrackPiece`: `Ends`, `Routes`, `CreatePath(route)`, `Set(ends, routes)`.

Every sample piece has two ends and one route. End 0 is point (0, -0.5), outward (0, -1). End 1 at rotation 0:

| Prefab | ends[1] point | ends[1] outward | route |
|---|---|---|---|
| Track_Straight | (0, 0.5) | (0, 1) | Straight 1 |
| Track_Long | (0, 3.5) | (0, 1) | Straight 4 |
| Track_Curve | (2.5, 2) | (1, 0) | CurveRight 2.5 |
| Track_CurveWide | (3.5, 3) | (1, 0) | CurveRight 3.5 |
| Track_Ramp | (0, 3.5), rise 1 | (0, 1) | Ramp 4 |

The network allows any number of ends and routes (a switch: 3 ends and 2 routes; a crossing: 4 and 2). Train planning doesn't yet choose between branches (§12).

---

## 5. Network: `RailNetwork`

`Rails/RailNetwork.cs`, on the World (requires `VoxelWorld`). All distances are in tiles.

### 5.1 Change detection

The network is never edited by hand. It follows the occupancy map, which already knows when placed objects may have changed (load, Undo/Redo, Generate/Clear, a block enabled or disabled, the scene brush, the placers, `RotateObject`):

- `VoxelOccupancy.Version` goes up in `MarkDirty`, `Rebuild`, `Add` and `Remove`.
- `EnsureBuilt()` (at the top of every public query, and in `LateUpdate`) rebuilds a stale occupancy map, then rebuilds the network if that version changed. It bumps `Version` and raises `Changed`.
- It also rebuilds when a stop is enabled or disabled (`TrackStop.RegistryVersion`), so removed and hand-dropped stops are picked up.
- The occupancy map doesn't notice a piece deleted by hand in the Hierarchy, so the network checks for that itself (in `LateUpdate`, and when drawing gizmos).

### 5.2 Classes

| Type | What |
|---|---|
| `Segment` | One route of a placed piece: `Instance`, `Piece`, `Route`, `Path`, `Length`, `Joints[2]` ([0] at s = 0), `Level`, `Electrified`, `IsValid`, and `Sample(s, ...)` in world space through the placed instance. A piece that stays keeps the same `Segment` object across rebuilds, so trains' references stay good. |
| `Joint` | A tile edge midpoint at one level, where ends meet: `Key`, `Level`, `Axis`, `Position`, and the ends on the `Plus` and `Minus` side. `IsOpen(side)`. |
| `SegmentEnd` | A segment and one of its ends (0 = path start, 1 = path end). |
| `TrackPosition` (`Rails/TrackPosition.cs`) | A segment, the distance `S` along it and a direction `Dir` (+1 towards s = Length, -1 towards 0): `IsValid`, `Position`, `Forward`, `Reversed`. |

### 5.3 Building

A rebuild walks every block's placed objects and takes those with a `TrackPiece` (objects of other categories are skipped without touching them). For each route it gets or creates the segment, turns both ends by the placement rotation and attaches them to joints. Segments whose piece is gone become invalid. Each segment is also listed under every world column its piece covers, for nearest-point queries.

**Joint keys.** A joint's key is its tile edge midpoint in **doubled** world-grid coordinates plus its level, an exact `Vector3Int(2x, 2z, level + rise)` (`RailNetwork.JointKey`). An edge midpoint has one whole grid coordinate (the edge line) and one half coordinate (the middle of the edge), so **the even key coordinate is the crossing axis** (`JointAxis`): Key.x even gives (1, 0), Key.y even gives (0, 1). Example: Track_Curve at rotation 1, level 7, on world column (10, 20): ends[1] (2.5, 2) turns to (2, -2.5), grid (12.5, 18), key (25, 36, 7), axis (0, 1). An end goes to `Plus` when its piece lies on the +Axis side.

**Open ends.** `OpenEnds` lists every joint with a free side (`OpenEnd`: joint, the existing end, grid point, level, the direction into free space, world position); snapping uses it. `IsTunnel(segment)` says whether a segment's piece is a tunnel.

**Ground edits.** The network also sets `VoxelTerrain.GroundEditCheck`, which refuses brush edits that would break a track ([TrackBuilding.md](TrackBuilding.md) §7).

Rebuilds are full, not incremental. On the sample world (about 52,000 objects) one takes about 5 ms after a track edit, or about 50 ms when the occupancy map has to be rebuilt too.

### 5.4 Moving along the network

| Call | Does |
|---|---|
| `TryGetNext(segment, atEnd, out next)` | The segment end beyond that joint; false at an open end. At a switch it follows the points as set ([RailNetwork.md](RailNetwork.md) §4; `GetNextAll` lists every way on, `Junctions` the choices). |
| `Advance(ref position, distance)` | Moves forward; returns the distance actually moved (less at an open end). An overload follows a `TrainRoute` and lists the steps entered. |
| `TryDistanceTo(from, segment, s, max, out distance)` | Distance along the track to a point ahead. |
| `TryDistanceToEnd(from, max, out distance)` | Distance to the open end ahead; false on a loop. |

The walks stop at `MaxSearchDistance` (10,000 tiles) or 10,000 segments.

### 5.5 Nearest point

`TryGetNearest(worldPoint, maxDistance, out position, preferForward)` looks at the segments of the point's column and its 8 neighbours, samples each every 1/16 tile, refines the best sample, and compares distances in XZ; where several come within 0.25 tile of the best (a bridge or ramp over another track), the nearest in 3D wins. The result heads towards s = Length, or the way that agrees better with `preferForward`.

`PickSegment(ray, out segment, out s)` is the mouse pick: tracks under the ray, inside hills too, up to 64 tiles past the terrain hit.

### 5.6 Gizmos

Drawn in Play mode, or always with **Draw In Editor** ticked: segment centrelines (cyan, yellow when electrified), joints (green, or red when a side is open), stops (yellow at their track point, grey if unattached) and a magenta line from each train to its target.

---

## 6. Trains: `TrainController`

`Rails/TrainController.cs`, on the root of an engine prefab.

### 6.1 Prefab

`Prefabs/Placeables/Trains/Engines/Engine_Diesel_BNSF.prefab` is the engine the Trains tool places: a six-axle American road diesel (ES44-like: long hood with radiator wings and roof fans at the rear, cab and short nose at the front) in an orange, yellow and black livery. It is built of small voxels **one texel (1/16 tile)** in size, so its pixels match the terrain and the placeable textures: 10 × 15 × 34 texels (0.63 × 0.94 × 2.13 tiles, couplers not counted). Its wheels stand on the rails (rail tops 3 texels above the face). Its two three-axle trucks are drawn 22 texels apart (±11) for realistic proportions, while the bogie points it runs on stay 1 tile apart (±8): on the tightest curve that puts the trucks about a texel off the rails, and the ends overhang the curve. The root pivot is on the track centreline **at face height**, the cab end on +Z; the root has the `RollingStock` (§6.2) and the `TrainController` (settings copied from the placeholder), and a `Body` child has the mesh.

- Colours: 7-step ramps built like the `VoxelProp_*` textures (orange, black, yellow, steel like `VoxelProp_Rail`, glass, lamp), with a little per-voxel noise and darker door seams. They are written to `Textures/Placeables/VoxelPalette_EngineDiesel.png` (point filtered by `PixelTextureImporter`); each face's UVs point into its colour's pixel, so the engine uses one URP Lit material.
- The mesh has one quad per exposed small-voxel face (about 2,000 quads), saved in `Engines/Meshes/` and updated in place when rebuilt.
- It is made by *Tools > Voxel Terrain > Create Sample Engines* (`Editor/Placement/VoxelSampleEngines.cs`, also run by *Create Sample Trains*), which also lists the engines in the `RollingStockCatalog` of every World in the open scenes (in `World.prefab` for a prefab instance). The model is described in code in `BuildDiesel`: change it there and run the menu again.

`Prefabs/Placeables/Trains/Train_Engine.prefab` is the original placeholder, kept as the source of the engine settings: `Body` is a dark red cube (0.6 × 0.5 × 1.5 tiles) and `Front` a yellow plate on +Z.

**Rolling stock.** `Prefabs/Placeables/Trains/RollingStock/Wagon_Flatbed.prefab` is a plain flatcar in the same style (`Editor/Placement/VoxelSampleRollingStock.cs`, *Tools > Voxel Terrain > Create Sample Rolling Stock*, also run by *Create Sample Trains*): boxcar red with a wooden deck of `VoxelProp_Bark` colours, a fishbelly centre sill, two two-axle trucks and a hand brake on the B end (-Z). 10 × 9 × 34 texels, the diesel's length, with its trucks at the same places, its couplers at the diesel's height and the same pivot. It has a `RollingStock` and is listed in the World's `RollingStockCatalog`, so the train window offers it.

**More vehicles (2026-11-29).** All are 36 texels coupler to coupler on the same grid, listed in the `Specs` of their generator ([ContentPipeline.md](ContentPipeline.md) §9). The liveries are invented.

| Prefab | Looks | Figures |
|---|---|---|
| `Engine_Diesel_RS1` | RS-1 style four-axle road switcher, green and cream | 110 t, 750 kW |
| `Engine_Diesel_E9` | E9 style streamliner with a bulldog nose, stainless, navy and red | 142 t, 1790 kW |
| `Engine_Electric_E60` | E60 style double-ended electric, rear pantograph raised to the wire | 176 t, 4400 kW, electric |
| `Engine_Steam_Mogul` | 2-6-0 Mogul style steam engine with its tender built in, deep green and black with brass bands, domes and bell; the standard 36 texels coupler to coupler (2026-12-05, cut down from 48 the same day so it fits between the wagons); its coupling and main rods move with the wheels (`SteamRods`) | 90 t, 1000 kW, steam |
| `Wagon_Hopper` | ribbed open hopper, three bays, heaped coal | 28 t, Coal 100 t |
| `Wagon_Coach`, `Wagon_DomeCoach` | 1950s style fluted streamliner cars matching the E9 | 55 / 62 t, Passengers 6 / 7 t |
| `Wagon_Tank` | modern white tank car with a manway, walkway and ladders | 33 t, Liquid 100 t |

![Freight trains](screenshots/trains_freight.png)
![Passenger trains](screenshots/trains_passenger.png)
![The E60 under the wires](screenshots/trains_e60_wires.png)
![RTS distance](screenshots/trains_rts.png)
![The Mogul next to the BNSF diesel](screenshots/steam_mogul_side.png)
![The Mogul on the tightest curve](screenshots/steam_mogul_curve.png)
![The Mogul's rods in four frames of a run](screenshots/steam_mogul_rods.png)
![Train window with every wagon](screenshots/trains_window.png)

### 6.2 Vehicles and cars

`Rails/RollingStock.cs` is on the root of every vehicle prefab, engine included. The root sits on the track centreline at face height with the A end (cab end) on +Z, centred along Z.

| Field | Diesel | Flatbed | |
|---|---|---|---|
| Display Name / Kind | BNSF Diesel / Engine | Flatbed / Wagon | `RollingStockKind` is saved as numbers: add new ones at the end |
| Length | 2.25 | 2.25 | coupler face to coupler face (36 texels), so neighbours' couplers touch |
| Bogie Spacing | 1 | 1 | its two bogie points, centred on it |
| Empty Mass (t) | 195 | 30 | shown only |
| Power (kW) | 3300 | 0 | shown only |
| Cargo Type / Capacity (t) | none / 0 | General / 80 | shown only |
| Side Image | | | §6.7 |

The sample menus set these in code. The placeholder `Train_Engine` has the diesel's figures and the name "Placeholder Engine". `Rails/RollingStockCatalog.cs`, on the World, lists the wagon prefabs on offer.

A train's **consist** is its vehicles in order: index 0 the engine (the controller's own GameObject), then the cars in the order they were added. Cars are instances of the catalog prefab next to the engine under the World's `Trains` child, named "Train N car i", with no scripts but `RollingStock` (its `Train` points to the controller). The controller destroys them when it is destroyed. Only engines are in `TrainController.All`: reach cars through `Vehicles`.

Each vehicle's two bogies are measured from the engine's A-end bogie along the train: `centre[0] = bogieSpacing[0] / 2`, `centre[i] = centre[i-1] + (length[i-1] + length[i]) / 2`, and the bogies are `centre ∓ bogieSpacing / 2`. **Span** is the first bogie to the last: 1 + 2.25 × cars for the sample vehicles.

**Push-pull.** `Front` is still the leading bogie in the direction of travel. A flag, `engineLeads`, says which end of the consist that is: a bogie at consist offset `o` is `o` behind the front while the engine leads, else `Span - o`. Reversing moves `Front` back by `Span` and flips the flag, so no vehicle moves.

**Adding and removing** is instant. A new car goes on the end away from the engine: behind the train while the engine leads (needs track behind), or ahead of the front while it pushes (needs track ahead; the front moves on by the added span). Removing closes the gap towards the engine. `CanAddCar` refuses with "Not a wagon", "Train is full (10 cars)", "Train is off the track", "No track behind the train" or "No track ahead of the train"; `CanRemoveCar` with "Train is off the track" or "No car selected". Both take in pending track changes first. Afterwards the train remembers its new reach (or a shorter span would read as lost track) and plans again, unless it is waiting at a stop or a dead end.

### Settings and API

| Setting | Default | |
|---|---|---|
| Max Speed | 3 | tiles per second |
| Acceleration / Braking | 1 / 1.5 | tiles per second² |
| End Margin | 0.25 | the front bogie stops this far before an open end |
| Shuttle Wait | 2 | seconds at a dead end before reversing (no line) |
| Max Cars | 10 | |

Mass, power and capacity don't affect driving yet.

Public: `Network`, `Front`, `Line`, `NextStop`, `State`, `Speed`, `HasWarning`, `LineUnusable`, `TrainName` ("Train N", unique in the session), `Vehicles`, `Engine`, `CarCount`, `MaxCars`, `Span`, `Length`, `MaxSpeed`, `Acceleration`, `Braking`, `BogieOffsets` (every bogie behind the current front, sorted), `Init(network, front)`, `SetLine(line)` (null = shuttle; use it rather than setting `Line`), `Tick(dt)`, `EngineRunning`, `StartEngine()`, `StopEngine()`, `CanAddCar`, `AddCar`, `CanRemoveCar`, `RemoveCar`, `GetStats()` (a `TrainStats`: cars and their types, length, masses, capacity, power, power per tonne, driving settings), the static `All` list, `Pick(camera, screenPoint, world)` (§9, picking), and the static helpers `BogiePosition` and `ModelPose`.

States: `Driving`, `Dwelling` (at a stop), `WaitingAtEnd`, `NoRoute`, `Derailed`, `NoPower` (§6.8).

An engine dropped into the scene by hand in Play mode snaps to track within 0.5 tile when it starts; otherwise it is `Derailed`.

### 6.3 Driving

- A new train's engine is **stopped**. `State` is still the driving state: a stopped train brakes at its Braking rate (never past its target stop or the end margin), then stands, and its waits don't run down. The UI shows "Stopping" and "Stopped".
- The train brakes towards its limit: the nearer of its target stop and the end margin. Speed is at most `sqrt(2 × braking × distance left)`, and it never steps past the limit. It has arrived when 0.01 tile or less is left.
- **Reverse:** the rear-most bogie becomes the front. The vehicles keep their places, so the engine now pushes (or leads again). A lone engine doesn't turn round either: it drives cab-last.
- After a stop's dwell time it picks the next usable stop. After the dead-end wait it reverses. If track is added ahead while it waits, it drives on instead.
- A stop closer to an open end than the end margin counts as reached when the train halts at the margin (about 0.06 tile short).

### 6.4 Planning

Distances are worked out when the network changes, on reversing and when leaving a stop, and counted down in between.

- **No line:** only the distance to the open end ahead; on a loop there is none, so it drives on.
- **With a line:** the target is the next stop that exists and is attached. The train searches forward from its front. Failing that, it searches from where the front would be after reversing; if the stop is there, it brakes to a standstill and reverses. If neither search finds it, the train is `NoRoute` until the track or the line changes. With no usable stop at all it shuttles, with a warning. A line with one usable stop means: drive there and stay.
- Both searches also accept a stop up to **0.02 tile behind** the searching front. A train halts a few millimetres short of a stop, and signs on neighbouring tiles are exactly one engine apart, so without this a dead-end line with neighbouring stops got stuck in `NoRoute`.

### 6.5 Track changes

- The train is **derailed** (frozen, with a warning) when the track goes from under its front or from under a bogie further back.
- It re-attaches when there is track within 0.3 tile of where its front was (and within 0.6 voxel of its height) **and** the whole train has track again, heading the way it was travelling (not the way the engine faces).
- Otherwise a network change just makes it plan again.

### 6.6 Model

Each vehicle sits midway between its two bogies, its A end towards its A bogie, with the tilt of the piece under that bogie. Bogie positions come from the train's **occupied path** (`Occupied`, `BehindFront`), the steps it has really covered, never from walking the graph backwards, so cars stay on the branch they came from ([RailNetwork.md](RailNetwork.md) §4.3); the static `BogiePosition` is for previews only.

### 6.7 Side images

*Tools > Voxel Terrain > Render Rolling Stock Images* (`Editor/Placement/RollingStockImages.cs`, also run by *Create Sample Trains*) renders every prefab with a `RollingStock` under `Prefabs/Placeables/Trains/` in a preview scene: an orthographic camera on the -X side (A end on the left), one light and a little ambient, 4 pixels per texel, `length × 64` wide and 96 high from face height up, transparent background. Each wholly covered texel is snapped to one colour (the lighting varies a few levels across a face). The PNGs go to `Textures/RollingStock/Side_{prefab}.png` as point-filtered sprites (64 pixels per tile, pivot bottom-centre) and are assigned to the prefabs. A vehicle without one is drawn as a grey box with its name. Run the menu again after changing a model.

### 6.8 Electric traction

`RollingStock.traction` (`Diesel`, `Electric`, `Steam`; saved as numbers) matters on engines. Steam drives like a diesel and differs only in its sounds. A train with an electric engine (`NeedsWires`):

- **Plans and drives as if unwired track weren't there.** `RailNetwork.Advance`, `TryDistanceTo` and `TryDistanceToEnd` take a `wiredOnly` flag, which treats a step onto a segment without wires as an open end. So it stops or turns back where the wires end, and a stop beyond them is "Can't reach next stop". Its cars may stand on plain track.
- **Loses power** when either engine bogie has no wires over it (state `NoPower`, red "!", "No power"). It coasts at half its braking rate, wires or not, never past the end margin, and waits. When both bogies are under wires again it plans and drives on.
- **Can't be placed** unless both bogies are under wires: the preview turns red with "Needs electric track" (`TrainTool.HasWiresFor`).

---

## 7. Stops: `TrackStop`

### 7.1 Placement rule

`VoxelPlaceable.RequiresTags`: such an object can only go on a tile covered by an object with one of these tags (`VoxelTerrain.CheckRequires`, in `VoxelTerrain.Occupancy.cs`; the reason reads "Needs track"). The placer's preview and the Scene view brush use it automatically. Like the other rules it is checked only when placing: removing the track leaves the sign standing, unattached.

### 7.2 Component

`Rails/TrackStop.cs`: Stop Name (empty = "Stop N", numbered when first attached), Dwell Seconds (3), `Attached`, `Position` and the static `All` list. After each rebuild the network attaches every stop to the nearest track point **on the stop's own tile**, within 0.75 tile.

### 7.3 Stop prefab and the menu

*Create Sample Trains* (`Editor/Placement/VoxelSampleTrains.cs`) can be run again safely. It:

- adds the **Stop** tag;
- adds `TrainController` to `Train_Engine.prefab` if missing;
- gives `Train_Engine.prefab` a `RollingStock` too;
- builds the voxel diesel (§6.1) with the placeholder's settings, and the flatbed;
- builds `Prefabs/Placeables/Stop/Stop_Sign.prefab` (category Stop, edge slots, upright, land only, requires Track; a grey pole and a yellow sign);
- gives every `VoxelWorld` in the open scenes (in its prefab when it is a prefab instance) a `RailNetwork`, `RailLines`, a `RollingStockCatalog` with the flatbed, a `TrainTool` with the diesel as its engine, `RailScreens` with its icons, and a `VoxelObjectPlacer` for stops (button `stop`, "Stops (U)");
- resets the bottom toolbar to its default buttons (*Reset Toolbar Buttons*) and renders the side images (§6.7).

---

## 8. Lines: `RailLines`

**Superseded in part by [RailNetwork.md](RailNetwork.md) §7-8 and §10:** lines are independent of trains (they live until deleted), are made and edited in the Line window, have a Loop or Back-and-forth service, line stops with pass and dwell overrides, and may serve a station. The paragraph below describes the first version.


`Rails/RailLines.cs`, on the World. A `TrainLine` has a `Name`, a `Color` and `Stops` in order of service. `Create(stops)` makes "Line N" in the next of six colours (`NextColor`); `Remove(line)` sends its trains back to shuttling. `TrainCount(line)` counts its trains, `DeleteTrain(train)` removes a train with its cars (and its line, if that leaves it unused), and `RemoveIfUnused(line)` drops a line with no trains. The Engines tool, the lists and the train window all use these.

After the last stop a train starts again at the first. On a loop it goes round. On a dead-end line A-B-C it serves A, B, C, reverses and drives back to A, passing B. A back-and-forth line type (A, B, C, B, A) comes with line management.

---

## 9. Trains tool: `TrainTool`

`Rails/TrainTool.cs`, on the World. Controls are in §2.

- **Toolbar:** button `train` (`Icon_Train.png`, "Engines (Y)"), fourth on the default toolbar (after Signals). While on, a second row shows one button per engine of the World's `RollingStockCatalog.Engines` (its `RollingStock.icon`). Keys 1..n pick an engine (up to 9). `EnginePrefab` is the picked engine; without a catalog list it is the only one offered.
- **Engine mode:** the preview and the click snap to the track under the mouse ray (so bridges and tunnels work), else to track within 0.6 tile of the clicked ground, with the engine centred on that point. It faces the heading it had last (starting at +Z), updated to the track under it; the rotate key (R) reverses it. New engines go under a `Trains` child of the World.
- **Picking a train** (this tool and the world click, `TrainController.Pick`): the vehicle whose model box, padded 0.15 tile, the mouse ray hits; failing that, the vehicle drawn within 20 pixels (on a 720 high screen) of the pointer. Terrain in front hides a vehicle.
- **Lines** are made in the Line window and its stop picker ([RailNetwork.md](RailNetwork.md) §8); the Line mode that was here is gone. Removing a train leaves its line (lines live until they are deleted).
- **One tool at a time:** every tool registers with `RTSTools` (`UI/RTSTools.cs`); switching one on switches the others off.

---

## 10. Files

| File | What |
|---|---|
| `Scripts/Rails/TrackPath.cs` | Paths and `TrackPaths` |
| `Scripts/Rails/TrackPiece.cs` | `TrackEnd`, `TrackRoute`, `TrackPiece` |
| `Scripts/Rails/RailNetwork.cs` | `RailNetwork`, `Joint`, `Segment`, `SegmentEnd` |
| `Scripts/Rails/TrackPosition.cs` | `TrackPosition` |
| `Scripts/Rails/TrainController.cs` | `TrainController`, `TrainState` |
| `Scripts/Rails/TrackStop.cs` | `TrackStop` |
| `Scripts/Rails/RailLines.cs` | `RailLines`, `TrainLine` |
| `Scripts/Rails/TrainTool.cs` | The Engines tool |
| `Scripts/Rails/TrainController.Path.cs`, `.Service.cs`, `.Authority.cs` | Occupied path; line service (legs, waypoints, platforms); signals, reservations and speed limits ([RailNetwork.md](RailNetwork.md)) |
| `Scripts/Rails/RailRouter.cs`, `TrainRoute.cs`, `RailNetwork.Reservations.cs` | Routing and reservations |
| `Scripts/Rails/TrackSignal.cs`, `SignalTool.cs`, `TrackSwitchView.cs`, `TrackStation.cs`, `LineOverlay.cs` | Signals and their tool, the switch view, stations, the line map |
| `Scripts/Rails/UI/LineWindow.cs`, `LineStopPicker.cs`, `StopWindow.cs` | The Line window, stop picking, the Stop window |
| `Scripts/Rails/TrackTool.cs`, `TrackOverlay.cs`, `Shaders/TrackOverlay.shader` | The Track tool and its on-top overlay |
| `Scripts/Rails/TrackPlacement.cs`, `TrackSnap.cs` | Tile classes and piece rules; snapping |
| `Scripts/Rails/TrackStructures.cs`, `TrackMeshBuilder.cs` | Bridges, embankments, portals, wires; the swept mesh helpers |
| `Scripts/UI/RTSTools.cs` | The tool registry |
| `Scripts/Rails/RollingStock.cs`, `RollingStockCatalog.cs` | Vehicle data and the engines and wagons on offer |
| `Scripts/Rails/UI/` | `RailScreens` (side buttons, window switching, world click), `TrainListWindow`, `LineListWindow`, `TrainWindow` |
| `Scripts/UI/RTSSideBar.cs`, `RTSWindow.cs`, `RTSUISkin.cs` | The left bar, the window base and the shared look ([VoxelTerrain.md](VoxelTerrain.md) §9) |
| `Scripts/Editor/Placement/RollingStockImages.cs` | *Render Rolling Stock Images* |
| `Textures/RollingStock/Side_*.png` | Side views of the vehicles |
| `Scripts/Editor/Placement/VoxelSampleTrains.cs` | *Create Sample Trains* |
| `Scripts/Editor/Placement/VoxelSampleEngines.cs`, `.Classics.cs` | *Create Sample Engines*: the engine list, the diesel, the three classic engines, and the small-voxel model builder |
| `Scripts/Editor/Placement/VoxelSampleRollingStock.cs`, `.Cars.cs` | *Create Sample Rolling Stock*: the wagon list, the flatbed and the other cars |
| `Scripts/Editor/Placement/VoxelVehicleParts.cs` | Trucks, couplers, steps and shared colour ramps |
| `Scripts/Editor/Placement/RailSelfTest.cs` (+ `.Network.cs`, `.Lines.cs`) | *Rail Self-Test* |
| `Scripts/Editor/Placement/VoxelSampleSignals.cs`, `VoxelSampleTracks.Switches.cs` | *Create Sample Signals*; the switch pieces |
| `Prefabs/Placeables/Trains/` | `Train_Engine.prefab` (placeholder) and its materials |
| `Prefabs/Placeables/Trains/Engines/` | `Engine_Diesel_BNSF.prefab`, its material and mesh |
| `Prefabs/Placeables/Trains/RollingStock/` | `Wagon_Flatbed.prefab`, its material and mesh |
| `Textures/Placeables/VoxelPalette_EngineDiesel.png`, `VoxelPalette_WagonFlatbed.png` | Colour palettes of the diesel and the flatbed |
| `Prefabs/Placeables/Stop/` | `Stop_Sign.prefab` and the pole material |
| `Textures/Icons/Icon_Train.png`, `Icon_Stop.png`, `Icon_Line.png` | 24 × 24 pixel-art icons |

Existing code the rail system added to: `VoxelSampleTracks` (shared paths, `TrackPiece`, runs the trains menu), `VoxelOccupancy` (`Version`), `VoxelTerrain.Slots` (`PlacedObjects`, the requires check in `CanPlace`), `VoxelTerrain.Occupancy` (`CheckRequires`), `VoxelPlaceable` (`RequiresTags`, category `Stop`, added at the end of the enum because values are saved as numbers), `VoxelObjectPlacer` (calls `DeactivateAll`; `MakeSeeThrough` is shared with the trains preview) and `VoxelTerrainBrush` (calls `DeactivateAll`).

---

## 11. Testing

### Self-test

*Tools > Voxel Terrain > Rail Self-Test* (Play mode stopped) builds a small flat world in a temporary scene and logs `[RailSelfTest] PASS/FAIL` lines and a summary. The project has no Test Framework tests, so this is the automated check. It has 76 checks (23 of the base system; the rest from [RailNetwork.md](RailNetwork.md), which lists them per phase). The network: the quarter-turn maths; joint keys and axes for every piece and rotation; joints needing the same level; an oval; removing a piece; advancing, distance to the end and to a point. Track building: snap candidates; tile classes; piece rules (tunnel ends, overpasses, the face above a tunnel); bridges, piers, embankments and portals; the ramp; electrification; pole spacing; mouse picking; terrain edits under track. Trains: consist offsets, cars staying on the track, no room behind, push-pull reversing, removing a middle car, the engine. Since RailNetwork.md it also covers stops, lines, stations, signals, routing and the Line window's model; it does not cover the tools' input or real clicks.

### Play-mode results (2026-11-27, sample world)

| What | Result |
|---|---|
| Sample track menu | Mesh geometry unchanged by the move to shared paths. |
| Network gizmos | Oval all green, dead-end line red at both ends; removing a piece turns the neighbouring joints red at once; Undo restores them. |
| Trains | 120 simulated seconds on an oval without a stop or jump, bogies within 0.0001 tile of the track. On a dead end they shuttle, halting 0.254 tile before each end. They freeze and re-attach when track is removed and laid again. |
| Stops and lines | "Needs track" off the track. Oval and dead-end lines were served in order, the front bogie within 0.01 tile of each stop (0.06 for a stop inside the end margin). Dead-end lines with neighbouring stops loop. |
| Tools | Keys and clicks work and only one tool is on at a time. Laying and removing track, decorations and the track rules still work, and the brush still raises terrain (lowering was not re-checked). |

### Cars and screens (UI pass 1, 2026-11-28)

| What | Result |
|---|---|
| Cars | Three flatbeds round an oval with couplers touching; a two-car train shuttled on a dead end, pushing on the way back. Removing the track under the engine and under each car derailed it, and laying it again re-attached it without any vehicle moving or turning. |
| Engines tool | Right-clicking a car removed the whole train. |
| Toolbar | Rail, Stops, Engines, Decorations, Brush; T, U, Y, P and B each switch on only their tool. The bar with the brush row open was pixel-identical before and after the move to `RTSUISkin`. |
| Lists | Rows, two-click delete (reverting after 3 s), deleting a line's only train, deleting a line, and scrolling 22 trains worked with simulated clicks. The wheel over a window didn't zoom the camera. |
| Train window | With 3 flatbeds: 9.00 tiles, 285 t, 240 t General, 11.6 kW/t. Removing a selected middle car, the disabled + with "No track behind the train", the 10-car limit with a scrolling side view, and Delete back to the list worked. |
| World click | With no tool it opened the window from the engine or a car, and did nothing on empty ground. With a tool on it didn't open it; removing the shown train with the Engines tool closed the window. |

Trains were also stepped through simulated time (`TrainController.Tick`), and the tools were driven with simulated mouse and keyboard events through the Input System. If the Editor loses focus, the Input System disables the keyboard and mouse, so such simulated input does nothing until they are re-enabled.

---

## 12. Later steps

The base system above is step 1. Steps 2 and 3, the line-management part of step 4, and stations from step 5 are built in [RailNetwork.md](RailNetwork.md) (12 phases, 2026-11-29/30). Still to do: saving (next, RailNetwork.md §13), depots, cargo and economy, manual driving.

| Step | Content |
|---|---|
| 2. Switches + routing | Switch piece (3 ends, 2 routes); A* over joint sides replaces the forward/backward walk in planning; the route tells the train which branch to take in `TryGetNext`. |
| 3. Signals / blocks | Divide the network into blocks at signals (edge slots next to the track); a train waits for a free block: several trains per line, no collisions. |
| 4. Line management + rolling stock | **Partly done** ([RailUI.md](RailUI.md)): cars, the train window and train and line lists. Still to do: line editor UI, back-and-forth line type, depots, spawning and managing trains per line, mass and cargo affecting driving. |
| 5. Stations, saving, manual driving | Stations as groups of stops/platforms; save player track, stops, lines and trains; optional manual control of a train. |
