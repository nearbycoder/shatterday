"""anim.py — keyframe/procedural clip authoring for BoneDry (BVH hand-off) + pipeline runner.

BoneDry 0.2's 3D clip operators are procedural presets / single-segment `actuate`; there is no
3D keyframe op. Its `load_bvh(...) | retarget(...)` path however accepts arbitrary motion, so clips
are authored here as poses (FK + 2-bone IK + ear spring follow-through), written as BVH in the
same Z-up metre space as the rig (identical bone names / rest positions), and BoneDry retargets,
loops, packs and exports them.

Conventions (Z-up, metres): character faces -Y, character LEFT = +X.
Rotations are in the parent frame (all bones have identity BVH rest rotation):
  +X rot: torso leans forward / a hanging limb swings BACK   (-X swings a limb forward)
  +Y rot: top tilts toward +X (char left);  -Y raises a left arm, +Y raises a right arm
  +Z rot: yaw toward char left
"""
import json
import math
import os
import shutil
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from glb import (qarc, qaxis, qconj, qmul, qnorm, qrot, vadd, vcross, vdot, vlen, vmul,  # noqa: E402
                 vnorm, vsub)

TAU = 2 * math.pi


# ------------------------------------------------------------------ curves
def ease(u):
    u = max(0.0, min(1.0, u))
    return u * u * (3 - 2 * u)


def keys(t, ks):
    """Catmull-Rom through [(t, v), ...] (v float or tuple), clamped ends."""
    if t <= ks[0][0]:
        return ks[0][1]
    if t >= ks[-1][0]:
        return ks[-1][1]
    for i in range(len(ks) - 1):
        t0, v0 = ks[i]
        t1, v1 = ks[i + 1]
        if t0 <= t <= t1:
            u = (t - t0) / (t1 - t0)
            vp = ks[i - 1][1] if i > 0 else v0
            vn = ks[i + 2][1] if i + 2 < len(ks) else v1

            def cr(a, b, c, d):
                return 0.5 * ((2 * b) + (-a + c) * u + (2 * a - 5 * b + 4 * c - d) * u * u
                              + (-a + 3 * b - 3 * c + d) * u * u * u)
            if isinstance(v0, tuple):
                return tuple(cr(a, b, c, d) for a, b, c, d in zip(vp, v0, v1, vn))
            return cr(vp, v0, v1, vn)
    return ks[-1][1]


def rot(*ops):
    """Compose rotations applied in sequence (each about parent-frame axes)."""
    q = (0.0, 0.0, 0.0, 1.0)
    for axis, deg in ops:
        q = qmul(qaxis(axis, deg), q)
    return q


# ------------------------------------------------------------------ skeleton / pose
class Skel:
    def __init__(self, bones):
        self.bones = bones  # list of dict(name, parent, head, tail)
        self.by = {b['name']: b for b in bones}
        self.order = [b['name'] for b in bones]
        self.children = {b['name']: [] for b in bones}
        for b in bones:
            if b['parent']:
                self.children[b['parent']].append(b['name'])

    def rest_dir(self, n):
        b = self.by[n]
        return vnorm(vsub(b['tail'], b['head']))

    def length(self, n):
        b = self.by[n]
        return vlen(vsub(b['tail'], b['head']))


