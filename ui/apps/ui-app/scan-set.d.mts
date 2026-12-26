import type { Plugin } from 'vite';

/** Serves and stores the scan lab's acceptance set, `Resources/scans/`, under `/__scans`. Dev server only. */
export function scanSet(): Plugin;
