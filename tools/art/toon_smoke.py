#!/usr/bin/env python3
"""Pass 101: the toon smoke atlas. Every puff of dust, smoke and fire in a shift is drawn from it.

    uv run --with numpy --with pillow --with scipy python tools/art/toon_smoke.py [--preview out.png]

Writes Shatterday/Assets/Shatterday/Resources/FX/toon_smoke.png: a 2x2 atlas of four lumpy cartoon clouds, 256 px
each, as linear data (the importer reads it with sRGB off, uncompressed). Each cloud is a cluster of overlapping
spheres seen from the front, and the shader (Resources/Shaders/ToonSmoke.shader) cuts it with hard toon edges:

  R  shape: an inside distance to the cloud's outline (0 outside, 1 deep inside), so a cut at a small value gives
     a crisp silhouette at any size, and a band just inside it gives the ink outline
  G  light: each lump lit as a sphere from the upper left, with the lumps in front casting shadow on the ones behind
     (cut once in the shader: a two-tone fill that follows every lump, not one ball's terminator)
  B  dissolve: fractal noise; the shader eats the cloud away where it is high, so a puff breaks into wisps and holes
  A  creases: ink lines where a front lump overlaps the one behind it

--preview writes the shader's look (smoke and fire at four ages) next to the atlas for checking by eye.
"""
import math, os, sys
import numpy as np
from PIL import Image
from scipy import ndimage

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(REPO, "Shatterday", "Assets", "Shatterday", "Resources", "FX", "toon_smoke.png")
T = 256                 # one cloud's tile
SDF_NORM = 0.2          # inside distance (tile units) that maps to R = 1
LIGHT = np.array([-0.45, 0.72, 0.53]); LIGHT = LIGHT / np.linalg.norm(LIGHT)


def lumps(seed):
    """A cumulus cluster: a big body low in the middle, a crown of smaller lumps round it, a few in front."""
    rng = np.random.default_rng(seed)
    L = [(rng.uniform(-0.03, 0.03), rng.uniform(-0.08, -0.03), rng.uniform(0.2, 0.235), 0.0)]
    n = rng.integers(6, 9)
    a0 = rng.uniform(0, 2 * math.pi)
    for k in range(n):
        a = a0 + k * 2 * math.pi / n + rng.uniform(-0.3, 0.3)
        # the crown sits higher than the base, like a puff billowing up
        r = rng.uniform(0.1, 0.17) * (1.15 if math.sin(a) > 0.2 else 0.9)
        d = rng.uniform(0.17, 0.25)
        x, y = math.cos(a) * d, math.sin(a) * d * 0.92 + 0.02
        L.append((x, y, r, rng.uniform(-0.06, 0.08)))
    for k in range(rng.integers(1, 3)):
        a = rng.uniform(0, 2 * math.pi)
        d = rng.uniform(0.05, 0.14)
        L.append((math.cos(a) * d, math.sin(a) * d - 0.04, rng.uniform(0.1, 0.14), rng.uniform(0.1, 0.16)))
    # keep the whole cloud inside the tile with a margin (the field must be 0 at the tile's edge for its mips)
    out = []
    for (x, y, r, z) in L:
        reach = math.hypot(x, y) + r
        if reach > 0.455:
            s = 0.455 / reach
            x, y, r = x * s, y * s, r * s
        out.append((x, y, r, z))
    return out


