#!/usr/bin/env python3
"""static_fix.py — finalize a static (unrigged) prop after Hullyeah cleanup.

Hullyeah writes cleaned meshes (welded, UVs) but flattens Sculta's node hierarchy / pivots and
smooths normals. This pass takes the cleaned meshes, re-applies the Sculta node tree + pivots,
re-flattens normals (faceted look), optionally merges helper parts into one multi-material mesh,
and applies material overrides (emissive / alpha).

Usage: static_fix.py config.json sculta.glb hullyeah.glb out.glb
config: {"merge": {"Pupil": ["Pupil", "Pupil_Glint"]}, "materials": {"Grumble_Iris": {"emissive": [..]}},
         "root": "GrumbleEye"}
"""
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from glb import Writer, accessor, read_glb, vcross, vnorm, vsub  # noqa: E402


def main(cfg_path, sculta_glb, hull_glb, out):
    cfg = json.load(open(cfg_path))
    sj, sb = read_glb(sculta_glb)
    hj, hb = read_glb(hull_glb)
    hacc = lambda i: accessor(hj, hb, i)  # noqa: E731
    # cleaned geometry by node name (world space, glTF Y-up)
    geo = {}
    for n in hj['nodes']:
        if 'mesh' not in n:
            continue
        prims = []
        for p in hj['meshes'][n['mesh']]['primitives']:
            m = hj['materials'][p['material']]
            pos = hacc(p['attributes']['POSITION'])
            uv = hacc(p['attributes']['TEXCOORD_0']) if 'TEXCOORD_0' in p['attributes'] else None
            idx = hacc(p['indices'])
            prims.append((m, pos, uv, idx))
        geo[n['name']] = prims
    # Hullyeah names a single-part asset after the file, not the part: map it back
    smesh = [n['name'] for n in sj['nodes'] if 'mesh' in n]
    if len(geo) == 1 and len(smesh) == 1 and smesh[0] not in geo:
        geo = {smesh[0]: next(iter(geo.values()))}
    # sculta node tree (translations only: Sculta pivots are translations)
    snodes = sj['nodes']
    parent = {c: i for i, n in enumerate(snodes) for c in n.get('children', [])}

    def world_t(i):
        t = snodes[i].get('translation', [0, 0, 0])
        if i in parent:
            pt = world_t(parent[i])
            return [t[0] + pt[0], t[1] + pt[1], t[2] + pt[2]]
        return list(t)

    merged_into = {}
    for tgt, srcs in cfg.get('merge', {}).items():
        for s in srcs:
            merged_into[s] = tgt
    W = Writer()
    W.js['asset']['generator'] = 'SHATTERDAY static_fix.py (Sculta -> Hullyeah -> static_fix)'
    W.js['asset']['extras'] = {'up': 'Y', 'forward': '+Z', 'units': 'm'}
    mats = {}
    movr = cfg.get('materials', {})

    def mat_index(m):
        if m['name'] in mats:
            return mats[m['name']]
        pbr = dict(m.get('pbrMetallicRoughness', {}))
        o = movr.get(m['name'], {})
        base = list(pbr.get('baseColorFactor', [1, 1, 1, 1]))
        mm = {'name': m['name'], 'pbrMetallicRoughness': {
            'baseColorFactor': base, 'metallicFactor': o.get('metallic', pbr.get('metallicFactor', 0.0)),
            'roughnessFactor': o.get('roughness', pbr.get('roughnessFactor', 0.8))}}
        em = o.get('emissive', m.get('emissiveFactor'))
        if em:
            mm['emissiveFactor'] = em
        if 'alpha' in o:
            base[3] = o['alpha']
            mm['alphaMode'] = 'BLEND'
        mats[m['name']] = len(W.js['materials'])
        W.js['materials'].append(mm)
        return mats[m['name']]

    def build_mesh(name, pivot, part_names):
        prims = []
        tris = 0
        by_mat = {}
        for pn in part_names:
            for m, pos, uv, idx in geo[pn]:
                g = by_mat.setdefault(m['name'], {'m': m, 'p': [], 'n': [], 'uv': []})
                for f in range(0, len(idx), 3):
                    tri = [tuple(pos[v][k] - pivot[k] for k in range(3)) for v in idx[f:f + 3]]
                    fn = vnorm(vcross(vsub(tri[1], tri[0]), vsub(tri[2], tri[0])))
                    for k, v in enumerate(idx[f:f + 3]):
                        g['p'].append(tri[k])
                        g['n'].append(fn)
                        g['uv'].append(uv[v] if uv else (0.0, 0.0))
        for mn, g in by_mat.items():
            attrs = {'POSITION': W.add(g['p'], 'VEC3', target=34962, minmax=True),
                     'NORMAL': W.add(g['n'], 'VEC3', target=34962),
                     'TEXCOORD_0': W.add(g['uv'], 'VEC2', target=34962)}
            prims.append({'attributes': attrs, 'material': mat_index(g['m']), 'mode': 4})
            tris += len(g['p']) // 3
        W.js['meshes'].append({'name': name, 'primitives': prims})
        return len(W.js['meshes']) - 1, tris

    stats = {}

    def emit(i, parent_world):
        n = snodes[i]
        name = n['name']
        if name in merged_into and merged_into[name] != name:
            return None
        wt = world_t(i)
        lt = [wt[k] - parent_world[k] for k in range(3)]
        node = {'name': name}
        if any(abs(v) > 1e-9 for v in lt) and not cfg.get('zero_pivots'):
            node['translation'] = lt
        if 'mesh' in n:
            parts = cfg.get('merge', {}).get(name, [name])
            mi, tris = build_mesh(name, wt, parts)
            node['mesh'] = mi
            stats[name] = tris
        idx = len(W.js['nodes'])
        W.js['nodes'].append(node)
        kids = [emit(c, wt) for c in n.get('children', [])]
        kids = [k for k in kids if k is not None]
        if kids:
            W.js['nodes'][idx]['children'] = kids
        return idx

    roots = [i for i in range(len(snodes)) if i not in parent]
    W.js['nodes'].append({'name': cfg['root'], 'children': []})
    for r in roots:
        k = emit(r, [0, 0, 0])
        if k is not None:
            W.js['nodes'][0]['children'].append(k)
    # collapse a redundant single child with the same name as root
    W.save(out)
    print(json.dumps({'out': out, 'tris': stats, 'total': sum(stats.values())}))


if __name__ == '__main__':
    main(*sys.argv[1:5])