class Pose:
    def __init__(self, skel):
        self.s = skel
        self.local = {n: (0.0, 0.0, 0.0, 1.0) for n in skel.order}
        self.root = (0.0, 0.0, 0.0)

    def copy(self):
        p = Pose(self.s)
        p.local = dict(self.local)
        p.root = self.root
        return p

    def set(self, n, *ops):
        self.local[n] = rot(*ops)

    def pre(self, n, *ops):
        """Apply extra rotation in the parent frame on top of current local."""
        self.local[n] = qnorm(qmul(rot(*ops), self.local[n]))

    def world(self, n):
        b = self.s.by[n]
        if b['parent'] is None:
            return vadd(b['head'], self.root), self.local[n]
        pp, pr = self.world(b['parent'])
        off = vsub(b['head'], self.s.by[b['parent']]['head'])
        return vadd(pp, qrot(pr, off)), qnorm(qmul(pr, self.local[n]))

    def tip(self, n):
        p, r = self.world(n)
        b = self.s.by[n]
        return vadd(p, qrot(r, vsub(b['tail'], b['head'])))

    def to_world(self, n, local_point):
        """Map a point given in the bone's REST space (model coords) through its current transform."""
        p, r = self.world(n)
        return vadd(p, qrot(r, vsub(local_point, self.s.by[n]['head'])))

    def aim(self, n, target_dir, twist=0.0):
        b = self.s.by[n]
        pr = self.world(b['parent'])[1] if b['parent'] else (0, 0, 0, 1)
        w = qarc(self.s.rest_dir(n), target_dir)
        if twist:
            w = qmul(qaxis(vnorm(target_dir), twist), w)
        self.local[n] = qnorm(qmul(qconj(pr), w))

    def ik(self, upper, lower, target, pole, hand=None, hand_dir=None):
        s, _ = self.world(upper)
        l1 = self.s.length(upper)
        l2 = self.s.length(lower)
        d = vsub(target, s)
        dist = max(1e-4, min(vlen(d), (l1 + l2) * 0.999))
        dn = vnorm(d)
        a = (l1 * l1 - l2 * l2 + dist * dist) / (2 * dist)
        h = math.sqrt(max(0.0, l1 * l1 - a * a))
        pv = vsub(pole, s)
        pv = vsub(pv, vmul(dn, vdot(pv, dn)))
        pv = vnorm(pv) if vlen(pv) > 1e-6 else vnorm(vcross(dn, (0, 0, 1)))
        e = vadd(vadd(s, vmul(dn, a)), vmul(pv, h))
        self.aim(upper, vsub(e, s))
        t = vadd(s, vmul(dn, dist))
        self.aim(lower, vsub(t, e))
        if hand and hand_dir:
            self.aim(hand, hand_dir)


# ------------------------------------------------------------------ ear follow-through
def ear_dynamics(poses, fps, loop, ears, base='Head', defl_per_g=16.0, omegas=(15.0, 11.5, 8.5),
                 zeta=0.22, gains=(0.55, 0.8, 1.0), droop=0.6):
    """Second-order spring lag on ear chains driven by the ear-root acceleration (head-local).

    ears: list of (sign, [seg1, seg2, seg3]) where sign=+1 for the left (+X) ear.
    Adds deflections on top of each pose's ear locals (in-place)."""
    n = len(poses)
    dt = 1.0 / fps
    roots = {}
    for sign, chain in ears:
        roots[chain[0]] = [p.world(chain[0])[0] for p in poses]
    hrot = [p.world(base)[1] for p in poses]

    def acc(series, i):
        if loop:
            m = n - 1  # last frame duplicates first
            a = series[(i - 1) % m]
            b = series[i % m]
            c = series[(i + 1) % m]
        else:
            a = series[max(0, i - 1)]
            b = series[i]
            c = series[min(n - 1, i + 1)]
        return vmul(vadd(vsub(a, vmul(b, 2.0)), c), 1.0 / (dt * dt))

    k_per = math.radians(defl_per_g) / 9.81
    passes = 4 if loop else 1
    for sign, chain in ears:
        series = roots[chain[0]]
        u = []
        for i in range(n):
            a = acc(series, i)
            u.append(qrot(qconj(hrot[i]), a))
        state = [[0.0, 0.0, 0.0, 0.0] for _ in chain]  # thx, vx, thy, vy
        rec = None
        for ps in range(passes):
            rec = []
            frames = range(n - 1) if loop else range(n)
            for i in frames:
                ax, ay, az = u[i]
                for k, seg in enumerate(chain):
                    w = omegas[k]
                    g = gains[k] * k_per * w * w
                    fx = g * ay                       # fwd/back accel -> pitch lag
                    fy = -g * ax + sign * g * droop * az  # lateral lag + vertical droop outward
                    st = state[k]
                    sub = 4
                    h = dt / sub
                    for _ in range(sub):
                        st[1] += (-w * w * st[0] - 2 * zeta * w * st[1] + fx) * h
                        st[0] += st[1] * h
                        st[3] += (-w * w * st[2] - 2 * zeta * w * st[3] + fy) * h
                        st[2] += st[3] * h
                rec.append([(math.degrees(s[0]), math.degrees(s[2])) for s in state])
        if loop:
            rec.append(rec[0])
        for i, p in enumerate(poses):
            for k, seg in enumerate(chain):
                dx, dy = rec[i][k]
                dx = max(-40, min(40, dx))
                dy = max(-40, min(40, dy))
                p.pre(seg, ('x', dx), ('y', dy))


