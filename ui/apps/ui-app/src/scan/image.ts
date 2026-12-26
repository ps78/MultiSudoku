/**
 * Greyscale frames and the binary picture of the ink on them.
 *
 * Everything here is a loop over a typed array, and every index in those loops is bounded by the
 * loop itself — which is what each `!` says to a compiler that cannot see it.
 */

/** One byte per pixel, row by row. Dark is low. */
export interface Gray {
  readonly width: number;
  readonly height: number;
  readonly data: Uint8Array;
}

/**
 * Luma from an RGBA buffer, as a canvas's `getImageData` hands it over.
 *
 * Rec. 601 weights in fixed point. Colour carries nothing the reader wants — a blue rule and a
 * black one are both lines — so one channel is all that goes further.
 */
export function grayFromRgba(rgba: Uint8ClampedArray | Uint8Array, width: number, height: number): Gray {
  const data = new Uint8Array(width * height);
  for (let i = 0, j = 0; i < data.length; i++, j += 4) {
    data[i] = (77 * rgba[j]! + 150 * rgba[j + 1]! + 29 * rgba[j + 2]!) >> 8;
  }
  return { width, height, data };
}

export interface ThresholdOptions {
  /** The side of the neighbourhood a pixel is compared with, in pixels. Default: a sixteenth of the longer side. */
  window?: number;
  /** How much darker than the paper around it a pixel must be, as a fraction of it. Default 0.15. */
  contrast?: number;
  /**
   * And by at least this many levels, so that grain in a deep shadow is not ink. Default 8, or
   * `GRAIN` times the frame's own grain where that is more (`grainOf`).
   */
  floor?: number;
}

/** How many times the frame's grain a pixel must stand below the paper to be ink. */
const GRAIN = 2.5;

/**
 * The frame's sensor grain, as a standard deviation in levels: from the median difference between
 * horizontal neighbours, which on paper is noise alone and which edges — a minority of pixels —
 * barely move. In good light it is a level or two; a phone in a dim room turns its gain up and it
 * comes to five and more, which is as much as the gap between paper and ink.
 */
export function grainOf(image: Gray): number {
  const { width: w, height: h, data } = image;
  const counts = new Uint32Array(256);
  let total = 0;
  // Every other row is plenty.
  for (let y = 0; y < h; y += 2) {
    const at = y * w;
    for (let x = 1; x < w; x++) {
      counts[Math.abs(data[at + x]! - data[at + x - 1]!)]!++;
      total++;
    }
  }
  let seen = 0;
  for (let d = 0; d < 256; d++) {
    seen += counts[d]!;
    // Half-way into the bin: a median of integer differences is coarse at one or two levels.
    if (seen * 2 >= total) return (1.4826 * Math.max(0.5, d - 0.5 + (total / 2 - (seen - counts[d]!)) / counts[d]!)) / Math.SQRT2;
  }
  return 0;
}

/**
 * Which pixels are ink: 1 where a pixel is clearly darker than the paper around it.
 *
 * An adaptive threshold, after Bradley and Roth. A single global threshold is useless on a photo — a
 * shadow across half the page is darker than the ink in the other half — while comparing each
 * pixel with its surroundings asks the question print actually answers: is this darker than the
 * paper next to it.
 *
 * **The paper, not the mean.** Bradley and Roth compare a pixel with the mean of its neighbourhood,
 * and that is what this did first. In a grid full of heavy handwriting the digits drag the mean down
 * until a printed hairline — a single faint pixel in a camera frame drawn down to 640 — is no
 * darker than the "average" around it, and the grid's thin lines broke into pieces the line check
 * could not find. So each block's level is its brightest pixel, which wherever a block holds any
 * paper is the paper, and a pixel's threshold is a fraction below the mean of those levels over
 * the blocks around it. A correction-tape patch whiter than the paper raises it a little, over a
 * few blocks of the twenty-five.
 *
 * Worked out per block rather than per pixel: the frame is cut into blocks a fifth of the window
 * wide, each block's threshold is worked out once from the five-by-five blocks around it, and a
 * pixel is compared with its block's — one read and one comparison per pixel. The window is about a
 * cell wide at the frame sizes the scanner works at, which is wide enough that the inside of a thick
 * printed digit still has paper in its neighbourhood.
 */
