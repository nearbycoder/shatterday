"""Rock grain texture for the terrain (pass 98): a tileable, painted-toon stone detail the Toon shader samples
triplanar in world space.

  uv run --quiet --with numpy --with pillow python tools/art/rock_grain.py [out.png] [--preview preview.png]

The tile covers TILE metres of rock (the shader's _RockGrainTile must match). Channels (linear, 8 bit):
  R, G  the surface's slope along u and v (0.5 = flat, 0/1 = -/+1): chipped facets, each tilted its own way, cracks
        cut as grooves, little pits. The shader bends the lighting normal by them, so each chip takes the sun on
        its own, and a cel band's edge runs ragged along the chips instead of a ruled line.
  B     curvature, cut crisp: 0.5 = flat, toward 1 a worn, lit chip edge or a light grit fleck, toward 0 a crack, a
        pit or a dark fleck.
  A     tone: 0.5 = the rock's own colour; each plate and chip a shade lighter or darker (three steps). Nothing finer
        than a chip, so the shader can cut soft fields against it into crisp, chip-shaped edges without speckle.

Everything is periodic, so the tile repeats without seams. Same seed, same texture.
"""
import sys
import numpy as np
from PIL import Image

N = 1024              # texels a side
TILE = 3.0            # metres the tile covers (the shader's _RockGrainTile)
SEED = 9811
rng = np.random.default_rng(SEED)
TX = TILE / N         # metres per texel


def periodic_noise(n, cells, rng, octaves=1):
    """Smooth periodic noise in -1..1: white noise low-passed in the frequency domain (periodic by construction)."""
    out = np.zeros((n, n))
    amp = 1.0
    for o in range(octaves):
        w = rng.standard_normal((n, n))
        f = np.fft.fft2(w)
        k = np.fft.fftfreq(n) * n
        kk = np.sqrt(k[:, None] ** 2 + k[None, :] ** 2)
        c = cells * (2 ** o)
        f *= np.exp(-(kk / c) ** 2)
        r = np.real(np.fft.ifft2(f))
        r /= np.abs(r).max() + 1e-9
        out += r * amp
        amp *= 0.5
    return out / np.abs(out).max()


def voronoi(n, count, rng, warp=None, jitter=0.85):
    """Periodic Voronoi on a jittered grid: nearest id, F1, F2 (texels) and the second-nearest id."""
    g = int(np.ceil(np.sqrt(count)))
    step = n / g
    gx, gy = np.meshgrid(np.arange(g), np.arange(g), indexing="xy")
    sx = (gx + 0.5 + (rng.random((g, g)) - 0.5) * jitter) * step
    sy = (gy + 0.5 + (rng.random((g, g)) - 0.5) * jitter) * step
    seeds = np.stack([sx.ravel(), sy.ravel()], 1)
    ys, xs = np.mgrid[0:n, 0:n].astype(np.float64)
    if warp is not None:
        xs = xs + warp[0]
        ys = ys + warp[1]
    f1 = np.full((n, n), 1e9); f2 = np.full((n, n), 1e9)
    id1 = np.zeros((n, n), np.int32); id2 = np.zeros((n, n), np.int32)
    for i, (px, py) in enumerate(seeds):
        dx = np.abs(xs - px) % n; dx = np.minimum(dx, n - dx)
        dy = np.abs(ys - py) % n; dy = np.minimum(dy, n - dy)
        d = np.sqrt(dx * dx + dy * dy)
        closer = d < f1
        second = (~closer) & (d < f2)
        f2 = np.where(closer, f1, np.where(second, d, f2))
        id2 = np.where(closer, id1, np.where(second, i, id2))
        f1 = np.where(closer, d, f1)
        id1 = np.where(closer, i, id1)
    # each cell's own offset from the pixel to its seed (wrapped), for the facet planes
    sxs = seeds[id1, 0]; sys_ = seeds[id1, 1]
    ox = (xs - sxs + n / 2) % n - n / 2
    oy = (ys - sys_ + n / 2) % n - n / 2
    return id1, id2, f1, f2, ox, oy, len(seeds), seeds


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def blur(a, r):
    """Periodic gaussian blur (r in texels)."""
    if r <= 0:
        return a
    k = np.fft.fftfreq(a.shape[0])
    kk = k[:, None] ** 2 + k[None, :] ** 2
    return np.real(np.fft.ifft2(np.fft.fft2(a) * np.exp(-2 * (np.pi * r) ** 2 * kk)))


