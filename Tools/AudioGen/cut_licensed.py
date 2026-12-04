"""Cuts downloaded Pixabay recordings into game sounds that override the generated stand-ins.

    python Tools/AudioGen/cut_licensed.py

Reads Tools/AudioGen/sources/licensed/ and writes Assets/Audio/Licensed/<Group>/<Name>.wav plus preview_all.wav in
the scratch folder given as an optional second argument. Both folders are git-ignored: the Pixabay Content License
does not allow redistributing the files on their own, and this repository is public. Create Sound Bank prefers a
clip under Assets/Audio/Licensed/ over a stand-in of the same name, so the stand-ins stay in git for everyone else.
Needs ffmpeg on PATH to decode MP3.

Each CUTS row: (source file, start s, end s, target name, group, level kind, gain dB after levelling).
Loops get a crossfade so they repeat seamlessly; one-shots get short fades.
"""
import os
import shutil
import subprocess
import sys
import tempfile

import numpy as np

import dsp

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "sources", "licensed")
OUT = os.path.join(HERE, "..", "..", "Assets", "Audio", "Licensed")

IDLE_DEPART = "freesound_community-diesel-loco-idling-and-departing-16335.mp3"
APPROACH = "arunangshubanerjee-diesel-engine-train-approaching-realistic-railway-sound-effect-359194.mp3"
ENGINE = "spinopel-diesel-locomotive-engine-559428.mp3"
BELL = "caboose_canine-diesel-locomotive-e-bell-loop-495064.mp3"
RUNNING = "freesound_gamestudio-train-running-sound-384968.mp3"
STOPPING = "spinopel-train-stopping-381855.mp3"
AIR = "freesound_community-air-or-steam-pressure-release-29600.mp3"
ELECTRIC = "freesound_community-electric-train-27377.mp3"
SCREECH = "freesound_community-train-horn-and-wheel-screeches-26626.mp3"
STEAM = "freesound_community-steam-train-sound-effect-71076.mp3"

