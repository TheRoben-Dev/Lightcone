<script lang="ts">
  // Now playing: the artwork large over a soft wash of its own colours, the scrubber, the
  // transport, shuffle / repeat, and the queue. Drag down (or tap the handle) to close.
  import { music } from '../lib/music.svelte';
  import { fmtTime } from '../lib/api';
  import { tileColor } from '../lib/themes';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import Icon from './Icon.svelte';

  const t = $derived(music.current);
  let showQueue = $state(false);
  let scrub = $state<number | null>(null);
  let drag = $state(0);
  let startY = 0;
  let dragging = false;

  const shown = $derived(scrub ?? music.position);
  const frac = $derived(music.duration ? Math.min(1, shown / music.duration) : 0);

  function close() {
    sound.play('back');
    music.open = false;
    showQueue = false;
  }

  function down(e: PointerEvent) {
    dragging = true;
    startY = e.clientY;
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
  }
  function move(e: PointerEvent) {
    if (dragging) drag = Math.max(0, e.clientY - startY);
  }
  function up() {
    if (!dragging) return;
    dragging = false;
    if (drag > 120) close();
    drag = 0;
  }

  function scrubInput(e: Event) {
    scrub = Number((e.currentTarget as HTMLInputElement).value);
  }
  function scrubDone() {
    if (scrub != null) void music.seek(scrub);
    scrub = null;
  }

  const upNext = $derived(music.queue.map((q, i) => ({ q, i })));
</script>

