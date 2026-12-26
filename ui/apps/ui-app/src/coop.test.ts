import { describe, expect, it } from 'vitest';
import {
  buildLayout,
  emptyBoard,
  placeValue,
  toggleMark,
  type CoopEvent,
  type CoopGame,
  type CoopStatus,
  type Geometry,
} from '@multisudoku/shared';
import {
  cellsBetween,
  clearCells,
  editableCells,
  ownCells,
  partnerOf,
  receive,
  stateOf,
  togetherState,
  withCells,
} from './coop';

/**
 * Two 4x4 grids sharing one 2x2 block: grid 0 at the top left, grid 1 two cells down and across.
 * Cells are numbered in reading order over the figure, which is all these tests need of an id.
 */
function twin(): Geometry {
  const cells: Geometry['cells'] = [];

  for (let row = 0; row < 6; row++) {
    for (let col = 0; col < 6; col++) {
      const gridIds = [
        ...(row < 4 && col < 4 ? [0] : []),
        ...(row >= 2 && col >= 2 ? [1] : []),
      ];
      if (gridIds.length === 0) continue;

      cells.push({
        id: cells.length,
        name: `${row}-${col}`,
        position: { row, col },
        gridIds,
        blockId: Math.floor(row / 2) * 3 + Math.floor(col / 2),
      });
    }
  }

  return {
    summary: {
      id: 'twin', name: 'Twin', abbreviation: 'twin', kind: 'composed', size: 4,
      blockSize: { row: 2, col: 2 }, gridCount: 2, cellCount: cells.length, extent: { row: 6, col: 6 },
    },
    symbols: ['1', '2', '3', '4'],
    grids: [
      { id: 0, name: 'a', origin: { row: 0, col: 0 }, blockSize: { row: 2, col: 2 }, size: 4 },
      { id: 1, name: 'b', origin: { row: 2, col: 2 }, blockSize: { row: 2, col: 2 }, size: 4 },
    ],
    cells,
  } as Geometry;
}

const layout = buildLayout(twin());
const at = (row: number, col: number) => layout.cells.find((c) => c.position.row === row && c.position.col === col)!.id;

const STATUS: CoopStatus = {
  version: 3,
  elapsedMs: 0,
  running: false,
  present: [],
  hintKeys: [],
  checkKeys: [],
  marksFilled: false,
  hostUndo: 0,
  guestUndo: 0,
  accepted: true,
  left: [],
};

function game(overrides: Partial<CoopGame> = {}): CoopGame {
  return {
    id: 'g1',
    puzzleId: 'p1',
    geometryId: 'twin',
    name: 'Twins',
    shape: 'Twin 4x4',
    clues: '0'.repeat(layout.cells.length),
    host: { id: 'player', name: 'Player', grids: [0] },
    guest: { id: 'friend', name: 'Friend', grids: [1] },
    values: '0'.repeat(layout.cells.length),
    marks: Array.from({ length: layout.cells.length }, () => ''),
    status: STATUS,
    createdAt: '2026-10-08T10:00:00Z',
    updatedAt: '2026-10-08T10:00:00Z',
    ...overrides,
  };
}

function change(version: number, cells: CoopEvent['cells'], by = 'friend'): CoopEvent {
  return { kind: 'change', by, cells, status: { ...STATUS, version } };
}

describe('who may write where', () => {
  it('lets each write in their own grids, and both in the block the two share', () => {
    const host = editableCells(layout, [0]);
    const guest = editableCells(layout, [1]);

    expect(host.has(at(0, 0))).toBe(true);
    expect(host.has(at(5, 5))).toBe(false);
    expect(guest.has(at(5, 5))).toBe(true);
    expect(guest.has(at(0, 0))).toBe(false);

    // the shared block is in both
    expect(host.has(at(2, 2)) && guest.has(at(3, 3))).toBe(true);
  });

  it('calls a cell somebody’s own only when every grid it is in is theirs', () => {
    const host = ownCells(layout, [0]);

    expect(host.has(at(0, 0))).toBe(true);
    expect(host.has(at(2, 2))).toBe(false);
    expect(host.has(at(5, 5))).toBe(false);
  });
});

