import { describe, expect, it } from 'vitest';
import type { Collection } from '@multisudoku/shared';
import {
  alphabetical,
  describeMonth,
  formatMonthLabel,
  isMonthLabel,
  monthStart,
  monthlyChallenges,
  spellLabel,
  surpriseBags,
  weeklyChallenges,
} from './challenges';

/**
 * Which collections belong to the two families, and what each of them is called.
 *
 * This is the whole of the convention the weekly and surprise screens are built on, and it is a
 * convention about names somebody types into the builder rather than anything the store enforces
 * — so the cases worth pinning are the ones a person would actually produce: the plural, a colon,
 * a dash, and a name that happens to start with the same letters and is not one.
 */

function collection(id: string, name: string): Collection {
  return { id, name, count: 10, editable: true };
}

describe('weeklyChallenges', () => {
  it('takes every collection named for the weekly challenge and drops the rest', () => {
    const found = weeklyChallenges([
      collection('weekly-clover', 'Weekly Challenge Clover'),
      collection('daily', 'Daily Challenges 9x9 Sudoku'),
      collection('surprise-9x9', 'Surprise 9x9'),
      collection('weekly-triple', 'Weekly Challenges Triple'),
    ]);

    expect(found.map((entry) => entry.name)).toEqual(['Clover', 'Triple']);
  });

  it('reads the singular and the plural, and eats the punctuation after either', () => {
    const found = weeklyChallenges([
      collection('a', 'Weekly Challenge: 5-Cross'),
      collection('b', 'weekly challenges – Triple Sudoku'),
      collection('c', 'WEEKLY CHALLENGE  Clover'),
    ]);

    expect(found.map((entry) => entry.name)).toEqual(['5-Cross', 'Triple Sudoku', 'Clover']);
  });

  it('keeps the rest of the name as it was typed, capitals and all', () => {
    const [found] = weeklyChallenges([collection('a', 'Weekly Challenges 5-Cross Sudoku')]);

    // the remainder verbatim: this app does not know which words in it are a shape and which are
    // decoration, and guessing would be a rename nobody asked for
    expect(found!.name).toBe('5-Cross Sudoku');
  });

  it('routes each one by a slug of its name', () => {
    const found = weeklyChallenges([
      collection('wc-1', 'Weekly Challenge 5-Cross'),
      collection('wc-2', 'Weekly Challenge Clover'),
    ]);

    expect(found.map((entry) => entry.key)).toEqual(['5-cross', 'clover']);
  });

  it('falls back to the collection id when two names would slug the same', () => {
    const found = weeklyChallenges([
      collection('wc-1', 'Weekly Challenge 5-Cross'),
      collection('wc-2', 'Weekly Challenge 5 cross'),
    ]);

    // two rows that opened the same collection would be a menu picking for you
    expect(found.map((entry) => entry.key)).toEqual(['5-cross', 'wc-2']);
  });

  it('still lists a collection with nothing after the prefix', () => {
    const found = weeklyChallenges([collection('weekly', 'Weekly Challenge')]);

    expect(found).toHaveLength(1);
    expect(found[0]!.key).toBe('weekly');
    expect(found[0]!.name).toBe('Weekly Challenge');
  });

  it('is not fooled by a longer word that starts the same way', () => {
    expect(weeklyChallenges([collection('a', 'Weekly Challenger Cup')])).toEqual([]);
  });

  it('wants the words at the front, not merely somewhere', () => {
    // a rule that only required the words would leave nothing to call this one
    expect(weeklyChallenges([collection('a', 'Clover, weekly challenge')])).toEqual([]);
  });
});

describe('surpriseBags', () => {
  it('takes every collection named for a surprise and drops the rest', () => {
    const found = surpriseBags([
      collection('surprise', 'Surprise Sudoku 9x9'),
      collection('daily', 'Daily Challenges 9x9 Sudoku'),
      collection('wc', 'Weekly Challenges Clover 9x9'),
      collection('surprise-6x6', 'Surprise Sudoku x6'),
    ]);

    // "Surprise Sudoku x6" is the case the three hard-coded sizes could not see: it holds neither
    // the word 9x9, 12x12 nor 16x16, so the old match found nothing and the bag was invisible
    expect(found.map((entry) => entry.name)).toEqual(['Sudoku 9x9', 'Sudoku x6']);
    expect(found.map((entry) => entry.key)).toEqual(['sudoku-9x9', 'sudoku-x6']);
  });

  it('reads the plural and the punctuation after it, like the other family', () => {
    const found = surpriseBags([
      collection('a', 'Surprises: 12x12'),
      collection('b', 'surprise – Clover'),
    ]);

    expect(found.map((entry) => entry.name)).toEqual(['12x12', 'Clover']);
  });

  it('does not take a collection that only mentions one', () => {
    expect(surpriseBags([collection('a', 'A surprise every day')])).toEqual([]);
  });

  it('keeps the two families apart', () => {
    const both = [
      collection('wc', 'Weekly Challenge Clover'),
      collection('sb', 'Surprise 9x9'),
    ];

    expect(weeklyChallenges(both).map((e) => e.collection.id)).toEqual(['wc']);
    expect(surpriseBags(both).map((e) => e.collection.id)).toEqual(['sb']);
  });
});

