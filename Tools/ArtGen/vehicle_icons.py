"""Generates the 24x24 vehicle icons (Icon_Engine_*, Icon_Wagon_*): each vehicle from the side, facing right, in the
colours of its voxel model, with the toolbar icons' 1 pixel dark outline.
Usage: python vehicle_icons.py <icon_out_dir>"""
import os
import sys
from PIL import Image

S = 24
OUTLINE = (20, 20, 24, 255)


def c(h):
    return (int(h[1:3], 16), int(h[3:5], 16), int(h[5:7], 16), 255)


# Mid and light shades of the ramps in VoxelSampleEngines and VoxelVehicleParts.
ORANGE, ORANGE_D = c("#d86226"), c("#ad451e")
BLACK, BLACK_L = c("#2d2c31"), c("#4b494f")
YELLOW = c("#e4c234")
WHEEL, HUB = c("#8a8e96"), c("#d0d4da")
GLASS = c("#96c8e6")
LAMP = c("#fff2c0")
STAINLESS, STAINLESS_L, STAINLESS_D = c("#b9c0c7"), c("#dde2e6"), c("#9299a1")
NAVY = c("#263d76")
RED, RED_L = c("#c23032"), c("#e05046")
GREEN, GREEN_D = c("#28563e"), c("#1a3b2a")
CREAM = c("#e0d3a8")
SLATE, SLATE_L, SLATE_D = c("#656b74"), c("#828a93"), c("#4c5159")
COAL, COAL_L = c("#1c1c21"), c("#565968")
WHITE, WHITE_L, WHITE_D = c("#dcdeda"), c("#f3f3ee"), c("#babdbd")
BOXCAR, BOXCAR_D = c("#7a3423"), c("#5a251a")
WOOD = c("#79553a")
LOCO, LOCO_L, LOCO_D = c("#1d5538"), c("#2f744e"), c("#123b27")
BRASS = c("#c89e44")


class Icon:
    def __init__(self):
        self.px = {}

    def rect(self, x0, y0, x1, y1, colour):
        """Fills columns x0..x1 and rows y0..y1, both ends included."""
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                self.px[(x, y)] = colour

    def dot(self, x, y, colour):
        self.px[(x, y)] = colour

    def trucks(self, y, axles=2):
        """Two trucks under a floor ending at row y - 1: a dark frame over grey wheels."""
        width = 6 if axles == 2 else 8
        for x0 in (2, 22 - width):
            self.rect(x0, y, x0 + width - 1, y, BLACK_L)
            for i in range(axles):
                x = x0 + i * (4 if axles == 2 else 3)
                self.rect(x, y + 1, x + 1, y + 2, WHEEL)
                self.dot(x, y + 1, HUB)

    def image(self):
        out = Image.new("RGBA", (S, S), (0, 0, 0, 0))
        for (x, y), colour in self.px.items():
            out.putpixel((x, y), colour)
        for y in range(S):
            for x in range(S):
                if (x, y) in self.px:
                    continue
                if any((x + dx, y + dy) in self.px for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1))):
                    out.putpixel((x, y), OUTLINE)
        return out


def diesel_bnsf():
    i = Icon()
    i.rect(2, 9, 14, 14, ORANGE)                      # long hood
    i.rect(2, 8, 7, 9, BLACK_L)                       # radiator wing
    i.rect(8, 9, 14, 9, BLACK)
    i.rect(2, 11, 14, 11, YELLOW)
    i.rect(15, 7, 18, 14, ORANGE)                     # cab
    i.rect(15, 7, 18, 7, BLACK)
    i.rect(16, 9, 17, 10, GLASS)
    i.rect(19, 10, 21, 14, ORANGE)                    # nose
    i.rect(19, 12, 21, 12, YELLOW)
    i.dot(21, 10, LAMP)
    i.rect(11, 7, 12, 8, BLACK)                       # stack
    i.rect(1, 15, 22, 15, BLACK)
    i.rect(10, 16, 13, 17, BLACK)                     # tank
    i.trucks(16, axles=3)
    return i


def diesel_rs1():
    i = Icon()
    i.rect(3, 9, 12, 14, GREEN)                       # long hood
    i.rect(3, 9, 12, 9, GREEN_D)
    i.rect(3, 10, 5, 12, BLACK_L)                     # radiator
    i.rect(13, 7, 17, 14, GREEN)                      # cab
    i.rect(13, 6, 17, 7, BLACK)
    i.rect(14, 8, 16, 10, GLASS)
    i.rect(15, 8, 15, 10, GREEN_D)
    i.rect(18, 10, 20, 14, GREEN)                     # short hood
    i.rect(3, 12, 20, 12, CREAM)
    i.dot(20, 10, LAMP)
    i.rect(9, 6, 10, 8, BLACK)                        # stack
    i.rect(1, 15, 22, 15, CREAM)
    i.rect(9, 16, 14, 17, BLACK)
    i.trucks(16)
    return i


