import type { Geometry } from './geometry';
import { ALL, bit, count, first } from './digits';
import { SINGLE_TIERS, TECHNIQUES, distinctPlacements, findMoves, type Level, type Move, type PassName, type TechniqueName } from './moves';

/**
 * Solving with the moves of `moves.ts`: the oracle the digger asks whether a puzzle is still
 * solvable, the walk a rating is measured on, and a brute-force count for checking a puzzle that
 * came from somewhere else.
 *
 * No technique here assumes the answer is unique and none guesses, so a solve that finishes proves
 * the puzzle has exactly one solution — the rule `SimpleMultiSolver.CreateTargeted` and the
 * experiment's digger keep, for the same reason.
 */

/** What may still go in each cell, given the values and anything struck out by hand. */
export function candidatesOf(geo: Geometry, values: Uint8Array, struck?: Uint16Array): Uint16Array {
  const used = new Uint16Array(geo.houses.length);
  for (const house of geo.houses) {
    let m = 0;
    for (const c of house.cells) if (values[c]) m |= bit(values[c]!);
    used[house.index] = m;
  }

  const cand = new Uint16Array(geo.cellCount);
  for (let c = 0; c < geo.cellCount; c++) {
    if (values[c]) continue;
    let taken = struck ? struck[c]! : 0;
    for (const h of geo.cellHouses[c]!) taken |= used[h]!;
    cand[c] = ALL & ~taken;
  }
  return cand;
}

/** A position being solved: values and candidates, kept in step by `place`. */
interface Work {
  values: Uint8Array;
  cand: Uint16Array;
}

function place(geo: Geometry, w: Work, cell: number, digit: number): boolean {
  if (w.values[cell]) return w.values[cell] === digit;
  if (!(w.cand[cell]! & bit(digit))) return false;
  w.values[cell] = digit;
  w.cand[cell] = 0;
  const m = ~bit(digit);
  for (const p of geo.peers[cell]!) w.cand[p]! &= m;
  return true;
}

/** Applies a move. False when it cannot be, which on a proper puzzle never happens. */
function apply(geo: Geometry, w: Work, move: Move): boolean {
  if (move.place) return place(geo, w, move.place.cell, move.place.digit);
  for (const { cell, digit } of move.eliminate) w.cand[cell]! &= ~bit(digit);
  return true;
}

function stuck(geo: Geometry, w: Work): boolean {
  for (let c = 0; c < geo.cellCount; c++) if (!w.values[c] && !w.cand[c]) return true;
  return false;
}

export interface SolveResult {
  solved: boolean;
  values: Uint8Array;
  /** The dearest technique the solve used. */
  hardest: TechniqueName | null;
  /** Rounds in which no single was on offer, so something harder had to be used. */
  stalls: number;
}

/**
 * Solves as far as the level's techniques reach, cheapest first, applying everything the cheapest
 * technique offers in one go. Fast, which is what the digger needs: it asks once per cell. `passes`
 * narrows the techniques to those groups, as `findMoves` does.
 */
export function solve(geo: Geometry, givens: Uint8Array, level: Level, passes?: readonly PassName[]): SolveResult {
  const w: Work = { values: givens.slice(), cand: candidatesOf(geo, givens) };
  let hardest: TechniqueName | null = null;
  let stalls = 0;
  let filled = w.values.reduce((n, v) => n + (v ? 1 : 0), 0);
  const failed = () => ({ solved: false, values: w.values, hardest, stalls });

  while (filled < geo.cellCount) {
    const moves = findMoves(geo, w.values, w.cand, { level, cheapestOnly: true, passes });
    if (moves.length === 0) break;
    if (TECHNIQUES[moves[0]!.technique].level !== 'beginner') stalls++;
    for (const move of moves) {
      if (!hardest || TECHNIQUES[move.technique].score > TECHNIQUES[hardest].score) hardest = move.technique;
      if (move.place && !w.values[move.place.cell]) filled++;
      if (!apply(geo, w, move)) return failed();
    }
    if (stuck(geo, w)) return failed();
  }
  return { solved: filled === geo.cellCount, values: w.values, hardest, stalls };
}

