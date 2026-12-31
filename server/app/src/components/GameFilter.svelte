<script lang="ts">
  // Clips by game: one button with the game that is showing. It opens a list with search and the number
  // of clips per game, so it works the same with five games or a hundred: a sheet on phones and TVs, a
  // drop-down on wider screens.
  import { app } from '../lib/store.svelte';
  import { tv } from '../lib/tv';
  import { clipView as v, fold as plain, NO_GAME } from '../lib/clips.svelte';
  import { appear, growIn, shrinkOut, flow } from '../lib/motion';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  let open = $state(false);
  let q = $state('');
  let box = $state<HTMLElement | null>(null);
  let button = $state<HTMLButtonElement | null>(null);
  const sheet = $derived(app.size === 'compact' || tv.on);

  const all = $derived(v.all ?? []);
  /** The newest clip of each game stands for it. */
  const faces = $derived.by(() => {
    const m = new Map<string, string>();
    for (const c of all) if (c.thumb && !m.has(c.game ?? NO_GAME)) m.set(c.game ?? NO_GAME, c.id);
    return m;
  });
  const loose = $derived(all.filter((c) => !c.game).length);
  const games = $derived([...v.games].sort((a, b) => a.name.localeCompare(b.name)));
  const rows = $derived([...games, ...(loose && games.length ? [{ id: NO_GAME, name: 'No game', n: loose }] : [])]);
  const words = $derived(plain(q).split(/\s+/).filter(Boolean));
  const shown = $derived(rows.filter((g) => words.every((w) => plain(g.name).includes(w))));
  const searching = $derived(rows.length > 7);
  const now = $derived(rows.find((g) => g.id === v.game));

  function toggle() {
    q = '';
    open = !open;
  }
  function close(back = false) {
    open = false;
    if (back) button?.focus({ preventScroll: true });
  }
  function pick(id: string) {
    v.game = id;
    close(!sheet);
  }
  /** On a computer the list opens ready to type in; on a tablet that would bring up the keyboard. */
  function ready(el: HTMLElement) {
    if (sheet || !matchMedia('(hover: hover)').matches) return;
    (el.querySelector<HTMLElement>('input') ?? el.querySelector<HTMLElement>('.g.on') ?? el.querySelector<HTMLElement>('.g'))?.focus({ preventScroll: true });
    el.querySelector('.g.on')?.scrollIntoView({ block: 'nearest' });
  }
  function key(e: KeyboardEvent) {
    if (tv.on) return;
    if (e.key === 'Enter' && (e.target as HTMLElement).matches('input')) {
      e.preventDefault();
      if (words.length && shown.length) pick(shown[0].id);
      return;
    }
    const step = e.key === 'ArrowDown' ? 1 : e.key === 'ArrowUp' ? -1 : 0;
    if (!step) return;
    e.preventDefault();
    const stops = [...(e.currentTarget as HTMLElement).querySelectorAll<HTMLElement>('input, .g')];
    stops[Math.min(stops.length - 1, Math.max(0, stops.indexOf(document.activeElement as HTMLElement) + step))]?.focus();
  }
</script>

<svelte:window
  onpointerdown={(e) => { if (open && !sheet && !box?.contains(e.target as Node)) close(); }}
  onkeydowncapture={(e) => { if (open && !sheet && e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); close(true); } }}
/>

