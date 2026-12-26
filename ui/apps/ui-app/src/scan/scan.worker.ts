import { cutCells, INPUT, PATCH } from './cells';
import { loadModel, type DigitModel, type StoredModel } from './digits';
import weights from './digits.weights.json';
import { findGrid, square } from './grid';
import { homographyFrom } from './homography';
import { grayFromRgba, rectify } from './image';
import { LiveTracker } from './live';
import type { Bench, Detection, LiveFrame, Reading, ScanReply, ScanRequest, StepTimings } from './protocol';
import { classifyCell, FIND_LONG_SIDE, READ_LONG_SIDE, readBoard } from './read';

/**
 * The scan worker: a picture in, where the grid is in it out — or, frame after frame, what the
 * camera's frames agree the paper says. Nothing it is given leaves it except as numbers — the
 * picture is never sent anywhere, which is the scan plan's first principle and the reason this
 * runs here rather than behind an endpoint.
 *
 * A module worker that Vite bundles, unlike the solver's: nothing here needs to be served as a
 * plain file.
 */

/** The parts of a dedicated worker's scope this uses; the app's types are the window's. */
const scope = self as unknown as {
  addEventListener(type: 'message', listener: (event: MessageEvent<ScanRequest>) => void): void;
  postMessage(message: ScanReply, transfer?: Transferable[]): void;
};

/** The flattened grid's side in the debug view: 28 pixels a cell, what the digit reader will want. */
const RECTIFIED = 9 * 28;

/** The last frame's pixels, kept for `bench`. */
let last: { rgba: Uint8ClampedArray; width: number; height: number } | null = null;

scope.addEventListener('message', (event) => {
  const request = event.data;
  try {
    if (request.kind === 'read') {
      const reading = read(request.bitmap, request.debug);
      const transfer: Transferable[] = [];
      if (reading.debug) transfer.push(reading.debug.ink.buffer, reading.debug.patches.buffer, reading.debug.inputs.buffer);
      scope.postMessage({ id: request.id, result: reading }, transfer);
    } else if (request.kind === 'track') {
      scope.postMessage({ id: request.id, result: track(request) });
    } else if (request.kind === 'detect') {
      const detection = detect(request.bitmap, request.longSide, request.debug);
      const transfer: Transferable[] = [];
      if (detection.debug) {
        transfer.push(detection.debug.ink.buffer);
        if (detection.debug.rectified) transfer.push(detection.debug.rectified.buffer);
      }
      scope.postMessage({ id: request.id, result: detection }, transfer);
    } else {
      scope.postMessage({ id: request.id, result: bench(request.runs) });
    }
  } catch (error) {
    scope.postMessage({ id: request.id, error: error instanceof Error ? error.message : String(error) });
  }
});

/** The digit reader, built the first time a still is read. */
let model: DigitModel | null = null;

/**
 * Steps 1 to 4 on a still: the grid, found at 640 on the long side, and its cells read from a
 * frame twice that (`read.ts`).
 */
function read(bitmap: ImageBitmap, debug: boolean): Reading {
  const t = performance.now();
  const { rgba, width, height, scale } = draw(bitmap, READ_LONG_SIDE);
  const gray = grayFromRgba(rgba, width, height);
  const scaled = performance.now() - t;

  model ??= loadModel(weights as StoredModel);
  const reading = readBoard(gray, model, { keep: debug, keepInk: debug });
  const { finding } = reading;

  return {
    frame: { width, height },
    scale,
    corners: reading.corners,
    homography: reading.homography,
    side: reading.side,
    reason: finding.reason,
    cells: reading.cells,
    timings: { scale: scaled, ...reading.timings },
    ...(debug && finding.ink
      ? {
          debug: {
            found: { width: Math.round(width / reading.up), height: Math.round(height / reading.up) },
            ink: finding.ink,
            // empty when there was no grid to cut cells from
            patches: reading.patches ?? new Uint8Array(0),
            patch: PATCH,
            inputs: bytesOf(reading.inputs ?? []),
            input: INPUT,
          },
        }
      : {}),
  };
}

/** Every cell's input as bytes, one after another; zero where nothing was shown. */
function bytesOf(inputs: (Float32Array | null)[]): Uint8Array {
  const area = INPUT * INPUT;
  const out = new Uint8Array(inputs.length * area);
  inputs.forEach((input, cell) => {
    if (input) for (let i = 0; i < area; i++) out[cell * area + i] = Math.round(input[i]! * 255);
  });
  return out;
}

/** What the camera's frames so far agree on: kept between frames, which is why it lives here. */
let tracker: LiveTracker | null = null;

/**
 * One frame of the camera (M5): the grid looked for in it at 640, as M0 measured, and — when it
 * has held still — the cells cut from the same frame drawn at 1280, as a still's are, and put to
 * the tracker's vote. Only the cells that changed are shown to the network (`live.ts`).
 */
