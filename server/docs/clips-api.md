# Game clips API

How an app such as Savefile sends game clips to Lightcone Server. In place since 0.1.0-test.10; `private` since 1.0.1.

Clips have their own store (`clips.json`) and their own folder. They never enter Jellyfin, search, the watchlist or any movie and show filter, and everyone who can see a person's page sees their public ones. A private clip is there only for the person who shared it: for everyone else, admins and the owner included, every request answers as if it didn't exist. (Whoever can open the server's disks can still find the file.)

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
- The key belongs to the person who made the code. Clips show up as shared by them, to everyone who can see their page.
- Store the key with `SecretStore`, never in a log or in settings.json.
- A new connection gets a new key. Clips sent with an older key can then only be changed in Lightcone.
- The key can only send clips and manage clips that it sent. It cannot browse the library, stream, or change settings.

Send it on every other call: `Authorization: Bearer lcc_...`

A 401 means that the key was revoked: stop the queue and ask the person to connect again.

### Check

`GET /api/clips/connection`

    { "enabled": true, "account": { "id": "...", "name": "Roben" }, "maxBytes": 8589934592,
      "freeBytes": 412000000000, "privateClips": true, "extensions": [".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".flv", ".ts", ".m2ts", ".mts"] }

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
      "tags": [],
      "private": false
    }

Required: `clientId`, `fileName`, `size`. Everything else is optional. Without a title, Lightcone uses the game name and the capture time. `steamAppId` is stored for later use; nothing shows it yet.

`title` is for a name a person gave the clip; leave it out when there is only a file name. Lightcone then shows the game and the recording date. It does the same when the title is clearly a random file name, such as `PdzRiPSzrx3QGkBwkOhD19c` (since 1.0.1; the answer has `"named": false`). So always send `game` and `capturedAt` when you know them.

`private` (since 1.0.1): `true` means that only the person who sent the clip sees it in Lightcone, and nobody else does, admins and the server's owner included. Without it, or with `false`, everyone on that Lightcone sees the clip. An older server ignores the field and shares the clip with everyone, so check `private` in the answer (see Bytes).

Since 1.1.0 people can make their page in Lightcone private. Their public clips then show only to followers they accepted, and an admin isn't an exception. Nothing changes for the app that sends clips: `private` still means "only me", and "public" means "everyone who can see my page". `by` on a clip also has `username` and `picture` (a path, or null).

Answer: `{ "id": "upload id", "offset": 0, "chunkBytes": 16777216 }`

`clientId` makes this safe to repeat:

- An unfinished upload with the same `clientId` and `size` comes back with its current `offset`. Continue from there.
- A clip that was already received comes back as `{ "clip": { ... } }`. Mark it as sent. Do not upload it again. It keeps the visibility it has; use `PATCH` to change that. Only a deleted clip that comes back this way takes the `private` value you send.

Statuses: 400 = file type or fields, 403 = clips are off or the person may not share, 413 = larger than `maxBytes`, 503 = the clips drive is not connected right now (try again later), 507 = the clips drive is full.

### 2. Bytes

`PATCH /api/clips/uploads/{id}?offset=N` with `Content-Type: application/octet-stream` and the next piece of the file as the raw body. Use pieces of `chunkBytes`, one at a time, in order.

- `{ "offset": 16777216, "clip": null }`: continue from this offset. Always trust the server's number, even when it is not the one you expected.
- `{ "offset": 184320000, "clip": { "id": "...", "url": "/clips/...", "private": false, ... } }`: finished. `private` in the answer is what the server really did.

After a dropped connection, call `GET /api/clips/uploads/{id}` for the offset and go on. Retry after 2, 4, 8 seconds and so on, up to 5 minutes. If it answers 404, start again from step 1.

`DELETE /api/clips/uploads/{id}` cancels an unfinished upload.

### 3. Afterwards

The `clip.url` is a path on the server. Join it to the address for "Open in Lightcone" and "Copy link". The link only opens for people who are signed in to that Lightcone, and for a private clip only for the person who sent it.

- `PATCH /api/clips/{id}` with `title`, `description`, `game`, `tags` or `private` changes a clip that this key sent. Send only the fields that change.
- `DELETE /api/clips/{id}` removes a clip that this key sent. It can be restored in Lightcone for 7 days, and sending the same `clientId` again restores it too.

Deleting a clip in Savefile must not delete it in Lightcone unless the person asks for that.

## File format

Send the original file. MP4 with H.264 video and AAC audio plays at once on every device. HEVC and AV1 are accepted, and Lightcone makes an extra H.264 copy for devices that need one. The server does that on its processor, so long HEVC and AV1 clips take a while before they play everywhere. Clips with separate game and mic tracks can be sent as they are. Lightcone mixes the tracks for playback, because browsers play only the first one. Games are matched without regard to upper and lower case, so "warframe" and "Warframe" are the same game.

## For the website only

An app's key can't use these; they need a signed-in person.

- `POST /api/clips/batch` with `{ "ids": [...], "action": "delete" | "restore" | "private" | "public" | "game", "game": "..." }` changes several of the person's own clips. Answer: `{ "done": [ids], "skipped": 0, "problem": null }`.
- `POST /api/clips/{id}/like` with `{ "on": true }`.
- `GET` and `POST /api/clips/{id}/comments` (`{ "text": "..." }`, 1,000 characters at most), `DELETE /api/clips/{id}/comments/{commentId}` for whoever wrote it, the clip's owner, and admins on clips they can see.
