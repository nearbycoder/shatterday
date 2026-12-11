#!/usr/bin/env python3
"""Pass 97: the Turnip room's painted pictures, screens and lettering.

    uv run --with numpy --with pillow --with scipy python tools/art/hub_art.py

Writes
  Shatterday/Assets/Shatterday/Resources/Hub/hub_art.png     RGBA atlas: paintings, posters, the price screen,
                                                             the blueprint, the countdown calendar, sprites
  Shatterday/Assets/Shatterday/Resources/Hub/hub_glyphs.png  single-channel signed distance field of Lilita One
  Shatterday/Assets/Shatterday/Scripts/Visual/HubAtlas.cs    the atlas rectangles and glyph metrics (generated)

Everything is drawn here from the game's own characters and places (the UI portraits and the app icon are the
game's art); nothing is copied from anywhere else.
"""
import math, os, random
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont
from scipy import ndimage

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ROOT = os.path.join(REPO, "Shatterday", "Assets", "Shatterday")
FONTS = os.path.join(ROOT, "Resources", "Fonts")
UI = os.path.join(ROOT, "Resources", "UI")
OUT = os.path.join(ROOT, "Resources", "Hub")
LILITA = os.path.join(FONTS, "LilitaOne-Regular.ttf")
NUNITO = os.path.join(FONTS, "Nunito.ttf")
SS = 2   # supersampling for the drawn pictures

CREAM = (246, 241, 227)
PAPER = (240, 228, 200)
INK = (58, 44, 62)
TANGERINE = (255, 122, 47)
TEAL = (36, 198, 183)
PLUM = (141, 110, 168)
LILAC = (190, 170, 209)
ORES = {  # VoxelMaterials colours and gamedata prices
    "Pebblite": ((170, 182, 212), 3), "Frostcandy": ((150, 222, 255), 5), "Rustroot": ((218, 78, 58), 6),
    "Starjam": ((255, 196, 52), 12), "Sugarglass": ((255, 132, 204), 16), "Glowmoss": ((110, 255, 140), 30),
    "Voidberry": ((140, 74, 236), 60), "Moonmilk": ((246, 240, 255), 110),
}


def font(path, px):
    return ImageFont.truetype(path, int(px))


def canvas(w, h, col):
    return Image.new("RGBA", (w * SS, h * SS), col + (255,) if len(col) == 3 else col)


