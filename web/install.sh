#!/usr/bin/env bash
# Lightcone Web installer for Ubuntu / Debian servers.
#
#   curl -fsSL https://raw.githubusercontent.com/TheRoben-Dev/Lightcone/claude/project-thread-sasboo/web/install.sh | sudo bash
#   (add  -s -- --channel test  after bash for test builds)
#
# What it does:
#   - installs ffmpeg (for converting video the iPhone/iPad can't play directly)
#   - downloads the latest Lightcone Web release into /opt/lightcone-web/versions/<version>
#   - creates a "lightcone" system user, data in /var/lib/lightcone-web
#   - installs a systemd service (lightcone-web) on port 8650
#   - installs the `lightcone-web` command (pair, update, status, logs, uninstall)
#   - puts update.sh next to the install so the server can update itself from Settings > Updates
#
# Re-running it is safe: it updates to the latest version and keeps your data.
set -euo pipefail

REPO="TheRoben-Dev/Lightcone"
PREFIX="/opt/lightcone-web"
DATA="/var/lib/lightcone-web"
USER_NAME="lightcone"
PORT="8650"
CHANNEL="stable"
LOCAL=""

while [ $# -gt 0 ]; do
  case "$1" in
    --channel) CHANNEL="$2"; shift 2 ;;
    --port) PORT="$2"; shift 2 ;;
    --local) LOCAL="$2"; shift 2 ;;   # install from a tarball you already have
    -h|--help) sed -n '2,16p' "$0"; exit 0 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

say() { printf '\033[1;35m==>\033[0m %s\n' "$*"; }
die() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }

[ "$(id -u)" -eq 0 ] || die "Run this with sudo."
command -v systemctl >/dev/null || die "This installer needs systemd. Use the Docker image instead (see web/README.md)."

case "$(uname -m)" in
  x86_64|amd64) ARCH="x64" ;;
  aarch64|arm64) ARCH="arm64" ;;
  *) die "Unsupported CPU: $(uname -m). Lightcone Web runs on x86_64 and arm64." ;;
esac

say "Installing ffmpeg and tools"
if command -v apt-get >/dev/null; then
  DEBIAN_FRONTEND=noninteractive apt-get update -qq
  DEBIAN_FRONTEND=noninteractive apt-get install -y -qq ffmpeg curl ca-certificates tar python3 >/dev/null
elif command -v dnf >/dev/null; then
  dnf install -y -q ffmpeg curl tar python3 || dnf install -y -q ffmpeg-free curl tar python3
else
  command -v ffmpeg >/dev/null || die "Install ffmpeg with your package manager, then run this again."
fi

if ! id "$USER_NAME" >/dev/null 2>&1; then
  say "Creating the $USER_NAME system user"
  useradd --system --home-dir "$DATA" --shell /usr/sbin/nologin "$USER_NAME"
fi
# Hardware video conversion (Intel Quick Sync, AMD) needs the render group.
getent group render >/dev/null && usermod -aG render "$USER_NAME" || true
getent group video >/dev/null && usermod -aG video "$USER_NAME" || true

mkdir -p "$PREFIX/versions" "$DATA"
chown "$USER_NAME:$USER_NAME" "$DATA"
chmod 750 "$DATA"

# update.sh does the download, checksum and switch; install.sh just bootstraps it.
SELF_DIR="$(cd "$(dirname "${BASH_SOURCE[0]:-$0}")" 2>/dev/null && pwd || echo "")"
if [ -n "$SELF_DIR" ] && [ -f "$SELF_DIR/update.sh" ]; then
  install -m 755 "$SELF_DIR/update.sh" "$PREFIX/update.sh"
else
  say "Fetching update.sh"
  curl -fsSL "https://raw.githubusercontent.com/$REPO/claude/project-thread-sasboo/web/update.sh" -o "$PREFIX/update.sh"
  chmod 755 "$PREFIX/update.sh"
fi
echo "$CHANNEL" > "$PREFIX/channel"

say "Downloading Lightcone Web ($CHANNEL channel)"
set +e
if [ -n "$LOCAL" ]; then
  "$PREFIX/update.sh" --no-restart --local "$LOCAL" --force
else
  "$PREFIX/update.sh" --no-restart --channel "$CHANNEL" --force
fi
rc=$?
set -e
[ $rc -eq 0 ] || die "Download failed (update.sh exited $rc)."

