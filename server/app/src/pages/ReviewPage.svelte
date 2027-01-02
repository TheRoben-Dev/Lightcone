<script lang="ts">
  // One review on a page of its own: where a copied link leads.
  import { app } from '../lib/store.svelte';
  import { social, socialApi, type Post, type Review } from '../lib/social.svelte';
  import { appear } from '../lib/motion';
  import Icon from '../components/Icon.svelte';
  import PostFeed from '../components/PostFeed.svelte';

  let { id }: { id: string } = $props();
  const find = () => {
    for (const l of Object.values(social.lists)) for (const p of l.posts) if (p.type === 'review' && p.review.id === id) return p.review;
    return null;
  };
  let error = $state('');
  // Likes and comments go to the lists, so it lives in one too.
  const key = $derived(`one|${id}`);
  const posts = $derived<Post[]>(social.lists[key]?.posts ?? []);
  const keep = (r: Review) => (social.lists = { ...social.lists, [`one|${id}`]: { posts: [{ type: 'review', review: r }], next: null } });
  // svelte-ignore state_referenced_locally
  const known = find();
  if (known) keep(known);
  $effect(() => {
    void app.dirty;
    socialApi.review(id).then((r) => { keep(r); social.put(r); error = ''; }).catch((e) => { error = (e as Error).message; social.drop(id); });
  });
</script>

<div class="top"><button class="btn ghost" onclick={() => app.back('/social')}><Icon name="back" />Back</button></div>
{#if error && !posts.length}<div in:appear class="empty"><p>{error}</p><button class="btn" onclick={() => app.navigate('/social', true)}>Go to Social</button></div>{/if}
<PostFeed {posts} />

<style>
  .top { padding: calc(10px + var(--safe-top)) var(--gutter) 8px; }
  .top .btn { margin-left: -12px; padding: 0 12px; }
  .empty { display: grid; justify-items: center; gap: 14px; padding: 12vh var(--gutter); text-align: center; }
</style>