export interface Step {
  technique: TechniqueName;
  /** How many different cells were ready to fill: singles of every kind the level allows. */
  ready: number;
  /**
   * How many things there were to do: the ready cells, or where there were none, the eliminations
   * of the cheapest kind on offer. What a player choosing their next move chooses between.
   */
  options: number;
  /** Empty cells before the step. The last few steps cannot help being narrow. */
  remaining: number;
  /** The cell the step filled, or -1 for one that only struck candidates out. */
  cell: number;
}

export interface Walk {
  solved: boolean;
  steps: Step[];
}

/**
 * Solves one move at a time, the way a person does, noting at every step how many cells were
 * ready to fill. Slower than `solve` — every step looks at the whole board — so it is for rating a
 * puzzle once, not for digging one.
 *
 * The move taken is the first of the cheapest technique on offer, which is what the engine's
 * solver does too. Options count placements by any single, naked ones included: the number a
 * player with the board's help could choose between.
 */
export function walk(geo: Geometry, givens: Uint8Array, level: Level): Walk {
  const w: Work = { values: givens.slice(), cand: candidatesOf(geo, givens) };
  const steps: Step[] = [];
  let filled = w.values.reduce((n, v) => n + (v ? 1 : 0), 0);

  while (filled < geo.cellCount) {
    const singles = findMoves(geo, w.values, w.cand, { level: 'beginner' });
    let ready = distinctPlacements(singles);
    if (level !== 'beginner') {
      const cells = new Set(singles.map((m) => m.place!.cell));
      for (let c = 0; c < geo.cellCount; c++) if (!w.values[c] && count(w.cand[c]!) === 1) cells.add(c);
      ready = cells.size;
    }

    const moves = singles.length > 0 || level === 'beginner'
      ? singles
      : findMoves(geo, w.values, w.cand, { level, cheapestOnly: true });
    if (moves.length === 0) break;

    let best = moves[0]!;
    for (const m of moves) if (TECHNIQUES[m.technique].score < TECHNIQUES[best.technique].score) best = m;

    const remaining = geo.cellCount - filled;
    if (!apply(geo, w, best)) break;
    if (best.place) filled++;
    steps.push({
      technique: best.technique,
      ready,
      options: ready > 0 ? ready : moves.length,
      remaining,
      cell: best.place ? best.place.cell : -1,
    });
  }
  return { solved: filled === geo.cellCount, steps };
}

export interface Rating {
  level: Level;
  hardest: TechniqueName | null;
  /** Deductions in a one-at-a-time solve, placements and eliminations both. */
  steps: number;
  /** Mean options over the first twenty steps: the engine's opening window, `SolveMetrics.OptionWindow`. */
  openingMean: number;
  /** Cells ready at the very start. */
  opening: number;
  /**
   * Steps with exactly one thing to do: the engine's `ForcedStepCount`, less the end of the solve,
   * where one cell left is one option and says nothing about the puzzle.
   */
  forced: number;
  /** The longest run of those in a row, the place a player is most likely to give up. */
  longestForcedRun: number;
  /** Steps with no cell ready at all, where only an elimination moved things on. */
  stalls: number;
  counts: Partial<Record<TechniqueName, number>>;
  /** For a key-move puzzle, how it plays with the singles filling themselves. */
  keyMoves?: KeyMoveRating;
}

export const OPTION_WINDOW = 20;

