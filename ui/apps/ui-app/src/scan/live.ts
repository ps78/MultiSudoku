import { EMPTY } from './digits';
import { distance } from './grid';
import type { Point } from './homography';
import type { CellReading } from './read';

/**
 * Step 5, and what going live adds to the still (M5 of docs/ar-plan.md): the camera's frames are
 * read one after another, and what is said about the paper is what they agree on rather than what
 * the last one happened to show.
 *
 *   align      the grid's corners are put in the order they had last frame, so that a phone turned
 *              past 45° does not renumber the cells under the votes already cast for them
 *   steady     the cells are read only while the corners stay put, frame to frame: a frame taken
 *              while the paper moves is blurred, and its cells are cut from where the paper was
 *   changed    of a steady frame, only the cells whose input is not the one last classified there —
 *              or whose votes are still undecided — are shown to the network; the rest vote again
 *              with what they said before. Most of a puzzle does not change from frame to frame
 *   votes      each cell keeps its last `WINDOW` readings and is decided once `AGREE` of them say
 *              the same, so a reflection in one frame is outvoted rather than flipping a verdict,
 *              and a digit written while the camera watches wins after a few frames
 *   lost       a grid not found for `LOST_FRAMES` frames in a row is a different sitting: the
 *              votes go, because the next grid found may be another page
 *
 * And for the page, which draws on the paper: `CornerSmoother`, a one-euro filter on each corner, so
 * that the overlay neither jitters while the paper is still nor lags while it moves.
 *
 * Nothing here touches pixels or the network: the worker hands it corners and cut cells, and a
 * function that classifies one. That is what lets the tests drive it frame by frame.
 */

/** A corner may move this share of the grid's side between two frames and still be steady… */
export const STEADY = 0.02;
/** …for this many frames in a row before the cells are read. */
export const STEADY_FRAMES = 2;
/** The readings a cell remembers. */
export const WINDOW = 5;
/** How many of them must agree for the cell to be decided. */
export const AGREE = 3;
/** Frames in a row without a grid before the votes are forgotten. */
export const LOST_FRAMES = 15;
/**
 * A cell's input has changed when the ink that differs is this share of the ink there is
 * (`changed`). A shake of the camera comes to under 0.3; a digit written into an empty cell is all
 * of it, and one digit for another 0.4 and up.
 */
export const CHANGED = 0.35;

/** One cell as the frames so far have it. */
export interface LiveCell extends CellReading {
  /** Whether `AGREE` of its last readings say the same. An undecided cell is drawn as a doubt. */
  readonly decided: boolean;
}

/** What one frame told the tracker. */
export interface Sighting {
  /** The grid's corners, in the order the tracker has them, or null when there was no grid. */
  readonly corners: Point[] | null;
  /** Whether the cells may be read from this frame. */
  readonly steady: boolean;
  /** Whether the votes were forgotten on the way here. */
  readonly reset: boolean;
}

export class LiveTracker {
  private previous: Point[] | null = null;
  private stillFor = 0;
  private missing = 0;
  /** Per cell: the input last shown to the network, and what it said. */
  private last: ({ input: Float32Array | null; reading: CellReading } | null)[] = [];
  private votes: CellReading[][] = [];
  private seenCells = false;

  constructor(private readonly classify: (input: Float32Array) => CellReading) {
    this.reset();
  }

  /** Forgets everything: the corners, the votes, and what each cell last looked like. */
  reset() {
    this.previous = null;
    this.stillFor = 0;
    this.missing = 0;
    this.last = Array.from({ length: 81 }, () => null);
    this.votes = Array.from({ length: 81 }, () => []);
    this.seenCells = false;
  }

  /** One frame's grid, as the finder had it: its corners TL TR BR BL, or null. `side` is its side. */
  see(found: readonly Point[] | null, side: number): Sighting {
    if (!found) {
      this.stillFor = 0;
      this.missing++;
      if (this.missing === LOST_FRAMES && (this.previous || this.seenCells)) {
        this.reset();
        this.missing = LOST_FRAMES;
        return { corners: null, steady: false, reset: true };
      }
      return { corners: null, steady: false, reset: false };
    }
    this.missing = 0;
    const corners = this.previous ? align(this.previous, found) : [...found];
    const moved = this.previous ? Math.max(...corners.map((c, k) => distance(c, this.previous![k]!))) : Infinity;
    this.stillFor = moved <= STEADY * side ? this.stillFor + 1 : 0;
    this.previous = corners;
    return { corners, steady: this.stillFor >= STEADY_FRAMES, reset: false };
  }

