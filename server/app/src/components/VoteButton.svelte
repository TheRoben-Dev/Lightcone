<script lang="ts">
  // One vote for a requested title. Tapping again takes it back.
  import type { MediaRequest } from '../lib/api';
  import { requests, votesOf } from '../lib/requests.svelte';
  import Icon from './Icon.svelte';

  let { r, small = false }: { r: MediaRequest; small?: boolean } = $props();
  let busy = false;
  async function flip() {
    if (busy) return;
    busy = true;
    await requests.vote(r.id, r.title, !r.mine);
    busy = false;
  }
</script>

<button class="vote" class:on={r.mine} class:small aria-pressed={r.mine} onclick={flip} aria-label={r.mine ? 'Take your vote back' : 'Vote for it'} title={r.mine ? 'Take your vote back' : 'Vote for it'}>
  <Icon name={r.mine ? 'check' : 'send'} size={small ? 16 : 18} stroke={2.4} /><span>{r.mine ? 'Voted' : 'Vote'}</span><b aria-label={votesOf(r.votes)}>{#key r.votes}<span>{r.votes}</span>{/key}</b>
</button>

<style>
  .vote { flex: none; display: inline-flex; align-items: center; justify-content: center; gap: 6px; min-width: 64px; min-height: 44px; padding: 0 13px; border-radius: 999px; background: var(--panel-hi); border: 1px solid var(--line); font-size: 15px; font-weight: 600; font-variant-numeric: tabular-nums; transition: background-color 0.2s, color 0.2s, border-color 0.2s, transform 0.15s; }
  .vote:active { transform: scale(0.93); }
  .vote.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .small { min-width: 56px; min-height: 38px; padding: 0 11px; font-size: 14px; }
  b { overflow: hidden; padding-left: 7px; border-left: 1px solid color-mix(in srgb, currentColor 30%, transparent); }
  b span { display: block; animation: up 0.26s var(--ease); }
  @keyframes up { from { transform: translateY(70%); opacity: 0; } }
  @media (prefers-reduced-motion: reduce) { b span { animation: none; } }
</style>
