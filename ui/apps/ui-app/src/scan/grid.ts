import { homographyFrom, type Homography, type Point } from './homography';
import { adaptiveThreshold, type Gray } from './image';

/**
 * Finding a 9x9 grid in a frame: steps 1 and 2 of the scan pipeline (docs/ar-plan.md).
 *
 *   threshold   which pixels are ink, by comparison with their neighbourhood
 *   label       ink pixels joined into connected shapes; a printed grid's lines are all one shape
 *   outline     each large shape's convex hull, cut down to four corners, then each side refitted
 *               as a straight line through the shape's outer edge
 *   verify      the homography from those corners, and a look along where the ten lines each way
 *               should be — which is what turns "a big quadrilateral" into "a 9x9"
 *
 * The shapes are tried largest first and the first that verifies is the grid. A newspaper page puts
 * the neighbouring puzzles half in frame and last week's solutions in a column beside them, so the
 * biggest outline is often not a grid at all, and the smallest ones that are — the solutions — are
 * not the one being pointed at.
 *
 * Corners come back clockwise from the one nearest the frame's top left, on the **outer edge** of
 * the border, in frame pixels.
 */

export interface GridLines {
  /** How much of each of the ten horizontal lines was found, 0 to 1, top to bottom. */
  readonly rows: readonly number[];
  /** The same for the ten vertical lines, left to right. */
  readonly cols: readonly number[];
  /** The same measure taken halfway between lines, as a median: what digits alone score. */
  readonly between: number;
}

export interface Outline {
  readonly corners: readonly Point[];
  /** Null when the quadrilateral was never checked, because it was not a plausible one. */
  readonly lines: GridLines | null;
}

export interface GridTimings {
  threshold: number;
  label: number;
  outline: number;
  verify: number;
}

export interface GridFinding {
  /** The grid's corners, TL TR BR BL, or null when there is none. */
  readonly corners: readonly Point[] | null;
  /** Takes a point of the flat grid, 0 to `side` each way, to the frame. */
  readonly homography: Homography | null;
  /** The flat grid's side, in about the frame's own pixels. */
  readonly side: number;
  readonly lines: GridLines | null;
  /** Every outline that was looked at, the grid included, for the debug view. */
  readonly outlines: readonly Outline[];
  /** Why there is no grid: nothing big enough to be one, or nothing that was a 9x9. */
  readonly reason: 'no-outline' | 'not-9x9' | null;
  readonly timings: GridTimings;
  /** The ink, when it was asked for. */
  readonly ink?: Uint8Array;
}

export interface FindOptions {
  /** Hand back the binary picture too. */
  keepInk?: boolean;
  /** How many of the largest shapes to try. Default 6. */
  candidates?: number;
}

/** A line must be found along this much of its length… */
const LINE_COVERAGE = 0.8;
/** …and stand this far above what the space between lines scores, which digits can push up. */
const LINE_MARGIN = 0.1;
/** How far either side of where a line should be it is looked for, in cells. */
const LINE_REACH = 0.3;

export function findGrid(image: Gray, options: FindOptions = {}): GridFinding {
  const timings: GridTimings = { threshold: 0, label: 0, outline: 0, verify: 0 };
  const { width: w, height: h } = image;

  let t = performance.now();
  const ink = adaptiveThreshold(image);
  timings.threshold = lap();

  const shapes = label(ink, w, h);
  timings.label = lap();

  // Big enough to be a grid somebody meant to scan: a sixth of the frame's shorter side each way.
  const minSide = Math.min(w, h) / 6;
  const big = shapes.stats
    .filter((s) => s.maxX - s.minX >= minSide && s.maxY - s.minY >= minSide)
    .sort((a, b) => (b.maxX - b.minX) * (b.maxY - b.minY) - (a.maxX - a.minX) * (a.maxY - a.minY))
    .slice(0, options.candidates ?? 6);
  const edges = outerEdges(shapes, w, h, big);
  timings.label += lap();

  const outlines: Outline[] = [];
  let found: { corners: Point[]; homography: Homography; side: number; lines: GridLines } | null = null;

  for (const points of edges) {
    t = performance.now();
    const corners = quadrilateral(points, minSide);
    timings.outline += lap();
    if (!corners) continue;

    const side = Math.max(...corners.map((c, k) => distance(c, corners[(k + 1) % 4]!)));
    const H = homographyFrom(square(side), corners);
    const lines = H ? lookAlongLines(ink, w, h, H, side) : null;
    timings.verify += lap();
    outlines.push({ corners, lines });
    if (H && lines && isNineByNine(lines)) {
      found = { corners, homography: H, side, lines };
      break;
    }
  }

  return {
    corners: found?.corners ?? null,
    homography: found?.homography ?? null,
    side: found?.side ?? 0,
    lines: found?.lines ?? null,
    outlines,
    reason: found ? null : outlines.length === 0 ? 'no-outline' : 'not-9x9',
    timings,
    ...(options.keepInk ? { ink } : {}),
  };

  function lap(): number {
    const now = performance.now();
    const spent = now - t;
    t = now;
    return spent;
  }
}

