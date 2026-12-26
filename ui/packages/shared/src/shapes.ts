import type { ComposedShapeRequest, Geometry, Point } from './types';

/**
 * A figure made of one or more standard grids of one shape, as the shape editor holds it while
 * somebody is still dragging it about.
 *
 * The origins are in cells, which is what the wire format uses, but everything interesting about
 * them happens a block at a time: an origin is always a whole number of blocks from the corner, so
 * that every overlap is a union of whole blocks. A grid nudged by a single cell would leave a
 * shared cell sitting in two different blocks, and both the deduction "these nine cells hold nine
 * different symbols" and the block outline drawn from it assume it sits in exactly one. The server
 * refuses one either way; this module is what stops the editor offering it.
 */
export interface ComposedShape {
  /** Rows and columns of one block. `row` is a block's height in cells, `col` its width. */
  blockSize: Point;
  /** Where each grid's top-left cell sits, in cells. */
  origins: Point[];
}

/**
 * How many grids a shape may be composed of. The server enforces the same range.
 *
 * One is allowed, because a plain sudoku is a shape worth naming and keeping too: the block shapes
 * below reach 25x25 and the built-in catalogue stops at 16x16, so refusing a single grid meant the
 * editor could lay out ten 25x25s and not one. Composing a shape the catalogue already has is still
 * refused — by the server, which can say which existing shape it is.
 */
export const MIN_GRIDS = 1;
export const MAX_GRIDS = 10;

/**
 * How many grids a new shape starts with. Two rather than {@link MIN_GRIDS}, because composing is
 * what the editor is for and a single grid is the special case.
 */
export const DEFAULT_GRIDS = 2;

/** The base grid the shape editor starts on: the one most people mean by "a sudoku". */
export const DEFAULT_BLOCK_SIZE: Point = { row: 3, col: 3 };

/**
 * The block shapes on offer, from a 4x4 grid to a 25x25 one.
 *
 * The square ones are the shapes people mean by "a 9x9"; the two oblong ones are there because the
 * catalogue already has a 6x6 and a 12x12 built that way, and a composition of them is no harder to
 * build than a composition of squares.
 *
 * Not every block shape a stored geometry may have: the 6x6 cross is built from 3x2 blocks, the
 * transpose of the one offered here. A picker showing these has to be able to show the shape it is
 * actually looking at as well — see {@link blockShapeLabel}.
 */
export const BLOCK_SHAPE_SIZES: Point[] = [
  { row: 2, col: 2 },
  { row: 2, col: 3 },
  { row: 3, col: 3 },
  { row: 3, col: 4 },
  { row: 4, col: 4 },
  { row: 5, col: 5 },
];

/** Side of one grid, in cells: a block's height times its width. */
export function gridSize(blockSize: Point): number {
  return blockSize.row * blockSize.col;
}

/** What a base grid of this block shape is called: `9x9 (3x3 blocks)`. */
export function blockShapeLabel(blockSize: Point): string {
  const size = gridSize(blockSize);

  return `${size}x${size} (${blockSize.row}x${blockSize.col} blocks)`;
}

export const BLOCK_SHAPES: { blockSize: Point; label: string }[] = BLOCK_SHAPE_SIZES.map(
  (blockSize) => ({ blockSize, label: blockShapeLabel(blockSize) }),
);

/** Whether two block shapes are the same one. */
export function sameBlockSize(first: Point, second: Point): boolean {
  return first.row === second.row && first.col === second.col;
}

/**
 * How many blocks tall and wide one grid is.
 *
 * Not the same as the block shape, and easy to get backwards: a block is `blockSize.row` cells tall,
 * so a grid of `gridSize` rows is `blockSize.col` blocks tall.
 */
export function gridBlocks(blockSize: Point): Point {
  return { row: blockSize.col, col: blockSize.row };
}

