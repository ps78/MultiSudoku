import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// The dev server's own environment, without pulling @types/node into an app that otherwise has no
// node code in it. Only one variable is read, and it is read once.
declare const process: { env: Record<string, string | undefined> };

// Where /api goes. The browser always talks to this dev server, which forwards to the API host, so
// the page stays on one origin and no CORS negotiation is involved — and the same UI can be pointed
// at a local host or at the Pi by changing one environment variable. run_builder.ps1 sets it to
// the Pi; run_builder_local.ps1 leaves it alone.
const apiTarget = process.env.MULTISUDOKU_API_TARGET || 'http://localhost:5199';

/**
 * Cloudflare Access service token headers, when the launcher found a token to pass through.
 *
 * The builder's published hostname has an Access application in front of it, and this dev server is
 * not a browser: it has no Access cookie and would be answered with a redirect to a login page on
 * every api call — which surfaces in the UI as everything being mysteriously empty rather than as an
 * error anybody reads. A service token is the same proof without a browser, and the host verifies it
 * like any other assertion.
 *
 * Empty is the normal case: a dev server pointed at a local backend needs none of this, and sending
 * headers to `localhost` would only be a credential going somewhere it is not wanted.
 */
const accessHeaders: Record<string, string> =
  process.env.MULTISUDOKU_ACCESS_CLIENT_ID && process.env.MULTISUDOKU_ACCESS_CLIENT_SECRET
    ? {
        'CF-Access-Client-Id': process.env.MULTISUDOKU_ACCESS_CLIENT_ID,
        'CF-Access-Client-Secret': process.env.MULTISUDOKU_ACCESS_CLIENT_SECRET,
      }
    : {};

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': {
        target: apiTarget,
        changeOrigin: true,
        headers: accessHeaders,
      },
    },
  },
});
