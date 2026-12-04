"""Train stand-in sounds: python Tools/AudioGen/train_sounds.py <outdir>

Copy the WAVs to Assets/Audio/Train/ (only the ones you changed). Diesel engines, bell and horns are meant to be replaced by CC0 recordings
(Tools/AudioGen/sources/train/, process_sources.py); the file names stay the same.
"""
import os
import sys

import numpy as np

import dsp
from dsp import SR, secs

rng = np.random.default_rng(3303)


def fft_conv(x, h):
    n = len(x) + len(h) - 1
    m = 1 << int(np.ceil(np.log2(n)))
    return np.fft.irfft(np.fft.rfft(x, m) * np.fft.rfft(h, m), m)[: len(x)]


def pulse_train(n, f, jitter=0.04):
    """Impulses at frequency f (a number or an array per sample), with a little random timing and level."""
    out = np.zeros(n)
    fa = np.full(n, f) if np.isscalar(f) else f
    t = 0.0
    while True:
        i = int(t)
        if i >= n:
            break
        out[i] = rng.uniform(0.7, 1.0)
        period = SR / max(1.0, fa[i])
        t += period * (1 + rng.uniform(-jitter, jitter))
    return out


def burst(length_s=0.012, t60=0.01):
    k = secs(length_s)
    return dsp.noise(k, rng) * dsp.exp_decay(k, t60) + 0.6 * dsp.sine(rng.uniform(60, 80), k) * dsp.exp_decay(k, t60 * 2)


def diesel(f, lp, turbo_f=None, turbo_db=-30.0, dur=8.5):
    n = secs(dur)
    fmod = f * (1 + 0.02 * dsp.smooth_noise(n, 0.5, rng))
    x = fft_conv(pulse_train(n, fmod), burst(0.02, 0.015))
    x = dsp.lowpass(x, lp)
    x += 0.3 * dsp.lowpass(dsp.brown(n, rng), 200)
    x = x / (np.max(np.abs(x)) + 1e-9)
    if turbo_f:
        tw = dsp.sine(turbo_f * (1 + 0.003 * dsp.smooth_noise(n, 1, rng)), n)
        x += tw * 10 ** (turbo_db / 20) * 3
    return dsp.loop_crossfade(x, 0.5)


def diesel_start():
    n1, n2 = secs(1.5), secs(2.0)
    f = np.linspace(15, 25, n1)
    starter = dsp.lowpass(fft_conv(pulse_train(n1, f, 0.08), burst(0.03, 0.03)), 500)
    whirr = dsp.bandpass(dsp.noise(n1, rng), 300, 1200) * np.linspace(0.2, 0.5, n1)
    idle = diesel(25, 600, dur=2.6)[:n2] * np.linspace(0, 1, n2) ** 0.5
    x = np.zeros(n1 + n2)
    dsp.place(x, starter / (np.max(np.abs(starter)) + 1e-9) + whirr * 0.3, 0.0)
    dsp.place(x, idle, 1.4)
    return x


def diesel_stop():
    n = secs(2.5)
    f = np.maximum(1.0, 25 * np.linspace(1, 0, n) ** 1.5)
    x = dsp.lowpass(fft_conv(pulse_train(n, f), burst(0.02, 0.015)), 600)
    return x * np.linspace(1, 0, n) ** 0.5


def electric_fan():
    n = secs(8.5)
    x = dsp.bandpass(dsp.noise(n, rng), 200, 900) * (0.8 + 0.2 * dsp.smooth_noise(n, 0.7, rng))
    return dsp.loop_crossfade(x, 0.5)


def electric_whine():
    n = secs(6.5)
    x = dsp.sine(600, n) + 0.4 * dsp.sine(1200, n) + 0.15 * dsp.bandpass(dsp.noise(n, rng), 500, 1500)
    return dsp.loop_crossfade(x, 0.3)


def electric_motor():
    n = secs(6.5)
    x = dsp.sine(120, n) + 0.5 * dsp.sine(240, n) + 0.25 * dsp.sine(360, n) + 0.1 * dsp.lowpass(dsp.noise(n, rng), 800)
    return dsp.loop_crossfade(x, 0.3)


def contactor():
    k = secs(0.2)
    x = dsp.modes([180, 520, 1400], [0.08, 0.05, 0.03], [1, 0.5, 0.3], k, rng=rng)
    x[: secs(0.003)] += dsp.noise(secs(0.003), rng)
    return x


def electric_start():
    n = secs(2.0)
    x = np.zeros(n)
    dsp.place(x, contactor(), 0.0)
    fan = dsp.bandpass(dsp.noise(n, rng), 200, 900) * np.linspace(0, 1, n) ** 0.7 * 0.6
    return x + fan


def electric_stop():
    n = secs(2.0)
    x = np.zeros(n)
    dsp.place(x, contactor(), 0.0)
    fan = dsp.bandpass(dsp.noise(n, rng), 200, 900) * np.linspace(1, 0, n) ** 1.5 * 0.6
    return x + fan


def rumble():
    n = secs(10.5)
    x = dsp.lowpass(dsp.brown(n, rng) + 0.3 * dsp.noise(n, rng), 400)
    x *= 0.7 + 0.3 * dsp.smooth_noise(n, 4, rng)
    return dsp.loop_crossfade(x, 0.5)


def clack():
    x = np.zeros(secs(0.2))
    for at in (0.0, 0.035 + rng.uniform(-0.005, 0.005)):
        k = secs(0.15)
        th = dsp.sine(rng.uniform(90, 140), k) * dsp.exp_decay(k, 0.06)
        ck = dsp.bandpass(dsp.noise(secs(0.006), rng), 2000, 4000) * 0.6
        dsp.place(x, th, at, gain=rng.uniform(0.8, 1.0))
        dsp.place(x, ck, at)
    return x


