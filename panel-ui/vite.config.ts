import { defineConfig } from 'vite';
import { svelte } from '@sveltejs/vite-plugin-svelte';

// The Panel server (AmoyFeels.Panel tool) listens on 127.0.0.1:5177 and serves
// this bundle in production. In dev, Vite serves the UI and proxies /api there.
export default defineConfig({
  plugins: [svelte()],
  server: {
    proxy: {
      '/api': {
        target: 'http://127.0.0.1:5177',
        changeOrigin: false
      }
    }
  },
  build: {
    outDir: 'dist',
    emptyOutDir: true
  }
});
