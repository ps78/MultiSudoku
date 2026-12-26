import type { CellLayout, Geometry, Puzzle } from './types';

/** Which side of a cell an edge is on. */
export type Side = 'top' | 'right' | 'bottom' | 'left';

/**
 * A cell prepared for drawing: where it sits and which of its edges are block boundaries.
 *
 * An edge is a boundary when the neighbouring position holds no cell at all — the outside of the
 * figure, including the ragged notches of a cross puzzle — or holds a cell in a different block.
 * That single rule draws both the outer silhouette and the internal block lines, for any geometry,
 * without the renderer knowing anything about what shape it is looking at.
 */
export interface DrawableCell extends CellLayout {
  borders: Record<Side, boolean>;
  /** True when the cell belongs to more than one grid, i.e. it lies in an overlap. */
  shared: boolean;
}

export interface Layout {
  geometry: Geometry;
  cells: DrawableCell[];
  /** Cells by id, for lookups from a value string index or a solve step. */
  byId: Map<number, DrawableCell>;
  /** Cells by `"row,col"`, for neighbour lookups and hit testing. */
  byPosition: Map<string, DrawableCell>;
  rows: number;
  cols: number;
}

const OFFSETS: Record<Side, [number, number]> = {
  top: [-1, 0],
  right: [0, 1],
  bottom: [1, 0],
  left: [0, -1],
};

export function positionKey(row: number, col: number): string {
  return `${row},${col}`;
}

/**
 * Prepares a geometry for drawing. Cheap enough to call per render for a 9x9, but a 5-cross has
 * 369 cells, so memoize it on the geometry id.
 */
export function buildLayout(geometry: Geometry): Layout {
  const byPosition = new Map<string, CellLayout>();
  for (const cell of geometry.cells) {
    byPosition.set(positionKey(cell.position.row, cell.position.col), cell);
  }

  const cells: DrawableCell[] = geometry.cells.map((cell) => {
    const borders = {} as Record<Side, boolean>;
    for (const side of Object.keys(OFFSETS) as Side[]) {
      const [dr, dc] = OFFSETS[side];
      const neighbour = byPosition.get(
        positionKey(cell.position.row + dr, cell.position.col + dc),
      );
      borders[side] = !neighbour || neighbour.blockId !== cell.blockId;
    }
    return { ...cell, borders, shared: cell.gridIds.length > 1 };
  });

  return {
    geometry,
    cells,
    byId: new Map(cells.map((c) => [c.id, c])),
    byPosition: new Map(cells.map((c) => [positionKey(c.position.row, c.position.col), c])),
    rows: geometry.summary.extent.row,
    cols: geometry.summary.extent.col,
  };
}

/**
 * The next cell in a direction, or null at the edge of the figure.
 *
 * Scanning continues past empty positions rather than stopping at the first one. On a plain grid
 * there are none and this is simple adjacency; on a cross the notches between the arms are empty,
 * and a player moving right along a row expects to arrive in the next grid rather than to get
 * stuck in the gap.
 */
export function neighbour(layout: Layout, cellId: number, side: Side): DrawableCell | null {
  const from = layout.byId.get(cellId);
  if (!from) return null;

  const [dr, dc] = OFFSETS[side];
  let row = from.position.row + dr;
  let col = from.position.col + dc;

  while (row >= 0 && row < layout.rows && col >= 0 && col < layout.cols) {
    const found = layout.byPosition.get(positionKey(row, col));
    if (found) return found;
    row += dr;
    col += dc;
  }

  return null;
}

/**
 * Every cell that cannot hold the same symbol as this one: its block, its rows and its columns.
 *
 * The cell itself is not in the answer. Neither is a cell that merely lines up with it in the
 * shared coordinate space — **a row is a row of a grid, not a row of the figure**. On a 5-cross the
 * top-left and top-right grids occupy the same shared rows and are two different sudokus, so
 * treating the figure's rows as houses would rub out candidates nothing had ruled out. Hence the
 * test: same block, or a grid in common *and* the same line within it. A grid is a rectangle in
 * the shared space, so "the same line within it" is the same shared row or column.
 *
 * A cell in an overlap belongs to more than one grid and therefore has more peers than a cell in
 * one, which is the whole point of the shape and falls out of this without a special case.
 *
 * A scan of the figure rather than an index: 369 cells is the largest there is, this is asked once
 * per symbol entered, and an index would be a second thing to keep in step with the geometry.
 */
