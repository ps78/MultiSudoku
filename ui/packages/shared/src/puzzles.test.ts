import { describe, expect, it } from 'vitest';
import { createdOn, createdTitle, isLabelled, puzzleTitle } from './puzzles';

describe('what to call a puzzle', () => {
  it('shows the label when there is one', () => {
    expect(puzzleTitle({ id: '8543f623fc58f46f', label: "Tuesday's puzzle" })).toBe(
      "Tuesday's puzzle",
    );
  });

  it('falls back to the id, which is what there is when nobody has named it', () => {
    expect(puzzleTitle({ id: '8543f623fc58f46f' })).toBe('8543f623fc58f46f');
    expect(puzzleTitle({ id: '8543f623fc58f46f', label: undefined })).toBe('8543f623fc58f46f');
  });

  it('treats a blank label as no label', () => {
    // the server stores blank as null, but a draft in the box is blank before it is saved and the
    // row must not go momentarily nameless
    expect(puzzleTitle({ id: 'abc', label: '' })).toBe('abc');
    expect(puzzleTitle({ id: 'abc', label: '   ' })).toBe('abc');
    expect(isLabelled({ id: 'abc', label: '   ' })).toBe(false);
    expect(isLabelled({ id: 'abc', label: 'named' })).toBe(true);
  });

  it('trims a label rather than showing the spaces round it', () => {
    expect(puzzleTitle({ id: 'abc', label: '  spaced  ' })).toBe('spaced');
  });

  it('takes a stand-in other than the id, which is how the player keeps its corpus names', () => {
    // label beats name beats id — one rule, with each caller saying what stands in for a label
    expect(puzzleTitle({ id: 'abc', label: 'mine' }, 'corpus name')).toBe('mine');
    expect(puzzleTitle({ id: 'abc' }, 'corpus name')).toBe('corpus name');
    expect(puzzleTitle({ id: 'abc' }, null)).toBe('abc');
    expect(puzzleTitle({ id: 'abc' }, '')).toBe('abc');
  });
});

describe('when a puzzle was stored', () => {
  it('reads a date back as a short local one', () => {
    // the exact rendering is the locale's business; what matters is that it is not the raw ISO
    // string and not empty
    const shown = createdOn('2026-01-01T09:30:00+00:00');

    expect(shown).not.toBe('');
    expect(shown).not.toContain('T');
  });

  it('says nothing at all when there is nothing to say', () => {
    // a puzzle built from a value string is not stored and so has no date; a blank is better than
    // the word "Invalid Date" where a date goes
    expect(createdOn(undefined)).toBe('');
    expect(createdOn('not a date')).toBe('');
    expect(createdTitle(undefined)).toBe('');
    expect(createdTitle('not a date')).toBe('');
  });

  it('spells the moment out in full for a tooltip', () => {
    expect(createdTitle('2026-01-01T09:30:00+00:00')).toMatch(/^Added /);
  });
});
