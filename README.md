# Lightcone

A controller-first media hub for Steam Deck (SteamOS, Bazzite), TVs and desktops. Movies, shows and
music from your own folders and from Jellyfin or Plex, played through libmpv. Named after the cone
of light a cinema projector throws across the room.

![Controller mode](docs/images/controller-mode.jpg)

Two UI modes, with the same features in each:

- **Controller mode** is a 10-foot layout. A plays, B goes back, the bumpers switch sections and the triggers seek. There is no cursor, but touch and mouse still work. Search uses Steam's on-screen keyboard in Game Mode.
- **Desktop mode** is a traditional window. It has a sidebar, a grid/list toggle, a sortable table, a mini player and keyboard shortcuts.

The mode is picked automatically (Controller in Game Mode / Big Picture, Desktop elsewhere). You can switch it any time from Settings → Layout or the sidebar.

![Desktop mode](docs/images/desktop-mode.jpg)

## Status

**0.12 (test builds).** Plex and Jellyfin sources, collections and watchlist, seasons, up next, chapters, seek previews, downloads, phone remote, ambient mode, Swedish, and the 0.12 Cinema night round (pre-show, lights down for Hue/Home Assistant/other smart lights, ticket stubs, reviews, usher's pick, festival nights). Full history in [CHANGELOG.md](CHANGELOG.md).

## Repository layout and releases

| Folder | What | Workflow | Release tags |
|---|---|---|---|
| `src/`, `tests/`, `tools/` | The native app (Godot 4 C#): Linux/Steam Deck, Windows, macOS | `ci.yml` | `v<version>` (stable, marked latest), `v<version>-test.<run>` (pre-release) |
| `server/` | Lightcone Server: headless Jellyfin + companion and its web app (incl. TV mode) | `server.yml` | `server-v*`, rolling `server-install` |
| `tizen/` | Lightcone TV for Samsung (sideload .wgt) | `tizen.yml` | `tizen-v*`, rolling `tizen-install` |
| `androidtv/` | Lightcone for Android TV / Google TV (sideload APK) | `androidtv.yml` | `androidtv-v*`, rolling `androidtv-install` |
| `web/` | Lightcone Web, the earlier self-hosted PWA that Lightcone Server replaced (kept for reference) | `web.yml` | `web-v*` |

- Only the native app publishes `v*` releases. Everything else is created with `--latest=false`, and the in-app updater ignores other tags, so server and TV releases never reach the desktop updater.
- Native test build: run **CI** manually with `test_build` ticked. Stable release: run **CI** manually on `main` with `release` ticked (pushes to `main` only build and test).
- Server, TV and web apps: bump the folder's `VERSION` and push to `main`; a version with no release yet is published.

## Install

Download the latest release from [Releases](https://github.com/TheRoben-Dev/Lightcone/releases).

**Linux / Steam Deck (Desktop Mode):**

```sh
tar xzf Lightcone-linux-x86_64.tar.gz && ./Lightcone/install.sh
```

This installs to `~/Applications/Lightcone`, adds a menu entry and adds a Steam shortcut with art. Use `--restart-steam` if Steam is open.

Playback needs nothing else installed: the build carries its own libmpv. `~/Applications/Lightcone/lightcone probe` shows the engine and the codecs it decodes.

**Windows:** unzip `Lightcone-windows-x86_64.zip` and double-click **Install Lightcone.cmd**. It installs per user with no admin rights, and adds a Start menu entry and an Apps & features entry.

**macOS (Apple silicon and Intel):** unzip `Lightcone-macos-universal.zip` and move `Lightcone.app` to Applications.

- The app is signed ad hoc, not notarized, so on first launch right-click it and choose **Open**. Or run `xattr -dr com.apple.quarantine /Applications/Lightcone.app`.

Updates install from inside the app (Settings → Updates) and keep one previous version to roll back to.

## Playback

Lightcone embeds libmpv through mpv's render API. Video is drawn into a Godot texture on Godot's own OpenGL context, so the UI sits on top.

- **GL context:** EGL on Linux (`opengl3_es`) for zero-copy VA-API on AMD, CGL on macOS (VideoToolbox), WGL on Windows.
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
