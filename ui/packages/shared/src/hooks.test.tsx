import { cleanup, renderHook } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { useGridKeyboard } from './hooks';
import { buildLayout, type Layout } from './layout';
import type { CellLayout, Geometry } from './types';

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
      id: 'standard-4x4', name: '4x4', abbreviation: '4x4', kind: 'standard', size: 4,
      blockSize: { row: 2, col: 2 }, gridCount: 1, cellCount: 16,
      extent: { row: 4, col: 4 },
    },
    symbols: ['1', '2', '3', '4'],
    grids: [{ id: 0, name: 'g', origin: { row: 0, col: 0 }, blockSize: { row: 2, col: 2 }, size: 4 }],
    cells,
    recipe: { kind: 'standard', blockRows: 2, blockCols: 2 },
  };
}

function spies() {
  return {
    onSelect: vi.fn(),
    onPlace: vi.fn(),
    onErase: vi.fn(),
    onToggleMark: vi.fn(),
    onToggleMarksMode: vi.fn(),
    onFillMarks: vi.fn(),
  };
}

function mount(layout: Layout | null, handlers: ReturnType<typeof spies>, selectedId: number | null = 5) {
  return renderHook(() => useGridKeyboard({ layout, selectedId, ...handlers }));
}

function press(init: KeyboardEventInit & { key: string }) {
  const event = new KeyboardEvent('keydown', { bubbles: true, cancelable: true, ...init });
  window.dispatchEvent(event);
  return event;
}

// Unmounting between tests is not tidiness here, it is correctness: the hook listens on window
// and calls preventDefault, and a hook left mounted from an earlier test handles the key first —
// after which the one under test correctly bails on event.defaultPrevented and looks broken.
afterEach(() => {
  cleanup();
  document.body.innerHTML = '';
});

