<script lang="ts">
  // After a movie or the last episode of a show or season, or when someone wants to say something about a title: its ticket, the stars, a few
  // words, and whether the people who follow you see it. Then the usher tears the ticket.
  import { onMount, tick } from 'svelte';
  import { api, type Ticket } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { fold, still } from '../lib/motion';
  import { social, socialApi } from '../lib/social.svelte';
  import { tv } from '../lib/tv';
  import { starsOf, wholeOf } from '../lib/stars';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import GuessNote from './GuessNote.svelte';
  import Stars from './Stars.svelte';
  import TicketStub from './TicketStub.svelte';
  import Toggle from './Toggle.svelte';

  const r = app.review!;
  const show = r.item.kind === 'show';
  /** Which of the two it is about. When a show ends with a season, one question covers both and can be turned. */
  let season = $state(r.season && !r.whole ? r.season : null);
  const recall = () => { try { return localStorage.getItem('lc.review.share') !== '0'; } catch { return true; } };
  let ticket = $state<Ticket | null>(r.ticket);
  /** A movie that has no ticket yet: how it will look. The seat and number come with the real one. */
  const opened = new Date().toISOString();
  const draft = $derived<Ticket | null>(ticket ?? (show ? null : { itemId: r.item.id, title: r.item.title, year: r.item.year, poster: r.item.poster, when: opened, runtime: r.item.duration, seat: '', number: 0, points: 0, marked: true, inLibrary: true }));
  let asking = $state(r.rate);
  let points = $state(r.ticket?.points ?? 0);
  /** The median of your season ratings, for the show as a whole. Only ever offered. */
  let suggest = $state(0);
  let hover = $state(0);
  let text = $state('');
  let share = $state(recall());
  let spoiler = $state(false);
  let chosen = false;
  /** Something was written or shared about it before. */
  let had = $state(false);
  let busy = $state(false);
  let leaving = $state(false);
  let stub = $state<TicketStub | null>(null);
  const words = ['', 'Not for me', 'It was OK', 'Good', 'Really good', 'Loved it'];
  const shown = $derived(hover || points);
  const writing = $derived(asking && !tv.on);

  onMount(() => {
    if (!r.again) queueMicrotask(() => stub?.print());
    if (!tv.on) void before();
  });
  async function before() {
    const about = season;
    try {
      const was = await socialApi.before(ticket?.itemId ?? r.item.id, ticket?.number, about?.number);
      if (about !== season) return;
      suggest = was.suggest ?? 0;
      if (!ticket && was.ticket) ticket = was.ticket;
      if (!points) points = was.review?.points ?? was.ticket?.points ?? 0;
      // A note to yourself never gets shared by surprise: the switch starts off.
      if (was.review) share = was.review.shared;
      else if (was.ticket?.note && !chosen) share = false;
      if (!text) text = was.review?.text ?? was.ticket?.note ?? '';
      if (was.review) spoiler = was.review.spoiler;
      had = !!was.review;
    } catch {
      /* it opens empty */
    }
  }

  /** What was typed about the other one waits for its turn. */
  const drafts = new Map<number, { points: number; text: string; spoiler: boolean; share: boolean }>();
  function turn(to: typeof season) {
    if (busy || to?.number === season?.number) return;
    drafts.set(season?.number ?? 0, { points, text, spoiler, share });
    season = to;
    hover = suggest = 0;
    had = false;
    const d = drafts.get(to?.number ?? 0);
    ({ points, text, spoiler, share } = d ?? { points: 0, text: '', spoiler: false, share: recall() });
    void before();
  }

  function close() {
    if (leaving) return;
    leaving = true;
    setTimeout(() => (app.review = null), still() ? 0 : 280);
  }
  /** On a TV the stars are all there is: picking them is the whole thing. */
  async function rate(n: number) {
    hover = 0;
    points = n;
    if (!tv.on || busy) return;
    busy = true;
    void api.rate(ticket?.itemId ?? r.item.id, n, season?.number).catch(() => {});
    app.notify(n === 2 ? 'Rated 1 star' : `Rated ${starsOf(n)} stars`, 'good');
    if (stub) await stub.tear();
    close();
  }
  async function save() {
    if (busy) return;
    busy = true;
    try {
      const got = await socialApi.save({ itemId: ticket?.itemId ?? r.item.id, number: ticket?.number, season: season?.number, points, text, share, spoiler });
      if (got.ticket) ticket = got.ticket;
      app.notify(share ? 'Shared in Social' : show ? 'Saved for yourself' : 'Saved on your ticket', 'good');
      if (got.review) social.put(got.review);
      social.changed();
      await tick();
      if (season && r.whole) {
        // The season is done, and the show is still to be asked about.
        busy = false;
        drafts.delete(0);
        turn(null);
        return;
      }
      if (stub && !had) {
        await stub.tear();
      }
      close();
    } catch (e) {
      app.notify((e as Error).message, 'error');
      busy = false;
    }
  }
  function flip(on: boolean) {
    share = on;
    chosen = true;
    try { localStorage.setItem('lc.review.share', on ? '1' : '0'); } catch { /* private mode */ }
  }
</script>

<svelte:window onkeydown={(e) => { if (e.key === 'Escape' && !tv.on && !busy) close(); }} />