export function rate(geo: Geometry, givens: Uint8Array, level: Level): Rating | null {
  const { solved, steps } = walk(geo, givens, level);
  if (!solved) return null;

  const counts: Partial<Record<TechniqueName, number>> = {};
  let hardest: TechniqueName | null = null;
  let forced = 0;
  let run = 0;
  let longestForcedRun = 0;
  let stalls = 0;
  for (const s of steps) {
    counts[s.technique] = (counts[s.technique] ?? 0) + 1;
    if (!hardest || TECHNIQUES[s.technique].score > TECHNIQUES[hardest].score) hardest = s.technique;
    if (s.options === 1 && s.remaining > 1) {
      forced++;
      run++;
      longestForcedRun = Math.max(longestForcedRun, run);
    } else {
      run = 0;
    }
    if (s.ready === 0) stalls++;
  }

  const window = steps.slice(0, OPTION_WINDOW);
  return {
    level: hardest ? TECHNIQUES[hardest].level : 'beginner',
    hardest,
    steps: steps.length,
    openingMean: window.reduce((n, s) => n + s.options, 0) / Math.max(1, window.length),
    opening: steps[0]?.ready ?? 0,
    forced,
    longestForcedRun,
    stalls,
    counts,
  };
}

/**
 * How many solutions a grid has, up to `limit`, by search: singles propagated to a standstill, then
 * a branch on the cell with the fewest candidates. For puzzles from outside — a value string pasted
 * from the experiment — where nobody here has proved anything yet. `budget` caps the branches, and
 * running out is reported as -1 rather than guessed at.
 */
export function countSolutions(
  geo: Geometry,
  givens: Uint8Array,
  limit = 2,
  budget = 200_000,
): { count: number; solution: Uint8Array | null } {
  let found = 0;
  let solution: Uint8Array | null = null;
  let spent = 0;

  const search = (w: Work): boolean => {
    if (++spent > budget) return true;
    if (!propagate(geo, w)) return false;

    let best = -1;
    let fewest = 10;
    for (let c = 0; c < geo.cellCount; c++) {
      if (w.values[c]) continue;
      const n = count(w.cand[c]!);
      if (n < fewest) {
        fewest = n;
        best = c;
        if (n === 2) break;
      }
    }
    if (best < 0) {
      found++;
      solution ??= w.values.slice();
      return found >= limit;
    }

    let options = w.cand[best]!;
    while (options) {
      const digit = first(options);
      options &= options - 1;
      const next: Work = { values: w.values.slice(), cand: w.cand.slice() };
      if (place(geo, next, best, digit) && search(next)) return true;
    }
    return false;
  };

  search({ values: givens.slice(), cand: candidatesOf(geo, givens) });
  return { count: spent > budget ? -1 : found, solution };
}

/** Naked and hidden singles until nothing changes. False on a contradiction. */
function propagate(geo: Geometry, w: Work): boolean {
  return settle(geo, w) >= 0;
}

/**
 * Every single of every kind — full houses, cross-hatching, hidden and naked singles — until
 * nothing changes: what auto-fill does to a board, without drawing it. Returns how many cells it
 * filled, or -1 on a contradiction.
 */
function settle(geo: Geometry, w: Work): number {
  let filled = 0;
  for (let changed = true; changed; ) {
    changed = false;
    for (let c = 0; c < geo.cellCount; c++) {
      if (w.values[c]) continue;
      const m = w.cand[c]!;
      if (!m) return -1;
      if (count(m) === 1) {
        if (!place(geo, w, c, first(m))) return -1;
        filled++;
        changed = true;
      }
    }
    for (const house of geo.houses) {
      let once = 0;
      let twice = 0;
      let used = 0;
      for (const c of house.cells) {
        if (w.values[c]) {
          const b = bit(w.values[c]!);
          if (used & b) return -1;
          used |= b;
          continue;
        }
        twice |= once & w.cand[c]!;
        once |= w.cand[c]!;
      }
      if ((once | used) !== ALL) return -1;
      let unique = once & ~twice & ~used;
      while (unique) {
        const digit = first(unique);
        unique &= unique - 1;
        for (const c of house.cells) {
          if (!w.values[c] && w.cand[c]! & bit(digit)) {
            if (!place(geo, w, c, digit)) return -1;
            filled++;
            changed = true;
            break;
          }
        }
      }
    }
  }
  return filled;
}

