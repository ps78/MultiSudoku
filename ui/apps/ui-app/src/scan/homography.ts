/**
 * The projective map between a flat square and the same square photographed at an angle.
 *
 * Four points fix one exactly, which is why the grid's four corners are all the scanner needs to
 * know where every cell is: the inside of a printed grid is a plane, and a plane seen through a
 * pinhole is a 3×3 matrix. The same matrix is what puts a drawing back onto the paper, because CSS
 * `matrix3d` can express it exactly (`cssMatrix3d`).
 */

export interface Point {
  readonly x: number;
  readonly y: number;
}

/**
 * Row-major `[a b c; d e f; g h i]`, taking (x, y) to ((ax + by + c) / w, (dx + ey + f) / w) where
 * w = gx + hy + i.
 */
export type Homography = readonly [
  number, number, number,
  number, number, number,
  number, number, number,
];

/**
 * The map taking each of four `from` points to the `to` point at the same index, or null when the
 * points do not fix one — three of them on a line, or two the same.
 *
 * The direct linear transform with the last entry pinned to 1: eight equations, eight unknowns,
 * solved by elimination. Four points is exactly enough, so there is no fitting here and nothing to
 * weigh; smoothing a jittery outline is the caller's business.
 */
export function homographyFrom(from: readonly Point[], to: readonly Point[]): Homography | null {
  if (from.length !== 4 || to.length !== 4) return null;

  // Each correspondence gives two rows of [A | b].
  const rows: number[][] = [];
  for (let k = 0; k < 4; k++) {
    const { x, y } = from[k]!;
    const { x: X, y: Y } = to[k]!;
    rows.push([x, y, 1, 0, 0, 0, -x * X, -y * X, X]);
    rows.push([0, 0, 0, x, y, 1, -x * Y, -y * Y, Y]);
  }

  const h = solve(rows);
  if (!h) return null;
  return [h[0]!, h[1]!, h[2]!, h[3]!, h[4]!, h[5]!, h[6]!, h[7]!, 1];
}

/** Where `H` takes a point. Not finite for a point on the horizon, which a grid in view never is. */
export function mapPoint(H: Homography, p: Point): Point {
  const w = H[6] * p.x + H[7] * p.y + H[8];
  return {
    x: (H[0] * p.x + H[1] * p.y + H[2]) / w,
    y: (H[3] * p.x + H[4] * p.y + H[5]) / w,
  };
}

/** The map back, or null for a degenerate one. */
export function invert(H: Homography): Homography | null {
  const [a, b, c, d, e, f, g, h, i] = H;
  const A = e * i - f * h;
  const B = -(d * i - f * g);
  const C = d * h - e * g;
  const det = a * A + b * B + c * C;
  if (Math.abs(det) < 1e-12) return null;
  const s = 1 / det;
  return [
    A * s, -(b * i - c * h) * s, (b * f - c * e) * s,
    B * s, (a * i - c * g) * s, -(a * f - c * d) * s,
    C * s, -(a * h - b * g) * s, (a * e - b * d) * s,
  ];
}

/** `A` after `B`: a point goes through `B` first. */
export function compose(A: Homography, B: Homography): Homography {
  const out: number[] = [];
  for (let r = 0; r < 3; r++) {
    for (let c = 0; c < 3; c++) {
      out.push(A[r * 3]! * B[c]! + A[r * 3 + 1]! * B[3 + c]! + A[r * 3 + 2]! * B[6 + c]!);
    }
  }
  return out as unknown as Homography;
}

/** Scaling both axes by `k`, as a homography, for going between a frame and the photo it came from. */
export function scaling(k: number): Homography {
  return [k, 0, 0, 0, k, 0, 0, 0, 1];
}

/**
 * The CSS transform that draws an element's own coordinates through `H`, with `transform-origin`
 * at `0 0`.
 *
 * `matrix3d` is column-major and 4×4. A point (x, y, 0, 1) comes out as x·col1 + y·col2 + col4, so
 * the homography's columns go into the first, second and fourth, with z passed through untouched.
 */
export function cssMatrix3d(H: Homography): string {
  const [a, b, c, d, e, f, g, h, i] = H;
  return `matrix3d(${[a, d, 0, g, b, e, 0, h, 0, 0, 1, 0, c, f, 0, i].join(',')})`;
}

/** Solves [A | b] in place by elimination with partial pivoting; null when it is singular. */
function solve(rows: number[][]): number[] | null {
  const n = rows.length;
  for (let col = 0; col < n; col++) {
    let pivot = col;
    for (let r = col + 1; r < n; r++) {
      if (Math.abs(rows[r]![col]!) > Math.abs(rows[pivot]![col]!)) pivot = r;
    }
    if (Math.abs(rows[pivot]![col]!) < 1e-10) return null;
    [rows[col], rows[pivot]] = [rows[pivot]!, rows[col]!];

    const top = rows[col]!;
    for (let r = 0; r < n; r++) {
      if (r === col) continue;
      const row = rows[r]!;
      const factor = row[col]! / top[col]!;
      if (factor === 0) continue;
      for (let k = col; k <= n; k++) row[k]! -= factor * top[k]!;
    }
  }
  return rows.map((row, r) => row[n]! / row[r]!);
}
