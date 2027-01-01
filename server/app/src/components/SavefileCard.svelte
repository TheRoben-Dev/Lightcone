<script lang="ts">
  // A word about Savefile, Roben's clip recorder: what it is, where to get it, and why it fits here.
  // Beside the Social feed as a card, on the Clips page as a strip. Hidden for good with one tap.
  import { app } from '../lib/store.svelte';
  import { copyText } from '../lib/clips.svelte';
  import { social, socialApi } from '../lib/social.svelte';
  import { fold } from '../lib/motion';
  import Icon from './Icon.svelte';

  let { strip = false }: { strip?: boolean } = $props();
  const url = 'https://github.com/TheRoben-Dev/Cnema-releases/releases/latest';
  const phone = /iP(hone|ad|od)|Android/.test(navigator.userAgent) || (navigator.maxTouchPoints > 1 && /Mac/.test(navigator.platform));
  async function copy() {
    app.notify((await copyText(url)) ? 'Link copied. Open it on your computer.' : url, 'good');
  }
  async function hide() {
    if (social.info) social.info = { ...social.info, savefile: false };
    try {
      await socialApi.saveMe({ savefile: false });
      app.notify('Hidden. You can connect Savefile under Settings › Game clips.');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

<section transition:fold class="sf" class:strip aria-label="Savefile">
  <img src="/icons/savefile.webp" alt="" width="52" height="52" />
  <div class="txt">
    <h2>Clip your games with Savefile</h2>
    <p>Records quietly while you play. Press a key and the last moments are saved, ready to trim and caption.</p>
    <p class="fit"><Icon name="link" size={16} /><span>Made to work with Lightcone: it sends your clips straight here in the background, with the right game and date.</span></p>
  </div>
  <div class="do">
    {#if phone}<button class="get" onclick={copy}><Icon name="link" size={17} />Copy link for your computer</button>
    {:else}<a class="get" href={url} target="_blank" rel="noopener"><Icon name="download" size={17} />Get Savefile</a>{/if}
    <button class="hide" onclick={hide}>Hide</button>
  </div>
  <p class="fine">Windows, macOS and Linux. Free, no account. By Roben, like Lightcone.</p>
</section>

<style>
  .sf { position: relative; display: grid; gap: 12px; padding: 16px; border-radius: var(--radius-lg); border: 1px solid #40346b; background: radial-gradient(120% 90% at 0 0, rgba(143, 107, 255, 0.2), transparent 60%), #17131f; color: #efeaf8; }
  img { border-radius: 13px; }
  h2 { margin: 0; font-size: 17px; font-weight: 750; line-height: 1.25; }
  p { margin: 6px 0 0; font-size: 14px; line-height: 1.45; color: #bdb4d2; }
  .fit { display: flex; gap: 8px; color: #d9d2ec; }
  .fit :global(svg) { flex: none; margin-top: 2px; color: #a68cff; }
  .do { display: flex; align-items: center; gap: 6px; }
  .get { display: inline-flex; align-items: center; justify-content: center; gap: 8px; min-height: 44px; padding: 0 16px; border-radius: var(--radius); background: #8f6bff; color: #120b26; font-weight: 700; font-size: 15px; white-space: nowrap; }
  .hide { min-height: 44px; padding: 0 12px; border-radius: var(--radius); font-size: 14.5px; font-weight: 600; color: #bdb4d2; }
  @media (hover: hover) { .get:hover { background: #a283ff; } .hide:hover { color: #fff; background: rgba(255, 255, 255, 0.07); } }
  .fine { margin: 0; font-size: 12.5px; }
  .strip { margin: 0 var(--gutter) 20px; }
  @media (min-width: 1000px) {
    .strip { grid-template-columns: auto minmax(0, 1fr) auto; align-items: center; column-gap: 18px; row-gap: 4px; }
    .strip .txt { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); column-gap: 26px; max-width: 980px; }
    .strip h2 { grid-column: 1 / -1; }
    .strip .do { grid-row: 1; grid-column: 3; flex-direction: row-reverse; }
    .strip .fine { grid-column: 2; }
  }
</style>
