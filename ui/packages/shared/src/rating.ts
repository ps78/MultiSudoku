import type { PuzzleFilter, Rating } from './types';

/**
 * The difficulties a listing can be filtered by, in order.
 *
 * The five level names plus `machine`, which is not a level at all: it is what a puzzle is called
 * when the human solver could not finish it, and the server takes it in the same parameter. Shared
 * so the builder and the player offer the same vocabulary — a filter that means one thing in one
 * app and another in the other is worse than no filter.
 *
 * The generating run's checkboxes are built from this same list, and deliberately: a run's target is
 * matched as the word a rating would be *labelled* with, so asking for `expert` and then filtering
 * by `expert` have to be the same question. Ticking nothing is not "any difficulty" in the filter's
 * sense — it means the run keeps the first puzzle it makes, which is the difference between a few
 * seconds and an open-ended search.
 */
export const DIFFICULTY_FILTERS = [
  'beginner',
  'intermediate',
  'advanced',
  'expert',
  'machine',
] as const;

export type DifficultyFilter = (typeof DIFFICULTY_FILTERS)[number];

/**
 * What a run's attempts turned out to be, commonest first.
 *
 * A target the shape cannot reach looks exactly like one it has merely not reached yet, and this is
 * the only thing that tells them apart: a thousand attempts on a 4x4 that were all beginner say
 * that asking it for an expert puzzle is never going to finish.
 *
 * The target is counted here too, rather than left out as "what it found instead". It is normally
 * higher than the number the run kept — as many cores as the machine has are part-way through an
 * attempt when the last slot is claimed, and every one of those that matched is a match nobody
 * needed — and a breakdown that left them out would be a tally that did not add up to the attempts
 * beside it.
 */
export function describeAttempts(seen: Record<string, number>): string {
  return Object.entries(seen)
    .sort(([a, count], [b, other]) => other - count || a.localeCompare(b))
    .map(([label, count]) => `${count} ${label}`)
    .join(', ');
}

/**
 * The orders a listing can be asked for, as one control's worth of options.
 *
 * Key and direction in one value, because "dearest first" is the thing somebody wants and "total
 * score, descending" is two questions to answer for it. Shared so the builder and the player offer
 * the same vocabulary if both ever offer it.
 *
 * The empty value is the server's default, which is by name: the puzzles somebody has named, in
 * name order, and then everything else in the order it was stored. A collection nobody has named
 * anything in therefore reads exactly as it did when stored order was the default, which is why
 * `id` is still offered separately rather than as the blank.
 *
 * `difficulty` is the level the label shows, with the cost of the solve breaking ties inside it —
 * the level alone is five values over a catalogue of thirty-eight scored techniques and cannot
 * order the puzzles within one of them.
 *
 * `cellsLeft` is the only key that says anything about a solve that did not finish, which is why it
 * is the only one phrased as being about those. The costs on such a solve are the cost of the
 * deductions it managed before it stopped.
 */
export const PUZZLE_SORTS: { value: string; label: string }[] = [
  { value: '', label: 'By name' },
  { value: 'label:desc', label: 'By name, last first' },
  { value: 'id', label: 'Stored order' },
  { value: 'created:desc', label: 'Newest first' },
  { value: 'created', label: 'Oldest first' },
  { value: 'difficulty', label: 'Easiest first' },
  { value: 'difficulty:desc', label: 'Hardest first' },
  { value: 'totalScore:desc', label: 'Dearest solve' },
  { value: 'totalScore', label: 'Cheapest solve' },
  { value: 'maxScore:desc', label: 'Hardest technique' },
  { value: 'deductions:desc', label: 'Most deductions' },
  { value: 'cellsLeft', label: 'Closest to solvable' },
  { value: 'givens', label: 'Fewest clues' },
  { value: 'givens:desc', label: 'Most clues' },
];

/** One of {@link PUZZLE_SORTS}'s values as the filter fields it stands for. */
export function sortFilter(value: string): Pick<PuzzleFilter, 'sort' | 'desc'> {
  if (value === '') return {};

  const [sort, direction] = value.split(':');

  return direction === 'desc' ? { sort, desc: true } : { sort };
}

/**
 * Whether this order reads a cost, which is a question only a finished solve can answer.
 *
 * `difficulty` is one: it breaks ties on the total, so it asks a cost of every row it orders. The
 * server refuses it alongside `machine` for exactly that reason.
 */
export function sortsByCost(value: string): boolean {
  return ['totalScore', 'maxScore', 'deductions', 'difficulty'].includes(value.split(':')[0] ?? '');
}

/**
 * A total-score filter while it is being typed.
 *
 * Text rather than numbers, because an empty box is a bound that was not given and `0` is a bound
 * that was — a number type would have to spell that difference as `undefined` and then fight the
 * input over it.
 */
