<script lang="ts">
  // Room lights for Lights down (desktop LightsPages): link a system once, on the server, and
  // choose its rooms. Hue, Dirigera and Nanoleaf pair with a button on the device, Home Assistant
  // with a token, LIFX, WiZ and Govee are found on the network. The server dims them for every device.
  import { appear, fold } from '../lib/motion';
  import { api, type LightsState, type LightTarget } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  let ls = $state<LightsState | null>(null);
  let sheet = $state<'' | 'provider' | 'pair' | 'rooms'>('');
  let provider = $state<LightsState['providers'][number] | null>(null);
  let found = $state<{ provider: string; address: string; name: string; id?: string | null }[]>([]);
  let searching = $state(false);
  let address = $state('');
  let token = $state('');
  let status = $state('');
  let busy = $state(false);
  let roomsFor = $state('');
  let targets = $state<LightTarget[]>([]);
  let chosen = $state<string[]>([]);
  let testing = $state('');
  let pairTimer = 0;

  async function load() {
    try {
      ls = await api.lights();
    } catch {
      ls = null;
    }
  }
  $effect(() => {
    load();
    return () => clearTimeout(pairTimer);
  });

  async function pick(p: LightsState['providers'][number]) {
    provider = p;
    found = [];
    address = '';
    token = '';
    status = '';
    sheet = 'pair';
    if (p.pairing === 'token') return;
    searching = true;
    try {
      found = await api.lightsDiscover(p.id);
      if (found.length === 1) address = found[0].address;
    } catch {
      found = [];
    } finally {
      searching = false;
    }
  }

  async function pair(attempt = 0) {
    if (!provider || !address.trim()) return;
    busy = true;
    clearTimeout(pairTimer);
    const dev = found.find((f) => f.address === address);
    try {
      const r = await api.lightsPair({ provider: provider.id, address: address.trim(), name: dev?.name, deviceId: dev?.id, token: token || undefined });
      if (r.status === 'pending') {
        // Waiting for the button: keep asking for 30 seconds.
        status = r.message || provider.pairHint;
        if (attempt < 15) pairTimer = window.setTimeout(() => pair(attempt + 1), 2000);
        else {
          status = 'No button press seen. Press it, then try again.';
          busy = false;
        }
        return;
      }
      busy = false;
      await load();
      if (r.key) openRooms(r.key, r.targets ?? []);
    } catch (e) {
      busy = false;
      status = (e as Error).message;
    }
  }

  async function openRooms(key: string, known: LightTarget[] = []) {
    roomsFor = key;
    targets = known;
    chosen = ls?.links.find((l) => l.key === key)?.targets ?? [];
    sheet = 'rooms';
    if (!known.length) {
      try {
        const r = await api.lightsTargets(key);
        targets = r.targets;
        chosen = r.chosen;
      } catch (e) {
        app.notify((e as Error).message, 'error');
      }
    }
  }

  async function saveRooms() {
    await api.setLightsTargets(roomsFor, chosen);
    sheet = '';
    load();
  }

  async function test(key: string) {
    testing = key;
    try {
      await api.testLights(key);
      app.notify('The lights dipped and came back. All set.', 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      testing = '';
    }
  }

  async function unlink(key: string) {
    await api.unlinkLights(key);
    load();
  }

  const kindLabel = (k: string) => ({ room: 'Room', zone: 'Zone', light: 'Light', group: 'Group', area: 'Area' })[k] ?? k;
</script>

<div class="group panel">
  {#each ls?.links ?? [] as l (l.key)}
    <div transition:fold class="srow">
      <span class="ico"><Icon name="bulb" size={19} /></span>
      <span class="stext">
        <span>{l.providerName}</span>
        <span class="dim small">{l.name || l.address} · {l.targets.length ? `${l.targets.length} ${l.targets.length === 1 ? 'room' : 'rooms'}` : 'no rooms chosen'}</span>
      </span>
      <button class="btn ghost small" onclick={() => openRooms(l.key)}>Rooms</button>
      <button class="btn ghost small" disabled={!l.targets.length || testing === l.key} onclick={() => test(l.key)}>{testing === l.key ? 'Testing…' : 'Test'}</button>
      <button class="btn ghost small icon" onclick={() => unlink(l.key)} aria-label="Unlink"><Icon name="x" size={16} /></button>
    </div>
  {/each}
  <button class="srow add" onclick={() => { sheet = 'provider'; }}>
    <span class="ico"><Icon name="plus" size={19} /></span>
    <span class="stext">
      <span>{ls?.links.length ? 'Link another system' : 'Link your lights'}</span>
      <span class="dim small">Hue, Home Assistant (and HomeKit through it), IKEA Dirigera, Nanoleaf, LIFX, WiZ, Govee.</span>
    </span>
  </button>
</div>
{#if ls?.error}<p transition:fold class="dim small err">Last problem: {ls.error}</p>{/if}

<Sheet open={sheet === 'provider'} onclose={() => (sheet = '')} title="Link your lights">
  <div class="list">
    {#each ls?.providers ?? [] as p (p.id)}
      <button transition:fold class="opt" onclick={() => pick(p)}>
        <span class="stext"><span>{p.name}</span><span class="dim small">{p.summary}</span></span>
        <Icon name="forward" size={16} />
      </button>
    {/each}
  </div>
</Sheet>

<Sheet open={sheet === 'pair'} onclose={() => { sheet = ''; clearTimeout(pairTimer); busy = false; }} title={provider?.name ?? ''}>
  {#if provider}
    <div transition:fold class="pair">
      {#if provider.pairing !== 'token'}
        {#if searching}
          <p in:appear class="dim">Looking on your network…</p>
        {:else if found.length}
          <div in:appear class="list">
            {#each found as f (f.address)}
              <button transition:fold class="opt" class:on={address === f.address} onclick={() => (address = f.address)}>
                <span class="stext"><span>{f.name}</span><span class="dim small">{f.address}</span></span>
                {#if address === f.address}<Icon name="check" size={18} />{/if}
              </button>
            {/each}
          </div>
        {:else}
          <p in:appear class="dim">Nothing found automatically. Enter its address.</p>
        {/if}
      {/if}
      <input class="input" placeholder={provider.pairing === 'token' ? 'http://homeassistant.local:8123' : 'Address, e.g. 192.168.0.20'} bind:value={address} autocapitalize="off" autocorrect="off" spellcheck="false" />
      {#if provider.pairing === 'token'}
        <input transition:fold class="input" placeholder="Long-lived access token" bind:value={token} autocapitalize="off" autocorrect="off" spellcheck="false" />
      {/if}
      <p class="dim small">{provider.pairHint}</p>
      {#if status}<p transition:fold class="status">{status}</p>{/if}
      <button class="btn primary" disabled={busy || !address.trim()} onclick={() => pair()}>
        {busy ? (provider.pairing === 'button' ? 'Waiting for the button…' : 'Linking…') : provider.pairing === 'button' ? 'I pressed it: link' : 'Link'}
      </button>
    </div>
  {/if}
</Sheet>

<Sheet open={sheet === 'rooms'} onclose={() => (sheet = '')} title="Which lights go down?">
  <div class="list">
    {#each targets as t (t.id)}
      <button transition:fold class="opt" class:on={chosen.includes(t.id)} onclick={() => (chosen = chosen.includes(t.id) ? chosen.filter((x) => x !== t.id) : [...chosen, t.id])}>
        <span class="stext"><span>{t.name}</span><span class="dim small">{kindLabel(t.kind)}</span></span>
        {#if chosen.includes(t.id)}<Icon name="check" size={18} />{/if}
      </button>
    {:else}
      <p in:appear class="dim">Loading rooms…</p>
    {/each}
  </div>
  <button class="btn primary save" onclick={saveRooms}>Save</button>
</Sheet>

<style>
  .group { margin-bottom: 8px; overflow: hidden; }
  .srow { display: flex; align-items: center; gap: 10px; width: 100%; min-height: 64px; padding: 8px 10px 8px 16px; text-align: left; }
  .srow + .srow { border-top: 1px solid color-mix(in srgb, var(--line) 60%, transparent); }
  .ico { width: 34px; height: 34px; flex: none; display: grid; place-items: center; border-radius: 10px; background: var(--panel-hi); color: var(--accent-text); }
  .stext { display: flex; flex-direction: column; gap: 2px; flex: 1; min-width: 0; }
  .small { font-size: 13px; }
  .btn.small { min-height: 36px; padding: 0 10px; font-size: 14px; }
  .btn.icon { width: 36px; padding: 0; justify-content: center; }
  .err { margin: 0 4px 16px; }
  .list { display: flex; flex-direction: column; gap: 2px; margin-bottom: 12px; }
  .opt { display: flex; align-items: center; gap: 10px; min-height: 56px; padding: 6px 14px; border-radius: var(--radius); text-align: left; }
  .opt:active { background: var(--panel-hi); }
  .opt.on { color: var(--accent-text); }
  .pair { display: flex; flex-direction: column; gap: 12px; }
  .pair p { margin: 0; }
  .status { color: var(--accent-text); }
  .save { width: 100%; justify-content: center; }
</style>
