<script lang="ts">
  // Your stats (desktop StatsPage): what you've watched, from Lightcone and your servers' history.
  import { get, type Item } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';

  type Line = { title: string; hours: number; count: number; itemId?: string | null };
  type Stats = {
    empty: boolean; moviesWatched: number; episodesWatched: number; showsFinished: number; showsStarted: number;
    hoursWatched: number; hoursThisWeek: number; hoursThisMonth: number; hoursInLightcone: number;
    streak: number; longestStreak: number; busiestDay: number | null;
    lastTwoWeeks: { day: string; minutes: number }[]; topShows: Line[]; topGenres: Line[]; recent: { item: Item; at: string }[];
  };

  let st = $state<Stats | null>(null);
  let failed = $state('');
  $effect(() => {
    get<Stats>('/api/stats').then((s) => (st = s)).catch((e) => (failed = e.message));
  });

  const hours = (h: number) => (h < 1 ? `${Math.round(h * 60)} min` : h < 10 ? `${h.toFixed(1)} h` : `${Math.round(h)} h`);
  const dayName = (d: number) => new Date(2023, 0, 1 + d).toLocaleDateString(undefined, { weekday: 'long' });
  const maxDay = $derived(Math.max(30, ...(st?.lastTwoWeeks.map((d) => d.minutes) ?? [0])));
  const genreTotal = $derived(st?.topGenres.reduce((a, g) => a + g.hours, 0) || 1);
  const today = new Date().toISOString().slice(0, 10);

  function open(id?: string | null) {
    if (!id) return;
    sound.play('confirm');
    app.navigate(itemPath(id));
  }
</script>