/** The flat grid's corners, TL TR BR BL, for a side of `side`. */
export function square(side: number): Point[] {
  return [
    { x: 0, y: 0 },
    { x: side, y: 0 },
    { x: side, y: side },
    { x: 0, y: side },
  ];
}

/** Whether the lines look like a 9x9: all twenty there, and clearly more than the digits between them. */
export function isNineByNine(lines: GridLines): boolean {
  const weakest = Math.min(...lines.rows, ...lines.cols);
  return weakest >= LINE_COVERAGE && weakest - lines.between >= LINE_MARGIN;
}

// ---------------------------------------------------------------------------------------------
// Labelling
// ---------------------------------------------------------------------------------------------

interface ShapeStats {
  /** The shape's root label, as `rootOf` gives it. */
  label: number;
  area: number;
  minX: number;
  maxX: number;
  minY: number;
  maxY: number;
}

interface Shapes {
  /** Each pixel's provisional label; 0 is paper. */
  labels: Int32Array;
  /** The shape a provisional label belongs to. */
  rootOf: Int32Array;
  stats: ShapeStats[];
}

/**
 * The labelling's working arrays, kept from one frame to the next. Allocating them is several
 * megabytes of zeroed memory, which measured at as long as the labelling itself; only `labels`
 * needs clearing, and every other entry is written before it is read.
 */
let scratch: {
  pixels: number;
  labels: Int32Array;
  parent: Int32Array;
  area: Int32Array;
  minX: Int32Array;
  maxX: Int32Array;
  minY: Int32Array;
  maxY: Int32Array;
} | null = null;

function buffers(w: number, h: number) {
  const pixels = w * h;
  if (!scratch || scratch.pixels < pixels) {
    // At most one provisional label per two pixels, plus a row: a label needs a pixel with no
    // labelled neighbour behind it, and eight-connectivity rules out one on the diagonal too.
    const capacity = (pixels >> 1) + w + 2;
    scratch = {
      pixels,
      labels: new Int32Array(pixels),
      parent: new Int32Array(capacity),
      area: new Int32Array(capacity),
      minX: new Int32Array(capacity),
      maxX: new Int32Array(capacity),
      minY: new Int32Array(capacity),
      maxY: new Int32Array(capacity),
    };
  } else {
    scratch.labels.fill(0, 0, pixels);
  }
  return scratch;
}

/**
 * Connected shapes of ink, eight-connected, in one pass with union–find.
 *
 * The pixels keep their provisional labels rather than being renumbered in a second pass over the
 * frame: only the few largest shapes are ever looked at again, and `outerEdges` reaches them
 * through `rootOf`. The bounding boxes are kept per provisional label as the pass goes and merged
 * per shape at the end, which costs a loop over the labels rather than the pixels.
 *
 * `labels` is a working buffer, good until the next call.
 */
