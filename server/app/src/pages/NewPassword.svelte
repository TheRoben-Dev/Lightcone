<script lang="ts">
  // Signed in, but with an old PIN or a password an admin handed out: nothing opens before there is a
  // password only they know.
  import { api, type Account } from '../lib/api';
  import { fold, grow } from '../lib/motion';
  import Avatar from '../components/Avatar.svelte';

  let { account, ondone, onleave }: { account: Account; ondone: () => void; onleave: () => void } = $props();
  let password = $state('');
  let password2 = $state('');
  let error = $state('');
  let busy = $state(false);

  async function save(e: Event) {
    e.preventDefault();
    if (password !== password2) return void (error = 'The two passwords don’t match.');
    busy = true;
    error = '';
    try {
      await api.setPassword('', password);
      ondone();
    } catch (err) {
      error = (err as Error).message;
    } finally {
      busy = false;
    }
  }
</script>

<main class="wrap">
  <div class="card panel" use:grow>
    <Avatar {account} size={72} />
    <h1 class="label">Pick a password</h1>
    <p class="dim lede">{account.hasPassword ? 'An admin gave you a password to get in with. Now pick one only you know.' : 'PINs are gone from Lightcone. Pick a real password, and your old PIN is deleted.'}</p>
    <p class="dim user">Your user name is <b translate="no">{account.username}</b></p>
    <form onsubmit={save}>
      <input type="text" hidden autocomplete="username" value={account.username} readonly />
      <label><span class="dim label">New password</span><input class="input" type="password" bind:value={password} autocomplete="new-password" minlength="8" maxlength="200" required /><span class="dim hint">At least 8 characters.</span></label>
      <label><span class="dim label">Password again</span><input class="input" type="password" bind:value={password2} autocomplete="new-password" maxlength="200" required /></label>
      {#if error}<p transition:fold class="err">{error}</p>{/if}
      <button class="btn primary" disabled={busy || password.length < 8 || !password2}>{busy ? 'Saving…' : 'Save and continue'}</button>
    </form>
    <button class="btn ghost" onclick={onleave}>Sign out</button>
  </div>
</main>

<style>
  .wrap { position: relative; z-index: 1; min-height: 100dvh; display: grid; place-items: center; padding: calc(24px + var(--safe-top)) 20px calc(24px + var(--safe-bottom)); }
  .card { width: min(420px, 100%); padding: 30px 26px 16px; display: flex; flex-direction: column; align-items: center; gap: 10px; animation: rise 0.45s var(--ease) both; }
  h1 { margin: 8px 0 0; font-size: 26px; }
  p { margin: 0; text-align: center; }
  .lede { font-size: 15px; line-height: 1.45; }
  .user { font-size: 14px; margin-bottom: 8px; }
  .user b { color: var(--text); }
  form { display: grid; gap: 14px; width: 100%; }
  label { display: grid; gap: 6px; font-size: 13px; }
  .hint { font-size: 12.5px; }
  .err { color: var(--bad); }
</style>
