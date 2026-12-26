import { cutCells } from './cells';
import { CLASSES, CLUTTER, EMPTY, handwrittenDigit, printedDigit, type DigitModel } from './digits';
import { distance, findGrid, square, type GridFinding } from './grid';
import { compose, homographyFrom, mapPoint, scaling, type Homography, type Point } from './homography';
import { downscale, type Gray } from './image';

/**
 * Steps 1 to 4 on one still: where the grid is, and what is printed in each of its cells.
 *
 * Two resolutions. The grid is found in a frame 640 pixels on its long side, which is what the
 * finder was built and measured at; the cells are read from a larger one, because a printed digit
 * in a webcam picture at 640 is barely twenty pixels a cell and the reader is better with more.
 * The finding is carried from the one to the other by scaling its homography, so both look at the
 * same grid.
 *
 * The worker calls this, and so do the tests and `scripts/extract-cells.ts`: whatever the network
 * is trained on and measured against went through this function.
 */

/** The long side the grid is found at. */
export const FIND_LONG_SIDE = 640;
/** The long side cells are read at, from a picture that has it. */
export const READ_LONG_SIDE = 1280;

/** What one cell holds, as read. */
export interface CellReading {
  /** 0 empty, 1 to 9 a printed digit, 10 to 18 a handwritten one, 19 pencil marks (`digits.ts`). */
  readonly klass: number;
  /** The reader's probability for that class; 1 for a cell with no ink in it at all. */
  readonly confidence: number;
}

export interface BoardReading {
  /** The grid as found, in the frame it was found in. */
  readonly finding: GridFinding;
  /** Pixels of the read frame per pixel of the frame the grid was found in. */
  readonly up: number;
  /** The grid's corners in the read frame, TL TR BR BL. */
  readonly corners: Point[] | null;
  /** Takes a point of the flat grid, 0 to `side` each way, to the read frame. */
  readonly homography: Homography | null;
  readonly side: number;
  /** The 81 cells, row by row, or null when there is no grid. */
  readonly cells: CellReading[] | null;
  /** The inputs the reader was shown, kept for the debug view and the training script. */
  readonly inputs?: (Float32Array | null)[];
  readonly patches?: Uint8Array;
  readonly timings: { find: number; cut: number; classify: number };
}

export interface ReadOptions {
  /** Keep the inputs and the patches. */
  keep?: boolean;
  /** Hand the finder's ink back too, for the debug view. */
  keepInk?: boolean;
  /** Read the cells from where these corners say the grid is, instead of finding it. For training. */
  corners?: readonly Point[];
}

/** Reads `image`, a greyscale picture at up to `READ_LONG_SIDE` on its long side. */
export function readBoard(image: Gray, model: DigitModel | null, options: ReadOptions = {}): BoardReading {
  let t = performance.now();
  const small = downscale(image, FIND_LONG_SIDE);
  const up = image.width / small.width;
  const finding = findGrid(small, { keepInk: options.keepInk });

  let homography: Homography | null = null;
  let side = 0;
  if (options.corners) {
    const given = options.corners;
    side = Math.max(...given.map((c, k) => distance(c, given[(k + 1) % 4]!)));
    homography = homographyFrom(square(side), given);
  } else if (finding.homography) {
    homography = compose(scaling(up), finding.homography);
    side = finding.side;
  }
  const find = lap();

  if (!homography) {
    return { finding, up, corners: null, homography: null, side: 0, cells: null, timings: { find, cut: 0, classify: 0 } };
  }

  const cut = cutCells(image, homography, side, options.keep);
  const cutTime = lap();

  const cells: CellReading[] = cut.inputs.map((input) => classifyCell(input, model));

  return {
    finding,
    up,
    corners: corners(homography, side),
    homography,
    side,
    cells,
    ...(options.keep ? { inputs: cut.inputs, ...(cut.patches ? { patches: cut.patches } : {}) } : {}),
    timings: { find, cut: cutTime, classify: lap() },
  };

  function lap(): number {
    const now = performance.now();
    const spent = now - t;
    t = now;
    return spent;
  }
}

/**
 * What one cell's input reads as: empty without asking when nothing was kept, pencil marks with no
 * confidence when there is no reader, otherwise the reader's likeliest class.
 */
export function classifyCell(input: Float32Array | null, model: DigitModel | null): CellReading {
  if (!input) return { klass: EMPTY, confidence: 1 };
  if (!model) return { klass: CLUTTER, confidence: 0 };
  const p = model.classify(input);
  let best = 0;
  for (let k = 1; k < CLASSES; k++) if (p[k]! > p[best]!) best = k;
  return { klass: best, confidence: p[best]! };
}

/** The clues as read: a printed digit where one was read, `.` everywhere else. */
export function cluesOf(cells: readonly CellReading[]): string {
  return cells.map((c) => (printedDigit(c.klass) ? String(c.klass) : '.')).join('');
}

/** The entries as read: a handwritten digit where one was read, `.` everywhere else. */
export function entriesOf(cells: readonly CellReading[]): string {
  return cells.map((c) => (handwrittenDigit(c.klass) ? String(handwrittenDigit(c.klass)) : '.')).join('');
}

function corners(H: Homography, side: number): Point[] {
  return square(side).map((p) => mapPoint(H, p));
}