export function label(ink: Uint8Array, w: number, h: number): Shapes {
  const { labels, parent, area, minX, maxX, minY, maxY } = buffers(w, h);
  let next = 1;

  const find = (a: number): number => {
    while (parent[a]! !== a) {
      parent[a] = parent[parent[a]!]!;
      a = parent[a]!;
    }
    return a;
  };
  const union = (a: number, b: number): number => {
    if (a === b) return a;
    const ra = find(a);
    const rb = find(b);
    if (ra === rb) return ra;
    if (ra < rb) {
      parent[rb] = ra;
      return ra;
    }
    parent[ra] = rb;
    return rb;
  };

  for (let y = 0; y < h; y++) {
    const row = y * w;
    for (let x = 0; x < w; x++) {
      const i = row + x;
      if (!ink[i]) continue;
      // The four neighbours already visited: left, and the three above.
      let l = x > 0 ? labels[i - 1]! : 0;
      if (y > 0) {
        const up = i - w;
        const a = x > 0 ? labels[up - 1]! : 0;
        const b = labels[up]!;
        const c = x + 1 < w ? labels[up + 1]! : 0;
        if (a) l = l ? union(l, a) : a;
        if (b) l = l ? union(l, b) : b;
        if (c) l = l ? union(l, c) : c;
      }
      if (!l) {
        l = next++;
        parent[l] = l;
        area[l] = 0;
        minX[l] = x;
        maxX[l] = x;
        minY[l] = y;
        maxY[l] = y;
      } else {
        if (x < minX[l]!) minX[l] = x;
        if (x > maxX[l]!) maxX[l] = x;
        maxY[l] = y;
      }
      labels[i] = l;
      area[l]!++;
    }
  }

  const rootOf = new Int32Array(next);
  const byRoot = new Map<number, ShapeStats>();
  for (let l = 1; l < next; l++) {
    const root = find(l);
    rootOf[l] = root;
    let s = byRoot.get(root);
    if (!s) {
      s = { label: root, area: 0, minX: minX[l]!, maxX: maxX[l]!, minY: minY[l]!, maxY: maxY[l]! };
      byRoot.set(root, s);
    }
    s.area += area[l]!;
    if (minX[l]! < s.minX) s.minX = minX[l]!;
    if (maxX[l]! > s.maxX) s.maxX = maxX[l]!;
    if (minY[l]! < s.minY) s.minY = minY[l]!;
    if (maxY[l]! > s.maxY) s.maxY = maxY[l]!;
  }
  return { labels, rootOf, stats: [...byRoot.values()] };
}

/**
 * The outer edge of each named shape: its first and last pixel on every row and every column. A
 * superset of its convex hull's corners, and exactly the points a side of the grid is made of.
 */
function outerEdges(shapes: Shapes, w: number, h: number, wanted: readonly ShapeStats[]): Point[][] {
  const { labels, rootOf } = shapes;
  if (wanted.length === 0) return [];
  // Which of the wanted shapes each provisional label belongs to, or -1.
  const slot = new Int8Array(rootOf.length).fill(-1);
  const roots = wanted.map((s) => s.label);
  for (let l = 1; l < rootOf.length; l++) slot[l] = roots.indexOf(rootOf[l]!);

  // Only the part of the frame the wanted shapes are in.
  const x0 = Math.min(...wanted.map((s) => s.minX));
  const x1 = Math.max(...wanted.map((s) => s.maxX));
  const y0 = Math.min(...wanted.map((s) => s.minY));
  const y1 = Math.max(...wanted.map((s) => s.maxY));

  const rowMin = wanted.map(() => new Int32Array(h).fill(-1));
  const rowMax = wanted.map(() => new Int32Array(h).fill(-1));
  const colMin = wanted.map(() => new Int32Array(w).fill(-1));
  const colMax = wanted.map(() => new Int32Array(w).fill(-1));

  for (let y = y0; y <= y1; y++) {
    const row = y * w;
    for (let x = x0; x <= x1; x++) {
      const l = labels[row + x]!;
      if (!l) continue;
      const k = slot[l]!;
      if (k < 0) continue;
      const rMin = rowMin[k]!;
      if (rMin[y] === -1) rMin[y] = x;
      rowMax[k]![y] = x;
      const cMin = colMin[k]!;
      if (cMin[x] === -1) cMin[x] = y;
      colMax[k]![x] = y;
    }
  }

  return wanted.map((_, k) => {
    const points: Point[] = [];
    for (let y = 0; y < h; y++) {
      if (rowMin[k]![y] === -1) continue;
      points.push({ x: rowMin[k]![y]!, y }, { x: rowMax[k]![y]!, y });
    }
    for (let x = 0; x < w; x++) {
      if (colMin[k]![x] === -1) continue;
      points.push({ x, y: colMin[k]![x]! }, { x, y: colMax[k]![x]! });
    }
    return points;
  });
}

