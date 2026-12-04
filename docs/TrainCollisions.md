# Train Collisions, Derailment and Damage (plan)

Status: **all four stages implemented** (2026-12-01, not committed); **how a crash unfolds was then replaced by the crash timeline** ([CrashTimeline.md](CrashTimeline.md), 2026-12-02): detection, states, wrecks, physics hand-over, voxel damage and debris are as described here, but the impact chain of §2.2 and the derailment decision of §2.3 now run as a timeline in time, not in one frame. §12 is the record of what was built and how it differs from the plan. §6 is the implementation brief, one stage at a time; §12 is filled in as stages are built. Written in the thread "Plan train collisions and derailment". Kubos picked **Plan D (hybrid)** and answered the open questions the same day (§11); where an answer changed the plan, the text below is updated.

Read first: [RailSystem.md](RailSystem.md) (trains, `TrainController`, the occupied path), [RailNetwork.md](RailNetwork.md) §6 (occupancy, reservations, passing signals, the same-way ring release in §6.6) and §14 Q2 (trains pass through each other away from signals, by choice), [TrackBuilding.md](TrackBuilding.md) §2 (levels, bridges, tunnels), [VoxelTerrain.md](VoxelTerrain.md) §2 and §8 (the heightmap, slots, occupancy) and [ContentPipeline.md](ContentPipeline.md) §1-2 (scale, small-voxel vehicles).

---

## 0. Summary

Kubos wants the game to stop feeling like every other train game, and asked whether trains can collide, derail and get damaged in a somewhat realistic way: is it achievable, do we need physics and colliders, can the voxels do the work, and what does it cost.

**Short answers**

| Question | Answer |
|---|---|
| Is it achievable? | Yes. The rail network already knows, every tick, exactly which stretch of track every train stands on (the occupancy intervals of RailNetwork.md §6.4). Detecting a collision is comparing those intervals: almost free. |
| Do we need physics? | **Not to detect or resolve a collision.** A train on rails moves in one dimension, so the impact itself is best computed in one dimension: a small spring chain of the vehicles of both trains, run for half a second when they touch. That is real physics, but our own, cheap and repeatable. Unity's physics (PhysX) is only worth it for what happens **after** cars leave the rails: tumbling down an embankment, falling off a bridge. |
| Can it be computed from the voxels? | Partly, and that is our advantage. The ground is a heightmap (one height per corner), so "where is the ground under this car" is a lookup, not a collider query. Vehicles are built from small voxels (16 per tile), so damage can be **carved into the model** (crumpled noses, missing panels, debris cubes) without hand-made damage art. The terrain itself is too coarse to deform: one voxel is about 9 m. |
| Do we need colliders? | **No colliders on trains in normal running.** Only in the hybrid plan, and only for the few seconds of a crash, the derailed cars get box colliders added at runtime. The terrain blocks already have mesh colliders (`VoxelWorld.generateColliders`, on by default). |
| What does it cost? | Detection: well under 0.1 ms per frame for dozens of trains. A crash: under 1 ms once, plus 0.1-0.3 ms per frame for a few seconds if PhysX tumbles the cars. Nothing at all when no crash is happening. Figures are estimates from the sizes involved, not measurements (§8). |

