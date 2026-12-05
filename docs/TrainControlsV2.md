# Train Controls v2: engine, movement and manual driving

Status: **plan** (2026-12-05), not implemented. Written from the code on branch `claude/project-thread-o2k8fr` (commit `d9ec01b`, Mogul and all three engine sound models). Waiting for Kubos's answers to §13; until then the *(spec call)* defaults below apply.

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
2. **Two separate player commands:** *Start / Stop engine* and *Go / Stop* (movement). In Auto mode Go/Stop means "run the service" / "hold here". In Manual mode the player drives.
3. **Manual mode** per train: the player sets a target speed with **+** and **−**, presses **Go** and **Stop**, can **Reverse** while standing, and blows the **Horn**. Signals, speed limits and track ends still protect the train (§6).
4. **Audio follows the states**, not the raw speed: start-up sound, then idle; brake release, then the engine notches up, then the train moves; the train stops, air release, a short pause, then the shut-down sound. Per engine type (diesel, electric, steam), with the timings in §7.
5. **Horn** for every engine: diesel and electric horns, a steam whistle, played from the new **Horn** button.
6. **New control panel** in the train window (§8): engine button with a lamp, Auto/Manual switch, Go/Stop, speed − / readout / +, Reverse, Horn.

## 3. Decisions

| Topic | Decision |
|---|---|
| Separation | Engine state and movement state are separate enums with separate commands; the UI and the sound both read them. |
| Who owns the timings | **The controller**, not the sound. Sound still never changes driving (SoundSystemImplementation.md §0 rule 4). The sound is cut and faded to fit the controller's timings (§7.1). |
| Default for a new train | Engine **Off**, movement **Stopped**, mode **Auto**, Go off. As today a new train stands still. |
| Auto mode and Go | Starting the engine does **not** make the train move. Go has to be pressed too (the separation the request asks for). *(spec call; see Q1)* |
| Go during start-up | Allowed and **queued**: the train moves as soon as the engine has started. Saves a click. *(spec call)* |
| Stop engine while moving | Allowed. It means "brake to a stop, then shut down": Go is cleared, the train brakes at its normal rate, and the shut-down starts `ShutdownSettle` seconds after it stands still. |
| Start engine while shutting down | Refused (button disabled) until the engine is Off. |
| Manual protection | Manual trains obey signals, speed limits and track ends automatically (a train-protection system). No passing signals at Stop. *(spec call; see Q3)* |
| Manual route | Follows the points **as set**, like a train without a line. The player sets points with the existing switch click; points reserved by another train can't be flipped (as today). |
| Reverse | Added as a fifth drive button (the request lists four). Without it a manual train at a dead end is stuck. Only at a standstill. *(spec call; see Q2)* |
| Horn | One blast per click, any mode, whenever the engine is not Off. |
| Hotkeys | Only while that train's window is open: **H** horn, **Space** Go/Stop, **=** / **−** (and keypad + / −) set speed, **R** reverse. Camera keys (WASD, QE, arrows) are untouched. *(spec call; see Q6)* |

## 4. Non-goals

- No change to driving physics from mass or power (still `maxSpeed`, `acceleration`, `braking`).
- No throttle notches as the player control: the player sets a **target speed**, the train accelerates and brakes at its own rates (cruise control). A notch throttle is a possible later mode.
- No saving: modes and states last for the Play session, like everything else.
- No driver's cab view or follow camera (possible later).
- No automatic horn rules (departure blast, tunnel blast, crash warning) in this pass: they stay parked (SoundSystem.md §5.5), see Q5.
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
| Start engine | Off → Starting → Idling | Stopped | stands, engine idles |
| Go | Idling | Stopped → Releasing → Accelerating … | runs its line (or shuttles), dwells and departs on its own |
| Stop | Running | Braking → Stopped | brakes at its rate and holds where it halts (not at the next stop); dwell and shuttle timers freeze, as with the engine off today |
| Go again | | Releasing → … | carries on with the plan it had |
| Stop engine (moving) | Running (pending) → ShuttingDown → Off | Braking → Stopped | brakes, stands `ShutdownSettle`, then shuts down |
| Stop engine (standing) | Idling (pending) → ShuttingDown → Off | Stopped | shuts down after the rest of `ShutdownSettle` since it halted (at once if it has stood long enough) |

