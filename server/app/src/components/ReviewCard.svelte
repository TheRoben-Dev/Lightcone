<script lang="ts">
  // After a movie, played or marked watched (desktop ReviewPage): its ticket stub prints, and with the Review card on, five
  // stars to rate it. The rating goes onto the stub and to the server (Plex rating, Jellyfin like);
  // then the usher tears the ticket and the card closes.
  import { onMount } from 'svelte';
  import { api } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import TicketStub from './TicketStub.svelte';

  const r = app.review!;
  let shown = $state(r.ticket?.stars ?? 0);
  let rated = $state(false);
  let leaving = $state(false);
  let stub = $state<TicketStub | null>(null);
  const words = ['', 'Not for me', 'It was OK', 'Good', 'Really good', 'Loved it'];

  onMount(() => {
    sound.play('launch');
    queueMicrotask(() => stub?.print());
  });

  function close() {
    leaving = true;
    setTimeout(() => (app.review = null), 280);
  }

  async function rate(n: number) {
    if (rated) return;
    rated = true;
    shown = n;
    sound.play('success');
    void api.rate(r.ticket?.itemId ?? r.item.id, n).catch(() => {});
    app.notify(n === 1 ? 'Rated 1 star' : `Rated ${n} stars`, 'good');
    if (stub) await stub.tear();
    close();
  }
</script>

<div class="scrim" class:leaving role="dialog" aria-modal="true" aria-label={r.rate ? 'How was it?' : 'Your ticket'}>
  <div class="col">
    <h2 class="label">{r.rate ? 'How was it?' : 'Your ticket'}</h2>
    {#if r.ticket}
      <TicketStub bind:this={stub} ticket={r.ticket} stars={shown} small={app.size !== 'regular'} />
    {:else}
      <p class="dim film" translate="no">{r.item.title}</p>
    {/if}
    {#if r.rate}
      <div class="stars" role="radiogroup" aria-label="Rating">
        {#each [1, 2, 3, 4, 5] as n}
          <button
            class="star"
            class:on={n <= shown}
            role="radio"
            aria-checked={n === shown}
            aria-label="{n} star{n > 1 ? 's' : ''}"
            onpointerenter={() => !rated && (shown = n)}
            onclick={() => rate(n)}
          >
            <svg viewBox="0 0 24 24"><path d="M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.4l-5.9 3.2 1.3-6.6-4.9-4.6 6.6-.8z" /></svg>
          </button>
        {/each}
      </div>
      <p class="words">{words[shown] || ' '}</p>
    {/if}
    <div class="actions">
      {#if r.ticket}<button class="btn" onclick={() => { close(); app.navigate('/tickets'); }}>Ticket box</button>{/if}
      <button class="btn" onclick={close}>{r.rate ? 'Skip' : 'Done'}</button>
    </div>
  </div>
</div>

<style>
  .scrim {
    position: fixed;
    inset: 0;
    z-index: 90;
    display: grid;
    place-items: center;
    padding: calc(24px + var(--safe-top)) 20px calc(24px + var(--safe-bottom));
    background: color-mix(in srgb, var(--bg) 82%, transparent);
    backdrop-filter: blur(18px);
    -webkit-backdrop-filter: blur(18px);
    animation: fade 0.3s var(--ease) both;
    overflow: hidden;
  }
  .scrim.leaving {
    animation: out 0.28s var(--ease) both;
  }
  .col {
    width: min(760px, 100%);
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 22px;
  }
  h2 {
    margin: 0;
    font-size: clamp(24px, 4vw, 34px);
  }
  .film {
    font-size: 20px;
    margin: 0;
  }
  .stars {
    display: flex;
    gap: 6px;
  }
  .star {
    width: 54px;
    height: 54px;
    display: grid;
    place-items: center;
    border-radius: 50%;
    transition: transform 0.2s var(--ease);
  }
  .star:active {
    transform: scale(0.88);
  }
  .star svg {
    width: 38px;
    height: 38px;
    fill: color-mix(in srgb, var(--dim) 40%, transparent);
    transition: fill 0.2s, transform 0.3s var(--ease), filter 0.3s;
  }
  .star.on svg {
    fill: var(--accent);
    transform: scale(1.08);
    filter: drop-shadow(0 0 10px rgba(var(--accent-rgb), 0.5));
  }
  .words {
    margin: -10px 0 0;
    min-height: 1.4em;
    color: var(--dim);
  }
  .actions {
    display: flex;
    gap: 12px;
  }
  @keyframes fade { from { opacity: 0; } }
  @keyframes out { to { opacity: 0; } }
</style>
