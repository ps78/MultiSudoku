import type { Collection, GeometrySummary, PlayerResult } from '@multisudoku/shared';
import {
  DAILY,
  difficultyWordOf,
  findCollection,
  monthlyChallenges,
  surpriseBags,
  weeklyChallenges,
} from './challenges';
import type { Help } from './help';

/**
 * What the central leaderboard makes of the circle's solves: stars, points, standings, head to
 * head, and the solves grouped by puzzle.
 *
 * All of it is computed here, from the rows the server hands over, for the reason the statistics
 * screen computes its figures in the browser: a point is defined once, and a second definition on
 * the server would be a second thing to keep in step. The server's part is choosing which rows —
 * the reader's and their friends', never a stranger's.
 *
 * **Time is only ever compared on the same puzzle.** Points come from difficulty, shape and help,
 * because a 9x9 expert and a 5-cross beginner take very different times and two people rarely play
 * the same set. Speed counts where it is fair: head to head, over puzzles both have solved.
 */

/** The puzzle families the home screen offers, which the standings can be narrowed to. */
export type Family = 'daily' | 'weekly' | 'monthly' | 'surprise';

/** How far back the standings look, by when each puzzle was first solved. */
export type Period = 'all' | 'month' | 'week';

/** As much of a recorded solve as scoring it needs. */
export type Scored = Help & Pick<PlayerResult, 'rating'>;

/** As much of a shape as scoring a solve on it needs. */
export type Shape = Pick<GeometrySummary, 'size' | 'gridCount'>;

/**
 * How unaided a solve was, as stars: three to start with, one off for checking and one off for
 * hints, however many of each — so a solve that had both keeps one.
 *
 * Filled-in marks cost nothing. They are bookkeeping the player could have done by hand, where a
 * check says whether what is there is right and a hint is the next move. They are still recorded
 * and still shown beside the time, because what is recorded is the help that was had.
 */
export function starsOf(solve: Help): 1 | 2 | 3 {
  const lost = (solve.hintsUsed > 0 ? 1 : 0) + ((solve.checks ?? 0) > 0 ? 1 : 0);

  return (3 - lost) as 1 | 2 | 3;
}

/**
 * What a puzzle of each difficulty is worth on one 9x9, doubling per level — an expert is roughly
 * twice the evening an advanced one is. A puzzle no technique cracks counts as expert: it is at
 * least that. A puzzle nothing has measured is worth the least, rather than nothing, because it was
 * still solved. Three to a beginner rather than one so that a 6x6's two thirds and a 12x12's four
 * thirds still come out as whole points.
 */
const VALUES: Record<string, number> = {
  beginner: 3,
  intermediate: 6,
  advanced: 12,
  expert: 24,
  machine: 24,
};

/**
 * What one grid of each size is worth against a 9x9, by its number of symbols. A size not named here
 * — a 4x4, or a shape composed from a block the built-ins do not have — goes by its side against a
 * 9x9's, the rule the 6x6 and the 12x12 follow anyway.
 */
const SIZE_VALUES: Record<number, number> = {
  6: 2 / 3,
  9: 1,
  12: 4 / 3,
  16: 2,
};

/** The difficulty a solve is filed at, or null for a puzzle nothing has measured. */
export function difficultyOf(solve: Pick<PlayerResult, 'rating'>): string | null {
  return solve.rating ? difficultyWordOf(solve.rating) : null;
}

/** What one solve of this difficulty is worth on a 9x9, before its stars. */
export function difficultyValue(difficulty: string | null): number {
  return (difficulty && VALUES[difficulty]) || 3;
}

/**
 * What a solve on a shape is worth against one on a single 9x9: a grid's worth for every grid the
 * shape is made of — a 5-cross is five sudokus, the blocks they share notwithstanding — times what a
 * grid of that size is worth. A shape that cannot be looked up any more counts as one 9x9.
 */
export function shapeValue(shape: Shape | undefined): number {
  if (!shape) return 1;

  return shape.gridCount * (SIZE_VALUES[shape.size] ?? shape.size / 9);
}

