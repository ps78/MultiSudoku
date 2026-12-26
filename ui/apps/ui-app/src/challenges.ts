import {
  describeRating,
  puzzleTitle,
  type Collection,
  type PlayerResult,
  type Puzzle,
  type Rating,
  type RatingLabel,
} from '@multisudoku/shared';

/**
 * What the three challenge tiles are made of: which collections they draw from, how a date reads,
 * and what a difficulty is called.
 *
 * The collections are found by **name**, not by id. The ids in the store are not derived from the
 * names — "Daily Challenges 9x9 Sudoku" is filed as `daily-challenges` — so an id here would be a
 * second, invisible naming convention that a person filling the store has no way of knowing about.
 * The names are the thing somebody typed, so the names are what this matches.
 *
 * Two of the three tiles go further and treat the name as a **family**: every collection whose
 * name begins "Weekly Challenge", or "Surprise", is one of them, and what is left of the name is
 * what it is called on screen. That is the only way a store can grow a shape without the app being
 * rebuilt, and the only way a shape the app never heard of can appear at all. What it costs is
 * that the name carries the meaning: renaming a collection renames the row, and taking the prefix
 * off it takes the row away.
 *
 * The daily challenge is the one that is still a single named collection, because it is one: a
 * family of dailies is not a thing. It is matched on a set of words rather than on a prefix, so
 * that "Daily Challenges 9x9" and "Daily 9x9 Sudoku" are both found. A tile whose collection is
 * missing says so rather than disappearing: these are made by hand, and a store that has not got
 * round to one of them yet is a normal state and not a fault.
 */

/** One tile's source: what to call it, and the words its collection's name must contain. */
export interface ChallengeSource {
  /** What this is called in a route, e.g. `daily`. */
  key: string;
  name: string;
  /** A line under the name, where there is room for one. */
  blurb?: string;
  /** Every one of these must appear as a whole word in the collection's name. */
  words: string[];
}

/** The daily challenge: one 9x9 per day, at each difficulty the day was filled with. */
export const DAILY: ChallengeSource = {
  key: 'daily',
  name: 'Daily Challenge',
  blurb: 'A 9x9 for every day',
  words: ['daily', '9x9'],
};

/**
 * What a collection has to be called to belong to one of the two families.
 *
 * The words at the start, with whatever punctuation somebody put after them eaten as well — so
 * "Weekly Challenges Clover", "Weekly Challenge: 5-Cross" and "Weekly challenge – Triple Sudoku"
 * all match and give up "Clover", "5-Cross" and "Triple Sudoku". `challenges?` and `surprises?`
 * take the plural, because both spellings are in use and neither is wrong.
 *
 * Anchored at the start, unlike {@link findCollection}'s bag of words, because that is what the
 * rule *is*: a family named by prefix, with the part after the prefix naming the member. A rule
 * that merely required the words somewhere would make "Clover, weekly challenge" a member with
 * nothing left to call it.
 */
const WEEKLY_PREFIX = /^\s*weekly\s+challenges?\b[\s:,.–—-]*/i;

/** The monthly challenge, which is the weekly one at a different pace. */
const MONTHLY_PREFIX = /^\s*monthly\s+challenges?\b[\s:,.–—-]*/i;

/** The undated family. Just the one word, since that is what these collections are called. */
const SURPRISE_PREFIX = /^\s*surprises?\b[\s:,.–—-]*/i;

/**
 * One member of a family: a collection, and what to call it.
 *
 * Not a {@link ChallengeSource}, because these are not written down anywhere. The daily challenge
 * is one collection and a build knows its name; these are however many somebody has made, called
 * whatever they called them. So they are derived from the store rather than matched against a list.
 */
export interface NamedChallenge {
  /** What it is called in a route, e.g. `clover` in `weekly/2026-09-14/clover`. */
  key: string;
  /** What is left of the collection's name once the prefix is off it. */
  name: string;
  collection: Collection;
}

/**
 * Every weekly challenge the store holds, in the order their collections came back — which is not
 * the order they are shown in: see {@link alphabetical}.
 *
 * This used to be three lines of constants — clover, cross, triple — matched by word. Adding a
 * fourth shape meant a deploy of the app, and a collection somebody named anything else was
 * invisible: the screen said "no collections are named for the weekly challenge" while the
 * collection sat right there in the list. The prefix is the convention, so the prefix is the rule.
 */
export function weeklyChallenges(collections: readonly Collection[]): NamedChallenge[] {
  return familyUnder(collections, WEEKLY_PREFIX);
}

