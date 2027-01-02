<script lang="ts">
  // One notification: who or what, in a sentence, and where it leads.
  import { ago, clipsApi, clipView } from '../lib/clips.svelte';
  import { awardOf } from '../lib/awards.svelte';
  import { fold } from '../lib/motion';
  import AwardArt from './AwardArt.svelte';
  import { app } from '../lib/store.svelte';
  import { notices, PROBLEMS, type Notice } from '../lib/notices.svelte';
  import Avatar from './Avatar.svelte';
  import Cover from './Cover.svelte';
  import Icon from './Icon.svelte';
  import ReportCard from './ReportCard.svelte';

  let { n, fresh }: { n: Notice; fresh: boolean } = $props();
  const many = $derived(n.people.length + n.others > 1);
  const shot = $derived(n.about === 'screenshot');
  const scene = $derived(n.about === 'scene');
  const did = $derived(
    n.kind === 'like' ? (n.about === 'clip' ? 'liked your clip' : shot ? 'liked your screenshot' : scene ? 'liked your scene' : 'liked your review')
    : n.kind === 'comment' ? (n.about === 'clip' ? 'commented on your clip' : shot ? 'commented on your screenshot' : scene ? 'commented on your scene' : 'commented on your review')
    : n.kind === 'follow' ? 'follows you now'
    : n.kind === 'accepted' ? 'accepted your follow request'
    : n.kind === 'guess' ? 'rated'
    : n.kind === 'reply' ? 'answered your comment'
    : n.kind === 'mention' ? 'mentioned you'
    : n.kind === 'award' ? (n.about === 'clip' ? 'gave your clip an award' : shot ? 'gave your screenshot an award' : scene ? 'gave your scene an award' : n.about === 'review' ? 'gave your review an award' : 'gave your comment an award')
    : n.kind === 'tagged' ? (shot ? 'tagged you in a screenshot' : 'tagged you in a clip')
    : n.kind === 'helper' ? 'asked you to add to'
    : n.kind === 'listed' ? 'added to'
    : n.kind === 'listfollow' ? (many ? 'follow your list' : 'follows your list')
    : n.kind === 'joined' ? 'made an account'
    : n.kind === 'ready' ? 'is in Lightcone now'
    : n.kind === 'declined' ? 'won’t be added'
    : n.kind === 'upload' ? 'You can add movies and shows now'
    : n.kind === 'pollnew' ? 'opened a poll on what to remove'
    : n.kind === 'wish' ? 'would like'
    : n.kind === 'checkup' ? 'Some files in the library won’t play right'
    : n.kind === 'report' ? PROBLEMS.find((p) => p.id === n.report?.problem)?.said ?? 'reported a problem in'
    : n.kind === 'fixed' ? 'is fixed. Thanks for telling us.'
    : n.kind === 'pollsoon' ? 'The poll on what to remove ends within a day'
    : 'The vote on what to remove is in',
  );
  /** The title ends the sentence. */
  const after = $derived(['guess', 'helper', 'listed', 'listfollow', 'wish', 'report'].includes(n.kind));
  let busy = $state(false);
  async function answer(state: 'shown' | 'quiet') {
    busy = true;
    try {
      clipView.put(await clipsApi.answerTag(n.asks!, state));
      app.notify(state === 'shown' ? shot ? 'The screenshot is on your page too' : 'The clip is on your page too' : 'It stays off your page', 'good');
      await notices.refresh();
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
  const icon = $derived(n.kind === 'upload' ? 'upload' : n.kind === 'checkup' ? 'checkup' : n.kind.startsWith('poll') ? 'ballot' : 'film');
  const named = $derived(n.kind === 'ready' || n.kind === 'declined' || n.kind === 'fixed');
  function open() {
    app.notices = false;
    app.navigate(n.url);
  }
</script>

<button class="line" class:fresh onclick={open}>
  {#if n.people.length}<Avatar account={n.people[0]} size={42} />{:else}<span class="ico"><Icon name={icon} size={20} /></span>{/if}
  <span class="txt">
    <span class="say">
      {#if n.people.length}<b translate="no">{n.people[0].name}</b>{#if n.people[1]}{#if n.others}<span>, </span>{:else}<span>{' and '}</span>{/if}<b translate="no">{n.people[1].name}</b>{/if}{#if n.others}<span>{n.others === 1 ? ' and 1 other' : ` and ${n.others} others`}</span>{/if}{' '}{:else if named}<b translate="no">{n.title}</b>{' '}{/if}<span>{many && n.kind === 'follow' ? 'follow you now' : did}</span>{#if after}{' '}<b translate="no">{n.title}</b>{/if}
    </span>
    {#if n.kind === 'checkup' || n.kind === 'guess'}<span class="quote">{n.text}</span>{:else if n.text}<span class="quote" translate="no">{n.text}</span>{/if}
    <span class="dim s"><span>{ago(n.at)}</span>{#if n.award}<span>{awardOf(n.award)?.name}</span>{/if}{#if n.about && n.title}<span translate="no">{n.title}</span>{/if}{#if n.voted != null}<span>{n.voted ? 'You’ve voted' : 'You haven’t voted yet'}</span>{/if}{#if n.kind === 'joined'}<span>See People to let them add movies and shows</span>{/if}</span>
  </span>
  {#if n.award}<AwardArt kind={n.award} size={46} />{:else if n.picture}<span class="pic" class:wide={n.about === 'clip' || shot || scene}><Cover src={n.picture} /></span>{/if}
  <span class="dot" aria-label={fresh ? 'New' : undefined}></span>
</button>
{#if n.asks}<div transition:fold class="asks"><button class="btn primary" disabled={busy} onclick={() => answer('shown')}>Show it on my page</button><button class="btn" disabled={busy} onclick={() => answer('quiet')}>Not on my page</button></div>{/if}
{#if n.report}<ReportCard r={n.report} />{/if}

<style>
  .asks { display: flex; flex-wrap: wrap; gap: 8px; padding: 0 20px 12px 62px; }
  .asks .btn { min-height: 40px; padding: 0 14px; font-size: 14px; }
  .line { position: relative; width: 100%; display: flex; align-items: flex-start; gap: 12px; padding: 10px 20px 10px 8px; border-radius: var(--radius); text-align: left; }
  @media (hover: hover) { .line:hover { background: rgba(var(--text-rgb), 0.06); } }
  .ico { flex: none; display: grid; place-items: center; width: 42px; height: 42px; border-radius: 13px; background: color-mix(in srgb, var(--accent) 16%, transparent); color: var(--accent-text); }
  .txt { flex: 1; min-width: 0; display: grid; gap: 2px; }
  .say { font-size: 15px; line-height: 1.35; overflow-wrap: anywhere; }
  .say b { font-weight: 650; }
  .quote { font-size: 14px; line-height: 1.4; color: color-mix(in srgb, var(--text) 82%, transparent); display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; overflow-wrap: anywhere; }
  .s { font-size: 13px; }
  .s > span + span::before { content: '·'; margin: 0 5px; }
  .pic { flex: none; width: 34px; aspect-ratio: 2 / 3; border-radius: 5px; overflow: hidden; background: var(--panel-hi); }
  .pic.wide { width: 74px; aspect-ratio: 16 / 9; }
  .pic :global(img) { width: 100%; height: 100%; object-fit: cover; display: block; }
  .dot { position: absolute; right: 5px; top: 24px; width: 8px; height: 8px; border-radius: 50%; background: var(--accent); opacity: 0; transition: opacity 0.3s; }
  .fresh .dot { opacity: 1; }
</style>
