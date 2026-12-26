import { useEffect, useRef } from 'react';
import { AXES, N, coordsOf, type Axis, type Geometry } from '../model/geometry';
import { bit } from '../model/digits';
import { litMoves, type Derived, type HelpLevel } from './derive';
import { FX_MS, type Fx } from './fx';

/**
 * The cube in three dimensions: the overview the plan wants for progress and celebration, not for
 * input — though a click on it still picks the cell under the pointer.
 *
 * - **The cube** is a lattice of 729 points, a placed digit a dot in that digit's colour. The three
 *   slices through the selected cell are drawn as faint planes in their axes' colours, which is the
 *   link between this and the three flat planes beside it, and every slice that is complete is a
 *   gold frame: a finished cube is a cage of 27 gold planes, and getting there is visible from the
 *   first one. The selected cell's sub-cube is a wire box, and so is every sub-cube the sub-cube
 *   rule has a move in: where to look, for the close-up in the other tab.
 * - **The surface** is drawn as what it is, six faces of digits on a box.
 *
 * One canvas, drawn by hand, because 729 points is a few hundred microseconds of canvas and would
 * be 729 DOM nodes re-laid every frame of a rotation. It turns by itself slowly while nobody is
 * dragging it, and not at all for anybody who asked the system for less motion.
 */

interface OverviewProps {
  geo: Geometry;
  values: Uint8Array;
  givens: Uint8Array;
  derived: Derived;
  selected: number;
  lens: number;
  fx: readonly Fx[];
  help: HelpLevel;
  /** The resolved theme, so the palette is read again when it changes. */
  theme: string;
  onPick: (cell: number) => void;
}

interface Palette {
  digits: string[];
  text: string;
  muted: string;
  accent: string;
  gold: string;
  axis: string[];
  subcube: string;
  face: string;
  faceGiven: string;
  line: string;
  empty: string;
}

const reduceMotion = () => typeof window !== 'undefined' && !!window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

export function Overview3D(props: OverviewProps) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const latest = useRef(props);
  latest.current = props;
  const view = useRef({ yaw: 0.62, pitch: 0.48, distance: 26, lastTouch: -Infinity, dragging: false });

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    let ctx: CanvasRenderingContext2D | null = null;
    try {
      ctx = canvas.getContext('2d');
    } catch {
      return;
    }
    if (!ctx) return;

    let palette = readPalette(canvas);
    let paletteTheme = latest.current.theme;
    let width = 0;
    let height = 0;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const resize = () => {
      width = canvas.clientWidth;
      height = canvas.clientHeight;
      canvas.width = Math.round(width * dpr);
      canvas.height = Math.round(height * dpr);
    };
    resize();
    const observer = new ResizeObserver(resize);
    observer.observe(canvas);

    let last = performance.now();
    let frame = 0;
    const still = reduceMotion();

    const draw = (now: number) => {
      const dt = Math.min(64, now - last);
      last = now;
      const p = latest.current;
      if (p.theme !== paletteTheme) {
        palette = readPalette(canvas);
        paletteTheme = p.theme;
      }
      const v = view.current;
      if (!still && !v.dragging && now - v.lastTouch > 4000) v.yaw += dt * 0.00012;
      // put away behind the sub-cube's tab: nothing to draw, so draw nothing
      if (width === 0 || height === 0) {
        frame = requestAnimationFrame(draw);
        return;
      }

      ctx!.setTransform(dpr, 0, 0, dpr, 0, 0);
      ctx!.clearRect(0, 0, width, height);
      const camera = makeCamera(v.yaw, v.pitch, v.distance, width, height, p.geo.kind === 'surface' ? 1.4 : 1);
      if (p.geo.kind === 'cube') drawCube(ctx!, p, camera, palette, now);
      else drawSurface(ctx!, p, camera, palette, now);

      frame = requestAnimationFrame(draw);
    };
    frame = requestAnimationFrame(draw);

    // Turning and picking. A press that hardly moved is a click and picks a cell; anything more is
    // a turn. The wheel moves the camera in and out.
    let down: { x: number; y: number; yaw: number; pitch: number; moved: boolean } | null = null;
    const onDown = (e: PointerEvent) => {
      canvas.setPointerCapture(e.pointerId);
      down = { x: e.clientX, y: e.clientY, yaw: view.current.yaw, pitch: view.current.pitch, moved: false };
      view.current.dragging = true;
    };
    const onMove = (e: PointerEvent) => {
      if (!down) return;
      const dx = e.clientX - down.x;
      const dy = e.clientY - down.y;
      if (Math.abs(dx) + Math.abs(dy) > 4) down.moved = true;
      if (!down.moved) return;
      view.current.yaw = down.yaw - dx * 0.008;
      view.current.pitch = Math.max(-1.45, Math.min(1.45, down.pitch + dy * 0.008));
    };
    const onUp = (e: PointerEvent) => {
      if (down && !down.moved) {
        const rect = canvas.getBoundingClientRect();
        const v = view.current;
        const camera = makeCamera(v.yaw, v.pitch, v.distance, width, height, latest.current.geo.kind === 'surface' ? 1.4 : 1);
        const cell = pick(latest.current.geo, camera, e.clientX - rect.left, e.clientY - rect.top);
        if (cell >= 0) latest.current.onPick(cell);
      }
      down = null;
      view.current.dragging = false;
      view.current.lastTouch = performance.now();
    };
    const onWheel = (e: WheelEvent) => {
      e.preventDefault();
      view.current.distance = Math.max(15, Math.min(48, view.current.distance * (1 + e.deltaY * 0.001)));
      view.current.lastTouch = performance.now();
    };
    canvas.addEventListener('pointerdown', onDown);
    canvas.addEventListener('pointermove', onMove);
    canvas.addEventListener('pointerup', onUp);
    canvas.addEventListener('pointercancel', onUp);
    canvas.addEventListener('wheel', onWheel, { passive: false });

    return () => {
      cancelAnimationFrame(frame);
      observer.disconnect();
      canvas.removeEventListener('pointerdown', onDown);
      canvas.removeEventListener('pointermove', onMove);
      canvas.removeEventListener('pointerup', onUp);
      canvas.removeEventListener('pointercancel', onUp);
      canvas.removeEventListener('wheel', onWheel);
    };
  }, []);

  return <canvas ref={canvasRef} className="overview" aria-label="The puzzle in three dimensions. Drag to turn it." />;
}

