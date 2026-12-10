#!/usr/bin/env python3
"""Build Pip: Sculta model -> Hullyeah cleanup/LOD -> BoneDry rig+skin+clips -> Pip.unity.glb.

Run from anywhere:  python3 art/models/src/characters/pip_build.py [--no-previews]
Modeling space Z-up metres, Pip faces -Y, Pip's LEFT is +X (glTF output: Y-up, faces +Z).
"""
import math
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'tools'))
import charbuild  # noqa: E402
from anim import TAU, ease, keys, rot  # noqa: E402
from glb import qconj, qmul, vadd  # noqa: E402


# ------------------------------------------------------------------ skeleton (matches pip.sculta)
def bez(p, t):
    u = 1 - t
    return tuple(u ** 3 * p[0][i] + 3 * u * u * t * p[1][i] + 3 * u * t * t * p[2][i] + t ** 3 * p[3][i] for i in range(3))


EAR = [(0.092, 0, 0.95), (0.11, 0.01, 1.25), (0.16, 0.03, 1.50), (0.34, 0.02, 1.52)]


def ear_pts(s):
    p = [(s * x, y, z) for x, y, z in EAR]
    a = bez(p, 0.0)
    a = (a[0], a[1], 0.97)
    return [a, bez(p, 0.40), bez(p, 0.74), (s * 0.385, 0.02, 1.51)]


def B(name, parent, head, tail):
    return {'name': name, 'parent': parent, 'head': tuple(head), 'tail': tuple(tail)}


def bones():
    b = [B('Root', None, (0, 0, 0), (0, 0, 0.12)),
         B('Hips', 'Root', (0, 0, 0.25), (0, 0, 0.38)),
         B('Spine', 'Hips', (0, 0, 0.38), (0, 0, 0.50)),
         B('Chest', 'Spine', (0, 0, 0.50), (0, 0, 0.62)),
         B('Neck', 'Chest', (0, 0, 0.62), (0, 0, 0.70)),
         B('Head', 'Neck', (0, 0, 0.70), (0, 0, 1.00))]
    for side, s in (('L', 1), ('R', -1)):
        e = ear_pts(s)
        b += [B('Ear_%s_1' % side, 'Head', e[0], e[1]),
              B('Ear_%s_2' % side, 'Ear_%s_1' % side, e[1], e[2]),
              B('Ear_%s_3' % side, 'Ear_%s_2' % side, e[2], e[3])]
    for side, s in (('L', 1), ('R', -1)):
        b += [B('UpperArm_%s' % side, 'Chest', (s * 0.19, 0, 0.575), (s * 0.30, -0.013, 0.49)),
              B('LowerArm_%s' % side, 'UpperArm_%s' % side, (s * 0.30, -0.013, 0.49), (s * 0.395, -0.026, 0.415)),
              B('Hand_%s' % side, 'LowerArm_%s' % side, (s * 0.395, -0.026, 0.415), (s * 0.45, -0.04, 0.34))]
    b += [B('ToolSocket', 'Hand_R', (-0.445, -0.10, 0.365), (-0.445, -0.20, 0.365))]
    for side, s in (('L', 1), ('R', -1)):
        b += [B('UpperLeg_%s' % side, 'Hips', (s * 0.125, 0, 0.27), (s * 0.125, 0, 0.17)),
              B('LowerLeg_%s' % side, 'UpperLeg_%s' % side, (s * 0.125, 0, 0.17), (s * 0.125, 0, 0.065)),
              B('Foot_%s' % side, 'LowerLeg_%s' % side, (s * 0.125, 0, 0.065), (s * 0.125, -0.13, 0.035))]
    b += [B('Backpack', 'Chest', (0, 0.335, 0.36), (0, 0.335, 0.60))]
    return b


BONES = bones()
FOOT = {s: next(b['head'] for b in BONES if b['name'] == 'Foot_' + s) for s in 'LR'}
HAND_REST = {'L': (0.44, -0.035, 0.355), 'R': (-0.44, -0.035, 0.355)}


