"""Paints what the menu's test wrote down (VCS_DRAWN), to look at it: look.py <that file> <picture.png>. PengVIn's own font differs."""
import sys
from PIL import Image, ImageDraw, ImageFont

lines = [l.rstrip("\n").split("\t") for l in open(sys.argv[1], encoding="utf-8")]
picture = Image.new("RGBA", (1920, 1080), (70, 95, 120, 255))
for what, numbers, colour, text in lines:
    n = [float(v) for v in numbers.split()]
    c = tuple(round(float(v) * 255) for v in colour.split())
    layer = Image.new("RGBA", picture.size)
    d = ImageDraw.Draw(layer)
    if what in ("fill", "ring"):
        box = (n[0], n[1], n[0] + n[2] - 1, n[1] + n[3] - 1)
        d.rounded_rectangle(box, n[4], fill=c if what == "fill" else None, outline=c if what == "ring" else None, width=max(1, round(n[5])) if what == "ring" else 1)
    elif what == "triangle":
        d.polygon(n, fill=c)
    elif what == "line":
        d.line(n[:4], fill=c, width=max(1, round(n[4])))
    else:
        d.text((n[0], n[1]), text, fill=c, font=ImageFont.truetype("arial.ttf" if sys.platform == "win32" else "DejaVuSans.ttf", round(n[2])))
    picture = Image.alpha_composite(picture, layer)
picture.crop((1440, 0, 1920, 600)).convert("RGB").save(sys.argv[2])
