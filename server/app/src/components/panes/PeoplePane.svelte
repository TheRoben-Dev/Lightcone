<script lang="ts">
  // Everyone in the household. Each account gets its own watchlist, progress, ticket box and
  // settings; Kids accounts only see titles up to the age rating chosen here.
  import { fold } from '../../lib/motion';
  import { get, post, put, del, type Account } from '../../lib/api';
  import { app } from '../../lib/store.svelte';
  import Avatar from '../Avatar.svelte';
  import Icon from '../Icon.svelte';
  import Sheet from '../Sheet.svelte';

  let people = $state<Account[]>([]);
  const load = async () => (people = await get<Account[]>('/api/admin/accounts'));
  load();

  type Form = { id?: string; username: string; displayName: string; password: string; role: string; maxRating: number; pin: string; mayUpload: boolean };
  let form = $state<Form | null>(null);
  let busy = $state(false);

  const ratings = [
    { value: 7, label: 'Up to 7 (G, U, PG in most places)' },
    { value: 11, label: 'Up to 11' },
    { value: 13, label: 'Up to 13 (PG-13)' },
    { value: 15, label: 'Up to 15' },
  ];
  const roleNames: Record<string, string> = { owner: 'Owner', admin: 'Admin', member: 'Member', kids: 'Kids' };

  function add() {
    form = { username: '', displayName: '', password: '', role: 'member', maxRating: 7, pin: '', mayUpload: true };
  }
  function edit(a: Account) {
    form = { id: a.id, username: a.username, displayName: a.name, password: '', role: a.role, maxRating: a.maxRating ?? 7, pin: '', mayUpload: a.mayUpload };
  }
  async function save(e: Event) {
    e.preventDefault();
    if (!form) return;
    busy = true;
    try {
      const body = {
        username: form.username,
        displayName: form.displayName || form.username,
        password: form.password || null,
        role: form.role,
        maxRating: form.role === 'kids' ? form.maxRating : null,
        pin: form.pin || null,
        mayUpload: form.role === 'kids' ? false : form.mayUpload,
      };
      if (form.id) await put(`/api/admin/accounts/${form.id}`, body);
      else await post('/api/admin/accounts', body);
      form = null;
      load();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  async function remove() {
    if (!form?.id) return;
    if (!confirm(`Remove ${form.displayName}? Their watchlist, progress, settings and private clips go too. Media stays.`)) return;
    try {
      await del(`/api/admin/accounts/${form.id}`);
      form = null;
      load();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    }
  }
</script>

<div class="sp">
  <div class="group panel">
    {#each people as a (a.id)}
      <button transition:fold class="srow" onclick={() => edit(a)}>
        <Avatar account={a} size={36} />
        <span class="stext">
          <span translate="no">{a.name}{#if a.id === app.account?.id}<span transition:fold class="tag">You</span>{/if}</span>
          <span class="dim small">{roleNames[a.role]}{a.role === 'kids' && a.maxRating ? ` · up to ${a.maxRating}` : ''}{a.hasPin ? ' · PIN' : ''}{!a.hasPassword ? ' · no password' : ''}</span>
        </span>
        <Icon name="forward" size={16} />
      </button>
    {/each}
    <button class="srow" onclick={add}><span class="ico"><Icon name="plus" size={18} /></span><span class="stext"><span>Add someone</span></span></button>
  </div>
  <p class="dim small note">Someone without a password signs in on a device you pair for them (Settings › Devices › New pairing code), then picks themselves on Who’s watching.</p>
</div>

<Sheet open={!!form} onclose={() => (form = null)} wide title={form?.id ? `Edit ${form.displayName}` : 'Add someone'}>
  {#if form}
    <form transition:fold class="sp sheet" onsubmit={save}>
      <div class="row2">
        <label class="field"><span class="dim">Name</span><input class="input" bind:value={form.displayName} maxlength="40" placeholder="Shown on Who’s watching" /></label>
        <label class="field"><span class="dim">User name</span><input class="input" bind:value={form.username} maxlength="32" autocapitalize="off" spellcheck="false" disabled={!!form.id} required /></label>
      </div>
      {#if form.role !== 'owner'}
        <div transition:fold class="seg" role="radiogroup">
          {#each ['member', 'kids', 'admin'] as r}
            <button transition:fold type="button" class:on={form.role === r} onclick={() => (form!.role = r)}>{roleNames[r]}</button>
          {/each}
        </div>
      {/if}
      {#if form.role === 'kids'}
        <label transition:fold class="field"><span class="dim">Age rating</span>
          <select class="input" bind:value={form.maxRating}>
            {#each ratings as r}<option value={r.value}>{r.label}</option>{/each}
          </select>
          <span class="dim small">Titles without a rating are hidden too.</span>
        </label>
      {/if}
      <div class="row2">
        <label class="field"><span class="dim">{form.id ? 'New password (optional)' : 'Password (optional)'}</span><input class="input" type="password" bind:value={form.password} autocomplete="new-password" /></label>
        <label class="field"><span class="dim">PIN (optional)</span><input class="input" bind:value={form.pin} inputmode="numeric" maxlength="4" type="password" autocomplete="off" placeholder="4 digits" /></label>
      </div>
      {#if form.role === 'member' || form.role === 'admin'}
        <label transition:fold class="check"><input type="checkbox" bind:checked={form.mayUpload} /> May add media</label>
      {/if}
      <div class="btns">
        <button class="btn primary" disabled={busy || !form.username}>{form.id ? 'Save' : 'Add'}</button>
        {#if form.id && form.role !== 'owner' && form.id !== app.account?.id}
          <button transition:fold type="button" class="btn ghost" onclick={remove}><Icon name="trash" size={18} />Remove</button>
        {/if}
      </div>
    </form>
  {/if}
</Sheet>

<style>
  .note {
    margin: 0 4px;
    line-height: 1.45;
  }
  .sheet {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 0 2px 4px;
  }
  .check {
    display: flex;
    align-items: center;
    gap: 10px;
    font-size: 15px;
  }
  .check input {
    width: 20px;
    height: 20px;
    accent-color: var(--accent);
  }
  select.input {
    appearance: auto;
  }
</style>
