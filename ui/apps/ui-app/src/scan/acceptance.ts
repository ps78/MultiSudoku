import { distance } from './grid';
import type { Point } from './homography';

/**
 * The acceptance set: real photographs of real puzzles, each with what is actually on the paper
 * typed in beside it. It is the bar every milestone of the scan plan is measured against — a
 * threshold or a model that does better on drawn fixtures and worse on these is worse.
 *
 * The photos live in `Resources/scans/`, one `<name>.jpg` and one `<name>.json` each, and are
 * reached through the dev server (`/__scans`, see `scan-set.mjs` beside the vite config) — there is
 * no route to them on a deployment, and the lab says so rather than offering a button that fails.
 */

export type Kind = 'empty' | 'partial' | 'completed' | 'no-grid';

/** What is on the paper in one photo. Cell strings are 81 characters, row by row, `.` for nothing. */
export interface Truth {
  photo: string;
  /** What took it: "Pixel 8", "iPhone 17", "laptop webcam". */
  device: string;
  kind: Kind;
  /**
   * The grid's corners in the photo's own pixels, TL TR BR BL, on the outer edge of the border; null
   * when there is no 9x9 in the picture to find.
   */
  corners: [number, number][] | null;
  /** The printed digits. */
  clues: string;
  /** The handwritten ones, pen or pencil. */
  entries: string;
  /** Whether small candidate digits are written in any cell. */
  pencilMarks: boolean;
  notes: string;
}

export interface SetEntry {
  name: string;
  photo: string;
  truth: Truth | null;
}

const BASE = '/__scans';

export const EMPTY_CELLS = '.'.repeat(81);

export function blankTruth(photo: string, device: string): Truth {
  return {
    photo,
    device,
    kind: 'empty',
    corners: null,
    clues: EMPTY_CELLS,
    entries: EMPTY_CELLS,
    pencilMarks: false,
    notes: '',
  };
}

/**
 * Cells as typed — with spaces, line breaks, `0` or `.` for an empty cell — as the 81-character
 * form, or null when it is not 81 cells of digits.
 */
export function normaliseCells(typed: string): string | null {
  const cells = typed.replace(/\s+/g, '').replace(/0/g, '.');
  return /^[1-9.]{81}$/.test(cells) ? cells : null;
}

/** Where two cell strings both have a digit — a clue and an entry in one cell cannot both be true. */
export function clashes(clues: string, entries: string): number[] {
  const out: number[] = [];
  for (let i = 0; i < 81; i++) if (clues[i] !== '.' && entries[i] !== '.') out.push(i);
  return out;
}

/**
 * How far found corners are from the true ones: the worst of the four, as a fraction of the true
 * grid's mean side. Scale-free, so a frame of any size and a photo of any size compare.
 */
export function cornerError(found: readonly Point[], truth: readonly Point[]): number {
  const side = truth.reduce((s, p, k) => s + distance(p, truth[(k + 1) % 4]!), 0) / 4;
  return Math.max(...found.map((p, k) => distance(p, truth[k]!))) / side;
}

/**
 * The worst corner a finding may be off by and still count as the grid: a fiftieth of the side,
 * which is under a fifth of a cell — near enough that every cell cut from it is the right cell.
 */
export const CORNER_TOLERANCE = 0.02;

export interface Summary {
  count: number;
  median: number;
  p95: number;
  max: number;
}

export function summarise(values: readonly number[]): Summary {
  if (values.length === 0) return { count: 0, median: 0, p95: 0, max: 0 };
  const sorted = [...values].sort((a, b) => a - b);
  const at = (q: number) => sorted[Math.min(sorted.length - 1, Math.floor(q * sorted.length))]!;
  return { count: sorted.length, median: at(0.5), p95: at(0.95), max: sorted[sorted.length - 1]! };
}

export function toPoints(corners: readonly (readonly [number, number])[]): Point[] {
  return corners.map(([x, y]) => ({ x, y }));
}

export function fromPoints(points: readonly Point[]): [number, number][] {
  return points.map((p) => [Math.round(p.x * 10) / 10, Math.round(p.y * 10) / 10]);
}

/** The set, or null when nothing serves it — any host but the dev server. */
export async function listSet(): Promise<SetEntry[] | null> {
  try {
    const response = await fetch(BASE, { cache: 'no-store' });
    if (!response.ok || !response.headers.get('content-type')?.includes('application/json')) return null;
    return (await response.json()) as SetEntry[];
  } catch {
    return null;
  }
}

export function photoUrl(photo: string): string {
  return `${BASE}/${encodeURIComponent(photo)}`;
}

/** Stores a photo under `name`. Refused when that name is taken: a photo is never replaced. */
export async function savePhoto(name: string, photo: Blob): Promise<void> {
  await put(`${name}.jpg`, photo, 'image/jpeg');
}

/** Stores, or replaces, what is on the paper in photo `name`. */
export async function saveTruth(name: string, truth: Truth): Promise<void> {
  await put(`${name}.json`, JSON.stringify(truth, null, 2) + '\n', 'application/json');
}

async function put(file: string, body: Blob | string, type: string) {
  const response = await fetch(`${BASE}/${encodeURIComponent(file)}`, {
    method: 'PUT',
    headers: { 'content-type': type },
    body,
  });
  if (!response.ok) throw new Error((await response.text()) || `Saving ${file} failed (${response.status}).`);
}