Dwells and shuttle waits: when `waitLeft` falls to `ReleaseSeconds` and the train may drive, it enters Releasing; when `waitLeft` reaches 0 it leaves as today. So departures happen at the same moment as now and existing line timings stay.

### 5.5 Manual mode

```csharp
public enum DriveMode { Auto, Manual }
```

- **Set speed** (`ManualSpeed`, tiles/s): 0 … `MaxSpeed`, in steps of `SpeedStep` = 0.25 tiles/s. **+** / **−** change it by one step; holding the button repeats every 0.15 s after 0.4 s. *(spec call; see Q4)*
- **Go**: if the set speed is 0, it becomes 1 step × 2 (0.5 tiles/s) first, so Go always moves the train *(spec call)*. Then Stopped → Releasing → the train accelerates to the set speed.
- **Stop**: clears Go; the train brakes to a halt at its braking rate. The set speed is kept for the next Go.
- **Set speed to 0 with Go on**: the train brakes to 0 and stands with Go still on; **+** pulls away again (through Releasing).
- **Reverse**: only at a standstill (button disabled otherwise). Calls the existing `Reverse()` + `Plan()`: the rear-most bogie becomes the front, the train is push-pull as today. The set speed is kept.
- **Driving limit** in `Drive`: `wanted = Min(maxSpeed, ManualSpeed, √(2·braking·ahead), SpeedCap(dt))`. `ahead` is the room to the open end (less `endMargin`), to a signal at Stop, and behind a followed train, exactly as for a train without a line.
- **No stops, no dwells, no auto-reverse.** `Plan()` skips `PlanLine` in Manual mode, so there is no target. `Arrive()` with no target in Manual mode **does not** go to `WaitingAtEnd`: the train just stands at the end margin (State `Driving`, speed 0, UI "End of track").
- **The line stays assigned** while Manual: `Line` and `NextStop` are kept and resumed when the train goes back to Auto.

### 5.6 Switching modes

| From → to | Allowed | What happens |
|---|---|---|
| Auto → Manual | any time, any engine state (not crashed or derailed) | `ManualSpeed` = current speed rounded up to a step (so no jolt); Go unchanged; a dwell or shuttle wait in progress ends (State `Driving`, doors close in the sound); `Plan()` (no target now). A train `WaitingAtSignal` stays held. |
| Manual → Auto | any time | `Plan()`: the line's leg from `NextStop`, or shuttling; Go unchanged. A train standing at a dead end with no line behaves as an auto shuttle at the end (waits `shuttleWait`, then reverses). |

Switching modes never changes the engine state.

## 6. Signals, reservations and collisions in Manual mode

The block system (RailNetwork.md §6) is unchanged; a manual train is just a train with no target that follows the points as set.

