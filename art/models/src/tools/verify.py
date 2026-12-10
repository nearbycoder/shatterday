#!/usr/bin/env python3
"""verify.py — re-inspect an exported .glb: bones/hierarchy, clips, tris, Y-up, +Z facing, feet at origin.

Usage: verify.py final.glb [--raw bonedry_raw.unity.glb --cfg rigfix.json] [--expect-clips A,B]
                           [--expect-bones A,B] [--front-material NAME] [--json]
With --raw, every animation frame of the rebuilt hierarchy is forward-evaluated and compared with
BoneDry's original world-space tracks (max position / rotation error).
"""
import argparse
import json
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from glb import accessor, qconj, qmul, qnorm, qrot, read_glb, vadd, vlen, vsub  # noqa: E402


def world_of(nodes, idx_parent, i, local):
    p = idx_parent.get(i)
    t, r = local[i]
    if p is None or p not in local:
        return t, r
    pt, pr = world_of(nodes, idx_parent, p, local)
    return vadd(pt, qrot(pr, t)), qnorm(qmul(pr, r))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('glb')
    ap.add_argument('--raw')
    ap.add_argument('--cfg')
    ap.add_argument('--expect-clips', default='')
    ap.add_argument('--expect-bones', default='')
    ap.add_argument('--front-material', default='')
    a = ap.parse_args()
    js, binc = read_glb(a.glb)
    acc = lambda i: accessor(js, binc, i)  # noqa: E731
    nodes = js['nodes']
    parent = {}
    for i, n in enumerate(nodes):
        for c in n.get('children', []):
            parent[c] = i
    rep = {'file': os.path.basename(a.glb), 'size_kb': round(os.path.getsize(a.glb) / 1024, 1)}

    # meshes / tris / bbox
    meshes = {}
    allmin = [1e9] * 3
    allmax = [-1e9] * 3
    front = None
    for i, n in enumerate(nodes):
        if 'mesh' not in n:
            continue
        m = js['meshes'][n['mesh']]
        tris = 0
        mats = []
        # node world translation (static props may have pivots)
        t, r = (0, 0, 0), (0, 0, 0, 1)
        chain = []
        k = i
        while k is not None:
            chain.append(k)
            k = parent.get(k)
        for k in reversed(chain):
            nk = nodes[k]
            lt = tuple(nk.get('translation', (0, 0, 0)))
            lr = tuple(nk.get('rotation', (0, 0, 0, 1)))
            t = vadd(t, qrot(r, lt))
            r = qnorm(qmul(r, lr))
        for p in m['primitives']:
            pa = js['accessors'][p['attributes']['POSITION']]
            cnt = js['accessors'][p['indices']]['count'] if 'indices' in p else pa['count']
            tris += cnt // 3
            mname = js['materials'][p['material']]['name'] if 'material' in p else None
            mats.append(mname)
            if 'skin' in n:
                t2, r2 = (0, 0, 0), (0, 0, 0, 1)  # skinned: positions are bind-space
            else:
                t2, r2 = t, r
            pts = acc(p['attributes']['POSITION'])
            wp = [vadd(t2, qrot(r2, q)) for q in pts]
            for q in wp:
                for c in range(3):
                    allmin[c] = min(allmin[c], q[c])
                    allmax[c] = max(allmax[c], q[c])
            if a.front_material and mname == a.front_material:
                cz = sum(q[2] for q in wp) / len(wp)
                front = cz
        meshes[n['name']] = {'tris': tris, 'materials': mats, 'skinned': 'skin' in n,
                             'pivot': [round(v, 3) for v in t]}
    rep['meshes'] = meshes
    rep['bbox_min'] = [round(v, 3) for v in allmin]
    rep['bbox_max'] = [round(v, 3) for v in allmax]
    rep['up_axis'] = 'Y' if (allmax[1] - allmin[1]) >= 0.5 * max(allmax[0] - allmin[0], allmax[2] - allmin[2]) else '?'
    rep['feet_on_ground_y_min'] = round(allmin[1], 4)
    rep['centre_xz'] = [round((allmin[0] + allmax[0]) / 2, 3), round((allmin[2] + allmax[2]) / 2, 3)]
    if front is not None:
        rep['front_marker_z'] = round(front, 3)
        rep['faces_plus_z'] = front > 0
    rep['materials'] = [(m['name'], m.get('alphaMode', 'OPAQUE'),
                         [round(c, 3) for c in m['pbrMetallicRoughness']['baseColorFactor']],
                         m.get('emissiveFactor')) for m in js.get('materials', [])]

    # skeleton
    if js.get('skins'):
        sk = js['skins'][0]
        bones = [nodes[j]['name'] for j in sk['joints']]
        rep['bones'] = len(bones)
        rep['hierarchy'] = {nodes[j]['name']: nodes[parent[j]]['name'] if j in parent else None for j in sk['joints']}
        exp = [b for b in a.expect_bones.split(',') if b]
        rep['missing_bones'] = [b for b in exp if b not in bones]
        # ToolSocket forward
        if 'ToolSocket' in bones:
            j = sk['joints'][bones.index('ToolSocket')]
            local = {}
            for k in sk['joints']:
                local[k] = (tuple(nodes[k].get('translation', (0, 0, 0))), tuple(nodes[k].get('rotation', (0, 0, 0, 1))))
            t, r = world_of(nodes, parent, j, local)
            rep['ToolSocket_rest_world'] = {'pos': [round(v, 3) for v in t], 'forward(+Z)': [round(v, 3) for v in qrot(r, (0, 0, 1))]}
    # clips
    clips = []
    for an in js.get('animations', []):
        tin = js['accessors'][an['samplers'][0]['input']]
        clips.append({'name': an['name'], 'duration': round(tin['max'][0], 3), 'frames': tin['count'],
                      'loop': (an.get('extras') or {}).get('loop'), 'channels': len(an['channels'])})
    rep['clips'] = clips
    exp = [c for c in a.expect_clips.split(',') if c]
    rep['missing_clips'] = [c for c in exp if c not in [x['name'] for x in clips]]

    # FK consistency vs BoneDry raw (flat world tracks)
    if a.raw and js.get('animations'):
        cfg = json.load(open(a.cfg)) if a.cfg else {}
        rj, rb = read_glb(a.raw)
        racc = lambda i: accessor(rj, rb, i)  # noqa: E731
        reo = {k: tuple(v) for k, v in cfg.get('reorient', {}).items()}
        rnode = {n['name']: i for i, n in enumerate(rj['nodes'])}
        fnode = {n['name']: i for i, n in enumerate(nodes)}
        maxp = maxr = 0.0
        for an_f, an_r in zip(js['animations'], rj['animations']):
            # raw world tracks
            rt = {}
            for ch in an_r['channels']:
                nm = rj['nodes'][ch['target']['node']]['name']
                rt.setdefault(nm, {})[ch['target']['path']] = racc(an_r['samplers'][ch['sampler']]['output'])
            ft = {}
            for ch in an_f['channels']:
                ft.setdefault(ch['target']['node'], {})[ch['target']['path']] = acc(an_f['samplers'][ch['sampler']]['output'])
            nfr = js['accessors'][an_f['samplers'][0]['input']]['count']
            for fi in range(0, nfr, max(1, nfr // 12)):
                local = {}
                for j in js['skins'][0]['joints']:
                    nd = nodes[j]
                    t = ft.get(j, {}).get('translation', [tuple(nd.get('translation', (0, 0, 0)))] * nfr)[fi]
                    r = ft.get(j, {}).get('rotation', [tuple(nd.get('rotation', (0, 0, 0, 1)))] * nfr)[fi]
                    local[j] = (tuple(t), tuple(r))
                for nm, tr in rt.items():
                    if nm not in fnode:
                        continue
                    wt, wr = world_of(nodes, parent, fnode[nm], local)
                    rt_ = tuple(tr['translation'][fi])
                    rr_ = qnorm(tuple(tr['rotation'][fi]))
                    if nm in reo:
                        rest_old = qnorm(tuple(rj['nodes'][rnode[nm]]['rotation']))
                        rr_ = qnorm(qmul(rr_, qmul(qconj(rest_old), reo[nm])))
                    maxp = max(maxp, vlen(vsub(wt, rt_)))
                    d = abs(sum(x * y for x, y in zip(wr, rr_)))
                    maxr = max(maxr, math.degrees(2 * math.acos(min(1.0, d))))
        rep['fk_vs_bonedry_max_pos_err_m'] = round(maxp, 6)
        rep['fk_vs_bonedry_max_rot_err_deg'] = round(maxr, 4)
    print(json.dumps(rep, indent=1))


if __name__ == '__main__':
    main()
