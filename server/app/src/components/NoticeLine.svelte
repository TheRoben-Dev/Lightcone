<script lang="ts">
  // One notification: who or what, in a sentence, and where it leads.
  import { ago } from '../lib/clips.svelte';
  import { app } from '../lib/store.svelte';
  import type { Notice } from '../lib/notices.svelte';
  import Avatar from './Avatar.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';

  let { n, fresh }: { n: Notice; fresh: boolean } = $props();
  const many = $derived(n.people.length + n.others > 1);
  const did = $derived(
    n.kind === 'like' ? (n.about === 'clip' ? 'liked your clip' : 'liked your review')
    : n.kind === 'comment' ? (n.about === 'clip' ? 'commented on your clip' : 'commented on your review')
    : n.kind === 'follow' ? 'follows you now'
    : n.kind === 'accepted' ? 'accepted your follow request'
    : n.kind === 'sent' ? 'sent you'
    : n.kind === 'joined' ? 'made an account'
    : n.kind === 'ready' ? 'is in Lightcone now'
    : n.kind === 'declined' ? 'won’t be added'
    : n.kind === 'upload' ? 'You can add movies and shows now'
    : 'The vote on what to remove is in',
  );
  const icon = $derived(n.kind === 'upload' ? 'upload' : n.kind === 'poll' ? 'disk' : 'film');
  const named = $derived(n.kind === 'ready' || n.kind === 'declined');
  function open() {
    if (n.kind === 'poll') return document.querySelector('.poll')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    app.notices = false;
    app.navigate(n.url);
  }
</script>

<button class="line" class:fresh onclick={open}>
  {#if n.people.length}<Avatar account={n.people[0]} size={42} />{:else}<span class="ico"><Icon name={icon} size={20} /></span>{/if}
  <span class="txt">
    <span class="say">
      {#if n.people.length}<b translate="no">{n.people[0].name}</b>{#if n.people[1]}{#if n.others}<span>, </span>{:else}<span>{' and '}</span>{/if}<b translate="no">{n.people[1].name}</b>{/if}{#if n.others}<span>{n.others === 1 ? ' and 1 other' : ` and ${n.others} others`}</span>{/if}{' '}{:else if named}<b translate="no">{n.title}</b>{' '}{/if}<span>{many && n.kind === 'follow' ? 'follow you now' : did}</span>{#if n.kind === 'sent'}{' '}<b translate="no">{n.title}</b>{/if}
    </span>
    {#if n.text}<span class="quote" class:all={n.kind === 'sent'} translate="no">{n.text}</span>{/if}
    <span class="dim s"><span>{ago(n.at)}</span>{#if n.about && n.title}<span translate="no">{n.title}</span>{/if}{#if n.kind === 'joined'}<span>See People to let them add movies and shows</span>{/if}</span>
  </span>
  {#if n.picture}<span class="pic" class:wide={n.about === 'clip'}><Cover src={n.picture} /></span>{/if}
  <span class="dot" aria-label={fresh ? 'New' : undefined}></span>
</button>

<style>
  .line { position: relative; width: 100%; display: flex; align-items: flex-start; gap: 12px; padding: 10px 20px 10px 8px; border-radius: var(--radius); text-align: left; }
  @media (hover: hover) { .line:hover { background: rgba(var(--text-rgb), 0.06); } }
  .ico { flex: none; display: grid; place-items: center; width: 42px; height: 42px; border-radius: 13px; background: color-mix(in srgb, var(--accent) 16%, transparent); color: var(--accent-text); }
  .txt { flex: 1; min-width: 0; display: grid; gap: 2px; }
  .say { font-size: 15px; line-height: 1.35; overflow-wrap: anywhere; }
  .say b { font-weight: 650; }
  .quote { font-size: 14px; line-height: 1.4; color: color-mix(in srgb, var(--text) 82%, transparent); display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; overflow-wrap: anywhere; }
  .quote.all { -webkit-line-clamp: none; line-clamp: none; }
  .s { font-size: 13px; }
  .s > span + span::before { content: '·'; margin: 0 5px; }
  .pic { flex: none; width: 34px; aspect-ratio: 2 / 3; border-radius: 5px; overflow: hidden; background: var(--panel-hi); }
  .pic.wide { width: 74px; aspect-ratio: 16 / 9; }
  .pic :global(img) { width: 100%; height: 100%; object-fit: cover; display: block; }
  .dot { position: absolute; right: 5px; top: 24px; width: 8px; height: 8px; border-radius: 50%; background: var(--accent); opacity: 0; transition: opacity 0.3s; }
  .fresh .dot { opacity: 1; }
</style>