describe('a move as cells', () => {
  it('is the cells that came out different, as they now stand', () => {
    const before = emptyBoard('0'.repeat(layout.cells.length));
    const after = toggleMark(placeValue(before, at(0, 0), '3'), at(0, 1), '2');

    expect(cellsBetween(before, after)).toEqual([
      { id: at(0, 0), value: '3', marks: '' },
      { id: at(0, 1), value: '0', marks: '2' },
    ]);
  });

  it('leaves out what the player may not touch, a mark rubbed out of the other half included', () => {
    const start = toggleMark(
      toggleMark(emptyBoard('0'.repeat(layout.cells.length)), at(0, 3), '1'),
      at(3, 3),
      '1',
    );

    // placing a 1 at (0,0) rubs the 1 out of (0,3), in the same row; (3,3) is not a peer
    const after = placeValue(start, at(0, 0), '1', [at(0, 3)]);
    const host = editableCells(layout, [0]);

    expect(cellsBetween(start, after, host).map((cell) => cell.id).sort()).toEqual([at(0, 0), at(0, 3)].sort());
    expect(cellsBetween(start, after, editableCells(layout, [1]))).toEqual([]);
  });

  it('puts the cells back as the server says they stand, marks gone with a value', () => {
    const board = toggleMark(emptyBoard('0'.repeat(layout.cells.length)), at(1, 1), '4');
    const after = withCells(board, [
      { id: at(1, 1), value: '2', marks: '' },
      { id: at(0, 0), value: '0', marks: '13' },
    ]);

    expect(after.values[at(1, 1)]).toBe('2');
    expect(after.marks.has(at(1, 1))).toBe(false);
    expect(after.marks.get(at(0, 0))).toEqual(['1', '3']);
  });

  it('clears values and marks alike from the cells it is given', () => {
    const board = withCells(emptyBoard('0'.repeat(layout.cells.length)), [
      { id: at(0, 0), value: '1', marks: '' },
      { id: at(0, 1), value: '0', marks: '23' },
      { id: at(5, 5), value: '4', marks: '' },
    ]);

    const cleared = clearCells(board, [at(0, 0), at(0, 1)]);

    expect(cleared.values[at(0, 0)]).toBe('0');
    expect(cleared.marks.has(at(0, 1))).toBe(false);
    expect(cleared.values[at(5, 5)]).toBe('4');
  });
});

describe('taking events in', () => {
  it('applies the next change and moves on to its version', () => {
    const state = receive(stateOf(game()), change(4, [{ id: at(5, 5), value: '2', marks: '' }]));

    expect(state.status.version).toBe(4);
    expect(state.board.values[at(5, 5)]).toBe('2');
  });

  it('ignores one it has seen, however it arrived', () => {
    const once = receive(stateOf(game()), change(4, [{ id: at(5, 5), value: '2', marks: '' }]));

    // the same change, down the stream after the reply to the request that made it
    const twice = receive(once, change(4, [{ id: at(5, 5), value: '2', marks: '' }]));

    expect(twice).toBe(once);
  });

  it('holds one that came early until the one before it arrives', () => {
    const early = receive(stateOf(game()), change(5, [{ id: at(5, 5), value: '3', marks: '' }]));

    expect(early.status.version).toBe(3);
    expect(early.board.values[at(5, 5)]).toBe('0');

    const caughtUp = receive(early, change(4, [{ id: at(5, 5), value: '2', marks: '' }]));

    // both, in order: the later one is what the cell holds
    expect(caughtUp.status.version).toBe(5);
    expect(caughtUp.board.values[at(5, 5)]).toBe('3');
    expect(caughtUp.early.size).toBe(0);
  });

  it('starts over from a snapshot, keeping only what came after it', () => {
    const waiting = receive(stateOf(game()), change(9, [{ id: at(0, 0), value: '1', marks: '' }]));

    const snapshot: CoopEvent = {
      kind: 'snapshot',
      status: { ...STATUS, version: 8 },
      game: game({
        values: withCells(emptyBoard('0'.repeat(layout.cells.length)), [{ id: at(5, 5), value: '4', marks: '' }]).values,
        status: { ...STATUS, version: 8 },
      }),
    };

    const state = receive(waiting, snapshot);

    expect(state.status.version).toBe(9);
    expect(state.board.values[at(5, 5)]).toBe('4');
    expect(state.board.values[at(0, 0)]).toBe('1');
  });

  it('remembers who ended it', () => {
    const state = receive(stateOf(game()), { kind: 'ended', by: 'friend' });

    expect(state.endedBy).toBe('friend');
  });

  it('takes a change to the status alone like any other', () => {
    const state = receive(stateOf(game()), {
      kind: 'status',
      status: { ...STATUS, version: 4, present: ['friend'], hintKeys: ['a hint'] },
    });

    expect(state.status.present).toEqual(['friend']);
    expect(state.status.hintKeys).toEqual(['a hint']);
  });
});

describe('where a game stands for a player', () => {
  it('is an invitation to the one asked, until they say yes', () => {
    const asked = game({ status: { ...STATUS, accepted: false } });

    expect(togetherState(asked, 'friend')).toBe('invited');
    expect(togetherState(asked, 'player')).toBe('playing');
    expect(togetherState(game(), 'friend')).toBe('playing');
  });

  it('is left by whoever left it, whatever else is true, and only for them', () => {
    const left = game({ status: { ...STATUS, accepted: false, left: ['friend'] } });

    expect(togetherState(left, 'friend')).toBe('left');
    expect(togetherState(left, 'player')).toBe('playing');
  });

  it('knows the other one of the two', () => {
    expect(partnerOf(game(), 'player').id).toBe('friend');
    expect(partnerOf(game(), 'friend').id).toBe('player');
  });
});
