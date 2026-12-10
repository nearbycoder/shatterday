#!/usr/bin/env python3
"""rigfix.py — Unity-ready post-process for BoneDry `.unity.glb` exports.

BoneDry 0.2 writes skeleton links as a *flat* list of world-space nodes (parent stored in
`extras.bonedry_parent`), one skinned mesh per source part, and plain PBR materials
(no alphaMode / emissive). This pass is purely a re-expression of the same data:

  1. rebuilds the real bone hierarchy (rest TRS + every animation key converted world -> local),
  2. optionally re-orients socket bones (e.g. ToolSocket so +Z points down the tool barrel),
  3. restricts per-part skin influences (rigid pieces -> 1 bone, no Root influence, ...),
  4. re-flattens normals (faceted low-poly look) and merges parts into one skinned mesh per LOD
     (`<Name>_LOD0`, `<Name>_LOD1`) with one primitive per material, sharing one skin,
  5. restores material alphaMode / emissive and tags animation loop flags in `extras`.

Usage: rigfix.py config.json in.unity.glb out.unity.glb
"""
import json
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from glb import (Writer, accessor, hemi, inv_bind, qconj, qmul, qnorm, qrot, read_glb, vadd,  # noqa: E402
                 vcross, vdot, vlen, vnorm, vsub, zup_to_gltf)


def seg_dist(p, a, b):
    ab = vsub(b, a)
    l2 = vdot(ab, ab)
    t = 0.0 if l2 < 1e-12 else max(0.0, min(1.0, vdot(vsub(p, a), ab) / l2))
    return vlen(vsub(p, vadd(a, tuple(c * t for c in ab))))


