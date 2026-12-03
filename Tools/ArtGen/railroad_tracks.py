"""Generates the railroad track textures (16x16 tileable VoxelProp_*) and 24x24 toolbar icons (Icon_*),
in the same pixel style as the placeable textures and the existing toolbar icons.
Usage: python gen.py <texture_out_dir> <icon_out_dir>"""
import math
import sys
import numpy as np
from PIL import Image

N = 16
TEX_OUT, ICON_OUT = sys.argv[1], sys.argv[2]


def hexes(*h):
    return [tuple(int(x[i:i + 2], 16) for i in (1, 3, 5)) for x in h]


def blur(f, wx=1.0, wy=1.0):
    g = f.copy()
    g += wx * (np.roll(f, 1, 1) + np.roll(f, -1, 1))
    g += wy * (np.roll(f, 1, 0) + np.roll(f, -1, 0))
    return g / (1 + 2 * wx + 2 * wy)


def quantize(f, weights):
    order = np.argsort(f, axis=None)
    idx = np.zeros(f.size, dtype=int)
    cum = np.cumsum(np.array(weights, float) / sum(weights)) * f.size
    start = 0
    for i, end in enumerate(np.round(cum).astype(int)):
        idx[order[start:end]] = i
        start = end
    return idx.reshape(f.shape)


def img(idx, pal):
    return Image.fromarray(np.array(pal, dtype=np.uint8)[idx], "RGB")


# ---------------------------------------------------------------- textures

def ballast(seed):
    """Gravel: small stones (Voronoi cells on a wrapping grid), lit from the top-left, dark gaps between."""
    pal = hexes("#3c3a38", "#4e4b47", "#5d5954", "#6b6660", "#78726b", "#857e76", "#938b82", "#a39a8f")
    rng = np.random.default_rng(seed)
    pts = rng.random((22, 2)) * N
    shade = rng.random(22)
    f = np.zeros((N, N))
    for y in range(N):
        for x in range(N):
            d = []
            for (py, px) in pts:
                dy = (y + 0.5 - py + N / 2) % N - N / 2
                dx = (x + 0.5 - px + N / 2) % N - N / 2
                d.append((dy * dy + dx * dx, dy, dx))
            order = sorted(range(len(d)), key=lambda i: d[i][0])
            i0, i1 = order[0], order[1]
            edge = math.sqrt(d[i1][0]) - math.sqrt(d[i0][0])
            _, dy, dx = d[i0]
            light = -(dy + dx) * 0.12  # top-left of each stone is lighter
            f[y, x] = shade[i0] + light - (0.9 if edge < 0.55 else 0.0)
    f += 0.15 * (rng.random((N, N)) - 0.5)
    idx = quantize(f, [10, 10, 14, 18, 20, 14, 9, 5])
    # a few rusty-brown pebbles, like the dirt under a real track bed
    out = img(idx, pal)
    a = np.array(out)
    for c in hexes("#6e5a46", "#7c654d", "#6e5a46"):
        y, x = rng.integers(0, N, 2)
        a[y, x] = c
    return Image.fromarray(a, "RGB")


def sleeper(seed):
    """Weathered creosoted wood with grain running along U (the sleeper's length)."""
    pal = hexes("#241a14", "#2f231b", "#3a2c21", "#453428", "#503c2e", "#5b4535", "#684f3d")
    rng = np.random.default_rng(seed)
    row = rng.random(N)
    row = (row + np.roll(row, 1) * 0.5) / 1.5
    f = row[:, None] + 0.9 * blur(rng.random((N, N)), wx=2.5, wy=0.1) - 0.45
    idx = quantize(f, [6, 12, 20, 24, 18, 12, 8])
    for _ in range(4):  # horizontal cracks
        y, x = rng.integers(0, N, 2)
        for k in range(rng.integers(3, 7)):
            idx[y, (x + k) % N] = 0
    return img(idx, pal)