/**
 * Every monthly challenge the store holds.
 *
 * The weekly rule with a different word in front of it. What differs is not here but in how the
 * labels are spelled: a week is named for the day it starts and a month is named `2026 March`, so
 * the two series read, sort and compare differently — see {@link MONTHLY} and {@link WEEKLY}.
 */
export function monthlyChallenges(collections: readonly Collection[]): NamedChallenge[] {
  return familyUnder(collections, MONTHLY_PREFIX);
}

/**
 * Every surprise bag the store holds, found the same way and for the same reason.
 *
 * These were three constants too — 9x9, 12x12, 16x16 — and the store this was written against has
 * a fourth that none of them matched. A bag is a bag whatever size its grids are, and the screen
 * has no business holding an opinion about which sizes exist.
 *
 * What went with the constants is the line under each name, which said things like "Twelve
 * symbols, 3x4 blocks". That was a fact about the shape, so the screen now reads it off the shape
 * rather than off a list: one puzzle out of the bag names a geometry, and the geometry says how
 * many symbols and what the blocks are, for any bag anybody makes.
 */
export function surpriseBags(collections: readonly Collection[]): NamedChallenge[] {
  return familyUnder(collections, SURPRISE_PREFIX);
}

/**
 * The collections whose names begin with a family's words, named by what is left.
 *
 * The key is a slug of that remainder, which is what the route carries. Two collections whose
 * names slug the same — "5-Cross" and "5 cross" — would otherwise be one row that opened whichever
 * came first, so the second falls back to its collection id, which is unique by definition. An
 * empty remainder does the same: a collection called exactly "Weekly Challenge" has a prefix and
 * nothing after it, and it is still a collection.
 */
function familyUnder(collections: readonly Collection[], prefix: RegExp): NamedChallenge[] {
  const found: NamedChallenge[] = [];
  const taken = new Set<string>();

  for (const collection of collections) {
    if (!prefix.test(collection.name)) continue;

    const rest = collection.name.replace(prefix, '').trim();
    const slug = rest.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');
    const key = slug.length > 0 && !taken.has(slug) ? slug : collection.id;

    taken.add(key);
    found.push({ key, name: rest.length > 0 ? rest : collection.name, collection });
  }

  return found;
}

/**
 * A family in the order to offer it: alphabetically, by the name it is shown under.
 *
 * The store lists collections by id, and an id is fixed when a collection is made — so a collection
 * moved from one family to another by renaming it is still filed under its old id, and was listed
 * wherever that happened to sort. The name is what the person reads, so it is what the list is
 * ordered by, and it stays right however the collections are moved about next.
 *
 * Numbers compare as numbers, so a 6x6 comes before a 12x12 rather than after it, and case and
 * accents do not separate names that read the same.
 */
export function alphabetical<T extends { name: string }>(entries: readonly T[]): T[] {
  return [...entries].sort((a, b) => NAME_ORDER.compare(a.name, b.name));
}

const NAME_ORDER = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' });

/**
 * The collection a source names, or null when the store has not got one.
 *
 * Case and punctuation are ignored and the words may appear in any order, so the match survives
 * "Surprise 16x16", "Surprise 16x16 Sudoku" and "Sudoku surprise: 16x16" alike. Whole words rather
 * than substrings, so that a source asking for `9x9` never matches a collection of 19x19s.
 */
export function findCollection(
  collections: readonly Collection[],
  source: ChallengeSource,
): Collection | null {
  return (
    collections.find((collection) => {
      const words = new Set(tokenise(collection.name));

      return source.words.every((word) => words.has(word));
    }) ?? null
  );
}

/** A name as the set of words it is made of: lower case, split on anything that is not a letter or digit. */
function tokenise(name: string): string[] {
  return name.toLowerCase().split(/[^a-z0-9]+/).filter((word) => word.length > 0);
}

// ---- dates ------------------------------------------------------------------------------------
// A label is free text — somebody can call a puzzle anything — so everything here treats "this
// label is a date" as something to be checked rather than assumed. A collection whose labels are
// not dates still lists, it just lists them as names.

const DATE_LABEL = /^\d{4}-\d{2}-\d{2}$/;

/** Whether a label is one of the dates a series is named with. */
export function isDateLabel(label: string | undefined): label is string {
  return label !== undefined && DATE_LABEL.test(label);
}

/** Today, spelled the way a label is. Local rather than UTC: "today" is where the player is. */
export function today(): string {
  const now = new Date();
  const month = `${now.getMonth() + 1}`.padStart(2, '0');
  const day = `${now.getDate()}`.padStart(2, '0');

  return `${now.getFullYear()}-${month}-${day}`;
}

