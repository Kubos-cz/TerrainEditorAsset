# Sound System: implementation plan (handover)

Status: **P1-P6 implemented** (2026-12-04, branch `claude/project-thread-o2k8fr`) with generated stand-ins for every sound; Sound Self-Test 20/20 and the Play checks of every phase pass (§10). Waiting for Kubos's hand listen and the CC0/Pixabay downloads. This is the step-by-step build of [SoundSystem.md](SoundSystem.md), written so a session can follow it task by task. The design doc explains **why**; this doc says **what to type, where, and how to check it**. If the two disagree, this doc wins on details, the design doc on intent; note any change in §10 of this doc.

---

## 0. Rules for the implementing session

1. **One phase per session** (P0 ... P6, §3-§9). Do the tasks in order. Don't start the next phase until the current phase's *Done when* list passes.
2. Before coding, read: [SoundSystem.md](SoundSystem.md) in full, [ContentPipeline.md](ContentPipeline.md) §1, and the memory note on Unity CLI testing (`unity-cli-testing-gotchas`). For P3 also [RailSystem.md](RailSystem.md) §6; for P4 [CrashTimeline.md](CrashTimeline.md) §3.6 and §4.
3. Code style: namespace `TerrainEditor`, no asmdefs, Input System only, `Assets/Scripts/Audio/` for runtime, `Assets/Scripts/Editor/Audio/` for editor code. Comments and doc text in plain English, short sentences, like the existing files.
4. **Never change driving, crash or placement behaviour.** Sound only reads state or gets a notification. Every hook into existing code is listed in this doc; don't add others without writing them into §10.
5. Every call into the sound system must be **safe with no manager** (`GameSound` does nothing then). Existing self-tests (Rail Self-Test, Brush Self-Test) must still pass unchanged after every phase.
6. Run editor menus with **Play mode stopped**. Don't save `SampleScene` (it was already dirty before this work); nothing in this plan needs a scene change.
7. Work on the branch the user names (ask the coordinator if none). **Commit only when Kubos asks. Never mention Claude in commit messages.**
8. Downloads of sound files are done by **Kubos**, not by the session (they need a Freesound login, and downloads need his OK). The code must work with the generated stand-ins alone (§2.4).
9. At the end of each phase: post the self-test result, the hand-listen list (§9 of each phase) and any deviation, then update §10 here and the status line of SoundSystem.md.

---

## 1. Decisions already made (from SoundSystem.md §14)

| Topic | Decision |
|---|---|
| Effects | Mixed: generated (UI, placement, clacks, brakes, squeal, wind, water) + CC0 recordings (diesel engines, horns, crash metal, birds), all levelled by one script |
| Music | Pixabay blues (guitar, harmonica), shuffle, 30-90 s gaps; keep the files out of any public repository |
| Style | Realistic |
| Volume groups | Code buses, no AudioMixer asset |
| Horn | None played for now (sounds still made, profile slot kept) |
| Bell | Yes, for the US-style engines (`Engine_Diesel_BNSF`, `Engine_Diesel_RS1`) at stops |
| Settings UI | None in this plan (comes with the main menu later); API and PlayerPrefs only |
| Background | Sound pauses when the game window loses focus; no toggle |

---

## 2. Shared reference (used by all phases)

### 2.1 Files this plan creates

```
Assets/Scripts/Audio/
  SoundBus.cs                P1
  SoundDef.cs                P1
  SoundBank.cs               P1
  SoundIds.cs                P1 (grows each phase)
  LoopHandle.cs              P1
  SoundManager.cs            P1
  SoundListenerRig.cs        P1
  ListenerMeter.cs           P1
  GameSound.cs               P1
  UIAudio.cs                 P2
  PlacementAudio.cs          P2
  VehicleSoundProfile.cs     P3
  EngineSoundDriver.cs       P3
  TrainAudio.cs              P3
  CrashAudio.cs              P4
  AmbienceController.cs      P5
  Playlist.cs                P6
  MusicPlayer.cs             P6
Assets/Scripts/Editor/Audio/
  AudioClipImporter.cs       P1
  SoundSpecs.cs              P1 (the spec table; grows each phase)
  SoundBankBuilder.cs        P1
  SoundSelfTest.cs           P1 (grows each phase)
Assets/Audio/
  UI/ Placement/ Train/ Crash/ Ambience/ Music/      clips, by group
  Resources/SoundBank.asset                          the bank (loaded with Resources.Load)
  Bank/SoundDef_<id>.asset, Profile_<name>.asset, Playlist_<name>.asset
  CREDITS.md                                          every downloaded file
Tools/AudioGen/
  README.md, dsp.py, ui_sounds.py, placement_sounds.py, train_sounds.py,
  crash_sounds.py, ambience.py, process_sources.py, sources/<group>/..., sources/CREDITS.md
```

### 2.2 Existing files this plan touches (the complete list)

