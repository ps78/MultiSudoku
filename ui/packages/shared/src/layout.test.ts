import { describe, expect, it } from 'vitest';
import {
  BLANK,
  buildLayout,
  candidateSlot,
  candidatesById,
  cellsHolding,
  completedHouses,
  countFilled,
  emptyValues,
  finishedSymbol,
  firstCell,
  givenIds,
  gridOutlines,
  houses,
  isComplete,
  neighbour,
  outlineStroke,
  peerIds,
  symbolQuota,
  valueAt,
  withValue,
} from './layout';
import type { CellLayout, Geometry, Puzzle } from './types';

/**
 * A 4x4 grid in 2x2 blocks, which is the smallest shape with real block borders.
 *
 * Built by hand rather than fetched, so the tests say what they depend on.
 */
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

/**
 * Two 4x4 grids side by side with a one-column gap between them — a miniature of the cross, whose
 * arms are separated by empty positions. Nothing in the renderer may assume the figure is solid.
 */
function twoGridsWithAGap(): Geometry {
  const cells: CellLayout[] = [];
  let id = 0;

  for (const [gridId, colOffset] of [
    [0, 0],
    [1, 5],
  ] as const)
    for (let row = 0; row < 4; row++)
      for (let col = 0; col < 4; col++)
        cells.push({
          id: id++,
          name: `g${gridId}-${row}-${col}`,
          position: { row, col: col + colOffset },
          gridIds: [gridId],
          blockId: gridId * 4 + Math.floor(row / 2) * 2 + Math.floor(col / 2),
        });

  const base = grid4();
  return {
    ...base,
    summary: { ...base.summary, cellCount: cells.length, extent: { row: 4, col: 9 } },
    cells,
  };
}

describe('buildLayout', () => {
  it('marks a block boundary where the neighbour is in a different block', () => {
    const layout = buildLayout(grid4());
    const topLeft = layout.byId.get(0)!;

    expect(topLeft.borders).toEqual({ top: true, left: true, bottom: false, right: false });
  });

  it('marks the interior edge between two blocks on both sides', () => {
    const layout = buildLayout(grid4());

    expect(layout.byId.get(1)!.borders.right).toBe(true); // last column of block 0
    expect(layout.byId.get(2)!.borders.left).toBe(true); // first column of block 1
  });

  it('marks the outside of the figure', () => {
    const layout = buildLayout(grid4());

    expect(layout.byId.get(15)!.borders).toEqual({
      top: false,
      left: false,
      bottom: true,
      right: true,
    });
  });

  it('treats an empty position as the outside, so a ragged figure gets an outline', () => {
    // this one rule is what draws the notches of a cross without the renderer knowing what a
    // cross is
    const layout = buildLayout(twoGridsWithAGap());
    const rightmostOfLeftGrid = layout.cells.find((c) => c.position.row === 0 && c.position.col === 3)!;

    expect(rightmostOfLeftGrid.borders.right).toBe(true);
  });

  it('flags a cell belonging to more than one grid as shared', () => {
    const geometry = grid4();
    geometry.cells[5]!.gridIds = [0, 1];

    const layout = buildLayout(geometry);

    expect(layout.byId.get(5)!.shared).toBe(true);
    expect(layout.byId.get(0)!.shared).toBe(false);
  });
});

describe('peerIds', () => {
  it('names the block, the row and the column, and not the cell itself', () => {
    const layout = buildLayout(grid4());

    // 1,2,3 across the row; 4,8,12 down the column; 5 is the fourth cell of the block
    expect([...peerIds(layout, 0)].sort((a, b) => a - b)).toEqual([1, 2, 3, 4, 5, 8, 12]);
  });

  it('is symmetric, because sharing a house is', () => {
    const layout = buildLayout(grid4());

    for (const peer of peerIds(layout, 6)) expect(peerIds(layout, peer).has(6)).toBe(true);
  });

  it("does not treat the figure's rows as houses across two grids", () => {
    // The rule the whole function exists for. These two grids sit in the same shared rows and are
    // different sudokus, so a cell in one rules out nothing in the other — getting this wrong
    // would rub out candidates on a cross puzzle that nothing had ruled out.
    const layout = buildLayout(twoGridsWithAGap());
    const leftOfRow0 = layout.cells.find((c) => c.position.row === 0 && c.position.col === 0)!;
    const rightOfRow0 = layout.cells.find((c) => c.position.row === 0 && c.position.col === 5)!;

    expect(peerIds(layout, leftOfRow0.id).has(rightOfRow0.id)).toBe(false);
  });

  it('gives a cell in an overlap the peers of both grids', () => {
    const geometry = twoGridsWithAGap();

    // the same cell counted into both grids, which is what an overlap is
    const shared = geometry.cells.find((c) => c.position.row === 0 && c.position.col === 0)!;
    shared.gridIds = [0, 1];

    const layout = buildLayout(geometry);
    const inTheOtherGrid = geometry.cells.find((c) => c.position.row === 0 && c.position.col === 5)!;

    expect(peerIds(layout, shared.id).has(inTheOtherGrid.id)).toBe(true);
  });

  it('answers nothing for a cell the figure does not have', () => {
    expect(peerIds(buildLayout(grid4()), 99).size).toBe(0);
  });
});

