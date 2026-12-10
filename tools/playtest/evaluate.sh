#!/usr/bin/env bash
# One full evaluation of the current project → builds/eval/<label>/
#   tools/playtest/evaluate.sh <label> [--no-build] [--days N] [--skip-sim]
# Steps run one after another so nothing else competes with the performance measurement:
#   1. Linux build (Unity editor, batch)
#   2. play bot: N in-game days in the built player, telemetry + filmstrip       → playbot/
#   3. smoke tour: scripted screenshots of every screen, event and ending       → tour/
#   4. economy sim: six player profiles, 90 days each (Unity editor, batch)       → sim/
#   5. contact sheets for the critics                                            → sheets/
#   6. score.py (the critics' JSON is added afterwards, then score.py runs again)
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
LABEL="${1:?usage: evaluate.sh <label> [--no-build] [--days N] [--skip-sim]}"; shift
BUILD=1; DAYS=5; SIM=1
while [ $# -gt 0 ]; do
  case "$1" in
    --no-build) BUILD=0 ;;
    --days) DAYS="$2"; shift ;;
    --skip-sim) SIM=0 ;;
  esac
  shift
done
OUT="$ROOT/builds/eval/$LABEL"
mkdir -p "$OUT"
log() { echo "[eval $(date +%H:%M:%S)] $*" | tee -a "$OUT/eval.log"; }

if [ $BUILD = 1 ]; then
  log "building Linux player"
  "$ROOT/tools/unity-batch.sh" -buildTarget Linux64 -executeMethod Shatterday.EditorTools.CI.SetupAndBuildLinux > "$OUT/build.out" 2>&1 || { log "BUILD FAILED"; tail -30 "$OUT/build.out"; exit 1; }
  grep -q "error CS" "$OUT/build.out" && { log "COMPILE ERRORS"; grep "error CS" "$OUT/build.out" | head; exit 1; }
fi
PLAYER="$ROOT/builds/linux/Shatterday.x86_64"

log "play bot: $DAYS days"
rm -rf "$OUT/playbot"; mkdir -p "$OUT/playbot"
timeout 2400 "$PLAYER" -batchmode -logFile "$OUT/playbot/player.log" -shatterday-playbot "$OUT/playbot" -playbot-days "$DAYS" >/dev/null 2>&1
log "play bot exit $? $(grep -c 'playbot: day' "$OUT/playbot/player.log") days"
if ! grep -q 'playbot: day' "$OUT/playbot/player.log"; then
  log "PLAY BOT FINISHED NO DAYS, first exception:"; grep -m1 -A4 'Exception' "$OUT/playbot/player.log" | tee -a "$OUT/eval.log"; exit 1
fi

log "smoke tour"
rm -rf "$OUT/tour"; mkdir -p "$OUT/tour"
timeout 600 "$PLAYER" -batchmode -logFile "$OUT/tour/player.log" -shatterday-smoke "$OUT/tour" >/dev/null 2>&1
log "smoke exit $? $(ls "$OUT/tour"/*.png 2>/dev/null | wc -l) shots"

if [ $SIM = 1 ]; then
  log "economy sim"
  "$ROOT/tools/unity-batch.sh" -buildTarget Linux64 -executeMethod Shatterday.EditorTools.SimCI.Run -sim-seed 4242 \
    -sim-only classic_balanced,classic_casual,classic_novice,classic_greedy,classic_coached,tough_balanced -sim-out "$OUT/sim" > "$OUT/sim.out" 2>&1
  log "sim done: $(grep -c '^| [a-z]' "$OUT/sim/summary.md" 2>/dev/null) rows"
fi

log "contact sheets"
mkdir -p "$OUT/sheets"
( cd "$OUT/tour" && magick montage $(ls *.png | sort) -tile 4x -geometry 480x270+3+3 -title "tour" -background '#111' -fill white "$OUT/sheets/tour.jpg" )
FILM=( $(ls "$OUT/playbot/film"/*_s*.jpg 2>/dev/null | sort -V) )
n=${#FILM[@]}; per=20; i=0; k=1
while [ $i -lt $n ]; do
  magick montage "${FILM[@]:$i:$per}" -tile 4x -geometry 480x270+3+3 -background '#111' "$OUT/sheets/film_$k.jpg"
  i=$((i+per)); k=$((k+1))
done
( cd "$OUT/playbot/film" && magick montage $(ls *hub*.jpg *_trade.jpg *_workbench.jpg *_suit.jpg *_teacup.jpg *_garden.jpg *_buddies.jpg *_curios.jpg *_log.jpg *summary*.jpg title.jpg 2>/dev/null | sort -u) -tile 4x -geometry 480x270+3+3 -background '#111' "$OUT/sheets/hub_and_menus.jpg" )
log "sheets: $(ls "$OUT/sheets" | tr '\n' ' ')"

python3 "$ROOT/tools/playtest/score.py" "$OUT" | tee -a "$OUT/eval.log"