/**
 * A starting layout: grids down a diagonal, each sharing a corner block with the one before.
 *
 * Also what a change of base grid falls back to. An arrangement cannot be carried across: a grid is
 * as many blocks wide as a block is tall, so two 9x9s overlapping in their corner block are two
 * 4x4s meeting at a corner and sharing nothing. Keeping the block offsets would quietly turn a
 * figure into two puzzles on one sheet.
 */
export function defaultOrigins(blockSize: Point, count: number): Point[] {
  const step = { row: gridSize(blockSize) - blockSize.row, col: gridSize(blockSize) - blockSize.col };

  return Array.from({ length: count }, (_unused, i) => ({ row: i * step.row, col: i * step.col }));
}

/** Whether two grids of a composition share any cell. */
export function gridsOverlap(blockSize: Point, first: Point, second: Point): boolean {
  const size = gridSize(blockSize);

  return Math.abs(first.row - second.row) < size && Math.abs(first.col - second.col) < size;
}

/**
 * Whether every grid can be reached from the first by stepping between grids that overlap. False
 * means the origins describe two or more separate puzzles that happen to be drawn on one sheet.
 */
export function isConnected(shape: ComposedShape): boolean {
  const { blockSize, origins } = shape;
  if (origins.length === 0) return false;

  const reached = new Set([0]);
  const pending: Point[] = origins.slice(0, 1);

  while (pending.length > 0) {
    const from = pending.pop()!;

    origins.forEach((origin, i) => {
      if (!reached.has(i) && gridsOverlap(blockSize, from, origin)) {
        reached.add(i);
        pending.push(origin);
      }
    });
  }

  return reached.size === origins.length;
}

/** The same figure moved so that it starts at the top-left corner. */
export function normaliseShape(shape: ComposedShape): ComposedShape {
  if (shape.origins.length === 0) return shape;

  const top = Math.min(...shape.origins.map((o) => o.row));
  const left = Math.min(...shape.origins.map((o) => o.col));

  if (top === 0 && left === 0) return shape;

  return {
    blockSize: shape.blockSize,
    origins: shape.origins.map((o) => ({ row: o.row - top, col: o.col - left })),
  };
}

/** Moves one grid by whole blocks, and brings the figure back to the corner. */
export function moveGrid(
  shape: ComposedShape,
  index: number,
  blocksDown: number,
  blocksRight: number,
): ComposedShape {
  const moved = shape.origins.map((origin, i) =>
    i === index
      ? {
          row: origin.row + blocksDown * shape.blockSize.row,
          col: origin.col + blocksRight * shape.blockSize.col,
        }
      : origin,
  );

  return normaliseShape({ blockSize: shape.blockSize, origins: moved });
}

/**
 * Puts one grid at an origin, leaving the figure where it is.
 *
 * The only mover that does not bring the figure back to the corner, and deliberately: while a grid
 * is under the cursor, shifting everything else to keep the figure in the corner would slide the
 * board out from under the drag. Normalise when the drag ends.
 */
export function placeGrid(shape: ComposedShape, index: number, origin: Point): ComposedShape {
  return {
    blockSize: shape.blockSize,
    origins: shape.origins.map((current, i) => (i === index ? origin : current)),
  };
}

/**
 * The shape with a given number of grids, keeping the arrangement of the ones that stay.
 *
 * Asking for more adds them where {@link addGrid} would; asking for fewer drops the last ones. The
 * alternative — laying the whole thing out again from scratch — throws away an arrangement somebody
 * has just dragged into place, for the sake of a control they only meant to nudge.
 */
export function setGridCount(shape: ComposedShape, count: number): ComposedShape {
  let result = shape;

  while (result.origins.length < count) {
    const grown = addGrid(result);
    if (grown === result) break;
    result = grown;
  }

  while (result.origins.length > count) {
    const shrunk = removeGrid(result, result.origins.length - 1);
    if (shrunk === result) break;
    result = shrunk;
  }

  return result;
}

