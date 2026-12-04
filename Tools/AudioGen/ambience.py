"""Ambience beds and spots: python Tools/AudioGen/ambience.py <outdir>

Copy the WAVs to Assets/Audio/Ambience/. The birds are FM stand-ins until CC0 bird recordings arrive
(same file names). Beds are stereo (slightly different noise per side) so they feel wide.
"""
import os
import sys

import numpy as np

import dsp
from dsp import SR, secs

rng = np.random.default_rng(5505)


def stereo(make):
    """Calls make() twice for two decorrelated channels."""
    l, r = make(), make()
    n = min(len(l), len(r))
    return np.stack([l[:n], r[:n]], axis=1)


def loop_stereo(x, xf):
    return np.stack([dsp.loop_crossfade(x[:, 0], xf), dsp.loop_crossfade(x[:, 1], xf)], axis=1)


def wind():
    n = secs(41)
    swell = 0.55 + 0.45 * dsp.smooth_noise(n, 0.12, rng)
    return dsp.bandpass(dsp.brown(n, rng) + 0.2 * dsp.noise(n, rng), 50, 800) * swell


def wind_high():
    n = secs(41)
    swell = 0.5 + 0.5 * dsp.smooth_noise(n, 0.2, rng)
    x = dsp.bandpass(dsp.noise(n, rng), 200, 3000) * swell
    for f in (700, 1100, 1650):    # whistly resonances
        tone = dsp.bandpass(dsp.noise(n, rng), f * 0.97, f * 1.03) * (0.5 + 0.5 * dsp.smooth_noise(n, 0.3, rng)) * 2.5
        x += tone
    return x


def meadow():
    n = secs(31)
    air = dsp.bandpass(dsp.noise(n, rng), 100, 1500) * 0.4
    insects = np.zeros(n)
    for f in (4200, 5100, 5800):
        band = dsp.bandpass(dsp.noise(n, rng), f - 150, f + 150)
        am = (0.5 + 0.5 * dsp.sine(rng.uniform(18, 30), n)) * np.clip(dsp.smooth_noise(n, 0.15, rng), 0, 1)
        insects += band * am * 0.6
    return air + insects


def forest():
    n = secs(31)
    g = dsp.grains(n, 6000, 30.5, 0.004, rng, 2000, 9000)
    swell = 0.4 + 0.6 * np.clip(0.5 + 0.7 * dsp.smooth_noise(n, 0.2, rng), 0, 1)
    return g * swell + 0.15 * dsp.bandpass(dsp.noise(n, rng), 300, 1500)


def water():
    n = secs(21)
    x = np.zeros(n)
    t = 0.0
    while t < 20.6:
        d = rng.uniform(0.3, 0.8)
        k = secs(d)
        sw = dsp.bandpass(dsp.noise(k, rng), 200, 2500) * np.hanning(k) * rng.uniform(0.4, 1.0)
        dsp.place(x, sw, t)
        if rng.random() < 0.3:
            ks = secs(0.06)
            dsp.place(x, dsp.bandpass(dsp.noise(ks, rng), 1500, 6000) * dsp.exp_decay(ks, 0.04) * 0.5, t + rng.uniform(0, d))
        t += d * rng.uniform(0.4, 0.8)
    return dsp.loop_crossfade(x, 0.5)


def bird():
    phrase = np.zeros(secs(rng.uniform(1.2, 2.5)))
    t = 0.0
    base = rng.uniform(2500, 4500)
    while t < len(phrase) / SR - 0.2:
        d = rng.uniform(0.05, 0.18)
        k = secs(d)
        sweep = np.linspace(base * rng.uniform(0.8, 1.2), base * rng.uniform(0.7, 1.4), k)
        vib = 1 + 0.05 * dsp.sine(rng.uniform(30, 60), k)
        chirp = dsp.sine(np.clip(sweep * vib, 2000, 6000), k) * np.hanning(k)
        dsp.place(phrase, chirp, t, gain=rng.uniform(0.5, 1.0))
        t += d + rng.uniform(0.02, 0.12)
    return phrase


def splash():
    n = secs(0.6)
    x = dsp.bandpass(dsp.noise(n, rng), 400, 5000) * dsp.attack(n, 0.003) * dsp.exp_decay(n, 0.25)
    for _ in range(4):
        k = secs(0.08)
        dsp.place(x, dsp.sine(rng.uniform(600, 1400), k) * dsp.exp_decay(k, 0.05) * 0.3, rng.uniform(0.05, 0.3))
    return x


def gust():
    n = secs(rng.uniform(3, 5))
    env = np.sin(np.linspace(0, np.pi, n)) ** 2
    return dsp.bandpass(dsp.noise(n, rng), 150, 2500) * env * (0.8 + 0.2 * dsp.smooth_noise(n, 2, rng))


def main(outdir):
    os.makedirs(outdir, exist_ok=True)
    written = []

    def save(name, x, kind, loop=False):
        p = os.path.join(outdir, name + ".wav")
        y = dsp.level(x, kind)
        if not loop:
            y = dsp.fade(y, 0.005, 0.05)
        dsp.write_wav(p, y)
        written.append(p)

    save("Amb_Wind", loop_stereo(stereo(wind), 1.0), "bed", True)
    save("Amb_WindHigh", loop_stereo(stereo(wind_high), 1.0), "bed", True)
    save("Amb_Meadow", loop_stereo(stereo(meadow), 1.0), "bed", True)
    save("Amb_Forest", loop_stereo(stereo(forest), 1.0), "bed", True)
    save("Amb_Water", water(), "bed", True)
    for i in range(1, 7):
        save(f"Amb_Bird_{i:02}", bird(), "spot")
    for i in range(1, 4):
        save(f"Amb_Splash_{i:02}", splash(), "spot")
        save(f"Amb_Gust_{i:02}", gust(), "spot")
    dsp.finish(outdir, written)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "out_ambience")
