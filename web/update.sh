#!/usr/bin/env bash
# Lightcone Web updater. Installed by install.sh at /opt/lightcone-web/update.sh, and run by:
#   - Settings > Updates in the app (the server runs it with --no-restart, then restarts itself)
#   - the nightly auto-update, at the hour set in Settings
#   - you:  lightcone-web update [--channel test|stable]
#
# Options:
#   --channel stable|test   stable releases only, or test pre-releases too (remembered)
#   --version X             install a specific version (also for going back)
#   --local FILE            install from a downloaded lightcone-web-linux-*.tar.gz
#   --force                 reinstall even when already up to date
#   --no-restart            don't restart the service (the server restarts itself)
#
# Exit codes: 0 updated, 3 already up to date, anything else failed.
# Keeps the last 3 versions in /opt/lightcone-web/versions, so going back is instant:
#   lightcone-web update --version <older version>
set -euo pipefail

REPO="TheRoben-Dev/Lightcone"
PREFIX="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CHANNEL=""
WANT=""
LOCAL=""
FORCE=0
RESTART=1

while [ $# -gt 0 ]; do
  case "$1" in
    --channel) CHANNEL="$2"; shift 2 ;;
    --version) WANT="${2#web-v}"; WANT="${WANT#v}"; shift 2 ;;
    --local) LOCAL="$2"; shift 2 ;;
    --force) FORCE=1; shift ;;
    --no-restart) RESTART=0; shift ;;
    -h|--help) sed -n '2,18p' "$0"; exit 0 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

if [ -z "$CHANNEL" ]; then
  CHANNEL="$(cat "$PREFIX/channel" 2>/dev/null || echo stable)"
fi
case "$CHANNEL" in stable|test) ;; *) echo "Channel must be stable or test." >&2; exit 2 ;; esac
[ -w "$PREFIX" ] && echo "$CHANNEL" > "$PREFIX/channel" || true

case "$(uname -m)" in
  x86_64|amd64) ARCH="x64" ;;
  aarch64|arm64) ARCH="arm64" ;;
  *) echo "Unsupported CPU: $(uname -m)" >&2; exit 1 ;;
esac
ASSET="lightcone-web-linux-$ARCH.tar.gz"

CURRENT=""
[ -L "$PREFIX/current" ] && CURRENT="$(basename "$(readlink "$PREFIX/current")")"

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

if [ -n "$LOCAL" ]; then
  cp "$LOCAL" "$TMP/$ASSET"
  VERSION=""
else
  command -v python3 >/dev/null || { echo "update.sh needs python3." >&2; exit 1; }
  curl -fsSL -H "Accept: application/vnd.github+json" -H "User-Agent: lightcone-web-updater" \
    "https://api.github.com/repos/$REPO/releases?per_page=40" -o "$TMP/releases.json"
  # Pick the newest web-v release for this channel (test builds sort below their final release).
  read -r VERSION URL SUMURL < <(python3 - "$TMP/releases.json" "$CHANNEL" "$ASSET" "$WANT" <<'PY'
import json, re, sys
releases, channel, asset, want = json.load(open(sys.argv[1])), sys.argv[2], sys.argv[3], sys.argv[4]
def key(v):
    m = re.match(r'^(\d+)\.(\d+)\.(\d+)(?:-test\.(\d+))?', v)
    if not m: return (0, 0, 0, 0)
    a, b, c, t = m.groups()
    return (int(a), int(b), int(c), int(t) if t else 10**9)
best = None
for r in releases:
    tag = r.get('tag_name', '')
    if not tag.startswith('web-v') or r.get('draft'): continue
    v = tag[5:]
    if want and v != want: continue
    if r.get('prerelease') and channel != 'test' and not want: continue
    files = {a['name']: a['browser_download_url'] for a in r.get('assets', [])}
    if asset not in files: continue
    if best is None or key(v) > key(best[0]):
        best = (v, files[asset], files.get(asset + '.sha256', '-'))
print(*(best or ('-', '-', '-')))
PY
)
  if [ "$VERSION" = "-" ]; then
    echo "No Lightcone Web release found for $ASSET on the $CHANNEL channel${WANT:+ (version $WANT)}." >&2
    exit 1
  fi
  if [ "$VERSION" = "$CURRENT" ] && [ $FORCE -eq 0 ]; then
    echo "Already up to date ($CURRENT)."
    exit 3
  fi
  if [ -d "$PREFIX/versions/$VERSION" ] && [ -x "$PREFIX/versions/$VERSION/lightcone-web" ] && [ $FORCE -eq 0 ]; then
    echo "Version $VERSION is already downloaded."
  else
    echo "Downloading Lightcone Web $VERSION"
    curl -fL --retry 3 -sS "$URL" -o "$TMP/$ASSET"
    if [ "$SUMURL" != "-" ]; then
      curl -fsSL --retry 3 "$SUMURL" -o "$TMP/sum"
      (cd "$TMP" && echo "$(awk '{print $1}' sum)  $ASSET" | sha256sum -c --quiet -) || { echo "Checksum mismatch, not installing." >&2; exit 1; }
    fi
  fi
