import type { Homography } from './homography';
import type { Gray } from './image';

/**
 * Step 3 of the scan pipeline (docs/ar-plan.md): each of the 81 cells cut out of the frame through
 * the homography, and turned into what the digit reader is shown.
 *
 * What the reader is shown is a picture of the **ink** in the middle of the cell and nothing else:
 *
 *   sample       the cell, edge to edge, at `PATCH` pixels a side, each pixel an average of four
 *                samples through the homography so that a big frame is not stepped over
 *   paper        the cell's own paper level, and each pixel's contrast against it — a shadow across
 *                half the page changes the paper, not the contrast
 *   ink          pixels clearly darker than the paper, by a threshold taken from the board's own
 *                ink rather than a constant: newsprint shows the other side of the page through it,
 *                faintly, and a constant low enough for a hairline pen would read that as writing;
 *                lowered for a cell whose own ink is fainter than the print's, as a blue pen's is
 *   lines        the band round the edge is never ink at all, because that is where the grid's
 *                lines run; and a page that bows puts them a few pixels further in, so any long
 *                straight run of ink near an edge is rubbed out too
 *   keep         connected shapes of ink that reach the middle of the cell, a one-pixel gap
 *                bridged so that a stroke the threshold broke is still one shape
 *   centre       what was kept, moved to the middle of an `INPUT`-pixel square
 *
 * **The size is kept.** Nothing is scaled to fit: a cell is `PATCH` pixels whatever the frame, so a
 * digit's height on the input is its height in the cell. That is most of what tells a printed clue
 * from a handwritten entry, which is written bigger, heavier and anywhere — and pencil marks from
 * either, which are small and in the corners.
 *
 * A cell where nothing is kept is empty without asking the reader. Most cells of a puzzle are.
 *
 * The training script learns from exactly this: `scripts/extract-cells.ts` runs it over the drawn
 * fixtures and writes what it hands back, so the reader is never shown a cell prepared any other way.
 */

/** A cell's side when it is sampled, in pixels: edge to edge, lines included. */
export const PATCH = 32;
/** The side of what the reader is shown. */
export const INPUT = 28;
/** How much of the patch's edge is where the lines run, and never ink. */
const BAND = 3;
/** Samples per pixel along each axis. */
const SUB = 2;
/** A shape is kept only when it reaches into this much of the middle of the cell, each way. */
const MIDDLE = 0.3;
/** How far in from each edge, as a share of the cell, a run of ink may be a grid line… */
const LINE_ZONE = 0.3;
/** …and how much of the cell it has to run along to be one. A printed digit is about half. */
const LINE_LENGTH = 0.6;
/** Fewer pixels than this is a speck, not a stroke. */
const MIN_AREA = 5;
/** A pixel is ink at this share of the board's ink contrast… */
const INK_SHARE = 0.4;
/** …and never at less than this contrast against its paper, which is about what show-through reaches. */
const INK_FLOOR = 0.12;

export interface Cells {
  /** One per cell, row by row: what the reader is shown, or null where nothing is written. */
  readonly inputs: (Float32Array | null)[];
  /** The board's ink contrast against the paper, 0 to 1. */
  readonly contrast: number;
  /** Every cell's patch, greyscale, `PATCH`² bytes each, row by row — when asked for. */
  readonly patches?: Uint8Array;
}

/**
 * The cells of the grid that `H` takes onto `image`: `H` maps a point of the flat grid, 0 to `side`
 * each way, to the image's pixels.
 */
export function cutCells(image: Gray, H: Homography, side: number, keepPatches = false): Cells {
  const area = PATCH * PATCH;
  const gray = sampleCells(image, H, side);

  // Each cell's contrast against its own paper.
  const contrast = new Float32Array(81 * area);
  const strongest = new Float32Array(81);
  for (let cell = 0; cell < 81; cell++) {
    const at = cell * area;
    const paper = Math.max(1, percentile(gray, at, area, 0.9));
    const inside: number[] = [];
    for (let y = 0; y < PATCH; y++) {
      for (let x = 0; x < PATCH; x++) {
        const i = at + y * PATCH + x;
        const c = Math.max(0, (paper - gray[i]!) / paper);
        contrast[i] = c;
        if (x >= BAND && y >= BAND && x < PATCH - BAND && y < PATCH - BAND) inside.push(c);
      }
    }
    // Near the darkest of the middle, but not one stray pixel.
    inside.sort((a, b) => b - a);
    strongest[cell] = inside[Math.floor(inside.length * 0.02)]!;
  }

  // The board's ink: what the cells with something in them reach. A puzzle has seventeen clues at
  // the very least, so the cell at the ninetieth percentile always holds one.
  const ink = Math.max(0.25, percentile(strongest, 0, 81, 0.9));
  const threshold = Math.max(INK_FLOOR, INK_SHARE * ink);

  const inputs: (Float32Array | null)[] = [];
  for (let cell = 0; cell < 81; cell++) {
    // A pen lighter than the print — blue, in grey — is ink at a share of its own strength rather
    // than the print's, or the thin of its strokes falls under the line and the digit comes apart.
    // Never under the floor, which is what keeps the other side of the page out.
    const own = Math.max(INK_FLOOR, Math.min(threshold, INK_SHARE * strongest[cell]!));
    inputs.push(inputOf(contrast.subarray(cell * area, (cell + 1) * area), own, ink));
  }

  let patches: Uint8Array | undefined;
  if (keepPatches) {
    patches = new Uint8Array(gray.length);
    for (let i = 0; i < gray.length; i++) patches[i] = Math.round(gray[i]!);
  }
  return { inputs, contrast: ink, ...(patches ? { patches } : {}) };
}