def rail(seed):
    """Steel. Rows 0-3 (shown on the rail's sides) are dark weathered steel with rust,
    rows 4-15 (shown on top, the railhead) are bright polished steel. Streaks run along U."""
    side = hexes("#3e3a38", "#4a4442", "#55504c", "#5f5955")
    head = hexes("#8a8e96", "#979ba3", "#a3a8b0", "#b0b5bc", "#bfc3c9")
    rust = hexes("#6a3f26", "#7b4b2c")
    rng = np.random.default_rng(seed)
    a = np.zeros((N, N, 3), np.uint8)
    streak = blur(rng.random((1, N)), wx=1.0, wy=0)[0]
    for y in range(N):
        for x in range(N):
            v = streak[x] + 0.3 * rng.random()
            if y < 4:  # image row y counted from the bottom (v = 0)
                pal = side
            else:
                pal = head
            i = min(len(pal) - 1, int(v / 1.3 * len(pal)))
            a[N - 1 - y, x] = pal[i]
    for _ in range(4):
        y, x = rng.integers(0, 4), rng.integers(0, N)
        a[N - 1 - y, x] = rust[rng.integers(0, 2)]
    return Image.fromarray(a, "RGB")


# ---------------------------------------------------------------- structure textures

def steel(seed):
    """Blue-grey plate steel for bridge girders and masts: a plate seam every 8 rows with a row of rivets
    along it every 4 texels (a light pixel with a dark one below it)."""
    pal = hexes("#2f3a45", "#3c4854", "#495664", "#566473", "#647281", "#738291", "#8a9aa8")
    rng = np.random.default_rng(seed)
    f = blur(rng.random((N, N)), wx=2.0, wy=0.6) + 0.25 * (rng.random((N, N)) - 0.5)
    idx = quantize(f, [0.1, 8, 22, 34, 24, 10, 0.1])
    for y in (0, 8):                      # image rows, from the top
        idx[y, :] = 0                     # the seam
        idx[(y - 1) % N, :] = np.minimum(idx[(y - 1) % N, :], 2)
        for x in range(2 if y == 0 else 4, N, 4):
            idx[y + 2, x] = 6
            idx[y + 3, x] = 1
    return img(idx, pal)


def masonry(seed):
    """Cut stone blocks, 8 x 4 texels in running bond, 1-texel darker mortar, each block its own shade."""
    pal = hexes("#484a50", "#5c5e64", "#62646a", "#6e7075", "#7a7c80", "#86888c", "#929497", "#9ea0a3")
    rng = np.random.default_rng(seed)
    idx = np.zeros((N, N), dtype=int)
    grain = rng.random((N, N))
    for row in range(4):
        offset = 4 if row % 2 else 0
        for block in range(2):
            shade = int(rng.integers(3, 7))
            for y in range(row * 4, row * 4 + 4):
                for k in range(8):
                    x = (offset + block * 8 + k) % N
                    if y % 4 == 3 or k == 7:
                        idx[y, x] = 1 if grain[y, x] > 0.25 else 0     # mortar
                        continue
                    s = shade
                    if y % 4 == 0 or k == 0:
                        s += 1                                          # lit top and left edge
                    if grain[y, x] < 0.16:
                        s -= 1
                    elif grain[y, x] > 0.88:
                        s += 1
                    idx[y, x] = min(7, max(2, s))
    return img(idx, pal)


def earth(seed):
    """Packed brown earth like the atlas dirt, with a few lighter pebbles; tileable both ways."""
    pal = hexes("#4a3222", "#573b28", "#64452f", "#715036", "#7d5a3d", "#8a6545", "#97724f")
    rng = np.random.default_rng(seed)
    f = blur(rng.random((N, N))) + 0.9 * (rng.random((N, N)) - 0.5) * 0.35
    idx = quantize(f, [6, 12, 20, 26, 20, 11, 5])
    a = np.array(img(idx, pal))
    pebbles = hexes("#a5896c", "#b49a7e", "#93897c")
    for i in range(6):
        y, x = rng.integers(0, N, 2)
        a[y, x] = pebbles[i % 3]
        a[(y + 1) % N, x] = pal[1]       # its shadow
    return Image.fromarray(a, "RGB")


