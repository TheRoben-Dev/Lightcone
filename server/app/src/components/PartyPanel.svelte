<script lang="ts">
  // Beside the film in a watch party: who is here, and the chat.
  import { tick, untrack } from 'svelte';
  import { room } from '../lib/party.svelte';
  import { app } from '../lib/store.svelte';
  import { fit } from '../lib/actions';
  import { appear, flow, fold } from '../lib/motion';
  import { tv } from '../lib/tv';
  import { gifs, type Gif } from '../lib/gifs.svelte';
  import type { Throw } from '../lib/houseArt';
  import GifPicker from './GifPicker.svelte';
  import HouseArt from './HouseArt.svelte';
  import HouseRow from './HouseRow.svelte';
  import Avatar from './Avatar.svelte';
  import Icon from './Icon.svelte';
  import PartySheet from './PartySheet.svelte';
  import Sheet from './Sheet.svelte';
  import Toggle from './Toggle.svelte';

  let { onleave, waits = [], lobby = false }: { onleave: () => void; /** Said here when there's no room over the film. */ waits?: string[]; lobby?: boolean } = $props();
  const p = $derived(room.p);
  let box = $state<HTMLElement>();
  let text = $state('');
  let busy = $state(false);
  let inviting = $state(false);
  let more = $state(false);
  let field = $state<HTMLTextAreaElement>();

  // The newest line stays in view, unless someone is reading further up.
  let end = true;
  $effect(() => {
    void room.lines;
    void p?.marks;
    void picking;
    untrack(() => { if (end) void tick().then(() => { if (box) box.scrollTop = box.scrollHeight; }); });
  });
  // A phone's keyboard lies over the page: end above it.
  let under = $state(0);
  $effect(() => {
    const v = window.visualViewport;
    if (!v) return;
    const set = () => (under = Math.max(0, Math.round(window.innerHeight - v.height - v.offsetTop)));
    v.addEventListener('resize', set);
    v.addEventListener('scroll', set);
    return () => { v.removeEventListener('resize', set); v.removeEventListener('scroll', set); };
  });

  async function send(e: Event) {
    e.preventDefault();
    const words = text.trim();
    if (!words || busy) return;
    busy = true;
    try {
      end = true;
      await room.say(words);
      text = '';
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
      field?.focus({ preventScroll: true });
    }
  }
  let picking = $state(false);
  void gifs.load();
  async function sendGif(g: Gif) {
    picking = false;
    try {
      end = true;
      await room.say('', g);
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }
  // The line that is getting a reaction.
  let marking = $state(0);
  const marks = (seq: number) => p?.marks.filter((m) => m.seq === seq) ?? [];
  async function mark(seq: number, kind: Throw) {
    marking = 0;
    try {
      await room.mark(seq, kind, !marks(seq).some((m) => m.kind === kind && m.who.includes(p!.me)));
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }
  const key = (e: KeyboardEvent) => { if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) void send(e); };
  const what = { joined: 'joined', left: 'left', next: 'went on to the next episode' };
  const doing = (m: NonNullable<typeof p>['members'][number]) => (!m.here ? 'Away' : p?.waiting.includes(m.who.id) ? 'Loading' : !p?.started ? (m.ready ? 'Ready' : 'Loading') : '');
</script>

{#if p}
  <aside style:bottom="{under}px" aria-label="Watch party">
    <header>
      <h3 class="label">Watch party</h3>
      <button class="btn round ghost" onclick={() => (inviting = true)} aria-label="Invite people" title="Invite people"><Icon name="plus" size={20} /></button>
      <button class="btn round ghost" onclick={() => (more = true)} aria-label="Party options" title="Party options"><Icon name="more" size={20} stroke={3} /></button>
      <button class="btn round ghost" onclick={() => room.show(false)} aria-label="Close" title="Close"><Icon name="x" size={18} /></button>
    </header>
    <div class="who" use:flow>
      {#each p.members as m (m.who.id)}
        <span class="m" class:away={!m.here}>
          <Avatar account={m.who} size={34} />
          <span class="n"><b translate="no">{m.who.name}</b>{#if doing(m)}<span in:appear class="dim">{doing(m)}</span>{:else if m.who.id === p.host}<span in:appear class="dim">Host</span>{/if}</span>
        </span>
      {/each}
      {#each p.invited as i (i.id)}
        <span class="m away"><Avatar account={i} size={34} /><span class="n"><b translate="no">{i.name}</b><span class="dim">Invited</span></span></span>
      {/each}
    </div>
    {#if waits.length}<p transition:fold class="now" role="status">Waiting for <b translate="no">{waits.join(', ')}</b></p>
    {:else if lobby}<p transition:fold class="now" role="status">Press play when everyone is here</p>{/if}
    {#if picking}<GifPicker onpick={sendGif} onclose={() => (picking = false)} />{/if}
    <div class="log" class:away={picking} bind:this={box} role="log" aria-label="Party chat" onscroll={() => { if (box) end = box.scrollHeight - box.scrollTop - box.clientHeight < 60; }}>
      {#each room.lines as l, i (l.seq)}
        {#if l.event}<p class="ev dim"><span translate="no">{l.who.name}</span> <span>{what[l.event]}</span></p>
        {:else}
          <div class="line">
            {#if room.lines[i - 1]?.who.id !== l.who.id || room.lines[i - 1]?.event}<b class:mine={l.mine} translate="no">{l.who.name}</b>{/if}
            <div class="said">
              {#if l.gif}<img class="gif" src={l.gif.url} width={l.gif.w} height={l.gif.h} alt={l.gif.title ?? 'GIF'} referrerpolicy="no-referrer" />
              {:else}<p translate="no">{l.text}</p>{/if}
              <button class="add" class:on={marking === l.seq} onclick={() => (marking = marking === l.seq ? 0 : l.seq)} aria-label="React" title="React" aria-expanded={marking === l.seq}><Icon name="react" size={17} /></button>
            </div>
            {#if marking === l.seq}<div transition:fold><HouseRow small onpick={(k) => mark(l.seq, k)} /></div>{/if}
            {#if marks(l.seq).length}
              <div class="marks" transition:fold>
                {#each marks(l.seq) as m (m.kind)}
                  <button class="mark" class:on={m.who.includes(p.me)} onclick={() => mark(l.seq, m.kind)} title={m.who.map((w) => room.nameOf(w)).filter(Boolean).join(', ')} translate="no"><HouseArt kind={m.kind} size={19} />{#if m.who.length > 1}{m.who.length}{/if}</button>
                {/each}
              </div>
            {/if}
          </div>
        {/if}
      {/each}
    </div>
    {#if !picking}<div class="throws" transition:fold><HouseRow onpick={(k) => room.throw(k)} /></div>{/if}
    <form onsubmit={send}>
      <textarea bind:this={field} bind:value={text} use:fit={text} rows="1" maxlength="500" placeholder="Say something" aria-label="Say something" onkeydown={key}></textarea>
      {#if gifs.key && !text.trim()}<button type="button" transition:fold class="gifb" class:on={picking} onclick={() => (picking = !picking)} aria-expanded={picking} aria-label="GIFs" translate="no">GIF</button>{/if}
      {#if text.trim()}<button transition:fold class="send" disabled={busy} aria-label="Send" title="Send"><Icon name="send" size={17} /></button>{/if}
    </form>
  </aside>

  {#if inviting}<PartySheet more onclose={() => (inviting = false)} />{/if}
  <Sheet open={more} onclose={() => (more = false)} title="Watch party">
    {#if p.mine}
      <div class="group panel"><Toggle label="Only I control the film" hint="Others can’t play, pause or skip." checked={p.hostOnly} onchange={(v) => room.act('control', { hostOnly: v })} /></div>
    {:else if p.hostOnly}<p class="dim hint">Only {room.host?.name ?? 'the host'} controls this party.</p>{/if}
    <div class="group panel airs"><Toggle label="Show reactions over the film" hint="Popcorn, tomatoes and the rest. Only on this device." checked={room.air} onchange={(v) => room.showAir(v)} /></div>
    <div class="acts">
      <button class="btn" onclick={() => { more = false; onleave(); }}><Icon name="signout" size={18} />Leave the party</button>
      {#if p.mine && p.members.length > 1}<button class="btn" onclick={async () => { more = false; await room.finish(); onleave(); }}><Icon name="x" size={18} />End it for everyone</button>{/if}
    </div>
  </Sheet>
{/if}

<style>
  aside { position: fixed; z-index: 81; top: 0; right: 0; bottom: 0; width: var(--party); display: flex; flex-direction: column; background: var(--panel); border-left: 1px solid var(--line); padding: var(--safe-top) var(--safe-right) var(--safe-bottom) 0; animation: fade 0.25s ease-out; }
  :global(.party-under) aside { top: var(--stage); left: 0; width: auto; border-left: 0; padding: 0 var(--safe-right) var(--safe-bottom) var(--safe-left); }
  header { flex: none; display: flex; align-items: center; padding: 8px 8px 4px 16px; }
  h3 { flex: 1; margin: 0; font-size: 16.5px; }
  .who { flex: none; display: flex; flex-wrap: wrap; gap: 8px 16px; max-height: 30%; overflow-y: auto; padding: 4px 16px 12px; border-bottom: 1px solid var(--line); }
  .m { display: flex; align-items: center; gap: 9px; min-width: 0; transition: opacity 0.3s; }
  .away { opacity: 0.5; }
  .n { display: grid; min-width: 0; font-size: 14px; line-height: 1.25; }
  .n b { font-weight: 600; max-width: 14ch; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .n .dim { font-size: 12.5px; }
  .now { flex: none; margin: 0; padding: 9px 16px; font-size: 14px; border-bottom: 1px solid var(--line); }
  .log { flex: 1; min-height: 0; overflow-y: auto; overscroll-behavior: contain; display: flex; flex-direction: column; gap: 4px; padding: 10px 16px; }
  .log > :global(:first-child) { margin-top: auto; }
  .log p { margin: 0; }
  .ev { font-size: 13px; padding: 3px 0; }
  .line b { display: block; margin-top: 6px; font-size: 13px; font-weight: 650; color: var(--dim); }
  .line b.mine { color: var(--accent-text); }
  .line p { font-size: 15px; line-height: 1.4; white-space: pre-wrap; overflow-wrap: anywhere; user-select: text; -webkit-user-select: text; }
  .log.away { display: none; }
  .said { position: relative; display: flex; align-items: flex-start; gap: 6px; }
  .said p { min-width: 0; }
  .gif { display: block; width: auto; height: auto; max-width: calc(100% - 34px); max-height: 190px; margin: 3px 0; border-radius: min(12px, var(--radius)); }
  .add { flex: none; display: grid; place-items: center; width: 28px; height: 28px; margin: -3px 0 -3px auto; border-radius: 50%; color: var(--dim); opacity: 0.55; transition: opacity 0.15s, color 0.15s; }
  @media (hover: hover) { .add { opacity: 0; } .line:hover .add, .add:focus-visible { opacity: 0.8; } .add:hover { opacity: 1; color: var(--text); } }
  .add.on { opacity: 1; color: var(--accent-text); }
  .marks { display: flex; flex-wrap: wrap; gap: 5px; padding: 3px 0 4px; }
  .mark { display: flex; align-items: center; gap: 5px; height: 27px; padding: 0 7px; border-radius: 14px; background: var(--panel-hi); border: 1px solid transparent; font-size: 13px; font-weight: 650; font-variant-numeric: tabular-nums; }
  .mark.on { border-color: var(--accent); }
  .throws { flex: none; padding: 4px 10px 0; border-top: 1px solid var(--line); }
  .gifb { flex: none; align-self: center; height: 28px; margin-right: 8px; padding: 0 9px; border-radius: 8px; font-size: 12.5px; font-weight: 800; letter-spacing: 0.04em; color: var(--dim); border: 1.5px solid currentColor; }
  .gifb.on, .gifb:hover { color: var(--accent-text); }
  .airs { margin-top: 12px; }
  form { flex: none; display: flex; align-items: flex-end; margin: 4px 12px 12px; min-height: 42px; border-radius: min(21px, calc(var(--radius) * 2.1)); background: var(--panel-hi); border: 1px solid transparent; transition: border-color 0.2s; }
  form:focus-within { border-color: var(--accent); }
  textarea { flex: 1; min-width: 0; height: 40px; max-height: 120px; padding: 9px 15px; border: 0; background: none; outline: none; font: inherit; font-size: 16px; line-height: 22px; color: inherit; resize: none; }
  textarea::placeholder { color: var(--dim); }
  .send { flex: none; display: grid; place-items: center; width: 34px; height: 34px; margin: 3px; border-radius: min(17px, calc(var(--radius) * 1.7)); background: var(--accent); color: var(--on-accent); }
  .hint { margin: 0 4px 14px; }
  .acts { display: grid; gap: 10px; margin-top: 14px; }
</style>
