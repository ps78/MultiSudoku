import type { BoardCallout, Hint } from '@multisudoku/shared';
import { buildStages, type PatternView, type Stage } from '../stages';

/**
 * Step 7 for help (M4 of docs/ar-plan.md): what a hint and the solution draw onto the paper.
 *
 * Both are the board's own drawings — the hint's pattern is the stage "more…" draws over a board in
 * the app, the answers are values — handed to `SudokuGrid` in its overlay mode, which lays them
 * over the photo through the homography. What is worked out here is only *which* of them: the
 * paper has no marks to draw a pattern's candidates in, and an answer must never be drawn over
 * something written on it.
 *
 * Cells are 81 characters in cell-id order with `.` for a cell with nothing of that kind in it, as
 * in `judge.ts`.
 */

/** What a hint puts on the paper. */
export interface HintDrawing {
  /** The pattern, as the board's "more…" draws it; null when there is none to draw. */
  stage: Stage | null;
  /**
   * The candidates to pencil in, by cell: the engine's, in the empty cells the argument is about.
   * The paper's own pencil marks are not read (L4), so these are what the pattern is drawn in.
   */
  candidates: Map<number, string[]>;
  /** The cells the hint is about, ringed — in the error colour when it found a mistake. */
  callouts: BoardCallout[];
}

/**
 * What `hint` draws over `board` — clues and entries together — given the engine's candidates for
 * it. `key` is new for every answer to Hint, so the rings land again.
 */
export function drawHint(hint: Hint, board: string, candidates: readonly (readonly string[])[], key: number): HintDrawing {
  const mistakes = [...hint.wrongValues, ...hint.missingCandidates];
  if (mistakes.length > 0) return { stage: null, candidates: new Map(), callouts: [{ key, tone: 'error', cellIds: mistakes }] };

  const step = hint.step;
  if (!step) return { stage: null, candidates: new Map(), callouts: [] };
  const changed = step.changes.map((change) => change.cellId);

  let stage: Stage | null = null;
  if (hint.pattern) {
    const places = step.type === 'Cell';
    const view: PatternView = {
      values: board,
      annotations: hint.pattern,
      eliminations: places ? [] : step.changes,
      placements: places ? step.changes : [],
      note: hint.note ?? undefined,
    };
    // the board's "more…": the conclusion, with what neither it nor the argument is about faded
    const [, argument, conclusion] = buildStages(view);
    if (argument && conclusion) {
      const dimmed = new Set(argument.dimmed);
      for (const id of changed) dimmed.delete(id);
      stage = { ...conclusion, dimmed };
    }
  }

  // Pencilled in where the argument is — what is not faded, and any cell a candidate of it is in.
  // A technique that annotates nothing fades nothing, and then only the cells it changes get them,
  // rather than the whole paper.
  const about = new Set<number>(changed);
  if (stage && stage.dimmed.size > 0) for (let id = 0; id < board.length; id++) if (!stage.dimmed.has(id)) about.add(id);
  for (const id of stage?.candidateRoles.keys() ?? []) about.add(id);

  const pencilled = new Map<number, string[]>();
  for (const id of about) {
    const symbols = candidates[id];
    if (board[id] === '.' && symbols && symbols.length > 0) pencilled.set(id, [...symbols]);
  }

  return { stage, candidates: pencilled, callouts: changed.length > 0 ? [{ key, tone: 'hint', cellIds: changed }] : [] };
}

/**
 * The answers to draw: `answer`'s digit in every cell `shown` names that is blank on the paper.
 * A cell with a clue needs none, and a cell with something written in keeps it — a right entry
 * needs no answer over it, and a wrong one is the verdict's to ring, not the answer's to cover.
 */
export function answersToDraw(
  answer: string,
  clues: string,
  entries: string,
  shown: ReadonlySet<number> | 'all',
): string {
  return [...answer]
    .map((digit, i) => (clues[i] === '.' && entries[i] === '.' && (shown === 'all' || shown.has(i)) ? digit : '.'))
    .join('');
}

/** What one cell asked about holds, in words: its answer, or why none is drawn there. */
export function describeAnswer(cell: number, answer: string, clues: string, entries: string): string {
  const where = `Row ${Math.floor(cell / 9) + 1}, column ${(cell % 9) + 1}`;
  const digit = answer[cell]!;
  if (clues[cell] !== '.') return `${where} is printed: ${clues[cell]}.`;
  const written = entries[cell]!;
  if (written === '.') return `${where}: ${digit}.`;
  if (written === digit) return `${where}: ${digit}, as written in.`;
  return `${where}: the answer is ${digit}, not the ${written} read there — wrong, or misread.`;
}
