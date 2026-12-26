import { describe, expect, it } from 'vitest';
import { cutCells } from './cells';
import { CLUTTER, EMPTY, HANDWRITTEN, loadModel, type StoredModel } from './digits';
import weights from './digits.weights.json';
import { square } from './grid';
import { homographyFrom, type Point } from './homography';
import {
  AGREE,
  align,
  BUDGET_SAMPLES,
  changed,
  CornerSmoother,
  EFFORTS,
  FAST_MS,
  Follower,
  FrameBudget,
  LiveTracker,
  LOST_FRAMES,
  OneEuro,
  settle,
  SLOW_MS,
  STEADY_FRAMES,
  WINDOW,
} from './live';
import { parsePgm } from './pgm';
import { classifyCell, readBoard, type CellReading } from './read';

// Node's file system, reached without its types, as in read.test.ts.
const fs = (await import(/* @vite-ignore */ ['node', 'fs'].join(':'))) as {
  readFileSync(path: string): Uint8Array;
};

const SIDE = 400;
const GRID: Point[] = [
  { x: 100, y: 50 },
  { x: 500, y: 60 },
  { x: 490, y: 450 },
  { x: 95, y: 440 },
];

/** An input with ink in a block at (x, y), `size` across: a stand-in for a digit. */
function ink(x: number, y: number, size = 8): Float32Array {
  const input = new Float32Array(28 * 28);
  for (let j = y; j < y + size; j++) for (let i = x; i < x + size; i++) input[j * 28 + i] = 1;
  return input;
}

/** A classifier that says what it is told per input, and counts how often it is asked. */
function scripted() {
  const answers = new Map<Float32Array, CellReading>();
  let asked = 0;
  return {
    answers,
    get asked() {
      return asked;
    },
    classify: (input: Float32Array) => {
      asked++;
      return answers.get(input) ?? { klass: CLUTTER, confidence: 0.4 };
    },
  };
}

/** A board of empty cells but for the ones given. */
function board(given: Record<number, Float32Array>): (Float32Array | null)[] {
  return Array.from({ length: 81 }, (_, i) => given[i] ?? null);
}

/** Holds `tracker` steady on the grid for as many frames as it takes to read. */
function steady(tracker: LiveTracker) {
  for (let k = 0; k < STEADY_FRAMES; k++) tracker.see(GRID, SIDE);
  expect(tracker.see(GRID, SIDE).steady).toBe(true);
}

describe('settle', () => {
  it('is undecided until enough votes agree, and a doubt while it is', () => {
    const five = { klass: 5, confidence: 0.99 };
    expect(settle([five, five])).toMatchObject({ klass: 5, decided: false });
    expect(settle([five, five]).confidence).toBeLessThanOrEqual(0.5);
    const agreed = settle(Array.from({ length: AGREE }, () => five));
    expect(agreed).toMatchObject({ klass: 5, decided: true });
    expect(agreed.confidence).toBeCloseTo(0.99);
  });

  it('takes the class most votes name, and between equals the latest', () => {
    const a = { klass: 3, confidence: 0.9 };
    const b = { klass: HANDWRITTEN + 3, confidence: 0.9 };
    expect(settle([a, b, a, b, a]).klass).toBe(3);
    expect(settle([a, b, a, b]).klass).toBe(HANDWRITTEN + 3);
  });
});

describe('changed', () => {
  it('says nothing of a shake, and something of a new stroke', () => {
    const digit = ink(10, 10);
    expect(changed(digit, ink(10, 10))).toBe(false);
    expect(changed(digit, ink(11, 10))).toBe(false);
    expect(changed(digit, ink(18, 18))).toBe(true);
    expect(changed(digit, ink(10, 10, 14))).toBe(true);
    expect(changed(null, digit)).toBe(true);
    expect(changed(digit, null)).toBe(true);
    expect(changed(null, null)).toBe(false);
  });
});

describe('align', () => {
  it('keeps the corners in the order they had when the phone turns past 45°', () => {
    const turned = [GRID[1]!, GRID[2]!, GRID[3]!, GRID[0]!];
    expect(align(GRID, turned)).toEqual(GRID);
    expect(align(GRID, GRID)).toEqual(GRID);
  });
});

