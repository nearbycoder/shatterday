# Usage: uv run --with numpy --with pillow python tools/art/sky_pole_soften.py <in.png> <out.png>  (pass 75)
# Soften the poles of an equirect sky so no "vortex" shows at the zenith and nadir:
# 1. In the polar bands (past ~50° latitude) stars are masked in 2D (dilated) and painted out with the
#    local background, fading in with latitude: a bright dot smeared along a row becomes a ring round the pole.
# 2. Rows past 55° blend into a horizontal blur that widens as 1/cos(lat) (constant on the sphere),
#    reaching the plain row mean by ~84°.
import sys, math
import numpy as np
from PIL import Image
src, dst = sys.argv[1], sys.argv[2]
im = np.asarray(Image.open(src).convert("RGB")).astype(np.float32)
H, W, _ = im.shape
def smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)
def box2d(a, r):
    # wrap in x, clamp in y
    p = np.concatenate([a[:, -r-1:], a, a[:, :r]], axis=1)
    c = np.cumsum(p, axis=1); a = (c[:, 2*r+1:2*r+1+a.shape[1]] - c[:, :a.shape[1]]) / (2*r+1)
    p = np.concatenate([np.repeat(a[:1], r+1, axis=0), a, np.repeat(a[-1:], r, axis=0)], axis=0)
    c = np.cumsum(p, axis=0); return (c[2*r+1:2*r+1+a.shape[0]] - c[:a.shape[0]]) / (2*r+1)
lat = np.abs(90.0 - (np.arange(H) + 0.5) / H * 180.0)
out = im.copy()
band = int(H * (40.0 / 180.0))           # rows from each edge down to 50° latitude
for rows in (slice(0, band), slice(H - band, H)):
    a = im[rows]
    bg = box2d(a, 20)
    lum = a.mean(axis=2) - bg.mean(axis=2)
    m = np.clip((lum - 4.0) / 10.0, 0, 1)
    m = np.maximum(m, box2d(m[:, :, None], 3)[:, :, 0] * 3.0).clip(0, 1)   # dilate the arms of 4-point stars
    fade = smooth(50.0, 62.0, lat[rows])[:, None]
    m = m * fade
    out[rows] = a * (1 - m[:, :, None]) + bg * m[:, :, None]
im2 = out.copy()
for y in range(H):
    w = float(smooth(55.0, 82.0, lat[y]))
    if w <= 0: continue
    row = im2[y]
    c = max(math.cos(math.radians(lat[y])), 1e-3)
    r = int(min(W // 2 - 1, (W / 360.0) * 2.5 / c))
    cs = np.cumsum(np.concatenate([row[-r-1:], row, row[:r]], axis=0), axis=0)
    blur = (cs[2*r+1:2*r+1+W] - cs[0:W]) / (2 * r + 1)
    mm = float(smooth(70.0, 86.0, lat[y]))
    target = blur * (1 - mm) + row.mean(axis=0, keepdims=True) * mm
    out[y] = row * (1 - w) + target * w
Image.fromarray(np.clip(out + 0.5, 0, 255).astype(np.uint8)).save(dst, optimize=True)
print("ok", W, H)
