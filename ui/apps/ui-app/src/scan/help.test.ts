import { describe, expect, it } from 'vitest';
import type { Hint } from '@multisudoku/shared';
import { answersToDraw, describeAnswer, drawHint } from './help';

const BLANK = '.'.repeat(81);

/** `cells` with the given cells set: [index, digit] pairs over a blank board. */
function board(...set: [number, string][]): string {
  const cells = [...BLANK];
  for (const [i, digit] of set) cells[i] = digit;
  return cells.join('');
}

/** Every empty cell offering 1 to 9: what the engine would say of a blank board. */
const ALL = Array.from({ length: 81 }, () => ['1', '2', '3', '4', '5', '6', '7', '8', '9']);

const change = (cellId: number, symbols: string[]) => ({ cellId, cellName: `c${cellId}`, symbols });

function hint(over: Partial<Hint>): Hint {
  return { step: null, wrongValues: [], missingCandidates: [], ...over };
}

describe('drawHint', () => {
  it('rings a wrong entry in the error colour and draws nothing else', () => {
    const drawn = drawHint(hint({ wrongValues: [4, 9] }), board([4, '7'], [9, '3']), ALL, 3);

    expect(drawn.stage).toBeNull();
    expect(drawn.candidates.size).toBe(0);
    expect(drawn.callouts).toEqual([{ key: 3, tone: 'error', cellIds: [4, 9] }]);
  });

  it('draws the pattern, pencils in the cells it argues about, and rings the ones it changes', () => {
    // a naked pair at r1c1 and r1c2 removing 1 and 2 from r1c3; r1c4 holds a clue and is in the row
    const found = hint({
      step: { index: 0, strategy: 'Naked Pair', level: 'Intermediate', priority: 60, type: 'PencilMark', changes: [change(2, ['1', '2'])] },
      pattern: {
        cells: [],
        candidates: [
          { cellId: 0, symbol: '1', role: 'Pattern' },
          { cellId: 0, symbol: '2', role: 'Pattern' },
          { cellId: 1, symbol: '1', role: 'Pattern' },
          { cellId: 1, symbol: '2', role: 'Pattern' },
        ],
        partitions: [
          { partitionId: 0, name: 'Row 1', type: 'Row', cellIds: [0, 1, 2, 3, 4, 5, 6, 7, 8], role: 'Witness' },
        ],
        links: [],
      },
    });
    const paper = board([3, '9']);
    const candidates = ALL.map((symbols, i) => (i === 0 || i === 1 ? ['1', '2'] : symbols));
    const drawn = drawHint(found, paper, candidates, 1);

    expect(drawn.stage).not.toBeNull();
    // the row is the argument: nothing in it faded, everything outside it faded
    expect(drawn.stage!.dimmed.has(2)).toBe(false);
    expect(drawn.stage!.dimmed.has(8)).toBe(false);
    expect(drawn.stage!.dimmed.has(9)).toBe(true);
    // the target's candidates are marked as going
    expect(drawn.stage!.candidateRoles.get(2)?.get('1')).toBe('Target');
    // pencilled in the row's empty cells, never in the clue, never outside the row
    expect(drawn.candidates.get(0)).toEqual(['1', '2']);
    expect(drawn.candidates.get(2)).toHaveLength(9);
    expect(drawn.candidates.has(3)).toBe(false);
    expect(drawn.candidates.has(9)).toBe(false);
    expect(drawn.callouts).toEqual([{ key: 1, tone: 'hint', cellIds: [2] }]);
  });

  it('pencils in only the cells changed when the technique annotates nothing', () => {
    const found = hint({
      step: { index: 0, strategy: 'Full House', level: 'Beginner', priority: 4, type: 'Cell', changes: [change(40, ['5'])] },
    });
    const drawn = drawHint(found, BLANK, ALL, 2);

    expect(drawn.stage).toBeNull();
    expect([...drawn.candidates.keys()]).toEqual([40]);
    expect(drawn.callouts).toEqual([{ key: 2, tone: 'hint', cellIds: [40] }]);
  });
});

describe('answersToDraw', () => {
  const answer = '123456789'.repeat(9);
  const clues = board([0, '1']);
  const entries = board([1, '2'], [2, '7']);

  it('draws every blank cell, and nothing over a clue or anything written in', () => {
    const drawn = answersToDraw(answer, clues, entries, 'all');

    expect(drawn.slice(0, 4)).toBe('...4');
    expect([...drawn].filter((c) => c !== '.')).toHaveLength(78);
  });

  it('draws only the cells asked for', () => {
    expect(answersToDraw(answer, clues, entries, new Set([0, 2, 5]))).toBe(board([5, '6']));
  });
});

describe('describeAnswer', () => {
  const answer = '123456789'.repeat(9);
  const clues = board([0, '1']);
  const entries = board([1, '2'], [2, '7']);

  it('says what a cell holds, and calls a disagreeing entry wrong or misread', () => {
    expect(describeAnswer(0, answer, clues, entries)).toBe('Row 1, column 1 is printed: 1.');
    expect(describeAnswer(1, answer, clues, entries)).toBe('Row 1, column 2: 2, as written in.');
    expect(describeAnswer(2, answer, clues, entries)).toMatch(/answer is 3, not the 7/);
    expect(describeAnswer(10, answer, clues, entries)).toBe('Row 2, column 2: 2.');
  });
});