/**
 * A date label as a date.
 *
 * Built from the three parts rather than handed to `new Date(label)`, which reads a bare
 * `YYYY-MM-DD` as **UTC midnight** — so west of Greenwich every label would render as the day
 * before, which is a bug that only shows up for some of the people using it.
 */
function parseDateLabel(label: string): Date {
  const [year, month, day] = label.split('-').map(Number);

  return new Date(year!, month! - 1, day!);
}

/** A date label written out for a person: `Mon 14 Sep 2026`. Anything else comes back unchanged. */
export function formatDateLabel(label: string): string {
  if (!isDateLabel(label)) return label;

  return parseDateLabel(label).toLocaleDateString(undefined, {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
    year: 'numeric',
  });
}

// ---- months -----------------------------------------------------------------------------------
// A month is not a date, and the store says so: `LabelEditor` writes `2026 March`, spelled out and
// in the invariant culture, because a month is read rather than sorted and a stored label must not
// depend on what language the server was set to. Everything below reads that spelling, so it has
// to agree with `LabelEditor.LabelFor` — which is the same contract `DATE_LABEL` has with the other
// two schemes, and the reason both live in this file rather than wherever they happen to be used.

const MONTH_LABEL = /^(\d{4}) ([A-Za-z]+)$/;

/** The invariant month names, which is what the server writes and therefore what this reads. */
const MONTH_NAMES = [
  'january', 'february', 'march', 'april', 'may', 'june',
  'july', 'august', 'september', 'october', 'november', 'december',
];

/** Whether a label is one of the months a series is named with. */
export function isMonthLabel(label: string | undefined): label is string {
  return label !== undefined && monthIndex(label) >= 0;
}

/** Which month a label names, 0-11, or -1 when it names none. */
function monthIndex(label: string): number {
  const match = MONTH_LABEL.exec(label);

  return match ? MONTH_NAMES.indexOf(match[2]!.toLowerCase()) : -1;
}

/**
 * The first of the month a label names.
 *
 * **This is what orders them, and it has to be.** `2026 March` and `2026 April` sort the wrong way
 * round as strings — alphabetically April comes first — so a month series sorted the way a date
 * series is would list a year in the order April, August, December, February. The year leading
 * gets years into order and nothing else.
 */
export function monthStart(label: string): Date {
  const match = MONTH_LABEL.exec(label);
  const month = monthIndex(label);

  return month < 0 ? new Date(0) : new Date(Number(match![1]), month, 1);
}

/** A month label written out for a person: `March 2026`. Anything else comes back unchanged. */
export function formatMonthLabel(label: string): string {
  if (!isMonthLabel(label)) return label;

  return monthStart(label).toLocaleDateString(undefined, { month: 'long', year: 'numeric' });
}

/**
 * `This month` or `Last month`, or null when it is neither.
 *
 * The same job {@link describeDay} does and deliberately shorter: a month is coarse enough that
 * "three months ago" is arithmetic nobody needs done for them, where "four days ago" is the whole
 * point of saying it.
 */
export function describeMonth(label: string): string | null {
  if (!isMonthLabel(label)) return null;

  const at = monthStart(label);
  const now = new Date();
  const months =
    (now.getFullYear() - at.getFullYear()) * 12 + (now.getMonth() - at.getMonth());

  if (months === 0) return 'This month';
  if (months === 1) return 'Last month';

  return null;
}

/**
 * A label spelled the way the screen that offered it spells it.
 *
 * One rule over both schemes, so that a puzzle chosen from a row saying `March 2026` is not headed
 * `2026 March` a moment later, and the history list agrees with both. A label that is neither —
 * one somebody typed by hand — comes back untouched, which is the only honest thing to do with it.
 */
export function spellLabel(label: string): string {
  if (isDateLabel(label)) return formatDateLabel(label);
  if (isMonthLabel(label)) return formatMonthLabel(label);

  return label;
}

/**
 * `Today`, `Yesterday`, or how long ago it was — or null when it is none of those.
 *
 * Shown beside the date rather than instead of it: "Today" alone loses which day that is, and a
 * date alone makes somebody count backwards to find out whether they have already had today's.
 */