  /**
   * The cells of a steady frame, as cut: each votes, with a fresh reading where its input changed
   * or it is still undecided, and with the one it had otherwise. Says how many were classified.
   */
  read(inputs: readonly (Float32Array | null)[]): number {
    let classified = 0;
    this.seenCells = true;
    for (let cell = 0; cell < 81; cell++) {
      const input = inputs[cell] ?? null;
      const before = this.last[cell];
      let reading: CellReading;
      if (before && !changed(before.input, input) && decided(this.votes[cell]!)) {
        reading = before.reading;
      } else if (!input) {
        reading = { klass: EMPTY, confidence: 1 };
        this.last[cell] = { input, reading };
      } else {
        reading = this.classify(input);
        classified++;
        this.last[cell] = { input, reading };
      }
      const votes = this.votes[cell]!;
      votes.push(reading);
      if (votes.length > WINDOW) votes.shift();
    }
    return classified;
  }

  /** Every cell as the votes have it, or null before any frame was steady enough to read. */
  cells(): LiveCell[] | null {
    if (!this.seenCells) return null;
    return this.votes.map(settle);
  }
}

/** What a cell's votes come to: the class most of them name, and how surely. */
export function settle(votes: readonly CellReading[]): LiveCell {
  if (votes.length === 0) return { klass: EMPTY, confidence: 0, decided: false };
  const counts = new Map<number, { n: number; sum: number; last: number }>();
  votes.forEach((vote, k) => {
    const count = counts.get(vote.klass) ?? { n: 0, sum: 0, last: -1 };
    counts.set(vote.klass, { n: count.n + 1, sum: count.sum + vote.confidence, last: k });
  });
  // most votes; between equals, the one heard most recently
  let best: [number, { n: number; sum: number; last: number }] | null = null;
  for (const entry of counts) {
    if (!best || entry[1].n > best[1].n || (entry[1].n === best[1].n && entry[1].last > best[1].last)) best = entry;
  }
  const [klass, { n, sum }] = best!;
  const agreed = n >= AGREE;
  // An undecided cell is a doubt whatever the network thought of any one frame of it.
  return { klass, confidence: agreed ? sum / n : Math.min(0.5, sum / n), decided: agreed };
}

function decided(votes: readonly CellReading[]): boolean {
  return settle(votes).decided;
}

/**
 * Whether a cell's input is not the one before: ink where there was none, none where there was,
 * or the ink that differs a large enough share of the ink there is.
 *
 * Compared blurred, and at whichever shift of up to a pixel each way agrees best. A cut cell's
 * input is centred a whole pixel at a time, so a wobble of half a pixel in the corners can move a
 * thin stroke by one, and pixel for pixel that is most of the stroke: measured on the drawn
 * fixtures, a wobble came to 0.3 to 1.3 compared straight and under 0.3 nearly always compared
 * like this, while two different digits come to 0.4 and up.
 */
export function changed(before: Float32Array | null, after: Float32Array | null): boolean {
  if (!before || !after) return before !== after;
  let inkBefore = 0;
  let inkAfter = 0;
  for (let i = 0; i < before.length; i++) {
    inkBefore += before[i]!;
    inkAfter += after[i]!;
  }
  const side = Math.round(Math.sqrt(before.length));
  const a = blur(before, side);
  const b = blur(after, side);
  let least = Infinity;
  for (let dy = -1; dy <= 1; dy++) {
    for (let dx = -1; dx <= 1; dx++) {
      let differs = 0;
      for (let y = 0; y < side; y++) {
        const yy = y + dy;
        for (let x = 0; x < side; x++) {
          const xx = x + dx;
          const other = yy >= 0 && yy < side && xx >= 0 && xx < side ? b[yy * side + xx]! : 0;
          differs += Math.abs(a[y * side + x]! - other);
        }
      }
      least = Math.min(least, differs);
    }
  }
  return least > CHANGED * Math.max(inkBefore, inkAfter, 1e-6);
}