describe('monthlyChallenges', () => {
  it('reads its own prefix and leaves the other families alone', () => {
    const all = [
      collection('mc-clover', 'Monthly Challenge Clover'),
      collection('mc-cross', 'Monthly Challenges: 5-Cross'),
      collection('wc', 'Weekly Challenge Clover'),
      collection('sb', 'Surprise 9x9'),
      collection('daily', 'Daily Challenges 9x9 Sudoku'),
    ];

    expect(monthlyChallenges(all).map((entry) => entry.name)).toEqual(['Clover', '5-Cross']);
    expect(weeklyChallenges(all).map((entry) => entry.collection.id)).toEqual(['wc']);
  });

  it('is not fooled by the word month somewhere else in the name', () => {
    expect(monthlyChallenges([collection('a', 'Clover, monthly challenge')])).toEqual([]);
  });
});

describe('alphabetical', () => {
  it('orders by name rather than by the order the store gave', () => {
    const shapes = weeklyChallenges([
      collection('a', 'Weekly Challenge Triple'),
      collection('b', 'Weekly Challenge clover'),
      collection('c', 'Weekly Challenge Whirlwind'),
      collection('d', 'Weekly Challenge 5-Cross'),
    ]);

    expect(alphabetical(shapes).map((shape) => shape.name)).toEqual([
      '5-Cross',
      'clover',
      'Triple',
      'Whirlwind',
    ]);
  });

  it('compares the numbers in a name as numbers', () => {
    const bags = surpriseBags([
      collection('surprise', 'Surprise Sudoku 9x9'),
      collection('surprise-12x12', 'Surprise Sudoku 12x12'),
      collection('surprise-16x16', 'Surprise Sudoku 16x16'),
      collection('surprise-6x6', 'Surprise Sudoku 6x6'),
    ]);

    expect(alphabetical(bags).map((bag) => bag.name)).toEqual([
      'Sudoku 6x6',
      'Sudoku 9x9',
      'Sudoku 12x12',
      'Sudoku 16x16',
    ]);
  });
});

describe('month labels', () => {
  // The spelling is the server's: LabelEditor writes `2026 March`, invariant and spelled out.
  // These pin this file's half of that contract.

  it('knows one when it sees one', () => {
    expect(isMonthLabel('2026 March')).toBe(true);
    expect(isMonthLabel('2026 december')).toBe(true);

    expect(isMonthLabel('2026-03-01')).toBe(false);
    expect(isMonthLabel('March')).toBe(false);
    expect(isMonthLabel('2026 Marchx')).toBe(false);
    expect(isMonthLabel(undefined)).toBe(false);
  });

  it('orders a year chronologically, which sorting the labels does not', () => {
    const year = ['2026 March', '2026 January', '2026 December', '2026 April'];

    expect([...year].sort((a, b) => monthStart(a).getTime() - monthStart(b).getTime())).toEqual([
      '2026 January',
      '2026 March',
      '2026 April',
      '2026 December',
    ]);

    // the bug this exists to stop: as strings they come out alphabetically, which reads like an
    // order right up until somebody notices April is first
    expect([...year].sort()).toEqual([
      '2026 April',
      '2026 December',
      '2026 January',
      '2026 March',
    ]);
  });

  it('orders across a year boundary too', () => {
    expect(monthStart('2025 December').getTime()).toBeLessThan(monthStart('2026 January').getTime());
  });

  it('writes one out with the month first, the way a person says it', () => {
    const written = formatMonthLabel('2026 March');

    // not an exact string: the month name is rendered in whatever locale is running the test
    expect(written).toContain('2026');
    expect(written).not.toBe('2026 March');
    expect(formatMonthLabel('not a month')).toBe('not a month');
  });

  it('says this month and last month, and nothing for the ones further back', () => {
    const label = (offset: number) => {
      const at = new Date();
      at.setDate(1);
      at.setMonth(at.getMonth() - offset);

      const names = [
        'January', 'February', 'March', 'April', 'May', 'June',
        'July', 'August', 'September', 'October', 'November', 'December',
      ];

      return `${at.getFullYear()} ${names[at.getMonth()]}`;
    };

    expect(describeMonth(label(0))).toBe('This month');
    expect(describeMonth(label(1))).toBe('Last month');
    expect(describeMonth(label(5))).toBeNull();
  });
});

describe('spellLabel', () => {
  it('spells each scheme its own way and leaves anything else alone', () => {
    // one rule over both, so a puzzle chosen from a row saying "March 2026" is not headed
    // "2026 March" a moment later
    expect(spellLabel('2026 March')).toBe(formatMonthLabel('2026 March'));
    expect(spellLabel('2026-09-14')).toContain('2026');
    expect(spellLabel("Player's favourite")).toBe("Player's favourite");
  });
});