fi

if [ -f "$TMP/$ASSET" ]; then
  mkdir -p "$TMP/x"
  tar -xzf "$TMP/$ASSET" -C "$TMP/x"
  SRC="$TMP/x/lightcone-web"
  [ -x "$SRC/lightcone-web" ] || { echo "The download doesn't look like a Lightcone Web build." >&2; exit 1; }
  [ -z "$VERSION" ] && VERSION="$(cat "$SRC/VERSION")"
  if [ "$VERSION" = "$CURRENT" ] && [ $FORCE -eq 0 ]; then
    echo "Already up to date ($CURRENT)."
    exit 3
  fi
  rm -rf "$PREFIX/versions/$VERSION.new"
  mkdir -p "$PREFIX/versions"
  cp -a "$SRC" "$PREFIX/versions/$VERSION.new"
  rm -rf "$PREFIX/versions/$VERSION"
  mv "$PREFIX/versions/$VERSION.new" "$PREFIX/versions/$VERSION"
fi

# Switch atomically: a new link renamed over the old one.
ln -sfn "versions/$VERSION" "$PREFIX/current.new"
mv -T "$PREFIX/current.new" "$PREFIX/current"

# The updater updates itself too, for the next run.
if [ -f "$PREFIX/versions/$VERSION/update.sh" ]; then
  cp "$PREFIX/versions/$VERSION/update.sh" "$PREFIX/update.sh.new" && chmod 755 "$PREFIX/update.sh.new" && mv "$PREFIX/update.sh.new" "$PREFIX/update.sh"
fi

# Keep the newest 3 versions (and whatever is current).
ls -1 "$PREFIX/versions" | grep -v '\.new$' | python3 -c '
import re, sys
def key(v):
    m = re.match(r"^(\d+)\.(\d+)\.(\d+)(?:-test\.(\d+))?", v)
    if not m: return (0, 0, 0, 0)
    a, b, c, t = m.groups()
    return (int(a), int(b), int(c), int(t) if t else 10**9)
vs = sorted((l.strip() for l in sys.stdin if l.strip()), key=key, reverse=True)
print("\n".join(vs[3:]))' 2>/dev/null | while read -r old; do
  if [ -n "$old" ] && [ "$old" != "$VERSION" ]; then rm -rf "${PREFIX:?}/versions/$old"; fi
done || true

if [ "$(id -u)" -eq 0 ] && id lightcone >/dev/null 2>&1; then
  chown -R lightcone:lightcone "$PREFIX"
fi

echo "Installed Lightcone Web $VERSION${CURRENT:+ (was $CURRENT)}."

if [ $RESTART -eq 1 ] && command -v systemctl >/dev/null && systemctl list-unit-files lightcone-web.service >/dev/null 2>&1; then
  if [ "$(id -u)" -eq 0 ]; then systemctl restart lightcone-web; else sudo systemctl restart lightcone-web; fi
  echo "Restarted the lightcone-web service."
fi
exit 0
