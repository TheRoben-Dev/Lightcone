<script lang="ts">
  // A setting with a few values: a row that opens a small sheet of options.
  import Sheet from './Sheet.svelte';
  import Icon from './Icon.svelte';
  import { sound } from '../lib/sound';

  let { label, hint, value, options, onchange }: {
    label: string;
    hint?: string;
    value: string | number;
    options: { value: string | number; label: string }[];
    onchange: (v: any) => void;
  } = $props();
  let open = $state(false);
  const current = $derived(options.find((o) => o.value === value)?.label ?? String(value));
</script>

<button class="row" onclick={() => { sound.play('confirm'); open = true; }}>
  <span class="text">
    <span class="l">{label}</span>
    {#if hint}<span class="h dim">{hint}</span>{/if}
  </span>
  <span class="v dim">{current}<Icon name="forward" size={16} /></span>
</button>

<Sheet {open} onclose={() => (open = false)} title={label}>
  <div class="opts">
    {#each options as o}
      <button class="opt" class:on={o.value === value} onclick={() => { sound.play('toggle'); onchange(o.value); open = false; }}>
        <span>{o.label}</span>
        {#if o.value === value}<Icon name="check" size={18} />{/if}
      </button>
    {/each}
  </div>
</Sheet>

<style>
  .row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 16px;
    width: 100%;
    min-height: 56px;
    padding: 10px 16px;
    text-align: left;
  }
  .text { display: flex; flex-direction: column; gap: 3px; }
  .l { font-size: 16px; font-weight: 500; }
  .h { font-size: 13px; line-height: 1.35; }
  .v { display: flex; align-items: center; gap: 4px; font-size: 15px; white-space: nowrap; }
  .opts { display: flex; flex-direction: column; gap: 2px; }
  .opt {
    display: flex;
    justify-content: space-between;
    align-items: center;
    min-height: 50px;
    padding: 0 14px;
    border-radius: var(--radius);
    font-size: 16px;
    text-align: left;
  }
  .opt:active { background: var(--panel-hi); }
  .opt.on { color: var(--accent-text); font-weight: 600; }
</style>
