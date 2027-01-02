<script lang="ts">
  // Picking a scene while watching: the film holds, and a strip of the last minute opens with two handles around what
  // was just seen. It plays over and over while the handles are moved, then asks where the scene goes.
  import { onMount, untrack } from 'svelte';
  import { api, fmtTime, type PreviewFrame } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { fold, appear } from '../lib/motion';
  import Icon from './Icon.svelte';
  import PeoplePicker from './PeoplePicker.svelte';
  import Sheet from './Sheet.svelte';
  import Toggle from './Toggle.svelte';

  let { id, at, duration, clock, far, show, play, onshare, onclose }: {
    id: string; /** Where the film was. */ at: number; duration: number;
    /** Where the picture is now. */ clock: () => number;
    /** That place would take a new stream. */ far: (t: number) => boolean;
    /** Stands still at a place in the film. */ show: (t: number) => Promise<void>;
    play: (on: boolean) => void;
    onshare: (b: { start: number; end: number; text: string; spoiler: boolean; share: boolean; to: string[] }) => Promise<boolean>;
    onclose: () => void;
  } = $props();

  const MOST = 15, LEAST = 1;
  /** So much of the film is in the strip: on a phone a finger needs more room for each second. */
  const span = Math.min(untrack(() => duration), app.width < 700 ? 30 : 60);
  const fit = (v: number, a: number, b: number) => Math.max(a, Math.min(b, v));
  const tenth = (v: number) => Math.round(v * 10) / 10;
  // svelte-ignore state_referenced_locally
  let end = $state(tenth(Math.max(Math.min(at, duration), Math.min(10, duration))));
  // svelte-ignore state_referenced_locally
  let start = $state(tenth(Math.max(0, end - 10)));
  // svelte-ignore state_referenced_locally
  let from = $state(fit(end - span * 0.78, 0, duration - span));
  let time = $state(untrack(() => start));
  let playing = $state(false);
  let asking = $state(false);
  let strip = $state<HTMLElement | null>(null);
  const pct = (t: number) => ((t - from) / span) * 100;

  // ---- showing a place: one at a time, and always the latest
  let want: number | null = null;
  let going = false;
  async function look(t: number, then = false) {
    want = t;
    if (!then) stop();
    if (going) return;
    going = true;
    while (want != null) {
      const now = want;
      want = null;
      await show(now).catch(() => {});
    }
    going = false;
  }
  function stop() {
    playing = false;
    play(false);
  }
  let turn = 0;
  /** The film has gone back to where it was: nothing here moves it any more. */
  let gone = false;
  function leave() {
    gone = true;
    turn++;
    stop();
    onclose();
  }
  async function preview() {
    if (gone) return;
    const mine = ++turn;
    await look(start, true);
    if (mine !== turn || asking || drag || gone) return;
    playing = true;
    play(true);
  }
  onMount(() => {
    void preview();
    let raf = 0;
    const step = () => {
      raf = requestAnimationFrame(step);
      if (!playing || going) return;
      time = clock();
      if (time >= end - 0.02 || time < start - 1) void preview();
    };
    raf = requestAnimationFrame(step);
    return () => { gone = true; cancelAnimationFrame(raf); };
  });

  // ---- the handles, and the piece between them
  let drag = $state<'' | 'start' | 'end' | 'all'>('');
  let grip = 0;
  const under = (e: PointerEvent) => { const r = strip!.getBoundingClientRect(); return from + ((e.clientX - r.left) / r.width) * span; };
  function down(e: PointerEvent, what: typeof drag) {
    e.stopPropagation();
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
    drag = what;
    turn++;
    stop();
    grip = under(e) - (what === 'end' ? end : start);
  }
  function put(what: typeof drag, t: number) {
    const last = from + span;
    if (what === 'start') start = tenth(fit(t, Math.max(from, end - MOST), end - LEAST));
    else if (what === 'end') end = tenth(fit(t, start + LEAST, Math.min(last, start + MOST)));
    else {
      const long = end - start;
      start = tenth(fit(t, from, last - long));
      end = tenth(start + long);
    }
    time = what === 'end' ? end : start;
  }
  function move(e: PointerEvent) {
    if (!drag) return;
    put(drag, under(e) - grip);
    if (!far(time)) void look(time);
  }
  function up() {
    if (!drag) return;
    drag = '';
    void preview();
  }
  function nudge(e: KeyboardEvent, what: 'start' | 'end') {
    const by = { ArrowLeft: -0.1, ArrowRight: 0.1, ArrowDown: -1, ArrowUp: 1 }[e.key];
    if (!by) return;
    e.preventDefault();
    e.stopPropagation();
    turn++;
    put(what, (what === 'start' ? start : end) + by * (e.shiftKey ? 10 : 1));
    void look(time);
  }
  function shift(by: number) {
    from = fit(from + by, 0, duration - span);
    const long = end - start;
    start = tenth(fit(start + by, from, from + span - long));
    end = tenth(start + long);
    void preview();
  }
  function key(e: KeyboardEvent) {
    if (asking || e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.key === 'Escape') leave();
    else if ((e.key === ' ' && !(e.target as Element)?.closest?.('button')) || e.key === 'k') {
      e.preventDefault();
      if (playing) { turn++; stop(); } else void preview();
    }
  }

  // ---- pictures along the strip, where the film has them
  let pics = $state.raw<PreviewFrame[]>([]);
  const many = app.width < 700 ? 5 : 10;
  let asked = 0;
  $effect(() => {
    const a = from, mine = ++asked;
    const wait = setTimeout(async () => {
      const got: PreviewFrame[] = [];
      for (let i = 0; i < many; i++) {
        const f = await api.preview(id, a + ((i + 0.5) / many) * span).catch(() => null);
        if (!f || mine !== asked) return;
        got.push(f);
      }
      pics = got;
    }, 150);
    return () => clearTimeout(wait);
  });
  let wide = $state(0);

  // ---- where it goes
  let text = $state('');
  let spoiler = $state(false);
  let share = $state(true);
  let to = $state<string[]>([]);
  let busy = $state(false);
  function next() {
    turn++;
    stop();
    asking = true;
  }
  async function done() {
    if (busy) return;
    busy = true;
    if (!(await onshare({ start, end, text: text.trim(), spoiler, share, to }))) busy = false;
  }
