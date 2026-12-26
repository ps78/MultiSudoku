import type { Geometry } from '../model/geometry';
import { bit } from '../model/digits';
import type { Move } from '../model/moves';
import { project, type Camera, type Projected } from './camera';
import { BURST_MS, COMPLETE_MS, LOST_MS, POP_MS, PULSE_MS, burstAmount, type Anim } from './anim';
import { digitOf, subcubeOf } from './analysis';

/**
 * What the two 3D views draw, worked out on the CPU as flat arrays the GPU takes as they are.
 *
 * **One digit at a time, and only as colour.** A placed copy of the digit is a solid ball in its
 * colour, a cell where it can still go is a small glassy one, and every other cell is a grey speck
 * that is only there to show where the lattice is. That is the whole picture of one digit through
 * the cube: 81 copies, one on every line and in every box, and the places the rest can still go.
 * Numbers are never drawn in 3D.
 *
 * Everything here is pure, so it runs in node under test: the scene is rebuilt from the board and
 * the clock on every frame something moves, which is a few hundred microseconds — cheaper than
 * keeping a retained scene in step with a board that changes a wave at a time.
 *
 * - The **cube** is all 729 cells. Spread, its 27 sub-cubes are pulled a cell apart, so the 3x3x3
 *   blocks the sub-cube rule reasons about are blocks you can see. Each is a faint wire box; the
 *   selected one is in the accent, the ones a key move for the digit is in are lime, and a finished
 *   one is gold. With a sub-cube selected the cube is narrowed to it: only the cells its 27 see are
 *   drawn (`seenBy`), and the rest of the cube is wire boxes.
 * - The **sub-cube** is the selected block's 27 cells, close up, turned the same way. Its three
 *   layers through the cell under the pointer are drawn in their axes' colours: a digit sits once in
 *   every one of them, which is the rule.
 *
 * Pointing at a cell shows its reach: its three lines through the whole cube, and — when the digit
 * could go there — red rings on every candidate it would take away; when it could not, a line to
 * the copy that stops it.
 */

export type SpaceHelp = 'off' | 'subcubes' | 'cells';

export type RGB = readonly [number, number, number];

export interface Palette {
  /** The nine digits' colours, digit d at d − 1. */
  digits: readonly RGB[];
  bg: RGB;
  text: RGB;
  muted: RGB;
  accent: RGB;
  gold: RGB;
  bad: RGB;
  /** The sub-cube rule's colour, as the planes view has it. */
  lime: RGB;
  axis: readonly [RGB, RGB, RGB];
  line: RGB;
}

/** How a sphere is drawn; the fragment shader switches on it. */
export const STYLE = { solid: 0, given: 0.5, ghost: 1, ring: 2, cross: 3, glow: 4 } as const;

/** Floats per sphere: centre xyz, radius, rgba, style. */
export const SPHERE_STRIDE = 9;
/** Floats per segment: from xyz, to xyz, rgba, width in CSS pixels. */
export const SEGMENT_STRIDE = 11;

const R_PLACED = 0.32;
const R_CAND = 0.16;
const R_DOT = 0.05;
const R_DOT_CLOSE = 0.075;
/** Less than this many pixels across and a cell is still pickable within this radius. */
const PICK_MIN_PX = 6;
/** How far apart the sub-cubes are pulled when spread, in cells. */
export const SPREAD_GAP = 1;

export class Batch {
  data: Float32Array;
  count = 0;

  constructor(
    readonly stride: number,
    capacity: number,
  ) {
    this.data = new Float32Array(stride * capacity);
  }

  reset(): void {
    this.count = 0;
  }

  private room(): number {
    const at = this.count * this.stride;
    if (at + this.stride > this.data.length) {
      const bigger = new Float32Array(this.data.length * 2);
      bigger.set(this.data);
      this.data = bigger;
    }
    this.count++;
    return at;
  }

