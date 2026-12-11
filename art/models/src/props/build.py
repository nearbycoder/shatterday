#!/usr/bin/env python3
"""SHATTERDAY prop build pipeline (stdlib only).

    sculta (model, Z-up, front = +Y)  ->  hullyeah (weld/repair/normals, rotate front to glTF +Z,
    decimate to budget, uv_pack, optional convex hulls)  ->  [bonedry rig + clip -> .unity.glb]
    ->  finalize (root node named after the asset, per-part pivots, empty locator nodes such as
    `Muzzle`, flat per-face normals, material defs restored from sculta, compacted buffers)
    ->  preview PNG + inspection report.

Each prop source is `<Folder>/<Name>.sculta`. Lines starting with `#@` hold JSON metadata
(concatenated), e.g.

    #@ {"budget": 2000, "kind": "tool",
    #@  "pivots": {"Bit": [0, 0.42, 0.05]},              # sculta coords (Z-up, front +Y)
    #@  "locators": {"Muzzle": {"at": [0, 0.6, 0.05], "parent": "Bit"}},
    #@  "parents": {"Bit": "Body"},                      # optional nesting (static props only)
    #@  "hull": {"max_hulls": 10},                       # also writes <Name>_Collision.glb
    #@  "rig": {"root": "Body", "joints": [...], "clip": {...}}}   # bonedry -> <Name>.unity.glb

Usage: build.py [Name|Folder ...]   (no args = everything)
Coordinate mapping: sculta (x, y, z) -> exported glTF (-x, z, y)  (front +Y -> glTF +Z, up +Z -> +Y).
"""
import json, math, os, re, shutil, struct, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", "..", ".."))
MODELS = os.path.join(REPO, "Shatterday", "Assets", "Shatterday", "Models")
PREVIEWS = os.path.join(REPO, "art", "models", "previews")
BUILD = os.environ.get("SHATTERDAY_PROP_BUILD", os.path.join(HERE, "_build"))
PALETTE = os.path.join(HERE, "_palette.sculta")


def s2g(p):
    x, y, z = p
    return [-x, z, y]


def s2bd(p):  # sculta coords -> bonedry Z-up world after hullyeah rotate(z=180)
    x, y, z = p
    return [-x, -y, z]


# ---------------------------------------------------------------- GLB io
CT = {5120: "b", 5121: "B", 5122: "h", 5123: "H", 5125: "I", 5126: "f"}
NC = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}


def read_glb(path):
    b = open(path, "rb").read()
    assert b[:4] == b"glTF"
    off, j, binc = 12, None, b""
    while off < len(b):
        ln, typ = struct.unpack("<II", b[off:off + 8])
        chunk = b[off + 8:off + 8 + ln]
        if typ == 0x4E4F534A:
            j = json.loads(chunk)
        elif typ == 0x004E4942:
            binc = chunk
        off += 8 + ln
    return j, binc


def write_glb(path, j, binc):
    js = json.dumps(j, separators=(",", ":")).encode()
    js += b" " * ((4 - len(js) % 4) % 4)
    binc += b"\0" * ((4 - len(binc) % 4) % 4)
    total = 12 + 8 + len(js) + (8 + len(binc) if binc else 0)
    out = struct.pack("<III", 0x46546C67, 2, total) + struct.pack("<II", len(js), 0x4E4F534A) + js
    if binc:
        out += struct.pack("<II", len(binc), 0x004E4942) + binc
    open(path, "wb").write(out)


def acc_read(j, binc, ai):
    a = j["accessors"][ai]
    bv = j["bufferViews"][a["bufferView"]]
    fmt = CT[a["componentType"]]
    n = NC[a["type"]]
    csize = struct.calcsize(fmt)
    stride = bv.get("byteStride") or csize * n
    base = bv.get("byteOffset", 0) + a.get("byteOffset", 0)
    out = []
    for i in range(a["count"]):
        o = base + i * stride
        out.append(list(struct.unpack("<" + fmt * n, binc[o:o + csize * n])))
    return out