// ---------------------------------------------------------------------------------------------
// Outline
// ---------------------------------------------------------------------------------------------

/**
 * Four corners for a shape's outer edge, or null when it is not a plausible grid seen in
 * perspective.
 *
 * The hull is cut down to four vertices by repeatedly dropping the one whose removal loses the
 * least area, which lands on the corners of anything roughly quadrilateral. Those corners are only
 * as good as the outermost pixel near each one, though — a stroke of handwriting over the border,
 * a rounded print corner — so each corner is then re-taken where lines fitted through the edge
 * points of its two sides cross (`refine`).
 */
export function quadrilateral(points: readonly Point[], minSide: number): Point[] | null {
  const hull = convexHull(points);
  if (hull.length < 4) return null;

  const rough = reduceTo(hull, 4);
  if (!plausible(rough, minSide)) return null;

  const refined = refine(rough, points);
  const corners = refined && plausible(refined, minSide) ? refined : rough;
  return clockwiseFromTopLeft(corners);
}

/** Andrew's monotone chain. Collinear points are dropped. */
export function convexHull(points: readonly Point[]): Point[] {
  const sorted = [...points].sort((a, b) => a.x - b.x || a.y - b.y);
  if (sorted.length < 3) return sorted;
  const lower: Point[] = [];
  for (const p of sorted) {
    while (lower.length >= 2 && cross(lower[lower.length - 2]!, lower[lower.length - 1]!, p) <= 0) lower.pop();
    lower.push(p);
  }
  const upper: Point[] = [];
  for (let i = sorted.length - 1; i >= 0; i--) {
    const p = sorted[i]!;
    while (upper.length >= 2 && cross(upper[upper.length - 2]!, upper[upper.length - 1]!, p) <= 0) upper.pop();
    upper.push(p);
  }
  lower.pop();
  upper.pop();
  return lower.concat(upper);
}

/** Visvalingam–Whyatt down to `n` vertices: drop whichever loses the least area, until n are left. */
function reduceTo(polygon: readonly Point[], n: number): Point[] {
  const ring = [...polygon];
  while (ring.length > n) {
    let weakest = 0;
    let least = Infinity;
    for (let i = 0; i < ring.length; i++) {
      const a = ring[(i + ring.length - 1) % ring.length]!;
      const c = ring[(i + 1) % ring.length]!;
      const area = Math.abs(cross(a, ring[i]!, c));
      if (area < least) {
        least = area;
        weakest = i;
      }
    }
    ring.splice(weakest, 1);
  }
  return ring;
}

/**
 * Each corner re-taken where its two sides cross, each side fitted as a line through the edge
 * points along the third of it nearest that corner. Null if a stretch has too few points to fit, or
 * a corner wandered off — in both cases the rough corners are the better answer.
 *
 * A third rather than the whole side, because a page is rarely flat: a newspaper bows, and its
 * border with it, by a few pixels over a side's length. A line through the whole side runs through
 * the middle of the bow and meets its neighbour a cell's fifth inside the real corner; measured on
 * the acceptance set, that was the largest error there was. The stretch nearest each corner is
 * straight enough, and long enough to fix a direction.
 */
function refine(rough: readonly Point[], points: readonly Point[]): Point[] | null {
  const sides: { start: Line; end: Line }[] = [];
  for (let k = 0; k < 4; k++) {
    const a = rough[k]!;
    const b = rough[(k + 1) % 4]!;
    const length = distance(a, b);
    const ux = (b.x - a.x) / length;
    const uy = (b.y - a.y) / length;

    // Points near enough to this side, and how far along it each one is. The very ends are left
    // out: at a corner the neighbouring side's points are just as near.
    const gate = Math.max(3, length * 0.04);
    const near: { p: Point; along: number }[] = [];
    for (const p of points) {
      const along = ((p.x - a.x) * ux + (p.y - a.y) * uy) / length;
      const across = Math.abs((p.x - a.x) * uy - (p.y - a.y) * ux);
      if (across <= gate && along > 0.03 && along < 0.97) near.push({ p, along });
    }

    const start = fitTrimmed(near.filter((q) => q.along < 0.2).map((q) => q.p));
    const end = fitTrimmed(near.filter((q) => q.along > 0.8).map((q) => q.p));
    if (!start || !end) return null;
    sides.push({ start, end });
  }

  const corners: Point[] = [];
  for (let k = 0; k < 4; k++) {
    const p = intersect(sides[(k + 3) % 4]!.end, sides[k]!.start);
    if (!p) return null;
    corners.push(p);
  }
  const reach = Math.max(4, distance(rough[0]!, rough[2]!) * 0.05);
  return corners.every((c, k) => distance(c, rough[k]!) <= reach) ? corners : null;
}