def mast(seed):
    """Light galvanised steel for the poles of the overhead line: pale grey with faint upright streaks."""
    pal = hexes("#9aa1a6", "#a7aeb3", "#b3babf", "#bec4c8", "#c8cdd1", "#d2d7da", "#dde1e3")
    rng = np.random.default_rng(seed)
    f = blur(rng.random((N, N)), wx=0.1, wy=2.5) + 0.35 * (rng.random((N, N)) - 0.5)
    return img(quantize(f, [4, 10, 20, 30, 20, 11, 5]), pal)


tex = {
    "VoxelProp_Ballast": ballast(7),
    "VoxelProp_Sleeper": sleeper(13),
    "VoxelProp_Rail": rail(29),
    "VoxelProp_Steel": steel(41),
    "VoxelProp_Masonry": masonry(17),
    "VoxelProp_Earth": earth(53),
    "VoxelProp_Mast": mast(61),
}
for name, im in tex.items():
    im.save(f"{TEX_OUT}/{name}.png")

# ---------------------------------------------------------------- icons

S = 24
OUTLINE = (20, 20, 24, 255)
BALLAST = [(92, 88, 84, 255), (112, 106, 100, 255), (134, 126, 118, 255)]
SLEEPER = [(80, 50, 28, 255), (122, 78, 44, 255), (150, 100, 58, 255)]
RAIL_HI = (214, 218, 224, 255)
RAIL_LO = (132, 136, 146, 255)


def track_icon(local, sleeper_pitch=4.0, ballast_half=6.5, sleeper_half=5.5, with_ballast=True):
    """local(px, py) -> (a, s) track coords (across, along) at a pixel centre, or None outside the piece."""
    rng = np.random.default_rng(3)
    a = np.zeros((S, S, 4), np.uint8)
    for y in range(S):
        for x in range(S):
            r = local(x + 0.5, y + 0.5)
            if r is None:
                continue
            u, s = r
            au = abs(u)
            if 2.0 <= au <= 4.0:  # 2 px rails: outer half lit, inner half shaded
                a[y, x] = RAIL_HI if (u < 0) == (au < 3.0) else RAIL_LO
            elif au <= sleeper_half and (s % sleeper_pitch) < 2.0:
                a[y, x] = SLEEPER[1] if (s % sleeper_pitch) < 1.0 else SLEEPER[0]
                if au > sleeper_half - 1.0 and (s % sleeper_pitch) < 1.0:
                    a[y, x] = SLEEPER[2]
            elif with_ballast and au <= ballast_half:
                a[y, x] = BALLAST[rng.integers(0, 3)]
    return outline(a)


def outline(a):
    filled = a[:, :, 3] > 0
    out = a.copy()
    for y in range(S):
        for x in range(S):
            if filled[y, x]:
                continue
            for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                yy, xx = y + dy, x + dx
                if 0 <= yy < S and 0 <= xx < S and filled[yy, xx]:
                    out[y, x] = OUTLINE
                    break
    return Image.fromarray(out, "RGBA")


def straight(y0, y1):
    return lambda px, py: (px - 12.0, y1 - py) if y0 <= py <= y1 and abs(px - 12.0) <= 6.5 else None


def curve(cx, cy, R, th0=0.0, th1=90.0):
    def f(px, py):
        dx, dy = px - cx, cy - py
        r = math.hypot(dx, dy)
        if abs(r - R) > 6.5:
            return None
        th = math.degrees(math.atan2(dy, -dx))  # 0 = pointing left of the centre, 90 = up
        if not th0 <= th <= th1:
            return None
        return r - R, math.radians(th) * R
    return f


