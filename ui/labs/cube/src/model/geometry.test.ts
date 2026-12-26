import { describe, expect, it } from 'vitest';
import { cellAt, geometryOf, key, N } from './geometry';
import { isSolution, onto, randomCube, formula } from './solutions';
import { seeded } from './digits';

describe('the cube', () => {
  const geo = geometryOf('cube');

  it('has the plan’s numbers: 729 cells, 27 slices, 243 lines and 243 boxes', () => {
    expect(geo.cellCount).toBe(729);
    expect(geo.slices).toHaveLength(27);
    expect(geo.houses.filter((h) => h.kind === 'line')).toHaveLength(243);
    expect(geo.houses.filter((h) => h.kind === 'box')).toHaveLength(243);
  });

  it('gives every cell six houses, three slices and 36 peers', () => {
    for (let c = 0; c < geo.cellCount; c++) {
      expect(geo.cellHouses[c]).toHaveLength(6);
      expect(geo.cellSlices[c]).toHaveLength(3);
      expect(geo.peers[c]).toHaveLength(36);
    }
  });

  it('puts every line in two slices and every box in one', () => {
    for (const h of geo.houses) expect(h.slices).toHaveLength(h.kind === 'line' ? 2 : 1);
  });

  it('numbers cells in x-y-z name order, as the experiment does', () => {
    expect(cellAt(geo, [0, 0, 0])).toBe(0);
    expect(cellAt(geo, [0, 0, 1])).toBe(1);
    expect(cellAt(geo, [0, 1, 0])).toBe(9);
    expect(cellAt(geo, [1, 0, 0])).toBe(81);
    expect(cellAt(geo, [8, 8, 8])).toBe(728);
  });

  it('crosses every box with six lines, three cells each', () => {
    expect(geo.intersections).toHaveLength(243 * 6);
  });

  it('accepts the formula cube and every cube moved by its symmetries', () => {
    const plain = new Uint8Array(N * N * N);
    for (let x = 0; x < N; x++)
      for (let y = 0; y < N; y++) for (let z = 0; z < N; z++) plain[key(x, y, z)] = formula(x, y, z);
    expect(isSolution(geo, onto(geo, plain))).toBe(true);

    const random = seeded(7);
    for (let i = 0; i < 20; i++) expect(isSolution(geo, onto(geo, randomCube(random)))).toBe(true);
  });
});

describe('the surface', () => {
  const geo = geometryOf('surface');

  it('is the outside of the cube: 386 cells in six faces', () => {
    expect(geo.cellCount).toBe(9 ** 3 - 7 ** 3);
    expect(geo.slices).toHaveLength(6);
    expect(geo.slices.map((s) => s.at)).toEqual([0, 8, 0, 8, 0, 8]);
  });

  it('shares its twelve edges, so it has 150 houses rather than 162', () => {
    expect(geo.houses).toHaveLength(6 * 27 - 12);
    expect(geo.houses.filter((h) => h.slices.length === 2)).toHaveLength(12);
  });

  it('puts a face’s middle in one face, an edge in two and a corner in three', () => {
    expect(geo.cellSlices[cellAt(geo, [4, 4, 0])]).toHaveLength(1);
    expect(geo.cellSlices[cellAt(geo, [4, 0, 0])]).toHaveLength(2);
    expect(geo.cellSlices[cellAt(geo, [0, 0, 0])]).toHaveLength(3);
    expect(cellAt(geo, [4, 4, 4])).toBe(-1);
  });

  it('takes the outside of any cube as a solution', () => {
    const random = seeded(3);
    for (let i = 0; i < 10; i++) expect(isSolution(geo, onto(geo, randomCube(random)))).toBe(true);
  });
});
