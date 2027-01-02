<script lang="ts">
  // Your account: your page, name and colour, password, and signing out.
  import { fold } from '../../lib/motion';
  import { dropCovers } from '../../lib/covers';
  import { api, avatarColors } from '../../lib/api';
  import { tv } from '../../lib/tv';
  import { app } from '../../lib/store.svelte';
  import { openPerson } from '../../lib/social.svelte';
  import Avatar from '../Avatar.svelte';
  import Icon from '../Icon.svelte';
  import Notifications from '../Notifications.svelte';

  let name = $state(app.account?.name ?? '');
  let current = $state('');
  let pw = $state('');
  let pw2 = $state('');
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
  async function signOut(forget: boolean) {
    if (forget && !confirm('Forget this device? Everyone who uses it has to sign in again.')) return;
    await api.logout(forget);
    if (forget) dropCovers(true);
    location.reload();
  }
</script>

{#if app.account}
  <div transition:fold class="sp">
    <div class="group panel padded me">
      <button class="who" onclick={() => openPerson(app.account!)} aria-label="My page">
        <Avatar account={app.account} size={56} />
        <div>
          <b translate="no">{app.account.name}</b>
          <div class="dim small">{app.account.username} · {roleText[app.account.role]}</div>
        </div>
        <Icon name="forward" size={18} />
      </button>
      <label class="field"><span class="dim">Name</span>
        <input class="input" bind:value={name} maxlength="40" onchange={() => name.trim() && saveLook({ displayName: name.trim() })} />
      </label>
      <div class="colors">
        {#each avatarColors as c, i}
          <button class="dot" class:on={app.account.color === i} style="--c: {c}" onclick={() => saveLook({ color: i })} aria-label="Colour {i + 1}"></button>
        {/each}
      </div>
      {#if !tv.on}<button class="btn" onclick={() => app.navigate('/social/edit')}><Icon name="edit" size={18} />Picture, bio and who sees your page</button>{/if}
    </div>

    <h3>Notifications</h3>
    <Notifications />

    <h3>Password</h3>
    <form class="group panel padded" onsubmit={changePassword}>
      <input type="text" hidden autocomplete="username" value={app.account.username} readonly />
      <label class="field"><span class="dim">Current password</span><input class="input" type="password" bind:value={current} autocomplete="current-password" /></label>
      <div class="row2">
        <label class="field"><span class="dim">New password</span><input class="input" type="password" bind:value={pw} autocomplete="new-password" minlength="8" /></label>
        <label class="field"><span class="dim">Again</span><input class="input" type="password" bind:value={pw2} autocomplete="new-password" minlength="8" /></label>
      </div>
      <button class="btn" disabled={busy || !current || pw.length < 8 || !pw2}>Change password</button>
      <p class="dim small">Forgot it? An admin can reset it for you.</p>
    </form>

    <div class="group panel">
      <button class="srow" onclick={() => (app.switching = true)}><span class="ico"><Icon name="people" size={18} /></span><span class="stext"><span>Switch profile</span></span></button>
      <button class="srow" onclick={() => signOut(false)}><span class="ico"><Icon name="signout" size={18} /></span><span class="stext"><span>Sign out</span><span class="dim small">You stay on this device’s Who’s watching list. Coming back takes your password.</span></span></button>
      <button class="srow" onclick={() => signOut(true)}><span class="ico"><Icon name="x" size={18} /></span><span class="stext"><span>Forget this device</span><span class="dim small">Signs everyone out here and empties the list.</span></span></button>
    </div>
  </div>
{/if}

<style>
  .who {
    display: flex;
    align-items: center;
    gap: 14px;
    width: 100%;
    text-align: left;
  }
  .who > div { flex: 1; min-width: 0; }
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
</style>
