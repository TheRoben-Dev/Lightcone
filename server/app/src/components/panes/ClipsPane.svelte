<script lang="ts">
  // Game clips: connecting Savefile (anyone who may share), and for admins the switch, folder and limits.
  import { appear, fold } from '../../lib/motion';
  import { onDestroy } from 'svelte';
  import { tv } from '../../lib/tv';
  import { app } from '../../lib/store.svelte';
  import { clipsApi, clipView, copyText, countOf, ago, type ClipAdmin, type ClipKey } from '../../lib/clips.svelte';
  import { fmtBytes } from '../../lib/uploads.svelte';
  import Icon from '../Icon.svelte';
  import Toggle from '../Toggle.svelte';
  import Choice from '../Choice.svelte';
  import FolderPicker from '../FolderPicker.svelte';
  import Sheet from '../Sheet.svelte';

  let a = $state<ClipAdmin | null>(null);
  let keys = $state<ClipKey[]>([]);
  let code = $state<{ code: string; until: number; known: number } | null>(null);
  let connected = $state('');
  let choosing = $state(false);
  let picking = $state(false);
  let busy = $state(false);
  const fail = (e: unknown) => app.notify((e as Error).message, 'error');

  const loadKeys = async () => (keys = await clipsApi.keys());
  if (app.isAdmin) clipsApi.admin().then((x) => (a = x)).catch(fail);
  loadKeys().catch(fail);

  async function save(b: { enabled: boolean; folder?: string | null; maxBytes?: number }) {
    busy = true;
    try {
      a = await clipsApi.save(b);
      app.clips = a.enabled;
      clipView.all = null;
      return true;
    } catch (e) {
      fail(e);
      return false;
    } finally {
      busy = false;
    }
  }
  function flip(on: boolean) {
    if (on && !a?.folder) choosing = true;
    else save({ enabled: on });
  }
  async function useFolder(folder: string) {
    picking = false;
    if (await save({ enabled: true, folder })) {
      choosing = false;
    }
  }

  async function connect() {
    try {
      const r = await clipsApi.code();
      connected = '';
      code = { code: r.code, until: Date.now() + r.minutes * 60000, known: Math.max(0, ...keys.map((k) => Date.parse(k.created))) };
    } catch (e) {
      fail(e);
    }
  }
  // While the code is showing, watch for Savefile using it.
  const timer = setInterval(async () => {
    if (!code) return;
    if (Date.now() > code.until) return void (code = null);
    await loadKeys().catch(() => {});
    const fresh = keys.find((k) => Date.parse(k.created) > code!.known && k.account === app.account?.name);
    if (fresh) {
      connected = `${fresh.app} on ${fresh.device} is connected.`;
      code = null;
    }
  }, 2500);
  onDestroy(() => clearInterval(timer));

  async function revoke(k: ClipKey) {
    if (!confirm(`Disconnect ${k.app} on ${k.device}? It can’t send anything more. What it already sent stays.`)) return;
    try {
      await clipsApi.revoke(k.id);
      loadKeys();
    } catch (e) {
      fail(e);
    }
  }
  async function copyAddress() {
    app.notify((await copyText(location.origin)) ? 'Address copied' : location.origin, 'good');
  }
  const limits = [1, 2, 4, 8, 16, 32, 64].map((g) => ({ value: g * 2 ** 30, label: `${g} GB` }));
</script>

