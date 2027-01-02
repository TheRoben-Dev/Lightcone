<script lang="ts">
  // Someone's page, or your own: who they are, favourites, reviews as tickets, and clips. A private
  // page shows only its top until they let you in.
  import { sideways } from '../lib/sideways';
  import { onDestroy, untrack } from 'svelte';
  import { avatarColors } from '../lib/api';
  import { fresh, peek } from '../lib/cache';
  import { app, itemPath } from '../lib/store.svelte';
  import { messages } from '../lib/messages.svelte';
  import { postId, social, socialPaths, type Page, type Person, type Review, type SharedList } from '../lib/social.svelte';
  import { appear, flow, fold, still } from '../lib/motion';
  import { whenNear } from '../lib/more';
  import { tv } from '../lib/tv';
  import Avatar from '../components/Avatar.svelte';
  import ClipTile from '../components/ClipTile.svelte';
  import Cover from '../components/Cover.svelte';
  import FollowButton from '../components/FollowButton.svelte';
  import Icon from '../components/Icon.svelte';
  import AwardArt from '../components/AwardArt.svelte';
  import ListTile from '../components/ListTile.svelte';
  import GuessPanel from '../components/GuessPanel.svelte';
  import TastePanel from '../components/TastePanel.svelte';
  import { awardOf } from '../lib/awards.svelte';
  import SceneTile from '../components/SceneTile.svelte';
  import ReviewTile from '../components/ReviewTile.svelte';

  let { name }: { name: string } = $props();
  // svelte-ignore state_referenced_locally
  const path = socialPaths.page(name);
  let page = $state.raw<Page | null>(peek<Page>(path) ?? null);
  let error = $state('');
  let tab = $state<'' | 'clips' | 'screenshots' | 'scenes' | 'reviews'>('');
  const p = $derived(page?.person);

  async function load() {
    try {
      const got = await fresh<Page>(path);
      if (!got) return;
      page = got.data;
      error = '';
      if (page.open) await Promise.all([social.load('reviews', page.person.id), ...(page.scenes ? [social.load('scenes', page.person.id)] : []), ...(app.clips ? [social.load('clips', page.person.id), ...(page.shots ? [social.load('screenshots', page.person.id)] : [])] : [])]);
    } catch (e) {
      error = (e as Error).message;
    }
  }
  $effect(() => {
    void app.dirty;
    untrack(() => void load());
  });
  const timer = setInterval(() => { if (!document.hidden) void load(); }, 30000);
  onDestroy(() => clearInterval(timer));

  let lists = $state.raw<SharedList[]>([]);
  const listsAt = $derived(p && page?.open ? socialPaths.lists(p.id) : '');
  $effect(() => {
    void app.dirty;
    const at = listsAt;
    if (!at) return;
    lists = peek<SharedList[]>(at) ?? [];
    fresh<SharedList[]>(at).then((r) => { if (r && at === listsAt) lists = r.data; }).catch(() => {});
  });
  const reviews = $derived(p && page?.open ? social.list('reviews', p.id) : undefined);
  const clips = $derived(p && page?.open && app.clips ? social.list('clips', p.id) : undefined);
  const shots = $derived(p && page?.open && app.clips && page.shots ? social.list('screenshots', p.id) : undefined);
  const scenes = $derived(p && page?.open && page.scenes ? social.list('scenes', p.id) : undefined);
  const some = <T,>(list: T[], n: number) => (tab ? list : list.slice(0, n));
  const shownReviews = $derived(some((reviews?.posts ?? []).flatMap((x) => (x.type === 'review' ? [x.review] : [])), app.width >= 1500 ? 6 : 4));
  const shownClips = $derived(some((clips?.posts ?? []).flatMap((x) => (x.type === 'clip' ? [x.clip] : [])), app.width >= 1500 ? 10 : 8));
  const shownShots = $derived(some((shots?.posts ?? []).flatMap((x) => (x.type === 'clip' ? [x.clip] : [])), app.width >= 1500 ? 10 : 8));
  const shownScenes = $derived(some((scenes?.posts ?? []).flatMap((x) => (x.type === 'scene' ? [x.scene] : [])), app.width >= 1500 ? 10 : 8));
  const shownNow = $derived(tab === 'scenes' ? shownScenes : tab === 'clips' ? shownClips : tab === 'screenshots' ? shownShots : shownReviews);
  // The last one taken away: back to everything.
  $effect(() => { if (page && ((tab === 'screenshots' && !page.shots) || (tab === 'scenes' && !page.scenes))) tab = ''; });
  /** More than reviews: then there is something to pick between. */
  const mixed = $derived(!!app.clips || !!page?.scenes);
  const empty = $derived(page?.open && reviews && (!app.clips || clips) && !reviews.posts.length && !clips?.posts.length && !page.shots && !page.scenes);

  function followed(now: Person) {
    if (page) page = { ...page, person: now, followers: page.followers + (now.follows === 'yes' ? 1 : 0) - (p?.follows === 'yes' ? 1 : 0) };
    void load();
  }
  /** From a number at the top to what it counts. */
  let chips = $state<HTMLElement>();
  function show(what: typeof tab) {
    tab = what;
    chips?.scrollIntoView({ behavior: still() ? 'auto' : 'smooth', block: 'start' });
  }
  const open = (r: Review) => app.navigate(`/social/review/${r.id}`);
