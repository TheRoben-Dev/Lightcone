#!/usr/bin/env bash
# End-to-end test of a real install, run by CI on a fresh Ubuntu runner (systemd + Docker):
# install.sh with a locally built image → setup → upload a short movie → it is filed and shows
# up in Jellyfin → the host helper answers → the native app's Lightcone Server link signs in
# through the /jellyfin proxy and sees it. Usage: sudo server/tests/integration.sh <image> <tag>
set -euo pipefail
IMAGE="${1:-lightcone-server}"; TAG="${2:-ci}"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
URL="http://127.0.0.1:8650"
JAR="$(mktemp)"; WORK="$(mktemp -d)"
step() { printf '\n\033[1;35m== %s\033[0m\n' "$*"; }
fail() { printf '\033[1;31mFAIL:\033[0m %s\n' "$*" >&2; docker logs --tail 80 lightcone-server >&2 || true; exit 1; }
api() { local m="$1" p="$2"; shift 2; curl -fsS -b "$JAR" -c "$JAR" -X "$m" "$URL$p" -H 'content-type: application/json' "$@"; }

step "install.sh"
bash "$ROOT/server/install.sh" --local "$ROOT/server/deploy" --image "$IMAGE" --tag "$TAG" --hwaccel none
systemctl is-active --quiet lightcone-host || fail "host helper isn't running"
lightcone-server status

step "Setup"
code="$(lightcone-server setup-code | sed -n 's/.*[Ss]etup code: *\([^ ]*\).*/\1/p' | head -1)"
[ -n "$code" ] || fail "no setup code"
# Setup answers 503 until Jellyfin has finished its first start (a minute or so on a fresh box).
ok=""
for _ in $(seq 1 90); do
  st="$(curl -s -o /dev/null -w '%{http_code}' -b "$JAR" -c "$JAR" -X POST "$URL/api/setup" -H 'content-type: application/json' \
    -d "{\"code\":\"$code\",\"username\":\"ci\",\"password\":\"ci-password-1\",\"displayName\":\"CI\",\"deviceName\":\"CI\"}")"
  [ "$st" = 200 ] && { ok=1; break; }
  [ "$st" = 503 ] || fail "setup answered $st"
  sleep 2
done
[ -n "$ok" ] || fail "setup never got past 503"
for _ in $(seq 1 90); do api GET /api/hello | grep -q '"jellyfin":"ready"' && break; sleep 2; done
api GET /api/hello | grep -q '"jellyfin":"ready"' || fail "Jellyfin never became ready"
api GET /api/me >/dev/null

step "Host helper through the companion"
api GET /api/admin/mounts | tee /dev/stderr | grep -q '"mounts"' || fail "mounts.list"
api GET /api/admin/samba | grep -q '"installed"' || fail "samba.status"

step "Upload a movie"
api GET /api/media/destinations | tee /dev/stderr | python3 -c 'import json,sys; d=json.load(sys.stdin); assert any(x["type"]=="movies" for x in d["destinations"]), d; assert d["best"]["movies"], d' \
  || fail "no Movies destination"
docker run --rm --entrypoint ffmpeg -v "$WORK:/out" "$IMAGE:$TAG" -loglevel error -f lavfi -i testsrc=duration=4:size=640x360:rate=24 \
  -f lavfi -i sine=duration=4 -c:v libx264 -preset ultrafast -c:a aac -shortest "/out/Big Buck Bunny 2008 1080p.mkv"