/**
 * A line through the points, fitted, then fitted again without whatever lay well off the last fit:
 * a digit's stroke over the border, a fold, the neighbouring grid's corner.
 */
function fitTrimmed(points: readonly Point[]): Line | null {
  let kept = points;
  let line: Line | null = null;
  for (let round = 0; round < 3 && kept.length >= 8; round++) {
    const fitted = fitLine(kept);
    if (!fitted) break;
    line = fitted;
    const residuals = kept.map((p) => Math.abs(fitted.nx * p.x + fitted.ny * p.y - fitted.c));
    const typical = [...residuals].sort((x, y) => x - y)[Math.floor(residuals.length / 2)]!;
    const gate = Math.max(1, typical * 2.5);
    kept = kept.filter((_, i) => residuals[i]! <= gate);
  }
  return line;
}

/** Convex, big enough each way, and with no corner sharper than 35° or flatter than 145°. */
function plausible(corners: readonly Point[], minSide: number): boolean {
  if (corners.length !== 4) return false;
  let sign = 0;
  for (let k = 0; k < 4; k++) {
    const a = corners[(k + 3) % 4]!;
    const b = corners[k]!;
    const c = corners[(k + 1) % 4]!;
    const turn = Math.sign(cross(a, b, c));
    if (turn === 0 || (sign !== 0 && turn !== sign)) return false;
    sign = turn;
    if (distance(b, c) < minSide) return false;
    const angle = angleAt(a, b, c);
    if (angle < 35 || angle > 145) return false;
  }
  return true;
}

/**
 * Clockwise on screen (y grows downwards), starting from whichever corner is nearest the frame's
 * top left. Which corner of the *paper* that is cannot be known before a digit has been read; for
 * a phone held upright it is the right one.
 */
function clockwiseFromTopLeft(corners: readonly Point[]): Point[] {
  const cx = corners.reduce((s, p) => s + p.x, 0) / corners.length;
  const cy = corners.reduce((s, p) => s + p.y, 0) / corners.length;
  const around = [...corners].sort(
    (a, b) => Math.atan2(a.y - cy, a.x - cx) - Math.atan2(b.y - cy, b.x - cx),
  );
  let first = 0;
  for (let k = 1; k < 4; k++) {
    if (around[k]!.x + around[k]!.y < around[first]!.x + around[first]!.y) first = k;
  }
  return [0, 1, 2, 3].map((k) => around[(first + k) % 4]!);
}

// ---------------------------------------------------------------------------------------------
// Verify
// ---------------------------------------------------------------------------------------------

/**
 * How much of each line of a 9x9 is where the homography says it should be.
 *
 * Each of the ten lines each way is taken a cell's length at a time. Along each stretch, ten points;
 * across it, every offset within `LINE_REACH` of a cell either side; and the stretch scores the most
 * of its ten points that find ink at any **one** offset, give or take a pixel. A line's score is its
 * nine stretches' together, as a fraction.
 *
 * One offset per stretch is what tells a rule from a digit. A rule is straight and unbroken, so at
 * its offset all ten points find it; a digit is a few strokes in no particular line, and finds ink
 * at any one offset for a few points at most. That is what lets the window be wide — and it has to
 * be: a page bends, and one homography puts the middle lines of a bowed or curled sheet several
 * pixels off, more than a fifth of a cell on a camera frame of a tilted page. Asking only whether
 * *any* ink lay near each point, as this first did, could not be given that width: in a grid full
 * of handwriting, the space between lines found ink nearly as often as the lines did.
 *
 * Sampled one frame pixel at a time across the line. A thin rule at the frame's resolution is a
 * pixel wide, and a flat grid rectified at a few pixels per cell would step right over it.
 */