// ---- the camera ---------------------------------------------------------------------------------

interface Camera {
  cos1: number;
  sin1: number;
  cos2: number;
  sin2: number;
  distance: number;
  focal: number;
  cx: number;
  cy: number;
}

/**
 * `zoom` brings the surface closer than the cube: it is a solid box rather than a lattice you look
 * into, and it has its digits to read.
 */
function makeCamera(yaw: number, pitch: number, distance: number, width: number, height: number, zoom = 1): Camera {
  return {
    cos1: Math.cos(yaw),
    sin1: Math.sin(yaw),
    cos2: Math.cos(pitch),
    sin2: Math.sin(pitch),
    distance,
    focal: Math.min(width, height) * 1.55 * zoom,
    cx: width / 2,
    cy: height / 2,
  };
}

/** Where a point in cube space (centred, one unit a cell) lands: screen x, y, depth and scale. */
function project(cam: Camera, x: number, y: number, z: number): [number, number, number, number] {
  const x1 = x * cam.cos1 + z * cam.sin1;
  const z1 = -x * cam.sin1 + z * cam.cos1;
  const y2 = y * cam.cos2 - z1 * cam.sin2;
  const z2 = y * cam.sin2 + z1 * cam.cos2;
  const depth = z2 + cam.distance;
  const s = cam.focal / depth;
  return [cam.cx + x1 * s, cam.cy + y2 * s, depth, s];
}

const HALF = (N - 1) / 2;

const scratch = {
  px: new Float32Array(N * N * N),
  py: new Float32Array(N * N * N),
  depth: new Float32Array(N * N * N),
  scale: new Float32Array(N * N * N),
  order: new Uint16Array(N * N * N),
};

/** `project`, written into the scratch arrays at `i` rather than returned as a new array. */
function projectInto(cam: Camera, x: number, y: number, z: number, i: number): void {
  const x1 = x * cam.cos1 + z * cam.sin1;
  const z1 = -x * cam.sin1 + z * cam.cos1;
  const y2 = y * cam.cos2 - z1 * cam.sin2;
  const z2 = y * cam.sin2 + z1 * cam.cos2;
  const depth = z2 + cam.distance;
  const s = cam.focal / depth;
  scratch.px[i] = cam.cx + x1 * s;
  scratch.py[i] = cam.cy + y2 * s;
  scratch.depth[i] = depth;
  scratch.scale[i] = s;
}

