<script lang="ts">
  // How long a poll is still open, counting down. At the end it asks the server for the result.
  import { notices } from '../lib/notices.svelte';
  import { locale } from '../lib/i18n.svelte';

  let { asked, ends }: { asked: string; ends: string } = $props();
  let now = $state(Date.now());
  const end = $derived(new Date(ends).getTime());
  const left = $derived(Math.max(0, end - now));
  const part = $derived(Math.min(1, left / Math.max(1, end - new Date(asked).getTime())));
  const s = $derived(Math.floor(left / 1000));
  const shown = $derived.by((): [number, string][] => {
    const d = Math.floor(s / 86400), h = Math.floor(s / 3600) % 24, m = Math.floor(s / 60) % 60;
    if (d) return [[d, d === 1 ? 'day' : 'days'], [h, h === 1 ? 'hour' : 'hours'], [m, 'min']];
    if (h) return [[h, h === 1 ? 'hour' : 'hours'], [m, 'min'], [s % 60, 'sec']];
    return [[m, 'min'], [s % 60, 'sec']];
  });
  $effect(() => {
    const tick = () => (now = Date.now());
    const timer = setInterval(tick, 1000);
    document.addEventListener('visibilitychange', tick);
    return () => { clearInterval(timer); document.removeEventListener('visibilitychange', tick); };
  });
  const over = $derived(left === 0);
  $effect(() => {
    if (!over) return;
    // This device's clock may be a little ahead of the server's.
    void notices.refresh(true);
    const again = setInterval(() => void notices.refresh(true), 5000);
    return () => clearInterval(again);
  });
</script>

<div class="timer" class:soon={left < 86_400_000} role="timer" aria-label={`Ends ${new Date(ends).toLocaleString(locale(), { dateStyle: 'medium', timeStyle: 'short' })}`}>
  <span class="dim cap">{over ? 'Counting the votes' : 'Time left to vote'}</span>
  {#if !over}<span class="parts">{#each shown as [n, unit], i (i)}<span class="part"><b>{i ? String(n).padStart(2, '0') : n}</b><span class="dim">{unit}</span></span>{/each}</span>{/if}
  <span class="track"><i style="transform: scaleX({part})"></i></span>
</div>

<style>
  .timer { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 2px 12px; margin-top: 12px; padding: 10px 12px 12px; border-radius: var(--radius); background: rgba(var(--text-rgb), 0.05); }
  .cap { font-size: 13px; font-weight: 600; }
  .parts { display: flex; gap: 12px; }
  .part { display: inline-flex; align-items: baseline; gap: 4px; font-size: 13px; }
  b { font-size: 21px; font-weight: 750; line-height: 1.2; font-variant-numeric: tabular-nums; }
  .soon b { color: var(--accent-text); }
  .track { flex-basis: 100%; height: 4px; margin-top: 6px; border-radius: 2px; background: rgba(var(--text-rgb), 0.1); overflow: hidden; }
  i { display: block; height: 100%; border-radius: 2px; background: var(--accent); transform-origin: left; transition: transform 1s linear; }
</style>
