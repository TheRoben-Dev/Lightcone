/** Svelte action for the end of a growing list: calls `fn` whenever it comes within a few screens of view. */
export function whenNear(node: HTMLElement, fn: () => void) {
  let grow = fn;
  const io = new IntersectionObserver(
    (e) => {
      if (!e[e.length - 1].isIntersecting) return;
      grow();
      // Look again: when the new part doesn't push the end out of reach, no other call would come.
      io.unobserve(node);
      requestAnimationFrame(() => io.observe(node));
    },
    { rootMargin: '1800px' },
  );
  io.observe(node);
  return { update: (f: () => void) => { grow = f; }, destroy: () => io.disconnect() };
}
