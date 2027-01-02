#!/usr/bin/env bash
# How install.sh and lightcone-server find the newest version, against a stand-in for GitHub.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
DIR="$(mktemp -d)"
trap 'kill "${PID:-}" 2>/dev/null || true; rm -rf "$DIR"' EXIT
part() { sed -n '/^# newest_version </,/^}$/p' "$1"; }
part "$ROOT/server/install.sh" > "$DIR/a"
part "$ROOT/server/deploy/lightcone-server" > "$DIR/b"
[ -s "$DIR/a" ] && cmp "$DIR/a" "$DIR/b" || { echo "newest_version differs between install.sh and lightcone-server" >&2; exit 1; }

cat > "$DIR/github.py" <<'PY'
import http.server, json, pathlib, sys, time
d = pathlib.Path(sys.argv[1])
class H(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        with open(d / "asked", "a") as f: f.write(self.path + "\n")
        api = self.path.startswith("/api/")
        limited = api and (d / "limited").exists()
        file = d / ("list.json" if api else "versions.json")
        code = 403 if limited else 200 if file.exists() else 404
        self.send_response(code)
        if limited:
            self.send_header("x-ratelimit-remaining", "0"); self.send_header("x-ratelimit-reset", str(int(time.time()) + 600))
        self.end_headers()
        if code == 200: self.wfile.write(file.read_bytes())
    def log_message(self, *a): pass
s = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H)
(d / "port.new").write_text(str(s.server_port)); (d / "port.new").rename(d / "port")
s.serve_forever()
PY
python3 "$DIR/github.py" "$DIR" & PID=$!
for _ in $(seq 50); do [ -f "$DIR/port" ] && break; sleep 0.1; done
here="http://127.0.0.1:$(cat "$DIR/port")"
sed "s#https://github.com/#$here/web/#; s#https://api.github.com/#$here/api/#" "$DIR/a" > "$DIR/fn"
export no_proxy=127.0.0.1
REPO=x/y
. "$DIR/fn"

# GitHub's own order on 2027-01-02: test.9 first.
python3 - > "$DIR/list.json" <<'PY'
import json
tags = ["server-v1.1.0-test.9", "server-v1.1.0-test.20", "server-v1.1.0-test.19", "v9.0.0", "server-install", "server-v1.0.1", "server-v1.0.1-test.3", "server-v1.0.0"]
print(json.dumps([{"tag_name": t, "draft": False, "prerelease": "test" in t, "body": "Notes for " + t} for t in tags]
                 + [{"tag_name": "server-v2.0.0", "draft": True, "prerelease": False, "body": ""}]))
PY
is() { [ "$2" = "$3" ] || { echo "FAIL $1: got '$2', wanted '$3'" >&2; exit 1; }; echo "ok   $1"; }
is "API: test channel, by number"   "$(newest_version test 1.1.0-test.8)" 1.1.0-test.20
is "API: stable channel"            "$(newest_version stable 1.0.0)" 1.0.1
touch "$DIR/limited"
out="$(newest_version test 2>&1)" && { echo "FAIL: a used-up limit must fail" >&2; exit 1; }
case "$out" in *"Try again after "[0-9][0-9]:[0-9][0-9].) echo "ok   a used-up limit says when it ends" ;; *) echo "FAIL: $out" >&2; exit 1 ;; esac
python3 -c 'import json, sys; json.dump([json.load(sys.stdin)], sys.stdout)' < "$DIR/list.json" | python3 "$ROOT/server/deploy/versions.py" > "$DIR/versions.json"
: > "$DIR/asked"
is "file: test channel, API used up"   "$(newest_version test 1.1.0-test.8)" 1.1.0-test.20
is "file: stable channel"              "$(newest_version stable 1.0.0)" 1.0.1
is "file: a fresh install"             "$(newest_version stable)" 1.0.1
is "never an older version"            "$(newest_version stable 1.1.0-test.20 2>/dev/null)" 1.1.0-test.20
is "the API isn't asked when the file answers" "$(grep -c /api/ "$DIR/asked" || true)" 0
