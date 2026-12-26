import { describe, expect, it } from 'vitest';
import type { Technique } from '@multisudoku/shared';
import { describeOutcome, pathRows } from './SolutionPath';

function technique(name: string, priority: number): Technique {
  return {
    slug: name.toLowerCase().replace(/ /g, '-'),
    name,
    level: priority <= 14 ? 'Beginner' : 'Intermediate',
    priority,
    type: 'Cell',
    requiresUniqueSolution: false,
    summary: '',
    description: '',
    exampleCount: 0,
    practiceCount: 0,
  };
}

const CATALOGUE = [technique('X-Wing', 140), technique('Full house', 4), technique('Hidden single', 14)];

describe('pathRows', () => {
  it('puts the techniques in order of difficulty, whatever order the counts came in', () => {
    const rows = pathRows(['X-Wing', 'Hidden single', 'Full house'], { 'X-Wing': 1, 'Hidden single': 30, 'Full house': 9 }, CATALOGUE);

    expect(rows.map((row) => [row.name, row.uses])).toEqual([
      ['Full house', 9],
      ['Hidden single', 30],
      ['X-Wing', 1],
    ]);
  });

  it('keeps a name the catalogue does not know, at the end, and leaves the counts out until they are in', () => {
    const rows = pathRows(['Renamed long ago', 'Full house'], null, CATALOGUE);

    expect(rows.map((row) => row.name)).toEqual(['Full house', 'Renamed long ago']);
    expect(rows.every((row) => row.uses === null)).toBe(true);
    expect(rows[1]?.technique).toBeUndefined();
  });
});

describe('describeOutcome', () => {
  it('says what a finished solve took', () => {
    expect(
      describeOutcome({ solved: true, cellsLeft: 0, backtracks: 0, level: 'Advanced', applied: 101, techniques: 7 }),
    ).toBe('Advanced. Solved with 7 techniques, applied 101 times.');
  });

  it('says when it had to guess, and does without the count while it is still being worked out', () => {
    expect(
      describeOutcome({ solved: true, cellsLeft: 0, backtracks: 1, level: 'Expert', applied: null, techniques: 1 }),
    ).toBe('Expert. Solved with 1 technique. It had to guess once.');
  });

  it('calls an unfinished solve how far the techniques got, never what the puzzle takes', () => {
    expect(
      describeOutcome({ solved: false, cellsLeft: 41, backtracks: 0, level: 'Expert', applied: 12, techniques: 4 }),
    ).toMatch(/could not finish it with 41 cells left/);
  });
});
