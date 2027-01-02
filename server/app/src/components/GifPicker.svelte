<script lang="ts">
  // GIFs to send: what people like now, or what you search for.
  import { appear } from '../lib/motion';
  import { gifs, type Found, type Gif } from '../lib/gifs.svelte';
  import Icon from './Icon.svelte';

  let { onpick, onclose }: { onpick: (g: Gif) => void; onclose: () => void } = $props();
  let q = $state('');
  let list = $state.raw<Found[]>([]);
  let why = $state('');
  let busy = $state(true);
  let more = false, page = 1, asked = '';
  let ask: AbortController | null = null;

  async function look(next = false) {
    if (next && (!more || busy)) return;
    ask?.abort();
    const mine = (ask = new AbortController());
    busy = true;
    why = '';
    if (!next) asked = q.trim();
    try {
      const got = await gifs.find(asked, next ? page + 1 : 1, mine.signal);
      page = next ? page + 1 : 1;
      const known = new Set(next ? list.map((g) => g.slug) : []);
      list = [...(next ? list : []), ...got.list.filter((g) => !known.has(g.slug))];
      more = got.more;
      if (!list.length) why = 'No GIFs found';
    } catch (e) {
      if ((e as Error).name === 'AbortError') return;
      if (!next) list = [];
      more = false;
      why = (e as Error).message;
    }
    if (ask === mine) busy = false;
  }
  // Every search counts against the key: wait until the typing pauses.
  let wait = 0;
  const typed = () => {
    clearTimeout(wait);
    wait = window.setTimeout(() => { if (q.trim() !== asked && q.trim().length !== 1) void look(); }, 500);
  };
  $effect(() => {
    void look();
    return () => { clearTimeout(wait); ask?.abort(); };
  });
  // Two columns, each next one where there is most room.
  const columns = $derived.by(() => {
    const cols: Found[][] = [[], []], high = [0, 0];
    for (const g of list) {
      const c = high[0] <= high[1] ? 0 : 1;
      cols[c].push(g);
      high[c] += g.small.h / g.small.w;
    }
    return cols;
  });
  function pick(g: Found) {
    gifs.sent(g, asked);
    onpick({ ...g.full, title: g.title });
  }
  const focus = (n: HTMLElement) => { if (matchMedia('(hover: hover)').matches) n.focus({ preventScroll: true }); };
</script>

<section in:appear aria-label="GIFs">
  <div class="top">
    <!-- KLIPY asks for these very words. -->
    <input use:focus bind:value={q} oninput={typed} onkeydown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); onclose(); } else if (e.key === 'Enter') { clearTimeout(wait); void look(); } }} type="search" enterkeyhint="search" placeholder="Search KLIPY" aria-label="Search KLIPY" autocomplete="off" maxlength="80" translate="no" />
    <button class="btn round ghost" onclick={onclose} aria-label="Close" title="Close"><Icon name="x" size={18} /></button>
  </div>
  <div class="all" class:busy onscroll={(e) => { const b = e.currentTarget; if (b.scrollHeight - b.scrollTop - b.clientHeight < 400) void look(true); }}>
    {#if why}<p in:appear class="dim" role="status">{why}</p>{/if}
    {#each columns as col, i (i)}
      <div class="col">
        {#each col as g (g.slug)}
          <button onclick={() => pick(g)} aria-label={g.title || 'GIF'} title={g.title} translate="no" style:aspect-ratio="{g.small.w} / {g.small.h}" style:background-image={g.blur.startsWith('data:image/') ? `url("${encodeURI(g.blur)}")` : ''}><img src={g.small.url} alt="" loading="lazy" referrerpolicy="no-referrer" /></button>
        {/each}
      </div>
    {/each}
  </div>
  <p class="by dim" translate="no">Powered by KLIPY</p>
</section>

<style>
  section { flex: 1; min-height: 0; display: flex; flex-direction: column; }
  .top { flex: none; display: flex; align-items: center; gap: 4px; padding: 10px 8px 8px 12px; }
  input { flex: 1; min-width: 0; height: 40px; padding: 0 15px; border-radius: min(20px, calc(var(--radius) * 2)); border: 1px solid transparent; background: var(--panel-hi); color: inherit; font: inherit; font-size: 16px; outline: none; transition: border-color 0.2s; }
  input:focus { border-color: var(--accent); }
  input::placeholder { color: var(--dim); }
  .all { flex: 1; min-height: 0; overflow-y: auto; overscroll-behavior: contain; display: flex; align-items: flex-start; gap: 6px; padding: 0 12px; transition: opacity 0.2s; }
  .all.busy { opacity: 0.6; }
  .all p { flex: none; width: 100%; margin: 18px 4px; text-align: center; font-size: 14px; }
  .all p ~ .col { display: none; }
  .col { flex: 1; min-width: 0; display: grid; gap: 6px; }
  .col button { display: block; width: 100%; padding: 0; border-radius: min(10px, var(--radius)); overflow: hidden; background: var(--panel-hi) center / cover; transition: filter 0.15s; }
  .col button:hover { filter: brightness(1.15); }
  img { display: block; width: 100%; height: 100%; object-fit: cover; }
  .by { flex: none; margin: 0; padding: 6px 14px 2px; font-size: 11.5px; text-align: right; }
</style>
