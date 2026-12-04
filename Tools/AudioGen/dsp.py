"""Shared helpers for the sound generators (numpy only, no scipy, no ffmpeg).

WAV in and out with the standard wave module: 44100 Hz, 16-bit, mono unless stated.
"""
import os
import wave

import numpy as np

SR = 44100

# Target levels (RMS of the whole file in dBFS), docs/SoundSystemImplementation.md section 2.5.
LEVELS = {
    "ui": -24.0,
    "placement": -22.0,
    "oneshot": -20.0,
    "crash": -16.0,
    "loop": -22.0,
    "bed": -26.0,
    "spot": -24.0,
}


# ------------------------------------------------------------------ files

def write_wav(path, x, sr=SR):
    """Writes a mono (1-D) or stereo (N x 2) float array in -1..1 as 16-bit PCM."""
    x = np.asarray(x, dtype=np.float64)
    channels = 1 if x.ndim == 1 else x.shape[1]
    data = np.clip(x, -1.0, 1.0)
    pcm = (data * 32767.0).astype("<i2")
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    with wave.open(path, "wb") as w:
        w.setnchannels(channels)
        w.setsampwidth(2)
        w.setframerate(sr)
        w.writeframes(pcm.tobytes())


def read_wav(path):
    """Returns (float array, sample rate). Stereo comes back as N x 2."""
    with wave.open(path, "rb") as w:
        n = w.getnframes()
        ch = w.getnchannels()
        width = w.getsampwidth()
        sr = w.getframerate()
        raw = w.readframes(n)
    if width == 2:
        x = np.frombuffer(raw, dtype="<i2").astype(np.float64) / 32768.0
    elif width == 1:
        x = (np.frombuffer(raw, dtype=np.uint8).astype(np.float64) - 128.0) / 128.0
    elif width == 3:
        b = np.frombuffer(raw, dtype=np.uint8).reshape(-1, 3)
        v = (b[:, 0].astype(np.int32) | (b[:, 1].astype(np.int32) << 8) | (b[:, 2].astype(np.int32) << 16))
        v = np.where(v >= 1 << 23, v - (1 << 24), v)
        x = v.astype(np.float64) / float(1 << 23)
    elif width == 4:
        x = np.frombuffer(raw, dtype="<i4").astype(np.float64) / float(1 << 31)
    else:
        raise ValueError(f"unsupported sample width {width}")
    if ch > 1:
        x = x.reshape(-1, ch)
    return x, sr


# ------------------------------------------------------------------ sources

def secs(s, sr=SR):
    return max(1, int(round(s * sr)))


def t_axis(n, sr=SR):
    return np.arange(n) / sr


def noise(n, rng):
    return rng.uniform(-1.0, 1.0, n)


def sine(f, n, phase=0.0, sr=SR):
    """f may be a number or an array (instantaneous frequency)."""
    if np.isscalar(f):
        return np.sin(2 * np.pi * f * t_axis(n, sr) + phase)
    ph = 2 * np.pi * np.cumsum(f) / sr
    return np.sin(ph + phase)


def saw(f, n, sr=SR, harmonics=30):
    """Band-limited saw by summing harmonics below Nyquist."""
    out = np.zeros(n)
    for k in range(1, harmonics + 1):
        if f * k >= sr / 2 * 0.9:
            break
        out += ((-1) ** (k + 1)) * sine(f * k, n, sr=sr) / k
    return out * (2 / np.pi)


def env_adsr(n, a, d, s, r, sr=SR):
    """Attack, decay, sustain level, release in seconds; fits the envelope to n samples."""
    na, nd, nr = secs(a, sr), secs(d, sr), secs(r, sr)
    ns = max(0, n - na - nd - nr)
    e = np.concatenate([
        np.linspace(0, 1, na, endpoint=False),
        np.linspace(1, s, nd, endpoint=False),
        np.full(ns, s),
        np.linspace(s, 0, nr),
    ])
    if len(e) < n:
        e = np.pad(e, (0, n - len(e)))
    return e[:n]


def exp_decay(n, t60, sr=SR):
    """Exponential decay that falls 60 dB in t60 seconds."""
    return np.exp(-6.9078 * t_axis(n, sr) / max(1e-4, t60))


def attack(n, a, sr=SR):
    na = min(n, secs(a, sr))
    e = np.ones(n)
    e[:na] = np.linspace(0, 1, na)
    return e


# ------------------------------------------------------------------ filters