class Packer:
    def __init__(self):
        self.bin = bytearray()
        self.views, self.accs = [], []

    def add(self, rows, typ, comp=5126, target=None, minmax=False):
        fmt = CT[comp]
        while len(self.bin) % 4:
            self.bin.append(0)
        off = len(self.bin)
        for r in rows:
            self.bin += struct.pack("<" + fmt * len(r), *r)
        bv = {"buffer": 0, "byteOffset": off, "byteLength": len(self.bin) - off}
        if target:
            bv["target"] = target
        self.views.append(bv)
        acc = {"bufferView": len(self.views) - 1, "componentType": comp, "count": len(rows), "type": typ}
        if minmax and rows:
            acc["min"] = [min(r[k] for r in rows) for k in range(len(rows[0]))]
            acc["max"] = [max(r[k] for r in rows) for k in range(len(rows[0]))]
        self.accs.append(acc)
        return len(self.accs) - 1


def qrot(q, v):
    x, y, z, w = q
    vx, vy, vz = v
    tx, ty, tz = 2 * (y * vz - z * vy), 2 * (z * vx - x * vz), 2 * (x * vy - y * vx)
    return [vx + w * tx + (y * tz - z * ty), vy + w * ty + (z * tx - x * tz), vz + w * tz + (x * ty - y * tx)]


