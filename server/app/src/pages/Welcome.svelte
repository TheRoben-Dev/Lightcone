<script lang="ts">
  // The front door: first-run setup (makes the owner account), signing in, making an account, or a
  // code from a device that is signed in already, for a TV or anything where typing is a chore.
  import { api, type Hello } from '../lib/api';
  import { guessDeviceName } from '../lib/device';
  import { sound } from '../lib/sound';
  import { appear, fold, grow } from '../lib/motion';
  import { suggestName } from '../lib/people';
  import Wordmark from '../components/Wordmark.svelte';
  import CodeInput from '../components/CodeInput.svelte';

  let { hello, ondone, onback, start = 'login' }: { hello: Hello; ondone: () => void; /** Back to Who's watching, on a device that knows someone. */ onback?: () => void; start?: 'login' | 'join' } = $props();

  // svelte-ignore state_referenced_locally
  let mode = $state<'setup' | 'login' | 'join' | 'code'>(hello.setup ? 'setup' : start);
  let code = $state('');
  let username = $state('');
  let displayName = $state('');
  let password = $state('');
  let password2 = $state('');
  let deviceName = $state(guessDeviceName());
  let error = $state('');
  let busy = $state(false);
  let shake = $state(false);
  /** The user name follows the name until it is typed by hand. */
  let own = false;

  const jellyfinStarting = $derived(hello.jellyfin !== 'ready');

  function to(m: typeof mode) {
    mode = m;
    error = '';
    password = password2 = code = '';
  }
  function fail(e: unknown) {
    error = (e as Error).message;
    shake = true;
    setTimeout(() => (shake = false), 450);
  }
  async function run(e: Event | null, go: () => Promise<unknown>, undo?: () => void) {
    e?.preventDefault();
    if (busy) return;
    busy = true;
    error = '';
    try {
      await go();
      sound.unlock();
      ondone();
    } catch (err) {
      fail(err);
      undo?.();
    } finally {
      busy = false;
    }
  }
  const same = () => {
    if (password !== password2) throw new Error('The two passwords don’t match.');
  };
  const setup = (e: Event) => run(e, async () => { same(); await api.setup({ code, username, password, displayName: displayName || username, deviceName }); });
  const join = (e: Event) => run(e, async () => { same(); await api.signup({ username, password, displayName: displayName || username, deviceName }); });
  const login = (e: Event) => run(e, () => api.login(username.trim(), password, deviceName), () => (password = ''));
  const pair = (c: string) => run(null, () => api.pair(c, deviceName), () => (code = ''));
</script>

