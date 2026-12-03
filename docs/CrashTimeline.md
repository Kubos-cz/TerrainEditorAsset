# Crash timeline: a crash that travels through the train (enhancement plan)

Status: **all four phases implemented** (2026-12-02, not committed; §8 is the record of what was built and how it differs). Written in the thread "Plan train collisions and derailment" after Kubos tested the built crash system ([TrainCollisions.md](TrainCollisions.md), stages 1-4 and the performance fix). It changes how a crash unfolds; detection, the Crashed state, deleting, the wreck as occupancy, physics hand-over, voxel damage and debris all stay and are reused.

Read first: [TrainCollisions.md](TrainCollisions.md) §2, §6 and §12 (as built, with the stage notes), and the code it names below.

Hand it to implementing sessions **one phase at a time** (§5). Each phase lists what to read, files, steps, self-tests and a Unity check. Commits only when Kubos asks; commit messages never mention Claude.

---

## 0. What Kubos saw, and what a real crash looks like

**In the game** (Kubos's screenshot, 2026-12-01): two passenger trains, head-on. Every derailed car ends up at the same angle, at the same distance from its neighbour, alternating left, right, left, right, each with its own even carpet of debris. All of it happens in the same frame. "Collision detected, stop, apply math to all cars, done."

**In real crashes** (Kubos's two photos):

- The **front** vehicles take the blow: they crumple, climb over each other or are shoved aside.
- The derailment **runs back through the train over a few seconds**. The cars behind are still moving at speed; each one hits the pile in front, and the force goes sideways where it can. Cars jackknife into a zigzag, but an **irregular** one: some angles are slight, some are 90°, two cars may fold to the same side, one lies on its side, one stands upright across the track.
- The pile is **dense near the impact** and the **rear of the train is still on the rails**, often undamaged: the energy was used up before the wave reached it.
- Debris lies where things broke (the crushed ends, where a car hit the ground), not in even carpets.

---

## 1. Why the game looks like that (diagnosis from the code)

| # | Where | What it does | What it causes |
|---|---|---|---|
| D1 | `RailNetwork.Collide` → `CrashChain.Run` → `ApplyCrash` → `EnterCrashed` | The chain simulates up to 1 s of crash, but **inside one call**. Its result is applied in the same frame: every train stops dead (`Speed = 0`) and every derailing vehicle leaves the rails at once. | Nothing travels through the train. The rear doesn't keep rolling into the front. All cars move at the same moment. |
| D2 | `CrashChain` | The only places energy can go are the vehicle ends' crush zones. The chain ends when the closing speeds are gone, so a long train simply crushes all its ends (or goes solid) and stops. There are no brakes and no derailing **during** the chain: a car that would have left the line still transmits force to the next. | The peak force is about the same for every vehicle, so the buckling test is passed by all of them or by none. Stage 1 found all four vehicles at condition 0. |
| D3 | `Derailment.Decide` | The side is `start` for even vehicles and `-start` for odd ones: a **perfect** zigzag. The imperfection angle is random in size but never in sign, and the geometry is the same for every car on straight track. | The even left-right-left-right pattern. |
| D4 | `RailNetwork.Derail` | The same kick formula for every car: sideways `min(1.5, 0.25 × severity)`, yaw spin `0.6 × min(1, severity/10)`, roll spin a fixed 1.5. `severity` is the chain's ΔV, which is almost the same for every car of a train that ends at one common speed. | Every car is thrown the same distance and turns by the same amount. |
| D5 | `WreckSimulator.AddJoint` | Every coupler joint has the same limits (35° on all three axes) and break force rule. | The joints fold every pair of cars the same way. |
| D6 | `TrainController.ShowDamage` | Debris for every vehicle is made at the crash moment, from cells all over the damaged parts, flying out in random directions at the same speeds, up to the 400 cap each. | Even debris carpets beside every car. |

So the fix is not more randomness alone. The crash has to become a **process in time**, in which each car's fate depends on what happened to the cars in front of it, with a little seeded variation in each car to break the symmetry.

---

## 2. The idea

**A crash timeline (`CrashRun`).** When a crash is detected, simulate the whole crash along the track, from the impact until the last car has stopped or left the line (at most 8 s), and record it. Then **play it back** in real time: the vehicles still on the rails move along the track as recorded, and each derailing vehicle is handed to physics **at the moment it derails**, with its speed at that moment. Its neighbours still on the rails keep pushing it, as kinematic bodies moved by the playback, so the folding happens in the physics.

Inside the timeline, unlike today's chain:

1. **All vehicles keep their own speed.** The rear cars keep rolling until the wave of compression reaches them.
2. **Brakes.** The impact breaks the brake pipe: every car on the rails brakes, at a share of its train's braking.
3. **Derailment is decided every step, per car**, from the forces at that moment. A derailed car **leaves the line**: it now resists only by ploughing (ground friction) and by being pushed aside. Once it has been pushed far enough sideways, the cars on either side of it can close up and **hit each other**. That is the next impact, and it is how the crash travels down the train.
4. **The angle at each coupler grows** once one of its cars has derailed (it slews), so the next car is pushed sideways harder and derails too, mostly to the other side (the zigzag), sometimes to the same side (a pile), with seeded odds.
5. **Each vehicle has its own seeded "build"**: strength, crush length, how easily it derails, how easily it rolls over, how far it slides. ±20-30 %. Real cars differ in load, wear and wheel state; that is what makes one car stay upright and the next roll over.
6. When the energy is used up, the rest of the train **stays on the rails**, stopped by its brakes and the pile in front.

**What stays:** contact detection, the Crashed state and deleting, the wreck as occupancy and fouling, `WreckSimulator` (extended), `WreckPose` (for tunnels and physics off), `VehicleDamage` and `CrashDebris` (fed by events instead of all at once).

**Why record first and play back** rather than simulating the train in step with the frame: the timeline is pure, repeatable C#, so the self-tests can check it exactly (same seed, same crash), and the 1-D part costs a millisecond or two once. Physics stays a one-way consumer of it: the playback pushes thrown cars, but the thrown cars don't push back into the timeline. A thrown car's effect on the line is modelled inside the timeline (ploughing, being pushed aside), so the two agree closely enough to look right.

### 2.1 Timeline of a full-speed head-on (what we want to see)

| Time | What happens |
|---|---|
| 0.00 s | The engines meet. Cab ends crush. |
| 0.05-0.2 s | Cab crush used up; the link goes solid; the lighter engine (or a seeded pick between equals) overrides: its nose rises. The second vehicles slam into the engines. |
| 0.2-0.6 s | The second cars' couplers bend; they derail sideways and slew, pushed by the third cars. |
| 0.6-1.5 s | The wave reaches the third and fourth cars at lower force: some derail at small angles, one maybe to the same side. |
| 1.5-3 s | The rest of each train brakes to a stop, couplers bunched, on the rails. Thrown cars slide, roll, settle. |
| ≤ 8 s | Physics settles; the wreck freezes and is registered. |

---

## 3. The model in detail (`CrashRun`)

Units inside: metres, kilograms, newtons, seconds, as in `CrashChain`. Tuning numbers go in `CrashConstants` (new section "Timeline").

### 3.1 Bodies and the line

- One body per vehicle of every train in the crash, ordered along the chain axis exactly as `RailNetwork.AddSide` orders them today (A from far end to touching end, then B). A train that was already `Crashed`, or one hit from the side, adds only its touching vehicle, at speed 0, as now.
- Each body is **on the line** or **off it** (derailed). The **line** is the list of on-line bodies in order; links exist only between neighbours **in the line**. When a body leaves the line for good (§3.5), its two line neighbours become neighbours, with a link that starts with whatever gap is between them (uncoupled: they can only push).
- Starting state: positions and velocities as `CrashChain.Run` sets them today.

### 3.2 A vehicle's build (seeded variation)

For each vehicle, from `System.Random(seed * 7919 + chainIndex)`, each factor uniform in its range:

| Factor | Range | Multiplies |
|---|---|---|
| `Strength` | 0.8-1.2 | both ends' yield force and `DestroyForce` |
| `Crush` | 0.8-1.2 | both ends' crush length |
| `Grip` | 0.75-1.25 | the buckling threshold `BuckleLV` (how hard it is to push off the rails) |
| `Climb` | 0.8-1.3 | `OverrideSpeed` |
| `Roll` | 0.6-1.4 | `OverturnSpeed` (§4.3): how easily it rolls on its side |
| `Slide` | 0.7-1.3 | `PloughDecel` |

And for each link between neighbours: `Imperfection` drawn from a normal distribution (Box-Muller), mean 0, standard deviation `CrashConstants.Imperfection` (1.5°), **with its own sign**; and `Breaker`, 0.7-1.3, on `CouplerBreak`.

### 3.3 Forces each step (`TimelineStep = 0.001 s`)

1. **Links**: the existing compression and tension law of `CrashChain` (elastic, yield and crush on the weaker end with room, solid, damping, coupler slack and break), moved into a shared static method `ChainLink.Force(...)` so both use one implementation. Yields, crush lengths and break forces use the factors above.
2. **Ploughing links**: a link where either body is off the line pushes with at most `PloughPush × min(build Strength of the two)` (`PloughPush = 0.6e6` N): no crush beyond that, no tension (the coupler is assumed gone or swung aside). Accumulate the link's **push travel**: the compression it took beyond touching.
3. **Brakes**: every on-line body gets a braking force against its motion of `BrakeShare × train braking × MetresPerTile × mass` (`BrakeShare = 0.4`; the trains' braking is 1.5 tiles/s², so 5.4 m/s²), not more than stops it this step. From t = 0 for every train in the crash.
4. **Ploughing**: every off-line body gets `PloughDecel × Slide × mass` against its motion (`PloughDecel = 4.0` m/s²), not more than stops it.
5. Integrate as `CrashChain` does (semi-implicit Euler).

### 3.4 Derailment, checked every step for each on-line body

- **Lateral force**: for each of its two line links with compression force `F > 0`: angle `θ = geometric angle between the two vehicles at the start` (as today, clamped to `MaxCouplerAngle`) `+ link Imperfection + Kink`, signed (+ = pushes this vehicle to its right). `Kink` is 0 while both bodies are on the line. Once the neighbour on that link is off the line, it is `kinkSign × min(KinkMax, KinkRate × pushTravel)` with `KinkMax = 40°`, `KinkRate = 60°/m`. `kinkSign` is fixed when the neighbour derails: `-neighbourSide` with probability `ZigzagOdds = 0.7`, else `+neighbourSide`. Lateral = `Σ F × sin θ` (signed).
- **Buckle**: `|lateral| > BuckleLV × Grip × mass × g` on **three steps in a row** (so a spike of one step doesn't count). Side = sign of lateral.
- **Override**: a link goes solid with closing speed above `OverrideSpeed × Climb` of the lighter body: the lighter one derails (mode Override), unless their masses are within 20 % of each other, when a seeded coin decides which. Side: seeded.
- **Destroyed**: structure force (without damping) above `DestroyForce × Strength`: condition 0, mode Destroyed, side = sign of its last lateral force (seeded if 0).
- **Ran off the end** (new, append `DerailMode.RanOff`): the body's front would pass the end of the track available to it in the playback (§4.1). Side seeded.
- When a body derails: record a **Derail event** (time, body, mode, side, its velocity, and `excess = |lateral| / threshold`, at least 1). It leaves the line (off-line, ploughing links to its neighbours).

### 3.5 Leaving the line for good

An off-line body is removed from the line once the push travel on its link with a line neighbour exceeds `ExitTravel = 0.5 × its length` (it has been shoved aside), or its own speed and every neighbour's closing speed are below `RestSpeed`. Its two line neighbours then get a direct link (uncoupled, starting from their current gap). This is what lets the cars behind run into the pile.

### 3.6 Events and records

- **Samples**: every `1/60 s`, each body's position `x` and velocity `v`, and whether it is on the line.
- **Events**, in time order: `Crush` (body, end, crush in metres, when it has grown by at least one visible texel since the last one: `VehicleDamage.Texels(m)` steps), `Derail` (§3.4), `Break` (a link, when a coupler breaks), `Rest` (when the run ends).
- **End**: when every on-line body's speed is below `RestSpeed = 0.02 m/s` and every link's closing speed is below it, or after `TimelineMax = 8 s`.
- **Damage**: each vehicle's condition is computed at the end exactly as `ApplyCrash` does today, from the energy its ends absorbed, plus the factors (destroyed if its structure force passed `DestroyForce × Strength`).

### 3.7 Cost

Two trains of 13 vehicles, 8 s at 1 ms steps: 26 × 8,000 = 208,000 link updates, about 1-2 ms of C#, once per crash. Samples: 26 × 480 pairs of floats. If a run measures over 4 ms, compute it over two frames (the crash shows nothing new in the first frame anyway); not expected to be needed.

---

## 4. Playing it back

### 4.1 Along the track

- New `TrainState.Crashing` (appended). A crashing train is not driven: `Tick` hands it to the playback and returns. `HasWarning` is true; `StateText` says "Crashing". The train window behaves as for `Crashed` (Delete works and ends the playback for it).
- Each on-line vehicle's centre offset behind its train's front is `o(t) = o(0) - σ × (x(t) - x(0)) / MetresPerTile`, where `σ = +1` when chain +x points the way the train's front faces (train A touching with its front, or train B touching with its rear) and `-1` otherwise. Its pose is computed as `PlaceModel` does, from its two bogies at `o(t) ± bogieSpacing / 2`, with `BehindFront`.
- Vehicles can move **ahead of the train's front** (a train shoved forward). Before playback, extend the occupied path: `AdvanceFront(maxAhead, false)` where `maxAhead` is the largest forward travel of the leading vehicle in the record, then add `maxAhead` to every `o(0)`. If `AdvanceFront` returns less (an open end), the timeline must know: compute the run with each train's **available track ahead** as an input, and make a body that reaches it derail (`RanOff`, §3.4).
- Playback time `t` advances by `Time.deltaTime × CrashTimeScale` (`CrashTimeScale = 1`, a knob for slow motion; see Q1). Positions are interpolated linearly between samples.

### 4.2 Hand-over at the moment of derailment

When `t` passes a Derail event:

- the vehicle's pose at that moment is its on-track pose (it is on the line up to then);
- it leaves the rails through the existing `TrainController.LeaveRails`, with velocity = its sampled `v` along its chain axis (as `RailNetwork.Derail` computes it today), plus the hand-over kicks of §4.3;
- **physics**: `WreckSimulator.Add(crash, body)` (new; today it only has `Begin` with every body at once): the vehicle becomes dynamic; it gets joints to its neighbours whose link hasn't broken (§4.4);
- **no physics** (tunnel, physics off, colliders off): `WreckPose` as now, its easing starting at this moment.

### 4.3 Hand-over kicks (replace the formula in `RailNetwork.Derail`)

All in tiles and seconds; `f` is a seeded factor 0.6-1.4 per vehicle.

- **Sideways**: `side × min(1.2, LateralKick × excess) × f` along the vehicle's right, `LateralKick = 0.35`.
- **Yaw**: none added. The yaw comes from the kinematic neighbour still pushing it through the joint (that is the jackknife). A small seeded `±0.3` rad/s only.
- **Roll over**: if the sideways speed is above `OverturnSpeed × Roll` (`OverturnSpeed = 0.6`), or the mode is Destroyed: a roll spin of `1.0-2.0` rad/s (seeded) about its forward, towards its side. Otherwise none: it stays upright or tilts only as the ground makes it.
- **Override**: an upward impulse **at the overriding end** (the end towards the link that went solid), `AddForceAtPosition(up × mass × 0.8, end, ForceMode.Impulse)`: the nose rises and climbs, instead of the whole car hopping.

### 4.4 Couplings in physics

- Neighbours still on the line are **kinematic** bodies for the length of the crash (as `MakeObstacles` does today), **moved by the playback with `Rigidbody.MovePosition` and `MoveRotation`** before each `Physics.Simulate`, so they carry their speed into the contact and the joint. Today they stand still.
- Joint per link, varied per link (seeded): yaw (`angularYLimit`) 30-60°, pitch (`angularX`) 8-20°, roll (`angularZ`) 5-15°, with a `SoftJointLimitSpring` (spring `40 × mass`, damper `4 × mass`) so the limits give a little; `breakForce` = today's rule × the link's `Breaker`.
- A link whose coupler broke in the timeline before the hand-over gets no joint (as today with `Broken`).

### 4.5 Damage and debris from events

- **Crush** events drive the voxel damage: `VehicleDamage.CrushTo(end, texels)` (new: crushes up to a total, so it can be called as the crush grows) and `RebuildSoon()`. The crumpling is visible as it happens.
- **Debris** comes from what each crush step knocked off, at that moment, from the crushed end: position = the removed cells; velocity = the vehicle's velocity then + the end's outward direction × 0.3-1.0 + sideways ±0.6 + up 0.3-1.0 (seeded). No more cells from all over the vehicle at t = 0.
- **Ground hits**: a thrown vehicle that hits the terrain with relative speed above 1.5 tiles/s (`WreckContact`) gets a `Dent` at the contact and up to 20 debris cubes there.
- The cap stays 400 cubes per vehicle; a lightly hit car now makes few or none.

### 4.6 The end

When playback time passes the Rest event and `WreckSimulator` has frozen the crash (or nothing was thrown): `EnterCrashed()` and `RegisterWreck()`, as today. During the run, the trains' body and occupancy are what they were at the impact plus the extension ahead (§4.1), registered once at the start, so the signals around are at Stop the whole time.

---

## 5. Phases

Each phase ends with all existing self-tests passing (115 at the time of writing; the crash tests whose expectations change are listed per phase), its new tests passing, a Unity check, and a row in §8 "As built".

### Phase R1: the timeline model (no visible change yet)

**Read:** §1-3; `CrashChain.cs`, `CrashConstants.cs`, `Derailment.cs`, `RailNetwork.Crashes.cs` (`Collide`, `AddSide`), `RailSelfTest.Crashes.cs`.

**Files:** new `Rails/Crash/CrashRun.cs` (pure C#, like `CrashChain`), `Rails/Crash/ChainLink.cs` (the link law, moved out of `CrashChain`), `Rails/Crash/VehicleBuild.cs` (the seeded factors). Changed: `CrashChain.cs` (calls `ChainLink.Force`, otherwise unchanged), `CrashConstants.cs` (Timeline section: `TimelineStep 0.001`, `TimelineMax 8`, `SampleRate 60`, `RestSpeed 0.02`, `BrakeShare 0.4`, `PloughDecel 4.0`, `PloughPush 0.6e6`, `KinkMax 40`, `KinkRate 60`, `ZigzagOdds 0.7`, `ExitTravel 0.5`, `LateralKick 0.35`, `OverturnSpeed 0.6`, `CrashTimeScale 1`), `Derailment.cs` (`DerailMode.RanOff` appended), new partial test file `RailSelfTest.Timeline.cs`.

**Steps**
1. Move the link law out of `CrashChain.Run` into `ChainLink.Force(ref LinkState, BodyEnd i, BodyEnd j, ...)` returning the force and updating crush and energy. `CrashChain` must give exactly the same results as before (its tests stay green).
2. Write `CrashRun.Run(RunInput input)`: `RunInput` = the `ChainBody[]` and `coupled[]` that `AddSide` builds today, plus per body: braking (m/s²), the train's available track ahead and behind (m, along chain +x and -x for each end), the start angle to each neighbour (degrees, signed: + = the neighbour turns right), and the seed. Output `RunResult`: `Samples` (per sample time: x and v per body, on-line flags), `Events` (list, time-ordered), per-body condition inputs (energy, structure peak), crush per end, broken links, `Duration`, and energy totals (`CrushWork`, `DampingWork`, `BrakeWork`, `PloughWork`, `FinalKinetic`) for the bookkeeping test.
3. Implement §3.2-3.6 exactly.

**Self-tests (`RailSelfTest.Timeline.cs`, pure `CrashRun` calls, no world)**

| Name | Set-up | Passes when |
|---|---|---|
| Same seed, same crash | the head-on below, run twice with seed 5 | identical event lists and samples |
| Energy is accounted for | head-on, two trains of an engine (195 t) and 5 coaches (40 t), each at 3 tiles/s | initial kinetic energy = crush + damping + brake + plough work + final kinetic energy, within 2 % (the elastic energy left in the links is under that) |
| Derailments are spread in time | same | the Derail events span at least 0.6 s; the first comes within 0.3 s |
| The wave runs back | same | for each train, the mean time of its Derail events grows with distance from the contact (Spearman rank correlation > 0.5) |
| The rear stays on the rails | same, and a rear-end at 3 tiles/s into a standing train of 6 | in each train at least its last vehicle never derails |
| The rear keeps rolling | same head-on | the last coach of each train still has more than half its speed 0.15 s after the impact |
| Not a perfect zigzag | the head-on with seeds 1-10 | in at least 3 of the 10, two vehicles that derail one after the other in a train go to the same side |
| A shunt stays a shunt | 0.5 tiles/s into a standing train | no Derail events; conditions above 90 |
| Ran off the end | a train pushed forward with 1 tile of track ahead | its leading vehicle derails with `RanOff` |
| Cost | the head-on with two 13-vehicle trains | `CrashRun.Run` under 5 ms |

Tuning: if a test about the crash's shape (spread, wave, rear, zigzag) fails, tune the Timeline constants within ±50 % before changing a test, and record the final values in §8.

**Unity check:** none (no visible change). Log the event list of the screenshot's crash (two of the passenger trains, head-on) to the console with a menu item *Tools > Voxel Terrain > Log Crash Timeline* and paste it in §8.

### Phase R2: playback on the rails, timed hand-over

**Read:** §4; `TrainController.cs` (`Tick`, `PlaceModel`), `TrainController.Path.cs` (`AdvanceFront`, `BehindFront`), `TrainController.Crash.cs` (`ApplyCrash`, `EnterCrashed`, `LeaveRails`, `ShowDamage`), `RailNetwork.Crashes.cs` (`Collide`, `Derail`), `WreckSimulator.cs` (`Begin`, `MakeObstacles`, `Step`, `Freeze`), `RailScreens.StateText`, `TrainWindow`.

**Files:** new `Rails/Crash/CrashPlayback.cs` (a plain class held by the network: the run, the trains, playback time, the next event index). Changed: `TrainController.cs` (`TrainState.Crashing`, `Tick`), `TrainController.Crash.cs`, `RailNetwork.Crashes.cs` (`Collide` builds a `RunInput`, starts a playback; `Derail` is replaced by per-event hand-over; a `TickPlaybacks(dt)` called from `LateUpdate` and from the self-test's `SimulateNetwork`), `WreckSimulator.cs` (`Add`, crash stays open while a playback runs), `RailScreens.cs`, `TrainWindow.cs`.

**Steps**
1. `Collide`: build `RunInput` (as `AddSide` does, plus braking, start angles from the vehicles' forwards, available track from `Network.TryDistanceToEnd` along each end), run `CrashRun`, extend each train's path ahead (§4.1), set both trains `Crashing`, register body and occupancy once (§4.6), store the playback.
2. `TickPlaybacks(dt)`: advance `t`; pose every on-line vehicle (§4.1); fire events up to `t` in order: Crush → §4.5; Derail → §4.2 (kicks from §4.3); Break → remember for joints; Rest → mark done. When done and the physics crash is frozen: `ApplyCrash` conditions (from the run), `EnterCrashed`, `RegisterWreck`.
3. `WreckSimulator`: split `Begin` into `Open(trains)` (obstacle bodies for the trains' vehicles and nearby trains, bridges) and `Add(body)` (make dynamic, joints to neighbours with rigidbodies). `Over` is false while the playback is running. `MaxSeconds` counts from the last `Add`.
4. Deleting a crashing train ends its playback (the other train's playback carries on without it; its kinematic neighbour simply disappears).

**Self-tests (in `RailSelfTest.Crashes.cs`, world-based)**

| Name | Passes when |
|---|---|
| Crashing, then Crashed | head-on: both trains `Crashing` right after contact, `Crashed` after the run and the freeze; occupancy registered throughout |
| Smooth playback | every frame, every on-line vehicle moves less than `max speed × dt + 0.05` tile; no two neighbours' bodies overlap by more than their crush |
| Hand-over on time | each vehicle gets its Rigidbody (or `WreckPose`) in the frame its Derail event's time is passed, not earlier |
| Tunnel crash still poses | the stage 2 tunnel head-on: no Rigidbody, vehicles posed at their event times |
| Delete during the crash | deleting one train mid-playback: no exception; the other ends `Crashed` |

Existing tests that change: the stage 1-3 crash tests that check state right after contact now expect `Crashing` first; they step until the run ends. Write in §8 which ones were changed and why.

**Unity check:** the screenshot's layout (two passenger trains on the double track, head-on). Record frames at 0, 0.25, 0.5, 1, 2, 4 s (`docs/screenshots/timeline_*.png`): the derailment must visibly start at the impact and travel back; the rear cars must end on the rails.

### Phase R3: physics that folds the train

**Read:** §4.3-4.4; `WreckSimulator.cs` (`AddJoint`, `MakeObstacles`, `Step`), `WreckContact.cs`.

**Files:** changed `WreckSimulator.cs`, `WreckContact.cs`, `CrashPlayback.cs`.

**Steps**
1. Kinematic neighbours moved with `MovePosition` / `MoveRotation` from the playback, before each `Physics.Simulate` (`WreckSimulator.Step` asks the playback for the poses at the physics step's time).
2. Varied joints and soft limits (§4.4).
3. Hand-over kicks (§4.3) instead of the old formula; override impulse at the end.
4. Ground hits: dent and a small debris burst (§4.5).

**Self-tests**

| Name | Passes when |
|---|---|
| Neighbours push | in the head-on, a thrown car whose rear neighbour stays on the line moves at least 0.3 tile further along the track after its hand-over than the same car with the neighbour made static (a test switch) |
| Not all the same | over the thrown cars of the head-on, the final yaw relative to the track has a standard deviation above 15°, and their distances from the track differ by more than 0.3 tile between the nearest and furthest |
| Some stay upright | across seeds 1-10, both upright (roll under 30°) and rolled (over 60°) thrown cars occur |

**Unity check:** the same layout as R2 and a rear-end into a standing train on a curve. Compare by eye with Kubos's photos: a dense, irregular pile near the impact, a mix of angles, a car or two on its side, the rear on the rails. Screenshots `docs/screenshots/timeline_r3_*.png`.

### Phase R4: debris from events, and a crash lab

**Read:** §4.5; `TrainController.ShowDamage`, `VehicleDamage.cs`, `CrashDebris.cs`.

**Files:** changed `VehicleDamage.cs` (`CrushTo`), `TrainController.Crash.cs` (`ShowDamage` split into per-event calls), `CrashDebris.cs` (adding cubes over time). New editor menu `Editor/Placement/CrashLab.cs`.

**Steps**
1. `CrushTo(end, texels)` and per-event debris (§4.5); remove the all-at-once path.
2. **Crash lab**: *Tools > Voxel Terrain > Crash Lab* (Play mode): builds a straight double track and a curve in front of the camera, and buttons (an `RTSWindow`) for *Head-on*, *Rear-end*, *On a curve*, *On a bridge*, a seed field, *Slow motion* (sets `CrashTimeScale` to 0.3 while on) and *Reset*. It is for Kubos to look at crashes and for tuning; not part of the game.

**Self-tests**

| Name | Passes when |
|---|---|
| Debris where it broke | 1 s after the head-on, at least 70 % of the debris cubes of each damaged vehicle are within 1.5 tiles of one of its crushed ends or a ground hit |
| Light damage, little debris | a car with condition above 80 has at most 40 cubes |

**Unity check:** the crash lab's four crashes, normal speed and slow motion; screenshots in §8. Kubos looks at them.

---

## 6. Open questions for Kubos

| # | Question | Recommendation |
|---|---|---|
| Q1 | Should crashes play in **slow motion** in the game (for example at 40 % speed for their first 2 seconds), or at normal speed, with slow motion only in the crash lab? | Normal speed in the game; slow motion in the lab. A real crash is over in a few seconds, and the game's camera is far away. |
| Q2 | Should the camera do anything when a crash happens (a message, a "go to crash" button), or stay silent? | A short message "Train 3 and Train 5 collided" with a button to look at it. Small, and you would otherwise miss most crashes. |

Neither blocks Phase R1.

---

## 7. Risks

- **Tuning.** The look depends on about a dozen constants. The self-tests pin down the shape (spread, wave, rear on rails, variety), not exact numbers, and the crash lab is there to tune by eye.
- **One-way coupling.** Physics doesn't push back into the timeline. If a thrown car snags in the physics but the timeline had it pushed aside, the kinematic neighbour drives through it. The soft joints and the timeline's ploughing make this rare; if it shows, the next step is to read the joint's `currentForce` and feed it into a live (not pre-recorded) timeline. Not planned now.
- **Performance.** Thrown cars now appear over 1-2 s instead of in one frame, which spreads the first-step cost (about 4 ms today) over several frames. The kinematic neighbours moved each step add a little; measure in R3.

---

## 8. As built

| Phase | Date | Differences | Self-test | Unity check |
|---|---|---|---|---|
| R1 | 2026-12-02 | See "Phase notes" below | 125/125 (115 before, 10 new) | none (no visible change); `Tools > Voxel Terrain > Log Crash Timeline` logs a run |
| R2 | 2026-12-02 | See "Phase notes" below | 130/130 (5 new; one old test changed) | Two trains (E9 and 4 coaches each) head-on, frames at 0, 0.25, 0.5, 1, 2 and 4 s: the engines leave the rails at the impact, the cars behind slide on and some are thrown over the next second, the rear cars end on the rails. `screenshots/timeline_frames.png` |
| R3 | 2026-12-02 | See "Phase notes" below | 133/133 (3 new) | The same crash with the neighbours carried: no more car yanked far away at the first frame. 4 thrown cars in the test crash lie between 0° and 180° to the track and 3 tiles apart; over 10 seeds 32 of 42 thrown cars end upright, 9 on their side. `screenshots/timeline_frames.png` |
| R4 | 2026-12-02 | See "Phase notes" below | 135/135 (2 new) | The crash lab's four crashes (head-on, rear-end, on a curve, on a bridge, frames at 0.3, 1, 2.5 and 6 s of the crash): `screenshots/timeline_r4_headon.png`, `_rearend.png`, `_curve.png`, `_bridge.png`. Frame cost with 22 trains crashing in one frame: the first 2 s average 5 ms (peak 33 ms) against 9 ms (peak 44 ms) before the timeline |

### Phase notes

**R1: the model.**

- The link law is moved into `ChainLink` (compression, crush, solid, damping, pull) and `CrashChain` calls it; its tests and results are unchanged. `CrashRun` is in `Rails/Crash/CrashRun.cs`, the seeded builds in `VehicleBuild.cs`, a head-on input and a log in `Editor/Placement/CrashRunSamples.cs`.
- The lateral force that bends the line, and the "destroyed" test, use the **structure force without the damping** (as already decided for stage 1): the damping is a spike of the first millisecond that is not a load, and with it every vehicle buckled at impact.
- **Tuning** (the plan allows ±50 %): `KinkMax` 40 to 60 and `KinkRate` 60 to 90 (a head-on of two 6-vehicle trains then derails 4 cars of each, spread over 3 to 4 s, instead of 2 or 3 in a hurry). The Timeline constants `BrakeShare`, `PloughDecel`, `PloughPush`, `KinkMax`, `KinkRate`, `ZigzagOdds`, `ExitTravel` are `static` fields, not `const`, so the crash lab or a script can try other values.
- **Cost:** the run steps at 1 ms during an impact and 5 ms while nothing closes at over 6 m/s (`QuietStepFactor`, `ImpactSpeed`); 26 vehicles take about 11 ms in the Editor (Mono, debug), so the plan's 5 ms test is 15 ms here; compiled it should be a few times less. A crash costs that once.
- Tests changed from the plan: *A shunt stays a shunt* runs at 0.5 tiles/s and asks for no derailment and every vehicle above 75 (the chain law takes about 20 % of an end at that speed; below the bump speed, 0.3, nothing is damaged); *Ran off the end* is two bodies, an engine at 1.5 tiles/s shoving a standing coach along one tile (in a longer train the cars derail before the leader moves).
- Not in the plan, added: `DerailMode.RanOff`, `RunEvent.End` (which end an override went over with), `RunResult.Capacity`.

**R2 and R3: playback and physics.**

- `TrainState.Crashing`. `TrainController.IsCrashed` is now true for both states, so everything that treated a crashed train as frozen (the window, placing, the contact check) does the same while it plays. **The train becomes `Crashed` when the run ends**, not when the physics freezes (the wreck is registered then). The delivery of the damage (conditions, crush) is at the end of the run as in the plan.
- The old `Derailment.Decide` and the chain-based `ApplyCrash` are no longer called by the game (the timeline decides); `Derailment` stays for its stage 2 tests.
- Vehicles shoved along the rails carry a `RailShift` (tiles ahead of their place in the consist), and the train a `crashShift`: its path is extended ahead and behind for the furthest the run shoves a vehicle, without trimming it, and its occupancy and body are registered once for that (so the signals round it are at Stop while it plays).
- With physics open (the first derailment that needs it), every vehicle of the crash's trains and the running trains near becomes a kinematic body; the ones on the rails are carried to the playback's pose by `Rigidbody.MovePosition` a share of the way each physics step, so they hand their speed to what they touch. `WreckSimulator.Open`, `Add` and `Release` replace `Begin`; `Add` makes the vehicle dynamic and joins it to its neighbours (varied limits, soft stops, varied break force). The crash stays open until the playback is over and the bodies sleep, or 8 s after the last vehicle was added.
- Kicks (§4.3) are made in `CrashPlayback.Derail` from the event: sideways `side x min(1.2, 0.35 x excess) x f`, a little yaw, a roll spin when the sideways speed is over `0.6 x Roll` or the vehicle is destroyed (towards its side, as in stage 2), an upward impulse at the end an override went over.
- Tests: only *Rear-end crash* changed (the far engine of the standing train is hurt least; the old check that the last car had the lowest condition came from the one-frame chain). The other crash tests wait for `Crashed` and pass unchanged. New: Crashing then Crashed, smooth playback, hand-over on time (physics and tunnel pose), delete during the crash; neighbours push, not all the same, some upright and some rolled.
- The Rigidbodies of a thrown vehicle's neighbours that are not carried (`StaticNeighbours`, a test switch) prove the carry: a thrown car ends 0.3 tile or more further along the line when its neighbour is carried.

**R4: debris and the lab.**

- A crush event (a visible texel more) crumples that end now (`VehicleDamage.CrushTo`) and sends the pieces off that end; a destroyed vehicle breaks up at its derailment; a thrown vehicle hitting the ground at over 1.5 tiles/s gets a dent and up to 20 cubes chipped off (`TrainController.GroundHit`). One debris mesh per vehicle, at most 400 cubes. At the end of the run `ShowDamage` writes what the events didn't show.
- Debris cubes slow down in the air (1.5 per second): without it, a second after a crash fewer than 70 % were still near the ends they came from.
- **The crash lab is an Editor window** (*Tools > Voxel Terrain > Crash Lab*: Head-on, Rear-end, On a curve, On a bridge, seed, slow motion 30 %, Reset), not an `RTSWindow`: it is not part of the game, and an Editor window needed no UI skin. It switches the World's colliders on (the sample scene has them off) and puts the camera on the crash.
- `CrashConstants.CrashTimeScale` and `WreckSimulator.StaticNeighbours` are static, so they are reset when Play starts.
- **Q1 and Q2:** I took the recommendations: normal speed in the game, slow motion only in the lab. The "Train 3 and Train 5 collided" message with a go-to button (Q2) is not built; it is not part of the four phases.
- Not checked: a crash on a real double-track line with signals, wrecks on a switch or a crossing, a crash with 10+ vehicles per train in Play mode (the model is tested with 13), the look of the crumple on the other engines and wagons, and many crashes at the same time beyond the 22-train frame measurement.

### Performance fix after the first hand test (the first crash dipped to 5 fps)

Measured frame by frame in Play mode (the trains, the contact check, the playback, the physics and the debris timed separately, 10-vehicle head-on). Warm, the whole crash costs under 6 ms per frame at its worst (the contact frame, the first derailments, the end). Right after a script recompile (a cold Editor, whose Mono compiles each method the first time it runs) the same crash cost 40 ms in the contact frame and 10 to 25 ms in several of the next ones. Now: `CrashWarmup` runs the crash code once on tiny made-up data when Play starts (the contact frame goes from 40 to 21 ms), `VoxelMesher` reuses its lists, and a damaged model is redrawn once a frame at most (it was three). What is left cold is the physics set-up of the first thrown vehicle (about 20 ms once) and the end of the run (14 ms once). A built player has no such JIT. If a dip to 5 fps (a 200 ms frame) is still seen with Unity in the foreground, the Profiler's timeline of that frame is what is needed.

### Fix after the second hand test: cars flung across the map

Cause: bodies that start inside each other (a pile of crushed cars, thrown cars inside the kinematic cars of the other train, which are carried through them) are pushed apart by the physics engine at up to its default 10 tiles/s. Measured over the lab's crashes (head-on, rear-end, curve, bridge, 6 seeds each) before the fix: thrown cars reached 9 to 28 tiles/s (a train runs at 3) and ended up to 35 tiles from the contact; the curve was fine. Now every thrown body has `maxDepenetrationVelocity` 1.2 tiles/s, `maxLinearVelocity` 4.5 tiles/s and `maxAngularVelocity` 6 rad/s (`CrashConstants.WreckPushOut`, `WreckMaxSpeed`, `WreckMaxSpin`), and the fastest measured in the same 24 lab crashes is 4.6 tiles/s (the cap, with a small overshoot), with no vehicle further than 11 tiles from the contact (that is the far end of a train still on the rails). New self-test *Physics: nothing flies off* (12 crashes: speeds, spin, distance): note that it **passes without the fix too**, as the crashes of the self-test world (short trains on a plain line) don't overlap enough to trigger it; it only guards against a regression in those. The lab crashes are the real check (a script that runs them all and prints the speeds is in the thread, not in the project).

### Next: crumple and debris

Kubos tested the timeline (2026-12-02): crumpling showed up after the crash was over, debris dropped straight down in rows, and every end crumpled to the same depth at the same moment. The fix and the enhancement are planned in [CrashCrumple.md](CrashCrumple.md) (phases C1-C4).
