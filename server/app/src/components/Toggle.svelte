<script lang="ts">
  import { sound } from '../lib/sound';
  let { label, hint, checked, onchange }: { label: string; hint?: string; checked: boolean; onchange: (v: boolean) => void } = $props();
</script>

<button class="row" role="switch" aria-checked={checked} onclick={() => { sound.play('toggle'); onchange(!checked); }}>
  <span class="text">
    <span class="l">{label}</span>
    {#if hint}<span class="h dim">{hint}</span>{/if}
  </span>
  <span class="sw" class:on={checked}><span class="knob"></span></span>
</button>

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
  .sw {
    flex: none;
    width: 51px;
    height: 31px;
    border-radius: 16px;
    background: var(--line);
    position: relative;
    transition: background-color 0.25s var(--ease);
  }
  .sw.on { background: var(--accent); }
  .knob {
    position: absolute;
    top: 2px;
    left: 2px;
    width: 27px;
    height: 27px;
    border-radius: 50%;
    background: #fff;
    box-shadow: 0 2px 6px rgba(0, 0, 0, 0.3);
    transition: transform 0.3s var(--ease);
  }
  .sw.on .knob { transform: translateX(20px); background: var(--on-accent); }
  :global(html[data-chamfer='1']) .sw,
  :global(html[data-theme='brick']) .sw,
  :global(html[data-theme='pocket']) .sw { border-radius: 2px; }
  :global(html[data-chamfer='1']) .knob,
  :global(html[data-theme='brick']) .knob,
  :global(html[data-theme='pocket']) .knob { border-radius: 1px; }
</style>
