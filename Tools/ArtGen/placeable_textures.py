"""Generates 16x16 tileable pixel-art textures for the sample placeables, matching VoxelAtlas.png:
16 px per voxel, 6-8 shade ramps, 1-2 px clusters, a few rare accent pixels, no anti-aliasing."""
import sys
import numpy as np
from PIL import Image

N = 16
OUT = sys.argv[1]


def hexes(*h):
    return [tuple(int(x[i:i + 2], 16) for i in (1, 3, 5)) for x in h]


def blur(f, wx=1.0, wy=1.0):
    """Wrap-around 3x3 blur (keeps the tile seamless)."""
    g = f.copy()
    g += wx * (np.roll(f, 1, 1) + np.roll(f, -1, 1))
    g += wy * (np.roll(f, 1, 0) + np.roll(f, -1, 0))
    return g / (1 + 2 * wx + 2 * wy)


def quantize(f, palette, weights):
    """Map a field to palette indices by rank, so each shade gets its share of pixels (like the atlas)."""
    order = np.argsort(f, axis=None)
    idx = np.zeros(N * N, dtype=int)
    cum = np.cumsum(np.array(weights, float) / sum(weights)) * N * N
    start = 0
    for i, end in enumerate(np.round(cum).astype(int)):
        idx[order[start:end]] = i
        start = end
    return idx.reshape(N, N)


def to_img(idx, palette, accents=()):
    a = np.array(palette, dtype=np.uint8)[idx]
    for (y, x), c in accents:
        a[y % N, x % N] = c
    return Image.fromarray(a, "RGB")


def noise(rng, blur_pass=1, wx=1.0, wy=1.0, detail=0.6):
    f = rng.random((N, N))
    for _ in range(blur_pass):
        f = blur(f, wx, wy)
    return f + detail * (rng.random((N, N)) - 0.5) * f.std()


def leaves(seed, pal, weights, holes=10, accents=()):
    rng = np.random.default_rng(seed)
    f = noise(rng, 1, detail=1.2)
    # leaf clumps: lighter blobs with a darker pixel underneath (light from above)
    for _ in range(9):
        y, x = rng.integers(0, N, 2)
        f[y, x] += 0.35
        f[(y + 1) % N, x] -= 0.25
    idx = quantize(f, pal, weights)
    # dark gaps between leaves
    for _ in range(holes):
        y, x = rng.integers(0, N, 2)
        idx[y, x] = 0
    acc = []
    for c in accents:
        y, x = rng.integers(0, N, 2)
        acc.append(((y, x), c))
    return to_img(idx, pal, acc)


def bark(seed):
    pal = hexes("#3a2618", "#47301f", "#543a28", "#61442f", "#6c4b33", "#79553a", "#866043")
    rng = np.random.default_rng(seed)
    col = rng.random(N)
    col = (col + np.roll(col, 1) * 0.5) / 1.5
    f = col[None, :] + 0.9 * blur(rng.random((N, N)), wx=0.1, wy=2.5) - 0.45
    idx = quantize(f, pal, [6, 12, 20, 24, 18, 12, 8])
    # vertical cracks
    for _ in range(4):
        x = rng.integers(0, N)
        y = rng.integers(0, N)
        for k in range(rng.integers(3, 7)):
            idx[(y + k) % N, x] = 0
    return to_img(idx, pal)


def stone(seed):
    # same ramp as the atlas rock tile, plus a little moss on top
    pal = hexes("#484a50", "#5c5e64", "#62646a", "#6e7075", "#7a7c80", "#86888c", "#929497", "#9ea0a3")
    rng = np.random.default_rng(seed)
    f = noise(rng, 2, detail=1.0)
    idx = quantize(f, pal, [5, 12, 14, 18, 22, 14, 10, 5])
    # a few cracks: short diagonal dark runs with a light edge
    for _ in range(3):
        y, x = rng.integers(0, N, 2)
        dx = rng.choice([-1, 1])
        for k in range(rng.integers(3, 5)):
            idx[(y + k) % N, (x + k * dx // 2) % N] = 0
            idx[(y + k) % N, (x + k * dx // 2 + dx) % N] = 6
    moss = hexes("#4b7a44", "#5e8f4c")
    acc = [((rng.integers(0, N), rng.integers(0, N)), moss[i % 2]) for i in range(5)]
    return to_img(idx, pal, acc)


tex = {
    # tree crown: a touch yellower/deeper than the grass tile so trees read against it
    "VoxelProp_Leaves": leaves(11, hexes("#1b4526", "#24582c", "#2d6a33", "#377d3a", "#438f42", "#52a04a", "#66b356"),
                               [6, 14, 22, 24, 18, 11, 5]),
    # pine: cold blue-green, darker
    "VoxelProp_PineNeedles": leaves(23, hexes("#122f24", "#18402d", "#1e4f35", "#245e3d", "#2c6d46", "#367c50", "#448d5c"),
                                    [7, 16, 24, 22, 16, 10, 5], holes=12),
    # bush: lighter, with a few red berries (like the grass tile's yellow flowers)
    "VoxelProp_BushLeaves": leaves(37, hexes("#2e5f2a", "#3a7433", "#47883c", "#539a44", "#62aa4c", "#74b958", "#88c866"),
                                   [5, 12, 20, 24, 20, 12, 7], holes=6, accents=hexes("#c8443c", "#c8443c", "#e05a48")),
    "VoxelProp_Bark": bark(5),
    "VoxelProp_Stone": stone(3),
}

for name, im in tex.items():
    im.save(f"{OUT}/{name}.png")

# preview: atlas tiles + new textures side by side, 2x2 tiled to check seams
atlas = Image.open(sys.argv[2]).convert("RGB").resize((64, 16), Image.NEAREST) if len(sys.argv) > 2 else None
tiles = [atlas.crop((i * 16, 0, i * 16 + 16, 16)) for i in range(4)] if atlas else []
items = tiles + list(tex.values())
sheet = Image.new("RGB", (len(items) * 36, 34), (30, 30, 30))
for i, t in enumerate(items):
    for dy in (0, 16):
        for dx in (0, 16):
            sheet.paste(t, (i * 36 + 1 + dx, 1 + dy))
sheet.resize((sheet.width * 6, sheet.height * 6), Image.NEAREST).save(f"{OUT}/../preview_sheet.png")
