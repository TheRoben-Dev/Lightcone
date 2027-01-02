<script lang="ts">
  import { still } from '../lib/motion';
  let { name, size = 22, stroke = 2 }: { name: string; size?: number; stroke?: number } = $props();

  const paths: Record<string, string> = {
    home: 'M3 10.5 12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z',
    film: 'M4 4h16v16H4zM8 4v16M16 4v16M4 8h4M4 12h4M4 16h4M16 8h4M16 12h4M16 16h4',
    tv: 'M3 6h18v12H3zM8 21h8M12 18v3',
    anime: 'M9.53 9.1C7.07 6.2 7.73 2.91 10.03 2.39L12 4.5L13.97 2.39C16.27 2.91 16.93 6.2 14.47 9.1C16.47 5.87 19.8 5.47 21.01 7.51L19.61 10.03L22.22 11.24C22.44 13.6 19.52 15.24 15.99 13.8C19.69 14.71 21.09 17.75 19.53 19.52L16.7 18.97L16.35 21.83C14.18 22.77 11.72 20.5 12 16.7C12.28 20.5 9.82 22.77 7.65 21.83L7.3 18.97L4.47 19.52C2.91 17.75 4.31 14.71 8.01 13.8C4.48 15.24 1.56 13.6 1.78 11.24L4.39 10.03L2.99 7.51C4.2 5.47 7.53 5.87 9.53 9.1zM12 12.5h.01',
    search: 'M11 4a7 7 0 1 1 0 14 7 7 0 0 1 0-14zM21 21l-4.6-4.6',
    download: 'M12 4v11M7 10l5 5 5-5M5 20h14',
    bookmark: 'M6 3h12v18l-6-4-6 4z',
    'bookmark-fill': 'M6 3h12v18l-6-4-6 4z',
    settings: 'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z',
    play: 'M7 4.5v15a1 1 0 0 0 1.5.9l12-7.5a1 1 0 0 0 0-1.8l-12-7.5A1 1 0 0 0 7 4.5z',
    pause: 'M7 4h3.5v16H7zM13.5 4H17v16h-3.5z',
    back: 'M15 18l-6-6 6-6',
    forward: 'M9 18l6-6-6-6',
    react: 'M20.5 11.5a8.5 8.5 0 1 1-8-8M8.5 14.5s1.200 2 3.5 2 3.5-2 3.5-2M9 9.5h.01M15 9.5h.01M19 2v6M16 5h6',
    down: 'M6 9l6 6 6-6',
    check: 'M4 12.5l5 5L20 6.5',
    minus: 'M5 12h14',
    plus: 'M12 5v14M5 12h14',
    x: 'M6 6l12 12M18 6 6 18',
    more: 'M5 12h.01M12 12h.01M19 12h.01',
    replay: 'M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5',
    'skip-back': 'M11 19 2 12l9-7zM22 19l-9-7 9-7z',
    'skip-fwd': 'M13 19l9-7-9-7zM2 19l9-7-9-7z',
    subtitles: 'M3 5h18v14H3zM7 13h4M13 13h4M7 16h10',
    audio: 'M11 5 6 9H2v6h4l5 4zM15.5 8.5a5 5 0 0 1 0 7M19 5a10 10 0 0 1 0 14',
    pip: 'M3 5h18v14H3zM12 12h7v5h-7z',
    fill: 'M3 6h18v12H3zM8 9l-2.5 3L8 15M16 9l2.5 3L16 15',
    checkup: 'M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6zM8.5 12l2.5 2.5 4.5-5',
    shrink: 'M9 4v5H4M15 4v5h5M9 20v-5H4M15 20v-5h5',
    expand: 'M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5',
    refresh: 'M21 12a9 9 0 1 1-2.6-6.4L21 8M21 3v5h-5',
    shuffle: 'M16 3h5v5M4 20 21 3M21 16v5h-5M15 15l6 6M4 4l5 5',
    server: 'M4 4h16v6H4zM4 14h16v6H4zM8 7h.01M8 17h.01',
    info: 'M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20zM12 16v-4M12 8h.01',
    devices: 'M4 6h12v9H4zM2 18h16M18 9h4v10h-4z',
    star: 'm12 3 2.8 5.7 6.2.9-4.5 4.4 1 6.2L12 17.3 6.5 20.2l1-6.2L3 9.6l6.2-.9z',
    sparkle: 'M12 3v4M12 17v4M3 12h4M17 12h4M6 6l2.5 2.5M15.5 15.5 18 18M6 18l2.5-2.5M15.5 8.5 18 6',
    clock: 'M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20zM12 7v5l3 2',
    list: 'M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01',
    grid: 'M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z',
    sort: 'M3 6h18M6 12h12M10 18h4',
    eye: 'M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7-10-7-10-7zM12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z',
    collection: 'M3 7h18v13H3zM6 4h12M8 1h8',
    trailer: 'M3 5h18v14H3zM10 9l5 3-5 3z',
    update: 'M12 3v12M7 10l5 5 5-5M5 21h14',
    log: 'M6 3h9l4 4v14H6zM9 12h7M9 16h7M9 8h3',
    bulb: 'M9 18h6M10 21h4M12 3a6 6 0 0 0-3.6 10.8c.6.5 1 1.2 1.1 2V16h5v-.2c.1-.8.5-1.5 1.1-2A6 6 0 0 0 12 3z',
    upload: 'M12 15V3M7 8l5-5 5 5M5 21h14',
    move: 'M13 19H4a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1h5l2 2h9a1 1 0 0 1 1 1v3.500M14 16h7M18 13l3 3-3 3',
    folder: 'M3 6a1 1 0 0 1 1-1h5l2 2h9a1 1 0 0 1 1 1v11a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1z',
    user: 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 21a8 8 0 0 1 16 0',
    people: 'M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM2 21a7 7 0 0 1 14 0M16 3.5a4 4 0 0 1 0 7M18 14a7 7 0 0 1 4 7',
    trash: 'M4 7h16M9 7V4h6v3M6 7l1 14h10l1-14',
    select: 'M9 11l3 3 8-9M20 12v7a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1h9',
    heart: 'M12 20.5S3.5 15.4 3.5 9.3A4.6 4.6 0 0 1 12 6.8a4.6 4.6 0 0 1 8.5 2.5c0 6.1-8.5 11.2-8.5 11.2z',
    'heart-fill': 'M12 20.5S3.5 15.4 3.5 9.3A4.6 4.6 0 0 1 12 6.8a4.6 4.6 0 0 1 8.5 2.5c0 6.1-8.5 11.2-8.5 11.2z',
    comment: 'M20.5 11.7a8 8 0 0 1-11.9 7L3.5 20.5l1.7-4.8a8 8 0 1 1 15.3-4z',
    award: 'M12 15a6 6 0 1 0 0-12 6 6 0 0 0 0 12zM8.50 14 7 21l5-3 5 3-1.500-7',
    pin: 'M9 3h6l-1 6 4 4H6l4-4-1-6zM12 13v8',
    plane: 'M21 3L10 14M21 3l-7 18-4-7-7-4z',
    send: 'M12 20V4M5 11l7-7 7 7',
    edit: 'M4 20h4L19 9l-4-4L4 16zM14 6l4 4',
    image: 'M3 5h18v14H3zM3 16l5-5 4 4 3-3 6 6M15.5 9.5a1.5 1.5 0 1 0 0-.01',
    lock: 'M6 11h12v10H6zM8 11V7a4 4 0 0 1 8 0v4',
    flag: 'M5 21V4M5 4.5c4.500-2.500 8.500 2.500 14 0v9.500c-5.500 2.500-9.500-2.500-14 0',
    ballot: 'M4 13h16v8H4zM8 13V3h8v10M10.5 8l1.500 1.500 2.500-3M9 17h6',
    disk: 'M4 5h16v14H4zM4 14h16M16 17h.01',
    wifi: 'M2 9a15 15 0 0 1 20 0M5 12.5a10 10 0 0 1 14 0M8.5 16a5 5 0 0 1 7 0M12 19.5h.01',
    wand: 'M15 4V2M15 10V8M11 6h2M17 6h2M4 20 14 10M18 13l1 1M12 2l1 1',
    inbox: 'M3 13l3-8h12l3 8v6H3zM3 13h5l1 3h6l1-3h5',
    signout: 'M10 4H5v16h5M15 8l4 4-4 4M19 12H9',
    mute: 'M11 5 6 9H2v6h4l5 4zM22 9l-6 6M16 9l6 6',
    prev: 'M5 5h2.5v14H5zM19 5 9 12l10 7z',
    next: 'M16.5 5H19v14h-2.5zM5 5l10 7-10 7z',
    repeat: 'M17 2l4 4-4 4M3 11V9a3 3 0 0 1 3-3h15M7 22l-4-4 4-4M21 13v2a3 3 0 0 1-3 3H3',
    queue: 'M3 6h13M3 12h13M3 18h8M18 15v6M15 18h6',
    social: 'M4 5h12v9H9l-4 3.5V14H4zM19 9h1.5v8H19v3l-3.5-3H11',
    mail: 'M3 5h18v14H3zM3 7l9 7 9-7',
    bell: 'M6 16V11a6 6 0 0 1 12 0v5l2 2H4zM10 21h4',
    gamepad: 'M7 7h10a5 5 0 0 1 5 5.5l-.6 4a2.6 2.6 0 0 1-4.6 1.2L15.5 16h-7l-1.3 1.7a2.6 2.6 0 0 1-4.6-1.2l-.6-4A5 5 0 0 1 7 7zM8 10v4M6 12h4M15.5 11h.01M18 13h.01',
    scissors: 'M6 9a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM6 21a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM20 4 8.1 15.9M14.5 14.5 20 20M8.1 8.1 12 12',
    link: 'M10 14a4 4 0 0 0 6 .4l3-3a4 4 0 0 0-5.7-5.7l-1 1M14 10a4 4 0 0 0-6-.4l-3 3a4 4 0 0 0 5.7 5.7l1-1',
    speed: 'M4 18a9 9 0 1 1 16 0M12 14l4-5',
    'frame-back': 'M15 6l-6 6 6 6M19 6v12',
    'frame-fwd': 'M9 6l6 6-6 6M5 6v12',
    ticket: 'M3 7a2 2 0 0 0 2-2h14a2 2 0 0 0 2 2v3a2 2 0 0 0 0 4v3a2 2 0 0 0-2 2H5a2 2 0 0 0-2-2v-3a2 2 0 0 0 0-4zM9 5v14',
  };
  let svg = $state<SVGSVGElement>();
  let was = '';
  // One icon turning into another (play and pause, a filled bookmark) does it with a small pop.
  $effect(() => {
    if (was && was !== name && !still()) svg?.animate([{ opacity: 0.2, scale: 0.7 }, { opacity: 1, scale: 1 }], { duration: 200, easing: 'cubic-bezier(0.22, 1, 0.36, 1)' });
    was = name;
  });
  const filled = new Set(['play', 'pause', 'bookmark-fill', 'heart-fill', 'skip-back', 'skip-fwd', 'prev', 'next']);
</script>

<svg
  bind:this={svg}
  width={size}
  height={size}
  viewBox="0 0 24 24"
  fill={filled.has(name) ? 'currentColor' : 'none'}
  stroke={filled.has(name) ? 'none' : 'currentColor'}
  stroke-width={stroke}
  stroke-linecap="round"
  stroke-linejoin="round"
  aria-hidden="true"
>
  <path d={paths[name] ?? paths.info} />
</svg>
