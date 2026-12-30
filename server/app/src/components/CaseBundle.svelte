<script lang="ts">
  // The cover of a category (a genre, a decade, a director...): a few of its titles as DVD cases,
  // fanned out on the category's own colour. The first one stands in front. Drawn with plain
  // boxes and gradients, no blur or running animation, so a shelf of them stays cheap on a phone.
  let { covers }: { covers: string[] } = $props();
  // Back to front, so the front case paints last.
  const cases = $derived(covers.slice(0, 3).map((src, i) => ({ src, i })).reverse());
</script>

<div class="bundle" class:two={cases.length === 2} aria-hidden="true">
  {#each cases as c (c.i)}
    <span class="case c{c.i}">
      <img src={c.src} alt="" loading="lazy" decoding="async" onerror={(e) => ((e.currentTarget as HTMLImageElement).hidden = true)} />
    </span>
  {/each}
</div>

<style>
  .bundle {
    position: absolute;
    inset: 0;
    background:
      radial-gradient(90% 55% at 50% 42%, rgba(255, 240, 214, 0.2), transparent 100%),
      linear-gradient(to bottom, transparent 60%, rgba(0, 0, 0, 0.45)),
      var(--tile);
  }
  .case {
    position: absolute;
    left: 17%;
    top: 27%;
    width: 66%;
    aspect-ratio: 2 / 3;
    border-radius: 3px;
    /* The plastic: a dark shell, lit along the spine. */
    background: linear-gradient(to right, #0b0c0f 0, #3b3e46 2.5%, #17181c 5%, #1b1c21 100%);
    box-shadow: 0 0 0 0.5px rgba(255, 255, 255, 0.16), 0 5px 12px rgba(0, 0, 0, 0.55);
    transition: transform 0.35s var(--ease);
  }
  img {
    position: absolute;
    left: 6%;
    top: 1.6%;
    width: 91.6%;
    height: 96.8%;
    object-fit: cover;
    border-radius: 1px;
  }
  /* The sleeve's gloss and the shadow of the hinge. */
  .case::after {
    content: '';
    position: absolute;
    inset: 0;
    border-radius: inherit;
    background:
      linear-gradient(to right, transparent 6%, rgba(0, 0, 0, 0.4) 6.5%, rgba(255, 255, 255, 0.14) 9%, transparent 12%),
      linear-gradient(118deg, rgba(255, 255, 255, 0.2) 0, rgba(255, 255, 255, 0.05) 30%, transparent 30.5%);
  }
  .c1 { transform: translate(-18%, -18%) rotate(-7deg) scale(0.93); }
  .c2 { transform: translate(18%, -18%) rotate(7deg) scale(0.93); }
  .two .c0 { transform: translate(-9%, 1%) rotate(-3deg); }
  .two .c1 { transform: translate(14%, -17%) rotate(6deg) scale(0.95); }
  @media (hover: hover) {
    :global(.tile:hover) .c1 { transform: translate(-19%, -23%) rotate(-8deg) scale(0.93); }
    :global(.tile:hover) .c2 { transform: translate(19%, -23%) rotate(8deg) scale(0.93); }
    :global(.tile:hover) .two .c1 { transform: translate(15%, -22%) rotate(8deg) scale(0.95); }
  }
</style>
