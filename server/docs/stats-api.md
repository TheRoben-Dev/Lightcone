# Lightcone Server stats API

Read-only server stats for dashboards and homelab tools (Nightgrid, Homepage, scripts): who is
watching what, how it is delivered, library counts, recent activity and server health.
Since server 0.1.0-test.5.

## Auth

Two ways in:

- **Monitor key (for dashboards).** The owner or an admin makes one in the web app under
  Settings › Server › Monitoring › New monitor key. The key looks like `lcm_` plus 43 URL-safe
  characters and is shown once. Send it as `Authorization: Bearer lcm_…`.
  A monitor key opens only `GET /api/stats*`. Anything else gets `403` (another path, or a method
  other than GET). A wrong or revoked key gets `401 {"error":"bad-token"}`. The server keeps only
  a SHA-256 hash of each key (`monitor-tokens.json` in the data folder) and notes when and from
  which address it was last used.
- **Admin device.** A paired browser or app signed in as an Owner or Admin account (cookie or
  device bearer token) can read the same endpoints. Member and Kids accounts get `403`.

There is no token in a query string, so keys stay out of logs and browser history. Responses carry
`Cache-Control: no-store`. Port 8650 is the only exposed port; Jellyfin stays internal.

### Managing keys (admin only, device auth)

| Call | Body / answer |
| --- | --- |
| `GET /api/admin/monitor-tokens` | `[{id, name, prefix, created, createdBy, lastUsed, lastAddress}]` |
| `POST /api/admin/monitor-tokens` | body `{"name":"Nightgrid"}` → `{token:"lcm_…", key:{…}}` (token shown once) |
| `DELETE /api/admin/monitor-tokens/{id}` | `200`, or `404` if unknown |

## Endpoints

| Endpoint | What | Cost |
| --- | --- | --- |
| `GET /api/stats` | Everything below in one snapshot | Library counts cached 2 min, activity 20 s |
| `GET /api/stats/sessions` | `{generatedAt, streams, sessions, error}` | Live, cheap: poll every 5–10 s |
| `GET /api/stats/activity?limit=20` | `{generatedAt, plays, recentlyAdded, events, error}` (limit 1–100) | Cached 20 s |

The endpoints never fail because Jellyfin is down. A section that can't be read is `null` or
empty, and `warnings` says why. All JSON is camelCase. Times are UTC ISO-8601. Durations and
positions are in seconds. Bit rates are in kbit/s.

### `GET /api/stats`

```jsonc
{
  "generatedAt": "2026-12-06T13:40:00Z",
  "server": {
    "name": "lumen",                       // Jellyfin's server name, else the host name
    "version": "0.1.0-test.5",              // Lightcone Server
    "channel": "test",                      // update channel
    "install": "docker",                    // docker | systemd | dev
    "uptimeSec": 86400,                     // companion uptime
    "update": { "available": false, "latest": "0.1.0-test.5", "checkedAt": "…" },
    "jellyfin": { "state": "ready", "version": "10.11.4", "restartPending": false, "error": null },
    "accounts": 4,
    "devices": 7                            // paired devices
  },
  "streams": {                              // totals over `sessions`
    "active": 2, "playing": 1, "paused": 1,
    "directPlay": 1, "directStream": 0, "transcode": 1, "hwTranscode": 1,
    "bandwidthKbps": 28640,
    "users": 2                              // distinct people watching
  },
  "sessions": [ /* see Session below */ ],
  "users": [
    { "id": "a1b2…", "name": "Robin", "username": "robin", "role": "owner",
      "watching": 1,                        // sessions open now
      "lastPlayed": { "date": "…", "item": { /* Item */ } } }   // or null
  ],
  "libraries": {                            // null until Jellyfin is ready
    "totals": { "movies": 812, "shows": 64, "episodes": 2931, "albums": 0, "tracks": 0,
                "artists": 0, "musicVideos": 0, "collections": 12, "books": 0 },
    "items": [
      { "id": "f137…", "name": "Movies", "type": "movies", "count": 812,
        "childCount": null, "childType": null, "paths": ["/srv/lightcone/media/Movies", "/mnt/lightcone/nas/Movies"] },
      { "id": "9a0c…", "name": "Shows", "type": "tvshows", "count": 64,
        "childCount": 2931, "childType": "episodes", "paths": ["…"] }
    ]
  },
  "recentlyAdded": [ { "date": "…", "item": { /* Item */ } } ],   // up to 12, movies and episodes
  "recentPlays": [                                                 // up to 15, newest first
    { "date": "…", "user": { "id": "…", "name": "Robin", "username": "robin" },
      "item": { /* Item, or null if it's gone */ }, "device": "Lightcone - Steam Deck",
      "text": "robin is playing Arrival on Lightcone - Steam Deck" }
  ],
  "health": {
    "host": { "cpus": 6, "load": [0.42, 0.37, 0.30], "memTotal": 16624377856, "memAvailable": 9123456789 },  // null off Linux
    "transcoding": { "hwAccel": "qsv", "gpu": "Intel UHD Graphics 630" },
    "disks": [ { "path": "/srv", "total": 983349346304, "free": 512334512128, "network": false } ],
    "tasks": [ { "name": "Scan Media Library", "state": "running", "progress": 42.5 } ],  // non-idle only
    "inbox": { "waiting": 0, "review": 1 },
    "helper": { "helper": "2", "channel": "test" }   // host helper status, null when not installed
  },
  "warnings": [
    { "level": "info", "code": "inbox-review", "message": "1 file waits in the Inbox for a decision." }
  ]
}
```

