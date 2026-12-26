import { describe, expect, it } from 'vitest';
import { cornerError, toPoints } from './acceptance';
import { loadModel, type StoredModel } from './digits';
import weights from './digits.weights.json';
import { downscale } from './image';
import { parsePgm } from './pgm';
import { clashes, merge } from './judge';
import { cluesOf, entriesOf, readBoard, type BoardReading } from './read';

/**
 * The reader end to end — finding the grid, cutting the cells, the network — against pictures with
 * the truth beside them. Two sets:
 *
 * - **The drawn fixtures** in `fixtures/`, made by `scripts/make-scan-fixtures.py` from a fixed
 *   seed and committed, so they run everywhere.
 * - **The acceptance set**, real photos of newspapers in `Resources/scans/` (git-ignored, so this
 *   machine's alone), as PGM in `Resources/scans/pgm/` — `make-scan-fixtures.py --acceptance`
 *   writes them. Skipped where they are not.
 *
 * The bars are the numbers measured when the reader was trained, a little under them so that noise
 * in a retrain does not fail the suite; a change that makes reading worse than that fails.
 */

// Node's file system, reached without its types: `build` runs `tsc --noEmit` over this directory in
// an image that has none, which is why palette.test.ts reads its files with `?raw` instead. These
// are binary and a folder of them, which `?raw` cannot do.
const fs = (await import(/* @vite-ignore */ ['node', 'fs'].join(':'))) as {
  existsSync(path: string): boolean;
  readdirSync(path: string): string[];
  readFileSync(path: string): Uint8Array;
};

const model = loadModel(weights as StoredModel);
// Relative to the app, which is where vitest runs its tests from.
const FIXTURES = 'src/scan/fixtures/';
const ACCEPTANCE = '../../../Resources/scans/pgm/';

interface Truth {
  photo: string;
  kind: string;
  corners: [number, number][] | null;
  clues: string;
  entries: string;
}

interface Result {
  name: string;
  truth: Truth;
  reading: BoardReading;
}

function readAll(folder: string): Result[] {
  return fs
    .readdirSync(folder)
    .filter((n) => n.endsWith('.json'))
    .sort()
    .map((name) => {
      const truth = JSON.parse(new TextDecoder().decode(fs.readFileSync(folder + name))) as Truth;
      const reading = readBoard(parsePgm(fs.readFileSync(folder + truth.photo)), model);
      return { name, truth, reading };
    });
}

/** Printed digits read as themselves, and cells read as a clue that are not one. */
function score(results: Result[]) {
  let clues = 0;
  let right = 0;
  let false_ = 0;
  let boards = 0;
  for (const { truth, reading } of results) {
    if (!truth.corners || !reading.cells) continue;
    const read = cluesOf(reading.cells);
    if (read === truth.clues) boards++;
    for (let i = 0; i < 81; i++) {
      if (truth.clues[i] !== '.') {
        clues++;
        if (read[i] === truth.clues[i]) right++;
      } else if (read[i] !== '.') {
        false_++;
      }
    }
  }
  return { clues, right, falseClues: false_, boards };
}

/** Handwritten digits read as themselves, and cells read as an entry that are not one. */
function scoreEntries(results: Result[]) {
  let entries = 0;
  let right = 0;
  let false_ = 0;
  for (const { truth, reading } of results) {
    if (!truth.corners || !reading.cells) continue;
    const read = entriesOf(reading.cells);
    for (let i = 0; i < 81; i++) {
      if (truth.entries[i] !== '.') {
        entries++;
        if (read[i] === truth.entries[i]) right++;
      } else if (read[i] !== '.') {
        false_++;
      }
    }
  }
  return { entries, right, falseEntries: false_ };
}

/** The one solution of a 9x9, by plain backtracking — the engine is not in reach of vitest. */
function solve(cells: string): string | null {
  const grid = [...cells].map((c) => (c === '.' ? 0 : Number(c)));
  const fits = (i: number, d: number) => {
    const r = Math.floor(i / 9);
    const c = i % 9;
    for (let k = 0; k < 9; k++) {
      if (grid[r * 9 + k] === d || grid[k * 9 + c] === d) return false;
      const b = (Math.floor(r / 3) * 3 + Math.floor(k / 3)) * 9 + Math.floor(c / 3) * 3 + (k % 3);
      if (grid[b] === d) return false;
    }
    return true;
  };
  const go = (i: number): boolean => {
    if (i === 81) return true;
    if (grid[i]) return go(i + 1);
    for (let d = 1; d <= 9; d++) {
      if (!fits(i, d)) continue;
      grid[i] = d;
      if (go(i + 1)) return true;
    }
    grid[i] = 0;
    return false;
  };
  return go(0) ? grid.join('') : null;
}

