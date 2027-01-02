<script lang="ts">
  // The picture of a category (a genre, a decade, a director...): a few of its titles as DVD cases
  // fanned out, the first one in front. No card behind them. A case is one flat box: slim,
  // rounded black plastic with the sleeve inside it. No 3D layers, blur or movement, so a shelf of them stays cheap on a phone.
  import Cover from './Cover.svelte';
  // `label`: a Japanese paper strip (an obi) round the front case, as anime releases have.
  // `single`: one case by itself, filling the width.
  let { covers, label, single = false }: { covers: string[]; label?: string; single?: boolean } = $props();
  // Back to front, so the front case paints last.
  const cases = $derived(covers.slice(0, 3).map((src, i) => ({ src, i })).reverse());
  let broken = $state<Record<string, boolean>>({});
</script>

<div class="bundle" class:single class:two={cases.length === 2} aria-hidden="true">
  {#each cases as c (c.i)}
    <span class="case c{c.i}">{#if c.src && !broken[c.src]}<Cover src={c.src} onerror={() => (broken[c.src] = true)} />{/if}{#if label && c.i === 0}<span class="obi"><b lang="ja" translate="no" class:long={label.length > 6}>{label}</b></span>{/if}</span>
  {/each}
</div>

<style>
  .bundle {
    position: relative;
    width: 100%;
    aspect-ratio: 100 / 103;
    container-type: inline-size;
  }
  .case {
    position: absolute;
    left: 20%;
    top: 17%;
    width: 60%;
    aspect-ratio: 135 / 190;
    border-radius: 2px 5px 5px 2px;
    background: linear-gradient(100deg, #2c2e34, #111216 30%, #1b1c21);
    box-shadow: 0 0 0 0.5px #000, 0 5px 12px rgba(0, 0, 0, 0.6);
  }
  .c1 { left: 6%; top: 5%; transform: rotate(-8deg); }
  .c2 { left: 34%; top: 5%; transform: rotate(8deg); }
  .two .c0 { left: 9%; transform: rotate(-3deg); }
  .two .c1 { left: 32%; transform: rotate(7deg); }
  .single { aspect-ratio: 135 / 190; }
  .single .c0 { left: 0; top: 0; width: 100%; }
  /* The sleeve, with the black frame of the case showing all round. */
  .case :global(.cover > img) {
    position: absolute;
    left: 5%;
    top: 2.4%;
    width: 92%;
    height: 95.2%;
    object-fit: cover;
    border-radius: 1px;
  }
  .obi {
    position: absolute;
    left: 0;
    top: 0;
    bottom: 0;
    width: 24%;
    display: flex;
    justify-content: center;
    padding-top: 9%;
    border-radius: 2px 0 0 2px;
    background: linear-gradient(#f3ede4 84%, #c8242f 84%);
    color: #17110f;
    box-shadow: 1px 0 3px rgba(0, 0, 0, 0.45);
  }
  .obi b {
    writing-mode: vertical-rl;
    font: 900 9.4cqw/1 'Zen Labels', 'Hiragino Kaku Gothic ProN', 'Yu Gothic', 'Noto Sans JP', sans-serif;
    letter-spacing: 0.06em;
    white-space: nowrap;
  }
  .obi b.long { font-size: 8cqw; letter-spacing: 0; }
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
