<script lang="ts">
  // Who's watching? Each account has its own watchlist, progress, ticket box and settings.
  // A PIN (or, for an admin without one, the password) guards switching on shared devices.
  import { api, avatarColors, type Account } from '../lib/api';
  import { sound } from '../lib/sound';
  import CodeInput from '../components/CodeInput.svelte';

  let { profiles: initial, current = null, ondone, onforget }: { profiles?: Account[] | null; current?: string | null; ondone: () => void; onforget?: () => void } = $props();

  let profiles = $state<Account[]>(initial ?? []);
  let picked = $state<Account | null>(null);
  let pin = $state('');
  let password = $state('');
  let error = $state('');
  let busy = $state(false);

  $effect(() => {
    if (!initial) api.profiles().then((p) => (profiles = p));
  });

  const needsPin = (a: Account) => a.hasPin;
  const needsPassword = (a: Account) => !a.hasPin && (a.role === 'owner' || a.role === 'admin') && a.hasPassword;

  async function choose(a: Account) {
    sound.play('confirm');
    error = '';
    pin = '';
    password = '';
    if (a.id === current) {
      ondone();
    } else if (!needsPin(a) && !needsPassword(a)) {
      await select(a);
    } else {
      picked = a;
    }
  }

  async function select(a: Account, p?: string, pw?: string) {
    busy = true;
    try {
      await api.selectProfile(a.id, p, pw);
      sound.play('success');
      ondone();
    } catch (e) {
      error = (e as Error).message;
      sound.play('error');
      pin = '';
      password = '';
    } finally {
      busy = false;
    }
  }

  const initials = (a: Account) => a.name.trim().split(/\s+/).map((w) => w[0]).slice(0, 2).join('').toUpperCase();
</script>

<main class="who">
  {#if !picked}
    <h1 class="label">Who’s watching?</h1>
    <div class="grid">
      {#each profiles as a, i (a.id)}
        <button class="profile" style="--c: {avatarColors[a.color % avatarColors.length]}; --i: {i}" onclick={() => choose(a)} disabled={busy}>
          <span class="avatar" class:me={a.id === current}>
            {initials(a)}
            {#if a.hasPin}<span class="lock" aria-label="PIN">•••</span>{/if}
          </span>
          <span class="name" translate="no">{a.name}</span>
          {#if a.role === 'kids'}<span class="kids dim">Kids</span>{/if}
        </button>
      {/each}
    </div>
    {#if error}<p class="err">{error}</p>{/if}
    {#if onforget}<button class="btn ghost forget" onclick={onforget}>Unpair this device</button>{/if}
  {:else}
    <div class="ask panel">
      <span class="avatar small" style="--c: {avatarColors[picked.color % avatarColors.length]}">{initials(picked)}</span>
      <h2 translate="no">{picked.name}</h2>
      {#if needsPin(picked)}
        <p class="dim">Enter your PIN</p>
        <CodeInput bind:value={pin} length={4} secret big disabled={busy} oncomplete={(v) => select(picked!, v)} />
      {:else}
        <p class="dim">Enter your password</p>
        <form onsubmit={(e) => { e.preventDefault(); select(picked!, undefined, password); }}>
          <input class="input" type="password" bind:value={password} autocomplete="current-password" />
          <button class="btn primary" disabled={busy || !password}>Continue</button>
        </form>
      {/if}
      {#if error}<p class="err">{error}</p>{/if}
      <button class="btn ghost" onclick={() => { picked = null; error = ''; }}>Back</button>
    </div>
  {/if}
</main>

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
  .profile {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 10px;
    width: clamp(92px, 18vw, 140px);
    animation: rise 0.55s var(--ease) both;
    animation-delay: calc(var(--i) * 60ms + 120ms);
  }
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
  .lock {
    position: absolute;
    bottom: 8px;
    right: 10px;
    font-size: 12px;
    letter-spacing: 1px;
    color: rgba(0, 0, 0, 0.5);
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
  .forget {
    font-size: 14px;
    color: var(--dim);
  }
</style>