/** The entries that are not the answer's: what the scan screen rings as wrong. */
function wrongEntries(clues: string, entries: string): number[] {
  const answer = clashes(clues).length === 0 ? solve(clues) : null;
  if (!answer) return [];
  return [...entries].flatMap((d, i) => (d !== '.' && d !== answer[i] ? [i] : []));
}

describe('downscale', () => {
  it('keeps a flat picture flat, and its long side is the one asked for', () => {
    const image = { width: 300, height: 200, data: new Uint8Array(300 * 200).fill(180) };
    const small = downscale(image, 120);
    expect([small.width, small.height]).toEqual([120, 80]);
    expect(small.data.every((v) => v === 180)).toBe(true);
  });

  it('leaves a picture that is already small enough alone', () => {
    const image = { width: 30, height: 20, data: new Uint8Array(600) };
    expect(downscale(image, 640)).toBe(image);
  });
});

describe('parsePgm', () => {
  it('reads a header with a comment in it', () => {
    const bytes = new Uint8Array([...new TextEncoder().encode('P5\n# drawn\n2 1\n255\n'), 7, 9]);
    expect(parsePgm(bytes)).toEqual({ width: 2, height: 1, data: new Uint8Array([7, 9]) });
  });
});

describe('the drawn fixtures', () => {
  const results = readAll(FIXTURES);

  it('finds every grid but the two it is known to miss, within a fiftieth of its side', () => {
    for (const { name, truth, reading } of results) {
      if (MISSED_FIXTURES.includes(name)) continue;
      expect(reading.corners, name).not.toBeNull();
      expect(cornerError(reading.corners!, toPoints(truth.corners!)), name).toBeLessThan(0.02);
    }
  });

  it('reads a puzzle with nothing written in it exactly', () => {
    const clean = results.filter((r) => r.truth.kind === 'empty');
    expect(score(clean).boards).toBe(clean.length);
  });

  it('reads the printed digits as well as when the reader was trained', () => {
    const { clues, right, falseClues } = score(results);
    expect(right / clues).toBeGreaterThanOrEqual(FIXTURE_BAR.clues);
    expect(falseClues).toBeLessThanOrEqual(FIXTURE_BAR.falseClues);
  });

  it('reads the handwriting as well as when the reader was trained', () => {
    const { entries, right, falseEntries } = scoreEntries(results);
    expect(right / entries).toBeGreaterThanOrEqual(FIXTURE_BAR.entries);
    expect(falseEntries).toBeLessThanOrEqual(FIXTURE_BAR.falseEntries);
  });
});

