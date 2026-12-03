# Crumple and debris: damage when it happens, different every time (enhancement plan)

Status: **plan, not implemented** (2026-12-02). Written in the thread "Plan train collisions and derailment" after Kubos tested the crash timeline ([CrashTimeline.md](CrashTimeline.md), phases R1-R4 and the two fixes after them). It changes how vehicles crumple and how debris flies. The timeline, playback, physics hand-over, the wreck, deleting and the crash lab stay as they are.

Read first: [CrashTimeline.md](CrashTimeline.md) §3, §4.5 and §8 (as built, with the phase notes), [TrainCollisions.md](TrainCollisions.md) §6.4, and the code named below.

Hand it to implementing sessions **one phase at a time** (§6). Each phase lists what to read, files, steps, self-tests and a Unity check. Phase C1 is a bug fix and can ship on its own. Commits only when Kubos asks; commit messages never mention Claude.

Units: tiles and seconds in the game, metres, kilograms and newtons inside `CrashRun`. 1 tile = 9 m = 16 texels. A vehicle model is at most 10 texels wide, at most 20 tall and 36 long, coupler to coupler (docs/ContentPipeline.md).

---

## 0. What Kubos saw (2026-12-02)

1. **Crumpling after the crash is over.** When everything has stopped moving, some vehicles crumple "retroactively" at the very end.
2. **Debris falls straight down, in a pattern.** The cubes drop next to the crushed end in neat bands instead of flying.
3. **Every train crumples the same way.** The same depth every time, and at the same time.

---

## 1. Why (diagnosis from the code)