// ---- key moves ----------------------------------------------------------------------------------

/**
 * Played the way a key-move puzzle is meant to be: the singles fill themselves, and the player only
 * makes the moves that set them off again.
 */
export interface KeyMoveRating {
  /** Moves that set off a cascade: what the player has to find. */
  keyMoves: number;
  /**
   * Stalls where no one move set anything off, so a strike had to go in on faith that a second one
   * would. The place a player is most likely to give up; the digger keeps it at none.
   */
  blind: number;
  /** Cells the clues fill by themselves before the first decision. */
  opening: number;
  /** Cells each key move set off, in order. The last is the collapse. */
  bursts: number[];
  /** The key moves by technique, as the player best finds them. */
  byTechnique: Partial<Record<TechniqueName, number>>;
}

/** What one move would set off on a board whose singles are all filled. */
export interface KeyMoveOption {
  move: Move;
  /** Cells it fills, its own placement included, once the singles have had their turn. */
  gain: number;
}

/**
 * Every move on offer that is not a single, with what it sets off, best first: the largest cascade,
 * then the easier colour. `moves` is what the board found; `values` and `cand` are the board.
 */
export function keyMoveOptions(geo: Geometry, values: Uint8Array, cand: Uint16Array, moves: readonly Move[]): KeyMoveOption[] {
  const out: KeyMoveOption[] = [];
  for (const move of moves) {
    if (move.tier < SINGLE_TIERS) continue;
    const trial: Work = { values: values.slice(), cand: cand.slice() };
    let gain = 0;
    if (move.place) {
      if (!place(geo, trial, move.place.cell, move.place.digit)) continue;
      gain = 1;
    }
    for (const { cell, digit } of move.eliminate) trial.cand[cell]! &= ~bit(digit);
    const more = settle(geo, trial);
    if (more < 0) continue;
    out.push({ move, gain: gain + more });
  }
  return out.sort((a, b) => b.gain - a.gain || a.move.tier - b.move.tier);
}

/**
 * Solves a puzzle as a key-move player would, given the best possible eye: the singles settle by
 * themselves, and at each stall the move that sets off the most is made. When no single move sets
 * anything off, the one that strikes the most goes in blind. Null when the lab's techniques cannot
 * finish it.
 */
export function rateKeyMoves(geo: Geometry, givens: Uint8Array): KeyMoveRating | null {
  const w: Work = { values: givens.slice(), cand: candidatesOf(geo, givens) };
  const opening = settle(geo, w);
  if (opening < 0) return null;
  const rating: KeyMoveRating = { keyMoves: 0, blind: 0, opening, bursts: [], byTechnique: {} };

  for (let guard = 0; guard < 4000; guard++) {
    if (filledCount(w.values) === geo.cellCount) return rating;
    const moves = findMoves(geo, w.values, w.cand, { level: 'keymoves' });
    const options = keyMoveOptions(geo, w.values, w.cand, moves);
    if (options.length === 0) return null;

    let best = options[0]!;
    if (best.gain === 0) {
      for (const o of options) if (o.move.eliminate.length > best.move.eliminate.length) best = o;
    }
    if (best.move.place) place(geo, w, best.move.place.cell, best.move.place.digit);
    for (const { cell, digit } of best.move.eliminate) w.cand[cell]! &= ~bit(digit);
    if (settle(geo, w) < 0) return null;

    if (best.gain > 0) {
      rating.keyMoves++;
      rating.bursts.push(best.gain);
      rating.byTechnique[best.move.technique] = (rating.byTechnique[best.move.technique] ?? 0) + 1;
    } else {
      rating.blind++;
    }
  }
  return null;
}

/** Placed cells of a grid. */
export function filledCount(values: Uint8Array): number {
  let n = 0;
  for (const v of values) if (v) n++;
  return n;
}