/**
 * Two 4x4 grids sharing a block: one at the corner and one two cells down and across, so the
 * bottom-right block of the first is the top-left block of the second. The smallest figure in which
 * a cell is in the rows and columns of two grids.
 */
function twoGridsSharingABlock(): Geometry {
  const inFirst = (row: number, col: number) => row < 4 && col < 4;
  const inSecond = (row: number, col: number) => row >= 2 && col >= 2;
  const cells: CellLayout[] = [];

  for (let row = 0; row < 6; row++)
    for (let col = 0; col < 6; col++) {
      const gridIds = [...(inFirst(row, col) ? [0] : []), ...(inSecond(row, col) ? [1] : [])];
      if (gridIds.length === 0) continue;

      cells.push({
        id: cells.length,
        name: `${row}-${col}`,
        position: { row, col },
        gridIds,
        // both grids sit a whole number of blocks from the corner, so one numbering serves both
        blockId: Math.floor(row / 2) * 3 + Math.floor(col / 2),
      });
    }

  return { ...gridsAt([0, 0], [2, 2]), cells };
}

describe('houses', () => {
  it('finds the rows, the columns and the blocks of a single grid', () => {
    const all = houses(buildLayout(grid4()));

    expect(all).toHaveLength(12);
    expect(all).toContainEqual([0, 1, 2, 3]); // the top row
    expect(all).toContainEqual([0, 4, 8, 12]); // the left column
    expect(all).toContainEqual([0, 1, 4, 5]); // the top-left block
  });

  it("takes a row to be a grid's row, not everything on that line of the figure", () => {
    const layout = buildLayout(twoGridsSharingABlock());
    const all = houses(layout);

    // eight lines and four blocks per grid, less the block they share
    expect(all).toHaveLength(23);
    for (const house of all) expect(house).toHaveLength(4);
  });

  it('puts a cell in an overlap in the rows and columns of both grids, and one block', () => {
    const layout = buildLayout(twoGridsSharingABlock());
    const shared = layout.cells.find((c) => c.position.row === 2 && c.position.col === 2)!;

    expect(houses(layout).filter((house) => house.includes(shared.id))).toHaveLength(5);
  });
});

describe('completing a house', () => {
  const layout = buildLayout(grid4());
  const all = houses(layout);
  const board = (...rows: string[]) => rows.join('').padEnd(16, BLANK);

  it('is every cell filled with no symbol twice', () => {
    expect(isComplete(board('1234'), [0, 1, 2, 3])).toBe(true);
    expect(isComplete(board('123'), [0, 1, 2, 3])).toBe(false);
    expect(isComplete(board('1231'), [0, 1, 2, 3])).toBe(false);
  });

  it('is reported for the move that fills the last cell', () => {
    expect(completedHouses(all, board('123'), board('1234'))).toEqual([[0, 1, 2, 3]]);
  });

  it('is not reported for a house filled with a symbol twice, which the player can see is wrong', () => {
    expect(completedHouses(all, board('123'), board('1231'))).toEqual([]);
  });

  it('is not reported again for a house that was already complete', () => {
    // the top row was done before this move, which goes in under it
    expect(completedHouses(all, board('1234'), board('1234', '3'))).toEqual([]);
  });

  it('counts a symbol once per block', () => {
    expect(symbolQuota(layout)).toBe(4);
    expect(symbolQuota(buildLayout(twoGridsSharingABlock()))).toBe(7);
  });

  it('finishes a symbol with the move that puts in its last copy, and only that move', () => {
    const before = board('1000', '0010', '0100');
    const after = board('1000', '0010', '0100', '0001');

    expect(finishedSymbol(before, after, '1', 4)).toBe(true);
    expect(cellsHolding(after, '1')).toEqual([0, 6, 9, 15]);
    // already finished, and something else went in
    expect(finishedSymbol(after, board('1200', '0010', '0100', '0001'), '1', 4)).toBe(false);
    expect(finishedSymbol(before, before, '1', 4)).toBe(false);
  });

  it('reports every house one move completes', () => {
    // the second cell finishes the top row and the top-left block together
    const completed = completedHouses(all, board('1034', '34'), board('1234', '34'));

    expect(completed).toHaveLength(2);
    expect(completed).toContainEqual([0, 1, 2, 3]);
    expect(completed).toContainEqual([0, 1, 4, 5]);
  });
});

