/// <reference lib="webworker" />
import { geometryOf, type Kind } from './model/geometry';
import { makePuzzle, type Breadth } from './model/dig';
import { formatValues, parseValues, type Puzzle } from './model/game';
import type { Level } from './model/moves';
import { countSolutions, rate } from './model/solver';

/**
 * Makes puzzles off the page's thread. A beginner cube is a second of digging, an intermediate one
 * up to ten and a key-move one anything from one to a dozen, and the board should not freeze for any.
 */

export type WorkerRequest =
  | { type: 'make'; kind: Kind; level: Level; breadth: Breadth; seed: number }
  | { type: 'paste'; kind: Kind; text: string };

export type WorkerReply =
  | { type: 'progress'; done: number }
  | { type: 'made'; puzzle: Puzzle }
  | { type: 'failed'; message: string };

const post = (reply: WorkerReply) => (self as unknown as DedicatedWorkerGlobalScope).postMessage(reply);

self.addEventListener('message', (event: MessageEvent<WorkerRequest>) => {
  const request = event.data;
  try {
    post({ type: 'made', puzzle: request.type === 'make' ? make(request) : paste(request.kind, request.text) });
  } catch (error) {
    post({ type: 'failed', message: error instanceof Error ? error.message : String(error) });
  }
});

function make(request: Extract<WorkerRequest, { type: 'make' }>): Puzzle {
  const geo = geometryOf(request.kind);
  const made = makePuzzle(geo, { ...request, progress: (done) => post({ type: 'progress', done }) });
  return {
    kind: request.kind,
    // A key-move puzzle is a way of playing as much as a difficulty, whatever its hardest move was.
    level: request.level === 'keymoves' ? 'keymoves' : made.rating.level,
    breadth: request.breadth,
    seed: request.seed,
    givens: formatValues(made.givens),
    solution: formatValues(made.solution),
    rating: made.rating,
  };
}

/**
 * A value string from somewhere else — the experiment's `dig` prints one per puzzle, in the same
 * cell order as here. Nobody here has proved anything about it, so it is counted first: a puzzle
 * with no solution or two is refused rather than played.
 */
function paste(kind: Kind, text: string): Puzzle {
  const geo = geometryOf(kind);
  const cleaned = text.replace(/\s+/g, '');
  if (cleaned.length !== geo.cellCount) {
    throw new Error(`A ${kind} needs ${geo.cellCount} characters, and this has ${cleaned.length}.`);
  }
  const givens = parseValues(cleaned, geo.cellCount);
  const { count, solution } = countSolutions(geo, givens, 2);
  if (count === -1) throw new Error('The search ran out of time before it could say whether this is a proper puzzle.');
  if (count === 0 || !solution) throw new Error('This puzzle has no solution.');
  if (count > 1) throw new Error('This puzzle has more than one solution.');

  const rating = rate(geo, givens, 'intermediate');
  return {
    kind,
    level: rating?.level ?? 'intermediate',
    breadth: 'pasted',
    seed: null,
    givens: formatValues(givens),
    solution: formatValues(solution),
    rating,
  };
}
