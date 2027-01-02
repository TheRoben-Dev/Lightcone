<script lang="ts">
  // A pop-up beside its entry in the side menu (the one with data-pop), a sheet where there is no side menu with names.
  import type { Snippet } from 'svelte';
  import { app } from '../lib/store.svelte';
  import { tv } from '../lib/tv';
  import { growIn, shrinkOut, steady } from '../lib/motion';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  let { open, onclose, title, pop, menu = false, scroller, head, children }: { open: boolean; onclose: () => void; title: string; /** The data-pop of its entry. */ pop: string; /** A short menu: no header, right above its entry instead of beside the side menu (the icon rail too), and the arrow keys walk through it. */ menu?: boolean; /** What scrolls inside it, when that isn't the pop-up itself. */ scroller?: () => HTMLElement | null | undefined; /** Instead of the title. */ head?: Snippet; children: Snippet } = $props();
  const beside = $derived((app.size === 'regular' || (menu && app.size === 'medium')) && !tv.on);
  let panel = $state<HTMLElement>();
  /** Lined up with its entry, just above it. */
  const spot = $derived.by(() => {
    void app.width;
    const h = app.height, at = menu && open && beside ? document.querySelector(`[data-pop="${pop}"]`)?.getBoundingClientRect() : null;
    return at ? `left: ${at.left}px; bottom: ${h - at.top + 8}px; max-height: ${at.top - 20}px` : undefined;
  });
  $effect(() => {
    if (!open || !beside) return;
    const from = document.activeElement as HTMLElement | null;
    (menu ? panel?.querySelector<HTMLElement>('button') : panel)?.focus({ preventScroll: true });
    return () => { if (from?.isConnected && panel?.contains(document.activeElement)) from.focus({ preventScroll: true }); };
  });
  function keys(e: KeyboardEvent) {
    if (!open || !beside || !menu) return;
    const take = () => { e.preventDefault(); e.stopImmediatePropagation(); };
    if (e.key === 'Escape') { take(); return onclose(); }
    if (!panel?.contains(document.activeElement)) return;
    if (e.key === 'Tab') return onclose();
    const all = [...panel.querySelectorAll<HTMLElement>('button')], i = all.indexOf(document.activeElement as HTMLElement);
    const to = ({ ArrowDown: i + 1, ArrowUp: i < 0 ? -1 : i - 1, Home: 0, End: -1 } as Record<string, number>)[e.key];
    if (to === undefined) return;
    take();
    all.at(to % all.length)?.focus();
  }
  // The entry itself closes it with its own click, and a sheet opened from here lies over it.
  const outside = (e: PointerEvent) => {
    const t = e.target as Element | null;
    if (open && beside && panel && !panel.contains(t) && !t?.closest(`[data-pop="${pop}"], .portal`)) onclose();
  };
</script>

<svelte:window onpointerdowncapture={outside} onkeydowncapture={keys} onkeydown={(e) => { if (open && beside && e.key === 'Escape') onclose(); }} />

{#if open && beside}
  <div class="pop panel" class:menu style={spot} bind:this={panel} in:growIn|global={{ from: 0.94, duration: 260 }} out:shrinkOut={{ duration: 220 }} onintrostart={steady} onoutrostart={steady} role="dialog" aria-label={title} tabindex="-1">
    {#if !menu}<header>
      {#if head}{@render head()}{:else}<h3 class="label">{title}</h3>{/if}
      <button class="btn round ghost" onclick={onclose} aria-label="Close"><Icon name="x" size={18} /></button>
    </header>{/if}
    <div class="body">{@render children()}</div>
  </div>
{/if}
<Sheet open={open && !beside} {onclose} {title} {scroller} {head}>{@render children()}</Sheet>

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
  .menu { width: 250px; }
  .menu .body { padding: 8px; }
  header { display: flex; align-items: center; justify-content: space-between; padding: 10px 8px 4px 18px; }
  h3 { margin: 0; font-size: 18px; }
  .body { overflow-y: auto; overscroll-behavior: contain; padding: 4px 14px 14px; }
</style>
