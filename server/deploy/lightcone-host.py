#!/usr/bin/env python3
"""lightcone-host: the small root helper Lightcone Server's installer puts on the host.

The companion runs in a container and can't mount NAS shares, run Samba or replace its own
container. It asks this helper over a Unix socket instead: one JSON line in, one JSON line out,
one request per connection. Every input is checked against a strict pattern before it reaches a
command line or a file, and the socket is only reachable by the `lightcone` group.

Commands: status, mounts.list, mounts.add, mounts.remove, samba.status, samba.enable,
samba.disable, folders.list, folders.check, folders.add, folders.remove, folders.grant,
folders.unlock, update.
Also from a shell as root: lightcone-host.py add-folder|grant <path> (what `lightcone-server
add-folder` runs).
"""
import grp
import json
import os
import time
import re
import shutil
import socket
import socketserver
import stat
import subprocess
import sys
import urllib.request

VERSION = "4"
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
LOCAL_PATH = re.compile(r"^/[^\x00-\x1f:,\\\"'`$]{1,1000}$")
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


# ------------------------------------------------------------------ local folders
# The containers see /srv, /mnt and /media. Any other folder on this machine is added as an extra
# bind mount in compose.folders.yml (both containers, same path inside), and "grant" gives the
# lightcone-media group read access with ACLs so Jellyfin and the companion can read it.

STACK_ROOTS = ("/srv", "/mnt", "/media")
FOLDERS_FILE = os.path.join(ETC, "folders.json")
FOLDERS_COMPOSE = "compose.folders.yml"
# Never offered as library folders: the system, Docker, Lightcone's own state.
NEVER = ("/", "/bin", "/boot", "/dev", "/etc", "/lib", "/lib32", "/lib64", "/libx32", "/proc", "/root", "/run",
         "/sbin", "/sys", "/tmp", "/usr", "/var", "/snap", "/opt", "/lost+found")
ACL_FS = {"ext2/ext3", "ext4", "xfs", "btrfs", "zfs", "f2fs", "jfs", "reiserfs", "bcachefs", "tmpfs", "overlayfs"}
NO_PERMS_FS = {"fuseblk", "ntfs", "ntfs3", "exfat", "vfat", "msdos"}
NETWORK_FS = {"cifs", "smb2", "smb3", "nfs", "nfs4", "sshfs", "fuse.sshfs"}


def load_folders():
    try:
        with open(FOLDERS_FILE) as f:
            data = json.load(f)
        return [p for p in data.get("folders", []) if isinstance(p, str) and LOCAL_PATH.match(p)]
    except (OSError, ValueError):
        return []


def under(path, root):
    return path == root or path.startswith(root.rstrip("/") + "/")


def clean_path(raw):
    path = str(raw or "").strip()
    if not path.startswith("/"):
        raise Refused("Type the full path, starting with / (like /data/movies).")
    path = os.path.normpath(path)
    if not LOCAL_PATH.match(path):
        raise Refused("That path has characters Lightcone Server can't use (: , quotes, $ or `).")
    real = os.path.realpath(path)
    if real in NEVER or any(under(real, r) for r in ("/proc", "/sys", "/dev", "/run", "/etc", "/boot", "/usr", "/var/lib/docker", "/root")):
        raise Refused(f"{path} is a system folder; pick the folder your media is in.")
    env = read_env()
    state = env.get("LIGHTCONE_STATE", "/var/lib/lightcone-server")
    if under(real, state) or under(real, INSTALL) or under(real, ETC):
        raise Refused("That's Lightcone Server's own folder.")
    if not os.path.isdir(real):
        raise Refused(f"There's no folder at {path} on this server.")
    return real


def fs_type(path):
    return run("stat", "-f", "-c", "%T", path, check=False).stdout.strip()


def readable_by_lightcone(path):
    """Can the lightcone user (with its lightcone-media group) list the folder?"""
    p = run("runuser", "-u", "lightcone", "--", "test", "-r", path, "-a", "-x", path, check=False)
    return p.returncode == 0


def visible(path):
    return any(under(path, r) for r in STACK_ROOTS) or any(under(path, f) for f in load_folders())