# ------------------------------------------------------------------ helpers
def legs_ik(p, feet=None, lift=(0.0, 0.0), toe=(0.0, 0.0)):
    """Plant feet (world targets, default = rest) with knees pointing forward."""
    for i, s in enumerate('LR'):
        f = FOOT[s] if not feet else feet[i]
        tgt = (f[0], f[1], f[2] + lift[i])
        hip = p.world('UpperLeg_' + s)[0]
        pole = vadd(hip, (0, -0.6, -0.05))
        p.ik('UpperLeg_' + s, 'LowerLeg_' + s, tgt, pole)
        # keep the foot level-ish in world (+ toe pitch)
        p.local['Foot_' + s] = qmul(qconj(p.world('LowerLeg_' + s)[1]), rot(('x', toe[i])))


def arm_ik(p, s, target_chest_space, pole_chest_space, hand_world=None):
    tgt = p.to_world('Chest', target_chest_space)
    pole = p.to_world('Chest', pole_chest_space)
    p.ik('UpperArm_' + s, 'LowerArm_' + s, tgt, pole)
    if hand_world is not None:
        p.local['Hand_' + s] = qmul(qconj(p.world('LowerArm_' + s)[1]), hand_world)


def ear_base(p, l1=(0, 0), l2=(0, 0), l3=(0, 0), r1=None, r2=None, r3=None):
    """(x, y) degrees per ear segment; right ear mirrors y unless given."""
    r1 = r1 or (l1[0], -l1[1])
    r2 = r2 or (l2[0], -l2[1])
    r3 = r3 or (l3[0], -l3[1])
    for seg, v in (('Ear_L_1', l1), ('Ear_L_2', l2), ('Ear_L_3', l3), ('Ear_R_1', r1), ('Ear_R_2', r2), ('Ear_R_3', r3)):
        p.set(seg, ('x', v[0]), ('y', v[1]))


# ------------------------------------------------------------------ clips
def idle(p, t, T=2.4):
    b = math.sin(TAU * t / T)
    b2 = math.sin(TAU * t / T + 1.1)
    p.root = (0, 0, 0.004 * b)
    p.set('Spine', ('x', 1.2 * b))
    p.set('Chest', ('x', -1.6 * b))
    p.set('Neck', ('x', 0.8 * b))
    p.set('Head', ('y', 2.5 * b2), ('x', -1.0 * b))
    legs_ik(p)
    for s, sg in (('L', 1), ('R', -1)):
        p.set('UpperArm_' + s, ('y', -sg * 3.0 * b), ('x', 2.0 * b2))
        p.set('LowerArm_' + s, ('x', -12))
    ear_base(p, l1=(-3 + 2 * b2, 1.5 * b), l2=(0, 2 * b2), l3=(0, 2 * b))


def run(p, t, T=0.6):
    ph = TAU * t / T
    p.root = (0, 0, 0.075 * abs(math.sin(ph)) ** 0.85)
    p.set('Hips', ('z', -7 * math.sin(ph)), ('x', 4))
    p.set('Spine', ('x', 9))
    p.set('Chest', ('x', 4), ('z', 9 * math.sin(ph)))
    p.set('Head', ('x', -9 + 3 * math.cos(2 * ph)), ('z', -5 * math.sin(ph)))
    for s, sg, off in (('L', 1, 0.0), ('R', -1, math.pi)):
        q = ph + off
        p.set('UpperLeg_' + s, ('x', -38 * math.sin(q)))
        knee = 12 + 55 * max(0.0, math.cos(q + 0.3)) ** 1.5
        p.set('LowerLeg_' + s, ('x', knee))
        p.set('Foot_' + s, ('x', -0.35 * knee + 12 * math.sin(q)))
        p.set('UpperArm_' + s, ('y', sg * 14), ('x', 38 * math.sin(q)))
        p.set('LowerArm_' + s, ('x', -60 + 12 * math.sin(q)))
    ear_base(p, l1=(-12, 0), l2=(-6, 0))


