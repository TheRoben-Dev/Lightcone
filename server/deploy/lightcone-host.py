#!/usr/bin/env python3
"""lightcone-host: the small root helper Lightcone Server's installer puts on the host.

The companion runs in a container and can't mount NAS shares, run Samba or replace its own
container. It asks this helper over a Unix socket instead: one JSON line in, one JSON line out,
one request per connection. Every input is checked against a strict pattern before it reaches a
command line or a file, and the socket is only reachable by the `lightcone` group.

Commands: status, mounts.list, mounts.add, mounts.remove, samba.status, samba.enable,
samba.disable, update.
"""
import grp
import json
import os
import re
import shutil
import socket
import socketserver
import stat
import subprocess
import sys
import urllib.request

VERSION = "1"
SOCKET = os.environ.get("LIGHTCONE_HOST_SOCKET", "/run/lightcone/host.sock")
INSTALL = os.environ.get("LIGHTCONE_INSTALL_DIR", "/opt/lightcone-server")
ETC = "/etc/lightcone"
MOUNT_ROOT = "/mnt/lightcone"
INBOX = "/srv/lightcone/inbox"
REPO = "TheRoben-Dev/Lightcone"
SAMBA_CONF = "/etc/samba/lightcone.conf"
SAMBA_USER = "lightcone"

NAME = re.compile(r"^[a-z0-9][a-z0-9-]{0,31}$")
HOST = re.compile(r"^[A-Za-z0-9][A-Za-z0-9.\-]{0,252}$|^\[?[0-9A-Fa-f:]+\]?$")
SHARE = re.compile(r"^[^\x00-\x1f\"',;=\\]{1,200}$")
NFS_PATH = re.compile(r"^/[A-Za-z0-9._\-/ ]{0,250}$")
USER = re.compile(r"^[^\x00-\x1f\n,=]{1,64}$")
SECRET = re.compile(r"^[^\x00-\x1f\n]{1,128}$")
VER = re.compile(r"^[0-9]+\.[0-9]+\.[0-9]+(-[A-Za-z0-9.]+)?$")


class Refused(Exception):
    pass


def run(*cmd, timeout=120, check=True, env=None):
    p = subprocess.run(list(cmd), capture_output=True, text=True, timeout=timeout, env=env)
    if check and p.returncode != 0:
        msg = (p.stderr or p.stdout or "").strip().splitlines()
        raise Refused(msg[-1] if msg else f"{cmd[0]} failed ({p.returncode})")
    return p


def ids():
    """uid of the lightcone user and gid of the media group, from the installer's .env."""
    env = read_env()
    return int(env.get("LIGHTCONE_UID", "0")), int(env.get("LIGHTCONE_MEDIA_GID", "0"))


def read_env():
    out = {}
    try:
        with open(os.path.join(INSTALL, ".env")) as f:
            for line in f:
                line = line.strip()
                if line and not line.startswith("#") and "=" in line:
                    k, v = line.split("=", 1)
                    out[k] = v
    except FileNotFoundError:
        pass
    return out


def write_env(env):
    path = os.path.join(INSTALL, ".env")
    tmp = path + ".tmp"
    with open(tmp, "w") as f:
        f.write("# Written by install.sh and lightcone-host. Re-run install.sh to change it.\n")
        for k, v in env.items():
            f.write(f"{k}={v}\n")
    os.chmod(tmp, 0o640)
    os.replace(tmp, path)


def apt_install(*pkgs):
    missing = [p for p in pkgs if run("dpkg-query", "-W", "-f=${Status}", p, check=False).stdout.find("install ok installed") < 0]
    if not missing:
        return
    env = dict(os.environ, DEBIAN_FRONTEND="noninteractive")
    run("apt-get", "update", "-qq", timeout=600, check=False, env=env)
    run("apt-get", "install", "-y", "-qq", "--no-install-recommends", *missing, timeout=900, env=env)


def unit_name(mount_point):
    return run("systemd-escape", "--path", "--suffix=mount", mount_point).stdout.strip()


