# Reaching Lightcone Server from another home

A friend's Samsung TV is in a different home, and Tailscale doesn't run on Tizen. So the server
needs a **public HTTPS address**. Only one port is ever exposed: the Lightcone companion on
**8650**. Jellyfin (8096) stays inside the Docker network, and every request through the companion
needs a paired device.

There are two good ways to do this. Start with Funnel. Move to Caddy if your friend watches a lot
of high-bitrate films.

| | Tailscale Funnel | Caddy + your own domain |
| --- | --- | --- |
| Setup | One command | Domain or DDNS, router port forward, Caddy |
| Router changes | None | Forward TCP 80 + 443 to the server |
| Certificate | Automatic (`*.ts.net`) | Automatic (Let's Encrypt) |
| Throughput | Relayed through Tailscale, bandwidth-limited. Fine for 1080p, may stutter on 4K remuxes | Your full upload speed |
| Your home IP visible | No | Yes (DNS points at it) |

Avoid **Cloudflare Tunnel** for this. Its terms don't allow serving video through the free plan,
and accounts that do can get limited.

---

## Option A: Tailscale Funnel (recommended start)

You already run Tailscale on the server, so this is a single command on the server:

```bash
sudo tailscale funnel --bg 8650
```

- The first time, it prints a link to enable **HTTPS certificates** and **Funnel** for your
  tailnet. Open it, approve, and run the command again.
- It prints your public address, for example `https://lumen.tail1234.ts.net`. That is the address
  your friend types on the TV (just `lumen.tail1234.ts.net`).
- It survives reboots (`--bg`). Check it with `tailscale funnel status`, and turn it off with
  `sudo tailscale funnel --https=443 off`.
- Your own Tailscale devices keep working exactly as before.

**Bake the address in (optional):** set the repository variable `TIZEN_SERVER` to
`lumen.tail1234.ts.net` (GitHub → Settings → Secrets and variables → Actions → Variables), then
ship a TV build. The app then opens straight to your server with no typing. Your friend can still
change it.

## Option B: Caddy reverse proxy with your own domain

Use this when Funnel's bandwidth isn't enough, for example for 4K HEVC remuxes at 40+ Mbit/s.

1. **A name for your home IP.** Either a domain you own (an `A` record to your public IP) or free
   dynamic DNS such as DuckDNS (`lightcone-yourname.duckdns.org`) with its updater running.
2. **Router:** forward TCP **443** and **80** to the server (`192.168.0.111`). Port 80 is only for
   the certificate check. If your ISP uses CGNAT (no public IPv4), this option won't work, so stay
   on Funnel.
3. **Caddy** on the server (`sudo apt install caddy`), `/etc/caddy/Caddyfile`:

   ```caddy
   lightcone-yourname.duckdns.org {
       encode zstd gzip
       reverse_proxy 127.0.0.1:8650 {
           # Stream video as it arrives instead of buffering it
           flush_interval -1
       }
   }
   ```

   Then run `sudo systemctl reload caddy`. Caddy gets and renews the certificate by itself.
4. Your friend types `lightcone-yourname.duckdns.org` on the TV.

Don't forward 8650 itself or Jellyfin's 8096 to the internet. Only Caddy's 443 should be open.

---

## Security checklist

What's already in place:

- **Pairing:** a new device needs a 6-digit code (15 minutes, single use) or a user name and
  password. Five wrong codes lock pairing for a minute. Five wrong passwords lock that user name
  for a minute.
- **The device holds no secrets** except an HttpOnly pairing token. Media-server URLs and tokens
  never leave the server.
- **Admin actions** need an Owner/Admin account. The server's admin key (`lightcone-server pair`)
  only works on the server itself.
- The TV app only talks to the address it was given, plus GitHub once every 12 hours to check for a
  new TV app.

What you should do before opening it up:

1. **Give your friend their own account.** In Settings → People, add a **Member** (or **Kids**)
   account. Don't share yours. New accounts may upload by default. Turn that off unless you want uploads from them.
2. **Put a PIN on your own profiles.** Every paired device sees all profiles in *Who's watching?*.
   A profile without a PIN can be opened from your friend's TV. Admin profiles without a PIN ask
   for the password instead.
3. **Use strong passwords** (a long passphrase) for every account that can sign in. The server is
   now reachable by anyone who knows the address.
4. **Pair the TV, don't hand out passwords.** Make a pairing code (Settings → Devices → **New pairing code**,
   or `lightcone-server pair`) and read it to your friend. It expires in 15 minutes.
5. **Remove devices you don't recognise** in Settings → Devices (**Unpair**). That signs the device
   out at once.
6. **Keep the server updated.** Auto-updates in Settings → Updates are the easy way.
7. If you ever stop sharing: `sudo tailscale funnel --https=443 off` (or remove the router forward).

## Bandwidth

What the friend's TV needs from your upload:

| What plays | Roughly |
| --- | --- |
| 1080p H.264/HEVC film, video untouched | 5–15 Mbit/s |
| 4K HEVC (streaming-service quality) | 15–25 Mbit/s |
| 4K Blu-ray remux | 40–80 Mbit/s |
| Converted by the server (files the TV can't play) | up to 12 Mbit/s |

The Samsung TV plays H.264, HEVC (including HDR10) and usually AV1 (2020+) itself, with AAC, AC3
and E-AC3 sound. MKV and MP4 both work. The server converts only what the TV can't take, such as DTS
and TrueHD audio on newer TVs. Video is copied untouched
whenever possible, which keeps the i5-8500T's load low.
