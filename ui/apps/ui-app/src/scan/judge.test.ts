import { describe, expect, it, vi } from 'vitest';
import { HOUSES, clashes, judge, merge, toValues, type JudgeEngine } from './judge';

const CLUES = '...5.4.....39.18...7..2..9.78.....16..2...4..46.....52.4..9..7...87.61.....3.5...';
const NONE = '.'.repeat(81);

/** An engine that answers `count` and, asked to solve, a solution with a 1 in every empty cell. */
function engine(count: number | ((values: string) => number), answer = '1'.repeat(81)) {
  return {
    countSolutions: vi.fn(async (_: string, values: string) => (typeof count === 'number' ? count : count(values))),
    solve: vi.fn(async () => answer),
  } satisfies JudgeEngine;
}

/** `clues` with these entries written into it, one string of 81 with `.` where nothing is written. */
function written(at: Record<number, string>): string {
  return [...NONE].map((_, i) => at[i] ?? '.').join('');
}

describe('HOUSES', () => {
  it('is 27 houses of nine, every cell in exactly three', () => {
    expect(HOUSES).toHaveLength(27);
    const count = new Array(81).fill(0);
    for (const house of HOUSES) {
      expect(new Set(house).size).toBe(9);
      for (const i of house) count[i]++;
    }
    expect(count.every((c) => c === 3)).toBe(true);
  });
});

describe('clashes', () => {
  it('finds nothing in a real puzzle', () => {
    expect(clashes(CLUES)).toEqual([]);
  });

  it('rings both cells of a repeat, in a row, a column or a block', () => {
    const row = '5.......5' + '.'.repeat(72);
    expect(clashes(row)).toEqual([0, 8]);
    const block = '3' + '.'.repeat(9) + '3' + '.'.repeat(70);
    expect(clashes(block)).toEqual([0, 10]);
  });
});

describe('judge', () => {
  it('says nothing was read without asking the solver', async () => {
    const e = engine(1);
    await expect(judge(NONE, NONE, e)).resolves.toEqual({ kind: 'nothing' });
    expect(e.countSolutions).not.toHaveBeenCalled();
  });

  it('reports a clash without a solve', async () => {
    const e = engine(1);
    const verdict = await judge('55' + '.'.repeat(79), NONE, e);
    expect(verdict).toEqual({ kind: 'clash', cells: [0, 1] });
    expect(e.countSolutions).not.toHaveBeenCalled();
  });

  it("asks for the count of a standard 9x9 and words the solver's answer", async () => {
    const e = engine(1);
    await expect(judge(CLUES, NONE, e)).resolves.toEqual({ kind: 'proper', progress: null });
    expect(e.countSolutions).toHaveBeenCalledWith('standard-9x9', toValues(CLUES));
    expect(e.solve).not.toHaveBeenCalled();
    await expect(judge(CLUES, NONE, engine(2))).resolves.toEqual({ kind: 'ambiguous', progress: null });
    await expect(judge(CLUES, NONE, engine(0))).resolves.toEqual({ kind: 'impossible' });
  });

  it('takes a board printed full as a solution, checked against the rules alone', async () => {
    const e = engine(1);
    const solution = '534678912672195348198342567859761423426853791713924856961537284287419635345286179';
    await expect(judge(solution, NONE, e)).resolves.toEqual({ kind: 'printed' });
    expect(e.countSolutions).not.toHaveBeenCalled();
    await expect(judge('5' + solution.slice(1, 80) + '5', NONE, e)).resolves.toMatchObject({ kind: 'clash' });
  });

  describe('with entries, against the one answer', () => {
    const answer = [...CLUES].map((c) => (c === '.' ? '1' : c)).join('');

    it('is on track while every entry is the answer’s', async () => {
      await expect(judge(CLUES, written({ 0: '1', 1: '1' }), engine(1, answer))).resolves.toEqual({
        kind: 'proper',
        progress: { kind: 'on-track' },
      });
    });

    it('names every entry that is not the answer’s', async () => {
      await expect(judge(CLUES, written({ 0: '1', 1: '2', 4: '7' }), engine(1, answer))).resolves.toEqual({
        kind: 'proper',
        progress: { kind: 'wrong', cells: [1, 4] },
      });
    });

    it('says a full and right board is solved', async () => {
      const entries = [...CLUES].map((c) => (c === '.' ? '1' : '.')).join('');
      await expect(judge(CLUES, entries, engine(1, answer))).resolves.toEqual({
        kind: 'proper',
        progress: { kind: 'solved' },
      });
    });
  });

  describe('with entries and no one answer', () => {
    it('rings an entry that repeats a digit, and never a clue that does not', async () => {
      // the 5 at r1c4 is a clue; an entry of 5 at r1c1 repeats it in the row
      const verdict = await judge(CLUES, written({ 0: '5' }), engine(2));
      expect(verdict).toEqual({ kind: 'ambiguous', progress: { kind: 'clash', cells: [0] } });
    });

    it('asks whether the board can still be completed', async () => {
      const stuck = engine((values) => (values === toValues(CLUES) ? 2 : 0));
      await expect(judge(CLUES, written({ 0: '1' }), stuck)).resolves.toEqual({
        kind: 'ambiguous',
        progress: { kind: 'stuck' },
      });
      await expect(judge(CLUES, written({ 0: '1' }), engine(2))).resolves.toEqual({
        kind: 'ambiguous',
        progress: { kind: 'completable' },
      });
    });
  });
});

describe('merge', () => {
  it('writes the entries into the cells the clues leave', () => {
    expect(merge('1..' + '.'.repeat(78), '.2.' + '.'.repeat(78)).slice(0, 3)).toBe('12.');
  });
});
