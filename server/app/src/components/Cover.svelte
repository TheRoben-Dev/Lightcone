<script lang="ts">
  // Artwork that is up at once when it was shown before (lib/covers.ts). Fills its parent.
  import { cover } from '../lib/covers';
  let { src, onload, onerror }: { src: string; onload?: () => void; onerror?: () => void } = $props();
</script>

<span class="cover" use:cover={{ src, onload, onerror }}></span>

<style>
  .cover { display: contents; }
  .cover > :global(img) { display: block; width: 100%; height: 100%; object-fit: cover; }
</style>
