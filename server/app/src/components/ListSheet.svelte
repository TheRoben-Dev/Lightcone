<script lang="ts">
  // Making a shared list, or changing one: its name, a line about it, and who may add to it.
  import { listsApi, type SharedList } from '../lib/social.svelte';
  import { app } from '../lib/store.svelte';
  import PeoplePicker from './PeoplePicker.svelte';
  import Sheet from './Sheet.svelte';

  let { open, list = null, collection, name: first = '', onclose, ondone }: { open: boolean; list?: SharedList | null; /** A collection of your own it is made from. */ collection?: string; name?: string; onclose: () => void; ondone: (l: SharedList) => void } = $props();
  let name = $state('');
  let about = $state('');
  let helpers = $state<string[]>([]);
  let busy = $state(false);
  $effect(() => {
    if (!open) return;
    name = list?.name ?? first;
    about = list?.about ?? '';
    helpers = list?.helpers.map((h) => h.id) ?? [];
  });
  async function save(e: Event) {
    e.preventDefault();
    if (busy || !name.trim()) return;
    busy = true;
    try {
      ondone(list ? await listsApi.edit(list.id, { name, about, helpers }) : await listsApi.make({ name, about, helpers, collection }));
      app.dirty++;
    } catch (err) {
      app.notify((err as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

<Sheet {open} {onclose} title={list ? 'Edit the list' : collection ? 'Share with friends' : 'New shared list'}>
  <form onsubmit={save}>
    {#if collection}<p class="dim">It becomes a shared list, found under Social › Lists. You can make it a collection of your own again any time.</p>{/if}
    <label><span class="dim">Name</span><input class="input" maxlength="80" placeholder="Best heist films" bind:value={name} /></label>
    <label><span class="dim">What it’s about</span><textarea class="input" rows="2" maxlength="300" placeholder="Optional" bind:value={about}></textarea></label>
    <div><span class="dim cap">Who may add to it, besides you</span><PeoplePicker bind:to={helpers} had={list?.helpers ?? []} most={50} seers none="Follow someone first, or let them follow you. Then you can let them add to it." /></div>
    <p class="dim small">Everyone who can see your page can see and follow it.</p>
    <button class="btn primary" disabled={busy || !name.trim()}>{list ? 'Save' : 'Share the list'}</button>
  </form>
</Sheet>

<style>
  form, label { display: grid; gap: 14px; }
  label { gap: 6px; font-size: 14px; }
  p { margin: 0; line-height: 1.45; }
  .cap { display: block; margin-bottom: 4px; font-size: 14px; }
  .small { font-size: 13.5px; }
  textarea.input { padding: 11px 14px; line-height: 1.45; resize: vertical; min-height: 64px; }
</style>
