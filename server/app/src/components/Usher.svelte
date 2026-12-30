<script lang="ts" module>
  import { appear, fold } from '../lib/motion';
  /** The last card, so Home opens with it in place. The page asks again right away. */
  let last: { account?: string; pick: import('../lib/api').UsherPick | null } | null = null;
</script>

<script lang="ts">
  // Usher's pick: one film that is over in time. By day any length goes until you choose a time; in
  // the evening the usual end applies. A long window also gets a line-up of films to watch in order.
  // The server counts on this device's clock; end times are counted again every minute.
  import Cover from './Cover.svelte';
  import { untrack } from 'svelte';
  import { clock } from '../lib/i18n.svelte';
  import { api, type UsherPick } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { play } from '../lib/actions';
  import Icon from './Icon.svelte';

  // The choice belongs to today: a time until it has passed, "any" for the rest of the sitting.
  const KEY = 'lc.usher';
  type Choice = { by: string; until: number };
  function stored(): Choice | null {
    try {
      const c = JSON.parse(localStorage.getItem(KEY) ?? 'null') as Choice | null;
      return c && c.until > Date.now() ? c : null;
    } catch {
      return null;
    }
  }

  let choice = $state<Choice | null>(stored());
  let pick = $state<UsherPick | null>(last && last.account === app.account?.id ? last.pick : null);
  let busy = $state(false);
  let asked = 0;

  async function load(another: '' | 'pick' | 'lineup' = '', quiet = false) {
    const mine = ++asked;
    if (choice && choice.until <= Date.now()) choice = null;
    busy = !quiet;
    try {
      const r = await api.usher(choice?.by ?? null, another);
      if (mine === asked) {
        pick = r;
        last = { account: app.account?.id, pick: r };
      }
    } catch {
      if (mine === asked && !quiet) pick = null;
    } finally {
      if (mine === asked) busy = false;
    }
  }
  $effect(() => {
    void app.dirty;
    untrack(() => load('', !!pick));
  });
  $effect(() => {
    const again = () => document.visibilityState === 'visible' && !busy && void load('', true);
    const timer = setInterval(again, 60_000);
    document.addEventListener('visibilitychange', again);
    return () => {
      clearInterval(timer);
      document.removeEventListener('visibilitychange', again);
    };
  });

  function choose(by: string) {
    const until = by === 'any' ? Date.now() + 6 * 3600_000 : Date.parse(by);
    choice = { by, until };
    try {
      localStorage.setItem(KEY, JSON.stringify(choice));
    } catch {
      /* private mode: it lasts until the page closes */
    }
    // A late time chosen in the evening is when evenings usually end; one chosen by day is just for today.
    const hour = new Date(until).getHours();
    if (by !== 'any' && pick?.evening && (hour >= 20 || hour < 5)) {
      const d = new Date(by);
      void app.save({ usherEndBy: `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}` });
    }
    void load();
  }

  const hhmm = (iso: string | null) => (iso ? clock(new Date(iso)) : '');
  const film = $derived(pick?.item);
  const lineup = $derived(pick?.lineup);
  const kicker = $derived(pick?.lateShow ? 'The late show' : pick?.evening ? 'What’s on tonight' : 'Matinee');
  const when = $derived.by(() => {
    if (!pick) return '';
    if (!film) return `No unwatched film ends by ${hhmm(pick.by)}. The shortest would end around ${hhmm(pick.shortestEndsAt)}.`;
    if (!pick.endsAt) return 'No running time known for this one.';
    if (pick.lateShow) return `Past your usual ${hhmm(pick.by)}, so a short one: ends around ${hhmm(pick.endsAt)}.`;
    return `Play now and it ends around ${hhmm(pick.endsAt)}${pick.by ? `, before your ${hhmm(pick.by)}` : ''}.`;
  });

  function playLineup() {
    if (!lineup) return;
    app.navigate(`/play/${encodeURIComponent(lineup.films[0].item.id)}?list=${encodeURIComponent(lineup.id)}`);
  }
</script>

