import { describe, expect, it } from 'vitest';
import { revealing } from './BoardZoom';

/** A frame the size of a phone's board area, in frame pixels. Its margin works out at 24. */
const FRAME = { width: 300, height: 400 };

/** A cell 30 pixels square, at this corner, in the unzoomed content's own pixels. */
function cell(left: number, top: number) {
  return { left, top, right: left + 30, bottom: top + 30 };
}

describe('bringing a hint into view', () => {
  it('leaves a board that is not zoomed alone, since everything on it is in view', () => {
    expect(revealing({ scale: 1, x: 0, y: 0 }, FRAME, cell(0, 0))).toBeNull();
  });

  it('leaves the view alone when the target is already in it', () => {
    // moving a board the player is looking at is a cost, and here it would buy nothing
    const view = { scale: 2, x: -150, y: -200 };

    expect(revealing(view, FRAME, cell(120, 150))).toBeNull();
  });

  it('counts a target hard against the frame’s edge as not in view', () => {
    // a ring round an edge cell would be cut by the edge, half of it on the other side
    const view = { scale: 2, x: 0, y: 0 };

    expect(revealing(view, FRAME, cell(0, 100))).not.toBeNull();
  });

  it('centres a target that is off the edge, at the scale the player chose', () => {
    // zoomed into the bottom-right corner, and the hint is in the top-left one
    const view = { scale: 2, x: -300, y: -400 };

    expect(revealing(view, FRAME, cell(0, 0))).toEqual({ scale: 2, x: 150 - 15 * 2, y: 200 - 15 * 2 });
  });

  it('zooms out only as far as it takes to fit a target too big for the view', () => {
    // 126 pixels wide fits the 252 between the margins at exactly twice its size
    const view = { scale: 4, x: 0, y: 0 };
    const row = { left: 0, top: 0, right: 126, bottom: 30 };

    expect(revealing(view, FRAME, row)?.scale).toBe(2);
  });

  it('never zooms in to a target, however small', () => {
    const view = { scale: 1.5, x: -150, y: -200 };

    expect(revealing(view, FRAME, cell(0, 0))?.scale).toBe(1.5);
  });

  it('never zooms out past the whole board', () => {
    const view = { scale: 3, x: 0, y: 0 };
    const everything = { left: 0, top: 0, right: 2000, bottom: 2000 };

    expect(revealing(view, FRAME, everything)?.scale).toBe(1);
  });
});
