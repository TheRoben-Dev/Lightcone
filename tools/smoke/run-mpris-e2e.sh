#!/usr/bin/env bash
# MPRIS and desktop search, end to end, without a desktop: the real app (the Godot .NET editor
# running the project headless) on a private D-Bus session bus, driven with playerctl, gdbus and
# the lightcone CLI. Linux only.
#
#   dotnet build Lightcone.sln && dotnet build src/Lightcone.App/Lightcone.App.csproj
#   tools/smoke/run-mpris-e2e.sh <Godot_v4.x-stable_mono_linux.x86_64> [libmpv.so.2]
#
# Needs dbus-daemon, gdbus, playerctl and ffmpeg. The app uses libmpv from the second argument
# (default: the system's /usr/lib/x86_64-linux-gnu/libmpv.so.2) through LIGHTCONE_LIBMPV.
# Checks: the name registers; Metadata; pause / play-pause / SetPosition / Seek / Volume / Next /
# Previous / Stop / Quit act on the player; `lightcone search --json` finds a clip from a folder set
# up by a defaults.json; `lightcone play <id>` plays it in the running app; OpenUri opens a file;
# Seeked is emitted and Position never is; no ERROR in app.log or Godot's output.
set -euo pipefail
GODOT=$(realpath "$1")
LIBMPV=${2:-/usr/lib/x86_64-linux-gnu/libmpv.so.2}
REPO=$(cd "$(dirname "$0")/../.." && pwd)
APP=$REPO/src/Lightcone.App
CLI=$REPO/src/Lightcone.Cli/bin/Debug/net8.0/lightcone
for t in dbus-daemon gdbus playerctl ffmpeg; do command -v $t >/dev/null || { echo "needs $t"; exit 2; }; done
test -x "$CLI" || { echo "build the CLI first (dotnet build Lightcone.sln)"; exit 2; }

W=$(mktemp -d /tmp/lc-mpris.XXXX)  # short: the single-instance socket path must stay under 108 bytes
BUSPID=
APPPID=
cleanup() {
  [ -n "$APPPID" ] && kill "$APPPID" 2>/dev/null || true
  [ -n "$BUSPID" ] && kill "$BUSPID" 2>/dev/null || true
  rm -rf "$W"
}
trap cleanup EXIT
fail() { echo "FAIL: $*"; echo "--- app.log"; cat "$XDG_DATA_HOME/lightcone/logs/app.log" 2>/dev/null | tail -30; exit 1; }

export HOME=$W/home XDG_RUNTIME_DIR=$W/run XDG_CONFIG_HOME=$W/home/.config XDG_DATA_HOME=$W/home/.local/share XDG_CACHE_HOME=$W/home/.cache
export LIGHTCONE_LIBMPV=$LIBMPV LIGHTCONE_AO=null
mkdir -p "$HOME/Videos/Savefile Clips/Hollow Knight" "$XDG_RUNTIME_DIR" "$W/media"
chmod 700 "$XDG_RUNTIME_DIR"
ffmpeg -v error -y -f lavfi -i testsrc2=size=320x240:rate=25:duration=60 -c:v mpeg4 -q:v 8 "$W/media/movie one.mkv"
ffmpeg -v error -y -f lavfi -i testsrc2=size=320x240:rate=25:duration=40 -c:v mpeg4 -q:v 8 "$W/media/movie two.mkv"
ffmpeg -v error -y -f lavfi -i testsrc2=size=320x240:rate=25:duration=30 -c:v mpeg4 -q:v 8 "$HOME/Videos/Savefile Clips/Hollow Knight/Radiance fight.mp4"

# A first run with the clips folder from the system defaults. The real file is /usr/share/lightcone/defaults.json;
# without root this copies the settings a first run makes from it.
mkdir -p "$XDG_CONFIG_HOME/lightcone"
printf '{ "LocalFolders": [ { "Path": "%s", "Name": "Clips", "Kind": "videos" } ] }\n' "$HOME/Videos/Savefile Clips" > "$XDG_CONFIG_HOME/lightcone/settings.json"

