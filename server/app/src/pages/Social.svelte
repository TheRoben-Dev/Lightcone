<script lang="ts">
  // What you and the people you follow shared: clips, scenes, and reviews with their tickets. Nothing from
  // anyone else, and nobody is suggested.
  import { sideways } from '../lib/sideways';
  import { onDestroy, untrack } from 'svelte';
  import type { Item } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { pagePath, social, type Post } from '../lib/social.svelte';
  import { clipView, clipQueue } from '../lib/clips.svelte';
  import { appear, flow, fold, still } from '../lib/motion';
  import { whenNear } from '../lib/more';
  import { tv } from '../lib/tv';
  import AddClips from '../components/AddClips.svelte';
  import Avatar from '../components/Avatar.svelte';
  import Cover from '../components/Cover.svelte';
  import Lists from '../components/Lists.svelte';
  import FindPeople from '../components/FindPeople.svelte';
  import FollowRow from '../components/FollowRow.svelte';
  import Icon from '../components/Icon.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import PostFeed from '../components/PostFeed.svelte';
  import SavefileCard from '../components/SavefileCard.svelte';
  import Sheet from '../components/Sheet.svelte';
  import WatchingNow from '../components/WatchingNow.svelte';
  import TitlePicker from '../components/TitlePicker.svelte';

  const info = $derived(social.info);
  const kinds = $derived<{ id: typeof social.kind; label: string }[]>([{ id: '', label: 'All' }, ...(app.clips ? [{ id: 'clips' as const, label: 'Clips' }] : []), ...(app.clips && (info?.shots || social.kind === 'screenshots') ? [{ id: 'screenshots' as const, label: 'Screenshots' }] : []), ...(info?.scenes || social.kind === 'scenes' ? [{ id: 'scenes' as const, label: 'Scenes' }] : []), { id: 'reviews', label: 'Reviews' }, { id: 'lists', label: 'Lists' }]);
  const list = $derived(social.list(social.kind));
  const posts = $derived<Post[]>(list?.posts ?? []);
  let error = $state('');
  let adder = $state<ReturnType<typeof AddClips> | null>(null);
  let picking = $state(false);
  let adding = $state(false);
  const mayClip = $derived(app.clips && !!clipView.info?.mayShare && !tv.on);

  async function load(hold = false) {
    if (social.kind === 'lists') return;
    try {
      await social.load(social.kind, '', hold);
      error = '';
    } catch (e) {
      error = (e as Error).message;
    }
  }
  $effect(() => {
    void social.kind;
    untrack(() => { void load(); });
  });
  void social.refresh();
  // A clip that was just sent shows here as soon as it is in.
  let sending = clipQueue.list.length;
  $effect(() => {
    const now = clipQueue.list.length;
    if (now < sending) untrack(() => void load());
    sending = now;
  });
  let ticks = 0;
  const timer = setInterval(() => {
    if (document.hidden) return;
    const busy = posts.some((p) => p.type === 'clip' && p.clip.state === 'processing');
    if (busy || ++ticks % 6 === 0) void load(window.scrollY > 200);
  }, 5000);
  onDestroy(() => clearInterval(timer));

  function latest() {
    void load();
    window.scrollTo({ top: 0, behavior: still() ? 'auto' : 'smooth' });
  }
  function review(p: { id: string; title: string; kind: 'movie' | 'show'; item?: Item; ticket?: import('../lib/api').Ticket; poster?: string | null }) {
    picking = false;
    app.review = { item: p.item ?? ({ id: p.id, title: p.title, kind: p.kind, poster: p.poster } as Item), ticket: p.ticket ?? null, rate: true };
  }
  const me = $derived(app.account ? pagePath(app.account.username) : '/');
</script>

