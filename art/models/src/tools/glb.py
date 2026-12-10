"""Minimal pure-Python glTF 2.0 binary (.glb) reader/writer + quaternion math.

Used by the SHATTERDAY character pipeline (Sculta -> Hullyeah -> BoneDry -> rigfix.py).
No third-party dependencies.
"""
import json
import math
import struct

COMP = {5120: ('b', 1), 5121: ('B', 1), 5122: ('h', 2), 5123: ('H', 2), 5125: ('I', 4), 5126: ('f', 4)}
NCOMP = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}


# ----------------------------------------------------------------------------- io
def read_glb(path):
    b = open(path, 'rb').read()
    magic, ver, length = struct.unpack('<4sII', b[:12])
    assert magic == b'glTF', path
    off = 12
    js, binc = None, b''
    while off < length:
        clen, ctype = struct.unpack('<II', b[off:off + 8])
        chunk = b[off + 8:off + 8 + clen]
        if ctype == 0x4E4F534A:
            js = json.loads(chunk)
        elif ctype == 0x004E4942:
            binc = chunk
        off += 8 + clen
    return js, binc


def accessor(js, binc, idx):
    a = js['accessors'][idx]
    fmt, size = COMP[a['componentType']]
    n = NCOMP[a['type']]
    bv = js['bufferViews'][a['bufferView']]
    base = bv.get('byteOffset', 0) + a.get('byteOffset', 0)
    stride = bv.get('byteStride', size * n)
    out = []
    for i in range(a['count']):
        o = base + i * stride
        vals = struct.unpack_from('<' + fmt * n, binc, o)
        if a.get('normalized') and fmt in 'BH':
            mx = 255.0 if fmt == 'B' else 65535.0
            vals = tuple(v / mx for v in vals)
        out.append(vals[0] if n == 1 else vals)
    return out


class Writer:
    """Builds a fresh glTF JSON + BIN buffer."""

    def __init__(self):
        self.bin = bytearray()
        self.js = {'asset': {'version': '2.0'}, 'scenes': [{'nodes': [0]}], 'scene': 0, 'nodes': [],
                   'meshes': [], 'materials': [], 'skins': [], 'animations': [],
                   'accessors': [], 'bufferViews': [], 'buffers': [{'byteLength': 0}]}

    def _view(self, data, target=None):
        while len(self.bin) % 4:
            self.bin.append(0)
        off = len(self.bin)
        self.bin.extend(data)
        bv = {'buffer': 0, 'byteOffset': off, 'byteLength': len(data)}
        if target:
            bv['target'] = target
        self.js['bufferViews'].append(bv)
        return len(self.js['bufferViews']) - 1

    def add(self, values, typ, ctype=5126, target=None, minmax=False):
        n = NCOMP[typ]
        fmt, _ = COMP[ctype]
        flat = []
        for v in values:
            if n == 1:
                flat.append(v)
            else:
                flat.extend(v)
        data = struct.pack('<' + fmt * len(flat), *flat)
        bv = self._view(data, target)
        acc = {'bufferView': bv, 'componentType': ctype, 'count': len(values), 'type': typ}
        if minmax:
            if n == 1:
                acc['min'] = [min(values)]
                acc['max'] = [max(values)]
            else:
                acc['min'] = [min(v[k] for v in values) for k in range(n)]
                acc['max'] = [max(v[k] for v in values) for k in range(n)]
        self.js['accessors'].append(acc)
        return len(self.js['accessors']) - 1

    def save(self, path):
        while len(self.bin) % 4:
            self.bin.append(0)
        self.js['buffers'][0]['byteLength'] = len(self.bin)
        for k in ('skins', 'animations', 'materials', 'meshes'):
            if not self.js[k]:
                del self.js[k]
        j = json.dumps(self.js, separators=(',', ':')).encode()
        while len(j) % 4:
            j += b' '
        total = 12 + 8 + len(j) + 8 + len(self.bin)
        with open(path, 'wb') as f:
            f.write(struct.pack('<4sII', b'glTF', 2, total))
            f.write(struct.pack('<II', len(j), 0x4E4F534A))
            f.write(j)
            f.write(struct.pack('<II', len(self.bin), 0x004E4942))
            f.write(bytes(self.bin))


# --------------------------------------------------------------------------- math
# quaternions are (x, y, z, w)
def qmul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz)


def qconj(q):
    return (-q[0], -q[1], -q[2], q[3])


def qnorm(q):
    n = math.sqrt(sum(c * c for c in q)) or 1.0
    return tuple(c / n for c in q)


def qrot(q, v):
    p = qmul(qmul(q, (v[0], v[1], v[2], 0.0)), qconj(q))
    return (p[0], p[1], p[2])


def qaxis(axis, deg):
    if isinstance(axis, str):
        axis = {'x': (1, 0, 0), 'y': (0, 1, 0), 'z': (0, 0, 1)}[axis]
    n = math.sqrt(sum(c * c for c in axis))
    h = math.radians(deg) * 0.5
    s = math.sin(h) / n
    return (axis[0] * s, axis[1] * s, axis[2] * s, math.cos(h))


def qarc(a, b):
    """Shortest rotation taking unit-ish vector a onto b."""
    a = vnorm(a)
    b = vnorm(b)
    d = vdot(a, b)
    if d < -0.999999:
        ax = vcross((1, 0, 0), a)
        if vlen(ax) < 1e-6:
            ax = vcross((0, 1, 0), a)
        return qaxis(vnorm(ax), 180.0)
    c = vcross(a, b)
    return qnorm((c[0], c[1], c[2], 1.0 + d))


def qslerp(a, b, t):
    d = sum(x * y for x, y in zip(a, b))
    if d < 0:
        b = tuple(-c for c in b)
        d = -d
    if d > 0.9995:
        return qnorm(tuple(x + (y - x) * t for x, y in zip(a, b)))
    th = math.acos(d)
    s = math.sin(th)
    wa = math.sin((1 - t) * th) / s
    wb = math.sin(t * th) / s
    return tuple(wa * x + wb * y for x, y in zip(a, b))


def hemi(q, prev):
    if prev is not None and sum(x * y for x, y in zip(q, prev)) < 0:
        return tuple(-c for c in q)
    return q


def vadd(a, b):
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def vsub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def vmul(a, s):
    return (a[0] * s, a[1] * s, a[2] * s)


def vdot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def vcross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def vlen(a):
    return math.sqrt(vdot(a, a))


def vnorm(a):
    n = vlen(a) or 1.0
    return (a[0] / n, a[1] / n, a[2] / n)


def zup_to_gltf(v):
    """Sculta/BoneDry Z-up (x,y,z) -> glTF Y-up (x, z, -y)."""
    return (v[0], v[2], -v[1])


def inv_bind(t, q):
    """Column-major MAT4 = inverse(T*R) for a unit-scale rigid transform."""
    qi = qconj(q)
    ti = qrot(qi, vmul(t, -1.0))
    c0 = qrot(qi, (1, 0, 0))
    c1 = qrot(qi, (0, 1, 0))
    c2 = qrot(qi, (0, 0, 1))
    return (c0[0], c0[1], c0[2], 0.0, c1[0], c1[1], c1[2], 0.0, c2[0], c2[1], c2[2], 0.0,
            ti[0], ti[1], ti[2], 1.0)
