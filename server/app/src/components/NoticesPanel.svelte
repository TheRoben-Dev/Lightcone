<script lang="ts">
  import { app } from '../lib/store.svelte';
  import NoticeTabs from './NoticeTabs.svelte';
  import SidePop from './SidePop.svelte';
</script>

<SidePop open={app.notices} onclose={() => (app.notices = false)} title="Notifications" pop="notices"><NoticeTabs /></SidePop>
