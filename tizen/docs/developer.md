# Lightcone TV for Samsung: developer notes

## How it works

```
 Samsung TV                                       Lightcone Server (port 8650)
 ┌──────────────────────────────┐   top-level     ┌─────────────────────────────┐
 │ .wgt shell (tizen/app)        │  navigation    │ web app in TV mode           │
 │  splash · setup · leave ·     │ ─────────────▶ │  ?tv=tizen  (saved as lc.tv) │
 │  update notice · key register │ ◀───────────── │  D-pad focus, remote keys,   │
 └──────────────────────────────┘  history.back   │  10-foot layout, keyboard    │
                                     at home      └─────────────────────────────┘
```

- **The shell** (`tizen/app`, plain ES5 for 2017+ TVs) stores the server address, checks that it
  answers, registers the remote's media and colour keys through `tizen.tvinputdevice` (registration
  is app-wide, so it carries over), and then does `location.href = <server>/?tv=tizen&shell=<ver>`.
  This is a top-level navigation, not an iframe, so the server's `SameSite=Lax` pairing cookie stays
  first-party and the service worker works.
- **The web app** is the server's own Svelte app. With `?tv=tizen` it switches to TV mode (the shared
  TV layer in `server/app/src/lib/tv/`, also used by the Google TV app). The Tizen adapter
  `lib/tv/tizen.ts` provides `window.LightconeShell`: it maps Tizen keyCodes (10009 Back, 10252
  play/pause, 417/412 FF/RW, 403–406 colour keys) to standard key values, reports what the TV can
  decode, and `exit()` steps back in history to the shell.
- **Back on the home screen** returns to the shell, which shows *Leave Lightcone?* with Exit, Keep
  watching and Change server.
- **Updates:** the web app updates with the server. The shell checks
  `api.github.com/repos/TheRoben-Dev/Lightcone/releases` every 12 h for `tizen-v*` tags (test builds
  also see `-test.N` pre-releases) and shows a notice. Tizen doesn't let a sideloaded app install
  packages, so the reinstall is manual.

## Building

```bash
tizen/build.sh                          # dist/lightcone-tizen-<ver>.wgt, unsigned
LC_SERVER=lumen.tail1234.ts.net tizen/build.sh   # with a default server baked in
tizen/build.sh --sign <profile>         # signed with Tizen Studio's CLI
```

The version comes from `tizen/VERSION`. Tizen needs `x.y.z`, so `0.2.0-test.3` becomes widget
version `0.2.3` and `0.2.0` becomes `0.2.999`. Every build is therefore higher than the one
before it.

**Try it in a browser:** serve `tizen/app` (`npx serve tizen/app`) and open it at 1920×1080.
Arrows, Enter and Escape act as the remote. `window.__lcShell` exposes `normalize` and
`compareVersions` for quick checks.

## Releasing

Bump `tizen/VERSION`, add `tizen/notes/<version>.md`, and push the Tizen branch.
`.github/workflows/tizen.yml` publishes `tizen-v<version>` with `--latest=false`. That keeps
GitHub's "latest release", which the desktop updater reads, on the desktop app. The workflow also
refreshes the rolling `tizen-install` release that holds `lightcone-tizen.wgt`. No other updater
reads these releases: the desktop app wants its own assets plus `SHA256SUMS`, and Lightcone Server
only reads `server-v*` tags.

## Installing without Apps2Samsung (Tizen Studio CLI)

1. Install **Tizen Studio** (the CLI-only installer is enough). In the Package Manager, add
   *Extension SDK → Samsung Certificate Extension* and *TV Extensions*.
2. Put the TV in Developer Mode with your PC's IP (see README step 1), then:

   ```bash
   sdb connect 192.168.1.40
   sdb devices                 # note the device name, e.g. UE55AU7105KXXC
   ```
3. Create a **Samsung** certificate (Certificate Manager GUI, or `tizen certificate` for the author
   part). TVs from ~2022 need the Samsung distributor certificate tied to the TV's DUID, which
   requires a Samsung account sign-in. Save it as a security profile, e.g. `lightcone`.
4. Build, sign and install:

   ```bash
   tizen/build.sh --sign lightcone
   tizen install -n tizen/dist/lightcone-tizen.wgt -t UE55AU7105KXXC
   tizen run -p LghtCnTV01.Lightcone -t UE55AU7105KXXC
   ```

**Debugging on the TV:** `sdb shell 0 debug LghtCnTV01.Lightcone` prints a port. Forward it with
`sdb forward tcp:<port> tcp:<port>` and open `chrome://inspect` on the PC. After the hand-over you
are inspecting the server's page.

## Supported TVs

The shell runs on any Tizen 3+ TV (it's ES5), but the web app needs Chromium 88+ (Svelte's
`:where()` scoped selectors, `aspect-ratio`, flex `gap`), so the target is **Tizen 7 / 2023 models
(Chromium 94)** and up. `vite.config.ts` builds for `chrome94` and adds `rgba(var(--x-rgb), a)`
fallbacks before every `color-mix()` (Chromium < 111 drops those declarations).

## Codecs

`lib/tv/tizen.ts` reports what the TV can decode through `LightconeShell.caps()`:

- **Native HLS** (`hls: true`). Samsung's media pipeline plays the server's fMP4 HLS remux
  directly, which is lighter than hls.js on TV CPUs. Jellyfin's Tizen client does the same.
- **HEVC/AV1/HDR, AC3/E-AC3** come from `canPlayType`/`MediaSource.isTypeSupported`, which Tizen
  answers accurately.
- **MKV direct play** (`mkv: true`). Tizen's player opens MKV itself, so many files play with no
  server work at all.

Everything else goes through the server's remux (video copied) or, as a last resort, a 1080p H.264
transcode.
