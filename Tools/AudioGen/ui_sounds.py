"""UI sounds and the core test tone: python Tools/AudioGen/ui_sounds.py <outdir>

Copy Sfx_TestTone_01.wav to Assets/Audio/Test/ and the UI_*.wav files to Assets/Audio/UI/.
Realistic, short and dry: small steel toggles and clunks, no beeps.
"""
import os
import sys

import numpy as np

import dsp
from dsp import secs

rng = np.random.default_rng(1101)


def test_tone():
    n = secs(0.6)
    x = (dsp.sine(440, n) + 0.6 * dsp.sine(660, n)) * dsp.attack(n, 0.01) * dsp.exp_decay(n, 0.9)
    return dsp.fade(dsp.level(x, "oneshot"), 0.0, 0.01)


def click(f, dur=0.025, t60=0.015, noise_db=-12.0):
    n = secs(dur)
    body = dsp.sine(f, n, phase=rng.uniform(0, 6.28)) * dsp.exp_decay(n, t60)
    tick = np.zeros(n)
    k = secs(0.003)
    tick[:k] = dsp.noise(k, rng) * np.linspace(1, 0, k)
    tick = dsp.highpass(tick, 3000) * 10 ** (noise_db / 20)
    return body + tick * 3


def thud(f, dur, t60):
    n = secs(dur)
    return dsp.sine(f, n) * dsp.attack(n, 0.002) * dsp.exp_decay(n, t60)


def ui_click():
    return click(rng.uniform(2800, 3400))


def tool(rising):
    a, b = (2600, 3200) if rising else (3200, 2600)
    a *= rng.uniform(0.97, 1.03)
    b *= rng.uniform(0.97, 1.03)
    x = np.zeros(secs(0.09))
    dsp.place(x, click(a), 0.0)
    dsp.place(x, click(b), 0.04, gain=0.9)
    return x


def window(opening):
    n = secs(0.12)
    sw = dsp.bandpass(dsp.noise(n, rng), 800, 4000)
    env = np.sin(np.linspace(0, np.pi, n)) ** 2
    x = np.zeros(secs(0.15))
    if opening:
        dsp.place(x, sw * env, 0.0)
        dsp.place(x, click(rng.uniform(2200, 2600), t60=0.012) * 0.5, 0.11)
    else:
        dsp.place(x, click(rng.uniform(2200, 2600), t60=0.012) * 0.5, 0.0)
        dsp.place(x, sw * env, 0.01)
    return x


def arm():
    x = click(rng.uniform(2000, 2400), dur=0.05, t60=0.01) * 0.4
    dsp.place(x, thud(900, 0.05, 0.03), 0.0, gain=0.8)
    return x


def confirm():
    x = thud(180 * rng.uniform(0.97, 1.03), 0.15, 0.06)
    dsp.place(x, click(2600, t60=0.01), 0.0, gain=0.5)
    return x


def refuse():
    x = np.zeros(secs(0.16))
    dsp.place(x, thud(140, 0.08, 0.05), 0.0)
    dsp.place(x, thud(140, 0.08, 0.05), 0.06)
    return dsp.lowpass(x, 2000)


def main(outdir):
    os.makedirs(outdir, exist_ok=True)
    written = []

    def save(name, x, kind="ui"):
        p = os.path.join(outdir, name + ".wav")
        dsp.write_wav(p, dsp.fade(dsp.level(x, kind), 0.0005, 0.005))
        written.append(p)

    p = os.path.join(outdir, "Sfx_TestTone_01.wav")
    dsp.write_wav(p, test_tone())
    written.append(p)
    for i in range(1, 5):
        save(f"UI_Click_{i:02}", ui_click())
    for i in range(1, 3):
        save(f"UI_ToolOn_{i:02}", tool(True))
        save(f"UI_ToolOff_{i:02}", tool(False))
        save(f"UI_WindowOpen_{i:02}", window(True))
        save(f"UI_WindowClose_{i:02}", window(False))
        save(f"UI_Arm_{i:02}", arm())
        save(f"UI_Confirm_{i:02}", confirm())
    save("UI_Refuse_01", refuse())
    dsp.finish(outdir, written)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "out_ui")