| File | Change | Phase |
|---|---|---|
| `Camera/VoxelRTSCamera.cs` | add `public Vector3 Focus => focus;`, `public float Distance => distance;`, `public float Yaw => yaw;`, `public float MinDistance`/`MaxDistance` getters if the zoom limits are private fields | P1 |
| `ProjectSettings/AudioManager.asset` | Real Voices 64, Doppler 0 (set from `SoundBankBuilder` with `SerializedObject` on the AudioManager asset, or by hand in Project Settings) | P1 |
| `UI/RTSUISkin.cs` | in `Bevelled(...)`, add `button.onClick.AddListener(() => GameSound.PlayUI(SoundIds.UIClick));` | P2 |
| `UI/RTSWindow.cs` | `Open()`: `GameSound.PlayUI(SoundIds.UIWindowOpen)` (only when it was not open); `Close()`: `GameSound.PlayUI(SoundIds.UIWindowClose)` after the `IsOpen` check | P2 |
| `UI/RTSConfirmButton.cs` | when it arms: `PlayUI(UIArm)`; before `Confirmed?.Invoke()`: `PlayUI(UIConfirm)` | P2 |
| `Rails/RailNetwork.cs` `TryFlipPoints` | after `SetPoints(...)`: `GameSound.Play(SoundIds.TrackPoints, piece.transform.position);` | P2 |
| `Rails/TrackSignal.cs` `SetAspect` | after the early return: `GameSound.Play(SoundIds.TrackSignalArm, transform.position);` | P2 |
| `Rails/UI/TrainWindow.cs` | after `train.AddCar(...)`: `Play(TrainCouple, train.Engine.transform.position)`; after `RemoveCar`: `TrainUncouple`; where it calls `ShowMessage(reason)` for a refusal: `PlayUI(UIRefuse)` | P2 |
| `Terrain/VoxelTerrainBrush.cs` | when a stroke starts (`stroke` becomes non-null, near line 340): one-shot by mode; while active see P2 task 6 | P2 |
| `Rails/RollingStock.cs` | add `public VehicleSoundProfile soundProfile;` (optional, null = default by kind/traction) | P3 |
| `Rails/Crash/CrashPlayback.cs` `Fire(RunEvent e)` | first lines: `PlayVehicle pv = vehicles[e.Body]; RollingStock rs = pv.Train != null && pv.Index < pv.Train.Vehicles.Count ? pv.Train.Vehicles[pv.Index] : null; CrashAudio.OnRunEvent(this, e, rs);` (`PlayVehicle` is an internal struct holding `Train` and `Index`; guard `e.Body` against the list's count; `Rest` events have no body) | P4 |
| `Rails/Crash/WreckContact.cs` `OnCollisionEnter` | after the existing `GroundHit` call: `CrashAudio.OnGroundHit(Vehicle, hit.point, speed)`; for vehicle-to-vehicle hits: `CrashAudio.OnVehicleHit(...)` | P4 |

Anything else is new files. If a phase seems to need another change, write it in §10 first.

### 2.3 Sound ids (`SoundIds.cs`)

`public static class SoundIds` with `public const string` fields. Naming: `Group.Name[.Variant]`. Full list (add each phase's block in that phase):

| Phase | Const | Id |
|---|---|---|
| P1 | `TestTone` | `Test.Tone` |
| P2 | `UIClick`, `UIToolOn`, `UIToolOff`, `UIWindowOpen`, `UIWindowClose`, `UIArm`, `UIConfirm`, `UIRefuse` | `UI.Click`, `UI.ToolOn`, `UI.ToolOff`, `UI.WindowOpen`, `UI.WindowClose`, `UI.Arm`, `UI.Confirm`, `UI.Refuse` |
| P2 | `PlaceDefault`, `RemoveDefault` and the prefixes `PlacePrefix = "Place."`, `RemovePrefix = "Remove."` | `Place.Default`, `Remove.Default`, plus `Place.Decoration`, `Place.Track`, `Place.Stop`, `Place.Signal`, `Remove.Decoration`, `Remove.Track` (category ids are built by code, not consts) |
| P2 | `TrackPoints`, `TrackSignalArm`, `TrainCouple`, `TrainUncouple`, `BrushRaise`, `BrushLower`, `BrushWater`, `BrushLoop` | `Track.Points`, `Track.SignalArm`, `Train.Couple`, `Train.Uncouple`, `Brush.Raise`, `Brush.Lower`, `Brush.Water`, `Brush.Loop` |
| P3 | engine/wheel ids used by the default profiles | `Train.Diesel.Idle`, `Train.Diesel.Mid`, `Train.Diesel.Heavy`, `Train.Diesel.Start`, `Train.Diesel.Stop`, `Train.Electric.Fan`, `Train.Electric.Whine`, `Train.Electric.Motor`, `Train.Electric.Start`, `Train.Electric.Stop`, `Train.Rumble`, `Train.Clack`, `Train.Squeal`, `Train.BrakeSqueal`, `Train.AirRelease`, `Train.BrakeRelease`, `Train.Bell`, `Train.Doors`, `Train.Horn.Diesel`, `Train.Horn.Electric` |
| P4 | crash | `Crash.Impact`, `Crash.Crush`, `Crash.Derail`, `Crash.Kink`, `Crash.CouplerSnap`, `Crash.Settle`, `Crash.GroundThud`, `Crash.MetalHit`, `Crash.Debris`, `Crash.Scrape` |
| P5 | ambience | `Amb.Wind`, `Amb.WindHigh`, `Amb.Meadow`, `Amb.Forest`, `Amb.Water`, `Amb.Bird`, `Amb.Splash`, `Amb.Gust` |
| P6 | music | none (playlists hold the clips) |

### 2.4 Stand-ins first, real files later

Every id gets a **generated** clip from `Tools/AudioGen/` in the phase that adds it, even the ones meant to be CC0 recordings. When Kubos later drops a recording into `Tools/AudioGen/sources/<group>/` and `process_sources.py` writes it with the same file name, re-running *Create Sound Bank* swaps it in with no code change. So no phase waits for downloads.

File naming (the importer uses the prefix, the spec table uses the pattern):

| Prefix | Use | Example |
|---|---|---|
| `UI_` | UI one-shots | `UI_Click_01.wav` |
| `Sfx_` | world one-shots | `Sfx_Clack_01.wav`, `Sfx_Crash_Impact_03.wav` |
| `Loop_` | world loops | `Loop_Diesel_Idle.wav` |
| `Amb_` | ambience beds and spots | `Amb_Wind.wav`, `Amb_Bird_02.wav` |
| `Music_` | music | `Music_BluesHarp.mp3` |

Variations are `_01`, `_02`, ...; a spec's pattern `Sfx_Clack_*` picks them all up.

### 2.5 Python tools (numpy only)

The machine has Python 3.12 with **numpy and Pillow, no scipy, no ffmpeg**. So:

- WAV in and out with the standard `wave` module, 44100 Hz, 16-bit, mono unless stated.
- `Tools/AudioGen/dsp.py` holds the shared helpers (write them in P1, extend as needed): `write_wav(path, x, sr=44100)`, `read_wav(path)`, `noise(n, rng)`, `sine(f, n)`, `env_adsr(n, a, d, s, r)`, `exp_decay(n, t60)`, `fft_filter(x, lo, hi)` (zero the spectrum outside a band, smooth 50 Hz edges), `lowpass(x, fc)` / `highpass(x, fc)` via `fft_filter`, `one_pole(x, a)` (a short Python loop is fine for one pass), `normalize_rms(x, dbfs)`, `peak_limit(x, ceiling=0.89)`, `fade(x, in_s, out_s)`, `loop_crossfade(x, xfade_s)` (overlap the tail onto the head so the loop is seamless), `modes(freqs, t60s, amps, n)` (sum of damped sines, for metal), `preview_all(paths, out)` (concatenate with 0.4 s gaps), `preview_sheet(paths, out_png)` (waveform + simple spectrogram per file via `numpy.fft`, drawn with Pillow).
- Every script: `python Tools/AudioGen/<script>.py <outdir>`; seeded `numpy.random.default_rng(<fixed seed>)`; writes WAVs + `preview_all.wav` + `preview_sheet.png` into `<outdir>`. Then copy the WAVs (not the previews) into `Assets/Audio/<Group>/`. Same habit as `Tools/ArtGen` (don't point it at `Assets` directly).
- **Levels** (RMS of the whole file, then peak-limited to -1 dBFS): UI -24 dBFS, placement -22, world one-shots -20, crash impacts -16, loops -22, ambience beds -26, ambience spots -24. These make the defaults in the spec table sound balanced at volume 1; tune volume in the spec table, not by re-levelling.
- `process_sources.py` (P3) uses `ffmpeg` **if it is on PATH** (decode MP3/FLAC/OGG, `loudnorm`), else accepts WAV only. Installing ffmpeg needs Kubos's OK (`winget install Gyan.FFmpeg` or `choco install ffmpeg`).

### 2.6 How to run tests through the Unity CLI (summary of the testing notes)

- Compile: wait for `unity command editor status` to say `ready`, then `unity command console get --level error --tail 50`.
- Menus: `unity command menu execute "Tools/Voxel Terrain/Sound Self-Test"` (Play mode stopped), then read the console for the `[SoundSelfTest] N of M passed` line.
- Play checks: write a harness file **outside `Assets`** (e.g. in the session scratch folder) with a static method, run with `unity command script run --file <file> --entry Class.Method`. Public API only; reach private fields with reflection. "Unknown error" usually means the harness didn't compile: try a tiny file first.
- Focus: Unity pauses audio and the Input System when the Editor loses focus. Harnesses set `Application.runInBackground = true`, the Input System's `backgroundBehavior = IgnoreFocus` and `editorInputBehaviorInPlayMode = AllDeviceInputAlwaysGoesToGameView`, and restore them. `SoundManager` must **not** pause on focus loss when `SoundManager.IgnoreFocusForTests` is true.
- Multi-step Play checks: one harness call that registers an `EditorApplication.update` callback and steps through frames (each CLI call costs 3-6 s).

---

## 3. P0. Prerequisites (10 minutes, same session as P1)

1. `git status`: note the already-dirty files (SampleScene, `_Recovery`); don't touch them.
2. `python -c "import numpy, PIL"` works. Note whether `ffmpeg -version` works (for P3+).
3. Create the folders of §2.1 (with Unity's `.meta` files created by Unity on refresh; don't write `.meta` by hand).

---

## 4. P1. Core

**Goal:** the manager, buses, pool, limits, loops, listener and bank exist and are tested. One audible thing: the test tone.

### Task 1. `SoundBus.cs`

```csharp
public enum SoundBus { Music, Effects, Ambience, UI }   // Master is separate
public static class SoundVolumes
{
    // Defaults: Master 0.8, Music 0.5, Effects 0.8, Ambience 0.6, UI 0.7
    public static float Master { get; set; }                      // setter clamps 0..1 and saves
    public static float Get(SoundBus bus); public static void Set(SoundBus bus, float v);
    public static bool IsMuted(SoundBus bus); public static void SetMuted(SoundBus bus, bool m);
    public static float Effective(SoundBus bus);                 // master * bus * (muted ? 0 : 1) * duck(bus)
    public static void Duck(SoundBus bus, float amount, float seconds); // amount 0..1, e.g. 0.4 = 40 % quieter
    internal static void Tick(float unscaledDt);                 // duck recovery
    public static event System.Action Changed;
    // PlayerPrefs keys: "Sound.Volume.Master", "Sound.Volume.<Bus>", "Sound.Mute.<Bus>"; load lazily on first use.
    public static void ResetToDefaults();                         // for tests
}
```

Duck: the duck factor goes to `1 - amount` within 0.1 s, holds for `seconds`, and returns to 1 over 1 s; several ducks take the deepest.

### Task 2. `SoundDef.cs`

`[CreateAssetMenu]` not needed (the builder creates them). `public class SoundDef : ScriptableObject` with public fields exactly as SoundSystem.md §3.1: `id`, `AudioClip[] clips`, `volume = 1`, `volumeJitter = 0`, `pitch = 1`, `pitchJitter = 0`, `SoundBus bus`, `bool spatial`, `minDistance = 2`, `maxDistance = 40`, `AudioRolloffMode rolloff = Logarithmic`, `bool loop`, `int priority = 128`, `int maxInstances = 4`, `bool stealOldest = true`, `float minInterval = 0`, `AnimationCurve intensityToVolume = Linear(0,0,1,1)`, `AnimationCurve intensityToPitch = Constant 1`, `float lowPassHz = 0` (0 = off), `float spread = 0`.

Method `AudioClip Pick(System.Random rng, ref int lastIndex)`: random index, never `lastIndex` when there are 2+ clips.

### Task 3. `SoundBank.cs`

```csharp
public class SoundBank : ScriptableObject
{
    public List<SoundDef> sounds = new List<SoundDef>();
    public List<VehicleSoundProfile> profiles;   // add the field in P3 (keep the class compiling in P1 without it)
    public List<Playlist> playlists;             // P6
    Dictionary<string, SoundDef> map;            // built on first Get
    public SoundDef Get(string id);              // null if missing
    public bool Has(string id);
    public const string ResourcePath = "SoundBank"; // Assets/Audio/Resources/SoundBank.asset
}
```

### Task 4. `LoopHandle.cs`

A plain class (not a MonoBehaviour), made only by `SoundManager.StartLoop`:

- read/write: `float Volume` (0..1, multiplied with the def's volume and bus), `float Pitch` (multiplied with the def's pitch), `Vector3 Position`, `Transform Follow` (if set, Position is read from it each frame);
- read: `bool IsVirtual`, `bool IsStopped`, `SoundDef Def`, `UnityEngine.Object Owner`;
- `void Stop(float fadeSeconds = 0.2f)`.

### Task 5. `SoundManager.cs`

`public class SoundManager : MonoBehaviour`, one per scene.

**Bootstrap** (no scene edit): `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void Boot()`: if `Instance == null` and `Resources.Load<SoundBank>(SoundBank.ResourcePath)` is not null and `FindAnyObjectByType<VoxelWorld>()` is not null, add a `SoundManager` on a new GameObject "Sound" (child of nothing, `DontDestroyOnLoad` not needed). Also `public static SoundManager Create(SoundBank bank)` for tests.

**Fields and constants:** `PoolSize = 48`; bus caps Effects 32, Ambience 8, UI 4, Music 2; `const float AudibleThreshold = 0.01f`; `System.Random rng = new System.Random(12345)`; `public static bool IgnoreFocusForTests`.

**Pool:** at `Awake`, create `PoolSize` child GameObjects "Voice NN", each with an `AudioSource` (`playOnAwake = false`, `dopplerLevel = 0`) and an `AudioLowPassFilter` (disabled). Keep a `Voice` record per source: `def`, `owner`, `LoopHandle loop`, `float startTime`, `float baseVolume`, `float basePitch`, `float score`.

**One-shot path** `internal bool PlayOneShot(string id, Vector3? position, float intensity, Object owner, out string reason)`:

1. `def = bank.Get(id)`; missing → reason "missing", log once per id with `Debug.LogWarning`, return false.
2. Cooldown: last play time per `id` and per `(id, owner)`; inside `minInterval` → "cooldown".
3. Same-frame merge: if the same id already started **this frame** (and same owner, or both null) → raise that voice's volume to the louder intensity, reason "merged", return true.
4. 3D distance cull: `position` farther than `def.maxDistance` from the listener → "culled".
5. Volume at the listener: `v = def.volume × jitter × intensityToVolume(intensity) × Effective(bus) × attenuation(distance)` where attenuation is an estimate (1 inside `minDistance`, `minDistance / d` beyond for logarithmic, linear for linear). Below `AudibleThreshold` → "inaudible".
6. Limits: count live voices of this def; at `maxInstances` → steal the oldest of them if `stealOldest`, else "limit". Then the bus cap the same way. Then a free voice; if none, compare `score = (256 - priority) × v` with the lowest-scoring playing **one-shot**; replace it if lower, else "pool".
7. Set up the source: clip `def.Pick(...)`, `volume`, `pitch = def.pitch × jitter × intensityToPitch(intensity)`, `spatialBlend = def.spatial ? 1 : 0`, `minDistance`, `maxDistance`, `rolloffMode`, `spread`, `priority`, low-pass on if `lowPassHz > 0`, position, `loop = false`, `Play()`.
8. Log the result (§Task 5, *Log*), return true.

**Loops** `internal LoopHandle StartLoop(string id, Object owner)`: create the handle, add to `loops`. Each `LateUpdate`:

1. For each handle, compute its listener volume as in step 5 (using `handle.Volume` as the intensity factor directly, no curve).
2. Sort handles of each def by that volume; the top `maxInstances` with volume ≥ `AudibleThreshold` and within `maxDistance` are **real**, the rest **virtual**.
3. A handle that turns real takes a free voice (or steals the lowest-scoring one-shot), starts at `time = random 0..clip.length`, fades in over 0.2 s. A handle that turns virtual fades out over 0.2 s and frees its voice.
4. Real handles: update source volume (`def.volume × handle.Volume × Effective(bus)`, times the fade), pitch, position.
5. Stopped handles fade out over their fade time and are removed.

**Each frame** (`LateUpdate`, after the camera): `SoundVolumes.Tick`, move the listener (Task 6), update one-shot voices' volumes for bus changes, free finished one-shots (`!source.isPlaying`), then loops.

**Focus:** `OnApplicationFocus(bool f)`: `if (!IgnoreFocusForTests) AudioListener.pause = !f;`.

**Log:** a ring buffer of 256 `SoundLogEntry { int frame; float time; string id; Vector3 pos; string result; float volume; }` where result is "played", "merged", "cooldown", "culled", "inaudible", "limit", "pool", "missing". Plus `internal int LiveVoiceCount`, `internal int LiveVoiceCount(string id)`, `internal int RealLoopCount(string id)`, `internal IReadOnlyList<SoundLogEntry> Log`, `internal void ClearLog()`. Tests read these by reflection.

**Debug overlay:** `[SerializeField] bool showVoices;` draws the live voices with `OnGUI` (id, distance, volume) in the top right. Off by default.

### Task 6. `SoundListenerRig.cs`

Static helper used by the manager:

- At start: find `Camera.main`; if it has an `AudioListener`, **disable** it (don't destroy: the scene stays unchanged). Create a child "Listener" of the Sound object with an `AudioListener` and a `ListenerMeter`.
- Each frame: if a `VoxelRTSCamera` exists, `pos = Vector3.Lerp(cam.Focus, camera.transform.position, 0.25f)`, rotation `Quaternion.Euler(0, cam.Yaw, 0)`; else follow the camera transform.
- `public static float ZoomGain`: 1 at `Distance ≤ 40` (the default), falling linearly to 0.4 at the camera's max distance. The manager multiplies **Effects** 3D voices by it (not UI, Music, Ambience).

### Task 7. `ListenerMeter.cs`

`OnAudioFilterRead(float[] data, int channels)`: compute RMS and peak of the block; keep `volatile float LastRms, LastPeak`, and `MaxPeakSinceReset`, `RmsHistory` (last 600 blocks, lock-free ring). `public void ResetStats()`. The audio thread writes, the tests read on the main thread; floats are fine.

### Task 8. `GameSound.cs`

```csharp
public static class GameSound
{
    public static bool Play(string id, Vector3 position, float intensity = 1f, Object owner = null);
    public static bool PlayUI(string id);                                  // 2D, intensity 1
    public static bool PlayFirst(Vector3 position, float intensity, Object owner, params string[] ids); // first id the bank has
    public static string Lookup(params string[] ids);                       // first existing id or null
    public static LoopHandle StartLoop(string id, Object owner);           // null when no manager / no def
    public static bool Available { get; }                                   // manager and bank present
}
```

All methods return false / null and do nothing when `SoundManager.Instance` is null. No exceptions ever escape them (wrap the body in `try/catch` that logs once).

### Task 9. `VoxelRTSCamera` getters

Add `Focus`, `Distance`, `Yaw` (and the distance limits if needed by `ZoomGain`). Read-only, one line each, next to the other public members. No other change.

### Task 10. Editor: `AudioClipImporter.cs`

`AssetPostprocessor.OnPreprocessAudio()` for paths under `Assets/Audio/`, by file-name prefix (SoundSystem.md §11.4):

| Prefix | `loadType` | `compressionFormat`, quality | `forceToMono` | `preloadAudioData` |
|---|---|---|---|---|
| `UI_`, `Sfx_` | DecompressOnLoad | PCM | true | true |
| `Loop_` | DecompressOnLoad | Vorbis 0.7 | true | true |
| `Amb_` | CompressedInMemory | Vorbis 0.6 | false | true |
| `Music_` | Streaming | Vorbis 0.6 | false | false |

Set it on `AudioImporter.defaultSampleSettings`. `loadInBackground = true` for `Amb_` and `Music_`.

### Task 11. Editor: `SoundSpecs.cs` and `SoundBankBuilder.cs`

`SoundSpecs.cs`: `internal static class SoundSpecs { internal static readonly SoundSpec[] All = { ... }; }` with

```csharp
internal sealed class SoundSpec
{
    public string Id, Pattern;              // Pattern: file name with * under Assets/Audio, e.g. "UI_Click_*"
    public SoundBus Bus; public bool Spatial, Loop;
    public float Volume = 1, VolumeJitter, Pitch = 1, PitchJitter, Min = 2, Max = 40, MinInterval, LowPassHz, Spread;
    public int Priority = 128, MaxInstances = 4; public bool Steal = true;
    public AudioRolloffMode Rolloff = AudioRolloffMode.Logarithmic;
    // optional curves: IntensityToVolume (default linear 0..1), IntensityToPitch (default 1)
}
```

Write the entries with object initialisers. P1 has one entry: `Test.Tone`, `Sfx_TestTone*`, Effects, spatial, Max 60.

`SoundBankBuilder.cs`, menu **Tools/Voxel Terrain/Create Sound Bank**:

1. Refuse in Play mode (log a warning).
2. Load or create `Assets/Audio/Resources/SoundBank.asset` (**in place**: `AssetDatabase.LoadAssetAtPath`, create only if missing).
3. For each spec: find clips with `AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio" })`, match the file name against the pattern (`*` = any characters), sort by name. Load or create `Assets/Audio/Bank/SoundDef_<id with '.' replaced by '_'>.asset`, copy every field, `EditorUtility.SetDirty`.
4. Remove from the bank's list any def whose id is no longer in the specs (don't delete the asset; log it).
5. (P3+) profiles, (P6+) playlists: same in-place pattern.
6. Set `ProjectSettings/AudioManager.asset` once: load it with `AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/AudioManager.asset")[0]`, `SerializedObject`, set `m_RealVoiceCount` to 64 and `m_DopplerFactor` to 0 if different, `ApplyModifiedProperties`.
7. `AssetDatabase.SaveAssets()`; log `[SoundBank] N sounds (M created), K with no clips: <ids>`.

### Task 12. Python: `dsp.py`, `ui_sounds.py` (test tone only for now), README

`ui_sounds.py` in P1 writes just `Sfx_TestTone_01.wav`: 0.6 s, 440 Hz + 660 Hz sines, 10 ms attack, exponential decay, levelled to -20 dBFS. README lists the scripts like `Tools/ArtGen/README.md` and the level table of §2.5.

### Task 13. `SoundSelfTest.cs` (P1 checks)

Menu **Tools/Voxel Terrain/Sound Self-Test**, structure copied from `RailSelfTest` (`Check(name, Func<bool>)`, passed/failed counters, final line `[SoundSelfTest] N of M passed`). Edit-mode checks run in a temporary additive scene with a `SoundManager.Create(bank)` and a listener; for checks that need audio playback, `AudioSource.Play` works in edit mode but timing doesn't: check the **log and voice records**, not playback progress.

P1 checks:

1. Bank loads from Resources; every `SoundIds` const (by reflection over the class) exists in the bank and has at least one clip.
2. Every clip under `Assets/Audio` has the import settings of its prefix.
3. `GameSound.Play` with no manager returns false and throws nothing.
4. 200 × `Play(TestTone)` at one position in one frame → 1 "played", 199 "merged".
5. 200 × `Play(TestTone)` at 200 positions round the listener, different owners → live voices of the def ≤ its `maxInstances`, total ≤ bus cap ≤ 48.
6. Cooldown: a def with `minInterval 1` played twice → second "cooldown".
7. Distance cull: at `maxDistance + 1` → "culled".
8. Loops: 10 handles of a def with `maxInstances 3` at different distances → after one manager update, 3 real (the nearest), 7 virtual; move a virtual one nearest → after an update it's real and one other is virtual.
9. `SoundVolumes`: set, read back after `ResetToDefaults` → defaults; set Music 0.3 → `PlayerPrefs` has it (restore the original prefs afterwards, as `BrushSelfTest` does).
10. Duck: `Duck(Music, 0.4, 1)` → `Effective(Music)` ≈ 0.6 × base after 0.2 s of `Tick`.

### Task 14. Play check (harness)

In Play mode on `SampleScene`: the manager boots by itself, the camera's listener is disabled and the rig's is enabled (exactly one enabled `AudioListener`), `GameSound.Play(TestTone, focus)` → "played", `ListenerMeter.MaxPeakSinceReset > 0.01` within 0.5 s.

### Done when (P1)

- Compiles with no new warnings; Sound Self-Test all green; Rail Self-Test and Brush Self-Test unchanged.
- The Play check passes.
- Hand listen for Kubos: none (only the test tone).

---

## 5. P2. UI and placement

### Task 1. Ids and specs

Add the P2 ids (§2.3) to `SoundIds` and specs to `SoundSpecs`:

| Id | Pattern | Bus | 3D | Vol | Pitch jitter | Max dist | Max inst | Interval |
|---|---|---|---|---|---|---|---|---|
| UI.Click | `UI_Click_*` | UI | no | 0.6 | 0.04 | - | 2 | 0.03 |
| UI.ToolOn / UI.ToolOff | `UI_ToolOn_*` / `UI_ToolOff_*` | UI | no | 0.6 | 0.03 | - | 1 | 0.05 |
| UI.WindowOpen / Close | `UI_WindowOpen_*` / `UI_WindowClose_*` | UI | no | 0.5 | 0.02 | - | 1 | 0.05 |
| UI.Arm / UI.Confirm | `UI_Arm_*` / `UI_Confirm_*` | UI | no | 0.6 | 0 | - | 1 | 0.05 |
| UI.Refuse | `UI_Refuse_*` | UI | no | 0.5 | 0 | - | 1 | 0.25 |
| Place.Default, Place.Decoration, Place.Track, Place.Stop, Place.Signal | `Sfx_Place_<Name>_*` | Effects | yes | 0.8 | 0.06 | 50 | 3 | 0.04 |
| Remove.Default, Remove.Decoration, Remove.Track | `Sfx_Remove_<Name>_*` | Effects | yes | 0.7 | 0.06 | 50 | 3 | 0.04 |
| Track.Points | `Sfx_Points_*` | Effects | yes | 0.8 | 0.04 | 40 | 2 | 0.1 |
| Track.SignalArm | `Sfx_SignalArm_*` | Effects | yes | 0.5 | 0.05 | 30 | 3 | 0.1 |
| Train.Couple / Uncouple | `Sfx_Couple_*` / `Sfx_Uncouple_*` | Effects | yes | 0.9 | 0.04 | 50 | 2 | 0.1 |
| Brush.Raise / Lower / Water | `Sfx_BrushRaise_*` ... | Effects | yes | 0.6 | 0.08 | 60 | 2 | 0.08 |
| Brush.Loop | `Loop_Brush` | Effects | yes, loop | 0.4 | - | 60 | 1 | - |

### Task 2. Python: `ui_sounds.py` (full) and `placement_sounds.py`

Recipes (realistic, short, dry; 2-4 variations each unless noted):

- `UI_Click`: 25 ms; a 2.8-3.4 kHz damped sine (t60 15 ms) + 3 ms of high-passed noise at -12 dB. Like a small steel toggle.
- `UI_ToolOn` / `UI_ToolOff`: two clicks 40 ms apart; On rises (2.6 → 3.2 kHz), Off falls.
- `UI_WindowOpen` / `Close`: 120 ms band-passed noise swish (800-4000 Hz) with a soft click at the end (open) or start (close).
- `UI_Arm`: one muted click with a 900 Hz body; `UI_Confirm`: heavier clunk (180 Hz damped sine t60 60 ms + click).
- `UI_Refuse`: two quick low thuds (140 Hz, 60 ms apart), no beep.
- `Sfx_Place_Decoration`: soft earth thump (80-120 Hz, t60 80 ms) + 60 ms of low-passed noise (rustle).
- `Sfx_Place_Track`: gravel crunch (granular: 30 short noise grains over 150 ms, band 500-5000 Hz) + metallic tick (modes at 1.9, 3.1, 4.7 kHz, t60 120 ms).
- `Sfx_Place_Stop`, `Sfx_Place_Signal`, `Sfx_Place_Default`: wooden knock (modes 420, 1130, 2250 Hz, t60 40-80 ms) + thump.
- `Sfx_Remove_*`: the place sound reversed in envelope (short rise) at 0.8 × pitch, plus a little extra rustle.
- `Sfx_Points`: lever: a ratchet (5 clicks over 120 ms) then a heavy clank (modes 260, 710, 1540 Hz, t60 200 ms).
- `Sfx_SignalArm`: creak (FM noise 300-900 Hz, 250 ms) ending in a light clank.
- `Sfx_Couple`: heavy steel clank (modes 180, 470, 1210, 2380 Hz, t60 300 ms) + thump; `Sfx_Uncouple`: lighter clank + short air hiss (high-passed noise 2 kHz, 300 ms).
- `Sfx_BrushRaise` / `Lower`: dirt shift (low-passed noise 1.2 kHz, 200 ms, grains); `Sfx_BrushWater`: splash (noise burst 300-6000 Hz with bubbly 20-40 Hz AM, 300 ms). `Loop_Brush`: 4 s soft dirt rumble, seamless.

Copy into `Assets/Audio/UI/` and `Assets/Audio/Placement/`, run *Create Sound Bank*.

### Task 3. `UIAudio.cs`

A `MonoBehaviour` the `SoundManager` adds to itself at start. In `Start`: find the `RTSToolbar` (`FindAnyObjectByType`), subscribe `IconClicked += (index, icon) => GameSound.PlayUI(toolbar.IsToggled(icon.id) ? SoundIds.UIToolOn : SoundIds.UIToolOff)`. Because `Bevelled` also plays `UI.Click`, the click and the tool sound happen in the same frame: let `UIAudio` call `SoundManager.SuppressThisFrame(SoundIds.UIClick)` (add this tiny method: ignores that id for the rest of the frame) before playing the tool sound. Check the `IsToggled` value is already the new state when the event fires; if not, invert. Unsubscribe in `OnDestroy`.

### Task 4. Hooks in existing UI code

Exactly the `RTSUISkin`, `RTSWindow`, `RTSConfirmButton` and `TrainWindow` edits of §2.2. In `RTSWindow.Open()`, play only when the window was not open before (check `IsOpen` before `SetActive`). `ShowMessage` in `TrainWindow` is used for refusals: play `UIRefuse` inside `ShowMessage` itself (one place) unless it is also used for non-refusal messages; check its callers first.

### Task 5. `PlacementAudio.cs`

Added by `SoundManager` to itself. In `Start` (and again whenever `RTSTools` registers a new tool, or simply every 2 s until found): find all `VoxelObjectPlacer` and `TrackTool` instances and subscribe:

- `VoxelObjectPlacer.Placed (go, terrain, column, slot)` → `PlayPlace(go)`; `Removed (terrain, column, slot)` → `GameSound.PlayFirst(terrain.ColumnToWorld(column), 1, null, RemovePrefix + placer category, RemoveDefault)` (find the column-to-world helper in `VoxelTerrain`; use the slot pose if one exists).
- `TrackTool.Placed (go, block, column)` → `PlayPlace(go)`; `Removed` → `Remove.Track` then `Remove.Default`.

`PlayPlace(GameObject go)`: `name = go.name` without `"(Clone)"`; category from `go.GetComponent<VoxelPlaceable>()?.Category`; `GameSound.PlayFirst(go.transform.position, 1, go, "Place." + name, "Place." + category, SoundIds.PlaceDefault)`. That's the convention lookup (SoundSystem.md §3.4). Note `VoxelPlaceableCategory` names: `Decoration`, `Track`, `Building`, `Other`, `Stop`, `Signal`.

### Task 6. Points, signals, brush

- `TryFlipPoints` and `SetAspect` one-liners (§2.2). `SetAspect` is also called by the network every time a train reserves a block; the early return already skips unchanged aspects; the def's interval and max distance keep it quiet.
- Brush (`VoxelTerrainBrush`): when a stroke starts, play `Brush.Raise`, `Brush.Lower` or `Brush.Water` at the brush centre depending on the mode (read the brush's current mode field; ask in §10 if it isn't obvious). While `StrokeActive`, keep one `LoopHandle` of `Brush.Loop` following the brush centre at volume 1; stop it (fade 0.15 s) when the stroke ends or is cancelled. Do this from a small `BrushAudio` MonoBehaviour that `PlacementAudio` adds next to each `VoxelTerrainBrush`, polling `StrokeActive` and a public centre/mode property (add read-only getters to the brush if missing; list them in §10).

### Task 7. Self-test (P2 checks)

1. For every prefab on every `VoxelObjectPlacer` in `World.prefab` / the scene, every `TrackTool` piece and the `RollingStockCatalog`, `PlacementAudio.ResolvePlace(prefab)` returns an id the bank has (convention or default). Make `ResolvePlace` an `internal static string` so the test can call it.
2. Play harness: activate the Objects tool, simulate a click that places a Tree (reuse the input simulation pattern from the Rail self-tests / testing notes) → the log has `Place.Decoration` "played" near the tree.
3. Play harness: invoke a toolbar icon's `onClick` → log has `UI.ToolOn` and no `UI.Click` in that frame.
4. Flip a switch with `TryFlipPoints` on a sample switch → `Track.Points` logged.

### Done when (P2)

Self-tests green; existing tests unchanged; **hand-listen list** posted for Kubos: click toolbar buttons (tool on/off), open and close the Trains window, delete a train with "Sure?", place and remove a tree, a rock, track, a stop, a signal; flip points; raise/lower terrain and add water; add and remove a car in the train window; try adding a car where it's refused.

---

## 6. P3. Train sounds

### Task 1. `VehicleSoundProfile.cs`

```csharp
public enum EngineSoundModel { None, Diesel, Electric }
public class VehicleSoundProfile : ScriptableObject
{
    public EngineSoundModel model;
    public string idle, mid, heavy;              // Diesel: three loops. Electric: fan, whine, motor in the same slots.
    public string startUp, shutDown;
    public string horn;                          // kept, not played (decision: no horn for now)
    public string bell;                          // empty = no bell
    public string rumble = "Train.Rumble", clack = "Train.Clack", squeal = "Train.Squeal";
    public string brakeSqueal = "Train.BrakeSqueal", airRelease = "Train.AirRelease", brakeRelease = "Train.BrakeRelease";
    public string stopSound;                     // doors for coaches
    public int notches = 8;                      // Diesel
    public float rpmRise = 0.8f, rpmFall = 0.4f; // seconds per notch change
    public float pitchLow = 0.85f, pitchHigh = 1.25f;
}
```

Profiles written by `SoundBankBuilder` from a `ProfileSpecs` array in `SoundSpecs.cs`, saved as `Assets/Audio/Bank/Profile_<Name>.asset`, added to `bank.profiles`:

| Profile | model | idle / mid / heavy | start / stop | horn | bell | stopSound |
|---|---|---|---|---|---|---|
| `Diesel` | Diesel | Train.Diesel.Idle/Mid/Heavy | Train.Diesel.Start/Stop | Train.Horn.Diesel | - | - |
| `DieselUS` | Diesel | same | same | Train.Horn.Diesel | Train.Bell | - |
| `Electric` | Electric | Train.Electric.Fan/Whine/Motor | Train.Electric.Start/Stop | Train.Horn.Electric | - | - |
| `Wagon` | None | - | - | - | - | - |
| `Coach` | None | - | - | - | - | Train.Doors |

### Task 2. Default profile lookup

`static VehicleSoundProfile SoundProfiles.For(RollingStock v, SoundBank bank)`:

1. `v.soundProfile` if set;
2. engines: prefab name `Engine_Diesel_BNSF` or `Engine_Diesel_RS1` → `DieselUS` (a small name list in code, so the US-style choice is data-light; better: set `soundProfile` on those two prefabs from `VoxelSampleEngines.Specs` (add an optional profile name to the spec, assigned in `Save`), and keep the name list only as a fallback);
3. engines: `traction == Electric` → `Electric`, else `Diesel`;
4. wagons: `cargoType == "Passengers"` → `Coach`, else `Wagon`.

Add the `soundProfile` field to `RollingStock` (§2.2). Don't re-run the vehicle menus unless step 2's spec field is added; if it is, run *Create Sample Engines* and check the prefabs only changed in that field (git diff of the `.prefab` files).

### Task 3. Specs and stand-in sounds (`train_sounds.py`)

| Id | File(s) | Bus/3D | Vol | Min/Max | Max inst | Notes |
|---|---|---|---|---|---|---|
| Train.Diesel.Idle / Mid / Heavy | `Loop_Diesel_Idle/Mid/Heavy` | Effects, 3D loop | 0.9 | 4 / 70 | 6 | stand-in: 8 s seamless loops |
| Train.Diesel.Start / Stop | `Sfx_Diesel_Start_*` / `Sfx_Diesel_Stop_*` | Effects, 3D | 1 | 4 / 70 | 3 | |
| Train.Electric.Fan / Whine / Motor | `Loop_Electric_*` | Effects, 3D loop | 0.7 | 4 / 60 | 6 | |
| Train.Electric.Start / Stop | `Sfx_Electric_Start_*` / `_Stop_*` | Effects, 3D | 0.8 | 4 / 60 | 3 | |
| Train.Rumble | `Loop_Rumble` | Effects, 3D loop, spread 120 | 0.8 | 5 / 60 | 8 | |
| Train.Clack | `Sfx_Clack_*` (6 variations) | Effects, 3D | 0.7 | 3 / 35 | 12 | interval 0.02, pitch jitter 0.06 |
| Train.Squeal | `Loop_Squeal` | Effects, 3D loop | 0.5 | 4 / 45 | 4 | |
| Train.BrakeSqueal | `Loop_BrakeSqueal` | Effects, 3D loop | 0.6 | 4 / 50 | 4 | |
| Train.AirRelease / BrakeRelease | `Sfx_AirRelease_*` / `Sfx_BrakeRelease_*` | Effects, 3D | 0.7 | 3 / 40 | 4 | |
| Train.Bell | `Loop_Bell` | Effects, 3D loop | 0.6 | 4 / 60 | 3 | |
| Train.Doors | `Sfx_Doors_*` | Effects, 3D | 0.6 | 3 / 30 | 4 | |
| Train.Horn.Diesel / Electric | `Sfx_Horn_Diesel_*` / `Sfx_Horn_Electric_*` | Effects, 3D | 1 | 6 / 90 | 3 | made, not played |

Stand-in recipes (aim realistic; they are replaced by CC0 recordings where §1 says so):

- Diesel loops: a firing pulse train at f = rpm/60 × cylinders/2 (idle ≈ 25 Hz, mid ≈ 45 Hz, heavy ≈ 70 Hz) shaped by short decaying noise bursts per pulse, low-passed at 600 / 900 / 1400 Hz, + a turbo whine sine (idle none, mid 2.2 kHz -30 dB, heavy 3.1 kHz -24 dB), + a little random jitter per pulse; 8 s, `loop_crossfade`.
- Diesel start: 1.5 s starter whirr (rising 15→25 Hz pulses), then idle fading in; stop: idle pulses slowing to 0 over 2 s.
- Electric: fan = band-passed noise 200-900 Hz with slow AM; whine = 2 harmonics at 600 Hz (pitched up at runtime); motor = 120 Hz hum + harmonics. Start: contactor clunk + fan spin-up; stop: clunk + spin-down.
- Rumble: brown-ish noise low-passed 400 Hz with 2-6 Hz random AM, 10 s seamless.
- Clack: two thumps ~35 ms apart (wheel on joint, both axles of a truck): each a 90-140 Hz damped sine (t60 60 ms) + a 2-4 kHz click.
- Squeal / brake squeal: narrow band-passed noise around 3.5 kHz (squeal) and 2.2 kHz (brakes) with slow FM ±5 %, 6 s seamless.
- Air release: high-passed noise 1.5 kHz, 0.8 s, fast attack, slow decay; brake release: shorter (0.4 s), softer.
- Bell: struck bell modes (f, 2.0f, 2.76f, 5.4f at f = 650 Hz, t60 0.9 s) repeated every 0.75 s, 3 s seamless loop.
- Doors: a pneumatic hiss + rubber thud, 0.8 s.
- Horns: diesel 5-chime-like chord (311, 370, 415, 494, 554 Hz) band-limited saws, 30 ms attack, 1.2 s; electric two-tone (660, 880 Hz).

### Task 4. `EngineSoundDriver.cs` (reusable; SoundSystem.md §5.6)

```csharp
public interface IVehicleSoundSource { float Speed01 { get; } float Load01 { get; } bool Running { get; } Vector3 Position { get; } }

public sealed class EngineSoundDriver
{
    public EngineSoundDriver(VehicleSoundProfile profile, Object owner, Transform follow);
    public void Update(float speed01, float load01, bool running, float dt);
    public void Stop();                       // stops all its loops
    // exposed for tests:
    public float Rpm01 { get; }               // 0..1
    public int Notch { get; }                 // Diesel only, 0..notches
    public float Volume(int layer); public float Pitch(int layer); // layer 0 idle/fan, 1 mid/whine, 2 heavy/motor
}
```

Behaviour:

- `running` false → all layer volumes go to 0 over 0.5 s; when `running` changes to true play `startUp` once, to false play `shutDown` once.
- **Diesel:** `targetNotch = round(max(load01, speed01 × 0.6) × notches)`; `Notch` moves one step towards it every `rpmRise` (up) / `rpmFall` (down) seconds; `Rpm01` follows `Notch / notches` with a 0.3 s smoothing. Layer weights from `Rpm01` with equal-power crossfades: idle full at 0, mid peak at 0.5, heavy full at 1. Pitch of each layer = `Lerp(pitchLow, pitchHigh, local position of Rpm01 inside that layer's range)`.
- **Electric:** fan layer constant 0.6 while running; whine volume `0.2 + 0.8 × speed01`, pitch `0.6 + 1.2 × speed01`; motor volume `load01`, pitch `0.8 + 0.4 × speed01`.
- Loops are started lazily by `GameSound.StartLoop` and kept while the driver lives; `Follow` = the engine transform.

### Task 5. `TrainAudio.cs`

A `MonoBehaviour`. Attaching: `SoundManager` checks `TrainController.All` once a second and adds a `TrainAudio` to any train without one (no prefab change needed). It implements `IVehicleSoundSource` for its train.

Per frame (`LateUpdate`):

1. `speed = train.Speed`, `speed01 = speed / train.MaxSpeed`; `accel` smoothed over 0.3 s from `(speed - lastSpeed) / dt`.
2. `load01`: if `!train.EngineRunning` → 0; else if `accel > 0.05` → `Clamp01(0.5 + accel / train.Acceleration × 0.5)`; else if `|accel| ≤ 0.05` and `speed01 > 0.05` → 0.4; else 0. Keep this in one method `ComputeLoad` (later mass/power will change it).
3. `engine.Update(speed01, load01, train.EngineRunning && !train.IsCrashed && state != NoPower, dt)`. For `Crashing`/`Crashed`, stop the engine driver (the crash makes its own sounds).
4. **Rumble:** a loop following the middle vehicle; `Volume = speed01 < 0.03 ? 0 : 0.2 + 0.8 × speed01`, `Pitch = 0.8 + 0.4 × speed01`.
5. **Joint clacks:** only if this train is among the 3 nearest trains to the listener that are moving (the manager keeps that ranking, updated every 0.25 s). For each vehicle, its two bogie points are `vehicle.transform.position ± vehicle.transform.forward × vehicle.bogieSpacing / 2`. Keep the last tile index `(floor(x), floor(z))` of each bogie point; when it changes, play `Train.Clack` at the point with `intensity = 0.3 + 0.7 × speed01` (the def's cooldown and cap thin them out). Above 80 % speed lower the clack intensity by half (they blur into the rumble).
6. **Curve squeal:** heading change of each vehicle: `yawRate = DeltaAngle(lastYaw, yaw) / dt`; `radius = speed / |yawRate in rad/s|`. If `radius < 3.5` and `speed01 > 0.3` → that train's squeal loop volume goes to `Clamp01((speed01 - 0.3) / 0.5)`, at the vehicle with the smallest radius; else fades out over 0.4 s.
7. **Brakes:** `braking = accel < -0.5 × train.Braking × 0.8`. Brake squeal loop on the engine: volume `braking && speed01 < 0.35 && speed > 0.05 ? (1 - speed01 / 0.35) : 0` (peaks just before stopping), fade 0.2 s.
8. **Stopping:** when speed goes from > 0.05 to < 0.01 and `State` is `Dwelling`, `WaitingAtSignal` or `WaitingAtEnd` → `Train.AirRelease` at the engine. When speed goes from < 0.01 to > 0.05 → `Train.BrakeRelease`.
9. **Bell** (profile with `bell`): ring (loop volume 1) while `speed01 < 0.3` and the train is approaching a stop (it's `Driving` and its state becomes `Dwelling` within the next seconds: simplest robust rule: ring from the moment speed drops below 30 % while braking until it stops), and for 3 s after it leaves a stop (`Dwelling` → `Driving`). Otherwise volume 0.
10. **Doors** (vehicles with a `Coach` profile): on `State` changing to `Dwelling`, play `Train.Doors` at each coach (cooldown keeps it to once); on `Dwelling` → `Driving`, again.
11. **Horn: never played** (decision). Don't add a button.
12. On disable/destroy: stop every loop it owns.

### Task 6. Self-tests (P3)

Edit mode (no scene needed): an `EngineSoundDriver` with the `Diesel` profile fed `load01` 1 for 10 s of fake `dt` steps → `Notch` reaches 8 in about `8 × rpmRise` s, monotonic, layer 2 dominant at the end; then load 0 → `Notch` falls back; Electric whine pitch rises monotonically with `speed01`.

Play harness on the sample world (use a known oval from the Rail self-test's setup or the scene's sample track):

1. Start a train's engine; within 2 s `Diesel.Start` was logged and the idle loop is real.
2. Run it up to speed: the rumble volume and the engine's `Rpm01` both rise; the log has `Train.Clack` entries, and over a measured distance of N tiles the clack count is close to `N × 2 × vehicles` minus the ones thinned by limits (assert ≥ 30 % and ≤ 100 %).
3. Let it stop at a stop: `Train.AirRelease` logged once; brake squeal volume was > 0 only while speed01 < 0.35.
4. A US engine at a stop: `Train.Bell` loop real while arriving; a non-US one never starts the bell.
5. Place 20 trains (or move existing ones) → `RealLoopCount("Train.Diesel.Idle") ≤ 6` and `ListenerMeter.MaxPeakSinceReset < 0.99`.
6. No `Train.Horn.*` is ever logged.

### Task 7. CC0 recordings (Kubos downloads; can be done any time after P3)

`process_sources.py` (§2.5): `python Tools/AudioGen/process_sources.py Tools/AudioGen/sources <outdir>`. For each `sources/<group>/<TargetName>.<ext>` it writes `<outdir>/<TargetName>.wav`: decode (ffmpeg if present), trim leading/trailing silence below -50 dBFS, mono for effects, 44.1 kHz, level to the §2.5 target for its prefix, peak-limit, `loop_crossfade(0.3 s)` for `Loop_*` names, 5 ms fades for one-shots. It also writes `preview_all.wav`. It refuses a file with no line in `sources/CREDITS.md` (name, URL, author, licence).

Shopping list to post for Kubos (Freesound.org, filter *Licence: Creative Commons 0*; rename the download to the target name):

| Target name | Search terms | What to pick |
|---|---|---|
| `Loop_Diesel_Idle.wav`, `Loop_Diesel_Mid.wav`, `Loop_Diesel_Heavy.wav` | "diesel locomotive idle", "locomotive engine notch", "diesel engine rev" | steady passages of 5+ s each, no horn, little wind |
| `Sfx_Diesel_Start_01.wav`, `Sfx_Diesel_Stop_01.wav` | "diesel engine start", "engine shut down" | large engines, not cars |
| `Sfx_Horn_Diesel_01.wav` | "train horn" | multi-chime, dry, clear start (kept for later) |
| `Loop_Bell.wav` | "locomotive bell" | steady ringing, 3+ s |
| `Sfx_Crash_Impact_01..03.wav`, `Sfx_Crash_Crush_01..04.wav`, `Sfx_Crash_MetalHit_01..04.wav` | "metal crash", "car crash metal", "metal impact heavy" | big, dry impacts without glass-only or cartoon sounds |
| `Amb_Bird_01..06.wav` | "bird song single", "blackbird", "songbird call" | single calls/phrases 1-4 s, little background |

Ambience beds (wind, water, meadow, forest) stay generated unless Kubos wants recordings. Music is §9.

### Done when (P3)

Tests green; hand-listen list: a diesel and the E60 starting, accelerating, cruising, stopping at a stop and leaving, on straight track and the tight curve, close up and from RTS distance; a US engine's bell at a stop; a coach's doors; 5+ trains running at once (no clutter, no clipping).

---

## 7. P4. Crash sounds

### Task 1. Specs and stand-ins (`crash_sounds.py`)

| Id | Files | Vol | Min/Max | Max inst | Interval | Priority |
|---|---|---|---|---|---|---|
| Crash.Impact | `Sfx_Crash_Impact_*` (3) | 1 | 8 / 120 | 2 | 0.3 | 0 |
| Crash.Crush | `Sfx_Crash_Crush_*` (4) | 0.9 | 6 / 100 | 4 | 0.05 | 20 |
| Crash.Derail | `Sfx_Crash_Derail_*` (3) | 0.9 | 6 / 100 | 3 | 0.1 | 30 |
| Crash.Kink | `Sfx_Crash_Kink_*` (3) | 0.6 | 4 / 60 | 2 | 0.2 | 60 |
| Crash.CouplerSnap | `Sfx_Crash_Snap_*` (3) | 0.8 | 4 / 70 | 2 | 0.1 | 40 |
| Crash.Settle | `Sfx_Crash_Settle_*` (2) | 0.6 | 4 / 60 | 1 | 2 | 80 |
| Crash.GroundThud | `Sfx_Crash_Thud_*` (4) | 0.8 | 5 / 80 | 6 | 0.05 | 50 |
| Crash.MetalHit | `Sfx_Crash_MetalHit_*` (4) | 0.8 | 5 / 80 | 4 | 0.05 | 50 |
| Crash.Debris | `Sfx_Crash_Debris_*` (3) | 0.6 | 4 / 60 | 2 | 0.2 | 90 |
| Crash.Scrape | `Loop_Crash_Scrape` | 0.7 | 5 / 70 | 3 | - | 40 |

All use `intensityToVolume` = ease-in from (0, 0.25) to (1, 1) and `intensityToPitch` from (0, 1.08) to (1, 0.92) (bigger hits sound lower).

Stand-in recipes: impact = sub thump (45 Hz, t60 0.4 s) + broadband noise crunch (0.25 s) + metal modes (inharmonic set, e.g. 97, 233, 389, 611, 1003, 1702 Hz, t60 0.6-1.5 s) + a few glass-like high pings (4-7 kHz, short); crush = grinding granular noise 0.4-0.8 s with metal modes; derail = squeal sweep down (3.5 → 1.5 kHz) + gravel scrape; kink = slow creak; snap = sharp crack + ring; settle = low creaks and a hiss; thud = 60-90 Hz thump + dirt; debris = 40-80 small grains (wood/metal ticks) over 0.6 s; scrape = 6 s seamless band-passed grinding noise.

### Task 2. `CrashAudio.cs` (static class + small per-crash state)

```csharp
public static class CrashAudio
{
    public static void OnRunEvent(object playback, RunEvent e, RollingStock vehicle); // vehicle may be null (Rest)
    public static void OnGroundHit(RollingStock vehicle, Vector3 point, float speed);
    public static void OnVehicleHit(RollingStock vehicle, Vector3 point, float speed);
    public static void OnDebris(Vector3 point, int pieces);   // optional, from TrainController.GroundHit or CrashDebris
}
```

- `vehicle` is the `RollingStock` of `e.Body`, looked up in `CrashPlayback.Fire` (§2.2). Position = `vehicle.transform.position`; when null (e.g. `Rest`) use the position of the last event of that playback.
- Keep a `Dictionary<object, CrashState>` keyed by the playback object: `bool impactPlayed`, `int crushCount`, `float lastEventTime`. Remove entries 10 s after their last event.
- Mapping (SoundSystem.md §6):
  - `Crush`: first one of this playback → `Crash.Impact` with `intensity = Clamp01(e.Speed / 15)` and `SoundVolumes.Duck(Music, 0.4, 1.5)` + `Duck(Ambience, 0.4, 1.5)`; later ones → `Crash.Crush` with `intensity = Clamp01(e.Speed / 15) × Clamp01(e.Value / 6)`.
  - `Derail` → `Crash.Derail`, `intensity = Clamp01(e.Speed / 12)`; and start a `Crash.Scrape` loop following that vehicle, owned by it, whose volume each frame = its rigidbody speed / 8 (if it has one; else fade out over 3 s); stop it when the speed stays below 0.3 for 0.5 s.
  - `Kink` → `Crash.Kink`; `Break` → `Crash.CouplerSnap`; `Rest` → `Crash.Settle` after 1.5 s (use a coroutine on the manager or a timed queue).
- `OnGroundHit`: `Crash.GroundThud` with `intensity = Clamp01(speed / 8)`, owner = vehicle (per-owner cooldown 0.25 s: give the def `minInterval 0.05` and also keep a per-vehicle time here). Also `Crash.Debris` with intensity 0.5 (its own interval thins it).
- `OnVehicleHit`: `Crash.MetalHit`, same scaling.
- The scrape loops' per-frame update runs from a tiny `CrashAudioRunner` MonoBehaviour the manager adds.

### Task 3. Hooks

The two hooks of §2.2: the first lines of `CrashPlayback.Fire`, and in `WreckContact.OnCollisionEnter` after the existing `GroundHit` call (`OnGroundHit`) plus, in the same method, a vehicle-to-vehicle case (`collision.collider.GetComponentInParent<RollingStock>()` not null and not this vehicle, `relativeVelocity.magnitude > 1.5`) → `OnVehicleHit`. Don't change any existing condition.

### Task 4. Self-tests (P4)

1. Edit mode: feed `CrashAudio.OnRunEvent` a recorded `RunResult` from `CrashRunSamples` (the menu *Log Crash Timeline* shows how they are built) with fake vehicles in a temp scene → exactly one `Crash.Impact` "played", then `Crash.Crush`/`Derail`/... in event order, live voices within each def's limit.
2. Play harness: run the head-on from the Accidents menu (or the Crash Lab's sample) near the camera focus, reset the meter first → `Crash.Impact` logged, `ListenerMeter.MaxPeakSinceReset < 0.99` (no clipping), Music bus `Effective` dropped to ≈ 0.6 × base during the 1.5 s after impact, and no `Crash.*` is logged more than 12 s after the impact.
3. The existing crash self-tests (Rail Self-Test's crash parts, Crash Lab runs) give the same results as before (sound must not change physics).

### Done when (P4)

Tests green; hand listen: a head-on and a rear-end at full speed from the Accidents menu, close up and from RTS distance; a derail off a missing track piece.

---

## 8. P5. Ambience

### Task 1. Specs and stand-ins (`ambience.py`)

| Id | File(s) | Type | Vol | Notes |
|---|---|---|---|---|
| Amb.Wind | `Amb_Wind` | 2D loop, Ambience | 0.6 | 40 s seamless; low-passed noise 50-800 Hz with slow (0.05-0.2 Hz) random swells |
| Amb.WindHigh | `Amb_WindHigh` | 2D loop | 0.6 | 40 s; brighter (200-3000 Hz), whistly resonances, gusts |
| Amb.Meadow | `Amb_Meadow` | 2D loop | 0.5 | 30 s; soft air + distant insect buzz (amplitude-modulated 4-6 kHz noise bands) |
| Amb.Forest | `Amb_Forest` | 2D loop | 0.5 | 30 s; leaf rustle (granular high noise with slow swells) |
| Amb.Water | `Amb_Water` | 3D loop, spread 180, Min 6 Max 50 | 0.6 | 20 s; lapping: 0.3-0.8 s noise swells band 200-2500 Hz with small splashes |
| Amb.Bird | `Amb_Bird_*` (6) | 3D one-shot, Min 4 Max 40, max inst 2, interval 1.5 | 0.5 | FM chirp phrases (2-6 kHz) stand-ins until CC0 birds arrive |
| Amb.Splash | `Amb_Splash_*` (3) | 3D one-shot, Max 40, interval 6 | 0.4 | small fish splash |
| Amb.Gust | `Amb_Gust_*` (3) | 2D one-shot, interval 8 | 0.5 | 3-5 s gust swell |

### Task 2. `AmbienceController.cs`

Added by the manager. Fields: `const int Area = 48, Step = 3` (16 × 16 = 256 samples), `float sampleInterval = 0.5f`, `float smoothing = 2f`, `float TimeOfDay01 = 0.5f`, `float Rain01 = 0f` (constant for now), seeded `System.Random`.

Sampling (spread over frames: 64 samples per frame, so a full sweep takes 4 frames, then wait until 0.5 s has passed):

- Centre = camera `Focus`, column = `floor(x), floor(z)`; for each sample column use `VoxelWorld.BlockAtColumn(column, out lx, out lz)`; skip `null` (outside the world).
- `water` = the block's `HasWater(lx, lz)`; collect water positions (`WaterSurfaceWorldY`) for the centroid and for splash spots.
- `forest`: the block's decorations near that column. Find how decorations are stored per block (VoxelTerrain.md §8, *Merged decoration mesh*, and `VoxelTerrain.Slots.cs`); if there is no cheap per-column query, count decorations per block **once** when a block is rebuilt (`VoxelTerrain.Rebuilt` static event) into a cached `Dictionary<VoxelTerrain, List<Vector3> treePositions>` and use the trees within the sample area. Trees = placeables named `Tree` or `Pine` (keep the names in one array).
- `height` = surface height; `snowLine` from `VoxelWorld`'s settings (find the field that decides snow, VoxelTerrain.md §4 *Snow and rock*).
- `open` = not water, not near a tree, slope small.
- Shares: `waterShare`, `forestShare`, `openShare`, `heightShare = Clamp01((meanHeight - snowLine × 0.6) / (snowLine × 0.4))`; each smoothed toward its new value with `smoothing` seconds.

Layers (loops started once, volumes set every frame):

- `zoom01 = InverseLerp(40, maxDistance, camera.Distance)`.
- Wind: `0.35 + 0.4 × heightShare + 0.3 × zoom01` (clamp 1). WindHigh: `max(heightShare, zoom01) × 0.8`.
- Meadow: `openShare × (1 - zoom01)`. Forest: `forestShare × (1 - zoom01)`.
- Water: volume `min(1, waterShare × 2) × (1 - 0.5 × zoom01)`, position = water centroid (at surface height), 3D.
- Spots, only when `zoom01 < 0.6`: every frame with probability `dt × 0.6 × forestShare` play `Amb.Bird` at a random cached tree position in the area (+1.5 up); with probability `dt × 0.05 × waterShare`, `Amb.Splash` at a random water sample; with probability `dt × 0.08 × heightShare`, `Amb.Gust`.
- Measure the sampling cost with `System.Diagnostics.Stopwatch` and expose `LastSampleMs` (worst of the 4 frames).

### Task 3. Self-tests (P5)

Play harness on `SampleScene` (search sites once, reuse them: the testing notes say full searches take 10-40 s):

1. Camera focus over a lake (find a column with water and lots of water round it) → after 3 s `waterShare > 0.5`, Water layer volume is the highest ambience volume.
2. Over a forest (many trees) → within 20 s at least one `Amb.Bird` played, positioned within 2 tiles of a tree.
3. Max zoom → WindHigh volume ≥ 0.7, Meadow and Forest volumes < 0.1, no new `Amb.Bird` for 10 s.
4. `LastSampleMs < 0.3`.

### Done when (P5)

Tests green; hand listen: pan from a lake to a forest to the snowy mountains and back, zoom in and out, with a train running.

---

## 9. P6. Music player

### Task 1. Music files (Kubos)

Kubos downloads the two Pixabay tracks he picked (and any more in the same style) and puts them in `Tools/AudioGen/sources/music/` named `Music_<ShortName>.mp3`, with a line each in `sources/CREDITS.md`. `process_sources.py` (with ffmpeg) levels them to -16 LUFS integrated, -1.5 dBTP, 2 s fade-out, and writes `Music_<ShortName>.ogg` (or `.wav` if writing OGG isn't possible; Unity compresses it anyway). Without ffmpeg: copy the MP3s straight into `Assets/Audio/Music/` and set each track's gain in the playlist (Task 2) by ear.

**Licence:** Pixabay Content License, not CC0 (SoundSystem.md §11.3). Before committing, check whether the repository is public (`gh repo view --json visibility`). If it is public, add `Assets/Audio/Music/*.mp3`, `*.ogg`, `*.wav` and `Tools/AudioGen/sources/music/` to `.gitignore` and tell Kubos.

### Task 2. `Playlist.cs`

```csharp
public class Playlist : ScriptableObject
{
    [System.Serializable] public struct Track { public AudioClip clip; public string title; public float gainDb; }
    public string id;                     // "Playlist.Main"
    public List<Track> tracks;
    public bool shuffle = true;
    public Vector2 gapSeconds = new Vector2(30, 90);
    public float crossfadeSeconds = 3f;
}
```

Written by `SoundBankBuilder` from a `PlaylistSpecs` entry: `Playlist.Main`, pattern `Music_*`, shuffle, gap 30-90, crossfade 3; title = file name without `Music_`, split on capitals. Keep existing `gainDb` values when rebuilding (match by clip).

### Task 3. `MusicPlayer.cs`

Added by the manager. Uses **two dedicated `AudioSource`s** of its own (not the pool), 2D, `bus = Music`, `loop = false`.

- `Start`: load `Playlist.Main` from the bank; if it has no tracks, do nothing. Wait 5 s, then play.
- Order: shuffle = a shuffled list of indexes, refilled when empty, never starting the new round with the last played index; else sequential.
- Track volume = `Effective(Music) × 10^(gainDb/20)`, updated every frame (so bus changes and ducks apply).
- Near the end of a track (`time ≥ length - crossfadeSeconds` when the gap is 0) crossfade into the next with equal-power curves (`cos`/`sin` of `t × π/2`); with a gap > 0 just let it end, wait the random gap, then fade the next in over 1 s.
- API: `Play()`, `Pause()`, `Next()` (crossfade now), `Previous()`, `SetEnabled(bool)` (fades out/in and saves `Sound.Music.Enabled`), `bool Shuffle`, `string CurrentTitle`, `bool IsPlaying`.
- Remembers `Sound.Music.LastIndex` and position in `PlayerPrefs` every 5 s and on `OnApplicationQuit`; on start, resumes that track from that position (fade in 2 s) if it still exists.
- Focus loss pauses it like everything else (`AudioListener.pause`).

### Task 4. Self-tests (P6)

Edit mode (pure functions, make them `internal static`): the shuffle order covers all N tracks before any repeat, over 10 rounds never starts a round with the previous round's last; the equal-power curve's `a² + b²` stays within 1 ± 0.02 across the fade; the gap picked is always within the range.

Play harness (tracks short for the test: make a test playlist in memory with three 4 s generated tones): two tracks crossfade (both sources playing during the fade, volumes follow the curve); `SetEnabled(false)` silences the Music bus within 1.5 s; the last index is saved.

### Done when (P6)

Tests green; hand listen: a 10-minute session with music, trains, a crash and ambience together; Kubos judges the balance. Adjust bus defaults (§2.3 of SoundSystem.md) from his feedback.

---

## 10. Deviations and notes (fill in while implementing)

| Date | Phase | What changed from this plan, and why |
|---|---|---|
| 2026-12-04 | all | All six phases done in one session (the coordinator asked for P1-P6 in order), on branch `claude/project-thread-o2k8fr` from `crash-improvements`. |
| 2026-12-04 | P1 | `SoundManager.cs` has `[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]`, so the Sound Self-Test calls the manager's `internal` test API directly instead of by reflection. Play checks use `unity command script run` with `async Task` entry points (no `EditorApplication.update` stepping needed). |
| 2026-12-04 | P1 | The manager has a test clock (`UseTestClock`, `Advance(dt)`) so edit-mode checks control frames and time. One-shots are freed by clip length as well as `isPlaying`. A loop that loses its real voice fades for 0.2 s before `IsVirtual` turns true; the loop check steps 0.3 s. |
| 2026-12-04 | P1 | The test tone lives in `Assets/Audio/Test/`. ffmpeg is not installed (not approved): `process_sources.py` accepts WAV only until it is. |
| 2026-12-04 | P2 | `SuppressThisFrame` also marks this frame's log entries of the id "suppressed" (the click under a tool toggle is logged before the toolbar event fires). |
| 2026-12-04 | P2 | Extra hooks not in §2.2: `SignalTool` got `Placed(GameObject)` and `Removed(Vector3)` events (signals are placed by their own tool, not a placer), and `VoxelTerrainBrush` got read-only `StrokeSteps` and `StrokeCentre`. The brush plays Raise/Lower/Water on every step the stroke takes (the direction isn't known when a stroke starts), from `BrushAudio`; its rumble loop is louder for 0.4 s after a step. |
| 2026-12-04 | P2 | The sample scene has no switch, so the `Track.Points` Play check couldn't run; the hook is the one line in `TryFlipPoints`. The placement Play check fires the placer's `Placed` event with a Tree instead of simulating a click. The resolve check covers every prefab with a `VoxelPlaceable` or `RollingStock`. |
| 2026-12-04 | P3 | US engines are found by the prefab name list `SoundProfiles.USEngines` only; the prefabs were not rebuilt, so `soundProfile` stays empty on every prefab (default lookup). Both bogies of a vehicle use the vehicle as owner; with bogies one tile apart they cross a tile line together, so about half the asked clacks are refused by the 0.02 s cooldown (measured 38-50 % of 2 × vehicles × tiles, inside the 30-100 % the check allows). The "20 trains" check runs 20 engine loop sets at the focus, since the scene has no room for 20 trains. Statics in `TrainAudio`/`CrashAudio` are reset on Play (Enter Play Mode without domain reload). |
| 2026-12-04 | P3 | The Play checks use the Crash Lab's straight line with one train: it runs to the dead end, waits (`WaitingAtEnd`) and reverses, which gives air release, brake squeal and the bell. Curve squeal was not checked in Play. |
| 2026-12-04 | P4 | The vehicle-to-vehicle hit in `WreckContact` needs `Simulated` like the ground hit. In the head-on (Crash Lab, seed 55): 1 impact, 17 crushes, 2 derails, 2 kinks, 7 metal hits, settle; peak 0.74, music ducked to 0.60, last crash sound 4 s after the impact. |
| 2026-12-04 | P5 | Trees are counted per block from `PlacedObjects` (prefab name starts with Tree or Pine), cached until the block's `Rebuilt` event. Gusts use `PlayUI` (2D). Checks: lake water share 0.55 with the water bed loudest, a bird within 1.5 s over a forest, max zoom high wind 0.8 and no birds, sampling 0.17 ms worst. |
| 2026-12-04 | P6 | No music files yet, so `Playlist.Main` is empty and the player does nothing. Switching music off pauses the tracks once faded out. The `PlaylistSpec` lives in `SoundSpecs.Ambience.cs`. The repository is public: `Assets/Audio/Music/*.mp3/.ogg/.wav` and `Tools/AudioGen/sources/music/` are in `.gitignore`. |
| 2026-12-05 | steam | `EngineSoundModel.Steam` and `Profile_Steam` for the Mogul (`TractionKind.Steam`): hiss and running loops in the idle and mid slots, chuffs as one-shots from the driver (`VehicleSoundProfile.chuff`, `chuffsAtFullSpeed`). Clips cut from one Pixabay pass-by (both attached copies were the same file); stand-ins from `train_sounds.py`. Sound Self-Test 21/21 with the new steam driver check; Play on the Crash Lab oval: about 5.8 chuffs/s at 2 tiles/s, peak 0.24. |
| 2026-12-04 | tests | Rail Self-Test 178/179 before and after: one physics check fails at random run to run (first "Long trains don't pass through each other", later "Wrecks: nothing is left in the air"); sound is a no-op there (no manager in edit mode). Brush Self-Test 27/27. |

---

## 11. Briefing a session

Give the implementing session this, filled in:

```
Implement phase P<N> of docs/SoundSystemImplementation.md (design: docs/SoundSystem.md).
Branch: <branch>. Do the tasks in order, run the phase's self-tests and the existing Rail and Brush self-tests,
post results and the hand-listen list, update §10 and the status lines. Don't commit unless asked; never mention
Claude in commit messages. Needs a Remote Control session on the PC with Unity open.
```
