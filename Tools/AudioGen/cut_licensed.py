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
    (ELECTRIC, 1.6, 3.7, "Loop_Electric_Fan", "Train", "loop", -3.0),         # the steady inverter tone
    (ELECTRIC, 9.0, 12.0, "Loop_Electric_Whine", "Train", "loop", 0.0),       # slowly rising whine
    (ELECTRIC, 4.2, 7.0, "Loop_Electric_Motor", "Train", "loop", 0.0),        # hardest pull
    # Curve squeal: the 4.5 kHz flange squeal is steadiest at 54.8-58.3 s (strong, pitch within 0.3 %).
    (SCREECH, 54.8, 58.4, "Loop_Squeal", "Train", "loop", 0.0),
]

# Speed ramps: name -> (rate at start, rate at end, curve power, fade-in s, fade-out s).
RAMPS = {
    "Sfx_Diesel_Start_01": (0.35, 1.0, 0.5, 0.6, 0.25),
    "Sfx_Diesel_Stop_01": (1.0, 0.3, 1.6, 0.02, 1.2),
}

# Special treatment before levelling:
#   reverse  - played backwards;
#   pingpong - forwards then backwards, so a sound whose pitch drifts loops without a jump;
#   flatten  - loudness evened out over 0.25 s windows, for a loop cut from a swell.
TREAT = {
    "Sfx_Electric_Stop_01": "reverse",
    "Loop_Electric_Fan": "flatten",
    "Loop_Electric_Whine": "pingpong",
    "Loop_Electric_Motor": "pingpong",
    "Loop_Squeal": "flatten",
}
FADE_IN = {"Sfx_Electric_Start_01": 0.3}

# One-shot fade-out (s) where a cut ends mid-sound; default 0.12.
FADE_OUT = {"Sfx_AirRelease_02": 1.0, "Sfx_Electric_Start_01": 0.4, "Sfx_Electric_Stop_01": 0.6}

# Optional high-pass (Hz) before levelling.
HIGHPASS = {"Loop_BrakeSqueal": 700.0, "Loop_Squeal": 900.0}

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
        treat = TREAT.get(name)
        if treat == "reverse":
            x = x[::-1].copy()
        elif treat == "pingpong":
            x = np.concatenate([x, x[-2:0:-1]])
        elif treat == "flatten":
            x = flatten(x)
        if name in HIGHPASS:
            x = dsp.highpass(x, HIGHPASS[name])
        x = dsp.normalize_rms(x, dsp.LEVELS[kind] + gain)
        if name.startswith("Loop_") and treat == "pingpong":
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
