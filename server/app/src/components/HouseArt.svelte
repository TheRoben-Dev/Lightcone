<script lang="ts">
  // One of the audience's reactions, as a small picture.
  import { pictures, type Throw } from '../lib/houseKinds';
  let { kind, size = 28 }: { kind: Throw; size?: number } = $props();
</script>

<img src={pictures[kind]} width={size} height={size} alt="" draggable="false" />

<style>
  img { display: block; object-fit: contain; }
</style>
