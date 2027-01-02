<script lang="ts">
  // What an anime's page has on top of a show's or a movie's: its story arcs with every episode by its
  // number, and its seasons and movies in one watch order.
  import { sideways } from '../lib/sideways';
  import { appear, fold } from '../lib/motion';
  import { tick } from 'svelte';
  import { api } from '../lib/api';
  import { animeChoice, type AnimeTitle, type Step } from '../lib/anime';
  import { requestTitle, withdrawRequest } from '../lib/actions';
  import { app, itemPath } from '../lib/store.svelte';
  import { tileColor } from '../lib/themes';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';

  let { id, title, guide, nextId, onseason }: { id: string; title: string; guide: AnimeTitle; nextId?: string | null; onseason?: (n: number) => void } = $props();

  // ---- arcs ----
  const eps = $derived(guide.episodes ?? []);
  const next = $derived(eps.find((e) => e.id && e.id === nextId)?.n ?? null);
  let picked = $state<number | null>(null);
  const arcs = $derived(guide.arcs ?? []);
  const arc = $derived(arcs.find((a) => a.first === picked) ?? arcs.find((a) => next != null && next >= a.first && next <= a.last) ?? arcs[0]);
  const inArc = $derived(arc ? eps.filter((e) => e.n >= arc.first && e.n <= arc.last) : []);
  const filler = $derived(eps.filter((e) => e.filler && e.id).length);
  const count = (a: { first: number; last: number }) => (a.first === a.last ? `Episode ${a.first}` : `${a.first}–${a.last}`);
  let strip = $state<HTMLElement | null>(null);
  $effect(() => {
    if (!strip || !arc) return;
    void tick().then(() => {
      const on = strip?.querySelector<HTMLElement>('.on');
      if (strip && on) strip.scrollLeft = on.offsetLeft - strip.offsetLeft - 16;
    });
  });
  const say = (e: { n: number; title: string; filler: boolean; watched: boolean; id?: string | null }) =>
    `${e.n}. ${e.title}`;
  let busy = $state(false);
  async function flipFiller() {
    if (busy) return;
    busy = true;
    try {
      await animeChoice({ id, skipFiller: !guide.skipFiller });
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
    busy = false;
  }

  // ---- watch order ----
  const steps = $derived(guide.order);
  const only = $derived(arcs.length > 0);
  function open(s: Step) {
    if (s.kind === 'movie') app.navigate(itemPath(s.id ?? s.request!));
    else if (s.owned && s.season != null) onseason ? onseason(s.season) : guide.showId && app.navigate(itemPath(guide.showId));
    else if (s.request) void ask(s);
  }
  async function ask(s: Step) {
    if (busy || !s.request) return;
    busy = true;
    if (s.requested) await withdrawRequest(s.request);
    else await requestTitle(s.request, s.kind === 'season' ? title : s.title, s.kind === 'season' && s.season ? [s.season] : []);
    busy = false;
  }
</script>

{#if arc}
  <section transition:fold class="arcs">
    <div class="head">
      <h2 class="label">Story arcs</h2>
      {#if filler}
        <button transition:fold class="chip" class:on={guide.skipFiller} aria-pressed={guide.skipFiller} disabled={busy} onclick={flipFiller}>
          {#if guide.skipFiller}<Icon name="check" size={16} />{filler === 1 ? '1 filler episode skipped' : `${filler} filler episodes skipped`}{:else}Skip filler{/if}
        </button>
      {/if}
    </div>
    <div class="scroll-x strip" use:sideways bind:this={strip}>
      {#each arcs as a (a.first)}
        <button class="arc" class:on={a === arc} aria-pressed={a === arc} onclick={() => (picked = a.first)}>
          {#if a.name}<span in:appear translate="no">{a.name}</span>{:else}<span in:appear>Episodes</span>{/if}
          <small>{count(a)}</small>
        </button>
      {/each}
    </div>
    <div class="nums">
      {#each inArc as e (e.n)}
        <button
          class="ep" class:w={e.watched} class:f={e.filler} class:skip={e.filler && guide.skipFiller && !e.watched} class:nx={e.n === next} class:gone={!e.id}
          disabled={!e.id} title={say(e)} aria-label={say(e)} data-raw translate="no"
          onclick={() => e.id && app.navigate(`/play/${encodeURIComponent(e.id)}`)}>{e.n}</button>
      {/each}
    </div>
    <div class="key">
      {#if inArc.some((e) => e.watched)}<span transition:fold><i class="w"></i>Watched</span>{/if}
      {#if inArc.some((e) => e.n === next)}<span transition:fold><i class="nx"></i>Up next</span>{/if}
      {#if inArc.some((e) => e.filler)}<span transition:fold><i class="f"></i>Filler, not in the manga</span>{/if}
      {#if inArc.some((e) => !e.id)}<span transition:fold><i class="gone"></i>Not in Lightcone</span>{/if}
    </div>
    {#if guide.newer}<p transition:fold class="credit">{guide.newer === 1 ? '1 newer episode is in the list below' : `${guide.newer} newer episodes are in the list below`}</p>{/if}
    <p class="credit">Arcs and filler from <a href="https://skipthefiller.com" target="_blank" rel="noopener" translate="no">SkipTheFiller</a> (CC BY 4.0)</p>
  </section>
{/if}

{#if steps.length > 1 || (only && steps.length)}
  <section transition:fold class="order">
    <div class="head">
      <h2 class="label">{only ? 'Movies in this series' : 'Watch order'}</h2>
      {#if !only}<span transition:fold class="dim">Seasons and movies together</span>{/if}
    </div>
    <ol>
      {#each steps as s, i (i)}
        <li class:next={s.next && !only} class:off={!s.owned}>
          {#if !only}<span transition:fold class="n">{i + 1}</span>{/if}
          <button class="what" onclick={() => open(s)}>
            <span class="pic" style="--tile: {tileColor(s.title, app.theme)}">{#if s.poster}<Cover src={s.poster} />{/if}</span>
            <span class="txt">
              <strong translate="no">{s.title}</strong>
              <span class="dim">
                <b>{s.kind === 'movie' ? 'Movie' : `Season ${s.season}`}</b>{#if s.year}{` · ${s.year}`}{/if}
                {#if s.episodes}{' · '}<span in:appear>{s.episodes === 1 ? '1 episode' : `${s.episodes} episodes`}</span>{:else if s.duration}{` · ${s.duration}`}{/if}
                {#if s.episode}{' · '}<span transition:fold>Came out around episode {s.episode}</span>{/if}
              </span>
            </span>
          </button>
          {#if s.owned && s.watched}
            <span in:appear class="done"><Icon name="check" size={16} />{app.size === 'compact' ? '' : 'Watched'}</span>
          {:else if s.owned && s.id}
            <button in:appear class="btn" class:primary={s.next && !only} onclick={() => app.navigate(`/play/${encodeURIComponent(s.id!)}`)}><Icon name="play" size={15} />{s.started ? 'Continue' : 'Play'}</button>
          {:else if s.released || s.requested}
            <button in:appear class="btn" class:asked={s.requested} disabled={busy} onclick={() => ask(s)}>{s.requested ? 'Requested' : 'Request'}</button>
          {:else}
            <span in:appear class="done">Not out yet</span>
          {/if}
        </li>
      {/each}
    </ol>
  </section>
{/if}

<style>
  /* On a ground of their own: the page's artwork behind can be as bright as it likes. */
  section { min-width: 0; margin-bottom: 24px; padding: 12px 16px 16px; border-radius: var(--radius); background: color-mix(in srgb, var(--bg) 72%, transparent); }
  .head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 6px 18px; margin-bottom: 12px; min-height: 40px; }
  h2 { margin: 0; font-size: 19px; font-weight: 700; }
  .dim { color: var(--dim); font-size: 13.5px; }
  .chip { display: inline-flex; align-items: center; gap: 7px; min-height: 40px; padding: 0 15px; border-radius: 999px; border: 1px solid var(--line); background: var(--panel); font-size: 14px; font-weight: 600; }
  .chip.on { background: var(--text); color: var(--bg); }
  .strip { display: flex; gap: 8px; margin: 0 -16px 16px; padding: 0 16px; }
  .arc { flex: none; min-height: 56px; padding: 8px 14px; border-radius: var(--radius); background: var(--panel); font-size: 14px; font-weight: 600; text-align: left; }
  .arc small { display: block; margin-top: 1px; font-size: 12.5px; font-weight: 500; color: var(--dim); font-variant-numeric: tabular-nums; }
  .arc.on { background: var(--text); color: var(--bg); }
  .arc.on small { color: inherit; }
  .nums { display: grid; grid-template-columns: repeat(auto-fill, minmax(48px, 1fr)); gap: 6px; }
  .ep { min-height: 44px; border-radius: 7px; background: var(--panel); font-size: 14px; font-weight: 600; text-align: center; font-variant-numeric: tabular-nums; }
  .w { background: rgba(var(--accent-rgb), 0.26); }
  .f { background: repeating-linear-gradient(-45deg, color-mix(in srgb, var(--text) 20%, transparent) 0 3px, transparent 3px 8px); box-shadow: inset 0 0 0 1px var(--line); }
  .f.w { background: repeating-linear-gradient(-45deg, rgba(var(--accent-rgb), 0.3) 0 3px, transparent 3px 8px); }
  .ep.skip { opacity: 0.6; }
  .nx { background: var(--accent); color: var(--on-accent); }
  .gone { background: none; box-shadow: inset 0 0 0 1px var(--line); color: var(--dim); }
  .ep.gone { cursor: default; opacity: 0.6; }
  @media (hover: hover) { .ep:not(:disabled):hover { outline: 2px solid var(--text); outline-offset: -2px; } .what:hover strong { color: var(--bright); } }
  .key { display: flex; flex-wrap: wrap; gap: 8px 20px; margin-top: 14px; font-size: 13px; color: var(--dim); }
  .key span { display: flex; align-items: center; gap: 7px; }
  .key i { width: 16px; height: 16px; border-radius: 4px; }
  .credit { margin: 10px 0 0; font-size: 12.5px; color: var(--dim); }
  .credit a { text-decoration: underline; }

  ol { list-style: none; margin: 0; padding: 0; display: grid; gap: 4px; }
  .order { padding: 12px 8px 10px; }
  .order .head { padding: 0 8px; margin-bottom: 4px; }
  li { display: flex; align-items: center; gap: 12px; padding: 8px 10px; border-radius: var(--radius); }
  li.next { background: rgba(var(--accent-rgb), 0.17); }
  .n { flex: none; width: 24px; font-size: 21px; font-weight: 800; color: var(--dim); text-align: center; font-variant-numeric: tabular-nums; }
  .next .n { color: var(--accent-text); }
  .what { flex: 1; min-width: 0; display: flex; align-items: center; gap: 14px; text-align: left; }
  .pic { flex: none; width: 48px; height: 72px; border-radius: 5px; overflow: hidden; background: var(--tile); }
  .off .pic { filter: grayscale(1) brightness(0.65); }
  .txt { min-width: 0; }
  .txt strong { display: block; font-size: 15.5px; line-height: 1.3; }
  .txt b { color: var(--text); font-weight: 600; }
  li .btn { flex: none; min-height: 40px; padding: 0 14px; font-size: 14px; }
  .btn.asked { color: var(--accent-text); }
  .done { flex: none; display: inline-flex; align-items: center; gap: 6px; font-size: 13.5px; color: var(--dim); }
</style>
