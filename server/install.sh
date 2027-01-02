#!/usr/bin/env bash
# Lightcone Server installer for Ubuntu Server (22.04 or newer) and Debian 12.
#
#   curl -fsSL https://github.com/TheRoben-Dev/Lightcone/releases/download/server-install/install.sh | sudo bash
#   (test builds: ... | sudo bash -s -- --channel test)
#
# What it does, in order:
#   1. installs Docker if it isn't there
#   2. creates the `lightcone` service user and the `lightcone-media` group that owns library files
#   3. makes /srv/lightcone/media/{Movies,Shows} and /srv/lightcone/inbox
#   4. downloads the stack (a headless Jellyfin + the Lightcone companion) into /opt/lightcone-server
#   5. tests your GPU with a short encode and turns on hardware transcoding if it works
#   6. installs lightcone-host (a small root service for NAS shares, the Samba Inbox and updates)
#   7. starts everything and prints the address and your setup code
#
# Re-running it is safe: it keeps your accounts, settings and media, and updates the stack.
set -euo pipefail

REPO="TheRoben-Dev/Lightcone"
INSTALL="/opt/lightcone-server"
STATE="/var/lib/lightcone-server"
MEDIA_ROOT="/srv/lightcone"
JELLYFIN_IMAGE="jellyfin/jellyfin:10.11.3"
CHANNEL=""
PORT=""
LOCAL=""
IMAGE=""
TAG=""
HWACCEL=""

while [ $# -gt 0 ]; do
  case "$1" in
    --channel) CHANNEL="$2"; shift 2 ;;
    --port) PORT="$2"; shift 2 ;;
    --local) LOCAL="$2"; shift 2 ;;      # a folder with compose.yml, lightcone-host.py, lightcone-server
    --image) IMAGE="$2"; shift 2 ;;      # a companion image you built (e.g. lightcone-server)
    --tag) TAG="$2"; shift 2 ;;          # its tag (e.g. dev)
    --hwaccel) HWACCEL="$2"; shift 2 ;;  # skip the GPU test: qsv, vaapi, nvenc or none
    -h|--help) sed -n '2,17p' "$0"; exit 0 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

say() { printf '\033[1;35m==>\033[0m %s\n' "$*"; }
note() { printf '    %s\n' "$*"; }
die() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }
envval() { grep -E "^$1=" "$INSTALL/.env" 2>/dev/null | tail -1 | cut -d= -f2- || true; }

# newest_version <stable|test> <installed version>: prints the version to run, never an older one than installed.
# Asks versions.json on the rolling server-install release, which isn't under GitHub's API limit (60 requests an
# hour for a whole network); the API is only the way out when that file can't be read. GitHub lists releases in no
# dependable order (test.9 came before test.20), so the numbers decide. The same function is in server/install.sh and
# server/deploy/lightcone-server; server/tests/versions.sh checks that they match.
newest_version() {
  python3 -I - "$REPO" "$1" "${2:-}" <<'PY'
import json, re, sys, time, urllib.error, urllib.request
repo, channel, installed = sys.argv[1:4]

def key(v):
    m = re.fullmatch(r"(\d+)\.(\d+)\.(\d+)(?:-test\.(\d+))?", v or "")
    return tuple(int(x) for x in m.groups()[:3]) + (int(m[4]) if m[4] else float("inf"),) if m else ()

def get(url):
    req = urllib.request.Request(url, headers={"User-Agent": "lightcone-server"})
    with urllib.request.urlopen(req, timeout=20) as r:
        return json.load(r)

def from_file():
    try:
        v = get(f"https://github.com/{repo}/releases/download/server-install/versions.json")[channel]["version"]
        return v if key(v) else None
    except (OSError, ValueError, KeyError, TypeError):
        return None

def from_api():
    for page in (1, 2, 3):
        releases = get(f"https://api.github.com/repos/{repo}/releases?per_page=100&page={page}")
        found = [r["tag_name"][8:] for r in releases if r["tag_name"].startswith("server-v") and not r["draft"]]
        found = [v for v in found if key(v) and (channel == "test" or "-test" not in v)]
        if found or len(releases) < 100:
            return max(found, key=key, default=None)

try:
    newest = from_file() or from_api()
except urllib.error.HTTPError as e:
    if e.code in (403, 429) and e.headers.get("x-ratelimit-remaining") == "0":
        at = time.strftime("%H:%M", time.localtime(int(e.headers.get("x-ratelimit-reset") or time.time() + 3600)))
        sys.exit(f"GitHub only answers a number of questions an hour from one network, and yours has used them up. Try again after {at}.")
    sys.exit(f"GitHub answered with error {e.code}. Try again in a while.")
except (OSError, ValueError) as e:
    sys.exit(f"Couldn't reach GitHub: {e}")
if not newest:
    sys.exit(f"No Lightcone Server release found on the {channel} channel.")
if key(installed) > key(newest):
    print(f"The newest {channel} version is {newest}, older than {installed} which you have. Keeping {installed}.", file=sys.stderr)
    newest = installed
print(newest)
PY
}

