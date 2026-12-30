<script lang="ts">
  // The picture of a category (a genre, a decade, a director...): a few of its titles as DVD cases
  // standing in a row, the first one in front. No card behind them. A case is one flat box: slim,
  // rounded black plastic with the sleeve inside it, its thickness drawn with solid shadows. No 3D
  // layers, blur or movement, so a shelf of them stays cheap on a phone.
  let { covers }: { covers: string[] } = $props();
  // Back to front, so the front case paints last.
  const cases = $derived(covers.slice(0, 3).map((src, i) => ({ src, i })).reverse());
  const hide = (e: Event) => ((e.currentTarget as HTMLImageElement).hidden = true);
</script>

<div class="bundle" aria-hidden="true">
  {#each cases as c (c.i)}
    <span class="case c{c.i}"><img src={c.src} alt="" loading="lazy" decoding="async" onerror={hide} /></span>
  {/each}
</div>

<style>
  .bundle {
    position: relative;
    width: 100%;
    aspect-ratio: 100 / 111;
  }
  .case {
    position: absolute;
    left: 3%;
    top: 22%;
    width: 59%;
    aspect-ratio: 135 / 190;
    transform: skewY(-2.5deg);
    border-radius: 2px 5px 5px 2px;
    background: linear-gradient(100deg, #2c2e34, #111216 30%, #1b1c21);
    /* The case's depth, back to the left, then the shadow it throws. */
    box-shadow:
      -1px -0.4px 0 #3a3c43,
      -2px -0.8px 0 #26282d,
      -3px -1.2px 0 #202126,
      -4px -1.6px 0 #17181b,
      5px 6px 12px rgba(0, 0, 0, 0.6);
  }
  .c1 { left: 21%; top: 12%; }
  .c2 { left: 39%; top: 1%; }
  /* The sleeve, with the black frame of the case showing all round. */
  img {
    position: absolute;
    left: 5%;
    top: 2.4%;
    width: 92%;
    height: 95.2%;
    object-fit: cover;
    border-radius: 1px;
  }
  /* Clear plastic over it: the hinge's groove, a soft gloss and a lit rim. */
  .case::after {
    content: '';
    position: absolute;
    inset: 0;
    border-radius: inherit;
    background:
      linear-gradient(90deg, transparent 3%, rgba(0, 0, 0, 0.55) 4.4%, rgba(255, 255, 255, 0.25) 5.4%, transparent 8%),
      linear-gradient(112deg, rgba(255, 255, 255, 0.24), rgba(255, 255, 255, 0.05) 32%, transparent 32.4%);
    box-shadow: inset 0 0 0 0.5px rgba(255, 255, 255, 0.28);
  }
</style>