def jump(p, t):
    rz = keys(t, [(0, 0), (0.12, -0.075), (0.2, -0.065), (0.3, 0.07), (0.5, 0.12)])
    p.root = (0, 0, rz)
    p.set('Spine', ('x', keys(t, [(0, 0), (0.12, 16), (0.2, 14), (0.3, -6), (0.5, -3)])))
    p.set('Chest', ('x', keys(t, [(0, 0), (0.12, 6), (0.3, -4), (0.5, 0)])))
    p.set('Head', ('x', keys(t, [(0, 0), (0.12, -14), (0.3, 6), (0.5, -4)])))
    lift = max(0.0, rz) + keys(t, [(0, 0), (0.25, 0), (0.33, 0.04), (0.5, 0.09)])
    toe = keys(t, [(0, 0), (0.12, 0), (0.26, 30), (0.5, 18)])
    legs_ik(p, lift=(lift, lift * 0.9), toe=(toe, toe))
    ax = keys(t, [(0, 0), (0.12, 40), (0.2, 48), (0.3, -85), (0.5, -110)])
    ay = keys(t, [(0, 0), (0.2, 0), (0.3, -15), (0.5, -25)])
    for s, sg in (('L', 1), ('R', -1)):
        p.set('UpperArm_' + s, ('y', sg * ay), ('x', ax))
        p.set('LowerArm_' + s, ('x', keys(t, [(0, 0), (0.12, -20), (0.3, -10), (0.5, -18)])))
    ear_base(p, l1=(keys(t, [(0, 0), (0.12, 4), (0.5, -8)]), 0))


def fall(p, t, T=1.2):
    ph = TAU * t / T
    p.root = (0, 0, 0.02 * math.sin(ph))
    p.set('Spine', ('x', -5 + 1.5 * math.sin(ph)))
    p.set('Chest', ('x', -3))
    p.set('Head', ('x', 8 + 2 * math.sin(ph + 0.6)))
    for s, sg, off in (('L', 1, 0.0), ('R', -1, 0.9)):
        p.set('UpperArm_' + s, ('y', -sg * (100 + 9 * math.sin(ph + off))), ('x', -12))
        p.set('LowerArm_' + s, ('x', -22 + 8 * math.sin(ph + off + 0.8)))
        p.set('Hand_' + s, ('y', -sg * 12 * math.sin(2 * ph + off)))
        p.set('UpperLeg_' + s, ('x', -16 + 11 * math.sin(ph + off * 2)), ('y', -sg * 6))
        p.set('LowerLeg_' + s, ('x', 32 + 10 * math.sin(ph + off * 2 - 0.9)))
        p.set('Foot_' + s, ('x', 22))
    fl = math.sin(2 * ph)
    ear_base(p, l1=(-4 + 4 * fl, -6), l2=(-6, -16 + 5 * math.sin(2 * ph + 0.7)), l3=(0, -10 + 6 * math.sin(2 * ph + 1.4)))


def hover(p, t, T=1.0):
    ph = TAU * t / T
    p.root = (0, 0, 0.035 * math.sin(ph))
    p.set('Spine', ('x', 6 + 2 * math.sin(ph)))
    p.set('Chest', ('y', 2 * math.sin(ph)))
    p.set('Head', ('x', -4 - 2 * math.sin(ph - 0.5)))
    p.set('Backpack', ('x', 1.2 * math.sin(10 * ph)), ('y', 0.8 * math.sin(10 * ph + 1)))
    for s, sg, lag in (('L', 1, 0.8), ('R', -1, 1.15)):
        p.set('UpperLeg_' + s, ('y', -sg * 5), ('x', 8 + 7 * math.sin(ph - lag)))
        p.set('LowerLeg_' + s, ('x', 24 + 11 * math.sin(ph - lag - 0.8)))
        p.set('Foot_' + s, ('x', 32 + 6 * math.sin(ph - lag - 1.4)))
        p.set('UpperArm_' + s, ('y', -sg * (26 + 6 * math.sin(ph + 0.5))), ('x', -6))
        p.set('LowerArm_' + s, ('x', -16 + 5 * math.sin(ph)))
    ear_base(p, l1=(-6, 0), l2=(-3, 0))


def recoil(t, period=0.25):
    u = t % period
    k = (1 - math.exp(-u * 70)) * math.exp(-u * 14)
    k -= (1 - math.exp(-period * 70)) * math.exp(-period * 14) * (u / period)
    return k / 0.62


