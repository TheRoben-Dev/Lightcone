<script lang="ts">
  import { app } from '../lib/store.svelte';
</script>

{#if app.toast}
  {#key app.toast.id}
    <div class="toast panel {app.toast.kind}" class:undo={app.toast.undo} role="status"><span>{app.toast.text}</span>{#if app.toast.undo}<button onclick={() => { const u = app.toast?.undo; app.toast = null; u?.(); }}>Undo</button>{/if}</div>
  {/key}
{/if}

<style>
  .toast {
    position: fixed;
    left: 50%;
    bottom: calc(var(--tabbar) + 18px + var(--safe-bottom));
    translate: -50% 0;
    z-index: 120;
    padding: 12px 18px;
    max-width: min(520px, calc(100vw - 32px));
    font-size: 15px;
    font-weight: 500;
    background: color-mix(in srgb, var(--panel-hi) 88%, transparent);
    backdrop-filter: blur(18px);
    -webkit-backdrop-filter: blur(18px);
    box-shadow: 0 12px 40px rgba(0, 0, 0, 0.45);
    animation: toast 3.2s var(--ease) both;
  }
  .undo { display: flex; align-items: center; gap: 8px; padding: 4px 6px 4px 18px; width: max-content; animation-duration: 7s; }
  button { min-height: 44px; padding: 0 14px; color: var(--accent-text); font-weight: 700; border-radius: var(--radius); }
  .toast.error { border-left: 3px solid var(--bad); }
  .toast.good { border-left: 3px solid var(--good); }
  @keyframes toast {
    0% { opacity: 0; transform: translateY(16px) scale(0.96); }
    8%, 88% { opacity: 1; transform: none; }
    100% { opacity: 0; transform: translateY(8px); }
  }
</style>
