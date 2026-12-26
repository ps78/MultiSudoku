/**
 * The two shapes this lab plays, as plain arrays: which cells exist, which slices and houses they
 * make up, and who sees whom.
 *
 * - **The cube** is the 9x9x9 of docs/cube-plan.md: every axis-aligned slice, 27 of them, is a
 *   Sudoku, so every cell lies in three. 729 cells, 486 houses (243 lines and 243 boxes), 36 peers a
 *   cell.
 * - **The surface** is only the six outer slices: a hollow cube whose faces are each a Sudoku. A
 *   cell on an edge lies in two faces and a corner in three, so the faces hold each other in place
 *   along their twelve shared lines. 386 cells (9³ − 7³) and 150 houses.
 *
 * Coordinates are 0-based `(x, y, z)`. A cell's id is its place in `x-y-z` name order, the order the
 * experiment in tools/cube-experiment numbers cells in and therefore the order of a value string —
 * so a puzzle printed by its `dig` can be pasted here unchanged. On the cube that is
 * `81x + 9y + z`; on the surface it is the same order with the hollow inside left out.
 *
 * The cube also has its 27 sub-cubes, the 3x3x3 blocks the sub-cube rule reasons about; they are not
 * houses — each holds every digit three times, not once — so they are kept apart (`subcubes`).
 *
 * Houses are kept once each. The engine has to state the cube's lines along y twice, because a
 * partition is typed Row or Column and those lines are a Column in one slice and a Row in the other
 * (see the plan); a house here is only a set of cells, so the question does not arise.
 */

export const N = 9;
export const B = 3;

export type Axis = 0 | 1 | 2;
export const AXES: readonly Axis[] = [0, 1, 2];
export const AXIS_NAMES = ['x', 'y', 'z'] as const;

export type Kind = 'cube' | 'surface';

export interface Slice {
  readonly index: number;
  /** The axis the slice is perpendicular to: a z-slice holds every cell with one value of z. */
  readonly axis: Axis;
  readonly at: number;
  /** Its rows run along `colAxis` and are numbered along `rowAxis`, as drawn by default. */
  readonly rowAxis: Axis;
  readonly colAxis: Axis;
  /** 81 cell ids, row-major in that orientation. */
  readonly cells: Int16Array;
  /** Its 27 houses: 9 rows, 9 columns and 9 boxes. */
  readonly houses: readonly number[];
}

export interface House {
  readonly index: number;
  readonly kind: 'line' | 'box';
  /** The axis a line runs along; null for a box. */
  readonly axis: Axis | null;
  readonly cells: Int16Array;
  /** The slices the house lies in: one for a box, one or two for a line. */
  readonly slices: readonly number[];
}

/** A box and one of the six lines through it, and the three cells they share. */
export interface Intersection {
  readonly box: number;
  readonly line: number;
  readonly cells: readonly number[];
}

/**
 * One of the cube's 27 blocks of 3x3x3 cells. Each of its nine layers — three along each axis — is
 * a box of some slice, so every digit sits in it exactly three times, once in each layer in every
 * direction: three rooks in a 3x3x3 that cannot attack each other. That is the sub-cube rule, the
 * one rule here that has no flat counterpart (see `moves.ts`).
 */
export interface Subcube {
  readonly index: number;
  /** Where it sits, in blocks: 0-2 along x, y and z. */
  readonly at: readonly [number, number, number];
  /** Its 27 cells. Slot `9i + 3j + k` is the cell at offset (i, j, k) from its low corner. */
  readonly cells: Int16Array;
  /**
   * The 36 ways a digit's three copies can sit — one per layer along every axis, so two
   * permutations of three — each as a mask of slots.
   */
  readonly arrangements: Int32Array;
}

export interface Geometry {
  readonly kind: Kind;
  readonly cellCount: number;
  /** x, y, z of each cell, three entries per cell. */
  readonly coords: Uint8Array;
  /** The cell id at `81x + 9y + z`, or -1 where the shape has no cell. */
  readonly lookup: Int16Array;
  readonly slices: readonly Slice[];
  readonly houses: readonly House[];
  readonly cellHouses: readonly Int16Array[];
  readonly cellSlices: readonly (readonly number[])[];
  readonly peers: readonly Int16Array[];
  readonly intersections: readonly Intersection[];
  /** The 27 sub-cubes; none on the surface, which has no inside. */
  readonly subcubes: readonly Subcube[];
  /** The sub-cube each cell is in, or -1. */
  readonly cellSubcube: Int16Array;
}

