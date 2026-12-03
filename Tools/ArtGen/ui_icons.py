"""Small UI art: the brush size icons (Icon_Minus, Icon_Plus, 24x24) and the up/down cursor (Cursor_UpDown, 32x32).

Run: python Tools/ArtGen/ui_icons.py <dir>   (writes <dir>/Icon_Minus.png, Icon_Plus.png, Cursor_UpDown.png)
"""
import sys
import os
import numpy as np
from PIL import Image

WHITE = (240, 240, 240, 255)
OUTLINE = (20, 20, 24, 255)


def outline(a):
    h, w = a.shape[:2]
    filled = a[:, :, 3] > 0
    out = a.copy()
    for y in range(h):
        for x in range(w):
            if filled[y, x]:
                continue
            for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                yy, xx = y + dy, x + dx
                if 0 <= yy < h and 0 <= xx < w and filled[yy, xx]:
                    out[y, x] = OUTLINE
                    break
    return Image.fromarray(out, "RGBA")


def sign(plus):
    a = np.zeros((24, 24, 4), np.uint8)
    a[10:14, 5:19] = WHITE            # horizontal bar: 14 long, 4 wide
    if plus:
        a[5:19, 10:14] = WHITE        # vertical bar
    return outline(a)


def cursor_updown():
    a = np.zeros((32, 32, 4), np.uint8)
    a[7:25, 14:18] = WHITE            # shaft, x 14-17
    for i in range(7):                # arrow heads: triangles 7 rows high
        half = i + 1
        a[3 + i, 16 - half - 1:16 + half + 1] = WHITE        # top head, grows downward
        a[28 - i, 16 - half - 1:16 + half + 1] = WHITE       # bottom head, grows upward
    return outline(a)


def main(out):
    os.makedirs(out, exist_ok=True)
    sign(False).save(os.path.join(out, "Icon_Minus.png"))
    sign(True).save(os.path.join(out, "Icon_Plus.png"))
    cursor_updown().save(os.path.join(out, "Cursor_UpDown.png"))


if __name__ == "__main__":
    main(sys.argv[1])
