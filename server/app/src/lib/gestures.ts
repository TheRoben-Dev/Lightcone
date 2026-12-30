// Touch gestures: long press (the context menu) and the left-edge swipe back.

/** Svelte action: calls `fn` after a 450 ms press that didn't move; the following click is swallowed. */
export function longpress(node: HTMLElement, fn: (() => void) | undefined) {
  let handler = fn;
  let timer = 0;
  let x = 0, y = 0;
  let fired = false;
  const down = (e: PointerEvent) => {
    if (e.button !== 0 || !handler) return;
    fired = false;
    x = e.clientX;
    y = e.clientY;
    timer = window.setTimeout(() => {
      fired = true;
      node.classList.add('pressed-long');
      navigator.vibrate?.(8);
      handler?.();
      setTimeout(() => node.classList.remove('pressed-long'), 300);
    }, 450);
  };
  const move = (e: PointerEvent) => {
    if (timer && Math.hypot(e.clientX - x, e.clientY - y) > 10) cancel();
  };
  const cancel = () => {
    clearTimeout(timer);
    timer = 0;
  };
  const click = (e: MouseEvent) => {
    if (fired) {
      e.preventDefault();
      e.stopImmediatePropagation();
      fired = false;
    }
  };
  const ctx = (e: MouseEvent) => {
    if (!handler) return;
    e.preventDefault();
    if (!fired) handler();
  };
  node.addEventListener('pointerdown', down);
  node.addEventListener('pointermove', move);
  node.addEventListener('pointerup', cancel);
  node.addEventListener('pointercancel', cancel);
  node.addEventListener('pointerleave', cancel);
  node.addEventListener('click', click, true);
  node.addEventListener('contextmenu', ctx);
  return {
    update(f: (() => void) | undefined) {
      handler = f;
    },
    destroy() {
      cancel();
      node.removeEventListener('pointerdown', down);
      node.removeEventListener('pointermove', move);
      node.removeEventListener('pointerup', cancel);
      node.removeEventListener('pointercancel', cancel);
      node.removeEventListener('pointerleave', cancel);
      node.removeEventListener('click', click, true);
      node.removeEventListener('contextmenu', ctx);
    },
  };
}

/**
 * Swipe from the left edge to go back, like iOS. The page follows the finger and either springs back
 * or slides away. (Standalone web apps get no system back swipe, so Lightcone draws its own.)
 */
export function edgeSwipe(target: () => HTMLElement | null, onBack: () => void, enabled: () => boolean) {
  let startX = 0, startY = 0, dx = 0, tracking = false, decided = false;
  const start = (e: TouchEvent) => {
    if (!enabled() || e.touches.length !== 1) return;
    const t = e.touches[0];
    if (t.clientX > 24) return;
    startX = t.clientX;
    startY = t.clientY;
    dx = 0;
    tracking = true;
    decided = false;
  };
  const move = (e: TouchEvent) => {
    if (!tracking) return;
    const t = e.touches[0];
    const mx = t.clientX - startX, my = t.clientY - startY;
    if (!decided) {
      if (Math.abs(mx) < 8 && Math.abs(my) < 8) return;
      decided = true;
      if (Math.abs(my) > Math.abs(mx)) {
        tracking = false;
        return;
      }
    }
    e.preventDefault();
    dx = Math.max(0, mx);
    const el = target();
    if (el) {
      el.style.transition = 'none';
      el.style.transform = `translateX(${dx}px)`;
      el.style.boxShadow = '-20px 0 40px rgba(0,0,0,0.35)';
    }
  };
  const end = () => {
    if (!tracking) return;
    tracking = false;
    const el = target();
    const go = dx > window.innerWidth * 0.3;
    if (el) {
      el.style.transition = 'transform 0.28s cubic-bezier(0.22, 1, 0.36, 1)';
      el.style.transform = go ? `translateX(${window.innerWidth}px)` : '';
      const clear = () => {
        el.style.transition = '';
        el.style.transform = '';
        el.style.boxShadow = '';
      };
      if (!go) setTimeout(clear, 280);
      else
        setTimeout(() => {
          // The page stays off screen until the one under it is there, so it doesn't flash back.
          const done = () => {
            clearTimeout(late);
            window.removeEventListener('popstate', done);
            clear();
          };
          const late = setTimeout(done, 300);
          window.addEventListener('popstate', done);
          onBack();
        }, 220);
    }
  };
  window.addEventListener('touchstart', start, { passive: true });
  window.addEventListener('touchmove', move, { passive: false });
  window.addEventListener('touchend', end);
  window.addEventListener('touchcancel', end);
  return () => {
    window.removeEventListener('touchstart', start);
    window.removeEventListener('touchmove', move);
    window.removeEventListener('touchend', end);
    window.removeEventListener('touchcancel', end);
  };
}
