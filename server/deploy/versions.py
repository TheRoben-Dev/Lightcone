#!/usr/bin/env python3
"""Makes versions.json for the rolling server-install release, which installs read to find updates.

Reads GitHub's release list (gh api --paginate --slurp: a list of pages) on stdin and prints the newest
stable version, and the newest of all for the test channel, each with its notes. server.yml runs it.
"""
import json
import re
import sys


def key(version):
    m = re.fullmatch(r"(\d+)\.(\d+)\.(\d+)(?:-test\.(\d+))?", version)
    return m and (int(m[1]), int(m[2]), int(m[3]), int(m[4]) if m[4] else float("inf"))


found = []
for page in json.load(sys.stdin):
    for r in page:
        version = r["tag_name"].removeprefix("server-v")
        if r["tag_name"].startswith("server-v") and not r["draft"] and key(version):
            found.append({"version": version, "notes": r.get("body") or ""})
found.sort(key=lambda r: key(r["version"]))
stable = [r for r in found if "-test" not in r["version"]]
if not found:
    sys.exit("No server releases in the list.")
json.dump({"stable": stable[-1] if stable else None, "test": found[-1]}, sys.stdout, ensure_ascii=False, indent=1)
