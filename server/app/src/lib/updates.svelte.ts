// Whether a newer Lightcone Server is out, for the mark on the cogwheel. Only admins can do something about it.
import { api, type UpdateInfo } from './api';
import { app } from './store.svelte';

class Updates {
  info = $state.raw<UpdateInfo | null>(null);
  readonly ready = $derived(app.isAdmin && !!this.info?.available);
  /** What the server knows already; it looks for new versions by itself. */
  async refresh() {
    if (!app.isAdmin) return;
    try {
      this.info = await api.update();
    } catch {
      /* next time */
    }
  }
}
export const updates = new Updates();
