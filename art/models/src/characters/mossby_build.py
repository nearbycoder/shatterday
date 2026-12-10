#!/usr/bin/env python3
"""Build Mossby Mole: Sculta -> Hullyeah -> BoneDry -> Mossby.unity.glb (+ avatar json).

python3 art/models/src/characters/mossby_build.py [--no-previews]
Z-up metres, faces -Y, character LEFT = +X.
"""
import math
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'tools'))
import charbuild  # noqa: E402
from anim import TAU, ease, keys  # noqa: E402
from glb import qconj, qmul, vadd  # noqa: E402
from anim import rot  # noqa: E402


def B(name, parent, head, tail):
    return {'name': name, 'parent': parent, 'head': tuple(head), 'tail': tuple(tail)}


BONES = [B('Root', None, (0, 0, 0), (0, 0, 0.1)),
         B('Hips', 'Root', (0, 0, 0.22), (0, 0, 0.38)),
         B('Spine', 'Hips', (0, 0, 0.38), (0, 0, 0.52)),
         B('Chest', 'Spine', (0, 0, 0.52), (0, 0, 0.68)),
         B('Head', 'Chest', (0, 0, 0.68), (0, 0, 1.0))]
for _s, _g in (('L', 1), ('R', -1)):
    BONES += [B('UpperArm_' + _s, 'Chest', (_g * 0.21, 0, 0.60), (_g * 0.355, -0.02, 0.475)),
              B('LowerArm_' + _s, 'UpperArm_' + _s, (_g * 0.355, -0.02, 0.475), (_g * 0.415, -0.04, 0.36)),
              B('Hand_' + _s, 'LowerArm_' + _s, (_g * 0.415, -0.04, 0.36), (_g * 0.43, -0.06, 0.25))]
for _s, _g in (('L', 1), ('R', -1)):
    BONES += [B('UpperLeg_' + _s, 'Hips', (_g * 0.13, 0, 0.24), (_g * 0.13, 0, 0.15)),
              B('LowerLeg_' + _s, 'UpperLeg_' + _s, (_g * 0.13, 0, 0.15), (_g * 0.13, 0, 0.065)),
              B('Foot_' + _s, 'LowerLeg_' + _s, (_g * 0.13, 0, 0.065), (_g * 0.13, -0.13, 0.03))]
FOOT = {s: next(b['head'] for b in BONES if b['name'] == 'Foot_' + s) for s in 'LR'}
WRIST = {'L': (0.415, -0.04, 0.36), 'R': (-0.415, -0.04, 0.36)}


def legs(p, lift=0.0):
    for s in 'LR':
        f = FOOT[s]
        hip = p.world('UpperLeg_' + s)[0]
        p.ik('UpperLeg_' + s, 'LowerLeg_' + s, (f[0], f[1], f[2] + lift), vadd(hip, (0, -0.6, -0.05)))
        p.local['Foot_' + s] = qconj(p.world('LowerLeg_' + s)[1])


def arm(p, s, tgt, pole):
    p.ik('UpperArm_' + s, 'LowerArm_' + s, p.to_world('Chest', tgt), p.to_world('Chest', pole))


def idle(p, t, T=2.8):
    b = math.sin(TAU * t / T)
    look = math.sin(TAU * t / T + 0.7)
    p.root = (0, 0, 0.004 * b)
    p.set('Hips', ('z', 1.5 * look))
    p.set('Spine', ('x', 1.2 * b))
    p.set('Chest', ('x', -1.5 * b))
    p.set('Head', ('z', -6 * look), ('y', 3 * math.sin(2 * TAU * t / T)), ('x', -1.5 * b))
    legs(p)
    for s, g in (('L', 1), ('R', -1)):
        p.set('UpperArm_' + s, ('y', -g * 3 * b), ('x', -2))
        p.set('LowerArm_' + s, ('x', -14 + 3 * b))


def cheer(p, t):
    rz = keys(t, [(0, 0), (0.15, -0.05), (0.3, 0.08), (0.45, 0.10), (0.6, 0.0), (0.68, -0.035), (0.85, 0.0), (1.2, 0.0)])
    p.root = (0, 0, rz)
    p.set('Spine', ('x', keys(t, [(0, 0), (0.15, 10), (0.4, -8), (0.68, 6), (0.9, -3), (1.2, 0)])))
    p.set('Head', ('x', keys(t, [(0, 0), (0.15, 4), (0.4, -16), (0.7, -6), (1.2, 0)])),
          ('y', keys(t, [(0, 0), (0.5, 0), (0.8, 8), (1.2, 0)])))
    legs(p, lift=max(0.0, rz))
    up = max(0.0, min(1.0, keys(t, [(0, 0), (0.15, 0), (0.35, 1), (0.85, 1), (1.2, 0)])))
    shake = 0.03 * math.sin(TAU * 4 * t) * up
    for s, g in (('L', 1), ('R', -1)):
        lo = WRIST[s]
        hi = (g * 0.42, -0.04, 0.98 + g * shake)
        tgt = tuple(a + (b - a) * ease(up) for a, b in zip(lo, hi))
        arm(p, s, tgt, (g * 0.8, 0.2, 0.5))


def polish(p, t, T=1.2):
    ph = TAU * t / T
    p.root = (0, 0, 0.003 * math.sin(ph))
    p.set('Spine', ('x', 4))
    p.set('Chest', ('x', 3))
    p.set('Head', ('x', 14), ('y', 6 + 2 * math.sin(ph)), ('z', 4))
    legs(p)
    # left paw holds the gem up in front of the chest; right paw rubs it in circles (2 per loop)
    arm(p, 'L', (0.07, -0.28, 0.47), (0.6, -0.05, 0.40))
    p.set('Hand_L', ('x', -50), ('z', -20))
    c = (-0.01, -0.32, 0.49)
    r = 0.035
    tgt = (c[0] + r * math.cos(2 * ph), c[1] + 0.01 * math.sin(2 * ph), c[2] + r * math.sin(2 * ph))
    arm(p, 'R', tgt, (-0.6, -0.05, 0.40))
    p.set('Hand_R', ('x', -40), ('z', 25))