def write_folders_compose(folders):
    path = os.path.join(INSTALL, FOLDERS_COMPOSE)
    env = read_env()
    files = [f for f in env.get("COMPOSE_FILE", "compose.yml").split(":") if f and f != FOLDERS_COMPOSE]
    if folders:
        vols = "".join(f'      - "{f}:{f}:rslave"\n' for f in folders)
        roots = ":".join(list(STACK_ROOTS) + folders)
        text = ("# Written by lightcone-host: folders outside /srv, /mnt and /media used by libraries.\n"
                "# Manage them under Settings > Libraries or with `lightcone-server add-folder`.\n"
                "services:\n"
                f"  jellyfin:\n    volumes:\n{vols}"
                f"  server:\n    volumes:\n{vols}"
                f"    environment:\n      - LIGHTCONE_BROWSE_ROOTS={roots}\n")
        with open(path + ".tmp", "w") as f:
            f.write(text)
        os.replace(path + ".tmp", path)
        files.append(FOLDERS_COMPOSE)
    elif os.path.exists(path):
        os.remove(path)
    env["COMPOSE_FILE"] = ":".join(files)
    write_env(env)
    os.makedirs(ETC, exist_ok=True)
    with open(FOLDERS_FILE + ".tmp", "w") as f:
        json.dump({"folders": folders}, f, indent=1)
    os.replace(FOLDERS_FILE + ".tmp", FOLDERS_FILE)


def recreate_later():
    # In its own unit: the companion asking is one of the containers recreated.
    run("systemd-run", "--unit", "lightcone-apply", "--collect", "--quiet", "--on-active=2",
        "/usr/local/bin/lightcone-server", "apply-compose", check=False)


def grant(path):
    """Read access for lightcone-media: ACLs on the folder (and new files in it), x on its parents."""
    kind = fs_type(path)
    if kind in NETWORK_FS:
        raise Refused("That folder is on a network share. Connect the share under Storage instead; its permissions come from the NAS.")
    if kind in NO_PERMS_FS:
        _, gid = ids()
        raise Refused(f"That disk is {kind} (NTFS/exFAT/FAT), which can't share permissions per folder. "
                      f"Mount it with gid={gid},umask=002 (in /etc/fstab or its mount unit) so the lightcone-media group can read it, then try again.")
    if not shutil.which("setfacl"):
        apt_install("acl")
    _, gid = ids()
    g = f"g:{gid}"
    p = run("setfacl", "-R", "-m", f"{g}:rX", "-m", f"d:{g}:rX", path, timeout=3600, check=False)
    if p.returncode != 0:
        last = ((p.stderr or "").strip().splitlines() or ["setfacl failed"])[-1]
        raise Refused(f"Couldn't change access on {path} ({kind}): {last}")
    # Parents only need "x" (pass through), not read: listing /home/you stays private.
    parent = os.path.dirname(path)
    while parent and parent != "/":
        if not readable_by_lightcone_pass(parent):
            run("setfacl", "-m", f"{g}:x", parent, check=False)
        parent = os.path.dirname(parent)
    return readable_by_lightcone(path)


def unlock(path, parent):
    """Lets lightcone-media remove what's in a folder (and the folder itself, with parent). Only the
    folders get write access: the files keep theirs, and so does the rest of the library."""
    kind = fs_type(path)
    if kind in NETWORK_FS:
        raise Refused("The NAS only lets Lightcone Server read that folder. Give the share's user write access on the NAS, "
                      "or connect the share again under Storage without read-only.")
    if kind in NO_PERMS_FS:
        _, gid = ids()
        raise Refused(f"That disk is {kind} (NTFS/exFAT/FAT) and mounted without write access for Lightcone Server. "
                      f"Mount it with gid={gid},umask=002 (in /etc/fstab or its mount unit), then try again.")
    if not shutil.which("setfacl"):
        apt_install("acl")
    _, gid = ids()
    acl = ("setfacl", "-m", f"g:{gid}:rwx")
    p = run("find", path, "-type", "d", "-exec", *acl, "{}", "+", timeout=600, check=False)
    if p.returncode == 0 and parent:
        p = run(*acl, os.path.dirname(path), check=False)
    if p.returncode != 0:
        last = ((p.stderr or "").strip().splitlines() or ["setfacl failed"])[-1]
        raise Refused(f"its permissions couldn't be changed ({last.rsplit(': ', 1)[-1]}).")


def readable_by_lightcone_pass(path):
    return run("runuser", "-u", "lightcone", "--", "test", "-x", path, check=False).returncode == 0


def folders_list(_req):
    return {"folders": [{"path": f, "exists": os.path.isdir(f), "readable": os.path.isdir(f) and readable_by_lightcone(f)} for f in load_folders()],
            "roots": list(STACK_ROOTS)}


def folders_check(req):
    path = clean_path(req.get("path"))
    kind = fs_type(path)
    return {"path": path, "visible": visible(path), "readable": readable_by_lightcone(path), "fs": kind,
            "network": kind in NETWORK_FS, "acl": kind in ACL_FS}