def fft_filter(x, lo=0.0, hi=None, sr=SR, edge=50.0):
    """Zeroes the spectrum outside lo..hi Hz with smooth edges (edge Hz wide)."""
    n = len(x)
    if n == 0:
        return x
    hi = sr / 2 if hi is None else hi
    spec = np.fft.rfft(x)
    f = np.fft.rfftfreq(n, 1 / sr)
    g = np.ones_like(f)
    if lo > 0:
        g *= np.clip((f - (lo - edge / 2)) / edge, 0, 1)
    if hi < sr / 2:
        g *= np.clip(((hi + edge / 2) - f) / edge, 0, 1)
    return np.fft.irfft(spec * g, n)


def lowpass(x, fc, sr=SR):
    return fft_filter(x, 0.0, fc, sr, edge=max(50.0, fc * 0.2))


def highpass(x, fc, sr=SR):
    return fft_filter(x, fc, None, sr, edge=max(50.0, fc * 0.2))


def bandpass(x, lo, hi, sr=SR):
    return fft_filter(x, lo, hi, sr, edge=max(50.0, lo * 0.3))


def one_pole(x, a):
    """y[n] = (1 - a) x[n] + a y[n-1]; a in 0..1 (higher = darker)."""
    y = np.empty_like(x)
    acc = 0.0
    b = 1.0 - a
    for i, v in enumerate(x):
        acc = b * v + a * acc
        y[i] = acc
    return y


def brown(n, rng):
    """Brown-ish noise: integrated white noise with the drift removed."""
    w = rng.normal(0, 1, n)
    b = np.cumsum(w)
    b -= one_pole_fast(b, 0.999)
    return b / (np.max(np.abs(b)) + 1e-9)


def one_pole_fast(x, a):
    """One-pole low-pass via FFT convolution with its impulse response (fast for long signals)."""
    n = len(x)
    L = min(n, int(np.ceil(np.log(1e-5) / np.log(a))) if a > 0 else 1)
    h = (1 - a) * a ** np.arange(L)
    m = 1 << int(np.ceil(np.log2(n + L)))
    y = np.fft.irfft(np.fft.rfft(x, m) * np.fft.rfft(h, m), m)[:n]
    return y


def smooth_noise(n, rate_hz, rng, sr=SR):
    """Slow random curve in -1..1 changing about rate_hz times per second (cosine-interpolated)."""
    pts = max(2, int(n / sr * rate_hz) + 2)
    v = rng.uniform(-1, 1, pts)
    pos = np.linspace(0, pts - 1, n)
    i = np.floor(pos).astype(int)
    i = np.minimum(i, pts - 2)
    f = pos - i
    f = (1 - np.cos(np.pi * f)) / 2
    return v[i] * (1 - f) + v[i + 1] * f


# ------------------------------------------------------------------ levels and shaping

def rms_db(x):
    r = np.sqrt(np.mean(np.square(x))) + 1e-12
    return 20 * np.log10(r)


def normalize_rms(x, dbfs):
    return x * (10 ** ((dbfs - rms_db(x)) / 20))


def peak_limit(x, ceiling=0.89):
    """Soft limit: scales down so the peak is at most the ceiling (-1 dBFS by default)."""
    p = np.max(np.abs(x)) + 1e-12
    if p > ceiling:
        x = x * (ceiling / p)
    return x


def level(x, kind):
    """Levels to the target of the kind (see LEVELS), then peak-limits to -1 dBFS.

    A short transient sound can't reach the RMS target under the peak ceiling; then it is as loud as the
    ceiling allows. Volume differences are tuned in the spec table, not here.
    """
    return peak_limit(normalize_rms(x, LEVELS[kind]))


def fade(x, in_s=0.005, out_s=0.005, sr=SR):
    x = np.array(x, dtype=np.float64)
    ni, no = min(len(x), secs(in_s, sr)), min(len(x), secs(out_s, sr))
    if ni > 0:
        x[:ni] *= np.linspace(0, 1, ni)
    if no > 0:
        x[-no:] *= np.linspace(1, 0, no)
    return x


