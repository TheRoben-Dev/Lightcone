import { defineConfig, type Plugin } from 'vite';
import { svelte } from '@sveltejs/vite-plugin-svelte';

/** Theme colours that also exist as "--x-rgb" channel triplets (set in themes.ts applyTheme). */
const RGB_VARS = new Set(['bg', 'panel', 'panel-hi', 'line', 'text', 'dim', 'bad', 'accent']);
const MIX = /color-mix\(in srgb,\s*var\(--([a-z-]+)\)\s*(\d+(?:\.\d+)?)%\s*,\s*([^()]+?|[a-z-]+\([^()]*\))\s*\)/g;

/**
 * Samsung TVs before ~2025 (Chromium < 111) drop any declaration that uses color-mix(), which leaves
 * translucent bars and sheets fully transparent. Before each such declaration this adds a fallback:
 * "var(--x) N%, transparent" becomes rgba(var(--x-rgb), N/100), and a mix with another colour keeps
 * the first colour. Browsers that understand color-mix() use the original line that follows.
 */
function colorMixFallback() {
  return {
    postcssPlugin: 'lc-color-mix-fallback',
    Declaration(decl: { prop: string; value: string; cloneBefore(o: { value: string }): void; prev(): { type: string; prop?: string } | undefined }) {
      if (!decl.value.includes('color-mix(')) return;
      const before = decl.prev();
      if (before?.type === 'decl' && before.prop === decl.prop) return; // already has a fallback
      let ok = true;
      const value = decl.value.replace(MIX, (_m, name: string, pct: string, other: string) => {
        const transparent = other.trim() === 'transparent';
        if (transparent) {
          if (RGB_VARS.has(name)) return `rgba(var(--${name}-rgb), ${Number(pct) / 100})`;
          ok = false;
          return _m;
        }
        return `var(--${name})`;
      });
      if (ok && !value.includes('color-mix(')) decl.cloneBefore({ value });
    },
  };
}

export default defineConfig({
  plugins: [svelte()] as Plugin[],
  // chrome94: Samsung TVs from 2023 on (Tizen 7) open this app through the Tizen shell. Older sets
  // (Chromium < 88) can't read Svelte's :where() scoped selectors, so they aren't a target.
  build: { outDir: 'dist', target: ['safari16', 'chrome94'], assetsInlineLimit: 0, chunkSizeWarningLimit: 1500 },
  css: { postcss: { plugins: [colorMixFallback()] } },
  server: {
    port: 5173,
    proxy: { '/api': 'http://127.0.0.1:8650', '/stream': 'http://127.0.0.1:8650' },
  },
});