export interface ScoreRange {
  min: string;
  max: string;
}

/** No bound at either end: what the filter starts as, and what clearing it restores. */
export const NO_SCORE_RANGE: ScoreRange = { min: '', max: '' };

/** Whether either end of the range is asking for anything. */
export function isScoreRangeSet(range: ScoreRange): boolean {
  return scoreBound(range.min) !== undefined || scoreBound(range.max) !== undefined;
}

/**
 * Why this range can never match, or null when it can.
 *
 * A range whose floor is above its ceiling is a mistake worth saying out loud rather than a query
 * worth sending: the server rejects it, and "nothing matched" would blame the library for what the
 * filter did. Shared so the builder and the player say the same thing about it.
 */
export function scoreRangeError(range: ScoreRange): string | null {
  const min = scoreBound(range.min);
  const max = scoreBound(range.max);

  return min !== undefined && max !== undefined && min > max
    ? 'The lowest total score is above the highest, so nothing can be inside it.'
    : null;
}

/**
 * Why this difficulty, score range and order cannot be asked for together, or null when they can.
 *
 * A cost is what a solve was worth, and `machine` is the word for a puzzle no solve got through:
 * what is stored against one of those is the cost of the deductions the catalogue managed before it
 * stopped, which says how far it got rather than how hard the puzzle is. That holds whether the
 * cost is asked as a bound or as an ordering. The server refuses both combinations; this is so the
 * two apps can say why without asking it first.
 */
export function scoreFilterError(difficulty: string, range: ScoreRange, sort = ''): string | null {
  if (difficulty === 'machine' && isScoreRangeSet(range)) {
    return 'A total score is what a solve cost, and these are the puzzles no solve got through. Clear one of the two.';
  }

  if (difficulty === 'machine' && sortsByCost(sort)) {
    return 'That order is by what a solve cost, and these are the puzzles no solve got through. Order them by how close to solvable they are instead.';
  }

  return scoreRangeError(range);
}

/**
 * The range as filter fields, leaving out an end that was not given.
 *
 * Returns nothing at all for a range that cannot match, so a doomed listing is never asked for —
 * check {@link scoreRangeError} to find out that happened.
 */
export function scoreRangeFilter(range: ScoreRange): Pick<PuzzleFilter, 'minTotalScore' | 'maxTotalScore'> {
  if (scoreRangeError(range)) return {};

  return { minTotalScore: scoreBound(range.min), maxTotalScore: scoreBound(range.max) };
}

/** One end of the range as a number, or undefined when it is blank or not one. */
function scoreBound(text: string): number | undefined {
  const value = Number(text.trim());

  return text.trim() === '' || !Number.isFinite(value) ? undefined : Math.max(0, Math.trunc(value));
}

/**
 * A puzzle as far as reporting its difficulty is concerned.
 *
 * Structural rather than one of the wire types, because a difficulty is asked about in two places
 * that hand over different objects: a listing row and an opened puzzle. Both carry the same two
 * fields, and the label must not depend on which of them it was read from.
 */
export interface Rated {
  rating?: Rating;
  sourceDifficulty?: string;
}

/** A difficulty as it should be shown, and where it came from. */
export interface RatingLabel {
  text: string;
  /** Why it says what it says — worth a tooltip, because the three cases mean different things. */
  title: string;
  /** True when this is what the corpus claimed rather than what this engine measured. */
  claimed: boolean;
  /** True when this engine measured it, but against an older technique catalogue. */
  stale: boolean;
}

/**
 * How to label a puzzle's difficulty.
 *
 * Three different things can be true of a puzzle and they must not be run together, because a file
 * name used to be all of them at once and that is how thirteen of the eighteen bundled cross
 * puzzles ended up mislabelled:
 *
 * - a rating from the running technique catalogue, which is a measurement you can rely on;
 * - a rating from an older one, which is a measurement of a different engine — shown in brackets;
 * - a difficulty the source claimed, which nothing here has checked.
 *
 * Returns null when the puzzle carries none of them.
 */
export function describeRating(puzzle: Rated): RatingLabel | null {
  if (puzzle.rating) {
    return puzzle.rating.current
      ? {
          text: puzzle.rating.label,
          title: 'Measured by the technique catalogue this build is running',
          claimed: false,
          stale: false,
        }
      : {
          text: `(${puzzle.rating.label})`,
          title: 'Measured against an older technique catalogue, so it may no longer hold',
          claimed: false,
          stale: true,
        };
  }

  if (puzzle.sourceDifficulty) {
    return {
      text: puzzle.sourceDifficulty,
      title: 'Claimed by the source this puzzle came from. Nothing here has checked it.',
      claimed: true,
      stale: false,
    };
  }

  return null;
}
