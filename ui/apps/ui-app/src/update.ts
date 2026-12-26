import { useCallback, useEffect, useRef, useState } from 'react';

/**
 * Noticing that a new version has been deployed, and taking it.
 *
 * This exists because an installed app on a phone does not reload. A tab does — you come back to it
 * and eventually navigate, and the service worker's network-first shell hands you the new build.
 * A home-screen app that is *resumed* rather than started never navigates at all: the document is
 * the one that was opened days ago, and nothing in it ever asks whether it is still current. The
 * app can sit on a version for as long as Android keeps it in memory, which is a long time.
 *
 * The usual answer is the service worker's own update lifecycle, and it does not apply here.
 * `sw.js` is a static file with no build stamp in it, so it is byte-identical in every deploy and
 * the browser's update check compares it against itself and correctly finds no change. Rather than
 * stamp a version into the worker — which would make every deploy replace the worker as well as the
 * app, for the sake of a number — the app asks a question it can ask directly: **is the build id
 * the server is serving still the one I am?**
 */

/** Written in at build time by `vite.config.ts`. */
declare const __BUILD_ID__: string;

/** What this copy of the app is. */
export const BUILD_ID: string = typeof __BUILD_ID__ === 'string' ? __BUILD_ID__ : 'dev';

/**
 * How often to ask, while the app is in front.
 *
 * Half an hour, which is not the interesting case: the check that matters is the one on the way
 * back from somewhere else, and this is only here so that a copy left open all day still notices.
 */
const EVERY_MS = 30 * 60 * 1000;

export type UpdateState = 'current' | 'checking' | 'ready';

/** Whether the server is serving a different build from this one. Null when it could not be asked. */
async function serverBuild(): Promise<string | null> {
  try {
    // `no-store` and a changing query between them defeat both the browser's cache and any edge in
    // front of it. The service worker is told to leave this path alone for the same reason — a
    // cached answer to "are you still current" is the one answer that is never useful.
    const response = await fetch(`/version.json?at=${Date.now()}`, { cache: 'no-store' });
    if (!response.ok) return null;

    const body = (await response.json()) as { build?: unknown };

    return typeof body.build === 'string' ? body.build : null;
  } catch {
    // Offline, or the server is between deploys. Neither is worth reporting: the app goes on
    // working and the next check is a few minutes away.
    return null;
  }
}

/**
 * Throws away the cached copies of the old build's files.
 *
 * Asked of the worker rather than done here, because the cache names are its business. Without it
 * the old build's assets sit in storage for ever: they are addressed by fingerprint, so nothing
 * ever overwrites them and nothing ever asks for them again either.
 */
async function dropCachedAssets(): Promise<void> {
  try {
    const registration = await navigator.serviceWorker?.getRegistration();
    registration?.active?.postMessage({ type: 'drop-caches' });
  } catch {
    /* no worker, or it is not controlling this page: the reload below is still worth doing */
  }
}

/**
 * Whether there is a new version, and how to take it.
 *
 * Checked on three occasions, which between them cover how the app is actually used: when it
 * starts, whenever it comes back to the front — the one that matters for an installed app, since
 * that is the only moment a resumed copy does anything at all — and on a slow timer for a copy that
 * is simply left open.
 *
 * Nothing reloads on its own while a puzzle is open. The board survives a reload, being written to
 * storage on every change, but the selected cell and the undo stack of the current sitting do not,
 * and taking those away mid-solve to install something the player did not ask for is not an
 * improvement. `apply` is what the banner and the button in Settings call.
 */
export function useUpdate(safeToReload: boolean) {
  const [state, setState] = useState<UpdateState>('current');

  // Read inside the callback rather than listed as a dependency: the check should not be torn down
  // and rebuilt every time a puzzle is opened or left.
  const safe = useRef(safeToReload);
  safe.current = safeToReload;

  const apply = useCallback(() => {
    void dropCachedAssets().finally(() => {
      // The navigation is what fetches the new index.html — the worker serves navigations network
      // first — and the new index names new fingerprinted assets, which miss the cache and are
      // fetched. Nothing else has to be invalidated by hand.
      window.location.reload();
    });
  }, []);

  const check = useCallback(async (): Promise<UpdateState> => {
    setState((current) => (current === 'ready' ? current : 'checking'));

    const build = await serverBuild();

    // Unknown, or unchanged, or this is a dev build that was never stamped: all three mean there is
    // nothing to offer, and none of them is a fault worth a message.
    if (build === null || build === BUILD_ID || BUILD_ID === 'dev') {
      setState('current');
      return 'current';
    }

    setState('ready');
    return 'ready';
  }, []);

  useEffect(() => {
    let alive = true;

    const run = () => {
      if (document.visibilityState !== 'visible') return;

      void check().then((next) => {
        // Coming back to a finished screen with a new version waiting is the moment to take it
        // without asking: there is nothing on screen to lose, and this is what makes an installed
        // app quietly current the next time it is opened.
        if (alive && next === 'ready' && safe.current) apply();
      });
    };

    run();

    const timer = window.setInterval(run, EVERY_MS);
    document.addEventListener('visibilitychange', run);

    return () => {
      alive = false;
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', run);
    };
  }, [apply, check]);

  return { state, check, apply };
}
