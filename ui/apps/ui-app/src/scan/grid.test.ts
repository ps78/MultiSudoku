import { describe, expect, it } from 'vitest';
import { findGrid, isNineByNine } from './grid';
import { homographyFrom, invert, mapPoint, type Point } from './homography';
import type { Gray } from './image';

/**
 * Grids drawn into a frame through a known homography, so the corners the finder should come back
 * with are known exactly. Paper with a shadow across it and grain on top, a heavier rule every
 * third line, and rings in some cells standing in for digits — enough of a photograph to exercise
 * every step, while the real photographs are what the lab's acceptance run is for.
 */

interface Drawn {
  /** Where the grid's line centres meet at the corners, TL TR BR BL. */
  corners: Point[];
  /** Lines per side, less one: 9 for a sudoku, 6 for a 6x6. */
  cells?: number;
  /**
   * A finished puzzle as a camera frame shows it: a heavy digit in every cell and the thin rules
   * barely darker than the paper.
   */
  full?: boolean;
}

const THIN = 0.003;
const THICK = 0.008;

function draw(width: number, height: number, grids: Drawn[]): Gray {
  const data = new Uint8Array(width * height);
  const unit: Point[] = [
    { x: 0, y: 0 },
    { x: 1, y: 0 },
    { x: 1, y: 1 },
    { x: 0, y: 1 },
  ];
  const back = grids.map((g) => invert(homographyFrom(unit, g.corners)!)!);
  let seed = 12345;
  const grain = () => {
    seed = (seed * 1103515245 + 12345) & 0x7fffffff;
    return (seed / 0x7fffffff - 0.5) * 18;
  };

  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      // A shadow from the left: the paper on that side is darker than ink is on the other.
      let value = 210 * (0.55 + 0.45 * (x / width));
      grids.forEach((g, k) => {
        const n = g.cells ?? 9;
        const { x: u, y: v } = mapPoint(back[k]!, { x: x + 0.5, y: y + 0.5 });
        if (u < -THICK || v < -THICK || u > 1 + THICK || v > 1 + THICK) return;
        for (let i = 0; i <= n; i++) {
          const heavy = i % 3 === 0 || n !== 9 && (i === 0 || i === n);
          const t = heavy ? THICK : THIN;
          if (Math.abs(u - i / n) < t || Math.abs(v - i / n) < t) value = Math.min(value, heavy || !g.full ? 40 : value * 0.75);
        }
        // A ring in every other cell, like a printed digit; in every cell, and heavier, when full.
        const cu = Math.floor(u * n);
        const cv = Math.floor(v * n);
        if (((cu + cv) % 2 === 0 || g.full) && cu >= 0 && cv >= 0 && cu < n && cv < n) {
          const r = Math.hypot(u * n - cu - 0.5, v * n - cv - 0.5);
          if (Math.abs(r - 0.25) < (g.full ? 0.1 : 0.05)) value = 30;
        }
      });
      data[y * width + x] = Math.max(0, Math.min(255, Math.round(value + grain())));
    }
  }
  return { width, height, data };
}

/** Where the outer edge of the border is, which is what the finder reports. */
function outerCorners(corners: Point[]): Point[] {
  const H = homographyFrom(
    [
      { x: 0, y: 0 },
      { x: 1, y: 0 },
      { x: 1, y: 1 },
      { x: 0, y: 1 },
    ],
    corners,
  )!;
  return [
    { x: -THICK, y: -THICK },
    { x: 1 + THICK, y: -THICK },
    { x: 1 + THICK, y: 1 + THICK },
    { x: -THICK, y: 1 + THICK },
  ].map((p) => mapPoint(H, p));
}

function expectCorners(found: readonly Point[] | null, expected: Point[], tolerance = 2) {
  expect(found).not.toBeNull();
  found!.forEach((p, k) => {
    expect(Math.hypot(p.x - expected[k]!.x, p.y - expected[k]!.y)).toBeLessThan(tolerance);
  });
}

