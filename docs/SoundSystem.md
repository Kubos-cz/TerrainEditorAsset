# Sound System (plan)

Status: **built** (2026-12-04): phases S1-S6 implemented with generated stand-in sounds, see SoundSystemImplementation.md §10 for the as-built notes. All questions in §14 answered by Kubos the same day. Written from the code as it is on `crash-improvements` (375d45e). The project has no audio code, no `AudioSource`, no clips and no mixer yet; `ProjectSettings/AudioManager.asset` is at its defaults.

Read first: [ContentPipeline.md](ContentPipeline.md) §1 and §9 (how content is generated and registered), [RailSystem.md](RailSystem.md) §6 (`TrainController`), [CrashTimeline.md](CrashTimeline.md) §3.6 and §4 (crash events and playback), [VoxelTerrain.md](VoxelTerrain.md) §7-§10 (water, placeables, toolbar, camera).

Hand it to implementing sessions **one phase at a time** (§12). All code goes in the `TerrainEditor` namespace, Unity 6000.6, Input System only, no asmdefs. Commit only when Kubos asks; commit messages never mention Claude.

---

## 0. Summary

- **One `SoundManager`** on the World owns a pool of `AudioSource`s, five volume **buses** (Music, Effects, UI, Ambience, plus Master), voice limits, cooldowns and distance culling. Gameplay never touches an `AudioSource`.
- **Sounds are data.** Each sound is a `SoundDef` ScriptableObject (clips, volume and pitch ranges, bus, 2D/3D, distances, limits) with a string **id**. A `SoundBank` holds all of them. Both are written by an editor menu from a spec table, like the vehicle `Specs` lists, and from WAVs made by a Python generator in `Tools/AudioGen/`, like `Tools/ArtGen/`.
- **New content gets sound by naming convention**, with no code: placing `Wagon_Hopper` plays `Place.Wagon_Hopper` if it exists, else `Place.Wagon`, else `Place.Default`. Vehicles point at a `VehicleSoundProfile` (engine loops, horn, brakes); new engines of an existing kind reuse a profile.
- **Gameplay reaches sound in two ways.** Continuous sound (engines, wheels, ambience) comes from **observer components** that read public state each frame (`TrainController.Speed`, `State`, `EngineRunning`), so the rail code doesn't change. One-shots are **one line at the event site**: `GameSound.Play(SoundIds.SignalArm, position)`, or a listener on an existing C# event (`VoxelObjectPlacer.Placed`, `TrackTool.Placed`, `RTSWindow.Closed`).
- **The listener sits near the camera's focus point**, not on the camera, so zooming out fades the world instead of muting everything at the default RTS distance.
- **Phases:** S1 core and buses, S2 UI and placement sounds (no settings window: that comes with the main menu), S3 train sounds, S4 crash sounds, S5 ambience, S6 music player. Each has an automatic self-test (voice counts, levels measured on the listener, parameters) and a short hand-listening list for Kubos.

---

## 1. What exists to hook into

| System | Hook | What sound uses it for |
|---|---|---|
| `TrainController` | `Speed`, `State` (9 `TrainState`s), `EngineRunning`, `Braking`, `MaxSpeed`, `Engine.traction`, vehicles list | engine, wheels, brakes, horn on departure, all by polling |
| `TrainController.StartEngine/StopEngine` | public methods | engine start-up and shut-down one-shots (also seen by polling `EngineRunning`) |
| `CrashPlayback.Fire(RunEvent)` | `RunEventKind` Crush, Derail, Break, Kink, Rest, with `Speed`, `Value`, `Body` | crash impacts in time with the timeline |
| `WreckContact.OnCollisionEnter` | `relativeVelocity`, contact point; already calls `Train.GroundHit` | thrown cars hitting ground and each other |
| `TrainController.GroundHit`, `CrashDebris.Add/AddPiece` | position, speed | debris showers (aggregated) |
| `RailNetwork.TryFlipPoints` | succeeds or gives a reason | points lever clank, or refusal buzz |
| `TrackSignal.SetAspect` | aspect change | semaphore arm clunk |
| `VoxelObjectPlacer.Placed/Removed`, `TrackTool.Placed/Removed` | C# events with the GameObject | place and remove sounds by convention |
| `RTSUISkin.Bevelled` (used by `IconButton`, `TextButton`) | every bevelled button is made here | one click sound for all buttons |
| `RTSToolbar.IconClicked/SubIconClicked`, `RTSSideBar.Clicked`, `RTSWindow.Open/Close`, `RTSConfirmButton.Confirmed` | events and methods | tool toggles, window open/close, the "Sure?" confirm |
| `VoxelRTSCamera` | private focus, yaw, distance | listener position (needs small public getters) |
| `VoxelTerrain` / `VoxelWorld` | `HasWater`, `GetWater`, heights, `BlockAtColumn`, decorations per block | ambience zones |
| `VoxelClouds` | wind setting | wind direction and strength for ambience (optional) |
| `PlayerPrefs` | already used by `TrackTool` for its toggles | volume settings |

There is **no day/night cycle** ([Lighting.md](Lighting.md): fixed midday) and no game pause or time scale. The ambience design leaves a `TimeOfDay` input for later (§8.4).

---

## 2. Architecture

### 2.1 Files