// ---- effects ------------------------------------------------------------------------------------

/** How strongly each cell is lit by the live effects right now, 0 to 1, and how far the finale has thrown it. */
const NO_BOOST = new Float32Array(N * N * N);

function boosts(geo: Geometry, fx: readonly Fx[], now: number): { lit: Float32Array; gold: Float32Array; burst: number } {
  if (fx.length === 0) return { lit: NO_BOOST, gold: NO_BOOST, burst: 0 };
  const lit = new Float32Array(geo.cellCount);
  const gold = new Float32Array(geo.cellCount);
  let burst = 0;
  for (const f of fx) {
    if (f.kind === 'solved') {
      const t = (now - f.at) / FX_MS.solved;
      if (t >= 0 && t < 1) burst = Math.sin(Math.PI * Math.min(1, t * 1.4)) * (1 - t * 0.3);
      continue;
    }
    const length = FX_MS[f.kind];
    f.cells.forEach((cell, i) => {
      const t = (now - f.at - (f.delays[i] ?? 0)) / length;
      if (t < 0 || t > 1) return;
      const k = Math.sin(Math.PI * t);
      if (f.kind === 'house' || f.kind === 'slice' || f.kind === 'digit') gold[cell] = Math.max(gold[cell]!, k);
      else lit[cell] = Math.max(lit[cell]!, f.kind === 'cascade' ? k * 0.6 : k);
    });
  }
  return { lit, gold, burst };
}

// ---- the cube -----------------------------------------------------------------------------------