describe('neighbour', () => {
  it('finds the adjacent cell', () => {
    const layout = buildLayout(grid4());

    expect(neighbour(layout, 0, 'right')?.id).toBe(1);
    expect(neighbour(layout, 0, 'bottom')?.id).toBe(4);
  });

  it('returns null at the edge of the figure', () => {
    const layout = buildLayout(grid4());

    expect(neighbour(layout, 0, 'left')).toBeNull();
    expect(neighbour(layout, 0, 'top')).toBeNull();
  });

  it('scans past a gap rather than stopping in it', () => {
    // a player moving right along a row expects to arrive in the next grid, not to get stuck
    // between the arms of a cross
    const layout = buildLayout(twoGridsWithAGap());
    const lastOfLeft = layout.cells.find((c) => c.position.row === 0 && c.position.col === 3)!;

    expect(neighbour(layout, lastOfLeft.id, 'right')?.position.col).toBe(5);
  });
});

describe('firstCell', () => {
  it('is the top-left-most cell, not necessarily id 0', () => {
    const geometry = grid4();
    // ids follow cell names, which need not start at the top left — on the 5-cross, id 0 is in
    // the bottom-left grid
    geometry.cells = [...geometry.cells].reverse();

    expect(firstCell(buildLayout(geometry))?.position).toEqual({ row: 0, col: 0 });
  });
});

describe('value strings', () => {
  it('reads a symbol and treats every blank spelling as empty', () => {
    expect(valueAt('1234', 0)).toBe('1');
    expect(valueAt('0234', 0)).toBeNull();
    expect(valueAt('.234', 0)).toBeNull();
    expect(valueAt(' 234', 0)).toBeNull();
    expect(valueAt('1234', 9)).toBeNull();
  });

  it('writes one cell without touching the rest', () => {
    expect(withValue('0000', 2, '7')).toBe('0070');
    expect(withValue('0070', 2, null)).toBe(`00${BLANK}0`);
  });

  it('ignores an out-of-range write rather than growing the string', () => {
    expect(withValue('0000', 9, '7')).toBe('0000');
    expect(withValue('0000', -1, '7')).toBe('0000');
  });

  it('counts the filled cells', () => {
    expect(countFilled('10203')).toBe(3);
    expect(countFilled(emptyValues(grid4()))).toBe(0);
    expect(emptyValues(grid4())).toHaveLength(16);
  });
});

describe('candidateSlot', () => {
  it('places a candidate on the square-ish subgrid, kept in from the cell edges', () => {
    const layout = buildLayout(grid4()); // 4 symbols -> 2 columns, inset 1, pitch (10 - 2) / 2

    const at = (symbol: string) => {
      const slot = candidateSlot(layout, symbol, 10);
      return slot && [slot.x, slot.y].map((v) => Math.round(v * 1000) / 1000);
    };
    expect(at('1')).toEqual([3, 3]);
    expect(at('2')).toEqual([7, 3]);
    expect(at('3')).toEqual([3, 7]);
    expect(at('4')).toEqual([7, 7]);
  });

  it('returns null for a symbol the geometry does not have', () => {
    expect(candidateSlot(buildLayout(grid4()), '9', 10)).toBeNull();
  });
});

