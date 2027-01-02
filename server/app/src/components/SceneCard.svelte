<script lang="ts">
  // A scene in a chat. It plays right there, and its name leads to the title.
  import { app, itemPath } from '../lib/store.svelte';
  import { messages } from '../lib/messages.svelte';
  import { sceneFrom, type SceneCard } from '../lib/social.svelte';
  import Icon from './Icon.svelte';
  import SceneStage from './SceneStage.svelte';

  let { scene }: { scene: SceneCard } = $props();
  const from = $derived(sceneFrom(scene));
</script>

<div class="card">
  <div class="media" style="aspect-ratio: {Math.min(2.4, Math.max(1, scene.width / scene.height || 16 / 9))}"><SceneStage {scene} /></div>
  <button disabled={!scene.page} onclick={() => { messages.close(); app.navigate(itemPath(scene.page!)); }}>
    <span class="t"><b translate="no">{scene.title}</b>{#if from}<span class="dim" translate="no">{from}</span>{/if}</span>
    {#if scene.page}<Icon name="forward" size={16} />{/if}
  </button>
</div>

<style>
  .card { width: 320px; max-width: 100%; border-radius: min(18px, calc(var(--radius) * 1.4)); overflow: hidden; background: rgba(var(--text-rgb), 0.05); border: 1px solid var(--line); }
  .media { position: relative; background: #000; }
  button { display: flex; align-items: center; gap: 10px; width: 100%; min-height: 48px; padding: 7px 12px; text-align: left; }
  @media (hover: hover) { button:not(:disabled):hover { background: rgba(var(--text-rgb), 0.06); } }
  .t { flex: 1; min-width: 0; display: grid; gap: 1px; font-size: 13px; }
  .t > * { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  b { font-size: 15px; font-weight: 650; }
</style>
