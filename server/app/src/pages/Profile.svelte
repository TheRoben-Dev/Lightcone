<script lang="ts">
  // Someone's page, or your own: who they are, favourites, reviews as tickets, and clips. A private
  // page shows only its top until they let you in.
  import { onDestroy, untrack } from 'svelte';
  import { avatarColors } from '../lib/api';
  import { fresh, peek } from '../lib/cache';
  import { app, itemPath } from '../lib/store.svelte';
  import { social, socialPaths, type Page, type Person, type Review } from '../lib/social.svelte';
  import { appear, flow, fold } from '../lib/motion';
  import { whenNear } from '../lib/more';
  import { tv } from '../lib/tv';
  import Avatar from '../components/Avatar.svelte';
  import ClipTile from '../components/ClipTile.svelte';
  import Cover from '../components/Cover.svelte';
  import FollowButton from '../components/FollowButton.svelte';
  import Icon from '../components/Icon.svelte';
  import ReviewTile from '../components/ReviewTile.svelte';

  let { name }: { name: string } = $props();
  // svelte-ignore state_referenced_locally
  const path = socialPaths.page(name);
  let page = $state.raw<Page | null>(peek<Page>(path) ?? null);
  let error = $state('');
  let tab = $state<'' | 'clips' | 'reviews'>('');
  const p = $derived(page?.person);

  async function load() {
    try {
      const got = await fresh<Page>(path);
      if (!got) return;
      page = got.data;
      error = '';
      if (page.open) await Promise.all([social.load('reviews', page.person.id), ...(app.clips ? [social.load('clips', page.person.id)] : [])]);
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

  const reviews = $derived(p && page?.open ? social.list('reviews', p.id) : undefined);
  const clips = $derived(p && page?.open && app.clips ? social.list('clips', p.id) : undefined);
  const some = <T,>(list: T[], n: number) => (tab ? list : list.slice(0, n));
  const shownReviews = $derived(some((reviews?.posts ?? []).flatMap((x) => (x.type === 'review' ? [x.review] : [])), app.width >= 1500 ? 6 : 4));
  const shownClips = $derived(some((clips?.posts ?? []).flatMap((x) => (x.type === 'clip' ? [x.clip] : [])), app.width >= 1500 ? 10 : 8));
  const empty = $derived(page?.open && reviews && (!app.clips || clips) && !reviews.posts.length && !clips?.posts.length);

  function followed(now: Person) {
    if (page) page = { ...page, person: now, followers: page.followers + (now.follows === 'yes' ? 1 : 0) - (p?.follows === 'yes' ? 1 : 0) };
    void load();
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
        {:else}<FollowButton person={p} big onchange={followed} />{/if}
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
        {#if page.reviews != null}<span>{@render num(page.reviews, 'review', 'reviews')}</span>{/if}
        {#if page.clips != null && app.clips}<span>{@render num(page.clips, 'clip', 'clips')}</span>{/if}
      {/if}
    </div>

    {#if !page.open}
      <div in:appear class="lock panel">
        <span class="ring"><Icon name="lock" size={30} stroke={1.7} /></span>
        <h2>{p.name}’s page is private</h2>
        <p class="dim">{p.follows === 'asked' ? `Your request is sent. Clips, reviews and tickets show up once ${p.name} says yes.` : `Clips, reviews and tickets show up once ${p.name} says yes to your request.`}</p>
      </div>
    {:else}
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

      {#if empty}
        <p in:appear class="dim nothing">{p.me ? 'Nothing shared yet. Reviews and clips you share show up here.' : `${p.name} hasn’t shared anything yet.`}</p>
      {:else}
        {#if app.clips}
          <div class="chips" role="radiogroup" aria-label="What to show">
            {#each [['', 'Everything'], ['reviews', 'Reviews'], ['clips', 'Clips']] as const as [id, label]}<button class="chip" role="radio" aria-checked={tab === id} class:on={tab === id} onclick={() => (tab = id)}>{label}</button>{/each}
          </div>
        {/if}
        {#if tab !== 'clips' && shownReviews.length}
          <section transition:fold>
            {#if !tab}<div class="sh"><h2 class="label">Reviews</h2>{#if (page.reviews ?? 0) > shownReviews.length}<button class="all" onclick={() => (tab = 'reviews')}>Show all</button>{/if}</div>{/if}
            <div class="rgrid" use:flow>{#each shownReviews as r (r.id)}<ReviewTile review={r} onclick={() => open(r)} />{/each}</div>
            {#if tab && reviews?.next}<div use:whenNear={() => void social.more('reviews', p!.id)} class="near"></div>{/if}
          </section>
        {/if}
        {#if tab !== 'reviews' && shownClips.length}
          <section transition:fold>
            {#if !tab}<div class="sh"><h2 class="label">Clips</h2>{#if (page.clips ?? 0) > shownClips.length}<button class="all" onclick={() => (tab = 'clips')}>Show all</button>{/if}</div>{/if}
            <div class="cgrid" use:flow>{#each shownClips as c (c.id)}<ClipTile clip={c} />{/each}</div>
            {#if tab && clips?.next}<div use:whenNear={() => void social.more('clips', p!.id)} class="near"></div>{/if}
          </section>
        {/if}
        {#if tab && !(tab === 'clips' ? shownClips : shownReviews).length}<p in:appear class="dim nothing">Nothing here yet.</p>{/if}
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
  .do { padding-top: 12px; }
  .bio { max-width: 760px; margin: 16px 0 0; padding: 0 clamp(4px, 2vw, 28px); font-size: 16.5px; line-height: 1.5; overflow-wrap: anywhere; }
  .nums { display: flex; flex-wrap: wrap; gap: 2px 22px; margin: 10px 0 22px; padding: 0 clamp(4px, 2vw, 28px); font-size: 15px; }
  .nums > * { display: inline-flex; align-items: center; gap: 6px; min-height: 40px; }
  .nums b { font-variant-numeric: tabular-nums; }
  section { margin-bottom: 30px; }
  h2 { margin: 0 0 12px; font-size: 19px; font-weight: 700; }
  .favs { display: flex; gap: 14px; }
  .fav { width: clamp(70px, 21vw, 148px); }
  .fav > span { display: grid; place-items: center; aspect-ratio: 2 / 3; border-radius: var(--radius); overflow: hidden; background: var(--panel-hi); font-weight: 600; font-size: 14px; transition: transform 0.25s var(--ease); }
  .chips { display: flex; gap: 8px; margin-bottom: 18px; }
  .chip { min-height: 42px; padding: 0 16px; border-radius: 999px; background: var(--panel-hi); border: 1px solid var(--line); font-size: 14.5px; font-weight: 600; transition: background-color 0.2s, color 0.2s, transform 0.15s; }
  .chip:active { transform: scale(0.95); }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .sh { display: flex; align-items: baseline; justify-content: space-between; }
  .all { min-height: 40px; color: var(--accent-text); font-weight: 600; font-size: 14.5px; }
  .rgrid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 400px), 1fr)); gap: 18px; }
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
