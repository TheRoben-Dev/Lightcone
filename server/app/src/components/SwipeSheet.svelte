<script lang="ts">
  // Swiping for something to watch together (lib/swipe.svelte.ts): a stack of covers, right for yes and left
  // for no. By finger, mouse, arrow keys, or the two buttons. Of the others you see how far they are.
  import type { TransitionConfig } from 'svelte/transition';
  import type { Item } from '../lib/api';
  import { swiping } from '../lib/swipe.svelte';
  import { app } from '../lib/store.svelte';
  import { live } from '../lib/live';
  import { tv } from '../lib/tv';
  import { tileColor } from '../lib/themes';
  import { appear, fold, growIn, still } from '../lib/motion';
  import Avatar from './Avatar.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  const s = $derived(swiping.s);
  const stack = $derived(swiping.left.slice(0, 3));
  const top = $derived<Item | undefined>(stack[0]);
  const late = $derived(swiping.others.filter((p) => !p.here));
  const unfinished = $derived(swiping.others.filter((p) => p.here && p.done < (s?.count ?? 0)));
  $effect(() => { if (swiping.open) return live.keepLooking(swiping.look, 2500); });

  let dx = $state(0), dy = $state(0), held = $state(false);
  /** Which way the card on top goes: also for the one that is leaving. */
  let way = 1;
  let from = { id: -1, x: 0, y: 0, lastX: 0, lastT: 0, speed: 0 };
  function go(yes: boolean) {
    if (!top || s?.match) return;
    way = yes ? 1 : -1;
    swiping.vote(top.id, yes);
    held = false;
    dx = dy = 0;
  }
  function down(e: PointerEvent) {
    if (e.button !== 0 || held) return;
    from = { id: e.pointerId, x: e.clientX, y: e.clientY, lastX: e.clientX, lastT: e.timeStamp, speed: 0 };
    held = true;
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
  }
  function move(e: PointerEvent) {
    if (!held || e.pointerId !== from.id) return;
    const dt = e.timeStamp - from.lastT;
    if (dt > 0) from.speed = 0.5 * from.speed + 0.5 * ((e.clientX - from.lastX) / dt);
    from.lastX = e.clientX;
    from.lastT = e.timeStamp;
    dx = e.clientX - from.x;
    dy = (e.clientY - from.y) * 0.35;
  }
  function up(e: PointerEvent) {
    if (!held || e.pointerId !== from.id) return;
    const fast = e.timeStamp - from.lastT < 80 && Math.abs(from.speed) > 0.45 && Math.sign(from.speed) === Math.sign(dx) && Math.abs(dx) > 24;
    if (e.type === 'pointerup' && (Math.abs(dx) > 95 || fast)) return go(dx > 0);
    held = false;
    dx = dy = 0;
  }
  function key(e: KeyboardEvent) {
    if (!swiping.open || tv.on || !top || s?.match || e.repeat || e.altKey || e.ctrlKey || e.metaKey) return;
    if (e.key === 'ArrowRight') go(true);
    else if (e.key === 'ArrowLeft') go(false);
    else if (e.key === 'Backspace') swiping.undo();
    else return;
    e.preventDefault();
  }
  /** Goes on the way it was thrown, from where it was let go. */
  function thrown(node: HTMLElement): TransitionConfig {
    const m = new DOMMatrix(getComputedStyle(node).transform), x = m.e, y = m.f, to = way * (node.offsetWidth + 140);
    if (still()) return { duration: 0 };
    return { duration: 300, css: (_, u) => { const k = 1 - (1 - u) * (1 - u); return `transform: translate(${x + (to - x) * k}px, ${y + 24 * k}px) rotate(${(x + (to - x) * k) * 0.05}deg); opacity: ${1 - u * u}; z-index: 9; pointer-events: none`; } };
  }
  const place = (i: number) => (i === 0 ? `translate(${dx}px, ${dy}px) rotate(${dx * 0.05}deg)` : `translateY(${i * 11}px) scale(${1 - i * 0.05})`);
  const facts = (i: Item) => [i.year, i.genres?.slice(0, 2).join(', '), i.durationText].filter(Boolean).join(' · ');
  const names = $derived(swiping.others.length === 1 ? swiping.others[0].who.name : '');
</script>

<svelte:window onkeydown={key} />