chown -R "$USER_NAME:$USER_NAME" "$PREFIX"

say "Installing the systemd service"
cat > /etc/systemd/system/lightcone-web.service <<EOF
[Unit]
Description=Lightcone Web (media hub for iPhone, iPad and browsers)
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=$USER_NAME
Group=$USER_NAME
WorkingDirectory=$DATA
ExecStart=$PREFIX/current/lightcone-web
Environment=LIGHTCONE_DATA=$DATA
Environment=LIGHTCONE_PORT=$PORT
Environment=LIGHTCONE_INSTALL=systemd
Environment=LIGHTCONE_INSTALL_DIR=$PREFIX
Environment=DOTNET_CLI_TELEMETRY_OPTOUT=1
# Self-updates swap the current link and exit; systemd starts the new version.
Restart=always
RestartSec=2
NoNewPrivileges=true
ProtectSystem=full
ProtectHome=true
PrivateTmp=true
ReadWritePaths=$DATA $PREFIX

[Install]
WantedBy=multi-user.target
EOF

cat > /usr/local/bin/lightcone-web <<EOF
#!/usr/bin/env bash
# Lightcone Web control: pair | update [--channel test|stable] | status | logs | restart | uninstall
case "\${1:-}" in
  pair) sudo -u $USER_NAME env LIGHTCONE_DATA=$DATA LIGHTCONE_PORT=$PORT $PREFIX/current/lightcone-web pair ;;
  update) shift; sudo $PREFIX/update.sh "\$@" ;;
  status) systemctl status lightcone-web --no-pager; echo; echo "Version: \$(readlink $PREFIX/current | xargs basename)" ;;
  logs) journalctl -u lightcone-web -n 200 -f ;;
  restart) sudo systemctl restart lightcone-web ;;
  version) readlink $PREFIX/current | xargs basename ;;
  uninstall)
    read -r -p "Remove Lightcone Web (keeps $DATA)? [y/N] " a
    [ "\$a" = y ] || exit 0
    sudo systemctl disable --now lightcone-web
    sudo rm -rf /etc/systemd/system/lightcone-web.service $PREFIX /usr/local/bin/lightcone-web
    sudo systemctl daemon-reload
    echo "Removed. Your data is still in $DATA (delete it to forget paired devices and sign-ins)." ;;
  *) echo "Usage: lightcone-web pair | update [--channel test|stable] | status | logs | restart | version | uninstall" ;;
esac
EOF
chmod 755 /usr/local/bin/lightcone-web

systemctl daemon-reload
systemctl enable lightcone-web >/dev/null 2>&1
systemctl restart lightcone-web

# Wait for it to come up, then show a pairing code.
for _ in $(seq 1 30); do
  curl -fs "http://127.0.0.1:$PORT/api/hello" >/dev/null 2>&1 && break
  sleep 1
done

IP="$(hostname -I 2>/dev/null | awk '{print $1}')"
echo
say "Lightcone Web is running: http://${IP:-<server-ip>}:$PORT"
/usr/local/bin/lightcone-web pair || echo "Run  lightcone-web pair  to get a pairing code."
echo
echo "  1. Open that address in Safari on your iPhone or iPad and enter the code."
echo "  2. Share > Add to Home Screen, then open Lightcone from the Home Screen."
echo "  3. Sign in to Plex or Jellyfin in Settings > Servers (the sign-in is kept on this server)."
echo

if command -v tailscale >/dev/null 2>&1 && tailscale status >/dev/null 2>&1; then
  TS="$(tailscale status --json 2>/dev/null | python3 -c 'import json,sys; print(json.load(sys.stdin)["Self"]["DNSName"].rstrip("."))' 2>/dev/null || true)"
  echo "Tailscale is running here. To use Lightcone away from home (with HTTPS, which also"
  echo "lets the app open offline), run:"
  echo "    sudo tailscale serve --bg $PORT"
  [ -n "$TS" ] && echo "and open https://$TS on devices signed in to your tailnet."
else
  echo "Away from home: Lightcone only listens on your network. A private VPN such as Tailscale"
  echo "(free for personal use) is the easiest safe way to reach it from anywhere:"
  echo "    https://tailscale.com/download, then  sudo tailscale serve --bg $PORT"
  echo "Don't forward port $PORT on your router."
fi
echo
echo "Updates: Settings > Updates in the app, or  lightcone-web update  here."
