<script lang="ts" module>
  import { sideways } from '../lib/sideways';
  import { appear, flow, fold } from '../lib/motion';
  /** How far down each list was drawn when it was left. */
  const drawn = new Map<string, number>();
</script>

<script lang="ts">
  // Anime has a page of its own: everything in it at a glance, its series, and its movies with the place
  // each one has in its series. A season, genre or studio opens as a list.
  import { untrack } from 'svelte';
  import { locale } from '../lib/i18n.svelte';
  import type { Item } from '../lib/api';
  import { animeName, animePath, groupLabel, groups, inGroup, type Anime, type AnimePage, type Kind } from '../lib/anime';
  import Cover from '../components/Cover.svelte';
  import CaseTile from '../components/CaseTile.svelte';
  import Hero from '../components/Hero.svelte';
  import Icon from '../components/Icon.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Poster from '../components/Poster.svelte';
  import Row from '../components/Row.svelte';
  import Sheet from '../components/Sheet.svelte';
  import { fresh, peek } from '../lib/cache';
  import { whenNear } from '../lib/more';
  import { app, itemPath } from '../lib/store.svelte';
  import { tileColor } from '../lib/themes';

  let { section, pick }: { section: string; pick: string } = $props();

  let answer = $state.raw<AnimePage | null>(peek<AnimePage>(animePath) ?? null);
  let error = $state('');
  let timer = 0;
  let tries = 0;
  function load() {
    clearTimeout(timer);
    fresh<AnimePage>(animePath).then((r) => {
      if (!r) return;
      answer = r.data;
      error = '';
      // The first time, studios, seasons and dates are still being looked up behind the page.
      if (r.data.filling && tries++ < 40) timer = window.setTimeout(load, tries < 4 ? 700 : 2500);
    }).catch((e) => (error = (e as Error).message));
  }
  $effect(() => {
    void app.dirty;
    untrack(() => { tries = 0; load(); });
    return () => clearTimeout(timer);
  });

  const every = $derived(answer?.items ?? []);
  const audio = $derived(app.settings?.animeAudio ?? '');
  const all = $derived(audio ? every.filter((a) => (audio === 'sub' ? a.subbed : a.dubbed)) : every);
  /** Titles whose files don't say what language they're in: in neither list. */
  const unsaid = $derived(audio ? every.filter((a) => a.subbed == null).length : 0);
  const byId = $derived(new Map(every.map((a) => [a.item.id, a])));
  const here = $derived(new Set(all.map((a) => a.item.id)));
  const kept = (i: Item) => !audio || here.has(i.kind === 'episode' ? (i.parentId ?? '') : i.id);
  /** The same item under the name picked at the top. */
  const named = (a: Anime): Item => ({ ...a.item, title: animeName(a) });
  const episode = (i: Item): Item => {
    const show = i.parentId ? byId.get(i.parentId) : byId.get(i.id);
    if (!show) return i;
    return i.kind === 'episode' ? { ...i, parentTitle: animeName(show) } : { ...i, title: animeName(show) };
  };
  const series = $derived(all.filter((a) => a.item.kind === 'show'));
  const movies = $derived(all.filter((a) => a.item.kind === 'movie'));
  const resume = $derived((answer?.resume ?? []).filter(kept).map(episode));
  const upNext = $derived((answer?.upNext ?? []).filter(kept).map(episode));

  const seasons = $derived(groups(series, 'season'));
  const genres = $derived(groups(all, 'genre'));
  const studios = $derived(groups(all, 'studio'));

  // ---- airing this week, Monday to Sunday on this device's calendar ----
  const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  const today = iso(new Date());
  const week = $derived.by(() => {
    const now = new Date();
    const days = Array.from({ length: 7 }, (_, i) => new Date(now.getFullYear(), now.getMonth(), now.getDate() - ((now.getDay() + 6) % 7) + i));
    return days.map((d) => ({
      day: iso(d),
      name: d.toLocaleDateString(locale(), { weekday: 'long' }),
      shows: series.flatMap((a) => a.dates.filter((x) => x.date === iso(d)).map((x) => ({ a, x }))),
    }));
  });
  const airs = $derived(week.some((d) => d.shows.length));

  // ---- lists ----
  const filters = { All: () => true, Unwatched: (a: Anime) => !!a.item.unwatched, 'In progress': (a: Anime) => a.started && !!a.item.unwatched, Airing: (a: Anime) => a.airing, Watched: (a: Anime) => a.started && !a.item.unwatched } as Record<string, (a: Anime) => boolean>;
  const shown = $derived(Object.keys(filters).filter((f) => f !== 'Airing' || series.some(filters[f])));
  const stored = (() => { try { return JSON.parse(localStorage.getItem('lc.anime') ?? '{}'); } catch { return {}; } })();
  let filter = $state<string>(stored.filter in filters ? stored.filter : 'All');
  let sort = $state<string>(stored.sort ?? 'Title');
  let desc = $state<boolean>(!!stored.desc);
  let sheet = $state(false);
  let allStudios = $state(false);
  $effect(() => {
    try { localStorage.setItem('lc.anime', JSON.stringify({ filter, sort, desc })); } catch {}
  });
  const on = $derived(shown.includes(filter) ? filter : 'All');
  const sorts: Record<string, string> = { Title: 'Title', Added: 'Recently added', Year: 'Year' };
  const bare = (s: string) => s.replace(/^(the|a|an) /i, '');
  const collate = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' });
  const sorted = (list: Anime[]) => {
    const keyed = list.map((a) => ({ a, t: bare(animeName(a)) }));
    const by = sort === 'Added' ? (x: Anime, y: Anime) => (x.item.added ?? '').localeCompare(y.item.added ?? '') : sort === 'Year' ? (x: Anime, y: Anime) => (x.item.year ?? 0) - (y.item.year ?? 0) : () => 0;
    keyed.sort((x, y) => (by(x.a, y.a) || (sort === 'Title' ? collate.compare(x.t, y.t) : 0)) * (desc ? -1 : 1) || collate.compare(x.t, y.t));
    return keyed.map((k) => k.a);
  };
  function pickSort(s: string) {
    if (s === sort) desc = !desc;
    else { sort = s; desc = s !== 'Title'; }
  }
  const list = $derived(pick ? sorted(all.filter((a) => inGroup(a, section, pick))) : section === 'series' ? sorted(series.filter(filters[on])) : []);
  const tied = $derived(movies.filter((a) => a.fit && byId.has(a.fit.showId)).sort((x, y) => collate.compare(animeName(byId.get(x.fit!.showId)!), animeName(byId.get(y.fit!.showId)!)) || (x.item.year ?? 0) - (y.item.year ?? 0)));
  const alone = $derived(sorted(movies.filter((a) => !a.fit || !byId.has(a.fit.showId))));

  const PART = 48;
  // svelte-ignore state_referenced_locally
  const spot = section + '/' + pick;
  // svelte-ignore state_referenced_locally
  let limit = $state(app.returning > 0 ? Math.max(PART, drawn.get(spot) ?? 0) : PART);
  $effect(() => { drawn.set(section + '/' + pick, limit); });

  const go = (s: string) => { limit = PART; app.navigate(s ? `/anime/${s}` : '/anime', true); };
  const open = (kind: Kind, id: string) => { limit = PART; app.navigate(`/anime/${kind}/${encodeURIComponent(id)}`); };
  const under = (a: Anime) => audio === 'dub' && a.partlyDubbed ? 'Partly dubbed' : [a.item.year, a.studio].filter(Boolean).join(' · ');

  const sections = [['', 'Everything'], ['series', 'Series'], ['movies', 'Movies']];
  const langs = [['english', 'English'], ['romaji', 'Rōmaji'], ['japanese', '日本語']] as const;
  // Picking one shows only the titles here in that version, and plays them that way. All: everything, in the
  // languages from Settings.
  const audios = [['', 'All'], ['sub', 'Subbed'], ['dub', 'Dubbed']] as const;