f="$WORK/Big Buck Bunny 2008 1080p.mkv"; size="$(stat -c %s "$f")"
id="$(api POST /api/media/uploads -d "{\"name\":\"$(basename "$f")\",\"size\":$size,\"kind\":\"movie\"}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')"
half=$((size / 2))
head -c "$half" "$f" | api PATCH "/api/media/uploads/$id?offset=0" -H 'content-type: application/offset+octet-stream' --data-binary @- >/dev/null
api GET "/api/media/uploads/$id" | grep -q "\"offset\":$half" || fail "resume offset"
tail -c +$((half + 1)) "$f" | api PATCH "/api/media/uploads/$id?offset=$half" -H 'content-type: application/offset+octet-stream' --data-binary @- | grep -q '"done":true' || fail "upload didn't finish"

step "Sorter files it"
for _ in $(seq 1 45); do
  s="$(api GET /api/media/inbox)"
  echo "$s" | grep -q '"status":"filed"' && break
  if echo "$s" | grep -q '"status":"review"'; then
    eid="$(echo "$s" | python3 -c 'import json,sys; print(json.load(sys.stdin)["entries"][0]["id"])')"
    api POST "/api/media/inbox/$eid/file" -d '{"kind":"movie","title":"Big Buck Bunny","year":2008}' >/dev/null || true
  fi
  sleep 2
done
echo "$s"
find /srv/lightcone/media/Movies -name '*.mkv' -not -path '*/.lightcone-incoming/*' | grep -q . || fail "nothing filed under Movies"
find /srv/lightcone/inbox -name '*.part' | grep -q . && fail "upload bytes went to the Inbox instead of the library drive"
test -f /srv/lightcone/media/Movies/.lightcone-incoming/.ignore || fail "staging folder has no .ignore"

step "Jellyfin sees it (through the /jellyfin proxy, as the app would)"
login="$(curl -fsS -X POST "$URL/api/native/login" -H 'content-type: application/json' -d '{"username":"ci","password":"ci-password-1","deviceName":"CI probe"}')"
tok="$(echo "$login" | python3 -c 'import json,sys; print(json.load(sys.stdin)["jellyfin"]["token"])')"
uid="$(echo "$login" | python3 -c 'import json,sys; print(json.load(sys.stdin)["jellyfin"]["userId"])')"
auth="MediaBrowser Client=\"CI\", Device=\"CI\", DeviceId=\"ci\", Version=\"1\", Token=\"$tok\""
for _ in $(seq 1 60); do
  n="$(curl -fsS "$URL/jellyfin/Users/$uid/Items?Recursive=true&IncludeItemTypes=Movie" -H "X-Emby-Authorization: $auth" | python3 -c 'import json,sys; print(json.load(sys.stdin)["TotalRecordCount"])')"
  [ "$n" -gt 0 ] && break; sleep 3
done
[ "$n" -gt 0 ] || fail "Jellyfin never listed the movie"
code="$(curl -s -o /dev/null -w '%{http_code}' "$URL/jellyfin/Plugins" -H "X-Emby-Authorization: $auth")"
[ "$code" = 403 ] || fail "admin API through the proxy answered $code, not 403"

step "The site lists the movie and offers no download of it"
mid=""
for _ in $(seq 1 40); do
  mid="$(api GET /api/library/movie | python3 -c 'import json,sys; i=json.load(sys.stdin)["items"]; print(i[0]["id"] if i else "")')"
  [ -n "$mid" ] && break; sleep 3
done
[ -n "$mid" ] || fail "the site never listed the movie"
mid2="$mid"   # $mid is reused below
q="$(python3 -c 'import sys,urllib.parse; print(urllib.parse.quote(sys.argv[1], safe=""))' "$mid")"
code="$(curl -s -b "$JAR" -o /dev/null -w '%{http_code}' "$URL/api/download?id=$q")"
[ "$code" = 404 ] || fail "/api/download answered $code, not 404"

step "Google Cast: a pretend Chromecast on the host is found through the helper and plays the movie"
openssl req -x509 -newkey rsa:2048 -nodes -keyout "$WORK/cast.key" -out "$WORK/cast.pem" -days 2 -subj /CN=cast 2>/dev/null
castip="$(ip -4 route get 1.1.1.1 | sed -n 's/.* src \([0-9.]*\).*/\1/p')"
python3 -I "$ROOT/server/tests/fake_chromecast.py" --cert "$WORK/cast.pem" --key "$WORK/cast.key" --log "$WORK/cast.log" --address "$castip" --name "CI TV" >"$WORK/cast.out" 2>&1 &
castpid=$!
sleep 2
api GET /api/gcast/devices | tee /dev/stderr | grep -q '"name":"CI TV"' || { cat "$WORK/cast.out"; fail "the pretend Chromecast wasn't found"; }
api POST /api/gcast/play -d "{\"id\":\"$mid\",\"target\":\"0123456789abcdef\"}" >"$WORK/cast.json" || { cat "$WORK/cast.log" "$WORK/cast.out"; fail "casting didn't start"; }
grep '"fetched"' "$WORK/cast.log" || fail "the screen never got the picture"
api POST /api/gcast/control -d '{"target":"0123456789abcdef","command":"stop"}' >/dev/null || true
kill "$castpid" 2>/dev/null || true

step "Background tasks, the logs and a restart of Jellyfin"
task="$(api GET /api/admin/tasks | python3 -c 'import json,sys; print(next(t["id"] for t in json.load(sys.stdin)["tasks"] if t["key"]=="OptimizeDatabaseTask"))')"
api PUT "/api/admin/tasks/$task/times" -d '{"times":[{"type":"weekly","at":270,"day":1,"limit":60}]}' >/dev/null || fail "a task's times weren't taken"
api GET /api/admin/tasks | python3 -c 'import json,sys; t=next(t for t in json.load(sys.stdin)["tasks"] if t["key"]=="OptimizeDatabaseTask")["times"]; assert len(t)==1 and (t[0]["type"],t[0]["at"],t[0]["day"],t[0]["limit"])==("weekly",270,1,60), t' || fail "a task's times weren't kept"
api POST "/api/admin/tasks/$task/run" >/dev/null || fail "a task didn't start"
api GET /api/admin/logs/jellyfin | grep -q '"from":"file"' || fail "no Jellyfin log"
api GET /api/admin/logs/lightcone | grep -q 'set up by ci' || fail "no Lightcone log"
python3 - <<'PY' || fail "the host helper has no Jellyfin log"
import json, socket
s = socket.socket(socket.AF_UNIX); s.connect("/run/lightcone/host.sock"); s.sendall(b'{"cmd":"jellyfin.logs"}\n')
r = json.loads(s.makefile().readline()); assert r["ok"] and "Jellyfin" in r["log"], r
PY
restarted() { api GET /api/admin/health | python3 -c 'import json,sys; j=json.load(sys.stdin)["jellyfin"]; sys.exit(j["restartError"] is not None and 2 or (j["restarting"] or not j["system"]) and 1 or 0)'; }
for how in asked stuck; do
  # stuck: Jellyfin doesn't react, so the host helper has to do it
  [ "$how" = stuck ] && docker kill -s STOP lightcone-jellyfin >/dev/null
  before="$(docker logs lightcone-jellyfin 2>&1 | grep -c 'Startup complete')"
  api POST /api/admin/jellyfin/restart >/dev/null || fail "the restart ($how) was refused"
  ok=""
  for _ in $(seq 1 100); do sleep 1; restarted && { ok=1; break; }; done
  [ -n "$ok" ] || fail "Jellyfin wasn't back after its restart ($how)"
  [ "$(docker logs lightcone-jellyfin 2>&1 | grep -c 'Startup complete')" -gt "$before" ] || fail "Jellyfin never restarted ($how)"
done

step "Library options, transcoding, limits per person and collections"
api GET /api/admin/libraries/Movies/options >"$WORK/options.json" || fail "no library options"
api PUT /api/admin/libraries/Movies/options -d '{"previews":false,"refreshDays":30,"sources":[{"name":"The Open Movie Database","on":true},{"name":"TheMovieDb","on":false}]}' >/dev/null || fail "library options weren't taken"
api GET /api/admin/libraries/Movies/options | python3 -c 'import json,sys; o=json.load(sys.stdin); assert not o["previews"] and o["refreshDays"]==30 and o["watch"] and [(s["name"],s["on"]) for s in o["sources"]]==[("The Open Movie Database",True),("TheMovieDb",False)], o' || fail "library options weren't kept"
api PUT /api/admin/libraries/Movies/options -d @"$WORK/options.json" >/dev/null || fail "library options didn't go back"
api GET /api/admin/libraries | python3 -c 'import json,sys; assert any(l["name"]=="Movies" and l["paths"] for l in json.load(sys.stdin))' || fail "the library lost its folders"
api GET /api/admin/transcoding >"$WORK/transcoding.json" || fail "no transcoding settings"
api PUT /api/admin/transcoding -d '{"toneMapping":true,"toneMethod":"hable","decode":["h264","hevc10"],"threads":2,"tidy":true}' | python3 -c 'import json,sys; t=json.load(sys.stdin); assert t["toneMapping"] and t["toneMethod"]=="hable" and t["decode"]==["h264","hevc10"] and t["threads"]==2 and t["tidy"], t' || fail "transcoding settings weren't kept"
api PUT /api/admin/transcoding -d @"$WORK/transcoding.json" >/dev/null || fail "transcoding settings didn't go back"
shows="$(api GET /api/admin/libraries | python3 -c 'import json,sys; print(next(l["id"] for l in json.load(sys.stdin) if l["type"]=="tvshows"))')"
lim="$(api POST /api/admin/accounts -d "{\"username\":\"limited\",\"password\":\"first-pass-1\",\"role\":\"member\",\"maxQuality\":\"2000\",\"allLibraries\":false,\"libraries\":[\"$shows\"]}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')" || fail "no account with limits"
as() { curl -s -b "$WORK/limited.jar" -c "$WORK/limited.jar" -H 'Content-Type: application/json' -X "$1" "$URL$2" "${@:3}"; }
as POST /api/login -d '{"username":"limited","password":"first-pass-1","deviceName":"CI"}' >/dev/null
as POST /api/me/password -d '{"current":"first-pass-1","password":"second-pass-1"}' >/dev/null
seen() { as GET /api/library/movie | python3 -c 'import json,sys; print(sum(i["sourceName"]=="Lightcone Server" for i in json.load(sys.stdin)["items"]))' 2>/dev/null; }
as GET /api/home >/dev/null; sleep 8
[ "$(seen)" = 0 ] || fail "someone sees movies from a library they don't have"
api PUT "/api/admin/accounts/$lim" -d '{"allLibraries":true}' >/dev/null || fail "the limit didn't come off"
for _ in $(seq 1 20); do [ "$(seen)" -gt 0 ] && break; sleep 1; done
[ "$(seen)" -gt 0 ] || fail "the library didn't come back"
api DELETE "/api/admin/accounts/$lim" >/dev/null
film="$(api GET /api/library/movie | python3 -c 'import json,sys; print(next(i["id"] for i in json.load(sys.stdin)["items"] if i["sourceName"]=="Lightcone Server"))')"
set="$(api POST /api/admin/collections -d "{\"name\":\"CI picks\",\"about\":\"For CI\",\"order\":\"custom\",\"titles\":[\"$film\"]}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')" || fail "no collection"
api GET "/api/admin/collections/$set" | python3 -c 'import json,sys; c=json.load(sys.stdin); assert c["name"]=="CI picks" and c["order"]=="custom" and len(c["titles"])==1, c' || fail "the collection isn't right"
code="$(curl -s -o /dev/null -w '%{http_code}' -b "$JAR" -X DELETE "$URL/api/admin/collections/${film##*:}")"
[ "$code" = 404 ] || fail "deleting a collection took a film's id ($code)"
api DELETE "/api/admin/collections/$set" >/dev/null || fail "the collection didn't go"
api GET /api/library/movie | grep -q "$film" || fail "a film went along with its collection"

step "Stats API and monitor tokens"
st="$(api GET /api/stats)"
echo "$st" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["libraries"]["totals"]["movies"] >= 1, d["libraries"]; assert "streams" in d and "sessions" in d and "warnings" in d' \
  || fail "stats snapshot incomplete"
mk="$(api POST /api/admin/monitor-tokens -d '{"name":"CI dashboard"}')"
mtok="$(echo "$mk" | python3 -c 'import json,sys; print(json.load(sys.stdin)["token"])')"
mid="$(echo "$mk" | python3 -c 'import json,sys; print(json.load(sys.stdin)["key"]["id"])')"
mcode() { curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $mtok" "$@"; }
[ "$(mcode "$URL/api/stats")" = 200 ] || fail "monitor token can't read /api/stats"
[ "$(mcode "$URL/api/stats/sessions")" = 200 ] || fail "monitor token can't read /api/stats/sessions"
[ "$(mcode "$URL/api/admin/accounts")" = 403 ] || fail "monitor token reached the admin API"
[ "$(mcode "$URL/api/me")" = 403 ] || fail "monitor token reached /api/me"
[ "$(mcode -X POST "$URL/api/stats")" = 403 ] || fail "monitor token could POST"
[ "$(curl -s -o /dev/null -w '%{http_code}' "$URL/api/stats")" = 401 ] || fail "stats open without a key"
api DELETE "/api/admin/monitor-tokens/$mid" >/dev/null
[ "$(mcode "$URL/api/stats")" = 401 ] || fail "revoked monitor token still works"

step "Game clips, sent the way Savefile does it"
api PUT /api/admin/clips -d '{"enabled":true,"folder":"/srv/lightcone/media/Clips"}' | tee /dev/stderr | grep -q '"online":true' || fail "clips folder isn't usable"
ccode="$(api POST /api/clips/code -d '{}' | python3 -c 'import json,sys; print(json.load(sys.stdin)["code"])')"
ckey="$(curl -fsS -X POST "$URL/api/clips/connect" -H 'content-type: application/json' -d "{\"code\":\"$ccode\",\"app\":\"Savefile\",\"deviceName\":\"CI\"}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["key"])')"
clip() { local m="$1" p="$2"; shift 2; curl -fsS -X "$m" "$URL$p" -H "authorization: Bearer $ckey" "$@"; }
cid="$(clip POST /api/clips/uploads -H 'content-type: application/json' -d "{\"clientId\":\"ci-1\",\"fileName\":\"clip.mkv\",\"size\":$size,\"title\":\"CI clip\",\"game\":{\"name\":\"warframe\"}}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')"
head -c "$half" "$f" | clip PATCH "/api/clips/uploads/$cid?offset=0" -H 'content-type: application/octet-stream' --data-binary @- >/dev/null
clip GET "/api/clips/uploads/$cid" | grep -q "\"offset\":$half" || fail "clip resume offset"
tail -c +$((half + 1)) "$f" | clip PATCH "/api/clips/uploads/$cid?offset=$half" -H 'content-type: application/octet-stream' --data-binary @- | grep -q '"url":"/clips/' || fail "clip didn't finish"
for _ in $(seq 1 30); do api GET /api/clips | grep -q '"state":"ready"' && break; sleep 1; done
api GET /api/clips | tee /dev/stderr | python3 -c 'import json,sys; c=json.load(sys.stdin)["clips"]; assert len(c)==1 and c[0]["state"]=="ready" and not c[0]["copy"] and c[0]["original"]=="all" and c[0]["fileName"].endswith(".mp4") and c[0]["thumb"] and c[0]["game"]=="Warframe", c' || fail "clip wasn't prepared"
# An AV1 clip, which the server makes into something every device plays.
docker run --rm --entrypoint ffmpeg -v "$WORK:/out" "$IMAGE:$TAG" -loglevel error -f lavfi -i testsrc2=duration=3:size=2560x1440:rate=30 -f lavfi -i sine=duration=3 -c:v libsvtav1 -preset 12 -pix_fmt yuv420p -c:a aac /out/av1.mp4
avup="$(clip POST /api/clips/uploads -H 'content-type: application/json' -d "{\"clientId\":\"ci-av1\",\"fileName\":\"av1.mp4\",\"size\":$(stat -c %s "$WORK/av1.mp4")}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')"
avid="$(clip PATCH "/api/clips/uploads/$avup?offset=0" -H 'content-type: application/octet-stream' --data-binary @"$WORK/av1.mp4" | python3 -c 'import json,sys; print(json.load(sys.stdin)["clip"]["id"])')"
for _ in $(seq 1 60); do api GET "/api/clips/$avid" | grep -q '"state":"processing"' || break; sleep 1; done
api GET "/api/clips/$avid" | tee /dev/stderr | python3 -c 'import json,sys; c=json.load(sys.stdin); assert (c["state"],c["codec"],c["original"],c["height"])==("ready","h264","all",1080), c' || fail "the AV1 clip didn't become H.264"
api GET "/api/clips/$avid/video" -o "$WORK/av1.back"; docker run --rm --entrypoint ffprobe -v "$WORK:/in:ro" "$IMAGE:$TAG" -v error -show_entries stream=codec_name -of csv=p=0 /in/av1.back | tr '\n' ' ' | grep -q 'h264 aac' || fail "the AV1 clip's file isn't H.264 with AAC"
clip DELETE "/api/clips/$avid" >/dev/null
[ "$(curl -s -o /dev/null -w '%{http_code}' "$URL/api/clips" -H "authorization: Bearer $ckey")" = 403 ] || fail "clip key could browse"
curl -fsS "$URL/jellyfin/Users/$uid/Items?Recursive=true&searchTerm=CI%20clip" -H "X-Emby-Authorization: $auth" | grep -q '"TotalRecordCount":0' || fail "a clip reached Jellyfin"
clipid="$(api GET /api/clips | python3 -c 'import json,sys; print(json.load(sys.stdin)["clips"][0]["id"])')"
clip PATCH "/api/clips/$clipid" -H 'content-type: application/json' -d '{"private":true}' | grep -q '"private":true' || fail "clip key couldn't make its clip private"
api GET /api/clips | grep -q "$clipid" || fail "the owner lost sight of a private clip"

step "A screenshot with a caption, sent the same way"
clip GET /api/clips/connection | grep -q '"screenshots":true' || fail "the server doesn't say it takes screenshots"
python3 - "$WORK/shot.png" <<'PY'
import struct, sys, zlib
w, h = 1600, 900
rows = b"".join(b"\0" + bytes(v for x in range(w) for v in (x * 255 // w, y * 255 // h, 120)) for y in range(h))
part = lambda k, d: struct.pack(">I", len(d)) + k + d + struct.pack(">I", zlib.crc32(k + d))
open(sys.argv[1], "wb").write(b"\x89PNG\r\n\x1a\n" + part(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + part(b"IDAT", zlib.compress(rows)) + part(b"IEND", b""))
PY
shotup="$(clip POST /api/clips/uploads -H 'content-type: application/json' -d "{\"clientId\":\"ci-shot\",\"fileName\":\"shot.png\",\"size\":$(stat -c %s "$WORK/shot.png"),\"description\":\"Two moons, nobody home\"}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')"
shotid="$(clip PATCH "/api/clips/uploads/$shotup?offset=0" -H 'content-type: application/octet-stream' --data-binary @"$WORK/shot.png" | python3 -c 'import json,sys; c=json.load(sys.stdin)["clip"]; assert c["kind"]=="screenshot" and c["url"]=="/social/shot/"+c["id"] and c["description"]=="Two moons, nobody home", c; print(c["id"])')" || fail "the screenshot didn't arrive"
for _ in $(seq 1 30); do api GET "/api/clips/$shotid" | grep -q '"state":"ready"' && break; sleep 1; done
api GET "/api/clips/$shotid" | tee /dev/stderr | python3 -c 'import json,sys; c=json.load(sys.stdin); assert c["state"]=="ready" and c["thumb"] and c["width"]==1600, c' || fail "the screenshot wasn't prepared"
api GET "/api/clips/$shotid/picture?full=true" -o "$WORK/shot.back"; cmp "$WORK/shot.png" "$WORK/shot.back" || fail "the full-size screenshot isn't the original"
api GET "/api/social/feed?kind=screenshots" | grep -q "$shotid" || fail "the screenshot isn't in the feed"
api GET /api/clips | grep -q "$shotid" && fail "a screenshot is on the Clips page"
clip DELETE "/api/clips/$shotid" >/dev/null || fail "the key couldn't delete its screenshot"

step "A friend signs up, follows, and only sees what they may"
F="$WORK/friend.jar"
friend() { local m="$1" p="$2"; shift 2; curl -fsS -b "$F" -c "$F" -X "$m" "$URL$p" -H 'content-type: application/json' "$@"; }
fcode() { curl -s -o /dev/null -w '%{http_code}' -b "$F" -c "$F" "$@"; }
[ "$(fcode -X POST "$URL/api/signup" -H 'content-type: application/json' -d '{"username":"friend","password":"1234","deviceName":"CI"}')" = 400 ] || fail "a four-digit password was accepted"
friend POST /api/signup -d '{"username":"friend","displayName":"Friend","password":"violet-tractor","deviceName":"CI"}' | grep -q '"username":"friend"' || fail "sign-up didn't work"
[ "$(fcode "$URL/api/admin/accounts")" = 403 ] || fail "a new account reached the user list"
friend GET /api/clips | grep -q "$clipid" && fail "a private clip showed up for someone else"
api PATCH "/api/clips/$clipid" -d '{"private":false}' >/dev/null
friend GET /api/clips | grep -q "$clipid" || fail "a public clip is missing for a friend"
api PUT /api/social/me -d '{"private":true}' >/dev/null || fail "couldn't make the page private"
friend GET /api/clips | grep -q "$clipid" && fail "a private page's clip showed up in Clips"
fid="$(api GET /api/admin/accounts | python3 -c 'import json,sys; d=json.load(sys.stdin); d=d if isinstance(d,list) else d["accounts"]; print(next(a["id"] for a in d if a["username"]=="friend"))')"
temp="$(api POST "/api/admin/accounts/$fid/reset" -d '{}' | python3 -c 'import json,sys; print(json.load(sys.stdin)["password"])')"
[ "$(fcode "$URL/api/clips")" = 401 ] || fail "a reset didn't sign the person out"
friend POST /api/login -d "{\"username\":\"friend\",\"password\":\"$temp\",\"deviceName\":\"CI\"}" >/dev/null || fail "the reset password doesn't work"
[ "$(fcode "$URL/api/clips")" = 403 ] || fail "got in without picking a password"
friend POST /api/me/password -d '{"password":"orange-lighthouse"}' >/dev/null || fail "couldn't pick a password"
friend GET /api/clips >/dev/null || fail "still locked out after picking a password"
api PUT /api/social/me -d '{"private":false}' >/dev/null

step "Who may add what, notifications, and a vote on what to remove"
[ "$(fcode -X POST "$URL/api/media/uploads" -H 'content-type: application/json' -d '{"name":"x.mkv","size":10,"kind":"movie"}')" = 403 ] || fail "a new account could add a movie"
friend POST /api/clips/code -d '{}' | grep -q '"code"' || fail "a new account can't share game clips"
api GET /api/notices | grep -q '"kind":"joined"' || fail "the owner wasn't told about the new account"
friend POST "/api/clips/$clipid/comments" -d '{"text":"Nice one"}' >/dev/null
api GET /api/notices | grep -q '"text":"Nice one"' || fail "no notification for a comment"
space="$(api GET /api/admin/space)"; echo "$space"
tid="$(python3 -c 'import json,sys; t=[x for x in json.load(sys.stdin)["titles"] if x["kind"]=="movie"]; assert t and t[0]["size"]>1000 and t[0]["itemId"], t; print(t[0]["id"])' <<<"$space")" || fail "sizes are missing"
pid="$(api POST /api/admin/polls -d "{\"ids\":[\"$tid\"],\"days\":1}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')"
friend GET /api/notices | grep -q '"polls":1' || fail "the poll didn't reach a member"
friend POST "/api/polls/$pid/vote" -d "{\"ids\":[\"$tid\"]}" | grep -q '"voted":1' || fail "voting didn't work"
api DELETE "/api/admin/polls/$pid" >/dev/null

step "Friends on a title's page, a covered spoiler, and a title sent to a friend"
oid="$(api GET /api/me | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')"
friend POST "/api/social/people/$oid/follow" -d '{"on":true}' >/dev/null
about_q="$(friend GET /api/library/movie | python3 -c 'import json,sys,urllib.parse as u; i=json.load(sys.stdin)["items"][0]; print(i["id"]); print(u.urlencode({"id":i["id"],"kind":"movie","title":i["title"],"year":i["year"]}))')"
sent_id="$(head -1 <<<"$about_q")"; about_q="$(tail -1 <<<"$about_q")"
api POST /api/social/reviews -d "{\"itemId\":\"$sent_id\",\"stars\":4,\"text\":\"The gardener did it\",\"share\":true,\"spoiler\":true}" >/dev/null || fail "couldn't share a review"
friend GET "/api/social/about?$about_q" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["stars"]==4 and d["reviews"][0]["cover"], d' || fail "the friend's page doesn't show the covered review"
friend POST /api/social/send -d "{\"to\":[\"$oid\"],\"itemId\":\"$sent_id\",\"note\":\"Watch this\"}" | grep -q '"sent":1' || fail "couldn't send a title"
api GET /api/messages | grep -q '"text":"Watch this"' || fail "the title didn't arrive"
[ "$(fcode -X POST "$URL/api/messages/$oid" -H 'content-type: application/json' -d '{"text":"Hi"}')" = 403 ] || fail "wrote to someone who doesn't follow back"
api POST "/api/social/people/$fid/follow" -d '{"on":true}' >/dev/null
api POST "/api/messages/$fid" -d "{\"text\":\"On it\",\"itemId\":\"$sent_id\"}" | grep -q '"mine":true' || fail "couldn't write back"
friend GET "/api/messages/$oid" | python3 -c 'import json,sys; d=json.load(sys.stdin); m=d["messages"]; assert d["may"] and [x["text"] for x in m]==["Watch this","On it"] and m[0]["mine"] and m[1]["title"]["url"], d' || fail "the chat isn't the same for both"
mid=$(friend GET "/api/messages/$oid" | python3 -c 'import json,sys; print(json.load(sys.stdin)["messages"][1]["id"])')
friend POST "/api/messages/$oid/$mid/mark" -d '{"kind":"tomato","on":true,"seed":7}' | grep -q '"kind":"tomato","mine":true' || fail "couldn't react to a message"
api GET "/api/messages/$fid" | grep -q '"kind":"tomato","mine":false' || fail "the reaction isn't there for the other"
[ "$(fcode -X POST "$URL/api/messages/$oid" -H 'content-type: application/json' -d '{"gif":{"url":"https://example.com/a.gif","w":10,"h":10}}')" = 400 ] || fail "a GIF from anywhere was let through"
[ "$(fcode -X POST "$URL/api/groups" -H 'content-type: application/json' -d "{\"people\":[\"$oid\"]}")" = 400 ] || fail "a group of two was made"
[ "$(fcode "$URL/api/messages/g-000000000000")" = 404 ] || fail "a group that isn't there was opened"
friend GET /api/messages | grep -q '"unread":1' || fail "the answer isn't counted as unread"

step "A shared list, a tag in a clip, an answer, an award and the top shelf"
said_id="$(api GET "/api/clips/$clipid/comments" | python3 -c 'import json,sys; d=json.load(sys.stdin); print((d if isinstance(d,list) else d["comments"])[0]["id"])')"
api POST "/api/clips/$clipid/comments" -d "{\"text\":\"Thanks @friend\",\"to\":\"$said_id\"}" >/dev/null || fail "couldn't answer a comment"
friend GET /api/notices | grep -q '"kind":"reply"' || fail "the answer wasn't announced"
friend POST /api/awards -d "{\"about\":\"clip:$clipid\",\"kind\":\"drop\"}" | grep -q '"left":4' || fail "couldn't give an award"
api GET /api/notices | grep -qF '"gifts":[{"kind":"drop"' || fail "the award isn't in the notifications"
[ "$(fcode -X POST "$URL/api/awards" -H 'content-type: application/json' -d "{\"about\":\"clip:$clipid\",\"kind\":\"drop\"}")" = 409 ] || fail "the same award went through twice"
api PUT "/api/clips/$clipid/with" -d "{\"people\":[\"$fid\"]}" | grep -q '"username":"friend"' || fail "couldn't tag a friend"
friend GET "/api/social/people/friend" | grep -q "$clipid" && fail "a tagged clip showed without a yes"
friend POST "/api/clips/$clipid/with/me" -d '{"state":"shown"}' | grep -q '"tagged":"shown"' || fail "couldn't say yes to a tag"
friend POST /api/social/shelf -d "{\"about\":\"clip:$clipid\",\"on\":true}" | grep -q '"pinned":true' || fail "couldn't pin a clip"
friend GET "/api/social/people/friend" | grep -q "$clipid" || fail "the pinned clip isn't on the page"
list_id="$(api POST /api/social/lists -d "{\"name\":\"CI list\",\"helpers\":[\"$fid\"]}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')"
friend POST "/api/social/lists/$list_id/titles" -d "{\"itemId\":\"$sent_id\",\"on\":true}" | grep -q '"count":1' || fail "a friend couldn't add to a shared list"
friend GET /api/social/lists | grep -q "$list_id" || fail "the shared list is missing"
api DELETE "/api/social/lists/$list_id" >/dev/null || fail "couldn't delete a list"

step "A local folder outside /srv, /mnt and /media, unreadable at first"
LOCAL=/data/lc-local/Movies
install -d -m 700 -o root -g root /data/lc-local "$LOCAL/Sintel (2010)"
# Two languages, both flagged as default: a low tone tagged Portuguese first, a high one tagged English second.
docker run --rm --entrypoint ffmpeg -v "$WORK:/out" "$IMAGE:$TAG" -loglevel error -f lavfi -i testsrc=duration=20:size=640x360:rate=24 \
  -f lavfi -i sine=frequency=300:duration=20 -f lavfi -i sine=frequency=3000:duration=20 -map 0 -map 1 -map 2 -c:v libx264 -preset ultrafast -c:a aac \
  -metadata:s:a:0 language=por -metadata:s:a:1 language=eng -disposition:a:0 default -disposition:a:1 default "/out/two.mp4"
cp "$WORK/two.mp4" "$LOCAL/Sintel (2010)/Sintel (2010).mp4"; chmod 600 "$LOCAL/Sintel (2010)/Sintel (2010).mp4"
r="$(api POST /api/admin/folders -d "{\"path\":\"$LOCAL\"}")"; echo "$r"
echo "$r" | grep -q '"restarting":true' || fail "folder outside the stack wasn't mounted"
echo "$r" | grep -q '"readable":true' || fail "folder wasn't made readable"
grep -q compose.folders.yml /opt/lightcone-server/.env || fail "COMPOSE_FILE doesn't include the folders file"
# The stack recreates both containers (Jellyfin can take a while to stop); wait until the new ones see it.
for _ in $(seq 1 90); do
  docker exec lightcone-jellyfin ls "$LOCAL/Sintel (2010)" 2>/dev/null | grep -q mp4 \
    && api GET "/api/admin/fs?path=$(python3 -c 'import sys,urllib.parse; print(urllib.parse.quote(sys.argv[1]))' "$LOCAL")" >/dev/null 2>&1 && break
  sleep 2
done
docker exec lightcone-jellyfin ls "$LOCAL/Sintel (2010)" | grep -q mp4 || fail "Jellyfin can't read the new folder"
for _ in $(seq 1 60); do api GET /api/hello 2>/dev/null | grep -q '"jellyfin":"ready"' && break; sleep 2; done
api POST "/api/admin/libraries/Movies/paths" -d "{\"path\":\"$LOCAL\"}" | tee /dev/stderr | grep -q '"warning":null' || fail "adding the folder warned"
api GET /api/admin/libraries | grep -q "\"path\":\"$LOCAL\",\"exists\":true,\"readable\":true" || fail "library path not readable"
lightcone-server status >/dev/null

step "The audio track that's picked is the one that's heard"
two=""
for _ in $(seq 1 60); do
  api POST /api/refresh >/dev/null || true   # the site only looks for new titles every so often
  two="$(api GET /api/library/movie | python3 -c 'import json,sys; print(next((i["id"] for i in json.load(sys.stdin)["items"] if "Sintel" in i["title"]), ""))')"
  [ -n "$two" ] && break; sleep 3
done
[ -n "$two" ] || fail "the site never listed the two-language film"
# Loudness above 2 kHz of what a player gets: about -20 dB for the English tone, near silence for the Portuguese one.
heard() {
  local r url
  r="$(api POST /api/play -d "{\"id\":\"$two\",\"start\":0,\"quality\":\"$1\"${2:+,\"audio\":$2}}")"
  url="$(echo "$r" | python3 -c 'import json,sys; print(json.load(sys.stdin)["tvUrl"])')"
  # Fetched by hand: the converted stream's addresses have no file extension, which newer ffmpegs refuse to open.
  python3 -I - "$URL$url" "$WORK/heard.bin" <<'PY'
import sys, urllib.parse, urllib.request
def get(u): return urllib.request.urlopen(u, timeout=60).read()
url = sys.argv[1]
for _ in range(3):
    text = get(url).decode()
    parts = [l for l in text.splitlines() if l and not l.startswith("#")]
    if "#EXT-X-STREAM-INF" not in text: break
    url = urllib.parse.urljoin(url, parts[0])
init = [l.split('URI="')[1].split('"')[0] for l in text.splitlines() if l.startswith("#EXT-X-MAP")]
with open(sys.argv[2], "wb") as out:
    for p in init + parts[:1]: out.write(get(urllib.parse.urljoin(url, p)))
PY
  docker run --rm --entrypoint ffmpeg -v "$WORK:/in" "$IMAGE:$TAG" -hide_banner -nostdin -i /in/heard.bin -vn -af "highpass=f=2000:poles=2,highpass=f=2000:poles=2,volumedetect" -f null - >"$WORK/heard.log" 2>&1 \
    || { cat "$WORK/heard.log" >&2; fail "the stream can't be read"; }
  sed -n 's/.*max_volume: \(-\?[0-9]*\).*/\1/p' "$WORK/heard.log" >"$WORK/heard"
  echo "quality $1, track ${2:-not picked}: $(echo "$r" | python3 -c 'import json,sys; d=json.load(sys.stdin); print(d["mode"], "says", d["audio"])'), $(cat "$WORK/heard") dB above 2 kHz" >&2
  [ -s "$WORK/heard" ] || fail "no sound in the stream"
  [ "$(cat "$WORK/heard")" -gt -35 ] && echo eng || echo por
}
for quality in original 4000; do
  [ "$(heard "$quality")" = eng ] || fail "English is preferred, but Portuguese plays ($quality)"
  [ "$(heard "$quality" 1)" = por ] || fail "picked Portuguese, heard English ($quality)"
  [ "$(heard "$quality" 2)" = eng ] || fail "picked English, heard Portuguese ($quality)"
done

step "Subtitle search: allowed, and OpenSubtitles installs"
[ "$(api GET "/api/subsearch?lang=en&id=$q" -o /dev/null -w '%{http_code}' 2>/dev/null || true)" = 409 ] || fail "subtitle search doesn't say it needs an account"
# A made-up sign-in: the plugin has to install, load and get OpenSubtitles' own refusal.
api POST /api/admin/subtitles -d '{"username":"lightcone-ci-nobody","password":"not-a-password"}'
sub=""
for _ in $(seq 1 90); do sub="$(api GET /api/admin/subtitles || true)"; echo "$sub" | grep -q '"state":"working"' || [ -z "$sub" ] || break; sleep 2; done
echo "$sub"
echo "$sub" | grep -qE "didn.{1,8}t accept|right now \((403|406|429|5[0-9][0-9])\)" || fail "OpenSubtitles never answered the sign-in"
jkey="$(python3 -c 'import json; print(json.load(open("/var/lib/lightcone-server/data/jellyfin.json"))["apiKey"])')"
jf() { docker exec lightcone-jellyfin curl -fsS -H "X-Emby-Token: $jkey" "http://127.0.0.1:8096$1"; }
jf /Plugins/4b9ed42f-5185-48b5-9803-6ff2989014c4/Configuration | python3 -c 'import json,sys; c=json.load(sys.stdin); print(sorted(c)); assert {"Username","Password","CredentialsInvalid"} <= set(c), c' \
  || fail "the OpenSubtitles plugin's settings changed shape"
# The person's own Jellyfin user must be allowed to search (Jellyfin refuses it by default).
jitem="${mid2##*:}"
curl -fsS "$URL/jellyfin/Items/$jitem/RemoteSearch/Subtitles/eng" -H "X-Emby-Authorization: $auth" | grep -q '^\[' || fail "Jellyfin refused the subtitle search"

step "Shrinking a film in a folder that was shared read-only"
install -d -m 755 "$LOCAL/Heavy Testreel (2015)"
docker run --rm --entrypoint ffmpeg -v "$WORK:/out" "$IMAGE:$TAG" -loglevel error -f lavfi -i testsrc2=duration=12:size=1920x1080:rate=24 \
  -f lavfi -i sine=frequency=300:duration=12 -f lavfi -i sine=frequency=900:duration=12 -map 0 -map 1 -map 2 -c:v libx264 -preset ultrafast -b:v 30M -minrate 30M -maxrate 30M -bufsize 30M -x264-params nal-hrd=cbr \
  -c:a:0 flac -c:a:1 ac3 -metadata:s:a:0 language=eng -metadata:s:a:1 language=swe /out/big.mkv
big="$LOCAL/Heavy Testreel (2015)/Heavy Testreel (2015).mkv"; cp "$WORK/big.mkv" "$big"; chmod 644 "$big"; was="$(stat -c %s "$big")"
api POST /api/admin/scan >/dev/null 2>&1 || docker exec lightcone-jellyfin curl -fsS -X POST -H "X-Emby-Token: $jkey" http://127.0.0.1:8096/Library/Refresh
film=""
for _ in $(seq 1 60); do
  api POST /api/refresh >/dev/null || true
  film="$(api GET /api/library/movie | python3 -c 'import json,sys; print(next((i["id"] for i in json.load(sys.stdin)["items"] if "Testreel" in i["title"]), ""))')"
  [ -n "$film" ] && break; sleep 3
done
[ -n "$film" ] || fail "the site never listed the big film"
api POST /api/watched -d "{\"id\":\"$film\",\"on\":true}" >/dev/null
pick="{\"titles\":[{\"id\":\"${film##*:}\"}],\"target\":\"720\",\"password\":\"PW\"}"
[ "$(curl -s -b "$JAR" -o /dev/null -w '%{http_code}' -X POST "$URL/api/admin/shrink" -H 'content-type: application/json' -d "${pick/PW/wrong}")" = 403 ] || fail "shrunk without the password"
[ "$(fcode -X POST "$URL/api/admin/shrink" -H 'content-type: application/json' -d "${pick/PW/orange-lighthouse}")" = 403 ] || fail "a member could shrink files"
api POST /api/admin/shrink/plan -d "$pick"; echo
api POST /api/admin/shrink -d "${pick/PW/ci-password-1}" >/dev/null || fail "shrinking didn't start"
for _ in $(seq 1 120); do state="$(api GET /api/admin/shrink | python3 -c 'import json,sys; j=json.load(sys.stdin)["jobs"][0]; print(j["state"], j["error"] or "")')"; case "$state" in done*|failed*|skipped*) break ;; esac; sleep 2; done
[ "${state%% *}" = done ] || fail "shrinking ended as: $state"
now="$(stat -c %s "$big")"; echo "$was bytes before, $now after"
[ "$now" -lt $((was / 2)) ] || fail "the film isn't smaller"
[ -z "$(find "$LOCAL" -name '.lightcone-*')" ] || fail "a half-made copy stayed behind"
codecs="$(docker run --rm --entrypoint ffprobe -v "$LOCAL:/in:ro" "$IMAGE:$TAG" -v error -show_entries stream=codec_name,height -of csv=p=0 "/in/Heavy Testreel (2015)/Heavy Testreel (2015).mkv" | tr '\n' ' ')"
[ "$codecs" = "hevc,720 eac3 ac3 " ] || fail "the smaller copy has: $codecs"
for _ in $(seq 1 30); do
  api POST /api/refresh >/dev/null || true
  after="$(api GET /api/library/movie | python3 -c 'import json,sys; print(next((i["id"]+" "+str(i["watched"]) for i in json.load(sys.stdin)["items"] if "Testreel" in i["title"]), ""))')"
  [ "$after" = "$film True" ] && break; sleep 2
done
[ "$after" = "$film True" ] || fail "the film lost its place or its history: $after"

step "Library check-up finds a film that was cut off"
cut="$LOCAL/Severed Testreel (2016)/Severed Testreel (2016).mkv"; install -d -m 755 "$(dirname "$cut")"
docker run --rm --entrypoint ffmpeg -v "$WORK:/out" "$IMAGE:$TAG" -loglevel error -f lavfi -i testsrc2=duration=60:size=640x360:rate=24 \
  -f lavfi -i sine=duration=60 -c:v libx264 -preset ultrafast -g 48 -c:a aac -shortest /out/cut.mkv
head -c $(( $(stat -c %s "$WORK/cut.mkv") / 2 )) "$WORK/cut.mkv" > "$cut"; chmod 644 "$cut"; touch -d '1 hour ago' "$cut"
[ "$(fcode "$URL/api/admin/checkup")" = 403 ] || fail "a member could see the check-up"
api POST /api/admin/scan >/dev/null
found=""
for i in $(seq 1 90); do
  [ $((i % 10)) = 5 ] && api POST /api/admin/checkup/look >/dev/null
  found="$(api GET /api/admin/checkup | python3 -c 'import json,sys; print(*(r["title"]+": "+str(r["text"]) for r in json.load(sys.stdin)["rows"] if r["group"]=="file"), sep="\n")')"
  echo "$found" | grep -q "Severed" && break; sleep 2
done
echo "$found"
echo "$found" | grep -q "Severed.*stops somewhere" || { api GET /api/admin/checkup; fail "the cut film wasn't found"; }
[ "$(echo "$found" | wc -l)" = 1 ] || fail "healthy films were called broken"

step "Intros and credits are found by their sound"
python3 "$ROOT/server/tests/make_show.py" "$WORK"
show="/srv/lightcone/media/Shows/Night Signal (2020)/Season 01"; install -d -m 755 "$show"
for n in 1 2 3; do
  docker run --rm --entrypoint ffmpeg -v "$WORK:/out" "$IMAGE:$TAG" -loglevel error -f lavfi -i testsrc2=duration=328:size=320x180:rate=6 -i "/out/$n.wav" \
    -c:v libx264 -preset ultrafast -c:a aac -ar 48000 -shortest "/out/e$n.mkv"
  install -m 644 "$WORK/e$n.mkv" "$show/Night Signal S01E0$n.mkv"; touch -d '1 hour ago' "$show/Night Signal S01E0$n.mkv"
done
[ "$(fcode "$URL/api/admin/intros")" = 403 ] || fail "a member could see the intros page"
api POST /api/admin/scan >/dev/null
for i in $(seq 1 90); do
  [ $((i % 10)) = 5 ] && api POST /api/admin/intros/look >/dev/null
  heard="$(api GET /api/admin/intros | python3 -c 'import json,sys; print(*((r["files"],r["seen"],r["intros"],r["credits"]) for r in json.load(sys.stdin)["rows"] if "Night" in r["title"]))')"
  [ "$heard" = "(3, 3, 3, 3)" ] && break; sleep 2
done
[ "$heard" = "(3, 3, 3, 3)" ] || { api GET /api/admin/intros; fail "not every intro was found: $heard"; }
api POST /api/refresh >/dev/null || true
eps=""
for _ in $(seq 1 30); do
  sid="$(api GET /api/library/show | python3 -c 'import json,sys; print(next((i["id"] for i in json.load(sys.stdin)["items"] if "Night" in i["title"]), ""))')"
  [ -n "$sid" ] && eps="$(api GET "/api/item?id=$sid" | python3 -c 'import json,sys; print(json.load(sys.stdin)["next"]["id"])')" && break; sleep 2
done
api GET "/api/item?id=$eps" | python3 -c 'import json,sys
m={x["kind"]: x for x in json.load(sys.stdin)["markers"]}; print(m)
assert abs(m["intro"]["start"]-15)<2 and abs(m["intro"]["end"]-45)<2 and abs(m["credits"]["start"]-300)<2 and m["credits"]["final"]' || fail "the player gets the wrong times"

step "Deleting a film from a local folder that was shared read-only"
[ "$(stat -c %U "$LOCAL/Sintel (2010)")" = root ] || fail "the test folder should belong to someone else"
[ "$(curl -s -b "$JAR" -o /dev/null -w '%{http_code}' -X DELETE "$URL/api/admin/item/${two##*:}?password=wrong")" = 403 ] || fail "deleted without the password"
test -f "$LOCAL/Sintel (2010)/Sintel (2010).mp4" || fail "a wrong password deleted the film"
api DELETE "/api/admin/item/${two##*:}?password=ci-password-1" || fail "the film couldn't be deleted"
[ ! -e "$LOCAL/Sintel (2010)" ] || fail "the film is still on disk"
[ -d "$LOCAL" ] || fail "the library folder went with the film"

step "Storage access: a NAS share connected read-only, then closed by the NAS itself"
# A real SMB share on this machine plays the NAS.
sed -i '/[[:space:]]\/mnt[[:space:]]/d' /etc/fstab; systemctl daemon-reload   # the runner lists a disk for /mnt that it doesn't have
apt-get update -qq >/dev/null 2>&1 || true
apt-get install -y -qq samba >"$WORK/apt.log" 2>&1 || { tail -5 "$WORK/apt.log"; fail "samba didn't install"; }
modprobe cifs 2>/dev/null || { apt-get install -y -qq "linux-modules-extra-$(uname -r)" >"$WORK/apt.log" 2>&1 && modprobe cifs; } || { tail -5 "$WORK/apt.log"; fail "this kernel has no cifs"; }
useradd -M -s /usr/sbin/nologin nasuser; printf 'nas-pass-1\nnas-pass-1\n' | smbpasswd -s -a nasuser >/dev/null
NAS="$WORK/nas"; install -d -m 755 "$WORK"; install -d -o nasuser "$NAS" "$NAS/Movies" "$NAS/Movies/Old (1950)"; chmod 755 "$WORK"
nas() { printf '[CI Media]\n path = %s\n valid users = nasuser\n read only = %s\n' "$NAS" "$1" >/etc/samba/ci-nas.conf; grep -q ci-nas /etc/samba/smb.conf || echo 'include = /etc/samba/ci-nas.conf' >>/etc/samba/smb.conf; systemctl restart smbd; }
nas no
api POST /api/admin/mounts -d '{"kind":"smb","server":"127.0.0.1","share":"CI Media","name":"ci-nas","username":"nasuser","password":"nas-pass-1","readOnly":true}' || { journalctl -n 20 --no-pager; fail "the share didn't connect"; }
SHARE=/mnt/lightcone/ci-nas/Movies
api POST "/api/admin/libraries/Movies/paths" -d "{\"path\":\"$SHARE\"}" >/dev/null || fail "the share couldn't be added to a library"
# place <json> <path>: state, cause as shown, offered fix, and whether writing worked.
place() { python3 -c 'import json,sys; p=next(x for x in json.loads(sys.argv[1])["places"] if x["path"]==sys.argv[2]); print(p["state"], (p["fix"] or {}).get("do"), p["write"], len(p["guides"])>0)' "$1" "$2"; }
fixit() { api POST /api/admin/storage/fix -d "{\"path\":\"$1\",\"do\":\"$2\"}"; }
can() { api GET /api/media/destinations | python3 -c 'import json,sys; print(next(d["writable"] for d in json.load(sys.stdin)["destinations"] if d["path"]==sys.argv[1]))' "$1"; }
[ "$(fcode -X POST "$URL/api/admin/storage/check" -H 'content-type: application/json' -d '{}')" = 403 ] || fail "a member could check the storage"
now="$(api POST /api/admin/storage/check -d '{}')"; echo "$now"
[ "$(place "$now" "$SHARE")" = "readonly share-write False False" ] || fail "the read-only share: $(place "$now" "$SHARE")"
[ "$(can "$SHARE")" = False ] || fail "uploads were offered a read-only share"
now="$(fixit "$SHARE" share-write)" || { journalctl -u lightcone-host -n 20 --no-pager; fail "the share couldn't be opened for writing"; }
[ "$(place "$now" "$SHARE")" = "ok None True False" ] || fail "after allowing writing: $(place "$now" "$SHARE")"
[ "$(can "$SHARE")" = True ] || fail "uploads still aren't offered the share"
docker exec lightcone-jellyfin sh -c "touch '$SHARE/.probe' && rm '$SHARE/.probe'" || fail "Jellyfin still has the read-only mount"
id="$(api POST /api/media/uploads -d "{\"name\":\"Tears of Steel 2012.mkv\",\"size\":$size,\"kind\":\"movie\",\"movies\":\"$SHARE\"}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')" || fail "an upload to the share was refused"
api PATCH "/api/media/uploads/$id?offset=0" -H 'content-type: application/offset+octet-stream' --data-binary @"$f" | grep -q '"done":true' || fail "the upload to the share didn't finish"
for i in $(seq 1 45); do
  find "$NAS/Movies" -name '*.mkv' -not -path '*/.lightcone-incoming/*' | grep -q . && break
  [ "$((i % 5))" = 0 ] && eid="$(api GET /api/media/inbox | python3 -c 'import json,sys; print(next((e["id"] for e in json.load(sys.stdin)["entries"] if e["status"]=="review"), ""))')" && [ -n "$eid" ] \
    && api POST "/api/media/inbox/$eid/file" -d "{\"kind\":\"movie\",\"title\":\"Tears of Steel\",\"year\":2012,\"library\":\"$SHARE\"}" || true
  sleep 2
done
find "$NAS/Movies" -name '*.mkv' -not -path '*/.lightcone-incoming/*' | grep . || { api GET /api/media/inbox; fail "the upload never got to the share"; }
nas yes
for _ in 1 2 3 4 5; do sleep 2; now="$(api POST /api/admin/storage/check -d '{}')"; [ "$(place "$now" "$SHARE")" = "readonly None False True" ] && break; done
[ "$(place "$now" "$SHARE")" = "readonly None False True" ] || { echo "$now"; fail "the NAS that says no: $(place "$now" "$SHARE")"; }
nas no; sleep 2
fixit "$SHARE" share-read >/dev/null || fail "the share couldn't be made read-only again"
U="$(ls /etc/systemd/system/mnt-lightcone-ci*.mount)"; sed -i 's/dir_mode=02775/dir_mode=2775/' "$U"; systemctl daemon-reload
for _ in 1 2 3 4 5; do systemctl restart "$(basename "$U")" && break; sleep 2; done   # as older versions connected them
now="$(api POST /api/admin/storage/check -d '{}')"; [ "$(place "$now" "$SHARE")" = "blocked reconnect False False" ] || { echo "$now"; fail "an older share: $(place "$now" "$SHARE")"; }
now="$(fixit "$SHARE" reconnect)"; [ "$(place "$now" "$SHARE")" = "readonly share-write False False" ] || { echo "$now"; fail "an older share, reconnected: $(place "$now" "$SHARE")"; }
grep -q '^Options=.*,ro$' /etc/systemd/system/mnt-lightcone-ci*.mount || fail "the unit isn't read-only again"
fixit "$SHARE" share-write >/dev/null

step "The library scan: how far it is, when it ended, and stopping it"
[ "$(fcode "$URL/api/admin/scan")" = 403 ] || fail "a member could see the scan"
scan() { api "${1:-GET}" /api/admin/scan | python3 -c 'import json,sys; s=json.load(sys.stdin); print(s["running"], s["result"], bool(s["ended"]))'; }
for _ in $(seq 1 90); do [ "$(scan | cut -d" " -f1)" = False ] && break; sleep 2; done
api POST /api/admin/scan >/dev/null || fail "a scan didn't start"
scan DELETE; for _ in $(seq 1 60); do now="$(scan)"; [ "${now%% *}" = False ] && break; sleep 1; done
case "$now" in "False cancelled True"|"False completed True") ;; *) fail "after stopping the scan: $now" ;; esac
api POST /api/admin/scan >/dev/null; sleep 2; for _ in $(seq 1 90); do now="$(scan)"; [ "${now%% *}" = False ] && break; sleep 2; done
[ "$now" = "False completed True" ] || fail "a whole scan ended as: $now"

step "A folder that is in a library twice, and a share the server mounts itself"
jf() { docker exec lightcone-jellyfin curl -fsS -H "X-Emby-Token: $jkey" -H 'content-type: application/json' "$@"; }
jf -X POST "http://127.0.0.1:8096/Library/VirtualFolders/Paths?refreshLibrary=false" -d "{\"Name\":\"Movies\",\"PathInfo\":{\"Path\":\"$LOCAL\"}}"
twice() { jf http://127.0.0.1:8096/Library/VirtualFolders | grep -o "\"$LOCAL\"" | wc -l; }
once() { api GET "$1" | grep -o "\"path\": *\"$LOCAL\"" | wc -l; }
echo "Jellyfin has it $(twice) times"
[ "$(once /api/admin/libraries)" = 1 ] || fail "Libraries lists the folder $(once /api/admin/libraries) times"
[ "$(once /api/media/destinations)" = 1 ] || fail "Add media lists the folder $(once /api/media/destinations) times"
api DELETE "/api/admin/libraries/Movies/paths?path=$LOCAL" >/dev/null || fail "the folder couldn't be taken out"
[ "$(once /api/admin/libraries)" = 0 ] || fail "the folder is still in the library"
[ -d "$LOCAL" ] || fail "taking a folder out of a library deleted it"
for _ in 1 2; do api POST "/api/admin/libraries/Movies/paths" -d "{\"path\":\"$LOCAL\"}" >/dev/null; done
[ "$(once /api/admin/libraries)" = 1 ] || fail "adding it again went wrong"
mkdir -p /mnt/own-nas; mount -t cifs "//127.0.0.1/CI Media" /mnt/own-nas -o "username=nasuser,password=nas-pass-1,ro" || fail "the server couldn't mount the share"
api GET /api/admin/storage/shares | tee /dev/stderr | grep -q '"path": *"/mnt/own-nas"' || fail "the server's own share isn't listed"
api POST /api/admin/storage/check -d '{}' | python3 -c 'import json,sys; p=next(x for x in json.load(sys.stdin)["places"] if x["path"]=="/mnt/own-nas"); assert (p["state"],p["kind"],p["fix"])==("readonly","smb",None) and p["steps"], p' || fail "the check got the server's own share wrong"
umount /mnt/own-nas

# Jellyfin may still be reading a film that just came in; a share that is in use doesn't let go.
share_off() { for _ in $(seq 1 15); do systemctl stop "$(basename "$U")" && return; sleep 2; done; fuser -vm /mnt/lightcone/ci-nas || true; fail "something keeps the share in use"; }

step "One place for uploads: the share gets an Uploads folder, and everything is sorted into it"
home() { curl -s -b "$JAR" -X PUT "$URL/api/admin/uploads" -H 'content-type: application/json' -d "{\"folder\":$1}"; }
[ "$(fcode "$URL/api/admin/uploads")" = 403 ] || fail "a member could see the upload location"
home "\"$SHARE\"" | grep -q 'would be inside' || fail "a place inside a library was accepted"
r="$(home '"/mnt/lightcone/ci-nas"')"; echo "$r"
echo "$r" | grep -q '"folder":"/mnt/lightcone/ci-nas/Uploads"' && echo "$r" | grep -q '"state":"ok"' || fail "the upload location wasn't set"
[ -d "$NAS/Uploads/Movies" ] && [ -d "$NAS/Uploads/Shows" ] || fail "the folders weren't made on the share"
[ "$(api GET /api/admin/libraries | grep -o '"path": *"/mnt/lightcone/ci-nas/Uploads/[A-Za-z]*"' | wc -l)" = 2 ] || fail "the folders aren't in the libraries"
# send <name> <kind>: the folder asked for is another one, which no longer counts.
send() {
  local id; id="$(api POST /api/media/uploads -d "{\"name\":\"$1\",\"size\":$size,\"kind\":\"$2\",\"movies\":\"$LOCAL\"}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')" || fail "the upload of $1 was refused"
  api PATCH "/api/media/uploads/$id?offset=0" -H 'content-type: application/offset+octet-stream' --data-binary @"$f" | grep -q '"done":true' || fail "the upload of $1 didn't finish"
}
send "Cosmos Laundromat 2015.mkv" auto
send "Caminandes/Season 1/02.mkv" episode
landed() { find "$NAS/Uploads/$1" -name '*.mkv' -not -path '*/.lightcone-incoming/*'; }
for i in $(seq 1 60); do
  [ -n "$(landed Movies)" ] && [ -n "$(landed Shows)" ] && break
  if [ "$((i % 5))" = 0 ]; then
    api GET /api/media/inbox | python3 -c 'import json,sys
for e in json.load(sys.stdin)["entries"]:
  if e["status"]=="review": print(e["id"], e["wantKind"] or "movie")' | while read -r eid kind; do
      if [ "$kind" = episode ]; then d='{"kind":"episode","title":"Caminandes","season":1,"episode":2}'; else d='{"kind":"movie","title":"Cosmos Laundromat","year":2015}'; fi
      api POST "/api/media/inbox/$eid/file" -d "$d" || true
    done
  fi
  sleep 2
done
landed Movies | grep "Cosmos" || { api GET /api/media/inbox; fail "the film isn't in Uploads/Movies"; }
landed Shows | grep "S01E02" || { api GET /api/media/inbox; fail "the episode isn't in Uploads/Shows"; }
share_off
no="$(curl -s -b "$JAR" -X POST "$URL/api/media/uploads" -H 'content-type: application/json' -d "{\"name\":\"Spring 2019.mkv\",\"size\":$size,\"kind\":\"movie\"}")"; echo "$no"
echo "$no" | grep -q 'be reached right now' || fail "an upload was taken while the share was away"
[ -z "$(find /mnt/lightcone/ci-nas -name '*.part' 2>/dev/null)" ] || fail "the upload went to the system disk"
for _ in 1 2 3 4 5; do systemctl start "$(basename "$U")" && break; sleep 2; done
api GET /api/admin/uploads | grep -q '"state":"ok"' || fail "the upload location didn't come back with the share"
home null | grep -q '"home":null' || fail "the upload location couldn't be turned off"

step "Storage access: this server's own folder, and looking through it by hand"
now="$(api POST /api/admin/storage/check -d '{}')"
[ "$(place "$now" "$LOCAL")" = "partly folder-write True False" ] || { echo "$now"; fail "the local folder: $(place "$now" "$LOCAL")"; }
now="$(fixit "$LOCAL" folder-write)"
[ "$(place "$now" "$LOCAL")" = "ok None True False" ] || { echo "$now"; fail "after allowing writing: $(place "$now" "$LOCAL")"; }
[ -z "$(find "$LOCAL" "$NAS" -name '.lightcone-check-*')" ] || fail "the check left files behind"
install -d -m 755 "$LOCAL/Junk/more"; head -c 5000 /dev/zero >"$LOCAL/Junk/a.bin"; head -c 700 /dev/zero >"$LOCAL/Junk/more/b.bin"; ln -s /etc "$LOCAL/Junk/etc"
files() { api GET "/api/admin/storage/files?path=$(python3 -c 'import sys,urllib.parse; print(urllib.parse.quote(sys.argv[1]))' "$1")"; }
files "$LOCAL" | grep -q '"name":"Junk"' || fail "the folder isn't in the list"
files "$LOCAL/Junk/etc" >/dev/null 2>&1 && fail "the browser followed a link out"
files /etc >/dev/null 2>&1 && fail "the browser left its folders"
w="$(api GET "/api/admin/storage/weigh?path=$LOCAL/Junk")"; echo "$w"
echo "$w" | grep -q '"files":3,"folders":1,"size":5700' || fail "the folder was weighed wrong"
gone() { curl -s -b "$JAR" -o /dev/null -w '%{http_code}' -X POST "$URL/api/admin/storage/delete" -H 'content-type: application/json' -d "{\"path\":\"$1\",\"password\":\"$2\",\"files\":$3,\"size\":$4}"; }
[ "$(gone "$LOCAL/Junk" wrong 3 5700)" = 403 ] || fail "deleted without the password"
[ "$(gone "$LOCAL/Junk" ci-password-1 2 5700)" = 409 ] || fail "deleted more than was shown"
[ "$(gone "$LOCAL" ci-password-1 1 1)" = 409 ] || fail "deleted a library's own folder"
[ "$(gone /data/lc-local ci-password-1 1 1)" = 409 ] || fail "deleted around a library"
test -d "$LOCAL/Junk" || fail "a refused delete deleted"
[ "$(gone "$LOCAL/Junk" ci-password-1 3 5700)" = 200 ] || fail "the folder couldn't be deleted"
[ ! -e "$LOCAL/Junk" ] && [ -f /etc/passwd ] || fail "the wrong things are gone"

step "Moving a film to the share and back, and shrinking one there"
# movie <word>: its id and whether it is watched.
movie() { api POST /api/refresh >/dev/null || true; api GET /api/library/movie | python3 -c 'import json,sys; print(next((i["id"]+" "+str(i["watched"]) for i in json.load(sys.stdin)["items"] if sys.argv[1] in i["title"]), ""))' "$1"; }
moved() { for _ in $(seq 1 120); do state="$(api GET /api/admin/moves | python3 -c 'import json,sys; j=json.load(sys.stdin)["jobs"][-1]; print(j["state"], j["error"] or j["note"] or "")')"; case "$state" in done*|failed*|cancelled*) break ;; esac; sleep 2; done; [ "$state" = "done " ] || { api GET /api/admin/moves; fail "moving ended as: $state"; }; }
disk() { api GET /api/admin/health | python3 -c 'import json,sys; d=next((d for d in json.load(sys.stdin)["disks"] if d["path"]==sys.argv[1]), None); print(d and (d["online"], d["free"]>0, d["network"]))' /mnt/lightcone/ci-nas; }
echo "text that belongs to it" >"$LOCAL/Heavy Testreel (2015)/Heavy Testreel (2015).en.srt"; sum="$(sha256sum <"$big")"
# Seek bar previews: Jellyfin can't read its own description of them back.
task="$(jf http://127.0.0.1:8096/ScheduledTasks | python3 -c 'import json,sys; print(next(t["Id"] for t in json.load(sys.stdin) if t["Key"]=="RefreshTrickplayImages"))')"; jf -X POST "http://127.0.0.1:8096/ScheduledTasks/Running/$task"
for _ in $(seq 1 90); do sleep 2; jf "http://127.0.0.1:8096/ScheduledTasks/$task" | grep -q '"State":"Idle"' && break; done
jf "http://127.0.0.1:8096/Items?Recursive=true&IncludeItemTypes=Movie&Fields=Trickplay" | python3 -c 'import json,sys; assert next(i for i in json.load(sys.stdin)["Items"] if "Heavy" in i["Name"]).get("Trickplay")' || fail "the film has no seek bar previews to test with"
was="$(movie Heavy)"; [ "${was#* }" = True ] || fail "the film to move isn't there or isn't watched: $was"
[ "$(fcode "$URL/api/admin/moves")" = 403 ] || fail "a member could see what is moved"
api POST /api/admin/moves/plan -d "{\"titles\":[\"$(echo "${was% *}" | sed 's/.*://')\"]}"; echo
api POST /api/admin/moves -d "{\"titles\":[\"$(echo "${was% *}" | sed 's/.*://')\"],\"to\":{\"movie\":\"$SHARE\"}}" >/dev/null || fail "moving didn't start"
moved
[ "$(sha256sum <"$NAS/Movies/Heavy Testreel (2015)/Heavy Testreel (2015).mkv")" = "$sum" ] && [ -f "$NAS/Movies/Heavy Testreel (2015)/Heavy Testreel (2015).en.srt" ] || fail "the film isn't whole on the share"
[ ! -e "$LOCAL/Heavy Testreel (2015)" ] || fail "the original is still there"
[ -z "$(find "$LOCAL" "$NAS" -name '.lightcone-move-*')" ] || fail "moving left files behind"
new="$(movie Heavy)"; echo "$was, now $new"
[ "${new#* }" = True ] && [ "$new" != "$was" ] || fail "the film lost its history: $new"
api GET "/api/item?id=${was% *}" | grep -q "Testreel" || fail "a link to the film from before doesn't work"
api GET /api/admin/space | python3 -c 'import json,sys; t=next(t for t in json.load(sys.stdin)["titles"] if "Heavy" in t["title"]); assert t["folders"]==[sys.argv[1]] and t["size"]>0, t' "$SHARE" || fail "Free up space has the film wrong"
[ "$(disk)" = "(True, True, True)" ] || { api GET /api/admin/health; fail "the share isn't under Settings > Server: $(disk)"; }
install -d -o nasuser "$NAS/Movies/Weighty Testreel (2014)"; install -o nasuser -m 644 "$WORK/big.mkv" "$NAS/Movies/Weighty Testreel (2014)/Weighty Testreel (2014).mkv"
api POST /api/admin/scan >/dev/null; for _ in $(seq 1 45); do two="$(movie Weighty)"; [ -n "$two" ] && break; sleep 2; done; [ -n "$two" ] || fail "the film on the share never showed up"
api POST /api/admin/shrink/clear >/dev/null
api POST /api/admin/shrink -d "{\"titles\":[{\"id\":\"$(echo "${two% *}" | sed 's/.*://')\"}],\"target\":\"720\",\"password\":\"ci-password-1\"}" >/dev/null || fail "shrinking on the share didn't start"
for _ in $(seq 1 120); do state="$(api GET /api/admin/shrink | python3 -c 'import json,sys; j=json.load(sys.stdin)["jobs"][-1]; print(j["state"], j["error"] or "")')"; case "$state" in done*|failed*|skipped*) break ;; esac; sleep 2; done
[ "$state" = "done " ] || fail "shrinking on the share ended as: $state"
[ "$(stat -c %s "$NAS/Movies/Weighty Testreel (2014)/Weighty Testreel (2014).mkv")" -lt $(( $(stat -c %s "$WORK/big.mkv") / 2 )) ] || fail "the film on the share isn't smaller"
share_off
[ "$(disk)" = "(False, False, True)" ] || { api GET /api/admin/health; fail "a share that is off: $(disk)"; }
for _ in 1 2 3 4 5; do systemctl start "$(basename "$U")" && break; sleep 2; done
api POST /api/admin/moves/files -d "{\"path\":\"$SHARE/Heavy Testreel (2015)\",\"to\":\"$LOCAL\"}" >/dev/null || fail "moving a folder from Files didn't start"
moved
[ "$(sha256sum <"$big")" = "$sum" ] && [ ! -e "$NAS/Movies/Heavy Testreel (2015)" ] || fail "the film didn't come back whole"
[ "$(movie Heavy)" = "$was" ] || fail "back in its old place it isn't what it was: $(movie Heavy)"

step "A large file to an NFS share the server mounts itself, a connection that loses data, and a NAS that hangs"
mkdir -p /etc/nfs.conf.d; printf '[lockd]\ngrace-time=10\n[nfsd]\ngrace-time=10\nlease-time=10\n' >/etc/nfs.conf.d/ci.conf   # a server that just started makes everyone wait 90 s for locks
apt-get install -y -qq nfs-kernel-server >"$WORK/apt.log" 2>&1 || { tail -5 "$WORK/apt.log"; fail "the NFS server didn't install"; }
modprobe nfsd 2>/dev/null || { apt-get install -y -qq "linux-modules-extra-$(uname -r)" >"$WORK/apt.log" 2>&1 && modprobe nfsd; } || fail "this kernel has no NFS server"
install -d -m 777 "$WORK/nfs" "$WORK/nfs/Movies"; echo "$WORK/nfs 127.0.0.1(rw,sync,no_subtree_check,all_squash,insecure,fsid=77)" >/etc/exports; systemctl restart nfs-server; exportfs -ra
NFS=/mnt/own-nfs; mkdir -p "$NFS"
mount -t nfs "127.0.0.1:$WORK/nfs" "$NFS" -o rw,soft,nfsvers=3,timeo=30,retrans=3 || fail "the NFS share couldn't be mounted"
timeout 150 flock "$NFS/Movies/.try" true || fail "the NFS server gives no locks"; rm -f "$NFS/Movies/.try"
api POST "/api/admin/libraries/Movies/paths" -d "{\"path\":\"$NFS/Movies\"}" >/dev/null || fail "the NFS share couldn't be added to a library"
api POST /api/admin/storage/check -d '{}' | python3 -c 'import json,sys; p=next(x for x in json.load(sys.stdin)["places"] if x["path"]=="/mnt/own-nfs/Movies"); assert (p["state"],p["kind"],p["write"])==("risky","nfs",True) and any("hard,timeo=600" in (x["cmd"] or "") for x in p["steps"]), p' || fail "the connection that can lose data wasn't noticed"
install -d -m 777 "$LOCAL/Large"; head -c 1500000001 /dev/urandom >"$LOCAL/Large/large.bin"; sum="$(sha256sum <"$LOCAL/Large/large.bin")"
api POST /api/admin/moves/files -d "{\"path\":\"$LOCAL/Large\",\"to\":\"$NFS/Movies\"}" >/dev/null || fail "moving to the NFS share didn't start"
moved
[ "$(sha256sum <"$WORK/nfs/Movies/Large/large.bin")" = "$sum" ] && [ ! -e "$LOCAL/Large" ] || fail "the large file isn't whole on the NFS share"
for _ in $(seq 1 15); do umount "$NFS" && break; sleep 2; done
mount -t nfs "127.0.0.1:$WORK/nfs" "$NFS" -o rw,hard,nfsvers=3,timeo=600 || fail "the NFS share couldn't be mounted again"
iptables -I INPUT -i lo -p tcp --dport 2049 -j DROP   # the NAS is off, and "hard" waits for it
( cd "$NFS" && ls >/dev/null ) & waits=$!
sleep 25
for u in health libraries storage/shares storage/files moves space uploads scan "fs?path=$NFS/Movies" "fs?path=/mnt"; do
  for _ in 1 2 3; do t="$(curl -s -m 30 -b "$JAR" -o /dev/null -w '%{time_total}' "$URL/api/admin/$u")" || { iptables -D INPUT -i lo -p tcp --dport 2049 -j DROP; fail "/api/admin/$u hangs along with the NAS"; }; done; echo "$u: $t s"
done
curl -sf -m 10 -b "$JAR" -o /dev/null "$URL/api/media/destinations" && curl -sf -m 10 -b "$JAR" -o /dev/null "$URL/api/library/movie" || { iptables -D INPUT -i lo -p tcp --dport 2049 -j DROP; fail "the site hangs along with the NAS"; }
iptables -D INPUT -i lo -p tcp --dport 2049 -j DROP; wait "$waits" || true
for _ in $(seq 1 60); do api GET "/api/admin/fs?path=$NFS/Movies" >/dev/null 2>&1 && break; sleep 2; done
api GET "/api/admin/fs?path=$NFS/Movies" | grep -q Large || fail "the NAS came back, but Lightcone didn't notice"
api DELETE "/api/admin/libraries/Movies/paths?path=$NFS/Movies" >/dev/null || fail "the NFS folder couldn't be taken out"

step "Native app link (dotnet test)"
# As the invoking user, not root (dotnet's first-run setup refuses root's borrowed runtime dir).
as_user=(); [ -n "${SUDO_USER:-}" ] && as_user=(sudo -u "$SUDO_USER" -H)
"${as_user[@]}" env "PATH=$PATH" "DOTNET_ROOT=${DOTNET_ROOT:-}" \
  LIGHTCONE_SERVER_TEST_URL=127.0.0.1:8650 LIGHTCONE_SERVER_TEST_USER=ci LIGHTCONE_SERVER_TEST_PASSWORD=ci-password-1 LIGHTCONE_SERVER_TEST_MIN_ITEMS=1 \
  dotnet test "$ROOT/tests/Lightcone.Core.Tests" --filter 'FullyQualifiedName~LightconeServerTests' --logger 'console;verbosity=normal'

step "Backup"
lightcone-server backup "$WORK/backup.tar.gz"
tar -tzf "$WORK/backup.tar.gz" > "$WORK/backup.list"  # grep -q in a pipe would cut tar off under pipefail
grep -q accounts.json "$WORK/backup.list" || fail "backup has no accounts"
printf '\n\033[1;32mAll good.\033[0m\n'