/** A shape with a grid added at the first free place, or the shape unchanged when it is full. */
export function addGrid(shape: ComposedShape): ComposedShape {
  if (shape.origins.length >= MAX_GRIDS) return shape;

  const last = shape.origins[shape.origins.length - 1] ?? { row: 0, col: 0 };
  const added = {
    row: last.row + gridSize(shape.blockSize) - shape.blockSize.row,
    col: last.col + gridSize(shape.blockSize) - shape.blockSize.col,
  };

  return normaliseShape({ blockSize: shape.blockSize, origins: [...shape.origins, added] });
}

/** A shape with one grid taken away, or unchanged when that would leave too few. */
export function removeGrid(shape: ComposedShape, index: number): ComposedShape {
  if (shape.origins.length <= MIN_GRIDS) return shape;

  return normaliseShape({
    blockSize: shape.blockSize,
    origins: shape.origins.filter((_unused, i) => i !== index),
  });
}

/** One block of the figure: where it sits, and which grids cover it. */
export interface ShapeBlock {
  /** Top-left cell of the block, in cells. */
  position: Point;
  /** Indices of the grids this block belongs to. More than one means an overlap. */
  gridIndices: number[];
}

/**
 * The figure as blocks rather than as cells.
 *
 * Blocks are the right grain for a shape: an overlap is always a union of whole blocks, so nothing
 * about the figure is lost, and a ten-grid 25x25 is 250 blocks to draw rather than six thousand
 * cells.
 */
export function shapeBlocks(shape: ComposedShape): ShapeBlock[] {
  const { row: blockRows, col: blockCols } = gridBlocks(shape.blockSize);
  const found = new Map<string, ShapeBlock>();

  shape.origins.forEach((origin, index) => {
    for (let r = 0; r < blockRows; r++) {
      for (let c = 0; c < blockCols; c++) {
        const position = {
          row: origin.row + r * shape.blockSize.row,
          col: origin.col + c * shape.blockSize.col,
        };
        const key = `${position.row},${position.col}`;
        const block = found.get(key);

        if (block) block.gridIndices.push(index);
        else found.set(key, { position, gridIndices: [index] });
      }
    }
  });

  return [...found.values()];
}

/** What a shape amounts to: how big the figure is, and how much of it is shared. */
export interface ShapeStats {
  gridCount: number;
  /** Rows and columns a renderer has to provide. */
  extent: Point;
  /** Distinct cells; a cell shared by two grids counts once. */
  cellCount: number;
  /** Cells that belong to more than one grid. */
  sharedCount: number;
}

export function shapeStats(shape: ComposedShape): ShapeStats {
  const size = gridSize(shape.blockSize);
  const blocks = shapeBlocks(shape);
  const perBlock = shape.blockSize.row * shape.blockSize.col;

  return {
    gridCount: shape.origins.length,
    extent: {
      row: shape.origins.length === 0 ? 0 : Math.max(...shape.origins.map((o) => o.row)) + size,
      col: shape.origins.length === 0 ? 0 : Math.max(...shape.origins.map((o) => o.col)) + size,
    },
    cellCount: blocks.length * perBlock,
    sharedCount: blocks.filter((b) => b.gridIndices.length > 1).length * perBlock,
  };
}

/**
 * Why this figure cannot be saved, or null when it can.
 *
 * The same rules the server applies, said the same way, so that a shape the editor is happy with is
 * one the server will take. It is checked here as well because the answer belongs next to the shape
 * while it is being dragged, not in a banner after a failed save.
 */
