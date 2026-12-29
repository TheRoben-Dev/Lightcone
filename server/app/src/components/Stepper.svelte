<script lang="ts">
  // A setting that goes up and down in steps, with the value between the buttons.
  import Icon from './Icon.svelte';
  import { sound } from '../lib/sound';
  let { label, hint, value, step, min, max, format, onchange }: {
    label: string; hint?: string; value: number; step: number; min: number; max: number; format: (v: number) => string; onchange: (v: number) => void;
  } = $props();
  function go(by: number) {
    const v = Math.round(Math.min(max, Math.max(min, value + by)) * 100) / 100;
    if (v === value) return;
    sound.play('move');
    onchange(v);
  }
</script>

<div class="row">
  <span class="text">
    <span class="l">{label}</span>
    {#if hint}<span class="h dim">{hint}</span>{/if}
  </span>
  <span class="ctl">
    <button onclick={() => go(-step)} aria-label="Less"><Icon name="minus" size={18} /></button>
    <button class="v" onclick={() => onchange(0)} title="Reset">{format(value)}</button>
    <button onclick={() => go(step)} aria-label="More"><Icon name="plus" size={18} /></button>
  </span>
</div>

<style>
  .row { display: flex; align-items: center; justify-content: space-between; gap: 12px; min-height: 56px; padding: 10px 8px 10px 16px; }
  .text { display: flex; flex-direction: column; gap: 3px; }
  .l { font-size: 16px; font-weight: 500; }
  .h { font-size: 13px; line-height: 1.35; }
  .ctl { display: flex; align-items: center; flex: none; }
  .ctl button { width: 42px; height: 42px; display: grid; place-items: center; border-radius: var(--radius); }
  .ctl button:hover { background: var(--panel-hi); }
  .ctl .v { width: 76px; font-size: 15px; font-variant-numeric: tabular-nums; color: var(--accent-text); }
</style>