/**
 * How a slice is drawn when nothing says otherwise: a z-slice with rows y and columns x, a y-slice
 * rows z and columns x, an x-slice rows y and columns z.
 *
 * Chosen for the three-plane view, where the x-slice sits beside the z-slice and the y-slice under
 * it: side by side the two share their rows (both numbered by y), one above the other their columns
 * (both x), so a coordinate is the same height or the same column on screen in every plane.
 */
export function sliceAxes(axis: Axis): [row: Axis, col: Axis] {
  if (axis === 2) return [1, 0];
  if (axis === 1) return [2, 0];
  return [1, 2];
}

export function key(x: number, y: number, z: number): number {
  return x * N * N + y * N + z;
}

export function sliceName(slice: Pick<Slice, 'axis' | 'at'>): string {
  return `${AXIS_NAMES[slice.axis]} ${slice.at + 1}`;
}

/** Where a cell is, as an array, for code that wants to index by axis. */
export function coordsOf(geo: Geometry, cell: number): [number, number, number] {
  return [geo.coords[cell * 3]!, geo.coords[cell * 3 + 1]!, geo.coords[cell * 3 + 2]!];
}

/** The cell at a point given as an array, or -1. */
export function cellAt(geo: Geometry, p: readonly number[]): number {
  const [x, y, z] = p as [number, number, number];
  if (x < 0 || y < 0 || z < 0 || x >= N || y >= N || z >= N) return -1;
  return geo.lookup[key(x, y, z)]!;
}

/** The slice perpendicular to `axis` at `at`, or undefined where the shape has none (the surface). */
export function sliceFor(geo: Geometry, axis: Axis, at: number): Slice | undefined {
  return geo.slices.find((s) => s.axis === axis && s.at === at);
}

const cache = new Map<Kind, Geometry>();

/** The geometry of a shape. Built once and shared: nothing in it changes. */
export function geometryOf(kind: Kind): Geometry {
  let geo = cache.get(kind);
  if (!geo) {
    geo = build(kind);
    cache.set(kind, geo);
  }
  return geo;
}