describe('LiveTracker', () => {
  it('reads only once the grid has held still', () => {
    const tracker = new LiveTracker(scripted().classify);
    expect(tracker.see(GRID, SIDE).steady).toBe(false);
    const moved = GRID.map((p) => ({ x: p.x + 40, y: p.y }));
    expect(tracker.see(moved, SIDE).steady).toBe(false);
    for (let k = 1; k < STEADY_FRAMES; k++) expect(tracker.see(moved, SIDE).steady).toBe(false);
    expect(tracker.see(moved, SIDE).steady).toBe(true);
    expect(tracker.cells()).toBeNull();
  });

  it('shows the network only the cells that changed', () => {
    const reader = scripted();
    const seven = ink(10, 10);
    reader.answers.set(seven, { klass: 7, confidence: 0.98 });
    const tracker = new LiveTracker(reader.classify);
    steady(tracker);

    for (let frame = 0; frame < AGREE; frame++) tracker.read(board({ 4: seven }));
    expect(tracker.cells()![4]).toMatchObject({ klass: 7, decided: true });
    expect(tracker.cells()![0]).toMatchObject({ klass: EMPTY, decided: true });
    const before = reader.asked;

    // the same digit, a pixel along: it votes again with what it said
    expect(tracker.read(board({ 4: ink(11, 10) }))).toBe(0);
    expect(reader.asked).toBe(before);
  });

  it('is not flipped by one frame of reflection', () => {
    const reader = scripted();
    const seven = ink(10, 10);
    const glare = ink(2, 2, 20);
    reader.answers.set(seven, { klass: 7, confidence: 0.98 });
    reader.answers.set(glare, { klass: 1, confidence: 0.95 });
    const tracker = new LiveTracker(reader.classify);
    steady(tracker);

    for (let frame = 0; frame < WINDOW; frame++) tracker.read(board({ 4: seven }));
    tracker.read(board({ 4: glare }));
    expect(tracker.cells()![4]).toMatchObject({ klass: 7, decided: true });
    tracker.read(board({ 4: seven }));
    expect(tracker.cells()![4]).toMatchObject({ klass: 7, decided: true });
  });

  it('takes a digit written while the camera watches, after a few frames', () => {
    const reader = scripted();
    const written = ink(8, 8, 12);
    reader.answers.set(written, { klass: HANDWRITTEN + 4, confidence: 0.93 });
    const tracker = new LiveTracker(reader.classify);
    steady(tracker);

    for (let frame = 0; frame < WINDOW; frame++) tracker.read(board({}));
    expect(tracker.cells()![30]).toMatchObject({ klass: EMPTY, decided: true });

    const frames: number[] = [];
    for (let frame = 0; frame < WINDOW; frame++) {
      tracker.read(board({ 30: written }));
      frames.push(tracker.cells()![30]!.klass);
    }
    // outvoted by the empty frames at first, then taken
    expect(frames[0]).toBe(EMPTY);
    expect(frames.at(-1)).toBe(HANDWRITTEN + 4);
    expect(frames.indexOf(HANDWRITTEN + 4)).toBe(AGREE - 1);
    expect(tracker.cells()![30]!.decided).toBe(true);
  });

  it('forgets everything once the grid has been gone a while, and not before', () => {
    const tracker = new LiveTracker(scripted().classify);
    steady(tracker);
    tracker.read(board({}));
    for (let k = 1; k < LOST_FRAMES; k++) expect(tracker.see(null, SIDE).reset).toBe(false);
    expect(tracker.cells()).not.toBeNull();
    expect(tracker.see(null, SIDE).reset).toBe(true);
    expect(tracker.cells()).toBeNull();
    // and says so once, not on every frame after
    expect(tracker.see(null, SIDE).reset).toBe(false);
  });
});

describe('OneEuro', () => {
  it('smooths a value that holds still, and follows one that moves', () => {
    const filter = new OneEuro();
    let out = 0;
    for (let k = 0; k < 30; k++) out = filter.filter(100 + (k % 2 ? 2 : -2), k * 33);
    expect(Math.abs(out - 100)).toBeLessThan(1);

    const moving = new OneEuro();
    for (let k = 0; k < 30; k++) out = moving.filter(k * 20, k * 33);
    // 580 is where it is; a filter that lagged by a frame would be 20 behind
    expect(580 - out).toBeLessThan(20);
  });

  it('smooths four corners at once', () => {
    const smoother = new CornerSmoother();
    const first = smoother.smooth(GRID, 0);
    expect(first).toEqual(GRID);
    const next = smoother.smooth(GRID.map((p) => ({ x: p.x + 1, y: p.y })), 33);
    expect(next[0]!.x).toBeGreaterThan(GRID[0]!.x);
    expect(next[0]!.x).toBeLessThan(GRID[0]!.x + 1);
  });
});

