import { describe, expect, it } from 'vitest';
import {
  BLOCK_SHAPES,
  MAX_GRIDS,
  addGrid,
  blockShapeLabel,
  defaultAbbreviation,
  defaultOrigins,
  gridBlocks,
  gridSize,
  gridsOverlap,
  isConnected,
  moveGrid,
  normaliseShape,
  placeGrid,
  removeGrid,
  sameShape,
  setGridCount,
  shapeBlocks,
  shapeProblem,
  shapeFromGeometry,
  shapeStats,
  toComposedRequest,
  type ComposedShape,
} from './shapes';
import type { Geometry } from './types';

const nine = { row: 3, col: 3 };
const oblong = { row: 2, col: 3 };

/** Two 9x9 grids sharing a corner block: the cross's arrangement, two grids of it. */
const pair: ComposedShape = {
  blockSize: nine,
  origins: [
    { row: 0, col: 0 },
    { row: 6, col: 6 },
  ],
};

describe('a grid', () => {
  it('is as many cells across as a block has cells', () => {
    expect(gridSize(nine)).toBe(9);
    expect(gridSize(oblong)).toBe(6);
  });

  it('is as many blocks tall as a block is wide, which is the easy thing to get backwards', () => {
    // a 2x3 block is 2 cells tall, so a 6-row grid is 3 blocks tall and 2 blocks wide
    expect(gridBlocks(oblong)).toEqual({ row: 3, col: 2 });
    expect(gridBlocks(nine)).toEqual({ row: 3, col: 3 });
  });
});

describe('the starting layout', () => {
  it('puts every grid on the block lattice, sharing a corner with the one before', () => {
    for (const { blockSize } of BLOCK_SHAPES) {
      const shape = { blockSize, origins: defaultOrigins(blockSize, MAX_GRIDS) };

      expect(shapeProblem(shape)).toBeNull();
      expect(shape.origins).toHaveLength(MAX_GRIDS);
    }
  });
});

describe('overlapping', () => {
  it('needs both directions', () => {
    expect(gridsOverlap(nine, { row: 0, col: 0 }, { row: 6, col: 6 })).toBe(true);
    expect(gridsOverlap(nine, { row: 0, col: 0 }, { row: 0, col: 9 })).toBe(false);
    expect(gridsOverlap(nine, { row: 0, col: 0 }, { row: 9, col: 9 })).toBe(false);
    expect(gridsOverlap(nine, { row: 0, col: 0 }, { row: 3, col: 9 })).toBe(false);
  });

  it('is what makes a chain one figure', () => {
    expect(isConnected(pair)).toBe(true);

    // the ends do not touch each other, but both touch the middle
    expect(
      isConnected({ blockSize: nine, origins: [...pair.origins, { row: 12, col: 12 }] }),
    ).toBe(true);

    expect(
      isConnected({ blockSize: nine, origins: [{ row: 0, col: 0 }, { row: 0, col: 9 }] }),
    ).toBe(false);
  });
});

describe('moving a grid', () => {
  it('moves it a whole block at a time', () => {
    // the second grid up and left by one block, onto a bigger overlap
    expect(moveGrid(pair, 1, -1, -1).origins).toEqual([
      { row: 0, col: 0 },
      { row: 3, col: 3 },
    ]);
  });

  it('brings the figure back to the corner when a grid is dragged off the top', () => {
    // the first grid up and left, which would put it at (-3,-3): the whole figure shifts instead
    expect(moveGrid(pair, 0, -1, -1).origins).toEqual([
      { row: 0, col: 0 },
      { row: 9, col: 9 },
    ]);
  });

  it('leaves the figure where it is while a grid is being dragged', () => {
    // normalising mid-drag would slide the board out from under the cursor
    expect(placeGrid(pair, 1, { row: -3, col: -3 }).origins).toEqual([
      { row: 0, col: 0 },
      { row: -3, col: -3 },
    ]);
  });

  it('never leaves an origin off the lattice, whatever the block shape', () => {
    const shape: ComposedShape = { blockSize: oblong, origins: defaultOrigins(oblong, 3) };
    const moved = moveGrid(moveGrid(shape, 2, 1, -2), 0, -1, 3);

    for (const origin of moved.origins) {
      expect(origin.row % oblong.row).toBe(0);
      expect(origin.col % oblong.col).toBe(0);
    }
  });
});

describe('normalising', () => {
  it('moves the figure to the top-left corner', () => {
    const drifted = { blockSize: nine, origins: [{ row: 9, col: 12 }, { row: 15, col: 6 }] };

    expect(normaliseShape(drifted).origins).toEqual([
      { row: 0, col: 6 },
      { row: 6, col: 0 },
    ]);
  });

  it('leaves a figure already in the corner alone, object identity included', () => {
    expect(normaliseShape(pair)).toBe(pair);
  });
});

