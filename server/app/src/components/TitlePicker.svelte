<script lang="ts" module>
  import type { Item, Ticket } from '../lib/api';
  import type { By } from '../lib/social.svelte';
  type Why = { kind: 'loved' | 'all' | 'each' | 'liked' | 'listed' | 'rated'; /** Null is you. */ who: (string | null)[]; me: boolean; titles: string[] };
  type Picked = { item: Item; why: Why | null };
  type Picks = { people: By[]; picks: Picked[]; again: Picked[]; few: boolean };
  export type Pick = { id: string; title: string; year?: number | null; poster?: string | null; kind: 'movie' | 'show'; item?: Item; ticket?: Ticket };
</script>

<script lang="ts">
  // Picking a movie or show, by its artwork: to send, to review, for a list or your page. Opens with what
  // you saw last. For a watch party (`party`) it opens with what everyone in it will probably enjoy instead.
  import { api } from '../lib/api';
  import { fresh, paths, peek } from '../lib/cache';
  import { app } from '../lib/store.svelte';
  import { tileColor } from '../lib/themes';
  import { appear, flow, fold } from '../lib/motion';
  import { swiping } from '../lib/swipe.svelte';
  import { sideways } from '../lib/sideways';
  import Avatar from './Avatar.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import PeoplePicker from './PeoplePicker.svelte';
  import Sheet from './Sheet.svelte';

  let { open, title, party, group, had, onpick, onswipe, onclose }: { open: boolean; title: string; /** Who you watch with. They can be changed in the window. */ party?: string[]; /** The group in Messages it is for: then it's for everyone in it. */ group?: string; /** For picking several: what is in already gets a mark, and picking it again takes it out. */ had?: string[]; onpick: (p: Pick, to: string[]) => void; /** A round of swiping opens over where this was. */ onswipe?: () => void; onclose: () => void } = $props();

  let q = $state('');
  let found = $state.raw<Pick[] | null>(null);
  let tickets = $state.raw<Ticket[]>([]);
  const recent = $derived.by(() => {
    const seen = new Set<string>();
    return tickets.filter((t) => t.when && !seen.has(t.itemId) && seen.add(t.itemId)).slice(0, 15).map((t): Pick => ({ id: t.itemId, title: t.title, year: t.year, poster: t.poster, kind: 'movie', ticket: t }));
  });

  // ---- for a party ----
  let to = $state<string[]>([]);
  let asking = $state(false);
  let picks = $state.raw<Picks | null>(null);
  let busy = $state(false);
  let failed = $state(false);
  let front = $state(0);
  const hero = $derived(picks?.picks.length ? picks.picks[front % picks.picks.length] : null);
  const rest = $derived(picks?.picks.filter((p) => p !== hero) ?? []);
  const many = $derived((picks?.people.length ?? 1) - 1);
  const from = (i: Item): Pick => ({ id: i.id, title: i.title, year: i.year, poster: i.poster, kind: i.kind as 'movie' | 'show', item: i });
  function why(w: Why | null): string {
    if (!w) return '';
    const other = w.who.find((n) => n !== null) ?? '';
    switch (w.kind) {
      case 'loved':
        return w.who.length === many + 1 && many > 0 ? (many === 1 ? 'You both loved it' : 'You all loved it') : w.me ? 'You loved it' : w.who.length > 1 ? `Loved by ${w.who.length} of you` : `${other} loved it`;
      case 'all':
        return many === 1 ? `Because you both liked ${w.titles[0]}` : `Because you all liked ${w.titles[0]}`;
      case 'each':
        return `You liked ${w.titles[0]}, ${other} liked ${w.titles[1]}`;
      case 'liked':
        return w.me ? `Because you liked ${w.titles[0]}` : `Because ${other} liked ${w.titles[0]}`;
      case 'listed':
        return 'On your watchlist';
      default:
        return 'Well rated';
    }
  }
  let starting = $state(false);
  async function swipe() {
    starting = true;
    try {
      await swiping.start(to, group);
      onclose();
      onswipe?.();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      starting = false;
    }
  }
  let asked = '';
  async function suggest(people: string[]) {
    const path = `/api/parties/picks?with=${people.map(encodeURIComponent).join(',')}${group ? `&group=${encodeURIComponent(group)}` : ''}`;
    asked = path;
    failed = false;
    const had = peek<Picks>(path);
    if (had) picks = had;
    front = 0;
    busy = !had;
    try {
      const got = await fresh<Picks>(path);
      if (got && asked === path) picks = got.data;
    } catch {
      if (asked === path) failed = true;
    } finally {
      if (asked === path) busy = false;
    }
  }
  $effect(() => { if (open && party) void suggest([...to].sort()); });

  $effect.pre(() => {
    if (!open) return;
    q = '';
    found = null;
    if (party) {
      to = [...party];
      asking = false;
      return;
    }
    tickets = peek<Ticket[]>(paths.tickets) ?? [];
    fresh<Ticket[]>(paths.tickets).then((r) => { if (r) tickets = r.data; }).catch(() => {});
  });
  let timer = 0;
  function typed() {
    clearTimeout(timer);
    const words = q.trim();
    if (words.length < 2) return void (found = null);
    timer = window.setTimeout(async () => {
      try {
        const got = await api.search(words);
        if (words === q.trim()) found = got.filter((i) => (i.kind === 'movie' || i.kind === 'show') && !i.notInLibrary).slice(0, 30).map(from);
      } catch (e) {
        app.notify((e as Error).message, 'error');
      }
    }, 180);
  }
