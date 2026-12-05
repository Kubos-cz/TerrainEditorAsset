# Train Controls v2: engine, movement and manual driving

Status: **plan** (2026-12-05), not implemented. Written from the code on branch `claude/project-thread-o2k8fr` (commit `d9ec01b`, Mogul and all three engine sound models). Kubos answered the open questions on 2026-12-05 (§13); the plan below follows his answers. Remaining *(spec call)* items are calls made while writing.

Read first: [RailSystem.md](RailSystem.md) (network, `TrainController`), [RailNetwork.md](RailNetwork.md) §5-§7 (routes, signals, reservations, lines), [RailUI.md](RailUI.md) (the train window), [SoundSystem.md](SoundSystem.md) §5 (train sounds) and [SoundSystemImplementation.md](SoundSystemImplementation.md) §0 and §2.6 (rules and the Unity CLI). All code is in the `TerrainEditor` namespace under `Assets/Scripts`, no asmdefs, Unity 6000.6, URP, **Input System only**.

The first half (§1-§8) is the design: **what** and **why**. The second half (§9-§12) is the step-by-step build, in the format of SoundSystemImplementation.md, so a session can follow it task by task.

---

## 1. The problem today

- A train has one switch, `TrainController.EngineRunning`, set by **Start engine** / **Stop engine** in the train window (`TrainWindow.EngineClicked`).
- `StartEngine()` sets it at once. The same tick the train starts driving (`Tick` → `Drive`), so the start-up sound (`EngineSoundDriver.Update` sees `running` change) plays **while the train already pulls away**. The brake-release hiss fires when the speed passes 0.05, also at once.
- `StopEngine()` clears it at once. `EngineSoundDriver` plays the shut-down sound **the same frame**, and the loops fade out in 0.5 s, while the train still rolls and brakes (`BrakeToHalt`) for several seconds in silence.
- There is no way to keep the engine running while the train stands, and no way for the player to drive a train: every train follows its line, or shuttles without one.
- The horn is never played (SoundSystem.md §5.5, Q5): it was parked for "a Horn button in the train window", which this plan adds.

## 2. What v2 adds

1. **Two separate state machines per train:** the **engine** (Off, Starting, Idling, Running, ShuttingDown) and the **movement** (Stopped, Releasing, Accelerating, Cruising, Braking). The engine must have finished starting before the train may move. The engine shuts down only after the train has fully stopped.
2. **Two separate player commands:** *Start / Stop engine* and *Go / Stop* (movement). In Auto mode starting the engine is enough: the train sets off by itself once the engine has started; Go/Stop then means "run the service" / "hold here". Go with the engine off starts the engine first. In Manual mode the player drives.
3. **Manual mode** per train: the player sets a target speed with **+** and **−**, presses **Go** and **Stop**, can **Reverse** while standing, and blows the **Horn**. **Full manual control:** no signal holds, no speed-limit cap, no automatic stop before track ends (§6).
4. **Audio follows the states**, not the raw speed: start-up sound, then idle; brake release, then the engine notches up, then the train moves; the train stops, air release, a short pause, then the shut-down sound. Per engine type (diesel, electric, steam), with the timings in §7.
5. **Horn** for every engine: diesel and electric horns, a steam whistle, played from the new **Horn** button. Steam engines also get a **cylinder-cock hiss** when they pull away.
6. **New control panel** in the train window (§8): engine button with a lamp, Auto/Manual switch, Go/Stop, speed − / readout / +, Reverse, Horn.
7. **Driver's panel on the main screen** (§8.5, Kubos's idea): switch a train to Manual in its window, close the window, and the drive controls stay in the **bottom right corner** of the game screen while you watch the train.

## 3. Decisions

| Topic | Decision |
|---|---|
| Separation | Engine state and movement state are separate enums with separate commands; the UI and the sound both read them. |
| Who owns the timings | **The controller**, not the sound. Sound still never changes driving (SoundSystemImplementation.md §0 rule 4). The sound is cut and faded to fit the controller's timings (§7.1). |
| Default for a new train | Engine **Off**, movement **Stopped**, mode **Auto**, Go off. As today a new train stands still. |
| Auto mode and Go | **Start engine sets Go too** (Kubos, Q1): the train sets off by itself, but only after the engine has finished starting. Stop holds it with the engine running; Go resumes. |
| Go with the engine off | Any mode: **Go starts the engine**, and the train moves once start-up is done (the delay is always there). |
| Go during start-up | Allowed and **queued**: the train moves as soon as the engine has started. |
| Stop engine while moving | Allowed. It means "brake to a stop, then shut down": Go is cleared, the train brakes at its normal rate, and the shut-down starts `ShutdownSettle` seconds after it stands still. |
| Start engine while shutting down | Refused (button disabled) until the engine is Off. |
| Manual protection | **None** (Kubos, Q3: full manual control, no limits, no overrides). A manual train passes signals at Stop, ignores speed limits and runs into track ends (§6). Only the engine's own top speed and its acceleration and braking rates apply, because they are physics, not protection. |
| Manual route | Follows the points **as set**, like a train without a line. The player sets points with the existing switch click; points reserved by another train can't be flipped (as today). |
| Reverse | A fifth drive button (Kubos, Q2). Only at a standstill. |
| Horn | One blast per click, any mode, whenever the engine is not Off. Button only, no automatic horn (Q5). |
| Hotkeys | The controls are **UI buttons**. Each has a key-binding slot, **unbound by default** (Q6), so keys can be assigned later without code changes (§8.4). |
| Speed unit | tiles/s, as now (Q11). |
| One manual train | **Only one train is in Manual mode at a time** (Kubos). Putting another train in Manual ends manual control of the first one (§5.6, "End manual"). Manual driving is a small extra, not the point of the game: keep it simple. |
| Window closed | A manual train keeps driving at its set speed when its train window is closed (Q12), and its controls move to the **driver's panel** in the bottom right corner of the main screen (§8.5). |

## 4. Non-goals

- No change to driving physics from mass or power (still `maxSpeed`, `acceleration`, `braking`).
- No throttle notches as the player control: the player sets a **target speed** (Q4), the train accelerates and brakes at its own rates (cruise control).
- No derailment from overspeed on curves or points: there is no such mechanic yet, so a manual train ignoring a speed limit just runs through at its speed (possible later, see §6).
- No saving: modes and states last for the Play session, like everything else.
- No driver's cab view or follow camera (possible later).
- No automatic horn rules (departure blast, tunnel blast, crash warning): button only (Q5).
- No change to how auto trains plan, reserve or dwell, apart from the start and stop timing in §5.

---

## 5. State machines

### 5.1 Engine

```
            StartEngine()                 after StartSeconds
   Off ─────────────────────► Starting ─────────────────────► Idling ◄──────► Running
    ▲                                                           │   (speed > 0 or      │
    │ after StopSeconds                                         │    power applied)    │
    │                                                           ▼                      │
  ShuttingDown ◄──── speed == 0 for ShutdownSettle ──── (shutdown pending) ◄───────────┘
                                                         StopEngine()
   any state ── crash (BeginCrashing / EnterCrashed) ──► Off  (no shut-down sound: the crash has its own)
```

```csharp
public enum EngineState { Off, Starting, Idling, Running, ShuttingDown }
```

- **Off**: no sound, no power. The train can't move; a rolling train (only possible after a crash pose or an old save of state) brakes with `BrakeToHalt`.
- **Starting**: lasts `StartSeconds` (§7.2). No power yet: the train stays put even with Go set.
- **Idling**: on, standing (speed 0 and no tractive effort asked).
- **Running**: on and pulling or rolling (Releasing, Accelerating, Cruising, Braking). Idling and Running are the same "on" state for driving; they differ only for the UI and the sound. The controller sets one or the other at the end of each tick from the movement state.
- **ShuttingDown**: lasts `StopSeconds`. Can't be cancelled.
- **Shutdown pending** is a flag, not a state: set by `StopEngine()` while the train still moves or has stood for less than `ShutdownSettle`. While it is set the engine stays Idling/Running and the UI shows "Stopping, then engine off".

`EngineRunning` stays as a read-only property meaning **"the engine can drive now"** (`Idling` or `Running`), so the existing readers (`TrainAudio`, `RailScreens.StateText`, `UpdateAuthority`, the crash code, the self-tests) keep compiling. Its private setter goes away; the crash code calls `ForceEngineOff()` instead.

Electric engines without wires (`TrainState.NoPower`) keep their engine state; they simply have no power. Their sound treats it as "power lost" (§7.4).

### 5.2 Movement