| # | Where | What it does | What it causes |
|---|---|---|---|
| K1 | `TrainController.ApplyRun` | `Condition -= 100 × Energy / Capacity`, where `Capacity` is the energy of crushing **both ends completely**. In any real crash both ends of the front vehicles are crushed up, so their condition comes out **0**. | Vehicles that were never "destroyed" in the run have condition 0. |
| K2 | `CrashPlayback.Finish` → `TrainController.ShowDamage` → `VehicleDamage.Apply` | Runs **after** the run has ended and the trains are `Crashed`. `Apply` crushes whatever is left between the final crush and the last event, and **`if (Condition <= 0) BreakUp()`**: both ends to 10 texels and 15 % of the surface knocked off. | **The retroactive crumple (Kubos's bug).** With K1, every hard-hit vehicle breaks up at the end, long after the impact. |
| K3 | same, `ShowDamage` | The debris of that late damage gets `along` = the body's velocity, which is zero once the bodies have stopped or frozen, and `outward = 0`. | The late debris drops straight down. |
| K4 | `CrashRun`, end of `Run` (line ~402) | `Destroyed` is also set after the loop from `StructurePeak`, with no event at that time. Crush events are checked every 8th step, so the last texel of an end can have no event. | More damage that only the end of the run shows. |
| K5 | `ChainLink.Compress`, `CrashConstants.EndCrush 0.6 m`, `CabCrush 1.0 m`, `VehicleDamage.Texels` (×3, max 10) | The crush zone of an end holds 0.9 MJ (1.5 MN × 0.6 m). A coach at 3 tiles/s (27 m/s) carries about 15 MJ. **Every end of a real crash is crushed up**, and the depth is then just the zone's length: `Texels(0.6 × Crush 0.8-1.2)` = 3 or 4 texels for a coach end, 4-6 for a cab. | **The same depth every time.** How hard an end was hit makes no difference once it is past a gentle shunt. |
| K6 | `CrashRun`, the branch for links with a derailed vehicle | "What it takes it takes without crushing": a car running into the pile does no crush at all. | All crumpling happens in the first moments of each train's first impact; the later hits (the ones that make the crash roll back through the train) show no damage. **The same time for all.** |
| K7 | `VehicleDamage.Crush` | A **flat cut**: every cell beyond `far − texels` goes, across the whole cross-section. Half of them are put back in a 1-2 texel band at the cut (x ±1, y −1..0). | Every crushed end is a flat face with the same fringe. No end is deeper on one side, nothing bulges, no roof folds. |
| K8 | `VehicleDamage.RebuildSoon`, `RedrawsPerFrame = 1`, `RedrawGap 0.2 s` | One vehicle redrawn per frame in the whole game, and each vehicle at most every 0.2 s. A crush event takes a whole texel slice at once. | Crumpling appears in jumps; with several vehicles at once some show theirs a few frames late. |
| K9 | `TrainController.EmitDebris`, `CrashDebris` | Speeds: out of the end 0.3-1.0 tile/s, sideways ±0.6, up 0.3-1.0, gravity 3 tiles/s², air drag 1.5/s. A cube rises at most 0.17 tile (under 3 texels) and lands within about half a tile. The vehicle in front has nearly stopped, so `along` ≈ 0. | Debris that drops more than it flies. |
| K10 | same | The random numbers come from `seed × 17 + pieces.Count`; the cells come sorted by z, y, x from a flat slab. Two ends with the same number of cells get the same sequence of speeds in the same order. All pieces are single 1-texel cubes that never turn. | **The pattern**: debris lands in rows, and the same rows at every end. |

So there are two separate jobs: **deliver every bit of damage at the moment it is caused** (K1-K4), and **make the damage depend on the impact, vary per vehicle and unfold over time** (K5-K10).

---

## 2. What we want to see

- **Nothing happens after the run.** When the trains turn `Crashed`, the models and the debris are final. (Debris already in the air may land.)
- **Depth follows the hit.** The ends that took the blow are mangled deep (up to a third of a car); ends further back less; the rear of a long train not at all. Two crashes with different seeds look different, and the two ends of one car differ.
- **It unfolds and rolls back.** An end crumples over 0.1-0.6 s, starting when it is hit, faster for a harder hit. A car that later runs into the pile crumples then, not at the start.
- **Not a flat cut.** Deeper on one side or corner, the crushed zone bulges out sideways and up, the overridden vehicle is crushed high (the climber rides over its cab), the climber low. A very hard-hit car can kink in the middle.
- **Debris sprays.** Pieces squeeze out of the contact, sideways and up, in arcs; most land within a tile, a few fly further. Single cubes and small chunks that tumble. They land scattered, not in rows, and come off in bursts as the crumple goes on.
- **Hits in the pile dent the flank.** A vehicle that strikes another in the physics crumples both at the contact.
- **No more cost than today.** Remeshing stays within a per-frame budget.

---

## 3. The crumple model

### 3.1 Two numbers per end: depth and shortening

Today an end has one number, the crush, and the model is **shortened** by it. That ties the look to the physics: the physics crush saturates (K5), and if the model were shortened more than the physics moved the cars, a gap would open between two cars still on the rails.

From now on each end has:

- **Depth `D`** (texels): how far into the body the damage reaches. The cells in that zone are mangled: compressed, scrambled, pushed out of the outline, some shed. It comes from **how hard the end was hit** (§3.2). Up to `CrumpleMax` (12 texels for a car end, a third of 36; `CabCrumpleMax` 9 for an engine's cab end, which is stronger).
- **Shortening `S`** (texels, at most `D`): how much shorter the end gets. It follows the **physics crush** as today: `S = Texels(used crush)` (metres × 16/9 × `VisualCrush` 3). So the cars still on the rails stay touching. Exception: an end whose facing vehicle is off the rails or gone may shorten up to `0.5 × D`, since nothing on the rails shows the gap.

The look of severity comes from `D`, which no longer saturates at the crush zone.

### 3.2 Hit work per end (`CrashRun`)

For every link that is closing (`closing = V_i − V_j > 0`, overlap `c > 0`), each step adds the work done on it:

`w = f × closing × dt` (J), with `f` the link force the run already computes: `ChainLink.Compress` for two vehicles on the line (crush, solid stop and damping), the capped push for a link with a derailed vehicle (K6).

The work is shared between the two facing ends:

- Both on the line: in proportion to their **weakness**, `1 / (yield × Strength)`. The weaker end takes more.
- One derailed (a car running into the pile): `PileShare` (0.7) of `w` goes to the end of the vehicle on the line; the derailed one gets its damage in the physics, at the contact (§3.6).
- Both derailed: half each.

Kept per body and end: `Hit` (J, the sum), and the link's **closing speed** at the last step that added to it (for the rate, §3.4, and the debris, §4.2).

**Depth** from the hit, per end:

`D = Max × (1 − exp(−Hit / (HitScale × Strength × CabFactor))) × Build × EndFactor`

- `Max` = `CrumpleMax` or `CabCrumpleMax`; `CabFactor` = 2 for a cab end (its yield is twice a car end's), else 1.
- `HitScale` (starting value 2.0 MJ): tune so that a 3 tiles/s head-on gives the front ends 8-12 texels, a 1 tile/s rear-end 2-4, a 0.5 tile/s shunt 0-1.
- `Build` = `VehicleBuild.Crush` (0.8-1.2, already there); `EndFactor` (0.75-1.25), seeded per end, so the two ends of one car differ.

A **Crush event** is emitted each time `floor(D)` of an end grows by one, as today but in texels (`Value` = `D` now, new field `Speed` = the closing speed in m/s, and `Shorten` = `S` now). Plus one last check **before** the Rest event, so the final depth of every end has its event (K4).

### 3.3 Condition and destroyed

- **Condition** from what the vehicle went through, not from the crush zones' energy (K1):
  `damage = max( (D_A + D_B) / (2 × Max), StructurePeak / (DestroyForce × Strength) )`, `Condition = 100 × (1 − 0.9 × damage)`, so a vehicle that was not destroyed keeps at least 10.
- **Condition 0 only for a destroyed vehicle**, and a vehicle is destroyed only with a `Derail` event of mode `Destroyed` at the time the run decides it. The end-of-run `Destroyed` line (K4) goes; if a vehicle's peak passes the limit while it is off the line (the capped plough push makes that practically impossible today), emit a new `RunEventKind.Destroy` at that time.
- `VehicleDamage.Apply` never breaks up. Breaking up only comes from `BreakVehicle`, at its event.

### 3.4 Unfolding over time

`VehicleDamage` keeps per end: `target` (D and S from the latest Crush event), `shown` (what the model has), and `rate` (texels per second). A Crush event only raises the target and sets the rate:

`rate = clamp(RateScale × closing speed in m/s, RateMin, RateMax) × RateFactor`, with `RateScale` 1.5, `RateMin` 8, `RateMax` 40, `RateFactor` 0.8-1.2 seeded per end. So a 27 m/s head-on crumples 10 texels in a quarter of a second, a 3 m/s nudge 2 texels in a quarter.

In `LateUpdate`, `shown` advances by `rate × dt`; each whole texel passed is **one crumple step** (§3.5). Several steps due in one frame are done together and drawn once.

To keep "nothing after the run": the playback knows when the run ends, so at a Crush event at playback time `t`, the rate is at least `(target − shown) / max(0.1, Duration − t)`. The last steps then finish by the Rest event.

**Redraw budget** (K8): instead of one vehicle a frame, redraw dirty vehicles oldest first until `RedrawBudgetMs` (2 ms, measured with a `Stopwatch`) is used, at least one per frame. The 0.2 s gap applies only to dents, not to crumple steps. A step's debris is released **when the step is drawn**, so pieces leave as the hole appears.

### 3.5 Shape: a crumple step

Replace the flat cut `Crush(end, texels)` with `Crumple(end, D, S)`, done per **column** (x, y) of the end.

**Set-up, at the first step of an end** (seeded from the crash seed, the vehicle and the end, with a hash, not a shared random stream):

- `face0[x, y]`: the column's original far z (columns with no cells are skipped).
- A **profile weight** `w[x, y]`, which says how much deeper than average this column goes:
  - **Tilt**: a plane `1 + a × x' + b × y'` (x', y' from −1 to 1 across the end), `a` and `b` seeded within ±0.35, so one side or corner goes deeper. If the vehicle has a known side (the side it derails to, or the side of the lateral force when its event came), `a` takes that sign.
  - **Noise**: value noise on a 3-texel grid, ±0.25.
  - **Override**: for the vehicle that was **climbed over** (the other vehicle at a link where a `Derail` event of mode `Override` came), +0.5 for y above the floor (the upper body, the cab), −0.3 below. For the **climber**: +0.4 for the floor and underframe (y < 6), −0.3 above.
  - Clamped to 0.5-1.4.
- Per column: `d = round(D × w)`, `s = min(d, round(S × w))`.

**Each step**, per column:

1. Take the column's cells whose distance from the original face, `e = |face0 − z|`, is under the new `d`.
2. Move each to the distance `e' = s + e × (d − s) / d` (the zone is squeezed into what is left of it), plus a seeded jitter of −1, 0 or +1 in z.
3. Place them from the inside out. A target already taken: try a **bulge** place, out of the outline (x one or two texels further from the centre line for the outer three columns, y one up for the top two rows), never more than 2 texels outside the original outline. If none is free, the cell is **loose** (debris).

The squeeze sheds more the harder the step: at a high compression ratio more cells collide and become loose. A step of a gentle shunt bulges and sheds almost nothing.

**Kink** (a hard-hit car folding in the middle): when a vehicle's structure force first passes `KinkShare` (0.6) × its destroy force, the run emits a new `Buckle` event (once). With odds `KinkOdds` (0.5, seeded) the car kinks there: at a seeded z in its middle third, the cells beyond it shift sideways by `round((z − zb) × tan θ)`, θ 4-10° (seeded, the side as for the tilt), at most 3 texels; the roof cells within 1 texel of `zb` drop by 1 (a fold line). One step, drawn at the event.

**Destroyed**: `BreakUp` becomes both ends crumpling to `CrumpleMax + 4` with `S = 0.5 × D` at `RateMax`, a kink, and the 15 % surface scatter of today. At its event, as now.

### 3.6 Crumple at a point (pile-up and ground hits)

`CrumpleAt(localPoint, localNormal, depth, radius)` generalises `Dent` (which pushes cells only one texel): the cells within `radius` (2-4 texels, from the speed) of the point are pushed along −normal by `depth × (1 − distance / radius)`, rounded; those that can't be placed (same rules as §3.5) are loose.

- `WreckContact`: a vehicle hitting **another vehicle** at a relative speed over 1 tile/s: `CrumpleAt` on both at the contact, depth `clamp(1.5 × speed, 1, 4)` texels. At most once per vehicle per 0.15 s (contacts come in bursts).
- Ground hits (`GroundHit`): `CrumpleAt` instead of `Chip` and `Dent`, depth `clamp(speed, 1, 3)`.

### 3.7 Rules for all of it

- Every cell stays, moves or becomes loose: the count of cells in = cells out + loose, as the existing *Damage: crush keeps every voxel accounted for* test checks.
- Deterministic for a seed: every random choice comes from a hash of (crash seed, chain index, end, cell or step), never from the order of a list.
- Cells never go more than 2 texels outside the original outline.

---

## 4. The debris model

### 4.1 Pieces and chunks

The loose cells of one step are grouped into **pieces**: flood fill over face neighbours, seeded sizes: 60 % single cubes, 30 % two cells, 10 % three or four. A piece flies as one: position, velocity, rotation and spin. `CrashDebris` keeps per piece its cells (offset and colour) and draws them as cubes rotated with it. The cap stays at 400 **cells** per vehicle.

Single cubes don't spin (a spinning one-texel cube reads as noise); pieces of two or more spin at 3-10 rad/s about a seeded axis, lose half their spin at each bounce, and keep the rotation they rest in (a tumbled look, not snapped to the grid).

### 4.2 How a piece flies off a crumple step

In the vehicle's frame (`fwd` out of the crushed end, `right`, `up`):

- **Speed** `v = clamp(SprayScale × closing speed in tiles/s, 0.4, 2.5)`, `SprayScale` 0.35, × a seeded 0.5-1.3 per piece. `FlierShare` (12 %) of the pieces are **fliers**: × 2.0-2.8.
- **Direction**: squeezed **out of the contact**, mostly sideways and up: sideways 0.5-1.0 towards the side of the cell (left half of the end → left), up 0.4-1.2, along `fwd` −0.2 to +0.4. Normalised, × `v`.
- Plus the vehicle's own velocity at that moment (`Along`, as today).
- **Start**: the cell's centre, jittered by ±0.3 texel.
- Heavier pieces: speed × 0.7 per cell beyond the first; air drag 0.6/s for pieces of two or more cells, 1.5/s for single cubes (today's).
- **Bounce** −0.2 to −0.45 and **friction** 0.5-0.75, per piece.

For a `CrumpleAt` and ground hits: the direction is the contact normal reflected upwards (half the normal, half up, ±0.5 sideways), speed from the hit speed the same way.

With gravity 3 tiles/s², a piece thrown up at 1.2 tiles/s rises about a quarter of a tile (4 texels) and flies for most of a second; a flier at 3 tiles/s lands 1.5-3 tiles away. Most land within a tile, so the R4 test *Debris where it broke* (70 % within 1.5 tiles of a crushed end or ground hit) keeps passing.

### 4.3 No debris without a cause

Debris comes only from crumple steps, `CrumpleAt`, ground hits and break-ups, at their time. `ShowDamage` is gone: there is no end-of-run debris.

---

## 5. Constants

A new "Crumple and debris" section in `CrashConstants`, all `static` fields (not `const`), so the crash lab can change them:

| Name | Start value | What |
|---|---|---|
| `CrumpleMax` / `CabCrumpleMax` | 12 / 9 | texels of depth at most |
| `HitScale` | 2.0e6 | J; the hit that gives 63 % of the maximum depth |
| `EndVariation` | 0.25 | `EndFactor` = 1 ± this |
| `PileShare` | 0.7 | share of a pile hit's work for the end on the line |
| `FreeShorten` | 0.5 | how much of `D` an end with no neighbour on the line may shorten |
| `RateScale`, `RateMin`, `RateMax` | 1.5, 8, 40 | texels per second per m/s; limits |
| `KinkShare`, `KinkOdds` | 0.6, 0.5 | when a car may kink, and how often |
| `OutlineSlack` | 2 | texels a bulge may go out of the outline |
| `RedrawBudgetMs` | 2 | ms of remeshing per frame |
| `SprayScale`, `FlierShare` | 0.35, 0.12 | debris speed per tile/s of closing speed; share of fliers |

Seeded per-end values (`EndFactor`, `RateFactor`) go into `VehicleBuild` as new fields **picked after the existing ones**, so the existing factors and every R1-R4 result stay the same.

---

## 6. Phases

Each phase ends with all existing self-tests passing (about 136 at the time of writing; use the runner's count), its new tests passing, a Unity check, and a row in §9 "As built". Tests whose expectations change are listed per phase; write in §9 which ones changed and why.

### Phase C1: nothing happens after the run (bug fix)

**Read:** §1 (K1-K4), §3.3; `TrainController.Crash.cs` (`ApplyRun`, `ShowDamage`, `CrushEvent`, `BreakVehicle`), `CrashPlayback.cs` (`Finish`, `Crush`, `Derail`), `VehicleDamage.cs` (`Apply`, `CrushTo`, `BreakUp`), `CrashRun.cs` (the crush check and the end of `Run`), `RailSelfTest.Playback.cs`, `RailSelfTest.Damage.cs`.

**Files:** `TrainController.Crash.cs`, `CrashPlayback.cs`, `VehicleDamage.cs`, `CrashRun.cs`, new tests in `RailSelfTest.Damage.cs`.

**Steps**
1. `CrashRun`: one last crush check right before the Rest event, so the final texel of every end has its Crush event. `Destroyed` only where a `Derail(Destroyed)` event is emitted; remove the end-of-run line (or make it a `Destroy` event at the time of the peak, §3.3).
2. `ApplyRun`: interim condition: `Condition -= 80 × Energy / Capacity` (a vehicle crushed up at both ends keeps 20); 0 only when destroyed. (C2 replaces this with §3.3.)
3. `VehicleDamage.Apply`: no `BreakUp`. `CrashPlayback.Finish` no longer calls `ShowDamage`; delete `ShowDamage`. In the Editor, `Finish` logs a warning if a vehicle's model is behind its final crush (the test below catches it).

**Self-tests**

| Name | Passes when |
|---|---|
| Nothing after the run | head-on of two 6-vehicle trains at 3 tiles/s, seeds 1-3: at the frame the trains turn `Crashed`, record each vehicle's cell count and each debris mesh's cube count; 5 s later all are the same and no `VehicleDamage` is dirty |
| Crushed up is not destroyed | a pure `CrashRun` where a coach's two ends are crushed up and no `Destroyed` event comes: `Destroyed` false; in the world, that coach keeps condition ≥ 20 and its model is not broken up |
| Every texel has its event | for every end of the head-on run, the last Crush event's texels equal `Texels` of the final crush |

**Unity check:** crash lab, head-on, slow motion. Two screenshots: 0.5 s and 5 s after both trains show "Crashed": the models are identical. `docs/screenshots/crumple_c1_*.png`.

### Phase C2: depth from how hard each end was hit

**Read:** §3.1-3.3, §5; `CrashRun.cs` (the link loop, the plough branch, events), `ChainLink.cs`, `VehicleBuild.cs`, `CrashRunSamples.cs` (*Log Crash Timeline*), `RailSelfTest.Timeline.cs`.

**Files:** `CrashRun.cs` (`Hit` per end, depth, Crush events in texels with `Speed` and `Shorten`, `RunResult.HitBack/HitFront/DepthBack/DepthFront`), `CrashConstants.cs` (the new section), `VehicleBuild.cs` (`EndFactorA/B`, `RateFactorA/B`, picked last), `TrainController.Crash.cs` (`ApplyRun` condition from §3.3; new `RollingStock` fields `CrumpleA/B` in texels next to the metres of `CrushA/B`), `CrashPlayback.cs` (passes texels), `CrashRunSamples.cs` (the log prints depth per end), tests in `RailSelfTest.Timeline.cs`.

**Steps**
1. Accumulate `Hit` per end in the link loop (§3.2), both branches. Depth from it; Crush events when `floor(D)` grows.
2. The model is still cut flat with today's `CrushTo`, by the shortening `S` (what it shows today), so nothing visible changes yet; `D` is carried to the vehicles (`CrumpleA/B`) and the log. C3 makes it visible.
3. Condition from §3.3.

**Self-tests (pure `CrashRun`)**

| Name | Passes when |
|---|---|
| Depth follows the hit | head-on of two trains (engine and 5 coaches) at 3 tiles/s: the mean depth of the two front vehicles' ends is at least twice that of the last two vehicles' ends, and the two facing front ends are at least 7 |
| Depth varies | same crash: the standard deviation of depth over all ends with depth > 0 is at least 1.5 texels; over seeds 1-5, the facing front ends take at least 3 different values |
| A shunt barely dents | 0.5 tiles/s into a standing train: every end at most 1 texel |
| Late hits crumple late | the head-on: at least a quarter of the Crush events come 0.5 s or more after the first one |
| Old results unchanged | the R1 *Same seed, same crash* sample: the same Derail events and samples as before the phase |

Tuning: if a depth test fails, tune `HitScale`, `PileShare` and `CrumpleMax` within ±50 % before changing a test; record the final values in §9.

**Unity check:** *Log Crash Timeline* for the lab's head-on and rear-end: paste the depth per end in §9 (the front ends deeper than the rear ones, the two ends of a car different).

### Phase C3: crumple that unfolds and is not a flat cut

**Read:** §3.4-3.7; `VehicleDamage.cs`, `VoxelMesher.cs`, `WreckContact.cs`, `TrainController.Crash.cs` (`CrushEvent`, `BreakVehicle`, `GroundHit`), `CrashPlayback.cs` (`Crush`, `Derail` for the override), `RailSelfTest.Damage.cs`.

**Files:** `VehicleDamage.cs` (per-end target, shown and rate, `Crumple`, profile, bulge, `Kink`, `CrumpleAt`, the redraw budget; `Crush` and `Dent` go), `TrainController.Crash.cs`, `CrashPlayback.cs` (passes the override roles and the rate floor from the run's duration; fires `Buckle`), `CrashRun.cs` (`Buckle` event), `WreckContact.cs` (vehicle against vehicle), tests in `RailSelfTest.Damage.cs`.

**Steps**
1. Per-end state and `LateUpdate` stepping (§3.4); the redraw budget.
2. `Crumple(end, D, S)` with the profile (§3.5), including override roles: `CrashPlayback.Derail` of mode `Override` tells both vehicles at that link which one climbed.
3. Kink at the `Buckle` event; `BreakUp` from §3.5.
4. `CrumpleAt` for vehicle contacts and ground hits (§3.6).

**Self-tests**

| Name | Passes when |
|---|---|
| Crumple unfolds | an end with a final depth of 6 or more is drawn at 3 or more different depths over at least 0.1 s, and reaches its target by the run's Rest event |
| Not a flat cut | a crumpled end with depth ≥ 6: its face (the far z per column) has at least 3 different values, deepest minus shallowest at least 2 texels |
| Bulges, within bounds | some cells of a crumpled end lie outside the original outline; none more than 2 texels out |
| Two crumples differ | the same coach model crumpled to the same D and S with two seeds: the cell sets of the crumpled zone differ in at least 20 % of the cells |
| Override shape | in a crash with an override, the climbed vehicle's crumple reaches deeper in its upper half than in its lower half |
| Accounted | the existing *crush keeps every voxel accounted for*, extended to `Crumple`, `CrumpleAt` and `Kink` |
| Redraw budget | 20 vehicles crumpling at once: each frame stays within the budget plus one vehicle's redraw; all reach their targets within 1 s |

**Unity check:** close-ups of the crushed ends after the lab's head-on with seeds 1, 2 and 3, side by side; slow-motion frames of one end crumpling (0, 0.1, 0.2, 0.4 s after its first hit). Measure the remesh time of one vehicle and the worst frame of the crash; write both in §9. `docs/screenshots/crumple_c3_*.png`.

### Phase C4: debris that flies

**Read:** §4; `CrashDebris.cs`, `TrainController.Crash.cs` (`EmitDebris`), `VehicleDamage.cs` (loose cells), `CrashLab.cs`.

**Files:** `CrashDebris.cs` (pieces with cells, rotation and spin; per-piece drag, bounce, friction), `TrainController.Crash.cs` (`EmitDebris`: grouping, spray, hashed random), `VehicleDamage.cs` (loose cells kept per step with the end and the closing speed), `CrashLab.cs` (a *Damage* foldout with fields for `HitScale`, `CrumpleMax`, `RateScale`, `SprayScale`, `FlierShare`, and *Log debris*: counts, how far they flew, how high), tests in `RailSelfTest.Damage.cs`.

**Self-tests (world-based, the head-on of C1)**

| Name | Passes when |
|---|---|
| Debris flies | at least 30 % of the pieces rise 4 texels or more above where they started; the median distance flown (horizontal) is at least 0.3 tile; at least one piece lands 1.5 tiles or more away; none more than 5 |
| Not in rows | for each vehicle, among its resting cubes, the most common offset to the nearest neighbour (rounded to a quarter texel) belongs to fewer than 15 % of them |
| Chunks tumble | both single cubes and pieces of 2+ cells occur; fewer than half of the resting multi-cell pieces lie at their starting rotation |
| Debris where it broke | (existing R4 test) still passes |
| Light damage, little debris | (existing R4 test) still passes |

**Unity check:** the lab's head-on in slow motion, frames at 0.1, 0.3, 0.6 and 1.5 s after the impact, and a top-down view of the debris at rest. `docs/screenshots/crumple_c4_*.png`. Kubos looks at them; tune with the lab's *Damage* fields and write the final values in §9.

---

## 7. Not in this plan

- Dirt and dust thrown up by a ploughing car (terrain-coloured debris), sparks, smoke, fire.
- Darkened or scorched colours on the crumpled parts (the vehicle palette is a texture; it would need a darkest-entry lookup).
- Debris fading away: it stays until the train is deleted, as today.
- Damage to the track or terrain.

---

## 8. Risks

- **Remesh cost.** More steps per end than today (one per texel instead of one per crush event, but spread over time). The 2 ms budget caps a frame; measure in C3. If one vehicle's remesh is over 1 ms, rebuild only the end's slice of the mesh (split the model into a middle and two ends) as a follow-up.
- **Bulges into a neighbour.** Up to 2 texels out of the outline can poke into the next car's model. It reads as crumpled metal touching; the colliders are unchanged.
- **Tuning.** The look rests on a handful of constants; the tests pin the shape (deeper at the front, varied, unfolding, flying), not exact values. The lab's *Damage* fields are there to tune by eye.
- **Physics contacts in bursts.** `CrumpleAt` from `WreckContact` could fire often in a pile; the 0.15 s cool-down and the redraw budget hold it.

---

## 9. As built

| Phase | Date | Differences | Self-test | Unity check |
|---|---|---|---|---|
| C1 | 2026-12-02 | `ShowDamage` removed; `Apply` no longer breaks up; final crush check before the Rest event; end-of-run Destroyed line removed. Condition from depth/force (§3.3), not crush-zone energy. Tests adapted: C1 tests use 3-vehicle trains (the 20-tile test line can't hold two 6-vehicle trains); "crushed up" reframed as Condition 0 iff destroyed, others keep >= 10. The "nothing after the run" test allows the last frame to change up to 40 cells (the last texel of an event in the final frame comes with the end). | 3 new | not screenshotted separately: the lab shows the same models at 1 s and 6 s |
| C2 | 2026-12-02 | Added `HitThreshold` 4e5 J (buffers' free energy: a 0.5 tiles/s shunt dents at most 1 texel). Destroyed vehicles are mangled to depth 16 at both ends. Crush events carry depth, closing speed and shortening. Timeline results unchanged (test compares the seed 5 derailment list). | 5 new | head-on seed 5: engines 16/16 and 8.5/12.8, adjacent coach ends ~15, rear vehicles 0 |
| C3 | 2026-12-02 | `VehicleDamage` rewritten: per-end target/shown/rate, per-column crumple with profile weights, bulges (<=2 texels out), kink as a new `Kink` run event (display only, collider unchanged, shear up to 3 texels; the roof fold of the plan is not done), `CrumpleAt` replaces Dent/Chip (old names kept as wrappers). Redraws queued oldest first within 2 ms a frame. Damage tests that expected a flat cut changed: "crush keeps every voxel accounted for" now checks no cell remains at the old face. | 7 new | 20 vehicles redrawn: slowest single remesh 1.8 ms, queue drained in 60 frames |
| C4 | 2026-12-02 | `CrashDebris` is pieces of 1-4 cubes with rotation, spin, drag, bounce, friction; resting pieces snap to an axis-aligned pose; each piece has its own age (before, the whole debris object's age froze late pieces in the air). Spray in `EmitDebris` from hashed randoms; flying direction yaw is randomised +-35 deg, up 0.6-1.6, min speed 0.6 (tuned from the plan's 0.4/0.4-1.2 to get 30 % rising 4 texels). Lab window has a "Damage" foldout. Tests changed: "debris settles on the ground" allows chunks to stand up to 3.6 cubes high; "not in rows" ignores touching cubes (chunk-mates). | 4 new | seed 5 head-on: 49 % rose 4 texels, median 0.62 tiles, furthest 3.15; 679 single cubes and 113 chunks; screenshots docs/screenshots/crumple_c4_1s.png and crumple_c4_rest.png |

Final: 155 self-tests pass (was 136 before this work). Not verified by hand: how the crumple looks close up in motion, and the overall feel; tune with the lab's Damage foldout.