def mine(p, t):
    k = recoil(t)
    p.root = (0, 0.008 * k, -0.035)
    p.set('Hips', ('z', 10))
    p.set('Spine', ('x', 9 - 2 * k))
    p.set('Chest', ('x', 3 - 4 * k), ('z', -6))
    p.set('Head', ('x', -6 - 3 * k), ('z', -3))
    legs_ik(p, feet=((0.17, -0.07, FOOT['L'][2]), (-0.15, 0.09, FOOT['R'][2])), toe=(0, 0))
    chest_world = p.world('Chest')[1]
    hand_q = qmul(chest_world, rot(('x', -45), ('x', -8 * k), ('z', 6)))
    arm_ik(p, 'R', (-0.13, -0.21 + 0.03 * k, 0.55 + 0.012 * k), (-0.55, 0.10, 0.30), hand_world=hand_q)
    p.set('ToolSocket', ('x', 45))
    arm_ik(p, 'L', (0.07, -0.23 + 0.03 * k, 0.53 + 0.012 * k), (0.50, 0.05, 0.25))
    p.set('Hand_L', ('x', -30))
    ear_base(p, l1=(-6, 0), l2=(-4, 0))


def celebrate(p, t):
    rz = keys(t, [(0, 0), (0.18, -0.07), (0.3, 0.06), (0.5, 0.27), (0.68, 0.02), (0.74, -0.05), (0.9, 0.0), (1.3, 0.0)])
    p.root = (0, 0, rz)
    p.set('Spine', ('x', keys(t, [(0, 0), (0.18, 14), (0.3, -4), (0.5, -8), (0.74, 8), (0.95, -4), (1.3, -3)])))
    p.set('Head', ('x', keys(t, [(0, 0), (0.18, -6), (0.5, -14), (0.74, 4), (0.95, -10), (1.3, -8)])))
    lift = max(0.0, rz) + keys(t, [(0, 0), (0.3, 0), (0.45, 0.10), (0.6, 0.06), (0.68, 0)])
    legs_ik(p, lift=(lift, lift), toe=(keys(t, [(0, 0), (0.3, 0), (0.4, 25), (0.65, 10), (0.7, 0)]),) * 2)
    up = keys(t, [(0, 0), (0.18, -0.25), (0.42, 1), (1.3, 1)])
    pump = 0.035 * math.sin(TAU * 3.2 * max(0.0, t - 0.85)) * (1 if t > 0.85 else 0)
    for s, sg in (('L', 1), ('R', -1)):
        rest = HAND_REST[s]
        hi = (sg * 0.44, -0.03, 1.06 + pump * (1 if s == 'L' else -1))
        tgt = tuple(r + (h - r) * max(up, 0) for r, h in zip(rest, hi)) if up >= 0 else \
            (rest[0], rest[1] + 0.12 * -up / 0.25, rest[2] + 0.02)
        arm_ik(p, s, tgt, (sg * 0.7, 0.15, 0.55))
    ear_base(p, l1=(keys(t, [(0, 0), (0.5, -10), (1.3, -4)]), 0))


def wave(p, t):
    k = keys(t, [(0, 0), (0.35, 1), (1.45, 1), (1.8, 0)])
    k = max(0.0, min(1.0, k))
    legs_ik(p)
    p.set('Spine', ('y', -3 * k))
    p.set('Head', ('y', 7 * k), ('x', -3 * k))
    rest = HAND_REST['R']
    hi = (-0.33, -0.06, 0.74)
    tgt = tuple(r + (h - r) * ease(k) for r, h in zip(rest, hi))
    arm_ik(p, 'R', tgt, (-0.75, 0.25, 0.40))
    w = math.sin(TAU * 2.4 * max(0.0, t - 0.3)) * 24 * k
    p.pre('LowerArm_R', ('y', w))
    p.set('Hand_R', ('y', 0.6 * w))
    p.set('UpperArm_L', ('y', 2 * k), ('x', -3 * k))
    p.set('LowerArm_L', ('x', -10 * k))
    ear_base(p, l1=(-2, 3 * k), r1=(-2, -6 * k))