function build(kind: Kind): Geometry {
  const onSurface = (v: number) => v === 0 || v === N - 1;
  const exists = (x: number, y: number, z: number) =>
    kind === 'cube' || onSurface(x) || onSurface(y) || onSurface(z);

  const lookup = new Int16Array(N * N * N).fill(-1);
  const coordList: number[] = [];
  for (let x = 0; x < N; x++)
    for (let y = 0; y < N; y++)
      for (let z = 0; z < N; z++)
        if (exists(x, y, z)) {
          lookup[key(x, y, z)] = coordList.length / 3;
          coordList.push(x, y, z);
        }
  const cellCount = coordList.length / 3;
  const coords = Uint8Array.from(coordList);

  const at = (p: number[]) => lookup[key(p[0]!, p[1]!, p[2]!)]!;

  const houses: { kind: 'line' | 'box'; axis: Axis | null; cells: number[]; slices: number[] }[] = [];
  const houseByKey = new Map<string, number>();
  const house = (k: string, kindOf: 'line' | 'box', axis: Axis | null, cells: number[], slice: number) => {
    let index = houseByKey.get(k);
    if (index === undefined) {
      index = houses.length;
      houseByKey.set(k, index);
      houses.push({ kind: kindOf, axis, cells, slices: [] });
    }
    houses[index]!.slices.push(slice);
    return index;
  };

  const positions = kind === 'cube' ? [...Array(N).keys()] : [0, N - 1];
  const slices: Slice[] = [];
  for (const axis of AXES)
    for (const p of positions) {
      const index = slices.length;
      const [rowAxis, colAxis] = sliceAxes(axis);
      const point = (r: number, c: number) => {
        const q = [0, 0, 0];
        q[axis] = p;
        q[rowAxis] = r;
        q[colAxis] = c;
        return q;
      };

      const cells = new Int16Array(N * N);
      for (let r = 0; r < N; r++) for (let c = 0; c < N; c++) cells[r * N + c] = at(point(r, c));

      const own: number[] = [];
      // A line is keyed by its direction and the point it passes through with that coordinate
      // blanked, so the same nine cells reached from either of their two slices are one house.
      const line = (along: Axis, through: number[]) => {
        const q = [...through];
        q[along] = -1;
        const members = [...Array(N).keys()].map((i) => {
          const m = [...through];
          m[along] = i;
          return at(m);
        });
        return house(`L${along}:${q.join(',')}`, 'line', along, members, index);
      };
      for (let r = 0; r < N; r++) own.push(line(colAxis, point(r, 0)));
      for (let c = 0; c < N; c++) own.push(line(rowAxis, point(0, c)));
      for (let br = 0; br < B; br++)
        for (let bc = 0; bc < B; bc++) {
          const members: number[] = [];
          for (let r = br * B; r < br * B + B; r++)
            for (let c = bc * B; c < bc * B + B; c++) members.push(at(point(r, c)));
          own.push(house(`B${index}:${br}:${bc}`, 'box', null, members, index));
        }

      slices.push({ index, axis, at: p, rowAxis, colAxis, cells, houses: own });
    }

  const finished: House[] = houses.map((h, index) => ({
    index,
    kind: h.kind,
    axis: h.axis,
    cells: Int16Array.from(h.cells),
    slices: h.slices,
  }));

  const cellHouseLists: number[][] = Array.from({ length: cellCount }, () => []);
  for (const h of finished) for (const c of h.cells) cellHouseLists[c]!.push(h.index);

  const cellSlices: number[][] = Array.from({ length: cellCount }, () => []);
  for (const s of slices) for (const c of s.cells) cellSlices[c]!.push(s.index);

  const peers = cellHouseLists.map((list, cell) => {
    const seen = new Set<number>();
    for (const h of list) for (const c of finished[h]!.cells) if (c !== cell) seen.add(c);
    return Int16Array.from([...seen].sort((a, b) => a - b));
  });

  const intersections: Intersection[] = [];
  for (const s of slices)
    for (const b of s.houses) {
      const box = finished[b]!;
      if (box.kind !== 'box') continue;
      const inBox = new Set(box.cells);
      for (const l of s.houses) {
        const line = finished[l]!;
        if (line.kind !== 'line') continue;
        const shared = [...line.cells].filter((c) => inBox.has(c));
        if (shared.length === B) intersections.push({ box: b, line: l, cells: shared });
      }
    }

  const { subcubes, cellSubcube } = kind === 'cube' ? buildSubcubes(at, cellCount) : { subcubes: [], cellSubcube: new Int16Array(cellCount).fill(-1) };

  return {
    kind,
    cellCount,
    coords,
    lookup,
    slices,
    houses: finished,
    cellHouses: cellHouseLists.map((l) => Int16Array.from(l)),
    cellSlices,
    peers,
    intersections,
    subcubes,
    cellSubcube,
  };
}

const PERMUTATIONS = [
  [0, 1, 2],
  [0, 2, 1],
  [1, 0, 2],
  [1, 2, 0],
  [2, 0, 1],
  [2, 1, 0],
] as const;

/** Slot of the cell at offset (i, j, k) inside a sub-cube. */
export function slotOf(i: number, j: number, k: number): number {
  return 9 * i + 3 * j + k;
}

function buildSubcubes(at: (p: number[]) => number, cellCount: number): { subcubes: Subcube[]; cellSubcube: Int16Array } {
  // The arrangements are the same masks in every sub-cube: copy i sits in x-layer i, y-layer s(i)
  // and z-layer t(i), for every pair of permutations s and t.
  const arrangements = new Int32Array(PERMUTATIONS.length ** 2);
  let a = 0;
  for (const s of PERMUTATIONS)
    for (const t of PERMUTATIONS) {
      let mask = 0;
      for (let i = 0; i < B; i++) mask |= 1 << slotOf(i, s[i]!, t[i]!);
      arrangements[a++] = mask;
    }

  const subcubes: Subcube[] = [];
  const cellSubcube = new Int16Array(cellCount).fill(-1);
  for (let bx = 0; bx < B; bx++)
    for (let by = 0; by < B; by++)
      for (let bz = 0; bz < B; bz++) {
        const index = subcubes.length;
        const cells = new Int16Array(B * B * B);
        for (let i = 0; i < B; i++)
          for (let j = 0; j < B; j++)
            for (let k = 0; k < B; k++) {
              const cell = at([B * bx + i, B * by + j, B * bz + k]);
              cells[slotOf(i, j, k)] = cell;
              cellSubcube[cell] = index;
            }
        subcubes.push({ index, at: [bx, by, bz], cells, arrangements });
      }
  return { subcubes, cellSubcube };
}
