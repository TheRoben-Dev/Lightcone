<script lang="ts" module>
  // For this visit: what was pulled out of each shelf, and the titles "Pull another" went past.
  const pulled: Record<string, string> = $state({});
  let skip: string[] = $state.raw([]);
  let account = '';
</script>

<script lang="ts">
  // The Watchlist as shelves of DVD cases, with one title taken off them for tonight.
  import { appear, fold } from '../lib/motion';
  import type { Watchlist } from '../lib/api';
  import Avatar from '../components/Avatar.svelte';
  import CaseBundle from '../components/CaseBundle.svelte';
  import Icon from '../components/Icon.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import ShelfRow from '../components/ShelfRow.svelte';
  import { app } from '../lib/store.svelte';
  import { fresh, paths, peek } from '../lib/cache';
  import { clock } from '../lib/i18n.svelte';
  import { longpress } from '../lib/gestures';
  import { menu } from '../lib/menu.svelte';
  import { openItem, play } from '../lib/actions';
  import { bedtime, endsAt, shelves, tonight } from '../lib/shelf';

  if (account !== (app.account?.id ?? '')) {
    account = app.account?.id ?? '';
    skip = [];
    for (const k of Object.keys(pulled)) delete pulled[k];
  }

  let list = $state.raw<Watchlist | null>(peek<Watchlist>(paths.watchlist) ?? null);
  let error = $state('');
  $effect(() => {
    void app.dirty;
    fresh<Watchlist>(paths.watchlist).then((r) => {
      if (r) list = r.data;
      error = '';
    }).catch((e) => (error = e.message));
  });
  // End times count from now.
  let now = $state(Date.now());
  $effect(() => {
    const again = () => { if (document.visibilityState === 'visible') now = Date.now(); };
    const timer = setInterval(again, 30_000);
    document.addEventListener('visibilitychange', again);
    return () => { clearInterval(timer); document.removeEventListener('visibilitychange', again); };
  });

  const about = $derived(list?.about ?? {});
  const trailers = $derived(Number(app.settings?.preShowTrailers ?? 0));
  const by = $derived(bedtime(now, String(app.settings?.usherEndBy ?? '23:00')));
  const pick = $derived(list ? tonight(list.items, about, now, by, trailers, skip) : null);
  const rows = $derived(list ? shelves(list, pick) : []);
  const note = $derived(pick ? about[pick.id] : undefined);
  const end = $derived(pick && pick.kind === 'movie' ? endsAt(pick, now, trailers) : null);
  const facts = $derived(pick ? [pick.year, pick.genres?.slice(0, 2).join(', '), pick.durationText].filter(Boolean).join(' · ') : '');
  const others = $derived(!!list && list.items.filter((i) => i.kind === 'movie' && i.playable || pick?.kind === 'show').length > 1);

  function another() {
    if (!pick || !list) return;
    const all = list.items.filter((i) => i.kind === pick.kind).map((i) => i.id);
    // Been past them all: round again, with this one last.
    skip = all.every((id) => id === pick.id || skip.includes(id)) ? [pick.id] : [...skip, pick.id];
  }
</script>