<div class="sp">
  {#if app.isAdmin}
    {#if a}
      <div in:appear class="group panel">
        <Toggle label="Game clips" hint="A Clips page shared with everyone on this server, apart from movies and shows." checked={a.enabled} onchange={flip} />
        {#if a.folder}
          <button transition:fold class="srow" onclick={() => (choosing = true)}>
            <span class="ico"><Icon name="folder" size={18} /></span>
            <span class="stext"><span>{a.folder}</span><span class="dim small">{a.online ? `${countOf(a.count, a.shots)} · ${fmtBytes(a.used)} used${a.free != null ? ` · ${fmtBytes(a.free)} free` : ''}` : 'This drive isn’t connected right now'}</span></span>
            <Icon name="forward" size={16} />
          </button>
          {#if a.older && a.online}<p transition:fold class="dim small older">{a.older === 1 ? 'Making 1 older clip smaller in the background.' : `Making ${a.older} older clips smaller in the background.`}</p>{/if}
          <Choice label="Largest clip" value={a.maxBytes} options={limits} onchange={(x) => save({ enabled: a!.enabled, maxBytes: x })} />
        {/if}
      </div>
      {#if a.systemDisk}<p transition:fold class="warn small note">This folder is on the server’s system disk. If clips fill it, the server stops working. Pick another drive if you have one.</p>{/if}
    {:else}
      <div class="skeleton ph"></div>
    {/if}
  {/if}

  {#if app.clips && app.account}
    <h3 transition:fold>Connect Savefile</h3>
    <div transition:fold class="group panel padded">
      {#if code}
        <p in:appear>In Savefile, open Settings › Lightcone and enter:</p>
        <button in:appear class="addr" onclick={copyAddress} title="Copy"><span class="dim small">Server address</span><code>{location.origin}</code></button>
        <span in:appear class="bigcode" aria-label="Code {code.code}">{code.code}</span>
        <p in:appear class="dim small">The code works once, for 15 minutes. What you send from there is shared as {app.account.name}.</p>
        <button in:appear class="btn ghost small" onclick={() => (code = null)}>Cancel</button>
      {:else}
        {#if connected}<p transition:fold class="ok"><Icon name="check" size={18} />{connected}</p>{/if}
        <p in:appear class="dim">Send clips and screenshots from Savefile straight to Lightcone. Each computer connects once.</p>
        <button in:appear class="btn primary" onclick={connect}>Get a code</button>
      {/if}
    </div>
  {/if}

  {#if app.clips && !tv.on}
    <div class="group panel"><Toggle label="Play clips while scrolling" hint="In Social, the clip in the middle of the screen plays without sound." checked={clipView.autoplay} onchange={(x) => clipView.setAutoplay(x)} /></div>
  {/if}

  {#if keys.length}
    <h3 transition:fold>Connected apps</h3>
    <div transition:fold class="group panel">
      {#each keys as k (k.id)}
        <div transition:fold class="srow">
          <span class="ico"><Icon name="gamepad" size={18} /></span>
          <span class="stext"><span>{k.app} on {k.device}</span><span class="dim small">{#if k.account}<span translate="no">{k.account}</span>{:else}<span>Removed account</span>{/if} · <span translate="no">{countOf(k.sent, k.shots)}</span> · {#if k.lastUsed}<span>last used</span> <span>{ago(k.lastUsed)}</span>{:else}<span>not used yet</span>{/if}</span></span>
          <button class="btn ghost small" onclick={() => revoke(k)} aria-label="Disconnect {k.app} on {k.device}"><Icon name="trash" size={16} /></button>
        </div>
      {/each}
    </div>
  {/if}
</div>

<Sheet open={choosing && !picking} onclose={() => (choosing = false)} title="Where should clips be stored?">
  <div class="sp">
    {#if a?.suggestions.length}
      <div transition:fold class="group panel">
        {#each a.suggestions as s (s.path)}
          <button transition:fold class="srow" disabled={busy} onclick={() => useFolder(s.path)}>
            <span class="ico"><Icon name={s.network ? 'wifi' : 'disk'} size={18} /></span>
            <span class="stext"><span>{s.path}</span><span class="dim small">{s.free != null ? `${fmtBytes(s.free)} free` : 'Free space unknown'}{s.path === a.folder ? ' · in use' : ''}</span></span>
          </button>
        {/each}
      </div>
    {/if}
    <button class="btn" onclick={() => (picking = true)}><Icon name="folder" size={18} />Choose another folder</button>
    <p class="dim small">{a?.folder ? 'Clips already shared stay where they are. New ones go to the new folder.' : 'Clips need a folder of their own, outside your movie and show folders.'}</p>
  </div>
</Sheet>
<FolderPicker open={picking} title="Folder for clips" onpick={useFolder} onclose={() => (picking = false)} />

<style>
  .older { padding: 10px 16px; }
  .ph { height: 62px; border-radius: var(--radius); margin-bottom: 16px; }
  .note { margin: -6px 4px 16px; line-height: 1.45; }
  .warn { color: #e8a33d; }
  .ok { display: flex; align-items: center; gap: 8px; font-weight: 600; }
  .addr { display: grid; gap: 4px; text-align: left; justify-items: start; }
  .addr code { font-size: 15px; padding: 5px 9px; }
</style>
