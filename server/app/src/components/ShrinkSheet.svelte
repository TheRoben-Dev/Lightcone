<script lang="ts">
  // How small, and your password: the last step before files are shrunk. One title, or several picked in Free up space.
  import { app } from '../lib/store.svelte';
  import { appear, fold } from '../lib/motion';
  import { shrink, type ShrinkSum, type ShrinkTitle, type Target } from '../lib/shrink.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  let { ids, open, onclose, onstart }: { /** Jellyfin's ids. */ ids: string[]; open: boolean; onclose: () => void; onstart?: () => void } = $props();
  const NAMES: [Target, string, string][] = [['same', 'Keep the resolution', 'A tighter picture format'], ['1080', 'Down to 1080p', 'Good on any TV'], ['720', 'Down to 720p', 'The smallest, softer on a big TV']];
  let titles = $state.raw<ShrinkTitle[] | null>(null);
  let target = $state<Target | null>(null);
  let seasons = $state<number[]>([]);
  let password = $state('');
  let trouble = $state('');
  let error = $state('');
  let busy = $state(false);

  $effect(() => {
    if (!open) return;
    titles = null;
    target = null;
    seasons = [];
    password = trouble = error = '';
    shrink.plan(ids.map((id) => ({ id }))).then((r) => (titles = r.titles), (e) => (trouble = (e as Error).message));
  });
  const one = $derived(titles?.length === 1 ? titles[0] : null);
  const parts = $derived.by((): ShrinkSum[] => {
    if (one?.seasons && seasons.length) return one.seasons.filter((s) => seasons.includes(s.season!));
    return (titles ?? []).map((t) => t.all);
  });
  const total = (f: (s: ShrinkSum) => number) => parts.reduce((n, s) => n + f(s), 0);
  const size = $derived(total((s) => s.size));
  const options = $derived(NAMES.map(([id, label, hint]) => ({ id, label, hint, size: total((s) => s.options[id].size), files: total((s) => s.options[id].files) })).filter((o, i, all) => !i || o.size !== all[0].size || !o.files && !all[0].files));   // nothing to scale down: the same choice twice
  const picked = $derived(options.find((o) => o.id === target && o.files));
  const reasons = $derived.by(() => {
    const m = new Map<string, number>();
    if (picked || options.every((o) => !o.files)) for (const s of parts) for (const l of s.options[target ?? 'same'].left) m.set(l.why, (m.get(l.why) ?? 0) + l.files);
    return [...m];
  });
  const pickSeason = (n: number) => (seasons = seasons.includes(n) ? seasons.filter((x) => x !== n) : [...seasons, n]);

  async function go(e: Event) {
    e.preventDefault();
    if (!picked) return;
    busy = true;
    error = '';
    try {
      await shrink.start(ids.map((id) => ({ id, seasons: one ? seasons : [] })), picked.id, password);
      app.notify('Added to the queue. Follow it in Settings, under Free up space.', 'good');
      onstart?.();
      onclose();
    } catch (err) {
      error = (err as Error).message;
    } finally {
      busy = false;
    }
  }
</script>