/**
 * Stars times difficulty times shape: what one solve adds to its player's standing. Rounded, which
 * only ever touches a size {@link SIZE_VALUES} does not name; every one it does name comes out whole.
 */
export function pointsOf(solve: Scored, shape?: Shape): number {
  return Math.round(starsOf(solve) * difficultyValue(difficultyOf(solve)) * shapeValue(shape));
}

/** The shape a solve was on, out of the shapes the store knows, by id. */
export function shapeOf(
  solve: Pick<PlayerResult, 'geometryId'>,
  shapes: ReadonlyMap<string, Shape>,
): Shape | undefined {
  return solve.geometryId ? shapes.get(solve.geometryId) : undefined;
}

/**
 * Which family each collection belongs to, by id — read off the names the same way the home
 * screen's tiles find them, so that "Daily" here is exactly what the Daily Challenge tile opens.
 */
export function familiesOf(collections: readonly Collection[]): Map<string, Family> {
  const families = new Map<string, Family>();

  const daily = findCollection(collections, DAILY);
  if (daily) families.set(daily.id, 'daily');

  for (const { collection } of weeklyChallenges(collections)) families.set(collection.id, 'weekly');
  for (const { collection } of monthlyChallenges(collections)) families.set(collection.id, 'monthly');
  for (const { collection } of surpriseBags(collections)) families.set(collection.id, 'surprise');

  return families;
}

/**
 * Whether a solve's puzzle is in a family. A puzzle may be in several collections; any one of them
 * being in the family is enough.
 */
export function inFamily(
  solve: Pick<PlayerResult, 'collectionIds'>,
  family: Family | null,
  families: ReadonlyMap<string, Family>,
): boolean {
  if (!family) return true;

  return (solve.collectionIds ?? []).some((id) => families.get(id) === family);
}

/**
 * When a period begins: the first of this month, or this Monday, at midnight where the player is.
 * Null for all time.
 */
export function periodStart(period: Period, now: Date = new Date()): Date | null {
  if (period === 'all') return null;

  const start = new Date(now.getFullYear(), now.getMonth(), now.getDate());

  if (period === 'month') start.setDate(1);
  else start.setDate(start.getDate() - ((start.getDay() + 6) % 7));

  return start;
}

/** Whether a puzzle was first solved inside a period — which is when the solve on record happened. */
export function inPeriod(
  solve: Pick<PlayerResult, 'firstSolvedAt'>,
  period: Period,
  now: Date = new Date(),
): boolean {
  const start = periodStart(period, now);

  return start === null || Date.parse(solve.firstSolvedAt) >= start.getTime();
}

/**
 * The order two solves of the same puzzle stand in: the quicker first solve, then fewer hints, then
 * fewer checks, then whoever did it first — the server's own order for a puzzle's leaderboard, so
 * the two never disagree about who won.
 */
export function compareSolves(
  a: Pick<PlayerResult, 'elapsedMs' | 'hintsUsed' | 'checks' | 'firstSolvedAt'>,
  b: Pick<PlayerResult, 'elapsedMs' | 'hintsUsed' | 'checks' | 'firstSolvedAt'>,
): number {
  return (
    a.elapsedMs - b.elapsedMs ||
    a.hintsUsed - b.hintsUsed ||
    (a.checks ?? 0) - (b.checks ?? 0) ||
    Date.parse(a.firstSolvedAt) - Date.parse(b.firstSolvedAt)
  );
}

/** One person's line in the standings. */
export interface Standing {
  playerId: string;
  name: string;
  points: number;
  solved: number;
  /** How many of those earned all three stars: no checks and no hints. */
  threeStars: number;
}

/**
 * Everybody in the circle, ranked by points, then by how many they solved, then by name.
 *
 * Everybody, including a friend with nothing in the period: a standings table that leaves somebody
 * out reads as though they are not playing, when they are only behind.
 */
