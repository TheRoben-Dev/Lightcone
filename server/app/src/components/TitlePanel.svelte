<script lang="ts">
  // A title over the page it was opened from: a large window, or on phones a sheet that is pulled down to
  // close. It has its own address, so links and Back work, and the page behind it stays as it was.
  import { app } from '../lib/store.svelte';
  import { fadeIn, fadeOut, growIn, pullDown, sheetIn, sheetOut, shrinkOut } from '../lib/motion';
  import Item from '../pages/Item.svelte';
  import Icon from './Icon.svelte';

  const phone = $derived(app.size === 'compact');
  let last = '';
  /** Stays on the last title while the window closes. */
  const id = $derived(app.titled ? (last = app.route.params.id) : last);
  let panel = $state<HTMLElement>();
  let scroller = $state<HTMLElement>();
  const close = () => app.closeTitle();

  $effect(() => {
    if (!app.titled) return;
    const from = document.activeElement as HTMLElement | null;
    // The page behind can't be scrolled by accident. Its scrollbar keeps its room (app.css).
    document.documentElement.style.overflow = 'hidden';
    if (!from?.matches('input')) panel?.focus({ preventScroll: true });
    return () => {
      document.documentElement.style.overflow = '';
      // Not while it is on its way out of a page that is going too.
      requestAnimationFrame(() => { if (from?.isConnected && document.activeElement === document.body) from.focus({ preventScroll: true }); });
    };
  });

  /** Each title opens at its top, or where it was when it's come back to. */
  function place(node: HTMLElement) {
    app.titleY = () => scroller?.scrollTop ?? 0;
    const y = app.returningTitle;
    const box = node.parentElement!;
    box.scrollTop = y;
    if (!y) return;
    const grow = new ResizeObserver(() => { box.scrollTop = y; if (Math.abs(box.scrollTop - y) < 2) stop(); });
    const stop = () => { grow.disconnect(); clearTimeout(timer); box.removeEventListener('wheel', stop); box.removeEventListener('touchstart', stop); };
    const timer = setTimeout(stop, 3000);
    box.addEventListener('wheel', stop, { passive: true });
    box.addEventListener('touchstart', stop, { passive: true });
    grow.observe(node);
    return { destroy: stop };
  }

  function key(e: KeyboardEvent) {
    if (e.key !== 'Escape' || !app.titled || e.defaultPrevented) return;
    // Something is open on top of it, or its field takes the key.
    if (document.querySelector('[role=dialog]:not([data-title])') || (e.target as Element | null)?.closest?.('input, textarea')) return;
    close();
  }
  const enter = (n: HTMLElement) => (phone ? sheetIn(n) : growIn(n));
  const leave = (n: HTMLElement) => (phone ? sheetOut(n) : shrinkOut(n));
</script>

<svelte:window onkeydown={key} />

{#if app.titled}
  <div class="scrim" class:phone in:fadeIn out:fadeOut onclick={close} role="presentation"></div>
  <div
    class="title panel" class:phone data-title role="dialog" aria-label="Details" tabindex="-1"
    bind:this={panel} in:enter out:leave
    use:pullDown={{ close, scroller: () => scroller, on: phone }}
  >
    <div class="scroll" bind:this={scroller}>
      {#key id}
        <div use:place>
          <svelte:boundary onerror={(e) => console.error(e)}>
            <Item {id} />
            {#snippet failed(e)}
              <div class="broken">
                <p>This page couldn’t be shown.</p>
                <p class="dim" translate="no">{e instanceof Error ? e.message : String(e)}</p>
              </div>
            {/snippet}
          </svelte:boundary>
        </div>
      {/key}
    </div>
    {#if phone}<span class="grab" aria-hidden="true"></span>{/if}
    {#if app.titleDepth > 1}<button class="btn round at left" onclick={() => app.back()} aria-label="Back"><Icon name="back" size={20} /></button>{/if}
    <button class="btn round at right" onclick={close} aria-label="Close"><Icon name="x" size={20} /></button>
  </div>
{/if}

<style>
  /* Under the side menu, which stays usable; over the tab bar of phones. */
  .scrim { position: fixed; inset: 0; z-index: 44; background: rgba(0, 0, 0, 0.62); }
  .scrim.phone { z-index: 55; }
  .title {
    --gutter: 28px;
    position: fixed;
    z-index: 60;
    top: max(24px, var(--safe-top));
    bottom: max(24px, var(--safe-bottom));
    left: calc(var(--rail) + (100% - var(--rail)) / 2);
    width: min(1060px, calc(100% - var(--rail) - 96px));
    margin-left: calc(min(1060px, 100% - var(--rail) - 96px) / -2);
    overflow: hidden;
    background: color-mix(in srgb, var(--panel) 45%, var(--bg));
    border: max(1px, var(--hairline)) solid var(--line);
    border-radius: calc(var(--radius-lg) * 1.2);
    box-shadow: 0 40px 120px rgba(0, 0, 0, 0.7);
    outline: none;
    will-change: transform;
  }
  :global(.has-mini) .title:not(.phone) { bottom: 92px; }
  :global(.has-two) .title:not(.phone) { bottom: 162px; }
  .title.phone {
    --gutter: 18px;
    top: calc(10px + var(--safe-top));
    bottom: 0;
    left: 0;
    width: 100%;
    margin: 0;
    border-width: 1px 0 0;
    border-radius: calc(var(--radius-lg) * 1.2) calc(var(--radius-lg) * 1.2) 0 0;
    clip-path: none;
  }
  .scroll {
    position: relative;
    height: 100%;
    overflow: hidden auto;
    overscroll-behavior: contain;
    scrollbar-width: thin;
    scrollbar-color: var(--line) transparent;
    container-type: inline-size;
    isolation: isolate;
  }
  .scroll > div { --over: 60px; min-height: 100%; padding: var(--over) 0 calc(8px + var(--safe-bottom)); }
  :global(.has-mini) .phone .scroll > div { padding-bottom: calc(90px + var(--safe-bottom)); }
  :global(.has-two) .phone .scroll > div { padding-bottom: calc(160px + var(--safe-bottom)); }
  .at {
    position: absolute;
    top: 12px;
    z-index: 2;
    background: color-mix(in srgb, var(--bg) 82%, transparent);
    border-color: color-mix(in srgb, var(--line) 70%, transparent);
    box-shadow: none;
  }
  .left { left: 14px; }
  .right { right: 14px; }
  .grab { position: absolute; top: 7px; left: 50%; width: 38px; height: 5px; margin-left: -19px; border-radius: 3px; background: color-mix(in srgb, var(--text) 45%, transparent); }
  .broken { padding: 40px var(--gutter); }
</style>
