<script lang="ts">
  // Notifications as a pop-up: beside its entry in the side menu, a sheet where there is no side menu with names.
  import { app } from '../lib/store.svelte';
  import { tv } from '../lib/tv';
  import { growIn, shrinkOut, steady } from '../lib/motion';
  import Icon from './Icon.svelte';
  import NoticeTabs from './NoticeTabs.svelte';
  import Sheet from './Sheet.svelte';

  const beside = $derived(app.size === 'regular' && !tv.on);
  const close = () => (app.notices = false);
  let panel = $state<HTMLElement>();
  $effect(() => {
    if (!app.notices || !beside) return;
    const from = document.activeElement as HTMLElement | null;
    panel?.focus({ preventScroll: true });
    return () => { if (from?.isConnected && panel?.contains(document.activeElement)) from.focus({ preventScroll: true }); };
  });
  // The entry itself closes it with its own click.
  const outside = (e: PointerEvent) => {
    const t = e.target as Element | null;
    if (app.notices && beside && panel && !panel.contains(t) && !t?.closest('[data-notices]')) close();
  };
</script>

<svelte:window onpointerdowncapture={outside} onkeydown={(e) => { if (app.notices && beside && e.key === 'Escape') close(); }} />

{#if app.notices && beside}
  <div class="pop panel" bind:this={panel} in:growIn|global={{ from: 0.94, duration: 260 }} out:shrinkOut={{ duration: 220 }} onintrostart={steady} onoutrostart={steady} role="dialog" aria-label="Notifications" tabindex="-1">
    <header>
      <h3 class="label">Notifications</h3>
      <button class="btn round ghost" onclick={close} aria-label="Close"><Icon name="x" size={18} /></button>
    </header>
    <div class="body"><NoticeTabs /></div>
  </div>
{/if}
<Sheet open={app.notices && !beside} onclose={close} title="Notifications"><NoticeTabs /></Sheet>

<style>
  .pop {
    position: fixed;
    left: calc(242px + var(--safe-left)); /* beside the side menu, 232px wide with its gap (App) */
    bottom: max(12px, var(--safe-bottom));
    z-index: 80;
    width: min(460px, calc(100vw - 270px));
    max-height: min(760px, calc(100dvh - 36px));
    display: flex;
    flex-direction: column;
    border: 1px solid var(--line);
    border-radius: var(--radius-lg);
    box-shadow: 0 24px 70px rgba(0, 0, 0, 0.6);
    outline: none;
  }
  header { display: flex; align-items: center; justify-content: space-between; padding: 10px 8px 4px 18px; }
  h3 { margin: 0; font-size: 18px; }
  .body { overflow-y: auto; overscroll-behavior: contain; padding: 4px 14px 14px; }
</style>
