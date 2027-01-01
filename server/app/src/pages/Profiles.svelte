<script lang="ts">
  // Who's watching? Only the people who have signed in on this very device, never the others on the
  // server. Picking someone asks for their password.
  import { api, avatarColors, type Account } from '../lib/api';
  import { appear, flow } from '../lib/motion';
  import { tv } from '../lib/tv';
  import CodeInput from '../components/CodeInput.svelte';
  import Icon from '../components/Icon.svelte';

  let { current = null, ondone, onother, onforget }: { current?: string | null; ondone: () => void; /** Someone who isn't here: sign in, or make an account. */ onother: (mode: 'login' | 'join') => void; onforget?: () => void } = $props();

  let profiles = $state<Account[] | null>(null);
  let picked = $state<Account | null>(null);
  let pin = $state('');
  let password = $state('');
  let error = $state('');
  let busy = $state(false);
  let tidying = $state(false);

  async function load() {
    try {
      profiles = await api.profiles();
      if (!profiles.length) onother('login');
    } catch (e) {
      error = (e as Error).message;
    }
  }
  load();

  function choose(a: Account) {
    error = pin = password = '';
    if (a.id === current) ondone();
    else picked = a;
  }
  async function select(a: Account, secret: string) {
    busy = true;
    try {
      await api.selectProfile(a.id, secret);
      ondone();
    } catch (e) {
      error = (e as Error).message;
      pin = password = '';
    } finally {
      busy = false;
    }
  }
  async function forget(a: Account) {
    if (!confirm(`Take ${a.name} off this device? The account stays, and they can sign in here again.`)) return;
    try {
      await api.forgetProfile(a.id);
      await load();
      if ((profiles?.length ?? 0) < 2) tidying = false;
    } catch (e) {
      error = (e as Error).message;
    }
  }
  const at = (n: HTMLInputElement) => { if (!tv.on) n.focus(); };
</script>