{#if pick}
  <section transition:fold class="usher panel" class:busy>
    <div class="one">
      {#if film}
        <button transition:fold class="poster chamfer" onclick={() => app.navigate(itemPath(film.id))} aria-label="{film.title}: details">
          {#if film.poster}<Cover src={film.poster} />{:else}<span in:appear class="ph" translate="no">{film.title}</span>{/if}
        </button>
      {/if}
      <div class="text">
        <span class="kicker label">Usher’s pick · {kicker}</span>
        {#if film}<h3 in:appear translate="no">{film.title}{film.year ? ` (${film.year})` : ''}</h3>{:else}<h3 in:appear>Nothing short enough</h3>{/if}
        <p class="dim"><span>{when}</span>{#if film?.genres.length}<span transition:fold class="genres"><span class="sep">{' · '}</span>{film.genres.slice(0, 2).join(', ')}</span>{/if}</p>
      </div>
        <div class="buttons pick">
          {#if film}
            <button transition:fold class="btn primary" onclick={() => play(film)}><Icon name="play" size={18} />Play</button>
            <button transition:fold class="btn" onclick={() => { load('pick'); }}>Another pick</button>
          {/if}
          <label class="ends btn">
            <span>Ends by</span>
            <select value={pick.lateShow ? '' : (pick.by ?? 'any')} onchange={(e) => choose((e.currentTarget as HTMLSelectElement).value)}>
              {#if pick.lateShow}<option value="" disabled>short film</option>{/if}
              <option value="any">any time</option>
              {#each pick.times as t (t)}<option value={t}>{hhmm(t)}</option>{/each}
            </select>
            <span class="chev" aria-hidden="true"><Icon name="down" size={16} /></span>
          </label>
        </div>
    </div>

    {#if lineup}
      <div transition:fold class="lineup">
        <span class="kicker label">Or fill the time until {hhmm(pick.by)}</span>
        <h3>{lineup.title}</h3>
        <p class="dim"><span>{lineup.why}</span> <span>Ends around {hhmm(lineup.endsAt)}, with 10-minute breaks.</span></p>
        <ol>
          {#each lineup.films as f (f.item.id)}
            <li>
              <button class="slot" onclick={() => app.navigate(itemPath(f.item.id))}>
                <span class="thumb">{#if f.item.poster}<Cover src={f.item.poster} />{/if}</span>
                <span class="what">
                  <span class="time">{hhmm(f.startsAt)}</span>
                  <span class="name" translate="no">{f.item.title}</span>
                  <span class="dim len">{f.item.year ?? ''}{f.item.year && f.item.durationText ? ' · ' : ''}{f.item.durationText ?? ''}</span>
                </span>
              </button>
            </li>
          {/each}
        </ol>
        <div class="buttons">
          <button class="btn primary" onclick={playLineup}><Icon name="play" size={18} />Play in order</button>
          <button class="btn" onclick={() => { load('lineup'); }}>Another line-up</button>
        </div>
      </div>
    {/if}
  </section>
{/if}

<style>
  .usher {
    margin: 0 var(--gutter) 28px;
    padding: 14px;
    border: 1px solid var(--line);
    transition: opacity 0.2s;
  }
  .one {
    display: grid;
    grid-template-columns: auto 1fr;
    column-gap: 18px;
  }
  .one > .poster { grid-row: 1 / 3; }
  /* Nothing short enough: no poster beside it. */
  .one:not(:has(> .poster)) { grid-template-columns: 1fr; }
  .lineup {
    display: flex;
    flex-direction: column;
    gap: 6px;
    margin-top: 16px;
    padding-top: 14px;
    border-top: 1px solid var(--line);
  }
  ol {
    list-style: none;
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(100%, 230px), 1fr));
    gap: 8px;
    margin: 6px 0 0;
    padding: 0;
  }
  .slot {
    display: flex;
    align-items: center;
    gap: 12px;
    width: 100%;
    padding: 6px;
    border-radius: var(--radius);
    text-align: left;
  }
  .slot:hover {
    background: var(--panel-hi);
  }
  .thumb {
    flex: none;
    width: 44px;
    aspect-ratio: 2 / 3;
    border-radius: calc(var(--radius) / 2);
    overflow: hidden;
    background: linear-gradient(160deg, color-mix(in srgb, var(--accent) 35%, var(--panel-hi)), var(--panel-hi));
  }
  .what {
    min-width: 0;
    display: grid;
    gap: 2px;
  }
  .time {
    font-size: 13px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--accent-text);
  }
  .name {
    font-size: 15px;
    font-weight: 600;
    line-height: 1.25;
  }
  .len {
    font-size: 13px;
  }
  .usher.busy {
    opacity: 0.6;
  }
  .poster {
    flex: none;
    width: clamp(78px, 14vw, 110px);
    aspect-ratio: 2 / 3;
    border-radius: var(--radius);
    overflow: hidden;
    background: var(--panel-hi);
  }
  .ph {
    display: grid;
    place-items: center;
    height: 100%;
    padding: 8px;
    font-size: 13px;
    font-weight: 700;
    line-height: 1.2;
    text-align: center;
    color: color-mix(in srgb, var(--text) 75%, transparent);
    background: linear-gradient(160deg, color-mix(in srgb, var(--accent) 35%, var(--panel-hi)), var(--panel-hi));
  }
  .text {
    min-width: 0;
    display: flex;
    flex-direction: column;
    justify-content: flex-end;
    gap: 6px;
  }
  .kicker {
    font-size: 12px;
    color: var(--accent-text);
    letter-spacing: 0.08em;
    text-transform: uppercase;
  }
  h3 {
    margin: 0;
    font-size: clamp(18px, 2.6vw, 24px);
    line-height: 1.2;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
  }
  p {
    margin: 0;
    font-size: 14px;
    line-height: 1.4;
  }
  .buttons {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    margin-top: 6px;
  }
  .pick { align-self: start; margin-top: 12px; }
  .ends {
    position: relative;
    gap: 6px;
  }
  .chev { display: flex; margin-left: -4px; pointer-events: none; color: var(--dim); }
  /* Phones: the buttons get the card's whole width, the time a row of its own. */
  @media (max-width: 599.9px) {
    .one { column-gap: 14px; }
    .one > .poster { grid-row: 1; width: 92px; }
    .text { justify-content: center; }
    .genres { display: block; }
    .sep { display: none; }
    .pick { grid-column: 1 / -1; display: grid; grid-template-columns: 1fr 1fr; }
    .pick > :global(.btn) { padding-inline: 12px; }
    .ends { grid-column: 1 / -1; justify-content: flex-start; }
    .ends select { flex: 1; min-width: 0; text-align: right; text-align-last: right; }
    .chev { margin-left: 0; }
  }
  .ends select {
    appearance: none;
    -webkit-appearance: none;
    background: transparent;
    border: 0;
    color: inherit;
    font: inherit;
    font-weight: 600;
  }
</style>
