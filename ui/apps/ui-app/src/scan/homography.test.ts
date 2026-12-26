import { describe, expect, it } from 'vitest';
import { compose, cssMatrix3d, homographyFrom, invert, mapPoint, scaling, type Point } from './homography';

const square: Point[] = [
  { x: 0, y: 0 },
  { x: 100, y: 0 },
  { x: 100, y: 100 },
  { x: 0, y: 100 },
];
const photographed: Point[] = [
  { x: 112, y: 80 },
  { x: 410, y: 95 },
  { x: 455, y: 402 },
  { x: 70, y: 380 },
];

function near(a: Point, b: Point, tolerance = 1e-6) {
  expect(Math.abs(a.x - b.x)).toBeLessThan(tolerance);
  expect(Math.abs(a.y - b.y)).toBeLessThan(tolerance);
}

describe('homographyFrom', () => {
  it('takes each corner to its partner', () => {
    const H = homographyFrom(square, photographed)!;
    square.forEach((p, k) => near(mapPoint(H, p), photographed[k]!));
  });

  it('keeps straight lines straight', () => {
    // The middle of the square's top edge lands on the photographed top edge.
    const H = homographyFrom(square, photographed)!;
    const m = mapPoint(H, { x: 50, y: 0 });
    const [a, b] = [photographed[0]!, photographed[1]!];
    const off = (m.x - a.x) * (b.y - a.y) - (m.y - a.y) * (b.x - a.x);
    expect(Math.abs(off)).toBeLessThan(1e-6);
  });

  it('refuses points that fix nothing', () => {
    const line = [0, 1, 2, 3].map((k) => ({ x: k, y: k }));
    expect(homographyFrom(line, photographed)).toBeNull();
  });
});

describe('invert and compose', () => {
  it('go back where they came from', () => {
    const H = homographyFrom(square, photographed)!;
    const back = invert(H)!;
    photographed.forEach((p, k) => near(mapPoint(back, p), square[k]!, 1e-6));
    near(mapPoint(compose(back, H), { x: 37, y: 61 }), { x: 37, y: 61 }, 1e-6);
  });

  it('applies the right-hand map first', () => {
    const H = homographyFrom(square, photographed)!;
    const p = { x: 20, y: 70 };
    const once = mapPoint(H, p);
    near(mapPoint(compose(scaling(0.5), H), p), { x: once.x * 0.5, y: once.y * 0.5 });
  });
});

describe('cssMatrix3d', () => {
  it('lays the homography out column by column', () => {
    // CSS applies matrix3d to (x, y, 0, 1) as columns: the first, second and fourth carry the map.
    const H = homographyFrom(square, photographed)!;
    const values = cssMatrix3d(H).replace(/^matrix3d\(|\)$/g, '').split(',').map(Number);
    const at = (x: number, y: number) => {
      const X = values[0]! * x + values[4]! * y + values[12]!;
      const Y = values[1]! * x + values[5]! * y + values[13]!;
      const W = values[3]! * x + values[7]! * y + values[15]!;
      return { x: X / W, y: Y / W };
    };
    square.forEach((p, k) => near(at(p.x, p.y), photographed[k]!, 1e-6));
  });
});