describe('adding and removing grids', () => {
  it('adds one sharing a corner with the last, and stops at the ceiling', () => {
    const three = addGrid(pair);

    expect(three.origins).toHaveLength(3);
    expect(shapeProblem(three)).toBeNull();

    const full = { blockSize: nine, origins: defaultOrigins(nine, MAX_GRIDS) };
    expect(addGrid(full)).toBe(full);
  });

  it('refuses to go below one, there being no shape left to keep', () => {
    const single = { blockSize: nine, origins: defaultOrigins(nine, 1) };

    expect(removeGrid(single, 0)).toBe(single);
    expect(removeGrid(pair, 1).origins).toHaveLength(1);
  });

  it('brings the figure back to the corner after removing the top-left grid', () => {
    const three = { blockSize: nine, origins: defaultOrigins(nine, 3) };

    expect(removeGrid(three, 0).origins).toEqual([
      { row: 0, col: 0 },
      { row: 6, col: 6 },
    ]);
  });
});

describe('the figure as blocks', () => {
  it('names every block once, and says which grids share it', () => {
    const blocks = shapeBlocks(pair);

    // nine blocks each, one of them shared
    expect(blocks).toHaveLength(17);
    expect(blocks.filter((b) => b.gridIndices.length > 1)).toHaveLength(1);
    expect(blocks.find((b) => b.gridIndices.length > 1)?.position).toEqual({ row: 6, col: 6 });
  });

  it('counts the cells of the figure without enumerating them', () => {
    const stats = shapeStats(pair);

    expect(stats.gridCount).toBe(2);
    expect(stats.cellCount).toBe(2 * 81 - 9);
    expect(stats.sharedCount).toBe(9);
    expect(stats.extent).toEqual({ row: 15, col: 15 });
  });

  it('agrees with the cross, which is five grids at four shared corners', () => {
    const cross: ComposedShape = {
      blockSize: nine,
      origins: [
        { row: 0, col: 0 },
        { row: 0, col: 12 },
        { row: 6, col: 6 },
        { row: 12, col: 0 },
        { row: 12, col: 12 },
      ],
    };

    expect(shapeProblem(cross)).toBeNull();
    expect(shapeStats(cross).cellCount).toBe(369);
    expect(shapeStats(cross).sharedCount).toBe(36);
    expect(shapeStats(cross).extent).toEqual({ row: 21, col: 21 });
  });
});

describe('changing the number of grids', () => {
  it('keeps the arrangement of the grids that stay', () => {
    const arranged = moveGrid(pair, 1, 0, -1);

    expect(setGridCount(arranged, 4).origins.slice(0, 2)).toEqual(arranged.origins);
    expect(setGridCount(arranged, 4).origins).toHaveLength(4);
    expect(setGridCount(setGridCount(arranged, 4), 2).origins).toEqual(arranged.origins);
  });

  it('stops at the ends of the range rather than making an unsaveable shape', () => {
    expect(setGridCount(pair, 0).origins).toHaveLength(1);
    expect(setGridCount(pair, 99).origins).toHaveLength(MAX_GRIDS);
  });
});

describe('what stops a shape being saved', () => {
  it('accepts a figure whose grids all touch', () => {
    expect(shapeProblem(pair)).toBeNull();
  });

  it('accepts a single grid, which is a plain sudoku and a shape like any other', () => {
    expect(shapeProblem({ blockSize: nine, origins: [{ row: 0, col: 0 }] })).toBeNull();
  });

  it('rejects no grids at all', () => {
    expect(shapeProblem({ blockSize: nine, origins: [] })).toMatch(/between 1/);
  });

  it('rejects a grid off the block lattice', () => {
    expect(
      shapeProblem({ blockSize: nine, origins: [{ row: 0, col: 0 }, { row: 7, col: 6 }] }),
    ).toMatch(/block lattice/);
  });

  it('rejects two grids in the same place', () => {
    expect(
      shapeProblem({ blockSize: nine, origins: [{ row: 0, col: 0 }, { row: 0, col: 0 }] }),
    ).toMatch(/same place/);
  });

  it('rejects grids that do not all touch', () => {
    expect(
      shapeProblem({ blockSize: nine, origins: [{ row: 0, col: 0 }, { row: 0, col: 9 }] }),
    ).toMatch(/do not all touch/);
  });
});

