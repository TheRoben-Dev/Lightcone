# Game clips API

How an app such as Savefile sends game clips to Lightcone Server. In place since 0.1.0-test.10.

Clips have their own store (`clips.json`) and their own folder. They never enter Jellyfin, search, the watchlist or any movie and show filter, and everyone with an account sees all of them.

## Connection

- The address is what the person types, for example `http://lumen:8650`. Keep the scheme and port; do not assume HTTPS. Many installs are plain HTTP on the home network or over a VPN such as Tailscale.
- All bodies are JSON in camelCase, except the upload bytes.
- Errors are `{ "error": "text for the person" }` with a 4xx or 5xx status. Show the text as it is.

### Connect

`POST /api/clips/connect` (no key needed)

    { "code": "123456", "app": "Savefile", "deviceName": "Gaming PC" }

Answer:

    { "key": "lcc_...", "server": "Lightcone Server", "account": { "id": "...", "name": "Roben" } }

- The code works once and expires after 15 minutes. 400 = wrong or expired, 429 = too many tries, wait a minute.
- The key belongs to the person who made the code. Clips show up as shared by them, to everyone on that Lightcone.
- Store the key with `SecretStore`, never in a log or in settings.json.
- A new connection gets a new key. Clips sent with an older key can then only be changed in Lightcone.
- The key can only send clips and manage clips that it sent. It cannot browse the library, stream, or change settings.

Send it on every other call: `Authorization: Bearer lcc_...`

A 401 means that the key was revoked: stop the queue and ask the person to connect again.

### Check

`GET /api/clips/connection`

    { "enabled": true, "account": { "id": "...", "name": "Roben" }, "maxBytes": 8589934592,
      "freeBytes": 412000000000, "extensions": [".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".flv", ".ts", ".m2ts", ".mts"] }

Call it when settings open and before a queue starts. `enabled: false` means that clips are turned off on that server.

## Sending a clip

### 1. Start

`POST /api/clips/uploads`

    {
      "clientId": "savefile's own permanent id for this clip",
      "fileName": "clip.mp4",
      "size": 184320000,
      "title": "Triple kill on the bridge",
      "game": { "name": "Destiny 2", "steamAppId": 1085660 },
      "capturedAt": "2026-12-28T21:14:03Z",
      "description": null,
      "tags": []
    }

Required: `clientId`, `fileName`, `size`. Everything else is optional. Without a title, Lightcone uses the game name and the capture time. `steamAppId` is stored for later use; nothing shows it yet.

Answer: `{ "id": "upload id", "offset": 0, "chunkBytes": 16777216 }`

`clientId` makes this safe to repeat:

- An unfinished upload with the same `clientId` and `size` comes back with its current `offset`. Continue from there.
- A clip that was already received comes back as `{ "clip": { ... } }`. Mark it as sent. Do not upload it again.

Statuses: 400 = file type or fields, 403 = clips are off or the person may not share, 413 = larger than `maxBytes`, 503 = the clips drive is not connected right now (try again later), 507 = the clips drive is full.

### 2. Bytes

`PATCH /api/clips/uploads/{id}?offset=N` with `Content-Type: application/octet-stream` and the next piece of the file as the raw body. Use pieces of `chunkBytes`, one at a time, in order.

- `{ "offset": 16777216, "clip": null }`: continue from this offset. Always trust the server's number, even when it is not the one you expected.
- `{ "offset": 184320000, "clip": { "id": "...", "url": "/clips/..." } }`: finished.

After a dropped connection, call `GET /api/clips/uploads/{id}` for the offset and go on. Retry after 2, 4, 8 seconds and so on, up to 5 minutes. If it answers 404, start again from step 1.

`DELETE /api/clips/uploads/{id}` cancels an unfinished upload.

### 3. Afterwards

The `clip.url` is a path on the server. Join it to the address for "Open in Lightcone" and "Copy link". The link only opens for people who are signed in to that Lightcone.

- `PATCH /api/clips/{id}` with `title`, `description`, `game` or `tags` changes a clip that this key sent.
- `DELETE /api/clips/{id}` removes a clip that this key sent. It can be restored in Lightcone for 7 days, and sending the same `clientId` again restores it too.

Deleting a clip in Savefile must not delete it in Lightcone unless the person asks for that.

## File format

Send the original file. MP4 with H.264 video and AAC audio plays at once on every device. HEVC and AV1 are accepted, and Lightcone makes an extra H.264 copy for devices that need one. The server does that on its processor, so long HEVC and AV1 clips take a while before they play everywhere. Clips with separate game and mic tracks can be sent as they are. Lightcone mixes the tracks for playback, because browsers play only the first one. Games are matched without regard to upper and lower case, so "warframe" and "Warframe" are the same game.
