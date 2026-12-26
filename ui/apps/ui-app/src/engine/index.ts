import { api } from '@multisudoku/shared';
import { spawnEngine, startEngine } from './engine';
import { createSolver } from './solver';

export type { Analysis, Solver } from './solver';

/**
 * The player's solver: the engine in this browser once it has loaded, the server until then.
 *
 * Started as the app is, rather than with the first puzzle, so that the runtime is usually loaded
 * by the time anybody presses Hint. After the first visit its files come out of the browser's cache.
 */
export const solver = createSolver(api, startEngine(), spawnEngine);
