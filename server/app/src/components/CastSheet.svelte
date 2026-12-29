<script lang="ts">
  // Play on… (desktop CastPage): hand a film to a Plex app or a Jellyfin session on the same
  // server, from where you are, then use this as its remote.
  import { api, type Item } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';

  let { open, item, position = 0, onclose, oncast }: { open: boolean; item: Item; position?: number; onclose: () => void; oncast?: () => void } = $props();

  let targets = $state<{ key: string; name: string; product: string }[] | null>(null);
  let busy = $state('');
  let on = $state<{ key: string; name: string } | null>(null);
  let err = $state('');

  $effect(() => {
    if (!open || on) return;
    targets = null;
    err = '';
    api.castTargets(item.id).then((t) => (targets = t)).catch((e) => { targets = []; err = e.message; });
  });

  async function pick(t: { key: string; name: string }) {
    busy = t.key;
    err = '';
    try {
      await api.cast(item.id, t.key, position);
      sound.play('success');
      on = t;
      oncast?.();
    } catch (e) {
      err = (e as Error).message;
      sound.play('error');
    } finally {
      busy = '';
    }
  }

  async function ctl(command: string) {
    if (!on) return;
    sound.play('confirm');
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
    <p class="dim what" translate="no">{item.title}</p>
    <div class="remote">
      <button class="rb" onclick={() => ctl('SkipBack')} aria-label="Back"><Icon name="replay" size={26} /></button>
      <button class="rb main" onclick={() => ctl('PlayPause')} aria-label="Play or pause"><Icon name="play" size={30} /><Icon name="pause" size={30} /></button>
      <button class="rb" onclick={() => ctl('SkipForward')} aria-label="Forward"><span class="flip"><Icon name="replay" size={26} /></span></button>
    </div>
    <button class="btn stop" onclick={() => ctl('Stop')}><Icon name="x" size={18} />Stop on {on.name}</button>
  {:else}
    <div class="list">
      {#if targets == null}
        <p class="dim">Looking for players on your server…</p>
      {:else if !targets.length}
        <p class="dim">No players found. Open Plex or Jellyfin on your TV, console or phone (signed in to the same server) and try again.</p>
      {/if}
      {#each targets ?? [] as t (t.key)}
        <button class="opt" disabled={!!busy} onclick={() => pick(t)}>
          <span class="ico"><Icon name="tv" size={19} /></span>
          <span class="st"><span translate="no">{t.name}</span><span class="dim small">{t.product}</span></span>
          {#if busy === t.key}<span class="dim small">Sending…</span>{/if}
        </button>
      {/each}
      {#if err}<p class="err">{err}</p>{/if}
    </div>
  {/if}
</Sheet>

<style>
  .list { display: flex; flex-direction: column; gap: 2px; }
  .list p { margin: 4px 4px 12px; }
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
