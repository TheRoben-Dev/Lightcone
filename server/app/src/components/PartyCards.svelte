<script lang="ts">
  // A watch party is on and you're asked to it, or you left its player: a card over the page, with Join.
  import { cards, joinParty } from '../lib/party.svelte';
  import { swiping } from '../lib/swipe.svelte';
  import { live } from '../lib/live';
  import { app } from '../lib/store.svelte';
  import { growIn, shrinkOut } from '../lib/motion';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';

  const c = $derived(cards.shown[0]);
  /** Somebody wants to swipe for a title with you. One card at a time: a party goes first, unless it is only your old one and this is new. */
  const w = $derived(c && (!(c.member || c.mine) || swiping.card?.member !== false) ? undefined : swiping.card);
  $effect(() => {
    const look = () => { void cards.refresh(); void swiping.refresh(); };
    const deaf = live.on('parties', look), still = live.on('swipes', () => void swiping.refresh()), stop = live.keepLooking(look, 20000);
    return () => { deaf(); still(); stop(); };
  });
</script>

{#if c && !w}
  {#key c.id}
    <div class="card panel" class:low={app.size !== 'compact'} in:growIn={{ from: 0.92 }} out:shrinkOut role="status">
      <span class="pic">{#if c.item.poster}<Cover src={c.item.poster} />{/if}</span>
      <span class="t">
        <span class="dim">{#if c.member || c.mine}Your watch party is still on{:else}{c.host.name} invites you to watch{/if}</span>
        <b translate="no">{c.item.kind === 'episode' ? `${c.item.parentTitle} · S${c.item.season ?? '?'} E${c.item.index ?? '?'}` : c.item.title}</b>
      </span>
      <button class="btn primary" onclick={() => joinParty(c.id)}>Join</button>
      <button class="btn round ghost" onclick={() => cards.hide(c.id)} aria-label="Not now" title="Not now"><Icon name="x" size={18} /></button>
    </div>
  {/key}
{:else if w}
  {#key w.id}
    <div class="card panel" class:low={app.size !== 'compact'} in:growIn={{ from: 0.92 }} out:shrinkOut role="status">
      <span class="pic mark"><Icon name="heart" size={20} /></span>
      <span class="t">
        <span class="dim">{#if w.member}You’re still choosing{:else}{`${w.host.name} invites you to choose`}{/if}</span>
        <b>Swipe to match</b>
      </span>
      <button class="btn primary" onclick={() => swiping.join(w.id)}>{w.member ? 'Go on' : 'Join'}</button>
      <button class="btn round ghost" onclick={() => swiping.hide(w.id)} aria-label="Not now" title="Not now"><Icon name="x" size={18} /></button>
    </div>
  {/key}
{/if}

<style>
  .card { position: fixed; z-index: 85; left: calc(12px + var(--safe-left)); right: calc(12px + var(--safe-right)); top: calc(10px + var(--safe-top)); display: flex; align-items: center; gap: 12px; padding: 10px 6px 10px 10px; border: 1px solid var(--line); border-radius: var(--radius-lg); background: var(--panel); box-shadow: 0 18px 50px rgba(0, 0, 0, 0.55); }
  .low { left: auto; top: auto; right: calc(20px + var(--safe-right)); bottom: calc(20px + var(--safe-bottom)); width: min(430px, calc(100vw - 40px)); }
  .pic { flex: none; width: 40px; aspect-ratio: 2 / 3; border-radius: 6px; overflow: hidden; background: var(--panel-hi); }
  .mark { display: grid; place-items: center; aspect-ratio: 1; color: var(--accent-text); }
  .t { flex: 1; min-width: 0; display: grid; gap: 2px; }
  .t .dim { font-size: 13px; }
  .t b { font-size: 15.5px; font-weight: 650; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .btn { flex: none; }
</style>
