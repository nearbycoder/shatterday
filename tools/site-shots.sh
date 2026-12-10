#!/usr/bin/env bash
# Refresh the marketing-site screenshots from a smoke-tour run:  tools/site-shots.sh builds/smoke/runNN
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
RUN="${1:?usage: tools/site-shots.sh builds/smoke/<run>}"
OUT="$ROOT/site/img/shots"
mkdir -p "$OUT"
shot() { magick "$RUN/$1.png" -resize 1600x900 -strip -quality 84 -interlace Plane "$OUT/$2.jpg"; echo "$1 → $2.jpg"; }
shot 05_mining          mining
shot 10_hub_day2        hub
shot 07_popper          shower
shot 02c_workbench      workbench
shot 11_grumble_face    face
shot 19_tunnel_cutaway  tunnel
shot 20_ending_win      ending