<PageHeader title="Your stats" />
<div class="wrap">
  {#if failed}
    <p class="dim">{failed}</p>
  {:else if !st}
    <p class="dim">Counting…</p>
  {:else if st.empty}
    <div class="panel empty">
      <p>Nothing watched yet. Watch something (or sign in to Plex or Jellyfin, whose watched history counts too) and your stats show up here.</p>
    </div>
  {:else}
    <div class="tiles">
      <div class="tile panel"><b>{hours(st.hoursWatched)}</b><span class="label">watched</span></div>
      <div class="tile panel"><b>{st.moviesWatched}</b><span class="label">{st.moviesWatched === 1 ? 'movie' : 'movies'}</span></div>
      <div class="tile panel"><b>{st.episodesWatched}</b><span class="label">{st.episodesWatched === 1 ? 'episode' : 'episodes'}</span></div>
      <div class="tile panel"><b>{st.showsFinished} / {st.showsStarted}</b><span class="label">shows finished</span></div>
      <div class="tile panel" class:hot={st.streak > 0}><b>{st.streak}</b><span class="label">day streak</span></div>
    </div>
    <p class="facts dim">
      This week {hours(st.hoursThisWeek)} · This month {hours(st.hoursThisMonth)} · Longest streak {st.longestStreak} {st.longestStreak === 1 ? 'day' : 'days'}{st.busiestDay != null ? ` · Most watching on ${dayName(st.busiestDay)}s` : ''} · Played in Lightcone {hours(st.hoursInLightcone)}
    </p>

    <h2 class="label sec">Last two weeks</h2>
    <div class="chart panel" role="img" aria-label="Minutes watched per day, last two weeks">
      {#each st.lastTwoWeeks as d, i (d.day)}
        <div class="col">
          <span class="val">{d.minutes >= 60 ? `${(d.minutes / 60).toFixed(1).replace(/\.0$/, '')}h` : d.minutes > 0 ? `${Math.round(d.minutes)}m` : ''}</span>
          <span class="bar" class:today={d.day === today} style="height: {Math.max(2, (d.minutes / maxDay) * 100)}%; animation-delay: {i * 30}ms"></span>
          <span class="dn">{d.day === today ? 'Today' : new Date(d.day + 'T12:00').toLocaleDateString(undefined, { weekday: 'narrow' })}</span>
        </div>
      {/each}
    </div>

    <div class="two">
      <section>
        <h2 class="label sec">Top shows</h2>
        <div class="panel list">
          {#each st.topShows as l (l.title)}
            <button class="row" onclick={() => open(l.itemId)}>
              <span class="rt">{l.title}</span>
              <span class="dim">{l.count} {l.count === 1 ? 'episode' : 'episodes'}</span>
              <span class="rh">{hours(l.hours)}</span>
            </button>
          {:else}
            <p class="dim pad">No episodes watched yet.</p>
          {/each}
        </div>
      </section>
      <section>
        <h2 class="label sec">Top genres</h2>
        <div class="panel list genres">
          {#each st.topGenres as g (g.title)}
            <div class="g">
              <div class="gt"><span>{g.title}</span><span class="dim">{Math.round((g.hours / genreTotal) * 100)}% · {hours(g.hours)}</span></div>
              <div class="gb"><span style="width: {(g.hours / genreTotal) * 100}%"></span></div>
            </div>
          {:else}
            <p class="dim pad">Genres show up once your sources list them.</p>
          {/each}
        </div>
      </section>
    </div>

    {#if st.recent.length}
      <h2 class="label sec">Watched lately</h2>
      <div class="panel list">
        {#each st.recent.slice(0, 12) as r (r.item.id + r.at)}
          <button class="row" onclick={() => open(r.item.id)}>
            <span class="rt">{r.item.title}</span>
            <span class="dim">{r.item.kind === 'episode' ? `${r.item.parentTitle ?? ''} · S${r.item.season ?? '?'} E${r.item.index ?? '?'}` : r.item.year ?? 'Movie'}</span>
            <span class="rh dim">{new Date(r.at).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })}</span>
          </button>
        {/each}
      </div>
    {/if}
    <button class="btn linkbtn" onclick={() => app.navigate('/tickets')}><Icon name="ticket" size={18} />Ticket box</button>
  {/if}
</div>

<style>
  .wrap { padding: 0 var(--gutter) 24px; display: flex; flex-direction: column; gap: 12px; }
  .empty { padding: 20px; }
  .empty p { margin: 0; }
  .tiles { display: grid; grid-template-columns: repeat(auto-fill, minmax(140px, 1fr)); gap: 10px; }
  .tile { display: flex; flex-direction: column; gap: 6px; padding: 16px; animation: pop 0.5s cubic-bezier(0.2, 0.9, 0.3, 1.2) both; }
  .tile:nth-child(2) { animation-delay: 40ms; }
  .tile:nth-child(3) { animation-delay: 80ms; }
  .tile:nth-child(4) { animation-delay: 120ms; }
  .tile:nth-child(5) { animation-delay: 160ms; }
  @keyframes pop { from { opacity: 0; transform: translateY(10px) scale(0.97); } }
  .tile b { font-size: 28px; line-height: 1.1; font-variant-numeric: tabular-nums; }
  .tile.hot b { color: var(--accent-text); }
  .tile .label { font-size: 11px; opacity: 0.6; }
  .facts { margin: 4px 2px 0; line-height: 1.5; }
  .sec { margin: 16px 2px 0; font-size: 13px; opacity: 0.7; }
  .chart { display: flex; align-items: stretch; gap: 4px; height: 180px; padding: 14px 12px 10px; }
  .col { flex: 1; min-width: 0; display: flex; flex-direction: column; align-items: center; justify-content: flex-end; gap: 4px; }
  .val { font-size: 10px; opacity: 0.6; font-variant-numeric: tabular-nums; min-height: 12px; white-space: nowrap; }
  .bar { width: 100%; max-width: 26px; border-radius: 5px 5px 2px 2px; background: color-mix(in srgb, var(--accent) 55%, transparent); transform-origin: bottom; animation: grow 0.6s cubic-bezier(0.2, 0.9, 0.3, 1) both; }
  .bar.today { background: var(--accent); }
  @keyframes grow { from { transform: scaleY(0); } }
  .dn { font-size: 11px; opacity: 0.6; white-space: nowrap; }
  .two { display: grid; grid-template-columns: 1fr; gap: 12px; }
  :global(.size-regular) .two, :global(.size-medium) .two { grid-template-columns: 1fr 1fr; }
  .list { display: flex; flex-direction: column; padding: 4px; }
  .row { display: grid; grid-template-columns: 1fr auto; grid-template-rows: auto auto; column-gap: 12px; padding: 10px 12px; border-radius: calc(var(--radius) - 4px); text-align: left; }
  .row:active { background: var(--panel-hi); }
  .rt { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; }
  .row .dim:not(.rh) { grid-column: 1; font-size: 13px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .rh { grid-row: 1 / span 2; grid-column: 2; align-self: center; color: var(--accent-text); font-variant-numeric: tabular-nums; }
  .genres { gap: 12px; padding: 14px; }
  .gt { display: flex; justify-content: space-between; gap: 10px; font-size: 14px; margin-bottom: 6px; }
  .gt .dim { font-size: 13px; }
  .gb { height: 6px; border-radius: 3px; background: color-mix(in srgb, var(--line) 80%, transparent); overflow: hidden; }
  .gb span { display: block; height: 100%; border-radius: 3px; background: var(--accent); transform-origin: left; animation: grow-x 0.7s cubic-bezier(0.2, 0.9, 0.3, 1) both; }
  @keyframes grow-x { from { transform: scaleX(0); } }
  .pad { padding: 10px 12px; margin: 0; }
  .linkbtn { align-self: flex-start; margin-top: 8px; }
</style>