eval "$(dbus-daemon --session --fork --print-address=1 --print-pid=1 | { read -r a; read -r p; echo "export DBUS_SESSION_BUS_ADDRESS='$a'; BUSPID=$p"; })"
dbus-monitor --session "type=signal,path=/org/mpris/MediaPlayer2" > "$W/signals.txt" 2>&1 &

"$GODOT" --headless --path "$APP" -- "$W/media/movie one.mkv" "$W/media/movie two.mkv" > "$W/godot.out" 2>&1 &
APPPID=$!
for _ in $(seq 1 90); do playerctl -l 2>/dev/null | grep -qx lightcone && break; sleep 1; done
playerctl -l 2>/dev/null | grep -qx lightcone || fail "org.mpris.MediaPlayer2.lightcone never appeared"
sleep 3
P="playerctl -p lightcone"
expect() { [ "$2" = "$3" ] || fail "$1: expected '$3', got '$2'"; echo "ok   $1"; }
near() { python3 -c "import sys; sys.exit(0 if abs(float('$2') - $3) <= $4 else 1)" || fail "$1: expected about $3, got $2"; echo "ok   $1 ($2)"; }

expect "status" "$($P status)" Playing
expect "title" "$($P metadata xesam:title)" "movie one"
expect "length" "$($P metadata mpris:length)" 60000000
$P pause; sleep 1; expect "pause" "$($P status)" Paused
$P play-pause; sleep 1; expect "play-pause" "$($P status)" Playing
$P position 20; sleep 1.5; near "SetPosition" "$($P position)" 21 2
$P position 5-; sleep 1.5; near "Seek back" "$($P position)" 17.5 2
$P volume 0.4; sleep 0.5; near "Volume" "$($P volume)" 0.4 0.01
$P next; sleep 3; expect "Next" "$($P metadata xesam:title)" "movie two"
$P previous; sleep 3; expect "Previous" "$($P metadata xesam:title)" "movie one"

ID=$("$CLI" search --json radiance | python3 -c "import json,sys; h=json.load(sys.stdin); assert h[0]['kind']=='clip' and h[0]['source']=='local', h; print(h[0]['id'])") \
  || fail "search --json didn't find the clip"
echo "ok   search --json"
"$CLI" play "$ID" >/dev/null; sleep 4
expect "lightcone play" "$($P metadata xesam:title)" "Radiance fight"
expect "clip artist" "$($P metadata xesam:artist)" "Hollow Knight"
$P open "file://$W/media/movie%20two.mkv"; sleep 3; expect "OpenUri" "$($P metadata xesam:title)" "movie two"
$P stop; sleep 1; expect "Stop" "$($P status)" Stopped
gdbus call --session -d org.mpris.MediaPlayer2.lightcone -o /org/mpris/MediaPlayer2 -m org.mpris.MediaPlayer2.Quit >/dev/null
for _ in $(seq 1 10); do kill -0 "$APPPID" 2>/dev/null || break; sleep 1; done
kill -0 "$APPPID" 2>/dev/null && fail "Quit: the app is still running"
APPPID=
echo "ok   Quit"

grep -q "member=Seeked" "$W/signals.txt" || fail "no Seeked signal"
grep -q '"Position"' "$W/signals.txt" && fail "Position was signalled"
echo "ok   signals (Seeked: $(grep -c member=Seeked "$W/signals.txt"), PropertiesChanged: $(grep -c member=PropertiesChanged "$W/signals.txt"))"
if grep -E " ERROR " "$XDG_DATA_HOME/lightcone/logs/app.log"; then fail "errors in app.log"; fi
if grep -E "^ERROR" "$W/godot.out"; then fail "errors in Godot's output"; fi
echo "passed"