<main class="who">
  {#if !picked}
    <h1 class="label">Who’s watching?</h1>
    <div class="grid" use:flow>
      {#each profiles ?? [] as a, i (a.id)}
        <div class="one" style="--c: {avatarColors[a.color % avatarColors.length]}; --i: {i}">
          <button class="profile" onclick={() => choose(a)} disabled={busy || tidying}>
            <span class="avatar" class:me={a.id === current}>{@render face(a)}</span>
            <span class="name" translate="no">{a.name}</span>
            {#if a.role === 'kids'}<span class="kids dim">Kids</span>{/if}
          </button>
          {#if tidying && a.id !== current}<button in:appear class="off" onclick={() => forget(a)} aria-label="Take {a.name} off this device"><Icon name="x" size={18} /></button>{/if}
        </div>
      {/each}
      {#if profiles}
        <div class="one" style="--i: {profiles.length}">
          <button class="profile" onclick={() => onother('login')} disabled={tidying}>
            <span class="avatar new"><Icon name="plus" size={38} stroke={1.8} /></span>
            <span class="name">Someone else</span>
          </button>
        </div>
      {/if}
    </div>
    {#if error}<p class="err">{error}</p>{/if}
    <div class="foot">
      {#if current}<button class="btn ghost" onclick={ondone}>Back</button>{/if}
      <button class="btn ghost" onclick={() => onother('join')}>Create an account</button>
      {#if profiles?.some((a) => a.id !== current)}<button class="btn ghost" onclick={() => (tidying = !tidying)}>{tidying ? 'Done' : 'Edit this list'}</button>{/if}
      {#if onforget && tidying}<button in:appear class="btn ghost" onclick={onforget}>Forget everyone here</button>{/if}
    </div>
  {:else}
    <div class="ask panel">
      <span class="avatar small" style="--c: {avatarColors[picked.color % avatarColors.length]}">{@render face(picked)}</span>
      <h2 translate="no">{picked.name}</h2>
      {#if picked.hasPin && !picked.hasPassword}
        <p class="dim">Enter your PIN one last time. You pick a password next.</p>
        <CodeInput bind:value={pin} length={4} secret big disabled={busy} oncomplete={(v) => select(picked!, v)} />
      {:else if !picked.hasPassword}
        <p class="dim">This account has no password yet. Ask an admin to reset it, and sign in with the one they give you.</p>
      {:else}
        <p class="dim">Enter your password</p>
        <form onsubmit={(e) => { e.preventDefault(); select(picked!, password); }}>
          <input type="text" hidden autocomplete="username" value={picked.username} readonly />
          <input class="input" type="password" aria-label="Password" bind:value={password} autocomplete="current-password" use:at />
          <button class="btn primary" disabled={busy || !password}>Continue</button>
        </form>
      {/if}
      {#if error}<p class="err">{error}</p>{/if}
      <button class="btn ghost" onclick={() => { picked = null; error = ''; }}>Back</button>
    </div>
  {/if}
</main>

{#snippet face(a: Account)}
  {#if a.picture}<img src={a.picture} alt="" />{:else}<span translate="no">{a.name.trim().split(/\s+/).map((w) => w[0]).slice(0, 2).join('').toUpperCase()}</span>{/if}
{/snippet}

<style>
  .who {
    position: relative;
    z-index: 1;
    min-height: 100dvh;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 26px;
    padding: calc(24px + var(--safe-top)) 20px calc(24px + var(--safe-bottom));
  }
  h1 {
    margin: 0;
    font-size: clamp(26px, 5vw, 40px);
    font-weight: 700;
    animation: rise 0.6s var(--ease) both;
  }
  .grid {
    display: flex;
    flex-wrap: wrap;
    justify-content: center;
    gap: clamp(16px, 3vw, 32px);
    max-width: 900px;
  }
  .one {
    position: relative;
    width: clamp(92px, 18vw, 140px);
    animation: rise 0.55s var(--ease) both;
    animation-delay: calc(var(--i) * 60ms + 120ms);
  }
  .profile { display: flex; flex-direction: column; align-items: center; gap: 10px; width: 100%; }
  .avatar {
    position: relative;
    display: grid;
    place-items: center;
    width: 100%;
    aspect-ratio: 1;
    border-radius: calc(var(--radius) * 1.6);
    background: linear-gradient(150deg, color-mix(in srgb, var(--c) 92%, white), color-mix(in srgb, var(--c) 70%, black));
    color: rgba(0, 0, 0, 0.62);
    font-size: clamp(28px, 6vw, 44px);
    font-weight: 800;
    box-shadow: 0 10px 30px -12px var(--c);
    transition: transform 0.25s var(--ease), box-shadow 0.25s;
  }
  .profile:hover .avatar,
  .profile:focus-visible .avatar {
    transform: translateY(-4px) scale(1.04);
    box-shadow: 0 0 0 3px var(--bg), 0 0 0 6px var(--c), 0 18px 40px -14px var(--c);
  }
  .profile:active .avatar {
    transform: scale(0.96);
  }
  .avatar.me::after {
    content: '';
    position: absolute;
    inset: -6px;
    border-radius: inherit;
    border: 2px solid var(--accent);
  }
  .avatar.small {
    width: 72px;
    font-size: 26px;
  }
  .name {
    font-weight: 600;
    font-size: 16px;
    text-align: center;
  }
  .kids {
    margin-top: -8px;
    font-size: 12px;
  }
  .ask {
    width: min(380px, 100%);
    padding: 28px 24px 18px;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 10px;
    background: color-mix(in srgb, var(--panel) 82%, transparent);
    backdrop-filter: blur(20px);
    -webkit-backdrop-filter: blur(20px);
    animation: rise 0.45s var(--ease) both;
  }
  .ask h2 {
    margin: 4px 0 0;
  }
  .ask p {
    margin: 0;
  }
  form {
    display: grid;
    gap: 10px;
    width: 100%;
  }
  .err {
    color: var(--bad);
    margin: 0;
  }
  .foot { display: flex; flex-wrap: wrap; justify-content: center; gap: 4px; }
  .foot .btn { font-size: 14px; color: var(--dim); }
  .off { position: absolute; top: -12px; right: -12px; display: grid; place-items: center; width: 44px; height: 44px; }
  .off::before { content: ''; position: absolute; inset: 6px; border-radius: 50%; background: var(--panel-hi); border: 1px solid var(--line); }
  .off > :global(svg) { position: relative; }
  .avatar { position: relative; }
  .avatar img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; border-radius: inherit; }
  .avatar.new { background: color-mix(in srgb, var(--panel-hi) 80%, transparent); color: var(--dim); box-shadow: inset 0 0 0 1px var(--line); --c: var(--line); }
</style>