[ "$(id -u)" -eq 0 ] || die "Run this with sudo."
command -v systemctl >/dev/null || die "Lightcone Server needs a systemd-based Linux (Ubuntu Server or Debian)."
command -v apt-get >/dev/null || die "This installer is for Ubuntu and Debian. Other distros: see server/README.md."
case "$(uname -m)" in x86_64|aarch64) ;; *) die "Lightcone Server runs on 64-bit x86 or ARM." ;; esac

# Keep earlier answers on a re-run.
CHANNEL="${CHANNEL:-$(envval LIGHTCONE_CHANNEL)}"; CHANNEL="${CHANNEL:-stable}"
PORT="${PORT:-$(envval LIGHTCONE_PORT)}"; PORT="${PORT:-8650}"
IMAGE="${IMAGE:-$(envval LIGHTCONE_IMAGE)}"
[ "$CHANNEL" = stable ] || [ "$CHANNEL" = test ] || die "--channel is stable or test."

export DEBIAN_FRONTEND=noninteractive

# ---------------------------------------------------------------- 1. Docker
if ! docker compose version >/dev/null 2>&1; then
  say "Installing Docker"
  apt-get update -qq
  apt-get install -y -qq ca-certificates curl >/dev/null
  if ! apt-get install -y -qq docker.io docker-compose-v2 >/dev/null 2>&1; then
    curl -fsSL https://get.docker.com | sh >/dev/null
  fi
  systemctl enable --now docker >/dev/null
  docker compose version >/dev/null 2>&1 || die "Docker Compose didn't install. Install Docker by hand (docs.docker.com/engine/install) and run this again."
fi
command -v curl >/dev/null || apt-get install -y -qq curl >/dev/null
command -v python3 >/dev/null || apt-get install -y -qq python3 >/dev/null
command -v setfacl >/dev/null || apt-get install -y -qq acl >/dev/null || true   # read access for library folders

# ---------------------------------------------------------------- 2. user and groups
say "Setting up the lightcone user and the lightcone-media group"
getent group lightcone-media >/dev/null || groupadd --system lightcone-media
id lightcone >/dev/null 2>&1 || useradd --system --user-group --home-dir "$STATE" --no-create-home --shell /usr/sbin/nologin lightcone
usermod -aG lightcone-media lightcone
if [ -n "${SUDO_USER:-}" ] && [ "$SUDO_USER" != root ]; then
  usermod -aG lightcone-media "$SUDO_USER"   # so you can manage library files yourself
fi
LC_UID="$(id -u lightcone)"
LC_GID="$(getent group lightcone | cut -d: -f3)"
MEDIA_GID="$(getent group lightcone-media | cut -d: -f3)"
RENDER_GID="$(getent group render | cut -d: -f3 || true)"
RENDER_GID="${RENDER_GID:-$(getent group video | cut -d: -f3 || echo 44)}"

# ---------------------------------------------------------------- 3. folders
say "Making folders"
install -d -m 755 "$INSTALL" /run/lightcone /mnt/lightcone /etc/lightcone
install -d -m 750 -o "$LC_UID" -g "$LC_GID" "$STATE" "$STATE/data" "$STATE/jellyfin" "$STATE/jellyfin/config" "$STATE/jellyfin/cache"
for d in "$MEDIA_ROOT" "$MEDIA_ROOT/media" "$MEDIA_ROOT/media/Movies" "$MEDIA_ROOT/media/Shows" "$MEDIA_ROOT/inbox"; do
  [ -d "$d" ] || install -d -m 2775 -o "$LC_UID" -g "$MEDIA_GID" "$d"
done
echo 'd /run/lightcone 0755 root root -' > /etc/tmpfiles.d/lightcone.conf

# ---------------------------------------------------------------- 4. the stack
if [ -n "$LOCAL" ]; then
  VERSION="${TAG:-dev}"
  say "Using the stack in $LOCAL"
  for f in compose.yml compose.gpu.yml compose.nvidia.yml lightcone-host.py lightcone-server; do
    cp "$LOCAL/$f" "$INSTALL/$f"
  done