describe('puzzle helpers', () => {
  const puzzle: Puzzle = {
    geometryId: 'standard-4x4',
    name: 'p',
    values: '1000',
    state: 'Open',
    givens: [0],
    cells: [
      { id: 0, given: true, value: '1', candidates: [] },
      { id: 1, given: false, candidates: ['2', '3'] },
      { id: 2, given: false, candidates: [] },
    ],
  };

  it('indexes candidates by cell, skipping cells that have none', () => {
    const map = candidatesById(puzzle);

    expect(map.get(1)).toEqual(['2', '3']);
    expect(map.has(0)).toBe(false);
    expect(map.has(2)).toBe(false);
  });

  it('reads the givens', () => {
    expect([...givenIds(puzzle)]).toEqual([0]);
  });

  it('copes with a puzzle the server sent without cell detail', () => {
    expect(candidatesById({ ...puzzle, cells: undefined }).size).toBe(0);
  });
});

/** 4x4 grids at these origins. Only the grids matter to an outline, so there are no cells. */
function gridsAt(...origins: [number, number][]): Geometry {
  return {
    ...grid4(),
    grids: origins.map(([row, col], id) => ({
      id,
      name: `g${id}`,
      origin: { row, col },
      blockSize: { row: 2, col: 2 },
      size: 4,
    })),
    cells: [],
  };
}

describe('gridOutlines', () => {
  it('leaves a single grid to the block borders', () => {
    expect(gridOutlines(grid4())).toEqual([]);
  });

  it('draws a grid nobody shares an edge with as its four sides, corners closed', () => {
    const runs = gridOutlines(gridsAt([0, 0], [6, 6])).filter((run) => run.grid === 0);

    expect(runs).toHaveLength(4);
    for (const run of runs) {
      expect(run).toMatchObject({ from: 0, to: 4, stripe: 0, of: 1, closesStart: true, closesEnd: true });
    }
  });

  it('splits an edge where a second grid starts to share it, and gives each a stripe', () => {
    // the second grid starts a block to the right, so the two tops share columns 2 and 3
    const tops = gridOutlines(gridsAt([0, 0], [0, 2])).filter(
      (run) => run.axis === 'h' && run.at === 0,
    );

    expect(tops).toEqual([
      expect.objectContaining({ grid: 0, from: 0, to: 2, of: 1, closesStart: true, closesEnd: false }),
      expect.objectContaining({ grid: 0, from: 2, to: 4, stripe: 0, of: 2, closesEnd: true }),
      expect.objectContaining({ grid: 1, from: 2, to: 4, stripe: 1, of: 2, closesStart: true }),
      expect.objectContaining({ grid: 1, from: 4, to: 6, of: 1, closesEnd: true }),
    ]);
  });

  it("puts each grid's stripe on its own side where two grids meet edge to edge", () => {
    const seam = gridOutlines(gridsAt([0, 0], [0, 4])).filter(
      (run) => run.axis === 'v' && run.at === 4,
    );

    // the grid to the left takes the left stripe, whatever order the grids are listed in
    expect(seam.map((run) => [run.grid, run.stripe, run.of])).toEqual([
      [0, 0, 2],
      [1, 1, 2],
    ]);
    const swapped = gridOutlines(gridsAt([0, 4], [0, 0])).filter(
      (run) => run.axis === 'v' && run.at === 4,
    );
    expect(swapped.map((run) => [run.grid, run.stripe])).toEqual([
      [0, 1],
      [1, 0],
    ]);
  });
});

describe('outlineStroke', () => {
  it('draws a lone run the full width, on the line, carried past a corner it closes', () => {
    const run = { grid: 0, axis: 'v', at: 2, from: 1, to: 3, stripe: 0, of: 1, closesStart: true, closesEnd: false } as const;

    expect(outlineStroke(run, 10, 2)).toEqual({ x1: 20, y1: 9, x2: 20, y2: 30, width: 2 });
  });

  it('draws shared stripes side by side, centred on the line together', () => {
    const run = { grid: 0, axis: 'h', at: 2, from: 1, to: 3, of: 2, closesStart: false, closesEnd: false } as const;
    const first = outlineStroke({ ...run, stripe: 0 }, 10, 10);
    const second = outlineStroke({ ...run, stripe: 1 }, 10, 10);

    expect(first.width).toBe(6);
    expect(first.y1).toBeCloseTo(17);
    expect(second.y1).toBeCloseTo(23);
  });
});