def build():
    n = N
    ys, xs = np.mgrid[0:n, 0:n].astype(np.float64)

    # ── plates: big angular faces about 40-60 cm across, each a plane tilted its own way. A light warp only: real
    # fractures run straight-ish and meet at sharp corners (a strong warp rounded them into cobbles) ──
    warp = (periodic_noise(n, 10, rng) * 3.0, periodic_noise(n, 10, rng) * 3.0)
    pid, pid2, p1, p2, pox, poy, pn, _ = voronoi(n, 36, rng, warp, jitter=0.95)
    ang = rng.random(pn) * 2 * np.pi
    mag = 0.1 + rng.random(pn) * 0.24
    h = (np.cos(ang)[pid] * mag[pid] * pox + np.sin(ang)[pid] * mag[pid] * poy) * TX
    h += (rng.random(pn)[pid] - 0.5) * 0.03                # plates sit at different heights: a step at the border
    pedge = (p2 - p1) * TX
    pair = np.minimum(pid, pid2) * 7919 + np.maximum(pid, pid2)
    # (only some borders are cracks: every border drawn read as crazed glaze or dried mud, pass 98's first build)
    pcrack = ((np.sin(pair * 12.9898) * 43758.5453) % 1.0) < 0.24
    pgroove = (1.0 - smoothstep(0.0, 0.008, pedge)) * pcrack
    h -= pgroove * 0.01

    # ── chips: in patches (about 40% of the face) the plate is broken into small chips, 15-20 cm, each tilted ──
    zn = periodic_noise(n, 7, rng)
    warpc = (periodic_noise(n, 20, rng) * 1.8, periodic_noise(n, 20, rng) * 1.8)
    cid, cid2, c1, c2, cox, coy, cn, cseeds = voronoi(n, 256, rng, warpc, jitter=0.9)
    # a chip is in or out whole (a soft mask smeared the chips' planes into swirls)
    zin = zn[cseeds[:, 1].astype(int) % n, cseeds[:, 0].astype(int) % n] > 0.12
    zone = zin[cid].astype(np.float64)
    cang = rng.random(cn) * 2 * np.pi
    cmag = 0.1 + rng.random(cn) * 0.3
    hc = (np.cos(cang)[cid] * cmag[cid] * cox + np.sin(cang)[cid] * cmag[cid] * coy) * TX
    hc -= ((cox * cox + coy * coy) * TX * TX) * 0.6            # a chip's rim rolls away a little
    cedge = (c2 - c1) * TX
    cseam = (1.0 - smoothstep(0.0, 0.006, cedge))
    h += (hc - cseam * 0.002) * zone
    # the chips' own shade (a step lighter or darker), only where they are
    ctone = rng.choice([-1.0, 0.0, 1.0], cn)[cid] * zone

    # ── long fractures: a few thin cracks running across plates, broken into segments ──
    warp2 = (periodic_noise(n, 9, rng) * 11.0, periodic_noise(n, 9, rng) * 11.0)
    bid, bid2, b1, b2, _, _, bn, _ = voronoi(n, 12, rng, warp2)
    bedge = (b2 - b1) * TX
    broken = smoothstep(0.15, 0.35, periodic_noise(n, 12, rng))
    # (faint: at full strength, magnified on a shaft wall a metre from the lens, they read as scribbled scratches)
    frac = (1.0 - smoothstep(0.0, 0.005, bedge)) * broken * 0.45
    h -= frac * 0.008

    # ── pits: a few small old impact pits, 1.5-3 cm: a dark bowl ──
    pitm = np.zeros((n, n))
    for _ in range(20):
        cx, cy = rng.random() * n, rng.random() * n
        rad = (0.015 + rng.random() * 0.015) / TX
        dx = np.abs(xs - cx); dx = np.minimum(dx, n - dx)
        dy = np.abs(ys - cy); dy = np.minimum(dy, n - dy)
        d = np.sqrt(dx * dx + dy * dy) / rad
        bowl = np.clip(1 - d * d, 0, 1)
        h -= bowl * 0.006
        pitm = np.maximum(pitm, smoothstep(0.85, 0.6, d) * 0.6)

    # ── fine grain: sand-scale roughness on the height (light, so the faces stay flat) ──
    h += periodic_noise(n, 110, rng) * 0.0008

    # slopes (dimensionless): periodic central differences
    hu = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) / (2 * TX)
    hv = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) / (2 * TX)
    hu = np.clip(hu, -1, 1); hv = np.clip(hv, -1, 1)

    # curvature, cut crisp: cracks and pits dark; a plate's or chip's worn rim lit (only where it stands proud)
    crack = np.maximum(pgroove, frac)
    hs = blur(h, 1.2)
    lap = (np.roll(hs, 1, 0) + np.roll(hs, -1, 0) + np.roll(hs, 1, 1) + np.roll(hs, -1, 1) - 4 * hs) / (TX * TX)
    cv = np.clip(np.tanh(-lap / 8.0), -1, 1)
    rim = smoothstep(0.03, 0.014, pedge) * (1.0 - smoothstep(0.014, 0.011, pedge)) * pcrack
    rim = np.maximum(rim, smoothstep(0.02, 0.009, cedge) * (1.0 - smoothstep(0.009, 0.007, cedge)) * zone * 0.4)
    # grit flecks ride here, not in the tone: a soft field cut against the tone would speckle
    g = periodic_noise(n, 160, rng)
    fleck = np.where(g > 0.72, 1.0, 0.0) - np.where(g < -0.7, 1.0, 0.0)
    curv = 0.5 + 0.07 * cv - 0.45 * crack + 0.2 * rim - 0.35 * pitm + 0.1 * fleck
    curv = np.clip(curv, 0, 1)

    # tone: each plate one of three shades (posterised), each chip a step off it
    lvl = rng.choice([-1.0, 0.0, 0.0, 1.0], pn)
    tone = 0.5 + 0.07 * lvl[pid] + 0.05 * ctone
    tone = np.clip(tone, 0, 1)

    rgba = np.stack([0.5 + 0.5 * hu, 0.5 + 0.5 * hv, curv, tone], -1)
    return (np.clip(rgba, 0, 1) * 255 + 0.5).astype(np.uint8), h