def finalize(src, dst, name, meta, raw_glb, mode="visual"):
    """Rebuild a clean, compact glTF: root -> parts (pivoted, flat normals) + locators."""
    j, binc = read_glb(src)
    raw_j, _ = read_glb(raw_glb)
    raw_mats = {m["name"]: m for m in raw_j.get("materials", [])}
    pivots = {k: s2g(v) for k, v in meta.get("pivots", {}).items()} if mode == "visual" else {}
    parents = meta.get("parents", {}) if mode == "visual" else {}
    anims = j.get("animations", []) if mode == "visual" else []
    if mode == "visual":
        # rigidly attached sub-parts of animated links are just nested children
        parents = dict(parents, **meta.get("rig", {}).get("attach", {}))

    keep = []  # (old node idx, node)
    for i, n in enumerate(j["nodes"]):
        if "mesh" not in n:
            continue
        nm = n.get("name", "mesh%d" % i)
        if nm.startswith("SOCKET_"):
            continue
        is_hull = nm.startswith("UCX_")
        if (mode == "visual") == is_hull:
            continue
        t = n.get("translation", [0, 0, 0])
        r = n.get("rotation", [0, 0, 0, 1])
        assert max(abs(c) for c in t) < 1e-5 and abs(r[3]) > 0.99999, "unexpected baked transform on %s" % nm
        keep.append((i, n))

    pk = Packer()
    mats, mat_map = [], {}

    def mat_index(old):  # dedupe by material name (bonedry emits one copy per link)
        if old is None:
            return None
        m = j["materials"][old]
        key = m.get("name", "mat%d" % old)
        if key not in mat_map:
            mat_map[key] = len(mats)
            mats.append(dict(raw_mats.get(key, m)))
        return mat_map[key]

    nodes = [{"name": name, "children": []}]
    name_to_new = {}
    report_parts = {}
    for old_i, n in keep:
        nm = n["name"]
        if mode == "hull":
            nm = "Hull_%02d" % len(report_parts)
        P = pivots.get(nm, [0.0, 0.0, 0.0])
        prims, tris = [], 0
        for p in j["meshes"][n["mesh"]]["primitives"]:
            pos = acc_read(j, binc, p["attributes"]["POSITION"])
            uv = acc_read(j, binc, p["attributes"]["TEXCOORD_0"]) if "TEXCOORD_0" in p["attributes"] else None
            idx = [r[0] for r in acc_read(j, binc, p["indices"])] if "indices" in p else list(range(len(pos)))
            fp, fn, fu = [], [], []
            if mode == "hull":  # collision: keep the welded, indexed hull (no normals needed)
                prims.append({"attributes": {"POSITION": pk.add(pos, "VEC3", target=34962, minmax=True)},
                              "indices": pk.add([[i] for i in idx], "SCALAR", comp=5123 if len(pos) < 65535 else 5125, target=34963),
                              "mode": 4})
                tris += len(idx) // 3
                continue
            for k in range(0, len(idx) - 2, 3):
                a, b, c = (pos[idx[k]], pos[idx[k + 1]], pos[idx[k + 2]])
                e1 = [b[q] - a[q] for q in range(3)]
                e2 = [c[q] - a[q] for q in range(3)]
                nx, ny, nz = e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0]
                ln = math.sqrt(nx * nx + ny * ny + nz * nz)
                if ln < 1e-14:
                    continue  # degenerate
                nrm = [nx / ln, ny / ln, nz / ln]
                for v in (idx[k], idx[k + 1], idx[k + 2]):
                    fp.append([pos[v][q] - P[q] for q in range(3)])
                    fn.append(nrm)
                    if uv:
                        fu.append(uv[v])
            tris += len(fp) // 3
            attrs = {"POSITION": pk.add(fp, "VEC3", target=34962, minmax=True),
                     "NORMAL": pk.add(fn, "VEC3", target=34962)}
            if fu and mode == "visual":
                attrs["TEXCOORD_0"] = pk.add(fu, "VEC2", target=34962)
            ind = list(range(len(fp)))
            comp = 5123 if len(fp) < 65535 else 5125
            prim = {"attributes": attrs, "indices": pk.add([[i] for i in ind], "SCALAR", comp=comp, target=34963), "mode": 4}
            if mode == "visual" and p.get("material") is not None:
                prim["material"] = mat_index(p["material"])
            prims.append(prim)
        mesh_i = len(j.get("_newmeshes", []))
        j.setdefault("_newmeshes", []).append({"name": nm, "primitives": prims})
        node = {"name": nm, "mesh": mesh_i}
        name_to_new[nm] = (len(nodes), old_i, P)
        nodes.append(node)
        report_parts[nm] = tris

    # hierarchy + translations
    def world_pivot(nm):
        return name_to_new[nm][2] if nm in name_to_new else [0.0, 0.0, 0.0]

    for nm, (ni, _, P) in name_to_new.items():
        par = parents.get(nm)
        pi = name_to_new[par][0] if par in name_to_new else 0
        PP = world_pivot(par) if par in name_to_new else [0.0, 0.0, 0.0]
        T = [P[q] - PP[q] for q in range(3)]
        if any(abs(c) > 1e-9 for c in T):
            nodes[ni]["translation"] = T
        nodes[pi].setdefault("children", []).append(ni)

    locs = {}
    if mode == "visual":
        for ln, spec in meta.get("locators", {}).items():
            at = s2g(spec["at"])
            par = spec.get("parent")
            pi = name_to_new[par][0] if par in name_to_new else 0
            PP = world_pivot(par) if par in name_to_new else [0.0, 0.0, 0.0]
            ln_node = {"name": ln, "translation": [at[q] - PP[q] for q in range(3)]}
            yaw = spec.get("yaw")
            if spec.get("face_center"):  # +Z of the locator points at the root origin (horizontal)
                yaw = math.degrees(math.atan2(-at[0], -at[2])) + spec.get("yaw_offset", 0)
            if yaw is not None:
                ln_node["rotation"] = [0.0, math.sin(math.radians(yaw) / 2), 0.0, math.cos(math.radians(yaw) / 2)]
            nodes.append(ln_node)
            nodes[pi].setdefault("children", []).append(len(nodes) - 1)
            locs[ln] = {"at_gltf": [round(c, 4) for c in at], "parent": par or name, "yaw": yaw}

    # animations (bonedry clips). bonedry keys every link in world space with its origin at the
    # asset origin; convert to the pivoted, nested hierarchy:
    #   world(t) = (T + R*P, R)   then   local = parent_world^-1 * world
    # and drop channels that never leave the rest pose.
    new_anims = []
    old_to_new = {old: (nm, ni, P) for nm, (ni, old, P) in name_to_new.items()}
    for an in anims:
        tr, rt, times = {}, {}, None
        for c in an["channels"]:
            tn = c["target"]["node"]
            if tn not in old_to_new:
                continue
            sm = an["samplers"][c["sampler"]]
            tm = [t[0] for t in acc_read(j, binc, sm["input"])]
            if times is None or len(tm) > len(times):
                times = tm
            vals = acc_read(j, binc, sm["output"])
            (tr if c["target"]["path"] == "translation" else rt if c["target"]["path"] == "rotation" else {})[old_to_new[tn][0]] = vals
        if times is None:
            continue
        nT = len(times)

        def fit(v, d):
            if v is None:
                return [d] * nT
            return v if len(v) == nT else [v[0]] * nT

        world = {}
        for nm, (ni, old, P) in name_to_new.items():
            R = [list(q) for q in fit(rt.get(nm), [0, 0, 0, 1])]
            T = fit(tr.get(nm), [0, 0, 0])
            world[nm] = ([[T[k][q] + qrot(R[k], P)[q] for q in range(3)] for k in range(nT)], R)

        def qmul(a, b):
            ax, ay, az, aw = a
            bx, by, bz, bw = b
            return [aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
                    aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz]

        chans, samps = [], []
        tin = None
        jtype = {jt["child"]: jt.get("type", "hinge") for jt in meta.get("rig", {}).get("joints", [])}
        driven = {c for c, t in jtype.items() if t != "fixed"}
        for nm, (ni, old, P) in name_to_new.items():
            if nm not in driven:
                continue  # fixed/attached links: rigid, no channels (removes XPBD compliance jitter)
            WT, WR = world[nm]
            par = parents.get(nm)
            if par in world:
                PT, PR = world[par] if par in driven else ([name_to_new[par][2]] * nT, [[0, 0, 0, 1]] * nT)
                LT, LR = [], []
                for k in range(nT):
                    inv = [-PR[k][0], -PR[k][1], -PR[k][2], PR[k][3]]
                    LT.append(qrot(inv, [WT[k][q] - PT[k][q] for q in range(3)]))
                    LR.append(qmul(inv, WR[k]))
                restT = [P[q] - name_to_new[par][2][q] for q in range(3)]
            else:
                LT, LR, restT = WT, WR, P
            for k in range(1, nT):  # keep quaternion hemisphere continuous
                if sum(LR[k][q] * LR[k - 1][q] for q in range(4)) < 0:
                    LR[k] = [-q for q in LR[k]]
            for path, vals, rest, typ in (("translation", LT, restT, "VEC3"), ("rotation", LR, [0, 0, 0, 1], "VEC4")):
                if path == "rotation":
                    moved = any(abs(abs(v[3]) - 1) > 1e-6 for v in vals)
                else:
                    moved = any(max(abs(v[q] - rest[q]) for q in range(3)) > 1e-6 for v in vals)
                if not moved:
                    continue
                if jtype.get(nm) in ("hinge", "ball") and path == "translation":
                    continue  # pivot == joint anchor: pure rotation (drop solver drift)
                if jtype.get(nm) == "slider" and path == "rotation":
                    continue
                if tin is None:
                    tin = pk.add([[t] for t in times], "SCALAR", minmax=True)
                oa = pk.add(vals, typ)
                samps.append({"input": tin, "output": oa, "interpolation": "LINEAR"})
                chans.append({"sampler": len(samps) - 1, "target": {"node": ni, "path": path}})
        if chans:
            new_anims.append({"name": an.get("name", "clip"), "channels": chans, "samplers": samps})

    out = {"asset": {"version": "2.0", "generator": "SHATTERDAY props build.py (sculta+hullyeah%s)" % ("+bonedry" if anims else "")},
           "scene": 0, "scenes": [{"name": name, "nodes": [0]}], "nodes": nodes,
           "meshes": j["_newmeshes"], "accessors": pk.accs, "bufferViews": pk.views,
           "buffers": [{"byteLength": len(pk.bin)}]}
    if mats:
        out["materials"] = mats
    if any("KHR_materials_emissive_strength" in m.get("extensions", {}) for m in mats):
        out["extensionsUsed"] = ["KHR_materials_emissive_strength"]
    if new_anims:
        out["animations"] = new_anims
    write_glb(dst, out, bytes(pk.bin))
    return report_parts, locs