export function lookAlongLines(ink: Uint8Array, w: number, h: number, H: Homography, side: number): GridLines {
  const cell = side / 9;
  const reach = Math.max(2, Math.round(cell * LINE_REACH));
  const across = 2 * reach + 1;
  const per = 10;
  // For one stretch: whether each point along it has ink at each offset across it.
  const found = new Uint8Array(per * across);

  const inkAt = (u: number, v: number): boolean => {
    const z = H[6] * u + H[7] * v + H[8];
    const x = Math.round((H[0] * u + H[1] * v + H[2]) / z);
    const y = Math.round((H[3] * u + H[4] * v + H[5]) / z);
    return x >= 0 && y >= 0 && x < w && y < h && ink[y * w + x] === 1;
  };

  const coverage = (at: number, vertical: boolean): number => {
    let hits = 0;
    for (let stretch = 0; stretch < 9; stretch++) {
      for (let j = 0; j < per; j++) {
        const s = (stretch + (j + 0.5) / per) * cell;
        for (let d = 0; d < across; d++) {
          const off = at + d - reach;
          found[j * across + d] = (vertical ? inkAt(off, s) : inkAt(s, off)) ? 1 : 0;
        }
      }
      let best = 0;
      for (let d = 0; d < across; d++) {
        let count = 0;
        for (let j = 0; j < per; j++) {
          const row = j * across;
          if (found[row + d] || (d > 0 && found[row + d - 1]) || (d + 1 < across && found[row + d + 1])) count++;
        }
        if (count > best) best = count;
      }
      hits += best;
    }
    return hits / (9 * per);
  };

  const rows: number[] = [];
  const cols: number[] = [];
  const between: number[] = [];
  for (let k = 0; k <= 9; k++) {
    rows.push(coverage(k * cell, false));
    cols.push(coverage(k * cell, true));
    if (k < 9) {
      between.push(coverage((k + 0.5) * cell, false), coverage((k + 0.5) * cell, true));
    }
  }
  between.sort((a, b) => a - b);
  return { rows, cols, between: between[Math.floor(between.length / 2)]! };
}

// ---------------------------------------------------------------------------------------------
// Plane geometry
// ---------------------------------------------------------------------------------------------

/** n·p = c, with n of unit length. */
interface Line {
  nx: number;
  ny: number;
  c: number;
}

/** Total least squares: the line through the centroid along the points' principal direction. */
function fitLine(points: readonly Point[]): Line | null {
  const n = points.length;
  let mx = 0;
  let my = 0;
  for (const p of points) {
    mx += p.x;
    my += p.y;
  }
  mx /= n;
  my /= n;
  let sxx = 0;
  let sxy = 0;
  let syy = 0;
  for (const p of points) {
    const dx = p.x - mx;
    const dy = p.y - my;
    sxx += dx * dx;
    sxy += dx * dy;
    syy += dy * dy;
  }
  // The direction of greatest spread is at half the angle of (sxx - syy, 2 sxy).
  const theta = 0.5 * Math.atan2(2 * sxy, sxx - syy);
  const nx = -Math.sin(theta);
  const ny = Math.cos(theta);
  if (!Number.isFinite(nx) || !Number.isFinite(ny)) return null;
  return { nx, ny, c: nx * mx + ny * my };
}

function intersect(a: Line, b: Line): Point | null {
  const det = a.nx * b.ny - a.ny * b.nx;
  if (Math.abs(det) < 1e-9) return null;
  return {
    x: (a.c * b.ny - a.ny * b.c) / det,
    y: (a.nx * b.c - a.c * b.nx) / det,
  };
}

function cross(o: Point, a: Point, b: Point): number {
  return (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
}

export function distance(a: Point, b: Point): number {
  return Math.hypot(a.x - b.x, a.y - b.y);
}

/** The angle at `b` between `a` and `c`, in degrees. */
function angleAt(a: Point, b: Point, c: Point): number {
  const ux = a.x - b.x;
  const uy = a.y - b.y;
  const vx = c.x - b.x;
  const vy = c.y - b.y;
  const cos = (ux * vx + uy * vy) / (Math.hypot(ux, uy) * Math.hypot(vx, vy));
  return (Math.acos(Math.max(-1, Math.min(1, cos))) * 180) / Math.PI;
}
