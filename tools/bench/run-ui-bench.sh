#!/usr/bin/env bash
# UI frame-time benchmark with a large made-up library (see src/Lightcone.App/Scripts/UiBench.cs).
#
#   tools/bench/run-ui-bench.sh <godot-mono-editor | exported Lightcone.x86_64> <out-dir> [movies]
#
# Runs under Xvfb in a throwaway $HOME unless BENCH_DISPLAY=1 (then on the real display, with the
# real user's settings untouched: the fake home is still used). Writes <out-dir>/ui-bench.txt.
set -euo pipefail
GODOT=$(realpath "$1")
OUT=$(realpath -m "$2")
MOVIES=${3:-8000}
ROOT=$(cd "$(dirname "$0")/../.." && pwd)
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
export HOME="$WORK/home" XDG_RUNTIME_DIR="$WORK/run"
export XDG_CONFIG_HOME="$HOME/.config" XDG_DATA_HOME="$HOME/.local/share" XDG_CACHE_HOME="$HOME/.cache"
mkdir -p "$HOME" "$XDG_RUNTIME_DIR" "$OUT"
chmod 700 "$XDG_RUNTIME_DIR"
cd "$ROOT/src/Lightcone.App"
PROJECT=(--path .)
[ "$(basename "$GODOT")" = "Lightcone.x86_64" ] && PROJECT=()
RUN=(timeout 600)
[ "${BENCH_DISPLAY:-0}" = "1" ] || RUN+=(xvfb-run -a -s "-screen 0 1280x800x24")
"${RUN[@]}" "$GODOT" "${PROJECT[@]}" --rendering-driver "${BENCH_DRIVER:-opengl3_es}" \
  -- --windowed "--ui-bench=$MOVIES" "$OUT" 2>&1 | tee "$OUT/godot.log" | grep -vE "^(WARNING|     at)" | tail -80
cp "$XDG_DATA_HOME"/lightcone/logs/app.log "$OUT/app.log" 2>/dev/null || true
test -f "$OUT/ui-bench.txt"