</script>

<div class="top">
  <button class="btn ghost" onclick={() => app.back('/social')}><Icon name="back" />Back</button>
</div>

{#if error && !page}
  <div in:appear class="none"><p>{error}</p><button class="btn" onclick={() => app.navigate('/social', true)}>Go to Social</button></div>
{:else if !page || !p}
  <div class="wrap"><div class="skeleton ban"></div></div>
{:else}
  <div in:appear class="wrap">
    <div class="ban chamfer" style="--c: {avatarColors[p.color % avatarColors.length]}">{#if page.banner}<img in:appear src={page.banner} alt="" />{/if}</div>
    <div class="head">
      <span class="face"><Avatar account={p} size={app.size === 'compact' ? 92 : 128} /></span>
      <div class="id">
        <h1 translate="no">{p.name}</h1>
        <p class="dim sub"><span translate="no">{p.username}</span>{#if p.private}<span class="pv"><Icon name="lock" size={13} />Private</span>{/if}{#if p.followsYou}<span class="tag">Follows you</span>{/if}</p>
      </div>
      <div class="do">
        {#if p.me}{#if !tv.on}<button class="btn" onclick={() => app.navigate('/social/edit')}><Icon name="edit" size={18} />Edit my page</button>{/if}
        {:else}{#if p.follows === 'yes' && p.followsYou}<button transition:fold class="btn" data-pop="messages" onclick={() => messages.open(p!.id)}><Icon name="mail" size={18} />Message</button>{/if}<FollowButton person={p} big onchange={followed} />{/if}
      </div>
    </div>
    {#if page.bio}<p class="bio" translate="no">{page.bio}</p>{/if}
    <div class="nums">
      {#snippet num(n: number, one: string, many: string)}<b>{n}</b><span class="dim">{n === 1 ? one : many}</span>{/snippet}
      {#if p.me}
        <button onclick={() => app.navigate('/social/people?show=followers')}>{@render num(page.followers, 'follower', 'followers')}</button>
        <button onclick={() => app.navigate('/social/people')}>{@render num(page.following, 'following', 'following')}</button>
      {:else}
        <span>{@render num(page.followers, 'follower', 'followers')}</span>
        <span>{@render num(page.following, 'following', 'following')}</span>
      {/if}
      {#if page.open}
        {#if page.reviews != null}{#if page.reviews && mixed}<button onclick={() => show('reviews')}>{@render num(page.reviews, 'review', 'reviews')}</button>{:else}<span>{@render num(page.reviews, 'review', 'reviews')}</span>{/if}{/if}
        {#if page.scenes}<button transition:fold onclick={() => show('scenes')}>{@render num(page.scenes, 'scene', 'scenes')}</button>{/if}
        {#if page.clips != null && app.clips}{#if page.clips}<button onclick={() => show('clips')}>{@render num(page.clips, 'clip', 'clips')}</button>{:else}<span>{@render num(page.clips, 'clip', 'clips')}</span>{/if}{/if}
        {#if page.shots && app.clips}<button transition:fold onclick={() => show('screenshots')}>{@render num(page.shots, 'screenshot', 'screenshots')}</button>{/if}
      {/if}
    </div>

    {#if !page.open}
      <div in:appear class="lock panel">
        <span class="ring"><Icon name="lock" size={30} stroke={1.7} /></span>
        <h2>{p.name}’s page is private</h2>
        <p class="dim">{p.follows === 'asked' ? `Your request is sent. Clips, reviews and tickets show up once ${p.name} says yes.` : `Clips, reviews and tickets show up once ${p.name} says yes to your request.`}</p>
      </div>
    {:else}
      {#if page.shelf?.length}
        <section in:appear>
          <h2 class="label">Top shelf</h2>
          <div class="rgrid shelf" use:flow>{#each page.shelf as x (postId(x))}{#if x.type === 'clip'}<div class="pc panel"><ClipTile clip={x.clip} /></div>{:else if x.type === 'scene'}<div class="pc panel"><SceneTile scene={x.scene} /></div>{:else}<ReviewTile review={x.review} onclick={() => open(x.review)} />{/if}{/each}</div>
        </section>
      {/if}
      {#if page.taste && !p.me}<TastePanel taste={page.taste} name={p.name} />{/if}
      {#if page.guesses}<GuessPanel rate={page.guesses} />{/if}
      {#if page.awards?.length}
        <section in:appear>
          <h2 class="label">Awards</h2>
          <div class="medals">{#each page.awards as a (a.kind)}<span class="medal"><AwardArt kind={a.kind} size={52} /><span class="mn">{awardOf(a.kind)?.name}</span>{#if a.count > 1}<b>{a.count}</b>{/if}</span>{/each}</div>
        </section>
      {/if}
      {#if page.favorites?.length}
        <section in:appear>
          <h2 class="label">Favorites</h2>
          <div class="favs">
            {#each page.favorites as f (f.itemId)}
              <button class="fav" disabled={!f.page} onclick={() => app.navigate(itemPath(f.page!))} aria-label={f.title} data-raw data-tilt><span class="chamfer">{#if f.poster}<Cover src={f.poster} />{:else}<span translate="no">{f.title}</span>{/if}</span></button>
            {/each}
          </div>
        </section>
      {/if}

      {#if lists.length}<section in:appear><h2 class="label">Shared lists</h2><div class="lgrid" use:flow>{#each lists as l (l.id)}<ListTile list={l} />{/each}</div></section>{/if}

      {#if empty}
        <p in:appear class="dim nothing">{p.me ? 'Nothing shared yet. Reviews and clips you share show up here.' : `${p.name} hasn’t shared anything yet.`}</p>
      {:else}
        {#if mixed}
          <div class="chips" use:sideways style="scroll-margin-top: calc(20px + var(--safe-top))" bind:this={chips} role="radiogroup" aria-label="What to show">
            {#each [['', 'Everything'], ['reviews', 'Reviews'], ...(page.scenes ? [['scenes', 'Scenes'] as const] : []), ...(app.clips ? [['clips', 'Clips'] as const] : []), ...(app.clips && page.shots ? [['screenshots', 'Screenshots'] as const] : [])] as const as [id, label]}<button class="chip" role="radio" aria-checked={tab === id} class:on={tab === id} onclick={() => (tab = id)}>{label}</button>{/each}
          </div>
        {/if}
        {#if (!tab || tab === 'reviews') && shownReviews.length}
          <section transition:fold>
            {#if !tab}<div class="sh"><h2 class="label">Reviews</h2>{#if (page.reviews ?? 0) > shownReviews.length}<button class="all" onclick={() => (tab = 'reviews')}>Show all</button>{/if}</div>{/if}
            <div class="rgrid" use:flow>{#each shownReviews as r (r.id)}<ReviewTile review={r} onclick={() => open(r)} />{/each}</div>
            {#if tab && reviews?.next}<div use:whenNear={() => void social.more('reviews', p!.id)} class="near"></div>{/if}
          </section>
        {/if}
        {#if (!tab || tab === 'scenes') && shownScenes.length}
          <section transition:fold>
            {#if !tab}<div class="sh"><h2 class="label">Scenes</h2>{#if (page.scenes ?? 0) > shownScenes.length}<button class="all" onclick={() => (tab = 'scenes')}>Show all</button>{/if}</div>{/if}
            <div class="cgrid" use:flow>{#each shownScenes as x (x.id)}<SceneTile scene={x} />{/each}</div>
            {#if tab && scenes?.next}<div use:whenNear={() => void social.more('scenes', p!.id)} class="near"></div>{/if}
          </section>
        {/if}
        {#if (!tab || tab === 'clips') && shownClips.length}
          <section transition:fold>
            {#if !tab}<div class="sh"><h2 class="label">Clips</h2>{#if (page.clips ?? 0) > shownClips.length}<button class="all" onclick={() => (tab = 'clips')}>Show all</button>{/if}</div>{/if}
            <div class="cgrid" use:flow>{#each shownClips as c (c.id)}<ClipTile clip={c} />{/each}</div>
            {#if tab && clips?.next}<div use:whenNear={() => void social.more('clips', p!.id)} class="near"></div>{/if}
          </section>
        {/if}
        {#if (!tab || tab === 'screenshots') && shownShots.length}
          <section transition:fold>
            {#if !tab}<div class="sh"><h2 class="label">Screenshots</h2>{#if (page.shots ?? 0) > shownShots.length}<button class="all" onclick={() => (tab = 'screenshots')}>Show all</button>{/if}</div>{/if}
            <div class="cgrid" use:flow>{#each shownShots as c (c.id)}<ClipTile clip={c} />{/each}</div>
            {#if tab && shots?.next}<div use:whenNear={() => void social.more('screenshots', p!.id)} class="near"></div>{/if}
          </section>
        {/if}
        {#if tab && !shownNow.length}<p in:appear class="dim nothing">Nothing here yet.</p>{/if}
      {/if}
    {/if}
  </div>
{/if}

<style>
  .top { padding: calc(10px + var(--safe-top)) var(--gutter) 8px; }
  .top .btn { margin-left: -12px; padding: 0 12px; }
  .wrap { max-width: 1680px; margin: 0 auto; padding: 0 var(--gutter) 30px; }
  .ban { position: relative; height: clamp(130px, 19vw, 300px); border-radius: var(--radius-lg); overflow: hidden; background: radial-gradient(120% 160% at 18% 0, color-mix(in srgb, var(--c) 62%, transparent), transparent 62%), radial-gradient(90% 150% at 92% 100%, color-mix(in srgb, var(--accent) 48%, transparent), transparent 60%), var(--panel-hi); }
  .ban img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; }
  .head { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 6px 20px; padding: 0 clamp(4px, 2vw, 28px); }
  .face { flex: none; margin-top: -58px; position: relative; border-radius: calc(128px * 0.3); box-shadow: 0 0 0 6px var(--bg); background: var(--bg); display: grid; }
  .id { flex: 1 1 220px; min-width: 0; padding-top: 12px; }
  h1 { margin: 0; font-size: clamp(25px, 3.4vw, 36px); font-weight: 800; letter-spacing: -0.02em; line-height: 1.15; overflow-wrap: anywhere; }
  .sub { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 10px; margin: 4px 0 0; font-size: 14.5px; }
  .pv { display: inline-flex; align-items: center; gap: 5px; }
  .tag { padding: 2px 8px; border-radius: 6px; background: var(--panel-hi); font-size: 12.5px; font-weight: 600; }
  .do { display: flex; flex-wrap: wrap; gap: 8px; padding-top: 12px; }
  .bio { max-width: 760px; margin: 16px 0 0; padding: 0 clamp(4px, 2vw, 28px); font-size: 16.5px; line-height: 1.5; overflow-wrap: anywhere; }
  .nums { display: flex; flex-wrap: wrap; gap: 2px 22px; margin: 10px 0 22px; padding: 0 clamp(4px, 2vw, 28px); font-size: 15px; }
  .nums > * { display: inline-flex; align-items: center; gap: 6px; min-height: 40px; }
  .nums b { font-variant-numeric: tabular-nums; }
  section { margin-bottom: 30px; }
  h2 { margin: 0 0 12px; font-size: 19px; font-weight: 700; }
  .favs { display: flex; gap: 14px; }
  .fav { width: clamp(70px, 21vw, 148px); }
  .fav > span { display: grid; place-items: center; aspect-ratio: 2 / 3; border-radius: var(--radius); overflow: hidden; background: var(--panel-hi); font-weight: 600; font-size: 14px; transition: transform 0.25s var(--ease); }
  .chips { display: flex; gap: 8px; margin-bottom: 18px; overflow-x: auto; scrollbar-width: none; }
  .chip { flex: none; min-height: 42px; padding: 0 16px; border-radius: 999px; background: var(--panel-hi); border: 1px solid var(--line); font-size: 14.5px; font-weight: 600; transition: background-color 0.2s, color 0.2s, transform 0.15s; }
  .chip:active { transform: scale(0.95); }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .sh { display: flex; align-items: baseline; justify-content: space-between; }
  .all { min-height: 40px; color: var(--accent-text); font-weight: 600; font-size: 14.5px; }
  .rgrid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 400px), 1fr)); gap: 18px; }
  .lgrid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 270px), 1fr)); gap: 16px; }
  .pc { padding: 14px; border-radius: var(--radius-lg); }
  .pc > :global(.tile) { width: 100%; }
  .medals { display: flex; flex-wrap: wrap; gap: 14px 10px; }
  .medal { position: relative; display: grid; justify-items: center; align-content: start; gap: 6px; width: 108px; font-size: 12.5px; font-weight: 600; line-height: 1.25; text-align: center; }
  .medal b { position: absolute; right: 20px; top: 36px; min-width: 21px; height: 21px; line-height: 21px; padding: 0 5px; border-radius: 11px; background: var(--accent); color: var(--on-accent); font-size: 12px; }
  .cgrid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 260px), 1fr)); gap: 24px 16px; }
  .near { height: 1px; }
  .lock { display: grid; justify-items: center; gap: 10px; padding: clamp(36px, 7vw, 72px) 22px; border-radius: var(--radius-lg); text-align: center; }
  .lock h2, .lock p { margin: 0; }
  .lock p { max-width: 420px; line-height: 1.45; }
  .ring { display: grid; place-items: center; width: 72px; height: 72px; border-radius: 50%; background: var(--panel-hi); margin-bottom: 4px; }
  .nothing { padding: 30px 0; text-align: center; }
  .none { display: grid; justify-items: center; gap: 14px; padding: 12vh var(--gutter); text-align: center; }
  @media (max-width: 599px) {
    .face { margin-top: -46px; border-radius: 27.6px; }
    .head { justify-content: space-between; }
    .id { order: 3; flex-basis: 100%; padding-top: 4px; }
    .rgrid { gap: 14px; }
    .cgrid { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 18px 12px; }
    .favs { gap: 10px; }
  }
</style>
