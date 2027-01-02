<script lang="ts">
  // The Scrapbook (called Memories before, as its API still is): every movie you've watched. One film
  // from the past in the lamplight, the ones you loved, then an album page for each month with its
  // tickets taped in, and the numbers.
  import { wholeOf } from '../lib/stars';
  import { sideways } from '../lib/sideways';
  import { appear, flow, fold } from '../lib/motion';
  import { locale } from '../lib/i18n.svelte';
  import { type Item, type Memories, type Ticket } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { fresh, paths, peek } from '../lib/cache';
  import Icon from '../components/Icon.svelte';
  import { awardOf, gotPath, type Got } from '../lib/awards.svelte';
  import ScrapAwards from '../components/ScrapAwards.svelte';
  import Sticker from '../components/Sticker.svelte';
  import MemorySheet from '../components/MemorySheet.svelte';
  import PageHeader from '../components/PageHeader.svelte';
  import ScrapTicket from '../components/ScrapTicket.svelte';
  import TicketStub from '../components/TicketStub.svelte';

  let data = $state.raw<Memories | null>(peek<Memories>(paths.memories) ?? null);
  let given = $state.raw<Got[]>(peek<Got[]>(gotPath) ?? []);
  let error = $state('');
  let year = $state<number | null>(null);
  let openKey = $state<string | null>(null);
  let turn = $state(0);
  let months = $state(6);
  let undated = $state(24);

  $effect(() => {
    void app.dirty;
    load();
    fresh<Got[]>(gotPath).then((r) => { if (r) given = r.data; }).catch(() => {});
  });
  async function load() {
    try {
      const r = await fresh<Memories>(paths.memories);
      if (r) data = r.data;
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
  const loved = $derived(shown.filter((t) => t.points >= 9));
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
    const warm = rest.filter((t) => t.points >= 8 || t.note);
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

  const awarded = $derived(year === null ? given : given.filter((g) => new Date(g.at).getFullYear() === year));
  /** Every award is one sticker: on the page of the month it came in, and when that is full, not there or has one like it, on another with room. */
  const stuck = $derived.by(() => {
    const on = new Map<string, Got[]>(diary.map((g) => [g.id, []]));
    const most = app.size === 'compact' ? 2 : 3, over: Got[] = [];
    for (const g of awarded) {
      if (!awardOf(g.kind)) continue;
      const d = new Date(g.at), page = on.get(`${d.getFullYear()}-${d.getMonth()}`);
      if (page && page.length < most && !page.some((x) => x.kind === g.kind)) page.push(g);
      else over.push(g);
    }
    // One on each first, so a few go a long way.
    for (let n = 1; n <= most; n++) for (const page of on.values()) {
      if (page.length >= n || !over.length) continue;
      const other = over.findIndex((g) => !page.some((x) => x.kind === g.kind));
      page.push(...over.splice(Math.max(0, other), 1));
    }
    return on;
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

  /** Words pencilled on a few tickets: seen before, five stars, or the first film of its year. */
  const scribbles = $derived.by(() => {
    const said = new Map<string, string>();
    const seen = new Set<string>();
    let y = 0;
    for (const t of [...tickets].reverse()) {
      const film = `${t.title}|${t.year}`;
      const first = at(t).getFullYear() !== y;
      y = at(t).getFullYear();
      if (seen.has(film)) said.set(key(t), 'again!');
      else if (t.points >= 9) said.set(key(t), 'loved it');
      else if (first && years.length > 1 && y !== years.at(-1)) said.set(key(t), `first of ${y}`);
      seen.add(film);
    }
    return said;
  });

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
  const rated = $derived(shown.filter((t) => t.points > 0));
  const facts = $derived.by(() => {
    const f: [string, string][] = [];
    if (rated.length) f.push([`${(rated.reduce((s, t) => s + t.points, 0) / rated.length / 2).toFixed(1)} stars`, 'your average rating']);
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
  /** A ticket for a film nobody knows the date of. */
  const blank = (i: Item): Ticket => ({ itemId: i.id, title: i.title, year: i.year, poster: i.poster, when: '', runtime: i.duration, seat: '', number: 0, points: 0, inLibrary: true });

  // Tickets share the page's width in one to four columns, so months line up with each other.
  let room = $state(0);
  const GAP = 26;
  const across = $derived(room < 780 ? 1 : room < 1400 ? 2 : room < 1900 ? 3 : 4);
  // A page's own margins, holes included. Pages side by side each need theirs.
  const EDGE = $derived(app.size === 'compact' ? 28 : 70);
  const cell = $derived(room ? Math.min(460, Math.floor((room - GAP * (across - 1) - EDGE * across) / across)) : 300);

  function look(t: Ticket) {
    openKey = key(t);
  }
  function saved(t: Ticket) {
    if (data) data = { ...data, tickets: data.tickets.map((x) => (key(x) === key(t) ? t : x)) };
  }
  function pickYear(y: number | null) {
    year = y;
    months = 6;
  }
</script>

{#snippet awards()}
  {#if awarded.length}<section transition:fold class="page alone full"><ScrapAwards got={awarded} /></section>{/if}
{/snippet}

<PageHeader title="Scrapbook" />
{#if error && !data}
  <p in:appear class="lead dim">{error}</p>
{:else if !data}
  <div class="skeleton wait chamfer"></div>
{:else if !tickets.length && !data.undated.length}
  <div in:appear class="empty panel">
    <h2 class="label">Your scrapbook starts with one movie</h2>
    <p class="dim">Watch a movie, or mark one you’ve already seen, and it’s kept here with its ticket, your stars and a note if you like.</p>
    <button class="btn primary" onclick={() => app.navigate('/movies')}>Browse movies</button>
    <button class="btn" onclick={() => app.navigate('/search')}>Add a movie you’ve seen</button>
  </div>
  {@render awards()}
{:else}
  {#if memory}
    <section transition:fold class="lamp panel" aria-label="Look back">
      {#if memory.t.poster}<img transition:fold class="wash" src={memory.t.poster} alt="" aria-hidden="true" />{/if}
      {#key key(memory.t)}
        <button in:appear class="stubwrap" onclick={() => look(memory.t)} aria-label="Open {memory.t.title}"><TicketStub ticket={memory.t} small brief={app.size === 'compact'} /></button>
        <div in:appear class="words">
          <p class="eyebrow hand">{eyebrow}</p>
          <h2 class="label" translate="no">{memory.t.title}</h2>
          {#if memory.t.note}
            <p in:appear class="said hand" translate="no">{memory.t.note}</p>
          {:else}
            <p in:appear class="dim">{lines[wholeOf(memory.t.points)] || 'You haven’t rated this one yet. How was it?'}</p>
          {/if}
          <div class="actions">
            <button class="btn" onclick={() => look(memory.t)}>{memory.t.note ? 'Open' : 'Add a note'}</button>
            {#if lookBack.length > 1}
              <button transition:fold class="btn ghost" onclick={() => { turn++; }}><Icon name="shuffle" size={18} />Another one</button>
            {/if}
          </div>
        </div>
      {/key}
    </section>
  {/if}

  {#if years.length > 1}
    <div transition:fold class="years scroll-x" use:sideways role="group" aria-label="Year">
      <button class="chip" class:on={year === null} aria-pressed={year === null} onclick={() => pickYear(null)}>All years</button>
      {#each years as y (y)}<button class="chip" class:on={year === y} aria-pressed={year === y} onclick={() => pickYear(y)}>{y}</button>{/each}
    </div>
  {/if}
  {#if shown.length}
    <div transition:fold class="line">
    <p class="lead">
      {`${shown.length} ${shown.length === 1 ? 'movie' : 'movies'}${hours >= 1 ? `, ${Math.round(hours)} ${Math.round(hours) === 1 ? 'hour' : 'hours'} in the dark` : ''}.`}
    </p>
    <button class="btn ghost" onclick={() => app.navigate('/search')}><Icon name="plus" size={18} />Add a movie you’ve seen</button>
    </div>
  {/if}

  <div in:appear class="ruler" bind:clientWidth={room}></div>
  {#if loved.length && shown.length > loved.length}
    <section transition:fold>
      <h2 class="head hand">The ones you loved</h2>
      <div class="shelf scroll-x" use:sideways style="--w: {Math.min(380, Math.floor(cell * 0.94))}px">{#each loved.slice(0, 20) as t (key(t))}<div class="cell"><ScrapTicket ticket={t} note={false} loose={0.7} onclick={() => look(t)} /></div>{/each}</div>
    </section>
  {/if}

  {@render awards()}

  <div in:appear class="diary" use:flow class:zigzag={across === 1 && app.size !== 'compact'} style="--w: {cell}px">
    {#each diary.slice(0, months) as g (g.id)}
      <section class="page">
        <div class="top">
          <h2 class="hand">{g.title}</h2>
          {#if stuck.get(g.id)?.length}<span in:appear class="stickers">{#each stuck.get(g.id)! as a (a.id)}<span role="img" aria-label={awardOf(a.kind)?.name} title={awardOf(a.kind)?.name}><Sticker kind={a.kind} seed={a.id} size={app.size === 'compact' ? 54 : 64} /></span>{/each}</span>{/if}
        </div>
        <div class="films">{#each g.films as t (key(t))}<div class="cell"><ScrapTicket ticket={t} scribble={scribbles.get(key(t))} onclick={() => look(t)} /></div>{/each}</div>
      </section>
    {/each}
  </div>
  {#if diary.length > months}
    <div transition:fold class="older"><button class="btn" onclick={() => (months += 12)}>Further back</button></div>
  {/if}
  {#if year === null && data.undated.length}
    <section transition:fold class="page alone">
      <h2 class="hand">Some other time</h2>
      <div class="films" style="--w: {cell}px">
        {#each data.undated.slice(0, undated) as i (i.id)}<div class="cell"><ScrapTicket ticket={blank(i)} onclick={() => { app.navigate(itemPath(i.id)); }} /></div>{/each}
      </div>
      {#if data.undated.length > undated}<div transition:fold class="older more"><button class="btn" onclick={() => (undated += 48)}>Show more</button></div>{/if}
    </section>
  {/if}

  {#if tickets.length}
    <section transition:fold class="numbers">
      <h2 class="head hand">{year === null ? 'Looking back' : `Your ${year}`}</h2>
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
          <div transition:fold class="panel block">
            {#if genres.length}
              <h3 transition:fold>What you reach for</h3>
              <ul transition:fold>{#each genres as [name, n] (name)}<li><span>{name}</span><span class="dim">{n}</span></li>{/each}</ul>
            {/if}
            {#if directors.length}
              <h3 transition:fold>Directors you came back to</h3>
              <ul transition:fold translate="no">{#each directors as [name, n] (name)}<li><span>{name}</span><span class="dim">{n}</span></li>{/each}</ul>
            {/if}
          </div>
        {/if}
        {#if year === null && data.shows.top.length}
          <div transition:fold class="panel block">
            <h3>Shows you spent time with</h3>
            <ul>
              {#each data.shows.top as s (s.itemId ?? s.title)}
                <li><button class="show" translate="no" disabled={!s.itemId} onclick={() => app.navigate(itemPath(s.itemId!))}>{s.title}</button><span class="dim">{s.count} ep</span></li>
              {/each}
            </ul>
          </div>
        {/if}
        {#if facts.length}
          <dl transition:fold class="panel block">
            {#each facts as [big, small] (small)}<div><dt>{big}</dt><dd class="dim">{small}</dd></div>{/each}
          </dl>
        {/if}
      </div>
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
  .empty .btn { margin: 4px; }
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
  .words .eyebrow { color: var(--accent-text); font-weight: 600; font-size: 23px; line-height: 1.1; }
  .words .said { line-height: 1.15; }
  .said { font-size: 25px; display: -webkit-box; -webkit-line-clamp: 4; line-clamp: 4; -webkit-box-orient: vertical; overflow: hidden; }
  .actions { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 16px; }

  .years { display: flex; gap: 8px; padding: 0 var(--gutter); }
  .chip { flex: none; min-height: 44px; padding: 0 16px; border-radius: 999px; background: var(--panel); color: var(--dim); font-weight: 600; font-size: 14px; border: 1px solid var(--line); transition: background-color 0.2s, color 0.2s; }
  .chip.on { background: var(--panel-hi); color: var(--text); border-color: var(--accent); }
  .lead { margin: 0 var(--gutter) 24px; padding-top: 14px; font-size: 18px; }
  .line { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 0 16px; margin: 0 var(--gutter) 20px; padding-top: 10px; }
  .line .lead { margin: 0; padding: 4px 0; }
  .line .btn { margin-inline: -14px; }

  .head { margin: 0 var(--gutter) 6px; font-size: 32px; font-weight: 600; line-height: 1.1; }
  .ruler { height: 0; margin: 0 var(--gutter); }

  /* The album: a black-paper page for each month, punched on the left, pages side by side while they fit. */
  .diary { display: flex; flex-wrap: wrap; align-items: stretch; gap: 26px; padding: 0 var(--gutter); margin-bottom: 30px; }
  .page {
    position: relative;
    min-width: 0;
    margin: 0;
    padding: 18px 22px 34px 48px;
    border-radius: 3px 10px 10px 3px;
    background:
      radial-gradient(circle at 20px calc(50% - 74px), var(--bg) 6px, rgba(var(--dim-rgb), 0.35) 6.5px, transparent 7.5px),
      radial-gradient(circle at 20px calc(50% + 74px), var(--bg) 6px, rgba(var(--dim-rgb), 0.35) 6.5px, transparent 7.5px),
      linear-gradient(90deg, rgba(0, 0, 0, 0.28), transparent 38px),
      repeating-linear-gradient(94deg, rgba(var(--dim-rgb), 0.025) 0 1px, transparent 1px 5px),
      repeating-linear-gradient(3deg, rgba(var(--dim-rgb), 0.02) 0 1px, transparent 1px 7px),
      var(--panel);
    box-shadow: 0 14px 30px -16px rgba(0, 0, 0, 0.8), 3px 3px 0 -1px var(--panel-hi), 5px 6px 0 -2px var(--panel);
  }
  .page.alone { margin: 0 var(--gutter) 30px; width: fit-content; }
  .page h2 { margin: 0 0 18px; font-size: 34px; font-weight: 600; line-height: 1; rotate: -1.2deg; transform-origin: 0 100%; }
  .page.full { width: auto; }
  /* Awards are stuck beside the month's name, a little over the edge of the page, clear of the tickets. */
  .top { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; }
  .stickers { flex: none; display: flex; margin: -30px 2px 6px 0; }
  .stickers > span + span { margin-left: -5px; }
  .page h2::first-letter { text-transform: uppercase; }
  .films { display: flex; flex-wrap: wrap; gap: 26px; }
  /* Room above and below for the tilt and the tape: a sideways scroller cuts off what sticks out. */
  .shelf { display: flex; gap: 22px; padding: 22px var(--gutter) 34px; margin-bottom: -14px; }
  :global(html.pad-on) .shelf { padding-block: 22px 34px; margin-block: 0 -14px; }
  .cell { flex: none; width: var(--w); }
  .page .cell { margin-bottom: 14px; }
  .page { flex: 1 1 auto; }
  .diary .films { justify-content: space-around; }
  .diary .films .cell:last-child:nth-child(odd):not(:first-child) { margin-right: auto; }
  .zigzag .page { width: 100%; }
  .zigzag .films .cell { margin-right: auto; }
  .zigzag .films .cell:nth-child(even) { margin: 0 0 14px auto; }
  @media (max-width: 599px) {
    .page { width: 100%; padding: 16px 10px 26px 18px; background: linear-gradient(90deg, rgba(0, 0, 0, 0.28), transparent 22px), repeating-linear-gradient(94deg, rgba(var(--dim-rgb), 0.025) 0 1px, transparent 1px 5px), var(--panel); }
    .page.alone { width: auto; }
    .films { gap: 18px; }
  }
  .older { display: grid; place-items: center; margin: 0 var(--gutter) 30px; }

  .more { margin: 22px 0 0; }

  .cols { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(290px, 100%), 1fr)); gap: 14px; padding: 0 var(--gutter); align-items: start; }
  .block { margin: 0; padding: 18px; }
  figcaption, h3 { margin: 0 0 12px; font-size: 14px; font-weight: 600; }
  ul + h3 { margin-top: 20px; }
  .bars { display: flex; align-items: flex-end; gap: 2px; }
  .col { flex: 1; display: flex; flex-direction: column; align-items: center; min-width: 0; }
  .n { height: 18px; font-size: 12px; font-variant-numeric: tabular-nums; }
  .bar { transition: height 0.4s var(--ease); width: min(18px, 70%); border-radius: min(4px, var(--radius)) min(4px, var(--radius)) 0 0; background: var(--accent); }
  .m { width: 100%; margin-top: 0; padding-top: 6px; border-top: 1px solid var(--line); text-align: center; font-size: 12px; }
  ul { list-style: none; margin: 0; padding: 0; }
  li { display: flex; justify-content: space-between; align-items: center; gap: 12px; min-height: 32px; font-variant-numeric: tabular-nums; }
  li > :first-child { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; text-align: left; }
  .show { min-height: 32px; }
  dl > div + div { margin-top: 14px; }
  dt { font-family: var(--hand); font-size: 25px; font-weight: 600; line-height: 1.1; }
  dd { margin: 2px 0 0; font-size: 14px; }

  @media (max-width: 760px) {
    .lamp { grid-template-columns: minmax(0, 1fr); }
  }
</style>