<PageHeader title="Watchlist" />
{#if list && !pick && !rows.length}
  <div in:appear class="empty panel">
    <h2 class="label">The shelf is empty</h2>
    <p class="dim">Long-press or right-click any movie or show and pick “Add to watchlist”. It gets a place here.</p>
  </div>
{:else if list}
  {#if pick}
    <section class="top" in:appear>
      {#key pick.id}
        <button class="big" in:appear onclick={() => openItem(pick)} use:longpress={() => menu.open(pick)} aria-label={pick.title} data-raw>
          <span class="lean"><CaseBundle covers={[pick.poster ?? '']} single /></span>
        </button>
      {/key}
      <div class="side">
        {#key pick.id}
          <div class="text" in:appear>
            <span class="kicker label">{by == null ? 'Off the shelf today' : 'Off the shelf tonight'}</span>
            <h2 translate="no">{pick.title}</h2>
            <p class="dim"><span translate="no">{facts}</span>{#if end}{#if facts}{' '}{/if}<span class="ends">{by != null && by > now && end > by ? `Ends around ${clock(new Date(end))}, past your usual ${clock(new Date(by))}` : `Ends around ${clock(new Date(end))} if you start now`}</span>{/if}</p>
          </div>
          {#if note?.from}
            <div class="note" in:appear>
              <Avatar account={note.from} size={34} />
              <p><b>{`${note.from.name} sent you this`}</b>{#if note.note}<span translate="no">{note.note}</span>{/if}</p>
            </div>
          {/if}
        {/key}
        <div class="btns">
          {#if pick.playable}
            <button transition:fold class="btn primary" onclick={() => play(pick)}><Icon name="play" size={18} />{pick.position ? 'Resume' : 'Play'}</button>
          {:else}
            <button transition:fold class="btn primary" onclick={() => openItem(pick)}><Icon name="info" size={18} />Details</button>
          {/if}
          {#if others}<button transition:fold class="btn" onclick={another}><Icon name="shuffle" size={18} />Pull another</button>{/if}
          <button class="btn" onclick={() => (app.partying = { item: pick })}><Icon name="people" size={18} />Watch together</button>
        </div>
      </div>
    </section>
  {/if}
  <div in:appear class="unit">
    {#each rows as shelf (shelf.id)}
      <ShelfRow {shelf} {about} {now} {trailers} pulled={pulled[shelf.id]} onpull={(id) => (pulled[shelf.id] = id)} />
    {/each}
  </div>
{:else if error}
  <p in:appear class="dim msg">{error}</p>
{:else}
  <div in:appear class="unit"><div class="skeleton ph"></div></div>
{/if}

<style>
  .msg { padding: 0 var(--gutter); }
  .ph { width: 100%; height: 250px; border-radius: var(--radius); }
  .top {
    display: grid;
    grid-template-columns: 228px minmax(0, 1fr);
    align-items: center;
    column-gap: 36px;
    padding: 2px var(--gutter) 30px;
  }
  .big { perspective: 1000px; }
  .lean { display: block; transform: rotateY(9deg); transition: transform 0.35s var(--ease); }
  @media (hover: hover) { .big:hover .lean { transform: none; } }
  .kicker { font-size: 13.5px; font-weight: 600; color: var(--accent-text); }
  h2 { margin: 5px 0 8px; font-size: clamp(34px, 4.4vw, 54px); font-weight: 800; line-height: 1.02; letter-spacing: -0.022em; overflow-wrap: break-word; }
  p { margin: 0; font-size: 15px; line-height: 1.45; }
  .ends { display: block; }
  .note { display: flex; align-items: center; gap: 12px; margin-top: 16px; max-width: 60ch; }
  .note b { display: block; font-weight: 650; }
  .btns { display: flex; flex-wrap: wrap; gap: 10px; margin-top: 20px; }
  /* Shelves stand side by side while they fit, and their planks meet. */
  .unit {
    --w: 176px;
    --sw: 33px;
    --h: calc(var(--w) * 190 / 135);
    display: flex;
    flex-wrap: wrap;
    row-gap: 22px;
    padding: 0 var(--gutter) 40px;
  }
  :global(html.tv) .unit { --w: 150px; --sw: 32px; }
  .empty { margin: 10px var(--gutter); padding: 26px; text-align: center; }
  .empty h2 { margin: 0 0 6px; font-size: 20px; letter-spacing: 0; }
  @media (max-width: 899.9px) { .top { grid-template-columns: 180px minmax(0, 1fr); column-gap: 26px; } }
  @media (max-width: 599.9px) {
    .top { grid-template-columns: 118px minmax(0, 1fr); column-gap: 18px; padding-bottom: 18px; }
    .side { display: contents; }
    .note, .btns { grid-column: 1 / -1; }
    h2 { font-size: 30px; }
    p { font-size: 14px; }
    .btns { display: grid; grid-template-columns: 1fr 1fr; margin-top: 16px; }
    .btns > :global(.btn) { padding-inline: 10px; }
    .btns > :global(.btn:nth-child(3)) { grid-column: 1 / -1; }
    .unit { --w: 142px; --sw: 32px; padding: 0 0 24px; }
    /* One shelf a row, except that two with a single case share one. */
    .unit > :global(.group) { flex-basis: 100%; }
    .unit > :global(.group.one) { flex-basis: 50%; }
    .unit > :global(.group .stand) { padding-left: var(--gutter); }
    .unit > :global(.group.one .stand) { padding-right: 0; }
    .unit > :global(.group.one .cap) { min-width: 100%; }
    .unit > :global(.group .edge), .unit > :global(.group .cap) { padding-left: calc(var(--gutter) + 2px); }
  }
</style>