else
  if [ -n "$TAG" ]; then
    VERSION="$TAG"
  else
    say "Finding the newest $CHANNEL version"
    VERSION="$(newest_version "$CHANNEL" "$(envval LIGHTCONE_TAG)")" || exit 1   # it has said why
  fi
  note "Lightcone Server $VERSION"
  base="https://github.com/$REPO/releases/download/server-v$VERSION"
  for f in compose.yml compose.gpu.yml compose.nvidia.yml lightcone-host.py lightcone-server; do
    curl -fsSL "$base/$f" -o "$INSTALL/$f.new" || die "Couldn't download $f."
    mv "$INSTALL/$f.new" "$INSTALL/$f"
  done
fi
chmod 755 "$INSTALL/lightcone-host.py" "$INSTALL/lightcone-server"
install -m 755 "$INSTALL/lightcone-server" /usr/local/bin/lightcone-server

# Metadata language and country from the system locale (sv_SE.UTF-8 -> sv / SE).
LANG_CODE="$(envval LIGHTCONE_METADATA_LANGUAGE)"; COUNTRY="$(envval LIGHTCONE_METADATA_COUNTRY)"
if [ -z "$LANG_CODE" ]; then
  loc="$(. /etc/default/locale 2>/dev/null; echo "${LANG:-en_US}")"
  LANG_CODE="$(echo "$loc" | cut -c1-2)"; COUNTRY="$(echo "$loc" | cut -d_ -f2 | cut -c1-2)"
  case "$LANG_CODE" in [a-z][a-z]) ;; *) LANG_CODE=en ;; esac
  case "$COUNTRY" in [A-Z][A-Z]) ;; *) COUNTRY=US ;; esac
fi
TZ_NAME="$(timedatectl show -p Timezone --value 2>/dev/null || cat /etc/timezone 2>/dev/null || echo UTC)"

write_env() {
  cat > "$INSTALL/.env" <<EOF
# Written by install.sh. Re-run install.sh to change it.
COMPOSE_FILE=$COMPOSE_FILE
LIGHTCONE_TAG=$VERSION
LIGHTCONE_CHANNEL=$CHANNEL
LIGHTCONE_IMAGE=${IMAGE:-ghcr.io/theroben-dev/lightcone-server}
LIGHTCONE_PORT=$PORT
LIGHTCONE_STATE=$STATE
LIGHTCONE_UID=$LC_UID
LIGHTCONE_GID=$LC_GID
LIGHTCONE_MEDIA_GID=$MEDIA_GID
LIGHTCONE_RENDER_GID=$RENDER_GID
LIGHTCONE_HWACCEL=$HWACCEL
LIGHTCONE_GPU=$GPU
LIGHTCONE_METADATA_LANGUAGE=$LANG_CODE
LIGHTCONE_METADATA_COUNTRY=$COUNTRY
TZ=$TZ_NAME
EOF
  chmod 640 "$INSTALL/.env"
}

# ---------------------------------------------------------------- 5. hardware transcoding
say "Downloading Jellyfin"
docker pull -q "$JELLYFIN_IMAGE" >/dev/null || die "Couldn't download Jellyfin from Docker Hub."

GPU="$(lspci 2>/dev/null | grep -Ei 'vga|3d|display' | sed 's/^[^:]*: //' | head -1 || true)"
ffmpeg_test() {   # ffmpeg_test <docker run args...> -- <encoder args...>
  local run=() enc=()
  while [ "$1" != -- ]; do run+=("$1"); shift; done; shift
  enc=("$@")
  timeout 60 docker run --rm "${run[@]}" --user "$LC_UID:$LC_GID" --group-add "$RENDER_GID" \
    --entrypoint /usr/lib/jellyfin-ffmpeg/ffmpeg "$JELLYFIN_IMAGE" -hide_banner -v error \
    "${enc[@]}" -f null - >/dev/null 2>&1
}
if [ -z "$HWACCEL" ]; then
  say "Testing hardware transcoding${GPU:+ on $GPU}"
  HWACCEL=none
  src=(-f lavfi -i testsrc2=size=1920x1080:rate=30 -t 3)
  if command -v nvidia-smi >/dev/null && nvidia-smi >/dev/null 2>&1; then
    if docker info 2>/dev/null | grep -qi nvidia; then
      ffmpeg_test --gpus all -e NVIDIA_DRIVER_CAPABILITIES=all -- "${src[@]}" -c:v h264_nvenc && HWACCEL=nvenc
    else
      note "NVIDIA GPU found, but Docker can't use it yet. Install the NVIDIA Container Toolkit and run this again:"
      note "  https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html"
    fi
  fi
  if [ "$HWACCEL" = none ] && [ -e /dev/dri/renderD128 ]; then
    if echo "$GPU" | grep -qi intel && ffmpeg_test --device /dev/dri -- -init_hw_device vaapi=va:/dev/dri/renderD128 -init_hw_device qsv=qs@va -filter_hw_device qs "${src[@]}" -vf 'format=nv12,hwupload=extra_hw_frames=64' -c:v h264_qsv; then
      HWACCEL=qsv
    elif ffmpeg_test --device /dev/dri -- -init_hw_device vaapi=va:/dev/dri/renderD128 -filter_hw_device va "${src[@]}" -vf 'format=nv12,hwupload' -c:v h264_vaapi; then
      HWACCEL=vaapi
    fi
  fi
