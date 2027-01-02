<script lang="ts">
  // One of the audience's reactions, drawn. Its parts are named per copy, as ids count for the whole page.
  import { art, type Throw } from '../lib/houseArt';
  let { kind, size = 28 }: { kind: Throw; size?: number } = $props();
  const uid = $props.id();
  const inside = $derived(art[kind]?.replace(/id="(\w+)"/g, `id="${uid}$1"`).replace(/url\(#(\w+)\)/g, `url(#${uid}$1)`) ?? '');
</script>

<svg width={size} height={size} viewBox="0 0 64 64" aria-hidden="true">{@html inside}</svg>

<style>
  svg { display: block; overflow: visible; }
</style>
