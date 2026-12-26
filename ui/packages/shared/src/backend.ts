import { useSyncExternalStore } from 'react';
import { api } from './client';
import type { Health } from './types';

/**
 * Which backend the page is actually talking to.
 *
 * Nothing about the page says. Both dev servers proxy `/api` to whatever `MULTISUDOKU_API_TARGET`
 * pointed them at, so the browser is always on one origin and the address bar reads the same
 * whether the answers are coming from the Pi's three-million-puzzle store or from a host started
 * two minutes ago against a local database. That is a pleasant property — no CORS, no cookie
 * trouble, one UI that can be aimed anywhere — and it is how an afternoon gets spent wondering why
 * a change to the store had no effect, or worse, editing what turns out to be the real one.
 *
 * So the host says. `/api/health` reports its ASP.NET environment, the deployment pins that to
 * `Production` in `docker-compose.yml`, and anything else is a host somebody started by hand.
 *
 * Shared because both apps have the question and it has one answer. A store rather than a prop,
 * because it is a fact about the page rather than about any component: answered once, unable to
 * change while the page is open, and wanted by every header. Threading it down to reach four bars
 * across two apps would be ceremony around a constant.
 */

/** What the host last said about itself, or null before it has been asked. */
let backend: Health | null = null;

/**
 * Whether the question is already settled or in flight.
 *
 * Set by {@link rememberBackend} as well as by {@link askBackend}, which is what lets an app that
 * asks `/health` for its own reasons — the player, which needs `signIn` before it renders anything
 * — hand the answer over and spare the extra request.
 */
let asked = false;

const listeners = new Set<() => void>();

/** Records what the host said about itself. */
export function rememberBackend(health: Health): void {
  asked = true;

  if (backend?.environment === health.environment) return;

  backend = health;
  for (const listener of listeners) listener();
}

/**
 * Asks the host what it is, unless somebody already has.
 *
 * Idempotent, and it forgets a failure so that a host which was not up when the page loaded can
 * still answer on a later mount. A failure is otherwise ignored: an app that cannot reach its
 * backend has larger things to report than which backend it could not reach.
 */
export function askBackend(): void {
  if (asked) return;
  asked = true;

  void api
    .health()
    .then(rememberBackend)
    .catch(() => {
      asked = false;
    });
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);

  return () => {
    listeners.delete(listener);
  };
}

function snapshot(): Health | null {
  return backend;
}

/** What the host said, re-rendering the caller when the answer arrives. */
export function useBackend(): Health | null {
  return useSyncExternalStore(subscribe, snapshot, snapshot);
}

/** What a badge should say about a backend, or null when there is nothing worth saying. */
export interface BackendNote {
  /** A word, for the pill. */
  text: string;
  /** The whole story, for its tooltip. */
  title: string;
}

/**
 * The note to show for a health answer, or null for the published backend.
 *
 * Null for `Production`, which is the deployment, and null again when the host said nothing at all
 * — one built before this was reported. Silence there is deliberate: a badge that appeared against
 * the real Pi because it is running older code would teach everyone to ignore the badge.
 */
export function describeBackend(health: Health | null): BackendNote | null {
  const environment = health?.environment;

  if (!environment || environment === 'Production') return null;

  const local = environment === 'Development';

  return {
    text: local ? 'local' : environment.toLowerCase(),
    title: local
      ? 'Not the Pi. This app is talking to an API host started by hand — a local database, and ' +
        'whatever has been imported into it.'
      : `Not the Pi. This app is talking to an API host running in the ${environment} environment.`,
  };
}
