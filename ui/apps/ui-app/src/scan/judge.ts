/**
 * Step 6: what the paper amounts to — the printed clues, and whatever has been written in beside
 * them (M3).
 *
 * Reading is new code; judging is not. Clashes in a house are found here, because that is the most
 * legible answer there is and needs no solve; everything past them is the engine's
 * `CountSolutions` and `Solve` through `Solver`, so "a proper puzzle" and "wrong here" mean exactly
 * what they mean on a board in the app.
 *
 * The clues are judged first and on their own, because they are the puzzle: whatever is written in
 * is a game of it. Only then are the entries looked at, and how depends on what the clues came to —
 * against the one answer when there is one, against the rules alone when there is not.
 */

/** The scanner reads a standard 9x9, and only that (docs/ar-plan.md, principle 5). */
export const SCANNED_GEOMETRY = 'standard-9x9';

/** What the handwriting on a board amounts to, given what its clues did. */
export type Progress =
  /** Every cell filled, and every entry the one answer's. */
  | { kind: 'solved' }
  /** No entry disagrees with the one answer, and some cells are still to fill. */
  | { kind: 'on-track' }
  /** These entries are not the one answer's. */
  | { kind: 'wrong'; cells: number[] }
  /** With no one answer to compare against: these entries repeat a digit in a house. */
  | { kind: 'clash'; cells: number[] }
  /** With no one answer: the board, entries and all, can no longer be completed. */
  | { kind: 'stuck' }
  /** With no one answer: the board can still be completed. */
  | { kind: 'completable' }
  /** With no one answer: every cell is filled and nothing repeats, which is all the rules ask. */
  | { kind: 'valid' };

export type Verdict =
  /** Nothing printed was read at all. */
  | { kind: 'nothing' }
  /** The same printed digit twice in a row, a column or a block: no solve needed to say it is impossible. */
  | { kind: 'clash'; cells: number[] }
  /** No solution, though no house shows why at a glance. */
  | { kind: 'impossible' }
  /** More than one solution: either the paper is short of a clue, or a clue was misread. */
  | { kind: 'ambiguous'; progress: Progress | null }
  /** Exactly one solution; `progress` is null when nothing is written in. */
  | { kind: 'proper'; progress: Progress | null }
  /**
   * Every cell printed and nothing repeated: a solution from the back of the book, taken as all
   * clues — which is what it is — and checked against the rules.
   */
  | { kind: 'printed' };

/** What the judge asks of the engine. */
export interface JudgeEngine {
  countSolutions(geometryId: string, values: string): Promise<number>;
  /** The solution of clues known to have exactly one, as 81 digits. */
  solve(geometryId: string, values: string): Promise<string>;
}

/** The 27 houses of a 9x9, each as its nine cell indices. */
export const HOUSES: readonly (readonly number[])[] = (() => {
  const houses: number[][] = [];
  for (let k = 0; k < 9; k++) {
    houses.push(Array.from({ length: 9 }, (_, i) => k * 9 + i));
    houses.push(Array.from({ length: 9 }, (_, i) => i * 9 + k));
    const r = Math.floor(k / 3) * 3;
    const c = (k % 3) * 3;
    houses.push(Array.from({ length: 9 }, (_, i) => (r + Math.floor(i / 3)) * 9 + c + (i % 3)));
  }
  return houses;
})();

/** Every cell whose digit is repeated in one of its houses; `.` is an empty cell. */
export function clashes(cells: string): number[] {
  const out = new Set<number>();
  for (const house of HOUSES) {
    const seen = new Map<string, number>();
    for (const i of house) {
      const digit = cells[i]!;
      if (digit === '.') continue;
      const first = seen.get(digit);
      if (first === undefined) {
        seen.set(digit, i);
      } else {
        out.add(first);
        out.add(i);
      }
    }
  }
  return [...out].sort((a, b) => a - b);
}

/** The engine's form of a cell string: `0` for an empty cell. */
export function toValues(cells: string): string {
  return cells.replace(/\./g, '0');
}

/**
 * The verdict on `clues` and `entries`, each 81 characters with `.` for a cell with nothing of that
 * kind in it. A cell holds a clue or an entry, never both.
 */
export async function judge(clues: string, entries: string, engine: JudgeEngine): Promise<Verdict> {
  if (!/[1-9]/.test(clues)) return { kind: 'nothing' };
  const clashing = clashes(clues);
  if (clashing.length > 0) return { kind: 'clash', cells: clashing };
  if (!clues.includes('.')) return { kind: 'printed' };

  const count = await engine.countSolutions(SCANNED_GEOMETRY, toValues(clues));
  if (count === 0) return { kind: 'impossible' };

  const written = /[1-9]/.test(entries);
  const board = merge(clues, entries);
  const full = !board.includes('.');

  if (count === 1) {
    if (!written) return { kind: 'proper', progress: null };
    const answer = await engine.solve(SCANNED_GEOMETRY, toValues(clues));
    const wrong = [...entries].flatMap((digit, i) => (digit !== '.' && digit !== answer[i] ? [i] : []));
    const progress: Progress =
      wrong.length > 0 ? { kind: 'wrong', cells: wrong } : full ? { kind: 'solved' } : { kind: 'on-track' };
    return { kind: 'proper', progress };
  }

  if (!written) return { kind: 'ambiguous', progress: null };
  // Several answers, so no entry can be called wrong — only the rules can be asked, and whether
  // what is written still leaves a way through.
  const repeated = clashes(board).filter((i) => entries[i] !== '.');
  if (repeated.length > 0) return { kind: 'ambiguous', progress: { kind: 'clash', cells: repeated } };
  if (full) return { kind: 'ambiguous', progress: { kind: 'valid' } };
  const left = await engine.countSolutions(SCANNED_GEOMETRY, toValues(board));
  return { kind: 'ambiguous', progress: left === 0 ? { kind: 'stuck' } : { kind: 'completable' } };
}

/** Clues with entries written into the cells between them. */
export function merge(clues: string, entries: string): string {
  return [...clues].map((clue, i) => (clue !== '.' ? clue : entries[i] ?? '.')).join('');
}
