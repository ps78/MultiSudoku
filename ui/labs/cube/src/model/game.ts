import type { Geometry, Kind } from './geometry';
import { bit } from './digits';
import type { Breadth } from './dig';
import type { Level, Tier } from './moves';
import type { Rating } from './solver';

/**
 * A game in progress: the puzzle, what the player has written, and what happened on the way.
 *
 * Values and struck candidates are one immutable `Board`, and the undo stack is a list of them —
 * the player app's rule (`shared/board.ts`), kept here for the same reason: undo restores both at
 * once or it restores neither.
 *
 * **The app keeps the candidates; the player only strikes them out.** A cube has 36 peers a cell
 * and 729 cells, and pencilling by hand what the rules already say is the tedium the plan wants
 * gone. So a cell's candidates are worked out from the values (`candidatesOf`), and what the
 * player writes is the difference: the eliminations they have made.
 *
 * **A wrong digit bounces by default.** A cube is hundreds of placements long, and a mistake made in
 * the first hour that surfaces as a contradiction in the third is the worst thing that could
 * happen to a player of it. So a digit that is not the answer is refused, counted, and heard — and
 * the board the move finder reads is never wrong, so a lit slice is never a lie. `allow` turns
 * that off for anybody who would rather find their own mistakes.
 */

export interface Puzzle {
  kind: Kind;
  level: Level;
  /** How the puzzle was made: dug at a breadth, or pasted from elsewhere. */
  breadth: Breadth | 'pasted';
  seed: number | null;
  /** Value strings in cell order, '.' for empty. */
  givens: string;
  solution: string;
  rating: Rating | null;
}

export interface Board {
  readonly values: Uint8Array;
  /** Per cell, the candidates the player has struck out, as bits. */
  readonly struck: Uint16Array;
}

export type MistakeRule = 'bounce' | 'allow';

export type EventKind = 'place' | 'auto' | 'strike' | 'unstrike' | 'erase' | 'bounce' | 'undo' | 'hint';

/** One thing the player did, for the playtest log: the plan asks where people get stuck. */
export interface LogEvent {
  /** Milliseconds on the game's clock. */
  t: number;
  kind: EventKind;
  cell?: number;
  digit?: number;
  /** For a placement, the colour of the easiest move that justified it; null when none on the board did. */
  tier?: Tier | null;
  /** Cells ready to fill when it happened. */
  ready?: number;
}

export interface Game {
  readonly puzzle: Puzzle;
  readonly givens: Uint8Array;
  readonly solution: Uint8Array;
  readonly board: Board;
  readonly history: readonly Board[];
  readonly mistakes: number;
  readonly hints: number;
  readonly log: readonly LogEvent[];
}

export type Outcome = 'placed' | 'struck' | 'unstruck' | 'erased' | 'bounced' | 'nothing';

/** How far back Undo reaches. A board is two kilobytes; a long sitting is hundreds of moves. */
const HISTORY = 400;

export function parseValues(text: string, length: number): Uint8Array {
  const out = new Uint8Array(length);
  for (let i = 0; i < length; i++) {
    const d = text.charCodeAt(i) - 48;
    out[i] = d >= 1 && d <= 9 ? d : 0;
  }
  return out;
}

export function formatValues(values: Uint8Array): string {
  let s = '';
  for (const v of values) s += v ? String(v) : '.';
  return s;
}

export function newGame(puzzle: Puzzle, cellCount: number): Game {
  const givens = parseValues(puzzle.givens, cellCount);
  return {
    puzzle,
    givens,
    solution: parseValues(puzzle.solution, cellCount),
    board: { values: givens.slice(), struck: new Uint16Array(cellCount) },
    history: [],
    mistakes: 0,
    hints: 0,
    log: [],
  };
}

function push(game: Game, board: Board, event: LogEvent, extra: Partial<Game> = {}): Game {
  return {
    ...game,
    ...extra,
    board,
    history: [...game.history.slice(-(HISTORY - 1)), game.board],
    log: [...game.log, event],
  };
}

export function place(
  game: Game,
  cell: number,
  digit: number,
  rule: MistakeRule,
  event: Omit<LogEvent, 'kind' | 'cell' | 'digit'>,
): { game: Game; outcome: Outcome } {
  const { values } = game.board;
  if (game.givens[cell] || values[cell] === digit) return { game, outcome: 'nothing' };

  if (rule === 'bounce' && game.solution[cell] !== digit) {
    return {
      game: {
        ...game,
        mistakes: game.mistakes + 1,
        log: [...game.log, { ...event, kind: 'bounce', cell, digit }],
      },
      outcome: 'bounced',
    };
  }

  const next = values.slice();
  next[cell] = digit;
  const struck = game.board.struck.slice();
  struck[cell] = 0;
  return {
    game: push(game, { values: next, struck }, { ...event, kind: 'place', cell, digit }),
    outcome: 'placed',
  };
}

