#!/usr/bin/env python3
"""Build the Grumble face kit (static props): Sculta -> Hullyeah -> static_fix -> verify + 4-view previews.

Outputs Shatterday/Assets/Shatterday/Models/Characters/GrumbleEye.glb, GrumbleBrow.glb, GrumbleMouth.glb.
"""
import json
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS = os.path.join(HERE, '..', 'tools')
REPO = os.path.abspath(os.path.join(HERE, '..', '..', '..', '..'))
BUILD = os.path.join(REPO, 'art', 'models', 'build')
PREV = os.path.join(REPO, 'art', 'models', 'previews')
OUT = os.path.join(REPO, 'Shatterday', 'Assets', 'Shatterday', 'Models', 'Characters')

ROCK = {'roughness': 0.85, 'metallic': 0.0}
KIT = {
    'GrumbleEye': {
        'sculta': 'grumble_eye.sculta', 'tris': 3000,
        'cfg': {'root': 'GrumbleEye', 'merge': {'Pupil': ['Pupil', 'Pupil_Glint']},
                'materials': {'Grumble_Iris': {'emissive': [0.0194, 0.5841, 0.4793]},
                              'Grumble_Glint': {'emissive': [1, 1, 1]}, 'Grumble_Rock': ROCK}},
    },
    'GrumbleBrow': {
        'sculta': 'grumble_brow.sculta', 'tris': 1500,
        'cfg': {'root': 'GrumbleBrow', 'zero_pivots': True, 'materials': {'Grumble_Rock': ROCK}},
    },
    'GrumbleMouth': {
        'sculta': 'grumble_mouth.sculta', 'tris': 4000,
        'cfg': {'root': 'GrumbleMouth', 'materials': {'Grumble_Rock': ROCK},
                'merge': {'Mouth_Worried': ['Mouth_Worried', 'Mouth_Worried_Inside', 'Mouth_Worried_Teeth'],
                          'Mouth_Panic': ['Mouth_Panic', 'Mouth_Panic_Inside', 'Mouth_Panic_Teeth']}},
        # preview only: spread the four expressions along X so they don't overlap
        'preview_offsets': {'Mouth_Smug': -6.6, 'Mouth_Frown': -2.2, 'Mouth_Worried': 2.2, 'Mouth_Panic': 6.6},
    },
}


def run(cmd):
    r = subprocess.run(cmd, capture_output=True, text=True)
    if r.returncode != 0:
        sys.exit(f'FAILED {cmd}\n{r.stdout}\n{r.stderr}')
    return r.stdout


def preview_script(src, offsets):
    """Copy of the sculta source with each mouth group moved along X (preview only)."""
    out = []
    cur = None
    for line in open(src).read().splitlines():
        m = re.match(r'^(Mouth_[A-Za-z]+?)(_Inside|_Teeth)? =', line)
        if m:
            cur = m.group(1)
        if cur and line.strip().startswith('| mat('):
            line = line.replace('| mat(', f'| move({offsets[cur]},0,0) | mat(', 1)
        out.append(line)
    return '\n'.join(out) + '\n'


def main():
    os.makedirs(OUT, exist_ok=True)
    os.makedirs(PREV, exist_ok=True)
    results = {}
    for name, spec in KIT.items():
        bdir = os.path.join(BUILD, name)
        os.makedirs(bdir, exist_ok=True)
        src = os.path.join(HERE, spec['sculta'])
        raw, clean, final = (os.path.join(bdir, name + s) for s in ('_raw.glb', '_clean.glb', '.glb'))
        prev = os.path.join(PREV, name + '_4view.png')
        if 'preview_offsets' in spec:
            ps = os.path.join(bdir, name + '_preview.sculta')
            open(ps, 'w').write(preview_script(src, spec['preview_offsets']))
            run(['sculta', 'eval', '--strict', '--scene', '--out', raw, src])
            run(['sculta', 'eval', '--strict', '--scene', '--render', prev, '--size', '1024', ps])
        else:
            run(['sculta', 'eval', '--strict', '--scene', '--out', raw, '--render', prev, '--size', '1024', src])
        hull = (f'weld(eps=1e-5, preserve_parts=true) | repair_non_manifold() | fix_normals() '
                f'| assert watertight | assert tris <= {spec["tris"]}')
        print(run(['hullyeah', 'eval', '--in', raw, '-e', hull, '--glb', clean,
                   '--png', os.path.join(bdir, name + '_hullyeah.png')]).strip().splitlines()[0])
        cfgp = os.path.join(bdir, name + '_static.json')
        json.dump(spec['cfg'], open(cfgp, 'w'), indent=1)
        st = json.loads(run([sys.executable, os.path.join(TOOLS, 'static_fix.py'), cfgp, raw, clean, final])
                        .strip().splitlines()[-1])
        run(['cp', final, os.path.join(OUT, name + '.glb')])
        results[name] = st
        print(name, st['total'], st['tris'])
    json.dump(results, open(os.path.join(BUILD, 'grumble_kit_stats.json'), 'w'), indent=1)


if __name__ == '__main__':
    main()