function drawCube(ctx: CanvasRenderingContext2D, p: OverviewProps, cam: Camera, pal: Palette, now: number) {
  const { geo, values, givens, selected, lens, derived } = p;
  const [sx, sy, sz] = coordsOf(geo, selected);
  const { lit, gold, burst } = boosts(geo, p.fx, now);

  // The completed slices as gold frames, then the selected cell's three planes in their axes' colours.
  for (const slice of geo.slices) {
    if (derived.slices[slice.index]!.complete) drawSlicePlane(ctx, cam, slice.axis, slice.at, pal.gold, 0.035, 0.7);
  }
  const selectedAt = [sx, sy, sz];
  for (const axis of AXES) drawSlicePlane(ctx, cam, axis, selectedAt[axis]!, pal.axis[axis]!, 0.05, 0.55);

  for (const f of p.fx) {
    if (f.kind !== 'slice') continue;
    const t = (now - f.at) / FX_MS.slice;
    if (t < 0 || t > 1) continue;
    const slice = geo.slices[f.slices[0]!]!;
    drawSlicePlane(ctx, cam, slice.axis, slice.at, pal.gold, 0.35 * (1 - t), 1 - t);
  }

  // The sub-cubes the sub-cube rule has a move in, and the selected cell's own, as wire boxes: what
  // the close-up in the other tab is a close-up of.
  if (p.help !== 'off') {
    const lit = new Set<number>();
    for (const m of litMoves(derived)) if (m.subcube !== undefined) lit.add(m.subcube);
    for (const index of lit) drawBox(ctx, cam, geo.subcubes[index]!.at, pal.subcube, 0.75, 1.6);
  }
  const own = geo.subcubes[geo.cellSubcube[selected]!];
  if (own) drawBox(ctx, cam, own.at, pal.accent, 0.55, 1.2);

  // Projected once a frame into arrays kept between frames: 729 points sixty times a second is
  // garbage the collector would otherwise have to come back for in the middle of a turn.
  const n = geo.cellCount;
  const { px, py, depth, scale } = scratch;
  const order = scratch.order.subarray(0, n);
  for (let cell = 0; cell < n; cell++) {
    let x = geo.coords[cell * 3]! - HALF;
    let y = geo.coords[cell * 3 + 1]! - HALF;
    let z = geo.coords[cell * 3 + 2]! - HALF;
    if (burst > 0) {
      const k = 1 + burst * (0.9 + ((cell * 7919) % 97) / 97);
      x *= k;
      y *= k;
      z *= k;
    }
    projectInto(cam, x, y, z, cell);
    order[cell] = cell;
  }
  order.sort((a, b) => depth[b]! - depth[a]!);

  for (const cell of order) {
    const x = px[cell]!;
    const y = py[cell]!;
    const s = scale[cell]!;
    const v = values[cell]!;
    const inFocus = geo.coords[cell * 3] === sx || geo.coords[cell * 3 + 1] === sy || geo.coords[cell * 3 + 2] === sz;
    let alpha = inFocus ? 1 : 0.42;
    let radius = v ? 0.26 * s : 0.075 * s;
    let color = v ? pal.digits[v - 1]! : pal.empty;

    if (lens) {
      if (v === lens) {
        radius *= 1.45;
        alpha = 1;
      } else if (!v && derived.cand[cell]! & bit(lens)) {
        color = pal.digits[lens - 1]!;
        radius = 0.12 * s;
        alpha = 0.85;
      } else {
        alpha *= 0.22;
      }
    }

    const glow = lit[cell]!;
    const shine = gold[cell]!;
    if (glow > 0 || shine > 0) {
      ctx.globalAlpha = Math.max(glow, shine) * 0.55;
      ctx.fillStyle = shine > glow ? pal.gold : color;
      ctx.beginPath();
      ctx.arc(x, y, radius * (1.8 + 1.6 * Math.max(glow, shine)), 0, Math.PI * 2);
      ctx.fill();
      radius *= 1 + 0.6 * glow;
      alpha = 1;
    }

    ctx.globalAlpha = alpha;
    ctx.fillStyle = color;
    ctx.beginPath();
    ctx.arc(x, y, Math.max(0.6, radius), 0, Math.PI * 2);
    ctx.fill();
    if (givens[cell] && radius > 2.5) {
      ctx.globalAlpha = alpha * 0.9;
      ctx.strokeStyle = pal.text;
      ctx.lineWidth = Math.max(0.6, radius * 0.18);
      ctx.stroke();
    }
  }

  // the selected cell last, on top of everything
  const [x, y, , s] = project(cam, sx - HALF, sy - HALF, sz - HALF);
  ctx.globalAlpha = 1;
  ctx.strokeStyle = pal.accent;
  ctx.lineWidth = 2;
  ctx.beginPath();
  ctx.arc(x, y, Math.max(5, 0.5 * s), 0, Math.PI * 2);
  ctx.stroke();
  ctx.globalAlpha = 1;
}

/** A sub-cube, given by where it sits in blocks, as the twelve edges of a box. */
function drawBox(ctx: CanvasRenderingContext2D, cam: Camera, at: readonly number[], color: string, alpha: number, width: number) {
  const lo = at.map((b) => b * 3 - 0.5 - HALF);
  const corner = (i: number) => project(cam, lo[0]! + (i & 1 ? 3 : 0), lo[1]! + (i & 2 ? 3 : 0), lo[2]! + (i & 4 ? 3 : 0));
  const pts = [0, 1, 2, 3, 4, 5, 6, 7].map(corner);
  ctx.globalAlpha = alpha;
  ctx.strokeStyle = color;
  ctx.lineWidth = width;
  ctx.beginPath();
  for (let i = 0; i < 8; i++)
    for (const bitOf of [1, 2, 4]) {
      if (i & bitOf) continue;
      const a = pts[i]!;
      const b = pts[i | bitOf]!;
      ctx.moveTo(a[0], a[1]);
      ctx.lineTo(b[0], b[1]);
    }
  ctx.stroke();
  ctx.globalAlpha = 1;
}

/** A slice of the cube as a square in space, filled faintly and outlined. */
function drawSlicePlane(
  ctx: CanvasRenderingContext2D,
  cam: Camera,
  axis: Axis,
  at: number,
  color: string,
  fill: number,
  stroke: number,
) {
  const e = HALF + 0.5;
  const corners = [
    [-e, -e],
    [e, -e],
    [e, e],
    [-e, e],
  ].map(([a, b]) => {
    const q = [0, 0, 0];
    q[axis] = at - HALF;
    q[(axis + 1) % 3] = a!;
    q[(axis + 2) % 3] = b!;
    return project(cam, q[0]!, q[1]!, q[2]!);
  });
  ctx.beginPath();
  corners.forEach(([x, y], i) => (i === 0 ? ctx.moveTo(x, y) : ctx.lineTo(x, y)));
  ctx.closePath();
  ctx.globalAlpha = fill;
  ctx.fillStyle = color;
  ctx.fill();
  ctx.globalAlpha = stroke;
  ctx.strokeStyle = color;
  ctx.lineWidth = 1.2;
  ctx.stroke();
  ctx.globalAlpha = 1;
}