fi
case "$HWACCEL" in
  qsv|vaapi) COMPOSE_FILE="compose.yml:compose.gpu.yml"; note "Hardware transcoding: on ($HWACCEL)" ;;
  nvenc) COMPOSE_FILE="compose.yml:compose.nvidia.yml"; note "Hardware transcoding: on (NVENC)" ;;
  *) HWACCEL=none; COMPOSE_FILE="compose.yml"; note "Hardware transcoding: off (the CPU converts; most files play directly anyway)" ;;
esac
# Folders added outside /srv, /mnt and /media (Settings > Libraries or `lightcone-server add-folder`).
[ -f "$INSTALL/compose.folders.yml" ] && COMPOSE_FILE="$COMPOSE_FILE:compose.folders.yml"
write_env

# ---------------------------------------------------------------- 6. host helper
say "Installing the host helper"
cat > /etc/systemd/system/lightcone-host.service <<EOF
[Unit]
Description=Lightcone Server host helper (NAS shares, Samba Inbox, updates)
After=network-online.target docker.service
Wants=network-online.target

[Service]
ExecStart=/usr/bin/python3 -I $INSTALL/lightcone-host.py
Environment=LIGHTCONE_INSTALL_DIR=$INSTALL
Restart=on-failure
RestartSec=3

[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl enable lightcone-host >/dev/null 2>&1
systemctl restart lightcone-host

# ---------------------------------------------------------------- 7. start
say "Starting Lightcone Server"
cd "$INSTALL"
BEFORE="$(docker inspect -f '{{.Config.Image}}' lightcone-server 2>/dev/null | sed -n 's/.*:\([^:/]*\)$/\1/p' || true)"
if [ -z "$IMAGE" ] || [ "$IMAGE" = ghcr.io/theroben-dev/lightcone-server ]; then
  docker compose pull -q || die "Couldn't download the Lightcone Server image."
fi
docker compose up -d --remove-orphans

if command -v ufw >/dev/null && ufw status 2>/dev/null | grep -q "Status: active"; then
  ufw allow "$PORT/tcp" comment "Lightcone Server" >/dev/null
  note "Opened port $PORT in the firewall (ufw)"
fi

for _ in $(seq 1 60); do
  curl -fs "http://127.0.0.1:$PORT/api/hello" >/dev/null 2>&1 && break
  sleep 2
done
curl -fs "http://127.0.0.1:$PORT/api/hello" >/dev/null 2>&1 || die "Lightcone Server didn't start. See: lightcone-server logs"
"$INSTALL/lightcone-server" clean-images "$BEFORE" || true   # older images; the version before this one stays

echo
printf '\033[1;35m  Lightcone Server %s is running.\033[0m\n' "$VERSION"
for ip in $(hostname -I 2>/dev/null); do
  case "$ip" in *:*|172.1[6-9].*|172.2[0-9].*|172.3[01].*) ;; *) echo "  Open http://$ip:$PORT in a browser on your network." ;; esac
done
docker exec lightcone-server /app/lightcone-server pair 2>/dev/null | sed 's/^/  /' || true
echo
if ! command -v tailscale >/dev/null; then
  echo "  Watching away from home? Tailscale is the easy, private way (optional):"
  echo "    curl -fsSL https://tailscale.com/install.sh | sh && sudo tailscale up"
fi
echo "  Manage it with: lightcone-server status | logs | pair | update | backup"
