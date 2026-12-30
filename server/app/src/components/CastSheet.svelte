<script lang="ts">
  // Play on…: every other screen in one list. AirPlay (Safari's own picker, from the player only), Google
  // Cast (started by the server, so from any device), and Plex or Jellyfin apps on the same server
  // (desktop CastPage), for which this stays open as a small remote.
  import { appear, fold } from '../lib/motion';
  import { api, deviceCaps, type CastPlayBody, type CastTarget, type Item } from '../lib/api';
  import { gcast } from '../lib/gcast.svelte';
  import { app } from '../lib/store.svelte';
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';

  let { open, item, position = 0, how = {}, apps = true, air, onclose, oncast, ongcast }: { open: boolean; item: Item; position?: number; /** What was picked in the player: tracks, quality, what comes next. */ how?: Partial<CastPlayBody>; /** The title is on a Plex or Jellyfin server. */ apps?: boolean; /** Opens Safari’s AirPlay picker; only the player can. */ air?: () => void; onclose: () => void; oncast?: () => void; ongcast?: () => void } = $props();

  let targets = $state<{ key: string; name: string; product: string }[] | null>(null);
  let screens = $state<CastTarget[] | null>(null);
  let screenErr = $state('');
  let adding = $state(false);
  let address = $state('');
  const isAdmin = $derived(app.account?.role === 'owner' || app.account?.role === 'admin');
  const apple = deviceCaps().hls;
  let busy = $state('');
  let on = $state<{ key: string; name: string } | null>(null);
  let err = $state('');

  $effect(() => {
    if (!open || on) return;
    targets = apps ? null : [];
    screens = null;
    screenErr = err = '';
    adding = false;
    if (apps) api.castTargets(item.id).then((t) => (targets = t)).catch((e) => { targets = []; err = e.message; });
    look();
  });

  function look() {
    api.gcastDevices().then((t) => (screens = t)).catch((e) => { screens = []; screenErr = e.message; });
  }

  async function screen(t: CastTarget) {
    busy = t.key;
    screenErr = '';
    try {
      await gcast.play({ ...how, id: item.id, target: t.key, position });
      onclose();
      ongcast?.();
    } catch (e) {
      screenErr = (e as Error).message;
    } finally {
      busy = '';
    }
  }

  async function add(e: Event) {
    e.preventDefault();
    if (!address.trim()) return;
    busy = 'add';
    screenErr = '';
    try {
      await api.gcastAdd(address.trim());
      adding = false;
      address = '';
      look();
    } catch (e) {
      screenErr = (e as Error).message;
    } finally {
      busy = '';
    }
  }

  async function forget(t: CastTarget) {
    await api.gcastForget(t.key).catch((e) => app.notify(e.message, 'error'));
    look();
  }

  async function pick(t: { key: string; name: string }) {
    busy = t.key;
    err = '';
    try {
      await api.cast(item.id, t.key, position);
      on = t;
      oncast?.();
    } catch (e) {
      err = (e as Error).message;
    } finally {
      busy = '';
    }
  }

  async function ctl(command: string) {
    if (!on) return;
    try {
      await api.castControl(on.key, command);
      if (command === 'Stop') {
        app.notify(`Stopped on ${on.name}`);
        on = null;
        onclose();
      }
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

<Sheet {open} {onclose} title={on ? `Playing on ${on.name}` : 'Play on…'}>
  {#if on}
    <p in:appear class="dim what" translate="no">{item.title}</p>
    <div in:appear class="remote">
      <button class="rb" onclick={() => ctl('SkipBack')} aria-label="Back"><Icon name="replay" size={26} /></button>
      <button class="rb main" onclick={() => ctl('PlayPause')} aria-label="Play or pause"><Icon name="play" size={30} /><Icon name="pause" size={30} /></button>
      <button class="rb" onclick={() => ctl('SkipForward')} aria-label="Forward"><span class="flip"><Icon name="replay" size={26} /></span></button>
    </div>
    <button in:appear class="btn stop" onclick={() => ctl('Stop')}><Icon name="x" size={18} />Stop on {on.name}</button>
  {:else}
    {#if air}
      <h4 in:appear class="label">AirPlay</h4>
      <div in:appear class="list">
        <button class="opt" onclick={air}>
          <span class="ico"><Icon name="tv" size={19} /></span>
          <span class="st"><span>Choose an AirPlay screen…</span><span class="dim small">Apple TV, and TVs with AirPlay</span></span>
        </button>
      </div>
    {:else if apple}
      <h4 in:appear class="label">AirPlay</h4>
      <p in:appear class="dim tip">Start playing first: the AirPlay choice is in the player.</p>
    {/if}
    <h4 in:appear class="label">Google Cast</h4>
    <div in:appear class="list">
      {#if screens == null}
        <p in:appear class="dim">Looking for screens at home…</p>
      {:else if !screens.length && !screenErr}
        <p in:appear class="dim">No Chromecast or Google TV found. It has to be on the same home network as the Lightcone server.</p>
      {/if}
      {#each screens ?? [] as t (t.key)}
        <div transition:fold class="row">
          <button class="opt" disabled={!!busy} onclick={() => screen(t)}>
            <span class="ico"><Icon name="tv" size={19} /></span>
            <span class="st"><span translate="no">{t.name}</span><span class="dim small" translate="no">{t.product}</span></span>
            {#if busy === t.key}<span transition:fold class="dim small">Starting…</span>{/if}
          </button>
          {#if t.manual && isAdmin}<button transition:fold class="rm" onclick={() => forget(t)} aria-label="Remove {t.name} from the list"><Icon name="x" size={16} /></button>{/if}
        </div>
      {/each}
      {#if screenErr}<p transition:fold class="err">{screenErr}</p>{/if}
      {#if isAdmin && screens != null}
        {#if adding}
          <form in:appear class="add" onsubmit={add}>
            <input bind:value={address} placeholder="192.168.1.50" inputmode="decimal" autocomplete="off" aria-label="Address of the device" />
            <button class="btn" disabled={busy === 'add'}>{busy === 'add' ? 'Checking…' : 'Add'}</button>
          </form>
        {:else}
          <button in:appear class="link dim small" onclick={() => (adding = true)}>Missing one? Add it by its address</button>
        {/if}
      {/if}
    </div>
    {#if apps}
      <h4 transition:fold class="label">Plex and Jellyfin apps</h4>
      <div transition:fold class="list">
        {#if targets == null}
          <p in:appear class="dim">Looking for players on your server…</p>
        {:else if !targets.length && !err}
          <p in:appear class="dim">None are open. Open Plex or Jellyfin on your TV, console or phone, signed in to the same server.</p>
        {/if}
        {#each targets ?? [] as t (t.key)}
          <button transition:fold class="opt" disabled={!!busy} onclick={() => pick(t)}>
            <span class="ico"><Icon name="tv" size={19} /></span>
            <span class="st"><span translate="no">{t.name}</span><span class="dim small">{t.product}</span></span>
            {#if busy === t.key}<span transition:fold class="dim small">Sending…</span>{/if}
          </button>
        {/each}
        {#if err}<p transition:fold class="err">{err}</p>{/if}
      </div>
    {/if}
  {/if}
</Sheet>

<style>
  .list { display: flex; flex-direction: column; gap: 2px; }
  .list p { margin: 4px 4px 12px; }
  h4 { margin: 14px 4px 4px; font-size: 13px; opacity: 0.7; }
  h4:first-child { margin-top: 0; }
  .tip { margin: 4px 4px 12px; }
  .row { display: flex; align-items: center; }
  .row .opt { flex: 1; min-width: 0; }
  .rm { width: 44px; height: 44px; display: grid; place-items: center; opacity: 0.6; }
  .link { min-height: 40px; padding: 0 4px; text-align: left; text-decoration: underline; text-underline-offset: 3px; }
  .add { display: flex; gap: 8px; margin: 4px 0 8px; }
  .add input { flex: 1; min-width: 0; }
  .opt { display: flex; align-items: center; gap: 12px; min-height: 58px; padding: 6px 12px; border-radius: var(--radius); text-align: left; }
  .opt:active { background: var(--panel-hi); }
  .ico { width: 36px; height: 36px; flex: none; display: grid; place-items: center; border-radius: 10px; background: var(--panel-hi); color: var(--accent-text); }
  .st { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
  .small { font-size: 13px; }
  .err { color: var(--accent-text); }
  .what { margin: 0 0 18px; text-align: center; }
  .remote { display: flex; justify-content: center; align-items: center; gap: 22px; margin-bottom: 22px; }
  .rb { width: 64px; height: 64px; display: grid; place-items: center; border-radius: 50%; background: var(--panel-hi); transition: transform 0.15s; }
  .rb:active { transform: scale(0.92); }
  .rb.main { width: 80px; height: 80px; display: flex; gap: 0; justify-content: center; background: var(--accent); color: var(--on-accent); }
  .rb.main :global(svg) { width: 22px; }
  .flip { display: inline-flex; transform: scaleX(-1); }
  .stop { width: 100%; justify-content: center; }
</style>
