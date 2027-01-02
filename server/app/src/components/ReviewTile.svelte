<script lang="ts">
  // A review on someone's page: the ticket (or the show's poster) with the first lines of what they said.
  import { social, type Review } from '../lib/social.svelte';
  import { ago } from '../lib/clips.svelte';
  import { fold } from '../lib/motion';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import Stars from './Stars.svelte';
  import TicketStub from './TicketStub.svelte';

  let { review, onclick }: { review: Review; onclick: () => void } = $props();
  const hid = $derived(social.covered(review));
</script>

<button class="tile panel" {onclick}>
  {#if review.ticket}<TicketStub ticket={review.ticket} brief />
  {:else}
    <span class="show">
      <span class="pic chamfer">{#if review.poster}<Cover src={review.poster} />{/if}</span>
      <span class="txt"><b translate="no">{review.title}</b>{#if review.season != null}<span class="se">{review.seasonTitle}</span>{/if}<span class="dim m" translate="no">{[review.year, review.genre].filter(Boolean).join(' · ')}</span>{#if review.points}<Stars value={review.points} size={19} />{/if}</span>
    </span>
  {/if}
  {#if review.text}<span class="words"><span class="say" class:hid aria-hidden={hid} translate="no">{review.text}</span>{#if hid}<span transition:fold class="pill">Spoilers</span>{/if}</span>{/if}
  <span class="foot dim">{#if !review.shared}<Icon name="lock" size={14} />{/if}<span>{ago(review.added)}</span>{#if review.likes}<span class="n"><Icon name="heart-fill" size={13} />{review.likes}</span>{/if}{#if review.comments}<span class="n"><Icon name="comment" size={14} />{review.comments}</span>{/if}</span>
</button>

<style>
  .words { position: relative; display: block; min-height: 34px; }
  .hid { filter: blur(6px); opacity: 0.55; }
  .pill { position: absolute; inset: 0; margin: auto; width: fit-content; height: 28px; line-height: 28px; padding: 0 12px; border-radius: 999px; font-size: 13px; font-weight: 650; color: #fff; background: rgba(12, 9, 14, 0.72); }
  .tile { display: flex; flex-direction: column; gap: 12px; width: 100%; height: 100%; padding: 14px; border-radius: var(--radius-lg); text-align: left; }
  @media (hover: hover) { .tile:hover { background: var(--panel-hi); } }
  .tile:active { transform: scale(0.985); }
  .show { display: flex; align-items: center; gap: 16px; width: 100%; }
  /* As tall as a ticket of the same width. */
  .pic { flex: none; width: 25.4%; aspect-ratio: 2 / 3; border-radius: 7px; overflow: hidden; background: var(--panel-hi); }
  .txt { flex: 1; min-width: 0; display: grid; gap: 6px; justify-items: start; }
  .txt b { font-size: 18px; line-height: 1.2; display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
  .se { font-size: 15px; font-weight: 650; }
  .m { font-size: 13.5px; }
  .say { font-size: 15px; line-height: 1.45; overflow-wrap: anywhere; display: -webkit-box; -webkit-line-clamp: 3; line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
  .foot { display: flex; align-items: center; gap: 12px; margin-top: auto; font-size: 13px; }
  .n { display: inline-flex; align-items: center; gap: 5px; font-variant-numeric: tabular-nums; }
</style>