</script>

{#snippet tile(p: Pick, reason?: string)}
  <button type="button" class="tile" class:in={had?.includes(p.id)} aria-pressed={had ? had.includes(p.id) : undefined} onclick={() => onpick(p, to)} aria-label={p.title} data-raw>
    <span class="art chamfer" data-tilt style="--tile: {tileColor(p.title, app.theme)}">
      <span class="gen" translate="no">{p.title}</span>
      {#if p.poster}<Cover src={p.poster} />{/if}
      {#if had?.includes(p.id)}<span in:appear class="mark"><Icon name="check" size={16} /></span>{/if}
    </span>
    <span class="t" translate="no">{p.title}</span>
    {#if reason}<span class="dim s">{reason}</span>{:else}<span class="dim s one">{#if p.year}<span translate="no">{p.year}</span>{/if}<span>{p.kind === 'movie' ? 'Movie' : 'Show'}</span></span>{/if}
  </button>
{/snippet}

<Sheet {open} {onclose} {title} big>
  <div class="box">
    {#if party}
      <div class="who">
        {#each picks?.people ?? [] as p (p.id)}
          <span class="p" in:appear><Avatar account={p} size={30} /><span class="n" translate={p.id === app.account?.id ? undefined : 'no'}>{p.id === app.account?.id ? 'You' : p.name}</span></span>
        {/each}
        {#if !group}<button type="button" class="btn small" aria-expanded={asking} aria-label={asking ? 'Done' : 'Change who’s watching'} onclick={() => (asking = !asking)}><Icon name={asking ? 'check' : 'people'} size={16} />{asking ? 'Done' : 'Change'}</button>{/if}
      </div>
      {#if asking}<div transition:fold class="asking"><PeoplePicker bind:to friends most={11} none="You can invite people once you follow each other." /></div>{/if}
    {/if}
    <label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Search movies and shows" aria-label="Search movies and shows" autocomplete="off" spellcheck="false" bind:value={q} oninput={typed} /></label>

    {#if found}
      <div in:appear class="grid" use:flow>{#each found as p (p.id)}{@render tile(p)}{/each}</div>
      {#if !found.length}<p in:appear class="dim">Nothing in the library by that name.</p>{/if}
    {:else if party}
      <div in:appear class="picks" class:busy={busy && !!picks} aria-busy={busy}>
        {#if hero}
          {#key hero.item.id}
            <section in:appear class="hero chamfer" style="--tile: {tileColor(hero.item.title, app.theme)}">
              {#if hero.item.poster}<div class="back"><Cover src={hero.item.poster} /></div>{/if}
              <div class="shade"></div>
              <button type="button" class="poster" onclick={() => onpick(from(hero.item), to)} tabindex="-1" aria-hidden="true">{#if hero.item.poster}<Cover src={hero.item.poster} />{:else}<span class="gen" translate="no">{hero.item.title}</span>{/if}</button>
              <div class="text">
                <span class="kicker label">{many > 1 ? 'For all of you' : many ? 'For the two of you' : 'For you'}</span>
                <h2 class="label" translate="no">{hero.item.title}</h2>
                <p class="meta dim">{[hero.item.year, hero.item.genres?.slice(0, 2).join(', '), hero.item.durationText].filter(Boolean).join(' · ')}</p>
                {#if hero.why}<p class="why">{why(hero.why)}</p>{/if}
                {#if hero.item.overview}<p class="ov" translate="no">{hero.item.overview}</p>{/if}
              </div>
              <div class="buttons">
                <button type="button" class="btn primary" onclick={() => onpick(from(hero.item), to)}><Icon name="people" size={18} />Watch this one</button>
                {#if rest.length}<button type="button" class="btn" onclick={() => front++}>Another pick</button>{/if}
              </div>
            </section>
          {/key}
          {#if onswipe && to.length}
            <button type="button" class="swipe" disabled={starting} onclick={swipe}>
              <span class="fan" aria-hidden="true">{#each rest.slice(0, 3) as p (p.item.id)}<span>{#if p.item.poster}<Cover src={p.item.poster} />{/if}</span>{/each}</span>
              <span class="st"><b>Can’t decide? Swipe to match</b><span class="dim">{many > 1 ? 'Everyone gets the same covers. The first one you all like wins.' : 'You both get the same covers. The first one you both like wins.'}</span></span>
              <Icon name="forward" size={18} />
            </button>
          {/if}
          {#if rest.length}
            <h4>{many > 1 ? 'More for all of you' : many ? 'More for the two of you' : 'More for you'}</h4>
            <div class="scroll-x row" use:sideways use:flow>{#each rest as p (p.item.id)}{@render tile(from(p.item), why(p.why))}{/each}</div>
          {/if}
        {:else if failed}<p class="dim">Couldn’t find suggestions right now. Search still works.</p>
        {:else if picks}<p class="dim">Nothing left to suggest. Search for a movie or show in the library.</p>
        {:else}<div class="hero skeleton"></div>{/if}
        {#if picks?.again.length}
          <h4>Favorites you share</h4>
          <div class="scroll-x row" use:sideways use:flow>{#each picks.again as p (p.item.id)}{@render tile(from(p.item))}{/each}</div>
        {/if}
        {#if picks?.few && hero}<p class="dim tip">The more movies and shows you rate, the better this gets.</p>{/if}
      </div>
    {:else if recent.length}
      <h4>Seen lately</h4>
      <div class="grid" use:flow>{#each recent as p (p.id)}{@render tile(p)}{/each}</div>
    {:else}<p class="dim">Search for a movie or show in the library.</p>{/if}
  </div>
</Sheet>

<style>
  .mark { position: absolute; top: 6px; right: 6px; z-index: 2; width: 26px; height: 26px; display: grid; place-items: center; border-radius: 50%; background: var(--accent); color: var(--on-accent); }
  .box { min-height: min(62vh, 560px); }
  .find { position: relative; display: block; color: var(--dim); }
  .find :global(svg) { position: absolute; left: 13px; top: 15px; }
  .find .input { padding-left: 40px; color: var(--text); background: var(--panel-hi); }
  h4 { margin: 22px 2px 10px; font-size: 16px; font-weight: 700; }
  p { margin: 18px 6px; }

  .who { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 14px; margin: 0 2px 14px; min-height: 38px; }
  .p { display: inline-flex; align-items: center; gap: 8px; font-weight: 600; font-size: 14.5px; min-width: 0; }
  .n { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 14ch; }
  .who .btn { margin-left: auto; }
  .asking { margin-bottom: 14px; padding: 0 8px; }

  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(124px, 1fr)); gap: 18px 14px; margin-top: 16px; }
  h4 + .grid { margin-top: 0; }
  .row { display: flex; gap: 14px; margin: 0 -18px; padding: 4px 18px 8px; }
  .row .tile { flex: none; width: 132px; }
  .tile { display: flex; flex-direction: column; gap: 3px; min-width: 0; text-align: left; transition: transform 0.25s var(--ease); }
  .tile:active { transform: scale(0.975); }
  .art { position: relative; width: 100%; aspect-ratio: 2 / 3; margin-bottom: 4px; border-radius: var(--radius); overflow: hidden; background: var(--tile); border: var(--hairline) solid var(--line); box-shadow: 0 10px 24px -14px rgba(0, 0, 0, 0.8); }
  .art :global(.cover > img) { position: absolute; inset: 0; }
  .gen { position: absolute; inset: 0; display: flex; align-items: flex-end; padding: 12px; color: #fff; font-weight: 700; font-size: 15px; line-height: 1.15; background: radial-gradient(120% 90% at 20% 0%, color-mix(in srgb, var(--tile) 70%, white 18%), var(--tile) 55%, color-mix(in srgb, var(--tile) 70%, black) 100%); }
  .t { font-weight: 600; font-size: 14px; line-height: 1.25; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .s { font-size: 12.5px; line-height: 1.35; display: -webkit-box; -webkit-line-clamp: 3; line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
  .s.one { display: block; }
  .s > span + span::before { content: '·'; margin: 0 5px; }
  @media (hover: hover) { .tile:hover .t { color: var(--bright); } }

  .picks { margin-top: 16px; transition: opacity 0.2s; }
  .picks.busy { opacity: 0.55; }
  .hero { position: relative; isolation: isolate; overflow: hidden; display: grid; grid-template-columns: 168px 1fr; grid-template-rows: 1fr auto; gap: 14px 22px; padding: 20px; min-height: 292px; border-radius: var(--radius-lg); border: var(--hairline) solid var(--line); background: var(--tile); }
  .back { position: absolute; inset: -12%; z-index: -2; filter: blur(28px) saturate(1.35) brightness(0.7); }
  .shade { position: absolute; inset: 0; z-index: -1; background: linear-gradient(to right, color-mix(in srgb, var(--bg) 55%, transparent), color-mix(in srgb, var(--bg) 78%, transparent)); }
  .poster { position: relative; grid-row: 1 / 3; align-self: center; width: 100%; aspect-ratio: 2 / 3; overflow: hidden; border-radius: var(--radius); box-shadow: 0 24px 50px -16px rgba(0, 0, 0, 0.9); }
  .text { min-width: 0; align-self: center; }
  .kicker { font-size: 12px; font-weight: 700; letter-spacing: 0.14em; text-transform: uppercase; color: var(--accent-text); }
  h2 { margin: 6px 0; font-size: 30px; line-height: 1.08; font-weight: 800; overflow-wrap: anywhere; }
  .hero p { margin: 0 0 8px; }
  .meta { font-size: 14px; }
  .why { font-weight: 600; font-size: 15px; line-height: 1.4; }
  .ov { font-size: 14.5px; line-height: 1.45; display: -webkit-box; -webkit-line-clamp: 3; line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; color: color-mix(in srgb, var(--text) 85%, transparent); }
  .buttons { position: relative; display: flex; flex-wrap: wrap; gap: 10px; }
  .swipe { display: flex; align-items: center; gap: 16px; width: 100%; margin-top: 14px; padding: 12px 16px; border: 1px solid var(--line); border-radius: var(--radius-lg); background: var(--panel-hi); text-align: left; transition: border-color 0.2s, opacity 0.2s; }
  .swipe:disabled { opacity: 0.6; }
  @media (hover: hover) { .swipe:hover { border-color: color-mix(in srgb, var(--accent) 65%, transparent); } }
  .fan { flex: none; position: relative; width: 74px; height: 56px; }
  .fan > span { position: absolute; left: 20px; top: 2px; width: 35px; aspect-ratio: 2 / 3; border-radius: 5px; overflow: hidden; background: var(--panel); box-shadow: 0 3px 10px rgba(0, 0, 0, 0.5); transition: transform 0.3s var(--ease); }
  .fan > span:nth-child(1) { transform: translateX(-15px) rotate(-11deg); }
  .fan > span:nth-child(2) { transform: translateX(15px) rotate(11deg); }
  .fan > span:nth-child(3) { z-index: 1; }
  @media (hover: hover) { .swipe:hover .fan > span:nth-child(1) { transform: translateX(-20px) rotate(-15deg); } .swipe:hover .fan > span:nth-child(2) { transform: translateX(20px) rotate(15deg); } }
  .st { flex: 1; min-width: 0; display: grid; gap: 3px; font-size: 15.5px; }
  .st .dim { font-size: 13.5px; line-height: 1.4; }
  .tip { font-size: 13.5px; margin: 16px 2px 0; }

  @media (max-width: 599.9px) {
    .grid { grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 16px 10px; }
    .row { margin: 0 -16px; padding-inline: 16px; gap: 12px; }
    .row .tile { width: 116px; }
    .hero { grid-template-columns: 108px 1fr; gap: 14px; padding: 14px; min-height: 236px; }
    .poster { grid-row: 1; }
    .buttons { grid-column: 1 / 3; }
    .buttons .btn { flex: 1 1 auto; padding-inline: 12px; white-space: nowrap; }
    h2 { font-size: 22px; }
    .ov { display: none; }
  }
</style>