export function toggleStrike(
  game: Game,
  cell: number,
  digit: number,
  rule: MistakeRule,
  t: number,
): { game: Game; outcome: Outcome } {
  if (game.board.values[cell]) return { game, outcome: 'nothing' };
  const was = (game.board.struck[cell]! & bit(digit)) !== 0;

  // Striking out the answer is the same mistake as writing in a wrong digit, one step removed.
  if (!was && rule === 'bounce' && game.solution[cell] === digit) {
    return {
      game: { ...game, mistakes: game.mistakes + 1, log: [...game.log, { t, kind: 'bounce', cell, digit }] },
      outcome: 'bounced',
    };
  }

  const struck = game.board.struck.slice();
  struck[cell]! ^= bit(digit);
  return {
    game: push(game, { values: game.board.values, struck }, { t, kind: was ? 'unstrike' : 'strike', cell, digit }),
    outcome: was ? 'unstruck' : 'struck',
  };
}

/**
 * A digit the app writes in by itself, as a link in a chain reaction (see `chain.ts`). Not a step
 * of its own on the undo stack: it is part of the move that set it off, and Undo takes the whole
 * chain back with that move.
 */
export function autoPlace(game: Game, cell: number, digit: number, t: number): Game {
  return autoPlaceAll(game, [{ cell, digit }], t);
}

/**
 * Several digits the app writes in at once: a wave of a singles auto-fill (`autofill.ts`). Like a
 * chain link, part of the move that set it off rather than a step of its own. A cell already filled
 * is left alone, and so is a digit a peer already holds — on a board with a mistake left standing,
 * a single can be wrong, and the app does not write a clash in.
 */
export function autoPlaceAll(game: Game, placements: readonly { cell: number; digit: number }[], t: number, geo?: Geometry): Game {
  const values = game.board.values.slice();
  const struck = game.board.struck.slice();
  const events: LogEvent[] = [];
  for (const { cell, digit } of placements) {
    if (values[cell]) continue;
    if (geo && geo.peers[cell]!.some((p) => values[p] === digit)) continue;
    values[cell] = digit;
    struck[cell] = 0;
    events.push({ t, kind: 'auto', cell, digit });
  }
  if (events.length === 0) return game;
  return { ...game, board: { values, struck }, log: [...game.log, ...events] };
}

/** Strikes several candidates as one undoable step: what accepting an elimination hint does. */
export function strikeAll(game: Game, targets: readonly { cell: number; digit: number }[], t: number): Game {
  const struck = game.board.struck.slice();
  for (const { cell, digit } of targets) struck[cell]! |= bit(digit);
  return push(game, { values: game.board.values, struck }, { t, kind: 'strike' });
}

export function erase(game: Game, cell: number, t: number): { game: Game; outcome: Outcome } {
  if (game.givens[cell] || !game.board.values[cell]) return { game, outcome: 'nothing' };
  const values = game.board.values.slice();
  values[cell] = 0;
  return {
    game: push(game, { values, struck: game.board.struck }, { t, kind: 'erase', cell }),
    outcome: 'erased',
  };
}

export function undo(game: Game, t: number): Game {
  const previous = game.history[game.history.length - 1];
  if (!previous) return game;
  return {
    ...game,
    board: previous,
    history: game.history.slice(0, -1),
    log: [...game.log, { t, kind: 'undo' }],
  };
}

export function noteHint(game: Game, t: number): Game {
  return { ...game, hints: game.hints + 1, log: [...game.log, { t, kind: 'hint' }] };
}

export function isSolved(game: Game): boolean {
  const { values } = game.board;
  for (let i = 0; i < values.length; i++) if (values[i] !== game.solution[i]) return false;
  return true;
}

// ---- what a move completed ----------------------------------------------------------------------

export interface Completion {
  houses: number[];
  slices: number[];
  /** The digit, when the move put in its last copy. */
  digit: number | null;
}

/**
 * What a placement finished: the houses and slices through the cell that now hold every digit, and
 * the digit itself if no copy of it is left to place. Complete, not right — on `bounce` the two are
 * the same, and on `allow` a flash that only lit for correct houses would be a check nobody asked
 * for (the player app's rule for its own flashes).
 */
export function completedBy(geo: Geometry, values: Uint8Array, solution: Uint8Array, cell: number): Completion {
  const full = (cells: ArrayLike<number>) => {
    let seen = 0;
    for (let i = 0; i < cells.length; i++) {
      const v = values[cells[i]!]!;
      if (!v) return false;
      seen |= bit(v);
    }
    return seen === 0x1ff;
  };

  const houses = [...geo.cellHouses[cell]!].filter((h) => full(geo.houses[h]!.cells));
  const slices = geo.cellSlices[cell]!.filter((s) => full(geo.slices[s]!.cells));
  const digit = values[cell]!;
  return { houses, slices, digit: digit && remaining(values, solution, digit) === 0 ? digit : null };
}

/**
 * How many copies of a digit are still to place. On the cube every digit is 81 copies; on the
 * surface the nine are not equally common, so it is counted against the answer.
 */
export function remaining(values: Uint8Array, solution: Uint8Array, digit: number): number {
  let n = 0;
  for (let c = 0; c < values.length; c++) if (solution[c] === digit && values[c] !== digit) n++;
  return n;
}
