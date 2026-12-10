#!/usr/bin/env bash
# Like unity-batch.sh but with a graphics device (for screenshots / render tests).
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$ROOT/Shatterday"
EDITOR="${UNITY_EDITOR:-$HOME/Unity/Hub/Editor/6000.6.2f1/Editor/Unity}"
export LD_LIBRARY_PATH="$HOME/.local/lib/unity-compat${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
mkdir -p "$ROOT/builds/logs"
LOG="$ROOT/builds/logs/gfx-$(date +%Y%m%d-%H%M%S).log"
"$EDITOR" -batchmode -projectPath "$PROJECT" -logFile "$LOG" "$@" -quit
CODE=$?
echo "exit=$CODE log=$LOG"
grep -E "error CS[0-9]+|Shader error|Compilation failed" "$LOG" | sort -u | head -60
grep -E "^\[SHATTERDAY\]" "$LOG" | tail -200
exit $CODE