function track({ bitmap, reset, findSide, readSide, readCells }: Extract<ScanRequest, { kind: 'track' }>): LiveFrame {
  let t = performance.now();
  const small = draw(bitmap, findSide, false);
  const scaled = performance.now() - t;
  t = performance.now();
  const finding = findGrid(grayFromRgba(small.rgba, small.width, small.height));
  const found = performance.now() - t;

  // Everything the tracker keeps and the page draws is at the scale of a frame drawn at
  // FIND_LONG_SIDE, whatever this one was found at, so that the budget stepping between rungs moves
  // nothing: not the corners the votes are aligned by, nor the overlay.
  const base = frameAt(bitmap, FIND_LONG_SIDE);
  const k = base.width / small.width;
  const corners = finding.corners?.map((p) => ({ x: p.x * k, y: p.y * k })) ?? null;
  const side = finding.side * k;

  model ??= loadModel(weights as StoredModel);
  const reader = model;
  tracker ??= new LiveTracker((input) => classifyCell(input, reader));
  if (reset) tracker.reset();
  const seen = tracker.see(corners, side);

  let cut = 0;
  let classify = 0;
  let classified = 0;
  if (seen.steady && seen.corners && readCells) {
    t = performance.now();
    const large = draw(bitmap, readSide, false);
    const up = large.width / base.width;
    const H = homographyFrom(
      square(side),
      seen.corners.map((p) => ({ x: p.x * up, y: p.y * up })),
    );
    if (H) {
      const cells = cutCells(grayFromRgba(large.rgba, large.width, large.height), H, side);
      cut = performance.now() - t;
      t = performance.now();
      classified = tracker.read(cells.inputs);
      classify = performance.now() - t;
    }
  }
  bitmap.close();

  return {
    frame: { width: base.width, height: base.height },
    scale: base.scale,
    corners: seen.corners,
    steady: seen.steady,
    reset: seen.reset,
    cells: tracker.cells(),
    classified,
    timings: { scale: scaled, find: found, cut, classify },
  };
}

/** The size `draw` would make of the picture at `longSide`, without drawing it. */
function frameAt(bitmap: ImageBitmap, longSide: number) {
  const scale = Math.min(1, longSide / Math.max(bitmap.width, bitmap.height));
  return {
    width: Math.max(1, Math.round(bitmap.width * scale)),
    height: Math.max(1, Math.round(bitmap.height * scale)),
    scale,
  };
}

/**
 * The picture drawn at `longSide` on its long side, never larger than it came, and its pixels. The
 * bitmap is closed unless asked not to be, for a frame that is drawn twice.
 */
function draw(bitmap: ImageBitmap, longSide: number, close = true) {
  const scale = Math.min(1, longSide / Math.max(bitmap.width, bitmap.height));
  const width = Math.max(1, Math.round(bitmap.width * scale));
  const height = Math.max(1, Math.round(bitmap.height * scale));

  const canvas = new OffscreenCanvas(width, height);
  const context = canvas.getContext('2d', { willReadFrequently: true });
  if (!context) throw new Error('This browser cannot draw in a worker.');
  // 'high' is what keeps a hairline rule a line when a 4000-pixel photo is drawn at 640: the
  // default filter samples too few source pixels on a big reduction and a thin line falls between
  // them.
  context.imageSmoothingEnabled = true;
  context.imageSmoothingQuality = 'high';
  context.drawImage(bitmap, 0, 0, width, height);
  if (close) bitmap.close();
  return { rgba: context.getImageData(0, 0, width, height).data, width, height, scale };
}

function detect(bitmap: ImageBitmap, longSide: number, debug: boolean): Detection {
  let t = performance.now();
  const { rgba, width, height, scale } = draw(bitmap, longSide);
  last = { rgba, width, height };
  const scaled = performance.now() - t;

  const { finding, timings } = find(rgba, width, height, debug);
  timings.scale = scaled;
  t = performance.now();

  let rectified: Uint8Array | null = null;
  if (debug && finding.homography) {
    rectified = rectify(finding.gray, finding.homography, finding.side, RECTIFIED).data;
  }

  return {
    frame: { width, height },
    scale,
    corners: finding.corners ? [...finding.corners] : null,
    homography: finding.homography,
    side: finding.side,
    lines: finding.lines,
    outlines: finding.outlines.map((o) => ({ corners: [...o.corners], lines: o.lines })),
    reason: finding.reason,
    timings,
    ...(debug && finding.ink ? { debug: { ink: finding.ink, rectified, rectifiedSize: RECTIFIED } } : {}),
  };
}

function find(rgba: Uint8ClampedArray, width: number, height: number, keepInk: boolean) {
  const start = performance.now();
  const gray = grayFromRgba(rgba, width, height);
  const grayed = performance.now() - start;
  const finding = findGrid(gray, { keepInk });
  const timings: StepTimings = {
    scale: 0,
    gray: grayed,
    ...finding.timings,
    find: performance.now() - start,
  };
  return { finding: { ...finding, gray }, timings };
}

function bench(runs: number): Bench {
  if (!last) throw new Error('There is no frame to time yet.');
  const { rgba, width, height } = last;
  const timings: StepTimings[] = [];
  for (let i = 0; i < runs; i++) timings.push(find(rgba, width, height, false).timings);
  return { frame: { width, height }, runs: timings };
}
