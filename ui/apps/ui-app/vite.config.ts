import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import basicSsl from '@vitejs/plugin-basic-ssl';
import { scanSet } from './scan-set.mjs';

// The dev server's own environment, without pulling @types/node into an app that otherwise has no
// node code in it. Only one variable is read, and it is read once.
declare const process: { env: Record<string, string | undefined> };

// Where /api goes. The browser always talks to this dev server, which forwards to the API host, so
// the page stays on one origin and no CORS negotiation is involved — and the same UI can be pointed
// at a local host or at the Pi by changing one environment variable. run_player.ps1 sets it to
// the Pi; run_player_local.ps1 leaves it alone.
const apiTarget = process.env.MULTISUDOKU_API_TARGET || 'http://localhost:5199';

// Serve over HTTPS on every interface, so that a phone on the same network can open the dev server
// and be given a camera: `getUserMedia` exists only in a secure context, and a LAN address over
// plain HTTP is not one. The certificate is self-signed, made on first use, and has to be accepted
// once per device. Set by the `-Https` switch on the player launchers.
const https = process.env.MULTISUDOKU_HTTPS === '1';

/**
 * What this build is called, so a running copy can tell whether it is the current one.
 *
 * A timestamp rather than a git hash: it needs to be different for every build and readable in a
 * bug report, and it must not need a git checkout to produce one — the image is built on the Pi
 * from a shipped tree. `MULTISUDOKU_BUILD` overrides it where something upstream already has a
 * better name for this build.
 */
const buildId = process.env.MULTISUDOKU_BUILD || new Date().toISOString();

/**
 * Writes `version.json` beside the app, holding nothing but the id above.
 *
 * This is how an installed copy finds out a deploy has happened. It cannot be asked of the service
 * worker, which is the usual way: `sw.js` is the same bytes in every build, so the browser's own
 * update check compares it against itself and correctly concludes that nothing has changed. And it
 * cannot be read off `index.html` without parsing it for asset names. One small file, fetched with
 * no caching, answers it outright.
 *
 * `emitFile` rather than writing to disk, so this plugin needs no filesystem and the config stays
 * free of node types.
 */
function versionFile() {
  return {
    name: 'multisudoku-version',
    generateBundle(this: { emitFile: (file: { type: 'asset'; fileName: string; source: string }) => void }) {
      this.emitFile({
        type: 'asset',
        fileName: 'version.json',
        source: JSON.stringify({ build: buildId }),
      });
    },
  };
}

export default defineConfig({
  plugins: [react(), versionFile(), scanSet(), ...(https ? [basicSsl({ name: 'multisudoku-dev' })] : [])],

  // Read by the update check, which compares it against what version.json says. Inlined at build
  // time, so the running app carries its own name rather than having to ask for it.
  define: { __BUILD_ID__: JSON.stringify(buildId) },
  server: {
    port: 5174,
    strictPort: true,
    ...(https ? { host: true } : {}),
    proxy: {
      '/api': {
        target: apiTarget,
        changeOrigin: true,
      },
    },
  },

  // `vite preview`, which serves the built app rather than the source. The same proxy, because this
  // is the only way to exercise the parts that exist solely in a production build: the service
  // worker is registered in PROD only, so installing, working offline and noticing a deploy cannot
  // be tried on the dev server at all.
  preview: {
    port: 5175,
    strictPort: true,
    proxy: {
      '/api': {
        target: apiTarget,
        changeOrigin: true,
      },
    },
  },
});
