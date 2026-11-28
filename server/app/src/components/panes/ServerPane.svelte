<script lang="ts">
  // The server at a glance: is everything up, what's playing, what Jellyfin is busy with, disk
  // space, and hardware transcoding.
  import { onDestroy } from 'svelte';
  import { get, post } from '../../lib/api';
  import { app } from '../../lib/store.svelte';
  import { fmtBytes } from '../../lib/uploads.svelte';
  import Icon from '../Icon.svelte';
  import Choice from '../Choice.svelte';

  type Health = {
    companion: { version: string; install: string; accounts: number; devices: number };
    jellyfin: { state: string; error?: string | null; system?: { version: string; os?: string | null; restartPending: boolean } | null; tasks?: { key: string; name: string; state: string; progress?: number | null; lastEnded?: string | null; lastStatus?: string | null }[] | null; sessions?: { user?: string; device?: string; title?: string; transcoding: boolean; hardware?: string | null }[] | null };
    transcoding: { hwAccel: string; gpu?: string | null };
    disks: { path: string; total: number; free: number; network: boolean }[];
    helper?: { error?: string; helper?: string; tag?: string; channel?: string } | null;
    inbox: { dir: string; waiting: number; review: number };
  };
  type ServerInfo = { language: string; country: string; hwAccel: string; detected: string; gpu?: string | null; helper: boolean };

  let h = $state<Health | null>(null);
  let info = $state<ServerInfo | null>(null);
  async function load() {
    try {
      h = await get<Health>('/api/admin/health');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  load();
  get<ServerInfo>('/api/admin/server').then((i) => (info = i));
  const timer = setInterval(load, 5000);
  onDestroy(() => clearInterval(timer));

  const hwName: Record<string, string> = { qsv: 'Intel Quick Sync', vaapi: 'VA-API (Intel/AMD)', nvenc: 'NVIDIA NVENC', none: 'Off (CPU)' };
  async function setHw(v: string) {
    try {
      await post('/api/admin/hwaccel', { value: v });
      info = info && { ...info, hwAccel: v };
      app.notify(`Hardware transcoding: ${hwName[v]}`, 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  const hwOptions = $derived(
    [...new Set(['none', info?.detected ?? 'none'])].map((v) => ({ value: v, label: hwName[v] ?? v })),
  );
</script>

<div class="sp">
  {#if h}
    <div class="group panel">
      <div class="srow">
        <span class="ico" class:ok={h.jellyfin.state === 'ready'}><Icon name={h.jellyfin.state === 'ready' ? 'check' : 'refresh'} size={18} /></span>
        <span class="stext">
          <span>Library engine {h.jellyfin.state === 'ready' ? 'running' : h.jellyfin.state}</span>
          <span class="dim small">Jellyfin {h.jellyfin.system?.version ?? ''}{h.jellyfin.error ? ` · ${h.jellyfin.error}` : ''}{h.jellyfin.system?.restartPending ? ' · restart pending' : ''}</span>
        </span>
      </div>
      <div class="srow">
        <span class="ico ok"><Icon name="server" size={18} /></span>
        <span class="stext"><span>Lightcone Server {h.companion.version}</span><span class="dim small">{h.companion.accounts} {h.companion.accounts === 1 ? 'account' : 'accounts'} · {h.companion.devices} paired {h.companion.devices === 1 ? 'device' : 'devices'}</span></span>
      </div>
      <div class="srow">
        <span class="ico" class:ok={!!h.helper && !h.helper.error}><Icon name="wand" size={18} /></span>
        <span class="stext"><span>Host helper</span><span class="dim small">{!h.helper ? 'Not installed (NAS shares, the Inbox share and one-tap updates need it)' : h.helper.error ?? `Running · ${h.helper.channel ?? 'stable'} channel`}</span></span>
      </div>
      {#if h.inbox.waiting || h.inbox.review}
        <button class="srow" onclick={() => app.navigate('/add')}>
          <span class="ico"><Icon name="inbox" size={18} /></span>
          <span class="stext"><span>Inbox</span><span class="dim small">{h.inbox.waiting} sorting · {h.inbox.review} waiting for you</span></span>
          <Icon name="forward" size={16} />
        </button>
      {/if}
    </div>

    <h3>Now playing</h3>
    <div class="group panel">
      {#each h.jellyfin.sessions ?? [] as s}
        <div class="srow">
          <span class="ico"><Icon name="play" size={16} /></span>
          <span class="stext"><span>{s.title}</span><span class="dim small">{s.user} on {s.device} · {s.transcoding ? `converting${s.hardware && s.hardware !== 'none' ? ` (${s.hardware})` : ' (CPU)'}` : 'direct'}</span></span>
        </div>
      {:else}
        <p class="dim small pad">Nothing through the app right now. (Browsers play through Lightcone directly.)</p>
      {/each}
    </div>

    {#if h.jellyfin.tasks?.some((t) => t.state !== 'Idle')}
      <h3>Busy with</h3>
      <div class="group panel">
        {#each h.jellyfin.tasks.filter((t) => t.state !== 'Idle') as t (t.key)}
          <div class="srow">
            <span class="ico"><Icon name="refresh" size={18} /></span>
            <span class="stext"><span>{t.name}</span><span class="meter"><i style="width: {t.progress ?? 0}%"></i></span></span>
          </div>
        {/each}
      </div>
    {/if}

    <h3>Storage</h3>
    <div class="group panel">
      {#each h.disks as d (d.path)}
        <div class="srow">
          <span class="ico"><Icon name={d.network ? 'wifi' : 'disk'} size={18} /></span>
          <span class="stext">
            <span>{d.path}</span>
            <span class="meter"><i style="width: {Math.round(((d.total - d.free) / Math.max(1, d.total)) * 100)}%"></i></span>
            <span class="dim small">{fmtBytes(d.free)} free of {fmtBytes(d.total)}</span>
          </span>
        </div>
      {/each}
    </div>
  {/if}

  {#if info}
    <h3>Transcoding</h3>
    <div class="group panel">
      <Choice
        label="Hardware transcoding"
        hint={info.gpu ? `Found ${info.gpu}. Converting files a device can’t play uses the GPU instead of the CPU.` : 'No usable GPU was found when the server was installed.'}
        value={info.hwAccel}
        options={hwOptions}
        onchange={setHw}
      />
    </div>
    <p class="dim small note">Metadata comes from TMDB in {info.language.toUpperCase()}-{info.country}. Change it by running the installer again on the server.</p>
  {/if}
</div>

<style>
  .ico.ok {
    color: var(--good, #3fbf8a);
  }
  .pad {
    padding: 14px 16px;
    margin: 0;
  }
  .note {
    margin: 0 4px;
    line-height: 1.45;
  }
  .meter {
    margin: 4px 0 2px;
  }
</style>
