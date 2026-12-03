# Rail Network: switches, signals, routing and lines

Status: **built** (2026-11-29/30, phases 1-12; uncommitted, awaiting Kubos's hand test). §15 "As built" records per phase what differs from this plan and what was checked; read it with the plan. Originally written as a plan on 2026-11-29. Kubos answered the open questions the same day (§14); the text below includes the answers. Written in the thread "Plan full railroad system expansion". It is the spec for rail steps 2-4 of [RailSystem.md](RailSystem.md) §12: switches and routing, signals and blocks, and line management. It is meant to be handed to implementing sessions **one phase at a time**, in the order of §12. Each phase lists what to read, its files, its steps, its self-tests and a check in Unity.

Read first: [RailSystem.md](RailSystem.md) (the base system as built: `RailNetwork`, `Segment`, `Joint`, `TrackPosition`, `TrainController`, stops, lines, the Engines tool), [Tracks.md](Tracks.md) (pieces, rotation, fine cells, double track), [TrackBuilding.md](TrackBuilding.md) §2-6 and §12 (levels, tile classes, snapping, the Track tool, structures) and [RailUI.md](RailUI.md) §7-8 (side bar, windows, train window). New art follows [ContentPipeline.md](ContentPipeline.md). The class `RailNetwork` is described in RailSystem.md §5; this document is named after the network as a whole.

All code is in the `TerrainEditor` namespace under `Assets/Scripts`, in Assembly-CSharp (no asmdefs). Unity 6000.6, URP, **Input System only**. The game is a **sim**: trains drive themselves. The project has no Test Framework; automated checks go into *Tools > Voxel Terrain > Rail Self-Test*.

**Commits:** only when Kubos asks. Commit messages never mention Claude and carry no Claude signature or co-author line.

---

## 0. What this pass adds

1. **Switches.** Four new piece families: a **switch** (turnout) to a parallel track, a **junction** to a 90° branch, a **diamond crossing**, and a **crossover** between two parallel tracks. Left- and right-hand versions. Each has points that are set one way or the other, shown on the model.
2. **Routing.** Trains find their way through switches with A* over the track graph. They set the switches they need as they reserve them.
3. **Semaphore signals.** A placeable signal beside the track, for one direction of travel, with an arm that drops to stop and rises to clear. A one-way variant that trains may never pass from behind.
4. **Signalled blocks.** Signals divide the line into blocks. At a signal, a train waits until the whole stretch to the next signal is free of other trains, then reserves it. This lets several trains share a line, cross at passing loops and queue at junctions. **Away from signals trains still pass through each other, as today** (Kubos, 2026-11-29): only signals keep them apart.
5. **Lines as first-class objects.** A line has its own window, opened like a train's: name, colour, the stops in order (add, remove, reorder, dwell time, pass without stopping), loop or back-and-forth service, and the trains assigned to it. Routes between stops are checked and shown.
6. **Line map.** Lines are drawn over the world as coloured ribbons along the routes their trains take, with numbered stop markers. A train's window shows its route ahead and the track it holds.
7. **Stations** (recommended, §10): stops grouped into a station with several platforms; a line serves the station and the router picks a free platform.
8. **Speed limits** (§11): slower on tight curves and on the diverging route of switches.

Out of scope (see §13): saving, depots, cargo and money, timetables, level crossings, manual driving.

---

## 1. Review of the current system

What the base system does well and can keep: the network always follows the placed pieces; segments survive rebuilds; the graph already allows any number of ends and routes per piece (`TrackPiece`), and joints already hold several ends per side. So switches fit the data model. What has to change, found while reading the code:

| # | Where | Finding | Fixed in |
|---|---|---|---|
| R1 | `RailNetwork.Next` | With more than one way on, it takes the first and warns once. Trains can't choose a branch. | Phase 3, 4 |
| R2 | `TrainController.BogiePosition` | Walks **backwards** from the front with `Advance`. Behind a train that came through a switch from a branch, the walk reaches the toe and takes the first branch: **cars would jump onto the wrong track.** Every vehicle position must come from the path the train actually occupies. | Phase 3 |
| R3 | `TrackSnap.Joints` | De-duplicates candidates by the first and last end only. A 3- or 4-ended piece needs all its ends. | Phase 1 |
| R4 | `VoxelSampleTracks.ComputeFootprint`, `ComputeFineFootprint` | Built from one path. A multi-route piece needs the union of its routes. | Phase 1 |
| R5 | `TrackPlacement.DeckSpan` | Uses `Routes[0]`. Fine while switches stay on the ground (§2.2), but must not crash or mislead for other routes. | Phase 1 |
| R6 | `TrackStructures` | Builds per segment, so a two-route piece would get two sets of piers, masts and abutments. It tests `kind == TrackPathKind.CurveRight` for curve behaviour and wire side. | Phase 1 |
| R7 | Trains | Pass through each other. No notion of occupied track. | Phase 6 (at signals only; elsewhere they keep passing through, by choice) |
| R8 | Planning | Forward search, then search after reversing. No choice of path; `NoRoute` whenever the stop is behind a branch. | Phase 4 |
| R9 | Lines | Made only in the Engines tool's Line mode; can't be edited; deleted automatically with their last train; only loop service, so a dead-end line A-B-C passes B on the way back; colours cycle through 6. | Phase 7, 8 |
| R10 | Stops | Named "Stop N", no way to rename; no platforms or stations. | Phase 10 |
| R11 | Self-test | Doesn't cover stops, lines or tools. | Phases 4-8 add these |
| R12 | Saving | Nothing built in Play mode is saved: track, stops, trains, lines. The largest gap in the game (§13). | Next pass |

Known limits that stay: adding a car to a pushing train still moves the front 2.25 tiles (depots fix it), stops and signals only on ground tiles.

---

## 2. Decisions

The user asked for: switches, semaphores, lines that route trains across the network using them, lines opened in the GUI like trains, lines drawn in the world, and suggestions for what else a railroad needs.

These are **spec calls** made while writing this plan. Each one can be changed before its phase starts; §14 lists the ones worth a look.

| Topic | Decision |
|---|---|
| Switch geometry | Ends stay on tile edge midpoints, heading straight across (the grid rule every piece follows). So a diverging route either turns 90° (**junction**, using the existing 2.5-tile curve) or shifts sideways one tile to a parallel track (**switch**, an S-bend 4 tiles long). Tracks one tile apart are already the double-track spacing (Tracks.md §4). |
| Hands | Left and right are separate prefabs (`_L`, `_R`). The Track tool shows one button per family and **F** flips the hand. |
| Where switches go | **Ground (and Cut) tiles only**: no bridges, tunnels or ramps under a multi-route piece ("Switches go on the ground"). Real switches on bridges are rare, and it keeps structures simple. |
| Points | Every multi-route piece has one points setting: **normal** or **reverse**, kept in the placed object's `trackFlags` (bit 1), so it will be saved with the track later. A crossover's two switches move together, like a real crossover. |
| Who sets points | Trains do, when they reserve the piece. The player can click a switch with no tool on to flip it, unless a train holds it. Trains without a route (no line) follow the points as set. |
| Routing | A* over directed segments. Cost is track length, plus small penalties for the diverging route and for track other trains hold. Electric trains route only over wires; nobody routes the wrong way through a one-way signal. |
| Reversing | A standing train may start a leg by reversing (push-pull, as today). No reversing in the middle of a leg (no reversing spurs) in this pass. |
| Safety | **Only signals keep trains apart** (Kubos, 2026-11-29). Away from signals trains pass through each other, as today. Every train registers the track it stands on (its occupancy), and a train at a signal waits until the stretch beyond is free of other trains' occupancy and reservations. Keeping trains apart everywhere (a moving block) is a later option (§13). |
| Signals | One signal governs one direction of travel. A train at a signal must reserve the **whole stretch to the next safe point** (the next signal for its direction, its target stop, or an open end) **in one go**, or wait. This is path signalling: several trains can pass through a junction at once when their paths don't conflict. |
| Signal direction | Not tied to any country's rules (Kubos). The tool places a signal for the trains that have it on their **right**, as a default only; **R** flips any signal to the other direction. |
| Signal style | **Semaphore**, upper quadrant: the arm is horizontal for stop and raised 45° for clear, with a red/green lamp. Light signals can be a second model later. |
| Crashes | None. Trains that meet away from signals pass through each other; there is no crash mechanic. |
| Lines | **Lines are independent of trains** (Kubos, 2026-11-29). A line lives until it is deleted in the Lines list, with or without trains. Lines are made and edited in the **Line window**; a train is assigned to any existing line from its train window or from the line's window, and can be moved to another line or to none at any time. New trains have no line. The Engines tool's Line mode is removed once the Line window works (Phase 8). |
| Line service | **Loop** (A B C A B C, as today) or **Back and forth** (A B C B A B ...). Each line stop can be **pass** (a waypoint: routed through, not stopped at) and can override the stop's dwell time. |
| Line drawing | On-top overlay ribbons along each line's legs, in the line's colour, side by side where lines share track. Shown with the **Map** toggle (side bar, key **M**), and for the open line or train window. |
| Keys | New: **I** Signals tool, **F** flip hand (Track tool), **M** map. Existing keys stay. |
| Saving | Not in this pass, but new data gets stable ids (§7.1) so the save pass can store it. |

---

## 3. Switch pieces

### 3.1 The pieces

Coordinates are piece units at rotation 0, from the pivot tile centre (+Z up the page, +X right), as in Tracks.md §3. Every new piece starts with end 0 at (0, -0.5), outward (0, -1): the toe.

```
Switch_R (2 x 4)       Junction_R (3 x 3)      Crossing (1 x 1)    Crossover_R (2 x 4)

 1   2                  1                         1                 1   3
 |  /                   |      __ 2               |                 |  /
 | /                    |   _-                 2 -+- 3              | /
 |/                     | /                       |                 |/|
 0                      0                         0                 0 2
```

| Piece | Ends (point, outward) | Routes (from → to: kind, size; points) | Footprint |
|---|---|---|---|
| `Track_Switch_R` | 0 (0, -0.5) down; 1 (0, 3.5) up; 2 (1, 3.5) up | 0: 0→1 Straight 4, normal. 1: 0→2 SCurve 4, lateral +1, reverse | x 0..1, y 0..3, from the beds |
| `Track_Switch_L` | as R with end 2 at (-1, 3.5) | 1: SCurve lateral -1 | x -1..0 |
| `Track_Junction_R` | 0 (0, -0.5) down; 1 (0, 2.5) up; 2 (2.5, 2) right | 0: 0→1 Straight 3, normal. 1: 0→2 CurveRight 2.5, reverse | curve's 7 tiles + (0, 2) |
| `Track_Junction_L` | end 2 at (-2.5, 2) left | 1: 0→2 CurveLeft 2.5 | mirrored |
| `Track_Crossing` | 0 (0, -0.5) down; 1 (0, 0.5) up; 2 (-0.5, 0) left; 3 (0.5, 0) right | 0: 0→1 Straight 1. 1: 2→3 Straight 1, turn 1. No points | 1 tile |
| `Track_Crossover_R` | 0 (0, -0.5) down; 1 (0, 3.5) up; 2 (1, -0.5) down; 3 (1, 3.5) up | 0: 0→1 Straight 4, normal. 1: 2→3 Straight 4, shift (1, 0), normal. 2: 0→3 SCurve 4, lateral +1, reverse | x 0..1, y 0..3 |
| `Track_Crossover_L` | ends 0, 1 at x = 0; 2, 3 at x = -1 | 1: shift (-1, 0). 2: 0→3 SCurve lateral -1 | x -1..0 |

Route 0 is always the straight (normal) route. All are flat (no rise) and need ground or cut tiles.

**Why these four.** Switch + switch make a **passing loop** or a siding off a single line. A crossover joins two tracks of a double line (a switch can't do that: its S-bend would sit on the second track). A junction branches off a line at 90°, the usual way to start a branch line on a grid. A crossing lets two lines cross on the level. A passing loop example, used by the self-test:

```
          toe (24.5, 20)
              |
        Switch_L, rotation 2, pivot (24, 19)
           |      \
 Long (24,12)   Long (25,12)        two tracks 1 tile apart
           |      /
        Switch_R, rotation 0, pivot (24, 8)
              |
          toe (24.5, 8)
```

Points are world grid points (column + 0.5 + end point), as in RailSystem.md §5.3: the lower switch's heels are at (24.5, 12) and (25.5, 12), the two longs end at z 16, and the upper switch's heels meet them there. If a helper built from this is off by a tile, fix the helper, not the pieces: the joint tests of Phase 2 decide.

### 3.2 S-curve maths

`SCurvePath(length L, lateral d)`: two arcs of the same radius turning opposite ways, from (0, -0.5) heading +Z to (d, L - 0.5) heading +Z.

- Half the forward run h = L / 2, half the shift a = |d| / 2.
- Turn of each arc θ = 2 atan(a / h); radius R = h / sin θ; `Length` = 2 R θ.
- For L = 4, d = 1: θ = 28.07° (0.48996 rad), **R = 4.25 tiles** (gentler than the 2.5-tile curve), Length = **4.1647** tiles.
- `Sample(s)`: for s ≤ R θ, t = s / R: position (sign · (R - R cos t), 0, -0.5 + R sin t), forward (sign · sin t, 0, cos t), where sign = sign(d). For s > R θ, by symmetry about the midpoint M = (d / 2, 0, -0.5 + h): position = 2M - P(Length - s), forward = F(Length - s).
- `LengthScale(across)` returns 1: the two arcs' changes cancel over the piece.

`CurveLeftPath(radius)`: the mirror of `CurvePath`: position (-(R - R cos t), 0, -0.5 + R sin t), forward (-sin t, 0, cos t); `LengthScale(across) = (R + across) / R` (the left side is the inside).

`TransformedPath(inner, turn, shift)`: samples the inner path, turns (x, z) by `turn` quarter turns with `TrackPaths.Rotate`, then adds `shift` (piece units). `Length` and `LengthScale` pass through. For the crossing's second route and the crossover's second straight.

### 3.3 Data changes

- `TrackPathKind`: append **`CurveLeft`, `SCurve`** (saved as numbers: at the end).
- `TrackRoute`: new fields, all defaulting to today's behaviour:
  - `int turn` (quarter turns, 0), `Vector2 shift` (piece units, 0): place the path.
  - `float lateral` (tiles, 0): the S-curve's sideways shift, + is right.
  - `int points` (-1): which points setting the route needs: -1 any (plain pieces, the crossing), 0 normal, 1 reverse.
  - `int conflicts` (0): bit mask of the **other routes of the same piece** this one physically shares rails or bed with. The menu computes it: two routes conflict when their fine footprints share a cell. Switch and junction: routes 0 and 1 conflict. Crossing: 0 and 1 conflict. Crossover: 0-2 and 1-2 conflict, 0 and 1 don't (two parallel tracks).
- `TrackPiece.CreatePath(route)` wraps the inner path in `TransformedPath` when `turn` or `shift` is set, and passes `lateral` to `SCurve`.
- `TrackPiece.HasPoints`: any route with `points >= 0`.
- `TrackPaths.IsCurve(kind)`: true for `CurveRight`, `CurveLeft`, `SCurve`. Use it wherever code tests `== CurveRight` (`TrackStructures` lines ~314 and ~599: pole spacing, wire side; `TrackMeshBuilder.Segments`). For the wire side, `CurveLeft` is the mirror of `CurveRight`; the S-curve is treated like a straight (poles every 2 tiles).
- `VoxelTerrain.PointsFlag = 2` (bit 1 of `PlacedObject.trackFlags`). `VoxelTerrain.SetPointsReversed(GameObject, bool)` sets it **without** marking the occupancy map dirty (the network doesn't need a rebuild for it) and raises a static `PointsChanged(GameObject)` event. Check how `SetTrackFlags` marks things dirty (electrification rebuilds wires); points must not trigger that.

### 3.4 Model

Built by `VoxelSampleTracks` (method C, swept along paths, ContentPipeline.md §2):

- **Bed:** route 0 is swept in full as today. Routes 1+ sweep their ballast **0.25 texel lower**, so where beds overlap route 0's top wins (no z-fighting) and the other bed shows beyond it.
- **Sleepers:** route 0's as today. Routes 1+ skip sleepers whose centre lies within 6 texels of route 0's centreline (real turnouts share long sleepers there); on the crossing, route 1's sleepers are skipped entirely within the tile's middle 12 texels.
- **Rails:** every route's rails, except the first 1.5 tiles from the toe, which go into two child meshes, `Points_Normal` and `Points_Reverse` (the blades and the closure rails). `TrackSwitchView` (§3.5) shows only the set one. The crossing has no points children.
- **Switch stand:** a small box 3 × 3 × 4 texels on the toe tile, 9 texels to the side of route 0 opposite the diverging side, with a target disc on a 1-texel post: **green** for normal, **yellow** for reverse (a child `Target` with two materials swapped, or two children toggled). The crossover has a stand at each toe.
- Meshes in `Prefabs/Placeables/Track/Meshes/`, prefabs in `Prefabs/Placeables/Track/`.
- Icons (24 × 24, `Tools/ArtGen/railroad_tracks.py`): `Icon_Track_Switch`, `Icon_Track_Junction`, `Icon_Track_Crossing`, `Icon_Track_Crossover`, each for the right hand; the `_L` variants are the mirrored PNGs (`Icon_Track_Switch_L` ...).

### 3.5 `TrackSwitchView`

`Rails/TrackSwitchView.cs`, on every prefab with points. It reads the placed object's points flag (through its `VoxelTerrain` block) in `OnEnable` and on `VoxelTerrain.PointsChanged`, and shows `Points_Normal` or `Points_Reverse` and the target colour. No `Update`.

### 3.6 Track tool

- The piece row becomes **Straight, Long, Curve, Wide curve, Ramp, Switch, Junction, Crossing, Crossover** (keys 1-9). `TrackTool` gets a second list, `leftPieces`, the same length, with the `_L` prefab where a family has hands (null otherwise). **F** (`handKey`) flips between them, saved in `PlayerPrefs` like Snap ("TrackTool.LeftHand"). The row icon of a family shows the current hand.
- Snapping: a switch has 3 ends, so up to 3 candidates per open end, and R cycles them, as it does for a curve's two.
- Pieces with points are refused off the ground: "Switches go on the ground" (a `TrackPlacement` rule: every footprint tile Ground or Cut).
- The preview draws every route's centreline (it already loops over routes).

---

## 4. Junctions and the occupied path (network side)

### 4.1 Junctions

A **junction** is a joint side with two or more segment ends: arriving at that joint from the other side, a train must choose. After each rebuild, `RailNetwork` lists them:

- `Junction`: `Joint`, `Side` (+1 / -1), `Ends` (the choices), `Piece` (the `GameObject` with points; all choices at a switch toe belong to one piece).
- `RailNetwork.Junctions` (list), and `TryGetJunction(Segment, int atEnd, out Junction)` for the junction a train meets when leaving through that end.

`Next(from, atEnd, ...)` changes:

- `GetNextAll(Segment from, int atEnd, List<SegmentEnd> result)`: every way on (public, for the router).
- `TryGetNext(from, atEnd, out next)` with no route: the choice whose route's `points` matches the piece's setting (or is -1). Remove the "switches aren't supported yet" warning. If two different pieces offer choices at one side (can't happen with the occupancy rules, but a script could do it), take the first and warn once, as now.
- A move **through a piece against its points** (a train whose route needs reverse while the points are normal) is allowed only for the train that has reserved the piece, which sets them first (Phase 6). Before Phase 6, a train that steps onto a route sets that piece's points to match (trailing moves "run through" harmlessly).

### 4.2 Flipping points

- `RailNetwork.SetPoints(GameObject piece, bool reverse)` → `VoxelTerrain.SetPointsReversed`. `TryFlipPoints(GameObject piece, out string reason)` refuses with "Switch is in use by Train N" when a train has reserved any route of the piece (Phase 6; before that, never refuses).
- **World click:** in `RailScreens.Update`, when no train is picked, `network.PickSegment(ray)` and, if its piece `HasPoints`, `TryFlipPoints`. A refusal shows for 2 s as a label at the switch (use the IMGUI label style of `TrainTool.DrawLabel`).

### 4.3 The occupied path (fix R2)

`TrainController` keeps `occupied`: the list of directed steps `(Segment, Dir)` from the step under the **rear** bogie to the step under the **front**, in travel order. It is the only source for vehicle positions:

- `BogiePosition(front, offset)` walks back along `occupied` instead of the graph (keep the static `BogiePosition(network, front, offset, out reach)` for placement previews, where there is no history; it follows the points as set).
- When the front steps onto a new segment, append it. When the rear bogie leaves a step, drop it from the start.
- `Reverse()` reverses the list (and each step's `Dir`).
- `Init`, re-attaching after a derailment, and adding a car behind fill it by walking back from the front along the points as set; adding a car ahead (pushing) extends it at the front along the route, or the points as set.
- A segment in `occupied` that becomes invalid derails the train (as today, track gone under a bogie).

`TrainController.Occupied` (read-only) is public: the overlay and the reservations use it.

---

## 5. Routing

### 5.1 `RailRouter`

`Rails/RailRouter.cs`, a plain class owned by `RailNetwork` (`network.Router`). A* over **directed segments**: a node is (segment, direction of travel).

- **Start:** a `TrackPosition` (the train's front). The first node costs the remaining length of the start segment.
- **Goal:** a `TrackPosition` (a stop point; its `Dir` is ignored): reached on its segment when the point lies ahead in the node's direction. Partial cost: the distance from the segment's entry to the point.
- **Successors:** `GetNextAll` at the node's exit end.
- **Cost:** length in tiles, plus `DivergePenalty` 0.5 for a route with `points == 1`, plus `BusyPenalty` 20 for a segment reserved by another train when `avoidBusy` is set (Phase 6), plus the `SpeedLimit` time cost of §11 if built.
- **Rules:** with `wiredOnly`, unwired segments are not entered. A segment with a **one-way signal** may not be entered against the signal's direction (Phase 5). Nodes listed in `forbidden` (Phase 6: track held by trains that are stuck) are not entered.
- **Heuristic:** the XZ distance from the node's exit joint to the goal point (admissible: track is never shorter than the straight line; ramps measure horizontally).
- **Limits:** gives up past `RailNetwork.MaxSearchDistance` or 20,000 expanded nodes.

```csharp
public sealed class RouteRequest
{
    public TrackPosition From;          // the front, heading the way the train would go
    public TrackPosition To;            // a stop point
    public bool WiredOnly, AvoidBusy;
    public TrainController Train;       // for AvoidBusy: whose reservations don't count
    public HashSet<Segment> Forbidden;  // may be null
}
public bool TryFindRoute(RouteRequest request, out TrainRoute route);
```

### 5.2 `TrainRoute`

`Rails/TrainRoute.cs`:

- `Steps`: list of (`Segment`, `Dir`) from the start segment to the goal segment.
- `TargetS`: where on the last step the goal lies. `Length`: tiles from the start front to the goal.
- `Reversed`: true when the route starts by reversing the train.
- `Halts`: whether the train stops at the goal (false for a pass-through stop, §7).
- Helpers: `IndexOf(Segment, Dir)`, `NextAfter(int index)`, `DistanceFrom(TrackPosition, int index)`.

`RailNetwork.Advance(ref TrackPosition pos, float distance, bool wiredOnly, TrainRoute route, ref int index)` (new overload): at a joint it takes `route.Steps[index + 1]` when that is one of the ways on, else falls back to the points as set and sets `index = -1` (off route: the train re-plans).

### 5.3 Planning with routes (replaces `Plan`)

- **With a line:** the target is the line's next stop (§7). The train asks for a route from its front; if it is standing (Speed 0), also from its reversed front (`BogiePosition(Span)`), with `ReversePenalty` 5 tiles; it takes the cheaper. `Reversed` routes brake to a halt (as `reversePending` does today), reverse, then follow the route.
- Before Phase 7 the target is `Line.Stops[NextStop]` as today.
- **No route** either way: `NoRoute`, as today, re-planned when the network changes.
- **Without a line:** no target. The train follows the points as set, to an open end (shuttles) or round a loop, as today; `distanceToEnd` comes from walking that way (`TryDistanceToEnd` along the points as set).
- **When to plan:** network change (`Version`), leaving a stop, reversing, the line changing, the train going off route (`index == -1`), and in Phase 6 every 10 s while blocked.
- `TryDistanceTo` stays for tools and tests; the train no longer uses it.
- **Cost:** plans happen rarely, but a network change re-plans every train at once. If that ever shows in the profiler, spread re-plans over frames (at most 8 per frame) and keep driving on the old route meanwhile; don't do it up front.

---

## 6. Signals and safe movement

### 6.1 The signal placeable

- New category `VoxelPlaceableCategory.Signal` (append at the end) and Unity tag `Signal` (added in **Edit** mode by the menu).
- Prefabs `Prefabs/Placeables/Signal/Signal_Semaphore.prefab` and `Signal_SemaphoreOneWay.prefab`, made by *Create Sample Signals* (`Editor/Placement/VoxelSampleSignals.cs`, run by *Create Sample Trains*): edge slots, upright, land only, `RequiresTags = Track`, tag `Signal`, like `Stop_Sign`.
- **Model** (method B, boxes, 1 texel = 1/16 tile; pivot at the slot on the face, +Z facing the trains it governs):
  - Base 3 × 1 × 3 texels (Masonry); mast 1 × 26 × 1 (Steel, `VoxelProp_Mast` colours); finial 1 × 1 × 1 at the top.
  - Arm on a child `Arm` pivoting at the mast at y 23: 7 × 2 × 1 texels pointing to the track side (+X towards the track), red with a white band 1 texel wide 1 texel from the end. Horizontal = stop, rotated up 45° = clear.
  - Spectacle: a 2 × 2 × 1 plate at the arm's pivot with a lamp texel: red (emissive-looking, unlit colour) at stop, green at clear (swap the lamp child's material, or two lamp children).
  - The one-way variant adds a white arrow plate 3 × 1 × 1 at y 12 pointing the governed way.
  - Signals are not merged (only decorations are), so the arm can move.
- `Icon_Signal.png`, `Icon_SignalOneWay.png`, `Icon_Map.png`: 24 × 24, in `Tools/ArtGen/railroad_tracks.py`.

### 6.2 `TrackSignal`

`Rails/TrackSignal.cs` on both prefabs, like `TrackStop`:

- `bool oneWay` (serialized), `All`, `RegistryVersion`, `Attached`, `Position` (a `TrackPosition` whose **`Dir` is the governed direction**), `Aspect` (`Stop`, `Clear`), `HeldBy` (the train it was cleared for, or null).
- `Name`: "Signal N".
- `SetAspect(Aspect)` animates the arm: 0.6 s from 0° to 45° (or back), ease out, lamp switches at the halfway point. Uses `Update` only while moving.
- The network attaches signals after each rebuild, like stops (its own tile, within 0.75 tile), and sets `Dir` so that `Position.Forward` points along **minus the signal's +Z** projected on the track (it faces oncoming trains). A signal on a tile whose track piece has more than one route (switch, crossing) stays **unattached** with the warning "Not on a switch"; the tool refuses it there anyway.
- **The block boundary** is the attach point. Trains for that direction stop with the front bogie `SignalMargin` (0.75 tile) before it: the overhang of a vehicle beyond its bogie is 0.625 tile, so the coupler stops just short of the boundary.

### 6.3 Signals tool

`Rails/SignalTool.cs`, an `IRTSTool` like `TrainTool`: toolbar button `signal` ("Signals (I)", `Icon_Signal.png`), placed after Stops: **Rail, Stops, Signals, Engines | Objects | Brush**. Its row: **Signal** (1), **One-way signal** (2).

- The preview snaps to the track tile under the mouse and to its **side** edge slot nearest the mouse (never the front or back slots, which lie on the rails). It is rotated so that it governs the direction that has it on the right (§2); **R** flips it 180°. An arrow drawn on the track (`TrackOverlay`) shows the governed direction.
- Refused (red, with the reason): "Needs track" (as stops), "Not on a switch" (a multi-route piece on the tile), "Slot taken".
- Left click places, right click removes the signal under the mouse.
- Placing and removing go through `VoxelTerrain.PlaceObject` / `RemoveObject`, so the occupancy version changes and the network re-attaches.

### 6.4 Occupancy and reservations

`Rails/RailNetwork.Reservations.cs` (partial class of `RailNetwork`).

Two kinds of interval are kept, in the same structure:

- **Occupancy:** every train, always, from `Clearance` behind its rear bogie to `Clearance` ahead of its front, along its `occupied` path. Updated every tick. It blocks nothing by itself; signals look at it.
- **Reservations:** made only at signals (§6.5): the stretch a train has been cleared into.

- A reservation is an interval on a segment: `(TrainController train, float lo, float hi)`, `lo <= hi` in the segment's s. `Dictionary<Segment, List<Interval>>`; a train covers only a few segments, so lists stay short.
- **Conflict** (checked only when a train asks to pass a signal): an interval conflicts with another train's interval on the same segment when they come within `Clearance` (0.75 tile) of each other, and with **any** interval of another train on a route of the same piece whose bit is in this route's `conflicts` mask.
- API: `bool TryReserve(TrainController, IReadOnlyList<ReserveSpan>, out TrainController blocker)` (all or nothing), `void Release(TrainController, Segment, float lo, float hi)`, `void ReleaseAll(TrainController)`, `TrainController OwnerAt(Segment, float s)`, `bool IsReserved(GameObject piece)`, `int ReservationVersion`.
- Reserving a span on a route with `points >= 0` sets that piece's points (§4.2) as part of the same call.
- A network rebuild drops intervals on invalid segments. Intervals on surviving segments stay.

### 6.5 Passing signals

Trains drive as today (routed, §5) and ignore each other, except at signals:

1. **Approach.** When a **signal for the train's direction** is ahead on its route (or on the points as set, without a route) within braking distance + 1.5 tiles (braking distance v² / 2b), the train asks to pass it, 4 times a second until it may.
2. **The stretch** runs from the signal's boundary to the **next safe point**: the next signal for the train's direction, its target stop, or an open end, whichever comes first along the route. A signal with no safe point within 10,000 tiles (a loop with one signal) uses the way back round to the same signal.
3. **Clear** when no other train's occupancy or reservation conflicts with the stretch (§6.4). The train reserves it all at once (setting the points it needs), the signal goes to **Clear**, held by the train.
4. **Stop** otherwise: the train brakes to halt with its front bogie `SignalMargin` before the boundary (state **`WaitingAtSignal`**) and remembers the train in the way (`BlockedBy`).
5. **Release:** reserved track is freed as the rear bogie passes it plus `Clearance`. When the front passes the signal it cleared, the signal goes back to **Stop** (the arm drops behind the train).
6. **Drive:** the braking limit is the nearest of the halting target, the open end margin and, while waiting, the signal's stop point. Same braking curve as today: Speed ≤ √(2 b × distance).

Rules around it:

- A train **keeps its reservation** while standing, dwelling, stopped, without power or derailed (on the segments that still exist).
- Placing trains and adding cars don't check other trains: trains may still be placed on top of each other, as today. Deleting a train calls `ReleaseAll` and drops its occupancy.
- Reversing or re-planning releases the reservation ahead of the front; the train asks again at the next signal.
- **Without a line** a train obeys signals too, along the points as set.
- With the **engine stopped** the train keeps what it holds and asks for nothing.
- A train that enters a stretch from the side (track without a signal) just passes through, as anywhere else. Its occupancy still makes the signals into that stretch show Stop.

### 6.6 Deadlocks

- Signals can still wait on each other: train A holds a stretch and waits at a signal into the stretch train B holds, while B waits for A's. Once a second, `RailNetwork` follows the `BlockedBy` links of waiting trains; a cycle means a deadlock.
- A train in a deadlock, or waiting at a signal more than 20 s, **re-plans with `AvoidBusy`** and with the blockers' held track `Forbidden`. If it finds another route, it releases its reservation ahead of the front and takes the new route.
- Otherwise it shows the red **!** with "Waiting for Train N" (both trains of a deadlock do). `HasWarning` includes this.
- **As built (2026-12-01):** a ring of trains that all wait for the train *ahead of them going the same way* (a loop with as many blocks as trains, e.g. two trains on an oval with two signals) is not a deadlock: the trains are **released together**. Each reserves its stretch ignoring the train it waits for and then follows that train, keeping its front bogie `FollowGap` (0.5 tile) short of the other's occupancy, until the other is out of reach ahead. A train stopped behind the one it follows counts as waiting for it, so longer rings are found too. Head-on waits are still deadlocks.

### 6.7 States and UI text

Append to `TrainState`: **`WaitingAtSignal`**. `RailScreens.StateText`: "At signal", and "Waiting for Train N" once it is a warning (§6.6).

### 6.8 Worked examples (these become self-tests)

- **Two trains on a signal-free oval:** they pass through each other, as today; neither ever waits.
- **An oval with 4 signals:** two trains run round it, never in the same block at once; their nearest bogies stay at least 1.2 tiles apart.
- **Single line with one passing loop, signals at both loop exits facing outwards and at both loop entries:** trains from both ends meet at the loop; the first to reach its signal gets the single track, the other waits in the loop's other track.
- **Junction with signals on its approaches:** two trains whose routes share only the switch piece go through one after the other; with a crossover, two trains on the two straights pass at the same time (routes 0 and 1 don't conflict).
- **Head-on without signals:** they pass through each other.

---

## 7. Lines

### 7.1 Data

`Rails/RailLines.cs`:

```csharp
public enum LineKind { Loop, BackAndForth }          // saved as numbers: add at the end

[Serializable] public class LineStop
{
    public TrackStop Stop;      // Phase 10: or a TrackStation
    public float Dwell = -1f;   // seconds; -1 = the stop's own
    public bool Pass;           // routed through, not stopped at
}

[Serializable] public class TrainLine
{
    public int Id;              // unique, never reused in a session (for saving later)
    public string Name;
    public Color Color;
    public LineKind Kind;
    public List<LineStop> Stops = new List<LineStop>();
    public int Version;         // goes up on every edit
}
```

- `RailLines` keeps its list and gains `Changed` (event) and `Version`. New and changed API: `Create(string name = null)`, `Rename`, `SetColor`, `SetKind`, `AddStop(line, stop, index = -1)`, `RemoveStopAt`, `MoveStop(line, from, to)`, `SetDwell`, `SetPass`, `Assign(train, line)` (null = no line), `Trains(line)` (list), `Remove(line)` (as today: its trains go back to shuttling).
- **Lines are no longer removed when their last train goes** (`RemoveIfUnused` is deleted, along with its calls in `RailLines.DeleteTrain` and `TrainTool`).
- Colours: 12 in the palette (today's 6 plus pink, lime, brown, navy, teal, grey); the Line window can pick any of them.
- `TrackStop` gets `StableKey`: its world column and slot (`Vector3Int(x, z, slot)`), for saving later. `TrackSignal` too.

### 7.2 Service order

`TrainController` keeps `NextStop` and, for back-and-forth, `StopStep` (+1 / -1):

- **Loop:** after the last stop, the first.
- **Back and forth:** at either end the step flips, so A B C B A B C ... A line of two stops is the same either way.
- Unusable stops (no track) are skipped, as today. A line with no usable stop: shuttle with the warning, as today.

### 7.3 Legs and pass stops

- A **leg** runs from the train's position to the next **halting** line stop. Pass stops between are **waypoints**: the route is planned stop to stop through each of them in order (each part continues in the direction the last part arrived, with no reversing at a waypoint), and the parts are joined into one `TrainRoute`. The train doesn't brake for a waypoint.
- `NextStop` moves on as the front passes each waypoint (the route knows where they are).

### 7.4 Line routes (for the window and the map)

`RailLines.GetLegs(line)` returns, per stop i, the route from stop i to stop i + 1 in service order (one full cycle; for back-and-forth, out and back):

- The first leg tries both directions from its stop and takes the shorter. Each later leg starts in the direction the last one arrived, or reversed (with the reverse penalty) because trains may reverse at halting stops; not at pass stops.
- Cached per line, keyed by (line `Version`, network `Version`). The reservation state is ignored (these show the usual route, not today's).
- A leg without a route is marked `NoRoute`: the Line window shows it in red, and the map draws a dashed red straight line between the two stops.

---

## 8. Line window and the lists

### 8.1 Lines list (`LineListWindow`)

- Columns: swatch, Name, Type (Loop / Back and forth), Stops, Trains, **Open**, **Delete**.
- A **New line** button above the list: makes "Line N" and opens its Line window, in stop-picking mode at once.
- A red "!" after the name when any leg has no route.

### 8.2 Line window (`LineWindow`)

`Rails/UI/LineWindow.cs`, 720 × 510, opened from the Lines list (**Back** returns there), from a train window's line button, or by **clicking a line ribbon** on the map with no tool on (§9).

```
+-- Line 2 ------------------------------------------ [Back] [X] -+
| Name [Line 2_____________]  Colour [■][■][■][■][■][■] ... (12)  |
| Service ( Loop | Back and forth )                               |
| STOPS                              | TRAINS (2)                  |
|  1 ■ Stop 3     3 s  [ ] pass ▲▼ x |  Train 1  Driving  [Open] x |
|  │ 12.5 tiles                      |  Train 4  At stop  [Open] x |
|  2 ■ Stop 5     5 s  [x] pass ▲▼ x |                             |
|  │ No route (red)                  | [Assign train]              |
|  3 ■ Stop 8     3 s  [ ] pass ▲▼ x |                             |
| [Add stops]                        |                             |
| Round trip 48.2 tiles, about 22 s driving at 3 tiles/s           |
|                                                   [Delete line] |
+-----------------------------------------------------------------+
```

- **Name:** a uGUI `InputField` built in the `RTSUISkin` style (sunken well, the toolbar font). While it has focus, tool keys must not fire: check `EventSystem.current.currentSelectedGameObject` holds no `InputField` in `RTSTools` key handling (one helper, `RTSTools.TypingInUI`, used by every tool's key reads).
- **Colour:** 12 swatch buttons; the line's colour is outlined.
- **Service:** two text buttons acting as a toggle.
- **Stops list** (scrolling): number, swatch, stop name, dwell (a small `InputField`, seconds, empty = the stop's own), **pass** toggle (the first stop can't be pass), ▲ ▼ move, × remove. Between rows, the leg's length, or "No route" in red.
- **Add stops:** the window closes and a banner appears at the top of the screen: "Line 2: click stops to add them. Right click takes the last back. Enter or Esc when done." It is a small tool, `LineStopPicker : IRTSTool` (no toolbar button), with the pick code of today's Line mode (stops within 1 tile of the clicked ground, numbered labels in the line's colour). Enter or Esc ends it and reopens the window.
- **Trains** (scrolling): name, state, **Open** (train window, Back returns to this line), × (unassign; the train shuttles).
- **Assign train:** the right column turns into a list of all other trains (their current line in brackets); clicking one assigns it (`RailLines.Assign`), **Cancel** goes back.
- **Footer:** round trip length (sum of legs) and the time at the line's slowest assigned engine's Max Speed, without dwells or acceleration, labelled "about".
- **Delete line:** confirm button, `RailLines.Remove`, back to the list.
- Refreshes 4 times a second like the other windows; rows rebuild when the line's `Version` changes.

### 8.3 Train window changes

- The status row's line becomes a button: **[■ Line 2 ▸]** opens the Line window; "No line" is plain text.
- A **Line...** text button next to it opens a picker (the content area turns into a list: "No line", then every line) to assign or unassign.

### 8.4 `RailScreens` changes

- Manages the Line window too (one window at a time). `OpenLine(TrainLine line, RTSWindow backTo = null)`.
- World click order with no tool on: a train → its window; else a line ribbon under the mouse while the map is on → its Line window; else a switch → flip it.
- Side bar: **Trains**, **Lines**, **Map** (toggle, `Icon_Map.png`, key **M**).

### 8.5 Retiring Line mode

When the Line window, the picker and the assign list work (end of Phase 8), remove Line mode from the Engines tool: the Engines row lists only engines, and "Line" (key n + 1) goes. RailSystem.md §2 and §9 change with it.

---

## 9. Line map

`Rails/LineOverlay.cs` on the World (added by *Create Sample Trains*). It draws with its own `TrackOverlay` (the on-top shader), so routes show through hills: useful from the RTS camera.

**What it draws:**

| When | Shows |
|---|---|
| Map on (M) | Every line's legs as ribbons, 0.16 tile wide, 0.25 tile above the rails, in the line's colour. Stops as filled squares with the line's number labels. Signals as small dots: red at Stop, green at Clear. |
| A Line window open | That line at full width and opacity, the others at 30 % opacity (or only that line, with the map off). |
| A train window open | The train's route ahead to its next halting stop in its line's colour (white without a line), dashed; its reserved span as a solid white ribbon. |

- **Shared track:** where k lines use the same segment, their ribbons sit side by side: offset (i − (k − 1) / 2) × 0.18 tile to the right of the centreline, in line order. Work this out per segment from the cached legs.
- **Direction:** small chevrons every 4 tiles along a ribbon, pointing the way trains run (back-and-forth lines get none).
- **Caching:** the ribbon geometry is a mesh per line, rebuilt only when that line's legs change (line `Version`, network `Version`). Each frame only the meshes are drawn; signals, the train route and the reservation are small and drawn live.
- **Picking a ribbon:** for the world click (§8.4), the segment under the mouse (`PickSegment`) and the lines whose legs use it; if more than one, the one whose offset is nearest the mouse.
- Labels (stop names) are IMGUI like the Line mode labels, hidden where a window covers them (`RTSWindow.CoversScreenPoint`), and only for stops within 40 tiles of the camera's focus, to keep the screen readable.

---

## 10. Stations (recommended)

A line stop on a single platform is a bottleneck once several trains run; with signals and passing loops, the natural next step is a station with several platforms.

- `Rails/TrackStation.cs`: a plain class held by `RailLines` (no GameObject): `Id`, `Name`, `Platforms` (list of `TrackStop`). Made by **joining** stops.
- **Stop window** (`Rails/UI/StopWindow.cs`, small, 420 × 260): opened by clicking a stop sign with no tool on. Name (`InputField`), dwell, the station it belongs to, **Join station...** (pick another stop in the world; both end up in one station), **Leave station**.
- `LineStop` gets `Station` (when set, `Stop` is ignored). A leg to a station asks the router for **each** platform with `AvoidBusy` and takes the cheapest: the train goes to a free platform.
- The map draws a station as one bar across its platforms with one name.
- A station's name defaults to its first stop's.

---

## 11. Speed limits

- `TrackRoute.speedLimit` (tiles per second, 0 = none), set by the menu: CurveRight / CurveLeft radius 2.5: 2.0; radius 3.5: 2.5; switch, junction and crossover diverging routes: 1.5; others none.
- The train looks ahead along its route (or the points as set) to its braking distance plus one segment and keeps Speed ≤ √(limit² + 2 b × distance to the limited segment), and ≤ the limit while any bogie is on it.
- The router adds time instead of only length: cost = length × (MaxSpeed / min(limit, MaxSpeed)).
- Mass and power changing acceleration stay out (they belong with cargo, RailUI.md §12).

---

## 12. Phases

Each phase is a self-contained job for one session. Give it this document, the phase number and the files named under "Read". Every phase ends with: the self-test all green (old checks included), its Unity check done, and the "As built" notes of §15 filled in. A phase doesn't start before the one it depends on is accepted.

| Phase | Content | Depends on |
|---|---|---|
| 1 | Multi-route groundwork | - |
| 2 | Switch, junction, crossing and crossover pieces | 1 |
| 3 | Junctions, points and the occupied path | 2 |
| 4 | Router and routed driving | 3 |
| 5 | Signals: placeable, tool, attachment, semaphore | 4 |
| 6 | Reservations, movement authority, deadlocks | 5 |
| 7 | Line data, service order, legs | 4 (6 for busy-aware tests) |
| 8 | Line window, lists, assigning, retiring Line mode | 7 |
| 9 | Line map | 8 (6 for the reservation view) |
| 10 | Stations | 6, 8 |
| 11 | Speed limits | 4 |
| 12 | Docs pass | all built ones |

**Self-test organisation.** `RailSelfTest` becomes `static partial class`; new checks go in `Editor/Placement/RailSelfTest.Network.cs` (Phases 1-6) and `RailSelfTest.Lines.cs` (Phases 7-10), each with its own `RunNetworkChecks()` / `RunLineChecks()` called from `Run()` inside the temporary scene. Shared helpers (`TestWorld`, `Load`, `AddCars`) stay in the main file; add `TestWorld.PlaceTrain(string enginePrefab, Vector2Int column, bool headingPlusZ, int cars)` and `Simulate(TestWorld, float seconds, float dt = 0.02f, Func<string> invariant = null)`, which ticks every train (`TrainController.Tick`) and the network's reservation and signal updates, and returns the first invariant failure.

**Invariant `NoOverlap`** (used from Phase 6): for every pair of trains, every bogie of one is at least 1.2 tiles (XZ) from every bogie of the other, and no two trains hold conflicting intervals.

### Phase 1. Multi-route groundwork

Read: §1 R3-R6, §3.2-3.3; `TrackPath.cs`, `TrackPiece.cs`, `TrackSnap.cs`, `TrackPlacement.cs`, `TrackStructures.cs`, `TrackMeshBuilder.cs`, `Editor/Placement/VoxelSampleTracks.cs`.

Steps:
1. `CurveLeftPath`, `SCurvePath`, `TransformedPath`; append `CurveLeft`, `SCurve` to `TrackPathKind`; `TrackPaths.Create` handles them (with `lateral`); `TrackPaths.IsCurve`.
2. `TrackRoute` fields `turn`, `shift`, `lateral`, `points`, `conflicts` (defaults keep every existing piece unchanged); `TrackPiece.CreatePath` uses them; `TrackPiece.HasPoints`.
3. Footprints: `ComputeFootprint` / `ComputeFineFootprint` take all routes (union). A `SaveMulti(...)` in `VoxelSampleTracks` for pieces with several routes; it computes `conflicts` from per-route fine footprints.
4. `TrackSnap.Joints`: key a candidate by **all** its end keys, sorted.
5. `TrackStructures`: piers, abutments, embankments, portals and masts from route 0 only; decks and wires per route. Replace `== CurveRight` tests with `IsCurve` and the side sign per kind.
6. `TrackPlacement`: rule "Switches go on the ground" for pieces with `HasPoints` or more than one route (every footprint tile Ground or Cut).
7. `TrackMeshBuilder.Segments` handles the new kinds (by length, like curves).

Self-tests (new):
- `Paths: CurveLeft mirrors CurveRight` (positions mirrored in x within 1e-4 at 50 samples; end point (-2.5, 2), heading -X).
- `Paths: S-curve ends, tangents and length` (end (±1, 3.5) heading +Z; length 4.1647 ± 1e-3; heading continuous: no jump over 2° between samples 1/64 tile apart; midpoint at (±0.5, 1.5)).
- `Paths: TransformedPath turns and shifts` (crossing route 1 from (-0.5, 0) to (0.5, 0)).
- `Snap: candidates of a 3-ended test piece are counted once each` (build a `TrackPiece` in code with the Switch_R data; 3 candidates for an open end, all distinct).
- All existing checks unchanged and passing; the sample pieces' meshes unchanged (vertex counts and bounds, as TrackBuilding.md §12.2 step 5 did).

Unity check: *Create Sample Track Pieces* runs without warnings; existing pieces look and place as before; a train runs an oval.

### Phase 2. The switch pieces

Read: §3; `VoxelSampleTracks.cs`, `TrackMeshBuilder.cs`, `TrackTool.cs`, `Tools/ArtGen/railroad_tracks.py`, ContentPipeline.md §5.2 and §6.

Steps:
1. The 7 prefabs of §3.1 with their `TrackPiece` data (via `SaveMulti`), footprints and meshes (§3.4: lowered bed for routes 1+, shared sleepers, `Points_Normal` / `Points_Reverse` children, switch stand and target).
2. `TrackSwitchView` (§3.5) on the prefabs with points; `VoxelTerrain.PointsFlag`, `SetPointsReversed`, `PointsChanged` (§3.3).
3. Icons (right-hand and mirrored) in `railroad_tracks.py`; run it; check the PNGs.
4. `TrackTool`: 9-piece row, `leftPieces`, **F** with its PlayerPrefs setting, the family icon follows the hand.
5. Add the new pieces to the self-test's `SamplePieces` and its expected candidate counts. Candidates with the same set of joints count once, so a symmetric piece gives fewer: switch 3, junction 3, crossing 1 (all four ways are the same piece), crossover 2 (a crossover turned 180° is itself). Check these by hand if the test disagrees; the dedup is right when the merged candidates are physically the same placement.
6. Content register (ContentPipeline.md §9): the new pieces and icons.

Self-tests:
- `Switch pieces: joint keys and axes for every piece and rotation` (extend `TestJointKeys`' table with the ends of §3.1 for all 4 rotations).
- `Passing loop: two switches and two longs, no open sides but the two toes` (the layout of §3.1: open sides 2, joints 6).
- `Crossover joins two parallel lines` (two parallel runs of `Track_Long` with a crossover between: open sides 4, the S route's ends on both lines).
- `Crossing: four joints, two segments, no shared joint`.
- `Switches refuse raised and tunnel tiles` ("Switches go on the ground" over the valley and in the hill of `Landscape`).
- `Points flag is kept and doesn't rebuild the network` (`SetPointsReversed` flips the flag, network `Version` unchanged, view child switched).

Unity check: lay a passing loop, a junction, a crossing and a crossover by hand with snapping (G) and F; all joints green in the gizmos; the points children and target colour change when the flag is set from the Inspector or a debug call. Screenshot each piece for the thread.

### Phase 3. Junctions, points and the occupied path

Read: §4; `RailNetwork.cs`, `TrainController.cs` (all of it), `RailScreens.cs`.

Steps:
1. `Junction`, `Junctions`, `TryGetJunction`, `GetNextAll`; `Next` follows the points (§4.1).
2. `SetPoints`, `TryFlipPoints` (never refuses yet); a train stepping onto a route sets that piece's points.
3. `TrainController.occupied` and the bogie positions from it (§4.3), in `Init`, moving, `Reverse`, re-attaching and adding / removing cars. Keep the static `BogiePosition` for previews.
4. World click flips a switch (§4.2), with the label.

Self-tests:
- `Junction: Next follows the points` (on a passing loop: normal → straight, reverse → diverging, both toes).
- `Points survive a rebuild` (flip, place an unrelated piece elsewhere, flag and choice unchanged).
- `Cars stay on the branch they came from` (a train of 3 cars drives from the loop's diverging track through the toe onto the single line, the points set back to normal meanwhile: every bogie stays within 0.001 tile of the track it really occupies, and the rear cars come out of the diverging track; with today's backwards walk this fails).
- `Push-pull through a switch` (the same train reverses after the toe and drives back into the diverging track it came from, the points following its occupied path).
- `Trailing move sets the points` (a train enters a switch from the diverging heel with the points normal; afterwards they read reverse).

Unity check: a train on a shuttle line through a passing loop: flip the points by clicking; it takes the set track each time; cars never jump.

### Phase 4. Router and routed driving

Read: §5; `RailNetwork.cs`, `TrainController.cs`, `RailLines.cs`.

Steps:
1. `RailRouter`, `RouteRequest`, `TrainRoute` (§5.1-5.2), `network.Router`.
2. `Advance` overload following a route (§5.2).
3. `TrainController.Plan` with routes (§5.3): forward and reversed requests, `Reversed` handling, off-route re-plan, no-line behaviour unchanged.
4. Gizmos: the magenta target line becomes the route polyline.

Self-tests:
- `Router: shortest of two loop tracks` (a passing loop with one track 2 tiles longer via a detour: picks the shorter; with that track `Forbidden`, picks the other).
- `Router: through a junction to the branch` (stop on the branch: route length equals the sum of its segments ± 1e-3, and the train arrives with its front bogie within 0.01 tile).
- `Router: reversing start when the stop is behind` (route `Reversed`, train reverses once and arrives).
- `Router: electric trains avoid unwired branches` (branch unwired: `NoRoute` for the E60, a route for the diesel).
- `Router: no route across a gap` (`NoRoute`; laying the missing piece makes the train drive).
- `Router: 2,000 segments in under 5 ms` (100 passing loops in a row, end to end; median of 5 runs, logged).
- `Stops and lines: a 3-stop line through switches is served in order` (Tick-simulated; arrival order A, B, C, A; first stop-and-line coverage the self-test has had).

Unity check: two lines sharing a passing loop and a branch, each with one train: both trains find their stops through the switches; the points move ahead of them.

### Phase 5. Signals

Read: §6.1-6.3; `TrackStop.cs`, `RailNetwork.AttachStops`, `TrainTool.cs` (as the model for a tool), `Editor/Placement/VoxelSampleTrains.cs` (`SaveStopSign`, `SetUpStopPlacer`), ContentPipeline.md §5.3.

Steps:
1. Category `Signal`, tag `Signal` (Edit mode), *Create Sample Signals* with both prefabs (§6.1) and icons.
2. `TrackSignal` (§6.2) with attachment and direction in the network; the arm animation.
3. `SignalTool` (§6.3), toolbar order Rail, Stops, Signals, Engines; key I; `RTSTools` registration.
4. The router honours one-way signals (§5.1).
5. Gizmos: signals as small arrows in their direction (red / green).

Self-tests:
- `Signals attach with the right direction` (on a straight running +Z, a signal on the east side governs +Z; turned 180° it governs -Z; on the west side the default governs -Z).
- `Signals refuse switches` (on a switch tile: unattached; the tool's check says "Not on a switch").
- `One-way signal: the router won't pass it backwards` (a loop with a one-way signal: a stop behind it is reached only the long way round).
- `Signal arm: clear and stop poses` (`SetAspect(Clear)`, advance its animation to the end: arm at 45° ± 0.5°; back to 0°).

Unity check: place signals with I, flip with R, remove with right click; the arrow and the model agree; a one-way signal sends a train the long way.

### Phase 6. Occupancy, reservations and passing signals

Read: §6.4-6.8; `TrainController.cs`, `RailNetwork.cs`, the Phase 3 and 4 code, `TrainTool.cs` (placement), `RailLines.DeleteTrain`.

Steps:
1. `RailNetwork.Reservations.cs` (§6.4).
2. Passing signals in `TrainController` (§6.5), probably as a partial `TrainController.Signals.cs`; signal aspects; the braking limit at a signal at Stop.
3. Deleting and re-planning with reservations (§6.5 rules).
4. Deadlock check and busy re-planning (§6.6); the new state and text (§6.7); `HasWarning`.
5. Points can't be flipped under a reservation ("Switch is in use by Train N").

Self-tests (all Tick-simulated; `NoOverlap` only where signals guard all the track the trains use):
- `Without signals trains still pass through each other` (two trains head-on on a line and two on an oval, 120 s: no train ever waits or slows for another).
- `Oval with 4 signals keeps two trains apart` (300 s, `NoOverlap`; both keep moving: each covers at least 300 tiles).
- `Signalled single line with a passing loop: opposing trains cross` (two lines A↔B across the loop; 600 s; each train completes at least 3 round trips; `NoOverlap` throughout).
- `A train standing in a block holds its signal at Stop` (a train placed inside a signalled stretch without a reservation: the signal into it stays at Stop until it leaves).
- `Deadlock at signals is flagged` (two trains each holding the stretch the other wants: both report `BlockedBy` the other and `HasWarning` after 20 s).
- `Crossover: parallel trains pass together` (signals before the crossover on both tracks; both straights used at the same moment at least once; never the S route while either straight is held).
- `Crossing: one train at a time` (signals before the crossing on all four approaches; two trains on crossing lines; never both inside the crossing's piece).
- `Deleting a train frees its track` (all intervals gone; a waiting train moves within 2 s).
- `Derailed train keeps its track` (remove a piece under a train in a signalled stretch; another train waits at the signal into it).
- `Flipping held points is refused`.

Unity check: 4 trains on 2 lines over a double track with crossovers, a single-track branch with a passing loop and signals: 10 minutes without overlaps inside signalled track and without stuck trains; signal arms rise and drop with the trains. Record the median frame time with and without the 4 trains (should differ by under 1 ms).

### Phase 7. Line data, service order and legs

Read: §7; `RailLines.cs`, `TrainController.cs` (`FindUsableStop`, `SelectFollowingStop`, `Plan`), `TrainTool.cs` (Line mode), `LineListWindow.cs`, `TrainWindow.cs` (where lines are shown).

Steps:
1. `LineKind`, `LineStop`, the new `TrainLine` fields, 12 colours, ids, `Version`, `Changed`; the `RailLines` API of §7.1. Keep Line mode working on the new data (it creates a line with plain `LineStop`s).
2. Remove `RemoveIfUnused` and its calls; lines live until deleted.
3. Service order (§7.2) and pass stops as waypoints (§7.3) in the train.
4. `GetLegs` with the cache (§7.4).
5. `StableKey` on stops and signals.

Self-tests:
- `Line: back and forth serves A B C B A` (arrival order over 2 cycles).
- `Line: pass stop is passed at speed` (speed at the pass stop ≥ 90 % of Max Speed on a straight approach; it never dwells there).
- `Line: dwell override` (5 s at the stop with the override, the stop's own 3 s at the others ± one tick).
- `Line: legs and their lengths` (a 3-stop loop: 3 legs, their sum equals the oval length ± 0.01; a gap gives one `NoRoute` leg).
- `Line: survives its last train` (delete the train: the line stays; `Remove` sends a train back to shuttling).
- `Line: edits bump the version and re-plan trains` (`MoveStop` changes the next target of a running train).

Unity check: a back-and-forth line on a dead-end branch serves the middle stop both ways (the old known limit is gone).

### Phase 8. Line window and assigning

Read: §8; `RTSWindow.cs`, `RTSUISkin.cs`, `RailScreens.cs`, `LineListWindow.cs`, `TrainWindow.cs`, `TrainTool.cs`, RailUI.md §7-8 and §11.

Steps:
1. `RTSUISkin.InputField(...)` and `RTSTools.TypingInUI` (every tool's key reads check it).
2. `LineWindow` (§8.2) with the stop list, pass and dwell editing, moving and removing stops, the trains column and the assign list.
3. `LineStopPicker` (the stop-picking tool with its banner).
4. Lines list: Type column, Open, New line, the "!" (§8.1). Train window: line button and picker (§8.3). `RailScreens`: Line window, `OpenLine`, Back chains (§8.4).
5. Remove Line mode from the Engines tool (§8.5); update RailSystem.md §2 and §9.

Self-tests: UI is checked in Unity, not in the self-test; add only `Line window model: add, move, remove, assign` that drives the same `RailLines` calls the window makes through a `LineWindow` built in the test scene with `Build(new RTSUISkin())`, if that works without a camera; otherwise skip it and say so in §15.

Unity check (simulated clicks are fine, as in RailUI.md's checks): New line → pick 3 stops → Enter → the window lists them with leg lengths; rename it while pressing T, Y and I in the name field (no tool switches on); reorder, set a pass stop and a dwell; assign two trains from the list; open a train from the line and come back with Back; unassign; delete the line. The Engines row no longer has Line.

### Phase 9. Line map

Read: §9; `TrackOverlay.cs`, `Shaders/TrackOverlay.shader`, `RailScreens.cs`, `RTSSideBar.cs`, the Phase 7 legs.

Steps:
1. `LineOverlay` with cached per-line meshes, side-by-side offsets, chevrons and stop markers.
2. The Map side button and M; the line-window and train-window views (route ahead, reserved span); signal dots.
3. Ribbon picking for the world click (§8.4).

Self-tests:
- `Map: shared segments get side-by-side offsets` (two lines over one straight: offsets -0.09 and +0.09 tile).
- `Map: meshes rebuild only on change` (a counter: no rebuilds over 100 frames without edits; one after `AddStop`).

Unity check: 3 lines, 2 sharing track: ribbons side by side, chevrons the right way, labels readable; clicking a ribbon opens its line; with a train window open its dashed route and white held track show and move with it. Screenshots for the thread. Frame time with the map on vs off (should differ by under 0.5 ms).

### Phase 10. Stations

Read: §10; `TrackStop.cs`, `RailLines.cs`, `RailRouter`, `LineWindow.cs`, `RailScreens.cs`.

Steps: `TrackStation`, joining and leaving; `StopWindow` opened by clicking a stop; `LineStop.Station`; per-platform routing with `AvoidBusy`; the map's station bar; the Line window shows station names.

Self-tests:
- `Station: the free platform is chosen` (2 platforms on the two tracks of a passing loop, 2 trains on one line: they use different platforms when both are in the station).
- `Station: join and leave` (names and platform counts).

Unity check: a terminal with 3 platforms and 3 trains on one line; no train waits outside while a platform is free.

### Phase 11. Speed limits

Read: §11; `TrainController.cs` (driving), `RailRouter`.

Self-tests:
- `Speed limit on the small curve` (a train entering a 2.5 curve is at or below 2.0 tiles/s while any bogie is on it, and has braked before it, not inside it).
- `Router prefers the faster route at equal length` (two equal-length routes, one through a diverging switch route: takes the other).

Unity check: trains visibly slow for curves and diverging switches; round-trip times in the Line window footer use the limits.

### Phase 12. Docs pass

Update RailSystem.md (its §2 controls, §5 network, §6 trains, §8 lines, §9 tools, §10 files, §11 tests, §12 later steps), Tracks.md (new pieces), VoxelTerrain.md §9 (toolbar and side bar), ContentPipeline.md §9 (register), and this document's §15. Keep screenshots in `docs/screenshots/` (network_*.png).

---

## 13. Railroad systems not covered yet: recommendations

Ordered by what they add to the game against their cost. "This pass" means it is in §10-11 above.

| System | What it is | Recommendation |
|---|---|---|
| **Saving** | Track, stops, signals, trains, cars, lines and stations built in Play mode survive a restart. | **Next, right after this pass.** Nothing a player builds lasts today; every later system adds more to lose. Its own spec: a save file per world with placed rail objects (or *Save Blocks* extended), trains by consist and position, lines and stations by stable keys (§7.1). |
| **Stations and platforms** | Stops grouped into stations; trains take a free platform. | **This pass, Phase 10.** It is what makes signals and passing loops pay off. |
| **Speed limits** | Slower on tight curves and diverging switches. | **This pass, Phase 11** (Kubos agreed 2026-11-29). Cheap once routes exist; makes wide curves and good junctions worth building. |
| **Depots** | Where trains are bought, stored and changed; cars added only there. | **After saving.** Fixes the "front jumps when adding a car while pushing" limit and gives trains a home to return to. Needs a building placeable (ContentPipeline.md §5.3). |
| **Cargo and economy** | Industries and towns that produce and accept cargo; loading at stations; money, costs and income. | **The main game loop; after depots.** The cars already have cargo types and capacities. Needs its own design thread: what produces what, prices, running costs. |
| **Orders and timetables** | Wait for a full load, leave at intervals, keep trains on a line evenly spaced. | **With cargo.** "Even spacing" (hold a train at the first stop until the gap to the one ahead is round trip / train count) could come earlier as a line option. |
| **Mass, power and length in driving** | Acceleration from kW per tonne, braking from mass, heavier trains slower on ramps. | **With cargo** (loaded trains are when it matters), as RailUI.md §12 already says. |
| **More engines per train, reordering cars** | Double heading, engines at both ends. | Later, with depots. |
| **Light signals, pre-signals, distant signals** | Other signal looks and kinds. | Light signals as a second model any time (same `TrackSignal`). Pre-signals aren't needed with path signalling. A distant signal (caution arm) is pure looks: optional. |
| **Level crossings** | Rail crossing roads. | Only once roads exist. Not now. |
| **Turntables, wyes, run-arounds** | Turning engines round. | Not needed: push-pull already reverses trains. A turntable could be a depot decoration later. |
| **Shunting and yards** | Splitting and joining trains, sorting cars. | Niche for a sim of this scale. Not planned. |
| **Breakdowns and maintenance** | Trains break down, track wears out. | Mostly annoying in a sandbox. If ever, as an option, after the economy. |
| **Crashes** | Trains colliding. | No. Away from signals trains pass through each other. |
| **Trains kept apart everywhere** | A moving block: every train stops short of the one ahead, signals or not. | Later, as an option (Kubos chose pass-through for now). The occupancy intervals of §6.4 are what it would build on. |
| **Manual driving** | The player drives one train. | Optional, later (already on RailSystem.md §12). It would need a "manual" train to respect reservations too. |
| **Play-mode undo, drag-to-build** | Quality of life for building. | Undo after saving (they share the data). Drag-to-lay was declined (2026-11-28). |
| **Sound and night lights** | Horns, bells, wheel noise, signal lamps at night. | Polish, any time after this pass. |

---

## 14. Decisions on the open questions (Kubos, 2026-11-29)

| # | Question | Answer | Used in |
|---|---|---|---|
| Q1 | Which side does a signal stand on for the trains it governs? | Not country-specific: right-hand as the tool's default, R flips any signal. | 5 |
| Q2 | Without signals, should trains wait for each other or pass through? | **Pass through, for now.** Only signals keep trains apart (§6). | 6 |
| Q3 | Should a line stay when its last train is deleted? | **Yes.** Lines are independent; trains are assigned to existing lines. | 7, 8 |
| Q4 | Remove the Engines tool's Line mode once the Line window works? | **Yes**, lines are made only in the Line window. | 8 |
| Q5 | Switch set and where it goes. | The four families, **flat ground only**. | 2 |
| Q6 | Stations and speed limits in this pass? | **Speed limits: yes** (Phase 11). Stations: not answered; kept as recommended (Phase 10), confirm before that phase. | 10, 11 |
| Q7 | Semaphores only, or light signals too? | Not answered; semaphores now, lights later as a second model. | 5 |

## 15. As built

(Filled in by each implementing phase: what differs from the spec and why, and the results of its self-tests and Unity check.)

| Phase | Date | Differences | Self-test | Unity check |
|---|---|---|---|---|
| 1 | 2026-11-29 | `TrackRoute.points` is stored as `pointsSetting` = points + 1 (0 any, 1 normal, 2 reverse) behind a `Points` property, because prefabs saved before the field existed deserialize it as 0, which would have read as "normal". `TrackRoute.Plain(...)` makes a plain route. `TrackPiece.CreatePath(route, ends)` (static) lets the menu build paths before the piece exists; `TrackPiece.Conflicts(a, b)`; `RailNetwork.GetSegment(instance, route)`. `TrackPlacement.IsSwitch(prefab)` (points or 2+ routes) drives "Switches go on the ground". Structures: decks, piers, abutments and embankments stay route 0 only (switches are ground-only, so other routes would never have any); wires are built for every route, and poles for route 0 and for routes that don't conflict with it (the crossover's parallel straight); route 0's poles go on the side away from the diverging routes. S-curves are swept 8 steps per tile. | 31 / 31 (5 new: CurveLeft mirror, S-curve, TransformedPath, 3-ended snap, sample meshes and footprints unchanged against a snapshot taken before the change) | *Create Sample Track Pieces* ran without warnings and rebuilt every piece with the same meshes (the snapshot check). No visible change, so no Play check of its own; the oval train checks of the self-test pass. |
| 2 | 2026-11-29 | Pieces in `VoxelSampleTracks.Switches.cs` (`SaveMulti`, `SwitchData` / `JunctionData` / `CrossingData` / `CrossoverData`). Sleepers of a route are shared (skipped) within 6 texels of **any earlier** route's centreline, not only route 0's, so the crossover's second toe shares too; the crossing's rule falls out of the same test. Points rails: every route with points puts the 1.5 tiles next to each **toe** (an end two routes with points share) into `Points_Normal` / `Points_Reverse`, so the crossover's straights and S-route each have points at both toes. The switch stand (3 × 4 × 3 texels, post, 3 × 3 target) sits on the toe tile 9 texels from the centreline, which is just over the tile edge. Targets are one mesh shown twice, `Target_Normal` (green) and `Target_Reverse` (yellow) children; stand and target materials are plain URP Lit in `Track/Structures/Materials`. `TrackSwitchView` is `[ExecuteAlways]` so points also show outside Play mode. `VoxelTerrain.IsPointsReversed`. Footprints as computed from the beds: Switch_R 7 tiles (its toe tile doesn't reach x 1), Junction 7 + (0, 2) as specified, Crossover 8. Icons: a new `thin_tracks_icon` helper; the existing icons were not regenerated (the script's output differs from the committed PNGs). The snap test also tries every piece at ground level (2), switches only there. | 37 / 37 (6 new + snap candidates for the 7 pieces: switch 3, junction 3, crossing 1, crossover 2) | *Create Sample Track Pieces* runs without warnings. In Play mode, pieces laid from a script (passing loop, junction, crossing with four straights, crossover between two pairs of longs) show their rails, shared sleepers, stands and targets; the reversed lower switch and crossover show the diverging rails and yellow targets (`docs/screenshots/network_switch_pieces.png`, `network_switch_closeup.png`). Hand-laying with G and F, and the gizmo joints, are for Kubos to try. |
| 3 | 2026-11-29 | `TrackStep` (segment + direction) in `TrackPosition.cs`; `TrainRoute` was written now (the routed `Advance` needs it). The network got `GetNextAll`, `TryGetJunction`, `Junctions`, `IsPointsReversed`, `SetPoints`, `SetPointsFor(segment)`, `TryFlipPoints` and `Segment.Points`; `RailNetwork` is now partial (`RailNetwork.Reservations.cs` holds a stub `HolderOf` until phase 6). One `Advance(ref pos, distance, wiredOnly, route, ref routeIndex, entered)` does both plain and routed moves and lists the steps entered. The occupied path is in `TrainController.Path.cs` (`Occupied`, `BehindFront`, `ResetOccupied`, `ExtendBehind`, `TrimOccupied`, `AdvanceFront`, `ReversePath`, `PullFrontBack`); it keeps 1 tile behind the rear bogie. A re-attach that fails puts the old front and path back. `TrainTool.DrawLabel` is now shared (`internal static`) for the refusal label. | 42 / 42 (5 new). The two train tests also check that neighbouring bogies are as far apart in the world as along the track (a jump to the other track breaks this) and that every model sits midway between its bogies. | Play mode, from a script: a 3-vehicle diesel shuttling on a line through a passing loop went straight, then after `TryFlipPoints` on both switches took the diverging track each way; bogie spacing stayed within 0.4 % of the along-track spacing (chord against arc on the S-curve) (`docs/screenshots/network_points_train.png`). The click itself (`RailScreens.ClickSwitch`) was not driven with simulated input: for Kubos to try. |
| 4 | 2026-11-29 | `RouteRequest` has two more fields: `BehindTolerance` (a stop up to 0.02 tile behind the front counts as reached, as before) and `MaxSpeed` (for phase 11's time cost). `TrainRoute` has `Cost` (length plus penalties, used to compare the forward and the reversed route) and `Waypoints` (for phase 7). The router asks the network `MayEnter(step)` (one-way signals, phase 5) and `IsHeldByOther(segment, train)` (phase 6); both are stubs in `RailNetwork.Reservations.cs` for now. `TrackRoute.speedLimit` and `Segment.SpeedLimit` exist already (0, so no effect until phase 11). A standing train, or one whose forward search fails, also tries the reversed front. With a route, the distance to the open end is measured past the goal (along the points), not along the points from the front, so points set towards a dead-end siding don't brake a train routed the other way. While a route that starts by reversing is pending, the front moves without it. Off the route (`routeIndex` -1) the train plans again. `TrackStop` is now `[ExecuteAlways]`, so stops attach in the self-test's Edit-mode scene. The self-test got `Simulate(...)`, `TestWorld.PlaceStop`, `PlaceWorld` (any block) and `Lines`, and `WithWorld` can make a bigger world. "Shortest of two loop tracks" uses the loop's own S-curves as the longer way (0.33 tile and two diverge penalties longer), not a separate 2-tile detour. | 49 / 49 (7 new). Router over 2,000 segments (100 passing loops built of 1-tile straights, in a 32 × 2048 world): median 2.0 ms, 1,398 nodes expanded. | Play mode, from a script: two lines over one passing loop and one junction, one train each (BNSF with a flatbed, E9 with a flatbed). For a minute both served their stops in turn through the switches; the points moved ahead of each train (`docs/screenshots/network_two_lines.png`). The magenta route gizmo wasn't looked at. |
| 5 | 2026-11-29 | `TrackSignal` is `[ExecuteAlways]` (like `TrackStop` now) and has `Problem` (why unattached), `ArmAngle`, `Moving`, `AdvanceAnimation(dt)` (Update calls it in Play mode; the self-test calls it directly), `StableKey` (set at attach, so phase 7's part for signals is done) and `ArmMirrored`. **The arm is mirrored to reach over the track when the track is on the model's -X side**: a signal turned round with R otherwise points its arm away from the track (a left-hand semaphore). The network keeps the signals per segment (`SignalsOn`), `MayEnter` honours one-way signals, and `HasSwitchAt(point)` is the tool's "Not on a switch" check. The rotation that governs right-hand traffic is slot rotation 1 on every edge (R makes it 3). Mast and base use the structures' Mast and Masonry materials, the rest plain URP materials in `Signal/Materials`; lamps are Unlit. `RTSTools.TypingInUI` was added now (the tool's keys use it). `RTSToolbar`'s default buttons have Signals after Stops; *Create Sample Trains* runs `VoxelSampleSignals.SaveAll` and puts the `SignalTool` on every world. `Icon_Map` was drawn now too. | 53 / 53 (4 new; the direction test also checks the arm points at the track) | Play mode, from a script driving `SignalTool.UpdatePointer` with rays: east side default governs +Z, east side turned (R) governs -Z, west side default governs -Z, a one-way on the west side; a fifth click on a used slot was refused with "Slot taken". All attached with the expected direction; after the arm fix every arm reaches over the track, and one set to Clear shows the raised arm and green lamp (`docs/screenshots/network_signals.png`). Real keys and mouse (I, R, right click), the on-track arrow and the one-way train in Play mode are for Kubos to try (the one-way routing is in the self-test). |
| 6 | 2026-11-29 | `RailNetwork.Reservations.cs` (`ReserveSpan`, occupancy and reservation maps, `TryReserve`, `Conflicts`, `Release`, `ReleaseAll`, `Forget`, `OwnerAt`, `IsReserved`, `IsHeldByOther`, `HeldSegments`, `OccupancyOf`, `ReservationOf`, `TickSignals`, `CheckDeadlocks`) and `TrainController.Authority.cs` (the spec's `.Signals.cs`). **Conflict rule refined:** a span conflicts with another train's *occupancy* within `Clearance`, but with another train's *reservation* only where they overlap: with the gap on reservations too, two consecutive blocks always "conflicted" at their shared signal and the train ahead could be held by the one behind. **A train registers its occupancy as soon as it is placed or changes cars**, not only on its first tick: otherwise a train asking first could be cleared into a block where another train stood. Reservations are kept per stretch (the signal it was cleared at, its spans, which spans the train has reached); a span is freed once the train has been on it and left it (rear plus clearance), or when a later span is reached first (the train went another way). Re-planning frees only stretches whose signal the front hasn't passed (a stretch the train is already in stays until it has left it); reversing frees every span not yet reached. A train with a halting target before the signal doesn't ask (it stops there anyway). `WhileBlocked` re-plans with `AvoidBusy` and the blocker's held segments forbidden at once in a deadlock or after 20 s, then every 10 s; a train without a route (no line) can't re-plan and just waits with the warning. `TrainController`: `BlockedBy`, `InDeadlock`, `SignalAhead`, `SignalWait`, `SignalWarning`, `ReleaseTrack()` (`RailLines.DeleteTrain` calls it before destroying a train; `OnDisable` too). `TrainState.WaitingAtSignal` appended; `RailScreens.StateText` is now public. The NoOverlap invariant of the tests compares only bogies on one track (the same segment, segments sharing a joint, or conflicting routes): trains passing on a loop's or a crossover's two tracks are a tile apart by design. | 63 / 63 (10 new). The 4-signal oval logs about 800 tiles per train in 300 s with waits; the signalled passing loop about 14 round trips per train in 600 s. | Play mode, from a script: a double track worked as one line (up on one track, down on the other, crossovers at both ends to reverse at terminal stops), signals before each crossover on both tracks. **Four trains** on that layout locked up for good: with the two termini holding one train each, four trains fill every place and wait in a ring (a capacity deadlock no re-route can solve; the earlier tries with stops at the dead ends of both tracks were head-on layouts with no place to pass). With **three trains** it ran for about 8 minutes with no stuck train and no same-track bogies closer than allowed; now and then two trains flagged each other ("Waiting for Train N") when the router sent a down train down the up track to the far crossover, and re-planning round the blocker cleared it within seconds (a one-way signal per track would prevent it). Signal arms rose and dropped with the trains. Frame time about 10.3 ms with or without the trains (Editor, Game view), well under 1 ms apart (`docs/screenshots/network_double_track.png`). The spec's branch with a passing loop wasn't built here (the self-test covers it). |
| 7 | 2026-11-29 | `RailLines` rewritten: `LineKind`, `LineStop` (with `Name` and, for phase 10, `Station`), `TrainLine` with `Id`, `Kind`, `Version`; `Changed`, `Version`, `Palette` (12 colours), `Create(name)` and `Create(stops)` (Line mode still uses the latter), `Rename`, `SetColor`, `SetKind`, `AddStop`, `AddStation`, `RemoveStopAt`, `MoveStop`, `SetDwell`, `SetPass`, `Assign`, `Trains`, `Remove`, the static `Following` (service order) and `IsUsable`/`PointOf`, and `GetLegs` with its cache (`LegBuilds` counts rebuilds) and `LineLeg`. `RemoveIfUnused` is gone. Edits that change stops or service re-plan the line's trains through `TrainController.OnLineEdited` (a dwelling train plans when it leaves); renaming, colours and dwell times don't. The train side is `TrainController.Service.cs`: `StopStep`, `TargetIndex` (the halting stop), legs of waypoints plus goal joined into one `TrainRoute` with `Waypoints`, `NextStop` moving on as each waypoint is passed, dwell per line stop. Trains plan legs with `AvoidBusy` on, so track another train has reserved costs extra. A leg's first part may start by reversing; later parts never do. `TrackStop.StableKey` and `TrackSignal.StableKey` are set when they attach (column and slot). A minimal `TrackStation` exists already (`LineStop` refers to it). The self-test's trains now join `TrainController.All` (as `OnEnable` would in Play mode), so line edits and removal reach them, and are cleared when their world goes. "Legs and their lengths": the unreachable case is a stop on a separate piece of track, which gives two legs without a route (to it and from it). A gap in an oval doesn't give one: trains may turn round at halting stops, so the leg goes round the other way. | 69 / 69 (6 new) | Play mode, from a script: a back-and-forth line A B C on a dead-end line, with an E9 and a flatbed. Over 90 s it served A, B, C, B, A, B, C ..., stopping at the middle stop both ways (the old known limit is gone). |
| 8 | 2026-11-29 | `RTSUISkin.InputField(parent, text, width, height, fontSize, placeholder)`; `RTSTools.TypingInUI` (added in phase 5) now guards every tool's key reads (Track, Engines, Signals, Decorations, Brush, the Map key) and the RTS camera's WASD/QE. `LineWindow` (720 × 510) as sketched, with its actions public (`Rename`, `SetColour`, `SetKind`, `MoveStop`, `RemoveStop`, `TogglePass`, `SetDwellText`, `Assign`, `Unassign`, `ShowAssign`, `DeleteLine`) so the self-test drives them as the buttons do. The dwell field shows the stop's own time as its placeholder; the pass button is greyed on the first stop. The leg under a stop row is a thin row ("│ 12.5 tiles" or "│ No route" in red). The footer's time uses `LineLeg.TimeAt(speed)` (already slower on speed-limited segments for phase 11). `LineStopPicker` lives on the World (added by `RailScreens`); right click takes back only stops added in the current pick. `RailScreens`: `OpenLine(line, back)`, `OpenLineList`, `OpenTrain(train, back)` (Back actions instead of the old from-list flag; `TrainWindow.SetTrain` takes one too), `PickStops`, `NewLine`, `LineWindow`, `Picker`, the Map side button and M (drawing is phase 9), and the world click train → ribbon → switch. The Lines list has New line, Type, Open and the red "!". The train window's line is a button (swatch, name, ▸) opening the Line window with Back to the train; "Line..." opens a picker panel ("No line", then every line). Line mode is gone from the Engines tool (`TrainTool.ToolMode` keeps only `Engine`; its `lineIcon` field went, and *Create Sample Trains* no longer sets it but gives `RailScreens` its `mapIcon`). `RTSWindow.Clear` and `RTSUISkin.Dispose` use `DestroyImmediate` outside Play mode, so a window can be built in the self-test. RailSystem.md §2 and §9 updated. | 70 / 70 ("Line window model: add, move, remove, assign" builds a real `LineWindow` in the test scene) | Play mode, from a script: New line, picking three stops through `LineStopPicker.PickAt` and Enter, opened the Line window with the three stops and their legs. With the name field focused, simulated T, Y and I key presses switched no tool on (`TypingInUI` true); the same T with the field unfocused switched the Track tool on and closed the window (the control). The simulated *text* didn't reach the field (uGUI's InputField reads IMGUI events, which simulated Input System text doesn't feed), so typing a name was checked through `Rename` only. Reorder, pass, dwell, assigning two trains, opening a train from the line and coming back with its Back button, unassigning and Delete line (back to the Lines list) all worked. Engines row: 4 engines, no Line (`docs/screenshots/network_line_window.png`, `network_lines_list.png`). Real typing and clicking are for Kubos to try. |
| 9 | 2026-11-29 (partly checked) | `LineOverlay` as specified, except the drawing: **`Graphics.RenderMesh` drew nothing here** (the cached meshes were right, and the same mesh showed on a MeshRenderer), so each line's ribbons are a DontSave child-less object with a MeshRenderer at the scene root, and the live parts (signal dots, a train's dashed route and white reservation) one dynamic mesh the same way. Lines are dimmed by rewriting their vertex alpha only when their strength changes; the overlay shader is unchanged (a `_Tint` was tried and reverted). Stop markers are filled squares (white for pass stops); labels "n Stop name" within 40 tiles of the screen centre's ground point. `OffsetOf`, `LinesOn`, `RebuildCount` (one per rebuild pass), `PickLine`; `TrainController.RouteIndex`. | 72 / 72 (2 new) | Play mode, from a script: 3 lines on the phase 6 double track (two sharing all of it with the third): ribbons side by side at -0.18 / 0 / +0.18, chevrons visible (`docs/screenshots/network_line_map.png`); `PickLine` from above each ribbon returned its own line. Frame time about 10.3 ms map off, 11.7 ms map on (about 1.4 ms, over the 0.5 ms target: not yet looked into). **Not yet checked:** the Line-window and train-window views, real ribbon clicks. |
| 10 | 2026-11-30 | Stations are held by `RailLines` (`Stations`, `Join(a, b)` merging stations when both have one, `Leave(stop)` dissolving a station left with one platform so its line stops fall back to that stop, `RenameStation`); `TrackStop.Station`, `Rename`, `SetDwell`. The stop picker adds a platform's station rather than the stop. A leg to a station picks the platform by `PickPlatform` (cheapest route with `AvoidBusy`, plus the busy penalty where another train stands or is heading); waypoints that are stations route through their first usable platform. `StopWindow` (420 × 260): name, dwell, the station's name (editable), Join station... and Leave station; "Join station..." closes the windows and the next stop clicked joins (Esc cancels). World click order is now train, ribbon (map on), stop, switch. The map draws a white bar across a station's platforms; the station's label is its name once. `TrainController.TargetStop`. | 74 / 74 (2 new) | Play mode, from a script: a two-platform station on a passing loop, two trains on one back-and-forth line; every time both were bound for the station they took different platforms (P2 and P1). The Stop window shows the station (`docs/screenshots/network_stop_window.png`). Not done: the spec's 3-platform terminal with 3 trains (it needs a switch fan); real clicks on stops and the join pick. |
| 11 | 2026-11-30 | `TrackRoute.speedLimit` / `Segment.SpeedLimit` set by the menus through `VoxelSampleTracks.SpeedLimit(route)` (small curve 2.0, wide curve 2.5, any route with `Points` 1 1.5). The train's `SpeedCap(dt)`: no more than a limit while any bogie is on its segment, and ≤ √(limit² + 2 b d) for limits ahead (braking distance plus 4 tiles), with d less this tick's move (without that the train entered the curve 0.02 tile/s over). The router's time cost and the Line window's round-trip time (`LineLeg.TimeAt`) were already in from phases 4 and 8. Three older tests assumed full speed on the oval, whose curves are now limited: the engine test checks the 2 tiles/s cap instead of 2.9, the no-signals oval needs 220 tiles in 120 s instead of 350, and the station test checks platform choice while both trains are *bound* for the station (the slower diverging route no longer has them dwell at the same moment). "Router prefers the faster route at equal length": the loop's tracks aren't exactly equal, so the check is that the diverging way costs exactly 2 × 4.1647 × (3/1.5 − 1) more with a 3 tiles/s train, and the straight track is taken. | 76 / 76 (2 new). The passing-loop test now makes 20 arrivals per train in 600 s (29 before), the 4-signal oval about 595 tiles per train. | Play mode: the phase 4 layout (passing loop and junction, two lines). Sampled over 20 s, trains reached 3 tiles/s on plain track and never went over 1.5 with a bogie on a diverging route; they slowed before the switches. The footer times weren't looked at. |
| 12 | 2026-11-30 | RailSystem.md: status note pointing here, controls (Signals, Line window, Map), driving, network moves, occupied path, lines superseded in part, files, tests (76 checks), later steps. Tracks.md: the pieces with several routes and the speed limits. VoxelTerrain.md §9: the nine-piece row, the Signals button, the side bar's Map, input fields and `TypingInUI`, the scene's components. ContentPipeline.md §9: the signals and the new icons. This document: status. Screenshots are `docs/screenshots/network_*.png`. | 76 / 76 | none (documents only) |
| fix + X crossing | 2026-11-30 | **Crossover, "rail 2 to rail 1 the opposite way" (Kubos):** routing through a crossover was right both ways along its diagonal (new check below), but a single crossover has only one diagonal, and turning it 180° gives the same piece, so R never reached the other diagonal (only F did). The Track tool's R now steps through the other hand for handed pieces: free placement cycles r0, r1, then the other hand for a half-turn-symmetric piece (the crossover), r0-r3 then the other hand otherwise; when snapped, after the last way of joining it switches hand and goes on. **X crossing** `Track_Scissors` (scissors crossover): the crossover's ends, four routes (two straights normal, both S-curves reverse, crossing in the middle), one points setting, four switch stands, 1.5 tiles/s on the diagonals; the diagonals conflict with each other and with the straight they share rails with, the straights don't. It is the tenth piece of the Track tool's row, on key 0. `Icon_Track_Scissors`. Routes after the first now sweep their bed `BedDrop × index` lower (the scissors' diagonals overlap). | 78 / 78 (2 new: "Crossover: both hands, both directions", router and a train each way on both hands; "X crossing: all four ways across, diagonals exclusive", conflicts and a train with a car on each of the four crossings) | Play mode: the R cycle with the crossover selected went right r0, r1, left r0, r1, right r0; with the switch r0-r3 then left. The X crossing laid between two pairs of longs, points reversed, shows both diagonals and four yellow targets (`docs/screenshots/network_x_crossing.png`). Hand test with real keys still Kubos's. |
| map polish | 2026-11-30 | (Kubos.) Ribbons 0.12 tile wide (was 0.16), 0.13 apart (was 0.18), just above the rail tops (3/16 + 0.02, was 0.44), drawn at 70 % opacity (they were alpha blended already, so it costs nothing). **Lanes no longer swap sides**: a lane was measured to the right of each piece's own s-direction, so on a piece laid the other way round the ribbons crossed over each other; every segment now gets an orientation that runs on continuously through the track graph (`OrientSegments`, on network change), and lanes are measured from that. **Cost**: the overlay's own time is measured (`CostMs`, `UpdateMs`, `LabelsMs`); with 3 lines it was 0.62-0.70 ms, almost all a voxel raycast for the labels' centre done every frame and in every OnGUI call. Now the raycast runs only when the camera moves, OnGUI draws only on Repaint, and the signal dots are rebuilt only when an aspect changes (the meshes were already built only on change): 0.22-0.25 ms (Update 0.01, the IMGUI stop labels 0.21-0.24). | 79 / 79 (1 new: lanes keep their side across a piece laid the other way; the offsets test now expects ±0.065) | Play mode: 3 lines on the double track, map on: three thin lanes on the rails, side by side through both crossovers (`docs/screenshots/network_line_map.png`); overlay 0.22-0.25 ms per frame. |
| ring release | 2026-12-01 | (Kubos: two signals on an oval, two trains, neither ever moved.) Each train stood in the block the other needed, so with fixed blocks neither could be cleared: a ring wait, which phase 6 flagged as a deadlock. Now `CheckDeadlocks` tells a **same-way ring** (every train waits for the train ahead of it going the same way: `FollowingBlocker`, checked against the stretch's directions) from a head-on one; a same-way ring is released together (`ReleaseInRing`): each train reserves its stretch ignoring the train it waits for (`TryReserve(..., ignore)`), and then follows it (`Following`), its braking limit `FollowGap` 0.5 tile short of that train's occupancy (so its front bogie stays 1.25 tiles behind the other's rear bogie), until that train is out of reach ahead. A follower stopped behind its leader counts as waiting for it in the ring search. Head-on rings still wait with the warning. The earlier lock-ups: the phase 6 Play check's four trains on the double track reversed at terminal stops, so their ring is not same-way and still locks (capacity); two trains in **one** block (an oval with one signal, or a third train on an oval with two) still pass through each other between signals, as designed. | 81 / 81. New: "Two signals on an oval, two trains: the ring is released together" (Kubos's layout, 180 s, 247 tiles each, NoOverlap), "Four signals, four trains (a full ring)" (163 tiles each). "Deadlock at signals is flagged" became "Head-on deadlock at signals is flagged" (two trains facing each other between two signals on a dead-end line: blocked, flagged, warning, no overlap). NoOverlap lets a follower's reservation overlap the train it follows (the bogie gap is still checked). | Kubos tested it in Play mode and confirmed it works (2026-12-01). |

---

## 16. Files

| File | New / changed | Phase | What |
|---|---|---|---|
| `Scripts/Rails/TrackPath.cs` | changed | 1 | `CurveLeftPath`, `SCurvePath`, `TransformedPath`, kinds, `IsCurve` |
| `Scripts/Rails/TrackPiece.cs` | changed | 1 | `TrackRoute` fields, `HasPoints` |
| `Scripts/Rails/TrackSnap.cs` | changed | 1 | candidate keys from all ends |
| `Scripts/Rails/TrackPlacement.cs` | changed | 1 | "Switches go on the ground" |
| `Scripts/Rails/TrackStructures.cs`, `TrackMeshBuilder.cs` | changed | 1 | multi-route pieces, new kinds |
| `Scripts/Editor/Placement/VoxelSampleTracks.cs` (+ `.Switches.cs`) | changed / new | 1, 2 | union footprints, `SaveMulti`, the 7 pieces |
| `Scripts/Rails/TrackSwitchView.cs` | new | 2 | points children and target |
| `Scripts/Terrain/VoxelTerrain.Slots.cs` | changed | 2 | `PointsFlag`, `SetPointsReversed`, `PointsChanged` |
| `Scripts/Rails/TrackTool.cs` | changed | 2 | 9 pieces, hands, F |
| `Tools/ArtGen/railroad_tracks.py` | changed | 2, 5, 9 | switch, signal and map icons |
| `Scripts/Rails/RailNetwork.cs` | changed | 3, 4, 5 | junctions, `GetNextAll`, points, routed `Advance`, signal attachment |
| `Scripts/Rails/TrainController.cs` (+ `.Authority.cs`) | changed / new | 3, 4, 6, 7 | occupied path, routed planning, authority, service order |
| `Scripts/Rails/RailRouter.cs`, `TrainRoute.cs` | new | 4 | A* and routes |
| `Scripts/Rails/TrackSignal.cs`, `SignalTool.cs` | new | 5 | signals and their tool |
| `Scripts/Editor/Placement/VoxelSampleSignals.cs` | new | 5 | *Create Sample Signals* |
| `Scripts/Placement/VoxelPlaceable.cs` | changed | 5 | category `Signal` (at the end) |
| `Scripts/Rails/RailNetwork.Reservations.cs` | new | 6 | reservations, deadlock check |
| `Scripts/Rails/TrainTool.cs` | changed | 6, 8 | refuse held track; Line mode removed |
| `Scripts/Rails/RailLines.cs` | changed | 7, 10 | `LineKind`, `LineStop`, API, legs, stations |
| `Scripts/Rails/TrackStop.cs` | changed | 7, 10 | `StableKey`, station membership |
| `Scripts/UI/RTSUISkin.cs`, `RTSTools.cs` | changed | 8 | `InputField`, `TypingInUI` |
| `Scripts/Rails/UI/LineWindow.cs`, `LineStopPicker.cs` | new | 8 | the Line window and stop picking |
| `Scripts/Rails/UI/LineListWindow.cs`, `TrainWindow.cs`, `RailScreens.cs` | changed | 8, 9 | lists, line button, map toggle, clicks |
| `Scripts/Rails/LineOverlay.cs` | new | 9 | the line map |
| `Scripts/Rails/TrackStation.cs`, `UI/StopWindow.cs` | new | 10 | stations |
| `Scripts/Editor/Placement/RailSelfTest.cs` (+ `.Network.cs`, `.Lines.cs`) | changed / new | all | checks |

## 17. Pitfalls

- **Vehicle positions come from the occupied path**, never from walking the graph backwards (R2). This is the one change that silently breaks trains if missed.
- **Enums are saved as numbers**: `TrackPathKind`, `VoxelPlaceableCategory`, `TrainState`, `LineKind`: append only.
- **Tags in Edit mode** (`Signal`): Play-mode tag changes are lost.
- **Points don't rebuild the network.** A rebuild per flip would also rebuild structures; keep the flag change quiet (§3.3).
- **Call `Remember()` after every change to a train** (RailUI.md §11); the same goes for keeping `occupied` and the reservation in step after adding or removing cars.
- **Iterate over copies** of `TrainController.All` when deleting, and release reservations **before** destroying a train.
- **Retry reservations 4 times a second**, not every frame; a waiting queue of trains otherwise costs a lot for nothing.
- **Keys while typing:** every tool's key reads must go through `RTSTools.TypingInUI` once input fields exist (Phase 8).
- **Simulated input** does nothing while the Editor is unfocused (the Input System disables devices): re-enable them when testing with simulated events (RailSystem.md §11).
- Trains, lines, stations and player track are **still not saved** after this pass.