SLEEP_PROBES = [('Spine', (-0.275, 0, 0.42)), ('Chest', (-0.24, 0, 0.55)), ('Head', (-0.237, 0, 0.83)),
                ('Head', (-0.20, -0.10, 0.83)), ('LowerLeg_R', (-0.22, -0.05, 0.08)), ('Foot_R', (-0.23, -0.12, 0.05)),
                ('UpperArm_R', (-0.30, -0.02, 0.47)), ('Hips', (-0.25, 0, 0.30)), ('Backpack', (-0.105, 0.335, 0.47))]


def sleep(p, t, T=3.0):
    ph = TAU * t / T
    b = math.sin(ph)
    p.set('Root', ('y', -80), ('z', 8))
    p.set('Hips', ('x', 8))
    p.set('Spine', ('x', 14 + 2.2 * b))
    p.set('Chest', ('x', 10 + 1.5 * b))
    p.set('Neck', ('x', 6))
    p.set('Head', ('x', 24 - 1.0 * b), ('y', 6))
    for s, sg in (('L', 1), ('R', -1)):
        p.set('UpperLeg_' + s, ('x', -72), ('y', -sg * 4))
        p.set('LowerLeg_' + s, ('x', 105))
        p.set('Foot_' + s, ('x', -25))
    arm_ik(p, 'L', (0.08, -0.30, 0.63), (0.55, -0.10, 0.35))
    arm_ik(p, 'R', (-0.09, -0.29, 0.60), (-0.55, -0.10, 0.35))
    tw = math.exp(-((t - 1.9) / 0.09) ** 2)
    ear_base(p, l1=(-62, 14), l2=(-22, 6), l3=(-8 + 16 * tw, 4), r1=(-58, -4), r2=(-24, -4), r3=(-10, 0))
    # rest on the ground: lowest probe touches z = 0
    p.root = (0.0, 0.0, 0.0)
    zmin = min(p.to_world(bn, pt)[2] for bn, pt in SLEEP_PROBES)
    p.root = (0.30, 0.0, -zmin + 0.003 * b)


CLIPS = {
    'Idle': (idle, 2.4, True),
    'Run': (run, 0.6, True),
    'Jump': (jump, 0.5, False),
    'Fall': (fall, 1.2, True),
    'Hover': (hover, 1.0, True),
    'Mine': (mine, 0.5, True),
    'Celebrate': (celebrate, 1.3, False),
    'Wave': (wave, 1.8, False),
    'Sleep': (sleep, 3.0, True),
}

LEGB = ['UpperLeg_L', 'LowerLeg_L', 'Foot_L', 'UpperLeg_R', 'LowerLeg_R', 'Foot_R']
ARMB = ['UpperArm_L', 'LowerArm_L', 'Hand_L', 'UpperArm_R', 'LowerArm_R', 'Hand_R']
# glTF space (Y-up, X = char left): leg bones only below the belly, arm bones only outside the torso
Z_LEGS = {'bones': LEGB, 'axis': 'y', 'max': 0.25, 'fade': 0.07, 'absorb': 'Hips'}
# arm bones: outside the belly (|x|>0.30) OR (above the belly AND outside the collar)
Z_ARMS = {'bones': ARMB, 'absorb': 'Chest', 'any': [[{'axis': 'absx', 'min': 0.29, 'fade': 0.03}],
          [{'axis': 'y', 'min': 0.47, 'fade': 0.05}, {'axis': 'absx', 'min': 0.19, 'fade': 0.05}]]}
BODY = ['Hips', 'Spine', 'Chest', 'Neck', 'UpperArm_L', 'LowerArm_L', 'Hand_L', 'UpperArm_R', 'LowerArm_R',
        'Hand_R', 'UpperLeg_L', 'LowerLeg_L', 'Foot_L', 'UpperLeg_R', 'LowerLeg_R', 'Foot_R']
EARS = ['Ear_L_1', 'Ear_L_2', 'Ear_L_3', 'Ear_R_1', 'Ear_R_2', 'Ear_R_3']