export function describeDay(label: string): string | null {
  if (!isDateLabel(label)) return null;

  const day = parseDateLabel(label);
  const now = new Date();
  const midnight = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const days = Math.round((midnight.getTime() - day.getTime()) / 86_400_000);

  if (days === 0) return 'Today';
  if (days === 1) return 'Yesterday';
  if (days < 0) return null;
  if (days < 7) return `${days} days ago`;
  if (days < 14) return 'Last week';

  return null;
}

// ---- the dated series ---------------------------------------------------------------------------

/**
 * One of the dated families, and everything the screen that shows it needs to know.
 *
 * The weekly and the monthly challenge are the same screen — a period, a shape, a difficulty — and
 * differ only in what a period is called and how its labels are spelled. A record rather than two
 * copies of the screen: the second copy is where the fix for the next bug does not get applied.
 *
 * Every function here is asked only of labels {@link isEntry} has already accepted, except
 * {@link isEntry} itself.
 */
export interface Series {
  /** The first segment of its routes, e.g. `weekly` in `weekly/2026-09-14/clover`. */
  route: string;
  /** What the screen is called, on its bar and on the home tile. */
  title: string;
  /** How its collections' names begin, for the banner that says none are named that. */
  prefix: string;
  /** Which collections belong to it. */
  find: (collections: readonly Collection[]) => NamedChallenge[];
  /** Whether a label is one of this series' periods, as opposed to a name somebody typed. */
  isEntry: (label: string | undefined) => label is string;
  /** When the period starts, which is what orders them and what says whether it has come round. */
  at: (label: string) => Date;
  /** The period written out for a person. */
  format: (label: string) => string;
  /** A short relative line beside it in the strip, or null. */
  describe: (label: string) => string | null;
  /** The line above the difficulties, once a shape and a period are both chosen. */
  lede: (label: string) => string;
  /** What a shape's card says when this period holds nothing for it. */
  nothingSet: string;
  /** What the strip's two arrows and its list are called, for a screen reader. */
  controls: { back: string; forward: string; pick: string };
}

export const WEEKLY: Series = {
  route: 'weekly',
  title: 'Weekly Challenge',
  prefix: 'Weekly Challenge',
  find: weeklyChallenges,
  isEntry: isDateLabel,
  at: parseDateLabel,
  format: formatDateLabel,
  describe: describeDay,
  lede: (label) => `Week of ${formatDateLabel(label)}`,
  nothingSet: 'Nothing set for this week',
  controls: { back: 'The week before', forward: 'The week after', pick: 'Which week' },
};

export const MONTHLY: Series = {
  route: 'monthly',
  title: 'Monthly Challenge',
  prefix: 'Monthly Challenge',
  find: monthlyChallenges,
  isEntry: isMonthLabel,
  at: monthStart,
  format: formatMonthLabel,
  describe: describeMonth,

  // The month on its own, because "Month of March 2026" is the word month twice and the strip
  // above it has already said what kind of thing is being stepped through.
  lede: (label) => formatMonthLabel(label),
  nothingSet: 'Nothing set for this month',
  controls: { back: 'The month before', forward: 'The month after', pick: 'Which month' },
};

// ---- difficulty -------------------------------------------------------------------------------

/**
 * What each difficulty word is called on screen, and what it means.
 *
 * The vocabulary is the server's — the five words `PuzzleFilter.difficulty` takes — and this is
 * only their presentation. `machine` is the odd one and is described as what it is rather than as a
 * sixth level: it is what a puzzle is called when no technique in the catalogue cracks it, which is
 * a promise of a different kind of evening.
 */
const DIFFICULTIES: Record<string, { name: string; blurb: string }> = {
  // The beginner blurb is the promise the band is defined by rather than a list of techniques:
  // every move in one of these can be found by looking at the grid, because this app writes no
  // marks for anyone. Above it they are needed, and the words say which kind of reading.
  beginner: { name: 'Beginner', blurb: 'No marks needed' },
  intermediate: { name: 'Intermediate', blurb: 'Marks kept: pairs and triples' },
  advanced: { name: 'Advanced', blurb: 'Uniqueness, fish and chains' },
  expert: { name: 'Expert', blurb: 'Everything the solver knows' },
  machine: { name: 'Machine', blurb: 'No technique cracks it' },
};

/** What to call a difficulty. An unknown word is shown as it came, capitalised. */
export function difficultyName(difficulty: string): string {
  return DIFFICULTIES[difficulty]?.name ?? difficulty.charAt(0).toUpperCase() + difficulty.slice(1);
}

/** The line under it, or null for a word this build has nothing to say about. */
export function difficultyBlurb(difficulty: string): string | null {
  return DIFFICULTIES[difficulty]?.blurb ?? null;
}

