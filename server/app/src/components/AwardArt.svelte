<script lang="ts">
  // The awards, drawn. A round medal with film holes for the cinema ones, a six-sided badge for the game ones.
  import { awardOf } from '../lib/awards.svelte';
  let { kind, size = 24 }: { kind: string; size?: number } = $props();
  const a = $derived(awardOf(kind));
  const uid = $props.id();
  const holes = Array.from({ length: 16 }, (_, i) => [32 + 28 * Math.cos((i * Math.PI) / 8), 32 + 28 * Math.sin((i * Math.PI) / 8)]);
</script>

{#if a}
  <svg width={size} height={size} viewBox="0 0 64 64" aria-hidden="true">
    <defs>
      <linearGradient id="{uid}m" x1="0.15" y1="0" x2="0.85" y2="1"><stop offset="0" stop-color={a.tone[0]} /><stop offset="1" stop-color={a.tone[1]} /></linearGradient>
      <radialGradient id="{uid}d" cx="0.4" cy="0.25" r="0.95"><stop offset="0" stop-color={a.tone[1]} /><stop offset="1" stop-color="#120d18" /></radialGradient>
    </defs>
    {#if a.game}
      <path d="M32 1.5 58.5 16.700v30.600L32 62.5 5.5 47.300V16.700z" fill="url(#{uid}m)" stroke="url(#{uid}m)" stroke-width="2.5" stroke-linejoin="round" />
      <path d="M32 7 53.7 19.500v25L32 57 10.3 44.500v-25z" fill="url(#{uid}d)" stroke="#000" stroke-opacity="0.35" />
      <path d="M32 7 53.7 19.500v4L32 11 10.3 23.500v-4z" fill="#fff" opacity="0.16" />
    {:else}
      <circle cx="32" cy="32" r="31" fill="url(#{uid}m)" />
      {#each holes as [x, y]}<circle cx={x} cy={y} r="1.7" fill={a.tone[1]} opacity="0.75" />{/each}
      <circle cx="32" cy="32" r="24.5" fill="url(#{uid}d)" stroke="#000" stroke-opacity="0.35" />
      <path d="M9 26a24.5 24.5 0 0 1 46 0 27 24 0 0 0-46 0z" fill="#fff" opacity="0.16" />
    {/if}

    {#if kind === 'ovation'}
      <path d="M13 17h38v4H13z" fill="#e9a93a" />
      <path d="M14 21h9c0 10-2 18-8 25-1-4-1.5-20-1-25zM50 21h-9c0 10 2 18 8 25 1-4 1.5-20 1-25z" fill="#d2283e" />
      <path d="M18 21c0 9-1 16-3 21M46 21c0 9 1 16 3 21" stroke="#8c1327" stroke-width="1.6" fill="none" />
      <path d="M32 24l3.4 7 7.6 1-5.6 5.2 1.5 7.600L32 41l-6.9 3.8 1.5-7.600L21 32l7.6-1z" fill="#ffe08a" stroke="#fff6d5" stroke-width="1" stroke-linejoin="round" />
    {:else if kind === 'popcorn'}
      <path d="M19 30h26l-3.4 21H22.400z" fill="#fff5ea" />
      <path d="M19 30h5.400l1.4 21h-3.400zM29.3 30h5.400l-.5 21h-4.400zM39.6 30H45l-3.4 21h-3.400z" fill="#e02f45" />
      <g fill="#ffe9a6"><circle cx="22" cy="27.5" r="4.6" /><circle cx="42" cy="27.5" r="4.6" /><circle cx="28" cy="23" r="5" /><circle cx="36.5" cy="22.5" r="5" /><circle cx="32" cy="17.5" r="4.4" /><circle cx="32" cy="27" r="5" /></g>
      <g fill="#f4bd4d"><circle cx="23.5" cy="28.5" r="1.5" /><circle cx="29.5" cy="24" r="1.6" /><circle cx="37.5" cy="24" r="1.6" /><circle cx="33" cy="18.5" r="1.4" /><circle cx="41" cy="28.5" r="1.5" /></g>
    {:else if kind === 'reel'}
      <path d="M32 47.500c8 2 14 1 20-3v4.500c-6 4-13 4.5-21 2.500z" fill="#6d4a12" />
      <circle cx="31" cy="31" r="17" fill="#ffd75e" stroke="#fff2b8" stroke-width="1.4" />
      <g fill="#4a3208"><circle cx="31" cy="21.5" r="4" /><circle cx="40" cy="28" r="4" /><circle cx="36.6" cy="38.7" r="4" /><circle cx="25.4" cy="38.7" r="4" /><circle cx="22" cy="28" r="4" /><circle cx="31" cy="31" r="2" /></g>
    {:else if kind === 'twist'}
      <path d="M20 14c-2 16 26 18 24 36" stroke="#8d5bdc" stroke-width="13" fill="none" />
      <path d="M44 14c2 16-26 18-24 36" stroke="#f3eaff" stroke-width="14.5" fill="none" />
      <path d="M44 14c2 16-26 18-24 36" stroke="#6c3cc0" stroke-width="8" fill="none" />
      <path d="M44 14c2 16-26 18-24 36" stroke="#2c1352" stroke-width="12.5" stroke-dasharray="1.8 4" fill="none" />
      <path d="M44 14c2 16-26 18-24 36" stroke="#b58cf3" stroke-width="7.5" stroke-dasharray="7 2" fill="none" />
    {:else if kind === 'scene'}
      <path d="M32 10 17 50h30z" fill="#fff6cf" opacity="0.28" />
      <path d="M12 27c6-3 13-3 20 1 7-4 14-4 20-1 1 9-3 16-10 16-5 0-7-4-10-4s-5 4-10 4c-7 0-11-7-10-16z" fill="#12151c" stroke="#dfe8f5" stroke-width="1.8" stroke-linejoin="round" />
      <path d="M17.5 32.500c3.5-2.5 7.5-2 10 1.5-3 3-7.5 3-10-1.500zM46.5 32.500c-3.5-2.5-7.5-2-10 1.5 3 3 7.5 3 10-1.500z" fill="#fff6cf" />
    {:else if kind === 'onetake'}
      <path d="M16 29h32v18a2.5 2.5 0 0 1-2.5 2.500h-27A2.5 2.5 0 0 1 16 47z" fill="#eef8f6" />
      <path d="M16 29h32v5H16z" fill="#16302d" />
      <path d="M14.5 24.5 45.3 15.500l1.7 5.800L16.2 30.300z" fill="#16302d" />
      <path d="m19 23.2 5-1.5 2.4 5.6-5 1.500zM29 20.300l5-1.5 2.4 5.6-5 1.500zM39 17.400l5-1.5 1.7 5.8-4.3 1.300z" fill="#eef8f6" />
      <path d="M22 29h5l-2.5 5h-5zM32 29h5l-2.5 5h-5zM42 29h5l-2.5 5h-5z" fill="#eef8f6" />
      <path d="M29.5 40.5 32.5 38v8.500M29.5 46.500h6" stroke="#15695f" stroke-width="2.4" fill="none" stroke-linecap="round" stroke-linejoin="round" />
    {:else if kind === 'drop'}
      <path d="M27 12h10l3 42H24z" fill="#ffe681" opacity="0.28" />
      <path d="M32 17.5 44 24.5 46 37 32 47.5 18 37l2-12.500z" fill="#f2b81f" />
      <path d="M32 17.5 44 24.5 32 30 20 24.500z" fill="#fff1a8" /><path d="M20 24.5 32 30v17.500L18 37z" fill="#ffd443" /><path d="M44 24.5 32 30v17.500L46 37z" fill="#c98a07" />
      <path d="M32 30l6 7-6 10.500L26 37z" fill="#fffbe0" opacity="0.75" />
      <path d="M15 17v5M12.5 19.500h5M49 42v5M46.5 44.500h5" stroke="#fff3b5" stroke-width="1.6" stroke-linecap="round" />
    {:else if kind === 'ninja'}
      <path d="M14 48 43 15l6-3-2.5 6.500L17.5 51z" fill="#e6f8ff" /><path d="m17 42 7 6.5-2 2.5-7-6.500z" fill="#2aa7d8" />
      <path d="M32 15c9 0 13 8 12 17-.7 8-6 15-12 18-6-3-11.3-10-12-18-1-9 3-17 12-17z" fill="#22344c" stroke="#9adcf5" stroke-width="1.5" />
      <path d="M32 11c2.5 5 3 12 0 18-3-6-2.5-13 0-18z" fill="#cfd9e6" />
      <path d="M22.5 31.500c3 .3 6 1.7 8 4.3-3.3.7-6.7-.5-8-4.300zM41.5 31.500c-3 .3-6 1.7-8 4.3 3.3.7 6.7-.5 8-4.300z" fill="#67eaff" />
      <path d="M27 42h10M28.5 45h7" stroke="#9adcf5" stroke-width="1.3" stroke-linecap="round" opacity="0.7" />
    {:else if kind === 'crown'}
      <path d="M32 27v20.500a3.5 3.5 0 0 1-7 0" stroke="#e9e3ff" stroke-width="2.4" fill="none" stroke-linecap="round" />
      <path d="M14 38c1-9 8.5-14 18-14s17 5 18 14c-3-2.5-6.5-2.5-9 0-3-2.5-6-2.5-9 0-3-2.5-6-2.5-9 0-2.5-2.5-6-2.5-9 0z" fill="#ff5f9e" />
      <path d="M32 24c-4.5 2.5-8 7-9 14-2.5-2.5-6-2.5-9 0 1-9 8.5-14 18-14zM32 24c4.5 2.5 8 7 9 14 2.5-2.5 6-2.5 9 0-1-9-8.5-14-18-14z" fill="#7b6bff" />
      <path d="M23.5 23.5 21.5 12l6 4.500L32 9.500l4.5 7 6-4.5-2 11.500z" fill="#ffd34f" stroke="#fff2bd" stroke-width="1.2" stroke-linejoin="round" />
    {:else if kind === 'pull'}
      <path d="M50 13 27 29l6 7z" fill="#ffe9a3" opacity="0.6" /><path d="M43 11 23 29l4 4zM53 21 31 37l4 4z" fill="#ff9fe0" opacity="0.5" />
      <path d="M27 20.500l3.6 7.7 8.4 1-6.2 5.8 1.6 8.300L27 39.200l-7.4 4.1 1.6-8.3-6.2-5.8 8.4-1z" fill="#ffdc60" stroke="#fff8da" stroke-width="1.3" stroke-linejoin="round" />
      {#each [18, 25, 32, 39, 46] as x}<path d="M{x} 46.500l.9 1.9 2.1.2-1.5 1.4.4 2.1-1.9-1-1.9 1 .4-2.1-1.5-1.4 2.1-.2z" fill="#ffe681" />{/each}
    {:else if kind === 'tamed'}
      <path d="M13 41c3 0 4-2 5-5 2-6 7-9 13-9 4 0 6-2 6-6 0-5 3-8 8-8 4 0 7 2 7 5 0 2-1.5 3-4 3h-3c-1.5 0-2 1-2 3 0 6-1 10-3 13v12h-5v-8c-4 1.5-8 1.5-11 0v8h-5V43c-2 1.5-4 2-6 1z" fill="#9bd65a" />
      <path d="M35 37c3-3 5-8 5-14 0-2 1-3.5 2.5-4" stroke="#d9f7b0" stroke-width="1.6" fill="none" stroke-linecap="round" opacity="0.8" />
      <circle cx="45.5" cy="16.8" r="1.3" fill="#17240d" />
      <path d="M22.5 29.500c3-2 8-3 12-2l-1 7c-3 1-7 1-10 0z" fill="#c4542d" stroke="#ffd9a0" stroke-width="1.2" />
      <path d="M22 21.500c-4-3-5-5-3.7-6.8 1.2-1.6 3-1 3.7.7.7-1.7 2.5-2.3 3.7-.7 1.3 1.8.3 3.8-3.7 6.800z" fill="#ff6b86" />
    {:else if kind === 'planet'}
      <circle cx="31" cy="33" r="12.5" fill="#ff8f6b" /><path d="M19 29.500c7 2.5 15 2 23.5-1M19.5 37.500c8 2 15 1.5 23-1" stroke="#c94d66" stroke-width="3" fill="none" /><path d="M31 20.500A12.5 12.5 0 0 1 31 45.500a17 17 0 0 0 0-25z" fill="#5f1f45" opacity="0.45" />
      <path d="M20.5 39.500C14 44.5 11 48 12.5 49.500c2.5 2.5 15-4.5 25.5-14S53 18.5 50.5 16.500c-1.3-1-4.5.5-9 3.5" stroke="#ffe7c9" stroke-width="2.4" fill="none" stroke-linecap="round" />
      <path d="m46 41 7 2-5 2-1.5 4.5-2-5z" fill="#fff" /><g fill="#fff"><circle cx="19" cy="17" r="1.2" /><circle cx="28" cy="13" r="0.9" /><circle cx="14.5" cy="27" r="0.9" /></g>
    {:else if kind === 'bonfire'}
      <path d="M32 50c-9 0-14-5-14-11.5 0-5 3.5-8 5-12.5 2 1.5 3 3.5 3.5 5.500C28 27 29 22 34 18c0 5 3 7 5 10 .7-1.5 1-2.5 1-4 4 4 6 9 6 14.500C46 45 41 50 32 50z" fill="#ff7a2b" />
      <path d="M32 50c-5.5 0-8.5-3-8.5-7.5 0-4 3-6 4.5-9.5 1.5 1 2 2.5 2 4 2-2 3-4.5 3-7 4 4 7.5 8 7.5 12.500C40.5 47 37.5 50 32 50z" fill="#ffd257" />
      <path d="M30.3 21h3.400L33 49l-1 3-1-3z" fill="#3a3440" stroke="#d8d2dd" stroke-width="0.9" /><path d="M26 20h12v2.600H26zM30.7 11h2.600v9h-2.600z" fill="#d8d2dd" /><circle cx="32" cy="11" r="2" fill="#d8d2dd" />
      <path d="M19 51.500c8-2.5 18-2.5 26 0" stroke="#8c7a74" stroke-width="3" stroke-linecap="round" fill="none" />
    {:else if kind === 'cake'}
      <path d="M14 33 42 25l8 8v14H14z" fill="#5b3423" /><path d="M14 33 42 25l8 8z" fill="#fff6ee" /><path d="M14 38.500h36v3.500H14z" fill="#fff0e2" /><path d="M14 33h36v2.500c-2 2.5-4 0-6 0s-3 3-5.5 3-3-3-5.5-3-3.5 2-5.5 2-3-2-5.5-2-4 2.5-8 1z" fill="#fff6ee" />
      <circle cx="40" cy="25.5" r="4" fill="#e3263f" /><path d="M39 22c1-3 3-4 5-4" stroke="#4d8a3a" stroke-width="1.4" fill="none" stroke-linecap="round" /><circle cx="38.6" cy="24.3" r="1" fill="#fff" opacity="0.8" />
      <path d="M28 19h3v11h-3z" fill="#7cc7ff" /><path d="M29.5 11c2.5 3 2.5 6 0 7-2.5-1-2.5-4 0-7z" fill="#ffc94d" />
    {/if}
  </svg>
{/if}

<style>
  svg { display: block; flex: none; }
</style>