def folders_add(req):
    path = clean_path(req.get("path"))
    restart = False
    if not visible(path):
        folders = [f for f in load_folders() if not under(path, f)]
        folders = [f for f in folders if not under(f, path)] + [path]
        write_folders_compose(sorted(folders))
        restart = True
    readable = readable_by_lightcone(path)
    if not readable and req.get("grant", True):
        readable = grant(path)
    if restart:
        recreate_later()
    return {"path": path, "restarting": restart, "readable": readable}


def folders_remove(req):
    path = os.path.normpath(str(req.get("path", "")))
    folders = load_folders()
    if path not in folders:
        raise Refused("That folder wasn't added.")
    write_folders_compose([f for f in folders if f != path])
    recreate_later()
    return {"path": path, "restarting": True}


def folders_grant(req):
    path = clean_path(req.get("path"))
    return {"path": path, "readable": grant(path)}


def folders_unlock(req):
    """Before a delete an admin confirmed: write access on that title's folders."""
    path = clean_path(req.get("path"))
    parent = bool(req.get("parent", False))
    if not visible(path) or path in STACK_ROOTS or parent and not visible(os.path.dirname(path)):
        raise Refused(f"{path} isn't inside a folder shared with Lightcone Server.")
    unlock(path, parent)
    return {"path": path}


# ------------------------------------------------------------------ updates

STACK_FILES = ("compose.yml", "compose.gpu.yml", "compose.nvidia.yml", "lightcone-host.py", "lightcone-server")

def update(req):
    version = str(req.get("version", ""))
    channel = "test" if req.get("channel") == "test" else "stable"
    if not VER.match(version):
        raise Refused("That isn't a version number.")
    base = f"https://github.com/{REPO}/releases/download/server-v{version}"

    def fetch(name, limit=1024 * 1024):
        try:
            with urllib.request.urlopen(f"{base}/{name}", timeout=60) as r:
                return r.read(limit)
        except Exception as e:  # noqa: BLE001 - any download failure is reported the same way
            raise Refused(f"Couldn't download version {version} ({name}): {e}")

    import hashlib
    sums = {}
    try:
        for line in fetch("SHA256SUMS").decode().splitlines():
            parts = line.split()
            if len(parts) == 2:
                sums[parts[1].lstrip("*")] = parts[0]
    except Refused:
        sums = None  # releases before 0.1.0-test.2 shipped compose.yml alone
    names = STACK_FILES if sums else ("compose.yml",)
    files = {}
    for name in names:
        if sums is not None and name not in sums:
            continue
        data = fetch(name)
        if sums is not None and hashlib.sha256(data).hexdigest() != sums[name]:
            raise Refused(f"{name} from version {version} didn't match its checksum; not installing it.")
        files[name] = data
    compose = files.get("compose.yml", b"").decode(errors="replace")
    if "lightcone-server" not in compose or "jellyfin" not in compose:
        raise Refused("The downloaded stack doesn't look right; not installing it.")
    for name, data in files.items():
        path = os.path.join(INSTALL, name)
        if os.path.exists(path):
            shutil.copy2(path, path + ".previous")
        with open(path + ".tmp", "wb") as f:
            f.write(data)
        os.chmod(path + ".tmp", 0o755 if name in ("lightcone-host.py", "lightcone-server") else 0o644)
        os.replace(path + ".tmp", path)
    env_path = os.path.join(INSTALL, ".env")
    if os.path.exists(env_path):
        shutil.copy2(env_path, env_path + ".previous")   # apply-update puts it back if the new version won't start
    env = read_env()
    env["LIGHTCONE_TAG"] = version
    env["LIGHTCONE_CHANNEL"] = channel
    write_env(env)
    # Pull and recreate outside this request: the companion asking is one of the containers replaced
    # (and the new lightcone-server installs itself and restarts this helper).
    # A unique unit name: a leftover or stuck "lightcone-update" unit made this fail silently before (test.6).
    # HOME is set because docker compose wants a config dir and systemd-run starts with an empty environment.
    unit = f"lightcone-update-{int(time.time())}"
    p = run("systemd-run", "--unit", unit, "--collect", "--quiet", "--setenv=HOME=/root",
            "--setenv=PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin",
            os.path.join(INSTALL, "lightcone-server"), "apply-update", check=False)
    if p.returncode != 0:
        if os.path.exists(env_path + ".previous"):
            shutil.copy2(env_path + ".previous", env_path)
        msg = (p.stderr or p.stdout or "").strip().splitlines()
        raise Refused("Couldn't start the update: " + (msg[-1] if msg else f"systemd-run failed ({p.returncode})"))
    return {"version": version, "unit": unit}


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