def squeal(center, dur=6.5):
    n = secs(dur)
    f = center * (1 + 0.05 * dsp.smooth_noise(n, 0.8, rng))
    tone = dsp.sine(f, n) + 0.3 * dsp.sine(f * 2.01, n)
    x = tone * (0.6 + 0.4 * dsp.smooth_noise(n, 3, rng)) + 0.3 * dsp.bandpass(dsp.noise(n, rng), center * 0.9, center * 1.1)
    return dsp.loop_crossfade(x, 0.4)


def air(dur, t60):
    n = secs(dur)
    return dsp.highpass(dsp.noise(n, rng), 1500) * dsp.attack(n, 0.01) * dsp.exp_decay(n, t60)


def bell():
    f = 650
    period = 0.75
    n = secs(period * 4 + 0.6)
    strike = dsp.modes([f, 2.0 * f, 2.76 * f, 5.4 * f], 0.9, [1.0, 0.6, 0.4, 0.2], secs(1.5))
    x = np.zeros(n)
    for i in range(5):
        dsp.place(x, strike * rng.uniform(0.9, 1.0), i * period)
    return dsp.loop_crossfade(x, 0.6)[: secs(period * 4)]


def doors():
    x = np.zeros(secs(0.9))
    dsp.place(x, air(0.5, 0.4) * 0.6, 0.0)
    k = secs(0.2)
    dsp.place(x, dsp.sine(110, k) * dsp.exp_decay(k, 0.06), 0.55)
    return x


def horn(freqs, dur=1.2):
    n = secs(dur)
    x = sum(dsp.saw(f, n) for f in freqs)
    x = dsp.lowpass(x, 3000) * dsp.env_adsr(n, 0.03, 0.1, 0.85, 0.15)
    return x


def steam_chuff(strength):
    """One exhaust beat: a puff of broadband noise with a low thump."""
    k = secs(0.17)
    puff = dsp.bandpass(dsp.noise(k, rng), 300, 7000) * dsp.attack(k, 0.006) * dsp.exp_decay(k, 0.14)
    thump = dsp.lowpass(dsp.noise(k, rng), 250) * dsp.exp_decay(k, 0.06) * 0.8
    return (puff + thump) * strength


def steam_hiss(dur=6.5):
    n = secs(dur)
    return dsp.loop_crossfade(dsp.highpass(dsp.noise(n, rng), 1800), 0.5)


def steam_running(dur=6.5):
    n = secs(dur)
    x = dsp.lowpass(dsp.noise(n, rng), 4000) + 0.6 * dsp.lowpass(dsp.brown(n, rng), 300)
    return dsp.loop_crossfade(x, 0.5)


def steam_start():
    n = secs(2.2)
    return dsp.highpass(dsp.noise(n, rng), 1500) * np.linspace(0, 1, n) ** 0.7


def steam_stop():
    n = secs(2.6)
    return dsp.highpass(dsp.noise(n, rng), 1500) * np.linspace(1, 0, n) ** 1.5


def main(outdir):
    os.makedirs(outdir, exist_ok=True)
    written = []

    def save(name, x, kind):
        p = os.path.join(outdir, name + ".wav")
        y = dsp.level(x, kind)
        if not name.startswith("Loop_"):
            y = dsp.fade(y, 0.002, 0.02)
        dsp.write_wav(p, y)
        written.append(p)

    save("Loop_Diesel_Idle", diesel(25, 600), "loop")
    save("Loop_Diesel_Mid", diesel(45, 900, 2200, -30), "loop")
    save("Loop_Diesel_Heavy", diesel(70, 1400, 3100, -24), "loop")
    save("Sfx_Diesel_Start_01", diesel_start(), "oneshot")
    save("Sfx_Diesel_Stop_01", diesel_stop(), "oneshot")
    save("Loop_Electric_Fan", electric_fan(), "loop")
    save("Loop_Electric_Whine", electric_whine(), "loop")
    save("Loop_Electric_Motor", electric_motor(), "loop")
    save("Sfx_Electric_Start_01", electric_start(), "oneshot")
    save("Sfx_Electric_Stop_01", electric_stop(), "oneshot")
    save("Loop_Rumble", rumble(), "loop")
    for i in range(1, 7):
        save(f"Sfx_Clack_{i:02}", clack(), "oneshot")
    save("Loop_Squeal", squeal(3500), "loop")
    save("Loop_BrakeSqueal", squeal(2200), "loop")
    for i in range(1, 3):
        save(f"Sfx_AirRelease_{i:02}", air(0.8, 0.7), "oneshot")
        save(f"Sfx_BrakeRelease_{i:02}", air(0.4, 0.3) * 0.6, "oneshot")
        save(f"Sfx_Doors_{i:02}", doors(), "oneshot")
    save("Loop_Bell", bell(), "loop")
    save("Sfx_Horn_Diesel_01", horn([311, 370, 415, 494, 554]), "oneshot")
    save("Sfx_Horn_Electric_01", horn([660, 880]), "oneshot")
    # Steam (made last, so the files above keep their random numbers).
    for i, strength in enumerate((1.0, 0.8, 0.85, 0.75), 1):
        save(f"Sfx_Steam_Chuff_{i:02}", steam_chuff(strength), "oneshot")
    save("Loop_Steam_Idle", steam_hiss(), "loop")
    save("Loop_Steam_Running", steam_running(), "loop")
    save("Sfx_Steam_Start_01", steam_start(), "oneshot")
    save("Sfx_Steam_Stop_01", steam_stop(), "oneshot")
    dsp.finish(outdir, written)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "out_train")