/** A 3×3 box blur, the edge counted as no ink. */
function blur(input: Float32Array, side: number): Float32Array {
  const out = new Float32Array(input.length);
  for (let y = 0; y < side; y++) {
    for (let x = 0; x < side; x++) {
      let sum = 0;
      for (let dy = -1; dy <= 1; dy++) {
        const yy = y + dy;
        if (yy < 0 || yy >= side) continue;
        for (let dx = -1; dx <= 1; dx++) {
          const xx = x + dx;
          if (xx >= 0 && xx < side) sum += input[yy * side + xx]!;
        }
      }
      out[y * side + x] = sum / 9;
    }
  }
  return out;
}

/**
 * `next`'s corners turned, a whole corner at a time, to the order that puts each nearest the
 * corner it follows in `previous`. The finder orders a grid's corners by where they are in the
 * frame, so a phone turned past 45° hands back the same grid starting at another corner — and
 * every cell would be another cell.
 */
export function align(previous: readonly Point[], next: readonly Point[]): Point[] {
  let best = 0;
  let bestCost = Infinity;
  for (let shift = 0; shift < 4; shift++) {
    let cost = 0;
    for (let k = 0; k < 4; k++) cost += distance(previous[k]!, next[(k + shift) % 4]!);
    if (cost < bestCost) {
      bestCost = cost;
      best = shift;
    }
  }
  return [0, 1, 2, 3].map((k) => next[(k + best) % 4]!);
}

// ---------------------------------------------------------------------------------------------
// The budget: how much each frame may cost
// ---------------------------------------------------------------------------------------------

/** What one frame of the camera is asked to do. */
export interface Effort {
  /** The long side the grid is looked for at. */
  readonly findSide: number;
  /** The long side the cells are cut from. */
  readonly readSide: number;
  /** Read the cells on one frame in this many, if it is steady; the others only move the overlay. */
  readonly readEvery: number;
}

/**
 * The rungs, dearest first. Each was measured on the acceptance set before it was allowed here
 * (2026-10-10): finding the grid at 480 found the same 11 of 12 grids as at 640, and cells cut from
 * a frame drawn at 960 read 358 of 359 clues and 251 of 284 entries, as at 1280 within one either
 * way — the cut's cost is per cell rather than per pixel, so what the smaller frame saves is the
 * drawing. At 400 the finder lost a grid, which is why nothing goes below 480. Reading the cells on
 * every other steady frame halves the dearest part again and costs only how soon a written digit
 * is seen, since a cell needs `AGREE` votes either way.
 */
export const EFFORTS: readonly Effort[] = [
  { findSide: 640, readSide: 1280, readEvery: 1 },
  { findSide: 480, readSide: 960, readEvery: 1 },
  { findSide: 480, readSide: 960, readEvery: 2 },
];

/** A frame that reads the cells and costs more than this, typically, steps down a rung… */
export const SLOW_MS = 150;
/** …and less than this steps back up. Far enough below that the rung above is not slow at once. */
export const FAST_MS = 60;
/** How many reading frames the typical cost is the median of. */
export const BUDGET_SAMPLES = 8;

/**
 * How much each frame of the camera may cost, decided from what frames on this device have cost —
 * measured, not guessed from the device. Only frames that read the cells are counted: a frame
 * taken while the paper moves only finds the grid, and is cheap on anything, so counting those
 * would step up while the paper moved and down again as soon as it held still.
 *
 * Below the last rung there is only the frame rate: a device still slow there is given a rest
 * between frames of half a frame's cost, so the worker is busy two thirds of the time rather than
 * all of it and the page it shares the phone with still answers a tap.
 */
export class FrameBudget {
  private rung = 0;
  private costs: number[] = [];
  /** The median of the last full set of samples. */
  private typical = 0;
  /** Frames asked for so far, for `readEvery`. */
  private frames = 0;

  /** What the next frame is asked to do. */
  effort(): Effort {
    return EFFORTS[this.rung]!;
  }

  /** Whether this frame may read the cells, by `readEvery`. Asked once a frame. */
  readThisFrame(): boolean {
    return this.frames++ % this.effort().readEvery === 0;
  }

  /** One frame that read the cells, and what it cost from the camera to the answer. */
  record(cost: number) {
    this.costs.push(cost);
    if (this.costs.length < BUDGET_SAMPLES) return;
    const typical = median(this.costs);
    this.costs = [];
    // A new rung is unmeasured, and what the last one cost says nothing about whether to rest on it.
    if (typical > SLOW_MS && this.rung < EFFORTS.length - 1) {
      this.rung++;
      this.typical = 0;
    } else if (typical < FAST_MS && this.rung > 0) {
      this.rung--;
      this.typical = 0;
    } else {
      this.typical = typical;
    }
  }

