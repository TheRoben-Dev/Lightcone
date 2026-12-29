<script lang="ts">
  // Memories: a quiet place to look back at every movie you've watched. One film from the past in
  // the lamplight, the ones you loved, a diary by month, and the numbers at the end.
  import { locale } from '../lib/i18n.svelte';
  import { api, type Memories, type Ticket } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import { tileColor } from '../lib/themes';
  import Icon from '../components/Icon.svelte';
  import MemorySheet from '../components/MemorySheet.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import Row from '../components/Row.svelte';
  import Stars from '../components/Stars.svelte';
  import TicketStub from '../components/TicketStub.svelte';

  let data = $state<Memories | null>(null);
  let error = $state('');
  let year = $state<number | null>(null);
  let openKey = $state<string | null>(null);
  let turn = $state(0);
  let months = $state(6);

  $effect(() => {
    void app.dirty;
    load();
  });
  async function load() {
    try {
      data = await api.memories();
      error = '';
    } catch (e) {
      error = (e as Error).message;
    }
  }

  const key = (t: Ticket) => `${t.itemId}#${t.number}`;
  const at = (t: Ticket) => new Date(t.when);
  const DAY = 86_400_000;
  const tickets = $derived([...(data?.tickets ?? [])].sort((a, b) => +at(b) - +at(a)));
  const open = $derived(tickets.find((t) => key(t) === openKey) ?? null);
  const years = $derived([...new Set(tickets.map((t) => at(t).getFullYear()))]);
  const shown = $derived(year === null ? tickets : tickets.filter((t) => at(t).getFullYear() === year));
  const loved = $derived(shown.filter((t) => t.stars === 5));
  const hours = $derived(shown.reduce((s, t) => s + (t.runtime ?? 0), 0) / 3600);

  /** What to look back at: this week in earlier years, then loved or noted films, then the rest. */
  const lookBack = $derived.by(() => {
    const now = new Date();
    const anniversary = (t: Ticket) => {
      const y = now.getFullYear() - at(t).getFullYear();
      if (y < 1) return 0;
      const then = new Date(at(t));
      then.setFullYear(now.getFullYear());
      return Math.abs(+then - +now) < 4 * DAY ? y : 0;
    };
    const special = tickets.filter(anniversary);
    // The same order all day, another one tomorrow.
    const seed = Math.floor(+now / DAY);
    const mix = (t: Ticket) => ((t.number * 2654435761 + seed * 40503) >>> 0) % 1000;
    const rest = tickets.filter((t) => !anniversary(t)).sort((a, b) => mix(a) - mix(b));
    const warm = rest.filter((t) => t.stars >= 4 || t.note);
    const list = [...special, ...warm, ...rest.filter((t) => !warm.includes(t))];
    return list.map((t) => ({ t, years: anniversary(t) }));
  });
  const memory = $derived(lookBack.length ? lookBack[turn % lookBack.length] : null);
  const eyebrow = $derived.by(() => {
    if (!memory) return '';
    if (memory.years) return memory.years === 1 ? 'A year ago this week' : `${memory.years} years ago this week`;
    const days = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(memory.t.when).setHours(0, 0, 0, 0)) / DAY);
    if (days <= 0) return 'Today';
    if (days === 1) return 'Last night';
    if (days < 7) return 'This past week';
    return at(memory.t).toLocaleDateString(locale(), { month: 'long', year: 'numeric' });
  });
  const lines = ['', 'Not one for you, but you saw it through.', 'It was OK.', 'A good one.', 'You really liked this one.', 'You loved this one.'];

  const diary = $derived.by(() => {
    const groups: { id: string; title: string; films: Ticket[] }[] = [];
    for (const t of shown) {
      const d = at(t);
      const id = `${d.getFullYear()}-${d.getMonth()}`;
      if (groups.at(-1)?.id !== id) groups.push({ id, title: d.toLocaleDateString(locale(), { month: 'long', year: 'numeric' }), films: [] });
      groups.at(-1)!.films.push(t);
    }
    return groups;
  });

  /** Films in each month of the picked year, or of the last twelve months. */
  const bars = $derived.by(() => {
    const now = new Date();
    const first = year === null ? new Date(now.getFullYear(), now.getMonth() - 11, 1) : new Date(year, 0, 1);
    return Array.from({ length: 12 }, (_, i) => {
      const m = new Date(first.getFullYear(), first.getMonth() + i, 1);
      const n = tickets.filter((t) => at(t).getFullYear() === m.getFullYear() && at(t).getMonth() === m.getMonth()).length;
      return { n, letter: m.toLocaleDateString(locale(), { month: 'narrow' }), name: m.toLocaleDateString(locale(), { month: 'long', year: 'numeric' }) };
    });
  });
  const peak = $derived(Math.max(1, ...bars.map((b) => b.n)));

  function top(pick: (t: Ticket) => string | null | undefined, min = 1) {
    const n = new Map<string, number>();
    for (const t of shown) {
      const k = pick(t);
      if (k) n.set(k, (n.get(k) ?? 0) + 1);
    }
    return [...n].filter(([, c]) => c >= min).sort((a, b) => b[1] - a[1]).slice(0, 4);
  }
  const genres = $derived(top((t) => t.genre));
  const directors = $derived(top((t) => t.director, 2));
  const rated = $derived(shown.filter((t) => t.stars > 0));
  const facts = $derived.by(() => {
    const f: [string, string][] = [];
    if (rated.length) f.push([`${(rated.reduce((s, t) => s + t.stars, 0) / rated.length).toFixed(1)} stars`, 'your average rating']);
    const long = shown.filter((t) => t.runtime).sort((a, b) => b.runtime! - a.runtime!)[0];
    if (long && shown.length > 1) f.push([long.title, `the longest sitting, ${length(long.runtime!)}`]);
    const days = new Map<number, number>();
    for (const t of shown) days.set(at(t).getDay(), (days.get(at(t).getDay()) ?? 0) + 1);
    const [d, n] = [...days].sort((a, b) => b[1] - a[1])[0] ?? [0, 0];
    if (n > 1) f.push([new Date(2024, 0, 7 + d).toLocaleDateString(locale(), { weekday: 'long' }), 'your usual movie night']);
    if (year === null && data) {
      if (data.week.longestStreak > 1) f.push([`${data.week.longestStreak} days`, 'your longest streak of watching something']);
      if (data.week.hours >= 1) f.push([`${Math.round(data.week.hours)} hours`, 'watched this week, shows included']);
      if (data.shows.episodes) f.push([`${data.shows.episodes} episodes`, data.shows.finished ? `of shows, ${data.shows.finished} finished` : 'of shows alongside the films']);
    }
    return f;
  });

  function length(s: number) {
    const m = Math.round(s / 60);
    return m >= 60 ? `${Math.floor(m / 60)} h ${m % 60} min` : `${m} min`;
  }
  function look(t: Ticket) {
    sound.play('confirm');
    openKey = key(t);
  }
  function saved(t: Ticket) {
    if (data) data.tickets = data.tickets.map((x) => (key(x) === key(t) ? t : x));
  }
  function pickYear(y: number | null) {
    sound.play('toggle');
    year = y;
    months = 6;
  }