describe.runIf(fs.existsSync(ACCEPTANCE))('the acceptance set', () => {
  const results = fs.existsSync(ACCEPTANCE) ? readAll(ACCEPTANCE) : [];

  it('finds the grids that are there and nothing where there are none', () => {
    const grids = results.filter((r) => r.truth.corners);
    const found = grids.filter((r) => r.reading.corners && cornerError(r.reading.corners, toPoints(r.truth.corners!)) < 0.02);
    // completed004 is a curled page no single homography fits: the known miss of M0.
    expect(found.length).toBeGreaterThanOrEqual(grids.length - 1);
    for (const r of results.filter((r) => !r.truth.corners)) expect(r.reading.corners, r.name).toBeNull();
  });

  it('reads the printed digits as well as when the reader was trained', () => {
    const { clues, right, falseClues } = score(results);
    expect(right / clues).toBeGreaterThanOrEqual(ACCEPTANCE_BAR.clues);
    expect(falseClues).toBeLessThanOrEqual(ACCEPTANCE_BAR.falseClues);
  });

  it('reads whole puzzles that are not yet full of handwriting', () => {
    const unfinished = results.filter((r) => r.truth.kind === 'empty' || r.truth.kind === 'partial');
    expect(score(unfinished).boards).toBeGreaterThanOrEqual(ACCEPTANCE_BAR.unfinishedBoards);
  });

  it('reads the handwriting as well as when the reader was trained', () => {
    const { entries, right, falseEntries } = scoreEntries(results);
    expect(right / entries).toBeGreaterThanOrEqual(ACCEPTANCE_BAR.entries);
    expect(falseEntries).toBeLessThanOrEqual(ACCEPTANCE_BAR.falseEntries);
  });

  it('calls out every wrong entry the paper really has, and no more misreads than when trained', () => {
    let boards = 0;
    let missed = 0;
    let misread = 0;
    for (const { truth, reading } of results) {
      if (!truth.corners || !reading.cells || truth.kind === 'empty') continue;
      const clues = cluesOf(reading.cells);
      if (clues !== truth.clues) continue;
      boards++;
      const called = new Set(wrongEntries(clues, entriesOf(reading.cells)));
      const real = new Set(wrongEntries(truth.clues, truth.entries));
      for (const cell of real) if (!called.has(cell)) missed++;
      for (const cell of called) if (!real.has(cell)) misread++;
    }
    expect(boards).toBeGreaterThanOrEqual(ACCEPTANCE_BAR.judgedBoards);
    expect(missed).toBe(0);
    expect(misread).toBeLessThanOrEqual(ACCEPTANCE_BAR.misreadAsWrong);
  });
});

describe('the board a solve on paper comes to', () => {
  it('rings nothing on a board written right, and every wrong entry on one that is not', () => {
    const clues = '53..7....6..195....98....6.8...6...34..8.3..17...2...6.6....28....419..5....8..79';
    expect(wrongEntries(clues, '..4' + '.'.repeat(78))).toEqual([]);
    expect(wrongEntries(clues, '..9' + '.'.repeat(78))).toEqual([2]);
    expect(merge(clues, '..4' + '.'.repeat(78)).slice(0, 3)).toBe('534');
  });
});

/**
 * Drawn fixtures the finder (M0) does not find, kept rather than drawn again with a kinder seed:
 * 0001 is a faint grid at webcam size under heavy handwriting, whose lines score barely above the
 * space between them, and 0004 has a handwritten 4 across its bottom border, which bends the
 * outline. Neither shape is in the acceptance set yet. Finding one is a change to `grid.ts`, and
 * this list is where it shows.
 */
const MISSED_FIXTURES = ['0001.json', '0004.json'];

/**
 * What the reader must keep scoring. Measured at training (docs/ar-plan.md, M1), with a little room.
 *
 * Drawn: 119 of 123 printed digits on the four boards the finder finds, and 11 handwritten digits
 * taken for clues — all on the two completed boards, whose handwriting the drawing makes harder
 * than the newspapers' (and four of whose printed 5s, in one font, were read as handwriting).
 *
 * Real, at M1: 358 of 359 printed digits; 9 handwritten ones taken for clues, 8 of them on completed
 * boards; and 5 of the 6 puzzles with little or no handwriting read exactly.
 *
 * Real, at M3 (twenty classes, trained on EMNIST and on European hands drawn as strokes): 358 of
 * 359 printed digits and 6 cells taken for clues that are not; **249 of 284 handwritten digits**,
 * and 3 cells read as an entry that have none. The six boards whose clues read clean have no wrong
 * entry on the paper and 19 misread ones called wrong between them — many still at full
 * confidence, mostly one writer's Z-topped 3 and hooked 7 — and nothing truly wrong is missed. The
 * scan screen words a wrong entry as "wrong, or misread" for exactly this reason. The drawn
 * fixtures: 122 of 123 printed, 82 of 95 handwritten, 8 cells taken for clues.
 *
 * Before EMNIST the handwriting was 235 of 284, from twenty handwriting fonts alone.
 */
const FIXTURE_BAR = { clues: 0.95, falseClues: 11, entries: 0.8, falseEntries: 3 };
const ACCEPTANCE_BAR = {
  clues: 0.99,
  falseClues: 12,
  unfinishedBoards: 5,
  entries: 0.85,
  falseEntries: 5,
  judgedBoards: 6,
  misreadAsWrong: 22,
};