CUTS = [
    # Idle: the long steady stretch while the loco stands (4-181 s).
    (IDLE_DEPART, 40.0, 52.3, "Loop_Diesel_Idle", "Train", "loop", -3.0),
    # Mid: after the notch-up at 189-191 s, before it drives away (from 208 s).
    (IDLE_DEPART, 195.5, 205.8, "Loop_Diesel_Mid", "Train", "loop", 0.0),
    # Heavy: the rough part before the turbo whine starts rising (from 5.5 s).
    (ENGINE, 0.3, 5.6, "Loop_Diesel_Heavy", "Train", "loop", 1.5),
    # Bell: a ready-made loop; only a tiny crossfade at the seam.
    (BELL, 0.0, None, "Loop_Bell", "Train", "loop", 0.0),
    # Horn: one blast, and the two-blast call.
    (APPROACH, 3.93, 6.72, "Sfx_Horn_Diesel_01", "Train", "oneshot", 0.0),
    (APPROACH, 3.93, 9.62, "Sfx_Horn_Diesel_02", "Train", "oneshot", 0.0),
    # Rumble: wheels on rails with their joint clicks, the whole recording minus its edges.
    (RUNNING, 0.2, 7.6, "Loop_Rumble", "Train", "loop", 0.0),
    # Brake squeal: the steady 6 kHz squeal while the train slows (from 1.1 s), with the low rumble filtered out
    # because the rumble loop already plays under it.
    (STOPPING, 1.5, 10.0, "Loop_BrakeSqueal", "Train", "loop", 0.0),

    # Start and stop: the recording has no cranking or shutdown, so both are made from the idle by ramping its
    # speed (pitch and tempo together): spin-up from 35 % with a fade-in, run-down to 30 % with a fade-out.
    (IDLE_DEPART, 60.0, 63.5, "Sfx_Diesel_Start_01", "Train", "oneshot", 0.0),
    (IDLE_DEPART, 70.0, 73.5, "Sfx_Diesel_Stop_01", "Train", "oneshot", 0.0),
    # Air release at a stop: the decaying hiss at the start of the recording (it is silent from 4.5 s), and a
    # shorter version for variety.
    (AIR, 0.0, 4.4, "Sfx_AirRelease_01", "Train", "oneshot", 0.0),
    (AIR, 0.0, 2.6, "Sfx_AirRelease_02", "Train", "oneshot", -1.0),
    # Electric loco (an electric train pulling away): the inverter sweeps up to a steady 2.4 kHz tone (0-3.8 s),
    # then the traction whine rises with speed while the train moves off and fades.
    (ELECTRIC, 0.0, 3.7, "Sfx_Electric_Start_01", "Train", "oneshot", 0.0),
    (ELECTRIC, 0.0, 3.7, "Sfx_Electric_Stop_01", "Train", "oneshot", 0.0),    # played backwards: sweeps down
    # Electric loops: the recording is a train pulling away over rail joints, so any stretch of it pulses when
    # looped. Each loop is a spectral freeze of a stretch instead (see freeze): the median spectrum, so the joint
    # thumps drop out, with its tonal lines kept in tune and the rest resynthesised as steady noise.
    (ELECTRIC, 1.55, 3.75, "Loop_Electric_Fan", "Train", "loop", -3.0),       # the steady inverter tone
    (ELECTRIC, 9.0, 14.5, "Loop_Electric_Whine", "Train", "loop", 0.0),       # whine, glide taken out
    (ELECTRIC, 4.2, 7.5, "Loop_Electric_Motor", "Train", "loop", 0.0),        # hardest pull
    # Curve squeal: the 4.5 kHz flange squeal is steadiest at 54.8-58.3 s (strong, pitch within 0.3 %).
    (SCREECH, 54.8, 58.4, "Loop_Squeal", "Train", "loop", 0.0),

    # Steam: a 37 s pass-by at a steady speed, closest at 13-17 s. It chuffs 4 times per wheel turn, one turn every
    # 0.61 s (6.6 chuffs a second), the first beat of each turn about 6 dB stronger; no whistle, start or stop.
    # Chuffs: the four beats of the turn at 14.265 s, each from its onset (the quiet dip before it) to the next
    # one. The game fires them at a rate that follows the speed (EngineSoundDriver), so they are one-shots.
    (STEAM, 14.265, 14.430, "Sfx_Steam_Chuff_01", "Train", "oneshot", 0.0),
    (STEAM, 14.430, 14.580, "Sfx_Steam_Chuff_02", "Train", "oneshot", -2.0),
    (STEAM, 14.580, 14.745, "Sfx_Steam_Chuff_03", "Train", "oneshot", -2.0),
    (STEAM, 14.745, 14.890, "Sfx_Steam_Chuff_04", "Train", "oneshot", -2.0),
    # Steady loops, as spectral freezes so the chuffs and the pass-by swell don't pulse in them: the hiss (above
    # 1.5 kHz) of a standing engine, and the full-band wash of the engine running under the chuffs.
    (STEAM, 13.0, 17.0, "Loop_Steam_Idle", "Train", "loop", -6.0),
    (STEAM, 11.0, 19.0, "Loop_Steam_Running", "Train", "loop", -3.0),
    # Start and stop: the recording has neither, so both are made from the hiss freeze by ramping its speed:
    # a swell rising in pitch as the cylinder cocks open, and a falling sigh as the steam is shut off.
    (STEAM, 13.0, 17.0, "Sfx_Steam_Start_01", "Train", "oneshot", -2.0),
    (STEAM, 13.0, 17.0, "Sfx_Steam_Stop_01", "Train", "oneshot", -2.0),
]

# Speed ramps: name -> (rate at start, rate at end, curve power, fade-in s, fade-out s).
RAMPS = {
    "Sfx_Diesel_Start_01": (0.35, 1.0, 0.5, 0.6, 0.25),
    "Sfx_Diesel_Stop_01": (1.0, 0.3, 1.6, 0.02, 1.2),
    "Sfx_Steam_Start_01": (0.6, 1.0, 0.6, 1.2, 0.5),
    "Sfx_Steam_Stop_01": (1.0, 0.55, 1.2, 0.05, 1.6),
}

