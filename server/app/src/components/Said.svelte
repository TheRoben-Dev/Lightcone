<script lang="ts">
  // What someone wrote, with the people named in it as links to their pages.
  import { openPerson, type Named } from '../lib/social.svelte';

  let { text, mentions, link }: { text: string; mentions: Named[]; /** Not inside another button. */ link: boolean } = $props();
  const parts = $derived.by(() => {
    if (!mentions.length) return [{ s: text, who: null as Named | null }];
    const by = new Map(mentions.map((m) => [m.word.toLowerCase(), m]));
    const words = mentions.map((m) => m.word.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).sort((a, b) => b.length - a.length);
    return text.split(new RegExp(`(@(?:${words.join('|')}))(?![a-z0-9_])`, 'gi')).map((s) => ({ s, who: s.startsWith('@') ? by.get(s.slice(1).toLowerCase()) ?? null : null }));
  });
</script>

{#each parts as p}{#if p.who && link}<button class="who" onclick={() => openPerson(p.who!)} title={p.who.name}>{p.s}</button>{:else if p.who}<b class="who">{p.s}</b>{:else}{p.s}{/if}{/each}

<style>
  .who { display: inline; min-height: 0; padding: 0; font: inherit; font-weight: 650; color: var(--accent-text); }
  @media (hover: hover) { button.who:hover { text-decoration: underline; text-underline-offset: 3px; } }
</style>
