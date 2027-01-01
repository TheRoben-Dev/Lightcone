<script lang="ts">
  // Giving an award: five a week, so picking one should feel like something. Also shows who gave what.
  import { awardKinds, awardOf, awards, type AwardKind } from '../lib/awards.svelte';
  import { app } from '../lib/store.svelte';
  import { social } from '../lib/social.svelte';
  import { locale } from '../lib/i18n.svelte';
  import { appear, flow, fold, still } from '../lib/motion';
  import AwardArt from './AwardArt.svelte';
  import Icon from './Icon.svelte';
  import Sheet from './Sheet.svelte';

  const on = $derived(awards.on);
  const purse = $derived(awards.purse);
  let pick = $state<AwardKind | null>(null);
  let busy = $state(false);
  /** Given just now: it takes the stage before the sheet closes. */
  let given = $state<AwardKind | null>(null);
  let medal = $state<HTMLElement | null>(null);
  $effect(() => {
    if (!on) return;
    pick = null;
    given = null;
    awards.load().catch((e) => app.notify((e as Error).message, 'error'));
  });
  const close = () => (awards.on = null);
  const had = (k: string) => !!on?.given.some((g) => g.kind === k && g.mine);
  const day = $derived(purse ? new Date(purse.next).toLocaleDateString(locale(), { weekday: 'long' }) : '');

  async function give() {
    if (!pick || busy || !on) return;
    busy = true;
    try {
      const k = pick;
      await awards.give(k);
      social.changed();
      given = k;
      if (!still()) setTimeout(() => medal?.animate([{ transform: 'scale(0.3) rotateY(-540deg)', opacity: 0 }, { transform: 'scale(1.15) rotateY(0deg)', opacity: 1, offset: 0.7 }, { transform: 'none' }], { duration: 950, easing: 'cubic-bezier(0.2, 0.8, 0.2, 1)' }), 0);
      setTimeout(() => { if (awards.on === on) close(); }, 2100);
    } catch (e) {
      app.notify((e as Error).message, 'error');
    } finally {
      busy = false;
    }
  }
</script>

<Sheet open={!!on} onclose={close} title={on?.mine ? 'Awards' : 'Give an award'} wide>
  {#if on}
    {#if given}
      <div in:appear class="stage"><span class="glow"></span><span class="medal" bind:this={medal}><AwardArt kind={given} size={150} /></span><b>{awardOf(given)?.name}</b><p class="dim">{on.to ? `${on.to} gets to know it’s from you.` : ''}</p></div>
    {:else}
      {#if on.given.length}
        <ul class="got" use:flow>
          {#each on.given as g (g.kind)}<li><AwardArt kind={g.kind} size={40} /><span class="t"><b>{awardOf(g.kind)?.name}</b><span class="dim" translate="no">{g.by.join(', ')}{g.count > g.by.length ? ` +${g.count - g.by.length}` : ''}</span></span></li>{/each}
        </ul>
      {/if}
      {#if !on.mine}
        {#each [false, true] as game}
          <h3 class="dim">{game ? 'From the games' : 'From the cinema'}</h3>
          <div class="grid" role="radiogroup" aria-label={game ? 'From the games' : 'From the cinema'}>
            {#each awardKinds.filter((k) => k.game === game) as k (k.id)}
              <button class="k" class:on={pick === k.id} role="radio" aria-checked={pick === k.id} disabled={had(k.id) || purse?.left === 0} onclick={() => (pick = k.id)}><span class="m"><AwardArt kind={k.id} size={62} /></span><span class="nm">{k.name}</span></button>
            {/each}
          </div>
        {/each}
        <div class="foot">
          <p class="line">{#key pick}<span in:appear>{pick ? awardOf(pick)?.line : purse?.left === 0 ? 'All given this week.' : 'They can’t be taken back, so choose well.'}</span>{/key}</p>
          <div class="pay">
            {#if purse}<span class="pips" title={`${purse.left} of ${purse.each} left`}>{#each { length: purse.each } as _, i}<i class:full={i < purse.left}></i>{/each}</span>
              <span class="dim left">{purse.left ? `${purse.left} of ${purse.each} left this week` : `New ones on ${day}`}</span>{/if}
            <button class="btn primary" disabled={!pick || busy || !purse?.left} onclick={give}><Icon name="award" size={18} />Give it</button>
          </div>
        </div>
      {/if}
    {/if}
  {/if}
</Sheet>

<style>
  .got { list-style: none; margin: 0 0 14px; padding: 0; display: grid; grid-template-columns: repeat(auto-fill, minmax(210px, 1fr)); gap: 10px 16px; }
  .got li { display: flex; align-items: center; gap: 12px; min-width: 0; }
  .t { min-width: 0; display: grid; font-size: 14.5px; }
  .t .dim { font-size: 13px; overflow: hidden; text-overflow: ellipsis; }
  h3 { margin: 4px 2px 6px; font-size: 13px; font-weight: 650; }
  .grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 6px; margin-bottom: 12px; }
  .k { display: grid; justify-items: center; align-content: start; gap: 7px; padding: 11px 4px 9px; border-radius: var(--radius); border: 2px solid transparent; transition: background-color 0.2s, border-color 0.2s, opacity 0.2s; }
  .m { display: grid; transition: scale 0.25s var(--ease); }
  .nm { font-size: 12.5px; font-weight: 600; line-height: 1.25; text-align: center; }
  @media (hover: hover) { .k:not(:disabled):hover { background: rgba(var(--text-rgb), 0.06); } .k:not(:disabled):hover .m { scale: 1.08; } }
  .k.on { border-color: var(--accent); background: color-mix(in srgb, var(--accent) 13%, transparent); }
  .k.on .m { scale: 1.08; }
  .k:disabled { opacity: 0.35; }
  .foot { position: sticky; bottom: calc(-16px - var(--safe-bottom)); z-index: 1; margin: 0 -4px calc(-16px - var(--safe-bottom)); padding: 10px 4px calc(16px + var(--safe-bottom)); background: var(--panel); }
  .line { margin: 0 0 10px; min-height: 1.4em; font-size: 15px; }
  .pay { display: flex; align-items: center; gap: 10px; }
  .left { flex: 1; font-size: 13.5px; }
  .pips { display: flex; gap: 4px; }
  .pips i { width: 9px; height: 9px; border-radius: 50%; background: var(--line); transition: background-color 0.3s; }
  .pips .full { background: var(--accent); }
  .stage { position: relative; display: grid; justify-items: center; align-content: center; gap: 10px; min-height: 300px; text-align: center; overflow: hidden; perspective: 700px; }
  .stage b { font-size: 21px; }
  .stage p { margin: 0; }
  .medal { position: relative; display: grid; filter: drop-shadow(0 16px 26px rgba(0, 0, 0, 0.5)); }
  .glow { position: absolute; left: 50%; top: 38%; width: 420px; height: 420px; margin: -210px; border-radius: 50%; background: radial-gradient(circle, color-mix(in srgb, var(--accent) 42%, transparent), transparent 66%); }
</style>
