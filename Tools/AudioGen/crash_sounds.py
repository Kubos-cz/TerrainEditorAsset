"""Crash stand-in sounds: python Tools/AudioGen/crash_sounds.py <outdir>

Copy the WAVs to Assets/Audio/Crash/. Impacts, crushes and metal hits are meant to be replaced by CC0 recordings
(same file names, see process_sources.py).
"""
import os
import sys

import numpy as np

import dsp
from dsp import secs

rng = np.random.default_rng(4404)

METAL = np.array([97, 233, 389, 611, 1003, 1702])


def metal(n, scale=1.0, t60=(0.6, 1.5), amp=1.0):
    f = METAL * scale * rng.uniform(0.92, 1.08, len(METAL))
    t = rng.uniform(t60[0], t60[1], len(METAL))
    a = amp * rng.uniform(0.4, 1.0, len(METAL)) / np.arange(1, len(METAL) + 1) ** 0.4
    return dsp.modes(f, t, a, n, rng=rng)


def crunch(dur, lo=200, hi=8000):
    n = secs(dur)
    return dsp.bandpass(dsp.noise(n, rng), lo, hi) * dsp.attack(n, 0.002) * dsp.exp_decay(n, dur)


def sub(f, t60, dur):
    n = secs(dur)
    return dsp.sine(f, n) * dsp.attack(n, 0.003) * dsp.exp_decay(n, t60)


def pings(n, count=4):
    out = np.zeros(n)
    for _ in range(count):
        k = secs(0.15)
        p = dsp.sine(rng.uniform(4000, 7000), k) * dsp.exp_decay(k, rng.uniform(0.05, 0.12)) * rng.uniform(0.1, 0.3)
        dsp.place(out, p, rng.uniform(0.0, 0.3))
    return out


def impact():
    n = secs(2.2)
    x = np.zeros(n)
    dsp.place(x, sub(45, 0.4, 1.0) * 1.2, 0.0)
    dsp.place(x, crunch(0.25) * 1.5, 0.0)
    dsp.place(x, metal(secs(2.0), rng.uniform(0.9, 1.1)), 0.005)
    x += pings(n)
    return x


def crush():
    dur = rng.uniform(0.4, 0.8)
    n = secs(dur + 0.6)
    g = dsp.grains(n, int(dur * 120), dur, 0.01, rng, 150, 4000) * 2
    x = g + metal(n, rng.uniform(1.1, 1.5), (0.3, 0.7), 0.6)
    dsp.place(x, sub(60, 0.2, 0.4), 0.0)
    return x


def derail():
    n = secs(1.2)
    f = np.geomspace(3500, 1500, n)
    sq = dsp.sine(f, n) * dsp.env_adsr(n, 0.02, 0.2, 0.6, 0.4) * 0.5
    gravel = dsp.grains(n, 140, 1.1, 0.008, rng, 400, 6000) * 1.8
    return sq + gravel


def kink():
    n = secs(0.9)
    f = 150 + 250 * (0.5 + 0.5 * dsp.smooth_noise(n, 12, rng))
    creak = dsp.bandpass(dsp.noise(n, rng) * (0.4 + 0.6 * dsp.sine(f, n)), 120, 1500) * np.hanning(n)
    return creak + metal(n, 0.7, (0.2, 0.5), 0.3)


def snap():
    n = secs(1.0)
    x = crunch(0.03, 1000, 12000) * 2
    x = np.pad(x, (0, n - len(x)))
    return x + metal(n, 2.0, (0.3, 0.9), 0.7)


def settle():
    n = secs(2.5)
    f = 100 + 200 * (0.5 + 0.5 * dsp.smooth_noise(n, 6, rng))
    creak = dsp.bandpass(dsp.noise(n, rng) * (0.4 + 0.6 * dsp.sine(f, n)), 100, 1200) * np.hanning(n) * 0.7
    hiss = dsp.highpass(dsp.noise(n, rng), 2500) * np.linspace(0, 1, n) * np.linspace(1, 0, n) * 0.25
    return creak + hiss


def thud():
    x = sub(rng.uniform(60, 90), 0.15, 0.4)
    dsp.place(x, dsp.grains(len(x), 20, 0.15, 0.01, rng, 80, 2000), 0.0)
    return x


def metal_hit():
    n = secs(1.2)
    x = metal(n, rng.uniform(1.2, 1.8), (0.3, 0.9))
    dsp.place(x, crunch(0.05, 500, 9000), 0.0)
    return x


def debris():
    n = secs(0.8)
    x = np.zeros(n)
    for _ in range(int(rng.integers(40, 80))):
        k = secs(0.05)
        if rng.random() < 0.5:
            tick = dsp.sine(rng.uniform(800, 2500), k) * dsp.exp_decay(k, 0.02)       # wood
        else:
            tick = dsp.sine(rng.uniform(2500, 6000), k) * dsp.exp_decay(k, 0.04)      # metal
        dsp.place(x, tick * rng.uniform(0.2, 1.0), rng.uniform(0, 0.6) ** 1.5)
    return x


def scrape():
    n = secs(6.5)
    x = dsp.bandpass(dsp.noise(n, rng), 300, 3500) * (0.6 + 0.4 * dsp.smooth_noise(n, 8, rng))
    x += 0.4 * dsp.grains(n, 300, 6.4, 0.01, rng, 600, 5000)
    return dsp.loop_crossfade(x, 0.4)


def main(outdir):
    os.makedirs(outdir, exist_ok=True)
    written = []

    def save(name, x, kind="crash"):
        p = os.path.join(outdir, name + ".wav")
        y = dsp.level(x, kind)
        if not name.startswith("Loop_"):
            y = dsp.fade(y, 0.0005, 0.05)
        dsp.write_wav(p, y)
        written.append(p)

    for i in range(1, 4):
        save(f"Sfx_Crash_Impact_{i:02}", impact())
        save(f"Sfx_Crash_Derail_{i:02}", derail())
        save(f"Sfx_Crash_Kink_{i:02}", kink(), "oneshot")
        save(f"Sfx_Crash_Snap_{i:02}", snap(), "oneshot")
        save(f"Sfx_Crash_Debris_{i:02}", debris(), "oneshot")
    for i in range(1, 5):
        save(f"Sfx_Crash_Crush_{i:02}", crush())
        save(f"Sfx_Crash_Thud_{i:02}", thud(), "oneshot")
        save(f"Sfx_Crash_MetalHit_{i:02}", metal_hit(), "oneshot")
    for i in range(1, 3):
        save(f"Sfx_Crash_Settle_{i:02}", settle(), "oneshot")
    save("Loop_Crash_Scrape", scrape(), "loop")
    dsp.finish(outdir, written)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "out_crash")
