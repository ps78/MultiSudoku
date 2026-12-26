import { describe, expect, it } from 'vitest';
import type { PlayerResult, Rating } from '@multisudoku/shared';
import {
  byPuzzle,
  familiesOf,
  headToHead,
  inFamily,
  inPeriod,
  periodStart,
  pointsOf,
  shapeValue,
  standingsOf,
  starsOf,
} from './standings';

/** One grid of a size, or several of a 9x9. */
const grid = (size: number) => ({ size, gridCount: 1 });
const CROSS = { size: 9, gridCount: 5 };

/** A rating at a level, finished — what a measured puzzle carries. */
function rated(level: string, solved = true): Rating {
  return {
    level, maxLevel: level, label: level.toLowerCase(), solved,
    backtrackCount: 0, stepCount: 20, current: true,
  } as Rating;
}

/** A solve with sensible defaults, so each test says only what it is about. */
function solve(overrides: Partial<PlayerResult> & Pick<PlayerResult, 'playerId' | 'puzzleId'>): PlayerResult {
  return {
    elapsedMs: 60_000,
    hintsUsed: 0,
    checks: 0,
    marksFilled: false,
    firstSolvedAt: '2026-10-01T10:00:00Z',
    lastSolvedAt: '2026-10-01T10:00:00Z',
    solves: 1,
    ...overrides,
  };
}

describe('stars', () => {
  it('are three, less one for checking and one for hints, however many of each', () => {
    expect(starsOf({ hintsUsed: 0, checks: 0, marksFilled: false })).toBe(3);
    expect(starsOf({ hintsUsed: 0, checks: 2 })).toBe(2);
    expect(starsOf({ hintsUsed: 1, checks: 0 })).toBe(2);
    expect(starsOf({ hintsUsed: 4 })).toBe(2);
    expect(starsOf({ hintsUsed: 1, checks: 3 })).toBe(1);
  });

  it('cost nothing for filling in the marks', () => {
    expect(starsOf({ hintsUsed: 0, marksFilled: true })).toBe(3);
    expect(starsOf({ hintsUsed: 0, checks: 1, marksFilled: true })).toBe(2);
    expect(starsOf({ hintsUsed: 1, checks: 1, marksFilled: true })).toBe(1);
  });
});

describe('points', () => {
  it('are stars times what the difficulty is worth, doubling per level', () => {
    expect(pointsOf({ hintsUsed: 0, rating: rated('Beginner') })).toBe(9);
    expect(pointsOf({ hintsUsed: 0, rating: rated('Intermediate') })).toBe(18);
    expect(pointsOf({ hintsUsed: 0, rating: rated('Advanced') })).toBe(36);
    expect(pointsOf({ hintsUsed: 0, rating: rated('Expert') })).toBe(72);
    expect(pointsOf({ hintsUsed: 2, rating: rated('Expert') })).toBe(48);
    expect(pointsOf({ hintsUsed: 2, checks: 1, rating: rated('Expert') })).toBe(24);
  });

  it('count a puzzle no technique cracks as expert, and one nothing measured as the least', () => {
    expect(pointsOf({ hintsUsed: 0, rating: rated('Advanced', false) })).toBe(72);
    expect(pointsOf({ hintsUsed: 0 })).toBe(9);
  });

  it('count each grid of a multi-grid puzzle as a sudoku of its own', () => {
    expect(shapeValue(CROSS)).toBe(5);
    expect(pointsOf({ hintsUsed: 0, rating: rated('Beginner') }, CROSS)).toBe(45);
    expect(pointsOf({ hintsUsed: 0, rating: rated('Expert') }, { size: 9, gridCount: 4 })).toBe(288);
  });

  it('weigh a grid by its size against a 9x9', () => {
    expect(pointsOf({ hintsUsed: 0, rating: rated('Beginner') }, grid(6))).toBe(6);
    expect(pointsOf({ hintsUsed: 0, rating: rated('Beginner') }, grid(9))).toBe(9);
    expect(pointsOf({ hintsUsed: 0, rating: rated('Beginner') }, grid(12))).toBe(12);
    expect(pointsOf({ hintsUsed: 0, rating: rated('Beginner') }, grid(16))).toBe(18);
  });

  it('come out whole at every size named, on one grid or five, whatever the stars', () => {
    for (const size of [6, 9, 12, 16]) {
      for (const gridCount of [1, 5]) {
        for (const level of ['Beginner', 'Intermediate', 'Advanced', 'Expert']) {
          for (const help of [{ hintsUsed: 0 }, { hintsUsed: 1 }, { hintsUsed: 1, checks: 1 }]) {
            const exact = shapeValue({ size, gridCount }) * pointsOf({ ...help, rating: rated(level) });

            expect(pointsOf({ ...help, rating: rated(level) }, { size, gridCount })).toBeCloseTo(exact, 9);
          }
        }
      }
    }
  });

  it('take a size nobody named by its side against a 9x9, and a shape nobody can find as a 9x9', () => {
    expect(shapeValue(grid(4))).toBeCloseTo(4 / 9);
    expect(pointsOf({ hintsUsed: 0, rating: rated('Expert') }, grid(4))).toBe(32);
    expect(shapeValue(undefined)).toBe(1);
  });
});