# Special treatment before levelling:
#   reverse  - played backwards;
#   pingpong - forwards then backwards, so a sound whose pitch drifts loops without a jump;
#   flatten  - loudness evened out over 0.25 s windows, for a loop cut from a swell.
TREAT = {
    "Sfx_Electric_Stop_01": "reverse",
    "Loop_Electric_Fan": "freeze",
    "Loop_Electric_Whine": "freeze",
    "Loop_Electric_Motor": "freeze",
    "Loop_Squeal": "flatten",
    "Loop_Steam_Idle": "freeze",
    "Loop_Steam_Running": "freeze",
    "Sfx_Steam_Start_01": "freeze",
    "Sfx_Steam_Stop_01": "freeze",
}

# Pitch glides to take out: name -> (Hz at cut start, Hz at cut end) of a tracked line; the cut is resampled so
# that line stays at its start pitch.
GLIDES = {"Loop_Electric_Whine": (654.0, 872.0)}
LOWPASS = {}
FREEZE_SECONDS = 6.0
# Freeze lengths other than FREEZE_SECONDS (the steam start and stop are short one-shots).
FREEZE_LEN = {"Sfx_Steam_Start_01": 2.2, "Sfx_Steam_Stop_01": 2.6}
FADE_IN = {"Sfx_Electric_Start_01": 0.3}

# One-shot fade-out (s) where a cut ends mid-sound; default 0.12.
FADE_OUT = {"Sfx_AirRelease_02": 1.0, "Sfx_Electric_Start_01": 0.4, "Sfx_Electric_Stop_01": 0.6}

# Optional high-pass (Hz) before levelling.
HIGHPASS = {"Loop_BrakeSqueal": 700.0, "Loop_Squeal": 900.0, "Loop_Steam_Idle": 1500.0,
            "Sfx_Steam_Start_01": 1200.0, "Sfx_Steam_Stop_01": 1200.0}
# Chuff slices end where the next beat begins: fade their last part so they end as a puff, not a cut.
FADE_OUT.update({f"Sfx_Steam_Chuff_{i:02}": 0.07 for i in range(1, 5)})
FADE_IN.update({f"Sfx_Steam_Chuff_{i:02}": 0.004 for i in range(1, 5)})

LOOP_XFADE = {"Loop_Bell": 0.02}


def ramp_speed(x, r0, r1, power):
    """Plays x at a speed going from r0 to r1 (1 = normal) along t**power; stops when x runs out."""
    pos, out, i, n = 0.0, [], 0, len(x)
    est = int(n / max(0.05, (r0 + r1) / 2))
    while pos < n - 1:
        t = min(1.0, i / max(1, est))
        r = r0 + (r1 - r0) * t ** power
        out.append(pos)
        pos += r
        i += 1
    idx = np.array(out)
    return np.interp(idx, np.arange(n), x)


def flatten(x, win_s=0.5):
    """Divides by a smoothed RMS envelope so the level stays even."""
    n = max(1, int(win_s * dsp.SR))
    env = np.sqrt(np.convolve(x * x, np.ones(n) / n, mode="same")) + 1e-6
    return x / env * np.sqrt(np.mean(x * x))


def deglide(x, f0, f1):
    """Resamples x so a line gliding linearly from f0 to f1 Hz stays at f0 (plays faster where it was lower)."""
    n = len(x)
    pos, out = 0.0, []
    while pos < n - 1:
        out.append(pos)
        f = f0 + (f1 - f0) * pos / n
        pos += f / f0
    return np.interp(np.array(out), np.arange(n), x)


def detrend(x, frame_s=0.1):
    """Takes out a straight-line trend of the loudness (in dB) without touching faster changes."""
    n = int(frame_s * dsp.SR)
    k = len(x) // n
    db = np.array([dsp.rms_db(x[i * n:(i + 1) * n]) for i in range(k)])
    t = (np.arange(k) + 0.5) * n
    a, b = np.polyfit(t, db, 1)
    trend = a * np.arange(len(x)) + b
    return x * 10 ** ((trend.mean() - trend) / 20)


