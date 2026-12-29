"""Makes the app's logo.png, app.ico and logo-wide.png (the dyno room's flag and banner) from packaging/art/logo-square.png: a square picture, 512 x 512 or larger, filled to its edges.
The corners are rounded and see-through. Needs Pillow.

  python tools/make_logo.py          run it again when the picture changes
"""
import os
from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "app", "VICarStudio", "Assets")
CORNER = 0.22        # the corners' radius, of the side
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def tile(art, size):
    """The picture at `size`. The corners are cut at that size, eight times finer, so that they are smooth at every one."""
    out = art.resize((size, size), Image.LANCZOS)
    if size <= 48:
        out = out.filter(ImageFilter.UnsharpMask(0.6, 60, 0))
    n = size * 8
    mask = Image.new("L", (n, n), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, n - 1, n - 1), radius=round(n * CORNER), fill=255)
    mask = mask.resize((size, size), Image.LANCZOS)
    out.putalpha(ImageChops.multiply(out.getchannel("A"), mask))
    return out


art = Image.open(os.path.join(ROOT, "packaging", "art", "logo-square.png")).convert("RGBA")
assert art.width == art.height >= 512, f"the picture is {art.width} x {art.height}: it has to be square, 512 or larger"
tile(art, 512).save(os.path.join(ASSETS, "logo.png"), optimize=True)
icons = [tile(art, s) for s in SIZES]
icons[-1].save(os.path.join(ASSETS, "app.ico"), sizes=[(s, s) for s in SIZES], append_images=icons[:-1])
# 4 by 3, the ground carried on at the sides
wide = Image.new("RGB", (1024, 768), art.convert("RGB").getpixel((0, 0)))
flat = Image.new("RGBA", art.size, wide.getpixel((0, 0)) + (255,))
flat.alpha_composite(art)
wide.paste(flat.convert("RGB").resize((720, 720), Image.LANCZOS), (152, 24))
wide.save(os.path.join(ASSETS, "logo-wide.png"), optimize=True)