</script>

{#snippet grid(of: Anime[])}
  <div class="grid" class:big={app.size === 'regular'} use:flow>
    {#each of.slice(0, limit) as a (a.item.id)}
      <Poster item={named(a)} note={under(a)} flag={a.airing ? 'Airing' : undefined} />
    {/each}
  </div>
  {#if of.length > limit}<div use:whenNear={() => (limit += PART)}></div>{/if}
{/snippet}

{#snippet left()}
  {#if unsaid && !answer?.filling}<p transition:fold class="dim unsaid">{unsaid === 1 ? '1 title is left out because its file doesn’t say what language it’s in.' : `${unsaid} titles are left out because their files don’t say what language they’re in.`}</p>{/if}
{/snippet}

{#if pick}
  <header in:appear class="picked">
    <button class="btn round ghost" onclick={() => app.back('/anime')} aria-label="Back"><Icon name="back" /></button>
    <h1 class="label" translate={section === 'studio' ? 'no' : undefined}>{groupLabel(section, pick)}</h1>
    {#if answer}<span transition:fold class="n">{list.length.toLocaleString(locale())}</span>{/if}
  </header>
{:else}
  <PageHeader title="Anime" />
  <div in:appear class="controls">
    <div class="seg" role="group" aria-label="Section">
      {#each sections as [id, label] (id)}
        <button class:on={section === id} aria-pressed={section === id} onclick={() => go(id)}>{label}</button>
      {/each}
    </div>
    <div class="opts">
      <div role="group" aria-label="Title language">
        <span class="lab">Titles</span>
        <div class="seg small">
        {#each langs as [id, label] (id)}
          {@const mine = (app.settings?.animeTitles || 'english') === id}
          <button class:on={mine} aria-pressed={mine} translate="no" onclick={() => app.save({ animeTitles: id })}>{label}</button>
        {/each}
        </div>
      </div>
      <div role="group" aria-label="Audio">
        <span class="lab">Audio</span>
        <div class="seg small">
        {#each audios as [id, label] (id)}
          {@const mine = audio === id}
          <button class:on={mine} aria-pressed={mine} onclick={() => { limit = PART; void app.save({ animeAudio: id }); }}>{label}</button>
        {/each}
        </div>
      </div>
    </div>
  </div>
{/if}

{#if !answer}
  {#if error}<p in:appear class="dim empty">{error}</p>
  {:else}<div in:appear class="grid">{#each Array(12) as _}<div class="skeleton ph chamfer"></div>{/each}</div>{/if}
{:else if !every.length}
  <p in:appear class="dim empty">{answer.filling ? 'Looking for anime in your library…' : 'No anime yet. Series and movies from Japan show up here by themselves when they’re added.'}</p>
{:else if !all.length}
  <div in:appear class="empty dim">
    {#if answer.filling}<p in:appear>Looking at which languages your anime has…</p>
    {:else}
      <p in:appear>{audio === 'sub' ? 'Nothing here in Japanese with subtitles.' : 'Nothing here is dubbed.'}</p>
      {@render left()}
      <button in:appear class="chip tall" onclick={() => app.save({ animeAudio: '' })}>Show all anime</button>
    {/if}
  </div>
{:else if pick}
  {#if list.length}{@render grid(list)}{:else}<p in:appear class="dim empty">Nothing here.</p>{/if}
{:else if section === 'series'}
  <div in:appear class="bar">
    <h2 class="label">{on === 'All' ? 'All series' : on}<span class="n">{list.length.toLocaleString(locale())}</span></h2>
    <div class="scroll-x filters" use:sideways role="group" aria-label="Show">
      {#each shown as f (f)}<button class="chip" class:on={on === f} aria-pressed={on === f} onclick={() => { filter = f; limit = PART; }}>{f}</button>{/each}
    </div>
    <button class="chip sort" onclick={() => (sheet = true)} aria-label="Sort by"><Icon name="sort" size={17} /><span>{sorts[sort] ?? sort}</span><span class="dim">{desc ? '↓' : '↑'}</span></button>
  </div>
  {#if list.length}{@render grid(list)}{:else}<p in:appear class="dim empty">Nothing here with this filter.</p>{/if}
{:else if section === 'movies'}
  {#if tied.length}
    <section transition:fold class="shelf">
      <h2 class="label">Part of a series</h2>
      <p class="lead dim">Where each one fits, and whether you’re there yet.</p>
      <div class="films">
        {#each tied as a (a.item.id)}
          {@const show = animeName(byId.get(a.fit!.showId)!)}
          {@const fit = a.fit!}
          <button class="film" onclick={() => app.navigate(itemPath(a.item.id))}>
            <span class="fposter" style="--tile: {tileColor(a.item.title, app.theme)}">{#if a.item.poster}<Cover src={a.item.poster} />{/if}</span>
            <span class="ftext">
              <strong translate="no">{animeName(a)}</strong>
              <span class="when">
                {#if fit.after != null}<span in:appear>Watch after season {fit.after} of</span> <span in:appear translate="no">{show}</span>
                {:else if fit.episode}<span in:appear>Came out around episode {fit.episode} of</span> <span in:appear translate="no">{show}</span>
                {:else}<span in:appear>Goes with</span> <span in:appear translate="no">{show}</span>{/if}
              </span>
              {#if a.item.watched}<span in:appear class="wait">✓ Watched</span>
              {:else if fit.after == null && !fit.episode}<span in:appear class="ok">Watch any time</span>
              {:else if fit.left === 0}<span in:appear class="ok">You’re ready for it</span>
              {:else}<span in:appear class="wait">{fit.left === 1 ? '1 episode to go' : `${fit.left} episodes to go`}</span>{/if}
            </span>
          </button>
        {/each}
      </div>
    </section>
  {/if}
  {#if alone.length}
    <section transition:fold class="shelf">
      <h2 class="label">{tied.length ? 'Stand-alone movies' : 'All movies'}<span class="n">{alone.length.toLocaleString(locale())}</span></h2>
      {@render grid(alone)}
    </section>
  {/if}
  {#if !movies.length}<p transition:fold class="dim empty">No anime movies yet.</p>{/if}
{:else}
  {#if resume.length}<Hero item={resume[0]} resume />{/if}
  <Row title="Up next" items={upNext} wide />

  {#if airs}
    <section transition:fold class="shelf">
      <h2 class="label">Airing this week</h2>
      <div class="week scroll-x" use:sideways>
        {#each week as d (d.day)}
          <div class="day" class:none={!d.shows.length} class:now={d.day === today}>
            <b><span class="wd" translate="no">{d.name}</span>{#if d.day === today}<span transition:fold class="tag">Today</span>{/if}</b>
            {#each d.shows as { a, x } (a.item.id + x.episode)}
              <button onclick={() => app.navigate(itemPath(a.item.id))}>
                <span class="dposter" style="--tile: {tileColor(a.item.title, app.theme)}">{#if a.item.poster}<Cover src={a.item.poster} />{/if}</span>
                <span><span class="dname" translate="no">{animeName(a)}</span><span class="dsub">{x.last ? `Episode ${x.episode}, the last one` : `Episode ${x.episode}`}</span></span>
              </button>
            {/each}
          </div>
        {/each}
      </div>
    </section>
  {/if}

  {#each [['Seasons', seasons], ['Genres', genres]] as const as [title, of] (title)}
    {#if of.length}
      <section transition:fold class="shelf">
        <h2 class="label">{title}</h2>
        <div class="track scroll-x" use:sideways>
          {#each of as g (g.id)}
            <div class="cell"><CaseTile covers={g.covers} strip={g.jp} label={g.label} count={g.items.length} onpress={() => open(g.kind, g.id)} /></div>
          {/each}
        </div>
      </section>
    {/if}
  {/each}

  {#if studios.length}
    <section transition:fold class="shelf">
      <h2 class="label">Studios</h2>
      <div class="studios">
        {#each allStudios ? studios : studios.slice(0, app.size === 'compact' ? 6 : 16) as s (s.id)}
          <button transition:fold class="studio" onclick={() => open('studio', s.id)}>
            <span><strong translate="no">{s.label}</strong><span class="dsub">{s.items.length === 1 ? '1 title' : `${s.items.length} titles`}</span></span>
            <span class="fan" aria-hidden="true">{#each s.covers as c (c)}<span><Cover src={c} /></span>{/each}</span>
          </button>
        {/each}
      </div>
      {#if !allStudios && studios.length > (app.size === 'compact' ? 6 : 16)}<button transition:fold class="chip more" onclick={() => (allStudios = true)}>All studios</button>{/if}
    </section>
  {/if}

  <Row title="Collections" items={answer.collections} />
  {#if !answer.database}
    <p transition:fold class="dim foot">{app.isAdmin ? 'Seasons, studios and what airs this week come from the movie database. Connect it in Settings › Server.' : 'Seasons, studios and what airs this week show once the movie database is connected.'}</p>
  {/if}
{/if}

{#if answer && all.length && !pick}<div transition:fold class="foot">{@render left()}</div>{/if}

<Sheet open={sheet} onclose={() => (sheet = false)} title="Sort by">
  <div class="sorts">
    {#each Object.keys(sorts) as s (s)}
      <button class="chip" class:on={sort === s} onclick={() => pickSort(s)}>{sorts[s]}{#if sort === s}<span transition:fold>&nbsp;{desc ? '↓' : '↑'}</span>{/if}</button>
    {/each}
  </div>
</Sheet>

<style>
  .picked { display: flex; align-items: center; gap: 12px; padding: calc(12px + var(--safe-top)) var(--gutter) 18px; }
  .picked h1 { margin: 0; font-size: clamp(24px, 4vw, 34px); font-weight: 800; letter-spacing: -0.02em; line-height: 1.1; }
  .controls { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 22px; padding: 0 var(--gutter) 20px; }
  .seg { display: flex; padding: 3px; border-radius: 12px; background: var(--panel); border: 1px solid var(--line); }
  .seg button { min-height: 40px; padding: 0 16px; border-radius: 9px; font-weight: 600; font-size: 14.5px; color: var(--dim); white-space: nowrap; }
  .seg button.on { background: rgba(var(--accent-rgb), 0.24); color: var(--bright); }
  .opts { display: flex; flex-wrap: wrap; gap: 10px 20px; }
  .opts > div { display: flex; align-items: center; gap: 10px; }
  .lab { font-size: 13px; color: var(--dim); cursor: default; user-select: none; }
  .small button { min-height: 32px; padding: 0 11px; font-size: 13.5px; }
  .shelf { margin: 0 0 28px; }
  .shelf > h2 { margin: 0 0 11px; padding: 0 var(--gutter); font-size: 19px; font-weight: 700; }
  .lead { margin: -6px 0 13px; padding: 0 var(--gutter); font-size: 14px; }
  .n { margin-left: 9px; font-size: 14px; font-weight: 500; color: var(--dim); font-variant-numeric: tabular-nums; }
  .dim { color: var(--dim); }
  .empty { padding: 20px var(--gutter); max-width: 60ch; line-height: 1.5; }
  .foot { margin: 0; padding: 0 var(--gutter) 20px; font-size: 14px; max-width: 70ch; line-height: 1.5; }

  .track { display: flex; gap: 18px; padding: 2px var(--gutter) 6px; }
  .cell { flex: 0 0 142px; width: 142px; }

  .week { display: flex; gap: 12px; padding: 2px var(--gutter) 6px; }
  .day { flex: 0 0 168px; min-width: 0; border-top: 2px solid var(--line); padding-top: 9px; display: flex; flex-direction: column; gap: 6px; }
  .day.now { border-color: var(--accent); }
  .day b { display: flex; justify-content: space-between; gap: 6px; font-size: 13px; font-weight: 600; color: var(--dim); }
  .wd { overflow: hidden; text-overflow: ellipsis; }
  .wd::first-letter { text-transform: uppercase; }
  .day.now b { color: var(--text); }
  .tag { color: var(--accent-text); }
  .day button { display: flex; gap: 10px; align-items: center; min-height: 66px; width: 100%; text-align: left; border-radius: 6px; }
  .day button > span:last-child { min-width: 0; }
  .dposter { flex: none; width: 40px; height: 60px; border-radius: 5px; overflow: hidden; background: var(--tile); }
  .dname { display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; font-size: 13px; font-weight: 600; line-height: 1.25; }
  .dsub { display: block; margin-top: 2px; font-size: 12.5px; color: var(--dim); }

  .studios { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(230px, 100%), 1fr)); gap: 10px; padding: 0 var(--gutter); }
  .studio { display: flex; align-items: center; justify-content: space-between; gap: 12px; min-height: 76px; padding: 10px 12px 10px 16px; border-radius: var(--radius); background: var(--panel); text-align: left; }
  .studio strong { display: block; font-size: 16px; }
  .fan { display: flex; flex: none; padding-left: 14px; }
  .fan > span { width: 36px; height: 54px; overflow: hidden; border-radius: 3px; margin-left: -14px; box-shadow: -2px 0 6px rgba(0, 0, 0, 0.6); }

  .more { margin: 12px var(--gutter) 0; min-height: 44px; }
  .chip.tall { min-height: 44px; }
  .unsaid { margin: 0 0 14px; font-size: 14px; }
  .films { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(330px, 100%), 1fr)); gap: 12px; padding: 0 var(--gutter); }
  .film { display: flex; gap: 16px; align-items: center; min-width: 0; padding: 12px; border-radius: var(--radius); background: var(--panel); text-align: left; }
  .fposter { flex: none; width: 84px; height: 126px; border-radius: 7px; overflow: hidden; background: var(--tile); }
  .ftext { min-width: 0; display: flex; flex-direction: column; gap: 4px; }
  .ftext strong { font-size: 16px; line-height: 1.25; }
  .when { font-size: 14px; line-height: 1.35; }
  .ok { font-size: 13px; font-weight: 600; color: var(--accent-text); }
  .wait { font-size: 13px; color: var(--dim); }
  @media (hover: hover) { .studio:hover, .film:hover { background: var(--panel-hi); } .day button:hover .dname { color: var(--bright); } }

  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(calc(104px * var(--poster, 1)), 1fr)); gap: 18px 12px; padding: 4px var(--gutter) 30px; }
  @media (min-width: 600px) { .grid { grid-template-columns: repeat(auto-fill, minmax(calc(128px * var(--poster, 1)), 1fr)); gap: 22px 16px; } }
  .grid.big { grid-template-columns: repeat(auto-fill, minmax(calc(150px * var(--poster, 1)), 1fr)); }
  .ph { aspect-ratio: 2/3; border-radius: var(--radius); }

  .bar { display: grid; grid-template-columns: 1fr auto; align-items: center; gap: 12px; padding: 2px 0 16px var(--gutter); }
  .bar h2 { margin: 0; font-size: 19px; font-weight: 700; }
  .filters { grid-column: 1 / -1; display: flex; gap: 8px; padding-right: var(--gutter); }
  .chip { flex: none; min-height: 38px; padding: 0 14px; border-radius: 999px; border: 1px solid var(--line); background: var(--panel); font-size: 14px; font-weight: 600; }
  .chip.on { background: var(--text); color: var(--bg); }
  .sort { grid-area: 1 / 2; display: inline-flex; align-items: center; gap: 7px; margin-right: var(--gutter); }
  .sorts { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 8px; }
  .sorts .chip { min-height: 44px; }

  @media (max-width: 599px) { .day.none { display: none; } .seg { width: 100%; } .seg button { flex: 1; min-height: 44px; } .opts, .opts > div { width: 100%; } .lab { flex: none; width: 42px; } .small button { min-height: 40px; padding: 0 6px; } }
  @media (min-width: 900px) {
    .opts { margin-left: auto; }
    .cell { flex-basis: 190px; width: 190px; }
    .week { display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); }
    .bar { grid-template-columns: auto 1fr auto; gap: 20px; padding-bottom: 20px; }
    .filters { grid-column: 2; padding: 0; }
    .sort { grid-column: 3; }
  }
</style>