export function peerIds(layout: Layout, cellId: number): Set<number> {
  const from = layout.byId.get(cellId);
  const peers = new Set<number>();
  if (!from) return peers;

  const grids = new Set(from.gridIds);

  for (const cell of layout.cells) {
    if (cell.id === cellId) continue;

    const sameLine =
      (cell.position.row === from.position.row || cell.position.col === from.position.col) &&
      cell.gridIds.some((grid) => grids.has(grid));

    if (cell.blockId === from.blockId || sameLine) peers.add(cell.id);
  }

  return peers;
}

/**
 * Every house of the figure — each block, and each row and column *of a grid* — as the ids of the
 * cells in it.
 *
 * The same rule {@link peerIds} keeps: on a cross the top-left and top-right grids share the
 * figure's rows and are still two sudokus, so a row is the cells of one grid on one line rather than
 * everything on that line. A cell in an overlap is therefore in the rows and columns of each of its
 * grids, and a block shared by two grids is one block, because the layout gives it one id.
 *
 * Houses holding exactly the same cells are reported once. Nothing in the catalogue has one yet —
 * it would take a block a single cell wide — but two copies of one house would be one event
 * reported twice to anybody counting them.
 */
export function houses(layout: Layout): number[][] {
  const groups = new Map<string, number[]>();
  const add = (key: string, id: number) => {
    const group = groups.get(key);
    if (group) group.push(id);
    else groups.set(key, [id]);
  };

  for (const cell of layout.cells) {
    add(`block:${cell.blockId}`, cell.id);
    for (const grid of cell.gridIds) {
      add(`row:${grid}:${cell.position.row}`, cell.id);
      add(`col:${grid}:${cell.position.col}`, cell.id);
    }
  }

  // every group was filled in the layout's own cell order, so two that hold the same cells spell
  // them the same way
  const unique = new Map<string, number[]>();
  for (const ids of groups.values()) unique.set(ids.join(','), ids);

  return [...unique.values()];
}

/**
 * Whether a house is complete: every cell filled, and no symbol twice.
 *
 * What the board shows, and nothing more — never whether the values are the *right* ones. That
 * would need the answer, and saying so unasked would be a check nobody pressed and nobody counted.
 * A house holding every symbol once is complete in the only sense the player can see for themselves.
 */
export function isComplete(values: string, house: readonly number[]): boolean {
  const seen = new Set<string>();

  for (const id of house) {
    const symbol = valueAt(values, id);
    if (symbol === null || seen.has(symbol)) return false;
    seen.add(symbol);
  }

  return true;
}

/**
 * The houses a move completed: complete on the board after it and not on the board before.
 *
 * Not "every complete house the moved cell is in". Each house that was already complete went on
 * being complete, and a value written over with itself completes nothing — so asking for the
 * difference is what keeps one finished row from going off again on every later move nearby.
 */
export function completedHouses(
  all: readonly (readonly number[])[],
  before: string,
  after: string,
): (readonly number[])[] {
  return all.filter((house) => isComplete(after, house) && !isComplete(before, house));
}

/**
 * How many times each symbol is on a full board of this figure: once in every block.
 *
 * Counted by blocks rather than as cells over symbols, which is the same number on every shape
 * built here — the blocks of a composed figure tile it, shared blocks once — and says why it is.
 */
export function symbolQuota(layout: Layout): number {
  return new Set(layout.cells.map((cell) => cell.blockId)).size;
}

/** How many cells hold this symbol. */
export function countSymbol(values: string, symbol: string): number {
  let count = 0;
  for (let i = 0; i < values.length; i++) if (values[i] === symbol) count++;
  return count;
}

/** The cells that hold this symbol, by id. */
export function cellsHolding(values: string, symbol: string): number[] {
  const ids: number[] = [];
  for (let i = 0; i < values.length; i++) if (values[i] === symbol) ids.push(i);
  return ids;
}

/**
 * Whether a move finished a symbol: it is on the board as many times as the figure has room for
 * after the move, and was not before. Like a house, finished is what the player can see — every
 * place for it filled — and never whether those are the right places.
 */
export function finishedSymbol(before: string, after: string, symbol: string, quota: number): boolean {
  return quota > 0 && countSymbol(after, symbol) === quota && countSymbol(before, symbol) !== quota;
}