  sphere(x: number, y: number, z: number, r: number, c: RGB, a: number, style: number): void {
    const i = this.room();
    const d = this.data;
    d[i] = x;
    d[i + 1] = y;
    d[i + 2] = z;
    d[i + 3] = r;
    d[i + 4] = c[0];
    d[i + 5] = c[1];
    d[i + 6] = c[2];
    d[i + 7] = a;
    d[i + 8] = style;
  }

  segment(x0: number, y0: number, z0: number, x1: number, y1: number, z1: number, c: RGB, a: number, width: number): void {
    const i = this.room();
    const d = this.data;
    d[i] = x0;
    d[i + 1] = y0;
    d[i + 2] = z0;
    d[i + 3] = x1;
    d[i + 4] = y1;
    d[i + 5] = z1;
    d[i + 6] = c[0];
    d[i + 7] = c[1];
    d[i + 8] = c[2];
    d[i + 9] = a;
    d[i + 10] = width;
  }
}

/** One view's drawing, kept between frames so that building it allocates nothing. */
export class Scene {
  /** The cells' balls and specks, painted back to front. */
  readonly spheres = new Batch(SPHERE_STRIDE, 1024);
  /** Rings, crosses and glows, drawn over the lattice at their own depth. */
  readonly overlays = new Batch(SPHERE_STRIDE, 128);
  readonly segments = new Batch(SEGMENT_STRIDE, 512);
  /** What a pointer can pick: cell ids, where they are, and how big they are drawn. */
  readonly pickCell = new Int16Array(729);
  readonly pickPos = new Float32Array(729 * 3);
  readonly pickRadius = new Float32Array(729);
  pickCount = 0;
  /**
   * The cells a focus has hidden, and where they would be: a click there lands on a sub-cube that
   * shows only its wire box, and brings that one close instead.
   */
  readonly hiddenCell = new Int16Array(729);
  readonly hiddenPos = new Float32Array(729 * 3);
  hiddenCount = 0;
  /** Where every cell of the scene is, by cell id; NaN for cells it does not hold. */
  readonly where = new Float32Array(729 * 3);
  /** The radius the camera fits. */
  radius = 1;
  /** `performance.now()` until which something is still moving. */
  busyUntil = 0;

  reset(): void {
    this.spheres.reset();
    this.overlays.reset();
    this.segments.reset();
    this.pickCount = 0;
    this.hiddenCount = 0;
    this.where.fill(Number.NaN);
    this.busyUntil = 0;
  }
}

/** Everything a view draws that comes from the game. A new object whenever any of it changes. */
export interface SceneState {
  geo: Geometry;
  values: Uint8Array;
  givens: Uint8Array;
  cand: Uint16Array;
  /** The one digit shown, 1 to 9. */
  digit: number;
  selected: number;
  help: SpaceHelp;
  /** The key moves on offer for the digit shown. */
  lit: readonly Move[];
  hint: Move | null;
  anim: Anim;
  /**
   * The sub-cube the cube view is narrowed to, or -1 for the whole cube. Narrowed, the cube draws
   * only the cells the sub-cube's 27 can see — the three rods of 3x3x9 through it, 189 cells — and
   * of the rest only the sub-cubes' wire boxes, so that what bears on the sub-cube rule there is
   * all that is left to look at.
   */
  focus: number;
}

/** What changes frame to frame. */
export interface Frame {
  now: number;
  /** The cell under the pointer in either view, or -1. */
  hover: number;
  /** 0 together, 1 spread; in between while it moves. */
  spread: number;
  pal: Palette;
  /** The focus the cube is coming from, and how far it has come, 0 to 1: cells fade between the two. */
  focusFrom?: number;
  focusT?: number;
}

// ---- where things are ---------------------------------------------------------------------------

/** A cell index along one axis as a world coordinate, sub-cubes `g` apart. */
function along(i: number, g: number): number {
  return i - 4 + g * (Math.floor(i / 3) - 1);
}

/** Where a cell of the cube sits; y is flipped so that index 0 is on top, as on the flat boards. */
function cubePoint(x: number, y: number, z: number, g: number, out: number[]): number[] {
  out[0] = along(x, g);
  out[1] = -along(y, g);
  out[2] = along(z, g);
  return out;
}

