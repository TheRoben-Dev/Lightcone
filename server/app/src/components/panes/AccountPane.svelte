<script lang="ts">
  // Your account: name and colour on Who's watching, password, PIN, and signing out.
  import { fold } from '../../lib/motion';
  import { dropCovers } from '../../lib/covers';
  import { api, avatarColors } from '../../lib/api';
  import { app } from '../../lib/store.svelte';
  import Avatar from '../Avatar.svelte';
  import Icon from '../Icon.svelte';
  import Notifications from '../Notifications.svelte';

  let name = $state(app.account?.name ?? '');
  let current = $state('');
  let pw = $state('');
  let pw2 = $state('');
  let pin = $state('');
  let busy = $state(false);

  const roleText: Record<string, string> = { owner: 'Owner: runs the server', admin: 'Admin: manages the library and people', member: 'Member', kids: 'Kids: only family-friendly titles' };

  async function saveLook(patch: { displayName?: string; color?: number }) {
    try {
      app.account = await api.saveMe(patch);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  }
  async function changePassword(e: Event) {
    e.preventDefault();
    if (pw !== pw2) return app.notify('The two passwords don’t match.', 'error');
    busy = true;
    try {
      await api.setPassword(current, pw);
      current = pw = pw2 = '';
      app.notify('Password changed.', 'good');
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function savePin(value: string) {
    try {
      await api.setPin(value);
      pin = '';
      app.account = await api.me();
      app.notify(value ? 'PIN set. It’s asked when someone switches to you.' : 'PIN removed.', 'good');
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }
  async function signOut(forget: boolean) {
    if (forget && !confirm('Unpair this device? Signing in again needs your password or a pairing code.')) return;
    await api.logout(forget);
    if (forget) dropCovers(true);
    location.reload();
  }
</script>

{#if app.account}
  <div transition:fold class="sp">
    <div class="group panel padded me">
      <div class="who">
        <Avatar account={app.account} size={56} />
        <div>
          <b translate="no">{app.account.name}</b>
          <div class="dim small">{app.account.username} · {roleText[app.account.role]}</div>
        </div>
      </div>
      <label class="field"><span class="dim">Name on Who’s watching</span>
        <input class="input" bind:value={name} maxlength="40" onchange={() => name.trim() && saveLook({ displayName: name.trim() })} />
      </label>
      <div class="colors">
        {#each avatarColors as c, i}
          <button class="dot" class:on={app.account.color === i} style="--c: {c}" onclick={() => saveLook({ color: i })} aria-label="Colour {i + 1}"></button>
        {/each}
      </div>
    </div>

    <h3>Switching on shared devices</h3>
    <div class="group panel padded">
      <p class="dim">{app.account.hasPin ? 'Your PIN is asked when someone picks you on Who’s watching.' : 'Add a 4-digit PIN so nobody else can pick you on a shared device.'}</p>
      <div class="pinrow">
        <input class="input pin" bind:value={pin} inputmode="numeric" maxlength="4" placeholder="4 digits" type="password" autocomplete="off" />
        <button class="btn" disabled={pin.length !== 4} onclick={() => savePin(pin)}>{app.account.hasPin ? 'Change PIN' : 'Set PIN'}</button>
        {#if app.account.hasPin}<button transition:fold class="btn ghost" onclick={() => savePin('')}>Remove</button>{/if}
      </div>
    </div>

    <h3>Notifications</h3>
    <Notifications />

    <h3>Password</h3>
    <form class="group panel padded" onsubmit={changePassword}>
      {#if app.account.hasPassword}
        <label transition:fold class="field"><span class="dim">Current password</span><input class="input" type="password" bind:value={current} autocomplete="current-password" /></label>
      {/if}
      <div class="row2">
        <label class="field"><span class="dim">New password</span><input class="input" type="password" bind:value={pw} autocomplete="new-password" minlength="8" /></label>
        <label class="field"><span class="dim">Again</span><input class="input" type="password" bind:value={pw2} autocomplete="new-password" minlength="8" /></label>
      </div>
      <button class="btn" disabled={busy || pw.length < 8}>{app.account.hasPassword ? 'Change password' : 'Set a password'}</button>
      {#if !app.account.hasPassword}<p transition:fold class="dim small">With a password you can sign in on any device without a pairing code.</p>{/if}
    </form>

    <div class="group panel">
      <button class="srow" onclick={() => (app.switching = true)}><span class="ico"><Icon name="people" size={18} /></span><span class="stext"><span>Switch profile</span></span></button>
      <button class="srow" onclick={() => signOut(false)}><span class="ico"><Icon name="signout" size={18} /></span><span class="stext"><span>Sign out</span><span class="dim small">This device stays paired and shows Who’s watching.</span></span></button>
      <button class="srow" onclick={() => signOut(true)}><span class="ico"><Icon name="x" size={18} /></span><span class="stext"><span>Unpair this device</span></span></button>
    </div>
  </div>
{/if}

<style>
  .who {
    display: flex;
    align-items: center;
    gap: 14px;
  }
  .who b {
    font-size: 18px;
  }
  .colors {
    display: flex;
    gap: 10px;
    flex-wrap: wrap;
  }
  .dot {
    width: 32px;
    height: 32px;
    border-radius: 50%;
    background: var(--c);
    transition: transform 0.2s var(--ease), box-shadow 0.2s;
  }
  .dot.on {
    box-shadow: 0 0 0 3px var(--panel), 0 0 0 5px var(--c);
    transform: scale(1.06);
  }
  .pinrow {
    display: flex;
    gap: 10px;
    flex-wrap: wrap;
  }
  .pin {
    width: 130px;
    letter-spacing: 0.3em;
  }
</style>
