#!/usr/bin/env bash
# What an update removes: lightcone-server's own apply-update against real Docker, with small stand-in images.
# Needs Docker, and no Lightcone Server on this machine.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
REPO="ghcr.io/theroben-dev/lightcone-server"; OTHER="ghcr.io/theroben-dev/lightcone-server-other"
if docker inspect lightcone-server >/dev/null 2>&1 || [ -n "$(docker image ls -aq "$REPO")" ]; then
  echo "Lightcone Server is on this machine; not testing here." >&2; exit 1
fi
DIR="$(mktemp -d)"; I="$DIR/install"; mkdir -p "$I" "$DIR/bin"
loose=""
trap 'docker rm -f lightcone-server lc-test-user lc-test-stopped >/dev/null 2>&1 || true
  docker image ls -a --format "{{.Repository}}:{{.Tag}}" | grep -E "^($REPO|$OTHER|lc-test):" | grep -v "<none>" | xargs -r docker image rm -f >/dev/null 2>&1 || true
  [ -z "$loose" ] || docker image rm -f $loose >/dev/null 2>&1 || true
  rm -rf "$DIR"' EXIT
fail() { echo "FAIL $*" >&2; docker image ls -a >&2; exit 1; }
image() { printf 'FROM busybox:1.36\nLABEL n="%s"\n' "$1" | docker build -q -t "$1" - >/dev/null; }
there() { docker image inspect "$1" >/dev/null 2>&1 || fail "$2: $1 is gone"; echo "ok   $2"; }
gone() { ! docker image inspect "$1" >/dev/null 2>&1 || fail "$2: $1 is still there"; echo "ok   $2"; }

sed "s#^INSTALL=.*#INSTALL=\"$I\"#; s#^need_root() .*#need_root() { :; }#; s#/usr/local/bin/lightcone-server#$DIR/bin/installed#g; s#seq 60#seq 2#" \
  "$ROOT/server/deploy/lightcone-server" > "$I/lightcone-server"; chmod +x "$I/lightcone-server"
# The site answers while $DIR/up exists; the helper's service isn't here.
printf '#!/bin/sh\n[ -e "%s/up" ]\n' "$DIR" > "$DIR/bin/curl"; printf '#!/bin/sh\n' > "$DIR/bin/systemctl"; chmod +x "$DIR"/bin/*
export PATH="$DIR/bin:$PATH"
cat > "$I/compose.yml" <<'Y'
name: lc-test
services:
  server:
    image: ${LIGHTCONE_IMAGE}:${LIGHTCONE_TAG}
    container_name: lightcone-server
    pull_policy: never
    command: ["sleep", "900"]
    stop_grace_period: 0s
    network_mode: none
Y
update() {
  [ ! -f "$I/.env" ] || cp "$I/.env" "$I/.env.previous"
  printf 'LIGHTCONE_IMAGE=%s\nLIGHTCONE_TAG=%s\n' "$REPO" "$1" > "$I/.env"
  "$I/lightcone-server" apply-update >"$DIR/log" 2>&1 || { [ "${2:-}" = fails ] && return 0; cat "$DIR/log" >&2; fail "update to $1"; }
  [ "${2:-}" != fails ] || fail "the update to $1 should have failed"
}

docker pull -q busybox:1.36 >/dev/null
builds=()
for n in "$REPO":{1.0.0,1.1.0-test.7,1.1.0-test.8,1.1.0-test.9,1.1.0-test.10,1.1.0-test.11,mine} "$OTHER:1.0.0" lc-test:old lc-test:loose lc-test:new; do
  image "$n" & builds+=($!)
done
for b in "${builds[@]}"; do wait "$b" || fail "building the stand-in images"; done
loose="$(docker image inspect -f '{{.Id}}' lc-test:loose)"
docker tag lc-test:new lc-test:loose   # $loose has no name left, like another project's old build
docker run -d --name lc-test-user "$REPO:1.1.0-test.7" sleep 900 >/dev/null
docker create --name lc-test-stopped "$REPO:1.1.0-test.8" >/dev/null
docker tag "$REPO:1.1.0-test.8" "$REPO:1.1.0-test.6"   # a second name for an image in use

update 1.1.0-test.9
there "$REPO:1.0.0" "a first start removes nothing"
update 1.1.0-test.10
there "$REPO:1.1.0-test.9" "the last version stays, although nothing answers yet"
there "$REPO:1.0.0" "nothing goes while the site doesn't answer"
touch "$DIR/up"
update 1.1.0-test.99 fails
there "$REPO:1.0.0" "a failed update removes nothing"
[ "$(docker inspect -f '{{.Config.Image}}' lightcone-server)" = "$REPO:1.1.0-test.10" ] || fail "didn't go back to test.10"
update 1.1.0-test.11
there "$REPO:1.1.0-test.11" "the running version stays"
there "$REPO:1.1.0-test.10" "the version before it stays"
gone "$REPO:1.0.0" "an old stable version goes"
gone "$REPO:1.1.0-test.9" "an old test version goes"
there "$REPO:1.1.0-test.7" "a version a running container uses stays"
there "$REPO:1.1.0-test.8" "a version a stopped container uses stays"
there "$REPO:1.1.0-test.6" "another name of an image in use stays"
there "$REPO:mine" "a tag that isn't a version stays"
there "$OTHER:1.0.0" "a repository with a similar name stays"
there lc-test:old "another project's image stays"
there "$loose" "another project's unnamed image stays"
update 1.1.0-test.11
there "$REPO:1.1.0-test.10" "the same version again keeps the one before it"
"$I/lightcone-server" clean-images "" >/dev/null
there "$REPO:1.1.0-test.10" "no known version before: nothing goes"
docker rm -f lc-test-user lc-test-stopped >/dev/null
image "$REPO:1.1.0-test.12"   # only now, as a download would: an unused image that isn't kept goes
update 1.1.0-test.12
gone "$REPO:1.1.0-test.7" "once no container uses it, an old version goes"
gone "$REPO:1.1.0-test.10" "two updates later, a version goes"
there "$REPO:1.1.0-test.11" "the version before the newest stays"
