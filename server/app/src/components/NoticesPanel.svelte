<script lang="ts">
  import { app } from '../lib/store.svelte';
  import NoticeList from './NoticeList.svelte';
  import SidePop from './SidePop.svelte';
</script>

<SidePop open={app.notices} onclose={() => (app.notices = false)} title="Notifications" pop="notices"><NoticeList /></SidePop>