{#snippet account()}
  <label><span class="dim label">Your name</span><input class="input" bind:value={displayName} placeholder="What others see" maxlength="40" autocomplete="name" oninput={() => { if (!own) username = suggestName(displayName); }} /></label>
  <label><span class="dim label">User name</span><input class="input" bind:value={username} autocapitalize="off" autocomplete="username" spellcheck="false" maxlength="32" required oninput={() => (own = !!username)} /></label>
  <label><span class="dim label">Password</span><input class="input" type="password" bind:value={password} autocomplete="new-password" minlength="8" maxlength="200" required /><span class="hint dim">At least 8 characters.</span></label>
  <label><span class="dim label">Password again</span><input class="input" type="password" bind:value={password2} autocomplete="new-password" maxlength="200" required /></label>
  {#if error}<p transition:fold class="err">{error}</p>{/if}
{/snippet}

<main class="welcome">
  <div class="card panel" class:shake use:grow>
    <div class="beam" aria-hidden="true"></div>
    <h1><Wordmark size={38} /></h1>

    {#if mode === 'setup'}
      <p class="lede">Welcome to your Lightcone Server. Make the owner account: it runs the server.</p>
      <form onsubmit={setup}>
        <label>
          <span class="dim label">Setup code</span>
          <CodeInput bind:value={code} />
          <span class="hint dim">Printed when the install finished. Lost it? Run <code>lightcone-server setup-code</code> on the server.</span>
        </label>
        {@render account()}
        {#if jellyfinStarting}<p class="dim small">The library engine is still starting. This takes a minute on the first run.</p>{/if}
        <button class="btn primary wide" disabled={busy || code.length < 6 || !username || password.length < 8}>{busy ? 'Setting up…' : 'Create the owner account'}</button>
      </form>
    {:else if mode === 'login'}
      <div in:appear>
        <p class="lede">Sign in to {hello.name}.</p>
        <form onsubmit={login}>
          <label><span class="dim label">User name</span><input class="input" bind:value={username} autocapitalize="off" autocomplete="username" spellcheck="false" required /></label>
          <label><span class="dim label">Password</span><input class="input" type="password" bind:value={password} autocomplete="current-password" required /></label>
          {#if hello.pins}<p class="hint dim pin">Only have a 4-digit PIN? Type it as the password. It works one last time, then you pick a real password.</p>{/if}
          {#if error}<p transition:fold class="err">{error}</p>{/if}
          <button class="btn primary wide" disabled={busy || !username || !password}>{busy ? 'Signing in…' : 'Sign in'}</button>
        </form>
        <div class="or dim"><span>New here?</span></div>
        <button class="btn wide" onclick={() => to('join')}>Create an account</button>
        <button class="switch" onclick={() => to('code')}>On a TV? <b>Use a code</b></button>
      </div>
    {:else if mode === 'join'}
      <div in:appear>
        <p class="lede">Make your own account on {hello.name}. Your watchlist, tickets and page are yours alone.</p>
        <form onsubmit={join}>
          {@render account()}
          <button class="btn primary wide" disabled={busy || !username || password.length < 8 || !password2}>{busy ? 'Creating…' : 'Create account'}</button>
        </form>
        <button class="switch" onclick={() => to('login')}>Have an account? <b>Sign in</b></button>
      </div>
    {:else}
      <div in:appear>
        <p class="lede">On a device where you’re signed in, open Settings › Devices and make a code. Type it here to sign in as you.</p>
        <CodeInput bind:value={code} big oncomplete={pair} disabled={busy} />
        {#if error}<p transition:fold class="err">{error}</p>{/if}
        <button class="switch" onclick={() => to('login')}>Have an account? <b>Sign in</b></button>
      </div>
    {/if}

    {#if mode !== 'setup' && !hello.paired}
      <label class="device">
        <span class="dim label">This device</span>
        <input class="input" bind:value={deviceName} maxlength="60" />
      </label>
    {/if}
    {#if onback}<button class="switch" onclick={onback}>Back to Who’s watching</button>{/if}
    <p class="fine dim">
      This site is Lightcone for anything with touch, or a mouse and keyboard. The Lightcone app is for TV PCs and handhelds.
    </p>
  </div>
</main>

<style>
  .welcome {
    position: relative;
    z-index: 1;
    min-height: 100dvh;
    display: grid;
    place-items: center;
    padding: calc(24px + var(--safe-top)) 20px calc(24px + var(--safe-bottom));
  }
  .card {
    position: relative;
    width: min(440px, 100%);
    padding: 34px 26px 24px;
    background: color-mix(in srgb, var(--panel) 82%, transparent);
    backdrop-filter: blur(20px);
    -webkit-backdrop-filter: blur(20px);
    animation: rise 0.7s var(--ease) both;
    overflow: hidden;
  }
  /* The projector's cone of light, falling softly from the top of the card. */
  .beam {
    position: absolute;
    inset: -40% 10% auto;
    height: 70%;
    background: radial-gradient(ellipse at 50% 0%, rgba(var(--accent-rgb), 0.22), transparent 70%);
    pointer-events: none;
    animation: beam 1.6s var(--ease) both;
  }
  @keyframes beam {
    from { opacity: 0; transform: scaleY(0.6); transform-origin: top; }
    to { opacity: 1; transform: none; }
  }
  h1 {
    position: relative;
    margin: 0 0 6px;
    text-align: center;
  }
  .lede {
    text-align: center;
    line-height: 1.45;
    font-size: 15px;
    color: var(--dim);
    margin: 0 0 20px;
  }
  form {
    display: grid;
    gap: 14px;
  }
  label {
    display: grid;
    gap: 6px;
    font-size: 13px;
  }
  .hint {
    font-size: 12.5px;
    line-height: 1.4;
  }
  .wide {
    width: 100%;
    margin-top: 4px;
  }
  .pin { margin: -4px 0 0; }
  .or { display: flex; align-items: center; gap: 12px; margin: 20px 0 12px; font-size: 13px; }
  .or::before, .or::after { content: ''; flex: 1; height: 1px; background: var(--line); }
  .switch {
    display: block;
    margin: 16px auto 0;
    font-size: 14px;
    color: var(--dim);
  }
  .switch b {
    color: var(--accent-text);
    font-weight: 600;
  }
  .device {
    margin-top: 18px;
  }
  code {
    font-family: ui-monospace, Menlo, monospace;
    font-size: 12.5px;
    padding: 1px 6px;
    border-radius: 5px;
    background: var(--panel-hi);
    color: var(--text);
  }
  .err {
    color: var(--bad);
    margin: 0;
    text-align: center;
  }
  .small {
    font-size: 13px;
    margin: 0;
  }
  .fine {
    font-size: 12.5px;
    line-height: 1.45;
    margin: 18px 0 0;
    text-align: center;
  }
  .shake {
    animation: shake 0.4s;
  }
  @keyframes shake {
    20%, 60% { transform: translateX(-8px); }
    40%, 80% { transform: translateX(8px); }
  }
</style>