def perspective_rail():
    """Toolbar button: a track running away from the viewer (rails converge towards the top)."""
    a = np.zeros((S, S, 4), np.uint8)
    top, bot = 2, 21
    sleepers = [(3, 1), (6, 1), (10, 2), (15, 2), (20, 2)]  # (row, thickness)
    for y in range(top, bot + 1):
        t = (y - top) / (bot - top)
        w = 2.5 + 6.0 * t  # rail centre offset from the middle
        rw = 1.0 if t < 0.5 else 2.0
        for x in range(S):
            u = x + 0.5 - 12.0
            au = abs(u)
            on_rail = w - rw / 2 - 0.5 <= au <= w + rw / 2 + 0.5 - (0 if rw > 1 else 1)
            on_sleeper = any(r <= y < r + th for r, th in sleepers) and au <= w + 1.5 + t * 1.5
            if on_rail:
                a[y, x] = RAIL_HI if (au < w) else RAIL_LO
            elif on_sleeper:
                a[y, x] = SLEEPER[1] if au < w + 0.5 + t else SLEEPER[0]
    return outline(a)


def rgba(h):
    return hexes(h)[0] + (255,)


def ramp_icon():
    """A short track seen from the side, rising from bottom left to top right over an earth wedge."""
    a = np.zeros((S, S, 4), np.uint8)
    earth_dark, earth_mid, earth_light = rgba("#573b28"), rgba("#715036"), rgba("#8a6545")
    for x in range(1, 23):
        top = int(round(17 - (x - 1) * 10 / 21))          # top of the earth
        for y in range(top, 22):
            a[y, x] = earth_light if y == top else earth_dark if (x * 3 + y * 5) % 11 < 3 else earth_mid
        a[top - 1, x] = BALLAST[(x * 7) % 3]
        if x % 4 in (1, 2):
            a[top - 2, x] = SLEEPER[1] if x % 4 == 1 else SLEEPER[0]
        else:
            a[top - 2, x] = BALLAST[1]
        a[top - 4, x] = RAIL_HI
        a[top - 3, x] = RAIL_LO
    return outline(a)


def snap_icon():
    """A red horseshoe magnet with steel tips, pulling at a track end."""
    a = np.zeros((S, S, 4), np.uint8)
    red_light, red, red_dark = rgba("#ef6a55"), rgba("#cc3b2c"), rgba("#8f241b")
    cx, cy = 14.5, 8.5
    for y in range(S):
        for x in range(S):
            dx, dy = x + 0.5 - cx, y + 0.5 - cy
            r = math.hypot(dx, dy)
            arc = dy <= 0 and 3.0 <= r <= 7.0
            legs = 0 < dy <= 7 and 3.0 <= abs(dx) <= 7.0
            if not (arc or legs):
                continue
            if legs and dy > 4:
                a[y, x] = RAIL_HI if dx < 0 and abs(dx) > 5 or dx > 0 and abs(dx) < 5 else RAIL_LO
            else:
                edge = r if arc else abs(dx)
                a[y, x] = red_light if edge > 5.8 and dx < 0 else red_dark if edge < 4.2 else red
    # the track end, below left
    for x in range(1, 13):
        a[19, x] = RAIL_HI
        a[20, x] = RAIL_LO
        if x % 4 in (1, 2):
            for y in (21, 22):
                a[y, x] = SLEEPER[1] if x % 4 == 1 else SLEEPER[0]
        else:
            a[21, x] = BALLAST[x % 3]
    return outline(a)


def electric_icon():
    """A yellow lightning bolt beside a small mast with its arm."""
    a = np.zeros((S, S, 4), np.uint8)
    pole_light, pole = rgba("#8a9aa8"), rgba("#566473")
    for y in range(2, 22):                       # mast
        a[y, 18] = pole_light
        a[y, 19] = pole
    for x in range(9, 18):                       # arm, with the bracket down to the wire
        a[4, x] = pole_light
    for y in range(5, 8):
        a[y, 10] = pole
    for x in range(7, 14):                       # the contact wire's end
        a[8, x] = rgba("#c9773e")
    for y in range(21, 23):
        for x in range(16, 22):
            a[y, x] = BALLAST[(x + y) % 3]
    bright, yellow, amber = rgba("#fff1a0"), rgba("#ffd531"), rgba("#d99a10")
    rows = {9: (7, 11), 10: (6, 10), 11: (6, 9), 12: (5, 9), 13: (4, 12), 14: (6, 11),
            15: (6, 9), 16: (5, 8), 17: (5, 7), 18: (4, 6), 19: (4, 5), 20: (3, 4)}
    for y, (x0, x1) in rows.items():
        for x in range(x0, x1 + 1):
            a[y, x] = bright if x == x0 else amber if x == x1 else yellow
    return outline(a)


