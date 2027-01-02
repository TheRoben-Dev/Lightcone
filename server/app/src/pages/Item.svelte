<script lang="ts">
  // A movie, show, episode or collection page. On iPad a show's seasons and episodes sit beside the
  // info; on phones everything stacks.
  import { sideways } from '../lib/sideways';
  import { appear, fold } from '../lib/motion';
  import { locale } from '../lib/i18n.svelte';
  import Cover from '../components/Cover.svelte';
  import { tick, untrack } from 'svelte';
  import { fresh, peek } from '../lib/cache';
  import { api, fmtTime, type ItemPage, type Item, type Person, type About } from '../lib/api';
  import Icon from '../components/Icon.svelte';
  import Row from '../components/Row.svelte';
  import CaseBundle from '../components/CaseBundle.svelte';
  import Poster from '../components/Poster.svelte';
  import { requests, votesOf } from '../lib/requests.svelte';
  import { app, itemPath } from '../lib/store.svelte';
  import { play, playList, shuffleShow, isMyCollection, myCollectionId, toggleWatched, toggleWatchlist, requestTitle, withdrawRequest, seasonList, seenElsewhere, writeReview } from '../lib/actions';
  import { tileColor } from '../lib/themes';
  import { longpress } from '../lib/gestures';
  import { menu } from '../lib/menu.svelte';
  import { tv } from '../lib/tv';
  import Sheet from '../components/Sheet.svelte';
  import FixSheet from '../components/FixSheet.svelte';
  import { music } from '../lib/music.svelte';
  import CastSheet from '../components/CastSheet.svelte';
  import AnimeGuide from '../components/AnimeGuide.svelte';
  import { animeChoice, animeTitlePath, nameOf, type AnimeTitle } from '../lib/anime';
  import FriendsSay from '../components/FriendsSay.svelte';
  import ListSheet from '../components/ListSheet.svelte';
  import SeasonMenu from '../components/SeasonMenu.svelte';
  import EpisodeTalk from '../components/EpisodeTalk.svelte';
  import Avatar from '../components/Avatar.svelte';
  import { listPath, socialPaths, type About as Said } from '../lib/social.svelte';
  let casting = $state(false);

  let { id }: { id: string } = $props();
  let page = $state<ItemPage | null>(null);
  /** Only what the tapped cover knew about the title so far. */
  let hint = $state(false);
  const trailer = $derived(page?.extras?.find((e) => e.kind === 'Trailer') ?? null);
  function playExtra(key: string) {
    app.navigate(`/play/${encodeURIComponent(key)}?start=0`);
  }
  let error = $state('');
  let season = $state<number | null>(null);
  let fixing = $state(false);
  let about = $state<About | null>(null);
  let asking = $state(false);

  function take(p: ItemPage, current: string) {
    if (p.redirect) {
      app.navigate(itemPath(p.redirect), true);
      return;
    }
    page = p;
    hint = false;
    if (p.database) about = p.database;
    else if (p.item.kind === 'movie' || p.item.kind === 'show') api.about(current).then((a) => { if (current === id) about = a; }).catch(() => {});
    error = '';
    if (p.seasons?.length && (season === null || !p.seasons.some((s) => s.key === season))) {
      // Open on the season of the next episode to watch.
      const next = p.next;
      season = p.seasons.find((s) => s.episodes.some((e) => e.id === next?.id))?.key ?? p.seasons[0].key;
    }
  }
  $effect(() => {
    void app.dirty;
    const current = id;
    const path = `/api/item?id=${encodeURIComponent(current)}`;
    const have = peek<ItemPage>(path);
    if (have && !have.redirect) untrack(() => take(have, current));
    // Its cover and name are up at once; the rest follows.
    else untrack(() => { if (!page && app.tapped?.id === current) { page = { item: app.tapped } as ItemPage; hint = true; } });
    fresh<ItemPage>(path).then((r) => {
      if (r && current === id) take(r.data, current);
    }).catch((e) => (error = e.message));
  });

  const item = $derived(page?.item);

  // Anime: Japanese title, watch order, story arcs, and how it plays.
  let guide = $state.raw<AnimeTitle | null>(null);
  $effect(() => {
    void app.dirty;
    const current = id;
    if (!item?.anime || item.notInLibrary) return;
    const path = animeTitlePath(current);
    const have = peek<AnimeTitle | null>(path);
    if (have) guide = have;
    fresh<AnimeTitle | null>(path).then((r) => { if (r && current === id) guide = r.data; }).catch(() => {});
  });
  // What the people you follow made of it.
  let said = $state.raw<Said | null>(null);
  const saidPath = $derived(item && (item.kind === 'movie' || item.kind === 'show') && !hint ? socialPaths.about(item) : '');
  $effect(() => {
    void app.dirty;
    const path = saidPath;
    if (!path) return;
    const have = peek<Said>(path);
    if (have) said = have;
    fresh<Said>(path).then((r) => { if (r && path === saidPath) said = r.data; }).catch(() => {});
  });
  // How much is said about each episode, and the talk about one of them.
  let counts = $state.raw<Record<string, number>>({});
  let talking = $state<Item | null>(null);
  $effect(() => {
    void app.dirty;
    if (item?.kind !== 'show' || item.notInLibrary || hint) return;
    const now = item.id, path = socialPaths.episodes(now);
    counts = peek<Record<string, number>>(path) ?? {};
    fresh<Record<string, number>>(path).then((r) => { if (r && item?.id === now) counts = r.data; }).catch(() => {});
  });
  /** Someone with a review for every season is still one person. */
  const sayers = $derived(said?.reviews.filter((r, i, all) => all.findIndex((x) => x.by.id === r.by.id) === i).map((r) => r.by) ?? []);
  let saidAt = $state<HTMLElement | null>(null);
  const title = $derived(item ? (guide ? nameOf({ title: item.title, romaji: guide.romaji, japanese: guide.japanese }) : item.title) : '');
  /** The other name, under the title: Japanese, or the library's own when that one is on top. */
  const otherName = $derived(!guide || !item ? '' : title === guide.japanese ? item.title : (guide.japanese ?? ''));
  async function choose(b: { audio?: 'sub' | 'dub'; skipIntro?: boolean }) {
    if (!item || !guide) return;
    guide = { ...guide, ...b };
    try {
      await animeChoice({ id: item.id, ...b });
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  let episodesAt = $state<HTMLElement | null>(null);
  function toSeason(n: number) {
    const s = page?.seasons?.find((x) => (x.number ?? 1) === n);
    if (!s) return;
    season = s.key;
    episodesAt?.scrollIntoView({ behavior: app.settings?.reduceMotion ? 'auto' : 'smooth', block: 'start' });
  }
  const spoilers = $derived(!!app.settings?.hideSpoilers);
  const current = $derived(page?.seasons?.find((s) => s.key === season) ?? null);
  const nextAt = $derived(current?.episodes.findIndex((e) => e.id === page?.next?.id) ?? -1);
  const split = $derived(app.size === 'regular' && (!!page?.seasons?.length || (hint && item?.kind === 'show' && !item.notInLibrary)));
  // Beside the details the episodes scroll in a card of their own. Where the page is one column, a list
  // that scrolls would catch the finger, so it is short: from the next episode on, and all of them on request.
  const SHORT = 4;
  const inner = $derived(split && !tv.on);
  let allEpisodes = $state(false);
  const long = $derived(!inner && (current?.episodes.length ?? 0) > SHORT + 2);
  const from = $derived(long && !allEpisodes ? Math.max(0, Math.min(nextAt, current!.episodes.length - SHORT)) : 0);
  const listed = $derived(current ? (long && !allEpisodes ? current.episodes.slice(from, from + SHORT) : current.episodes) : []);
  /** The card opens at the next episode to watch. */
  function atNext(list: HTMLElement) {
    const li = list.children[nextAt] as HTMLElement | undefined;
    if (li && nextAt > 0) list.scrollTop = li.offsetTop - 8;
    // The last one fades out while there is more below: not every system shows a scrollbar.
    const look = () => list.classList.toggle('more', list.scrollTop + list.clientHeight < list.scrollHeight - 4);
    const size = new ResizeObserver(look);
    size.observe(list);
    list.addEventListener('scroll', look, { passive: true });
    look();
    return { destroy: () => size.disconnect() };
  }
  let card = $state<HTMLElement | null>(null);
  async function toggleAll() {
    allEpisodes = !allEpisodes;
    await tick();
    // A long list that closes would leave the page somewhere below it.
    if (!allEpisodes && !tv.on && card && card.getBoundingClientRect().top < 0) card.scrollIntoView({ block: 'start' });
  }
  const target = $derived<Item | null>(item ? (item.playable ? item : page?.next ?? null) : null);
  const resumable = $derived(!!target?.position && !target.watched);
  const left = $derived(target?.position && target.duration ? target.duration - target.position : 0);
  const meta = $derived(
    item
      ? [
          item.kind === 'episode' ? `S${item.season ?? '?'} · E${item.index ?? '?'}` : null,
          item.year,
          item.contentRating,
          item.durationText,
          item.rating ? `★ ${item.rating.toFixed(1)}` : null,
          item.source === 'tmdb' && item.kind === 'show' && about?.seasons.length ? `${about.seasons.length} season${about.seasons.length === 1 ? '' : 's'}` : null,
          item.kind === 'show' && page?.seasons ? `${page.seasons.length} season${page.seasons.length === 1 ? '' : 's'}` : null,
        ].filter(Boolean).join(' · ')
      : '',
  );
  // Albums: a track list that plays in the music player.
  const tracks = $derived(page?.children?.filter((c) => c.kind === 'track') ?? []);
  const discs = $derived(new Set(tracks.map((t) => t.season ?? 1)).size > 1);
  function playMain() {
    if (!item) return;
    if (item.kind === 'track') void music.playTrack(item);
    else if (tracks.length) void music.play(tracks, 0, false, item);
    else if (item.kind === 'collection') playList(item, target!);
    else play(target!);
  }
  const mine = $derived(!!item && isMyCollection(item.id));
  let naming = $state(false);
  let sharing = $state(false);
  let newName = $state('');
  async function rename(e: Event) {
    e.preventDefault();
    if (!item || !newName.trim()) return;
    try {
      await api.renameCollection(myCollectionId(item.id), newName);
      naming = false;
      app.dirty++;
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  async function removeCollection() {
    if (!item || !confirm(`Delete the collection “${title}”? The titles in it stay in your library.`)) return;
    try {
      await api.deleteCollection(myCollectionId(item.id));
      app.dirty++;
      app.back();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  const directors = $derived(page?.people?.filter((p) => p.job === 'Director') ?? []);
  const cast = $derived(page?.people?.filter((p) => p.job === 'Actor') ?? []);
  const trivia = $derived(page?.trivia as { text: string; source: string; url: string } | null | undefined);

  function openPerson(p: Person) {
    if (p.sourceId === 'tmdb') app.navigate('/person/' + p.key.split(':')[2]);
    else app.navigate(`/cast/${encodeURIComponent(p.sourceId)}/${encodeURIComponent(p.key)}?name=${encodeURIComponent(p.name)}${p.photo ? `&photo=${encodeURIComponent(p.photo)}` : ''}`);
  }

  async function watched() {
    if (!item) return;
    const u = await toggleWatched(item);
    if (u && page) page = { ...page, item: u };
  }
  async function watchlist() {
    if (!item) return;
    const u = await toggleWatchlist(item);
    if (u && page) page = { ...page, item: u };
  }
  // Titles from the movie database: ask for them, or for the seasons that are missing.
  const missing = $derived(about?.missing ?? []);
  const asked = $derived(about?.request?.status === 'open' ? about.request : null);
  const askedMissing = $derived(!!asked && (asked.seasons.length === 0 || missing.every((n) => asked.seasons.includes(n))));
  const creator = $derived(page?.people?.filter((p) => p.job === 'Creator').map((p) => p.name).join(', '));
  // Out, or nearly: previews and other countries' premieres come before the date we know.
  const canHaveSeen = $derived(item?.source === 'tmdb' && item.kind === 'movie' && (item.watched || !!about && (about.released || !!about.releaseDate && +new Date(about.releaseDate) - Date.now() < 30 * 86_400_000)));
  const outDate = $derived(about && !about.released && about.releaseDate ? new Date(about.releaseDate + 'T12:00:00').toLocaleDateString(locale(), { dateStyle: 'long' }) : '');
  async function ask(seasons: number[] = []) {
    if (!about || asking) return;
    asking = true;
    await requestTitle(about.id, title, seasons);
    asking = false;
  }
  /** It's asked for already: one more who wants it. */
  async function vote() {
    if (!about || asking) return;
    asking = true;
    if (await requests.vote(about.id.replace(/^tmdb:/, ''), title, true)) app.notify(`You voted for “${title}”`, 'good');
    app.dirty++;
    asking = false;
  }
  async function takeBack() {
    if (!about || asking) return;
    asking = true;
    await withdrawRequest(about.id);
    asking = false;
  }
  function pickSeason(k: number) {
    season = k;
  }
  function episodeTap(e: Item) {
    play(e);
  }
</script>

{#if error}
  {#if tv.on}<div transition:fold class="top"><button class="btn round ghost" onclick={() => app.back()} aria-label="Back"><Icon name="back" /></button></div>{/if}
  <p in:appear class="dim pad">{error}</p>
{:else if !item}
  {#if tv.on}<div transition:fold class="top"><button class="btn round ghost" onclick={() => app.back()} aria-label="Back"><Icon name="back" /></button></div>{/if}
  <div in:appear class="loading">
    <div class="skeleton bk"></div>
  </div>
{:else}
  <article in:appear class="page" class:split class:inner style="--tile: {tileColor(title, app.theme)}">
    <div class="backdrop" aria-hidden="true">
      {#if item.source === 'tmdb' && about?.backdrop}<div in:appear class="bimg sharp" style="background-image: url({about.backdrop})"></div>
      {:else if item.poster}<div in:appear class="bimg"><Cover src={item.poster} /></div>{/if}
    </div>
    {#if tv.on}<div transition:fold class="top">
      <button class="btn round glass" onclick={() => { app.back(); }} aria-label="Back"><Icon name="back" /></button>
    </div>{/if}

    <section class="info">
     <div class="stay">
      <div class="head">
        <div class="poster chamfer" class:cases={(item.covers?.length ?? 0) > 1}>
          {#if (item.covers?.length ?? 0) > 1}<CaseBundle covers={item.covers!} />
          {:else if item.poster}<Cover src={item.poster} />{:else}<Poster {item} showTitle={false} />{/if}
        </div>
        <div class="titles">
          {#if item.kind === 'episode' && page?.show}
            <button in:appear class="kicker label" translate="no" onclick={() => app.navigate(itemPath(page!.show!.id))}>{page.show.title} ›</button>
          {:else if item.kind === 'collection'}
            <span in:appear class="kicker label">Collection</span>
          {/if}
          <h1 class="label" translate="no">{title}</h1>
          {#if otherName && otherName !== title}<p transition:fold class="other" translate="no" lang={otherName === guide?.japanese ? 'ja' : undefined}>{otherName}</p>{/if}
          <p class="meta dim">{meta}{#if guide?.studio}<span transition:fold translate="no">{` · ${guide.studio}`}</span>{/if}</p>
          {#if item.source === 'tmdb'}<p transition:fold class="where">{outDate ? `Out ${outDate}` : 'Not in Lightcone'}</p>{/if}
          {#if item.genres?.length}<p transition:fold class="genres dim">{item.genres.slice(0, 4).join(' · ')}</p>{/if}
        </div>
      </div>

      <div class="actions">
        {#if target && !item.notInLibrary}
          <button transition:fold class="btn primary big" onclick={playMain}>
            <Icon name="play" size={18} />
            {#if item.kind === 'show' || item.kind === 'collection'}
              {resumable ? 'Resume' : 'Play'} {target.kind === 'episode' ? `S${target.season ?? '?'} E${target.index ?? '?'}` : ''}
            {:else}
              {resumable ? (left > 0 ? `Resume · ${fmtTime(left)} left` : 'Resume') : 'Play'}
            {/if}
          </button>
          {#if tracks.length > 1}
            <button transition:fold class="btn" onclick={() => item && music.play(tracks, 0, true, item)} aria-label="Shuffle"><Icon name="shuffle" size={18} />{#if app.size !== 'compact'}Shuffle{/if}</button>
          {/if}
          {#if resumable && !tracks.length && item.kind !== 'track'}
            <button transition:fold class="btn" onclick={() => play(target!, true)} aria-label="Play from the start"><Icon name="replay" size={18} />{#if app.size !== 'compact'}From start{/if}</button>
          {/if}
        {/if}
        {#if item.kind === 'show' && page?.seasons?.length}
          <button transition:fold class="btn round" onclick={() => item && shuffleShow(item)} aria-label="Shuffle episodes" title="Shuffle episodes"><Icon name="shuffle" size={19} /></button>
        {/if}
        {#if page?.canCast && target}
          <button transition:fold class="btn round" onclick={() => { casting = true; }} aria-label="Play on another screen"><Icon name="tv" size={19} /></button>
        {/if}
        {#if trailer}
          <button transition:fold class="btn" onclick={() => playExtra(trailer!.key)} aria-label="Trailer"><Icon name="trailer" size={18} />{#if app.size !== 'compact'}Trailer{/if}</button>
        {/if}
        {#if item.source === 'tmdb' && about}
          {#if asked?.mine}
            <button in:appear class="btn big on" disabled={asking} onclick={takeBack} title="Take your vote back"><Icon name="check" size={18} />Requested{#if asked.votes > 1}<span class="vn" title={votesOf(asked.votes)}>{asked.votes}</span>{/if}</button>
          {:else}
            <button in:appear class="btn primary big" disabled={asking} onclick={() => (asked ? vote() : ask())}><Icon name={asked ? 'send' : 'bell'} size={18} />{asked ? 'Vote for it' : 'Request'}{#if asked}<span class="vn" title={votesOf(asked.votes)}>{asked.votes}</span>{/if}</button>
          {/if}
        {/if}
        {#if canHaveSeen}
          <button transition:fold class="btn" class:on={item.watched} onclick={() => item && seenElsewhere(item)} title={item.watched ? 'Your ticket, stars and note' : 'Seen at the cinema or somewhere else'}><Icon name={item.watched ? 'ticket' : 'check'} size={18} />{item.watched ? 'Seen' : 'I’ve seen it'}</button>
        {/if}
        {#if about?.trailer && !trailer && !tv.on}
          <a transition:fold class="btn" href={about.trailer} target="_blank" rel="noopener"><Icon name="trailer" size={18} />Trailer</a>
        {/if}
        {#if item.kind === 'movie' || item.kind === 'show'}
          <button transition:fold class="btn round" class:on={item.onWatchlist} onclick={watchlist} aria-label={item.onWatchlist ? 'Remove from watchlist' : 'Add to watchlist'}>
            <Icon name={item.onWatchlist ? 'bookmark-fill' : 'bookmark'} size={20} />
          </button>
        {/if}
        {#if item.kind !== 'collection' && !item.notInLibrary}
          <button transition:fold class="btn round" class:on={item.watched} onclick={watched} aria-label={item.watched ? 'Mark unwatched' : 'Mark watched'}>
            <Icon name="check" size={20} />
          </button>
        {/if}
        {#if (item.kind === 'movie' || item.kind === 'show') && !item.notInLibrary}
          {#if !tv.on}<button transition:fold class="btn round" onclick={() => writeReview(item!)} aria-label="Write a review" title="Write a review"><Icon name="star" size={19} /></button>{/if}
          <button transition:fold class="btn round" onclick={() => { app.collecting = item!; }} aria-label="Your collections" title="Your collections"><Icon name="collection" size={19} /></button>
        {/if}
        {#if (item.kind === 'movie' || item.kind === 'show') && !tv.on}
          <button transition:fold class="btn round" onclick={() => { app.sending = item!; }} aria-label="Send to a friend" title="Send to a friend"><Icon name="plane" size={19} /></button>
        {/if}
        {#if (item.kind === 'movie' || item.kind === 'show' || item.kind === 'episode') && !item.notInLibrary && !hint}
          <button transition:fold class="btn round" onclick={() => menu.open(item!)} aria-label="More" title="More" aria-haspopup="dialog"><Icon name="more" size={19} stroke={3} /></button>
        {/if}
        {#if mine}
          <button transition:fold class="btn" onclick={() => { newName = title; naming = true; }}><Icon name="edit" size={18} />Rename</button>
          {#if !tv.on}<button transition:fold class="btn" onclick={() => (sharing = true)}><Icon name="people" size={18} />Share with friends</button>{/if}
          <button transition:fold class="btn" onclick={removeCollection}><Icon name="x" size={18} />Delete</button>
        {/if}
        {#if app.isAdmin && item.sourceName === 'Lightcone Server' && (item.kind === 'movie' || item.kind === 'show' || item.kind === 'episode')}
          <button transition:fold class="btn round" onclick={() => { fixing = true; }} aria-label="Edit" title="Fix match, details, artwork">
            <Icon name="edit" size={19} />
          </button>
        {/if}
      </div>
      {#if said?.reviews.length}
        <button transition:fold class="said" onclick={() => saidAt?.scrollIntoView({ behavior: app.settings?.reduceMotion ? 'auto' : 'smooth', block: 'center' })}>
          <span class="faces">{#each sayers.slice(0, 3) as a (a.id)}<span><Avatar account={a} size={28} /></span>{/each}</span>
          {#if said.stars}<b><Icon name="star" size={15} />{said.stars.toLocaleString(locale(), { minimumFractionDigits: 1 })}</b>{/if}
          <span class="dim">{sayers.length === 1 ? 'from 1 person you follow' : `from ${sayers.length} people you follow`}</span>
        </button>
      {/if}
      {#if asked && !asked.mine && item.source === 'tmdb'}<p transition:fold class="credit">This is already requested. Your vote moves it up the list.</p>{/if}
      {#if about?.request?.status === 'declined' && item.source === 'tmdb'}<p transition:fold class="dim credit">An earlier request for this was declined.</p>{/if}
      {#if missing.length && !guide?.order.some((s) => s.kind === 'season' && !s.owned)}
        <div transition:fold class="missing panel">
          <span>Lightcone is missing {seasonList(missing)}.</span>
          {#if askedMissing && asked?.mine}
            <button in:appear class="btn on" disabled={asking} onclick={takeBack} title="Take the request back"><Icon name="check" size={16} />Requested</button>
          {:else}
            {#if askedMissing && asked}<button in:appear class="btn" disabled={asking} onclick={vote}><Icon name="send" size={16} />Vote for it<span class="vn" title={votesOf(asked.votes)}>{asked.votes}</span></button>{:else}<button in:appear class="btn" disabled={asking} onclick={() => ask(missing)}><Icon name="bell" size={16} />Request {missing.length === 1 ? 'it' : 'them'}</button>{/if}
          {/if}
        </div>
      {/if}
      {#if mine}
        <ListSheet open={sharing} collection={myCollectionId(item.id)} name={title} onclose={() => (sharing = false)} ondone={(l) => { sharing = false; app.navigate(listPath(l.id), true); }} />
        <Sheet open={naming} onclose={() => (naming = false)} title="Rename collection">
          <form class="rename" onsubmit={rename}><input class="input" bind:value={newName} maxlength="80" aria-label="Name" /><button class="btn primary">Save</button></form>
        </Sheet>
      {/if}
      {#if fixing}<FixSheet {item} open={fixing} onclose={() => (fixing = false)} />{/if}

      {#if item.overview && !(spoilers && item.kind === 'episode' && !item.watched)}
        <p transition:fold class="overview" translate="no">{item.overview}</p>
      {/if}
      {#if directors.length}<p transition:fold class="credit"><span class="dim">Directed by</span> {#each directors as d, i}{i ? ', ' : ''}<button class="plink" translate="no" onclick={() => openPerson(d)}>{d.name}</button>{/each}</p>{/if}
      {#if creator}<p transition:fold class="credit"><span class="dim">Created by</span> {creator}</p>{/if}

      {#if guide && item.kind !== 'episode'}
        <div transition:fold class="rem">
          <button onclick={() => choose({ audio: guide?.audio === 'sub' ? 'dub' : 'sub' })}>
            <span class="dim">Audio and subtitles</span>
            <b>{guide.audio === 'sub' ? 'Japanese, with subtitles' : guide.audio === 'dub' ? (guide.dubbed === false ? 'Dubbed, but this has no dub' : guide.partlyDubbed ? 'Dubbed, where there is a dub' : 'Dubbed') : 'As in Settings'}</b>
          </button>
          <button aria-pressed={guide.skipIntro === true} onclick={() => choose({ skipIntro: guide?.skipIntro !== true })}>
            <span class="dim">Skip openings and endings</span>
            <b>{guide.skipIntro === true ? 'On' : guide.skipIntro == null && app.settings?.autoSkipIntro ? 'Openings only' : 'Off'}</b>
          </button>
        </div>
      {/if}

      {#if trivia}
        <aside transition:fold class="trivia panel">
          <span class="label kicker">Did you know?</span>
          <p translate="no">{trivia.text}</p>
          <a class="dim src" href={trivia.url} target="_blank" rel="noopener">{trivia.source}</a>
        </aside>
      {/if}
     </div>
    </section>

    {#if page?.seasons?.length}
      <section transition:fold class="episodes">
        {#if guide}
          <AnimeGuide id={item.id} {title} {guide} nextId={page.next?.id} onseason={toSeason} />
          <h2 transition:fold class="label epshead" bind:this={episodesAt}>Episodes</h2>
        {/if}
        <div class="slot"><div class="epcard panel" bind:this={card}>
        {#if page.seasons.length > 1}
          <div transition:fold class="srow"><div class="scroll-x seasons" use:sideways={{ at: season }}>
            {#each page.seasons as s (s.key)}
              <button class="chip" class:on={s.key === season} onclick={() => pickSeason(s.key)}>{s.title}</button>
            {/each}
          </div>{#if current}<SeasonMenu show={item} season={current} {title} />{/if}</div>
        {/if}
        {#if current}
          {#key current.key}
            <ol in:appear class="eps" use:atNext>
              {#each listed as e, i (e.id)}
                {@const prog = e.position && e.duration ? e.position / e.duration : 0}
                <li>
                  <button class="ep" onclick={() => episodeTap(e)} use:longpress={() => menu.open(e)}>
                    <div class="thumb chamfer" style="--tile: {tileColor(e.title, app.theme)}">
                      {#if e.poster && !(spoilers && !e.watched)}<Cover src={e.poster} />{/if}
                      <span class="playicon"><Icon name="play" size={18} /></span>
                      {#if prog > 0.01 && !e.watched}<span transition:fold class="bar"><span style="width: {prog * 100}%"></span></span>{/if}
                    </div>
                    <div class="eptext">
                      <span class="eptitle" translate="no"><span class="num">{e.index ?? from + i + 1}</span>{e.title}</span>
                      <span class="dim epmeta">{e.durationText ?? ''}{#if e.watched} · <span transition:fold class="tick">✓ Watched</span>{/if}</span>
                      {#if e.overview && !(spoilers && !e.watched) && app.size !== 'compact'}<span transition:fold class="epov dim" translate="no">{e.overview}</span>{/if}
                    </div>
                  </button>
                  {#if !tv.on}<button class="epmore dim" onclick={() => menu.open(e)} aria-label="More" title="More" aria-haspopup="dialog"><Icon name="more" size={19} stroke={3} /></button><button class="talkb dim" class:some={!!counts[e.id]} onclick={() => (talking = e)} aria-label="Talk about this episode" title="Talk about this episode"><Icon name="comment" size={19} />{#if counts[e.id]}<span>{counts[e.id]}</span>{/if}</button>{/if}
                </li>
              {/each}
            </ol>
          {/key}
          {#if long}<button transition:fold class="btn ghost every" aria-expanded={allEpisodes} onclick={toggleAll}>{allEpisodes ? 'Show fewer episodes' : `Show all ${current.episodes.length} episodes`}</button>{/if}
        {/if}
        </div></div>
      </section>
    {/if}

    <div class="rows">
      {#if item.kind === 'episode' && !item.notInLibrary}<section in:appear class="eptalk"><h2 class="label">Episode talk</h2><EpisodeTalk id={item.id} /></section>{/if}
      {#if said?.reviews.length}<div transition:fold bind:this={saidAt}><FriendsSay about={said} /></div>{/if}
      {#if guide && item.kind === 'movie'}<div transition:fold class="inrows"><AnimeGuide id={item.id} {title} {guide} /></div>{/if}
      {#if tracks.length}
        <ol in:appear class="tracks panel">
          {#each tracks as t, i (t.id)}
            {@const now = music.current?.id === t.id}
            {#if discs && (i === 0 || (tracks[i - 1].season ?? 1) !== (t.season ?? 1))}<li transition:fold class="disc label dim">Disc {t.season ?? 1}</li>{/if}
            <li>
              <button class="trk" class:now onclick={() => item && music.play(tracks, i, false, item)}>
                <span class="tn">
                  {#if now && music.playing}<span in:appear class="eq" aria-label="Playing"><i></i><i></i><i></i></span>{:else}{t.index ?? i + 1}{/if}
                </span>
                <span class="tt">
                  <span class="ttl1" translate="no">{t.title}</span>
                  {#if t.subtitle && t.subtitle !== item?.subtitle}<span transition:fold class="dim small" translate="no">{t.subtitle}</span>{/if}
                </span>
                <span class="td dim">{t.duration ? fmtTime(t.duration) : ''}</span>
              </button>
            </li>
          {/each}
        </ol>
      {:else if page?.children?.length}
        <div in:appear class="grid">
          {#each page.children as c, i (c.id)}<Poster item={c} />{/each}
        </div>
      {/if}
      {#if item.source === 'tmdb' && item.kind === 'show' && about?.seasons.length}
        <section transition:fold class="cast">
          <h2 class="label">Seasons</h2>
          <div class="scroll-x people" use:sideways>
            {#each about.seasons as s, i (i)}
              <div class="season">
                <div class="sposter" style="--tile: {tileColor(s.title, app.theme)}">
                  {#if s.poster}<Cover src={s.poster} />{:else}<span in:appear>{s.number}</span>{/if}
                </div>
                <span class="pname" translate="no">{s.title}</span>
                <span class="prole dim">{[s.year, `${s.episodes} episode${s.episodes === 1 ? '' : 's'}`].filter(Boolean).join(' · ')}</span>
              </div>
            {/each}
          </div>
        </section>
      {/if}
      {#if cast.length}
        <section transition:fold class="cast">
          <h2 class="label">Cast</h2>
          <div class="scroll-x people" use:sideways>
            {#each cast.slice(0, 20) as p, i (i)}
              <button class="person" onclick={() => openPerson(p)}>
                <div class="face" style="--tile: {tileColor(p.name, app.theme)}">
                  {#if p.photo}<Cover src={p.photo} />{:else}<span in:appear translate="no">{p.name.split(' ').map((w) => w[0]).slice(0, 2).join('')}</span>{/if}
                </div>
                <span class="pname" translate="no">{p.name}</span>
                <span class="prole dim" translate="no">{p.role ?? ''}</span>
              </button>
            {/each}
          </div>
        </section>
      {/if}
      {#if page?.extras?.length}
        <section transition:fold class="extras">
          <h2 class="label">Extras</h2>
          <div class="scroll-x xlist" use:sideways>
            {#each page.extras as x (x.key)}
              <button class="extra" onclick={() => playExtra(x.key)}>
                <span class="xthumb" style="--tile: {tileColor(x.title, app.theme)}">
                  {#if x.thumb}<Cover src={x.thumb} />{/if}
                  <span class="playicon"><Icon name="play" size={18} /></span>
                  {#if x.duration}<span transition:fold class="xdur">{fmtTime(x.duration)}</span>{/if}
                </span>
                <span class="pname" translate="no">{x.title}</span>
                <span class="prole dim">{x.kind}</span>
              </button>
            {/each}
          </div>
        </section>
      {/if}
      {#if page?.series?.length}<Row title="In the series" items={page.series} />{/if}
      {#if page?.similar?.length}<Row title="More like this" items={page.similar} />{/if}
    </div>
  </article>
{/if}

<Sheet open={!!talking} onclose={() => (talking = null)} title="Episode talk" wide>
  {#if talking}<p class="dim epname" translate="no">{`S${talking.season ?? 1} E${talking.index ?? '?'} · ${talking.title}`}</p><div class="eproom"><EpisodeTalk id={talking.id} onchange={(t) => (counts = { ...counts, [t.episode]: t.comments })} /></div>{/if}
</Sheet>

{#if page?.canCast && target}<CastSheet open={casting} item={target} apps={!page.item.id.startsWith('local-')} position={resumable ? (target.position ?? 0) : 0} onclose={() => (casting = false)} />{/if}

<style>
  .vn { min-width: 22px; padding: 1px 6px; border-radius: 11px; background: color-mix(in srgb, currentColor 18%, transparent); font-size: 12.5px; font-weight: 700; text-align: center; font-variant-numeric: tabular-nums; }
  .eptalk { max-width: 760px; margin-bottom: 28px; padding: 0 var(--gutter); }
  .eptalk h2 { margin: 0 0 12px; font-size: 19px; }
  .epname { margin: -4px 0 14px; font-size: 14.5px; }
  .eproom { min-height: 36vh; }
  .eps li { position: relative; }
  .eps li:has(> .talkb) .ep { padding-right: 58px; }
  .epmore { position: absolute; right: 6px; top: calc(50% - 44px); min-width: 44px; min-height: 44px; display: grid; place-items: center; border-radius: var(--radius); }
  @media (hover: hover) { .epmore:hover { background: rgba(var(--text-rgb), 0.08); color: var(--text); } }
  .talkb { position: absolute; right: 6px; top: 50%; display: flex; align-items: center; gap: 5px; min-width: 44px; min-height: 44px; justify-content: center; border-radius: var(--radius); font-size: 13.5px; font-weight: 650; }
  .talkb.some { color: var(--accent-text); }
  @media (hover: hover) { .talkb:hover { background: rgba(var(--text-rgb), 0.08); color: var(--text); } }
  .plink:hover { text-decoration: underline; }
  @media (hover: hover) {
    .ep:hover, .trk:hover { background: rgba(var(--text-rgb), 0.07); }
    .thumb .playicon, .xthumb .playicon, .face, .thumb :global(img), .xthumb :global(img) { transition: transform 0.35s var(--ease), opacity 0.2s; }
    .ep:hover .playicon, .extra:hover .playicon { opacity: 1; transform: scale(1.12); }
    .ep:hover .thumb :global(img), .extra:hover .xthumb :global(img) { transform: scale(1.04); }
    button.person:hover .face { transform: scale(1.05); }
  }
  .rename { display: flex; gap: 10px; }
  button.person { text-align: center; }
  .pad { padding: 0 var(--gutter); }
  .tracks { list-style: none; margin: 0 var(--gutter) 28px; padding: 6px; }
  .disc { padding: 14px 12px 6px; font-size: 12px; }
  .trk { display: flex; align-items: center; gap: 14px; width: 100%; min-height: 52px; padding: 6px 12px; border-radius: calc(var(--radius) - 4px); text-align: left; transition: background 0.2s; }
  .trk:active { background: var(--panel-hi); }
  .trk.now .ttl1, .trk.now .tn { color: var(--accent-text); }
  .tn { width: 22px; flex: none; text-align: right; font-variant-numeric: tabular-nums; color: var(--dim, rgba(255,255,255,.55)); }
  .tt { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
  .ttl1 { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .td { flex: none; font-size: 14px; font-variant-numeric: tabular-nums; }
  .small { font-size: 13px; }
  .eq { display: inline-flex; align-items: flex-end; gap: 2px; height: 14px; }
  .eq i { width: 3px; background: var(--accent-text); border-radius: 1px; animation: eq 0.9s ease-in-out infinite; }
  .eq i:nth-child(2) { animation-delay: -0.3s; }
  .eq i:nth-child(3) { animation-delay: -0.6s; }
  @keyframes eq { 0%, 100% { height: 30%; } 50% { height: 100%; } }
  .extras { margin-bottom: 26px; }
  .extras h2 { margin: 0 0 10px; padding: 0 var(--gutter); font-size: 19px; }
  .xlist { display: flex; gap: 14px; padding: 0 var(--gutter) 6px; }
  .extra { flex: none; width: clamp(200px, 30cqw, 280px); display: flex; flex-direction: column; gap: 4px; text-align: left; }
  .xthumb { position: relative; aspect-ratio: 16 / 9; border-radius: var(--radius); overflow: hidden; margin-bottom: 4px; background: linear-gradient(150deg, var(--tile), color-mix(in srgb, var(--tile) 40%, #000)); transition: transform 0.25s var(--ease, ease); }
  .extra:active .xthumb { transform: scale(0.97); }
  .xthumb .playicon { position: absolute; inset: auto auto 10px 10px; width: 34px; height: 34px; display: grid; place-items: center; border-radius: 50%; background: rgba(0, 0, 0, 0.55); backdrop-filter: blur(8px); -webkit-backdrop-filter: blur(8px); color: #fff; }
  .xdur { position: absolute; right: 8px; bottom: 8px; padding: 2px 7px; border-radius: 6px; font-size: 12px; font-variant-numeric: tabular-nums; background: rgba(0, 0, 0, 0.6); color: #fff; }
  .loading { padding: 0 var(--gutter); }
  .bk { height: 50vh; border-radius: var(--radius-lg); margin-top: 8px; }
  .page {
    position: relative;
    padding-bottom: 40px;
  }
  .backdrop {
    position: absolute;
    inset: calc(-1 * var(--over, 0px)) 0 auto 0; /* up to the top of a title's window */
    height: min(70vh, 640px);
    overflow: hidden;
    z-index: -1;
    background: radial-gradient(100% 80% at 70% 0%, color-mix(in srgb, var(--tile) 70%, transparent), transparent 70%);
    mask-image: linear-gradient(to bottom, #000 40%, transparent);
    -webkit-mask-image: linear-gradient(to bottom, #000 40%, transparent);
  }
  .bimg {
    position: absolute;
    /* Drawn at a quarter of the size and scaled up: the same soft picture for a fraction of the work. */
    left: -10%;
    top: -10%;
    width: 30%;
    height: 30%;
    transform: scale(4);
    transform-origin: 0 0;
    filter: blur(8.5px) saturate(1.3) brightness(0.55);
  }
  .bimg :global(img) {
    object-position: center 25%;
  }
  .bimg.sharp {
    inset: 0;
    width: auto;
    height: auto;
    transform: none;
    background-size: cover;
    background-position: center 20%;
    filter: saturate(1.1) brightness(0.42);
  }
  /* A light theme has dark words: its backdrop is a tint, not a dark picture. */
  :global(html[data-light='1']) .backdrop { opacity: 0.32; }
  :global(html[data-light='1']) .bimg { filter: blur(8.5px) saturate(1.2) brightness(1.15); }
  .where {
    display: inline-block;
    margin: 10px 0 0;
    padding: 4px 11px;
    border-radius: 999px;
    border: 1px solid var(--line);
    background: color-mix(in srgb, var(--panel) 70%, transparent);
    font-size: 13px;
    font-weight: 600;
  }
  .missing {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 10px 16px;
    max-width: 70ch;
    margin: 12px 0 4px;
    padding: 10px 12px 10px 16px;
    font-size: 14.5px;
  }
  .season { flex: 0 0 118px; display: flex; flex-direction: column; gap: 3px; }
  .sposter {
    aspect-ratio: 2/3;
    border-radius: var(--radius);
    overflow: hidden;
    display: grid;
    place-items: center;
    background: var(--tile);
    color: #fff;
    font-size: 30px;
    font-weight: 800;
    border: var(--hairline) solid var(--line);
    margin-bottom: 4px;
  }
  .top {
    position: sticky;
    top: 0;
    z-index: 5;
    padding: calc(10px + var(--safe-top)) var(--gutter) 0;
    pointer-events: none;
  }
  .top .btn { pointer-events: auto; }
  .glass {
    background: color-mix(in srgb, var(--bg) 45%, transparent);
    backdrop-filter: blur(16px);
    -webkit-backdrop-filter: blur(16px);
  }
  .info {
    padding: 8px var(--gutter) 0;
    max-width: 1100px;
  }
  .head {
    display: flex;
    gap: 20px;
    align-items: flex-end;
  }
  .poster {
    position: relative;
    flex: none;
    width: clamp(110px, 22cqw, 210px);
    aspect-ratio: 2/3;
    border-radius: var(--radius);
    overflow: hidden;
    box-shadow: 0 26px 50px -18px rgba(0, 0, 0, 0.85);
    border: var(--hairline) solid var(--line);
  }
  .poster.cases { width: clamp(150px, 26cqw, 250px); aspect-ratio: auto; overflow: visible; clip-path: none; border: 0; box-shadow: none; }
  .titles { min-width: 0; padding-bottom: 4px; }
  .kicker {
    display: inline-block;
    font-size: 12.5px;
    font-weight: 700;
    letter-spacing: 0.1em;
    text-transform: uppercase;
    color: var(--accent-text);
    margin-bottom: 4px;
  }
  h1 {
    margin: 0;
    font-size: clamp(26px, 5cqw, 46px);
    line-height: 1.05;
    font-weight: 800;
  }
  .meta { margin: 8px 0 0; font-size: 14.5px; }
  .other { margin: 6px 0 0; font-size: 17px; font-weight: 600; line-height: 1.35; }
  .rem { max-width: 460px; margin: 18px 0 4px; border-top: 1px solid var(--line); }
  .rem button { display: flex; justify-content: space-between; align-items: center; gap: 16px; width: 100%; min-height: 50px; border-bottom: 1px solid var(--line); font-size: 14.5px; text-align: left; }
  .rem b { font-weight: 600; text-align: right; }
  .epshead { margin: 0 0 12px; font-size: 19px; font-weight: 700; scroll-margin-top: calc(72px + var(--safe-top)); }
  .inrows { padding: 8px var(--gutter) 0; max-width: 820px; }
  .genres { margin: 4px 0 0; font-size: 13.5px; }
  .actions {
    display: flex;
    gap: 10px;
    margin: 20px 0 6px;
    flex-wrap: wrap;
  }
  .btn.big { min-height: 48px; padding: 0 24px; font-size: 16px; }
  .btn.on { color: var(--accent-text); border-color: color-mix(in srgb, var(--accent) 50%, transparent); }
  .overview {
    max-width: 70ch;
    line-height: 1.55;
    font-size: 15.5px;
    margin: 14px 0 6px;
    animation: fade 0.25s var(--ease);
  }
  .credit { font-size: 14.5px; margin: 6px 0; }
  .trivia {
    margin: 18px 0 4px;
    padding: 14px 16px;
    max-width: 70ch;
    background: color-mix(in srgb, var(--panel) 75%, transparent);
  }
  .trivia p { margin: 6px 0; line-height: 1.5; font-size: 14.5px; }
  .src { font-size: 12.5px; }

  .episodes {
    padding: 22px var(--gutter) 0;
    animation: fade 0.25s var(--ease);
  }
  .epcard { scroll-margin-top: calc(70px + var(--safe-top)); padding: 12px 8px 8px; border-radius: var(--radius-lg); }
  .srow { flex: none; display: flex; align-items: flex-start; }
  .srow > :global(.btn) { margin: -3px 0 0 2px; }
  .seasons {
    display: flex;
    flex: 1;
    min-width: 0;
    gap: 8px;
    margin: 0 4px;
    padding-bottom: 10px;
  }
  .every { width: 100%; min-height: 44px; margin-top: 6px; }
  .chip {
    flex: none;
    min-height: 38px;
    padding: 0 16px;
    border-radius: 999px;
    background: var(--panel);
    border: 1px solid var(--line);
    font-weight: 600;
    font-size: 14px;
    transition: background-color 0.2s, color 0.2s;
  }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .eps {
    list-style: none;
    margin: 0;
    padding: 0;
    display: flex;
    flex-direction: column;
    gap: 6px;
    animation: fade 0.22s var(--ease);
  }
  .ep {
    display: flex;
    gap: 14px;
    align-items: center;
    width: 100%;
    padding: 8px;
    border-radius: var(--radius);
    text-align: left;
    transition: background-color 0.15s, transform 0.2s var(--ease);
  }
  .ep:active { background: var(--panel); transform: scale(0.985); }
  .thumb {
    position: relative;
    flex: none;
    width: clamp(128px, 24cqw, 200px);
    aspect-ratio: 16/9;
    border-radius: calc(var(--radius) * 0.8);
    overflow: hidden;
    background: linear-gradient(135deg, var(--tile), color-mix(in srgb, var(--tile) 60%, black));
  }
  .playicon {
    position: absolute;
    inset: 0;
    display: grid;
    place-items: center;
    color: #fff;
    opacity: 0.85;
    filter: drop-shadow(0 2px 6px rgba(0, 0, 0, 0.6));
  }
  .bar { position: absolute; left: 6px; right: 6px; bottom: 6px; height: 3px; border-radius: 2px; background: rgba(255,255,255,0.3); overflow: hidden; }
  .bar span { display: block; height: 100%; background: var(--accent); }
  .eptext { display: flex; flex-direction: column; gap: 3px; min-width: 0; }
  .eptitle { font-weight: 600; font-size: 15px; line-height: 1.25; }
  .num { color: var(--dim); margin-right: 8px; font-variant-numeric: tabular-nums; }
  .epmeta { font-size: 13px; }
  .tick { color: var(--accent-text); }
  .epov {
    font-size: 13.5px;
    line-height: 1.4;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
  }

  .said { display: flex; align-items: center; gap: 10px; min-height: 44px; margin-top: 12px; font-size: 15px; text-align: left; }
  .said b { display: inline-flex; align-items: center; gap: 4px; }
  .said b :global(svg) { fill: var(--accent); color: var(--accent); }
  .faces { display: flex; }
  .faces > span { border-radius: 50%; box-shadow: 0 0 0 2px var(--bg); }
  .faces > span + span { margin-left: -9px; }
  @media (hover: hover) { .said:hover .dim { text-decoration: underline; text-underline-offset: 3px; } }
  .rows { padding-top: 26px; }
  .grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(118px, 1fr));
    gap: 18px 12px;
    padding: 0 var(--gutter) 24px;
  }
  .cast { margin-bottom: 26px; }
  .cast h2 { margin: 0 0 10px; padding: 0 var(--gutter); font-size: 19px; }
  .people { display: flex; gap: 14px; padding: 0 var(--gutter); }
  .person { flex: 0 0 88px; display: flex; flex-direction: column; align-items: center; text-align: center; gap: 2px; }
  .face {
    width: 76px;
    height: 76px;
    border-radius: 50%;
    overflow: hidden;
    background: var(--tile);
    display: grid;
    place-items: center;
    font-weight: 700;
    color: #fff;
    margin-bottom: 6px;
    box-shadow: 0 8px 18px -10px rgba(0,0,0,0.8);
  }
  .pname { font-size: 13px; font-weight: 600; line-height: 1.2; }
  .prole { font-size: 12px; line-height: 1.2; }

  /* iPad: info on the left, seasons and episodes on the right. */
  .page.split {
    display: grid;
    grid-template-columns: minmax(340px, 44%) minmax(0, 1fr);
    grid-template-areas: 'top top' 'info eps' 'rows rows';
    column-gap: 8px;
  }
  .split .top { grid-area: top; }
  /* The column is as tall as the episodes beside it; its content stays in view inside it and stops at its end. */
  .split .info { grid-area: info; }
  .split .stay { position: sticky; top: var(--over, calc(64px + var(--safe-top))); }
  .split .head { flex-direction: column; align-items: flex-start; }
  .split .episodes { grid-area: eps; padding-top: 8px; }
  .split .rows { grid-area: rows; }
  /* The episode card is as tall as the details beside it, never taller than the window, and scrolls inside. */
  .inner .episodes { display: flex; flex-direction: column; }
  .inner .slot { flex: 1 1 0; display: flex; flex-direction: column; min-height: min(460px, 100dvh - 150px); max-height: max(300px, 100dvh - 150px); }
  .inner .epcard { flex: 0 1 auto; min-height: 0; display: flex; flex-direction: column; }
  .inner .eps:global(.more) { -webkit-mask-image: linear-gradient(#000 calc(100% - 48px), transparent); mask-image: linear-gradient(#000 calc(100% - 48px), transparent); }
  .inner .eps { position: relative; flex: 0 1 auto; min-height: 0; overflow: hidden auto; scrollbar-width: thin; scrollbar-color: var(--line) transparent; }
</style>