def main(cfg_path, src, dst):
    cfg = json.load(open(cfg_path))
    js, binc = read_glb(src)
    acc = lambda i: accessor(js, binc, i)  # noqa: E731
    nodes = js['nodes']

    # ---------------------------------------------------------------- skeleton
    skins = js.get('skins', [])
    assert skins, 'no skins in input'
    joints = skins[0]['joints']
    for s in skins:
        assert s['joints'] == joints, 'skins must share the joint list'
    bone_names = [nodes[j]['name'] for j in joints]
    bidx = {n: i for i, n in enumerate(bone_names)}
    parent = {}
    for j in joints:
        n = nodes[j]
        p = (n.get('extras') or {}).get('bonedry_parent')
        parent[n['name']] = p
    rest_t = {nodes[j]['name']: tuple(nodes[j].get('translation', (0, 0, 0))) for j in joints}
    rest_r = {nodes[j]['name']: qnorm(tuple(nodes[j].get('rotation', (0, 0, 0, 1)))) for j in joints}

    # re-orientation of selected bones (desired glTF-world rest rotation)
    delta = {}
    for name, q_new in cfg.get('reorient', {}).items():
        q_new = qnorm(tuple(q_new))
        delta[name] = qmul(qconj(rest_r[name]), q_new)
        rest_r[name] = q_new

    def to_local(name, wt, wr):
        p = parent[name]
        if p is None:
            return wt, wr
        pt, pr = wt_cache[p], wr_cache[p]
        return qrot(qconj(pr), vsub(wt, pt)), qnorm(qmul(qconj(pr), wr))

    wt_cache, wr_cache = rest_t, rest_r
    rest_local = {n: to_local(n, rest_t[n], rest_r[n]) for n in bone_names}

    # bone segments (glTF space) for weight fallback
    segs = {}
    for b in cfg['bones']:
        segs[b['name']] = (zup_to_gltf(b['head']), zup_to_gltf(b['tail']))

    # ---------------------------------------------------------------- animations
    anims_out = []
    for an in js.get('animations', []):
        tr = {}
        times = None
        for ch in an['channels']:
            smp = an['samplers'][ch['sampler']]
            nname = nodes[ch['target']['node']]['name']
            if times is None:
                times = acc(smp['input'])
            tr.setdefault(nname, {})[ch['target']['path']] = acc(smp['output'])
        nf = len(times)
        local_tracks = {}
        for fi in range(nf):
            wt_cache = {}
            wr_cache = {}
            for n in bone_names:
                t = tuple(tr.get(n, {}).get('translation', [rest_t[n]] * nf)[fi])
                r = qnorm(tuple(tr.get(n, {}).get('rotation', [rest_r[n]] * nf)[fi]))
                if n in delta:
                    r = qnorm(qmul(r, delta[n]))
                wt_cache[n] = t
                wr_cache[n] = r
            for n in bone_names:
                lt, lr = to_local(n, wt_cache[n], wr_cache[n])
                d = local_tracks.setdefault(n, {'t': [], 'r': []})
                d['r'].append(hemi(lr, d['r'][-1] if d['r'] else None))
                d['t'].append(lt)
        anims_out.append((an.get('name', 'Clip'), times, local_tracks))
    wt_cache, wr_cache = rest_t, rest_r

    # ---------------------------------------------------------------- meshes
    mats_src = js.get('materials', [])
    lod_tag = cfg.get('lod_tag', '_Lod1x')
    default_excl = set(cfg.get('exclude_bones', []))
    part_cfg = cfg.get('parts', {})
    groups = {0: {}, 1: {}}   # lod -> material name -> lists
    attached = {}
    mat_info = {}
    for n in nodes:
        if 'mesh' not in n or 'skin' not in n:
            continue
        pname = n['name']
        lod = 1 if pname.endswith(lod_tag) else 0
        base = pname[:-len(lod_tag)] if lod else pname
        pc = part_cfg.get(base, {})
        if 'attach' in pc:
            if lod == 0:
                bone = pc['attach']
                bt, br = rest_t[bone], rest_r[bone]
                for prim in js['meshes'][n['mesh']]['primitives']:
                    mname = mats_src[prim['material']]['name']
                    mat_info.setdefault(mname, mats_src[prim['material']])
                    pos = acc(prim['attributes']['POSITION'])
                    idx = acc(prim['indices'])
                    g = attached.setdefault(base, {'bone': bone, 'mat': mname, 'p': [], 'n': []})
                    for f in range(0, len(idx), 3):
                        tri = [qrot(qconj(br), vsub(pos[v], bt)) for v in idx[f:f + 3]]
                        fn = vnorm(vcross(vsub(tri[1], tri[0]), vsub(tri[2], tri[0])))
                        for q in tri:
                            g['p'].append(q)
                            g['n'].append(fn)
            continue
        if 'rigid' in pc:
            allowed = {pc['rigid']}
        elif 'allow' in pc:
            allowed = set(pc['allow'])
        else:
            allowed = set(bone_names) - default_excl
        rigid_pick = pc.get('rigid_pick', 'rigid' in pc)
        for prim in js['meshes'][n['mesh']]['primitives']:
            mname = mats_src[prim['material']]['name']
            mat_info.setdefault(mname, mats_src[prim['material']])
            pos = acc(prim['attributes']['POSITION'])
            jnt = acc(prim['attributes']['JOINTS_0'])
            wgt = acc(prim['attributes']['WEIGHTS_0'])
            idx = acc(prim['indices'])
            # --- filter weights per vertex
            vj, vw = [], []
            for vi, p in enumerate(pos):
                inf = {}
                for k in range(4):
                    w = wgt[vi][k]
                    if w > 0:
                        bn = bone_names[jnt[vi][k]]
                        if bn in allowed:
                            inf[bn] = inf.get(bn, 0.0) + w
                for z in pc.get('zones', []):
                    def cond(cz):
                        c = abs(p[0]) if cz['axis'] == 'absx' else p['xyz'.index(cz['axis'])]
                        if 'max' in cz:
                            return max(0.0, min(1.0, (cz['max'] - c) / cz.get('fade', 1e-6)))
                        return max(0.0, min(1.0, (c - cz['min']) / cz.get('fade', 1e-6)))
                    # factor = max over 'any' groups of min over each group's conditions
                    f = max(min(cond(cz) for cz in grp) for grp in z.get('any', [[z]]))
                    for zb in z['bones']:
                        if zb in inf and f < 1.0:
                            moved = inf[zb] * (1.0 - f)
                            inf[zb] -= moved
                            inf[z['absorb']] = inf.get(z['absorb'], 0.0) + moved
                    inf = {k: v for k, v in inf.items() if v > 1e-6}
                if not inf:
                    best = min(allowed, key=lambda b: seg_dist(p, *segs[b]))
                    inf = {best: 1.0}
                items = sorted(inf.items(), key=lambda kv: -kv[1])
                if rigid_pick:
                    items = [(items[0][0], 1.0)]
                items = items[:4]
                s = sum(w for _, w in items)
                items = [(b, w / s) for b, w in items]
                while len(items) < 4:
                    items.append((items[0][0], 0.0))
                vj.append(tuple(bidx[b] for b, _ in items))
                vw.append(tuple(w for _, w in items))
            # --- flatten (faceted normals)
            g = groups[lod].setdefault(mname, {'p': [], 'n': [], 'j': [], 'w': []})
            for f in range(0, len(idx), 3):
                a, b, c = idx[f], idx[f + 1], idx[f + 2]
                fn = vnorm(vcross(vsub(pos[b], pos[a]), vsub(pos[c], pos[a])))
                for v in (a, b, c):
                    g['p'].append(pos[v])
                    g['n'].append(fn)
                    g['j'].append(vj[v])
                    g['w'].append(vw[v])

    # ---------------------------------------------------------------- write
    W = Writer()
    W.js['asset']['generator'] = 'SHATTERDAY rigfix.py (BoneDry 0.2 .unity.glb post-process)'
    W.js['asset']['extras'] = {'pipeline': 'Sculta -> Hullyeah -> BoneDry(bonedry-unity) -> rigfix',
                               'up': 'Y', 'forward': '+Z', 'units': 'm'}
    mat_order = sorted(mat_info.keys(), key=lambda m: cfg.get('material_order', []).index(m)
                       if m in cfg.get('material_order', []) else 99)
    mat_index = {}
    movr = cfg.get('materials', {})
    for m in mat_order:
        src_m = mat_info[m]
        pbr = dict(src_m.get('pbrMetallicRoughness', {}))
        base = list(pbr.get('baseColorFactor', [1, 1, 1, 1]))
        o = movr.get(m, {})
        out = {'name': m, 'pbrMetallicRoughness': {
            'baseColorFactor': base,
            'metallicFactor': o.get('metallic', pbr.get('metallicFactor', 0.0)),
            'roughnessFactor': o.get('roughness', pbr.get('roughnessFactor', 0.8))}}
        if 'alpha' in o:
            base[3] = o['alpha']
            out['alphaMode'] = 'BLEND'
        if 'emissive' in o:
            out['emissiveFactor'] = o['emissive']
        if o.get('double_sided'):
            out['doubleSided'] = True
        mat_index[m] = len(W.js['materials'])
        W.js['materials'].append(out)

    root_name = cfg['name']
    W.js['nodes'].append({'name': root_name, 'children': []})
    bone_node = {}
    for n in bone_names:
        bone_node[n] = len(W.js['nodes'])
        lt, lr = rest_local[n]
        W.js['nodes'].append({'name': n, 'translation': list(lt), 'rotation': list(lr)})
    for n in bone_names:
        p = parent[n]
        if p is None:
            W.js['nodes'][0]['children'].append(bone_node[n])
        else:
            W.js['nodes'][bone_node[p]].setdefault('children', []).append(bone_node[n])

    ibm = [inv_bind(rest_t[n], rest_r[n]) for n in bone_names]
    ibm_acc = W.add(ibm, 'MAT4')
    W.js['skins'].append({'name': root_name + '_Skin', 'inverseBindMatrices': ibm_acc,
                          'joints': [bone_node[n] for n in bone_names],
                          'skeleton': bone_node[[n for n in bone_names if parent[n] is None][0]]})
    stats = {}
    for lod in (0, 1):
        if not groups[lod]:
            continue
        prims = []
        tris = 0
        for m in mat_order:
            g = groups[lod].get(m)
            if not g:
                continue
            pa = W.add(g['p'], 'VEC3', target=34962, minmax=True)
            na = W.add(g['n'], 'VEC3', target=34962)
            ja = W.add(g['j'], 'VEC4', ctype=5123, target=34962)
            wa = W.add(g['w'], 'VEC4', target=34962)
            prims.append({'attributes': {'POSITION': pa, 'NORMAL': na, 'JOINTS_0': ja, 'WEIGHTS_0': wa},
                          'material': mat_index[m], 'mode': 4})
            tris += len(g['p']) // 3
        mname = '%s_LOD%d' % (root_name, lod)
        W.js['meshes'].append({'name': mname, 'primitives': prims})
        W.js['nodes'].append({'name': mname, 'mesh': len(W.js['meshes']) - 1, 'skin': 0})
        W.js['nodes'][0]['children'].append(len(W.js['nodes']) - 1)
        stats[mname] = tris

    for pname, g in attached.items():
        pa = W.add(g['p'], 'VEC3', target=34962, minmax=True)
        na = W.add(g['n'], 'VEC3', target=34962)
        W.js['meshes'].append({'name': pname, 'primitives': [{'attributes': {'POSITION': pa, 'NORMAL': na},
                                                               'material': mat_index[g['mat']], 'mode': 4}]})
        W.js['nodes'].append({'name': pname, 'mesh': len(W.js['meshes']) - 1,
                              'extras': {'attached_to': g['bone'], 'toggle': True}})
        W.js['nodes'][bone_node[g['bone']]].setdefault('children', []).append(len(W.js['nodes']) - 1)
        stats[pname] = len(g['p']) // 3

    loops = cfg.get('loops', {})
    for name, times, tracks in anims_out:
        ta = W.add(list(times), 'SCALAR', minmax=True)
        samplers, channels = [], []
        for n in bone_names:
            for path, key, typ in (('translation', 't', 'VEC3'), ('rotation', 'r', 'VEC4')):
                vals = tracks[n][key]
                if path == 'translation' and n not in cfg.get('animate_translation', bone_names):
                    if all(vlen(vsub(v, vals[0])) < 1e-5 for v in vals):
                        continue
                oa = W.add(vals, typ)
                samplers.append({'input': ta, 'output': oa, 'interpolation': 'LINEAR'})
                channels.append({'sampler': len(samplers) - 1, 'target': {'node': bone_node[n], 'path': path}})
        W.js['animations'].append({'name': name, 'samplers': samplers, 'channels': channels,
                                   'extras': {'loop': bool(loops.get(name, False)),
                                              'fps': cfg.get('fps', 30)}})
    W.save(dst)
    print(json.dumps({'out': dst, 'bones': len(bone_names), 'tris': stats,
                      'clips': [a[0] for a in anims_out], 'materials': mat_order}))


if __name__ == '__main__':
    main(*sys.argv[1:4])
