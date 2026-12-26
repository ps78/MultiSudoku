import { describe, expect, it } from 'vitest';
import { cellAt, geometryOf } from '../model/geometry';
import { onto, randomCube } from '../model/solutions';
import { seeded } from '../model/digits';
import { derive, pickHint } from './derive';

describe('what the board lights', () => {
  const geo = geometryOf('cube');
  const solution = onto(geo, randomCube(seeded(12)));

  it('lights the three slices through a lone hole green, and no other', () => {
    const values = solution.slice();
    const hole = cellAt(geo, [2, 3, 4]);
    values[hole] = 0;
    const d = derive(geo, values, new Uint16Array(geo.cellCount), 'beginner');

    const lit = d.slices.map((s, i) => (s.tier === null ? -1 : i)).filter((i) => i >= 0);
    expect(lit.sort()).toEqual([...geo.cellSlices[hole]!].sort());
    for (const i of lit) {
      expect(d.slices[i]!.tier).toBe(0);
      expect(d.slices[i]!.ready).toBe(1);
    }
    expect(d.ready).toBe(1);
  });

  it('never lights an elimination on a beginner board', () => {
    const values = solution.slice();
    for (let c = 0; c < geo.cellCount; c += 3) values[c] = 0;
    const beginner = derive(geo, values, new Uint16Array(geo.cellCount), 'beginner');
    expect(beginner.moves.every((m) => m.tier <= 2)).toBe(true);
  });

  it('hints the easiest move, nearest the selection among equals', () => {
    const values = solution.slice();
    const far = cellAt(geo, [8, 8, 8]);
    const near = cellAt(geo, [1, 0, 0]);
    values[far] = 0;
    values[near] = 0;
    const d = derive(geo, values, new Uint16Array(geo.cellCount), 'beginner');
    expect(pickHint(geo, d.moves, cellAt(geo, [0, 0, 0]))!.place!.cell).toBe(near);
  });
});
