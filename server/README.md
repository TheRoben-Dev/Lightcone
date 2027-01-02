# Lightcone Server

Your own Lightcone at home: a headless [Jellyfin](https://jellyfin.org) plus the Lightcone
companion, installed together on one Ubuntu or Debian machine. Everyone in the household gets an
account; media goes in from any browser. Its web app, the Lightcone site, is the way to watch on
anything with touch or a mouse and keyboard (any browser, installable on iPhone and iPad), and it's
where new features go. The native Lightcone app is in maintenance mode, and recommended only for TV
PCs, handheld PCs and other devices used with a controller.

## Install

On Ubuntu Server 22.04+ or Debian 12 (x86-64 or ARM64):

```sh
curl -fsSL https://github.com/TheRoben-Dev/Lightcone/releases/download/server-install/install.sh | sudo bash
# test builds:
curl -fsSL https://github.com/TheRoben-Dev/Lightcone/releases/download/server-install/install.sh | sudo bash -s -- --channel test
```

It installs Docker if needed, creates the `lightcone` user and `lightcone-media` group, makes
`/srv/lightcone/media/{Movies,Shows}` and `/srv/lightcone/inbox`, tests the GPU for hardware
transcoding, installs the `lightcone-host` helper, starts the stack and prints the address and a
setup code. Open the address in a browser, enter the code and make the owner account.

Re-running the installer is safe (it keeps accounts, settings and media). Options: `--port`,
`--hwaccel qsv|vaapi|nvenc|none`, `--channel stable|test`.

## Using it

- **Lightcone app:** Sources › Lightcone Server › sign in, or use a pairing code (web app ›
  Settings › Devices). A code signs the device in as the person who made it.
- **Browser:** open the address and sign in, or make an account: anyone who can open the site can. One
  account is signed in at a time; to change, sign out and in again. Admins see everyone and reset passwords under Settings › People.
- **Where uploads go:** Settings › Storage › Uploads. Pick a disk or NAS share and everyone's uploads land in an
  Uploads folder there (made if needed), sorted into Movies and Shows.
- **Add media:** the Add media button (pick Movie / TV show and without an upload location, which library folder it goes to;
  the upload is written straight onto that drive and resumes after a dropped connection), the Inbox
  network share (Settings › Storage), or a watched folder. Files are sorted into
  `Movies/Name (Year)/` and `Shows/Name/Season NN/`; unsure matches wait for a confirm.
- **Free up space:** Settings › Free up space makes movies and shows smaller instead of deleting them: H.265 at the
  same resolution, 1080p or 720p, on the graphics chip when it can. Each copy is checked before it replaces the
  original, which is then gone. Needs room for one copy next to the original, and write access to the folder.
- **Library check-up:** Settings › Library check-up finds files that won't play or stop halfway, silent or missing sound, titles that
  only have a dub (needs the movie database key), and titles without subtitles in your languages. It opens new and changed files for a
  few seconds each while nobody is watching, and only reports. *Check the files* in a title's Edit window plays all of it.
- **Intros and credits:** the server finds them by itself, without a plugin: it compares the sound of the episodes in a season, and
  uses chapter names where a file has them. It needs two episodes, listens while nobody is watching, and is under Settings › Intros and credits.
  Everyone picks in Settings › Playback whether intros are skipped automatically or with a button.
- **Existing media and NAS:** Settings › Storage connects SMB/NFS shares (mounted on the host under
  `/mnt/lightcone/<name>`); Settings › Libraries adds any folder as it is. Nothing is renamed.
- **Accounts:** Settings › People. Kids accounts see titles up to an age rating and can't add media.
- **Search any movie, show or anime:** make a free account on [themoviedb.org](https://www.themoviedb.org), copy
  the API key from [its API settings](https://www.themoviedb.org/settings/api) and paste it in Settings › Server › Movie database. One key serves
  everyone on the server. The server needs to reach `api.themoviedb.org` and `image.tmdb.org`; browsers
  only talk to the server. This product uses the TMDB API but is not endorsed or certified by TMDB.
- **Online subtitles:** Jellyfin has no subtitle source of its own. Connect a free
  [OpenSubtitles](https://www.opensubtitles.com) account in Settings › Server › Online subtitles; Lightcone installs Jellyfin's
  official OpenSubtitles plugin and restarts Jellyfin once. OpenSubtitles limits how many subtitles an account downloads per day.
- **Requests and notifications:** titles that aren't in the library get a Request button. Everyone
  sees the open requests in the Ballot Box (the menu on your name) and on the Search page, and can vote for them. The owner and
  admins also see who asked, and answer them there. Notifications are turned on per device there or in Settings ›
  Account; they need the https address (see [below](#an-https-address-with-tailscale)), and on iPhone and iPad
  the Home Screen app, added from that address. They go through the browser maker's push service, encrypted end to end.
- **Problem reports:** the flag in the player sends what's wrong, with the title and the time in it, to the owner and
  admins. They find it in Notifications, open the film at that spot, and mark it as fixed, which tells whoever reported it.
- **On the TV:** the screen button on a movie, episode or in the player lists Chromecasts and Google TVs on the
  server's home network. The server starts them, so it works from any browser, iPhone included. AirPlay is in
  the player on Safari (iPhone, iPad, Mac). The TV fetches the film from the server's address at home; set
  `LIGHTCONE_CAST_URL` (such as `http://192.168.1.10:8650`) in the `.env` next to the compose file if it picks the wrong one.
- **Dashboards (Nightgrid, Homepage, scripts):** Settings › Server › Monitoring › New monitor key gives a
  read-only key for `GET /api/stats` (who is watching, library counts, health). See [docs/stats-api.md](docs/stats-api.md).
- **Game clips**: a feed of clips shared with everyone on the server, with likes and comments, apart from movies and shows. A clip
  can be private to whoever added it, and then admins don't see it either. Off until an admin turns it
  on and picks a folder in Settings › Game clips. Savefile sends clips straight there. See [docs/clips-api.md](docs/clips-api.md).

## An https address with Tailscale

Notifications, and Lightcone away from home, need an https address. Run this on the server:

```sh
sudo tailscale serve --bg 8650
```

If Tailscale runs in Docker, run it inside its container (here called `tailscale`):

```sh
# the container uses network_mode: host
sudo docker exec tailscale tailscale serve --bg 8650
# any other network: localhost is the container, so use the server's own address (Tailscale 1.92+)
sudo docker exec tailscale tailscale serve --bg http://192.168.1.10:8650
```

If Tailscale refuses the second command, set `network_mode: host` on the container and use the first.
Keep the container's state folder on a volume. If it sets `TS_SERVE_CONFIG`, that file replaces these
settings on every start. If the command prints a link to turn on HTTPS or Serve, open it first.
`tailscale serve status` shows the address. Open Lightcone there and sign in again: to a browser it is
a new site.

## Managing

```
lightcone-server status | setup-code | pair | reset-password <user> | logs [helper|jellyfin]
lightcone-server restart | update | backup [file] | restore <file> | uninstall [--purge]
```

Updates also run from Settings › Updates; a version that doesn't start is rolled back. Updates are
found through `versions.json` on the `server-install` release, which each release refreshes; GitHub's API, with its
60 requests an hour per network, is only used when that file can't be read. Once the new version answers, older `lightcone-server` images are removed,
except the version before it and any image a container still uses.

## How it fits together

| Piece | What it does |
| --- | --- |
| `lightcone-jellyfin` | Stock Jellyfin 10.11, no web client, only on the internal Docker network |
| `lightcone-server` | The companion (port 8650): accounts, web app, uploads and sorter, `/jellyfin` proxy for the app |
| `lightcone-host` | Small root service on `/run/lightcone/host.sock`: NAS mounts, Samba Inbox share, updates |

Only port 8650 is published. Don't forward it to the internet; Tailscale (or another VPN) is the
safe way in from outside, and the installer suggests it.

## Development

```sh
cd server/app && npm install && npm run dev        # Vite on :5173, proxies /api to :8650
dotnet run --project server/server                  # companion on :8650 (needs a Jellyfin: LIGHTCONE_JELLYFIN_URL)
dotnet test server/tests
docker build -f server/Dockerfile -t lightcone-server .
sudo server/install.sh --local server/deploy --image lightcone-server --tag dev
```

CI (`.github/workflows/server.yml`) builds and tests every push, installs the stack on a fresh
Ubuntu runner and runs `server/tests/integration.sh`. Bump `server/VERSION` to publish
`server-v<version>` and the `ghcr.io/theroben-dev/lightcone-server` image (the desktop app's
updater only reads `v<version>` tags).
