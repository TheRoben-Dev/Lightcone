<script lang="ts">
  // The signed-in account's initials on its colour; tapping it opens Who's watching?
  import { avatarColors, type Account } from '../lib/api';

  let { account, size = 32 }: { account: Account; size?: number } = $props();
  const initials = $derived(account.name.trim().split(/\s+/).map((w) => w[0]).slice(0, 2).join('').toUpperCase());
</script>

<span class="av" style="--c: {avatarColors[account.color % avatarColors.length]}; --s: {size}px" aria-hidden="true">{initials}</span>

<style>
  .av {
    display: inline-grid;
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