SPEC = {
    'name': 'Pip',
    'builder': 'art/models/src/characters/pip_build.py',
    'sculta': 'pip.sculta',
    'front_material': 'Pip_Eyes',
    'preview_shots': ['rest', 'Idle@0.6', 'Run@0.15', 'Jump@0.12', 'Jump@0.45', 'Fall@0.3', 'Hover@0.25',
                      'Mine@0.03', 'Celebrate@0.5', 'Wave@0.9', 'Sleep@0.0'],
    'gamecam': 'Run@0.15',
    'expect_bones': ['Root', 'Hips', 'Spine', 'Chest', 'Neck', 'Head', 'Ear_L_1', 'Ear_L_2', 'Ear_L_3', 'Ear_R_1',
                     'Ear_R_2', 'Ear_R_3', 'UpperArm_L', 'LowerArm_L', 'Hand_L', 'UpperArm_R', 'LowerArm_R', 'Hand_R',
                     'ToolSocket', 'UpperLeg_L', 'LowerLeg_L', 'Foot_L', 'UpperLeg_R', 'LowerLeg_R', 'Foot_R',
                     'Backpack'],
    'hull': 'weld(eps=1e-5, preserve_parts=true) | repair_non_manifold() | fix_normals() '
            '| assert watertight | assert tris <= 6000 | lod(0.5)',
    'bones': BONES,
    'clips': CLIPS,
    'skin_res': 64,
    'skin_stiffness': 0.75,
    'ears': [dict(ears=[(1, ['Ear_L_1', 'Ear_L_2', 'Ear_L_3']), (-1, ['Ear_R_1', 'Ear_R_2', 'Ear_R_3'])])],
    'ear_overrides': {'Sleep': {'defl_per_g': 4.0}, 'Run': {'defl_per_g': 9.0}, 'Mine': {'defl_per_g': 14.0}},
    'rigfix': {
        'reorient': {'ToolSocket': [0, 0, 0, 1]},
        'exclude_bones': ['Root', 'ToolSocket'],
        'material_order': ['Pip_Suit', 'Pip_Orange', 'Pip_Teal', 'Pip_Fur', 'Pip_FurLight', 'Pip_Eyes',
                           'Pip_EyeShine', 'Pip_Visor', 'Pip_Blush', 'Pip_Lamp'],
        # the visor imports at 14%: places that spawn Pip without PipVisual's glass (the hub, portraits, model shots)
        # showed the face through a 25% milky shell as a grey ball
        'materials': {'Pip_Visor': {'alpha': 0.14, 'roughness': 0.1},
                      'Pip_EyeShine': {'emissive': [0.3, 0.3, 0.3]},
                      'Pip_Lamp': {'emissive': [0.3, 1.0, 0.85]},
                      'Pip_Eyes': {'roughness': 0.4}},
        'parts': {
            'Pip_Suit': {'allow': BODY, 'zones': [Z_LEGS, Z_ARMS]},
            'Pip_Orange': {'allow': BODY, 'zones': [Z_LEGS, Z_ARMS]},
            'Pip_Teal': {'allow': BODY, 'zones': [Z_LEGS, {'bones': ARMB, 'absorb': 'Chest', 'any': [[{'axis': 'absx', 'min': 0.30, 'fade': 0.03}]]}]},
            'Pip_Hose': {'allow': ['Hips', 'Spine', 'Chest', 'Backpack']},
            'Pip_Pack': {'rigid': 'Backpack'},
            'Pip_PackTrim': {'rigid': 'Backpack'},
            'Pip_Fur': {'rigid': 'Head'}, 'Pip_Muzzle': {'rigid': 'Head'}, 'Pip_Eyes': {'rigid': 'Head'},
            'Pip_EyeShine': {'rigid': 'Head'}, 'Pip_EarSleeves': {'rigid': 'Head'}, 'Pip_Visor': {'rigid': 'Head'},
            'Pip_Blush': {'rigid': 'Head'}, 'Pip_Helmet': {'rigid': 'Head'}, 'Pip_VisorRim': {'rigid': 'Head'},
            'Pip_LampRing': {'rigid': 'Head'}, 'Pip_Lamp': {'rigid': 'Head'}, 'Pip_HelmetStripe': {'rigid': 'Head'},
            'Pip_Ears': {'allow': ['Head'] + EARS},
            'Pip_EarTips': {'allow': ['Ear_L_3', 'Ear_R_3'], 'rigid_pick': True},
        },
    },
}

if __name__ == '__main__':
    charbuild.build(SPEC, previews='--no-previews' not in sys.argv,
                    only_clips=[a for a in sys.argv[1:] if not a.startswith('--')] or None)