def tile(seed):
    s = (np.arange(T) + 0.5) / T - 0.5
    X, Y = np.meshgrid(s, -s)              # image rows go down; y is up
    L = lumps(seed)
    n = len(L)
    H = np.full((n, T, T), -np.inf)        # each lump's front surface height where it covers
    SD = np.empty((n, T, T))               # signed inside distance to each lump's rim
    NX = np.zeros((n, T, T)); NY = np.zeros((n, T, T)); NZ = np.zeros((n, T, T))
    for i, (cx, cy, r, cz) in enumerate(L):
        dx, dy = X - cx, Y - cy
        d2 = dx * dx + dy * dy
        SD[i] = r - np.sqrt(d2)
        inside = d2 < r * r
        h = np.sqrt(np.clip(r * r - d2, 0, None))
        H[i][inside] = cz + h[inside]
        NX[i], NY[i], NZ[i] = dx / r, dy / r, h / r
    covered = np.isfinite(H).any(axis=0)
    top = np.argmax(np.where(np.isfinite(H), H, -1e9), axis=0)
    ii = np.arange(T)[:, None], np.arange(T)[None, :]
    htop = np.where(covered, H[top, ii[0], ii[1]], -1.0)
    sdf = np.max(SD, axis=0)              # union of discs: inside distance (exact outside, a lower bound inside)
    R = np.clip(sdf / SDF_NORM, 0, 1)

    # light: the top lump's sphere normal against the light, darker low in the cloud, and the shadow lumps in front
    # throw onto the ones behind (march toward the light over the height map)
    nx, ny, nz = NX[top, ii[0], ii[1]], NY[top, ii[0], ii[1]], NZ[top, ii[0], ii[1]]
    lam = nx * LIGHT[0] + ny * LIGHT[1] + nz * LIGHT[2]
    lam = np.clip(lam * 0.85 + 0.2, 0, 1)
    shadow = np.zeros((T, T))
    lxy = LIGHT[:2] / np.linalg.norm(LIGHT[:2])
    rise = LIGHT[2] / np.linalg.norm(LIGHT[:2])
    for stp in range(2, 40, 2):
        # sample htop at p + L.xy * stp pixels (image rows go down)
        dxp, dyp = int(round(lxy[0] * stp)), int(round(-lxy[1] * stp))
        samp = np.full((T, T), -1.0)
        ys0, ys1 = max(0, -dyp), min(T, T - dyp)
        xs0, xs1 = max(0, -dxp), min(T, T - dxp)
        samp[ys0:ys1, xs0:xs1] = htop[ys0 + dyp:ys1 + dyp, xs0 + dxp:xs1 + dxp]
        need = htop + rise * stp / T + 0.012
        shadow = np.maximum(shadow, (samp > need).astype(float))
    shadow = ndimage.gaussian_filter(shadow, 1.0)
    G = lam * (1.0 - 0.62 * shadow) * (0.82 + 0.3 * np.clip(Y + 0.5, 0, 1))
    G = np.clip(G, 0, 1)

    # creases: ink along a front lump's rim where it overlaps a lump behind it (the point just past its rim is still
    # cloud), drawn on the front lump's side as one continuous arc
    C = np.zeros((T, T))
    w = 0.012
    for i, (cx, cy, r, cz) in enumerate(L):
        m = covered & (top == i)
        if not m.any():
            continue
        dx, dy = X - cx, Y - cy
        d = np.sqrt(dx * dx + dy * dy) + 1e-6
        qx, qy = cx + dx / d * (r + 0.012), cy + dy / d * (r + 0.012)
        behind = np.zeros((T, T), bool)
        for j, (jx, jy, jr, jz) in enumerate(L):
            if j == i:
                continue
            behind |= (qx - jx) ** 2 + (qy - jy) ** 2 < jr * jr
        rim = r - d
        line = np.clip(1.0 - (rim - w) / (1.3 / T), 0, 1) * (rim > -1.0 / T)
        C = np.maximum(C, np.where(m & behind, line, 0.0))
    # fade the creases out toward the cloud's rim (the outline takes over there)
    C *= np.clip((R - 0.12) / 0.2, 0, 1)

    # dissolve noise: fractal value noise, a little lumpier at the rim
    rng = np.random.default_rng(seed + 101)
    N = np.zeros((T, T))
    amp, tot = 1.0, 0.0
    for octave, cells in enumerate((5, 10, 20)):
        g = rng.random((cells + 3, cells + 3))
        up = ndimage.zoom(g, T / cells, order=3)[:T, :T]
        N += amp * up; tot += amp; amp *= 0.5
    N /= tot
    N = (N - N.min()) / (N.max() - N.min())
    return R, G, N, C


