<script lang="ts">
  // A bottom sheet on phones, a centred card on wider screens. Drag down (or tap outside) to close.
  import type { Snippet } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { tv } from '../lib/tv';
  import { fadeIn, fadeOut, growIn, pullDown, sheetIn, sheetOut, shrinkOut } from '../lib/motion';

  let { open, onclose, title, raw = false, wide = false, children }: { open: boolean; onclose: () => void; title?: string; /** The title is a film's or a person's own name: never translated. */ raw?: boolean; wide?: boolean; children: Snippet } = $props();
  const phone = $derived(app.size === 'compact');
  const enter = (n: HTMLElement) => (phone ? sheetIn(n) : growIn(n, { from: 0.92, duration: 280 }));
  const leave = (n: HTMLElement) => (phone ? sheetOut(n) : shrinkOut(n));
  // Rendered at the end of <body>: a parent with a transform (the pages' rise-in animation) would
  // otherwise turn position: fixed into "fixed to that parent".
  function portal(node: HTMLElement) {
    document.body.appendChild(node);
    return { destroy: () => node.remove() };
  }
</script>

<!-- Escape closes the sheet, and only the sheet. TV mode has its own Back. -->
<svelte:window onkeydowncapture={(e) => { if (open && e.key === 'Escape' && !tv.on) { e.preventDefault(); e.stopImmediatePropagation(); onclose(); } }} />

{#if open}
  <div class="portal" use:portal>
  <div class="scrim" in:fadeIn|global out:fadeOut onclick={onclose} role="presentation"></div>
  <div
    class="sheet panel"
    class:card={!phone}
    class:wide
    in:enter|global
    out:leave
    use:pullDown={{ close: onclose, on: phone }}
    role="dialog"
    aria-label={title}
    data-raw={raw || undefined}
  >
    {#if phone}
      <div class="grab" aria-hidden="true"><span></span></div>
    {/if}
    {#if title}<h3 class="label" translate={raw ? 'no' : undefined}>{title}</h3>{/if}
    {@render children()}
  </div>
</div>
{/if}

<style>
  .portal { display: contents; }
  .scrim {
    position: fixed;
    inset: 0;
    background: rgba(0, 0, 0, 0.62);
    z-index: 90;
  }
  .sheet {
    position: fixed;
    left: 0;
    right: 0;
    bottom: 0;
    z-index: 91;
    max-height: 85vh;
    overflow-y: auto;
    padding: 6px calc(16px + var(--safe-right)) calc(16px + var(--safe-bottom)) calc(16px + var(--safe-left));
    border-radius: var(--radius-lg) var(--radius-lg) 0 0;
    overscroll-behavior: contain;
    /* Solid, not blurred: a blur is drawn again with every frame it moves over. */
    background: var(--panel);
    will-change: transform;
  }
  .sheet.card {
    left: 50%;
    right: auto;
    bottom: auto;
    top: 50%;
    width: min(440px, calc(100vw - 48px));
    border-radius: var(--radius-lg);
    padding: 18px;
    translate: -50% -50%;
  }
  .sheet.card.wide {
    width: min(640px, calc(100vw - 48px));
  }
  .grab {
    display: grid;
    place-items: center;
    height: 22px;
  }
  .grab span {
    width: 38px;
    height: 5px;
    border-radius: 3px;
    background: var(--line);
  }
  h3 {
    margin: 4px 4px 12px;
    font-size: 17px;
  }
</style>
