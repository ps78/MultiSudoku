import { B, N, key, type Geometry } from './geometry';
import { shuffle } from './digits';

/**
 * Full solutions to start a puzzle from.
 *
 * The formula and its symmetries are the experiment's (tools/cube-experiment, `Cube.Formula` and
 * `RandomSymmetricCube`), and inherit its limit: every cube made here is the formula cube moved
 * about, never a cube from outside that family. Drawing from all cubes is open problem 1 of
 * docs/cube-plan.md and is not this lab's to solve. A surface is the outside of such a cube; the
 * surface has far more solutions than that, but every outside of a cube is one of them.
 */

/** The formula cube's digit (1-9) at a point. Linear over GF(3)²; see the plan for why it works. */
export function formula(x: number, y: number, z: number): number {
  const v1 = ((x % B) + Math.floor(y / B) + Math.floor(z / B) + (z % B)) % B;
  const v2 = (Math.floor(x / B) + (y % B) + (z % B)) % B;
  return B * v1 + v2 + 1;
}

/**
 * A whole cube's digits, indexed by `key(x, y, z)`: the formula cube with its digits relabelled,
 * the bands and the lines within each band shuffled on every axis, and the axes permuted.
 */
export function randomCube(random: () => number): Uint8Array {
  const digits = shuffle([1, 2, 3, 4, 5, 6, 7, 8, 9], random);
  const moves = [bandPermutation(random), bandPermutation(random), bandPermutation(random)];
  const axes = shuffle([0, 1, 2], random);

  const out = new Uint8Array(N * N * N);
  for (let x = 0; x < N; x++)
    for (let y = 0; y < N; y++)
      for (let z = 0; z < N; z++) {
        const moved = [moves[0]![x]!, moves[1]![y]!, moves[2]![z]!];
        out[key(x, y, z)] = digits[formula(moved[axes[0]!]!, moved[axes[1]!]!, moved[axes[2]!]!) - 1]!;
      }
  return out;
}

/** A whole cube's digits, read onto a shape's cells: all of them for the cube, the outside for the surface. */
export function onto(geo: Geometry, cube: Uint8Array): Uint8Array {
  const out = new Uint8Array(geo.cellCount);
  for (let cell = 0; cell < geo.cellCount; cell++) {
    out[cell] = cube[key(geo.coords[cell * 3]!, geo.coords[cell * 3 + 1]!, geo.coords[cell * 3 + 2]!)]!;
  }
  return out;
}

/** Whether every house of a full grid holds each digit once. */
export function isSolution(geo: Geometry, values: Uint8Array): boolean {
  for (const house of geo.houses) {
    let seen = 0;
    for (const c of house.cells) {
      const v = values[c]!;
      if (v < 1 || v > 9) return false;
      seen |= 1 << (v - 1);
    }
    if (seen !== 0x1ff) return false;
  }
  return true;
}

function bandPermutation(random: () => number): number[] {
  const out: number[] = [];
  for (const band of shuffle([0, 1, 2], random)) {
    for (const inner of shuffle([0, 1, 2], random)) out.push(band * B + inner);
  }
  return out;
}
