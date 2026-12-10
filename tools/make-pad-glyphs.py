#!/usr/bin/env python3
"""Draws the Thor face-button badges (A/B/X/Y in the Thor's colours, outlined like the game's own glyphs)
into assets/padglyphs/*.png. PadGlyphs.cs loads them in place of the PlayStation glyphs.
Usage: python3 tools/make-pad-glyphs.py  (needs Pillow; letters drawn with Noto Sans Bold, OFL)"""
import os
import sys
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "assets", "padglyphs")
FONT = next(p for p in ["/usr/share/fonts/noto/NotoSans-Bold.ttf", "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf"]
            if os.path.exists(p))
SIZE, SS = 128, 4  # output size, supersampling

# AYN Thor: Nintendo positions (A right, B bottom, X top, Y left), SNES-style colours
BUTTONS = {
    "A": (0xE5, 0x48, 0x4D),
    "B": (0xF2, 0xC2, 0x30),
    "X": (0x3D, 0x8B, 0xF2),
    "Y": (0x2F, 0xB3, 0x6B),
}


def badge(letter, rgb):
    s = SIZE * SS
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    pad = int(s * 0.06)
    width = int(s * 0.075)
    d.ellipse([pad, pad, s - pad, s - pad], outline=rgb + (255,), width=width)
    font = ImageFont.truetype(FONT, int(s * 0.56))
    l, t, r, b = d.textbbox((0, 0), letter, font=font)
    d.text(((s - (r - l)) / 2 - l, (s - (b - t)) / 2 - t), letter, font=font, fill=rgb + (255,))
    return img.resize((SIZE, SIZE), Image.LANCZOS)


def main():
    os.makedirs(OUT, exist_ok=True)
    for letter, rgb in BUTTONS.items():
        path = os.path.join(OUT, letter + ".png")
        badge(letter, rgb).save(path)
        print(path)


if __name__ == "__main__":
    sys.exit(main())
