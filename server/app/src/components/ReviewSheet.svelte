<script lang="ts">
  // After a movie or the last episode of a show, or when someone wants to say something about a title: its ticket, the stars, a few
  // words, and whether the people who follow you see it. Then the usher tears the ticket.
  import { onMount, tick } from 'svelte';
  import { api, type Ticket } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { fold, still } from '../lib/motion';
  import { social, socialApi } from '../lib/social.svelte';
  import { tv } from '../lib/tv';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import TicketStub from './TicketStub.svelte';
  import Toggle from './Toggle.svelte';

  const r = app.review!;
  const show = r.item.kind === 'show';
  const recall = () => { try { return localStorage.getItem('lc.review.share') !== '0'; } catch { return true; } };
  let ticket = $state<Ticket | null>(r.ticket);
  /** A movie that has no ticket yet: how it will look. The seat and number come with the real one. */
  const opened = new Date().toISOString();
  const draft = $derived<Ticket | null>(ticket ?? (show ? null : { itemId: r.item.id, title: r.item.title, year: r.item.year, poster: r.item.poster, when: opened, runtime: r.item.duration, seat: '', number: 0, stars: 0, marked: true, inLibrary: true }));
  let asking = $state(r.rate);
  let stars = $state(r.ticket?.stars ?? 0);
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
  const shown = $derived(hover || stars);
  const writing = $derived(asking && !tv.on);

  onMount(() => {
    if (!r.again) queueMicrotask(() => stub?.print());
    if (!tv.on) void before();
  });
  async function before() {
    try {
      const was = await socialApi.before(ticket?.itemId ?? r.item.id, ticket?.number);
      if (!ticket && was.ticket) ticket = was.ticket;
      if (!stars) stars = was.review?.stars ?? was.ticket?.stars ?? 0;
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

  function close() {
    if (leaving) return;
    leaving = true;
    setTimeout(() => (app.review = null), still() ? 0 : 280);
  }
  /** On a TV the stars are all there is: picking them is the whole thing. */
  async function rate(n: number) {
    hover = 0;
    stars = n;
    if (!tv.on || busy) return;
    busy = true;
    void api.rate(ticket?.itemId ?? r.item.id, n).catch(() => {});
    app.notify(n === 1 ? 'Rated 1 star' : `Rated ${n} stars`, 'good');
    if (stub) await stub.tear();
    close();
  }
  async function save() {
    if (busy) return;
    busy = true;
    try {
      const got = await socialApi.save({ itemId: ticket?.itemId ?? r.item.id, number: ticket?.number, stars, text, share, spoiler });
      if (got.ticket) ticket = got.ticket;
      app.notify(share ? 'Shared in Social' : show ? 'Saved for yourself' : 'Saved on your ticket', 'good');
      if (got.review) social.put(got.review);
      social.changed();
      await tick();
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
      <div class="tick"><TicketStub bind:this={stub} ticket={draft} stars={shown} small={app.size !== 'regular'} /></div>
    {:else}
      <div class="plain">{#if r.item.poster}<span class="pic"><Cover src={r.item.poster} /></span>{/if}<p translate="no">{r.item.title}</p></div>
    {/if}
    {#if asking}
      <div class="stars" role="radiogroup" aria-label="Rating" tabindex="-1" onpointerleave={() => (hover = 0)}>
        {#each [1, 2, 3, 4, 5] as n}
          <button class="star" class:on={n <= shown} role="radio" aria-checked={n === stars} aria-label="{n} star{n > 1 ? 's' : ''}" disabled={busy}
            onpointerenter={(e) => { if (e.pointerType === 'mouse' && !busy) hover = n; }} onclick={() => rate(n)}>
            <svg viewBox="0 0 24 24"><path d="M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.4l-5.9 3.2 1.3-6.6-4.9-4.6 6.6-.8z" /></svg>
          </button>
        {/each}
      </div>
      <p class="words">{words[shown] || ' '}</p>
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
        <button class="btn primary" disabled={busy || (!stars && !text.trim())} onclick={save}><Icon name={share ? 'send' : 'lock'} size={18} />{share ? (show ? 'Share review' : 'Share with ticket') : 'Save for myself'}</button>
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
  .pic { width: 112px; aspect-ratio: 2 / 3; border-radius: var(--radius); overflow: hidden; background: var(--panel-hi); box-shadow: 0 16px 30px -10px rgba(0, 0, 0, 0.6); }
  .stars { display: flex; gap: 6px; }
  .star { width: 54px; height: 54px; display: grid; place-items: center; border-radius: 50%; transition: transform 0.2s var(--ease); }
  .star:active { transform: scale(0.88); }
  .star svg { width: 38px; height: 38px; fill: color-mix(in srgb, var(--dim) 40%, transparent); transition: fill 0.2s, transform 0.3s var(--ease), filter 0.3s; }
  .star.on svg { fill: var(--accent); transform: scale(1.08); filter: drop-shadow(0 0 10px rgba(var(--accent-rgb), 0.5)); }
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
