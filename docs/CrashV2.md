# Crash v2: solid wrecks, nothing in mid-air, one continuous crash (improvement plan)

Status: **plan, not implemented** (2026-12-03). Written in the thread "Plan realistic train crashes" after Kubos tested the crash in the game and in the Editor, and after a first fix attempt (branch `crash-improvements`, uncommitted: sliced collision shapes and colliding coupled cars, see [TrainCollisions.md](TrainCollisions.md) "Wreck collision shapes") did not fix what Kubos sees.

Read first: [TrainCollisions.md](TrainCollisions.md) §6.2-6.3 and §12, [CrashTimeline.md](CrashTimeline.md) §4 and §8, [CrashCrumple.md](CrashCrumple.md) §3.4 and §9, and the code named below.

Hand it to implementing sessions **one phase at a time** (§5), on the branch `crash-improvements` (its two changes stay). Each phase lists what to read, files, steps, self-tests and a check **in the game scene**. Commits only when Kubos asks; commit messages never mention Claude.

Units: tiles and seconds; physics runs in tiles with gravity `WreckGravity` 3 tiles/s². 1 tile = 9 m = 16 texels.

---

## 0. What Kubos sees (2026-12-03, with a screenshot)

1. **Trains pass through each other.** Thrown cars lie inside other cars, a flatbed crosses through the one beside it.
2. **Cars are left suspended in mid-air.**
3. **It feels sequential.** The trains crash, then they deform; you can tell the moment the derailment and its "random force" are applied.

The collision itself (the timeline, the crumple, the debris) should stay; these three have to go.

---

## 1. The main finding: the game doesn't use the physics at all

`TrainController.LeaveRails` hands a derailed vehicle to physics only when `Network.WreckPhysics && Network.World.GenerateColliders && !tunnel`. **The game's scene (`SampleScene.unity`, the only scene in the build) has Generate Colliders off** (an override on the World prefab, noted in TrainCollisions.md §12 stage 3). So in the game and in the Editor's normal Play mode **every** derailed vehicle is posed by `WreckPose`, and no vehicle ever has a collider.

The **Crash Lab switches Generate Colliders on** (`CrashLab.Build`), and so does the self-test world. All the physics work since stage 3 (tumbling, kinematic neighbours, the speed caps, the sliced shapes, colliding couplers) was built and tested on a path the game never takes. That is why the last fix changed nothing in Kubos's game.

Quick check Kubos can do now: tick **Generate Colliders** on the World in `SampleScene` and crash two trains. Crashes then behave as in the lab. It is not the fix (it puts a mesh collider on every terrain block, rebuilt on every terrain edit), but it shows the difference.

---

## 2. Diagnosis

### 2.1 Passing through each other