def wave(p, t):
    k = max(0.0, min(1.0, keys(t, [(0, 0), (0.35, 1), (1.25, 1), (1.6, 0)])))
    legs(p)
    p.set('Spine', ('y', -3 * k))
    p.set('Head', ('y', 8 * k), ('x', -4 * k))
    lo = WRIST['R']
    hi = (-0.36, -0.08, 0.80)
    arm(p, 'R', tuple(a + (b - a) * ease(k) for a, b in zip(lo, hi)), (-0.8, 0.25, 0.45))
    w = math.sin(TAU * 2.2 * max(0.0, t - 0.3)) * 24 * k
    p.pre('LowerArm_R', ('y', w))
    p.set('Hand_R', ('y', 0.5 * w))
    p.set('UpperArm_L', ('y', 2 * k))


CLIPS = {'Idle': (idle, 2.8, True), 'Cheer': (cheer, 1.2, False), 'Polish': (polish, 1.2, True),
         'Wave': (wave, 1.6, False)}

ARMB = ['UpperArm_L', 'LowerArm_L', 'Hand_L', 'UpperArm_R', 'LowerArm_R', 'Hand_R']
LEGB = ['UpperLeg_L', 'LowerLeg_L', 'Foot_L', 'UpperLeg_R', 'LowerLeg_R', 'Foot_R']
TORSO = ['Hips', 'Spine', 'Chest']
Z_LEGS = {'bones': LEGB, 'axis': 'y', 'max': 0.22, 'fade': 0.06, 'absorb': 'Hips'}
Z_ARMS = {'bones': ARMB, 'absorb': 'Chest', 'any': [[{'axis': 'absx', 'min': 0.315, 'fade': 0.03}],
                                                    [{'axis': 'y', 'min': 0.5, 'fade': 0.05},
                                                     {'axis': 'absx', 'min': 0.21, 'fade': 0.05}]]}

SPEC = {
    'name': 'Mossby',
    'builder': 'art/models/src/characters/mossby_build.py',
    'sculta': 'mossby.sculta',
    'front_material': 'Mossby_Eyes',
    'expect_bones': ['Root', 'Hips', 'Spine', 'Chest', 'Head'] + ARMB,
    'hull': 'weld(eps=1e-5, preserve_parts=true) | repair_non_manifold() | fix_normals() '
            '| assert watertight | assert tris <= 5000 | lod(0.5)',
    'bones': BONES,
    'clips': CLIPS,
    'skin_res': 64,
    'skin_stiffness': 0.75,
    'preview_shots': ['rest', 'Idle@0.7', 'Cheer@0.45', 'Polish@0.3', 'Wave@0.8'],
    'preview_spacing': 1.1,
    'rigfix': {
        'exclude_bones': ['Root'],
        'material_order': ['Mossby_Fur', 'Mossby_FurLight', 'Mossby_Shirt', 'Mossby_Apron', 'Mossby_Leather',
                           'Mossby_Pink', 'Mossby_Eyes', 'Mossby_Gold', 'Mossby_Lens', 'Mossby_GemTeal',
                           'Mossby_GemOrange'],
        'materials': {'Mossby_Lens': {'alpha': 0.3, 'roughness': 0.1},
                      'Mossby_Gold': {'metallic': 0.3, 'roughness': 0.45},
                      'Mossby_GemTeal': {'emissive': [0.018, 0.56, 0.47], 'roughness': 0.3},
                      'Mossby_GemOrange': {'emissive': [1.0, 0.2, 0.03], 'roughness': 0.3}},
        'parts': {
            'Mossby_Body': {'allow': TORSO + LEGB, 'zones': [Z_LEGS]},
            'Mossby_Shirt': {'allow': TORSO},
            'Mossby_Sleeves': {'allow': ['Chest', 'UpperArm_L', 'UpperArm_R', 'LowerArm_L', 'LowerArm_R'],
                               'zones': [{'bones': ARMB, 'absorb': 'Chest',
                                          'any': [[{'axis': 'absx', 'min': 0.22, 'fade': 0.04}]]}]},
            'Mossby_Forearms': {'allow': ['LowerArm_L', 'LowerArm_R', 'Hand_L', 'Hand_R', 'UpperArm_L', 'UpperArm_R']},
            'Mossby_Hands': {'allow': ['Hand_L', 'Hand_R'], 'rigid_pick': True},
            'Mossby_Apron': {'allow': TORSO}, 'Mossby_Pocket': {'allow': TORSO},
            'Mossby_PocketGems': {'rigid': 'Spine'}, 'Mossby_PocketGems2': {'rigid': 'Spine'},
            'Mossby_Straps': {'allow': ['Spine', 'Chest']},
            'Mossby_Boots': {'allow': LEGB},
            'Mossby_Head': {'rigid': 'Head'}, 'Mossby_Muzzle': {'rigid': 'Head'}, 'Mossby_Nose': {'rigid': 'Head'},
            'Mossby_Eyes': {'rigid': 'Head'}, 'Mossby_Glasses': {'rigid': 'Head'}, 'Mossby_Lens': {'rigid': 'Head'},
            'Mossby_HeldGem': {'attach': 'Hand_L'},
        },
    },
}

if __name__ == '__main__':
    charbuild.build(SPEC, previews='--no-previews' not in sys.argv)