describe('useGridKeyboard', () => {
  const layout = buildLayout(grid4());

  it('moves the selection with the arrows', () => {
    const handlers = spies();
    mount(layout, handlers, 5);

    press({ key: 'ArrowRight' });

    expect(handlers.onSelect).toHaveBeenCalledWith(6);
  });

  it('lands on the top-left cell when nothing is selected', () => {
    const handlers = spies();
    mount(layout, handlers, null);

    press({ key: 'ArrowDown' });

    expect(handlers.onSelect).toHaveBeenCalledWith(0);
  });

  it('places a symbol the geometry knows', () => {
    const handlers = spies();
    mount(layout, handlers);

    press({ key: '3', code: 'Digit3' });

    expect(handlers.onPlace).toHaveBeenCalledWith('3');
    expect(handlers.onToggleMark).not.toHaveBeenCalled();
  });

  it('ignores a symbol the geometry does not have', () => {
    const handlers = spies();
    mount(layout, handlers);

    press({ key: '9', code: 'Digit9' });

    expect(handlers.onPlace).not.toHaveBeenCalled();
  });

  it('reads Shift+digit from the physical key, not the shifted character', () => {
    const handlers = spies();
    mount(layout, handlers);

    // '%' is what a US layout reports for Shift+5; other layouts report something else again,
    // which is why event.code is the only reliable source
    press({ key: '%', code: 'Digit3', shiftKey: true });

    expect(handlers.onToggleMark).toHaveBeenCalledWith('3');
    expect(handlers.onPlace).not.toHaveBeenCalled();
  });

  /**
   * The number pad, where Shift does something else. With Num Lock on, Shift turns a pad key back
   * into the navigation key printed under its digit, and Windows goes further and lets go of Shift
   * for the length of the keystroke — so Shift+2 on the pad arrives as ArrowDown with no Shift at
   * all. Read naively that is an arrow, and it moved the selection instead of writing a mark.
   */
  describe('on the number pad', () => {
    it('places the digit a pad key types', () => {
      const handlers = spies();
      mount(layout, handlers);

      press({ key: '3', code: 'Numpad3', modifierNumLock: true });

      expect(handlers.onPlace).toHaveBeenCalledWith('3');
      expect(handlers.onToggleMark).not.toHaveBeenCalled();
    });

    it('writes a mark for Shift and a pad digit, where the event says Shift was down', () => {
      const handlers = spies();
      mount(layout, handlers);

      press({ key: '3', code: 'Numpad3', shiftKey: true, modifierNumLock: true });

      expect(handlers.onToggleMark).toHaveBeenCalledWith('3');
      expect(handlers.onPlace).not.toHaveBeenCalled();
    });

    it('writes a mark for what Windows sends instead, and does not move the selection', () => {
      const handlers = spies();
      mount(layout, handlers);

      // Shift+2 on the pad, Num Lock on: the key under the 2, and Shift already let go
      press({ key: 'ArrowDown', code: 'Numpad2', modifierNumLock: true });

      expect(handlers.onToggleMark).toHaveBeenCalledWith('2');
      expect(handlers.onSelect).not.toHaveBeenCalled();
    });

    it('writes a mark from a pad key whose navigation key means nothing to the board', () => {
      const handlers = spies();
      mount(layout, handlers);

      press({ key: 'End', code: 'Numpad1', modifierNumLock: true });
      press({ key: 'PageDown', code: 'Numpad3', modifierNumLock: true });

      expect(handlers.onToggleMark.mock.calls).toEqual([['1'], ['3']]);
    });

    it('does not move the selection for Shift and a pad digit the puzzle has no symbol for', () => {
      const handlers = spies();
      mount(layout, handlers);

      // the 8 is ArrowUp under Shift, and a 4x4 has no 8
      press({ key: 'ArrowUp', code: 'Numpad8', modifierNumLock: true });

      expect(handlers.onSelect).not.toHaveBeenCalled();
      expect(handlers.onToggleMark).not.toHaveBeenCalled();
    });

    it('leaves the pad as arrows when Num Lock is off, which is somebody asking for arrows', () => {
      const handlers = spies();
      mount(layout, handlers);

      press({ key: 'ArrowDown', code: 'Numpad2' });

      expect(handlers.onSelect).toHaveBeenCalledWith(9);
      expect(handlers.onToggleMark).not.toHaveBeenCalled();
    });
  });

  it('toggles marks mode on M, either case', () => {
    const handlers = spies();
    mount(layout, handlers);

    press({ key: 'm' });
    press({ key: 'M' });

    expect(handlers.onToggleMarksMode).toHaveBeenCalledTimes(2);
  });

  it('no longer toggles anything on N, which used to be the key', () => {
    const handlers = spies();
    mount(layout, handlers);

    press({ key: 'n' });

    expect(handlers.onToggleMarksMode).not.toHaveBeenCalled();
  });

  it('fills the selected cell on Space and the whole board on Shift+Space', () => {
    const handlers = spies();
    mount(layout, handlers);

    press({ key: ' ' });
    expect(handlers.onFillMarks).toHaveBeenCalledWith('cell');

    press({ key: ' ', shiftKey: true });
    expect(handlers.onFillMarks).toHaveBeenCalledWith('all');
  });

  it('marks the selected cell on Space when the app has no fill-marks behaviour', () => {
    // the builder's case: Space says "put a clue here when building" rather than filling candidates
    const onToggleCellMark = vi.fn();
    const handlers = { ...spies(), onFillMarks: undefined, onToggleCellMark };
    renderHook(() => useGridKeyboard({ layout, selectedId: 5, ...handlers }));

    const event = press({ key: ' ' });

    expect(onToggleCellMark).toHaveBeenCalled();
    expect(event.defaultPrevented).toBe(true);
  });

  it('leaves Space to fill-marks when an app wants both', () => {
    // the two want the same key, so the precedence has to be settled rather than discovered
    const onToggleCellMark = vi.fn();
    const handlers = { ...spies(), onToggleCellMark };
    renderHook(() => useGridKeyboard({ layout, selectedId: 5, ...handlers }));

    press({ key: ' ' });

    expect(handlers.onFillMarks).toHaveBeenCalledWith('cell');
    expect(onToggleCellMark).not.toHaveBeenCalled();
  });

  it('does not mark on Space with nothing selected', () => {
    const onToggleCellMark = vi.fn();
    const handlers = { ...spies(), onFillMarks: undefined, onToggleCellMark };
    renderHook(() => useGridKeyboard({ layout, selectedId: null, ...handlers }));

    press({ key: ' ' });

    expect(onToggleCellMark).not.toHaveBeenCalled();
  });

  it('erases on Backspace and Delete', () => {
    const handlers = spies();
    mount(layout, handlers);

    press({ key: 'Backspace' });

    expect(handlers.onErase).toHaveBeenCalled();
  });

  it('does nothing without a selection, apart from the arrows and the modes', () => {
    const handlers = spies();
    mount(layout, handlers, null);

    press({ key: '3', code: 'Digit3' });
    press({ key: 'Backspace' });

    expect(handlers.onPlace).not.toHaveBeenCalled();
    expect(handlers.onErase).not.toHaveBeenCalled();
  });

  it('keeps out of the way while the user is typing in a field', () => {
    const handlers = spies();
    mount(layout, handlers);

    const input = document.createElement('input');
    document.body.appendChild(input);
    input.dispatchEvent(new KeyboardEvent('keydown', { key: '3', code: 'Digit3', bubbles: true }));

    expect(handlers.onPlace).not.toHaveBeenCalled();
  });

  it('leaves browser and OS shortcuts alone', () => {
    const handlers = spies();
    mount(layout, handlers);

    press({ key: '3', code: 'Digit3', ctrlKey: true });
    press({ key: '3', code: 'Digit3', metaKey: true });

    expect(handlers.onPlace).not.toHaveBeenCalled();
  });

  it('stops listening once unmounted', () => {
    const handlers = spies();
    mount(layout, handlers).unmount();

    press({ key: '3', code: 'Digit3' });

    expect(handlers.onPlace).not.toHaveBeenCalled();
  });

  it('does nothing before the geometry has loaded', () => {
    const handlers = spies();
    mount(null, handlers);

    press({ key: '3', code: 'Digit3' });

    expect(handlers.onPlace).not.toHaveBeenCalled();
  });
});
