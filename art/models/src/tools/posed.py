#!/usr/bin/env python3
"""posed.py — bake skinned poses from a final .unity.glb into static .glb snapshots (for preview renders).

Usage: posed.py in.unity.glb out.glb [Clip@time ...] [--lod 0] [--spacing 1.2]
Each Clip@time snapshot is laid out along +X (spacing metres). 'rest' = bind pose.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from glb import Writer, accessor, qmul, qnorm, qrot, qslerp, read_glb, vadd  # noqa: E402


def mat_from(t, q):
    c0 = qrot(q, (1, 0, 0))
    c1 = qrot(q, (0, 1, 0))
    c2 = qrot(q, (0, 0, 1))
    return [c0[0], c0[1], c0[2], 0, c1[0], c1[1], c1[2], 0, c2[0], c2[1], c2[2], 0, t[0], t[1], t[2], 1]


def mmul(a, b):  # column-major 4x4
    r = [0.0] * 16
    for c in range(4):
        for rr in range(4):
            r[c * 4 + rr] = sum(a[k * 4 + rr] * b[c * 4 + k] for k in range(4))
    return r


def xform(m, p):
    return (m[0] * p[0] + m[4] * p[1] + m[8] * p[2] + m[12],
            m[1] * p[0] + m[5] * p[1] + m[9] * p[2] + m[13],
            m[2] * p[0] + m[6] * p[1] + m[10] * p[2] + m[14])


def sample(vals, times, t):
    if t <= times[0]:
        return vals[0]
    for i in range(len(times) - 1):
        if times[i] <= t <= times[i + 1]:
            u = (t - times[i]) / (times[i + 1] - times[i])
            a, b = vals[i], vals[i + 1]
            if len(a) == 4:
                return qslerp(a, b, u)
            return tuple(x + (y - x) * u for x, y in zip(a, b))
    return vals[-1]


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    lod = 0
    spacing = 1.2
    for i, a in enumerate(sys.argv):
        if a == '--lod':
            lod = int(sys.argv[i + 1])
        if a == '--spacing':
            spacing = float(sys.argv[i + 1])
    src, dst, shots = args[0], args[1], [a for a in args[2:] if '@' in a or a == 'rest']
    js, binc = read_glb(src)
    acc = lambda i: accessor(js, binc, i)  # noqa: E731
    nodes = js['nodes']
    parent = {c: i for i, n in enumerate(nodes) for c in n.get('children', [])}
    skin = js['skins'][0]
    joints = skin['joints']
    ibm = acc(skin['inverseBindMatrices'])
    mesh_node = [n for n in nodes if n.get('name', '').endswith('_LOD%d' % lod)][0]
    mesh = js['meshes'][mesh_node['mesh']]
    prims = []
    for p in mesh['primitives']:
        prims.append((js['materials'][p['material']], acc(p['attributes']['POSITION']),
                      acc(p['attributes']['JOINTS_0']), acc(p['attributes']['WEIGHTS_0'])))
    anims = {a['name']: a for a in js.get('animations', [])}
    per_mat = {}
    mat_def = {}
    for si, shot in enumerate(shots or ['rest']):
        local = {j: (tuple(nodes[j].get('translation', (0, 0, 0))), tuple(nodes[j].get('rotation', (0, 0, 0, 1))))
                 for j in joints}
        if shot != 'rest':
            cname, ts = shot.split('@')
            an = anims[cname]
            t = float(ts)
            for ch in an['channels']:
                s = an['samplers'][ch['sampler']]
                times = acc(s['input'])
                vals = acc(s['output'])
                j = ch['target']['node']
                v = sample(vals, times, t)
                tt, rr = local[j]
                local[j] = (tuple(v), rr) if ch['target']['path'] == 'translation' else (tt, qnorm(tuple(v)))
        world = {}

        def w(j):
            if j in world:
                return world[j]
            m = mat_from(*local[j])
            if parent.get(j) in local:
                m = mmul(w(parent[j]), m)
            world[j] = m
            return m
        skm = [mmul(w(j), ibm[k]) for k, j in enumerate(joints)]
        off = (si * spacing, 0, 0)
        for mat, pos, jn, wt in prims:
            out = per_mat.setdefault(mat['name'], [])
            mat_def[mat['name']] = mat
            for v in range(len(pos)):
                acc_p = (0.0, 0.0, 0.0)
                for k in range(4):
                    if wt[v][k] > 0:
                        q = xform(skm[jn[v][k]], pos[v])
                        acc_p = vadd(acc_p, tuple(c * wt[v][k] for c in q))
                out.append(vadd(acc_p, off))

        # rigid props attached to bones (non-skinned child nodes)
        for ni, nd in enumerate(nodes):
            bname = (nd.get('extras') or {}).get('attached_to')
            if not bname or ni not in parent:
                continue
            bm = w(parent[ni])
            mtl = js['materials'][js['meshes'][nd['mesh']]['primitives'][0]['material']]
            pts = acc(js['meshes'][nd['mesh']]['primitives'][0]['attributes']['POSITION'])
            lm = mat_from(tuple(nd.get('translation', (0, 0, 0))), tuple(nd.get('rotation', (0, 0, 0, 1))))
            m = mmul(bm, lm)
            out = per_mat.setdefault(mtl['name'], [])
            mat_def[mtl['name']] = mtl
            for q in pts:
                out.append(vadd(xform(m, q), off))

    def write(path, names):
        W = Writer()
        W.js['nodes'].append({'name': 'snapshots', 'children': []})
        for mn in names:
            out = per_mat[mn]
            W.js['materials'].append(dict(mat_def[mn]))
            pa = W.add(out, 'VEC3', target=34962, minmax=True)
            ia = W.add(list(range(len(out))), 'SCALAR', ctype=5125, target=34963)
            W.js['meshes'].append({'name': mn, 'primitives': [{'attributes': {'POSITION': pa}, 'indices': ia,
                                                               'material': len(W.js['materials']) - 1}]})
            W.js['nodes'].append({'name': mn, 'mesh': len(W.js['meshes']) - 1})
            W.js['nodes'][0]['children'].append(len(W.js['nodes']) - 1)
        W.save(path)
    if '--split' in sys.argv:
        base = dst[:-4]
        lines = []
        for mn in per_mat:
            fp = '%s_%s.glb' % (base, mn)
            write(fp, [mn])
            m = mat_def[mn]
            c = m['pbrMetallicRoughness']['baseColorFactor']
            srgb = [(1.055 * x ** (1 / 2.4) - 0.055) if x > 0.0031308 else 12.92 * x for x in c[:3]]
            al = c[3] if m.get('alphaMode') == 'BLEND' else 1.0
            lines.append('%s = load("%s") | mat("%s", color=(%.3f,%.3f,%.3f), roughness=0.8, alpha=%.2f)'
                         % (mn, os.path.basename(fp), mn, srgb[0], srgb[1], srgb[2], al))
        open(base + '.sculta', 'w').write('flat()\n' + '\n'.join(lines) + '\n')
        return
    write(dst, list(per_mat))


if __name__ == '__main__':
    main()