# ------------------------------------------------------------------ mounts

def mounts_list(_req):
    out = []
    if not os.path.isdir(MOUNT_ROOT):
        return {"mounts": out}
    meta_dir = os.path.join(ETC, "mounts")
    for name in sorted(os.listdir(meta_dir) if os.path.isdir(meta_dir) else []):
        if not name.endswith(".json"):
            continue
        try:
            with open(os.path.join(meta_dir, name)) as f:
                m = json.load(f)
        except (OSError, ValueError):
            continue
        point = os.path.join(MOUNT_ROOT, m["name"])
        active = run("systemctl", "is-active", unit_name(point), check=False).stdout.strip()
        free = None
        if active == "active":
            try:
                st = os.statvfs(point)
                free = st.f_bavail * st.f_frsize
            except OSError:
                pass
        out.append({"name": m["name"], "kind": m["kind"], "server": m["server"], "share": m["share"],
                    "path": point, "readOnly": m.get("readOnly", False), "state": active, "free": free})
    return {"mounts": out}


def mounts_add(req):
    name = str(req.get("name", "")).lower()
    kind = req.get("kind")
    server = str(req.get("server", ""))
    share = str(req.get("share", "")).strip("/\\") if kind == "smb" else str(req.get("share", ""))
    read_only = bool(req.get("readOnly", False))
    if not NAME.match(name):
        raise Refused("Use a short name: lowercase letters, digits and dashes.")
    if kind not in ("smb", "nfs"):
        raise Refused("Pick SMB (Windows, Synology, QNAP…) or NFS.")
    if not HOST.match(server):
        raise Refused("That doesn't look like a server name or IP address.")
    if kind == "smb" and not SHARE.match(share):
        raise Refused("That doesn't look like a share name.")
    if kind == "nfs" and not NFS_PATH.match(share):
        raise Refused("NFS exports look like /volume1/media.")
    point = os.path.join(MOUNT_ROOT, name)
    meta = os.path.join(ETC, "mounts", name + ".json")
    if os.path.exists(meta):
        raise Refused(f"There's already a share called {name}.")
    uid, gid = ids()
    os.makedirs(os.path.join(ETC, "mounts"), mode=0o700, exist_ok=True)
    os.makedirs(point, exist_ok=True)

    if kind == "smb":
        apt_install("cifs-utils")
        user = str(req.get("username") or "guest")
        password = str(req.get("password") or "")
        if not USER.match(user) or (password and not SECRET.match(password)):
            raise Refused("That username or password has characters a share can't take.")
        creds = os.path.join(ETC, "mounts", name + ".cred")
        fd = os.open(creds, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(fd, "w") as f:
            f.write(f"username={user}\npassword={password}\n")
        what = "//" + server + "/" + share
        options = f"credentials={creds},uid={uid},gid={gid},file_mode=0664,dir_mode=2775,iocharset=utf8,_netdev,nofail,x-systemd.mount-timeout=20"
        fstype = "cifs"
    else:
        apt_install("nfs-common")
        what = server + ":" + share
        options = "_netdev,nofail,x-systemd.mount-timeout=20,soft,timeo=150"
        fstype = "nfs"
    if read_only:
        options += ",ro"

    unit = unit_name(point)
    # systemd unit values: escape what could be read as a specifier or line break.
    what_esc = what.replace("%", "%%").replace(" ", "\\x20")
    with open(os.path.join("/etc/systemd/system", unit), "w") as f:
        f.write(f"""# Added by Lightcone Server ({name}). Remove it from Server > Storage in the web app.
[Unit]
Description=Lightcone share {name}
Wants=network-online.target
After=network-online.target

[Mount]
What={what_esc}
Where={point}
Type={fstype}
Options={options}
TimeoutSec=30

[Install]
WantedBy=remote-fs.target
""")
    with open(meta, "w") as f:
        json.dump({"name": name, "kind": kind, "server": server, "share": share, "readOnly": read_only}, f)
    run("systemctl", "daemon-reload")
    p = run("systemctl", "enable", "--now", unit, check=False, timeout=60)
    if p.returncode != 0 or run("systemctl", "is-active", unit, check=False).stdout.strip() != "active":
        log = run("journalctl", "-u", unit, "-n", "5", "--no-pager", "-o", "cat", check=False).stdout.strip().splitlines()
        mounts_remove({"name": name})
        hint = log[-1] if log else "the share didn't mount"
        if "Permission denied" in hint or "error(13)" in hint:
            hint = "The NAS refused the username or password."
        elif "No such file" in hint or "error(2)" in hint:
            hint = "The NAS has no share by that name."
        elif "Host is down" in hint or "error(112)" in hint or "timed out" in hint:
            hint = "The NAS didn't answer. Check the address and that it's on."
        raise Refused(hint)
    return {"path": point}


def mounts_remove(req):
    name = str(req.get("name", "")).lower()
    if not NAME.match(name):
        raise Refused("Unknown share.")
    point = os.path.join(MOUNT_ROOT, name)
    unit = unit_name(point)
    run("systemctl", "disable", "--now", unit, check=False, timeout=60)
    for path in (os.path.join("/etc/systemd/system", unit), os.path.join(ETC, "mounts", name + ".json"), os.path.join(ETC, "mounts", name + ".cred")):
        try:
            os.remove(path)
        except FileNotFoundError:
            pass
    run("systemctl", "daemon-reload", check=False)
    try:
        if not os.path.ismount(point):
            os.rmdir(point)
    except OSError:
        pass
    return {}


# ------------------------------------------------------------------ samba (the Inbox share)

def samba_status(_req):
    installed = shutil.which("smbd") is not None
    enabled = installed and os.path.exists(SAMBA_CONF)
    active = enabled and run("systemctl", "is-active", "smbd", check=False).stdout.strip() == "active"
    return {"installed": installed, "enabled": enabled, "active": active, "share": "Lightcone Inbox", "user": SAMBA_USER}


def samba_enable(req):
    password = str(req.get("password") or "")
    if len(password) < 8 or not SECRET.match(password):
        raise Refused("Pick a share password of at least 8 characters.")
    apt_install("samba")
    _, gid = ids()
    group = grp.getgrgid(gid).gr_name if gid else "lightcone-media"
    with open(SAMBA_CONF, "w") as f:
        f.write(f"""# Added by Lightcone Server: drop files here and they're sorted into the library.
[Lightcone Inbox]
   path = {INBOX}
   valid users = {SAMBA_USER}
   force user = {SAMBA_USER}
   force group = {group}
   read only = no
   browseable = yes
   create mask = 0664
   directory mask = 2775
   veto files = /._*/.DS_Store/Thumbs.db/desktop.ini/
   delete veto files = yes
""")
    conf = "/etc/samba/smb.conf"
    with open(conf) as f:
        text = f.read()
    if SAMBA_CONF not in text:
        with open(conf, "a") as f:
            f.write(f"\ninclude = {SAMBA_CONF}\n")
    p = subprocess.run(["smbpasswd", "-s", "-a", SAMBA_USER], input=f"{password}\n{password}\n", capture_output=True, text=True, timeout=30)
    if p.returncode != 0:
        raise Refused((p.stderr or "smbpasswd failed").strip())
    run("smbpasswd", "-e", SAMBA_USER, check=False)
    run("systemctl", "enable", "--now", "smbd", timeout=60)
    run("systemctl", "reload-or-restart", "smbd", timeout=60)
    return samba_status(req)


def samba_disable(req):
    try:
        os.remove(SAMBA_CONF)
    except FileNotFoundError:
        pass
    conf = "/etc/samba/smb.conf"
    if os.path.exists(conf):
        with open(conf) as f:
            lines = [ln for ln in f if SAMBA_CONF not in ln]
        with open(conf, "w") as f:
            f.writelines(lines)
        run("systemctl", "reload-or-restart", "smbd", check=False, timeout=60)
    return samba_status(req)


# ------------------------------------------------------------------ updates

def update(req):
    version = str(req.get("version", ""))
    channel = "test" if req.get("channel") == "test" else "stable"
    if not VER.match(version):
        raise Refused("That isn't a version number.")
    url = f"https://github.com/{REPO}/releases/download/server-v{version}/compose.yml"
    try:
        with urllib.request.urlopen(url, timeout=60) as r:
            compose = r.read(512 * 1024).decode()
    except Exception as e:  # noqa: BLE001 - any download failure is reported the same way
        raise Refused(f"Couldn't download version {version}: {e}")
    if "lightcone-server" not in compose or "jellyfin" not in compose:
        raise Refused("The downloaded stack doesn't look right; not installing it.")
    path = os.path.join(INSTALL, "compose.yml")
    shutil.copy2(path, path + ".previous")
    with open(path + ".tmp", "w") as f:
        f.write(compose)
    os.replace(path + ".tmp", path)
    env = read_env()
    env["LIGHTCONE_TAG"] = version
    env["LIGHTCONE_CHANNEL"] = channel
    write_env(env)
    # Pull and recreate outside this request: the companion asking is one of the containers replaced.
    run("systemd-run", "--unit", "lightcone-update", "--collect", "--quiet",
        "/usr/local/bin/lightcone-server", "apply-update", check=False)
    return {"version": version}


def status(_req):
    env = read_env()
    disks = []
    for root in ("/srv", "/mnt", "/media"):
        try:
            st = os.statvfs(root)
            disks.append({"path": root, "free": st.f_bavail * st.f_frsize, "size": st.f_blocks * st.f_frsize})
        except OSError:
            pass
    return {"helper": VERSION, "tag": env.get("LIGHTCONE_TAG"), "channel": env.get("LIGHTCONE_CHANNEL", "stable"),
            "hwaccel": env.get("LIGHTCONE_HWACCEL", "none"), "disks": disks}


COMMANDS = {
    "status": status,
    "mounts.list": mounts_list,
    "mounts.add": mounts_add,
    "mounts.remove": mounts_remove,
    "samba.status": samba_status,
    "samba.enable": samba_enable,
    "samba.disable": samba_disable,
    "update": update,
}


class Handler(socketserver.StreamRequestHandler):
    def handle(self):
        try:
            line = self.rfile.readline(64 * 1024)
            req = json.loads(line)
            if not isinstance(req, dict) or req.get("cmd") not in COMMANDS:
                raise Refused("Unknown command.")
            res = COMMANDS[req["cmd"]](req)
            res["ok"] = True
        except Refused as e:
            res = {"ok": False, "error": str(e)}
        except (ValueError, subprocess.TimeoutExpired) as e:
            res = {"ok": False, "error": f"The helper couldn't do that: {e}"}
        except Exception as e:  # noqa: BLE001 - keep serving; log it for `lightcone-server logs helper`
            print(f"lightcone-host: {type(e).__name__}: {e}", file=sys.stderr, flush=True)
            res = {"ok": False, "error": "The helper hit an error; see `lightcone-server logs helper`."}
        self.wfile.write((json.dumps(res) + "\n").encode())


class Server(socketserver.ThreadingMixIn, socketserver.UnixStreamServer):
    daemon_threads = True


def main():
    if os.geteuid() != 0:
        sys.exit("lightcone-host must run as root (it's a systemd service).")
    os.makedirs(os.path.dirname(SOCKET), exist_ok=True)
    try:
        if stat.S_ISSOCK(os.stat(SOCKET).st_mode):
            os.remove(SOCKET)
    except FileNotFoundError:
        pass
    old = os.umask(0o117)
    srv = Server(SOCKET, Handler)
    os.umask(old)
    gid = int(read_env().get("LIGHTCONE_GID", "0"))
    os.chown(SOCKET, 0, gid)
    os.chmod(SOCKET, 0o660)
    print(f"lightcone-host {VERSION} listening on {SOCKET}", flush=True)
    srv.serve_forever()


if __name__ == "__main__":
    main()