<PageHeader title="Social">
  {#snippet actions()}
    {#if app.size !== 'compact' && !tv.on}
      <button class="btn" onclick={() => (picking = true)}><Icon name="star" size={18} />Write a review</button>
      {#if mayClip}<button in:appear class="btn" onclick={() => adder?.choose()}><Icon name="plus" size={18} />Add a clip</button>{/if}
    {/if}
    {#if app.size !== 'compact' && app.account}
      <button class="btn mine" onclick={() => app.navigate(me)}><Avatar account={app.account} size={28} />My page</button>
    {:else if app.account && !tv.on}
      <button class="btn round" onclick={() => (mayClip ? (adding = true) : (picking = true))} aria-label={mayClip ? 'Share something' : 'Write a review'}><Icon name="plus" size={20} /></button>
    {/if}
  {/snippet}
</PageHeader>

<FollowRow />
<WatchingNow offer />

<div class="bar">
  <div class="chips" use:sideways role="radiogroup" aria-label="What to show">
    {#each kinds as k (k.id)}<button class="chip" role="radio" aria-checked={social.kind === k.id} class:on={social.kind === k.id} onclick={() => (social.kind = k.id)}>{k.label}</button>{/each}
  </div>
  <span class="gap"></span>
  <button class="btn ghost round dot" onclick={() => app.navigate('/social/people')} aria-label="People" title="People"><Icon name="people" size={21} /></button>
</div>

{#if !tv.on}<AddClips bind:this={adder} />{/if}

{#snippet side()}
  <section class="panel box">
    <h2 class="label">Find people</h2>
    <FindPeople />
    {#if info?.following}<button class="more" onclick={() => app.navigate('/social/people')}>{info.following === 1 ? 'You follow 1 person' : `You follow ${info.following} people`}<Icon name="forward" size={15} /></button>{/if}
  </section>
  {#if info?.savefile && !tv.on}<SavefileCard />{/if}
  {#if info?.loved.length}
    <section transition:fold class="panel box">
      <h2 class="label">Loved by people you follow</h2>
      <div class="loved" use:flow>
        {#each info.loved as r (r.id)}
          <button onclick={() => app.navigate(r.page ? itemPath(r.page) : `/social/review/${r.id}`)} aria-label={r.title} data-raw>
            <span class="pic">{#if r.poster}<Cover src={r.poster} />{/if}</span>
            <span class="t" translate="no">{r.title}</span><span class="dim s" translate="no">{r.by.name}</span>
          </button>
        {/each}
      </div>
    </section>
  {/if}
{/snippet}

{#snippet end()}
  {#if !list && !error}
    <div class="skeleton ph"></div><div class="skeleton ph"></div>
  {:else if error && !posts.length}
    <div in:appear class="panel empty"><p>{error}</p><button class="btn" onclick={() => load()}>Try again</button></div>
  {:else if !posts.length}
    <div in:appear class="panel empty">
      <Icon name={social.kind === 'clips' ? 'gamepad' : social.kind === 'screenshots' ? 'image' : social.kind === 'scenes' ? 'scissors' : social.kind === 'reviews' ? 'ticket' : 'people'} size={42} stroke={1.4} />
      <p><b>{info?.following ? 'Nothing shared yet.' : 'It’s quiet here.'}</b></p>
      <p class="dim">Here you see what you and the people you follow share: game clips, scenes from films and shows, and reviews with the ticket.</p>
      <div class="btns">
        <button class="btn primary" onclick={() => app.navigate('/social/people')}>Find people</button>
        {#if !tv.on}<button class="btn" onclick={() => (picking = true)}>Write a review</button>{/if}
      </div>
    </div>
  {:else}
    {#if list?.next}<div use:whenNear={() => void social.more(social.kind)} class="near"></div>
    {:else}<p in:appear class="dim fin">You only see yourself and the people you follow here.</p>{/if}
  {/if}
{/snippet}

{#if social.kind === 'lists'}<div in:appear><Lists /></div>{:else}<PostFeed {posts} {side} {end} />{/if}

{#if social.waiting && social.kind !== 'lists'}
  <button transition:fold class="btn primary fresh" onclick={latest}><Icon name="upload" size={17} />{social.waiting === 1 ? '1 new post' : `${social.waiting} new posts`}</button>
{/if}

<Sheet open={adding} onclose={() => (adding = false)} title="Share something">
  <div class="menu">
    <button class="row" onclick={() => { adding = false; picking = true; }}><Icon name="star" /><span>Write a review</span></button>
    <button class="row" onclick={() => { adding = false; adder?.choose(); }}><Icon name="gamepad" /><span>Add a clip</span></button>
  </div>
</Sheet>
<TitlePicker open={picking} title="What did you see?" onpick={review} onclose={() => (picking = false)} />

<style>
  .bar { display: flex; align-items: center; gap: 4px; padding: 0 var(--gutter) 14px; }
  .chips { display: flex; gap: 8px; min-width: 0; overflow-x: auto; scrollbar-width: none; }
  .dot, .dot + .btn { flex: none; }
  .chip { min-height: 42px; padding: 0 16px; border-radius: 999px; background: var(--panel-hi); border: 1px solid var(--line); font-size: 14.5px; font-weight: 600; white-space: nowrap; transition: background-color 0.2s, color 0.2s, transform 0.15s; }
  .chip:active { transform: scale(0.95); }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  @media (max-width: 620px) { .chips { gap: 6px; } .chip { padding: 0 12px; flex: none; } }
  .gap { flex: 1; }
  .mine { padding-left: 9px; }
  .dot { position: relative; }
  .box { padding: 14px; border-radius: var(--radius-lg); }
  h2 { margin: 0 2px 9px; font-size: 15.5px; font-weight: 700; }
  .more { display: flex; align-items: center; gap: 6px; min-height: 40px; margin: 2px 2px -6px; font-size: 14px; font-weight: 600; color: var(--accent-text); }
  .loved { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 9px; }
  .loved button { display: grid; gap: 2px; text-align: left; min-width: 0; align-content: start; }
  .pic { display: block; aspect-ratio: 2 / 3; border-radius: 7px; overflow: hidden; background: var(--panel-hi); margin-bottom: 4px; }
  .t, .s { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 12.5px; }
  .t { font-weight: 600; }
  .ph { height: 430px; border-radius: var(--radius-lg); }
  .empty { display: flex; flex-direction: column; align-items: center; gap: 10px; padding: 52px 24px; border-radius: var(--radius-lg); text-align: center; }
  .empty p { margin: 0; max-width: 440px; line-height: 1.45; }
  .empty b { font-size: 18px; }
  .empty > :global(svg) { color: var(--dim); }
  .btns { display: flex; flex-wrap: wrap; justify-content: center; gap: 10px; margin-top: 10px; }
  .near { height: 1px; }
  .fin { margin: 6px 0 10px; text-align: center; font-size: 14px; }
  .fresh { position: fixed; z-index: 44; top: calc(var(--safe-top) + 14px); left: calc(50% + var(--rail, 0px) / 2); translate: -50% 0; border-radius: 999px; box-shadow: 0 10px 30px rgba(0, 0, 0, 0.45); }
  .menu { display: grid; padding-bottom: 6px; }
  .row { display: flex; align-items: center; gap: 14px; min-height: 52px; padding: 0 10px; border-radius: var(--radius); font-size: 16px; text-align: left; }
  @media (max-width: 599px) { .bar { padding-bottom: 12px; } }
</style>
