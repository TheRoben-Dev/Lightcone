<script lang="ts">
  // What a Google Cast screen plays: a bar at the bottom like the music's, and a remote when tapped.
  import { onMount } from 'svelte';
  import { fmtTime } from '../lib/api';
  import { gcast } from '../lib/gcast.svelte';
  import { music } from '../lib/music.svelte';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import { itemPath } from '../lib/store.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';
  import Choice from './Choice.svelte';

  onMount(() => gcast.start());

  const bar = $derived(gcast.current);
  const p = $derived(gcast.remote);
  const back = $derived(app.settings?.seekBack ?? 10);
  const forward = $derived(app.settings?.seekForward ?? 30);
  let drag = $state<number | null>(null);
  let vol = $state<number | null>(null);
  const at = $derived(p ? (drag ?? gcast.position(p)) : 0);
  const marker = $derived(p?.markers.find((m) => at >= m.start && at < m.end - 1) ?? null);
  const name = (t: { title?: string | null; language?: string | null }) => t.title ?? (t.language ?? 'Unknown').toUpperCase();

  function ctl(command: string, value?: number) {
    if (!p) return;
    sound.play(command === 'play' || command === 'pause' ? 'toggle' : 'confirm');
    return gcast.control(p.key, command, value);
  }
  async function seek(to: number) {
    drag = to;
    await ctl('seek', to);
    drag = null;
  }
  async function volume(v: number) {
    if (!p) return;
    await gcast.control(p.key, 'volume', v);
    vol = null;
  }
</script>