</script>

<svelte:window onkeydown={key} />

<div class="maker" transition:fold>
  <div class="line">
    <button class="btn round glass" onclick={() => shift(-30)} disabled={from <= 0} aria-label="30 seconds earlier" title="30 seconds earlier"><Icon name="back" size={20} /></button>
    <div class="strip" bind:this={strip} bind:clientWidth={wide}>
      <div class="pics">
        {#if pics.length}
          {#each pics as f, i (i)}
            {@const w = wide / many}
            <span in:appear class="pic">{#if f.width}{@const k = Math.max(w / f.width, 56 / f.height)}<i style="width: {f.width}px; height: {f.height}px; background: url({f.url}) -{f.x}px -{f.y}px; transform: translate(-50%, -50%) scale({k})"></i>{:else}<img src={f.url} alt="" />{/if}</span>
          {/each}
        {/if}
      </div>
      <span class="off" style="left: 0; width: {pct(start)}%"></span>
      <span class="off" style="right: 0; width: {100 - pct(end)}%"></span>
      {#if at > from && at < from + span}<span class="was" style="left: {pct(at)}%" title="Where you were"></span>{/if}
      <div class="sel" class:drag={!!drag} style="left: {pct(start)}%; width: {pct(end) - pct(start)}%" onpointerdown={(e) => down(e, 'all')} onpointermove={move} onpointerup={up} onpointercancel={up} role="presentation">
        <span class="now" style="left: {fit(((time - start) / (end - start)) * 100, 0, 100)}%"></span>
      </div>
      {#each ['start', 'end'] as const as h (h)}
        {@const t = h === 'start' ? start : end}
        <div class="grip {h}" style="left: {pct(t)}%" role="slider" tabindex="0" aria-label={h === 'start' ? 'Start of the scene' : 'End of the scene'} aria-valuemin={tenth(h === 'start' ? Math.max(from, end - MOST) : start + LEAST)} aria-valuemax={tenth(h === 'start' ? end - LEAST : Math.min(from + span, start + MOST))} aria-valuenow={t} aria-valuetext={fmtTime(t)}
          onpointerdown={(e) => down(e, h)} onpointermove={move} onpointerup={up} onpointercancel={up} onkeydown={(e) => nudge(e, h)}><i></i></div>
      {/each}
    </div>
    <button class="btn round glass" onclick={() => shift(30)} disabled={from + span >= duration - 0.5} aria-label="30 seconds later" title="30 seconds later"><Icon name="forward" size={20} /></button>
  </div>
  <div class="acts">
    <button class="btn glass" onclick={leave}>Cancel</button>
    <button class="btn round glass" onclick={() => { if (playing) { turn++; stop(); } else void preview(); }} aria-label={playing ? 'Pause' : 'Play the scene'}><Icon name={playing ? 'pause' : 'play'} size={20} /></button>
    <span class="long"><b>{(end - start).toFixed(1)} s</b><span>{fmtTime(start)}</span></span>
    <button class="btn primary" onclick={next}>Next</button>
  </div>
</div>

<Sheet open={asking} onclose={() => { asking = false; void preview(); }} title="Share a scene">
  <div class="form">
    <textarea class="input" rows="3" maxlength="500" placeholder="Say something about it" aria-label="Say something about it" bind:value={text}></textarea>
    <div class="group panel">
      <Toggle label="It’s a spoiler" hint="Covered for anyone who hasn’t watched it." checked={spoiler} onchange={(x) => (spoiler = x)} />
      <Toggle label="Post to Social" hint="For everyone who can see your page." checked={share} onchange={(x) => (share = x)} />
    </div>
    <div><h4>Send to friends</h4><PeoplePicker bind:to friends groups none="You can send scenes to people once you follow each other." /></div>
    <button class="btn primary" disabled={busy || (!share && !to.length)} onclick={done}>{share || !to.length ? 'Share' : 'Send'}</button>
  </div>
</Sheet>

<style>
  .maker { position: absolute; z-index: 8; left: 0; right: 0; bottom: 0; display: grid; gap: 14px; padding: 60px calc(18px + var(--safe-right)) calc(18px + var(--safe-bottom)) calc(18px + var(--safe-left)); background: linear-gradient(to top, rgba(0, 0, 0, 0.88), rgba(0, 0, 0, 0.6) 65%, transparent); }
  .line { display: flex; align-items: center; gap: 22px; width: min(1180px, 100%); margin: 0 auto; }
  .line > .btn { flex: none; }
  .glass { background: rgba(255, 255, 255, 0.14); color: #fff; border: 0; }
  .strip { position: relative; flex: 1; min-width: 0; height: 56px; touch-action: none; }
  .pics { position: absolute; inset: 0; display: flex; border-radius: 8px; overflow: hidden; background: repeating-linear-gradient(90deg, rgba(255, 255, 255, 0.34) 0 2px, rgba(255, 255, 255, 0.2) 2px calc(100% / 12)); }
  .pic { position: relative; flex: 1; min-width: 0; overflow: hidden; }
  .pic i { position: absolute; left: 50%; top: 50%; }
  .pic img { width: 100%; height: 100%; object-fit: cover; display: block; }
  .off { position: absolute; top: 0; bottom: 0; background: rgba(0, 0, 0, 0.62); pointer-events: none; }
  .off:first-of-type { border-radius: 8px 0 0 8px; }
  .was { position: absolute; top: -5px; bottom: -5px; width: 2px; margin-left: -1px; background: rgba(255, 255, 255, 0.55); pointer-events: none; }
  .sel { position: absolute; top: -2px; bottom: -2px; border-block: 3px solid var(--accent); cursor: grab; touch-action: none; }
  .drag { cursor: grabbing; }
  .now { position: absolute; top: 0; bottom: 0; width: 2px; margin-left: -1px; background: #fff; box-shadow: 0 0 6px rgba(0, 0, 0, 0.7); pointer-events: none; }
  /* The handles stand outside the piece, so a short one can still be taken hold of in the middle. */
  .grip { position: absolute; top: -2px; bottom: -2px; width: 18px; display: grid; place-items: center; background: var(--accent); cursor: ew-resize; touch-action: none; }
  .grip::after { content: ''; position: absolute; inset: -12px -4px -12px -16px; }
  .end::after { inset: -12px -16px -12px -4px; }
  .grip.start { translate: -100% 0; border-radius: 8px 0 0 8px; }
  .grip.end { border-radius: 0 8px 8px 0; }
  .grip i { width: 3px; height: 20px; border-radius: 2px; background: var(--on-accent); opacity: 0.75; }
  .grip:focus-visible { outline: 2px solid #fff; outline-offset: 2px; }
  .acts { display: flex; align-items: center; gap: 12px; width: min(1180px, 100%); margin: 0 auto; }
  .long { flex: 1; display: flex; flex-wrap: wrap; align-items: baseline; gap: 0 10px; font-size: 14px; color: rgba(255, 255, 255, 0.72); font-variant-numeric: tabular-nums; }
  .long b { color: #fff; font-size: 17px; }
  .form { display: grid; grid-template-columns: minmax(0, 1fr); gap: 14px; }
  .form textarea { padding: 12px 14px; font-size: 16px; line-height: 1.45; resize: none; height: auto; }
  .group { overflow: hidden; }
  h4 { margin: 0 2px 8px; font-size: 15px; font-weight: 650; }
  @media (max-width: 599px) { .line { gap: 20px; } .line > .btn { width: 38px; min-height: 38px; margin: 0 -6px; } }
</style>
