#!/usr/bin/env python3
"""Build TinyGrumble (0.4 m pebble pet): Sculta -> Hullyeah -> BoneDry -> TinyGrumble.glb (skinned, Idle + Happy).

python3 art/models/src/characters/tiny_grumble_build.py [--no-previews]
Rig: Root -> Body (lower pebble) -> Top (upper pebble + face + crystals) for squashy overlap.
"""
import math
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'tools'))
import charbuild  # noqa: E402
from anim import TAU, ease  # noqa: E402

BONES = [{'name': 'Root', 'parent': None, 'head': (0, 0, 0), 'tail': (0, 0, 0.05)},
         {'name': 'Body', 'parent': 'Root', 'head': (0, 0, 0.02), 'tail': (0, 0, 0.14)},
         {'name': 'Top', 'parent': 'Body', 'head': (0, 0, 0.14), 'tail': (0, 0, 0.40)}]


def idle(p, t, T=1.0):
    ph = t / T
    hop = abs(math.sin(math.pi * ph))           # one soft bounce per second, contact at t=0
    p.root = (0, 0, 0.035 * hop)
    p.set('Body', ('x', 3.0 * math.sin(TAU * ph)), ('y', 2.5 * math.sin(TAU * ph + 1.2)))
    # overlap: top lags the bounce (looks like squash/stretch on the pebble)
    p.set('Top', ('x', -7.0 * math.cos(TAU * ph)), ('y', 3.0 * math.sin(TAU * ph + 2.0)))


def happy(p, t, T=1.2):
    # hop 1 (0..0.45 s, small + wiggle), hop 2 (0.45..1.2 s, big with a full spin)
    if t < 0.45:
        u = t / 0.45
        z = 0.10 * math.sin(math.pi * u)
        spin = 0.0
        wig = 12.0 * math.sin(TAU * 2 * u)
        lean = -8.0 * math.sin(math.pi * u)
    else:
        u = (t - 0.45) / 0.75
        z = 0.20 * math.sin(math.pi * min(1.0, u * 1.08))
        spin = 360.0 * ease(min(1.0, u * 1.15))
        wig = 0.0
        lean = -10.0 * math.sin(math.pi * u)
    p.root = (0, 0, max(0.0, z))
    p.set('Root', ('z', spin))
    p.set('Body', ('y', wig), ('x', lean * 0.5))
    land = max(math.exp(-((t - c) / 0.07) ** 2) for c in (0.0, 0.45, 1.2))  # squash pulse at each landing
    p.set('Top', ('x', lean + 9.0 * land), ('y', -0.6 * wig))


CLIPS = {'Idle': (idle, 1.0, True), 'Happy': (happy, 1.2, True)}

SPEC = {
    'name': 'TinyGrumble',
    'out_file': 'TinyGrumble.glb',
    'builder': 'art/models/src/characters/tiny_grumble_build.py',
    'sculta': 'tiny_grumble.sculta',
    'front_material': 'TinyGrumble_Pupils',
    'expect_bones': ['Root', 'Body', 'Top'],
    'hull': 'weld(eps=1e-5, preserve_parts=true) | repair_non_manifold() | fix_normals() '
            '| assert watertight | assert tris <= 2000',
    'bones': BONES,
    'clips': CLIPS,
    'skin_res': 48,
    'skin_stiffness': 0.75,
    'preview_shots': ['rest', 'Idle@0.5', 'Happy@0.22', 'Happy@0.8', 'Happy@1.15'],
    'preview_spacing': 0.6,
    'rigfix': {
        'exclude_bones': [],
        'material_order': ['TinyGrumble_Rock', 'TinyGrumble_Crystal', 'TinyGrumble_Eyes', 'TinyGrumble_Pupils',
                           'TinyGrumble_Glints', 'TinyGrumble_Mouth', 'TinyGrumble_Blush'],
        'materials': {'TinyGrumble_Crystal': {'emissive': [0.0194, 0.5841, 0.4793], 'roughness': 0.3},
                      'TinyGrumble_Glints': {'emissive': [1, 1, 1]}},
        'parts': {
            'TinyGrumble_Rock': {'allow': ['Body', 'Top'],
                                 'zones': [{'bones': ['Top'], 'absorb': 'Body',
                                            'any': [[{'axis': 'y', 'min': 0.1, 'fade': 0.1}]]}]},
            'TinyGrumble_Crystals': {'rigid': 'Top'}, 'TinyGrumble_Eyes': {'rigid': 'Top'},
            'TinyGrumble_Pupils': {'rigid': 'Top'}, 'TinyGrumble_Glints': {'rigid': 'Top'},
            'TinyGrumble_Mouth': {'rigid': 'Top'}, 'TinyGrumble_Blush': {'rigid': 'Top'},
        },
    },
}

if __name__ == '__main__':
    charbuild.build(SPEC, previews='--no-previews' not in sys.argv)
