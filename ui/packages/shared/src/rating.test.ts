import { describe, expect, it } from 'vitest';
import {
  NO_SCORE_RANGE,
  PUZZLE_SORTS,
  describeAttempts,
  isScoreRangeSet,
  scoreFilterError,
  scoreRangeError,
  scoreRangeFilter,
  sortFilter,
  sortsByCost,
} from './rating';

describe('the total-score range', () => {
  it('asks for nothing until an end is given', () => {
    expect(isScoreRangeSet(NO_SCORE_RANGE)).toBe(false);
    expect(scoreRangeFilter(NO_SCORE_RANGE)).toEqual({
      minTotalScore: undefined,
      maxTotalScore: undefined,
    });

    expect(isScoreRangeSet({ min: '100', max: '' })).toBe(true);
    expect(scoreRangeFilter({ min: '100', max: '' })).toEqual({
      minTotalScore: 100,
      maxTotalScore: undefined,
    });
  });

  it('keeps a floor of zero, which is a bound and not a blank', () => {
    // "at most 500, from nothing upwards" is a real question, and `0` is how it gets asked
    expect(isScoreRangeSet({ min: '0', max: '500' })).toBe(true);
    expect(scoreRangeFilter({ min: '0', max: '500' })).toEqual({
      minTotalScore: 0,
      maxTotalScore: 500,
    });
  });

  it('ignores what is not a number rather than sending it', () => {
    expect(isScoreRangeSet({ min: '  ', max: 'e' })).toBe(false);
    expect(scoreRangeFilter({ min: '  ', max: 'e' })).toEqual({
      minTotalScore: undefined,
      maxTotalScore: undefined,
    });
  });

  it('explains a range nothing can be inside, and asks for no listing of it', () => {
    const inverted = { min: '500', max: '100' };

    expect(scoreRangeError(inverted)).toContain('above the highest');
    expect(scoreRangeFilter(inverted)).toEqual({});

    // the ends may meet: "exactly this score" is a range of one
    expect(scoreRangeError({ min: '100', max: '100' })).toBeNull();
  });
});

describe('a score asked alongside a difficulty', () => {
  it('refuses machine, which is the word for the puzzles no solve got through', () => {
    // the stored total of one of those is the cost of the deductions it managed before it stopped:
    // how far the catalogue got, not what the puzzle costs
    expect(scoreFilterError('machine', { min: '400', max: '600' })).toContain('no solve got through');
    expect(scoreFilterError('machine', { min: '0', max: '' })).not.toBeNull();
  });

  it('is happy with machine on its own, and with a level alongside a score', () => {
    expect(scoreFilterError('machine', NO_SCORE_RANGE)).toBeNull();
    expect(scoreFilterError('expert', { min: '400', max: '600' })).toBeNull();
    expect(scoreFilterError('', { min: '400', max: '600' })).toBeNull();
  });

  it('still reports a range nothing can be inside, whatever the difficulty', () => {
    expect(scoreFilterError('', { min: '500', max: '100' })).toContain('above the highest');
    expect(scoreFilterError('expert', { min: '500', max: '100' })).toContain('above the highest');
  });
});

describe('the order a listing is asked for', () => {
  it('carries the key and the direction as one choice', () => {
    expect(sortFilter('')).toEqual({});
    expect(sortFilter('cellsLeft')).toEqual({ sort: 'cellsLeft' });
    expect(sortFilter('totalScore:desc')).toEqual({ sort: 'totalScore', desc: true });
  });

  it('offers only keys the server knows, and the default first', () => {
    const known = [
      '', 'id', 'label', 'created', 'givens',
      'difficulty', 'totalScore', 'maxScore', 'deductions', 'cellsLeft',
    ];

    // the blank is the server's default, so it has to be the option a control lands on
    expect(PUZZLE_SORTS[0]?.value).toBe('');
    for (const option of PUZZLE_SORTS) {
      expect(known).toContain(sortFilter(option.value).sort ?? '');
    }
  });

  it('counts difficulty as a cost ordering, because it ties on the total', () => {
    expect(sortsByCost('difficulty')).toBe(true);
    expect(sortsByCost('difficulty:desc')).toBe(true);

    // and so it cannot be asked of the puzzles no solve got through
    expect(scoreFilterError('machine', NO_SCORE_RANGE, 'difficulty')).toContain('no solve got through');

    // while the keys that read a column on the puzzle can be
    expect(sortsByCost('label')).toBe(false);
    expect(sortsByCost('created')).toBe(false);
    expect(scoreFilterError('machine', NO_SCORE_RANGE, 'created')).toBeNull();
  });

  it('knows which keys are a question about what a solve cost', () => {
    expect(sortsByCost('totalScore:desc')).toBe(true);
    expect(sortsByCost('maxScore')).toBe(true);
    expect(sortsByCost('deductions:desc')).toBe(true);

    // the one that is about a solve that stopped, and the two that need no rating at all
    expect(sortsByCost('cellsLeft')).toBe(false);
    expect(sortsByCost('givens')).toBe(false);
    expect(sortsByCost('')).toBe(false);
  });

  it('refuses a cost ordering of the puzzles no solve got through', () => {
    expect(scoreFilterError('machine', NO_SCORE_RANGE, 'totalScore:desc'))
      .toContain('no solve got through');

    // and points at the one that does order them
    expect(scoreFilterError('machine', NO_SCORE_RANGE, 'cellsLeft')).toBeNull();
    expect(scoreFilterError('expert', NO_SCORE_RANGE, 'totalScore:desc')).toBeNull();
  });
});

describe('what a generating run can be asked for', () => {
  it('says what the attempts turned out to be, commonest first', () => {
    const seen = { beginner: 812, intermediate: 96, advanced: 4, expert: 1 };

    // this is what separates a target that is rare on this shape from one it cannot reach at all
    expect(describeAttempts(seen)).toBe('812 beginner, 96 intermediate, 4 advanced, 1 expert');
  });

  it('counts the target too, so the breakdown adds up to the attempts beside it', () => {
    // seven matched and three were kept: as many cores as the machine has are part-way through an
    // attempt when the last slot is claimed, and leaving those out would be a tally that did not
    // account for the four attempts they cost
    expect(describeAttempts({ intermediate: 7, beginner: 5, advanced: 4 }))
      .toBe('7 intermediate, 5 beginner, 4 advanced');
  });

  it('breaks a tie by name, so a poll does not reshuffle the line', () => {
    expect(describeAttempts({ expert: 2, advanced: 2 })).toBe('2 advanced, 2 expert');
    expect(describeAttempts({})).toBe('');
  });
});