- **Occupancy** is registered every tick as for any train (`UpdateOccupancy`), so auto trains see it at their signals.
- **At a signal** for its direction the manual train asks for the stretch to the next safe point exactly like a shuttle (`UpdateAuthority`, `StretchFrom`). Cleared: it reserves, the signal shows Clear. Refused: the train brakes to `SignalMargin` before the signal and waits there (`WaitingAtSignal`), with the set speed and Go kept, and pulls away by itself when the stretch clears (train protection). The UI says "Held at signal" with the blocking train's name after 20 s, as today.
- **Points**: a manual train never sets points (it has no route). If the player flips points inside a stretch the train has reserved, the flip is refused as today (`IsHeldByOther`). A flip ahead of the train outside any reservation changes where it goes; `SyncNetwork` re-plans (distance to end).
- **Reversing** frees the stretch ahead (`ReleaseAhead(true)` inside `Reverse()`), so a manual train backing out of a block frees it for others.
- **Stopping inside a reserved stretch** keeps the reservation (like an auto train held by the player): other trains wait. The Trains list shows such a train with the existing warning after 20 s (§8.3).
- **Speed limits** (RailNetwork.md §11) cap a manual train like any other (`SpeedCap`).
- **Track ends**: the train brakes in time and halts at `endMargin` before an open end. It never runs off.
- **Collisions** (`RailNetwork.Accidents`): unchanged. With Accidents on, a manual train that meets a train away from signals (on unsignalled track) collides like any train; with Accidents off it passes through. Signals are the protection, as for auto trains. A crash turns the engine Off at once and disables the controls.
- **Deadlock check**: a manual train standing still with Go off is not "waiting" for anyone, so the network's deadlock and ring-release logic (`InDeadlock`, `ReleaseInRing`) only consider it when it is `WaitingAtSignal`.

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
| Motion → Releasing | `brakeRelease` hiss; load 0.5 so the diesel climbs to notch 1-2 before moving | `brakeRelease`; motor layer rises to 0.3 | `brakeRelease` (later: cylinder-cock hiss, Q8) | was: when speed passed 0.05 |
| Accelerating / Cruising / Braking | as now (notches, whine, chuffs from `speed01`, `load01`) | as now | as now | `load01` from `Motion` instead of the measured acceleration (Accelerating = 0.5 + …, Cruising = 0.4, Braking = 0) |
| Braking below 35 % speed | brake squeal loop (as now) | same | same | |
| Motion → Stopped | `airRelease` (as now, every full stop, not after a crash or derailment) | same | same | unchanged rule |
| Engine → ShuttingDown | `shutDown` (run-down); loops fade out over `stopFade` | `shutDown` (spin-down) | `shutDown` (hiss dies away) | was: at once on `StopEngine()` |
| Engine → Off by a crash | loops stop (0.3 s), no `shutDown` | same | same | as now (`StopAll`) |
| NoPower (electric, no wires) | | fan and motor fade out over `stopFade`, `shutDown` played once; back under wires: `startUp` without a Starting state | | "power lost", not a shut-down |
| Horn button | `Train.Horn.Diesel` | `Train.Horn.Electric` | `Train.Whistle.Steam` **new** | only if the engine is not Off |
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
- Clips: diesel has two licensed clips (2.79 s and 5.69 s). **Electric has none** (its def is empty today) and **steam has no whistle**. Stand-ins from `train_sounds.py` (two-tone electric horn, a three-note chime whistle) until Kubos picks recordings (Q9). The stand-ins go to `Assets/Audio/Train/`, recordings to the git-ignored `Assets/Audio/Licensed/Train/` as with the other Pixabay cuts.
- Profiles: `Steam` gets `Horn = "Train.Whistle.Steam"`; `SoundIds` gets `SteamWhistle = "Train.Whistle.Steam"`. The `VehicleSoundProfile.horn` tooltip loses "Kept for later".
- SoundSystem.md §5.5 and the decision table get a line: horn on the player's button only (this plan); automatic rules still parked.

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
| Reverse | 8 | 84 | Manual, speed 0, engine on, not held at a signal |
| − | 98 | 30 | Manual, set speed > 0 |
| Speed gauge | 134 | 150 | always: a bar 0 … MaxSpeed, filled to the current speed (green), a white tick at the set speed (Manual only), a red tick at the speed limit under the train when it is below MaxSpeed |
| Speed text | 290 | 150 | Manual: "1.8 / set 2.0 tiles/s"; Auto: "1.8 tiles/s" |
| + | 446 | 30 | Manual, set speed < MaxSpeed |
| Go / Stop | 482 | 110 | one button: "GO" when Go is off (green text), "STOP" when on (red text); enabled when the engine is Starting, Idling or Running and no shutdown is pending |
| Horn | 598 | 92 | engine not Off |

In **Auto** mode Reverse, − and + are disabled (greyed, with the tooltip "Manual mode only" through `RTSHover`, as the add buttons do).

All buttons get the UI click sound already (`RTSUISkin.Bevelled` hook); Horn also plays the horn in the world.

### 8.2 State text

`RailScreens.StateText(train)` (used by the train window and the Trains list) becomes, in order:

