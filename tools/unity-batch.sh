#!/usr/bin/env bash
# Run the Shatterday Unity project headless.
#   tools/unity-batch.sh [-executeMethod Some.Method] [extra unity args...]
# Logs go to builds/logs/<timestamp>.log; prints compile errors at the end.
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$ROOT/Shatterday"
EDITOR="${UNITY_EDITOR:-$HOME/Unity/Hub/Editor/6000.6.2f1/Editor/Unity}"
export LD_LIBRARY_PATH="$HOME/.local/lib/unity-compat${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
mkdir -p "$ROOT/builds/logs"
LOG="$ROOT/builds/logs/$(date +%Y%m%d-%H%M%S).log"
"$EDITOR" -batchmode -nographics -projectPath "$PROJECT" -logFile "$LOG" "$@" -quit
CODE=$?
echo "exit=$CODE log=$LOG"
grep -E "error CS[0-9]+|Shader error|Compilation failed|Scripts have compiler errors" "$LOG" | sort -u | head -60
grep -E "^\[SHATTERDAY\]" "$LOG" | tail -200
exit $CODE