def inspect(path):
    j, binc = read_glb(path)
    lo, hi = [1e9] * 3, [-1e9] * 3
    parts, tris = {}, 0

    def walk(ni, off):
        nonlocal tris
        n = j["nodes"][ni]
        t = n.get("translation", [0, 0, 0])
        w = [off[q] + t[q] for q in range(3)]
        if "mesh" in n:
            c = 0
            for p in j["meshes"][n["mesh"]]["primitives"]:
                a = j["accessors"][p["attributes"]["POSITION"]]
                for q in range(3):
                    lo[q] = min(lo[q], a["min"][q] + w[q])
                    hi[q] = max(hi[q], a["max"][q] + w[q])
                c += j["accessors"][p["indices"]]["count"] // 3
            parts[n["name"]] = c
            tris += c
        for ch in n.get("children", []):
            walk(ch, w)
    root = j["scenes"][0]["nodes"][0]
    walk(root, [0, 0, 0])
    empties = {}

    def walk2(ni, off):
        n = j["nodes"][ni]
        t = n.get("translation", [0, 0, 0])
        w = [off[q] + t[q] for q in range(3)]
        if "mesh" not in n and ni != root:
            empties[n["name"]] = [round(c, 3) for c in w]
        for ch in n.get("children", []):
            walk2(ch, w)
    walk2(root, [0, 0, 0])
    return {"root": j["nodes"][root]["name"], "tris": tris, "parts": parts, "locators": empties,
            "bbox_min": [round(c, 3) for c in lo], "bbox_max": [round(c, 3) for c in hi],
            "size": [round(hi[q] - lo[q], 3) for q in range(3)],
            "materials": [m["name"] for m in j.get("materials", [])],
            "animations": [a["name"] for a in j.get("animations", [])]}


