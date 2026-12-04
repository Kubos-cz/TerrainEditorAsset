"""Levels downloaded recordings so they can replace the generated stand-ins.

    python Tools/AudioGen/process_sources.py Tools/AudioGen/sources <outdir>

For each sources/<group>/<TargetName>.<ext> it writes <outdir>/<TargetName>.wav: decoded (ffmpeg for MP3, FLAC
and OGG if it is on PATH, else WAV only), leading and trailing silence below -50 dBFS trimmed, mono for effects
(Amb_ and Music_ keep stereo), 44.1 kHz, levelled to the target of its prefix (dsp.LEVELS), peak-limited to
-1 dBFS, Loop_ files made seamless (0.3 s crossfade) and one-shots given 5 ms fades. Also writes
preview_all.wav. A file without a line in sources/CREDITS.md (name, URL, author, licence) is refused.

Copy the results into Assets/Audio/<Group>/ over the stand-ins and run Tools > Voxel Terrain > Create Sound Bank.
Music: with ffmpeg the tracks are levelled to about -16 LUFS (loudnorm) and written as WAV; without it, copy the
MP3s straight into Assets/Audio/Music/ and set each track's gain in the playlist by ear.
"""
import os
import shutil
import subprocess
import sys
import tempfile

import numpy as np

import dsp

SR = 44100


def level_kind(name):
    if name.startswith("UI_"):
        return "ui"
    if name.startswith("Loop_"):
        return "loop"
    if name.startswith("Sfx_Crash_Impact") or name.startswith("Sfx_Crash_Crush"):
        return "crash"
    if name.startswith("Sfx_Place") or name.startswith("Sfx_Remove"):
        return "placement"
    if name.startswith("Amb_Bird") or name.startswith("Amb_Splash") or name.startswith("Amb_Gust"):
        return "spot"
    if name.startswith("Amb_"):
        return "bed"
    return "oneshot"


def credited(credits_text, file_name):
    return file_name in credits_text


def decode(path, ffmpeg, music=False):
    ext = os.path.splitext(path)[1].lower()
    if ext == ".wav" and not (music and ffmpeg):
        x, sr = dsp.read_wav(path)
        return x, sr
    if not ffmpeg:
        raise RuntimeError(f"{os.path.basename(path)}: needs ffmpeg (not on PATH); convert it to WAV first")
    tmp = os.path.join(tempfile.mkdtemp(), "out.wav")
    args = [ffmpeg, "-y", "-loglevel", "error", "-i", path]
    if music:
        args += ["-af", "loudnorm=I=-16:TP=-1.5:LRA=11"]
    args += ["-ar", str(SR), "-c:a", "pcm_s16le", tmp]
    subprocess.run(args, check=True)
    x, sr = dsp.read_wav(tmp)
    shutil.rmtree(os.path.dirname(tmp), ignore_errors=True)
    return x, sr


def resample_to(x, sr):
    if sr == SR:
        return x
    n = int(len(x) * SR / sr)
    pos = np.arange(n) * (sr / SR)
    if x.ndim == 1:
        return np.interp(pos, np.arange(len(x)), x)
    return np.stack([np.interp(pos, np.arange(len(x)), x[:, c]) for c in range(x.shape[1])], axis=1)


def trim(x, db=-50.0):
    mono = np.abs(x if x.ndim == 1 else x.mean(axis=1))
    above = np.where(mono > 10 ** (db / 20))[0]
    if len(above) == 0:
        return x
    return x[above[0]: above[-1] + 1]


def process(path, ffmpeg):
    name = os.path.splitext(os.path.basename(path))[0]
    music = name.startswith("Music_")
    x, sr = decode(path, ffmpeg, music)
    x = resample_to(x, sr)
    keep_stereo = name.startswith("Amb_") or music
    if x.ndim > 1 and not keep_stereo:
        x = x.mean(axis=1)
    x = trim(x)
    if not music:
        if x.ndim == 1:
            x = dsp.level(x, level_kind(name))
        else:
            x = dsp.peak_limit(dsp.normalize_rms(x, dsp.LEVELS[level_kind(name)]))
    if name.startswith("Loop_") and x.ndim == 1:
        x = dsp.loop_crossfade(x, 0.3)
    elif x.ndim == 1:
        x = dsp.fade(x, 0.005, 0.005)
    if music:
        n = min(len(x), int(2.0 * SR))
        ramp = np.linspace(1, 0, n)
        x[-n:] = x[-n:] * (ramp if x.ndim == 1 else ramp[:, None])
    return name, x


def main(src, outdir):
    ffmpeg = shutil.which("ffmpeg")
    credits_path = os.path.join(src, "CREDITS.md")
    credits_text = open(credits_path, encoding="utf-8").read() if os.path.exists(credits_path) else ""
    os.makedirs(outdir, exist_ok=True)
    written, refused = [], []
    for root, _, files in os.walk(src):
        for f in sorted(files):
            if f.startswith(".") or f.lower().endswith(".md"):
                continue
            path = os.path.join(root, f)
            if not credited(credits_text, f):
                refused.append(f"{f}: no line in sources/CREDITS.md")
                continue
            try:
                name, x = process(path, ffmpeg)
            except Exception as e:  # noqa: BLE001 - report and go on
                refused.append(str(e))
                continue
            out = os.path.join(outdir, name + ".wav")
            dsp.write_wav(out, x)
            written.append(out)
    if written:
        dsp.preview_all(written, os.path.join(outdir, "preview_all.wav"))
    print(f"wrote {len(written)} files to {outdir} (ffmpeg: {'yes' if ffmpeg else 'no'})")
    for r in refused:
        print("refused:", r)


if __name__ == "__main__":
    if len(sys.argv) < 3:
        print(__doc__)
        sys.exit(1)
    main(sys.argv[1], sys.argv[2])
