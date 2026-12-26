import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// The lab as a page of its own, with no backend: no /api proxy, nothing to point anywhere. The
// deployment does not use this — the player imports the lab and builds it as one of its own screens
// (src/CubeLab.tsx) — so this is for working on it, and `play` for timing it. The port is the next
// free one after the player's preview (5175) and, like the apps', fails loudly rather than moving.
export default defineConfig({
  plugins: [react()],
  worker: { format: 'es' },
  server: { port: 5176, strictPort: true },
  preview: { port: 5177, strictPort: true },
});
