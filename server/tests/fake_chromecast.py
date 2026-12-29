#!/usr/bin/env python3
"""A pretend Chromecast for tests: answers mDNS, speaks CASTV2 over TLS, and "plays" what it is told to
by fetching the stream, a segment and the subtitle the way the real receiver does.

  fake_chromecast.py --cert cert.pem --key key.pem --log log.jsonl [--address 192.168.1.5] [--port 8009]
                     [--name "Fake TV"] [--model Chromecast] [--speed 1] [--refuse-hevc]
Every event is one JSON line in the log."""
import argparse
import json
import re
import socket
import ssl
import struct
import subprocess
import threading
import time
import urllib.parse
import urllib.request

ap = argparse.ArgumentParser()
for a, d in (("cert", None), ("key", None), ("log", None), ("address", "127.0.0.1"), ("name", "Fake TV"), ("model", "Chromecast")):
    ap.add_argument("--" + a, default=d, required=d is None)
ap.add_argument("--port", type=int, default=8009)
ap.add_argument("--speed", type=float, default=1)
ap.add_argument("--refuse-hevc", action="store_true")
opt = ap.parse_args()
APP = "CC1AD845"
lock = threading.RLock()
clients = []
app = None
session = 0
media = None
volume = {"level": 0.5, "muted": False}


def log(event, **kw):
    with lock, open(opt.log, "a") as f:
        f.write(json.dumps({"event": event, **kw}) + "\n")


def varint(n):
    out = b""
    while n > 0x7F:
        out += bytes([n & 0x7F | 0x80])
        n >>= 7
    return out + bytes([n])


def encode(src, dst, ns, body):
    def text(field, s):
        b = s.encode()
        return bytes([field << 3 | 2]) + varint(len(b)) + b
    m = b"\x08\0" + text(2, src) + text(3, dst) + text(4, ns) + b"\x28\0" + text(6, json.dumps(body))
    return struct.pack(">I", len(m)) + m


def decode(b):
    out, o = {}, 0
    def num():
        nonlocal o
        v = s = 0
        while True:
            c = b[o]; o += 1
            v |= (c & 0x7F) << s; s += 7
            if c < 0x80:
                return v
    while o < len(b):
        tag = num()
        if tag & 7 == 0:
            out[tag >> 3] = num()
        else:
            n = num(); out[tag >> 3] = b[o:o + n].decode(); o += n
    return out


def receiver_status(req=0):
    apps = [{"appId": APP, "sessionId": app, "transportId": "web-" + app, "displayName": "Default Media Receiver"}] if app else []
    return {"type": "RECEIVER_STATUS", "requestId": req, "status": {"applications": apps, "volume": volume}}


def now():
    return media["time"] + ((time.monotonic() - media["at"]) * opt.speed if media["state"] == "PLAYING" else 0)


def media_status(req=0, idle=None):
    if not media:
        return {"type": "MEDIA_STATUS", "requestId": req, "status": []}
    s = {"mediaSessionId": media["id"], "playerState": "IDLE" if idle else media["state"], "currentTime": now(), "activeTrackIds": media["tracks"]}
    if idle:
        s["idleReason"] = idle
    return {"type": "MEDIA_STATUS", "requestId": req, "status": [s]}


def cast(ns, src, body):
    for c in list(clients):
        c.send(src, "*", ns, body)


def fetch(url):
    req = urllib.request.Request(url, headers={"Origin": "https://www.gstatic.com"})
    with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(req, timeout=20) as r:
        if r.headers.get("Access-Control-Allow-Origin") != "*":
            raise ValueError("no CORS header on " + url)
        return r.read(8_000_000)


def play(m):
    """What a receiver needs before the first picture: the playlist, its first segment, the subtitle."""
    url = m["contentUrl"]
    codec = "?"
    if "mpegurl" in m["contentType"].lower():
        text = fetch(url).decode()
        while "#EXT-X-STREAM-INF" in text:
            url = urllib.parse.urljoin(url, [x for x in text.splitlines() if x and x[0] != "#"][0])
            text = fetch(url).decode()
        init = re.search(r'#EXT-X-MAP:URI="([^"]+)"', text)
        first = [x for x in text.splitlines() if x and x[0] != "#"][0]
        data = (fetch(urllib.parse.urljoin(url, init[1])) if init else b"") + fetch(urllib.parse.urljoin(url, first))
    else:
        data = fetch(url)
    codec = next((c for c in ("hvc1", "hev1", "av01", "avc1") if c.encode() in data[:200000]), "?")
    log("fetched", url=url, bytes=len(data), codec=codec)
    if opt.refuse_hevc and codec in ("hvc1", "hev1"):
        raise ValueError("no HEVC here")


def subtitle(m, ids):
    for t in m.get("tracks") or []:
        if t["trackId"] in ids:
            text = fetch(t["trackContentId"]).decode()
            log("subtitle", id=t["trackId"], language=t["language"], head=text[:400], cues=text.count("-->"))