```
Assets/Scripts/Audio/
  SoundManager.cs          // the one manager: pool, buses, limits, listener rig
  SoundDef.cs              // ScriptableObject: one sound
  SoundBank.cs             // ScriptableObject: id -> SoundDef, playlists, vehicle profiles
  SoundIds.cs              // const string ids used by code (the bank must contain them)
  GameSound.cs             // static facade: Play, PlayUI, StartLoop, Lookup with fallbacks
  SoundBus.cs              // enum + volume/mute/duck state, PlayerPrefs
  LoopHandle.cs            // a running loop an emitter owns (volume, pitch, position, virtual)
  VehicleSoundProfile.cs   // ScriptableObject: engine/wheel/brake/horn ids and curves
  TrainAudio.cs            // observer on each train: engine, wheels, brakes, horn
  CrashAudio.cs            // maps RunEvents and wreck contacts to sounds, rate-limited
  PlacementAudio.cs        // listens to placers, track tool, points, signals
  UIAudio.cs               // listens to toolbar, side bar, windows
  AmbienceController.cs    // samples the world round the listener, drives beds and spot sounds
  MusicPlayer.cs           // playlists, crossfade, gaps
Assets/Scripts/Editor/Audio/
  SoundBankBuilder.cs      // menu: Create Sound Bank (spec table -> assets, in place)
  AudioClipImporter.cs     // AssetPostprocessor: import settings by file-name prefix
  SoundSelfTest.cs         // menu: Sound Self-Test
  SoundLab.cs              // menu/window: audition every def, drive a fake train's parameters
Assets/Audio/              // Sfx_*, Loop_*, Amb_*, Music_*, UI_* .wav/.ogg, by folder
Assets/Audio/Bank/         // SoundBank.asset, SoundDef_*.asset, Profile_*.asset, Playlist_*.asset
Tools/AudioGen/            // Python (numpy + scipy) generators, README, preview_all.wav
```

### 2.2 `SoundManager`

A `MonoBehaviour` added to the World by the same code that adds `RailNetwork` and `RailLines` (`RailScreens.Start` adds missing components to the world; the manager is added there or by a menu, and found with a static `Instance`). It holds a reference to the `SoundBank`.

- **Pool.** 48 `AudioSource` children made at start, reused. A one-shot takes a free source, sets clip, volume, pitch, position, 2D/3D settings from its `SoundDef`, and returns it when the clip ends. Loops take a source for as long as their `LoopHandle` lives and is audible (§2.5).
- **Voice limits**, checked before a sound starts:
  - per `SoundDef`: `maxInstances` (e.g. 4 for `Crash.Crush`), and `stealOldest` or "refuse";
  - per bus: Effects 32, Ambience 8, UI 4, Music 2;
  - global: the pool size. Unity's own limit is raised to 64 real voices in `AudioManager.asset` so ours is the one that bites.
  - When the pool is full, the new sound's **priority score** (`def.priority × volume at the listener`) is compared to the quietest playing sound; the lower one loses.
