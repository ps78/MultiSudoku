/**
 * The cells of a folder of pictures, as the digit reader is shown them — for
 * `scripts/train-digits.py` to learn from and to measure with.
 *
 * Each picture is a PGM with a JSON of its truth beside it, as `scripts/make-scan-fixtures.py`
 * writes them (and as it writes the acceptance set, with `--acceptance`). Every cell goes through
 * `readBoard` with no model, which is the pipeline the app runs up to the network; that is the
 * point of doing this in TypeScript rather than again in Python.
 *
 *   node extract-cells.mjs <folder> <out-prefix> [--passes N] [--jitter F] [--find]
 *
 * writes `<out-prefix>.bin`, one record per cell with ink in it — its label, then `INPUT`² bytes —
 * and `<out-prefix>.json`, what each picture contributed and what the cells with no ink were.
 *
 * `--find` reads the cells from where the finder puts the grid rather than from the truth's
 * corners, and says how far off it was: what the acceptance set is measured with. Otherwise the
 * truth's corners are used, each pushed about by up to `--jitter` of the side (default 0.004) — the
 * finder's own error on real photos — so the reader learns cells cut the way the finder cuts them.
 * `--passes` reads each picture that many times, jittered afresh.
 *
 * Bundled with esbuild and run by node; `train-digits.py` does both.
 */
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { INPUT } from '../src/scan/cells';
import { CLUTTER, EMPTY, HANDWRITTEN } from '../src/scan/digits';
import { distance } from '../src/scan/grid';
import type { Point } from '../src/scan/homography';
import { parsePgm } from '../src/scan/pgm';
import { readBoard } from '../src/scan/read';

interface Truth {
  photo: string;
  kind: string;
  corners: [number, number][] | null;
  clues: string;
  entries: string;
  marks?: string;
}

const args = process.argv.slice(2);
const [folder, prefix] = args;
if (!folder || !prefix) {
  console.error('usage: extract-cells <folder> <out-prefix> [--passes N] [--jitter F] [--find]');
  process.exit(2);
}
const option = (name: string, fallback: number) => {
  const at = args.indexOf(name);
  return at >= 0 ? Number(args[at + 1]) : fallback;
};
const passes = option('--passes', 1);
const jitter = option('--jitter', 0.004);
const find = args.includes('--find');

/**
 * What a cell holds: its printed digit, its handwritten one, pencil marks, or nothing. An entry
 * written over pencil marks is the entry — the marks are what the reader has to learn to look past.
 */
function labelOf(truth: Truth, cell: number): number {
  const clue = truth.clues[cell]!;
  if (clue !== '.') return Number(clue);
  const entry = truth.entries[cell]!;
  if (entry !== '.') return HANDWRITTEN + Number(entry);
  if (truth.marks && truth.marks[cell] !== '.') return CLUTTER;
  return EMPTY;
}

// A seeded generator, so that the same folder extracts to the same file.
let seed = 12345;
const random = () => {
  seed = (seed * 1103515245 + 12345) & 0x7fffffff;
  return seed / 0x7fffffff;
};

const names = readdirSync(folder).filter((n) => n.endsWith('.json')).sort();
const records: Uint8Array[] = [];
const index: unknown[] = [];

for (const name of names) {
  const truth = JSON.parse(readFileSync(join(folder, name), 'utf8')) as Truth;
  if (!truth.corners) {
    // Nothing to read; whether the finder agrees is the finder's own test.
    if (find) {
      const image = parsePgm(readFileSync(join(folder, truth.photo)));
      const reading = readBoard(image, null);
      index.push({ name: truth.photo, kind: truth.kind, grid: false, found: reading.cells !== null });
    }
    continue;
  }
  const image = parsePgm(readFileSync(join(folder, truth.photo)));
  const corners: Point[] = truth.corners.map(([x, y]) => ({ x, y }));
  const side = corners.reduce((s, p, k) => s + distance(p, corners[(k + 1) % 4]!), 0) / 4;

  for (let pass = 0; pass < passes; pass++) {
    const given = find
      ? undefined
      : corners.map((p) => ({
          x: p.x + (random() * 2 - 1) * jitter * side,
          y: p.y + (random() * 2 - 1) * jitter * side,
        }));
    const reading = readBoard(image, null, { keep: true, ...(given ? { corners: given } : {}) });
    const entry: Record<string, unknown> = {
      name: truth.photo,
      kind: truth.kind,
      grid: true,
      start: records.length,
      count: 0,
      /** The truth of each cell with no ink in it: what the reader never got to see. */
      blank: [] as number[],
      cellPixels: Math.round(side / 9),
    };
    if (find) {
      entry.found = reading.corners !== null;
      if (reading.corners) {
        entry.cornerError =
          Math.max(...reading.corners.map((p, k) => distance(p, corners[k]!))) / side;
      }
    }
    if (reading.inputs) {
      reading.inputs.forEach((input, cell) => {
        const label = labelOf(truth, cell);
        if (!input) {
          (entry.blank as number[]).push(label);
          return;
        }
        const record = new Uint8Array(1 + INPUT * INPUT);
        record[0] = label;
        for (let i = 0; i < input.length; i++) record[1 + i] = Math.round(input[i]! * 255);
        records.push(record);
        entry.count = (entry.count as number) + 1;
      });
    }
    index.push(entry);
  }
}

const bytes = new Uint8Array(records.length * (1 + INPUT * INPUT));
records.forEach((r, i) => bytes.set(r, i * r.length));
writeFileSync(`${prefix}.bin`, bytes);
writeFileSync(`${prefix}.json`, JSON.stringify({ input: INPUT, cells: records.length, pictures: index }, null, 1));
console.log(`${records.length} cells with ink from ${names.length} pictures → ${prefix}.bin`);
