<script lang="ts">
  // Six digit boxes for setup, pairing and PIN codes. Paste or autofill spreads the digits.
  let {
    value = $bindable(''),
    length = 6,
    big = false,
    secret = false,
    disabled = false,
    oncomplete,
  }: { value?: string; length?: number; big?: boolean; secret?: boolean; disabled?: boolean; oncomplete?: (v: string) => void } = $props();

  let inputs: HTMLInputElement[] = [];
  const digits = $derived(Array.from({ length }, (_, i) => value[i] ?? ''));

  function set(v: string) {
    value = v.replace(/\D/g, '').slice(0, length);
    if (value.length === length) oncomplete?.(value);
  }
  function onInput(i: number, e: Event) {
    const v = (e.target as HTMLInputElement).value.replace(/\D/g, '');
    if (v.length > 1) {
      set(value.slice(0, i) + v);
      inputs[Math.min(length - 1, i + v.length)]?.focus();
    } else {
      const arr = digits.slice();
      arr[i] = v;
      set(arr.join(''));
      if (v && i < length - 1) inputs[i + 1]?.focus();
    }
    (e.target as HTMLInputElement).value = digits[i] ?? '';
  }
  function onKey(i: number, e: KeyboardEvent) {
    if (e.key === 'Backspace' && !digits[i] && i > 0) {
      set(value.slice(0, i - 1));
      inputs[i - 1]?.focus();
    }
  }
  $effect(() => {
    if (value === '') inputs[0]?.focus();
  });
</script>

<div class="code" class:big role="group" aria-label="Code">
  {#each digits as d, i}
    <input
      bind:this={inputs[i]}
      value={d}
      type={secret ? 'password' : 'text'}
      inputmode="numeric"
      autocomplete={i === 0 ? 'one-time-code' : 'off'}
      maxlength={i === 0 ? length : 1}
      {disabled}
      oninput={(e) => onInput(i, e)}
      onkeydown={(e) => onKey(i, e)}
      aria-label="Digit {i + 1}"
    />
  {/each}
</div>

<style>
  .code {
    display: flex;
    gap: 7px;
    justify-content: center;
  }
  .code input {
    width: 42px;
    height: 50px;
    text-align: center;
    font-size: 22px;
    font-weight: 700;
    border-radius: var(--radius);
    background: var(--bg);
    border: 1px solid var(--line);
    outline: none;
    transition: border-color 0.2s, box-shadow 0.2s;
    min-width: 0;
  }
  .big {
    margin: 8px 0 6px;
  }
  .big input {
    width: 48px;
    height: 60px;
    font-size: 26px;
  }
  .code input:focus {
    border-color: var(--accent);
    box-shadow: 0 0 0 4px rgba(var(--accent-rgb), 0.18);
  }
</style>