<Sheet {open} {onclose} title="Shrink" wide>
  <form class="box" onsubmit={go}>
    {#if trouble}<p in:appear class="dim">{trouble}</p>
    {:else if !titles}<p in:appear class="dim">Working out the sizes…</p>
    {:else if !titles.length}<p in:appear class="dim">This title isn’t on the server any more.</p>
    {:else}
      <p in:appear class="lead">{#if one}<b translate="no">{one.name}</b>{:else}<b>{titles.length} titles</b>{/if}<span class="dim">{fmtBytes(size)} now</span></p>
      {#if one?.seasons && one.seasons.length > 1}
        <div in:appear class="chips" role="group" aria-label="Seasons">
          <button type="button" class="chip" class:on={!seasons.length} aria-pressed={!seasons.length} onclick={() => (seasons = [])}>All seasons</button>
          {#each one.seasons as s (s.season)}<button type="button" class="chip" class:on={seasons.includes(s.season!)} aria-pressed={seasons.includes(s.season!)} onclick={() => pickSeason(s.season!)}>{s.season === 0 ? 'Specials' : s.season === -1 ? 'Other' : `Season ${s.season}`}</button>{/each}
        </div>
      {/if}
      <div in:appear class="opts" role="radiogroup" aria-label="How small">
        {#each options as o (o.id)}
          <button type="button" class="opt" class:on={target === o.id && o.files} role="radio" aria-checked={target === o.id && !!o.files} disabled={!o.files} onclick={() => (target = o.id)}>
            <span class="l"><b>{o.label}</b><span class="dim">{o.hint}</span></span>
            {#if o.files}<span class="r"><b>{`About ${fmtBytes(o.size)}`}</b><span class="dim">{`Frees ${fmtBytes(size - o.size)}`}</span></span>
            {:else}<span class="r dim">Nothing to gain</span>{/if}
          </button>
        {/each}
      </div>
      {#if reasons.length}
        <ul transition:fold class="notes dim">
          {#each reasons as [why, n] (why)}<li><span>{n === 1 ? '1 file stays as it is.' : `${n} files stay as they are.`}</span> <span>{why}</span></li>{/each}
        </ul>
      {/if}
      {#if picked}
        <ul transition:fold class="notes">
          <li>All languages, subtitles and chapters stay, and so does what everyone has watched.</li>
          {#if total((s) => s.sound)}<li>Lossless and very large sound becomes 5.1 at 640 kbit/s. Atmos is lost.</li>{/if}
          {#if total((s) => s.hdr)}<li>Dolby Vision becomes HDR10.</li>{/if}
          {#if total((s) => s.linked)}<li class="warn">Some of these files have a second name elsewhere on the drive, for example in a download folder. Shrinking them frees nothing until that one is deleted too.</li>{/if}
          <li class="warn">Each original is deleted once its smaller copy has passed the checks. It can’t be brought back.</li>
        </ul>
        <div transition:fold class="go">
          <input class="input" type="password" bind:value={password} placeholder="Your password" autocomplete="current-password" aria-label="Your password" />
          <button class="btn primary" disabled={busy || !password}><Icon name="shrink" size={18} />{busy ? 'Starting…' : 'Shrink'}</button>
        </div>
        {#if error}<p transition:fold class="err" role="alert">{error}</p>{/if}
      {/if}
    {/if}
  </form>
</Sheet>

<style>
  .box { min-height: 200px; display: flex; flex-direction: column; gap: 14px; padding: 0 2px 4px; }
  p { margin: 0; line-height: 1.45; }
  .lead { display: flex; flex-wrap: wrap; align-items: baseline; gap: 2px 10px; }
  .lead b { font-size: 17px; }
  .chips { display: flex; flex-wrap: wrap; gap: 8px; }
  .chip { min-height: 38px; padding: 0 14px; border-radius: 999px; background: var(--panel-hi); border: 1px solid var(--line); font-size: 14px; font-weight: 600; transition: background-color 0.2s, color 0.2s, transform 0.15s; }
  .chip:active { transform: scale(0.95); }
  .chip.on { background: var(--accent); color: var(--on-accent); border-color: transparent; }
  .opts { display: grid; gap: 8px; }
  .opt { display: flex; align-items: center; justify-content: space-between; gap: 14px; min-height: 64px; padding: 10px 16px; border-radius: var(--radius); background: var(--panel-hi); box-shadow: inset 0 0 0 1px var(--line); text-align: left; transition: background-color 0.2s, box-shadow 0.2s; }
  .opt.on { background: color-mix(in srgb, var(--accent) 16%, var(--panel-hi)); box-shadow: inset 0 0 0 2px var(--accent); }
  .opt:disabled { opacity: 0.55; }
  .l, .r { display: grid; gap: 2px; }
  .r { text-align: right; flex: none; }
  .opt .dim { font-size: 13px; }
  .notes { margin: 0; padding: 0 0 0 18px; display: grid; gap: 6px; font-size: 14px; line-height: 1.45; }
  .warn { font-weight: 600; }
  .go { display: flex; gap: 10px; }
  .go .input { flex: 1; min-width: 0; }
  .err { color: var(--bad); font-size: 14px; }
</style>
