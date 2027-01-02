<script lang="ts">
  // What a title takes up and how much it is watched, under its name.
  import { locale } from '../lib/i18n.svelte';
  import { fmtBytes } from '../lib/uploads.svelte';
  import type { SpaceTitle } from '../lib/notices.svelte';

  let { t, plain = false }: { t: SpaceTitle; /** Just its size, not what deleting it would free. */ plain?: boolean } = $props();
  const day = (d: string) => new Date(d).toLocaleDateString(locale(), { dateStyle: 'medium' });
</script>

<span class="f"><b>{!t.size ? 'Size unknown' : plain ? fmtBytes(t.size) : t.removed ? `Freed ${fmtBytes(t.size)}` : `Frees ${fmtBytes(t.size)}`}</b><span>{t.kind === 'movie' ? 'Movie' : t.episodes === 1 ? '1 episode' : `${t.episodes} episodes`}</span>{#if t.year}<span translate="no">{t.year}</span>{/if}</span>
<span class="f dim">
  {#if !t.people}<span>Nobody has watched it</span>{#if t.added}<span>Added {day(t.added)}</span>{/if}
  {:else}
    <span>{t.people === 1 ? 'Watched by 1 person' : `Watched by ${t.people} people`}</span><span>{t.plays === 1 ? '1 play' : `${t.plays} plays`}</span>{#if t.last}<span>Last {day(t.last)}</span>{/if}{#if t.midway}<span>{t.midway === 1 ? '1 person is midway' : `${t.midway} people are midway`}</span>{/if}
  {/if}
</span>

<style>
  .f { font-size: 13px; line-height: 1.4; }
  .f b { font-weight: 650; color: var(--accent-text); }
  .f > * { display: inline-block; }
  /* The dot ends a part, so a line never starts with one. */
  .f > *:not(:last-child)::after { content: '·'; margin: 0 5px; color: var(--dim); font-weight: 400; }
</style>
