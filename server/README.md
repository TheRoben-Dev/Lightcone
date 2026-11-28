# Lightcone Web

Lightcone for iPhone, iPad and any browser, served by your own Linux server. Save it to the Home
Screen and it runs full screen like an app. Plex and Jellyfin sign-ins, settings and watch progress
live on the server; a device only keeps a pairing key.

This branch is separate from the desktop app and never merged into it.

## Install (Ubuntu/Debian, systemd)

```sh
curl -fsSL https://raw.githubusercontent.com/TheRoben-Dev/Lightcone/claude/project-thread-sasboo/web/install.sh | sudo bash -s -- --channel test
```

It installs ffmpeg, puts Lightcone Web in `/opt/lightcone-web`, keeps data in `/var/lib/lightcone-web`,
starts the `lightcone-web` service on port 8650 and prints a pairing code. Then:

1. Open `http://<server-ip>:8650` in Safari and enter the code.
2. Share > Add to Home Screen.
3. Settings > Servers: sign in to Plex (PIN on plex.tv/link) or Jellyfin.

Commands: `lightcone-web pair | update | status | logs | restart | version | uninstall`.

## Docker

```sh
docker compose -f web/docker-compose.yml up -d
docker exec lightcone-web /app/lightcone-web pair
```

The image is `ghcr.io/theroben-dev/lightcone-web` (`:latest` stable, `:test` test builds). In
Portainer, paste `docker-compose.yml` into a new stack. Update with "Pull and redeploy" or
`docker compose pull && docker compose up -d`.

## Updates

- install.sh installs update themselves: Settings > Updates > Install, automatically at night (hour
  set in Settings), or `lightcone-web update`. `update.sh` downloads the release, checks its SHA-256,
  switches the `current` link and keeps the last three versions, so
  `lightcone-web update --version <older>` goes back instantly.
- Channel: `stable` or `test` (Settings > Updates, or `--channel test`).
- To ship a build, bump `web/VERSION` on the branch; CI publishes `web-v<version>` (the desktop app's updater only looks at `v<version>` tags).

## Away from home

Lightcone Web only listens on your network. Don't forward the port. A private VPN is the safe way in;
with [Tailscale](https://tailscale.com/download) on the server and your devices:

```sh
sudo tailscale serve --bg 8650
```

then open `https://<server>.<tailnet>.ts.net`. HTTPS also lets the app open offline and keeps the
pairing cookie secure.

## Development

```sh
cd web/server && dotnet run          # API on :8650 (serves web/app/dist when built)
cd web/app && npm install && npm run dev   # Vite on :5173, proxies /api and /stream
```

Environment: `LIGHTCONE_DATA`, `LIGHTCONE_PORT`, `LIGHTCONE_BIND`, `LIGHTCONE_WEBROOT`.
