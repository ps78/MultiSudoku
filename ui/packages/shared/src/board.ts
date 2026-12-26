import { valueAt, withValue } from './layout';

/** The player's own marks, keyed by cell id. */
export type MarkMap = ReadonlyMap<number, string[]>;

/**
 * A board in progress: the values entered and the marks taken.
 *
 * The two travel together because they change together — placing a value drops that cell's marks —
 * and because undo has to restore both. Every operation returns a new board rather than mutating,
 * so the undo stack is a list of these.
 */
export interface Board {
  readonly values: string;
  readonly marks: MarkMap;
}

export function emptyBoard(values: string): Board {
  return { values, marks: new Map() };
}

/** The marks on a cell, or an empty list. */
export function marksAt(board: Board, cellId: number): readonly string[] {
  return board.marks.get(cellId) ?? [];
}

/**
 * Writes a symbol, dropping that cell's marks — and, when peers are named, that symbol from theirs.
 *
 * The first half mirrors `Cell.Value`'s setter in the core, which clears the cell's pencil marks
 * for the same reason: a cell with an answer has nothing left to speculate about.
 *
 * The second half used to be refused outright, on the grounds that the core strips a symbol from
 * its peers' *candidates* but a player's marks are their reasoning rather than a derived fact, and
 * editing them unasked is presumptuous. That still holds — which is why the peers are a parameter
 * and not a rule. Naming none is the old behaviour exactly; naming some is a player who has turned
 * the bookkeeping on, and the caller decides which cells count as peers because that is a question
 * about the figure and this file knows nothing about geometry.
 *
 * One board out, whatever it touched, so the whole thing is a single entry on the undo stack:
 * placing a value by mistake and pressing Undo has to bring back the marks it rubbed out, or the
 * convenience costs more than it saves.
 */
export function placeValue(
  board: Board,
  cellId: number,
  symbol: string,
  peerIds?: Iterable<number>,
): Board {
  const marks = new Map(board.marks);
  marks.delete(cellId);

  for (const peer of peerIds ?? []) {
    const current = marks.get(peer);
    if (!current || !current.includes(symbol)) continue;

    const next = current.filter((mark) => mark !== symbol);
    if (next.length === 0) marks.delete(peer);
    else marks.set(peer, next);
  }

  return { values: withValue(board.values, cellId, symbol), marks };
}

/**
 * Clears the value if there is one, otherwise clears the marks.
 *
 * Two presses empty a cell completely, and neither press throws away something the user cannot
 * currently see: erasing a value reveals the marks underneath it only if they were kept, which they
 * are not — so in practice the first press empties a filled cell and the second does nothing.
 */
export function clearCell(board: Board, cellId: number): Board {
  if (valueAt(board.values, cellId) !== null) {
    return { values: withValue(board.values, cellId, null), marks: board.marks };
  }

  if (!board.marks.has(cellId)) return board;

  const marks = new Map(board.marks);
  marks.delete(cellId);
  return { values: board.values, marks };
}

/** Adds or removes one mark. A cell holding a value is left alone. */
export function toggleMark(board: Board, cellId: number, symbol: string): Board {
  if (valueAt(board.values, cellId) !== null) return board;

  const current = marksAt(board, cellId);
  const next = current.includes(symbol)
    ? current.filter((s) => s !== symbol)
    : [...current, symbol];

  const marks = new Map(board.marks);
  if (next.length === 0) marks.delete(cellId);
  else marks.set(cellId, next);

  return { values: board.values, marks };
}

/**
 * Replaces the marks on several cells at once.
 *
 * One call means one entry on the undo stack, which is what you want for "fill in the candidates
 * everywhere": undoing it should take back the whole fill, not one cell of it.
 */
export function setManyMarks(board: Board, entries: Iterable<readonly [number, readonly string[]]>): Board {
  const marks = new Map(board.marks);

  for (const [cellId, symbols] of entries) {
    if (valueAt(board.values, cellId) !== null) continue;
    if (symbols.length === 0) marks.delete(cellId);
    else marks.set(cellId, [...symbols]);
  }

  return { values: board.values, marks };
}

/**
 * The marks as one entry per cell, in cell-id order, the symbols on each run together.
 *
 * The form the server takes marks in — a hint request and a restore point alike — because a `Map`
 * is not something JSON keeps, and a list with an entry for every cell needs no ids in it.
 */
export function marksPerCell(board: Board): string[] {
  return Array.from(board.values, (_, id) => marksAt(board, id).join(''));
}

/**
 * A board from its values and the per-cell marks {@link marksPerCell} writes.
 *
 * Marks on a cell holding a value are left out: nothing here ever leaves one there, so the board has
 * no way of showing one.
 */
export function boardFromCells(values: string, marks: readonly string[]): Board {
  const map = new Map<number, string[]>();

  marks.forEach((symbols, id) => {
    if (symbols.length > 0 && valueAt(values, id) === null) map.set(id, [...symbols]);
  });

  return { values, marks: map };
}

/**
 * Whether two boards show the same thing: the same values, and the same marks in every cell in
 * whatever order they were written.
 */
export function sameBoard(a: Board, b: Board): boolean {
  if (a.values !== b.values || a.marks.size !== b.marks.size) return false;

  for (const [id, marks] of a.marks) {
    const other = b.marks.get(id);
    if (!other || other.length !== marks.length || !marks.every((mark) => other.includes(mark))) {
      return false;
    }
  }

  return true;
}
