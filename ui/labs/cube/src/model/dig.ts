import type { Geometry } from './geometry';
import { seeded, shuffle } from './digits';
import type { Level, PassName } from './moves';
import { onto, randomCube } from './solutions';
import { rate, rateKeyMoves, solve, walk, type Rating } from './solver';

/**
 * Making a puzzle: a full solution, dug down while the level's oracle can still solve it, then
 * — if asked — given back a little room.
 *
 * The digging is the experiment's `dig`: clues taken away in random order, each kept out only if a
 * solver at the level, with no uniqueness techniques and no guessing, still finishes. That makes
 * the result proper by construction and minimal with respect to that solver.
 *
 * **Minimal is narrow.** The plan measured it: a minimal cube offers about two cells to fill at a
 * time and keeps coming down to one, somewhere in 729. That is the tedium this lab is trying to
 * take out, so `breadth` hands clues back after the dig, choosing cells the solve would fill shortly
 * after its narrowest moments, until no stretch of the solve is narrower than asked. A clue handed
 * back can only make the puzzle easier and can never make it improper.
 */

export type Breadth = 'minimal' | 'gentle' | 'roomy';

/** The fewest cells a walk through the puzzle may have ready at once, at each breadth. */
export const BREADTH_FLOOR: Record<Breadth, number> = { minimal: 1, gentle: 3, roomy: 6 };

export interface Made {
  givens: Uint8Array;
  solution: Uint8Array;
  rating: Rating;
  seed: number;
}

export interface MakeOptions {
  level: Level;
  breadth: Breadth;
  seed: number;
  /** Called as the dig goes, with how much of it is done, 0 to 1. */
  progress?: (done: number) => void;
}

export function makePuzzle(geo: Geometry, options: MakeOptions): Made {
  if (options.level === 'keymoves') return makeKeyMovePuzzle(geo, options);
  const random = seeded(options.seed);
  const solution = onto(geo, randomCube(random));
  const givens = solution.slice();

  const order = shuffle([...Array(geo.cellCount).keys()], random);
  order.forEach((cell, i) => {
    const kept = givens[cell]!;
    givens[cell] = 0;
    if (!solve(geo, givens, options.level).solved) givens[cell] = kept;
    if (options.progress && i % 16 === 0) options.progress((0.85 * i) / order.length);
  });

  widen(geo, givens, solution, options.level, BREADTH_FLOOR[options.breadth], random);
  options.progress?.(1);

  const rating = rate(geo, givens, options.level);
  if (!rating) throw new Error('A dug puzzle stopped being solvable.');
  return { givens, solution, rating, seed: options.seed };
}

/**
 * Hands clues back until a walk through the puzzle never has fewer than `floor` things to do — the
 * end excepted, where the cells run out — or until a ceiling on the clues says enough.
 *
 * For each narrow stretch of the walk, one clue: a cell the walk fills a few steps *after* the
 * narrow moment, never the one it fills there, which is the one thing there was to do and as a clue
 * would only make the moment narrower still. A cell that was about to open up anyway costs the
 * puzzle little, and as a clue it pins down its peers early, which is what widens the moment
 * before it. Chosen at random among the next handful so that the clues spread rather than pile up,
 * and on an intermediate puzzle never one that takes away much of what it was made to need: a clue
 * that removes a stall is a clue that made the puzzle easier, not roomier.
 */