### Session

One row per person watching, merged from Jellyfin's sessions (native Lightcone app, other
Jellyfin clients) and the companion's own streams (browsers, Home Screen app, Samsung and
Google TV apps). Playing sessions come first.

```jsonc
{
  "id": "5f1c…",
  "source": "jellyfin",            // jellyfin | lightcone (companion stream only) | both (merged)
  "state": "playing",              // playing | paused | buffering
  "user":   { "id": "a1b2…", "name": "Robin", "username": "robin" },   // id null for a non-Lightcone Jellyfin user
  "device": { "id": "dev42", "name": "Living room Deck", "client": "Lightcone",
              "kind": "app",       // app | web | other
              "version": "1", "address": "192.168.1.20" },
  "item": {
    "id": "item9",                 // Jellyfin item id
    "type": "episode",             // movie | episode | track | video | musicvideo | …
    "title": "Pilot", "seriesTitle": "Severance", "season": 1, "episode": 1, "year": 2022,
    "artist": null, "album": null,
    "display": "Severance · S01E01 · Pilot"   // or "Arrival (2016)", "Artist – Track"
  },
  "positionSec": 600, "durationSec": 3600, "progress": 16.7,   // progress 0–100, null if unknown
  "playMethod": "transcode",       // directplay | directstream (remux, video untouched) | transcode
  "transcode": {                   // null for direct play (and a remux that converts nothing)
    "videoDirect": false, "audioDirect": true,
    "by": "jellyfin",              // jellyfin | lightcone (companion ffmpeg, always CPU)
    "hardware": "qsv",             // qsv | vaapi | nvenc | … | null = CPU
    "reasons": ["VideoCodecNotSupported"],   // Jellyfin's TranscodeReasons; companion: Video/AudioCodecNotSupported
    "reasonText": null,            // companion streams: a sentence, e.g. "Repackaged for this device, … EAC3 audio converted."
    "videoCodec": "h264", "audioCodec": "aac", "container": "ts",
    "width": 1920, "height": 800, "framerate": 23.976, "progress": 12.5, "bitrateKbps": 8000
  },
  "media": {                       // the source file
    "container": "mkv", "videoCodec": "hevc", "width": 3840, "height": 1600,
    "resolution": "4K",            // 4K | 1080p | 720p | 576p | 480p | SD | null
    "hdr": true, "audioCodec": "eac3", "audioChannels": 6, "bitrateKbps": 20640
  },
  "bitrateKbps": 8000,             // what goes over the network: transcode rate, else the file's
  "started": "…",                  // companion streams only, else null
  "lastActivity": "…"
}
```

### Warnings

`level` is `error`, `warn` or `info`. `code` is stable, so match on it. `message` is for people.

| Code | Level | When |
| --- | --- | --- |
| `jellyfin-down` | error | The library engine isn't ready (starting, failed) |
| `sessions-unavailable` | warn | Jellyfin's sessions couldn't be read |
| `restart-pending` | warn | Jellyfin wants a restart |
| `disk-full` | error | A media/Inbox disk has under 5 % or under 10 GB free |
| `disk-low` | warn | Under 10 % free |
| `task-failed` | warn | A Jellyfin scheduled task failed or aborted in the last 2 days |
| `helper-error` | warn | The host helper didn't answer |
| `cpu-transcode` | warn | Jellyfin converts video on the CPU although hardware transcoding is set |
| `inbox-review` | info | Uploaded files wait for a decision |
| `update-available` | info | A newer Lightcone Server is out on this channel |
| `activity-unavailable` | info | The activity log couldn't be read |

## Example

```sh
curl -s -H "Authorization: Bearer $LIGHTCONE_MONITOR_KEY" http://lumen:8650/api/stats/sessions | jq '.streams'
```
