<script lang="ts">
  // Everyone's clips as a feed. Only the post nearest the middle of the screen has a player at all, so a
  // long feed costs no more than its pictures.
  import { app } from '../lib/store.svelte';
  import { clipView as v, clipsApi, nameOf, type Clip } from '../lib/clips.svelte';
  import { flow, still } from '../lib/motion';
  import ClipComments from './ClipComments.svelte';
  import ClipSide from './ClipSide.svelte';
  import ClipPost from './ClipPost.svelte';
  import Sheet from './Sheet.svelte';

  let { clips, onsort }: { clips: Clip[]; onsort: () => void } = $props();
  // As wide as the page lets it be: first the comments move beside the clip, then a column joins the feed.
  let room = $state(app.width - (app.size === 'compact' ? 0 : app.size === 'medium' ? 100 : 290));
  const side = $derived(room >= 1230);
  const wide = $derived(room >= 800);
  let feed = $state<HTMLElement | null>(null);
  let current = $state('');
  let talk = $state('');
  const about = $derived(talk ? v.all?.find((c) => c.id === talk) ?? null : null);

  // ---- naming the game of a clip that has none
  let naming = $state<Clip | null>(null);
  let name = $state('');
  let busy = $state(false);
  async function setGame(e: Event) {
    e.preventDefault();
    if (!naming || !name.trim() || busy) return;
    busy = true;
    try {
      v.put(await clipsApi.edit(naming.id, { game: { name } }));
      naming = null;
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }

  let wait = 0;
  function look() {
    clearTimeout(wait);
    wait = window.setTimeout(() => {
      if (!feed || !v.autoplay || still() || document.hidden) return void (current = '');
      const mid = innerHeight * 0.48;
      let best = '', near = Infinity;
      for (const p of feed.querySelectorAll<HTMLElement>('[data-clip] .media')) {
        const b = p.getBoundingClientRect();
        if (b.bottom < innerHeight * 0.15 || b.top > innerHeight * 0.85) continue;
        const d = Math.abs((b.top + b.bottom) / 2 - mid);
        if (d < near) { near = d; best = p.closest<HTMLElement>('[data-clip]')!.dataset.clip!; }
      }
      current = best;
    }, 140);
  }
  $effect(() => {
    void clips.length;
    void v.autoplay;
    look();
    return () => clearTimeout(wait);
  });
</script>

<svelte:window onscroll={look} onresize={look} />
<svelte:document onvisibilitychange={look} />

<div class="page"><div bind:clientWidth={room}><div class="cols" class:wide class:side>
  <div class="feed" bind:this={feed} use:flow>
    {#each clips as c (c.id)}<ClipPost clip={c} {wide} playing={c.id === current && !talk && !app.switching} oncomments={() => (talk = c.id)} ongame={() => { name = ''; naming = c; }} />{/each}
  </div>
  {#if side}<ClipSide {onsort} />{/if}
</div></div></div>

<Sheet open={!!naming} onclose={() => (naming = null)} title="Which game is this?">
  {#if naming}
    <form class="name" onsubmit={setGame}>
      <p class="dim" translate="no">{nameOf(naming)}</p>
      <input class="input" maxlength="80" list="feed-games" aria-label="Game" placeholder="Game" bind:value={name} />
      <datalist id="feed-games">{#each v.games as g}<option value={g.name}></option>{/each}</datalist>
      <button class="btn primary" disabled={busy || !name.trim()}>Save</button>
    </form>
  {/if}
</Sheet>

<Sheet open={!!about} onclose={() => (talk = '')} title="Comments" wide>
  {#if about}<div class="talk"><ClipComments clip={about} /></div>{/if}
</Sheet>

<style>
  .page { padding: 4px var(--gutter) 30px; }
  .cols { max-width: 680px; margin: 0 auto; }
  .cols.wide { max-width: 1240px; }
  .cols.side { display: grid; grid-template-columns: minmax(0, 1fr) clamp(280px, 20%, 330px); gap: 20px; max-width: 1680px; }
  .feed { display: grid; gap: 18px; min-width: 0; }
  .name { display: grid; gap: 12px; }
  .name p { margin: 0; font-size: 14px; }
  .talk { min-height: 40vh; }
  @media (max-width: 599px) { .page { padding: 0 10px 24px; } .feed { gap: 14px; } .talk { min-height: 58vh; } }
</style>
