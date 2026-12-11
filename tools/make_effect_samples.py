#!/usr/bin/env python3
"""Draws the sample pictures the screen-effect picker shows when a game has no picture of its own.

Original pixel art made for Kestrel Lab (no third-party art): a hillside at sunset with a kestrel, a small hero, coins,
brick platforms and a title in a 3x5 pixel font. Two sizes: 256x224 for TV consoles and 160x144 for handhelds.

    python tools/make_effect_samples.py

writes src/Kestrel/Assets/EffectSampleTV.png and EffectSampleHandheld.png (the same pictures as the iPhone app's).
"""
import math
import os

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "src", "Kestrel", "Assets")

SKY = [(40, 32, 92), (70, 46, 122), (120, 60, 140), (182, 82, 132), (232, 118, 110), (250, 168, 96), (252, 214, 128)]
SUN = (255, 244, 190)
CLOUD = (255, 214, 220)
CLOUD_SHADE = (214, 150, 178)
FAR_HILL = (92, 62, 128)
NEAR_HILL = (52, 100, 96)
NEAR_HILL_LIGHT = (78, 138, 104)
GRASS = (96, 190, 72)
GRASS_LIGHT = (164, 228, 96)
DIRT = (150, 88, 52)
DIRT_DARK = (104, 58, 38)
BRICK = (196, 96, 56)
BRICK_DARK = (120, 52, 36)
MORTAR = (236, 196, 150)
COIN = (255, 210, 60)
COIN_DARK = (200, 132, 24)
WHITE = (255, 255, 255)
BLACK = (24, 20, 32)
SKIN = (248, 192, 150)
SHIRT = (40, 120, 220)
PANTS = (36, 44, 96)
HAIR = (110, 54, 30)
BIRD = (160, 92, 52)
BIRD_LIGHT = (222, 160, 104)
BIRD_DARK = (70, 52, 60)

FONT = {
    "K": ["101", "110", "100", "110", "101"], "E": ["111", "100", "110", "100", "111"],
    "S": ["011", "100", "010", "001", "110"], "T": ["111", "010", "010", "010", "010"],
    "R": ["110", "101", "110", "101", "101"], "L": ["100", "100", "100", "100", "111"],
    "A": ["010", "101", "111", "101", "101"], "B": ["110", "101", "110", "101", "110"],
    "0": ["111", "101", "101", "101", "111"], "1": ["010", "110", "010", "010", "111"],
    "2": ["110", "001", "010", "100", "111"], "4": ["101", "101", "111", "001", "001"],
    "6": ["011", "100", "111", "101", "111"], "x": ["000", "101", "010", "101", "000"],
    " ": ["000", "000", "000", "000", "000"],
}

HERO = [
    "..hhhh..",
    ".hhhhhh.",
    ".hssks..",
    ".ssssss.",
    "..ssss..",
    ".bbbbbb.",
    "bbbbbbbb",
    "sbbbbbbs",
    "s.bbbb.s",
    "..pppp..",
    "..p..p..",
    ".kk..kk.",
]
HERO_COLOURS = {"h": HAIR, "s": SKIN, "k": BLACK, "b": SHIRT, "p": PANTS}

KESTREL = [
    "..........ll..",
    "dd.......lbbd.",
    ".ddbb...lbbbbk",
    "..dbbbbbbbbb..",
    "...dbbbbbbl...",
    ".....dbbl.....",
    "......dd......",
]
KESTREL_COLOURS = {"b": BIRD, "l": BIRD_LIGHT, "d": BIRD_DARK, "k": BLACK}


