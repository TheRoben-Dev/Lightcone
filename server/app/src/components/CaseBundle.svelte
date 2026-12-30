<script lang="ts">
  // The picture of a category (a genre, a decade, a director...): a few of its titles as DVD cases
  // standing in a row, the first one in front. No card behind them. Each case is three flat faces
  // (cover, spine, top) sheared into place, so there are no 3D layers, blur or movement and a shelf
  // of them stays cheap on a phone. Proportions are a real keep case's: 135 x 190 x 15 mm.
  let { covers }: { covers: string[] } = $props();
  // Back to front, so the front case paints last.
  const cases = $derived(covers.slice(0, 3).map((src, i) => ({ src, i })).reverse());
  const hide = (e: Event) => ((e.currentTarget as HTMLImageElement).hidden = true);
</script>

<div class="bundle n{cases.length}" aria-hidden="true">
  {#each cases as c (c.i)}
    <div class="case c{c.i}">
      <span class="top"></span>
      <span class="spine"><img src={c.src} alt="" loading="lazy" decoding="async" onerror={hide} /></span>
      <span class="front"><img src={c.src} alt="" loading="lazy" decoding="async" onerror={hide} /></span>
    </div>
  {/each}
</div>

<style>
  .bundle {
    position: relative;
    width: 100%;
    aspect-ratio: 100 / 108;
  }
  .case {
    position: absolute;
    left: 8%;
    top: 25%;
    width: 56%;
    aspect-ratio: 135 / 190;
  }
  .c1 { left: 25%; top: 16.7%; }
  .c2 { left: 42%; top: 8.4%; }
  .n2 .c0 { left: 8%; top: 25%; }
  .n2 .c1 { left: 31%; top: 13.7%; }
  .front, .spine, .top { position: absolute; }
  .front {
    inset: 0;
    transform-origin: 0 0;
    transform: skewY(-5deg);
    background: #15161a;
    border-radius: 0 1.5px 1.5px 0;
    box-shadow: 0 0 0 0.5px rgba(0, 0, 0, 0.7), 5px 5px 12px rgba(0, 0, 0, 0.5);
  }
  .spine {
    right: 100%;
    top: 0;
    width: 12%;
    height: 100%;
    transform-origin: 100% 0;
    transform: skewY(28deg);
    background: #0d0e11;
    overflow: hidden;
  }
  .top {
    left: 0;
    bottom: 100%;
    width: 100%;
    height: 5%;
    transform-origin: 0 100%;
    /* Along the cover's top edge, and back along the spine's. */
    transform: matrix(1, -0.0875, 1.7, 0.904, 0, 0);
    background: linear-gradient(to top, #4a4d55, #2b2d33);
  }
  img {
    position: absolute;
    object-fit: cover;
  }
  /* The sleeve runs under clear plastic from the spine round to the cover, with the black shell
     showing along the open edges. */
  .front img { left: 0; top: 1.2%; width: 98%; height: 97.6%; }
  /* Just the poster's edge, carried round: a whole slice of it would repeat cut-off letters. */
  .spine img { left: 6%; top: 1.2%; width: 1600%; max-width: none; height: 97.6%; object-fit: fill; }
  .front::after, .spine::after { content: ''; position: absolute; inset: 0; }
  .front::after {
    background:
      linear-gradient(to right, rgba(255, 255, 255, 0.35) 0, rgba(255, 255, 255, 0.08) 1.5%, rgba(0, 0, 0, 0.28) 3.5%, transparent 6%),
      linear-gradient(105deg, rgba(255, 255, 255, 0.13), transparent 45%);
  }
  .spine::after { background: linear-gradient(to right, rgba(0, 0, 0, 0.7), rgba(0, 0, 0, 0.42)); }
</style>
