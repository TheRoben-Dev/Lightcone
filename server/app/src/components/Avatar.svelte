<script lang="ts">
  // A person: their picture, or their initials on their colour.
  import { avatarColors } from '../lib/api';

  let { account, size = 32 }: { account: { name: string; color: number; picture?: string | null }; size?: number } = $props();
  let broken = $state<string | null | undefined>(null);
  const initials = $derived(account.name.trim().split(/\s+/).map((w) => w[0]).slice(0, 2).join('').toUpperCase());
</script>

<span class="av" style="--c: {avatarColors[account.color % avatarColors.length]}; --s: {size}px" aria-hidden="true" translate="no">{#if account.picture && account.picture !== broken}<img src={account.picture} alt="" decoding="async" onerror={() => (broken = account.picture)} />{:else}{initials}{/if}</span>

<style>
  img { display: block; width: 100%; height: 100%; object-fit: cover; }
  .av {
    overflow: hidden;
    display: inline-grid;
    grid-template: 100% / 100%;
    place-items: center;
    width: var(--s);
    height: var(--s);
    flex: none;
    border-radius: calc(var(--s) * 0.3);
    background: linear-gradient(150deg, color-mix(in srgb, var(--c) 92%, white), color-mix(in srgb, var(--c) 70%, black));
    color: rgba(0, 0, 0, 0.62);
    font-size: calc(var(--s) * 0.4);
    font-weight: 800;
    letter-spacing: 0;
  }
</style>