  /** Milliseconds to wait before the next frame: none, unless the last rung is still slow. */
  rest(): number {
    return this.rung === EFFORTS.length - 1 && this.typical > SLOW_MS ? this.typical / 2 : 0;
  }

  /** Which rung it is on, 0 the dearest. */
  get level(): number {
    return this.rung;
  }
}

function median(values: readonly number[]): number {
  const sorted = [...values].sort((a, b) => a - b);
  const mid = sorted.length >> 1;
  return sorted.length % 2 ? sorted[mid]! : (sorted[mid - 1]! + sorted[mid]!) / 2;
}

// ---------------------------------------------------------------------------------------------
// Drawing: the corners smoothed
// ---------------------------------------------------------------------------------------------

/**
 * The one-euro filter (Casiez, Roussel and Vogel, CHI 2012): a low-pass filter whose cut-off rises
 * with speed, so a value that holds still is smoothed hard and one that moves is followed closely.
 * Exactly the trade an overlay on a hand-held page needs.
 */
export class OneEuro {
  private value: number | null = null;
  private speed = 0;
  private at = 0;

  constructor(
    /** The cut-off at rest, in hertz: lower is steadier and slower. */
    private readonly minCutoff = 1.5,
    /** How much the cut-off rises per unit of speed: higher follows a fast move more closely. */
    private readonly beta = 0.02,
    private readonly speedCutoff = 1,
  ) {}

  /** The filtered value of `x`, seen at `time` milliseconds. */
  filter(x: number, time: number): number {
    if (this.value === null) {
      this.value = x;
      this.at = time;
      return x;
    }
    const dt = Math.max(1e-3, (time - this.at) / 1000);
    this.at = time;
    const speed = (x - this.value) / dt;
    this.speed += alpha(this.speedCutoff, dt) * (speed - this.speed);
    const cutoff = this.minCutoff + this.beta * Math.abs(this.speed);
    this.value += alpha(cutoff, dt) * (x - this.value);
    return this.value;
  }

  reset() {
    this.value = null;
    this.speed = 0;
  }
}

function alpha(cutoff: number, dt: number): number {
  const tau = 1 / (2 * Math.PI * cutoff);
  return 1 / (1 + tau / dt);
}

/** Where the drawing on the paper goes, frame by frame. */
export interface Follow {
  /** The corners to draw at, smoothed; null when there is nothing to draw. */
  readonly corners: Point[] | null;
  /** The paper is out of sight and the drawing is fading where it last was. */
  readonly lost: boolean;
}

/**
 * The overlay's corners as the frames arrive: smoothed while the paper is seen, held where it was
 * for `hold` milliseconds once it is not, then fading for `fade` and gone. The fade is timed from
 * when it began rather than from the last sighting, so a device slow enough that one frame spans
 * both still shows it.
 */
export class Follower {
  private readonly smoother = new CornerSmoother();
  private corners: Point[] | null = null;
  private lastSeen = -Infinity;
  private lostAt: number | null = null;

  constructor(
    private readonly hold: number,
    private readonly fade: number,
  ) {}

  /** One frame's corners, or null for a frame with no grid, seen at `time` milliseconds. */
  next(found: readonly Point[] | null, time: number): Follow {
    if (found) {
      this.corners = this.smoother.smooth(found, time);
      this.lastSeen = time;
      this.lostAt = null;
    } else if (this.corners && this.lostAt === null && time - this.lastSeen > this.hold) {
      this.lostAt = time;
    } else if (this.lostAt !== null && time - this.lostAt > this.fade) {
      this.corners = null;
      this.lostAt = null;
      this.smoother.reset();
    }
    return { corners: this.corners, lost: this.lostAt !== null };
  }
}

/** Four corners, each coordinate through its own one-euro filter. */
export class CornerSmoother {
  private readonly filters = Array.from({ length: 8 }, () => new OneEuro());

  smooth(corners: readonly Point[], time: number): Point[] {
    return corners.map((p, k) => ({
      x: this.filters[2 * k]!.filter(p.x, time),
      y: this.filters[2 * k + 1]!.filter(p.y, time),
    }));
  }

  reset() {
    for (const filter of this.filters) filter.reset();
  }
}
