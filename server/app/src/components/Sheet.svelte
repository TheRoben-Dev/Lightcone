<script lang="ts">
  // A bottom sheet on phones, a centred card on wider screens. Drag down (or tap outside) to close.
  import type { Snippet } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { tv } from '../lib/tv';
  import { fadeIn, fadeOut, grow, growIn, pullDown, sheetIn, sheetOut, shrinkOut, steady, still } from '../lib/motion';

  let { open, onclose, title, raw = false, wide = false, big = false, scroller, head, children }: { open: boolean; onclose: () => void; title?: string; /** The title is a film's or a person's own name: never translated. */ raw?: boolean; wide?: boolean; /** Room for artwork. */ big?: boolean; /** What scrolls inside it, when that isn't the sheet itself. */ scroller?: () => HTMLElement | null | undefined; /** Instead of the title, which then only names the sheet. */ head?: Snippet; children: Snippet } = $props();
  const phone = $derived(app.size === 'compact');
  const enter = (n: HTMLElement) => (phone ? sheetIn(n) : growIn(n, { from: 0.92, duration: 280 }));
  const leave = (n: HTMLElement) => (phone ? sheetOut(n) : shrinkOut(n));
  let leaving = false;
  // Rendered at the end of <body>: a parent with a transform (the pages' rise-in animation) would
  // otherwise turn position: fixed into "fixed to that parent".
  function portal(node: HTMLElement) {
    document.body.appendChild(node);
    return {
      destroy: () => {
        // Closed by taking the whole sheet away: a copy of it leaves the way it would have.
        const sheet = node.querySelector<HTMLElement>('.sheet');
        if (sheet && !leaving && !still()) {
          const copy = node.cloneNode(true) as HTMLElement;
          const [scrim, box] = [...copy.children] as HTMLElement[];
          box.removeAttribute('role');
          copy.inert = true;
          document.body.appendChild(copy);
          box.scrollTop = sheet.scrollTop;
          const o = { duration: 260, easing: 'ease-in-out', fill: 'forwards' } as const;
          scrim.animate([{ opacity: 1 }, { opacity: 0 }], o);
          box.animate(phone ? { transform: [getComputedStyle(sheet).transform, 'translateY(105%)'] } : { opacity: [1, 0], transform: ['scale(1)', 'scale(0.9)'] }, o).onfinish = () => copy.remove();
        }
        node.remove();
      },
    };
  }
</script>

<!-- Escape closes the sheet, and only the sheet. TV mode has its own Back. -->
<svelte:window onkeydowncapture={(e) => { if (open && e.key === 'Escape' && !tv.on) { e.preventDefault(); e.stopImmediatePropagation(); onclose(); } }} />

{#if open}
  <div class="portal" use:portal>
  <div class="scrim" in:fadeIn|global out:fadeOut onintrostart={steady} onoutrostart={steady} onclick={onclose} role="presentation"></div>
  <div
    class="sheet panel"
    class:card={!phone}
    class:wide
    class:big
    in:enter|global
    out:leave
    onoutrostart={(e) => { leaving = true; steady(e); }}
    onintrostart={(e) => { leaving = false; steady(e); }}
    use:pullDown={{ close: onclose, scroller, on: phone }}
    use:grow
    role="dialog"
    aria-label={title}
    data-raw={raw || undefined}
  >
    {#if phone}
      <div class="grab" aria-hidden="true"><span></span></div>
    {/if}
    {#if head}{@render head()}{:else if title}<h3 class="label" translate={raw ? 'no' : undefined}>{title}</h3>{/if}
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
  .sheet.card.big {
    width: min(860px, calc(100vw - 48px));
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