# ---------------------------------------------------------------- pipeline
def run(cmd, cwd=None, inp=None):
    r = subprocess.run(cmd, cwd=cwd, input=inp, capture_output=True, text=True)
    if r.returncode != 0:
        raise RuntimeError("%s failed (%d):\n%s\n%s" % (cmd[0], r.returncode, r.stdout[-3000:], r.stderr[-3000:]))
    return r.stdout + r.stderr


def parse_meta(text):
    js = "\n".join(l[2:] for l in text.splitlines() if l.startswith("#@"))
    js = re.sub(r"#.*", "", js)
    return json.loads(js) if js.strip() else {}


def glb_tris(path):
    j, _ = read_glb(path)
    t = 0
    for n in j["nodes"]:
        if "mesh" in n and not n.get("name", "").startswith("UCX_"):
            for p in j["meshes"][n["mesh"]]["primitives"]:
                t += j["accessors"][p["indices"]]["count"] // 3
    return t


def mesh_names(path):
    j, _ = read_glb(path)
    return [n["name"] for n in j["nodes"] if "mesh" in n and not n["name"].startswith("UCX_")]


def build(src):
    folder = os.path.basename(os.path.dirname(src))
    name = os.path.splitext(os.path.basename(src))[0]
    text = open(src).read()
    meta = parse_meta(text)
    budget = meta.get("budget", 3000)
    bd = os.path.join(BUILD, folder)
    os.makedirs(bd, exist_ok=True)
    os.makedirs(os.path.join(MODELS, folder), exist_ok=True)
    script = open(PALETTE).read() + "\n" + text
    sfile = os.path.join(bd, name + ".expanded.sculta")
    open(sfile, "w").write(script)
    raw = os.path.join(bd, name + ".raw.glb")
    log = run(["sculta", "eval", "--strict", "--scene", "--out", raw, sfile])
    raw_tris = glb_tris(raw)

    clean = os.path.join(bd, name + ".clean.glb")
    pipe = 'a = load("%s") | weld(preserve_parts=true) | repair_non_manifold() | fix_normals() | rotate(z=180)' % raw
    if raw_tris > budget:
        pipe += " | decimate(tris=%d)" % int(budget * 0.97)
    pipe += " | uv_pack(angle=45, margin=0.01)"
    hlog = run(["hullyeah", "eval", "-e", pipe, "--glb", clean, "--png", os.path.join(bd, name + ".hullyeah_qc.png")])

    outputs = []
    if "hull" in meta:
        h = meta["hull"]
        hull_raw = os.path.join(bd, name + ".hulls.glb")
        hsrc = clean
        if "proxy" in h:  # merge the named parts into one solid so hulls span the whole body
            proxy = os.path.join(bd, name + ".proxy.glb")
            pscript = script + "\nCollisionProxy = union([%s])\n" % ", ".join(h["proxy"])
            open(os.path.join(bd, name + ".proxy.sculta"), "w").write(pscript)
            run(["sculta", "eval", "--strict", "--out", proxy, "-"], inp=pscript)
            hsrc = os.path.join(bd, name + ".proxy.clean.glb")
            run(["hullyeah", "eval", "-e", 'a = load("%s") | weld() | fix_normals() | rotate(z=180)' % proxy, "--glb", hsrc])
        hp = 'a = load("%s") | decompose(max_hulls=%d, concavity=%s, max_verts=%d)' % (
            hsrc, h.get("max_hulls", 8), h.get("concavity", 0.05), h.get("max_verts", 32))
        hlog += run(["hullyeah", "eval", "-e", hp, "--glb", hull_raw, "--png", os.path.join(PREVIEWS, name + "_Collision.png")])
        cdst = os.path.join(MODELS, folder, name + "_Collision.glb")
        finalize(hull_raw, cdst, name + "_Collision", meta, raw, mode="hull")
        outputs.append(cdst)

    src_glb = clean
    if "rig" in meta:
        rg = meta["rig"]
        parts = mesh_names(clean)
        js = []
        children = set()
        for jt in rg["joints"]:
            s = 'joint("%s", parent="%s", child="%s", type="%s"' % (jt["name"], jt["parent"], jt["child"], jt.get("type", "hinge"))
            if "anchor" in jt:
                s += ", anchor=(%g,%g,%g)" % tuple(s2bd(jt["anchor"]))
            if "axis" in jt:
                s += ", axis=(%g,%g,%g)" % tuple(s2bd(jt["axis"]))
            if "range" in jt:
                s += ", range=(%g,%g)" % tuple(jt["range"])
            js.append(s + ")")
            children.add(jt["child"])
        for ia_, pa in enumerate(parts):  # parts interpenetrate by design (toy kitbash); lint motion only
            for pb in parts[ia_ + 1:]:
                js.append('contact_exclude("%s", "%s")' % (pa, pb))
        for p, par in rg.get("attach", {}).items():
            js.append('joint("att_%s", parent="%s", child="%s", type="fixed")' % (p, par, p))
            children.add(p)
        for p in parts:
            if p != rg["root"] and p not in children:
                js.append('joint("fix_%s", parent="%s", child="%s", type="fixed")' % (p, rg["root"], p))
        c = rg["clip"]
        acts = " | ".join('actuate("%s", from=%g, to=%g, ease="%s"%s%s)' % (
            a["joint"], a["from"], a["to"], a.get("ease", "smoothstep"),
            ", continuous=true" if a.get("continuous") else "", ", cyclic=true" if a.get("cyclic") else "")
            for a in c["actuate"])
        bscript = 'rig = load() | rig_from_parts(root="%s", name="%s")\n  | %s\nclip = rig | animate(name="%s", duration=%g, fps=%d, loop=%s)\n  | %s\n' % (
            rg["root"], name, "\n  | ".join(js), c["name"], c.get("duration", 1.0), c.get("fps", 30),
            "true" if c.get("loop", True) else "false", acts)
        open(os.path.join(bd, name + ".bonedry"), "w").write(bscript)
        rigged = os.path.join(bd, name + ".unity.glb")
        hlog += run(["bonedry", "eval", "--in", clean, "-e", bscript, "--out", rigged,
                     "--out", os.path.join(PREVIEWS, name + "_anim.png")], cwd=bd)
        src_glb = rigged
        dst = os.path.join(MODELS, folder, name + ".unity.glb")
    else:
        dst = os.path.join(MODELS, folder, name + ".glb")
    parts, locs = finalize(src_glb, dst, name, meta, raw)
    outputs.insert(0, dst)

    # preview of the exported (final) model
    prev = os.path.join(PREVIEWS, name + ".png")
    run(["sculta", "eval", "--no-strict", "--scene", "--allow-import-dir", os.path.dirname(dst),
         "--render", prev, "--size", "768", "-"], inp='x = load("%s")\n' % dst)
    if meta.get("preview_hide"):  # extra cutaway render from source with some parts removed
        cut = script + "\n" + "\n".join('del("%s")' % n for n in meta["preview_hide"]) + "\n"
        run(["sculta", "eval", "--scene", "--render", os.path.join(PREVIEWS, name + "_cutaway.png"),
             "--view", "iso", "--size", "768", "-"], inp=cut)
    rep = inspect(dst)
    rep.update({"folder": folder, "path": os.path.relpath(dst, REPO), "budget": budget, "raw_tris": raw_tris,
                "outputs": [os.path.relpath(o, REPO) for o in outputs], "notes": meta.get("notes", ""),
                "kind": meta.get("kind", "ground")})
    # convention checks
    warn = []
    if rep["tris"] > budget:
        warn.append("over budget %d > %d" % (rep["tris"], budget))
    if rep["kind"] == "tool":
        mz = rep["locators"].get("Muzzle")
        if not mz or mz[2] <= 0:
            warn.append("Muzzle missing or not on +Z")
    elif rep["kind"] in ("ground",):
        if abs(rep["bbox_min"][1]) > 0.02:
            warn.append("base not at y=0 (min y %.3f)" % rep["bbox_min"][1])
        cx = (rep["bbox_min"][0] + rep["bbox_max"][0]) / 2
        cz = (rep["bbox_min"][2] + rep["bbox_max"][2]) / 2
        if not meta.get("allow_offcentre") and (abs(cx) > 0.15 * max(rep["size"]) or abs(cz) > 0.15 * max(rep["size"])):
            warn.append("origin off-centre (%.2f, %.2f)" % (cx, cz))
    for need in meta.get("require", []):
        if need not in rep["parts"] and need not in rep["locators"]:
            warn.append("missing node %s" % need)
    rep["warnings"] = warn
    json.dump(rep, open(os.path.join(bd, name + ".report.json"), "w"), indent=1)
    return rep