/**
 * The top-left-most cell, used as the landing point when a direction key is pressed with nothing
 * selected. It is not necessarily cell 0: ids follow cell names, which need not start at the
 * top-left of the figure — on the 5-cross, id 0 is in the bottom-left grid.
 */
export function firstCell(layout: Layout): DrawableCell | null {
  let best: DrawableCell | null = null;

  for (const cell of layout.cells) {
    if (
      !best ||
      cell.position.row < best.position.row ||
      (cell.position.row === best.position.row && cell.position.col < best.position.col)
    ) {
      best = cell;
    }
  }

  return best;
}

/** The character a value string uses for an empty cell. */
export const BLANK = '0';

/** Reads the symbol at a cell id out of a value string, or null when the cell is empty. */
export function valueAt(values: string, cellId: number): string | null {
  const char = values[cellId];
  if (char === undefined || char === BLANK || char === '.' || char === ' ') return null;
  return char;
}

/** Returns a copy of `values` with one cell changed. Pass null to clear it. */
export function withValue(values: string, cellId: number, symbol: string | null): string {
  if (cellId < 0 || cellId >= values.length) return values;
  return values.slice(0, cellId) + (symbol ?? BLANK) + values.slice(cellId + 1);
}

/** An empty value string for a geometry. */
export function emptyValues(geometry: Geometry): string {
  return BLANK.repeat(geometry.summary.cellCount);
}

/** Candidates per cell id, from a described puzzle. Empty when the server sent no cell detail. */
export function candidatesById(puzzle: Puzzle): Map<number, string[]> {
  const map = new Map<number, string[]>();
  for (const cell of puzzle.cells ?? []) {
    if (cell.candidates.length > 0) map.set(cell.id, cell.candidates);
  }
  return map;
}

/** The set of cell ids that are clues. */
export function givenIds(puzzle: Puzzle): Set<number> {
  return new Set(puzzle.givens);
}

/**
 * Rows and columns a value string implies are filled, for progress display.
 */
export function countFilled(values: string): number {
  let filled = 0;
  for (let i = 0; i < values.length; i++) {
    if (valueAt(values, i) !== null) filled++;
  }
  return filled;
}

/**
 * How far the candidate subgrid is kept in from each edge of its cell, as a share of the cell.
 *
 * A grid's outline is drawn centred on the cell edge and reaches about a tenth of a cell into the
 * cells either side of it — more where two grids share the stretch. Candidates spread edge to edge
 * sat under it, so the marks along a grid's rim were half hidden. The inset applies to every cell,
 * not only the ones on an outline, so that a symbol's slot is the same place in every cell.
 */
export const CANDIDATE_INSET = 0.1;

/** The distance between neighbouring candidate slots in a cell of `cellSize`. */
export function candidatePitch(cellSize: number, candidateCols: number): number {
  return (cellSize * (1 - 2 * CANDIDATE_INSET)) / candidateCols;
}

/**
 * Where a candidate is drawn inside its cell, relative to the cell's top-left corner.
 *
 * Exported so that an overlay — a chain link, a highlight pill — can anchor to exactly the point
 * the mark is drawn at, rather than to an independently derived guess that drifts the moment the
 * candidate layout changes.
 */
export function candidateSlot(
  layout: Layout,
  symbol: string,
  cellSize: number,
  candidateCols?: number,
): { x: number; y: number } | null {
  const index = layout.geometry.symbols.indexOf(symbol);
  if (index < 0) return null;

  const columns = candidateCols ?? Math.ceil(Math.sqrt(layout.geometry.symbols.length));
  const pitch = candidatePitch(cellSize, columns);
  const inset = cellSize * CANDIDATE_INSET;

  return {
    x: inset + ((index % columns) + 0.5) * pitch,
    y: inset + (Math.floor(index / columns) + 0.5) * pitch,
  };
}

/**
 * One straight stretch of a grid's outline, in cell units.
 *
 * Grids overlap, and on a dense quint two of them often share a stretch of edge. Drawn one over the
 * other, the second colour would hide the first and the grid underneath would look as if it had a
 * side missing. So where `of` grids share a stretch, the outline's width is split into that many
 * parallel stripes and each grid gets one. The stripes are ordered so that each lies on the side
 * of the line its own grid is on, which is what makes two grids meeting edge to edge read as two
 * rectangles rather than as one thick line.
 */