function widen(
  geo: Geometry,
  givens: Uint8Array,
  solution: Uint8Array,
  level: Level,
  floor: number,
  random: () => number,
): void {
  if (floor <= 1) return;
  const ceiling = Math.round(geo.cellCount * 0.25);
  let clues = givens.reduce((n, v) => n + (v ? 1 : 0), 0);
  // How often the dug puzzle needs more than a single; room may cost a quarter of that, no more.
  const needs = Math.ceil(solve(geo, givens, level).stalls * 0.75);

  // Each round is a walk through the whole solve, which on an intermediate cube is a second or so;
  // a beginner puzzle is roomy after one or two, and an intermediate one is given three.
  const rounds = level === 'beginner' ? 12 : 3;
  for (let round = 0; round < rounds && clues < ceiling; round++) {
    const { steps } = walk(geo, givens, level);
    let added = 0;
    let lastPick = -Infinity;
    steps.forEach((s, i) => {
      // A stall — nothing ready, only an elimination to make — is the moment an intermediate puzzle
      // exists for, and is left alone. Room is for the stretches between them.
      if (s.ready === 0) return;
      if (s.options >= Math.min(floor, s.remaining) || i - lastPick < 8 || clues >= ceiling) return;
      const ahead = shuffle(steps.slice(i + 1, i + 7).filter((t) => t.cell >= 0), random);
      for (const { cell } of ahead) {
        givens[cell] = solution[cell]!;
        // An intermediate puzzle has to stay one: room is not worth the technique it was made for.
        if (level === 'intermediate' && solve(geo, givens, level).stalls < needs) {
          givens[cell] = 0;
          continue;
        }
        clues++;
        added++;
        lastPick = i;
        return;
      }
    });
    if (added === 0) return;
  }
}

// ---- key-move puzzles ---------------------------------------------------------------------------

/**
 * What a key-move puzzle is dug with: the singles and the sub-cube rule, nothing else. The board
 * fills the singles by itself, so what is left for the player is exactly what the rule is needed
 * for — the engine's eliminations are still on offer to them, but the puzzle never needs one.
 */
export const KEY_MOVE_PASSES: readonly PassName[] = ['singles', 'naked', 'subcube'];

/** Fresh cubes tried before settling for the best of them. */
const KEY_MOVE_ATTEMPTS = 8;

/** Fewer key moves than this and the cube is over before it has begun. */
const KEY_MOVE_FLOOR = 4;

/**
 * A cube for key-move play: dug with `KEY_MOVE_PASSES`, then judged as `rateKeyMoves` plays it.
 * Kept at once if it is everything one should be:
 *
 * - **it needs the sub-cube rule**: the engine's ten techniques alone stall on it;
 * - **no blind stalls**: at every stall there is one move that sets something off, so no step asks
 *   for a strike on faith that a second one will pay;
 * - **enough key moves** to be a game rather than a single insight.
 *
 * Measured in the scratch experiment that led here, about one cube in three is all three, so it digs
 * up to `KEY_MOVE_ATTEMPTS` fresh cubes and otherwise keeps the one that came closest — in that
 * order of importance. Deterministic in the seed, like every other puzzle here.
 */
function makeKeyMovePuzzle(geo: Geometry, options: MakeOptions): Made {
  let best: { made: Made; score: number[] } | null = null;
  for (let attempt = 0; attempt < KEY_MOVE_ATTEMPTS; attempt++) {
    const random = seeded(options.seed + attempt * 1_000_003);
    const solution = onto(geo, randomCube(random));
    const givens = solution.slice();
    const order = shuffle([...Array(geo.cellCount).keys()], random);
    const share = 1 / KEY_MOVE_ATTEMPTS;
    order.forEach((cell, i) => {
      const kept = givens[cell]!;
      givens[cell] = 0;
      if (!solve(geo, givens, 'keymoves', KEY_MOVE_PASSES).solved) givens[cell] = kept;
      if (options.progress && i % 32 === 0) options.progress((attempt + (0.8 * i) / order.length) * share);
    });

    const keyMoves = rateKeyMoves(geo, givens);
    const rating = rate(geo, givens, 'keymoves');
    if (!keyMoves || !rating) continue;
    const needsRule = !solve(geo, givens, 'intermediate').solved;
    const made: Made = { givens, solution, rating: { ...rating, keyMoves }, seed: options.seed };
    const score = [needsRule ? 0 : 1, keyMoves.blind, keyMoves.keyMoves < KEY_MOVE_FLOOR ? 1 : 0, -keyMoves.keyMoves];
    if (score[0] === 0 && score[1] === 0 && score[2] === 0) {
      options.progress?.(1);
      return made;
    }
    if (!best || lexLess(score, best.score)) best = { made, score };
  }
  options.progress?.(1);
  if (!best) throw new Error('No key-move cube came out solvable.');
  return best.made;
}

function lexLess(a: readonly number[], b: readonly number[]): boolean {
  for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return a[i]! < b[i]!;
  return false;
}