# ------------------------------------------------------------------ BVH
def quat_to_zyx(q):
    x, y, z, w = q
    rx = math.atan2(2 * (w * x + y * z), 1 - 2 * (x * x + y * y))
    ry = math.asin(max(-1.0, min(1.0, 2 * (w * y - z * x))))
    rz = math.atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z))
    return math.degrees(rz), math.degrees(ry), math.degrees(rx)


def write_bvh(skel, poses, fps, path):
    lines = ['HIERARCHY']
    dfs = []

    def emit(n, depth):
        b = skel.by[n]
        ind = '  ' * depth
        dfs.append(n)
        if b['parent'] is None:
            lines.append('%sROOT %s' % (ind, n))
            off = b['head']
        else:
            lines.append('%sJOINT %s' % (ind, n))
            off = vsub(b['head'], skel.by[b['parent']]['head'])
        lines.append(ind + '{')
        lines.append('%s  OFFSET %.6f %.6f %.6f' % ((ind,) + tuple(off)))
        if b['parent'] is None:
            lines.append(ind + '  CHANNELS 6 Xposition Yposition Zposition Zrotation Yrotation Xrotation')
        else:
            lines.append(ind + '  CHANNELS 3 Zrotation Yrotation Xrotation')
        if skel.children[n]:
            for c in skel.children[n]:
                emit(c, depth + 1)
        else:
            e = vsub(b['tail'], b['head'])
            lines.append(ind + '  End Site')
            lines.append(ind + '  {')
            lines.append('%s    OFFSET %.6f %.6f %.6f' % ((ind,) + tuple(e)))
            lines.append(ind + '  }')
        lines.append(ind + '}')

    roots = [b['name'] for b in skel.bones if b['parent'] is None]
    assert len(roots) == 1
    emit(roots[0], 0)
    lines.append('MOTION')
    lines.append('Frames: %d' % len(poses))
    lines.append('Frame Time: %.8f' % (1.0 / fps))
    for p in poses:
        row = []
        for n in dfs:
            if skel.by[n]['parent'] is None:
                row += list(vadd(skel.by[n]['head'], p.root))
            row += list(quat_to_zyx(p.local[n]))
        lines.append(' '.join('%.5f' % v for v in row))
    open(path, 'w').write('\n'.join(lines) + '\n')


def sample(skel, fn, dur, fps, loop):
    n = int(round(dur * fps)) + 1
    poses = []
    for i in range(n):
        t = i / fps
        if loop and i == n - 1:
            t = 0.0
        p = Pose(skel)
        fn(p, t)
        poses.append(p)
    return poses


# ------------------------------------------------------------------ pipeline
def run(cmd, **kw):
    print('$', ' '.join(cmd) if isinstance(cmd, list) else cmd, flush=True)
    r = subprocess.run(cmd, capture_output=True, text=True, **kw)
    out = (r.stdout or '') + (r.stderr or '')
    if r.returncode != 0:
        print(out)
        raise SystemExit('command failed: %s' % cmd)
    return out


def rename_lods(src, dst, tag='_Lod1x'):
    """BoneDry routes `<part>_LOD<n>` nodes into link.lod_meshes (unskinned); rename so they get bound."""
    import struct
    from glb import read_glb
    js, binc = read_glb(src)
    for coll in ('nodes', 'meshes'):
        for n in js.get(coll, []):
            if n.get('name', '').endswith('_LOD1'):
                n['name'] = n['name'][:-5] + tag
    j = json.dumps(js, separators=(',', ':')).encode()
    while len(j) % 4:
        j += b' '
    binc = bytes(binc)
    while len(binc) % 4:
        binc += b'\0'
    with open(dst, 'wb') as f:
        f.write(struct.pack('<4sII', b'glTF', 2, 12 + 8 + len(j) + 8 + len(binc)))
        f.write(struct.pack('<II', len(j), 0x4E4F534A))
        f.write(j)
        f.write(struct.pack('<II', len(binc), 0x004E4942))
        f.write(binc)


def bd_skeleton(skel, rig_name):
    s = ['rig = skeleton("%s")' % rig_name]
    for b in skel.bones:
        par = ', parent="%s"' % b['parent'] if b['parent'] else ''
        s.append('  | bone("%s"%s, head=(%.4f,%.4f,%.4f), tail=(%.4f,%.4f,%.4f))'
                 % ((b['name'], par) + tuple(b['head']) + tuple(b['tail'])))
    return '\n'.join(s)
