/**
 * The orbit camera both 3D views look through.
 *
 * The two views share one orientation — the sub-cube is a close-up of a piece of the cube, and it
 * reads as one only if it is turned the same way — and each has its own distance. Matrices are
 * column-major, as WebGL takes them, and the same numbers project a point for picking on the CPU,
 * so what is under the pointer is what was drawn there.
 *
 * World space puts the cube's centre at the origin with y up. A cell's y index runs downwards, as a
 * row number does on the flat boards, so the scene flips it (`scene.ts`).
 */

/** The angle across the shorter side of the view. */
export const FOV = 0.6;

const NEAR = 0.5;
const FAR = 200;

export interface Camera {
  /** World to view, column-major. */
  readonly view: Float32Array;
  /** View to clip, column-major. */
  readonly proj: Float32Array;
  width: number;
  height: number;
  /** Pixels per world unit at view depth 1. */
  focal: number;
}

/**
 * `yaw` turns the scene about the vertical axis, `pitch` tilts its top towards the viewer, and the
 * camera sits `distance` from the centre. `width` and `height` are in CSS pixels. Written into `out`
 * when given, so that a view turning sixty times a second makes no garbage doing it.
 */
export function orbitCamera(
  yaw: number,
  pitch: number,
  distance: number,
  width: number,
  height: number,
  out: Camera = { view: new Float32Array(16), proj: new Float32Array(16), width: 0, height: 0, focal: 0 },
): Camera {
  const cy = Math.cos(yaw);
  const sy = Math.sin(yaw);
  const cp = Math.cos(pitch);
  const sp = Math.sin(pitch);
  // Rx(pitch) · Ry(yaw), then pushed `distance` down the view axis.
  const v = out.view;
  v[0] = cy;
  v[1] = sp * sy;
  v[2] = -cp * sy;
  v[3] = 0;
  v[4] = 0;
  v[5] = cp;
  v[6] = sp;
  v[7] = 0;
  v[8] = sy;
  v[9] = -sp * cy;
  v[10] = cp * cy;
  v[11] = 0;
  v[12] = 0;
  v[13] = 0;
  v[14] = -distance;
  v[15] = 1;

  const w = Math.max(1, width);
  const h = Math.max(1, height);
  const focal = Math.min(w, h) / 2 / Math.tan(FOV / 2);
  const proj = out.proj;
  proj.fill(0);
  proj[0] = (2 * focal) / w;
  proj[5] = (2 * focal) / h;
  proj[10] = (FAR + NEAR) / (NEAR - FAR);
  proj[11] = -1;
  proj[14] = (2 * FAR * NEAR) / (NEAR - FAR);
  out.width = w;
  out.height = h;
  out.focal = focal;
  return out;
}

/** The distance at which a scene of this radius fills the shorter side of the view. */
export function fitDistance(radius: number): number {
  return radius / Math.sin(FOV / 2);
}

/** Where a world point lands, written into `out`: screen x and y in CSS pixels, view depth, pixels per unit there. */
export interface Projected {
  x: number;
  y: number;
  depth: number;
  scale: number;
}

export function project(cam: Camera, x: number, y: number, z: number, out: Projected): Projected {
  const m = cam.view;
  const vx = m[0]! * x + m[4]! * y + m[8]! * z + m[12]!;
  const vy = m[1]! * x + m[5]! * y + m[9]! * z + m[13]!;
  const vz = m[2]! * x + m[6]! * y + m[10]! * z + m[14]!;
  const depth = -vz;
  const scale = cam.focal / Math.max(1e-3, depth);
  out.x = cam.width / 2 + vx * scale;
  out.y = cam.height / 2 - vy * scale;
  out.depth = depth;
  out.scale = scale;
  return out;
}

/** View depth of a world point: what the painter's sort orders by. */
export function viewDepth(view: Float32Array, x: number, y: number, z: number): number {
  return -(view[2]! * x + view[6]! * y + view[10]! * z + view[14]!);
}

/** `a · b` for column-major 4x4 matrices. */
export function multiply(a: Float32Array, b: Float32Array, out = new Float32Array(16)): Float32Array {
  for (let c = 0; c < 4; c++)
    for (let r = 0; r < 4; r++) {
      let s = 0;
      for (let k = 0; k < 4; k++) s += a[k * 4 + r]! * b[c * 4 + k]!;
      out[c * 4 + r] = s;
    }
  return out;
}