def path_part(points):
    """A track along a polyline of pixel points: local(px, py) -> (across, along) near it, else None."""
    pts = np.array(points, float)
    seg = np.diff(pts, axis=0)
    lengths = np.hypot(seg[:, 0], seg[:, 1])
    start = np.concatenate([[0.0], np.cumsum(lengths)])

    def f(px, py):
        best = None
        for i in range(len(seg)):
            d = seg[i] / lengths[i]
            rel = np.array([px, py]) - pts[i]
            t = min(max(rel @ d, 0.0), lengths[i])
            foot = pts[i] + d * t
            dist = math.hypot(px - foot[0], py - foot[1])
            if best is None or dist < best[0]:
                across = d[0] * rel[1] - d[1] * rel[0]
                best = (dist, across, start[i] + t)
        if best is None or best[0] > 4.0:
            return None
        return best[1], best[2]
    return f


def thin_tracks_icon(parts):
    """Several narrow tracks (8 px wide) in one icon: rails over sleepers over ballast, then the outline."""
    rng = np.random.default_rng(5)
    a = np.zeros((S, S, 4), np.uint8)
    for y in range(S):
        for x in range(S):
            layer, colour = 0, None
            for part in parts:
                r = part(x + 0.5, y + 0.5)
                if r is None:
                    continue
                u, s_ = r
                au = abs(u)
                if 1.5 <= au <= 2.5:
                    if layer < 3:
                        layer, colour = 3, RAIL_HI
                elif au <= 3.5 and (s_ % 4.0) < 1.5:
                    if layer < 2:
                        layer, colour = 2, SLEEPER[1] if au < 3.0 else SLEEPER[0]
                elif au <= 4.0 and layer < 1:
                    layer, colour = 1, BALLAST[rng.integers(0, 2)]
            if colour is not None:
                a[y, x] = colour
    return outline(a)


def s_bend(x0, x1, n=24):
    return [(x0 + (x1 - x0) * (1 - math.cos(math.pi * i / n)) / 2, 24 - 24 * i / n) for i in range(n + 1)]


def arc(cx, cy, r, a0, a1, n=24):
    return [(cx + r * math.cos(math.radians(a0 + (a1 - a0) * i / n)),
             cy - r * math.sin(math.radians(a0 + (a1 - a0) * i / n))) for i in range(n + 1)]


def vertical(x):
    return [(x, 24.0), (x, 0.0)]


def mirrored(im):
    return im.transpose(Image.FLIP_LEFT_RIGHT)


def semaphore_icon(one_way=False):
    """A semaphore: grey mast on a stone base, a red arm with a white band raised to clear, and a lamp."""
    a = np.zeros((S, S, 4), np.uint8)
    pole_light, pole = rgba("#9aa6b2"), rgba("#5f6b78")
    stone = [rgba("#6b6d73"), rgba("#85878d")]
    red, red_dark, white = rgba("#d8382c"), rgba("#9a2219"), rgba("#f0eee6")
    for y in range(3, 21):                      # mast
        a[y, 9] = pole_light
        a[y, 10] = pole
    a[2, 9] = a[2, 10] = OUTLINE
    for y in range(20, 23):                     # base
        for x in range(7, 13):
            a[y, x] = stone[(x + y) % 2]
    # the arm, raised 45 degrees from the mast to the upper right
    for i in range(10):
        x, y = 11 + i, 6 - i // 2 - (i % 2)
        for dy in (0, 1):
            if 0 <= y + dy < S and x < S:
                a[y + dy, x] = white if i in (7, ) else (red if dy == 0 else red_dark)
    a[7, 8] = rgba("#4cff6a")                   # green lamp at the spectacle
    a[8, 8] = rgba("#26272b")
    if one_way:                                 # a white arrow pointing left on the mast
        for x in range(2, 9):
            a[13, x] = white
        for d in (1, 2):
            a[13 - d, 2 + d] = white
            a[13 + d, 2 + d] = white
    return outline(a)


