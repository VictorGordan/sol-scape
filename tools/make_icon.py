"""Builds assets/icon/solscape.ico (the exe's icon) from the logo drawing assets/icon/sun.png: the sun, tinted in
the default (Terracotta) theme's ink, on a rounded square in its accent. The same composition as UI/TrayIcons.Render,
which draws the themed tray, window and taskbar icons at run time.

Usage: python tools/make_icon.py   (needs Pillow)
"""
import os
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
SUN = os.path.join(HERE, "..", "assets", "icon", "sun.png")
OUT = os.path.join(HERE, "..", "assets", "icon", "solscape.ico")
FACE = (184, 90, 54)     # #B85A36, the Terracotta accent (burnt sienna)
INK = (30, 26, 25)       # #1E1A19, the Terracotta background
FILL = 0.80              # the sun spans this much of the square
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def render(sun: Image.Image, size: int) -> Image.Image:
    ss = 4  # supersample, then downscale for smooth edges
    s = size * ss
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    ImageDraw.Draw(img).rounded_rectangle([0, 0, s - 1, s - 1], radius=int(s * 0.22), fill=FACE + (255,))
    k = FILL * s / max(sun.size)
    w, h = round(sun.size[0] * k), round(sun.size[1] * k)
    mask = sun.resize((w, h), Image.LANCZOS)
    img.paste(Image.new("RGBA", (w, h), INK + (255,)), ((s - w) // 2, (s - h) // 2), mask)
    return img.resize((size, size), Image.LANCZOS)


if __name__ == "__main__":
    alpha = Image.open(SUN).getchannel("A")
    sun = alpha.crop(alpha.getbbox())  # centred by the drawing's own bounds
    images = [render(sun, sz) for sz in SIZES]
    images[-1].save(OUT, format="ICO", sizes=[(sz, sz) for sz in SIZES], append_images=images[:-1])
    print("wrote", os.path.abspath(OUT))
