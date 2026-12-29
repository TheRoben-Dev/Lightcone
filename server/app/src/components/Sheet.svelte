<script lang="ts">
  // A bottom sheet on phones, a centred card on wider screens. Drag down (or tap outside) to close.
  import type { Snippet } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { tv } from '../lib/tv';

  let { open, onclose, title, raw = false, wide = false, children }: { open: boolean; onclose: () => void; title?: string; /** The title is a film's or a person's own name: never translated. */ raw?: boolean; wide?: boolean; children: Snippet } = $props();
  let dy = $state(0);
  // Rendered at the end of <body>: a parent with a transform (the pages' rise-in animation) would
  // otherwise turn position: fixed into "fixed to that parent".
  function portal(node: HTMLElement) {
    document.body.appendChild(node);
    return { destroy: () => node.remove() };
  }
  let startY = 0;
  let dragging = $state(false);

  function down(e: PointerEvent) {
    startY = e.clientY;
    dragging = true;
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
  }
  function move(e: PointerEvent) {
    if (dragging) dy = Math.max(0, e.clientY - startY);
  }
  function up() {
    dragging = false;
    if (dy > 90) onclose();
    dy = 0;
  }
  // Pages are stacking contexts (view transitions): render at the body so the sheet is above the tab bar.
</script>

<!-- Escape closes the sheet, and only the sheet. TV mode has its own Back. -->
<svelte:window onkeydowncapture={(e) => { if (open && e.key === 'Escape' && !tv.on) { e.preventDefault(); e.stopImmediatePropagation(); onclose(); } }} />

{#if open}
  <div class="portal" use:portal>
  <div class="scrim" onclick={onclose} role="presentation"></div>
  <div
    class="sheet panel"
    class:card={app.size !== 'compact'}
    class:wide
    style="transform: translateY({dy}px); transition: {dragging ? 'none' : ''}"
    role="dialog"
    aria-label={title}
    data-raw={raw || undefined}
  >
    {#if app.size === 'compact'}
      <div class="grab" onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up} role="presentation"><span></span></div>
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
    background: rgba(0, 0, 0, 0.5);
    backdrop-filter: blur(6px);
    -webkit-backdrop-filter: blur(6px);
    z-index: 90;
    animation: fade 0.25s var(--ease);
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
    background: color-mix(in srgb, var(--panel) 92%, transparent);
    backdrop-filter: blur(24px) saturate(1.4);
    -webkit-backdrop-filter: blur(24px) saturate(1.4);
    animation: up 0.38s var(--ease);
    transition: transform 0.3s var(--ease);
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
    animation: pop 0.32s var(--ease);
  }
  .sheet.card.wide {
    width: min(640px, calc(100vw - 48px));
  }
  @keyframes up {
    from { transform: translateY(100%); }
  }
  @keyframes pop {
    from { opacity: 0; scale: 0.94; }
  }
  .grab {
    display: grid;
    place-items: center;
    height: 22px;
    touch-action: none;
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