def freeze(x, seconds, n_fft=4096, hop=1024, seed=7):
    """A steady, seamless loop with the median spectrum of x.

    Bins that stand 6 dB above the smoothed spectral floor are tones: they keep a steady phase advance, so they
    stay in tune. The other bins get a new random phase every frame, which sounds like steady noise. The frames
    wrap round the end, so the result loops without a seam.
    """
    rng = np.random.default_rng(seed)
    win = np.hanning(n_fft)
    frames = [np.abs(np.fft.rfft(x[i:i + n_fft] * win)) for i in range(0, len(x) - n_fft, hop)]
    mag = np.median(np.array(frames), axis=0)
    k = 31
    floor = np.convolve(np.pad(mag, k // 2, mode="edge"), np.ones(k) / k, mode="valid")
    tonal = mag > floor * 2.0
    m = int(seconds * dsp.SR) // hop
    length = m * hop
    out = np.zeros(length)
    norm = np.zeros(length)
    bins = np.arange(len(mag))
    phase = rng.uniform(0, 2 * np.pi, len(mag))
    advance = 2 * np.pi * bins * hop / n_fft
    for f in range(m):
        phase = np.where(tonal, phase + advance, rng.uniform(0, 2 * np.pi, len(mag)))
        frame = np.fft.irfft(mag * np.exp(1j * phase), n_fft) * win
        idx = (f * hop + np.arange(n_fft)) % length
        np.add.at(out, idx, frame)
        np.add.at(norm, idx, win * win)
    return out / np.maximum(norm, 1e-6)


def decode(path):
    ffmpeg = shutil.which("ffmpeg")
    if not ffmpeg:
        sys.exit("ffmpeg is not on PATH")
    tmp = os.path.join(tempfile.mkdtemp(), "out.wav")
    subprocess.run([ffmpeg, "-y", "-loglevel", "error", "-i", path, "-ac", "1", "-ar", str(dsp.SR),
                    "-c:a", "pcm_s16le", tmp], check=True)
    x, _ = dsp.read_wav(tmp)
    shutil.rmtree(os.path.dirname(tmp), ignore_errors=True)
    return x


def main(scratch=None):
    cache, written = {}, []
    for src, a, b, name, group, kind, gain in CUTS:
        path = os.path.join(SRC, src)
        if not os.path.exists(path):
            print("missing:", src)
            continue
        if src not in cache:
            cache[src] = decode(path)
        x = cache[src]
        x = x[int(a * dsp.SR): None if b is None else int(b * dsp.SR)].astype(np.float64)
        x = x - np.mean(x)
        if name in GLIDES:
            x = deglide(x, *GLIDES[name])
        treat = TREAT.get(name)
        if treat == "detrend":
            x = detrend(x)
        elif treat == "freeze":
            x = freeze(x, FREEZE_LEN.get(name, FREEZE_SECONDS))
        if treat == "reverse":
            x = x[::-1].copy()
        elif treat == "pingpong":
            x = np.concatenate([x, x[-2:0:-1]])
        elif treat == "flatten":
            x = flatten(x)
        if name in LOWPASS:
            x = dsp.lowpass(x, LOWPASS[name])
        if name in HIGHPASS:
            x = dsp.highpass(x, HIGHPASS[name])
        x = dsp.normalize_rms(x, dsp.LEVELS[kind] + gain)
        if name.startswith("Loop_") and treat in ("pingpong", "freeze"):
            pass    # already continuous at the seam
        elif name.startswith("Loop_"):
            x = dsp.loop_crossfade(x, LOOP_XFADE.get(name, 0.3))
        elif name in RAMPS:
            r0, r1, pw, fi, fo = RAMPS[name]
            x = dsp.fade(ramp_speed(x, r0, r1, pw), fi, fo)
        else:
            x = dsp.fade(x, FADE_IN.get(name, 0.015), FADE_OUT.get(name, 0.12))
        x = dsp.peak_limit(x)
        out_dir = os.path.join(OUT, group)
        os.makedirs(out_dir, exist_ok=True)
        out = os.path.join(out_dir, name + ".wav")
        dsp.write_wav(out, x)
        written.append(out)
        print(f"{name}: {len(x) / dsp.SR:.2f} s, {dsp.rms_db(x):.1f} dBFS RMS")
    if scratch and written:
        os.makedirs(scratch, exist_ok=True)
        dsp.preview_all(written, os.path.join(scratch, "preview_all.wav"))


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else None)
