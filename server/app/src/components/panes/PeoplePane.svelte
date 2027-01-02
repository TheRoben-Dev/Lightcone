<script lang="ts">
  // Everyone with an account, for admins: who they are, when they were here, and a way back in for
  // someone who forgot their password. People make their own accounts; adding one here works too.
  import { appear, flow, fold } from '../../lib/motion';
  import { get, post, put, del, type Account } from '../../lib/api';
  import { qualities } from '../../lib/quality';
  import { ago, copyText, fold as plain } from '../../lib/clips.svelte';
  import { locale } from '../../lib/i18n.svelte';
  import { app } from '../../lib/store.svelte';
  import { openPerson } from '../../lib/social.svelte';
  import Avatar from '../Avatar.svelte';
  import Icon from '../Icon.svelte';
  import Sheet from '../Sheet.svelte';

  type User = Account & { signedUp: boolean; devices: number; lastSeen?: string | null; libraries?: string[] | null };
  let libs = $state.raw<{ id: string; name: string }[]>([]);
  get<{ id: string; name: string }[]>('/api/admin/libraries').then((l) => (libs = l)).catch(() => {});
  let people = $state<User[] | null>(null);
  const load = async () => {
    try {
      people = await get<User[]>('/api/admin/accounts');
    } catch (e) {
      app.notify((e as Error).message, 'error');
    }
  };
  load();
  let q = $state('');
  let sort = $state<'name' | 'seen' | 'new'>('name');
  const shown = $derived.by(() => {
    const words = plain(q).split(/\s+/).filter(Boolean);
    const list = (people ?? []).filter((a) => words.every((w) => plain(`${a.name} ${a.username}`).includes(w)));
    if (sort === 'seen') return list.sort((a, b) => (b.lastSeen ?? '').localeCompare(a.lastSeen ?? ''));
    if (sort === 'new') return list.sort((a, b) => (b.created ?? '').localeCompare(a.created ?? ''));
    return list.sort((a, b) => a.name.localeCompare(b.name));
  });
  /** Neither a password nor a PIN, and signed in nowhere: only an admin can let them in. */
  const stuck = $derived((people ?? []).filter((a) => !a.hasPassword && !a.hasPin && !a.devices));
  const waiting = $derived((people ?? []).filter((a) => a.needsPassword && !stuck.includes(a)));

  type Form = { id?: string; username: string; displayName: string; password: string; role: string; maxRating: number; mayUpload: boolean; maxQuality: string; /** Null: all of them, also new ones. */ libraries: string[] | null };
  let form = $state<Form | null>(null);
  const edited = $derived(people?.find((a) => a.id === form?.id) ?? null);
  let busy = $state(false);

  const ratings = [
    { value: 7, label: 'Up to 7 (G, U, PG in most places)' },
    { value: 11, label: 'Up to 11' },
    { value: 13, label: 'Up to 13 (PG-13)' },
    { value: 15, label: 'Up to 15' },
  ];
  const roleNames: Record<string, string> = { owner: 'Owner', admin: 'Admin', member: 'Member', kids: 'Kids' };
  const day = (s: string) => new Date(s).toLocaleDateString(locale(), { day: 'numeric', month: 'short', year: 'numeric' });
  const standing = (a: User) => (a.hasPin && !a.hasPassword ? 'Still has a PIN' : !a.hasPassword ? 'No password' : a.needsPassword ? 'Has a password from an admin' : '');
  /** Only the owner may touch another admin, and your own password is changed under Your account. */
  const mayReset = (a: User) => a.id !== app.account?.id && a.role !== 'owner' && (a.role !== 'admin' || app.account?.role === 'owner');

  function add() {
    form = { username: '', displayName: '', password: '', role: 'member', maxRating: 7, mayUpload: false, maxQuality: 'original', libraries: null };
  }
  function edit(a: User) {
    form = { id: a.id, username: a.username, displayName: a.name, password: '', role: a.role, maxRating: a.maxRating ?? 7, mayUpload: a.mayUpload, maxQuality: a.maxQuality ?? 'original', libraries: a.libraries ? [...a.libraries] : null };
  }
  async function run(go: () => Promise<unknown>) {
    busy = true;
    try {
      await go();
      form = null;
      await load();
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  function save(e: Event) {
    e.preventDefault();
    const f = form;
    if (!f) return;
    const body = {
      username: f.username,
      displayName: f.displayName || f.username,
      role: f.role,
      maxRating: f.role === 'kids' ? f.maxRating : null,
      mayUpload: f.role === 'kids' ? false : f.mayUpload,
      maxQuality: f.maxQuality,
      allLibraries: !f.libraries,
      libraries: f.libraries,
    };
    void run(() => (f.id ? put(`/api/admin/accounts/${f.id}`, body) : post('/api/admin/accounts', { ...body, password: f.password })));
  }
  function remove() {
    const f = form;
    if (!f?.id || !confirm(`Remove ${f.displayName}? Their watchlist, progress, settings, reviews and private clips go too. Media stays.`)) return;
    void run(() => del(`/api/admin/accounts/${f.id}`));
  }

  let given = $state<{ name: string; username: string; password: string } | null>(null);
  function reset() {
    const a = edited;
    if (!a || !confirm(`Reset ${a.name}’s password? They’re signed out everywhere, and get in with a new one you give them.`)) return;
    void run(async () => {
      const r = await post<{ password: string }>(`/api/admin/accounts/${a.id}/reset`);
      given = { name: a.name, username: a.username, password: r.password };
    });
  }
  async function copy() {
    if (given && (await copyText(given.password))) app.notify('Copied', 'good');
  }
</script>

<div class="sp">
  {#if waiting.length}
    <div transition:fold class="group panel padded warn"><Icon name="lock" size={19} /><p>{waiting.length === 1 ? '1 person has no password of their own yet. They pick one the next time they’re here.' : `${waiting.length} people have no password of their own yet. They pick one the next time they’re here.`}</p></div>
  {/if}
  {#each stuck as a (a.id)}
    <div transition:fold class="group panel padded warn"><Icon name="lock" size={19} /><p><b translate="no">{a.name}</b> <span>has no password and isn’t signed in anywhere. Reset the password and give them the new one.</span></p></div>
  {/each}
  {#if (people?.length ?? 0) > 5}
    <div in:appear class="tools">
      <label class="find"><Icon name="search" size={18} /><input class="input" type="search" placeholder="Search people" aria-label="Search people" bind:value={q} /></label>
      <div class="seg" role="radiogroup" aria-label="Sort by">
        {#each [['name', 'Name'], ['seen', 'Last here'], ['new', 'Newest']] as const as [id, label]}<button type="button" role="radio" aria-checked={sort === id} class:on={sort === id} onclick={() => (sort = id)}>{label}</button>{/each}
      </div>
    </div>
  {/if}
  <div class="group panel" use:flow>
    {#each shown as a (a.id)}
      <button class="srow" onclick={() => edit(a)}>
        <Avatar account={a} size={40} />
        <span class="stext">
          <span><span translate="no">{a.name}</span>{#if a.id === app.account?.id}<span class="tag">You</span>{/if}{#if standing(a)}<span class="tag hot">{standing(a)}</span>{/if}</span>
          <span class="dim small facts"><span translate="no">{a.username}</span><span>{roleNames[a.role]}</span>{#if a.role === 'member' && a.mayUpload}<span>Adds movies and shows</span>{/if}{#if a.role === 'kids' && a.maxRating}<span>up to {a.maxRating}</span>{/if}{#if a.maxQuality}<span>up to {qualities.find((x) => x.value === a.maxQuality)?.label.split(' · ')[0]}</span>{/if}{#if a.libraries}<span>{a.libraries.length ? `sees ${a.libraries.map((id) => libs.find((l) => l.id === id)?.name).filter(Boolean).join(', ') || 'no library'}` : 'sees no library'}</span>{/if}{#if a.created}<span>{a.signedUp ? 'Joined' : 'Added'} {day(a.created)}</span>{/if}<span>{a.lastSeen ? `Here ${ago(a.lastSeen)}` : 'Not signed in anywhere'}</span>{#if a.devices > 1}<span>{a.devices} devices</span>{/if}</span>
        </span>
        <Icon name="forward" size={16} />
      </button>
    {/each}
    {#if people && !shown.length}<p class="dim none">Nobody matches.</p>{/if}
    <button class="srow" onclick={add}><span class="ico"><Icon name="plus" size={18} /></span><span class="stext"><span>Add someone</span></span></button>
  </div>
  <p class="dim small note">Anyone who can open this site can make their own account on the sign-in page. New accounts can share game clips, but add movies and shows only once an admin allows it.</p>
</div>

<Sheet open={!!form} onclose={() => (form = null)} wide title={form?.id ? `Edit ${form.displayName}` : 'Add someone'}>
  {#if form}
    <form class="sp sheet" onsubmit={save}>
      <div class="row2">
        <label class="field"><span class="dim">Name</span><input class="input" bind:value={form.displayName} maxlength="40" /></label>
        <label class="field"><span class="dim">User name</span><input class="input" bind:value={form.username} maxlength="32" autocapitalize="off" spellcheck="false" disabled={!!form.id} required /></label>
      </div>
      {#if !form.id}
        <label class="field"><span class="dim">Password to start with</span><input class="input" type="text" autocapitalize="off" spellcheck="false" bind:value={form.password} autocomplete="off" minlength="8" required />
          <span class="dim small">They pick their own the first time they sign in.</span>
        </label>
      {/if}
      {#if form.role !== 'owner'}
        <div class="seg" role="radiogroup">
          {#each ['member', 'kids', 'admin'] as r}
            <button type="button" class:on={form.role === r} onclick={() => (form!.role = r)}>{roleNames[r]}</button>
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
      {#if form.role === 'member' || form.role === 'admin'}
        <label transition:fold class="check"><input type="checkbox" bind:checked={form.mayUpload} /> May add movies and shows</label>
      {/if}
      {#if form.role === 'member' || form.role === 'kids'}
        <div transition:fold class="limits">
          <label class="field"><span class="dim">Best streaming quality</span>
            <select class="input" bind:value={form.maxQuality}>{#each qualities as x}<option value={x.value}>{x.value === 'original' ? 'No limit' : x.label}</option>{/each}</select>
            {#if form.maxQuality !== 'original'}<span transition:fold class="dim small">Bigger files are converted for them, which keeps the server busy while they watch.</span>{/if}
          </label>
          <label class="check"><input type="checkbox" checked={!form.libraries} onchange={(e) => (form!.libraries = e.currentTarget.checked ? null : libs.map((l) => l.id))} /> Sees every library</label>
          {#if form.libraries}
            <div transition:fold class="libs">
              {#each libs as l (l.id)}<label class="check"><input type="checkbox" value={l.id} bind:group={form.libraries} /> <span translate="no">{l.name}</span></label>{/each}
              <span class="dim small">A library you add later stays hidden for them until you tick it here.</span>
            </div>
          {/if}
        </div>
      {/if}
      <div class="btns">
        <button class="btn primary" disabled={busy || !form.username || (!form.id && form.password.length < 8)}>{form.id ? 'Save' : 'Add'}</button>
        {#if edited}<button type="button" class="btn" onclick={() => { const who = edited!; form = null; openPerson(who); }}><Icon name="user" size={18} />See their page</button>{/if}
        {#if edited && mayReset(edited)}
          <button type="button" class="btn" disabled={busy} onclick={reset}><Icon name="lock" size={18} />Reset password</button>
          <button type="button" class="btn ghost" disabled={busy} onclick={remove}><Icon name="trash" size={18} />Remove</button>
        {/if}
      </div>
    </form>
  {/if}
</Sheet>

<Sheet open={!!given} onclose={() => (given = null)} title="New password">
  {#if given}
    <div class="given">
      <p>Give this to <b translate="no">{given.name}</b>. It only shows now.</p>
      <div class="pw" translate="no">{given.password}</div>
      <p class="dim small">User name: <b translate="no">{given.username}</b>. They pick their own password right after signing in with it.</p>
      <div class="btns"><button class="btn primary" onclick={copy}>Copy password</button><button class="btn ghost" onclick={() => (given = null)}>Done</button></div>
    </div>
  {/if}
</Sheet>

<style>
  .note { margin: 0 4px; line-height: 1.45; }
  :global(.sp .group.padded).warn { flex-direction: row; align-items: center; }
  .warn :global(svg) { flex: none; color: var(--accent-text); }
  .warn p { margin: 0; font-size: 14.5px; line-height: 1.4; }
  .tools { margin-bottom: 12px; display: flex; flex-wrap: wrap; gap: 10px; align-items: center; }
  .find { position: relative; flex: 1 1 200px; color: var(--dim); }
  .find :global(svg) { position: absolute; left: 13px; top: 13px; pointer-events: none; }
  .find .input { min-height: 44px; padding-left: 40px; color: var(--text); font-size: 16px; }
  .facts { display: flex; flex-wrap: wrap; }
  .facts > span:not(:last-child)::after { content: '·'; margin: 0 6px; }
  .tag.hot { background: rgba(var(--accent-rgb), 0.2); color: var(--accent-text); }
  .none { margin: 0; padding: 18px 16px; }
  .sheet { display: flex; flex-direction: column; gap: 12px; padding: 0 2px 4px; }
  .limits, .libs { display: flex; flex-direction: column; gap: 12px; }
  .libs { padding-left: 30px; }
  .check { display: flex; align-items: center; gap: 10px; font-size: 15px; }
  .check input { width: 20px; height: 20px; accent-color: var(--accent); }
  select.input { appearance: auto; }
  .given { display: grid; gap: 14px; }
  .given p { margin: 0; line-height: 1.45; }
  .pw { padding: 16px; border-radius: var(--radius); background: var(--panel-hi); font-family: ui-monospace, Menlo, monospace; font-size: 26px; letter-spacing: 0.08em; text-align: center; user-select: all; }
</style>
