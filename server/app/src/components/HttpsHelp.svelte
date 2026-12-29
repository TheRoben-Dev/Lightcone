<script lang="ts">
  // How to get this server an https address with Tailscale, also when Tailscale runs in Docker.
  const port = location.port || '8650';
  // Inside a container without host networking, localhost is the container, so the server's own
  // address goes in the command. Known when this page was opened with it.
  const host = /^(192\.168|10\.\d+|172\.(1[6-9]|2\d|3[01]))\.\d+\.\d+$/.test(location.hostname) ? location.hostname : 'SERVER-IP';
  const exec = 'sudo docker exec tailscale tailscale serve --bg';
</script>

<div class="https dim">
  <p>Run this on the server:</p>
  <code translate="no">sudo tailscale serve --bg {port}</code>
  <details>
    <summary>Tailscale runs in Docker?</summary>
    <p>If its container uses host networking:</p>
    <code translate="no">{exec} {port}</code>
    <p>If it doesn’t, use the server’s own address on your network:</p>
    <code translate="no">{exec} http://{host}:{port}</code>
    <p>The first “tailscale” is the container’s name; “sudo docker ps” shows yours. The second command needs Tailscale 1.92 or newer. If Tailscale refuses it, set “network_mode: host” on the container and use the first one.</p>
  </details>
  <p>Then open the https address it shows and sign in there. On iPhone and iPad, add Lightcone to your Home Screen again from that address.</p>
</div>

<style>
  .https { font-size: 13.5px; font-weight: 400; line-height: 1.45; }
  p { margin: 8px 0 6px; }
  p:first-child { margin-top: 0; }
  p:last-child { margin-bottom: 0; }
  code {
    display: block;
    width: fit-content;
    max-width: 100%;
    overflow-wrap: anywhere;
    padding: 7px 10px;
    border-radius: 7px;
    background: var(--panel-hi);
    color: var(--text);
    font: 12.5px/1.45 ui-monospace, Menlo, monospace;
    user-select: all;
    -webkit-user-select: all;
  }
  summary { min-height: 40px; display: flex; align-items: center; color: var(--accent-text); font-weight: 600; cursor: pointer; }
</style>