# ---------------- the home network (the companion's container can't hear multicast) ----------------

CAST_SERVICE = "_googlecast._tcp.local"
VIRTUAL_IF = re.compile(r"^(lo|docker|br-|veth|virbr|tailscale|wg|tun|tap|cni|flannel|podman)")


def lan_addresses():
    """The server's own IPv4 addresses on real networks: [{"address", "prefix"}]."""
    out = []
    for link in json.loads(run("ip", "-j", "-4", "addr", "show", "up", timeout=10).stdout or "[]"):
        if VIRTUAL_IF.match(link.get("ifname", "")):
            continue
        for a in link.get("addr_info", []):
            if a.get("scope") == "global" and a.get("local"):
                out.append({"address": a["local"], "prefix": a.get("prefixlen", 24)})
    return out


def cast_discover(_req):
    """Asks the network for Google Cast devices and passes the raw mDNS answers on; the companion reads them."""
    import base64
    import select
    group = ("224.0.0.251", 5353)
    addresses = lan_addresses()
    name = b"".join(bytes([len(p)]) + p.encode() for p in CAST_SERVICE.split(".")) + b"\0"
    head = b"\0\0\0\0\0\1\0\0\0\0\0\0"
    socks, asks = [], []
    for a in addresses:
        # Port of our own: devices answer it directly.
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            s.bind((a["address"], 0))
            s.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, socket.inet_aton(a["address"]))
            s.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, 255)
            socks.append(s)
            asks.append((s, head + name + b"\0\x0c\x80\x01"))
        except OSError:
            s.close()
    # The shared mDNS port: answers to the whole group, which firewalls such as ufw let through.
    m = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        m.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        m.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEPORT, 1)
        m.bind(("", 5353))
        for a in addresses:
            m.setsockopt(socket.IPPROTO_IP, socket.IP_ADD_MEMBERSHIP, socket.inet_aton(group[0]) + socket.inet_aton(a["address"]))
        m.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, 255)
        socks.append(m)
        asks.append((m, head + name + b"\0\x0c\0\x01"))
    except OSError:
        m.close()
    packets, seen = [], set()
    try:
        start = time.monotonic()
        asked = 0
        while time.monotonic() - start < 3 and len(packets) < 200:
            if asked < 2 and time.monotonic() - start >= asked * 0.8:
                asked += 1
                for s, q in asks:
                    try:
                        s.sendto(q, group)
                    except OSError:
                        pass
            for s in select.select(socks, [], [], 0.2)[0] if socks else []:
                try:
                    data, (sender, _port) = s.recvfrom(9000)
                except OSError:
                    continue
                if b"_googlecast" in data and data[2] & 0x80 and (sender, data) not in seen:
                    seen.add((sender, data))
                    packets.append({"from": sender, "data": base64.b64encode(data).decode()})
    finally:
        for s in socks:
            s.close()
    return {"addresses": addresses, "port": int(read_env().get("LIGHTCONE_PORT") or 8650), "packets": packets}


COMMANDS = {
    "cast.discover": cast_discover,
    "status": status,
    "mounts.list": mounts_list,
    "mounts.add": mounts_add,
    "mounts.remove": mounts_remove,
    "samba.status": samba_status,
    "samba.enable": samba_enable,
    "samba.disable": samba_disable,
    "folders.list": folders_list,
    "folders.check": folders_check,
    "folders.add": folders_add,
    "folders.remove": folders_remove,
    "folders.grant": folders_grant,
    "folders.unlock": folders_unlock,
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


def cli(args):
    """`lightcone-server add-folder|grant <path>` runs this as root."""
    try:
        if args[0] == "add-folder" and len(args) == 2:
            r = folders_add({"path": args[1]})
            print(f"Added {r['path']}." + (" Restarting the stack so it can see it." if r["restarting"] else "")
                  + ("" if r["readable"] else " Lightcone Server still can't read it; check its permissions."))
        elif args[0] == "remove-folder" and len(args) == 2:
            folders_remove({"path": args[1]})
            print("Removed. Restarting the stack.")
        elif args[0] == "grant" and len(args) == 2:
            r = folders_grant({"path": args[1]})
            print(f"Lightcone Server can {'now' if r['readable'] else 'still not'} read {r['path']}.")
        else:
            sys.exit("Usage: lightcone-host.py add-folder|remove-folder|grant <path>")
    except Refused as e:
        sys.exit(f"Error: {e}")


def main():
    if os.geteuid() != 0:
        sys.exit("lightcone-host must run as root (it's a systemd service).")
    if len(sys.argv) > 1:
        cli(sys.argv[1:])
        return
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
