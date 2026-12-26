import { coordsOf, type Geometry } from '../model/geometry';
import { nextWave } from '../model/autofill';
import { findMoves, type CellDigit, type Move, type PassName } from '../model/moves';
import { candidatesOf, keyMoveOptions, type KeyMoveOption } from '../model/solver';

/**
 * What the Space view asks of a board: the next wave of singles, and at a stall, the moves that
 * would set the singles off again.
 *
 * **Only moves about one digit are offered.** The view draws one digit at a time, so a move has to
 * be something that one colour can show: the sub-cube rule, which a key-move cube is dug for, and
 * the engine's two interactions — a box whose places for a digit all lie on one line, or the other
 * way round — which are a sub-cube's layer against a line through it. Pairs and triples are about
 * several digits at once and are left out; the puzzle never needs them (`dig.ts`), and finding them
 * was most of the cost of looking.
 */

/** The single-digit techniques beyond the singles: what a key move in Space is made of. */
export const SPACE_PASSES: readonly PassName[] = ['interactions', 'subcube'];

const SINGLE_PASSES: readonly PassName[] = ['singles', 'naked'];

/**
 * Every cell a single fills on this board right now — full houses, cross-hatching, hidden and naked
 * singles — once each. Empty when it is the player's turn. Cheap: one sweep of the houses and one of
 * the cells, well under a millisecond, so it runs on the page's thread on every change.
 */
export function singlesWave(geo: Geometry, values: Uint8Array, cand: Uint16Array): CellDigit[] {
  return nextWave(findMoves(geo, values, cand, { level: 'keymoves', passes: SINGLE_PASSES }));
}

/**
 * At a stall, every single-digit move on offer and what each sets off once the singles have had
 * their turn, best first. This is the dear part — every move played forward — so it runs in a worker
 * (`analysis.worker.ts`) and never on the thread that draws.
 */
export function analyseStall(geo: Geometry, values: Uint8Array, struck: Uint16Array): KeyMoveOption[] {
  const cand = candidatesOf(geo, values, struck);
  const moves = findMoves(geo, values, cand, { level: 'keymoves', passes: SPACE_PASSES });
  return keyMoveOptions(geo, values, cand, moves);
}

export interface KeyMoves {
  /** What the board lights: the moves that set something off, or every move when none does. */
  moves: Move[];
  /** No one move sets anything off: a strike has to go in on faith that a second will pay. */
  blind: boolean;
  /** The moves on offer, key or not. */
  total: number;
}

export function keyMovesOf(options: readonly KeyMoveOption[]): KeyMoves {
  const keys = options.filter((o) => o.gain > 0).map((o) => o.move);
  return {
    moves: keys.length > 0 ? keys : options.map((o) => o.move),
    blind: options.length > 0 && keys.length === 0,
    total: options.length,
  };
}

/** The digit a move is about. Every move offered here is about one. */
export function digitOf(move: Move): number {
  return move.digits[0] ?? 0;
}

/** The cell a move is best looked at from: where it writes, else the first it strikes from. */
export function targetOf(move: Move): number {
  return move.place?.cell ?? move.eliminate[0]?.cell ?? move.cells[0] ?? 0;
}

/** The sub-cube a move is made in: the rule's own, or the one holding an interaction's box. */
export function subcubeOf(geo: Geometry, move: Move): number {
  if (move.subcube !== undefined) return move.subcube;
  return geo.cellSubcube[move.cells[0] ?? targetOf(move)] ?? -1;
}

/**
 * The move a hint shows: one of the digit on screen if there is one, else any; among those the one
 * that sets off most, then the nearest the selected cell. `gains` are what `analyseStall` measured.
 */
export function pickHint(geo: Geometry, options: readonly KeyMoveOption[], digit: number, selected: number): Move | null {
  if (options.length === 0) return null;
  const [sx, sy, sz] = coordsOf(geo, selected);
  const distance = (m: Move) => {
    const [x, y, z] = coordsOf(geo, targetOf(m));
    return Math.abs(x - sx) + Math.abs(y - sy) + Math.abs(z - sz);
  };
  const keyed = options.some((o) => o.gain > 0) ? options.filter((o) => o.gain > 0) : options;
  const ranked = [...keyed].sort(
    (a, b) =>
      Number(digitOf(b.move) === digit) - Number(digitOf(a.move) === digit) ||
      a.move.tier - b.move.tier ||
      b.gain - a.gain ||
      distance(a.move) - distance(b.move),
  );
  return ranked[0]?.move ?? null;
}
