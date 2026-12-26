import { describe, expect, it } from 'vitest';
import { describeHelp, describeHelpShort, unaided } from './help';

describe('describeHelp', () => {
  it('always says how many hints, and the rest only when there was any', () => {
    expect(describeHelp({ hintsUsed: 0 })).toBe('no hints');
    expect(describeHelp({ hintsUsed: 1 })).toBe('1 hint');
    expect(describeHelp({ hintsUsed: 0, checks: 0, marksFilled: false })).toBe('no hints');
  });

  it('runs the kinds together the way a sentence does', () => {
    expect(describeHelp({ hintsUsed: 2, checks: 1 })).toBe('2 hints and 1 check');
    expect(describeHelp({ hintsUsed: 0, marksFilled: true })).toBe('no hints and the marks filled in');
    expect(describeHelp({ hintsUsed: 3, checks: 2, marksFilled: true }))
      .toBe('3 hints, 2 checks and the marks filled in');
  });
});

describe('describeHelpShort', () => {
  it('says nothing for a solve that had no help', () => {
    expect(describeHelpShort({ hintsUsed: 0, checks: 0 })).toBe('');
  });

  it('names each kind that was had, on the end of a row', () => {
    expect(describeHelpShort({ hintsUsed: 1, checks: 2, marksFilled: true }))
      .toBe(' · 1 hint · 2 checks · marks filled');
  });

  it('says a solve was made together, last, whatever help it had', () => {
    expect(describeHelpShort({ hintsUsed: 0, collaborative: true })).toBe(' · together');
    expect(describeHelpShort({ hintsUsed: 2, collaborative: true })).toBe(' · 2 hints · together');
  });

  it('does not count being together as help', () => {
    expect(unaided({ hintsUsed: 0, collaborative: true })).toBe(true);
  });
});

describe('unaided', () => {
  it('is any help at all, not only hints', () => {
    expect(unaided({ hintsUsed: 0 })).toBe(true);
    expect(unaided({ hintsUsed: 0, checks: 1 })).toBe(false);
    expect(unaided({ hintsUsed: 0, marksFilled: true })).toBe(false);
  });
});