export function standingsOf(
  solves: readonly PlayerResult[],
  people: readonly { id: string; name: string }[],
  shapes: ReadonlyMap<string, Shape>,
): Standing[] {
  const byPlayer = new Map<string, Standing>(
    people.map((person) => [
      person.id,
      { playerId: person.id, name: person.name, points: 0, solved: 0, threeStars: 0 },
    ]),
  );

  for (const solve of solves) {
    let line = byPlayer.get(solve.playerId);

    if (!line) {
      line = { playerId: solve.playerId, name: solve.playerName ?? solve.playerId, points: 0, solved: 0, threeStars: 0 };
      byPlayer.set(solve.playerId, line);
    }

    line.points += pointsOf(solve, shapeOf(solve, shapes));
    line.solved += 1;
    if (starsOf(solve) === 3) line.threeStars += 1;
  }

  return [...byPlayer.values()].sort(
    (a, b) => b.points - a.points || b.solved - a.solved || a.name.localeCompare(b.name),
  );
}

/** One puzzle two people have both solved, and who won it. */
export interface SharedPuzzle {
  puzzleId: string;
  mine: PlayerResult;
  theirs: PlayerResult;
  won: boolean;
}

/** How two people compare over the puzzles both have solved. */
export interface HeadToHead {
  friendId: string;
  wins: number;
  losses: number;
  /** Most recently decided first. */
  shared: SharedPuzzle[];
}

/**
 * Me against one friend, puzzle by puzzle, over everything both of us have solved.
 *
 * The one place on the leaderboard the clock counts: on the same grid, a quicker first solve is a
 * fair win. There is no draw — the tiebreaks always pick somebody, the same ones a puzzle's own
 * board uses.
 *
 * A puzzle either of them solved together with somebody is left out. Solved with each other it is
 * not a contest at all — the two records are the same solve — and solved with a third person it is
 * two people's time set against one's, which is the unfair comparison this exists to avoid.
 */
export function headToHead(solves: readonly PlayerResult[], me: string, friendId: string): HeadToHead {
  const mine = new Map(solves.filter((s) => s.playerId === me).map((s) => [s.puzzleId, s] as const));
  const shared: SharedPuzzle[] = [];

  for (const theirs of solves) {
    if (theirs.playerId !== friendId) continue;

    const own = mine.get(theirs.puzzleId);
    if (!own || own.collaborative || theirs.collaborative) continue;

    shared.push({ puzzleId: theirs.puzzleId, mine: own, theirs, won: compareSolves(own, theirs) < 0 });
  }

  // decided when the second of the two solved it
  const decided = (puzzle: SharedPuzzle) =>
    Math.max(Date.parse(puzzle.mine.firstSolvedAt), Date.parse(puzzle.theirs.firstSolvedAt));

  shared.sort((a, b) => decided(b) - decided(a));

  const wins = shared.filter((puzzle) => puzzle.won).length;

  return { friendId, wins, losses: shared.length - wins, shared };
}

/** One puzzle and everybody in the circle who has solved it, best first. */
export interface PuzzleSolves {
  puzzleId: string;
  solves: PlayerResult[];
  /** When somebody most recently solved it for the first time, for ordering the list. */
  latest: number;
}

/**
 * The circle's solves as a list of puzzles rather than of people, the newest activity first, each
 * puzzle's solves in the order its own leaderboard would rank them.
 *
 * Ordered by first solves, not by the latest: playing a puzzle again changes nothing on the record,
 * so it should not move the puzzle back to the top of the list.
 */
export function byPuzzle(solves: readonly PlayerResult[]): PuzzleSolves[] {
  const grouped = new Map<string, PlayerResult[]>();

  for (const solve of solves) {
    const list = grouped.get(solve.puzzleId);
    if (list) list.push(solve);
    else grouped.set(solve.puzzleId, [solve]);
  }

  return [...grouped]
    .map(([puzzleId, list]) => ({
      puzzleId,
      solves: [...list].sort(compareSolves),
      latest: Math.max(...list.map((solve) => Date.parse(solve.firstSolvedAt))),
    }))
    .sort((a, b) => b.latest - a.latest);
}