/**
 * The difficulty word a rating would be filed under, which is how a solve already recorded is
 * matched against a difficulty on offer.
 *
 * The level the label is written from, not `maxLevel` — the same choice the server's filter makes,
 * so that "I have done the expert one" and "give me the expert one" mean the same puzzle. A solve
 * the catalogue never finished is `machine` whatever its deductions were filed at.
 */
export function difficultyWordOf(rating: Rating): string {
  return rating.solved ? rating.level.toLowerCase() : 'machine';
}

/**
 * What a finished puzzle is called, out of the row that recorded it.
 *
 * The label if it has one, written out when it is a date, and the public id when it has none —
 * which is a content hash and is nobody's idea of a name, but is the only thing that is certainly
 * true of a puzzle nobody labelled.
 *
 * Here rather than in either screen that needs it: the statistics page and the history list are
 * naming the same rows, and two spellings of the same solve is the kind of difference somebody
 * notices without being able to say what changed.
 */
export function resultName(result: PlayerResultRow): string {
  const label = result.puzzleLabel;

  if (!label) return result.puzzleId;

  return spellLabel(label);
}

/** As much of a recorded solve as naming one and tagging it needs. */
export type PlayerResultRow = Pick<PlayerResult, 'puzzleId' | 'puzzleLabel' | 'rating'>;

/**
 * The difficulty tag for a recorded solve, or null when nothing has ever measured the puzzle.
 *
 * A rating only means anything beside the technique catalogue that produced it, and re-banding one
 * makes every rating in the store older than the engine at a stroke — which is a thing that has
 * happened here, when locked candidates and the pairs moved up to Intermediate. A measurement from
 * an older catalogue is shown in brackets rather than dropped, the same way the library shows one.
 *
 * Dropping it was the worse half of a real bug: the difficulty is what tells one day's four
 * challenges apart, so a history that stops showing it turns four different puzzles into four
 * identical-looking rows, and whichever one you press opens something you did not expect.
 */
export function resultRating(result: Pick<PlayerResult, 'rating'>): RatingLabel | null {
  const described = describeRating(result);

  if (!described || !result.rating) return described;

  // the catalogue's own word, written the way every difficulty on these screens is written, with
  // the brackets describeRating uses for a measurement that may no longer hold
  const name = difficultyName(difficultyWordOf(result.rating));

  return { ...described, text: described.stale ? `(${name})` : name };
}

/**
 * The names to show for a list of results, with the ones that would otherwise read identically told
 * apart by their puzzle's id.
 *
 * A name here is usually a label, and a label is not unique: a day of the daily challenge is four
 * puzzles under one date. Normally the difficulty beside it is what separates them, so the four
 * read as four different things and nothing needs adding — but two of a day can end up at the same
 * difficulty, most easily by the catalogue being re-banded under solves already recorded, and then
 * two rows say exactly the same thing and open different puzzles. Pressing what looks like the same
 * row twice and getting two different grids is indistinguishable from a list opening puzzles at
 * random, so those rows, and only those, say which puzzle they are.
 */
export function resultNames(results: readonly PlayerResultRow[]): string[] {
  const names = results.map(resultName);

  // what the row reads as altogether: two rows collide only if the difficulty does not part them
  const keys = names.map(
    (name, index) => JSON.stringify([name, resultRating(results[index]!)?.text ?? '']),
  );
  const seen = new Map<string, number>();

  for (const key of keys) seen.set(key, (seen.get(key) ?? 0) + 1);

  return names.map((name, index) =>
    (seen.get(keys[index]!) ?? 0) > 1 && name !== results[index]!.puzzleId
      ? `${name} · ${results[index]!.puzzleId.slice(0, 8)}`
      : name,
  );
}

/**
 * What to put at the top of the board.
 *
 * The one naming rule the whole project uses — a label beats anything else, and the corpus name
 * stands in when there is none — with one thing added on top: a label that names a period is
 * written out the way the screen that offered it wrote it. A daily challenge whose header says
 * `2026-09-14` after being chosen from a row that said `Mon, 14 Sep 2026` reads as a different
 * puzzle, and so does a monthly one headed `2026 March`.
 *
 * The fallback matters more than it looks. A generated puzzle has no corpus name, so without the
 * label the header would show the first sixteen characters of a content hash.
 */
export function puzzleHeading(puzzle: Puzzle): string {
  const title = puzzleTitle({ id: puzzle.id ?? '', label: puzzle.label }, puzzle.name);

  return spellLabel(title);
}
