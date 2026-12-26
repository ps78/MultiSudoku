import scanWorkerUrl from './scan.worker?worker&url';

/**
 * Puts the scanner in the service worker's cache, so that a scan works with no signal (M6 of
 * docs/ar-plan.md): the screen's chunk and the worker, which carries the reader's weights. Both are
 * fingerprinted files under `/assets/`, which `sw.js` keeps the first time they are fetched — and
 * otherwise that is the first time somebody opens Scan, which may be the moment there is no signal.
 * The solver beside it is already kept, being fetched as the app starts.
 *
 * Asked once the page is idle and controlled: a fetch the service worker does not see is not kept.
 * The worker is fetched, not started — starting it would build the network for nothing. A failure
 * is nobody's business: Scan then loads the way any lazy screen does.
 */
export async function keepScannerOffline(): Promise<void> {
  try {
    const sw = navigator.serviceWorker;
    if (!sw || !navigator.onLine) return;
    await sw.ready;
    if (!sw.controller) {
      await new Promise<void>((resolve) => sw.addEventListener('controllerchange', () => resolve(), { once: true }));
    }
    await idle();
    await import('./Scan');
    await fetch(scanWorkerUrl);
  } catch {
    // Scan will load when opened instead.
  }
}

function idle(): Promise<void> {
  return new Promise((resolve) => {
    if ('requestIdleCallback' in window) window.requestIdleCallback(() => resolve(), { timeout: 10_000 });
    else setTimeout(resolve, 3000);
  });
}