**Recommendation** (§6): **Plan D, the hybrid**, built in stages. Collisions are detected and resolved on the rail graph (Plan A's core), derailed cars are thrown to PhysX for a few seconds and then frozen into a static **wreck**, and damage is carved into the vehicles' voxels (layer V). Stage 1 alone (detect, impact, damage, wreck blocks the line) already changes the game; the spectacle comes after. The whole feature is one on/off world setting. Line-of-sight driving (§9.2) is postponed (Kubos): trains don't react to what is ahead, only to signals.

---

## 1. Where we start

What the code does today that matters here:

- **Trains are kinematic.** `TrainController` moves a front `TrackPosition` along the graph and places every vehicle from its occupied path (`TrainController.Path.cs`). Speed is limited by braking curves (√(2 b d)) towards stops, open ends, signals, speed limits and, in a same-way ring, the train ahead (`FollowGap`).
- **Occupancy is already tracked** (`RailNetwork.Reservations.cs`): every train registers, every tick, intervals `(train, lo, hi)` per `Segment`, from `Clearance` (0.75 tile) behind its rear bogie to as far ahead of its front. Reservations are made only at signals. Routes of one piece that cross each other are known through their `conflicts` masks.
- **Away from signals trains pass through each other** (Kubos, 2026-11-29). Placing a train or adding cars does not check other trains.
- `TrainState.Derailed` exists but means "the track under it is gone": the train freezes until track is back. There is no crash, damage or wreck.
- `RollingStock` has `emptyMass` (t), `power` (kW), `capacity` (t) and `LocalBounds`. Mass doesn't affect driving yet. No cargo is loaded yet.
- **No Rigidbodies anywhere.** The only colliders are the terrain blocks' `MeshCollider`s (on by default). Physics runs in the default FixedUpdate mode with nothing moving.
- Vehicles are **small-voxel models** (ContentPipeline.md method A): the editor menu builds a voxel grid (`VoxelModel`) and bakes it into one mesh with a palette texture. The grid itself is not kept at runtime.
- Tunnels are track **inside** the solid heightmap (TrackBuilding.md §2.2: a Tunnel tile has 2+ voxels of ground above the deck). Bridges have runtime meshes but no colliders.

### 1.1 Scale, and what "realistic" can mean here

A vehicle is 36 texels = 2.25 tiles coupler to coupler, about 20 m in real life, so **1 tile ≈ 9 m**.

| Game value | In real units | Real railway |
|---|---|---|
| Max speed 3 tiles/s | 27 m/s ≈ 97 km/h | plausible |
| Diverging switch limit 1.5 tiles/s | ≈ 49 km/h | plausible |
| Small curve radius 2.5 tiles, limit 2.0 tiles/s | 22 m radius at 65 km/h | real minimum is ~150 m; this would flip a real train |
| Braking 1.5 tiles/s² | ≈ 13.5 m/s² | real emergency braking ≈ 1-1.5 m/s² |
| Masses (t) | real tonnes | the samples use real-looking figures |

So the game's **speeds and masses are real-ish, but curves are 7× tighter and braking about 10× stronger** than life. "Somewhat realistic" therefore means: **real phenomena and real relationships** (energy grows with the square of the closing speed; light empty cars between heavy ones derail first; a car on an embankment rolls down it; a head-on crash is far worse than a rear-end shunt), with **thresholds tuned to the game's scale**, not real thresholds. Real curve-overturning maths, for example, would flip every train at today's speed limits. All numbers in this document are tuning anchors.

Kinetic energy of a collision, using real units (v in m/s = tiles/s × 9, masses in kg):

E = ½ · μ · v_close² · (1 − e²), with μ = m₁m₂ / (m₁ + m₂) and e ≈ 0.1-0.2 (almost fully plastic)

| Example (two 120 t trains) | Closing speed | Energy to absorb | Expected result |
|---|---|---|---|
| Shunting bump | 0.3 tiles/s (10 km/h) | ≈ 0.2 MJ | buffers take it: no damage, both stop |
| Rear-end at a signal queue | 1 tile/s (32 km/h) | ≈ 2.4 MJ | crumpled ends, maybe a light car off the rails |
| Head-on, both at full speed | 6 tiles/s (194 km/h) | ≈ 87 MJ | catastrophic: front vehicles destroyed, several cars off the rails |

For a sense of the anchors: a modern cab's crumple zone is designed for a few MJ, a freight buffer for tens of kJ.

---

## 2. What happens in a crash (shared by every plan)

Every plan below has the same five steps. They differ in how step 4 (off the rails) is done, and whether step 5 changes the models.

1. **Contact.** Two trains' bodies meet on the track (or a train meets a wreck, or runs off an open end at speed).
2. **Impact.** Momentum is shared, energy is absorbed by crumpling vehicle ends; couplers may break; the trains end up with new speeds.
3. **Derailment decision.** For each vehicle: does it stay on the rails, climb over its neighbour (override), get pushed sideways (buckling, the "jackknife"), or roll over?
4. **Off the rails.** Derailed vehicles slide, yaw, tip, roll down slopes, fall off bridges, plough into trees, and come to rest.
5. **Aftermath.** Vehicle damage, a wreck that blocks the line, track and decorations destroyed; for now the player deletes the wreck (cargo, reports and repair later).

### 2.1 Contact detection on the rail graph

Done in the same place occupancy is registered, so it costs a few comparisons per occupied segment:

- **Body intervals.** Besides its occupancy (which includes `Clearance`), each train knows its **body**: from its rear coupler face to its front coupler face along the occupied path (the bogie offsets plus each end vehicle's overhang, 0.625 tile on the samples). Two trains are in contact when their body intervals **touch on the same segment**, or lie on two **conflicting routes of one piece** (switch, crossing, crossover: the existing `conflicts` mask; at a diamond crossing contact is when both bodies cover the crossing point).
- **Joints.** A train whose body crosses a joint has intervals on both segments, so contact across a joint needs no special case.
- **Levels and parallel tracks** need no special case either: a train on an overpass or on the other track of a double line is on a different segment and never "touches".
- **No swept test needed.** Two trains can only pass right through each other in one frame if they close by more than both their lengths (at least 4.5 tiles) in it, which would take a frame of over 0.7 s at full speed. Once overlapping, they stay overlapping, so checking for overlap after every tick is enough.
- **Closing speed** is the difference of the two trains' velocities along the segment at contact (signed by direction). Below a "bump" speed (0.3 tiles/s) the trains just stop, couplers touching: no damage, no crash.
- **Other contacts**: an open end passed at speed ("ran off the end"), a wreck's obstruction interval (§2.5), points moved under a train (§9.1).

### 2.2 Impact: the 1-D spring chain

The vehicles of both trains are lined up along the track as point masses joined by **couplers and buffers**:

- Each link is a spring that **yields**: below its yield force it is elastic (buffers); above it, the vehicle end **crushes**, absorbing energy as it shortens, up to the end's **crush length** (in texels, so it can be drawn, §5.1). A coupler in tension breaks above its break force.
- The two leading vehicles meet through the same law, with the crush shared by both ends.
- Brakes act on each vehicle as friction.
- Run with a fixed small step (1 ms) for up to 0.5 s of crash time, or until all closing speeds are gone: at most ~2 × 13 vehicles × 500 steps, a fraction of a millisecond, **deterministic** (same inputs, same result, so tests and saves are reliable).

Results per vehicle: crush at each end (texels), peak compressive force, change in speed, final speed, broken couplers. These feed the derailment decision and the visual damage. This chain is what makes the result feel real without any hand-written cases: a light empty wagon squeezed between a heavy engine and a heavy train takes the worst of it; a long train behind a crash keeps pushing ("the train concertinas"); a train hit from behind is shoved forward.

### 2.3 Derailment decision

Per vehicle, from the chain's result and the track under it:

| Cause | Rule (game-tuned) | What it looks like |
|---|---|---|
| **Override** | An end reached its crush limit and the remaining closing speed at that link is above `OverrideSpeed` | The lighter vehicle climbs up over the other; ends up nose-high on it or beside it |
| **Buckling (jackknife)** | Lateral force from the coupler angle, F · sin θ, exceeds a share of the vehicle's weight (the real L/V wheel-climb idea, threshold ~0.8). θ comes from the curve plus a small seeded imperfection on straight track | Cars fold sideways in a zigzag; light, empty cars and cars on curves go first |
| **Curve overspeed** | Speed above `OverturnFactor` × the curve's limit (e.g. 1.5×) | Topples to the outside of the curve |
| **Ran off the end** | Passed an open end above bump speed | Drops off the end of the track and ploughs on |
| **Points moved under a train** | Only if allowed in a realistic mode (§9.1) | The bogies split onto two routes and the vehicle slews sideways |
| **Struck from the side** | A wreck or tumbling car hits a vehicle on another track (Plan D) | Pushed off its track |

**Version 1 (§6.2) implements only the collision causes: Override, Buckling, Destroyed, and Struck from the side (§6.3).** Curve overspeed and running off the end can't happen yet (trains obey limits and brake for open ends), and points under a train are out (Q6).

Derailed vehicles get an **initial motion**: their rail velocity plus a sideways kick (side and size from the cause), and a spin.

### 2.4 Splitting the train

**Version 1 (decided):** every train in a crash becomes a **crashed train**, frozen where it is, whether or not its vehicles derailed. Vehicles still on the rails stay posed normally on them. A crashed train can only be deleted (Kubos, Q5). This avoids engine-less "cuts" of cars, which the system can't represent yet (a train is an engine with a `TrainController`). Splitting into a wreck plus a drivable rear part is a later step, with depots.

### 2.5 The wreck

There is no separate wreck object: the **crashed train is the wreck** (state `Crashed`, §6.1). It keeps its occupancy, and its derailed vehicles add the track they **foul** (any track passing under or right beside them) to it (§6.2). To signals, reservations and the router this is ordinary occupancy:

- the signal into a fouled block shows **Stop** at once, so signalled lines protect themselves automatically;
- trains held at that signal re-plan around it after 20 s, as for any blocked signal (RailNetwork.md §6.6);
- an unsignalled train running into it is a second collision (trains don't look ahead, Q2).

---

## 3. The plans

Four ways to do step 4 (off the rails), plus a damage layer that goes on top of any of them.

### Plan A. Rail-space only (analytic posing)

Everything stays on the rail graph. Derailed vehicles never get free motion: they are **posed procedurally** near the track where they stopped.

- Pose from the cause and energy, seeded per crash: sideways offset up to ±0.5 tile, yaw up to ±35° (alternating along the train for a jackknife), roll up to 90° (on its side) when on an embankment edge or after an overturn, pitch up on an override. Eased in over ~0.5 s so it reads as motion.
- The ground under each pose comes from the heightmap: sample the corners of the vehicle's footprint, sit it on the highest, tilt to fit.
- On a bridge, a vehicle stays on the deck (posed against the parapet); in a tunnel, it stays in the tube.
- No Unity physics, no colliders.

**Good:** cheapest, fully deterministic, works everywhere (tunnels, bridges), easy to save. **Bad:** a diorama, not a crash: nothing tumbles, nothing falls off a bridge, cars don't hit neighbouring tracks.

### Plan B. Analytic off-track motion on the heightmap ("2.5-D wreck physics")

Plan A, but derailed vehicles get a small **custom simulation** on the heightmap for a few seconds:

- Each vehicle is a box with position (x, z), heading, velocity, spin and height. Each step: ground height from the heightmap at its corners, pitch and roll from them; ground friction slows it; it slides down slopes; a column step higher than half a voxel is a **wall** (stop, more damage); leaving a bridge deck or embankment edge makes it **fall** ballistically and land; past ~45° of roll it falls on its side.
- Vehicles stay linked by distance constraints until their coupler breaks (a simple position-based chain), so a derailing train snakes and folds.
- Trees and rocks in its path are found through `VoxelOccupancy` (column lookup) and knocked down; other trains through their body intervals.
- In tunnels, it is clamped to the tube.

**Good:** deterministic, no PhysX, works in tunnels, everything is our code and our data. **Bad:** we are writing a small physics engine: tipping, rolling and landings will look stiff unless a lot of time goes into them. Highest tuning cost for medium realism.

### Plan C. Full Unity physics (PhysX) for trains

Every vehicle gets a Rigidbody and colliders all the time: kinematic while running (driven by `TrainController`), dynamic once in a crash, with joints for couplers. Contacts are found by PhysX.

**Good:** real tumbling, and contact with anything that has a collider. **Bad:**

- PhysX has **no "stay on this curved rail" joint**. Either trains stay kinematic until the crash (then PhysX is only a contact detector, worse than the rail graph: it has no idea of segments, levels or switch conflicts, and false contacts appear on tight curves where vehicle corners swing over the next track), or we approximate rails with joints, which jitters and derails by itself.
- Cost grows with **every vehicle in the world, every physics step**, crash or not.
- Not deterministic across machines; it doesn't fit the reservation model; tunnels are inside the terrain's mesh collider, so a dynamic car in a tunnel is launched out of the hill.

**Verdict:** not recommended. Listed for comparison.

### Plan D. Hybrid: rail graph for the crash, PhysX only for derailed cars (recommended)

Contact, impact and the derailment decision are the rail-space steps of §2 (deterministic). Only the vehicles that **derail** are handed to PhysX, for a few seconds, then frozen:

1. **Hand-over.** Each derailed vehicle gets, at runtime, a `Rigidbody` (mass from `emptyMass` + cargo, scaled) and one `BoxCollider` from `RollingStock.LocalBounds` (later: a body box plus two truck boxes). Neighbours in the wreck are joined with breakable `ConfigurableJoint`s (limited swing) where their coupler survived the chain. Initial velocity and spin come from §2.3.
2. **World around it**, only inside a crash radius (~8 tiles) and only for the crash's duration:
   - terrain: the blocks' existing `MeshCollider`s;
   - bridges: temporary box colliders for decks and parapets, made from `TrackStructures`' plan of the fouled pieces, so cars can fall **off** a bridge, onto the valley floor or a track below;
   - trains on nearby tracks: temporary **kinematic** boxes that move with them; a hit is fed back into the rail-space impact as a side strike (§2.3);
   - trees, rocks, signals, stops: no colliders; the wreck's bounds are checked against `VoxelOccupancy` each step and anything touched is knocked over (removed, replaced by a fallen prop or debris).
3. **Tunnels:** vehicles inside a Tunnel tile are **never** handed to PhysX (the hill is solid); they use Plan A posing.
4. **Stepping:** `Physics.simulationMode = Script`; a `WreckSimulator` calls `Physics.Simulate(1/60)` only while a crash is active. No crash, no physics cost (today PhysX steps with nothing moving; Script mode makes that zero too).
5. **Freeze.** When every body sleeps, or after 8 s, the poses are recorded, Rigidbodies and colliders removed, temporary colliders destroyed. The result is the frozen crashed train of §2.5. Saving stores poses, never physics state, so PhysX's non-determinism doesn't matter after the freeze.
6. **Gravity and weight.** At 9 m per tile, real gravity is ≈ 1.1 tiles/s². That will probably look floaty at RTS distance; expect to tune it 2-3× up "by eye" for weight, as toy-scale games do.

**Good:** the spectacle (tumbling down embankments, off bridges, into a river, across the next track) for almost no engineering beyond hand-over and freeze; cheap; the crash logic itself stays deterministic and testable; wrecks fit signals and the router. **Bad:** tumbles aren't exactly repeatable (only the frozen result is saved); a little care at tunnel mouths and under overpasses.

### Layer V. Voxel damage and debris (on top of A, B or D)

Uses the fact that vehicles are small-voxel models.

- **Keep the grid at runtime.** The engine and rolling-stock menus already build a `VoxelModel`; they also save it as a small asset (`VoxelVehicleGrid`: size plus one palette byte per cell; about 10 × 21 × 36 ≈ 7.5 KB per vehicle type), referenced from `RollingStock`. The mesher that turns a grid into a mesh moves from the Editor code to runtime.
- **Damage operations on a copy of the grid** (only for damaged vehicles):
  - *Crush:* the end's crush length from the chain (§2.2) removes that many texel slices from the end, packs part of them back as a jagged, darkened band (a crumple), and throws the rest out as debris;
  - *Dents and scrapes:* where PhysX contacts happened (Plan D) or on the side that hit the ground, push a few texels in and darken them;
  - *Scorch:* darken the palette near a fire;
  - *Detached trucks:* the trucks are separable regions of the grid; on a hard override they come off as their own bodies.
- **Remesh** the vehicle once per damage event (~2,000 quads; well under a millisecond, can be spread over frames).
- **Debris cubes:** removed texels become 1/16-tile cubes, drawn instanced (one draw call), flying ballistically and stopping on the heightmap (ground test is a lookup, no colliders). After they settle they merge into one static mesh per crash site, cleared with the wreck.
- **Cargo spill** (once cargo is loaded): coal, gravel, grain as small voxel **pile props** placed in the slots around the wreck; logs, containers and crates as loose boxes; liquids as a dark slick, with a fire chance.
- **Track and scenery:** pieces under a high-energy part of the wreck are destroyed (network rebuild; sleepers and rails become debris); trees in the path are knocked down; a scorch decal on the ground. **The terrain itself is not deformed**: a voxel is ~9 m, so a crater would be absurd.

**Good:** no damage art needed, every engine and wagon gets crumpled and broken versions for free, it looks like *this* game. **Bad:** moderate effort (runtime mesher, crumple algorithm), and the content pipeline must keep saving the grids.

---

## 4. Comparison

Effort: S ≈ a few days, M ≈ 1-2 weeks, L ≈ 3-4 weeks, XL more, of agent-plus-review time in this project's phase style. Rough.

| | A. Rail-space posing | B. Analytic heightmap sim | C. Full PhysX | D. Hybrid (recommended) | + V. Voxel damage |
|---|---|---|---|---|---|
| **Realism of the crash itself** (who gets hurt, how badly) | Good (1-D chain) | Good (1-D chain) | Medium (PhysX contacts between rigid boxes give no crumple; needs the chain anyway) | Good (1-D chain) | — |
| **Realism after derailing** | Low: posed diorama | Medium: slides and falls, stiff tumbles | High | High | — |
| **Look of damage** | Poses only | Poses only | Poses only | Poses only | **High**: crumpled, broken, debris |
| **Effort** | M | L | XL | M+ | M |
| **Per-frame cost, no crash** | ≈ 0 (detection < 0.1 ms) | ≈ 0 | grows with every vehicle (kinematic bodies every step) | ≈ 0 | 0 |
| **Cost during a crash** | < 1 ms once | ~0.1 ms/frame for seconds | 0.3-1 ms+/frame | < 1 ms once + 0.1-0.3 ms/frame for ≤ 8 s | remesh < 1 ms per vehicle once; debris ~0.2 ms/frame |
| **Deterministic** (tests, saves) | Yes | Yes | No | Crash logic yes; tumble no (frozen result saved) | Yes (seeded) |
| **Works in tunnels** | Yes | Yes (clamped) | No (hill is solid) | Falls back to A there | Yes |
| **Falls off bridges, rolls down embankments** | No | Yes, simplified | Yes | Yes | — |
| **Hits trains on other tracks** | No | Yes, simplified | Yes | Yes | — |
| **Fit with signals and reservations** | Excellent (wreck = obstruction interval) | Excellent | Poor (contacts outside the rail model; false contacts on curves) | Excellent | — |
| **Risk** | Low | Medium (tuning a home-made physics) | High | Low-medium (hand-over, tunnel mouths) | Medium (crumple algorithm looks) |

---

## 5. Recommendation

**Plan D with layer V, built in stages, each one playable on its own:**

1. Rail-space contact, the 1-D impact, damage, crash state and the wreck as an obstruction (Plan A's core). From here crashes have consequences: a blocked line and damaged trains, until the player deletes the wreck.
2. Derailment decision with Plan A posing (also the permanent tunnel fallback).
3. PhysX hand-over for derailed cars (Plan D): the spectacle.
4. Voxel damage and debris (layer V).

Later, not planned now (Kubos, 2026-12-01): line-of-sight driving (§9.2), clearing and repair beyond deleting, costs and cargo loss (no economy or cargo yet), the optional causes (§9.1).

Why not B: it gives less than D for more work, and its only real gain (determinism of the tumble) is not needed once wrecks are frozen and saved as poses. Why not C: it fights the rail model and costs per vehicle all the time.

**Order against other work:** see §11 Q7 (save/load).

---

## 6. Implementation briefs

Hand these to implementing sessions **one stage at a time, in order**. Each stage names what to read, the files, the steps, the self-tests and a check in Unity, like RailNetwork.md §12. Sections 1-5 explain why; where they and this section differ, **this section wins**. After a stage, fill in its row of §12 "As built" (what differs and why, self-test count, what the Unity check showed).

### 6.0 Rules for every stage

- Code lives in the `TerrainEditor` namespace, Assembly-CSharp, no asmdefs. Unity 6000.6, URP, **Input System only**. New runtime files go in `Assets/Scripts/Rails/Crash/`.
- **Accidents Off must behave exactly as today.** Every new code path starts with `if (!Network.Accidents) ...`. The existing self-tests (81 at the time of writing) all run with accidents Off and must keep passing unchanged.
- New checks go in a new partial file `Assets/Scripts/Editor/Placement/RailSelfTest.Crashes.cs` with a `RunCrashChecks()` method, called from `RailSelfTest.Run()` after `RunLineChecks()`. Each check uses `WithWorld(...)` and turns accidents on itself with `t.Network.Accidents = true`.
- `RailSelfTest.Simulate` calls the partial method `SimulateNetwork(t, dt)` before ticking the trains; its only implementation is in `RailSelfTest.Network.cs` (`t.Network.TickSignals(dt)`). **Change that one implementation** to `{ t.Network.TickSignals(dt); t.Network.TickCrashes(); }`. Don't add a second implementation: a partial method can only have one.
- Enums are saved as numbers: **append** new values, never insert.
- Units: tiles and seconds everywhere, **except inside `CrashChain`**, which works in metres, kilograms and newtons and converts at its edges with `CrashConstants.MetresPerTile = 9f`.
- All tuning numbers go in one static class `CrashConstants` (`Rails/Crash/CrashConstants.cs`), with the values given below, so later tuning touches one file.
- Random choices use `System.Random` seeded with the crash's `Seed` (an `int` passed in), never `UnityEngine.Random`, so the self-tests are repeatable.
- Commits only when Kubos asks; commit messages never mention Claude.

### 6.1 Stage 1: contact, impact, crashed trains

**Read:** this document §1-2 and §7; RailNetwork.md §6.4-6.6; `TrainController.cs` (`Tick`, `Drive`, `SyncNetwork`, `PlaceModel`, `CanAddCar`), `TrainController.Authority.cs` (`UpdateOccupancy`, `WalkAhead`, `ReleaseAhead`, `ForgetAuthority`), `TrainController.Path.cs` (`BehindFront`), `RailNetwork.Reservations.cs` (`SetOccupancy`, `Conflicts`), `RailNetwork.cs` (`LateUpdate`, `Segment.Sample`), `TrainTool.CanPlace`, `RailScreens.StateText`, `TrainWindow` (`EngineClicked`, `DeleteClicked`).

**Files:** new `Rails/Crash/CrashConstants.cs`, `Rails/Crash/CrashChain.cs`, `Rails/RailNetwork.Crashes.cs` (partial `RailNetwork`), `Rails/TrainController.Crash.cs` (partial `TrainController`), `Editor/Placement/RailSelfTest.Crashes.cs`. Changed: `RailNetwork.cs`, `TrainController.cs`, `TrainController.Authority.cs`, `RollingStock.cs`, `TrainTool.cs`, `UI/RailScreens.cs`, `UI/TrainWindow.cs`, `RailSelfTest.cs`, `RailSelfTest.Network.cs`.

**Steps**

1. **Setting.** In `RailNetwork.cs` add `[SerializeField, Tooltip("Trains collide, derail and are damaged (docs/TrainCollisions.md). Off: they pass through each other away from signals.")] private bool accidents;` and `public bool Accidents { get => accidents; set => accidents = value; }`. Default false. It is changed in the World's inspector (no in-game button in this stage).
2. **Constants** (`CrashConstants`, all `public const float` unless noted):
   - `MetresPerTile = 9`, `Gravity = 9.81` (m/s², for the chain's L/V test only)
   - `BumpSpeed = 0.3` (tiles/s)
   - `VehicleHalfWidth = 0.3125` (tiles; 5 texels)
   - `CabYield = 3.0e6` (N), `CabCrush = 1.0` (m): the engine's outer end
   - `EndYield = 1.5e6`, `EndCrush = 0.6`: every other vehicle end
   - `ElasticTravel = 0.05` (m), `SolidFactor = 20`, `DampingRatio = 0.3`
   - `CouplerSlack = 0.02` (m), `CouplerBreak = 3.0e6` (N)
   - `ChainStep = 0.0005` (s), `ChainMaxTime = 1.0` (s), `ChainSettle = 0.05` (s), `ChainRestSpeed = 0.01` (m/s)
   - `DestroyForce = 8.0e6` (N)
   - `OverrideSpeed = 2.0` (m/s), `BuckleLV = 0.8`, `Imperfection = 1.5` (degrees), `MaxCouplerAngle = 30` (degrees)
3. **`RollingStock`:** add `[System.NonSerialized] public float Condition = 100f;` (0-100) and `[System.NonSerialized] public bool OffTrack;`. Add `public float Overhang => Mathf.Max(0f, (length - bogieSpacing) * 0.5f);`.
4. **`TrainState.Crashed`** appended after `WaitingAtSignal`. `HasWarning` also returns true for `Crashed`. `RailScreens.StateText` returns `"Crashed"` for it (before the `EngineRunning` test, like `NoPower`).
5. **Body spans** (`TrainController.Crash.cs`):
   - `public void BodySpans(List<BodySpan> result)`: one or more `BodySpan` per vehicle, `struct BodySpan { public ReserveSpan Span; public int Vehicle; }` (declare it in `RailNetwork.Crashes.cs`). For vehicle `i`, its coupler faces are at offsets behind the front of `FromFront(aBogie[i])` and `FromFront(bBogie[i])` widened by `vehicles[i].Overhang` on each side (take the smaller minus overhang and the larger plus overhang). Offsets behind the front are walked along `occupied` exactly as `UpdateOccupancy` walks it; a negative offset (the leading vehicle's overhang, ahead of the front bogie) is covered with `WalkAhead(overhang, aheadBuffer)` as `UpdateOccupancy` does for `Clearance`. Write one helper `AddSpansBetween(float from, float to, int vehicle, List<BodySpan> result)` that handles both and is used for every vehicle.
   - Vehicles with `OffTrack` are skipped here (stage 2 adds their fouling spans).
6. **Registering bodies.** `RailNetwork.Crashes.cs` keeps `Dictionary<TrainController, List<BodySpan>> bodies` with `SetBody(train, IReadOnlyList<BodySpan>)`, `ClearBody(train)` and `BodyOf(train)`. `Forget(train)` (the existing method that drops a deleted train) also calls `ClearBody`. In `TrainController.UpdateOccupancy`, when `Network.Accidents` and the state isn't `Crashed`, also fill a reusable buffer with `BodySpans` and call `Network.SetBody`. `Init` already calls `UpdateOccupancy`, so a new train registers at once.
7. **Contact check** `public void TickCrashes()` in `RailNetwork.Crashes.cs`, called from `LateUpdate` after `TickSignals`:
   - Return when `!Accidents`.
   - Build a map `segment -> list of (train, BodySpan)` from `bodies` (reuse the lists between calls).
   - **Same segment:** for each segment with spans of two or more different trains, two spans of trains A and B touch when `min(hiA, hiB) - max(loA, loB) >= 0`. Skip a pair when both trains are `Crashed`.
   - **Conflicting routes:** for each pair of segments `sa`, `sb` with `sa.Instance == sb.Instance`, `sa != sb` and `sa.Piece.Conflicts(sa.Route, sb.Route)`, sample both spans every 0.125 tile with `Segment.Sample`; they touch when any two samples are less than `2 * VehicleHalfWidth` apart in XZ.
   - For each touching pair (each pair of trains at most once per call), call `Collide(a, spanA, b, spanB)`.
8. **`Collide`** (in `RailNetwork.Crashes.cs`):
   1. **Closing speed.** For each train, its touching end is its **front** when `Front.Position` is nearer (in XZ) to the middle of the other train's touching span than its rear bogie (`BehindFront(Span, out _).Position`) is, else its **rear**. Its approach speed is `+Speed` if the touching end is the front and `-Speed` if it is the rear (a `Crashed` train has speed 0). `closing = approachA + approachB` (tiles/s).
   2. **Bump** (`closing <= BumpSpeed`): call `train.Bump()` on every train whose front touches. `Bump()` sets `Speed = 0` and a field `contactHold = true`. `Drive` and `BrakeToHalt` treat `contactHold` as a room of 0, like `followRoom`. `TickCrashes` clears `contactHold` on every train at the start of each call, so it lasts only while they touch. No damage.
   3. **Crash** (`closing > BumpSpeed`): build the chain input (step 9), run `CrashChain.Run`, then apply the result (step 10).
   4. **Against a `Crashed` train**, the crashed side of the chain is only the one vehicle of the touching span, uncoupled, at speed 0.
   5. **On conflicting routes** (a crossing, a switch fouled from the side), the struck train's side of the chain is only its touching vehicle, uncoupled, with velocity 0 along the chain: it is hit from the side, not end on.
9. **Chain input.** `CrashChain` (`Rails/Crash/CrashChain.cs`) is a plain C# class with no Unity objects in it, so it can be tested alone.
   - `public struct ChainBody { public float Mass; /* kg */ public float Length; /* m */ public float Velocity; /* m/s, +x towards B */ public float YieldBack, CrushBack, YieldFront, CrushFront; /* N, m: the -x and +x ends */ public int Train; /* 0 = A, 1 = B */ public int Vehicle; }`
   - `public static ChainResult Run(ChainBody[] bodies, bool[] coupled)`, where `coupled[i]` says whether bodies `i` and `i + 1` are coupled. The bodies are ordered along +x: train A's vehicles from its far end to its touching end, then B's vehicles from its touching end to its far end. The link between the two trains is never coupled.
   - Masses come from `RollingStock.emptyMass × 1000`, lengths from `length × MetresPerTile`. A's vehicles move at `approachA × MetresPerTile`; B's at `-approachB × MetresPerTile`.
   - Each end's yield and crush: the engine's **outer** end (the end not next to vehicle 1, or both ends for an engine without cars) gets `CabYield` / `CabCrush`; every other end gets `EndYield` / `EndCrush`. An end that is already crushed from an earlier crash starts with that crush used.
10. **The chain itself** (semi-implicit Euler, step `ChainStep`):
    - State per body: position `x` (centre; the bodies start touching: `x0 = 0`, then each next centre is the previous centre + half of each length) and velocity `v`. State per end: crush used so far.
    - Per link between bodies `i` and `j = i + 1`: `gap = (x_j - L_j/2 + crushBack_j) - (x_i + L_i/2 - crushFront_i)`. Compression `c = -gap`.
    - **Compression** (`c > 0`): `k = min(yield of the two facing ends) / ElasticTravel`. The **yielding end** is the facing end with the lower yield that still has crush left; if it has none left, the other one; if neither, the link is **solid**. Not solid: `F = k·c`; if `F > yield of the yielding end`, the extra `c - yield/k` becomes crush on that end (up to its limit; the rest moves to the other end in the same step), and `F = yield`. Solid: `F = SolidFactor·k·c`. Add damping `F += 2·DampingRatio·sqrt(k·min(m_i, m_j))·(v_i - v_j)` while `v_i > v_j`. The energy each end absorbs is `yield × its crush increase`.
    - **Tension** (`c < -CouplerSlack`, coupled links only): `F = -k·(-c - CouplerSlack)`. If `|F| > CouplerBreak`, the link is no longer coupled.
    - Apply `+F` to `i` and `-F` to `j` (compression pushes them apart), then `v += F/m·dt`, `x += v·dt`.
    - Record per body: peak compressive force at either end, final velocity, `deltaV = |final - initial velocity|`, crush per end, energy absorbed. Record per link: whether it went solid and the closing speed `v_i - v_j` at the moment it did, and whether it broke.
    - Stop after `ChainMaxTime`, or once `t > ChainSettle` and every link has `v_i - v_j < ChainRestSpeed` for `ChainSettle` seconds without a break.
    - `ChainResult` holds those per-body and per-link arrays in the input order.
11. **Applying the result** (`TrainController.ApplyCrash(ChainResult r, ...)`, one call per train involved):
    - `Condition`: each vehicle loses `100 × energy / (2 × (yieldBack·crushBack + yieldFront·crushFront))` and goes to 0 if its peak force exceeds `DestroyForce`. Clamp to 0-100.
    - Remember per vehicle its crush per end in metres (for stage 4): `RollingStock` gets `[NonSerialized] public float CrushA, CrushB;`. Map chain ends to the vehicle's A (+Z) and B (-Z) ends with `Vector3.Dot(vehicle.transform.forward, axis) > 0`, where `axis` is the world direction of chain +x at that vehicle: the direction from train A's touching end towards B's.
    - Remember `deltaV` per vehicle (`[NonSerialized] public float CrashDeltaV;`, m/s) for stage 2.
    - Then `EnterCrashed()`: `Speed = 0`, `State = Crashed`, `ReleaseAhead(true)` (frees what it hasn't entered; the blocks it stands in stay held, so the signals into it stay at Stop), clear `hasTarget`, `contactHold`, `followTrain`. **Occupancy and body stay registered** as they were: a crashed train is an obstruction to signals, the router and other trains with no further code.
12. **A crashed train is frozen.** At the top of `Tick`, after `SyncNetwork()`: `if (State == TrainState.Crashed) return;`. At the top of `SyncNetwork`: `if (State == TrainState.Crashed) return;` (a crashed train never re-attaches or becomes `Derailed`). `SetLine`, `StartEngine`, `CanAddCar` and `CanRemoveCar` do nothing for a crashed train; `CanAddCar` / `CanRemoveCar` give the reason `"Train has crashed"`. `UpdateOccupancy` returns at once for a crashed train (it keeps what it had).
13. **Deleting** is the only way to remove a crash (Kubos, Q5). `RailLines.DeleteTrain` already releases the track and destroys the engine (and its cars via `OnDestroy`); nothing more is needed in this stage. In `TrainWindow`, the engine start/stop button is not interactable while the train is `Crashed`, and the add-car list and remove-car buttons are hidden or not interactable; **Delete** stays.
14. **Placement.** With accidents on:
    - `TrainTool.CanPlace(front)` is also false when the engine's body would touch another train. Sample the would-be body every 0.25 tile from `engine.Overhang` ahead of `front` to `bogieSpacing + Overhang` behind it (`network.Advance` on a copy of `front` for ahead, on `front.Reversed` for behind). For each sample, test `network.Conflicts(null, new ReserveSpan(seg, s - 0.01f, s + 0.01f), out _)`. The tool's refusal label is `"Track occupied"`.
    - `CanAddCar` does the same over the length the train would grow by (behind the rear when the engine leads, ahead of the front when it pushes): reason `"Track occupied"`.

**Self-tests** (`RailSelfTest.Crashes.cs`; on `BuildLine` (straight, x = 24, z 4..23) unless said)

| Name | Set-up | Passes when |
|---|---|---|
| Chain: momentum is kept | `CrashChain.Run` alone: two single 120 t bodies, 20 m long, all ends `EndYield`/`EndCrush`, one at +9 m/s against one at rest | final momentum within 1 % of initial; energy absorbed > 0; both final velocities within 0.5 m/s of 4.5 |
| Chain: energy grows with the square of speed | same at 3 and 6 m/s | absorbed energy ratio between 3.5 and 4.5 |
| Chain: the weaker end crushes first | wagon (EndYield) against engine outer end (CabYield) at 4 m/s | wagon end crush > 0; engine cab crush 0 while the wagon end still has crush left |
| Chain: a coupler breaks under tension | two coupled 30 t bodies, the first at -20 m/s, the second at +20 m/s (pulling apart) | the link reports broken, and stays broken |
| Accidents off: trains still pass through | the old "Head-on without signals" layout with accidents **off** | no train `Crashed`, both keep moving |
| Head-on crash | accidents on; two diesels facing each other, 10 tiles apart, engines started, no line | within 10 s both are `Crashed`; both engines' condition < 100; their bodies don't overlap by more than 0.3 tile |
| Rear-end crash | a diesel + 2 flatbeds standing, engine stopped; a diesel behind it driving towards it | the standing train's last car has the lowest condition of its train; both trains `Crashed` |
| Bump, no damage | with accidents **off**, place the moving train so its body is 0.03 tile behind the standing one's (at 1 tile/s² it can't reach `BumpSpeed` in that gap), then turn accidents on and start it | after 5 s: neither `Crashed`, all conditions 100, the mover stands still touching |
| Crossing | the four-straight diamond crossing of `TestCrossing`; two trains timed to reach the middle together | both `Crashed` |
| No false contacts | the crossover's two straights (`TestCrossoverParallel` layout), and an overpass (`TestPieceRules`'s tracks two levels apart), a train on each track passing | no train `Crashed` in 60 s |
| A crash blocks the signal | the signalled oval (`BuildSignalledOval`), a crash forced on one straight by placing a standing train in a block with accidents on and a second train run into it; a third train | the third train ends `WaitingAtSignal` at the signal before the wreck, not `Crashed` |
| Crashed trains are frozen and deletable | after the head-on crash: 10 more seconds, then `Lines.DeleteTrain` both | positions unchanged during the 10 s; after delete, `OccupancyOf` and `BodyOf` are empty for both |
| Placing on a train is refused | a standing train; `TrainTool.CanPlace` at its middle | false with accidents on, true with accidents off |

**Unity check (Play mode, from a script as in RailNetwork.md's phases):** accidents on in the World inspector; two trains head-on on a straight. They stop dead at the contact point with the red "!" and "Crashed" in the train window; the window's engine button is greyed; Delete removes them. Screenshot `docs/screenshots/crash_stage1.png`.

**Done when** all old and new self-tests pass, the Unity check matches, and §12's row is filled in.

### 6.2 Stage 2: derailment and posed wrecks

**Read:** §2.3 and Plan A (§3); stage 1's code; `VoxelWorld.BlockAtColumn`, `VoxelTerrain.SampleTop`, `RailNetwork.IsTunnel`, `TrackStructures.Get(...).Steps`.

**Files:** new `Rails/Crash/Derailment.cs` (static), `Rails/Crash/WreckPose.cs` (component), `Rails/Crash/Fouling.cs` (static). Changed: `TrainController.Crash.cs`, `TrainController.cs` (`PlaceModel`), `RailSelfTest.Crashes.cs`.

**Steps**

1. **Decide** (`Derailment.Decide(...)`), once per crash, right after the chain, for every vehicle of every train in it. Inputs: the `ChainResult`, each vehicle's world forward and its neighbours' forwards at the moment of the crash, its mass, and the seed. Outputs per vehicle: `bool derails`, `DerailMode mode` (`enum DerailMode { None, Destroyed, Override, Buckle }`), `int side` (+1 = the vehicle's right, -1 = left).
   - **Destroyed:** `Condition == 0`.
   - **Override:** the vehicle is the lighter one (lower `emptyMass`; on equal mass, the one from train B) of a link that went solid with a closing speed above `OverrideSpeed`.
   - **Buckle:** for each neighbour, `θ` = angle between the two vehicles' forwards (degrees, clamped to `MaxCouplerAngle`), plus `Imperfection × (0.5 + rnd)`. `LV = peakForce × sin(θ in radians) / (mass_kg × Gravity)`. Derails when `LV > BuckleLV` for either neighbour.
   - **Side:** if `θ` without the imperfection is above 0.5°, towards the inside of the curve: `side = sign(Vector3.Cross(neighbourForward, forward).y)` with the neighbour towards the engine. Otherwise alternate along the train, starting with `rnd < 0.5 ? +1 : -1`.
   - A vehicle that doesn't derail stays on the rails.
2. **Posing** (`WreckPose`, added to each derailed vehicle; it sets `OffTrack = true`). `PlaceModel` skips vehicles with `OffTrack`. The target pose is computed once from the vehicle's on-track pose `P`, `side`, `mode` and `severity = CrashDeltaV` (m/s):
   - sideways offset `side × min(0.45, 0.05 × severity)` tiles along `P.right`;
   - yaw `side × min(35, 4 × severity)` degrees about up;
   - roll: `Destroyed` and `Override`: `side × min(80, 10 × severity)` degrees about the vehicle's forward; `Buckle`: `side × min(25, 3 × severity)`;
   - pitch: `Override` only, `-min(20, 3 × severity)` degrees (nose up), and lifted by 0.25 tile;
   - height: if the vehicle's centre is over a **tunnel** segment (`network.IsTunnel`) or over a **bridge or embankment** step (`TrackStructures.Get(segment.Instance).Steps[i]`, step `i = floor(s / Length × Steps.Length)`), keep `P`'s height and cap roll at 20°. Otherwise sample the ground at the four corners of the vehicle's footprint (`LocalBounds` x and z extents, after offset and yaw), through `world.BlockAtColumn` and `block.SampleTop`, and put the lowest point of the rolled body on the highest of the four.
   - `WreckPose` eases position and rotation from `P` to the target over 0.4 s (smoothstep) in `Update`, and its `Finish()` jumps to the end (the self-test calls it).
3. **Fouling** (`Fouling.SpansFor(RailNetwork network, RollingStock vehicle, int index, List<BodySpan> result)`): the oriented box of the vehicle's `LocalBounds` at its final pose, grown by 0.1 tile. For every valid segment with a sampled point within 4 tiles of the vehicle, sample it every 0.125 tile; each sample inside the box in XZ, and within 1 tile in height, adds a span `s ± 0.0625` on that segment. Merge touching spans per segment.
4. After posing: the train's body is re-registered as its on-rail vehicles' `BodySpans` plus the fouling spans of the off-track ones, and its **occupancy** as the same spans widened by `Clearance` (merged per segment) with `Network.SetOccupancy` and `Network.SetBody`. From then on signals, the router and other trains treat fouled track like any occupied track.
5. A train that hits a crashed train's fouling span: stage 1's rule applies (one uncoupled vehicle at speed 0). That vehicle's pose doesn't change in this stage.

**Self-tests**

| Name | Passes when |
|---|---|
| Light car between heavy ones derails first | `Derailment.Decide` with a synthetic `ChainResult`: three vehicles 120 t, 20 t, 120 t, the same peak force, `θ` 10° | only the 20 t one derails |
| Straight track, low force: no derailment | peak force `EndYield`, `θ` 0 | nothing derails |
| Override picks the lighter | a solid link closing at 3 m/s between 120 t and 30 t | the 30 t one derails with `Override` |
| Same seed, same poses | `Decide` and the target poses computed twice with seed 7 | identical |
| Head-on at full speed derails and fouls | the stage-1 head-on with both at full speed (accidents on) | at least one vehicle `OffTrack`; it has fouling spans; `BodyOf` covers them |
| Posed on the ground, not in it | after `Finish()` | every derailed vehicle's lowest box corner is within 0.05 tile of the ground under it, or of the deck on a bridge |
| In a tunnel it stays at track height | the head-on inside a tunnel (`TestPieceRules`'s tunnel) | posed vehicles keep the deck's height ± 0.05 |
| A wreck fouls the next track | head-on on one track of a double track (two `BuildLine`s one tile apart), forcing a `Buckle` towards the other track (set seed so side points there, or set `side` through a test hook) | the other track has fouling spans; a train on it runs into them and crashes |

**Unity check:** a head-on crash at full speed on flat ground, one in a tunnel, one on a bridge. Vehicles slew, yaw and tip as described, sit on the ground (deck in the tunnel and on the bridge). Screenshots `docs/screenshots/crash_stage2_*.png`.

### 6.3 Stage 3: physics for derailed vehicles

**Read:** Plan D (§3); stage 2's code; `VoxelWorld.GenerateColliders`, `VoxelTerrain` (`MeshCollider` creation around line 828), `TrackStructures.Get`, `Segment.Sample`, `VoxelWorld.Occupancy`, `VoxelTerrain.RemoveObject(int x, int z, VoxelSlot slot)`.

**Files:** new `Rails/Crash/WreckSimulator.cs` (component on the World), `Rails/Crash/WreckContact.cs` (small component on simulated vehicles). Changed: `TrainController.Crash.cs`, `RailSelfTest.Crashes.cs`.

**Steps**

1. **Who gets physics.** Every vehicle the stage-2 decision derails, except: its centre is over a tunnel segment, or `world.GenerateColliders` is false. Those keep stage 2's posing. In this stage, `WreckPose` is used only for them.
2. **`WreckSimulator`** is found or added on the network's GameObject at the first hand-over. On its first use it sets `Physics.simulationMode = SimulationMode.Script` and `Physics.gravity = new Vector3(0, -CrashConstants.WreckGravity, 0)` (add `WreckGravity = 3` tiles/s²). Nothing else in the project simulates physics today; re-check with a search for `Rigidbody` before starting this stage and note the result in §12.
   - `Update` (Play mode): while it has an active crash, accumulate `Time.deltaTime` and call `Step(1f / 60f)` up to 4 times per frame. `public void Step(float dt)`: `Physics.SyncTransforms()`, `Physics.Simulate(dt)`, the scenery check (step 6) every 0.25 s, then the freeze test (step 7). The self-test calls `Step` directly.
3. **Hand-over** of each vehicle: add a `Rigidbody` (`mass = emptyMass`, `linearDamping = 0.05`, `angularDamping = 0.5`, `interpolation = Interpolate`, `collisionDetectionMode = ContinuousDynamic`) and a `BoxCollider` (`center = LocalBounds.center`, `size = LocalBounds.size × (0.9, 0.9, 0.95)`) with a shared `PhysicsMaterial` (dynamic friction 0.6, static 0.7, bounciness 0, combine Maximum). Starting velocity, in tiles/s, from the chain: `axis × finalVelocity / MetresPerTile` (axis as in stage 1 step 11), plus `right × side × min(1.5, 0.25 × severity / MetresPerTile × 9)`, plus `up × 0.6` for `Override`. Starting spin: `up × side × 0.6 × min(1, severity / 10)` rad/s, plus `forward × side × 1.5` for `Destroyed` and `Override`.
4. **Couplings.** Between two neighbouring simulated vehicles whose link didn't break: a `ConfigurableJoint` on the one nearer the engine, `connectedBody` the other, anchor at its face (local z = ±length/2 towards the other), `autoConfigureConnectedAnchor = true`, x/y/z motion `Locked`, angular x/y/z `Limited` at 35°, `breakForce = 40 × (m1 + m2)`. A simulated vehicle coupled to an on-rail vehicle of its train: the on-rail one gets a **kinematic** Rigidbody and the same BoxCollider for the crash's duration, and the joint goes to it.
5. **The world around the crash**, made at hand-over and removed at freeze, for everything within 8 tiles of the crash point:
   - Terrain: the blocks' existing `MeshCollider`s, nothing to add.
   - **Bridges:** for every segment with any point within 8 tiles: `var b = structures.Get(segment.Instance)` (`structures = network.GetComponent<TrackStructures>()`); for each `i` with `b.Steps[i] == Support.Bridge`: `segment.Sample(segment.Length * (i + 0.5f) / b.Steps.Length, out pos, out fwd)`; a box collider on a new child of a temporary root, rotated `LookRotation(fwd)`: deck `15/16 × 2/16 × (Length / Steps.Length × 1.05)` with its top at `pos.y`; two parapets `1/16 × 3/16` at `±7/16` sideways, on the deck.
   - **Other trains:** every vehicle of a non-crashed train within 8 tiles gets a kinematic Rigidbody and BoxCollider plus a `WreckContact`; they keep being moved by `PlaceModel`.
   - Signals, stops and track pieces get nothing.
6. **Scenery** (every 0.25 s and at freeze): for each simulated vehicle, the columns under its world bounds' XZ. For each column, collect `world.Occupancy.At(column)` entries whose `placed.prefab.Category == VoxelPlaceableCategory.Decoration` (skip entries with a destroyed instance), then call `entry.terrain.RemoveObject(entry.placed.x, entry.placed.z, entry.placed.slot)` for each, after collecting (the list must not change while it is read).
7. **Freeze**, when every simulated body `IsSleeping()`, or 8 s have passed, or a body fell below the world's lowest block by 5 tiles (put that one back with stage 2's posing):
   - remove joints, Rigidbodies, BoxColliders and `WreckContact`s from all vehicles (simulated and kinematic), destroy the temporary root;
   - re-register the crashed train's body and occupancy as in stage 2 step 4 (fouling from the final poses);
   - drop the crash from the active list.
8. **Side strikes.** `WreckContact.OnCollisionEnter` on a simulated vehicle, against a kinematic vehicle of a running train, with `relativeVelocity.magnitude > BumpSpeed`: that vehicle derails (`Buckle`, `side` pointing away from the wreck, `severity = relativeVelocity × MetresPerTile`), its train `EnterCrashed()`, and the vehicle is handed over in the same crash.
9. **Deleting during a crash:** `WreckSimulator` skips and drops destroyed vehicles (null checks everywhere), and a crash with no vehicles left ends at once.

**Self-tests** (call `Physics.simulationMode = Script` in the test; step with `simulator.Step(1/60)`)

| Name | Passes when |
|---|---|
| Physics ends within 8 s | head-on at full speed on flat ground: after 8 s of steps, no `Rigidbody` or `Joint` is left under the test world, and the trains are `Crashed` |
| Falls off a bridge | head-on on a bridge 3 voxels above flat ground (`TestStructures` builds one), with a seed giving a sideways derail | a simulated vehicle ends with its centre below the deck, within 0.3 tile of the ground |
| Rolls down an embankment | the same on an embankment (1 voxel) | it ends lower than the deck |
| Nothing simulated in a tunnel | the tunnel head-on | no Rigidbody is ever added; poses as stage 2 |
| Trees are knocked down | a tree placed beside the track where a vehicle derails | the tree is gone from the slot after freeze |
| Fouling after freeze | after any of the above | `BodyOf` covers the frozen vehicles' fouling spans |

**Unity check:** head-on crashes at full speed on flat ground, on a bridge and on an embankment. Cars tumble and settle within 8 s; the profiler shows physics only during the crash. Record the frame time and `Physics.Simulate` cost during the crash in §12. Screenshots `docs/screenshots/crash_stage3_*.png`.

### 6.4 Stage 4: voxel damage and debris

**Read:** Layer V (§3); ContentPipeline.md §2-4; `VoxelSampleEngines.cs` (`VoxelModel`, `BuildVoxelObject`, `SaveMesh`, `Save`), `VoxelSampleRollingStock.cs` (`Save`).

**Files:** new `Rails/Crash/VoxelVehicleGrid.cs` (ScriptableObject), `Rails/Crash/VoxelMesher.cs` (static, runtime), `Rails/Crash/VehicleDamage.cs` (component), `Rails/Crash/CrashDebris.cs` (component). Changed: `RollingStock.cs`, `VoxelSampleEngines.cs`, `VoxelSampleRollingStock.cs`, `TrainController.Crash.cs`, `TrainController.cs` (`OnDestroy`), `WreckSimulator.cs`, ContentPipeline.md (§2 method A: the grid asset).

**Steps**

1. **`VoxelVehicleGrid`** (`[CreateAssetMenu]` not needed): `public Vector3Int[] cells; public byte[] colours;` (index into the palette, which is `VoxelModel.Palette()` order) and `public int paletteCount;`.
2. **`VoxelMesher.Build(IReadOnlyDictionary<Vector3Int, int> cells, int paletteCount, Mesh mesh)`**: move the body of `VoxelSampleEngines.SaveMesh` here unchanged (one quad per exposed face, palette UVs, `PaletteWidth = 16`, texel `1/16`), working on palette indices instead of colours. `SaveMesh` then builds the index dictionary and calls it, so there is one mesher. Check: *Create Sample Trains* produces meshes with the same vertex counts as before.
3. **Saving the grid:** `BuildVoxelObject` gets an `out VoxelVehicleGrid gridAsset` parameter and writes/updates `{folder}/Meshes/{name}_Grid.asset` (load and overwrite in place if it exists, as `SaveMesh` does). Both `Save` methods (engines and wagons) set `stock.voxelGrid = gridAsset` after `SetStock`. `RollingStock` gets `public VoxelVehicleGrid voxelGrid;`.
4. **`VehicleDamage`**, added to every vehicle of a crashed train whose condition is below 100, after posing or freeze:
   - copies the grid into a `Dictionary<Vector3Int, int>`;
   - `Crush(int end, int texels)`: `end` +1 = A (+Z), -1 = B. `texels = clamp(round(crushMetres / MetresPerTile × 16 × VisualCrush), 0, 10)` with `VisualCrush = 3`. For end +1, `zEnd` = the highest z of any cell; each cell with `z > zEnd - texels` is removed; with probability 0.5 it is put back at `z = zEnd - texels - rnd(0..1)`, `x + rnd(-1..1)`, `y + rnd(-1..0)` if that cell is free (same colour), otherwise it becomes debris. Mirror for end -1.
   - `Dent(Vector3 localPoint, Vector3 localNormal)`: cells within 2 texels of the point move one texel along `-localNormal` if free, else become debris. Stage 3's `WreckContact.OnCollisionEnter` calls it for contacts with `relativeVelocity > 1` tile/s.
   - Destroyed vehicles (condition 0): `Crush` both ends by 10, then 15 % of the cells that have a free neighbour (seeded) become debris.
   - `Rebuild()`: a new mesh (`HideFlags.DontSave`) from `VoxelMesher.Build`, assigned to the `Body` child's `MeshFilter`.
   - Crush is applied from `CrushA` and `CrushB` of stage 1.
5. **`CrashDebris`** (one per damaged vehicle, on its own GameObject at the world root, with the vehicle's material): arrays of positions, velocities and palette indices; one dynamic mesh of cubes (24 vertices each, UVs as the mesher's) rebuilt each frame while any cube moves. Start velocity: the vehicle's velocity (from the Rigidbody, or 0) plus a random direction × 1 tile/s plus up × 0.8. Each step: `v.y -= WreckGravity × dt`; `p += v × dt`; ground under `p` from `BlockAtColumn` + `SampleTop`; below it: `p.y = ground`, `v.y *= -0.3`, `v.xz *= 0.6`; a cube with speed < 0.05 rests. After 6 s every cube rests and the mesh stops changing. At most 400 cubes per vehicle (extra debris is dropped).
6. **Cleanup:** a crashed train keeps a `List<GameObject> crashObjects` (debris objects); `TrainController.OnDestroy` destroys them with its cars.

**Self-tests**

| Name | Passes when |
|---|---|
| Grid saved for every vehicle | every engine and wagon prefab in the `RollingStockCatalog` has a `voxelGrid` with as many cells as its model's voxels |
| One mesher | `VoxelMesher.Build` on the diesel's grid gives the same vertex count as its saved mesh |
| Crush keeps every voxel accounted for | `Crush(+1, 4)` on the diesel: no cell left with `z > zEnd - 4`; cells left + debris = cells before |
| Debris settles on the ground | a head-on crash, 6 s later: every debris cube is resting and within 0.05 tile above the ground under it |
| Deleting removes the debris | `DeleteTrain` on a crashed train: its debris objects are gone |

**Unity check:** a head-on crash at full speed: crumpled ends at the contact, debris cubes on the ground, a destroyed engine visibly broken. Screenshot `docs/screenshots/crash_stage4.png`. Frame time while debris moves, in §12.

---

## 7. Fit with signals, reservations and the ring release

| Existing behaviour | With accidents on |
|---|---|
| Occupancy intervals every tick | Also hold each train's body; contact is checked right there. |
| Signals check occupancy and reservations | A crashed train keeps its occupancy (plus fouled track), so the signals into its block stay at Stop. |
| Router `AvoidBusy`, deadlock re-plan with `Forbidden` | Unchanged: a train held at a signal by a crashed train re-plans round it after 20 s, or waits with the warning until the crashed train is deleted. |
| Two trains in one block pass through each other | **This is where crashes happen.** Trains don't look ahead (Q2), so any two trains meeting between signals crash. Signalling becomes a safety tool, not only a capacity tool. |
| Same-way ring release (`Following`, `FollowGap` 0.5 tile) | Followers brake on the leader's occupancy, so they stop in time even if the leader stops dead. Only a leader thrown **backwards** by a crash can be hit, which is right. |
| Placing a train, adding cars | Refused where it would overlap another train ("Track occupied"), so a crash can't start at placement. |
| Head-on deadlock warning | Unchanged. |
| Self-tests asserting pass-through ("Two trains on a signal-free oval", "Head-on without signals") | Run with accidents Off; new crash tests run with it On. |

---

## 8. Performance

All figures are estimates from the sizes involved (not measured yet); every stage's Play check measures its own cost, as the line map did.

| Part | When it runs | Estimated cost |
|---|---|---|
| Contact detection | every tick, all trains | a few interval comparisons per occupied segment: < 0.05 ms for 50 trains |
| Line-of-sight look-ahead | every tick per moving train | a walk of ≤ 8 tiles along the route, like the speed-limit look-ahead: microseconds each |
| 1-D impact chain | once per crash | ≤ 26 masses × 500 steps: < 0.5 ms |
| PhysX tumble (Plan D) | only during a crash, ≤ 8 s | 5-26 bodies, terrain mesh colliders already built: 0.1-0.3 ms per physics step; 0 when no crash |
| Temporary colliders | once per crash | a few dozen boxes: negligible |
| Remesh a damaged vehicle | once per damaged vehicle | < 1 ms each; can be spread over frames |
| Debris cubes | a few seconds per crash | 300-1,000 instanced cubes: ~0.2 ms CPU, 1 draw call |
| Static wreck | until cleared | one mesh per vehicle: same as a standing train |
| Plan C, for comparison | every physics step, crash or not | every vehicle as a kinematic body plus pose sync: 0.5-1 ms+ for 200 vehicles |

Memory: a vehicle grid is ~7.5 KB per vehicle **type**; damaged vehicles need their own copy only while damaged.

---

## 9. Gameplay

### 9.1 Where crashes come from

| Cause | When | Notes |
|---|---|---|
| **Two trains in one block** | from stage 1 | The main cause: missing or badly placed signals. |
| **Blind curves, tunnels, fog** | later (needs line of sight) | Line of sight decides whether a meeting is a bump or a crash. Fog already exists in the lighting. |
| **Track removed in front of a train** | stage 6 | Today the train freezes. With accidents on, it brakes when the gap is in sight and runs off the end if it can't stop. |
| **Points flipped under or right ahead of a train** | stage 6, optional | Today flipping is the player's click. A realistic mode would allow it and derail the train; the safe default refuses it. |
| **Overspeed on curves** | later | Trains obey limits by construction. It becomes a cause only with runaways (heavy trains on ramps, once mass matters), brake failure or manual driving. |
| **Signal failures** | later, optional | Real railways distinguish *right-side* failures (stuck at Stop: delays, common) from *wrong-side* ones (shows Clear wrongly: crashes, very rare). Tied to maintenance once the economy exists. |
| **Passing a signal at danger** | later, optional | A small chance, higher in fog or with poor signal sighting; a distant signal lowers it. |

### 9.2 Line-of-sight driving

In accidents mode, drivers see the track ahead for a **sight distance**: about 8 tiles on straight track, less on curves (the chord that stays on the track), 2 tiles in tunnels, shortened by fog. Anything in sight on the train's path (another train's occupancy, a wreck, an open end) becomes a braking limit at emergency rate. This is the key to making crashes a **design consequence** rather than random punishment: on a well-built line nothing happens; on a single track with a blind curve and no signals, sooner or later two trains meet too fast to stop. Signals placed for sight, double track and wide curves all gain a second reason to exist.

### 9.3 Consequences

| Consequence | What the player sees and does |
|---|---|
| **Vehicle damage** | Each vehicle has a condition (0-100 %). Lightly damaged: runs on, slower, until repaired at a depot. Heavily damaged: written off with the wreck. |
| **Blocked line** | The wreck's obstruction stops traffic through it; lines re-route if they can, otherwise show "Line blocked by accident". |
| **Cleanup** | Now: click the wreck, "Clear" (takes time proportional to wreck mass; later costs money). Later: a breakdown crane train dispatched from a depot, which has to reach the site, so the network's layout matters for recovery too. |
| **Track repair** | Destroyed pieces leave a gap that the player re-lays (or a repair crew does, later). |
| **Cargo loss** | Spilled cargo is lost; some cargo (fuel) can burn, widening the damage. |
| **Costs and reputation** | Once the economy exists: repair, write-offs, cleanup, compensation; lines with accidents lose passengers for a while. |
| **Accident report** | A short popup and a log entry: what happened, where, why ("Train 3 passed into an occupied block at the curve by Stop 5; no signal; sight distance 3 tiles"), the damage and the time the line was closed. Cheap, and it teaches the signalling. |

Tone: no people are shown or counted as hurt; damage is to vehicles, cargo and reputation (open question Q4).

### 9.4 Other original mechanics this opens up (brief)

These came up naturally while planning; none is part of the plan above.

- **Safety pieces as track pieces:** buffer stops of different strength at dead ends, and **catch points with a sand drag**: a trap at the end of a siding or the bottom of a ramp that deliberately derails a runaway into sand before it fouls the main line. Real, rarely seen in games, and a natural fit for the Track tool.
- **Weather and adhesion:** snow on the mountains (the terrain already has a snow line) and fog lengthen braking and shorten sight, so mountain lines need more signals or slower limits.
- **Landslides:** steep cuttings beside the track occasionally drop a voxel of rock onto the line, an obstruction like a wreck. Protect them with retaining walls or tunnels. Uses the voxel terrain directly.
- **Runaways on gradients** once mass matters: a heavy train on a long ramp, brakes overheated; catch points and speed limits on descents.
- **Salvage:** wrecks give scrap value when cleared.

---

## 10. Pitfalls to keep in mind

- **Enums are saved as numbers**: append `TrainState.Crashed`, never insert. Keep `Derailed` meaning "track gone".
- **A crashed train keeps its occupancy**: release only the reservation it hasn't entered (`ReleaseAhead(true)`), never `ReleaseTrack()`, or a signal would see its block free.
- **Never hand a tunnel vehicle to PhysX**: the terrain collider fills the tunnel.
- **Physics in Script mode** must be stepped by `WreckSimulator` only; nothing else in the project relies on automatic physics today (check again before switching).
- **Iterate over copies** of `TrainController.All` and of the body map when a crash changes trains during the check.
- **Existing tests assume pass-through**: run them with accidents Off.

---

## 11. Decisions (Kubos, 2026-12-01)

| # | Question | Answer | Effect on the plan |
|---|---|---|---|
| Q1 | Make accidents a world setting? | **Yes, the whole feature toggles on or off.** Changing the earlier pass-through decision is fine. | One `Accidents` setting, Off (today's pass-through) or On. No separate "Safe" mode. |
| Q2 | Line-of-sight driving? | **Not now.** Trains ignore what is ahead and carry on; can come later. | Stage removed. Unsignalled meetings crash at full speed. |
| Q3 | Spectacle level? | **Plan D, the hybrid.** | Recommended plan picked. |
| Q4 | People, cargo, reputation? | There are no such systems in the game yet. | Damage is to vehicles, track and scenery only. Cargo spills and costs wait for cargo and economy. |
| Q5 | Cleanup? | **Crashed trains can only be deleted**, for now. | No clearing timer or crane; Delete removes the wreck and its trains, freeing the track. |
| Q6 | Optional causes (signal failures, passing signals at danger, flipping points under a train)? | **Not now.** | Out of scope. |
| Q7 | Build crashes before or after save/load? | Asked again in the thread (2026-12-01): the game can't save or load yet; save/load was the recommended next step. | Open. |

---

## 12. As built

(Filled in by each implementing stage.)

| Stage | Date | Differences | Self-test | Unity check |
|---|---|---|---|---|
| 1 | 2026-12-01 | See "Stage 1 notes" below | 94/94 (81 old, 13 new). With the contact check switched off, 6 collision checks fail | Head-on on a flat straight: both stop at the contact point (front bogies 1.08 apart, 1.25 is just touching), red "!", window says "Crashed", engine, add and remove buttons greyed, Delete removes one train. All four vehicles at condition 0. Contact check 0.003 ms with 2 trains, a 6-vehicle chain 0.09 ms. `screenshots/crash_stage1.png`, `crash_stage1_window.png` |
| 2 | 2026-12-01 | See "Stage 2 notes" below | 104/104 (94 before, 10 new). With derailment switched off, 5 of the new checks fail | Head-on at full speed with a flatbed behind each engine, on flat ground, in a tunnel and on a bridge: engines tip on their sides on the ground (80°), 20° on a tunnel or bridge deck; flatbeds slew and fold; all lowest corners within 0.01 tile of the ground or deck. Contact check 0.002 ms, chain 0.09 ms. `screenshots/crash_stage2_flat.png`, `_tunnel.png` (terrain hidden to see inside), `_bridge.png` |
| 3 | 2026-12-01 | See "Stage 3 notes" below | 110/110 (104 before, 6 new). With the hand-over to physics switched off, 5 of them fail | Head-on at full speed with a flatbed behind each engine, flat ground, bridge (deck 3 above the ground) and 1-voxel embankment: cars tumble and settle within 8 s, fall into the valley off the bridge, and every body, joint and collider is gone afterwards. Physics step 0.15 to 0.6 ms on average (first step of a crash ≈ 4 ms), only while a crash is on. `screenshots/crash_stage3_flat.png`, `_bridge.png`, `_embankment.png` |
| 4 | 2026-12-01 | See "Stage 4 notes" below | 115/115 (110 before, 5 new). With the damage switched off, 2 of them fail | The same head-on: crumpled noses, the destroyed engines broken up to about half their cells, 400 cubes of debris each (the cap) that settle on the ground; Delete removes the debris with the train. 400 moving cubes cost about 0.8 ms per frame for up to 6 s. `screenshots/crash_stage4.png`, `crash_stage4_close.png` |

### Stage 1 notes

Differences from §6.1, and details it didn't cover:

- `ChainBody` also has `UsedBack` / `UsedFront` (crush from earlier crashes), and the starting positions allow for it, so already crushed ends start touching, not in coupler tension.
- A vehicle's A and B ends are mapped to the chain from the consist order, which is exact on curves. The `Vector3.Dot` test is used only for a side that is one uncoupled vehicle.
- On conflicting routes the struck train is the one approaching more slowly (on a tie, the one whose bogie is further from the contact).
- Entering `Crashed` calls `ReleaseBehind` before `ReleaseAhead(true)`. Without it, a signal the front had just passed could stay at Clear, as the train never ticks again. It also stops the engine.
- With accidents on, a train coasting without power registers its occupancy and body too (it didn't update them before).
- A crashed train ignores line edits and assignments. Deleting its line still clears its `Line`.
- A network rebuild drops body spans on removed track, as for occupancy.
- The train window's warning reads "Delete to clear it". The Engines tool's refusal label says "Track occupied" or "Needs electric track".
- The "A crash blocks the signal" check rams the standing train from the other direction, which the one-way-facing signals don't govern.
- Not checked by hand: real mouse input on the Engines tool's "Track occupied" label. The Play check used a script and ran the window's Delete handler.

**Tuning point from stage 1, settled at the start of stage 2** (Kubos said "go" after the question was put): `DestroyForce` is now compared with the peak force **without the damping** (`ChainResult.PeakStructureForce`). Damping made up most of the peak, so two 195 t diesels were destroyed from 0.5 tiles/s. Now the structure alone carries at most 3 MN until both ends are crushed up, so diesel nose to nose survives up to about 4 tiles/s closing and is destroyed at the 6 of a full-speed head-on. Condition from crushing is unchanged. The derailment's buckling test still uses the full peak force, as §2.3 says.

### Stage 2 notes

Differences from §6.2, and details it didn't cover:

- **Side (ruling).** §6.2 says "towards the inside of the curve" but its formula `sign(Cross(neighbourForward, forward).y)` gives the outside (a right-hand curve gives -1). I followed the words: `Cross(forward, neighbourForward)` with the neighbour towards the engine, and the reverse for the engine itself, which has none. A straight zigzags, starting from the first random draw. The self-test pins this down (a curve to the right gives +1).
- **Roll direction.** The top tips towards the side the vehicle is thrown to (a negative turn about its forward).
- **Height (ruling).** The pivot is set so the lowest corner of the posed body rests on the highest of the four ground points, and on a deck (tunnel, bridge, embankment) on the track level, not "P's height" taken by the pivot. An override is then lifted 0.25 tile above that. So "within 0.05 of the ground" is measured on the lowest corner, less the lift for an override.
- `Derailment.Decide` also takes the vehicles of a train that had already crashed (marked `Fixed`): they are weighed in the override comparison but never move, and a re-registered wreck is only for trains that derailed now.
- Each crash takes the next number of `RailNetwork.CrashSeed` (starts at 1); the self-tests set it to choose a side.
- The occupancy of a derailed train is clipped at segment ends when widened by the clearance (it no longer carries on over a joint); the block still looks occupied to the signal.
- `WreckPose` only exists on derailed vehicles; stage 3's physics will replace its easing for the vehicles it takes.
- Not checked: a train on another track running into a wreck's fouling by hand in Play mode (the self-test does it), embankments, and a derailed vehicle on a curve.

### Stage 3 notes

- **New setting `RailNetwork.WreckPhysics`** (default on, in the World's inspector next to Accidents): off, derailed vehicles are only posed as in stage 2. The stage 2 self-tests run with it off. A vehicle is also only posed (never simulated) when it is over a tunnel or the world has **Generate Colliders** off.
- **The scene's World has Generate Colliders off** (its override in `SampleScene.unity`), so crashes there still pose the wrecks as in stage 2. To see the tumbling, tick Generate Colliders on the World (the blocks rebuild their mesh colliders). The Play checks switched it on from a script.
- Physics is in script mode and stepped only by `WreckSimulator` while a crash is active, with `Physics.gravity` set to 3 tiles/s² on its first crash (both restored when it is disabled). Nothing else in the project used physics: I found no `Rigidbody` or `Physics` call before starting.
- The hand-over velocity is the vehicle's chain speed along its axis, plus the sideways kick, as in §6.3. The roll spin is `-side` about the forward axis (the top falls towards its side, as in stage 2; §6.3's `+side` would roll it the other way).
- **Parapets** are boxes of the drawn size (0.75 texel wide, 1.5 high, at ±7.125 texels), not §6.3's 1 × 3 at ±7: those stood twice as high as the visible ones and held cars on the deck.
- Embankments have no collider (§6.3 gives none); a car thrown off one falls to the ground below.
- A side strike (a thrown car hitting a car of a running train at over 0.3 tiles/s) throws that car with physics and crashes its train with no damage from the chain; its neighbours get kinematic bodies and joints.
- If everything of a wreck is thrown clear of the track, the wreck keeps the track it held when the crash began, so the line stays blocked until it is deleted. A vehicle that falls out of the world goes back to its stage 2 pose.
- `WreckContact` is `[ExecuteAlways]`, because Edit mode sends contact messages to nothing else (the self-test steps physics there).
- Not checked: wrecks on a curve or with several cars (only an engine and a flatbed each); the physics under heavy load (many cars); a train deleted while its crash is on (the code null-checks it, no test).

### Stage 4 notes

- The `VoxelVehicleGrid` assets were written by running Create Sample Engines and Create Sample Rolling Stock, which rebuilt all nine vehicle prefabs in place (same models and mass, plus `voxelGrid`); the *Train_Engine* placeholder has no grid and is not carved.
- **Timing:** damage is applied right when the crash happens (not after posing or the freeze as §6.4 says), so the ends are crumpled from the first frame; a dent from a hard hit during the tumble marks the model and redraws it the next frame.
- **Destroyed vehicles:** both ends are crushed to at least 10 texels in total (counting the chain's crush), not 10 on top of it, which left an engine with a few texels.
- `VisualCrush` 3, at most 10 texels per end; at most 400 cubes per vehicle, the rest of what came off is dropped. Debris is one mesh per vehicle at the world root, cleared with the train (`RailLines.DeleteTrain` does it, as Edit mode doesn't call `OnDestroy`).
- Debris velocity is the vehicle's body velocity plus one tile/s in a random direction and 0.8 up, from a seed per crash.
- Not checked: the look of a crumple on the other engines and wagons; many crashes at once.

### Performance fix after the first hand test (Kubos: 90 fps down to 10 with Accidents on)

Measured with 22 trains (11 parallel lines, a train each way): with Accidents on and no crash the cost is the same as off (the contact check 0.017 ms; whole frame about 1.4 ms). The slowdown is while crashes happen, and the largest part was the debris: its whole mesh (400 cubes, 9,600 vertices) was rebuilt every frame for each wreck. Now the mesh's fixed parts are built once and only the corners of cubes that moved are updated, with the bounds from the cubes' extremes; and the redraw of damaged vehicle models is limited to 3 a frame (a dent redraws at most every 0.2 s). Worst case, all 22 trains crashing in the same frame: 0-2 s after the crashes 20 ms per frame mean (peak 106 ms) before, 9 ms (peak 44 ms) after; 2-10 s 5.1 ms before, 2.6 ms after; after 10 s the same as with Accidents off. A single crash costs a one-off 2 to 6 ms.

**Slow Editor with the World selected (not a crash cost).** Ticking Accidents in the World's inspector means selecting the World, and that alone slows the Editor: with it selected the Scene view's paint took 73 ms a frame (handle position 56 ms, selection outline 15 ms, over every block and decoration under it), and with nothing selected the whole CPU frame was 10 ms. So the dip stays after Accidents is turned off, until the World is deselected. *Tools > Voxel Terrain > Accidents* and *Wreck Physics* (`AccidentsMenu.cs`) set the two settings without selecting anything; deselect the World in Play mode otherwise.

### Next: crash timeline

After the hand test (2026-12-02) the crash is to be reworked so it travels through the train over time: [CrashTimeline.md](CrashTimeline.md).

### Wreck collision shapes (2026-12-03, branch crash-improvements)

Two problems from hand testing: thrown vehicles left hanging in the air, and vehicles passing through each other.

- **Mid-air:** every vehicle had one box collider round all its meshes (90 % of the bounds). Wherever the model is lower than its bounds (a hopper's ends, a flatbed under a taller part, an engine's cab and horn) the box was an invisible shelf, and a car could come to rest on it with nothing drawn underneath. `WreckSimulator.AddShape` now cuts the voxel model (as crumpled so far) into 4-texel slices along its length and gives each slice a box as wide and high as the model is there. Thin parts on top of a slice (a row less than a quarter as full as its fullest) don't raise it, and the two end slices stop 1.5 texels short of the coupler face. Vehicles without a voxel model keep the single box.
- **Passing through:** the coupler joints had Unity's default `enableCollision = false`, so two coupled cars that jackknifed (yaw limit 30-60 degrees) went through each other. Coupled cars now collide; the shortened end slices leave room for some swing before the ends meet.
- Crash Lab has a **Freight head-on** (BNSF, flatbed, hopper, flatbed, tank) that shows both.
- Self-tests `Wrecks: nothing is left in the air` (every thrown vehicle rests on the ground or touches another vehicle's voxels, 8 crashes) and `Wrecks: no vehicle inside another` (at most 8 % of a vehicle's cells inside another). The first fails on the baseline (an engine 4.7 texels up, touching nothing). Lab freight head-on, seeds 55-57: before, a hopper hung level 0.3 tiles up in each; after, none. Screenshots `docs/screenshots/wreck_rest_before.png` and `wreck_rest_after.png` (seed 57).
- Not reproduced in the lab: a derailed car pushed through by a car still on the rails (the crash timeline carries those kinematically and doesn't know about the wreck lying across the track). If it still shows, that is the next thing to look at.

### Next: crash v2

The game scene has Generate Colliders off, so in the game every derailed vehicle is posed, never simulated; the lab and the self-tests switch colliders on. What Kubos still saw on 2026-12-03 (cars through each other, cars in mid-air, a sequential feel) is planned in [CrashV2.md](CrashV2.md) (phases V1-V4).