export function adaptiveThreshold(image: Gray, options: ThresholdOptions = {}): Uint8Array {
  const { width: w, height: h, data } = image;
  const window = Math.max(10, options.window ?? Math.max(w, h) / 16);
  const block = Math.max(2, Math.round(window / 5));
  const keep = 1 - (options.contrast ?? 0.15);
  const floor = options.floor ?? Math.max(8, GRAIN * grainOf(image));

  const bw = Math.ceil(w / block);
  const bh = Math.ceil(h / block);

  // The block each column falls in, so that no loop over pixels divides.
  const column = new Int32Array(w);
  for (let x = 0; x < w; x++) column[x] = (x / block) | 0;

  // Each block's brightest pixel: where there is any paper in a block, that is the paper. Taken
  // over the means of two by two pixels rather than over single ones, because the brightest of a
  // block of grainy paper is a speck of grain above it, and every pixel of paper is then "darker
  // than the paper". A mean of four halves the grain and still finds paper between hairlines.
  const brightest = new Uint8Array(bw * bh);
  for (let y = 0; y < h; y++) {
    const row = ((y / block) | 0) * bw;
    const at = y * w;
    const below = y + 1 < h ? at + w : at;
    for (let x = 0; x < w; x++) {
      const right = x + 1 < w ? 1 : 0;
      const mean = (data[at + x]! + data[at + x + right]! + data[below + x]! + data[below + x + right]! + 2) >> 2;
      const b = row + column[x]!;
      if (mean > brightest[b]!) brightest[b] = mean;
    }
  }

  // Each block's threshold, from the paper in the blocks within two of it: a pixel darker than it
  // is ink.
  const limits = new Uint8Array(bw * bh);
  for (let by = 0; by < bh; by++) {
    for (let bx = 0; bx < bw; bx++) {
      let sum = 0;
      let count = 0;
      for (let ny = Math.max(0, by - 2); ny <= Math.min(bh - 1, by + 2); ny++) {
        for (let nx = Math.max(0, bx - 2); nx <= Math.min(bw - 1, bx + 2); nx++) {
          sum += brightest[ny * bw + nx]!;
          count++;
        }
      }
      const paper = sum / count;
      // p < limit for an integer p is p < ceil(the real bound).
      limits[by * bw + bx] = Math.max(0, Math.ceil(Math.min(paper * keep, paper - floor + 1)));
    }
  }

  const ink = new Uint8Array(w * h);
  for (let y = 0; y < h; y++) {
    const row = ((y / block) | 0) * bw;
    const at = y * w;
    for (let x = 0; x < w; x++) {
      if (data[at + x]! < limits[row + column[x]!]!) ink[at + x] = 1;
    }
  }
  return ink;
}

/**
 * The part of `image` seen through `H`, as a `size`×`size` square: `H` takes a point of the
 * square, in units of `side`, to the frame. Bilinear, and white outside the frame.
 *
 * Only for looking at — the debug view's flattened grid, and what step 3 will cut cells out of.
 */
export function rectify(
  image: Gray,
  H: readonly number[],
  side: number,
  size: number,
): Gray {
  const { width: w, height: h, data } = image;
  const out = new Uint8Array(size * size);
  const k = side / size;
  for (let v = 0; v < size; v++) {
    for (let u = 0; u < size; u++) {
      const su = (u + 0.5) * k;
      const sv = (v + 0.5) * k;
      const z = H[6]! * su + H[7]! * sv + H[8]!;
      const x = (H[0]! * su + H[1]! * sv + H[2]!) / z - 0.5;
      const y = (H[3]! * su + H[4]! * sv + H[5]!) / z - 0.5;
      const x0 = Math.floor(x);
      const y0 = Math.floor(y);
      if (x0 < 0 || y0 < 0 || x0 + 1 >= w || y0 + 1 >= h) {
        out[v * size + u] = 255;
        continue;
      }
      const fx = x - x0;
      const fy = y - y0;
      const i = y0 * w + x0;
      const top = data[i]! + (data[i + 1]! - data[i]!) * fx;
      const bottom = data[i + w]! + (data[i + w + 1]! - data[i + w]!) * fx;
      out[v * size + u] = Math.round(top + (bottom - top) * fy);
    }
  }
  return { width: size, height: size, data: out };
}

/**
 * `image` drawn down so that its longer side is `longSide`; the image itself when it is already
 * that small.
 *
 * Each pixel is a weighted mean of the source pixels within one destination pixel of its centre,
 * the weight falling off linearly — a tent, the filter Pillow calls bilinear. A plain area average
 * was tried first and is too soft: on one photo of the acceptance set the grid's hairlines faded
 * into the paper and the grid was not found, where the tent, Lanczos and the browser's own
 * high-quality filter all found it.
 *
 * It is how the reader gets the frame the grid is found in from the larger one its cells are read
 * from, in the worker and in the tests alike, so both find the same grid in the same pixels.
 */
export function downscale(image: Gray, longSide: number): Gray {
  const { width: w, height: h, data } = image;
  const k = longSide / Math.max(w, h);
  if (k >= 1) return image;
  const W = Math.max(1, Math.round(w * k));
  const H = Math.max(1, Math.round(h * k));

  const across = new Float32Array(W * h);
  resample(w, W, (from, to, weight) => {
    for (let y = 0; y < h; y++) across[y * W + to] = across[y * W + to]! + data[y * w + from]! * weight;
  });

  const out = new Float32Array(W * H);
  resample(h, H, (from, to, weight) => {
    for (let x = 0; x < W; x++) out[to * W + x] = out[to * W + x]! + across[from * W + x]! * weight;
  });

  const bytes = new Uint8Array(W * H);
  for (let i = 0; i < bytes.length; i++) bytes[i] = Math.round(out[i]!);
  return { width: W, height: H, data: bytes };
}

/**
 * The weights of a tent filter from `n` source pixels to `m` < `n`: calls `add` once for each pair
 * of a source pixel and a destination pixel it contributes to, with its share of that pixel.
 */
function resample(n: number, m: number, add: (from: number, to: number, weight: number) => void) {
  const span = n / m;
  const weights: number[] = [];
  for (let to = 0; to < m; to++) {
    const centre = (to + 0.5) * span;
    const first = Math.max(0, Math.floor(centre - span));
    const last = Math.min(n - 1, Math.ceil(centre + span));
    weights.length = 0;
    let sum = 0;
    for (let from = first; from <= last; from++) {
      const weight = Math.max(0, 1 - Math.abs(from + 0.5 - centre) / span);
      weights.push(weight);
      sum += weight;
    }
    for (let from = first; from <= last; from++) {
      const weight = weights[from - first]!;
      if (weight > 0) add(from, to, weight / sum);
    }
  }
}
