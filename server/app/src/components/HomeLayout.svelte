<script lang="ts">
  // Which rows Home shows, and in what order.
  import { api } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import Icon from './Icon.svelte';

  let rows = $state<{ id: string; name: string; hidden: boolean }[]>([]);
  api.homeSections().then((r) => (rows = r)).catch((e) => app.notify(e.message, 'error'));
  function keep() {
    void app.save({ homeOrder: rows.map((r) => r.id), homeHidden: rows.filter((r) => r.hidden).map((r) => r.id) }).then(() => app.dirty++);
  }
  function move(i: number, by: number) {
    const to = i + by;
    if (to < 0 || to >= rows.length) return;
    const next = [...rows];
    [next[i], next[to]] = [next[to], next[i]];
    rows = next;
    sound.play('move');
    keep();
  }
  function toggle(i: number) {
    rows = rows.map((r, k) => (k === i ? { ...r, hidden: !r.hidden } : r));
    sound.play('toggle');
    keep();
  }
</script>

<div class="group panel">
  {#each rows as r, i (r.id)}
    <div class="hr" class:off={r.hidden}>
      <button class="n" role="switch" aria-checked={!r.hidden} onclick={() => toggle(i)}><Icon name={r.hidden ? 'plus' : 'check'} size={18} /><span>{r.name}</span></button>
      <button class="mv" disabled={i === 0} onclick={() => move(i, -1)} aria-label="Move up"><span class="up"><Icon name="down" size={18} /></span></button>
      <button class="mv" disabled={i === rows.length - 1} onclick={() => move(i, 1)} aria-label="Move down"><Icon name="down" size={18} /></button>
    </div>
  {/each}
</div>

<style>
  .hr { display: flex; align-items: center; padding-right: 8px; }
  .n { flex: 1; display: flex; align-items: center; gap: 14px; min-height: 52px; padding: 0 16px; font-size: 16px; font-weight: 500; text-align: left; }
  .n :global(svg) { color: var(--accent-text); }
  .off .n { opacity: 0.45; }
  .mv { width: 42px; height: 42px; display: grid; place-items: center; border-radius: var(--radius); }
  .mv:hover { background: var(--panel-hi); }
  .mv:disabled { opacity: 0.2; }
  .up { display: grid; transform: rotate(180deg); }
</style>