- **Cooldown** per def (`minInterval`, e.g. 0.05 s for clacks, 0.3 s for UI hover) and per def-and-owner (one crash body can't fire its ground thud 20 times in a second).
- **Distance cull.** A 3D one-shot whose position is beyond `maxDistance` of the listener is not started at all. It still counts as "fired" for the self-test log.
- **Timing.** One-shots fired in the same frame for the same def merge into one with the loudest intensity (a crash fires many events per frame).
- **Debug log.** The manager keeps the last 256 fired, refused and culled sounds (frame, id, position, reason) and a list of live voices. The self-tests read them by reflection, and a `Tools > Voxel Terrain > Sound > Show Voices` overlay shows them in Play mode.

### 2.3 Buses (volume groups) without an Audio Mixer asset

The content rule is that every asset comes from a generator (ContentPipeline.md §1.1). Unity's `AudioMixer` asset can only be built by hand in the Audio Mixer window or through internal editor types (`AudioMixerController`) by reflection, which is fragile. So the plan uses **code buses**:

| Bus | Holds | Default volume |
|---|---|---|
| Master | everything (multiplies the others) | 0.8 |
| Music | music player | 0.5 |
| Effects | trains, crashes, placement, signals | 0.8 |
| Ambience | wind, water, birds | 0.6 |
| UI | clicks, windows, refusals | 0.7 |

A source's volume is `def.volume × intensity × bus × master`, recomputed each frame for loops and when a slider moves. A bus can be **ducked**: a big crash ducks Music and Ambience by 40 % for 1.5 s, the settings window ducks nothing. Volumes and mutes are saved to `PlayerPrefs` (`Sound.Volume.Music`, etc.), the same store `TrackTool` uses.

Effects that would need a mixer (reverb in tunnels, a low-pass when zoomed out) are done with per-source `AudioLowPassFilter`/`AudioReverbFilter` components on the pool's sources, set from the def. If that proves too limited, switching to a mixer later only changes `SoundManager`: defs keep naming a bus (open question Q4).

### 2.4 2D and 3D, and the listener

| Kind | spatialBlend | Rolloff | Doppler |
|---|---|---|---|
| UI, music | 0 (2D) | none | 0 |
| Ambience beds (wind, general water) | 0, panned by code | none | 0 |
| Ambience spots (birds in a tree, a stream) | 1 (3D) | linear, min 4, max 40 tiles | 0 |
| World effects (trains, crashes, placement) | 1 | logarithmic, min/max per def | 0 |

Doppler is off everywhere: the RTS camera pans fast and would bend every pitch.

**Listener.** The `AudioListener` moves from the camera to a `Sound Listener` object that `SoundManager` places each frame at `Lerp(focus, camera, 0.25)` with the camera's yaw (no pitch, so left and right stay screen left and right). `VoxelRTSCamera` gets two read-only properties, `Focus` and `Distance`. Effects then sound as loud at the screen centre at every zoom, and fall off towards the screen edges. On top, Effects get a **zoom gain**: 1 up to the default distance, down to 0.4 at the farthest zoom, so a far view is calmer and ambience (wind) takes over.

**Scale.** A vehicle is about 2.25 tiles long, so 1 tile is about 9 m and `MaxSpeed` 3 tiles/s is about 100 km/h. Distances in defs are in tiles. A diesel is audible to about 60 tiles; a UI click is 2D.

### 2.5 Loops and virtual voices

`GameSound.StartLoop(id, owner)` returns a `LoopHandle` that the emitter keeps and updates (`Volume`, `Pitch`, `Position`, `Stop(fade)`). The manager decides each frame which handles get a real source: handles beyond `maxDistance`, or below the audible threshold, or past the per-def limit (e.g. `Train.Engine` max 6, nearest first) are **virtual**: they keep their state but hold no source. When one becomes audible it starts at a random point in the clip, faded in over 0.2 s. So 40 trains on the map cost 6 engine voices.

### 2.6 `GameSound` facade

```csharp
GameSound.Play(string id, Vector3 position, float intensity = 1f, Object owner = null);
GameSound.PlayUI(string id);
GameSound.PlayFirst(Vector3 position, params string[] ids);      // first id the bank has
GameSound.Lookup(string prefix, string name, string category);   // the convention in 3.4
LoopHandle GameSound.StartLoop(string id, Object owner);
```

All of them do nothing (and log once) if there is no manager or no bank, so scenes and self-tests without audio keep working, and **every existing self-test stays silent and unchanged**.

---

## 3. Authoring and registering sounds

### 3.1 `SoundDef` (ScriptableObject)

| Field | Meaning |
|---|---|
| `id` | the key, e.g. `Train.Horn.Diesel`, `Place.Decoration`, `UI.Click` |
| `clips[]` | variations; one is picked per play, never the same one twice in a row |
| `volume`, `volumeJitter` | base and ± random |
| `pitch`, `pitchJitter` | base and ± random (e.g. ±6 % for clacks) |
| `bus` | Music, Effects, Ambience, UI |
| `spatial` | 2D, 3D |
| `minDistance`, `maxDistance`, `rolloff` | 3D only, in tiles |
| `loop` | loops are started with `StartLoop` only |
| `priority` | 0-255, Unity's sense (lower is more important) and our culling score |
| `maxInstances`, `steal` | voice limit for this def |
| `minInterval` | cooldown in seconds |
| `intensityToVolume`, `intensityToPitch` | curves: how the caller's intensity (impact speed, size) maps to loudness and pitch |
| `lowPass` | optional cutoff (e.g. distant rumble) |

### 3.2 `SoundBank`

One asset, `Assets/Audio/Bank/SoundBank.asset`, referenced by `SoundManager`. It holds the list of defs, a dictionary built at load, the `VehicleSoundProfile`s and the music `Playlist`s. Lookups are by string; code uses `SoundIds` constants so a typo is a compile error, and the self-test checks that every constant exists in the bank.

### 3.3 Generated, not hand-edited: the spec table

Like the vehicle generators (`VoxelSampleEngines.Specs`), the bank is written by a menu, **Tools > Voxel Terrain > Create Sound Bank**, from a spec table in `Editor/Audio/SoundBankBuilder.cs`:

```csharp
new SoundSpec("Train.Horn.Diesel", "Sfx_Horn_Diesel_*", Bus.Effects, Spatial.World,
              volume: 0.9f, pitch: 1f, pitchJitter: 0.02f, min: 6, max: 90, maxInstances: 3, interval: 1.5f),
```

The menu finds the clips by file pattern in `Assets/Audio/`, creates or updates each `SoundDef_<id>.asset` **in place** (same path, same GUID), fills the bank, and logs one "created/updated N sounds, M missing clips" line. Re-running it after new WAVs arrive is all a content thread does.

### 3.4 Convention lookup: content gets sound with no code

For placed things, `PlacementAudio` asks for the most specific id that exists:

1. `Place.<PrefabName>` (e.g. `Place.Signal_Semaphore`)
2. `Place.<Category>` from `VoxelPlaceableCategory` (e.g. `Place.Decoration`, `Place.Track`, `Place.Building`)
3. `Place.Default`

and the same for `Remove.*`. Decorations could go one finer by material later (`Place.Decoration` covers trees, bushes, rocks for now; a rock-specific `Place.Rock` is just a new spec line and WAV).

For vehicles, `RollingStock` gets one new optional field, `VehicleSoundProfile soundProfile`. When it's empty, `TrainAudio` uses the bank's default profile for the vehicle's `kind` and `traction` (`Profile_Diesel`, `Profile_Electric`, `Profile_Steam`, `Profile_Wagon`). So a new diesel needs nothing; a new engine with its own voice gets a profile line in the spec table.

For a future **building** with its own working sound (a factory hum, a mill), the prefab gets a small `SoundEmitter` component (`loopId`, `oneShotIds`, interval) that starts a loop with `GameSound.StartLoop` while placed. For a future **road vehicle**, `VehicleSoundProfile` is reused through an interface (§5.6).

### 3.5 Profiles

`VehicleSoundProfile` (ScriptableObject, written by the same menu):

| Field | Diesel | Electric | Wagon |
|---|---|---|---|
| `idleLoop`, `runLoop`, `heavyLoop` | idle, mid-notch, full-notch diesel | fan hum, inverter whine, traction motor | - |
| `rpmFromSpeed`, `loadToCrossfade` curves | stepped notches, slow follow | smooth, pitch ∝ speed | - |
| `startUp`, `shutDown` | crank and catch, run-down | contactor clunk + fan spin-up | - |
| `horn` | 3-chime chord | two-tone | - |
| `wheelLoop`, `jointClack`, `flangeSqueal` | from wagon default | from wagon default | rumble, clack, squeal |
| `brakeSqueal`, `airRelease` | yes | yes | yes |
| `stopSound` (dwelling) | - | - | coaches: doors; others none |
| `crashMaterial` | Heavy | Heavy | Heavy, or Light for coaches |

### 3.6 Additions to the content pipeline

ContentPipeline.md gets a §6.4 *A sound* and one line in §3.1/§4.1/§5.1 decisions: "Sound: the default profile/convention, or a new one (§6.4)". The register (§9) gets an *Audio* section. The `voxelworld-content` skill needs no change beyond the doc.

---

## 4. UI and placement sounds

| Event | Id | Where | Notes |
|---|---|---|---|
| Any bevelled button pressed | `UI.Click` | `RTSUISkin.Bevelled` adds one listener | covers toolbar, side bar, windows |
| Tool switched on / off | `UI.ToolOn`, `UI.ToolOff` | `UIAudio` on `RTSToolbar.IconClicked` + `IsToggled` | replaces the click for those buttons |
| Window opens / closes | `UI.WindowOpen`, `UI.WindowClose` | `RTSWindow.Open/Close` | |
| "Sure?" armed / confirmed | `UI.Arm`, `UI.Confirm` | `RTSConfirmButton` | delete train/line gets a heavier confirm |
| Hover over toolbar button | `UI.Hover` (very quiet, off by default) | `RTSToolbarButton.OnPointerEnter` | cooldown 0.08 s |
| Refused action | `UI.Refuse` | where tools show a refusal reason (track tool, points flip, train window "can't add car") | |
| Object placed / removed | `Place.*`, `Remove.*` | `PlacementAudio` on `VoxelObjectPlacer.Placed/Removed`, `TrackTool.Placed/Removed` | 3D at the object, by convention §3.4 |
| Terrain brush stroke | `Brush.Raise`, `Brush.Lower`, `Brush.Water` | `VoxelTerrainBrush` stroke start, then a soft loop while dragging | |
| Points flipped | `Track.Points` | `RailNetwork.TryFlipPoints` success | |
| Signal arm moves | `Track.SignalArm` | `TrackSignal.SetAspect` when the aspect changes | quiet, 3D, max 30 tiles |
| Car added / removed in the train window | `Train.Couple`, `Train.Uncouple` | train window buttons, at the train's position | |
| Engine started / stopped from the window | profile `startUp`/`shutDown` | via `TrainAudio` polling | |

UI sounds are short, dry and quiet, in the riveted-steel style of the toolbar: soft metallic ticks, not beeps.

---

## 5. Train sounds (`TrainAudio`)

### 5.1 Set-up

`TrainAudio` is added to every train by the code that builds trains (the `TrainController` prefab gets it in the engines menu, `Save` in `VoxelSampleEngines`; existing trains get one at start if missing). It reads the controller and does not change it. Per train:

- one **engine** loop set on vehicle 0 (two or three loops crossfaded),
- one **wheel** loop at the train's middle (a long train's rumble is spread with a wide `spread`),
- **joint clacks** as one-shots at each bogie,
- **brake** and **flange** loops started only when needed.