```csharp
public enum MotionState { Stopped, Releasing, Accelerating, Cruising, Braking }
```

```
  Stopped ──(may move: engine on, Go, not held)──► Releasing ──after ReleaseSeconds──► Accelerating
     ▲                                                                                   │   ▲
     │ speed reaches 0                                                                    ▼   │
  Braking ◄──────────────(wanted speed < speed)─────────────── Cruising ◄─(speed ≈ wanted)┘   │
     └───────────────────────────────(wanted speed > speed again)─────────────────────────────┘
```

- **Stopped**: speed 0, brakes on.
- **Releasing**: the brakes are let off before the train moves: `ReleaseSeconds` (1.0 s), speed held at 0. Gives the brake-release hiss and (diesel) the first notch its moment before any motion. *(new; the request's four states plus this one)*
- **Accelerating / Cruising / Braking**: from the speed change in the tick: `Speed > before + ε` accelerating, `< before − ε` braking, else cruising (ε = `1e-4 × dt`). With `Speed == 0` after braking → Stopped.
- Every halt goes through Stopped, including halts the train makes on its own in Auto mode (stops, signals, line ends). A departure from any of them goes through Releasing again. In Auto mode the release is started **`ReleaseSeconds` before a dwell or shuttle wait ends**, so line timing does not change (§5.4).
- A halt **without** Go (a train held at a signal while Go is set) is still a Stopped state; it releases again when the signal clears. Signal holds shorter than `ReleaseSeconds` (a re-ask that clears at once) don't re-apply the brakes: Releasing is entered only from a standstill that lasted ≥ 0.5 s *(spec call, avoids a hiss on every 0.25 s re-ask)*.

### 5.3 What the train may do

```csharp
// TrainController.Controls.cs
private bool CanDrive => (EnginePhase == EngineState.Idling || EnginePhase == EngineState.Running)
                         && GoRequested && !shutdownPending && Motion != MotionState.Releasing
                         && Motion != MotionState.Stopped;   // Stopped → Releasing first
```

`Tick` changes from `if (!EngineRunning) BrakeToHalt` to `if (!CanDrive) BrakeToHalt` (plus "waits don't run down", as today). `UpdateAuthority` asks for stretches only while `CanDrive` or while Releasing (so a cleared signal ahead is known before moving). Nothing else in the planning changes.

### 5.4 Auto mode

| Player does | Engine | Movement | The train |
|---|---|---|---|
| Start engine (or Go with the engine off) | Off → Starting → Idling → Running | Stopped → (after `StartSeconds`) Releasing → Accelerating … | stands while the engine starts, then runs its line (or shuttles), dwells and departs on its own |
| Stop | Running | Braking → Stopped | brakes at its rate and holds where it halts (not at the next stop); dwell and shuttle timers freeze, as with the engine off today |
| Go | | Releasing → … | carries on with the plan it had |
| Stop engine (moving) | Running (pending) → ShuttingDown → Off | Braking → Stopped | brakes, stands `ShutdownSettle`, then shuts down |
| Stop engine (standing) | Idling (pending) → ShuttingDown → Off | Stopped | shuts down after the rest of `ShutdownSettle` since it halted (at once if it has stood long enough) |

Dwells and shuttle waits: when `waitLeft` falls to `ReleaseSeconds` and the train may drive, it enters Releasing; when `waitLeft` reaches 0 it leaves as today. So departures happen at the same moment as now and existing line timings stay.

### 5.5 Manual mode

```csharp
public enum DriveMode { Auto, Manual }
```

- **Set speed** (`ManualSpeed`, tiles/s): 0 … `MaxSpeed`, in steps of `SpeedStep` = 0.25 tiles/s. **+** / **−** change it by one step; holding the button repeats every 0.15 s after 0.4 s. *(spec call for the step size)*
- **Go**: if the engine is Off it starts it first (the train waits for start-up). If the set speed is 0, it becomes 1 step × 2 (0.5 tiles/s) first, so Go always moves the train *(spec call)*. Then Stopped → Releasing → the train accelerates to the set speed.
- **Stop**: clears Go; the train brakes to a halt at its braking rate. The set speed is kept for the next Go.
- **Set speed to 0 with Go on**: the train brakes to 0 and stands with Go still on; **+** pulls away again (through Releasing).
- **Reverse**: only at a standstill (button disabled otherwise). Calls the existing `Reverse()` + `Plan()`: the rear-most bogie becomes the front, the train is push-pull as today. The set speed is kept.
- **Driving** in Manual mode goes through a separate `DriveManual(dt)`, not `Drive`: `wanted = Min(maxSpeed, ManualSpeed)` and nothing else. No braking curve to the track end, no signal room, no follow room, no `SpeedCap`. The speed moves towards `wanted` at `acceleration` or `braking`.
- **No stops, no dwells, no auto-reverse.** `Plan()` skips `PlanLine` in Manual mode, so there is no target. The train never enters `Dwelling`, `WaitingAtEnd`, `NoRoute` or `WaitingAtSignal` while Manual.
- **Track end:** see §6 (overrun).
- **The line stays assigned** while Manual: `Line` and `NextStop` are kept and resumed when the train goes back to Auto.

### 5.6 Switching modes

| From → to | Allowed | What happens |
|---|---|---|
| Auto → Manual | any time, any engine state (not crashed or derailed) | `ManualSpeed` = current speed rounded up to a step (so no jolt); Go unchanged; a dwell, shuttle wait or signal wait in progress ends (State `Driving`, doors close in the sound); `Plan()` (no target now). A train standing at a signal at Stop will now pass it on Go. |
| Manual → Auto | any time | `Plan()`: the line's leg from `NextStop`, or shuttling; Go unchanged. Protection is back at once: a train inside a block it hasn't reserved carries on to the next signal and asks there as usual; a train moving too fast for a limit or an end brakes at its braking rate (it may overshoot a stop and re-plan, which `Plan` already copes with). A train standing at a dead end with no line behaves as an auto shuttle at the end (waits `shuttleWait`, then reverses). |

Switching modes never changes the engine state.

**End manual** (the button on the driver's panel, §8.5, and what happens to the old manual train when another one goes Manual): `EndManual()` = `Stop()` (Go cleared, the train brakes to a halt at its braking rate), then `SetMode(Auto)`. The engine keeps running. The train then **stands still until the player gives it a line or presses Go** in its train window (Kubos). Because Go is cleared, the auto plan doesn't move it; assigning a line in its window (`RailLines.Assign`) sets Go again, so it leaves for the line's first stop; pressing Go without a line makes it shuttle.

`SetMode(Manual)` calls `EndManual()` on any other train that is Manual (`TrainController.ManualTrain`, a static set by `SetMode`, cleared by `EndManual` and when the train is destroyed).

## 6. Signals, reservations and collisions in Manual mode

Manual means **full manual control, no limits, no overrides** (Kubos, Q3). The block system (RailNetwork.md §6) is unchanged for auto trains; a manual train takes no part in it except by being seen.

- **Occupancy** is still registered every tick (`UpdateOccupancy`, and `SetBody` with Accidents on), so **auto trains are protected from manual ones**: an auto train is not cleared into a stretch a manual train stands on.
- **Signals**: a manual train **never asks** for stretches and **never stops** for a signal. It passes signals at Stop. `UpdateAuthority` in Manual mode only runs `ReleaseBehind()` (so stretches held from before the switch are freed as it leaves them) and drops any stretch ahead it still holds when the mode switches (`ReleaseAhead(true)` in `SetMode`). Signals it passes don't change aspect for it.
- **Danger this creates, by design**: an auto train may be cleared into a block that a manual train is about to enter. With Accidents on they collide; with Accidents off they pass through each other, as unsignalled trains do today.
- **Points**: a manual train never sets points (it has no route) and follows them as set. The player can't flip points inside a stretch an auto train has reserved (`IsHeldByOther`, as today). Points a manual train stands on can be flipped (it holds no reservation); the train then follows the network change like any train (`SyncNetwork`).
- **Speed limits** (RailNetwork.md §11) don't apply to a manual train. There is no overspeed derailment yet (§4).
- **Track ends (overrun)**: the train runs until its front reaches the open end.
  - Below `BufferSpeed` (0.5 tiles/s) it **stops dead** at the end, no damage (it touched the buffer). It can reverse.
  - At `BufferSpeed` or more, with **Accidents on**, it **derails**: the crash system's derailment runs from the front vehicle at its speed (`Derailment.cs`; the implementer checks how a single-train derail is started there and writes the call in §11). With **Accidents off**, it stops dead like a slow overrun (no damage; Accidents off means no damage anywhere).
  - Without a buffer model the front simply can't advance past the end (`AdvanceFront` already stops there), so the "stop dead" case needs no new movement code, only `Speed = 0`.
- **Collisions** (`RailNetwork.Accidents`): unchanged. With Accidents on a manual train collides with any train it meets; with Accidents off it passes through. A crash turns the engine Off at once and disables the controls.
- **Deadlock check**: a manual train is never `WaitingAtSignal`, so the deadlock and ring-release logic (`InDeadlock`, `ReleaseInRing`) never counts it as waiting. Auto trains waiting for a manual train's occupancy show the usual warning after 20 s, naming it.

---

## 7. Audio

### 7.1 Principle

`TrainAudio` reads `train.EnginePhase` (EngineState), `train.Motion` (MotionState) and `train.Mode` each frame and fires sounds on **state entries**, not on speed thresholds. The controller's timings are fixed per traction (§7.2) and the sound profiles are tuned so each clip fits its state: a start-up clip may run a little past `StartSeconds` (it overlaps the idle loop fading in), a shut-down clip must fit inside `StopSeconds`.

### 7.2 Timings (controller constants and per-train fields)

| | Diesel | Electric | Steam | Where |
|---|---|---|---|---|
| `StartSeconds` (Starting) | 4.5 s | 3.5 s | 2.5 s | `TrainController.engineStartSeconds` (0 = by traction) |
| `StopSeconds` (ShuttingDown) | 4.3 s | 3.5 s | 3.0 s | `TrainController.engineStopSeconds` (0 = by traction) |
| `ReleaseSeconds` (Releasing) | 1.0 s | 1.0 s | 1.0 s | const |
| `ShutdownSettle` (standing before shut-down) | 2.0 s | 2.0 s | 2.0 s | const |
| profile `startFade` (loops fade in) | 3.5 s (as now) | 2.5 s (as now) | 1.5 s (as now) | `VehicleSoundProfile` |
| profile `stopFade` (loops fade out) **new** | 2.5 s | 1.5 s | 2.0 s | `VehicleSoundProfile` |

The traction defaults come from the clip lengths on the branch: `Sfx_Diesel_Start_01` 4.61 s, `Sfx_Diesel_Stop_01` 4.32 s, `Sfx_Electric_Start_01` / `_Stop_01` 3.7 s, `Sfx_Steam_Start_01` 2.59 s, `Sfx_Steam_Stop_01` 3.2 s. Real engines take much longer (a diesel 10-30 s, a cold steam engine hours); these are game times, see Q7. Adding the fields with default 0 means no prefab or sample-engine menu has to be re-run.

### 7.3 Event table

| Moment (state entry) | Diesel | Electric | Steam | Notes |
|---|---|---|---|---|
| Engine → Starting | `startUp` (crank and catch); idle loop fades in over `startFade` | `startUp` (contactor clunk, fan spin-up); fan fades in | `startUp` (blower hiss swell); hiss loop fades in | was: on `EngineRunning` change |
| Engine Idling | idle loop, notch 0 | fan only | hiss full | |
| Motion → Releasing | `brakeRelease` hiss; load 0.5 so the diesel climbs to notch 1-2 before moving | `brakeRelease`; motor layer rises to 0.3 | `brakeRelease`, then `departure` (cylinder cocks, **new**, Q8) on the first chuff | was: when speed passed 0.05 |
| Accelerating / Cruising / Braking | as now (notches, whine, chuffs from `speed01`, `load01`) | as now | as now | `load01` from `Motion` instead of the measured acceleration (Accelerating = 0.5 + …, Cruising = 0.4, Braking = 0) |
| Braking below 35 % speed | brake squeal loop (as now) | same | same | |
| Motion → Stopped | `airRelease` (as now, every full stop, not after a crash or derailment) | same | same | unchanged rule |
| Engine → ShuttingDown | `shutDown` (run-down); loops fade out over `stopFade` | `shutDown` (spin-down) | `shutDown` (hiss dies away) | was: at once on `StopEngine()` |
| Engine → Off by a crash | loops stop (0.3 s), no `shutDown` | same | same | as now (`StopAll`) |
| NoPower (electric, no wires) | | fan and motor fade out over `stopFade`, `shutDown` played once; back under wires: `startUp` without a Starting state | | "power lost", not a shut-down |
| Horn button | `Train.Horn.Diesel` | `Train.Horn.Electric` (no clip yet) | `Train.Whistle.Steam` **new** (no clip yet) | only if the engine is not Off; silent until Kubos adds the clips (Q9) |
| Overrun derailment (Manual, Accidents on) | crash sounds (`CrashAudio`), engine loops stop as for any crash | same | same | |
| Bell (US engines) | arriving, and 3 s after Releasing ends at a stop (was: after leaving Dwelling) | | | |
| Doors (coaches) | when Dwelling starts and when Releasing starts at a stop (was: on leaving Dwelling) | | | doors shut before the brakes let go |

### 7.4 `EngineSoundDriver` changes

- `Update(float speed01, float load01, bool running, float dt)` becomes `Update(float speed01, float load01, EngineSoundPhase phase, float dt)` with

  ```csharp
  public enum EngineSoundPhase { Off, Starting, On, ShuttingDown, NoPower }
  ```

  `TrainAudio` maps: Off → Off, Starting → Starting, Idling/Running → On (or NoPower for an electric in `TrainState.NoPower`), ShuttingDown → ShuttingDown.
- On entering **Starting** it plays `startUp` and fades `runFade` 0 → 1 over `startFade`. On entering **On** from Off (a test or an old caller that skips Starting) it fades in over `startFade` without `startUp`.
- On entering **ShuttingDown** or **NoPower** it plays `shutDown` and fades `runFade` → 0 over `stopFade` (was a fixed 0.5 s).
- Back to **On** from NoPower plays `startUp` and fades in.
- The old `bool` overload stays for one release as `[Obsolete]`, mapping `true` → On and `false` → ShuttingDown, so the Sound Self-Test driver checks keep compiling until they are moved over in C2.

### 7.5 Horn

- `TrainAudio.PlayHorn()` → `bool`: `false` if the engine is Off, the train is crashed, or the profile has no horn id; else `GameSound.Play(profile.horn, lead.position, 1f, lead)`. The window calls it through `train.GetComponent<TrainAudio>()` (no change to `TrainController`; sound stays an observer).
- Specs: `Train.Horn.Diesel` and `Train.Horn.Electric` get `MinInterval = 0.6f` (one blast per click; a fast double click gives two blasts, a click storm doesn't stack) and `MaxInstances = 4`. New `Train.Whistle.Steam`, pattern `Sfx_Whistle_Steam_*`, same settings.
- Clips: diesel has two licensed clips (2.79 s and 5.69 s). **Electric has none** (its def is empty today) and **steam has no whistle**. **No stand-ins** (Kubos, Q9): the defs stay empty until Kubos picks recordings; they go to the git-ignored `Assets/Audio/Licensed/Train/` as with the other Pixabay cuts, then *Create Sound Bank*. Until then the Horn button on those engines plays nothing (no refusal sound either: the button works, the bank is just empty).
- Same for the steam **cylinder cocks** (Q8): new id `Train.Steam.Cocks`, pattern `Sfx_Steam_Cocks_*`, empty until a recording comes. Profile slot `departure` (new, empty for diesel and electric). `TrainAudio` plays it on the first chuff after Releasing; with no clip it plays nothing (the shared brake release already played).
- Profiles: `Steam` gets `Horn = "Train.Whistle.Steam"` and `Departure = "Train.Steam.Cocks"`; `SoundIds` gets `SteamWhistle = "Train.Whistle.Steam"` and `SteamCocks = "Train.Steam.Cocks"`. The P1 self-test check "every SoundIds id has a clip" must skip ids listed in a new `SoundIds.AwaitingClips` array (`HornElectric`, `SteamWhistle`, `SteamCocks`) and log them as a reminder instead of failing. The `VehicleSoundProfile.horn` tooltip loses "Kept for later".
- SoundSystem.md §5.5 and the decision table get a line: horn on the player's button only (this plan, Q5).

---

## 8. UI

### 8.1 Train window layout

The window grows from 720 × 510 to **720 × 600**. Everything above the stats keeps its place; a **DRIVE** panel goes between the stats and the bottom row, and the old **Start engine** button leaves the bottom row.

```
┌ Train 3 ─────────────────────────────────────────────────────────── [◂ Back] [×] ┐
│ [■ Red line ▸] [Line...]  State: Running   Speed: 1.8 tiles/s   (warning)        │  y 0
│ ┌ side view ──────────────────────────────────────────────────────────────────┐ │  y 26
│ └──────────────────────────────────────────────────────────────────────────────┘ │
│ Add: [wagon +] [wagon +] [wagon +] ...                                           │  y 154
│ (message)                                                                        │  y 260
│ ENGINE  Diesel GP          TRAIN                                                 │  y 288
│   Max speed ...              Cars ...                                            │
│ ┌ DRIVE ───────────────────────────────────────────────────────────────────────┐ │  y 404
│ │ ● Idling          [ Stop engine ]          Mode: [ Auto ][Manual]            │ │  row A
│ │ [⟲ Reverse]  [ − ]  ▕██████▏··│····▕  1.8 / set 2.0 tiles/s  [ + ]  [  GO  ] [Horn] │ │  row B
│ └──────────────────────────────────────────────────────────────────────────────┘ │
│ [Remove car]                                                      [Delete train] │  bottom
└──────────────────────────────────────────────────────────────────────────────────┘
```

Panel: `Skin.Well`, x 0, y 404, width = content width, height 84; inner padding 8.

**Row A** (y +8, height 30):

| Element | x | width | Content |
|---|---|---|---|
| Engine lamp | 8 | 14 | circle (`Skin.ColourSwatch`): grey Off, amber blinking 2 Hz Starting and ShuttingDown, green Idling/Running |
| Engine text | 28 | 170 | "Engine off", "Starting…", "Idling", "Running", "Stopping, then off", "Shutting down…" |
| Engine button | 204 | 130 | "Start engine" (Off), "Stop engine" (Idling/Running), disabled with "Starting…" / "Shutting down…" |
| "Mode:" label | 470 | 48 | |
| Auto / Manual | 520, 596 | 74 each | two `TextButton`s used as a segmented switch: the active one `Skin.SetPushed(true)` |

**Row B** (y +46, height 30):

| Element | x | width | Enabled when |
|---|---|---|---|
| Reverse | 8 | 84 | Manual, speed 0, engine on |
| − | 98 | 30 | Manual, set speed > 0 |
| Speed gauge | 134 | 150 | always: a bar 0 … MaxSpeed, filled to the current speed (green), a white tick at the set speed (Manual only), a red tick at the speed limit under the train when it is below MaxSpeed (shown in Manual too, as information: it isn't enforced) |
| Speed text | 290 | 150 | Manual: "1.8 / set 2.0 tiles/s"; Auto: "1.8 tiles/s" |
| + | 446 | 30 | Manual, set speed < MaxSpeed |
| Go / Stop | 482 | 110 | one button: "GO" when Go is off (green text), "STOP" when on (red text); enabled unless the engine is ShuttingDown or a shutdown is pending (Go with the engine Off starts it) |
| Horn | 598 | 92 | engine not Off |

In **Auto** mode Reverse, − and + are disabled (greyed, with the tooltip "Manual mode only" through `RTSHover`, as the add buttons do).

All buttons get the UI click sound already (`RTSUISkin.Bevelled` hook); Horn also plays the horn in the world.

### 8.2 State text

`RailScreens.StateText(train)` (used by the train window and the Trains list) becomes, in order:

1. NoPower → "No power"; Crashed / Crashing as now.
2. Engine Off → "Engine off"; Starting → "Starting engine"; ShuttingDown → "Shutting down"; shutdown pending → "Stopping".
3. Go off → speed > 0 ? "Stopping" : "Held" (Auto) / "Stopped" (Manual).
4. Manual → standing at an open end ? "End of track" : "Manual".
5. Auto → as now ("At stop", "Waiting at end", "No route", "At signal" / "Waiting for Train N", "Driving").

### 8.3 Trains list

No new buttons *(Q10 unanswered; spec call)*. The state column shows the new texts, and a small "M" before the name marks a train in Manual mode.

### 8.4 Hotkeys

The buttons are the controls (Kubos, Q6). Each drive action also gets a key-binding slot, **unbound by default**: `[SerializeField] Key engineKey, goKey, fasterKey, slowerKey, reverseKey, hornKey, modeKey = Key.None` on `RailScreens` (the component that owns the train window and lives on the world, so the fields show in its Inspector). `TrainDrivePanel.HandleKeys()` runs for the train window's train while the window is open, otherwise for the driver's panel's train while that panel shows (§8.5), only if the train isn't crashed, and, for each key that is not `Key.None` and was pressed this frame (`Keyboard.current[key].wasPressedThisFrame`, the pattern in `SignalTool.KeyPressed`), does what the button does. Faster/slower repeat while held, like the buttons. With every key at `None` nothing is read. A key settings screen is for later.

### 8.5 Driver's panel (main screen, bottom right)

Kubos's flow: click a train → its train window opens → click **Manual** → close the window → the drive controls are now on the main screen, in the **bottom right corner**, and the game view is free to watch the train.

```
                                                           ┌ Train 3 · Manual ───── [▢] [End manual] ┐
                                                           │ ● Running   [Stop engine]             │
                                                           │ [⟲] [−] ▕████▏··│··▕ 1.8/2.0 [+] [STOP] [Horn] │
                                                           └───────────────────────────────────────┘
   [Rail][Stops][Engines] | [Objects] | [Brush]   (bottom toolbar, centred)                screen corner ┘
```

- **What it is**: a `TrainDriveHud` MonoBehaviour that `RailScreens` adds next to itself (like its windows). Its own overlay canvas (`RTSUISkin.OverlayCanvas`, sorting order below the windows' canvas and at the toolbar's), the toolbar's frame (`Skin.BarFrame`) and pixel scale. Anchored bottom right with the toolbar's `screenMargin`. The bottom toolbar is centred (`BarAlignment.Center` in the sample scene), so the corner is free; at narrow widths the HUD moves up above the toolbar's top edge if the two rects overlap (check each frame with the toolbar's frame rect).
- **Contents**: the same `TrainDrivePanel` as in the window, built in a **compact layout** (`TrainDrivePanel(..., compact: true)`, about 400 × 110 at 1x): title row with the train name, "Manual" and the state text; row A engine lamp, engine text and button; row B Reverse (icon-sized), −, gauge with "1.8 / 2.0", +, Go/Stop, Horn. No Auto/Manual switch in the HUD (that stays in the window).
- **Title buttons**: **[▢]** opens the train window for that train (the window then hides the HUD); **[End manual]** calls `EndManual()`: the train brakes to a stop and waits, Auto, engine running, until it gets a line or Go in its window; the HUD hides.
- **Which train**: the one manual train (`TrainController.ManualTrain`). Only one can be Manual at a time (§5.6), so there is no switcher. Auto trains never get the HUD (Kubos).
- **When it shows**: there is a manual train, not deleted and not crashed, and **no `RTSWindow` is open** (one thing at a time, as RailUI.md decided; the window has the full panel anyway). Tools may be on while it shows: it is a HUD, not a window, so it doesn't switch tools off.
- **It ends** when the train goes back to Auto (End manual, or Auto in its window), another train goes Manual (the HUD switches to it), the train is deleted, or it crashes (the HUD shows "Crashed" for 3 s, then hides).
- **Clicks**: the HUD is uGUI under the EventSystem, so the tools' `IsPointerOverGameObject` checks already ignore clicks on it. The train pick in `RailScreens` (left click with no tool on) must skip clicks over the HUD too: give `TrainDriveHud` a `static bool CoversScreenPoint(Vector2)` like `RTSWindow.CoversScreenPoint` and check both.
- **Keys**: the unbound key slots of §8.4 drive the HUD's train while it shows.

---

## 9. Implementation: shared reference

### 9.1 Rules for the implementing session

1. **One phase per session** (C1 … C4, §10). Tasks in order. Don't start the next phase until the current phase's *Done when* passes.
2. Before coding read this doc in full, RailSystem.md, RailNetwork.md §5-§7, SoundSystem.md §5, the memory notes `unity-cli-testing-gotchas` and `sound-system-status`.
3. Code style as the existing files: namespace `TerrainEditor`, no asmdefs, Input System only, plain English comments, short sentences.
4. **Auto trains must drive exactly as before** once their engine is on and Go is set, apart from the timing in §5.4. The existing **Rail Self-Test** (179 checks, one random physics failure known: SoundSystemImplementation.md §10) and the **Sound Self-Test** (21) must stay green after every phase, with the test helpers moved to the new API (C1 task 4).
5. Sound never changes the train (SoundSystemImplementation.md §0 rule 4).
6. Run editor menus with Play mode stopped. Don't save `SampleScene` (dirty before this work).
7. Work on the branch the coordinator names. **Commit only when Kubos asks. Never mention Claude in commit messages.** Needs a Remote Control session on the PC with Unity open (project instructions).
8. At the end of each phase: post the self-test results, the hand-test list and any deviation; update §11 here and the status line at the top.

### 9.2 Files

New:

```
Assets/Scripts/Rails/TrainController.Controls.cs     C1, C3   engine and movement state machines, commands, manual mode
Assets/Scripts/Editor/Placement/RailSelfTest.Controls.cs   C1, C3   new Rail Self-Test checks
Assets/Scripts/Rails/UI/TrainDrivePanel.cs           C4       the DRIVE panel, full (train window) and compact (HUD) layouts
Assets/Scripts/Rails/UI/TrainDriveHud.cs             C4       the driver's panel in the bottom right corner (§8.5)
```

Existing files touched (the complete list):

| File | Change | Phase |
|---|---|---|
| `Rails/TrainController.cs` | `EngineRunning` becomes a computed getter; `StartEngine`/`StopEngine` move to Controls.cs; `Tick`: `TickControls(dt)` first, `!EngineRunning` → `!CanDrive`, dwell/wait release lead (§5.4), `EndTick(before)` last; `Drive`: manual speed cap; `Arrive`: manual end; `Plan`: skip `PlanLine` in Manual | C1, C3 |
| `Rails/TrainController.Authority.cs` | `UpdateAuthority`: `if (!EngineRunning) return;` → `if (!CanDrive && Motion != MotionState.Releasing) return;` | C1 |
| `Rails/TrainController.Crash.cs` | `BeginCrashing`, `EnterCrashed`: `EngineRunning = false;` → `ForceEngineOff();` | C1 |
| `Rails/UI/RailScreens.cs` | `StateText` per §8.2; the unbound key fields of §8.4; adds `TrainDriveHud`; `DrivenTrain`; the train pick skips the HUD | C1, C3, C4 |
| `Rails/UI/TrainWindow.cs` | size 720 × 600; remove `engineButton`; build and refresh `TrainDrivePanel`; pass the key fields to it | C4 |
| `Rails/RailLines.cs` | `Assign(train, line)`: with a line and the engine on (Idling/Running), also `train.Go()` (End manual's "wait for a line") | C3 |
| `Rails/UI/TrainListWindow.cs` | "M" marker before manual trains' names | C4 |
| `Audio/EngineSoundDriver.cs` | `EngineSoundPhase`, phase-driven start/stop, `stopFade` | C2 |
| `Audio/TrainAudio.cs` | read `EnginePhase`/`Motion`; release, doors and bell on state entries; `PlayHorn()`; load from Motion | C2 |
| `Audio/VehicleSoundProfile.cs` | `stopFade` and `departure` fields; horn tooltip | C2 |
| `Audio/SoundIds.cs` | `SteamWhistle`, `SteamCocks`, `AwaitingClips` | C2 |
| `Editor/Audio/SoundSpecs.Train.cs` | horn specs (interval), `Train.Whistle.Steam`, `Train.Steam.Cocks`, `ProfileSpec.StopFade` / `Departure`, Steam `Horn` and `Departure` | C2 |
| `Editor/Audio/SoundBankBuilder.Extras.cs` | copy `StopFade`, `Departure` | C2 |
| `Editor/Audio/SoundSelfTest.cs` | the clip check skips `SoundIds.AwaitingClips` and logs them | C2 |
| `Editor/Audio/SoundSelfTest.Train.cs` | driver checks to the phase API; new checks (C2 task 6) | C2 |
| `Editor/Placement/RailSelfTest.cs` | `PlaceTrain`/`PlaceElectric`: `StartEngine(instant: true); Go(instant: true);` `TestEngine` rewritten for the new timeline | C1 |
| `Editor/Placement/RailSelfTest.Crashes.cs`, `RailSelfTest.Network.cs`, `Editor/Placement/CrashLab.cs` | every `StartEngine()` → `StartEngine(instant: true); Go(instant: true);` | C1 |
| `docs/SoundSystem.md` | §5.4-§5.5 and the decision table: new timing, horn | C2 |
| `docs/RailSystem.md` | train section: engine, motion and modes | C4 |

Anything else: write it in §11 first.

### 9.3 Public API (`TrainController.Controls.cs`)

```csharp
public enum EngineState { Off, Starting, Idling, Running, ShuttingDown }
public enum MotionState { Stopped, Releasing, Accelerating, Cruising, Braking }
public enum DriveMode { Auto, Manual }

public partial class TrainController
{
    public const float ReleaseSeconds = 1f;
    public const float ShutdownSettle = 2f;
    public const float SpeedStep = 0.25f;
    /// <summary>Manual overrun at an open end: below this a train stops dead, at or above it derails (Accidents on).</summary>
    public const float BufferSpeed = 0.5f;
    /// <summary>Standing at least this long before Go releases the brakes again (a quick signal re-ask doesn't).</summary>
    public const float ReapplyAfter = 0.5f;

    [Tooltip("Seconds the engine takes to start. 0 = by traction (diesel 4.5, electric 3.5, steam 2.5).")]
    [SerializeField, Min(0f)] private float engineStartSeconds;
    [Tooltip("Seconds the engine takes to shut down. 0 = by traction (diesel 4.3, electric 3.5, steam 3).")]
    [SerializeField, Min(0f)] private float engineStopSeconds;

    public EngineState EnginePhase { get; }       // not "Engine": that is the engine vehicle (Vehicles[0])
    public MotionState Motion { get; }
    public DriveMode Mode { get; }
    public bool GoRequested { get; }
    public bool ShutdownPending { get; }
    public float ManualSpeed { get; }             // tiles/s, 0..MaxSpeed
    public float StartSeconds { get; }            // by field or traction
    public float StopSeconds { get; }
    /// <summary>Seconds left in Starting or ShuttingDown (0 otherwise), for the UI.</summary>
    public float EngineTimer { get; }
    public bool EngineRunning { get; }            // Idling or Running (kept for old readers)

    public bool CanStartEngine { get; }           // Off, not crashed or derailed
    public bool CanStopEngine { get; }            // Starting, Idling or Running, not pending
    public bool CanGo { get; }                    // engine not ShuttingDown, no shutdown pending, not crashed or derailed (Off: Go starts it)
    public bool CanReverse { get; }               // Manual, Speed == 0, engine on, not derailed or crashed

    public void StartEngine(bool instant = false);   // instant: straight to Idling (tests, CrashLab); Auto: also sets Go
    public void StopEngine(bool instant = false);    // instant: straight to Off, Go cleared, brakes as today
    public void Go(bool instant = false);            // starts an Off engine first; instant: no Releasing
    public void Stop();                              // clears Go
    public void SetMode(DriveMode mode);              // Manual: ends manual control of any other train first
    public void EndManual();                         // Stop() then Auto: waits for a line or Go
    public static TrainController ManualTrain { get; } // the one train in Manual mode, or null
    public void SetManualSpeed(float tilesPerSecond); // clamped, rounded to SpeedStep
    public void Faster();  public void Slower();      // ± SpeedStep
    public bool ReverseByHand();                      // false if !CanReverse

    internal void ForceEngineOff();                   // crash: Off at once, Go cleared, no pending
}
```

**Naming:** `TrainController` already has `public RollingStock Engine => Vehicles[0];`, used widely, and a property can't share its type's name, so the engine state property is **`EnginePhase`** (type `EngineState`). In this doc `train.Engine` is always the vehicle.

---

## 10. Phases

### C1. Engine and movement state machines (Auto mode only)

**Goal:** the separation works for auto trains: start engine, idle, Go, release, drive; Stop holds; Stop engine brakes, settles, shuts down. No UI change except the state text, no sound change yet.

#### Task 1. `TrainController.Controls.cs`: state and commands

Fields: `enginePhase` (behind `EnginePhase`), `motion`, `mode`, `goRequested`, `shutdownPending`, `manualSpeed`, `engineTimer`, `releaseTimer`, `standingTime` (seconds at speed 0), `speedBefore`.

- `StartEngine(instant)`: if `!CanStartEngine` return. `instant` → `enginePhase = Idling`; else `Starting`, `engineTimer = StartSeconds`. In **Auto** mode it also sets `goRequested = true` (Q1); in Manual it doesn't.
- `StopEngine(instant)`: if crashed return. `instant` → `enginePhase = Off`, `goRequested = false`, `shutdownPending = false`. Else if Starting → `ShuttingDown` at once (`engineTimer = StopSeconds`); if Idling/Running → `goRequested = false`, `shutdownPending = true`.
- `Go(instant)`: if `!CanGo` return; if the engine is Off → `StartEngine(instant)` first; `goRequested = true`; `instant` → `motion = Accelerating` if the engine is on (skips Releasing; next tick sets the real motion).
- `Stop()`: `goRequested = false`.
- `StartSeconds`: `engineStartSeconds > 0 ? engineStartSeconds : traction switch { Diesel 4.5, Electric 3.5, Steam 2.5 }` (read `Engine.traction`, the vehicle). `StopSeconds` the same with 4.3 / 3.5 / 3.0. (`TractionKind { Diesel, Electric, Steam }` in `RollingStock.cs`.)
- `EngineRunning => enginePhase == Idling || enginePhase == Running`.

#### Task 2. `TickControls(dt)` and `EndTick()`

Called first in `Tick` (after the `Network == null` return, before `SyncNetwork`, so a crashed train is handled by `ForceEngineOff` earlier):

```
switch enginePhase:
  Starting:     engineTimer -= dt; if <= 0 → Idling
  ShuttingDown: engineTimer -= dt; if <= 0 → Off
  Idling/Running:
     if shutdownPending and Speed == 0 and standingTime >= ShutdownSettle → ShuttingDown, engineTimer = StopSeconds, shutdownPending = false
motion:
  if motion == Stopped and EngineRunning and goRequested and !shutdownPending and WantsToMove():
        standingTime >= ReapplyAfter → Releasing, releaseTimer = ReleaseSeconds
        else                         → Accelerating   (a halt shorter than ReapplyAfter: brakes never fully applied)
  if motion == Releasing: releaseTimer -= dt; if <= 0 → Accelerating
     (if Go is cleared or the engine stops during Releasing → Stopped)
speedBefore = Speed
```

`WantsToMove()`: false while Dwelling or WaitingAtEnd with `waitLeft > ReleaseSeconds`, while `WaitingAtSignal` (the signal hasn't cleared), and in Manual with `manualSpeed == 0`; else true. The lead-in of §5.4 falls out of this: at `waitLeft == ReleaseSeconds` the train starts Releasing.

`EndTick()` last in `Tick` (every return path: wrap the body or call it before each `return`; the cleanest is renaming the current body to `TickBody(dt)` and `Tick` = `TickControls; TickBody; EndTick`):

```
if Speed == 0: standingTime += dt; if motion is Accelerating/Cruising/Braking → Stopped
else: standingTime = 0; motion = Speed > speedBefore + eps ? Accelerating : Speed < speedBefore - eps ? Braking : Cruising
if EngineRunning: enginePhase = (Speed > 0 || motion == Releasing) ? Running : Idling
```

Releasing is never overwritten by `EndTick` (speed is 0 during it).

#### Task 3. `Tick` changes in `TrainController.cs`

- `CanDrive` as §5.3 (`Motion` is Accelerating/Cruising/Braking, so Stopped and Releasing hold the train).
- Line 307-318: `moving || !EngineRunning` → `moving || !CanDrive`; `if (!EngineRunning) { BrakeToHalt … }` → `if (!CanDrive) { … }`. Careful: Dwelling and WaitingAtEnd must still count down while the train stands with Go on. So the order becomes: if `!EngineRunning || !goRequested || shutdownPending` → brake and return (waits frozen, as today). Else the `switch (State)`: Dwelling / WaitingAtEnd count down as now; `default:` → `if (Motion is Stopped or Releasing) hold (Speed stays 0, UpdateAuthority already ran) else Drive(dt)`.
- `UpdateAuthority`: the `!EngineRunning` early return → `if (!EngineRunning || !goRequested) return;` so a releasing train asks at a near signal; a held train keeps what it holds and asks for nothing (as today with the engine off).
- Crash file: `ForceEngineOff()` in `BeginCrashing` and `EnterCrashed`.

#### Task 4. Test helpers and existing checks

- `RailSelfTest.PlaceTrain`/`PlaceElectric` and every other `StartEngine()` in editor code (grep `StartEngine(` under `Assets/Scripts/Editor`): `StartEngine(instant: true); Go(instant: true);`. This keeps all 179 existing checks on the old timing.
- `TestEngine` (`RailSelfTest.cs` ~line 917) is rewritten as C1 task 5 check 1.

#### Task 5. Rail Self-Test checks (`RailSelfTest.Controls.cs`, called from the main runner)

1. **Engine timeline**: diesel on the oval, `start: false`. 100 ticks: Off, Stopped, not moved. `StartEngine()` (Auto): Starting, `GoRequested` true; tick 4.4 s: still Starting, speed 0, not moved. Tick to 4.6 s: Idling then Releasing. Speed stays 0 for 1.0 s ± 1 tick, then Accelerating; after 4 s more: Cruising at the curve limit (1.9-2.001, as the old check).
1b. **Go starts the engine**: a second diesel, engine Off, `Go()`: Starting at once, moves only after `StartSeconds + ReleaseSeconds`.
2. **Stop holds**: running train, `Stop()`: Braking, then Stopped; engine Idling; stays put 2 s. `Go()`: Releasing 1 s, moves again.
3. **Stop engine while moving**: `StopEngine()` at 2 tiles/s: next tick still Running and braking (speed > 0); `ShutdownPending` true; after the halt the engine is Idling for 2.0 s (±1 tick), then ShuttingDown for 4.3 s, then Off. `StartEngine()` during ShuttingDown does nothing.
4. **Dwell timing unchanged**: the line check that measures a dwell (find the existing dwell check in `RailSelfTest.Lines.cs`) with a train started the normal way (not instant): departure time from the stop equals the old one ± 1 tick, and Releasing started `ReleaseSeconds` before it.
5. **Waits freeze while held**: a dwelling train, `Stop()` for 3 s, `Go()`: the dwell finishes 3 s (± 1 tick + the release beat if it was already inside it) later than without the hold.
6. **Crash turns the engine off**: reuse the Crashes head-on: both trains `EnginePhase == Off`, `GoRequested` false, `ShutdownPending` false.
7. **Signal re-ask doesn't re-release**: a train arriving at a signal that clears within 0.25 s never enters Releasing (it didn't stand ≥ `ReapplyAfter`); one that waits 2 s does.

#### Done when (C1)

Rail Self-Test: all old checks as before (179, the known random one aside) plus the new ones; Sound Self-Test 21/21 untouched. Hand test (Play, sample scene): start a train's engine, it stands while the engine starts, then leaves after a beat; Stop, it brakes and holds; Go, it leaves again; Stop engine while running, it stops, then shuts down a few seconds later (watch the state text).

### C2. Audio timing and horn

**Goal:** §7 is audible: start-up before moving, release before moving, shut-down only after the stop; horn and whistle play.

#### Task 1. Profiles and specs

- `VehicleSoundProfile.stopFade` (float, tooltip "Seconds the engine loops take to fade out after the shut-down sound starts"), default 1.5.
- `ProfileSpec.StopFade`; Diesel/DieselUS 2.5, Electric 1.5, Steam 2.0; `SoundBankBuilder.Extras` copies it.
- `VehicleSoundProfile.departure` (string, empty = none) and `ProfileSpec.Departure`, copied by `SoundBankBuilder.Extras`.
- Steam profile `Horn = "Train.Whistle.Steam"`, `Departure = "Train.Steam.Cocks"`.
- Horn specs: `TrainShot("Train.Horn.Diesel", "Sfx_Horn_Diesel_*", 1f, 6f, 90f, 4, 0.6f, 0.01f)`, same for electric; new `TrainShot("Train.Whistle.Steam", "Sfx_Whistle_Steam_*", 1f, 6f, 90f, 4, 0.6f, 0.01f)` and `TrainShot("Train.Steam.Cocks", "Sfx_Steam_Cocks_*", 0.9f, 4f, 60f, 3, 0.5f)`.
- `SoundIds.SteamWhistle`, `SoundIds.SteamCocks`, and `SoundIds.AwaitingClips = { HornElectric, SteamWhistle, SteamCocks }` (§7.5).

#### Task 2. Clips (none now)

No stand-ins (Q9). Run *Create Sound Bank* so the three new defs exist with no clips. When Kubos sends recordings: cut and level them like the other Pixabay cuts (`process_sources.py`, world one-shots -20 dBFS) into `Assets/Audio/Licensed/Train/` as `Sfx_Horn_Electric_NN.wav`, `Sfx_Whistle_Steam_NN.wav`, `Sfx_Steam_Cocks_NN.wav`, re-run *Create Sound Bank*, and remove the ids from `AwaitingClips`.

#### Task 3. `EngineSoundDriver`

Per §7.4: `EngineSoundPhase`, `Update(speed01, load01, phase, dt)`, `lastPhase` instead of `wasRunning`; the fade-out time from `profile.stopFade`; the `[Obsolete]` bool overload. Steam chuffs stop as soon as the phase is not On (they already need `runFade > 0.5`).

#### Task 4. `TrainAudio`

- `Running` → `Phase` (`EngineSoundPhase`) from `train.EnginePhase` and `State == NoPower`.
- Section 8 of `LateUpdate` ("Stopping and leaving"): keep `airRelease` on reaching speed 0 (unchanged rule); **remove** the brake release at speed > 0.05; play `brakeRelease` on `Motion` changing **to** Releasing.
- `ComputeLoad`: from `train.Motion`: Releasing 0.5, Accelerating `0.5 + 0.5 × clamp(accel / Acceleration)`, Cruising 0.4 if `speed01 > 0.05`, Braking 0, Stopped 0; 0 if the engine isn't on.
- Doors: also on `Motion` → Releasing while `State == Dwelling`; drop the play on leaving Dwelling. Bell: `departBell = 3` on Releasing → Accelerating when the train was Dwelling or WaitingAtEnd.
- `public bool PlayHorn()` per §7.5.
- Steam departure: a flag set on entering Releasing; on the next chuff (`engine.Chuffs` went up) play `profile.departure` at the lead and clear the flag.

#### Task 5. Docs

SoundSystem.md: §5.4 engine start/stop timing (the table of §7.3 in short), §5.5 horn on the button, decision table Q5 note. SoundSystemImplementation.md §10: one line pointing here.

#### Task 6. Sound Self-Test checks (`SoundSelfTest.Train.cs`)

1. **Driver phases**: diesel driver with a manager and the test clock. Phase Starting at t0 → log has `Train.Diesel.Start` "played" at t0; idle loop volume < 0.1 at t0 + 0.2 s, ≥ 0.95 × target at t0 + `startFade`. Phase ShuttingDown at t1 → `Train.Diesel.Stop` at t1, loops ≤ 0.05 at t1 + `stopFade`. Phase On → Off with no ShuttingDown (crash path): no `Stop` id logged.
2. **No shut-down sound while moving** (Play harness, Crash Lab oval, diesel, accidents off): start the engine the normal way, Go, run 5 s, `StopEngine()`. In the log: `Train.AirRelease` at the halt, then `Train.Diesel.Stop` ≥ `ShutdownSettle` − 0.1 s later; no `Diesel.Stop` before the halt.
3. **Start before move** (same harness): `Train.Diesel.Start` logged; the train's front hasn't moved until `StartSeconds + ReleaseSeconds`; `Train.BrakeRelease` logged ≥ `StartSeconds` after the start and before the speed first passes 0.
4. **Horn**: diesel `PlayHorn()` with the engine on → `Train.Horn.Diesel` "played"; with the engine Off → returns false, nothing logged; 5 calls in one frame → one "played" (merge/interval). Electric and steam: their horn ids are the profile's (`Train.Horn.Electric`, `Train.Whistle.Steam`) and the call doesn't throw with an empty def.
5. **Bank**: every engine profile has a horn id that the bank has (clip or not); the P1 clip check passes with `AwaitingClips` and logs the three ids.

#### Done when (C2)

Sound Self-Test 21 + 5 green; Rail Self-Test unchanged. **Hand-listen list** for Kubos: start each of the diesel, electric and Mogul (engine sound starts, train stands); Go (brake hiss, diesel revs, then it moves); Stop at speed (squeal, air release, engine keeps idling); Stop engine at speed (no shut-down sound until a couple of seconds after the stop); horn on the diesel (electric and steam stay silent until recordings come); an electric running off the wires and back.

### C3. Manual mode (controller)

**Goal:** §5.5, §5.6 and §6 in the controller, tested without UI.

#### Task 1. Mode and speed

- `SetMode(mode)`: per §5.6 (rounding up with `Mathf.Ceil(Speed / SpeedStep) × SpeedStep`, clamp to MaxSpeed); refuse when crashed or derailed.
- `SetManualSpeed`, `Faster`, `Slower`: clamp to `[0, MaxSpeed]`, round to `SpeedStep`; `MaxSpeed` itself is always reachable (the last step may be shorter).
- `Go()` in Manual with `manualSpeed == 0` → `manualSpeed = 2 × SpeedStep` first.
- `ManualTrain` static (reset on Play like `TrainController.All`), `EndManual()`, and `SetMode(Manual)` ending the previous manual train, per §5.6. `OnDisable` clears `ManualTrain` if it is this train.
- `RailLines.Assign`: `if (line != null && train.EngineRunning) train.Go();` after the existing assignment.

#### Task 2. Driving

- `Plan()`: `if (Line == null || Mode == DriveMode.Manual) return;` before `PlanLine()`.
- `Tick`: in Manual the `switch (State)` calls `DriveManual(dt)` instead of `Drive(dt)`.
- `DriveManual(dt)`: `float wanted = Mathf.Min(maxSpeed, manualSpeed); Speed = MoveTowards(Speed, wanted, (wanted > Speed ? acceleration : braking) * dt); float moved = Move(Speed * dt);` If `moved < Speed * dt - 1e-4` the front hit an open end: `Overrun(Speed)`, then `Speed = 0; atManualEnd = true`. `PassWaypoints` is not needed (no route).
- `Overrun(float speed)`: if `speed >= BufferSpeed` (const 0.5) and `Network.Accidents` → start a derailment of the front vehicle through the crash system (find the entry point in `Derailment.cs` / `TrainController.Crash.cs`; write it in §11). Else nothing (stop dead).
- `UpdateAuthority` in Manual: only `ReleaseBehind()`; no `FindSignalAhead`, no asking. `SignalRoom`, `CloseRoom` and `SpeedCap` are not used by `DriveManual`.
- `SetMode(Manual)`: `ReleaseAhead(true)`; `signalAhead = null`; State → `Driving` from Dwelling / WaitingAtEnd / WaitingAtSignal / NoRoute.
- `ReverseByHand()`: `if (!CanReverse) return false; Reverse(); Plan(); atManualEnd = false; return true;`
- `WantsToMove()` (C1): Manual and `manualSpeed == 0` → false; Manual and `atManualEnd` (not reversed since) → false.
- Deadlock / ring release: nothing changes; a manual train is never `WaitingAtSignal`.

#### Task 3. Rail Self-Test checks (`RailSelfTest.Controls.cs`)

1. **Speed steps**: `SetManualSpeed(1.13)` → 1.25; `Faster()` ×20 → `MaxSpeed`; `Slower()` ×20 → 0.
2. **Follows the set speed**: Manual on the straight dead-end line (`BuildLine`), set 1.5, Go: within 0.01 of 1.5 after 3 s; set 0.5: brakes at the braking rate (speed after 0.5 s = 1.5 − 0.5 × braking ± 1 tick) to 0.5.
3. **Speed limits ignored**: Manual on the oval at set 3.0: speed on the curve reaches 3.0 (± 0.01).
4. **Overrun, slow**: Manual towards a dead end at 0.25: the front stops at the very end (not `endMargin` before), speed 0, no derail, `CanReverse` true; `ReverseByHand()` + Go → drives away the other way.
4b. **Overrun, fast, Accidents off**: at 2.0: stops dead at the end, no damage, State not Crashed.
4c. **Overrun, fast, Accidents on**: at 2.0: the train derails (Crashing then Crashed), engine Off.
5. **Reverse refused while moving**: `ReverseByHand()` at speed → false, nothing changes.
6. **Passes a signal at Stop**: two trains on the signalled line used by the Network checks (find the block test that puts a standing train beyond a signal in `RailSelfTest.Network.cs`); the manual one drives past the signal at Stop without slowing, asks for nothing (`SignalAhead` null, no reservation by it), and the signal stays at Stop. Accidents off: it passes through the standing train.
6b. **Auto trains still see it**: a manual train standing in a block; an auto train at the signal into that block is refused (`BlockedBy` is the manual train).
6c. **Switching to Manual frees the stretch ahead**: an auto train holding a cleared stretch → `SetMode(Manual)`: the stretch is released and its signal goes back to Stop.
7a. **One manual train**: A Manual, then B `SetMode(Manual)`: A is Auto, Go off, brakes to 0 and stays 5 s with its engine running; `ManualTrain` is B. `EndManual()` on B: same, `ManualTrain` null. B given a line (`RailLines.Assign`): Go on, it leaves.
7. **Auto → Manual keeps the speed**: an auto train at 2.0 → `SetMode(Manual)`: `ManualSpeed` 2.0, speed next tick within one tick's acceleration of 2.0; a dwelling auto train switched to Manual leaves `Dwelling`.
8. **Manual → Auto resumes the line**: a lined train driven by hand away from its route, back to Auto: it plans, reaches its `NextStop` and dwells there.
9. **Points as set**: Manual through a switch (the switch test world of the Network checks) with the points set to the diverging route: the front ends on the diverging segment; flipped, on the straight one.

#### Done when (C3)

All Rail checks green (old, C1, C3); Sound Self-Test unchanged.

### C4. UI

**Goal:** §8: the DRIVE panel, the driver's panel in the corner, state texts, key slots, list marker.

#### Task 1. `TrainDrivePanel.cs`

A plain class (not a MonoBehaviour) owned by `TrainWindow`, built in `OnBuild` and refreshed from `Refresh` and every frame from `Update` (the lamp blinks and the gauge moves):

```csharp
internal sealed class TrainDrivePanel
{
    public TrainDrivePanel(RTSUISkin skin, RectTransform parent, float y, float width, bool compact = false);
    public void SetTrain(TrainController train);
    public void Refresh();                 // texts, enabled states, pushed Auto/Manual
    public void Tick(float unscaledDt);    // lamp blink, gauge, held +/- repeat
    public void HandleKeys();              // §8.4, called by TrainWindow.Update while open
}
```

Built from `Skin.Well`, `Skin.TextButton`, `Skin.Label`, `Skin.ColourSwatch`, `RTSUISkin.TopLeft`, `RTSUISkin.SetEnabled`, `Skin.SetPushed`, `RTSHover` (tooltips on disabled buttons, the pattern of `TrainWindow.UpdateTooltip`). The gauge is three `Image`s (back, fill, set tick) plus the limit tick. Holding + / −: an `RTSHover`-like pointer-down/up component, or `EventTrigger` with `PointerDown`/`PointerUp`; repeat after 0.4 s every 0.15 s.

Button actions: engine → `StartEngine()` / `StopEngine()`; Auto/Manual → `SetMode`; Go/Stop → `Go()` / `Stop()`; − / + → `Slower()` / `Faster()`; Reverse → `ReverseByHand()` (refusal → `UIRefuse`); Horn → `train.GetComponent<TrainAudio>()?.PlayHorn()` (false → `UIRefuse`).

#### Task 2. `TrainWindow`

- `Size` → 720 × 600. Remove `engineButton`, `EngineClicked` and its refresh line; `removeButton` moves to x 0.
- Panel at y 404 (the stats end about y 400; check the `Column` heights after the change with a screenshot).
- `Refresh`: `drivePanel.Refresh()`; crashed → the panel's buttons disabled.
- `Update`: `drivePanel.Tick(Time.unscaledDeltaTime); drivePanel.HandleKeys();`.

#### Task 3. List and state

- `TrainListWindow`: "M " before the name of a Manual train.
- `RailScreens.StateText` per §8.2 (C1 did the engine part; add the Manual part).

#### Task 4. `TrainDriveHud.cs` and `RailScreens`

```csharp
public class TrainDriveHud : MonoBehaviour
{
    internal void Init(RailScreens owner, RTSUISkin skin);
    public TrainController Train { get; }            // the train shown, or null
    public bool Showing { get; }
    public static bool CoversScreenPoint(Vector2 screenPoint);
    // Shows TrainController.ManualTrain; no state of its own beyond the crash message timer.
}
```

- `RailScreens` adds the HUD; the HUD reads `TrainController.ManualTrain` each frame, so nothing has to tell it about mode changes.
- `TrainDriveHud.Update`: visibility per §8.5 (`RTSWindow` needs a `public static bool AnyOpen => openWindows.Count > 0;` if there is none), `panel.Tick`, `panel.HandleKeys()` while showing, overlap check with the toolbar.
- Pick: wherever `RailScreens` checks `RTSWindow.CoversScreenPoint` before picking a train, also check `TrainDriveHud.CoversScreenPoint`.

#### Task 5. Play checks and screenshots

Harness (scratch folder, `unity command script run`, focus settings from the testing notes): open the train window on a sample train; invoke the panel buttons' `onClick` in order (Start engine, Go, Manual, + × 4, Stop, Reverse, Go, Horn, Stop engine) stepping frames between; after each, read `EnginePhase`, `Motion`, `Mode`, `ManualSpeed` and the panel's texts and enabled states against §8.1. Take screenshots of the window in Off, Starting, Auto running and Manual running (deviceScaleFactor 1 for checks; send Kubos one at 2).

HUD harness: open a train's window, press Manual, close the window → the HUD shows, bottom right, not overlapping the toolbar, with that train's name; its Go, + and Horn work (same reads as above); opening any window hides it, closing brings it back; End manual: the train brakes to 0, Mode Auto, Go off, engine still running, HUD hidden, and it stays put for 5 s; assigning it a line then sends it off; putting a second train in Manual ends the first (it brakes and waits) and the HUD shows the second; a click over the HUD doesn't open a train window. Screenshot of the full screen with the HUD.

#### Done when (C4)

Play checks pass; screenshots posted; all self-tests green. **Hand-test list**: everything in §8.1 by mouse, a key bound in the `RailScreens` Inspector works (all unbound by default), the tooltips on disabled buttons, a manual train running a red signal, overrunning a dead end slow and fast, reversing out, switching modes while moving, the Trains list markers, the driver's panel flow of §8.5 (Manual in the window, close, drive from the corner, reopen, End manual, then a line or Go to send it off again), the HUD next to the toolbar at a narrow window size.

---

## 11. Deviations and notes (fill in while implementing)

| Date | Phase | What changed from this plan, and why |
|---|---|---|
| | | |

## 12. Briefing a session

```
Implement phase C<N> of docs/TrainControlsV2.md. Branch: <branch>. Do the tasks in order, run the phase's checks
and the existing Rail and Sound self-tests, post results and the hand-test list, update §11 and the status line.
Don't commit unless asked; never mention Claude in commit messages. Needs a Remote Control session on the PC with
Unity open.
```

---

## 13. Kubos's answers (2026-12-05)

| # | Question | Answer, and what the plan does |
|---|---|---|
| Q1 | In Auto mode, is starting the engine enough to send the train on its line, or must Go be pressed too? | **No Go needed, but with a delay if the engine is off.** Start engine sets Go in Auto; the train leaves once start-up is done. Go with the engine off starts it first (any mode). |
| Q2 | Add Reverse for Manual mode? | **Yes**, only at a standstill. |
| Q3 | Protected manual trains, or full control? | **Full manual control, no limits, no overrides.** Manual trains pass signals at Stop, ignore speed limits and overrun track ends (§6). |
| Q4 | Target speed or notched throttle? | **Target speed.** |
| Q5 | Horn on the button only, or automatic rules too? | **Button only.** |
| Q6 | Hotkeys? | **Controls on the UI; key slots exist but are unbound** (§8.4). |
| Q7 | Short (clip-length) or realistic start and stop times? | **Short.** |
| Q8 | Steam cylinder-cock hiss on departure? | **Yes** (`Train.Steam.Cocks`, waiting for a recording, §7.5). |
| Q9 | Recordings for the electric horn and steam whistle, or stand-ins? | **Kubos will pick recordings; keep the sounds empty for now.** |
| Q10 | Go/Stop buttons in the Trains list? | Not answered; the plan keeps the list without drive buttons. |
| Q11 | tiles/s or km/h? | **tiles/s.** |
| Q12 | Does a manual train keep driving when its window closes? | **Yes.** "Window" means the train window (opened by clicking a train or from the Trains list); closing it doesn't stop a manual train. |

| Q12b | (2026-12-05, Kubos) Manual controls should be on the main screen after the window is closed. | **The driver's panel, bottom right** (§8.5). |
| Q13 | Driver's panel: one train or several? Auto trains too? | **Only one manual train at a time.** The panel has **End manual**: the train stops and waits until it gets a line or Go from its window. Auto trains don't get the panel. Manual driving is a small extra, not the point of the game. |

Still open (not blocking C1-C2): Q10, and whether the fast-overrun derailment of §6 should also happen with Accidents off (the plan says no: Accidents off means no damage anywhere).