<div class="scrim" class:leaving role="dialog" aria-modal="true" aria-label={asking ? 'How was it?' : 'Your ticket'}>
  <div class="col">
    <h2 class="label">{asking ? 'How was it?' : 'Your ticket'}</h2>
    {#if draft}
      <div class="tick"><TicketStub bind:this={stub} ticket={draft} points={shown} small={app.size !== 'regular'} /></div>
    {:else}
      <div class="plain">{#if r.item.poster}<span class="pic"><Cover src={r.item.poster} /></span>{/if}<p translate="no">{r.item.title}</p>{#if season && !r.whole}<span class="se">{season.title}</span>{/if}</div>
    {/if}
    {#if r.whole && r.season && asking}
      <div class="which" role="group" aria-label="What is it about?">
        <button class="chip" class:on={!season} aria-pressed={!season} disabled={busy} onclick={() => turn(null)}>The whole show</button>
        <button class="chip" class:on={!!season} aria-pressed={!!season} disabled={busy} onclick={() => turn(r.season!)}>{r.season.title}</button>
      </div>
    {/if}
    {#if asking}
      <div class="stars"><Stars value={points} size={42} disabled={busy} onrate={rate} onhover={(n) => (hover = n)} /></div>
      <p class="words">{#if shown}<span>{words[wholeOf(shown)]}</span><span translate="no">{` · ${shown}/10`}</span>{:else}{' '}{/if}</p>
      {#if suggest && !season && suggest !== points}<button transition:fold class="btn sug" disabled={busy} onclick={() => rate(suggest)}><Icon name="star" size={17} /><span>{`Your seasons’ median: ${starsOf(suggest)} stars`}</span><b>Use it</b></button>{/if}
      {#if !season}<GuessNote id={ticket?.itemId ?? r.item.id} />{/if}
    {/if}
    {#if writing}
      <div transition:fold class="write">
        <textarea rows="4" maxlength="2000" bind:value={text} disabled={busy} placeholder={show ? 'What did you think of it? Optional.' : 'What did you think? Optional.'} aria-label="Your review"></textarea>
        <div class="panel share"><Toggle label="Share in Social" hint={share ? (show ? 'The people who follow you see your stars and review.' : 'The people who follow you see your ticket, stars and review.') : show ? 'Only you see it.' : 'Only you see it. It stays on your ticket.'} checked={share} onchange={flip} />
          {#if share && text.trim()}<div transition:fold class="spoil"><Toggle label="Contains spoilers" hint={show ? 'Covered until people tap it or have watched the show.' : 'Covered until people tap it or have seen the movie.'} checked={spoiler} onchange={(on) => (spoiler = on)} /></div>{/if}</div>
      </div>
    {/if}
    <div class="actions">
      {#if writing}
        <button class="btn primary" disabled={busy || (!points && !text.trim())} onclick={save}><Icon name={share ? 'send' : 'lock'} size={18} />{share ? (show ? 'Share review' : 'Share with ticket') : 'Save for myself'}</button>
      {:else if !asking && !tv.on}
        <button class="btn" onclick={() => (asking = true)}>Write a review</button>
      {/if}
      {#if ticket && !r.again && app.size !== 'compact'}<button class="btn" disabled={busy} onclick={() => { close(); app.navigate('/scrapbook'); }}>Scrapbook</button>{/if}
      <button class="btn" class:ghost={writing} disabled={busy} onclick={close}>{r.again ? 'Cancel' : asking ? 'Skip' : 'Done'}</button>
    </div>
  </div>
</div>

<style>
  .scrim { position: fixed; inset: 0; z-index: 90; display: grid; padding: calc(24px + var(--safe-top)) 20px calc(24px + var(--safe-bottom)); background: color-mix(in srgb, var(--bg) 97%, transparent); animation: fade 0.3s var(--ease) both; overflow-x: hidden; overflow-y: auto; overscroll-behavior: contain; }
  .scrim.leaving { animation: out 0.28s var(--ease) both; }
  .col { width: min(720px, 100%); margin: auto; display: flex; flex-direction: column; align-items: center; gap: 20px; }
  h2 { margin: 0; font-size: clamp(24px, 4vw, 34px); }
  .tick { width: 100%; display: grid; place-items: center; }
  .plain { display: grid; justify-items: center; gap: 14px; }
  .plain p { margin: 0; font-size: 21px; font-weight: 700; text-align: center; }
  .se { color: var(--dim); font-weight: 600; margin-top: -8px; }
  .which { display: flex; flex-wrap: wrap; justify-content: center; gap: 8px; }
  .chip { min-height: 44px; padding: 0 18px; border-radius: 999px; background: var(--panel); border: 1px solid var(--line); font-weight: 600; font-size: 15px; }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .sug { margin-top: -6px; gap: 10px; }
  .sug b { color: var(--accent-text); }
  .pic { width: 112px; aspect-ratio: 2 / 3; border-radius: var(--radius); overflow: hidden; background: var(--panel-hi); box-shadow: 0 16px 30px -10px rgba(0, 0, 0, 0.6); }
  .stars :global(svg.on) { transform: scale(1.06); filter: drop-shadow(0 0 10px rgba(var(--accent-rgb), 0.5)); }
  .words { margin: -12px 0 0; min-height: 1.4em; color: var(--dim); }
  .write { width: min(560px, 100%); display: grid; gap: 12px; }
  textarea { width: 100%; min-height: 108px; padding: 13px 15px; border-radius: var(--radius); background: var(--panel); border: 1px solid var(--line); outline: none; font-size: 16px; line-height: 1.5; resize: vertical; }
  textarea:focus { border-color: var(--accent); }
  .share { overflow: hidden; }
  .spoil { border-top: 1px solid color-mix(in srgb, var(--line) 70%, transparent); }
  .actions { display: flex; flex-wrap: wrap; justify-content: center; gap: 12px; }
  @keyframes fade { from { opacity: 0; } }
  @keyframes out { to { opacity: 0; } }
  @media (max-width: 599px) { .col { gap: 16px; } }
</style>