1. NoPower → "No power"; Crashed / Crashing as now.
2. Engine Off → "Engine off"; Starting → "Starting engine"; ShuttingDown → "Shutting down"; shutdown pending → "Stopping".
3. Go off → speed > 0 ? "Stopping" : "Held" (Auto) / "Stopped" (Manual).
4. Manual → WaitingAtSignal ? "Held at signal" : at the end margin ? "End of track" : "Manual".
5. Auto → as now ("At stop", "Waiting at end", "No route", "At signal" / "Waiting for Train N", "Driving").

### 8.3 Trains list

No new buttons (Q10). The state column shows the new texts, and a small "M" before the name marks a train in Manual mode. A manual train held at a signal for more than 20 s gets the red warning as today.

### 8.4 Hotkeys

`TrainWindow.Update`, only while open and the train is not crashed, read with the Input System (`Keyboard.current[...].wasPressedThisFrame`, the pattern in `SignalTool.KeyPressed`): **H** horn, **Space** Go/Stop, **=** / **keypad +** faster, **−** / **keypad −** slower (with the same repeat as holding the button), **R** reverse. Ignored while a text field has focus (none exists today). Tools are off while a window is open (RailUI.md), so R does not clash with the tools' rotate key.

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
Assets/Scripts/Rails/UI/TrainDrivePanel.cs           C4       the DRIVE panel, built into TrainWindow
```

Existing files touched (the complete list):

| File | Change | Phase |
|---|---|---|
| `Rails/TrainController.cs` | `EngineRunning` becomes a computed getter; `StartEngine`/`StopEngine` move to Controls.cs; `Tick`: `TickControls(dt)` first, `!EngineRunning` → `!CanDrive`, dwell/wait release lead (§5.4), `EndTick(before)` last; `Drive`: manual speed cap; `Arrive`: manual end; `Plan`: skip `PlanLine` in Manual | C1, C3 |
| `Rails/TrainController.Authority.cs` | `UpdateAuthority`: `if (!EngineRunning) return;` → `if (!CanDrive && Motion != MotionState.Releasing) return;` | C1 |
| `Rails/TrainController.Crash.cs` | `BeginCrashing`, `EnterCrashed`: `EngineRunning = false;` → `ForceEngineOff();` | C1 |
| `Rails/UI/RailScreens.cs` | `StateText` per §8.2 | C1, C3 |
| `Rails/UI/TrainWindow.cs` | size 720 × 600; remove `engineButton`; build and refresh `TrainDrivePanel`; hotkeys | C4 |
| `Rails/UI/TrainListWindow.cs` | "M" marker before manual trains' names | C4 |
| `Audio/EngineSoundDriver.cs` | `EngineSoundPhase`, phase-driven start/stop, `stopFade` | C2 |
| `Audio/TrainAudio.cs` | read `EnginePhase`/`Motion`; release, doors and bell on state entries; `PlayHorn()`; load from Motion | C2 |
| `Audio/VehicleSoundProfile.cs` | `stopFade` field; horn tooltip | C2 |
| `Audio/SoundIds.cs` | `SteamWhistle` | C2 |
| `Editor/Audio/SoundSpecs.Train.cs` | horn specs (interval), `Train.Whistle.Steam`, `ProfileSpec.StopFade`, Steam `Horn` | C2 |
| `Editor/Audio/SoundBankBuilder.Extras.cs` | copy `StopFade` | C2 |
| `Editor/Audio/SoundSelfTest.Train.cs` | driver checks to the phase API; new checks (C2 task 6) | C2 |
| `Editor/Placement/RailSelfTest.cs` | `PlaceTrain`/`PlaceElectric`: `StartEngine(instant: true); Go(instant: true);` `TestEngine` rewritten for the new timeline | C1 |
| `Editor/Placement/RailSelfTest.Crashes.cs`, `RailSelfTest.Network.cs`, `Editor/Placement/CrashLab.cs` | every `StartEngine()` → `StartEngine(instant: true); Go(instant: true);` | C1 |
| `Tools/AudioGen/train_sounds.py` | electric horn and steam whistle stand-ins | C2 |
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
    public bool CanGo { get; }                    // engine Starting/Idling/Running, no shutdown pending, not crashed
    public bool CanReverse { get; }               // Manual, Speed == 0, engine on, State not WaitingAtSignal/Derailed/crashed

    public void StartEngine(bool instant = false);   // instant: straight to Idling (tests, CrashLab)
    public void StopEngine(bool instant = false);    // instant: straight to Off, Go cleared, brakes as today
    public void Go(bool instant = false);            // instant: no Releasing
    public void Stop();                              // clears Go
    public void SetMode(DriveMode mode);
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

- `StartEngine(instant)`: if `!CanStartEngine` return. `instant` → `enginePhase = Idling`; else `Starting`, `engineTimer = StartSeconds`.
- `StopEngine(instant)`: if crashed return. `instant` → `enginePhase = Off`, `goRequested = false`, `shutdownPending = false`. Else if Starting → `ShuttingDown` at once (`engineTimer = StopSeconds`); if Idling/Running → `goRequested = false`, `shutdownPending = true`.
- `Go(instant)`: if `!CanGo` return; `goRequested = true`; `instant` → `motion = Accelerating` if the engine is on (skips Releasing; next tick sets the real motion).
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

1. **Engine timeline**: diesel on the oval, `start: false`. 100 ticks: Off, Stopped, not moved. `StartEngine()`: Starting; `Go()` at once (queued); tick 4.4 s: still Starting, speed 0, not moved. Tick to 4.6 s: Idling then Releasing. Speed stays 0 for 1.0 s ± 1 tick, then Accelerating; after 4 s more: Cruising at the curve limit (1.9-2.001, as the old check).
2. **Stop holds**: running train, `Stop()`: Braking, then Stopped; engine Idling; stays put 2 s. `Go()`: Releasing 1 s, moves again.
3. **Stop engine while moving**: `StopEngine()` at 2 tiles/s: next tick still Running and braking (speed > 0); `ShutdownPending` true; after the halt the engine is Idling for 2.0 s (±1 tick), then ShuttingDown for 4.3 s, then Off. `StartEngine()` during ShuttingDown does nothing.
4. **Dwell timing unchanged**: the line check that measures a dwell (find the existing dwell check in `RailSelfTest.Lines.cs`) with a train started the normal way (not instant): departure time from the stop equals the old one ± 1 tick, and Releasing started `ReleaseSeconds` before it.
5. **Waits freeze while held**: a dwelling train, `Stop()` for 3 s, `Go()`: the dwell finishes 3 s (± 1 tick + the release beat if it was already inside it) later than without the hold.
6. **Crash turns the engine off**: reuse the Crashes head-on: both trains `EnginePhase == Off`, `GoRequested` false, `ShutdownPending` false.
7. **Signal re-ask doesn't re-release**: a train arriving at a signal that clears within 0.25 s never enters Releasing (it didn't stand ≥ `ReapplyAfter`); one that waits 2 s does.

#### Done when (C1)

Rail Self-Test: all old checks as before (179, the known random one aside) plus the new ones; Sound Self-Test 21/21 untouched. Hand test (Play, sample scene): start a train's engine, it stands; Go, it leaves after a beat; Stop, it brakes and holds; Stop engine while running, it stops, then shuts down a few seconds later (watch the state text).

### C2. Audio timing and horn

**Goal:** §7 is audible: start-up before moving, release before moving, shut-down only after the stop; horn and whistle play.

#### Task 1. Profiles and specs

- `VehicleSoundProfile.stopFade` (float, tooltip "Seconds the engine loops take to fade out after the shut-down sound starts"), default 1.5.
- `ProfileSpec.StopFade`; Diesel/DieselUS 2.5, Electric 1.5, Steam 2.0; `SoundBankBuilder.Extras` copies it.
- Steam profile `Horn = "Train.Whistle.Steam"`.
- Horn specs: `TrainShot("Train.Horn.Diesel", "Sfx_Horn_Diesel_*", 1f, 6f, 90f, 4, 0.6f, 0.01f)`, same for electric; new `TrainShot("Train.Whistle.Steam", "Sfx_Whistle_Steam_*", 1f, 6f, 90f, 4, 0.6f, 0.01f)`.
- `SoundIds.SteamWhistle = "Train.Whistle.Steam"`.

#### Task 2. Stand-ins (`train_sounds.py`)

- `Sfx_Horn_Electric_01.wav` (1.2 s two-tone, 370 + 466 Hz band-limited saws, 40 ms attack, slight vibrato) and `_02` (2.4 s).
- `Sfx_Whistle_Steam_01.wav` (1.5 s chime, three partials 440/554/659 Hz with breathy noise, slow attack 80 ms, pitch droop at the end) and `_02` (3 s).
- Levelled as world one-shots (-20 dBFS). Copy into `Assets/Audio/Train/`. Run *Create Sound Bank*.

#### Task 3. `EngineSoundDriver`

Per §7.4: `EngineSoundPhase`, `Update(speed01, load01, phase, dt)`, `lastPhase` instead of `wasRunning`; the fade-out time from `profile.stopFade`; the `[Obsolete]` bool overload. Steam chuffs stop as soon as the phase is not On (they already need `runFade > 0.5`).

#### Task 4. `TrainAudio`

- `Running` → `Phase` (`EngineSoundPhase`) from `train.EnginePhase` and `State == NoPower`.
- Section 8 of `LateUpdate` ("Stopping and leaving"): keep `airRelease` on reaching speed 0 (unchanged rule); **remove** the brake release at speed > 0.05; play `brakeRelease` on `Motion` changing **to** Releasing.
- `ComputeLoad`: from `train.Motion`: Releasing 0.5, Accelerating `0.5 + 0.5 × clamp(accel / Acceleration)`, Cruising 0.4 if `speed01 > 0.05`, Braking 0, Stopped 0; 0 if the engine isn't on.
- Doors: also on `Motion` → Releasing while `State == Dwelling`; drop the play on leaving Dwelling. Bell: `departBell = 3` on Releasing → Accelerating when the train was Dwelling or WaitingAtEnd.
- `public bool PlayHorn()` per §7.5.

#### Task 5. Docs

SoundSystem.md: §5.4 engine start/stop timing (the table of §7.3 in short), §5.5 horn on the button, decision table Q5 note. SoundSystemImplementation.md §10: one line pointing here.

#### Task 6. Sound Self-Test checks (`SoundSelfTest.Train.cs`)

1. **Driver phases**: diesel driver with a manager and the test clock. Phase Starting at t0 → log has `Train.Diesel.Start` "played" at t0; idle loop volume < 0.1 at t0 + 0.2 s, ≥ 0.95 × target at t0 + `startFade`. Phase ShuttingDown at t1 → `Train.Diesel.Stop` at t1, loops ≤ 0.05 at t1 + `stopFade`. Phase On → Off with no ShuttingDown (crash path): no `Stop` id logged.
2. **No shut-down sound while moving** (Play harness, Crash Lab oval, diesel, accidents off): start the engine the normal way, Go, run 5 s, `StopEngine()`. In the log: `Train.AirRelease` at the halt, then `Train.Diesel.Stop` ≥ `ShutdownSettle` − 0.1 s later; no `Diesel.Stop` before the halt.
3. **Start before move** (same harness): `Train.Diesel.Start` logged; the train's front hasn't moved until `StartSeconds + ReleaseSeconds`; `Train.BrakeRelease` logged ≥ `StartSeconds` after the start and before the speed first passes 0.
4. **Horn**: for each engine profile, `PlayHorn()` with the engine on → its horn id "played"; with the engine Off → returns false, nothing logged; 5 calls in one frame → one "played" (merge/interval).
5. **Bank**: `Train.Horn.Electric` and `Train.Whistle.Steam` have at least one clip (the P1 "every id has a clip" check covers it once the const exists).

#### Done when (C2)

Sound Self-Test 21 + 5 green; Rail Self-Test unchanged. **Hand-listen list** for Kubos: start each of the diesel, electric and Mogul (engine sound starts, train stands); Go (brake hiss, diesel revs, then it moves); Stop at speed (squeal, air release, engine keeps idling); Stop engine at speed (no shut-down sound until a couple of seconds after the stop); horn on all three; an electric running off the wires and back.

### C3. Manual mode (controller)

**Goal:** §5.5, §5.6 and §6 in the controller, tested without UI.

#### Task 1. Mode and speed

- `SetMode(mode)`: per §5.6 (rounding up with `Mathf.Ceil(Speed / SpeedStep) × SpeedStep`, clamp to MaxSpeed); refuse when crashed or derailed.
- `SetManualSpeed`, `Faster`, `Slower`: clamp to `[0, MaxSpeed]`, round to `SpeedStep`; `MaxSpeed` itself is always reachable (the last step may be shorter).
- `Go()` in Manual with `manualSpeed == 0` → `manualSpeed = 2 × SpeedStep` first.

#### Task 2. Driving

- `Plan()`: `if (Line == null || Mode == DriveMode.Manual) return;` before `PlanLine()`.
- `Drive()`: `float manualCap = Mode == DriveMode.Manual ? manualSpeed : float.PositiveInfinity;` into `wanted = Mathf.Min(maxSpeed, …, SpeedCap(dt), manualCap)`. With the cap below the current speed the train brakes at `braking` (MoveTowards already does that).
- `Arrive()`: in Manual with no target → `Speed = 0`, stay `Driving`, set `atManualEnd = true` (cleared when it moves or reverses); never `WaitingAtEnd`.
- `ReverseByHand()`: `if (!CanReverse) return false; Reverse(); Plan(); atManualEnd = false; return true;`
- `WantsToMove()` (C1): Manual and `manualSpeed == 0` → false; Manual and `atManualEnd` and the end is still ahead (`distanceToEnd - endMargin <= ReachTolerance`) → false.
- Deadlock / ring release: in `RailNetwork.Reservations.cs`, wherever trains waiting at signals are collected, nothing changes (they are `WaitingAtSignal` only). Check that a manual train standing with Go off isn't counted as waiting (State `Driving`, so it isn't).

#### Task 3. Rail Self-Test checks (`RailSelfTest.Controls.cs`)

1. **Speed steps**: `SetManualSpeed(1.13)` → 1.25; `Faster()` ×20 → `MaxSpeed`; `Slower()` ×20 → 0.
2. **Follows the set speed**: Manual on the straight dead-end line (`BuildLine`), set 1.5, Go: within 0.01 of 1.5 after 3 s; set 0.5: brakes at the braking rate (speed after 0.5 s = 1.5 − 0.5 × braking ± 1 tick) to 0.5.
3. **Speed limit still applies**: Manual on the oval at set 3.0: speed on the curve ≤ 2.001.
4. **Stops at the track end**: Manual towards a dead end at full speed: halts with the front `endMargin` (± `ArriveDistance`) before the end; stays (no reverse after `shuttleWait` + 1 s); State `Driving`; `CanReverse` true; `ReverseByHand()` → drives away the other way after Go.
5. **Reverse refused while moving**: `ReverseByHand()` at speed → false, nothing changes.
6. **Held at a signal**: two trains on the signalled line used by the Network checks (find the block test that puts a standing train beyond a signal in `RailSelfTest.Network.cs`); the manual one halts at `SignalMargin` before the signal (`WaitingAtSignal`), Go still on; move the other away: the manual one gets the stretch, the signal goes Clear, it pulls away (through Releasing).
7. **Auto → Manual keeps the speed**: an auto train at 2.0 → `SetMode(Manual)`: `ManualSpeed` 2.0, speed next tick within one tick's acceleration of 2.0; a dwelling auto train switched to Manual leaves `Dwelling`.
8. **Manual → Auto resumes the line**: a lined train driven by hand away from its route, back to Auto: it plans, reaches its `NextStop` and dwells there.
9. **Points as set**: Manual through a switch (the switch test world of the Network checks) with the points set to the diverging route: the front ends on the diverging segment; flipped, on the straight one.

#### Done when (C3)

All Rail checks green (old, C1, C3); Sound Self-Test unchanged.

### C4. UI

**Goal:** §8: the DRIVE panel, state texts, hotkeys, list marker.

#### Task 1. `TrainDrivePanel.cs`

A plain class (not a MonoBehaviour) owned by `TrainWindow`, built in `OnBuild` and refreshed from `Refresh` and every frame from `Update` (the lamp blinks and the gauge moves):

```csharp
internal sealed class TrainDrivePanel
{
    public TrainDrivePanel(RTSUISkin skin, RectTransform parent, float y, float width);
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

#### Task 4. Play checks and screenshots

Harness (scratch folder, `unity command script run`, focus settings from the testing notes): open the train window on a sample train; invoke the panel buttons' `onClick` in order (Start engine, Go, Manual, + × 4, Stop, Reverse, Go, Horn, Stop engine) stepping frames between; after each, read `EnginePhase`, `Motion`, `Mode`, `ManualSpeed` and the panel's texts and enabled states against §8.1. Take screenshots of the window in Off, Starting, Auto running and Manual running (deviceScaleFactor 1 for checks; send Kubos one at 2).

#### Done when (C4)

Play checks pass; screenshots posted; all self-tests green. **Hand-test list**: everything in §8.1 by mouse, the hotkeys, the tooltips on disabled buttons, a manual train held at a signal and released, reversing out of a dead end, switching modes while moving, the Trains list markers.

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

## 13. Open questions for Kubos

| # | Question | Default used in this plan |
|---|---|---|
| Q1 | In **Auto** mode, should starting the engine be enough to send the train on its line, or must Go be pressed too? | Go must be pressed too (strict separation). Go can be pressed during start-up and is queued. |
| Q2 | The request lists four drive buttons (Go/Stop, speed +, speed −, horn). Add **Reverse** for Manual mode? Without it a manual train at a dead end is stuck. | Yes, Reverse, only at a standstill. |
| Q3 | In **Manual** mode, should trains be protected (held at signals at Stop, kept to speed limits, stopped before track ends), or should the player be able to pass signals and overspeed (and crash, with Accidents on)? | Protected. A later "unprotected" switch is easy to add. |
| Q4 | Speed control: **target speed** in 0.25 tiles/s steps (cruise control), or a **throttle** with notches (0-8) where + / − change power and the speed follows from it? | Target speed. |
| Q5 | Horn: only on the button (this plan), or also the parked automatic rules (short blast on departure, before tunnels, before a crash)? | Button only. |
| Q6 | Hotkeys while a train window is open: H horn, Space Go/Stop, = / − speed, R reverse. OK, or other keys, or none? | As listed. |
| Q7 | Start and shut-down times: game times from the clip lengths (diesel 4.5 / 4.3 s, electric 3.5 / 3.5 s, steam 2.5 / 3 s), or longer, more realistic ones (e.g. steam 20 s to raise steam)? Longer times need longer or looped start sounds. | Clip-length times. |
| Q8 | Steam departures: add a **cylinder-cock** hiss (the white steam blast at the first chuffs) as the steam engine's brake-release sound? Needs a recording or a stand-in. | Not in this pass; steam uses the shared brake-release hiss. |
| Q9 | Horn sounds: the diesel has two recordings. The **electric horn** has none and the **steam whistle** doesn't exist. Will you pick Pixabay/Freesound recordings for them (as for the steam chuffs), or keep generated stand-ins? | Generated stand-ins until you send recordings. |
| Q10 | Should the **Trains list** get quick Go/Stop buttons per row (e.g. to hold every train at once), or a global "stop all trains"? | No, the list only shows state and an "M" for manual trains. |
| Q11 | Speed shown in **tiles/s** (as now) or a scale speed such as km/h? | tiles/s. |
| Q12 | Should a train left in Manual mode with its window closed keep driving (yes in this plan), or fall back to Auto / stop when the window closes? | Keeps driving at its set speed, protected. |
