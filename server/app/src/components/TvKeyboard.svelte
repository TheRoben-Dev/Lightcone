<script lang="ts">
  // Lightcone's own keyboard on TVs (the desktop OnScreenKeyboard layout, ported from Luma-Modman):
  // the D-pad moves, OK types, Back closes. Digits on the remote type straight in. With a controller,
  // X deletes and Y adds a space. Never the TV's system keyboard.
  import { focus, type Dir } from '../lib/tv/focus.svelte';
  import { app } from '../lib/store.svelte';
  import { sound } from '../lib/sound';

  const LOWER = ['1234567890', 'qwertyuiop', "asdfghjkl'", 'zxcvbnm-_.', ':/@&?=+#!,'];
  type K = { label: string; w: number; act: () => void };

  let shift = $state(false);
  let row = $state(1);
  let col = $state(0);
  let value = $state('');

  const rows = $derived<K[][]>([
    ...LOWER.map((line) => [...line].map((c) => ({ label: shift ? c.toUpperCase() : c, w: 1, act: () => type(shift ? c.toUpperCase() : c) }))),
    [
      { label: 'Shift', w: 2, act: () => (shift = !shift) },
      { label: 'Space', w: 4, act: () => type(' ') },
      { label: 'Delete', w: 2, act: del },
      { label: 'Clear', w: 2, act: clear },
      { label: 'Done', w: 2, act: done },
    ],
  ]);

  const target = $derived(focus.keyboard);
  const secret = $derived(target instanceof HTMLInputElement && target.type === 'password');
  const numeric = $derived(target?.inputMode === 'numeric');

  $effect(() => {
    if (!target) return;
    value = target.value;
    row = numeric ? 0 : 1;
    col = 0;
    shift = false;
    focus.keys = { move, press, del, type, done };
    return () => {
      focus.keys = null;
    };
  });

  function set(v: string) {
    const t = target;
    if (!t) return;
    if (t.maxLength > 0) v = v.slice(0, t.maxLength);
    t.value = v;
    value = v;
    t.dispatchEvent(new Event('input', { bubbles: true }));
  }
  function type(s: string) {
    set(value + s);
    sound.play('move');
    if (shift && s !== ' ') shift = false;
  }
  function del() {
    set(value.slice(0, -1));
    sound.play('back');
  }
  function clear() {
    set('');
  }
  function done() {
    const t = target;
    focus.keyboard = null;
    if (!t) return;
    sound.play('confirm');
    t.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
    t.dispatchEvent(new Event('change', { bubbles: true }));
    t.form?.requestSubmit();
  }

  /** Up / down land on the key nearest in x, like desktop. */
  function nearestCol(from: number, to: number, c: number) {
    const a = rows[from];
    const total = (r: K[]) => r.reduce((s, k) => s + k.w, 0);
    let x = 0;
    for (let i = 0; i < c; i++) x += a[i].w;
    const frac = (x + a[c].w / 2) / total(a);
    const b = rows[to];
    let acc = 0;
    for (let i = 0; i < b.length; i++) {
      acc += b[i].w;
      if (frac <= acc / total(b) + 0.0001) return i;
    }
    return b.length - 1;
  }

  function move(d: Dir) {
    sound.play('move');
    if (d === 'left') col = (col - 1 + rows[row].length) % rows[row].length;
    else if (d === 'right') col = (col + 1) % rows[row].length;
    else {
      const to = (row + (d === 'down' ? 1 : -1) + rows.length) % rows.length;
      col = nearestCol(row, to, col);
      row = to;
    }
  }
  function press() {
    sound.play('confirm');
    rows[row][col].act();
  }
</script>

{#if target}
  <div class="kb panel" role="dialog" aria-label="Keyboard">
    <div class="field">
      <span class="txt">{secret ? '•'.repeat(value.length) : value}<i class="caret"></i></span>
      {#if !value}<span class="ph dim">{target.placeholder || target.getAttribute('aria-label') || ''}</span>{/if}
    </div>
    <div class="keys">
      {#each rows as r, ri}
        <div class="row">
          {#each r as k, ci (k.label + ci)}
            <button
              class="key"
              class:on={ri === row && ci === col}
              class:lit={k.label === 'Shift' && shift}
              class:wide={k.w > 1}
              style="flex: {k.w}"
              tabindex="-1"
              onclick={() => { row = ri; col = ci; press(); }}
            >{k.label}</button>
          {/each}
        </div>
      {/each}
    </div>
    <p class="hints dim"><b>OK</b> type · <b>Back</b> close · <b>⏯</b> done{#if app.controller} · <b>X</b> delete · <b>Y</b> space{/if}</p>
  </div>
{/if}

<style>
  .kb {
    position: fixed;
    z-index: 120;
    left: 50%;
    bottom: calc(24px + var(--safe-bottom));
    transform: translateX(-50%);
    width: min(820px, calc(100vw - 48px));
    padding: 16px;
    display: flex;
    flex-direction: column;
    gap: 10px;
    box-shadow: 0 24px 70px rgba(0, 0, 0, 0.55);
    animation: kb-up 0.35s var(--ease) both;
  }
  @keyframes kb-up { from { transform: translate(-50%, 30px); opacity: 0; } }
  .field { position: relative; min-height: 46px; display: flex; align-items: center; padding: 0 14px; border-radius: calc(var(--radius) - 4px); background: var(--bg); border: 1px solid var(--line); font-size: 20px; overflow: hidden; }
  .txt { white-space: pre; overflow: hidden; text-overflow: ellipsis; }
  .ph { position: absolute; left: 16px; pointer-events: none; }
  .caret { display: inline-block; width: 2px; height: 1.1em; margin-left: 1px; vertical-align: -0.15em; background: var(--accent); animation: blink 1s steps(1) infinite; }
  @keyframes blink { 50% { opacity: 0; } }
  .keys { display: flex; flex-direction: column; gap: 6px; }
  .row { display: flex; gap: 6px; }
  .key {
    flex: 1;
    min-width: 0;
    height: clamp(34px, 6.6vh, 52px);
    border-radius: 10px;
    background: var(--panel-hi);
    border: 1px solid var(--line);
    color: var(--text);
    font: inherit;
    font-size: 17px;
    transition: transform 0.12s var(--ease), background 0.15s, box-shadow 0.15s, color 0.15s;
  }
  .key.wide { font-size: 14px; }
  .key.lit { color: var(--accent-text); }
  .key.on { background: var(--accent); color: var(--on-accent); border-color: transparent; transform: scale(1.08); box-shadow: 0 6px 18px rgba(var(--accent-rgb), 0.45); }
  .hints { margin: 0; font-size: 13px; text-align: center; }
  .hints b { color: var(--text); font-weight: 700; }
</style>