def loop_crossfade(x, xfade_s, sr=SR):
    """Makes x loop seamlessly: overlaps its tail onto its head with an equal-power crossfade.

    The result is shorter by the crossfade length.
    """
    n = secs(xfade_s, sr)
    n = min(n, len(x) // 2)
    head, body, tail = x[:n], x[n:-n] if n > 0 else x, x[-n:]
    t = np.linspace(0, 1, n)
    mixed = tail * np.cos(t * np.pi / 2) + head * np.sin(t * np.pi / 2)
    return np.concatenate([mixed, body])


def modes(freqs, t60s, amps, n, sr=SR, rng=None):
    """Sum of damped sines (for metal, wood, bells)."""
    out = np.zeros(n)
    t = t_axis(n, sr)
    for i, f in enumerate(freqs):
        t60 = t60s[i] if hasattr(t60s, "__len__") else t60s
        a = amps[i] if hasattr(amps, "__len__") else amps
        ph = rng.uniform(0, 2 * np.pi) if rng is not None else 0.0
        out += a * np.sin(2 * np.pi * f * t + ph) * np.exp(-6.9078 * t / t60)
    return out


def place(dst, src, at_s, sr=SR, gain=1.0):
    """Adds src into dst starting at at_s seconds (clipped to dst's length)."""
    i = secs(at_s, sr) if at_s > 0 else 0
    j = min(len(dst), i + len(src))
    if j > i:
        dst[i:j] += src[: j - i] * gain
    return dst


def grains(n, count, span_s, grain_s, rng, lo=500, hi=5000, sr=SR, t0=0.0):
    """count short band-passed noise grains placed at random inside span_s seconds."""
    out = np.zeros(n)
    g = secs(grain_s, sr)
    for _ in range(count):
        at = t0 + rng.uniform(0, span_s)
        piece = noise(g, rng) * np.hanning(g) * rng.uniform(0.3, 1.0)
        place(out, piece, at, sr)
    return bandpass(out, lo, hi, sr)


def resample(x, factor):
    """Plays x 'factor' times faster (pitch up) by linear interpolation."""
    n = int(len(x) / factor)
    pos = np.arange(n) * factor
    return np.interp(pos, np.arange(len(x)), x)


# ------------------------------------------------------------------ previews

def preview_all(paths, out, gap_s=0.4):
    parts = []
    for p in paths:
        x, sr = read_wav(p)
        if x.ndim > 1:
            x = x.mean(axis=1)
        parts.append(x)
        parts.append(np.zeros(secs(gap_s)))
    write_wav(out, np.concatenate(parts) if parts else np.zeros(1))


def preview_sheet(paths, out_png, width=640, row_h=72):
    """One row per file: name, waveform and a small spectrogram, drawn with Pillow."""
    from PIL import Image, ImageDraw

    rows = max(1, len(paths))
    img = Image.new("RGB", (width, rows * row_h), (24, 24, 28))
    d = ImageDraw.Draw(img)
    for r, p in enumerate(paths):
        x, sr = read_wav(p)
        if x.ndim > 1:
            x = x.mean(axis=1)
        y0 = r * row_h
        d.text((4, y0 + 2), os.path.basename(p), fill=(220, 220, 220))
        wave_w = width // 2 - 8
        if len(x) > 0:
            chunks = np.array_split(np.abs(x), wave_w)
            mid = y0 + row_h // 2 + 6
            for i, c in enumerate(chunks):
                a = float(np.max(c)) if len(c) else 0.0
                h = int(a * (row_h / 2 - 10))
                d.line([(4 + i, mid - h), (4 + i, mid + h)], fill=(110, 190, 255))
        # spectrogram
        sx0 = width // 2
        sw, sh = width // 2 - 4, row_h - 16
        win = 1024
        hop = max(1, (len(x) - win) // sw) if len(x) > win else 1
        spec_img = Image.new("L", (sw, sh))
        px = spec_img.load()
        for i in range(sw):
            seg = x[i * hop: i * hop + win]
            if len(seg) < win:
                seg = np.pad(seg, (0, win - len(seg)))
            mag = np.abs(np.fft.rfft(seg * np.hanning(win)))
            db = 20 * np.log10(mag + 1e-6)
            # log frequency rows, 30 Hz .. 16 kHz
            for j in range(sh):
                f = 30 * (16000 / 30) ** (1 - j / (sh - 1))
                k = min(len(db) - 1, int(f / (sr / win)))
                v = int(np.clip((db[k] + 20) * 3, 0, 255))
                px[i, j] = v
        img.paste(Image.merge("RGB", (spec_img, spec_img.point(lambda v: v // 2), spec_img.point(lambda v: 255 - v // 2))),
                  (sx0, y0 + 14))
    img.save(out_png)


def finish(outdir, written):
    """Writes preview_all.wav and preview_sheet.png for the files written by a script."""
    written = sorted(written)
    preview_all(written, os.path.join(outdir, "preview_all.wav"))
    preview_sheet(written, os.path.join(outdir, "preview_sheet.png"))
    print(f"wrote {len(written)} files to {outdir}")
