/**
 * The service worker, which exists so the app can be installed and so a lost signal is not the end
 * of a puzzle somebody is halfway through.
 *
 * What it deliberately does NOT do is cache anything under /api. That is the whole of the thinking
 * here. Every interesting response is about one signed-in person - their solves, their devices, who
 * plays here - and a cache is shared by everyone who uses the browser. Caching those would mean a
 * phone handed to somebody else could serve them the previous person's answers out of storage, long
 * after the session behind them was revoked. A revoked session that still answers is not revoked.
 * So /api requests are not touched at all: they go to the network, and when there is no network
 * they fail, and the app says so.
 *
 * Everything else is the app itself, which is the same bytes for everybody:
 *
 *   navigations   network first, falling back to the cached shell. First, because a deploy has to
 *                 be visible on the next load - a cache-first shell would pin whatever version was
 *                 installed until somebody cleared their browser, which is the classic way a
 *                 service worker turns into a bug nobody can reproduce.
 *   version.json  not touched, like /api. It is the one question whose whole point is to be asked
 *                 of the server, and a cached answer to "are you still the current build" is the
 *                 one answer that is never useful.
 *   /assets/*     cache first. Vite fingerprints these, so a given URL is immutable and a hit is
 *                 always correct.
 *   /engine/*     the solver, which is what lets a hint be had with no signal. Cache first, being
 *                 fingerprinted by the .NET publish - except dotnet.js and /solver-worker.js, which
 *                 name the rest and so go to the network first, as a navigation does.
 *   icons etc.   cache first, for the same reason, refreshed on the next version.
 *
 * Hand written rather than generated because it is forty lines and the generated kind hides exactly
 * the decision above.
 */

// Bumping this drops every previous cache on activation. The other way an old asset leaves is the
// `drop-caches` message below, which the app sends when it is about to reload into a new build.
const VERSION = 'v1';
const SHELL = `multisudoku-shell-${VERSION}`;
const ASSETS = `multisudoku-assets-${VERSION}`;

/** Enough to render something useful with no network. The hashed assets arrive as they are used. */
const SHELL_URLS = ['/', '/manifest.webmanifest', '/icon-192.png'];

self.addEventListener('install', (event) => {
  event.waitUntil(
    caches
      .open(SHELL)
      .then((cache) => cache.addAll(SHELL_URLS))
      // A failed precache must not leave the old worker in place forever; the fetch handler copes
      // with an empty cache, so this is a slower first load rather than a broken install.
      .catch(() => undefined)
      .then(() => self.skipWaiting()),
  );
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches
      .keys()
      .then((names) =>
        Promise.all(names.filter((name) => name !== SHELL && name !== ASSETS).map((n) => caches.delete(n))),
      )
      .then(() => self.clients.claim()),
  );
});

/**
 * Throws away what was cached for an older build.
 *
 * Sent by the app when it has noticed a deploy and is about to reload into it. Assets are addressed
 * by fingerprint, so the old ones are never overwritten and never asked for again — without this
 * they would sit in storage for the life of the installation, one full copy of the app per deploy.
 *
 * The shell is dropped as well, because the entry it holds is `/` — the old index.html, naming the
 * old assets. It is refilled by the very next navigation, which is the reload that follows.
 */
self.addEventListener('message', (event) => {
  if (event.data?.type !== 'drop-caches') return;

  event.waitUntil(caches.keys().then((names) => Promise.all(names.map((n) => caches.delete(n)))));
});

self.addEventListener('fetch', (event) => {
  const request = event.request;

  // Only ordinary reads of our own origin. A POST is never replayable from a cache, and another
  // origin's response is not ours to keep.
  if (request.method !== 'GET') return;

  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;

  // The line this file exists to draw. Not intercepted, not cached, not fallen back to.
  if (url.pathname.startsWith('/api/')) return;

  // And the update check, for a different reason: it is asking whether this worker is serving a
  // stale build, so answering it out of this worker's own cache would be the bug it exists to find.
  if (url.pathname === '/version.json') return;

  if (url.pathname.startsWith('/assets/')) {
    event.respondWith(cacheFirst(request, ASSETS));
    return;
  }

  // The solver. Its files are fingerprinted like /assets except the two that name the rest — the
  // runtime's dotnet.js and the worker that loads it — which are asked of the network first, the
  // way index.html is, and kept only so that a puzzle can still be solved here with no signal.
  if (url.pathname === '/solver-worker.js' || url.pathname === '/engine/_framework/dotnet.js') {
    event.respondWith(networkFirst(request, ASSETS));
    return;
  }

  if (url.pathname.startsWith('/engine/')) {
    event.respondWith(cacheFirst(request, ASSETS));
    return;
  }

  if (request.mode === 'navigate') {
    event.respondWith(navigateOrShell(request));
    return;
  }

  event.respondWith(cacheFirst(request, SHELL));
});

/** Immutable by construction: a hit is always right, and a miss is stored for next time. */
async function cacheFirst(request, cacheName) {
  const cached = await caches.match(request);
  if (cached) return cached;

  const response = await fetch(request);

  if (response.ok) {
    const cache = await caches.open(cacheName);
    cache.put(request, response.clone());
  }

  return response;
}

/** The network, keeping what it says; what was kept last only when there is no network. */
async function networkFirst(request, cacheName) {
  try {
    const response = await fetch(request);

    if (response.ok) {
      const cache = await caches.open(cacheName);
      cache.put(request, response.clone());
    }

    return response;
  } catch (offline) {
    const cached = await caches.match(request);
    if (cached) return cached;

    throw offline;
  }
}

/**
 * The network, and the last good shell only if there is none.
 *
 * The shell that is kept is the one the server last answered with, so the version served offline is
 * the version that was last actually reachable rather than the one installed months ago.
 */
async function navigateOrShell(request) {
  try {
    const response = await fetch(request);

    if (response.ok) {
      const cache = await caches.open(SHELL);
      cache.put('/', response.clone());
    }

    return response;
  } catch (offline) {
    const cached = await caches.match('/');
    if (cached) return cached;

    throw offline;
  }
}
