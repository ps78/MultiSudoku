import { describe, expect, it } from 'vitest';
import {
  boardFromCells,
  clearCell,
  emptyBoard,
  marksAt,
  marksPerCell,
  placeValue,
  sameBoard,
  setManyMarks,
  toggleMark,
  type Board,
} from './board';

/** A 9-cell strip, which is enough for everything the board does. */
const EMPTY = '000000000';

describe('board', () => {
  describe('placeValue', () => {
    it('writes the symbol and leaves the rest alone', () => {
      const board = placeValue(emptyBoard(EMPTY), 3, '5');

      expect(board.values).toBe('000500000');
    });

    it('drops the notes on that cell, mirroring Cell.Value in the core', () => {
      let board = toggleMark(emptyBoard(EMPTY), 3, '1');
      board = toggleMark(board, 3, '2');

      board = placeValue(board, 3, '5');

      expect(marksAt(board, 3)).toEqual([]);
    });

    it("leaves other cells' notes alone when no peers are named", () => {
      // the core strips a placed symbol from its peers' candidates; the player's notes are their
      // reasoning rather than a derived fact, so nothing is touched unless the caller says so
      let board = toggleMark(emptyBoard(EMPTY), 4, '5');
      board = placeValue(board, 3, '5');

      expect(marksAt(board, 4)).toEqual(['5']);
    });

    it('rubs the symbol out of the peers it is given, and only that symbol', () => {
      let board = toggleMark(emptyBoard(EMPTY), 4, '5');
      board = toggleMark(board, 4, '6');
      board = toggleMark(board, 7, '5');

      board = placeValue(board, 3, '5', [4, 7]);

      expect(marksAt(board, 4)).toEqual(['6']);
      expect(marksAt(board, 7)).toEqual([]);
    });

    it('leaves a peer that was not marked with it untouched', () => {
      const board = placeValue(toggleMark(emptyBoard(EMPTY), 4, '6'), 3, '5', [4, 5, 6]);

      expect(marksAt(board, 4)).toEqual(['6']);
      expect(board.marks.size).toBe(1);
    });

    it('is one board however much it cleared, so one undo takes the lot back', () => {
      // the safety of the whole feature: a value in the wrong cell must not cost a grid's worth
      // of reasoning, and the undo stack holds boards
      let before = toggleMark(emptyBoard(EMPTY), 4, '5');
      before = toggleMark(before, 7, '5');

      const after = placeValue(before, 3, '5', [4, 7]);

      expect(after).not.toBe(before);
      expect(marksAt(before, 4)).toEqual(['5']);
      expect(marksAt(before, 7)).toEqual(['5']);
    });

    it('does not mutate the board it was given', () => {
      const before = toggleMark(emptyBoard(EMPTY), 3, '1');
      const snapshot = { values: before.values, marks: new Map(before.marks) };

      placeValue(before, 3, '5');

      expect(before.values).toBe(snapshot.values);
      expect([...before.marks]).toEqual([...snapshot.marks]);
    });
  });

  describe('toggleMark', () => {
    it('adds then removes', () => {
      let board = toggleMark(emptyBoard(EMPTY), 2, '7');
      expect(marksAt(board, 2)).toEqual(['7']);

      board = toggleMark(board, 2, '7');
      expect(marksAt(board, 2)).toEqual([]);
    });

    it('keeps several notes on one cell', () => {
      let board = toggleMark(emptyBoard(EMPTY), 2, '7');
      board = toggleMark(board, 2, '3');

      expect(marksAt(board, 2)).toEqual(['7', '3']);
    });

    it('refuses to note a cell that already holds a value', () => {
      const board = placeValue(emptyBoard(EMPTY), 2, '9');

      expect(toggleMark(board, 2, '7')).toBe(board);
    });

    it('drops the entry entirely when the last note goes', () => {
      let board = toggleMark(emptyBoard(EMPTY), 2, '7');
      board = toggleMark(board, 2, '7');

      // an empty array left behind would make the cell look noted to anything checking `has`
      expect(board.marks.has(2)).toBe(false);
    });
  });

  describe('clearCell', () => {
    it('clears the value first', () => {
      const board = clearCell(placeValue(emptyBoard(EMPTY), 3, '5'), 3);

      expect(board.values).toBe(EMPTY);
    });

    it('clears the notes when there is no value', () => {
      const board = clearCell(toggleMark(emptyBoard(EMPTY), 3, '5'), 3);

      expect(marksAt(board, 3)).toEqual([]);
    });

    it('returns the same board when there is nothing to clear', () => {
      const board = emptyBoard(EMPTY);

      // identity matters: the player drops a transform that changes nothing rather than
      // recording it, so a no-op tap must not cost an undo press
      expect(clearCell(board, 3)).toBe(board);
    });
  });

  describe('setManyMarks', () => {
    it('replaces rather than merges', () => {
      const board = setManyMarks(toggleMark(emptyBoard(EMPTY), 1, '9'), [[1, ['2', '3']]]);

      expect(marksAt(board, 1)).toEqual(['2', '3']);
    });

    it('skips cells that hold a value', () => {
      const board = setManyMarks(placeValue(emptyBoard(EMPTY), 1, '9'), [[1, ['2', '3']]]);

      expect(marksAt(board, 1)).toEqual([]);
    });

    it('copies the symbols it is handed', () => {
      const supplied = ['2', '3'];
      const board = setManyMarks(emptyBoard(EMPTY), [[1, supplied]]);

      supplied.push('4');

      expect(marksAt(board, 1)).toEqual(['2', '3']);
    });
  });

  it('every operation returns a new board, so the undo stack can be a list of them', () => {
    const start: Board = emptyBoard(EMPTY);
    const steps = [
      placeValue(start, 0, '1'),
      toggleMark(start, 0, '1'),
      setManyMarks(start, [[0, ['1']]]),
    ];

    expect(steps.every((step) => step !== start)).toBe(true);
    expect(start.values).toBe(EMPTY);
    expect(start.marks.size).toBe(0);
  });

  describe('marksPerCell and boardFromCells', () => {
    it('write one entry per cell and read the same board back', () => {
      let board = placeValue(emptyBoard(EMPTY), 0, '5');
      board = setManyMarks(board, [[2, ['1', '3']], [7, ['9']]]);

      const cells = marksPerCell(board);

      expect(cells).toEqual(['', '', '13', '', '', '', '', '9', '']);
      expect(sameBoard(boardFromCells(board.values, cells), board)).toBe(true);
    });

    it('leave out marks on a cell that holds a value', () => {
      const board = boardFromCells('500000000', ['12', '', '', '', '', '', '', '', '']);

      expect(board.marks.size).toBe(0);
    });
  });

  describe('sameBoard', () => {
    it('does not care what order the marks in a cell were written in', () => {
      const a = setManyMarks(emptyBoard(EMPTY), [[1, ['1', '2']]]);
      const b = setManyMarks(emptyBoard(EMPTY), [[1, ['2', '1']]]);

      expect(sameBoard(a, b)).toBe(true);
    });

    it('tells apart a different value, a different mark and a mark on another cell', () => {
      const board = setManyMarks(emptyBoard(EMPTY), [[1, ['1', '2']]]);

      expect(sameBoard(board, placeValue(board, 0, '3'))).toBe(false);
      expect(sameBoard(board, setManyMarks(board, [[1, ['1', '3']]]))).toBe(false);
      expect(sameBoard(board, setManyMarks(board, [[4, ['1']]]))).toBe(false);
    });
  });
});