/**
 * The world box a sub-cube of the cube covers, edges included, grown by `inflate`, written into
 * `lo` and `hi` rather than returned: it is asked thirty times a frame.
 */
function subcubeBounds(at: readonly number[], g: number, inflate: number, lo: number[], hi: number[]): void {
  for (let axis = 0; axis < 3; axis++) {
    const a = along(at[axis]! * 3, g);
    const b = along(at[axis]! * 3 + 2, g);
    lo[axis] = (axis === 1 ? -b : a) - 0.5 - inflate;
    hi[axis] = (axis === 1 ? -a : b) + 0.5 + inflate;
  }
}

const sight = new WeakMap<Geometry, Uint8Array[]>();

/**
 * The cells a sub-cube's 27 see, itself included, as a mask over the cube: every cell that shares
 * a block with it along at least two axes. A cell's peers are its three lines and three boxes; the
 * boxes lie inside the sub-cube, and the lines through its cells sweep out three rods of 3x3x9 — 189
 * cells, the sub-cube and the six beside it in line. Nothing else can bear on what the sub-cube
 * holds.
 */
export function seenBy(geo: Geometry, index: number): Uint8Array {
  let masks = sight.get(geo);
  if (!masks) {
    masks = [];
    sight.set(geo, masks);
  }
  let mask = masks[index];
  if (!mask) {
    mask = new Uint8Array(geo.cellCount);
    const at = geo.subcubes[index]!.at;
    for (let c = 0; c < geo.cellCount; c++) {
      let shared = 0;
      for (let a = 0; a < 3; a++) if (Math.floor(geo.coords[c * 3 + a]! / 3) === at[a]) shared++;
      if (shared >= 2) mask[c] = 1;
    }
    masks[index] = mask;
  }
  return mask;
}

/** How much of a cell the cube shows under a focus: 1 for all of it, 0 for none. */
function shown(geo: Geometry, focus: number, cell: number): number {
  return focus < 0 ? 1 : seenBy(geo, focus)[cell]!;
}

/** Whether every one of these cells holds a value. */
function full(cells: Int16Array, values: Uint8Array): boolean {
  for (let i = 0; i < cells.length; i++) if (!values[cells[i]!]) return false;
  return true;
}

// ---- small helpers ------------------------------------------------------------------------------