describe('the standings', () => {
  const people = [{ id: 'player', name: 'Player' }, { id: 'friend', name: 'Friend' }];
  const noShapes = new Map<string, { size: number; gridCount: number }>();

  it('rank by points, and say how many were solved and how many earned three stars', () => {
    const table = standingsOf([
      solve({ playerId: 'player', puzzleId: 'a', rating: rated('Beginner'), marksFilled: true }),
      solve({ playerId: 'player', puzzleId: 'b', rating: rated('Beginner'), hintsUsed: 1 }),
      solve({ playerId: 'friend', puzzleId: 'c', rating: rated('Expert'), checks: 1 }),
    ], people, noShapes);

    expect(table.map((line) => [line.playerId, line.points, line.solved, line.threeStars])).toEqual([
      ['friend', 48, 1, 0],
      ['player', 15, 2, 1],
    ]);
  });

  it('price each solve by the shape it was on', () => {
    const shapes = new Map([['cross', CROSS], ['small', grid(6)]]);

    const table = standingsOf([
      solve({ playerId: 'player', puzzleId: 'a', rating: rated('Beginner'), geometryId: 'cross' }),
      solve({ playerId: 'friend', puzzleId: 'b', rating: rated('Beginner'), geometryId: 'small' }),
      solve({ playerId: 'friend', puzzleId: 'c', rating: rated('Beginner'), geometryId: 'gone' }),
    ], people, shapes);

    expect(table.map((line) => [line.playerId, line.points])).toEqual([
      ['player', 45],
      ['friend', 15],
    ]);
  });

  it('keep somebody with nothing solved, rather than leaving them out', () => {
    const table = standingsOf([solve({ playerId: 'player', puzzleId: 'a' })], people, noShapes);

    expect(table.map((line) => line.playerId)).toEqual(['player', 'friend']);
    expect(table[1]!.points).toBe(0);
  });
});

describe('head to head', () => {
  it('counts only the puzzles both solved, and the quicker first solve wins each', () => {
    const result = headToHead([
      solve({ playerId: 'player', puzzleId: 'a', elapsedMs: 50_000 }),
      solve({ playerId: 'friend', puzzleId: 'a', elapsedMs: 70_000 }),
      solve({ playerId: 'player', puzzleId: 'b', elapsedMs: 90_000 }),
      solve({ playerId: 'friend', puzzleId: 'b', elapsedMs: 60_000 }),
      solve({ playerId: 'friend', puzzleId: 'c', elapsedMs: 10_000 }),
    ], 'player', 'friend');

    expect(result.wins).toBe(1);
    expect(result.losses).toBe(1);
    expect(result.shared.map((puzzle) => puzzle.puzzleId).sort()).toEqual(['a', 'b']);
  });

  it('leaves out a puzzle either of them solved together with somebody', () => {
    const result = headToHead([
      // solved with each other: the same solve twice, and nobody won it
      solve({ playerId: 'player', puzzleId: 'a', collaborative: true }),
      solve({ playerId: 'friend', puzzleId: 'a', collaborative: true }),
      // one alone, the other with a third person: two people's time against one's
      solve({ playerId: 'player', puzzleId: 'b', elapsedMs: 90_000 }),
      solve({ playerId: 'friend', puzzleId: 'b', elapsedMs: 30_000, collaborative: true }),
    ], 'player', 'friend');

    expect(result.shared).toEqual([]);
    expect(result.wins + result.losses).toBe(0);
  });

  it('still gives both of them the whole of a solve made together, in the standings', () => {
    const shapes = new Map([['standard-9x9', { size: 9, gridCount: 1 }]]);
    const table = standingsOf([
      solve({ playerId: 'player', puzzleId: 'a', geometryId: 'standard-9x9', collaborative: true }),
      solve({ playerId: 'friend', puzzleId: 'a', geometryId: 'standard-9x9', collaborative: true }),
    ], [{ id: 'player', name: 'Player' }, { id: 'friend', name: 'Friend' }], shapes);

    expect(table[0]!.points).toBeGreaterThan(0);
    expect(table[0]!.points).toBe(table[1]!.points);
  });

  it('breaks a draw on the clock by hints, then checks — the puzzle board’s own order', () => {
    const byHints = headToHead([
      solve({ playerId: 'player', puzzleId: 'a', hintsUsed: 2 }),
      solve({ playerId: 'friend', puzzleId: 'a', hintsUsed: 1 }),
    ], 'player', 'friend');

    const byChecks = headToHead([
      solve({ playerId: 'player', puzzleId: 'a', checks: 0 }),
      solve({ playerId: 'friend', puzzleId: 'a', checks: 1 }),
    ], 'player', 'friend');

    expect(byHints.losses).toBe(1);
    expect(byChecks.wins).toBe(1);
  });
});