/** Every cell at `PATCH` pixels a side, cell after cell, greyscale. White outside the image. */
function sampleCells(image: Gray, H: Homography, side: number): Float32Array {
  const { width: w, height: h, data } = image;
  const area = PATCH * PATCH;
  const out = new Float32Array(81 * area);
  const step = side / 9 / PATCH;

  for (let cell = 0; cell < 81; cell++) {
    const u0 = (cell % 9) * (side / 9);
    const v0 = Math.floor(cell / 9) * (side / 9);
    for (let y = 0; y < PATCH; y++) {
      for (let x = 0; x < PATCH; x++) {
        let sum = 0;
        for (let sy = 0; sy < SUB; sy++) {
          for (let sx = 0; sx < SUB; sx++) {
            const u = u0 + (x + (sx + 0.5) / SUB) * step;
            const v = v0 + (y + (sy + 0.5) / SUB) * step;
            const z = H[6] * u + H[7] * v + H[8];
            const px = (H[0] * u + H[1] * v + H[2]) / z - 0.5;
            const py = (H[3] * u + H[4] * v + H[5]) / z - 0.5;
            const x0 = Math.floor(px);
            const y0 = Math.floor(py);
            if (x0 < 0 || y0 < 0 || x0 + 1 >= w || y0 + 1 >= h) {
              sum += 255;
              continue;
            }
            const fx = px - x0;
            const fy = py - y0;
            const i = y0 * w + x0;
            const top = data[i]! + (data[i + 1]! - data[i]!) * fx;
            const bottom = data[i + w]! + (data[i + w + 1]! - data[i + w]!) * fx;
            sum += top + (bottom - top) * fy;
          }
        }
        out[cell * area + y * PATCH + x] = sum / (SUB * SUB);
      }
    }
  }
  return out;
}

/**
 * What the reader is shown for one cell, from its contrast: the ink shapes that reach the middle,
 * centred, each pixel its contrast as a share of the board's ink. Null when there are none.
 */
