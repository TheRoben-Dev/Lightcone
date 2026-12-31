<script lang="ts">
  // Beside the feed on wide windows: games, what was said lately, the most liked and older clips.
  import { app } from '../lib/store.svelte';
  import { clipView as v, nameOf, NO_GAME, ago, type Clip } from '../lib/clips.svelte';
  import { flow, fold } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import Icon from './Icon.svelte';

  let { onsort }: { /** Pick from your own clips that have no game. */ onsort: () => void } = $props();
  const all = $derived(v.all ?? []);
  const faces = $derived.by(() => {
    const m = new Map<string, string>();
    for (const c of all) if (c.thumb && c.game && !m.has(c.game)) m.set(c.game, c.id);
    return m;
  });
  const games = $derived([...v.games].sort((a, b) => b.n - a.n || a.name.localeCompare(b.name)).slice(0, 5));
  const loose = $derived(all.filter((c) => c.mine && !c.game).length);
  const said = $derived(all.flatMap((c) => c.lately.map((x) => ({ x, c }))).sort((a, b) => b.x.at.localeCompare(a.x.at)).slice(0, 3));
  const liked = $derived(all.filter((c) => c.likes > 0).sort((a, b) => b.likes - a.likes || b.added.localeCompare(a.added)).slice(0, 3));
  /** A few from more than a month ago, others every day. */
  const day = new Date();
  const seed = day.getFullYear() * 400 + day.getMonth() * 31 + day.getDate();
  const before = new Date(day.getTime() - 30 * 864e5).toISOString();
  const old = $derived.by(() => {
    const from = all.filter((c) => c.captured < before && c.thumb);
    if (from.length < 6) return [];
    const at = (seed * 7919) % from.length, step = Math.max(1, Math.floor(from.length / 3));
    return [0, 1, 2].map((i) => from[(at + i * step) % from.length]);
  });
</script>

{#snippet row(c: Clip, note: 'likes' | 'date')}
  <button class="row" onclick={() => app.navigate(c.url)}>
    <span class="pic">{#if c.thumb}<img src="/api/clips/{c.id}/thumb" alt="" loading="lazy" />{:else}<Icon name="gamepad" size={18} />{/if}</span>
    <span class="txt">
      <span class="t" translate="no">{nameOf(c)}</span>
      <span class="dim s">{#if note === 'likes'}<Icon name="heart-fill" size={12} /><span class="num">{c.likes}</span><span translate="no">· {c.by.name}</span>{:else if c.named}<span>{ago(c.captured)}</span>{:else}<span translate="no">{c.by.name}</span>{/if}</span>
    </span>
  </button>
{/snippet}

<aside aria-label="More clips">
  {#if games.length || loose}
    <section class="panel">
      <h2 class="label">Games</h2>
      <div use:flow>
        {#each games as g (g.id)}
          <button class="row" onclick={() => (v.game = g.id)}>
            <span class="pic">{#if faces.get(g.id)}<img src="/api/clips/{faces.get(g.id)}/thumb" alt="" loading="lazy" />{:else}<Icon name="gamepad" size={18} />{/if}</span>
            <span class="txt t" translate="no">{g.name}</span><span class="dim num">{g.n}</span>
          </button>
        {/each}
      </div>
      {#if loose}
        <button transition:fold class="row add" onclick={() => { v.game = NO_GAME; onsort(); }}>
          <span class="pic"><Icon name="plus" size={18} /></span>
          <span class="txt"><span class="t">Add the game</span><span class="dim s">{loose === 1 ? '1 of your clips has none' : `${loose} of your clips have none`}</span></span>
        </button>
      {/if}
    </section>
  {/if}
  {#if said.length}
    <section transition:fold class="panel">
      <h2 class="label">Latest comments</h2>
      <div use:flow>
        {#each said as { x, c } (x.id)}
          <button class="row talk" onclick={() => app.navigate(c.url)}>
            <Avatar account={x.by as never} size={30} />
            <span class="txt"><span class="line" translate="no"><b>{x.by.name}</b> {x.text}</span><span class="dim s"><span>{ago(x.at)}</span><span translate="no" class="cut">· {nameOf(c)}</span></span></span>
          </button>
        {/each}
      </div>
    </section>
  {/if}
  {#if liked.length}
    <section transition:fold class="panel"><h2 class="label">Most liked</h2><div use:flow>{#each liked as c (c.id)}{@render row(c, 'likes')}{/each}</div></section>
  {/if}
  {#if old.length}
    <section class="panel"><h2 class="label">Looking back</h2>{#each old as c (c.id)}{@render row(c, 'date')}{/each}</section>
  {/if}
</aside>

<style>
  aside { position: sticky; top: calc(16px + var(--safe-top)); align-self: start; display: grid; grid-template-columns: minmax(0, 1fr); gap: 14px; max-height: calc(100dvh - 32px); overflow-y: auto; scrollbar-width: none; border-radius: var(--radius-lg); }
  section { padding: 14px 8px 8px; border-radius: var(--radius-lg); }
  h2 { margin: 0 8px 7px; font-size: 15.5px; font-weight: 700; }
  .row { display: flex; align-items: center; gap: 11px; width: 100%; min-height: 48px; padding: 5px 8px; border-radius: var(--radius); text-align: left; }
  @media (hover: hover) { .row:hover { background: rgba(var(--text-rgb), 0.07); } }
  .row:active { transform: scale(0.985); }
  .pic { flex: none; display: grid; place-items: center; width: 64px; height: 36px; border-radius: 6px; overflow: hidden; background: var(--panel-hi); color: var(--dim); }
  .pic img { width: 100%; height: 100%; object-fit: cover; }
  .txt { flex: 1; min-width: 0; display: grid; gap: 2px; }
  .t, .cut { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .t { font-size: 14.5px; font-weight: 600; }
  .txt.t { display: block; }
  .s { display: flex; align-items: center; gap: 5px; min-width: 0; font-size: 12.5px; white-space: nowrap; }
  .num { font-size: 13px; font-variant-numeric: tabular-nums; }
  .s .num { font-size: inherit; }
  .add .t { color: var(--accent-text); }
  .talk { align-items: flex-start; padding: 7px 8px; }
  .line { font-size: 14px; line-height: 1.38; display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; overflow-wrap: anywhere; }
</style>