{#snippet face(id: string)}
  <span class="face">
    {#if faces.get(id)}<img src="/api/clips/{faces.get(id)}/thumb" alt="" loading="lazy" />{:else}<Icon name="gamepad" size={17} />{/if}
  </span>
{/snippet}

{#snippet list()}
  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div class="list" class:insheet={sheet} onkeydown={key} style="--rows: {rows.length + 1}">
    {#if searching}
      <label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Find a game" aria-label="Find a game" autocomplete="off" bind:value={q} /></label>
    {/if}
    <div class="rows" use:flow>
      {#if !words.length}
        <button class="g" class:on={!v.game} aria-pressed={!v.game} onclick={() => pick('')}>
          <span class="face"><Icon name="grid" size={17} /></span><span class="name">All games</span><span class="n">{all.length}</span>
          <span class="tick">{#if !v.game}<Icon name="check" size={18} />{/if}</span>
        </button>
      {/if}
      {#each shown as g (g.id)}
        <button class="g" class:on={v.game === g.id} aria-pressed={v.game === g.id} onclick={() => pick(g.id)}>
          {@render face(g.id)}<span class="name" translate={g.id === NO_GAME ? undefined : 'no'}>{g.name}</span><span class="n">{g.n}</span>
          <span class="tick">{#if v.game === g.id}<Icon name="check" size={18} />{/if}</span>
        </button>
      {/each}
    </div>
    {#if !shown.length}<p in:appear class="dim nothing">No game matches.</p>{/if}
  </div>
{/snippet}

<div class="wrap" bind:this={box}>
  <button bind:this={button} class="btn pick" class:set={!!v.game} aria-haspopup="dialog" aria-expanded={open} aria-label="Game: {now?.name ?? 'All games'}" data-raw={now && now.id !== NO_GAME ? true : undefined} onclick={toggle}>
    {#key v.game}<span in:appear class="now">
      {#if now}{@render face(now.id)}{:else}<Icon name="gamepad" size={20} />{/if}
      <span class="name" translate={now && now.id !== NO_GAME ? 'no' : undefined}>{now?.name ?? 'All games'}</span>
    </span>{/key}
    <span class="n">{now?.n ?? all.length}</span>
    <span class="turn" class:up={open}><Icon name="down" size={17} /></span>
  </button>
  {#if open && !sheet}
    <div class="drop panel" role="dialog" aria-label="Game" use:ready in:growIn={{ from: 0.95, duration: 240 }} out:shrinkOut={{ to: 0.96, duration: 160 }}>{@render list()}</div>
  {/if}
</div>

<Sheet open={open && sheet} onclose={() => close()} title="Game">{@render list()}</Sheet>

<style>
  .wrap { position: relative; flex: 0 1 280px; min-width: 200px; }
  .pick { width: 100%; gap: 10px; padding: 0 13px; text-align: left; text-transform: none; letter-spacing: 0; }
  .pick.set { border-color: var(--accent); }
  .now { display: flex; align-items: center; gap: 10px; flex: 1; min-width: 0; }
  .name { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 15px; font-weight: 600; }
  .n { color: var(--dim); font-size: 13.5px; font-variant-numeric: tabular-nums; }
  .turn { display: grid; color: var(--dim); transition: rotate 0.25s var(--ease); }
  .turn.up { rotate: 180deg; }
  .face {
    flex: none;
    display: grid;
    place-items: center;
    width: 48px;
    height: 27px;
    border-radius: 5px;
    overflow: hidden;
    background: var(--panel-hi);
    color: var(--dim);
  }
  .face img { width: 100%; height: 100%; object-fit: cover; }
  .drop {
    position: absolute;
    z-index: 40;
    top: calc(100% + 8px);
    left: 0;
    width: max(100%, 320px);
    border-radius: var(--radius-lg);
    background: var(--panel);
    box-shadow: 0 18px 50px rgba(0, 0, 0, 0.5);
    overflow: hidden;
  }
  .list { display: flex; flex-direction: column; }
  .find { position: relative; display: block; color: var(--dim); padding: 10px 10px 6px; }
  .find :global(svg) { position: absolute; left: 23px; top: 23px; pointer-events: none; }
  .find .input { width: 100%; min-height: 44px; padding-left: 40px; color: var(--text); font-size: 16px; }
  .rows { padding: 6px; }
  .drop .rows { max-height: min(400px, 52vh); overflow-y: auto; overscroll-behavior: contain; }
  .g {
    display: flex;
    align-items: center;
    gap: 12px;
    width: 100%;
    min-height: 44px;
    padding: 0 10px;
    border-radius: var(--radius);
    text-align: left;
  }
  .g.on { color: var(--accent-text); }
  .tick { flex: none; width: 18px; display: grid; }
  @media (hover: hover) {
    .g:hover { background: var(--panel-hi); }
  }
  .g:active { background: var(--panel-hi); }
  .nothing { margin: 0; padding: 14px 18px 20px; }
  /* The sheet keeps its height while the list gets shorter, so the search box stays above the keyboard. */
  .insheet { min-height: min(68vh, calc(var(--rows) * 52px + 12px)); }
  .insheet .find { position: sticky; top: -6px; z-index: 1; margin: 0 -4px; padding: 6px 4px 8px; background: var(--panel); }
  .insheet .find :global(svg) { left: 17px; top: 19px; }
  .insheet .rows { padding: 0; margin: 0 -6px; }
  .insheet .g { min-height: 52px; }
  .insheet .face { width: 58px; height: 33px; }
  @media (max-width: 599px) { .wrap { flex: 1 1 200px; } }
</style>