def main(args):
    srcs = []
    for folder in ["Tools", "Vehicles", "Ores", "Station", "Hub", "Buddies", "Poppers", "Cannons", "World", "Curios"]:
        d = os.path.join(HERE, folder)
        if not os.path.isdir(d):
            continue
        for f in sorted(os.listdir(d)):
            if f.endswith(".sculta"):
                n = f[:-7]
                if not args or n in args or folder in args:
                    srcs.append(os.path.join(d, f))
    ok = True
    for s in srcs:
        n = os.path.basename(s)[:-7]
        try:
            r = build(s)
            print("%-22s tris=%5d/%-5d raw=%5d size=%s parts=%d locs=%s %s" % (
                n, r["tris"], r["budget"], r["raw_tris"], r["size"], len(r["parts"]), list(r["locators"]),
                ("WARN " + "; ".join(r["warnings"])) if r["warnings"] else "ok"))
        except Exception as e:
            ok = False
            print("%-22s FAILED: %s" % (n, e))
    return 0 if ok else 1


if __name__ == "__main__" and sys.argv[1:] == ["--md"]:
    print(write_props_md())
    sys.exit(0)


# ---------------------------------------------------------------- PROPS.md
ORDER = ["Tools", "Vehicles", "Ores", "Station", "Hub", "Buddies", "Poppers", "Cannons", "World", "Curios"]


