<script lang="ts">
  // One scene in the feed: a few seconds of a movie or an episode. It plays right here, and its name leads to the title.
  import { app, itemPath } from '../lib/store.svelte';
  import { sceneFrom, social, socialApi, talk as about, type Scene } from '../lib/social.svelte';
  import { tv } from '../lib/tv';
  import ClipComments from './ClipComments.svelte';
  import Covered from './Covered.svelte';
  import Icon from './Icon.svelte';
  import PostActs from './PostActs.svelte';
  import PostHead from './PostHead.svelte';
  import PostWords from './PostWords.svelte';
  import SceneStage from './SceneStage.svelte';
  import Sheet from './Sheet.svelte';

  let { scene, playing, wide, oncomments }: { scene: Scene; playing: boolean; /** Room for the comments beside it. */ wide: boolean; oncomments: () => void } = $props();
  let talk = $state<ReturnType<typeof ClipComments> | null>(null);
  let menu = $state(false);
  const may = $derived(!tv.on && (scene.mine || app.isAdmin));
  const shape = $derived(Math.min(2.4, Math.max(0.9, scene.width / scene.height || 16 / 9)));
  const from = $derived(sceneFrom(scene));

  async function pin() {
    menu = false;
    try {
      const { pinned } = await socialApi.pin('scene:' + scene.id, !scene.pinned);
      about.put({ ...scene, pinned });
      app.dirty++;
      app.notify(pinned ? 'On your top shelf' : 'Off your top shelf', 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  async function remove() {
    menu = false;
    if (!confirm(`Delete this scene from ${scene.title}? It also goes from the chats it was sent to.`)) return;
    try {
      await socialApi.unshare(scene.id);
      social.drop(scene.id);
      app.dirty++;
      app.notify('Scene deleted', 'good');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
</script>

{#snippet head()}
  <PostHead by={scene.by} at={scene.added}>
    {#snippet about()}<span>shared a scene</span>{/snippet}
    {#snippet end()}{#if may}<button class="btn ghost round" onclick={() => (menu = true)} aria-label="More" aria-haspopup="dialog"><Icon name="more" stroke={3} /></button>{/if}{/snippet}
  </PostHead>
{/snippet}

{#snippet words()}
  <button class="title" disabled={!scene.page} onclick={() => app.navigate(itemPath(scene.page!))}><span class="n"><b translate="no">{scene.title}</b>{#if from}<span class="dim" translate="no">{from}</span>{/if}</span>{#if scene.page}<Icon name="forward" size={17} />{/if}</button>
  {#if scene.text}<div class="text"><Covered review={scene}><p translate="no">{scene.text}</p></Covered></div>{/if}
{/snippet}

<article class="post panel" class:wide data-post={scene.id} data-clip={scene.id}>
  {#if !wide}{@render head()}{/if}
  <div class="media" style="aspect-ratio: {shape}"><SceneStage {scene} auto={playing} /></div>
  {#if wide}
    <div class="beside"><div class="hold">
      {@render head()}
      <ClipComments bind:this={talk} clip={scene} chat>
        {#snippet top()}<div class="about">{@render words()}</div>{/snippet}
        {#snippet foot()}<div class="foot"><PostActs of={scene} oncomments={() => talk?.focus()} /></div>{/snippet}
      </ClipComments>
    </div></div>
  {:else}
    <PostActs of={scene} {oncomments} />
    <div class="words">{@render words()}<PostWords of={scene} {oncomments} /></div>
  {/if}
</article>

<Sheet raw open={menu} onclose={() => (menu = false)} title={scene.title}>
  <div class="menu">
    {#if scene.mine}<button class="row" onclick={pin}><Icon name="pin" /><span>{scene.pinned ? 'Take it off your top shelf' : 'Pin to your top shelf'}</span></button>{/if}
    <button class="row bad" onclick={remove}><Icon name="trash" /><span>Delete the scene</span></button>
  </div>
</Sheet>

<style>
  .post { border-radius: var(--radius-lg); overflow: hidden; }
  .media { position: relative; width: 100%; max-height: 74vh; overflow: hidden; background: #000; }
  .words { padding: 0 15px 15px; }
  .title { display: flex; align-items: center; gap: 8px; max-width: 100%; min-height: 44px; text-align: left; }
  .n { min-width: 0; display: grid; gap: 1px; font-size: 13.5px; }
  .title b { font-size: 16.5px; font-weight: 700; line-height: 1.3; overflow-wrap: anywhere; }
  @media (hover: hover) { .title:not(:disabled):hover b { text-decoration: underline; text-underline-offset: 3px; } }
  .text { margin-top: 4px; }
  .text p { margin: 0; font-size: 15.5px; line-height: 1.45; white-space: pre-wrap; overflow-wrap: anywhere; display: -webkit-box; -webkit-line-clamp: 8; line-clamp: 8; -webkit-box-orient: vertical; overflow: hidden; }
  .wide { display: grid; grid-template-columns: minmax(0, 1fr) clamp(310px, 30%, 420px); }
  .wide .media { min-height: 400px; }
  .beside { position: relative; min-width: 0; }
  .hold { position: absolute; inset: 0; display: flex; flex-direction: column; }
  .about { padding: 0 15px 6px; }
  .foot { border-top: 1px solid color-mix(in srgb, var(--line) 70%, transparent); }
  .menu { display: grid; padding-bottom: 6px; }
  .row { display: flex; align-items: center; gap: 14px; min-height: 52px; padding: 0 10px; border-radius: var(--radius); font-size: 16px; text-align: left; }
  .bad { color: var(--bad); }
  @media (hover: hover) { .row:hover { background: rgba(var(--text-rgb), 0.06); } }
</style>