def done(im):
    return im.resize((im.width // SS, im.height // SS), Image.LANCZOS)


def grain(im, amt=10, seed=1):
    """Paper/canvas tooth: a little value noise so a flat fill reads as paint on a surface."""
    rng = np.random.default_rng(seed)
    a = np.asarray(im).astype(np.float32)
    n = rng.normal(0, 1, (a.shape[0] // 4 + 1, a.shape[1] // 4 + 1)).astype(np.float32)
    n = np.asarray(Image.fromarray(n).resize((a.shape[1], a.shape[0]), Image.BICUBIC))
    fine = rng.normal(0, 0.5, a.shape[:2]).astype(np.float32)
    a[..., :3] += (n + fine)[..., None] * amt
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGBA")


def vignette(im, k=0.35):
    a = np.asarray(im).astype(np.float32)
    h, w = a.shape[:2]
    y, x = np.mgrid[0:h, 0:w]
    d = np.sqrt(((x - w / 2) / (w / 2)) ** 2 + ((y - h / 2) / (h / 2)) ** 2)
    a[..., :3] *= (1 - k * np.clip(d - 0.55, 0, 1) ** 1.5)[..., None]
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGBA")


def text_c(d, xy, s, f, fill, stroke=0, stroke_fill=None, anchor="mm"):
    d.text(xy, s, font=f, fill=fill, anchor=anchor, stroke_width=stroke, stroke_fill=stroke_fill)


def star(d, cx, cy, r, fill, pts=5, inner=0.45, rot=-90):
    p = []
    for i in range(pts * 2):
        rr = r if i % 2 == 0 else r * inner
        a = math.radians(rot + i * 180 / pts)
        p.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    d.polygon(p, fill=fill)


def gem(d, cx, cy, r, col, outline=None):
    """A faceted hexagonal gem with a light and a dark face."""
    pts = [(cx + r * math.cos(math.radians(60 * i - 90)), cy + r * 1.15 * math.sin(math.radians(60 * i - 90))) for i in range(6)]
    d.polygon(pts, fill=col, outline=outline, width=max(1, int(r * 0.12)) if outline else 0)
    light = tuple(min(255, int(c * 0.5 + 255 * 0.5)) for c in col)
    dark = tuple(int(c * 0.62) for c in col)
    d.polygon([pts[0], pts[1], (cx, cy)], fill=light)
    d.polygon([pts[3], pts[4], (cx, cy)], fill=dark)


def lumpy_circle(cx, cy, r, n=28, wob=0.07, seed=3):
    rng = random.Random(seed)
    k = [rng.uniform(-1, 1) for _ in range(5)]
    pts = []
    for i in range(n):
        a = 2 * math.pi * i / n
        w = 1 + wob * (k[0] * math.sin(2 * a + k[1]) + 0.6 * k[2] * math.sin(3 * a + k[3]) + 0.4 * k[4] * math.sin(5 * a))
        pts.append((cx + r * w * math.cos(a), cy + r * w * math.sin(a)))
    return pts


def grumble(d, cx, cy, r, rock=(214, 170, 150), mood="grumpy", crystals=True, s=1.0):
    """The Big Grumble, drawn flat: a lumpy peach rock with a crown of ore crystals, heavy brows and a frown."""
    if crystals:
        cols = [(150, 92, 230), (255, 196, 52), (150, 222, 255), (255, 132, 204), (110, 230, 140)]
        for i, c in enumerate(cols):
            a = math.radians(-130 + i * 20)
            bx, by = cx + r * 0.62 * math.cos(a), cy + r * 0.62 * math.sin(a)
            h = r * (0.5 + 0.18 * ((i * 7) % 3))
            w = r * 0.13
            ang = a + math.pi / 2 * 0.15
            tip = (bx + h * math.cos(a), by + h * math.sin(a))
            nx, ny = -math.sin(a) * w, math.cos(a) * w
            d.polygon([(bx + nx, by + ny), (bx - nx, by - ny), (tip[0] - nx * 0.6, tip[1] - ny * 0.6), (tip[0] + nx * 0.2 + math.cos(a) * w, tip[1] + ny * 0.2 + math.sin(a) * w), (tip[0] + nx * 0.6, tip[1] + ny * 0.6)], fill=c)
    d.polygon(lumpy_circle(cx, cy, r, seed=7), fill=rock)
    shade = tuple(int(c * 0.82) for c in rock)
    d.polygon(lumpy_circle(cx + r * 0.12, cy + r * 0.14, r * 0.82, seed=7), fill=shade)
    d.polygon(lumpy_circle(cx - r * 0.06, cy - r * 0.05, r * 0.8, seed=7), fill=rock)
    for i in range(7):   # craters
        a = i * 2.3
        rr = r * (0.2 + 0.08 * (i % 3))
        px, py = cx + r * 0.55 * math.cos(a), cy + r * 0.55 * math.sin(a) * 0.9
        if abs(px - cx) < r * 0.4 and py < cy + r * 0.1:
            continue
        d.ellipse([px - rr * 0.35, py - rr * 0.25, px + rr * 0.35, py + rr * 0.25], fill=shade)
    ew = max(2, int(r * 0.09))
    for sx in (-1, 1):   # eyes, irises, brows
        ex, ey = cx + sx * r * 0.32, cy - r * 0.08
        d.ellipse([ex - r * 0.17, ey - r * 0.12, ex + r * 0.17, ey + r * 0.14], fill=(250, 246, 236))
        d.ellipse([ex - r * 0.1, ey - r * 0.08, ex + r * 0.1, ey + r * 0.12], fill=(40, 200, 200))
        d.ellipse([ex - r * 0.05, ey - r * 0.03, ex + r * 0.05, ey + r * 0.07], fill=(30, 26, 40))
        d.ellipse([ex + r * 0.01, ey - r * 0.04, ex + r * 0.05, ey], fill=(255, 255, 255))
        if mood == "grumpy":
            d.line([(ex - sx * r * 0.22, ey - r * 0.3), (ex + sx * r * 0.2, ey - r * 0.16)], fill=(40, 30, 40), width=ew * 2)
        else:
            d.arc([ex - r * 0.2, ey - r * 0.36, ex + r * 0.2, ey - r * 0.1], 200, 340, fill=(40, 30, 40), width=ew * 2)
    if mood == "grumpy":
        d.arc([cx - r * 0.36, cy + r * 0.28, cx + r * 0.36, cy + r * 0.7], 200, 340, fill=(40, 30, 40), width=ew * 2)
    else:
        d.arc([cx - r * 0.3, cy + r * 0.05, cx + r * 0.3, cy + r * 0.5], 20, 160, fill=(40, 30, 40), width=ew * 2)


def turnip_house(d, cx, cy, s, body=(232, 220, 240), top=(141, 110, 168)):
    """The Turnip: a round lilac-and-cream station with leafy fronds and a little window."""
    d.ellipse([cx - s, cy - s * 0.82, cx + s, cy + s * 0.82], fill=body)
    d.chord([cx - s, cy - s * 0.82, cx + s, cy + s * 0.82], 180, 360, fill=top)
    d.ellipse([cx - s * 0.32, cy - s * 0.12, cx + s * 0.32, cy + s * 0.34], fill=(255, 210, 120))
    d.line([(cx, cy - s * 0.12), (cx, cy + s * 0.34)], fill=TANGERINE, width=max(2, int(s * 0.06)))
    for i, a in enumerate((-110, -90, -70)):
        r = math.radians(a)
        ex, ey = cx + math.cos(r) * s * 1.55, cy - s * 0.7 + math.sin(r) * s * 0.9
        d.line([(cx, cy - s * 0.78), (ex, ey)], fill=(56, 160, 120), width=max(3, int(s * 0.08)))
        d.ellipse([ex - s * 0.22, ey - s * 0.3, ex + s * 0.22, ey + s * 0.3], fill=(36, 198, 160))


def teacup(d, cx, cy, s, flame=True):
    """The Teacup lander: a cream cup with a tangerine band, a teal dome and a handle."""
    if flame:
        d.polygon([(cx - s * 0.35, cy + s * 0.55), (cx + s * 0.35, cy + s * 0.55), (cx, cy + s * 1.5)], fill=(255, 196, 52))
        d.polygon([(cx - s * 0.18, cy + s * 0.55), (cx + s * 0.18, cy + s * 0.55), (cx, cy + s * 1.05)], fill=(255, 245, 210))
    d.ellipse([cx + s * 0.55, cy - s * 0.2, cx + s * 1.05, cy + s * 0.4], outline=TANGERINE, width=max(3, int(s * 0.14)))
    d.chord([cx - s * 0.75, cy - s * 0.6, cx + s * 0.75, cy + s * 0.3], 180, 360, fill=TEAL)
    d.polygon([(cx - s * 0.8, cy - s * 0.15), (cx + s * 0.8, cy - s * 0.15), (cx + s * 0.6, cy + s * 0.55), (cx - s * 0.6, cy + s * 0.55)], fill=CREAM)
    d.rectangle([cx - s * 0.76, cy - s * 0.05, cx + s * 0.76, cy + s * 0.08], fill=TANGERINE)
    d.ellipse([cx - s * 0.9, cy - s * 0.25, cx + s * 0.9, cy - s * 0.05], fill=(250, 248, 240))


def bunny(d, cx, cy, s, suit=CREAM, helmet=True):
    """Pip, very small: a round suited rabbit with long ears and a bubble helmet."""
    for sx in (-1, 1):
        d.ellipse([cx + sx * s * 0.28 - s * 0.1, cy - s * 1.25, cx + sx * s * 0.28 + s * 0.1, cy - s * 0.55], fill=suit)
        d.ellipse([cx + sx * s * 0.28 - s * 0.1, cy - s * 1.28, cx + sx * s * 0.28 + s * 0.1, cy - s * 1.08], fill=TANGERINE)
    d.ellipse([cx - s * 0.45, cy - s * 0.1, cx + s * 0.45, cy + s * 0.75], fill=suit)
    d.rectangle([cx - s * 0.16, cy + s * 0.1, cx + s * 0.16, cy + s * 0.3], fill=TANGERINE)
    d.ellipse([cx - s * 0.38, cy - s * 0.72, cx + s * 0.38, cy + s * 0.02], fill=(222, 190, 150))
    for sx in (-1, 1):
        d.ellipse([cx + sx * s * 0.14 - s * 0.05, cy - s * 0.42, cx + sx * s * 0.14 + s * 0.05, cy - s * 0.3], fill=(30, 26, 40))
    if helmet:
        d.ellipse([cx - s * 0.48, cy - s * 0.82, cx + s * 0.48, cy + s * 0.12], outline=(200, 235, 255), width=max(2, int(s * 0.06)))
    d.rectangle([cx - s * 0.4, cy - s * 0.05, cx + s * 0.4, cy + s * 0.05], fill=TEAL)


def space_bg(im, top=(46, 34, 82), bot=(120, 76, 140), stars=60, seed=2):
    w, h = im.size
    a = np.zeros((h, w, 4), np.float32)
    t = np.linspace(0, 1, h)[:, None]
    for c in range(3):
        a[..., c] = top[c] * (1 - t) + bot[c] * t
    a[..., 3] = 255
    out = Image.fromarray(a.astype(np.uint8), "RGBA")
    d = ImageDraw.Draw(out)
    rng = random.Random(seed)
    for _ in range(stars):
        x, y = rng.uniform(0, w), rng.uniform(0, h * 0.85)
        r = rng.choice([1, 1, 1.5, 2, 3]) * SS
        d.ellipse([x - r, y - r, x + r, y + r], fill=(255, 250, 230))
    return out


# ───────────────────────────── the pictures ─────────────────────────────
def painting_pip():
    """'Pip and the Grumble' in oils: the app icon (the game's own key art) on canvas."""
    im = Image.open(os.path.join(UI, "icon.png")).convert("RGBA").resize((512, 512), Image.LANCZOS)
    im = im.filter(ImageFilter.ModeFilter(3))   # a touch of brushwork
    return vignette(grain(im, 6, 11), 0.25)


def portrait(name, mat=(222, 205, 178), seed=5):
    """A UI portrait as an oval cameo on a cream mat, like a framed photo in Clover's hall."""
    w, h = 320, 400
    im = canvas(w, h, mat)
    d = ImageDraw.Draw(im)
    src = Image.open(os.path.join(UI, "portrait_%s.png" % name)).convert("RGBA")
    ow, oh = int(w * SS * 0.8), int(h * SS * 0.78)
    src = src.resize((ow, ow), Image.LANCZOS)
    oval = Image.new("L", (ow, oh), 0)
    ImageDraw.Draw(oval).ellipse([0, 0, ow - 1, oh - 1], fill=255)
    # the portrait's own round backdrop fills the oval; its square corners are cut away
    bg = tuple(int(c) for c in np.asarray(src)[int(ow * 0.08), ow // 2][:3]) + (255,)
    pic = Image.new("RGBA", (ow, oh), bg)
    disc = Image.new("L", (ow, ow), 0)
    ImageDraw.Draw(disc).ellipse([ow * 0.035, ow * 0.035, ow * 0.965, ow * 0.965], fill=255)
    disc = disc.filter(ImageFilter.GaussianBlur(ow * 0.01))
    pic.paste(src, (0, (oh - ow) // 2), disc)
    x0, y0 = (w * SS - ow) // 2, int(h * SS * 0.08)
    d.ellipse([x0 - 10 * SS, y0 - 10 * SS, x0 + ow + 10 * SS, y0 + oh + 10 * SS], fill=(196, 160, 92))
    d.ellipse([x0 - 4 * SS, y0 - 4 * SS, x0 + ow + 4 * SS, y0 + oh + 4 * SS], fill=(120, 86, 52))
    im.paste(pic, (x0, y0), oval)
    label = {"clover": "CLOVER", "mossby": "MOSSBY", "pip": "PIP"}[name]
    d.rounded_rectangle([w * SS * 0.3, h * SS * 0.89, w * SS * 0.7, h * SS * 0.97], radius=6 * SS, fill=(196, 160, 92))
    text_c(d, (w * SS / 2, h * SS * 0.93), label, font(LILITA, 22 * SS), (70, 46, 30))
    return grain(done(im), 5, seed)


def wanted():
    w, h = 448, 608
    im = canvas(w, h, (236, 218, 176))
    d = ImageDraw.Draw(im)
    W, H = w * SS, h * SS
    d.rectangle([14 * SS, 14 * SS, W - 14 * SS, H - 14 * SS], outline=(150, 96, 60), width=5 * SS)
    text_c(d, (W / 2, 78 * SS), "WANTED", font(LILITA, 92 * SS), (176, 52, 40))
    text_c(d, (W / 2, 140 * SS), "FOR BEING GRUMPY", font(LILITA, 30 * SS), INK)
    g = Image.open(os.path.join(UI, "portrait_grumble.png")).convert("RGBA").resize((300 * SS, 300 * SS), Image.LANCZOS)
    d.rectangle([W / 2 - 160 * SS, 168 * SS, W / 2 + 160 * SS, 488 * SS], fill=(70, 50, 40))
    im.paste(g, (int(W / 2 - 150 * SS), 178 * SS), g)
    text_c(d, (W / 2, 528 * SS), "THE BIG GRUMBLE", font(LILITA, 44 * SS), INK)
    text_c(d, (W / 2, 572 * SS), "REWARD: ONE SHINY PEBBLE", font(LILITA, 26 * SS), (176, 52, 40))
    for x, y in ((30, 30), (w - 30, 30), (30, h - 30), (w - 30, h - 30)):
        d.ellipse([(x - 7) * SS, (y - 7) * SS, (x + 7) * SS, (y + 7) * SS], fill=(200, 60, 50))
    return vignette(grain(done(im), 9, 21), 0.45)


def travel_poster():
    """A vintage tourism poster: 'Visit sunny Grumble', the Teacup dropping onto the rock."""
    w, h = 448, 608
    im = space_bg(canvas(w, h, (0, 0, 0)), top=(40, 30, 86), bot=(244, 150, 120), stars=70, seed=8)
    d = ImageDraw.Draw(im)
    W, H = w * SS, h * SS
    d.ellipse([W * 0.62, H * 0.08, W * 0.9, H * 0.08 + W * 0.28], fill=(255, 220, 140))
    grumble(d, W * 0.5, H * 0.72, W * 0.48, rock=(226, 176, 150), mood="grumpy")
    teacup(d, W * 0.32, H * 0.3, W * 0.12)
    d.rectangle([0, 0, W, 96 * SS], fill=(36, 28, 60))
    text_c(d, (W / 2, 50 * SS), "VISIT SUNNY GRUMBLE", font(LILITA, 40 * SS), (255, 200, 90))
    d.rectangle([0, H - 70 * SS, W, H], fill=(36, 28, 60))
    text_c(d, (W / 2, H - 36 * SS), "DIG IT WHILE IT LASTS!", font(LILITA, 32 * SS), CREAM)
    return grain(done(im), 7, 31)


def crayon():
    """Pip's crayon drawing, taped up: the Turnip, the Teacup and a cross Grumble, with wobbly crayon lines."""
    w, h = 448, 336
    im = canvas(w, h, (250, 247, 238))
    d = ImageDraw.Draw(im)
    W, H = w * SS, h * SS
    rng = random.Random(4)

    def wob(pts, col, wd):
        q = [(x + rng.uniform(-3, 3) * SS, y + rng.uniform(-3, 3) * SS) for x, y in pts]
        d.line(q, fill=col, width=wd * SS, joint="curve")

    for i in range(14):   # crayon sky scribble
        y = 20 + i * 9
        wob([(10 * SS, y * SS), (W * 0.5, (y + 6) * SS), (W - 10 * SS, (y - 3) * SS)], (90, 110, 210), 5)
    grumble(d, W * 0.72, H * 0.6, W * 0.2, rock=(200, 150, 120), mood="grumpy")
    turnip_house(d, W * 0.24, H * 0.55, W * 0.12)
    teacup(d, W * 0.47, H * 0.28, W * 0.06)
    bunny(d, W * 0.47, H * 0.83, W * 0.05)
    for i in range(6):
        star(d, rng.uniform(0.05, 0.95) * W, rng.uniform(0.05, 0.3) * H, 9 * SS, (255, 210, 60))
    text_c(d, (W * 0.25, H * 0.9), "ME", font(LILITA, 26 * SS), (230, 80, 60))
    wob([(W * 0.3, H * 0.88), (W * 0.42, H * 0.84)], (230, 80, 60), 3)
    text_c(d, (W * 0.78, H * 0.18), "GRUMBLE!", font(LILITA, 26 * SS), (230, 80, 60))
    return grain(done(im), 6, 41)


def survey_map():
    """Clover's survey chart of the Grumble's face, with the landing sites pinned and named."""
    w = h = 480
    im = canvas(w, h, (232, 214, 172))
    d = ImageDraw.Draw(im)
    W = w * SS
    d.rectangle([10 * SS, 10 * SS, W - 10 * SS, W - 10 * SS], outline=(120, 86, 52), width=4 * SS)
    text_c(d, (W / 2, 40 * SS), "SURVEY OF THE GRUMBLE", font(LILITA, 30 * SS), (90, 60, 40))
    cx, cy, r = W * 0.5, W * 0.56, W * 0.34
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=(222, 186, 150), outline=(120, 86, 52), width=3 * SS)
    for k in range(1, 4):   # contour lines
        rr = r * (1 - 0.22 * k)
        d.ellipse([cx - rr + k * 6 * SS, cy - rr * 0.95, cx + rr - k * 4 * SS, cy + rr * 0.95], outline=(180, 140, 110), width=2 * SS)
    d.line([(cx - r * 0.1, cy - r * 0.05), (cx, cy + r * 0.15), (cx + r * 0.08, cy - r * 0.02)], fill=(150, 104, 80), width=3 * SS)
    sites = [("NOSE RIDGE", 0.0, 0.05), ("LEFT CHEEK", -0.62, 0.18), ("BROW PEAK", 0.1, -0.62), ("CHIN HOLLOW", 0.0, 0.7),
             ("FROWN CRATER", 0.3, 0.42), ("BACK BUMPS", 0.62, -0.35)]
    f = font(LILITA, 17 * SS)
    for name, sx, sy in sites:
        px, py = cx + sx * r, cy + sy * r
        d.line([(px, py), (px, py - 22 * SS)], fill=(60, 40, 40), width=2 * SS)
        d.ellipse([px - 7 * SS, py - 30 * SS, px + 7 * SS, py - 16 * SS], fill=(220, 60, 50))
        right = sx < 0.55
        lx = px + (14 if right else -14) * SS
        text_c(d, (lx, py - 23 * SS), name, f, (70, 46, 30), anchor="lm" if right else "rm")
    # compass rose
    ccx, ccy = W * 0.86, W * 0.86
    star(d, ccx, ccy, 30 * SS, (120, 86, 52), pts=4, inner=0.3, rot=-90)
    text_c(d, (ccx, ccy - 42 * SS), "N", font(LILITA, 18 * SS), (90, 60, 40))
    return vignette(grain(done(im), 8, 51), 0.4)


def price_screen():
    """Mossby's price board on the counter monitor: gems, prices and little drift arrows, in screen teal."""
    w, h = 512, 336
    im = canvas(w, h, (18, 40, 52))
    d = ImageDraw.Draw(im)
    W, H = w * SS, h * SS
    for y in range(0, H, 6 * SS):   # scanlines
        d.line([(0, y), (W, y)], fill=(22, 48, 60), width=2 * SS)
    d.rectangle([0, 0, W, 52 * SS], fill=(36, 198, 183))
    text_c(d, (W / 2, 27 * SS), "MOSSBY'S PRICES", font(LILITA, 34 * SS), (16, 36, 46))
    f = font(LILITA, 21 * SS)
    fp = font(LILITA, 24 * SS)
    items = list(ORES.items())[:8]
    for i, (name, (col, price)) in enumerate(items):
        cx = 0 if i < 4 else W / 2
        y = (82 + (i % 4) * 62) * SS
        gem(d, cx + 26 * SS, y, 14 * SS, col)
        text_c(d, (cx + 46 * SS, y), name, f, (210, 250, 240), anchor="lm")
        text_c(d, (cx + W / 2 - 34 * SS, y), "$%d" % price, fp, (255, 214, 102), anchor="rm")
        up = (i * 5) % 3 != 0
        ax = cx + W / 2 - 18 * SS
        if up:
            d.polygon([(ax - 9 * SS, y + 6 * SS), (ax + 9 * SS, y + 6 * SS), (ax, y - 9 * SS)], fill=(110, 240, 140))
        else:
            d.polygon([(ax - 9 * SS, y - 6 * SS), (ax + 9 * SS, y - 6 * SS), (ax, y + 9 * SS)], fill=(255, 110, 100))
    im = done(im)
    a = np.asarray(im).astype(np.float32)   # a soft glow vignette, like an old monitor
    hh, ww = a.shape[:2]
    y, x = np.mgrid[0:hh, 0:ww]
    dd = np.sqrt(((x - ww / 2) / (ww / 2)) ** 2 + ((y - hh / 2) / (hh / 2)) ** 2)
    a[..., :3] *= (1.05 - 0.3 * np.clip(dd - 0.5, 0, 1))[..., None]
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGBA")


def blueprint():
    """A blueprint of the Twirly Drill: white line work on blueprint blue, with a grid and dimension arrows."""
    w, h = 480, 352
    im = canvas(w, h, (34, 86, 170))
    d = ImageDraw.Draw(im)
    W, H = w * SS, h * SS
    for x in range(0, W, 24 * SS):
        d.line([(x, 0), (x, H)], fill=(60, 110, 190), width=SS)
    for y in range(0, H, 24 * SS):
        d.line([(0, y), (W, y)], fill=(60, 110, 190), width=SS)
    wl = (235, 245, 255)
    lw = 3 * SS
    # drill body, handle, bit spiral
    d.rounded_rectangle([W * 0.16, H * 0.3, W * 0.56, H * 0.52], radius=20 * SS, outline=wl, width=lw)
    d.polygon([(W * 0.26, H * 0.52), (W * 0.36, H * 0.52), (W * 0.33, H * 0.82), (W * 0.22, H * 0.82)], outline=wl, width=lw)
    d.rectangle([W * 0.56, H * 0.36, W * 0.62, H * 0.46], outline=wl, width=lw)
    d.polygon([(W * 0.62, H * 0.37), (W * 0.86, H * 0.41), (W * 0.62, H * 0.45)], outline=wl, width=lw)
    for k in range(6):
        x = W * (0.64 + 0.035 * k)
        d.line([(x, H * 0.37 + k * 2 * SS), (x + 10 * SS, H * 0.45 - k * 2 * SS)], fill=wl, width=2 * SS)
    d.ellipse([W * 0.2, H * 0.34, W * 0.27, H * 0.48], outline=wl, width=2 * SS)
    # dimension line
    d.line([(W * 0.16, H * 0.2), (W * 0.86, H * 0.2)], fill=wl, width=2 * SS)
    for x, s in ((W * 0.16, 1), (W * 0.86, -1)):
        d.polygon([(x, H * 0.2), (x + s * 14 * SS, H * 0.2 - 6 * SS), (x + s * 14 * SS, H * 0.2 + 6 * SS)], fill=wl)
    text_c(d, (W * 0.51, H * 0.15), "0.9 m", font(LILITA, 18 * SS), wl)
    text_c(d, (W * 0.74, H * 0.7), "TWIRLY DRILL", font(LILITA, 30 * SS), wl)
    text_c(d, (W * 0.74, H * 0.8), "MK II - SPINS FASTER", font(LILITA, 16 * SS), (190, 215, 245))
    d.rectangle([W * 0.6, H * 0.6, W * 0.96, H * 0.9], outline=wl, width=2 * SS)
    return grain(done(im), 4, 61)


CAL = {"cols": 9, "rows": 10, "x0": 0.07, "y0": 0.25, "x1": 0.93, "y1": 0.95}


def calendar():
    """The Shatterday countdown on the wall: 90 numbered days; the room crosses them off as the run goes."""
    w, h = 448, 576
    im = canvas(w, h, (250, 244, 228))
    d = ImageDraw.Draw(im)
    W, H = w * SS, h * SS
    d.rectangle([0, 0, W, H * 0.17], fill=(255, 122, 47))
    text_c(d, (W / 2, H * 0.065), "SHATTERDAY", font(LILITA, 50 * SS), CREAM)
    text_c(d, (W / 2, H * 0.135), "COUNTDOWN  ·  90 DAYS", font(LILITA, 22 * SS), (80, 36, 20))
    for i in range(2):   # rings at the top
        x = W * (0.3 + 0.4 * i)
        d.ellipse([x - 9 * SS, -9 * SS, x + 9 * SS, 9 * SS], fill=(120, 120, 130))
    c, r = CAL["cols"], CAL["rows"]
    x0, y0, x1, y1 = CAL["x0"] * W, CAL["y0"] * H, CAL["x1"] * W, CAL["y1"] * H
    cw, ch = (x1 - x0) / c, (y1 - y0) / r
    f = font(LILITA, 17 * SS)
    for k in range(90):
        i, j = k % c, k // c
        bx, by = x0 + i * cw, y0 + j * ch
        fill = (255, 236, 210) if j % 2 == 0 else (246, 230, 214)
        if k == 89:
            fill = (255, 200, 120)
        d.rectangle([bx + 2 * SS, by + 2 * SS, bx + cw - 2 * SS, by + ch - 2 * SS], fill=fill, outline=(200, 170, 140), width=SS)
        text_c(d, (bx + cw / 2, by + ch / 2), str(k + 1), f, (110, 80, 70))
    star(d, x0 + 8.5 * cw, y0 + 9.5 * ch - 1 * SS, 10 * SS, (220, 70, 50))
    return grain(done(im), 4, 71)


def xmark():
    """A red crayon cross for a day gone by (alpha sprite)."""
    s = 96
    im = Image.new("RGBA", (s * SS, s * SS), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    rng = random.Random(9)
    for (a, b) in (((14, 16), (82, 80)), ((80, 14), (16, 84))):
        for k in range(3):
            o = rng.uniform(-3, 3)
            d.line([((a[0] + o) * SS, (a[1] - o) * SS), ((b[0] - o) * SS, (b[1] + o) * SS)], fill=(214, 44, 40, 235), width=9 * SS)
    return done(im)


def rosette(col, seed):
    """A prize rosette for an achievement: a pleated disc, a gold centre and two tails (alpha sprite)."""
    w, h = 112, 176
    im = Image.new("RGBA", (w * SS, h * SS), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    W = w * SS
    dark = tuple(int(c * 0.7) for c in col)
    for sx in (-1, 1):
        d.polygon([(W / 2 + sx * 8 * SS, 70 * SS), (W / 2 + sx * 40 * SS, 168 * SS), (W / 2 + sx * 26 * SS, 158 * SS), (W / 2 + sx * 14 * SS, 172 * SS), (W / 2 - sx * 6 * SS, 74 * SS)], fill=dark + (255,))
    cx, cy, r = W / 2, 56 * SS, 52 * SS
    pts = []
    for i in range(48):
        rr = r * (1 if i % 2 == 0 else 0.86)
        a = 2 * math.pi * i / 48
        pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    d.polygon(pts, fill=col + (255,))
    d.ellipse([cx - r * 0.7, cy - r * 0.7, cx + r * 0.7, cy + r * 0.7], fill=dark + (255,))
    d.ellipse([cx - r * 0.5, cy - r * 0.5, cx + r * 0.5, cy + r * 0.5], fill=(255, 206, 84, 255))
    star(d, cx, cy, r * 0.3, (255, 246, 210, 255))
    return done(im)


def pennant(col, seed):
    """One NG+ bunting flag with a star (alpha sprite)."""
    w, h = 96, 128
    im = Image.new("RGBA", (w * SS, h * SS), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    W, H = w * SS, h * SS
    d.polygon([(4 * SS, 4 * SS), (W - 4 * SS, 4 * SS), (W / 2, H - 6 * SS)], fill=col + (255,))
    d.rectangle([4 * SS, 4 * SS, W - 4 * SS, 14 * SS], fill=tuple(int(c * 0.75) for c in col) + (255,))
    star(d, W / 2, H * 0.34, 18 * SS, (255, 246, 210, 255))
    return grain(done(im), 4, seed)


def glow():
    """A soft warm pool of lamplight for the wall behind a sconce (alpha sprite, drawn additively)."""
    s = 128
    y, x = np.mgrid[0:s, 0:s].astype(np.float32)
    r = np.sqrt((x - s / 2 + 0.5) ** 2 + (y - s / 2 + 0.5) ** 2) / (s / 2)
    a = np.clip(1 - r, 0, 1) ** 2.2
    img = np.zeros((s, s, 4), np.uint8)
    img[..., 0], img[..., 1], img[..., 2] = 255, 196, 128
    img[..., 3] = (a * 255).astype(np.uint8)
    return Image.fromarray(img, "RGBA")


# ───────────────────────────── packing ─────────────────────────────
def pack(items, size=2048, gutter=18):
    """Shelf-pack named images, tallest first; returns {name: (x, y, w, h)} and the atlas."""
    atlas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    order = sorted(items, key=lambda kv: -kv[1].height)
    x = y = gutter
    row = 0
    rects = {}
    for name, im in order:
        if x + im.width + gutter > size:
            x, y = gutter, y + row + gutter * 2
            row = 0
        assert y + im.height + gutter <= size, "atlas full at " + name
        atlas.paste(im, (x, y))
        rects[name] = (x, y, im.width, im.height)
        x += im.width + gutter * 2
        row = max(row, im.height)
    # bleed each picture's edge into its gutter, so the smaller mips don't mix in the neighbours or black
    a = np.asarray(atlas).astype(np.float32)
    out = a.copy()
    for name, (x, y, w, h) in rects.items():
        opaque = a[y:y + h, x:x + w, 3].min() > 250
        if not opaque:
            continue
        x0, y0, x1, y1 = max(0, x - gutter), max(0, y - gutter), min(size, x + w + gutter), min(size, y + h + gutter)
        yy = np.clip(np.arange(y0, y1), y, y + h - 1)
        xx = np.clip(np.arange(x0, x1), x, x + w - 1)
        out[y0:y1, x0:x1] = a[yy][:, xx]
    return rects, Image.fromarray(out.astype(np.uint8), "RGBA")


GLYPHS = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+-!?.:'/&#$%"
CELL, HI, SPREAD = 96, 4, 10   # final cell px, supersampling, distance spread (final px)


def glyph_sdf():
    """Signed distance field of Lilita One glyphs: crisp lettering at any size, softened by the shader's fwidth."""
    big = CELL * HI
    f = font(LILITA, big * 0.62)
    ascent, descent = f.getmetrics()
    em = big * 0.62
    base = int(big * 0.74)    # baseline inside the cell
    ox = int(big * 0.2)       # pen x inside the cell
    cols = 10
    rows = math.ceil(len(GLYPHS) / cols)
    tex = np.zeros((1024, 1024), np.uint8)
    meta = []
    for k, ch in enumerate(GLYPHS):
        im = Image.new("L", (big, big), 0)
        ImageDraw.Draw(im).text((ox, base), ch, font=f, fill=255, anchor="ls")
        m = np.asarray(im) > 127
        inside = ndimage.distance_transform_edt(m)
        outside = ndimage.distance_transform_edt(~m)
        sd = (inside - outside) / HI          # in final px
        v = np.clip(0.5 + sd / (2 * SPREAD), 0, 1)
        small = np.asarray(Image.fromarray((v * 255).astype(np.uint8)).resize((CELL, CELL), Image.BOX))
        i, j = k % cols, k // cols
        tex[j * CELL:(j + 1) * CELL, i * CELL:(i + 1) * CELL] = small
        adv = f.getlength(ch) / em
        meta.append((ch, i * CELL, j * CELL, adv))
    return Image.fromarray(tex, "L"), meta, {"cell": CELL, "em": em / HI, "ox": ox / HI, "base": base / HI}


def cs_rect(name, r, size):
    x, y, w, h = r
    # Unity UVs: origin bottom-left
    return '            {"%s", new Rect(%.6ff, %.6ff, %.6ff, %.6ff)},' % (name, x / size, 1 - (y + h) / size, w / size, h / size)


def main():
    os.makedirs(OUT, exist_ok=True)
    items = [
        ("pip_painting", painting_pip()),
        ("travel_poster", travel_poster()),
        ("wanted", wanted()),
        ("survey_map", survey_map()),
        ("portrait_clover", portrait("clover", seed=5)),
        ("portrait_mossby", portrait("mossby", (214, 200, 170), seed=6)),
        ("portrait_pip", portrait("pip", (226, 210, 186), seed=7)),
        ("crayon", crayon()),
        ("price_screen", price_screen()),
        ("blueprint", blueprint()),
        ("calendar", calendar()),
        ("xmark", xmark()),
        ("glow", glow()),
        ("rosette_blue", rosette((70, 120, 230), 1)),
        ("rosette_red", rosette((220, 60, 70), 2)),
        ("rosette_teal", rosette((36, 178, 160), 3)),
        ("pennant_tangerine", pennant((255, 122, 47), 4)),
        ("pennant_teal", pennant((36, 198, 183), 5)),
        ("pennant_plum", pennant((141, 110, 168), 6)),
        ("pennant_gold", pennant((240, 190, 60), 7)),
    ]
    rects, atlas = pack(items)
    atlas.save(os.path.join(OUT, "hub_art.png"), optimize=True)
    sdf, gm, gi = glyph_sdf()
    sdf.save(os.path.join(OUT, "hub_glyphs.png"), optimize=True)

    lines = ["// <auto-generated> by tools/art/hub_art.py (pass 97). Do not edit by hand: re-run the script.",
             "using System.Collections.Generic;", "using UnityEngine;", "", "namespace Shatterday.Visual", "{",
             "    /// <summary>Where each painted picture sits in Resources/Hub/hub_art.png, and the Lilita One glyph metrics of",
             "    /// Resources/Hub/hub_glyphs.png (a signed distance field).</summary>",
             "    public static class HubAtlas", "    {",
             "        public static readonly Dictionary<string, Rect> Rects = new Dictionary<string, Rect>", "        {"]
    for name, r in sorted(rects.items()):
        lines.append(cs_rect(name, r, 2048))
    lines += ["        };", "",
              "        /// <summary>The countdown page's day grid, as fractions of the page (x from the left, y from the top).</summary>",
              "        public const int CalCols = %d, CalRows = %d;" % (CAL["cols"], CAL["rows"]),
              "        public const float CalX0 = %.4ff, CalY0 = %.4ff, CalX1 = %.4ff, CalY1 = %.4ff;" % (CAL["x0"], CAL["y0"], CAL["x1"], CAL["y1"]),
              "",
              "        /// <summary>Glyph cells are %d px in a 1024 px texture; em, pen x and baseline are in cell px.</summary>" % gi["cell"],
              "        public const float GlyphCell = %d, GlyphEm = %.3ff, GlyphPenX = %.3ff, GlyphBase = %.3ff, GlyphTex = 1024f;" % (gi["cell"], gi["em"], gi["ox"], gi["base"]),
              "        public const string GlyphChars = \"%s\";" % GLYPHS.replace("\\", "\\\\").replace('"', '\\"'),
              "        /// <summary>Per glyph: cell x, cell y (px from the top-left), advance (em).</summary>",
              "        public static readonly Vector3[] Glyphs =", "        {"]
    for ch, x, y, adv in gm:
        lines.append("            new Vector3(%d, %d, %.4ff),   // %s" % (x, y, adv, ch))
    lines += ["        };", "    }", "}", ""]
    open(os.path.join(ROOT, "Scripts", "Visual", "HubAtlas.cs"), "w").write("\n".join(lines))
    print("atlas regions:", len(rects), "glyphs:", len(gm))


if __name__ == "__main__":
    main()
