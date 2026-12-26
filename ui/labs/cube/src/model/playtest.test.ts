import { expect, it } from 'vitest';
import { summarise } from './playtest';

it('reads the first placement, the pace and the longest wait off the log', () => {
  const s = summarise([
    { t: 4000, kind: 'place', cell: 1, digit: 1, tier: 0 },
    { t: 5000, kind: 'bounce', cell: 2, digit: 3 },
    { t: 9000, kind: 'place', cell: 2, digit: 2, tier: 1 },
    { t: 9100, kind: 'auto', cell: 3, digit: 4 },
    { t: 30000, kind: 'hint' },
    { t: 40000, kind: 'place', cell: 5, digit: 5, tier: null },
  ]);
  expect(s.placements).toBe(3);
  expect(s.chained).toBe(1);
  expect(s.firstPlacementMs).toBe(4000);
  expect(s.meanMsPerPlacement).toBe(18000);
  expect(s.longestWaitMs).toBe(31000);
  expect(s.longestWaitEndedAt).toBe(40000);
  expect(s.byTier).toEqual([1, 1, 0, 0, 0, 0, 1]);
  expect(s.mistakes).toBe(1);
  expect(s.hints).toBe(1);
});

it('counts a move the app’s cascade followed as a key move, and a move it did not follow as not', () => {
  const s = summarise([
    { t: 1000, kind: 'auto', cell: 1, digit: 1 },
    { t: 60000, kind: 'strike', cell: 2, digit: 3 },
    { t: 61000, kind: 'auto', cell: 3, digit: 4 },
    { t: 61200, kind: 'auto', cell: 4, digit: 4 },
    { t: 90000, kind: 'strike', cell: 5, digit: 6 },
    { t: 120000, kind: 'place', cell: 6, digit: 2, tier: 5 },
    { t: 121000, kind: 'auto', cell: 7, digit: 8 },
    { t: 150000, kind: 'strike', cell: 8, digit: 9 },
    { t: 151000, kind: 'undo' },
  ]);
  // the opening cascade follows no move; the strike at 90 s sets nothing off; the last is undone
  expect(s.keyMoves).toBe(2);
  expect(s.strikes).toBe(3);
  expect(s.chained).toBe(4);
  expect(s.meanMsPerKeyMove).toBe(60000);
  expect(s.byTier[5]).toBe(1);
});