def on_media(c, src, dst, m):
    global media, session
    t, req = m["type"], m.get("requestId", 0)
    NS = "urn:x-cast:com.google.cast.media"
    if t == "LOAD":
        log("load", message=m)
        with lock:
            if media:
                cast(NS, dst, media_status(0, "INTERRUPTED"))
        try:
            play(m["media"])
            subtitle(m["media"], m.get("activeTrackIds") or [])
        except Exception as e:
            log("failed", error=str(e))
            media = None
            c.send(dst, src, NS, {"type": "LOAD_FAILED", "requestId": req})
            return
        session += 1
        media = {"id": session, "state": "PLAYING", "time": m.get("currentTime") or 0, "at": time.monotonic(), "tracks": m.get("activeTrackIds") or [], "info": m["media"]}
        c.send(dst, src, NS, media_status(req))
        return
    if t == "GET_STATUS":
        c.send(dst, src, NS, media_status(req))
        return
    if not media or m.get("mediaSessionId") != media["id"]:
        c.send(dst, src, NS, {"type": "INVALID_REQUEST", "requestId": req, "reason": "INVALID_MEDIA_SESSION_ID"})
        return
    media["time"], media["at"] = now(), time.monotonic()
    log(t.lower(), message=m)
    if t == "PAUSE":
        media["state"] = "PAUSED"
    elif t == "PLAY":
        media["state"] = "PLAYING"
    elif t == "SEEK":
        media["time"] = m["currentTime"]
    elif t == "EDIT_TRACKS_INFO":
        media["tracks"] = m["activeTrackIds"]
        subtitle(media["info"], media["tracks"])
    c.send(dst, src, NS, media_status(req))


class Client:
    def __init__(self, sock):
        self.sock, self.gate = sock, threading.Lock()

    def send(self, src, dst, ns, body):
        try:
            with self.gate:
                self.sock.sendall(encode(src, dst, ns, body))
        except OSError:
            pass

    def read(self, n):
        b = b""
        while len(b) < n:
            d = self.sock.recv(n - len(b))
            if not d:
                raise OSError("closed")
            b += d
        return b

    def run(self):
        global app, media, volume
        clients.append(self)
        log("connected")
        try:
            while True:
                m = decode(self.read(struct.unpack(">I", self.read(4))[0]))
                src, dst, ns, body = m[2], m[3], m[4].rsplit(".", 1)[1], json.loads(m[6])
                t, req = body.get("type"), body.get("requestId", 0)
                if ns == "heartbeat" and t == "PING":
                    self.send(dst, src, m[4], {"type": "PONG"})
                elif ns == "receiver":
                    if t == "LAUNCH":
                        app = app or f"app{int(time.time() * 1000)}"
                        log("launch", app=body["appId"])
                    elif t == "STOP":
                        app = media = None
                        log("stop")
                    elif t == "SET_VOLUME":
                        volume = {**volume, **body["volume"]}
                        log("volume", volume=volume)
                    if t != "GET_STATUS":
                        for c in list(clients):
                            if c is not self:
                                c.send("receiver-0", "*", m[4], receiver_status())
                    self.send("receiver-0", src, m[4], receiver_status(req))
                elif ns == "media":
                    threading.Thread(target=on_media, args=(self, src, dst, body), daemon=True).start()
        except (OSError, IndexError):
            pass
        finally:
            clients.remove(self)
            log("disconnected")


def ticker():
    global media
    while True:
        time.sleep(0.2)
        with lock:
            if media and media["state"] == "PLAYING" and media["info"].get("duration") and now() >= media["info"]["duration"]:
                log("finished")
                s = media_status(0, "FINISHED")
                media = None
                cast("urn:x-cast:com.google.cast.media", "web-" + (app or ""), s)


def mdns():
    """Answers _googlecast._tcp questions like the real thing: PTR, SRV, TXT and A in one packet."""
    def name(n):
        return b"".join(bytes([len(p.encode())]) + p.encode() for p in n) + b"\0"
    service, inst, host = ["_googlecast", "_tcp", "local"], ["Fake-0123456789", "_googlecast", "_tcp", "local"], ["fake", "local"]
    def rr(n, kind, data):
        return name(n) + struct.pack(">HHIH", kind, 1, 120, len(data)) + data
    txt = b"".join(bytes([len(x.encode())]) + x.encode() for x in ("id=0123456789abcdef", "md=" + opt.model, "fn=" + opt.name, "ca=463365", "ve=05"))
    answer = struct.pack(">HHHHHH", 0, 0x8400, 0, 1, 0, 3) + rr(service, 12, name(inst)) + rr(inst, 33, struct.pack(">HHH", 0, 0, opt.port) + name(host)) \
        + rr(inst, 16, txt) + rr(host, 1, socket.inet_aton(opt.address))
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEPORT, 1)
    s.bind(("", 5353))
    s.setsockopt(socket.IPPROTO_IP, socket.IP_ADD_MEMBERSHIP, socket.inet_aton("224.0.0.251") + socket.inet_aton(opt.address))
    s.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, socket.inet_aton(opt.address))
    while True:
        data, who = s.recvfrom(9000)
        if b"_googlecast" in data and not data[2] & 0x80:
            s.sendto(answer, who if who[1] != 5353 else ("224.0.0.251", 5353))


ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
ctx.load_cert_chain(opt.cert, opt.key)
srv = socket.create_server((opt.address, opt.port))
threading.Thread(target=ticker, daemon=True).start()
threading.Thread(target=mdns, daemon=True).start()
log("ready")
while True:
    raw, _ = srv.accept()
    def start(raw=raw):
        try:
            Client(ctx.wrap_socket(raw, server_side=True)).run()
        except (OSError, ssl.SSLError) as e:
            log("tls", error=str(e))
    threading.Thread(target=start, daemon=True).start()