<Sheet open={swiping.open && !!s} onclose={() => (swiping.open = false)} title="Swipe to match" wide>
  {#if s}
    <div class="people">
      {#each s.people as p (p.who.id)}
        <span class="p" class:away={!p.here} in:appear>
          <Avatar account={p.who} size={30} />
          <span class="n"><span translate={p.who.id === s.me ? undefined : 'no'}>{p.who.id === s.me ? 'You' : p.who.name}</span><span class="dim c">{p.here ? `${Math.min(p.done, s.count)} of ${s.count}` : 'Invited'}</span></span>
        </span>
      {/each}
    </div>

    {#if s.match}
      {@const m = s.match}
      <section class="match" in:appear>
        <div class="beam" aria-hidden="true"></div>
        {#key m.id}<div class="art big" style="--tile: {tileColor(m.title, app.theme)}" in:growIn={{ from: 0.8, duration: 460 }}><span class="gen" translate="no">{m.title}</span>{#if m.poster}<Cover src={m.poster} />{/if}</div>{/key}
        <span class="kicker label">It’s a match</span>
        <h2 class="label" translate="no">{m.title}</h2>
        <p class="dim">{facts(m)}</p>
        <div class="buttons">
          <button class="btn primary" disabled={swiping.busy} onclick={() => swiping.watch()}><Icon name="people" size={18} />Watch it now</button>
          <button class="btn" disabled={swiping.busy} onclick={swiping.goOn}>Keep swiping</button>
        </div>
      </section>
    {:else}
      <div class="play" in:appear>
        <div class="deck">
          {#each stack as i, n (i.id)}
            <!-- svelte-ignore a11y_no_static_element_interactions -->
            <div class="art card" class:held={held && n === 0} style="--tile: {tileColor(i.title, app.theme)}; transform: {place(n)}; z-index: {3 - n}" inert={n > 0} out:thrown
              onpointerdown={n ? undefined : down} onpointermove={n ? undefined : move} onpointerup={n ? undefined : up} onpointercancel={n ? undefined : up} ondragstart={(e) => e.preventDefault()}>
              <span class="gen" translate="no">{i.title}</span>
              {#if i.poster}<Cover src={i.poster} />{/if}
              {#if n === 0}
                <span class="stamp yes" style="opacity: {Math.max(0, Math.min(1, dx / 90))}"><Icon name="heart-fill" size={30} /></span>
                <span class="stamp no" style="opacity: {Math.max(0, Math.min(1, -dx / 90))}"><Icon name="x" size={30} stroke={3} /></span>
              {/if}
            </div>
          {/each}
          {#if !top}<div class="end" in:appear><Icon name="film" size={34} /></div>{/if}
        </div>
        <div class="side">
          {#if top}
            {#key top.id}
              <div class="about" in:appear aria-live="polite">
                <h2 class="label" translate="no">{top.title}</h2>
                <p class="dim">{facts(top)}</p>
                {#if top.overview}<p class="ov" translate="no">{top.overview}</p>{/if}
              </div>
            {/key}
            <div class="choose">
              <button class="btn round no" onclick={() => go(false)} aria-label="Not this one" title="Not this one"><Icon name="x" size={26} stroke={2.6} /></button>
              <button class="btn round small" disabled={!swiping.last} onclick={() => swiping.undo()} aria-label="Take the last one back" title="Take the last one back"><Icon name="replay" size={19} /></button>
              <button class="btn round yes" onclick={() => go(true)} aria-label="I’d watch this" title="I’d watch this"><Icon name="heart-fill" size={26} /></button>
            </div>
          {:else}
            <div class="about" in:appear>
              <h2 class="label">{late.length || unfinished.length ? 'You’re through them all' : 'No match this time'}</h2>
              <p class="dim">{late.length || unfinished.length ? 'If the others like one of yours, it shows here at once.' : 'Nothing you all liked. Try some more covers?'}</p>
              <div class="buttons"><button class="btn primary" disabled={swiping.busy} onclick={swiping.more}>More covers</button><button class="btn" disabled={!swiping.last} onclick={() => swiping.undo()}><Icon name="replay" size={17} />Undo</button></div>
            </div>
          {/if}
        </div>
      </div>
    {/if}

    {#if !s.match}
      {#each late as p (p.who.id)}
        <p transition:fold class="late"><span class="dim">{`Waiting for ${p.who.name} to join`}</span>{#if s.people.length > 2}<button class="btn" disabled={swiping.busy} onclick={() => swiping.without(p.who.id)}>Go on without them</button>{/if}</p>
      {/each}
    {/if}
    <div class="foot"><span class="dim">{names ? `The first one you and ${names} both like wins.` : 'The first one you all like wins.'}</span><button class="btn ghost" onclick={() => swiping.leave()}>Leave</button></div>
  {/if}
</Sheet>

<style>
  .people { display: flex; flex-wrap: wrap; gap: 8px 18px; margin: 0 2px 16px; }
  .p { display: inline-flex; align-items: center; gap: 9px; transition: opacity 0.25s; }
  .p.away { opacity: 0.55; }
  .n { display: grid; font-size: 14.5px; font-weight: 600; line-height: 1.2; }
  .c { font-size: 12.5px; font-weight: 400; font-variant-numeric: tabular-nums; }

  .play { display: grid; grid-template-columns: 250px 1fr; gap: 30px; align-items: center; min-height: 408px; }
  .deck { position: relative; width: 250px; aspect-ratio: 2 / 3; margin-bottom: 24px; }
  .art { position: relative; overflow: hidden; border-radius: var(--radius-lg); background: var(--tile); border: var(--hairline) solid var(--line); box-shadow: 0 22px 44px -18px rgba(0, 0, 0, 0.85); }
  .art :global(.cover > img) { position: absolute; inset: 0; pointer-events: none; }
  .gen { position: absolute; inset: 0; display: flex; align-items: flex-end; padding: 18px; color: #fff; font-weight: 700; font-size: 22px; line-height: 1.12; background: radial-gradient(120% 90% at 20% 0%, color-mix(in srgb, var(--tile) 70%, white 18%), var(--tile) 55%, color-mix(in srgb, var(--tile) 70%, black) 100%); }
  .card { position: absolute; inset: 0; cursor: grab; touch-action: pan-y; user-select: none; -webkit-user-select: none; transition: transform 0.32s var(--ease); will-change: transform; transform-origin: 50% 100%; }
  .card.held { cursor: grabbing; transition: none; }
  .stamp { position: absolute; top: 16px; display: grid; place-items: center; width: 62px; height: 62px; border-radius: 50%; color: #fff; pointer-events: none; box-shadow: 0 8px 22px rgba(0, 0, 0, 0.45); }
  .stamp.yes { left: 16px; background: var(--accent); color: var(--on-accent); }
  .stamp.no { right: 16px; background: rgba(18, 16, 20, 0.9); }
  .end { position: absolute; inset: 0; display: grid; place-items: center; border: 1.5px dashed var(--line); border-radius: var(--radius-lg); color: var(--dim); }

  .side { min-width: 0; display: grid; gap: 22px; }
  .about { min-height: 168px; align-content: center; display: grid; gap: 8px; }
  h2 { margin: 0; font-size: 26px; line-height: 1.1; font-weight: 800; overflow-wrap: anywhere; }
  p { margin: 0; font-size: 14.5px; line-height: 1.45; }
  .ov { display: -webkit-box; -webkit-line-clamp: 4; line-clamp: 4; -webkit-box-orient: vertical; overflow: hidden; }
  .choose { display: flex; align-items: center; gap: 18px; }
  .choose .btn.no, .choose .btn.yes { width: 62px; height: 62px; padding: 0; }
  .choose .btn.small { width: 44px; height: 44px; padding: 0; }
  .choose .yes { background: var(--accent); color: var(--on-accent); }
  .buttons { display: flex; flex-wrap: wrap; gap: 10px; margin-top: 8px; }

  .late { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin-top: 10px; min-height: 44px; }
  .foot { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin-top: 10px; padding-top: 10px; border-top: 1px solid var(--line); font-size: 13.5px; }

  /* With a remote, one Right too many on the heart must not land on Leave: it sits right below the buttons. */
  :global(html.tv) .foot { justify-content: flex-start; padding-left: 280px; }
  :global(html.tv) .foot span { display: none; }

  .match { position: relative; isolation: isolate; display: grid; justify-items: center; align-content: center; gap: 6px; min-height: 408px; padding: 16px 0 10px; text-align: center; }
  .beam { position: absolute; z-index: -1; inset: -40px 0 0; background: radial-gradient(60% 75% at 50% 42%, color-mix(in srgb, var(--accent) 30%, transparent), transparent 72%); animation: glow 0.9s var(--ease) both; }
  @keyframes glow { from { opacity: 0; transform: scale(0.7); } }
  :global(.reduce-motion) .beam { animation: none; }
  .big { width: 178px; aspect-ratio: 2 / 3; margin-bottom: 14px; }
  .kicker { font-size: 13px; font-weight: 700; letter-spacing: 0.14em; text-transform: uppercase; color: var(--accent-text); }
  .match .buttons { justify-content: center; margin-top: 14px; }

  @media (max-width: 599.9px) {
    .play { grid-template-columns: 1fr; gap: 4px; justify-items: center; min-height: 0; }
    .deck { width: auto; height: min(33dvh, 340px); }
    .side { width: 100%; gap: 12px; }
    .about { min-height: 92px; align-content: start; text-align: center; gap: 4px; }
    h2 { font-size: 21px; }
    .ov { -webkit-line-clamp: 2; line-clamp: 2; font-size: 13.5px; }
    .choose, .about .buttons { justify-content: center; }
    .choose { gap: 26px; }
  }
</style>
