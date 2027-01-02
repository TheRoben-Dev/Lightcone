<script lang="ts">
  // The server at a glance: is everything up, what's playing, what Jellyfin is busy with, disk
  // space, and hardware transcoding.
  import { appear, fold } from '../../lib/motion';
  import { locale } from '../../lib/i18n.svelte';
  import { onDestroy } from 'svelte';
  import { get, post, del } from '../../lib/api';
  import { app } from '../../lib/store.svelte';
  import { fmtBytes } from '../../lib/uploads.svelte';
  import Icon from '../Icon.svelte';
  import Choice from '../Choice.svelte';
  import Transcoding from '../Transcoding.svelte';
  import Sheet from '../Sheet.svelte';
  import SubtitleSetup from '../SubtitleSetup.svelte';
  import GifSetup from '../GifSetup.svelte';
  import TmdbSetup from '../TmdbSetup.svelte';

  type Health = {
    companion: { version: string; install: string; accounts: number; devices: number };
    jellyfin: { restarting: boolean; restartError?: string | null; state: string; error?: string | null; system?: { version: string; os?: string | null; restartPending: boolean } | null; tasks?: { key: string; name: string; state: string; progress?: number | null; lastEnded?: string | null; lastStatus?: string | null }[] | null; sessions?: { user?: string; device?: string; title?: string; transcoding: boolean; hardware?: string | null }[] | null };
    transcoding: { hwAccel: string; gpu?: string | null };
    disks: { path: string; total: number; free: number; network: boolean; uses: string[]; online: boolean }[];
    helper?: { error?: string; helper?: string; tag?: string; channel?: string } | null;
    inbox: { dir: string; waiting: number; review: number };
  };
  type ServerInfo = { language: string; country: string; hwAccel: string; detected: string; gpu?: string | null; helper: boolean };

  // Who is watching: the stats API merges Jellyfin's sessions with Lightcone's own browser/TV streams.
  type Playing = {
    id: string;
    state: string;
    user: { name: string };
    device: { name: string; client: string };
    item: { display: string };
    progress?: number | null;
    playMethod: string;
    transcode?: { by: string; hardware?: string | null; videoDirect: boolean; audioDirect: boolean } | null;
    media: { resolution?: string | null };
  };
  type MonitorKey = { id: string; name: string; prefix: string; created: string; createdBy: string; lastUsed?: string | null; lastAddress?: string | null };

  let h = $state<Health | null>(null);
  let info = $state<ServerInfo | null>(null);
  let playing = $state<Playing[]>([]);
  let keys = $state<MonitorKey[]>([]);
  async function load() {
    try {
      const [health, s] = await Promise.all([get<Health>('/api/admin/health'), get<{ sessions: Playing[] }>('/api/stats/sessions')]);
      h = health;
      playing = s.sessions;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  const up = $derived(!!h?.jellyfin.system && !h.jellyfin.restarting);

  // ---- restarting Jellyfin alone
  let asking = $state(false);
  let wasRestarting = false;
  $effect(() => {
    if (!h) return;
    if (wasRestarting && !h.jellyfin.restarting) {
      if (h.jellyfin.restartError) app.notify(h.jellyfin.restartError, 'error');
      else app.notify('Jellyfin is back.', 'good');
    }
    wasRestarting = h.jellyfin.restarting;
  });
  async function restart() {
    const busy = h?.jellyfin.tasks?.filter((t) => t.state !== 'Idle').length;
    const warn = [
      playing.length ? `It stops what ${playing.length === 1 ? '1 person is' : `${playing.length} people are`} watching now.` : 'Nobody is watching right now.',
      busy ? 'Tasks that are running stop too.' : '',
    ].filter(Boolean).join(' ');
    if (!confirm(`Restart Jellyfin? It’s away for up to a minute. ${warn}`)) return;
    asking = true;
    try {
      await post('/api/admin/jellyfin/restart');
      if (h) h.jellyfin.restarting = true;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      asking = false;
    }
  }
  const loadKeys = async () => (keys = await get<MonitorKey[]>('/api/admin/monitor-tokens'));
  loadKeys();

  function how(s: Playing) {
    if (s.playMethod === 'directplay') return 'direct';
    if (s.playMethod === 'directstream') return s.transcode && !s.transcode.audioDirect ? 'video direct, audio converted' : 'repackaged, video direct';
    const where = s.transcode?.hardware ? s.transcode.hardware.toUpperCase() : 'CPU';
    return `converting (${where})`;
  }

  // ---- monitor keys (read-only API keys for Nightgrid and other dashboards)
  let keyForm = $state<{ name: string; token?: string } | null>(null);
  let keyBusy = $state(false);
  async function makeKey(e: Event) {
    e.preventDefault();
    if (!keyForm) return;
    keyBusy = true;
    try {
      const r = await post<{ token: string }>('/api/admin/monitor-tokens', { name: keyForm.name.trim() || 'Monitor' });
      keyForm = { ...keyForm, token: r.token };
      loadKeys();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      keyBusy = false;
    }
  }
  async function copyKey() {
    if (!keyForm?.token) return;
    try {
      await navigator.clipboard.writeText(keyForm.token);
      app.notify('Key copied', 'good');
    } catch {
      app.notify('Copy didn’t work here: select the key and copy it by hand.', 'error');
    }
  }
  async function revokeKey(k: MonitorKey) {
    if (!confirm(`Revoke “${k.name}”? Anything using this key stops getting server stats.`)) return;
    try {
      await del(`/api/admin/monitor-tokens/${k.id}`);
      loadKeys();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }
  const when = (d?: string | null) => (d ? new Date(d).toLocaleString(locale(), { dateStyle: 'medium', timeStyle: 'short' }) : 'never');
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
    <div transition:fold class="group panel">
      <div class="srow">
        <span class="ico" class:ok={up}><Icon name={up ? 'check' : 'refresh'} size={18} /></span>
        <span class="stext" role="status">
          <span>{h.jellyfin.restarting ? 'Jellyfin is restarting…' : up ? 'Jellyfin is running' : h.jellyfin.state === 'starting' || /503/.test(h.jellyfin.error ?? '') ? 'Jellyfin is starting…' : 'Jellyfin isn’t answering'}</span>
          <span class="dim small wrap">{h.jellyfin.restarting ? 'Usually back within a minute. Nothing plays until then.' : up ? `The media server underneath, version ${h.jellyfin.system?.version}${h.jellyfin.system?.restartPending ? ' · it wants a restart' : ''}` : (h.jellyfin.restartError ?? h.jellyfin.error ?? 'The media server underneath')}</span>
        </span>
        <button class="btn ghost small" onclick={() => app.navigate('/settings/logs')}>Log</button>
        <button class="btn ghost small" disabled={h.jellyfin.restarting || asking} onclick={restart}>Restart</button>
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
        <button transition:fold class="srow" onclick={() => app.navigate('/add')}>
          <span class="ico"><Icon name="inbox" size={18} /></span>
          <span class="stext"><span>Inbox</span><span class="dim small">{h.inbox.waiting} sorting · {h.inbox.review} waiting for you</span></span>
          <Icon name="forward" size={16} />
        </button>
      {/if}
    </div>

    <h3 transition:fold>Now playing</h3>
    <div transition:fold class="group panel">
      {#each playing as s (s.id)}
        <div transition:fold class="srow">
          <span class="ico"><Icon name={s.state === 'paused' ? 'pause' : 'play'} size={16} /></span>
          <span class="stext">
            <span>{s.item.display}</span>
            {#if s.progress != null}<span transition:fold class="meter"><i style="width: {s.progress}%"></i></span>{/if}
            <span class="dim small">{s.user.name} on {s.device.name} · {s.media.resolution ? `${s.media.resolution} · ` : ''}{how(s)}</span>
          </span>
        </div>
      {:else}
        <p in:appear class="dim small pad">Nobody is watching right now.</p>
      {/each}
    </div>

    {#if h.jellyfin.tasks?.some((t) => t.state !== 'Idle')}
      <h3 transition:fold>Busy with</h3>
      <div transition:fold class="group panel">
        {#each h.jellyfin.tasks.filter((t) => t.state !== 'Idle') as t (t.key)}
          <div transition:fold class="srow">
            <span class="ico"><Icon name="refresh" size={18} /></span>
            <span class="stext"><span translate="no">{t.name}</span><span class="meter"><i style="width: {t.progress ?? 0}%"></i></span></span>
          </div>
        {/each}
        <button class="srow" onclick={() => app.navigate('/settings/tasks')}><span class="stext"><span class="dim">All background tasks</span></span><Icon name="forward" size={16} /></button>
      </div>
    {/if}

    <h3 transition:fold>Storage</h3>
    <div transition:fold class="group panel">
      {#each h.disks as d (d.path)}
        <div transition:fold class="srow">
          <span class="ico"><Icon name={d.network ? 'wifi' : 'disk'} size={18} /></span>
          <span class="stext">
            <span translate="no">{d.path}</span>
            {#if d.online}<span class="meter"><i style="width: {Math.round(((d.total - d.free) / Math.max(1, d.total)) * 100)}%"></i></span>{/if}
            <span class="dim small">{d.online ? `${fmtBytes(d.free)} free of ${fmtBytes(d.total)}` : 'Not connected right now. Is the NAS or disk on?'}{#if d.uses.length}{` · ${d.uses.join(', ')}`}{/if}</span>
          </span>
        </div>
      {/each}
    </div>
  {/if}

  <TmdbSetup />
  <SubtitleSetup />
  <GifSetup />

  <h3>Monitoring</h3>
  <div class="group panel">
    {#each keys as k (k.id)}
      <div transition:fold class="srow">
        <span class="ico"><Icon name="lock" size={18} /></span>
        <span class="stext"><span>{k.name} <span class="dim mono">{k.prefix}…</span></span><span class="dim small">Made by {k.createdBy} · last used {when(k.lastUsed)}{k.lastAddress ? ` from ${k.lastAddress}` : ''}</span></span>
        <button class="btn ghost small" onclick={() => revokeKey(k)} aria-label="Revoke {k.name}"><Icon name="trash" size={16} /></button>
      </div>
    {/each}
    <button class="srow" onclick={() => (keyForm = { name: '' })}><span class="ico"><Icon name="plus" size={18} /></span><span class="stext"><span>New monitor key</span></span></button>
  </div>
  <p class="dim small note">A monitor key lets a dashboard such as Nightgrid read who is watching, library counts and server health (GET /api/stats). It can’t play, change anything or see anyone’s password.</p>

  <Sheet open={!!keyForm} onclose={() => (keyForm = null)} title="New monitor key">
    {#if keyForm}
      {#if keyForm.token}
        <div in:appear class="sp sheet">
          <p class="small">Copy this key now: it isn’t shown again.</p>
          <input class="input mono" readonly value={keyForm.token} onfocus={(e) => (e.currentTarget as HTMLInputElement).select()} />
          <div class="btns">
            <button class="btn primary" onclick={copyKey}>Copy key</button>
            <button class="btn ghost" onclick={() => (keyForm = null)}>Done</button>
          </div>
        </div>
      {:else}
        <form in:appear class="sp sheet" onsubmit={makeKey}>
          <label class="field"><span class="dim">Name</span><input class="input" bind:value={keyForm.name} maxlength="60" placeholder="Nightgrid" /></label>
          <div class="btns"><button class="btn primary" disabled={keyBusy}>Make key</button></div>
        </form>
      {/if}
    {/if}
  </Sheet>

  {#if info}
    <h3 transition:fold>Transcoding</h3>
    <div transition:fold class="group panel">
      <Choice
        label="Hardware transcoding"
        hint={info.gpu ? `Found ${info.gpu}. Converting files a device can’t play uses the GPU instead of the CPU.` : 'No usable GPU was found when the server was installed.'}
        value={info.hwAccel}
        options={hwOptions}
        onchange={setHw}
      />
      <Transcoding hardware={info.hwAccel} />
    </div>
    <p transition:fold class="dim small note">Metadata comes from TMDB in {info.language.toUpperCase()}-{info.country}. Change it by running the installer again on the server.</p>
  {/if}
</div>

<style>
  .wrap { white-space: normal; line-height: 1.4; }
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
  .mono {
    font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
    font-size: 0.85em;
  }
</style>