function inputOf(contrast: Float32Array, threshold: number, ink: number): Float32Array | null {
  const mask = new Uint8Array(PATCH * PATCH);
  for (let y = BAND; y < PATCH - BAND; y++) {
    for (let x = BAND; x < PATCH - BAND; x++) {
      if (contrast[y * PATCH + x]! > threshold) mask[y * PATCH + x] = 1;
    }
  }

  cutLines(mask);

  // Shapes are told apart on the ink grown by a pixel, so a stroke the threshold broke — a pen's
  // thin upstroke, a 7's bar lifted off its stem — is still one shape. Only the ink itself is kept.
  const grown = new Uint8Array(PATCH * PATCH);
  for (let p = 0; p < mask.length; p++) {
    if (!mask[p]) continue;
    const px = p % PATCH;
    const py = (p / PATCH) | 0;
    for (let dy = -1; dy <= 1; dy++) {
      for (let dx = -1; dx <= 1; dx++) {
        const nx = px + dx;
        const ny = py + dy;
        if (nx >= BAND && ny >= BAND && nx < PATCH - BAND && ny < PATCH - BAND) grown[ny * PATCH + nx] = 1;
      }
    }
  }

  const lo = PATCH * (0.5 - MIDDLE / 2);
  const hi = PATCH * (0.5 + MIDDLE / 2);
  const kept = new Uint8Array(PATCH * PATCH);
  let minX = PATCH;
  let minY = PATCH;
  let maxX = -1;
  let maxY = -1;

  const stack: number[] = [];
  const pixels: number[] = [];
  for (let start = 0; start < grown.length; start++) {
    if (grown[start] !== 1) continue;
    // One shape, by flood fill over the grown ink; 2 marks a pixel already taken.
    grown[start] = 2;
    stack.push(start);
    pixels.length = 0;
    let sx0 = PATCH;
    let sy0 = PATCH;
    let sx1 = -1;
    let sy1 = -1;
    while (stack.length > 0) {
      const p = stack.pop()!;
      const px = p % PATCH;
      const py = (p / PATCH) | 0;
      // Measured and kept by its ink, never by the pixel grown round it.
      if (mask[p]) {
        pixels.push(p);
        if (px < sx0) sx0 = px;
        if (px > sx1) sx1 = px;
        if (py < sy0) sy0 = py;
        if (py > sy1) sy1 = py;
      }
      for (let dy = -1; dy <= 1; dy++) {
        for (let dx = -1; dx <= 1; dx++) {
          const nx = px + dx;
          const ny = py + dy;
          if (nx < 0 || ny < 0 || nx >= PATCH || ny >= PATCH) continue;
          const q = ny * PATCH + nx;
          if (grown[q] === 1) {
            grown[q] = 2;
            stack.push(q);
          }
        }
      }
    }
    const reaches = sx1 + 1 > lo && sx0 < hi && sy1 + 1 > lo && sy0 < hi;
    if (pixels.length < MIN_AREA || !reaches) continue;
    for (const p of pixels) kept[p] = 1;
    minX = Math.min(minX, sx0);
    minY = Math.min(minY, sy0);
    maxX = Math.max(maxX, sx1);
    maxY = Math.max(maxY, sy1);
  }
  if (maxX < 0) return null;

  // The kept shapes and the pixel round them, which is where their edges fade into the paper.
  const near = new Uint8Array(PATCH * PATCH);
  for (let p = 0; p < kept.length; p++) {
    if (!kept[p]) continue;
    const px = p % PATCH;
    const py = (p / PATCH) | 0;
    for (let dy = -1; dy <= 1; dy++) {
      for (let dx = -1; dx <= 1; dx++) {
        const nx = px + dx;
        const ny = py + dy;
        if (nx >= 0 && ny >= 0 && nx < PATCH && ny < PATCH) near[ny * PATCH + nx] = 1;
      }
    }
  }

  // Centred on the middle of what was kept, a whole pixel at a time so nothing is resampled.
  const dx = Math.round((minX + maxX + 1) / 2 - INPUT / 2);
  const dy = Math.round((minY + maxY + 1) / 2 - INPUT / 2);
  const input = new Float32Array(INPUT * INPUT);
  for (let y = 0; y < INPUT; y++) {
    const py = y + dy;
    if (py < 0 || py >= PATCH) continue;
    for (let x = 0; x < INPUT; x++) {
      const px = x + dx;
      if (px < 0 || px >= PATCH) continue;
      const p = py * PATCH + px;
      if (near[p]) input[y * INPUT + x] = Math.min(1, contrast[p]! / ink);
    }
  }
  return input;
}

/**
 * Rubs out the grid lines that got past the band: any column in the outer part of the cell with ink
 * down most of its height, and any row with ink across most of its width.
 *
 * A page bows, and one homography puts the lines of a bowed page several pixels inside a cell — a
 * tenth of it on the acceptance set's newspapers. A line there touches the digit beside it often
 * enough to make one shape with it, and the reader was then shown a 5 with a bar down its side and
 * read it as nothing. Cutting the line first parts them. Only the outer parts are looked at, so the
 * stem of a 1 in the middle of its cell is never taken for a line.
 */
function cutLines(mask: Uint8Array) {
  const span = PATCH - 2 * BAND;
  const outer = (k: number) => k < PATCH * LINE_ZONE || k >= PATCH * (1 - LINE_ZONE);
  const columns: number[] = [];
  const rows: number[] = [];
  for (let k = BAND; k < PATCH - BAND; k++) {
    if (!outer(k)) continue;
    let down = 0;
    let across = 0;
    for (let j = BAND; j < PATCH - BAND; j++) {
      down += mask[j * PATCH + k]!;
      across += mask[k * PATCH + j]!;
    }
    if (down >= LINE_LENGTH * span) columns.push(k);
    if (across >= LINE_LENGTH * span) rows.push(k);
  }
  for (const x of columns) for (let y = 0; y < PATCH; y++) mask[y * PATCH + x] = 0;
  for (const y of rows) for (let x = 0; x < PATCH; x++) mask[y * PATCH + x] = 0;
}

/** The value `q` of the way up `values[at, at + n)`, by sorting a copy. */
function percentile(values: Float32Array, at: number, n: number, q: number): number {
  const sorted = Float32Array.from(values.subarray(at, at + n)).sort();
  return sorted[Math.min(n - 1, Math.floor(q * n))]!;
}