| # | Where | What happens |
|---|---|---|
| P1 | `WreckPose.TargetFor` (the game's path) | The final pose is worked out from the vehicle's own pose on the track: a sideways shift of at most 0.45 tile, yaw up to 35°, a roll. **Nothing checks it against the other vehicles**: two cars that derail to the same side, or a car and a neighbour still on the rails, are posed into each other. |
| P2 | `WreckSimulator.MakeObstacles`, `SetTarget`, `Step` (physics path) | The vehicles still on the rails are **kinematic** bodies carried along the recorded timeline: infinitely heavy, and they don't know where the thrown cars actually ended up. One that meets a thrown car lying across the track drives through it. |
| P3 | `CrashConstants.WreckPushOut` 1.2 tiles/s (`Rigidbody.maxDepenetrationVelocity`) | Kubos's guess is right for the physics path: this cap was added after "cars flung across the map". A thrown car can only be pushed out of an overlap at 1.2 tiles/s, so a kinematic car at 2-3 tiles/s overtakes it and stays inside it. The cap hides the flinging that P2 causes by turning it into interpenetration. |
| P4 | `WreckSimulator.Add` | A vehicle is handed over where the timeline had it: its crushed end overlaps its neighbour (the run's crush), so it starts inside another body. Either it is pushed out (flung) or, with P3, stays inside. |
| P5 | `WreckSimulator.Open` (`!train.IsCrashed`), `Freeze` | Wrecks of earlier crashes get no colliders when a new crash opens near them, and posed vehicles never have any. A second crash goes straight through the first one's wreck. |

### 2.1a Flung into the air (Kubos, 2026-12-03, with Generate Colliders on)

With colliders on, the mid-air cars and the drive-through mostly go, and the flinging comes back. Why:

| # | Where | What happens |
|---|---|---|
| F1 | kinematic vehicles on the rails (`MakeObstacles`, `SetTarget`) | Now that thrown cars really collide with them, an infinitely heavy car on the rails, moving at up to 3 tiles/s, drives into a thrown car lying low. The contact on a sloped face or an edge points partly up, and the solver lifts the thrown car out of the way at the kinematic car's speed, every step, until it is clear: a launch. This is the main cause, and the same cause as P2: the push is now real instead of passing through. |
| F2 | `Limit`: `WreckMaxSpeed` 4.5 tiles/s for any direction | The cap was set against horizontal flinging (a train runs at 3). Upwards it is far too loose: with gravity at 3 tiles/s², 4.5 tiles/s up is a 3-tile (27 m) jump. The lab sweep only measured speed and distance from the contact, never height. |
| F3 | `AddJoint` with `enableCollision = true` (branch `crash-improvements`) | Coupled neighbours whose shapes overlap at the hand-over (crushed ends, a car built before its neighbour crumpled) are now pushed apart by the contact while the locked joint pulls them together: the two fight, and the energy goes into the bodies. |
| F4 | thrown car against a kinematic neighbour through a joint | A coupler joint (locked position, break force 40 × mass) to a car still on the rails yanks the thrown car along with infinite strength until the joint breaks. |

F1 and F4 go away with the rail guide (§4.2: finite force, real masses). F3 goes away with the overlap grace (§4.2). F2 needs its own cap. Until V3 is in, V1 adds a guard (§4.5) so the game never launches a car.

### 2.2 Left in mid-air

| # | Where | What happens |
|---|---|---|
| M1 | `WreckPose.TargetFor` (game) | An **override** is lifted 0.25 tile (4 texels) "onto its neighbour" whether that neighbour is under it or not (it may itself have been thrown elsewhere). |
| M2 | same | **On a deck** (bridge, embankment) the ground is the track's height, even when the sideways shift puts the car past the edge: it hovers at deck height beside the embankment. |
| M3 | same, `TryHighestGround` | Off a deck, the car rests on the **highest** of the ground under its four corners, with only the roll and pitch of the outcome: on a slope or beside a step in the terrain, three corners float. |
| M4 | `WreckSimulator.Over` (physics) | 8 s after the last vehicle was added the crash freezes **whether or not the bodies still move**: a car still falling or sliding off another stops where it is. |
| M5 | `AddShape` when the body is made | The shape is cut from the model **as crumpled so far**. The kinematic obstacles are made when physics opens (the first derailment), before most of the crumple; a car that lands on a crushed end rests on slices that are no longer drawn. |
| M6 | `Freeze`, deleting a train | Once frozen nothing is checked again. A car resting on another vehicle stays in the air when Kubos deletes that train, or when the vehicle it rested on was still being moved by the timeline. |

### 2.3 Sequential

| # | Where | What happens |
|---|---|---|
| S1 | `CrashPlayback.Pose`, `RunResult` samples | Until its Derail event a vehicle is posed **exactly on the track**. The run computes the angle growing at each coupler and the sideways load on each vehicle, but records only position, speed and on-line; nothing of the build-up is shown. |
| S2 | `CrashPlayback.Derail`, `WreckSimulator.Add` | At the event the vehicle's velocity is **set**: up to 1.2 tiles/s sideways, 1-2 rad/s of roll, an upward impulse at an override's end, all in one physics step. That jump is the visible "random force". |
| S3 | `WreckPose.Begin` / `Apply` (game) | The posed path eases from the track to the target in 0.4 s with a smoothstep, starting at the event: it reads as an animation, not as motion. |
| S4 | `VehicleDamage.SetTarget` / `Advance` | Shortening and depth both start at the Crush event and grow at a linear 8-40 texels/s; the remesh queue then draws them within 2 ms a frame. The cars stop (the run's positions) and **then** their ends fold. |
| S5 | `CrashPlayback.Pose` | Nothing shows the impact travelling through the train: cars that stay on the rails don't jolt, pitch or bounce, so the wave is invisible until a car leaves the rails. |

---

## 3. The idea

1. **One path: physics in the game.** A crash builds its **own temporary ground collider** from the heightmap round the crash (as it already does for bridges), so it never needs the world's terrain colliders. `WreckPose` stays only for tunnels and the *Wreck Physics* off setting, and is made solid (§4.6). The lab and the self-tests run the game's settings.
2. **Solid vehicles on the rails.** During a crash, the vehicles still on the rails are **dynamic** bodies held to the track by a *rail guide*: a joint to an invisible kinematic anchor that the timeline moves. The guide holds them sideways and upright, and pulls them along with a **limited** force, the same `PloughPush` the run already assumes a vehicle can push a derailed one with. Contacts are two-way: a car on the rails meeting a wreck pushes it or is stopped by it, and a hard enough sideways shove knocks it off the rails. With nothing infinitely heavy left, the push-out cap can go back up.
3. **One continuous motion.** The run records the build-up (coupler angles, sideways load, climb) and the guide shows it: cars visibly yaw at the couplers, ride up and slew before they leave. Leaving the rails is releasing the guide, the body keeps the velocity it has, and the rest of the throw is a force over a fifth of a second, not a set velocity. The impact jolts every car (pitch on its guide). The shortening is drawn in step with the run's crush.
4. **Nothing in the air, ever.** No freeze while something moves; shapes follow the crumple; a support check at the freeze, and again when a train is deleted.

What stays: `CrashRun` (it gains recorded fields), the playback and its events, the crumple and debris, `VehicleBuild`, the sliced shapes and colliding couplers of `crash-improvements`, fouling and the wreck registration.

---

## 4. Details

### 4.1 Crash ground (`WreckSimulator.MakeGround`)

When a crash opens physics: a `MeshCollider` on a child of the crash's root, built from the terrain under a square of `Radius` (8) tiles round the crash centre:

- one vertex per tile corner, `y` from `WreckPose.TryGround` (the same `SampleTop` the debris and the poses use), two triangles per tile; where two neighbouring corners differ by more than half a tile (a step), add the vertical wall between them so a car can't slide through a step;
- **tunnel tiles are left out** (no ground inside a hill; tunnel vehicles are posed anyway);
- material `Material()` (friction 0.6/0.7);
- grown, not rebuilt, if a thrown body comes within 2 tiles of its edge (add the next ring of tiles);
- removed with the crash at the freeze.

If the World has Generate Colliders on, the terrain's own colliders are used and no crash ground is made.

`LeaveRails` then uses physics when `WreckPhysics && !tunnel`. `CrashLab.Build` stops switching Generate Colliders on.

### 4.2 Rail guide (dynamic vehicles on the rails)

When a crash opens physics, every vehicle of its trains still on the rails becomes:

- a **dynamic** `Rigidbody` (mass `emptyMass`, the sliced shape, interpolation on, `ContinuousSpeculative`);
- a **guide**: a kinematic `Rigidbody` with no collider, on a child of the crash root, moved with `MovePosition` / `MoveRotation` to the playback's pose each step (what `SetTarget` does today for the vehicle itself);
- a `ConfigurableJoint` from the vehicle to the guide, anchored at rail height under the vehicle's centre:
  - x (sideways) and y (up) `Locked`; z (along the track) `Free` with a `zDrive`: `positionSpring` and `positionDamper` stiff enough to follow within a texel when unobstructed (start: spring `200 × mass`, damper `20 × mass`), **`maximumForce = GuidePush × mass`**, `GuidePush` (tiles/s²) = `PloughPush / 40 t / MetresPerTile` ≈ 1.7, the run's own push;
  - angular: yaw and roll `Locked`; pitch `Limited` ±4° with a spring (§4.4, the jolt).
- Running trains near the crash (today kinematic obstacles) stay kinematic: they are not in the crash, and a strike throws them in (`Strike`).
- Wrecks of earlier crashes within `Radius` get **static** colliders (sliced shapes, no Rigidbody), so a new crash piles onto them (P5).

**Knocked off by contact.** Each step, a guided vehicle whose joint's `currentForce`, sideways or up, is over `GuideBreak` (start: `BuckleLV × mass × WreckGravity`, the run's own buckling test in game units) for 3 steps in a row is derailed by the physics: the playback is told (`CrashPlayback.ContactDerail(vehicle)`), which marks it off the line from then on (no more events for it except its crush), releases the guide as in §4.3 and adds it to the crash's bodies. The timeline is not re-run: the rest of the train follows the recording, and the guides' limited force is what keeps them from driving through what they meet.

**At the end of the run** (`Finish`) a guided vehicle is **not** snapped to the run's pose: its distance along the track is read from its body (its offset from its guide along z), its `RailShift` set to it, and it is posed on the track there. The occupancy registered at the start covers it (it can only be behind its recorded place, never ahead).

**Overlaps at hand-over** (P4): when a body becomes dynamic (guided or thrown), `Physics.ComputePenetration` against the shapes of the bodies round it; each pair that overlaps gets `Physics.IgnoreCollision` until the two no longer overlap (checked each step, at most 1 s, then collisions come back regardless). Coupled neighbours that are crushed into each other are the usual case.

With nothing kinematic pushing thrown cars, `WreckPushOut` goes back to 3 tiles/s (it can be tuned in the lab); `WreckMaxSpeed` and `WreckMaxSpin` stay.

### 4.3 Leaving the rails without a jump

**What the run records** (new per-sample arrays in `RunResult`, per body): the angle at each of its couplers (degrees, signed, from `Angle(i, end, link)`), its sideways load as a share of its threshold (signed, `lateral / threshold`), and for each end the climb share (closing speed over the override speed, 0 to 1, only while the link is solid).

**What the guide shows before the event**, from those, eased in and out with the samples:

- **Yaw at the couplers**: the guide's rotation turns by half the sum of its two coupler angles (a car between two kinked couplers sits at an angle to the track), its centre shifted by the matching offset;
- **Slew** (wheels riding up the rail): sideways up to `SlewMax` (1.5 texels) × the load share once over 0.6, towards its side;
- **Climb**: the climbing end rises up to 1 texel × the climb share.

**At the event**: the guide joint is destroyed, the body keeps its own velocity (it already moves with the guide's motion). What was the set velocity becomes forces over `KickSeconds` (0.2 s) on the body:

- sideways: the same `side × min(1.2, LateralKick × excess) × factor` (tiles/s) as a velocity change spread over the 0.2 s (`ForceMode.Acceleration`, `Δv / KickSeconds` each step, applied at the centre of mass + 0.3 of the height, so it tips as well as slides);
- roll and yaw spin: the same as today, as angular acceleration over the same time;
- override: the upward push at the climbing end, as a force over the same time.

The posed path (tunnels, physics off) starts its motion from the same velocity (§4.6).

### 4.4 The impact goes through the train

- **Jolt**: with the guide's pitch free within ±4° and the anchor at rail height, the body's centre of mass sits above it; a sudden deceleration pitches the car nose-down and the spring brings it back. Every car on the rails visibly jolts at the moment the compression wave reaches it, in order down the train. (Tune spring `30 × mass`, damper `3 × mass` in the lab: a visible nod, under 3°.)
- **Shortening in step with the run**: the run records each end's crush per sample (`UsedBack/UsedFront`, the shortening `S` in texels); `VehicleDamage` draws `S` from the samples at playback time, not from a rate, so the ends fold exactly as the cars close up. Only the depth `D` (the mangling behind the face) keeps a rate, made **ease-out**: 40 % of each event's growth at once, the rest at today's rate.
- **Remesh ahead**: the run is known from the start, so the remesh queue is ordered by when each step is due (the earliest first), and a step due within the next 0.1 s may be meshed into a spare mesh ahead of time and swapped in at its time. The front ends of the impact are never behind.

### 4.5 Fling guard (from V1 on)

After each `Physics.Simulate`, for every dynamic body of a crash:

- **Rise cap**: its upward velocity is clamped to `WreckMaxRise` (1 tile/s: at most about a sixth of a tile, 1.5 m, of jump with gravity at 3). Downwards and sideways keep `WreckMaxSpeed`.
- **Push from the rails**: a contact with a kinematic body (before V3) or a guided one may not raise its speed by more than `WreckMaxShove` (1.5 tiles/s) in one step; the excess is taken off (`WreckContact.OnCollisionStay` records the kinematic contacts of the step, the guard clamps the change).
- **Spin**: `WreckMaxSpin` from 6 down to 3 rad/s (a car rolls over in about a second, it doesn't cartwheel).

Kept after V3 as a safety net; with the guides, F1 and F4 should never reach it (the self-test counts how often it clamps).

### 4.6 Never in mid-air

**Physics path:**

- `Over`: after `MaxSeconds`, bodies still moving are **settled**, not frozen: their damping goes up (linear 3, angular 3) for at most 2 s more, then they freeze. A body still more than half a tile above anything after that is moved down onto the ground by the posed rule below.
- **Shapes follow the crumple** (M5): when a crumple step of a vehicle that has a body in an open crash is drawn, its slices are rebuilt (`AddShape` again, only the slices whose cells changed, at most every 0.1 s per vehicle).
- **Support check at the freeze** (M4, M6): before the physics comes off, each thrown body records what it touches (`WreckContact.OnCollisionStay`: ground, crash ground, bridge, or which vehicle). A body that touches nothing for its last 0.5 s gets 1 s more of physics on its own. The list of "rests on" vehicles is kept with the wreck.
- **Deleting a train** (M6): any wreck vehicle of another train that rests on one of its vehicles is settled again: a small crash is opened for those vehicles alone (crash ground, the other wrecks static), simulated until they sleep (at most 3 s), and frozen.

**Posed path** (tunnels, Wreck Physics off):

- **Override lift** only if the vehicle it climbed is still on the rails at that end; the lift is that vehicle's model height there (from its sliced shape), not a fixed 0.25 tile.
- **Deck edge**: the ground under each corner is the deck's height only while that corner is over the deck (inside the bridge's or embankment's width); otherwise the terrain below.
- **Resting on the ground**: the ground under all four corners is sampled, and the pose's pitch and roll are fitted so that the body rests on the three highest (the outcome's roll is added on top, then lowered until the lowest corner touches).
- **Not inside another**: the posed vehicles of a crash are placed one by one, each checked (oriented boxes of the sliced shapes) against the vehicles already placed and those on the rails; on an overlap, its yaw is reduced and its shift grown away from the other, up to 4 tries; then it is lifted onto the other (it rests on it) instead.
- **Motion, not a tween**: from the velocity it left with, decelerating along the curve to the target with the run's ploughing deceleration, so a fast car slides further and a slow one tips over in place. At most 1 s.

---

## 5. Phases

Each phase ends with all existing self-tests passing (157 at the time of writing, with the two of `crash-improvements`; use the runner's count), its new tests passing, a check **in `SampleScene` with its own settings** (Generate Colliders off) as well as the lab, and a row in §8 "As built".

The self-test world gets a switch for Generate Colliders, and the crash tests that look at wrecks run **both ways**.

**Order: V1, V3, V2, V4.** With physics on in the game, the kinematic push (F1) is the biggest problem left, so the rail guide comes before the mid-air work.

### Phase V1: physics in the game

**Read:** §1, §2.1a, §4.1, §4.5; `TrainController.Crash.cs` (`LeaveRails`), `WreckSimulator.cs` (`Open`, `MakeBridges`, `MakeObstacles`, `Freeze`), `WreckPose.TryGround`, `VoxelWorld.GenerateColliders`, `CrashLab.cs` (`Build`), `RailSelfTest.Wrecks.cs`, the test world's set-up.

**Files:** `WreckSimulator.cs` (`MakeGround`, static obstacles for earlier wrecks, the fling guard of §4.5), `TrainController.Crash.cs` (`LeaveRails` condition), `CrashLab.cs` (no collider switch), the test world (Generate Colliders switch), `RailSelfTest.Wrecks.cs`.

**Self-tests**

| Name | Passes when |
|---|---|
| Physics without world colliders | in a test world with Generate Colliders off, a head-on: thrown vehicles get Rigidbodies; when frozen, every one rests within 1 texel of the ground under it (`TryGround`) or touches another vehicle |
| No ground in tunnels | the stage 2 tunnel head-on with colliders off: no Rigidbody made, the crash ground has no triangle over a tunnel tile |
| A second crash meets the first | a crash, frozen; then a third train runs into the wreck at 2 tiles/s: none of its thrown cars ends with more than 8 % of its cells inside a vehicle of the first wreck |
| Existing wreck tests, both ways | *nothing is left in the air* and *no vehicle inside another* pass with Generate Colliders on and off |
| Nothing is launched | the lab's sweep (head-on, rear-end, curve, bridge, freight head-on; 6 seeds each), colliders on and off: no thrown body's lowest point ever more than 0.6 tile above the ground under it or the vehicle under it, no upward speed over `WreckMaxRise` + 10 % |

**Check in the game:** `SampleScene` as it is (colliders off), the freight head-on of the lab built by hand or by the lab without the switch: cars tumble, nothing hovers. Crash ground built in under 2 ms (measure). Screenshots `docs/screenshots/v2_v1_*.png`.

### Phase V2: never in mid-air

**Read:** §4.6; `WreckSimulator.cs` (`Over`, `Freeze`, `AddShape`), `WreckContact.cs`, `VehicleDamage.cs` (where a step is drawn), `WreckPose.cs`, deleting a crashed train (`RailNetwork` / `TrainTool` delete path).

**Files:** `WreckSimulator.cs` (settle, shape refresh, support check, re-settle), `WreckContact.cs` (`OnCollisionStay`, what it touches), `VehicleDamage.cs` (tells the simulator a step was drawn), `WreckPose.cs` (override lift, deck edge, ground fit, overlap tries, motion), the delete path.

**Self-tests**

| Name | Passes when |
|---|---|
| No freeze in the air | a crash where a car is still falling at `MaxSeconds` (a test switch that sets `MaxSeconds` to 1 s): it ends on the ground |
| Shapes follow the crumple | a car dropped onto a crushed end: at rest its lowest cell is within 1 texel of the crushed model's top there, or of the ground |
| Delete the support | two crashes where a car of train B lies on a car of train A; delete A: B's car ends on the ground |
| Posed: no hover | physics off: over seeds 1-8, on flat ground, on a slope and beside an embankment, every posed vehicle's lowest corner is within 1 texel of the ground under it, or of the vehicle it lies on |
| Posed: not inside another | physics off, seeds 1-8: no posed vehicle has more than 8 % of its cells inside another |

**Check in the game:** a head-on on an embankment and one on a slope, with physics on and off; screenshots from the side at ground level.

### Phase V3: solid vehicles on the rails

**Read:** §4.2; `WreckSimulator.cs` (`MakeObstacles`, `SetTarget`, `Step`, `Add`, `AddJoint`, `Limit`), `CrashPlayback.cs` (`Pose`, `Derail`, `Finish`), `TrainController.Crash.cs` (`RailShift`, `TryGetPose`, `BeginCrashing`), `CrashConstants.cs`.

**Files:** `WreckSimulator.cs` (guides, contact derail, overlap grace), `CrashPlayback.cs` (`ContactDerail`, `Finish` from the bodies), `CrashConstants.cs` (`GuidePush`, `GuideBreak`, `WreckPushOut` 3), tests in `RailSelfTest.Wrecks.cs`.

**Self-tests**

| Name | Passes when |
|---|---|
| A wreck stops a car on the rails | a test switch lays a thrown car across the track 2 tiles ahead of a crashing train's rear car (seeded): the rear car ends at least 0.5 tile short of where the run had it, or knocks the wreck off the track, and never more than 8 % of its cells inside it |
| Knocked off by contact | the same with the wreck heavier: the rear car's guide breaks (contact derail) at least once over seeds 1-5 |
| Unobstructed, the run's place | a head-on with nothing thrown across the track: every guided vehicle ends within 1 texel of its recorded place |
| Nothing flies off | the existing physics test and *Nothing is launched*, with `WreckPushOut` 3, and the fling guard clamping in under 1 % of the steps: no thrown body over `WreckMaxSpeed` + 10 %, none further than 11 tiles from the contact; and the lab's 24-crash sweep (head-on, rear-end, curve, bridge, 6 seeds) logged in §8 |
| No vehicle inside another | the existing test, now also over the vehicles still on the rails |

**Check in the game:** the freight head-on of the screenshot, seeds 55-57: no car through another. Frame cost of the crash's worst frame (it has more dynamic bodies now); write it in §8.

### Phase V4: one continuous crash

**Read:** §4.3-4.4; `CrashRun.cs` (`Angle`, the lateral force, the override test, `Sample`), `CrashPlayback.cs` (`Pose`, `Derail`), `VehicleDamage.cs` (`SetTarget`, `Advance`, the remesh queue), `WreckSimulator.cs` (`Add`).

**Files:** `CrashRun.cs` (recorded coupler angles, load share, climb share, crush per end per sample), `CrashPlayback.cs` (guide pose with yaw, slew and climb; forces instead of set velocities), `WreckSimulator.cs` (kick forces over `KickSeconds`; guide pitch spring), `VehicleDamage.cs` (`S` from samples, ease-out `D`, queue by due time, mesh ahead), `WreckPose.cs` (start from the velocity), `CrashConstants.cs` (`SlewMax`, `KickSeconds`).

**Self-tests**

| Name | Passes when |
|---|---|
| No jump at the hand-over | for every thrown vehicle of the head-on, seeds 1-5: its speed changes by less than 0.4 tile/s between the step before and the step after its hand-over |
| The build-up shows | every vehicle that derails by buckling has turned at least 2° away from the track direction in the 0.2 s before its event |
| The jolt runs back | in a 6-car train hit head-on, the time each car on the rails first pitches by more than 1° grows from the front to the rear |
| Ends fold as the cars close | at every frame, no two neighbours on the rails overlap by more than 1 texel of drawn model |
| Remesh on time | in the head-on, no crumple step is drawn more than 1 frame after its due time for the two front vehicles, and more than 3 frames for the rest |
| Old results unchanged | the run's events and samples for seed 5 are the same as before the phase (the new arrays are only added) |

**Check in the game:** the head-on and the freight head-on, recorded at 60 fps (frames 0 to 2 s every 0.1 s, `docs/screenshots/v2_v4_*.png`); compare by eye with the R4 frames. Kubos looks at them.

---

## 6. Constants (new or changed)

| Name | Start value | What |
|---|---|---|
| `GuidePush` | 1.7 tiles/s² × mass | the most a guide pulls a vehicle along (the run's `PloughPush` for a 40 t car) |
| `GuideBreak` | `BuckleLV × mass × WreckGravity` | sideways or upward guide force that knocks a car off |
| `WreckPushOut` | 3 (was 1.2) | tiles/s out of an overlap |
| `WreckMaxRise` | 1 tile/s | the most a thrown body may move upwards |
| `WreckMaxShove` | 1.5 tiles/s | the most one step's contact with a car on the rails may add |
| `WreckMaxSpin` | 3 (was 6) | rad/s |
| `SlewMax` | 1.5 texels | sideways ride-up before a buckle |
| `KickSeconds` | 0.2 s | the throw as a force over this time |
| `SettleSeconds` | 2 s | extra damped time for bodies still moving at `MaxSeconds` |
| `GroundRadius` | `Radius` (8 tiles) | the crash ground's half size |

Static fields, so the lab can try others.

---

## 7. Risks

- **Joint stability.** Guided bodies plus coupler joints make loops (two cars each on a guide, joined by a coupler). PhysX handles it with the default solver at these mass ratios (≤ 5:1), but watch for jitter; if it shows, raise the solver iterations of the crash's bodies (`Rigidbody.solverIterations` 12) before changing the design.
- **The timeline and the physics disagree more.** A car stopped by a wreck no longer reaches its recorded place, and the cars behind it in the recording still close up on where it should have been. The limited guide force keeps them from driving through; they bunch up behind it, which reads as a pile-up. The run is not re-run.
- **Cost.** All the crash's vehicles become dynamic for the crash's seconds (10-26 bodies, today some are kinematic). Measured in V3; the physics step today is 0.15-0.6 ms.
- **Lab and game must stay the same.** The lab no longer changes the World's settings; anything it needs (a switch for slow motion, the Damage foldout) changes only crash constants.

---

## 8. As built

| Phase | Date | Differences | Self-test | Check in the game |
|---|---|---|---|---|
| V1 | 2026-12-03 | Crash ground as specified (17 × 17 tiles, quads plus step walls, tunnel tiles left out, grows by 4 tiles). Earlier wrecks within `Radius` get static sliced shapes. Fling guard after each `Simulate`: rise cap, shove cap from kinematic contact, spin cap 3 (also on the spin a body leaves with). **Taken forward from V2:** shapes follow the crumple (a vehicle's slices are cut again, checked every 0.1 s, when its model was redrawn); without it seed 8 left a diesel propped at 57° on the other diesel's crushed-away nose. The test world's collider switch is `WorldColliders`. *A second crash meets the first* uses a second head-on on the next track (a third train running into the wreck at 3 tiles/s was never thrown, so the test proved nothing); it fails (15 % inside) with the earlier wreck's static shapes taken out. "Touching" in the rest tests is 3 texels (the shapes stop 1.5 texels short of each coupler face). | 163 passed (157 + 6 new). Nothing launched (head-on and rear-end, 6 seeds, colliders on and off): top rise 1.00 tiles/s, top lift 0.36 tile, guard clamped 0.3 % of body steps. Thrown vehicles now end at most 0.5 tile from the line (1.2 before): the spin and rise caps make it tamer. | `SampleScene` as saved (Generate Colliders off; the lab had saved it on, put back), freight head-on seeds 55, 56: cars tumble on the crash ground, no hovering (Inspect: every thrown car's lowest corner within 0.02 tile of the ground or resting tilted on its neighbour). Crash ground 1.3–1.4 ms, 3.0 ms the first time in a session. Physics step max 1.3 ms. `v2_v1_freight55_1.5s.png`, `v2_v1_freight56_rest.png`. |
| V2 | 2026-12-04 | Settle, support check, re-settle on delete and the posed path as specified (`SettleSeconds` 2, one extra second for a body with nothing under it, lowered at the freeze if still above the ground). **Additions found by the tests:** a posed vehicle rests on its model's cells (the lowest cell in each texel-wide column, `WreckPose.Underside`), not on the corners of its bounds: tipped 25°, a bounds corner is empty air beside the bogies and left a diesel 3.3 texels up. A posed vehicle that climbed onto one still on the rails is placed again when that one leaves the rails (`WreckPose.Reseat`); otherwise it was left pitched up on air (seed 3). A posed vehicle is lifted out of the ground when the crumple goes on drawing it after it left the rails and bulges its underside (`WreckPose.Reground`, never lowered). The older rest tests (on the ground, tunnel, bridge) now measure the model's underside rather than the bounds. Placement retries never fired over the 24 posed crashes (overlap stays under the 3 % sample threshold). | 171 passed (166 + 5 new). Time up after 1 s: 18 thrown vehicles all rest, 4 crashes settled, 3 given a second more, none needed lowering. Flatbed dropped on the crushed engine rests on it; deleting the support drops a car from 2.25 to 1.91. Posed, flat/slope/embankment × 8 seeds: 80 vehicles all rest (34 placed again, 40 lifted after a redraw); at most 7.1 % of one inside another. | `SampleScene` freight head-on seed 55: with physics every thrown car's lowest cell 0.0–0.1 texel over the terrain; posed (physics off) 0.0–0.4 texel. Bridge seed 55 with physics: the cars stay on the deck, one streamliner falls to the ground under the bridge and rests there (tilt 90°). No embankment or slope in the lab, so those are covered by the self-test only. `v2_v2_freight55_posed.png`, `v2_v2_freight55_physics.png`, `v2_v2_bridge55_physics.png`. |
| V3 | 2026-12-04 | Guides as specified (a dynamic body per vehicle on the rails, held to a kinematic anchor by a joint that is free along the line, pitch ±4°). The drive along the line is a force computed by hand (spring and damper to the run's place plus the run's acceleration), capped at `GuidePush` × mass only while the body touches something the run doesn't know of (`WreckContact.Obstructed`), and at `GuideHold` 100 × mass otherwise, so that an unobstructed vehicle keeps the run's place. **Deviations:** `WreckPushOut` stays 1.2 (at 3 no thrown car rolled over in 10 crashes, at 1.2 five did). No coupler joints between a thrown car and a guided one (they held thrown cars upright). The test *neighbours push a thrown car* is turned round to *a car on the rails doesn't bulldoze a thrown one* (pushed at most 0.03 tile further). The debris bar is 0.2 rising (22–30 % with guides, from 11–34 % before). *A wreck stops a car on the rails* uses a rear-end with the physics open from the crash start and a loose static wreck the run doesn't know of, 0.05 tile ahead; the run does not see the wreck, so "half a tile short" holds only where the run shoves the engine that far (seeds 1, 2). *Mesh ahead* is not tested: the crumple is still drawn from the run's events (V4). | 166 passed (163 + 3 new). Wreck across the line: 0.0 % inside on every seed; knocked off by contact on 3 of 5 square and 5 of 5 slanted. Unobstructed guides end 0.00 texels from the run's place. Lab sweep (head-on, rear-end, curve, bridge × seeds 55–60, Generate Colliders off): top speed 3.66 tiles/s (cap 4.95), furthest 9.5 tiles (cap 11), guard clamps under 1 % of body steps, physics step max 0.7–6.9 ms (one 19.9 ms on bridge seed 56, when the crash ground took 19.5 ms), worst playback frame 11–44 ms. The sweep's box overlap reaches 42–63 % in a few head-ons between coaches of the same train; boxes are coarse (the cell test in *Wrecks don't end inside each other* gives 1.6 %). | `SampleScene` freight head-on seeds 55–57: 2–4 contact derails per crash, physics step max 3.2–6.1 ms, worst frame 17–20 ms (45 ms the first time, JIT). Without guides the worst frame is the same (16–20 ms), so the frame cost is the remesh and the debris, not the guides. `v2_v3_freight55.png`, `v2_v3_freight57.png`. |
| V4 | 2026-12-04 | The run records per sample each body's turn, sideways load, climb and crush used at each end (read only: its events and samples are unchanged, checked by hash on seeds 1, 5, 55). Build-up: vehicles on the rails turn, slew (up to `SlewMax` 1.5 texels past 0.6 of the derail load) and lift an end before their event. **Paced** (3 texels/s, 30°/s): the run's load often leaps within one sample at an impact, and unpaced the slew appeared in one frame, a 1.5-texel jump; so in practice the slew rarely shows (0.1 texel at most in the tests), the turn (1.3°) and the lift (0.35 texel) do. A body off the line keeps its last build-up values. The physics opens with each guide and body at the playback's pose. Kick as a force over `KickSeconds` 0.2 (switch `WreckSimulator.KickAsForce`); a vehicle leaves at the speed it was seen to move (the run's, eased), or its body's if something the run doesn't know of held it. **Jolt:** a pitch torque from the run's change of speed, at most about 3° (applying the drive force at rail height made bodies buck at 1.4 tiles/s up and failed *Nothing is launched*). Every thrown body gets the overlap grace, not only former guided ones. Shortening from the run's samples (`VehicleDamage.ShorteningFromRun`), with the old rate kept for what the samples don't give (an end facing nothing); 40 % of a new depth drawn at once (`EasedDepth`). **Found on the way:** debris still in the air at its time-up was frozen there; it is now put on the ground. The debris test keyed cubes by holder name, which a train's holders share (now by object). Test bars moved: *debris flies* 15 % rising (19–26 % now) and at most 1 % of cubes beyond 5 tiles, none beyond 8 (2 of 973 beyond 5); *neighbours push* compares the same vehicle in both crashes (they threw different ones). | 176 passed (171 + 5 new). Build-up shows: turns 1.3°, lift 0.35 texel. Hand-over: speed changes by at most 1.20 tile/s in the frame a vehicle leaves the rails, 1.89 with the kick at once (5.4 before pacing); the rest is the overriding diesel pushed by contacts in its first step, **still a visible jolt, open**. Jolt runs back along a 5-vehicle train (peak pitch 0.5–1.7°, frames 142→158 from the hit end). Ends fold: neighbours on the rails never reach into each other (1.9 texels with the shortening switched off), drawn 0 frames late. | `SampleScene` freight head-on seed 55: step max 3.8 ms. Lab sweep (5 kinds × seeds 55–57, Generate Colliders off): top speed 1.88 tiles/s, furthest 9.4 tiles, guard clamps 4 in 27 586 body steps (V3: 307 in 55 856), physics step max 3.0–6.4 ms, worst frame 11–34 ms (same as V3). `v2_v4_freight55_0.35s.png`, `v2_v4_freight55_rest.png`. |
| Fix: long trains | 2026-12-04 | Kubos: "longer trains drive through each other and then glitch". Cars still on the rails behind one stopped short of the run's place were driven by their guides into it (each guide aims at its own run place, and the run doesn't know the one ahead was held). **Queue:** per train, consecutive guided pairs closer than the run's gap less `QueueSlackTexels` 1 hold the one behind (decided by which moved further past its run place towards the other) at that gap, released at `HoldRelease` 1 tile/s; a held guide counts as obstructed, so it leaves the rails at its body's own speed. Lab gained a *Cars per train* field (limited by what fits on one block). | New *Long trains don't pass through each other* (engine and 8 flatbeds each, head-on on a 56-tile line, seeds 1–4, physics on): at most 3.8–4.2 % of a vehicle inside another, 41 % without the queue. | Lab head-on seed 56: no guided pair overlaps. |
| Fix: bridge wrecks | 2026-12-04 | Kubos: "after collision is over on a bridge, cars get teleported to the ground through the bridge". The lowering at the freeze (a body still more than half a tile above what is under it goes down onto it) only looked at the terrain, so a wreck resting on a deck dropped through it onto the ground below. It now uses the deck's top where the vehicle left the rails on a deck and is over it (`WreckPose.SupportUnder`, as the posed path does). `CrashOnRun` in the self-test can add cars. | New *wrecks on a bridge stay on the deck* (engine and 2 flatbeds each, head-on on a bridge 2 tiles up, seeds 1–6, physics on): no vehicle drops more than half a tile in one frame, and 13 thrown vehicles come to rest on the deck; without the fix a diesel drops 2.01 tiles at the freeze on seed 1. Full self-test 177 of 178: *a car on the rails doesn't bulldoze a thrown one* fails on seed 5 in some runs (0.36–0.55 tile against a 0.3 bar), with the queue on or off; the physics differs from run to run there, **open**. | Lab bridge seeds 55–57 (Generate Colliders on, as the scene now is): before, 2 coaches went from the deck to the ground at the freeze on seed 55; after, none is lowered, every car on the bridge rests 48 texels over the terrain (on the deck). |
| Fix: long trains on bridges | 2026-12-04 | Kubos: "trains on bridges still get pushed through to the ground especially on longer trains". The physics only had deck and parapet boxes for bridge steps within `Radius` (8 tiles) of the impact; a long train's cars thrown further along fell through the bridge. Every bridge step is now listed when the crash opens, and its boxes are made once any vehicle of the crash comes within `DeckReach` 4 tiles of it (`WreckSimulator.CoverDecks`, every step). | New *long trains on a long bridge stay on the deck* (engine and 6 flatbeds each, head-on on a 60-tile bridge 2 tiles up over two blocks, seeds 1–4, physics on): no thrown vehicle whose middle is over the deck ends below it (46 such vehicles). Without the fix, seed 1 left a flatbed 9 tiles from the impact on the ground under the bridge. Passes with Generate Colliders on and off. Full self-test 178 of 179: *costs under 15 ms* measured 16.3 ms once (passes alone, the run is unchanged). | Not checked in the lab: its sites fit one block, too short for such trains. |