Trains beyond the engine's `maxDistance` keep virtual handles (§2.5): no sources.

### 5.2 Engine: speed and load

Each frame:

- `speed01 = Speed / MaxSpeed`
- `accel = (Speed - lastSpeed) / dt`, smoothed over 0.3 s
- `load01`: 1 while accelerating hard, ~0.4 holding speed on the flat, 0 coasting or braking (the controller's `CoastShare` state reads as negative accel without braking). When the rail system later uses mass and power (RailUI.md: "don't affect driving yet"), `load01` also scales with `TotalMass / Power`, through one function so nothing else changes.
- **Diesel:** a **notch** 0-8 from `max(load01, speed01 × 0.6)`, rounded; the rpm target follows the notch with a slow rise (0.8 s) and a quicker fall, which gives the stepped revving of a real diesel. Idle, mid and heavy loops crossfade by rpm; pitch 0.85-1.25 across each loop's range.
- **Electric:** no notches; whine pitch rises with `speed01`, traction hum volume with `load01`, fan hum always on while running.
- **Steam** (2026-12-05): a steady hiss (`Train.Steam.Idle`, full while standing, lower once moving), a steady running wash (`Train.Steam.Running`, louder and a little higher with speed), and the exhaust beat as one-shots: `Train.Steam.Chuff` fired `chuffsAtFullSpeed × speed01` times a second (12.2 at top speed: 4 per turn of the 5-texel drivers at 3 tiles/s), the first one as soon as it moves, strength 0.3 + 0.7 × `load01` (soft when drifting, sharp when pulling). Start and stop are hiss swells.
- `EngineRunning` false → loops fade out after `shutDown`; true → `startUp` then idle.
- `State` `NoPower` (electric off-wire): whine fades, contactor clunk.

### 5.3 Wheels and track

- **Rolling rumble** loop: volume ∝ `speed01` (0 below 0.05), pitch 0.8-1.2, low-passed at low speed.
- **Rail joints:** track pieces meet at tile edges, so a clack is due each time a bogie crosses a whole tile. `TrainAudio` keeps an odometer and the bogie offsets (`RollingStock.bogieSpacing`, vehicle lengths); when a bogie's distance crosses an integer, it plays `Train.Clack` at the bogie, with a tiny random delay, and the second bogie of the car gives the "da-dum". Only for the **nearest 3 trains**, and at most 12 clacks per second in total (cooldown and bus cap); the rest just get the rumble. At high speed the clacks blend into the rumble by lowering their volume.
- **Switches:** a bogie crossing a multi-route piece (`TrackPiece` with several routes) plays `Train.Frog` instead of a clack.
- **Flange squeal:** on a curve whose radius is at most 3.5 tiles (`Track_Curve`), above 30 % speed, a squeal loop fades in for the vehicles on it, volume by speed. The radius comes from the path the controller already holds.
- **Bridges and tunnels** (later, optional): a hollow variant of the rumble on bridge decks; a short reverb filter while the engine is inside a portal (`TrackStructures` knows both).

### 5.4 Brakes

- `brakeSqueal` loop when decelerating at the `Braking` rate and `Speed` is below 35 % of max: the classic squeal into a stop, peaking just before 0.
- `airRelease` ("pssh") when the train reaches 0 and enters `Dwelling`, `WaitingAtSignal` or `WaitingAtEnd`.
- Starting off: a short brake-release hiss when it leaves a halt.

### 5.5 Horn and stops

- **Horn: not played for now** (Kubos, Q5). Profiles keep a `horn` slot and the horn sounds are still made, so horn rules can be added later without new data. Ideas parked for later: a short blast on leaving a stop, a long one before a tunnel portal, urgent blasts when a crash can't be avoided, a Horn button in the train window.
- **Bell** (Kubos, Q7): the US-style engines (the BNSF-like diesel and the RS-1-like) have `profile.bell`. It rings while the train pulls into a stop (below 30 % speed, `State` going to `Dwelling`) and for 3 s as it leaves, a 3D loop on the engine, max 3 at once. Other engines' profiles leave `bell` empty.
- **Doors:** coaches (`cargoType` Passengers) play the profile's `stopSound` on arriving at a stop and again before leaving.

### 5.6 Reuse for cars and other vehicles

`TrainAudio` is split into a reusable `EngineSoundDriver` (profile + `speed01`, `load01`, `running` in, loops out) and the train-specific wheels and brakes. A future road vehicle implements a tiny interface:

```csharp
public interface IVehicleSoundSource { float Speed01 { get; } float Load01 { get; } bool Running { get; } Vector3 Position { get; } }
```

and gets engine sound with one component and a profile in the spec table. The same holds for boats or planes later.

---

## 6. Crash sounds (`CrashAudio`)

The timeline already tells us what happens and when. `CrashAudio` is notified by `CrashPlayback.Fire` (one added line: `CrashAudio.OnEvent(this, e, vehiclePosition)`) and plays:

| Event | Sound | Intensity from |
|---|---|---|
| first `Crush` of a crash | `Crash.Impact` big layered hit (low boom + metal crunch + glass) and ducks Music/Ambience | `Speed` (closing speed) |
| further `Crush` | `Crash.Crush` metal crunch | `Speed` × `Value` (depth) |
| `Derail` | `Crash.Derail` wheel screech + ballast scrape | `Speed`, `Value` |
| `Kink` | `Crash.Kink` creak/bend | fixed |
| `Break` | `Crash.CouplerSnap` | fixed |
| `Rest` | `Crash.Settle` creaks and a last hiss, 1-2 s later | the crash size |
| `WreckContact.OnCollisionEnter` (ground) | `Crash.GroundThud` | `relativeVelocity`, cooldown 0.25 s per vehicle |
| `WreckContact` between vehicles | `Crash.MetalHit` | `relativeVelocity` |
| debris pieces landing (`CrashDebris`) | `Crash.Debris` rattle: one sound per crash per 0.2 s, intensity by pieces landed | count |
| while a thrown car slides | `Crash.Scrape` loop on that vehicle, volume by its speed | rigidbody speed |
| crash ends (`Crashed`) | engines fall silent; a small `Crash.Steam` hiss loop on wrecked engines for a while (optional) | |

A crash fires many events in a few frames, so all crash defs have tight per-def limits (Crush 4, GroundThud 6, Debris 2), merging per frame (§2.2) and per-vehicle cooldowns. The first impact always wins a voice (priority 0).

The **Crash Lab** (`Editor/Placement/CrashLab.cs`) and the recorded runs (`CrashRunSamples`) are reused to test this: a sample crash must fire the expected kinds in order, within the voice limits (§11).

---

## 7. Placeables

Covered by §3.4 and §4. For later content:

| New content | What it needs for sound |
|---|---|
| a decoration | nothing (`Place.Decoration`); optionally a `Place.<Name>` spec line + WAV |
| a building | nothing to place; for a working sound, a `SoundEmitter` on the prefab with a `loopId` |
| an engine | nothing if a default profile fits; else a profile line in the spec table + WAVs |
| a wagon | nothing; coaches get doors by `cargoType` |
| a track piece | nothing; switch pieces get the frog clack automatically |
| a road vehicle | `IVehicleSoundSource` on its controller + `EngineSoundDriver` + a profile |

---

## 8. World ambience (`AmbienceController`)

### 8.1 Sampling the world round the listener

Every 0.5 s (spread over frames), sample columns in a 48 × 48 tile square round the camera focus, every 3 tiles (256 samples, via `VoxelWorld.BlockAtColumn` and the terrain getters):

| Measure | From | Drives |
|---|---|---|
| `water` share and the centroid of water columns | `HasWater` | water bed volume and position |
| `forest` share | decorations of category Decoration in the sampled blocks (trees, pines) | bird spots, leaf rustle |
| `open` share | no water, low slope, no trees | meadow insects |
| `height` | mean surface height vs. the world's snow line | mountain wind |
| `track` share | `Track` tagged objects | nothing yet (reserved) |
| camera `Distance` | `VoxelRTSCamera` | high-wind bed when zoomed out; spots fade out |

The shares are smoothed (2 s) so panning blends instead of jumping.

### 8.2 Layers

- **Beds** (2D loops, Ambience bus, always running, crossfaded by the shares): `Amb.Wind` (base, stronger with height and zoom-out), `Amb.Meadow` (insects/soft air), `Amb.Forest` (leaves), `Amb.Water` (lapping; 3D at the water centroid with a wide spread when it's close, 2D when the view is mostly lake).
- **Spots** (3D one-shots at real positions): bird calls at random sampled trees (rate by `forest` share, max 2 at once), a fish splash or duck at random water columns (rare), a gust when `height` is high. Seeded per session so they don't repeat in a pattern.
- **Wind** follows `VoxelClouds`' wind strength if it is exposed; otherwise a slow random walk.

### 8.3 Cost

256 column reads every 0.5 s and at most 8 ambience voices. The self-test measures the sampling time (target under 0.3 ms per update).

### 8.4 Later: time of day and weather

`AmbienceController` reads a `float TimeOfDay01` and `float Rain01`, both constant (midday, dry) for now. When a day cycle exists, the bed table gets night variants (crickets, owls, no birds) and the music player a night playlist. No code beyond the table is needed then.

---

## 9. Music player (`MusicPlayer`)

- **Playlists** (`Playlist` ScriptableObject in the bank: tracks, order Sequential/Shuffle, gap range in seconds). The default playlist is `Playlist.Main`. Shuffle never repeats a track until all have played, and never starts with the last track of the previous round.
- **Two sources** on the Music bus; changing track **crossfades** over 3 s with equal-power curves. Between tracks there is a random **gap** (30-90 s of silence for the blues playlist, Kubos Q6; set in the playlist), so music doesn't fatigue during long sessions.
- **Controls:** a code API only for now (`Play`, `Pause`, `Next`, `Previous`, `Shuffle`, `CurrentTrack`, `SetEnabled`). Music on/off and volume in the UI come later with the main menu (§10).
- **Context** (later): a playlist per situation (`Main`, `Night`, a short sting after a big crash, a calmer one when zoomed far out) chosen by a small rule table. Phase S6 builds only `Main` and the switching mechanism.
- **Streaming:** music clips import as Vorbis, *Streaming*, so they cost little memory (§11.4).
- The player remembers the last track and position in `PlayerPrefs`, and starts after a 5 s delay on entering Play mode.

---

## 10. Settings and volume UI: not in this plan

Decided by Kubos (Q6, Q8): volume sliders, music on/off and any sound settings belong to the **main menu / title screen / options** that come later. This plan builds no settings window and no side bar button.

What this plan leaves ready for that menu:

- `SoundBus` volumes and mutes with getters, setters and `PlayerPrefs` keys (`Sound.Volume.<Bus>`, `Sound.Mute.<Bus>`), with the defaults of §2.3;
- `MusicPlayer.SetEnabled` and its playback API (§9);
- a `Sound` section in this doc for the menu's spec to point at.

Until then volumes are changed in the Inspector on `SoundManager` (Play mode) or by the self-tests.

**Background** (Q9): sound stops when the game window loses focus (`AudioListener.pause` on `OnApplicationFocus(false)`, back on focus). No toggle. The self-test harnesses work round it (§13).

---

## 11. Getting the sounds

### 11.1 Recommended: generated by code (`Tools/AudioGen/`)

This keeps the project's rule that every asset comes from a re-runnable generator (ContentPipeline.md §1.1) and needs no licences. Python with numpy and scipy, writing 44.1 kHz 16-bit WAVs, one script per group, plus a README like `Tools/ArtGen`:

| Script | Sounds | Technique |
|---|---|---|
| `ui_sounds.py` | clicks, ticks, open/close, refuse, confirm | short filtered noise bursts, tiny metallic modal pings (a few damped sines) |
| `train_sounds.py` | diesel idle/mid/heavy loops, electric whine/hum, rumble, clacks, frog, squeal, brakes, air release, horns, couple/uncouple, doors | additive/subtractive synthesis: diesel = pulse train at firing frequency through resonant filters + noise; horns = chords of band-limited saws with vibrato and attack; squeal = narrow band-passed noise with slow FM; clacks = two damped thumps; loops cut at zero crossings with a crossfade so they loop seamlessly |
| `crash_sounds.py` | impact, crush, derail, kink, snap, thud, metal hit, debris, scrape, settle | layered: low sine thump, filtered noise crunch, banks of inharmonic damped modes for metal, granular gravel for debris; several seeded variations each |
| `ambience.py` | wind (two strengths), meadow, forest leaves, water lapping, bird calls, splash | filtered/modulated noise beds (30-60 s, seamless); birds as FM chirps with seeded patterns |
| `placement_sounds.py` | place/remove per category, brush | thuds, wood knocks, gravel crunch, splashes |
| `music.py` (optional) | simple generated tracks | see §11.3 |

Each script also writes `preview_all.wav` (every sound once, with a short gap between them) so Kubos can listen to a whole set in one go, and a `preview_sheet.png` of waveforms and spectrograms for review in the thread. The WAVs are copied into `Assets/Audio/...`; the import settings come from the file name (§11.4).

Style is **realistic** (Q3): generated sounds are judged against real recordings (layered, with room tone and natural variation), not retro synthesis. Engines, horns, crash metal and birds come from CC0 recordings (§11.2b) because synthesis struggles to make them convincing.

### 11.2 Alternative: free libraries (CC0 or royalty-free)

- **Kenney** audio packs (UI, impacts, interface): CC0, safe to ship.
- **Freesound.org** with the CC0 filter (train horns, wheels, diesel idles, ambience): CC0 items only, each source noted in `Assets/Audio/CREDITS.md`.
- **Sonniss GDC game audio bundles**: royalty-free, very good train/metal/ambience material, licence allows commercial use but not redistributing the raw library.
- **AI sound-effect generators** (text-to-SFX services) for one-offs; check each service's licence terms.

Downloads would be done by Kubos or with explicit permission, per file.

### 11.2b Decided (2026-12-04): a mix, through one processing script

Kubos chose the hybrid (Q1):

- **Generated** (§11.1): UI, placement, rail clacks, frog, brakes, flange squeal, wind and water beds.
- **CC0 recordings**: diesel engines, horns, crash metal, birdsong.
- **`Tools/AudioGen/process_sources.py`** turns every downloaded original into a game file the same way: trim, mono (except ambience beds and music), resample to 44.1 kHz, loudness-normalise to a per-group target (e.g. -18 LUFS effects, -23 LUFS ambience, -16 LUFS music), fade or crossfade loop points, and name by the §11.4 prefixes. The raw originals live in `Tools/AudioGen/sources/<group>/` with `Tools/AudioGen/sources/CREDITS.md` (file, URL, author, licence, date). So every game file is still the output of a re-runnable script, and generated and recorded sounds sit at the same levels in the mix.

### 11.3 Music (decided 2026-12-04)

**Free library tracks, blues in the style of solo/slide guitar and blues harmonica**, chosen by Kubos. Examples Kubos gave (Pixabay):

- https://pixabay.com/music/solo-guitar-blues-jam-produced-with-m-audio-session-loops-496080/
- https://pixabay.com/music/blues-blues-harp-backing-track-150544/

**Licence note:** Pixabay music is under the *Pixabay Content License*, not CC0. It allows free use in a game, commercial too, with no attribution required, but not redistributing the tracks on their own (as files others can download). Shipping them inside the game is fine; committing them to a **public** repository would count as redistribution, so keep them out of a public repo (or keep the repo private). Each track gets a line in `CREDITS.md` anyway.

Music files go in `Tools/AudioGen/sources/music/`, are levelled by `process_sources.py` to -16 LUFS with 2 s fades, and land in `Assets/Audio/Music/Music_<Name>.ogg`. `Playlist.Main` lists them in shuffle. A blues playlist suits longer gaps (§9) so the harmonica doesn't tire; start with 30-90 s.

### 11.4 Import settings by name (`AudioClipImporter`)

Like `PixelTextureImporter`, an `AssetPostprocessor` sets import settings by prefix:

| Prefix | Load type | Format | Other |
|---|---|---|---|
| `UI_*`, `Sfx_*` | Decompress On Load | PCM (short) | mono, preload |
| `Loop_*` | Decompress On Load | Vorbis 70 % | mono, preload, loop points checked by the self-test |
| `Amb_*` | Compressed In Memory | Vorbis 60 % | stereo allowed |
| `Music_*` | Streaming | Vorbis 60 % | stereo, no preload |

---

## 12. Phases

Each phase ends with: compile clean, *Sound Self-Test* green, every existing self-test (Rail, Brush) still green, and a short hand-listen list posted for Kubos. One phase per session.

### S1. Core (no audible change yet except a test beep)

- `SoundDef`, `SoundBank`, `SoundIds`, `SoundBus`, `SoundManager` (pool, limits, cooldown, cull, merge, debug log), `GameSound`, `LoopHandle`, virtual loops.
- Listener rig: `VoxelRTSCamera.Focus/Distance` getters; move the `AudioListener`; zoom gain.
- `AudioClipImporter`, `SoundBankBuilder` menu, `Tools/AudioGen/` skeleton with `ui_sounds.py` and a test tone.
- `AudioManager.asset`: 64 real voices, Doppler 0.
- Self-test (Edit mode + Play harness): bank ids resolve; voice limits hold when 200 one-shots are fired in a frame; cooldown; distance cull; merge; virtual loop takes no source and resumes; bus volume maths; `PlayerPrefs` round trip; manager-less scenes don't throw.

### S2. UI and placement

- `UIAudio`, the `Bevelled` hook, window and confirm sounds, refusals.
- `PlacementAudio` with the convention lookup; points and signal sounds; brush sounds.
- `placement_sounds.py`, rest of `ui_sounds.py`.
- Self-test: every placeable in the placers and catalogs resolves to a def (convention or default); clicking a toolbar button through the Input System fires `UI.Click` (log); bus volumes set through the API persist.
- Hand listen: click around the toolbar, place and remove each kind, flip points.

### S3. Train sounds

- `VehicleSoundProfile`, default profiles, `RollingStock.soundProfile` field, `TrainAudio` (`EngineSoundDriver`, wheels, joints, frog, flange, brakes, bell, doors).
- `train_sounds.py`.
- Self-test (Play harness on the sample world with a known oval): a train started and run up to speed shows rising engine pitch and wheel volume, notch steps for diesel, smooth for electric; clack count over N tiles equals bogies × N within limits; brake squeal appears only below 35 % while braking; the bell rings only for the US-style engines, arriving at and leaving a stop; 20 trains give at most 6 real engine voices.
- Hand listen: diesel and E60 driving an oval with stops and a tight curve, from close and RTS distance.

### S4. Crash sounds

- `CrashAudio`, the line in `CrashPlayback.Fire`, `WreckContact` and debris hooks, ducking.
- `crash_sounds.py`.
- Self-test: replay recorded runs from `CrashRunSamples`/Crash Lab: the first impact plays, kinds appear in timeline order, limits hold, nothing plays after `Rest` + settle; **level check**: the listener's peak stays below 0 dBFS (no clipping) through a full head-on (§13).
- Hand listen: a head-on and a rear-end from the Accidents menu.

### S5. Ambience

- `AmbienceController`, beds and spots, `ambience.py`.
- Self-test: with the camera over a lake, `water` share > 0.5 and the water bed is the loudest ambience layer; over forest, birds fire; zoomed out, wind dominates and spots stop; sampling time under 0.3 ms.
- Hand listen: pan from lake to forest to mountains, zoom in and out.

### S6. Music player

- `MusicPlayer`, `Playlist`, the Pixabay blues tracks through `process_sources.py` (§11.3). No UI.
- Self-test: crossfade volumes sum to constant power at sampled times; shuffle covers all tracks before a repeat; gap within its range; resume from `PlayerPrefs`.
- Hand listen: a 10-minute session with music, effects and ambience together; check balance.

### S7 (optional, later). Polish

Tunnel reverb and bridge rumble, context playlists, a crash sting, the `SoundEmitter` for the first building, night ambience once a day cycle exists, horn rules (§5.5).

---

## 13. Self-test approach

- **Sound Self-Test** menu (`Tools > Voxel Terrain > Sound Self-Test`), like Rail Self-Test: Edit-mode checks (bank, ids, clips present, import settings by prefix, loops seamless: the last and first 64 samples match within a tolerance) and Play-mode checks through `unity command script run` harnesses (§12).
- **What is checked is the manager's log and parameters**, not by ear: which ids fired, were refused or culled, how many voices, each loop's volume and pitch over time. These are read by reflection (the CLI's `eval` can't see internals; see the testing notes).
- **Level meter.** A `ListenerMeter` component (`OnAudioFilterRead` on the listener) records RMS and peak per frame. Tests assert "not silent when a train passes", "no clipping in a crash", "music ducked by about 40 % during a crash".
- **Determinism.** Random picks use a seeded `System.Random` per manager so a test run is repeatable.
- **Focus trap.** Unity mutes or pauses audio when the Editor loses focus (and the Input System disables devices, see the testing notes): harnesses set `Application.runInBackground = true` and the Input System background behaviour for the test, and restore them after.
- **Hand-listen lists** at the end of each phase, because only a person can judge whether it sounds good.

---

## 14. Questions and Kubos's answers (all answered 2026-12-04)

| # | Question | Recommendation |
|---|---|---|
| Q1 | Sound effects: generate them all in Python (keeps the "everything from a generator" rule, sounds clean and retro), or allow CC0 / royalty-free libraries for the hard ones (engines, horns, crashes)? | **Decided:** mix. Generate UI, placement, clacks, brakes, squeal, wind, water; CC0 for engines, horns, crash metal, birds; all through `process_sources.py` (§11.2b). |
| Q2 | Music: a procedural composer in Python, CC0 tracks, or your own tracks? | **Decided:** free library blues (guitar, harmonica), e.g. Pixabay; mind its licence (§11.3). |
| Q3 | Style: realistic (real diesel and squeal) or stylised to match the voxel look? | **Decided:** realistic. Generated sounds aim at real recordings, not retro synthesis. |
| Q4 | Code buses (recommended, generator-friendly) or a hand-made Unity Audio Mixer asset (easier reverb/low-pass, but made by hand once)? | **Decided:** code buses. |
| Q5 | Horn on departure from every stop, or only on the player's button and in emergencies? Many trains honking can get tiring. | **Decided:** no horn for now (§5.5). |
| Q6 | Music gaps: continuous music, or silent gaps of 20-60 s between tracks? | **Decided:** gaps; volume and music on/off come later with the main menu. |
| Q7 | US-style bell at stops for the BNSF-like and RS-1-like engines? | **Decided:** yes (§5.5). |
| Q8 | Where should the Sound settings open: a side bar button (planned), the Escape key, or both once there is a pause/main menu? | **Decided:** none in this plan; main menu and title screen later (§10). |
| Q9 | Should sound continue when the game window is in the background? | **Decided:** no, sound stops in the background, no toggle (§10). |
