<script lang="ts">
  // Phone remote: this web app drives desktop Lightcone (its Phone remote server) through the
  // Lightcone Web server, so the PIN stays on the server and the phone only talks to its own server.
  import { onMount } from 'svelte';
  import { api, fmtTime, type RemoteLink, type RemoteState } from '../lib/api';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';
  import PageHeader from '../components/PageHeader.svelte';
  import Icon from '../components/Icon.svelte';

  let links = $state<RemoteLink[] | null>(null);
  let current = $state<string>('');
  let st = $state<RemoteState | null>(null);
  let err = $state('');
  let adding = $state(false);
  let address = $state('');
  let pin = $state('');
  let name = $state('');
  let busy = $state(false);
  let text = $state('');
  let pressed = $state('');
  let pollTimer = 0;

  const link = $derived(links?.find((l) => l.id === current) ?? null);
  const frac = $derived(st && st.duration > 0 ? Math.min(1, st.position / st.duration) : 0);
  const SCREENS: Record<string, string> = { home: 'Home', movies: 'Movies', shows: 'TV shows', music: 'Music', item: 'Details', player: 'Playing', play: 'Playing', search: 'Search', settings: 'Settings' };
  const screenName = $derived(st ? (SCREENS[st.screen?.toLowerCase()] ?? st.screen) : '');

  async function load() {
    try {
      links = await api.remotes();
      if (!links.some((l) => l.id === current)) current = links[0]?.id ?? '';
      adding = links.length === 0;
    } catch (e) {
      err = (e as Error).message;
      links = [];
    }
  }

  async function poll() {
    clearTimeout(pollTimer);
    if (current && document.visibilityState === 'visible') {
      const id = current;
      try {
        const s = await api.remoteState(id);
        if (id === current) {
          st = s;
          err = '';
        }
      } catch (e) {
        if (id === current) {
          st = null;
          err = (e as Error).message;
        }
      }
    }
    pollTimer = window.setTimeout(poll, 1500);
  }

  $effect(() => {
    void current;
    st = null;
    err = '';
    poll();
  });

  onMount(() => {
    load();
    const vis = () => document.visibilityState === 'visible' && poll();
    document.addEventListener('visibilitychange', vis);
    return () => {
      clearTimeout(pollTimer);
      document.removeEventListener('visibilitychange', vis);
    };
  });

  async function add(e: Event) {
    e.preventDefault();
    if (!address.trim() || !pin.trim()) return;
    busy = true;
    try {
      const l = await api.addRemote(address.trim(), pin.trim(), name.trim() || undefined);
      sound.play('success');
      address = pin = name = '';
      current = l.id;
      await load();
      adding = false;
    } catch (e) {
      sound.play('error');
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }

  async function remove(l: RemoteLink) {
    if (!confirm(`Forget ${l.name}?`)) return;
    await api.removeRemote(l.id).catch(() => {});
    if (current === l.id) current = '';
    await load();
  }

  async function cmd(c: string) {
    if (!current) return;
    pressed = c;
    setTimeout(() => pressed === c && (pressed = ''), 160);
    sound.play(c === 'accept' ? 'confirm' : c === 'back' ? 'back' : 'move');
    try {
      await api.remoteCmd(current, c);
      // Reflect the change soon rather than at the next tick.
      clearTimeout(pollTimer);
      pollTimer = window.setTimeout(poll, 250);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }

  async function send(e: Event) {
    e.preventDefault();
    if (!current || !text) return;
    try {
      await api.remoteText(current, text);
      sound.play('confirm');
      text = '';
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }

  // Swipe on the pad moves too (one step per swipe), like a TV remote's touch surface.
  let sx = 0;
  let sy = 0;
  function padDown(e: PointerEvent) {
    sx = e.clientX;
    sy = e.clientY;
  }
  function padUp(e: PointerEvent) {
    const dx = e.clientX - sx;
    const dy = e.clientY - sy;
    if (Math.max(Math.abs(dx), Math.abs(dy)) < 36) return;
    e.preventDefault();
    cmd(Math.abs(dx) > Math.abs(dy) ? (dx > 0 ? 'right' : 'left') : dy > 0 ? 'down' : 'up');
  }
</script>

<PageHeader title="Phone remote">
  {#snippet actions()}
    {#if links?.length}
      <button class="btn round ghost" onclick={() => (adding = !adding)} aria-label="Add a Lightcone"><Icon name={adding ? 'x' : 'plus'} /></button>
    {/if}
  {/snippet}
</PageHeader>

<div class="wrap">
  {#if links === null}
    <p class="dim">Looking…</p>
  {:else}
    {#if links.length > 1}
      <div class="chips" role="tablist">
        {#each links as l (l.id)}
          <button class="chip" class:on={l.id === current} role="tab" aria-selected={l.id === current} onclick={() => { current = l.id; sound.play('tab'); }}>{l.name}</button>
        {/each}
      </div>
    {/if}

    {#if adding}
      <form class="panel add" onsubmit={add}>
        <p>Control Lightcone on your PC, Steam Deck or TV from here. On that Lightcone, turn on <b>Settings › Phone remote</b>, then enter the address and PIN it shows.</p>
        <input class="input" placeholder="Address, e.g. 192.168.0.20" bind:value={address} autocapitalize="off" autocomplete="off" spellcheck="false" inputmode="url" />
        <div class="pair">
          <input class="input" placeholder="PIN" bind:value={pin} inputmode="numeric" autocomplete="off" maxlength="8" />
          <input class="input" placeholder="Name (optional)" bind:value={name} />
        </div>
        <div class="btns">
          <button class="btn primary" type="submit" disabled={busy || !address.trim() || !pin.trim()}>{busy ? 'Checking…' : 'Link'}</button>
          {#if links.length}<button class="btn ghost" type="button" onclick={() => (adding = false)}>Cancel</button>{/if}
        </div>
        <p class="dim small">The server connects to that Lightcone, so it needs to be on the same network as the server, not only as this phone.</p>
      </form>
    {/if}

    {#if link && !adding}
      <div class="status panel" class:off={!!err}>
        <div class="st-top">
          <span class="dot" class:live={!!st}></span>
          <span class="st-name">{link.name}</span>
          {#if st}<span class="dim st-screen">{screenName}</span>{/if}
          <button class="btn round ghost small" onclick={() => link && remove(link)} aria-label="Forget {link.name}"><Icon name="x" size={16} /></button>
        </div>
        {#if err}
          <p class="dim small">{err}</p>
        {:else if st?.title}
          <div class="np">
            <b>{st.title}</b>
            {#if st.subtitle}<span class="dim">{st.subtitle}</span>{/if}
            {#if st.duration > 0}
              <div class="prog"><span style="transform: scaleX({frac})"></span></div>
              <div class="times dim"><span>{fmtTime(st.position)}</span><span>{st.paused ? 'Paused' : ''}</span><span>{fmtTime(st.duration)}</span></div>
            {/if}
          </div>
        {/if}
      </div>

      <div class="deck" class:dim-all={!!err}>
        <div class="row4">
          <button class="key" onclick={() => cmd('back')} aria-label="Back"><Icon name="back" size={22} /><span>Back</span></button>
          <button class="key" onclick={() => cmd('home')} aria-label="Home"><Icon name="home" size={20} /><span>Home</span></button>
          <button class="key" onclick={() => cmd('options')} aria-label="Options"><Icon name="more" size={22} /><span>Options</span></button>
          <button class="key" onclick={() => cmd('menu')} aria-label="Menu"><Icon name="list" size={20} /><span>Menu</span></button>
        </div>

        <div class="pad-wrap">
          <button class="side tab" onclick={() => cmd('tabprev')} aria-label="Previous tab">L</button>
          <div class="pad" onpointerdown={padDown} onpointerup={padUp} role="group" aria-label="Direction pad">
            <button class="arr up" class:hit={pressed === 'up'} onclick={() => cmd('up')} aria-label="Up"><Icon name="down" size={26} /></button>
            <button class="arr left" class:hit={pressed === 'left'} onclick={() => cmd('left')} aria-label="Left"><Icon name="back" size={26} /></button>
            <button class="ok" class:hit={pressed === 'accept'} onclick={() => cmd('accept')} aria-label="Select">OK</button>
            <button class="arr right" class:hit={pressed === 'right'} onclick={() => cmd('right')} aria-label="Right"><Icon name="forward" size={26} /></button>
            <button class="arr down" class:hit={pressed === 'down'} onclick={() => cmd('down')} aria-label="Down"><Icon name="down" size={26} /></button>
          </div>
          <button class="side tab" onclick={() => cmd('tabnext')} aria-label="Next tab">R</button>
        </div>

        <div class="transport">
          <button class="tk" onclick={() => cmd('prev')} aria-label="Previous"><Icon name="prev" size={22} /></button>
          <button class="tk" onclick={() => cmd('skipback')} aria-label="Back 10 seconds"><Icon name="skip-back" size={22} /></button>
          <button class="tk main" onclick={() => cmd('playpause')} aria-label="Play or pause"><Icon name={st?.playing && !st?.paused ? 'pause' : 'play'} size={28} /></button>
          <button class="tk" onclick={() => cmd('skipforward')} aria-label="Forward 30 seconds"><Icon name="skip-fwd" size={22} /></button>
          <button class="tk" onclick={() => cmd('next')} aria-label="Next"><Icon name="next" size={22} /></button>
        </div>

        <div class="vol">
          <button class="tk" onclick={() => cmd('mute')} aria-label="Mute"><Icon name="mute" size={20} /></button>
          <div class="rocker">
            <button onclick={() => cmd('voldown')} aria-label="Volume down">−</button>
            <span class="label">Volume</span>
            <button onclick={() => cmd('volup')} aria-label="Volume up">+</button>
          </div>
        </div>

        <form class="type" onsubmit={send}>
          <input class="input" placeholder="Type on {link.name}" bind:value={text} autocapitalize="off" autocomplete="off" enterkeyhint="send" />
          <button class="btn" type="submit" disabled={!text}>Send</button>
        </form>
      </div>
    {/if}
  {/if}
</div>

<style>
  .wrap { padding: 0 var(--gutter) 28px; display: flex; flex-direction: column; gap: 14px; max-width: 520px; width: 100%; margin: 0 auto; box-sizing: border-box; }
  .chips { display: flex; gap: 8px; overflow-x: auto; scrollbar-width: none; }
  .chip { padding: 8px 14px; border-radius: 999px; background: var(--panel); border: 1px solid var(--line); white-space: nowrap; transition: background 0.2s, color 0.2s; }
  .chip.on { background: var(--accent); color: var(--bright); border-color: transparent; }
  .add { display: flex; flex-direction: column; gap: 10px; padding: 18px; animation: rise 0.4s var(--ease) both; }
  .add p { margin: 0; line-height: 1.5; }
  .pair { display: grid; grid-template-columns: 1fr 1.6fr; gap: 10px; }
  .btns { display: flex; gap: 8px; }
  .small { font-size: 13px; }

  .status { padding: 14px 16px; display: flex; flex-direction: column; gap: 10px; animation: rise 0.4s var(--ease) both; }
  .st-top { display: flex; align-items: center; gap: 10px; }
  .st-name { font-weight: 700; }
  .st-screen { flex: 1; font-size: 14px; }
  .st-top .btn { margin-left: auto; }
  .dot { width: 9px; height: 9px; border-radius: 50%; background: var(--line); flex: none; transition: background 0.3s, box-shadow 0.3s; }
  .dot.live { background: #3ddc84; box-shadow: 0 0 10px #3ddc8488; }
  .status p { margin: 0; }
  .np { display: flex; flex-direction: column; gap: 3px; }
  .np b { font-size: 17px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .np .dim { font-size: 14px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .prog { margin-top: 8px; height: 4px; border-radius: 2px; background: color-mix(in srgb, var(--line) 80%, transparent); overflow: hidden; }
  .prog span { display: block; height: 100%; background: var(--accent); transform-origin: left; transition: transform 1.4s linear; }
  .times { display: flex; justify-content: space-between; font-size: 12px; font-variant-numeric: tabular-nums; }

  .deck { display: flex; flex-direction: column; gap: 18px; align-items: stretch; transition: opacity 0.3s; animation: rise 0.5s var(--ease) 60ms both; }
  .deck.dim-all { opacity: 0.45; }
  .row4 { display: grid; grid-template-columns: repeat(4, 1fr); gap: 8px; }
  .key { display: flex; flex-direction: column; align-items: center; gap: 4px; padding: 10px 4px; border-radius: 14px; background: var(--panel); border: 1px solid var(--line); font-size: 12px; transition: transform 0.15s var(--ease), background 0.2s; }
  .key span { opacity: 0.7; }
  .key:active { transform: scale(0.94); background: var(--panel-hi); }

  .pad-wrap { display: flex; align-items: center; justify-content: center; gap: 14px; }
  .side.tab { width: 44px; height: 64px; border-radius: 14px; background: var(--panel); border: 1px solid var(--line); font-weight: 800; opacity: 0.85; transition: transform 0.15s var(--ease); }
  .side.tab:active { transform: scale(0.92); }
  .pad {
    position: relative;
    width: min(68vw, 260px);
    aspect-ratio: 1;
    border-radius: 50%;
    background: radial-gradient(circle at 50% 35%, color-mix(in srgb, var(--panel-hi) 90%, transparent), var(--panel) 70%);
    border: 1px solid var(--line);
    box-shadow: inset 0 2px 0 rgba(255, 255, 255, 0.05), 0 18px 50px rgba(0, 0, 0, 0.35);
    touch-action: none;
    display: grid;
    grid-template: 1fr 1.1fr 1fr / 1fr 1.1fr 1fr;
    place-items: center;
  }
  .arr { width: 100%; height: 100%; display: grid; place-items: center; border-radius: 50%; opacity: 0.75; transition: opacity 0.15s, transform 0.15s var(--ease); }
  .arr:active, .arr.hit { opacity: 1; color: var(--accent-text); transform: scale(0.9); }
  .up { grid-area: 1 / 2; transform-origin: center; }
  .up :global(svg) { transform: rotate(180deg); }
  .down { grid-area: 3 / 2; }
  .left { grid-area: 2 / 1; }
  .right { grid-area: 2 / 3; }
  .ok {
    grid-area: 2 / 2;
    width: 88%;
    aspect-ratio: 1;
    border-radius: 50%;
    background: var(--accent);
    color: var(--bright);
    font-weight: 800;
    letter-spacing: 0.06em;
    box-shadow: 0 8px 24px color-mix(in srgb, var(--accent) 40%, transparent);
    transition: transform 0.15s var(--ease), box-shadow 0.2s;
  }
  .ok:active, .ok.hit { transform: scale(0.9); box-shadow: 0 2px 10px color-mix(in srgb, var(--accent) 30%, transparent); }

  .transport { display: flex; align-items: center; justify-content: space-between; padding: 0 4px; }
  .tk { width: 52px; height: 52px; display: grid; place-items: center; border-radius: 50%; transition: transform 0.15s var(--ease), background 0.2s; }
  .tk:active { transform: scale(0.9); background: var(--panel-hi); }
  .tk.main { width: 68px; height: 68px; background: var(--text, #fff); color: var(--bg, #000); box-shadow: 0 10px 28px rgba(0, 0, 0, 0.35); }

  .vol { display: flex; align-items: center; gap: 12px; }
  .rocker { flex: 1; display: flex; align-items: center; justify-content: space-between; height: 52px; border-radius: 26px; background: var(--panel); border: 1px solid var(--line); overflow: hidden; }
  .rocker button { width: 64px; height: 100%; font-size: 24px; transition: background 0.15s; }
  .rocker button:active { background: var(--panel-hi); }
  .rocker .label { font-size: 12px; opacity: 0.6; }

  .type { display: flex; gap: 8px; }
  .type .input { flex: 1; min-width: 0; }
</style>
