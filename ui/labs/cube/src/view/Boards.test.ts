import { describe, expect, it } from 'vitest';
import { N, geometryOf } from '../model/geometry';
import { cellIn, cubePanels, netPanels, placeIn, step } from './Boards';

describe('the unfolded surface', () => {
  const geo = geometryOf('surface');
  const net = netPanels(geo);

  it('meets itself wherever two faces touch in the net: the touching edges are the same cells', () => {
    let joins = 0;
    for (const a of net)
      for (const b of net) {
        if (b.col === a.col + 1 && b.row === a.row) {
          joins++;
          for (let r = 0; r < N; r++) expect(cellIn(geo, a, r, N - 1)).toBe(cellIn(geo, b, r, 0));
        }
        if (b.row === a.row + 1 && b.col === a.col) {
          joins++;
          for (let c = 0; c < N; c++) expect(cellIn(geo, a, N - 1, c)).toBe(cellIn(geo, b, 0, c));
        }
      }
    // a cross net shows five of the twelve edges joined
    expect(joins).toBe(5);
  });

  it('shows every cell of the surface, the edges twice and the corners three times', () => {
    const seen = new Map<number, number>();
    for (const spec of net)
      for (let r = 0; r < N; r++) for (let c = 0; c < N; c++) {
        const cell = cellIn(geo, spec, r, c);
        seen.set(cell, (seen.get(cell) ?? 0) + 1);
      }
    expect(seen.size).toBe(geo.cellCount);
    for (const [cell, times] of seen) expect(times).toBe(geo.cellSlices[cell]!.length);
  });

  it('steps off the front face onto the right one, one cell in rather than onto the shared edge again', () => {
    const front = net.find((p) => p.key === 'front')!;
    const right = net.find((p) => p.key === 'right')!;
    const edge = cellIn(geo, front, 4, N - 1);
    const to = step(geo, net, 'front', edge, 0, 1);
    expect(to.panel).toBe('right');
    expect(placeIn(geo, right, to.cell)).toEqual({ r: 4, c: 1 });
  });
});

describe('the three planes', () => {
  const geo = geometryOf('cube');

  it('are the three slices through the selected cell, sharing rows side by side and columns one above the other', () => {
    const cell = 81 * 2 + 9 * 5 + 7; // (2, 5, 7)
    const [xy, zy, xz] = cubePanels(geo, cell);
    const a = placeIn(geo, xy!, cell)!;
    const b = placeIn(geo, zy!, cell)!;
    const c = placeIn(geo, xz!, cell)!;
    expect(a.r).toBe(b.r); // both rows are y
    expect(a.c).toBe(c.c); // both columns are x
    expect(b.c).toBe(c.r); // and the third coordinate, z, is the other one in each
  });
});
