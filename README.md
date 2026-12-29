# Lightcone

Your own cinema for movies, shows and music: a site you host at home, and a controller-first app for
TV PCs and handhelds. Named after the cone
of light a cinema projector throws across the room.

## Which one to use

| Your device | Use |
|---|---|
| Phone, tablet, laptop or desktop: anything with touch, or a mouse and keyboard | **The site**: the web app of your own [Lightcone Server](server/README.md), in any browser |
| TV PC, Steam Deck, ROG Ally or another handheld PC: anything used with a controller | **The native app** (this page, below) |
| Samsung TV, Google TV / Android TV | The TV apps: [Tizen](tizen/README.md), [Android TV](androidtv/README.md) |

**The native app is in maintenance mode.** Its existing features stay and keep getting fixes, on every platform and in both of its layouts. It gets no new features: those go to the site.

## The native app

It plays your own folders, Jellyfin, Plex and a Lightcone Server through libmpv.

![Controller mode](docs/images/controller-mode.jpg)

Two UI modes, with the same features in each:

- **Controller mode** is a 10-foot layout. A plays, B goes back, the bumpers switch sections and the triggers seek. There is no cursor, but touch and mouse still work. Search uses Steam's on-screen keyboard in Game Mode.
- **Desktop mode** is a traditional window. It has a sidebar, a grid/list toggle, a sortable table, a mini player and keyboard shortcuts.

The mode is picked automatically (Controller in Game Mode / Big Picture, Desktop elsewhere). You can switch it any time from Settings → Layout or the sidebar.

![Desktop mode](docs/images/desktop-mode.jpg)

## Status

