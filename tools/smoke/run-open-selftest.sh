#!/usr/bin/env bash
# Open-a-file self-test for an exported Linux build, installed the way a system package does it:
# a read-only copy (like /opt/lightcone) marked packaged, a fake $HOME, generated media.
#
#   tools/smoke/run-open-selftest.sh <export dir with Lightcone.x86_64, lightcone and lib/>
#
# Checks, each with its own fresh $HOME:
#   1. `lightcone <video with spaces> <file:// audio>` under Xvfb (GL render path): the CLI execs
#      the app, which plays the queue and exits 0 after the first video frame and the audio start.
#   2. `Lightcone.x86_64 --headless <video> -- --self-test` (software render path).
#   3. `Lightcone.x86_64 --headless <missing file>`: exits non-zero after the error.
#   4. A second `lightcone` call is handed to the running app (single instance) and exits 0.
# After each run: nothing was written in the install folder, everything the app wrote is under the
# fake XDG folders, and app.log has no errors.
set -euo pipefail
BUILD=$(realpath "$1")
WORK=$(mktemp -d)
trap 'chmod -R u+w "$WORK" 2>/dev/null; rm -rf "$WORK"' EXIT
command -v ffmpeg >/dev/null || { echo "needs ffmpeg"; exit 2; }

MEDIA="$WORK/media dir"
mkdir -p "$MEDIA"
ffmpeg -v error -f lavfi -i testsrc2=size=320x240:rate=25:duration=3 -c:v mpeg4 -q:v 6 -pix_fmt yuv420p "$MEDIA/clip one.mkv"
ffmpeg -v error -f lavfi -i sine=frequency=440:duration=3 -c:a flac "$MEDIA/tone ü.flac"

# The install: read-only, packaged (as with /usr/share/lightcone/packaged).
INSTALL="$WORK/opt/lightcone"
mkdir -p "$INSTALL"
cp -a "$BUILD"/. "$INSTALL/"
chmod -R a-w "$INSTALL"
(cd "$INSTALL" && find . | sort > "$WORK/install-before.txt")
export LIGHTCONE_PACKAGED=1 LIGHTCONE_AO=null

fresh_home() {
  export HOME="$WORK/home-$1" XDG_RUNTIME_DIR="$WORK/run-$1"
  export XDG_CONFIG_HOME="$HOME/.config" XDG_DATA_HOME="$HOME/.local/share" XDG_CACHE_HOME="$HOME/.cache"
  mkdir -p "$HOME" "$XDG_RUNTIME_DIR"
  chmod 700 "$XDG_RUNTIME_DIR"
}

check_after() {  # name
  local log="$XDG_DATA_HOME/lightcone/logs/app.log"
  (cd "$INSTALL" && find . | sort > "$WORK/install-after.txt")
  if ! diff -u "$WORK/install-before.txt" "$WORK/install-after.txt"; then
    echo "FAIL $1: files appeared in the install folder"; exit 1
  fi
  test -f "$log" || { echo "FAIL $1: no app.log under XDG_DATA_HOME"; exit 1; }
  # Errors, or any attempt to write next to the binary, in the app's log.
  if grep -E " ERROR |override.cfg|Read-only file system|UnauthorizedAccess|Permission denied" "$log"; then
    echo "FAIL $1: errors in app.log"; exit 1
  fi
  # Nothing in $HOME outside the XDG folders, apart from Godot's own data under XDG_DATA_HOME.
  local stray
  stray=$(cd "$HOME" && find . -mindepth 1 -maxdepth 1 ! -name .config ! -name .local ! -name .cache | head -5)
  if [ -n "$stray" ]; then
    echo "FAIL $1: wrote outside the XDG folders: $stray"; exit 1
  fi
  echo "ok   $1"
}

# 1. CLI -> app, GL under Xvfb, a queue of video + audio (file:// URI, percent-encoded).
fresh_home cli
uri="file://$(python3 -c 'import sys, urllib.parse; print(urllib.parse.quote(sys.argv[1]))' "$MEDIA/tone ü.flac")"
cd "$MEDIA"
LIGHTCONE_SELF_TEST=1 timeout 180 xvfb-run -a -s "-screen 0 1280x800x24" "$INSTALL/lightcone" "clip one.mkv" "$uri" > "$WORK/cli.out" 2>&1 \
  || { cat "$WORK/cli.out"; tail -40 "$XDG_DATA_HOME/lightcone/logs/app.log" 2>/dev/null; echo "FAIL cli: exit $?"; exit 1; }
grep -q "self-test: passed" "$XDG_DATA_HOME/lightcone/logs/app.log" || { tail -40 "$XDG_DATA_HOME/lightcone/logs/app.log"; echo "FAIL cli: no pass line"; exit 1; }
grep "decoder:" "$XDG_DATA_HOME/lightcone/logs/app.log" | head -1
check_after "cli (xvfb, GL): video then audio"

# 2. App binary directly, headless (software render path).
fresh_home headless
timeout 180 "$INSTALL/Lightcone.x86_64" --headless "$MEDIA/clip one.mkv" -- --self-test > "$WORK/headless.out" 2>&1 \
  || { cat "$WORK/headless.out"; tail -40 "$XDG_DATA_HOME/lightcone/logs/app.log" 2>/dev/null; echo "FAIL headless"; exit 1; }
grep -q "self-test: passed" "$XDG_DATA_HOME/lightcone/logs/app.log"
check_after "Lightcone.x86_64 --headless"

# 3. A missing file: the error, then a non-zero exit.
fresh_home missing
set +e
timeout 120 "$INSTALL/Lightcone.x86_64" --headless "$MEDIA/nope.mkv" > "$WORK/missing.out" 2>&1
code=$?
set -e
[ "$code" -ne 0 ] && [ "$code" -ne 124 ] || { cat "$WORK/missing.out"; echo "FAIL missing: exit $code"; exit 1; }
grep -q "shown error: Can't open nope" "$XDG_DATA_HOME/lightcone/logs/app.log" || { echo "FAIL missing: no error shown"; exit 1; }
echo "ok   missing file exits $code"

# 4. Single instance: a second launch hands its item to the running app and exits 0.
fresh_home single
timeout 120 "$INSTALL/Lightcone.x86_64" --headless --quit-after 2400 > "$WORK/first.out" 2>&1 &
first=$!
for _ in $(seq 1 100); do [ -S "$XDG_RUNTIME_DIR/lightcone/lightcone.sock" ] && break; sleep 0.2; done
[ -S "$XDG_RUNTIME_DIR/lightcone/lightcone.sock" ] || { cat "$WORK/first.out"; echo "FAIL single: no socket"; exit 1; }
timeout 30 "$INSTALL/lightcone" --enqueue "$MEDIA/clip one.mkv" | tee "$WORK/second.out"
grep -q "Sent 1 item" "$WORK/second.out"
sleep 2
grep -q "second launch: 1 item(s), enqueue" "$XDG_DATA_HOME/lightcone/logs/app.log" || { echo "FAIL single: not received"; exit 1; }
kill "$first" 2>/dev/null || true
wait "$first" 2>/dev/null || true
echo "ok   second launch handed over"
echo "open-a-file self-test passed"
