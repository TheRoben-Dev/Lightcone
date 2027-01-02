<script lang="ts">
  // With the party's chat closed, what people say shows over the picture for a moment.
  import { room, type PartyLine } from '../lib/party.svelte';
  import { fadeOut, growIn } from '../lib/motion';
  import Avatar from './Avatar.svelte';

  let shown = $state.raw<PartyLine[]>([]);
  let last = room.lines.at(-1)?.seq ?? 0;
  const timers = new Set<number>();
  $effect(() => {
    const news = room.lines.filter((l) => l.seq > last && !l.mine && l.event !== 'next');
    last = room.lines.at(-1)?.seq ?? last;
    if (!news.length) return;
    shown = [...shown, ...news].slice(-3);
    const t = window.setTimeout(() => { timers.delete(t); shown = shown.filter((s) => !news.includes(s)); }, 6000);
    timers.add(t);
  });
  $effect(() => () => timers.forEach(clearTimeout));
</script>

<div class="bubbles" aria-live="polite">
  {#each shown as l (l.seq)}
    <div class="b" in:growIn={{ from: 0.94, duration: 240 }} out:fadeOut>
      <Avatar account={l.who} size={28} />
      <span><b translate="no">{l.who.name}</b> {#if l.event}<span>{l.event}</span>{:else}<span translate="no">{l.text ?? ''}</span>{#if l.gif}<img src={l.gif.url} width={l.gif.w} height={l.gif.h} alt={l.gif.title ?? 'GIF'} referrerpolicy="no-referrer" />{/if}{/if}</span>
    </div>
  {/each}
</div>

<style>
  .bubbles { position: absolute; z-index: 5; left: calc(18px + var(--safe-left)); bottom: calc(120px + var(--safe-bottom)); display: grid; gap: 8px; max-width: min(380px, 70vw); pointer-events: none; }
  .b { display: flex; align-items: flex-start; gap: 10px; justify-self: start; padding: 8px 14px 8px 8px; border-radius: 16px; background: rgba(20, 20, 20, 0.82); font-size: 14.5px; line-height: 1.4; }
  .b > span { padding-top: 4px; overflow-wrap: anywhere; display: -webkit-box; -webkit-line-clamp: 4; line-clamp: 4; -webkit-box-orient: vertical; overflow: hidden; }
  img { display: block; width: auto; height: auto; max-width: 100%; max-height: 130px; margin: 4px 0; border-radius: 10px; }
  b { font-weight: 650; }
</style>