</script>

{#snippet film(t: Ticket, dated = false)}
  <button class="film" onclick={() => look(t)} aria-label="{t.title}, {at(t).toLocaleDateString(locale())}">
    <span class="art chamfer" style="--tile: {tileColor(t.title, app.theme)}">
      <span class="gen label" translate="no">{t.title}</span>
      {#if t.poster}<img src={t.poster} alt="" loading="lazy" decoding="async" onerror={(e) => (e.currentTarget as HTMLImageElement).remove()} />{/if}
    </span>
    <span class="cap label" translate="no">{t.title}</span>
    <span class="sub dim">{at(t).toLocaleDateString(locale(), dated ? { day: 'numeric', month: 'short', year: 'numeric' } : { weekday: 'short', day: 'numeric', month: 'short' })}</span>
    {#if t.stars}<Stars value={t.stars} size={12} />{/if}
    {#if t.note}<span class="quote dim">“{t.note}”</span>{/if}
  </button>
{/snippet}

<PageHeader title="Memories" />
{#if error}
  <p class="lead dim">{error}</p>
{:else if !data}
  <div class="skeleton wait chamfer"></div>
{:else if !tickets.length && !data.undated.length}
  <div class="empty panel">
    <h2 class="label">Your first memory is one movie away</h2>
    <p class="dim">Watch a movie, or mark one you’ve already seen, and it’s kept here with its ticket, your stars and a note if you like.</p>
    <button class="btn primary" onclick={() => app.navigate('/movies')}>Browse movies</button>
  </div>
{:else}
  {#if memory}
    <section class="lamp panel" aria-label="Look back">
      {#if memory.t.poster}<img class="wash" src={memory.t.poster} alt="" aria-hidden="true" />{/if}
      {#key key(memory.t)}
        <button class="stubwrap" onclick={() => look(memory.t)} aria-label="Open {memory.t.title}"><TicketStub ticket={memory.t} small /></button>
        <div class="words">
          <p class="eyebrow">{eyebrow}</p>
          <h2 class="label" translate="no">{memory.t.title}</h2>
          {#if memory.t.note}
            <p class="said">“{memory.t.note}”</p>
          {:else}
            <p class="dim">{lines[memory.t.stars] || 'You haven’t rated this one yet. How was it?'}</p>
          {/if}
          <div class="actions">
            <button class="btn" onclick={() => look(memory.t)}>{memory.t.note ? 'Open' : 'Add a note'}</button>
            {#if lookBack.length > 1}
              <button class="btn ghost" onclick={() => { sound.play('move'); turn++; }}><Icon name="shuffle" size={18} />Another one</button>
            {/if}
          </div>
        </div>
      {/key}
    </section>
  {/if}

  {#if years.length > 1}
    <div class="years scroll-x" role="group" aria-label="Year">
      <button class="chip" class:on={year === null} aria-pressed={year === null} onclick={() => pickYear(null)}>All years</button>
      {#each years as y (y)}<button class="chip" class:on={year === y} aria-pressed={year === y} onclick={() => pickYear(y)}>{y}</button>{/each}
    </div>
  {/if}
  {#if shown.length}
    <p class="lead">
      {shown.length} {shown.length === 1 ? 'movie' : 'movies'}{#if hours >= 1}, {Math.round(hours)} {Math.round(hours) === 1 ? 'hour' : 'hours'} in the dark{/if}.
    </p>
  {/if}

  {#if loved.length && shown.length > loved.length}
    <section>
      <h2 class="head label">The ones you loved</h2>
      <div class="shelf scroll-x">{#each loved.slice(0, 20) as t (key(t))}<div class="cell">{@render film(t, true)}</div>{/each}</div>
    </section>
  {/if}

  <div class="diary">
    {#each diary.slice(0, months) as g (g.id)}
      <section>
        <h2 class="label">{g.title}</h2>
        <div class="films">{#each g.films as t (key(t))}<div class="cell">{@render film(t)}</div>{/each}</div>
      </section>
    {/each}
  </div>
  {#if diary.length > months}
    <div class="older"><button class="btn" onclick={() => (months += 12)}>Further back</button></div>
  {/if}
  {#if year === null && data.undated.length}
    <Row title="Watched some other time" items={data.undated} />
  {/if}

  {#if tickets.length}
    <section class="numbers">
      <h2 class="head label">{year === null ? 'Looking back' : `Your ${year}`}</h2>
      <div class="cols">
        <figure class="panel block">
          <figcaption>{year === null ? 'Movies a month, last 12 months' : 'Movies a month'}</figcaption>
          <div class="bars" role="img" aria-label={bars.map((b) => `${b.name}: ${b.n}`).join(', ')}>
            {#each bars as b}
              <div class="col" title="{b.name}: {b.n} {b.n === 1 ? 'movie' : 'movies'}">
                <span class="n dim">{b.n || ''}</span>
                <span class="bar" style="height: {(b.n / peak) * 96}px"></span>
                <span class="m dim">{b.letter}</span>
              </div>
            {/each}
          </div>
        </figure>
        {#if genres.length || directors.length}
          <div class="panel block">
            {#if genres.length}
              <h3>What you reach for</h3>
              <ul>{#each genres as [name, n] (name)}<li><span>{name}</span><span class="dim">{n}</span></li>{/each}</ul>
            {/if}
            {#if directors.length}
              <h3>Directors you came back to</h3>
              <ul translate="no">{#each directors as [name, n] (name)}<li><span>{name}</span><span class="dim">{n}</span></li>{/each}</ul>
            {/if}
          </div>
        {/if}
        {#if year === null && data.shows.top.length}
          <div class="panel block">
            <h3>Shows you spent time with</h3>
            <ul>
              {#each data.shows.top as s (s.itemId ?? s.title)}
                <li><button class="show" translate="no" disabled={!s.itemId} onclick={() => app.navigate(itemPath(s.itemId!))}>{s.title}</button><span class="dim">{s.count} ep</span></li>
              {/each}
            </ul>
          </div>
        {/if}
        {#if facts.length}
          <dl class="panel block">
            {#each facts as [big, small] (small)}<div><dt class="label">{big}</dt><dd class="dim">{small}</dd></div>{/each}
          </dl>
        {/if}
      </div>
      <button class="btn ghost box" onclick={() => app.navigate('/tickets')}><Icon name="ticket" size={18} />Flip through the Ticket box</button>
    </section>
  {/if}
{/if}

{#if open}
  {#key openKey}<MemorySheet ticket={open} onclose={() => (openKey = null)} onsaved={saved} />{/key}
{/if}

<style>
  section { margin-bottom: 30px; }
  .wait { height: 260px; margin: 0 var(--gutter); border-radius: var(--radius-lg); }
  .empty { margin: 10px var(--gutter); padding: 34px 26px; text-align: center; }
  .empty h2 { margin: 0 0 8px; }
  .empty p { max-width: 46ch; margin: 0 auto 18px; line-height: 1.5; }

  /* The lamp: one film from the past in a warm pool of light. */
  .lamp {
    position: relative;
    isolation: isolate;
    overflow: hidden;
    margin: 4px var(--gutter) 26px;
    padding: clamp(18px, 3vw, 34px);
    border-radius: var(--radius-lg);
    display: grid;
    grid-template-columns: minmax(0, 1.15fr) minmax(0, 1fr);
    align-items: center;
    gap: clamp(18px, 3vw, 40px);
  }
  .lamp::after {
    content: '';
    position: absolute;
    inset: 0;
    z-index: -1;
    background: radial-gradient(80% 130% at 22% 0%, rgba(255, 196, 120, 0.2), rgba(255, 170, 90, 0.06) 45%, transparent 75%);
  }
  .wash {
    position: absolute;
    inset: -20%;
    width: 140%;
    height: 140%;
    z-index: -2;
    object-fit: cover;
    filter: blur(50px) saturate(1.1);
    opacity: 0.22;
  }
  .stubwrap { text-align: left; display: grid; place-items: center; rotate: -1.5deg; animation: fade 0.5s var(--ease); transition: rotate 0.4s var(--ease); min-width: 0; }
  .stubwrap:hover { rotate: 0deg; }
  .words { min-width: 0; animation: fade 0.5s var(--ease); }
  .words p { margin: 0; line-height: 1.5; }
  .words h2 { margin: 4px 0 8px; font-size: clamp(22px, 2.6vw, 32px); line-height: 1.12; }
  .words .eyebrow { color: var(--accent-text); font-weight: 600; font-size: 14px; }
  .said { font-size: 17px; display: -webkit-box; -webkit-line-clamp: 4; line-clamp: 4; -webkit-box-orient: vertical; overflow: hidden; }
  .actions { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 16px; }

  .years { display: flex; gap: 8px; padding: 0 var(--gutter); }
  .chip { flex: none; min-height: 44px; padding: 0 16px; border-radius: 999px; background: var(--panel); color: var(--dim); font-weight: 600; font-size: 14px; border: 1px solid var(--line); transition: background-color 0.2s, color 0.2s; }
  .chip.on { background: var(--panel-hi); color: var(--text); border-color: var(--accent); }
  .lead { margin: 0 var(--gutter) 24px; padding-top: 14px; font-size: 18px; }

  .head { margin: 0 var(--gutter) 12px; font-size: 19px; font-weight: 700; }
  /* Months sit side by side while they fit, so a quiet month doesn't leave a hole. */
  .diary { display: flex; flex-wrap: wrap; gap: 28px 34px; padding: 0 var(--gutter); margin-bottom: 30px; }
  .diary section { margin: 0; min-width: 0; }
  .diary h2 { margin: 0 0 12px; font-size: 19px; font-weight: 700; }
  .films { display: flex; flex-wrap: wrap; gap: 20px 14px; }
  .shelf { display: flex; gap: 12px; padding: 2px var(--gutter) 6px; }
  .cell { flex: none; width: 146px; }
  @media (max-width: 599px) {
    .shelf .cell { width: 118px; }
    .diary section { width: 100%; }
    .films { gap: 18px 12px; }
    .films .cell { width: calc((100% - 24px) / 3); }
  }
  .film { display: flex; flex-direction: column; align-items: flex-start; gap: 3px; width: 100%; text-align: left; transition: transform 0.25s var(--ease); }
  .film:active { transform: scale(0.97); }
  .art { position: relative; width: 100%; aspect-ratio: 2 / 3; margin-bottom: 5px; border-radius: var(--radius); overflow: hidden; background: linear-gradient(160deg, color-mix(in srgb, var(--tile) 75%, white), var(--tile) 60%); border: var(--hairline) solid var(--line); }
  .art img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; }
  .gen { position: absolute; inset: auto 10px 10px; color: #fff; font-weight: 700; font-size: 14px; line-height: 1.15; }
  .cap { max-width: 100%; font-size: 14px; font-weight: 600; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sub { font-size: 12.5px; }
  .quote { font-size: 12.5px; line-height: 1.35; display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; overflow-wrap: anywhere; }
  .older { display: grid; place-items: center; margin: 0 var(--gutter) 30px; }

  .cols { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(290px, 100%), 1fr)); gap: 14px; padding: 0 var(--gutter); align-items: start; }
  .block { margin: 0; padding: 18px; }
  figcaption, h3 { margin: 0 0 12px; font-size: 14px; font-weight: 600; }
  ul + h3 { margin-top: 20px; }
  .bars { display: flex; align-items: flex-end; gap: 2px; }
  .col { flex: 1; display: flex; flex-direction: column; align-items: center; min-width: 0; }
  .n { height: 18px; font-size: 12px; font-variant-numeric: tabular-nums; }
  .bar { width: min(18px, 70%); border-radius: min(4px, var(--radius)) min(4px, var(--radius)) 0 0; background: var(--accent); }
  .m { width: 100%; margin-top: 0; padding-top: 6px; border-top: 1px solid var(--line); text-align: center; font-size: 12px; }
  ul { list-style: none; margin: 0; padding: 0; }
  li { display: flex; justify-content: space-between; align-items: center; gap: 12px; min-height: 32px; font-variant-numeric: tabular-nums; }
  li > :first-child { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; text-align: left; }
  .show { min-height: 32px; }
  dl > div + div { margin-top: 14px; }
  dt { font-size: 18px; font-weight: 700; }
  dd { margin: 2px 0 0; font-size: 14px; }
  .box { margin: 14px calc(var(--gutter) - 8px) 0; }

  @media (max-width: 760px) {
    .lamp { grid-template-columns: minmax(0, 1fr); }
  }
</style>
