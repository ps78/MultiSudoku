import type { ScoreRange } from '../rating';

export interface ScoreRangeFilterProps {
  value: ScoreRange;
  onChange: (range: ScoreRange) => void;
  className?: string;
}

/**
 * The two ends of a total-score filter.
 *
 * Boxes rather than a select, because the total is a number and the questions worth asking of it
 * are ranges — "under a thousand", "between two and five" — where a difficulty is one of five words.
 * The bands that would make a select would have to be invented here, and they could not hold: the
 * total grows with the grid, so a band that means "hard" for a 9x9 means "trivial" for a 5-cross.
 *
 * Shared between the builder and the player for the same reason the difficulty vocabulary is: a
 * filter that means one thing in one app and another in the other is worse than no filter.
 */
export function ScoreRangeFilter({ value, onChange, className }: ScoreRangeFilterProps) {
  const bound = (end: keyof ScoreRange) => (text: string) => onChange({ ...value, [end]: text });

  return (
    <span className={className ?? 'score-range'} role="group" aria-label="Total score">
      <input
        type="number"
        min={0}
        step={100}
        inputMode="numeric"
        className="score"
        placeholder="min score"
        aria-label="Lowest total score"
        title="Lowest total score: the whole cost of the measured solve, every deduction added up"
        value={value.min}
        onChange={(e) => bound('min')(e.target.value)}
      />
      <span className="score-dash" aria-hidden="true">
        –
      </span>
      <input
        type="number"
        min={0}
        step={100}
        inputMode="numeric"
        className="score"
        placeholder="max score"
        aria-label="Highest total score"
        title="Highest total score: the whole cost of the measured solve, every deduction added up"
        value={value.max}
        onChange={(e) => bound('max')(e.target.value)}
      />
    </span>
  );
}