{#if bar?.item}
  {@const it = bar.item}
  <div class="cbar glass-bar" class:up={!!music.current} role="region" aria-label="Playing on a screen">
    <span class="line" style="transform: scaleX({bar.duration ? gcast.position(bar) / bar.duration : 0})"></span>
    <button class="hit" onclick={() => { sound.play('confirm'); gcast.open = bar.key; }} aria-label="Open the remote">
      <span class="art">{#if it.poster}<img src={it.poster} alt="" />{:else}<Icon name="tv" size={18} />{/if}</span>
      <span class="txt">
        <span class="tt" translate="no">{it.kind === 'episode' ? `${it.parentTitle ?? ''} · E${it.index ?? '?'}` : it.title}</span>
        <span class="ta">{bar.stillWatching ? 'Still watching?' : `Playing on ${bar.name}`}</span>
      </span>
    </button>
    <button class="ctl" onclick={() => { sound.play('toggle'); void gcast.control(bar.key, bar.state === 'playing' ? 'pause' : 'play'); }} aria-label={bar.state === 'playing' ? 'Pause' : 'Play'}>
      {#if bar.state === 'loading'}<span class="spin"></span>{:else}<Icon name={bar.state === 'playing' ? 'pause' : 'play'} size={22} />{/if}
    </button>
  </div>
{/if}

<Sheet open={!!p?.item} onclose={() => (gcast.open = null)} title={p ? `Playing on ${p.name}` : ''}>
  {#if p?.item}
    {@const it = p.item}
    <button class="film" onclick={() => { gcast.open = null; app.navigate(itemPath(it.id)); }}>
      {#if it.poster}<img src={it.poster} alt="" />{/if}
      <span class="ft">
        <span class="ftt" translate="no">{it.title}</span>
        <span class="dim small" translate="no">{it.kind === 'episode' ? `${it.parentTitle ?? ''} · S${it.season ?? '?'} · E${it.index ?? '?'}` : (it.year ?? '')}</span>
      </span>
    </button>
    {#if p.stillWatching && p.next}
      <p class="ask">Still watching?</p>
      <button class="btn primary wide" onclick={() => ctl('next')}><Icon name="play" size={16} />Keep watching</button>
    {:else}
      <div class="seek">
        <input type="range" min="0" max={Math.max(1, Math.round(p.duration))} value={Math.round(at)} style="--v: {p.duration ? (at / p.duration) * 100 : 0}%"
          oninput={(e) => (drag = Number(e.currentTarget.value))} onchange={(e) => seek(Number(e.currentTarget.value))} aria-label="Position" />
        <div class="times"><span>{fmtTime(at)}</span><span>−{fmtTime(Math.max(0, p.duration - at))}</span></div>
      </div>
      <div class="remote">
        <button class="rb" onclick={() => seek(Math.max(0, at - back))} aria-label="Back {back} seconds"><Icon name="replay" size={26} /><small>{back}</small></button>
        <button class="rb main" onclick={() => ctl(p.state === 'playing' ? 'pause' : 'play')} aria-label={p.state === 'playing' ? 'Pause' : 'Play'}>
          {#if p.state === 'loading'}<span class="spin big"></span>{:else}<Icon name={p.state === 'playing' ? 'pause' : 'play'} size={34} />{/if}
        </button>
        <button class="rb" onclick={() => seek(at + forward)} aria-label="Forward {forward} seconds"><span class="flip"><Icon name="replay" size={26} /></span><small>{forward}</small></button>
      </div>
      {#if marker}<button class="btn wide" onclick={() => seek(marker.end)}>{marker.label}</button>{/if}
    {/if}
    <div class="vol">
      <button class="ctl" onclick={() => ctl('mute', p.muted ? 0 : 1)} aria-label={p.muted ? 'Unmute' : 'Mute'}><Icon name={p.muted ? 'mute' : 'audio'} size={20} /></button>
      <input type="range" min="0" max="100" value={vol ?? Math.round(p.volume * 100)} style="--v: {vol ?? p.volume * 100}%"
        oninput={(e) => (vol = Number(e.currentTarget.value))} onchange={(e) => volume(Number(e.currentTarget.value) / 100)} aria-label="Volume" />
    </div>
    <div class="group panel rows">
      {#if p.subtitles.length}
        <Choice label="Subtitles" value={p.subtitle ?? -1} options={[{ value: -1, label: 'Off' }, ...p.subtitles.map((s) => ({ value: s.index, label: name(s) }))]} onchange={(v) => ctl('subtitle', v)} />
      {/if}
      {#if p.audioTracks.length > 1}
        <Choice label="Audio" value={p.audio ?? 0} options={p.audioTracks.map((a) => ({ value: a.index, label: name(a) }))} onchange={(v) => ctl('audio', v)} />
      {/if}
      {#if p.next && !p.stillWatching}
        <button class="nrow" onclick={() => ctl('next')}><span>Next episode</span><span class="dim small" translate="no">{p.next.title}</span></button>
      {/if}
    </div>
    <button class="btn wide" onclick={() => ctl('stop')}><Icon name="x" size={18} />Stop on {p.name}</button>
    {#if p.reason}<p class="dim small why">{p.reason}</p>{/if}
  {/if}
</Sheet>

<style>
  .cbar {
    position: fixed;
    z-index: 45;
    left: calc(var(--rail, 0px) + 10px);
    right: 10px;
    bottom: calc(var(--tabbar, 0px) + var(--safe-bottom) + 10px);
    display: flex;
    align-items: center;
    gap: 4px;
    height: 62px;
    padding: 0 6px 0 8px;
    border-radius: 18px;
    overflow: hidden;
    background: color-mix(in srgb, var(--panel) 78%, transparent);
    backdrop-filter: blur(24px) saturate(1.4);
    -webkit-backdrop-filter: blur(24px) saturate(1.4);
    border: 1px solid color-mix(in srgb, var(--line) 70%, transparent);
    box-shadow: 0 12px 40px rgba(0, 0, 0, 0.45);
    animation: rise 0.45s cubic-bezier(0.2, 0.9, 0.25, 1.05);
  }
  .cbar.up { bottom: calc(var(--tabbar, 0px) + var(--safe-bottom) + 80px); }
  :global(.size-regular) .cbar,
  :global(.size-medium) .cbar {
    left: calc(var(--rail, 0px) + var(--gutter, 20px));
    right: var(--gutter, 20px);
    max-width: 720px;
    margin: 0 auto;
  }
  @keyframes rise { from { transform: translateY(24px) scale(0.98); opacity: 0; } }
  .line { position: absolute; left: 0; right: 0; top: 0; height: 2px; background: var(--accent); transform-origin: left; transition: transform 0.5s linear; }
  .hit { flex: 1; min-width: 0; display: flex; align-items: center; gap: 12px; height: 100%; text-align: left; }
  .art { width: 34px; height: 48px; flex: none; display: grid; place-items: center; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .art img { width: 100%; height: 100%; object-fit: cover; }
  .txt { min-width: 0; display: flex; flex-direction: column; gap: 1px; }
  .tt, .ta { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .tt { font-weight: 600; font-size: 15px; }
  .ta { font-size: 13px; opacity: 0.65; }
  .ctl { width: 44px; height: 44px; flex: none; display: grid; place-items: center; border-radius: 50%; }
  .ctl:active { background: var(--panel-hi); }
  .spin { width: 18px; height: 18px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: sp 0.8s linear infinite; }
  .spin.big { width: 30px; height: 30px; }
  @keyframes sp { to { transform: rotate(360deg); } }

  .film { display: flex; align-items: center; gap: 14px; width: 100%; text-align: left; margin-bottom: 14px; }
  .film img { width: 48px; aspect-ratio: 2 / 3; object-fit: cover; border-radius: 6px; }
  .ft { min-width: 0; display: flex; flex-direction: column; gap: 2px; }
  .ftt { font-weight: 700; font-size: 17px; }
  .small { font-size: 13px; }
  .ask { text-align: center; font-weight: 600; margin: 8px 0 12px; }
  .wide { width: 100%; justify-content: center; margin-bottom: 12px; }
  .times { display: flex; justify-content: space-between; font-size: 13px; opacity: 0.7; font-variant-numeric: tabular-nums; }
  .remote { display: flex; justify-content: center; align-items: center; gap: 22px; margin: 10px 0 18px; }
  .rb { position: relative; width: 64px; height: 64px; display: grid; place-items: center; border-radius: 50%; background: var(--panel-hi); transition: transform 0.15s; }
  .rb:active { transform: scale(0.92); }
  .rb.main { width: 80px; height: 80px; background: var(--accent); color: var(--on-accent); }
  .rb small { position: absolute; font-size: 9px; font-weight: 700; top: 50%; left: 50%; translate: -50% -38%; }
  .flip { display: grid; transform: scaleX(-1); }
  .vol { display: flex; align-items: center; gap: 6px; margin-bottom: 14px; }
  .rows:empty { display: none; }
  .rows { margin-bottom: 14px; }
  .nrow { display: flex; justify-content: space-between; align-items: center; gap: 12px; width: 100%; min-height: 52px; padding: 8px 16px; text-align: left; }
  .nrow .dim { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .why { margin: 0; text-align: center; }
  input[type='range'] { flex: 1; width: 100%; height: 32px; margin: 0; appearance: none; -webkit-appearance: none; background: transparent; cursor: pointer; touch-action: none; }
  input[type='range']::-webkit-slider-runnable-track { height: 5px; border-radius: 3px; background: linear-gradient(to right, var(--accent) var(--v), var(--panel-hi) var(--v)); }
  input[type='range']::-webkit-slider-thumb { -webkit-appearance: none; width: 18px; height: 18px; margin-top: -6.5px; border-radius: 50%; background: var(--accent); }
  input[type='range']::-moz-range-track { height: 5px; border-radius: 3px; background: var(--panel-hi); }
  input[type='range']::-moz-range-progress { height: 5px; border-radius: 3px; background: var(--accent); }
  input[type='range']::-moz-range-thumb { width: 18px; height: 18px; border: 0; border-radius: 50%; background: var(--accent); }
</style>