def preview(rgba, path):
    """A lit check of the tile (2x2 repeats): the sun from the upper left, banded like the shader."""
    a = rgba.astype(np.float64) / 255
    su, sv = a[..., 0] * 2 - 1, a[..., 1] * 2 - 1
    nrm = np.stack([-su * 0.8, -sv * 0.8, np.ones_like(su)], -1)
    nrm /= np.linalg.norm(nrm, axis=-1, keepdims=True)
    L = np.array([-0.5, -0.45, 0.74]); L /= np.linalg.norm(L)
    ndl = (nrm @ L) * 0.5 + 0.5
    band = np.floor(ndl * 3 + 0.5) / 3
    tone = 0.75 + (a[..., 3] - 0.5) * 1.2 + (a[..., 2] - 0.5) * 0.7
    rock = np.array([0.72, 0.45, 0.33])
    col = rock[None, None, :] * tone[..., None] * (0.55 + 0.45 * band[..., None])
    col = np.tile(col, (2, 2, 1))
    Image.fromarray((np.clip(col, 0, 1) * 255).astype(np.uint8)).save(path)


if __name__ == "__main__":
    out = "Shatterday/Assets/Shatterday/Resources/Rock/rock_grain.png"
    prev = None
    args = sys.argv[1:]
    if "--preview" in args:
        i = args.index("--preview"); prev = args[i + 1]; del args[i:i + 2]
    if args:
        out = args[0]
    rgba, h = build()
    Image.fromarray(rgba, "RGBA").save(out, optimize=True)
    print("wrote", out, rgba.shape, "slope abs mean", np.abs(rgba[..., :2].astype(float) / 255 * 2 - 1).mean(0).mean(0))
    if prev:
        preview(rgba, prev)
        print("preview", prev)