def draw(width, height):
    img = Image.new("RGB", (width, height))
    px = img.load()
    ground = int(height * 0.78)

    # Sky: bands of colour with a 2x2 ordered dither between them, as consoles of the time did.
    bayer = [[0, 2], [3, 1]]
    for y in range(ground):
        t = y / ground * (len(SKY) - 1)
        band = min(int(t), len(SKY) - 2)
        frac = t - band
        for x in range(width):
            pick = SKY[band + 1] if frac * 4 > bayer[y % 2][x % 2] + 0.5 else SKY[band]
            px[x, y] = pick

    # Sun, low over the hills, with a few horizontal gaps.
    sx, sy, sr = int(width * 0.70), int(ground * 0.62), max(10, width // 12)
    for y in range(sy - sr, sy + sr + 1):
        for x in range(sx - sr, sx + sr + 1):
            if (x - sx) ** 2 + (y - sy) ** 2 <= sr * sr and 0 <= x < width and 0 <= y < height:
                if y > sy and (y - sy) % 4 == 0:
                    continue
                px[x, y] = SUN

    def cloud(cx, cy, scale):
        for y in range(cy - 3 * scale, cy + 2 * scale):
            for x in range(cx - 8 * scale, cx + 8 * scale):
                if not (0 <= x < width and 0 <= y < height):
                    continue
                d = ((x - cx) / (8 * scale)) ** 2 + ((y - cy) / (3 * scale)) ** 2
                bump = ((x - cx + 3 * scale) / (4 * scale)) ** 2 + ((y - cy + 2 * scale) / (3 * scale)) ** 2
                if d <= 1 or bump <= 1:
                    px[x, y] = CLOUD_SHADE if y > cy else CLOUD

    cloud(int(width * 0.2), int(ground * 0.22), max(2, width // 90))
    cloud(int(width * 0.55), int(ground * 0.12), max(1, width // 128))
    cloud(int(width * 0.88), int(ground * 0.30), max(1, width // 110))

    # Far hills, then near hills with lighter tops.
    for x in range(width):
        far = int(ground * 0.70 + math.sin(x / width * 9.0) * ground * 0.06 + math.sin(x / width * 23.0) * ground * 0.02)
        for y in range(far, ground):
            px[x, y] = FAR_HILL
        near = int(ground * 0.84 + math.sin(x / width * 5.0 + 1.3) * ground * 0.06)
        for y in range(near, ground):
            px[x, y] = NEAR_HILL_LIGHT if y < near + 2 else NEAR_HILL

    # Ground: two rows of grass, then dirt with a checker of darker blocks.
    tile = 8
    for y in range(ground, height):
        for x in range(width):
            row = y - ground
            if row < 2:
                px[x, y] = GRASS_LIGHT if (x // 2) % 3 else GRASS
            elif row < 4:
                px[x, y] = GRASS
            else:
                block = ((x // tile) + ((y - ground) // tile)) % 2
                edge = (x % tile == 0) or ((y - ground) % tile == 0)
                px[x, y] = DIRT_DARK if edge or (block and (x + y) % 3 == 0) else DIRT

    # A brick platform with coins over it.
    bw, bh = tile * (6 if width > 200 else 4), tile
    bx, by = int(width * 0.10), ground - int(height * 0.30)
    for y in range(by, by + bh):
        for x in range(bx, bx + bw):
            course = (y - by) // 4
            joint = (x - bx + (2 if course % 2 else 0)) % 8 == 0
            px[x, y] = MORTAR if joint or (y - by) % 4 == 0 else (BRICK_DARK if y == by + bh - 1 else BRICK)

    def coin(cx, cy):
        shape = [".cc.", "cCCc", "cCwc", "cCCc", "cCCc", ".cc."]
        for j, line in enumerate(shape):
            for i, ch in enumerate(line):
                if ch == ".":
                    continue
                colour = {"c": COIN_DARK, "C": COIN, "w": WHITE}[ch]
                x, y = cx + i, cy + j
                if 0 <= x < width and 0 <= y < height:
                    px[x, y] = colour

    for i in range(3 if width > 200 else 2):
        coin(bx + 6 + i * 12, by - 12)

    def sprite(rows, colours, ox, oy):
        for j, line in enumerate(rows):
            for i, ch in enumerate(line):
                if ch in colours and 0 <= ox + i < width and 0 <= oy + j < height:
                    px[ox + i, oy + j] = colours[ch]

    sprite(HERO, HERO_COLOURS, int(width * 0.46), ground - len(HERO))
    sprite(KESTREL, KESTREL_COLOURS, int(width * 0.30), int(ground * 0.40))

    # Title and a score line in the pixel font, white with a dark drop shadow.
    def text(s, ox, oy):
        for n, ch in enumerate(s):
            glyph = FONT[ch]
            for j, line in enumerate(glyph):
                for i, bit in enumerate(line):
                    if bit == "1":
                        for dx, dy, colour in ((1, 1, BLACK), (0, 0, WHITE)):
                            x, y = ox + n * 4 + i + dx, oy + j + dy
                            if 0 <= x < width and 0 <= y < height:
                                px[x, y] = colour

    text("KESTREL LAB", 4, 4)
    text("x 12", width - 22, 4)
    coin(width - 29, 3)

    return img


def write(name, width, height):
    draw(width, height).save(os.path.join(ASSETS, name + ".png"), optimize=True)


if __name__ == "__main__":
    write("EffectSampleTV", 256, 224)
    write("EffectSampleHandheld", 160, 144)