export interface OutlineRun {
  /** Index into `geometry.grids`, which is also what picks its colour. */
  grid: number;
  /** `h` lies along the boundary above row `at`; `v` along the boundary left of column `at`. */
  axis: 'h' | 'v';
  at: number;
  /** Where the stretch starts and ends along the line, in cells. */
  from: number;
  to: number;
  /** Which of `of` parallel stripes this is, counted from the top or the left. */
  stripe: number;
  of: number;
  /**
   * Whether an end is a corner of its grid. A corner has to be carried half the outline's width
   * past the line it meets, or the rectangle is drawn with a notch bitten out of each corner.
   */
  closesStart: boolean;
  closesEnd: boolean;
}

interface OutlineSide {
  grid: number;
  axis: 'h' | 'v';
  at: number;
  from: number;
  to: number;
  /** Which way the grid lies from the line: +1 below or right of it, -1 above or left. */
  inward: 1 | -1;
}

/**
 * Every grid's outline, split wherever the grids sharing a stretch of it change.
 *
 * Empty for a board of one grid, whose outline is the figure's own and is drawn as a block border.
 */
export function gridOutlines(geometry: Geometry): OutlineRun[] {
  if (geometry.grids.length < 2) return [];

  const sides: OutlineSide[] = geometry.grids.flatMap((grid, index) => {
    const { row, col } = grid.origin;
    const end = { row: row + grid.size, col: col + grid.size };
    return [
      { grid: index, axis: 'h', at: row, from: col, to: end.col, inward: 1 },
      { grid: index, axis: 'h', at: end.row, from: col, to: end.col, inward: -1 },
      { grid: index, axis: 'v', at: col, from: row, to: end.row, inward: 1 },
      { grid: index, axis: 'v', at: end.col, from: row, to: end.row, inward: -1 },
    ] satisfies OutlineSide[];
  });

  // who is on each unit of line, stripes ordered top-to-bottom or left-to-right: whoever lies
  // above or left of it first, then by grid, so the order is the same from every owner's side
  const owners = new Map<string, OutlineSide[]>();
  const unit = (side: OutlineSide, at: number) => `${side.axis}:${side.at}:${at}`;
  for (const side of sides) {
    for (let at = side.from; at < side.to; at++) {
      const key = unit(side, at);
      owners.set(key, [...(owners.get(key) ?? []), side]);
    }
  }
  for (const list of owners.values()) list.sort((a, b) => a.inward - b.inward || a.grid - b.grid);

  const runs: OutlineRun[] = [];
  for (const side of sides) {
    let start = side.from;
    let sharing = owners.get(unit(side, start)) ?? [side];

    for (let at = side.from + 1; at <= side.to; at++) {
      const next = at < side.to ? (owners.get(unit(side, at)) ?? [side]) : null;
      if (next && sameOwners(next, sharing)) continue;

      runs.push({
        grid: side.grid,
        axis: side.axis,
        at: side.at,
        from: start,
        to: at,
        stripe: sharing.indexOf(side),
        of: sharing.length,
        closesStart: start === side.from,
        closesEnd: at === side.to,
      });
      if (next) {
        start = at;
        sharing = next;
      }
    }
  }

  return runs;
}

function sameOwners(a: OutlineSide[], b: OutlineSide[]): boolean {
  return a.length === b.length && a.every((side, i) => side === b[i]);
}

/**
 * How wide one of several stripes is, as a share of a whole outline. More than half, so a shared
 * stretch is drawn wider than a lone one rather than as two slivers: the dense quint's centre grid
 * shares every one of its sides, and at half width it was a hairline nobody could follow round.
 */
const SHARED_STRIPE = 0.6;

/**
 * Where to draw one outline run: a butt-capped line of `width`, from the figure's top-left corner,
 * when a lone outline is `outline` wide and a cell is `cellSize`. The stripes of a shared stretch
 * are centred on the line together.
 */
export function outlineStroke(
  run: OutlineRun,
  cellSize: number,
  outline: number,
): { x1: number; y1: number; x2: number; y2: number; width: number } {
  const width = run.of === 1 ? outline : outline * SHARED_STRIPE;
  const across = run.at * cellSize + (run.stripe + 0.5 - run.of / 2) * width;
  const from = run.from * cellSize - (run.closesStart ? outline / 2 : 0);
  const to = run.to * cellSize + (run.closesEnd ? outline / 2 : 0);

  return run.axis === 'h'
    ? { x1: from, y1: across, x2: to, y2: across, width }
    : { x1: across, y1: from, x2: across, y2: to, width };
}