// ---- the surface --------------------------------------------------------------------------------

/** A face of the box: the slice, its outward direction, and its two in-plane axes. */
function faceOf(geo: Geometry, slice: number) {
  const s = geo.slices[slice]!;
  const sign = s.at === 0 ? -1 : 1;
  const u = ((s.axis + 1) % 3) as Axis;
  const w = ((s.axis + 2) % 3) as Axis;
  return { s, sign, u, w };
}

/** The four corners of a cell's sticker on a face, in cube space. */
function sticker(geo: Geometry, face: ReturnType<typeof faceOf>, cell: number): number[][] {
  const c = coordsOf(geo, cell).map((v) => v - HALF);
  const out: number[][] = [];
  for (const [a, b] of [
    [-0.5, -0.5],
    [0.5, -0.5],
    [0.5, 0.5],
    [-0.5, 0.5],
  ]) {
    const q = [...c];
    q[face.s.axis] = face.sign * (HALF + 0.5);
    q[face.u] = c[face.u]! + a!;
    q[face.w] = c[face.w]! + b!;
    out.push(q);
  }
  return out;
}

/** Whether a face points at the camera. */
function facing(cam: Camera, axis: Axis, sign: number): boolean {
  const n = [0, 0, 0];
  n[axis] = sign;
  const centre = n.map((v) => v * (HALF + 0.5));
  const [, , dc] = project(cam, centre[0]!, centre[1]!, centre[2]!);
  const outward = centre.map((v) => v * 1.1);
  const [, , dn] = project(cam, outward[0]!, outward[1]!, outward[2]!);
  return dn < dc;
}

function drawSurface(ctx: CanvasRenderingContext2D, p: OverviewProps, cam: Camera, pal: Palette, now: number) {
  const { geo, values, givens, selected, lens, derived } = p;
  const { lit, gold } = boosts(geo, p.fx, now);

  for (const slice of geo.slices) {
    const face = faceOf(geo, slice.index);
    if (!facing(cam, face.s.axis, face.sign)) continue;
    const complete = derived.slices[slice.index]!.complete;

    for (const cell of slice.cells) {
      const corners = sticker(geo, face, cell).map((q) => project(cam, q[0]!, q[1]!, q[2]!));
      const v = values[cell]!;
      const g = gold[cell]!;
      const l = lit[cell]!;

      ctx.beginPath();
      corners.forEach(([x, y], i) => (i === 0 ? ctx.moveTo(x, y) : ctx.lineTo(x, y)));
      ctx.closePath();
      ctx.globalAlpha = 1;
      ctx.fillStyle = cell === selected ? pal.accent : givens[cell] ? pal.faceGiven : pal.face;
      ctx.fill();
      if (lens && !v && derived.cand[cell]! & bit(lens)) {
        ctx.globalAlpha = 0.35;
        ctx.fillStyle = pal.digits[lens - 1]!;
        ctx.fill();
      }
      if (complete || g > 0 || l > 0) {
        ctx.globalAlpha = Math.max(complete ? 0.12 : 0, g * 0.7, l * 0.5);
        ctx.fillStyle = g >= l || complete ? pal.gold : pal.accent;
        ctx.fill();
      }
      ctx.globalAlpha = 0.5;
      ctx.strokeStyle = pal.line;
      ctx.lineWidth = 0.6;
      ctx.stroke();

      if (v) {
        const cx = corners.reduce((n, c) => n + c[0], 0) / 4;
        const cy = corners.reduce((n, c) => n + c[1], 0) / 4;
        const size = Math.abs(corners[0]![3]) * 0.62;
        if (size > 5) {
          ctx.globalAlpha = lens && v !== lens ? 0.35 : 1;
          ctx.fillStyle = cell === selected ? pal.face : pal.digits[v - 1]!;
          ctx.font = `${givens[cell] ? 700 : 500} ${size}px ui-sans-serif, system-ui, sans-serif`;
          ctx.textAlign = 'center';
          ctx.textBaseline = 'middle';
          ctx.fillText(String(v), cx, cy + size * 0.04);
        }
      }
    }

    // the box lines of the face, heavier than the cells'
    ctx.globalAlpha = 0.9;
    ctx.strokeStyle = complete ? pal.gold : pal.muted;
    ctx.lineWidth = complete ? 2 : 1.4;
    const e = HALF + 0.5;
    for (let k = 0; k <= 3; k++) {
      const t = -e + k * 3;
      for (const [a0, b0, a1, b1] of [
        [t, -e, t, e],
        [-e, t, e, t],
      ]) {
        const q0 = [0, 0, 0];
        const q1 = [0, 0, 0];
        q0[face.s.axis] = q1[face.s.axis] = face.sign * e;
        q0[face.u] = a0!;
        q0[face.w] = b0!;
        q1[face.u] = a1!;
        q1[face.w] = b1!;
        const [x0, y0] = project(cam, q0[0]!, q0[1]!, q0[2]!);
        const [x1, y1] = project(cam, q1[0]!, q1[1]!, q1[2]!);
        ctx.beginPath();
        ctx.moveTo(x0, y0);
        ctx.lineTo(x1, y1);
        ctx.stroke();
      }
    }
  }
  ctx.globalAlpha = 1;
}

