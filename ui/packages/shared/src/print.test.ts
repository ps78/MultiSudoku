import { describe, expect, it } from 'vitest';
import { buildLayout } from './layout';
import { A4, pdfFileName, placeOnPage, puzzlePdf } from './print';
import type { CellLayout, Geometry } from './types';

/** A 4x4 grid in 2x2 blocks, as in the layout tests. */
function grid4(): Geometry {
  const cells: CellLayout[] = [];
  for (let row = 0; row < 4; row++)
    for (let col = 0; col < 4; col++)
      cells.push({
        id: row * 4 + col,
        name: `${row + 1}-${col + 1}`,
        position: { row, col },
        gridIds: [0],
        blockId: Math.floor(row / 2) * 2 + Math.floor(col / 2),
      });

  return {
    summary: {
      id: 'standard-4x4',
      name: '4x4',
      abbreviation: '4x4',
      kind: 'standard',
      size: 4,
      blockSize: { row: 2, col: 2 },
      gridCount: 1,
      cellCount: 16,
      extent: { row: 4, col: 4 },
    },
    symbols: ['1', '2', '3', '4'],
    grids: [{ id: 0, name: 'g', origin: { row: 0, col: 0 }, blockSize: { row: 2, col: 2 }, size: 4 }],
    cells,
    recipe: { kind: 'standard', blockRows: 2, blockCols: 2 },
  };
}

/** Two of those 4x4s sharing a column of blocks: a 4x6 figure. */
function twin4(): Geometry {
  const single = grid4();
  const cells: CellLayout[] = [];
  for (let row = 0; row < 4; row++)
    for (let col = 0; col < 6; col++)
      cells.push({
        id: row * 6 + col,
        name: `${row + 1}-${col + 1}`,
        position: { row, col },
        gridIds: col < 2 ? [0] : col < 4 ? [0, 1] : [1],
        blockId: Math.floor(row / 2) * 3 + Math.floor(col / 2),
      });

  return {
    ...single,
    summary: { ...single.summary, id: 'twin-4x4', gridCount: 2, cellCount: 24, extent: { row: 4, col: 6 } },
    grids: [
      { id: 0, name: 'a', origin: { row: 0, col: 0 }, blockSize: { row: 2, col: 2 }, size: 4 },
      { id: 1, name: 'b', origin: { row: 0, col: 2 }, blockSize: { row: 2, col: 2 }, size: 4 },
    ],
    cells,
  };
}

const decode = (bytes: Uint8Array) => String.fromCharCode(...bytes);

function pdf(colorMode: boolean): string {
  return decode(
    puzzlePdf({
      layout: buildLayout(grid4()),
      values: '12..3...........',
      givens: new Set([0, 1]),
      colorMode,
      name: 'Daily (hard)',
      details: ['26 September 2026', 'expert', null],
    }),
  );
}

describe('placeOnPage', () => {
  it('gives a 9x9 half the width of the page, centred', () => {
    const place = placeOnPage(9, 9);

    expect(place.width).toBeCloseTo(A4.width / 2);
    expect(place.x + place.width / 2).toBeCloseTo(A4.width / 2);
    expect(place.y + place.height / 2).toBeCloseTo(A4.height / 2);
  });

  it('lets a 5-cross span the page between the margins', () => {
    const place = placeOnPage(21, 21);

    expect(place.width).toBeCloseTo(A4.width - 72);
    expect(place.width).toBeGreaterThan(placeOnPage(9, 9).width);
  });

  it('does not shrink a small board below half the page', () => {
    expect(placeOnPage(4, 4).width).toBeCloseTo(A4.width / 2);
  });

  it('keeps a tall figure on the page', () => {
    const place = placeOnPage(40, 9);

    expect(place.y).toBeGreaterThan(36);
    expect(place.width).toBeLessThan(A4.width / 2);
  });
});

describe('puzzlePdf', () => {
  it('writes a well-formed file whose cross-reference table points at its objects', () => {
    const file = pdf(false);

    expect(file.startsWith('%PDF-1.4')).toBe(true);
    expect(file.trimEnd().endsWith('%%EOF')).toBe(true);

    const xref = Number(/startxref\n(\d+)/.exec(file)?.[1]);
    expect(file.slice(xref, xref + 4)).toBe('xref');

    const offsets = [...file.slice(xref).matchAll(/^(\d{10}) 00000 n $/gm)].map((m) => Number(m[1]));
    expect(offsets).toHaveLength(7);
    offsets.forEach((offset, index) => {
      expect(file.slice(offset).startsWith(`${index + 1} 0 obj`)).toBe(true);
    });

    const length = Number(/\/Length (\d+) >>\nstream\n/.exec(file)?.[1]);
    const start = file.indexOf('stream\n') + 'stream\n'.length;
    expect(file.slice(start + length, start + length + '\nendstream'.length)).toBe('\nendstream');
  });

  it('titles the page with the name, then the date and the difficulty', () => {
    const file = pdf(false);

    expect(file).toContain('(Daily \\(hard\\)) Tj');
    expect(file).toContain('(26 September 2026  ·  expert) Tj');
  });

  it('draws the values as glyphs, clues in bold', () => {
    const file = pdf(false);
    const glyphs = [...file.matchAll(/\/(F\d) [\d.]+ Tf [\d.]+ [\d.]+ Td \(([1-4])\) Tj/g)].map(
      (m) => `${m[1]}:${m[2]}`,
    );

    expect(glyphs).toEqual(['F2:1', 'F2:2', 'F1:3']);
  });

  it('draws the values as colours in colour mode, and no glyphs', () => {
    const file = pdf(true);

    expect(file).not.toMatch(/\(([1-4])\) Tj/);
    // crimson, orange, yellow — the light palette's first three
    expect(file).toContain('0.78 0.02 0.23 rg');
    expect(file).toContain('0.96 0.46 0 rg');
    expect(file).toContain('0.82 0.78 0.03 rg');
  });

  it('outlines each grid of a board of several in a colour of its own, wider than a block border', () => {
    const file = decode(
      puzzlePdf({
        layout: buildLayout(twin4()),
        values: '0'.repeat(24),
        givens: new Set(),
        colorMode: false,
        name: 'Twin',
        details: [],
      }),
    );

    // orange for the first grid and blue for the second: the palette's first two
    expect(file).toContain('0.91 0.35 0.05 RG');
    expect(file).toContain('0.11 0.49 0.84 RG');

    const widths = [...file.matchAll(/([\d.]+) w/g)].map((m) => Number(m[1]));
    const block = widths[1] ?? Infinity;
    expect(Math.max(...widths.slice(2))).toBeGreaterThan(block);
  });

  it('outlines a single grid in black, since its outline is the figure', () => {
    expect(pdf(false)).not.toContain(' RG');
  });
});

describe('pdfFileName', () => {
  it('makes a plain file name of the title', () => {
    expect(pdfFileName('Sa., 14. März 2026')).toBe('sa-14-marz-2026.pdf');
    expect(pdfFileName('???')).toBe('sudoku.pdf');
  });
});