def build():
    atlas = np.zeros((2 * T, 2 * T, 4))
    seeds = (7, 19, 33, 52)
    for k, sd in enumerate(seeds):
        R, G, N, C = tile(sd)
        ty, tx = (k // 2), (k % 2)
        # tile 0 bottom-left in UV terms: image row 0 is the top (v = 1), so tile row 1 of the image is v 0..0.5
        r0 = (1 - ty) * T
        c0 = tx * T
        atlas[r0:r0 + T, c0:c0 + T] = np.stack([R, G, N, C], -1)
    return atlas


def shade(tex, age, fire, rnd=0.5):
    """What the shader draws from one tile at this age (keep in step with ToonSmoke.shader; for checking by eye)."""
    R, G, N, C = tex[..., 0], tex[..., 1], tex[..., 2], tex[..., 3]
    e = 1.1 * (np.clip((age - 0.28) / 0.72, 0, 1) ** 1.4) * (0.85 + 0.3 * rnd) + 0.3 * max(0.0, 1 - age / 0.08)
    D = R - e * (0.3 + 0.95 * N)
    cut, ink = 0.05, 0.1
    alpha = np.clip((D - cut) / 0.02 + 0.5, 0, 1)
    inkK = np.clip(1 - (D - cut - ink) / 0.02, 0, 1)
    inkK = np.maximum(inkK, C * 0.9 * (1 - e * 0.6))
    lit = np.clip((G - 0.5 + e * 0.1) / 0.03 + 0.5, 0, 1)[..., None]
    base = np.array([0.36, 0.33, 0.37]) if fire else np.array([0.86, 0.78, 0.72])
    fill = base * np.array([0.6, 0.56, 0.78]) * (1 - lit) + base * lit
    inkc = base * np.array([0.32, 0.25, 0.4])
    if fire:
        # the fire burns down inside the puff: the hot part shrinks toward the heart of each lump as it ages
        heatCut = np.clip((age - 0.04) / 0.5, 0, 1) * 1.1
        q = R * 0.65 + G * 0.45
        hot = np.clip((q - heatCut) / 0.03 + 0.5, 0, 1)[..., None]
        core = np.clip((q - heatCut - 0.22) / 0.03 + 0.5, 0, 1)[..., None]
        fc = np.array([1.0, 0.5, 0.14]) * (1 - core) + np.array([1.0, 0.93, 0.62]) * core
        fill = fill * (1 - hot) + fc * hot
        rim = np.clip((q - heatCut + 0.12) / 0.03 + 0.5, 0, 1)[..., None] * (1 - hot)
        fill = fill * (1 - rim * 0.7) + np.array([0.55, 0.16, 0.08]) * rim * 0.7
        inkc = inkc * (1 - hot) + np.array([0.5, 0.12, 0.06]) * hot
        inkK = inkK * (1 - hot[..., 0] * 0.5)
    col = fill * (1 - inkK[..., None]) + inkc * inkK[..., None]
    return col, alpha


def preview(atlas, path):
    rows = []
    bg = np.array([0.24, 0.2, 0.32])
    for fire in (False, True):
        for k in range(4):
            ty, tx = k // 2, k % 2
            r0, c0 = (1 - ty) * T, tx * T
            tex = atlas[r0:r0 + T, c0:c0 + T]
            row = []
            for age in (0.1, 0.35, 0.6, 0.82):
                col, a = shade(tex, age, fire)
                row.append(col * a[..., None] + bg * (1 - a[..., None]))
            rows.append(np.concatenate(row, 1))
    img = np.concatenate(rows, 0)
    Image.fromarray((np.clip(img, 0, 1) ** (1 / 1.0) * 255).astype(np.uint8)).resize((img.shape[1] // 2, img.shape[0] // 2), Image.LANCZOS).save(path)


if __name__ == "__main__":
    atlas = build()
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    Image.fromarray((np.clip(atlas, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save(OUT)
    print("wrote", OUT)
    if "--preview" in sys.argv:
        p = sys.argv[sys.argv.index("--preview") + 1]
        preview(atlas, p)
        print("preview", p)
