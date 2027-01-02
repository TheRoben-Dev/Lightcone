<script lang="ts">
  // The Ballot Box: what should come to Lightcone (requests, most wanted first) and what can go (the admins' polls).
  // Everyone votes; admins answer, and only they see who wants what.
  import { untrack } from 'svelte';
  import { api, type Discover, type MediaRequest } from '../lib/api';
  import { fresh, peek } from '../lib/cache';
  import { seasonList } from '../lib/actions';
  import { locale } from '../lib/i18n.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import { notices } from '../lib/notices.svelte';
  import { ballot } from '../lib/places';
  import { requests } from '../lib/requests.svelte';
  import { app, itemPath } from '../lib/store.svelte';
  import { tv } from '../lib/tv';
  import CaseBundle from '../components/CaseBundle.svelte';
  import Cover from '../components/Cover.svelte';
  import Icon from '../components/Icon.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import PollCard from '../components/PollCard.svelte';
  import RequestFinder from '../components/RequestFinder.svelte';
  import VoteButton from '../components/VoteButton.svelte';

  let info = $state.raw<Discover | null>(peek<Discover>('/api/discover') ?? null);
  let answered = $state(false);
  let shown = $state(20);
  let polls = $state<HTMLElement>();
  $effect(() => {
    void app.dirty;
    void requests.load();
    untrack(() => void notices.refresh(true));
    fresh<Discover>('/api/discover').then((r) => { if (r) info = r.data; }).catch(() => {});
  });

  const top = $derived(requests.open[0]);
  const rest = $derived(requests.open.slice(1, shown));
  const most = $derived(Math.max(1, ...requests.open.map((r) => r.votes)));
  const open = $derived(notices.polls.filter((p) => p.open));
  const past = $derived(notices.polls.filter((p) => !p.open));
  const waiting = $derived(open.find((p) => !p.mine));
  const day = (d: string) => new Date(d).toLocaleDateString(locale(), { dateStyle: 'medium' });
  const see = (r: MediaRequest) => app.navigate(itemPath(r.itemId));

  async function close(r: MediaRequest, status: 'declined' | 'available' | 'removed') {
    try {
      await api.closeRequest(r.id, status);
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

{#snippet facts(r: MediaRequest)}
  <span class="facts dim">{#if r.year}<span translate="no">{r.year}</span>{/if}<span>{r.kind === 'movie' ? 'Movie' : 'TV show'}</span>{#if r.seasons.length}<span>{seasonList(r.seasons).replace('s', 'S')}</span>{/if}<span>{day(r.asked)}</span></span>
  {#if r.people.length}<span class="facts dim" translate="no">{r.people.join(', ')}</span>{/if}
{/snippet}
{#snippet admin(r: MediaRequest)}
  {#if app.isAdmin}<span class="acts"><button onclick={() => close(r, 'available')}>Mark added</button><button onclick={() => close(r, 'declined')}>Decline</button></span>{/if}
{/snippet}

<PageHeader title={ballot.label} />
<div class="box">
  {#if waiting}
    <button transition:fold class="strip panel" onclick={() => polls?.scrollIntoView({ behavior: 'smooth', block: 'start' })}>
      <Icon name="ballot" size={22} /><span><b>A poll is waiting for your vote</b></span><Icon name="down" size={18} />
    </button>
  {/if}

  <section class="wants">
    <h2 class="label">What should come next?</h2>
    <p class="dim lead">Ask for a movie or show that isn’t in Lightcone, and vote for what others asked for. The most wanted are on top, and you’ll hear when one you voted for is here.</p>
    {#if info?.ready}<RequestFinder />
    {:else if info && app.isAdmin}<button class="strip always panel" onclick={() => app.navigate('/settings/server')}><Icon name="search" size={22} /><span><b>Connect the free movie database</b><span class="dim">Then everyone can search for titles and request them.</span></span><Icon name="forward" size={16} /></button>{/if}

    {#if requests.error && !requests.all}
      <p in:appear class="dim none">{requests.error}</p>
    {:else if requests.all && !top}
      <div in:appear class="none dim"><Icon name="film" size={30} /><p>No open requests. Be the first to ask for something.</p></div>
    {:else if top}
      {#key top.id}
        <article class="top" in:appear>
          <button class="big" onclick={() => see(top)} aria-label={top.title} data-raw><CaseBundle covers={[top.poster ?? '']} single /></button>
          <div>
            <span class="kicker label">Most wanted</span>
            <h3><button onclick={() => see(top)} translate="no">{top.title}</button></h3>
            {@render facts(top)}
            <div class="go"><VoteButton r={top} /></div>
            {@render admin(top)}
          </div>
        </article>
      {/key}
      <ol use:flow>
        {#each rest as r, i (r.id)}
          <li>
            <span class="rank" aria-hidden="true" translate="no">{i + 2}</span>
            <button class="pic" onclick={() => see(r)} aria-label={r.title} data-raw>{#if r.poster}<Cover src={r.poster} />{/if}</button>
            <div class="txt">
              <button class="name" onclick={() => see(r)} translate="no">{r.title}</button>
              {@render facts(r)}
              <span class="bar" aria-hidden="true"><i style="transform: scaleX({r.votes / most})"></i></span>
              {@render admin(r)}
            </div>
            <VoteButton {r} small={app.size === 'compact'} />
          </li>
        {/each}
      </ol>
      {#if requests.open.length > shown}<button transition:fold class="btn ghost" onclick={() => (shown += 20)}>Show more</button>{/if}
    {/if}

    {#if requests.closed.length}
      <button class="more" aria-expanded={answered} onclick={() => (answered = !answered)}>{answered ? 'Hide answered' : `Show answered (${requests.closed.length})`}</button>
      {#if answered}
        <div transition:fold>
          <ol class="old" use:flow>
            {#each requests.closed as r (r.id)}
              <li>
                <button class="pic" onclick={() => see(r)} aria-label={r.title} data-raw>{#if r.poster}<Cover src={r.poster} />{/if}</button>
                <div class="txt"><button class="name" onclick={() => see(r)} translate="no">{r.title}</button><span class="facts dim"><span>{r.status === 'available' ? 'In Lightcone' : 'Declined'}</span><span>{day(r.closed ?? r.asked)}</span></span></div>
                <button class="btn round ghost" onclick={() => close(r, 'removed')} aria-label="Remove {r.title} from the list"><Icon name="trash" size={18} /></button>
              </li>
            {/each}
          </ol>
        </div>
      {/if}
    {/if}
  </section>

  <section class="goes" bind:this={polls}>
    <h2 class="label">What can go?</h2>
    <p class="dim lead">When the server runs out of room, an admin opens a poll with titles that could make way. Your vote is advice: nothing is deleted by voting, and how others voted shows once you’ve voted yourself.</p>
    {#each open as p (p.id)}<PollCard poll={p} />{/each}
    {#if notices.got && !open.length}<p in:appear class="panel quiet dim">No poll right now. You’ll get a notification when there is one.</p>{/if}
    {#if app.isAdmin && !tv.on && notices.got && !open.length}
      <button transition:fold class="strip always panel" onclick={() => (notices.asking = true)}>
        <Icon name="disk" size={22} /><span><b>Ask what to remove</b><span class="dim">Everyone votes on titles you pick, with their size and views.</span></span><Icon name="forward" size={16} />
      </button>
    {/if}
    {#each past as p (p.id)}<PollCard poll={p} />{/each}
  </section>
</div>

<style>
  .box { display: grid; grid-template-columns: minmax(0, 1fr); gap: 34px; padding: 0 var(--gutter) 40px; }
  section { display: grid; grid-template-columns: minmax(0, 1fr); align-content: start; gap: 14px; scroll-margin-top: 20px; }
  h2 { margin: 0; font-size: 21px; }
  .lead { margin: -6px 0 2px; max-width: 62ch; font-size: 15px; line-height: 1.5; }
  .strip { display: flex; align-items: center; gap: 14px; width: 100%; padding: 14px 16px; border-radius: var(--radius-lg); text-align: left; }
  .strip > span { flex: 1; min-width: 0; display: grid; gap: 2px; }
  .strip b { font-size: 15.5px; font-weight: 600; }
  .strip .dim { font-size: 13px; line-height: 1.4; }
  .strip:not(.always) { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .quiet { margin: 0; padding: 18px; border-radius: var(--radius-lg); font-size: 14.5px; line-height: 1.45; }
  .none { display: grid; justify-items: center; gap: 10px; padding: 34px 20px; text-align: center; }
  .none p { margin: 0; }

  .top { display: grid; grid-template-columns: 168px minmax(0, 1fr); align-items: center; gap: 28px; padding: 16px 0 10px; }
  .kicker { font-size: 13.5px; font-weight: 600; color: var(--accent-text); }
  h3 { margin: 4px 0 8px; font-size: clamp(28px, 3.4vw, 44px); font-weight: 800; line-height: 1.04; letter-spacing: -0.02em; }
  h3 button { font: inherit; letter-spacing: inherit; text-align: left; overflow-wrap: anywhere; }
  .go { margin-top: 16px; }
  .facts { display: flex; flex-wrap: wrap; font-size: 13.5px; line-height: 1.45; }
  .facts > span { white-space: nowrap; }
  .facts > span:not(:last-child)::after { content: '·'; margin: 0 6px; }
  .acts { display: flex; flex-wrap: wrap; gap: 0 18px; }
  .acts button { min-height: 34px; color: var(--accent-text); font-size: 13.5px; font-weight: 600; }
  .top .acts { margin-top: 8px; }

  ol { list-style: none; margin: 0; padding: 0; }
  li { display: flex; align-items: center; gap: 16px; padding: 12px 0; }
  li + li { border-top: 1px solid color-mix(in srgb, var(--line) 70%, transparent); }
  .rank { flex: none; width: 42px; font-family: 'League Gothic', var(--font); font-size: 46px; line-height: 1; text-align: center; color: color-mix(in srgb, var(--text) 38%, transparent); }
  .pic { flex: none; width: 58px; aspect-ratio: 2 / 3; border-radius: 7px; overflow: hidden; background: var(--panel-hi); }
  .pic :global(img) { display: block; width: 100%; height: 100%; object-fit: cover; }
  .txt { flex: 1; min-width: 0; display: grid; justify-items: start; gap: 2px; }
  .name { font-size: 16.5px; font-weight: 650; line-height: 1.25; text-align: left; overflow-wrap: anywhere; }
  .bar { width: min(100%, 340px); height: 5px; margin-top: 6px; border-radius: 3px; background: rgba(var(--text-rgb), 0.1); overflow: hidden; }
  .bar i { display: block; height: 100%; border-radius: 3px; background: var(--accent); transform-origin: left; transition: transform 0.45s var(--ease); }
  .more { justify-self: start; min-height: 40px; color: var(--accent-text); font-size: 14px; font-weight: 600; }

  /* Room for both at once: the poll stands beside the requests, and needs no pointer to it. */
  @media (min-width: 1160px) {
    .box { grid-template-columns: minmax(0, 1fr) minmax(360px, 420px); gap: 48px; }
    .strip:not(.always) { display: none; }
    :global(html.tv) .box { grid-template-columns: minmax(0, 1fr) 380px; gap: 32px; }
    :global(html.tv) .top { grid-template-columns: 120px minmax(0, 1fr); gap: 22px; }
    :global(html.tv) h3 { font-size: 30px; }
  }
  @media (max-width: 599.9px) {
    .top { grid-template-columns: 112px minmax(0, 1fr); gap: 18px; }
    li { gap: 11px; }
    .rank { width: 24px; font-size: 32px; }
    .pic { width: 50px; }
  }
</style>
