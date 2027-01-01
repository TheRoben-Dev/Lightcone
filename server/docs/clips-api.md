# Game clips and screenshots API

How an app such as Savefile sends game clips and screenshots to Lightcone Server. In place since 0.1.0-test.10; clips made smaller on arrival since 1.1.0-test.7; `private` since 1.0.1; screenshots since 1.1.0-test.6.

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
      "freeBytes": 412000000000, "privateClips": true, "extensions": [".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".flv", ".ts", ".m2ts", ".mts"],
      "screenshots": true, "pictureExtensions": [".png", ".jpg", ".jpeg", ".webp", ".avif", ".bmp"], "maxPictureBytes": 104857600 }

`screenshots`, `pictureExtensions` and `maxPictureBytes` are there since 1.1.0-test.6. Without `"screenshots": true` the server takes videos only. `extensions` lists the video types.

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
      "description": "Nobody believed me, so here it is.",
      "tags": [],
      "private": false
    }

Required: `clientId`, `fileName`, `size`. Everything else is optional. Without a title, Lightcone uses the game name and the capture time. `steamAppId` is stored for later use; nothing shows it yet.

`title` is for a name a person gave the clip; leave it out when there is only a file name. Lightcone then shows the game and the recording date. It does the same when the title is clearly a random file name, such as `PdzRiPSzrx3QGkBwkOhD19c` (since 1.0.1; the answer has `"named": false`). So always send `game` and `capturedAt` when you know them.

`description` is the caption, for clips and screenshots: plain text, at most 2,000 characters, line breaks allowed. Lightcone shows it with the post, and when there is no title it takes the title's place. Every server takes the field; the feed shows it since 1.1.0-test.6.

`private` (since 1.0.1): `true` means that only the person who sent the clip sees it in Lightcone, and nobody else does, admins and the server's owner included. Without it, or with `false`, everyone on that Lightcone sees the clip. An older server ignores the field and shares the clip with everyone, so check `private` in the answer (see Bytes).

Since 1.1.0 people can make their page in Lightcone private. Their public clips then show only to followers they accepted, and an admin isn't an exception. Nothing changes for the app that sends clips: `private` still means "only me", and "public" means "everyone who can see my page". `by` on a clip also has `username` and `picture` (a path, or null).

Answer: `{ "id": "upload id", "offset": 0, "chunkBytes": 16777216 }`

`clientId` makes this safe to repeat:

- An unfinished upload with the same `clientId` and `size` comes back with its current `offset`. Continue from there. `private` and `description` take the values you send now, so both can change while the file is on its way (`description` since 1.1.0-test.6; an empty string removes it, leaving it out keeps it).
- A clip that was already received comes back as `{ "clip": { ... } }`. Mark it as sent. Do not upload it again. It keeps the visibility and caption it has; use `PATCH` to change them. Only a deleted clip that comes back this way takes the `private` and `description` you send.

Statuses: 400 = file type or fields, 403 = clips are off or the person may not share, 413 = larger than `maxBytes`, 503 = the clips drive is not connected right now (try again later), 507 = the clips drive is full.

### 2. Bytes

`PATCH /api/clips/uploads/{id}?offset=N` with `Content-Type: application/octet-stream` and the next piece of the file as the raw body. Use pieces of `chunkBytes`, one at a time, in order.

- `{ "offset": 16777216, "clip": null }`: continue from this offset. Always trust the server's number, even when it is not the one you expected.
- `{ "offset": 184320000, "clip": { "id": "...", "url": "/clips/...", "private": false, ... } }`: finished. `private` in the answer is what the server really did.

After a dropped connection, call `GET /api/clips/uploads/{id}` for the offset and go on. Retry after 2, 4, 8 seconds and so on, up to 5 minutes. If it answers 404, start again from step 1.

`DELETE /api/clips/uploads/{id}` cancels an unfinished upload.

### 3. Afterwards

The `clip.url` is a path on the server. Join it to the address for "Open in Lightcone" and "Copy link". The link only opens for people who are signed in to that Lightcone, and for a private clip only for the person who sent it.

- `PATCH /api/clips/{id}` with `title`, `description`, `game`, `tags` or `private` changes a clip that this key sent. Send only the fields that change. An empty `description` removes the caption. With an empty body, `{}`, nothing changes and the answer is the clip as it is now.
- `DELETE /api/clips/{id}` removes a clip that this key sent. It can be restored in Lightcone for 7 days, and sending the same `clientId` again restores it too.

Deleting a clip in Savefile must not delete it in Lightcone unless the person asks for that.

## Screenshots

Since 1.1.0-test.6. A screenshot is sent exactly like a clip: same key, same `/api/clips/uploads` calls, same fields, same `PATCH` and `DELETE` afterwards. The server knows it from the file name's ending. Differences:

- Check for `"screenshots": true` in `GET /api/clips/connection` first. An older server answers 400.
- PNG, JPEG, WebP, AVIF and BMP, at most `maxPictureBytes` (100 MB). HDR `.jxr` files aren't taken: send a PNG or JPEG. A file that isn't really a picture is refused when it has arrived: the clip's `state` becomes `failed`.
- The answer has `"kind": "screenshot"` (clips have `"kind": "clip"`) and `url` is `/social/shot/...`. Always use the `url` from the answer; never build it from the id.
- Screenshots show in the Social feed and on the person's page, not under Clips. Likes, comments, awards, tagging friends and Private work as for clips.
- Send the original file. Lightcone makes its own smaller copy for the feed, with location and other embedded data removed, and keeps the original for full size and download.

## File format

Send the original file; the app doesn't have to shrink or convert anything.

Since 1.1.0-test.7 Lightcone keeps one version of a clip, MP4 with H.264 video and AAC sound, which every device plays. A clip that is already that, and no larger than it needs to be, stays exactly as it was sent. Any other clip is converted and **the file that was sent is then deleted from the server**: HEVC, AV1 and other formats whatever their size, more than 1080p (the short side; 2560 on the long one), more than 60 frames a second, or clearly more than 10 Mbit/s (6.5 Mbit/s up to 30 frames a second, less for smaller pictures). HDR becomes ordinary color. So an app must never treat Lightcone as the place where the full-quality clip is kept, and must not delete its own file because the clip was sent.

`state` is `processing` until the clip is ready. `size` in an answer is the size of what the server keeps. Starting an upload again with the same `clientId` and the `size` that was sent still finds the clip.

Clips with separate game and mic tracks can be sent as they are. Lightcone mixes the tracks for playback, because browsers play only the first one. Games are matched without regard to upper and lower case, so "warframe" and "Warframe" are the same game.

## For the website only

An app's key can't use these; they need a signed-in person.

- `POST /api/clips/batch` with `{ "ids": [...], "action": "delete" | "restore" | "private" | "public" | "game", "game": "..." }` changes several of the person's own clips. Answer: `{ "done": [ids], "skipped": 0, "problem": null }`.
- `POST /api/clips/{id}/like` with `{ "on": true }`.
- `GET` and `POST /api/clips/{id}/comments` (`{ "text": "..." }`, 1,000 characters at most), `DELETE /api/clips/{id}/comments/{commentId}` for whoever wrote it, the clip's owner, and admins on clips they can see.