def diesel_e9():
    i = Icon()
    # Carbody with the bulldog nose, row by row: (row, last column).
    for y, end in ((6, 15), (7, 16), (8, 17), (9, 19), (10, 20), (11, 21), (12, 22), (13, 22), (14, 22), (15, 21)):
        colour = NAVY if y <= 11 else RED if y == 12 else STAINLESS_L if y == 13 else STAINLESS
        i.rect(1, y, end, y, colour)
    i.rect(2, 6, 14, 6, STAINLESS_D)
    for x, y in ((18, 12), (19, 13), (20, 13), (21, 14)):
        i.dot(x, y, RED_L)
    i.rect(16, 8, 18, 9, GLASS)                       # windshield
    for x in (4, 8, 12):
        i.dot(x, 10, GLASS)                           # portholes
    for x in range(3, 14, 2):
        i.dot(x, 8, BLACK)                            # grilles
    i.dot(22, 12, LAMP)
    i.trucks(16, axles=3)
    return i


def electric_e60():
    i = Icon()
    i.rect(2, 9, 21, 15, STAINLESS)
    i.rect(1, 12, 22, 15, STAINLESS)
    i.rect(3, 9, 20, 9, BLACK)
    for x0, x1 in ((2, 5), (18, 21)):                 # navy cab ends
        i.rect(x0, 9, x1, 12, NAVY)
    i.rect(3, 10, 4, 11, GLASS)
    i.rect(19, 10, 20, 11, GLASS)
    i.rect(8, 10, 15, 10, STAINLESS_D)
    i.rect(1, 13, 22, 13, RED)
    i.rect(1, 15, 22, 15, NAVY)
    i.dot(22, 12, LAMP)
    # Raised pantograph at the left, folded at the right.
    for x, y in ((6, 8), (7, 7), (8, 6), (7, 5), (6, 4)):
        i.dot(x, y, HUB)
    i.rect(3, 3, 9, 3, WHEEL)
    i.rect(14, 8, 18, 8, WHEEL)
    i.rect(10, 8, 12, 8, BLACK_L)
    i.trucks(16, axles=3)
    return i


def flatbed():
    i = Icon()
    i.rect(1, 13, 22, 13, WOOD)
    i.rect(1, 14, 22, 15, BOXCAR)
    i.rect(8, 16, 15, 16, BOXCAR_D)
    for x in range(3, 22, 4):
        i.dot(x, 14, BOXCAR_D)
    i.dot(5, 15, YELLOW)
    i.dot(18, 15, YELLOW)
    i.rect(2, 10, 2, 12, BLACK_L)                     # brake staff
    i.rect(1, 10, 3, 10, WHEEL)
    i.trucks(16)
    return i


def hopper():
    i = Icon()
    for x0, x1, y in ((10, 13, 6), (7, 16, 7), (4, 19, 8)):  # the heap
        i.rect(x0, y, x1, y, COAL)
    for x, y in ((11, 6), (8, 8), (14, 7), (17, 8), (5, 8)):
        i.dot(x, y, COAL_L)
    i.rect(2, 9, 21, 9, SLATE_L)
    for y, inset in ((10, 0), (11, 0), (12, 1), (13, 2), (14, 3)):
        i.rect(2 + inset, y, 21 - inset, y, SLATE)
    for x in range(6, 19, 4):
        i.rect(x, 10, x, 14, SLATE_L)
    i.rect(1, 15, 22, 15, SLATE_D)
    i.rect(8, 16, 15, 17, SLATE_D)                    # bays
    i.rect(2, 13, 2, 14, SLATE_D)
    i.rect(21, 13, 21, 14, SLATE_D)
    i.trucks(16)
    return i