def map_icon():
    """A folded paper map with two coloured line routes and stop dots."""
    a = np.zeros((S, S, 4), np.uint8)
    paper = [rgba("#efe6cf"), rgba("#ddd2b6"), rgba("#cfc3a5")]
    for y in range(3, 21):
        for x in range(2, 22):
            panel = (x - 2) // 7
            a[y, x] = paper[panel % 2] if (x - 2) % 7 else paper[2]
    blue, red, dot = rgba("#3f7fe6"), rgba("#e04a3a"), rgba("#26272b")
    for x in range(4, 20):
        y = 8 + int(round(3 * math.sin((x - 4) / 15 * math.pi)))
        a[y, x] = blue
        a[y + 1, x] = blue
    for y in range(5, 19):
        a[y, 14] = red
        a[y, 15] = red
    for (x, y) in ((5, 8), (18, 8), (14, 6), (14, 17)):
        a[y, x] = dot
        a[y + 1, x] = dot
    return outline(a)


switch_icon = thin_tracks_icon([path_part(vertical(7.5)), path_part(s_bend(7.5, 16.5))])
junction_icon = thin_tracks_icon([path_part(vertical(7.5)), path_part(arc(24.0, 24.0, 16.5, 180.0, 90.0))])
crossing_icon = thin_tracks_icon([path_part(vertical(12.5)), path_part([(0.0, 12.5), (24.0, 12.5)])])
crossover_icon = thin_tracks_icon([path_part(vertical(7.5)), path_part(vertical(16.5)), path_part(s_bend(7.5, 16.5))])
scissors_icon = thin_tracks_icon([path_part(vertical(7.5)), path_part(vertical(16.5)), path_part(s_bend(7.5, 16.5)),
                                  path_part(s_bend(16.5, 7.5))])

icons = {
    "Icon_Signal": semaphore_icon(),
    "Icon_SignalOneWay": semaphore_icon(True),
    "Icon_Map": map_icon(),
    "Icon_Track_Switch": switch_icon,
    "Icon_Track_Switch_L": mirrored(switch_icon),
    "Icon_Track_Junction": junction_icon,
    "Icon_Track_Junction_L": mirrored(junction_icon),
    "Icon_Track_Crossing": crossing_icon,
    "Icon_Track_Crossover": crossover_icon,
    "Icon_Track_Crossover_L": mirrored(crossover_icon),
    "Icon_Track_Scissors": scissors_icon,
    "Icon_Track_Ramp": ramp_icon(),
    "Icon_Snap": snap_icon(),
    "Icon_Electric": electric_icon(),
    "Icon_Rail": perspective_rail(),
    "Icon_Track_Straight": track_icon(straight(7.0, 17.0)),
    "Icon_Track_Long": track_icon(straight(1.0, 23.0)),
    "Icon_Track_Curve": track_icon(curve(22.0, 22.0, 13.5)),
}
for name, im in icons.items():
    im.save(f"{ICON_OUT}/{name}.png")

# preview sheet
items = [im.convert("RGBA") for im in icons.values()]
sheet = Image.new("RGBA", (len(items) * 28 + len(tex) * 36, 36), (46, 50, 58, 255))
for i, im in enumerate(items):
    sheet.paste(im, (i * 28 + 2, 6), im)
for j, t in enumerate(tex.values()):
    for dy in (0, 16):
        for dx in (0, 16):
            sheet.paste(t.convert("RGBA"), (len(items) * 28 + j * 36 + 2 + dx, 2 + dy))
sheet.resize((sheet.width * 6, sheet.height * 6), Image.NEAREST).save(f"{ICON_OUT}/../preview_sheet.png")
