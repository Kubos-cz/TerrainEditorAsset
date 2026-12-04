# Sound generators

Python scripts (numpy only: no scipy, no ffmpeg needed) that make every sound of the game as a stand-in
(docs/SoundSystem.md, docs/SoundSystemImplementation.md section 2.4). Run them from the repository root into a
scratch folder, then copy the WAVs (not the previews) into `Assets/Audio/<Group>/` and run
*Tools > Voxel Terrain > Create Sound Bank*. Each script also writes `preview_all.wav` (every file with 0.4 s gaps)
and `preview_sheet.png` (waveform and spectrogram per file), so don't point it straight at `Assets`.

| Script | Makes | Copy to |
|---|---|---|
| `ui_sounds.py` | `UI_*` clicks, tool on/off, window open/close, arm, confirm, refuse; `Sfx_TestTone_01` | `Assets/Audio/UI` (test tone: `Assets/Audio/Test`) |
| `placement_sounds.py` | `Sfx_Place_*`, `Sfx_Remove_*`, points, signal arm, couple/uncouple, brush, `Loop_Brush` | `Assets/Audio/Placement` |
| `train_sounds.py` | diesel and electric engine loops, start/stop, rumble, clacks, squeals, air/brake release, bell, doors, horns | `Assets/Audio/Train` |
| `crash_sounds.py` | `Sfx_Crash_*` impact, crush, derail, kink, snap, settle, thud, metal hit, debris; `Loop_Crash_Scrape` | `Assets/Audio/Crash` |
| `ambience.py` | `Amb_*` wind, high wind, meadow, forest, water beds; bird, splash and gust spots | `Assets/Audio/Ambience` |
| `process_sources.py` | levels downloaded recordings in `sources/<group>/` to the same file names | the group's folder |

Run: `python Tools/AudioGen/<script>.py <outdir>`. The generators are seeded, so running them again gives the
same samples. `dsp.py` holds the shared helpers.

## Levels

RMS of the whole file, then peak-limited to -1 dBFS (short transients may stay below the target):

| Kind | dBFS |
|---|---|
| UI | -24 |
| placement | -22 |
| world one-shots | -20 |
| crash impacts | -16 |
| loops | -22 |
| ambience beds | -26 |
| ambience spots | -24 |

Balance between sounds is tuned with the volumes in `Assets/Scripts/Editor/Audio/SoundSpecs*.cs`, not by
re-levelling.

## File names (the importer sets import settings by prefix)

`UI_` UI one-shots, `Sfx_` world one-shots, `Loop_` world loops, `Amb_` ambience, `Music_` music. Variations are
`_01`, `_02`, ...; a spec pattern like `Sfx_Clack_*` picks them all up.

## Replacing a stand-in with a recording

1. Download (CC0, e.g. Freesound with the *Creative Commons 0* filter) and rename it to the target name, e.g.
   `Loop_Diesel_Idle.wav`, into `sources/<group>/`.
2. Add a line to `sources/CREDITS.md` (file, URL, author, licence) and to `Assets/Audio/CREDITS.md`.
3. `python Tools/AudioGen/process_sources.py Tools/AudioGen/sources <outdir>`; without ffmpeg only WAV files are
   accepted.
4. Copy `<outdir>/<name>.wav` over the stand-in in `Assets/Audio/<Group>/` and run *Create Sound Bank*.

Music (`Music_*.mp3`, Pixabay Content License) goes in `sources/music/` or straight into `Assets/Audio/Music/`.
The repository is public, so those files are in `.gitignore` and stay on the PC.

## Licensed recordings (Pixabay sound effects)

Recordings under the Pixabay Content License may ship in the game but may not be put up for download on their own,
and this repository is public. So the downloads live in `sources/licensed/` and the clips cut from them in
`Assets/Audio/Licensed/<Group>/`, both git-ignored. *Create Sound Bank* uses a clip from `Assets/Audio/Licensed/` in
place of the stand-in with the same name. After a fresh clone (no licensed files) run *Create Sound Bank* once so
the bank points at the stand-ins again.

`cut_licensed.py` holds the cut table (source, start, end, target name, level). It needs ffmpeg on PATH
(`winget install Gyan.FFmpeg`). Run `python Tools/AudioGen/cut_licensed.py <scratch dir>`, then *Create Sound Bank*;
`<scratch dir>/preview_all.wav` plays every cut in a row.

| Target | Cut from |
|---|---|
| `Loop_Diesel_Idle` | diesel-loco-idling-and-departing 40.0-52.3 s (standing idle) |
| `Loop_Diesel_Mid` | same file 195.5-205.8 s (after the notch-up, before it pulls away) |
| `Loop_Diesel_Heavy` | diesel-locomotive-engine 0.3-5.6 s (before the turbo whine rises) |
| `Loop_Bell` | diesel-locomotive-e-bell-loop, whole file |
| `Sfx_Horn_Diesel_01`, `_02` | diesel-engine-train-approaching 3.93-6.72 s (one blast), 3.93-9.62 s (two blasts) |
| `Sfx_Diesel_Start_01`, `Sfx_Diesel_Stop_01` | idling file 60-63.5 s and 70-73.5 s, sped up from 35 % (start) and slowed to 30 % (stop); there is no real crank in the recordings |
| `Sfx_AirRelease_01`, `_02` | air-or-steam-pressure-release 0-4.4 s (the hiss at the start), and 0-2.6 s with a 1 s fade |
| `Sfx_Electric_Start_01`, `_Stop_01` | electric-train 0-3.7 s (inverter sweep up to its steady tone); stop is the same played backwards |
| `Loop_Electric_Fan`, `_Whine`, `_Motor` | electric-train 1.55-3.75 s, 9-14.5 s (pitch glide taken out) and 4.2-7.5 s, each as a 6 s spectral freeze: the median spectrum with its tones kept in tune, so the rail-joint thumps of the pass-by don't pulse in the loop |
| `Loop_Squeal` | train-horn-and-wheel-screeches 54.8-58.4 s (steady 4.5 kHz flange squeal), high-passed at 900 Hz, loudness evened out |
| `Loop_Rumble` | train-running-sound 0.2-7.6 s (wheels with joint clicks) |
| `Loop_BrakeSqueal` | train-stopping 1.5-10.0 s, high-passed at 700 Hz (squeal only; the rumble loop plays under it) |
| `Sfx_Steam_Chuff_01` to `_04` | steam-train-sound-effect (a 37 s pass-by, 4 chuffs per 0.61 s wheel turn, closest at 13-17 s): the four beats of the turn at 14.265 s, each from its onset to the next (14.265, 14.43, 14.58, 14.745, 14.89 s), fading out over the last 70 ms |
| `Loop_Steam_Idle`, `Loop_Steam_Running` | same file 13-17 s high-passed at 1.5 kHz, and 11-19 s full band, each as a 6 s spectral freeze (steady, about 0.5 dB of level change) |
| `Sfx_Steam_Start_01`, `_Stop_01` | the 13-17 s hiss as 2.2 s and 2.6 s freezes, sped up from 60 % with a fade-in (start) and slowed to 55 % with a fade-out (stop); the recording has neither |

Train sounds with no recording yet are silent: their generated stand-ins were removed from `Assets/Audio/Train/`
(clacks, brake release, doors, electric horn). `train_sounds.py`
still makes them if they are wanted back. The stand-ins that have a licensed version stay in git as the fallback for
a fresh clone.
