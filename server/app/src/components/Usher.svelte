<script lang="ts">
  // Usher's pick (desktop HomeScreen.BuildUsher): one film tonight that ends before the time the
  // evening should be over. "Another pick" rolls again; the pick holds for an hour on the server.
  import { locale } from '../lib/i18n.svelte';
  import { api, type UsherPick } from '../lib/api';
  import { app, itemPath } from '../lib/store.svelte';
  import { play } from '../lib/actions';
  import { sound } from '../lib/sound';
  import Icon from './Icon.svelte';

  let pick = $state<UsherPick | null>(null);
  let busy = $state(false);

  async function load(another = false) {
    busy = true;
    try {
      pick = await api.usher(another);
    } catch {
      pick = null;
    } finally {
      busy = false;
    }
  }
  $effect(() => {
    void app.dirty;
    void app.settings?.usherEndBy;
    load();
  });

  const times: string[] = [];
  for (let m = 20 * 60; m <= 26 * 60; m += 30) times.push(`${String(Math.floor(m / 60) % 24).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`);
  const hhmm = (iso: string) => new Date(iso).toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' });
  const film = $derived(pick?.item);
</script>

{#if pick && film}
  <section class="usher panel" class:busy>
    <button class="poster chamfer" onclick={() => app.navigate(itemPath(film.id))} aria-label="{film.title}: details">
      {#if film.poster}<img src={film.poster} alt="" />{:else}<span class="ph" translate="no">{film.title}</span>{/if}
    </button>
    <div class="text">
      <span class="kicker label">{pick.lateShow ? 'Usher’s pick · The late show' : 'Usher’s pick · What’s on tonight'}</span>
      <h3 translate="no">{film.title}{film.year ? ` (${film.year})` : ''}</h3>
      <p class="dim">
        {pick.lateShow
          ? `Short enough for tonight: ${film.durationText ?? ''}. Ends around ${hhmm(pick.endsAt)}.`
          : `Starts now, ends around ${hhmm(pick.endsAt)}: before your ${pick.endBy}.`}{film.genres.length ? ` · ${film.genres.slice(0, 2).join(', ')}` : ''}
      </p>
      <div class="buttons">
        <button class="btn primary" onclick={() => play(film)}><Icon name="play" size={18} />Play</button>
        <button class="btn" onclick={() => { sound.play('confirm'); load(true); }}>Another pick</button>
        <label class="ends btn">
          <span>Ends by</span>
          <select value={pick.endBy} onchange={(e) => app.save({ usherEndBy: (e.currentTarget as HTMLSelectElement).value })}>
            {#each times.includes(pick.endBy) ? times : [...times, pick.endBy] as t}<option value={t}>{t}</option>{/each}
          </select>
        </label>
      </div>
    </div>
  </section>
{/if}

<style>
  .usher {
    display: flex;
    gap: 18px;
    margin: 0 var(--gutter) 28px;
    padding: 14px;
    border: 1px solid rgba(var(--accent-rgb), 0.45);
    animation: rise 0.6s var(--ease) both;
    transition: opacity 0.2s;
  }
  .usher.busy {
    opacity: 0.6;
  }
  .poster {
    flex: none;
    width: clamp(78px, 14vw, 110px);
    aspect-ratio: 2 / 3;
    border-radius: var(--radius);
    overflow: hidden;
    background: var(--panel-hi);
  }
  .ph {
    display: grid;
    place-items: center;
    height: 100%;
    padding: 8px;
    font-size: 13px;
    font-weight: 700;
    line-height: 1.2;
    text-align: center;
    color: color-mix(in srgb, var(--text) 75%, transparent);
    background: linear-gradient(160deg, color-mix(in srgb, var(--accent) 35%, var(--panel-hi)), var(--panel-hi));
  }
  .poster img {
    width: 100%;
    height: 100%;
    object-fit: cover;
  }
  .text {
    min-width: 0;
    display: flex;
    flex-direction: column;
    justify-content: center;
    gap: 6px;
  }
  .kicker {
    font-size: 12px;
    color: var(--accent-text);
    letter-spacing: 0.08em;
    text-transform: uppercase;
  }
  h3 {
    margin: 0;
    font-size: clamp(18px, 2.6vw, 24px);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  p {
    margin: 0;
    font-size: 14px;
    line-height: 1.4;
  }
  .buttons {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    margin-top: 6px;
  }
  .ends {
    position: relative;
    gap: 6px;
  }
  .ends select {
    appearance: none;
    -webkit-appearance: none;
    background: transparent;
    border: 0;
    color: inherit;
    font: inherit;
    font-weight: 600;
  }
</style>