export function shapeProblem(shape: ComposedShape): string | null {
  if (shape.origins.length < MIN_GRIDS || shape.origins.length > MAX_GRIDS) {
    return `A shape is made of between ${MIN_GRIDS} and ${MAX_GRIDS} grids.`;
  }

  for (const [i, origin] of shape.origins.entries()) {
    if (origin.row % shape.blockSize.row !== 0 || origin.col % shape.blockSize.col !== 0) {
      return `Grid ${i + 1} does not sit on the block lattice.`;
    }

    for (const [j, other] of shape.origins.slice(0, i).entries()) {
      if (origin.row === other.row && origin.col === other.col) {
        return `Grids ${j + 1} and ${i + 1} are in the same place, which is one grid with every constraint stated twice.`;
      }
    }
  }

  if (!isConnected(shape)) {
    return 'These grids do not all touch, so they are separate puzzles rather than one figure. Move them until every grid shares a block with another.';
  }

  return null;
}

/**
 * The figure as it is stored: moved into the corner, and its grids in reading order.
 *
 * The order matters as much as the places do — it names the grids, the names decide the cell ids,
 * and the cell ids are what a stored value string means — so the server puts the origins in this
 * order whatever order they arrive in. Doing the same here is what lets two figures be compared for
 * being the same figure rather than for having been dragged into place in the same sequence.
 */
export function canonicalShape(shape: ComposedShape): ComposedShape {
  const placed = normaliseShape(shape);

  return {
    blockSize: placed.blockSize,
    origins: [...placed.origins].sort((a, b) => a.row - b.row || a.col - b.col),
  };
}

/**
 * Whether two shapes are the same figure — the question "would saving this re-number any cell?".
 *
 * Where the figure sits and the sequence its grids were dragged in are not part of it, because
 * neither is part of what gets stored.
 */
export function sameShape(first: ComposedShape, second: ComposedShape): boolean {
  const a = canonicalShape(first);
  const b = canonicalShape(second);

  return (
    sameBlockSize(a.blockSize, b.blockSize) &&
    a.origins.length === b.origins.length &&
    a.origins.every((origin, i) => origin.row === b.origins[i]!.row && origin.col === b.origins[i]!.col)
  );
}

/**
 * A stored geometry read back as a figure the editor can hold.
 *
 * The origins come from the grids rather than from a field of their own, because that is where the
 * server already says where each grid sits: `Grid.origin` is what a renderer places a grid by, and
 * the grids come back in the order the row lists them, which is the order that names them.
 *
 * A built-in reads back the same way and just as truthfully — the cross is five grids at five
 * origins — which is what lets the editor put every stored shape on the canvas. It is not one the
 * editor may save over: a built-in is what the rest of the solution is tested against, and the seed
 * would put it straight back on the next start.
 */
export function shapeFromGeometry(geometry: Geometry): ComposedShape {
  return {
    blockSize: geometry.summary.blockSize,
    origins: geometry.grids.map((grid) => grid.origin),
  };
}

/**
 * The shape as the request that stores it.
 *
 * An empty abbreviation is left out rather than sent as a blank: the server derives one from the
 * shape, and a shape with nothing to show in a listing is the thing the field exists to prevent.
 */
export function toComposedRequest(
  shape: ComposedShape,
  name: string,
  abbreviation = '',
): ComposedShapeRequest {
  const placed = canonicalShape(shape);
  const short = abbreviation.trim();

  return {
    name,
    blockSize: placed.blockSize,
    origins: placed.origins,
    ...(short.length > 0 ? { abbreviation: short } : {}),
  };
}

/** Longest an abbreviation may be. The column holds five, and the server cuts anything longer. */
export const MAX_ABBREVIATION = 5;

/**
 * What the server would derive for a shape nobody named: the number of grids and the alphabet.
 *
 * Shown as the placeholder in the editor, so the field says what happens if it is left alone rather
 * than looking like something that has to be filled in. It has to keep agreeing with
 * `GeometryFactory.Abbreviate`.
 */
export function defaultAbbreviation(shape: ComposedShape): string {
  const size = gridSize(shape.blockSize);
  const derived =
    shape.origins.length > 1 ? `${shape.origins.length}x${size}` : `${size}x${size}`;

  return derived.slice(0, MAX_ABBREVIATION).trimEnd();
}
