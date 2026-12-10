#!/usr/bin/env python3
"""preview.py — render skinned poses of a final .unity.glb with Sculta (coloured, faceted).

Usage: preview.py final.glb out.png [Clip@t ...] [--view front|quad|iso|...] [--size N]
                  [--spacing 1.2] [--gamecam]   (gamecam: 4 m behind / above the first snapshot)
"""
import json
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))


def main():
    a = sys.argv[1:]
    opt = {'--view': 'front', '--size': '1200', '--spacing': '1.2'}
    flags = set()
    pos = []
    i = 0
    while i < len(a):
        if a[i] in opt:
            opt[a[i]] = a[i + 1]
            i += 2
            continue
        if a[i].startswith('--'):
            flags.add(a[i])
        else:
            pos.append(a[i])
        i += 1
    src, out, shots = pos[0], os.path.abspath(pos[1]), pos[2:] or ['rest']
    with tempfile.TemporaryDirectory() as td:
        base = os.path.join(td, 'snap.glb')
        subprocess.run([sys.executable, os.path.join(HERE, 'posed.py'), src, base] + shots +
                       ['--split', '--spacing', opt['--spacing']], check=True)
        cmd = ['sculta', 'eval', '--no-strict', '--scene', '--allow-import-dir', td, '--render', out,
               '--size', opt['--size']]
        if '--gamecam' in flags:
            cmd = ['sculta', 'render', '--no-strict', '--scene', '--allow-import-dir', td, '--out', out]
            cam = {'eye': [-0.55, 4.0, 1.75], 'target': [0.0, 0.0, 0.75], 'up': [0, 0, 1],
                   'width': int(opt['--size']), 'height': int(int(opt['--size']) * 9 / 16), 'fov_y_degrees': 55}
            cp = os.path.join(td, 'cam.json')
            json.dump(cam, open(cp, 'w'))
            cmd += ['--camera', cp]
        else:
            cmd += ['--view', opt['--view']]
        r = subprocess.run(cmd + [os.path.join(td, 'snap.sculta')], capture_output=True, text=True, cwd=td)
        if not os.path.exists(out):
            print(r.stdout, r.stderr)
            raise SystemExit(1)
    print(out)


if __name__ == '__main__':
    main()
