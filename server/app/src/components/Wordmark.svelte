<script lang="ts">
  // The Lightcone wordmark: lowercase, one colour, with a projector beam leaving the dot of the "i" and
  // rising over the letters. The "i" is a dotless one, so the dot is the lamp itself. Everything is sized
  // in em (set font-size on it), painted once and never animated. The beam takes no room in the layout.
  import { app } from '../lib/store.svelte';

  let { size = 20 }: { size?: number } = $props();
  const terminal = $derived(app.theme.id === 'terminal');
</script>

<span class="wm" role="img" aria-label="Lightcone" translate="no" style:font-size="{size}px">
  <span aria-hidden="true">{#if terminal}&gt;&nbsp;{/if}l<i class="lamp"></i>ıghtcone{#if terminal}_{/if}</span>
</span>

<style>
  /* The nine letters it needs, cut from Inter SemiBold (OFL, see public/fonts/Inter-OFL.txt), so the
     default themes don't fetch the whole font and the logo never swaps in late. */
  @font-face {
    font-family: 'LightconeMark';
    src: url('data:font/woff2;base64,d09GMgABAAAAAAW4AA8AAAAAC+gAAAVdAAQAQgAAAAAAAAAAAAAAAAAAAAAAAAAAGhYbgXYcKgZgP1NUQVRaAGQRCAqGEIUnATYCJAMoCxYABCAFiRwHIBtgCjOjNnNQekHxXySYh4bXrVGUQGt8O5MG0+VjwICto1FfJDnL9B3mQTy+U+9JcutAgYaEbsojAPpbEwALeg7Xk7PQ4AvAXaRQCvc/u7/8bsiTtvb3Y65OtIn27U08xIW8lAf8vWH/3jxx9/BqYin6daJoKCx0rnPElYRdpxJCRjfJfi8Rm5cgtrd/SQTwAgAKQXAhCOCmHLGYajXqOaRpXffqQo72SdvO5Oii9ulGDgyAH4IoM0F1bturG8H3vkhAAhjAf8AKG8FGEYsBWjGIAAIAAMjAKyXGH/4tbmUzLfVZKAyQ0yapd3qDBkINrbtzkAtFwe3qUy3OcqNVSsVigVXUXAUWiQB1la1qeR+WhuDDFq8/vEnT+k05QWspHHgiORz7qZoDCIBpZt0CMuFFEGw0EIkG8qG69+g9SEpB//Yd+oggHfu07CKVUAQQTgYEUFKaYEAQkGIqFtAolFSG8WjkkwizoRGHEmre1pq2dKAL3ekjhf10ZXtNt+r6l1lqiUUWmvs7wuujCOJHCCC4AYgEvMA3kO4AgPEQI9cgK65y5MqBEJrSmJShoSa066QfycjH9z2T7969G+0s+9Y996Q7dxhx965n8v3b9zNG39kuRWdBqIQ5Iz837Mv3C66LPSdZ7IvZqLtE3FuUbuFX3x+U3yMee8RdNvsrJxTcje5svIMx7tIejNcaWeDncQXZg00XJXd54hYnO9FDRjy442PHDyZYErBH3Ow+nzN6T54XFOndUqz+PmOU2rJtlPk+fXXS8oJD452RYY1/FdmUq8bO+mkKJvRvUXZNx/Zl14pJCYUapD2du/YS4J8Q1tQZPSxxRWHKFBt/TR0l27eO0F9mrWh3oPK0iY3uzG4ya2fYwKLNSk/r1dDn69+owrimgzrVnDmytq90YqaqlYK/FUoTN3LcqTp0PjjuXNVhfdLWftwgQ4XKHfI0Hjizx4DbKXLWdoaUbjnixoBBP/cdGPz/xuiRrYdXrptYMvigX507/tTnZnPmR/dtVH5h507llvWN9cX2Syy7rF37cgv7OUydNt1gxYS0BWbsnTGx95aWzQ6PP28t79F7eLvqncuW78WkZqYZqd7ewgpHX2+zfzoiaqfenGiW6abmNV9CFLdtUYUxefWthAEty6xt134rti0JCf0U05oO7YR41eT60+zK4CvLXEYsX6ps+IaIXBe2xLlzr9y8fE5qgOEnEMBQpf7MBlnzkHJ/bW0D8Krf+BnA+/i3A4lMrmHGWbcAjQJAYCEXrUqIgezH2bya3fYkqWU2EmcOfxksCTPvmKRSGc3b+54Tp24TiQBuSvBX2N4WJQqNGBcwAxQQ0jADFMFsAk0iBzYbECxKSOTmABMCcaQO2NiyDFxkknXSs9GeS/RCkGSRdxBMCW17UuPWFSJE8OpaUIxQ7UApUuk2UBpbD5GVXNoxlamMW884vipFdeJYdgZ9pTeGj67E5x7DDBN4JOSifrt+mWc2JSkwrOuyKJ3LsuVgV+eapFMgb4SQ6abgRHSwlzQIPy/Eq5p4L7RyX+0ZSkra3CKExfFb2OaJLrX1Wxev9/W9aGSLSFxJpR/KqZNjHyBwaU+91/cIamj0ITlrswoyEX0GBm1OBDKhfwrSll+qpJxBS3omqTldtt8Xc+YGKH/seNq5cPToHclZmaGACaUvZuoYpthEIQ8lGE1CxszjBe6RYwl/64WjEJbvV2UPvzLzbMXwxf0liy0548Oab+fKWYUIhvPyqQhDMV++R3KUM2celgm7DBIllnfx+Hb8cf7Se2RnOivyjZ6ijMKq34MznQZ7Q9t6zBDjF82KqoddgOS9W+EFAAAA') format('woff2');
    font-weight: 600;
  }
  .wm {
    /* The dot of each font's own "i", in em from the letter's left edge and the baseline. */
    --x: 0.131;
    --y: 0.693;
    --d: 0.15;
    --beam: 0.5;
    display: inline-block;
    position: relative;
    isolation: isolate;
    font-family: 'LightconeMark', Inter, system-ui, sans-serif;
    font-weight: 600;
    font-synthesis: none;
    line-height: 1.2;
    letter-spacing: 0.02em;
    text-transform: none;
    white-space: nowrap;
    color: var(--text);
  }
  /* Nothing wide or tall: it marks where the "i" starts on the baseline. */
  .lamp {
    display: inline-block;
    position: relative;
    width: 0;
    height: 0;
    letter-spacing: 0;
  }
  .lamp::before,
  .lamp::after {
    content: '';
    position: absolute;
    pointer-events: none;
  }
  .lamp::after {
    left: calc((var(--x) - var(--d) / 2) * 1em);
    bottom: calc((var(--y) - var(--d) / 2) * 1em);
    width: calc(var(--d) * 1em);
    height: calc(var(--d) * 1em);
    border-radius: 50%;
    background: currentColor;
    box-shadow: 0 0 0.14em rgba(var(--text-rgb), 0.45);
  }
  /* Only as big as the cone: the lamp is its bottom left corner. */
  .lamp::before {
    z-index: -1;
    left: calc(var(--x) * 1em);
    bottom: calc(var(--y) * 1em);
    width: 5em;
    height: 1.7em;
    background: conic-gradient(from 72deg at 0 100%, transparent 0, rgba(var(--text-rgb), var(--beam)) 5.5deg, rgba(var(--text-rgb), var(--beam)) 14deg, transparent 18deg);
    -webkit-mask: radial-gradient(circle 5em at 0 100%, #000, rgba(0, 0, 0, 0.5) 35%, rgba(0, 0, 0, 0.16) 70%, transparent);
    mask: radial-gradient(circle 5em at 0 100%, #000, rgba(0, 0, 0, 0.5) 35%, rgba(0, 0, 0, 0.16) 70%, transparent);
  }

  :global(html:is([data-theme='nightgrid'], [data-theme='terminal'])) .wm {
    font-family: var(--font);
    font-weight: 700;
    letter-spacing: 0;
    --x: 0.318;
    --y: 0.714;
    --d: 0.164;
  }
  :global(html:is([data-theme='brick'], [data-theme='pocket'])) .wm {
    font-family: var(--font);
    letter-spacing: 0.04em;
    --x: 0.12;
    --y: 0.574;
    --d: 0.122;
  }
  :global(html:is([data-theme='brick'], [data-theme='pocket'])) .lamp::after { border-radius: 0; }
  :global(html[data-theme='pocket']) .wm { --beam: 0.4; }
  :global(html[data-theme='polygon']) .wm {
    font-family: var(--font);
    --x: 0.132;
    --y: 0.634;
    --d: 0.14;
  }
  :global(html[data-theme='polygon']) .lamp::after { border-radius: 0; }
  :global(html[data-theme='dossier']) .wm {
    font-family: 'Instrument Serif', Georgia, serif;
    font-weight: 400;
    letter-spacing: 0;
    --x: 0.114;
    --y: 0.658;
    --d: 0.104;
  }
</style>