export function mix(a: RGB, b: RGB, t: number): RGB {
  return [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
}

/** Grows past full size and settles back: a digit arriving. */
function pop(t: number): number {
  if (t < 0.32) {
    const k = t / 0.32;
    return 0.25 + 1.1 * (1 - (1 - k) * (1 - k));
  }
  const k = (t - 0.32) / 0.68;
  return 1.35 - 0.35 * k * k * (3 - 2 * k);
}

function box(seg: Batch, lo: readonly number[], hi: readonly number[], c: RGB, a: number, width: number): void {
  for (let i = 0; i < 8; i++)
    for (let b = 1; b < 8; b <<= 1) {
      if (i & b) continue;
      const j = i | b;
      seg.segment(
        i & 1 ? hi[0]! : lo[0]!,
        i & 2 ? hi[1]! : lo[1]!,
        i & 4 ? hi[2]! : lo[2]!,
        j & 1 ? hi[0]! : lo[0]!,
        j & 2 ? hi[1]! : lo[1]!,
        j & 4 ? hi[2]! : lo[2]!,
        c,
        a,
        width,
      );
    }
}

/** A square in the plane perpendicular to `axis` at `at`, spanning [lo, hi] on the other two. */
function square(seg: Batch, axis: number, at: number, lo: readonly number[], hi: readonly number[], c: RGB, a: number, width: number): void {
  const u = (axis + 1) % 3;
  const w = (axis + 2) % 3;
  const corner = (cu: number, cw: number) => {
    const p = [0, 0, 0];
    p[axis] = at;
    p[u] = cu;
    p[w] = cw;
    return p;
  };
  const ps = [corner(lo[u]!, lo[w]!), corner(hi[u]!, lo[w]!), corner(hi[u]!, hi[w]!), corner(lo[u]!, hi[w]!)];
  for (let i = 0; i < 4; i++) {
    const p = ps[i]!;
    const q = ps[(i + 1) % 4]!;
    seg.segment(p[0]!, p[1]!, p[2]!, q[0]!, q[1]!, q[2]!, c, a, width);
  }
}

// ---- the cells ----------------------------------------------------------------------------------

/**
 * One cell as the shown digit sees it, added to the scene at (x, y, z). Shared by both views, which
 * differ only in where a cell sits and how big a speck is. `fade` below 1 is a cell on its way in or
 * out as the focus changes: drawn smaller, and neither pickable nor marked until it has arrived.
 */
function drawCell(scene: Scene, s: SceneState, f: Frame, cell: number, x: number, y: number, z: number, speck: number, grey: RGB, fade = 1): void {
  const { values, givens, cand, digit, anim } = s;
  const { pal, now } = f;
  const colour = pal.digits[digit - 1]!;
  const m = bit(digit);
  const v = values[cell]!;
  let r: number;

  if (v === digit) {
    r = R_PLACED;
    const t = (now - anim.placedAt[cell]!) / POP_MS;
    if (anim.placedAt[cell]! > 0 && t >= 0 && t < 1) {
      r *= pop(t);
      scene.overlays.sphere(x, y, z, 0.95 * fade, colour, 0.55 * (1 - t), STYLE.glow);
      scene.busyUntil = Math.max(scene.busyUntil, anim.placedAt[cell]! + POP_MS);
    }
    scene.spheres.sphere(x, y, z, r * fade, colour, 1, givens[cell] ? STYLE.given : STYLE.solid);
  } else if (!v && cand[cell]! & m) {
    r = R_CAND;
    scene.spheres.sphere(x, y, z, r * fade, colour, 0.9, STYLE.ghost);
  } else {
    r = speck;
    scene.spheres.sphere(x, y, z, r * fade, grey, 1, STYLE.solid);
    // the digit's candidate here has just gone: it shrinks away rather than vanishing
    const t = (now - anim.lostAt[cell]!) / LOST_MS;
    if (anim.lostBits[cell]! & m && anim.lostAt[cell]! > 0 && t >= 0 && t < 1 && v !== digit) {
      scene.spheres.sphere(x, y, z, (R_CAND * (1 - t) + speck * t) * fade, colour, 0.7 * (1 - t), STYLE.ghost);
      scene.busyUntil = Math.max(scene.busyUntil, anim.lostAt[cell]! + LOST_MS);
    }
  }
  if (fade < 1) return;

  const k = scene.pickCount++;
  scene.pickCell[k] = cell;
  scene.pickPos[k * 3] = x;
  scene.pickPos[k * 3 + 1] = y;
  scene.pickPos[k * 3 + 2] = z;
  scene.pickRadius[k] = Math.max(r, R_CAND);
  scene.where[cell * 3] = x;
  scene.where[cell * 3 + 1] = y;
  scene.where[cell * 3 + 2] = z;
}

/** The rings and crosses over the cells: selection, pointer, reach, help, hint and moments. */
function drawMarks(scene: Scene, s: SceneState, f: Frame): void {
  const { geo, values, cand, digit, selected, help, lit, hint, anim } = s;
  const { pal, now, hover } = f;
  const at = (cell: number) => {
    const i = cell * 3;
    const x = scene.where[i]!;
    return Number.isNaN(x) ? null : ([x, scene.where[i + 1]!, scene.where[i + 2]!] as const);
  };
  const ring = (cell: number, r: number, c: RGB, a: number, style: number = STYLE.ring) => {
    const p = at(cell);
    if (p) scene.overlays.sphere(p[0], p[1], p[2], r, c, a, style);
  };
  const m = bit(digit);

  // what the cell under the pointer would do, or what stops the digit going there
  if (hover >= 0) {
    if (!values[hover] && cand[hover]! & m) {
      for (const p of geo.peers[hover]!) if (!values[p] && cand[p]! & m) ring(p, 0.27, pal.bad, 0.8);
    } else if (!values[hover]) {
      const from = at(hover);
      for (const p of geo.peers[hover]!) {
        if (values[p] !== digit) continue;
        ring(p, 0.46, pal.bad, 0.95);
        const to = at(p);
        if (from && to) scene.segments.segment(from[0], from[1], from[2], to[0], to[1], to[2], pal.bad, 0.85, 2);
      }
    }
    if (hover !== selected) ring(hover, 0.44, pal.text, 0.75);
  }
  if (selected >= 0) ring(selected, 0.47, pal.accent, 1);

  // help on cells: where each key move for the digit writes, and what it strikes
  const hinted = hint && digitOf(hint) === digit ? hint : null;
  if (help === 'cells' && !hinted) {
    for (const move of lit) {
      if (move.place) ring(move.place.cell, 0.45, pal.gold, 0.95);
      for (const e of move.eliminate) ring(e.cell, 0.3, pal.bad, 0.95, STYLE.cross);
    }
  }
  if (hinted) {
    for (const c of hinted.cells) ring(c, 0.5, pal.accent, 0.3, STYLE.glow);
    if (hinted.place) ring(hinted.place.cell, 0.5, pal.gold, 1);
    for (const e of hinted.eliminate) ring(e.cell, 0.32, pal.bad, 1, STYLE.cross);
  }

  for (const p of anim.pulses) {
    const t = (now - p.at) / PULSE_MS;
    if (t < 0 || t >= 1) continue;
    ring(p.cell, 0.45 + 0.7 * t, pal[p.tone], 0.85 * (1 - t), STYLE.glow);
    scene.busyUntil = Math.max(scene.busyUntil, p.at + PULSE_MS);
  }
}

// ---- the cube -----------------------------------------------------------------------------------

const point: number[] = [0, 0, 0];
const bounds: number[][] = [
  [0, 0, 0],
  [0, 0, 0],
];

export function buildCube(scene: Scene, s: SceneState, f: Frame): void {
  scene.reset();
  const { geo, selected, help, lit, anim, values } = s;
  const { pal, now } = f;
  const g = f.spread * SPREAD_GAP;
  const burst = burstAmount(anim, now);
  if (burst > 0) scene.busyUntil = anim.burstAt + BURST_MS;
  const half = 4.5 + g;
  scene.radius = half * 1.5;

  const grey = mix(pal.muted, pal.bg, 0.3);
  // a cell's share of the picture: what the focus shows, eased from what the last one showed
  const travel = f.focusT ?? 1;
  const from = f.focusFrom ?? s.focus;
  const ease = travel * travel * (3 - 2 * travel);
  for (let cell = 0; cell < geo.cellCount; cell++) {
    const [x, y, z] = cubePoint(geo.coords[cell * 3]!, geo.coords[cell * 3 + 1]!, geo.coords[cell * 3 + 2]!, g, point);
    const k = burst > 0 ? 1 + burst * (0.9 + ((cell * 7919) % 97) / 97) : 1;
    const target = shown(geo, s.focus, cell);
    const fade = travel >= 1 ? target : shown(geo, from, cell) + (target - shown(geo, from, cell)) * ease;
    if (target === 0) {
      const h = scene.hiddenCount++;
      scene.hiddenCell[h] = cell;
      scene.hiddenPos[h * 3] = x! * k;
      scene.hiddenPos[h * 3 + 1] = y! * k;
      scene.hiddenPos[h * 3 + 2] = z! * k;
    }
    if (fade > 0.01) drawCell(scene, s, f, cell, x! * k, y! * k, z! * k, R_DOT, grey, fade);
  }
  drawMarks(scene, s, f);

  const seg = scene.segments;
  const lo = bounds[0]!;
  const hi = bounds[1]!;
  const boundsOf = (index: number, inflate: number) => subcubeBounds(geo.subcubes[index]!.at, g, inflate, lo, hi);

  // the 27 blocks, faint; the finished ones gold, flashing as they finish
  const faint = mix(pal.line, pal.bg, 0.1);
  for (let i = 0; i < geo.subcubes.length; i++) {
    boundsOf(i, 0);
    const done = full(geo.subcubes[i]!.cells, values);
    const t = (now - anim.completedAt[i]!) / COMPLETE_MS;
    if (anim.completedAt[i]! > 0 && t >= 0 && t < 1) {
      box(seg, lo, hi, pal.gold, 1 - 0.5 * t, 1.4 + 3 * (1 - t));
      scene.busyUntil = Math.max(scene.busyUntil, anim.completedAt[i]! + COMPLETE_MS);
    } else if (done) box(seg, lo, hi, pal.gold, 0.45, 1.2);
    else box(seg, lo, hi, faint, 0.5, 1);
  }

  // where the key moves for this digit are, and where the close-up is
  if (help !== 'off') {
    const seen = new Set<number>();
    for (const move of lit) {
      const index = subcubeOf(geo, move);
      if (index < 0 || seen.has(index)) continue;
      seen.add(index);
      boundsOf(index, 0.14);
      box(seg, lo, hi, pal.lime, 0.95, 2.2);
    }
  }
  const own = selected >= 0 ? geo.cellSubcube[selected]! : -1;
  if (own >= 0) {
    boundsOf(own, 0.26);
    box(seg, lo, hi, pal.accent, 0.95, 2.2);
  }

  // the three lines through the cell under the pointer
  const hover = f.hover;
  if (hover >= 0 && hover < geo.cellCount) {
    const c = [geo.coords[hover * 3]!, geo.coords[hover * 3 + 1]!, geo.coords[hover * 3 + 2]!];
    for (let a = 0; a < 3; a++) {
      const p = [...c];
      p[a] = 0;
      const from = cubePoint(p[0]!, p[1]!, p[2]!, g, [0, 0, 0]);
      p[a] = 8;
      const to = cubePoint(p[0]!, p[1]!, p[2]!, g, [0, 0, 0]);
      const dir = a === 1 ? -0.5 : 0.5;
      from[a]! -= dir;
      to[a]! += dir;
      seg.segment(from[0]!, from[1]!, from[2]!, to[0]!, to[1]!, to[2]!, pal.axis[a as 0 | 1 | 2], 0.7, 1.5);
    }
  }

  // which way is which: x, y and z from the first cell's corner, in the axes' colours
  gizmo(seg, -half, half, -half, 3, pal);
}

function gizmo(seg: Batch, x: number, y: number, z: number, length: number, pal: Palette): void {
  seg.segment(x, y, z, x + length, y, z, pal.axis[0], 1, 3);
  seg.segment(x, y, z, x, y - length, z, pal.axis[1], 1, 3);
  seg.segment(x, y, z, x, y, z + length, pal.axis[2], 1, 3);
}

// ---- the sub-cube -------------------------------------------------------------------------------

/** How far apart the close-up's cells are: room to see the middle one between the others. */
const CLOSE_STEP = 1.15;

export function buildSubcube(scene: Scene, s: SceneState, f: Frame): void {
  scene.reset();
  const { geo, selected, help, lit, anim, values } = s;
  const { pal, now } = f;
  scene.radius = 1.5 * CLOSE_STEP * 1.62;
  if (selected < 0) return;
  const index = geo.cellSubcube[selected]!;
  const sc = geo.subcubes[index];
  if (!sc) return;
  const base = sc.at.map((b) => b * 3);
  const burst = burstAmount(anim, now);
  const local = (i: number) => (i - 1) * CLOSE_STEP;
  const grey = mix(pal.muted, pal.bg, 0.15);

  for (let slot = 0; slot < sc.cells.length; slot++) {
    const cell = sc.cells[slot]!;
    const i = geo.coords[cell * 3]! - base[0]!;
    const j = geo.coords[cell * 3 + 1]! - base[1]!;
    const k = geo.coords[cell * 3 + 2]! - base[2]!;
    const spread = burst > 0 ? 1 + burst * (0.6 + ((cell * 7919) % 97) / 160) : 1;
    drawCell(scene, s, f, cell, local(i) * spread, -local(j) * spread, local(k) * spread, R_DOT_CLOSE, grey);
  }
  drawMarks(scene, s, f);

  const seg = scene.segments;
  const e = CLOSE_STEP + 0.5;
  const lo = [-e, -e, -e];
  const hi = [e, e, e];
  const keyHere = help !== 'off' && lit.some((m) => subcubeOf(geo, m) === index);
  const done = full(sc.cells, values);
  const t = (now - anim.completedAt[index]!) / COMPLETE_MS;
  if (anim.completedAt[index]! > 0 && t >= 0 && t < 1) {
    box(seg, lo, hi, pal.gold, 1 - 0.4 * t, 1.5 + 3 * (1 - t));
    scene.busyUntil = Math.max(scene.busyUntil, anim.completedAt[index]! + COMPLETE_MS);
  } else box(seg, lo, hi, keyHere ? pal.lime : done ? pal.gold : mix(pal.line, pal.text, 0.25), keyHere ? 0.95 : 0.6, keyHere ? 2.2 : 1.2);

  // the three layers through the cell under the pointer, or the selected one: the digit sits once in each
  const focus = f.hover >= 0 && geo.cellSubcube[f.hover] === index ? f.hover : selected;
  if (geo.cellSubcube[focus] === index) {
    const off = [0, 1, 2].map((a) => geo.coords[focus * 3 + a]! - base[a]!);
    const inset = 0.08;
    const slo = [-e + inset, -e + inset, -e + inset];
    const shi = [e - inset, e - inset, e - inset];
    for (let a = 0; a < 3; a++) {
      const at = a === 1 ? -local(off[a]!) : local(off[a]!);
      square(seg, a, at, slo, shi, pal.axis[a as 0 | 1 | 2], 0.75, 1.6);
    }
  }
  gizmo(seg, -e, e, -e, 1.1, pal);
}

// ---- picking ------------------------------------------------------------------------------------

const scratch: Projected = { x: 0, y: 0, depth: 0, scale: 0 };

/** The cell drawn under a point of the view, nearest first; -1 for none. `x` and `y` in CSS pixels. */
export function pick(scene: Scene, cam: Camera, x: number, y: number): number {
  let best = -1;
  let bestDepth = Infinity;
  for (let k = 0; k < scene.pickCount; k++) {
    const p = project(cam, scene.pickPos[k * 3]!, scene.pickPos[k * 3 + 1]!, scene.pickPos[k * 3 + 2]!, scratch);
    const reach = Math.max(PICK_MIN_PX, scene.pickRadius[k]! * p.scale);
    const dx = p.x - x;
    const dy = p.y - y;
    if (dx * dx + dy * dy <= reach * reach && p.depth < bestDepth) {
      best = scene.pickCell[k]!;
      bestDepth = p.depth;
    }
  }
  return best;
}

/**
 * The sub-cube under a point where a focus has hidden the cells, nearest first; -1 for none. Each
 * hidden cell counts as a cell's width across, so a click anywhere inside a hidden sub-cube's box
 * lands on it — and a click between the boxes, or off the cube, lands on nothing.
 */
export function pickHidden(scene: Scene, cam: Camera, geo: Geometry, x: number, y: number): number {
  let best = -1;
  let bestDepth = Infinity;
  for (let k = 0; k < scene.hiddenCount; k++) {
    const p = project(cam, scene.hiddenPos[k * 3]!, scene.hiddenPos[k * 3 + 1]!, scene.hiddenPos[k * 3 + 2]!, scratch);
    const reach = 0.6 * p.scale;
    const dx = p.x - x;
    const dy = p.y - y;
    if (dx * dx + dy * dy <= reach * reach && p.depth < bestDepth) {
      best = geo.cellSubcube[scene.hiddenCell[k]!]!;
      bestDepth = p.depth;
    }
  }
  return best;
}