{#if music.open && t}
  <div class="np" role="dialog" aria-modal="true" aria-label="Now playing" style="transform: translateY({drag}px); transition: {drag ? 'none' : ''}">
    <div class="wash" style="--tile: {tileColor(t.parentTitle ?? t.title, app.theme)}">
      {#if t.poster}<img src={t.poster} alt="" />{/if}
    </div>

    <div class="grab" onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up} role="presentation">
      <button class="handle" onclick={close} aria-label="Close"><span></span></button>
    </div>

    <div class="body">
      <div class="stage">
        {#if showQueue}
          <ol class="queue">
            {#each upNext as { q, i } (q.id + i)}
              <li>
                <button class="qrow" class:now={i === music.index} onclick={() => music.jump(i)}>
                  <span class="qn">{i === music.index ? '♪' : i + 1}</span>
                  <span class="qt"><span translate="no">{q.title}</span><span class="dim" translate="no">{q.subtitle ?? ''}</span></span>
                  <span class="dim qd">{q.duration ? fmtTime(q.duration) : ''}</span>
                </button>
              </li>
            {/each}
          </ol>
        {:else}
          <div class="art" class:paused={!music.playing} style="--tile: {tileColor(t.parentTitle ?? t.title, app.theme)}">
            {#if t.poster}<img src={t.poster} alt="" />{:else}<Icon name="music" size={64} stroke={1.5} />{/if}
          </div>
        {/if}
      </div>

      <div class="controls">
        <div class="meta">
          <h2 translate="no">{t.title}</h2>
          <p>{[t.subtitle, t.parentTitle].filter(Boolean).join(' · ')}</p>
        </div>

        <div class="scrub" style="--f: {frac * 100}%">
          <input type="range" min="0" max={music.duration || 1} step="0.5" value={shown} oninput={scrubInput} onchange={scrubDone} aria-label="Position" />
          <div class="times"><span>{fmtTime(shown)}</span><span>−{fmtTime(Math.max(0, music.duration - shown))}</span></div>
        </div>

        <div class="transport">
          <button class="side" class:on={music.shuffle} onclick={() => music.toggleShuffle()} aria-label="Shuffle"><Icon name="shuffle" size={20} /></button>
          <button class="tbtn" onclick={() => music.prev()} aria-label="Previous"><Icon name="prev" size={30} /></button>
          <button class="tbtn main" onclick={() => music.toggle()} aria-label={music.playing ? 'Pause' : 'Play'}>
            {#if music.loading && !music.playing}<span class="spin"></span>{:else}<Icon name={music.playing ? 'pause' : 'play'} size={38} />{/if}
          </button>
          <button class="tbtn" onclick={() => music.next()} aria-label="Next"><Icon name="next" size={30} /></button>
          <button class="side" class:on={music.repeat !== 'off'} onclick={() => music.cycleRepeat()} aria-label="Repeat: {music.repeat}">
            <Icon name="repeat" size={20} />{#if music.repeat === 'one'}<b>1</b>{/if}
          </button>
        </div>

        <div class="extra">
          <button class="side" class:on={showQueue} onclick={() => { showQueue = !showQueue; sound.play('toggle'); }} aria-label="Queue"><Icon name="queue" size={20} /></button>
          <button class="side" onclick={() => music.stop()} aria-label="Stop and close"><Icon name="x" size={20} /></button>
        </div>
      </div>
    </div>
  </div>
{/if}

<style>
  .np {
    position: fixed;
    inset: 0;
    z-index: 80;
    display: flex;
    flex-direction: column;
    overflow: hidden;
    background: #000;
    color: #fff;
    padding: var(--safe-top) calc(20px + var(--safe-right, 0px)) calc(16px + var(--safe-bottom)) calc(20px + var(--safe-left, 0px));
    animation: up 0.5s cubic-bezier(0.2, 0.9, 0.2, 1);
    transition: transform 0.35s cubic-bezier(0.2, 0.9, 0.2, 1);
  }
  @keyframes up {
    from { transform: translateY(100%); }
  }
  .wash {
    position: absolute;
    inset: -20%;
    z-index: 0;
    background: radial-gradient(circle at 30% 20%, var(--tile), transparent 60%), radial-gradient(circle at 80% 90%, color-mix(in srgb, var(--tile) 60%, #000), #000 70%);
  }
  .wash img {
    width: 100%;
    height: 100%;
    object-fit: cover;
    filter: blur(70px) saturate(1.6) brightness(0.55);
    transform: scale(1.1);
    animation: drift 30s ease-in-out infinite alternate;
  }
  @keyframes drift {
    to { transform: scale(1.25) rotate(4deg); }
  }
  .wash::after { content: ''; position: absolute; inset: 0; background: linear-gradient(to bottom, rgba(0, 0, 0, 0.15), rgba(0, 0, 0, 0.55)); }
  .grab, .body { position: relative; z-index: 1; }
  .grab { display: flex; justify-content: center; padding: 10px 0 6px; touch-action: none; }
  .handle { width: 80px; height: 24px; display: grid; place-items: center; }
  .handle span { width: 40px; height: 5px; border-radius: 3px; background: rgba(255, 255, 255, 0.45); }
  .body { flex: 1; min-height: 0; display: flex; flex-direction: column; gap: 22px; max-width: 520px; width: 100%; margin: 0 auto; }
  .stage { flex: 1; min-height: 0; display: grid; place-items: center; }
  .art {
    width: min(100%, 46vh);
    aspect-ratio: 1;
    border-radius: 14px;
    overflow: hidden;
    display: grid;
    place-items: center;
    background: linear-gradient(150deg, var(--tile), color-mix(in srgb, var(--tile) 35%, #000));
    box-shadow: 0 30px 80px rgba(0, 0, 0, 0.55), 0 0 0 1px rgba(255, 255, 255, 0.06);
    transition: transform 0.6s cubic-bezier(0.3, 1.4, 0.4, 1), box-shadow 0.6s;
  }
  .art.paused { transform: scale(0.84); box-shadow: 0 14px 40px rgba(0, 0, 0, 0.45), 0 0 0 1px rgba(255, 255, 255, 0.06); }
  .art img { width: 100%; height: 100%; object-fit: cover; }
  .queue { list-style: none; margin: 0; padding: 0; width: 100%; max-height: 100%; overflow-y: auto; align-self: stretch; -webkit-mask-image: linear-gradient(to bottom, transparent, #000 4%, #000 92%, transparent); mask-image: linear-gradient(to bottom, transparent, #000 4%, #000 92%, transparent); }
  .qrow { display: flex; align-items: center; gap: 12px; width: 100%; min-height: 52px; padding: 6px 8px; border-radius: 10px; text-align: left; }
  .qrow:active { background: rgba(255, 255, 255, 0.08); }
  .qrow.now { background: rgba(255, 255, 255, 0.1); }
  .qn { width: 22px; text-align: right; opacity: 0.6; font-variant-numeric: tabular-nums; }
  .qt { flex: 1; min-width: 0; display: flex; flex-direction: column; }
  .qt span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .qt .dim, .qd { opacity: 0.6; font-size: 13px; }
  .controls { display: flex; flex-direction: column; gap: 16px; }
  .meta h2 { margin: 0; font-size: 22px; line-height: 1.2; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .meta p { margin: 4px 0 0; opacity: 0.65; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .scrub input {
    -webkit-appearance: none;
    appearance: none;
    width: 100%;
    height: 22px;
    margin: 0;
    background: transparent;
    cursor: pointer;
  }
  .scrub input::-webkit-slider-runnable-track {
    height: 5px;
    border-radius: 3px;
    background: linear-gradient(to right, rgba(255, 255, 255, 0.9) var(--f), rgba(255, 255, 255, 0.22) var(--f));
  }
  .scrub input::-moz-range-track { height: 5px; border-radius: 3px; background: linear-gradient(to right, rgba(255, 255, 255, 0.9) var(--f), rgba(255, 255, 255, 0.22) var(--f)); }
  .scrub input::-webkit-slider-thumb { -webkit-appearance: none; width: 14px; height: 14px; margin-top: -4.5px; border-radius: 50%; background: #fff; box-shadow: 0 2px 6px rgba(0, 0, 0, 0.4); transition: transform 0.15s; }
  .scrub input:active::-webkit-slider-thumb { transform: scale(1.35); }
  .scrub input::-moz-range-thumb { width: 14px; height: 14px; border: 0; border-radius: 50%; background: #fff; }
  .times { display: flex; justify-content: space-between; margin-top: 4px; font-size: 12px; opacity: 0.6; font-variant-numeric: tabular-nums; }
  .transport { display: flex; align-items: center; justify-content: space-between; }
  .tbtn { width: 64px; height: 64px; display: grid; place-items: center; border-radius: 50%; transition: transform 0.15s, background 0.2s; }
  .tbtn:active { transform: scale(0.9); background: rgba(255, 255, 255, 0.08); }
  .tbtn.main { width: 78px; height: 78px; background: #fff; color: #000; box-shadow: 0 10px 30px rgba(0, 0, 0, 0.35); }
  .side { position: relative; width: 44px; height: 44px; display: grid; place-items: center; border-radius: 12px; opacity: 0.6; transition: opacity 0.2s, background 0.2s, color 0.2s; }
  .side.on { opacity: 1; color: var(--accent-text); background: rgba(255, 255, 255, 0.1); }
  .side b { position: absolute; right: 6px; bottom: 6px; font-size: 9px; line-height: 1; }
  .extra { display: flex; justify-content: space-between; }
  .spin { width: 26px; height: 26px; border-radius: 50%; border: 3px solid currentColor; border-right-color: transparent; animation: sp 0.8s linear infinite; }
  @keyframes sp { to { transform: rotate(360deg); } }
  @media (orientation: landscape) and (min-width: 900px) {
    .body { max-width: 1100px; flex-direction: row; align-items: center; gap: 56px; padding: 0 24px 24px; }
    .stage { flex: 1; height: 100%; }
    .art { width: min(100%, 62vh); }
    .controls { flex: 1; max-width: 460px; }
    .meta h2 { font-size: 28px; }
  }
  @media (orientation: landscape) and (max-height: 500px) {
    .body { flex-direction: row; align-items: center; gap: 28px; max-width: none; }
    .art { width: 62vh; }
    .controls { flex: 1; gap: 10px; }
    .tbtn { width: 54px; height: 54px; }
    .tbtn.main { width: 64px; height: 64px; }
  }
</style>
