<script lang="ts">
  // The front door: first-run setup (makes the owner account), signing in with an account, or
  // pairing a shared device (a TV browser, a family iPad) with a code and picking who's watching.
  import { api, type Account, type Hello } from '../lib/api';
  import { guessDeviceName } from '../lib/device';
  import { sound } from '../lib/sound';
  import CodeInput from '../components/CodeInput.svelte';

  let { hello, ondone, onprofiles }: { hello: Hello; ondone: () => void; onprofiles: (p: Account[]) => void } = $props();

  let mode = $state<'setup' | 'login' | 'code'>(hello.setup ? 'setup' : 'login');
  let code = $state('');
  let username = $state('');
  let displayName = $state('');
  let password = $state('');
  let password2 = $state('');
  let deviceName = $state(guessDeviceName());
  let error = $state('');
  let busy = $state(false);
  let shake = $state(false);

  const jellyfinStarting = $derived(hello.jellyfin !== 'ready');

  function fail(e: unknown) {
    error = (e as Error).message;
    shake = true;
    setTimeout(() => (shake = false), 450);
    sound.play('error');
  }

  async function setup(e: Event) {
    e.preventDefault();
    if (password !== password2) return fail(new Error('The two passwords don’t match.'));
    busy = true;
    error = '';
    try {
      await api.setup({ code, username, password, displayName: displayName || username, deviceName });
      sound.unlock();
      sound.play('success');
      ondone();
    } catch (err) {
      fail(err);
    } finally {
      busy = false;
    }
  }

  async function login(e: Event) {
    e.preventDefault();
    busy = true;
    error = '';
    try {
      await api.login(username, password, deviceName);
      sound.unlock();
      sound.play('success');
      ondone();
    } catch (err) {
      fail(err);
      password = '';
    } finally {
      busy = false;
    }
  }

  async function pair(c: string) {
    busy = true;
    error = '';
    try {
      const r = await api.pair(c, deviceName);
      sound.unlock();
      sound.play('success');
      onprofiles(r.profiles);
    } catch (err) {
      fail(err);
      code = '';
    } finally {
      busy = false;
    }
  }
</script>

<main class="welcome">
  <div class="card panel" class:shake>
    <div class="beam" aria-hidden="true"></div>
    <h1 class="label">Lightcone</h1>

    {#if mode === 'setup'}
      <p class="lede">Welcome to your Lightcone Server. Make the owner account: it runs the server and adds everyone else.</p>
      <form onsubmit={setup}>
        <label>
          <span class="dim label">Setup code</span>
          <CodeInput bind:value={code} />
          <span class="hint dim">Printed when the install finished. Lost it? Run <code>lightcone-server setup-code</code> on the server.</span>
        </label>
        <label><span class="dim label">Your name</span><input class="input" bind:value={displayName} placeholder="Shown on Who’s watching" maxlength="40" autocomplete="name" /></label>
        <label><span class="dim label">User name</span><input class="input" bind:value={username} autocapitalize="off" autocomplete="username" spellcheck="false" maxlength="32" required /></label>
        <label><span class="dim label">Password</span><input class="input" type="password" bind:value={password} autocomplete="new-password" minlength="8" required /></label>
        <label><span class="dim label">Password again</span><input class="input" type="password" bind:value={password2} autocomplete="new-password" minlength="8" required /></label>
        {#if error}<p class="err">{error}</p>{/if}
        {#if jellyfinStarting}<p class="dim small">The library engine is still starting. This takes a minute on the first run.</p>{/if}
        <button class="btn primary wide" disabled={busy || code.length < 6 || !username || password.length < 8}>{busy ? 'Setting up…' : 'Create the owner account'}</button>
      </form>
    {:else if mode === 'login'}
      <p class="lede">Sign in to {hello.name}.</p>
      <form onsubmit={login}>
        <label><span class="dim label">User name</span><input class="input" bind:value={username} autocapitalize="off" autocomplete="username" spellcheck="false" required /></label>
        <label><span class="dim label">Password</span><input class="input" type="password" bind:value={password} autocomplete="current-password" required /></label>
        {#if error}<p class="err">{error}</p>{/if}
        <button class="btn primary wide" disabled={busy || !username || !password}>{busy ? 'Signing in…' : 'Sign in'}</button>
      </form>
      <button class="switch" onclick={() => { mode = 'code'; error = ''; }}>Shared device or no password? <b>Use a pairing code</b></button>
    {:else}
      <p class="lede">Pair this device with a code from Settings › Devices on a signed-in device, or <code>lightcone-server pair</code> on the server.</p>
      <CodeInput bind:value={code} big oncomplete={pair} disabled={busy} />
      {#if error}<p class="err">{error}</p>{/if}
      <button class="switch" onclick={() => { mode = 'login'; error = ''; }}>Have an account? <b>Sign in</b></button>
    {/if}

    {#if mode !== 'setup'}
      <label class="device">
        <span class="dim label">This device</span>
        <input class="input" bind:value={deviceName} maxlength="60" />
      </label>
    {/if}
    <p class="fine dim">
      On a Steam Deck, PC, Mac or TV box, the <b>Lightcone app</b> is the full experience. This page is the
      browser version for phones, tablets and anything else.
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
    font-size: 28px;
    letter-spacing: 0.16em;
    font-weight: 800;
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