describe('reading a stored shape back', () => {
  /** Only the parts `shapeFromGeometry` looks at; the cells are not one of them. */
  function stored(origins: { row: number; col: number }[]): Geometry {
    return {
      summary: {
        id: 'composed-twin-nine',
        name: 'Twin nine',
        abbreviation: '2x9',
        kind: 'composed',
        size: 9,
        blockSize: nine,
        gridCount: origins.length,
        cellCount: 0,
        extent: { row: 0, col: 0 },
      },
      symbols: [],
      grids: origins.map((origin, id) => ({
        id,
        name: `Grid ${id + 1}`,
        origin,
        blockSize: nine,
        size: 9,
      })),
      cells: [],
      recipe: { kind: 'composed', blockRows: 3, blockCols: 3, origins },
    };
  }

  it('takes the figure from where the server says each grid sits', () => {
    const shape = shapeFromGeometry(stored([{ row: 0, col: 0 }, { row: 6, col: 6 }]));

    expect(shape.blockSize).toEqual(nine);
    expect(shape.origins).toEqual([{ row: 0, col: 0 }, { row: 6, col: 6 }]);
  });

  it('comes back as a shape the editor would accept', () => {
    expect(shapeProblem(shapeFromGeometry(stored([{ row: 0, col: 0 }, { row: 6, col: 6 }])))).toBeNull();
  });

  it('keeps the grids in the order the geometry lists them, which is what names them', () => {
    const shape = shapeFromGeometry(
      stored([{ row: 0, col: 0 }, { row: 0, col: 6 }, { row: 6, col: 6 }]),
    );

    expect(shape.origins).toEqual([
      { row: 0, col: 0 },
      { row: 0, col: 6 },
      { row: 6, col: 6 },
    ]);
  });
});

describe('the request', () => {
  it('leaves out an abbreviation nobody typed, so the server derives one', () => {
    const request = toComposedRequest({ blockSize: nine, origins: defaultOrigins(nine, 2) }, 'X', '  ');

    expect(request.abbreviation).toBeUndefined();
  });

  it('carries a trimmed abbreviation when there is one', () => {
    const request = toComposedRequest(
      { blockSize: nine, origins: defaultOrigins(nine, 2) },
      'X',
      ' 2x9 ',
    );

    expect(request.abbreviation).toBe('2x9');
  });

  it('says what the server would derive, so the field can show it as a placeholder', () => {
    expect(defaultAbbreviation({ blockSize: nine, origins: defaultOrigins(nine, 3) })).toBe('3x9');
    expect(defaultAbbreviation({ blockSize: nine, origins: defaultOrigins(nine, 1) })).toBe('9x9');
  });

  it('carries the figure moved to the corner', () => {
    const request = toComposedRequest(
      { blockSize: nine, origins: [{ row: 6, col: 6 }, { row: 12, col: 12 }] },
      'Twin nine',
    );

    expect(request).toEqual({
      name: 'Twin nine',
      blockSize: nine,
      origins: [
        { row: 0, col: 0 },
        { row: 6, col: 6 },
      ],
    });
  });
});

describe('naming a base grid', () => {
  it('says the grid and the block it is made of', () => {
    expect(blockShapeLabel(nine)).toBe('9x9 (3x3 blocks)');
    expect(blockShapeLabel(oblong)).toBe('6x6 (2x3 blocks)');
  });

  // The 6x6 cross is built from 3x2 blocks, the transpose of the one on offer, so the picker has to
  // be able to name a block shape it does not itself offer.
  it('names a block shape the picker does not offer', () => {
    expect(blockShapeLabel({ row: 3, col: 2 })).toBe('6x6 (3x2 blocks)');
  });

  it('is what every offered base grid is labelled with', () => {
    for (const { blockSize, label } of BLOCK_SHAPES) {
      expect(label).toBe(blockShapeLabel(blockSize));
    }
  });
});

describe('two shapes being the same figure', () => {
  it('ignores where the figure sits, because that is not what gets stored', () => {
    const moved: ComposedShape = {
      blockSize: nine,
      origins: [{ row: 6, col: 6 }, { row: 12, col: 12 }],
    };

    expect(sameShape(pair, moved)).toBe(true);
  });

  // The server puts the origins in reading order whatever order they arrive in, so a grid dragged
  // first rather than second is not a rearrangement — and a rename sent with it is not refused.
  it('ignores the order the grids were dragged in', () => {
    const reordered: ComposedShape = {
      blockSize: nine,
      origins: [{ row: 6, col: 6 }, { row: 0, col: 0 }],
    };

    expect(sameShape(pair, reordered)).toBe(true);
  });

  it('sees a grid that actually moved', () => {
    expect(sameShape(pair, moveGrid(pair, 1, 1, 0))).toBe(false);
  });

  it('sees a grid added or taken away', () => {
    expect(sameShape(pair, addGrid(pair))).toBe(false);
  });

  it('sees a different base grid', () => {
    expect(sameShape(pair, { blockSize: oblong, origins: pair.origins })).toBe(false);
  });
});