def coach(dome=False):
    i = Icon()
    i.rect(2, 8, 21, 8, STAINLESS_D)
    i.rect(1, 9, 22, 15, STAINLESS)
    i.rect(1, 10, 22, 12, NAVY)
    i.rect(1, 13, 22, 13, RED)
    i.rect(1, 14, 22, 14, STAINLESS_L)
    for x in range(5, 18, 3):
        i.rect(x, 11, x + 1, 11, GLASS)
    for x in (2, 20):                                 # vestibule doors
        i.rect(x, 10, x + 1, 15, STAINLESS_D)
        i.dot(x, 11, GLASS)
    if dome:
        i.rect(7, 7, 16, 7, STAINLESS_L)
        i.rect(8, 5, 15, 6, GLASS)
        i.rect(9, 4, 14, 4, STAINLESS_L)
        for x in (11, 14):
            i.rect(x, 5, x, 6, STAINLESS_L)
    i.rect(9, 16, 14, 17, BLACK)
    i.trucks(16)
    return i


def tank():
    i = Icon()
    i.rect(4, 8, 19, 8, WHITE_L)
    i.rect(3, 9, 20, 9, WHITE_L)
    i.rect(2, 10, 21, 12, WHITE)
    i.rect(2, 13, 21, 13, SLATE_D)
    i.rect(3, 14, 20, 14, WHITE_D)
    i.rect(10, 6, 13, 7, WHITE)                       # manway
    i.rect(9, 7, 14, 7, BLACK_L)
    for x in (10, 13):                                # ladder
        i.rect(x, 8, x, 14, BLACK_L)
    i.rect(11, 10, 12, 10, WHEEL)
    i.rect(11, 12, 12, 12, WHEEL)
    for x in (6, 17):                                 # placards
        i.dot(x, 11, RED_L)
    i.rect(1, 15, 22, 15, BLACK)
    for x in (2, 4, 19, 21):
        i.dot(x, 15, YELLOW)
    i.trucks(16)
    return i

def steam_mogul():
    i = Icon()
    i.rect(1, 9, 7, 15, LOCO)                         # tender
    i.rect(1, 9, 7, 9, BLACK)
    i.rect(1, 14, 7, 14, BRASS)
    i.rect(3, 8, 7, 8, COAL_L)                        # coal
    i.rect(8, 5, 11, 13, LOCO)                        # cab
    i.rect(7, 4, 12, 4, BLACK)
    i.rect(9, 6, 10, 8, GLASS)
    i.rect(12, 8, 18, 12, LOCO)                       # boiler
    i.rect(12, 8, 18, 8, LOCO_L)
    for x in (13, 16):
        i.rect(x, 8, x, 12, BRASS)
    i.rect(19, 8, 21, 12, BLACK_L)                    # smokebox
    i.rect(19, 5, 20, 7, BLACK)                       # stack
    i.rect(18, 4, 21, 4, BLACK)
    i.dot(14, 7, BRASS)                               # domes
    i.dot(17, 7, BRASS)
    i.dot(21, 7, LAMP)                                # headlight
    i.rect(8, 13, 22, 13, BLACK)                      # running board
    for x0 in (9, 13, 17):                            # big drivers, rounded
        i.rect(x0, 14, x0 + 3, 17, WHEEL)
        i.rect(x0 + 1, 15, x0 + 2, 16, BLACK)
        for x, y in ((x0, 14), (x0 + 3, 14), (x0, 17), (x0 + 3, 17)):
            i.px.pop((x, y), None)
    i.rect(21, 16, 22, 17, WHEEL)                     # pony truck
    i.rect(22, 14, 22, 15, BLACK)                     # pilot
    i.rect(1, 16, 7, 16, BLACK_L)                     # tender trucks
    for x in (1, 6):
        i.rect(x, 17, x + 1, 17, WHEEL)
    return i


ICONS = {
    "Engine_Diesel_BNSF": diesel_bnsf,
    "Engine_Diesel_RS1": diesel_rs1,
    "Engine_Diesel_E9": diesel_e9,
    "Engine_Electric_E60": electric_e60,
    "Engine_Steam_Mogul": steam_mogul,
    "Wagon_Flatbed": flatbed,
    "Wagon_Hopper": hopper,
    "Wagon_Coach": coach,
    "Wagon_DomeCoach": lambda: coach(dome=True),
    "Wagon_Tank": tank,
}


def main(out):
    os.makedirs(out, exist_ok=True)
    sheet = Image.new("RGBA", (len(ICONS) * (S + 4) + 4, S + 8), (96, 98, 104, 255))
    for n, (name, build) in enumerate(ICONS.items()):
        image = build().image()
        image.save(os.path.join(out, f"Icon_{name}.png"))
        sheet.alpha_composite(image, (4 + n * (S + 4), 4))
    sheet.resize((sheet.width * 6, sheet.height * 6), Image.NEAREST).save(
        os.path.join(os.path.dirname(os.path.abspath(out)), "preview_sheet.png"))


if __name__ == "__main__":
    main(sys.argv[1])