describe('findGrid', () => {
  it('finds a grid turned a little, across a shadow', () => {
    const corners = [
      { x: 150, y: 70 },
      { x: 520, y: 110 },
      { x: 485, y: 470 },
      { x: 115, y: 432 },
    ];
    const finding = findGrid(draw(640, 520, [{ corners }]));
    expect(finding.reason).toBeNull();
    expectCorners(finding.corners, outerCorners(corners));
    expect(isNineByNine(finding.lines!)).toBe(true);
  });

  it('finds a grid seen at a steep angle', () => {
    const corners = [
      { x: 210, y: 90 },
      { x: 430, y: 90 },
      { x: 560, y: 420 },
      { x: 80, y: 420 },
    ];
    const finding = findGrid(draw(640, 480, [{ corners }]));
    expectCorners(finding.corners, outerCorners(corners));
  });

  it('finds a grid full of heavy handwriting whose thin rules are faint', () => {
    // What a camera frame of a finished puzzle looks like at 640: the hairlines a quarter darker than
    // the paper and every cell dark with a digit, which drags the neighbourhood's mean below them.
    const corners = [
      { x: 150, y: 70 },
      { x: 520, y: 100 },
      { x: 495, y: 460 },
      { x: 125, y: 440 },
    ];
    const finding = findGrid(draw(640, 520, [{ corners, full: true }]));
    expect(finding.reason).toBeNull();
    expectCorners(finding.corners, outerCorners(corners));
  });

  it('reports the corners clockwise from the top left', () => {
    const corners = [
      { x: 140, y: 80 },
      { x: 500, y: 60 },
      { x: 520, y: 420 },
      { x: 120, y: 440 },
    ];
    const found = findGrid(draw(640, 480, [{ corners }])).corners!;
    expect(found[0]!.x + found[0]!.y).toBeLessThan(Math.min(...found.slice(1).map((p) => p.x + p.y)));
    expect(found[1]!.x).toBeGreaterThan(found[0]!.x);
    expect(found[2]!.y).toBeGreaterThan(found[1]!.y);
  });

  it('will not take a 6x6 for a 9x9', () => {
    const corners = [
      { x: 140, y: 60 },
      { x: 500, y: 60 },
      { x: 500, y: 420 },
      { x: 140, y: 420 },
    ];
    const finding = findGrid(draw(640, 480, [{ corners, cells: 6 }]));
    expect(finding.corners).toBeNull();
    expect(finding.reason).toBe('not-9x9');
    expect(finding.outlines).toHaveLength(1);
  });

  it('says so when there is nothing like a grid', () => {
    const finding = findGrid(draw(640, 480, []));
    expect(finding.corners).toBeNull();
    expect(finding.reason).toBe('no-outline');
  });

  it('passes over the neighbouring puzzle half out of frame for the one in it', () => {
    // A newspaper page: the next grid cut off by the frame's edge, and taller than the whole one.
    const cut = [
      { x: -260, y: 20 },
      { x: 180, y: 20 },
      { x: 180, y: 470 },
      { x: -260, y: 470 },
    ];
    const whole = [
      { x: 240, y: 90 },
      { x: 600, y: 90 },
      { x: 600, y: 450 },
      { x: 240, y: 450 },
    ];
    const finding = findGrid(draw(640, 480, [{ corners: cut }, { corners: whole }]));
    expectCorners(finding.corners, outerCorners(whole));
  });

  it('prefers the puzzle to last week’s solution printed small beside it', () => {
    const big = [
      { x: 40, y: 60 },
      { x: 400, y: 60 },
      { x: 400, y: 420 },
      { x: 40, y: 420 },
    ];
    const small = [
      { x: 450, y: 100 },
      { x: 610, y: 100 },
      { x: 610, y: 260 },
      { x: 450, y: 260 },
    ];
    const finding = findGrid(draw(640, 480, [{ corners: big }, { corners: small }]));
    expectCorners(finding.corners, outerCorners(big));
  });

  it('hands back the ink only when asked', () => {
    const image = draw(320, 240, []);
    expect(findGrid(image).ink).toBeUndefined();
    expect(findGrid(image, { keepInk: true }).ink).toHaveLength(320 * 240);
  });
});