def write_props_md(path=os.path.join(REPO, "art", "models", "PROPS.md")):
    reps = {}
    for folder in ORDER:
        d = os.path.join(BUILD, folder)
        if not os.path.isdir(d):
            continue
        for f in sorted(os.listdir(d)):
            if f.endswith(".report.json"):
                r = json.load(open(os.path.join(d, f)))
                reps.setdefault(folder, []).append(r)
    total = sum(r["tris"] for rs in reps.values() for r in rs)
    n = sum(len(rs) for rs in reps.values())
    L = ["# SHATTERDAY — Prop models", "",
         "Generated by `art/models/src/props/build.py` (do not hand-edit the tables; rebuild instead).",
         "%d models, %d triangles total. Previews: `art/models/previews/<Name>.png` (front / right / top / iso of the *exported* file)," % (n, total),
         "plus `<Name>_anim.png` (bonedry 8-frame contact sheet) for rigged props, `<Name>_cutaway.png` for the room, `Teacup_Collision.png` for the hulls.", "",
         "## Pipeline", "",
         "1. **sculta** — `art/models/src/props/<Folder>/<Name>.sculta` (+ shared `_palette.sculta`), strict watertight parts, one named part per material.",
         "2. **hullyeah** — weld / repair_non_manifold / fix_normals, `rotate(z=180)` (front → glTF +Z), `decimate(tris=budget)` only when over budget, `uv_pack`; Teacup also gets `decompose` convex hulls from a merged proxy.",
         "3. **bonedry** (only props with moving parts) — `rig_from_parts` + hinge joints + one clip, exported with the `.unity.glb` addon.",
         "4. **finalize** (`build.py`, stdlib) — root node named after the asset, per-part pivots, child nesting, empty locator nodes, flat per-face normals,",
         "   material definitions restored from sculta (incl. `KHR_materials_emissive_strength`), bonedry clips converted to pivot-relative local tracks (rest/identity channels dropped).",
         "5. Re-inspection: tri count vs budget, bbox / ground contact / origin, required part + locator names, preview render of the final file.", "",
         "Rebuild everything: `python3 art/models/src/props/build.py` · one asset or folder: `build.py Teacup` / `build.py Cannons` (cannon sources are generated by `Cannons/_gen.py`).", "",
         "## Conventions", "",
         "- Metres, glTF Y-up, **front = +Z** (glTFast keeps +Z as Unity forward). Flat colours only: named PBR materials, roughness ≈ 0.8, no textures (UV0 is still packed by hullyeah on static props; bonedry-rigged `.unity.glb` files carry no UVs).",
         "- Emissive only on glowing bits (`Glow*`, `ScreenGlow`, `Ore_*`, `GlowSun`, `GlowVoid`, `Blueprint`). Glass uses alpha BLEND.",
         "- Faceted look: every triangle has its own vertices + face normal (so mesh tools report the visual meshes as `open`; the sculta sources and the collision hulls are watertight).",
         "- **Held tools**: origin = grip centre, business end along +Z, empty `Muzzle` at the tip.",
         "- **Ground props / station props / cannons / ores / poppers**: origin = base centre on y = 0. Floating things (buddies, BurrowRocket, TurnipExterior): origin = body centre.",
         "- Moving parts are separate child nodes whose origin is the hinge (`Bit`, `Leg_0..2`, `Ramp`, `Rotor`, `Turret`, `Barrel`, `Lever`, `Hatch_L/R`, doors, lids).",
         "- Empties (locators) are plain child transforms; some carry a yaw (`Spot_*`, `*Spot`) so their +Z faces the way the prop/user should face.",
         "- Animation clips (bonedry, `.unity.glb` only): `Spin` (TwirlyDrill bit), `Deploy` (Teacup legs, 75° folded → 0° deployed = rest pose), `Spin` (buddy rotors), `Bore` (MoleMachine drill), `Swirl` (GulpSeed ring), `Fire` (cannon barrel pitch kick). Rest pose of every file = the modelled pose, so code can also drive the pivots directly.", ""]
    for folder in ORDER:
        rs = reps.get(folder)
        if not rs:
            continue
        L += ["## %s" % folder, "", "| Model | Tris / budget | Size x·y·z (m) | Parts | Locators | Clip | Notes |", "|---|---|---|---|---|---|---|"]
        for r in rs:
            outs = "<br>".join("`%s`" % o.replace("Shatterday/Assets/Shatterday/Models/", "Models/") for o in r["outputs"])
            parts = ", ".join("`%s`" % p for p in sorted(r["parts"]))
            locs = ", ".join("`%s`" % p for p in r["locators"]) or "—"
            clip = ", ".join(r["animations"]) or "—"
            warn = (" ⚠ " + "; ".join(r["warnings"])) if r["warnings"] else ""
            L.append("| %s | %d / %d | %s | %s | %s | %s | %s%s |" % (outs, r["tris"], r["budget"], " × ".join("%.2f" % v for v in r["size"]),
                                                                    parts, locs, clip, r["notes"].replace("|", "/"), warn))
        L.append("")
    L += ["## Known limitations", "",
          "- bonedry's `.unity.glb` export drops UV0 and places every link origin at the asset origin; `build.py` re-pivots the nodes and rewrites the clip tracks, so pivots and clips are correct, but rigged props have no UVs (not needed for flat colours).",
          "- Turnip room `Spot_*` placements are suggestions only; nothing is placed in the room file itself.",
          "- TurnipExterior is ~36 m tall including the leaf panels (bulb + ring ≈ 24 m wide).",
          "- Previews are sculta's flat studio render: emissive materials read brighter/whiter there than in URP with bloom.", ""]
    open(path, "w").write("\n".join(L))
    return path


if __name__ == "__main__":
    rc = main(sys.argv[1:])
    print("PROPS.md ->", write_props_md())
    sys.exit(rc)