describe('the solves, by puzzle', () => {
  it('puts each puzzle’s solves in leaderboard order, and the newest first solve on top', () => {
    const list = byPuzzle([
      solve({ playerId: 'player', puzzleId: 'old', firstSolvedAt: '2026-09-01T10:00:00Z' }),
      solve({ playerId: 'player', puzzleId: 'new', elapsedMs: 90_000, firstSolvedAt: '2026-10-02T10:00:00Z' }),
      solve({ playerId: 'friend', puzzleId: 'new', elapsedMs: 40_000, firstSolvedAt: '2026-10-01T10:00:00Z' }),
    ]);

    expect(list.map((puzzle) => puzzle.puzzleId)).toEqual(['new', 'old']);
    expect(list[0]!.solves.map((s) => s.playerId)).toEqual(['friend', 'player']);
  });

  it('does not move a puzzle up for being played again, which changes nothing on the record', () => {
    const list = byPuzzle([
      solve({ playerId: 'player', puzzleId: 'replayed', firstSolvedAt: '2026-09-01T10:00:00Z', lastSolvedAt: '2026-10-05T10:00:00Z' }),
      solve({ playerId: 'player', puzzleId: 'recent', firstSolvedAt: '2026-10-01T10:00:00Z' }),
    ]);

    expect(list.map((puzzle) => puzzle.puzzleId)).toEqual(['recent', 'replayed']);
  });
});

describe('periods', () => {
  // a Wednesday
  const now = new Date(2026, 9, 7, 15, 30);

  it('start on the first of the month, and on Monday for a week', () => {
    expect(periodStart('all', now)).toBeNull();
    expect(periodStart('month', now)).toEqual(new Date(2026, 9, 1));
    expect(periodStart('week', now)).toEqual(new Date(2026, 9, 5));
  });

  it('start a week on the Monday before a Sunday, not the day after it', () => {
    expect(periodStart('week', new Date(2026, 9, 11, 9))).toEqual(new Date(2026, 9, 5));
  });

  it('are measured by when the puzzle was first solved', () => {
    const lastWeek = solve({ playerId: 'p', puzzleId: 'a', firstSolvedAt: new Date(2026, 9, 3).toISOString() });

    expect(inPeriod(lastWeek, 'week', now)).toBe(false);
    expect(inPeriod(lastWeek, 'month', now)).toBe(true);
    expect(inPeriod(lastWeek, 'all', now)).toBe(true);
  });
});

describe('families', () => {
  const collections = [
    { id: 'd', name: 'Daily Challenges 9x9 Sudoku', count: 1, editable: false },
    { id: 'w', name: 'Weekly Challenges Clover', count: 1, editable: true },
    { id: 'm', name: 'Monthly Challenges 5-Cross', count: 1, editable: true },
    { id: 's', name: 'Surprise 9x9 Sudoku', count: 1, editable: false },
    { id: 'x', name: 'top1465', count: 1, editable: false },
  ];

  it('are found by the names the home screen finds them by', () => {
    const families = familiesOf(collections);

    expect(families.get('d')).toBe('daily');
    expect(families.get('w')).toBe('weekly');
    expect(families.get('m')).toBe('monthly');
    expect(families.get('s')).toBe('surprise');
    expect(families.has('x')).toBe(false);
  });

  it('take a puzzle in by any of its collections', () => {
    const families = familiesOf(collections);

    expect(inFamily({ collectionIds: ['x', 'd'] }, 'daily', families)).toBe(true);
    expect(inFamily({ collectionIds: ['x'] }, 'daily', families)).toBe(false);
    expect(inFamily({ collectionIds: [] }, null, families)).toBe(true);
  });
});