// ---- picking ------------------------------------------------------------------------------------

function pick(geo: Geometry, cam: Camera, x: number, y: number): number {
  if (geo.kind === 'surface') {
    for (const slice of geo.slices) {
      const face = faceOf(geo, slice.index);
      if (!facing(cam, face.s.axis, face.sign)) continue;
      for (const cell of slice.cells) {
        const corners = sticker(geo, face, cell).map((q) => project(cam, q[0]!, q[1]!, q[2]!));
        if (inside(corners, x, y)) return cell;
      }
    }
    return -1;
  }

  let best = -1;
  let bestDepth = Infinity;
  for (let cell = 0; cell < geo.cellCount; cell++) {
    const [px, py, depth, s] = project(cam, geo.coords[cell * 3]! - HALF, geo.coords[cell * 3 + 1]! - HALF, geo.coords[cell * 3 + 2]! - HALF);
    const reach = Math.max(6, 0.4 * s);
    if ((px - x) ** 2 + (py - y) ** 2 <= reach * reach && depth < bestDepth) {
      best = cell;
      bestDepth = depth;
    }
  }
  return best;
}

function inside(poly: readonly (readonly number[])[], x: number, y: number): boolean {
  let hit = false;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const [xi, yi] = poly[i] as [number, number];
    const [xj, yj] = poly[j] as [number, number];
    if (yi > y !== yj > y && x < ((xj - xi) * (y - yi)) / (yj - yi) + xi) hit = !hit;
  }
  return hit;
}

// ---- colours ------------------------------------------------------------------------------------

function readPalette(canvas: HTMLCanvasElement): Palette {
  // read inside the lab: the tokens are on its shadow host, not on the document
  const style = getComputedStyle(canvas);
  const get = (name: string, fallback: string) => style.getPropertyValue(name).trim() || fallback;
  return {
    digits: Array.from({ length: 9 }, (_, i) => get(`--symbol-${i + 1}`, ['#de5956', '#fca00c', '#f8f676', '#4dbb91', '#a6ebff', '#0174c7', '#a57cff', '#ff98cc', '#835a00'][i]!)),
    text: get('--text', '#e4e8ee'),
    muted: get('--muted', '#8d97a8'),
    accent: get('--accent', '#6aa4f5'),
    gold: get('--gold', '#ffd166'),
    axis: [get('--axis-x', '#ff6b6b'), get('--axis-y', '#ffd43b'), get('--axis-z', '#4dabf7')],
    subcube: get('--tier-5', '#c6f432'),
    face: get('--cell-bg', '#121820'),
    faceGiven: get('--cell-given', '#1c2430'),
    line: get('--line-thin', '#2b3440'),
    empty: get('--muted', '#8d97a8'),
  };
}
