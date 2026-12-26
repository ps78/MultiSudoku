import { describe, expect, it } from 'vitest';
import { CORNER_TOLERANCE, clashes, cornerError, fromPoints, normaliseCells, summarise, toPoints } from './acceptance';

describe('normaliseCells', () => {
  it('takes a grid typed nine to a line, with 0 for an empty cell', () => {
    const typed = ['530070000', '600195000', '098000060', '800060003', '400803001', '700020006', '060000280', '000419005', '000080079'].join('\n');
    const cells = normaliseCells(typed)!;
    expect(cells).toHaveLength(81);
    expect(cells.slice(0, 9)).toBe('53..7....');
  });

  it('refuses anything but 81 cells of digits', () => {
    expect(normaliseCells('123')).toBeNull();
    expect(normaliseCells('x'.repeat(81))).toBeNull();
  });
});

describe('clashes', () => {
  it('finds a cell that is both printed and handwritten', () => {
    const clues = '5' + '.'.repeat(80);
    const entries = '5' + '.'.repeat(79) + '3';
    expect(clashes(clues, entries)).toEqual([0]);
  });
});

describe('cornerError', () => {
  const truth = toPoints([
    [100, 100],
    [500, 100],
    [500, 500],
    [100, 500],
  ]);

  it('is the worst corner as a share of the side', () => {
    const found = toPoints([
      [102, 100],
      [500, 100],
      [500, 508],
      [100, 500],
    ]);
    expect(cornerError(found, truth)).toBeCloseTo(8 / 400);
  });

  it('does not care what scale the photo is at', () => {
    const half = truth.map((p) => ({ x: p.x / 2, y: p.y / 2 }));
    const off = truth.map((p, k) => ({ x: p.x + (k === 2 ? 6 : 0), y: p.y }));
    const offHalf = off.map((p) => ({ x: p.x / 2, y: p.y / 2 }));
    expect(cornerError(offHalf, half)).toBeCloseTo(cornerError(off, truth));
  });

  it('allows under a fifth of a cell', () => {
    expect(CORNER_TOLERANCE * 9).toBeLessThan(0.2);
  });
});

describe('summarise', () => {
  it('gives the median, the 95th percentile and the worst', () => {
    const values = Array.from({ length: 100 }, (_, i) => i + 1);
    expect(summarise(values)).toEqual({ count: 100, median: 51, p95: 96, max: 100 });
  });

  it('copes with nothing', () => {
    expect(summarise([]).count).toBe(0);
  });
});

describe('fromPoints', () => {
  it('keeps a tenth of a pixel, which is more than anybody places a corner to', () => {
    expect(fromPoints([{ x: 10.04, y: 20.06 }])).toEqual([[10, 20.1]]);
  });
});