**Native app: maintenance mode (fixes only), 0.14 test builds.** Plex and Jellyfin sources, collections and watchlist, seasons, up next, chapters, seek previews, downloads, phone remote, ambient mode, Swedish, and the 0.12 Cinema night round (pre-show, lights down for Hue/Home Assistant/other smart lights, ticket stubs, reviews, usher's pick, festival nights). Full history in [CHANGELOG.md](CHANGELOG.md).

## Repository layout and releases

| Folder | What | Workflow | Release tags |
|---|---|---|---|
| `src/`, `tests/`, `tools/` | The native app (Godot 4 C#), maintenance only: Linux/Steam Deck, Windows, macOS | `ci.yml` | `v<version>` (stable, marked latest), `v<version>-test.<run>` (pre-release) |
| `server/` | Lightcone Server: headless Jellyfin + companion and its web app, the site (incl. TV mode). New features go here | `server.yml` | `server-v*`, rolling `server-install` |
| `tizen/` | Lightcone TV for Samsung (sideload .wgt) | `tizen.yml` | `tizen-v*`, rolling `tizen-install` |
| `androidtv/` | Lightcone for Android TV / Google TV (sideload APK) | `androidtv.yml` | `androidtv-v*`, rolling `androidtv-install` |
| `web/` | Lightcone Web, the earlier self-hosted PWA that Lightcone Server replaced (kept for reference) | `web.yml` | `web-v*` |

- Only the native app publishes `v*` releases. Everything else is created with `--latest=false`, and the in-app updater ignores other tags, so server and TV releases never reach the desktop updater.
- Native test build: run **CI** manually with `test_build` ticked. Stable release: run **CI** manually on `main` with `release` ticked (pushes to `main` only build and test).
- Server, TV and web apps: bump the folder's `VERSION` and push to `main`; a version with no release yet is published.

## Install the native app

For the site, see [server/README.md](server/README.md#install). For the native app, download the latest release from [Releases](https://github.com/TheRoben-Dev/Lightcone/releases).

**Linux / Steam Deck (Desktop Mode):**

```sh
tar xzf Lightcone-linux-x86_64.tar.gz && ./Lightcone/install.sh
```

This installs to `~/Applications/Lightcone`, adds a menu entry (`dev.theroben.lightcone`, also offered under "Open with" for video and audio files) and adds a Steam shortcut with art. Use `--restart-steam` if Steam is open.

Playback needs nothing else installed: the build carries its own libmpv. `~/Applications/Lightcone/lightcone probe` shows the engine, the codecs it decodes and the hardware decoders it has.

### Linux: opening files from the command line

```sh
lightcone movie.mkv                      # play it straight away (Lightcone.x86_64 takes the same arguments)
lightcone ~/Music/Album/ intro.mp4       # a folder plays its media in natural sort order; several items form a queue
lightcone https://example.com/clip.mp4   # http(s) URLs, and file:// URIs (percent-decoded)
lightcone --enqueue next.flac            # add to what's playing instead of replacing it
lightcone --quit-on-end movie.mkv        # quit when it ends or you leave the player
lightcone --help
```

- Video opens in the player and audio in the music player. When the queue ends or you back out, Lightcone stays on Home.
- If Lightcone is already running, the items go to it (over a socket in `$XDG_RUNTIME_DIR/lightcone/`), its window is raised, and the command exits 0. Without items, `lightcone` just starts the app.
- Opened files are not added to the library, the watch history or Jellyfin/Plex. Only the resume position is kept, on this device.
- A missing or unplayable file shows the usual error. If Lightcone was started only for it, it then exits with status 1.
- Controller or desktop mode is picked as usual, so opening a file in Game Mode still gets controller mode.
- Windows: unchanged (no command-line opening yet).

### Linux: system packages

Lightcone can be packaged with its files in `/opt/lightcone` and the launcher linked at `/usr/bin/lightcone`. [tools/release/arch/PKGBUILD](tools/release/arch/PKGBUILD) is a working example built from the release tarball. The tarball's `share/` folder holds the desktop entry, icons (SVG and 256 px PNG) and AppStream metainfo, laid out like `/usr/share`.

- Install an empty file at `/usr/share/lightcone/packaged`, or set `LIGHTCONE_PACKAGED=1`. Lightcone then hides its updater and rollback, never checks GitHub, never writes in its install folder, and shows "Updates are handled by your system" in Settings → Updates.
- Everything the app writes lives under XDG folders: settings in `~/.config/lightcone`, library data and logs in `~/.local/share/lightcone`, artwork and libmpv caches in `~/.cache/lightcone`. Godot's own log is in `~/.local/share/godot/app_userdata/Lightcone`.
- `lightcone steam-add` writes the path you ran it from (`/usr/bin/lightcone`, or the app binary in `/opt/lightcone`). It replaces older Lightcone shortcuts to the same install, so running it twice doesn't add a second one, and it exits 0 with a note when Steam has no user config yet.
- Stable releases are tagged `v<version>` with `SHA256SUMS` next to the tarball. Server and TV releases use their own prefixes (`server-v*`, `tizen-v*`, `androidtv-v*`, `web-v*`), so filter on `v[0-9]*`.

### Linux: media keys and desktop controls (MPRIS)

On Linux, Lightcone registers on the D-Bus session bus as `org.mpris.MediaPlayer2.lightcone`, so the KDE Plasma media applet, the lock screen, media keys, KDE Connect, `playerctl` and anything else that speaks MPRIS can see and control it. This works in desktop mode, in controller mode and inside a gamescope session (Steam Deck Game Mode, Bazzite).

- Shown: title, show or artist, season or album, length, and the poster (a `file://` path into `~/.cache/lightcone/art`). Server items are identified by their `lightcone://play/<id>` URI, never by a server URL with its token.
- Controls: play, pause, play/pause, stop, next, previous (the previous episode, track or queue item), seek, set position, volume, speed (Rate, 0.25 to 4) and shuffle for a show. There's no repeat in Lightcone's queue, so LoopStatus isn't offered. `OpenUri` takes the same items as the command line. Raise brings the window to the front; Quit quits.
- Property changes are signalled as they happen, and `Seeked` is emitted after any jump (a seek, a chapter, a skipped intro, a resume point), so progress bars stay right without polling.
- No session bus (some minimal sessions): one line in `app.log`, and the app carries on. `LIGHTCONE_NO_MPRIS=1` turns it off.
- Lightcone runs once per user, so the name has no `.instance<pid>` suffix. That suffix only appears if a copy that's restarting still holds the plain name.

### Linux: library search from the desktop

```sh
lightcone search --json "blade runner"   # up to 20 results as JSON
lightcone search amelie                  # the same, one per line
lightcone play 'plex-1a2b:4321'          # play a result in the running Lightcone (or start it)
xdg-open 'lightcone://play/plex-1a2b%3A4321'
```

- Results: `[{ "id", "kind": "movie|episode|show|album|track|clip", "title", "subtitle", "year", "source": "local|jellyfin|plex", "art": <file path or null>, "uri": "lightcone://play/<id>" }]`.
- Search matches titles, show names and artists, ignoring case and accents ("amelie" finds "Amélie"), best matches first.
- It reads only what this device has saved: a small index the app rewrites a few seconds after the library changes (`~/.cache/lightcone/search-index.tsv`), or, before Lightcone has ever run, the Plex and Jellyfin caches and folder indexes. It never starts the app, never touches the single-instance socket and never uses the network. With 30,000 items it answers in about 0.3 s. `art` is a picture already in the art cache, or null.
- Music results are left out when the Music tab is off. The sample library is never included.
- A show or album plays its next episode or track, with resume and server sync as if you'd picked it in the app. The desktop entry handles `lightcone://` links.

### Linux: folders and system defaults

A system image or package can give every new user folders in their library. Put this in `/usr/share/lightcone/defaults.json`:

```json
{ "localFolders": [{ "path": "~/Videos/Savefile Clips", "name": "Clips", "kind": "videos" }] }
```

- It's read once, when a user's `settings.json` is first created, and never again. After that the user's settings win (Sources → the folder → Remove from Lightcone).
- `~` is the user's home. A folder that doesn't exist yet is kept and listed empty until it appears, and then it fills in by itself.
- `kind`: `videos` lists clips (their own Home row named after the folder, never mixed into Movies; a subfolder such as a game's name shows under the title), `movies` lists one movie per file, with the year taken from the file name. Other kinds are listed as `videos` for now.
- Folders are scanned on this device only (no TMDB lookups yet). They're watched for new files while Lightcone runs.

### Linux: hardware decoding and `LIGHTCONE_LIBMPV`

The hardware decoders tried depend on the GPU that draws Lightcone:

| GPU | Order tried | How frames reach the screen |
|---|---|---|
| AMD, Intel (incl. Steam Deck, ROG Ally) | VA-API, then auto-copy | `vaapi` on EGL: zero-copy (dma-buf). `vaapi-copy` on GLX: through system memory. |
| NVIDIA (proprietary or open kernel driver) | NVDEC, then Vulkan video (only if the libmpv has it), then VA-API, then auto-copy | `nvdec`: CUDA-GL interop, a GPU-to-GPU copy into the GL texture with no CPU copy. `vulkan-copy`, `nvdec-copy` and `vaapi-copy`: through system memory. |
| NVIDIA on Mesa (nouveau, NVK), others | as AMD/Intel | |

Anything that fails falls back to software decoding without an error. The decoder in use is logged once per playback (`decoder:` in `app.log`) and shown in the player's info overlay (Y / the info button). Settings → Playback → Hardware decoding still offers Automatic, copy-back and software only.

`LIGHTCONE_LIBMPV=<path>` makes Lightcone use another libmpv, such as your distro's: `LIGHTCONE_LIBMPV=/usr/lib/libmpv.so.2 lightcone`. Lightcone checks that the library has the render API and a client API of 2.0 or newer. If it can't load the file or the check fails, it logs why and uses the bundled libmpv instead. `lightcone probe` and the log show which library was loaded. Hardware decoder names the chosen library doesn't support are skipped.

**Windows:** unzip `Lightcone-windows-x86_64.zip` and double-click **Install Lightcone.cmd**. It installs per user with no admin rights, and adds a Start menu entry and an Apps & features entry.

**macOS (Apple silicon and Intel):** unzip `Lightcone-macos-universal.zip` and move `Lightcone.app` to Applications.

- The app is signed ad hoc, not notarized, so on first launch right-click it and choose **Open**. Or run `xattr -dr com.apple.quarantine /Applications/Lightcone.app`.

Updates install from inside the app (Settings → Updates) and keep one previous version to roll back to. System packages are the exception: their package manager updates them (see Linux: system packages above).

## Playback

Lightcone embeds libmpv through mpv's render API. Video is drawn into a Godot texture on Godot's own OpenGL context, so the UI sits on top.

- **GL context:** EGL on Linux (`opengl3_es`) for zero-copy VA-API on AMD/Intel, or desktop OpenGL (GLX) on NVIDIA's driver, where NVDEC uses CUDA-GL interop. CGL on macOS (VideoToolbox), WGL on Windows.
- **Software fallback:** `--video-sw` or `LIGHTCONE_VIDEO_SW=1`.
- **Benchmark:** `Lightcone --bench[=<file>]` plays for 30 s and writes `bench-*.txt` next to the logs. It records the render path, hwdec in use, dropped frames, fps and the subtitle tracks found. See [docs/bench.md](docs/bench.md) for the Steam Deck and Mac checklist.
- **Design:** [docs/video-playback-spike.md](docs/video-playback-spike.md).

Controls in the player:

| | Controller | Keyboard / mouse |
|---|---|---|
| Play / pause | A | Space, click |
| Seek | LT / RT, d-pad ← → | J / L, ← → |
| Audio & subtitles | X or Start | A, button |
| Skip intro / info | Y | button |
| Back (video stops, music keeps playing) | B | Esc |
| Full screen | (always) | F, double-click |

## Build

Requirements: .NET 8 SDK, [Godot 4.7.2 .NET](https://godotengine.org/download), and a libmpv: either the system's (`libmpv2` on Debian/Ubuntu, `mpv-libs` on Fedora, `brew install mpv`), or the one releases ship, built with `tools/libmpv/build.sh <out>` and picked up through `LIGHTCONE_LIBMPV=<out>/libmpv.so.2`.

```sh
dotnet build Lightcone.sln            # core, host, playback, CLI (warnings are errors)
dotnet test Lightcone.sln             # unit tests (+ a real libmpv playback test when libmpv is present)
dotnet run --project src/Lightcone.Cli -- probe
godot --path src/Lightcone.App -- --demo   # the app, with the sample library
tools/smoke/run-ui-smoke.sh "$(command -v godot)" /tmp/shots   # UI smoke test under Xvfb
```

Layout: see [docs/architecture.md](docs/architecture.md).

## License

See [LICENSE](LICENSE).
