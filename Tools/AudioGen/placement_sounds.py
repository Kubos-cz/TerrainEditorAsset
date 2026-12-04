"""Placement, track and brush sounds: python Tools/AudioGen/placement_sounds.py <outdir>

Copy the WAVs to Assets/Audio/Placement/.
"""
import os
import sys

import numpy as np

import dsp
from dsp import secs

rng = np.random.default_rng(2202)


def thump(f, dur, t60):
    n = secs(dur)
    x = dsp.sine(f, n) * dsp.attack(n, 0.003) * dsp.exp_decay(n, t60)
    return x


def rustle(dur, fc=1500):
    n = secs(dur)
    return dsp.lowpass(dsp.noise(n, rng), fc) * np.hanning(n)


def wood(scale=1.0):
    n = secs(0.25)
    f = np.array([420, 1130, 2250]) * scale * rng.uniform(0.95, 1.05)
    x = dsp.modes(f, [0.08, 0.05, 0.04], [1.0, 0.6, 0.35], n, rng=rng)
    k = secs(0.004)
    x[:k] += dsp.noise(k, rng) * 0.6
    return x


def place_decoration():
    x = thump(rng.uniform(80, 120), 0.3, 0.08)
    dsp.place(x, rustle(0.06) * 0.6, 0.0)
    return x


def place_track():
    n = secs(0.35)
    x = dsp.grains(n, 30, 0.15, 0.006, rng, 500, 5000) * 1.5
    metal = dsp.modes(np.array([1900, 3100, 4700]) * rng.uniform(0.97, 1.03), 0.12, [0.5, 0.35, 0.25], secs(0.3), rng=rng)
    dsp.place(x, metal, 0.02)
    dsp.place(x, thump(90, 0.2, 0.06) * 0.6, 0.0)
    return x


def place_knock(scale):
    x = wood(scale)
    dsp.place(x, thump(100, 0.2, 0.06) * 0.7, 0.0)
    return x


def removal(src):
    """The place sound with a short rise instead of a hit, a bit lower, plus extra rustle."""
    y = dsp.resample(src, 0.8)
    n = len(y)
    env = np.ones(n)
    k = min(n, secs(0.03))
    env[:k] = np.linspace(0, 1, k) ** 2
    y = y * env
    out = np.zeros(n + secs(0.05))
    dsp.place(out, y, 0.0)
    dsp.place(out, rustle(0.12, 2500) * 0.3, 0.0)
    return out


def points():
    x = np.zeros(secs(0.5))
    for i in range(5):
        dsp.place(x, dsp.highpass(dsp.noise(secs(0.004), rng), 2000) * 0.5, i * 0.024)
    clank = dsp.modes(np.array([260, 710, 1540]) * rng.uniform(0.97, 1.03), 0.2, [1.0, 0.6, 0.4], secs(0.35), rng=rng)
    dsp.place(x, clank, 0.13)
    dsp.place(x, thump(90, 0.15, 0.05) * 0.5, 0.13)
    return x


def signal_arm():
    n = secs(0.25)
    f = 300 + 600 * (0.5 + 0.5 * dsp.smooth_noise(n, 30, rng))
    creak = dsp.bandpass(dsp.noise(n, rng) * (0.5 + 0.5 * dsp.sine(f, n)), 300, 900) * np.hanning(n)
    x = np.zeros(secs(0.45))
    dsp.place(x, creak, 0.0)
    dsp.place(x, dsp.modes([650, 1700, 2900], 0.1, [0.6, 0.4, 0.2], secs(0.2), rng=rng), 0.24)
    return x


def couple():
    f = np.array([180, 470, 1210, 2380]) * rng.uniform(0.96, 1.04)
    x = dsp.modes(f, [0.3, 0.25, 0.2, 0.12], [1.0, 0.7, 0.5, 0.3], secs(0.5), rng=rng)
    dsp.place(x, thump(70, 0.3, 0.1), 0.0)
    return x


def uncouple():
    f = np.array([260, 640, 1500]) * rng.uniform(0.96, 1.04)
    x = np.zeros(secs(0.6))
    dsp.place(x, dsp.modes(f, 0.15, [0.6, 0.4, 0.25], secs(0.3), rng=rng), 0.0)
    hiss_n = secs(0.3)
    hiss = dsp.highpass(dsp.noise(hiss_n, rng), 2000) * dsp.attack(hiss_n, 0.01) * dsp.exp_decay(hiss_n, 0.4) * 0.5
    dsp.place(x, hiss, 0.12)
    return x


def dirt(dur=0.2, fc=1200):
    n = secs(dur)
    g = dsp.grains(n, 40, dur * 0.8, 0.012, rng, 60, fc) * 2
    return g + dsp.lowpass(dsp.noise(n, rng), fc) * np.hanning(n) * 0.4


def splash():
    n = secs(0.3)
    am = 0.5 + 0.5 * dsp.sine(rng.uniform(20, 40), n)
    x = dsp.bandpass(dsp.noise(n, rng), 300, 6000) * am * dsp.attack(n, 0.005) * dsp.exp_decay(n, 0.25)
    return x


def brush_loop():
    n = secs(4.6)
    x = dsp.lowpass(dsp.noise(n, rng), 500) * (0.7 + 0.3 * dsp.smooth_noise(n, 3, rng))
    x += dsp.grains(n, 80, 4.5, 0.015, rng, 80, 900)
    return dsp.loop_crossfade(x, 0.5)


def main(outdir):
    os.makedirs(outdir, exist_ok=True)
    written = []

    def save(name, x, kind="placement", loop=False):
        p = os.path.join(outdir, name + ".wav")
        y = dsp.level(x, kind)
        if not loop:
            y = dsp.fade(y, 0.001, 0.01)
        dsp.write_wav(p, y)
        written.append(p)

    for i in range(1, 4):
        d = place_decoration()
        t = place_track()
        k = place_knock(1.0)
        save(f"Sfx_Place_Decoration_{i:02}", d)
        save(f"Sfx_Place_Track_{i:02}", t)
        save(f"Sfx_Place_Default_{i:02}", k)
        save(f"Sfx_Place_Stop_{i:02}", place_knock(0.85))
        save(f"Sfx_Place_Signal_{i:02}", place_knock(1.2))
        save(f"Sfx_Remove_Decoration_{i:02}", removal(d))
        save(f"Sfx_Remove_Track_{i:02}", removal(t))
        save(f"Sfx_Remove_Default_{i:02}", removal(k))
    for i in range(1, 3):
        save(f"Sfx_Points_{i:02}", points(), "oneshot")
        save(f"Sfx_SignalArm_{i:02}", signal_arm(), "oneshot")
        save(f"Sfx_Couple_{i:02}", couple(), "oneshot")
        save(f"Sfx_Uncouple_{i:02}", uncouple(), "oneshot")
    for i in range(1, 4):
        save(f"Sfx_BrushRaise_{i:02}", dirt(0.2, 1200))
        save(f"Sfx_BrushLower_{i:02}", dirt(0.2, 800))
        save(f"Sfx_BrushWater_{i:02}", splash())
    save("Loop_Brush", brush_loop(), "loop", loop=True)
    dsp.finish(outdir, written)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "out_placement")
