#!/usr/bin/env python3
"""Placeholder art of the standalone Dispatch mod (the orchestrator replaces Preview.png later).
Needs Pillow:  _Planung_Nachrichten/art/.venv/bin/python standalone/make_art.py
Writes About/Preview.png (640x360: the dispatch icon on a dark background) and About/ModIcon.png (256x256)."""
import os
from PIL import Image, ImageDraw, ImageFont
HERE = os.path.dirname(os.path.abspath(__file__))
ICON = os.path.join(HERE, "..", "Common", "Textures", "JBDispatch", "UI", "dispatch.png")
icon = Image.open(ICON).convert("RGBA")

def bg(w, h):
    im = Image.new("RGBA", (w, h), (24, 27, 34, 255))
    d = ImageDraw.Draw(im)
    for y in range(h):                      # a calm vertical gradient
        t = y / max(1, h - 1)
        d.line([(0, y), (w, y)], fill=(int(30 - 10 * t), int(34 - 10 * t), int(44 - 14 * t), 255))
    return im

# Preview 640x360
p = bg(640, 360)
big = icon.resize((192, 192), Image.LANCZOS)
p.alpha_composite(big, (64, 84))
d = ImageDraw.Draw(p)
def font(sz):
    for f in ("/System/Library/Fonts/Helvetica.ttc", "/System/Library/Fonts/Supplemental/Arial Bold.ttf"):
        try: return ImageFont.truetype(f, sz)
        except Exception: pass
    return ImageFont.load_default()
d.text((290, 130), "Dispatch", font=font(58), fill=(235, 238, 244, 255))
d.text((292, 205), "Notification Center", font=font(26), fill=(150, 160, 178, 255))
d.text((292, 240), "Letters, Messages, Research", font=font(20), fill=(110, 120, 138, 255))
p.convert("RGB").save(os.path.join(HERE, "About", "Preview.png"), optimize=True)

# ModIcon 256x256
m = bg(256, 256)
m.alpha_composite(icon.resize((192, 192), Image.LANCZOS), (32, 32))
m.save(os.path.join(HERE, "About", "ModIcon.png"), optimize=True)
print("ok")