describe('Follower', () => {
  it('holds the drawing where the paper was, then fades it, then lets it go', () => {
    const follower = new Follower(500, 400);
    expect(follower.next(GRID, 0)).toMatchObject({ corners: GRID, lost: false });
    expect(follower.next(null, 300)).toMatchObject({ corners: GRID, lost: false });
    expect(follower.next(null, 600)).toMatchObject({ corners: GRID, lost: true });
    expect(follower.next(null, 900)).toMatchObject({ corners: GRID, lost: true });
    expect(follower.next(null, 1100)).toMatchObject({ corners: null, lost: false });
  });

  it('still fades on a device so slow that one frame spans the hold and the fade', () => {
    const follower = new Follower(500, 400);
    follower.next(GRID, 0);
    expect(follower.next(null, 1500).lost).toBe(true);
    expect(follower.next(null, 3000).corners).toBeNull();
  });

  it('picks the paper up again where it is found', () => {
    const follower = new Follower(500, 400);
    follower.next(GRID, 0);
    follower.next(null, 600);
    expect(follower.next(GRID, 650)).toMatchObject({ lost: false });
  });
});

describe('FrameBudget', () => {
  const feed = (budget: FrameBudget, cost: number, times = BUDGET_SAMPLES) => {
    for (let i = 0; i < times; i++) budget.record(cost);
  };

  it('starts at the dearest rung and stays there while frames are quick', () => {
    const budget = new FrameBudget();
    feed(budget, 90, 5 * BUDGET_SAMPLES);
    expect(budget.level).toBe(0);
    expect(budget.effort()).toEqual(EFFORTS[0]);
    expect(budget.rest()).toBe(0);
  });

  it('steps down a rung for every set of slow frames, and no further than the last', () => {
    const budget = new FrameBudget();
    feed(budget, SLOW_MS + 50);
    expect(budget.level).toBe(1);
    feed(budget, SLOW_MS + 50, 10 * BUDGET_SAMPLES);
    expect(budget.level).toBe(EFFORTS.length - 1);
  });

  it('decides on the median, so one slow frame among quick ones moves nothing', () => {
    const budget = new FrameBudget();
    feed(budget, 80, BUDGET_SAMPLES - 1);
    budget.record(2000);
    expect(budget.level).toBe(0);
  });

  it('steps back up once frames are quick again, but not on frames merely under the slow mark', () => {
    const budget = new FrameBudget();
    feed(budget, SLOW_MS + 50, 2 * BUDGET_SAMPLES);
    expect(budget.level).toBe(2);
    feed(budget, (SLOW_MS + FAST_MS) / 2, 3 * BUDGET_SAMPLES);
    expect(budget.level).toBe(2);
    feed(budget, FAST_MS - 10);
    expect(budget.level).toBe(1);
  });

  it('rests between frames only on the last rung, and only while it is still slow', () => {
    const budget = new FrameBudget();
    feed(budget, 400, (EFFORTS.length - 1) * BUDGET_SAMPLES);
    expect(budget.rest()).toBe(0);
    feed(budget, 400);
    expect(budget.rest()).toBe(200);
    feed(budget, 100);
    expect(budget.rest()).toBe(0);
  });

  it('lets one frame in readEvery read the cells', () => {
    const budget = new FrameBudget();
    expect([1, 2, 3, 4].map(() => budget.readThisFrame())).toEqual([true, true, true, true]);
    feed(budget, SLOW_MS + 50, 2 * BUDGET_SAMPLES);
    const reads = Array.from({ length: 6 }, () => budget.readThisFrame()).filter(Boolean).length;
    expect(reads).toBe(3);
  });
});

describe('a drawn puzzle, read frame by frame', () => {
  it('comes to what a still read of it says', () => {
    const model = loadModel(weights as StoredModel);
    const image = parsePgm(fs.readFileSync('src/scan/fixtures/0000.pgm'));
    const still = readBoard(image, model);
    expect(still.cells).not.toBeNull();
    const corners = still.finding.corners!;
    const side = still.finding.side;

    let asked = 0;
    const tracker = new LiveTracker((input) => {
      asked++;
      return classifyCell(input, model);
    });
    const perFrame: number[] = [];
    // A hand-held camera: the corners wobble by under a pixel from frame to frame.
    for (let frame = 0; frame < 8; frame++) {
      const wobble = corners.map((p, k) => ({ x: p.x + Math.sin(frame + k) * 0.6, y: p.y + Math.cos(frame * 2 + k) * 0.6 }));
      const seen = tracker.see(wobble, side);
      if (!seen.steady) continue;
      const H = homographyFrom(square(side), seen.corners!.map((p) => ({ x: p.x * still.up, y: p.y * still.up })))!;
      const before = asked;
      tracker.read(cutCells(image, H, side).inputs);
      perFrame.push(asked - before);
    }

    const cells = tracker.cells()!;
    expect(cells.every((cell) => cell.decided)).toBe(true);
    const agree = cells.filter((cell, i) => cell.klass === still.cells![i]!.klass).length;
    expect(agree).toBeGreaterThanOrEqual(80);
    // once settled, a frame asks the network about next to nothing
    expect(perFrame.at(-1)!).toBeLessThanOrEqual(3);
    expect(perFrame[0]!).toBeGreaterThan(perFrame.at(-1)!);
  });
});
